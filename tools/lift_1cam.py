"""카메라 1대 3D (공정한 비교): 녹화(.tmr)의 폰 한 대 RTMW 2D → MotionBERT(2D→3D 변환, Apache-2.0) → 3D CSV

3대와 입력(폰 RTMW 2D)이 같고 카메라 수만 다르다 → "카메라가 적어서 생기는 차이"만 본다 (MediaPipe는 2D 모델까지 달라서 참고용).
캡스톤 2(1~2대 → 3D 학습 모델)의 출발선이기도 하다: 지금은 공개 모델(Human3.6M로 학습)을 그대로 쓴다.

  .venv/bin/python tools/lift_1cam.py data/recordings/rec_..._A_dance.tmr                # 폰 1 → data/video3d/A_dance_rtmw1cam.csv
  .venv/bin/python tools/lift_1cam.py <녹화> --cam 2 --cameras <보정.cameras.json>       # 다른 폰 · 세계 방향 맞추기에 쓸 보정
준비: pip install torch + 모델 코드 · 가중치(64MB)를 data/models/motionbert/ 에 받아 둔다 (없으면 받는 명령을 알려 준다. git 제외)
모델: MotionBERT lite, H36M 미세조정 "global" (github.com/Walter0807/MotionBERT, Apache-2.0). 243프레임(50fps) 단위로 넣는다

출력 CSV: compare_video.py · camera_count.py와 같은 모양 (t = 녹화 묶음 시각 0초부터, COCO 이름 _x _y _z, 미터)
  - 방향: 보정 파일이 있으면 그 폰의 방향으로 세계 좌표(+Y 위)에 맞춘다. 위치는 골반을 원점 근처에 둔다 (1대는 절대 위치를 모른다)
  - 크기: 허벅지 평균을 0.42m로 맞춘다 (1대는 크기를 모른다). 비교는 각도 · 뼈 길이 흔들림으로
  - 눈 · 귀는 없다 (H36M 17점) → 빈칸
"""
import argparse
import os
import re
import sys
from functools import partial

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from calibrate import align, load  # noqa: E402
from recording import frames  # noqa: E402

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
MODEL_DIR = os.path.join(ROOT, "data", "models", "motionbert")
CODE = "https://raw.githubusercontent.com/Walter0807/MotionBERT/main/lib/model/"
WEIGHTS = "https://huggingface.co/walterzhu/MotionBERT/resolve/main/checkpoint/pose3d/FT_MB_lite_MB_ft_h36m_global_lite/best_epoch.bin"
COCO = ["nose", "left_eye", "right_eye", "left_ear", "right_ear", "left_shoulder", "right_shoulder", "left_elbow", "right_elbow",
        "left_wrist", "right_wrist", "left_hip", "right_hip", "left_knee", "right_knee", "left_ankle", "right_ankle"]
# H36M 17점 → COCO 번호 (눈 · 귀 없음)
H36M_TO_COCO = {9: 0, 11: 5, 14: 6, 12: 7, 15: 8, 13: 9, 16: 10, 4: 11, 1: 12, 5: 13, 2: 14, 6: 15, 3: 16}
CLIP = 243


def fetch():
    """받아 둔 모델 코드 · 가중치 확인. 실행 중에 바깥 코드를 받아 바로 돌리지 않는다 (받은 코드는 읽어 보고 쓴다)"""
    need = [os.path.join(MODEL_DIR, "lib", "model", n) for n in ("DSTformer.py", "drop.py")] + [os.path.join(MODEL_DIR, "best_epoch.bin")]
    missing = [f for f in need if not os.path.exists(f)]
    if missing:
        sys.exit("모델 파일이 없다. 저장소 맨 위에서 받은 뒤(코드는 읽어 보고) 다시 실행:\n"
                 f"  mkdir -p {MODEL_DIR}/lib/model && touch {MODEL_DIR}/lib/__init__.py {MODEL_DIR}/lib/model/__init__.py\n"
                 f"  for n in DSTformer.py drop.py; do curl -sfL -o {MODEL_DIR}/lib/model/$n {CODE}$n; done\n"
                 f"  curl -sfL -o {MODEL_DIR}/best_epoch.bin {WEIGHTS}")
    return need[-1]


