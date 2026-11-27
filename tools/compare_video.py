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


MOTION_TITLE = {
    "squat": ("스쿼트", "몸이 앞뒤 · 위아래로 움직이는 동작"),
    "reach": ("팔 뻗기", "팔이 카메라 쪽으로 오갈 때"),
    "turn": ("돌기", "몸이 카메라를 번갈아 가릴 때"),
    "sit": ("앉기", "몸이 접힐 때"),
    "dance": ("춤", "전체 동작"),
    "T": ("T자세", "기본 자세"),
    "fast": ("빠른 춤", "빠른 동작"),
}


def load_unity(folder):
    import json
    folder = folder.rstrip("/")
    m = re.match(r"unity_([A-Za-z])_(\w+)$", os.path.basename(folder))
    if not m:
        sys.exit(f"폴더 이름이 unity_<회차>_<동작> 이 아니다: {folder}")
    r, mo = m.group(1), m.group(2)
    meta = json.load(open(os.path.join(os.path.dirname(folder), "compare", f"{r}_{mo}", "meta.json"), encoding="utf-8"))
    rows = [json.loads(l) for l in open(os.path.join(folder, "bones.jsonl"), encoding="utf-8") if l.strip()]
    frames = read_vid(meta["front_video"]) if meta.get("front_video") and os.path.exists(meta["front_video"]) else []
    return folder, r, mo, meta, rows, frames


