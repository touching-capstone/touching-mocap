# ml/webcam — 웹캠 보내기 (폰 1대 + 웹캠 2대, 결정 0025)

웹캠 화면 → RTMW-l 384×288 (폰과 같은 모델) → 관절 좌표를 폰처럼 노트북 앱으로 보내는 프로그램을 만들기 위한 폴더. 지금은 속도 측정만 있다.

> **12/8 정해짐 (결정 0025):** 학생 카메라 = 폰 1대(정면, 1번) + 웹캠 2대(2 왼쪽 뒤 · 3 오른쪽 뒤). 웹캠은 아래 비교표의 **② 따로 도는 Python 프로그램**으로 간다. 다음: 시연 PC에서 OpenCV 60fps · 노출 고정 확인 → `send_webcam.py` (B 시험판 `tools/webcam_send.py`를 Windows DirectML · 맥 Core ML로). 아래 "같이 정할 것"은 정하기 전 기록.

- 프로그램은 하나다. 계산기만 컴퓨터에 맞춰 고른다: 맥 = Core ML(Neural Engine, 폰과 같은 ANE용 모델) · Windows = ONNX Runtime + DirectML.
- 모델 파일은 git에 올리지 않는다. 받는 법은 [`ml/coreml/README.md`](../coreml/README.md) (RTMW-l 384×288).

## 보내기 (`send_webcam.py`, #224)
웹캠 2대 → RTMW-l 384×288 → 휨 편 관절 + 렌즈 값 → Frame2D(인사 · 시계 맞추기, UDP 9870)로 노트북 앱에 **카메라 2 · 3번**으로 보낸다. 엔진은 폰인지 웹캠인지 모른다.
- 계산: Windows = ONNX Runtime + DirectML (`data/models/rtmw-l-384/end2end.onnx`), 맥 = Core ML Neural Engine (`rtmw-l-384x288-img-ane.mlpackage`). 같은 사진에서 둘의 몸 관절 차이 평균 0.07px
- 새 장이 온 웹캠만 묶어 계산하고 다른 웹캠을 기다리지 않는다 (12/8 맥 시험: 한 대를 30fps로 떨어뜨려도 다른 한 대는 60fps로 보냄)
- 노출은 켤 때마다 고정 (Windows 기본 -6, `--exposure -7` · `auto`)
- 렌즈 값 · 늦음은 `data/calibration/webcam_<이름>.intrinsics.json` · `.latency.json` (B가 잰 파일, git 제외). 없으면 추정치(초점 845px, 늦음 50ms) + 경고
- 1초마다 웹캠별 실제 fps · 보낸 fps · 사람 보임 · 연결 상태 · 계산 시간을 찍고 `data/logs/webcam_*.csv`에 남긴다
```bash
# 노트북 앱(Desktop)을 먼저 켠다. 웹캠 번호는 cam_check.py --list로 확인
.venv/Scripts/python ml/webcam/send_webcam.py --webcam 0=kiyo1:2 --webcam 1=kiyo2:3            # Windows
.venv/Scripts/python ml/webcam/send_webcam.py --webcam 0=kiyo1:2 --webcam 1=kiyo2:3 --code 1234 # 확인 번호를 켰을 때
.venv/Scripts/python ml/webcam/send_webcam.py --webcam 0=kiyo1:2 --webcam 1=kiyo2:3 --dry --show # 보내지 않고 뼈대만 보기
```
Windows 준비: `.venv/Scripts/pip install onnxruntime-directml opencv-python numpy onnx onnxconverter-common` · 맥: `~/.venvs/touching-coreml`(opencv-python 추가)

**FP16 (12/8):** 노트북 앱을 같이 켜면 그래픽카드를 나눠 써서 2장 계산이 10 → 17ms, 보내는 fps 52~57 (시연 PC, 에디터). 그래서 ONNX Runtime은 기본으로 **FP16 모델**(처음 켤 때 `data/models/rtmw-l-384/<이름>-fp16.onnx`를 만듦)을 쓴다. 아이폰 Neural Engine도 FP16이라 정밀도가 폰과 같아진다. 32비트로 돌리려면 `--fp32`. FP32와 비교: `ml/webcam/check_fp16.py` (같은 사진으로 관절 차이 · 점수 · NaN · 속도, 기준 몸 평균 1px). 맥 시험(CoreML EP, 가짜 웹캠 40장): 몸 평균 0.38px · 95% 1.2px · NaN 0 · '사람 있음' 바뀐 사진 0

