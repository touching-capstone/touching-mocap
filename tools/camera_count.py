"""카메라 수·배치 비교: 여러 대로 찍은 녹화 하나에서 카메라 조합마다 3D를 다시 계산해 비교한다 (#141, 1대·2대·3대 비교표).
numpy · opencv · scipy 필요 (.venv). 녹화·결과는 커밋하지 않는다.

  # 조합별 비교 (기준 = 녹화의 모든 카메라). --sets를 안 주면 전체 + 한 대씩 뺀 조합
  .venv/bin/python tools/camera_count.py compare <녹화.tmr> <보정.cameras.json> --sets 1,2,3 1,2 2,3
  # 1대(영상 → 3D CSV, tools/video_to_3d.py 결과)도 같은 표에. 시간은 무릎 각도로 자동으로 맞춘다
  .venv/bin/python tools/camera_count.py compare <녹화.tmr> <보정.json> --csv data/video3d/webcam_dance.csv
  # 실시간 확인용: 보정 파일에서 일부 카메라만 남긴 파일 → Unity PhoneMocap의 Cameras File에 넣으면 그 카메라만으로 3D
  .venv/bin/python tools/camera_count.py subset <보정.cameras.json> 1,4 -o data/calibration/two_front_side.cameras.json

표의 뜻
- 풀린 비율: 몸 17관절 × 프레임 중 3D가 나온 비율. 카메라가 줄면 가장 먼저 이것이 줄어든다 (11/25: 2대는 정밀도보다 풀리는 관절 수를 잃는다)
- 위치 차이: 기준(모든 카메라)과의 거리 중앙값 · 95% (cm). 정답과의 오차가 아니다 (정답은 슈트 녹화가 있을 때)
- 각도 차이: 무릎·팔꿈치·골반·어깨 각도의 평균 차이 (°). 크기·좌표계와 상관없어서 1대 CSV와도 비교된다
- 남은 카메라 검사: 조합에 안 쓴 카메라가 자신 있게(신뢰도 0.5) 본 관절의 시선에서 3D 점이 떨어진 거리 (cm).
  정답 없이도 회차 · 배치가 다른 조합끼리 비교된다. 깊이 방향 틀림은 못 잡으므로 실제 오차의 아래쪽 값
- 채우기: 엔진 SingleViewFill(결정 0017)과 같은 규칙 (한 카메라만 본 관절 = 시선 + 뼈 길이, 직전 자세 없으면 비움, 0.12m 넘게 벗어나면 버림)
- 엔진의 떨림 거르기(One Euro)와 직전 값 유지는 하지 않는다 (빈 칸은 빈 칸으로 센다)
"""
import argparse
import csv
import itertools
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from calibrate import align, load  # noqa: E402

MIN_SCORE, MAX_ERR_PX, GUARD, WARMUP = 0.3, 40.0, 0.12, 30
# 엔진 SingleViewFill과 같은 뼈 · 좌우 짝
EA = [5, 7, 6, 8, 11, 13, 12, 14, 5, 11, 5, 6, 5, 6]
EB = [7, 9, 8, 10, 13, 15, 14, 16, 6, 12, 11, 12, 0, 0]
MIRROR = [2, 3, 0, 1, 6, 7, 4, 5, -1, -1, 11, 10, 13, 12]
ANGLES = {"왼무릎": (13, 11, 15), "오른무릎": (14, 12, 16), "왼팔꿈치": (7, 5, 9), "오른팔꿈치": (8, 6, 10),
          "왼골반": (11, 5, 13), "오른골반": (12, 6, 14), "왼어깨": (5, 11, 7), "오른어깨": (6, 12, 8)}
CSV_NAMES = ["nose", "left_eye", "right_eye", "left_ear", "right_ear", "left_shoulder", "right_shoulder", "left_elbow",
             "right_elbow", "left_wrist", "right_wrist", "left_hip", "right_hip", "left_knee", "right_knee",
             "left_ankle", "right_ankle"]


def read_cameras(path):
    J = json.load(open(path, encoding="utf-8"))
    P = {}
    for c in J["cameras"]:
        P[c["cam"]] = np.hstack([np.asarray(c["R"]).reshape(3, 3), np.asarray(c["t"])[:, None]])
    return J, P


