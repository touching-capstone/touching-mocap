// 공용 포즈 유틸: 랜드마크 정의 · One Euro 필터 · 좌표 변환/접지/루트 이동 (DOM·three.js 의존 없음)

export const LANDMARK_NAMES = [
  'nose', 'left_eye_inner', 'left_eye', 'left_eye_outer', 'right_eye_inner', 'right_eye', 'right_eye_outer',
  'left_ear', 'right_ear', 'mouth_left', 'mouth_right', 'left_shoulder', 'right_shoulder', 'left_elbow',
  'right_elbow', 'left_wrist', 'right_wrist', 'left_pinky', 'right_pinky', 'left_index', 'right_index',
  'left_thumb', 'right_thumb', 'left_hip', 'right_hip', 'left_knee', 'right_knee', 'left_ankle', 'right_ankle',
  'left_heel', 'right_heel', 'left_foot_index', 'right_foot_index',
];

export const LM = Object.fromEntries(LANDMARK_NAMES.map((n, i) => [n.toUpperCase(), i]));

export const CONNECTIONS = [
  [11, 12], [11, 23], [12, 24], [23, 24], // torso
  [11, 13], [13, 15], [15, 17], [15, 19], [15, 21], [17, 19], // left arm
  [12, 14], [14, 16], [16, 18], [16, 20], [16, 22], [18, 20], // right arm
  [23, 25], [25, 27], [27, 29], [29, 31], [27, 31], // left leg
  [24, 26], [26, 28], [28, 30], [30, 32], [28, 32], // right leg
  [0, 2], [0, 5], [2, 7], [5, 8], [9, 10], // face
];

const FEET = [27, 28, 29, 30, 31, 32];

// ── One Euro filter (Casiez et al. 2012): 느릴 땐 강하게, 빠를 땐 약하게 스무딩 → 떨림↓ 지연↓
const alpha = (cutoff, dt) => 1 / (1 + 1 / (2 * Math.PI * cutoff * dt));
export class OneEuro {
  constructor(minCutoff = 1.5, beta = 1.5, dCutoff = 1.0) {
    Object.assign(this, { minCutoff, beta, dCutoff });
    this.x = null; this.dx = 0; this.t = null;
  }
  filter(x, t) {
    if (this.x === null || t <= this.t) { this.x = x; this.t = t; this.dx = 0; return x; }
    const dt = Math.min(t - this.t, 0.5);
    this.t = t;
    const dx = (x - this.x) / dt;
    this.dx += alpha(this.dCutoff, dt) * (dx - this.dx);
    const cutoff = this.minCutoff + this.beta * Math.abs(this.dx);
    this.x += alpha(cutoff, dt) * (x - this.x);
    return this.x;
  }
  reset() { this.x = null; }
}

// ── PoseSolver: MediaPipe 프레임 → three.js 좌표(미터, Y-up) 33개 관절
// MediaPipe world: 엉덩이 중점 원점, x=영상 오른쪽, y=아래, z=카메라에서 멀어지는 방향
// three.js:        X=오른쪽, Y=위, Z=카메라 쪽  →  (x, -y, -z)   (거울 모드면 X 반전)
export class PoseSolver {
  constructor(opts = {}) {
    this.opts = { mirror: true, rootMotion: true, smoothing: 0.5, ...opts };
    this.pos = new Float32Array(33 * 3);
    this.vis = new Float32Array(33);
    this.filters = Array.from({ length: 99 }, () => new OneEuro());
    this.rootFilter = new OneEuro(0.6, 0.8);
    this.ground = null;
    this.scale = null; // meters per (image height unit), 천천히 갱신
    this.setSmoothing(this.opts.smoothing);
  }

  setSmoothing(s) {
    // s: 0(반응 최우선) ~ 1(매끈함 최우선)
    this.opts.smoothing = s;
    const minCutoff = 4.0 * Math.pow(0.08, s); // 4.0Hz → 0.32Hz
    const beta = 3.0 * (1 - s) + 0.4;
    for (const f of this.filters) { f.minCutoff = minCutoff; f.beta = beta; }
  }

  reset() {
    for (const f of this.filters) f.reset();
    this.rootFilter.reset();
    this.ground = null;
    this.scale = null;
  }

  // frame: { t(ms), w: number[132] (x,y,z,vis ×33), i?: number[132], ar?: width/height }
  solve(frame) {
    const { w, i, ar = 0.5625 } = frame;
    const t = frame.t / 1000;
    const sx = this.opts.mirror ? -1 : 1;
    const P = this.pos;
    for (let k = 0; k < 33; k++) {
      const x = this.filters[k * 3].filter(w[k * 4], t);
      const y = this.filters[k * 3 + 1].filter(w[k * 4 + 1], t);
      const z = this.filters[k * 3 + 2].filter(w[k * 4 + 2], t);
      P[k * 3] = sx * x;
      P[k * 3 + 1] = -y;
      P[k * 3 + 2] = -z;
      this.vis[k] = w[k * 4 + 3] ?? 1;
    }

    // 접지: 가장 낮은 발 지점을 바닥(y=0)에 붙임 (점프는 상쇄되는 한계 있음)
    let minY = Infinity;
    for (const k of FEET) minY = Math.min(minY, P[k * 3 + 1]);
    const g = -minY + 0.025;
    this.ground = this.ground === null ? g : this.ground + (g - this.ground) * 0.35;

    // 루트 이동(좌우): 2D 영상의 엉덩이 위치 × (실제 몸통 길이 / 영상 몸통 길이)
    let rootX = 0;
    if (this.opts.rootMotion && i) {
      const hx = (i[23 * 4] + i[24 * 4]) / 2, hy = (i[23 * 4 + 1] + i[24 * 4 + 1]) / 2;
      const shx = (i[11 * 4] + i[12 * 4]) / 2, shy = (i[11 * 4 + 1] + i[12 * 4 + 1]) / 2;
      const imgTorso = Math.hypot((shx - hx) * ar, shy - hy);
      const wTorso = Math.hypot(
        (w[11 * 4] + w[12 * 4] - w[23 * 4] - w[24 * 4]) / 2,
        (w[11 * 4 + 1] + w[12 * 4 + 1] - w[23 * 4 + 1] - w[24 * 4 + 1]) / 2,
        (w[11 * 4 + 2] + w[12 * 4 + 2] - w[23 * 4 + 2] - w[24 * 4 + 2]) / 2,
      );
      if (imgTorso > 0.03) {
        const s = wTorso / imgTorso;
        this.scale = this.scale === null ? s : this.scale + (s - this.scale) * 0.03;
        const raw = Math.max(-3, Math.min(3, (hx - 0.5) * ar * this.scale));
        rootX = sx * this.rootFilter.filter(raw, t);
      }
    }

    for (let k = 0; k < 33; k++) {
      P[k * 3] += rootX;
      P[k * 3 + 1] += this.ground;
    }
    return { pos: P, vis: this.vis };
  }
}

// 전송량을 줄이기 위한 반올림 패킹
export function packLandmarks(list) {
  const out = new Array(list.length * 4);
  for (let k = 0; k < list.length; k++) {
    const l = list[k];
    out[k * 4] = Math.round(l.x * 1e4) / 1e4;
    out[k * 4 + 1] = Math.round(l.y * 1e4) / 1e4;
    out[k * 4 + 2] = Math.round(l.z * 1e4) / 1e4;
    out[k * 4 + 3] = Math.round((l.visibility ?? 1) * 100) / 100;
  }
  return out;
}
