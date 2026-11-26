"""카메라 수 비교 영상 (막대 인형, mp4): 사람(정면 폰 영상) | 1대 MediaPipe | 2대 | 3대 를 같은 순간 · 같은 각도로 나란히

  .venv/bin/python tools/compare_video.py A dance                 # → data/results/compare_A_dance.mp4
  .venv/bin/python tools/compare_video.py A dance --pair 2,3      # 2대 칸에 쓸 조합 (기본: 풀린 관절이 가장 많은 조합)
  .venv/bin/python tools/compare_video.py A dance --start 5 --seconds 15
  .venv/bin/python tools/compare_video.py --frames data/results/frames_A_dance   # Unity 비교 재생이 저장한 장들 → mp4
  .venv/bin/python tools/compare_video.py A dance --export        # Unity "비교 재생" 화면용: data/results/compare/A_dance/ (3·2·1대 CSV + meta.json), 영상은 안 만듦

찾는 파일 (camera_count.py와 같은 이름 규칙)
  녹화 _<회차>_<동작>.tmr · 보정 _<회차>_보정.cameras.json · 정면 영상 _<회차>_<동작>.front.vid · 1대 3D data/video3d/<회차>_<동작>.csv
  1대 CSV가 없고 정면 영상이 있으면 tools/front_video.py --to3d 를 먼저 돌린다
보는 각도: 정면에서 35° 돌린 비스듬한 옆 (정면에서만 보면 1대의 깊이 틀림이 안 보인다)
색: 라임 = 그 대수의 결과 · 회색 반투명 = 3대(기준) · 주황 점 = 한 대만 본 관절을 채운 것 · 빨강 = 그 순간 못 잡은 관절
엔진의 떨림 거르기(One Euro)는 없는 원래 계산값이다. 결과 영상은 data/results/ (git 제외)
"""
import argparse
import os
import re
import struct
import subprocess
import sys

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import camera_count as cc  # noqa: E402
from calibrate import align, load  # noqa: E402

W, H, FPS = 1920, 1080, 30
BONES = [5, 7, 7, 9, 6, 8, 8, 10, 5, 6, 11, 12, 5, 11, 6, 12, 11, 13, 13, 15, 12, 14, 14, 16, 0, 5, 0, 6]
BG, PANEL, LIME, GHOST, ORANGE, RED, DIM, WHITE = (11, 14, 22), (20, 25, 38), (201, 227, 138), (110, 116, 130), (227, 145, 43), (240, 74, 74), (150, 155, 165), (240, 240, 240)
FONT = "/System/Library/Fonts/AppleSDGothicNeo.ttc"


def font(size, bold=False):
    try:
        return ImageFont.truetype(FONT, size, index=6 if bold else 0)
    except OSError:
        return ImageFont.load_default()


def read_vid(path):
    out = []
    with open(path, "rb") as fp:
        if fp.read(4) != b"TVID":
            return out
        while True:
            h = fp.read(12)
            if len(h) < 12:
                return out
            n, t = struct.unpack("<Id", h)
            d = fp.read(n)
            if len(d) < n:
                return out
            out.append((t, d))


def frames_to_mp4(folder, fps=30):
    """Unity 비교 재생 화면이 저장한 PNG 장들 → mp4 (같은 폴더 이름.mp4)"""
    files = sorted(f for f in os.listdir(folder) if f.endswith(".png"))
    if not files:
        sys.exit(f"오류: PNG가 없다 ({folder})")
    first = cv2.imread(os.path.join(folder, files[0]))
    h, w = first.shape[:2]
    out = folder.rstrip("/") + ".mp4"
    wr = cv2.VideoWriter(out, cv2.VideoWriter_fourcc(*"mp4v"), fps, (w, h))
    for f in files:
        img = cv2.imread(os.path.join(folder, f))
        if img is not None:
            wr.write(img if img.shape[:2] == (h, w) else cv2.resize(img, (w, h)))
    wr.release()
    print(f"→ {out}  ({len(files)}장 · {len(files) / fps:.1f}초 · {w}×{h})")


