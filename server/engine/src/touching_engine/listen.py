"""hub에 뷰어로 접속해 포즈 프레임을 받는 최소 예제.

실행:  uv run --project server/engine touching-engine [ws://localhost:8080]

여기서 시작해 다음 단계를 붙인다.
  1) 같은 시각으로 보간된 여러 시점(src)의 2D 관절 모으기
  2) 캘리브레이션 + 삼각측량 → 3D
  3) 뼈 길이·관절 범위 제약 보정 → hub로 다시 전송
"""

from __future__ import annotations

import asyncio
import json
import sys
import time
from collections import defaultdict

import numpy as np
from websockets.asyncio.client import connect

N_JOINTS = 33  # 현재 프로토타입(MediaPipe) 기준. RTMW로 바꾸면 133


def to_array(flat: list[float]) -> np.ndarray:
    """[x, y, z, vis] × N 평탄 배열 → (N, 4) 배열."""
    arr = np.asarray(flat, dtype=np.float32).reshape(-1, 4)
    if arr.shape[0] != N_JOINTS:
        raise ValueError(f"관절 수가 {N_JOINTS}개가 아님: {arr.shape[0]}")
    return arr


async def listen(url: str) -> None:
    counts: dict[str, int] = defaultdict(int)
    forearm: dict[str, float] = {}
    last = time.monotonic()
    async with connect(f"{url}/ws?role=viewer") as ws:
        print(f"hub 연결됨: {url}  (Ctrl+C로 종료)", flush=True)
        async for raw in ws:
            msg = json.loads(raw)
            if msg.get("type") != "pose" or not msg.get("w"):
                continue
            src = msg["src"]
            counts[src] += 1
            w = to_array(msg["w"])
            # 예시 계산: 왼쪽 팔뚝(13 팔꿈치 → 15 손목) 길이(m)
            forearm[src] = float(np.linalg.norm(w[13, :3] - w[15, :3]))

            now = time.monotonic()
            if now - last >= 2.0:
                for s, n in counts.items():
                    print(f"  {s}: {n / (now - last):5.1f} fps   팔뚝 {forearm.get(s, 0) * 100:5.1f} cm", flush=True)
                counts.clear()
                last = now


def main() -> None:
    url = sys.argv[1] if len(sys.argv) > 1 else "ws://localhost:8080"
    try:
        asyncio.run(listen(url))
    except KeyboardInterrupt:
        pass
    except OSError as e:
        print(f"hub에 연결할 수 없음 ({e}). 먼저 `npm run dev`로 hub를 켜세요.")
        sys.exit(1)


if __name__ == "__main__":
    main()
