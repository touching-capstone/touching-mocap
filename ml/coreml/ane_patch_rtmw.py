"""RTMW ONNX를 아이폰 Neural Engine(ANE)이 전부 계산할 수 있게 고친다 (#31 ANE 실험).

아이폰 17 Pro에서 MLComputePlan으로 본 결과(ANE+CPU 설정), 연산 335개 중 6개가 CPU로 빠졌고
그 6개가 계산량의 62%였다. 아래 두 가지를 결과가 똑같은 모양으로 바꾼다.

1. SPP 블록의 MaxPool 9×9, 13×13 (ANE 지원 안 함)
   → 5×5를 이어 붙인다: pool9 = pool5(pool5(x)), pool13 = pool5(pool9) (YOLOv5 SPPF와 같은 원리, 값이 정확히 같음)
2. 머리(head)의 큰 7×7 Conv (입력 채널 1024, 768 → ANE 지원 안 함. 256채널짜리는 통과)
   → 입력 채널을 CHUNK개씩 나눠 따로 Conv 한 뒤 더한다 (합성곱은 채널에 대해 더하기라 값이 같음, float 반올림 차이만)

사용: python ane_patch_rtmw.py <end2end.onnx> <out.onnx> [CHUNK=256]
고친 뒤 원본과 무작위 입력으로 출력을 비교해 출력한다. 그다음 convert_rtmw_image.py로 Core ML 변환.
"""
import sys
import numpy as np
import onnx
from onnx import helper, numpy_helper

SRC, OUT = sys.argv[1], sys.argv[2]
CHUNK = int(sys.argv[3]) if len(sys.argv) > 3 else 256

m = onnx.load(SRC)
g = m.graph
inits = {i.name: i for i in g.initializer}


def attrs(n):
    return {a.name: helper.get_attribute_value(a) for a in n.attribute}


new_nodes = []
pool_done = 0
conv_done = 0
pool5_out = {}   # SPP 입력 이름 → 5×5 결과 이름

# 1단계: 5×5 풀링 결과를 먼저 기억해 둔다 (같은 입력을 쓰는 9×9, 13×13이 이어 쓴다)
for n in g.node:
    if n.op_type == "MaxPool" and attrs(n)["kernel_shape"] == [5, 5] and attrs(n)["strides"] == [1, 1]:
        pool5_out[n.input[0]] = n.output[0]


def pool5(name_in, name_out):
    return helper.make_node("MaxPool", [name_in], [name_out], kernel_shape=[5, 5],
                            pads=[2, 2, 2, 2], strides=[1, 1], ceil_mode=0)


for n in g.node:
    a = attrs(n)
    # --- 1. 큰 MaxPool → 5×5 이어 붙이기
    if n.op_type == "MaxPool" and a["strides"] == [1, 1] and a["kernel_shape"] in ([9, 9], [13, 13]):
        x = n.input[0]
        p5 = pool5_out[x]
        if a["kernel_shape"] == [9, 9]:
            new_nodes.append(pool5(p5, n.output[0]))
        else:   # 13 = 5 → 5 → 5
            mid = n.output[0] + "_p9"
            new_nodes += [pool5(p5, mid), pool5(mid, n.output[0])]
        pool_done += 1
        continue

    # --- 2. 큰 7×7 Conv → 입력 채널 나눠서 더하기
    if n.op_type == "Conv" and n.input[1] in inits:
        w = numpy_helper.to_array(inits[n.input[1]])
        if w.shape[2:] == (7, 7) and a.get("group", 1) == 1 and w.shape[1] > CHUNK:
            cin = w.shape[1]
            parts = list(range(0, cin, CHUNK))
            split_out = [f"{n.output[0]}_in{k}" for k in range(len(parts))]
            sizes = [min(CHUNK, cin - s) for s in parts]
            new_nodes.append(helper.make_node("Split", [n.input[0]], split_out, axis=1, split=sizes))   # opset 11
            partial = []
            for k, s in enumerate(parts):
                wk = numpy_helper.from_array(w[:, s:s + CHUNK].copy(), f"{n.input[1]}_c{k}")
                g.initializer.append(wk)
                ins = [split_out[k], wk.name]
                if k == 0 and len(n.input) > 2:
                    ins.append(n.input[2])     # bias는 첫 조각에만
                out_k = f"{n.output[0]}_part{k}"
                new_nodes.append(helper.make_node("Conv", ins, [out_k], **a))
                partial.append(out_k)
            new_nodes.append(helper.make_node("Sum", partial, [n.output[0]]))
            conv_done += 1
            print(f"Conv {w.shape} → 입력 {CHUNK}채널씩 {len(parts)}조각")
            continue

    new_nodes.append(n)

for k, n in enumerate(new_nodes):   # 이름 없는 노드가 있으면 onnx2torch가 헷갈린다
    if not n.name:
        n.name = f"ane_patch_{n.op_type}_{k}"
del g.node[:]
g.node.extend(new_nodes)
# 쓰지 않게 된 큰 가중치는 지운다
used = {i for n in g.node for i in n.input}
keep = [i for i in g.initializer if i.name in used]
del g.initializer[:]
g.initializer.extend(keep)

onnx.checker.check_model(m)
onnx.save(m, OUT)
print(f"저장: {OUT} · MaxPool {pool_done}개, Conv {conv_done}개 고침")

# --- 원본과 비교 (무작위 입력 3개)
import onnxruntime as ort
a_s = ort.InferenceSession(SRC, providers=["CPUExecutionProvider"])
b_s = ort.InferenceSession(OUT, providers=["CPUExecutionProvider"])
inp = a_s.get_inputs()[0]
shape = [d if isinstance(d, int) and d > 0 else 1 for d in inp.shape]
rng = np.random.default_rng(0)
worst = 0.0
for _ in range(3):
    x = rng.standard_normal(shape).astype(np.float32)
    ra = a_s.run(None, {inp.name: x})
    rb = b_s.run(None, {inp.name: x})
    for oa, ob in zip(ra, rb):
        worst = max(worst, float(np.abs(oa - ob).max()))
        same_arg = np.mean(oa.argmax(-1) == ob.argmax(-1))
print(f"원본과 차이: 최대 {worst:.2e} · 가장 큰 칸 위치 같은 비율 {same_arg * 100:.1f}%")
