"""웹캠 → RTMW → 폰처럼 노트북 엔진에 보내기 (시험용, 결정 0025 · #219). 맥 전용 (Core ML).
폰 1대 + 웹캠 2대가 실제로 3D를 만드는지 보려고 B가 만든 시험판이다. 진짜 보내기 프로그램(ml/webcam, A, Windows)은 이걸 가져다 다듬는다.

폰 앱과 같은 일을 한다:
  웹캠 1280×720 60fps → 사람 칸(3:4, 1.25배)을 잘라 288×384 → RTMW-l (Core ML, 폰과 같은 모델) → 133점
  → 렌즈 휨 펴기 (webcam_<label>.intrinsics.json — Frame2D에는 휨 값이 없어서 여기서 편다)
  → 찍은 시각 = 도착 시각 − 늦음 (webcam_<label>.latency.json), 고른 간격으로 다듬기
  → 인사(HELLO) · 시계 맞추기 → Frame2D 709바이트 UDP 9870 (tools/fake_phone.py와 같은 형식)
엔진은 이게 폰인지 웹캠인지 모른다 → 엔진 코드를 바꾸지 않는다.

  # 웹캠 2대: OpenCV 번호=렌즈 값 이름:카메라 번호. 1번 = 정면(세계 +Z 기준)이어야 한다. 나머지 번호는 이름표일 뿐
  # (12/8 시험 배치: 정면 웹캠 = 1, 왼쪽 폰 = 2(폰 앱에서 고름), 오른앞 웹캠 = 3). 노트북 앱을 먼저 켠다
  .venv/bin/python tools/webcam_send.py --webcam 1=kiyo1:1 --webcam 0=kiyo2:3
  .venv/bin/python tools/webcam_send.py --webcam 1=kiyo1:1 --webcam 0=kiyo2:3 --code 1234   # 노트북 화면의 확인 번호
  .venv/bin/python tools/webcam_send.py --webcam 1=kiyo1:1 --show                           # 뼈대를 그린 웹캠 화면 보기
  python tools/webcam_send.py --webcam 1=kiyo1:1 --webcam 0=kiyo2:3 --exposure -7      # Windows: 노출 고정 (어두워져도 60fps 유지)
  .venv/bin/python tools/webcam_send.py --webcam 1=kiyo1:1 --dry                            # 보내지 않고 모델만 (속도 · 인식 확인)

영상통화용 영상 (결정 0009 · 0019): 카메라 1번(정면) 웹캠은 이미 읽은 장을 작은 JPEG로 줄여 TCP 9871로도 보낸다
(폰 VideoSender와 같은 형식). 같은 웹캠을 다른 프로그램이 또 열면 60 → 30fps로 떨어져서(12/9 측정) 이 길로 넘긴다.
인식과 다른 스레드에서 돌고, 인사 승인 뒤에만 보낸다. --video 0 = 끔, --video-fps · --video-width로 조절

필요: .venv에 opencv · numpy · coremltools · pillow, 모델 data/models/rtmw-l-384/rtmw-l-384x288-img.mlpackage (ml/coreml/README.md)
"""
import argparse
import json
import os
import random
import socket
import struct
import sys
import threading
import time

import cv2
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CAL = os.path.join(ROOT, "data", "calibration")
MODEL = os.path.join(ROOT, "data", "models", "rtmw-l-384", "rtmw-l-384x288-img.mlpackage")

