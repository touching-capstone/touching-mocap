"""웹캠이 진짜 60fps로 들어오는지 확인 (#216, 결정 0025) — 모델 없이 카메라만. 맥·Windows 공통.

시연 PC에서 Kiyo X 2대를 OpenCV로 MJPG · 1280×720 · 60fps로 열고, 1초마다 카메라별로 실제 받은 장 수를 찍는다.
노출을 고정하면(--exposure) 어두워도 30fps로 떨어지지 않는지 본다 (자동 노출은 어두우면 한 장을 길게 찍어 30fps가 됨).

  Windows (Git Bash, D:/touching-mocap):
    .venv/Scripts/pip install opencv-python numpy        # 처음 한 번
    .venv/Scripts/python ml/webcam/cam_check.py --list   # 몇 번이 웹캠인지 (창에 번호가 뜸, 아무 키나 누르면 다음)
    .venv/Scripts/python ml/webcam/cam_check.py 0 1      # 자동 노출로 15초
    .venv/Scripts/python ml/webcam/cam_check.py 0 1 --exposure -7    # 노출 고정 (-7 = 약 7.8ms)
    .venv/Scripts/python ml/webcam/cam_check.py 0 1 --settings       # 드라이버 설정 창 (Windows만, 노출 직접 조절)
  맥:
    ~/.venvs/touching-coreml/bin/python ml/webcam/cam_check.py 0 1

  --show: 화면 보기 (그리기가 느려질 수 있어 숫자는 끄고 재는 게 정확) · --seconds 30 · --backend msmf (DirectShow 대신)

노출 값(Windows DirectShow): 2의 거듭제곱 초. -5 = 31ms(60fps 안 됨) · -6 = 15.6ms · -7 = 7.8ms · -8 = 3.9ms.
60fps는 한 장 16.7ms라 -6 이하여야 한다. 짧을수록 어두워짐 → 방을 밝게.
"""
import argparse
import statistics
import sys
import threading
import time

import cv2

W, H = 1280, 720


def backend(name):
    if sys.platform == "darwin":
        return cv2.CAP_AVFOUNDATION
    return {"dshow": cv2.CAP_DSHOW, "msmf": cv2.CAP_MSMF}[name]


def open_cam(index, a):
    cap = cv2.VideoCapture(index, backend(a.backend))
    if not cap.isOpened():
        return None
    cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*"MJPG"))   # 형식 → 크기 → fps 순서 (DirectShow는 순서가 중요)
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, W)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, H)
    cap.set(cv2.CAP_PROP_FPS, a.fps)
    cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)
    if a.exposure is not None:
        cap.set(cv2.CAP_PROP_AUTO_EXPOSURE, 0.25 if sys.platform != "darwin" else 0)   # 수동
        cap.set(cv2.CAP_PROP_EXPOSURE, a.exposure)
    if a.settings and sys.platform != "darwin":
        cap.set(cv2.CAP_PROP_SETTINGS, 1)   # 드라이버 설정 창
    return cap


def describe(cap):
    four = int(cap.get(cv2.CAP_PROP_FOURCC))
    four = "".join(chr((four >> (8 * i)) & 0xFF) for i in range(4)) if four > 0 else "?"
    return (f"{int(cap.get(cv2.CAP_PROP_FRAME_WIDTH))}×{int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))} {four} "
            f"요청fps {cap.get(cv2.CAP_PROP_FPS):.0f} · 자동노출 {cap.get(cv2.CAP_PROP_AUTO_EXPOSURE):g} · 노출 {cap.get(cv2.CAP_PROP_EXPOSURE):g}")


class Reader(threading.Thread):
    """카메라마다 따로 계속 읽는다 (한 대가 느려도 다른 대를 기다리지 않음)"""

    def __init__(self, index, cap):
        super().__init__(daemon=True)
        self.index, self.cap = index, cap
        self.count, self.gaps, self.img, self.alive = 0, [], None, True
        self.lock = threading.Lock()

    def run(self):
        last = None
        while self.alive:
            ok, img = self.cap.read()
            t = time.perf_counter()
            if not ok:
                continue
            with self.lock:
                self.count += 1
                if last is not None:
                    self.gaps.append((t - last) * 1000)
                self.img = img
            last = t

    def take(self):
        with self.lock:
            n, g = self.count, self.gaps
            self.count, self.gaps = 0, []
            return n, g


