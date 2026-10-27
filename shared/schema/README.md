# 데이터 표준 포맷 (두 개발자의 약속)

웹(apps/web), hub(server/hub), 엔진(server/engine), 학습(ml)이 모두 이 형식을 기준으로 주고받는다.
**한쪽만 바꾸면 다른 쪽이 조용히 깨지므로** 아래 규칙을 지킨다.

## 현재 버전: v0 (프로토타입)
- 실시간 메시지: [`pose-frame.schema.json`](./pose-frame.schema.json)
- 관절 정의: MediaPipe Pose 33개 (`apps/web/js/pose-core.js`의 `LANDMARK_NAMES`)
- 녹화 파일: 뷰어의 "JSON 저장" → `format: "phone-mocap/v1"` (프로토타입 시절 이름 그대로 유지)

## 메시지 종류 (WebSocket `/ws`)
| type | 방향 | 내용 |
|---|---|---|
| `ping` / `pong` | 기기 ↔ hub | 시계 동기화. `{t0}` → `{t0, ts}` |
| `hello` | 촬영 기기 → hub | 이름 변경 `{name}` |
| `pose` | 촬영 기기 → hub → 뷰어 | 포즈 프레임 (스키마 참고) |
| `welcome` | hub → 기기 | 접속 시 `{id, role, ts}` |
| `peers` / `peer` | hub → 뷰어 | 촬영 기기 목록 / join·leave·rename |

## 다음 버전 v1에서 바꿀 것 (예정)
- 관절 정의: RTMW 133개(COCO-WholeBody)로 교체
- 공통 시간축: 30/60Hz 격자로 보간한 값 + 보간 여부 표시
- 카메라 정보: 기기별 렌즈 정보(화각·왜곡), 캘리브레이션 결과
- 3D 결과 메시지: 합쳐진 3D 관절 + 관절별 불확실성 + 관절 회전값(리타게팅용)

## 변경 규칙
1. 스키마를 바꾸는 PR에는 **보내는 쪽과 받는 쪽 코드 수정을 함께** 넣는다.
2. 하위 호환이 깨지면 `$id`의 버전을 올린다 (v0 → v1).
3. PR 설명에 "스키마 변경"이라고 적고 상대 개발자에게 리뷰를 받는다.
