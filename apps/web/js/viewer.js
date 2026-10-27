import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { Reflector } from 'three/addons/objects/Reflector.js';
import { Mannequin } from './avatar.js';
import { PoseSolver, LANDMARK_NAMES } from './pose-core.js';
import { synthFrame } from './synth.js';
import { openLink } from './net.js';

const $ = (id) => document.getElementById(id);
const TAPES = ['#ff4f9a', '#3fd0ff', '#ffd23f', '#9be564', '#ff8a3d'];
const SLOTS = [0, -1.6, 1.6, -3.2, 3.2];

const settings = { mirror: true, rootMotion: true, skeleton: false, smoothing: 0.45 };

// ───────────────────────── scene: 밤의 연습실 ─────────────────────────
const canvas = $('stage');
const renderer = new THREE.WebGLRenderer({ canvas, antialias: true });
renderer.setPixelRatio(Math.min(devicePixelRatio, 2));
renderer.outputColorSpace = THREE.SRGBColorSpace;
renderer.toneMapping = THREE.ACESFilmicToneMapping;
renderer.toneMappingExposure = 1.05;
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;

const scene = new THREE.Scene();
scene.background = new THREE.Color('#26212c');
scene.fog = new THREE.Fog('#26212c', 9, 24);

const camera = new THREE.PerspectiveCamera(38, 1, 0.05, 100);
const HOME = { pos: new THREE.Vector3(0, 1.45, 5.2), target: new THREE.Vector3(0, 0.95, 0) };
camera.position.copy(HOME.pos);
const controls = new OrbitControls(camera, canvas);
controls.target.copy(HOME.target);
controls.enableDamping = true;
controls.maxPolarAngle = Math.PI * 0.495;
controls.minDistance = 1.2;
controls.maxDistance = 14;

scene.add(new THREE.HemisphereLight('#cfc6ff', '#2b2430', 0.75));
const key = new THREE.DirectionalLight('#ffe4c8', 2.3);
key.position.set(2.5, 5, 4);
key.castShadow = true;
key.shadow.mapSize.set(2048, 2048);
Object.assign(key.shadow.camera, { left: -5, right: 5, top: 4, bottom: -1, near: 0.5, far: 15 });
key.shadow.bias = -0.0004;
key.shadow.radius = 4;
scene.add(key);
// 무대 중앙 조명 웅덩이
const pool = new THREE.SpotLight('#fff0dc', 70, 0, 0.62, 0.9, 1.6);
pool.position.set(0, 7, 1.2);
pool.target.position.set(0, 0, 0);
scene.add(pool, pool.target);
const rim = new THREE.DirectionalLight('#86b9ff', 1.4);
rim.position.set(-3, 3, -4);
scene.add(rim);

// 마룰리 바닥
const floor = new THREE.Mesh(
  new THREE.PlaneGeometry(40, 40),
  new THREE.MeshStandardMaterial({ color: '#3a3341', roughness: 0.82, metalness: 0 }),
);
floor.rotation.x = -Math.PI / 2;
floor.receiveShadow = true;
scene.add(floor);

// 거울 벽 + 걸레받이 + 바(barre)
const MIRROR_Z = -3.4;
const mirror = new Reflector(new THREE.PlaneGeometry(16, 4.2), {
  textureWidth: 1024,
  textureHeight: 512,
  color: 0x9a94a6,
  clipBias: 0.003,
});
mirror.position.set(0, 2.2, MIRROR_Z);
scene.add(mirror);
const baseboard = new THREE.Mesh(new THREE.BoxGeometry(16, 0.12, 0.06), new THREE.MeshStandardMaterial({ color: '#1f1a24', roughness: 0.7 }));
baseboard.position.set(0, 0.06, MIRROR_Z + 0.03);
scene.add(baseboard);
const wood = new THREE.MeshStandardMaterial({ color: '#c9a47c', roughness: 0.45 });
const barre = new THREE.Mesh(new THREE.CylinderGeometry(0.022, 0.022, 14, 16), wood);
barre.rotation.z = Math.PI / 2;
barre.position.set(0, 1.02, MIRROR_Z + 0.32);
barre.castShadow = true;
scene.add(barre);
for (let x = -6; x <= 6; x += 3) {
  const arm = new THREE.Mesh(new THREE.CylinderGeometry(0.012, 0.012, 0.32, 8), new THREE.MeshStandardMaterial({ color: '#8d8794', metalness: 0.6, roughness: 0.3 }));
  arm.rotation.x = Math.PI / 2;
  arm.position.set(x, 1.02, MIRROR_Z + 0.16);
  scene.add(arm);
}

