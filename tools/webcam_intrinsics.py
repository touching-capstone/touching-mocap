"""웹캠 렌즈 값 재기 (결정 0025, #219): 체커보드로 초점 거리 · 가운데 · 휘어짐을 구해 파일로 남긴다.
웹캠 보내기 프로그램(ml/webcam, A)이 이 파일을 읽어 관절 점의 휘어짐을 펴고 Frame2D에 렌즈 값을 채운다.
numpy · opencv 필요 (.venv). 결과는 data/calibration/ (git 제외).

  # 1) 체커보드 그림 만들기 → A4로 "실제 크기"로 인쇄해 단단한 판에 붙인다 (칸 한 변을 자로 재서 --square에)
  .venv/bin/python tools/webcam_intrinsics.py board                       # → data/calibration/checkerboard_9x6.png
  # 2) 웹캠 하나씩 재기 (웹캠에 붙인 번호를 --label에). 보드를 여러 각도 · 거리 · 화면 구석에 보여 주면 저절로 찍는다
  .venv/bin/python tools/webcam_intrinsics.py capture --cam 0 --label kiyo1 --square 25
  # 3) 결과 확인: 휘어짐을 편 화면을 나란히 본다 (곧은 선이 곧게 보이면 OK)
  .venv/bin/python tools/webcam_intrinsics.py check --cam 0 data/calibration/webcam_kiyo1.intrinsics.json
  # (찍어 둔 사진 폴더로 다시 계산)
  .venv/bin/python tools/webcam_intrinsics.py solve data/calibration/webcam_kiyo1_shots --label kiyo1 --square 25
  # 연결된 웹캠 번호 보기
  .venv/bin/python tools/webcam_intrinsics.py list

결과 파일 (webcam_<label>.intrinsics.json):
  width, height        잰 해상도. 다른 해상도로 쓰면 fx·fy·cx·cy에 (새 가로 / width)를 곱한다 (가로세로 비율이 같을 때만)
  fx, fy, cx, cy       픽셀 단위 (왼쪽 위 0,0)
  dist                 OpenCV 휘어짐 [k1, k2, p1, p2, k3]
  rms                  다시 비춘 오차 (px). 0.5 아래면 좋음, 1.0 넘으면 다시 재기
  보내는 쪽에서 쓰는 법: pts = cv2.undistortPoints(kp_px, K, dist, P=K) → 휘어짐 편 픽셀 좌표 + 같은 fx·fy·cx·cy를 Frame2D에

카메라 열기: Windows는 DirectShow(MJPG), 맥은 AVFoundation. 1280×720 · 60fps를 요청한다 (보내기 프로그램과 같게)
"""
import argparse
import datetime
import glob
import json
import os
import platform
import sys
import time

import cv2
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "data", "calibration")


def open_cam(index, w, h, fps):
    api = cv2.CAP_DSHOW if platform.system() == "Windows" else (cv2.CAP_AVFOUNDATION if sys.platform == "darwin" else cv2.CAP_ANY)
    cap = cv2.VideoCapture(index, api)
    if not cap.isOpened():
        sys.exit(f"오류: 웹캠 {index}번을 열 수 없습니다 (list로 번호 확인, 다른 프로그램이 쓰고 있지 않은지)")
    cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*"MJPG"))
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, w)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, h)
    cap.set(cv2.CAP_PROP_FPS, fps)
    ok, img = cap.read()
    if not ok:
        sys.exit(f"오류: 웹캠 {index}번에서 화면이 안 옵니다")
    print(f"웹캠 {index}번: {img.shape[1]}×{img.shape[0]} (요청 {w}×{h} · {fps}fps, 보고된 fps {cap.get(cv2.CAP_PROP_FPS):.0f})")
    return cap, img


def board_points(cols, rows, square_mm):
    obj = np.zeros((cols * rows, 3), np.float32)
    obj[:, :2] = np.mgrid[0:cols, 0:rows].T.reshape(-1, 2) * (square_mm / 1000.0)
    return obj


def find_corners(gray, cols, rows):
    flags = cv2.CALIB_CB_EXHAUSTIVE | cv2.CALIB_CB_ACCURACY
    ok, c = cv2.findChessboardCornersSB(gray, (cols, rows), flags)
    return c.reshape(-1, 2).astype(np.float32) if ok else None


def pose_key(c, w, h):
    """보드가 화면 어디에 · 얼마나 크게 · 얼마나 기울어 있나 → 비슷한 장면을 또 찍지 않으려고"""
    x, y = c[:, 0].mean() / w, c[:, 1].mean() / h
    hull = cv2.convexHull(c)
    size = np.sqrt(cv2.contourArea(hull) / (w * h))
    tilt = np.linalg.norm(c[-1] - c[0]) / max(1.0, np.ptp(c[:, 0]) + np.ptp(c[:, 1]))
    return np.array([x, y, size * 2, tilt])


