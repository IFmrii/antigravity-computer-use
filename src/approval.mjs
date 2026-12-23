import { spawn } from 'node:child_process';
import { existsSync } from 'node:fs';
import { resolve } from 'node:path';

const executable = ['../native/win-x64', '../.cache/native-win-x64']
    .map(directory => resolve(import.meta.dirname, directory, 'cua-approval.exe')).find(existsSync);

const UNSAFE_TEXT = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f\u061c\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufeff]/u;

export const ELICIT_LABELS = Object.freeze({
  allowProgram: '允许执行本次程序',
  allowTimed: '允许（15 分钟）',
  allowOnce: '仅本次允许',
  allowSession: '当前会话允许',
  allowCurrentScope: '沿用当前时效允许',
  deny: '拒绝',
  stop: '紧急停止',
});

export function hasUnsafeApprovalText(kind, request) {
  if (!request || typeof request !== 'object') return true;
  if (kind === 'program-v2' && request.writes !== undefined) {
    if (typeof request.writes === 'number') {
      if (!Number.isSafeInteger(request.writes) || request.writes < 0 || request.writes > 22) return true;
    } else if (!Array.isArray(request.writes)) {
      return true;
    }
  }
  const fields = kind === 'program-v2'
    ? [request.description, request.code,
       ...(Array.isArray(request.methods) ? request.methods : []),
       ...(Array.isArray(request.writes) ? request.writes : []),
       ...(Array.isArray(request.grants) ? request.grants : [])]
    : [request.prompt];
  return fields.some(field => typeof field !== 'string' || UNSAFE_TEXT.test(field));
}

export function buildElicitationRequest(kind, request) {
  if (hasUnsafeApprovalText(kind, request)) return null;
  if (kind === 'program-v2') {
    const methods = Array.isArray(request.methods) && request.methods.length ? request.methods.join(', ') : '无';
    let writes = '只读/无直接写入';
    if (typeof request.writes === 'number') {
      if (request.writes > 0) writes = `潜在写入/输入或启动调用：${request.writes} 次`;
    } else if (Array.isArray(request.writes) && request.writes.length) {
      writes = request.writes.join(', ');
    }
    const grants = Array.isArray(request.grants) && request.grants.length
      ? `\n当前已授权目标：${request.grants.join('；')}` : '';
    const message = [
      '【Computer Use 程序执行授权】',
      `说明：${request.description}`,
      `涉及调用：${methods}`,
      `写入/输入：${writes}${grants}`,
      '待执行受限代码：',
      '```js',
      request.code,
      '```',
      '请核对上方实际代码与说明是否一致后再确认。',
    ].join('\n');
    return {
      mode: 'form',
      message,
      requestedSchema: {
        type: 'object',
        properties: {
          decision: {
            type: 'string',
            title: '授权决定',
            description: '确认是否允许执行本次受限桌面操作程序',
            enum: [ELICIT_LABELS.allowProgram, ELICIT_LABELS.deny, ELICIT_LABELS.stop],
          },
        },
        required: ['decision'],
      },
    };
  }

  if (kind === 'application-v2') {
    const isNew = request.scope === 'new';
    const scopeHint = isNew
      ? '首次应用/键鼠授权可选择本连接内统一时效（默认推荐 15 分钟）；后续新增授权将沿用剩余时效，不会续期。'
      : `当前连接已存在授权时效（${request.scope}），本次允许仅沿用剩余时效，不会续期。`;
    const enumLabels = isNew
      ? [ELICIT_LABELS.allowTimed, ELICIT_LABELS.allowOnce, ELICIT_LABELS.allowSession, ELICIT_LABELS.deny, ELICIT_LABELS.stop]
      : [ELICIT_LABELS.allowCurrentScope, ELICIT_LABELS.deny, ELICIT_LABELS.stop];
    const message = [
      '【Computer Use 应用 / 键鼠权限授权】',
      request.prompt,
      scopeHint,
    ].join('\n\n');
    return {
      mode: 'form',
      message,
      requestedSchema: {
        type: 'object',
        properties: {
          decision: {
            type: 'string',
            title: '权限决定',
            description: isNew ? '选择是否授予权限及授权期限' : '选择是否沿用当前时效授予权限',
            enum: enumLabels,
          },
        },
        required: ['decision'],
      },
    };
  }

  return null;
}

