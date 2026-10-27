// touching-mocap hub: 실시간 중계 서버
// ─ HTTP  :8080  → PC 뷰어 (localhost는 보안 컨텍스트라 인증서 경고 없음)
// ─ HTTPS :8443  → 폰 캡처 페이지 (카메라 API는 HTTPS 필수 → 자체 서명 인증서 자동 생성)
// ─ /ws          → 폰(capture) → PC(viewer) 포즈 프레임 중계 + 시계 동기화(ping/pong)
import http from 'node:http';
import https from 'node:https';
import fs from 'node:fs';
import fsp from 'node:fs/promises';
import path from 'node:path';
import os from 'node:os';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';
import { WebSocketServer } from 'ws';
import selfsigned from 'selfsigned';
import QRCode from 'qrcode';

const ROOT = path.dirname(fileURLToPath(import.meta.url));
const WEB_DIR = path.resolve(ROOT, '../../apps/web'); // 정적 웹(촬영·뷰어) 위치
const HTTP_PORT = Number(process.env.HTTP_PORT) || 8080;
const HTTPS_PORT = Number(process.env.HTTPS_PORT) || 8443;
const MODEL_DIR = path.join(ROOT, 'models');
const CERT_DIR = path.join(ROOT, '.cert');

// ───────────────────────── network helpers ─────────────────────────
function lanIPs() {
  const out = [];
  for (const [name, addrs] of Object.entries(os.networkInterfaces())) {
    for (const a of addrs || []) {
      if (a.family !== 'IPv4' || a.internal) continue;
      if (a.address.startsWith('169.254.')) continue; // link-local
      // 무선 인터페이스(en0 / wlan / Wi-Fi)를 앞으로
      const score = /^(en0|wlan|wl|wi-?fi)/i.test(name) ? 0 : /^(en|eth)/i.test(name) ? 1 : 2;
      out.push({ name, address: a.address, score });
    }
  }
  return out.sort((a, b) => a.score - b.score).map((a) => a.address);
}

function loadOrCreateCert(ips) {
  const keyPath = path.join(CERT_DIR, 'key.pem');
  const certPath = path.join(CERT_DIR, 'cert.pem');
  const metaPath = path.join(CERT_DIR, 'meta.json');
  try {
    const meta = JSON.parse(fs.readFileSync(metaPath, 'utf8'));
    const sameIps = JSON.stringify(meta.ips) === JSON.stringify(ips);
    if (sameIps && Date.now() < meta.expires) {
      return { key: fs.readFileSync(keyPath), cert: fs.readFileSync(certPath) };
    }
  } catch { /* 없으면 새로 생성 */ }
  const pems = selfsigned.generate([{ name: 'commonName', value: 'phone-mocap.local' }], {
    days: 365,
    keySize: 2048,
    algorithm: 'sha256',
    extensions: [
      { name: 'basicConstraints', cA: false },
      { name: 'keyUsage', digitalSignature: true, keyEncipherment: true },
      { name: 'extKeyUsage', serverAuth: true },
      {
        name: 'subjectAltName',
        altNames: [{ type: 2, value: 'localhost' }, { type: 7, ip: '127.0.0.1' }, ...ips.map((ip) => ({ type: 7, ip }))],
      },
    ],
  });
  fs.mkdirSync(CERT_DIR, { recursive: true });
  fs.writeFileSync(keyPath, pems.private);
  fs.writeFileSync(certPath, pems.cert);
  fs.writeFileSync(metaPath, JSON.stringify({ ips, expires: Date.now() + 360 * 864e5 }));
  return { key: pems.private, cert: pems.cert };
}

