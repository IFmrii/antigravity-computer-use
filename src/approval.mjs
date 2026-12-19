import { spawn } from 'node:child_process';
import { existsSync } from 'node:fs';
import { resolve } from 'node:path';

const executable = ['../native/win-x64', '../.cache/native-win-x64']
    .map(directory => resolve(import.meta.dirname, directory, 'cua-approval.exe')).find(existsSync);

export async function approve(kind, request, signal) {
  const start = performance.now();
  try { return await promptDecision(kind, request, signal); }
  finally {
    process.stderr.write(JSON.stringify({time:new Date().toISOString(), event:'approval-timing',
      stage:kind === 'program-v2' ? 'program' : 'application',
      approvalMs:Math.round(performance.now()-start)})+'\n');
  }
}

function promptDecision(kind, request, signal) {
  const fields = kind === 'program-v2'
    ? [request.description, request.code, ...request.methods, ...request.grants]
    : [request.prompt];
  const unsafe = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufeff]/u;
  if (!executable || process.platform !== 'win32' || signal.aborted ||
      fields.some(field => typeof field !== 'string' || unsafe.test(field)))
    return Promise.resolve('deny');
  const text = JSON.stringify(request);
  return new Promise(resolveDecision => {
    const prompt = spawn(executable, [kind], { windowsHide: false, stdio: ['pipe', 'ignore', 'ignore'] });
    const abort = () => { prompt.kill(); resolveDecision('deny'); };
    signal.addEventListener('abort', abort, { once: true });
    if (signal.aborted) abort();
    const timer = setTimeout(abort, 65000);
    prompt.stdin.on('error', abort);
    prompt.on('error', abort);
    prompt.once('close', code => {
      clearTimeout(timer);
      signal.removeEventListener('abort', abort);
      resolveDecision(signal.aborted ? 'deny' : decodeChoice(kind, request.scope, code));
    });
    prompt.stdin.end(text, 'utf8');
  });
}


export function decodeChoice(kind, scope, code) {
  if (code === 11) return 'stop';
  if (code === 10) return 'allow';
  if (kind === 'application-v2' && scope === 'new') {
    if (code === 12) return 'once';
    if (code === 13) return 'timed';
  }
  return 'deny';
}

// The first local consent caps the whole DSH worker. Later approvals cannot extend it.
export class GrantPeriod {
  constructor(choice, now = Date.now()) {
    if (!['once', 'timed', 'allow'].includes(choice)) throw new Error('Invalid permission scope');
    this.scope = choice === 'allow' ? 'session' : choice;
    this.deadline = this.scope === 'timed' ? now + 900000 : Infinity;
    this.flags = {};
  }
  expired(now = Date.now()) { return now >= this.deadline; }
  snapshot(now = Date.now()) {
    return { scope: this.scope, ...this.flags,
      seconds: this.scope === 'timed' ? Math.max(0, Math.ceil((this.deadline - now) / 1000)) : 0 };
  }
  status(prompt, now = Date.now()) {
    const kind = prompt.startsWith('Allow computer use to launch if needed, read, capture, and control ') ? 'app'
      : prompt.startsWith('Allow the agent to directly control your keyboard and mouse?') ? 'input' : 'other';
    this.flags[kind] = true;
    return this.snapshot(now);
  }
}

export function openStatus(initial, onRevoke) {
  const panel = spawn(executable, ['active'], { windowsHide: false, stdio: ['pipe', 'pipe', 'ignore'] });
  let closing = false;
  let resolveReady;
  const ready = new Promise(resolve => { resolveReady = resolve; });
  const timer = setTimeout(revoke, 6000);
  function revoke() {
    if (closing) return;
    close();
    onRevoke();
  }
  function close() {
    if (closing) return;
    closing = true;
    clearTimeout(timer);
    resolveReady(false);
    panel.stdin.end();
    const kill = setTimeout(() => panel.kill(), 2000);
    kill.unref();
    panel.once('close', () => clearTimeout(kill));
  }
  function update(data) {
    if (!closing) panel.stdin.write(JSON.stringify(data) + '\n');
  }
  let response = '';
  panel.stdout.setEncoding('utf8').on('data', chunk => {
    response += chunk;
    if (response.trim() === 'ready') { clearTimeout(timer); resolveReady(!closing); }
    else if (response.length > 16) revoke();
  });
  for (const stream of [panel, panel.stdin, panel.stdout]) stream.on('error', revoke);
  panel.once('exit', revoke);
  update(initial);
  return { ready, update, close };
}
