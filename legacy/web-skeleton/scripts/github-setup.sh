#!/usr/bin/env bash
# GitHub 라벨 · 마일스톤 · 이슈를 docs/roadmap.md 구성대로 만든다.
# 여러 번 실행해도 이미 있는 것은 건너뛴다.
#   bash scripts/github-setup.sh            실제 생성 (gh 로그인 필요)
#   DRY_RUN=1 bash scripts/github-setup.sh  만들 목록만 출력
set -euo pipefail
cd "$(dirname "$0")/.."
DRY="${DRY_RUN:-0}"

if [ "$DRY" != "1" ]; then
  command -v gh >/dev/null || { echo "✗ gh가 없습니다: brew install gh && gh auth login"; exit 1; }
  gh auth status >/dev/null 2>&1 || { echo "✗ gh 로그인이 필요합니다: gh auth login"; exit 1; }
  EXISTING_MS="$(gh api 'repos/{owner}/{repo}/milestones?state=all&per_page=100' --jq '.[].title')"
  EXISTING_ISSUES="$(gh issue list --state all --limit 500 --json title --jq '.[].title')"
else
  EXISTING_MS=""
  EXISTING_ISSUES=""
fi

run() { if [ "$DRY" = "1" ]; then echo "  (dry) $*" | cut -c1-140; else "$@"; fi; }

label() { # name color description
  run gh label create "$1" --color "$2" --description "$3" --force >/dev/null
  echo "· 라벨 $1"
}

milestone() { # title description
  if printf '%s\n' "$EXISTING_MS" | grep -Fxq "$1"; then echo "· 마일스톤 있음: $1"; return; fi
  run gh api 'repos/{owner}/{repo}/milestones' -f title="$1" -f description="$2" >/dev/null
  echo "+ 마일스톤 $1"
}

issue() { # title milestone labels  (본문은 stdin)
  local body
  body="$(cat)"
  if printf '%s\n' "$EXISTING_ISSUES" | grep -Fxq "$1"; then echo "· 이슈 있음: $1"; return; fi
  run gh issue create --title "$1" --milestone "$2" --label "$3" --body "$body" >/dev/null
  echo "+ 이슈 $1"
}

echo "── 라벨"
label "core:1-mocap"    "5319e7" "코어 1: 일반 기기 기반 실시간 다시점 모션캡처"
label "core:2-light3d"  "1d76db" "코어 2: 적은 카메라로 안 보이는 부분까지 추정"
label "core:3-coaching" "0e8a16" "코어 3: 쌍방향 3D 코칭"
label "area:capture"    "c5def5" "apps/capture"
label "area:viewer"     "c5def5" "apps/viewer"
label "area:hub"        "c5def5" "server/hub"
label "area:engine"     "c5def5" "server/engine"
label "area:ml"         "c5def5" "ml"
label "area:schema"     "fbca04" "shared/schema — 바꾸면 양쪽 리뷰 필수"
label "area:docs"       "c5def5" "docs"
label "role:A"          "f9d0c4" "실시간 시스템 담당"
label "role:B"          "d4c5f9" "비전·AI 담당"
label "type:spike"      "ededed" "조사·검증 후 결정 기록"
label "type:feature"    "a2eeef" "기능 구현"
label "type:data"       "bfd4f2" "데이터 수집·가공"

