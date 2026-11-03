"""PreToolUse 훅: Claude가 남의 폴더를 고치려 하면 막고, 이슈로 요청하라고 안내한다.

내 역할은 .claude/settings.local.json 의 env.TOUCHING_ROLE (A~E) 로 정한다.
역할이 없거나, 주인이 없는 경로이거나, 훅에 문제가 생기면 막지 않는다.
"""
import json
import os
import sys

# (경로 앞부분, 주인) — 위에서부터 먼저 맞는 것을 쓴다. "*" = 누구나
OWNERS = [
    ("docs/STATUS.md", "*"),
    ("docs/decisions/", "*"),
    ("unity/Assets/Touching/Scenes/Sandbox_A", "A"),
    ("unity/Assets/Touching/Scenes/Sandbox_B", "B"),
    ("unity/Assets/Touching/Scenes/Sandbox_C", "C"),
    ("unity/Assets/Touching/Scenes/Phone.unity", "A"),
    ("unity/Assets/Touching/Scenes/Desktop.unity", "C"),
    ("unity/Assets/Touching/Phone/", "A"),
    ("unity/Assets/StreamingAssets/Models/", "A"),
    ("ml/", "A"),
    ("unity/Assets/Touching/Core/", "B"),
    ("unity/Assets/Touching/Engine/", "B"),
    ("unity/Assets/Touching/Editor/", "B"),
    ("unity/Assets/Touching/Clips/", "B"),
    ("tools/", "B"),
    ("shared/", "B"),
    ("unity/Assets/Touching/App/", "C"),
    ("unity/Assets/Touching/Art/", "C"),
    ("server/", "C"),
    ("design/", "D"),
    ("research/", "E"),
]
# 모두가 함께 쓰는 설정: 막지는 않고 사람에게 한 번 묻는다
ASK = [
    ("unity/Packages/", "패키지 추가·변경은 모든 역할의 빌드에 영향을 줍니다"),
    ("unity/ProjectSettings/", "프로젝트 설정은 모든 역할의 빌드에 영향을 줍니다"),
]
ROLE_NAME = {"A": "A 범관(폰 앱)", "B": "B 현수(엔진·코드 관리)", "C": "C 민채(노트북 앱·서버)", "D": "D 민지(디자인)", "E": "E 예찬(리서치)"}


def main():
    role = os.environ.get("TOUCHING_ROLE", "").strip().upper()
    if role not in ROLE_NAME:
        return 0
    data = json.load(sys.stdin)
    ti = data.get("tool_input") or {}
    path = ti.get("file_path") or ti.get("notebook_path")
    if not path:
        return 0
    root = os.environ.get("CLAUDE_PROJECT_DIR") or data.get("cwd") or os.getcwd()
    rel = os.path.relpath(os.path.abspath(os.path.join(root, path)), os.path.abspath(root)).replace("\\", "/")
    if rel.startswith(".."):
        return 0

    for prefix, why in ASK:
        if rel.startswith(prefix):
            print(json.dumps({"hookSpecificOutput": {
                "hookEventName": "PreToolUse",
                "permissionDecision": "ask",
                "permissionDecisionReason": f"[터칭] {rel}: {why}. 바꾸는 이유를 PR에 적고, 금요일 통합 빌드 전에 B에게 알려 주세요.",
            }}, ensure_ascii=False))
            return 0

    for prefix, owner in OWNERS:
        if rel.startswith(prefix):
            if owner == "*" or owner == role:
                return 0
            sys.stderr.write(
                f"[터칭 폴더 규칙] {rel} 은 {ROLE_NAME[owner]} 담당입니다 (나는 {ROLE_NAME[role]}).\n"
                f"직접 고치지 말고, 필요한 변경을 정리해서 사용자에게 보여 준 뒤 "
                f"`gh issue create --label role:{owner}` 로 {owner}에게 요청하세요. "
                f"요청 내용은 docs/STATUS.md 내 칸의 '다른 역할에 요청'에도 적으세요.\n"
            )
            return 2
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception:
        sys.exit(0)