def compose_unity(folder, skel_only=2.0, fade=1.5):
    """Unity CompareRender가 뽑은 캐릭터 PNG + 뼈 위치(bones.jsonl) → 최종 비교 영상.
    처음 skel_only초는 스켈레톤만 → fade초 동안 캐릭터가 입혀짐 → 그 뒤 캐릭터 + 옅은 스켈레톤. 1 · 2대 칸에 3대 고스트(회색)"""
    import json
    folder = folder.rstrip("/")
    m = re.match(r"unity_([A-Za-z])_(\w+)$", os.path.basename(folder))
    if not m:
        sys.exit("폴더 이름이 unity_<회차>_<동작> 이 아니다")
    r, mo = m.group(1), m.group(2)
    meta = json.load(open(os.path.join(os.path.dirname(folder), "compare", f"{r}_{mo}", "meta.json"), encoding="utf-8"))
    rows = [json.loads(l) for l in open(os.path.join(folder, "bones.jsonl"), encoding="utf-8") if l.strip()]
    frames = read_vid(meta["front_video"]) if meta.get("front_video") and os.path.exists(meta["front_video"]) else []
    vtimes = np.array([t for t, _ in frames]) if frames else None
    out = folder + ".mp4"
    wr = cv2.VideoWriter(out, cv2.VideoWriter_fourcc(*"mp4v"), FPS, (W, H))
    f_title, f_head, f_small = font(34, True), font(26, True), font(21)
    top, bottom = 90, 150
    pw = (W - 50) // 4
    panels = [(10 + i * (pw + 10), top, pw, H - top - bottom) for i in range(4)]
    one = "1대 · 폰 RTMW + MotionBERT" if meta.get("one", "rtmw") == "rtmw" else "1대 · 정면 영상 + MediaPipe"
    pair = meta.get("pair", [])
    names = ["사람 (정면 폰 영상)", one, f"2대 {pair} · 삼각측량 + 채우기", "3대 · 삼각측량 + 채우기"]
    a1 = meta.get("angle1")
    stats = ["", f"3대와 각도 {a1:.0f}°" if a1 is not None else "1대 결과 없음",
             f"3대와 {meta['diff2_cm']:.0f}cm · {meta['angle2']:.0f}° · 풀린 관절 {meta['rate2']:.0f}%", f"기준 · 풀린 관절 {meta['rate3']:.0f}%"]
    lost = np.array(meta.get("lost2", [0]))
    dur = max(meta["duration"], 1e-6)
    for row in rows:
        i, t = row["i"], row["t"]
        a = float(np.clip((t - skel_only) / fade, 0, 1))                 # 0 = 스켈레톤만 · 1 = 캐릭터
        img = Image.new("RGB", (W, H), BG)
        d = ImageDraw.Draw(img, "RGBA")
        d.text((24, 22), "같은 춤, 카메라 수만 다르게", font=f_title, fill=WHITE)
        d.text((W - 24, 28), f"{r}회차 · {mo} · {t:5.1f}초", font=f_head, fill=DIM, anchor="ra")
        for j, (x0, y0, w0, h0) in enumerate(panels):
            d.rectangle([x0, y0, x0 + w0, y0 + h0], fill=PANEL)
            d.text((x0 + 16, y0 + 14), names[j], font=f_head, fill=WHITE)
            d.text((x0 + 16, y0 + h0 - 40), stats[j], font=f_small, fill=DIM)
            bx0, by0, bw, bh = x0 + 4, y0 + 56, w0 - 8, h0 - 56 - 54
            if j == 0:
                if frames:
                    vi = int(np.clip(np.searchsorted(vtimes, meta["video_t0"] + t) - 1, 0, len(frames) - 1))
                    fr = cv2.imdecode(np.frombuffer(frames[vi][1], np.uint8), cv2.IMREAD_COLOR)
                    if fr is not None:
                        fr = cv2.cvtColor(fr, cv2.COLOR_BGR2RGB)
                        fh, fw = fr.shape[:2]
                        sc_ = min(bw / fw, bh / fh)
                        im = Image.fromarray(fr).resize((int(fw * sc_), int(fh * sc_)))
                        img.paste(im, (int(bx0 + (bw - im.width) / 2), int(by0 + (bh - im.height) / 2)))
                else:
                    d.text((x0 + w0 / 2, y0 + h0 / 2), "정면 영상 없음", font=f_small, fill=DIM, anchor="mm")
                continue
            png = os.path.join(folder, f"k{j}_{i:05d}.png")
            if not os.path.exists(png):
                d.text((x0 + w0 / 2, y0 + h0 / 2), "결과 없음", font=f_small, fill=DIM, anchor="mm")
                continue
            ch = Image.open(png).convert("RGB")
            sc_ = min(bw / ch.width, bh / ch.height)
            cw, chh = int(ch.width * sc_), int(ch.height * sc_)
            cx0, cy0 = int(bx0 + (bw - cw) / 2), int(by0 + (bh - chh) / 2)
            if a > 0:
                ch = ch.resize((cw, chh))
                cover = Image.new("RGB", (cw, chh), PANEL)
                img.paste(Image.blend(cover, ch, a), (cx0, cy0))
            P = lambda u, v: (cx0 + u * cw, cy0 + v * chh)

            def sticks(key, col, width):
                for s_ in row.get(key, []):
                    d.line([P(s_[0], s_[1]), P(s_[2], s_[3])], fill=col, width=width)
            if j in (1, 2):
                sticks("g" + str(j), GHOST + (110 if a < 1 else 80,), 12)
            sticks("s" + str(j), LIME + (int(255 * (1 - 0.65 * a)),), int(round(6 - 3 * a)))
            if j == 2:
                for mx, my, st_ in row.get("m", []):
                    px, py = P(mx, my)
                    if st_ == 2:
                        d.ellipse([px - 9, py - 9, px + 9, py + 9], fill=RED)
                    elif st_ == 1:
                        d.ellipse([px - 11, py - 11, px + 11, py + 11], outline=ORANGE, width=4)
        bx, by, bw2, bh2 = 24, H - bottom + 30, W - 48, 60
        d.text((bx, by - 26), f"시간 줄 — 빨강 = 2대 {pair}가 놓친 관절 수 · ▲ = 지금", font=f_small, fill=DIM)
        d.rectangle([bx, by, bx + bw2, by + bh2], fill=PANEL)
        cols = min(len(lost), bw2)
        for q in range(cols):
            s0, s1 = int(q * len(lost) / cols), int((q + 1) * len(lost) / cols)
            v = lost[s0:max(s1, s0 + 1)].max()
            if v > 0:
                d.line([(bx + q, by + bh2), (bx + q, by + bh2 - min(bh2, 6 + v * 8))], fill=RED)
        px = bx + bw2 * min(1, t / dur)
        d.polygon([(px - 8, by + bh2 + 14), (px + 8, by + bh2 + 14), (px, by + bh2 + 2)], fill=WHITE)
        d.text((W - 24, H - 22), "라임 = 결과 · 회색 = 3대(기준) · 주황 = 한 대만 본 관절을 채운 것 · 빨강 = 못 잡아 멈춘 관절", font=f_small, fill=DIM, anchor="rs")
        wr.write(cv2.cvtColor(np.asarray(img), cv2.COLOR_RGB2BGR))
    wr.release()
    print(f"→ {out}  ({len(rows)}장 · {len(rows) / FPS:.1f}초)")


