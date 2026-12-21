"""복습용 강사 동작 사본 만들기 (12/17): 안무가 수업 기록(원본은 읽기만)에서 강사 춤만 전시에서 확정한 방법으로 다듬어 새 폴더에 쓴다.
앱은 폴더에 refined 파일이 있으면 다시 다듬지 않고 그대로 튼다. 수강생 동작(peer.tpl) · 시도 기록 · 핀은 넣지 않는다.

  .venv/bin/python tools/refine_lesson.py data/lessons/lesson_20261210_182141 <새 폴더> --checkpoint 1
"""
import argparse, json, os, struct, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from exhibit_teacher import FPS, make_clip, packet

EDGE = 1.0                                       # 앱이 구간 앞뒤 0.5초를 더 읽는다

p = argparse.ArgumentParser(); p.add_argument("src"); p.add_argument("dst"); p.add_argument("--checkpoint", type=int, action="append")
a = p.parse_args()
if os.path.exists(a.dst):
    sys.exit("이미 있는 폴더예요: " + a.dst)
d = json.load(open(os.path.join(a.src, "checkpoints.json"), encoding="utf-8"))
if d["teacherTrack"] != "me.tpl":
    sys.exit("강사 쪽에서 남긴 수업만 됩니다")
head = open(os.path.join(a.src, "me.tpl"), "rb").read(16)
cps = [c for c in d["checkpoints"] if not a.checkpoint or c["number"] in a.checkpoint]
out, seq, last = bytearray(), 0, -1.0
for c in sorted(cps, key=lambda c: c["startSec"]):
    s, e = c["startSec"] - EDGE, c["endSec"] + EDGE
    if s <= last:
        sys.exit("구간이 겹쳐요")
    X, F, ok, H, hu = make_clip(a.src, s, e)
    i, j = int(EDGE * FPS), len(X) - int(EDGE * FPS)
    X -= X[i:j, 0].mean(0) * [1, 0, 1]           # 춤추는 자리의 가운데 = 원점
    for k in range(len(X)):
        t = s + k / FPS
        out += struct.pack("<f", t) + packet(seq, t, X[k], F[k], ok[k], H[k], hu[k]); seq += 1
    last = e
    c["pins"] = []
size = struct.unpack_from("<H", head, 6)[0]
assert head[:4] == b"TPL1" and size == 350 and len(out) == seq * size, (head, size)
os.makedirs(a.dst)
open(os.path.join(a.dst, "me.tpl"), "wb").write(head + out)
json.dump({**d, "checkpoints": cps, "attempts": []}, open(os.path.join(a.dst, "checkpoints.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
open(os.path.join(a.dst, "refined"), "w").write("tools/refine_lesson.py\n")
print(f"만들었어요: {a.dst} · 구간 {len(cps)}개 · {seq}칸")
