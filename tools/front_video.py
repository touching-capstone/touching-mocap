"""녹화 때 같이 저장한 정면 폰 영상(.front.vid) → mp4 → (선택) 1대 3D CSV (11/26 카메라 수 실험, 1대 = MediaPipe)

실험 녹화 화면(Engine/View/ExperimentScreen)이 녹화 중에 폰 1 영상을 <녹화>.front.vid로 저장한다.
형식: "TVID" + [길이 4][찍은 시각 8][JPEG] 반복, 리틀 엔디언. 시각 = 녹화(.tmr)와 같은 노트북 시계(초)
영상은 data/ 아래에만 두고 커밋하지 않는다 (참가자 영상, 결정 0009의 실험용 예외 — 팀 동의).

  .venv/bin/python tools/front_video.py data/recordings/rec_..._A_dance.front.vid            # → 같은 이름 .mp4
  .venv/bin/python tools/front_video.py data/recordings/*_A_*.front.vid --to3d               # → mp4 + data/video3d/A_dance.csv (MediaPipe)
→ camera_count.py table 이 data/video3d/<회차>_<동작>.csv 를 1대 줄로 쓴다 (spec의 webcam_round)

mp4는 고정 30fps로 만든다 (폰 영상은 약 15fps로 들쭉날쭉 → 찍은 시각에 맞춰 같은 장을 반복). 그래서 mp4의 시간 = 찍은 시각 - 첫 장 시각
"""
import argparse
import os
import re
import struct
import subprocess
import sys

import cv2
import numpy as np


def read_vid(path):
    with open(path, "rb") as fp:
        if fp.read(4) != b"TVID":
            raise ValueError(f"정면 영상 파일(.front.vid)이 아닙니다: {path}")
        while True:
            h = fp.read(12)
            if len(h) < 12:
                return
            n, t = struct.unpack("<Id", h)
            data = fp.read(n)
            if len(data) < n:
                return
            yield t, data


def to_mp4(path, fps=30.0):
    frames = list(read_vid(path))
    if not frames:
        print(f"  {os.path.basename(path)}: 영상 장이 없음 (폰 1에서 영상 보내기를 켰는지)")
        return None
    times = np.array([t for t, _ in frames])
    t0 = times[0]
    first = cv2.imdecode(np.frombuffer(frames[0][1], np.uint8), cv2.IMREAD_COLOR)
    h, w = first.shape[:2]
    out = path[: -len(".front.vid")] + ".front.mp4"
    wr = cv2.VideoWriter(out, cv2.VideoWriter_fourcc(*"mp4v"), fps, (w, h))
    dur = times[-1] - t0
    j, img = 0, first
    for k in range(int(dur * fps) + 1):
        tk = t0 + k / fps
        while j + 1 < len(frames) and times[j + 1] <= tk:
            j += 1
            dec = cv2.imdecode(np.frombuffer(frames[j][1], np.uint8), cv2.IMREAD_COLOR)
            if dec is not None:
                img = dec if dec.shape[:2] == (h, w) else cv2.resize(dec, (w, h))
        wr.write(img)
    wr.release()
    gaps = np.diff(times) * 1000
    print(f"  {os.path.basename(path)}: {len(frames)}장 · {dur:.1f}초 · 평균 {len(frames) / max(dur, 1e-6):.1f}fps · "
          f"가장 긴 빈틈 {gaps.max() if len(gaps) else 0:.0f}ms · {w}×{h} → {os.path.basename(out)}")
    return out


def label_of(path):
    """rec_..._NN_A_dance.front.vid → A_dance"""
    m = re.search(r"_([A-Za-z])[_-]([A-Za-z]+)\.front\.vid$", os.path.basename(path))
    return f"{m.group(1)}_{m.group(2)}" if m else os.path.basename(path)[: -len(".front.vid")]


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("files", nargs="+", help=".front.vid 파일들")
    ap.add_argument("--to3d", action="store_true", help="mp4를 tools/video_to_3d.py(MediaPipe)로 3D CSV까지")
    ap.add_argument("--out3d", default="data/video3d", help="3D CSV 폴더")
    a = ap.parse_args()
    here = os.path.dirname(os.path.abspath(__file__))
    for f in a.files:
        mp4 = to_mp4(f)
        if mp4 is None or not a.to3d:
            continue
        os.makedirs(a.out3d, exist_ok=True)
        csv = os.path.join(a.out3d, label_of(f) + ".csv")
        r = subprocess.run([sys.executable, os.path.join(here, "video_to_3d.py"), mp4, "-o", csv], capture_output=True, text=True)
        print(f"    1대 3D → {csv}" if r.returncode == 0 else f"    1대 3D 실패: {r.stderr[-400:]}")


if __name__ == "__main__":
    main()
