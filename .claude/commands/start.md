---
description: 작업 시작 — main 최신 내용 받기, 다른 역할 변경 요약, 오늘 할 일 정리
---
터칭 팀의 작업 시작 절차다. 순서대로 하고, 끝에 짧게 보고한다. 사용자에게 보이는 문구는 한국어.

1. **내 역할 확인**: `TOUCHING_ROLE` 환경 변수(A~E). 없으면 멈추고 README "Claude로 작업하기"대로 `.claude/settings.local.json`에 역할을 넣으라고 안내한다.
2. **작업 상태 확인**: `git status`. 커밋 안 한 변경이 있으면 멈추고 "먼저 커밋할까요?"라고 묻는다. (Unity에서 저장 안 한 씬이 있을 수 있으니 Unity 저장도 확인하라고 안내)
3. **main 받기**: `git fetch origin`
   - 지금 `main`이면: `git pull` 후 이번 작업용 브랜치 이름을 `feat/<역할>-<내용>` 형식으로 제안하고, 사용자가 정하면 만든다.
   - 내 브랜치면: 합치기 전에 아래 4번 요약을 먼저 만들고, 그다음 `git merge origin/main`.
   - 충돌이 나면 멈춘다. `.unity`/`.prefab` 충돌은 직접 합치지 말고 "그 씬·프리팹 주인 버전을 받는 게 원칙"이라고 안내한다.
4. **다른 역할이 바꾼 것 요약** (합치기 전 기준): `git log --oneline HEAD..origin/main`, `git diff --stat HEAD...origin/main`
   - 폴더별로 묶어서 "누가(역할) 무엇을" 한 줄씩.
   - 특히 강조: `unity/Assets/Touching/Core/`, `shared/schema/`, `unity/Packages/`, `unity/ProjectSettings/`, `CLAUDE.md`, `docs/decisions/` — 내 코드에 영향이 있으면 어디가 영향받는지까지.
5. **팀 상태 읽기**: `docs/STATUS.md` 전체, 최근 추가된 `docs/decisions/` 파일.
   - 다른 역할이 **나에게 요청한 것**이 있으면 맨 위에 보여 준다.
6. **이번 주 내 계획**: `docs/PLAN.md`에서 내 역할의 이번 주(오늘 날짜 기준 W1~W5/안정화) 줄과, "셋 사이에 주고받을 것" 중 **내가 넘겨야 하거나 받아야 하는 것**과 마감을 확인한다. 받을 것이 마감을 넘겼으면 알린다.
7. **내 이슈**: `gh`가 있으면 `gh issue list --label role:<역할> --state open` (이번 주 마일스톤 우선). 없으면 GitHub 이슈 페이지를 보라고 안내.
8. **보고** (짧게):
   - 다른 역할 변경 중 나에게 영향 있는 것 (없으면 "없음")
   - 나에게 온 요청
   - 이번 주 금요일 테스트 중 내 것과 남은 일
   - 이번 주에 내가 넘겨야 할 것(PLAN 주고받을 것)과 마감
   - 오늘 할 일 제안 최대 3개 → 사용자가 고르면 시작