def draw_unity(wr, folder, r, mo, meta, rows, frames, t_from=0.0, t_to=None, effect_at=0.0, skel_only=2.0, fade=1.5):
    """Unity가 뽑은 캐릭터 PNG + 뼈 위치 → 화면. 칸 = 사람 · 1대 · 2대 · (3대) · 기준(N대).
    effect_at부터 skel_only초는 스켈레톤만 → fade초 동안 캐릭터가 입혀진다 (None이면 처음부터 캐릭터)"""
    N = int(meta.get("n", 3))
    vtimes = np.array([t for t, _ in frames]) if frames else None
    f_title, f_head, f_small = font(34, True), font(24 if N == 4 else 26, True), font(19 if N == 4 else 21)
    top, bottom = 90, 150 if N == 3 else 176
    cols = N + 1
    pw = (W - 10 * (cols + 1)) // cols
    panels = [(10 + i * (pw + 10), top, pw, H - top - bottom) for i in range(cols)]
    one = "1대 · 폰 RTMW + MotionBERT" if meta.get("one", "rtmw") == "rtmw" else "1대 · 정면 영상 + MediaPipe"
    if N == 4:
        one = "1대 · 폰 2D + 공개 모델"
    pair, triple = meta.get("pair", []), meta.get("triple", [])
    a1 = meta.get("angle1")
    names = ["사람 (정면 폰 영상)", one, f"2대 {pair}"] + ([f"3대 {triple}"] if N == 4 else []) + [f"{N}대 (기준)"]
    if N == 3:
        names[2] += " · 삼각측량 + 채우기"; names[3] = "3대 · 삼각측량 + 채우기"
    if meta.get("labels"):
        names = ["사람 (정면 폰 영상)"] + list(meta["labels"])
    stats = ["", f"{N}대와 각도 {a1:.0f}°" if a1 is not None else "1대 결과 없음",
             f"{N}대와 {meta['angle2']:.0f}° · 잡은 관절 {meta['rate2']:.0f}%"]
    if N == 4:
        stats += [f"4대와 {meta['angle3']:.0f}° · 잡은 관절 {meta['rate3']:.0f}%", f"잡은 관절 {meta['rate4']:.0f}%"]
    else:
        stats += [f"기준 · 풀린 관절 {meta['rate3']:.0f}%"]
    lost = {2: np.array(meta.get("lost2", [0]))}
    if N == 4:
        lost[3] = np.array(meta.get("lost3", [0]))
    dur = max(meta["duration"], 1e-6)
    n = 0
    for row in rows:
        i, t = row["i"], row["t"]
        if t < t_from or (t_to is not None and t >= t_to):
            continue
        a = 1.0 if effect_at is None else float(np.clip((t - effect_at - skel_only) / fade, 0, 1))
        img = Image.new("RGB", (W, H), BG)
        d = ImageDraw.Draw(img, "RGBA")
        d.text((24, 22), "같은 동작, 카메라 수만 다르게", font=f_title, fill=WHITE)
        d.text((W - 24, 28), f"{MOTION_TITLE.get(mo, (mo,))[0]} · {t:5.1f}초", font=font(26, True), fill=DIM, anchor="ra")
        for j, (x0, y0, w0, h0) in enumerate(panels):
            d.rectangle([x0, y0, x0 + w0, y0 + h0], fill=PANEL)
            d.text((x0 + 14, y0 + 14), names[j], font=f_head, fill=WHITE)
            d.text((x0 + 14, y0 + h0 - 38), stats[j], font=f_small, fill=DIM)
            bx0, by0, bw, bh = x0 + 4, y0 + 56, w0 - 8, h0 - 56 - 50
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
                img.paste(Image.blend(Image.new("RGB", (cw, chh), PANEL), ch, a), (cx0, cy0))
            P = lambda u, v: (cx0 + u * cw, cy0 + v * chh)

            def sticks(key, col, width):
                for s_ in row.get(key, []):
                    d.line([P(s_[0], s_[1]), P(s_[2], s_[3])], fill=col, width=width)
            if j < N:
                sticks("g" + str(j), GHOST + (110 if a < 1 else 80,), 12)       # 기준 고스트
            sticks("s" + str(j), LIME + (int(255 * (1 - 0.65 * a)),), int(round(6 - 3 * a)))
            for mx, my, st_ in row.get("m" + str(j), row.get("m", []) if j == 2 else []):
                px, py = P(mx, my)
                if st_ == 2:
                    d.ellipse([px - 9, py - 9, px + 9, py + 9], fill=RED)
                elif st_ == 1:
                    d.ellipse([px - 11, py - 11, px + 11, py + 11], outline=ORANGE, width=4)
        # 시간 줄: 대수별로 기준보다 못 잡은 관절 수
        bx, bw2 = 150, W - 174
        rows_t = sorted(lost)
        rh = 60 if len(rows_t) == 1 else 34
        by = H - bottom + (30 if len(rows_t) == 1 else 34)
        d.text((24, by - 28), "시간 줄 — 빨강 = 기준보다 못 잡은 관절 수 · ▲ = 지금", font=f_small, fill=DIM)
        for q_, k in enumerate(rows_t):
            y0 = by + q_ * (rh + 6)
            d.text((24, y0 + rh / 2), f"{k}대", font=font(21, True), fill=WHITE, anchor="lm")
            d.rectangle([bx, y0, bx + bw2, y0 + rh], fill=PANEL)
            L = lost[k]
            cols_ = min(len(L), bw2)                       # 막대 수. 화면 폭 전체에 고르게 편다
            for q in range(cols_):
                s0, s1 = int(q * len(L) / cols_), int((q + 1) * len(L) / cols_)
                v = L[s0:max(s1, s0 + 1)].max()
                if v > 0:
                    xa, xb = bx + q * bw2 / cols_, bx + (q + 1) * bw2 / cols_
                    d.rectangle([xa, y0 + rh - min(rh, 5 + v * (rh / 8)), max(xb - 1, xa), y0 + rh], fill=RED)
        px = bx + bw2 * min(1, t / dur)
        yb = by + len(rows_t) * (rh + 6)
        d.polygon([(px - 8, yb + 10), (px + 8, yb + 10), (px, yb - 2)], fill=WHITE)
        d.text((W - 24, H - 14), "라임 = 결과 · 회색 = 기준 · 주황 = 한 대만 본 관절을 채운 것 · 빨강 = 못 잡아 멈춘 관절", font=font(19), fill=DIM, anchor="rs")
        wr.write(cv2.cvtColor(np.asarray(img), cv2.COLOR_RGB2BGR))
        n += 1
    return n


