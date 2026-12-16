"""가상 강사 + 전시용 작은 서버 (12/16). 강사 없이도 "방에 들어가면 강사가 춤추고 있는" 레슨 룸을 만든다.

하는 일 (모두 이 컴퓨터 안에서만, 127.0.0.1 — 안무가 관절 자료가 인터넷으로 나가지 않는다)
  1. LiveKit 서버를 켠다 (키는 켤 때마다 새로 만든다)
  2. 가상 강사가 방에 들어가 관절값을 60fps로 보낸다 (토픽 "pose", PoseCodec Version 3) + 레슨 신호 (토픽 "lesson", LessonSignal Version 4)
     = 진짜 강사 노트북과 같은 통로 · 같은 형식. 춤과 서 있는 자세 = 12/10 안무가 수업 기록(me.tpl). 손 흔드는 팔만 계산으로 만든 동작
  3. 앱이 방에 들어올 때 부르는 주소 2개만 흉내 낸다: GET /api/auth/me · POST /api/rooms/{코드}/join (늘 수강생)
  4. 앱에서 누른 Option+숫자를 받는다: POST /cue/{번호}  (1 인사 · 2 강사 녹화 · 3 체크포인트 레슨, 누를 때마다 다음 단계 · 4 실시간으로)
앱은 전시 모드(exhibit.json)일 때만 이 서버를 쓴다.

    .venv/bin/python tools/exhibit_teacher.py                 # 맥
    .venv\\Scripts\\python.exe tools\\exhibit_teacher.py        # 전시 PC
녹화 다듬기는 앱의 PoseTrackSmoother · 촬영용 강사(FilmTeacher)와 같은 방법.
"""
import argparse, asyncio, json, os, re, secrets, shutil, signal, socket, struct, subprocess, sys, threading, time, urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
PARENT = [0, 0, 1, 2, 3, 2, 5, 6, 2, 8, 9, 0, 11, 12, 0, 14, 15]
FPS = 60


# ───────── 춤 만들기 ─────────

def read_track(path, a, b):
    raw = open(path, "rb").read()
    if raw[:4] != b"TPL1":
        sys.exit("수업 기록 파일이 아니에요: " + path)
    ver, size = raw[4], struct.unpack_from("<H", raw, 6)[0]
    n = (len(raw) - 16) // size
    r = np.frombuffer(raw, np.uint8, n * size, 16).reshape(n, size)
    t = r[:, :4].copy().view("<f4")[:, 0].astype(float)
    r = r[(t >= a) & (t <= b)]; t = t[(t >= a) & (t <= b)]
    f = lambda o, c: r[:, 4 + o:4 + o + c * 4].copy().view("<f4").astype(float)
    xyz = f(18, 51).reshape(-1, 17, 3)
    held = r[:, 16:20].copy().view("<u4")[:, 0]
    feet, fmask = (f(282, 6).reshape(-1, 2, 3), r[:, 4 + 280]) if ver >= 3 else (np.zeros((len(t), 2, 3)), np.zeros(len(t), np.uint8))
    with np.errstate(invalid="ignore"):          # 못 구한 주먹 값은 NaN
        hands = f(224, 14)
    return t, xyz, held, feet, fmask, hands.reshape(-1, 2, 7), r[:, 4 + 222]


def gauss(t, v, ok, sigma):
    out = v.copy()
    for i in range(len(t)):
        lo, hi = np.searchsorted(t, [t[i] - 3 * sigma, t[i] + 3 * sigma])
        w = np.exp(-(t[lo:hi] - t[i]) ** 2 / (2 * sigma * sigma)) * ok[lo:hi]
        if w.sum() > 0:
            out[i] = np.tensordot(w, v[lo:hi], 1) / w.sum()
    return out


def unit(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-6)


def angle(a, b):
    return np.degrees(np.arccos(np.clip((a * b).sum(-1), -1, 1)))


def glitches(t, d, bad, dev=28.0, win=0.1, jump=24.0, back=0.35):
    """방향 d(N×3)가 튄 칸. ① 앞뒤 win초의 가운데 값에서 dev도 넘게 벗어난 짧은 튐 ② 한 칸에 jump도 넘게 꺾였다가 back초 안에 되돌아온 뒤집힘"""
    bad = bad.copy()
    med = np.empty_like(d)
    for i in range(len(t)):
        lo, hi = np.searchsorted(t, [t[i] - win, t[i] + win + 1e-6])
        med[i] = np.median(d[lo:hi], 0)
    bad |= angle(d, unit(med)) > dev
    ok = np.flatnonzero(~bad)
    turn = angle(d[ok[:-1]], d[ok[1:]]) / np.maximum((t[ok[1:]] - t[ok[:-1]]) * FPS, 1)
    hop = np.flatnonzero(turn > jump)
    for i, j in zip(hop[:-1], hop[1:]):
        a, b = ok[i], ok[j + 1]
        if t[b] - t[a] < back and angle(d[a], d[b]) < 45:
            bad[a + 1:b] = True
    # 튄 칸의 바로 옆도 이미 끌려가 있다 → 한 칸씩 넓힌다
    return bad | np.roll(bad, 1) | np.roll(bad, -1)


