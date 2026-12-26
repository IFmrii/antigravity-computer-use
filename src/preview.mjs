import { spawn } from 'node:child_process';
import { createRequire } from 'node:module';
import { existsSync } from 'node:fs';
import { resolve } from 'node:path';

// Restrict trace annotations to direct, unconditional calls on the same named window.
export function traceFor(tree) {
  const commands = [];
  for (const stmt of tree.body) {
    if (stmt.type !== 'ExpressionStatement') continue;
    let call = stmt.expression;
    if (call.callee?.name === 'inspect' && call.arguments.length === 1) call = call.arguments[0];
    if (call.type !== 'AwaitExpression') continue;
    call = call.argument;
    if (call.type !== 'CallExpression' || call.callee.object?.type !== 'Identifier') continue;
    const method = call.callee.property.name;
    const target = call.callee.object.name;
    if (method === 'getScreenshot') { commands.push({ target, image:true }); continue; }
    if (!['mouseMove','click','drag'].includes(method)) continue;
    const count = method === 'drag' ? 2 : 1;
    const options = call.arguments[count];
    if (options && options.type !== 'ObjectExpression') continue;
    const relative = options?.properties.find(p => (p.key.name ?? p.key.value) === 'relative')?.value;
    if (relative && relative.type !== 'Literal') continue;
    for (const pair of call.arguments.slice(0,count)) {
      if (pair.type !== 'ArrayExpression' || pair.elements.length !== 2 ||
        !pair.elements.every(n=>n.type==='Literal' && Number.isInteger(n.value) && n.value>=0 && n.value<=65535)) continue;
      commands.push({target, line:(relative?.value ? 'ratio ' : 'pixel ') + pair.elements.map(n=>n.value).join(' ')});
    }
  }
  return commands;
}

const MAX_PREVIEW_QUEUE_BYTES = 8 * 1024 * 1024;

export function openPreview(helper, bin, onStop) {
  const exe = resolve(helper, '../cua-preview.exe');
  if (!existsSync(exe)) return;
  const display = process.env.AG_CUA_PREVIEW === '1';
  const child = spawn(exe, [], {windowsHide:false, stdio:['pipe','ignore','ignore']});
  let closed = false;
  let pendingBytes = 0;
  let pumping = false;
  let releaseWait;
  let current;
  const queue = [];

  const write = line => {
    if (closed || !child.stdin.writable) return Promise.resolve();
    if (child.stdin.write(line + '\n')) return Promise.resolve();
    return new Promise(resolveDrain => {
      const done = () => {
        if (releaseWait === done) releaseWait = undefined;
        child.stdin.off('drain', done);
        child.stdin.off('close', done);
        child.stdin.off('error', done);
        resolveDrain();
      };
      releaseWait = done;
      child.stdin.once('drain', done);
      child.stdin.once('close', done);
      child.stdin.once('error', done);
    });
  };

  const enqueueClear = () => {
    queue.push({ kind: 'clear' });
    void pump();
  };

  async function pump() {
    if (pumping || closed) return;
    pumping = true;
    try {
      while (!closed && queue.length > 0) {
        const job = queue.shift();
        if (job.kind === 'clear') {
          current = undefined;
          await write('clear');
          continue;
        }
        try {
          if (job.declared.includes(current)) { current = undefined; await write('clear'); }
          if (!job.matched && (job.hasImages || job.trace.some(x => x.image))) {
            current = undefined;
            await write('clear');
            continue;
          }
          for (const step of job.trace) {
            if (closed) break;
            if (step.image) {
              const png = job.frame.mimeType === 'image/webp'
                ? (await createRequire(bin)('sharp')(Buffer.from(job.frame.data, 'base64')).png().toBuffer()).toString('base64')
                : job.frame.data;
              if (closed) break;
              current = step.target;
              await write('image ' + png);
            } else if (step.target === current) {
              await write(step.line);
            }
          }
        } catch {
          current = undefined;
          await write('clear');
        } finally {
          pendingBytes = Math.max(0, pendingBytes - job.estBytes);
          job.frame = undefined;
        }
      }
    } finally {
      pumping = false;
      if (!closed && queue.length > 0) void pump();
    }
  }

  const shutdown = () => {
    closed = true;
    current = undefined;
    queue.length = 0;
    pendingBytes = 0;
    releaseWait?.();
  };

  child.stdin.on('error', shutdown);
  child.on('error', error => {
    shutdown();
    process.stderr.write(JSON.stringify({ time: new Date().toISOString(), event: 'preview-unavailable', code: error.code ?? 'SPAWN_FAILED' }) + '\n');
  });
  child.once('exit', code => { shutdown(); if (code === 11) onStop(); });

  return {
    close() { shutdown(); child.stdin.end(); },
    clear() { if (!closed) enqueueClear(); },
    update(program, result) {
      if (!display || closed) return;
      let imageCount = 0;
      let firstImage;
      for (const block of result.content) {
        if (block.type === 'image') {
          imageCount++;
          if (!firstImage) firstImage = block;
        }
      }
      const trace = program.trace;
      const traceImageCount = trace.filter(x => x.image).length;
      const matched = imageCount === 1 && traceImageCount === 1;
      const frame = matched ? { data: firstImage.data, mimeType: firstImage.mimeType } : undefined;
      const estBytes = frame ? frame.data.length : 0;
      if (estBytes > 0 && pendingBytes + estBytes > MAX_PREVIEW_QUEUE_BYTES) {
        enqueueClear();
        return;
      }
      pendingBytes += estBytes;
      queue.push({
        kind: 'update',
        declared: program.declared,
        trace,
        matched,
        hasImages: imageCount > 0,
        frame,
        estBytes,
      });
      void pump();
    },
  };
}
