"""RTMW ONNX → Core ML(.mlpackage) 변환 + 원본과 답이 같은지 확인 (실험용, #31 60fps)

순서: ONNX → (onnx2torch) PyTorch → (torch.jit.trace) → (coremltools) Core ML
확인: 같은 입력을 ONNX Runtime(정답)과 Core ML에 넣고
      ① 출력 숫자 차이  ② 관절 위치(SimCC 최댓값 위치)가 같은 비율 을 비교한다.
"""
import sys
import numpy as np
import onnx
import onnxruntime as ort
import torch
from onnx2torch import convert
import coremltools as ct

ONNX = sys.argv[1]                    # 예: .../rtmw-m-256x192.onnx
OUT = sys.argv[2]                     # 예: rtmw-m-256x192.mlpackage
H, W = (int(sys.argv[3]), int(sys.argv[4])) if len(sys.argv) > 4 else (256, 192)  # 세로, 가로

# 1) ONNX → PyTorch
# onnx2torch 버그 우회: Clip의 끝에 붙은 빈 입력('' = "안 씀")을 지운다. 뜻은 같음.
model = onnx.load(ONNX)
for n in model.graph.node:
    while n.input and n.input[-1] == "":
        n.input.pop()
torch_model = convert(model).eval()

# 2) 입력 크기를 1×3×256×192로 고정해서 기록(trace) — Core ML은 고정 크기일 때 Neural Engine을 잘 씀
example = torch.randn(1, 3, H, W)
with torch.no_grad():
    traced = torch.jit.trace(torch_model, example)

# 3) PyTorch → Core ML
#    FLOAT16: Neural Engine은 16비트 계산만 함 (32비트면 GPU/CPU로 밀려남)
#    iOS17 이상: 최신 최적화 사용 (iPhone 17 Pro는 iOS 27)
mlmodel = ct.convert(
    traced,
    inputs=[ct.TensorType(name="input", shape=(1, 3, H, W))],
    outputs=[ct.TensorType(name="simcc_x"), ct.TensorType(name="simcc_y")],
    convert_to="mlprogram",
    compute_precision=ct.precision.FLOAT16,
    minimum_deployment_target=ct.target.iOS17,
    compute_units=ct.ComputeUnit.ALL,
)
mlmodel.save(OUT)
print("저장:", OUT)

# 4) 원본(ONNX Runtime)과 비교 — 무작위 입력 5개 (정규화된 값 범위 −2~2와 비슷하게)
sess = ort.InferenceSession(ONNX, providers=["CPUExecutionProvider"])
rng = np.random.default_rng(0)
same, total, max_diff = 0, 0, 0.0
for _ in range(5):
    x = rng.uniform(-2, 2, size=(1, 3, H, W)).astype(np.float32)
    ref_x, ref_y = sess.run(["simcc_x", "simcc_y"], {"input": x})
    out = mlmodel.predict({"input": x})
    ml_x, ml_y = out["simcc_x"], out["simcc_y"]
    max_diff = max(max_diff, float(np.abs(ref_x - ml_x).max()), float(np.abs(ref_y - ml_y).max()))
    # 관절 위치 = SimCC 배열에서 가장 큰 값의 위치 (133점 각각)
    same += int((ref_x.argmax(-1) == ml_x.argmax(-1)).sum() + (ref_y.argmax(-1) == ml_y.argmax(-1)).sum())
    total += ref_x.shape[1] * 2

print(f"출력 모양: simcc_x {ml_x.shape}, simcc_y {ml_y.shape}")
print(f"최대 숫자 차이: {max_diff:.4f}  (16비트라 0이 아님, 작으면 정상)")
print(f"관절 위치 같은 비율: {same}/{total} = {same / total:.1%}")