def bridge(t, v, bad):
    """못 믿는 칸을 양옆의 흐름(기울기까지)으로 잇는다"""
    ok = np.flatnonzero(~bad)
    if len(ok) < 4 or len(ok) == len(t):
        return v.copy()
    out = v.copy()
    slope = np.gradient(gauss(t[ok], v[ok], np.ones(len(ok)), 0.03), t[ok], axis=0)
    k = np.clip(np.searchsorted(t[ok], t[bad]), 1, len(ok) - 1)
    a, b = ok[k - 1], ok[k]
    h = (t[b] - t[a])[:, None]; u = np.clip((t[bad][:, None] - t[a][:, None]) / h, 0, 1)
    g = np.minimum(h, 0.25)                      # 오래 못 본 곳은 기울기를 덜 믿는다 (엉뚱한 데로 휘지 않게)
    out[bad] = ((1 + 2 * u) * (1 - u) ** 2 * v[a] + u * (1 - u) ** 2 * g * slope[k - 1]
                + u * u * (3 - 2 * u) * v[b] + u * u * (u - 1) * g * slope[k])
    return out


def calm(t, v, speed, slow, fast, s_slow=0.07, s_fast=0.018):
    """가만히 있을 때만 떨림을 줄인다: 빠르면 거의 그대로(s_fast), 느리면 매끄럽게(s_slow)"""
    one = np.ones(len(t))
    w = np.clip((gauss(t, speed[:, None], one, 0.04)[:, 0] - slow) / (fast - slow), 0, 1)[:, None]
    return gauss(t, v, one, s_slow) * (1 - w) + gauss(t, v, one, s_fast) * w


def clean(t, x, held):
    """녹화 다듬기 (12/17): 튄 순간만 이어 붙이고 춤의 빠르기 · 크기는 살린다. 뼈 방향으로 다듬고 골반부터 다시 잇는다.
    예전 방식(전체를 0.1초 폭으로 뭉갬)은 빠른 동작을 22~40% 느리게 만들어 춤이 죽었다"""
    x = x.copy(); fix_elbows(x, 0.0)             # 뒤로 잘못 잡힌 아래팔을 먼저 앞으로 (나중에 하면 앞→뒤로 넘어가는 동안 팔이 접힌다)
    out = x.copy()
    root = x[:, 0]
    med = np.stack([np.median(root[slice(*np.searchsorted(t, [q - 0.12, q + 0.12]))], 0) for q in t])
    root = bridge(t, root, (held & 1 == 1) | (np.linalg.norm(root - med, axis=1) > 0.06))
    sp = np.linalg.norm(np.gradient(gauss(t, root, np.ones(len(t)), 0.03), t, axis=0), axis=1)
    out[:, 0] = calm(t, root, sp, 0.15, 0.6, 0.07, 0.03)
    dirs = {}
    for j in range(1, 17):
        v = x[:, j] - x[:, PARENT[j]]
        d = unit(v)
        bad = ((held >> j) & 1 == 1) | ((held >> PARENT[j]) & 1 == 1)
        d = unit(bridge(t, d, glitches(t, d, bad)))
        sp = np.linalg.norm(np.gradient(gauss(t, d, np.ones(len(t)), 0.025), t, axis=0), axis=1) * 57.3
        dirs[j] = unit(calm(t, d, sp, 40.0, 160.0))
        if j >= 11:                              # 다리는 사람이 낼 수 있는 빠르기까지만 (발목이 한 번에 12cm 튀던 곳)
            dirs[j] = limit_turn(dirs[j], 9.0)
        out[:, j] = out[:, PARENT[j]] + dirs[j] * np.median(np.linalg.norm(v, axis=1))
    # 팔꿈치가 뒤로 꺾였거나 너무 접힌 곳: 고친 자세로 서서히 넘어갔다 돌아온다 (칸마다 켜졌다 꺼지면 팔이 튄다)
    fixed = out.copy(); fix_elbows(fixed, 25.0)
    for w in (7, 10):
        need = (np.linalg.norm(fixed[:, w] - out[:, w], axis=1) > 0.01).astype(float)
        need = np.array([need[slice(*np.searchsorted(t, [q - 0.08, q + 0.08]))].max() for q in t])
        k = gauss(t, need[:, None], np.ones(len(t)), 0.05)
        e = out[:, w - 1]
        n = np.median(np.linalg.norm(out[:, w] - e, axis=1))
        a, b = unit(out[:, w] - e), unit(fixed[:, w] - e)
        out[:, w] = e + limit_turn(a * (1 - k) + b * k, 24.0) * n
    return out


