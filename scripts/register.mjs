import { readFileSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { isDeepStrictEqual } from 'node:util';

const root = resolve(import.meta.dirname, '..');
const key = 'antigravity-computer-use';
const plain = value => value !== null && typeof value === 'object' && !Array.isArray(value);
const check = (ok, message) => { if (!ok) throw new Error(message); };

function plan(action) {
  check(['install', 'uninstall'].includes(action), 'Unknown action.');
  let data;
  try {
    const text = new TextDecoder('utf-8', {fatal:true}).decode(readFileSync(0));
    // Antigravity may create a zero-byte file before any global service exists.
    data = /^[\t\n\r ]*$/u.test(text) ? {} : JSON.parse(text);
  } catch {
    throw new Error('Invalid UTF-8 or JSON in mcp_config.json. Original file preserved.');
  }
  check(plain(data), 'Expected a JSON object in mcp_config.json.');
  if (!Object.hasOwn(data,'mcpServers')) data.mcpServers = {};
  check(plain(data.mcpServers), 'Invalid mcpServers.');
  const original = { command:join(root,'runtime/node.exe'), args:[join(root,'src/server.mjs')],
    timeoutSeconds:260, enabledTools:['cua_get_api_reference','cua_run_code','cua_reset'] };
  const current = { ...original, tools:Object.fromEntries(original.enabledTools.map(name=>[name,{eager:true}])) };
  const present = Object.hasOwn(data.mcpServers,key);
  const server = data.mcpServers[key];
  const legacy = isDeepStrictEqual(server,original);
  check(!present || legacy || isDeepStrictEqual(server,current), 'Refusing to overwrite an edited or foreign MCP entry.');
  if ((action==='install' && present && !legacy) || (action==='uninstall' && !present)) return 'unchanged';
  if (action === 'install') data.mcpServers[key] = current;
  else delete data.mcpServers[key];
  return JSON.stringify(data,null,2) + '\n';
}
try {
  const [action, mode] = process.argv.slice(2);
  if (action === 'plan') process.stdout.write(plan(mode));
  else {
    check(['stop','resume'].includes(action), 'Use Install.cmd or Uninstall.cmd.');
    const state = resolve(process.env.AG_CUA_STATE ?? join(root,'.state'));
    mkdirSync(state,{recursive:true});
    const marker = join(state,'STOP');
    if (action === 'stop') writeFileSync(marker,'Emergency stop\n');
    else rmSync(marker,{force:true});
    console.log(action==='stop' ? 'Stop requested.' : 'Stop cleared. Restart the MCP server.');
  }
} catch(error) { console.error(error.message); process.exitCode=1; }
