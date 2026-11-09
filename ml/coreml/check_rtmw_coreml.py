"""실제 사람 사진으로 원본(ONNX) vs Core ML 관절 위치 비교 (픽셀 단위).

사용: python check_rtmw_coreml.py <원본.onnx> <변환.mlpackage> <사진> [세로 가로]
사진은 data/ 처럼 git 밖에 둔다 (참가자 사진을 올리지 않는다).
"""
import sys
import numpy as np
import onnxruntime as ort
import coremltools as ct
from PIL import Image

ONNX, MLPKG, IMG = sys.argv[1], sys.argv[2], sys.argv[3]
H, W = (int(sys.argv[4]), int(sys.argv[5])) if len(sys.argv) > 5 else (256, 192)
MEAN = np.array([123.675, 116.28, 103.53], np.float32)
STD = np.array([58.395, 57.12, 57.375], np.float32)

# 사진을 3:4(세로)로 가운데 자르고 192×256으로 줄임
img = Image.open(IMG).convert("RGB")
w, h = img.size
cw = min(w, h * 3 // 4); ch = cw * 4 // 3
img = img.crop(((w - cw) // 2, (h - ch) // 2, (w + cw) // 2, (h + ch) // 2)).resize((W, H))
x = ((np.asarray(img, np.float32) - MEAN) / STD).transpose(2, 0, 1)[None]

def decode(sx, sy):
    # SimCC: 최댓값 칸 / 2 = 픽셀 위치, 최댓값 = 신뢰도
    px = sx[0].argmax(-1) / 2.0; py = sy[0].argmax(-1) / 2.0
    conf = np.minimum(sx[0].max(-1), sy[0].max(-1))
    return np.stack([px, py], -1), conf

sess = ort.InferenceSession(ONNX, providers=["CPUExecutionProvider"])
ref = decode(*sess.run(["simcc_x", "simcc_y"], {"input": x}))
ml = ct.models.MLModel(MLPKG)
o = ml.predict({"input": x})
got = decode(o["simcc_x"], o["simcc_y"])

err = np.linalg.norm(ref[0] - got[0], axis=-1)
names = ["몸 17", "발 6", "얼굴 68", "왼손 21", "오른손 21"]
ranges = [(0, 17), (17, 23), (23, 91), (91, 112), (112, 133)]
print("원본 신뢰도 > 0.3 인 관절만 (= 모델이 '보인다'고 한 관절)")
for name, (a, b) in zip(names, ranges):
    m = ref[1][a:b] > 0.3
    if m.sum() == 0:
        print(f"  {name}: 보이는 관절 없음"); continue
    e = err[a:b][m]
    print(f"  {name}: 보이는 {m.sum()}개 · 평균 차이 {e.mean():.2f}px · 최대 {e.max():.2f}px ({W}×{H} 기준)")
print(f"몸 17 신뢰도  원본 {ref[1][:17].round(2)}")
print(f"             CoreML {got[1][:17].round(2)}")
J = ["코","왼눈","오른눈","왼귀","오른귀","왼어깨","오른어깨","왼팔꿈치","오른팔꿈치","왼손목","오른손목","왼엉덩이","오른엉덩이","왼무릎","오른무릎","왼발목","오른발목"]
print("몸 관절별 (신뢰도 > 0.3):")
for i in range(17):
    if ref[1][i] > 0.3: print(f"  {J[i]:6s} 신뢰도 {ref[1][i]:.2f} · 차이 {err[i]:.1f}px")
