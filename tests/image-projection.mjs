import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { createInterface } from 'node:readline';
import { mkdtemp } from 'node:fs/promises';
import { resolve, join } from 'node:path';
import { Context } from '../.cache/runtime/node_modules/@deepseek-ai/cordis/lib/index.js';
import { LocalAttachmentStore } from '../.cache/runtime/node_modules/@deepseek-ai/dsh-attachment-local/lib/index.js';
import { projectToolResult } from '../vendor/upstream/cua-mcp/src/projection.ts';
import { boundedResult } from '../src/result.mjs';

const cache = resolve(import.meta.dirname, '../.cache');
const dir = await mkdtemp(join(cache,'image-'));
const proc = spawn(join(cache,'desktop-fixture/dsh-cua-desktop-fixture.exe'), [], {
  cwd:dir, env:{ ...process.env, TEMP:dir, TMP:dir }, windowsHide:false, stdio:['pipe','pipe','inherit'] });
const closed = once(proc,'close');
const lines = createInterface({input:proc.stdout})[Symbol.asyncIterator]();
const ctx = new Context();
try {
  assert.ok(JSON.parse((await lines.next()).value).pid > 0);
  proc.stdin.write('change-text\nrender\n');
  await lines.next();
  const source = Buffer.from(JSON.parse((await lines.next()).value).data,'base64');
  const attachments = new LocalAttachmentStore(ctx,{dshHome:dir});
  const attachment = await attachments.saveImage({data:source, mediaType:'image/png'});
  for (const [width,maxImageBytes] of [[2048,2097152],[1440,1048576],[320,65536]]) {
    const start = performance.now();
    const policy = { width, height:width, maxImageBytes, imageTargetBytes:maxImageBytes };
    const result = await projectToolResult({content:[{ type:'image',attachment }]}, [],
      {attachments, target:()=>policy}, new AbortController().signal);
    const payload = JSON.parse(JSON.stringify(boundedResult(result)));
    const picture = payload.content[0];
    assert.equal(picture.type,'image');
    const bytes = Buffer.from(picture.data,'base64');
    const expected = await attachments.readImageRequest(attachment, policy);
    assert.deepEqual(bytes,Buffer.from(expected.data));
    assert.equal(expected.mediaType,picture.mimeType);
    assert.ok(bytes.length<=maxImageBytes);
    const elapsedMs = Math.round(performance.now()-start);
    if (width === 1440) {
      const preview = spawn(join(cache,'native-win-x64/cua-preview.exe'), [], { cwd:dir, stdio:['pipe','ignore','inherit'] });
      const done = once(preview,'close');
      preview.stdin.end('image ' + picture.data + '\npixel 34 24\nratio 500 520\nclear\n');
      const timer = setTimeout(()=>preview.kill(),5000);
      try { assert.equal((await done)[0],0); } finally { clearTimeout(timer); }
      console.log(JSON.stringify({previewProcess:'image, pixel, ratio, clear, EOF', exit:0}));
    }
    console.log(JSON.stringify({ source:'owned form DrawToBitmap, no desktop capture', sourceBytes:source.length,
      widthLimit:width, mime:picture.mimeType, projectedBytes:bytes.length, base64Chars:picture.data.length,
      elapsedMs }));
  }
} finally {
  proc.stdin.end('close\n');
  const timer = setTimeout(()=>proc.kill(),3000);
  try { await closed; } finally { clearTimeout(timer); }
}
