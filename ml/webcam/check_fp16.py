"""FP16 모델이 지금(FP32)과 같은 관절을 내는지 + 얼마나 빠른지 (#224). 시연 PC(DirectML)에서 돌린다.

웹캠에서 사진을 모아(사람이 움직이는 동안) 같은 사진을 FP32 · FP16에 넣고 비교한다:
  - 몸 17점 · 133점 위치 차이 (원본 픽셀)  → 기준: 몸 평균 1px 이내
  - 점수 차이, "믿는 관절"(3.0) · "사람 있음"(4.0) 판정이 바뀐 횟수
  - 깨진 값(NaN)
  - 1장 · 2장 묶음 계산 시간 (노트북 앱을 켜 두면 같이 쓰는 상태의 숫자)

  .venv/Scripts/pip install onnx onnxconverter-common     # 처음 한 번
  .venv/Scripts/python ml/webcam/check_fp16.py              # 웹캠 0 · 1번에서 4초 모으기
  .venv/Scripts/python ml/webcam/check_fp16.py --webcam 0 1 --seconds 6
"""
import argparse
import os
import sys
import time

import cv2
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import send_webcam as S   # noqa: E402


def collect(indices, seconds, a):
    """웹캠마다 사진을 모은다 (0.1초 간격)"""
    shots = []
    caps = []
    for i in indices:
        g = S.Grabber(i, 1280, 720, 60, None if a.exposure == "auto" else float(a.exposure), "dshow", __import__("threading").Event())
        g.start()
        caps.append(g)
    print(f"{seconds:.0f}초 동안 사진을 모읍니다 — 웹캠 앞에서 팔다리를 크게 움직여 주세요", flush=True)
    time.sleep(1.0)
    t0 = time.perf_counter()
    while time.perf_counter() - t0 < seconds:
        for g in caps:
            img, _, n = g.latest()
            if img is not None:
                shots.append(img.copy())
        time.sleep(0.1)
    for g in caps:
        g.run_flag = False
    time.sleep(0.2)
    return shots


def timed(fn, iters=60, warm=10):
    for _ in range(warm):
        fn()
    t = []
    for _ in range(iters):
        s = time.perf_counter()
        fn()
        t.append((time.perf_counter() - s) * 1000)
    return float(np.median(t)), float(np.percentile(t, 90))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--webcam", nargs="*", type=int, default=[0, 1])
    ap.add_argument("--seconds", type=float, default=4)
    ap.add_argument("--exposure", default="-6")
    ap.add_argument("--onnx")
    a = ap.parse_args()

    src = S.find(a.onnx, S.ONNX_CANDIDATES)
    if not src:
        sys.exit("onnx가 없음 (ml/coreml/README.md)")
    print("모델 준비 (FP32 · FP16)…", flush=True)
    m32 = S.OrtRtmw(src, 2, cpu=False, fp32=True)
    m16 = S.OrtRtmw(src, 2, cpu=False, fp32=False)
    if m16.precision != "FP16":
        sys.exit("FP16 모델을 못 만들었어요 (pip install onnx onnxconverter-common)")
    print(f"  32비트: {m32.name}\n  16비트: {m16.name}")

    shots = collect(a.webcam, a.seconds, a)
    print(f"사진 {len(shots)}장 비교 중…", flush=True)
    body, allp, score, flip_conf, flip_person, nan, used = [], [], [], 0, 0, 0, 0
    for img in shots:
        h, w = img.shape[:2]
        fr = S.Framing(w, h)
        for _ in range(2):                                   # 전체 화면 → 사람 칸 (실제처럼 사람을 크게)
            crop = fr.crop()
            c = S.cut(img, crop)
            r32 = m32([c])[0]; r16 = m16([c])[0]
            if np.isnan(r16[0]).any() or np.isnan(r16[1]).any():
                nan += 1
            p32 = S.decode(*r32, crop); p16 = S.decode(*r16, crop)
            fr.update(p32, crop)
        if p32[:17, 2].mean() < S.PERSON_CONF:               # 사람이 없는 사진은 위치 비교에서 뺀다
            continue
        used += 1
        ok = p32[:17, 2] >= S.CONF_RAW
        d = np.linalg.norm(p32[:, :2] - p16[:, :2], axis=1)
        body.extend(d[:17][ok]); allp.extend(d[p32[:, 2] >= S.CONF_RAW])
        score.extend(np.abs(p32[:, 2] - p16[:, 2]))
        flip_conf += int(((p32[:, 2] >= S.CONF_RAW) != (p16[:, 2] >= S.CONF_RAW)).sum())
        flip_person += int((p32[:17, 2].mean() >= S.PERSON_CONF) != (p16[:17, 2].mean() >= S.PERSON_CONF))

    print(f"\n[정확도] 사람이 보인 사진 {used}장 / {len(shots)}장 · 깨진 값(NaN) {nan}번")
    if used:
        body, allp, score = np.array(body), np.array(allp), np.array(score)
        print(f"  몸 17점 위치 차이: 평균 {body.mean():.2f}px · 95% {np.percentile(body, 95):.2f}px · 최대 {body.max():.1f}px")
        print(f"  133점(믿는 점) 위치 차이: 평균 {allp.mean():.2f}px · 95% {np.percentile(allp, 95):.2f}px")
        print(f"  점수 차이: 평균 {score.mean():.3f} · 최대 {score.max():.3f} (점수 크기 약 2~5)")
        print(f"  '믿는 관절' 판정이 바뀐 점: {flip_conf}개 / {used * 133}개 · '사람 있음'이 바뀐 사진: {flip_person}장")
        good = body.mean() <= 1.0 and nan == 0 and flip_person == 0
        print("  → " + ("FP16 써도 됨 (몸 평균 1px 이내)" if good else "FP16 확인 필요 — 숫자를 범관·Claude에게"))
    else:
        print("  사람이 보인 사진이 없어 위치 비교를 못 했어요 — 웹캠 앞에 서서 다시")

    print("\n[속도] (노트북 앱을 켜 두면 같이 쓰는 상태의 숫자)")
    c = S.cut(shots[0], S.Framing(1280, 720).full()) if shots else np.zeros((S.IN_H, S.IN_W, 3), np.uint8)
    for name, m in (("32비트", m32), ("16비트", m16)):
        one = timed(lambda: m([c]))
        two = timed(lambda: m([c, c]))
        print(f"  {name}: 1장 {one[0]:.1f}ms (p90 {one[1]:.1f}) · 2장 묶음 {two[0]:.1f}ms (p90 {two[1]:.1f})")


if __name__ == "__main__":
    main()
