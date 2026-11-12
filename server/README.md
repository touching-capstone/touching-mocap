# server — 앱 서버 (Spring Boot) · 주인 C

로그인, 레슨 방, LiveKit 입장권(토큰) 발급, 웹훅, 클립 저장.

- LiveKit API 키·시크릿은 **절대 커밋하지 않는다** → `application-local.yml` 또는 `.env` (git 제외됨)
- 프로젝트: Spring Boot 4.1.2 · Java 17 · Gradle (start.spring.io로 생성, 11/12)

## 앱 서버 켜기
1. Java 17 이상이 필요하다. 따로 설치하지 않았으면 Unity에 들어 있는 것을 쓴다
   - Windows (PowerShell): `$env:JAVA_HOME = 'C:\Program Files\Unity\Hub\Editor\6000.3.27f2\Editor\Data\PlaybackEngines\AndroidPlayer\OpenJDK'`
   - Mac: `export JAVA_HOME="/Applications/Unity/Hub/Editor/6000.3.27f2/PlaybackEngines/AndroidPlayer/OpenJDK"` (경로는 설치 위치에 따라 다름)
2. 저장소 맨 위 폴더에서 `.\server\gradlew.bat -p server bootRun` (Mac: `./server/gradlew -p server bootRun`)
   - 처음에는 Gradle·라이브러리를 받느라 1~2분. `Started TouchingServerApplication`이 보이면 준비 완료
   - 끄기: `Ctrl+C`
3. 확인: 브라우저에서 `http://127.0.0.1:8080/actuator/health` → `{"status":"UP"}`
4. 테스트만: `.\server\gradlew.bat -p server test`

### API
| 요청 | 하는 일 |
|---|---|
| `POST /api/livekit/token` `{"room":"touching-dev","identity":"instructor"}` | LiveKit 입장권 발급 → `{"serverUrl","token","room","identity"}`. 이름은 영문·숫자·`-`·`_` 1~64자 (아니면 400) |
| `GET /actuator/health` | 서버가 살아 있는지 |

- `serverUrl`은 앱이 이 서버에 접속한 주소 + `:7880` (LiveKit을 같은 노트북에서 켤 때). 다르면 `application-local.yml`의 `livekit.public-url`
- 키·시크릿 기본값은 로컬 개발 서버의 공개 값(`devkey`/`secret`). 진짜 키는 `application-local.example.yml`을 복사한 `application-local.yml`(git 제외)이나 환경 변수 `LIVEKIT_API_KEY`·`LIVEKIT_API_SECRET`로만
- 지금은 같은 Wi-Fi 안 누구나 토큰을 받을 수 있다 (개발·전시용). 로그인(#48)이 생기면 로그인한 사람만
- Unity: Sandbox_C 연결 테스트 화면 오른쪽 아래 "앱 서버에서 토큰 받기" 패널

## 로컬 LiveKit 서버 (개발용, 0원)
LiveKit Cloud 무료 한도를 아끼려고 개발 테스트는 내 노트북에서 서버를 직접 켠다.

1. 서버 받기: [LiveKit 릴리스](https://github.com/livekit/livekit/releases)에서 OS에 맞는 파일 (Windows: `livekit_<버전>_windows_amd64.zip`, Mac: `brew install livekit`). **저장소 밖**에 푼다 (실행 파일은 커밋하지 않음)
2. 켜기: `livekit-server --dev` → `ws://127.0.0.1:7880`, 키 `devkey` / 시크릿 `secret` (개발 모드 공개 값)
   - 기본은 이 컴퓨터 안에서만 접속 가능. 같은 공유기의 다른 기기와 붙을 때는 `livekit-server --dev --bind 0.0.0.0` (Windows 방화벽 '개인 네트워크 허용')
3. 토큰 만들기: `python server/dev/make_dev_token.py` → 방 `touching-dev`에 `instructor`, `student` 토큰 출력
   - Unity에서 LiveKit `TokenSourceComponentConfig`를 **Literal**로 두고 서버 주소·토큰을 붙여 넣는다
   - 확인: `curl "http://127.0.0.1:7880/rtc/validate?access_token=<토큰>"` → `success`

> 이 스크립트는 #34(앱 서버 토큰 발급 API) 전까지 쓰는 임시 도구다.