def clean_hands(t, H, mask):
    """손바닥 · 손가락 방향 · 주먹 (결정 0021). 그 순간 실제로 본 값만 쓰고, 못 본 곳은 잇는다. (값 N×2×7, 쓸 수 있음 N×2)"""
    out, use = H.copy(), np.zeros((len(t), 2), bool)
    for s in (0, 1):
        seen = ((mask >> s) & 1 == 1) & ((mask >> (s + 2)) & 1 == 0) & np.isfinite(H[:, s, :6]).all(1)
        if seen.sum() < 30:
            continue
        for o in (0, 3):
            d = unit(np.where(seen[:, None], H[:, s, o:o + 3], 0))
            d[~seen] = [0, 1, 0]
            bad = glitches(t, d, ~seen, dev=35.0, win=0.15, jump=30.0, back=0.5)
            d = unit(bridge(t, d, bad))
            out[:, s, o:o + 3] = limit_turn(gauss(t, d, np.ones(len(t)), 0.05), 14.0)
        f = H[:, s, 6]; ok = seen & np.isfinite(f)
        if ok.sum() > 30:
            f = np.interp(t, t[ok], f[ok])
            f = np.array([np.median(f[slice(*np.searchsorted(t, [q - 0.12, q + 0.12]))]) for q in t])
            out[:, s, 6] = np.clip(gauss(t, f[:, None], np.ones(len(t)), 0.06)[:, 0], 0, 1)
        else:
            out[:, s, 6] = np.nan
        near = np.abs(t[:, None] - t[np.flatnonzero(seen)][None]).min(1)
        use[:, s] = near < 0.4                   # 0.4초 넘게 못 봤으면 손 값 없이 (팔만 따라간다)
    return out, use


def fix_elbows(x, min_deg=35.0):
    """팔꿈치가 몸 뒤로 꺾이면 앞으로, min_deg보다 접히면 그 각도까지 편다 (FilmTeacher.FixElbows와 같은 계산)"""
    for p in x:
        fw = np.cross(p[5] - p[8], p[2] - p[0])
        if np.linalg.norm(fw) < 1e-6:
            continue
        fw /= np.linalg.norm(fw)
        for s in (5, 8):
            E, u, v = p[s + 1].copy(), p[s] - p[s + 1], p[s + 2] - p[s + 1]
            lu, lv = np.linalg.norm(u), np.linalg.norm(v)
            if lu < 1e-4 or lv < 1e-4:
                continue
            un = u / lu
            perp = v - v.dot(un) * un
            ang = np.degrees(np.arccos(np.clip(u.dot(v) / lu / lv, -1, 1)))
            back = perp.dot(fw) < 0 and ang < 150
            if back:
                perp -= 2 * perp.dot(fw) * fw
            elif ang >= min_deg:
                continue
            pd = perp / np.linalg.norm(perp) if np.linalg.norm(perp) > 1e-4 else fw
            a = np.radians(max(ang, min_deg))
            p[s + 2] = E + (np.cos(a) * un + np.sin(a) * pd) * lv


def limit_turn(v, deg=12.0):
    """한 칸에 deg도 넘게 돌지 않게 (앞에서부터 · 뒤에서부터 한 번씩 해서 평균)"""
    u = v / np.maximum(np.linalg.norm(v, axis=1, keepdims=True), 1e-6)

    def go(q):
        q = q.copy()
        for i in range(1, len(q)):
            c = float(np.clip(q[i - 1].dot(q[i]), -1, 1)); a = np.arccos(c); m = np.radians(deg)
            if a > m:
                e = q[i] - c * q[i - 1]; k = np.linalg.norm(e)
                q[i] = np.cos(m) * q[i - 1] + np.sin(m) * (e / k if k > 1e-4 else 0)
                q[i] /= np.linalg.norm(q[i])
        return q
    w = go(u) + go(u[::-1])[::-1]
    n = np.linalg.norm(w, axis=1, keepdims=True)
    return np.where(n > 0.3, w / np.maximum(n, 1e-6), go(u))


def carry(u):
    """방향 u(N×3)를 따라 비틀림 없이 옮겨 간 옆 축"""
    b = np.empty_like(u); v = np.cross(u[0], [0.3, 0.2, 0.9])
    for i in range(len(u)):
        v = v - (v @ u[i]) * u[i]; v = v / max(np.linalg.norm(v), 1e-6); b[i] = v
    return b


