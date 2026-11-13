# Phone — 폰 앱 (주인 A)

카메라 → RTMW 2D 관절(133점) → 노트북으로 UDP 전송. QR로 노트북 주소·포트·세션 코드를 받는다.

## 경계
- 참조 가능: `Touching.Core` 만. Engine·App 코드를 쓰지 않는다 (asmdef가 막음)
- 본 씬 `Scenes/Phone.unity`는 A만 수정. 실험은 `Sandbox_A`
- RTMW 모델 파일 받는 법: `unity/Assets/StreamingAssets/Models/README.md` (파일은 git 제외)

## 현재 결정 (바뀌면 docs/decisions에 기록하고 여기 갱신)
- 모델: 아이폰 **RTMW-l 384×288**, 안드로이드·에디터 **RTMW-m 256×192** (둘 다 133점)
- 실행 방식: 아이폰 **Core ML(Neural Engine)**, Swift 플러그인으로 붙임 (모델만 8.42ms, 결정 0008 · 변환은 `ml/coreml/`) · 안드로이드·에디터 **Sentis GPUCompute** (`com.unity.ai.inference` 2.2.1, 모델만 19.8ms, 결정 0005). 기기별 실행은 `IPoseRunner` 하나로 감싼다
- 모델 파일 위치: `Phone/Models/rtmw-m-256x192.onnx` (git 제외, Sentis는 Assets/ 안의 onnx만 불러옴)
- 카메라: AR Foundation (ARKit/ARCore) — 렌즈 정보(intrinsics)와 촬영 시각을 같이 얻기 위해
- 폰 → 노트북 전송 형식: **Frame2D 709바이트 UDP + 시계 맞추기** (결정 0004, `Core/Capture`, `shared/schema/README.md`)

## 주의
- 아이폰 빌드·실행은 Mac + Xcode. 빌드 폴더는 저장소 밖(`~/Builds/`)에 둔다. Xcode 오류(Sandbox mkdir deny, VerifyModule)는 `Phone/Editor/IosBuildFix.cs`가 자동으로 막는다. 무료 Apple 계정은 기기 3대·7일 제한
- 카메라 권한 문구는 `Touching > 처음 설정`이 넣음 (iOS)
- 실시간 경로: 프레임을 쌓지 말고 밀리면 버린다. 추론이 끝나기 전 새 프레임이 오면 이전 것을 버린다
- 측정값(ms, fps, 기기, 방식)은 이슈와 STATUS에 숫자로 남긴다
