/* Test helper: ClassicCartStudio.exe --play's page side (play-file.js: the shared model over the --play backend's store), over that
 * backend's own pipes (companion_app.py --play-session), without a window. It opens the game as play-file.js does, prints what its
 * session presents (each slot's state as SHA-256), and can write slot 2 from slot 1 (the bytes a player would write), then ends the
 * session as the window does.
 *   node play_page.js <python> <companion folder> <game file> <data folder> <player page folder> [copy-1-to-2]
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const {spawn} = require('child_process'), crypto = require('crypto');
const [PY, COMP, ROM, DATA, PAGE, OP] = process.argv.slice(2);
const CCSSaves = require('../../rom-pipeline/studio/ccs-saves.js');
const sha = b => crypto.createHash('sha256').update(Buffer.from(b)).digest('hex');
const env = Object.assign({}, process.env, {CCS_STUDIO_DATA: DATA, CCS_PLAYER_WEB: PAGE}); delete env.CCS_HOST_TOKEN;
const p = spawn(PY, ['-I', '-B', COMP + '/companion_app.py', '--play-session', ROM], {cwd: COMP, env, stdio: ['pipe', 'pipe', 'inherit']});
let buf = '', next = 0, first = null; const wait = new Map();
p.stdout.on('data', c => { buf += c; let i; while ((i = buf.indexOf('\n')) >= 0) { const line = buf.slice(0, i); buf = buf.slice(i + 1); const m = JSON.parse(line);
  if (!first) { first = m; continue; } const w = wait.get(m.id); if (w) { wait.delete(m.id); w(m); } } });
const call = req => new Promise((res, rej) => { const id = ++next; wait.set(id, r => r.ok ? res(r.value) : rej(Object.assign(new Error(r.why), {ccsWhy: r.why, code: r.code}))); p.stdin.write(JSON.stringify(Object.assign({id}, req)) + '\n'); });
const store = {list: () => call({op: 'list'}), limits: () => call({op: 'limits'}), lockState: q => call({op: 'lockState', p: q}),
  get: async q => { const v = await call({op: 'get', p: q}); return v == null ? undefined : {path: q, bytes: new Uint8Array(Buffer.from(v, 'base64'))}; },
  apply: j => { const b = j.u8 || j.bytes; return call({op: 'apply', job: {op: j.op, p: j.p, to: j.to, bytes: b ? Buffer.from(b).toString('base64') : null}}); }};
(async () => {
  while (!first) await new Promise(r => setTimeout(r, 20));
  if (!first.ready) { process.stdout.write(JSON.stringify({ready: false, exit: first.exit, message: first.message}) + '\n'); p.stdin.end(); return; }
  const g = first.game, cs = g.content_sha256, id = {content_sha256: cs, build_content_sha256: cs, cart_layout: null, title: g.title};
  const out = {ready: true, sha: cs};
  try {
    const o = await CCSSaves.openLibraryGame(store, id); const v = o.view;
    for (const s of ['slot1', 'slot2', 'slot3', 'slot4']) { const f = await v.get(`/data/saves/${cs}/${s}.ccsstate`); out[s] = f ? sha(f.bytes) : null; }
    if (OP === 'copy-1-to-2') { const f = await v.get(`/data/saves/${cs}/slot1.ccsstate`); await v.apply({op: 'put', p: `/data/saves/${cs}/slot2.ccsstate`, u8: f.bytes}); out.wrote_slot2 = sha(f.bytes); }
  } catch (e) { out.error = (e && (e.ccsWhy || e.message)) || String(e); }
  p.stdin.write('{"op":"end"}\n'); p.stdin.end(); await new Promise(r => p.on('close', r));
  process.stdout.write(JSON.stringify(out) + '\n'); })();
