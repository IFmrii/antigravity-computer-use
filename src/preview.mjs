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

export function openPreview(helper, bin, onStop) {
  const exe = resolve(helper, '../cua-preview.exe');
  if (!existsSync(exe)) return;
  const display = process.env.AG_CUA_PREVIEW === '1';
  const child = spawn(exe, [], {windowsHide:false, stdio:['pipe','ignore','ignore']});
  const write = line => { if (child.stdin.writable) child.stdin.write(line + '\n'); };
  child.stdin.on('error',()=>{});
  child.on('error',error=>{
    process.stderr.write(JSON.stringify({ time: new Date().toISOString(), event: 'preview-unavailable', code: error.code ?? 'SPAWN_FAILED' }) + '\n');
  });
  child.once('exit',code=>{ if (code === 11) onStop(); });
  let serial = Promise.resolve();
  let current;
  return {
    close() { child.stdin.end(); },
    clear() { serial = serial.then(()=>{ current = undefined; write('clear'); }); },
    update(program, result) {
      if (!display) return;
      serial = serial.then(async () => {
        if (program.declared.includes(current)) { current = undefined; write('clear'); }
        const frames = result.content.filter(x=>x.type==='image');
        const trace = program.trace;
        const matched = frames.length === 1 && trace.filter(x=>x.image).length === 1;
        if (!matched && (frames.length || trace.some(x=>x.image))) { current = undefined; write('clear'); return; }
        for (const step of trace) {
          if (step.image) {
            const frame = frames[0];
            const png = frame.mimeType === 'image/webp'
              ? (await createRequire(bin)('sharp')(Buffer.from(frame.data,'base64')).png().toBuffer()).toString('base64')
              : frame.data;
            current = step.target;
            write('image ' + png);
          } else if (step.target === current) write(step.line);
        }
      }).catch(()=>{ current = undefined; write('clear'); });
    },
  };
}
