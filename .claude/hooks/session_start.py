"""SessionStart 훅: Claude를 켤 때 '지금 팀 상태'를 알려 준다.

- 내 역할이 설정됐는지
- main에 내가 아직 안 받은 커밋이 있는지 (특히 Core·데이터 약속·패키지 변경)
- 커밋 안 한 변경이 남아 있는지
출력은 Claude의 대화 맥락에 들어간다. 실패해도 세션은 그대로 시작된다.
"""
import os
import subprocess
import sys

ROLE_NAME = {"A": "A 범관(폰 앱)", "B": "B 현수(엔진·코드 관리)", "C": "C 민채(노트북 앱·서버)", "D": "D 민지(디자인)", "E": "E 예찬(리서치)"}
WATCH = [
    ("unity/Assets/Touching/Core/", "데이터 약속(Core)"),
    ("shared/schema/", "데이터 약속 문서"),
    ("unity/Packages/", "Unity 패키지"),
    ("unity/ProjectSettings/", "프로젝트 설정"),
    ("CLAUDE.md", "팀 규칙(CLAUDE.md)"),
    ("docs/decisions/", "결정 기록"),
]


def git(*args, timeout=15):
    env = dict(os.environ, GIT_TERMINAL_PROMPT="0")
    r = subprocess.run(["git", *args], capture_output=True, text=True, timeout=timeout, env=env)
    return r.stdout.strip() if r.returncode == 0 else ""


def main():
    os.chdir(os.environ.get("CLAUDE_PROJECT_DIR") or os.getcwd())
    out = ["[터칭 세션 시작]"]
    role = os.environ.get("TOUCHING_ROLE", "").strip().upper()
    if role in ROLE_NAME:
        out.append(f"- 내 역할: {ROLE_NAME[role]} — 내 폴더만 수정하고, 남의 폴더 변경은 이슈로 요청한다.")
    else:
        out.append("- ⚠️ 역할이 설정되지 않았다. 사용자에게 .claude/settings.local.json 에 "
                   '{"env": {"TOUCHING_ROLE": "A"}} 처럼 역할을 넣으라고 안내할 것 (README \'Claude로 작업하기\').')

    branch = git("rev-parse", "--abbrev-ref", "HEAD")
    if branch:
        out.append(f"- 현재 브랜치: {branch}" + (" (main에서 직접 작업 금지 → /start로 이번 주 이슈 브랜치 <번호>-<역할>-<영어> 만들기)" if branch == "main" else ""))

    try:
        git("fetch", "--quiet", "origin", "main", timeout=10)
    except Exception:
        pass
    behind = git("rev-list", "--count", "HEAD..origin/main")
    if behind and behind != "0":
        out.append(f"- main에 아직 안 받은 커밋 {behind}개 → 작업 전에 /start 로 받을 것")
        log = git("log", "--oneline", "-8", "HEAD..origin/main")
        if log:
            out += ["    " + l for l in log.splitlines()]
        files = git("diff", "--name-only", "HEAD...origin/main").splitlines()
        hits = sorted({label for f in files for p, label in WATCH if f.startswith(p)})
        if hits:
            out.append("- ⚠️ 바뀐 공통 부분: " + ", ".join(hits) + " → 내 코드에 영향이 있는지 먼저 확인")
    elif behind == "0":
        out.append("- main 최신 상태와 같음")

    dirty = git("status", "--porcelain")
    if dirty:
        n = len(dirty.splitlines())
        out.append(f"- 커밋 안 한 변경 {n}개 있음 (pull·merge 전에 commit 필요)")

    out.append("- 이번 주 내 계획: docs/PLAN.md / 팀 진행 상황: docs/STATUS.md / 결정 기록: docs/decisions/ / 작업 시작 /start, 끝 /handoff")
    print("\n".join(out))
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception:
        sys.exit(0)
