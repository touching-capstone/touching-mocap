# touching-mocap

캡스톤 팀 **터칭**: 일반 기기(스마트폰·웹캠) 여러 대로 실시간 3D 모션캡처를 하고,
강사 ⇄ 학생이 서로의 3D 동작을 보며 춤을 가르치는 원격 댄스 레슨 서비스.

지금은 **구현 전 뼈대** 상태다. 각 폴더 README에 역할·입출력·기술·완료 기준이 있고, 코드는 마일스톤 순서대로 채운다.

## 파이프라인과 코어 기술 (전체 내용)
@docs/pipeline.md

## 폴더
| 경로 | 파이프라인 단계 | 담당 |
|---|---|---|
| `apps/capture` | 촬영 → 2D 추출 (RTMW) | B + A |
| `server/hub` | 중계 · 시계 동기화 · 방 관리 | A |
| `server/engine` | 보간 → 삼각측량 → 보정 → 리타게팅 계산 (Python, uv) | B |
| `apps/viewer` | 3D 화면 · 쌍방향 공유 · 영상통화 · 고스트 | A |
| `ml` | 캡2 lifting 모델 학습 | B |
| `shared/schema` | 데이터 계약 — A와 B의 유일한 접점 | A + B |
| `data` | 녹화·데이터셋 (git 제외) | |

- 로드맵(마일스톤): `docs/roadmap.md` — GitHub 마일스톤·이슈와 1:1 대응
- 용어집: `docs/glossary.md`
- 역할: A = 실시간 시스템, B = 비전·AI

## 작업 규칙
- 작업은 GitHub 이슈 단위로 한다. 시작 전 해당 폴더 README의 완료 기준을 확인한다.
- `main`에 직접 커밋하지 않는다. `feat/<이슈번호>-요약` 브랜치 → PR(`Closes #번호`) → 상대 개발자 리뷰 → 머지.
- `shared/schema`를 바꾸는 변경은 보내는 쪽·받는 쪽 코드를 같은 PR에서 함께 고친다.
- 새 폴더에 코드를 시작하면 그 폴더 README에 실행 방법을 적고, 이 파일의 폴더 표를 갱신한다.
- 결정한 기술을 바꿀 때는 `docs/pipeline.md`를 먼저 고치고 이유를 PR에 적는다.
- 실시간 경로는 지연이 중요하다. 프레임을 쌓아 두지 말고 밀리면 버린다.
- 영상은 기기 밖으로 보내지 않는다 (관절 좌표만). 참가자 데이터는 `data/`에만 둔다.
- Python 의존성은 `uv add --project <프로젝트>`로 추가하고 `uv.lock`을 같이 커밋한다.
- 사용자에게 보이는 문구는 한국어.

## 참고
- MediaPipe 단안 프로토타입(비교 기준선)은 git 태그 `prototype-mediapipe`에 있다: `git checkout prototype-mediapipe`
