"""카메라 위치 계산: "보정용 녹화"(.tmr) 하나로 폰 3대의 위치·방향을 구한다 (#37, #39). numpy · opencv · scipy 필요.

보정용 녹화: 폰을 세운 뒤 한 사람이 촬영 구역 안을 구석구석 걸으며 팔을 크게 움직이는 30초.
사람의 관절을 "여러 카메라가 같은 순간에 본 같은 점"으로 써서 카메라끼리의 위치 관계를 푼다 (체커보드가 필요 없다).

  .venv/bin/python tools/calibrate.py data/recordings/rec_..._보정용.tmr --height 1.75
  .venv/bin/python tools/calibrate.py rec.tmr --dist 1 2 4.31          # 줄자로 잰 1번↔2번 카메라 거리(m)로 크기를 맞춤 (더 정확)
  .venv/bin/python tools/calibrate.py rec.tmr --rig 1.20 3.00           # 줄자로 잰 배치: 렌즈 높이가 모두 1.20m, 가운데에서 모두 3.00m (가장 정확)
  .venv/bin/python tools/calibrate.py rec.tmr --truth data/calibration/fake_truth.json   # 가짜 장면: 정답과 비교

결과: <녹화 이름>.cameras.json  (Unity의 PhoneMocap이 읽는다. 형식은 shared/schema/README.md 2번)
세계 좌표: 미터, +Y 위(사람이 선 방향), 원점 = 사람이 움직인 곳의 가운데 바닥, +Z = 1번(정면) 카메라 쪽, 오른손 좌표계.

크기·위·원점을 정하는 방법 (정확한 순서): --rig(잰 배치) > --dist(잰 거리 하나, 위·바닥은 사람으로) > --height(키, 위·바닥도 사람으로)
  사람으로 정하면 키 추정 ±수 %, 서 있는 자세에 따라 위 방향이 2~3° 기울 수 있다 (11/16 스튜디오: 크기 2%, 기울기 2.7°)

순서: ① 시각 맞추기(기준 카메라의 찍은 시각으로 다른 카메라 2D를 앞뒤 프레임에서 보간) ② 카메라 쌍의 관계(Essential, RANSAC)
     ③ 셋째 카메라는 이미 구한 3D 점으로(PnP) ④ 전체 다듬기(bundle adjustment) ⑤ 크기(키 또는 잰 거리) ⑥ 바닥·방향 정하기
"""
import argparse
import datetime
import json
import os
import sys

import cv2
import numpy as np
from scipy.optimize import least_squares
from scipy.sparse import lil_matrix

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from recording import frames  # noqa: E402

BODY = 17                     # COCO 몸 17점
USE = list(range(5, 17)) + list(range(17, 23))   # 보정에 쓰는 점: 어깨~발목 + 발 6점 (얼굴·손은 서로 가까워 도움이 적다)
L_SH, R_SH, L_HIP, R_HIP, L_KN, R_KN, L_AN, R_AN = 5, 6, 11, 12, 13, 14, 15, 16
SEGMENTS_OF_HEIGHT = 0.78     # (어깨→골반) + 허벅지 + 정강이 ≈ 키의 78% (Drillis & Contini: 어깨 0.818H, 골반 0.530H, 무릎 0.285H, 발목 0.039H)


def load(path, min_score):
    """카메라별 (찍은 시각, 정규화한 2D (N, 133, 2), 신뢰도 (N, 133), 렌즈 값)"""
    cams = {}
    for f in frames(path):
        if not f["synced"]:
            continue
        c = cams.setdefault(f["cam"], {"t": [], "xy": [], "s": [], "K": []})
        kp = np.asarray(f["kp"], dtype=np.float64)
        xy = np.stack([(kp[:, 0] - f["cx"]) / f["fx"], (kp[:, 1] - f["cy"]) / f["fy"]], axis=1)
        c["t"].append(f["time"])
        c["xy"].append(xy)
        c["s"].append(np.where(kp[:, 2] >= min_score, kp[:, 2], 0.0))
        c["K"].append((f["fx"], f["fy"], f["cx"], f["cy"], f["width"], f["height"]))
    for c in cams.values():
        order = np.argsort(c["t"])
        c["t"] = np.asarray(c["t"])[order]
        c["xy"] = np.asarray(c["xy"])[order]
        c["s"] = np.asarray(c["s"])[order]
        c["K"] = np.median(np.asarray(c["K"]), axis=0)
    return cams


