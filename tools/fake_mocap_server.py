"""가짜 mocap.py — 폰 3대 없이 Unity 실시간 연결을 시험하는 재생기.

mocap.py와 똑같은 웹소켓 프로토콜(hello → pose 반복)로 기존 데이터를 다시 보낸다.

  python3 tools/fake_mocap_server.py Clips/bodycheck_무릎_1793110711.json
  python3 tools/fake_mocap_server.py recordings/mocap_20261028_120000.csv
  python3 tools/fake_mocap_server.py Clips/bodycheck_팔앞_1793110669.json --save-csv mocap_팔앞.csv

입력
  - bodycheck 클립(Clips/*.json): 17관절을 133점 배치로 옮기고 코·눈·귀는 머리 위치로 만든다
  - mocap.py 녹화 CSV(recordings/mocap_*.csv): 그대로 다시 보낸다
옵션
  --save-csv  : mocap.py 녹화 CSV 형식으로 저장만 하고 끝 (Unity에서 CSV 재생 시험용)
  --drop 0.1  : 매 프레임 관절을 10%씩 빼서 보냄 (카메라가 못 잡는 상황 흉내)
  --once      : 한 번만 재생 (기본은 반복)
필요: pip install websockets
"""
import argparse
import asyncio
import csv
import json
import random
import sys
from pathlib import Path

import numpy as np

# mocap.py skeleton.py와 같은 133점 이름 (COCO-WholeBody)
BODY = ["nose", "left_eye", "right_eye", "left_ear", "right_ear", "left_shoulder", "right_shoulder",
        "left_elbow", "right_elbow", "left_wrist", "right_wrist", "left_hip", "right_hip",
        "left_knee", "right_knee", "left_ankle", "right_ankle"]
FEET = ["left_big_toe", "left_small_toe", "left_heel", "right_big_toe", "right_small_toe", "right_heel"]
FINGERS = ["wrist"] + [f"{f}{k}" for f in ("thumb", "index", "middle", "ring", "pinky") for k in range(1, 5)]
JOINTS = (BODY + FEET + [f"face_{i}" for i in range(68)]
          + [f"left_hand_{n}" for n in FINGERS] + [f"right_hand_{n}" for n in FINGERS])
N = len(JOINTS)

# bodycheck 17관절 순서 (bodycheck_to_unity.py)
BC = ["root", "spine", "center_shoulder", "center_head", "top_head",
      "left_shoulder", "left_elbow", "left_wrist", "right_shoulder", "right_elbow", "right_wrist",
      "left_hip", "left_knee", "left_ankle", "right_hip", "right_knee", "right_ankle"]
DIRECT = {n: BODY.index(n) for n in BC if n in BODY}


def unit(v):
    n = np.linalg.norm(v)
    return v / n if n > 1e-9 else v


def from_bodycheck(path, source):
    """bodycheck 클립 → (시간 배열, (F,133,3) NaN 채움)."""
    c = json.loads(Path(path).read_text())
    ts, out = [], []
    for f in c["frames"]:
        v = np.array(f["vision"], float).reshape(17, 3)
        lid = f.get("lidar")
        if source != "vision" and lid and len(lid) == 51:
            L = np.array(lid, float).reshape(17, 3)
            v = L if source == "lidar" else np.column_stack([v[:, :2], L[:, 2]])
        P = np.full((N, 3), np.nan)
        for k, n in enumerate(BC):
            if n in DIRECT:
                P[DIRECT[n]] = v[k]
        ch, csh = v[3], v[2]
        left = unit(v[5] - v[8])                     # 오른쪽 어깨 → 왼쪽 어깨
        up = unit(ch - csh)
        fwd = unit(np.cross(left, up))               # 오른손 좌표계: 왼쪽 × 위 = 앞
        P[3], P[4] = ch + left * 0.075, ch - left * 0.075          # 귀 (가운데 = 머리 중심)
        P[0] = ch + fwd * 0.09                                     # 코
        P[1] = ch + fwd * 0.07 + left * 0.03 + up * 0.03           # 눈
        P[2] = ch + fwd * 0.07 - left * 0.03 + up * 0.03
        ts.append(f["t"])
        out.append(P)
    return np.array(ts), np.array(out)


