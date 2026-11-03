# Phone (폰 앱) — 주인 A

카메라 영상 → RTMW 2D 관절(133점) → 노트북으로 전송.

할 일
- 카메라: AR Foundation (ARKit/ARCore) — 렌즈 정보(intrinsics)와 촬영 시각을 같이 얻기 위해
- RTMW 실행: `com.unity.ai.inference`(Sentis) 우선 시험 → 느리거나 안 되면 ONNX Runtime / LiteRT
- QR 스캔 → 노트북 주소·포트·세션 코드
- UDP 전송 + 시계 맞추기(ping/pong)

참조 가능: `Touching.Core` 만. (Engine·App 코드는 쓸 수 없음 — 폰 앱을 가볍고 독립적으로 유지)
네임스페이스: `Touching.Phone`