// 무대 앞선 테이프
const tapeMat = (hex) => new THREE.MeshStandardMaterial({ color: hex, roughness: 0.65, emissive: hex, emissiveIntensity: 0.12 });
const downstage = new THREE.Mesh(new THREE.PlaneGeometry(9, 0.045), tapeMat('#e9e3ee'));
downstage.rotation.x = -Math.PI / 2;
downstage.position.set(0, 0.002, 1.6);
scene.add(downstage);

function spikeMark(hex) {
  const g = new THREE.Group();
  for (const r of [Math.PI / 4, -Math.PI / 4]) {
    const m = new THREE.Mesh(new THREE.PlaneGeometry(0.34, 0.05), tapeMat(hex));
    m.rotation.set(-Math.PI / 2, 0, r);
    m.receiveShadow = true;
    g.add(m);
  }
  g.position.y = 0.003;
  return g;
}

function resize() {
  const w = innerWidth, h = innerHeight;
  renderer.setSize(w, h, false);
  camera.aspect = w / h;
  camera.updateProjectionMatrix();
}
addEventListener('resize', resize);
resize();

// ───────────────────────── performers ─────────────────────────
const performers = new Map(); // id → performer
const usedSlots = new Set();

function createPerformer(id, name, kind) {
  let slot = 0;
  while (usedSlots.has(slot) && slot < SLOTS.length - 1) slot++;
  usedSlots.add(slot);
  const color = TAPES[slot % TAPES.length];
  const avatar = new Mannequin({ color });
  avatar.setSkeleton(settings.skeleton);
  avatar.group.visible = false;
  scene.add(avatar.group);
  const mark = spikeMark(color);
  mark.position.x = SLOTS[slot];
  scene.add(mark);
  const solver = new PoseSolver({ mirror: settings.mirror, rootMotion: settings.rootMotion, smoothing: settings.smoothing });

  const li = document.createElement('li');
  li.innerHTML = `<span class="tape" style="--c:${color}"><span class="who"></span><span class="stat"></span><button class="remove" aria-label="무대에서 내리기" hidden>✕</button></span>`;
  li.querySelector('.who').textContent = name;
  $('roster').append(li);
  const p = { id, name, kind, slot, color, avatar, mark, solver, li, lastFrame: 0, fps: 0, latency: null, lastT: null, gotPose: false };
  if (kind !== 'phone') {
    const rm = li.querySelector('.remove');
    rm.hidden = false;
    rm.onclick = () => removePerformer(id);
  }
  performers.set(id, p);
  refreshChrome();
  return p;
}

function removePerformer(id) {
  const p = performers.get(id);
  if (!p) return;
  p.avatar.dispose();
  p.mark.removeFromParent();
  p.li.remove();
  usedSlots.delete(p.slot);
  performers.delete(id);
  if (id === 'demo') setPressed($('tDemo'), false);
  refreshChrome();
}

function applyFrame(p, frame, now) {
  if (rec.on) recordFrame(p, frame);
  if (!frame.w) { p.li.classList.add('lost'); return; }
  p.li.classList.remove('lost');
  if (p.lastFrame) {
    const dt = (now - p.lastFrame) / 1000;
    if (dt > 0) p.fps = p.fps ? p.fps * 0.9 + (1 / dt) * 0.1 : 1 / dt;
  }
  p.lastFrame = now;
  const { pos } = p.solver.solve(frame);
  p.avatar.update(pos);
  p.avatar.group.position.x = SLOTS[p.slot];
  p.avatar.group.visible = true;
  if (!p.gotPose) { p.gotPose = true; refreshChrome(); }
}

// ───────────────────────── network ─────────────────────────
const link = openLink({
  role: 'viewer',
  onMessage(msg) {
    if (msg.type === 'peers') msg.list.forEach((x) => performers.has(x.id) || createPerformer(x.id, x.name, 'phone'));
    else if (msg.type === 'peer') {
      if (msg.event === 'join') createPerformer(msg.id, msg.name, 'phone');
      else if (msg.event === 'leave') removePerformer(msg.id);
      else if (msg.event === 'rename') {
        const p = performers.get(msg.id);
        if (p) { p.name = msg.name; p.li.querySelector('.who').textContent = msg.name; }
      }
    } else if (msg.type === 'pose') {
      const p = performers.get(msg.src) || createPerformer(msg.src, msg.src, 'phone');
      if (msg.w) {
        const lat = link.serverNow() - msg.t;
        p.latency = p.latency === null ? lat : p.latency * 0.9 + lat * 0.1;
      }
      applyFrame(p, msg, performance.now());
    }
  },
  onState(s) {
    if (s === 'closed') toast('서버와 연결이 끊겼어요. 다시 연결하는 중입니다.');
  },
});