def solve(shots, size, cols, rows, square_mm):
    obj = board_points(cols, rows, square_mm)
    objs = [obj] * len(shots)
    rms, K, dist, _, _ = cv2.calibrateCamera(objs, [s.reshape(-1, 1, 2) for s in shots], size, None, None)
    # 너무 튀는 사진은 빼고 다시 (한두 장의 흔들린 사진이 전체를 망치지 않게)
    errs = []
    _, _, _, rv, tv = cv2.calibrateCamera(objs, [s.reshape(-1, 1, 2) for s in shots], size, K, dist,
                                          flags=cv2.CALIB_USE_INTRINSIC_GUESS)
    for s, r, t in zip(shots, rv, tv):
        p, _ = cv2.projectPoints(obj, r, t, K, dist)
        errs.append(float(np.sqrt(np.mean(np.sum((p.reshape(-1, 2) - s) ** 2, 1)))))
    errs = np.array(errs)
    keep = errs < max(1.0, 3 * np.median(errs))
    if keep.sum() >= 10 and keep.sum() < len(shots):
        shots = [s for s, k in zip(shots, keep) if k]
        rms, K, dist, _, _ = cv2.calibrateCamera([obj] * len(shots), [s.reshape(-1, 1, 2) for s in shots], size, None, None)
    return float(rms), K, dist.reshape(-1), len(shots), int((~keep).sum())


def save(label, size, rms, K, dist, n, dropped, extra):
    os.makedirs(OUT, exist_ok=True)
    w, h = size
    fx, fy, cx, cy = K[0, 0], K[1, 1], K[0, 2], K[1, 2]
    J = {
        "label": label, "width": w, "height": h,
        "fx": float(fx), "fy": float(fy), "cx": float(cx), "cy": float(cy),
        "dist": [float(d) for d in dist[:5]], "rms": rms, "shots": n, "dropped": dropped,
        "fov_h_deg": float(np.degrees(2 * np.arctan(w / (2 * fx)))),
        "fov_d_deg": float(np.degrees(2 * np.arctan(np.hypot(w, h) / (2 * np.hypot(fx, fy) / np.sqrt(2))))),
        "made": datetime.datetime.now().isoformat(timespec="seconds"), **extra,
    }
    path = os.path.join(OUT, f"webcam_{label}.intrinsics.json")
    json.dump(J, open(path, "w", encoding="utf-8"), ensure_ascii=False, indent=2)
    print(f"\n렌즈 값 ({w}×{h}): fx {fx:.1f} · fy {fy:.1f} · cx {cx:.1f} · cy {cy:.1f}")
    print(f"휘어짐 k1 {dist[0]:+.3f} · k2 {dist[1]:+.3f} · 가로 화각 {J['fov_h_deg']:.1f}° · 대각선 {J['fov_d_deg']:.1f}°")
    verdict = "좋음" if rms < 0.5 else ("쓸 만함" if rms < 1.0 else "다시 재기 권함 (보드가 흔들렸거나 휘었음)")
    print(f"다시 비춘 오차 {rms:.2f}px → {verdict} · 사진 {n}장 (튀어서 뺀 것 {dropped}장)")
    if abs(fx - fy) / fx > 0.03:
        print("  주의: fx와 fy가 3% 넘게 다릅니다 — 보드 칸이 정사각형인지, 인쇄 배율이 100%인지 확인")
    print(f"→ {path}")
    return path


def cmd_board(a):
    os.makedirs(OUT, exist_ok=True)
    px = 100                                     # 한 칸 100px → 300dpi A4에서 약 8.5mm. 인쇄는 "용지에 맞춤"으로 키워도 된다 (칸을 자로 재서 --square)
    W, H = (a.cols + 1) * px, (a.rows + 1) * px
    img = np.full((H + 2 * px, W + 2 * px), 255, np.uint8)
    for r in range(a.rows + 1):
        for c in range(a.cols + 1):
            if (r + c) % 2 == 0:
                img[px + r * px: px + (r + 1) * px, px + c * px: px + (c + 1) * px] = 0
    path = os.path.join(OUT, f"checkerboard_{a.cols}x{a.rows}.png")
    cv2.imwrite(path, img)
    print(f"→ {path}\n  안쪽 모서리 {a.cols}×{a.rows} (칸 {a.cols + 1}×{a.rows + 1}). A4 가로로 '용지에 맞춤' 인쇄 → 칸 한 변을 자로 재서 --square (mm)")
    print("  종이가 휘면 값이 틀어진다 → 하드보드 · 책 표지 같은 평평한 판에 붙일 것. 노트북 화면에 띄워도 된다(--square는 화면에서 잰 값)")