# ── 형식: Core/Capture/Frame2DCodec.cs · ClockSync.cs · Hello.cs (tools/fake_phone.py와 같음. 바뀌면 같이 고친다)
PORT, KP = 9870, 133
VIDEO_PORT = 9871                         # Engine/Sources/PhoneVideoReceiver.cs: [길이 4][찍은 시각 8][카메라 번호 1][JPEG]
F_HEAD = struct.Struct("<BBBBHIdHHHH4fH")   # 44바이트
PING = struct.Struct("<BBBBd")
PONG = struct.Struct("<BBBBddd")
C_MAGIC, F_MAGIC, VERSION = 0x43, 0x46, 1
HELLO = struct.Struct("<BBBBIII")
ACK = struct.Struct("<BBBBBBHI")
H_MAGIC, H_VERSION = 0x48, 1
H_MESSAGE = {0: "연결됐어요", 1: "확인 번호가 달라요", 2: "이 카메라 번호는 다른 폰이 쓰고 있어요", 3: "방 번호가 달라요",
             4: "카메라 번호가 범위 밖", 5: "노트북과 다시 연결하는 중", 6: "폰 앱과 노트북 앱의 버전이 달라요"}
WINDOW = 16

# ── 모델 입력 · 사람 칸 (Phone/Plugins/iOS/RtmwFraming.swift와 같은 값)
IN_W, IN_H = 288, 384
ASPECT, PAD, EDGE_PAD, MIN_H_FRAC = IN_W / IN_H, 1.25, 0.2, 0.35
CONF_RAW, MIN_BODY, LOST_LIMIT, GROW, SHRINK = 3.0, 6, 3, 0.6, 0.12
SCORE_SCALE, PERSON_CONF = 10.0, 4.0          # PoseSender.scoreScale · personConf

now = time.perf_counter
BONES = [(5, 7), (7, 9), (6, 8), (8, 10), (5, 6), (5, 11), (6, 12), (11, 12), (11, 13), (13, 15), (12, 14), (14, 16), (0, 5), (0, 6)]


class Framing:
    """사람을 따라가는 3:4 칸 (RtmwFraming.swift를 옮긴 것). 웹캠은 돌리지 않으니 똑바로 좌표 = 센서 좌표"""

    def __init__(self, w, h):
        self.w, self.h, self.box, self.lost = w, h, None, 0

    def full(self):
        h = max(self.h, self.w / ASPECT); w = h * ASPECT
        return ((self.w - w) / 2, (self.h - h) / 2, w, h)

    def crop(self):
        return self.box or self.full()

    def _shape(self, x, y, w, h, scale):
        hh = max(h, w / ASPECT) * scale
        hh = max(hh, max(self.w, self.h) * MIN_H_FRAC)
        ww = hh * ASPECT
        return (x + w / 2 - ww / 2, y + h / 2 - hh / 2, ww, hh)

    def _fit(self, r):
        x, y, w, h = r
        if h >= self.full()[3]:
            return None
        x = min(max(x, 0), self.w - w) if w <= self.w else (self.w - w) / 2
        y = min(max(y, 0), self.h - h) if h <= self.h else (self.h - h) / 2
        return (x, y, w, h)

    def update(self, pts, used):
        ux, uy, uw, uh = used
        ok = pts[:, 2] >= CONF_RAW
        if ok[:17].sum() < MIN_BODY:
            self.lost += 1
            if self.lost >= LOST_LIMIT:
                self.box = None
            return
        self.lost = 0
        p = pts[ok]
        x0, y0, x1, y1 = p[:, 0].min(), p[:, 1].min(), p[:, 0].max(), p[:, 1].max()
        mx, my = uw * 0.03, uh * 0.03
        w, h = x1 - x0, y1 - y0
        ex, ey = w * EDGE_PAD, h * EDGE_PAD
        if (p[:, 0] < ux + mx).any(): x0 -= ex
        if (p[:, 0] > ux + uw - mx).any(): x1 += ex
        if (p[:, 1] < uy + my).any(): y0 -= ey
        if (p[:, 1] > uy + uh - my).any(): y1 += ey
        t = self._shape(x0, y0, x1 - x0, y1 - y0, PAD)
        if self.box:
            bx, by, bw, bh = self.box
            def step(cur, tgt, out): return cur + (tgt - cur) * (GROW if out else SHRINK)
            l = step(bx, t[0], t[0] < bx); r = step(bx + bw, t[0] + t[2], t[0] + t[2] > bx + bw)
            top = step(by, t[1], t[1] < by); bot = step(by + bh, t[1] + t[3], t[1] + t[3] > by + bh)
            t = self._shape(l, top, r - l, bot - top, 1.0)
        self.box = self._fit(t)


