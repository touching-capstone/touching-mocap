"""춤 영상 하나(카메라 1대) → 3D 관절 CSV. Unity DanceClipPlayer가 그대로 재생한다 (#162).

사용:  .venv/bin/python tools/video_to_3d.py <영상.mp4> [-o 출력.csv] [--model mediapipe|rtmw3d]

- 모델 (기본 mediapipe):
  - mediapipe: MediaPipe Pose Landmarker heavy (몸 33점, Apache-2.0). 이 맥에서 19초 영상 7초. 손가락 없음.
    처음 실행할 때 내려받는다 (30MB, data/models/mediapipe/).   준비: pip install mediapipe
  - rtmw3d: RTMW3D-x (133점, 손가락 포함). 깊이가 약해서 뼈 길이 조건으로 다시 계산한다. 19초 영상 1분.
    처음 실행할 때 내려받는다 (450MB, ~/.cache/rtmlib).          준비: pip install rtmlib onnxruntime
  - 11/21 같은 영상 비교: mediapipe가 골반·어깨 회전과 팔의 앞뒤가 더 사람답게 나온다 (뼈 길이 흔들림 9.5% vs 13%).
- 출력 CSV: 열 `t, <관절>_x, _y, _z`(미터). +x 화면 오른쪽, +y 위, +z 카메라 쪽. 바닥이 y = 0.
  mocap.py 녹화 CSV와 같은 모양이라 Unity `MocapJoints.ClipFromCsv`가 읽는다. 모델에 없는 점은 빈칸.
- 한계: 카메라 1대라 앞뒤 깊이는 모델의 추정이다. 옆에서 보면 폰 3대보다 덜 정확하다.
  사람이 카메라 쪽으로 걸어오고 멀어지는 이동은 담지 않는다 (좌우·위아래 이동만).
- 영상과 결과는 커밋하지 않는다 (`data/`는 git 제외). 시연에는 우리가 직접 찍은 영상만 쓴다.
"""

from __future__ import annotations

import argparse
import sys
import time
from pathlib import Path

import numpy as np

BODY = [
    "nose", "left_eye", "right_eye", "left_ear", "right_ear",
    "left_shoulder", "right_shoulder", "left_elbow", "right_elbow", "left_wrist", "right_wrist",
    "left_hip", "right_hip", "left_knee", "right_knee", "left_ankle", "right_ankle",
]
FEET = ["left_big_toe", "left_small_toe", "left_heel", "right_big_toe", "right_small_toe", "right_heel"]
NAMES = (BODY + FEET + [f"face_{i}" for i in range(68)]
         + [f"left_hand_{i}" for i in range(21)] + [f"right_hand_{i}" for i in range(21)])
assert len(NAMES) == 133

L_SH, R_SH, L_EL, R_EL, L_WR, R_WR = 5, 6, 7, 8, 9, 10
L_HIP, R_HIP, L_KN, R_KN, L_AN, R_AN = 11, 12, 13, 14, 15, 16
# rtmlib 0.0.16은 깊이를 입력 높이(384)로 나누어 풀지만, 모델은 깊이 칸 288로 학습했다
# (mmpose projects/rtmpose3d: codec input_size = (288, 384, 288)) → 깊이 차이에 384/288을 곱해야 미터가 된다
DEPTH_FIX = 384.0 / 288.0
# 길이가 변하지 않아야 하는 뼈 (픽셀 → 미터 비율을 찾는 데 쓴다)
BONES = [(L_SH, L_EL), (L_EL, L_WR), (R_SH, R_EL), (R_EL, R_WR),
         (L_HIP, L_KN), (L_KN, L_AN), (R_HIP, R_KN), (R_KN, R_AN), (L_SH, R_SH), (L_HIP, R_HIP)]


def pick_person(k2: np.ndarray, sc: np.ndarray, prev_center: np.ndarray | None) -> int:
    """여러 명이 잡히면: 처음엔 몸 점수 × 키(픽셀)가 가장 큰 사람, 그 뒤로는 직전 위치에서 가장 가까운 사람."""
    if len(k2) == 1:
        return 0
    centers = (k2[:, L_HIP] + k2[:, R_HIP]) * 0.5
    if prev_center is not None:
        return int(np.argmin(np.linalg.norm(centers - prev_center, axis=1)))
    size = k2[:, :17, 1].max(axis=1) - k2[:, :17, 1].min(axis=1)
    return int(np.argmax(sc[:, :17].mean(axis=1) * size))


