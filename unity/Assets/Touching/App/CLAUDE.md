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

## 교육 기능 우선순위
- P0 (W5): 시점 돌리기, 멈춤·되감기·느리게, 강사가 관절 가리키기(상대 화면에도)
- P1: 고스트 겹쳐 보기, 틀린 관절 색 표시
- P2: 시범 녹화·혼자 연습, 음악 박자, 리포트

## 주의
- 개발 테스트는 LiveKit 서버를 로컬에서 실행 (Cloud 한도 절약). 떨어진 곳끼리 테스트할 때만 Cloud
- 시연은 Windows PC: 방화벽 '개인 네트워크 허용', 우리 공유기 (README 시연 준비)
