# 0001. Unity 6 프로젝트 하나에서 폰 앱·노트북 앱 빌드

- 날짜: 2026-11-03
- 역할: B
- 상태: 확정

## 무엇을 정했나
- Unity **6.3 LTS `6000.3.27f2`** 하나로 통일
- 저장소 하나, Unity 프로젝트 하나(`unity/`). `Phone` 씬 → 폰 앱(iOS/Android), `Desktop` 씬 → 노트북 앱(Mac/Windows)
- 코드는 asmdef 4덩어리: `Core ← Phone`, `Core ← Engine ← App` (+ Editor)
- 앱 서버는 별도 Spring Boot (`server/`)

## 왜
- 폰 앱과 노트북 앱이 같은 데이터 약속(Core)을 써야 한다. 프로젝트가 둘이면 같은 코드를 두 번 관리하다 어긋난다.
- asmdef로 참조 방향을 강제하면 폴더 경계가 코드 수준에서 지켜진다 (폰 앱이 엔진·화면 코드를 실수로 쓰지 못함).
- Unity 6: 공식 추론 패키지(Sentis / com.unity.ai.inference) 2.x가 Unity 6 이상만 지원 → 폰에서 RTMW 실행 경로를 하나 더 확보. LiveKit Unity SDK는 Unity 6 지원.
- 6.3을 고른 이유: LTS(장기 지원)라 학기 내내 버전을 고정할 수 있다. Hub 추천 6.6은 지원 기간이 짧은 업데이트 버전.
- 지금 옮길 코드가 리타게팅 스크립트 몇 개뿐이라 전환 비용이 가장 낮은 시점.

## 영향
- 모두 같은 버전 설치 (`docs/INSTALL.md`)
- 아이폰 빌드는 Mac에서만 → A는 Mac
