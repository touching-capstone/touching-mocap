"""웹캠이 늦게 찍히는 정도 재기 (결정 0025, #219): 화면을 깜빡이고, 그 화면을 보는 웹캠에 깜빡임이 도착하는 시간을 잰다.
웹캠은 "도착한 시각"만 알려 준다. 진짜 찍은 시각 = 도착 시각 − 여기서 잰 값. 보내기 프로그램(ml/webcam, A)이 이 값을 뺀다.
numpy · opencv 필요 (.venv). 혼자 잴 수 있다 (폰 필요 없음).

  .venv/bin/python tools/webcam_latency.py --cam 0 --label kiyo1           # 웹캠을 노트북 화면 가운데에 가까이 향하게 두고
  .venv/bin/python tools/webcam_latency.py --cam 0 --label kiyo1 --flashes 60 --fps 60

잰 값에 들어 있는 것: 화면이 바뀌는 데 걸린 시간(모니터 · 그리기, 보통 10~25ms) + 웹캠 노출 · 압축 · USB · 드라이버 · OpenCV 받기.
→ 이 값은 "웹캠 늦음"의 위쪽 값. 화면 몫을 빼고 싶으면 같은 화면을 폰 슬로모션(240fps)으로 찍어 화면 몫을 따로 잰다.
결과: data/calibration/webcam_<label>.latency.json (중앙값 · p10 · p90 · 받은 fps). 보내기 프로그램에는 latency_ms(중앙값 − 반 장)를 쓴다.

주의: 자동 노출이 켜져 있으면 검은 → 흰 화면에서 노출이 바뀌어 늦게 잡힌다 → 웹캠 쪽을 화면 일부만 보게 하거나 노출 고정(--exposure).
"""
import argparse
import json
import os
import platform
import sys
import threading
import time

import cv2
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "data", "calibration")


class Grabber(threading.Thread):
    """웹캠 프레임을 계속 받아 (도착 시각, 가운데 밝기)를 쌓는다. 화면 그리기와 따로 돌아서 도착 시각이 정확하다"""

    def __init__(self, cap, roi):
        super().__init__(daemon=True)
        self.cap, self.roi, self.run_flag = cap, roi, True
        self.samples = []            # (perf_counter 초, 밝기 0~255)
        self.last = None

    def run(self):
        while self.run_flag:
            ok, img = self.cap.read()
            t = time.perf_counter()
            if not ok:
                continue
            h, w = img.shape[:2]
            r = self.roi
            g = img[int(h * (0.5 - r)):int(h * (0.5 + r)), int(w * (0.5 - r)):int(w * (0.5 + r))]
            self.samples.append((t, float(g.mean())))
            self.last = img


def open_cam(index, w, h, fps, exposure):
    api = cv2.CAP_DSHOW if platform.system() == "Windows" else (cv2.CAP_AVFOUNDATION if sys.platform == "darwin" else cv2.CAP_ANY)
    cap = cv2.VideoCapture(index, api)
    if not cap.isOpened():
        sys.exit(f"오류: 웹캠 {index}번을 열 수 없습니다")
    cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*"MJPG"))
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, w)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, h)
    cap.set(cv2.CAP_PROP_FPS, fps)
    cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)               # 쌓아 두지 않게 (안 되는 드라이버도 있음)
    if exposure is not None:
        cap.set(cv2.CAP_PROP_AUTO_EXPOSURE, 0.25 if platform.system() == "Windows" else 1)
        cap.set(cv2.CAP_PROP_EXPOSURE, exposure)
    return cap