def build_model(weights):
    import torch
    import torch.nn as nn
    sys.path.insert(0, MODEL_DIR)
    from lib.model.DSTformer import DSTformer
    m = DSTformer(dim_in=3, dim_out=3, dim_feat=256, dim_rep=512, depth=5, num_heads=8, mlp_ratio=4,
                  norm_layer=partial(nn.LayerNorm, eps=1e-6), maxlen=CLIP, num_joints=17, att_fuse=True)
    ck = torch.load(weights, map_location="cpu", weights_only=True)    # 텐서만 읽는다 (가중치 파일 안의 코드는 실행하지 않음)
    sd = {k.replace("module.", "", 1): v for k, v in ck["model_pos"].items()}
    m.load_state_dict(sd, strict=True)
    m.eval()
    return m


def coco2h36m(x):
    """(N,17,3) COCO → (N,17,3) H36M (MotionBERT dataset_wild.coco2h36m과 같음)"""
    y = np.zeros_like(x)
    y[:, 0] = (x[:, 11] + x[:, 12]) * 0.5
    y[:, 1], y[:, 2], y[:, 3] = x[:, 12], x[:, 14], x[:, 16]
    y[:, 4], y[:, 5], y[:, 6] = x[:, 11], x[:, 13], x[:, 15]
    y[:, 8] = (x[:, 5] + x[:, 6]) * 0.5
    y[:, 7] = (y[:, 0] + y[:, 8]) * 0.5
    y[:, 9] = x[:, 0]
    y[:, 10] = (x[:, 1] + x[:, 2]) * 0.5
    y[:, 11], y[:, 12], y[:, 13] = x[:, 5], x[:, 7], x[:, 9]
    y[:, 14], y[:, 15], y[:, 16] = x[:, 6], x[:, 8], x[:, 10]
    return y


def crop_scale(motion):
    """사람 상자를 [-1, 1]로 (MotionBERT crop_scale, scale_range [1,1]과 같음). 신뢰도 0인 점은 빼고 상자를 잰다"""
    res = motion.copy()
    v = motion[motion[..., 2] != 0][:, :2]
    if len(v) < 4:
        return np.zeros_like(motion)
    xmin, xmax, ymin, ymax = v[:, 0].min(), v[:, 0].max(), v[:, 1].min(), v[:, 1].max()
    s = max(xmax - xmin, ymax - ymin)
    if s == 0:
        return np.zeros_like(motion)
    xs, ys = (xmin + xmax - s) / 2, (ymin + ymax - s) / 2
    res[..., :2] = (motion[..., :2] - [xs, ys]) / s
    res[..., :2] = np.clip((res[..., :2] - 0.5) * 2, -1, 1)
    return res


def upright_turns(kp):
    """폰 2D는 센서 방향(가로) 그대로 → 골반→어깨가 화면 위를 향하는 90° 회전 수 (0~3, 시계 방향)"""
    v = []
    for f in kp:
        if min(f[[5, 6, 11, 12], 2]) < 0.3:
            continue
        v.append(((f[5, :2] + f[6, :2]) - (f[11, :2] + f[12, :2])) / 2)
    if not v:
        return 0
    dx, dy = np.median(np.array(v), axis=0)
    # 위(-y)를 향하게 만드는 시계 방향 회전 수
    if abs(dy) >= abs(dx):
        return 0 if dy < 0 else 2
    return 1 if dx < 0 else 3


