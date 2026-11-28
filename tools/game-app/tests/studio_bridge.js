/* Test helper: the Studio page's side of the native player's saved games (tools/rom-pipeline/studio/play-saves.js, the real file) in Node,
 * with the real model (ccs-saves.js) and the two page helpers it uses: capi (the backend's routes, with the desktop principal a test
 * backend was given) and toast. It watches the backend's player status and answers each player run it reports. One JSON line per event
 * on standard output: {session}, {reply: [...]} (what went back to the player, file bytes as SHA-256), {toast}, {ended}.
 *   node studio_bridge.js <backend base URL> <token>
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const vm = require('vm'), fs = require('fs'), path = require('path'), crypto = require('crypto');
const [base, tok] = process.argv.slice(2);
const CCSSaves = require('../../rom-pipeline/studio/ccs-saves.js');
const log = o => process.stdout.write(JSON.stringify(o) + '\n');
const sha = b64 => crypto.createHash('sha256').update(Buffer.from(b64, 'base64')).digest('hex');
async function capi(p, opts = {}) {
  const r = await fetch(base + p, {method: opts.method || 'GET', headers: {'Content-Type': 'application/json', Origin: base, Authorization: 'Bearer ' + tok}, body: opts.body ? JSON.stringify(opts.body) : undefined});
  const j = await r.json();
  if (p.startsWith('/api/play/saves-reply')) log({reply: opts.body.lines.map(l => ({saves: l.saves, seq: l.seq, p: l.p, sha256: l.b64 ? sha(l.b64) : undefined, why: l.why}))});
  return j; }
const ctx = {capi, toast: m => log({toast: m}), CCSSaves, setTimeout, clearTimeout, console, btoa, atob, TextEncoder, TextDecoder, crypto: globalThis.crypto};
vm.createContext(ctx);
vm.runInContext(fs.readFileSync(path.join(__dirname, '..', '..', 'rom-pipeline', 'studio', 'play-saves.js'), 'utf8'), ctx, {filename: 'play-saves.js'});
(async () => { let last = null;
  for (;;) { let s = null; try { s = await capi('/api/play/status'); } catch (e) {}
    if (s && s.saves_session && s.saves_session !== last) { last = s.saves_session; log({session: last}); ctx.psvRun(last).then(() => log({ended: last})); }
    await new Promise(r => setTimeout(r, 150)); } })();
