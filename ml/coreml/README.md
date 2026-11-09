# ml/coreml — RTMW를 아이폰 Core ML(Neural Engine)로 변환 (주인 A)

결정: `docs/decisions/0008-phone-inference-coreml.md`. 모델 파일(.onnx, .mlpackage)은 git에 올리지 않는다.

## 준비 (Mac, 한 번만)
```bash
python3 -m venv .venv
.venv/bin/pip install "torch==2.7.0" "torchvision==0.22.0" onnx onnx2torch coremltools onnxruntime numpy pillow
```
- torch는 **2.7.0**으로 고정: coremltools 9.0이 검증한 마지막 버전 (최신 torch는 경고가 나고 오류 위험)

## 원본 모델 받기 (MMPose 공식 ONNX, Apache-2.0)
| 모델 | 주소 |
|---|---|
| RTMW-l 384×288 (아이폰 기본) | https://download.openmmlab.com/mmpose/v1/projects/rtmw/onnx_sdk/rtmw-dw-x-l_simcc-cocktail14_270e-384x288_20231122.zip |
| RTMW-l 256×192 | https://download.openmmlab.com/mmpose/v1/projects/rtmw/onnx_sdk/rtmw-dw-x-l_simcc-cocktail14_270e-256x192_20231122.zip |
| RTMW-m 256×192 (안드로이드·에디터 Sentis) | `unity/Assets/StreamingAssets/Models/README.md` |

zip 안의 `end2end.onnx`가 모델이다.

## 변환
```bash
.venv/bin/python convert_rtmw.py <end2end.onnx> rtmw-l-384x288.mlpackage 384 288
```
- 숫자 두 개 = 입력 세로·가로. 생략하면 256 192
- 끝에 무작위 입력으로 원본과 비교한 결과가 나온다 (무작위라 "관절 위치 같은 비율"이 낮게 나올 수 있음 → 아래 사진 확인이 진짜)
- onnx2torch 버그 우회가 들어 있다: `Clip`의 끝 빈 입력('')을 지운다 (뜻은 같음)

## 변환이 맞는지 확인 (사람 사진)
```bash
.venv/bin/python check_rtmw_coreml.py <end2end.onnx> rtmw-l-384x288.mlpackage <전신 사진> 384 288
```
- 원본 신뢰도 0.3 넘는 관절의 위치 차이(px). 1px 안쪽이면 정상
- 사진은 `data/`처럼 git 밖에 둔다

## 아이폰 속도 재기 (코드 없이)
1. 아이폰 연결 (케이블 또는 같은 Wi-Fi, 잠금 해제)
2. `.mlpackage`를 Xcode로 열기 → **Performance** 탭 → **+** → 기기, Compute Units **All** → Run Test
3. **Prediction (Median)** ms와 Compute Unit Mapping(Neural Engine 칸 비율)을 기록 → 0008 표에 추가

## 기록 (2026-11-09, iPhone 17 Pro, iOS 27.0.1)
| 모델 | 입력 | Prediction | Neural Engine |
|---|---|---|---|
| RTMW-m | 256×192 | 4.01ms | 290/292 |
| RTMW-l | 256×192 | 7.29ms | 329/333 |
| RTMW-l | 384×288 | 8.42ms | 327/333 |