def from_mocap_csv(path):
    with open(path, newline="") as f:
        rows = list(csv.reader(f))
    head = rows[0]
    names = [h[:-2] for h in head if h.endswith("_x")]
    if names != JOINTS:
        sys.exit("CSV 관절 이름이 skeleton.py와 다릅니다.")
    ti, x0 = head.index("t"), head.index(f"{JOINTS[0]}_x")
    ts, out = [], []
    for r in rows[1:]:
        if not r:
            continue
        vals = [float(v) if v not in ("", "None", "nan") else np.nan for v in r[x0:x0 + N * 3]]
        ts.append(float(r[ti]))
        out.append(np.array(vals).reshape(N, 3))
    return np.array(ts), np.array(out)


def save_csv(path, ts, X):
    with open(path, "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["t", "ncams", "spread_ms"] + [f"{n}_{ax}" for n in JOINTS for ax in "xyz"])
        for t, P in zip(ts, X):
            w.writerow([round(float(t - ts[0]), 4), 3, 0.0]
                       + [None if np.isnan(v) else round(float(v), 4) for v in P.ravel()])
    print(f"저장: {path} ({len(ts)}프레임)")


async def serve(ts, X, port, drop, once):
    try:
        from websockets.asyncio.server import serve as ws_serve
    except ImportError:
        from websockets import serve as ws_serve
    hello = json.dumps({"type": "hello", "joints": JOINTS, "bones": [], "idx": {}, "cams": []})
    clients = set()

    async def handler(ws, *_):
        clients.add(ws)
        print(f"Unity 접속 ({len(clients)})")
        try:
            await ws.send(hello)
            await ws.wait_closed()
        finally:
            clients.discard(ws)

    async with ws_serve(handler, "0.0.0.0", port):
        print(f"ws://127.0.0.1:{port} 에서 대기 중 (Unity MocapStreamClient Host=127.0.0.1, Port={port})")
        loop = asyncio.get_running_loop()
        while True:
            t0 = loop.time()
            for t, P in zip(ts, X):
                await asyncio.sleep(max(0.0, t0 + (t - ts[0]) - loop.time()))
                Q = P.copy()
                if drop > 0:
                    Q[np.random.rand(N) < drop] = np.nan
                used = np.where(np.isnan(Q[:, 0]), 0, 3)
                msg = json.dumps({"type": "pose", "t": float(t), "j": np.where(np.isnan(Q), None, Q.round(4)).tolist(),
                                  "used": used.tolist(), "ncams": 3, "spread_ms": 0.0, "lat_ms": 0.0,
                                  "fps": 0.0, "rec": False})
                for ws in list(clients):
                    try:
                        await ws.send(msg)
                    except Exception:
                        clients.discard(ws)
            if once:
                await asyncio.sleep(0.5)
                return


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("input", help="bodycheck 클립 JSON 또는 mocap.py 녹화 CSV")
    ap.add_argument("--source", choices=["vision", "lidar", "hybrid"], default="vision", help="bodycheck 입력일 때")
    ap.add_argument("--port", type=int, default=8765)
    ap.add_argument("--drop", type=float, default=0.0)
    ap.add_argument("--once", action="store_true")
    ap.add_argument("--save-csv")
    ap.add_argument("--seed", type=int, default=0)
    a = ap.parse_args()
    np.random.seed(a.seed)
    random.seed(a.seed)
    ts, X = from_mocap_csv(a.input) if a.input.endswith(".csv") else from_bodycheck(a.input, a.source)
    if a.save_csv:
        save_csv(a.save_csv, ts, X)
        return
    asyncio.run(serve(ts, X, a.port, a.drop, a.once))


if __name__ == "__main__":
    main()
