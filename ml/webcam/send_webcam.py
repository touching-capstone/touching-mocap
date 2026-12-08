"""웹캠 → RTMW-l → 폰처럼 노트북 앱으로 보내기 (#224, 결정 0025). 맥·Windows 공통.

학생 카메라 = 폰 1대(정면, 1번) + 웹캠 2대(2 왼쪽 뒤 · 3 오른쪽 뒤). 이 프로그램이 웹캠 몫을 한다.
B의 시험판 tools/webcam_send.py(맥 전용)를 가져와 다듬었다:
  웹캠 1280×720 60fps (OpenCV MJPG · 노출 고정) → 사람 칸(3:4, 1.25배)을 잘라 288×384
  → RTMW-l 384×288 (폰과 같은 모델) — Windows: ONNX Runtime + DirectML / 맥: Core ML(Neural Engine)
     · 새 장이 온 웹캠만 한 번에 묶어 계산하고, 다른 웹캠을 기다리지 않는다 (#216 원칙)
  → 렌즈 휨 펴기 (Frame2D에는 휨 값이 없어서 여기서 편다) + 렌즈 값(fx·fy·cx·cy) 같이 보냄
  → 찍은 시각 = 도착 시각 − 늦음
  → 인사(HELLO) · 시계 맞추기 → Frame2D 709바이트 UDP 9870 (tools/fake_phone.py와 같은 형식)
엔진은 이게 폰인지 웹캠인지 모른다 → 엔진 코드를 바꾸지 않는다.

  # 노트북 앱(Desktop)을 먼저 켠다. --webcam OpenCV번호=이름:카메라번호 (이름 = 렌즈 값 파일 이름)
  Windows:  .venv/Scripts/python ml/webcam/send_webcam.py --webcam 0=kiyo1:2 --webcam 1=kiyo2:3
  맥:       ~/.venvs/touching-coreml/bin/python ml/webcam/send_webcam.py --webcam 0=kiyo1:2 --webcam 1=kiyo2:3
  확인 번호를 켰으면 --code 1234 · 뼈대 보기 --show · 보내지 않고 모델만 --dry · 다른 컴퓨터로 --host 192.168.0.10

  렌즈 값: data/calibration/webcam_<이름>.intrinsics.json (tools/webcam_intrinsics.py, B) · 늦음: webcam_<이름>.latency.json
           없으면 추정치(초점 845px, 휨 없음)로 보낸다 → 3D가 덜 정확하니 화면에 경고를 띄운다
  모델:    Windows data/models/rtmw-l-384/end2end.onnx 또는 Phone/Models/rtmw-l-384x288.onnx · 맥 rtmw-l-384x288-img-ane.mlpackage
           (git 제외, 받는 법 ml/coreml/README.md)
           ONNX Runtime은 기본으로 FP16(16비트) 모델을 쓴다 — 아이폰 Neural Engine과 같은 정밀도, 그래픽카드에서 더 빠름.
           처음 켤 때 data/models/rtmw-l-384/<이름>-fp16.onnx를 만든다. 지금까지 방식(32비트)은 --fp32. 비교는 ml/webcam/check_fp16.py
  필요:    Windows pip install onnxruntime-directml opencv-python numpy onnx onnxconverter-common · 맥 opencv-python coremltools pillow

1초마다 웹캠별 실제 fps · 보낸 fps · 사람 보임 · 연결 상태와 계산 시간을 찍고, data/logs/webcam_*.csv에도 남긴다.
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

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
CAL = os.path.join(ROOT, "data", "calibration")
ONNX_CANDIDATES = ["data/models/rtmw-l-384/end2end.onnx", "unity/Assets/Touching/Phone/Models/rtmw-l-384x288.onnx"]
MLPACKAGE_CANDIDATES = ["data/models/rtmw-l-384/rtmw-l-384x288-img-ane.mlpackage", "data/models/rtmw-l-384/rtmw-l-384x288-img.mlpackage"]

# ── 형식: Core/Capture/Frame2DCodec.cs · ClockSync.cs · Hello.cs (tools/fake_phone.py · tools/webcam_send.py와 같음. 바뀌면 같이 고친다)
PORT, KP = 9870, 133
F_HEAD = struct.Struct("<BBBBHIdHHHH4fH")   # 44바이트 + 점 133 × 5바이트 = 709바이트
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
MEAN = np.array([123.675, 116.28, 103.53], np.float32)   # RGB (pipeline.json Normalize, to_rgb)
STD = np.array([58.395, 57.12, 57.375], np.float32)
GUESS_FOCAL_720 = 845.0                       # Kiyo X 대각선 약 82° → 720p 초점 추정 (B 실측 kiyo1 924 · kiyo2 868)

now = time.perf_counter
BONES = [(5, 7), (7, 9), (6, 8), (8, 10), (5, 6), (5, 11), (6, 12), (11, 12), (11, 13), (13, 15), (12, 14), (14, 16), (0, 5), (0, 6)]


class Framing:
    """사람을 따라가는 3:4 칸 (RtmwFraming.swift를 옮긴 것, tools/webcam_send.py와 같음). 웹캠은 돌리지 않으니 똑바로 좌표 = 센서 좌표"""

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


class Grabber(threading.Thread):
    """웹캠을 계속 읽어 가장 최근 한 장만 둔다 (쌓지 않음 — 밀리면 버린다). 새 장이 오면 계산 쪽을 깨운다"""

    def __init__(self, index, w, h, fps, exposure, backend, wake):
        super().__init__(daemon=True)
        api = cv2.CAP_AVFOUNDATION if sys.platform == "darwin" else (cv2.CAP_MSMF if backend == "msmf" else cv2.CAP_DSHOW)
        self.cap = cv2.VideoCapture(index, api)
        if not self.cap.isOpened():
            sys.exit(f"오류: 웹캠 {index}번을 열 수 없습니다 (ml/webcam/cam_check.py --list로 번호 확인)")
        self.cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*"MJPG"))   # 형식 → 크기 → fps 순서 (DirectShow는 순서가 중요)
        self.cap.set(cv2.CAP_PROP_FRAME_WIDTH, w); self.cap.set(cv2.CAP_PROP_FRAME_HEIGHT, h)
        self.cap.set(cv2.CAP_PROP_FPS, fps)
        self.cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)
        if exposure is not None:                       # 켤 때마다 넣는다 (웹캠에 남지만 USB를 뽑으면 풀릴 수 있음)
            self.cap.set(cv2.CAP_PROP_AUTO_EXPOSURE, 0.25 if sys.platform != "darwin" else 0)
            self.cap.set(cv2.CAP_PROP_EXPOSURE, exposure)
        self.w, self.h = int(self.cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(self.cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
        self.exposure = self.cap.get(cv2.CAP_PROP_EXPOSURE)
        self.lock, self.wake = threading.Lock(), wake
        self.img, self.t, self.n, self.run_flag = None, 0.0, 0, True

    def run(self):
        while self.run_flag:
            ok, img = self.cap.read()
            t = now()
            if not ok:
                continue
            with self.lock:
                self.img, self.t, self.n = img, t, self.n + 1
            self.wake.set()
        self.cap.release()

    def latest(self):
        with self.lock:
            return self.img, self.t, self.n


class Smoother:
    """도착 시각의 흔들림 다듬기: 고른 간격 줄에 붙이되 천천히 따라간다 (tools/webcam_send.py와 같음)"""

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
        self.status = "인사 중" if code is not None else "보내는 중"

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
                        self.status = "다시 인사 중"
                    elif not self.joined and got_nonce == self.nonce:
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
                        self.samples.append((rtt, ((t1 - t0) + (t2 - t3)) / 2))
                        del self.samples[:-WINDOW]
        except (BlockingIOError, ConnectionRefusedError, ConnectionResetError, OSError):
            pass                                       # Windows는 받는 쪽이 없으면 ConnectionResetError(10054)를 낸다
        if not self.joined:
            if t >= self.next_hello and not self.status.startswith("거절"):
                self.next_hello = t + 0.5
                self.sock.sendto(HELLO.pack(H_MAGIC, H_VERSION, 0, self.cam, self.room, self.code or 0, self.nonce), self.dst)
            return
        if t >= self.next_ping:
            self.next_ping = t + 0.25
            self.sock.sendto(PING.pack(C_MAGIC, VERSION, 0, self.cam, now()), self.dst)

    def clock(self):
        if not self.samples:
            return "시계 맞추는 중"
        return f"시계 ±{min(self.samples)[0] * 500:.1f}ms"

    def send(self, seq, shot, pts, found, w, h, K):
        if not self.joined:
            return False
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
        body = np.empty(KP, np.dtype([("x", "<u2"), ("y", "<u2"), ("s", "u1")]))
        body["x"], body["y"], body["s"] = np.round(x), np.round(y), np.round(s)
        try:
            self.sock.sendto(head + body.tobytes(), self.dst)
        except OSError:
            return False
        return True


def load_cal(label, w, h):
    """렌즈 값 (B가 잰 파일). 없으면 추정치 → 경고"""
    p = os.path.join(CAL, f"webcam_{label}.intrinsics.json")
    lat_p = os.path.join(CAL, f"webcam_{label}.latency.json")
    lat = json.load(open(lat_p, encoding="utf-8"))["latency_ms"] if os.path.exists(lat_p) else None
    if not os.path.exists(p):
        f = GUESS_FOCAL_720 * h / 720
        K = np.array([[f, 0, w / 2], [0, f, h / 2], [0, 0, 1]], np.float64)
        return K, np.zeros(5), lat, "추정치"
    c = json.load(open(p, encoding="utf-8"))
    if (c.get("width"), c.get("height")) != (w, h):
        sys.exit(f"오류: 렌즈 값 {p}은 {c.get('width')}×{c.get('height')}에서 잰 것인데 웹캠이 {w}×{h}로 열렸어요")
    K = np.array([[c["fx"], 0, c["cx"]], [0, c["fy"], c["cy"]], [0, 0, 1]], np.float64)
    return K, np.array(c["dist"], np.float64), lat, "파일"


def find(path, candidates):
    if path:
        return path
    for c in candidates:
        p = os.path.join(ROOT, c)
        if os.path.exists(p):
            return p
    return None


FP16_DIR = os.path.join(ROOT, "data", "models", "rtmw-l-384")


def fp16_of(src):
    """FP32 onnx → FP16 onnx (입력 · 출력은 32비트 그대로). 이미 있으면 그대로. Unity 폴더에는 만들지 않는다(에셋이 생김)"""
    dst = os.path.join(FP16_DIR, os.path.splitext(os.path.basename(src))[0] + "-fp16.onnx")
    if os.path.exists(dst) and os.path.getmtime(dst) >= os.path.getmtime(src):
        return dst
    try:
        import onnx
        from onnxconverter_common import float16
    except ImportError:
        print("[웹캠 보내기] ⚠️ FP16 모델을 만들 수 없어 32비트로 돌립니다 (pip install onnx onnxconverter-common)")
        return None
    print(f"[웹캠 보내기] FP16 모델 만드는 중 → {dst}", flush=True)
    os.makedirs(FP16_DIR, exist_ok=True)
    import warnings
    with warnings.catch_warnings():                   # 아주 작은 값을 1e-7로 자른다는 경고가 수십 줄 나온다 (결과에는 영향 없음)
        warnings.simplefilter("ignore")
        m = float16.convert_float_to_float16(onnx.load(src), keep_io_types=True)
    onnx.save(m, dst)
    return dst


class OrtRtmw:
    """ONNX Runtime (Windows DirectML · 그 밖 CUDA/CoreML/CPU). N장을 한 묶음으로 한 번에. 묶음 크기마다 세션을 따로 둔다(DirectML이 더 빠름)"""

    def __init__(self, path, most, cpu, fp32=False):
        import onnxruntime as ort
        half = None if fp32 else fp16_of(path)
        self.precision = "FP16" if half else "FP32"
        path = half or path
        self.ort, self.path = ort, path
        have = ort.get_available_providers()
        order = ["TensorrtExecutionProvider", "CUDAExecutionProvider", "DmlExecutionProvider", "CoreMLExecutionProvider"]
        picked = [p for p in order if p in have and not cpu]
        self.prov = picked[0] if picked else "CPUExecutionProvider"
        q = ort.SessionOptions(); q.log_severity_level = 3
        self.dim = ort.InferenceSession(path, q, providers=["CPUExecutionProvider"]).get_inputs()[0].shape[0]
        self.sessions = {}
        for n in range(1, most + 1):                   # 미리 만들고 데워 둔다 (중간에 만들면 그 사이 멈춤)
            self._session(n).run(None, {self.inp: np.zeros((n, 3, IN_H, IN_W), np.float32)})
        self.name = f"ONNX Runtime {ort.__version__} · {self.prov.replace('ExecutionProvider', '')} · {self.precision} · {os.path.basename(path)}"

    def _session(self, n):
        if n not in self.sessions:
            ort = self.ort
            so = ort.SessionOptions(); so.log_severity_level = 3
            if self.prov == "DmlExecutionProvider":    # DirectML 권장 설정
                so.enable_mem_pattern = False
                so.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
            if isinstance(self.dim, str):
                so.add_free_dimension_override_by_name(self.dim, n)
            providers = [self.prov, "CPUExecutionProvider"] if self.prov != "CPUExecutionProvider" else [self.prov]
            if self.prov == "CoreMLExecutionProvider":
                providers = [(self.prov, {"ModelFormat": "MLProgram", "MLComputeUnits": "ALL"}), "CPUExecutionProvider"]
            s = ort.InferenceSession(self.path, so, providers=providers)
            self.inp = s.get_inputs()[0].name
            outs = [o.name for o in s.get_outputs()]
            self.out = sorted(outs, key=lambda o: (0 if "x" in o.lower() else 1))   # simcc_x, simcc_y
            self.sessions[n] = s
        return self.sessions[n]

    def __call__(self, crops):
        x = np.stack(crops)[..., ::-1].astype(np.float32)          # BGR → RGB
        x = ((x - MEAN) / STD).transpose(0, 3, 1, 2)
        sx, sy = self._session(len(crops)).run(self.out, {self.inp: np.ascontiguousarray(x)})
        return [(sx[i], sy[i]) for i in range(len(crops))]


class CoreMlRtmw:
    """맥: 폰과 같은 ANE용 Core ML 모델. 입력이 사진 1장이라 N장은 차례로 (2장 12.4ms, #216)"""

    def __init__(self, path):
        import coremltools as ct
        from PIL import Image
        self.Image = Image
        self.m = ct.models.MLModel(path, compute_units=ct.ComputeUnit.CPU_AND_NE)
        spec = self.m.get_spec().description
        self.inp = spec.input[0].name
        outs = [o.name for o in spec.output]
        self.out = sorted(outs, key=lambda o: (0 if "x" in o.lower() else 1))
        self.name = f"Core ML Neural Engine · {os.path.basename(path)}"
        self([np.zeros((IN_H, IN_W, 3), np.uint8)])

    def __call__(self, crops):
        res = []
        for c in crops:
            o = self.m.predict({self.inp: self.Image.fromarray(cv2.cvtColor(c, cv2.COLOR_BGR2RGB))})
            res.append((np.asarray(o[self.out[0]], np.float32)[0], np.asarray(o[self.out[1]], np.float32)[0]))
        return res


def cut(img, crop):
    """칸을 잘라 288×384 (모자라는 곳은 검정)"""
    x, y, w, h = crop
    M = np.array([[IN_W / w, 0, -x * IN_W / w], [0, IN_H / h, -y * IN_H / h]], np.float32)
    return cv2.warpAffine(img, M, (IN_W, IN_H), flags=cv2.INTER_LINEAR, borderValue=(0, 0, 0))


def decode(sx, sy, crop):
    """SimCC → 133점 (센서 px, 모델 점수 그대로). SimCC는 한 픽셀을 2칸으로 나눔"""
    x, y, w, h = crop
    pts = np.empty((KP, 3), np.float32)
    pts[:, 0] = x + sx.argmax(1) * 0.5 * (w / IN_W)
    pts[:, 1] = y + sy.argmax(1) * 0.5 * (h / IN_H)
    pts[:, 2] = np.minimum(sx.max(1), sy.max(1))
    return pts


class Cam:
    """웹캠 1대 몫: 받기 · 사람 칸 · 렌즈 값 · 찍은 시각 · 보내기 · 숫자"""

    def __init__(self, spec, a, wake):
        try:
            idx, rest = spec.split("=")
            self.label, cam = rest.split(":")
            self.index, self.cam = int(idx), int(cam)
        except ValueError:
            sys.exit(f"오류: --webcam {spec} → 'OpenCV번호=이름:카메라번호' 형식 (예: 0=kiyo1:2)")
        self.grab = Grabber(self.index, a.width, a.height, a.fps, a.exposure, a.backend, wake)
        self.w, self.h = self.grab.w, self.grab.h
        self.K, self.dist, lat, self.cal_from = load_cal(self.label, self.w, self.h)
        self.lat = (a.latency if a.latency is not None else lat if lat is not None else 50.0) / 1000
        self.lat_from = "직접" if a.latency is not None else "파일" if lat is not None else "추정 50ms"
        self.link = None if a.dry else Link(self.cam, a.host, a.code, a.room)
        self.framing, self.smooth = Framing(self.w, self.h), Smoother(1 / a.fps)
        self.last_n, self.seq, self.view = 0, 0, None
        self.sec = {"grab0": 0, "sent": 0, "found": 0, "done": 0}

    def handle(self, img, t_arr, sx, sy, crop, show):
        pts = decode(sx, sy, crop)
        self.framing.update(pts, crop)
        found = pts[:17, 2].mean() >= PERSON_CONF
        und = pts.copy()                               # 렌즈 휨 펴기 → 같은 K의 휨 없는 카메라 좌표
        if self.dist.any():
            und[:, :2] = cv2.undistortPoints(pts[:, None, :2].astype(np.float64), self.K, self.dist, P=self.K).reshape(-1, 2)
        shot = self.smooth(t_arr) - self.lat           # 찍은 시각 (이 컴퓨터 시계) = 도착 − 늦음
        self.seq += 1
        sent = False
        if self.link:
            self.link.poll()
            sent = self.link.send(self.seq, shot, und, found, self.w, self.h, self.K)
        self.sec["done"] += 1; self.sec["sent"] += sent; self.sec["found"] += found
        if show:
            v = img.copy()
            x, y, w, h = map(int, crop)
            cv2.rectangle(v, (x, y), (x + w, y + h), (0, 200, 255), 2)
            for i, j in BONES:
                if pts[i, 2] >= CONF_RAW and pts[j, 2] >= CONF_RAW:
                    cv2.line(v, tuple(map(int, pts[i, :2])), tuple(map(int, pts[j, :2])), (0, 255, 0), 3)
            self.view = v


class Compute(threading.Thread):
    """새 장이 온 웹캠만 모아 한 번에 계산한다. 다른 웹캠을 기다리지 않는다 (한 대가 빠지거나 30fps로 떨어져도 나머지는 그대로)"""

    def __init__(self, cams, model, wake, show):
        super().__init__(daemon=True)
        self.cams, self.model, self.wake, self.show = cams, model, wake, show
        self.run_flag = True
        self.lock = threading.Lock()
        self.ms, self.sizes = [], []                   # 1초 동안의 계산 시간 · 묶음 크기

    def run(self):
        while self.run_flag:
            for c in self.cams:
                if c.link:
                    c.link.poll()
            ready = []
            for c in self.cams:
                img, t, n = c.grab.latest()
                if img is not None and n > c.last_n:
                    c.last_n = n
                    ready.append((c, img, t, c.framing.crop()))
            if not ready:
                self.wake.wait(0.01)
                self.wake.clear()
                continue
            t0 = now()
            outs = self.model([cut(img, crop) for _, img, _, crop in ready])
            ms = (now() - t0) * 1000
            for (c, img, t, crop), (sx, sy) in zip(ready, outs):
                c.handle(img, t, sx, sy, crop, self.show)
            with self.lock:
                self.ms.append(ms); self.sizes.append(len(ready))

    def take(self):
        with self.lock:
            ms, sizes = self.ms, self.sizes
            self.ms, self.sizes = [], []
        return ms, sizes


def pick_model(a, most):
    use = a.runtime
    if use == "auto":
        use = "coreml" if sys.platform == "darwin" and find(a.mlpackage, MLPACKAGE_CANDIDATES) else "ort"
    if use == "coreml":
        p = find(a.mlpackage, MLPACKAGE_CANDIDATES)
        if not p or not os.path.exists(p):
            sys.exit("오류: Core ML 모델이 없음 (ml/coreml/README.md)")
        return CoreMlRtmw(p)
    p = find(a.onnx, ONNX_CANDIDATES)
    if not p or not os.path.exists(p):
        sys.exit("오류: RTMW-l 384×288 onnx가 없음 — 받는 법 ml/coreml/README.md (zip 안의 end2end.onnx를 data/models/rtmw-l-384/에)")
    return OrtRtmw(p, most, a.cpu, a.fp32)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--webcam", action="append", required=True, help="OpenCV번호=이름:카메라번호 (예: 0=kiyo1:2). 여러 번")
    ap.add_argument("--host", default="127.0.0.1", help="노트북 앱 주소 (기본: 같은 컴퓨터)")
    ap.add_argument("--code", type=int, help="노트북 화면의 확인 번호 (주면 인사부터)")
    ap.add_argument("--room", type=int, default=0)
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=720)
    ap.add_argument("--fps", type=int, default=60)
    ap.add_argument("--exposure", default="-6" if sys.platform != "darwin" else "auto",
                    help="노출 고정 (Windows 기본 -6 = 15.6ms, 밝으면 -7). auto = 자동 노출 (어두우면 30fps로 떨어질 수 있음)")
    ap.add_argument("--backend", default="dshow", choices=["dshow", "msmf"], help="Windows 카메라 방식")
    ap.add_argument("--latency", type=float, help="늦음(ms)을 직접 줄 때. 기본: webcam_<이름>.latency.json, 없으면 50")
    ap.add_argument("--runtime", default="auto", choices=["auto", "ort", "coreml"], help="auto: 맥 Core ML, 그 밖 ONNX Runtime")
    ap.add_argument("--onnx"); ap.add_argument("--mlpackage")
    ap.add_argument("--cpu", action="store_true", help="ONNX Runtime을 CPU로 (느림, 시험용)")
    ap.add_argument("--fp32", action="store_true", help="ONNX Runtime을 32비트 모델로 (기본은 FP16)")
    ap.add_argument("--show", action="store_true", help="뼈대를 그린 웹캠 화면 (그리는 만큼 느려질 수 있음)")
    ap.add_argument("--dry", action="store_true", help="보내지 않고 모델만 돌린다")
    ap.add_argument("--seconds", type=float, default=0, help="이 시간 뒤 끝냄 (0 = 계속, Ctrl+C로 끝)")
    a = ap.parse_args()
    a.exposure = None if a.exposure == "auto" else float(a.exposure)

    print(f"[웹캠 보내기] {sys.platform} · OpenCV {cv2.__version__} · 모델 준비 중…", flush=True)
    model = pick_model(a, len(a.webcam))
    print(f"[웹캠 보내기] 계산: {model.name}")
    wake = threading.Event()
    cams = [Cam(s, a, wake) for s in a.webcam]
    if len({c.cam for c in cams}) != len(cams):
        sys.exit("오류: 카메라 번호가 겹쳐요 (예: 0=kiyo1:2 · 1=kiyo2:3)")
    for c in cams:
        warn = "  ⚠️ 렌즈 값 추정치 — 3D가 덜 정확함 (B의 렌즈 값 파일을 data/calibration/에)" if c.cal_from == "추정치" else ""
        print(f"[웹캠 보내기] 웹캠 {c.index}번 → 카메라 {c.cam} ({c.label}) · {c.w}×{c.h} · 노출 {c.grab.exposure:g}"
              f" · fx {c.K[0, 0]:.0f}({c.cal_from}) · 늦음 {c.lat * 1000:.0f}ms({c.lat_from})"
              + (" · 보내지 않음" if a.dry else f" → {a.host}:{PORT}") + warn)

    os.makedirs(os.path.join(ROOT, "data", "logs"), exist_ok=True)   # 시간이 갈수록 느려지는지 보려고 1초마다 기록 (git 제외)
    log_path = os.path.join(ROOT, "data", "logs", time.strftime("webcam_%m%d_%H%M%S.csv"))
    log = open(log_path, "w", encoding="utf-8")
    log.write("t,cam,cam_fps,sent_fps,person_pct,batch_ms_med,batch_ms_max,batch_avg,link\n")
    print(f"[웹캠 보내기] 기록 → {log_path}")

    for c in cams:
        c.grab.start()
    comp = Compute(cams, model, wake, a.show)
    comp.start()
    start = last = now()
    try:
        while a.seconds <= 0 or now() - start < a.seconds:
            if a.show:
                for c in cams:
                    if c.view is not None:
                        cv2.imshow(f"camera {c.cam}", cv2.resize(c.view, (640, 360)))
                if cv2.waitKey(15) & 0xFF == 27:
                    break
            else:
                time.sleep(0.05)
            if now() - last >= 1.0:
                dt, last = now() - last, now()
                ms, sizes = comp.take()
                med = float(np.median(ms)) if ms else 0.0
                mx = max(ms) if ms else 0.0
                avg = float(np.mean(sizes)) if sizes else 0.0
                parts = []
                for c in cams:
                    n = c.grab.n
                    cam_fps = (n - c.sec["grab0"]) / dt
                    sent_fps = c.sec["sent"] / dt if c.link else c.sec["done"] / dt
                    person = 100 * c.sec["found"] / max(1, c.sec["done"])
                    st = "보내지 않음" if not c.link else f"{c.link.status} · {c.link.clock()}"
                    parts.append(f"카메라{c.cam} {cam_fps:4.0f}fps → {'보냄' if c.link else '계산'} {sent_fps:3.0f} · 사람 {person:3.0f}% · {st}")
                    log.write(f"{time.time():.3f},{c.cam},{cam_fps:.1f},{sent_fps:.1f},{person:.0f},{med:.1f},{mx:.1f},{avg:.2f},{st}\n")
                    c.sec = {"grab0": n, "sent": 0, "found": 0, "done": 0}
                log.flush()
                print(f"{time.strftime('%H:%M:%S')}  " + "  |  ".join(parts) + f"  |  계산 {med:.1f}ms (최대 {mx:.0f}) · 묶음 평균 {avg:.1f}장", flush=True)
    except KeyboardInterrupt:
        pass
    comp.run_flag = False
    for c in cams:
        c.grab.run_flag = False
    time.sleep(0.2)
    log.close()
    cv2.destroyAllWindows()
    print("끝")


if __name__ == "__main__":
    main()