// ───────────────────────── model cache ─────────────────────────
// 폰이 구글 CDN에 직접 못 가도(전시장 로컬 와이파이 등) 서버가 한 번 받아서 캐시해 둔다.
const MODEL_RE = /^pose_landmarker_(lite|full|heavy)\.task$/;
const modelJobs = new Map();
function ensureModel(file) {
  const m = MODEL_RE.exec(file);
  if (!m) return Promise.reject(new Error('unknown model'));
  const dest = path.join(MODEL_DIR, file);
  if (fs.existsSync(dest)) return Promise.resolve(dest);
  if (modelJobs.has(file)) return modelJobs.get(file);
  const url = `https://storage.googleapis.com/mediapipe-models/pose_landmarker/pose_landmarker_${m[1]}/float16/1/${file}`;
  const job = (async () => {
    const res = await fetch(url);
    if (!res.ok) throw new Error(`download failed ${res.status}`);
    const buf = Buffer.from(await res.arrayBuffer());
    await fsp.mkdir(MODEL_DIR, { recursive: true });
    const tmp = dest + '.part';
    await fsp.writeFile(tmp, buf);
    await fsp.rename(tmp, dest);
    console.log(`  ✓ 모델 캐시: models/${file} (${(buf.length / 1e6).toFixed(1)} MB)`);
    return dest;
  })().finally(() => modelJobs.delete(file));
  modelJobs.set(file, job);
  return job;
}

// ───────────────────────── static files ─────────────────────────
const TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.map': 'application/json; charset=utf-8',
  '.wasm': 'application/wasm',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.ico': 'image/x-icon',
  '.task': 'application/octet-stream',
};
// npm workspaces는 의존성을 루트 node_modules로 끌어올리므로(hoist) 경로를 하드코딩하지 않고
// apps/web 기준으로 패키지 위치를 찾는다.
const webRequire = createRequire(path.join(WEB_DIR, 'package.json'));
function packageRoot(name) {
  let dir = path.dirname(webRequire.resolve(name));
  while (dir !== path.dirname(dir)) {
    const pj = path.join(dir, 'package.json');
    if (fs.existsSync(pj) && JSON.parse(fs.readFileSync(pj, 'utf8')).name === name) return dir + path.sep;
    dir = path.dirname(dir);
  }
  throw new Error(`패키지를 찾을 수 없음: ${name} (npm install 했는지 확인)`);
}
const MOUNTS = [
  ['/vendor/three/', packageRoot('three')],
  ['/vendor/mediapipe/', packageRoot('@mediapipe/tasks-vision')],
  ['/', WEB_DIR + path.sep],
];

function safeJoin(base, rel) {
  const p = path.resolve(base, '.' + path.posix.normalize('/' + rel));
  return p.startsWith(path.resolve(base)) ? p : null;
}

async function sendFile(res, file, cache) {
  try {
    const st = await fsp.stat(file);
    if (!st.isFile()) throw new Error('not a file');
    res.writeHead(200, {
      'Content-Type': TYPES[path.extname(file).toLowerCase()] || 'application/octet-stream',
      'Content-Length': st.size,
      'Cache-Control': cache ? 'public, max-age=86400' : 'no-cache',
    });
    fs.createReadStream(file).pipe(res);
  } catch {
    res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' });
    res.end('Not found');
  }
}

function info() {
  const ips = lanIPs();
  return {
    ips,
    httpPort: HTTP_PORT,
    httpsPort: HTTPS_PORT,
    captureUrls: ips.map((ip) => `https://${ip}:${HTTPS_PORT}/capture`),
    viewerUrl: `http://localhost:${HTTP_PORT}/`,
  };
}

function makeHandler(isHttps) {
  return async (req, res) => {
    const url = new URL(req.url, 'http://x');
    let p = decodeURIComponent(url.pathname);

    if (p === '/api/info') {
      res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-cache' });
      return res.end(JSON.stringify(info()));
    }
    if (p === '/api/qr.svg') {
      const text = url.searchParams.get('text') || '';
      const svg = await QRCode.toString(text, { type: 'svg', margin: 1, errorCorrectionLevel: 'M', color: { dark: '#221c27', light: '#00000000' } });
      res.writeHead(200, { 'Content-Type': 'image/svg+xml', 'Cache-Control': 'no-cache' });
      return res.end(svg);
    }
    if (p === '/api/pose' && req.method === 'POST') return handleHttpCapture(req, res, url);
    if (p.startsWith('/models/')) {
      const file = p.slice('/models/'.length);
      try {
        return sendFile(res, await ensureModel(file), true);
      } catch (e) {
        res.writeHead(502, { 'Content-Type': 'text/plain; charset=utf-8' });
        return res.end('model unavailable: ' + e.message);
      }
    }
    // 기본 진입점: HTTPS(폰)는 캡처, HTTP(PC)는 뷰어
    if (p === '/') p = isHttps ? '/capture.html' : '/viewer.html';
    else if (p === '/capture' || p === '/viewer') p += '.html';

    for (const [prefix, base] of MOUNTS) {
      if (!p.startsWith(prefix)) continue;
      const file = safeJoin(base, p.slice(prefix.length));
      if (file) return sendFile(res, file, prefix.startsWith('/vendor/'));
    }
    res.writeHead(404).end();
  };
}

