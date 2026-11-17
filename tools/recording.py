"""폰 수신 녹화 파일(.tmr, #117)을 읽는 도구. 파이썬 기본 기능만 사용 (npz로 바꿀 때만 numpy 필요).

녹화는 Unity의 PhoneReceiverView 화면에서 "● 녹화 시작"으로 만든다 → data/recordings/rec_*.tmr (+ .json 요약).
형식은 Engine/Sources/PhoneRecording.cs, shared/schema/README.md "1-3. 녹화 파일"과 같다. 바뀌면 같이 고친다.

  python3 tools/recording.py info data/recordings/rec_....tmr            # 길이, 카메라별 프레임·빠짐·fps·시계 오차
  python3 tools/recording.py csv  data/recordings/rec_....tmr out.csv    # 프레임마다 한 줄 (133점 x, y, 신뢰도)
  python3 tools/recording.py npz  data/recordings/rec_....tmr out.npz    # 카메라별 배열 (numpy)
  python3 tools/recording.py send data/recordings/rec_....tmr            # 녹화를 UDP로 다시 보냄 (다른 컴퓨터의 수신기 시험)

다른 파이썬 코드에서:
  from recording import frames
  for f in frames("rec.tmr"): f["cam"], f["time"], f["kp"]  # kp = [(x_px, y_px, score 0~1)] × 133
"""
import argparse
import socket
import struct
import sys
import time

FILE_HEAD = struct.Struct("<4sHHd")          # 'TMR1', 판, 0, 녹화 시작 시각(노트북 시계)
REC_HEAD = struct.Struct("<dIHH")            # 받은 시각, 폰 IPv4, 포트, 길이
F_HEAD = struct.Struct("<BBBBHIdHHHH4fH")    # Frame2DCodec 머리 44바이트
PING = struct.Struct("<BBBBd")
F_MAGIC, C_MAGIC, KP, F_SIZE, PORT = 0x46, 0x43, 133, 709, 9870


def packets(path):
    """(받은 시각, 폰 주소, 패킷 바이트)를 차례로 준다. 끝이 잘린 파일은 잘린 곳까지만"""
    with open(path, "rb") as fp:
        head = fp.read(FILE_HEAD.size)
        if len(head) < FILE_HEAD.size or head[:4] != b"TMR1":
            raise ValueError(f"녹화 파일(.tmr)이 아닙니다: {path}")
        _, version, _, _ = FILE_HEAD.unpack(head)
        if version != 1:
            raise ValueError(f"녹화 파일 판이 다릅니다: {version}")
        while True:
            h = fp.read(REC_HEAD.size)
            if len(h) < REC_HEAD.size:
                return
            t, ip, _port, n = REC_HEAD.unpack(h)
            data = fp.read(n)
            if len(data) < n:
                return
            yield t, socket.inet_ntoa(struct.pack("<I", ip)), data


def start_clock(path):
    with open(path, "rb") as fp:
        return FILE_HEAD.unpack(fp.read(FILE_HEAD.size))[3]


def decode_frame(data):
    """Frame2D 패킷 → dict. 아니면 None"""
    if len(data) < F_SIZE or data[0] != F_MAGIC or data[1] != 1:
        return None
    (_, _, cam, flags, session, seq, t, clock_err, process, w, h, fx, fy, cx, cy, count) = F_HEAD.unpack_from(data)
    if count != KP or w == 0 or h == 0:
        return None
    kp = []
    for i in range(KP):
        x, y, s = struct.unpack_from("<HHB", data, 44 + i * 5)
        kp.append((x * w / 65535, y * h / 65535, s / 255))
    return {"cam": cam, "session": session, "seq": seq, "time": t, "person": bool(flags & 1), "synced": bool(flags & 2),
            "clock_err_ms": clock_err * 0.1, "process_ms": process * 0.1, "width": w, "height": h,
            "fx": fx, "fy": fy, "cx": cx, "cy": cy, "kp": kp}


def frames(path):
    """Frame2D만 차례로 준다. recv = 노트북이 받은 시각, time = 찍은 시각 (둘 다 노트북 시계, 초)"""
    for t, addr, data in packets(path):
        f = decode_frame(data)
        if f is not None:
            f["recv"] = t
            f["addr"] = addr
            yield f


def cmd_info(a):
    t0 = start_clock(a.file)
    cams, pings, last = {}, 0, t0
    for t, addr, data in packets(a.file):
        last = t
        if data[:1] == bytes([C_MAGIC]):
            pings += 1
            continue
        f = decode_frame(data)
        if f is None:
            continue
        c = cams.setdefault(f["cam"], {"n": 0, "first": f["seq"], "last": f["seq"], "lat": [], "err": [], "person": 0,
                                       "addr": addr, "w": f["width"], "h": f["height"], "fx": [], "t0": f["time"], "t1": f["time"]})
        c["n"] += 1
        c["last"] = f["seq"]
        c["t1"] = f["time"]
        c["person"] += f["person"]
        c["fx"].append(f["fx"])
        if f["synced"]:
            c["lat"].append((t - f["time"]) * 1000)
            c["err"].append(f["clock_err_ms"])
    secs = last - t0
    print(f"{a.file}\n  길이 {secs:.1f}초 · 카메라 {len(cams)}대 · 시계 패킷 {pings}개")
    for cam in sorted(cams):
        c = cams[cam]
        lost = max(0, c["last"] - c["first"] + 1 - c["n"])
        span = max(1e-9, c["t1"] - c["t0"])
        lat = f"지연 평균 {sum(c['lat']) / len(c['lat']):.0f}ms · 시계 ±{sum(c['err']) / len(c['err']):.1f}ms" if c["lat"] else "시계 못 맞춤"
        fx = f"fx {min(c['fx']):.0f}~{max(c['fx']):.0f}"
        print(f"  카메라 {cam} ({c['addr']}): {c['n']}장 · {(c['n'] - 1) / span:.1f}fps · 빠짐 {lost} ({lost / max(1, c['n'] + lost):.1%})"
              f" · 사람 잡힘 {c['person'] / c['n']:.0%} · {lat} · {c['w']}×{c['h']} · {fx}")
    if len(cams) >= 2:
        starts = [c["t0"] for c in cams.values()]
        ends = [c["t1"] for c in cams.values()]
        print(f"  모든 카메라가 같이 찍힌 구간: {min(ends) - max(starts):.1f}초")