**시연 PC 결과 (12/8, RTX 5070 · DirectML · 노트북 앱 Play 중 · 노출 -6):**

| | FP32 | FP16 |
|---|---|---|
| 1장 계산 | 10.9ms | **5.3ms** |
| 2장 묶음 | 17.4ms | **8.3ms** |
| 보내는 fps (카메라 2·3) | 52~57 | **59~61** (30초) |

- 정확도 (같은 사진 80장, 사람 보인 31장): 몸 17점 평균 0.35px · 95% 2.2px · 최대 3.1px · NaN 0 · '믿는 관절' 판정 바뀐 점 4개 / 4123개 · '사람 있음' 바뀐 사진 0 → 기준(몸 평균 1px) 통과
- 계산이 짧아져 두 웹캠 사진이 따로 도착하면 기다리지 않고 1장씩 바로 계산한다(묶음 평균 1.0장) → 기다림이 없어 지연도 줄어든다
- 시계 ±0.1ms · 노트북 앱 승인 · 2 / 3 연결 확인

## 폰 + 웹캠 같이 붙이기 (12/8 시연 PC, 범관 집)
**결과:** 웹캠 2대 + 폰 1대 = **3 / 3 연결, 세 칸 모두 2D 관절 실시간**. 3D는 아직 확인 못 함 — 방이 좁아 위치 맞추기에서 "3대가 같이 본 시간" 3초 / 30초, 중간에 취소해 보정 파일이 없어 캐릭터가 T자 그대로. 같은 구성의 위치 맞추기 → 3D는 B가 맥에서 확인함(결정 0025)
- 시험 배치: 웹캠 kiyo1 = **1번(정면)** · kiyo2 = 2번 · 폰 = 3번. 위치 맞추기(`calibrate.py`)는 **1번을 기준**으로 하므로 1번이 없으면 "카메라가 부족합니다". 전시는 폰 = 1번, 웹캠 = 2 · 3번
  ```bash
  .venv/Scripts/python ml/webcam/send_webcam.py --webcam 0=kiyo1:1 --webcam 1=kiyo2:2 --code 1234   # 웹캠을 1 · 2번으로
  ```
- 위치 맞추기는 `scipy`가 필요: `.venv/Scripts/pip install scipy`

**폰이 연결 안 될 때 = Windows 방화벽 (12/8 원인).** 웹캠은 같은 컴퓨터(127.0.0.1)라 방화벽을 안 거쳐서 되고, 폰은 막힌다
- 원인: 이더넷이 **공용(Public)** + 방화벽에 `Unity 6000.3.27f2 Editor · Block · Public` 규칙 (Unity 첫 실행 때 방화벽 창에서 취소하면 생김). 차단 규칙이 허용보다 우선이라 공용인 채로는 허용을 더해도 안 됨
- 확인 (Git Bash):
  ```bash
  powershell -c "Get-NetConnectionProfile | Select Name,InterfaceAlias,NetworkCategory"
  powershell -c "Get-NetFirewallApplicationFilter | ? Program -like '*Unity*' | Get-NetFirewallRule | Select DisplayName,Enabled,Action,Direction,Profile | Format-Table -AutoSize"
  ```
- 고침 (PowerShell **관리자 권한**): 개인으로 바꾸고, 같은 공유기 기기에서 오는 우리 포트만 연다 (빌드한 앱도 같은 포트라 그대로 됨)
  ```powershell
  Set-NetConnectionProfile -InterfaceAlias "이더넷" -NetworkCategory Private
  New-NetFirewallRule -DisplayName "Touching 폰 관절 (UDP 9870)" -Direction Inbound -Protocol UDP -LocalPort 9870 -Action Allow -Profile Private -RemoteAddress LocalSubnet
  New-NetFirewallRule -DisplayName "Touching 폰 영상·음성 (TCP 9871-9872)" -Direction Inbound -Protocol TCP -LocalPort 9871-9872 -Action Allow -Profile Private -RemoteAddress LocalSubnet
  ```
- 그 밖에: 폰 Wi-Fi IP가 시연 PC와 같은 앞자리(`192.168.219.`)인지 · 손님용 Wi-Fi 아닌지 · 폰 앱의 노트북 주소 = 시연 PC IPv4(`ipconfig`). **전시장에서 공유기를 새로 연결하면 다시 공용으로 잡힐 수 있어 설치 날 한 번 더 확인**

