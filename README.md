<p align="center">
  <img src="docs/images/weiv-banner.png" alt="WEIV — 스마트폰과 웹캠으로 하는 실시간 3D 댄스 레슨" width="100%">
</p>

<p align="center">
  <a href="https://drive.google.com/file/d/134cEQJjluXApZ2zgjdpmgse7-emZ4mCX/view"><b>▶ 시연 영상</b></a>
  &nbsp;·&nbsp;
  <a href="docs/FEATURES.md">기능 목록</a>
  &nbsp;·&nbsp;
  <a href="docs/pipeline.md">기술 파이프라인</a>
  &nbsp;·&nbsp;
  <a href="docs/decisions/README.md">결정 기록</a>
</p>

# WEIV

**WEIV**는 떨어져 있는 강사와 수강생이 서로의 춤을 **3D 캐릭터**로 보면서 수업하는 서비스입니다.
모션캡처 슈트나 전용 카메라 없이 스마트폰 1대와 웹캠 2대로 몸의 관절을 3D로 복원하고, 영상 대신 **관절 좌표**를 주고받습니다.
그래서 상대의 동작을 원하는 각도로 돌려 보고, 멈추고, 겹쳐서 어디가 다른지 짚어 줄 수 있습니다.

> 팀 **터칭(Touching)** · 2026 캡스톤 디자인 프로젝트 1

## 무엇이 다른가

| 영상통화 레슨 | WEIV |
|---|---|
| 카메라가 찍은 한 방향만 보인다 | 3D 캐릭터를 앞 · 옆 · 위 어디서든 돌려 본다 |
| 강사와 내 동작을 눈으로 번갈아 비교한다 | 두 캐릭터를 겹쳐서, 다른 관절을 빨간색으로 표시한다 |
| 말로 설명한다 | 강사가 관절을 가리키거나, 수강생 캐릭터의 팔다리를 직접 끌어 자세를 잡아 준다 |
| 수업이 끝나면 남는 것이 없다 | 수업 전체가 관절 좌표로 기록되어 구간별로 다시 보고 따라 출 수 있다 |

## 주요 기능

**실시간 3D 모션캡처**
- 스마트폰 1대(정면) + 웹캠 2대(왼쪽 뒤 · 오른쪽 뒤)로 전신 133개 관절(몸 · 발 · 얼굴 · 손가락)을 인식
- 하드웨어 동기화 장비 없이 기기 간 시각을 맞추고, 다시점 삼각측량으로 3D 복원
- 카메라 위치는 30초 동안 걸어 다니면 자동으로 계산
- 뼈 길이 고정 · 떨림 제거 · 가려진 관절 채우기를 거쳐 캐릭터에 입히기(리타게팅)
- 손바닥 방향과 주먹, 발끝 방향, 어깨 으쓱까지 표현

**쌍방향 3D 레슨**
- 강사 ⇄ 수강생 캐릭터를 한 무대에: 겹쳐 보기 · 나란히 보기 · 거울 모드
- 드래그로 돌려 보기, 멈춤 · 되감기 · 느리게(최근 30초)
- 가리키기: 관절을 누르면 상대 화면에도 표시
- 다른 곳 표시: 강사와 각도가 15° 넘게 다른 뼈를 빨간 막대로
- 핀: 멈춘 화면에서 수강생 캐릭터의 팔꿈치 · 손목 · 무릎 · 발목을 끌어 자세 교정
- 영상통화 · 음성 · 채팅 (LiveKit)

**수업 기록과 복습**
- 수업 전체 동작을 관절 좌표로 기록 (영상은 저장하지 않음)
- 체크포인트: 구간을 남기고 0.5배속 · 구간 반복으로 다시 보기
- 복습: 강사 동작을 따라 추며 다른 곳 확인

전체 목록은 [`docs/FEATURES.md`](docs/FEATURES.md)에 있습니다.

## 동작 방식

