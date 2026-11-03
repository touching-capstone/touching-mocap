#!/usr/bin/env bash
# Claude Code 훅 실행기: Mac·Windows(Git Bash) 어디서든 파이썬을 찾아 훅을 실행한다.
# 파이썬이 없거나 훅이 실패하면 아무것도 막지 않는다 (작업을 멈추지 않기 위해).
DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
for PY in python3 python py; do
  if command -v "$PY" >/dev/null 2>&1 && "$PY" -c "import sys; sys.exit(0 if sys.version_info >= (3, 8) else 1)" >/dev/null 2>&1; then
    exec "$PY" "$DIR/$1.py"
  fi
done
exit 0
