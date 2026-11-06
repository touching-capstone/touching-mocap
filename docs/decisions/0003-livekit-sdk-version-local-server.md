# 0003. LiveKit Unity SDK v2.1.1 고정 + 개발은 로컬 LiveKit 서버

- 날짜: 2026-11-06
- 역할: C
- 상태: 확정

## 무엇을 정했나
- **SDK:** `io.livekit.livekit-sdk` = `https://github.com/livekit/client-sdk-unity.git#v2.1.1` (Package Manager git URL, 태그 고정). 올릴 때는 이 문서를 대체하는 새 결정을 쓴다
- **개발 서버:** 각자 노트북에서 `livekit-server --dev` (v1.13.11에서 확인). 주소 `ws://127.0.0.1:7880`, 키 `devkey`/`secret`(개발 모드 공개 값). 켜는 법은 `server/README.md`
- **개발용 토큰:** `python server/dev/make_dev_token.py` (표준 라이브러리만). #34 토큰 발급 API가 생기면 그걸로 바꾼다
- **노트북 한 대 테스트:** 에디터 Play(참가자 1) + `Touching/개발 (C)/Sandbox_C 빌드 - Windows`로 만든 .exe(참가자 2)
- **창이 뒤로 가도 멈추지 않기:** LiveKit을 쓰는 앱은 `Application.runInBackground = true`가 필요하다. 지금은 테스트 스크립트에서만 켬

## 왜 (다른 선택지와 비교)
- 최신 v2.1.1(2026-10-27)이 Unity 6000.3 · Windows · Mac · iOS · Android를 공식 지원. WebGL은 미지원이지만 우리는 쓰지 않는다
- 태그를 고정하지 않으면 팀원마다 받는 시점에 따라 SDK 버전이 달라져 빌드가 엇갈린다
- 로컬 서버: LiveKit Cloud 무료 한도(데이터 50GB/월)를 아끼고, 인터넷 없이 시험할 수 있고, 영상이 이 컴퓨터 밖으로 나가지 않는다. Cloud는 떨어진 곳끼리 시험할 때만
- `runInBackground`가 꺼져 있으면(Unity 기본값) 빌드한 앱이 다른 창을 누를 때 멈춰서, 상대 영상이 클릭할 때만 갱신됐다 (실측)

## 영향 (누가 무엇을 바꿔야 하나)
- 모두: main을 받으면 Unity가 SDK를 자동으로 내려받는다 (Git LFS 필요 없음, 첫 열기 1~2분)
- C: 실제 노트북 앱(Desktop)에 `runInBackground`를 켜야 한다 → PlayerSettings(팀 공용)라 B와 정해서 바꾼다
- 같은 노트북에서 두 프로그램이 웹캠을 동시에 쓰면 뒤에 켠 쪽은 까만 화면이 된다 → 양쪽 영상 확인은 노트북 2대로