```
[스마트폰 앱]           [웹캠 × 2]
 카메라 → RTMW           Python 프로그램 → RTMW
 (Core ML, 약 60fps)     (Core ML / ONNX Runtime)
      │  2D 관절 + 타임스탬프 (UDP, 한 프레임 709바이트)  │
      └──────────────────────┬───────────────────────────┘
                             ▼
[노트북 앱 — 3D 엔진]
 시간 맞추기 → 삼각측량 → 보정 → 17관절 + 손 · 발 → 캐릭터
                             │  3D 관절 (LiveKit 데이터, 한 프레임 346바이트)
                             ▼
[상대 노트북 앱]  상대 캐릭터 + 영상통화          [앱 서버]  로그인 · 레슨 방 · 수업 기록
```

- **영상이 아니라 관절 좌표를 보냅니다.** 데이터가 작아 지연이 적고, 받는 쪽에서 시점을 자유롭게 바꿀 수 있습니다.
- 실시간 경로는 프레임을 쌓아 두지 않습니다. 늦게 온 프레임은 버립니다.
- 폰 영상은 입장 전 미리보기와 영상통화에만 쓰고 저장하지 않습니다.

단계별 기술 선택과 이유는 [`docs/pipeline.md`](docs/pipeline.md), 결정 과정은 [`docs/decisions/`](docs/decisions/README.md)에 정리했습니다.

## 측정 결과

| 항목 | 값 |
|---|---|
| 2D 관절 인식 (아이폰 Neural Engine, RTMW-l 384×288) | 모델 8.4ms, 약 60fps |
| 2D 관절 인식 (웹캠 2대 묶음) | Windows 10.0ms · Mac 12.4ms |
| 삼각측량 (133점) | 0.03ms |
| 카메라 3대 vs 4대 관절 각도 차이 | 평균 2.9° |
| 카메라 2대 / 1대일 때 | 4.3° / 15.3° |

카메라 수 실험은 [`docs/experiments/`](docs/experiments/2026-11-27-camera-count-results.md)에 방법과 한계까지 적었습니다. (한 사람 · 동작마다 한 번 잰 값이며, 기준은 모션캡처 슈트가 아니라 폰 4대 결과입니다.)

## 기술 스택

