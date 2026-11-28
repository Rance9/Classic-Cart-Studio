/* catchUp (ccs-saves.js): a bound library root's earlier per-build files for one game, copied when that game is opened, over the real
 * Windows host store (host/electron/save-store.js) in new temporary folders, and once over the real Python store (py_store_bridge.py).
 * Everything is checked before anything is written; the copy is planned and journaled; an interruption before or after any write is
 * finished, or undone and planned again, by the next open, never duplicated and never claimed as "nothing changed" when something was.
 * Made-up saves only. Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_catchup.js    (CCS_PYTHON=<python.exe> for the Python store case; CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto'), {spawn} = require('child_process');
const M = require('../../rom-pipeline/studio/ccs-saves.js'), N = require('../host/electron/save-store.js');
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-catchup-'));
const sha = b => crypto.createHash('sha256').update(b).digest('hex'), H = n => sha('catchup build ' + n), B = s => new Uint8Array(Buffer.from(s));
const LIB = {kind: 'library', edition: 'ccs'}, idOf = s => ({content_sha256: s, build_content_sha256: s, cart_layout: null, title: 'G'});
let n = 0;
function snapshot(d) { const out = {}; const walk = (x, rel) => { if (!fs.existsSync(x)) return; for (const name of fs.readdirSync(x).sort()) { const p = path.join(x, name), st = fs.lstatSync(p), r = rel ? rel + '/' + name : name;
  if (st.isDirectory()) walk(p, r); else out[r] = sha(fs.readFileSync(p)); } }; walk(d, ''); return out; }
function state(build, payload, made = build) { const p = Buffer.from(payload), h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', rom_content_sha256: H(made), core: 'fceumm', core_version: 'ac0d00a7', platform: 'windows-x86_64', size: p.length, crc32: M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0')}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }
// a new Windows host store, already bound as a library (as after its first adoption), with this game's earlier files
async function root({limits} = {}) {
  const top = path.join(TMP, 'r' + (++n)); fs.mkdirSync(top, {recursive: true});
  const r = N.gameRoots(top, 'catchup-test'), store = N.createSaveStore(r.anchor, r.saveChain, limits ? {limits} : {}), data = path.join(r.saveRoot, 'data');
  await M.bindRoot(store, LIB); return {store, data}; }
function legacy(data, build, files) { const f = path.join(data, 'saves', H(build)); fs.mkdirSync(f, {recursive: true}); for (const [k, v] of Object.entries(files)) fs.writeFileSync(path.join(f, k), v); return f; }
// the same store, its (k+1)-th change stopping (an interruption: the change is not made)
function cut(store, k) { let i = 0; return Object.assign(Object.create(null), store, {apply: async j => { if (i++ >= k) throw Object.assign(new Error('interrupted'), {ccsWhy: 'The computer stopped here.'}); return store.apply(j); }}); }
const games = (data) => fs.existsSync(path.join(data, 'games')) ? snapshot(path.join(data, 'games')) : {};
async function summary(store, build) { const d = await M.describe(store), g = d.games['c-' + H(build)]; if (!g) return null;
  const f = Object.values(g.families)[0], b = g.builds[H(build)] || {slots: {}};
  return {active: f ? (f.generations[f.active] ? sha(Buffer.from(f.generations[f.active].bytes)) : null) : null, gens: f ? Object.values(f.generations).map(x => sha(Buffer.from(x.bytes))).sort() : [],
    slots: Object.fromEntries(Object.entries(b.slots).map(([s, v]) => [s, {active: v.generations.find(x => x.state === v.active) ? sha(Buffer.from(v.generations.find(x => x.state === v.active).bytes)) : null, n: v.generations.length}])),
    notes: Object.keys(b.notes || {}).sort(), uncommitted: g.uncommitted.length, unknown: g.unknown.length}; }

test('the review fixture: a later wrong-build state refuses before anything is written, and says so truthfully', async () => {
  const {store, data} = await root(); const a = H(1);
  legacy(data, 1, {'cart.sav': 'VALID-IDENTIFIED-CART', 'slot1.ccsstate': state(1, 'WRONG BUILD STATE', 2)});
  const before = snapshot(data);
  await assert.rejects(M.catchUp(store, idOf(a)), e => e.code === 'wrong-build' && /nothing was changed/i.test(e.ccsWhy));
  assert.deepStrictEqual(snapshot(data), before, 'no file added or changed');
});
test('late unreadable, oversize and identity-invalid inputs, and too little room: refused before anything is written', async () => {
  // unreadable: the store cannot give one later file
  { const {store, data} = await root(); legacy(data, 2, {'cart.sav': 'CART', 'slot1.ccsstate': state(2, 'S1')}); const before = snapshot(data);
    const s = Object.assign(Object.create(null), store, {get: async p => p.endsWith('slot1.ccsstate') ? undefined : store.get(p)});
    await assert.rejects(M.catchUp(s, idOf(H(2))), e => /could not be read/.test(e.ccsWhy) && /Nothing was changed/.test(e.ccsWhy)); assert.deepStrictEqual(snapshot(data), before); }
  // oversize: a later set-aside cartridge save larger than the player keeps
  { const {store, data} = await root(); legacy(data, 3, {'cart.sav': 'CART', 'cart-set-aside-1.sav': Buffer.alloc((1 << 20) + 1)}); const before = snapshot(data);
    await assert.rejects(M.catchUp(store, idOf(H(3))), e => /larger than the player keeps/.test(e.ccsWhy) && /Nothing was changed/.test(e.ccsWhy)); assert.deepStrictEqual(snapshot(data), before); }
  // identity-invalid: this game's folder already names another game
  { const {store, data} = await root(); legacy(data, 4, {'cart.sav': 'CART'}); const g = path.join(data, 'games', 'c-' + H(4)); fs.mkdirSync(g, {recursive: true});
    fs.writeFileSync(path.join(g, 'identity.json'), JSON.stringify({schema: 'ccs-save-identity/1', game_key: 'c-' + H(4), game_id: null, region: null, content_sha256: H(99)})); const before = snapshot(data);
    await assert.rejects(M.catchUp(store, idOf(H(4))), e => e.code === 'conflict'); assert.deepStrictEqual(snapshot(data), before); }
  // a later note naming another build
  { const {store, data} = await root(); legacy(data, 5, {'cart.sav': 'CART', 'slot-names.json': JSON.stringify({schema: 'ccs-slot-names/1', rom_content_sha256: H(98), names: {}})}); const before = snapshot(data);
    await assert.rejects(M.catchUp(store, idOf(H(5))), e => e.code === 'wrong-build'); assert.deepStrictEqual(snapshot(data), before); }
  // too little room for the whole copy (with the reserve), though the first file alone would fit
  { const {store, data} = await root({limits: {files: 12, bytes: 1 << 20}}); legacy(data, 6, {'cart.sav': 'CART', 'slot1.ccsstate': state(6, 'S1'), 'slot2.ccsstate': state(6, 'S2'), 'slot3.ccsstate': state(6, 'S3')}); const before = snapshot(data);
    await assert.rejects(M.catchUp(store, idOf(H(6))), e => e.code === 'full' && /Nothing was changed/.test(e.ccsWhy)); assert.deepStrictEqual(snapshot(data), before); }
});
test('a game first played elsewhere gets its earlier saves in use; opened again, nothing is copied twice', async () => {
  const {store, data} = await root(); const a = H(7); const src = legacy(data, 7, {'cart.sav': 'CART-7', 'slot1.ccsstate': state(7, 'S-7'), 'slot-names.json': JSON.stringify({schema: 'ccs-slot-names/1', rom_content_sha256: a, names: {1: 'x'}})});
  const orig = snapshot(src); const r = await M.catchUp(store, idOf(a)); assert.strictEqual(r.added, 3);
  const s = await summary(store, 7); assert.strictEqual(s.active, sha('CART-7')); assert.strictEqual(s.slots.slot1.n, 1); assert.deepStrictEqual(s.notes, ['slot-names.json']); assert.strictEqual(s.uncommitted, 0);
  const after = snapshot(data); assert.strictEqual((await M.catchUp(store, idOf(a))).added, 0); assert.deepStrictEqual(snapshot(data), after, 'a second open copies nothing');
  assert.deepStrictEqual(snapshot(src), orig, 'the earlier files are unchanged');
});
test('newer progress from another player is kept beside the saves in use; the person\'s chosen save stays in use', async () => {
  const {store, data} = await root(); const a = H(8); legacy(data, 8, {'cart.sav': 'CART-OLD', 'slot1.ccsstate': state(8, 'S-OLD')});
  await M.catchUp(store, idOf(a)); const v = (await M.session(store, idOf(a))).view; await v.apply({op: 'put', p: `/data/saves/${a}/cart.sav`, u8: B('CART-PLAYED-HERE')});
  fs.writeFileSync(path.join(data, 'saves', a, 'cart.sav'), 'CART-NEWER-ELSEWHERE'); fs.writeFileSync(path.join(data, 'saves', a, 'slot1.ccsstate'), state(8, 'S-NEWER'));
  const r = await M.catchUp(store, idOf(a)); assert.strictEqual(r.added, 2);
  const s = await summary(store, 8); assert.strictEqual(s.active, sha('CART-PLAYED-HERE'), 'the save in use stays in use');
  assert.ok(s.gens.includes(sha('CART-NEWER-ELSEWHERE')), 'the newer progress is kept beside it'); assert.strictEqual(s.slots.slot1.active, sha(Buffer.from(state(8, 'S-OLD'))));
  assert.strictEqual(s.slots.slot1.n, 2);
});
test('an interruption before or after every write: the next open finishes it, nothing is duplicated, nothing is falsely called unchanged', async () => {
  // the uninterrupted result, for comparison
  const ref = await root(); legacy(ref.data, 9, {'cart.sav': 'CART-9', 'slot1.ccsstate': state(9, 'S1-9'), 'slot2.ccsstate': state(9, 'S2-9'), 'last-used.json': JSON.stringify({schema: 'ccs-last-used/1', rom_content_sha256: H(9), slot: 1})});
  await M.catchUp(ref.store, idOf(H(9))); const want = await summary(ref.store, 9);
  let total = 0; { const probe = await root(); legacy(probe.data, 9, {'cart.sav': 'CART-9', 'slot1.ccsstate': state(9, 'S1-9'), 'slot2.ccsstate': state(9, 'S2-9'), 'last-used.json': JSON.stringify({schema: 'ccs-last-used/1', rom_content_sha256: H(9), slot: 1})});
    let k = 0; const counting = Object.assign(Object.create(null), probe.store, {apply: async j => { k++; return probe.store.apply(j); }}); await M.catchUp(counting, idOf(H(9))); total = k; }
  assert.ok(total >= 8, 'journal, payloads, records, pointer and the journal\'s end: ' + total);
  for (let k = 0; k < total; k++) {
    const {store, data} = await root(); const src = legacy(data, 9, {'cart.sav': 'CART-9', 'slot1.ccsstate': state(9, 'S1-9'), 'slot2.ccsstate': state(9, 'S2-9'), 'last-used.json': JSON.stringify({schema: 'ccs-last-used/1', rom_content_sha256: H(9), slot: 1})});
    const orig = snapshot(src), before = games(data);
    let err = null; try { await M.catchUp(cut(store, k), idOf(H(9))); } catch (e) { err = e; }
    assert.ok(err, 'stopped at change ' + k);
    const changed = JSON.stringify(games(data)) !== JSON.stringify(before);
    if (changed) assert.ok(!/Nothing was changed|nothing was changed/.test(err.ccsWhy || ''), `change ${k}: something was written, so it must not say nothing changed: ${err.ccsWhy}`);
    // reopened: the copy is finished (or done), the earlier files unchanged, the result the same as the uninterrupted one
    await M.catchUp(store, idOf(H(9))); const got = await summary(store, 9);
    assert.deepStrictEqual(got, want, 'after the stop at change ' + k);
    assert.deepStrictEqual(snapshot(src), orig, 'the earlier files are unchanged');
    const third = games(data); await M.catchUp(store, idOf(H(9))); assert.deepStrictEqual(games(data), third, 'opened once more: nothing more');
    // every other saved-games operation still reads the folder
    await M.exportBundle(store); await M.usage(store);
  }
});
test('an interrupted copy whose earlier files changed since is undone (only its own outputs) and planned again', async () => {
  const {store, data} = await root(); const a = H(10); legacy(data, 10, {'cart.sav': 'CART-A', 'slot1.ccsstate': state(10, 'S-A')});
  try { await M.catchUp(cut(store, 3), idOf(a)); } catch (e) {}
  fs.writeFileSync(path.join(data, 'saves', a, 'cart.sav'), 'CART-B');   // newer progress written meanwhile by another player
  await M.catchUp(store, idOf(a)); const s = await summary(store, 10);
  assert.deepStrictEqual(s.gens, [sha('CART-B')], 'only the current earlier save is copied (the unfinished copy of CART-A was undone)'); assert.strictEqual(s.active, sha('CART-B'));
  assert.strictEqual(s.slots.slot1.n, 1); assert.strictEqual(s.uncommitted, 0);
});
test('an interrupted copy whose own output was changed by something else is left alone and refused', async () => {
  const {store, data} = await root(); const a = H(11); legacy(data, 11, {'cart.sav': 'CART-A', 'slot1.ccsstate': state(11, 'S-A')});
  try { await M.catchUp(cut(store, 3), idOf(a)); } catch (e) {}
  const gdir = path.join(data, 'games', 'c-' + a, 'cart', 'c-' + a); const f = fs.readdirSync(gdir).find(x => /\.v000001\.sav$/.test(x)); assert.ok(f, 'the copy had written its cartridge payload');
  fs.writeFileSync(path.join(gdir, f), 'SOMETHING ELSE'); fs.writeFileSync(path.join(data, 'saves', a, 'cart.sav'), 'CART-B');
  const before = snapshot(data);
  await assert.rejects(M.catchUp(store, idOf(a)), e => /has changed since/.test(e.ccsWhy)); assert.deepStrictEqual(snapshot(data), before, 'nothing removed or copied');
});
test('the review fixture over the Python store (Classic Cart Studio\'s own data folder): refused, nothing written', {skip: !process.env.CCS_PYTHON}, async () => {
  const d = path.join(TMP, 'py' + (++n)); fs.mkdirSync(d, {recursive: true});
  const p = spawn(process.env.CCS_PYTHON, ['-I', '-B', path.join(__dirname, 'py_store_bridge.py'), path.join(__dirname, '..', '..', 'companion'), d], {stdio: ['pipe', 'pipe', 'inherit']});
  let buf = '', next = 0; const wait = new Map();
  p.stdout.on('data', c => { buf += c; let i; while ((i = buf.indexOf('\n')) >= 0) { const line = buf.slice(0, i); buf = buf.slice(i + 1); const r = JSON.parse(line); const w = wait.get(r.id); wait.delete(r.id); w(r); } });
  const call = req => new Promise((res, rej) => { const id = ++next; wait.set(id, r => r.ok ? res(r.value) : rej(Object.assign(new Error(r.why), {ccsWhy: r.why, code: r.code}))); p.stdin.write(JSON.stringify(Object.assign({id}, req)) + '\n'); });
  const store = {list: () => call({op: 'list'}), limits: () => call({op: 'limits'}), lockState: q => call({op: 'lockState', p: q}),
    get: async q => { const v = await call({op: 'get', p: q}); return v == null ? undefined : {path: q, bytes: new Uint8Array(Buffer.from(v, 'base64'))}; },
    apply: j => { const b = j.u8 || j.bytes; return call({op: 'apply', job: {op: j.op, p: j.p, to: j.to, bytes: b ? Buffer.from(b).toString('base64') : null}}); }};
  try {
    await M.bindRoot(store, LIB); legacy(d, 12, {'cart.sav': 'VALID-IDENTIFIED-CART', 'slot1.ccsstate': state(12, 'WRONG BUILD STATE', 13)});
    const before = snapshot(d); await assert.rejects(M.catchUp(store, idOf(H(12))), e => e.code === 'wrong-build');
    const after = snapshot(d); delete before['saves-writer.lock']; delete after['saves-writer.lock']; assert.deepStrictEqual(after, before);
  } finally { await new Promise(r => { p.on('close', r); p.stdin.end(); }); }
});
