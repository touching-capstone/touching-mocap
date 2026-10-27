import { PoseLandmarker, FilesetResolver } from '@mediapipe/tasks-vision';
import * as THREE from 'three';
import { Mannequin } from './avatar.js';
import { PoseSolver, CONNECTIONS, packLandmarks } from './pose-core.js';
import { openLink } from './net.js';

const $ = (id) => document.getElementById(id);
const video = $('video');
const overlay = $('overlay');
const ctx = overlay.getContext('2d');
const TAPE = '#ff4f9a';

const store = {
  get(k) { try { return localStorage.getItem(k); } catch { return null; } },
  set(k, v) { try { localStorage.setItem(k, v); } catch { /* private mode */ } },
};

const state = {
  running: false,
  source: 'camera',
  facing: 'user',
  model: 'lite',
  mini: true,
  stream: null,
  file: null,
  landmarker: null,
  loadedModel: null,
  delegate: '',
  seq: 0,
  lastTs: 0,
  lastVideoTime: -1,
  fps: 0,
  lastFrameAt: 0,
  inf: 0,
  lastEmptySent: 0,
};

// ───────────────────────── 이름 / 링크 ─────────────────────────
let name = store.get('mocap.name') || `폰 ${Math.random().toString(36).slice(2, 5).toUpperCase()}`;
$('nameInput').value = name;
$('nameTag').textContent = name;

const LINK_TEXT = { open: 'PC 무대에 연결됨', connecting: 'PC 찾는 중', closed: 'PC 없이 혼자 실행 중' };
const link = openLink({
  role: 'capture',
  name,
  onState(s) {
    $('linkState').dataset.state = s;
    $('linkState').textContent = LINK_TEXT[s];
  },
});

// ───────────────────────── 포즈 모델 ─────────────────────────
let fileset = null;
async function getLandmarker(model) {
  if (state.landmarker && state.loadedModel === model) return state.landmarker;
  setPerf('포즈 모델 불러오는 중');
  fileset ??= await FilesetResolver.forVisionTasks('/vendor/mediapipe/wasm');
  const paths = [
    `/models/pose_landmarker_${model}.task`, // PC 서버 캐시 (오프라인 전시용)
    `https://storage.googleapis.com/mediapipe-models/pose_landmarker/pose_landmarker_${model}/float16/1/pose_landmarker_${model}.task`,
  ];
  // ?delegate=CPU 로 강제 가능 (GPU 위임이 불안정한 기기 디버깅용)
  const forced = new URLSearchParams(location.search).get('delegate')?.toUpperCase();
  const delegates = forced === 'CPU' || forced === 'GPU' ? [forced] : ['GPU', 'CPU'];
  let lm = null;
  let lastErr = null;
  for (const modelAssetPath of paths) {
    for (const delegate of delegates) {
      try {
        lm = await PoseLandmarker.createFromOptions(fileset, {
          baseOptions: { modelAssetPath, delegate },
          runningMode: 'VIDEO',
          numPoses: 1,
          minPoseDetectionConfidence: 0.5,
          minPosePresenceConfidence: 0.5,
          minTrackingConfidence: 0.5,
        });
        state.delegate = delegate;
        break;
      } catch (e) {
        lastErr = e;
      }
    }
    if (lm) break;
  }
  if (!lm) throw Object.assign(new Error('model'), { cause: lastErr, code: 'model' });
  state.landmarker?.close();
  state.landmarker = lm;
  state.loadedModel = model;
  return lm;
}

// ───────────────────────── 입력 소스 ─────────────────────────
function setMirrored(on) {
  video.classList.toggle('mirrored', on);
  overlay.classList.toggle('mirrored', on);
}

function stopSource() {
  state.stream?.getTracks().forEach((t) => t.stop());
  state.stream = null;
  video.pause();
}

async function startCamera() {
  if (!window.isSecureContext) throw Object.assign(new Error('insecure'), { code: 'insecure' });
  if (!navigator.mediaDevices?.getUserMedia) throw Object.assign(new Error('nocam'), { code: 'nocam' });
  stopSource(); // 일부 안드로이드는 이전 카메라를 먼저 닫아야 전환 가능
  const stream = await navigator.mediaDevices.getUserMedia({
    audio: false,
    video: { facingMode: state.facing, width: { ideal: 640 }, height: { ideal: 480 }, frameRate: { ideal: 30, max: 30 } },
  });
  if (video.src) { URL.revokeObjectURL(video.src); video.removeAttribute('src'); }
  state.stream = stream;
  video.srcObject = stream;
  video.loop = false;
  await video.play();
  state.source = 'camera';
  setMirrored(state.facing === 'user');
}

async function startFile(file) {
  stopSource();
  video.srcObject = null;
  if (video.src) URL.revokeObjectURL(video.src);
  video.src = URL.createObjectURL(file);
  video.loop = true;
  video.muted = true;
  await video.play();
  state.source = 'file';
  state.file = file;
  setMirrored(false);
}

