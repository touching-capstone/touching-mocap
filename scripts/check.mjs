// 빠른 정적 점검: JS 문법, JSON 형식, Python 문법(uv가 있으면)
//   npm run check
import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const SKIP = new Set(['node_modules', '.venv', '.git', 'data', 'models', '.cert']);
let failed = 0;

function walk(dir, out = []) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    if (SKIP.has(e.name)) continue;
    const p = path.join(dir, e.name);
    if (e.isDirectory()) walk(p, out);
    else out.push(p);
  }
  return out;
}

for (const f of walk(ROOT)) {
  const rel = path.relative(ROOT, f);
  try {
    if (/\.(m?js)$/.test(f)) execFileSync(process.execPath, ['--check', f], { stdio: 'pipe' });
    else if (f.endsWith('.json')) JSON.parse(fs.readFileSync(f, 'utf8'));
  } catch (e) {
    failed++;
    console.log(`✗ ${rel}\n${String(e.stderr || e.message).trim()}\n`);
  }
}

const uv = spawnSync('uv', ['--version'], { stdio: 'ignore' });
if (uv.status === 0) {
  const py = spawnSync('uv', ['run', '--project', 'server/engine', 'python', '-m', 'compileall', '-q', 'server/engine/src'], {
    cwd: ROOT,
    stdio: 'inherit',
  });
  if (py.status !== 0) failed++;
} else {
  console.log('· uv가 없어 Python 점검은 건너뜀 (설치: brew install uv)');
}

console.log(failed ? `\n✗ 실패 ${failed}개` : '✓ check 통과');
process.exit(failed ? 1 : 0);
