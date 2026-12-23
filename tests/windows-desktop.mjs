import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { existsSync } from 'node:fs';
import { access, mkdir, mkdtemp, writeFile } from 'node:fs/promises';
import { basename, join, resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { connect } from './client.mjs';

if (process.platform !== 'win32') throw new Error('Run in a logged-in Windows desktop.');
const root = resolve(import.meta.dirname, '..');
const cache = join(root, '.cache');
const defaultBin = [join(root, 'runtime/node_modules/@deepseek-ai/dsh/lib/bin.js'), join(cache, 'runtime/node_modules/@deepseek-ai/dsh/lib/bin.js')].find(existsSync) ?? join(cache, 'runtime/node_modules/@deepseek-ai/dsh/lib/bin.js');
const defaultHelper = [join(root, 'native/win-x64/dsh-cua-windows.exe'), join(cache, 'native-win-x64/dsh-cua-windows.exe')].find(existsSync) ?? join(cache, 'native-win-x64/dsh-cua-windows.exe');
const fixture = resolve(process.argv[2] ?? join(cache, 'desktop-fixture/dsh-cua-desktop-fixture.exe'));
const bin = resolve(process.argv[3] ?? defaultBin);
const helper = resolve(process.argv[4] ?? defaultHelper);
await Promise.all([access(fixture), access(bin), access(helper)]);
const state = await mkdtemp(join(cache, 'desktop-'));
const temp = join(state, 'temp');
await mkdir(temp);
const patch = join(state, 'cua.yml');
const longEdge = Number(process.env.TEST_CUA_LONG_EDGE ?? 1440);
await writeFile(patch, `- id: cua-mcp-provider-windows
  config:
    agentPreset: ptc
    helperPath: ${JSON.stringify(helper)}
    blockSystemInput: false
    requireSystemInputApproval: true
    maxElements: 300
    screenshotTarget:
      longEdge: ${longEdge}
      maxBytes: 1048576
`);
const env = { ...process.env, TEMP: temp, TMP: temp, DSH_HOME: join(state, 'dsh'), CUA_FIXTURE_INTERACTIVE: '1',
  DSH_CUA_CONSENT: 'elicit', DSH_PERMISSION_MODE: 'read-only', DSH_CUA_WORKSPACE: join(state, 'workspace') };
const gui = spawn(fixture, [], { cwd: state, env, windowsHide: false, stdio: ['pipe', 'pipe', 'inherit'] });
const guiClosed = once(gui, 'close');
const lines = createInterface({ input: gui.stdout })[Symbol.asyncIterator]();
const results = [];
let client;
let calls = 0;
let deny = true;
let screenshotBytes;
let shared = '';
async function fixtureRead(command) {
  if (command) gui.stdin.write(command + '\n');
  const line = await lines.next();
  if (line.done) throw new Error('Private desktop fixture closed unexpectedly.');
  return JSON.parse(line.value);
}
async function stage(name, body) {
  const started = performance.now();
  try {
    const detail = await body();
    results.push({ name, pass: true, ms: Math.round(performance.now() - started), ...detail });
  } catch (error) {
    results.push({ name, pass: false, ms: Math.round(performance.now() - started),
      failure: error.message.split('\\n')[0].slice(0, 260) });
  }
  console.log(JSON.stringify(results.at(-1)));
}
async function program(code, timeoutMs) {
  ++calls;
  return client.call('cua_run_code', { code, description: 'Test only the owned Windows fixture', timeoutMs });
}
async function success(code, timeoutMs) {
  const result = await program(code, timeoutMs);
  assert.equal(Boolean(result.isError), false, JSON.stringify(result.content).slice(0, 3200));
  return result;
}
const text = result => result.content.filter(block => block.type === 'text').map(block => block.text).join('\n');

try {
  const opened = await fixtureRead();
  assert.ok(opened.pid > 0);
  const args = [bin, '--profile', 'cua-mcp', '--patch', patch];
  const answer = frame => {
    const message = frame.params.message;
    const labels = frame.params.requestedSchema.properties.decision.enum;
    const owned = message.startsWith('Allow computer use to launch if needed, read, capture, and control ')
      && /(?:desktop.fixture|dsh.cua.desktop.fixture)/i.test(message);
    const pointer = message.startsWith('Allow the agent to directly control your keyboard and mouse?');
    if (deny || !(owned || pointer) || !labels.includes('Allow for this session')) return { action: 'decline' };
    return { action: 'accept', content: { decision: 'Allow for this session' } };
  };
  const newMcp = () => connect(process.execPath, args, { cwd: state, env, answer });
  const quoted = JSON.stringify(fixture);
  client = await newMcp();
  await stage('initialize and list three tools', async () => {
    shared = JSON.stringify(await client.request('tools/list').result);
    for (const tool of ['cua_get_api_reference', 'cua_reset', 'cua_run_code']) assert.ok(shared.includes(tool));
    return { startupMs: Math.round(performance.now() - client.launched), protocol: client.initialized.protocolVersion };
  });
  await stage('app enumeration', async () => {
    const matches = text(await success(`inspect((await cua.listApps()).filter(x => x.id.toLowerCase() === ${quoted}.toLowerCase()));`));
    assert.match(matches, new RegExp(basename(fixture).replace('.', '\\.'), 'i'));
  });
  await stage('app denial before access', async () => {
    const result = await program(`await cua.getApp(${quoted});`);
    assert.equal(result.isError, true);
    assert.match(text(result), /APP_ACCESS_DENIED/);
  });
  await client.close();
  deny = false;
  client = await newMcp();
  await stage('approved app selection and window enumeration', async () => {
    const result = await success(`var demoApp = await cua.getApp(${quoted}); var demoWindows = await demoApp.getWindows(); inspect(demoWindows);`);
    assert.match(text(result), /DSH CUA owned test window/);
  });
  await stage('persistent window and native accessibility tree', async () => {
    const result = await success('var demoWin = await demoApp.getWindow(demoWindows[0].windowId); inspect(await demoWin.getAccessibilityTree({ maxElements: 60 }));');
    assert.match(text(result), /CUA test text|Editor/i);
    assert.match(text(result), /Record click/i);
  });
  await stage('background UI Automation write and verification', async () => {
    const observed = text(await success('inspect(await demoWin.getAccessibilityTree({ maxElements: 60 }));'));
    const row = observed.split('\n').find(line => /CUA test text|EditText|edit/i.test(line));
    const editor = row?.match(/([0-9-]+(?:\/[0-9-]+)+)/)?.[1];
    assert.ok(editor, observed);
    const sample = '移植验收 Ω';
    const action = await success(`inspect(await demoWin.setValue(${JSON.stringify(editor)}, ${JSON.stringify(sample)}));`);
    assert.match(text(action), /dispatched: true/);
    assert.equal((await fixtureRead('inspect')).text, sample);
  });
  await stage('background pointer click and drag', async () => {
    const result = await success(`await demoWin.getAccessibilityTree({ maxElements: 60 });
      inspect(await demoWin.click([180, 520], { relative: true }));
      inspect(await demoWin.drag([90, 180], [390, 180], { relative: true }));`);
    assert.equal([...text(result).matchAll(/dispatched: true/g)].length, 2);
    const after = await fixtureRead('inspect');
    assert.ok(after.downs.left >= 1);
    assert.equal(after.downs.left, after.ups.left);
    return { leftDowns: after.downs.left, leftUps: after.ups.left };
  });
  await stage('background double click and right click', async () => {
    const result = await success(`await demoWin.getAccessibilityTree({ maxElements: 60 });
      inspect(await demoWin.click([175, 540], { relative: true, clickCount: 2 }));
      inspect(await demoWin.click([175, 540], { relative: true, mouseButton: "right" }));`);
    assert.equal([...text(result).matchAll(/dispatched: true/g)].length, 2);
    const after = await fixtureRead('inspect');
    assert.ok(after.downs.right > 0);
    assert.equal(after.downs.right, after.ups.right);
    return { rightDowns: after.downs.right, clicks: after.clicks };
  });
  await stage('mouse move', async () => {
    await success('inspect(await demoWin.mouseMove([175, 540], { relative: true }));');
  });
  await stage('scroll dispatch', async () => {
    const wheel = await success('inspect(await demoWin.scroll({ x: 200, y: 220, deltaLinesX: 0, deltaLinesY: -2, relative: true }));');
    assert.match(text(wheel), /dispatched: true/);
  });
  await stage('background keyboard modifier chord', async () => {
    await fixtureRead('focus');
    await success('inspect(await demoWin.pressKey("a", ["ctrl"]));');
    assert.ok((await fixtureRead('inspect')).selection.length > 0);
  });
  await stage('native window screenshot as base64 MCP image', async () => {
    const result = await success('var demoImage = await demoWin.getScreenshot(); inspect(demoImage);');
    const picture = result.content.find(block => block.type === 'image');
    assert.ok(picture);
    const data = Buffer.from(picture.data, 'base64');
    assert.ok(data.length > 1000);
    if (picture.mimeType === 'image/png') assert.equal(data.subarray(0, 8).toString('hex'), '89504e470d0a1a0a');
    screenshotBytes = data.length;
    return { mimeType: picture.mimeType, screenshotBytes, longEdge };
  });
  await stage('target activation and Unicode text', async () => {
    await fixtureRead('focus');
    const sample = '移植验收 文本 Ω';
    const result = await success(`await demoApp.activate(); await demoWin.pressKey("a", ["ctrl"], { useSystemInput: true }); inspect(await demoWin.typeText(${JSON.stringify(sample)}));`);
    assert.match(text(result), /dispatched: true/);
    assert.equal((await fixtureRead('inspect')).text, sample);
  });
  await stage('system keyboard modifier chord', async () => {
    await fixtureRead('focus');
    await success('inspect(await demoWin.pressKey("a", ["ctrl"], { useSystemInput: true }));');
    assert.ok((await fixtureRead('inspect')).selection.length > 0);
  });
  await stage('pointer move, click, double click, drag and scroll', async () => {
    await fixtureRead('focus');
    const result = await success(`await demoWin.getAccessibilityTree({ maxElements: 60 });
      inspect(await demoWin.mouseMove([180, 520], { relative: true, useSystemInput: true }));
      inspect(await demoWin.click([180, 520], { relative: true, useSystemInput: true, clickCount: 2 }));
      inspect(await demoWin.drag([90, 180], [390, 180], { relative: true, useSystemInput: true }));
      inspect(await demoWin.scroll({ x: 200, y: 220, deltaLinesX: 0, deltaLinesY: -2, relative: true }));`);
    assert.equal([...text(result).matchAll(/dispatched: true/g)].length, 4);
    assert.ok((await fixtureRead('inspect')).downs.left >= 1);
  });
  await stage('background key down before timeout', async () => {
    await fixtureRead('focus');
    await success('await demoWin.sendKeyEvent("w", "down");');
    assert.ok((await fixtureRead('inspect')).inputEvents.includes('W:down'));
  });
  await stage('timeout and recovery', async () => {
    const expired = await program('await new Promise(resolve => setTimeout(resolve, 8000));', 120);
    assert.equal(expired.isError, true);
    assert.match(text(expired), /timeout|timed out/i);
    await success('inspect(await cua.getCapabilities());');
  });
  await stage('cancellation and connection reset', async () => {
    const active = client.request('tools/call', { name: 'cua_run_code', arguments: {
      code: 'await new Promise(resolve => setTimeout(resolve, 8000));', description: 'Cancellation test' } });
    await new Promise(resolve => setTimeout(resolve, 400));
    client.notify('notifications/cancelled', { requestId: active.id, reason: 'Cancellation test' });
    const response = await client.call('cua_reset');
    assert.equal(Boolean(response.isError), false, JSON.stringify(response));
    void active.result.catch(() => {});
    const cleared = await program('inspect(typeof demoWin);');
    assert.match(text(cleared), /undefined/);
    await success('inspect(await cua.getCapabilities());');
  });
  await stage('no held input after connection closure', async () => {
    const [code] = await client.close();
    client = undefined;
    assert.equal(code, 0);
    const after = await fixtureRead('inspect');
    assert.equal(after.buttons, 'None');
    assert.equal(after.downs.left, after.ups.left);
    assert.equal(after.downs.right, after.ups.right);
    const keys = after.inputEvents.filter(x => x.startsWith('W:'));
    assert.equal(keys.filter(x=>x.endsWith('down')).length, keys.filter(x=>x.endsWith('up')).length);
    return { keys, buttons: after.buttons };
  });
} finally {
  if (client) await client.close();
  gui.stdin.end('close\n');
  const kill = setTimeout(() => gui.kill(), 5000);
  try { await guiClosed; } finally { clearTimeout(kill); }
  console.log(JSON.stringify({ calls, screenshotBytes: screenshotBytes ?? null, passed: results.filter(r=>r.pass).length, total: results.length }));
  process.exitCode = results.some(result => !result.pass) ? 1 : 0;
}
