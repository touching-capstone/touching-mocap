# 0005. 폰 RTMW 실행 방식: Sentis (GPUCompute) + RTMW-m

- 날짜: 2026-11-06
- 역할: A
- 상태: 확정 (W2 #31에서 카메라 포함 fps로 재확인) · **아이폰 부분은 [0008](0008-phone-inference-coreml.md)로 바뀜** (Core ML + RTMW-l 384×288). 안드로이드·에디터는 그대로

## 무엇을 정했나
- 폰에서 RTMW는 **Unity Sentis**(`com.unity.ai.inference` 2.2.1), 백엔드 **GPUCompute**로 실행한다.
- 모델: **RTMW-m** 256×192 (133점). 받는 법: `unity/Assets/StreamingAssets/Models/README.md`
- RTMW-s, 입력 해상도 낮추기, ONNX Runtime·LiteRT는 예비로 둔다.

## 측정 (#27, `Phone/Benchmark/RtmwBenchmark.cs`)
빈 입력(1×3×256×192) · 워밍업 10회 후 100회 · 시간 = 입력 넣기 ~ 출력 읽기 완료

| 기기 | 방식 | 중앙값 | p90 | 넣기 / 계산·읽기 | fps |
|---|---|---|---|---|---|
| **iPhone 18,1** | **Sentis GPUCompute** | **19.8ms** | 19.9ms | 0.2 / 19.6ms | **약 51** |
| MacBook Pro 18.4 (에디터) | Sentis GPUCompute | 33.1ms | 33.3ms | 0.7 / 32.3ms | 약 30 |
| MacBook Pro 18.4 (에디터) | Sentis CPU | 53.1ms | — | — | 약 19 |

**이 숫자에 빠진 것:** 카메라 영상 받기·자르기·줄이기(전처리), 결과 → 좌표(후처리), 사람 찾기(검출), 출력이 맞는지 확인, 다른 기기(오래된 아이폰·안드로이드), 30분 발열. → 실제 앱 fps는 더 낮다. W2 #31·W3에서 확인.

## 왜 (다른 선택지와 비교)
- 목표(폰 1대 20fps = 50ms)에 모델만으로 약 30ms 여유가 있다.
- Sentis는 Unity 패키지라 iOS·Android를 같은 코드로 빌드한다. ONNX Runtime·LiteRT는 네이티브 플러그인 연결이 필요해 W1~W2 비용이 크다. 목표를 넘으므로 따로 측정하지 않았다.
- CPU는 Mac에서 GPU보다 1.6배 느려 아이폰 CPU는 측정하지 않았다.

## 느려지면 (순서)
① 입력 해상도 낮추기 → ② RTMW-s (`rtmw-dw-m-s`, 62MB) → ③ LiteRT로 NPU

## 영향
- 모두: `unity/Packages/manifest.json`에 Sentis 추가 (Unity를 열면 자동 설치)
- 모두: `unity/.gitignore`에 `*.onnx`·`*.sentis`·`*.tflite`와 그 `.meta` 제외 추가
- iOS 빌드: Xcode 26에서 Unity 프로젝트가 `User Script Sandboxing`·`Module Verifier` 때문에 실패 → `Phone/Editor/IosBuildFix.cs`가 빌드 때 자동으로 끈다