def calm_palms(X, H, use, reach=85, step=5, quick=12.0):
    """손목이 사람이 못 도는 만큼 도는 것을 없앤다 (12/17). 12/10 녹화는 손바닥과 손등을 자주 헷갈려 오른손이 두 바퀴 가까이 돌았다.
    아래팔을 축으로 손바닥이 돈 각도를 '보통 각도 ± reach' 안에서만, 60fps 앞뒤를 다 보고 가장 덜 튀는 길로 고른다"""
    out, n = H.copy(), len(X)
    g = np.arange(n) / FPS; one = np.ones(n)
    for s, (sh, el, wr) in enumerate(((5, 6, 7), (8, 9, 10))):
        u = unit(X[:, wr] - X[:, el]); up = unit(X[:, sh] - X[:, el])
        bend = np.linalg.norm(np.cross(u, up), axis=1)
        # 팔이 펴지면 팔꿈치로는 기준을 못 잡는다 → 아래팔을 따라 옮겨 가는 축(base)을 쓰고, 굽은 순간의 팔꿈치로만 바로잡는다
        base = carry(u); turn = np.cross(u, base)
        z = ((up * base).sum(1) + 1j * (up * turn).sum(1)) * np.clip((bend - 0.5) / 0.3, 1e-4, 1)   # 30도 안으로 펴지면 믿지 않고 짧은 쪽으로 잇는다
        z = gauss(g, np.stack([z.real, z.imag], 1), one, 0.12)
        ph = np.unwrap(np.arctan2(z[:, 1], z[:, 0]))
        ph = gauss(g, ph[:, None], np.hypot(z[:, 0], z[:, 1]) + 1e-4, 0.12)
        r = base * np.cos(ph) + turn * np.sin(ph); side = np.cross(u, r)
        palm = H[:, s, 3:6]; c, d = (palm * r).sum(1), (palm * side).sum(1)
        sure = np.hypot(c, d) * use[:, s]
        if (sure > 0.5).sum() < 30:
            continue
        a = np.degrees(np.arctan2(d, c))
        z = np.exp(1j * np.radians(a)); mid = np.degrees(np.angle((z * sure).sum()))
        for _ in range(10):                      # 보통 각도 = 잘못 읽은 값에 끌려가지 않는 가운데
            off = (a - mid + 180) % 360 - 180
            near = np.abs(off) < 70
            mid += (off * sure * near).sum() / max((sure * near).sum(), 1e-6)
        grid = np.arange(-reach, reach + 1, step, float)
        off = ((a - mid)[:, None] - grid + 180) % 360 - 180
        cost = np.minimum(np.abs(off) / 45, 1.0)
        cost = np.minimum(cost, np.minimum(np.abs((off + 360) % 360 - 180) / 45, 1.0) * 0.7 + 0.3)   # 손등을 손바닥으로 읽은 경우
        cost = cost * sure[:, None]
        move = ((grid[:, None] - grid) / quick) ** 2 * 0.6
        best, back = cost[0].copy(), np.zeros((n, len(grid)), int)
        for i in range(1, n):
            q = best + move; back[i] = q.argmin(1)
            best = q[np.arange(len(grid)), back[i]] + cost[i]
        k = np.empty(n, int); k[-1] = best.argmin()
        for i in range(n - 1, 0, -1):
            k[i - 1] = back[i, k[i]]
        th = np.radians(mid + gauss(g, grid[k][:, None], one, 0.06)[:, 0])[:, None]
        v = r * np.cos(th) + side * np.sin(th)
        f = unit(H[:, s, :3])
        tilt = (f * u).sum(1)[:, None]           # 손가락은 아래팔에서 50도 넘게 꺾이지 않게
        low = unit(f - tilt * u)
        f = np.where(tilt < 0.643, 0.643 * u + 0.766 * low, f)
        f = limit_turn(gauss(g, unit(f), one, 0.04), 10.0)
        out[:, s, :3] = f
        v = limit_turn(unit(v - (v * f).sum(1)[:, None] * f), 12.0)
        out[:, s, 3:6] = unit(v - (v * f).sum(1)[:, None] * f)
    return out


def make_clip(lesson, a, b):
    """수업 시각 a~b초를 다듬어 60fps로: 자세 N×17×3 · 발 N×2×3 · 발 있음 N · 손 N×2×7 · 손 있음 N×2"""
    t, x, held, feet, fm, H, hm = read_track(os.path.join(lesson, "me.tpl"), a - 1.5, b + 1.5)
    if len(t) < 30:
        sys.exit("그 자리의 강사 기록이 없어요")
    x = clean(t, x, held)
    H, hu = clean_hands(t, H, hm)
    # 12/10 녹화는 발 높이가 천천히 오르내려 강사가 떠 보인다 → 오래 떠 있는 만큼은 바닥으로 내리고, 짧은 점프만 남긴다
    low = x[:, [13, 16], 1].min(1)
    base = np.array([np.median(low[slice(*np.searchsorted(t, [q - 0.75, q + 0.75]))]) for q in t])
    x[:, :, 1] += 0.08 - gauss(t, base, np.ones(len(t)), 0.15)[:, None]
    g = np.arange(a, b, 1 / FPS)
    near = np.clip(np.searchsorted(t, g), 0, len(t) - 1)
    at = lambda v: np.stack([np.interp(g, t, c) for c in v.reshape(len(t), -1).T], 1).reshape(len(g), *v.shape[1:])
    both = (fm & 3) == 3
    F = unit(gauss(t, feet, both.astype(float), 0.06)[near])
    X, hu = at(x), hu[near]
    return X, F, both[near], calm_palms(X, at(H), hu), hu