// ───────────────────────── local sources: 데모 / 재생 ─────────────────────────
const localSources = new Map(); // id → (nowMs) => frame
function addDemo() {
  if (performers.has('demo')) return;
  createPerformer('demo', '데모 댄서', 'demo');
  const t0 = performance.now();
  localSources.set('demo', (now) => ({ ...synthFrame((now - t0) / 1000), t: now }));
  setPressed($('tDemo'), true);
}
function removeDemo() {
  localSources.delete('demo');
  removePerformer('demo');
}

let replaySeq = 0;
function addReplay(data) {
  for (const perf of data.performers || []) {
    if (!perf.frames?.length) continue;
    const id = 'replay' + ++replaySeq;
    createPerformer(id, `${perf.name} 재생`, 'replay');
    const frames = perf.frames;
    const dur = frames[frames.length - 1].t + 33;
    const t0 = performance.now();
    let idx = 0;
    let lastLoop = 0;
    localSources.set(id, (now) => {
      const el = (now - t0) % dur;
      const loop = Math.floor((now - t0) / dur);
      if (loop !== lastLoop) { idx = 0; lastLoop = loop; performers.get(id)?.solver.reset(); }
      while (idx < frames.length - 1 && frames[idx + 1].t <= el) idx++;
      const f = frames[idx];
      return { w: f.w, i: f.i, ar: f.ar, t: now };
    });
  }
}

// ───────────────────────── recording ─────────────────────────
const rec = { on: false, start: 0, tracks: new Map() };
function recordFrame(p, frame) {
  if (!rec.tracks.has(p.id)) rec.tracks.set(p.id, { name: p.name, frames: [] });
  if (!frame.w) return;
  const tr = rec.tracks.get(p.id);
  const t = Math.round(performance.now() - rec.start);
  tr.frames.push({ t, w: frame.w, i: frame.i ?? null, ar: frame.ar ?? null });
}
function frameCount() {
  let n = 0;
  rec.tracks.forEach((t) => (n += t.frames.length));
  return n;
}
$('rec').onclick = () => {
  if (!rec.on) {
    rec.on = true;
    rec.start = performance.now();
    rec.tracks = new Map();
    $('rec').classList.add('recording');
    $('save').hidden = true;
  } else {
    rec.on = false;
    $('rec').classList.remove('recording');
    $('recLabel').textContent = '다시 녹화';
    const n = frameCount();
    $('save').hidden = n === 0;
    $('save').textContent = `JSON 저장 (${n}프레임)`;
    if (n === 0) toast('녹화된 동작이 없어요. 무대에 사람이 있을 때 녹화하세요.');
  }
};
$('save').onclick = () => {
  const data = {
    format: 'phone-mocap/v1',
    createdAt: new Date().toISOString(),
    coordinateSystem:
      'w = MediaPipe world landmarks (meters, origin = hip midpoint, +x image-right, +y down, +z away from camera). i = normalized image landmarks (0..1). t = ms from record start.',
    landmarks: LANDMARK_NAMES,
    performers: [...rec.tracks.values()].filter((t) => t.frames.length),
  };
  const blob = new Blob([JSON.stringify(data)], { type: 'application/json' });
  const a = document.createElement('a');
  const stamp = new Date().toISOString().slice(0, 19).replace(/[-:T]/g, '').replace(/(\d{8})/, '$1-');
  a.href = URL.createObjectURL(blob);
  a.download = `mocap-${stamp}.json`;
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 2000);
  toast('녹화 파일을 저장했어요. 이 창에 끌어다 놓으면 다시 재생됩니다.');
};

// ───────────────────────── drag & drop replay ─────────────────────────
let dragDepth = 0;
addEventListener('dragenter', (e) => { e.preventDefault(); dragDepth++; $('dropzone').hidden = false; });
addEventListener('dragleave', () => { if (--dragDepth <= 0) { dragDepth = 0; $('dropzone').hidden = true; } });
addEventListener('dragover', (e) => e.preventDefault());
addEventListener('drop', async (e) => {
  e.preventDefault();
  dragDepth = 0;
  $('dropzone').hidden = true;
  const file = e.dataTransfer.files[0];
  if (!file) return;
  try {
    const data = JSON.parse(await file.text());
    if (data.format !== 'phone-mocap/v1') throw new Error();
    addReplay(data);
  } catch {
    toast('phone-mocap에서 저장한 JSON 파일만 재생할 수 있어요.');
  }
});

