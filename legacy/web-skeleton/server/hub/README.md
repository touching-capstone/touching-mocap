# server/hub — 실시간 중계 + 시계 동기화

| 항목 | 내용 |
|---|---|
| 파이프라인 단계 | 중계·동기화, 공유 |
| 코어 기술 | 1, 3 |
| 입력 | capture의 `Frame2D`, engine의 `Pose3D` |
| 출력 | engine으로 2D 전달, viewer로 3D 전달, 강사·학생 방 관리 |
| 기술 | WebSocket, 서버 시계 동기화(NTP 방식), HTTPS |
| 담당 | A |
| 마일스톤 | C1-2, C1-5 |

## 완료 기준
- 기기별 시계 오프셋을 맞춰 3대의 동기화 오차가 1프레임(33ms) 이내
- 밀리는 프레임은 쌓지 않고 버린다 (지연 누적 방지)
- 강사·학생 방 단위로 3D와 영상통화를 연결한다

## 참고
- MediaPipe 프로토타입의 중계·시계 동기화 코드는 태그 `prototype-mediapipe`의 `server/hub/server.js`, `apps/web/js/net.js`에 있다. 필요하면 가져와서 쓴다.
