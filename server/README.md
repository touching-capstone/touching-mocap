# server — 앱 서버 (Spring Boot) · 주인 C

로그인, 레슨 방, LiveKit 입장권(토큰) 발급, 웹훅, 클립 저장.

- LiveKit API 키·시크릿은 **절대 커밋하지 않는다** → `application-local.yml` 또는 `.env` (git 제외됨)
- 프로젝트 생성: start.spring.io → 이 폴더에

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

> 이 스크립트는 #34(앱 서버 토큰 발급 API) 전까지 쓰는 임시 도구다.
