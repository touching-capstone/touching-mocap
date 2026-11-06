# Engine — 3D 엔진 (주인 B)

폰 3대의 2D → 시간 맞추기 → 카메라 위치 계산 → 삼각측량 → 133점 → 17관절 → 캐릭터 리타게팅. 출력은 `Core.PoseFrame`.

## 경계
- 참조 가능: `Touching.Core` 만. App(화면) 코드를 모른다 → 화면이 바뀌어도 엔진은 그대로
- 화면이 필요한 기능은 App이 Engine을 호출하는 방향으로

## 지금 있는 코드
- `Retarget/BodycheckRetargeter.cs` — 17관절 → Unity Humanoid (몸통 기저 회전 + 팔다리 swing, 접지)
- `Retarget/MocapJoints.cs` — 133점 → 17관절, 머리 튐 제거(HeadReach 0.45m), 뼈 최대 길이 검사, 못 잡은 관절은 부모 기준 직전 벡터 유지. 양 귀가 잠깐(6프레임 이하) 빠지면 직전 목 방향 유지, 오래 빠지면 한쪽 귀·코 대체 계산 + 학습한 차이 보정 (#28)
- `Sources/MocapStream*.cs` — mocap.py 웹소켓 수신 (개발용 입력). 폰 UDP 수신이 여기 추가될 자리

## 기준 답 (golden test)
- 보정·삼각측량을 옮길 때 기준 답은 팀원 Python 프로토타입(mocap.py: 가중 DLT, One Euro)
- 같은 녹화를 넣었을 때 결과 차이 1cm 이내 (W3 #38)
- `tools/fake_mocap_server.py`로 폰 없이 실시간 입력 시험 (`--drop 0.15`로 관절 빠짐)

## 주의
- 매 프레임 메모리 할당을 피한다 (배열 재사용)
- 늦은 프레임은 버린다. 50ms 묶음 기준
- 좌표: 미터, +Y 위, 오른손 좌표계 (Unity에 넣을 때 z 부호 주의)
