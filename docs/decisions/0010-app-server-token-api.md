# 0010. 앱 서버: Spring Boot 4 + LiveKit Java SDK로 토큰 발급, Unity는 HttpClient로 받는다

- 날짜: 2026-11-12
- 역할: C
- 상태: 확정 (#34, PR #112)

## 무엇을 정했나
- **앱 서버 기술:** Spring Boot **4.1.2** · Java **17** · Gradle(wrapper 9.8.2). `server/`에 start.spring.io로 생성
- **토큰 만들기:** LiveKit 공식 Java SDK `io.livekit:livekit-server:0.10.0`의 `AccessToken`
- **API:** `POST /api/livekit/token` `{"room","identity"}` → `{"serverUrl","token","room","identity"}`
  - 권한: 방 입장 + 그 방 + 영상·음성 보내기/받기 + **데이터 보내기(3D 관절)**. 유효 6시간
  - 이름: 영문·숫자·`-`·`_` 1~64자 (아니면 400)
  - `serverUrl` = 앱이 앱 서버에 접속한 주소 + `:7880` (LiveKit을 앱 서버와 같은 노트북에서 켜는 개발·전시 구성). 다르면 `livekit.public-url`
- **비밀 값:** 기본은 로컬 dev 서버 공개 값(`devkey`/`secret`). 진짜 키는 `server/application-local.yml`(git 제외)·환경 변수 `LIVEKIT_API_KEY`·`LIVEKIT_API_SECRET`로만
- **Unity가 서버에 요청하는 방법:** `UnityWebRequest`가 아니라 C# **`System.Net.Http.HttpClient`**
- **Java 설치:** 따로 설치하지 않았으면 Unity 안드로이드 모듈의 OpenJDK 17(Temurin)을 `JAVA_HOME`으로 쓴다 (`server/README.md`)

## 왜 (다른 선택지와 비교)
- **Spring Boot 4.1.2:** start.spring.io의 현재 기본(안정) 버전. 3.x보다 지원 기간이 길고, 12월 전시까지 바꿀 이유가 없다. Java 17은 Unity에 이미 들어 있어 팀원이 JDK를 따로 받지 않아도 된다
- **LiveKit 공식 SDK vs JWT 직접 만들기:** 개발용 `make_dev_token.py`는 표준 라이브러리로 직접 만들었지만, 서버는 권한 이름·형식이 바뀌어도 SDK가 따라가는 쪽이 안전하다
- **serverUrl을 요청 주소로 만들기:** 전시장에서 Wi-Fi·IP가 바뀌어도 설정을 고치지 않아도 된다 (11/6·11/12에 Wi-Fi가 바뀌어 주소를 여러 번 고쳤음)
- **HttpClient:** 프로젝트 설정 `insecureHttpOption = 0`(http 금지)이라 `UnityWebRequest`로는 `http://`인 앱 서버에 요청할 수 없다. 설정을 바꾸면 팀 전체(폰 앱 포함)에 영향 → 노트북 앱(Windows·Mac)에서는 HttpClient로 충분해 설정을 그대로 둔다
- **누구나 토큰을 받을 수 있음:** 같은 Wi-Fi 안 개발·전시용으로 지금은 허용. 로그인(#48)이 생기면 로그인한 사람만 받게 바꾼다

## 영향 (누가 무엇을 바꿔야 하나)
- C: 노트북 앱(Desktop)의 입장 흐름이 이 API를 쓴다. 로그인·레슨 방(#48)은 이 서버에 붙인다
- 모두: 앱 서버를 켜려면 `server/README.md` "앱 서버 켜기". 처음 실행 때 Gradle·라이브러리 다운로드(1~2분)
- 폰 앱(A)이 나중에 앱 서버에 http로 요청할 일이 생기면 `insecureHttpOption`을 팀에서 다시 정한다
