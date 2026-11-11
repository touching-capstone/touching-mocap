# 아이폰용 RTMW Core ML 모델 만들기 (#31 · 결정 0008)

아이폰 앱(`Phone/Pose/RtmwCoreMLRunner`)은 `unity/Assets/StreamingAssets/Models/rtmw-l-384x288-img.mlmodelc`를 불러온다.
**이 파일은 git에 없다** (용량이 커서). 아이폰으로 빌드하는 Mac마다 아래 순서로 한 번 만든다. 약 5~10분.

## 결과 (iPhone 17 Pro, 11/11 측정)
| 모델 | 계산 장치 | 모델 평균 | fps |
|---|---|---|---|
| 원본 그대로 | `.all` | 33ms (들쭉날쭉) | 22 |
| 원본 그대로 | ANE+CPU | 20ms | 30 |
| **ANE용으로 고친 모델 (지금)** | **ANE+CPU (기본값)** | **9.7ms** | **60** |

원본은 연산 6개(SPP MaxPool 9·13, 머리의 큰 7×7 Conv 2개, 계산량 62%)가 Neural Engine에서 빠져 CPU로 갔다.
`ane_patch_rtmw.py`가 이걸 결과가 같은 모양으로 바꾼다 (원본과 관절 차이 평균 0.08px).

## 순서 (Mac)
```bash
# 1. 파이썬 환경 (저장소 밖, 한 번만)
python3 -m venv ~/.venvs/touching-coreml
~/.venvs/touching-coreml/bin/pip install onnx numpy torch onnx2torch coremltools onnxruntime pillow

# 2. 원본 RTMW-l 384×288 받기 (OpenMMLab 공식, Apache-2.0, 약 230MB) → data/ (git 제외)
mkdir -p data/models/rtmw-l-384 && cd data/models/rtmw-l-384
curl -LO https://download.openmmlab.com/mmpose/v1/projects/rtmw/onnx_sdk/rtmw-dw-x-l_simcc-cocktail14_270e-384x288_20231122.zip
unzip -o rtmw-dw-x-l_simcc-cocktail14_270e-384x288_20231122.zip   # → end2end.onnx

# 3. ANE용으로 고치기 (마지막 줄 "원본과 차이: 최대 1e-6 수준 · 같은 비율 100%"면 정상)
~/.venvs/touching-coreml/bin/python ../../../ml/coreml/ane_patch_rtmw.py end2end.onnx end2end-ane.onnx

# 4. Core ML로 변환 (사진 입력, 색 맞추기 포함) → 앱용으로 컴파일
~/.venvs/touching-coreml/bin/python ../../../ml/coreml/convert_rtmw_image.py end2end-ane.onnx rtmw-l-384x288-img.mlpackage
xcrun coremlcompiler compile rtmw-l-384x288-img.mlpackage .

# 5. 앱에 넣기 (이름 그대로)
cp -R rtmw-l-384x288-img.mlmodelc ../../../unity/Assets/StreamingAssets/Models/
```
- 4번에 사람 사진 경로를 덧붙이면(`... .mlpackage 384 288 사진.jpg`) 원본과 관절 위치를 비교해 출력한다.
- 확인: 앱 아래 노란 글씨에 `연산 계획 ANE 347 · GPU 0 · CPU 0`, 모델 약 10ms면 정상.
- 빌드하는 Mac에 이 파일이 없으면 앱에 "모델 불러오기 실패"가 뜬다.

## 파일
| 파일 | 하는 일 |
|---|---|
| `ane_patch_rtmw.py` | ONNX를 Neural Engine이 전부 계산할 수 있게 고침 (MaxPool 9·13 → 5×5 이어 붙이기, 큰 7×7 Conv → 입력 256채널씩 나눠 더하기) |
| `convert_rtmw_image.py` | ONNX → Core ML. 입력을 사진(RGB 0~255)으로 받고 색 맞추기를 모델 앞에 붙임 |
