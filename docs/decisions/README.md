# 결정 기록

형식·알고리즘·라이브러리·기준값을 **정하거나 바꿀 때** 한 장씩 남긴다.
각자의 Claude는 서로의 대화를 볼 수 없으므로, "왜 이렇게 했는지"는 여기에만 남는다.

- 파일 이름: `NNNN-짧은-제목.md` (번호는 1씩 증가)
- 바꿀 때는 기존 파일을 고치지 않고 새 파일을 쓰고, 기존 파일의 상태를 "대체됨 → NNNN"으로 바꾼다

## 양식

```
# NNNN. 제목

- 날짜: YYYY-MM-DD
- 역할: A / B / C
- 상태: 확정 | 시험 중 | 대체됨 → NNNN

## 무엇을 정했나

## 왜 (다른 선택지와 비교)

## 영향 (누가 무엇을 바꿔야 하나)
```

## 목록

| 번호 | 제목 | 상태 |
|---|---|---|
| 0001 | [Unity 6 프로젝트 하나에서 폰 앱·노트북 앱 빌드](0001-unity6-single-project.md) | 확정 |
| 0002 | [상대에게는 영상이 아니라 17관절을 LiveKit 데이터로](0002-livekit-pose-packet.md) | 확정 |
| 0003 | [LiveKit Unity SDK v2.1.1 고정 + 개발은 로컬 LiveKit 서버](0003-livekit-sdk-version-local-server.md) | 확정 |
| 0004 | [폰 → 노트북 2D 전송: 709바이트 UDP + 시계 맞추기](0004-frame2d-udp.md) | 확정 |
| 0005 | [폰 RTMW 실행 방식: Sentis (GPUCompute) + RTMW-m](0005-phone-inference-sentis.md) | 확정 (아이폰은 0008로) |
| 0006 | [폰 카메라 프레임 기준: 센서 원래 방향 이미지 + Stopwatch 시계](0006-phone-camera-frame-basis.md) | 확정 |
| 0007 | [손·발을 버리지 않는다: 손가락 펴기·굽히기 필수, 마디까지 목표](0007-hands-fingers.md) | 확정 (기준값은 W3 측정 후) |
| 0008 | [아이폰 RTMW는 Core ML(Neural Engine) + RTMW-l 384×288, 그 외는 Sentis](0008-phone-inference-coreml.md) | 제안 (B 확인) |
| 0009 | [정면 폰을 웹캠 대신 쓰고, 입장 전에는 폰 3대 영상을 미리 본다](0009-phone-video-preview-call.md) | 시험 중 (#102 측정 후 확정) |
| 0010 | [앱 서버: Spring Boot 4 + LiveKit Java SDK 토큰 발급, Unity는 HttpClient](0010-app-server-token-api.md) | 확정 |
| 0011 | [폰 3대 → 실시간 3D: 보간으로 묶고, 빛이 만나는 점으로 삼각측량, 카메라 위치는 파이썬 도구](0011-realtime-3d-triangulation.md) | 시험 중 (11/16 진짜 데이터 후 확정) |
| 0012 | [폰 연결은 인사(HELLO) 하나로: 확인 번호 → 승인 + 세션 번호](0012-phone-hello.md) | 제안 (A·C 연결 후 확정) |
| 0013 | [노트북 앱 화면은 UI Toolkit (UXML + USS), 디자인 값은 Figma에서 읽어 그대로](0013-desktop-ui-toolkit.md) | 확정 |
| 0015 | [영상통화 음성도 정면 폰 마이크로: 폰 → 내 노트북(TCP 9872) → LiveKit](0015-phone-mic-call-audio.md) | **보류** (12/4까지는 노트북 마이크, 12/4 뒤 선택) |
| 0016 | [영상 → 3D는 MediaPipe로, 미리 변환해서 재생한다](0016-video-to-3d-mediapipe.md) | 시험 중 (#162, 11/24 멘토링 뒤 확정) |
| 0017 | [한 카메라만 본 몸 관절은 시선 + 뼈 길이로 채운다](0017-single-view-fill.md) | 시험 중 (Unity 재생 확인 후) |
| 0018 | [가장 늦은 카메라를 기다리지 않고 묶는다 (늦은 카메라는 이어서 짐작)](0018-bundle-dont-wait-slowest.md) | 시험 중 (11/27 촬영에서 씀, 화면 지연은 아직 안 잼) |
| 0019 | [폰 영상 받기(TCP 9871) + 실험 녹화 때만 정면 영상 저장](0019-phone-video-receive-experiment-save.md) | 시험 중 (저장은 실험용 예외) |
| 0020 | [레슨 신호: 멈춤 · 되감기 · 가리키기를 "지금 상태" 16바이트로 보낸다](0020-lesson-signal.md) | 시험 중 (노트북 2대 확인 전) |
| 0021 | [손은 "손바닥 뒤집힘 + 주먹"만 한다 (손가락 하나하나는 미룬다) · PoseCodec v2](0021-hand-flip-fist.md) | 시험 중 (폰 앞에서 주먹 · 뒤집기 확인 전, 0007 범위 줄임) |
| 0022 | [로그인·레슨 방: 가입·로그인 + 6자리 방 코드 + 이름, DB는 H2 파일](0022-login-lesson-room.md) | 확정 |
| 0023 | [수업 기록 · 체크포인트 · 다른 곳 · 핀 (관절 좌표만 기록, 서버에 저장)](0023-lesson-record-checkpoint.md) | 시험 중 (12/4 합침, 노트북 2대 확인 전) |
| 0024 | [앱 서버는 Railway에 올려 https로 쓴다 (노트북 서버는 예비)](0024-app-server-railway.md) | 시험 중 (전시장 인터넷 · DB 유지 · 비용 확인 후 확정) |
| 0025 | [학생 카메라는 폰 1대 + 웹캠 2대, 웹캠은 노트북의 Python 프로그램이 Frame2D로](0025-phone1-webcam2.md) | 시험 중 (12/8 리허설 확인 후 확정) |
| 0026 | [몸 동작 다듬기: 다리 펴기 · 무릎 경첩 · 어깨 으쓱 · 발 방향 · 손 부드럽게 + PoseCodec v3](0026-body-detail-codec-v3.md) | 시험 중 (12/9 스튜디오에서 눈으로 확인, 숫자 확인 전) |
| 0027 | [손바닥 방향은 카메라마다 따로 견줘 정한다 · 어깨 평소 높이 재는 법](0027-palm-vote-shoulder.md) | 시험 중 (12/17 녹화로 확인, 사람 앞에서 확인 전) |
