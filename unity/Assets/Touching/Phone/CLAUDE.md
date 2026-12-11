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
- **연결 인사 (HELLO, 결정 0012, #170)**: "보내기 시작" → 인사(확인 번호 + 희망 카메라 번호) → 노트북 승인 → 받은 세션 번호를 `Frame2D.Session`에 넣고 시계 맞추기·관절 전송. 승인 전에는 Ping·관절·영상을 보내지 않는다. 답이 없으면 0.5초마다 다시, 3초 뒤 "노트북을 찾지 못함" + 1초마다 계속 찾기(노트북 앱을 나중에 켜도 붙음). 거절이면 멈추고 `Hello.Message`. 전송 중 "다시 인사하세요"(SessionEnded)면 시계를 새로 맞추며 스스로 다시 인사. 확인 번호를 비우면 0으로 인사(노트북이 확인 번호를 안 켰으면 승인됨). 입력은 개발자 화면(주소·확인 번호·카메라), 또는 QR. 상태는 `PoseSender.Link` → 07 "노트북 연결" 칸·거치 모드
- **QR로 노트북 찾기 (#119)**: "QR 읽기" → `RtmwQr.swift`가 관절 계산에 쓴 같은 카메라 화면에서 Apple Vision으로 QR을 찾는다(켰을 때만 1초 4번, 다른 작업 줄, Unity 패키지 추가 없음) → `QrLink.TryParse` → 주소·확인 번호를 채우고 바로 인사부터 시작. 형식 `touching://<노트북 IP>:9870?k=<확인 번호>`(`shared/schema` 1-2, 노트북 앱은 Core `LaptopQr.Text`로 만듦), `c=`(카메라 번호)는 있으면 쓰고 없으면 폰에서 고른 번호, 예전 `s=`(세션)는 무시
- **카메라 번호 1~3 (#189, 12/9 범관: 3대로 함)**: 1 정면 · 2 왼쪽 뒤 · 3 오른쪽 뒤(기본 배치, 결정 0009·0025). 4 오른쪽 앞(카메라 수 실험용)은 고르는 칸에서 뺐다. 다시 필요하면 `PoseSender.MaxCam`을 올린다 (`CamName`에 이름은 남아 있음). 07 "노트북 연결" 칸을 누르면 고르는 창, 고르면 바로 다시 인사. 노트북은 1~7번까지 받는다
- 계산 속도: Swift가 4ms마다 새 카메라 화면을 직접 확인해서 넣고(`Rtmw_StartAuto`), 전송은 따로 스레드(`PoseSender.SendLoop`)가 결과 나오는 즉시 보낸다 → Unity 화면이 30fps로 떨어져도 60fps (#36)
- 신뢰도: "사람 없음"이어도 점마다 점수를 지우지 않는다. `PersonFound` 표시만 끔. 관절별 거르기는 노트북이 한다 (#139)
- **폰 방향 (#145)**: 세로·가로 4방향 자동. 모델에 넣는 방향은 **ARKit 중력**으로 정함(화면 회전 잠금과 상관없음, 약 0.2초 연속이어야 바꿈). 화면에 그리는 방향은 Unity `Screen.orientation`. 번호는 `RtmwRotate`(0 가로 홈 오른쪽 = 센서 원래 · 1 세로 · 2 가로 반대 · 3 세로 거꾸로)
- **관절 좌표는 항상 센서 1920×1440 기준**으로 내보낸다 (폰을 어떻게 들어도 같음, 결정 0006). 돌리기·잘라 넣기는 Swift가 하고 되돌려 준다 (`RtmwFraming.swift`). 렌즈 값·삼각측량은 바뀌는 것 없음
- **자동 프레이밍 (#145)**: 직전 결과로 사람 칸(3:4, 1.25배 여유)을 잘라 288×384에 넣는다. 칸 높이 최소 = 긴 변의 35%, 3번 놓치면 전체 화면. 광학 줌이 아니라 잘라 넣기라 렌즈 값 그대로
- **센터 스테이지 (#145)**: 영상통화 화면(결정 0009)용 가상 카메라 (`RtmwCenterStage.swift`). 모델용 칸과 따로, 사람이 보기 편하게 천천히 움직임(가운데 영역·스프링·급할 때만 빨리). 세로 3:4 / 가로 16:9, 480p. 지금은 폰 화면에서만 시험(`센터 스테이지 보기`), 노트북으로 보내기는 #102
- **시나리오 버전 화면 (12/9, 지금 앱의 시작)**: Figma weiv-app "시나리오 버전 ui" 모바일(903:1534) · 수강생 시나리오 수정안5. `PhoneScreens.Go(이름)`: 시작(터치해 시작, 12/10) → 로그인 → 카메라/복습 고르기("오늘은 무엇을 할까요?" 레슨 입장 · 복습 영상) → QR 안내 → QR 스캔 → 후면 카메라(촬영 중), 복습 = 구간 기록(체크포인트 목록) → 구간 재생(강사·내 동작 나란히/겹쳐, 자주 틀린 뼈 위 3개 빨강). 화면마다 `WeivScreen`을 이어받아 코드로 쌓고, Figma 좌표에 붙는 쪽(L·C·R / T·M·B)만 정해서 화면 크기·가로에 맞춘다. QR 스캔·후면 카메라는 바탕을 비워 뒤의 AR 카메라 화면을 그대로 보이고 폰을 따라 돌아간다, 나머지는 세로 고정. 후면 카메라는 노트북에 연결돼 보내기 시작한 뒤(또는 마지막으로 만진 뒤) 15초면 거치 모드(12/10 범관, 발열). 연결 전·실패 중에는 검게 하지 않는다(안내가 보여야 함). 복습 3D는 끄는 방향 = 몸이 도는 방향, 구간 전체의 몸 크기로 칸에 맞춤(강사·나 같은 배율). 멈춤은 두 번 눌러야 끊김. 그림은 `UI/Images/sc_*.png`(Figma SVG → 3배 PNG) + `Resources/WeivUI/Scenario.uss`. 복습 데이터 = 앱 서버(`Net/LessonClient`, 노트북 앱과 같은 계정 로그인 창) → `ReviewStore`가 `PoseLogReader` · `PoseCompare.DiffMask`로 (노트북 LessonRecord와 같은 비교). 12/10 Figma: 모든 화면 뒤로 = 왼쪽 위(`WeivScreen.Back`), 로고 = 오른쪽 위(`Brand`). 후면 카메라의 Figma 기록(복습) 버튼은 일부러 뺌(12/9 범관). 예전 01~07은 로그인 화면 로고를 3초 눌러서
- **QR 스캔 · 연결 코드 (12/9 Figma, 12/10 범관 정정)**: QR 스캔 = 가운데 297 네모만 카메라가 보이고 바깥은 밝게 82% 가림(실제 카메라에서 글자가 읽히게, Figma 차광은 5%) · 닫기 · 연결 코드 입력(키보드) · 손전등(`RtmwTorch.swift`, AR이 쓰는 뒤 카메라의 torch만). 키보드 버튼 화면(Figma 1060:1359)은 Figma에 "방 코드 입력" 6칸으로 그려져 있지만 **방 코드가 아니라 노트북 연결 코드 4자리**(노트북 QR 화면 "QR 인식이 안 되면 연결 코드를 입력해 주세요" 아래 번호 = 확인 번호 = QR의 `k=`). 4칸 + 숫자 패드, 4자리면 바로 `PoseSender.ConnectFromCode` → 같은 와이파이 /24의 주소 253개에 하나씩 그 확인 번호로 인사(브로드캐스트 아님 → iOS 멀티캐스트 권한 필요 없음) → **승인한 노트북**의 주소를 쓴다(다른 노트북의 거절은 무시). 노트북은 QR 연결과 같은 규칙으로 승인하므로 노트북 코드 변경 없음 (예전 방 번호 안 #239는 필요 없어짐)
- **소셜 로그인 (12/9 범관 결정: 진짜로)**: 로그인 화면의 카카오 · 구글 · 애플 → `Net/SocialLogin` + `Plugins/iOS/RtmwLogin.swift`. 애플 = Sign in with Apple(`IosBuildFix`가 기능을 켬) → identityToken. 카카오 · 구글 = 회사 SDK 없이 시스템 웹 로그인 창(ASWebAuthenticationSession, 쿠키 안 남김) + PKCE로 코드 → 토큰(카카오 access_token · 구글 id_token). 키는 `UI/Resources/WeivUI/LoginKeys.json`(카카오 네이티브 앱 키 · 구글 iOS 클라이언트 ID, 앱에 들어가는 공개 식별자). 토큰을 서버 `POST /api/auth/social {provider, token, role, name}`로 보내 출입증으로 바꾼다 → **서버(C)가 이 주소를 만들어야 로그인이 끝난다 (#238)**, 노트북 앱도 같은 방법으로 로그인해야 같은 계정(같은 수업). 로그인 화면에는 아이디/이메일 · 비밀번호 칸도 있다(12/10 Figma, 노트북과 같은 계정 `/api/auth/login`, 로그인 단추가 없어 비밀번호 칸 키보드 완료로) · 회원가입(`/api/auth/signup`) · 비밀번호 찾기(서버에 없어 안내만) · **로그인 상태 유지**(안 켜면 앱을 새로 켤 때 출입증을 지움, 전시 폰 공용). 실패하면 "로그인 없이 계속"(카메라는 로그인 필요 없음)
- **화면 (#152)**: Figma weiv-app 01~07을 UI Toolkit으로 (`UI/PhoneScreens.cs`가 순서·전환). 01~04는 UXML/USS, 05~07·거치는 코드(`UiKit` 도우미). 버튼은 `UiKit.Tap`(스크롤 끌기와 안 겹치게, 12pt 넘게 움직이면 취소)
- **카메라는 06·07·거치에서만 켠다** (`RtmwCoreMLRunner.SetCameraNeeded`, 01~05 발열 줄임). 06의 카메라 Off(`SetCameraOn(false)`)는 인식·전송(`PoseSender.Paused`)까지 멈춘다. 센터 스테이지 영상은 Metal이 위아래 뒤집혀 오므로 `scale(1,−1)`. 거울 모드 아님
- **거치 모드**: 07 "레슨 룸 입장" 뒤. 화면 검게·밝기 2%·Unity 그리기 10fps·AR 배경 끔·마이크 끔. 관절 계산·전송은 Swift 쪽이라 60fps 그대로. 두 번 톡하면 07로. 자동 잠금은 앱 전체에서 막음
- **마이크**: **12/4까지 레슨 음성은 노트북 마이크** (결정 0015 "정면 폰 마이크"는 보류, 12/4 뒤 선택). 폰 마이크는 06·07의 입력 레벨 표시만 하고 보내지 않는다. 거치 모드에서는 켜지 않는다. `RtmwAudio.swift` AVAudioEngine 48kHz 모노 16비트 20ms 덩어리(0.5초 넘게 쌓이면 버림), `PhoneMic.Use`로 필요한 화면 수를 센다
- **라이트·다크**: 아이폰 설정을 따른다 (`RtmwAppearance.swift` → 루트 `.light`/`.dark`, 색은 `UiKit.IsLight` 토큰과 USS `.light` 규칙). 바뀌면 05~07은 다시 그림
- **가로 화면**: 디자인 852×393을 비율 맞춰 키우고, 다이내믹 아일랜드 쪽(safeArea로 판단) 반대로 비켜 둔다. 남는 칸은 `.weiv-host.landscape` 배경. 거치 모드는 전체 검정

## 주의
- 아이폰 빌드·실행은 Mac + Xcode. 빌드 폴더는 저장소 밖(`~/Builds/`)에 둔다. Xcode 오류(Sandbox mkdir deny, VerifyModule)는 `Phone/Editor/IosBuildFix.cs`가 자동으로 막는다. 11/25부터 유료 Apple 개발자 계정(기기 수·7일 제한 없음)
- 카메라 권한 문구는 `Touching > 처음 설정`이 넣음 (iOS)
- 실시간 경로: 프레임을 쌓지 말고 밀리면 버린다. 추론이 끝나기 전 새 프레임이 오면 이전 것을 버린다
- 측정값(ms, fps, 기기, 방식)은 이슈와 STATUS에 숫자로 남긴다
- **AR 배경 방향**: AR Foundation(ARKit 6.3.5)은 가로 화면에서도 세로용 배경 행렬을 준다 (11/18 확인: `Screen.orientation` LandscapeLeft인데 행렬 `[0 −1 / −0.34 0]`). 그래서 `PoseOverlay.LateUpdate`가 뼈대와 같은 식으로 `_UnityDisplayTransform`을 매 프레임 덮어쓴다 (아이폰만). AR 패키지를 올리면 이 덮어쓰기가 아직 필요한지 다시 본다
- 폰 화면 확인은 USB로 연결해 Mac에서 할 수 있다: 화면 `xcrun devicectl device capture screenshot`, Unity 로그 `xcrun devicectl device process launch --console --terminate-existing <bundle id>`
