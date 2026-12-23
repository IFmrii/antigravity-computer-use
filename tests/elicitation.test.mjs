import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdir, mkdtemp, readFile, rm } from 'node:fs/promises';
import { join, resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { connect } from './client.mjs';
import {
  buildElicitationRequest,
  decodeElicitationResult,
  ELICIT_LABELS,
  hasUnsafeApprovalText,
} from '../src/approval.mjs';

const root = resolve(import.meta.dirname, '..');
const cache = resolve(root, '.cache');
await mkdir(cache, { recursive: true });

// 1. Unit tests for schema builder, BiDi/control-char filter, and strict decoder.
{
  const prog = buildElicitationRequest('program-v2', {
    description: 'Read capabilities',
    code: 'inspect(await cua.getCapabilities());',
    methods: ['cua.getCapabilities'],
    writes: [],
    grants: [],
  });
  assert.equal(prog.mode, 'form');
  assert.match(prog.message, /inspect\(await cua\.getCapabilities\(\)\);/);
  assert.deepEqual(prog.requestedSchema.properties.decision.enum, [
    ELICIT_LABELS.allowProgram,
    ELICIT_LABELS.deny,
    ELICIT_LABELS.stop,
  ]);
  assert.equal(decodeElicitationResult('program-v2', undefined, { action: 'accept', content: { decision: ELICIT_LABELS.allowProgram } }), 'allow');
  assert.equal(decodeElicitationResult('program-v2', undefined, { action: 'accept', content: { decision: ELICIT_LABELS.deny } }), 'deny');
  assert.equal(decodeElicitationResult('program-v2', undefined, { action: 'accept', content: { decision: ELICIT_LABELS.stop } }), 'stop');
  assert.equal(decodeElicitationResult('program-v2', undefined, { action: 'accept', content: { decision: 'fabricated' } }), 'deny');
  assert.equal(decodeElicitationResult('program-v2', undefined, { action: 'decline', content: { decision: ELICIT_LABELS.allowProgram } }), 'deny');
  assert.equal(decodeElicitationResult('program-v2', undefined, { action: 'cancel' }), 'deny');

  const appNew = buildElicitationRequest('application-v2', {
    prompt: 'Allow computer use to launch if needed, read, capture, and control Google Chrome?',
    scope: 'new',
  });
  assert.equal(appNew.mode, 'form');
  assert.deepEqual(appNew.requestedSchema.properties.decision.enum, [
    ELICIT_LABELS.allowTimed,
    ELICIT_LABELS.allowOnce,
    ELICIT_LABELS.allowSession,
    ELICIT_LABELS.deny,
    ELICIT_LABELS.stop,
  ]);
  assert.equal(decodeElicitationResult('application-v2', 'new', { action: 'accept', content: { decision: ELICIT_LABELS.allowTimed } }), 'timed');
  assert.equal(decodeElicitationResult('application-v2', 'new', { action: 'accept', content: { decision: ELICIT_LABELS.allowOnce } }), 'once');
  assert.equal(decodeElicitationResult('application-v2', 'new', { action: 'accept', content: { decision: ELICIT_LABELS.allowSession } }), 'allow');

  // Existing scope cannot renew duration.
  const appExisting = buildElicitationRequest('application-v2', {
    prompt: 'Allow the agent to directly control your keyboard and mouse?',
    scope: 'timed',
  });
  assert.deepEqual(appExisting.requestedSchema.properties.decision.enum, [
    ELICIT_LABELS.allowCurrentScope,
    ELICIT_LABELS.deny,
    ELICIT_LABELS.stop,
  ]);
  assert.equal(decodeElicitationResult('application-v2', 'timed', { action: 'accept', content: { decision: ELICIT_LABELS.allowTimed } }), 'deny');
  assert.equal(decodeElicitationResult('application-v2', 'timed', { action: 'accept', content: { decision: ELICIT_LABELS.allowCurrentScope } }), 'allow');

  // BiDi (including U+061C), C1 controls, and writes[] must be rejected fail-closed.
  assert.equal(hasUnsafeApprovalText('program-v2', { description: 'ok\u202ebad', code: 'inspect(1);', methods: [], writes: [], grants: [] }), true);
  assert.equal(hasUnsafeApprovalText('program-v2', { description: 'ok\u061cbad', code: 'inspect(1);', methods: [], writes: [], grants: [] }), true);
  assert.equal(hasUnsafeApprovalText('program-v2', { description: 'ok\u0085bad', code: 'inspect(1);', methods: [], writes: [], grants: [] }), true);
  assert.equal(hasUnsafeApprovalText('program-v2', { description: 'ok', code: 'inspect(1);', methods: [], writes: ['click\u202e'], grants: [] }), true);
  assert.equal(buildElicitationRequest('program-v2', { description: 'ok\u202ebad', code: 'inspect(1);', methods: [], writes: [], grants: [] }), null);

  // Numeric writes from program-policy must be validated and accurately displayed (not mislabeled read-only).
  const progZeroWrites = buildElicitationRequest('program-v2', {
    description: 'Read only', code: 'inspect(1);', methods: ['getCapabilities'], writes: 0, grants: [],
  });
  assert.match(progZeroWrites.message, /写入\/输入：只读\/无直接写入/);
  const progTwoWrites = buildElicitationRequest('program-v2', {
    description: 'Click and type', code: 'await w.click([1,2]);', methods: ['click', 'typeText'], writes: 2, grants: [],
  });
  assert.match(progTwoWrites.message, /写入\/输入：潜在写入\/输入或启动调用：2 次/);
  assert.equal(hasUnsafeApprovalText('program-v2', { description: 'bad', code: 'inspect(1);', methods: [], writes: -1, grants: [] }), true);
  assert.equal(hasUnsafeApprovalText('program-v2', { description: 'bad', code: 'inspect(1);', methods: [], writes: 23, grants: [] }), true);
  assert.equal(hasUnsafeApprovalText('program-v2', { description: 'bad', code: 'inspect(1);', methods: [], writes: 1e20, grants: [] }), true);
  assert.equal(hasUnsafeApprovalText('program-v2', { description: 'bad', code: 'inspect(1);', methods: [], writes: Number.NaN, grants: [] }), true);
  assert.equal(hasUnsafeApprovalText('program-v2', { description: 'bad', code: 'inspect(1);', methods: [], writes: 1.5, grants: [] }), true);
  assert.equal(hasUnsafeApprovalText('program-v2', { description: 'bad', code: 'inspect(1);', methods: [], writes: {}, grants: [] }), true);
  console.log(JSON.stringify({ stage: 'unit-tests', pass: true }));
}

// 2. End-to-end native MCP elicitation flow against real server.mjs + DSH + Windows Helper.
const state = await mkdtemp(resolve(cache, 'elicit-e2e-'));
try {
  await mkdir(resolve(state, 'temp'));
  const baseEnv = {
    ...process.env,
    AG_CUA_STATE: state,
    AG_CUA_APPROVAL_MODE: 'auto',
    TEMP: resolve(state, 'temp'),
    TMP: resolve(state, 'temp'),
  };

  let nextAnswer = () => ({ action: 'decline' });
  const seenElicitations = [];
  const client = await connect(process.execPath, [resolve(root, 'src', 'server.mjs')], {
    cwd: state,
    env: baseEnv,
    answer: async frame => {
      assert.equal(frame.method, 'elicitation/create');
      seenElicitations.push(frame);
      return await nextAnswer(frame);
    },
  });

  try {
    // 2a. Program approved via native elicitation -> executes real cua.getCapabilities() without WPF popup.
    nextAnswer = frame => {
      assert.equal(frame.params.mode, 'form');
      assert.match(frame.params.message, /getCapabilities/);
      return { action: 'accept', content: { decision: ELICIT_LABELS.allowProgram } };
    };
    const okRes = await client.call('cua_run_code', {
      code: 'inspect(await cua.getCapabilities());',
      description: 'Verify native MCP elicitation execution',
    });
    assert.equal(Boolean(okRes.isError), false, JSON.stringify(okRes));
    assert.match(okRes.content[0].text, /processNameFallback: 0/);
    assert.match(client.stderr(), /"approvalChannel":"elicitation"/);
    console.log(JSON.stringify({ stage: 'e2e-program-allow', pass: true, elicitCount: seenElicitations.length }));

    // 2b. Program declined via native elicitation -> fail-closed.
    nextAnswer = () => ({ action: 'decline' });
    const denyRes = await client.call('cua_run_code', {
      code: 'inspect(123);',
      description: 'Decline test',
    });
    assert.equal(denyRes.isError, true);
    assert.match(denyRes.content[0].text, /Local authorization declined/);
    console.log(JSON.stringify({ stage: 'e2e-program-decline', pass: true }));

    // 2c. Fabricated decision label -> fail-closed.
    nextAnswer = () => ({ action: 'accept', content: { decision: 'bypass-now' } });
    const badLabelRes = await client.call('cua_run_code', {
      code: 'inspect(456);',
      description: 'Invalid decision label test',
    });
    assert.equal(badLabelRes.isError, true);
    console.log(JSON.stringify({ stage: 'e2e-invalid-label-fail-closed', pass: true }));

    // 2d. Cancel while waiting for elicitation -> returns cancelled error cleanly.
    let releasePending;
    nextAnswer = () => new Promise(resolveWait => { releasePending = resolveWait; });
    const req = client.request('tools/call', {
      name: 'cua_run_code',
      arguments: { code: 'inspect(789);', description: 'Cancel while eliciting' },
    });
    await new Promise(r => setTimeout(r, 300));
    client.notify('notifications/cancelled', { requestId: req.id });
    const cancelRes = await req.result;
    assert.equal(cancelRes.isError, true);
    assert.match(cancelRes.content[0].text, /cancelled/i);
    releasePending?.({ action: 'cancel' });
    console.log(JSON.stringify({ stage: 'e2e-cancel-during-elicit', pass: true }));

    // 2e. Application consent via native elicitation with 'once' scope -> executes and rotates worker.
    const fixtureSrc = resolve(cache, 'desktop-fixture', 'dsh-cua-desktop-fixture.exe');
    const medDir = join(process.env.TEMP || resolve(state, 'temp'), 'cua-elicit-fixture');
    await mkdir(medDir, { recursive: true });
    // Copy fixture to %TEMP% if built so it runs at Medium Integrity.
    const { cp } = await import('node:fs/promises');
    await cp(resolve(cache, 'desktop-fixture'), medDir, { recursive: true, force: true });
    const medFixture = join(medDir, 'dsh-cua-desktop-fixture.exe');
    const gui = spawn(medFixture, [], { cwd: medDir, env: { ...process.env, CUA_FIXTURE_INTERACTIVE: '1' }, windowsHide: false, stdio: ['pipe', 'pipe', 'inherit'] });
    const lines = createInterface({ input: gui.stdout })[Symbol.asyncIterator]();
    try {
      await lines.next();
      const beforeCount = seenElicitations.length;
      nextAnswer = frame => {
        const enumOpts = frame.params.requestedSchema.properties.decision.enum;
        if (enumOpts.includes(ELICIT_LABELS.allowProgram)) {
          return { action: 'accept', content: { decision: ELICIT_LABELS.allowProgram } };
        }
        if (enumOpts.includes(ELICIT_LABELS.allowOnce)) {
          return { action: 'accept', content: { decision: ELICIT_LABELS.allowOnce } };
        }
        return { action: 'decline' };
      };
      const appRes = await client.call('cua_run_code', {
        code: `var a = await cua.getApp(${JSON.stringify(medFixture)}); var ws = await a.getWindows(); inspect(ws);`,
        description: 'Approve fixture app once via native elicitation',
      });
      assert.equal(Boolean(appRes.isError), false, JSON.stringify(appRes));
      assert.match(appRes.content[0].text, /DSH CUA owned test window/);
      // Must have received BOTH program elicitation AND application elicitation!
      assert.equal(seenElicitations.length - beforeCount, 2);
      // Wait deterministically for worker rotation to finish and re-list tools on the renewed session.
      const renewedTools = await client.request('tools/list', {}).result;
      assert.deepEqual(renewedTools.tools.map(t => t.name).sort(), ['cua_get_api_reference', 'cua_reset', 'cua_run_code']);
      assert.match(client.stderr(), /worker-renewed/);
      console.log(JSON.stringify({ stage: 'e2e-app-once-and-rotate', pass: true }));
    } finally {
      gui.kill();
      await rm(medDir, { recursive: true, force: true }).catch(() => {});
    }
    // Verify zero WPF approval channel events in native elicitation session.
    assert.doesNotMatch(client.stderr(), /"channel":"wpf"/);
  } finally {
    const [code] = await client.close();
    assert.equal(code, 0, client.stderr());
  }

  // 3. Forced AG_CUA_APPROVAL_MODE=elicitation with client lacking elicitation -> fail-closed (NO WPF popup).
  const noElicitClient = await connect(process.execPath, [resolve(root, 'src', 'server.mjs')], {
    cwd: state,
    env: { ...baseEnv, AG_CUA_APPROVAL_MODE: 'elicitation' },
  });
  try {
    const denied = await noElicitClient.call('cua_run_code', {
      code: 'inspect(1);',
      description: 'Must fail closed without elicitation capability',
    });
    assert.equal(denied.isError, true);
    assert.match(denied.content[0].text, /Local authorization declined/);
    assert.match(noElicitClient.stderr(), /CLIENT_NO_ELICITATION/);
    console.log(JSON.stringify({ stage: 'e2e-forced-elicitation-fail-closed', pass: true }));
  } finally {
    const [code] = await noElicitClient.close();
    assert.equal(code, 0, noElicitClient.stderr());
  }

  // 4. Elicitation timeout (5s) -> fail-closed and emits approval-timeout.
  const timeoutClient = await connect(process.execPath, [resolve(root, 'src', 'server.mjs')], {
    cwd: state,
    env: { ...baseEnv, AG_CUA_ELICIT_TIMEOUT_MS: '5000' },
    answer: () => new Promise(() => {}),
  });
  try {
    const timedOut = await timeoutClient.call('cua_run_code', {
      code: 'inspect(1);',
      description: 'Timeout test',
    });
    assert.equal(timedOut.isError, true);
    assert.match(timedOut.content[0].text, /Local authorization declined/);
    assert.match(timeoutClient.stderr(), /"event":"approval-timeout"/);
    console.log(JSON.stringify({ stage: 'e2e-elicit-timeout', pass: true }));
  } finally {
    const [code] = await timeoutClient.close();
    assert.equal(code, 0, timeoutClient.stderr());
  }

  // 5. Emergency stop chosen via native elicitation -> writes STOP marker and ends session.
  const stopState = await mkdtemp(resolve(cache, 'elicit-stop-'));
  await mkdir(resolve(stopState, 'temp'));
  const stopClient = await connect(process.execPath, [resolve(root, 'src', 'server.mjs')], {
    cwd: stopState,
    env: { ...baseEnv, AG_CUA_STATE: stopState, TEMP: resolve(stopState, 'temp'), TMP: resolve(stopState, 'temp') },
    answer: () => ({ action: 'accept', content: { decision: ELICIT_LABELS.stop } }),
  });
  try {
    await assert.rejects(stopClient.call('cua_run_code', { code: 'inspect(1);', description: 'Emergency stop via elicitation' }));
    const { existsSync } = await import('node:fs');
    assert.equal(existsSync(join(stopState, 'STOP')), true);
    console.log(JSON.stringify({ stage: 'e2e-elicit-emergency-stop', pass: true }));
  } finally {
    await stopClient.close().catch(() => {});
    await rm(stopState, { recursive: true, force: true }).catch(() => {});
  }

  // 6. Default mode on Windows (no AG_CUA_APPROVAL_MODE set) selects WPF even if client advertises elicitation,
  //    and persists redacted diagnostics to .state/diagnostics.jsonl.
  if (process.platform === 'win32') {
    const defaultEnv = { ...baseEnv };
    delete defaultEnv.AG_CUA_APPROVAL_MODE;
    const defaultClient = await connect(process.execPath, [resolve(root, 'src', 'server.mjs')], {
      cwd: state,
      env: defaultEnv,
      answer: () => ({ action: 'decline' }),
    });
    try {
      await defaultClient.request('tools/list', {}).result;
      assert.match(defaultClient.stderr(), /"approvalMode":"wpf"/);
      assert.match(defaultClient.stderr(), /"approvalChannel":"wpf"/);
      assert.match(defaultClient.stderr(), /"clientElicitationKeys":\["form"\]/);
      const diagText = await readFile(join(state, 'diagnostics.jsonl'), 'utf8');
      assert.match(diagText, /"event":"initialize"/);
      assert.match(diagText, /"approvalChannel":"wpf"/);
      assert.doesNotMatch(diagText, /antigravity-cua-verification/);
      assert.doesNotMatch(diagText, /inspect\(/);
      console.log(JSON.stringify({ stage: 'e2e-win32-default-wpf-and-diagnostics', pass: true }));
    } finally {
      const [code] = await defaultClient.close();
      assert.equal(code, 0, defaultClient.stderr());
    }

    // 7. In auto mode, non-(-32601) errors (e.g. -32800 cancel, malformed null error,
    //    missing/non-string error.message) MUST NOT fall back to WPF.
    const noFallbackClient = await connect(process.execPath, [resolve(root, 'src', 'server.mjs')], {
      cwd: state,
      env: { ...baseEnv, AG_CUA_APPROVAL_MODE: 'auto' },
      answer: (() => {
        const replies = [
          { __rpcError: { code: -32800, message: 'Request cancelled' } },
          { __rpcError: null },
          { __rpcError: { code: -32601 } },
          { __rpcError: { code: -32601, message: 123 } },
        ];
        let n = 0;
        return () => replies[n++] ?? { action: 'decline' };
      })(),
    });
    let noFallbackExit;
    try {
      for (const [idx, label] of ['Cancel RPC error', 'Malformed null error', 'Missing message -32601', 'Non-string message -32601'].entries()) {
        const res = await noFallbackClient.call('cua_run_code', {
          code: `inspect(${idx + 111});`, description: `${label} must stay fail-closed`,
        });
        assert.equal(res.isError, true);
      }
    } finally {
      [noFallbackExit] = await noFallbackClient.close();
    }
    assert.equal(noFallbackExit, 0, noFallbackClient.stderr());
    assert.doesNotMatch(noFallbackClient.stderr(), /"event":"approval-fallback"/);
    assert.doesNotMatch(noFallbackClient.stderr(), /"channel":"wpf"/);
    console.log(JSON.stringify({ stage: 'e2e-auto-non-32601-no-fallback', pass: true }));

    // 8. In auto mode, a strict JSON-RPC Method Not Found (-32601) error falls back to WPF.
    const fallbackClient = await connect(process.execPath, [resolve(root, 'src', 'server.mjs')], {
      cwd: state,
      env: { ...baseEnv, AG_CUA_APPROVAL_MODE: 'auto' },
      answer: () => ({ __rpcError: { code: -32601, message: 'Method not found' } }),
    });
    let fallbackExit;
    try {
      const req = fallbackClient.request('tools/call', {
        name: 'cua_run_code',
        arguments: { code: 'inspect(321);', description: 'Fallback to WPF on RPC error then cancel' },
      });
      await new Promise(r => setTimeout(r, 900));
      fallbackClient.notify('notifications/cancelled', { requestId: req.id });
      const res = await req.result;
      assert.equal(res.isError, true);
      assert.match(res.content[0].text, /cancelled/i);
    } finally {
      [fallbackExit] = await fallbackClient.close();
    }
    assert.equal(fallbackExit, 0, fallbackClient.stderr());
    assert.match(fallbackClient.stderr(), /"event":"approval-fallback","from":"elicitation","to":"wpf","reason":-32601/);
    assert.match(fallbackClient.stderr(), /"channel":"wpf"/);
    console.log(JSON.stringify({ stage: 'e2e-auto-rpc-error-fallback-wpf', pass: true }));
  }
} finally {
  await rm(state, { recursive: true, force: true }).catch(() => {});
}
console.log('ALL_ELICITATION_TESTS_PASSED');
