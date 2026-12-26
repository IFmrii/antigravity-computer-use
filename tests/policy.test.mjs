import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { runInNewContext } from 'node:vm';
import { validateProgram } from '../src/program-policy.mjs';
import { boundedResult, compactAccessibilityText } from '../src/result.mjs';
import { decodeChoice, GrantPeriod } from '../src/approval.mjs';

test('only the initial app prompt can select a grant duration', () => {
  for (const code of [0, 1, 12, 13, null]) {
    assert.equal(decodeChoice('program-v2', undefined, code), 'deny');
    assert.equal(decodeChoice('application-v2', 'timed', code), 'deny');
  }
  assert.equal(decodeChoice('application-v2', 'new', 12), 'once');
  assert.equal(decodeChoice('application-v2', 'new', 13), 'timed');
  assert.equal(decodeChoice('application-v2', 'new', 10), 'allow');
  assert.equal(decodeChoice('program-v2', undefined, 11), 'stop');
  assert.throws(() => new GrantPeriod('deny'));
});

test('additional consents never refresh the 15 minute timer', () => {
  const lease = new GrantPeriod('timed', 100);
  assert.equal(lease.status('Allow computer use to launch if needed, read, capture, and control Example?', 100).seconds, 900);
  const last = lease.status('Allow the agent to directly control your keyboard and mouse?', 900099);
  assert.deepEqual(last, { scope: 'timed', app: true, input: true, seconds: 1 });
  assert.equal(lease.expired(900099), false);
  assert.equal(lease.expired(900100), true);
  assert.equal(new GrantPeriod('allow').scope, 'session');
  assert.equal(new GrantPeriod('once').scope, 'once');
});

test('GrantPeriod snapshot preserves flags and the original timed deadline', () => {
  const now = 1000000;
  const period = new GrantPeriod('timed', now);
  const deadline = period.deadline;

  assert.deepEqual(period.snapshot(now), {
    scope: 'timed', seconds: 900,
  });
  assert.deepEqual(period.flags, {});

  const prompt = 'Allow the agent to directly control your keyboard and mouse?';
  assert.deepEqual(period.status(prompt, now + 1000), {
    scope: 'timed', input: true, seconds: 899,
  });

  const snap = period.snapshot(now + 60001);
  assert.deepEqual(snap, {
    scope: 'timed', input: true, seconds: 840,
  });

  snap.input = false;
  snap.app = true;

  assert.deepEqual(period.flags, { input: true });
  assert.equal(period.deadline, deadline);
  assert.equal(period.snapshot(deadline - 1).seconds, 1);
  assert.equal(period.snapshot(deadline).seconds, 0);
  assert.equal(period.snapshot(deadline + 5000).seconds, 0);
  assert.equal(period.expired(deadline), true);
  assert.equal(period.deadline, now + 900000);
});

