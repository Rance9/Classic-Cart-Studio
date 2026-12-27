/* Sync Saves in Classic Cart Studio's library (ccs-saves.js consoleAdd, consoleKeep, cartState and the session's cart-sync.json), over the
 * real Windows host store (host/electron/save-store.js) in new temporary folders, and once over the real Python store (py_store_bridge.py).
 * A console's save becomes the save in use as a generation of its own whose bytes never change (the first different write continues in a
 * new generation, the same bytes write nothing, no room refuses); the synced start is pending only for its own generation and bytes and
 * goes once the game was started from it; a console save kept before a send is never the save in use; an export holds no synced start and
 * nothing local (made-up console, nickname, key and path markers planted in local-only data stay out), and a re-import has no synced save.
 * Made-up saves only. Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_console_sync.js    (CCS_PYTHON=<python.exe> for the Python store case; CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto'), {spawn} = require('child_process');
const M = require('../../rom-pipeline/studio/ccs-saves.js'), N = require('../host/electron/save-store.js');
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-sync-'));
const sha = b => crypto.createHash('sha256').update(b).digest('hex'), H = n => sha('sync build ' + n), B = s => new Uint8Array(Buffer.from(s));
const str = b => b && Buffer.from(b).toString();
const LIB = {kind: 'library', edition: 'ccs'}, idOf = s => ({content_sha256: s, build_content_sha256: s, cart_layout: null, title: 'G'});
const SYNC = 'ccs-player-sync/1', GEN = /^g[0-9]{6}$/;
let n = 0;
// every file under d with its SHA-256 (a native lock by its size only: a held one cannot be read)
function snapshot(d) { const out = {}; const walk = (x, rel) => { if (!fs.existsSync(x)) return; for (const name of fs.readdirSync(x).sort()) { const p = path.join(x, name), st = fs.lstatSync(p), r = rel ? rel + '/' + name : name;
  if (st.isDirectory()) walk(p, r); else out[r] = name === 'session.lock' ? 'lock ' + st.size : sha(fs.readFileSync(p)); } }; walk(d, ''); return out; }
function filesUnder(d) { const out = []; const walk = x => { for (const name of fs.readdirSync(x)) { const p = path.join(x, name); if (fs.lstatSync(p).isDirectory()) walk(p); else out.push(p); } }; walk(d); return out; }
function state(build, payload) { const p = Buffer.from(payload), h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', rom_content_sha256: build, core: 'fceumm', core_version: 'ac0d00a7', platform: 'windows-x86_64', size: p.length, crc32: M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0')}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }
// a new Windows host store, bound as the library unless asked not to
async function root({bind = true} = {}) {
  const top = path.join(TMP, 'r' + (++n)); fs.mkdirSync(top, {recursive: true});
  const r = N.gameRoots(top, 'sync-test'), store = N.createSaveStore(r.anchor, r.saveChain), data = path.join(r.saveRoot, 'data');
  if (bind) await M.bindRoot(store, LIB); return {store, data}; }
// the same store as the model sees it with room for only `spare` more files than it holds now
async function tight(store, spare) { const files = (await store.list()).length + spare;
  return {list: () => store.list(), get: p => store.get(p), apply: j => store.apply(j), limits: async () => ({files, bytes: M.STORE_LIMITS.bytes})}; }
// an earlier native player's saves for one game, as that player writes them
function legacy(data, a, cart, slots = {}) { const f = path.join(data, 'saves', a); fs.mkdirSync(f, {recursive: true}); fs.writeFileSync(path.join(f, 'cart.sav'), cart);
  for (const [s, b] of Object.entries(slots)) fs.writeFileSync(path.join(f, s + '.ccsstate'), b);
  fs.writeFileSync(path.join(f, 'game.json'), JSON.stringify({schema: 'ccs-save-game/1', rom_content_sha256: a, last_title: 'G', updated: '2026-11-01T00:00:00Z'})); }
const V = idn => `/data/saves/${idn.build_content_sha256}/`, markFile = (data, a) => path.join(data, 'games', 'c-' + a, 'cart', 'c-' + a, 'start.json');
const genFile = (data, a, g) => path.join(data, 'games', 'c-' + a, 'cart', 'c-' + a, g + '.json'), readJson = p => JSON.parse(fs.readFileSync(p, 'utf8'));
const open = async (store, idn) => (await M.session(store, idn)).view;
const put = (view, idn, name, bytes) => view.apply({op: 'put', p: V(idn) + name, u8: bytes});
async function cartOf(view, idn) { const f = await view.get(V(idn) + 'cart.sav'); return str(f && f.bytes); }
async function syncOf(view, idn) { const f = await view.get(V(idn) + 'cart-sync.json'); return f ? JSON.parse(str(f.bytes)) : null; }
const consumed = (view, idn, how) => put(view, idn, 'cart-sync.json', B(JSON.stringify({schema: SYNC, mode: 'store', consumed: how})));
const listed = async store => (await store.list()).map(f => f.path);
const active = async (store, idn) => (await M.cartState(store, idn)).active;
const guarded = (guard, pending = false, before = []) => ({schema: SYNC, mode: 'store', pending, before, guard});
// the save in use as the caller showed it: what consoleAdd is told to replace (exactly that save)
const pair = a => a ? {generation: a.generation, sha256: a.sha256, length: a.length} : null;

test('consoleAdd: added (the save in use kept), same, reused, refused when the save in use is not exactly the one shown, and full', async () => {
  const {store, data} = await root(), a = H('add'), idn = idOf(a);
  await put(await open(store, idn), idn, 'cart.sav', B('PC PROGRESS'));
  const pc = await active(store, idn); assert.strictEqual(pc.kind, 'new');
  const r = await M.consoleAdd(store, idn, B('CONSOLE ONE'), {expect: pair(pc)});
  assert.deepStrictEqual(r, {status: 'added', generation: r.generation, sha256: sha('CONSOLE ONE'), length: 11, previous: pc.generation}); assert.notStrictEqual(r.generation, pc.generation);
  let st = await M.cartState(store, idn);
  assert.deepStrictEqual(st.active, {generation: r.generation, sha256: sha('CONSOLE ONE'), length: 11, kind: 'console'});
  assert.deepStrictEqual(st.generations.find(g => g.generation === pc.generation), pc, 'the save that was in use stays kept as it was');
  assert.strictEqual(st.generations.length, 2); assert.deepStrictEqual(st.mark, {generation: r.generation, sha256: sha('CONSOLE ONE')});
  assert.strictEqual(await cartOf(await open(store, idn), idn), 'CONSOLE ONE', 'the game is given the console save');
  // the same bytes as the save in use: nothing changes
  const before = snapshot(data);
  assert.deepStrictEqual(await M.consoleAdd(store, idn, B('CONSOLE ONE'), {expect: pair(r)}), {status: 'same', generation: r.generation, sha256: sha('CONSOLE ONE'), length: 11, previous: null});
  assert.deepStrictEqual(snapshot(data), before);
  // compared against another save, against none, the right generation with other bytes or another length, a generation alone or nothing
  // valid: refused; no bytes, or too many: refused
  for (const expect of [pair(pc), null, undefined, 'g1', 'start.json', r.generation, {generation: r.generation, sha256: sha('CONSOLE TWO'), length: 11},
    {generation: r.generation, sha256: r.sha256, length: 12}, {generation: r.generation, sha256: r.sha256}, {generation: pc.generation, sha256: r.sha256, length: 11}])
    await assert.rejects(M.consoleAdd(store, idn, B('CONSOLE TWO'), {expect}), e => e instanceof M.SaveError && e.code === 'changed', JSON.stringify(expect));
  await assert.rejects(M.consoleAdd(store, idn, B('CONSOLE TWO')), e => e.code === 'changed');
  for (const bad of [B(''), null, new Uint8Array(M.LIMITS.cart + 1)]) await assert.rejects(M.consoleAdd(store, idn, bad, {expect: pair(r)}), e => e.code === 'bounds');
  assert.deepStrictEqual(snapshot(data), before, 'nothing changed by a refusal');
  // played on (a new generation continues from it), then the same console bytes come again: the kept console save is used again
  await put(await open(store, idn), idn, 'cart.sav', B('PLAYED ON'));
  const cont = await active(store, idn); assert.strictEqual(cont.kind, 'continued'); assert.strictEqual((await M.cartState(store, idn)).mark, null);
  // played on again after it was shown: the same generation with other bytes. An answer about the save shown never replaces it
  await put(await open(store, idn), idn, 'cart.sav', B('PLAYED ON MORE'));
  const more = await active(store, idn); assert.strictEqual(more.generation, cont.generation, 'the same generation'); assert.strictEqual(more.sha256, sha('PLAYED ON MORE'));
  const moved = snapshot(data);
  await assert.rejects(M.consoleAdd(store, idn, B('CONSOLE ONE'), {expect: pair(cont)}), e => e.code === 'changed', 'the save shown was played on since');
  assert.deepStrictEqual(snapshot(data), moved, 'nothing changed: the newer progress stays in use'); assert.deepStrictEqual(await active(store, idn), more);
  // the save in use as it is now: the kept console save is used again
  assert.deepStrictEqual(await M.consoleAdd(store, idn, B('CONSOLE ONE'), {expect: pair(more)}), {status: 'reused', generation: r.generation, sha256: sha('CONSOLE ONE'), length: 11, previous: cont.generation});
  st = await M.cartState(store, idn); assert.strictEqual(st.active.generation, r.generation); assert.strictEqual(st.generations.length, 3, 'not kept twice');
  assert.deepStrictEqual(st.mark, {generation: r.generation, sha256: sha('CONSOLE ONE')});
  // no room for the new generation, its record and the pointer with the reserve kept free: refused, nothing changed; with exactly it: added
  const full = snapshot(data);
  await assert.rejects(M.consoleAdd(await tight(store, 5), idn, B('CONSOLE THREE'), {expect: pair(r)}), e => e.code === 'full');
  assert.deepStrictEqual(snapshot(data), full);
  assert.strictEqual((await M.consoleAdd(await tight(store, 6), idn, B('CONSOLE THREE'), {expect: pair(r)})).status, 'added');
});

test('a library folder not opened yet: cartState says so and writes nothing; consoleAdd opens it as a game open does first', async () => {
  const {store, data} = await root({bind: false}), a = H('unopened'), idn = idOf(a);
  legacy(data, a, 'EARLIER'); const before = snapshot(data);
  await assert.rejects(M.cartState(store, idn), e => e.code === 'unbound'); assert.deepStrictEqual(snapshot(data), before);
  // compared against no save, but the earlier save is the save in use once the folder is opened: refused, the earlier save kept
  await assert.rejects(M.consoleAdd(store, idn, B('CONSOLE'), {expect: null}), e => e.code === 'changed');
  const st = await M.cartState(store, idn); assert.strictEqual(st.active.kind, 'migration'); assert.strictEqual(st.generations.length, 1); assert.strictEqual(st.mark, null);
  assert.strictEqual((await M.consoleAdd(store, idn, B('CONSOLE'), {expect: pair(st.active)})).status, 'added');
  // a folder with no earlier saves: the console save is the game's first
  const e = await root({bind: false}), b = H('first'), f = await M.consoleAdd(e.store, idOf(b), B('FIRST'), {expect: null});
  assert.deepStrictEqual(f, {status: 'added', generation: (await active(e.store, idOf(b))).generation, sha256: sha('FIRST'), length: 5, previous: null});
});

test('the synced start is pending only while its own generation is in use with its bytes, and goes when it is not', async () => {
  const {store, data} = await root(), a = H('mark'), idn = idOf(a);
  await put(await open(store, idn), idn, 'cart.sav', B('PC'));
  const pa = await active(store, idn), pc = pa.generation, r = await M.consoleAdd(store, idn, B('CONSOLE'), {expect: pair(pa)});
  assert.ok(fs.existsSync(markFile(data, a))); assert.strictEqual((await syncOf(await open(store, idn), idn)).pending, true);
  // another save chosen in Saved Progress: not pending, and the synced start goes
  await M.useCart(store, idn, pc); assert.ok(!fs.existsSync(markFile(data, a))); assert.strictEqual((await M.cartState(store, idn)).mark, null);
  assert.strictEqual(await syncOf(await open(store, idn), idn), null, 'an ordinary save in use: no cart-sync.json');
  // the synced one chosen again (Play From This Save): kept apart as before, never pending again
  await M.useCart(store, idn, r.generation);
  assert.deepStrictEqual(await syncOf(await open(store, idn), idn), guarded('room')); assert.strictEqual((await M.cartState(store, idn)).mark, null);
  // made by hand with other bytes, naming another generation, or unreadable: never pending, and gone once the game opens
  const hand = o => JSON.stringify(Object.assign({schema: 'ccs-cart-start/1', generation: r.generation, sha256: sha('CONSOLE'), length: 7, build: a, slots: {}, armed: '2026-12-01T00:00:00Z'}, o));
  for (const body of [hand({sha256: sha('OTHER BYTES')}), hand({length: 8}), hand({generation: pc, sha256: sha('PC'), length: 2}), hand({schema: 'other'}), '{not json']) {
    fs.writeFileSync(markFile(data, a), body); const before = snapshot(data);
    assert.strictEqual((await M.cartState(store, idn)).mark, null, body); assert.deepStrictEqual(snapshot(data), before, 'cartState writes nothing');
    assert.strictEqual((await syncOf(await open(store, idn), idn)).pending, false); assert.ok(!fs.existsSync(markFile(data, a)), 'gone: ' + body); }
  // its own generation with its bytes: pending
  fs.writeFileSync(markFile(data, a), hand({}));
  assert.deepStrictEqual((await M.cartState(store, idn)).mark, {generation: r.generation, sha256: sha('CONSOLE')}); assert.strictEqual((await syncOf(await open(store, idn), idn)).pending, true);
});

test('cart-sync.json is in the session only when needed: pending with the slots from before, then the guard alone', async () => {
  const {store} = await root(), a = H('view'), idn = idOf(a), names = async v => (await v.all()).map(f => f.path);
  let v = await open(store, idn); await put(v, idn, 'cart.sav', B('PC')); await put(v, idn, 'slot1.ccsstate', state(a, 'ONE')); await put(v, idn, 'slot2.ccsstate', state(a, 'TWO'));
  assert.ok(!(await names(v)).includes(V(idn) + 'cart-sync.json')); assert.strictEqual(await syncOf(v, idn), null, 'an ordinary game: none');
  await M.consoleAdd(store, idn, B('CONSOLE'), {expect: pair(await active(store, idn))});
  v = await open(store, idn); assert.ok((await names(v)).includes(V(idn) + 'cart-sync.json'));
  assert.deepStrictEqual(await syncOf(v, idn), guarded('room', true, ['slot1', 'slot2']));
  // a slot saved since, a slot new since, a slot emptied: only a slot still holding its earlier state is from before
  await put(v, idn, 'slot2.ccsstate', state(a, 'TWO AFTER')); await put(v, idn, 'slot3.ccsstate', state(a, 'THREE AFTER'));
  assert.deepStrictEqual((await syncOf(v, idn)).before, ['slot1']);
  await v.apply({op: 'del', p: V(idn) + 'slot1.ccsstate'}); assert.deepStrictEqual((await syncOf(v, idn)).before, []);
  await consumed(v, idn, 'start'); assert.deepStrictEqual(await syncOf(v, idn), guarded('room'), 'started from it: the guard alone');
  assert.ok(!(await listed(store)).some(p => p.endsWith('cart-sync.json')), 'never a file of the store');
});

test('the first different write continues in a new generation; the same bytes and later launches write nothing', async () => {
  const {store, data} = await root(), a = H('fork'), idn = idOf(a);
  const r = await M.consoleAdd(store, idn, B('CONSOLE'), {expect: null}); assert.strictEqual(r.previous, null);
  const synced = readJson(genFile(data, a, r.generation)), syncedBytes = fs.readFileSync(path.join(path.dirname(genFile(data, a, r.generation)), synced.file));
  // two launches that write the save back as it came: nothing changes, the synced start stays
  const before = snapshot(data);
  for (let i = 0; i < 2; i++) { const v = await open(store, idn); assert.strictEqual(await cartOf(v, idn), 'CONSOLE'); await put(v, idn, 'cart.sav', B('CONSOLE')); }
  assert.deepStrictEqual(snapshot(data), before, 'no new generation, no write');
  // the first different write
  const v = await open(store, idn); await put(v, idn, 'cart.sav', B('LEVEL 2'));
  const now = await active(store, idn); assert.notStrictEqual(now.generation, r.generation);
  assert.deepStrictEqual(now, {generation: now.generation, sha256: sha('LEVEL 2'), length: 7, kind: 'continued'});
  assert.deepStrictEqual(readJson(genFile(data, a, now.generation)).source, {kind: 'continued', from: r.generation});
  assert.deepStrictEqual(readJson(genFile(data, a, r.generation)), synced, 'the synced generation is untouched');
  assert.deepStrictEqual(fs.readFileSync(path.join(path.dirname(genFile(data, a, r.generation)), synced.file)), syncedBytes);
  assert.ok(!fs.existsSync(markFile(data, a)), 'the synced start went with it');
  // the session goes on in the new generation (its next version, no third generation), and so does the next launch
  await put(v, idn, 'cart.sav', B('LEVEL 3')); const v2 = await open(store, idn); assert.strictEqual(await cartOf(v2, idn), 'LEVEL 3'); await put(v2, idn, 'cart.sav', B('LEVEL 4'));
  const st = await M.cartState(store, idn); assert.strictEqual(st.generations.length, 2); assert.deepStrictEqual(st.active, Object.assign({}, now, {sha256: sha('LEVEL 4')}));
  assert.strictEqual(await syncOf(v2, idn), null, 'nothing to say once the save in use is not a synced one');
});

test('no room to keep the synced save apart: the guard says full, a different write is refused and the synced save stays as it came', async () => {
  const {store, data} = await root(), a = H('full'), idn = idOf(a);
  const r = await M.consoleAdd(store, idn, B('CONSOLE'), {expect: null});
  assert.deepStrictEqual(await syncOf(await open(await tight(store, 6), idn), idn), guarded('room', true));
  const t = await tight(store, 5), v = await open(t, idn);
  assert.deepStrictEqual(await syncOf(v, idn), guarded('full', true));
  const before = snapshot(data);
  await assert.rejects(put(v, idn, 'cart.sav', B('NEWER')), e => e.code === 'full');
  await put(v, idn, 'cart.sav', B('CONSOLE'));   // the same bytes: nothing to keep apart
  assert.deepStrictEqual(snapshot(data), before, 'the synced save and its records as they were');
  assert.deepStrictEqual(await active(store, idn), {generation: r.generation, sha256: sha('CONSOLE'), length: 7, kind: 'console'});
  await consumed(v, idn, 'start'); assert.strictEqual((await syncOf(v, idn)).pending, false);
  assert.deepStrictEqual(await syncOf(await open(await tight(store, 5), idn), idn), guarded('full'), 'started from it, still guarded');
});

test('the record that the game was started from the synced save, or that a slot was loaded, clears it; nothing else is taken at that name', async () => {
  const {store, data} = await root(), a = H('consume'), idn = idOf(a), p = V(idn) + 'cart-sync.json';
  await M.consoleAdd(store, idn, B('CONSOLE'), {expect: null}); let v = await open(store, idn);
  const before = snapshot(data);
  for (const j of [{op: 'put', p, u8: B(JSON.stringify({schema: SYNC, mode: 'store', consumed: 'title'}))}, {op: 'put', p, u8: B(JSON.stringify({schema: 'other', consumed: 'start'}))},
    {op: 'put', p, u8: B('not json')}, {op: 'put', p, u8: B(JSON.stringify(guarded('none')))}, {op: 'del', p}, {op: 'move', p, to: V(idn) + 'cart.sav'}])
    await assert.rejects(v.apply(j), e => e.code === 'name', JSON.stringify(j).slice(0, 90));
  assert.deepStrictEqual(snapshot(data), before, 'nothing changed'); assert.strictEqual((await syncOf(v, idn)).pending, true);
  assert.strictEqual(await consumed(v, idn, 'start'), true); assert.ok(!fs.existsSync(markFile(data, a))); assert.strictEqual((await M.cartState(store, idn)).mark, null);
  assert.deepStrictEqual(await syncOf(v, idn), guarded('room'), 'the guard stays: the save is still a synced one');
  assert.strictEqual(await consumed(v, idn, 'start'), true, 'a second record changes nothing');
  // a slot loaded while pending: the same
  await M.consoleAdd(store, idn, B('CONSOLE 2'), {expect: pair(await active(store, idn))});
  v = await open(store, idn); assert.strictEqual((await syncOf(v, idn)).pending, true);
  await consumed(v, idn, 'slot'); assert.ok(!fs.existsSync(markFile(data, a))); assert.strictEqual((await syncOf(v, idn)).pending, false);
  assert.ok(!(await listed(store)).some(q => q.endsWith('cart-sync.json')), 'never kept as a file');
});

test('Play From This Save of a synced save: kept apart the same way, never pending again', async () => {
  const {store, data} = await root(), a = H('again'), idn = idOf(a);
  const r = await M.consoleAdd(store, idn, B('CONSOLE'), {expect: null}); await put(await open(store, idn), idn, 'cart.sav', B('ON'));
  const on = (await active(store, idn)).generation;
  await M.useCart(store, idn, r.generation); const v = await open(store, idn);
  assert.strictEqual(await cartOf(v, idn), 'CONSOLE'); assert.deepStrictEqual(await syncOf(v, idn), guarded('room'));
  assert.strictEqual((await M.cartState(store, idn)).mark, null); assert.ok(!fs.existsSync(markFile(data, a)));
  const before = snapshot(data); await put(v, idn, 'cart.sav', B('CONSOLE')); assert.deepStrictEqual(snapshot(data), before, 'the same bytes: nothing');
  await put(v, idn, 'cart.sav', B('ANOTHER WAY')); const st = await M.cartState(store, idn);
  assert.ok(![r.generation, on].includes(st.active.generation)); assert.strictEqual(st.active.kind, 'continued'); assert.strictEqual(st.generations.length, 3);
  assert.deepStrictEqual(readJson(genFile(data, a, st.active.generation)).source, {kind: 'continued', from: r.generation});
  assert.strictEqual(st.generations.find(g => g.generation === r.generation).sha256, sha('CONSOLE'), 'the synced save as it came');
  // chosen again with no room left to keep it apart: guarded the same way
  await M.useCart(store, idn, r.generation); const t = await open(await tight(store, 5), idn);
  assert.deepStrictEqual(await syncOf(t, idn), guarded('full')); await assert.rejects(put(t, idn, 'cart.sav', B('NO ROOM')), e => e.code === 'full');
});

test('consoleKeep: the console save kept before a send, listed and never the save in use; kept once; no room refuses', async () => {
  const {store, data} = await root(), a = H('keep'), idn = idOf(a);
  await put(await open(store, idn), idn, 'cart.sav', B('PC'));
  const pc = await active(store, idn), k = await M.consoleKeep(store, idn, B('ON THE CONSOLE'));
  assert.deepStrictEqual(k, {generation: k.generation, sha256: sha('ON THE CONSOLE'), length: 14, status: 'added'}); assert.notStrictEqual(k.generation, pc.generation);
  const st = await M.cartState(store, idn); assert.deepStrictEqual(st.active, pc, 'the save in use stays'); assert.strictEqual(st.mark, null);
  assert.deepStrictEqual(st.generations.find(g => g.generation === k.generation), {generation: k.generation, sha256: sha('ON THE CONSOLE'), length: 14, kind: 'console-kept'});
  assert.ok(!fs.existsSync(markFile(data, a))); const v = await open(store, idn); assert.strictEqual(await cartOf(v, idn), 'PC'); assert.strictEqual(await syncOf(v, idn), null);
  const before = snapshot(data);
  assert.deepStrictEqual(await M.consoleKeep(store, idn, B('ON THE CONSOLE')), Object.assign({}, k, {status: 'reused'})); assert.deepStrictEqual(snapshot(data), before);
  await assert.rejects(M.consoleKeep(await tight(store, 5), idn, B('ANOTHER')), e => e.code === 'full'); assert.deepStrictEqual(snapshot(data), before);
  assert.strictEqual((await M.consoleKeep(await tight(store, 6), idn, B('ANOTHER'))).status, 'added');
  await assert.rejects(M.consoleKeep(store, idn, B('')), e => e.code === 'bounds');
  // chosen later in Saved Progress: kept apart like a synced save, not pending
  await M.useCart(store, idn, k.generation); assert.deepStrictEqual(await syncOf(await open(store, idn), idn), guarded('room'));
});

// nothing local in an export: no marker, no path, no synced start or player note, no journal or receipt, no key-like value (each 64-hex
// value is the game's content or the SHA-256 of a file the export holds); sources in their portable form. Returns the manifest
async function exportClean(bytes, game, marks) {
  const raw = Buffer.from(bytes).toString('latin1'), members = await M.zipRead(bytes);
  for (const x of marks) assert.ok(!raw.includes(x), 'exported: ' + x);
  for (const x of ['/data/', 'start.json', 'ccs-cart-start', 'cart-sync', SYNC, '"journal"', '"receipt"']) assert.ok(!raw.includes(x), 'exported: ' + x);
  assert.ok(!/[A-Za-z]:[\\/]/.test(raw), 'no computer path');
  const m = JSON.parse(Buffer.from(members.get('ccs-game-saves.json')).toString()), known = new Set([game]);
  for (const [name, b] of members) if (name !== 'ccs-game-saves.json') known.add(sha(b));
  for (const h of JSON.stringify(m).match(/[0-9a-f]{64}/g) || []) assert.ok(known.has(h), 'a 64-hex value that is no content: ' + h);
  const portable = s => { if (!s || typeof s !== 'object') return;
    if (s.kind === 'console' || s.kind === 'console-kept') assert.deepStrictEqual(s, {kind: s.kind});
    if (s.kind === 'continued') { assert.deepStrictEqual(Object.keys(s).sort(), ['from', 'kind']); assert.match(s.from, GEN); }
    assert.ok(!('journal' in s) && !('receipt' in s)); if (s.kind === 'migration') assert.ok(!('from' in s), 'no path it came from'); portable(s.from_source); };
  for (const g of m.games) { for (const f of g.families) for (const x of f.generations) portable(x.source);
    for (const b of g.builds) for (const sl of b.slots) for (const x of sl.generations) portable(x.source); }
  return m; }
const kindsOf = m => [...new Set(m.games.flatMap(g => g.families.flatMap(f => f.generations.map(x => x.source && x.source.kind))))].sort();
const uuidsIn = d => fs.existsSync(d) ? fs.readdirSync(d).map(x => (x.match(/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/) || [])[0]).filter(Boolean) : [];

test('an export holds no synced start and nothing local, console sources by kind only; a re-import has no synced save and no synced start', async () => {
  const DEVICE = 'FAKE-DEVICE-7c41e2', NICK = 'Nickname-Cobalt-Lantern-58', PLACE = 'D:\\Consoles\\fake-owner-93d0\\den', KEY = 'c0ffee5e'.repeat(4), KEYSHA = sha(KEY);
  const marks = [DEVICE, NICK, 'fake-owner-93d0', KEY, KEYSHA];
  const {store, data} = await root({bind: false}), a = H('privacy');
  // a game first played with the earlier native player (adopted here: its records say where that save was copied from)
  legacy(data, a, 'EARLIER', {slot1: state(a, 'EARLIER STATE')}); await M.openLibraryGame(store, idOf(a));
  const pc = await active(store, idOf(a)); assert.strictEqual(pc.kind, 'migration');
  // the caller's local details of a console, in fields that are not the game's identity, and in the options
  const local = Object.assign(idOf(a), {console: DEVICE, console_key: KEY, console_key_sha256: KEYSHA, nickname: NICK, folder: PLACE});
  await M.consoleAdd(store, local, B('FROM THE CONSOLE'), {expect: pair(pc), console: DEVICE, nickname: NICK, folder: PLACE});
  let v = await open(store, local); await put(v, local, 'slot2.ccsstate', state(a, 'A STATE')); await consumed(v, local, 'start'); await put(v, local, 'cart.sav', B('PLAYED ON FROM IT'));
  await M.consoleKeep(store, local, B('THE CONSOLE BEFORE A SEND'));
  const r2 = await M.consoleAdd(store, local, B('FROM THE CONSOLE AGAIN'), {expect: pair(await active(store, local)), nickname: NICK});
  for (const f of filesUnder(data)) { const t = fs.readFileSync(f).toString('latin1'); for (const x of marks) assert.ok(!t.includes(x), 'kept: ' + x + ' in ' + path.basename(f)); }
  // local-only data beside the saves: the synced start with a console's details added (still pending)
  const mf = markFile(data, a); fs.writeFileSync(mf, JSON.stringify(Object.assign(readJson(mf), {console: DEVICE, console_key_sha256: KEYSHA, nickname: NICK, folder: PLACE})));
  assert.deepStrictEqual((await M.cartState(store, local)).mark, {generation: r2.generation, sha256: sha('FROM THE CONSOLE AGAIN')});
  const ex = await M.exportBundle(store), m = await exportClean(ex.bytes, a, marks.concat(uuidsIn(path.join(data, 'journal'))));
  assert.deepStrictEqual(kindsOf(m), ['console', 'console-kept', 'continued', 'migration'], 'all of it went');
  const gens = m.games[0].families[0].generations.length; assert.strictEqual(gens, 5);
  // into another computer's library: the saves and their history work there; nothing is a synced save, nothing is pending
  const t = await root(), idn = idOf(a);
  await M.importBundle(t.store, ex.bytes, {accept: g => g.content_sha256 === a ? idn : null});
  const st = await M.cartState(t.store, idn); assert.strictEqual(st.mark, null); assert.strictEqual(st.generations.length, gens);
  assert.deepStrictEqual([...new Set(st.generations.map(g => g.kind))], ['import-v2']); assert.strictEqual(st.active.sha256, sha('FROM THE CONSOLE AGAIN'));
  assert.ok(!filesUnder(t.data).some(f => path.basename(f) === 'start.json'), 'no synced start');
  const tv = await open(t.store, idn); assert.strictEqual(await syncOf(tv, idn), null); assert.strictEqual(await cartOf(tv, idn), 'FROM THE CONSOLE AGAIN');
  assert.strictEqual(str((await tv.get(V(idn) + 'slot2.ccsstate')).bytes.slice(-7)), 'A STATE'); assert.ok(await tv.get(V(idn) + 'slot1.ccsstate'));
  await put(tv, idn, 'cart.sav', B('PLAYED THERE')); assert.strictEqual((await active(t.store, idn)).generation, st.active.generation, 'an ordinary save there: written in place');
  // exported again from there: still nothing local, and the import's own receipt does not go either
  const m2 = await exportClean((await M.exportBundle(t.store)).bytes, a, marks.concat(uuidsIn(path.join(t.data, 'journal'))));
  assert.deepStrictEqual(kindsOf(m2), ['import-v2']);
  assert.deepStrictEqual([...new Set(m2.games[0].families[0].generations.map(x => x.source.from_source && x.source.from_source.kind))].sort(), ['console', 'console-kept', 'continued', 'migration']);
});

// the real Python store through the test-only bridge, and a program holding a native lock as the native player does (no sharing)
function bridge(d) {
  const p = spawn(process.env.CCS_PYTHON, ['-I', '-B', path.join(__dirname, 'py_store_bridge.py'), path.join(__dirname, '..', '..', 'companion'), d], {stdio: ['pipe', 'pipe', 'inherit']});
  let buf = '', next = 0; const wait = new Map();
  p.stdout.on('data', c => { buf += c; let i; while ((i = buf.indexOf('\n')) >= 0) { const line = buf.slice(0, i); buf = buf.slice(i + 1); const r = JSON.parse(line); const w = wait.get(r.id); wait.delete(r.id); w(r); } });
  const call = req => new Promise((res, rej) => { const id = ++next; wait.set(id, r => r.ok ? res(r.value) : rej(Object.assign(new Error(r.why), {ccsWhy: r.why, code: r.code}))); p.stdin.write(JSON.stringify(Object.assign({id}, req)) + '\n'); });
  return {store: {list: () => call({op: 'list'}), limits: () => call({op: 'limits'}), lockState: q => call({op: 'lockState', p: q}),
      get: async q => { const v = await call({op: 'get', p: q}); return v == null ? undefined : {path: q, bytes: new Uint8Array(Buffer.from(v, 'base64'))}; },
      apply: j => { const b = j.u8 || j.bytes; return call({op: 'apply', job: {op: j.op, p: j.p, to: j.to, bytes: b ? Buffer.from(b).toString('base64') : null}}); }},
    close: () => new Promise(r => { p.on('close', r); p.stdin.end(); })}; }
function holder(p) { return new Promise(res => { const c = spawn(process.env.CCS_PYTHON, ['-I', '-B', '-c', `import ctypes,ctypes.wintypes as w,sys,time
k=ctypes.WinDLL('kernel32',use_last_error=True);k.CreateFileW.restype=w.HANDLE;k.CreateFileW.argtypes=[w.LPCWSTR,w.DWORD,w.DWORD,w.LPVOID,w.DWORD,w.DWORD,w.HANDLE]
h=k.CreateFileW(sys.argv[1],0x40000000,0,None,4,0x80,None);print('refused' if h in (None,w.HANDLE(-1).value) else 'held',flush=True);sys.stdin.read()`, p], {stdio: ['pipe', 'pipe', 'inherit']});
  c.stdout.once('data', d => res({got: String(d).trim(), end: () => new Promise(r => { c.on('close', r); c.stdin.end(); })})); }); }

test('over the Python store (Classic Cart Studio\'s data folder): the synced start is kept and consumed; a native player still running refuses all three', {skip: !process.env.CCS_PYTHON}, async () => {
  const d = path.join(TMP, 'py' + (++n)); fs.mkdirSync(d, {recursive: true}); fs.writeFileSync(path.join(d, 'library.json'), '{}');
  const a = H('python'), idn = idOf(a), b = bridge(d);
  try {
    assert.strictEqual((await M.consoleAdd(b.store, idn, B('PY CONSOLE'), {expect: null})).status, 'added'); assert.ok(fs.existsSync(markFile(d, a)), 'the store keeps the synced start');
    const v = await open(b.store, idn); assert.deepStrictEqual(await syncOf(v, idn), guarded('room', true));
    await consumed(v, idn, 'start'); assert.ok(!fs.existsSync(markFile(d, a)));
    await put(v, idn, 'cart.sav', B('PY CONTINUED')); const act = await active(b.store, idn); assert.strictEqual(act.kind, 'continued');
    const lock = path.join(d, 'saves', a, 'session.lock'); fs.mkdirSync(path.dirname(lock), {recursive: true}); fs.writeFileSync(lock, '');
    const h = await holder(lock); assert.strictEqual(h.got, 'held');
    try { const before = snapshot(d);
      await assert.rejects(M.consoleAdd(b.store, idn, B('PY CONSOLE 2'), {expect: pair(act)}), e => e.code === 'busy');
      await assert.rejects(M.consoleKeep(b.store, idn, B('PY KEPT')), e => e.code === 'busy');
      await assert.rejects(M.cartState(b.store, idn), e => e.code === 'busy');
      assert.deepStrictEqual(snapshot(d), before, 'nothing changed');
    } finally { await h.end(); }
    // the program gone: its lock is abandoned (the store holds it now) and the operations go on
    assert.strictEqual((await M.consoleKeep(b.store, idn, B('PY KEPT'))).status, 'added');
    assert.strictEqual((await M.consoleAdd(b.store, idn, B('PY CONSOLE 2'), {expect: pair(act)})).status, 'added');
  } finally { await b.close(); }
});
