# server — 앱 서버 (Spring Boot) · 주인 C

로그인, 레슨 방, LiveKit 입장권(토큰) 발급, 웹훅, 클립 저장.

- LiveKit API 키·시크릿은 **절대 커밋하지 않는다** → `application-local.yml` 또는 `.env` (git 제외됨)
- 프로젝트 생성: start.spring.io → 이 폴더에

## 로컬 LiveKit 서버 (개발용, 0원)
LiveKit Cloud 무료 한도를 아끼려고 개발 테스트는 내 노트북에서 서버를 직접 켠다.

1. 서버 받기: [LiveKit 릴리스](https://github.com/livekit/livekit/releases)에서 OS에 맞는 파일 (Windows: `livekit_<버전>_windows_amd64.zip`, Mac: `brew install livekit`). **저장소 밖**에 푼다 (실행 파일은 커밋하지 않음)
2. 켜기: `livekit-server --dev` → `ws://127.0.0.1:7880`, 키 `devkey` / 시크릿 `secret` (개발 모드 공개 값)
   - 기본은 이 컴퓨터 안에서만 접속 가능. 같은 공유기의 다른 기기와 붙을 때는 `livekit-server --dev --bind 0.0.0.0` (Windows 방화벽 '개인 네트워크 허용')
3. 토큰 만들기: `python server/dev/make_dev_token.py` → 방 `touching-dev`에 `instructor`, `student` 토큰 출력
   - Unity에서 LiveKit `TokenSourceComponentConfig`를 **Literal**로 두고 서버 주소·토큰을 붙여 넣는다
   - 확인: `curl "http://127.0.0.1:7880/rtc/validate?access_token=<토큰>"` → `success`

> 이 스크립트는 #34(앱 서버 토큰 발급 API) 전까지 쓰는 임시 도구다.
