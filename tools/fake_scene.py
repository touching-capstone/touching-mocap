"""가짜 촬영 장면: 정답을 아는 3D 사람(133점)과 카메라 3대 (#39). numpy 없이 파이썬 기본 기능만 사용.

fake_phone.py --scene 이 이 장면을 "각 카메라에서 본 2D"로 바꿔 보낸다 → 삼각측량·카메라 위치 계산이 맞는지
진짜 폰 없이 정답과 비교할 수 있다.

좌표 (Joints17·mocap.py와 같은 규칙): 미터, +Y 위, +Z = 1번(정면) 카메라 쪽, 오른손 좌표계. 사람의 왼쪽이 +X.
카메라 좌표 (OpenCV와 같음): x 오른쪽, y 아래, z 앞.  x_cam = R · X_world + t,  u = fx·x/z + cx,  v = fy·y/z + cy

  python3 tools/fake_scene.py cameras data/calibration/fake_truth.json   # 정답 카메라 파일 쓰기
  python3 tools/fake_scene.py truth 12.5                                  # 그 시각의 정답 3D (몸 17점) 보기
"""
import json
import math
import sys

W, H, FX = 1920, 1440, 1450.0
KP = 133
BODY = ["nose", "left_eye", "right_eye", "left_ear", "right_ear", "left_shoulder", "right_shoulder", "left_elbow", "right_elbow",
        "left_wrist", "right_wrist", "left_hip", "right_hip", "left_knee", "right_knee", "left_ankle", "right_ankle"]


def _sub(a, b): return (a[0] - b[0], a[1] - b[1], a[2] - b[2])
def _add(a, b): return (a[0] + b[0], a[1] + b[1], a[2] + b[2])
def _mul(a, k): return (a[0] * k, a[1] * k, a[2] * k)
def _dot(a, b): return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
def _cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
def _norm(a):
    n = math.sqrt(_dot(a, a))
    return (a[0] / n, a[1] / n, a[2] / n)


def camera(cam, pos, look, roll_deg=90.0):
    """pos에서 look을 바라보는 카메라. roll: 폰을 세로로 세우면 센서 그림은 90° 돌아 있다 (결정 0006)"""
    f = _norm(_sub(look, pos))
    r = _norm(_cross(f, (0, 1, 0)))
    d = _cross(f, r)
    a = math.radians(roll_deg)
    x = _add(_mul(r, math.cos(a)), _mul(d, math.sin(a)))
    y = _add(_mul(d, math.cos(a)), _mul(r, -math.sin(a)))
    R = [x, y, f]
    t = tuple(-_dot(row, pos) for row in R)
    return {"cam": cam, "R": [v for row in R for v in row], "t": list(t), "position": list(pos),
            "fx": FX, "fy": FX, "cx": W / 2, "cy": H / 2, "width": W, "height": H}


def cameras():
    """확정 배치(11/12): 1 정면 · 2 왼쪽 뒤 · 3 오른쪽 뒤. 사람은 가운데 2.7×2m 안에서 움직인다"""
    return [camera(1, (0.0, 1.25, 3.4), (0, 0.95, 0)),
            camera(2, (2.6, 1.40, -2.3), (0, 0.95, 0)),
            camera(3, (-2.7, 1.15, -2.1), (0, 0.95, 0))]


def cameras_json():
    return {"format": "touching-cameras-1", "world": "미터, +Y 위, +Z = 1번 카메라 쪽, 오른손 좌표계",
            "source": "fake_scene.py (정답)", "cameras": cameras()}