echo "── 마일스톤"
milestone "C1-0 데이터 계약"          "shared/schema v1: Frame2D · CameraInfo · Pose3D"
milestone "C1-1 2D 추출 (RTMW)"       "RTMW 실행 위치 결정 + 촬영 페이지에서 2D 관절 전송"
milestone "C1-2 다시점 동기화 & 녹화" "hub 중계 · 서버 시계 동기화 · 공통 시간축 보간 · 표준 포맷 녹화"
milestone "C1-3 실시간 3D 복원"       "캘리브레이션 + 삼각측량 → 뷰어에 아바타 1개"
milestone "C1-4 보정 & 리타게팅"      "제약 최적화 · 관절 회전값 · 캐릭터 리타게팅"
milestone "C1-5 쌍방향 레슨"          "강사·학생 방 · 서로의 3D 보기 · 영상통화"
milestone "C1-6 데이터 수집"          "수집 프로토콜 · 초보 참가자 촬영 · 오프라인 정답 다듬기"
milestone "C1-7 측정 & 시연"          "MPJPE · 동기화 오차 · 지연 측정, 시연 준비"
milestone "C2-1 경량 3D 모델"         "3대 정답으로 학습 → 2대 보장 / 1대 도전, 불확실성 출력"
milestone "C2-2 확인 불가 표시"       "관절별 불확실성 → 화면 표시"
milestone "C2-3 고스트 비교"          "박자 정렬 + 관절 각도 비교 → 맞음/틀림/확인 불가"

echo "── 이슈"
issue "[C1-0] 데이터 계약 v1 확정 (Frame2D · CameraInfo · Pose3D)" "C1-0 데이터 계약" "area:schema,role:A,role:B,core:1-mocap" <<'EOF'
`shared/schema/README.md` 초안을 같이 검토해 v1을 확정한다.

**완료 기준**
- [ ] 시간(서버 시계 ms) · 좌표계 · 관절 세트(133) 규칙 합의
- [ ] Frame2D · CameraInfo · Pose3D를 JSON Schema 파일로 작성
- [ ] A, B 모두 리뷰 후 머지
EOF

issue "[C1-1] RTMW 실행 위치 검증: 폰 브라우저 vs 노트북" "C1-1 2D 추출 (RTMW)" "area:capture,role:B,type:spike,core:1-mocap" <<'EOF'
RTMW를 ① 폰 브라우저(ONNX/WebGPU 등)에서 돌릴지 ② 노트북(rtmlib)에서 돌릴지 정한다.

**완료 기준**
- [ ] 아이폰·안드로이드에서 fps · 추론 지연 · 발열 측정
- [ ] 노트북에서 3대 동시 처리 시 fps · 지연 측정
- [ ] 결정과 근거를 `docs/pipeline.md`에 기록
EOF

issue "[C1-1] 촬영 페이지: 카메라 → 2D 관절 → hub 전송" "C1-1 2D 추출 (RTMW)" "area:capture,role:A,role:B,type:feature,core:1-mocap" <<'EOF'
`apps/capture/README.md` 참고.

**완료 기준**
- [ ] 폰에서 HTTPS로 카메라 접근 (iOS · Android)
- [ ] RTMW 2D 관절을 서버 시계 타임스탬프와 함께 Frame2D로 전송
- [ ] 영상은 기기 밖으로 보내지 않음
EOF

issue "[C1-2] hub: 실시간 중계 + 서버 시계 동기화" "C1-2 다시점 동기화 & 녹화" "area:hub,role:A,type:feature,core:1-mocap" <<'EOF'
`server/hub/README.md` 참고. 프로토타입 코드는 태그 `prototype-mediapipe`에 있음.

**완료 기준**
- [ ] 기기별 시계 오프셋 추정 (NTP 방식, 최소 RTT)
- [ ] capture → engine, engine → viewer 중계
- [ ] 밀리는 프레임은 버려서 지연이 쌓이지 않음
EOF

issue "[C1-2] 공통 시간축 보간 버퍼 (30/60Hz)" "C1-2 다시점 동기화 & 녹화" "area:engine,role:B,type:feature,core:1-mocap" <<'EOF'
**완료 기준**
- [ ] 여러 카메라의 Frame2D를 같은 시각 격자로 보간
- [ ] 보간으로 채운 관절 표시
- [ ] 버퍼 지연(ms)과 정확도 트레이드오프 기록
EOF

issue "[C1-2] 동기화 오차 측정 (손뼉 · 점프 착지)" "C1-2 다시점 동기화 & 녹화" "area:engine,role:A,role:B,type:spike,core:1-mocap" <<'EOF'
**완료 기준**
- [ ] 같은 순간(손뼉·착지)이 카메라별로 찍힌 시각 차이를 측정하는 방법 정리
- [ ] 3대 동기화 오차 ms 수치 확보 (목표: 1프레임 33ms 이내)
EOF

