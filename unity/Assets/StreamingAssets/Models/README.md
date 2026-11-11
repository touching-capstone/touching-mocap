# RTMW 모델 파일 받는 법 (git에 안 올림)

용량이 커서 각자 받는다. 정리: A 범관 (#27)

## 받을 파일
| 모델 | 용도 | 주소 |
|---|---|---|
| **RTMW-m** (256×192, 133점) | 기본 | https://download.openmmlab.com/mmpose/v1/projects/rtmw/onnx_sdk/rtmw-dw-l-m_simcc-cocktail14_270e-256x192_20231122.zip |
| RTMW-s (256×192, 133점) | 느릴 때 예비 | https://download.openmmlab.com/mmpose/v1/projects/rtmw/onnx_sdk/rtmw-dw-m-s_simcc-cocktail14_270e-256x192_20231122.zip |

- 출처: MMPose 공식 ONNX (rtmlib `wholebody.py`의 lightweight 모드와 같은 파일). Apache-2.0
- 파일 이름의 `l-m`은 l 모델에서 m으로 증류했다는 뜻 = RTMW-m
- 입력 `1×3×256×192`(세로×가로), 출력 SimCC x·y

## 넣는 곳 · 이름
zip을 풀어 안의 `end2end.onnx`를 다음 이름으로 바꿔 넣는다.

| 파일 | 위치 |
|---|---|
| `rtmw-m-256x192.onnx` | `unity/Assets/Touching/Phone/Models/` |
| `rtmw-s-256x192.onnx` | `unity/Assets/Touching/Phone/Models/` |

- Sentis는 `Assets/` 안의 onnx만 모델로 불러온다 (StreamingAssets 폴더는 불러오지 않음). 그래서 측정 단계에서는 위 폴더를 쓴다.
- 폰 앱에서 파일로 불러오게 바꾸면 `.sentis`로 변환해 이 폴더(`StreamingAssets/Models/`)에 둔다. 그때 이 문서를 고친다.
- `*.onnx`는 git에서 제외되어 있다. 같이 생기는 `.onnx.meta`도 커밋하지 않는다.

## 아이폰 Core ML 모델 (지금 쓰는 것, #31 · 결정 0008)
`rtmw-l-384x288-img.mlmodelc` — 만드는 법은 [`ml/coreml/README.md`](../../../../ml/coreml/README.md). 이 폴더에 넣고 git에는 올리지 않는다.