def pose(t):
    """시각 t(초)의 133점 3D (세계 좌표). 걸어 다니며 팔을 크게 움직이고 가끔 앉는다"""
    px, pz = 0.75 * math.sin(0.45 * t), 0.55 * math.sin(0.31 * t + 1.0)
    th = 0.9 * math.sin(0.23 * t)                     # 몸이 향하는 방향 (0 = 1번 카메라 쪽)
    squat = 0.16 * (0.5 + 0.5 * math.sin(0.8 * t)) ** 2
    left = (math.cos(th), 0.0, -math.sin(th))
    fwd = (math.sin(th), 0.0, math.cos(th))
    up = (0.0, 1.0, 0.0)

    def P(l, u, f):   # 몸 기준(왼쪽, 위, 앞) → 세계
        return (px + left[0] * l + fwd[0] * f, u, pz + left[2] * l + fwd[2] * f)

    hip_y, sh_y = 0.92 - squat, 1.42 - squat
    pts = [None] * KP
    pts[0] = P(0, sh_y + 0.20, 0.10)
    pts[1], pts[2] = P(0.032, sh_y + 0.235, 0.085), P(-0.032, sh_y + 0.235, 0.085)
    pts[3], pts[4] = P(0.075, sh_y + 0.22, 0.0), P(-0.075, sh_y + 0.22, 0.0)
    for side, s in ((0, 1.0), (1, -1.0)):             # 0 = 왼쪽, 1 = 오른쪽
        sh = P(0.19 * s, sh_y, 0)
        a1 = 0.3 + 1.1 * (0.5 + 0.5 * math.sin(1.3 * t + 2.0 * side))      # 팔을 옆으로 드는 각
        a2 = 0.9 * math.sin(0.9 * t + 1.3 * side)                           # 앞뒤
        d = (math.sin(a1) * s, -math.cos(a1) * math.cos(a2), math.cos(a1) * math.sin(a2))
        el = _add(sh, _add(_add(_mul(left, d[0] * 0.28), _mul(up, d[1] * 0.28)), _mul(fwd, d[2] * 0.28)))
        b = 0.3 + 0.9 * (0.5 + 0.5 * math.sin(1.7 * t + side))             # 팔꿈치 굽힘
        d2 = (d[0] * math.cos(b), d[1] * math.cos(b) + math.sin(b) * 0.6, d[2] * math.cos(b) + math.sin(b) * 0.8)
        n = math.sqrt(_dot(d2, d2))
        wr = _add(el, _add(_add(_mul(left, d2[0] / n * 0.26), _mul(up, d2[1] / n * 0.26)), _mul(fwd, d2[2] / n * 0.26)))
        pts[5 + side], pts[7 + side], pts[9 + side] = sh, el, wr
        step = 0.12 * math.sin(2.2 * t + math.pi * side)
        hip = P(0.10 * s, hip_y, 0)
        an = P(0.11 * s, 0.08 + max(0.0, 0.05 * math.sin(2.2 * t + math.pi * side)), step)
        mid = _mul(_add(hip, an), 0.5)
        half = math.sqrt(_dot(_sub(an, hip), _sub(an, hip))) / 2
        bend = math.sqrt(max(0.0, 0.42 ** 2 - half ** 2))                   # 허벅지·정강이 0.42m, 무릎은 앞으로
        kn = _add(mid, _mul(fwd, bend))
        pts[11 + side], pts[13 + side], pts[15 + side] = hip, kn, an
        base = 17 + 3 * side                                                # 발: 엄지발가락, 새끼발가락, 뒤꿈치
        pts[base] = _add(an, _add(_mul(fwd, 0.17), _add(_mul(left, 0.03 * -s), (0, -0.06, 0))))
        pts[base + 1] = _add(an, _add(_mul(fwd, 0.15), _add(_mul(left, 0.05 * s), (0, -0.06, 0))))
        pts[base + 2] = _add(an, _add(_mul(fwd, -0.06), (0, -0.06, 0)))
        for k in range(21):                                                 # 손 21점: 손목 둘레에 작게
            g = 91 + 21 * side + k
            pts[g] = _add(wr, _add(_mul(left, 0.02 * math.cos(k)), _add(_mul(up, -0.02 * (k % 5)), _mul(fwd, 0.02 * math.sin(k)))))
    head = P(0, sh_y + 0.22, 0.02)
    for k in range(68):                                                     # 얼굴 68점: 머리 앞면에 작게
        pts[23 + k] = _add(head, _add(_mul(left, 0.06 * math.cos(k * 0.5)), _add(_mul(up, 0.07 * math.sin(k * 0.37)), _mul(fwd, 0.08))))
    return pts


def project(cam, X):
    """세계 점 → (u, v, 보임). 카메라 뒤이거나 그림 밖이면 보임 = False"""
    R, t = cam["R"], cam["t"]
    x = R[0] * X[0] + R[1] * X[1] + R[2] * X[2] + t[0]
    y = R[3] * X[0] + R[4] * X[1] + R[5] * X[2] + t[1]
    z = R[6] * X[0] + R[7] * X[1] + R[8] * X[2] + t[2]
    if z < 0.2:
        return 0.0, 0.0, False
    u, v = cam["fx"] * x / z + cam["cx"], cam["fy"] * y / z + cam["cy"]
    return u, v, 0 <= u <= cam["width"] and 0 <= v <= cam["height"]


if __name__ == "__main__":
    if len(sys.argv) >= 3 and sys.argv[1] == "cameras":
        import os
        os.makedirs(os.path.dirname(os.path.abspath(sys.argv[2])), exist_ok=True)
        with open(sys.argv[2], "w", encoding="utf-8") as fp:
            json.dump(cameras_json(), fp, ensure_ascii=False, indent=1)
        print("정답 카메라 →", sys.argv[2])
    elif len(sys.argv) >= 3 and sys.argv[1] == "truth":
        for name, p in zip(BODY, pose(float(sys.argv[2]))):
            print(f"  {name:15s} {p[0]:7.3f} {p[1]:7.3f} {p[2]:7.3f}")
    else:
        print(__doc__)