def lock_exposure(cap, index, exposure, gain):
    """자동 노출 끄고 고정 (12/8 kiyo3: 사람이 들어와 어두워지면 노출이 1/60초를 넘어 30fps로 떨어졌다).
    값은 OpenCV(DirectShow) 단위 = 2의 지수 초: -7 = 1/128초, -6 = 1/64초. 60fps는 -6 이하여야 한다.
    Windows(DirectShow)에서만 된다. 맥 OpenCV(AVFoundation)는 노출 조절이 없다 (12/8 확인: set이 모두 False)."""
    if sys.platform == "darwin":
        print(f"[웹캠 {index}] 맥에서는 노출 고정이 안 됩니다 (OpenCV가 지원 안 함) → 조명을 밝게 하거나 웹캠 설정 앱으로 고정하세요")
        return
    if exposure is not None:
        ok_auto = cap.set(cv2.CAP_PROP_AUTO_EXPOSURE, 0.25)        # DirectShow: 0.25 = 수동, 0.75 = 자동
        ok_exp = cap.set(cv2.CAP_PROP_EXPOSURE, exposure)
        print(f"[웹캠 {index}] 노출 고정 {exposure:g} (= 1/{2 ** -exposure:.0f}초): 자동 끄기 {'됨' if ok_auto else '안 됨'}, "
              f"값 {'됨' if ok_exp else '안 됨'} → 지금 값 {cap.get(cv2.CAP_PROP_EXPOSURE):g}")
    if gain is not None:
        ok = cap.set(cv2.CAP_PROP_GAIN, gain)
        print(f"[웹캠 {index}] 밝기 증폭(gain) {gain:g}: {'됨' if ok else '안 됨'} → 지금 값 {cap.get(cv2.CAP_PROP_GAIN):g}")


class Grabber(threading.Thread):
    """웹캠을 계속 읽어 가장 최근 한 장만 둔다 (쌓지 않음 — 밀리면 버린다)"""

    def __init__(self, index, w, h, fps, exposure=None, gain=None):
        super().__init__(daemon=True)
        self.cap = cv2.VideoCapture(index, cv2.CAP_AVFOUNDATION if sys.platform == "darwin" else cv2.CAP_DSHOW)
        if not self.cap.isOpened():
            sys.exit(f"오류: 웹캠 {index}번을 열 수 없습니다")
        self.cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*"MJPG"))
        self.cap.set(cv2.CAP_PROP_FRAME_WIDTH, w); self.cap.set(cv2.CAP_PROP_FRAME_HEIGHT, h)
        self.cap.set(cv2.CAP_PROP_FPS, fps)
        if exposure is not None or gain is not None:
            lock_exposure(self.cap, index, exposure, gain)
        self.lock, self.cond = threading.Lock(), threading.Condition()
        self.img, self.t, self.n, self.run_flag = None, 0.0, 0, True
        self.index, self.size, self.bad = index, (h, w), 0       # 크기가 바뀐 장 수 (다른 프로그램이 같은 웹캠을 다른 해상도로 열면)

    def run(self):
        while self.run_flag:
            ok, img = self.cap.read()
            t = now()
            if not ok:
                continue
            if img.shape[:2] != self.size:                            # 렌즈 값(1280×720 기준)과 안 맞는 장은 버린다 → 3D가 틀어지지 않게
                if self.bad % 300 == 0:
                    print(f"[웹캠 {self.index}] 경고: 화면 크기가 {img.shape[1]}×{img.shape[0]}로 바뀜 (기대 {self.size[1]}×{self.size[0]}) "
                          f"— 다른 프로그램(영상통화 등)이 이 웹캠을 열었나요? 이 장들은 버립니다")
                self.bad += 1
                continue
            with self.cond:
                self.img, self.t, self.n = img, t, self.n + 1
                self.cond.notify_all()

    def latest(self, after_n, timeout=0.2):
        with self.cond:
            self.cond.wait_for(lambda: self.n > after_n, timeout)
            return self.img, self.t, self.n


