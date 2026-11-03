# Engine (3D 엔진) — 주인 B

폰 3대의 2D 관절 → 시간 맞추기 → 카메라 위치 계산 → 삼각측량 → 17관절 → 캐릭터 리타게팅.

| 폴더 | 내용 |
|---|---|
| `Retarget/` | `BodycheckRetargeter`(17관절 → Humanoid), `MocapJoints`(133점 → 17관절, 튐 제거) |
| `Sources/` | 입력: `MocapStream`(mocap.py 웹소켓, 개발용) — 이후 폰 UDP 수신이 여기 추가 |

참조 가능: `Touching.Core`. App 코드는 모른다 (화면이 바뀌어도 엔진은 그대로).
