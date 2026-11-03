"""bodycheck 앱 JSON → Unity BodycheckRetargeter용 클립 JSON 변환.

사용:  python3 bodycheck_to_unity.py <입력.json> [<입력2.json> ...] [-o 출력폴더]

- 관절 17개(Apple Vision 3D)를 고정 순서 배열로 펼친다: [x0,y0,z0, x1,y1,z1, ...]
- 좌표는 원본 그대로(미터, 카메라 기준: +x 오른쪽, +y 위, 카메라 앞쪽이 -z). Unity 변환은 C#에서 한다.
- LiDAR 값이 없는 관절은 같은 프레임의 Vision 값으로 채운다 (lidarFilled에 개수 기록).
- 손 포인트는 좌우 구분이 없어 넣지 않는다.
"""

from __future__ import annotations

import argparse
import json
import re
from pathlib import Path

JOINTS = [
    "root", "spine", "center_shoulder", "center_head", "top_head",
    "left_shoulder", "left_elbow", "left_wrist",
    "right_shoulder", "right_elbow", "right_wrist",
    "left_hip", "left_knee", "left_ankle",
    "right_hip", "right_knee", "right_ankle",
]


def key(name: str) -> str:
    return f"human_{name}_3D"


def flat(src: dict, fallback: dict | None = None) -> tuple[list[float], int]:
    out: list[float] = []
    filled = 0
    for j in JOINTS:
        v = src.get(key(j))
        if v is None and fallback is not None:
            v = fallback[key(j)]
            filled += 1
        if v is None:
            raise ValueError(f"관절 없음: {j}")
        out.extend(round(float(c), 5) for c in v)
    return out, filled


def convert(path: Path, out_dir: Path) -> Path:
    data = json.loads(path.read_text(encoding="utf-8"))
    frames = data["frames"]
    label = frames[0].get("label", path.stem)
    t0 = frames[0]["t"]
    out_frames = []
    filled_total = 0
    for f in frames:
        vision, _ = flat(f["vision"])
        lidar, filled = flat(f.get("lidar", {}), fallback=f["vision"])
        filled_total += filled
        out_frames.append({"t": round(f["t"] - t0, 5), "vision": vision, "lidar": lidar})
    clip = {
        "label": label,
        "joints": JOINTS,
        "lidarFilled": filled_total,
        "frames": out_frames,
    }
    stamp = re.findall(r"\d{9,}", path.stem)
    name = f"bodycheck_{label.replace(' ', '')}_{stamp[-1] if stamp else path.stem}.json"
    out = out_dir / name
    out.write_text(json.dumps(clip, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    dur = out_frames[-1]["t"]
    print(f"{path.name} → {out.name}  ({label}, {len(out_frames)}프레임, {dur:.1f}초, LiDAR 보충 {filled_total}개)")
    return out


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("inputs", nargs="+", type=Path)
    ap.add_argument("-o", "--out", type=Path, default=Path("."))
    args = ap.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    for p in args.inputs:
        convert(p, args.out)


if __name__ == "__main__":
    main()
