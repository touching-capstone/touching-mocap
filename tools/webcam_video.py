"""웹캠 영상 → 노트북 앱 (TCP 9871, 결정 0009 · 0019). 카메라 연결 확인 · 위치 측정 · 입장 미리보기 · 영상통화 화면용.

맥용 tools/webcam_send.py와 Windows용 ml/webcam/send_webcam.py가 같이 쓴다 (12/17: Windows용에는 영상 보내기가 없어 웹캠 화면이 안 떴다).
인식이 이미 읽은 장만 줄여서 보낸다 (웹캠을 또 열지 않음). 밀리면 버리고, 저장하지 않는다. 앱이 없거나 끊기면 1초마다 다시 붙는다.
폰은 여전히 정면만 영상을 보낸다 (와이파이가 몰려서, 0019). 웹캠은 같은 컴퓨터 안이라 세 대 다 보내도 된다.
형식 = Engine/Sources/PhoneVideoReceiver.cs: [길이 4][찍은 시각 8][카메라 번호 1][JPEG]
"""
import socket
import struct
import threading
import time

import cv2

VIDEO_PORT = 9871
FRONT = 1


class VideoSender(threading.Thread):
    """latest() → (장, 도착 시각, 장 번호) · link() → 인사 상태 (joined · samples) · cam = 카메라 번호 · lat = 늦음(초) · now = 프로그램의 시계"""

    def __init__(self, latest, link, cam, lat, now, host="127.0.0.1", fps=None, width=None, quality=70):
        super().__init__(daemon=True)
        self.latest, self.link, self.cam, self.lat, self.now, self.dst, self.q = latest, link, cam, lat, now, (host, VIDEO_PORT), quality
        self.fps = fps or (20 if cam == FRONT else 10)               # 정면은 영상통화에도 쓴다
        self.width = width or (640 if cam == FRONT else 480)
        self.run_flag, self.sock, self.sent, self.status, self.ms = True, None, 0, "영상 기다리는 중", 0.0

    def run(self):
        last_n, next_t = 0, self.now()
        while self.run_flag:
            t = self.now()
            if t < next_t:
                time.sleep(min(0.01, next_t - t))
                continue
            next_t = max(next_t + 1.0 / self.fps, t)
            link = self.link()
            if link is None or not link.joined:
                self.status = "영상: 인사 기다리는 중"
                continue
            img, t_arr, n = self.latest()
            if img is None or n == last_n:
                continue
            last_n = n
            if self.sock is None and not self.connect():
                next_t = self.now() + 1.0
                continue
            t0 = self.now()
            h = round(img.shape[0] * self.width / img.shape[1]) & ~1
            small = cv2.resize(img, (self.width, h), interpolation=cv2.INTER_AREA)
            ok, jpg = cv2.imencode(".jpg", small, [cv2.IMWRITE_JPEG_QUALITY, self.q])
            ms = (self.now() - t0) * 1000
            self.ms = 0.9 * self.ms + 0.1 * ms if self.sent else ms
            if not ok:
                continue
            samples = list(link.samples)
            shot = t_arr - self.lat + (min(samples)[1] if samples else 0.0)   # 노트북 시계 (Frame2D.Time과 같은 시계)
            data = jpg.tobytes()
            try:
                self.sock.sendall(struct.pack("<IdB", 9 + len(data), shot, self.cam) + data)
                self.sent += 1
                self.status = f"영상 {self.width}×{h} · {self.ms:.1f}ms"
            except OSError:                                          # 앱이 받지 않고 끊는다 = 다른 WEIV 앱이 9871을 잡고 있을 때가 많다
                self.close("영상: 앱이 안 받음, 다시 붙는 중 (WEIV가 두 개 켜져 있나요?)")
                next_t = self.now() + 1.0
        self.close("영상 끔")

    def connect(self):
        try:
            s = socket.create_connection(self.dst, timeout=0.5)
            s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            s.settimeout(0.5)                                        # 앱이 안 읽으면 기다리지 않고 끊는다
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
