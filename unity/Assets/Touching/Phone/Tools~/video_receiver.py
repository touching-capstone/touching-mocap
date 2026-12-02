"""#102 확인용 노트북 영상 수신기 (폰 → 노트북 TCP 9871). 파이썬 기본 기능만 사용, 설치할 것 없음.

B의 Unity 수신기가 나오기 전 폰 쪽 시험용이다. 형식은 Net/VideoSender.cs (#102 B 제안)와 같다:
  한 장 = [길이 4바이트][찍은 시각 8바이트(double)][카메라 번호 1바이트][JPEG], 리틀 엔디언, 길이 = 뒤에 오는 바이트 수

  python3 udp_receiver.py      # (다른 터미널) 관절 + 시계 맞추기. 이게 있어야 폰 시각이 이 맥 시계로 바뀌어 지연을 잴 수 있다
  python3 video_receiver.py    # 영상 받기. 1초마다 카메라별 fps · 장 크기 · 지연(찍음 → 도착)
  python3 video_receiver.py --show   # (OpenCV가 있으면) 창에 띄우기. 저장은 하지 않는다 (결정 0009)

지연은 "찍은 순간 → 이 맥에 도착"이다. 화면에 그리는 시간은 빠져 있어서, #102 통과 기준(노트북 화면까지 150ms)은
스톱워치를 찍어 폰 화면과 노트북 화면 숫자 차이로 한 번 더 확인한다.
"""
import socket
import struct
import sys
import threading
import time

PORT = 9871
now = time.perf_counter            # udp_receiver.py와 같은 시계 (폰 시계 맞추기의 기준)
HEAD = struct.Struct("<IdB")   # 길이 4 + 시각 8 + 카메라 1 = 13바이트

lock = threading.Lock()
stats = {}                          # 카메라 → {n, bytes, lat: [], addr}
latest = {}                         # 카메라 → 가장 최근 JPEG (--show 용, 메모리에만)


def recv_exact(conn, n):
    buf = bytearray()
    while len(buf) < n:
        chunk = conn.recv(n - len(buf))
        if not chunk:
            raise ConnectionError("연결 끊김")
        buf += chunk
    return bytes(buf)


def handle(conn, addr):
    conn.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
    print(f"[영상] 연결됨: {addr[0]}")
    try:
        while True:
            length, t, cam = HEAD.unpack(recv_exact(conn, HEAD.size))
            jpeg = recv_exact(conn, length - 9)
            arrived = now()
            with lock:
                s = stats.setdefault(cam, {"n": 0, "bytes": 0, "lat": [], "addr": addr[0]})
                s["n"] += 1
                s["bytes"] += len(jpeg)
                s["addr"] = addr[0]
                lat = (arrived - t) * 1000
                if -1000 < lat < 10000:          # 시계를 맞췄을 때만 말이 되는 값
                    s["lat"].append(lat)
                latest[cam] = jpeg
    except (ConnectionError, OSError) as e:
        print(f"[영상] 끊김: {addr[0]} ({e})")
    finally:
        conn.close()


def report():
    while True:
        time.sleep(1)
        with lock:
            if not stats:
                print("  (아직 영상 없음)")
            for cam in sorted(stats):
                s = stats[cam]
                kb = s["bytes"] / 1024 / s["n"] if s["n"] else 0
                lat = (f"지연 평균 {sum(s['lat']) / len(s['lat']):.0f}ms (최소 {min(s['lat']):.0f} · 최대 {max(s['lat']):.0f})"
                       if s["lat"] else ("지연 -- (시계 안 맞음: udp_receiver.py를 켜고 폰에서 관절 보내기를 먼저)" if s["n"] else "지연 --"))
                print(f"  카메라 {cam} {s['addr']} · {s['n']}fps · {kb:.0f}KB/장 · {lat}")
                s["n"] = 0; s["bytes"] = 0; s["lat"] = []


def show_loop():
    try:
        import cv2
        import numpy as np
    except ImportError:
        print("[영상] --show는 OpenCV(cv2)와 numpy가 필요해요. 숫자만 출력합니다.")
        return
    while True:
        with lock:
            frames = dict(latest)
        for cam, jpeg in frames.items():
            img = cv2.imdecode(np.frombuffer(jpeg, np.uint8), cv2.IMREAD_COLOR)
            if img is not None:
                cv2.imshow(f"camera {cam}", img)
        if cv2.waitKey(10) == 27:
            break


def main():
    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("0.0.0.0", PORT))
    srv.listen(4)
    print(f"[영상 수신기] TCP {PORT}에서 기다리는 중 (폰 앱 노트북 주소는 관절과 같게)")
    threading.Thread(target=report, daemon=True).start()

    def accept():
        while True:
            conn, addr = srv.accept()
            threading.Thread(target=handle, args=(conn, addr), daemon=True).start()

    if "--show" in sys.argv:
        threading.Thread(target=accept, daemon=True).start()
        show_loop()                      # 창은 메인 스레드에서
    else:
        accept()


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