// ───────────────────────── 메인 루프 ─────────────────────────
// 새 비디오 프레임이 나올 때마다 1회 추론 (rVFC 미지원 브라우저는 rAF + currentTime 비교)
const hasRVFC = 'requestVideoFrameCallback' in HTMLVideoElement.prototype;
let loopGen = 0; // 재시작 시 이전 루프가 겹쳐 돌지 않도록
function schedule(gen) {
  if (!state.running || gen !== loopGen) return;
  if (hasRVFC) video.requestVideoFrameCallback(() => tick(gen));
  else requestAnimationFrame(() => tick(gen));
}
function tick(gen) {
  if (!state.running || gen !== loopGen) return;
  try { processFrame(); } catch (e) { console.error(e); }
  schedule(gen);
}

function processFrame() {
  if (video.readyState < 2 || !video.videoWidth || !state.landmarker) return;
  if (video.currentTime === state.lastVideoTime) return;
  state.lastVideoTime = video.currentTime;

  const tCap = link.serverNow(); // 서버 시계 기준 캡처 시각 → 뷰어에서 지연 계산
  const t0 = performance.now();
  const ts = Math.max(Math.round(t0), state.lastTs + 1); // MediaPipe는 단조 증가 타임스탬프 필요
  state.lastTs = ts;
  const res = state.landmarker.detectForVideo(video, ts);
  const now = performance.now();
  state.inf = state.inf * 0.85 + (now - t0) * 0.15;
  if (state.lastFrameAt) state.fps = state.fps * 0.9 + (1000 / (now - state.lastFrameAt)) * 0.1;
  state.lastFrameAt = now;

  if (overlay.width !== video.videoWidth || overlay.height !== video.videoHeight) {
    overlay.width = video.videoWidth;
    overlay.height = video.videoHeight;
  }

  if (res.landmarks?.length && res.worldLandmarks?.length) {
    const frame = {
      type: 'pose',
      seq: ++state.seq,
      t: tCap,
      inf: Math.round(state.inf),
      fps: Math.round(state.fps),
      ar: Math.round((video.videoWidth / video.videoHeight) * 1e4) / 1e4,
      w: packLandmarks(res.worldLandmarks[0]),
      i: packLandmarks(res.landmarks[0]),
    };
    link.send(frame);
    drawOverlay(res.landmarks[0]);
    if (state.mini) miniView.update(frame, state.source === 'camera' && state.facing === 'user');
  } else {
    ctx.clearRect(0, 0, overlay.width, overlay.height);
    if (now - state.lastEmptySent > 250) {
      link.send({ type: 'pose', seq: ++state.seq, t: tCap, w: null });
      state.lastEmptySent = now;
    }
  }
}

function drawOverlay(lms) {
  const W = overlay.width, H = overlay.height;
  ctx.clearRect(0, 0, W, H);
  const lw = Math.max(3, W / 150);
  ctx.lineCap = 'round';
  ctx.lineWidth = lw;
  ctx.strokeStyle = TAPE;
  ctx.beginPath();
  for (const [a, b] of CONNECTIONS) {
    const A = lms[a], B = lms[b];
    if ((A.visibility ?? 1) < 0.5 || (B.visibility ?? 1) < 0.5) continue;
    ctx.moveTo(A.x * W, A.y * H);
    ctx.lineTo(B.x * W, B.y * H);
  }
  ctx.stroke();
  ctx.fillStyle = '#f4eff8';
  for (let k = 11; k < 33; k++) {
    const L = lms[k];
    if ((L.visibility ?? 1) < 0.5) continue;
    ctx.beginPath();
    ctx.arc(L.x * W, L.y * H, lw * 0.9, 0, Math.PI * 2);
    ctx.fill();
  }
}

// ───────────────────────── 폰 안의 3D 미리보기 (PC 없이도 확인) ─────────────────────────
const miniView = (() => {
  let renderer, scene, cam, avatar, solver;
  function init() {
    const canvas = $('miniCanvas');
    renderer = new THREE.WebGLRenderer({ canvas, antialias: true });
    renderer.setPixelRatio(Math.min(devicePixelRatio, 2));
    renderer.outputColorSpace = THREE.SRGBColorSpace;
    scene = new THREE.Scene();
    scene.background = new THREE.Color('#26212c');
    cam = new THREE.PerspectiveCamera(32, 3 / 4, 0.1, 50);
    cam.position.set(0, 1.05, 4.6);
    cam.lookAt(0, 0.88, 0);
    scene.add(new THREE.HemisphereLight('#cfc6ff', '#2b2430', 1.1));
    const key = new THREE.DirectionalLight('#ffe4c8', 2.2);
    key.position.set(2, 4, 3);
    scene.add(key);
    const floor = new THREE.Mesh(new THREE.CircleGeometry(1.2, 48), new THREE.MeshStandardMaterial({ color: '#3a3341', roughness: 0.85 }));
    floor.rotation.x = -Math.PI / 2;
    scene.add(floor);
    avatar = new Mannequin({ color: TAPE, shadows: false });
    scene.add(avatar.group);
    solver = new PoseSolver({ mirror: true, rootMotion: false, smoothing: 0.35 });
    const fit = () => {
      const r = canvas.getBoundingClientRect();
      if (r.width) renderer.setSize(r.width, r.height, false);
    };
    new ResizeObserver(fit).observe(canvas);
    fit();
  }
  return {
    update(frame, mirror) {
      if (!renderer) init();
      if (solver.opts.mirror !== mirror) { solver.opts.mirror = mirror; solver.reset(); }
      avatar.update(solver.solve(frame).pos);
      renderer.render(scene, cam);
    },
  };
})();

