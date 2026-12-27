/* Test-only driver: the shared saved-games model (ccs-saves.js) over Classic Cart Studio's real Python store (py_store_bridge.py) for one
 * data folder, so the Python tests of Sync Saves (tools/companion/test_save_sync.py) make this computer's saves exactly as the app does. Not
 * part of any product. One JSON list of requests on standard input, one JSON list of results on standard output:
 *   {"op": "add", "content_sha256", "b64", "expect"}   consoleAdd: a console's save becomes the save in use (expect: the save in use compared,
 *                                                     {generation, sha256, length}, or null for none)
 *   {"op": "keep", "content_sha256", "b64"}            consoleKeep: a console save kept before a send replaces it
 *   {"op": "play", "content_sha256", "b64"}            the game player writes its cartridge save in a game's session
 *   {"op": "use", "content_sha256", "generation"}     Saved Progress: a kept generation becomes the save in use
 *   {"op": "state", "content_sha256"}                  cartState
 * Each result is {"ok": true, "value"} or {"ok": false, "code", "why"}.
 *   node sync_driver.js <python.exe> <tools/companion folder> <data folder>
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const path = require('path'), {spawn} = require('child_process');
const M = require('../../rom-pipeline/studio/ccs-saves.js');
const [py, companion, data] = process.argv.slice(2);

function bridge() {
  const p = spawn(py, ['-I', '-B', path.join(__dirname, 'py_store_bridge.py'), companion, data], {stdio: ['pipe', 'pipe', 'inherit']});
  let buf = '', next = 0; const wait = new Map();
  p.stdout.on('data', c => { buf += c; let i; while ((i = buf.indexOf('\n')) >= 0) { const r = JSON.parse(buf.slice(0, i)); buf = buf.slice(i + 1); const w = wait.get(r.id); wait.delete(r.id); w(r); } });
  const call = req => new Promise((res, rej) => { const id = ++next; wait.set(id, r => r.ok ? res(r.value) : rej(Object.assign(new Error(r.why), {code: r.code}))); p.stdin.write(JSON.stringify(Object.assign({id}, req)) + '\n'); });
  return {store: {list: () => call({op: 'list'}), limits: () => call({op: 'limits'}), lockState: q => call({op: 'lockState', p: q}),
      get: async q => { const v = await call({op: 'get', p: q}); return v == null ? undefined : {path: q, bytes: new Uint8Array(Buffer.from(v, 'base64'))}; },
      apply: j => { const b = j.u8 || j.bytes; return call({op: 'apply', job: {op: j.op, p: j.p, to: j.to, bytes: b ? Buffer.from(b).toString('base64') : null}}); }},
    close: () => new Promise(r => { p.on('close', r); p.stdin.end(); })};
}
// the id a game is opened with: its exact file's content (no patches), as the page opens a game of this computer's library
const idOf = cs => ({content_sha256: cs, build_content_sha256: cs, cart_layout: null, title: 'G'});
const bytesOf = b64 => new Uint8Array(Buffer.from(b64 || '', 'base64'));

async function main() {
  let input = ''; for await (const c of process.stdin) input += c;
  const reqs = JSON.parse(input), b = bridge(), out = [];
  try {
    for (const r of reqs) {
      const id = idOf(r.content_sha256);
      try {
        let value;
        if (r.op === 'add') value = await M.consoleAdd(b.store, id, bytesOf(r.b64), {expect: r.expect === undefined ? null : r.expect});
        else if (r.op === 'keep') value = await M.consoleKeep(b.store, id, bytesOf(r.b64));
        else if (r.op === 'play') { const v = (await M.session(b.store, id, {choice: 'use'})).view; await v.apply({op: 'put', p: `/data/saves/${id.build_content_sha256}/cart.sav`, u8: bytesOf(r.b64)}); value = (await M.cartState(b.store, id)).active; }
        else if (r.op === 'use') value = await M.useCart(b.store, id, r.generation);
        else if (r.op === 'state') value = await M.cartState(b.store, id);
        else throw Object.assign(new Error('not a driver request'), {code: 'driver'});
        out.push({ok: true, value});
      } catch (e) { out.push({ok: false, code: e.code || e.ccsWhy || 'error', why: String(e.message || e)}); }
    }
  } finally { await b.close(); }
  process.stdout.write(JSON.stringify(out) + '\n');
}
main().catch(e => { process.stderr.write(String(e && e.stack || e) + '\n'); process.exit(1); });
