# Core — 데이터 약속 (주인 B)

모든 덩어리(Phone·Engine·App)가 공유하는 정의. 여기를 바꾸면 폰·엔진·상대 앱이 모두 영향을 받는다.

- **UnityEngine을 쓰지 않는다** (asmdef `noEngineReferences: true`). `Vector3` 대신 `float[]`. 이유: Unity 없이 테스트 가능해야 함
- 형식(`Joints17`, `PoseFrame`, `PoseCodec`, `Frame2D`, `ClockSync`)을 바꾸면:
  1. 해당 코덱의 `Version` + 1 (`PoseCodec` / `Frame2DCodec` / `ClockSync`)
  2. 보내는 쪽·받는 쪽 코드를 **같은 PR**에서 수정
  3. `shared/schema/README.md` 갱신 + `docs/decisions/`에 기록
- B가 아닌 역할이 여기를 바꿔야 하면 직접 고치지 말고 `role:B` 이슈로 요청
