"""카메라 수·배치 비교: 여러 대로 찍은 녹화 하나에서 카메라 조합마다 3D를 다시 계산해 비교한다 (#141, 1대·2대·3대 비교표).
numpy · opencv · scipy 필요 (.venv). 녹화·결과는 커밋하지 않는다.

  # 조합별 비교 (기준 = 녹화의 모든 카메라). --sets를 안 주면 전체 + 한 대씩 뺀 조합
  .venv/bin/python tools/camera_count.py compare <녹화.tmr> <보정.cameras.json> --sets 1,2,3 1,2 2,3
  # 1대(영상 → 3D CSV, tools/video_to_3d.py 결과)도 같은 표에. 시간은 무릎 각도로 자동으로 맞춘다
  .venv/bin/python tools/camera_count.py compare <녹화.tmr> <보정.json> --csv data/video3d/webcam_dance.csv
  # 실시간 확인용: 보정 파일에서 일부 카메라만 남긴 파일 → Unity PhoneMocap의 Cameras File에 넣으면 그 카메라만으로 3D
  .venv/bin/python tools/camera_count.py subset <보정.cameras.json> 1,4 -o data/calibration/two_front_side.cameras.json
  # 회차 여러 개 → 표 하나 + 그래프 (녹화 이름 끝 _A_dance, 보정 녹화 끝 _A_보정, 웹캠 CSV data/video3d/A_dance.csv)
  .venv/bin/python tools/camera_count.py table           # → data/results/camera_table.md · .json · .png
  # 옆 카메라(웹캠 자리 2 · 3번)가 30fps일 때 3D 오차 (60fps 폰 녹화를 솎아서 흉내)
  .venv/bin/python tools/camera_count.py fps <녹화.tmr> <보정.cameras.json> --slow 2,3 --cams 1,2,3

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


LIMBS = [(5, 7), (7, 9), (6, 8), (8, 10), (11, 13), (13, 15), (12, 14), (14, 16)]


def bone_cv(X):
    """팔다리 뼈 8개의 길이 흔들림 (표준편차 / 평균, %, 평균). 크기와 상관없어 1대 CSV와도 비교된다"""
    out = []
    for a, b in LIMBS:
        L = np.linalg.norm(X[:, a] - X[:, b], axis=1)
        L = L[np.isfinite(L)]
        if len(L) > 30:
            out.append(np.std(L) / np.mean(L))
    return 100 * float(np.mean(out)) if out else float("nan")


def angle_diff(X, Aref):
    A = angles(X)
    d = np.concatenate([np.abs(A[k] - Aref[k]) for k in ANGLES])
    d = d[np.isfinite(d)]
    return float(np.mean(d)) if len(d) else float("nan")


# 뼈 방향 점수(A)에 쓰는 뼈 14개 = 레슨 룸 "다른 곳" 표시(Core PoseCompare, 15°)의 뼈를 COCO 17점으로 옮긴 것:
# 몸통 · 목 · 가슴 → 어깨 2 · 위팔 2 · 아래팔 2 · 골반 중심 → 골반 2 · 허벅지 2 · 정강이 2
def dir_bones(Y):
    hip, sh = (Y[:, 11] + Y[:, 12]) / 2, (Y[:, 5] + Y[:, 6]) / 2
    v = [sh - hip, Y[:, 0] - sh, Y[:, 5] - sh, Y[:, 6] - sh, Y[:, 11] - hip, Y[:, 12] - hip]
    v += [Y[:, b] - Y[:, a] for a, b in LIMBS]
    return np.stack(v, 1)                                                    # (N, 14, 3)


def bone_diff(X, Xref, align=False):
    """A. 뼈 방향 점수 (°, 평균): 뼈마다 기준 뼈와 벌어진 각도. 리타게팅이 캐릭터에 옮기는 것 = 뼈 방향이라 화면에 보이는 차이와 같다.
    같은 보정으로 만든 3D끼리만 바로 비교된다. align=True면(1대 모델 CSV처럼 좌표계가 다를 때) 녹화 전체에 회전 하나를 맞춘 뒤 잰다"""
    vx, vr = dir_bones(X), dir_bones(Xref)
    if align:
        ok = np.isfinite(vx).all(2) & np.isfinite(vr).all(2)
        a = vx[ok] / np.linalg.norm(vx[ok], axis=1, keepdims=True)
        b = vr[ok] / np.linalg.norm(vr[ok], axis=1, keepdims=True)
        u, _, wt = np.linalg.svd(a.T @ b)
        R = (u @ np.diag([1, 1, np.sign(np.linalg.det(u @ wt))]) @ wt).T   # a를 b 쪽으로 돌리는 회전 (Kabsch)
        vx = vx @ R.T
    with np.errstate(invalid="ignore", divide="ignore"):
        cos = np.sum(vx * vr, 2) / (np.linalg.norm(vx, axis=2) * np.linalg.norm(vr, axis=2))
    d = np.degrees(np.arccos(np.clip(cos, -1, 1)))
    d = d[np.isfinite(d)]
    return float(np.mean(d)) if len(d) else float("nan")


VIEW_BONES = LIMBS + [(5, 6), (11, 12)]      # 팔다리 8 + 어깨선 + 골반선 (+ 몸통은 아래에서 따로)


def view_diff(X, Xref, R, min_len=0.3):
    """한 카메라가 보는 화면에서 뼈가 기울어진 각도가 기준과 얼마나 다른가 (도, 평균). 거울 모드처럼 한 방향에서만 볼 때 "틀려 보이는 정도".
    R = 그 카메라의 방향(3×3, 세계 → 카메라). 화면 = 카메라의 가로 · 세로 축 (깊이는 버린다).
    기준 뼈가 화면 쪽으로 누워 짧게 보이면(길이의 min_len 미만) 방향이 의미 없어 뺀다. 나머지는 보이는 길이로 가중"""
    def bones(Y):
        v = [Y[:, b] - Y[:, a] for a, b in VIEW_BONES]
        v.append((Y[:, 5] + Y[:, 6]) / 2 - (Y[:, 11] + Y[:, 12]) / 2)       # 몸통
        return np.stack(v, 1)                                                # (N, 뼈, 3)
    vr, vx = bones(Xref), bones(X)
    pr, px = vr @ R[:2].T, vx @ R[:2].T                                       # 화면에 비친 뼈 (N, 뼈, 2)
    with np.errstate(invalid="ignore", divide="ignore"):
        frac = np.linalg.norm(pr, axis=2) / np.linalg.norm(vr, axis=2)
        d = np.degrees(np.abs(np.arctan2(pr[..., 0] * px[..., 1] - pr[..., 1] * px[..., 0], np.sum(pr * px, 2))))
    ok = np.isfinite(d) & np.isfinite(frac) & (frac >= min_len)
    return float(np.sum(d[ok] * frac[ok]) / np.sum(frac[ok])) if ok.any() else float("nan")


def row(name, X, Aref, Xref=None, check=None):
    rate = 100 * np.mean(np.isfinite(X[..., 0]))
    ad = angle_diff(X, Aref)
    ang = f"{ad:5.1f}°" if np.isfinite(ad) else "    -"
    pos = "        -      "
    if Xref is not None:
        e = np.linalg.norm(X - Xref, axis=2)
        e = e[np.isfinite(e)] * 100
        if len(e):
            pos = f"{np.median(e):5.1f} / {np.percentile(e, 95):5.1f}cm"
    chk = "        -       "
    if check is not None and len(check):
        chk = f"{np.median(check) * 100:5.1f} / {np.percentile(check, 95) * 100:5.1f}cm"
    print(f"  {name:<22}{rate:6.1f}%   {pos}   {ang}   {chk}   {bone_cv(X):5.1f}%")


def prepare(recording, cameras):
    """녹화 + 보정 → 시간축, 카메라별 2D(정규화) · 신뢰도"""
    J, P = read_cameras(cameras)
    f = {c["cam"]: c["fx"] for c in J["cameras"]}
    raw = load(recording, 0.0)
    ids = sorted(c for c in P if c in raw)
    if len(ids) < 2:
        sys.exit(f"오류: 녹화와 보정 파일에 같이 있는 카메라가 2대 미만 ({ids}) — {recording}")
    T, al = align(raw, min(ids), 0.12)
    T = T - T[0]
    xy = {c: al[c][0][:, :17] for c in ids}
    sc = {c: al[c][1][:, :17] for c in ids}
    return T, xy, sc, P, f, ids


def webcam_on(T, Aref, path, offset=None):
    """1대 CSV를 녹화 시간축에 맞춘다 → (X (N,17,3), 설명)"""
    tc, Xc = read_csv(path)
    Ac = angles(Xc)
    if offset is None:
        off, r = find_offset(T, Aref, tc, Ac)
        note = f"자동 {off:+.2f}초, 무릎 상관 {r:.2f}"
    else:
        off, note = offset, f"직접 {offset:+.2f}초"
    Xr = np.stack([np.stack([resample(tc + off, Xc[:, j, d], T) for d in range(3)], 1) for j in range(17)], 1)
    return Xr, note


def cmd_compare(a):
    T, xy, sc, P, f, ids = prepare(a.recording, a.cameras)
    sets = [tuple(int(x) for x in s.split(",")) for s in a.sets] if a.sets else \
        [tuple(ids)] + [s for s in itertools.combinations(ids, len(ids) - 1)] if len(ids) > 2 else [tuple(ids)]
    Xref = fill(solve(xy, sc, P, f, ids), xy, sc, P, ids)
    Aref = angles(Xref)
    print(f"\n## {os.path.basename(a.recording)}  ({T[-1]:.0f}초) · 기준 = 카메라 {ids} 전부 + 채우기")
    print(f"  {'조합':<22}{'풀린 비율':>7}   {'위치 차이 중앙/95%':>16}   {'각도 차이':>6}   {'남은 카메라 검사':>14}   {'뼈 흔들림':>6}")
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
        Xr, note = webcam_on(T, Aref, path, a.offset)
        row(f"1대 {os.path.basename(path)[:16]}", Xr, Aref)
        print(f"      (시간 맞춤: {note}. 1대는 좌표계가 달라 위치 차이 · 시선 검사 없이 각도 · 뼈 길이만)")


# ---- 회차 여러 개를 표 하나로 (11/26 폰 3대 3회차 촬영) ----
# 녹화 이름 규칙: 끝이 "_<회차>_<동작>" (예: rec_20261126_..._A_dance.tmr). 보정: 끝이 "_<회차>_보정"인 녹화의 .cameras.json
# 웹캠(1대): tools/video_to_3d.py 결과 data/video3d/<회차>_<동작>*.csv
DEFAULT_SPEC = {
    # 회차마다 폰 3대 → 3대 1줄 + 2대 3줄 (한 대씩 뺀 것). 같은 춤에서 나온 줄끼리는 그대로 비교된다
    "rows": [
        {"name": "A 3대 정면 · 양옆 (왼123° · 오른114°)", "round": "A", "cams": [1, 2, 3]},
        {"name": "A 2대 정면 + 왼옆", "round": "A", "cams": [1, 2]},
        {"name": "A 2대 정면 + 오른옆", "round": "A", "cams": [1, 3]},
        {"name": "A 2대 양옆 (정면 빠짐)", "round": "A", "cams": [2, 3]},
        {"name": "C 3대 정면 · 왼옆 99° · 오른뒤 123°", "round": "C", "cams": [1, 2, 3]},
        {"name": "C 2대 정면 + 왼옆 90°", "round": "C", "cams": [1, 2]},
        {"name": "C 2대 정면 + 오른뒤 135°", "round": "C", "cams": [1, 3]},
        {"name": "C 2대 왼옆 + 오른뒤 (정면 빠짐)", "round": "C", "cams": [2, 3]},
    ],
    "webcam_round": None,           # (참고) 정면 영상 + MediaPipe 1대 줄: "A"
    "one_rounds": ["A", "C"],       # 1대 = 폰 1 RTMW 2D + MotionBERT (tools/lift_1cam.py → data/video3d/<회차>_<동작>_rtmw1cam.csv)
    "angle_motions": ["squat", "reach", "turn", "sit", "dance"],   # 동작별 "같은 회차 3대와 각도" 표
    "rate_motions": ["dance", "sit", "turn"],
    "detail_motion": "dance",
}


def find_file(folder, pattern):
    import glob
    import re
    import unicodedata
    rx = re.compile(unicodedata.normalize("NFC", pattern))
    hits = [p for p in glob.glob(os.path.join(folder, "**", "*"), recursive=True)
            if rx.search(unicodedata.normalize("NFC", os.path.basename(p)))]   # 맥 파일 이름은 한글이 풀어 쓴 꼴(NFD)일 수 있다
    return max(hits, key=os.path.getmtime) if hits else None


def rel_diff(X, ref, joints=(5, 6, 7, 8, 9, 10, 13, 14, 15, 16)):
    """골반 가운데를 맞춘 뒤 팔다리 관절 위치 차이 중앙값 (cm). 1대처럼 절대 위치를 모르는 것과도 비교된다"""
    def rel(Y):
        return Y - np.nanmean(Y[:, [11, 12]], axis=1, keepdims=True)
    e = np.linalg.norm(rel(X)[:, list(joints)] - rel(ref)[:, list(joints)], axis=2)
    e = e[np.isfinite(e)]
    return float(np.median(e) * 100) if len(e) else float("nan")


def cmd_table(a):
    spec = json.load(open(a.spec, encoding="utf-8")) if a.spec else DEFAULT_SPEC
    calib = dict(kv.split("=", 1) for kv in (a.calib or []))
    motions = list(dict.fromkeys(spec["rate_motions"] + [spec["detail_motion"]] + spec.get("angle_motions", [])))
    D = spec["detail_motion"]
    cache, results = {}, []

    def calib_of(r):
        if r not in calib:
            calib[r] = find_file(a.recordings, rf"_{r}[_-]보정.*\.cameras\.json$")
        return calib[r]

    def data(r, m):
        key = (r, m)
        if key not in cache:
            rec = find_file(a.recordings, rf"_{r}[_-]{m}\.tmr$")
            cal = calib_of(r)
            if rec is None or cal is None:
                cache[key] = None
                print(f"  (없음: 회차 {r} · {m} — 녹화 {rec} · 보정 {cal})")
            else:
                T, xy, sc, P, f, ids = prepare(rec, cal)
                full = fill(solve(xy, sc, P, f, ids), xy, sc, P, ids)
                cache[key] = (T, xy, sc, P, f, ids, full, os.path.basename(rec))
        return cache[key]

    for spec_row in spec["rows"]:
        r, cams = spec_row["round"], spec_row["cams"]
        res = {"name": spec_row["name"], "round": r, "cams": cams}
        for m in motions:
            d = data(r, m)
            if d is None:
                continue
            T, xy, sc, P, f, ids, full, recname = d
            if any(c not in ids for c in cams):
                continue
            X = fill(solve(xy, sc, P, f, cams), xy, sc, P, cams)
            res[f"rate_{m}"] = 100 * float(np.mean(np.isfinite(X[..., 0])))
            res[f"ang_{m}"] = angle_diff(X, angles(full)) if len(cams) < len(ids) else 0.0
            res["is_ref"] = len(cams) >= len(ids)
            if m == D:
                rest = [c for c in ids if c not in cams]
                h = holdout(X, xy, sc, P, rest)
                res["check_cm"] = float(np.median(h) * 100) if len(h) else float("nan")
                res["bone_cv"] = bone_cv(X)
                res["angle_same_round"] = angle_diff(X, angles(full)) if len(cams) < len(ids) else 0.0
                res["pos_cm"] = rel_diff(X, full) if len(cams) < len(ids) else 0.0
        results.append(res)

    for r1 in spec.get("one_rounds", []):
        res = {"name": f"{r1} 1대 정면 · 폰 RTMW + MotionBERT", "round": r1, "cams": [1]}
        for m in motions:
            csvp = find_file(a.video3d, rf"^{r1}[_-]{m}_rtmw1cam\.csv$")
            d = data(r1, m)
            if csvp is None or d is None:
                continue
            T, xy, sc, P, f, ids, full, recname = d
            tc, Xc = read_csv(csvp)
            if len(tc) != len(T):                       # 같은 시간축으로 만들었지만 혹시 다르면 맞춘다
                Xc = np.stack([np.stack([resample(tc, Xc[:, j, k], T) for k in range(3)], 1) for j in range(17)], 1)
            res[f"rate_{m}"] = 100 * float(np.mean(np.isfinite(Xc[:, 5:17, 0])))
            res[f"ang_{m}"] = angle_diff(Xc, angles(full))
            if m == D:
                res["bone_cv"] = bone_cv(Xc)
                res["angle_same_round"] = res[f"ang_{m}"]
                res["pos_cm"] = rel_diff(Xc, full)
        results.append(res)

    wr = spec.get("webcam_round")
    if wr:
        res = {"name": "1대 정면 폰 영상 (MediaPipe)", "round": wr, "cams": []}
        for m in motions:
            csvp = find_file(a.video3d, rf"^{wr}[_-]{m}.*\.csv$")
            d = data(wr, m)
            if csvp is None or d is None:
                continue
            T, xy, sc, P, f, ids, full, recname = d
            Xr, note = webcam_on(T, angles(full), csvp)
            tc, Xc = read_csv(csvp)
            res[f"rate_{m}"] = 100 * float(np.mean(np.isfinite(Xc[..., 0])))
            if m == D:
                res["bone_cv"] = bone_cv(Xc)
                res["angle_same_round"] = angle_diff(Xr, angles(full))
                res["note"] = note
        results.append(res)

    ko = lambda m: MOTION_KO.get(m, m)
    REF = spec.get("ref_label", "3대")          # 기준 = 그 회차의 폰 전부 (4대로 찍으면 "4대")
    head = ["조합", "회차"] + [f"풀린 관절 {ko(m)}" for m in spec["rate_motions"]] + \
           [f"남은 카메라 검사 ({ko(D)})", f"뼈 길이 흔들림 ({ko(D)})", f"기준({REF})과 각도 ({ko(D)})", f"기준({REF})과 위치 차이 골반 기준 ({ko(D)})"]
    fmt = lambda v, u: "-" if v is None or not np.isfinite(v) else f"{v:.1f}{u}"
    lines = ["| " + " | ".join(head) + " |", "|" + "---|" * len(head)]
    for res in results:
        cells = [res["name"], res["round"]] + [fmt(res.get(f"rate_{m}"), "%") for m in spec["rate_motions"]] + \
                [fmt(res.get("check_cm"), "cm"), fmt(res.get("bone_cv"), "%"), fmt(res.get("angle_same_round"), "°"), fmt(res.get("pos_cm"), "cm")]
        lines.append("| " + " | ".join(cells) + " |")
    am = spec.get("angle_motions", [])
    if am:
        lines += ["", f"**동작별 · 기준({REF})과 관절 각도 차이 (°, 작을수록 기준과 같음)**", "",
                  "| 조합 | " + " | ".join(ko(m) for m in am) + " |", "|---|" + "---|" * len(am)]
        for res in results:
            if res.get("is_ref"):
                continue
            lines.append(f"| {res['name']} | " + " | ".join(fmt(res.get(f'ang_{m}'), '°') for m in am) + " |")
    md = "\n".join(lines)
    notes = [
        "",
        "- 풀린 관절: 몸 17관절 × 프레임 중 3D가 나온 비율 (채우기 포함, 떨림 거르기 · 직전 값 유지 전)",
        "- 남은 카메라 검사: 조합에 안 쓴 폰의 시선에서 3D가 떨어진 거리 중앙값. 정답 없이 회차끼리 비교 가능, 깊이 틀림은 못 잡아 실제 오차보다 작다",
        f"- 기준 = 그 회차의 폰 전부({REF}) + 채우기. 정답(슈트 · 마커)이 아니다: 같은 2D 인식 · 같은 보정을 쓰므로 그 치우침은 같이 들어 있다",
        "- 1대(폰 RTMW + MotionBERT)의 풀린 관절: 모델이 안 보이는 관절도 짐작해서 늘 100% 가깝다. 잘 잡았다는 뜻이 아니다 → 각도 · 위치 차이 · 정성 점수로 본다",
        "- 1대는 공개 모델(Human3.6M로 학습)을 그대로 쓴 값 = 캡스톤 2의 출발선. 크기를 모르므로 허벅지 0.42m로 맞춘 뒤 비교",
        "- 보정: " + ", ".join(f"{r} = {os.path.basename(v) if v else '없음'}" for r, v in sorted(calib.items())),
    ]
    for res in results:
        if res.get("note"):
            notes.append(f"- 웹캠 시간 맞춤: {res['note']}")
    md += "\n".join(notes)
    print("\n" + md)
    os.makedirs(a.out, exist_ok=True)
    stem = os.path.join(a.out, a.name)
    open(stem + ".md", "w", encoding="utf-8").write(md + "\n")
    json.dump(results, open(stem + ".json", "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    chart(results, spec["rate_motions"], stem + ".png", tuple(m for m in spec.get("angle_motions", []) if m != "turn") or ("dance",))
    print(f"\n→ {stem}.md · .json · .png")


MOTION_KO = {"dance": "춤", "sit": "앉기", "turn": "돌기", "fast": "빠른 춤", "squat": "스쿼트", "reach": "팔 뻗기", "T": "T자세"}


def chart(results, motions, path, angle_motions=("squat", "reach", "sit", "dance")):
    """왼쪽: 풀린 관절 (2 · 3대만 — 1대 모델은 안 보이는 관절도 짐작해서 늘 100%라 같은 막대로 비교하면 안 된다)
    오른쪽: 같은 회차 3대와 관절 각도 차이 (1 · 2대, 짧을수록 3대와 같다)"""
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    from matplotlib import font_manager
    for fp in ("/System/Library/Fonts/AppleSDGothicNeo.ttc", "C:/Windows/Fonts/malgun.ttf"):
        if os.path.exists(fp):
            font_manager.fontManager.addfont(fp)
            plt.rcParams["font.family"] = font_manager.FontProperties(fname=fp).get_name()
            break
    colors = ["#2a78d6", "#e3912b", "#2f9e72", "#8a5cd1"]
    multi = [r for r in results if len(r.get("cams", [])) >= 2]
    sub = [r for r in results if not r.get("is_ref")]
    fig, (ax1, ax2) = plt.subplots(1, 2, figsize=(17, 0.5 * max(len(multi), len(sub)) + 2.6), gridspec_kw={"width_ratios": [1, 1]})

    def bars(ax, rows, keys, labels, xlabel, xmax, line=None, line_text=""):
        names = [r["name"] for r in rows]
        y = np.arange(len(names))
        h = 0.8 / max(len(keys), 1)
        for i, (k, lab) in enumerate(zip(keys, labels)):
            v = [r.get(k, np.nan) for r in rows]
            ax.barh(y + (i - (len(keys) - 1) / 2) * h, v, height=h * 0.9, color=colors[i % 4], label=lab)
        ax.set_yticks(y, names)
        ax.invert_yaxis()
        ax.set_xlim(0, xmax)
        ax.set_xlabel(xlabel)
        if line is not None:
            ax.axvline(line, color="#888", lw=1, ls="--")
            ax.text(line, len(rows) - 0.45, " " + line_text, ha="left", va="bottom", fontsize=9, color="#666")
        ax.legend(loc="upper center", bbox_to_anchor=(0.5, -0.1), ncol=len(keys), frameon=False)
        ax.spines[["top", "right"]].set_visible(False)

    bars(ax1, multi, [f"rate_{m}" for m in motions], [MOTION_KO.get(m, m) for m in motions],
         "풀린 몸 관절 (%) — 2대 이상이 실제로 본 관절", 100, 95, "기준 95%")
    ax1.set_title("얼마나 잡나 (2대 이상)", loc="left", fontsize=13)
    am = [m for m in angle_motions if any(np.isfinite(r.get(f"ang_{m}", np.nan)) for r in sub)]
    top = max([r.get(f"ang_{m}", 0) for r in sub for m in am if np.isfinite(r.get(f"ang_{m}", np.nan))] + [10])
    bars(ax2, sub, [f"ang_{m}" for m in am], [MOTION_KO.get(m, m) for m in am],
         "기준(폰 전부)과 관절 각도 차이 (°) — 짧을수록 좋음", top * 1.1, 5, "기준 5°")
    ax2.set_title("얼마나 맞나 (기준 = 그 회차의 폰 전부)", loc="left", fontsize=13)
    fig.tight_layout()
    fig.savefig(path, dpi=150)
    plt.close(fig)


PHONE_NAME = {"D": {1: "정면", 2: "왼옆", 3: "왼뒤", 4: "오른뒤"}, "C": {1: "정면", 2: "왼옆", 3: "오른뒤"}, "A": {1: "정면", 2: "왼옆", 3: "오른옆"}}


def hold(X):
    """못 잡은 관절은 직전 값으로 멈춘다 (화면에 실제로 보이는 것. 처음부터 없으면 처음 잡힌 값)"""
    Y = X.copy()
    for j in range(Y.shape[1]):
        ok = np.isfinite(Y[:, j, 0])
        if not ok.any():
            continue
        idx = np.where(ok, np.arange(len(Y)), -1)
        idx = np.maximum.accumulate(idx)
        idx[idx < 0] = np.argmax(ok)
        Y[:, j] = Y[idx, j]
    return Y


SCORE_NAME = "뼈 방향 차이"     # combos 점수 이름 (--bend면 "관절 각도 차이")


def cmd_combos(a):
    """한 회차(폰 N대)의 모든 조합(1대 ~ N-1대)을 재서, 대수마다 가장 좋은 조합을 고른다. 기준 = 폰 N대 전부.
    점수 = "화면에 보이는 자세"가 기준과 다른 정도: 못 잡은 관절은 직전 자세로 멈춘 것으로 보고 잰 뼈 방향 차이 (bone_diff, 동작 평균, 낮을수록 좋음).
    (12/4까지는 굽힌 각도 차이(angle_diff)였다. 팔 전체가 틀어져도 굽힘이 같으면 0이라 뼈 방향으로 바꿨다. 예전 값은 --bend)
    1대 = tools/lift_1cam.py 결과 (data/video3d/<회차>_<동작>_rtmw1cam[번호].csv, 폰 1은 번호 없음)"""
    global SCORE_NAME
    SCORE_NAME = "관절 각도 차이" if a.bend else "뼈 방향 차이"
    r = a.round
    cal = find_file(a.recordings, rf"_{r}[_-]보정.*\.cameras\.json$")
    names = PHONE_NAME.get(r, {})
    label = lambda c: f"{len(c)}대 " + " + ".join(names.get(k, f"폰{k}") for k in c)
    res, ids = {}, None
    for m in a.motions:
        rec = find_file(a.recordings, rf"_{r}[_-]{m}\.tmr$")
        if rec is None or cal is None:
            print(f"  (없음: {m})"); continue
        T, xy, sc, P, f, ids = prepare(rec, cal)
        ref = fill(solve(xy, sc, P, f, ids), xy, sc, P, ids)
        Href = hold(ref)
        Aref = angles(Href)
        Rv = P[a.view][:, :3] if a.view in P else None                      # 정면 시점 = 이 폰이 보는 화면
        combos = [c for k in range(1, len(ids)) for c in itertools.combinations(ids, k)]
        for c in combos:
            e = res.setdefault(c, {"cams": list(c), "name": label(c), "shown": {}, "front": {}, "rate": {}, "check": {}})
            if len(c) == 1:
                csvp = os.path.join(a.video3d, f"{r}_{m}_rtmw1cam{'' if c[0] == 1 else c[0]}.csv")
                if not os.path.exists(csvp):
                    continue
                tc, Xc = read_csv(csvp)
                if len(tc) != len(T):
                    Xc = np.stack([np.stack([resample(tc, Xc[:, j, k], T) for k in range(3)], 1) for j in range(17)], 1)
                e["shown"][m] = angle_diff(hold(Xc), Aref) if a.bend else bone_diff(hold(Xc), Href, align=True)
                if Rv is not None:
                    e["front"][m] = view_diff(hold(Xc), Href, Rv)
            else:
                X = fill(solve(xy, sc, P, f, list(c)), xy, sc, P, list(c))
                e["shown"][m] = angle_diff(hold(X), Aref) if a.bend else bone_diff(hold(X), Href)
                if Rv is not None:
                    e["front"][m] = view_diff(hold(X), Href, Rv)
                e["rate"][m] = 100 * float(np.mean(np.isfinite(X[..., 0])))
                h = holdout(X, xy, sc, P, [k for k in ids if k not in c])
                e["check"][m] = float(np.median(h) * 100) if len(h) else float("nan")
    rows = []
    for c, e in res.items():
        e["score"] = float(np.mean(list(e["shown"].values()))) if e["shown"] else float("nan")
        e["rate_mean"] = float(np.mean(list(e["rate"].values()))) if e["rate"] else None
        e["front_mean"] = float(np.nanmean(list(e["front"].values()))) if e["front"] else None
        e["check_mean"] = float(np.nanmean(list(e["check"].values()))) if e["check"] else None
        rows.append(e)
    rows.sort(key=lambda e: (len(e["cams"]), e["score"]))
    best = {}
    for e in rows:
        best.setdefault(len(e["cams"]), e)
    for e in rows:
        e["best"] = best[len(e["cams"])] is e
    ko = lambda m: MOTION_KO.get(m, m)
    N = len(ids)
    vname = names.get(a.view, f"폰{a.view}")
    fr = lambda e: "-" if e.get("front_mean") is None else f"{e['front_mean']:.1f}°"
    lines = [f"| 조합 | 점수 (동작 평균) | {vname}에서 본 점수 | " + " | ".join(ko(m) for m in a.motions) + " | 잡은 관절 (평균) | 남은 카메라 검사 |", "|---|---|---|" + "---|" * len(a.motions) + "---|---|"]
    for e in rows:
        mark = " ★" if e["best"] else ""
        lines.append(f"| {e['name']}{mark} | **{e['score']:.1f}°** | {fr(e)} | " + " | ".join(f"{e['shown'].get(m, float('nan')):.1f}°" for m in a.motions) +
                     f" | {'-' if e['rate_mean'] is None else f'{e['rate_mean']:.1f}%'} | {'-' if e['check_mean'] is None else f'{e['check_mean']:.1f}cm'} |")
    md = "\n".join(lines) + f"""

