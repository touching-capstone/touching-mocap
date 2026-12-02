# App — 노트북 앱 화면 · 원격 (주인 C)

강사·학생 화면, LiveKit(영상·음성·3D 관절), 앱 서버 연결, 교육 기능 UI.

## 경계
- 참조 가능: `Touching.Core`, `Touching.Engine`
- 본 씬 `Scenes/Desktop.unity`는 C만 수정. 다른 역할이 만든 프리팹을 여기에 배치하는 것도 C
- `Art/`(D가 만든 캐릭터·이미지)를 프로젝트에 넣는 것도 C

## 현재 결정
- 3D 관절 전송: LiveKit 데이터 패킷(손실 허용) + `Core.PoseCodec` 222바이트 (docs/decisions/0002)
- LiveKit Unity SDK: Package Manager git URL, **버전 태그 고정 = v2.1.1** (docs/decisions/0003). WebGL 미지원
- 개발 테스트: 로컬 `livekit-server --dev` + `server/dev/make_dev_token.py`, `Dev/LiveKitConnectionTest`(Sandbox_C). LiveKit 쓰는 앱은 `Application.runInBackground = true` 필요
- 입장권(토큰)은 앱 서버(`server/`)가 발급. **LiveKit API 키·시크릿을 앱에 넣지 않는다**
- 영상은 작은 창 → 360~480p (LiveKit 무료 한도는 데이터 50GB/월)

## 3D 보기는 B가 만들어 넘긴다 (11/12 변경, #121 · PR #122 · #69)
- **시점 돌리기(드래그 회전·확대), 멈춤·되감기·느리게, 가리키기(관절 고르기·표시)**는 B가 `Engine` 폴더에 **"3D 보기 프리팹"**으로 만든다. App에 따로 만들지 않는다
  - 1차 11/27: 캐릭터 + 시점 돌리기 + 자세 기록(최근 N초, 상대 자세도) · 마무리 12/4: 멈춤·되감기·느리게 조작 막대 + 가리키기
- **C가 하는 것**
  - 그 프리팹을 레슨 화면(`Desktop.unity`)에 배치하고, 받은 자세를 넣는다 (PoseCodec → 프리팹의 자세 넣기 함수)
  - **멈춤·가리키기 상태를 상대에게 보내고 받기 (LiveKit 데이터)**. 보내는 형식은 B와 정해 Core에 둔다 (#70). 프리팹이 내는 이벤트(고른 관절 등)를 받아 보내고, 받은 것을 프리팹에 넣는다
  - 레슨 화면의 나머지: 입장·상태 표시, 영상 작은 창, 버튼 배치 (D 와이어프레임 #67)

## 수업 기록 · 서버 연결 (결정 0023, 제안 — 12/3 B가 브랜치 `B-lesson-checkpoint`에 넣음, C 확인 전)
- `Lesson/LessonApi.cs` — 앱 서버의 로그인 · 방 · 수업 · 체크포인트 · 핀 · 연습 · 기록 파일 API를 부른다. 실패하면 null + `LastError`(서버가 준 한국어 이유)
- `Lesson/LessonSync.cs` — 무대의 `stage.Record`와 서버를 잇는다: `Begin(방 코드)` → 체크포인트 · 핀 · 연습이 생길 때마다 서버에 → `Finish()`(강사: 기록 파일 2개 올리고 수업 끝). 서버가 꺼져 있어도 수업은 된다
- `Lesson/LessonLiveKit.cs` — `stage`를 넣으면 토픽 `lesson`으로 레슨 신호(2판) · 핀을 주고받는다 (강사만 보낸다). **#197과 겹친다** — 화면 단추는 여기 없다
- **화면에서 부르는 곳은 아직 없다**: 로그인 화면이 없어서 `LessonRoomScreen`은 개발용 입장권을 쓴다

## 교육 기능 우선순위
- P0 (W5): 시점 돌리기, 멈춤·되감기·느리게, 강사가 관절 가리키기(상대 화면에도) — 기능은 B의 3D 보기 프리팹, 배치·상대에게 보내기는 C
- P1: 고스트 겹쳐 보기, 틀린 관절 색 표시
- P2: 시범 녹화·혼자 연습, 음악 박자, 리포트

## 주의
- 개발 테스트는 LiveKit 서버를 로컬에서 실행 (Cloud 한도 절약). 떨어진 곳끼리 테스트할 때만 Cloud
- 시연은 Windows PC: 방화벽 '개인 네트워크 허용', 우리 공유기 (README 시연 준비)