def meters_per_pixel(px: np.ndarray, z: np.ndarray, sc: np.ndarray, height: float) -> tuple[float, str]:
    """화면 픽셀을 미터로 바꾸는 비율.

    뼈 길이² = a·(화면 길이²) + (깊이 차이²) 가 시간에 따라 변하지 않게 하는 a를 찾는다 (a = 비율²).
    춤이 거의 정면 자세뿐이면 구할 수 없어서, 그때는 키(height)로 정한다.
    """
    num = den = 0.0
    for a, b in BONES:
        ok = (sc[:, a] > 0.5) & (sc[:, b] > 0.5)
        if ok.sum() < 30:
            continue
        p = ((px[ok, a] - px[ok, b]) ** 2).sum(axis=1)
        q = (z[ok, a] - z[ok, b]) ** 2
        scale = p.mean() or 1.0          # 뼈마다 크기를 맞춰 긴 뼈만 반영되지 않게
        p, q = p / scale, q / scale
        num += -np.mean((p - p.mean()) * (q - q.mean()))
        den += np.var(p)
    ys = px[:, :17, 1]
    tall = np.percentile(ys.max(axis=1) - ys.min(axis=1), 90)   # 코 ~ 발목 (서 있을 때)
    by_height = height * 0.87 / tall                            # 코 ~ 발목은 키의 약 87%
    if den > 0 and num > 0:
        by_bones = float(np.sqrt(num / den))
        if 0.6 < by_bones / by_height < 1.6:
            return by_bones, f"뼈 길이로 구함 (키 기준 값의 {by_bones / by_height:.2f}배)"
    return float(by_height), f"키 {height}m 기준"


def upright_angle(xyz: np.ndarray) -> float:
    """몸 전체가 앞뒤로 기울어진 각도(라디안). 카메라가 아래를 보고 찍으면 발이 뒤로 빠진 것처럼 나온다.

    춤추는 사람은 평균적으로 똑바로 서 있다고 보고, 발목 → 무릎 → 골반 → 어깨 가운데를 잇는 선의
    기울기(높이 1m당 깊이 변화)의 가운데값을 구한다. catch_man 영상: 발목이 골반보다 25cm 뒤 (약 18°).
    """
    pts = [(L_AN, R_AN), (L_KN, R_KN), (L_HIP, R_HIP), (L_SH, R_SH)]
    y = np.stack([(xyz[:, a, 1] + xyz[:, b, 1]) * 0.5 for a, b in pts], axis=1)
    z = np.stack([(xyz[:, a, 2] + xyz[:, b, 2]) * 0.5 for a, b in pts], axis=1)
    y = y - y.mean(axis=1, keepdims=True)
    z = z - z.mean(axis=1, keepdims=True)
    slope = (y * z).sum(axis=1) / np.maximum((y * y).sum(axis=1), 1e-6)
    return float(np.arctan(np.nanmedian(slope)))


