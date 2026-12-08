# tools — Python 도구

| 파일 | 하는 일 |
|---|---|
| `fake_mocap_server.py` | 가짜 mocap.py: 폰 없이 Unity 실시간 연결 시험 (`--drop 0.15`로 관절 빠짐 흉내) |
| `fake_phone.py` | 가짜 폰: 폰 없이 노트북 UDP 수신기 시험 (`--cams 1,2,3`, `--drop 0.1`, 인사부터 하려면 `--code 1234`). 설치할 것 없음 |
| `calibrate.py` | 카메라 위치 계산: 보정용 녹화(`.tmr`) → `.cameras.json`. 크기·위·원점은 `--rig 1.20 3.00`(줄자로 잰 배치: 렌즈 높이 · 가운데에서 거리, 가장 정확) / `--dist 1 2 거리` / `--height 키`. **numpy · opencv · scipy 필요** (`.venv/bin/python`으로 실행) |
| `fake_scene.py` | 정답을 아는 가짜 장면(3D 사람 + 카메라 3대). `fake_phone.py --scene`이 쓴다. `cameras <파일>`로 정답 카메라 파일을 쓴다 |
| `camera_count.py` | 카메라 수·배치 비교 (#141): 여러 대로 찍은 녹화 하나에서 조합마다 다시 계산 → 풀린 비율 · 위치 차이 · 각도 차이 표. `calib <회차> --height <키>`(현장: 보정 + 폰 자리 확인) / `table [--spec <json>]`(회차 녹화 이름 `_<회차>_<동작>`으로 표 · 그래프) / `summary <table의 .json>`(한눈에 보는 그림) / `combos <회차>`(폰 4대 회차에서 1~3대 조합 14가지를 모두 계산해 대수별 가장 좋은 조합 · 정면에서만 볼 때 점수, `--view <폰>`) / `compare <녹화> <보정> --sets 1,2,3 1,4` / `subset <보정> 1,4 -o <파일>`(그 카메라만으로 실시간 3D) / `fps <녹화> <보정> --slow 2,3`(옆 카메라가 30fps일 때 3D 차이, 결정 0025). **numpy · opencv · scipy 필요** |
| `lift_1cam.py` | **카메라 1대 3D** (#141): 녹화의 폰 한 대 RTMW 2D → MotionBERT(2D→3D, Apache-2.0) → `data/video3d/<회차>_<동작>_rtmw1cam.csv`. 3대와 입력이 같고 카메라 수만 다른 공정한 비교 = 캡스톤 2의 출발선. 준비: `pip install torch` + 모델 코드 · 가중치를 `data/models/motionbert/`에 (없으면 받는 명령을 알려 준다) |
| `front_video.py` | 실험 녹화 화면이 저장한 정면 폰 영상 `.front.vid` → mp4 (`--to3d`면 MediaPipe 3D CSV까지). 영상은 `data/`에만 (결정 0019) |
| `compare_video.py` | 카메라 수 비교 영상: `<회차> <동작>` = 막대 인형 4칸 mp4 · `--export` = Unity 비교 재생용 데이터 · `--unity <폴더>` = Unity가 뽑은 캐릭터 그림으로 최종 mp4 · `--frames <폴더>` = PNG → mp4 · 폰 4대 회차는 `--triple` · `--onecam`으로 3대 · 1대 조합을 골라 5칸(4대 기준) · `--reel <회차> <동작,…>` = 동작 여러 개를 한 영상으로. 결과는 `data/results/` |
| `recording.py` | 폰 수신 녹화 파일(`.tmr`, #117) 읽기: `info`(요약) · `csv` · `npz`(numpy 필요) · `send`(UDP로 다시 보내기). 나머지는 설치할 것 없음 |
| `replay_pack.py` | 비상용 녹화 묶음 (#54): `<녹화.tmr>` → `data/replay_pack/`에 녹화 + 그 녹화를 찍을 때의 보정(같은 이름 `.cameras.json`). 시연 PC의 녹화 폴더에 복사해 두면 폰이 죽었을 때 녹화 재생으로 넘어간다. git에 올리지 않는다 |
| `webcam_intrinsics.py` | **웹캠 렌즈 값** (결정 0025): `board`(체커보드 그림) → `capture --cam 0 --label kiyo1 --square <mm>`(보드를 보여 주면 저절로 25장 찍고 계산) → `check`(휘어짐 편 화면). 결과 `data/calibration/webcam_<label>.intrinsics.json` = fx · fy · cx · cy · 휘어짐 → 웹캠 보내기 프로그램(A)이 씀. **opencv 필요** |
| `webcam_latency.py` | **웹캠 늦음** (결정 0025): 화면을 깜빡이고 그 화면을 보는 웹캠에 도착하기까지 시간 → `webcam_<label>.latency.json`의 `latency_ms` (찍은 시각 = 도착 − 이 값). 혼자 잴 수 있음, 화면 바뀌는 시간이 포함된 위쪽 값 |
| `webcam_send.py` | **웹캠 → 엔진 (시험판, 맥 전용)**: 웹캠 → RTMW-l(Core ML, 폰과 같은 모델 · 같은 사람 칸 따라가기) → 렌즈 휨 펴기 → 찍은 시각 = 도착 − 늦음 → 폰과 같은 Frame2D UDP 9870. 엔진은 폰인지 모른다. `--webcam 1=kiyo1:1 --webcam 0=kiyo2:3` (OpenCV 번호=렌즈 값 이름:카메라 번호, 1번 = 정면), `--code` 확인 번호, `--show` 뼈대 화면, `--dry` 보내지 않기. M1 Max에서 2대 59fps · 모델 6~8ms (12/8). 진짜 프로그램(Windows)은 A의 `ml/webcam` |
| `clap_offset.py` | 녹화에서 카메라끼리 시각 어긋남 (박수): 머리 위 박수 5~10번 찍은 `.tmr` → 기준 폰에 비해 카메라마다 몇 ms. 웹캠 늦음 값을 다듬을 때. `--test-shift 2:40`으로 시험 |
| `bodycheck_to_unity.py` | bodycheck 앱 JSON → Unity 클립 변환 |
| `video_to_3d.py` | 춤 영상 하나 → 3D 관절 CSV (기본 MediaPipe, `--model rtmw3d`도 됨, #162). `.venv/bin/python tools/video_to_3d.py <영상.mp4>` → `data/video3d/`. Unity 메뉴 `Touching > 엔진 > 영상 춤 틀기 (Play 시작)`으로 재생. 준비: `pip install mediapipe` |

필요: `pip install websockets numpy` (`fake_phone.py`·`fake_scene.py`·`recording.py`는 필요 없음). `calibrate.py`는 `pip install numpy opencv-python-headless scipy`