def tri(Ps, xys, ws):
    """가중 DLT. 쓸 수 있는 카메라가 2대 미만이면 nan"""
    M = xys[0].shape[0]
    A = np.zeros((M, 2 * len(Ps), 4))
    for v, (P, xy, w) in enumerate(zip(Ps, xys, ws)):
        A[:, 2 * v] = (xy[:, 0:1] * P[2] - P[0]) * w[:, None]
        A[:, 2 * v + 1] = (xy[:, 1:2] * P[2] - P[1]) * w[:, None]
    _, _, vt = np.linalg.svd(A)
    X = vt[:, -1]
    with np.errstate(invalid="ignore", divide="ignore"):
        X = X[:, :3] / X[:, 3:4]
    X[sum((w > 0).astype(int) for w in ws) < 2] = np.nan
    return X


def solve(xy, sc, P, f, use):
    """xy[c] (N,17,2) 정규화, sc[c] (N,17). 다시 비춘 오차가 큰 카메라는 빼고 다시 (3대 이상일 때, 엔진과 같은 규칙의 단순판)"""
    N = next(iter(xy.values())).shape[0]
    Ps = [P[c] for c in use]
    xs = [xy[c].reshape(-1, 2) for c in use]
    ws = [np.where(sc[c] >= MIN_SCORE, sc[c], 0).reshape(-1) for c in use]
    X = tri(Ps, xs, ws)
    if len(use) >= 3:
        for v, c in enumerate(use):
            x = X @ P[c][:, :3].T + P[c][:, 3]
            with np.errstate(invalid="ignore", divide="ignore"):
                err = np.linalg.norm(x[:, :2] / x[:, 2:3] - xs[v], axis=1) * f[c]
            ws[v][(err > MAX_ERR_PX) & (ws[v] > 0)] = 0
        X = tri(Ps, xs, ws)
    elif len(use) == 2:
        for v, c in enumerate(use):   # 2대: 틀린 쪽을 고를 수 없으니 그 점을 버린다 (엔진과 같음)
            x = X @ P[c][:, :3].T + P[c][:, 3]
            with np.errstate(invalid="ignore", divide="ignore"):
                err = np.linalg.norm(x[:, :2] / x[:, 2:3] - xs[v], axis=1) * f[c]
            X[err > MAX_ERR_PX] = np.nan
    return X.reshape(N, 17, 3)


def fill(X, xy, sc, P, use):
    """엔진 SingleViewFill과 같은 규칙으로 한 카메라만 본 관절을 채운다. X는 고쳐서 돌려준다"""
    X = X.copy()
    N = X.shape[0]
    centers = {c: -P[c][:, :3].T @ P[c][:, 3] for c in use}
    length, count = np.zeros(14), np.zeros(14, int)
    prev, has_prev = np.zeros((17, 3)), np.zeros(17, bool)

    def L(e):
        a = length[e] if count[e] >= WARMUP else 0
        m = MIRROR[e]
        b = length[m] if m >= 0 and count[m] >= WARMUP else 0
        return 0.5 * (a + b) if a > 0 and b > 0 else max(a, b)

    for i in range(N):
        x = X[i]
        tri_ok = np.isfinite(x[:, 0])
        for e in range(14):
            a, b = EA[e], EB[e]
            if not (tri_ok[a] and tri_ok[b]):
                continue
            l = np.linalg.norm(x[a] - x[b])
            if not 0.03 <= l <= 1.2:
                continue
            if count[e] < WARMUP:
                length[e] += (l - length[e]) / (count[e] + 1)
                count[e] += 1
            elif abs(l - length[e]) < 0.25 * length[e]:
                length[e] += 0.02 * (l - length[e])
        best = {}
        for j in range(17):
            cand = [(sc[c][i, j], c) for c in use if sc[c][i, j] >= MIN_SCORE]
            if cand:
                best[j] = max(cand)[1]
        for _ in range(4):
            changed = False
            for j in range(17):
                if np.isfinite(x[j, 0]) or j not in best or not has_prev[j]:
                    continue
                for e in range(14):
                    n = EB[e] if EA[e] == j else EA[e] if EB[e] == j else -1
                    if n < 0 or not np.isfinite(x[n, 0]) or not has_prev[n] or L(e) <= 0:
                        continue
                    pref = x[n] + prev[j] - prev[n]
                    c = best[j]
                    d = P[c][:, :3].T @ np.array([xy[c][i, j, 0], xy[c][i, j, 1], 1.0])
                    d /= np.linalg.norm(d)
                    w = centers[c] - x[n]
                    bb = d @ w
                    disc = bb * bb - (w @ w - L(e) ** 2)
                    if disc < 0:
                        s = max(-bb, 0)
                    else:
                        r = np.sqrt(disc)
                        s1, s2 = -bb - r, -bb + r
                        if s2 <= 0:
                            s = max(-bb, 0)
                        elif s1 <= 0:
                            s = s2
                        else:
                            p1, p2 = centers[c] + s1 * d, centers[c] + s2 * d
                            s = s1 if np.linalg.norm(p1 - pref) <= np.linalg.norm(p2 - pref) else s2
                    if s <= 0.1:
                        continue
                    p = centers[c] + s * d
                    if np.linalg.norm(p - pref) > GUARD:
                        continue
                    x[j] = p
                    changed = True
                    break
            if not changed:
                break
        has_prev = np.isfinite(x[:, 0])
        prev = np.where(has_prev[:, None], x, prev)
    return X