def lift_depth(xy: np.ndarray, zm: np.ndarray, sc: np.ndarray, tau: float = 0.08) -> np.ndarray:
    """뼈 길이가 변하지 않는다는 조건으로 깊이를 다시 만든다.

    모델이 준 깊이(zm)를 그대로 쓰면 뼈 길이가 13%쯤 흔들린다 (catch_man 영상, 11/21).
    그래서 뼈가 화면에서 확실히 짧아 보일 때는 모델에서 "어느 쪽이 앞인가"만 가져오고 크기는 계산한다:
        깊이 차이 = sqrt(뼈 길이² - 화면 길이²) × tanh(모델의 깊이 차이 / tau)
    뼈 길이 = 화면에서 가장 길게 보였을 때의 길이(상위 10%), 좌우는 평균. tanh는 앞뒤가 바뀔 때 튀지 않게 한다.
    xy: (프레임, 133, 2) 미터, zm: (프레임, 133) 모델 깊이(+가 카메라 쪽). 반환: (프레임, 133) 골반 가운데가 0.
    """
    mid = lambda v, i, j: (v[:, i] + v[:, j]) * 0.5

    def length(pa, pb, ok):
        d = np.linalg.norm(pa - pb, axis=1)
        return float(np.percentile(d[ok] if ok.sum() >= 10 else d, 90))

    def dz(pa, pb, za, zb, L):
        m = np.sqrt(np.maximum(L * L - ((pa - pb) ** 2).sum(axis=1), 0.0))
        # 화면에서 조금만 줄어든 뼈는 계산값이 부풀려진다 (3% 줄면 24%로 나옴) → 그때는 모델 값을 쓰고,
        # 확실히 줄어든 뼈(카메라 쪽으로 뻗은 팔 등)만 길이 조건으로 계산한다
        w = np.clip((m / L - 0.35) / 0.35, 0.0, 1.0)
        w = w * w * (3 - 2 * w)
        return (1 - w) * (zb - za) + w * m * np.tanh((zb - za) / tau)

    good = lambda *ks: np.all(sc[:, list(ks)] > 0.5, axis=1)
    z = np.zeros_like(zm)
    hip_xy, sh_xy = mid(xy, L_HIP, R_HIP), mid(xy, L_SH, R_SH)
    hip_zm, sh_zm = mid(zm, L_HIP, R_HIP), mid(zm, L_SH, R_SH)

    # 몸통: 골반 가운데(0) → 어깨 가운데, 그리고 좌우 폭
    sh_z = dz(hip_xy, sh_xy, hip_zm, sh_zm, length(hip_xy, sh_xy, good(L_HIP, R_HIP, L_SH, R_SH)))
    for l, r, base in ((L_HIP, R_HIP, np.zeros(len(zm))), (L_SH, R_SH, sh_z)):
        half = dz(xy[:, r], xy[:, l], zm[:, r], zm[:, l], length(xy[:, l], xy[:, r], good(l, r))) * 0.5
        z[:, l], z[:, r] = base + half, base - half

    # 팔·다리: 부모에서 자식으로 내려간다 (좌우 뼈 길이는 평균)
    for (pl, cl), (pr, cr) in (((L_SH, L_EL), (R_SH, R_EL)), ((L_EL, L_WR), (R_EL, R_WR)),
                               ((L_HIP, L_KN), (R_HIP, R_KN)), ((L_KN, L_AN), (R_KN, R_AN))):
        L = 0.5 * (length(xy[:, pl], xy[:, cl], good(pl, cl)) + length(xy[:, pr], xy[:, cr], good(pr, cr)))
        for p, c in ((pl, cl), (pr, cr)):
            z[:, c] = z[:, p] + dz(xy[:, p], xy[:, c], zm[:, p], zm[:, c], L)

    # 얼굴은 어깨 가운데에 모델의 상대 깊이를 그대로 붙인다
    face = list(range(0, 5)) + list(range(23, 91))
    z[:, face] = sh_z[:, None] + (zm[:, face] - sh_zm[:, None])

    # 보이는 손·팔꿈치가 화면에서 몸통이나 머리와 겹치면, 그 손은 몸보다 카메라 쪽에 있다 (뒤에 있으면 가려져서 안 보인다).
    # 모델은 턱 밑에 댄 손을 머리 뒤 20cm로 주기도 해서(catch_man 9.8초), 이 조건으로 몸 앞으로 꺼낸다.
    R_EAR_, L_EAR_ = 4, 3
    head_xy, head_z = mid(xy, L_EAR_, R_EAR_), mid(z, L_EAR_, R_EAR_)
    span = sh_xy[:, 1] - hip_xy[:, 1]
    for k in (L_EL, R_EL, L_WR, R_WR):
        t = (xy[:, k, 1] - hip_xy[:, 1]) / np.where(np.abs(span) > 1e-3, span, 1e-3)
        xl = xy[:, L_HIP, 0] + (xy[:, L_SH, 0] - xy[:, L_HIP, 0]) * t
        xr = xy[:, R_HIP, 0] + (xy[:, R_SH, 0] - xy[:, R_HIP, 0]) * t
        on_torso = (t > 0.0) & (t < 1.0) & (xy[:, k, 0] > np.minimum(xl, xr)) & (xy[:, k, 0] < np.maximum(xl, xr))
        on_head = np.linalg.norm(xy[:, k] - head_xy, axis=1) < 0.11
        seen = sc[:, k] > 0.5
        front = np.full(len(z), -np.inf)
        front[on_torso & seen] = (sh_z * np.clip(t, 0, 1))[on_torso & seen] + 0.13     # 몸통 두께 절반 + 손
        on_neck = (t >= 1.0) & (t < 1.6) & (xy[:, k, 0] > np.minimum(xy[:, L_SH, 0], xy[:, R_SH, 0])) \
            & (xy[:, k, 0] < np.maximum(xy[:, L_SH, 0], xy[:, R_SH, 0]))                 # 어깨 위 ~ 턱 (목 앞)
        front[on_neck & seen] = (sh_z + 0.12)[on_neck & seen]
        front[on_head & seen] = np.maximum(front, head_z + 0.12)[on_head & seen]
        z[:, k] = np.maximum(z[:, k], front)

    # 발·손가락은 발목·손목에 모델의 상대 깊이를 그대로 붙인다
    for anchor, ks in ((L_AN, range(17, 20)), (R_AN, range(20, 23)), (L_WR, range(91, 112)), (R_WR, range(112, 133))):
        ks = list(ks)
        z[:, ks] = z[:, [anchor]] + (zm[:, ks] - zm[:, [anchor]])
    return z