def list_cams(a):
    print("번호마다 열어 봄 (창에 번호가 보이면 그 번호가 그 카메라. 아무 키나 누르면 다음)")
    for i in range(a.max_index):
        cap = open_cam(i, a)
        if cap is None:
            continue
        ok, img = False, None
        for _ in range(20):
            ok, img = cap.read()
            if ok:
                break
        print(f"  {i}번: {'화면 옴' if ok else '열리지만 화면 없음'} · {describe(cap)}")
        if ok and not a.no_window:
            cv2.putText(img, f"{i}", (40, 160), cv2.FONT_HERSHEY_SIMPLEX, 5, (0, 255, 255), 10)
            cv2.imshow("cam_check --list", cv2.resize(img, (640, 360)))
            cv2.waitKey(0)
        cap.release()
    cv2.destroyAllWindows()


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("index", nargs="*", type=int, help="OpenCV 카메라 번호 (예: 0 1)")
    ap.add_argument("--list", action="store_true", help="몇 번이 어떤 카메라인지 보기")
    ap.add_argument("--max-index", type=int, default=6)
    ap.add_argument("--no-window", action="store_true", help="--list에서 창 없이 글자만")
    ap.add_argument("--fps", type=int, default=60)
    ap.add_argument("--exposure", type=float, help="노출 고정 값 (Windows 예: -7). 없으면 자동 노출")
    ap.add_argument("--settings", action="store_true", help="드라이버 설정 창 열기 (Windows)")
    ap.add_argument("--backend", default="dshow", choices=["dshow", "msmf"], help="Windows 카메라 방식 (기본 DirectShow)")
    ap.add_argument("--seconds", type=float, default=15)
    ap.add_argument("--show", action="store_true", help="화면 보기")
    a = ap.parse_args()

    print(f"OpenCV {cv2.__version__} · {sys.platform} · 방식 {a.backend if sys.platform != 'darwin' else 'avfoundation'}")
    if a.list:
        list_cams(a)
        return
    if not a.index:
        sys.exit("카메라 번호를 주세요 (예: 0 1). 모르면 --list")

    readers = []
    for i in a.index:
        cap = open_cam(i, a)
        if cap is None:
            sys.exit(f"오류: {i}번 카메라를 열 수 없음 (--list로 번호 확인)")
        print(f"  {i}번 열림: {describe(cap)}")
        readers.append(Reader(i, cap))
    for r in readers:
        r.start()

    print(f"\n{a.seconds:.0f}초 동안 1초마다 카메라별 실제 fps (60fps면 한 장 간격 16.7ms)")
    totals = {r.index: [] for r in readers}
    t0 = time.perf_counter()
    next_t = t0 + 1
    try:
        while time.perf_counter() - t0 < a.seconds:
            if a.show:
                for r in readers:
                    with r.lock:
                        img = r.img
                    if img is not None:
                        cv2.imshow(f"cam {r.index}", cv2.resize(img, (640, 360)))
                if cv2.waitKey(1) == 27:
                    break
            else:
                time.sleep(0.01)
            if time.perf_counter() >= next_t:
                next_t += 1
                parts = []
                for r in readers:
                    n, g = r.take()
                    if time.perf_counter() - t0 > 2:   # 처음 2초는 켜지는 중이라 빼고 평균
                        totals[r.index].append(n)
                    worst = f" · 가장 긴 간격 {max(g):.0f}ms" if g else ""
                    parts.append(f"{r.index}번 {n:3d}fps{worst}")
                print("  " + "  |  ".join(parts), flush=True)
    except KeyboardInterrupt:
        pass
    for r in readers:
        r.alive = False

    print("\n결과 (처음 2초 뺌)")
    for i, v in totals.items():
        if v:
            print(f"  {i}번: 평균 {statistics.mean(v):.1f}fps · 가장 낮은 1초 {min(v)}fps → {'60fps OK' if statistics.mean(v) >= 57 else '60fps 안 됨'}")
    time.sleep(0.1)
    for r in readers:
        r.cap.release()
    cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
