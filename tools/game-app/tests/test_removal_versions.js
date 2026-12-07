/* Removing kept saves of ANOTHER version of the same game (ccs-saves.js removeCart / removeHeld with {family}, removeState with {build}),
 * over the Windows host's real store (save-store.js) and once over Classic Cart Studio's (ccs_save_store.py through py_store_bridge.py), in
 * new temporary folders, made-up saves only. A game's root holds an earlier version (build A, save family F1) and the running version (build
 * B, family F2); both builds have a Slot 1 state with the SAME state ID and other bytes. Exactly the selected entry of the selected build or
 * family goes; the running version's saves, the save in use, another game and the earlier version's other saves stay byte-identical; the
 * running version can never play from the other version's saves; interruptions, wrong targets and a nearly full store are covered.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_removal_versions.js    (CCS_PYTHON=<python.exe> for the Python store case; CCS_TEST_TMP=<scratch>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto'), {spawn} = require('child_process');
const M = require('../../rom-pipeline/studio/ccs-saves.js'), N = require('../host/electron/save-store.js');
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-removal-versions-'));
const sha = b => crypto.createHash('sha256').update(Buffer.from(b)).digest('hex'), B = s => new Uint8Array(Buffer.from(s)), H = s => sha('versions ' + s);
const GAME = {game_id: '0d6a1f4e-2b7c-4c1d-9e8f-123456789abc', region: 'na', storage_key: 'test-game', title: 'Test Game'};
const F1 = '7f3e2d1c-0b9a-4876-a543-210fedcba987', F2 = '1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d';
const OLD = Object.assign({}, GAME, {save_family: F1, build_content_sha256: H('A'), cart_layout: 1, reads_cart_layouts: [1]});
const NEW = Object.assign({}, GAME, {save_family: F2, build_content_sha256: H('B'), cart_layout: 2, reads_cart_layouts: [2]});
const OTHER = {game_id: '5b1e2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c5d', region: 'eu', storage_key: 'test-game-eu', title: 'Other', save_family: '9a8b7c6d-5e4f-4321-8a9b-0c1d2e3f4a5b', build_content_sha256: H('E'), cart_layout: 1, reads_cart_layouts: [1]};
const ROOT = {kind: 'game', edition: 'local', game: {game_id: GAME.game_id, region: GAME.region, storage_key: GAME.storage_key}};
let n = 0;
function state(build, text) { const p = Buffer.from(text), h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', rom_content_sha256: build, core: 'fceumm', core_version: 'fixture', platform: 'web-wasm32', size: p.length, crc32: M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0')}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }
function nodeRoot(limits) { const top = path.join(TMP, 'r' + (++n)); fs.mkdirSync(top); const r = N.gameRoots(top, 'versions');
  return {store: N.createSaveStore(r.anchor, r.saveChain, limits ? {limits} : {}), data: path.join(r.saveRoot, 'data')}; }
function snap(d, under) { const out = {}; const walk = (x, rel) => { if (!fs.existsSync(x)) return; for (const nm of fs.readdirSync(x).sort()) { const p = path.join(x, nm), r = rel ? rel + '/' + nm : nm;
  if (fs.lstatSync(p).isDirectory()) walk(p, r); else out[r] = sha(fs.readFileSync(p)); } }; walk(path.join(d, ...under), ''); return out; }
const use = async st => { const l = await st.list(); return {files: l.length, bytes: l.reduce((a, f) => a + f.size, 0)}; };
async function play(store, id, files) { const v = (await M.session(store, id)).view; for (const [name, bytes] of files) await v.apply({op: 'put', p: `/data/saves/${id.build_content_sha256}/${name}`, u8: bytes}); return v; }
// the earlier version played first (its cartridge save, a second generation of it kept beside, Slot 1 twice), then the running version (its
// own family: its cartridge save, Slot 1 twice); both Slot 1 records name states s000001 and s000002 with other bytes
async function scene(store) {
  await M.bindRoot(store, ROOT);
  await play(store, OLD, [['cart.sav', B('OLD-CART')], ['slot1.ccsstate', state(OLD.build_content_sha256, 'OLD-STATE-1')], ['slot1.ccsstate', state(OLD.build_content_sha256, 'OLD-STATE-2')]]);
  await play(store, NEW, [['cart.sav', B('NEW-CART')], ['slot1.ccsstate', state(NEW.build_content_sha256, 'NEW-STATE-1')], ['slot1.ccsstate', state(NEW.build_content_sha256, 'NEW-STATE-2')]]);
  const d = await M.describe(store), g = d.games[GAME.game_id];
  return {g, oldSlot: g.builds[OLD.build_content_sha256].slots.slot1, newSlot: g.builds[NEW.build_content_sha256].slots.slot1, oldFam: g.families[F1], newFam: g.families[F2]}; }
const gameDir = data => ['games', GAME.game_id];
const sub = (data, ...p) => snap(data, ['games', GAME.game_id, ...p]);
async function readable(store) { const d = await M.describe(store);
  for (const g of Object.values(d.games)) { for (const f of Object.values(g.families)) { if (f.active) assert.ok(f.generations[f.active]); for (const x of Object.values(f.generations)) assert.ok(x.ok); }
    for (const b of Object.values(g.builds)) for (const sl of Object.values(b.slots)) { if (sl.active) assert.ok(sl.generations.some(x => x.state === sl.active)); for (const x of sl.generations) assert.ok(x.ok); } }
  await M.exportBundle(store); return d; }
async function runningSees(store) { const v = (await M.session(store, NEW)).view, V = `/data/saves/${NEW.build_content_sha256}/`;
  const c = await v.get(V + 'cart.sav'), s1 = await v.get(V + 'slot1.ccsstate'); return {cart: c && Buffer.from(c.bytes).toString(), slot1: s1 && sha(s1.bytes)}; }

test('the two builds share state IDs with other bytes; removing the earlier build\'s entry removes only that one', async () => {
  const R = nodeRoot(); const sc = await scene(R.store);
  assert.deepStrictEqual(sc.oldSlot.generations.map(x => x.state), sc.newSlot.generations.map(x => x.state), 'the same state IDs in both builds');
  assert.notStrictEqual(sc.oldSlot.generations[0].sha256, sc.newSlot.generations[0].sha256, 'with other bytes');
  const newBuild = sub(R.data, 'builds', NEW.build_content_sha256), fams = sub(R.data, 'cart'), seen = await runningSees(R.store), u0 = await use(R.store);
  const r = await M.removeState(R.store, NEW, 'slot1', sc.oldSlot.generations[0].state, {build: OLD.build_content_sha256});
  assert.strictEqual(r.build, OLD.build_content_sha256); assert.strictEqual(r.current, false); assert.strictEqual(r.emptied, false);
  const d = await readable(R.store), g = d.games[GAME.game_id];
  assert.deepStrictEqual(g.builds[OLD.build_content_sha256].slots.slot1.generations.map(x => x.state), [sc.oldSlot.generations[1].state], 'only the selected entry is gone');
  assert.deepStrictEqual(sub(R.data, 'builds', NEW.build_content_sha256), newBuild, 'the running build is byte-identical');
  assert.deepStrictEqual(sub(R.data, 'cart'), fams, 'every cartridge save is byte-identical');
  assert.deepStrictEqual(await runningSees(R.store), seen, 'the running version sees exactly what it saw');
  const u1 = await use(R.store); assert.ok(u1.files < u0.files && u1.bytes < u0.bytes, 'its room comes back');
});
test('the earlier build\'s state in its slot goes only with that slot emptied; the running build\'s slot is untouched', async () => {
  const R = nodeRoot(); const sc = await scene(R.store); const before = snap(R.data, gameDir());
  await assert.rejects(M.removeState(R.store, NEW, 'slot1', sc.oldSlot.active, {build: OLD.build_content_sha256}), e => e.code === 'in-use' && /Nothing was changed/.test(e.ccsWhy));
  assert.deepStrictEqual(snap(R.data, gameDir()), before, 'refused: nothing changed');
  const newBuild = sub(R.data, 'builds', NEW.build_content_sha256), seen = await runningSees(R.store);
  const r = await M.removeState(R.store, NEW, 'slot1', sc.oldSlot.active, {build: OLD.build_content_sha256, emptySlot: true});
  assert.strictEqual(r.emptied, true); assert.strictEqual(r.current, false, 'not the running build: the game player is not told to read its slot again');
  const g = (await readable(R.store)).games[GAME.game_id];
  assert.strictEqual(g.builds[OLD.build_content_sha256].slots.slot1.active, null);
  assert.deepStrictEqual(sub(R.data, 'builds', NEW.build_content_sha256), newBuild); assert.deepStrictEqual(await runningSees(R.store), seen);
});
test('the earlier save family: its generations go one by one, the one that version uses only when chosen; the running cartridge save is never touched', async () => {
  const R = nodeRoot(); await M.bindRoot(R.store, ROOT);
  await play(R.store, OLD, [['cart.sav', B('OLD-CART')]]); const v = (await M.session(R.store, OLD)).view;
  await v.apply({op: 'move', p: `/data/saves/${OLD.build_content_sha256}/cart.sav`, to: `/data/saves/${OLD.build_content_sha256}/cart.sav.aside`}).catch(() => {});
  await play(R.store, OLD, [['cart.sav', B('OLD-CART-2')]]);   // a second generation of the earlier family (after the first was set aside)
  await play(R.store, NEW, [['cart.sav', B('NEW-CART')]]);
  const g = (await M.describe(R.store)).games[GAME.game_id], oldFam = g.families[F1], newFam = g.families[F2];
  const gens = Object.keys(oldFam.generations), notUsed = gens.filter(x => x !== oldFam.active);
  const newDir = sub(R.data, 'cart', F2), seen = await runningSees(R.store);
  // the running version's own cartridge save in use: refused, whatever the option says
  await assert.rejects(M.removeCart(R.store, NEW, newFam.active, {family: F2, otherVersionInUse: true}), e => e.code === 'in-use' && /choose another save/.test(e.ccsWhy));
  // the running version can never play from the earlier family's save: the same generation ID names only its own family's save
  await M.useCart(R.store, NEW, oldFam.active).catch(() => {}); assert.deepStrictEqual(await runningSees(R.store), seen, 'still its own cartridge save');
  const newDirAfter = sub(R.data, 'cart', F2);   // (choosing a save rewrites the pointer; removals must leave it as it is from here)
  // the earlier family's save in use: refused unless chosen, then removed with that version's pointer
  await assert.rejects(M.removeCart(R.store, NEW, oldFam.active, {family: F1}), e => e.code === 'in-use' && /another version/.test(e.ccsWhy));
  for (const x of notUsed) await M.removeCart(R.store, NEW, x, {family: F1});
  const r = await M.removeCart(R.store, NEW, oldFam.active, {family: F1, otherVersionInUse: true}); assert.strictEqual(r.family, F1);
  const g2 = (await readable(R.store)).games[GAME.game_id];
  assert.ok(!g2.families[F1] || !Object.keys(g2.families[F1].generations).length, 'the earlier family keeps nothing');
  assert.deepStrictEqual(sub(R.data, 'cart', F2), newDirAfter, 'the running family is byte-identical'); assert.deepStrictEqual(await runningSees(R.store), seen);
  assert.ok(!(await R.store.list()).some(x => x.path.includes(`/cart/${F1}/g`)), 'no file of the earlier family is left');
});
test('a wrong target is refused before anything changes: not this game\'s, malformed, a build or family that is not there, IDs that exist only elsewhere', async () => {
  const R = nodeRoot(); const sc = await scene(R.store); await play(R.store, OTHER, [['cart.sav', B('OTHER-GAME')]]).catch(() => {});
  const before = snap(R.data, ['games']);
  const bad = [
    () => M.removeState(R.store, NEW, 'slot1', 's000001', {build: '../x'}),
    () => M.removeState(R.store, NEW, 'slot1', 's000001', {build: H('NOT THERE')}),
    () => M.removeState(R.store, NEW, 'slot1', 's000001', {build: OTHER.build_content_sha256}),
    () => M.removeState(R.store, NEW, 'slot9', 's000001', {build: OLD.build_content_sha256}),
    () => M.removeCart(R.store, NEW, 'g000001', {family: '../' + F1}),
    () => M.removeCart(R.store, NEW, 'g000001', {family: OTHER.save_family}),
    () => M.removeCart(R.store, NEW, 'g000099', {family: F1}),
    () => M.removeHeld(R.store, NEW, 'g000001', 'h000001', {family: F1}),
  ];
  for (const f of bad) await assert.rejects(f(), e => e instanceof Error && /Nothing was changed|not there/.test(e.ccsWhy || e.message));
  assert.deepStrictEqual(snap(R.data, ['games']), before, 'nothing changed anywhere');
});
test('an interruption before or after every change of another version\'s removal: everything stays readable and exportable, the running version byte-identical; the next removal clears what was left', async () => {
  const kinds = {
    oldState: (st, sc) => M.removeState(st, NEW, 'slot1', sc.oldSlot.generations[0].state, {build: OLD.build_content_sha256}),
    oldStateInUse: (st, sc) => M.removeState(st, NEW, 'slot1', sc.oldSlot.active, {build: OLD.build_content_sha256, emptySlot: true}),
    oldCartInUse: (st, sc) => M.removeCart(st, NEW, sc.oldFam.active, {family: F1, otherVersionInUse: true}),
  };
  for (const [kind, fn] of Object.entries(kinds)) {
    let total = 0;
    { const R = nodeRoot(); const sc = await scene(R.store); let k = 0; const counting = Object.assign(Object.create(null), R.store, {apply: async j => { k++; return R.store.apply(j); }}); await fn(counting, sc); total = k; }
    assert.ok(total >= 2, kind + ': more than one change');
    for (let k = 0; k < total; k++) {
      const R = nodeRoot(); const sc = await scene(R.store); const newBuild = sub(R.data, 'builds', NEW.build_content_sha256), newFam = sub(R.data, 'cart', F2), seen = await runningSees(R.store);
      let i = 0; const cut = Object.assign(Object.create(null), R.store, {apply: async j => { if (i++ >= k) throw Object.assign(new Error('interrupted'), {ccsWhy: 'The computer stopped here.'}); return R.store.apply(j); }});
      try { await fn(cut, sc); } catch (e) {}
      await readable(R.store);
      assert.deepStrictEqual(sub(R.data, 'builds', NEW.build_content_sha256), newBuild, `${kind} at ${k}: the running build is byte-identical`);
      assert.deepStrictEqual(sub(R.data, 'cart', F2), newFam, `${kind} at ${k}: the running family is byte-identical`);
      assert.deepStrictEqual(await runningSees(R.store), seen, `${kind} at ${k}: the running version sees the same saves`);
      // the person removes it again: it finishes (or says it is gone); nothing that no record names is left in the earlier version's places
      try { await fn(R.store, sc); } catch (e) { assert.ok(e.code === 'missing', `${kind} at ${k}: again: ${e.code}`); }
      // the next removal of anything of this game clears every file a stopped one left anywhere in it
      const left = (await M.describe(R.store)).games[GAME.game_id].builds[OLD.build_content_sha256].slots.slot1.generations;
      if (left.length) await M.removeState(R.store, NEW, 'slot1', left[0].state, {build: OLD.build_content_sha256, emptySlot: true});
      else await M.removeState(R.store, NEW, 'slot1', sc.newSlot.generations[0].state);
      const g = (await readable(R.store)).games[GAME.game_id];
      assert.deepStrictEqual(g.uncommitted.filter(p => !p.includes(`/cart/${F2}/`)), [], `${kind} at ${k}: nothing left that no record names`);
    } }
});
test('near the store\'s bounds: the running version\'s save is refused for room, goes through once the earlier version\'s saves are removed', async () => {
  const R = nodeRoot({files: 30, bytes: 1 << 20}); const sc = await scene(R.store);
  const V = `/data/saves/${NEW.build_content_sha256}/`, v = (await M.session(R.store, NEW)).view; let refused = null;
  for (let i = 0; i < 60 && !refused; i++) { try { await v.apply({op: 'put', p: V + 'slot2.ccsstate', u8: state(NEW.build_content_sha256, 'FILL ' + i)}); } catch (e) { refused = e; } }
  assert.ok(refused && refused.code === 'full', 'refused for room'); await readable(R.store);
  const u0 = await use(R.store), g = (await M.describe(R.store)).games[GAME.game_id];
  for (const x of g.builds[OLD.build_content_sha256].slots.slot1.generations) await M.removeState(R.store, NEW, 'slot1', x.state, {build: OLD.build_content_sha256, emptySlot: true});
  await M.removeCart(R.store, NEW, g.families[F1].active, {family: F1, otherVersionInUse: true});
  const u1 = await use(R.store); assert.ok(u1.files < u0.files && u1.bytes < u0.bytes, 'room recovered');
  await v.apply({op: 'put', p: V + 'slot2.ccsstate', u8: state(NEW.build_content_sha256, 'AFTER')}); await readable(R.store);
});
test('over Classic Cart Studio\'s own store: another build\'s state with a colliding ID goes alone', {skip: !process.env.CCS_PYTHON}, async () => {
  const d = path.join(TMP, 'py' + (++n)); fs.mkdirSync(d);
  const p = spawn(process.env.CCS_PYTHON, ['-I', '-B', path.join(__dirname, 'py_store_bridge.py'), path.join(__dirname, '..', '..', 'companion'), d], {stdio: ['pipe', 'pipe', 'inherit']});
  let buf = '', next = 0; const wait = new Map();
  p.stdout.on('data', c => { buf += c; let i; while ((i = buf.indexOf('\n')) >= 0) { const r = JSON.parse(buf.slice(0, i)); buf = buf.slice(i + 1); const w = wait.get(r.id); wait.delete(r.id); w(r); } });
  const call = q => new Promise((res, rej) => { const id = ++next; wait.set(id, r => r.ok ? res(r.value) : rej(Object.assign(new Error(r.why), {ccsWhy: r.why, code: r.code}))); p.stdin.write(JSON.stringify(Object.assign({id}, q)) + '\n'); });
  const store = {list: () => call({op: 'list'}), limits: () => call({op: 'limits'}), lockState: q => call({op: 'lockState', p: q}),
    get: async q => { const v = await call({op: 'get', p: q}); return v == null ? undefined : {path: q, bytes: new Uint8Array(Buffer.from(v, 'base64'))}; },
    apply: j => { const b = j.u8 || j.bytes; return call({op: 'apply', job: {op: j.op, p: j.p, to: j.to, bytes: b ? Buffer.from(b).toString('base64') : null}}); }};
  try {
    const sc = await scene(store); const seen = await runningSees(store);
    await M.removeState(store, NEW, 'slot1', sc.oldSlot.generations[0].state, {build: OLD.build_content_sha256});
    const g = (await readable(store)).games[GAME.game_id];
    assert.deepStrictEqual(g.builds[OLD.build_content_sha256].slots.slot1.generations.map(x => x.state), [sc.oldSlot.generations[1].state]);
    assert.deepStrictEqual(g.builds[NEW.build_content_sha256].slots.slot1.generations.map(x => x.state), sc.newSlot.generations.map(x => x.state));
    assert.deepStrictEqual(await runningSees(store), seen);
  } finally { await new Promise(r => { p.on('close', r); p.stdin.end(); }); }
});
test('the hosts\' removal path (screenRemovals) with the arguments the screen passes from the listing: the selected version\'s entry, its own family or build', async () => {
  const R = nodeRoot(); const sc = await scene(R.store); const newBuild = sub(R.data, 'builds', NEW.build_content_sha256), seen = await runningSees(R.store);
  const calls = [], api = M.screenRemovals(R.store, NEW, {before: () => calls.push('before'), emptied: slot => calls.push('emptied ' + slot)});
  const d = await M.describe(R.store), g = d.games[GAME.game_id], oldFam = g.families[F1], oldB = OLD.build_content_sha256, sl = g.builds[oldB].slots.slot1;
  await api.removeState(oldB, 'slot1', sl.active, {emptySlot: true});   // "Remove and Empty That Slot…" of the earlier version
  await api.removeCart(oldFam.family, oldFam.active, {otherVersionInUse: true});   // "Remove This Save…" of the earlier version's cartridge save
  assert.deepStrictEqual(calls, ['before', 'before'], 'the host\'s own check runs first; the running build\'s slot is not read again');
  assert.deepStrictEqual(sub(R.data, 'builds', NEW.build_content_sha256), newBuild); assert.deepStrictEqual(await runningSees(R.store), seen);
  // the running build's own slot emptied through the same path: its game player is told to read it again
  await api.removeState(NEW.build_content_sha256, 'slot1', sc.newSlot.active, {emptySlot: true}); assert.strictEqual(calls[calls.length - 1], 'emptied slot1');
  // a host check that refuses (a save still being stored): nothing removed
  const before = snap(R.data, ['games']), busy = M.screenRemovals(R.store, NEW, {before: () => { throw Object.assign(new Error('busy'), {ccsWhy: 'A save is still being stored.'}); }});
  await assert.rejects(busy.removeState(oldB, 'slot1', sl.generations[0].state)); assert.deepStrictEqual(snap(R.data, ['games']), before);
});