def apparent_scale(xy: np.ndarray, sc: np.ndarray, win: int = 15) -> np.ndarray:
    """프레임마다 사람이 화면에서 얼마나 크게 보이는지 (1 = 보통). 카메라에서 멀어지면 작아진다.

    이걸 안 맞추면 멀어져서 작아진 것을 "뼈가 카메라 쪽으로 누웠다"로 잘못 읽어 몸 전체가 기울어진다.
    방법: 뼈마다 (이 프레임의 화면 길이 ÷ 그 뼈의 길이) 를 구하면, 화면과 나란한 뼈들은 모두 같은 값(= 크기)이 된다.
    한 프레임에서 그 비율이 큰 쪽(위에서 3번째)을 그 프레임의 크기로 보고, 0.5초쯤 평균한다.
    """
    mid = lambda i, j: (xy[:, i] + xy[:, j]) * 0.5
    pairs = [(xy[:, a], xy[:, b]) for a, b in BONES] + [(mid(L_HIP, R_HIP), mid(L_SH, R_SH))]
    d = np.stack([np.linalg.norm(pa - pb, axis=1) for pa, pb in pairs], axis=1)     # (프레임, 뼈)
    s = np.ones(len(xy))
    for _ in range(3):
        L = np.percentile(d / s[:, None], 90, axis=0)
        ratio = np.sort(d / L, axis=1)[:, -3]
        s = smooth(ratio, win)
        s = s / np.median(s)
    return s


def smooth(x: np.ndarray, win: int) -> np.ndarray:
    """시간축 이동 평균 (가장자리는 가까운 값으로 채움). x: (프레임, …)"""
    if win <= 1:
        return x
    pad = win // 2
    xp = np.concatenate([np.repeat(x[:1], pad, axis=0), x, np.repeat(x[-1:], pad, axis=0)])
    c = np.cumsum(np.concatenate([np.zeros_like(xp[:1]), xp]), axis=0)
    return (c[win:] - c[:-win]) / win


MP_MODEL_URL = ("https://storage.googleapis.com/mediapipe-models/pose_landmarker/"
                "pose_landmarker_heavy/float16/latest/pose_landmarker_heavy.task")
# 우리 관절 번호(133점 기준) ← MediaPipe 33점 번호. 발가락은 한 점뿐이라 엄지·새끼에 같은 값을 넣는다
MP_MAP = {0: 0, 1: 2, 2: 5, 3: 7, 4: 8, 5: 11, 6: 12, 7: 13, 8: 14, 9: 15, 10: 16, 11: 23, 12: 24,
          13: 25, 14: 26, 15: 27, 16: 28, 17: 31, 18: 31, 19: 29, 20: 32, 21: 32, 22: 30}