- 점수 = 화면에 보이는 자세가 기준({N}대 전부)과 다른 정도: 못 잡은 관절은 직전 자세로 멈춘 것으로 보고 잰 {SCORE_NAME}. 낮을수록 좋음. ★ = 대수별 가장 좋은 조합
- {vname}에서 본 점수 = 한 방향에서만 볼 때(거울 모드) 틀려 보이는 정도: {vname} 폰의 화면에 비친 뼈(팔다리 · 어깨선 · 골반선 · 몸통)의 기울기가 기준과 다른 각도. 깊이가 틀린 것은 이 점수에 안 잡힌다
- 1대 = 그 폰의 2D + 공개 모델(MotionBERT). 잡은 관절 칸이 없는 이유: 모델이 안 보이는 관절도 짐작해서 늘 다 내놓는다
- 기준은 정답(슈트)이 아니다. 고른 조합과 점수를 같은 녹화에서 냈으므로 "가장 좋은 조합"의 점수는 조금 좋게 나온다 (조합 {len(rows)}개 중 고름)
- 보정: {os.path.basename(cal)}
"""
    print("\n" + md)
    os.makedirs(a.out, exist_ok=True)
    stem = os.path.join(a.out, a.name or f"combos_{r}")
    open(stem + ".md", "w", encoding="utf-8").write(md)
    json.dump({"round": r, "n": N, "motions": a.motions, "rows": rows}, open(stem + ".json", "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    combos_chart(rows, N, stem + ".png")
    print("→", stem + ".md · .json · .png")
    print("가장 좋은 조합: " + " · ".join(f"{k}대 = {best[k]['cams']} ({best[k]['score']:.1f}°)" for k in sorted(best)))


def combos_chart(rows, N, path):
    """모든 조합을 대수별로 묶어 점수순으로. 대수별 가장 좋은 조합만 색, 나머지는 회색 (강조)"""
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    from matplotlib import font_manager
    for fp in ("/System/Library/Fonts/AppleSDGothicNeo.ttc", "C:/Windows/Fonts/malgun.ttf"):
        if os.path.exists(fp):
            font_manager.fontManager.addfont(fp)
            plt.rcParams["font.family"] = font_manager.FontProperties(fname=fp).get_name()
            break
    INK, SUB, GRID, AXIS, MUTE = "#191919", "#666666", "#e7e7e7", "#c2c2c2", "#c9c9c9"
    COL = {1: "#257de0", 2: "#f47230", 3: "#00b894"}
    fig, (ax, ax2) = plt.subplots(1, 2, figsize=(16, 0.46 * len(rows) + 2.6), gridspec_kw={"width_ratios": [1.5, 1]}, sharey=True)
    fig.patch.set_facecolor("white")
    y, ys, labels, gap = 0.0, [], [], 0.7
    prev = None
    for e in rows:
        k = len(e["cams"])
        if prev is not None and k != prev:
            y += gap
        ys.append(y); labels.append(e["name"] + ("  ★" if e["best"] else "")); y += 1; prev = k
    for ax_, key, unit, title, sub in ((ax, "score", "°", f"① 화면에 보이는 자세가 {N}대(기준)와 얼마나 다른가", f"{SCORE_NAME} · 동작 평균 · 낮을수록 좋음 · 못 잡은 관절은 멈춘 것으로 계산"),
                                       (ax2, "rate_mean", "%", "② 관절을 얼마나 잡나", "카메라 2대 이상이 실제로 본 몸 관절 · 높을수록 좋음 (1대는 해당 없음)")):
        vals = [e.get(key) for e in rows]
        cols = [COL.get(len(e["cams"]), "#6a4ce2") if e["best"] else MUTE for e in rows]
        ax_.barh(ys, [0 if v is None else v for v in vals], height=0.72, color=cols)
        top = max(v for v in vals if v is not None)
        for yy, v, e in zip(ys, vals, rows):
            if v is None:
                ax_.text(top * 0.01, yy, "—", va="center", fontsize=10, color=SUB)
            else:
                ax_.text(v + top * 0.012, yy, f"{v:.1f}{unit}" if unit == "°" else f"{v:.0f}{unit}", va="center", fontsize=11,
                         color=INK, fontweight="bold" if e["best"] else "normal")
        ax_.set_xlim(0, top * 1.14)
        ax_.spines[["top", "right", "left"]].set_visible(False)
        ax_.spines["bottom"].set_color(AXIS)
        ax_.tick_params(axis="both", length=0, colors=SUB, labelsize=11)
        ax_.xaxis.grid(True, color=GRID, lw=0.8); ax_.set_axisbelow(True)
        ax_.set_title(title, loc="left", fontsize=14, color=INK, pad=24)
        ax_.text(0, 1.012, sub, transform=ax_.transAxes, fontsize=10.5, color=SUB)
    ax.set_yticks(ys, labels, fontsize=12, color=INK)
    ax.invert_yaxis()
    best = [e for e in rows if e["best"]]
    fig.suptitle("모든 카메라 조합을 재서 대수별 가장 좋은 조합(★)을 골랐다", x=0.012, ha="left", fontsize=18, fontweight="bold", color=INK)
    fig.text(0.012, 0.012, f"색 막대 = 대수별 가장 좋은 조합 · 회색 = 나머지 조합 · 기준 = 폰 {N}대 전부(정답 아님) · 1대 = 그 폰의 2D + 공개 모델(MotionBERT)", fontsize=9.5, color=SUB)
    fig.tight_layout(rect=(0, 0.03, 1, 0.94))
    fig.savefig(path, dpi=150, facecolor="white")
    plt.close(fig)


def cmd_summary(a):
    """table이 만든 .json → 한눈에 보는 요약 그림 (대수별 한 줄씩). 기준 = 그 회차의 폰 전부.
    대수마다 대표 조합 하나(춤에서 기준과 각도 차이가 가장 작은 조합)를 막대로, 나머지 조합의 범위는 가는 선으로"""
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    from matplotlib import font_manager
    for fp in ("/System/Library/Fonts/AppleSDGothicNeo.ttc", "C:/Windows/Fonts/malgun.ttf"):
        if os.path.exists(fp):
            font_manager.fontManager.addfont(fp)
            plt.rcParams["font.family"] = font_manager.FontProperties(fname=fp).get_name()
            break
    R = json.load(open(a.json, encoding="utf-8"))
    ref = next(r for r in R if r.get("is_ref"))
    nref = len(ref["cams"])
    motions = [m for m in ("T", "squat", "reach", "turn", "sit", "dance") if any(np.isfinite(r.get(f"ang_{m}", np.nan)) for r in R if not r.get("is_ref"))]
    rate_m = [m for m in ("dance", "sit", "turn") if f"rate_{m}" in ref]
    mean_ang = lambda r: float(np.nanmean([r.get(f"ang_{m}", np.nan) for m in motions]))
    by = {}
    for r in R:
        if not r.get("is_ref"):
            by.setdefault(len(r["cams"]), []).append(r)
    counts = sorted(by)                                    # 1, 2, 3 …
    # 대표 조합 = 관절을 가장 많이 잡는 조합 (각도만 보면 "쉬운 관절만 잡은 조합"이 좋아 보인다). 1대는 하나뿐
    mean_rate = lambda r: float(np.nanmean([r.get(f"rate_{m}", np.nan) for m in rate_m]))
    best = {n: (max(by[n], key=mean_rate) if n >= 2 else by[n][0]) for n in counts}
    INK, SUB, GRID, AXIS = "#191919", "#666666", "#e7e7e7", "#c2c2c2"
    COL = {1: "#257de0", 2: "#f47230", 3: "#00b894"}      # 대수마다 고정 색 (검증한 팔레트 1~3번), 기준은 회색
    REFCOL = "#8a8a8a"
    fig, axs = plt.subplots(1, 3, figsize=(17, 6.2), gridspec_kw={"width_ratios": [0.8, 1.7, 1.1]})
    fig.patch.set_facecolor("white")

    def style(ax):
        ax.spines[["top", "right", "left"]].set_visible(False)
        ax.spines["bottom"].set_color(AXIS)
        ax.tick_params(axis="both", length=0, colors=SUB, labelsize=11)
        ax.yaxis.grid(True, color=GRID, lw=0.8)
        ax.set_axisbelow(True)

    # ① 한 줄 결론: 대수별 평균 각도 차이
    ax = axs[0]; style(ax)
    xs = np.arange(len(counts))
    vals = [mean_ang(best[n]) for n in counts]
    ax.bar(xs, vals, width=0.55, color=[COL.get(n, "#6a4ce2") for n in counts])
    for x, n, v in zip(xs, counts, vals):
        others = [mean_ang(r) for r in by[n]]
        if len(others) > 1:
            ax.plot([x, x], [min(others), max(others)], color=INK, lw=1.2)
            ax.plot([x - 0.06, x + 0.06], [max(others)] * 2, color=INK, lw=1.2)
        ax.text(x, max(v, max(others)) + max(vals) * 0.03, f"{v:.1f}°", ha="center", va="bottom", fontsize=17, fontweight="bold", color=INK)
    ax.set_xticks(xs, [f"카메라 {n}대" for n in counts], fontsize=13, color=INK)
    ax.set_ylim(0, max(vals) * 1.25)
    ax.set_title(f"① {nref}대(기준)와 얼마나 다른가", loc="left", fontsize=14, color=INK, pad=26)
    ax.text(0, 1.03, f"관절 각도 차이 · 동작 {len(motions)}개 평균 · 낮을수록 좋음", transform=ax.transAxes, fontsize=10.5, color=SUB)

    # ② 동작별
    ax = axs[1]; style(ax)
    w = 0.8 / len(counts)
    xm = np.arange(len(motions))
    top = 0
    for i, n in enumerate(counts):
        v = [best[n].get(f"ang_{m}", np.nan) for m in motions]
        pos = xm + (i - (len(counts) - 1) / 2) * w
        ax.bar(pos, v, width=w * 0.88, color=COL.get(n, "#6a4ce2"), label=f"카메라 {n}대")
        for x, y in zip(pos, v):
            if np.isfinite(y):
                ax.text(x, y + 0.4, f"{y:.0f}°", ha="center", va="bottom", fontsize=9.5, color=INK)
                top = max(top, y)
    ax.set_xticks(xm, [MOTION_KO.get(m, m) for m in motions], fontsize=12.5, color=INK)
    ax.set_ylim(0, top * 1.2)
    ax.legend(loc="upper center", frameon=False, fontsize=10.5, ncol=len(counts), columnspacing=1.2, handlelength=1.4)
    ax.set_title("② 어떤 동작에서 틀리나", loc="left", fontsize=14, color=INK, pad=26)
    ax.text(0, 1.03, f"{nref}대(기준)와 관절 각도 차이 (°) · 낮을수록 좋음", transform=ax.transAxes, fontsize=10.5, color=SUB)

    # ③ 잡은 관절 (2대 이상만: 1대 모델은 안 보이는 관절도 짐작해서 늘 100%라 뺀다)
    ax = axs[2]; style(ax)
    series = [(n, best[n]) for n in counts if n >= 2] + [(nref, ref)]
    w = 0.8 / len(series)
    xr = np.arange(len(rate_m))
    for i, (n, r) in enumerate(series):
        v = [r.get(f"rate_{m}", np.nan) for m in rate_m]
        pos = xr + (i - (len(series) - 1) / 2) * w
        ax.bar(pos, v, width=w * 0.88, color=REFCOL if r is ref else COL.get(n, "#6a4ce2"), label=f"카메라 {n}대" + (" (기준)" if r is ref else ""))
        for x, y in zip(pos, v):
            ax.text(x, y + 1, f"{y:.0f}", ha="center", va="bottom", fontsize=9.5, color=INK)
    ax.set_xticks(xr, [MOTION_KO.get(m, m) for m in rate_m], fontsize=12.5, color=INK)
    ax.set_ylim(0, 124)
    ax.set_yticks([0, 25, 50, 75, 100])
    ax.legend(loc="upper center", frameon=False, fontsize=10.5, ncol=len(series), columnspacing=1.2, handlelength=1.4)
    ax.set_title("③ 관절을 얼마나 잡나", loc="left", fontsize=14, color=INK, pad=26)
    ax.text(0, 1.03, "카메라 2대 이상이 실제로 본 몸 관절 (%) · 높을수록 좋음", transform=ax.transAxes, fontsize=10.5, color=SUB)

    names = " · ".join(f"{n}대 = {best[n]['name'].split('대 ', 1)[-1] if '대 ' in best[n]['name'] else best[n]['name']}" for n in counts)
    fig.suptitle(a.title or f"카메라가 늘수록 {nref}대(기준)에 가까워진다", x=0.012, ha="left", fontsize=18, fontweight="bold", color=INK)
    fig.text(0.012, 0.012, f"막대 = 대수별로 관절을 가장 많이 잡는 조합 ({names}) · ①의 가는 선 = 같은 대수의 다른 조합 범위 · 기준 = 폰 {nref}대 전부(정답 아님) · 1대 = 공개 모델(MotionBERT)",
             fontsize=9.5, color=SUB)
    fig.tight_layout(rect=(0, 0.035, 1, 0.94))
    out = a.out or a.json[:-5] + "_summary.png"
    fig.savefig(out, dpi=150, facecolor="white")
    print("→", out)
    print("대수별 평균 각도 차이: " + " · ".join(f"{n}대 {mean_ang(best[n]):.1f}°" for n in counts))


# 11/26 회차별 폰 자리 (정면 0°, 사람 기준 왼쪽 +). calib 명령이 보정 결과와 비교한다
LAYOUT = {"A": {1: 0, 2: 123, 3: -114}, "B": {1: 0, 2: -45, 3: 45}, "C": {1: 0, 2: 90, 3: -135}, "D": {1: 0, 2: 90, 3: 131, 4: -146}}
# 12/4 카메라 위치 · 방향 실험 (docs/experiments/2026-12-04-camera-position.md): 방향 4가지 + 확인 촬영, 자리는 모두 같다
for _r in ("EV", "EF", "EH", "ES", "EC"):
    LAYOUT[_r] = {1: 0, 2: 90, 3: 135, 4: -135}


def cmd_calib(a):
    """현장용: 회차의 보정용 녹화(_<회차>_보정.tmr)를 찾아 보정 → 카메라 자리가 계획과 맞는지"""
    import subprocess
    r = a.round
    rec = find_file(a.recordings, rf"_{r}[_-]보정\.tmr$")
    if rec is None:
        sys.exit(f"오류: '{r}_보정' 녹화가 없다 ({a.recordings})")
    out = rec[:-4] + ".cameras.json"
    use_height = a.height      # 키를 주면 키로, 안 주면 줄자로 잰 배치(--rig 렌즈 높이 · 가운데 거리, 3대 이상)
    cmd = [sys.executable, os.path.join(os.path.dirname(os.path.abspath(__file__)), "calibrate.py"), rec] + (["--height", str(use_height)] if use_height else ["--rig", str(a.lens), str(a.radius)]) + ["--out", out]
    print("보정:", os.path.basename(rec))
    p = subprocess.run(cmd, capture_output=True, text=True)
    lines = [l for l in p.stdout.splitlines() if "오차" in l or "rms" in l.lower() or "카메라" in l and "위치" in l]
    print("\n".join(lines[-8:]) if lines else p.stdout[-1500:])
    if p.returncode != 0 or not os.path.exists(out):
        print(p.stderr[-1500:])
        sys.exit("보정 실패 → 보정용 녹화를 다시 (구역을 구석구석, 팔 크게, 30초)")
    J = json.load(open(out, encoding="utf-8"))
    rms = J.get("reproj_rms_px")
    print(f"\n다시 비춘 오차 {rms:.1f}px  {'✅' if rms is not None and rms <= 10 else '❌ 10px 넘음 → 보정 다시'}")
    plan = LAYOUT.get(r, {})
    # 각도는 폰들을 지나는 원의 가운데(줄자로 잰 기준점) 기준. 보정의 원점(사람이 걸어 다닌 가운데)은 앞쪽으로 쏠리기 쉬워서
    # 그 기준이면 뒤쪽 폰이 옆쪽처럼 보인다 (11/26: 123°가 115°로 보임). 폰이 3대일 때만
    pos = {c["cam"]: np.array(c["position"])[[0, 2]] for c in J["cameras"]}
    o = np.zeros(2)
    if len(pos) >= 3:
        # 폰들을 지나는 원 (3대면 딱 맞고, 4대 이상이면 가장 잘 맞는 원): x² + z² = 2ax + 2bz + c
        Pm = np.array([pos[k] for k in sorted(pos)])
        A = np.column_stack([2 * Pm[:, 0], 2 * Pm[:, 1], np.ones(len(Pm))])
        sol, *_ = np.linalg.lstsq(A, (Pm ** 2).sum(1), rcond=None)
        if np.all(np.isfinite(sol)):
            o = sol[:2]
    ref = pos.get(1, np.array([0.0, 1.0])) - o
    base = np.arctan2(ref[0], ref[1])
    for c in J["cameras"]:
        x, y, z = c["position"]
        v = np.array([x, z]) - o
        az = (np.degrees(np.arctan2(v[0], v[1]) - base) + 180) % 360 - 180   # 폰 1 = 0°, 정면을 보는 사람의 왼쪽이 + 각도
        want = plan.get(c["cam"])
        diff = None if want is None else (az - want + 180) % 360 - 180
        flag = "" if diff is None else ("✅" if abs(diff) <= 15 else "❌ 자리 확인")
        print(f"  폰 {c['cam']}: 각도 {az:+6.0f}° (계획 {want if want is not None else '?'}°) · 높이 {y:.2f}m · 원 가운데에서 {np.linalg.norm(v):.2f}m {flag}")
    print(f"→ {out}")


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


# ---- 옆 카메라가 30fps일 때 (결정 0025 웹캠 · 0018 짐작, #219) ----
def thin(c, fps):
    """카메라 프레임을 fps로 솎는다 (앞 프레임에서 1/fps의 90%가 지난 것만 남김)"""
    keep, last = [], -1e9
    for i, t in enumerate(c["t"]):
        if t - last >= 0.9 / fps:
            keep.append(i); last = t
    keep = np.asarray(keep)
    return {"t": c["t"][keep], "xy": c["xy"][keep], "s": c["s"][keep], "K": c["K"]}


def causal(c, T, max_extrap=0.05, max_gap=0.12):
    """실시간처럼: 시각 T에 이미 온 프레임만 쓴다. 마지막 두 프레임으로 T까지 이어서 짐작 (엔진 결정 0018과 같은 50ms 한도)"""
    i1 = np.searchsorted(c["t"], T, side="right") - 1
    i0 = i1 - 1
    ok = i0 >= 0
    i0c, i1c = np.clip(i0, 0, None), np.clip(i1, 0, None)
    gap = c["t"][i1c] - c["t"][i0c]
    dt = T - c["t"][i1c]
    ok &= (gap > 0) & (gap <= max_gap) & (dt <= max_extrap)
    a = np.where(ok, dt / np.where(gap > 0, gap, 1), 0)[:, None, None]
    xy = c["xy"][i1c] + (c["xy"][i1c] - c["xy"][i0c]) * a
    s = np.minimum(c["s"][i0c], c["s"][i1c]) * ok[:, None]
    return xy, s


def cmd_fps(a):
    J, P = read_cameras(a.cameras)
    f = {c["cam"]: c["fx"] for c in J["cameras"]}
    raw = load(a.recording, 0.0)
    ids = sorted(c for c in P if c in raw)
    slow = [int(x) for x in a.slow.split(",")]
    ref = a.ref or min(c for c in ids if c not in slow)
    if ref in slow or any(c not in ids for c in slow):
        sys.exit(f"오류: 기준 카메라 {ref}는 느린 카메라가 아니어야 하고, 느린 카메라 {slow}는 녹화에 있어야 한다 (있는 카메라 {ids})")
    use = ids
    if a.cams:
        use = [int(x) for x in a.cams.split(",")]
    for c in ids:
        n, d = len(raw[c]["t"]), raw[c]["t"][-1] - raw[c]["t"][0]
        print(f"  카메라 {c}: {n / d:5.1f}fps 녹화")

    def build(rate, live):
        cams = {c: (thin(raw[c], rate) if (c in slow and rate) else raw[c]) for c in ids}
        T, al = align(cams, ref, 0.12)
        if live:
            for c in slow:
                al[c] = causal(cams[c], T)
        xy = {c: al[c][0][:, :17] for c in ids}
        sc = {c: al[c][1][:, :17] for c in ids}
        return T, fill(solve(xy, sc, P, f, use), xy, sc, P, use)

    T, Xref = build(None, False)
    Aref = angles(Xref)
    print(f"\n## {os.path.basename(a.recording)}  ({T[-1] - T[0]:.0f}초) · 카메라 {use} · 느린 카메라 {slow} → {a.fps:g}fps")
    print(f"  기준 = 모두 녹화 그대로(앞뒤 프레임 보간, 가장 좋은 경우). 느린 카메라만 솎고 나머지는 그대로")
    print(f"  {'경우':<30}{'풀린 비율':>7}   {'위치 차이 중앙/95%':>16}   {'각도 차이':>6}   {'남은 카메라 검사':>14}   {'뼈 흔들림':>6}")
    row("녹화 그대로 (보간)", Xref, Aref, Xref)
    for name, rate, live in ((f"녹화 그대로 + 실시간 짐작", None, True),
                             (f"{a.fps:g}fps (보간)", a.fps, False),
                             (f"{a.fps:g}fps + 실시간 짐작 ← 실제", a.fps, True)):
        _, X = build(rate, live)
        row(name, X, Aref, Xref)
    print("  읽는 법: '30fps + 실시간 짐작'과 '녹화 그대로 + 실시간 짐작'의 차이 = 옆 카메라가 30fps라서 생기는 오차.")
    print("  실시간 짐작 = 느린 카메라는 이미 온 마지막 두 프레임으로 이어서 짐작 (50ms 한도). 엔진은 그때그때 가장 늦은 카메라만 짐작하므로 이 줄은 위쪽 값")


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
    r = sub.add_parser("fps", help="옆 카메라가 30fps일 때 3D가 얼마나 달라지나 (웹캠, 결정 0025)")
    r.add_argument("recording"); r.add_argument("cameras")
    r.add_argument("--slow", default="2,3", help="솎을 카메라 (기본 2,3 = 왼쪽 뒤 · 오른쪽 뒤 웹캠 자리)")
    r.add_argument("--fps", type=float, default=30)
    r.add_argument("--ref", type=int, help="시간 기준 카메라 (기본: 느리지 않은 가장 작은 번호)")
    r.add_argument("--cams", help="3D에 쓸 카메라 (기본: 전부), 예: 1,2,3")
    r.set_defaults(fn=cmd_fps)
    s = sub.add_parser("subset", help="보정 파일에서 일부 카메라만 남기기")
    s.add_argument("cameras"); s.add_argument("cams")
    s.add_argument("-o", "--out", required=True)
    s.set_defaults(fn=cmd_subset)
    k = sub.add_parser("calib", help="현장용: 회차 보정 + 폰 자리 확인 (녹화 이름 _<회차>_보정)")
    k.add_argument("round", help="A · B · C · D · EV · EF · EH · ES · EC")
    k.add_argument("--recordings", default="data/recordings")
    k.add_argument("--lens", type=float, default=1.20, help="렌즈 높이 (m)")
    k.add_argument("--radius", type=float, default=3.00, help="가운데에서 거리 (m)")
    k.add_argument("--height", type=float, help="줄자 배치 대신 사람 키(m)로 크기를 맞춘다 (폰 높이 · 거리가 제각각일 때). 안 주면 --lens · --radius(줄자)로")
    k.set_defaults(fn=cmd_calib)
    b = sub.add_parser("combos", help="한 회차의 모든 카메라 조합을 재서 대수별 가장 좋은 조합 고르기")
    b.add_argument("round")
    b.add_argument("--motions", nargs="*", default=["T", "squat", "reach", "turn", "sit", "dance"])
    b.add_argument("--recordings", default="data/recordings"); b.add_argument("--video3d", default="data/video3d")
    b.add_argument("--out", default="data/results"); b.add_argument("--name")
    b.add_argument("--view", type=int, default=1, help="한 방향에서 본 점수를 낼 폰 번호 (기본 1 = 정면, 거울 모드)")
    b.add_argument("--bend", action="store_true", help="점수를 예전 방식(관절 굽힌 각도 차이)으로 (11/27 결과와 비교할 때)")
    b.set_defaults(fn=cmd_combos)
    y = sub.add_parser("summary", help="table의 .json → 한눈에 보는 요약 그림")
    y.add_argument("json"); y.add_argument("--out"); y.add_argument("--title")
    y.set_defaults(fn=cmd_summary)
    t = sub.add_parser("table", help="회차 여러 개를 표 하나로 (녹화 이름 끝 _<회차>_<동작>)")
    t.add_argument("--recordings", default="data/recordings", help="녹화 · 보정 파일을 찾을 폴더")
    t.add_argument("--video3d", default="data/video3d", help="웹캠 3D CSV 폴더 (<회차>_<동작>*.csv)")
    t.add_argument("--calib", nargs="*", help="회차별 보정 파일 직접 지정, 예: A=data/....cameras.json")
    t.add_argument("--spec", help="조합 목록 JSON (없으면 11/26 기본: 3대 두 배치 · 2대 다섯 · 웹캠)")
    t.add_argument("--out", default="data/results", help="결과 폴더 (git 제외)")
    t.add_argument("--name", default="camera_table", help="결과 파일 이름")
    t.set_defaults(fn=cmd_table)
    a = p.parse_args()
    a.fn(a)


if __name__ == "__main__":
    main()
