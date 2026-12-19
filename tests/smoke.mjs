import assert from 'node:assert/strict';
import { mkdir, mkdtemp, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { connect } from './client.mjs';

const upstreamBin = process.argv[2]?.startsWith('--') ? null : process.argv[2];
const root = resolve(import.meta.dirname, '..');
const cache = resolve(root, '.cache');
await mkdir(cache, { recursive: true });
const state = await mkdtemp(resolve(cache, 'smoke-'));
await mkdir(resolve(state, 'temp'));
const env = {
  ...process.env,
  DSH_HOME: resolve(state, 'dsh'),
  DSH_CUA_WORKSPACE: resolve(state, 'workspace'),
  DSH_CUA_CONSENT: 'elicit',
  DSH_PERMISSION_MODE: 'read-only',
  AG_CUA_STATE: state,
  TEMP: resolve(state, 'temp'),
  TMP: resolve(state, 'temp'),
};
const launchArgs = upstreamBin ? [upstreamBin, '--profile', 'cua-mcp'] : [resolve(root, 'src', 'server.mjs')];
if (upstreamBin && process.argv[3]) {
  const patch = resolve(state, 'native.yml');
  await writeFile(patch, `- id: cua-mcp-provider-windows
  config:
    agentPreset: ptc
    helperPath: ${JSON.stringify(resolve(process.argv[3]))}
    blockSystemInput: false
    requireSystemInputApproval: true
    screenshotTarget:
      longEdge: 1440
      maxBytes: 1048576
`);
  launchArgs.push('--patch', patch);
}
const client = await connect(process.execPath, launchArgs,
  { cwd: state, env });
try {
  const listing = await client.request('tools/list').result;
  const tools = listing.tools.map(tool => tool.name).sort();
  console.log(JSON.stringify({
    mode: upstreamBin ? 'upstream' : 'adapter',
    protocol: client.initialized.protocolVersion,
    metadata: client.initialized.serverInfo,
    tools, initializeAndListMs: Math.round(performance.now() - client.launched),
  }));
  assert.deepEqual(tools, ['cua_get_api_reference', 'cua_reset', 'cua_run_code']);
  const reference = await client.call('cua_get_api_reference');
  assert.equal(Boolean(reference.isError), false, JSON.stringify(reference));
  assert.match(reference.content[0].text, /getAccessibilityTree/);
  console.log(JSON.stringify({ referenceBytes: Buffer.byteLength(reference.content.map(block => block.text).join('')) }));
  if (upstreamBin) {
    const result = await client.call('cua_run_code', {
      code: 'inspect(await cua.getCapabilities());', description: 'Check provider capabilities',
    });
    if (process.argv[3]) {
      const body = result.content.map(b=>b.text).join('');
      for (const key of ["enumTotal","eligibleCount","openDenied","processNameFallback","aumidFallback","resolvedCount","internalExcluded","jobUiRestrictions"]) assert.ok(body.includes(key),key);
    }
    assert.equal(Boolean(result.isError), false, JSON.stringify(result));
  } else {
    const ref = 'cua_get_api_reference';
    const sections = listing.tools.find(t=>t.name===ref).inputSchema.properties.section;
    assert.equal(sections.default,'summary');
    assert.deepEqual(sections.enum,['summary','discovery','accessibility','screenshot','input','policy','full']);
    assert.ok(Buffer.byteLength(JSON.stringify(reference))<=3000);
    for (const section of sections.enum) {
      assert.ok(reference.content[0].text.includes(section));
      const r = await client.call(ref,{section});
      assert.ok(!r.isError);
      assert.match(r.content[0].text,/sandbox escalation/);
      if (section==='summary') assert.deepEqual(r,reference);
      if (section==='full') assert.match(r.content[0].text,/getAccessibilityTree/);
    }
    assert.deepEqual(await client.call(ref),reference);
    for (const args of [{section:null},{section:'constructor'},{extra:1}])
      await assert.rejects(client.call(ref,args),/-32602/);
    await assert.rejects(client.call('cua_reset',{section:'full'}),/-32602/);
    const invalid = await client.call('cua_run_code', { code: 'await import("node:fs");', description: 'Rejected syntax check' });
    assert.equal(invalid.isError, true);
    assert.match(invalid.content[0].text, /unsupported/i);
    if (process.argv.includes('--cancel')) {
      const request = client.request('tools/call', {name:'cua_run_code',arguments:{
        code:'inspect(1);', description:'Cancel this approval test automatically. Do not approve.'}});
      await new Promise(resolve=>setTimeout(resolve, 1100));
      client.notify('notifications/cancelled', {requestId:request.id});
      const result = await request.result;
      assert.equal(result.isError, true);
      assert.match(result.content[0].text, /cancelled/);
      console.log(JSON.stringify({cancelledWhileWaitingForApproval:true}));
    }
    const reset = await client.call('cua_reset');
    assert.equal(Boolean(reset.isError), false, JSON.stringify(reset));
    const renewed = await client.request('tools/list', {}).result;
    assert.deepEqual(renewed.tools.map(tool => tool.name).sort(), tools);
    assert.match(client.stderr(), /worker-renewed/);
    const rows = client.stderr().split('\n').filter(Boolean).map(line=>{
      try { return JSON.parse(line); } catch { return {}; }
    });
    assert.ok(rows.some(r=>r.event==='program-timing' &&
      ['policyMs','approvalMs','upstreamMs'].every(k=>Number.isInteger(r[k]) && r[k]>=0)));
    console.log(JSON.stringify({ renewedOnSameTransport: true }));
  }
} finally {
  const [code] = await client.close();
  console.log(JSON.stringify({ exitCode: code, stderr: client.stderr() }));
  assert.equal(code, 0);
}