def wave(p, t, w):
    """선 자세 p에 오른팔 흔들기를 w(0~1)만큼 섞는다. 팔 길이는 그대로"""
    side = p[8] - p[5]; side[1] = 0; side /= np.linalg.norm(side)
    fw = np.cross(p[5] - p[8], [0, 1.0, 0]); fw /= np.linalg.norm(fw)
    up = np.array([0, 1.0, 0])
    u = 0.85 * side - 0.1 * up + 0.35 * fw
    f = up + (0.15 + 0.45 * np.sin(2 * np.pi * 1.6 * t)) * side + 0.25 * fw
    q = p.copy()
    for a, b, d in ((8, 9, u), (9, 10, f)):
        v = p[b] - p[a]; n = np.linalg.norm(v)
        m = v / n * (1 - w) + d / np.linalg.norm(d) * w
        q[b] = q[a] + m / np.linalg.norm(m) * n
    return q


class Teacher:
    """강사가 지금 하는 일. cue()는 HTTP 쪽에서, tick()은 보내는 쪽에서 부른다"""
    COUNT, WAVE = 3.0, 3.6
    LEAD = 2.0                                   # 춤 시작 전 이만큼부터 녹화 속 강사가 자리로 걸어온다

    def __init__(self, lesson, number):
        cps = json.load(open(os.path.join(lesson, "checkpoints.json"), encoding="utf-8"))["checkpoints"]
        c = next((c for c in cps if c["number"] == number), None)
        if c is None:
            sys.exit(f"체크포인트 {number}번이 없어요")
        self.len, self.music = c["endSec"] - c["startSec"], c.get("musicStart", 0.0)
        self.X, *self.more = make_clip(lesson, c["startSec"] - self.LEAD, c["endSec"] + 1.2)
        i, j = int(self.LEAD * FPS), int((self.LEAD + self.len) * FPS)
        self.X -= self.X[i:j, 0].mean(0) * [1, 0, 1]             # 춤추는 자리의 가운데 = 제자리
        # 기다리는 자세 = 춤 시작 전에 가만히 서 있던 때 (가장 덜 움직인 1.6초). 앞뒤로 오가며 되풀이
        t, x, *_ = read_track(os.path.join(lesson, "me.tpl"), max(0, c["startSec"] - 12), c["startSec"])
        best = min(np.arange(t[0] + 0.5, t[-1] - 2.2, 0.2), key=lambda q: np.ptp(x[(t >= q) & (t <= q + 1.6)], axis=0).mean())
        I, *more = make_clip(lesson, best, best + 1.6)
        I -= I[:, 0].mean(0) * [1, 0, 1]
        self.IX, *self.idle = (np.concatenate([v, v[::-1]]) for v in (I, *more))
        self.lock = threading.Lock()
        self.seq = 0
        self.reset()
        self.out = self.IX[0].copy(); self.snap = self.out; self.snap_at = -9.0

    def reset(self):
        """새 수강생이 들어왔다: 체크포인트 번호 · 레슨 단계를 처음부터"""
        self.mode, self.since, self.count = "idle", time.perf_counter(), 0
        self.marking = self.playing = self.point = False
        self.wave_at = -99.0
        self.step = 0                            # 0 = 실시간, 1~5 = 체크포인트 방의 단계
        self.pos, self.speed, self.attempt = 0.0, 1.0, 1
        self.joint = 10
        self.want = 1
        self.view = None                         # (돌린 각도, 위아래, 거리 배율, 옮긴 자리 xyz)
        self.move = None                         # (시작 시각, 걸리는 시간, 처음, 끝)
        self.base, self.mirror = 5.0, False

    def look(self, yaw, pitch, dist, pan=(0, 0, 0), sec=2.0):
        a = self.view or (0.0, self.base, 1.0, 0.0, 0.0, 0.0)
        self.view = a
        self.move = (time.perf_counter(), sec, a, (yaw, pitch, dist, *pan))

    def switch(self, mode):
        self.mode, self.since = mode, time.perf_counter()
        self.snap, self.snap_at = self.out, self.since

    def cue(self, n, q):
        """Option+숫자. 화면에 잠깐 띄울 말을 돌려준다"""
        with self.lock:
            now = time.perf_counter()
            num = lambda k, d: float(q[k][0]) if k in q else d
            self.mirror = num("mirror", 0) > 0.5
            if self.view is None:
                self.base = num("pitch", 5.0)
            if self.mode == "dance":
                return False, "강사가 녹화하는 중이에요 · 끝나면 눌러 주세요"
            if n == 1:
                if self.step:
                    return False, "인사는 체크포인트 방에서 나온 뒤에 (Option 4)"
                self.wave_at = now
                return True, "강사가 인사해요"
            if n == 2:
                if self.step:
                    self.leave()
                self.wave_at = -99.0
                self.switch("dance")
                return True, "3 · 2 · 1 뒤에 강사가 춤을 녹화해요"
            if n == 3:
                if not self.count:
                    return False, "체크포인트가 아직 없어요 · 먼저 Option 2"
                self.step = self.step + 1 if self.step < 5 else 2
                if self.step == 1:
                    self.pos, self.speed, self.attempt, self.playing = -1.0, 1.0, 1, True
                    return True, f"체크포인트 {self.count} · 강사 녹화를 보며 따라 춰요"
                if self.step == 2:
                    self.playing = False
                    if self.pos >= self.len or self.pos < 1:   # 끝까지 췄거나 막 시작했으면 춤 가운데 자세를 보여 준다
                        self.pos = self.len * 0.45
                    self.look(90, self.base + 5, 0.95, sec=2.5)
                    return True, "옆에서 볼게요"
                if self.step == 3:
                    self.joint = int(num("joint", 10)); self.point = True
                    self.look(90, self.base + 3, 0.5, (num("px", 0), num("py", 0), num("pz", 0)), 2.0)
                    return True, "여기를 보세요" + (" · " + q["name"][0] if "name" in q else "")
                self.point = False
                self.look(0, self.base, 1.0, sec=1.5)
                self.pos, self.attempt, self.playing = -1.0, self.attempt + 1, True
                self.speed = 0.5 if self.step == 4 else 1.0
                if self.step == 4:               # 느리게는 처음의 서 있는 부분을 건너뛰고 춤 5초부터 (12/17 현수)
                    self.pos = min(5.0, self.len * 0.3)
                return True, "천천히 다시 해 봐요 · 0.5배" if self.step == 4 else "원래 빠르기로 다시 · 1배"
            if n == 4:
                self.leave()
                return True, "실시간으로 돌아왔어요"
            return False, "Option 1 인사 · 2 녹화 · 3 레슨 · 4 실시간"

    def leave(self):
        if self.step:
            self.look(0, self.base, 1.0, sec=0.8)
        self.step, self.playing, self.point = 0, False, False

    def tick(self, now, dt):
        """(자세, 발, 발 값 있음, 손, 손 값 있음)"""
        with self.lock:
            e = now - self.since
            if self.mode == "dance" and e >= self.COUNT - self.LEAD:
                if self.snap_at < self.since + self.COUNT - self.LEAD - 1e-6:
                    self.snap, self.snap_at = self.out, now
                at = e - self.COUNT              # 0 = 녹화 시작
                self.marking = 0 <= at < self.len
                if at >= self.len and self.count < self.want:
                    self.count = self.want
                    print(f"[강사] 체크포인트 {self.count} 녹화 끝 ({self.len:.0f}초)", flush=True)
                i = int((at + self.LEAD) * FPS)
                if i >= len(self.X):
                    self.switch("idle"); i = len(self.X) - 1
                x, more = self.X[i], [v[i] for v in self.more]
            else:
                if self.mode == "dance":
                    self.want = self.count + 1
                i = int(now * FPS) % len(self.IX)
                x, more = self.IX[i], [v[i] for v in self.idle]
                w = now - self.wave_at
                if 0 <= w < self.WAVE:
                    k = np.clip(min(w, self.WAVE - w) / 0.5, 0, 1)
                    x = wave(x, w, k * k * (3 - 2 * k))
                    more = more[:3] + [(more[3][0], False)]   # 흔드는 팔의 손은 팔을 따라가게
            u = (now - self.snap_at) / 0.9       # 동작이 바뀔 때 0.9초 섞는다
            if u < 1:
                u = max(u, 0); u = u * u * (3 - 2 * u)
                x = self.snap * (1 - u) + x * u
            self.out = x
            if self.step and self.playing:
                self.pos += dt * self.speed
                if self.pos >= self.len:
                    self.pos, self.playing = self.len, False
            if self.move:
                t0, sec, a, b = self.move
                k = min(1.0, (now - t0) / sec); k2 = k * k * (3 - 2 * k)
                self.view = tuple(p + (q - p) * k2 for p, q in zip(a, b))
                if k >= 1:
                    self.move = None
            return (x, *more)

    def state(self):
        """바뀌었는지 보려고: 시계처럼 흐르는 값(자리)은 뺀다"""
        with self.lock:
            return (self.marking, self.step > 0, self.playing, self.speed, self.attempt, self.point, self.joint, self.count, self.view, self.step and not self.playing and round(self.pos, 2))

    def signal(self):
        """LessonSignalCodec Version 4, 60바이트"""
        with self.lock:
            self.seq = (self.seq + 1) & 0xFFFF
            cp = self.step > 0
            b = bytearray(60)
            fl = (2 if cp and self.playing else 0) | (4 if self.point else 0) | (8 if self.marking else 0) | (16 if cp else 0)
            struct.pack_into("<BBHBBBB", b, 0, 0x53, 4, self.seq, fl, 1 if self.point else 0, self.joint, 0)
            # 끝까지 왔으면 길이보다 조금 크게: 받는 쪽이 잰 길이가 몇 ms 길어도 "끝"으로 알아듣게
            pos = (self.len + 1.0 if self.pos >= self.len else self.pos) if cp else self.music if self.marking else 0.0
            struct.pack_into("<ffHHfff", b, 8, self.speed if cp else 1.0, 0.0, self.want if self.marking else self.count if cp else 0, self.attempt if cp else 0, pos, 0.0, 0.0)
            v = self.view
            b[32] = (1 | (2 if self.mirror else 0)) if v else 0
            struct.pack_into("<6f", b, 36, *(v or (0, 0, 1, 0, 0, 0)))
            return bytes(b)


