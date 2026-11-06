---
description: 작업 마무리 — STATUS 갱신, 결정 기록, 다른 역할 요청, 커밋·PR
---
터칭 팀의 작업 마무리 절차다. 다른 역할의 Claude는 이 대화를 볼 수 없다. **공유해야 할 것은 전부 파일과 이슈로 남긴다.** 사용자에게 보이는 문구는 한국어.

1. **한 일 정리**: `git status`, `git diff --stat origin/main...HEAD` 와 지금 변경을 보고 오늘 한 일을 3줄 이내로 요약한다.
   - 변경에 `unity/Assets/Settings/*.asset`, `unity/ProjectSettings/*.asset`이 있으면 이번 작업에서 일부러 바꿨는지 묻는다. 빌드하다 Unity가 자동으로 바꾼 것이면 커밋에서 빼고 `git restore`로 되돌린다 (자세한 건 `/start` 2번).
2. **Unity 확인**: `unity/Assets/` 아래 새 파일·폴더마다 `.meta`가 같이 있는지 확인한다. 없으면 "Unity를 한 번 열어서 .meta를 만들어야 한다"고 안내하고 멈춘다.
3. **결정 기록**: 이번 작업에서 형식·알고리즘·라이브러리·수치 기준(예: 실행 방식 결정, 임계값)을 **정했거나 바꿨다면** `docs/decisions/NNNN-짧은-제목.md`를 `docs/decisions/README.md` 양식으로 쓴다. 번호는 기존 최대 번호 + 1. 단순 구현은 기록하지 않는다.
4. **데이터 약속 확인**: `unity/Assets/Touching/Core/` 또는 `shared/schema/`를 바꿨다면
   - 보내는 쪽·받는 쪽 코드를 같이 고쳤는지
   - 형식이 바뀌었으면 `PoseCodec.Version`을 올렸는지
   - `shared/schema/README.md`에 반영했는지
   하나라도 아니면 사용자에게 알린다.
5. **STATUS 갱신**: `docs/STATUS.md`에서 **내 역할 칸만** 고친다 (지금 상태 / 다음 할 일 / 막힌 것 / 다른 역할에 요청 / 갱신 날짜). 다른 칸은 건드리지 않는다.
6. **다른 역할에 요청**: 남의 폴더 변경이 필요하면 이슈 초안(제목·이유·원하는 변경·급한 정도)을 보여 주고, 사용자가 좋다고 하면 `gh issue create --label role:<그 역할>`로 만든다.
7. **커밋·PR**: 커밋 메시지 초안을 보여 주고 사용자 확인 후 커밋 → push → PR (`gh pr create`, 본문은 `.github/pull_request_template.md`). 브랜치 이름 앞 숫자가 이슈 번호다 → 본문 첫 줄 `Closes #번호`. 리뷰어는 CODEOWNERS로 자동 지정되고, 합치는 건 B(현수)가 화·금에 한다. `main`에 직접 push하지 않는다.
   - 폴더 주인이 아닌 역할의 확인이 필요하면(예: `Core/`·`shared/schema` 형식을 폰 앱 A가 써야 할 때) CODEOWNERS로는 지정되지 않는다 → `gh pr create --reviewer <GitHub 아이디>`로 직접 넣고, 관련 이슈에 PR 링크와 마감을 댓글로 남긴다. 아이디는 `.github/CODEOWNERS` 맨 위에 있다.
8. **보고**: 무엇을 남겼는지(커밋, STATUS, 결정, 이슈, PR 링크) 한 줄씩.