def run_mediapipe(src: Path, every: int, max_sec: float, smooth_win: int, min_score: float):
    """MediaPipe로 영상 전체를 돌려 (시각, xyz 133점, 요약 글)을 돌려준다. 좌표는 아직 카메라 기준 (기울기 보정 전)."""
    import urllib.request
    import cv2
    import mediapipe as mp
    from mediapipe.tasks import python as mp_python
    from mediapipe.tasks.python import vision

    model = Path(__file__).resolve().parent.parent / "data" / "models" / "mediapipe" / "pose_landmarker_heavy.task"
    if not model.exists():
        print(f"모델을 내려받습니다 (30MB) → {model}")
        model.parent.mkdir(parents=True, exist_ok=True)
        urllib.request.urlretrieve(MP_MODEL_URL, model)
    landmarker = vision.PoseLandmarker.create_from_options(vision.PoseLandmarkerOptions(
        base_options=mp_python.BaseOptions(model_asset_path=str(model)),
        running_mode=vision.RunningMode.VIDEO, num_poses=1))

    cap = cv2.VideoCapture(str(src))
    fps = cap.get(cv2.CAP_PROP_FPS) or 30.0
    ts, world, img, vis = [], [], [], []
    i = 0
    while True:
        ok, im = cap.read()
        if not ok or (max_sec and i / fps > max_sec):
            break
        if i % every == 0:
            frame = mp.Image(image_format=mp.ImageFormat.SRGB, data=cv2.cvtColor(im, cv2.COLOR_BGR2RGB))
            r = landmarker.detect_for_video(frame, int(i / fps * 1000))
            if r.pose_world_landmarks:
                ts.append(i / fps)
                world.append([[p.x, p.y, p.z] for p in r.pose_world_landmarks[0]])
                img.append([[p.x * im.shape[1], p.y * im.shape[0]] for p in r.pose_landmarks[0]])
                vis.append([p.visibility for p in r.pose_landmarks[0]])
        i += 1
    cap.release()
    if len(ts) < 2:
        return None
    t, W, I, V = np.array(ts), np.array(world), np.array(img), np.array(vis)

    # MediaPipe: 골반 가운데가 원점, 미터, +y 아래, +z 카메라에서 멀어지는 쪽 → 우리 좌표(+y 위, +z 카메라 쪽)
    xyz = np.full((len(t), 133, 3), np.nan)
    sc = np.zeros((len(t), 133))
    for k, m in MP_MAP.items():
        xyz[:, k] = W[:, m] * [1.0, -1.0, -1.0]
        sc[:, k] = V[:, m]
    xyz = smooth(xyz, smooth_win)
    # 골반·어깨의 좌우 깊이 차이는 폭이 좁아서(20~35cm) 조금만 떨려도 몸통이 좌우로 휙휙 돈다
    # (골반 방향이 프레임마다 최대 9°씩 흔들림) → 그 차이만 더 길게(0.3초) 평균한다
    for l, r, win in ((L_HIP, R_HIP, 9), (L_SH, R_SH, 7)):
        mid_z = (xyz[:, l, 2] + xyz[:, r, 2]) * 0.5
        half = smooth(xyz[:, l, 2] - xyz[:, r, 2], win) * 0.5
        xyz[:, l, 2], xyz[:, r, 2] = mid_z + half, mid_z - half

    # 좌우·위아래 이동: 화면에서 골반이 움직인 픽셀 × (미터 ÷ 픽셀). 비율은 몸통 길이로 구한다
    hip_px = (I[:, 23] + I[:, 24]) * 0.5
    torso_px = np.linalg.norm((I[:, 11] + I[:, 12]) * 0.5 - hip_px, axis=1)
    torso_m = np.linalg.norm(((W[:, 11] + W[:, 12]) * 0.5 - (W[:, 23] + W[:, 24]) * 0.5)[:, :2], axis=1)
    mpp = float(np.median(torso_m / np.maximum(torso_px, 1e-6)))
    move = smooth((hip_px - hip_px[0]) * mpp * [1.0, -1.0], 5)
    return t, xyz, sc, move, f"1픽셀 = {mpp * 1000:.2f}mm (몸통 길이 기준)"