**3D 확인에 필요한 것 (다음 시험)**
- 넓이: 웹캠 720p 세로 화각 약 46°(fx 845) → 키 179cm를 머리~발끝 담으려면 렌즈 높이 1.1m에서 **카메라마다 사람까지 약 2.6m 이상** → 세 대가 둘러싸면 대략 4×4m. 폰은 0.5×(광각)면 더 가까워도 됨. 부스 2.7×4m는 짧은 쪽이 빠듯 → 웹캠을 대각선 구석에 (#136, D)
- 위치 맞추기는 30초를 끝까지, 세 카메라가 모두 전신을 보는 자리 근처에서 팔을 크게. "3대가 같이 본 시간"을 길게 · 오차 10px 이하 목표
- 그 전에 **B의 렌즈 값 JSON**을 `data/calibration/`에 (추정치 845 vs 잰 값 924 · 868 = 8~9% 차이) · 시연 PC에서 웹캠 늦음 다시 재기(B, 지금은 맥 값 50ms)

## 웹캠이 60fps로 들어오는지 (`cam_check.py`, 모델 없이 카메라만)
OpenCV로 MJPG · 1280×720 · 60fps로 열고 1초마다 카메라별 실제 fps를 찍는다. 노출 고정(`--exposure -7`)과 자동 노출을 비교.
```bash
.venv/Scripts/pip install opencv-python numpy
.venv/Scripts/python ml/webcam/cam_check.py --list              # 웹캠 번호 찾기
.venv/Scripts/python ml/webcam/cam_check.py 0 1                 # 자동 노출
.venv/Scripts/python ml/webcam/cam_check.py 0 1 --exposure -7   # 노출 고정
```

**12/8 시연 PC 결과 (Kiyo X 2대, OpenCV 5.1 DirectShow, 범관):**
| 조건 | 0번 | 1번 | 화면 |
|---|---|---|---|
| 노출 -6 (15.6ms), 방 불 켬 | 60.0fps | 59.9fps | 사람 또렷함 |
| 노출 -7 (7.8ms), 방 불 켬 | 60.0fps | 60.0fps | 조금 어둡지만 보임 |
| 노출 -7, 방 살짝 어둡게 | 60.0fps | 60.0fps | 너무 어두움 (사람 윤곽만) |
- **2대 동시에 720p MJPG 60fps 들어옴.** 1초마다 가장 긴 간격 32~46ms (가끔 한 장 늦음, 평균에는 영향 없음)
- 노출 값은 OpenCV로 넣으면 먹는다. 프로그램을 꺼도 웹캠에 남는다 (USB를 뽑으면 풀릴 수 있어 보내기 프로그램은 켤 때마다 넣는다). `자동노출` 칸은 DirectShow가 늘 -1로만 알려 줌
- **60fps를 지키려면 노출 -6 이하 → 어두우면 화면이 어두워진다 → 조명이 밝아야 한다.** 기본은 -6, 조명이 밝으면 -7(춤 손 2m/s 기준 번짐 3cm → 1.6cm). 그래도 어두우면 드라이버 설정(`--settings`)에서 게인을 올린다 (fps 그대로, 화면이 거칠어짐)
- 자동 노출일 때 어두우면 30fps로 떨어지는지는 비교 못 함 (노출 고정으로 쓸 것이라 생략)

## 속도 재기 (`bench_rtmw.py`, 웹캠·Unity 없이 모델만)

**맥** (아이폰 모델 변환에 쓰던 환경 그대로):
```bash
~/.venvs/touching-coreml/bin/python ml/webcam/bench_rtmw.py
```

**Windows (시연 PC)**: Python 3.11(64비트)을 깔고, Git Bash에서
```bash
cd /d/touching-mocap
py -3.11 -m venv .venv
.venv/Scripts/pip install onnxruntime-directml numpy
.venv/Scripts/python ml/webcam/bench_rtmw.py
```
- onnx는 `unity/Assets/Touching/Phone/Models/rtmw-l-384x288.onnx` → `data/models/rtmw-l-384/end2end.onnx` 순서로 찾는다. 다른 곳이면 `--onnx <파일>`.
- 재는 동안 Unity Play는 멈춰 둔다 (그래픽카드를 같이 쓰면 숫자가 흔들림).

## 지금까지 숫자 (모델 계산만, 60fps = 16.7ms)
| 컴퓨터 · 방법 | 1장 | 2장 | 3장 |
|---|---|---|---|
| 맥북 M1 Max · Core ML Neural Engine (차례로) | 6.3ms | 12.4ms | 18.7ms |
| 맥북 M1 Max · ONNX Runtime + Core ML (묶어서) | 17.4ms | 26.6ms | 41.5ms |
| 시연 PC RTX 5070 · Unity Sentis (묶어서, 에디터) | 15.7ms | 18.9ms | 20.4ms |
| **시연 PC RTX 5070 · ONNX Runtime + DirectML (묶어서)** | **6.4ms** | **10.0ms** | **13.9ms** (p90 16.1) |

## 지금까지 알게 된 것 (12/6, 범관 — 현수와 같이 정하려고 정리)
배경: 폰이 다 안 될 때도 대비해 **폰 1대(정면) + Razer Kiyo X 웹캠 2대(왼쪽 뒤·오른쪽 뒤)**를 최소 구성으로 본다. 웹캠 3대(폰 0대)도 대비. Kiyo X 3대 구매 (노션 물품 목록).

### 시연 PC(RTX 5070)에서 잰 것 — Unity 측정 코드 `Phone/Benchmark/WebcamRtmwBenchmark.cs` (Sandbox_A의 WebcamBench)
| RTMW (에디터, Sentis GPUCompute) | 1대 | 2대 | 3대 |
|---|---|---|---|
| m 256×192, 하나씩 | 10.7ms | 20.2ms | 29.6ms |
| **l 384×288 (폰과 같은 모델)**, 하나씩 | 15.7ms | 30.1ms | 44.7ms |
| l 384×288, **묶어서(batch)** | — | 18.9ms | 20.4ms |
| l 384×288, 묶어서, DX11로 열기 | — | 20.6ms | 22.2ms |
- 하나씩일 때 시간은 거의 다 "GPU 기다림"(넣기 1~2ms). 묶으면 3대가 2대와 비슷 → Sentis는 한 묶음 약 15ms가 바닥으로 보임. DX11은 효과 없음
- 에디터 그리기(측정 화면)가 따로 5~7ms → 한 바퀴 25~28ms (36~40fps)
- 같은 모델을 써야 하는 이유: 웹캠 RTMW-m은 몸 점수 0.4~0.5, RTMW-l은 약 2.0~4 (아이폰 Core ML RTMW-l은 약 5). 같은 자세에서 m은 몸 17점 중 9~12개, l은 17개 다 보임

### 웹캠 자체
- Kiyo X: 1280×720 60fps 지원. **3대 동시에 720p 60fps가 USB로 들어옴** (계산을 멈췄을 때 61·59·60fps)
- 하지만 Unity `WebCamTexture`로 열면 **열 때마다 30fps 또는 60fps** (원인 미확인, 자동 노출로 추정). Unity로는 fps·형식·노출을 정할 수 없음
- Windows에서 이름이 "USB 비디오 장치", "… 1", "… 1 2"로만 보임 (Kiyo로 못 고름). 장치가 4개 잡힘(4번째 미확인). 같은 이름 3대도 따로 열림

### 다른 계산기 (위 "지금까지 숫자" 표)
- 시연 PC **ONNX Runtime + DirectML: 2대 10.0ms · 3대 13.9ms** → 2대 60fps 여유 6.6ms
- 맥북 M1 Max **Core ML Neural Engine(폰과 같은 ANE용 모델): 2대 12.4ms**

### 아직 모르는 것 · 위험 (숫자)
1. **찍은 시각**: 웹캠은 도착 시각만 앎. 보통 50~100ms 늦음 → 춤 손 2m/s면 50ms에 약 10cm 어긋남. 박수로 재서 빼야 함
2. **렌즈 값**: 폰은 ARKit이 줌, 웹캠은 직접 재야 함 (Kiyo X 대각선 약 82° → 720p에서 초점 약 845px로 추정). 광각이라 휘어짐도 펴서 보내야 함 (Frame2D는 휘어짐을 안 보냄). `PhoneReceiver`는 fx=0이면 버림
3. **정확도**: 웹캠(720p, 광각)이 폰(1920×1440)보다 얼마나 덜 정확한지 숫자 없음 → 폰 1·2·3번 + 웹캠 4·5번을 한 번에 녹화해 `tools/camera_count.py`로 비교하면 됨
4. **영상통화 카메라 겹침**: `App/Lesson/LessonLiveKit.cs`가 `WebCamTexture.devices[0]`을 켬 → 시연 PC에서 Kiyo X를 잡으면 웹캠 계산과 다툼 (B가 C에게 요청함, #218)
5. **노트북 앱과 같이 돌 때** 그래픽카드를 나눠 씀 → 같이 켜고 다시 재야 함

6. **웹캠이 60fps여야 하는 이유**: 엔진은 두 번째로 늦은 카메라 시각에 묶는다(결정 0018). 폰 60 + 웹캠 30×2면 3D 갱신은 최대 약 60번/초(두 웹캠이 엇갈릴 때, 겹치면 30)이지만, **앞뒤 깊이를 알려 주는 옆 카메라의 진짜 정보는 초당 30번** → 한 번 걸러 한 번은 최대 33ms 앞을 짐작. 0018에서 잰 짐작 오차는 30fps 카메라 1대일 때 보통 0.1cm · 나쁜 5% 0.4~1.0cm, **2대가 늘 30fps인 경우는 안 잼** (0018 "효과 절반")

### 범관이 정해 둔 원칙
- **웹캠도 폰과 같은 모델 RTMW-l 384×288** (삼각측량 정확도 · 점수 크기 · 손가락 · 캡2 학습 데이터)
- **묶어 계산해도 받기·결과는 카메라마다 따로**: 장마다 자기 찍은 시각을 달고, 결과도 카메라 번호마다 따로 보낸다. 계산을 시작할 때 **새 장이 온 카메라만** 넣고 다른 카메라를 **기다리지 않는다** (한 대가 빠지거나 30fps로 떨어져도 나머지는 그대로)
- **테스트 때 맥북도 쓴다** → 어느 방향이든 맥에서도 돌아야 한다 (맥 Core ML Neural Engine 2대 12.4ms)
- 웹캠은 정면이 아니라 **2 왼쪽 뒤 · 3 오른쪽 뒤** (정면 1번 = 폰, 결정 0009)

### 같이 정할 것: 웹캠을 어디서 돌릴까 → ②로 정함 (결정 0025)
웹캠 결과는 어느 쪽이든 **폰처럼 Frame2D(인사·시계·709바이트)로 `PhoneReceiver`에 넣는다** → 엔진·보정(`calibrate.py`·`CameraCalibrator`)·녹화·비교 도구·연결 화면은 그대로.

| | ① 노트북 앱 안 (A 폴더의 프리팹, 민채가 Desktop에 놓음) | ② 따로 도는 Python 프로그램 (`ml/webcam`) |
|---|---|---|
| 쓰는 사람 | 앱 하나. 연결 화면에서 웹캠 2대를 폰처럼 보고 자리(2·3번) 지정 | 앱 + 프로그램 하나 더 켬 (화면에는 똑같이 2·3번으로 보임) |
| 속도 | Sentis면 2대 18.9ms(60fps 안 됨) + 기다리는 동안 앱 화면도 멈춤 → **Unity 안에서 ONNX Runtime DirectML DLL**을 써야 함 (아직 안 해 봄) | DirectML 2대 10.0ms (실측), 맥 Core ML 12.4ms (실측) |
| 웹캠 설정 | WebCamTexture → 30/60 오락가락 | OpenCV로 MJPG·60fps·노출 고정 가능 (Kiyo X로 아직 확인 안 함) |
| 보내기 | 같은 PC 안 UDP (시계 거의 같음) | `tools/fake_phone.py`의 인사·시계·Frame2D를 그대로 가져다 씀 |
| 맥 테스트 | Sentis로 느리게(약 30fps) 또는 Core ML 플러그인 추가 | Core ML 그대로 |
| 폴더 규칙 | `Core ← Phone` 그대로, 프리팹으로 넘김 | 영향 없음 |

범관 의견: 쓰는 사람에게는 ①이 좋음. ①로 가려면 먼저 "Unity 안 ONNX Runtime + DirectML이 Python처럼 10ms 근처가 나오는가"를 측정 코드에서 확인해야 함.