| 영역 | 기술 |
|---|---|
| 앱 (폰 · 노트북) | Unity 6.3 LTS (C#), UI Toolkit, AR Foundation |
| 2D 자세 추정 | RTMW (MMPose) — Core ML, Unity Sentis, ONNX Runtime |
| 3D 복원 | 직접 구현한 신뢰도 가중 삼각측량, One Euro 필터, OpenCV(카메라 보정) |
| 실시간 통신 | UDP(폰 → 노트북), LiveKit / WebRTC(노트북 ⇄ 노트북) |
| 서버 | Spring Boot 4, Java 17, JWT, 소셜 로그인(애플 · 구글 · 카카오) |
| 도구 | Python (보정, 웹캠 인식, 실험 분석), MediaPipe(영상 → 3D) |

## 저장소 구조

| 경로 | 내용 |
|---|---|
| `unity/` | Unity 프로젝트 하나에서 폰 앱(`Phone` 씬)과 노트북 앱(`Desktop` 씬)을 빌드 |
| `unity/Assets/Touching/Core/` | 공통 약속: 17관절 정의, 전송 형식 (순수 C#) |
| `unity/Assets/Touching/Phone/` | 폰 앱: 카메라, RTMW, QR 연결, 전송 |
| `unity/Assets/Touching/Engine/` | 3D 엔진: 수신, 시간 맞추기, 삼각측량, 보정, 리타게팅, 비교 |
| `unity/Assets/Touching/App/` | 노트북 앱 화면, LiveKit, 서버 연결, 레슨 기능 |
| `server/` | 앱 서버 (Spring Boot) |
| `tools/` | Python 도구: 카메라 보정, 웹캠 보내기, 가짜 폰, 실험 분석 |
| `ml/` | 모델 변환 (RTMW → Core ML) |
| `shared/schema/` | 폰 ↔ 노트북 ↔ 상대 사이 데이터 형식 문서 |
| `docs/` | 파이프라인, 기능 목록, 결정 기록, 실험 결과 |
| `legacy/` | 초기 웹 프로토타입 (참고용) |

코드 묶음의 참조 방향은 `Core ← Phone`, `Core ← Engine ← App`으로 고정되어 있습니다.

## 시작하기

### 준비
- **Unity 6.3 LTS `6000.3.27f2`** (정확히 같은 버전)
- Git + Git LFS (`git lfs install`)
- 아이폰 빌드는 Mac + Xcode, 서버는 Java 17, 도구는 Python 3

컴퓨터별 설치 순서는 [`docs/INSTALL.md`](docs/INSTALL.md)에 있습니다.

### 열어 보기
```bash
git clone https://github.com/touching-capstone/touching-mocap.git
```
1. Unity Hub → **Add** → `touching-mocap/unity` 폴더
2. 상단 **Touching** 메뉴가 보이면 성공

### 폰 없이 시험하기
가짜 폰이 노트북 앱으로 관절 데이터(UDP 9870)를 보내 줍니다. 설치할 것이 없습니다.
```bash
python3 tools/fake_phone.py --cams 1,2,3
```
그 밖의 시험 · 분석 도구는 [`tools/README.md`](tools/README.md)에 있습니다.

### 저장소에 없는 것
| 무엇 | 어떻게 |
|---|---|
| RTMW 모델 파일 | [`unity/Assets/StreamingAssets/Models/README.md`](unity/Assets/StreamingAssets/Models/README.md)의 주소에서 받기 |
| 앱 서버 주소 | `unity/Assets/Resources/weiv_server.txt`에 주소 한 줄. 없으면 로그인 화면에서 직접 입력 |
| 앱 서버 | [`server/README.md`](server/README.md) — `./server/gradlew -p server bootRun` |
| LiveKit 키 | 서버 환경 변수로만 설정 |
| 녹화 · 참가자 데이터 | 저장소에 올리지 않음 (`data/`) |

## 문서

| 문서 | 내용 |
|---|---|
| [`docs/pipeline.md`](docs/pipeline.md) | 전체 파이프라인과 기술 선택 이유 |
| [`docs/FEATURES.md`](docs/FEATURES.md) | 구현된 기능 목록 |
| [`docs/decisions/`](docs/decisions/README.md) | 형식 · 알고리즘 · 기준값 결정 기록 |
| [`docs/experiments/`](docs/experiments/) | 카메라 수 · 위치 실험 |
| [`shared/schema/README.md`](shared/schema/README.md) | 데이터 형식 |
| [`docs/glossary.md`](docs/glossary.md) | 용어 정리 |
| [`CONTRIBUTING.md`](CONTRIBUTING.md) | 브랜치 · PR 규칙, 자주 막히는 것 |

## 팀

| 이름 | 맡은 일 |
|---|---|
| 범관 ([@bumkwanson](https://github.com/bumkwanson)) | 폰 앱: 카메라, 2D 자세 추정, 전송 |
| 현수 ([@rhslxkd](https://github.com/rhslxkd)) | 3D 엔진: 시간 맞추기, 삼각측량, 보정, 리타게팅 · 코드 관리 |
| 민채 ([@badminchae](https://github.com/badminchae)) | 노트북 앱, 실시간 통신, 앱 서버 |
| 민지 ([@dddhkk](https://github.com/dddhkk)) | 캐릭터 · 화면 · 전시 디자인 |
| 예찬 ([@kych0322](https://github.com/kych0322)) | 사용자 리서치, 인터뷰, 운영 |

## 사용한 오픈소스

- [RTMW / MMPose](https://github.com/open-mmlab/mmpose) (Apache-2.0) — 2D 전신 자세 추정
- [LiveKit](https://livekit.io) — 실시간 영상 · 음성 · 데이터
- [MediaPipe](https://developers.google.com/mediapipe) — 영상에서 3D 자세 추정 (예습용)
- [OpenCV](https://opencv.org) — 카메라 보정