def main() -> int:
    ap = argparse.ArgumentParser(description="춤 영상 → 3D 관절 CSV")
    ap.add_argument("video")
    ap.add_argument("-o", "--out", help="출력 CSV (기본: data/video3d/<영상 이름>.csv)")
    ap.add_argument("--model", choices=["mediapipe", "rtmw3d"], default="mediapipe", help="3D를 뽑을 모델 (기본 mediapipe)")
    ap.add_argument("--every", type=int, default=0, help="N장마다 한 장만 (기본: 약 30fps가 되게 자동)")
    ap.add_argument("--height", type=float, default=1.7, help="춤추는 사람 키(m). 크기를 정할 때만 쓴다")
    ap.add_argument("--smooth-depth", type=int, default=5, help="깊이 떨림 줄이기: 이동 평균 프레임 수 (1 = 끔)")
    ap.add_argument("--keep-lean", action="store_true", help="몸 전체 기울기를 세우지 않는다 (비교용)")
    ap.add_argument("--raw-depth", action="store_true", help="모델이 준 깊이를 그대로 쓴다 (비교용)")
    ap.add_argument("--npz", help="모델 결과를 여기에 저장하거나, 있으면 읽어서 모델을 다시 돌리지 않는다 (시험용)")
    ap.add_argument("--min-score", type=float, default=0.3, help="이 점수보다 낮은 점은 비운다")
    ap.add_argument("--max-sec", type=float, default=0, help="앞에서 이 초만큼만 (0 = 전체)")
    a = ap.parse_args()

    try:
        import cv2
        if a.model == "mediapipe":
            import mediapipe  # noqa: F401
        else:
            from rtmlib import Wholebody3d
    except ImportError as e:
        need = "mediapipe" if a.model == "mediapipe" else "rtmlib onnxruntime"
        print(f"준비가 필요합니다: pip install {need} opencv-python-headless  ({e})")
        return 1

    src = Path(a.video)
    cap = cv2.VideoCapture(str(src))
    if not cap.isOpened():
        print(f"영상을 열 수 없습니다: {src}")
        return 1
    fps = cap.get(cv2.CAP_PROP_FPS) or 30.0
    total = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
    every = a.every or max(1, round(fps / 30.0))
    out = Path(a.out) if a.out else Path(__file__).resolve().parent.parent / "data" / "video3d" / (src.stem + ".csv")
    out.parent.mkdir(parents=True, exist_ok=True)

    started = time.time()
    if a.model == "mediapipe":
        cap.release()
        got = run_mediapipe(src, every, a.max_sec, 3, a.min_score)
        if got is None:
            print("사람을 찾지 못했습니다.")
            return 1
        t, xyz, sc, move, how = got
        return finish(a, out, t, xyz, sc, started, move, how)

    cached = a.npz and Path(a.npz).exists()
    model = None if cached else Wholebody3d(backend="onnxruntime", device="cpu")
    ts, px, zs, scs = [], [], [], []
    prev_center = None
    i = 0
    started = time.time()
    while not cached:
        ok, im = cap.read()
        if not ok:
            break
        if a.max_sec and i / fps > a.max_sec:
            break
        if i % every == 0:
            k3, sc, _, k2 = model(im)
            if len(k3) > 0:
                p = pick_person(k2, sc, prev_center)
                prev_center = (k2[p, L_HIP] + k2[p, R_HIP]) * 0.5
                ts.append(i / fps); px.append(k2[p]); zs.append(k3[p, :, 2]); scs.append(sc[p])
            if len(ts) % 50 == 1:
                print(f"  {i}/{total}장 · {time.time() - started:.0f}초", flush=True)
        i += 1
    cap.release()
    if cached:
        d = np.load(a.npz)
        t, px, z, sc = d["t"], d["px"], d["z"], d["sc"]
    else:
        if len(ts) < 2:
            print("사람을 찾지 못했습니다.")
            return 1
        t = np.array(ts); px = np.array(px, dtype=np.float64); z = np.array(zs, dtype=np.float64); sc = np.array(scs)
        if a.npz:
            np.savez_compressed(a.npz, t=t, px=px, z=z, sc=sc)
    mpp, how = meters_per_pixel(px, z, sc, a.height)

    # 깊이는 골반 기준 상대값으로 (모델이 주는 값이 그렇다). 값이 작을수록 카메라에 가깝다 → +z를 카메라 쪽으로 뒤집는다
    z = z - ((z[:, L_HIP] + z[:, R_HIP]) * 0.5)[:, None]
    z = smooth(-z * DEPTH_FIX, a.smooth_depth)

    xyz = np.empty((len(t), 133, 3))
    xyz[..., 0] = px[..., 0] * mpp
    xyz[..., 1] = -px[..., 1] * mpp          # 화면은 아래가 +
    # 멀어지고 가까워져서 생긴 크기 변화를 없앤다 (골반 가운데 기준으로 늘리고 줄임)
    size = apparent_scale(xyz[..., :2], sc)
    hip = ((xyz[:, L_HIP, :2] + xyz[:, R_HIP, :2]) * 0.5)[:, None]
    xyz[..., :2] = hip + (xyz[..., :2] - hip) / size[:, None, None]
    xyz[..., 2] = z if a.raw_depth else smooth(lift_depth(xyz[..., :2], z, sc), 3)
    how = f"1픽셀 = {mpp * 1000:.2f}mm ({how}) · 화면 크기 변화 {size.min():.2f}~{size.max():.2f}배를 맞춤"
    return finish(a, out, t, xyz, sc, started, None, how)


