# 0013. 노트북 앱 화면은 UI Toolkit (UXML + USS), 디자인 값은 Figma에서 읽어 그대로

- 날짜: 2026-11-18
- 역할: C (D 민지 디자인)
- 상태: 확정 (#142)

## 무엇을 정했나
- **노트북 앱(`Desktop.unity`) 화면은 Unity UI Toolkit**으로 만든다. 구조 = UXML, 모양 = USS, 값 채우기·화면 넘기기 = C# (`App/UI/`)
  - 첫 화면: 입장 준비 ① 휴대폰 카메라 연결 ② 입장 전 미리보기 (Figma `weiv app` Page 4)
- **공용 모양 한 곳**: `App/UI/Theme/WeivTheme.uss` — 색은 USS 변수(`--bg`, `--accent` …). 라이트 테마는 변수만 다른 USS를 바꿔 끼운다
- **글꼴**: Noto Sans KR Regular·Bold (`Art/Fonts`, OFL). USS에서는 `-unity-font-definition`으로 지정한다 (`-unity-font`는 기본 테마 글꼴에 밀려 적용되지 않음)
- **화면 크기**: `App/UI/WeivPanelSettings.asset` — 디자인 1440×900 기준, 높이 맞춤 (시연 PC 1920×1080에서는 좌우가 조금 넓어짐)
- **디자인 값 읽기**: Figma 연결(MCP)로 **읽기만** 한다 (구조·색·글꼴·크기·스크린샷). 디자인 파일은 고치지 않는다
- **Figma 흐림 효과**(배경 빛 feGaussianBlur, 탭 backdrop blur)는 UI Toolkit이 못 그린다 → 배경 빛은 같은 색·크기의 흐린 원을 코드로 그리고(`EntryBackground`), 탭은 반투명 + 테두리만
- 개발용 IMGUI 화면(`Dev/`, `PhoneConnectPanel` 그리기)은 Sandbox_C 시험용으로만 남긴다
- Unity가 `Assets/UI Toolkit/UnityThemes/UnityDefaultRuntimeTheme.tss`(기본 테마)를 자동으로 만들고 화면 설정이 그것을 쓴다 → 같이 커밋

## 왜 (다른 선택지와 비교)
- **uGUI(Canvas)**: 화면을 오브젝트로 쌓는 예전 방식. Figma의 둥근 모서리·간격·글꼴 크기를 옮기려면 오브젝트마다 손으로 맞춰야 하고, 테마 바꾸기가 어렵다
- **UI Toolkit**: CSS처럼 값을 그대로 옮길 수 있고(Figma 코드 → USS), 다크/라이트를 변수로 바꿀 수 있다. Unity 6의 기본 권장 방식
- **IMGUI**: 개발 시험용으로는 빠르지만 디자인을 그릴 수 없다

## 영향 (누가 무엇을 바꿔야 하나)
- C: 이후 화면(레슨 룸 등)도 `App/UI/`에 같은 방식으로. 새 화면은 Figma를 읽어 USS 값으로
- D: 흐림 효과는 앱에서 그대로 안 나온다 (비슷하게만). 상태 칩 글씨 색을 상태별로 바꿨다(끊김 빨강, 사람 안 잡힘 노랑) — 괜찮은지 확인
- B: 3D 보기 프리팹(#69)을 레슨 화면에 넣을 때 UI Toolkit 위에 3D를 보여 주는 방법(RenderTexture)을 같이 맞춘다. 수신기 `TryPeek` 요청 (이슈)
