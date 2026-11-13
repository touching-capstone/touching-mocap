"""#32 확인용 노트북 수신기 (폰 → 노트북 UDP 9870). 파이썬 기본 기능만 사용, 설치할 것 없음.

B의 Unity 수신기(Engine)가 나오기 전 확인용이고, 나중에 그 수신기의 정답 비교용으로도 쓴다.
형식은 Core/Capture/Frame2DCodec.cs, ClockSync.cs (결정 0004)와 같다. 바뀌면 같이 고친다.

  python3 udp_receiver.py          # 받기 (맥 주소를 출력 → 폰 앱에 입력)
  python3 udp_receiver.py --fake   # 같은 맥 안에 가짜 폰 1대를 같이 돌려 시험 (아이폰 없이)

1초마다 카메라별로: 받은 fps · 끊김(Seq 빠짐) · 시계 오차 · 지연(찍음 → 노트북 도착) · 폰 처리 시간 · 코 위치
지연은 폰이 노트북 시계로 바꿔 찍은 촬영 시각(Time)과 받은 시각의 차이라, 시계가 맞은 뒤에만 의미가 있다.
"""
import socket
import struct
import sys
import threading
import time

PORT = 9870
KP = 133

# Frame2D: 'F' ver cam flags | session seq | time | clockErr process w h | fx fy cx cy | n
F_HEAD = struct.Struct("<BBBBHIdHHHH4fH")   # 44바이트
F_SIZE = F_HEAD.size + KP * 5                 # 709
C_MAGIC, F_MAGIC, VERSION = 0x43, 0x46, 1
PING = struct.Struct("<BBBBd")                # 12바이트
PONG_TAIL = struct.Struct("<dd")              # t1, t2

now = time.perf_counter                       # 노트북 시계 (단조 시계, 초)


def decode(b):
    if len(b) < F_SIZE or b[0] != F_MAGIC or b[1] != VERSION:
        return None
    (_, _, cam, flags, session, seq, t, cerr, proc, w, h, fx, fy, cx, cy, n) = F_HEAD.unpack_from(b, 0)
    if n != KP or w == 0 or h == 0:
        return None
    pts = []
    for i in range(KP):
        x, y, s = struct.unpack_from("<HHB", b, F_HEAD.size + i * 5)
        pts.append((x * w / 65535, y * h / 65535, s / 255))
    return dict(cam=cam, person=bool(flags & 1), synced=bool(flags & 2), session=session, seq=seq, time=t,
                clock_err=cerr / 10, process=proc / 10, w=w, h=h, fx=fx, fy=fy, cx=cx, cy=cy, pts=pts)


class Cam:
    def __init__(self):
        self.n = 0; self.lost = 0; self.last_seq = None; self.lat = []; self.last = None; self.addr = None; self.pings = 0


def local_ips():
    ips = set()
    try:   # 기본 경로의 내 주소 (실제로 보내지는 않음)
        s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); s.connect(("10.255.255.255", 1)); ips.add(s.getsockname()[0]); s.close()
    except OSError:
        pass
    try:
        ips.update(a[4][0] for a in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET))
    except OSError:
        pass
    return sorted(i for i in ips if not i.startswith("127."))


