# server/engine — 3D 복원 · 보정 · 리타게팅 (Python)

| 항목 | 내용 |
|---|---|
| 파이프라인 단계 | 동기화(보간) → 3D 복원 → 보정 → 리타게팅 계산 |
| 코어 기술 | 1 (캡1), 2 (캡2 모델 실행) |
| 입력 | hub에서 받은 여러 카메라의 `Frame2D`, `CameraInfo` |
| 출력 | `Pose3D` → hub |
| 기술 | 공통 시간축 보간, 캘리브레이션, 삼각측량(RapidPoseTriangulation 검토), 제약 최적화, 관절 회전값 계산 |
| 담당 | B |
| 마일스톤 | C1-2 (보간), C1-3, C1-4, C2-1 |

## 환경
```bash
uv sync --project server/engine
```
패키지는 `src/touching_engine/`. 의존성은 `uv add --project server/engine <패키지>`로 추가한다 (uv.lock도 같이 커밋).

## 완료 기준
- C1-3: 3대 → 3D가 실시간으로 나오고, 1대보다 안정적이다 (뼈 길이 흔들림·MPJPE로 비교)
- C1-4: 뼈 길이 고정·관절 범위 제약 후 관절 회전값을 내보낸다