def align(cams, ref, max_gap):
    """기준 카메라의 찍은 시각마다, 다른 카메라의 2D를 앞뒤 프레임에서 보간한다. 앞뒤 간격이 max_gap보다 크면 그 순간은 뺀다"""
    T = cams[ref]["t"]
    out = {ref: (cams[ref]["xy"], cams[ref]["s"])}
    for k, c in cams.items():
        if k == ref:
            continue
        i = np.searchsorted(c["t"], T)                     # c.t[i-1] <= T < c.t[i]
        ok = (i > 0) & (i < len(c["t"]))
        i0, i1 = np.clip(i - 1, 0, len(c["t"]) - 1), np.clip(i, 0, len(c["t"]) - 1)
        gap = c["t"][i1] - c["t"][i0]
        ok &= (gap > 0) & (gap <= max_gap)
        a = np.where(ok, (T - c["t"][i0]) / np.where(gap > 0, gap, 1), 0)[:, None, None]
        xy = c["xy"][i0] * (1 - a) + c["xy"][i1] * a
        s = np.minimum(c["s"][i0], c["s"][i1]) * ok[:, None]
        out[k] = (xy, s)
    return T, out


def triangulate(P_list, xy_list):
    """여러 카메라의 정규화 2D → 3D (DLT). P: 3×4 [R|t]. xy: (M, 2)씩. 결과 (M, 3)"""
    M = xy_list[0].shape[0]
    A = np.zeros((M, 2 * len(P_list), 4))
    for v, (P, xy) in enumerate(zip(P_list, xy_list)):
        A[:, 2 * v] = xy[:, 0:1] * P[2] - P[0]
        A[:, 2 * v + 1] = xy[:, 1:2] * P[2] - P[1]
    _, _, vt = np.linalg.svd(A)
    X = vt[:, -1]
    return X[:, :3] / X[:, 3:4]


def project(P, X):
    x = X @ P[:, :3].T + P[:, 3]
    return x[:, :2] / x[:, 2:3], x[:, 2]


def pair_pose(xy_a, xy_b):
    """카메라 a 좌표 → b 좌표의 R, t(길이 1). 점은 정규화 좌표"""
    E, mask = cv2.findEssentialMat(xy_a, xy_b, focal=1.0, pp=(0.0, 0.0), method=cv2.RANSAC, prob=0.999, threshold=0.004)
    if E is None or E.shape != (3, 3):
        raise RuntimeError("카메라 관계를 못 풀었습니다 (같이 보인 점이 너무 적거나 사람이 거의 안 움직임)")
    n, R, t, mask2 = cv2.recoverPose(E, xy_a, xy_b, mask=mask)
    return R, t.ravel(), mask2.ravel() > 0


def rodrigues(r):
    return cv2.Rodrigues(np.asarray(r, dtype=np.float64).reshape(3, 1))[0]


def bundle(poses, obs, X, fpx):
    """카메라 자세(기준 제외)와 3D 점을 같이 다듬는다. obs: (점 번호, 카메라 번호(0=기준), x, y)"""
    ncam = len(poses)

    def unpack(p):
        Ps = [np.hstack([np.eye(3), np.zeros((3, 1))])]
        for k in range(ncam):
            r, t = p[k * 6:k * 6 + 3], p[k * 6 + 3:k * 6 + 6]
            Ps.append(np.hstack([rodrigues(r), t.reshape(3, 1)]))
        return Ps, p[ncam * 6:].reshape(-1, 3)

    pi, ci, xy = obs[:, 0].astype(int), obs[:, 1].astype(int), obs[:, 2:4]

    def resid(p):
        Ps, pts = unpack(p)
        res = np.zeros((len(obs), 2))
        for c in range(ncam + 1):
            m = ci == c
            pr, _ = project(Ps[c], pts[pi[m]])
            res[m] = pr - xy[m]
        return (res * fpx).ravel()

    p0 = np.concatenate([np.concatenate([cv2.Rodrigues(R)[0].ravel(), t]) for R, t in poses] + [X.ravel()])
    J = lil_matrix((len(obs) * 2, len(p0)), dtype=int)
    rows = np.arange(len(obs))
    for d in range(2):
        for k in range(6):
            m = ci > 0
            J[rows[m] * 2 + d, (ci[m] - 1) * 6 + k] = 1
        for k in range(3):
            J[rows * 2 + d, ncam * 6 + pi * 3 + k] = 1
    r = least_squares(resid, p0, jac_sparsity=J, loss="huber", f_scale=3.0, x_scale="jac", method="trf", max_nfev=60, verbose=0)
    Ps, pts = unpack(r.x)
    return [(P[:, :3], P[:, 3]) for P in Ps[1:]], pts, np.sqrt(np.mean(resid(r.x) ** 2))