def crossings(samples, flips, mid):
    """깜빡일 때마다: 그 뒤로 밝기가 처음 가운데 값을 넘은(또는 아래로 간) 프레임의 도착 시각 − 깜빡인 시각"""
    t = np.array([s[0] for s in samples]); b = np.array([s[1] for s in samples])
    out = []
    for i, (tf, white) in enumerate(flips):
        end = flips[i + 1][0] if i + 1 < len(flips) else tf + 1.0
        m = (t > tf) & (t < end)
        if not m.any():
            continue
        hit = np.nonzero((b[m] > mid) if white else (b[m] < mid))[0]
        if len(hit):
            out.append((t[m][hit[0]] - tf) * 1000)
    return np.array(out)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--cam", type=int, default=0)
    ap.add_argument("--label", required=True, help="웹캠에 붙인 번호 · 이름 (예: kiyo1)")
    ap.add_argument("--width", type=int, default=1280); ap.add_argument("--height", type=int, default=720)
    ap.add_argument("--fps", type=int, default=60)
    ap.add_argument("--flashes", type=int, default=40, help="깜빡임 횟수 (기본 40)")
    ap.add_argument("--roi", type=float, default=0.15, help="웹캠 화면 가운데 몇 %를 볼지 (반쪽 크기, 기본 0.15)")
    ap.add_argument("--exposure", type=float, help="노출 고정 값 (드라이버마다 단위가 다름. Windows DirectShow는 -6 ≈ 1/64초)")
    a = ap.parse_args()

    cap = open_cam(a.cam, a.width, a.height, a.fps, a.exposure)
    g = Grabber(cap, a.roi); g.start()
    win = "webcam_latency"
    cv2.namedWindow(win, cv2.WINDOW_NORMAL)
    cv2.setWindowProperty(win, cv2.WND_PROP_FULLSCREEN, cv2.WINDOW_FULLSCREEN)
    black = np.zeros((720, 1280, 3), np.uint8); white = np.full_like(black, 255)

    # 1) 자리 잡기: 웹캠 화면을 작게 보여 주며 웹캠을 노트북 화면 쪽으로 향하게 한다
    print("웹캠이 이 화면(가운데)을 보게 놓고 [Space]. [Esc] 그만")
    while True:
        view = black.copy()
        if g.last is not None:
            small = cv2.resize(g.last, (640, 360))
            view[180:540, 320:960] = small
            cv2.rectangle(view, (320 + int(640 * (0.5 - a.roi)), 180 + int(360 * (0.5 - a.roi))),
                          (320 + int(640 * (0.5 + a.roi)), 180 + int(360 * (0.5 + a.roi))), (0, 255, 255), 2)
        cv2.putText(view, "webcam -> this screen, then SPACE", (330, 600), cv2.FONT_HERSHEY_SIMPLEX, 1.0, (255, 255, 255), 2)
        cv2.imshow(win, view)
        k = cv2.waitKey(15) & 0xFF
        if k == 27:
            g.run_flag = False; sys.exit("그만둠")
        if k == 32:
            break

    # 2) 깜빡이기: 0.35~0.65초 간격(박자에 맞춰 버리지 않게 흔듦)으로 검정 ↔ 흰색
    rng = np.random.default_rng()
    for img in (black, white, black):                       # 밝기 범위 재기
        cv2.imshow(win, img); cv2.waitKey(1); time.sleep(0.6)
    n0 = len(g.samples)
    flips, state = [], False
    for i in range(a.flashes):
        state = not state
        cv2.imshow(win, white if state else black)
        cv2.waitKey(1)                                       # 여기서 실제로 그린다
        flips.append((time.perf_counter(), state))
        time.sleep(rng.uniform(0.35, 0.65))
    g.run_flag = False; g.join(1.0)
    cap.release(); cv2.destroyAllWindows()

    s = g.samples[n0:]
    if len(s) < 10:
        sys.exit("오류: 웹캠 프레임이 거의 안 왔습니다")
    b = np.array([x[1] for x in s])
    lo, hi = np.percentile(b, 5), np.percentile(b, 95)
    if hi - lo < 30:
        sys.exit(f"오류: 밝기 차이가 너무 작음 ({lo:.0f} → {hi:.0f}) — 웹캠이 화면을 보고 있는지, 화면 밝기를 올렸는지 확인")
    ts = np.array([x[0] for x in s])
    fps = (len(ts) - 1) / (ts[-1] - ts[0])
    lat = crossings(s, flips, (lo + hi) / 2)
    if len(lat) < a.flashes // 2:
        print(f"주의: 깜빡임 {a.flashes}번 중 {len(lat)}번만 잡힘")
    med, p10, p90 = np.median(lat), np.percentile(lat, 10), np.percentile(lat, 90)
    frame_ms = 1000 / fps
    print(f"\n받은 fps {fps:.1f} (한 장 {frame_ms:.1f}ms) · 밝기 {lo:.0f} → {hi:.0f}")
    print(f"늦음 (깜빡임 → 웹캠 프레임 도착): 중앙값 {med:.1f}ms · p10 {p10:.1f} · p90 {p90:.1f} · {len(lat)}번")
    est = med - frame_ms / 2       # 깜빡임 직후 첫 프레임은 평균 반 장 늦게 찍힌다 → 빼면 "찍힘 → 도착" 늦음
    print(f"  → 보내기 프로그램에 쓸 값 (반 장 {frame_ms / 2:.1f}ms 뺌): {est:.1f}ms  (화면 바뀌는 시간 포함, 흩어짐 ±{frame_ms / 2:.0f}ms는 정상)")
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, f"webcam_{a.label}.latency.json")
    json.dump({"label": a.label, "camera_index": a.cam, "fps": fps, "latency_ms": est, "median_ms": med, "p10_ms": p10, "p90_ms": p90,
               "n": int(len(lat)), "includes_display": True, "request": [a.width, a.height, a.fps],
               "os": platform.system(), "made": time.strftime("%Y-%m-%dT%H:%M:%S")},
              open(path, "w", encoding="utf-8"), ensure_ascii=False, indent=2)
    print(f"→ {path}")


if __name__ == "__main__":
    main()