test('panel idle delay supports immediate hide, cancellation and busy guards', () => {
  const source = readFileSync(new URL('../src/server.mjs', import.meta.url), 'utf8');
  assert.match(source, /numeric\('AG_CUA_PANEL_IDLE_MS', 1500, 0, 60000\)/);

  const start = source.indexOf('  function cancelPanelHide()');
  const end = source.indexOf('  async function ensureStatusPanel(', start);
  assert.ok(start >= 0 && end > start);

  let closed = 0;
  let unrefed = 0;
  const context = {
    panel: { close() { closed++; } },
    panelHideTimer: undefined,
    panelIdleMs: 1500,
    active: undefined,
    resetPending: false,
    lifetime: { signal: { aborted: false } },
    setTimeout(fn, ms) {
      return { fn, ms, unref() { unrefed++; } };
    },
    clearTimeout(handle) {
      if (handle) handle.cancelled = true;
    },
  };

  runInNewContext(source.slice(start, end), context);

  context.schedulePanelHide();
  const first = context.panelHideTimer;
  assert.equal(first.ms, 1500);
  assert.equal(unrefed, 1);
  assert.equal(closed, 0);

  context.cancelPanelHide();
  assert.equal(first.cancelled, true);
  assert.equal(context.panelHideTimer, undefined);

  context.active = {};
  context.schedulePanelHide();
  assert.equal(context.panelHideTimer, undefined);

  context.active = undefined;
  context.resetPending = true;
  context.schedulePanelHide();
  assert.equal(context.panelHideTimer, undefined);

  context.resetPending = false;
  context.schedulePanelHide();
  context.active = {};
  context.panelHideTimer.fn();
  assert.equal(closed, 0);

  context.active = undefined;
  context.schedulePanelHide();
  context.panelHideTimer.fn();
  assert.equal(closed, 1);
  assert.equal(context.panel, undefined);
  assert.equal(context.panelHideTimer, undefined);

  context.panel = { close() { closed++; } };
  context.panelIdleMs = 0;
  context.schedulePanelHide();
  assert.equal(closed, 2);
  assert.equal(context.panel, undefined);
  assert.equal(context.panelHideTimer, undefined);
});

const check = (code, variables) => validateProgram({ code, description: 'Policy check' }, variables);

test('inspect accepts static data and validates nested calls', () => {
  const p = check('var n=1; inspect({n, "row count":n, rows:[{ok:true}], list:(await cua.listApps()).map(a=>({label:a.name}))});');
  assert.deepEqual(p.observed, ['listApps']);
  assert.equal(p.writes, 0);
  assert.equal(check('inspect({done:await w.click([1,2],{clickCount:2})})',new Set(['w'])).writes,1);
  check('inspect((await cua.getCapabilities()).diagnostics.enumTotal)');
});

test('output keys do not become options', () => {
  for (const body of ['[n]:1','...n','x(){}','get x(){}','set x(v){}',
    '"__proto__":1','constructor:1','prototype:1','missing','x:process'])
    assert.throws(()=>check('var n=1; inspect({'+body+'})'),/Unsupported/);
  for (const code of ['inspect(await w.click([1,2],{bogus:1}))',
    'var x=1; await w.click([1,2],{x})','var a={label:1}',
    'inspect({x:await w.getAccessibilityTree({label:1})})',
    'var a=1; inspect(a={label:1})','inspect([{nested:{constructor:1}}])'])
    assert.throws(()=>check(code,new Set(['w'])),/Unsupported/);
});

test('projects only explicit screenshot and pointer coordinates', () => {
  const result = check('inspect(await w.getScreenshot());await w.drag([2,3],[4,5],{relative:true});', new Set(['w']));
  assert.deepEqual(result.trace,[{target:'w',image:true},{target:'w',line:'ratio 2 3'},{target:'w',line:'ratio 4 5'}]);
});

test('caps text and rejects unknown attachment types', () => {
  const clipped = boundedResult({content:[{type:'text',text:'界'.repeat(19000)},{type:'resource',uri:'file:///'}]});
  assert.equal(clipped.content[0].text.length,16000);
  assert.equal(clipped.content.length,2);
  assert.match(clipped.content[1].text,/limit/);
});

test('permits native observation and retained window handles', () => {
  const a = check('var apps = await cua.findApps("Notepad"); var target = await cua.getApp(apps[0].id);');
  assert.deepEqual(a.declared, ['apps', 'target']);
  const b = check('var w = await target.getWindow((await target.getWindows())[0].windowId); inspect(await w.getScreenshot());',
    new Set(a.declared));
  assert.deepEqual(b.observed, ['getWindow', 'getWindows', 'getScreenshot']);
  assert.equal(b.writes, 0);
  assert.deepEqual(check('inspect((await cua.listApps()).filter(x => x.isRunning).slice(0, 6));').observed, ['listApps']);
});

