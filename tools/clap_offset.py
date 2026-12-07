"""녹화에서 카메라끼리 시각이 얼마나 어긋났나 재기 — 박수 (결정 0025, #219).
폰은 찍은 시각을 알지만 웹캠은 "도착 시각 − 잰 늦음"으로 짐작한다. 짐작이 틀린 만큼 3D가 어긋난다 (손 2m/s면 10ms에 2cm).
머리 위 박수를 여러 번 친 녹화에서 카메라마다 "손목 높이"가 오르내리는 모양을 맞춰, 기준 카메라(폰)에 비해 몇 ms 어긋났는지 구한다.
(손목 높이는 어느 옆에서 봐도 보인다. 두 손 사이 거리는 옆 카메라에서 깊이 방향이라 안 보여서 쓰지 않는다)
numpy만 필요 (.venv). 녹화는 Unity PhoneReceiverView "● 녹화 시작"으로 (웹캠도 Frame2D로 들어오면 같이 녹화된다).

  # 1번(폰) 기준으로 다른 카메라의 어긋남. 녹화 처음 10초 동안 "팔 벌려 뛰기"처럼 팔을 아래 → 머리 위로 휘둘러 박수 5~10번, 빠르게 (불규칙한 간격이면 더 좋음)
  .venv/bin/python tools/clap_offset.py data/recordings/rec_..._박수.tmr
  .venv/bin/python tools/clap_offset.py rec.tmr --ref 1 --start 0 --end 12
  # 시험: 녹화의 2번 카메라 시각을 일부러 +40ms 밀고 찾아지는지
  .venv/bin/python tools/clap_offset.py rec.tmr --test-shift 2:40

결과 읽기: "카메라 2: +35ms" = 2번의 찍은 시각이 실제보다 35ms 늦게 적혀 있다
  → 웹캠 보내기 프로그램의 늦음 값에 35ms를 더한다 (찍은 시각 = 도착 − 늦음 이므로 늦음이 커지면 시각이 당겨진다)
  상관이 0.6 아래면 박수가 잘 안 보인 것 → 다시 찍기
"""
import argparse
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from calibrate import load  # noqa: E402

LW, RW, LS, RS, LH, RH = 9, 10, 5, 6, 11, 12
STEP = 0.002          # 2ms 격자


def wrist_height(c, min_score=0.3):
    """손목 높이: (어깨 가운데 − 두 손목 평균) 세로 ÷ 몸통 길이. 클수록 손이 위. 옆에서 봐도 같은 모양. 안 보인 프레임은 nan"""
    xy, s = c["xy"], c["s"]
    sh = (xy[:, LS] + xy[:, RS]) / 2
    torso = np.linalg.norm(sh - (xy[:, LH] + xy[:, RH]) / 2, axis=1)
    up = sh[:, 1] - (xy[:, LW, 1] + xy[:, RW, 1]) / 2            # 화면 y는 아래가 + → 위로 갈수록 +
    ok = (s[:, LW] >= min_score) & (s[:, RW] >= min_score) & (torso > 1e-3)
    with np.errstate(invalid="ignore", divide="ignore"):
        g = up / torso
    g[~ok] = np.nan
    return g


def on_grid(t, y, grid):
    m = np.isfinite(y)
    if m.sum() < 10:
        return np.full(len(grid), np.nan)
    out = np.interp(grid, t[m], y[m])
    # 오래 안 보인 구간(0.15초 넘게 빈 곳)은 nan으로
    tm = t[m]
    idx = np.searchsorted(tm, grid).clip(1, len(tm) - 1)
    hole = (tm[idx] - tm[idx - 1]) > 0.15
    out[hole | (grid < tm[0]) | (grid > tm[-1])] = np.nan
    return out


