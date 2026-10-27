// 합성 댄서: 폰 없이 뷰어/파이프라인을 시험하기 위한 가짜 MediaPipe 프레임 생성기
// 출력 형식은 폰이 보내는 것과 동일 { w: world[132], i: image[132], ar }

const BPM = 112;
const v = (x, y, z) => [x, y, z];
const add = (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
const mul = (a, s) => [a[0] * s, a[1] * s, a[2] * s];
const norm = (a) => { const l = Math.hypot(...a) || 1; return mul(a, 1 / l); };
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const rotY = (p, a) => [p[0] * Math.cos(a) + p[2] * Math.sin(a), p[1], -p[0] * Math.sin(a) + p[2] * Math.cos(a)];
const rotZ = (p, a) => [p[0] * Math.cos(a) - p[1] * Math.sin(a), p[0] * Math.sin(a) + p[1] * Math.cos(a), p[2]];
const rotX = (p, a) => [p[0], p[1] * Math.cos(a) - p[2] * Math.sin(a), p[1] * Math.sin(a) + p[2] * Math.cos(a)];
function rotAxis(p, axis, a) { // Rodrigues
  const k = norm(axis), c = Math.cos(a), s = Math.sin(a);
  const kxp = cross(k, p), kdp = k[0] * p[0] + k[1] * p[1] + k[2] * p[2];
  return [0, 1, 2].map((n) => p[n] * c + kxp[n] * s + k[n] * kdp * (1 - c));
}

// 몸 좌표: X=사람 왼쪽(영상 오른쪽), Y=위, Z=카메라 쪽, 엉덩이 중점 원점
export function synthFrame(timeSec, { phase = 0 } = {}) {
  const t = timeSec + phase;
  const b = (2 * Math.PI * BPM * t) / 60; // beat phase
  const yaw = 0.35 * Math.sin(b / 4);
  const lean = 0.07 * Math.sin(b / 2 + 0.6);
  const bounce = 0.5 + 0.5 * Math.cos(b); // 무릎 굽힘 0..1
  const P = new Array(33);

  const hipDrop = 0.06 * bounce;
  const hipL = add(rotY(v(0.105, 0, 0), yaw * 0.5), v(0, 0, 0));
  const hipR = rotY(v(-0.105, 0, 0), yaw * 0.5);
  const sMid = rotY(rotZ(v(0, 0.5, 0.02), lean), yaw);
  const sideAxis = rotY(rotZ(v(1, 0, 0), lean), yaw);
  P[23] = hipL; P[24] = hipR;
  P[11] = add(sMid, mul(sideAxis, 0.185));
  P[12] = add(sMid, mul(sideAxis, -0.185));

  // 팔: 박자에 맞춰 교대로 올렸다 내림 + 팔꿈치 굽힘
  const arm = (sh, sign, ph) => {
    const raise = 0.35 + 1.9 * (0.5 + 0.5 * Math.sin(b / 2 + ph));
    const front = 0.5 * Math.sin(b + ph);
    let upper = rotZ(v(0, -1, 0), sign * raise);
    upper = rotX(upper, -front);
    upper = rotY(upper, yaw);
    const elbow = add(sh, mul(upper, 0.28));
    const bend = 0.3 + 0.9 * (0.5 + 0.5 * Math.sin(b + ph + 1.2));
    const axis = cross(upper, rotY(v(0, 0, 1), yaw));
    const fore = rotAxis(upper, axis, -bend);
    const wrist = add(elbow, mul(fore, 0.25));
    const fwd = rotY(v(0, 0, 1), yaw);
    const across = norm(cross(fore, fwd));
    const pinky = add(wrist, add(mul(fore, 0.07), mul(across, -0.03 * sign)));
    const index = add(wrist, add(mul(fore, 0.08), mul(across, 0.025 * sign)));
    const thumb = add(wrist, add(mul(fore, 0.04), add(mul(across, 0.04 * sign), mul(fwd, 0.02))));
    return [elbow, wrist, pinky, index, thumb];
  };
  [P[13], P[15], P[17], P[19], P[21]] = arm(P[11], 1, 0);
  [P[14], P[16], P[18], P[20], P[22]] = arm(P[12], -1, Math.PI);

  // 다리: 바운스 + 좌우 체중 이동
  const leg = (hip, ph) => {
    const k = 0.15 + 0.55 * bounce + 0.2 * Math.max(0, Math.sin(b / 2 + ph));
    const out = 0.06 * Math.sin(b / 2 + ph);
    let thigh = rotX(v(0, -1, 0), -k);
    thigh = rotZ(thigh, out);
    const knee = add(hip, mul(rotY(thigh, yaw * 0.5), 0.42));
    const shin = rotY(rotX(v(0, -1, 0), k * 0.9), yaw * 0.5);
    const ankle = add(knee, mul(shin, 0.41));
    const f = rotY(v(0, 0, 1), yaw * 0.4);
    const heel = add(ankle, add(v(0, -0.05, 0), mul(f, -0.05)));
    const toe = add(ankle, add(v(0, -0.07, 0), mul(f, 0.15)));
    return [knee, ankle, heel, toe];
  };
  [P[25], P[27], P[29], P[31]] = leg(hipL, 0);
  [P[26], P[28], P[30], P[32]] = leg(hipR, Math.PI);

  // 머리
  const nod = 0.12 * Math.sin(b + 0.4);
  const headYaw = yaw * 1.3 + 0.2 * Math.sin(b / 2);
  const headC = add(sMid, rotY(v(0, 0.2, 0.01), yaw));
  const hp = (x, y, z) => add(headC, rotY(rotX(v(x, y, z), -nod), headYaw));
  P[0] = hp(0, 0.0, 0.1);
  P[1] = hp(0.015, 0.03, 0.09); P[2] = hp(0.033, 0.03, 0.088); P[3] = hp(0.05, 0.03, 0.08);
  P[4] = hp(-0.015, 0.03, 0.09); P[5] = hp(-0.033, 0.03, 0.088); P[6] = hp(-0.05, 0.03, 0.08);
  P[7] = hp(0.075, 0.01, 0.0); P[8] = hp(-0.075, 0.01, 0.0);
  P[9] = hp(0.025, -0.04, 0.085); P[10] = hp(-0.025, -0.04, 0.085);

  // world(MediaPipe 규약: y 아래, z 카메라 반대)
  const w = [];
  for (const p of P) w.push(p[0], -p[1], -p[2], 0.99);

  // image: 핀홀 투영 (세로 화면, 카메라 거리 3m, 수직 화각 ~65°)
  const ar = 9 / 16, fh = 0.785, D = 3.0, camY = 1.0, hipH = 0.95 - hipDrop;
  const rootX = 0.45 * Math.sin(t * 0.45);
  const i = [];
  for (const p of P) {
    const X = p[0] + rootX, Y = p[1] + hipH, Z = p[2];
    const d = D - Z;
    i.push(0.5 + (fh / ar) * (X / d), 0.5 - fh * ((Y - camY) / d), -Z * fh / d, 0.99);
  }
  const r4 = (a) => a.map((x) => Math.round(x * 1e4) / 1e4);
  return { w: r4(w), i: r4(i), ar };
}