def main():
    if len(sys.argv) >= 3 and sys.argv[1] == "--frames":
        frames_to_mp4(sys.argv[2])
        return
    if len(sys.argv) >= 3 and sys.argv[1] == "--unity":
        compose_unity(sys.argv[2])
        return
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("round"); ap.add_argument("motion")
    ap.add_argument("--recordings", default="data/recordings")
    ap.add_argument("--video3d", default="data/video3d")
    ap.add_argument("--pair", help="2대 칸 조합, 예: 2,3")
    ap.add_argument("--start", type=float, default=0.0, help="시작 (초)")
    ap.add_argument("--seconds", type=float, default=0.0, help="길이 (초, 0 = 끝까지)")
    ap.add_argument("--yaw", type=float, default=35.0, help="보는 각도 (정면에서 돌린 도)")
    ap.add_argument("--out", default="data/results")
    ap.add_argument("--export", action="store_true", help="Unity 비교 재생용 CSV · meta.json만 내보낸다")
    ap.add_argument("--one", choices=["rtmw", "mediapipe"], default="rtmw",
                    help="1대 칸: rtmw = 폰 RTMW 2D + MotionBERT (tools/lift_1cam.py, 카메라 수만 다른 공정한 비교) · mediapipe = 정면 영상 + MediaPipe (참고)")
    a = ap.parse_args()
    r, m = a.round, a.motion

    rec = cc.find_file(a.recordings, rf"_{r}[_-]{m}\.tmr$")
    cal = cc.find_file(a.recordings, rf"_{r}[_-]보정.*\.cameras\.json$")
    if rec is None or cal is None:
        sys.exit(f"오류: 녹화 {rec} · 보정 {cal}")
    vid = rec[:-4] + ".front.vid"
    if a.one == "rtmw":
        csv = cc.find_file(a.video3d, rf"^{r}[_-]{m}_rtmw1cam\.csv$")
    else:
        csv = cc.find_file(a.video3d, rf"^{r}[_-]{m}(?!_rtmw1cam).*\.csv$")
    if csv is None and a.one == "mediapipe" and os.path.exists(vid):
        subprocess.run([sys.executable, os.path.join(os.path.dirname(__file__), "front_video.py"), vid, "--to3d", "--out3d", a.video3d])
        csv = cc.find_file(a.video3d, rf"^{r}[_-]{m}(?!_rtmw1cam).*\.csv$")
    print("녹화", os.path.basename(rec), "· 보정", os.path.basename(cal), "· 정면 영상", "있음" if os.path.exists(vid) else "없음", "· 1대 CSV", csv or "없음")

    J, P = cc.read_cameras(cal)
    f = {c["cam"]: c["fx"] for c in J["cameras"]}
    raw = load(rec, 0.0)
    ids = sorted(c for c in P if c in raw)
    Tabs, al = align(raw, min(ids), 0.12)
    T = Tabs - Tabs[0]
    xy = {c: al[c][0][:, :17] for c in ids}
    sc = {c: al[c][1][:, :17] for c in ids}
    X3 = cc.fill(cc.solve(xy, sc, P, f, ids), xy, sc, P, ids)
    pairs = [[int(x) for x in a.pair.split(",")]] if a.pair else [list(p) for p in __import__("itertools").combinations(ids, 2)]
    best = None
    for pr in pairs:
        raw2 = cc.solve(xy, sc, P, f, pr)
        X2 = cc.fill(raw2, xy, sc, P, pr)
        rate = np.mean(np.isfinite(X2[..., 0]))
        if best is None or rate > best[0]:
            best = (rate, pr, raw2, X2)
    _, pair, R2, X2 = best
    X1, note1 = None, ""
    if csv:
        # RTMW 1대는 lift_1cam.py가 녹화와 같은 시간축으로 만든다 → 시간을 다시 맞추지 않는다 (무릎 상관으로 찾으면 반복 동작에서 엉뚱한 곳에 붙는다)
        X1, note1 = cc.webcam_on(T, cc.angles(X3), csv, 0.0 if a.one == "rtmw" else None)
    frames = read_vid(vid) if os.path.exists(vid) else []
    vtimes = np.array([t for t, _ in frames]) if frames else None

    # 통계 (클립 전체)
    rate3, rate2 = 100 * np.mean(np.isfinite(X3[..., 0])), 100 * np.mean(np.isfinite(X2[..., 0]))
    e2 = np.linalg.norm(X2 - X3, axis=2); e2 = np.nanmedian(e2) * 100
    ang1 = cc.angle_diff(X1, cc.angles(X3)) if X1 is not None else float("nan")
    ang2 = cc.angle_diff(X2, cc.angles(X3))
    lost2 = np.sum(~np.isfinite(X2[..., 0]) & np.isfinite(X3[..., 0]), axis=1)

    if a.export:
        export(a, r, m, T, Tabs, X3, X2, R2, X1, pair, vid, rec, cal, rate3, rate2, e2, ang1, ang2, lost2, note1)
        return

    t0 = a.start
    t1 = T[-1] if a.seconds <= 0 else min(T[-1], a.start + a.seconds)
    os.makedirs(a.out, exist_ok=True)
    out = os.path.join(a.out, f"compare_{r}_{m}.mp4")
    wr = cv2.VideoWriter(out, cv2.VideoWriter_fourcc(*"mp4v"), FPS, (W, H))
    f_title, f_head, f_small, f_big = font(34, True), font(26, True), font(21), font(40, True)
    yaw = np.radians(a.yaw)
    top, bottom = 90, 150
    pw = (W - 50) // 4
    panels = [(10 + i * (pw + 10), top, pw, H - top - bottom) for i in range(4)]
    names = ["사람 (정면 폰 영상)", "1대 · 폰 RTMW + MotionBERT" if a.one == "rtmw" else "1대 · 정면 영상 + MediaPipe", f"2대 {pair} · 삼각측량 + 채우기", "3대 · 삼각측량 + 채우기"]
    stats = ["", (f"3대와 각도 {ang1:.0f}°" + ("" if a.one == "rtmw" else " · 15fps 영상")) if X1 is not None else "1대 결과 없음",
             f"3대와 {e2:.0f}cm · {ang2:.0f}° · 풀린 관절 {rate2:.0f}%", f"기준 · 풀린 관절 {rate3:.0f}%"]
    scale = (H - top - bottom - 120) / 2.0           # 2m 높이가 칸에 들어가게

    def proj(X, cx, cz, x0, y0):
        x = (X[:, 0] - cx) * np.cos(yaw) + (X[:, 2] - cz) * np.sin(yaw)
        return np.stack([x0 + x * scale, y0 - X[:, 1] * scale], 1)

    def stick(d, p, col, width=6, dots=True):
        for i in range(0, len(BONES), 2):
            a_, b_ = p[BONES[i]], p[BONES[i + 1]]
            if np.all(np.isfinite(a_)) and np.all(np.isfinite(b_)):
                d.line([tuple(a_), tuple(b_)], fill=col, width=width)
        if dots:
            for k in range(17):
                if np.all(np.isfinite(p[k])):
                    d.ellipse([p[k][0] - 5, p[k][1] - 5, p[k][0] + 5, p[k][1] + 5], fill=col)

    n_out = int((t1 - t0) * FPS)
    for k in range(n_out):
        t = t0 + k / FPS
        i = int(np.clip(np.searchsorted(T, t), 0, len(T) - 1))
        img = Image.new("RGB", (W, H), BG)
        d = ImageDraw.Draw(img, "RGBA")
        d.text((24, 22), "같은 춤, 카메라 수만 다르게", font=f_title, fill=WHITE)
        d.text((W - 24, 28), f"{r}회차 · {m} · {t:5.1f}초", font=f_head, fill=DIM, anchor="ra")
        c3 = X3[i, [11, 12]]
        cx, cz = (np.nanmean(c3[:, 0]), np.nanmean(c3[:, 2])) if np.isfinite(c3).any() else (0.0, 0.0)
        for j, (x0, y0, w0, h0) in enumerate(panels):
            d.rectangle([x0, y0, x0 + w0, y0 + h0], fill=PANEL)
            d.text((x0 + 16, y0 + 14), names[j], font=f_head, fill=WHITE)
            d.text((x0 + 16, y0 + h0 - 40), stats[j], font=f_small, fill=DIM)
            foot = (x0 + w0 / 2, y0 + h0 - 70)
            if j == 0:
                if frames:
                    vi = int(np.clip(np.searchsorted(vtimes, Tabs[0] + t) - 1, 0, len(frames) - 1))
                    fr = cv2.imdecode(np.frombuffer(frames[vi][1], np.uint8), cv2.IMREAD_COLOR)
                    if fr is not None:
                        fr = cv2.cvtColor(fr, cv2.COLOR_BGR2RGB)
                        fh, fw = fr.shape[:2]
                        s = min((w0 - 20) / fw, (h0 - 120) / fh)
                        im = Image.fromarray(fr).resize((int(fw * s), int(fh * s)))
                        img.paste(im, (int(x0 + (w0 - im.width) / 2), int(y0 + 60)))
                else:
                    d.text((x0 + w0 / 2, y0 + h0 / 2), "정면 영상 없음\n(다시 찍는 A부터 저장)", font=f_small, fill=DIM, anchor="mm", align="center")
                continue
            if j == 1 and X1 is None:
                d.text((x0 + w0 / 2, y0 + h0 / 2), "1대 결과 없음", font=f_small, fill=DIM, anchor="mm")
                continue
            if j in (1, 2):
                stick(d, proj(X3[i], cx, cz, *foot), GHOST + (110,), width=14, dots=False)   # 3대 고스트
            if j == 1:
                X = X1[i].copy()
                if np.isfinite(X[[11, 12], 0]).all():                                         # 1대는 좌표계가 달라 골반을 3대 골반에 맞춘다
                    off = np.nanmean(X3[i, [11, 12]], 0) - np.nanmean(X[[11, 12]], 0)
                    X = X + np.where(np.isfinite(off), off, 0)
                stick(d, proj(X, cx, cz, *foot), LIME)
            elif j == 2:
                p = proj(X2[i], cx, cz, *foot)
                stick(d, p, LIME)
                filled = ~np.isfinite(R2[i, :, 0]) & np.isfinite(X2[i, :, 0])
                missing = ~np.isfinite(X2[i, :, 0]) & np.isfinite(X3[i, :, 0])
                for kk in range(17):
                    if filled[kk]:
                        d.ellipse([p[kk][0] - 11, p[kk][1] - 11, p[kk][0] + 11, p[kk][1] + 11], outline=ORANGE, width=4)
                pg = proj(X3[i], cx, cz, *foot)
                for kk in range(17):
                    if missing[kk]:
                        d.ellipse([pg[kk][0] - 9, pg[kk][1] - 9, pg[kk][0] + 9, pg[kk][1] + 9], fill=RED)
            else:
                stick(d, proj(X3[i], cx, cz, *foot), LIME)
        # 시간 줄: 2대가 3대보다 못 잡은 관절 수
        bx, by, bw, bh = 24, H - bottom + 30, W - 48, 60
        d.text((bx, by - 26), f"시간 줄 — 빨강 = 2대 {pair}가 놓친 관절 수 · ▲ = 지금", font=f_small, fill=DIM)
        d.rectangle([bx, by, bx + bw, by + bh], fill=PANEL)
        cols = min(len(T), bw)
        for q in range(cols):
            s0, s1 = int(q * len(T) / cols), int((q + 1) * len(T) / cols)
            v = lost2[s0:max(s1, s0 + 1)].max()
            if v > 0:
                hh = min(bh, 6 + v * 8)
                d.line([(bx + q, by + bh), (bx + q, by + bh - hh)], fill=RED)
        px = bx + bw * (T[i] / max(T[-1], 1e-6))
        d.polygon([(px - 8, by + bh + 14), (px + 8, by + bh + 14), (px, by + bh + 2)], fill=WHITE)
        d.text((W - 24, H - 22), "막대 인형 시험판 · 라임 = 결과 · 회색 = 3대 · 주황 = 채운 관절 · 빨강 = 못 잡은 관절", font=f_small, fill=DIM, anchor="rs")
        wr.write(cv2.cvtColor(np.asarray(img), cv2.COLOR_RGB2BGR))
    wr.release()
    print(f"→ {out}  ({n_out / FPS:.1f}초 · 2대 칸 = {pair}" + (f" · 1대 시간 맞춤 {note1}" if note1 else "") + ")")