// ───────────────────────── UI chrome ─────────────────────────
function setPressed(btn, on) { btn.setAttribute('aria-pressed', String(on)); }
function bindToggle(id, keyName, apply) {
  const btn = $(id);
  btn.onclick = () => {
    settings[keyName] = !settings[keyName];
    setPressed(btn, settings[keyName]);
    apply(settings[keyName]);
  };
}
bindToggle('tMirror', 'mirror', (v) => performers.forEach((p) => { p.solver.opts.mirror = v; p.solver.reset(); }));
bindToggle('tRoot', 'rootMotion', (v) => performers.forEach((p) => { p.solver.opts.rootMotion = v; p.solver.reset(); }));
bindToggle('tSkel', 'skeleton', (v) => performers.forEach((p) => p.avatar.setSkeleton(v)));
$('smooth').oninput = (e) => {
  settings.smoothing = Number(e.target.value);
  performers.forEach((p) => p.solver.setSmoothing(settings.smoothing));
};
$('tFront').onclick = () => {
  camera.position.copy(HOME.pos);
  controls.target.copy(HOME.target);
};
$('tDemo').onclick = () => (performers.has('demo') ? removeDemo() : addDemo());
$('emptyDemo').onclick = addDemo;

let connectFolded = false;
function setFold(f) {
  connectFolded = f;
  $('connect').hidden = f;
  $('unfold').hidden = !f;
}
$('fold').onclick = () => setFold(true);
$('unfold').onclick = () => setFold(false);

function refreshChrome() {
  const anyone = [...performers.values()].some((p) => p.gotPose);
  $('empty').hidden = anyone || performers.size > 0;
  const phones = [...performers.values()].some((p) => p.kind === 'phone' && p.gotPose);
  if (phones && !connectFolded && !refreshChrome.autoFolded) { refreshChrome.autoFolded = true; setFold(true); }
}

let toastTimer;
function toast(text) {
  const el = $('toast');
  el.textContent = text;
  el.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => (el.hidden = true), 3200);
}

// QR / 접속 주소
fetch('/api/info')
  .then((r) => r.json())
  .then((info) => {
    const sel = $('ipSelect');
    const show = (u) => {
      $('qr').src = `/api/qr.svg?text=${encodeURIComponent(u)}`;
      $('url').textContent = u;
    };
    if (!info.captureUrls.length) {
      $('url').textContent = '와이파이 주소를 찾지 못했어요. PC의 네트워크 연결을 확인하세요.';
      return;
    }
    show(info.captureUrls[0]);
    if (info.captureUrls.length > 1) {
      sel.hidden = false;
      sel.innerHTML = info.captureUrls.map((u) => `<option>${u}</option>`).join('');
      sel.onchange = () => show(sel.value);
    }
  })
  .catch(() => ($('url').textContent = '서버(npm start)가 켜져 있는지 확인하세요.'));

// 통계 갱신 (4Hz)
setInterval(() => {
  const now = performance.now();
  for (const p of performers.values()) {
    const stale = now - p.lastFrame > 1200;
    if (stale && p.avatar.group.visible && p.kind === 'phone') p.avatar.group.visible = false;
    const parts = [];
    if (p.gotPose && !stale) parts.push(`${Math.round(p.fps)}fps`);
    if (p.kind === 'phone' && p.latency !== null && !stale) parts.push(`${Math.round(p.latency)}ms`);
    if (p.kind === 'phone' && !p.gotPose) parts.push('연결됨');
    p.li.querySelector('.stat').textContent = parts.join('  ');
  }
  if (rec.on) {
    const s = Math.floor((now - rec.start) / 1000);
    $('recLabel').textContent = `녹화 중 ${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
  }
}, 250);

// ───────────────────────── loop ─────────────────────────
let lastLocal = 0;
renderer.setAnimationLoop((now) => {
  if (now - lastLocal >= 1000 / 30) {
    // 로컬 소스는 폰과 비슷한 30fps로 공급
    lastLocal = now;
    for (const [id, next] of localSources) {
      const p = performers.get(id);
      if (p) applyFrame(p, next(now), now);
    }
  }
  controls.update();
  renderer.render(scene, camera);
});

// 디버깅/테스트용 핸들
window.__mocap = { performers, settings, link, addDemo };
