// 스모크 테스트: hub 실행 → 가짜 폰 연결 → 뷰어가 포즈 프레임을 받는지 + 정적 파일이 서빙되는지 확인
//   npm run smoke   (성공 시 exit 0, 실패 시 exit 1)
import { spawn } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import WebSocket from 'ws';

const HUB = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const HTTP_PORT = 18080;
const HTTPS_PORT = 18443;
const env = { ...process.env, HTTP_PORT: String(HTTP_PORT), HTTPS_PORT: String(HTTPS_PORT) };
const procs = [];
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

function run(args) {
  const p = spawn(process.execPath, args, { cwd: HUB, env, stdio: ['ignore', 'pipe', 'pipe'] });
  p.stderr.on('data', (d) => process.stderr.write(`[${args[0]}] ${d}`));
  procs.push(p);
  return p;
}
function cleanup() { for (const p of procs) p.kill(); }

async function waitForHub() {
  for (let i = 0; i < 50; i++) {
    try {
      const r = await fetch(`http://localhost:${HTTP_PORT}/api/info`);
      if (r.ok) return;
    } catch { /* not up yet */ }
    await sleep(200);
  }
  throw new Error('hub가 10초 안에 뜨지 않음');
}

const checks = [];
const ok = (name, pass, detail = '') => {
  checks.push(pass);
  console.log(`${pass ? '✓' : '✗'} ${name}${detail ? ` — ${detail}` : ''}`);
};

try {
  run(['server.js']);
  await waitForHub();
  ok('hub 기동', true);

  for (const url of ['/viewer', '/capture', '/vendor/three/build/three.module.js', '/vendor/mediapipe/wasm/vision_wasm_internal.wasm']) {
    const r = await fetch(`http://localhost:${HTTP_PORT}${url}`);
    ok(`GET ${url}`, r.ok, String(r.status));
  }

  let poses = 0;
  const viewer = new WebSocket(`ws://localhost:${HTTP_PORT}/ws?role=viewer`);
  viewer.on('message', (d) => { if (JSON.parse(d).type === 'pose') poses++; });
  await new Promise((r, j) => { viewer.on('open', r); viewer.on('error', j); });

  run(['tools/fake-phone.js', `ws://localhost:${HTTP_PORT}`, 'smoke-phone']);
  await sleep(3000);
  ok('뷰어가 포즈 프레임 수신', poses > 30, `${poses}개 / 3초`);
  viewer.close();
} catch (e) {
  ok('실행', false, e.message);
} finally {
  cleanup();
}
const failed = checks.filter((c) => !c).length;
console.log(failed ? `\n실패 ${failed}개` : '\n모두 통과');
process.exit(failed ? 1 : 0);
