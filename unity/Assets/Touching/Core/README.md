# Core (공통 약속) — 주인 B

모든 덩어리가 공유하는 정의. **Unity 기능을 쓰지 않는다**(asmdef의 No Engine References) → Unity 없이도 테스트 가능.

- `Pose/Joints17.cs` — 17관절 이름·순서·부모
- `Pose/PoseFrame.cs` — 한 순간의 자세 (시각, 51개 좌표, 못 잡은 관절 표시)
- `Pose/PoseCodec.cs` — PoseFrame ↔ 280바이트 (v2: 손 값 포함, 결정 0021) (LiveKit 데이터 패킷)
- `Capture/Frame2D.cs`, `Capture/Frame2DCodec.cs` — 폰 1대의 2D 133점 ↔ 709바이트 (폰 → 노트북 UDP 9870)
- `Capture/ClockSync.cs` — 폰 시계 → 노트북 시계 (Ping/Pong, 같은 포트)

여기를 바꾸면 폰·엔진·상대 앱이 모두 영향을 받는다 → `shared/schema/README.md` 규칙대로.