def angles(X):
    out = {}
    for k, (m, a, b) in ANGLES.items():
        u, v = X[:, a] - X[:, m], X[:, b] - X[:, m]
        with np.errstate(invalid="ignore", divide="ignore"):
            cos = np.sum(u * v, 1) / (np.linalg.norm(u, axis=1) * np.linalg.norm(v, axis=1))
        out[k] = np.degrees(np.arccos(np.clip(cos, -1, 1)))
    return out


def read_csv(path):
    rows = list(csv.reader(open(path, encoding="utf-8")))
    col = {h: i for i, h in enumerate(rows[0])}
    t = np.array([float(r[0]) for r in rows[1:]])
    X = np.full((len(t), 17, 3), np.nan)
    for j, n in enumerate(CSV_NAMES):
        for d, ax in enumerate("xyz"):
            i = col.get(f"{n}_{ax}")
            if i is not None:
                X[:, j, d] = [float(r[i]) if r[i] != "" else np.nan for r in rows[1:]]
    return t, X


def resample(ts, ys, td):
    ok = np.isfinite(ys)
    return np.interp(td, ts[ok], ys[ok], left=np.nan, right=np.nan) if ok.sum() >= 2 else np.full_like(td, np.nan)


def find_offset(T, Aref, tc, Ac, span=60.0, step=1 / 60):
    """무릎 각도의 상관이 가장 큰 시간 차이 (CSV 시간 + offset = 녹화 시간)"""
    import warnings
    with warnings.catch_warnings():
        warnings.simplefilter("ignore", RuntimeWarning)   # 두 무릎 다 빈 프레임
        key = lambda A: np.nanmean(np.stack([A["왼무릎"], A["오른무릎"]]), 0)
        a, b = key(Aref), key(Ac)
    best = (-2.0, 0.0)
    for off in np.arange(-span, span, step):
        y = resample(tc + off, b, T)
        ok = np.isfinite(y) & np.isfinite(a)
        if ok.sum() >= 120:
            r = np.corrcoef(a[ok], y[ok])[0, 1]
            if r > best[0]:
                best = (r, off)
    return best[1], best[0]


def holdout(X, xy, sc, P, cams, min_score=0.5):
    """계산에 안 쓴 카메라로 검사: 그 카메라가 자신 있게(min_score) 본 관절의 시선에서 3D 점이 떨어진 거리 (m).
    정답 없이도 조합끼리 비교할 수 있다. 시선 방향(깊이)의 틀림은 못 잡으므로 실제 오차의 아래쪽 값"""
    out = []
    for c in cams:
        C = -P[c][:, :3].T @ P[c][:, 3]
        d = np.concatenate([xy[c], np.ones(xy[c].shape[:2] + (1,))], axis=2) @ P[c][:, :3]   # Rᵀ [x y 1]
        d /= np.linalg.norm(d, axis=2, keepdims=True)
        w = X - C
        perp = w - np.sum(w * d, axis=2, keepdims=True) * d
        e = np.linalg.norm(perp, axis=2)
        ok = np.isfinite(e) & (sc[c] >= min_score)
        out.append(e[ok])
    return np.concatenate(out) if out else np.array([])


def row(name, X, Aref, Xref=None, check=None):
    rate = 100 * np.mean(np.isfinite(X[..., 0]))
    A = angles(X)
    d = np.concatenate([np.abs(A[k] - Aref[k]) for k in ANGLES])
    d = d[np.isfinite(d)]
    ang = f"{np.mean(d):5.1f}°" if len(d) else "    -"
    pos = "        -      "
    if Xref is not None:
        e = np.linalg.norm(X - Xref, axis=2)
        e = e[np.isfinite(e)] * 100
        if len(e):
            pos = f"{np.median(e):5.1f} / {np.percentile(e, 95):5.1f}cm"
    chk = ""
    if check is not None and len(check):
        chk = f"   {np.median(check) * 100:5.1f} / {np.percentile(check, 95) * 100:5.1f}cm"
    print(f"  {name:<22}{rate:6.1f}%   {pos}   {ang}{chk}")