class Smoother:
    """도착 시각의 흔들림(맥에서 최대 8ms, #219) 다듬기: 고른 간격 줄에 붙이되 천천히 따라간다"""

    def __init__(self, period):
        self.p, self.s = period, None

    def __call__(self, t):
        if self.s is None or t - self.s > 0.5 or t < self.s:
            self.s = t
            return t
        k = max(1, round((t - self.s) / self.p))
        pred = self.s + k * self.p
        self.s = pred + 0.1 * (t - pred)
        return self.s


class Link:
    """인사 · 시계 맞추기 · 전송 (fake_phone.py와 같은 순서). 웹캠 1대 = 카메라 번호 1개"""

    def __init__(self, cam, host, code, room):
        self.cam, self.dst, self.code, self.room = cam, (host, PORT), code, room
        self.sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.sock.bind(("", 0)); self.sock.setblocking(False)
        self.samples, self.session, self.joined = [], 0, code is None
        self.nonce = random.getrandbits(32) or 1
        self.next_hello = self.next_ping = 0.0
        self.hello_start = now()
        self.status = "인사 중" if code is not None else "보내는 중"
        self.lock = threading.Lock()

    def poll(self):
        t = now()
        try:
            while True:
                b = self.sock.recv(256)
                t3 = now()
                if len(b) >= ACK.size and b[0] == H_MAGIC and b[2] == 1:
                    _, _, _, got_cam, result, _, got_session, got_nonce = ACK.unpack_from(b)
                    if result == 5 and self.joined and self.code is not None:
                        self.joined, self.samples = False, []
                        self.nonce = random.getrandbits(32) or 1
                        self.hello_start, self.status = t, "다시 인사 중"
                    elif (not self.joined or self.session == 0) and got_nonce == self.nonce:
                        if result == 0:
                            self.joined, self.session, self.cam = True, got_session, got_cam
                            self.status = f"승인 · 세션 {got_session}"
                        else:
                            self.status = "거절: " + H_MESSAGE.get(result, str(result))
                    continue
                if len(b) >= PONG.size and b[0] == C_MAGIC and b[1] == VERSION and b[2] == 1:
                    _, _, _, _, t0, t1, t2 = PONG.unpack_from(b)
                    rtt = (t3 - t0) - (t2 - t1)
                    if 0 <= rtt <= 1:
                        with self.lock:
                            self.samples.append((rtt, ((t1 - t0) + (t2 - t3)) / 2))
                            del self.samples[:-WINDOW]
        except (BlockingIOError, ConnectionRefusedError, ConnectionResetError):
            pass
        if not self.joined:
            if t >= self.next_hello and not self.status.startswith("거절"):
                self.next_hello = t + 0.5
                self.sock.sendto(HELLO.pack(H_MAGIC, H_VERSION, 0, self.cam, self.room, self.code or 0, self.nonce), self.dst)
            return
        # 노트북 앱이 켜지는 순간에 인사하면 세션 번호가 아직 0이다 → 그대로 보내면 앱이 프레임을 다 버린다 (12/11). 번호를 받을 때까지 다시 묻는다
        if self.code is not None and self.session == 0 and t >= self.next_hello:
            self.next_hello = t + 1.0
            self.sock.sendto(HELLO.pack(H_MAGIC, H_VERSION, 0, self.cam, self.room, self.code, self.nonce), self.dst)
        if t >= self.next_ping:
            self.next_ping = t + 0.25
            self.sock.sendto(PING.pack(C_MAGIC, VERSION, 0, self.cam, now()), self.dst)

    def send(self, seq, shot, pts, found, w, h, K):
        if not self.joined:
            return False
        with self.lock:
            synced = bool(self.samples)
            rtt, off = min(self.samples) if synced else (0.0, 0.0)
        flags = (1 if found else 0) | (2 if synced else 0)
        process_ms = (now() - shot) * 1000
        head = F_HEAD.pack(F_MAGIC, VERSION, self.cam, flags, self.session, seq & 0xFFFFFFFF, shot + off,
                           min(65535, round(rtt * 500 * 10)), min(65535, max(0, round(process_ms * 10))),
                           w, h, K[0, 0], K[1, 1], K[0, 2], K[1, 2], KP)
        x = np.clip(pts[:, 0], 0, w) / w * 65535
        y = np.clip(pts[:, 1], 0, h) / h * 65535
        s = np.clip(pts[:, 2] / SCORE_SCALE, 0, 1) * 255
        body = b"".join(struct.pack("<HHB", int(round(a)), int(round(b)), int(round(c))) for a, b, c in zip(x, y, s))
        self.sock.sendto(head + body, self.dst)
        return True


