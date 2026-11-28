/* Removal of a kept save, chosen and confirmed in Saved Progress (ccs-saves.js removeCart / removeHeld / removeState), over the Windows
 * host's real store (save-store.js) and once over Classic Cart Studio's (ccs_save_store.py through py_store_bridge.py), in new temporary
 * folders, made-up saves only. Exactly the chosen save goes, with the files only it owns, and its room comes back; the save in use is
 * never removed from under the game (the cartridge save in use is refused; a slot's state in use only with the slot emptied); every other
 * save, game, family and the earlier files stay as they are; an interruption before or after any change leaves everything readable and
 * exportable, and the next removal clears what the stopped one left.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_removal.js    (CCS_PYTHON=<python.exe> for the Python store case; CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto'), {spawn} = require('child_process');
const M = require('../../rom-pipeline/studio/ccs-saves.js'), N = require('../host/electron/save-store.js');
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-removal-'));
const sha = b => crypto.createHash('sha256').update(Buffer.from(b)).digest('hex'), B = s => new Uint8Array(Buffer.from(s));
const LIB = {kind: 'library', edition: 'ccs'}, H = n => sha('removal build ' + n), idOf = s => ({content_sha256: s, build_content_sha256: s, cart_layout: null, title: 'G'});
let n = 0;
function state(build, text) { const p = Buffer.from(text), h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', rom_content_sha256: build, core: 'fceumm', core_version: 'fixture', platform: 'web-wasm32', size: p.length, crc32: M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0')}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }
async function root(limits) { const top = path.join(TMP, 'r' + (++n)); fs.mkdirSync(top); const r = N.gameRoots(top, 'removal');
  const store = N.createSaveStore(r.anchor, r.saveChain, limits ? {limits} : {}); await M.bindRoot(store, LIB); return {store, data: path.join(r.saveRoot, 'data')}; }
function snap(d, under) { const out = {}; const walk = (x, rel) => { if (!fs.existsSync(x)) return; for (const nm of fs.readdirSync(x).sort()) { const p = path.join(x, nm), r = rel ? rel + '/' + nm : nm;
  if (fs.lstatSync(p).isDirectory()) walk(p, r); else out[r] = sha(fs.readFileSync(p)); } }; walk(path.join(d, ...under), ''); return out; }
const use = async st => { const l = await st.list(); return {files: l.length, bytes: l.reduce((a, f) => a + f.size, 0)}; };
async function readable(st) { const d = await M.describe(st);
  for (const g of Object.values(d.games)) { for (const f of Object.values(g.families)) { if (f.active) assert.ok(f.generations[f.active], 'the pointer names a kept generation'); for (const x of Object.values(f.generations)) assert.ok(x.ok); }
    for (const b of Object.values(g.builds)) for (const sl of Object.values(b.slots)) { if (sl.active) assert.ok(sl.generations.some(x => x.state === sl.active), 'the slot names a kept state'); for (const x of sl.generations) assert.ok(x.ok); } }
  await M.exportBundle(st); return d; }
// a game with three cartridge-save generations (the one in use, two kept beside it: earlier saves of another player caught up), a copy
// kept beside the one in use (an import's other bytes for it), and Slot 1 with three states (the last in use); another game beside it
async function scene(R, k = 1) {
  const s = H(k), id = idOf(s), V = `/data/saves/${s}/`, leg = path.join(R.data, 'saves', s);
  let v = (await M.session(R.store, id)).view; await v.apply({op: 'put', p: V + 'cart.sav', u8: B('CART-IN-USE')});
  for (const t of ['STATE-1', 'STATE-2', 'STATE-3']) await v.apply({op: 'put', p: V + 'slot1.ccsstate', u8: state(s, t)});
  fs.mkdirSync(leg, {recursive: true}); fs.writeFileSync(path.join(leg, 'cart.sav'), 'CART-EARLIER-A'); await M.catchUp(R.store, id);
  fs.writeFileSync(path.join(leg, 'cart.sav'), 'CART-EARLIER-B'); await M.catchUp(R.store, id);
  // a copy kept beside the generation in use: an export of it with other bytes, imported
  const ex = await M.exportBundle(R.store), files = await M.zipRead(ex.bytes), man = JSON.parse(Buffer.from(files.get('ccs-game-saves.json')).toString());
  const g = man.games.find(x => x.identity.game_key === 'c-' + s), fam = g.families[0], inUse = fam.generations.find(x => x.generation === fam.active), other = B('CART-OTHER-BYTES');
  files.set(inUse.file, other); inUse.sha256 = sha(other); inUse.length = other.length; man.games = [g];
  for (const [name] of files) if (name !== 'ccs-game-saves.json' && !name.startsWith(`games/c-${s}/`)) files.delete(name);
  files.set('ccs-game-saves.json', B(JSON.stringify(man)));
  await M.importBundle(R.store, M.zipWrite([...files].map(([name, bytes]) => ({name, bytes}))), {accept: x => x.content_sha256 === s ? id : null});
  const d = await M.describe(R.store), gg = d.games['c-' + s], f = Object.values(gg.families)[0], sl = gg.builds[s].slots.slot1;
  return {s, id, fam: f.family, active: f.active, earlier: Object.keys(f.generations).filter(x => x !== f.active), held: f.generations[f.active].held.map(x => x.held),
    states: sl.generations.map(x => x.state), inUseState: sl.active}; }

test('an earlier cartridge save: exactly it and its own files go, its room comes back; the save in use and every other save stay', async () => {
  const R = await root(); const a = await scene(R, 1), b = await scene(R, 2); assert.strictEqual(a.earlier.length, 2); assert.strictEqual(a.held.length, 1);
  const otherGame = snap(R.data, ['games', 'c-' + b.s]), legacy = snap(R.data, ['saves']), u0 = await use(R.store);
  const r = await M.removeCart(R.store, a.id, a.earlier[0]); assert.strictEqual(r.removed, 'cart');
  const d = await readable(R.store), f = Object.values(d.games['c-' + a.s].families)[0];
  assert.ok(!f.generations[a.earlier[0]], 'the chosen save is gone'); assert.ok(f.generations[a.earlier[1]], 'the other earlier save stays');
  assert.strictEqual(f.active, a.active, 'the save in use stays in use'); assert.strictEqual(f.generations[a.active].held.length, 1, 'the copy kept beside it stays');
  const mine = `/data/games/c-${a.s}/`; assert.ok(!(await R.store.list()).some(x => x.path.startsWith(mine) && x.path.includes(`/${a.earlier[0]}.`)), 'no file of the removed save is left');
  const u1 = await use(R.store); assert.ok(u1.files < u0.files && u1.bytes < u0.bytes, 'its room comes back');
  assert.deepStrictEqual(snap(R.data, ['games', 'c-' + b.s]), otherGame, 'another game is unchanged'); assert.deepStrictEqual(snap(R.data, ['saves']), legacy, 'the earlier files are unchanged');
});
test('the cartridge save in use is refused, with what to do instead; nothing changes', async () => {
  const R = await root(); const a = await scene(R); const before = snap(R.data, ['games']);
  await assert.rejects(M.removeCart(R.store, a.id, a.active), e => e.code === 'in-use' && /choose another save/.test(e.ccsWhy) && /Nothing was changed/.test(e.ccsWhy));
  assert.deepStrictEqual(snap(R.data, ['games']), before);
});
test('a copy kept beside a save: only that copy goes; the generation and its version stay in use', async () => {
  const R = await root(); const a = await scene(R);
  await M.removeHeld(R.store, a.id, a.active, a.held[0]); const d = await readable(R.store), f = Object.values(d.games['c-' + a.s].families)[0];
  assert.strictEqual(f.generations[a.active].held.length, 0); assert.strictEqual(f.active, a.active);
  assert.ok(!(await R.store.list()).some(x => x.path.startsWith(`/data/games/c-${a.s}/`) && x.path.endsWith(`/${a.active}.${a.held[0]}.sav`)), 'the file of that copy is gone');
});
test('a state: an earlier one goes alone; the one in use only when the slot is emptied with it, and the slot is then empty', async () => {
  const R = await root(); const a = await scene(R); const [s1, s2, s3] = a.states; assert.strictEqual(a.inUseState, s3);
  await M.removeState(R.store, a.id, 'slot1', s1); let sl = (await readable(R.store)).games['c-' + a.s].builds[a.s].slots.slot1;
  assert.deepStrictEqual(sl.generations.map(x => x.state), [s2, s3]); assert.strictEqual(sl.active, s3);
  const before = snap(R.data, ['games']);
  await assert.rejects(M.removeState(R.store, a.id, 'slot1', s3), e => e.code === 'in-use'); assert.deepStrictEqual(snap(R.data, ['games']), before, 'refused: nothing changed');
  const r = await M.removeState(R.store, a.id, 'slot1', s3, {emptySlot: true}); assert.strictEqual(r.emptied, true);
  sl = (await readable(R.store)).games['c-' + a.s].builds[a.s].slots.slot1; assert.strictEqual(sl.active, null, 'the slot is empty'); assert.deepStrictEqual(sl.generations.map(x => x.state), [s2]);
  const v = (await M.session(R.store, a.id)).view; assert.strictEqual(await v.get(`/data/saves/${a.s}/slot1.ccsstate`), undefined, 'the game player sees an empty slot');
});
test('an interruption before or after every change of a removal: everything stays readable and exportable; the next removal clears what it left', async () => {
  for (const kind of ['cart', 'held', 'state', 'state-in-use']) {
    let total = 0;
    { const R = await root(); const a = await scene(R); let k = 0; const counting = Object.assign(Object.create(null), R.store, {apply: async j => { k++; return R.store.apply(j); }});
      if (kind === 'cart') await M.removeCart(counting, a.id, a.earlier[0]); else if (kind === 'held') await M.removeHeld(counting, a.id, a.active, a.held[0]);
      else await M.removeState(counting, a.id, 'slot1', kind === 'state' ? a.states[0] : a.inUseState, {emptySlot: kind === 'state-in-use'}); total = k; }
    for (let k = 0; k < total; k++) {
      const R = await root(); const a = await scene(R); let i = 0;
      const cut = Object.assign(Object.create(null), R.store, {apply: async j => { if (i++ >= k) throw Object.assign(new Error('interrupted'), {ccsWhy: 'The computer stopped here.'}); return R.store.apply(j); }});
      try { if (kind === 'cart') await M.removeCart(cut, a.id, a.earlier[0]); else if (kind === 'held') await M.removeHeld(cut, a.id, a.active, a.held[0]);
        else await M.removeState(cut, a.id, 'slot1', kind === 'state' ? a.states[0] : a.inUseState, {emptySlot: kind === 'state-in-use'}); } catch (e) {}
      const d = await readable(R.store), f = Object.values(d.games['c-' + a.s].families)[0];
      assert.strictEqual(f.active, a.active, `${kind} at ${k}: the cartridge save in use stays`);
      // the next removal (another earlier state) clears every file the stopped one left that no record names
      await M.removeState(R.store, a.id, 'slot1', a.states[1]); const d2 = await readable(R.store), g2 = d2.games['c-' + a.s];
      assert.deepStrictEqual(g2.uncommitted.filter(p => !/\.v[0-9]{6}\.sav$/.test(p) || !p.includes(`/${a.active}.`)), [], `${kind} at ${k}: nothing is left that no record names`);
      // and a removal the person makes again finishes the one that stopped
      if (kind === 'cart' && Object.values(g2.families)[0].generations[a.earlier[0]]) await M.removeCart(R.store, a.id, a.earlier[0]);
      if (kind === 'held' && Object.values(g2.families)[0].generations[a.active].held.length) await M.removeHeld(R.store, a.id, a.active, a.held[0]);
      await readable(R.store);
    } }
});
test('near the store\'s bounds: a state save refused for room goes through after an earlier save is removed', async () => {
  const R = await root({files: 40, bytes: 1 << 20}); const a = await scene(R);
  const v = (await M.session(R.store, a.id)).view; let refused = null;
  for (let i = 0; i < 60 && !refused; i++) { try { await v.apply({op: 'put', p: `/data/saves/${a.s}/slot2.ccsstate`, u8: state(a.s, 'FILL ' + i)}); } catch (e) { refused = e; } }
  assert.ok(refused && refused.code === 'full', 'the store refused a state for room'); await readable(R.store);
  const d = await M.describe(R.store), sl2 = d.games['c-' + a.s].builds[a.s].slots.slot2;
  for (const x of sl2.generations.slice(0, 4)) await M.removeState(R.store, a.id, 'slot2', x.state);
  await v.apply({op: 'put', p: `/data/saves/${a.s}/slot2.ccsstate`, u8: state(a.s, 'AFTER REMOVAL')}); await readable(R.store);
});
test('over Classic Cart Studio\'s own store: an earlier state goes; the cartridge save in use is refused', {skip: !process.env.CCS_PYTHON}, async () => {
  const d = path.join(TMP, 'py' + (++n)); fs.mkdirSync(d);
  const p = spawn(process.env.CCS_PYTHON, ['-I', '-B', path.join(__dirname, 'py_store_bridge.py'), path.join(__dirname, '..', '..', 'companion'), d], {stdio: ['pipe', 'pipe', 'inherit']});
  let buf = '', next = 0; const wait = new Map();
  p.stdout.on('data', c => { buf += c; let i; while ((i = buf.indexOf('\n')) >= 0) { const r = JSON.parse(buf.slice(0, i)); buf = buf.slice(i + 1); const w = wait.get(r.id); wait.delete(r.id); w(r); } });
  const call = q => new Promise((res, rej) => { const id = ++next; wait.set(id, r => r.ok ? res(r.value) : rej(Object.assign(new Error(r.why), {ccsWhy: r.why, code: r.code}))); p.stdin.write(JSON.stringify(Object.assign({id}, q)) + '\n'); });
  const store = {list: () => call({op: 'list'}), limits: () => call({op: 'limits'}), lockState: q => call({op: 'lockState', p: q}),
    get: async q => { const v = await call({op: 'get', p: q}); return v == null ? undefined : {path: q, bytes: new Uint8Array(Buffer.from(v, 'base64'))}; },
    apply: j => { const b = j.u8 || j.bytes; return call({op: 'apply', job: {op: j.op, p: j.p, to: j.to, bytes: b ? Buffer.from(b).toString('base64') : null}}); }};
  try {
    await M.bindRoot(store, LIB); const s = H(9), id = idOf(s), v = (await M.session(store, id)).view;
    await v.apply({op: 'put', p: `/data/saves/${s}/cart.sav`, u8: B('CART')}); for (const t of ['A', 'B']) await v.apply({op: 'put', p: `/data/saves/${s}/slot1.ccsstate`, u8: state(s, t)});
    const dd = await M.describe(store), g = dd.games['c-' + s], f = Object.values(g.families)[0], sl = g.builds[s].slots.slot1;
    await assert.rejects(M.removeCart(store, id, f.active), e => e.code === 'in-use');
    await M.removeState(store, id, 'slot1', sl.generations[0].state); const after = (await M.describe(store)).games['c-' + s].builds[s].slots.slot1;
    assert.deepStrictEqual(after.generations.map(x => x.state), [sl.generations[1].state]); await M.exportBundle(store);
  } finally { await new Promise(r => { p.on('close', r); p.stdin.end(); }); }
});
