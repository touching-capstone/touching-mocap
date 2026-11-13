# Engine (3D 엔진) — 주인 B

폰 3대의 2D 관절 → 시간 맞추기 → 카메라 위치 계산 → 삼각측량 → 17관절 → 캐릭터 리타게팅.

| 폴더 | 내용 |
|---|---|
| `Retarget/` | `BodycheckRetargeter`(17관절 → Humanoid), `MocapJoints`(133점 → 17관절, 튐 제거) |
| `Sources/` | 입력: `PhoneReceiver`(폰 UDP 9870, 시계 맞추기 응답 + 카메라별 최근 프레임) · `PhoneReceiverView`(상태 화면) · `MocapStream`(mocap.py 웹소켓, 개발용) |

참조 가능: `Touching.Core`. App 코드는 모른다 (화면이 바뀌어도 엔진은 그대로).