def packet(seq, now, x, f, ok, hand, hok):
    """PoseCodec Version 3, 346바이트"""
    b = bytearray(346)
    b[0], b[1], b[16] = 0x54, 3, 17
    struct.pack_into("<Hd", b, 2, seq & 0xFFFF, now)
    b[18:222] = np.asarray(x, "<f4").tobytes()
    b[222] = (1 if hok[0] else 0) | (2 if hok[1] else 0)
    b[224:280] = np.asarray(hand, "<f4").tobytes()
    if ok:
        b[280] = 3
        b[282:306] = np.asarray(f, "<f4").tobytes()
    return bytes(b)


# ───────── 서버 ─────────

def find_livekit():
    exe = "livekit-server" + (".exe" if os.name == "nt" else "")
    for p in (os.environ.get("LIVEKIT_SERVER"), os.path.join(HERE, "livekit", exe), os.path.join(os.path.expanduser("~"), "tools", "livekit", exe)):
        if p and os.path.isfile(p):
            return p
    return shutil.which("livekit-server") or sys.exit("livekit-server를 찾지 못했어요 (tools/livekit 폴더에 넣거나 LIVEKIT_SERVER에 경로를)")


def token(key, secret, room, identity, name):
    import base64, hashlib, hmac
    b64 = lambda d: base64.urlsafe_b64encode(d).rstrip(b"=").decode()
    now = int(time.time())
    claims = {"iss": key, "sub": identity, "name": name, "nbf": now - 10, "exp": now + 86400,
              "video": {"room": room, "roomJoin": True, "canPublish": True, "canSubscribe": True, "canPublishData": True}}
    s = b64(b'{"alg":"HS256","typ":"JWT"}') + "." + b64(json.dumps(claims).encode())
    return s + "." + b64(hmac.new(secret.encode(), s.encode(), hashlib.sha256).digest())