def cmd_csv(a):
    n = 0
    with open(a.out, "w", encoding="utf-8") as out:
        cols = ["recv", "cam", "seq", "time", "synced", "person", "clock_err_ms", "process_ms", "width", "height", "fx", "fy", "cx", "cy"]
        out.write(",".join(cols + [f"{k}{i}" for i in range(KP) for k in ("x", "y", "s")]) + "\n")
        for f in frames(a.file):
            row = [f"{f['recv']:.6f}", str(f["cam"]), str(f["seq"]), f"{f['time']:.6f}", str(int(f["synced"])), str(int(f["person"])),
                   f"{f['clock_err_ms']:.1f}", f"{f['process_ms']:.1f}", str(f["width"]), str(f["height"]),
                   f"{f['fx']:.3f}", f"{f['fy']:.3f}", f"{f['cx']:.3f}", f"{f['cy']:.3f}"]
            for x, y, s in f["kp"]:
                row += [f"{x:.2f}", f"{y:.2f}", f"{s:.3f}"]
            out.write(",".join(row) + "\n")
            n += 1
    print(f"{n}줄 → {a.out}")


def cmd_npz(a):
    import numpy as np
    by_cam = {}
    for f in frames(a.file):
        by_cam.setdefault(f["cam"], []).append(f)
    out = {}
    for cam, fs in by_cam.items():
        out[f"cam{cam}_time"] = np.array([f["time"] for f in fs])
        out[f"cam{cam}_recv"] = np.array([f["recv"] for f in fs])
        out[f"cam{cam}_seq"] = np.array([f["seq"] for f in fs], dtype=np.uint32)
        out[f"cam{cam}_kp"] = np.array([f["kp"] for f in fs], dtype=np.float32)          # (프레임, 133, 3) = x_px, y_px, score
        out[f"cam{cam}_K"] = np.array([fs[-1][k] for k in ("fx", "fy", "cx", "cy")], dtype=np.float32)
        out[f"cam{cam}_size"] = np.array([fs[-1]["width"], fs[-1]["height"]])
    np.savez_compressed(a.out, **out)
    print(f"카메라 {sorted(by_cam)} → {a.out}  (키: camN_time, camN_recv, camN_seq, camN_kp, camN_K, camN_size)")


def cmd_send(a):
    """녹화 때와 같은 간격으로 UDP로 다시 보낸다. 받는 쪽 지연 숫자는 의미가 없다 (찍은 시각이 녹화 때 시계라서)"""
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    dst = (a.host, PORT)
    print(f"[녹화 다시 보내기] {a.file} → {a.host}:{PORT} · {a.speed}배속 {'· 반복' if a.loop else ''} (끝내기: Ctrl+C)")
    try:
        while True:
            t0, r0, n = start_clock(a.file), time.perf_counter(), 0
            for t, _addr, data in packets(a.file):
                wait = (t - t0) / a.speed - (time.perf_counter() - r0)
                if wait > 0:
                    time.sleep(wait)
                sock.sendto(data, dst)
                n += 1
            print(f"  {n}개 보냄")
            if not a.loop:
                break
    except KeyboardInterrupt:
        pass


def main():
    p = argparse.ArgumentParser(description="폰 수신 녹화 파일(.tmr) 도구")
    sub = p.add_subparsers(dest="cmd", required=True)
    s = sub.add_parser("info", help="요약 보기")
    s.add_argument("file")
    s.set_defaults(fn=cmd_info)
    s = sub.add_parser("csv", help="CSV로 바꾸기")
    s.add_argument("file")
    s.add_argument("out")
    s.set_defaults(fn=cmd_csv)
    s = sub.add_parser("npz", help="numpy 배열로 바꾸기")
    s.add_argument("file")
    s.add_argument("out")
    s.set_defaults(fn=cmd_npz)
    s = sub.add_parser("send", help="UDP로 다시 보내기")
    s.add_argument("file")
    s.add_argument("--host", default="127.0.0.1")
    s.add_argument("--speed", type=float, default=1.0)
    s.add_argument("--loop", action="store_true")
    s.set_defaults(fn=cmd_send)
    a = p.parse_args()
    try:
        a.fn(a)
    except (OSError, ValueError) as e:
        sys.exit(f"오류: {e}")


if __name__ == "__main__":
    main()