// ───────────────────────── 시작 / 정지 ─────────────────────────
let wakeLock = null;
async function keepAwake() {
  try { wakeLock = await navigator.wakeLock?.request('screen'); } catch { /* 미지원 */ }
}
document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'visible' && state.running) keepAwake();
});

const ERRORS = {
  NotAllowedError: '카메라 권한이 막혀 있어요. 브라우저 설정에서 이 사이트의 카메라를 허용한 뒤 다시 시작하세요.',
  NotFoundError: '사용할 수 있는 카메라를 찾지 못했어요. 영상 파일로 시도해 보세요.',
  OverconstrainedError: '이 카메라는 요청한 해상도를 지원하지 않아요. 카메라 전환 후 다시 시작하세요.',
  NotReadableError: '다른 앱이 카메라를 쓰고 있어요. 그 앱을 닫고 다시 시작하세요.',
  insecure: '카메라는 https 주소에서만 켜져요. PC 화면의 QR(https://…:8443)로 다시 접속하세요.',
  nocam: '이 브라우저는 카메라를 지원하지 않아요. Safari 또는 Chrome으로 열어 주세요.',
  model: '포즈 모델을 불러오지 못했어요. PC 서버 또는 폰의 인터넷 연결을 확인하세요.',
};
function notice(text) {
  $('notice').hidden = !text;
  $('notice').textContent = text || '';
}
$('notice').onclick = () => notice(null);

async function start(kind = state.source) {
  notice(null);
  $('go').disabled = true;
  try {
    const modelReady = getLandmarker(state.model); // 카메라 요청과 병렬로
    modelReady.catch(() => {}); // 카메라가 먼저 실패해도 미처리 거부 경고 방지
    if (kind === 'file' && state.file) await startFile(state.file);
    else await startCamera(); // 사용자 제스처 안에서 바로 호출 (iOS)
    await modelReady;
    state.running = true;
    state.lastVideoTime = -1;
    $('go').classList.add('running');
    $('go').textContent = '정지';
    $('mini').hidden = !state.mini;
    keepAwake();
    schedule(++loopGen);
  } catch (e) {
    console.error(e);
    notice(ERRORS[e.name] || ERRORS[e.code] || `시작하지 못했어요: ${e.message}`);
    stopSource();
  } finally {
    $('go').disabled = false;
  }
}

function stop() {
  state.running = false;
  if (state.source === 'camera') stopSource();
  else video.pause();
  ctx.clearRect(0, 0, overlay.width, overlay.height);
  link.send({ type: 'pose', seq: ++state.seq, t: link.serverNow(), w: null });
  $('go').classList.remove('running');
  $('go').textContent = '시작';
  setPerf('멈춤');
  wakeLock?.release().catch(() => {});
}

function setPerf(text) { $('perf').textContent = text; }
setInterval(() => {
  if (!state.running) return;
  const rtt = link.open && link.rtt !== null ? `  왕복 ${link.rtt}ms` : '';
  setPerf(`${Math.round(state.fps)}fps  추론 ${Math.round(state.inf)}ms${rtt}`);
}, 500);

// ───────────────────────── UI ─────────────────────────
function saveName() {
  const v = $('nameInput').value.trim();
  if (v && v !== name) {
    name = v;
    store.set('mocap.name', v);
    link.rename(v);
  }
  $('nameTag').textContent = name;
}

$('sheetStart').onclick = () => {
  saveName();
  $('sheet').hidden = true;
  start('camera');
};
$('sheetFile').onclick = () => {
  saveName();
  $('fileInput').click();
};
$('fileInput').onchange = (e) => {
  const file = e.target.files?.[0];
  if (!file) return;
  state.file = file;
  $('sheet').hidden = true;
  if (state.running) state.running = false;
  start('file');
  e.target.value = '';
};
$('go').onclick = () => (state.running ? stop() : start());
$('flip').onclick = () => {
  state.facing = state.facing === 'user' ? 'environment' : 'user';
  if (state.running || state.source === 'file') {
    state.running = false;
    start('camera');
  }
};
$('model').onchange = async (e) => {
  state.model = e.target.value;
  if (!state.running) return;
  try {
    await getLandmarker(state.model);
  } catch (err) {
    notice(ERRORS.model);
  }
};
$('miniToggle').onclick = () => {
  state.mini = !state.mini;
  $('miniToggle').setAttribute('aria-pressed', String(state.mini));
  $('mini').hidden = !state.mini || !state.running;
};

window.__capture = { state, link };