def rotate_img(xy, turns, W, H):
    """시계 방향 90° × turns. 좌표와 새 (W, H)"""
    x, y = xy[..., 0].copy(), xy[..., 1].copy()
    for _ in range(turns):
        x, y, W, H = H - y, x, H, W
    out = xy.copy()
    out[..., 0], out[..., 1] = x, y
    return out, W, H


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("recording")
    ap.add_argument("--cam", type=int, default=1, help="쓸 폰 (기본 1 = 정면)")
    ap.add_argument("--cameras", help="보정 파일 (세계 방향 맞추기). 없으면 같은 회차의 _<회차>_보정 파일을 찾는다")
    ap.add_argument("--out", help="출력 CSV (기본 data/video3d/<회차>_<동작>_rtmw1cam.csv)")
    a = ap.parse_args()
    import torch

    # 1) 폰 한 대의 2D (센서 좌표) + 찍은 시각
    fr = [f for f in frames(a.recording) if f["cam"] == a.cam and f["synced"]]
    if len(fr) < 30:
        sys.exit(f"오류: 폰 {a.cam}의 프레임이 너무 적다 ({len(fr)})")
    fr.sort(key=lambda f: f["time"])
    t = np.array([f["time"] for f in fr])
    kp = np.array([f["kp"] for f in fr], dtype=np.float64)[:, :17]          # (N,17,3) 픽셀 + 신뢰도
    W, H = fr[0]["width"], fr[0]["height"]
    turns = upright_turns(kp)
    xy, Wu, Hu = rotate_img(kp[..., :2], turns, W, H)
    kp_u = np.concatenate([xy, kp[..., 2:3]], axis=2)
    kp_u[kp_u[..., 2] < 0.3, 2] = 0.0

    # 2) 50fps로 (H36M과 같은 빠르기)
    t50 = np.arange(t[0], t[-1], 1 / 50)
    k50 = np.zeros((len(t50), 17, 3))
    for j in range(17):
        for d in range(3):
            k50[:, j, d] = np.interp(t50, t, kp_u[:, j, d])
    h = coco2h36m(k50)
    h[..., 2] = np.where(h[..., 2] > 0, h[..., 2], 0)

    # 3) 243프레임씩 MotionBERT
    model = build_model(fetch())
    out = np.zeros((len(t50), 17, 3))
    with torch.no_grad():
        for s in range(0, len(t50), CLIP):
            seg = crop_scale(h[s:s + CLIP])
            pred = model(torch.from_numpy(seg[None].astype(np.float32)))[0].numpy()
            out[s:s + CLIP] = pred
    # 4) 이미지 축(오른쪽 x, 아래 y, 앞 z) → 세로로 세우기 전 센서 축 → 세계 축 (보정이 있으면)
    rot_back = (4 - turns) % 4
    cam_xyz = out.copy()
    for _ in range(rot_back):                                        # 이미지 평면에서 되돌리기 (크기 없는 방향만)
        x, y = cam_xyz[..., 0].copy(), cam_xyz[..., 1].copy()
        cam_xyz[..., 0], cam_xyz[..., 1] = -y, x
    cal = a.cameras
    m = re.search(r"_([A-Za-z])[_-]([A-Za-z]+)\.tmr$", os.path.basename(a.recording))
    if cal is None and m:
        import camera_count as cc
        cal = cc.find_file(os.path.dirname(a.recording), rf"_{m.group(1)}[_-]보정.*\.cameras\.json$")
    if cal:
        import json
        J = json.load(open(cal, encoding="utf-8"))
        R = next((np.asarray(c["R"]).reshape(3, 3) for c in J["cameras"] if c["cam"] == a.cam), None)
        world = cam_xyz @ R if R is not None else cam_xyz * [1, -1, -1]   # Rᵀ · x (행 벡터라 x @ R)
    else:
        world = cam_xyz * [1, -1, -1]
    thigh = np.nanmedian(np.concatenate([np.linalg.norm(world[:, 1] - world[:, 2], axis=1), np.linalg.norm(world[:, 4] - world[:, 5], axis=1)]))
    world = world * (0.42 / max(thigh, 1e-6))
    world = world - np.median(world[:, 0], axis=0) * [1, 0, 1]                 # 골반을 가운데로 (높이는 그대로)
    world[..., 1] -= np.percentile(np.minimum(world[:, 3, 1], world[:, 6, 1]), 5) - 0.08   # 발목을 바닥 근처로

    # 5) 녹화 묶음 시각에 맞춘다 (compare_video · camera_count와 같은 시간축)
    raw = load(a.recording, 0.0)
    Tabs, _ = align(raw, min(raw), 0.12)
    X = np.full((len(Tabs), 17, 3), np.nan)
    for hj, cj in H36M_TO_COCO.items():
        for d in range(3):
            X[:, cj, d] = np.interp(Tabs, t50, world[:, hj, d], left=np.nan, right=np.nan)
    if m:
        default = os.path.join(ROOT, "data", "video3d", f"{m.group(1)}_{m.group(2)}_rtmw1cam.csv")
    else:
        default = os.path.join(ROOT, "data", "video3d", os.path.basename(a.recording)[:-4] + "_rtmw1cam.csv")
    path = a.out or default
    os.makedirs(os.path.dirname(path), exist_ok=True)
    T = Tabs - Tabs[0]
    with open(path, "w", encoding="utf-8") as fp:
        fp.write("t," + ",".join(f"{n}_{ax}" for n in COCO for ax in "xyz") + "\n")
        for i in range(len(T)):
            fp.write(f"{T[i]:.4f}," + ",".join("" if not np.isfinite(v) else f"{v:.4f}" for v in X[i].reshape(-1)) + "\n")
    print(f"폰 {a.cam} · {len(fr)}프레임 · 세로 회전 {turns} · 보정 {os.path.basename(cal) if cal else '없음'} → {path}")


if __name__ == "__main__":
    main()