issue "[C1-2] 표준 포맷 녹화" "C1-2 다시점 동기화 & 녹화" "area:hub,role:A,type:data,core:1-mocap" <<'EOF'
**완료 기준**
- [ ] 원본 Frame2D + CameraInfo + Pose3D를 schema 형식으로 `data/`에 저장
- [ ] 저장본으로 재생·재계산 가능 (캡2 학습 데이터로 이어짐)
EOF

issue "[C1-3] 캘리브레이션: 정지 자세로 카메라 위치 계산" "C1-3 실시간 3D 복원" "area:engine,role:B,type:feature,core:1-mocap" <<'EOF'
**완료 기준**
- [ ] 시작 시 3초 정지 자세로 카메라 간 회전·이동 추정 → CameraInfo
- [ ] 기종별 렌즈 정보(화각·왜곡) 처리
- [ ] 재투영 오차 기록
EOF

issue "[C1-3] 실시간 삼각측량 (RapidPoseTriangulation 검토)" "C1-3 실시간 3D 복원" "area:engine,role:B,type:feature,core:1-mocap" <<'EOF'
**완료 기준**
- [ ] 라이선스 확인
- [ ] 3대 Frame2D → Pose3D 실시간 출력
- [ ] 한쪽 시점이 틀린 관절 걸러내기
EOF

issue "[C1-3] 뷰어: Pose3D 아바타 실시간 표시 + 각도 회전" "C1-3 실시간 3D 복원" "area:viewer,role:A,type:feature,core:3-coaching" <<'EOF'
`apps/viewer/README.md` 참고.

**완료 기준**
- [ ] engine이 보낸 Pose3D로 아바타 1개가 실시간으로 움직임
- [ ] 마우스·터치로 원하는 각도로 돌려 보기
EOF

issue "[C1-3] 1대 vs 3대 안정성 비교" "C1-3 실시간 3D 복원" "area:engine,role:B,type:spike,core:1-mocap" <<'EOF'
**완료 기준**
- [ ] 같은 동작에서 1대(단안) vs 3대(삼각측량)의 뼈 길이 흔들림 · 오차 비교
- [ ] 결과 그래프와 수치를 이슈에 첨부
EOF

issue "[C1-4] 제약 최적화: 뼈 길이 · 관절 범위 · 매끄러움" "C1-4 보정 & 리타게팅" "area:engine,role:B,type:feature,core:1-mocap" <<'EOF'
**완료 기준**
- [ ] 시작 시 뼈 길이 측정 후 고정
- [ ] 관절 가동 범위 위반(예: 무릎 역꺾임) 제거
- [ ] 실시간 유지 (프레임당 계산 시간 기록)
EOF

issue "[C1-4] 관절 회전값 계산 + 캐릭터 리타게팅" "C1-4 보정 & 리타게팅" "area:engine,area:viewer,role:A,role:B,type:feature,core:1-mocap" <<'EOF'
**완료 기준**
- [ ] 관절 위치 → 관절 회전값(쿼터니언), Pose3D `rot` 필드
- [ ] 체형이 다른 캐릭터 리그에 자연스럽게 적용
EOF

issue "[C1-5] 강사·학생 방 + 서로의 3D 보기" "C1-5 쌍방향 레슨" "area:hub,area:viewer,role:A,type:feature,core:3-coaching" <<'EOF'
**완료 기준**
- [ ] 방 단위로 강사·학생 연결
- [ ] 강사는 학생 3D를, 학생은 강사 3D를 각도를 돌려 가며 확인
EOF

issue "[C1-5] 영상통화 연동 (LiveKit 등)" "C1-5 쌍방향 레슨" "area:viewer,role:A,type:feature,core:3-coaching" <<'EOF'
**완료 기준**
- [ ] 기존 서비스(LiveKit 등) 선택 근거 기록
- [ ] 3D 화면과 영상통화를 한 화면에서 사용
EOF

