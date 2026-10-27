# touching-mocap

팀 터칭 — 일반 스마트폰·웹캠으로 하는 실시간 다시점 모션캡처 + 강사 ⇄ 학생 쌍방향 3D 댄스 레슨.

> 싸게 찍고, 적게 찍어도 정확하게, 서로 보며 가르친다.

- 파이프라인·코어 기술: [`docs/pipeline.md`](docs/pipeline.md)
- 로드맵(마일스톤): [`docs/roadmap.md`](docs/roadmap.md)
- 용어집: [`docs/glossary.md`](docs/glossary.md)
- 데이터 계약: [`shared/schema/README.md`](shared/schema/README.md)

## 개발 환경 (macOS)
```bash
brew install git node uv gh
curl -fsSL https://claude.ai/install.sh | bash
gh auth login
git clone https://github.com/rhslxkd/touching-mocap.git
cd touching-mocap
uv sync --project server/engine
```
- Node 22 이상 (`node -v`), Python은 uv가 3.11을 알아서 설치한다.
- 학습(캡2)은 NVIDIA GPU(연구실·학교·Colab)에서 한다.
- 터미널에 명령을 붙여 넣을 때 `#` 주석은 빼고 넣는다 (zsh는 기본적으로 `#`을 주석으로 처리하지 않는다).

## 협업
1. GitHub 이슈에서 할 일을 골라 본인을 Assignee로 지정
2. `git switch -c feat/<이슈번호>-요약`
3. 작업 → `git push -u origin HEAD` → PR 생성 (본문에 `Closes #이슈번호`)
4. 상대 개발자 리뷰 → 머지 → `git switch main && git pull`

**Claude Code**: 저장소의 `CLAUDE.md`(규칙·파이프라인)와 `.claude/settings.json`(공용 권한)을 둘 다 자동으로 읽는다.
팀 규칙을 바꾸려면 이 파일들을 고쳐 PR로 올린다. 개인 설정은 `.claude/settings.local.json`, `CLAUDE.local.md` (git 제외).

## 폴더
| 경로 | 내용 | 담당 |
|---|---|---|
| `apps/capture` | 촬영 + 2D 관절 추출 | B + A |
| `apps/viewer` | 강사·학생 3D 화면, 영상통화, 고스트 | A |
| `server/hub` | 실시간 중계 + 시계 동기화 | A |
| `server/engine` | 3D 복원 · 보정 · 리타게팅 (Python) | B |
| `ml` | 모델 학습 (캡스톤 2) | B |
| `shared/schema` | 데이터 계약 | A + B |
| `data` | 녹화·데이터셋 (git 제외) | |
