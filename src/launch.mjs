// The plugin manifest permits a PATH command and expands PLUGIN_ROOT in arguments.
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
const file = path => fileURLToPath(new URL(path, import.meta.url));
const worker = spawn(file('../runtime/node.exe'), [file('server.mjs')], { windowsHide: true, stdio: 'inherit' });
worker.on('error', error => { console.error(error.message); process.exitCode = 1; });
worker.on('exit', code => { process.exitCode = code ?? 1; });
