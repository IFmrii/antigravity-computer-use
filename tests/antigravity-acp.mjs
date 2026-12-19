import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { mkdir, mkdtemp, writeFile, readFile, readdir } from 'node:fs/promises';
import assert from 'node:assert/strict';
import { resolve, join } from 'node:path';
import { createInterface } from 'node:readline';

const root = resolve(import.meta.dirname, '..');
const cache = join(root, '.cache');
const agy = process.argv[2];
if (!agy) throw new Error('Pass the absolute path to agy.exe.');
await mkdir(cache, { recursive: true });
const isolated = await mkdtemp(join(cache, 'agy-acp-'));
const configRoot = join(isolated, '.gemini');
await mkdir(join(configRoot, 'config'), { recursive: true });
const target = resolve(process.argv[3] ?? join(root, 'src/server.mjs'));
const name = 'antigravity-computer-use';
const direct = process.argv.includes('--direct');
const args = direct ? [target, '--profile', 'cua-mcp'] : [target];
const env = {
  ...process.env, USERPROFILE: isolated, HOME: isolated, TEMP: isolated, TMP: isolated,
  AG_CUA_STATE: join(isolated, 'cua-state'),
  DSH_HOME: join(isolated, 'dsh'), DSH_PERMISSION_MODE: 'read-only', DSH_CUA_CONSENT: 'elicit',
};
await writeFile(join(configRoot, 'config/mcp_config.json'), JSON.stringify({
  mcpServers: { [name]: { command: process.execPath, args, timeoutSeconds: 260 } },
}));
const proc = spawn(agy, ['acp', '--disable-telemetry', '--gemini-dir', '.gemini',
  '--app-data-dir', 'antigravity-cli', '--log-file', join(isolated, 'acp.log')], {
  cwd: isolated, env, stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true,
});
const closing = once(proc, 'close');
const incoming = createInterface({ input: proc.stdout });
let stderr = '';
let serial = 0;
const waiting = new Map();
proc.stderr.on('data', chunk => { stderr = (stderr + chunk).slice(-2000); });
proc.stdin.on('error', () => {});
incoming.on('line', line => {
  const frame = JSON.parse(line);
  if (frame.id !== undefined && waiting.has(frame.id)) {
    waiting.get(frame.id)(frame);
  }
});
function send(method, params) {
  const id = ++serial;
  return new Promise((resolveRequest, reject) => {
    // A fresh isolated CLI profile can spend multiple 10s intervals on keyring
    // initialization even when all MCP tools have already been discovered.
    const budget = method === 'session/new' ? 90000 : 20000;
    const timeout = setTimeout(() => {
      waiting.delete(id);
      reject(new Error(`${method} timed out after ${budget} ms`));
    }, budget);
    waiting.set(id, result => {
      waiting.delete(id);
      clearTimeout(timeout);
      resolveRequest(result);
    });
    proc.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n');
  });
}
try {
  const init = await send('initialize', { protocolVersion: 1, clientCapabilities: {},
    clientInfo: { name: 'local-cua-acceptance', version: '1' } });
  console.log(JSON.stringify({ phase: 'ACP initialize', protocol: init.result?.protocolVersion, agent: init.result?.agentInfo, error: init.error }));
  const session = await send('session/new', { cwd: isolated, mcpServers: [{
    name, command: process.execPath, args, env: [{ name: 'AG_CUA_STATE', value: env.AG_CUA_STATE }],
  }] });
  console.log(JSON.stringify({ phase: 'ACP session/new', created: Boolean(session.result?.sessionId), error: session.error }));
  // MCP schema discovery is independent from permission to start a model session.
  // Collect both results even if this isolated CLI profile is signed out.
  const schemaDir = join(configRoot, 'antigravity-cli/mcp', name);
  for (let i = 0; i < 60; i++) {
    if ((await readdir(schemaDir).catch(() => [])).filter(f => f.endsWith('.json')).length >= 3) break;
    await new Promise(resolve => setTimeout(resolve, 200));
  }
  const recognized = [];
  for (const filename of await readdir(schemaDir)) {
    if (!filename.endsWith('.json')) continue;
    const schema = JSON.parse(await readFile(join(schemaDir, filename), 'utf8'));
    assert.equal(schema.parameters.type, 'object');
    recognized.push(schema.name);
    if (!direct && schema.name === 'cua_run_code') assert.equal(schema.parameters.properties.code.maxLength, 3500);
  }
  assert.deepEqual(recognized.sort(), ['cua_get_api_reference','cua_reset','cua_run_code']);
  console.log(JSON.stringify({ phase: 'Generated tool schemas', mode: direct ? 'official' : 'adapter', recognized }));
  assert.ok(session.result?.sessionId, 'ACP session creation failed. See the separate session/new and tool schema results.');
} finally {
  proc.stdin.end();
  const timer = setTimeout(() => proc.kill(), 5000);
  const [code] = await closing;
  clearTimeout(timer);
  if (code !== 0) console.error(stderr);
}