issue "[C1-5] 강사 다카메라 촬영 환경" "C1-5 쌍방향 레슨" "area:capture,area:engine,role:A,role:B,type:feature,core:1-mocap" <<'EOF'
**완료 기준**
- [ ] 강사 쪽 카메라 N대 연결 · 캘리브레이션 · 3D 생성
- [ ] 강사 3D가 학생 화면으로 전달
EOF

issue "[C1-6] 데이터 수집 프로토콜 (참가자 · 틀린 동작 목록 · 동의서)" "C1-6 데이터 수집" "area:docs,role:A,role:B,type:data,core:2-light3d" <<'EOF'
**완료 기준**
- [ ] 참가자 수 · 안무 · 촬영 시간 계획
- [ ] 일부러 틀릴 동작 목록 (팔 방향 · 골반 각도 · 발 방향 · 박자)
- [ ] 촬영 동의서, 저장 범위(좌표만 / 영상 포함) 결정
- [ ] 학생 리그 정면·측면 위치를 캡2 입력 위치와 동일하게 고정
EOF

issue "[C1-6] 오프라인 정답 다듬기 (Pose2Sim · Sapiens 검토)" "C1-6 데이터 수집" "area:ml,role:B,type:spike,core:2-light3d" <<'EOF'
**완료 기준**
- [ ] 녹화본을 오프라인으로 다시 계산해 정답 품질 향상
- [ ] 실시간 결과 대비 개선 수치 기록
- [ ] 라이선스(Sapiens CC-BY-NC 등) 확인
EOF

issue "[C1-7] 측정 리포트: MPJPE · 동기화 오차 · 전체 지연" "C1-7 측정 & 시연" "area:docs,role:A,role:B,type:spike,core:1-mocap" <<'EOF'
**완료 기준**
- [ ] 공개 데이터(AIST++ 등) 또는 기준 장비 대비 MPJPE
- [ ] 동기화 오차 · 전체 지연(동작 → 상대 화면, 목표 150ms 이내)
- [ ] 발표용 표·그래프
EOF

issue "[C1-7] 시연 시나리오 + 리허설" "C1-7 측정 & 시연" "area:docs,role:A,role:B,core:3-coaching" <<'EOF'
**완료 기준**
- [ ] 강사 ⇄ 학생 쌍방향 시연 흐름 작성
- [ ] 실제 장비로 리허설 2회 이상
EOF

issue "[C2-1] lifting 모델 학습 (3대 정답 → 2대 보장 / 1대 도전)" "C2-1 경량 3D 모델" "area:ml,role:B,type:feature,core:2-light3d" <<'EOF'
`ml/README.md` 참고.

**완료 기준**
- [ ] 사전학습(공개·강사 데이터) → 학생 데이터 미세조정
- [ ] 측면 카메라 무작위 제거 학습으로 2대·1대 겸용
- [ ] 학습에 안 쓴 사람·안무로 평가, 카메라 수별 오차 그래프
EOF

issue "[C2-2] 불확실성 → '확인 불가' 표시" "C2-2 확인 불가 표시" "area:engine,area:viewer,role:A,role:B,type:feature,core:2-light3d" <<'EOF'
**완료 기준**
- [ ] 관절별 불확실성을 Pose3D `conf`로 전달
- [ ] 화면에서 확인 불가 관절 표시
EOF

issue "[C2-3] 고스트 비교: 박자 정렬 + 관절 각도" "C2-3 고스트 비교" "area:engine,area:viewer,role:A,role:B,type:feature,core:3-coaching" <<'EOF'
**완료 기준**
- [ ] 학생 동작을 강사 동작과 박자 정렬
- [ ] 체형 차이를 없앤 관절 각도 비교 → 맞음 / 틀림 / 확인 불가
- [ ] 일부러 틀린 동작 테스트 세트에서 검출률 측정
EOF

echo
echo "✓ GitHub 세팅 완료"
