"""가짜 폰: 폰 없이 노트북 수신기(Engine/Sources/PhoneReceiver, #32)를 시험한다. 파이썬 기본 기능만 사용.

시계가 일부러 틀린 가짜 폰이 진짜 폰 앱과 같은 순서로 동작한다:
  Ping → Pong으로 시계 맞추기(1초에 4번) → 133점 Frame2D(709바이트)를 노트북 시계로 바꾼 촬영 시각과 함께 전송
형식은 Core/Capture/Frame2DCodec.cs, ClockSync.cs (결정 0004)와 같다. 바뀌면 같이 고친다.

  python3 tools/fake_phone.py                      # 같은 컴퓨터의 수신기로 카메라 1번 1대
  python3 tools/fake_phone.py --cams 1,2,3         # 폰 3대
  python3 tools/fake_phone.py --drop 0.1           # 10%를 일부러 안 보냄 (빠짐 표시 확인)
  python3 tools/fake_phone.py --host 192.168.0.12  # 다른 컴퓨터의 수신기로
  python3 tools/fake_phone.py --cams 1,2,3 --scene # 정답을 아는 3D 사람을 카메라 3대에서 본 2D로 보냄 (삼각측량 시험, fake_scene.py)

수신기에 이렇게 보이면 정상: fps ≈ --fps, 시계 ±1ms 안쪽, 지연 ≈ --process(폰 처리 시간)보다 조금 큼.
"""
import argparse
import math
import random
import socket
import struct
import threading
import time

PORT = 9870
KP = 133
F_HEAD = struct.Struct("<BBBBHIdHHHH4fH")   # 44바이트
PING = struct.Struct("<BBBBd")              # 12바이트
PONG = struct.Struct("<BBBBddd")            # 28바이트
C_MAGIC, F_MAGIC, VERSION = 0x43, 0x46, 1
W, H = 1920, 1440                           # 센서 가로 (결정 0006)
WINDOW = 16                                 # ClockSync.Window

now = time.perf_counter


def phone(cam, host, fps, offset, drop, process_ms, session, seconds, score, scene=None, noise=0.0):
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind(("", 0))  # Windows는 포트를 잡기 전에 recv하면 멈춘다 (WinError 10022, #132)
    sock.setblocking(False)
    dst = (host, PORT)
    phone_now = lambda: now() - offset      # 폰 시계는 노트북보다 offset초 느리다
    samples = []                            # (왕복, 차이) 최근 WINDOW개
    seq = sent = pongs = 0
    start = now()
    next_ping = next_frame = next_print = start
    while seconds <= 0 or now() - start < seconds:
        t = now()
        try:                                # Pong 받기
            while True:
                b = sock.recv(256)
                t3 = phone_now()
                if len(b) >= PONG.size and b[0] == C_MAGIC and b[1] == VERSION and b[2] == 1:
                    _, _, _, _, t0, t1, t2 = PONG.unpack_from(b)
                    rtt = (t3 - t0) - (t2 - t1)
                    if 0 <= rtt <= 1:
                        samples.append((rtt, ((t1 - t0) + (t2 - t3)) / 2))
                        del samples[:-WINDOW]
                        pongs += 1
        except (BlockingIOError, ConnectionRefusedError, ConnectionResetError):  # 받는 쪽이 꺼져 있을 때 (Windows는 10054)
            pass
        if t >= next_ping:
            next_ping += 0.25
            sock.sendto(PING.pack(C_MAGIC, VERSION, 0, cam, phone_now()), dst)
        if t >= next_frame:
            next_frame += 1 / fps
            seq += 1
            if random.random() >= drop:
                synced = bool(samples)
                rtt, off = min(samples) if synced else (0, 0)
                shot = phone_now() - process_ms / 1000          # 찍은 시각 (폰 시계)
                flags = 1 | (2 if synced else 0)
                head = F_HEAD.pack(F_MAGIC, VERSION, cam, flags, session, seq & 0xFFFFFFFF,
                                   shot + off if synced else shot,
                                   min(65535, round(rtt * 500 * 10)), min(65535, round(process_ms * 10)),
                                   W, H, 1450.0, 1450.0, W / 2, H / 2, KP)
                body = bytearray()
                if scene is not None:
                    # 정답 3D를 이 카메라에서 본 2D로. 찍은 시각은 진짜 시각(노트북 시계) → 카메라 3대가 같은 동작을 본다
                    pts = scene["pose"](t - process_ms / 1000)
                    for X in pts:
                        u, v, seen = scene["project"](scene["cam"], X)
                        if seen:
                            u += random.gauss(0, noise)
                            v += random.gauss(0, noise)
                        x, y = min(W, max(0, u)), min(H, max(0, v))
                        body += struct.pack("<HHB", round(x / W * 65535), round(y / H * 65535), round(score * 255) if seen else 0)
                else:
                    # 133점: 가운데에서 원을 그리며 움직이는 점들 (0번 = 코)
                    cx = W / 2 + 300 * math.sin(t * 1.5)
                    for i in range(KP):
                        a = i * 2 * math.pi / KP
                        x = min(W, max(0, cx + 200 * math.cos(a)))
                        y = min(H, max(0, H / 2 + 400 * math.sin(a)))
                        body += struct.pack("<HHB", round(x / W * 65535), round(y / H * 65535), round(score * 255))
                sock.sendto(head + bytes(body), dst)
                sent += 1
        if t >= next_print:
            next_print += 1
            state = f"시계 맞춤 ±{min(samples)[0] * 500:.2f}ms (차이 {min(samples)[1]:.3f}초)" if samples else f"시계 맞추는 중 (답 {pongs}) — 수신기가 켜져 있나요?"
            print(f"  가짜 폰 {cam}: 보냄 {sent}개 · {state}")
        time.sleep(0.001)


