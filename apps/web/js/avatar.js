// 관절 33개 위치만으로 움직이는 마네킹 (리깅/리타게팅 없이 '세그먼트를 관절 사이에 놓는' 방식)
import * as THREE from 'three';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
import { CONNECTIONS } from './pose-core.js';

const UP = new THREE.Vector3(0, 1, 0);
const _a = new THREE.Vector3(), _b = new THREE.Vector3(), _c = new THREE.Vector3();
const _x = new THREE.Vector3(), _y = new THREE.Vector3(), _z = new THREE.Vector3();
const _m = new THREE.Matrix4();

// [from, to, radius@to, radius@from]
const LIMBS = [
  [11, 13, 0.046, 0.054], [13, 15, 0.034, 0.043], // L arm
  [12, 14, 0.046, 0.054], [14, 16, 0.034, 0.043], // R arm
  [23, 25, 0.062, 0.078], [25, 27, 0.043, 0.058], // L leg
  [24, 26, 0.062, 0.078], [26, 28, 0.043, 0.058], // R leg
];
const JOINTS = [
  [11, 0.058], [12, 0.058], [13, 0.046], [14, 0.046], [15, 0.036], [16, 0.036],
  [25, 0.06], [26, 0.06], [27, 0.045], [28, 0.045],
];

// 마네킹 몸통 단면 프로파일 (반지름, 높이) — 0=골반 중심, 1=어깨 중심
const TORSO_PROFILE = [
  [0.0, -0.17], [0.42, -0.15], [0.66, -0.08], [0.75, 0.04], [0.72, 0.18], [0.6, 0.36],
  [0.62, 0.5], [0.78, 0.68], [0.86, 0.82], [0.84, 0.93], [0.66, 1.03], [0.36, 1.09], [0.0, 1.1],
].map(([r, y]) => new THREE.Vector2(r, y));

function tint(hex, amt) {
  return new THREE.Color(hex).lerp(new THREE.Color('#ffffff'), amt);
}

export class Mannequin {
  constructor({ color = '#ff4f9a', scale = 1, shadows = true } = {}) {
    this.group = new THREE.Group();
    this.scale = scale;
    this.p = Array.from({ length: 33 }, () => new THREE.Vector3());
    const body = new THREE.MeshStandardMaterial({ color: tint(color, 0.28), roughness: 0.48, metalness: 0.04 });
    const joint = new THREE.MeshStandardMaterial({ color: '#f4eff8', roughness: 0.35, metalness: 0.02 });
    const dark = new THREE.MeshStandardMaterial({ color: '#2a2230', roughness: 0.6 });
    this.materials = [body, joint, dark];

    const add = (geo, mat) => {
      const m = new THREE.Mesh(geo, mat);
      m.castShadow = shadows;
      m.matrixAutoUpdate = true;
      this.group.add(m);
      return m;
    };
    const sphere = new THREE.SphereGeometry(1, 28, 18);
    this.limbs = LIMBS.map(([a, b, r1, r0]) => ({ a, b, mesh: add(new THREE.CylinderGeometry(r1, r0, 1, 20, 1), body) }));
    this.joints = JOINTS.map(([k, r]) => {
      const m = add(sphere, joint);
      m.scale.setScalar(r);
      return { k, mesh: m };
    });
    this.torso = add(new THREE.LatheGeometry(TORSO_PROFILE, 40), body);
    this.hips = [23, 24].map((k) => ({ k, mesh: add(sphere, joint) }));
    this.hips.forEach((h) => h.mesh.scale.setScalar(0.07));
    this.neck = add(new THREE.CylinderGeometry(0.038, 0.045, 1, 16, 1), joint);
    this.head = add(sphere, body);
    this.eyes = [2, 5].map((k) => ({ k, mesh: add(sphere, dark) }));
    this.eyes.forEach((e) => e.mesh.scale.setScalar(0.017));
    this.hands = [[15, 17, 19], [16, 18, 20]].map((ids) => ({ ids, mesh: add(sphere, joint) }));
    const footGeo = new RoundedBoxGeometry(0.085, 0.055, 1, 3, 0.025);
    this.feet = [[29, 31, 27], [30, 32, 28]].map((ids) => ({ ids, mesh: add(footGeo, dark) }));

    // 디버그용 뼈대 라인
    const lineGeo = new THREE.BufferGeometry();
    lineGeo.setAttribute('position', new THREE.BufferAttribute(new Float32Array(CONNECTIONS.length * 6), 3));
    this.lines = new THREE.LineSegments(
      lineGeo,
      new THREE.LineBasicMaterial({ color: new THREE.Color(color), transparent: true, opacity: 0.95, depthTest: false }),
    );
    this.lines.renderOrder = 10;
    this.lines.visible = false;
    this.lines.frustumCulled = false;
    this.group.add(this.lines);
  }

  setSkeleton(on) { this.lines.visible = on; }

  segment(mesh, a, b) {
    _c.subVectors(b, a);
    const len = _c.length();
    if (len < 1e-5) return;
    mesh.position.addVectors(a, b).multiplyScalar(0.5);
    mesh.scale.set(1, len, 1);
    mesh.quaternion.setFromUnitVectors(UP, _c.divideScalar(len));
  }