COCO = ["nose", "left_eye", "right_eye", "left_ear", "right_ear", "left_shoulder", "right_shoulder", "left_elbow", "right_elbow",
        "left_wrist", "right_wrist", "left_hip", "right_hip", "left_knee", "right_knee", "left_ankle", "right_ankle"]


def write_csv(path, T, X):
    """t(녹화 시작 0초) + COCO 17점 x,y,z (미터, 녹화 세계 좌표). 못 잡은 점은 빈칸 — 세 파일이 같은 시간축"""
    with open(path, "w", encoding="utf-8") as fp:
        fp.write("t," + ",".join(f"{n}_{ax}" for n in COCO for ax in "xyz") + "\n")
        for i in range(len(T)):
            fp.write(f"{T[i]:.4f}," + ",".join("" if not np.isfinite(v) else f"{v:.4f}" for v in X[i, :17].reshape(-1)) + "\n")


def export(a, r, m, T, Tabs, X3, X2, R2, X1, pair, vid, rec, cal, rate3, rate2, e2, ang1, ang2, lost2, note1):
    import json
    folder = os.path.join(a.out, "compare", f"{r}_{m}")
    os.makedirs(folder, exist_ok=True)
    write_csv(os.path.join(folder, "cam3.csv"), T, X3)
    write_csv(os.path.join(folder, "cam2.csv"), T, X2)
    filled = (~np.isfinite(R2[..., 0]) & np.isfinite(X2[..., 0]))
    if X1 is not None:
        write_csv(os.path.join(folder, "cam1.csv"), T, X1)
    meta = {
        "round": r, "motion": m, "recording": os.path.basename(rec), "calibration": os.path.basename(cal),
        "pair": pair, "duration": float(T[-1]),
        "front_video": os.path.abspath(vid) if os.path.exists(vid) else "", "video_t0": float(Tabs[0]),
        "rate3": rate3, "rate2": rate2, "diff2_cm": float(e2), "angle2": float(ang2),
        "angle1": None if not np.isfinite(ang1) else float(ang1), "has1": X1 is not None, "note1": note1, "one": a.one,
        # 시간 줄: 30fps로 줄인 "2대가 놓친 관절 수"와 "채운 관절 표시(비트)"
        "lost2": [int(lost2[int(i)]) for i in np.linspace(0, len(T) - 1, max(2, int(T[-1] * 30)))],
        "filled2_t": [float(T[i]) for i in range(0, len(T), 2)],
        "filled2_mask": [int(sum(1 << k for k in range(17) if filled[i, k])) for i in range(0, len(T), 2)],
    }
    json.dump(meta, open(os.path.join(folder, "meta.json"), "w", encoding="utf-8"), ensure_ascii=False)
    print(f"→ {folder}  (cam3 · cam2 {pair} · {'cam1' if X1 is not None else '1대 없음'} · {T[-1]:.1f}초)")


if __name__ == "__main__":
    main()
