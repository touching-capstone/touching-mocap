"""웹캠 보내기용 RTMW 속도 측정 (#216) — 맥·Windows 공통, 웹캠·Unity 없이 모델만 잰다.

웹캠 보내기 프로그램은 하나로 만들고 "계산기"만 컴퓨터에 맞춰 고른다:
  맥      → Core ML (Neural Engine), 폰과 같은 ANE용 RTMW-l 384×288 (.mlpackage)
  Windows → ONNX Runtime + DirectML (또는 CUDA·TensorRT), 같은 원본 RTMW-l 384×288 (.onnx)
이 스크립트는 그 계산기가 웹캠 1·2·3대 몫(1·2·3장)을 몇 ms에 끝내는지 잰다. 60fps = 한 바퀴 16.7ms.

  맥:      ~/.venvs/touching-coreml/bin/python ml/webcam/bench_rtmw.py
  Windows: .venv\\Scripts\\python ml\\webcam\\bench_rtmw.py
  모델 지정: --onnx <파일> / --mlpackage <폴더> · 반복 횟수: --iters 100 · CPU도 재기: --cpu

모델 파일 받는 법: ml/coreml/README.md (RTMW-l 384×288 zip 안의 end2end.onnx, git 제외)
"""
import argparse
import os
import platform
import statistics
import sys
import time

import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
H, W = 384, 288                      # RTMW-l 입력 (세로 × 가로)
BUDGET_60 = 1000 / 60                # 16.7ms
ONNX_CANDIDATES = [                  # 먼저 있는 것을 쓴다
    "unity/Assets/Touching/Phone/Models/rtmw-l-384x288.onnx",
    "data/models/rtmw-l-384/end2end.onnx",
]
MLPACKAGE_DEFAULT = "data/models/rtmw-l-384/rtmw-l-384x288-img-ane.mlpackage"


def timed(fn, iters, warm=10):
    for _ in range(warm):
        fn()
    t = []
    for _ in range(iters):
        a = time.perf_counter()
        fn()
        t.append((time.perf_counter() - a) * 1000)
    t.sort()
    return statistics.median(t), t[int(len(t) * 0.9)]


def verdict(ms):
    if ms <= BUDGET_60:
        return f"60fps 가능 (여유 {BUDGET_60 - ms:.1f}ms)"
    return f"60fps 안 됨 (최대 약 {1000 / ms:.0f}fps)"


def report(name, n, med, p90):
    print(f"  {name:<34} {n}장: 중앙값 {med:6.1f}ms · p90 {p90:6.1f}ms → {verdict(med)}")


def find(path, candidates):
    if path:
        return path if os.path.isabs(path) else os.path.join(os.getcwd(), path)
    for c in candidates:
        p = os.path.join(ROOT, c)
        if os.path.exists(p):
            return p
    return None


def bench_coreml(path, counts, iters):
    """맥: 폰과 같은 ANE용 Core ML 모델. 입력이 사진 1장(묶음 없음)이라 N장은 차례로 N번."""
    try:
        import coremltools as ct
        from PIL import Image
    except ImportError:
        print("Core ML: coremltools·Pillow가 없어서 건너뜀 (pip install coremltools pillow)")
        return
    if not path or not os.path.exists(path):
        print(f"Core ML: 모델이 없어서 건너뜀 ({path}) — 만드는 법 ml/coreml/README.md")
        return
    print(f"Core ML ({os.path.basename(path)})")
    img = Image.fromarray((np.random.rand(H, W, 3) * 255).astype(np.uint8))
    for label, unit in (("Neural Engine (CPU_AND_NE)", ct.ComputeUnit.CPU_AND_NE), ("GPU (CPU_AND_GPU)", ct.ComputeUnit.CPU_AND_GPU)):
        m = ct.models.MLModel(path, compute_units=unit)
        name = m.get_spec().description.input[0].name
        for n in counts:
            med, p90 = timed(lambda: [m.predict({name: img}) for _ in range(n)], iters)
            report(label + " 차례로", n, med, p90)


