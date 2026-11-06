# 0005. 폰 카메라 프레임 기준: 센서 원래 방향 이미지 + Stopwatch 시계

- 날짜: 2026-11-06
- 역할: A
- 상태: 확정 (자동 초점 끄기는 B와 W2에 결정)

## 무엇을 정했나
- RTMW 입력과 Frame2D 좌표·렌즈 정보·해상도의 기준 = AR Foundation **CPU 이미지(센서 원래 방향, 아이폰 1920×1440 가로)**. 화면 방향(세로·가로)과 상관없다. 화면 회전은 폰 화면에 그릴 때만 적용한다.
- 렌즈 정보는 `ARCameraManager.TryGetIntrinsics`를 **매 프레임** 읽어 그대로 넣는다 (기준 해상도가 CPU 이미지와 같아 비율 변환 없음).
- 촬영 시각은 `XRCameraFrame.timestampNs`, ClockSync Ping의 t0·t3는 **`System.Diagnostics.Stopwatch`** 로 찍는다 (같은 시계). `Time.realtimeSinceStartup`·Unix 시각은 쓰지 않는다.

## 왜 (측정: iPhone 17 Pro / iPhone18,1, AR Foundation 6.3.5, `Phone/Probe/ArCameraProbe.cs`)
| 항목 | 세로 | 가로 |
|---|---|---|
| 화면 | 1206×2622 | 2622×1206 |
| CPU 이미지 | 1920×1440 가로 | 1920×1440 가로 |
| 렌즈 기준 해상도 | 1920×1440 | 1920×1440 |
| cx, cy | 약 961, 719 | 약 961, 722 |
| 지금 − 촬영 시각 (Stopwatch) | 24~40ms, 일정 | 37ms |
- `Time.realtimeSinceStartup` − 촬영 시각 ≈ −150,614,800ms (다른 기준), CPU 이미지 시각 = 촬영 시각 (0.0ms)
- 카메라 1920×1440 @60fps, 실제 간격 평균 17.3ms
- **fx가 10초 동안 1275 → 1434 (약 12%)** 변함 → 자동 초점. 렌즈 정보를 한 번만 보내면 안 되는 근거

## 영향 (누가 무엇을 바꿔야 하나)
- A: W2 #31·#32에서 이 기준으로 구현
- B: 엔진 "카메라 위치 자동 계산"(W3)이 렌즈 고정을 가정하면 **자동 초점 끄기(`autoFocusRequested = false`)** 를 A와 정한다
- PR #80(결정 0004) 리뷰에 같은 내용으로 답함