def serve(a, key, secret, teacher):
    url = f"ws://127.0.0.1:{a.livekit_port}"

    class H(BaseHTTPRequestHandler):
        def reply(self, code, obj):
            body = json.dumps(obj, ensure_ascii=False).encode()
            self.send_response(code)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def do_GET(self):
            if self.path == "/api/auth/me":
                return self.reply(200, {"username": "수강생", "role": "student"})
            self.reply(404, {"message": "전시용 서버에는 없는 기능이에요"})

        def do_POST(self):
            raw = self.rfile.read(int(self.headers.get("Content-Length") or 0))
            u = urllib.parse.urlsplit(self.path)
            c = re.fullmatch(r"/cue/(\d)", u.path)
            if c:
                try:
                    ok, msg = teacher.cue(int(c.group(1)), urllib.parse.parse_qs(u.query))
                except ValueError:
                    ok, msg = False, "값이 이상해요"
                print(f"[Option {c.group(1)}] {msg}", flush=True)
                return self.reply(200, {"ok": ok, "message": msg, "step": teacher.step})
            m = re.fullmatch(r"/api/rooms/(\d{6})/join", self.path)
            if not m:
                return self.reply(404, {"message": "전시용 서버에는 없는 기능이에요"})
            try:
                name = json.loads(raw or b"{}").get("displayName") or "수강생"
            except ValueError:
                name = "수강생"
            ident = "student-" + secrets.token_hex(3)
            with teacher.lock:
                teacher.reset()
            print(f"[입장] {name} ({ident})", flush=True)
            self.reply(200, {"serverUrl": url, "token": token(key, secret, a.room, ident, name), "room": a.room,
                             "code": m.group(1), "identity": ident, "displayName": name, "role": "student"})

        def log_message(self, *_):
            pass

    s = ThreadingHTTPServer(("127.0.0.1", a.port), H)
    threading.Thread(target=s.serve_forever, daemon=True).start()
    return url


