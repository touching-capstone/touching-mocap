# App (노트북 앱 화면) — 주인 C

강사·학생이 보는 화면, LiveKit(영상·음성·3D 관절), 앱 서버 연결, 교육 기능 UI.

교육 기능 우선순위
- P0: 3D 시점 돌리기, 멈춤·되감기·느리게, 강사 표시(가리키기)
- P1: 고스트 겹쳐 보기, 틀린 관절 색 표시
- P2: 시범 녹화·혼자 연습, 음악 박자, 리포트

참조 가능: `Touching.Core`, `Touching.Engine`
네임스페이스: `Touching.App`
LiveKit Unity SDK: Package Manager → + → Add package from git URL → `https://github.com/livekit/client-sdk-unity.git#<버전 태그>` (버전 고정)