test('rejects program mechanisms outside the approved CUA subset', () => {
  for (const code of [
    'await import("node:fs")', 'inspect(globalThis)', 'inspect(process)', 'var tools = 1', 'var p = require("fs")',
    'cua["getApp"]("x")', 'inspect((await cua.listApps())[0].constructor)', 'inspect(await cua.getApp((await cua.listApps())[0].path))',
    'inspect((await cua.listApps()).map(x => cua.getApp(x.id)))', 'while (true) {}', 'eval("x")',
    'var old = await window.getScreenshot()', 'await w.toggleMouse("left", "down")',
  ]) assert.throws(() => check(code, new Set(['w'])), /Unsupported/, code);
  assert.throws(() => validateProgram({ code: 'inspect(1)', description: 'a', sandbox_permissions: 'require_escalated' }), /Use code/);
});

test('permits bounded read-only string filtering helpers and blocks unsafe variants', () => {
  const ok = check(
    'var t = await w.getAccessibilityTree({ maxElements: 500, maxDepth: 10 });'
    + 'inspect(t.split("\\n", 300).filter(s => s.includes("Group") && s.indexOf("Invoke") >= 0).slice(0, 12).join("\\n").trim());',
    new Set(['w']),
  );
  assert.equal(ok.writes, 0);
  assert.deepEqual(ok.observed, ['getAccessibilityTree']);

  for (const bad of [
    'inspect("a\\nb".split(/\\n/, 10))',
    'inspect("a\\nb".split("\\n"))',
    'var sep = "\\n"; inspect("a\\nb".split(sep, 10))',
    'inspect("a\\nb".split("", 10))',
    'inspect("a\\nb".split("12345", 10))',
    'inspect("a\\nb".split("\\n", 0))',
    'inspect("a\\nb".split("\\n", 2001))',
    'inspect(["a b"].map(s => s.split(" ", 5)))',
    'inspect([["a","b"]].map(a => a.join(",")))',
    'inspect("a".split("\\n", 10).join("12345"))',
    'var sep = ","; inspect(["a","b"].join(sep))',
    'inspect(" a ".trim("x"))',
    'inspect("abc".indexOf(""))',
    'inspect("abc".indexOf("a", -1))',
    'var k = "a"; inspect("abc".indexOf(k))',
    'inspect("a".split("a", 5).join("aa").split("a", 5).join("aa").split("a", 5).join("aa").split("a", 5).join("aa").split("a", 5))',
  ]) {
    assert.throws(() => check(bad, new Set(['w'])), /Unsupported/, bad);
  }
});

