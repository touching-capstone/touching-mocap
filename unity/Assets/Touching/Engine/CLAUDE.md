# Engine — 3D 엔진 (주인 B)

폰 3대의 2D → 시간 맞추기 → 카메라 위치 계산 → 삼각측량 → 133점 → 17관절 + 손·발 → 캐릭터 리타게팅. 출력은 `Core.PoseFrame`.

## 손·발 (결정 0007) — 손가락을 버리지 않는다
- 지금 코드는 17관절만 쓴다 (손가락 42점·발 6점은 아직 버림). W4에 아래로 늘린다
- **1단계 (필수, W4)**: 손목·손바닥 방향(손목 + 검지·새끼 뿌리), 발 방향(엄지발가락·새끼발가락·뒤꿈치)
- **2단계 (필수, W4)**: 손가락별 펴기·굽히기 0~1 (손가락 5개 × 양손)
- **3단계 (목표, W5)**: 손가락 마디별 각도. 안 되면 2단계로 전시
- 손가락은 몸보다 떨림이 클 것 → 떨림 줄이기 기준값을 따로 둔다 (W3 실제 녹화로 측정해서 정함)
- 신뢰도 낮은 손가락은 직전 값 유지 + 신뢰도를 PoseFrame에 같이 넣는다 (받는 쪽 "확인 불가" 표시용)

## 경계
- 참조 가능: `Touching.Core` 만. App(화면) 코드를 모른다 → 화면이 바뀌어도 엔진은 그대로
- 화면이 필요한 기능은 App이 Engine을 호출하는 방향으로

## 지금 있는 코드
- `Retarget/BodycheckRetargeter.cs` — 17관절 → Unity Humanoid (몸통 기저 회전 + 팔다리 swing, 접지). 손목·발은 아직 회전 없음 (0007 1단계에서 추가)
- `Retarget/MocapJoints.cs` — 133점 → 17관절 (손·발 점은 0007에서 추가), 머리 튐 제거(HeadReach 0.45m), 뼈 최대 길이 검사, 못 잡은 관절은 부모 기준 직전 벡터 유지. 양 귀가 잠깐(6프레임 이하) 빠지면 직전 목 방향 유지, 오래 빠지면 한쪽 귀·코 대체 계산 + 학습한 차이 보정 (#28)
- `Sources/MocapStream*.cs` — mocap.py 웹소켓 수신 (개발용 입력)
- `Sources/PhoneReceiver.cs` — 폰 UDP 수신 (9870, 결정 0004, #32). 순수 C#. Ping에 받은 스레드에서 바로 Pong, Frame2D는 카메라별 최근 1개만 남김(`TryTake`), 카메라별 fps·빠짐·시계 오차·지연(`GetStatus`). 노트북 시계는 `LaptopClock.Now`(Stopwatch) 하나만 쓴다. 카메라 번호는 0~7을 받고 폰 앱은 1~3을 쓴다
- `Sources/PhoneReceiverView.cs` — 위 수신기를 켜고 상태를 화면에 보여 주는 컴포넌트. 폰 없이 시험: `python3 tools/fake_phone.py --cams 1,2,3`. 화면의 "● 녹화 시작"으로 녹화, Inspector `Replay File`에 `.tmr`을 넣으면 폰 대신 그 녹화를 튼다
- `Sources/PhoneRecording.cs` — 녹화 파일 `.tmr` 쓰기·읽기 (#117, 순수 C#). 받은 패킷을 그대로 + 받은 시각. 형식은 `shared/schema/README.md` 1-3. 저장 위치는 `data/recordings/`(git 제외). `PhoneReceiver.StartRecording` / `StopRecording` / `StartReplay`
- **시계 주의**: Frame2D.Time과 비교할 때는 `LaptopClock.Now`가 아니라 **`receiver.Now`** 를 쓴다. 다시 틀 때는 녹화 때의 시계로 흐른다 (그래야 지연·시간 묶기가 녹화 때와 똑같이 나온다)
- `Sources/PhoneReceiverPathCheck.cs` — 통로 확인 빌드(메뉴 `Touching > 빌드 > 시험용 (통로 확인)`, #125)에서만 수신기 화면을 자동으로 켠다. 주간 빌드·에디터에는 영향 없음
- 아직 없음: 50ms 프레임 묶기(3대 프레임을 같은 시각으로 맞추기) — W3 삼각측량 앞에 붙인다
- `Remote/RemoteAvatar.cs` + `Remote/RemoteAvatar.prefab` — **상대 캐릭터 (C에게 넘김, #66)**. `avatar.TryPush(bytes, length)`(PoseCodec 222바이트 그대로) 또는 `avatar.Push(PoseFrame)`. 늦게 온 프레임은 Seq로 버리고, 화면 프레임마다 최신 1개만 적용, 다른 스레드에서 불러도 됨. 1초 안 오면 `IsConnected = false`. `character`(Humanoid + `BodycheckRetargeter`)가 없으면 막대 인형
- `Remote/FakePoseSource.cs` — 가짜 상대 (PoseCodec 바이트로 보냄, 잃어버림·늦게 도착·못 잡은 관절 섞기). `Sandbox_B`에서 시험. `OnPacket(data, length)`로 깨끗한 222바이트를 밖으로 꺼낼 수 있고(LiveKit 송신 시험용), `target` 없이도 돈다
- `TestAssets/Test_Ybot.fbx` — **시험용 캐릭터** (Mixamo, 비공개 저장소 안에서만). D 캐릭터(11/20)가 오면 바꾸고, 전시 빌드 전에 빠져 있어야 한다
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