async def teach(a, url, tok, teacher):
    from livekit import rtc
    while True:                                  # 끊기면 다시 들어간다
        room = rtc.Room()
        lost = asyncio.Event()
        room.on("disconnected", lambda *_: lost.set())
        try:
            await room.connect(url, tok)
            print("[강사] 방에 들어왔어요 · Option 1 인사 · 2 녹화 · 3 레슨 · 4 실시간", flush=True)
            start, i, info = time.perf_counter(), 0, 0.0
            last, told, told_at = start, None, 0.0
            late = sent = 0; rep = start
            while not lost.is_set():
                now = time.perf_counter()
                k = int((now - start) * FPS)
                if k > i + 1:
                    late += k - i - 1            # 밀리면 쌓지 않고 건너뛴다
                i = max(i + 1, k)
                b = packet(i, now, *teacher.tick(now, now - last))
                last = now
                await room.local_participant.publish_data(b, reliable=False, topic="pose")
                st = teacher.state()             # 레슨 신호: 바뀌면 바로(초당 20번까지), 아니면 0.5초마다 (LessonStage.PollSignal과 같게)
                if now - told_at > (0.05 if st != told else 0.5):
                    told, told_at = st, now
                    await room.local_participant.publish_data(teacher.signal(), reliable=True, topic="lesson")
                sent += 1
                if now - info > 1.0:             # 강사 캐릭터 (LessonLiveKit.InfoCharacter). 늦게 들어온 사람도 받게 되풀이
                    info = now
                    await room.local_participant.publish_data(bytes([1, a.character]), reliable=True, topic="info")
                if now - rep > 30:
                    print(f"[강사] {sent / (now - rep):.0f}fps · 건너뜀 {late} · 같은 방 {len(room.remote_participants)}명", flush=True)
                    rep, sent, late = now, 0, 0
                wait = max(0.0, start + (i + 1) / FPS - time.perf_counter())
                # Windows의 asyncio.sleep은 15.6ms 단위라 60fps가 들쭉날쭉하다 → 정밀한 time.sleep을 다른 스레드에서
                await (asyncio.to_thread(time.sleep, wait) if os.name == "nt" else asyncio.sleep(wait))
        except Exception as e:
            print("[강사] 다시 연결해요:", e, flush=True)
        try:
            await room.disconnect()
        except Exception:
            pass
        await asyncio.sleep(1)


def main():
    for s in (sys.stdout, sys.stderr):
        s.reconfigure(encoding="utf-8", errors="replace")
    p = argparse.ArgumentParser(description="가상 강사 + 전시용 작은 서버")
    folders = [os.path.join(ROOT, "data", "lessons"), os.path.join(os.path.expanduser("~"), "AppData", "LocalLow", "Touching", "WEIV", "lessons")]
    p.add_argument("--lesson", default="lesson_20261210_182141", help="수업 기록 폴더 이름 (또는 경로)")
    p.add_argument("--checkpoint", type=int, default=1, help="강사가 출 체크포인트 번호 (그 수업의)")
    p.add_argument("--character", type=int, default=1, help="강사 캐릭터 (0 남 · 1 여)")
    p.add_argument("--port", type=int, default=8090)
    p.add_argument("--livekit-port", type=int, default=7890)
    p.add_argument("--room", default="weiv-exhibit")
    a = p.parse_args()
    lesson = next((d for d in [a.lesson] + [os.path.join(f, a.lesson) for f in folders] if os.path.isfile(os.path.join(d, "me.tpl"))), None)
    if not lesson:
        sys.exit("수업 기록을 찾지 못했어요: " + a.lesson)
    print("[준비] 안무가 동작을 다듬는 중…", flush=True)
    teacher = Teacher(lesson, a.checkpoint)
    print(f"[준비] 춤 {teacher.len:.0f}초", flush=True)

    key, secret = "weiv" + secrets.token_hex(4), secrets.token_hex(24)
    q = a.livekit_port
    cfg = json.dumps({"port": q, "bind_addresses": ["127.0.0.1"], "keys": {key: secret}, "logging": {"level": "warn"},
                      "rtc": {"udp_port": q + 2, "use_external_ip": False, "ips": {"includes": ["127.0.0.1/32"]}, "node_ip": "127.0.0.1", "enable_loopback_candidate": True}})
    for port in (a.port, q):
        with socket.socket() as c:
            if c.connect_ex(("127.0.0.1", port)) == 0:
                sys.exit(f"이미 켜져 있어요 (포트 {port}). 먼저 켠 창을 닫고 다시 켜 주세요")
    lk = subprocess.Popen([find_livekit(), "--config-body", cfg])

    def stop(*_):                                # 창을 닫거나 끄면 LiveKit도 반드시 같이 끈다 (남으면 다음에 못 켠다)
        lk.kill()
        os._exit(0)
    for name in ("SIGTERM", "SIGHUP", "SIGINT", "SIGBREAK"):
        if hasattr(signal, name):
            signal.signal(getattr(signal, name), stop)
    try:
        url = serve(a, key, secret, teacher)
        time.sleep(1.5)
        if lk.poll() is not None:
            sys.exit("LiveKit 서버가 켜지지 않았어요 (이미 켜 둔 창이 있는지 확인해 주세요)")
        print(f"[준비] 켜졌어요 · 앱 서버 http://127.0.0.1:{a.port} · 이 창을 닫으면 강사가 사라져요", flush=True)
        asyncio.run(teach(a, url, token(key, secret, a.room, "teacher", "강사"), teacher))
    finally:
        lk.kill()


if __name__ == "__main__":
    main()