class VideoSender(threading.Thread):
    """정면 웹캠 장을 영상통화용 작은 JPEG로 보낸다 (TCP 9871). 인식 스레드와 따로 돌고, 이미 읽은 장만 쓴다 (웹캠을 또 열지 않음).
    밀리면 버린다: 보낼 차례에 가장 최근 장 하나만 줄여서 보낸다. 노트북이 없거나 끊기면 1초마다 다시 붙는다"""

    def __init__(self, worker, host, fps, width, quality):
        super().__init__(daemon=True)
        self.w, self.dst, self.period, self.width, self.q = worker, (host, VIDEO_PORT), 1.0 / fps, width, quality
        self.run_flag, self.sock, self.sent, self.status, self.ms = True, None, 0, "영상 기다리는 중", 0.0

    def run(self):
        last_n, next_t = 0, now()
        while self.run_flag:
            t = now()
            if t < next_t:
                time.sleep(min(0.01, next_t - t))
                continue
            next_t = max(next_t + self.period, t)
            link, g = self.w.link, self.w.grab
            if link is None or not link.joined:
                self.status = "영상: 인사 기다리는 중"
                continue
            with g.cond:
                img, t_arr, n = g.img, g.t, g.n
            if img is None or n == last_n:
                continue
            last_n = n
            if self.sock is None and not self.connect():
                next_t = now() + 1.0
                continue
            t0 = now()
            h = round(img.shape[0] * self.width / img.shape[1]) & ~1
            small = cv2.resize(img, (self.width, h), interpolation=cv2.INTER_AREA)
            ok, jpg = cv2.imencode(".jpg", small, [cv2.IMWRITE_JPEG_QUALITY, self.q])
            self.ms = 0.9 * self.ms + 0.1 * (now() - t0) * 1000 if self.sent else (now() - t0) * 1000
            if not ok:
                continue
            with link.lock:
                off = min(link.samples)[1] if link.samples else 0.0
            shot = t_arr - self.w.lat + off                          # 노트북 시계 (Frame2D.Time과 같은 시계)
            data = jpg.tobytes()
            try:
                self.sock.sendall(struct.pack("<IdB", 9 + len(data), shot, self.w.cam) + data)
                self.sent += 1
                self.status = f"영상 {self.width}×{h} · {self.ms:.1f}ms"
            except OSError:
                self.close("영상: 끊김, 다시 붙는 중")
        self.close("영상 끔")

    def connect(self):
        try:
            s = socket.create_connection(self.dst, timeout=0.5)
            s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            s.settimeout(0.5)                                        # 노트북이 안 읽으면 기다리지 않고 끊는다
            self.sock = s
            return True
        except OSError:
            self.status = "영상: 노트북 앱(TCP 9871)을 찾는 중"
            return False

    def close(self, why):
        if self.sock is not None:
            try:
                self.sock.close()
            except OSError:
                pass
        self.sock, self.status = None, why