def best_lag(a, b, max_lag):
    """corr(a(t), b(t + lag))가 가장 큰 lag (초). 변화량(미분)끼리 맞춘다 — 박수 순간이 뾰족하게 드러남"""
    da, db = np.diff(a), np.diff(b)
    n = int(round(max_lag / STEP))
    lags, cors = [], []
    for k in range(-n, n + 1):
        if k >= 0:
            x, y = da[:len(da) - k], db[k:]
        else:
            x, y = da[-k:], db[:len(db) + k]
        m = np.isfinite(x) & np.isfinite(y)
        if m.sum() < 200:
            continue
        xs, ys = x[m] - x[m].mean(), y[m] - y[m].mean()
        den = np.sqrt((xs ** 2).sum() * (ys ** 2).sum())
        lags.append(k); cors.append((xs * ys).sum() / den if den > 0 else 0)
    if not cors:
        return None, 0.0
    cors = np.array(cors); i = int(np.argmax(cors))
    lag = lags[i] * STEP
    if 0 < i < len(cors) - 1:                         # 꼭대기를 포물선으로 다듬기
        y0, y1, y2 = cors[i - 1], cors[i], cors[i + 1]
        d = y0 - 2 * y1 + y2
        if d < 0:
            lag += 0.5 * (y0 - y2) / d * STEP
    return lag, float(cors[i])


def claps(t, g):
    """머리 위 박수 순간 = 손목이 어깨보다 몸통 길이의 50% 넘게 올라간 꼭대기"""
    m = np.isfinite(g)
    idx = [i for i in range(1, len(g) - 1) if m[i - 1] and m[i] and m[i + 1] and g[i] > 0.5 and g[i] >= g[i - 1] and g[i] >= g[i + 1]]
    out = []
    for i in idx:
        if not out or t[i] - out[-1] > 0.2:
            out.append(t[i])
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("recording")
    ap.add_argument("--ref", type=int, help="기준 카메라 (기본: 가장 작은 번호 = 정면 폰)")
    ap.add_argument("--start", type=float, default=0.0, help="녹화 시작부터 몇 초부터 볼지")
    ap.add_argument("--end", type=float, help="몇 초까지 (기본: 끝)")
    ap.add_argument("--max-lag", type=float, default=0.25, help="찾을 어긋남 범위 ± (초, 기본 0.25)")
    ap.add_argument("--test-shift", help="시험: 카메라:ms 만큼 그 카메라 시각을 일부러 민다 (예: 2:40)")
    a = ap.parse_args()

    cams = load(a.recording, 0.0)
    if a.test_shift:
        c, ms = a.test_shift.split(":")
        cams[int(c)]["t"] = cams[int(c)]["t"] + float(ms) / 1000
        print(f"(시험: 카메라 {c} 시각 +{ms}ms)")
    ids = sorted(cams)
    ref = a.ref or ids[0]
    if ref not in cams or len(ids) < 2:
        sys.exit(f"오류: 카메라 {ids} — 기준 {ref}가 없거나 2대 미만")
    t0 = min(c["t"][0] for c in cams.values())
    t_end = max(c["t"][-1] for c in cams.values()) - t0
    grid = np.arange(a.start, a.end if a.end else t_end, STEP)
    sig = {k: on_grid(c["t"] - t0, wrist_height(c), grid) for k, c in cams.items()}
    print(f"{os.path.basename(a.recording)} · {grid[0]:.1f}~{grid[-1]:.1f}초 · 기준 카메라 {ref}")
    rc = claps(cams[ref]["t"] - t0, wrist_height(cams[ref]))
    rc = [x for x in rc if grid[0] <= x <= grid[-1]]
    print(f"  기준 카메라에서 찾은 박수 {len(rc)}번" + ("" if len(rc) >= 3 else " — 3번 이상이면 더 확실함"))
    for k in ids:
        if k == ref:
            continue
        seen = np.isfinite(sig[k]).mean() * 100
        lag, r = best_lag(sig[ref], sig[k], a.max_lag)
        if lag is None:
            print(f"  카메라 {k}: 손목이 보인 구간이 너무 짧음 (보인 비율 {seen:.0f}%)")
            continue
        note = "" if r >= 0.6 else "  ← 상관이 낮음: 박수가 잘 안 보였을 수 있음"
        print(f"  카메라 {k}: {lag * 1000:+6.1f}ms  (상관 {r:.2f}, 손목 보인 비율 {seen:.0f}%){note}")
    print("  + = 그 카메라 시각이 기준보다 늦게 적혀 있음 → 웹캠이면 늦음 값에 그만큼 더한다")


if __name__ == "__main__":
    main()