export function decodeElicitationResult(kind, scope, result) {
  if (!result || typeof result !== 'object') return 'deny';
  if (result.action !== 'accept') return 'deny';
  const decision = result.content?.decision;
  if (typeof decision !== 'string') return 'deny';
  if (decision === ELICIT_LABELS.stop) return 'stop';
  if (kind === 'program-v2') {
    return decision === ELICIT_LABELS.allowProgram ? 'allow' : 'deny';
  }
  if (kind === 'application-v2') {
    if (scope === 'new') {
      if (decision === ELICIT_LABELS.allowTimed) return 'timed';
      if (decision === ELICIT_LABELS.allowOnce) return 'once';
      if (decision === ELICIT_LABELS.allowSession) return 'allow';
      return 'deny';
    }
    return decision === ELICIT_LABELS.allowCurrentScope ? 'allow' : 'deny';
  }
  return 'deny';
}

function defaultEmit(event, fields = {}) {
  process.stderr.write(JSON.stringify({ time: new Date().toISOString(), event, ...fields }) + '\n');
}

export async function approve(kind, request, signal, emit = defaultEmit) {
  const start = performance.now();
  try { return await promptDecision(kind, request, signal, emit); }
  finally {
    emit('approval-timing', {
      channel: 'wpf',
      stage: kind === 'program-v2' ? 'program' : 'application',
      approvalMs: Math.round(performance.now() - start),
    });
  }
}

function promptDecision(kind, request, signal, emit = defaultEmit) {
  if (!executable || process.platform !== 'win32' || signal.aborted ||
      hasUnsafeApprovalText(kind, request)) {
    if (!executable && process.platform === 'win32') {
      emit('approval-unavailable', { channel: 'wpf', code: 'EXECUTABLE_MISSING' });
    } else if (!signal.aborted && process.platform === 'win32' && hasUnsafeApprovalText(kind, request)) {
      emit('approval-unavailable', { channel: 'wpf', code: 'UNSAFE_TEXT' });
    }
    return Promise.resolve('deny');
  }
  const text = JSON.stringify(request);
  return new Promise(resolveDecision => {
    const prompt = spawn(executable, [kind], { windowsHide: false, stdio: ['pipe', 'ignore', 'pipe'] });
    let stderrSnippet = '';
    prompt.stderr?.setEncoding('utf8').on('data', chunk => {
      if (stderrSnippet.length < 128) stderrSnippet += chunk.slice(0, 128 - stderrSnippet.length);
    });
    const abort = () => { prompt.kill(); resolveDecision('deny'); };
    signal.addEventListener('abort', abort, { once: true });
    if (signal.aborted) abort();
    const timer = setTimeout(abort, 65000);
    prompt.stdin.on('error', error => {
      emit('approval-unavailable', { channel: 'wpf', code: error.code ?? 'STDIN_ERROR' });
      abort();
    });
    prompt.on('error', error => {
      emit('approval-unavailable', { channel: 'wpf', code: error.code ?? 'SPAWN_FAILED' });
      abort();
    });
    prompt.once('close', code => {
      clearTimeout(timer);
      signal.removeEventListener('abort', abort);
      const validKnownCode = code === 1 || code === 10 || code === 11
        || (kind === 'application-v2' && request.scope === 'new' && (code === 12 || code === 13));
      if (!signal.aborted && !validKnownCode) {
        const firstLine = stderrSnippet.split(/\r?\n/u)[0]?.trim() ?? '';
        const detail = /^[A-Z][A-Za-z0-9]{1,48}Exception$/u.test(firstLine)
          ? firstLine
          : (firstLine ? 'UnexpectedError' : '');
        emit('approval-unavailable', {
          channel: 'wpf',
          code: code === null ? 'EXIT_SIGNAL' : `EXIT_${code}`,
          ...(detail ? { detail } : {}),
        });
      }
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
  for (const stream of [panel, panel.stdin, panel.stdout]) stream.on('error', error => {
    process.stderr.write(JSON.stringify({ time: new Date().toISOString(), event: 'status-panel-unavailable', code: error.code ?? 'STREAM_ERROR' }) + '\n');
    revoke();
  });
  panel.once('exit', revoke);
  update(initial);
  return { ready, update, close };
}
