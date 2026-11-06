# Phone — 폰 앱 (주인 A)

카메라 → RTMW 2D 관절(133점) → 노트북으로 UDP 전송. QR로 노트북 주소·포트·세션 코드를 받는다.

## 경계
- 참조 가능: `Touching.Core` 만. Engine·App 코드를 쓰지 않는다 (asmdef가 막음)
- 본 씬 `Scenes/Phone.unity`는 A만 수정. 실험은 `Sandbox_A`
- RTMW 모델 파일 받는 법: `unity/Assets/StreamingAssets/Models/README.md` (파일은 git 제외)

## 현재 결정 (바뀌면 docs/decisions에 기록하고 여기 갱신)
- 모델: RTMW-m (133점)
- 실행 방식: **Sentis GPUCompute** (`com.unity.ai.inference` 2.2.1) — 아이폰 18,1에서 모델만 19.8ms(약 51fps). 근거·예비 순서: `docs/decisions/0003-phone-inference-sentis.md`
- 모델 파일 위치: `Phone/Models/rtmw-m-256x192.onnx` (git 제외, Sentis는 Assets/ 안의 onnx만 불러옴)
- 카메라: AR Foundation (ARKit/ARCore) — 렌즈 정보(intrinsics)와 촬영 시각을 같이 얻기 위해
- 폰 → 노트북 전송 형식: **미정** — B와 정해서 `shared/schema/README.md` Frame2D에 기록 (W2 #32)

## 주의
- 아이폰 빌드·실행은 Mac + Xcode. 빌드 폴더는 저장소 밖(`~/Builds/`)에 둔다. Xcode 오류(Sandbox mkdir deny, VerifyModule)는 `Phone/Editor/IosBuildFix.cs`가 자동으로 막는다. 무료 Apple 계정은 기기 3대·7일 제한
- 카메라 권한 문구는 `Touching > 처음 설정`이 넣음 (iOS)
- 실시간 경로: 프레임을 쌓지 말고 밀리면 버린다. 추론이 끝나기 전 새 프레임이 오면 이전 것을 버린다
- 측정값(ms, fps, 기기, 방식)은 이슈와 STATUS에 숫자로 남긴다
