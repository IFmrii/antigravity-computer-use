import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { runInNewContext } from 'node:vm';
import { validateProgram } from '../src/program-policy.mjs';
import { boundedResult } from '../src/result.mjs';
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
