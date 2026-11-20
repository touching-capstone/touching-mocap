# touching-mocap

캡스톤 팀 **터칭**: 폰 여러 대로 춤추는 사람의 3D 관절을 실시간으로 만들고, 원격의 강사 ⇄ 학생이
서로의 3D 캐릭터를 돌려 보며 춤을 가르치는 서비스. 영상이 아니라 **관절 좌표**를 보낸다.

## 파이프라인과 코어 기술 (전체 내용)
@docs/pipeline.md

## 구조 (2026-11-03 Unity 전환)
**Unity 프로젝트 하나(`unity/`)에서 앱 두 개를 빌드한다**: 폰 앱(`Phone` 씬, iOS/Android) · 노트북 앱(`Desktop` 씬, Mac/Windows).
앱 서버는 별도 Spring Boot(`server/`).

| 경로 | 내용 | 주인 |
|---|---|---|
| `unity/Assets/Touching/Core` | 공통 약속: 17관절, PoseFrame, PoseCodec. **UnityEngine 참조 금지**(asmdef noEngineReferences) | B |
| `unity/Assets/Touching/Phone` | 카메라(AR Foundation) → RTMW 2D → UDP 전송, QR, 시계 동기화 | A |
| `unity/Assets/Touching/Engine` | 수신 → 시간 맞추기 → 보정 → 삼각측량 → 17관절 + 손·발·손가락(0007) → 리타게팅 | B |
| `unity/Assets/Touching/App` | 노트북 앱 화면, LiveKit, 서버 연결, 교육 기능 UI | C |
| `unity/Assets/Touching/Editor` | 상단 `Touching` 메뉴 (처음 설정, 씬 열기, 빌드) | B |
| `server/` | Spring Boot: 로그인, 레슨 방, LiveKit 토큰, 클립 저장 | C |
| `tools/` | Python: 가짜 mocap 서버, 변환기 | B |
| `ml/` | 캡2 학습 (1~2대 → 3D) | A → B |
| `shared/schema` | 데이터 약속 문서 | B |
| `design/`, `research/` | Figma 링크·화면 목록 / 인터뷰·테스트 결과 | D / E |
| `legacy/` | 예전 웹 뼈대 (수정 금지) | |

asmdef 참조 방향: `Core ← Phone`, `Core ← Engine ← App`. 이 방향을 거스르는 참조를 추가하지 않는다.

## 작업 규칙
- `main`에 직접 커밋하지 않는다. 일(이슈) 하나 = 브랜치 하나, 이름은 `<이슈번호>-<역할>-<영어 짧은 이름>`(예: `27-A-rtmw-speed`, 한글 금지). 이슈에 연결해서 만든다(`gh issue develop`). 각자 PR까지 열고 → B가 리뷰 → 화·금에 머지.
- B는 코드 관리(리뷰·머지)와 금요일 통합 빌드(Mac 에디터 확인 → Windows 시연 PC 빌드 → A가 아이폰 빌드 → `weekly-MMDD` 태그)를 맡는다. 깨지면 원인 PR 주인에게 돌려보낸다.
- 각자 자기 폴더와 자기 `Sandbox_X` 씬만 수정한다. `Phone.unity`는 A, `Desktop.unity`는 C만 수정한다. 기능은 프리팹으로 넘긴다.
- `.meta` 파일은 항상 같이 커밋한다. Unity 에셋을 git 명령으로 옮기거나 지우지 말고 Unity 에디터에서 한다.
- `Core/`·`shared/schema`를 바꾸는 변경은 보내는 쪽·받는 쪽 코드를 같은 PR에서 함께 고치고, 형식이 바뀌면 `PoseCodec.Version`을 올린다.
- Core는 순수 C#으로 유지한다 (Unity 없이 테스트 가능해야 함).
- 결정한 기술을 바꿀 때는 `docs/pipeline.md`를 먼저 고치고 이유를 PR에 적는다.
- 실시간 경로는 지연이 중요하다. 프레임을 쌓아 두지 말고 밀리면 버린다.
- 폰 영상은 두 곳에만 쓴다: 입장 전 미리보기(폰 3대)와 영상통화 화면(정면 폰이 웹캠 대신, 결정 0009). 폰은 영상을 같은 와이파이의 내 노트북으로만 보내고, 상대에게는 노트북이 영상통화로 보낸다. 저장하지 않고 앱 서버로 보내지 않는다. 엔진과 상대에게 가는 동작 데이터는 관절 좌표만. 참가자 데이터는 `data/`(git 제외)에만 둔다.
- 모델 가중치·녹화·비밀 키(LiveKit API 키 등)는 커밋하지 않는다.
- 사용자에게 보이는 문구는 한국어.

## 일정 (README '일정' 참고)
- 역할: **A 범관(폰 앱) · B 현수(엔진·코드 관리) · C 민채(노트북 앱·서버)** · D 민지(디자인·전시) · E 예찬(리서치·운영)
- 역할별 주차 계획과 서로 주고받을 것: `docs/PLAN.md`. 이번 주 할 일과 남에게 넘길 것(마감)을 여기서 확인한다.
- **12/4(금) 기능 마감: 모든 기능이 돌아가야 한다.** 12/5~12/11은 다듬기: 버그 수정 · 최적화 · 발열 + 12/4 회의에서 고른 "인터뷰 추가 기능"만. 사용자가 이 기간에 그 밖의 새 기능을 요청하면 이 규칙을 알려 주고, 버그 수정이거나 고른 추가 기능인지 확인한다.
- **12/11(금) 개발 끝.** 12/14~12/17은 전시 준비만(리허설 · 전시 빌드 확정 `exhibit-1215` · 설치): 전시를 막는 버그만 고친다. **12/18 전시** (11/20 수정, 결정 0014).
- LiveKit 유료 플랜은 12/1까지: 서로 다른 장소 원격 시험은 11/30까지. 12월에는 같은 와이파이의 직접 띄운 서버로 시험하고 클라우드 사용량은 시연용으로 아낀다.

## Claude끼리 맞추는 법 (각자의 Claude는 서로의 대화를 모른다)
- 내 역할은 환경 변수 `TOUCHING_ROLE` (A~E). 시작 알림 훅이 알려 준다. 없으면 사용자에게 설정을 안내한다.
- 작업 시작은 `/start`, 마무리는 `/handoff`. 사용자가 부르지 않아도 큰 작업을 시작·끝낼 때 권한다.
- **공유해야 할 것은 파일로 남긴다**: 진행 상황 → `docs/STATUS.md`(내 칸만), 형식·알고리즘·기준값 결정 → `docs/decisions/`, 다른 역할 요청 → GitHub 이슈(`role:X`).
- 남의 폴더는 직접 고치지 않는다 (훅이 막음). 필요한 변경을 정리해 이슈로 요청한다.
- 다른 역할의 현재 결정은 그 폴더의 `CLAUDE.md`와 `docs/decisions/`를 근거로 한다. 추측하지 않는다.
- `unity/Packages/`, `unity/ProjectSettings/` 변경은 모두에게 영향 → 사용자 확인 후, PR에 이유를 적는다.

## 참고
- 컴퓨터: A는 Mac(아이폰 빌드), 시연 PC는 Windows. 팀은 Mac·Windows 혼합 → 설치는 `docs/INSTALL.md`.
- Unity 버전: `unity/ProjectSettings/ProjectVersion.txt` (Unity 6.3 LTS, 6000.3.27f2). 모두 같은 버전을 쓴다.
- MediaPipe 단안 프로토타입(비교 기준선): git 태그 `prototype-mediapipe`