def main():
    ap = argparse.ArgumentParser(description="보정용 녹화(.tmr) → 카메라 위치 파일(.cameras.json)")
    ap.add_argument("recording")
    ap.add_argument("--out", help="결과 파일 (기본: <녹화>.cameras.json)")
    ap.add_argument("--height", type=float, default=1.70, help="보정용 녹화에 나온 사람의 키 (m). 크기를 맞추는 데 쓴다")
    ap.add_argument("--dist", nargs=3, metavar=("카메라A", "카메라B", "미터"), help="줄자로 잰 두 카메라 사이 거리. 주면 키 대신 이것으로 크기를 맞춘다")
    ap.add_argument("--rig", nargs=2, type=float, metavar=("렌즈높이", "가운데거리"),
                    help="줄자로 잰 배치 (m): 카메라 3대 이상의 렌즈 높이가 모두 같고, 가운데에서 거리도 모두 같을 때. 크기·위 방향·원점을 이 값으로 정한다")
    ap.add_argument("--min-score", type=float, default=0.3, help="이 신뢰도보다 낮은 점은 안 쓴다 (패킷 값 0~1)")
    ap.add_argument("--max-gap", type=float, default=0.12, help="보간할 앞뒤 프레임의 최대 간격 (초)")
    ap.add_argument("--ref", type=int, default=1, help="기준 카메라 (정면 = 1)")
    ap.add_argument("--truth", help="정답 카메라 파일과 비교 (가짜 장면 시험)")
    a = ap.parse_args()

    cams = load(a.recording, a.min_score)
    ids = sorted(cams)
    if a.ref not in cams or len(ids) < 2:
        sys.exit(f"오류: 카메라가 부족합니다 (있는 카메라: {ids}, 기준: {a.ref}). 시계를 맞춘 프레임만 씁니다")
    others = [k for k in ids if k != a.ref]
    print(f"[보정] {a.recording}\n  카메라 {ids} · 기준 {a.ref} · 프레임 " + ", ".join(f"{k}: {len(cams[k]['t'])}" for k in ids))
    T, al = align(cams, a.ref, a.max_gap)
    fpx = float(np.mean([cams[k]["K"][0] for k in ids]))

    def flat(k):
        xy, s = al[k]
        return xy[:, USE].reshape(-1, 2), s[:, USE].reshape(-1)

    xy0, s0 = flat(a.ref)
    # ② 기준 ↔ 둘째 카메라: 같이 보인 점이 가장 많은 카메라를 먼저
    counts = {k: int(np.sum((s0 > 0) & (flat(k)[1] > 0))) for k in others}
    first = max(counts, key=counts.get)
    xy1, s1 = flat(first)
    both = (s0 > 0) & (s1 > 0)
    if both.sum() < 200:
        sys.exit(f"오류: 카메라 {a.ref}와 {first}가 같이 본 점이 {both.sum()}개뿐입니다. 사람이 두 카메라에 같이 잡히게 다시 찍어 주세요")
    R1, t1, inl = pair_pose(xy0[both], xy1[both])
    print(f"  카메라 {a.ref}↔{first}: 같이 본 점 {both.sum()}개 · 맞는 점 {inl.mean():.0%}")
    P0 = np.hstack([np.eye(3), np.zeros((3, 1))])
    poses = {first: (R1, t1)}
    idx = np.flatnonzero(both)[inl]
    X = np.full((len(s0), 3), np.nan)
    X[idx] = triangulate([P0, np.hstack([R1, t1.reshape(3, 1)])], [xy0[idx], xy1[idx]])

    # ③ 나머지 카메라: 이미 구한 3D 점을 그 카메라가 어디서 봤는지로 (같은 크기로 맞춰진다)
    for k in others:
        if k == first:
            continue
        xyk, sk = flat(k)
        m = (sk > 0) & np.isfinite(X[:, 0])
        if m.sum() < 100:
            sys.exit(f"오류: 카메라 {k}가 다른 카메라와 같이 본 점이 {m.sum()}개뿐입니다")
        ok, rvec, tvec, inl_k = cv2.solvePnPRansac(X[m], xyk[m], np.eye(3), None, reprojectionError=0.006, iterationsCount=300, confidence=0.999)
        if not ok:
            sys.exit(f"오류: 카메라 {k}의 위치를 못 풀었습니다")
        poses[k] = (rodrigues(rvec), tvec.ravel())
        print(f"  카메라 {k}: 같이 본 점 {m.sum()}개 · 맞는 점 {len(inl_k) / m.sum():.0%}")

    # ④ 전체 다듬기: 두 대 이상이 본 점을 고르게 뽑아서
    order = [a.ref] + [k for k in others]
    seen = np.stack([flat(k)[1] > 0 for k in order], axis=1)
    cand = np.flatnonzero((seen.sum(axis=1) >= 2) & seen[:, 0])
    rng = np.random.default_rng(0)
    pick = np.sort(rng.choice(cand, size=min(2500, len(cand)), replace=False))
    Ps = [P0] + [np.hstack([poses[k][0], poses[k][1].reshape(3, 1)]) for k in others]
    Xp = np.zeros((len(pick), 3))
    obs = []
    for n, i in enumerate(pick):
        views = [v for v in range(len(order)) if seen[i, v]]
        Xp[n] = triangulate([Ps[v] for v in views], [flat(order[v])[0][i:i + 1] for v in views])[0]
        for v in views:
            obs.append((n, v, *flat(order[v])[0][i]))
    good = np.isfinite(Xp).all(axis=1) & (Xp[:, 2] > 0)
    remap = -np.ones(len(pick), dtype=int)
    remap[good] = np.arange(good.sum())
    obs = np.asarray([(remap[int(o[0])], o[1], o[2], o[3]) for o in obs if good[int(o[0])]])
    refined, _, rms = bundle([poses[k] for k in others], obs, Xp[good], fpx)
    for k, p in zip(others, refined):
        poses[k] = p
    print(f"  다듬은 뒤 다시 비춘 오차: {rms:.1f}px (점 {good.sum()}개)")
    poses[a.ref] = (np.eye(3), np.zeros(3))
    P = {k: np.hstack([poses[k][0], poses[k][1].reshape(3, 1)]) for k in ids}

    # 모든 순간의 몸 17점을 3D로 (기준 카메라 좌표, 아직 크기 모름)
    Nf = len(T)
    body = np.full((Nf, 23, 3), np.nan)
    for j in range(23):
        vis = np.stack([al[k][1][:, j] > 0 for k in ids], axis=1)
        for combo in {tuple(r) for r in vis if r.sum() >= 2}:
            m = (vis == np.asarray(combo)).all(axis=1)
            views = [ids[v] for v in range(len(ids)) if combo[v]]
            body[m, j] = triangulate([P[k] for k in views], [al[k][0][m, j] for k in views])

    def seg(i, j):
        return np.linalg.norm(body[:, i] - body[:, j], axis=1)

    centers = {k: -poses[k][0].T @ poses[k][1] for k in ids}
    # ⑤ 크기
    mid_sh, mid_hip = (body[:, L_SH] + body[:, R_SH]) / 2, (body[:, L_HIP] + body[:, R_HIP]) / 2
    total = np.linalg.norm(mid_sh - mid_hip, axis=1) + (seg(L_HIP, L_KN) + seg(R_HIP, R_KN)) / 2 + (seg(L_KN, L_AN) + seg(R_KN, R_AN)) / 2
    person_units = np.nanmedian(total) / SEGMENTS_OF_HEIGHT        # 사람 키 (아직 크기 모르는 단위)
    rig = None
    if a.rig:
        if len(ids) < 3:
            sys.exit(f"오류: --rig는 카메라 3대 이상일 때만 됩니다 (지금 {ids})")
        lens_h, radius = a.rig
        Pc = np.array([centers[k] for k in ids])
        m = Pc.mean(axis=0)
        _, sv, vt = np.linalg.svd(Pc - m)
        if sv[1] < 1e-6 * (sv[0] + 1e-12):
            sys.exit("오류: 카메라들이 한 줄에 있어 --rig를 쓸 수 없습니다")
        # 카메라들이 놓인 평면(3대면 딱 맞고, 4대 이상이면 가장 잘 맞는 평면) 위에서 카메라들을 지나는 원의 중심
        n = vt[2]
        q = (Pc - m) @ vt[:2].T
        A = np.column_stack([2 * q[:, 0], 2 * q[:, 1], np.ones(len(q))])
        sol, *_ = np.linalg.lstsq(A, (q ** 2).sum(1), rcond=None)
        cc = m + sol[0] * vt[0] + sol[1] * vt[1]
        rad = np.linalg.norm(Pc - cc, axis=1)
        scale = radius / rad.mean()
        if len(ids) > 3:
            off_h = np.abs((Pc - m) @ n) * scale
            print(f"  [잰 배치 확인] 원 가운데에서 거리 " + " · ".join(f"폰{k} {r_ * scale:.2f}m" for k, r_ in zip(ids, rad))
                  + f" (모두 {radius}m여야 함) · 평면에서 벗어난 높이 최대 {off_h.max() * 100:.0f}cm (렌즈 높이가 다르면 커짐)")
        rig = (n / np.linalg.norm(n), cc * scale, lens_h)
        how = f"잰 배치: 렌즈 높이 {lens_h}m · 가운데에서 {radius}m"
    elif a.dist:
        ca, cb, meters = int(a.dist[0]), int(a.dist[1]), float(a.dist[2])
        scale = meters / np.linalg.norm(centers[ca] - centers[cb])
        how = f"잰 거리 {ca}↔{cb} = {meters}m"
    else:
        scale = a.height / person_units
        how = f"키 {a.height}m"
    body *= scale
    for k in ids:
        poses[k] = (poses[k][0], poses[k][1] * scale)
        centers[k] = centers[k] * scale

    # ⑥ 세계 좌표: 위 = 사람이 선 방향(발목 가운데 → 어깨 가운데)의 대표값, 바닥 = 발 점들의 가장 낮은 쪽
    mid_sh, mid_an = (body[:, L_SH] + body[:, R_SH]) / 2, (body[:, L_AN] + body[:, R_AN]) / 2
    v = mid_sh - mid_an
    v = v[np.isfinite(v).all(axis=1)]
    v /= np.linalg.norm(v, axis=1, keepdims=True)
    up = np.median(v, axis=0)
    for _ in range(3):                                   # 많이 기울어진 순간(앉기·숙이기)은 빼고 다시
        keep = v @ (up / np.linalg.norm(up)) > 0.97
        up = v[keep].mean(axis=0)
    up /= np.linalg.norm(up)
    feet = body[:, 15:23].reshape(-1, 3)
    feet = feet[np.isfinite(feet).all(axis=1)]
    ground = np.percentile(feet @ up, 3)
    hips = (body[:, L_HIP] + body[:, R_HIP]) / 2
    hips = hips[np.isfinite(hips).all(axis=1)]
    center = hips.mean(axis=0)
    origin = center - up * (center @ up - ground)
    # 바닥을 디딘 발 점들이 이루는 평면 → 위 방향을 한 번 더 구해 본다 (사람 자세와 무관한 확인용)
    fh = body[:, 15:23] @ up
    low = np.full(Nf, -1)
    okf = np.isfinite(fh).any(axis=1)
    low[okf] = np.nanargmin(fh[okf], axis=1)
    pts = body[np.flatnonzero(okf), 15 + low[okf]]
    pts = pts[np.abs(pts @ up - ground) < 0.05]
    floor_n = None
    if len(pts) >= 50:
        _, sv, vt = np.linalg.svd(pts - pts.mean(axis=0), full_matrices=False)
        if sv[1] > 0.08 * np.sqrt(len(pts)):              # 발이 한 줄로만 움직였으면 평면을 믿지 않는다
            floor_n = vt[2] * np.sign(vt[2] @ up)
    check = ""
    if rig:
        # 잰 배치: 위 = 카메라들이 놓인 평면에 수직, 원점 = 카메라들에서 같은 거리인 점(원 가운데)의 바로 아래 바닥
        n, cc, lens_h = rig
        if n @ up < 0:
            n = -n
        tilt = np.degrees(np.arccos(np.clip(n @ up, -1, 1)))
        floor_person = ground - (cc @ n - lens_h)          # 사람 발로 본 바닥이 잰 바닥보다 얼마나 높은가
        off = center - cc
        off -= n * (off @ n)
        check = (f"  [확인] 사람으로 본 값과 비교: 위 방향 {tilt:.1f}° 차이 · 발바닥 높이 {floor_person * 100:+.0f}cm (0에 가까워야 함) · "
                 f"사람이 움직인 곳의 가운데가 원점에서 {np.linalg.norm(off) * 100:.0f}cm · 사람 키 추정 {person_units * scale:.2f}m")
        if floor_n is not None:
            ang = lambda a_, b_: np.degrees(np.arccos(np.clip(a_ @ b_, -1, 1)))
            check += f"\n  [확인] 발이 디딘 바닥의 기울기: 잰 배치의 위와 {ang(floor_n, n):.1f}° · 사람이 선 방향과 {ang(floor_n, up):.1f}° (작은 쪽이 더 믿을 만함)"
        up = n
        origin = cc - up * lens_h
    z = centers[a.ref] - origin
    z -= up * (z @ up)
    z /= np.linalg.norm(z)
    x = np.cross(up, z)
    Rw = np.stack([x, up, z])                             # 기준 카메라 좌표 → 세계: Xw = Rw (Xc − origin)

    out = {"format": "touching-cameras-1", "world": "미터, +Y 위, +Z = 기준(정면) 카메라 쪽, 오른손 좌표계. 원점 = 사람이 움직인 곳 가운데 바닥",
           "source": os.path.basename(a.recording), "created": datetime.datetime.now().strftime("%Y-%m-%dT%H:%M:%S"),
           "scale_from": how, "reproj_rms_px": round(float(rms), 2), "cameras": []}
    print(f"  크기 기준: {how}")
    if check:
        print(check)
    else:
        print(f"  사람 키 추정 {person_units * scale:.2f}m")
    for k in ids:
        R, t = poses[k]
        Rk = R @ Rw.T                                     # 세계 → 카메라 k
        tk = R @ origin + t
        pos = -Rk.T @ tk
        fx, fy, cx, cy, w, h = cams[k]["K"]
        out["cameras"].append({"cam": int(k), "R": [float(v) for v in Rk.ravel()], "t": [float(v) for v in tk], "position": [float(v) for v in pos],
                               "fx": float(fx), "fy": float(fy), "cx": float(cx), "cy": float(cy), "width": int(w), "height": int(h)})
        print(f"  카메라 {k}: 높이 {pos[1]:.2f}m · 가운데에서 {np.hypot(pos[0], pos[2]):.2f}m · 위치 ({pos[0]:+.2f}, {pos[1]:+.2f}, {pos[2]:+.2f})")
    for i, ka in enumerate(ids):
        for kb in ids[i + 1:]:
            print(f"  카메라 {ka}↔{kb} 거리 {np.linalg.norm(centers[ka] - centers[kb]):.2f}m  ← 줄자로 잰 값과 비교")
    seglen = {"위팔": (seg(5, 7) + seg(6, 8)) / 2, "아래팔": (seg(7, 9) + seg(8, 10)) / 2, "허벅지": (seg(11, 13) + seg(12, 14)) / 2, "정강이": (seg(13, 15) + seg(14, 16)) / 2}
    print("  뼈 길이(가운데값 · 흔들림): " + " · ".join(f"{n} {np.nanmedian(v) * 100:.0f}cm ±{np.nanstd(v) * 100:.1f}" for n, v in seglen.items()))

    path = a.out or (a.recording[:-4] if a.recording.endswith(".tmr") else a.recording) + ".cameras.json"
    with open(path, "w", encoding="utf-8") as fp:
        json.dump(out, fp, ensure_ascii=False, indent=1)
    print(f"  → {path}")

    if a.truth:
        truth = {c["cam"]: c for c in json.load(open(a.truth, encoding="utf-8"))["cameras"]}
        print("[정답과 비교]")
        for c in out["cameras"]:
            tr = truth[c["cam"]]
            dp = np.linalg.norm(np.asarray(c["position"]) - np.asarray(tr["position"]))
            dR = np.asarray(c["R"]).reshape(3, 3) @ np.asarray(tr["R"]).reshape(3, 3).T
            ang = np.degrees(np.arccos(np.clip((np.trace(dR) - 1) / 2, -1, 1)))
            print(f"  카메라 {c['cam']}: 위치 차이 {dp * 100:.1f}cm · 방향 차이 {ang:.2f}°")


if __name__ == "__main__":
    main()
