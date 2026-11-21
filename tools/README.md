# tools — Python 도구

| 파일 | 하는 일 |
|---|---|
| `fake_mocap_server.py` | 가짜 mocap.py: 폰 없이 Unity 실시간 연결 시험 (`--drop 0.15`로 관절 빠짐 흉내) |
| `fake_phone.py` | 가짜 폰: 폰 없이 노트북 UDP 수신기 시험 (`--cams 1,2,3`, `--drop 0.1`, 인사부터 하려면 `--code 1234`). 설치할 것 없음 |
| `calibrate.py` | 카메라 위치 계산: 보정용 녹화(`.tmr`) → `.cameras.json`. 크기·위·원점은 `--rig 1.20 3.00`(줄자로 잰 배치: 렌즈 높이 · 가운데에서 거리, 가장 정확) / `--dist 1 2 거리` / `--height 키`. **numpy · opencv · scipy 필요** (`.venv/bin/python`으로 실행) |
| `fake_scene.py` | 정답을 아는 가짜 장면(3D 사람 + 카메라 3대). `fake_phone.py --scene`이 쓴다. `cameras <파일>`로 정답 카메라 파일을 쓴다 |
| `recording.py` | 폰 수신 녹화 파일(`.tmr`, #117) 읽기: `info`(요약) · `csv` · `npz`(numpy 필요) · `send`(UDP로 다시 보내기). 나머지는 설치할 것 없음 |
| `bodycheck_to_unity.py` | bodycheck 앱 JSON → Unity 클립 변환 |
| `video_to_3d.py` | 춤 영상 하나 → 3D 관절 CSV (기본 MediaPipe, `--model rtmw3d`도 됨, #162). `.venv/bin/python tools/video_to_3d.py <영상.mp4>` → `data/video3d/`. Unity 메뉴 `Touching > 엔진 > 영상 춤 틀기 (Play 시작)`으로 재생. 준비: `pip install mediapipe` |

필요: `pip install websockets numpy` (`fake_phone.py`·`fake_scene.py`·`recording.py`는 필요 없음). `calibrate.py`는 `pip install numpy opencv-python-headless scipy`
