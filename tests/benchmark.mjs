import { execFile } from 'node:child_process';
import { mkdir, mkdtemp } from 'node:fs/promises';
import { resolve, join } from 'node:path';
import { promisify } from 'node:util';
import { connect } from './client.mjs';

const root = resolve(import.meta.dirname, '..');
const cache = join(root, '.cache');
await mkdir(cache, { recursive: true });
const winShell = join(process.env.SystemRoot, 'System32/WindowsPowerShell/v1.0/powershell.exe');
const upstream = process.argv[2] ?? join(cache, 'runtime/node_modules/@deepseek-ai/dsh/lib/bin.js');
const execute = promisify(execFile);

for (const [kind, args] of [
  ['official', [upstream, '--profile', 'cua-mcp']],
  ['adapter', [resolve(process.argv[3] ?? join(root, 'src/server.mjs'))]],
]) {
  const location = await mkdtemp(join(cache, `bench-${kind}-`));
  const env = { ...process.env, AG_CUA_STATE: location, DSH_HOME: join(location, 'home'), TEMP: location, TMP: location };
  const client = await connect(process.execPath, args, { cwd: location, env });
  try {
    const tools = await client.request('tools/list').result;
    const schemaBytes = Buffer.byteLength(JSON.stringify(tools));
    const coldMs = Math.round(performance.now() - client.launched);
    const ms = [];
    let referenceBytes = 0;
    for (let i = 0; i < 6; i++) {
      const start = performance.now();
      const reference = await client.call('cua_get_api_reference');
      ms.push(Math.round((performance.now() - start) * 100) / 100);
      referenceBytes = Buffer.byteLength(reference.content.map(block => block.text).join(''));
    }
    const id = client.child.pid;
    const worker = client.stderr().split('\n').find(line => line.includes('"worker-started"'));
    const ids = kind === 'adapter' ? [id, JSON.parse(worker).pid] : [id];
    const measure = `$ErrorActionPreference = 'Stop'; [int64]((Get-Process -Id ${ids.join(',')} | Measure-Object WorkingSet64 -Sum).Sum)`;
    let workingSetMiB;
    try {
      const { stdout } = await execute(winShell, ['-NoProfile', '-Command', measure], { timeout: 8000, windowsHide: true });
      workingSetMiB = Math.round(Number(stdout.trim()) / 1048576);
    } catch (error) { workingSetMiB = null; }
    console.log(JSON.stringify({ kind, coldMs, referenceMs: ms, medianRepeatMs: ms.slice(1).sort((a,b)=>a-b)[2],
      calls: ms.length, referenceBytes, schemaBytes, measuredProcesses: ids.length, workingSetMiB }));
  } finally { await client.close(); }
}