test('compactA11y trims oversized read-only Document values while preserving structure and safety', () => {
  const exact240 = 'a'.repeat(240);
  const doc240 = `  - [42/1/2] Document focused valueWritable=false "Page" = ${JSON.stringify(exact240)} automationId="RootWebArea" patterns=["ScrollItem"]`;
  assert.equal(compactAccessibilityText(doc240), doc240);

  const trickyBody = `首行\\"引号\\"与反斜杠\\\\测试` + '🎵'.repeat(240) + '尾部';
  const docOver = `  - [42/1/2] Document focused valueWritable=false selectionWritable=true "Title = \\"fake\\"" = ${JSON.stringify(trickyBody)} automationId="RootWebArea" selection=unavailable patterns=["ScrollItem", "Value"]`;
  const editLine = `  - [42/1/3] Edit valueWritable=true "Search" = ${JSON.stringify('x'.repeat(500))} patterns=["Value"]`;
  const textLine = `  - [42/1/4] Text selectionWritable=true "Desc" = ${JSON.stringify('y'.repeat(500))} patterns=["Text"]`;
  const brokenLine = `  - [42/1/5] Document valueWritable=false "Broken" = "unterminated ${'z'.repeat(400)}`;
  const badIdLine = `  - [42//1] Document valueWritable=false "BadId" = ${JSON.stringify('q'.repeat(400))}`;
  const conflictLine = `  - [42/1/6] Document valueWritable=false valueWritable=true "Conflict" = ${JSON.stringify('w'.repeat(400))}`;
  const tree = [docOver, editLine, textLine, brokenLine, badIdLine, conflictLine].join('\n');

  // Default boundedResult (without compactA11y) leaves text untouched
  const rawRes = boundedResult({ content: [{ type: 'text', text: tree }] });
  assert.equal(rawRes.content[0].text, tree);

  // With compactA11y: only well-formed oversized read-only Document value is compacted
  const compactRes = boundedResult({ content: [{ type: 'text', text: tree }] }, { compactA11y: true });
  const outLines = compactRes.content[0].text.split('\n');
  assert.equal(outLines.length, 6);
  assert.match(outLines[0], /^  - \[42\/1\/2\] Document focused valueWritable=false selectionWritable=true "Title = \\"fake\\"" = ".*\.\.\. \[truncated \d+ chars\]" automationId="RootWebArea" selection=unavailable patterns=\["ScrollItem", "Value"\]$/);
  // Ensure no broken surrogate pairs
  assert.equal(outLines[0].includes('\uFFFD'), false);
  // Edit, Text, broken, badId, and conflicting valueWritable lines are byte-for-byte unchanged
  assert.equal(outLines[1], editLine);
  assert.equal(outLines[2], textLine);
  assert.equal(outLines[3], brokenLine);
  assert.equal(outLines[4], badIdLine);
  assert.equal(outLines[5], conflictLine);

  // Total 16000 char budget still enforced after compaction
  const huge = boundedResult({ content: [{ type: 'text', text: docOver + '\n' + '界'.repeat(19000) }] }, { compactA11y: true });
  assert.equal(huge.content[0].text.length, 16000);
  assert.match(huge.content[1].text, /limit/);
});

test('server diagnostics settles panelMs on both normal and cancelled paths without double-counting', () => {
  const source = readFileSync(new URL('../src/server.mjs', import.meta.url), 'utf8');
  assert.match(source, /'panelMs'/);
  const start = source.indexOf('function phase(op, next)');
  const end = source.indexOf('const diagnosticsFile =', start);
  assert.ok(start >= 0 && end > start);

  let now = 1000;
  const logged = [];
  const ctx = {
    performance: { now: () => now },
    log(event, fields) { logged.push({ event, fields }); },
  };
  runInNewContext(source.slice(start, end), ctx);

  // Simulated cancellation mid-ensureStatusPanel: timing() settles panelMs before finally runs
  const op = { started: 1000, tick: 1000, phase: 'approvalMs', panelStart: 1050, ms: { policyMs: 2, approvalMs: 50, panelMs: 0, upstreamMs: 0 } };
  now = 1200;
  ctx.timing(op);
  // Late finally call after cancellation must not double-count
  now = 1250;
  ctx.settlePanelTiming(op);
  assert.equal(logged.length, 1);
  assert.equal(logged[0].event, 'program-timing');
  assert.deepEqual({ ...logged[0].fields }, { policyMs: 2, approvalMs: 250, panelMs: 150, upstreamMs: 0 });
});

test('server defers cua_reset reply until cleanupRun settles and emits CLEANUP_STATUS', () => {
  const source = readFileSync(new URL('../src/server.mjs', import.meta.url), 'utf8');
  assert.match(source, /pendingResetReply = frame;\s*rotate\('user reset'\);\s*return;/u);
  assert.match(source, /CLEANUP_STATUS=ok/);
  assert.match(source, /CLEANUP_STATUS=failed/);
  const spawnIdx = source.indexOf('const child = spawn(');
  const closeIdx = source.indexOf("child.once('close'", spawnIdx);
  assert.ok(spawnIdx > 0 && closeIdx > spawnIdx);
  assert.equal(/^\s*await\s+/mu.test(source.slice(spawnIdx, closeIdx)), false);
});
