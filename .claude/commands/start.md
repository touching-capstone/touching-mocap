---
description: 작업 시작 — main 최신 내용 받기, 다른 역할 변경 요약, 이번 주 할 일로 브랜치 만들기
---
터칭 팀의 작업 시작 절차다. 순서대로 하고, 끝에 짧게 보고한다. 사용자에게 보이는 문구는 한국어.

**브랜치 규칙:** 일(이슈) 하나 = 브랜치 하나. 이름은 `<이슈번호>-<역할>-<영어 짧은 이름>` (예: `27-A-rtmw-speed`). 1~3일 쓰고 PR로 합친 뒤 삭제. 한글은 이름에 넣지 않는다 (Windows·터미널에서 깨짐).

1. **내 역할 확인**: `TOUCHING_ROLE` 환경 변수(A~E). 없으면 멈추고 README "Claude로 작업하기"대로 `.claude/settings.local.json`에 역할을 넣으라고 안내한다.
2. **작업 상태 확인**: `git status`. 커밋 안 한 변경이 있으면 멈추고 "먼저 커밋할까요?"라고 묻는다. (Unity에서 저장 안 한 씬이 있을 수 있으니 Unity 저장도 확인하라고 안내)
   - **빌드가 자동으로 바꾼 설정 파일이면 커밋하지 말고 되돌린다.** 바뀐 파일이 아래뿐이면 "빌드할 때 Unity가 자동으로 바꾼 공용 설정이라 커밋하지 않고 되돌린다"고 알리고, 사용자 확인 후 Unity를 닫은 상태에서 `git restore <파일들>`:
     `unity/Assets/Settings/*.asset`, `unity/ProjectSettings/ProjectSettings.asset`, `unity/ProjectSettings/UnityConnectSettings.asset`, `unity/ProjectSettings/EditorBuildSettings.asset`
     - 사용자가 일부러 바꾼 설정(이유가 있는 변경)이라고 하면 되돌리지 않는다 → 그 이슈 브랜치에서 커밋하고 PR에 이유를 적는다 (`unity/ProjectSettings/` 변경은 모두에게 영향).
     - 같은 파일이 빌드 때마다 계속 바뀌면 B에게 알린다 (한 번 커밋해 두면 다시 안 바뀌는 업그레이드인 경우가 많음, #83).
     - 위 파일 말고 다른 변경(내 코드·씬)이 같이 있으면 그것만 커밋 여부를 묻는다.
3. **다른 역할이 바꾼 것 요약**: `git fetch origin` 후 `git log --oneline HEAD..origin/main`, `git diff --stat HEAD...origin/main`
   - 폴더별로 묶어서 "누가(역할) 무엇을" 한 줄씩.
   - 특히 강조: `unity/Assets/Touching/Core/`, `shared/schema/`, `unity/Packages/`, `unity/ProjectSettings/`, `CLAUDE.md`, `docs/decisions/` — 내 코드에 영향이 있으면 어디가 영향받는지까지.
4. **main 반영**
   - 지금 `main`이면: `git pull`
   - 내 작업 브랜치면: `git merge origin/main`
   - 충돌이 나면 멈춘다. `.unity`/`.prefab` 충돌은 직접 합치지 말고 "그 씬·프리팹 주인 버전을 받는 게 원칙"이라고 안내한다.
5. **팀 상태 읽기**: `docs/STATUS.md` 전체, 최근 추가된 `docs/decisions/` 파일.
   - 다른 역할이 **나에게 요청한 것**이 있으면 맨 위에 보여 준다.
   - **나에게 온 리뷰 요청 PR**: `gh pr list --search "review-requested:@me" --state open --json number,title,author,url`
     STATUS의 요청은 PR이 합쳐진 뒤에야 main에 보이므로, 합치기 전에 봐야 하는 리뷰 요청은 여기서 확인한다. 있으면 보고 맨 위에 "리뷰할 PR"로 번호·제목·보낸 사람을 보여 준다.
6. **이번 주 내 계획**: `docs/PLAN.md`에서 내 역할의 이번 주(오늘 날짜 기준 W1~W5/안정화) 줄과, "서로 주고받을 것" 중 **내가 넘겨야 하거나 받아야 하는 것**과 마감을 확인한다. 받을 것이 마감을 넘겼으면 알린다.
7. **이번 주 내 이슈**: `gh issue list --label role:<역할> --state open --json number,title,milestone,labels` → 이번 주 마일스톤 것을 먼저, `handoff`(남에게 넘길 것) 라벨은 표시. `gh`가 없으면 GitHub 이슈 페이지를 보라고 안내.
8. **브랜치 정하기**
   - 이미 이슈 브랜치에서 작업 중이면(이름이 숫자로 시작) 그 이슈를 이어서 하는지 확인만 한다.
   - `main`이면: 7번 이슈 중 오늘 할 것을 사용자와 고르고, 이슈마다 브랜치 이름을 `<번호>-<역할>-<영어 2~3단어>`로 제안한다 (예: `#27 RTMW 폰 속도 측정` → `27-A-rtmw-speed`).
   - 사용자가 고르면 **이슈에 연결된 브랜치로** 만든다:
     `gh issue develop <번호> --name <브랜치> --base main --checkout`
     (이슈 화면 Development에 브랜치가 보이고, 이 브랜치의 PR이 합쳐지면 이슈가 자동으로 닫힌다)
   - `gh issue develop`이 안 되면: `git checkout -b <브랜치>` (PR 본문에 `Closes #번호`로 연결)
   - 이슈가 없는 작은 일이면: 먼저 이슈를 만들자고 제안한다 (`gh issue create --label role:<역할>`). 정말 사소하면 `<역할>-<영어>` 이름도 허용.
9. **보고** (짧게):
   - 다른 역할 변경 중 나에게 영향 있는 것 (없으면 "없음")
   - 나에게 온 요청 (리뷰할 PR이 있으면 맨 먼저)
   - 이번 주 내 이슈와 남은 일 (넘길 것은 마감과 함께)
   - 지금 브랜치와 오늘 할 일 최대 3개 → 사용자가 고르면 시작
