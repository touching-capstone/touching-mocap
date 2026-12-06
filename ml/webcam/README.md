# ml/webcam — 웹캠 보내기 (폰 1대 + 웹캠 2대 계획, #216)

웹캠 화면 → RTMW-l 384×288 (폰과 같은 모델) → 관절 좌표를 폰처럼 노트북 앱으로 보내는 프로그램을 만들기 위한 폴더. 지금은 속도 측정만 있다.

- 프로그램은 하나다. 계산기만 컴퓨터에 맞춰 고른다: 맥 = Core ML(Neural Engine, 폰과 같은 ANE용 모델) · Windows = ONNX Runtime + DirectML.
- 모델 파일은 git에 올리지 않는다. 받는 법은 [`ml/coreml/README.md`](../coreml/README.md) (RTMW-l 384×288).

## 속도 재기 (`bench_rtmw.py`, 웹캠·Unity 없이 모델만)

**맥** (아이폰 모델 변환에 쓰던 환경 그대로):
```bash
~/.venvs/touching-coreml/bin/python ml/webcam/bench_rtmw.py
```

**Windows (시연 PC)**: Python 3.11(64비트)을 깔고, Git Bash에서
```bash
cd /d/touching-mocap
py -3.11 -m venv .venv
.venv/Scripts/pip install onnxruntime-directml numpy
.venv/Scripts/python ml/webcam/bench_rtmw.py
```
- onnx는 `unity/Assets/Touching/Phone/Models/rtmw-l-384x288.onnx` → `data/models/rtmw-l-384/end2end.onnx` 순서로 찾는다. 다른 곳이면 `--onnx <파일>`.
- 재는 동안 Unity Play는 멈춰 둔다 (그래픽카드를 같이 쓰면 숫자가 흔들림).

## 지금까지 숫자 (모델 계산만, 60fps = 16.7ms)
| 컴퓨터 · 방법 | 1장 | 2장 | 3장 |
|---|---|---|---|
| 맥북 M1 Max · Core ML Neural Engine (차례로) | 6.3ms | 12.4ms | 18.7ms |
| 맥북 M1 Max · ONNX Runtime + Core ML (묶어서) | 17.4ms | 26.6ms | 41.5ms |
| 시연 PC RTX 5070 · Unity Sentis (묶어서, 에디터) | 15.7ms | 18.9ms | 20.4ms |
| 시연 PC RTX 5070 · ONNX Runtime + DirectML | ? | ? | ? |
