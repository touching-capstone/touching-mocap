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

### 로그인 · 레슨 방 (#48, 결정 0022)
로그인하면 받는 **출입증(token)**을 다음 요청마다 `Authorization: Bearer <출입증>`으로 보낸다. 실패하면 응답 `message`에 한국어 이유.

| 요청 | 하는 일 |
|---|---|
| `POST /api/auth/signup` `{"username","password"}` | 가입 → 201. 아이디 영문 소문자·숫자·`_` 3~20자, 비밀번호 8~64자 (400) · 이미 있는 아이디 (409) |
| `POST /api/auth/login` `{"username","password"}` | 로그인 → `{"token","username","expiresAt"}` (30일 유지). 틀리면 401 |
| `GET /api/auth/me` | 지금 로그인한 아이디 (출입증 확인용) |
| `POST /api/auth/logout` | 이 출입증 끝내기 → 204 |
| `POST /api/auth/social` `{"provider","token","role","name"}` | 소셜 로그인 (#238) → login과 같은 답. `provider` = `apple` · `google` · `kakao`, `token` = 애플 identityToken · 구글 id_token · 카카오 access_token. 처음이면 계정을 만든다 (아이디 자동 예: `kakao_3f9a1c07b2e4`, `role`은 처음에만). 틀린 증표 401 · 서버에 그 회사 설정 없음 503 |
| `POST /api/rooms` | 레슨 방 만들기 → `{"code":"482913"}` (6자리) |
| `GET /api/rooms/mine` | 내가 만든 방 (최근 순) |
| `POST /api/rooms/{code}/join` `{"displayName":"민채"}` | 입장 → `{"serverUrl","token","room","code","identity","displayName","role"}`. 방을 만든 계정이면 `role`=`instructor`, 아니면 `student`. 없는 방 404 |

- 계정·방은 `server/data/` (H2 파일 DB, git 제외). **지우면 계정이 모두 사라진다**
- 한 계정으로 노트북 여러 대가 동시에 로그인해도 된다 (전시: 강사용·학생용 계정을 미리 로그인)
- 8080을 다른 프로그램이 쓰고 있으면: `.\server\gradlew.bat -p server bootRun --args=--server.port=8081`

- `serverUrl`은 앱이 이 서버에 접속한 주소 + `:7880` (LiveKit을 같은 노트북에서 켤 때). 다르면 `application-local.yml`의 `livekit.public-url`
- 키·시크릿 기본값은 로컬 개발 서버의 공개 값(`devkey`/`secret`). 진짜 키는 `application-local.example.yml`을 복사한 `application-local.yml`(git 제외)이나 환경 변수 `LIVEKIT_API_KEY`·`LIVEKIT_API_SECRET`로만
- `/api/livekit/token`은 로그인 없이 누구나 받는 **개발용**(Sandbox_C 시험). 실제 앱 흐름은 아래 "로그인 · 레슨 방"의 입장
- Unity: Sandbox_C 연결 테스트 화면 오른쪽 아래 "앱 서버에서 토큰 받기" 패널

### 수업 · 수업 기록 · 체크포인트 · 핀 · 연습 (결정 0023, 제안)
모두 로그인 필요. 강사 = 그 방을 만든 계정, 수강생 = 방 코드로 "지금 수업"을 물어본 계정. 코드는 `src/main/java/.../lesson/`.

| 주소 | 하는 일 |
|---|---|
| `POST /api/rooms/{code}/lessons` `{"title":"후렴"}` | 수업 시작 → 201 `{"id","roomCode","title","role","startedAt","endedAt"}`. 강사만 (403). 안 끝난 수업이 있으면 끝내고 새로 시작 |
| `GET /api/rooms/{code}/lessons/current` | 그 방에서 지금 하는 수업 (없으면 404). 부른 계정은 수강생으로 남는다 → 수업 뒤에도 기록을 볼 수 있다 |
| `POST /api/lessons/{id}/end` | 수업 끝 (강사만) |
| `GET /api/lessons` | 내가 가르쳤거나 들은 수업 (최근 순) |
| `GET /api/lessons/{id}` | 수업 + 기록 목록 + 체크포인트(핀 · 내 연습 포함). 강사 · 수강생만 (403) |
| `PUT /api/lessons/{id}/recordings/{who}` 본문 = 파일 바이트 (`application/octet-stream`) | 수업 기록 올리기. `who` = `teacher` \| `student`. 강사만. 형식(TPL1)이 아니거나 잘렸으면 400, 너무 크면 413 |
| `GET /api/lessons/{id}/recordings/{who}` | 수업 기록 받기 (강사 · 수강생) |
| `PUT /api/lessons/{id}/checkpoints/{number}` `{"startSec":12.5,"endSec":20}` | 체크포인트 남기기 · 고치기 (강사만). 시각 = 수업 시작부터 몇 초 |
| `DELETE /api/lessons/{id}/checkpoints/{number}` | 체크포인트 지우기 (핀 · 연습 결과도 같이) |
| `PUT /api/lessons/{id}/checkpoints/{number}/pins` `{"atSec":1.2,"joints":[7],"xyz":[x,y,z]}` | 핀 남기기 (강사만). 같은 순간(±0.05초)이면 고친다. `joints` = 관절 번호 0~16, `xyz` = 관절마다 세 값(미터) |
| `DELETE /api/lessons/{id}/checkpoints/{number}/pins?atSec=1.2` | 그 순간의 핀 지우기 |
| `PUT /api/lessons/{id}/checkpoints/{number}/practice` `{"fromSec":0,"toSec":8,"loops":3,"cleanLoops":1}` | 내 연습 결과 (바퀴 수는 쌓인다). `cleanLoops` = 다른 곳 없이 돈 바퀴 → 1 이상이면 `passedAt`이 찍힌다 |

- **수업 기록은 관절 좌표 파일이다 (영상 아님).** 파일은 DB가 아니라 `touching.lesson.dir`(기본 `server/data/lessons/<수업 번호>/teacher.tpl · student.tpl`, git 제외)에 둔다. 1시간 = 약 30~60MB, 파일 하나 최대 `touching.lesson.max-recording-mb`(기본 200)
- **두 파일 모두 강사 노트북이 올린다**: 강사 노트북의 수업 시계로 적힌 파일이라 체크포인트 시각과 맞는다 (수강생 노트북의 시계는 수업을 시작한 순간이 달라서 안 맞는다)
- 표: `lesson` · `lesson_member` · `motion_recording` · `lesson_checkpoint` · `lesson_pin` · `practice` (서버가 켜질 때 자동으로 생긴다)
- 아직 없음: 기록 지우기 · 보관 기간 · 동의 기록 (결정 0023 남은 질문), 홈 화면용 표(프로필 · 계획 · 노트)

## Railway에 올린 서버 (다른 노트북·전시용, 결정 0024)
- 주소: 저장소에 적지 않는다 (팀 안에서만 공유). 앱은 `unity/Assets/Resources/weiv_server.txt`(git 제외, 주소 한 줄)에서 읽는다 (#252)
- 살아 있는지 확인: 위 주소 + `/actuator/health` → `{"status":"UP"}`
- 이 서버가 주는 LiveKit은 LiveKit Cloud(WEIV_01)다
- 노트북 앱 로그인 화면의 서버 주소에 이 주소를 넣는다
- LiveKit 키·시크릿은 Railway 화면의 Variables(환경 변수)에만 넣는다. 채팅·git에 붙여 넣지 않는다
- 소셜 로그인(#238) 설정도 Variables에 넣는다 (비밀 키 아님, 앱 이름표). 비어 있는 회사는 "설정이 아직 없어요"(503)로 거절
  - `APPLE_BUNDLE_IDS` — 기본 `com.touching.app` (따로 안 넣어도 애플은 된다)
  - `GOOGLE_CLIENT_IDS` — 구글 OAuth 클라이언트 ID (iOS용, 노트북용을 쉼표로)
  - `KAKAO_APP_ID` — Kakao Developers 앱 번호 (숫자)
- 인터넷이 안 되면: 노트북에서 서버(8081)와 로컬 LiveKit을 켜고 같은 와이파이로 쓴다 (위 "앱 서버 켜기", 아래 "로컬 LiveKit 서버")

## 로컬 LiveKit 서버 (개발용, 0원)
LiveKit Cloud 무료 한도를 아끼려고 개발 테스트는 내 노트북에서 서버를 직접 켠다.

1. 서버 받기 (한 번만): [LiveKit 릴리스](https://github.com/livekit/livekit/releases)에서 OS에 맞는 파일 (Windows: `livekit_<버전>_windows_amd64.zip`을 `%USERPROFILE%\tools\livekit\`에 풀기, Mac: `brew install livekit`). **저장소 밖**에 둔다 (실행 파일은 커밋하지 않음)
2. **켜기 (한 줄):** 저장소 맨 위 폴더의 터미널에서
   ```
   python server/dev/start_livekit.py
   ```
   - 내 Wi-Fi 주소를 찾아 **서버 주소와 토큰(instructor, student)을 먼저 보여 주고** 서버를 켠다. 같은 Wi-Fi의 다른 노트북도 접속 가능
   - 이 컴퓨터 안에서만 쓸 때: `python server/dev/start_livekit.py --local`
   - 끄기: 그 터미널에서 `Ctrl+C`. 터미널 창을 닫아도 꺼진다
   - 처음 켤 때 Windows 방화벽 창이 뜨면 '허용'
   - 실행 파일이 다른 곳에 있으면 환경 변수 `LIVEKIT_SERVER`에 전체 경로
3. Unity 연결 테스트 화면(Sandbox_C)에 서버 주소와 토큰을 붙여 넣고 "방에 들어가기"

### 스크립트 없이 직접 켜기 (무슨 일이 일어나는지)
```
livekit-server --dev                                   # 이 컴퓨터 안에서만 (ws://127.0.0.1:7880)
livekit-server --dev --bind 0.0.0.0 --node-ip <내 IP>  # 같은 Wi-Fi 다른 기기도
python server/dev/make_dev_token.py --url ws://<내 IP>:7880   # 토큰만 따로 만들기
```
- `--dev`: 설정 파일 없이 개발용으로 켬. 키 `devkey` / 시크릿 `secret` (개발 모드 공개 값)
- `--bind 0.0.0.0`: 모든 네트워크 연결을 받음 / `--node-ip`: 다른 기기에게 "영상은 이 주소로" 알려 줌
- 내 IP 찾기: Windows `ipconfig` → Wi-Fi의 IPv4 주소, Mac `ipconfig getifaddr en0`. Wi-Fi를 바꾸면 IP가 바뀐다
- 확인: 브라우저에서 `http://<내 IP>:7880` → `OK`. 토큰 확인은 `curl "http://127.0.0.1:7880/rtc/validate?access_token=<토큰>"` → `success`

> `make_dev_token.py`·`start_livekit.py`가 보여 주는 토큰은 앱 서버 없이 시험할 때 쓴다. 앱 서버가 켜져 있으면 Unity 화면 오른쪽 아래 "앱 서버에서 토큰 받기"가 더 간단하다 (위 "앱 서버 켜기").
