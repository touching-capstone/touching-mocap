# server — 앱 서버 (주인 C)

Spring Boot: 로그인, 레슨 방, LiveKit 입장권(토큰) 발급, 웹훅, 클립 저장.

- 비밀 정보(LiveKit API 키·시크릿, DB 비밀번호)는 `application-local.yml` 또는 `.env` (git 제외). 예시 값만 `application-local.example.yml`로 커밋
- 개발은 노트북에서 직접 실행 (0원). 다른 노트북·다른 와이파이 시험과 전시는 Railway(https)에 올린 서버 + LiveKit Cloud를 쓴다 (결정 0024). 비밀 키는 Railway 환경 변수에만
- 클립은 영상이 아니라 관절 데이터 (1시간 약 24MB)
- 실행 방법·API 목록은 이 폴더 README에 갱신
