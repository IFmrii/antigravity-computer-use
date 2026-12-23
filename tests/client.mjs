import { spawn } from 'node:child_process';
import { createInterface } from 'node:readline';
import { once } from 'node:events';

export async function connect(executable, args, options = {}) {
  const launched = performance.now();
  const child = spawn(executable, args, {
    cwd: options.cwd, env: options.env, windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'],
  });
  const closed = once(child, 'close');
  const pending = new Map();
  let serial = 0;
  let stderr = '';
  child.stderr.setEncoding('utf8').on('data', data => { stderr = (stderr + data).slice(-32000); });
  child.stdin.on('error', () => {});
  const write = value => child.stdin.write(JSON.stringify({ jsonrpc: '2.0', ...value }) + '\n');
  createInterface({ input: child.stdout }).on('line', async line => {
    try {
      const frame = JSON.parse(line);
      if (Object.hasOwn(frame, 'id') && frame.method) {
        const result = await options.answer?.(frame);
        if (result && Object.hasOwn(result, '__rpcError')) {
          write({ id: frame.id, error: result.__rpcError });
        } else {
          write({ id: frame.id, result: result ?? { action: 'decline' } });
        }
      } else if (Object.hasOwn(frame, 'id')) {
        const request = pending.get(frame.id);
        if (!request) return;
        pending.delete(frame.id);
        clearTimeout(request.deadline);
        if (frame.error) request.reject(new Error(JSON.stringify(frame.error)));
        else request.resolve(frame.result);
      }
    } catch (error) {
      fail(error);
    }
  });
  const fail = error => {
    for (const { reject, deadline } of pending.values()) {
      clearTimeout(deadline);
      reject(error);
    }
    pending.clear();
  };
  child.on('error', fail);
  closed.then(([code]) => fail(new Error(`Process exited ${code}\n${stderr}`)), fail);
  const request = (method, params, timeout = 45000) => {
    const id = ++serial;
    const result = new Promise((resolve, reject) => {
      const deadline = setTimeout(() => {
        pending.delete(id);
        reject(new Error(`Client deadline for ${method}\n${stderr}`));
      }, timeout);
      pending.set(id, { resolve, reject, deadline });
      write({ id, method, params });
    });
    return { id, result };
  };
  const client = {
    child, request, launched,
    stderr: () => stderr,
    notify: (method, params) => write({ method, params }),
    call: (name, args) => request('tools/call', { name, arguments: args }).result,
    async close() {
      child.stdin.end();
      const force = setTimeout(() => child.kill(), 25000);
      try { return await closed; } finally { clearTimeout(force); }
    },
  };
  try {
    client.initialized = await request('initialize', {
      protocolVersion: '2025-06-18',
      capabilities: options.answer ? { elicitation: { form: {} } } : {},
      clientInfo: { name: 'antigravity-cua-verification', version: '1.0' },
    }, 90000).result;
    client.notify('notifications/initialized');
    return client;
  } catch (error) {
    await client.close();
    throw error;
  }
}
