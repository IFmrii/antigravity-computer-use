// User-requested interactive Windows test. Never operate on any pre-existing Notepad process.
import { execFileSync, spawn } from 'node:child_process';
import { join, resolve } from 'node:path';
import { mkdir, mkdtemp, writeFile } from 'node:fs/promises';
import { randomUUID } from 'node:crypto';
import { connect } from './client.mjs';

const root = resolve(import.meta.dirname, '..');
const binary = join(process.env.SystemRoot, 'System32/notepad.exe');
const processes = execFileSync(join(process.env.SystemRoot, 'System32/tasklist.exe'),
  ['/fi','IMAGENAME eq notepad.exe','/fo','csv','/nh'], { encoding:'utf8', windowsHide:true });
if (/notepad\.exe/i.test(processes)) throw new Error('Notepad already active. No changes made.');
const cache = join(root, '.cache');
await mkdir(cache,{ recursive:true });
const dir = await mkdtemp(join(cache, 'notepad-'));
const key = 'CUA-' + randomUUID();
const file = join(dir,key + '.txt');
const patch = join(dir,'config.yml');
const release = resolve(process.argv[2]);
const bin = join(release, 'runtime/node_modules/@deepseek-ai/dsh/lib/bin.js');
const helper = join(release, 'native/win-x64/dsh-cua-windows.exe');
await writeFile(file, '', { flag:'wx' });
await writeFile(patch, '- id: cua-mcp-provider-windows\n  config:\n    agentPreset: ptc\n    blockSystemInput: true\n    helperPath: ' + JSON.stringify(helper) + '\n');
const proc = spawn(binary, [file], { windowsHide:false, cwd:dir, stdio:'ignore' });
proc.unref();
await new Promise(resolve=>setTimeout(resolve, 4500));
const launched = execFileSync(join(process.env.SystemRoot, 'System32/tasklist.exe'),
  ['/fi','IMAGENAME eq notepad.exe','/fo','csv','/nh'], { encoding:'utf8', windowsHide:true });
console.log(JSON.stringify({stage:'Notepad startup', launcherExit:proc.exitCode, running:/notepad\.exe/i.test(launched)}));
const env = { ...process.env, TEMP:dir, TMP:dir, DSH_HOME:join(dir,'home'), DSH_PERMISSION_MODE:'read-only',
  DSH_CUA_WORKSPACE:join(dir,'workspace'), DSH_CUA_CONSENT:'elicit' };
const answer = frame => {
  const prompt = frame.params?.message ?? '';
  if (prompt.startsWith('Allow computer use to launch if needed, read, capture, and control ') &&
      /notepad|记事本/i.test(prompt) && frame.params.requestedSchema.properties.decision.enum.includes('Allow for this session'))
    return { action:'accept', content:{decision:'Allow for this session'} };
  return {action:'decline'};
};
const client = await connect(process.execPath,[bin, '--profile', 'cua-mcp','--patch',patch], { env, cwd:dir, answer });
let stage = 'launch';
async function run(code) {
  const result = await client.call('cua_run_code', { code, description:'Verify the unique unsaved Notepad test document' });
  const value = result.content.map(x=>x.text ?? '').join('\n');
  if (result.isError) throw new Error(value.match(/ToolCallError: ([A-Z_]+)/)?.[1] ??
    value.match(/Error: (selection|window|changed)/)?.[1] ?? 'Operation unavailable');
  return value;
}
try {
  stage = 'find unique Notepad window';
  const q = JSON.stringify(key);
  const check = '(await np.getWindows()).some(w=>w.windowId===target.windowId && w.title.includes('+q+'))';
  const selected = await run('var npApps = (await cua.listApps()).filter(a=>a.isRunning && /notepad|记事本/i.test(a.id+" "+a.displayName));' +
    'if(npApps.length!==1) throw Error("selection"); var np=await cua.getApp(npApps[0].id);' +
    'var found = (await np.getWindows()).filter(w=>w.title.includes('+q+'));' +
    'if(found.length!==1)throw Error("window");var target=found[0];var ed=await np.getWindow(target.windowId);inspect("selected");');
  if (!selected.includes('selected')) throw new Error('No match');
  console.log(JSON.stringify({ stage, pass:true }));
  stage = 'locate editor in owned window';
  const tree = await run('if(!'+check+')throw Error("changed");inspect(await ed.getAccessibilityTree({maxElements:150}));');
  const line = tree.split('\n').find(s=>/Document|RichEdit|文本编辑|文本编辑器|Text Editor|Text area/i.test(s) && /\d+\/\d+/.test(s));
  const id = line?.match(/([0-9-]+(?:\/[0-9-]+)+)/)?.[1];
  if (!id) throw new Error('No unambiguous document editor, stopped before writing');
  const sample = '移植验收 文本 Ω';
  stage = 'write and read back Unicode';
  await run('if(!'+check+')throw Error("changed");await ed.setValue('+JSON.stringify(id)+','+JSON.stringify(sample)+');');
  const observed = await run('if(!'+check+')throw Error("changed");inspect(await ed.getAccessibilityTree({maxElements:150}));');
  if (!observed.includes(sample)) throw new Error('Text not confirmed by accessibility tree');
  console.log(JSON.stringify({ stage, pass:true, sample }));
} catch (error) {
  console.log(JSON.stringify({ stage, pass:false, reason:error.message.slice(0,80) }));
  process.exitCode = 1;
} finally { await client.close(); }
