# 0024. 앱 서버는 Railway에 올려 https로 쓴다 (노트북 서버는 예비)

- 날짜: 2026-12-04
- 역할: C (Railway 설정은 B 현수)
- 상태: 시험 중 (전시장 인터넷 · DB 유지 · 비용 확인 후 확정)

## 무엇을 정했나
- 앱 서버(`server/`: 로그인·레슨 방·LiveKit 토큰)를 Railway에 올렸다.
  - 주소: https://app-server-production-2644e361.up.railway.app (`/actuator/health` → UP)
  - Railway 설정은 B(현수)가 했다.
- 이 서버가 나눠 주는 LiveKit은 **LiveKit Cloud (WEIV_01 프로젝트)** 다. 노트북 LiveKit이 아니다.
- 노트북 앱의 서버 주소는 이 https 주소를 쓴다.
- 노트북에서 직접 켜는 서버(8081)와 LiveKit은 인터넷이 안 될 때 쓰는 예비로 남긴다.
- 비밀 키(LiveKit 키·시크릿)는 Railway 환경 변수에만 둔다. git·채팅에는 넣지 않는다.

## 왜 (다른 선택지와 비교)
- 12/4 노트북 2대 시험에서, 다른 노트북(현수, Mac)이 내 노트북 서버(http)로 가입하지 못했다.
  Unity의 기본 설정이 http를 막는 것으로 보인다(`insecureHttpOption: 0`, localhost만 허용).
  Railway는 https 주소를 준다. 이 주소로는 다른 와이파이에서도 가입·로그인·입장·채팅이 됐다.

| 선택지 | 장점 | 단점 |
|---|---|---|
| 내 노트북 서버 (http) | 0원, 바로 켬 | 다른 노트북은 가입 안 됨, 같은 와이파이만 |
| Unity 설정에서 http 허용 | 코드 그대로 | ProjectSettings 변경(모두 영향), 보안 약함, 다른 와이파이는 여전히 안 됨 |
| **Railway (https) + LiveKit Cloud** | 어디서나 접속, Unity 설정 안 바꿈 | 인터넷 필요, 무료 한도·DB 유지 확인 필요 |

- `server/CLAUDE.md`의 "외부 접속이 필요해지면 클라우드" 조건이 이번에 생겼다.

## 영향 (누가 무엇을 바꿔야 하나)
- C: `server/CLAUDE.md`·`server/README.md`에 Railway 주소, 쓰는 법, 예비(노트북 서버)로 바꾸는 법을 적었다.
- B: 금요일 통합 빌드·전시 빌드(`exhibit-1209`)에서 서버 주소가 Railway 주소인지 확인한다.
- E: 전시장 인터넷(와이파이·유선)이 되는지 확인한다. 안 되면 노트북 서버 + 노트북 LiveKit + 같은 와이파이로 바꾼다.

## 확인 필요
- **DB 유지**: H2 파일 DB다. Railway에 Volume(저장 공간)을 안 붙였으면 다시 올릴 때 가입한 계정이 사라질 수 있다. → 확인 전에는 전시 계정을 다시 만들 수 있게 해 둔다.
- **비용**: Railway 무료 한도(크레딧)로 12/11 전시까지 버티는지.
