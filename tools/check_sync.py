"""폰과 웹캠의 찍은 시각이 얼마나 어긋났는지 보정용 녹화로 잰다 (읽기만 한다, 12/17).

  python tools/check_sync.py <rec_..._보정용.tmr>      # 옆에 같은 이름의 .cameras.json이 있어야 한다
폰 시각을 조금씩 밀어 보며 세 카메라가 가장 잘 맞는 자리를 찾는다. 나온 추천값 = webcam.json args의 --latency.
녹화 하나로는 10~20ms쯤 흔들린다 → 2~3개에서 비슷하게 나올 때만 바꾸고, 바꾼 뒤에는 위치를 다시 측정한다.
"""
import argparse, json, os, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from recording import frames

for s in (sys.stdout, sys.stderr):
    s.reconfigure(encoding="utf-8", errors="replace")
p = argparse.ArgumentParser(); p.add_argument("tmr"); p.add_argument("--phone", type=int, help="폰의 카메라 번호 (비우면 화면 크기로 찾음)")
p.add_argument("--latency", type=float, default=50, help="지금 쓰는 웹캠 늦음 (webcam.json args의 --latency, 없으면 50)")
a = p.parse_args()
rig = {c["cam"]: (np.array(c["R"]).reshape(3, 3), np.array(c["t"])) for c in json.load(open(os.path.splitext(a.tmr)[0] + ".cameras.json", encoding="utf-8"))["cameras"]}
cams = {}
for f in frames(a.tmr):
    if f["synced"] and f["cam"] in rig:
        cams.setdefault(f["cam"], []).append(f)
data = {}
for c, v in cams.items():
    v.sort(key=lambda f: f["time"]); f = v[0]
    kp = np.array([q["kp"][5:17] for q in v], float)
    kp[..., 0] = (kp[..., 0] - f["cx"]) / f["fx"]; kp[..., 1] = (kp[..., 1] - f["cy"]) / f["fy"]
    data[c] = (np.array([q["time"] for q in v]), kp, f["fx"], f["width"])
if len(data) < 3:
    sys.exit("카메라 3대가 다 찍힌 녹화가 아니에요")
phone = a.phone or next((c for c, d in data.items() if d[3] != 1280), None)
if phone not in data:
    sys.exit("폰을 못 찾았어요 → --phone 번호")
ref = next(c for c in data if c != phone)


def error(shift):
    """세 카메라가 다 본 점을 풀어 다시 비춘 오차(px)의 가운데 값"""
    t0 = data[ref][0][::6]
    A = np.zeros((len(t0), 12, 3, 3)); b = np.zeros((len(t0), 12, 3)); ok = np.ones((len(t0), 12), bool); seen = []
    for c, (t, kp, fx, _) in data.items():
        t = t + (shift / 1000 if c == phone else 0)
        j = np.clip(np.searchsorted(t, t0), 1, len(t) - 1)
        w = np.clip((t0 - t[j - 1]) / np.maximum(t[j] - t[j - 1], 1e-6), 0, 1)[:, None, None]
        q = kp[j - 1] * (1 - w) + kp[j] * w
        ok &= (np.minimum(kp[j - 1, :, 2], kp[j, :, 2]) >= 0.3) & (np.abs(t[j] - t0) < 0.06)[:, None]
        R, T = rig[c]
        d = np.concatenate([q[..., :2], np.ones_like(q[..., :1])], -1) @ R
        d /= np.linalg.norm(d, axis=-1, keepdims=True)
        M = np.eye(3) - d[..., None] * d[..., None, :]
        A += M; b += M @ (-R.T @ T); seen.append((R, T, q, fx))
    X = np.linalg.solve(A, b[..., None])[..., 0]; e = 0
    for R, T, q, fx in seen:
        v = X @ R.T + T
        e = e + np.hypot(v[..., 0] / v[..., 2] - q[..., 0], v[..., 1] / v[..., 2] - q[..., 1]) * fx / len(seen)
    return float(np.median(e[ok]))


shifts = list(range(-100, 101, 5)); es = [error(s) for s in shifts]
best = shifts[int(np.argmin(es))]
print(f"폰 = 카메라 {phone} · 지금 오차 {error(0):.2f}px · 폰을 {best:+d}ms 밀면 {min(es):.2f}px")
print(f"추천 --latency {max(0, a.latency + best):.0f} (지금 {a.latency:.0f})" if abs(best) >= 10 else "거의 맞아요. 바꾸지 않아도 돼요")
