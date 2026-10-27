# touching-mocap

팀 터칭 — 일반 기기 기반 실시간 다시점 모션캡처 + 쌍방향 3D 댄스 레슨.

## 처음 한 번: 개발 환경 설치 (macOS)
```bash
# 1) 필수 도구
brew install git node uv          # Node 22 이상 필요: node -v 로 확인
curl -fsSL https://claude.ai/install.sh | bash    # Claude Code (공식 설치 스크립트)

# 2) 저장소 받기
git clone <저장소 주소> touching-mocap
cd touching-mocap

# 3) 의존성 설치
npm install                        # 웹 + hub
uv sync --project server/engine    # Python 엔진 (Python 3.11 자동 설치)

# 4) 잘 깔렸는지 확인
npm run check
npm run smoke
```
Windows는 Node 22, Git, uv를 각 공식 사이트에서 설치하면 같은 명령으로 동작한다.

## 실행
```bash
npm run dev       # hub 실행
```
- PC: http://localhost:8080 (3D 뷰어)
- 폰: 터미널에 뜨는 QR 스캔 → `https://<PC IP>:8443/capture` (PC와 같은 와이파이)
  - 첫 접속 "안전하지 않음" 경고 → 고급 → 계속 방문
- 폰 없이 확인: 다른 터미널에서 `npm run fake` 또는 뷰어의 "데모 댄서"
- 엔진(Python) 연결 확인: `uv run --project server/engine touching-engine`

## 협업 규칙
- `main` 직접 수정 금지 → `feat/…` 브랜치 → PR → 상대방 리뷰 → 머지
- 작업 시작 전 `git pull`, PR 전 `npm run check && npm run smoke`
- 데이터 형식을 바꿀 때는 [`shared/schema/README.md`](shared/schema/README.md) 규칙을 따른다
- Claude Code는 저장소의 `CLAUDE.md`와 `.claude/settings.json`을 같이 읽는다. 팀 규칙을 바꾸려면 이 파일을 고쳐 PR로 올린다.
  개인 설정은 `.claude/settings.local.json`, `CLAUDE.local.md`에 둔다 (git 제외)

## 폴더
| 경로 | 내용 |
|---|---|
| `apps/web` | 폰 촬영 페이지 + 3D 뷰어 |
| `server/hub` | 실시간 중계 서버 (Node) |
| `server/engine` | 3D 엔진 (Python, uv) |
| `shared/schema` | 데이터 표준 포맷 |
| `ml` | 학습 (캡스톤 2) |
| `data` | 녹화·데이터셋 (git 제외) |