def compose_unity(folder):
    folder, r, mo, meta, rows, frames = load_unity(folder)
    out = folder + ".mp4"
    wr = cv2.VideoWriter(out, cv2.VideoWriter_fourcc(*"mp4v"), FPS, (W, H))
    n = draw_unity(wr, folder, r, mo, meta, rows, frames)
    wr.release()
    print(f"→ {out}  ({n}장 · {n / FPS:.1f}초)")


def card(wr, lines, seconds=2.0):
    """제목 화면. lines = [(글, 크기, 색, 굵게)]"""
    img = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(img)
    total = sum(sz * 1.6 for _, sz, _, _ in lines)
    y = (H - total) / 2
    for text, sz, col, bold in lines:
        d.text((W / 2, y + sz * 0.8), text, font=font(sz, bold), fill=col, anchor="mm")
        y += sz * 1.6
    fr = cv2.cvtColor(np.asarray(img), cv2.COLOR_RGB2BGR)
    for _ in range(int(seconds * FPS)):
        wr.write(fr)


def image_card(wr, path, seconds=6.0):
    """그림 한 장을 화면에 맞춰 넣는다 (흰 바탕)"""
    im = Image.open(path).convert("RGB")
    sc_ = min(W / im.width, H / im.height)
    im = im.resize((int(im.width * sc_), int(im.height * sc_)))
    img = Image.new("RGB", (W, H), (255, 255, 255))
    img.paste(im, ((W - im.width) // 2, (H - im.height) // 2))
    fr = cv2.cvtColor(np.asarray(img), cv2.COLOR_RGB2BGR)
    for _ in range(int(seconds * FPS)):
        wr.write(fr)


def reel(round_, motions, out, base="data/results", seconds=12.0, start=3.0, chart=True, codec="avc1"):
    """동작별 Unity 그림을 하나의 영상으로: 제목 → (동작 제목 → 구간) × n → 정리. 스켈레톤 → 캐릭터 효과는 첫 동작에만"""
    wr = cv2.VideoWriter(out, cv2.VideoWriter_fourcc(*codec), FPS, (W, H))      # avc1 = H.264 (PowerPoint · 브라우저에서 재생됨)
    loaded = [load_unity(os.path.join(base, f"unity_{round_}_{m}")) for m in motions]
    N = int(loaded[0][3].get("n", 3))
    card(wr, [("카메라 몇 대가 필요한가", 64, WHITE, True), ("", 20, DIM, False),
              (f"같은 동작을 폰 {N}대로 한 번 찍고, 1대 · 2대 · 3대만 써서 다시 계산", 32, DIM, False),
              (f"기준 = 폰 {N}대 전부 (정답 아님) · 회색 선 = 기준", 28, DIM, False)], 3.0)
    chart_png = os.path.join(base, f"combos_{round_}.png")
    if chart and os.path.exists(chart_png):
        card(wr, [("모든 조합을 재서 대수별 가장 좋은 조합을 골랐다", 46, WHITE, True),
                  (" · ".join(loaded[0][3].get("labels", [])[:-1]), 32, LIME, True)], 2.5)
        image_card(wr, chart_png, 7.0)
    total = 0
    for idx, (folder, r, mo, meta, rows, frames) in enumerate(loaded):
        name, sub = MOTION_TITLE.get(mo, (mo, ""))
        a1 = meta.get("angle1")
        nums = f"{N}대와 관절 각도 차이:  " + (f"1대 {a1:.0f}°  ·  " if a1 is not None else "") + f"2대 {meta['angle2']:.0f}°" + (f"  ·  3대 {meta['angle3']:.0f}°" if N == 4 else "")
        rates = "잡은 관절:  " + f"2대 {meta['rate2']:.0f}%" + (f"  ·  3대 {meta['rate3']:.0f}%  ·  4대 {meta['rate4']:.0f}%" if N == 4 else f"  ·  3대 {meta['rate3']:.0f}%")
        card(wr, [(name, 72, WHITE, True), (sub, 34, DIM, False), ("", 18, DIM, False), (nums, 34, LIME, True), (rates, 30, DIM, False)], 2.2)
        dur = meta["duration"]
        t0 = min(start, max(0.0, dur - seconds))
        sec = seconds * (1.6 if mo == "dance" else 1.0)
        total += draw_unity(wr, folder, r, mo, meta, rows, frames, t_from=t0, t_to=t0 + sec, effect_at=t0 if idx == 0 else None)
    metas = [l[3] for l in loaded]
    mean = lambda k: float(np.mean([m[k] for m in metas if m.get(k) is not None]))
    lines = [("정리", 56, WHITE, True), ("", 16, DIM, False),
             (f"{N}대와 관절 각도 차이 (동작 {len(metas)}개 평균)", 30, DIM, False),
             ("1대 %.0f°   ·   2대 %.0f°" % (mean("angle1"), mean("angle2")) + ("   ·   3대 %.0f°" % mean("angle3") if N == 4 else ""), 60, LIME, True),
             ("", 16, DIM, False),
             ("1대는 짐작이라 가장 많이 다르고 · 2대는 가려지면 관절을 잃고 · 3대면 4대와 거의 같다" if N == 4 else "1대는 짐작이라 가장 많이 다르고 · 2대는 가려지면 관절을 잃는다", 34, WHITE, False),
             ("", 16, DIM, False),
             ("각도 차이 = 화면에 보이는 자세 기준 (못 잡은 관절은 멈춘 것으로 계산)", 24, DIM, False),
             (f"기준 = 폰 {N}대 전부 (정답 아님) · 한 사람이 동작마다 한 번 · 1대 = 공개 모델(MotionBERT) · 영상은 떨림 거르기 적용", 24, DIM, False)]
    card(wr, lines, 5.0)
    wr.release()
    print(f"→ {out}  (동작 {len(motions)}개 · 구간 {total / FPS:.0f}초 + 제목 화면)")


def main():
    if len(sys.argv) >= 3 and sys.argv[1] == "--frames":
        frames_to_mp4(sys.argv[2])
        return
    if len(sys.argv) >= 3 and sys.argv[1] == "--unity":
        compose_unity(sys.argv[2])
        return
    if len(sys.argv) >= 4 and sys.argv[1] == "--reel":       # --reel <회차> <동작,동작,…> [출력.mp4]
        r_, ms = sys.argv[2], sys.argv[3].split(",")
        rest = sys.argv[4:]
        out_ = next((x for x in rest if x.endswith(".mp4")), f"data/results/reel_{r_}.mp4")
        sec_ = next((float(x.split("=")[1]) for x in rest if x.startswith("--seconds=")), 12.0)
        reel(r_, ms, out_, seconds=sec_, chart="--no-chart" not in rest)
        return
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("round"); ap.add_argument("motion")
    ap.add_argument("--recordings", default="data/recordings")
    ap.add_argument("--video3d", default="data/video3d")
    ap.add_argument("--pair", help="2대 칸 조합, 예: 2,3")
    ap.add_argument("--triple", help="3대 칸 조합 (폰 4대로 찍은 회차), 예: 1,2,4")
    ap.add_argument("--onecam", type=int, default=1, help="1대 칸에 쓸 폰 (lift_1cam.py --cam N 결과). 기본 1 = 정면")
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
        csv = cc.find_file(a.video3d, rf"^{r}[_-]{m}_rtmw1cam{'' if a.onecam == 1 else a.onecam}\.csv$")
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
    if a.export and len(ids) >= 4:
        export4(a, r, m, T, Tabs, xy, sc, P, f, ids, csv, vid, rec, cal)
        return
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


def export4(a, r, m, T, Tabs, xy, sc, P, f, ids, csv, vid, rec, cal):
    """폰 4대로 찍은 회차: 기준 = 4대 전부. cam1(1대) · cam2(2대) · cam3(3대) · cam4(기준) + meta (n = 4)"""
    import itertools, json
    Xref = cc.fill(cc.solve(xy, sc, P, f, ids), xy, sc, P, ids)
    Aref = cc.angles(cc.hold(Xref))          # 화면에 보이는 자세 (못 잡은 관절은 직전 값으로 멈춤) 기준 — camera_count.py combos와 같은 점수
    pn = cc.PHONE_NAME.get(r, {})
    nm = lambda c: " + ".join(pn.get(k, f"폰{k}") for k in c)

    def best(k, given):
        cands = [[int(x) for x in given.split(",")]] if given else [list(c) for c in itertools.combinations(ids, k)]
        out = None
        for c in cands:
            raw_ = cc.solve(xy, sc, P, f, c)
            X_ = cc.fill(raw_, xy, sc, P, c)
            rate = np.mean(np.isfinite(X_[..., 0]))
            if out is None or rate > out[0]:
                out = (rate, c, raw_, X_)
        return out[1:]
    pair, R2, X2 = best(2, a.pair)
    triple, R3, X3t = best(3, a.triple)
    X1 = None
    if csv:
        X1, _ = cc.webcam_on(T, Aref, csv, 0.0 if a.one == "rtmw" else None)
    folder = os.path.join(a.out, "compare", f"{r}_{m}")
    os.makedirs(folder, exist_ok=True)
    for name, X in (("cam4", Xref), ("cam3", X3t), ("cam2", X2), ("cam1", X1)):
        if X is not None:
            write_csv(os.path.join(folder, name + ".csv"), T, X)
    rate = lambda X: 100 * float(np.mean(np.isfinite(X[..., 0])))
    lostv = lambda X: np.sum(~np.isfinite(X[..., 0]) & np.isfinite(Xref[..., 0]), axis=1)
    samp = np.linspace(0, len(T) - 1, max(2, int(T[-1] * 30))).astype(int)
    mask = lambda R_, X: [int(sum(1 << k for k in range(17) if (not np.isfinite(R_[i, k, 0])) and np.isfinite(X[i, k, 0]))) for i in range(0, len(T), 2)]
    ang1 = cc.angle_diff(cc.hold(X1), Aref) if X1 is not None else float("nan")
    meta = {
        "labels": [f"1대 {nm([a.onecam])}", f"2대 {nm(pair)}", f"3대 {nm(triple)}", "4대 (기준)"], "onecam": a.onecam,
        "n": 4, "round": r, "motion": m, "recording": os.path.basename(rec), "calibration": os.path.basename(cal),
        "pair": pair, "triple": triple, "duration": float(T[-1]),
        "front_video": os.path.abspath(vid) if os.path.exists(vid) else "", "video_t0": float(Tabs[0]),
        "rate2": rate(X2), "rate3": rate(X3t), "rate4": rate(Xref),
        "angle1": None if not np.isfinite(ang1) else float(ang1), "angle2": cc.angle_diff(cc.hold(X2), Aref), "angle3": cc.angle_diff(cc.hold(X3t), Aref),
        "diff2_cm": cc.rel_diff(X2, Xref), "diff3_cm": cc.rel_diff(X3t, Xref),
        "has1": X1 is not None, "one": a.one, "note1": "",
        "lost2": [int(v) for v in lostv(X2)[samp]], "lost3": [int(v) for v in lostv(X3t)[samp]],
        "filled2_t": [float(T[i]) for i in range(0, len(T), 2)], "filled2_mask": mask(R2, X2), "filled3_mask": mask(R3, X3t),
    }
    json.dump(meta, open(os.path.join(folder, "meta.json"), "w", encoding="utf-8"), ensure_ascii=False)
    print(f"→ {folder}  (4대 기준 · 3대 {triple} · 2대 {pair} · {'1대' if X1 is not None else '1대 없음'} · {T[-1]:.1f}초 · 각도 1대 {ang1:.0f}° 2대 {meta['angle2']:.0f}° 3대 {meta['angle3']:.0f}°)")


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
        "n": 3, "round": r, "motion": m, "recording": os.path.basename(rec), "calibration": os.path.basename(cal),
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