// ───────────────────────── websocket relay ─────────────────────────
const wss = new WebSocketServer({ noServer: true, perMessageDeflate: false });
const clients = new Map(); // ws → { id, role, name, frames, lastFps }
let idSeq = 0;
const nextId = () => (++idSeq).toString(36) + Math.random().toString(36).slice(2, 5);

function viewers() {
  return [...clients].filter(([, c]) => c.role === 'viewer').map(([ws]) => ws);
}
function captures() {
  return [...clients.values()].filter((c) => c.role === 'capture').concat([...httpCaptures.values()]);
}
function toViewers(payload) {
  for (const ws of viewers()) {
    // 느린 뷰어는 큐에 쌓지 않고 프레임을 버린다 → 지연 누적 방지
    if (ws.readyState === 1 && ws.bufferedAmount < 512 * 1024) ws.send(payload);
  }
}
function peerList() {
  return captures().map(({ id, name }) => ({ id, name }));
}

wss.on('connection', (ws, req) => {
  const q = new URL(req.url, 'http://x').searchParams;
  const role = q.get('role') === 'capture' ? 'capture' : 'viewer';
  const c = { id: nextId(), role, name: (q.get('name') || role).slice(0, 24), frames: 0, lastFps: 0 };
  clients.set(ws, c);
  ws.send(JSON.stringify({ type: 'welcome', id: c.id, role, ts: Date.now() }));

  if (role === 'capture') {
    console.log(`  📱 폰 연결: ${c.name} (${req.socket.remoteAddress?.replace('::ffff:', '')})`);
    toViewers(JSON.stringify({ type: 'peer', event: 'join', id: c.id, name: c.name }));
  } else {
    ws.send(JSON.stringify({ type: 'peers', list: peerList() }));
  }

  ws.on('message', (data) => {
    let msg;
    try { msg = JSON.parse(data); } catch { return; }
    if (msg.type === 'ping') {
      ws.send(JSON.stringify({ type: 'pong', t0: msg.t0, ts: Date.now() }));
      return;
    }
    if (role === 'capture') onCaptureMessage(c, msg);
  });

  ws.on('close', () => {
    clients.delete(ws);
    if (role === 'capture') {
      console.log(`  📴 폰 연결 끊김: ${c.name}`);
      toViewers(JSON.stringify({ type: 'peer', event: 'leave', id: c.id }));
    }
  });
  ws.on('error', () => {});
});

function onCaptureMessage(c, msg) {
  if (msg.type === 'pose') {
    c.frames++;
    msg.src = c.id;
    toViewers(JSON.stringify(msg));
  } else if (msg.type === 'hello' && typeof msg.name === 'string') {
    c.name = msg.name.slice(0, 24);
    toViewers(JSON.stringify({ type: 'peer', event: 'rename', id: c.id, name: c.name }));
  }
}

