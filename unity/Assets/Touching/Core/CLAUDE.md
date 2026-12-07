# Core — 데이터 약속 (주인 B)

모든 덩어리(Phone·Engine·App)가 공유하는 정의. 여기를 바꾸면 폰·엔진·상대 앱이 모두 영향을 받는다.

- **UnityEngine을 쓰지 않는다** (asmdef `noEngineReferences: true`). `Vector3` 대신 `float[]`. 이유: Unity 없이 테스트 가능해야 함
- 형식(`Joints17`, `PoseFrame`, `PoseCodec`, `LessonSignal`, `Frame2D`, `ClockSync`, `Hello`)을 바꾸면:
  1. 해당 코덱의 `Version` + 1 (`PoseCodec` / `LessonSignalCodec` / `Frame2DCodec` / `ClockSync` / `Hello`)
  2. 보내는 쪽·받는 쪽 코드를 **같은 PR**에서 수정
  3. `shared/schema/README.md` 갱신 + `docs/decisions/`에 기록
- **`PoseCodec` v2 (결정 0021, 12/2)** — 17관절 위치 + 손 값(손마다 손가락 방향 · 손바닥 방향 · 주먹 0~1) + `HandMask`. 280바이트. 손가락별 굽힘 · 마디 각도 · 발 방향(결정 0007)은 미뤘다 → 넣게 되면 Version 3. 133점 위치를 다 보내면 1596바이트로 한도(약 1300) 초과라 방향·값으로 보낸다
- `Lesson/LessonSignal.cs` — **레슨 신호 (결정 0020, #70)**: 멈춤 · 되감기 · 느리게 + 가리키는 관절을 "지금 상태" 16바이트로 (첫 바이트 `'S'`). 강사 → 상대, LiveKit 토픽 `lesson`. 만들고 적용하는 것은 `Engine/View/LessonStage`의 `PollSignal` · `ApplySignal`
- **수업 기록 · 체크포인트 (결정 0023, 제안 — 브랜치 `B-lesson-checkpoint`)**: `Lesson/PoseLog.cs`(수업 전체 관절 기록 파일 TPL1: `PoseLogWriter` · `PoseLogReader.Read(구간)` · `PoseTrack.Sample`) · `Lesson/PoseCompare.cs`(뼈 방향으로 "다른 곳" 찾기, 몸 방향 맞춤) · `Lesson/Checkpoint.cs`(`Checkpoint` · `Pin` · `PinCodec`, 첫 바이트 `'P'`). **레슨 신호는 Version 2 (32바이트)**: 체크포인트를 남기는 중 · 보는 중 · 자리 · 되풀이 구간
- `Capture/QrCode.cs` — 노트북 QR (#172): `LaptopQr.Text(주소, 확인 번호)`가 QR 글자(`shared/schema` 1-2)를, `QrCode.Encode(글자)`가 QR 칸을 만든다. 형식을 바꾸면 폰의 `QrLink.TryParse`(A)와 같이 고친다
- B가 아닌 역할이 여기를 바꿔야 하면 직접 고치지 말고 `role:B` 이슈로 요청
