# Engine — 3D 엔진 (주인 B)

폰 3대의 2D → 시간 맞추기 → 카메라 위치 계산 → 삼각측량 → 133점 → 17관절 + 손·발 → 캐릭터 리타게팅. 출력은 `Core.PoseFrame`.

## 손 (결정 0021, 12/2) — 손바닥 뒤집힘 + 주먹
- 0007의 범위를 줄였다: **손가락별 굽힘 · 마디 각도 · 발 방향은 하지 않는다** (전시 뒤에 다시 본다, #95). 발은 지금처럼 골반 방향만 따라간다
- `MocapJoints.Hand(layout, xyz133, right, into, o)` — 133점 3D에서 손 한쪽 값 7개: 손가락 방향 · 손바닥 방향 · 주먹(0~1, 못 구하면 NaN). 손목 · 검지 뿌리 · 새끼 뿌리가 있어야 하고, 손 크기가 사람 손이 아니거나 아래팔에서 100° 넘게 꺾이면 false
  - 주먹 = 손가락 4개 펴짐 비율(끝↔뿌리 ÷ 마디 길이 합)의 가운데 값. `FistOpen 0.90` · `FistClosed 0.55`는 **시작값** (주먹 녹화로 확정 전)
- `PhoneMocap` — `hands` · `handCutoff 1.5` · `handBeta 0.3`(몸과 따로 떨림 줄이기) · `handHoldSec 0.5`(못 잡으면 직전 값, 넘으면 값 없음). 결과는 `PoseFrame.Hands` + `HandMask`
- `BodycheckRetargeter.PushHands(hands14, mask)` — `RemoteAvatar`가 `PushLive` 뒤에 부른다. 손목 뼈를 두 방향에 맞추고(`wristLimit 80°`), 돈 만큼의 일부는 아래팔이 같이 돈다(`forearmTwist 0.4`), 주먹 값으로 손가락 뼈 15개를 쥔다. **Unity는 왼손 좌표계라 손바닥 방향 계산의 곱하는 순서가 데이터 쪽과 반대다.** 손가락 뼈가 없는 캐릭터 · 값이 없는 손은 팔만 따라간다
- 멈춤 · 되감기(`PoseHistory`)와 거울 모드(반대쪽 손 값을 좌우로 뒤집어 씀)에서도 같이 움직인다
- 확인: `FakePoseSource`가 왼손은 손바닥 뒤집기, 오른손은 주먹을 만든다 → `PlayShot -shotAction stage -shotClose 7,10 -shotCloseWho peer`로 손을 가까이 찍는다. 자동 확인은 `StageHistoryCheck`(형식 왕복 · 133점 → 손 값)
- **아직 안 본 것**: 실제 폰 앞에서 주먹 · 손바닥 뒤집기 (녹화에 그런 구간이 없었다)

## 경계
- 참조 가능: `Touching.Core` 만. App(화면) 코드를 모른다 → 화면이 바뀌어도 엔진은 그대로
- 화면이 필요한 기능은 App이 Engine을 호출하는 방향으로

## 지금 있는 코드
- `Retarget/BodycheckRetargeter.cs` — 17관절 → Unity Humanoid (몸통 기저 회전 + 팔다리 swing, 접지). 손목·발은 아직 회전 없음 (0007 1단계에서 추가)
  - **점프 (12/4)**: 평소엔 낮은 발을 바닥에 붙이고, 두 발이 다 데이터의 바닥보다 5cm 넘게 뜨면 그 높이(캐릭터 크기로 환산)만큼 띄운다 (`jump`, 기본 켬). 바닥 = 낮은 발의 최저값, 발이 바닥 근처일 때만 초당 5cm 올라가며 따라감 · 새 자세가 들어올 때만 고침(멈춤 화면에서 공중 그대로). 근거: 11/23 · 11/26 녹화에서 춤 · 빠른 춤 · 스쿼트 · 한 발 서기는 최대 1.5~2.8cm, 점프는 85~95cm. 자동 확인 `-executeMethod Touching.EditorTools.JumpCheck.Run` → "[점프 확인]" (12/4 5개 통과)
- `Retarget/MocapJoints.cs` — 133점 → 17관절 (손·발 점은 0007에서 추가), 머리 튐 제거(HeadReach 0.45m), 뼈 최대 길이 검사, 못 잡은 관절은 부모 기준 직전 벡터 유지. 양 귀가 잠깐(6프레임 이하) 빠지면 직전 목 방향 유지, 오래 빠지면 한쪽 귀·코 대체 계산 + 학습한 차이 보정 (#28)
- `Sources/MocapStream*.cs` — mocap.py 웹소켓 수신 (개발용 입력)
- `Sources/PhoneReceiver.cs` — 폰 UDP 수신 (9870, 결정 0004, #32). 순수 C#. Ping에 받은 스레드에서 바로 Pong, Frame2D는 카메라별 최근 1개만 남김(`TryTake` = 3D 계산용, 가져가면 지워짐 · `TryPeek` = 화면처럼 보기만 할 때, 지우지 않음 #143). 렌즈 값(fx·fy)이 0인 프레임은 버림(`BadLens`), 카메라별 fps·빠짐·시계 오차·지연(`GetStatus`). 노트북 시계는 `LaptopClock.Now`(Stopwatch) 하나만 쓴다. 카메라 번호는 0~7을 받고 폰 앱은 1~3을 쓴다. **폰 연결 인사(HELLO, 결정 0012, #116)**: `SetConfirmCode("1234")`를 부르면 그 확인 번호로 인사한 폰(주소+포트)의 패킷만 받고, 승인 답장에 세션 번호를 실어 준다(번호 겹침·틀린 번호는 거절, 인사 안 한 폰에는 "다시 인사하세요"). 부르지 않으면 인사 없이 다 받는다. 형식은 `Core/Capture/Hello.cs`
- `Sources/PhoneReceiverView.cs` — 위 수신기를 켜고 상태를 화면에 보여 주는 컴포넌트. 폰 없이 시험: `python3 tools/fake_phone.py --cams 1,2,3` (인사부터: `--code 1234`). 확인 번호는 Inspector `Confirm Code` 또는 `SetConfirmCode`(C의 연결 화면이 부른다). 화면의 "● 녹화 시작"으로 녹화, Inspector `Replay File`에 `.tmr`을 넣으면 폰 대신 그 녹화를 튼다
- `Sources/LaptopAddress.cs` — **폰이 찾아올 노트북 주소 고르기 (#172, 순수 C#)**. `Best()` · `Candidates()`(그럴듯한 순서) · `Toward(폰 IP)`(폰이 붙은 뒤에는 이게 정답). 집·공유기 주소(192.168 · 10 · 172.16~31)를 먼저, VPN(100.64~127) · 아이폰 테더링 가짜 주소(192.0.0.x) · 169.254는 뺀다. 공유기가 없는 어댑터(맥 인터넷 공유 192.168.2.1)도 후보에 넣는다 — 11/23에 화면이 틀린 주소를 보여 준 원인
- `View/QrTexture.Make(글자)` — **노트북 QR 그림 (#172, C에게 넘김)**. `LaptopQr.Text(주소, 확인 번호)`(Core)로 만든 글자를 흰 바탕 QR 텍스처로. 확인 번호나 주소가 바뀌면 다시 만들고 예전 것은 `Destroy`. QR 칸 계산은 `Core/Capture/QrCode.cs`(바깥 라이브러리 없음, OpenCV 판독기로 21~37칸 모두 읽히는 것 확인)
- `Sources/PhoneReceiverView.StartReplay(파일)` · `StopReplay()` · `PickRecording()` — Play 중에 녹화 다시 틀기를 켜고 끈다 (무대 · 끝까지 연결 시험이 쓴다). 파일을 안 주면 녹화 폴더에서 이름에 dance가 있고 fast가 없는 가장 최근 것
- `Sources/PhoneRecording.cs` — 녹화 파일 `.tmr` 쓰기·읽기 (#117, 순수 C#). 받은 패킷을 그대로 + 받은 시각. 형식은 `shared/schema/README.md` 1-3. 저장 위치는 `data/recordings/`(git 제외). `PhoneReceiver.StartRecording` / `StopRecording` / `StartReplay`
- **시계 주의**: Frame2D.Time과 비교할 때는 `LaptopClock.Now`가 아니라 **`receiver.Now`** 를 쓴다. 다시 틀 때는 녹화 때의 시계로 흐른다 (그래야 지연·시간 묶기가 녹화 때와 똑같이 나온다)
- `Sources/PhoneReceiverPathCheck.cs` — 통로 확인 빌드(메뉴 `Touching > 빌드 > 시험용 (통로 확인)`, #125)에서만 수신기 화면을 자동으로 켠다. 주간 빌드·에디터에는 영향 없음
- `Triangulate/` — **폰 3대 2D → 실시간 3D (#39)**. 순수 C# 4개 + 컴포넌트 1개
  - `FrameBundler.cs` — 같은 순간으로 묶기. 묶을 시각 = 가장 늦은 카메라의 최신 프레임 시각, 다른 카메라는 앞뒤 두 프레임에서 2D를 보간 (예전 계획의 "50ms 묶음"을 대신한다 — 기다리지 않아서 지연이 없다)
  - `Triangulator.cs` — 카메라들이 본 방향(빛)이 가장 가깝게 만나는 점 (신뢰도 가중, 3×3 한 번). 다시 비춘 오차가 `maxErrorPx`를 넘으면 한 대씩 빼 보고, 2대뿐이면 버림
  - `ViewSwitchBlend.cs` — 점을 푸는 카메라 조합이 바뀔 때(한 대가 잠깐 빠짐) 위치가 뚝 끊기지 않게 0.5초에 걸쳐 넘긴다 (#138). 3대로 푼 위치와 2대로 푼 위치가 2~3cm 달라서 필요. `PhoneMocap.switchBlendSec`, 0이면 끔
  - `CameraRig.cs` — 카메라 위치·방향. 값은 `tools/calibrate.py`가 보정용 녹화로 만든 `.cameras.json` (형식: `shared/schema/README.md` 2번)
  - `PhoneMocap.cs` — 수신 → 묶기 → 삼각측량(133점) → `MocapJoints.To17` → One Euro → `PoseFrame` → `RemoteAvatar.Push`. 보정 파일을 안 정하면 `data/` 아래 가장 최근 것, 캐릭터를 안 정하면 `FakePoseSource`가 움직이던 것을 물려받고 그 가짜 동작은 끈다
  - 시험: `python3 tools/fake_phone.py --cams 1,2,3 --scene` (정답을 아는 가짜 장면, `tools/fake_scene.py`). 가짜 장면에서 정답 카메라로 3D 오차 평균 0.6cm, 직접 보정한 카메라로 4cm (11/15)
  - 아직 없음: 손·발·손가락(0007), 뼈 길이 고정, mocap.py와 비교(#38). 카메라 위치 계산은 Unity 안이 아니라 파이썬 도구로 한다
- `Triangulate/SingleViewFill.cs` — **한 카메라만 본 몸 관절 채우기 (결정 0017, #141)**. 삼각측량 뒤 · 17관절 앞. 그 카메라 시선 + 이웃 관절까지의 뼈 길이로 채우고, 직전 자세가 없으면 비워 둔다. `PhoneMocap.singleViewFill`(기본 켬) · `fillGuard` 0.12m · 화면 글 "채움 n"
- `Triangulate/FrameBundler.cs` **묶는 시각 (결정 0018)**: 카메라 3대 이상이면 두 번째로 늦은 카메라의 최신 시각에 묶고, 가장 늦은 카메라는 직전 두 프레임으로 이어서 짐작(`MaxExtrap` 0.05초, 넘으면 그 순간에서 뺌). 폰 하나가 30fps로 떨어져도 3D가 띄엄띄엄 나오지 않게. 끄기 `DontWaitSlowest = false`
- `Triangulate/PhoneMocap.skipCams` — 3D 계산에서만 뺄 카메라 (비트 = 카메라 번호). 수신 · 녹화는 그대로 (대수 비교 · 데모용)
- `Sources/PhoneVideoReceiver.cs` — **폰 영상 받기 (TCP 9871, 결정 0009 · 0019, 순수 C#)**. 폰 `VideoSender`의 JPEG를 카메라별 마지막 한 장만 들고 있는다(저장 안 함). `Allow`로 인사 승인된 주소만. `TryTake(cam, ref 번호, out JPEG, out 찍은 시각)` · `Frames(cam)`. 형식은 `shared/schema` 1-5. **영상은 정면 폰만 보내게 한다** — 3대가 다 보내면 관절 패킷이 몰려 도착한다 (11/26 측정)
- `View/ExperimentScreen.cs` — **실험 녹화 화면 (B 개발 도구)**. 메뉴 `Touching > 엔진 > 실험 녹화 화면 (Play 시작)` (Sandbox_B 권장, 장면에 남지 않음). 왼쪽 3D 무대 · 오른쪽 폰 칸(영상, 없으면 2D 관절) · 위 회차(A~D) · 동작 · 녹화 단추(이름 = `<회차>_<동작>`) · 아래 숫자 줄. `배치 맞추기` = 2D로 폰 각도 · 거리 짐작 + 빠른 위치 확인(20초 보정). 폰 칸 `3D에 씀 / 뺌`. 녹화 중 정면 폰 영상을 `<녹화>.front.vid`로 저장(실험용 예외, 결정 0019). Tab = 단추 숨김. 폰 수는 회차의 `Layout` 길이(D = 4대)
  - **E 실험 모드 (12/4, 기본 켬)**: 카메라 위치 · 방향 실험(`docs/experiments/2026-12-04-camera-position.md`). 회차 EV 모두 세로 · EF 정면만 가로 · EH 모두 가로 · ES 정면만 세로 · EC 확인 촬영 / 동작 보정 · bounce · step · reach · iso · wave. 21초(보정 30초)에 저절로 멈추고 다음 칸으로. 폰 칸에 목표 방향 · 지금 방향(2D 관절로 짐작) · 화면 밖 비율, 3D 칸 왼쪽 위에 진행판(`data/recordings`에 있으면 ✓). 위 줄 `A~D` = 옛 회차. 화면 찍기: `-executeMethod Touching.EditorTools.ExperimentShot.Run`(**-batchmode 없이**, IMGUI라 창이 있어야 찍힘) → `data/shots/exp_01~03`
- `View/CompareScreen.cs` + `Editor/CompareRender.cs` — **카메라 수 비교 재생 · 영상 뽑기**. 데이터 = `tools/compare_video.py <회차> <동작> --export` → `data/results/compare/`. 화면: 사람 영상 · 1대 · 2대 · 3대 캐릭터, 처음 2초 스켈레톤 → 캐릭터, 3대 고스트(회색), 떨림 거르기는 엔진과 같은 One Euro. 메뉴 `비교 재생 화면 (Play 시작)`. 창 없이 뽑기: `-executeMethod Touching.EditorTools.CompareRender.Run -compare <폴더>` → PNG + 뼈 위치 → `tools/compare_video.py --unity <폴더>`가 글씨 · 효과를 붙여 mp4 (창 없는 실행은 IMGUI가 안 찍힌다). 아직 4대 칸은 없다
- `Sources/DanceClipPlayer.cs` — **영상에서 뽑은 춤 재생 (#162, 결정 0016)**. `tools/video_to_3d.py <영상>`이 만든 CSV(`data/video3d/`)를 읽어 `PoseFrame`으로 내보낸다(`RemoteAvatar.Push`, `OnPose` — `PhoneMocap`과 같은 출구). `Load(path)` · `Seek(초)` · `play` · `speed`. 키보드: Space = 멈춤·재생, ← → = 2초 이동. 같은 캐릭터를 움직이던 `PhoneMocap`·`FakePoseSource`는 끈다. 시험: 메뉴 `Touching > 엔진 > 영상 춤 틀기 (Play 시작)` (장면에 저장되지 않음)
- `View/OrbitView.cs` — **캐릭터 잡고 돌려 보기 (#69 3D 보기 1차)**. 카메라에 붙이면 캐릭터 골반을 따라가며 드래그 = 회전, 휠·두 손가락 스크롤·오른쪽 드래그·↑↓ = 확대, 더블 클릭·R = 처음 각도. **가까이 할 때는 커서(터치는 두 손가락 가운데)가 가리키는 곳이 커진다** — 손·발을 크게 보려고. 멀리 하면 캐릭터 가운데로 돌아온다(처음 거리에서 완전히 가운데), 벗어나는 한계 `maxPan` 1.2m. 터치 화면: 한 손가락 드래그 = 회전, 두 손가락 벌리기 = 확대, 두 번 톡톡 = 처음 각도 (터치 기기로 시험한 적 없음, 11/23). C가 화면에 넣을 때: `Rotate(dx, dy)` · `Zoom(steps)` · `ZoomAt(steps, 화면 좌표)` · `PinchAt(배율, 화면 좌표)` · `ResetView()` · `inputEnabled` · `viewport`(이 화면 칸 안의 조작만 받기). 화면 좌표 = 픽셀, 왼쪽 아래 (0,0). 입력은 새 Input System(`Unity.InputSystem` 참조). 시험: Play 중 메뉴 `Touching > 엔진 > 캐릭터 돌려 보기 켜기` (영상 춤 메뉴는 같이 켠다). 자세 기록 · 프리팹은 아래 `LessonStage` 줄
- `View/LessonStage.cs` + `View/LessonStage.prefab` — **레슨 화면의 3D 무대 (C에게 넘김, #41 · #166)**. 디자인(클릭 프로토타입)대로 **3D 칸 하나**에 나(역할 색: 수강생 라임 · 강사 핑크)와 상대(회색 반투명, `View/LessonGhost.mat`)를 같이 보여 준다. 보기 `SetView(Overlay 겹쳐 · SideBySide 나란히 · MineOnly 내 동작만)`, 색 `SetRole(강사인가)`. 그림은 `Texture`(RenderTexture)로 나오고 C가 UI 칸에 넣는다. `Resize(가로, 세로)` · `SetViewport(칸)`(화면 비율, 왼쪽 아래 0,0) · `Orbit`(돌려 보기) · `UseMocap()`(폰 3대) · `UseDance(파일)`(영상 춤) · `UseReplay(파일)`(폰 없이 폰 3대 녹화 `.tmr`을 다시 틀어 같은 3D 계산, `status`에 "녹화 재생" 표시, 끝내기 = `UseMocap()`, 단추가 생기기 전까지 F8 또는 Option/Alt+P) · `UseNothing()` · `status`(화면에 보여 줄 문구). LiveKit: 보낼 자세 = `myAvatar`, 받은 자세 = `peerAvatar.TryPush` (상대는 자세가 오는 동안에만 보인다). 입장 준비 화면의 "내 3D" 칸도 `MineOnly`로 같은 프리팹을 쓴다. 프리팹은 메뉴 `Touching > 엔진 > 3D 무대 프리팹 다시 만들기`로 만든다. 시험: `Touching > 엔진 > 3D 무대 시험 (Play 시작)` (`LessonStagePreview` = 쓰는 법 예시). 나란히 보기는 `BodycheckRetargeter.placeOffset`으로 캐릭터를 벌린다
- **녹화 재생 = 비상 대책 (#54)** — `stage.UseReplay(파일)`은 **그 녹화를 찍을 때의 보정**으로 바꿔서 튼다 (`PhoneMocap.CamerasFor(녹화)` → `LoadCamerasFrom`): ① 녹화 옆의 같은 이름 `rec_….cameras.json` ② 같은 폴더에서 이름의 시각이 녹화보다 앞선 보정 중 가장 늦은 것. `stage.UseMocap()`으로 돌아오면 지금 폰 배치의 보정으로 되돌린다. 못 찾으면 `status`에 "이 녹화의 보정 파일을 못 찾음"이 붙는다. 예전에는 가장 최근 보정으로 틀어서, 현장에서 보정을 새로 한 뒤 옛 녹화를 틀면 3D가 엉망이 됐다 (12/2 고침, 11/26 녹화 + 11/27 보정이 최신인 상태에서 확인)
  - 시연 PC 준비: `.venv/bin/python tools/replay_pack.py <녹화.tmr>` → `data/replay_pack/`에 녹화 + 짝지은 보정 2개 → 시연 PC의 녹화 폴더(빌드한 앱 = 앱 데이터 폴더의 `recordings/`)에 복사. 녹화는 참가자 자료라 git에 올리지 않는다
  - 아직 없음: 화면의 전환 단추(C, 지금은 F8 · Option/Alt+P) · 빌드한 앱에서 끝까지 해 보기
- **멈춤 · 되감기 · 느리게 (#166, C에게 넘김)** — `Remote/PoseHistory.cs`(순수 C#, 최근 자세를 시각과 함께 쌓고 앞뒤 프레임을 섞어 돌려줌) + `RemoteAvatar`(`historySec` 30초). C는 **무대의 함수만 부르면 된다** (나와 상대를 같이 움직인다): `stage.Pause()` · `Play(속도)`(1 = 그대로, 0.5 = 느리게, 2 = 빠르게) · `Rewind(초)` · `Forward(초)` · `SeekBehind(초)`(조작 막대를 끌 때, 0 = 가장 새 것) · `GoLive()`. 조작 막대에 보여 줄 값: `IsLive` · `IsPaused` · `PlaySpeed` · `Behind`(지금 몇 초 전) · `HistorySeconds`(되감을 수 있는 길이)
  - 멈춰 둔 동안은 기록이 흐르지 않는다 → 오래 멈춰 두고 설명해도 그 앞 장면이 남는다. 재생 중에는 다시 쌓인다 → 1배 재생은 "그만큼 늦은 화면"이 이어지고, 2배로 따라잡거나 `GoLive()`로 돌아온다. 가장 새 기록을 따라잡으면 스스로 실시간
  - **돌려 보는 동안에도 상대에게는 내 실시간 자세가 간다**: `myAvatar.Current` = 실시간(보낼 것), `myAvatar.Shown` = 화면에 보이는 것
  - **가리키기 (#46)**: `stage.PickJoint(화면 좌표, out 상대 것인가, out 관절)`(3D 칸을 누른 자리에서 가장 가까운 관절, `pickRadiusPx` 45 안) → `stage.Point(상대 것인가, 관절)` · `ClearPoint()`. 표시 = 관절을 따라다니는 파란 공(`pointColor` · `pointSize`, 모양은 D와 정하면 바꾼다). 드래그(돌려 보기)와 구분은 부르는 쪽이: 누른 자리에서 거의 안 움직이고 뗐을 때만 `PickJoint`. 관절 17개만 (손가락 · 발끝은 안 됨)
  - **레슨 신호 (결정 0020, #70) — 상대 화면도 같이 멈추고 같은 관절을 보이게**: 강사 쪽 `if (stage.PollSignal(signal)) { LessonSignalCodec.Encode(signal, buf); PublishData(buf, reliable: true, topic: "lesson"); }`(매 프레임 불러도 바뀔 때 + 0.5초마다만 true), 받는 쪽 `if (LessonSignalCodec.TryDecode(data, length, signal)) stage.ApplySignal(signal);`(메인 스레드에서). 가리키는 대상의 내 것 · 상대 것은 `ApplySignal`이 뒤집어 준다. **강사만 보낸다** (둘 다 보내면 서로 되돌린다). 보는 순간은 "몇 초 앞"으로 맞춰서 전송 지연만큼 어긋날 수 있다 (노트북 2대로는 아직 안 해 봄)
  - 돌려 보는 중에는 상대 연결이 끊겨도 기록에 있는 상대 자세를 계속 보여 준다
  - 한계: `내 동작만` 보기(실제 이동 반영)에서 1m 넘게 떨어진 자리로 되감으면 캐릭터가 그 자리로 가지 않고 지금 자리에서 이어 간다 (리타게터의 "입력 바뀜" 처리). 겹쳐 · 나란히 보기는 제자리라 상관없다
  - 시험: `Touching > 엔진 > 3D 무대 시험 (Play 시작)` 위 줄의 `◀ 2초 · 멈춤 · 2초 ▶ · 느리게 · 실시간` + 끄는 막대, 캐릭터 관절을 누르면 가리키기. 자동 확인(창 없이): `-executeMethod Touching.EditorTools.StageHistoryCheck.Run` → 로그의 "[기록 확인]" 줄 (무대 2개를 신호로 이어서 확인, 12/1 21개 통과). 가리킨 화면 찍기: `PlayShot … -shotPoint 7`
- **수업 기록 · 체크포인트 · 다른 곳 · 핀 (결정 0023, 제안)** — `View/LessonRecord.cs`. 무대가 필요할 때 스스로 붙인다: `stage.Record`
  - 기록: `Record.Begin()` ~ `End()` 사이에 내 동작 · 상대 동작을 `me.tpl` · `peer.tpl`로 쌓는다 (관절 좌표만, 에디터 = `data/lessons/`). `LessonSeconds` = 수업 시계
  - 체크포인트: `StartCheckpoint()` · `StopCheckpoint()`(2초보다 짧으면 null) · `Checkpoints` · `IsMarking` · `MarkingSeconds` · `OnCheckpoint`
  - 보기: `stage.ViewCheckpoint(번호)` · `stage.CloseCheckpoint()` · `stage.InCheckpoint`. 나와 상대 모두 녹화(`RemoteAvatar.ShowRecorded`) → 멈춤 · 0.5×가 둘 다에 걸린다 (`myRecorded` 기본 켬, 12/4 노트북 2대 시험 뒤. 끄면 나 = 지금 춤). `Record.Play(속도)` · `Pause()` · `Seek(초)` · `SetLoop(시작, 끝)` · `Position` · `Loops` · `CleanLoops`(다른 곳 없이 돈 바퀴)
  - 다른 곳: `Record.DiffMask`(뼈 번호 비트, `PoseCompare.BoneA/BoneB`) · `DiffCount` · `DiffWorstDeg` · `diffThresholdDeg` 15(시작값) · `diffInLive`(실시간에서도 계산). 수강생 캐릭터의 `diffMask`에도 넣는다. **사람 모양 캐릭터는 무대가 다른 뼈를 빨간 막대로 덮는다** (`LessonStage.UpdateBodyMarks` · `diffColor` · `diffRadius`, 12/4). 핀을 멈춰 보는 동안은 **옮기기 전 팔 · 다리 자리를 흰 막대 + 점**으로 (`beforeColor` · `beforeRadius`, 녹화 뼈 방향 × 캐릭터 뼈 길이로 옮기지 않은 어깨 · 골반에서 이어 그림). 확인용 `DiffBarsShown` · `BeforeDotsShown` · `BeforePosition`
  - 핀: 강사가 보는 중에 멈추고 `Record.MovePin(관절, 데이터 좌표)` → 그 순간의 핀 (`ActivePin`, `RemovePin()`). 상대에게는 `OnPinPacket`(바이트) → 받는 쪽 `ApplyPinPacket`
  - **핀 끌기 (12/4)**: `stage.BeginPinDrag(화면 좌표)`(강사 · 보는 중 · 멈춤 · 수강생 캐릭터의 팔꿈치 · 손목 · 무릎 · 발목이면 true → 그동안 돌려 보기 끄기) · `DragPin` · `EndPinDrag` · `CancelPinDrag`. **손목 · 발목을 잡으면 팔 · 다리 전체가 따라간다** (뼈 두 개 IK `SolveTwoBone`: 끝이 마우스 자리, 굽는 쪽은 지금 굽은 쪽 → 팔꿈치 · 무릎 핀도 같이, 12/4 시험에서 "들어 올리기"가 안 돼서). 팔꿈치 · 무릎은 부모 관절 → 마우스(잡은 관절을 지나 카메라를 마주 보는 평면) 방향을 데이터 좌표로 바꿔 `Record.MovePinToward(관절, 방향)`. 잡을 때는 수강생 관절만 찾는다(`PickJoint(…, peerOnly)`, 겹쳐 보기에서 내 관절이 위에 있어도) — 리타게팅은 뼈 방향만 옮기므로 뼈 길이 그대로 캐릭터 팔이 따라간다. 0.05초마다 고친다(`pinDragInterval`). **핀은 언제나 수강생 몸**: 멈춘 동안 강사 화면 = 수강생(상대) 캐릭터, 수강생 화면 = 내 캐릭터가 잡아 준 자세로 보인다. **수강생도 끌 수 있다**(자기 캐릭터, "이렇게요?") → 핀 패킷이 양쪽으로 간다(`LessonLiveKit`). 12/4 노트북 2대 시험 뒤 바꿈: 예전엔 수강생 화면에서 강사(회색) 자리에 보여 "강사 몸을 만지는" 것처럼 보였다. 흰 점선은 없다. 확인 = `LessonRecordCheck`(손목이 놓은 마우스 자리에 0.0px · 수강생 핀이 강사에게 · 옮기기 전 자리 · 빨간 막대, 12/4 56개 통과). 거울 모드에서 끌기는 시험 안 함
  - 신호: `stage.PollSignal` · `ApplySignal`이 체크포인트도 같이 맞춘다 (수강생 쪽은 같은 번호로 자기 시계에 남긴다)
  - 자동 확인(창 없이): `-executeMethod Touching.EditorTools.LessonRecordCheck.Run` → 로그의 "[수업 기록 확인]" (12/4 56개 통과, 핀 순간의 무대 그림 `data/shots/pin_before_*.png`). 서버까지: `LessonServerCheck.Run -lessonServer http://127.0.0.1:8099` (서버를 먼저 켠다, 파일 머리말 참고, 12/3 25개 통과)
  - **안 한 것**: 박자 맞추기 · 실제 폰 (노트북 2대는 12/4 가짜 폰으로 시험 중)
- `Sources/PhoneReceiver.TryPeek` **세워서 준다** (`PeekUpright`, 기본 켬) — 폰은 2D를 센서 방향(가로 1920×1440) 그대로 보내고 방향 값이 없어서, 세로로 세운 폰은 미리보기에서 사람이 옆으로 누워 보였다. 어깨·골반으로 몸통 방향을 보고 90도 단위로 돌려 준다 (카메라별, 12번 연속 같아야 바뀜). 돌린 횟수 = `PreviewTurn(cam)`, 안 돌린 값 = `TryPeekRaw`. 3D 계산(`TryTake`)은 돌리지 않는다
- **위치 맞추기 화면용 숫자 (12/4, #46, C에게)** — `CameraCalibrator`에 더했다. 계산은 `Triangulate/CalibrationView.cs`(순수 C#)
  - 걷는 동안(아직 폰 자리를 모른다 → 위에서 본 자리는 못 그린다): 폰마다 `CamConnected(번호)` · `CamSees(번호)`(지금 사람이 보이나) · `CamX(번호)`(그 폰 미리보기 화면에서 사람 가운데의 가로 자리 0~1, 안 보이면 -1) · `CamCoverage(번호)`(녹화하는 동안 지나간 칸, 비트 k = 칸 k, 칸 수 `CalibrationView.Bins` = 8) · `Coverage`(평균 0~1) · `SeenAllSeconds`(연결된 폰이 모두 동시에 본 시간, 초 — 정확도와 이어지는 숫자. 목표 = `seconds`)
  - 끝난 뒤(`State == Done`): `ResultCams`(폰 번호 · `Pos` · `Forward` · `Height`, 위에서 본 좌표 미터: x = 세계 X, y = 세계 Z, + = 정면 폰 쪽) · `WalkPath`(걸은 경로 = 그 녹화를 새 보정으로 다시 풀어 골반 자리를 이은 것, `PathReady`가 true가 되면, 30초 녹화에 약 0.01초) · `ErrorPx` · `LastCreated`
  - "지난번 위치 그대로 쓰기": `ShowExisting()` → 지금 쓰는 보정 파일의 `ResultCams` · `ErrorPx` · `LastCreated` (경로는 없다). `PhoneMocap.LoadedCamerasPath` = 그 파일 전체 경로
  - 자동 확인(창 없이): `-executeMethod Touching.EditorTools.CalibViewCheck.Run` → "[위치 맞추기 확인]" (11/27 녹화로, 12/4 11개 통과. 경로 333점 · 가로 1.5 × 세로 1.8m)
- **3D 칸 상태 문구 (12/4)**: `stage.status` = 화면에 보여 줄 짧은 말("폰 3대 · 실시간" · "카메라 위치를 먼저 맞춰 주세요" · "폰을 기다리는 중" · "녹화 재생 (폰 대신 녹화 파일)"). 보정 파일 이름 · fps 같은 개발용 값은 `stage.statusDetail`
- `Triangulate/CameraCalibrator.cs` — **Play 중에 카메라 위치 맞추기 (에디터 전용, 임시 화면)**. `PhoneMocap`이 켜질 때 같이 붙는다. F7 = 왼쪽 아래 임시 칸(키 cm 입력 + "시작 (30초)"). `Begin(키cm, 초)` → 3초 준비 → "보정용" 녹화 → `.venv/bin/python tools/calibrate.py <tmr> --height <m>` → 새 `.cameras.json`을 `PhoneMocap`에 다시 읽힌다. C가 화면에 넣을 때: `Begin` · `Cancel` · `State` · `Message` · `Remaining` · `ErrorPx`, 임시 칸은 `showOnScreen = false`. 빌드한 앱에서는 파이썬이 없어 안 된다 (C#으로 옮기는 일이 남음). 11/23 기준 단추로 끝까지 돌려 본 적은 없다
- `View/FrameRateCap.cs` — 노트북 앱(에디터 · Mac · Windows)을 60fps로 묶는다 (안 묶으면 그래픽 장치를 끝까지 써서 팬이 최고로 돈다, 11/23). 폰 빌드는 제외. 다른 코드가 `targetFrameRate`를 이미 정했으면 그대로 둔다
- `Triangulate/PhoneMocap.AddTo(go, 캐릭터)` — 코드로 붙일 때는 이걸 쓴다 (그냥 `AddComponent` 하면 켜지는 순간 캐릭터를 스스로 골라 엉뚱한 캐릭터를 잡을 수 있다)
- `View/EndToEndTest.cs` — **끝까지 연결 시험 (#41)**. 장면을 고치지 않고 캐릭터 2개(내 것·상대 것) 화면 위에 단추 3개: 진짜 3D(폰 3대 → `PhoneMocap`) · 영상 춤(`DanceClipPlayer`) · 돌려 보기 2칸(카메라를 반씩 나눠 칸마다 `OrbitView`). "내 캐릭터" = `FakePoseSource`가 움직이던 것. 에디터: `Sandbox_C` Play 중 메뉴 `Touching > 엔진 > 끝까지 연결 시험 켜기`. 통로 확인 빌드에는 자동으로 켜지고 주간 빌드에는 안 들어간다. 레슨 룸 화면(C)이 생기면 필요 없어진다
- `Remote/RemoteAvatar.cs` + `Remote/RemoteAvatar.prefab` — **상대 캐릭터 (C에게 넘김, #66)**. `avatar.TryPush(bytes, length)`(PoseCodec 280바이트 그대로) 또는 `avatar.Push(PoseFrame)`. 늦게 온 프레임은 Seq로 버리고, 화면 프레임마다 최신 1개만 적용, 다른 스레드에서 불러도 됨. 1초 안 오면 `IsConnected = false`. `character`(Humanoid + `BodycheckRetargeter`)가 없으면 막대 인형
- `Remote/FakePoseSource.cs` — 가짜 상대 (PoseCodec 바이트로 보냄, 잃어버림·늦게 도착·못 잡은 관절 섞기). `Sandbox_B`에서 시험. `OnPacket(data, length)`로 깨끗한 280바이트를 밖으로 꺼낼 수 있고(LiveKit 송신 시험용), `target` 없이도 돈다
- `TestAssets/Human_Men.fbx` · `Human_Women.fbx` — **디자이너 최종 캐릭터 (12/9)**. 프리팹 기본 = 남자, 무대 `characters` = [남자, 여자]. 뼈 이름이 달라 가져오기 설정을 새로 만들고 `CharacterImport.Fit`으로 키를 맞춘다(남 1.75m · 여 1.65m). 모델을 바꾸면 프리팹 2개를 메뉴로 다시 만든다(모델 안 번호가 바뀐다). `Test_Ybot.fbx`는 어디서도 안 쓴다 (Mixamo 시험용, 전시 빌드에 안 들어감)
- 프리팹·Sandbox_B는 손으로 만들지 않고 메뉴 `Touching > 엔진 > …`(`Editor/RemoteAvatarBuilder.cs`)로 다시 만든다. 캐릭터를 바꿀 때는 `CharacterPath`만 고친다
- 주의: 리타게터는 시작할 때 캐릭터 월드 위치를 기억한다 → Play 중에 프리팹을 옮기지 말고, 놓을 위치는 Play 전에 정한다

## 기준 답 (golden test)
- 보정·삼각측량을 옮길 때 기준 답은 팀원 Python 프로토타입(mocap.py: 가중 DLT, One Euro)
- 같은 녹화를 넣었을 때 결과 차이 1cm 이내 (W3 #38)
- `tools/fake_mocap_server.py`로 폰 없이 실시간 입력 시험 (`--drop 0.15`로 관절 빠짐)

## 주의
- 매 프레임 메모리 할당을 피한다 (배열 재사용)
- 늦은 프레임은 버린다. 50ms 묶음 기준
- 좌표: 미터, +Y 위, 오른손 좌표계 (Unity에 넣을 때 z 부호 주의)