def main():
    p = argparse.ArgumentParser(description="가짜 폰 (폰 → 노트북 UDP 9870)")
    p.add_argument("--host", default="127.0.0.1", help="수신기 주소 (기본: 같은 컴퓨터)")
    p.add_argument("--cams", default="1", help="카메라 번호 목록, 예: 1,2,3")
    p.add_argument("--fps", type=float, default=30)
    p.add_argument("--offset", type=float, default=123.456, help="폰 시계가 틀린 정도 (초)")
    p.add_argument("--drop", type=float, default=0.0, help="일부러 안 보내는 비율 0~1")
    p.add_argument("--process", type=float, default=55.0, help="폰 처리 시간 흉내 (ms)")
    p.add_argument("--session", type=int, default=0)
    p.add_argument("--score", type=float, default=0.6, help="관절 신뢰도 0~1")
    p.add_argument("--seconds", type=float, default=0, help="이 시간 뒤에 끝냄 (0 = 계속)")
    p.add_argument("--scene", action="store_true", help="정답을 아는 3D 사람을 각 카메라에서 본 2D로 보낸다 (fake_scene.py, 카메라 1~3)")
    p.add_argument("--noise", type=float, default=2.0, help="--scene: 2D에 섞는 잡음 (px)")
    a = p.parse_args()
    cams = [int(c) for c in a.cams.split(",")]
    scenes = {}
    if a.scene:
        import fake_scene
        truth = {c["cam"]: c for c in fake_scene.cameras()}
        missing = [c for c in cams if c not in truth]
        if missing:
            raise SystemExit(f"--scene은 카메라 {sorted(truth)}만 됩니다 (없는 번호: {missing})")
        scenes = {c: {"pose": fake_scene.pose, "project": fake_scene.project, "cam": truth[c]} for c in cams}
    print(f"[가짜 폰] {a.host}:{PORT} 로 카메라 {cams} · {a.fps:.0f}fps · 시계 {a.offset}초 틀림 · 빠짐 {a.drop:.0%}  (끝내기: Ctrl+C)")
    threads = [threading.Thread(target=phone, daemon=True,
                                args=(c, a.host, a.fps, a.offset * c, a.drop, a.process, a.session, a.seconds, a.score,
                                      scenes.get(c), a.noise))
               for c in cams]
    for t in threads:
        t.start()
    try:
        while any(t.is_alive() for t in threads):
            time.sleep(0.2)
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