def load_cal(label):
    p = os.path.join(CAL, f"webcam_{label}.intrinsics.json")
    if not os.path.exists(p):
        sys.exit(f"오류: 렌즈 값이 없음 {p} — tools/webcam_intrinsics.py capture로 먼저 잰다")
    c = json.load(open(p, encoding="utf-8"))
    K = np.array([[c["fx"], 0, c["cx"]], [0, c["fy"], c["cy"]], [0, 0, 1]], np.float64)
    lat_p = os.path.join(CAL, f"webcam_{label}.latency.json")
    lat = json.load(open(lat_p, encoding="utf-8"))["latency_ms"] if os.path.exists(lat_p) else None
    return c, K, np.array(c["dist"], np.float64), lat


_MODEL, _MODEL_LOCK = None, threading.Lock()


def shared_model():
    """모델 하나를 웹캠들이 같이 쓴다 (따로 만들면 Neural Engine을 서로 뺏어 2대에 38ms씩 걸렸다 → 하나를 차례로)"""
    global _MODEL
    if _MODEL is None:
        import coremltools as ct
        _MODEL = ct.models.MLModel(MODEL, compute_units=ct.ComputeUnit.CPU_AND_NE)   # 맥 M1 Max 한 장 4.2ms (ALL 5.7ms)
    return _MODEL


def infer(model, img, crop):
    """칸을 잘라 288×384 → RTMW → 133점 (센서 px, 모델 점수 그대로)"""
    from PIL import Image
    x, y, w, h = crop
    M = np.array([[IN_W / w, 0, -x * IN_W / w], [0, IN_H / h, -y * IN_H / h]], np.float32)
    inp = cv2.warpAffine(img, M, (IN_W, IN_H), flags=cv2.INTER_LINEAR, borderValue=(0, 0, 0))
    pil = Image.fromarray(cv2.cvtColor(inp, cv2.COLOR_BGR2RGB))
    with _MODEL_LOCK:
        out = model.predict({"image": pil})
    sx, sy = np.asarray(out["simcc_x"], np.float32)[0], np.asarray(out["simcc_y"], np.float32)[0]
    ix, iy = sx.argmax(1), sy.argmax(1)
    pts = np.empty((KP, 3), np.float32)
    pts[:, 0] = x + ix * 0.5 * (w / IN_W)            # SimCC는 한 픽셀을 2칸으로 나눔
    pts[:, 1] = y + iy * 0.5 * (h / IN_H)
    pts[:, 2] = np.minimum(sx.max(1), sy.max(1))
    return pts