  // 오른손 좌표계 기저(x:좌우, y:위)로 타원체 배치 — 대칭 형태라 거울 모드에서도 안전
  ellipsoid(mesh, center, side, up, rx, ry, rz) {
    _y.copy(up).normalize();
    _x.copy(side).addScaledVector(_y, -side.dot(_y)).normalize();
    _z.crossVectors(_x, _y);
    _m.makeBasis(_x, _y, _z);
    mesh.quaternion.setFromRotationMatrix(_m);
    mesh.position.copy(center);
    mesh.scale.set(rx, ry, rz);
  }

  update(pos) {
    const p = this.p;
    const s = this.scale;
    for (let k = 0; k < 33; k++) p[k].set(pos[k * 3] * s, pos[k * 3 + 1] * s, pos[k * 3 + 2] * s);

    for (const l of this.limbs) this.segment(l.mesh, p[l.a], p[l.b]);
    for (const j of this.joints) j.mesh.position.copy(p[j.k]);
    for (const h of this.hips) h.mesh.position.copy(p[h.k]);

    // 몸통: 골반 중점 → 어깨 중점 축을 따라 선반(lathe) 형태 하나를 늘려 배치
    const sMid = _a.addVectors(p[11], p[12]).multiplyScalar(0.5).clone();
    const hMid = _b.addVectors(p[23], p[24]).multiplyScalar(0.5).clone();
    const up = sMid.clone().sub(hMid);
    const torso = up.length();
    const side = new THREE.Vector3().subVectors(p[11], p[12]).add(_c.subVectors(p[23], p[24]));
    const shW = p[11].distanceTo(p[12]);
    this.ellipsoid(this.torso, hMid, side, up, shW * 0.6 + 0.045 * s, torso, 0.135 * s);

    // 머리: 양 귀 중점, 코 방향
    const earMid = new THREE.Vector3().addVectors(p[7], p[8]).multiplyScalar(0.5);
    const headSide = new THREE.Vector3().subVectors(p[7], p[8]);
    const fwd = new THREE.Vector3().subVectors(p[0], earMid);
    const headUp = new THREE.Vector3().crossVectors(headSide, fwd);
    if (headUp.dot(up) < 0) headUp.negate();
    headUp.normalize();
    const headC = earMid.clone().addScaledVector(headUp, 0.025 * s).addScaledVector(fwd, 0.15);
    this.ellipsoid(this.head, headC, headSide, headUp, 0.098 * s, 0.118 * s, 0.108 * s);
    const headBase = headC.clone().addScaledVector(headUp, -0.1 * s);
    this.segment(this.neck, sMid, headBase);
    for (const e of this.eyes) {
      _c.subVectors(p[e.k], headC).normalize();
      e.mesh.position.copy(headC).addScaledVector(_c, 0.1 * s);
    }

    // 손: 손목·새끼·검지 평균 위치에 납작한 타원체
    for (const h of this.hands) {
      const [w, pk, ix] = h.ids;
      const palm = new THREE.Vector3().add(p[w]).add(p[pk]).add(p[ix]).divideScalar(3);
      const dir = new THREE.Vector3().subVectors(palm, p[w]);
      const across = new THREE.Vector3().subVectors(p[ix], p[pk]);
      palm.addScaledVector(dir, 0.35);
      _y.copy(dir).normalize();
      _x.copy(across).addScaledVector(_y, -across.dot(_y)).normalize();
      _z.crossVectors(_x, _y);
      _m.makeBasis(_x, _y, _z);
      h.mesh.quaternion.setFromRotationMatrix(_m);
      h.mesh.position.copy(palm);
      h.mesh.scale.set(0.042 * s, 0.055 * s, 0.022 * s);
    }

    // 발: 뒤꿈치 → 발끝 방향 둥근 박스
    for (const f of this.feet) {
      const [heel, toe, ankle] = f.ids;
      _z.subVectors(p[toe], p[heel]);
      const len = _z.length() + 0.05 * s;
      _z.normalize();
      _x.crossVectors(UP, _z);
      if (_x.lengthSq() < 1e-6) _x.set(1, 0, 0);
      _x.normalize();
      _y.crossVectors(_z, _x);
      _m.makeBasis(_x, _y, _z);
      f.mesh.quaternion.setFromRotationMatrix(_m);
      f.mesh.position.addVectors(p[heel], p[toe]).multiplyScalar(0.5).lerp(p[ankle], 0.15);
      f.mesh.scale.set(s, s, len);
    }

    // 뼈대 라인
    const arr = this.lines.geometry.attributes.position.array;
    CONNECTIONS.forEach(([a, b], n) => {
      arr.set([p[a].x, p[a].y, p[a].z, p[b].x, p[b].y, p[b].z], n * 6);
    });
    this.lines.geometry.attributes.position.needsUpdate = true;
  }

  dispose() {
    this.group.traverse((o) => o.geometry?.dispose());
    this.materials.forEach((m) => m.dispose());
    this.lines.material.dispose();
    this.group.removeFromParent();
  }
}