def ort_providers(want_cpu):
    import onnxruntime as ort
    have = ort.get_available_providers()
    order = ["TensorrtExecutionProvider", "CUDAExecutionProvider", "DmlExecutionProvider", "CoreMLExecutionProvider"]
    picked = [p for p in order if p in have]
    if want_cpu or not picked:
        picked.append("CPUExecutionProvider")
    return have, picked


def bench_ort(path, counts, iters, want_cpu):
    """ONNX Runtime: N장을 한 묶음(batch)으로 한 번에. 묶음 크기를 세션마다 고정해 둔다(DirectML이 더 빠름)."""
    try:
        import onnxruntime as ort
    except ImportError:
        print("ONNX Runtime: 없어서 건너뜀 (Windows: pip install onnxruntime-directml · 맥: pip install onnxruntime)")
        return
    if not path or not os.path.exists(path):
        print(f"ONNX Runtime: 모델이 없어서 건너뜀 — 받는 법 ml/coreml/README.md (RTMW-l 384×288 zip 안의 end2end.onnx)")
        return
    have, picked = ort_providers(want_cpu)
    print(f"ONNX Runtime {ort.__version__} ({os.path.basename(path)}) · 쓸 수 있는 실행기: {', '.join(have)}")
    q = ort.SessionOptions()
    q.log_severity_level = 3
    dim = ort.InferenceSession(path, q, providers=["CPUExecutionProvider"]).get_inputs()[0].shape[0]   # 묶음 크기 칸 이름 (예: "batch")
    for prov in picked:
        for n in counts:
            so = ort.SessionOptions()
            so.log_severity_level = 3
            if prov == "DmlExecutionProvider":           # DirectML 권장 설정
                so.enable_mem_pattern = False
                so.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
            providers = [prov, "CPUExecutionProvider"] if prov != "CPUExecutionProvider" else [prov]
            if prov == "CoreMLExecutionProvider":
                providers = [(prov, {"ModelFormat": "MLProgram", "MLComputeUnits": "ALL"}), "CPUExecutionProvider"]
            if isinstance(dim, str):
                so.add_free_dimension_override_by_name(dim, n)
            try:
                s = ort.InferenceSession(path, so, providers=providers)
            except Exception as e:
                print(f"  {prov}: 세션 만들기 실패 → {str(e).splitlines()[0][:200]}")
                break
            inp = s.get_inputs()[0].name
            x = np.random.rand(n, 3, H, W).astype(np.float32)
            try:
                med, p90 = timed(lambda: s.run(None, {inp: x}), iters)
            except Exception as e:
                print(f"  {prov}: 실행 실패 → {str(e).splitlines()[0][:200]}")
                break
            report(prov.replace("ExecutionProvider", "") + " 묶어서", n, med, p90)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--onnx", help="RTMW-l 384×288 onnx (기본: Unity Models 폴더 → data/models 순서로 찾음)")
    ap.add_argument("--mlpackage", help="맥 Core ML 모델 (기본: " + MLPACKAGE_DEFAULT + ")")
    ap.add_argument("--counts", default="1,2,3", help="잴 카메라 수 (기본 1,2,3)")
    ap.add_argument("--iters", type=int, default=50)
    ap.add_argument("--cpu", action="store_true", help="CPU만으로도 재기 (느림)")
    a = ap.parse_args()
    counts = [int(c) for c in a.counts.split(",")]

    print(f"{platform.system()} {platform.machine()} · Python {platform.python_version()} · 입력 {W}×{H} · 60fps 기준 {BUDGET_60:.1f}ms")
    print("(모델 계산만. 실제 앱은 여기에 잘라 넣기·보내기 1~2ms가 더 든다)\n")
    if sys.platform == "darwin":
        bench_coreml(find(a.mlpackage, [MLPACKAGE_DEFAULT]), counts, a.iters)
        print()
    bench_ort(find(a.onnx, ONNX_CANDIDATES), counts, a.iters, a.cpu)


if __name__ == "__main__":
    main()