class Worker(threading.Thread):
    def __init__(self, spec, a):
        super().__init__(daemon=True)
        idx, rest = spec.split("=")
        self.label, cam = rest.split(":")
        self.index, self.cam = int(idx), int(cam)
        self.cal, self.K, self.dist, lat = load_cal(self.label)
        self.lat = (a.latency if a.latency is not None else lat if lat is not None else 50.0) / 1000
        self.w, self.h = self.cal["width"], self.cal["height"]
        self.grab = Grabber(self.index, self.w, self.h, a.fps, a.exposure, a.gain)
        self.link = None if a.dry else Link(self.cam, a.host, a.code, a.room)
        self.framing, self.smooth = Framing(self.w, self.h), Smoother(1 / 59.7)
        self.model = shared_model()
        self.a, self.run_flag = a, True
        self.view, self.stats = None, {"n": 0, "found": 0, "ms": [], "fps": 0.0}
        self.log = None                                             # main()이 넣는다: (파일, 잠금) — 1초마다 한 줄
        self.video = None                                           # main()이 넣는다: 이 웹캠이 영상통화용 영상도 보내면

    def run(self):
        self.grab.start()
        last_n, seq, t_print, n_print = 0, 0, now(), 0
        g_print, f_print, ms_sec, busy = 0, 0, [], 0.0
        while self.run_flag:
            if self.link:
                self.link.poll()
            img, t_arr, n = self.grab.latest(last_n)
            if img is None or n == last_n:
                continue
            last_n = n
            t_loop = now()
            shot = self.smooth(t_arr) - self.lat                   # 찍은 시각 (이 컴퓨터 시계) = 도착 − 늦음
            crop = self.framing.crop()
            t0 = now()
            pts = infer(self.model, img, crop)
            ms = (now() - t0) * 1000
            self.framing.update(pts, crop)
            found = pts[:17, 2].mean() >= PERSON_CONF
            und = pts.copy()                                        # 렌즈 휨 펴기 → 같은 K의 휨 없는 카메라 좌표
            und[:, :2] = cv2.undistortPoints(pts[:, None, :2].astype(np.float64), self.K, self.dist, P=self.K).reshape(-1, 2)
            seq += 1
            if self.link:
                self.link.poll()
                self.link.send(seq, shot, und, found, self.w, self.h, self.K)
            st = self.stats
            st["n"] += 1; st["found"] += found; st["ms"].append(ms); n_print += 1
            if len(st["ms"]) > 600:
                del st["ms"][:300]
            ms_sec.append(ms); f_print += found
            if self.a.show:
                v = img.copy()
                x, y, w, h = map(int, crop)
                cv2.rectangle(v, (x, y), (x + w, y + h), (0, 200, 255), 2)
                for i, j in BONES:
                    if pts[i, 2] >= CONF_RAW and pts[j, 2] >= CONF_RAW:
                        cv2.line(v, tuple(map(int, pts[i, :2])), tuple(map(int, pts[j, :2])), (0, 255, 0), 3)
                self.view = v
            busy += now() - t_loop
            if now() - t_print >= 1.0:
                dt = now() - t_print
                st["fps"] = n_print / dt
                if self.log:
                    f, lock = self.log
                    m = np.array(ms_sec) if ms_sec else np.array([0.0])
                    cam_fps = (self.grab.n - g_print) / dt
                    with lock:
                        f.write(f"{time.time():.3f},{self.cam},{cam_fps:.1f},{st['fps']:.1f},{np.median(m):.1f},{np.percentile(m, 90):.1f},{m.max():.1f},"
                                f"{1000 * busy / max(1, n_print):.1f},{100 * f_print / max(1, n_print):.0f},{self.link.status if self.link else 'dry'}\n")
                        f.flush()
                g_print, f_print, ms_sec, busy = self.grab.n, 0, [], 0.0
                t_print, n_print = now(), 0

    def line(self):
        st = self.stats
        ms = np.array(st["ms"][-120:]) if st["ms"] else np.array([0.0])
        link = "보내지 않음(--dry)" if not self.link else self.link.status + (f" · 시계 ±{min(self.link.samples)[0] * 500:.1f}ms" if self.link.samples else " · 시계 맞추는 중")
        return (f"  카메라 {self.cam} ({self.label}, 웹캠 {self.index}번): {st['fps']:.1f}fps · 모델 {np.median(ms):.1f}ms (p90 {np.percentile(ms, 90):.1f})"
                f" · 사람 {100 * st['found'] / max(1, st['n']):.0f}% · {link}"
                + (f" · {self.video.status} ({self.video.sent}장)" if self.video else ""))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--webcam", action="append", required=True, help="OpenCV번호=렌즈값이름:카메라번호 (예: 1=kiyo1:1). 1번 = 정면. 여러 번")
    ap.add_argument("--host", default="127.0.0.1", help="노트북 앱(수신기) 주소 (기본: 같은 컴퓨터)")
    ap.add_argument("--code", type=int, help="노트북 화면의 확인 번호 (주면 인사부터)")
    ap.add_argument("--room", type=int, default=0)
    ap.add_argument("--fps", type=int, default=60)
    ap.add_argument("--exposure", type=float, help="노출 고정 (자동 노출 끔, Windows만). 2의 지수 초: -7 = 1/128초 (60fps 유지 추천), -6 = 1/64초. 어두우면 --gain을 올리거나 조명")
    ap.add_argument("--gain", type=float, help="밝기 증폭 고정 (Windows만, 웹캠마다 범위가 다름 — 보통 0~255)")
    ap.add_argument("--latency", type=float, help="늦음(ms)을 직접 줄 때. 기본: webcam_<label>.latency.json, 없으면 50")
    ap.add_argument("--video", type=int, default=1, help="영상통화용 영상을 보낼 카메라 번호 (기본 1 = 정면, 0 = 보내지 않음)")
    ap.add_argument("--video-fps", type=float, default=20, help="영상통화용 영상 fps (기본 20)")
    ap.add_argument("--video-width", type=int, default=640, help="영상통화용 영상 너비 (기본 640 → 640×360)")
    ap.add_argument("--video-quality", type=int, default=70, help="JPEG 품질 (기본 70)")
    ap.add_argument("--show", action="store_true", help="뼈대를 그린 웹캠 화면")
    ap.add_argument("--dry", action="store_true", help="보내지 않고 모델만 돌린다")
    ap.add_argument("--seconds", type=float, default=0, help="이 시간 뒤 끝냄 (0 = 계속)")
    a = ap.parse_args()
    if not os.path.exists(MODEL):
        sys.exit(f"오류: 모델이 없음 {MODEL} (ml/coreml/README.md)")
    workers = [Worker(s, a) for s in a.webcam]
    os.makedirs(os.path.join(ROOT, "data", "logs"), exist_ok=True)              # 시간이 갈수록 느려지는지 보려고 1초마다 기록 (git 제외)
    log_path = os.path.join(ROOT, "data", "logs", time.strftime("webcam_%m%d_%H%M%S.csv"))
    log = (open(log_path, "w", encoding="utf-8"), threading.Lock())
    log[0].write("t,cam,cam_fps,sent_fps,model_ms_med,model_ms_p90,model_ms_max,loop_ms,person_pct,link\n")
    for w in workers:
        w.log = log
    print(f"[웹캠 보내기] 기록 → {log_path}")
    for w in workers:
        print(f"[웹캠 보내기] 웹캠 {w.index}번 → 카메라 {w.cam} ({w.label}) · fx {w.K[0, 0]:.0f} · 늦음 {w.lat * 1000:.1f}ms"
              + ("" if a.dry else f" → {a.host}:{PORT}"))
        w.start()
    video = None
    if a.video and not a.dry:
        vw = next((w for w in workers if w.cam == a.video), None)
        if vw is not None:
            video = VideoSender(vw, a.host, a.video_fps, a.video_width, a.video_quality)
            vw.video = video
            video.start()
            print(f"[웹캠 보내기] 영상통화용 영상: 카메라 {vw.cam} → {a.host}:{VIDEO_PORT} · {a.video_width}px · {a.video_fps:g}fps")
    start, next_print = now(), now() + 2
    try:
        while a.seconds <= 0 or now() - start < a.seconds:
            if a.show:
                for n, w in enumerate(workers):
                    if w.view is not None:
                        title = f"{w.label}  cam{w.cam} " + {1: "FRONT", 2: "LEFT-BACK", 3: "RIGHT-BACK"}.get(w.cam, "")
                        v = cv2.resize(w.view, (640, 360))
                        cv2.rectangle(v, (0, 0), (640, 36), (0, 0, 0), -1)
                        cv2.putText(v, title, (12, 26), cv2.FONT_HERSHEY_SIMPLEX, 0.8, (255, 255, 255), 2)
                        cv2.imshow(title, v)
                        if not getattr(w, "placed", False):
                            cv2.moveWindow(title, 40 + n * 660, 80)
                            w.placed = True
                if cv2.waitKey(15) & 0xFF == 27:
                    break
            else:
                time.sleep(0.05)
            if now() >= next_print:
                next_print += 2
                for w in workers:
                    print(w.line())
    except KeyboardInterrupt:
        pass
    for w in workers:
        w.run_flag = False; w.grab.run_flag = False
    if video:
        video.run_flag = False
    print("끝")
    for w in workers:
        print(w.line())


if __name__ == "__main__":
    main()
