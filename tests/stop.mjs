import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, mkdir, readdir, writeFile, unlink } from 'node:fs/promises';
import { resolve, join } from 'node:path';
import { connect } from './client.mjs';

const cache = resolve(import.meta.dirname,'../.cache');
await mkdir(cache,{recursive:true});
const state = await mkdtemp(join(cache,'stop-'));
const root = resolve(process.argv[2] ?? resolve(import.meta.dirname,'..'));
const args = [join(root,'src/server.mjs')];
const options = {cwd:state, env:{...process.env, AG_CUA_STATE:state}};
const flag = join(state,'STOP');
const live = await connect(process.execPath,args,options);
const closed = once(live.child,'close');
await writeFile(flag,'Emergency stop\n');
const watchdog = setTimeout(()=>live.child.kill(),15000);
try {
  assert.equal((await closed)[0],0);
  assert.match(live.stderr(),/emergency stop/);
} finally { clearTimeout(watchdog); }
const retry = spawn(process.execPath,args,{ ...options, stdio:['pipe','pipe','pipe'], windowsHide:true });
const blocked = once(retry,'close');
const timeout = setTimeout(()=>retry.kill(),5000);
try { assert.equal((await blocked)[0],1); } finally { clearTimeout(timeout); }
await unlink(flag);
const resumed = await connect(process.execPath,args,options);
assert.equal((await resumed.request('tools/list').result).tools.length,3);
assert.equal((await resumed.close())[0],0);
assert.deepEqual(await readdir(state),[]);
console.log(JSON.stringify({stopped:true,blockedReconnect:true,resumed:true,sessionDataRemoved:true}));
