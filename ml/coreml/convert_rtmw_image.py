"""RTMW ONNX → Core ML, 입력을 '사진(RGB, 0~255)'으로 받는 버전 (#31 2단계, B 방식).

색 맞추기((값 - 평균) / 표준편차, 색마다 다름)를 모델 맨 앞에 붙인다 → 앱은 사진만 넘기면 된다.
색 순서: pipeline.json "to_rgb": true → RGB.

사용: python convert_rtmw_image.py <end2end.onnx> <out.mlpackage> [H W] [사진]
사진을 주면 원본(ONNX, 파이썬으로 색 맞추기)과 관절 위치를 비교하고, BGR로 잘못 넣었을 때도 보여 준다.
"""
import sys
import numpy as np
import onnx
import onnxruntime as ort
import torch
from onnx2torch import convert
import coremltools as ct
from PIL import Image

ONNX, OUT = sys.argv[1], sys.argv[2]
H, W = (int(sys.argv[3]), int(sys.argv[4])) if len(sys.argv) > 4 else (384, 288)
IMG = sys.argv[5] if len(sys.argv) > 5 else None
MEAN = [123.675, 116.28, 103.53]   # R, G, B
STD = [58.395, 57.12, 57.375]

m = onnx.load(ONNX)
for n in m.graph.node:              # onnx2torch 버그 우회 (convert_rtmw.py와 같음)
    while n.input and n.input[-1] == "":
        n.input.pop()
core = convert(m).eval()


class WithNormalize(torch.nn.Module):
    """사진(0~255) → 색 맞추기 → RTMW"""
    def __init__(self, net):
        super().__init__()
        self.net = net
        self.register_buffer("mean", torch.tensor(MEAN).view(1, 3, 1, 1))
        self.register_buffer("inv_std", (1.0 / torch.tensor(STD)).view(1, 3, 1, 1))

    def forward(self, x):
        return self.net((x - self.mean) * self.inv_std)


with torch.no_grad():
    traced = torch.jit.trace(WithNormalize(core).eval(), torch.rand(1, 3, H, W) * 255)

ml = ct.convert(
    traced,
    inputs=[ct.ImageType(name="image", shape=(1, 3, H, W), color_layout=ct.colorlayout.RGB, scale=1.0, bias=[0, 0, 0])],
    outputs=[ct.TensorType(name="simcc_x"), ct.TensorType(name="simcc_y")],
    convert_to="mlprogram",
    compute_precision=ct.precision.FLOAT16,
    minimum_deployment_target=ct.target.iOS17,
    compute_units=ct.ComputeUnit.ALL,
)
ml.save(OUT)
print("저장:", OUT)

if IMG:
    img = Image.open(IMG).convert("RGB")
    w, h = img.size
    cw = min(w, h * 3 // 4); ch = cw * 4 // 3
    img = img.crop(((w - cw) // 2, (h - ch) // 2, (w + cw) // 2, (h + ch) // 2)).resize((W, H))
    arr = np.asarray(img, np.float32)

    def decode(sx, sy):
        p = np.stack([sx[0].argmax(-1), sy[0].argmax(-1)], -1) / 2.0
        return p, np.minimum(sx[0].max(-1), sy[0].max(-1))

    sess = ort.InferenceSession(ONNX, providers=["CPUExecutionProvider"])
    x = ((arr - MEAN) / STD).transpose(2, 0, 1)[None].astype(np.float32)
    ref_p, ref_c = decode(*sess.run(["simcc_x", "simcc_y"], {"input": x}))

    o = ml.predict({"image": img})
    got_p, got_c = decode(o["simcc_x"], o["simcc_y"])
    vis = ref_c > 0.3
    err = np.linalg.norm(ref_p - got_p, axis=-1)[vis]
    print(f"[RGB 사진 입력] 원본과 비교: 보이는 관절 {vis.sum()}개 · 평균 {err.mean():.2f}px · 최대 {err.max():.2f}px")
    print(f"   몸 17 평균 신뢰도  원본 {ref_c[:17].mean():.3f} / 새 모델 {got_c[:17].mean():.3f}")

    bgr = Image.fromarray(arr[:, :, ::-1].astype(np.uint8))
    o2 = ml.predict({"image": bgr})
    b_p, b_c = decode(o2["simcc_x"], o2["simcc_y"])
    err2 = np.linalg.norm(ref_p - b_p, axis=-1)[vis]
    print(f"[일부러 BGR로 넣으면] 평균 {err2.mean():.2f}px · 최대 {err2.max():.2f}px · 몸 평균 신뢰도 {b_c[:17].mean():.3f}")
