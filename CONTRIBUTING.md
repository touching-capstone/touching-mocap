# 기여 안내

## 작업 순서

```
이슈 고르기 → 이슈에서 브랜치 만들기 → 작업 → 커밋 → push → PR 열기 → 리뷰 후 합치기
```

- 일(이슈) 하나 = 브랜치 하나. 1~3일 쓰고 합친 뒤 지운다.
- 브랜치 이름: `<이슈번호>-<영어 짧은 이름>` (예: `27-rtmw-speed`). 한글은 쓰지 않는다 (터미널 · Windows에서 깨짐).
- `main`에 직접 push 하지 않는다. 항상 브랜치 + PR.

## 규칙

1. **씬 파일은 한 사람만 고친다.** `Phone.unity`, `Desktop.unity`는 두 명이 동시에 고치면 합칠 수 없다. 기능은 프리팹으로 만들어 넘긴다.
2. **`.meta` 파일은 항상 같이 커밋한다.** 빠지면 다른 컴퓨터에서 "Missing Script"가 난다. Unity 에셋은 git 명령이 아니라 Unity 에디터에서 옮기고 지운다.
3. **데이터 형식을 바꾸면 보내는 쪽과 받는 쪽을 같은 PR에서 고친다.** `Core/` · `shared/schema/`가 바뀌면 `PoseCodec.Version`을 올린다.
4. **`Core/`는 순수 C#으로 유지한다.** UnityEngine을 참조하지 않는다.
5. **참조 방향을 지킨다.** `Core ← Phone`, `Core ← Engine ← App`.
6. **실시간 경로는 프레임을 쌓아 두지 않는다.** 밀리면 버린다.
7. **모델 파일 · 녹화 · 비밀 키 · 서버 주소는 커밋하지 않는다.** 참가자 데이터는 `data/`(git 제외)에만 둔다.
8. 기술 결정을 바꿀 때는 `docs/pipeline.md`를 먼저 고치고 `docs/decisions/`에 이유를 남긴다.
9. 사용자에게 보이는 문구는 한국어로 쓴다.

## Mac · Windows를 같이 쓸 때

- 아이폰 앱 빌드는 Mac에서만 된다.
- 줄바꿈(CRLF/LF)은 `.gitattributes`가 맞춘다. 따로 설정하지 않는다.
- 파일 이름의 대소문자만 바꾸지 않는다.
- Windows는 `C:\dev`처럼 짧고 한글 없는 경로에 clone 한다.

## 자주 막히는 것

| 증상 | 원인 → 해결 |
|---|---|
| 캐릭터가 분홍색 | 예전 방식 재질 → Window > Rendering > Render Pipeline Converter → Material Upgrade → Convert |
| Missing Script / Missing Prefab | `.meta`가 빠진 커밋 → 올린 사람이 `.meta`를 같이 올린다 |
| "different Unity version" 경고 | Unity 버전이 다름 → `6000.3.27f2` 설치 후 다시 열기 (Upgrade를 누르지 않는다) |
| 씬 파일 충돌 | 내 변경을 버리고 상대 버전을 받은 뒤, 프리팹으로 다시 넘긴다 |
| push가 거절됨 (LFS) | `git lfs install` 실행 후 다시 커밋 |
| 폰 데이터가 안 들어옴 (Windows) | 방화벽에서 개인 네트워크 허용 + Wi-Fi 프로필을 "개인"으로 |
| 폰 데이터가 안 들어옴 (학교 · 공용 Wi-Fi) | 기기끼리 통신이 막힌 망 → 따로 준비한 공유기나 노트북 인터넷 공유를 쓴다 |
| 처음 열기가 오래 걸림 | 정상 (Library 생성). 두 번째부터 빠르다 |