def finish(a, out: Path, t: np.ndarray, xyz: np.ndarray, sc: np.ndarray, started: float, move, how: str) -> int:
    """기울기 세우기 → 이동·바닥 맞추기 → CSV 저장 → 요약 출력 (두 모델 공통)"""
    # 몸 전체 기울기를 세운다 (좌우축으로 돌림)
    lean = 0.0 if a.keep_lean else upright_angle(xyz)
    c, sn = np.cos(lean), np.sin(lean)
    y0, z0 = xyz[..., 1].copy(), xyz[..., 2].copy()
    xyz[..., 1] = c * y0 + sn * z0
    xyz[..., 2] = -sn * y0 + c * z0
    xyz[..., 2] -= ((xyz[:, L_HIP, 2] + xyz[:, R_HIP, 2]) * 0.5)[:, None]
    if move is not None:                      # 골반 기준 좌표(mediapipe) → 이동을 더한다
        xyz[..., 0] += move[:, 0, None]
        xyz[..., 1] += move[:, 1, None]
    # 원점: 첫 프레임 골반의 좌우 위치, 전체에서 가장 낮은 발 높이
    hip0 = (xyz[0, L_HIP] + xyz[0, R_HIP]) * 0.5
    floor = np.nanpercentile(np.nanmin(xyz[:, [L_AN, R_AN] + list(range(17, 23)), 1], axis=1), 5)
    xyz[..., 0] -= hip0[0]
    xyz[..., 1] -= floor
    xyz[sc < a.min_score] = np.nan

    with out.open("w", encoding="utf-8") as f:
        f.write("t," + ",".join(f"{n}_x,{n}_y,{n}_z" for n in NAMES) + "\n")
        for r in range(len(t)):
            vals = ",".join("" if np.isnan(v) else f"{v:.4f}" for v in xyz[r].reshape(-1))
            f.write(f"{t[r]:.4f},{vals}\n")

    bone = lambda p, q: np.linalg.norm(xyz[:, p] - xyz[:, q], axis=1)
    print(f"{len(t)}장 · {t[-1]:.1f}초 · {len(t) / max(t[-1], 1e-6):.1f}fps · 걸린 시간 {time.time() - started:.0f}초")
    print(f"몸 전체 기울기 {np.degrees(lean):+.1f}° 를 세움 (카메라가 위·아래를 보고 찍은 만큼)")
    print(f"모델 {a.model} · 크기: {how}")
    for name, (p, q) in {"왼쪽 위팔": (L_SH, L_EL), "왼쪽 아래팔": (L_EL, L_WR), "왼쪽 허벅지": (L_HIP, L_KN), "왼쪽 정강이": (L_KN, L_AN)}.items():
        b = bone(p, q); b = b[~np.isnan(b)]
        print(f"  {name}: 평균 {b.mean() * 100:.1f}cm · 흔들림 ±{b.std() * 100:.1f}cm")
    print(f"몸 점수 평균 {sc[:, 5:17].mean():.2f}" + (f" · 손 {sc[:, 91:].mean():.2f}" if a.model == "rtmw3d" else " · 손가락 없음"))
    print(f"저장: {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