def cmd_list(a):
    api = cv2.CAP_DSHOW if platform.system() == "Windows" else (cv2.CAP_AVFOUNDATION if sys.platform == "darwin" else cv2.CAP_ANY)
    for i in range(8):
        cap = cv2.VideoCapture(i, api)
        if cap.isOpened():
            t0 = time.time()
            ok, img = cap.read()
            while not ok and time.time() - t0 < 2.0:          # 맥은 첫 장이 늦게 오는 카메라가 있다
                ok, img = cap.read()
            print(f"  {i}번: {'%d×%d' % (img.shape[1], img.shape[0]) if ok else '열리지만 화면 없음'}")
            cap.release()
    print("(이름은 OpenCV로 안 보인다 → 하나씩 꽂아 보며 번호를 확인하고 웹캠에 붙인 번호와 맞출 것)")


def cmd_capture(a):
    cap, img = open_cam(a.cam, a.width, a.height, a.fps)
    h, w = img.shape[:2]
    shot_dir = os.path.join(OUT, f"webcam_{a.label}_shots")
    os.makedirs(shot_dir, exist_ok=True)
    for f in os.listdir(shot_dir):                  # 지난번 사진과 섞이지 않게
        if f.endswith(".png"):
            os.remove(os.path.join(shot_dir, f))
    shots, keys, last = [], [], 0.0
    prev, calm = None, 0                           # 보드가 멈춰 있던 프레임 수 (흔들린 사진은 렌즈 값을 망친다)
    cover = np.zeros((h // 40 + 1, w // 40 + 1), bool)
    win = "webcam_intrinsics"                       # 창 이름은 영어로 (맥에서 한글 이름 창이 안 뜨는 경우가 있음)
    cv2.namedWindow(win, cv2.WINDOW_NORMAL)
    cv2.resizeWindow(win, 960, 540); cv2.moveWindow(win, 40, 40)
    cv2.setWindowProperty(win, cv2.WND_PROP_TOPMOST, 1)
    print(f"보드를 천천히 움직이세요: 가운데 · 네 구석 · 가까이 · 멀리 · 기울여서. {a.count}장이면 계산합니다. [Space] 지금 찍기 · [Enter] 지금 계산 · [Esc] 그만")
    while True:
        ok, img = cap.read()
        if not ok:
            continue
        gray = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY)
        c = find_corners(gray, a.cols, a.rows)
        view = img.copy()
        for y, x in zip(*np.nonzero(cover)):
            cv2.rectangle(view, (x * 40, y * 40), (x * 40 + 39, y * 40 + 39), (0, 160, 0), -1)
        view = cv2.addWeighted(img, 0.75, view, 0.25, 0)
        key = cv2.waitKey(1) & 0xFF
        take = False
        if c is not None:
            cv2.drawChessboardCorners(view, (a.cols, a.rows), c.reshape(-1, 1, 2), True)
            k = pose_key(c, w, h)
            far = all(np.linalg.norm(k - q) > 0.08 for q in keys)
            moved = np.abs(c - prev).mean() if prev is not None and prev.shape == c.shape else 99
            calm = calm + 1 if moved < 1.0 else 0       # 한 장 사이 1픽셀 안쪽으로만 움직임
            still = time.time() - last > 0.7 and calm >= 8   # 60fps 기준 약 0.13초 멈춤
            take = (far and still) or key == 32
        prev = c
        if c is None:
            calm = 0
        if take:
            calm = 0
            shots.append(c)
            keys.append(pose_key(c, w, h))
            last = time.time()
            cv2.imwrite(os.path.join(shot_dir, f"{len(shots):03d}.png"), img)
            for x, y in c.astype(int):
                cover[min(y // 40, cover.shape[0] - 1), min(x // 40, cover.shape[1] - 1)] = True
            cv2.rectangle(view, (0, 0), (w - 1, h - 1), (255, 255, 255), 12)
        msg = f"{len(shots)}/{a.count} shots  cover {100 * cover.mean():.0f}% (green)  {'BOARD OK' if c is not None else 'no board'}  [Enter] solve [Esc] quit"
        cv2.putText(view, msg, (20, 40), cv2.FONT_HERSHEY_SIMPLEX, 1.0, (0, 0, 0), 5)
        cv2.putText(view, msg, (20, 40), cv2.FONT_HERSHEY_SIMPLEX, 1.0, (255, 255, 255), 2)
        cv2.imshow(win, view)
        if key == 27:
            sys.exit("그만둠 (찍은 사진은 " + shot_dir + ")")
        if len(shots) >= a.count or (key == 13 and len(shots) >= 10):
            break
    cap.release()
    cv2.destroyAllWindows()
    if cover.mean() < 0.5:
        print(f"주의: 화면의 {100 * cover.mean():.0f}%만 덮었습니다 — 구석의 휘어짐이 덜 정확할 수 있음")
    rms, K, dist, n, dropped = solve(shots, (w, h), a.cols, a.rows, a.square)
    save(a.label, (w, h), rms, K, dist, n, dropped,
         {"camera_index": a.cam, "board": [a.cols, a.rows], "square_mm": a.square, "coverage": float(cover.mean()), "os": platform.system()})


def cmd_solve(a):
    files = sorted(glob.glob(os.path.join(a.folder, "*.png")) + glob.glob(os.path.join(a.folder, "*.jpg")))
    shots, size = [], None
    for p in files:
        g = cv2.imread(p, cv2.IMREAD_GRAYSCALE)
        size = (g.shape[1], g.shape[0])
        c = find_corners(g, a.cols, a.rows)
        if c is not None:
            shots.append(c)
    print(f"사진 {len(files)}장 중 보드 찾음 {len(shots)}장")
    if len(shots) < 10:
        sys.exit("오류: 보드가 보이는 사진이 10장 미만")
    rms, K, dist, n, dropped = solve(shots, size, a.cols, a.rows, a.square)
    save(a.label, size, rms, K, dist, n, dropped, {"board": [a.cols, a.rows], "square_mm": a.square, "from": a.folder})


def cmd_check(a):
    J = json.load(open(a.file, encoding="utf-8"))
    cap, img = open_cam(a.cam, J["width"], J["height"], a.fps)
    h, w = img.shape[:2]
    if (w, h) != (J["width"], J["height"]):
        print(f"주의: 잰 해상도 {J['width']}×{J['height']}와 지금 {w}×{h}가 다릅니다")
    K = np.array([[J["fx"], 0, J["cx"]], [0, J["fy"], J["cy"]], [0, 0, 1]])
    D = np.array(J["dist"])
    m1, m2 = cv2.initUndistortRectifyMap(K, D, None, K, (w, h), cv2.CV_16SC2)
    print("왼쪽 = 원래, 오른쪽 = 휘어짐 편 화면. 문틀 · 책상 모서리가 오른쪽에서 곧으면 OK. [Esc] 끝")
    while True:
        ok, img = cap.read()
        if not ok:
            continue
        und = cv2.remap(img, m1, m2, cv2.INTER_LINEAR)
        for x in range(0, w, w // 8):
            cv2.line(und, (x, 0), (x, h), (0, 255, 255), 1)
        for y in range(0, h, h // 6):
            cv2.line(und, (0, y), (w, y), (0, 255, 255), 1)
        both = np.hstack([img, und])
        cv2.imshow("check (Esc)", cv2.resize(both, (both.shape[1] // 2, both.shape[0] // 2)))
        if cv2.waitKey(1) & 0xFF == 27:
            break


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)

    def board_args(p):
        p.add_argument("--cols", type=int, default=9, help="안쪽 모서리 가로 개수 (기본 9)")
        p.add_argument("--rows", type=int, default=6, help="안쪽 모서리 세로 개수 (기본 6)")

    def cam_args(p):
        p.add_argument("--cam", type=int, default=0, help="웹캠 번호 (list로 확인)")
        p.add_argument("--fps", type=int, default=60)

    b = sub.add_parser("board", help="체커보드 그림 만들기"); board_args(b)
    sub.add_parser("list", help="연결된 웹캠 번호")
    c = sub.add_parser("capture", help="웹캠으로 찍고 계산"); board_args(c); cam_args(c)
    c.add_argument("--label", required=True, help="웹캠에 붙인 번호 · 이름 (예: kiyo1)")
    c.add_argument("--square", type=float, required=True, help="칸 한 변 (mm, 자로 잰 값)")
    c.add_argument("--width", type=int, default=1280); c.add_argument("--height", type=int, default=720)
    c.add_argument("--count", type=int, default=25, help="찍을 사진 수 (기본 25)")
    s = sub.add_parser("solve", help="사진 폴더로 계산"); board_args(s)
    s.add_argument("folder"); s.add_argument("--label", required=True); s.add_argument("--square", type=float, required=True)
    k = sub.add_parser("check", help="휘어짐 편 화면 보기"); cam_args(k); k.add_argument("file")
    a = ap.parse_args()
    {"board": cmd_board, "list": cmd_list, "capture": cmd_capture, "solve": cmd_solve, "check": cmd_check}[a.cmd](a)


if __name__ == "__main__":
    main()