def cmd_compare(a):
    J, P = read_cameras(a.cameras)
    f = {c["cam"]: c["fx"] for c in J["cameras"]}
    raw = load(a.recording, 0.0)
    ids = sorted(c for c in P if c in raw)
    if len(ids) < 2:
        sys.exit(f"오류: 녹화와 보정 파일에 같이 있는 카메라가 2대 미만 ({ids})")
    T, al = align(raw, min(ids), 0.12)
    T = T - T[0]
    xy = {c: al[c][0][:, :17] for c in ids}
    sc = {c: al[c][1][:, :17] for c in ids}
    sets = [tuple(int(x) for x in s.split(",")) for s in a.sets] if a.sets else \
        [tuple(ids)] + [s for s in itertools.combinations(ids, len(ids) - 1)] if len(ids) > 2 else [tuple(ids)]
    Xref = fill(solve(xy, sc, P, f, ids), xy, sc, P, ids)
    Aref = angles(Xref)
    print(f"\n## {os.path.basename(a.recording)}  ({T[-1]:.0f}초) · 기준 = 카메라 {ids} 전부 + 채우기")
    print(f"  {'조합':<22}{'풀린 비율':>7}   {'위치 차이 중앙/95%':>16}   {'각도 차이':>6}   {'남은 카메라 검사 중앙/95%':>18}")
    for s in sets:
        bad = [c for c in s if c not in ids]
        if bad:
            print(f"  {str(list(s)):<22}  카메라 {bad} 없음")
            continue
        rest = [c for c in ids if c not in s]
        X0 = solve(xy, sc, P, f, list(s))
        row(f"{len(s)}대 {list(s)}", X0, Aref, Xref, holdout(X0, xy, sc, P, rest))
        if not a.no_fill:
            X1 = fill(X0, xy, sc, P, list(s))
            row(f"{len(s)}대 {list(s)} + 채우기", X1, Aref, Xref, holdout(X1, xy, sc, P, rest))
    for path in a.csv or []:
        tc, Xc = read_csv(path)
        Ac = angles(Xc)
        if a.offset is None:
            off, r = find_offset(T, Aref, tc, Ac)
            note = f"자동 {off:+.2f}초, 무릎 상관 {r:.2f}"
        else:
            off, note = a.offset, f"직접 {a.offset:+.2f}초"
        Xr = np.stack([np.stack([resample(tc + off, Xc[:, j, d], T) for d in range(3)], 1) for j in range(17)], 1)
        row(f"1대 {os.path.basename(path)[:16]}", Xr, Aref)
        print(f"      (시간 맞춤: {note}. 1대는 좌표계가 달라 위치 차이 없이 각도만)")


def cmd_subset(a):
    J = json.load(open(a.cameras, encoding="utf-8"))
    keep = [int(x) for x in a.cams.split(",")]
    J["cameras"] = [c for c in J["cameras"] if c["cam"] in keep]
    if len(J["cameras"]) < 2:
        sys.exit("오류: 2대 이상 남겨야 3D를 만든다")
    J["subset_of"] = os.path.basename(a.cameras)
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    json.dump(J, open(a.out, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    print(f"카메라 {[c['cam'] for c in J['cameras']]}만 남김 → {a.out}")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = p.add_subparsers(dest="cmd", required=True)
    c = sub.add_parser("compare", help="카메라 조합별 비교")
    c.add_argument("recording"); c.add_argument("cameras")
    c.add_argument("--sets", nargs="*", help="비교할 조합들, 예: 1,2,3 1,4")
    c.add_argument("--csv", nargs="*", help="1대 결과 CSV (video_to_3d.py)")
    c.add_argument("--offset", type=float, help="CSV 시간 + 이 값 = 녹화 시간 (초). 없으면 자동")
    c.add_argument("--no-fill", action="store_true", help="채우기 줄을 빼기")
    c.set_defaults(fn=cmd_compare)
    s = sub.add_parser("subset", help="보정 파일에서 일부 카메라만 남기기")
    s.add_argument("cameras"); s.add_argument("cams")
    s.add_argument("-o", "--out", required=True)
    s.set_defaults(fn=cmd_subset)
    a = p.parse_args()
    a.fn(a)


if __name__ == "__main__":
    main()