// ── HTTPS POST 폴백: iOS Safari가 자체 서명 인증서로 wss를 거부할 때 폰이 이 경로로 전환
const httpCaptures = new Map(); // cid → client
async function handleHttpCapture(req, res, url) {
  let body = '';
  for await (const chunk of req) {
    body += chunk;
    if (body.length > 64 * 1024) return res.writeHead(413).end();
  }
  let msg;
  try { msg = JSON.parse(body); } catch { return res.writeHead(400).end(); }
  const reply = (obj) => {
    res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
    res.end(JSON.stringify(obj));
  };
  if (msg.type === 'ping') return reply({ type: 'pong', t0: msg.t0, ts: Date.now() });
  const cid = (url.searchParams.get('cid') || '').slice(0, 32);
  if (!cid) return res.writeHead(400).end();
  let c = httpCaptures.get(cid);
  if (!c) {
    c = { id: nextId(), role: 'capture', name: (url.searchParams.get('name') || 'phone').slice(0, 24), frames: 0, lastFps: 0, lastSeen: 0 };
    httpCaptures.set(cid, c);
    console.log(`  📱 폰 연결(HTTPS 폴백): ${c.name} (${req.socket.remoteAddress?.replace('::ffff:', '')})`);
    toViewers(JSON.stringify({ type: 'peer', event: 'join', id: c.id, name: c.name }));
  }
  c.lastSeen = Date.now();
  onCaptureMessage(c, msg);
  reply({ type: 'ack', ts: Date.now() });
}
setInterval(() => {
  for (const [cid, c] of httpCaptures) {
    if (Date.now() - c.lastSeen < 5000) continue;
    httpCaptures.delete(cid);
    console.log(`  📴 폰 연결 끊김: ${c.name}`);
    toViewers(JSON.stringify({ type: 'peer', event: 'leave', id: c.id }));
  }
}, 1000);

// 상태 표시 (TTY일 때만 한 줄 갱신)
setInterval(() => {
  const caps = captures();
  for (const c of caps) { c.lastFps = c.frames / 2; c.frames = 0; }
  if (!process.stdout.isTTY || caps.length === 0) return;
  const line = caps.map((c) => `${c.name} ${c.lastFps.toFixed(0)}fps`).join('  |  ');
  process.stdout.write(`\r  ▶ 스트리밍: ${line}  · 뷰어 ${viewers().length}개      `);
}, 2000);

function onUpgrade(req, socket, head) {
  if (new URL(req.url, 'http://x').pathname !== '/ws') return socket.destroy();
  wss.handleUpgrade(req, socket, head, (ws) => wss.emit('connection', ws, req));
}

// ───────────────────────── boot ─────────────────────────
const ips = lanIPs();
const { key, cert } = loadOrCreateCert(ips);
const httpServer = http.createServer(makeHandler(false));
const httpsServer = https.createServer({ key, cert }, makeHandler(true));
httpServer.on('upgrade', onUpgrade);
httpsServer.on('upgrade', onUpgrade);

function listen(server, port, label) {
  return new Promise((resolve, reject) => {
    server.once('error', (e) => reject(new Error(`${label} 포트 ${port} 사용 불가: ${e.code}`)));
    server.listen(port, '0.0.0.0', resolve);
  });
}

try {
  await listen(httpServer, HTTP_PORT, 'HTTP');
  await listen(httpsServer, HTTPS_PORT, 'HTTPS');
} catch (e) {
  console.error('\n  ✗ ' + e.message + '\n    다른 포트로 실행: HTTP_PORT=9080 HTTPS_PORT=9443 npm start\n');
  process.exit(1);
}

const i = info();
console.log('\n  ── touching-mocap hub ─────────────────────────────────────────');
console.log(`  PC 뷰어   : ${i.viewerUrl}`);
if (i.captureUrls.length) {
  console.log(`  폰 캡처   : ${i.captureUrls[0]}`);
  for (const u of i.captureUrls.slice(1)) console.log(`              ${u}`);
  console.log('\n  폰 카메라로 아래 QR을 스캔하세요 (PC와 같은 와이파이):');
  console.log(await QRCode.toString(i.captureUrls[0], { type: 'terminal', small: true }));
  console.log('  · 첫 접속 시 "안전하지 않음" 경고 → [고급/세부사항] → [계속 방문] 으로 통과');
} else {
  console.log('  ⚠ LAN IP를 찾지 못했습니다. 와이파이 연결을 확인하세요.');
}
console.log('  ────────────────────────────────────────────────────────\n');

// 첫 폰 접속이 빠르도록 lite 모델을 미리 받아 둔다 (실패해도 폰이 구글 CDN에서 직접 받음)
ensureModel('pose_landmarker_lite.task').catch(() =>
  console.log('  ⚠ 모델 사전 다운로드 실패 — 폰이 인터넷으로 직접 받습니다.'),
);