def serve():
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind(("0.0.0.0", PORT))
    sock.settimeout(0.1)
    print(f"[수신기] 포트 {PORT}에서 기다리는 중 · 폰 앱에 넣을 맥 주소: {', '.join(local_ips()) or '(못 찾음)'}")
    print("         (처음이면 맥 방화벽 '허용'. 폰과 맥은 같은 와이파이)")
    cams = {}
    next_print = now() + 1
    pong = bytearray(28)
    while True:
        try:
            b, addr = sock.recvfrom(2048)
            t_recv = now()
        except socket.timeout:
            b = None
        if b:
            if len(b) >= PING.size and b[0] == C_MAGIC and b[1] == VERSION and b[2] == 0:   # Ping → 바로 Pong
                pong[0:12] = b[0:12]; pong[2] = 1
                PONG_TAIL.pack_into(pong, 12, t_recv, now())
                sock.sendto(pong, addr)
                cams.setdefault(b[3], Cam()).pings += 1
            else:
                f = decode(b)
                if f:
                    c = cams.setdefault(f["cam"], Cam())
                    c.addr = addr
                    if c.last_seq is not None and f["seq"] > c.last_seq + 1:
                        c.lost += f["seq"] - c.last_seq - 1
                    c.last_seq = f["seq"]; c.n += 1; c.last = f
                    if f["synced"]:
                        c.lat.append((t_recv - f["time"]) * 1000)
        if now() >= next_print:
            next_print += 1
            if not cams:
                print("  (아직 아무것도 안 옴)")
            for k in sorted(cams):
                c = cams[k]; f = c.last
                if f is None:
                    print(f"  카메라 {k}: Ping {c.pings}개만 옴 (관절 없음 — 폰에서 RTMW가 도는지 확인)"); c.pings = 0; continue
                nose = f["pts"][0]
                lat = (f"지연 평균 {sum(c.lat)/len(c.lat):.0f}ms (최소 {min(c.lat):.0f})" if c.lat else
                       "지연 -- (이번 1초에 받은 것 없음)" if c.n == 0 else "지연 -- (시계 맞추는 중)")
                print(f"  카메라 {k} {c.addr[0]} · {c.n}fps · 끊김 {c.lost} · 시계 {'±%.1fms' % f['clock_err'] if f['synced'] else '아직'}"
                      f" · {lat} · 폰 처리 {f['process']:.0f}ms · 사람 {'O' if f['person'] else 'X'}"
                      f" · 코 ({nose[0]:.0f},{nose[1]:.0f}) {nose[2]:.2f} / {f['w']}x{f['h']} · fx {f['fx']:.0f}")
                c.n = 0; c.lat = []; c.pings = 0


def fake_phone(offset=123.456, fps=30, jitter_ms=3):
    """가짜 폰: 시계가 offset초 틀린 폰이 133점 패킷과 Ping을 보낸다. 시계 맞추기·패킷 해석 시험용"""
    import random
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.settimeout(0.001)
    dst = ("127.0.0.1", PORT)
    phone_now = lambda: now() - offset
    best = None   # (rtt, offset)
    seq = 0
    next_ping = 0
    while True:
        t = phone_now()
        if t >= next_ping:
            next_ping = t + 0.25
            sock.sendto(PING.pack(C_MAGIC, VERSION, 0, 9, t), dst)
        try:
            b, _ = sock.recvfrom(64)
            t3 = phone_now()
            t0 = struct.unpack_from("<d", b, 4)[0]; t1, t2 = PONG_TAIL.unpack_from(b, 12)
            rtt = (t3 - t0) - (t2 - t1); off = ((t1 - t0) + (t2 - t3)) / 2
            if best is None or rtt < best[0]:
                best = (rtt, off)
        except socket.timeout:
            pass
        seq += 1
        shot = phone_now() - 0.03          # 30ms 전에 찍었다고 가정
        synced = best is not None
        tt = shot + best[1] if synced else shot
        head = F_HEAD.pack(F_MAGIC, VERSION, 9, 1 | (2 if synced else 0), 0, seq, tt,
                           int((best[0] * 500 if synced else 0) * 10), 300, 1920, 1440, 1340.0, 1340.0, 960.0, 720.0, KP)
        body = b"".join(struct.pack("<HHB", int(960 / 1920 * 65535), int(400 / 1440 * 65535), 128) for _ in range(KP))
        time.sleep(random.uniform(0, jitter_ms) / 1000)
        sock.sendto(head + body, dst)
        time.sleep(1 / fps)


if __name__ == "__main__":
    if "--fake" in sys.argv:
        threading.Thread(target=fake_phone, daemon=True).start()
        print("[가짜 폰] 카메라 9 · 시계 123.456초 틀림 · 30fps · 찍고 30ms 뒤 전송 → 지연 약 30ms, 시계 오차 1ms 미만이면 정상")
    try:
        serve()
    except KeyboardInterrupt:
        pass
