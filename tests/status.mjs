// Isolated WPF IPC test. No provider, app handle or permission request is created.
import { openStatus } from '../src/approval.mjs';
import assert from 'node:assert/strict';

let ended;
const closed = new Promise(resolve => { ended = resolve; });
const panel = openStatus({ scope: 'timed', seconds: 2, other: true }, ended);
try {
  assert.equal(await panel.ready, true, 'WPF status window did not report ready');
  panel.update({ scope: 'timed', seconds: 1, other: true });
  const deadline = setTimeout(() => { throw new Error('No revoke signal after expiry'); }, 5500);
  await closed;
  clearTimeout(deadline);
  console.log(JSON.stringify({ statusWindowReady: true, revokedOnExpiry: true }));
} finally { panel.close(); }
