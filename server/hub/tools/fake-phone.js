// 폰 없이 파이프라인 시험: 합성 댄서 프레임을 '가짜 폰'으로 서버에 30fps 스트리밍
//   npm run fake            (기본 ws://localhost:8080)
//   node tools/fake-phone.js ws://192.168.0.10:8080 "가짜폰 2"
import WebSocket from 'ws';
import { synthFrame } from '../../../apps/web/js/synth.js';

const base = process.argv[2] || `ws://localhost:${process.env.HTTP_PORT || 8080}`;
const name = process.argv[3] || '가짜 폰';
const ws = new WebSocket(`${base}/ws?role=capture&name=${encodeURIComponent(name)}`);
let seq = 0;
const t0 = Date.now();

ws.on('open', () => {
  console.log(`connected → ${base} as "${name}" (Ctrl+C to stop)`);
  setInterval(() => {
    const now = Date.now();
    const f = synthFrame((now - t0) / 1000, { phase: name.length });
    ws.send(JSON.stringify({ type: 'pose', seq: ++seq, t: now, inf: 0, fps: 30, ...f }));
  }, 1000 / 30);
});
ws.on('error', (e) => {
  console.error('연결 실패:', e.message, '\n서버(npm start)가 켜져 있는지 확인하세요.');
  process.exit(1);
});
ws.on('close', () => process.exit(0));
