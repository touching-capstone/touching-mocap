# Phone — 폰 앱 (주인 A)

카메라 → RTMW 2D 관절(133점) → 노트북으로 UDP 전송. QR로 노트북 주소·포트·세션 코드를 받는다.

## 경계
- 참조 가능: `Touching.Core` 만. Engine·App 코드를 쓰지 않는다 (asmdef가 막음)
- 본 씬 `Scenes/Phone.unity`는 A만 수정. 실험은 `Sandbox_A`
- RTMW 모델 파일은 `unity/Assets/StreamingAssets/Models/` (git 제외). 받는 법은 그 폴더 README에 A가 정리

## 현재 결정 (바뀌면 docs/decisions에 기록하고 여기 갱신)
- 모델: RTMW-m (133점)
- 실행 방식: **미정** — W1 #27에서 Sentis(com.unity.ai.inference) / ONNX Runtime / LiteRT 중 측정 후 결정
- 카메라: AR Foundation (ARKit/ARCore) — 렌즈 정보(intrinsics)와 촬영 시각을 같이 얻기 위해
- 폰 → 노트북 전송 형식: **미정** — B와 정해서 `shared/schema/README.md` Frame2D에 기록 (W2 #32)

## 주의
- 아이폰 빌드·실행은 Mac + Xcode. 무료 Apple 계정은 기기 3대·7일 제한
- 카메라 권한 문구는 `Touching > 처음 설정`이 넣음 (iOS)
- 실시간 경로: 프레임을 쌓지 말고 밀리면 버린다. 추론이 끝나기 전 새 프레임이 오면 이전 것을 버린다
- 측정값(ms, fps, 기기, 방식)은 이슈와 STATUS에 숫자로 남긴다
