// 서버 링크: WebSocket 우선, 실패 시(iOS Safari + 자체 서명 인증서) HTTPS POST로 자동 전환
// + 서버 시계 동기화(NTP 방식, 최소 RTT 샘플 채택) + 자동 재연결
export function openLink({ role, name = role, onMessage = () => {}, onState = () => {} }) {
  let ws = null;
  let mode = 'ws';
  let closed = false;
  let retry = 0;
  let everOpened = false;
  let wsFails = 0;
  let pingTimer = null;
  let httpOk = false;
  let inflight = 0;
  const cid = Math.random().toString(36).slice(2, 10);
  const samples = []; // { rtt, offset }

  const link = {
    offset: 0, // serverTime - localTime
    rtt: null,
    id: null,
    get mode() { return mode; },
    get open() { return mode === 'http' ? httpOk : ws?.readyState === 1; },
    serverNow() { return Date.now() + this.offset; },
    send(obj) {
      // 송신이 밀리면 버린다: 실시간에선 최신 프레임이 오래된 프레임보다 중요
      if (mode === 'http') return httpSend(obj);
      if (!ws || ws.readyState !== 1 || ws.bufferedAmount > 64 * 1024) return false;
      ws.send(JSON.stringify(obj));
      return true;
    },
    rename(n) { name = n; this.send({ type: 'hello', name: n }); },
    close() { closed = true; clearInterval(pingTimer); ws?.close(); },
  };

  function handle(msg) {
    if (!msg) return;
    if (msg.type === 'pong') {
      const t1 = Date.now();
      const rtt = t1 - msg.t0;
      samples.push({ rtt, offset: msg.ts - (msg.t0 + t1) / 2 });
      if (samples.length > 12) samples.shift();
      link.offset = samples.reduce((a, b) => (b.rtt < a.rtt ? b : a)).offset;
      link.rtt = rtt;
      return;
    }
    if (msg.type === 'welcome') link.id = msg.id;
    onMessage(msg);
  }

  const ping = () => link.send({ type: 'ping', t0: Date.now() });
  function startPings() {
    [0, 150, 300, 450, 600].forEach((d) => setTimeout(ping, d)); // 처음엔 빠르게 여러 번
    clearInterval(pingTimer);
    pingTimer = setInterval(ping, 2000);
  }

  // ── WebSocket
  function connect() {
    const proto = location.protocol === 'https:' ? 'wss' : 'ws';
    ws = new WebSocket(`${proto}://${location.host}/ws?role=${role}&name=${encodeURIComponent(name)}`);
    onState('connecting');
    const guard = setTimeout(() => ws.readyState === 0 && ws.close(), 4000); // 무한 대기 방지
    ws.onopen = () => {
      clearTimeout(guard);
      retry = 0;
      everOpened = true;
      onState('open');
      startPings();
    };
    ws.onmessage = (ev) => {
      try { handle(JSON.parse(ev.data)); } catch { /* ignore */ }
    };
    ws.onclose = () => {
      clearTimeout(guard);
      clearInterval(pingTimer);
      if (closed) return;
      if (!everOpened && role === 'capture' && location.protocol === 'https:' && ++wsFails >= 2) {
        switchToHttp();
        return;
      }
      onState('closed');
      setTimeout(connect, Math.min(5000, 400 * 2 ** retry++));
    };
    ws.onerror = () => {};
  }

  // ── HTTPS POST 폴백 (같은 출처라 페이지에서 허용한 인증서를 그대로 씀)
  function switchToHttp() {
    mode = 'http';
    console.info('[link] WebSocket 실패 → HTTPS POST 모드로 전환');
    onState('connecting');
    startPings();
  }
  function httpSend(obj) {
    if (inflight >= 2) return false;
    inflight++;
    fetch(`/api/pose?cid=${cid}&name=${encodeURIComponent(name)}`, {
      method: 'POST',
      headers: { 'Content-Type': 'text/plain' },
      body: JSON.stringify(obj),
    })
      .then((r) => (r.ok ? r.json() : Promise.reject(new Error(r.status))))
      .then((msg) => {
        if (!httpOk) { httpOk = true; onState('open'); }
        handle(msg);
      })
      .catch(() => {
        if (httpOk) { httpOk = false; onState('closed'); }
      })
      .finally(() => inflight--);
    return true;
  }

  connect();
  return link;
}
