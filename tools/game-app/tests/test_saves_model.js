/* The shared saved-games model (ccs-saves.js, ccs-game-saves/2) through the real Windows host store (save-store.js), node --test. Every case
 * uses a new temporary folder and made-up saves (no game file, no real save). Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_saves_model.js       (CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto');
const M = require('../../rom-pipeline/studio/ccs-saves.js');
const {gameRoots, createSaveStore} = require('../host/electron/save-store.js');
const {snapshot} = require('./fixtures.js');
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-saves-'));
const sha = b => crypto.createHash('sha256').update(b).digest('hex');
const H = n => crypto.createHash('sha256').update('build ' + n).digest('hex');   // a made-up build content identity
const B = s => new Uint8Array(Buffer.from(s));
const text = r => r && Buffer.from(r.bytes).toString();
const str = b => b && Buffer.from(b).toString();
let n = 0;
// a fixed-game root (Local) through the real host store
function root(key = 'test-game') { const base = path.join(TMP, 'base' + (++n)); fs.mkdirSync(base); const r = gameRoots(base, key); return {base, r, store: createSaveStore(r.anchor, r.saveChain), data: path.join(r.saveRoot, 'data')}; }
function library() { const base = path.join(TMP, 'lib' + (++n)); fs.mkdirSync(base); const r = gameRoots(base, 'library'); return {store: createSaveStore(r.anchor, r.saveChain), data: path.join(r.saveRoot, 'data')}; }
const GAME = {game_id: '0d6a1f4e-2b7c-4c1d-9e8f-123456789abc', region: 'na', save_family: '7f3e2d1c-0b9a-4876-a543-210fedcba987', storage_key: 'test-game', title: 'Test Game'};
const EU = {game_id: '5b1e2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c5d', region: 'eu', save_family: '9a8b7c6d-5e4f-4321-8a9b-0c1d2e3f4a5b', storage_key: 'test-game-eu', title: 'Test Game (Europe)'};
const FAM2 = '3c2b1a09-8f7e-4d6c-9b5a-493827160f1e';
const id = (g, build, layout = 1, reads = [1]) => Object.assign({}, g, {build_content_sha256: H(build), cart_layout: layout, reads_cart_layouts: reads});
const key = (g, k) => Object.assign({}, g, {storage_key: k});
const expect = g => ({kind: 'game', edition: 'local', game: {game_id: g.game_id, region: g.region, storage_key: g.storage_key}});
// a save state as the game player writes it: CCSSTATE, header length, header JSON naming its build (with its size and CRC-32), payload
function state(build, payload = 'STATE', {crc} = {}) { const p = Buffer.from(payload);
  const h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', kind: 'manual', rom_content_sha256: H(build), core: 'fceumm', core_version: 'ac0d00a7', platform: 'web-wasm32', size: p.length, crc32: crc || M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0'), frames: 1, created: '2026-11-26T00:00:00Z'}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }
async function play(store, idn, writes, choice) { const {view, decision} = await M.session(store, idn, {choice}); const seen = text(await view.get(`/data/saves/${idn.build_content_sha256}/cart.sav`));
  for (const [p, b] of writes) await view.apply({op: 'put', p: `/data/saves/${idn.build_content_sha256}/${p}`, u8: b}); return {seen, decision, view}; }
const fam = async (store, g = GAME, f) => (await M.describe(store)).games[g.game_id].families[f || g.save_family];
const activeText = async (store, g, f) => { const x = await fam(store, g, f); return str(x.generations[x.active].bytes); };
const slotOf = async (store, build, slot = 'slot1', g = GAME) => (await M.describe(store)).games[g.game_id].builds[H(build)].slots[slot];
const power = () => Object.assign(new Error('power lost'), {ccsWhy: 'power lost'});
// a store whose k-th write fails: before it is made, or after it was made (the caller still sees the failure)
function faulty(store, k, mode) { let i = 0; return {list: () => store.list(), get: p => store.get(p), apply: j => { if (++i === k) { if (mode === 'after') store.apply(j); throw power(); } return store.apply(j); }}; }
function counting(store) { const c = {n: 0}; return {c, store: {list: () => store.list(), get: p => store.get(p), apply: j => { c.n++; return store.apply(j); }}}; }
// every read the model makes through the store, and every file the store itself opens
function traced(store) { const t = {gets: [], writes: []}; t.store = {list: () => store.list(), get: p => { t.gets.push(p); return store.get(p); }, apply: j => { t.writes.push(j.op + ' ' + j.p); return store.apply(j); }}; return t; }
async function fileReads(dir, fn) { const orig = fs.readFileSync, seen = []; fs.readFileSync = function (p, ...a) { if (String(p).startsWith(dir)) seen.push(path.relative(dir, String(p)).replace(/\\/g, '/')); return orig.call(this, p, ...a); };
  try { await fn(); } finally { fs.readFileSync = orig; } return seen; }
const OWNERSHIP = p => p === '/data/ccs-root.json' || /^\/data\/games\/[^/]+\/identity\.json$/.test(p) || p.startsWith('/data/journal/');
const isSave = p => /\.(sav|ccsstate)$/.test(p) || /(^|\/)(player-|game-settings\/|slot-names|last-used|game\.json)/.test(p);
const refused = async (p, code) => assert.rejects(Promise.resolve().then(p), e => e.name === 'SaveError' && (!code || e.code === code));
// a root is consistent when every record matches its data, every pointer names a committed record, and the export succeeds
async function consistent(store) { const d = await M.describe(store);
  for (const g of Object.values(d.games)) { for (const f of Object.values(g.families)) { assert.ok(!f.active_missing, 'the pointer names a committed generation');
      for (const x of Object.values(f.generations)) { assert.ok(x.ok, `generation ${x.meta.generation} matches its record`); for (const h of x.held) assert.ok(h.ok); } }
    for (const b of Object.values(g.builds)) for (const sl of Object.values(b.slots)) for (const x of sl.generations) assert.ok(x.ok, 'a state matches its record'); }
  await M.exportBundle(store); return d; }

// ---- binding a root, and every entry point checking the root and the game's own record before any save is read ----
test('a new root is bound to its game; the same game opens it again', async () => {
  const {store, data} = root(); const b = await M.bindRoot(store, expect(GAME)); assert.ok(b.created);
  assert.deepStrictEqual(JSON.parse(fs.readFileSync(path.join(data, 'ccs-root.json'))).game, {game_id: GAME.game_id, region: 'na', storage_key: 'test-game'});
  assert.strictEqual((await M.bindRoot(store, expect(GAME))).created, false);
});
for (const [what, other] of [['another game ID', Object.assign({}, GAME, {game_id: '11111111-2222-4333-8444-555555555555'})], ['another region', Object.assign({}, GAME, {region: 'eu'})], ['another storage key', key(GAME, 'other')]]) {
  test(`a root bound to ${what} is refused at every entry point before any save is read; nothing is written`, async () => {
    const {store, data} = root(); await M.bindRoot(store, expect(GAME)); await play(store, id(GAME, 'A'), [['cart.sav', B('MINE')], ['slot1.ccsstate', state('A')]]);
    const before = snapshot(data), t = traced(store), oid = id(other, 'A');
    const reads = await fileReads(data, async () => {
      await refused(() => M.bindRoot(t.store, expect(other)), 'conflict');
      await refused(() => M.cartDecision(t.store, oid), 'conflict');
      await refused(() => M.session(t.store, oid), 'conflict');
      await refused(() => M.adoptLegacy(t.store, expect(other), oid, () => oid), 'conflict'); });
    assert.deepStrictEqual([...new Set(t.gets)], ['/data/ccs-root.json'], 'only the root record is read');
    assert.deepStrictEqual([...new Set(reads)], ['ccs-root.json']); assert.deepStrictEqual(t.writes, []); assert.deepStrictEqual(snapshot(data), before);
  });
}
test('a game\'s own record naming another region refuses the decision and the session before its saves are read', async () => {
  const {store, data} = root(); await M.bindRoot(store, expect(GAME)); await play(store, id(GAME, 'A'), [['cart.sav', B('OTHER-REGION-CONTENT')], ['slot1.ccsstate', state('A')]]);
  const rec = path.join(data, 'games', GAME.game_id, 'identity.json'), m = JSON.parse(fs.readFileSync(rec)); m.region = 'eu'; fs.writeFileSync(rec, JSON.stringify(m));
  const before = snapshot(data), t = traced(store);
  const reads = await fileReads(data, async () => {
    assert.ok((await M.bindRoot(t.store, expect(GAME))).marker, 'the root itself is this game\'s');
    await refused(() => M.cartDecision(t.store, id(GAME, 'A')), 'conflict');
    await refused(() => M.session(t.store, id(GAME, 'A')), 'conflict');
    const d = await M.describe(t.store); assert.deepStrictEqual(Object.keys(d.games), []); assert.strictEqual(d.skipped.length, 1); });
  assert.ok(t.gets.every(OWNERSHIP), 'only ownership records were read: ' + t.gets.join(', '));
  assert.ok(!reads.some(isSave), 'no save file was opened: ' + reads.join(', ')); assert.deepStrictEqual(t.writes, []); assert.deepStrictEqual(snapshot(data), before);
});
test('an unreadable root record or game record is refused, never replaced as if it were missing', async () => {
  const a = root(); fs.mkdirSync(a.data, {recursive: true}); fs.writeFileSync(path.join(a.data, 'ccs-root.json'), 'NOT A RECORD'); const beforeA = snapshot(a.data);
  await refused(() => M.bindRoot(a.store, expect(GAME)), 'root'); await refused(() => M.session(a.store, id(GAME, 'A')), 'record'); assert.deepStrictEqual(snapshot(a.data), beforeA);
  const b = root(); await M.bindRoot(b.store, expect(GAME)); await play(b.store, id(GAME, 'A'), [['cart.sav', B('KEEP')]]);
  fs.writeFileSync(path.join(b.data, 'games', GAME.game_id, 'identity.json'), '{"schema": broken'); const beforeB = snapshot(b.data);
  const src = root('src'); await M.bindRoot(src.store, expect(key(GAME, 'src'))); await play(src.store, id(key(GAME, 'src'), 'A'), [['cart.sav', B('IN')]]); const out = (await M.exportBundle(src.store)).bytes;
  for (const f of [() => M.cartDecision(b.store, id(GAME, 'A')), () => M.session(b.store, id(GAME, 'A')), () => M.importBundle(b.store, out, {accept: () => id(GAME, 'A')})]) await refused(f, 'record');
  assert.deepStrictEqual(snapshot(b.data), beforeB);
});
test('a game folder without its record is refused, not adopted', async () => {
  const {store, data} = root(); await M.bindRoot(store, expect(GAME)); const d = path.join(data, 'games', GAME.game_id, 'cart', GAME.save_family); fs.mkdirSync(d, {recursive: true});
  fs.writeFileSync(path.join(d, 'g000001.v000001.sav'), 'WHOSE'); const before = snapshot(data);
  await refused(() => M.cartDecision(store, id(GAME, 'A')), 'unbound'); await refused(() => M.session(store, id(GAME, 'A')), 'unbound'); assert.deepStrictEqual(snapshot(data), before);
});
test('a root holding new-style saves without its record and without its adoption journal is refused, not adopted', async () => {
  const {store, data} = root(); fs.mkdirSync(path.join(data, 'games', 'x'), {recursive: true}); fs.writeFileSync(path.join(data, 'games', 'x', 'identity.json'), '{}'); const before = snapshot(data);
  await refused(() => M.bindRoot(store, expect(GAME)), 'unbound'); await refused(() => M.adoptLegacy(store, expect(GAME), id(GAME, 'A'), () => id(GAME, 'A')), 'unbound');
  assert.deepStrictEqual(snapshot(data), before);
});
test('a file named like an adoption journal is not a journal: with another region\'s record beside it the root is refused unchanged', async () => {
  const {store, data} = root(); fs.mkdirSync(path.join(data, 'saves', H('A')), {recursive: true}); fs.writeFileSync(path.join(data, 'saves', H('A'), 'cart.sav'), 'LEGACY-OWN');
  fs.mkdirSync(path.join(data, 'journal')); fs.writeFileSync(path.join(data, 'journal', 'adopt-11111111-2222-4333-8444-555555555555.json'), 'NOT A JOURNAL');
  const foreign = path.join(data, 'games', EU.game_id, 'identity.json'); fs.mkdirSync(path.dirname(foreign), {recursive: true});
  fs.writeFileSync(foreign, JSON.stringify({schema: 'ccs-save-identity/1', game_key: EU.game_id, game_id: EU.game_id, region: 'eu', content_sha256: null}));
  const before = snapshot(data), t = traced(store);
  const reads = await fileReads(data, async () => {
    await refused(() => M.bindRoot(t.store, expect(GAME)), 'unbound'); await refused(() => M.adoptLegacy(t.store, expect(GAME), id(GAME, 'A'), s => s === H('A') ? id(GAME, 'A') : null), 'unbound'); });
  assert.deepStrictEqual(snapshot(data), before); assert.deepStrictEqual(t.writes, []); assert.ok(!reads.some(isSave), 'no save opened: ' + reads.join(', '));
});

// ---- earlier (version 1) data: names first, identities next, a complete journaled plan, originals kept ----
function legacyFolder(data, build, {foreign, cart = 'LEGACY-CART'} = {}) {
  const d = path.join(data, 'saves', H(build)); fs.mkdirSync(d, {recursive: true});
  fs.writeFileSync(path.join(d, 'cart.sav'), cart); fs.writeFileSync(path.join(d, 'slot1.ccsstate'), state(build));
  fs.writeFileSync(path.join(d, 'slot-names.json'), JSON.stringify({schema: 'ccs-slot-names/1', rom_content_sha256: H(build), names: {1: 'Castle'}}));
  fs.writeFileSync(path.join(d, 'game.json'), '{"schema":"ccs-save-game/1"}'); fs.writeFileSync(path.join(data, 'player-settings.json'), '{"schema":"ccs-player-settings/1"}');
  if (foreign) { const f = path.join(data, 'saves', H('OTHER')); fs.mkdirSync(f, {recursive: true}); fs.writeFileSync(path.join(f, 'cart.sav'), 'FOREIGN-PRIVATE-CONTENT'); }
}
const adoptA = st => M.adoptLegacy(st, expect(GAME), id(GAME, 'A'), s => s === H('A') ? id(GAME, 'A') : null);
test('binding a root with earlier files lists their names and reads none of them', async () => {
  const {store, data} = root(); fs.mkdirSync(data, {recursive: true}); legacyFolder(data, 'A', {foreign: true}); const t = traced(store);
  let b; const reads = await fileReads(data, async () => { b = await M.bindRoot(t.store, expect(GAME)); });
  assert.strictEqual(b.marker, null); assert.ok(b.legacy.includes(`/data/saves/${H('OTHER')}/cart.sav`));
  assert.deepStrictEqual(t.gets, ['/data/ccs-root.json']); assert.deepStrictEqual(reads, []); assert.deepStrictEqual(t.writes, []);
});
test('earlier saves holding another game are refused by their folder name before any of them is read; nothing is written', async () => {
  const {store, data} = root(); fs.mkdirSync(data, {recursive: true}); legacyFolder(data, 'A', {foreign: true}); const before = snapshot(data), t = traced(store);
  const reads = await fileReads(data, () => refused(() => adoptA(t.store), 'adopt'));
  assert.deepStrictEqual(t.gets, ['/data/ccs-root.json']); assert.deepStrictEqual(reads, [], 'no earlier save opened'); assert.deepStrictEqual(snapshot(data), before);
});
test('earlier saves are adopted after their identities are checked; originals stay byte-identical; states keep their own identity', async () => {
  const {store, data} = root(); fs.mkdirSync(data, {recursive: true}); legacyFolder(data, 'A'); const orig = snapshot(path.join(data, 'saves'));
  const b = await M.bindRoot(store, expect(GAME)); assert.strictEqual(b.marker, null); assert.ok(b.legacy.length >= 4);
  const r = await adoptA(store); assert.ok(r.adopted);
  assert.deepStrictEqual(snapshot(path.join(data, 'saves')), orig, 'the earlier files are untouched');
  const p = await play(store, id(GAME, 'A'), []); assert.strictEqual(p.seen, 'LEGACY-CART'); assert.strictEqual(p.decision.kind, 'same');
  assert.ok(text(await p.view.get(`/data/saves/${H('A')}/slot1.ccsstate`)).startsWith('CCSSTATE')); assert.ok(text(await p.view.get('/data/player-settings.json')));
  assert.strictEqual(text(await p.view.get(`/data/saves/${H('A')}/slot-names.json`)).includes('Castle'), true);
  const j = JSON.parse(fs.readFileSync(path.join(data, 'journal', `adopt-${r.journal}.json`))); assert.strictEqual(j.state, 'done'); assert.strictEqual(j.schema, 'ccs-save-journal/2');
  assert.strictEqual((await M.bindRoot(store, expect(GAME))).marker.adopted.journal, r.journal);
  const sl = await slotOf(store, 'A'); assert.strictEqual(sl.generations.length, 1); assert.strictEqual(sl.generations[0].header.core_version, 'ac0d00a7'); assert.strictEqual(sl.generations[0].check, 'ok');
  assert.strictEqual(sl.generations[0].source.kind, 'migration'); await consistent(store);
});
test('an earlier state whose own header names another build is refused before anything is written', async () => {
  const {store, data} = root(); const d = path.join(data, 'saves', H('A')); fs.mkdirSync(d, {recursive: true}); fs.writeFileSync(path.join(d, 'slot1.ccsstate'), state('FOREIGN', 'OTHER-BUILD-STATE'));
  fs.writeFileSync(path.join(d, 'cart.sav'), 'MINE'); const before = snapshot(data);
  await refused(() => adoptA(store), 'wrong-build'); assert.deepStrictEqual(snapshot(data), before); assert.ok(!fs.existsSync(path.join(data, 'ccs-root.json')));
});
test('an earlier state that is not a Classic Cart Studio state cannot be verified and is refused; one that fails only its own check is kept as damaged', async () => {
  const a = root(); const d = path.join(a.data, 'saves', H('A')); fs.mkdirSync(d, {recursive: true}); fs.writeFileSync(path.join(d, 'slot1.ccsstate'), 'NOT A STATE'); const before = snapshot(a.data);
  await refused(() => adoptA(a.store), 'state'); assert.deepStrictEqual(snapshot(a.data), before);
  const b = root(); const e = path.join(b.data, 'saves', H('A')); fs.mkdirSync(e, {recursive: true}); const bad = state('A', 'PAYLOAD', {crc: '00000000'}); fs.writeFileSync(path.join(e, 'slot2.ccsstate'), bad);
  assert.ok((await adoptA(b.store)).adopted); const sl = await slotOf(b.store, 'A', 'slot2'); assert.strictEqual(sl.generations[0].check, 'damaged'); assert.strictEqual(sha(sl.generations[0].bytes), sha(bad), 'kept exactly');
});
test('an earlier note naming another build is refused before anything is written', async () => {
  const {store, data} = root(); const d = path.join(data, 'saves', H('A')); fs.mkdirSync(d, {recursive: true});
  fs.writeFileSync(path.join(d, 'last-used.json'), JSON.stringify({schema: 'ccs-last-used/1', rom_content_sha256: H('B'), slot: 1})); const before = snapshot(data);
  await refused(() => adoptA(store), 'wrong-build'); assert.deepStrictEqual(snapshot(data), before);
});
test('an adoption interrupted at any write (before or after it) is resumed from its journal: the same result, originals unchanged', async () => {
  const c = root(); fs.mkdirSync(c.data, {recursive: true}); legacyFolder(c.data, 'A'); const k0 = counting(c.store); await adoptA(k0.store); const total = k0.c.n, clean = await M.describe(c.store);
  assert.ok(total >= 10);
  for (let k = 1; k <= total; k++) for (const mode of ['before', 'after']) {
    const {store, data} = root(); fs.mkdirSync(data, {recursive: true}); legacyFolder(data, 'A'); const orig = snapshot(path.join(data, 'saves'));
    const r1 = await adoptA(faulty(store, k, mode)).then(() => 'done', () => 'failed');
    if (r1 === 'failed' && !fs.existsSync(path.join(data, 'ccs-root.json'))) { const b = await M.bindRoot(store, expect(GAME)); assert.strictEqual(b.marker, null, `k=${k} ${mode}: not bound before it completes`); }
    await adoptA(store); const d = await consistent(store);
    assert.deepStrictEqual(snapshot(path.join(data, 'saves')), orig, `k=${k} ${mode}: originals unchanged`);
    const f = d.games[GAME.game_id].families[GAME.save_family]; assert.deepStrictEqual(Object.keys(f.generations), ['g000001'], `k=${k} ${mode}: copied once`);
    assert.strictEqual(f.generations.g000001.meta.gen_id, clean.games[GAME.game_id].families[GAME.save_family].generations.g000001.meta.gen_id, 'the same generation identity');
    assert.strictEqual(d.games[GAME.game_id].builds[H('A')].slots.slot1.generations.length, 1); assert.deepStrictEqual(d.games[GAME.game_id].uncommitted, []);
    const js = fs.readdirSync(path.join(data, 'journal')).map(x => JSON.parse(fs.readFileSync(path.join(data, 'journal', x)))); assert.strictEqual(js.filter(x => x.state === 'done').length, 1);
  }
});
test('an interrupted adoption whose earlier files changed is undone from its journal (its own copies only) and adopted again', async () => {
  const {store, data} = root(); fs.mkdirSync(data, {recursive: true}); legacyFolder(data, 'A');
  await assert.rejects(adoptA(faulty(store, 4, 'before'))); assert.ok(!fs.existsSync(path.join(data, 'ccs-root.json')));
  fs.writeFileSync(path.join(data, 'saves', H('A'), 'cart.sav'), 'CHANGED-SINCE'); const orig = snapshot(path.join(data, 'saves'));
  const r = await adoptA(store); assert.ok(r.adopted); assert.strictEqual(await activeText(store), 'CHANGED-SINCE');
  const js = fs.readdirSync(path.join(data, 'journal')).map(x => JSON.parse(fs.readFileSync(path.join(data, 'journal', x))).state).sort(); assert.deepStrictEqual(js, ['done', 'rolled-back']);
  assert.deepStrictEqual(snapshot(path.join(data, 'saves')), orig); await consistent(store);
});
test('an interrupted adoption whose own copy was changed by something else is stopped: nothing is removed', async () => {
  const {store, data} = root(); fs.mkdirSync(data, {recursive: true}); legacyFolder(data, 'A');
  await assert.rejects(adoptA(faulty(store, 4, 'before'))); const copy = fs.readdirSync(path.join(data, 'prefs'))[0]; fs.writeFileSync(path.join(data, 'prefs', copy), 'SOMETHING ELSE');
  fs.writeFileSync(path.join(data, 'saves', H('A'), 'cart.sav'), 'CHANGED-SINCE'); const before = snapshot(data);
  await refused(() => adoptA(store), 'adopt'); assert.deepStrictEqual(snapshot(data), before);
});
test('an adoption copies and never moves or changes the earlier files (the test removes the copies to show the originals are whole; the product has no undo command beyond an interrupted adoption)', async () => {
  const {store, data} = root(); fs.mkdirSync(data, {recursive: true}); legacyFolder(data, 'A'); const orig = snapshot(data);
  await adoptA(store);
  for (const x of ['ccs-root.json', 'games', 'prefs', 'journal']) fs.rmSync(path.join(data, x), {recursive: true, force: true});
  assert.deepStrictEqual(snapshot(data), orig, 'byte-identical to before the adoption');
  assert.ok((await adoptA(store)).adopted, 'and adoptable again');
});

// ---- cartridge-save generations and committed versions ----
test('a compatible same-region revision plays from the earlier progress and keeps it as its own generation', async () => {
  const {store} = root(); await M.bindRoot(store, expect(GAME));
  await play(store, id(GAME, 'A'), [['cart.sav', B('A-1')], ['cart.sav', B('A-2')]]);
  const b = await play(store, id(GAME, 'B'), [['cart.sav', B('B-1')]]);
  assert.strictEqual(b.decision.kind, 'compatible'); assert.strictEqual(b.seen, 'A-2');
  const f = await fam(store); assert.deepStrictEqual(Object.keys(f.generations).sort(), ['g000001', 'g000002']); assert.strictEqual(f.active, 'g000002');
  assert.strictEqual(str(f.generations.g000001.bytes), 'A-2', 'the earlier progress is kept as it was');
  assert.strictEqual(f.generations.g000002.meta.source.kind, 'adopted'); assert.strictEqual(f.generations.g000002.meta.source.from, 'g000001');
  const c = await play(store, id(GAME, 'C', 2, [1, 2]), []); assert.strictEqual(c.decision.kind, 'compatible', 'a declared readable earlier layout');
});
test('the same build keeps writing its own generation: each write a committed version, the previous one kept, older ones removed', async () => {
  const {store, data} = root(); await M.bindRoot(store, expect(GAME)); await play(store, id(GAME, 'A'), [['cart.sav', B('1')], ['cart.sav', B('2')], ['cart.sav', B('3')]]);
  const f = await fam(store); assert.deepStrictEqual(Object.keys(f.generations), ['g000001']); const m = f.generations.g000001.meta;
  assert.strictEqual(str(f.generations.g000001.bytes), '3'); assert.strictEqual(m.sha256, sha(Buffer.from('3'))); assert.strictEqual(m.version, 3); assert.strictEqual(m.previous.sha256, sha(Buffer.from('2')));
  assert.deepStrictEqual(fs.readdirSync(path.join(data, 'games', GAME.game_id, 'cart', GAME.save_family)).sort(), ['active.json', 'g000001.json', 'g000001.v000002.sav', 'g000001.v000003.sav']);
});
test('unknown compatibility needs the person\'s choice; "start without it" keeps the earlier progress', async () => {
  const {store} = root(); await M.bindRoot(store, expect(GAME)); await play(store, id(GAME, 'A', 1, [1]), [['cart.sav', B('OLD')]]);
  const v2 = id(GAME, 'B', 2, [2]); assert.strictEqual((await M.cartDecision(store, v2)).kind, 'unknown');
  await refused(() => M.session(store, v2), 'choice');
  const f = await play(store, v2, [['cart.sav', B('NEW')]], 'fresh'); assert.strictEqual(f.seen, undefined, 'nothing shown from the earlier progress');
  const x = await fam(store); assert.strictEqual(str(x.generations.g000001.bytes), 'OLD'); assert.strictEqual(x.active, 'g000002'); assert.strictEqual(x.generations.g000002.meta.source.kind, 'new-by-choice');
});
test('unknown compatibility: "use my progress" plays from it and still keeps it', async () => {
  const {store} = root(); await M.bindRoot(store, expect(GAME)); await play(store, id(GAME, 'A', 1, [1]), [['cart.sav', B('OLD')]]);
  const u = await play(store, id(GAME, 'B', 2, [2]), [['cart.sav', B('NEW')]], 'use'); assert.strictEqual(u.seen, 'OLD');
  const x = await fam(store); assert.strictEqual(str(x.generations.g000001.bytes), 'OLD'); assert.strictEqual(x.generations.g000002.meta.source.kind, 'adopted-by-choice');
});
test('equal save sizes do not make two layouts compatible', async () => {
  const {store} = root(); await M.bindRoot(store, expect(GAME)); await play(store, id(GAME, 'A', 1, [1]), [['cart.sav', B('8KB')]]);
  assert.strictEqual((await M.cartDecision(store, id(GAME, 'B', 3, [3]))).kind, 'unknown');
});
test('the decision reads records only, never the saves themselves', async () => {
  const {store, data} = root(); await M.bindRoot(store, expect(GAME)); await play(store, id(GAME, 'A', 1, [1]), [['cart.sav', B('PROGRESS')], ['slot1.ccsstate', state('A')]]); const t = traced(store);
  const reads = await fileReads(data, () => M.cartDecision(t.store, id(GAME, 'B', 2, [2])));
  assert.ok(!reads.some(isSave), 'no save opened: ' + reads.join(', '));
});
// an interruption at any write of a normal update, before or after it: reopening finds a complete committed save (the earlier one or the
// new one, its record agreeing), the earlier bytes still there, and the export and a retry work
async function updateSweep(label, first, second, prepare) {
  const c = root(); await M.bindRoot(c.store, expect(GAME)); await prepare(c.store); const k0 = counting(c.store);
  const {view: v0} = await M.session(k0.store, second.id, {choice: second.choice}); await v0.apply({op: 'put', p: `/data/saves/${second.id.build_content_sha256}/cart.sav`, u8: B('NEWER-COMPLETE')});
  const total = k0.c.n; assert.ok(total >= 2, label + ': writes counted');
  for (let k = 1; k <= total; k++) for (const mode of ['before', 'after']) {
    const {store} = root(); await M.bindRoot(store, expect(GAME)); await prepare(store);
    const {view} = await M.session(faulty(store, k, mode), second.id, {choice: second.choice});
    const r = await view.apply({op: 'put', p: `/data/saves/${second.id.build_content_sha256}/cart.sav`, u8: B('NEWER-COMPLETE')}).then(() => 'ok', () => 'failed');
    const d = await consistent(store), f = d.games[GAME.game_id].families[GAME.save_family], act = str(f.generations[f.active].bytes);
    assert.ok(act === first || act === 'NEWER-COMPLETE', `${label} k=${k} ${mode} (${r}): the active save is complete (${act})`);
    const all = Object.values(f.generations).flatMap(x => [str(x.bytes), x.meta.previous && x.meta.previous.sha256]);
    assert.ok(all.includes(first) || all.includes(sha(Buffer.from(first))), `${label} k=${k} ${mode}: the earlier progress is still recoverable`);
    const {view: again} = await M.session(store, second.id, {choice: second.choice}); await again.apply({op: 'put', p: `/data/saves/${second.id.build_content_sha256}/cart.sav`, u8: B('NEWER-COMPLETE')});
    const g = await fam(store); assert.strictEqual(str(g.generations[g.active].bytes), 'NEWER-COMPLETE', `${label} k=${k} ${mode}: the retry commits`);
    assert.strictEqual(g.generations[g.active].meta.sha256, sha(Buffer.from('NEWER-COMPLETE')));
    assert.ok(Object.values(g.generations).some(x => str(x.bytes) === first || (x.meta.previous && x.meta.previous.sha256 === sha(Buffer.from(first)))), `${label} k=${k} ${mode}: earlier progress kept after the retry`);
    await consistent(store);
  }
}
test('a same-build update interrupted at any write leaves a committed save that matches its record, and the earlier bytes', () =>
  updateSweep('update', 'EARLIER-COMPLETE', {id: id(GAME, 'A')}, st => play(st, id(GAME, 'A'), [['cart.sav', B('EARLIER-COMPLETE')]])));
test('a new revision\'s first save interrupted at any write leaves the earlier generation active and complete, or the new one committed', () =>
  updateSweep('revision', 'EARLIER-COMPLETE', {id: id(GAME, 'B')}, st => play(st, id(GAME, 'A'), [['cart.sav', B('EARLIER-COMPLETE')]])));
test('a revision of unknown compatibility started without the earlier progress, interrupted at any write, keeps the earlier one', () =>
  updateSweep('fresh', 'EARLIER-COMPLETE', {id: id(GAME, 'B', 2, [2]), choice: 'fresh'}, st => play(st, id(GAME, 'A'), [['cart.sav', B('EARLIER-COMPLETE')]])));
test('a removal that fails after a commit is retried at the next commit; nothing but this generation\'s own older versions is ever removed', async () => {
  const {store, data} = root(); await M.bindRoot(store, expect(GAME)); await play(store, id(GAME, 'A'), [['cart.sav', B('V1')], ['cart.sav', B('V2')]]);
  const dir = path.join(data, 'games', GAME.game_id, 'cart', GAME.save_family);
  fs.writeFileSync(path.join(dir, 'notes.txt'), 'NOT OURS'); fs.writeFileSync(path.join(dir, 'g000009.v000001.sav'), 'ANOTHER GENERATION\'S NAME');
  const noDel = {list: () => store.list(), get: p => store.get(p), apply: j => { if (j.op === 'del') throw power(); return store.apply(j); }};
  const {view} = await M.session(noDel, id(GAME, 'A')); await view.apply({op: 'put', p: `/data/saves/${H('A')}/cart.sav`, u8: B('V3')});
  let f = await fam(store); assert.strictEqual(str(f.generations.g000001.bytes), 'V3', 'committed even though the removal failed');
  assert.deepStrictEqual(f.generations.g000001.meta.superseded, ['g000001.v000001.sav']); assert.ok(fs.existsSync(path.join(dir, 'g000001.v000001.sav')));
  await play(store, id(GAME, 'A'), [['cart.sav', B('V4')]]); f = await fam(store);
  assert.deepStrictEqual(fs.readdirSync(dir).sort(), ['active.json', 'g000001.json', 'g000001.v000003.sav', 'g000001.v000004.sav', 'g000009.v000001.sav', 'notes.txt']);
  assert.strictEqual(fs.readFileSync(path.join(dir, 'notes.txt'), 'utf8'), 'NOT OURS');
});

// ---- regions and games stay apart ----
test('different regional releases keep separate identities and progress, even in one library root', async () => {
  const {store} = library(); await M.bindRoot(store, {kind: 'library', edition: 'ccs'});
  await play(store, id(GAME, 'A'), [['cart.sav', B('NA-PROGRESS')]]);
  const eu = await play(store, id(EU, 'E'), []); assert.strictEqual(eu.decision.kind, 'none'); assert.strictEqual(eu.seen, undefined);
  const d = await M.describe(store); assert.ok(d.games[GAME.game_id] && d.games[EU.game_id]); assert.strictEqual(Object.keys(d.games[EU.game_id].families).length, 0);
});
test('a game folder bound to another region is refused', async () => {
  const {store} = library(); await M.bindRoot(store, {kind: 'library', edition: 'ccs'}); await play(store, id(GAME, 'A'), [['cart.sav', B('NA')]]);
  await refused(() => M.session(store, id(Object.assign({}, GAME, {region: 'eu'}), 'A')), 'conflict');
});
test('two games with the same storage key cannot use each other\'s saves', async () => {
  const {store, data} = root('shared-key'); const g1 = key(GAME, 'shared-key'), g2 = key(EU, 'shared-key');
  await M.bindRoot(store, expect(g1)); await play(store, id(g1, 'A'), [['cart.sav', B('ONE')]]); const before = snapshot(data);
  await refused(() => M.bindRoot(store, expect(g2)), 'conflict'); assert.deepStrictEqual(snapshot(data), before);
});
test('two games\' own roots never see each other\'s files', async () => {
  const a = root('game-a'), b = root('game-b'); await M.bindRoot(a.store, expect(key(GAME, 'game-a')));
  await play(a.store, id(key(GAME, 'game-a'), 'A'), [['cart.sav', B('A')]]);
  await M.bindRoot(b.store, expect(key(EU, 'game-b'))); assert.strictEqual((await M.describe(b.store)).games[GAME.game_id], undefined);
});

// ---- save-state generations, per exact build and slot ----
test('a state stays with its own build: another build never sees it, and it stays reachable', async () => {
  const {store} = root(); await M.bindRoot(store, expect(GAME)); await play(store, id(GAME, 'A'), [['slot1.ccsstate', state('A')]]);
  const {view} = await M.session(store, id(GAME, 'B')); assert.strictEqual(await view.get(`/data/saves/${H('B')}/slot1.ccsstate`), undefined);
  assert.ok((await view.all()).every(f => !f.path.includes(H('A'))));
  assert.strictEqual((await slotOf(store, 'A')).generations.length, 1, 'build A\'s state is still kept');
});
test('saving to a slot again adds a state generation: the earlier one stays reachable and exported, the player sees the latest', async () => {
  const {store} = root(); await M.bindRoot(store, expect(GAME)); const first = state('A', 'FIRST-STATE'), second = state('A', 'SECOND-STATE');
  const p = await play(store, id(GAME, 'A'), [['slot1.ccsstate', first], ['slot1.ccsstate', second]]);
  assert.strictEqual(sha(Buffer.from((await p.view.get(`/data/saves/${H('A')}/slot1.ccsstate`)).bytes)), sha(second));
  const sl = await slotOf(store, 'A'); assert.deepStrictEqual(sl.generations.map(x => sha(x.bytes)), [sha(first), sha(second)]); assert.strictEqual(sl.active, 's000002');
  assert.deepStrictEqual(sl.generations.map(x => x.header.platform), ['web-wasm32', 'web-wasm32']);
  const members = await M.zipRead((await M.exportBundle(store)).bytes); const hashes = [...members.values()].map(b => sha(b));
  assert.ok(hashes.includes(sha(first)) && hashes.includes(sha(second)), 'both in the export');
  const {view} = await M.session(store, id(GAME, 'A')); await view.apply({op: 'del', p: `/data/saves/${H('A')}/slot1.ccsstate`});
  const after = await slotOf(store, 'A'); assert.strictEqual(after.active, null, 'the slot is empty'); assert.strictEqual(after.generations.length, 2, 'its states stay');
});
test('a state naming another build is refused by the session, nothing written', async () => {
  const {store, data} = root(); await M.bindRoot(store, expect(GAME)); const {view} = await M.session(store, id(GAME, 'A')); const before = snapshot(data);
  await refused(() => view.apply({op: 'put', p: `/data/saves/${H('A')}/slot1.ccsstate`, u8: state('B')}), 'wrong-build'); assert.deepStrictEqual(snapshot(data), before);
});
test('a state save interrupted at any write leaves the slot on its earlier state or on the new one, every state still there', async () => {
  const first = state('A', 'FIRST'), second = state('A', 'SECOND'); const c = root(); await M.bindRoot(c.store, expect(GAME)); await play(c.store, id(GAME, 'A'), [['slot1.ccsstate', first]]);
  const k0 = counting(c.store); await (await M.session(k0.store, id(GAME, 'A'))).view.apply({op: 'put', p: `/data/saves/${H('A')}/slot1.ccsstate`, u8: second}); const total = k0.c.n;
  for (let k = 1; k <= total; k++) for (const mode of ['before', 'after']) {
    const {store} = root(); await M.bindRoot(store, expect(GAME)); await play(store, id(GAME, 'A'), [['slot1.ccsstate', first]]);
    await (await M.session(faulty(store, k, mode), id(GAME, 'A'))).view.apply({op: 'put', p: `/data/saves/${H('A')}/slot1.ccsstate`, u8: second}).catch(() => {});
    await consistent(store); let sl = await slotOf(store, 'A'); const act = sl.generations.find(x => x.state === sl.active);
    assert.ok([sha(first), sha(second)].includes(sha(act.bytes)), `k=${k} ${mode}`); assert.ok(sl.generations.some(x => sha(x.bytes) === sha(first)));
    await play(store, id(GAME, 'A'), [['slot1.ccsstate', second]]); sl = await slotOf(store, 'A');
    assert.deepStrictEqual(sl.generations.map(x => sha(x.bytes)), [sha(first), sha(second)], `k=${k} ${mode}: retried once, no duplicate`);
  }
});

// ---- version 1 Game Saves files ----
function v1Zip(entries, games) {   // the ccs-game-saves/1 file as tools/companion/saves_transfer.py writes it
  const man = {schema: 'ccs-game-saves/1', app: 'test', made: '2026-11-26T00:00:00Z', platform: 'windows-x86_64', core: 'fceumm ac0d00a7', note: 'x', games};
  return M.zipWrite([{name: 'ccs-game-saves.json', bytes: B(JSON.stringify(man))}, ...entries]);
}
const filesOf = data => Object.entries(snapshot(data)).filter(([k]) => !k.startsWith('journal') && !k.endsWith('/'));
// what two separate runs share: every saved file's name, and the bytes of every save and note (records hold their own times)
const savedOf = data => filesOf(data).map(([k, v]) => k.endsWith('.json') && !/(slot-names|last-used|game)\.json$/.test(k) ? k : k + ' ' + v).sort();
test('an earlier Game Saves file imports its own game\'s saves; another game\'s are refused; nothing active is replaced; importing it again adds nothing', async () => {
  const {store, data} = root(); await M.bindRoot(store, expect(GAME)); await play(store, id(GAME, 'A'), [['cart.sav', B('CURRENT')], ['slot1.ccsstate', state('A', 'MINE')]]);
  const cart = B('FROM-ZIP'), s1 = state('A', 'ZIPSTATE'), s2 = state('A', 'SLOT2');
  const zip = v1Zip([{name: `saves/${H('A')}/cart.sav`, bytes: cart}, {name: `saves/${H('A')}/slot1.ccsstate`, bytes: s1}, {name: `saves/${H('A')}/slot2.ccsstate`, bytes: s2}, {name: `saves/${H('X')}/cart.sav`, bytes: B('OTHER')}],
    [{content_sha256: H('A'), title: 'Test', files: [{name: 'cart.sav', bytes: cart.length, sha256: sha(cart)}, {name: 'slot1.ccsstate', bytes: s1.length, sha256: sha(s1)}, {name: 'slot2.ccsstate', bytes: s2.length, sha256: sha(s2)}]},
     {content_sha256: H('X'), title: 'Other', files: [{name: 'cart.sav', bytes: 5, sha256: sha(Buffer.from('OTHER'))}]}]);
  const acc = {accept: g => g.content_sha256 === H('A') ? id(GAME, 'A') : null};
  const rc = await M.importBundle(store, zip, acc); assert.deepStrictEqual(rc.refused.map(x => x.game), [H('X')]);
  const f = await fam(store); assert.strictEqual(f.active, 'g000001', 'the active progress is not replaced'); assert.strictEqual(str(f.generations.g000002.bytes), 'FROM-ZIP');
  const p = await play(store, id(GAME, 'A'), []); assert.ok(text(await p.view.get(`/data/saves/${H('A')}/slot1.ccsstate`)).endsWith('MINE'), 'an occupied slot keeps its state');
  assert.ok(text(await p.view.get(`/data/saves/${H('A')}/slot2.ccsstate`)).endsWith('SLOT2'), 'an empty slot receives the import');
  const sl = await slotOf(store, 'A'); assert.strictEqual(sl.generations.length, 2); assert.ok(str(sl.generations[0].bytes).endsWith('MINE'));
  assert.ok(str(sl.generations[1].bytes).endsWith('ZIPSTATE'), 'the other slot-1 state is kept as a generation of that slot, reachable');
  const before = filesOf(data), again = await M.importBundle(store, zip, acc);
  assert.ok(again.items.every(x => x.result === 'duplicate' || x.result === 'kept-own'), 'everything is a duplicate the second time');
  assert.deepStrictEqual(filesOf(data), before, 'not one saved file added or changed');
});
test('a damaged or unsafe saves file is refused before anything is written', async () => {
  const {store, data} = root(); await M.bindRoot(store, expect(GAME)); const before = snapshot(data);
  const cart = B('X'); const ok = [{content_sha256: H('A'), files: [{name: 'cart.sav', bytes: 1, sha256: sha(cart)}]}];
  for (const zip of [v1Zip([{name: `saves/${H('A')}/cart.sav`, bytes: B('Y')}], ok), v1Zip([{name: '../escape.sav', bytes: cart}], []), v1Zip([{name: `saves/${H('A')}/cart.sav`, bytes: cart}, {name: 'extra.bin', bytes: cart}], ok), B('not a zip')])
    await refused(() => M.importBundle(store, zip, {accept: () => id(GAME, 'A')}));
  assert.deepStrictEqual(snapshot(data), before);
});

// ---- version 2 export and import, explicit transfer ----
const accTo = g => ({accept: i => i.game_id === g.game_id && i.region === g.region ? Object.assign({}, g, {build_content_sha256: H('A'), cart_layout: 1}) : null});
const gensView = f => Object.values(f.generations).map(x => ({gen_id: x.meta.gen_id, sha256: x.meta.sha256, held: x.held.map(h => h.sha256)})).sort((a, b) => a.gen_id < b.gen_id ? -1 : 1);
test('an empty destination keeps the source\'s active choice and every generation with its identity', async () => {
  const a = root('from'), b = root('to'), ga = key(GAME, 'from'), gb = key(GAME, 'to');
  await M.bindRoot(a.store, expect(ga)); await play(a.store, id(ga, 'A'), [['cart.sav', B('OLDER-REVISION')]]); await play(a.store, id(ga, 'B'), [['cart.sav', B('CURRENT-REVISION')]]);
  await M.bindRoot(b.store, expect(gb)); const srcBefore = snapshot(a.data);
  await M.importBundle(b.store, (await M.exportBundle(a.store)).bytes, accTo(gb));
  assert.strictEqual(await activeText(b.store), 'CURRENT-REVISION', 'the source\'s active generation, not the first one');
  assert.deepStrictEqual(gensView(await fam(b.store)), gensView(await fam(a.store)), 'the same generation IDs and checksums');
  const s = snapshot(a.data); for (const k of Object.keys(srcBefore)) assert.strictEqual(s[k], srcBefore[k], 'the source is unchanged: ' + k);
});
test('an occupied destination keeps its own active choice; the source\'s generations are added', async () => {
  const a = root('from'), b = root('to'), ga = key(GAME, 'from'), gb = key(GAME, 'to');
  await M.bindRoot(a.store, expect(ga)); await play(a.store, id(ga, 'A'), [['cart.sav', B('SOURCE')]]);
  await M.bindRoot(b.store, expect(gb)); await play(b.store, id(gb, 'A'), [['cart.sav', B('TARGET-OWN')]]);
  await M.transfer(a.store, b.store, accTo(gb)); assert.strictEqual(await activeText(b.store), 'TARGET-OWN');
  assert.ok(Object.values((await fam(b.store)).generations).some(x => str(x.bytes) === 'SOURCE'));
});
test('every save family of a game travels with its own history and active choice, never merged', async () => {
  const a = root('from'), b = root('to'), ga = key(GAME, 'from'), gb = key(GAME, 'to'), ga2 = Object.assign({}, ga, {save_family: FAM2});
  await M.bindRoot(a.store, expect(ga)); await play(a.store, id(ga, 'A'), [['cart.sav', B('OLD-FAMILY-1')]]); await play(a.store, id(ga, 'A2'), [['cart.sav', B('OLD-FAMILY-2')]]);
  await play(a.store, id(ga2, 'B'), [['cart.sav', B('NEW-FAMILY')]]); await M.bindRoot(b.store, expect(gb));
  await M.importBundle(b.store, (await M.exportBundle(a.store)).bytes, {accept: i => i.game_id === GAME.game_id ? Object.assign({}, gb, {save_family: FAM2, build_content_sha256: H('B'), cart_layout: 1}) : null});
  for (const f of [GAME.save_family, FAM2]) { const s = await fam(a.store, GAME, f), d = await fam(b.store, GAME, f);
    assert.deepStrictEqual(gensView(d), gensView(s), 'family ' + f); assert.strictEqual(str(d.generations[d.active].bytes), str(s.generations[s.active].bytes)); }
  assert.strictEqual(Object.keys((await fam(b.store, GAME, GAME.save_family)).generations).length, 2, 'inactive history kept');
});
test('states of every build and slot travel with their generations and active choices', async () => {
  const a = root('from'), b = root('to'), ga = key(GAME, 'from'), gb = key(GAME, 'to');
  await M.bindRoot(a.store, expect(ga)); await play(a.store, id(ga, 'A'), [['slot1.ccsstate', state('A', 'A1')], ['slot1.ccsstate', state('A', 'A2')], ['slot3.ccsstate', state('A', 'A3')]]);
  await play(a.store, id(ga, 'B'), [['slot1.ccsstate', state('B', 'B1')]]); await M.bindRoot(b.store, expect(gb));
  await M.transfer(a.store, b.store, accTo(gb));
  for (const [build, slot] of [['A', 'slot1'], ['A', 'slot3'], ['B', 'slot1']]) { const s = await slotOf(a.store, build, slot), d = await slotOf(b.store, build, slot);
    assert.deepStrictEqual(d.generations.map(x => sha(x.bytes)), s.generations.map(x => sha(x.bytes)), build + slot);
    assert.strictEqual(sha(d.generations.find(x => x.state === d.active).bytes), sha(s.generations.find(x => x.state === s.active).bytes)); }
});
test('newer progress of a generation already imported is kept beside it, not called a duplicate, and the active progress stays', async () => {
  const a = root('from'), b = root('to'), ga = key(GAME, 'from'), gb = key(GAME, 'to');
  await M.bindRoot(a.store, expect(ga)); await play(a.store, id(ga, 'A'), [['cart.sav', B('BEFORE-PROGRESS')]]); await M.bindRoot(b.store, expect(gb));
  await M.importBundle(b.store, (await M.exportBundle(a.store)).bytes, accTo(gb));
  await play(a.store, id(ga, 'A'), [['cart.sav', B('AFTER-PROGRESS')]]); const out = (await M.exportBundle(a.store)).bytes;
  const rc = await M.importBundle(b.store, out, accTo(gb)); assert.deepStrictEqual(rc.items.filter(x => x.type === 'cart').map(x => x.result), ['kept-beside']);
  const f = await fam(b.store), g = Object.values(f.generations); assert.strictEqual(g.length, 1, 'one generation identity');
  assert.strictEqual(str(g[0].bytes), 'BEFORE-PROGRESS', 'the active progress is not replaced'); assert.deepStrictEqual(g[0].held.map(h => str(h.bytes)), ['AFTER-PROGRESS'], 'the newer progress is here');
  const before = filesOf(b.data), again = await M.importBundle(b.store, out, accTo(gb));
  assert.deepStrictEqual(again.items.filter(x => x.type === 'cart').map(x => x.result), ['duplicate']); assert.deepStrictEqual(filesOf(b.data), before);
  const c = root('third'); const gc = key(GAME, 'third'); await M.bindRoot(c.store, expect(gc)); await M.transfer(b.store, c.store, accTo(gc));
  assert.deepStrictEqual(gensView(await fam(c.store)), gensView(f), 'the progress kept beside travels on');
});
test('two generations with equal bytes keep both identities; one generation with other bytes on each side keeps both', async () => {
  const a = root('from'), b = root('to'), ga = key(GAME, 'from'), gb = key(GAME, 'to');
  await M.bindRoot(a.store, expect(ga)); await play(a.store, id(ga, 'A'), [['cart.sav', B('SAME-BYTES')]]); await play(a.store, id(ga, 'B'), [['cart.sav', B('SAME-BYTES')]]);
  await M.bindRoot(b.store, expect(gb)); await M.importBundle(b.store, (await M.exportBundle(a.store)).bytes, accTo(gb));
  assert.deepStrictEqual(gensView(await fam(b.store)).map(x => x.gen_id), gensView(await fam(a.store)).map(x => x.gen_id), 'both generation identities');
  // both sides go on from the same generation with different bytes
  const c = root('fork'); const gc = key(GAME, 'fork'); await M.bindRoot(c.store, expect(gc)); await M.importBundle(c.store, (await M.exportBundle(a.store)).bytes, accTo(gc));
  await play(a.store, id(ga, 'B'), [['cart.sav', B('SOURCE-WENT-ON')]]); await play(c.store, id(gc, 'B'), [['cart.sav', B('DESTINATION-WENT-ON')]]);
  await M.importBundle(c.store, (await M.exportBundle(a.store)).bytes, accTo(gc));
  const f = await fam(c.store), x = f.generations[f.active]; assert.strictEqual(str(x.bytes), 'DESTINATION-WENT-ON'); assert.deepStrictEqual(x.held.map(h => str(h.bytes)), ['SOURCE-WENT-ON']);
});
test('importing into an occupied state slot twice keeps one copy of the incoming state, never another', async () => {
  const a = root('from'), b = root('to'), ga = key(GAME, 'from'), gb = key(GAME, 'to');
  await M.bindRoot(a.store, expect(ga)); await M.bindRoot(b.store, expect(gb)); await play(a.store, id(ga, 'A'), [['slot1.ccsstate', state('A', 'SOURCE-STATE')]]);
  await play(b.store, id(gb, 'A'), [['slot1.ccsstate', state('A', 'DESTINATION-STATE')]]); const out = (await M.exportBundle(a.store)).bytes;
  await M.importBundle(b.store, out, accTo(gb)); const once = filesOf(b.data), sl = await slotOf(b.store, 'A');
  assert.strictEqual(sl.generations.length, 2); assert.ok(str(sl.generations[0].bytes).endsWith('DESTINATION-STATE')); assert.ok(str(sl.generations[1].bytes).endsWith('SOURCE-STATE'));
  assert.ok(str(sl.generations.find(x => x.state === sl.active).bytes).endsWith('DESTINATION-STATE'), 'the destination\'s state stays active');
  const again = await M.importBundle(b.store, out, accTo(gb)); assert.ok(again.items.filter(x => x.type === 'state').every(x => x.result === 'duplicate'));
  assert.deepStrictEqual(filesOf(b.data), once, 'no new file, nothing changed'); assert.strictEqual(filesOf(b.data).filter(([k]) => k.endsWith('.ccsstate')).length, 2);
});
test('an import interrupted at any write, before or after it, is completed by a retry with the same result as an uninterrupted one', async () => {
  const a = root('from'), ga = key(GAME, 'from'); await M.bindRoot(a.store, expect(ga));
  await play(a.store, id(ga, 'A'), [['cart.sav', B('ONE')], ['slot1.ccsstate', state('A')], ['slot2.ccsstate', state('A', 'two')], ['slot-names.json', B('{"names":{}}')]]);
  await play(a.store, id(ga, 'B'), [['cart.sav', B('TWO')]]); const out = (await M.exportBundle(a.store)).bytes;
  const prep = async () => { const b = root(); await M.bindRoot(b.store, expect(GAME)); await play(b.store, id(GAME, 'A'), [['cart.sav', B('MINE')], ['slot1.ccsstate', state('A', 'MINE')]]); return b; };
  const c = await prep(), k0 = counting(c.store); await M.importBundle(k0.store, out, {accept: () => id(GAME, 'A')}); const total = k0.c.n, clean = savedOf(c.data);
  for (let k = 1; k <= total; k++) for (const mode of ['before', 'after']) {
    const b = await prep(), mine = snapshot(b.data);
    await M.importBundle(faulty(b.store, k, mode), out, {accept: () => id(GAME, 'A')}).catch(() => {});
    // every earlier save is byte-identical and every active choice the same (a record listing a slot's states may gain an inactive one)
    const mid = snapshot(b.data); for (const p of Object.keys(mine)) if (/\.(sav|ccsstate)$/.test(p)) assert.strictEqual(mid[p], mine[p], `k=${k} ${mode}: earlier save unchanged ${p}`);
    assert.strictEqual(await activeText(b.store), 'MINE', `k=${k} ${mode}: active cartridge save unchanged`);
    const s1 = await slotOf(b.store, 'A'); assert.ok(str(s1.generations.find(x => x.state === s1.active).bytes).endsWith('MINE'), `k=${k} ${mode}: active state unchanged`);
    await consistent(b.store); const rc = await M.importBundle(b.store, out, {accept: () => id(GAME, 'A')}); assert.strictEqual(rc.state, 'done');
    assert.deepStrictEqual(savedOf(b.data), clean, `k=${k} ${mode}: the same saved files as an uninterrupted import`);
    assert.strictEqual(await activeText(b.store), 'MINE', 'the active progress stays');
    const rs = fs.readdirSync(path.join(b.data, 'journal')).map(x => JSON.parse(fs.readFileSync(path.join(b.data, 'journal', x))));
    assert.ok(rs.every(r => r.state === 'done' || r.state === 'completed-by-retry'), `k=${k} ${mode}: every receipt says how it ended`);
  }
});
test('a version 2 file for another game or region is refused', async () => {
  const a = root('from2'), b = root(); const ga = key(EU, 'from2'); await M.bindRoot(a.store, expect(ga)); await play(a.store, id(ga, 'E'), [['cart.sav', B('EU')]]);
  await M.bindRoot(b.store, expect(GAME)); const out = await M.exportBundle(a.store);
  const rc = await M.importBundle(b.store, out.bytes, {accept: i => i.game_id === GAME.game_id && i.region === GAME.region ? id(GAME, 'A') : null});
  assert.strictEqual(rc.refused.length, 1); assert.strictEqual((await M.describe(b.store)).games[EU.game_id], undefined);
});
// a version 2 file edited after it was made: rewrite one member and its manifest entry
async function edited(bytes, change) { const files = await M.zipRead(bytes), man = JSON.parse(Buffer.from(files.get('ccs-game-saves.json')).toString()); change(man, files);
  files.set('ccs-game-saves.json', B(JSON.stringify(man))); return M.zipWrite([...files.entries()].map(([name, b]) => ({name, bytes: b}))); }
test('a version 2 file whose state is listed under another build, or whose pointer names a save it does not hold, is refused, nothing written', async () => {
  const a = root('src'), b = root(); const g = key(GAME, 'src'); await M.bindRoot(a.store, expect(g)); await play(a.store, id(g, 'A'), [['cart.sav', B('C')], ['slot1.ccsstate', state('A')]]);
  const out = (await M.exportBundle(a.store)).bytes; await M.bindRoot(b.store, expect(GAME)); const before = snapshot(b.data);
  const moved = await edited(out, m => { m.games[0].builds[0].content_sha256 = H('B'); });
  await refused(() => M.importBundle(b.store, moved, {accept: () => id(GAME, 'B')}), 'wrong-build');
  const pointer = await edited(out, m => { m.games[0].families[0].active = 'g000099'; });
  await refused(() => M.importBundle(b.store, pointer, {accept: () => id(GAME, 'A')}), 'verify');
  const changed = await edited(out, (m, files) => { files.set(m.games[0].families[0].generations[0].file, B('D')); });
  await refused(() => M.importBundle(b.store, changed, {accept: () => id(GAME, 'A')}), 'verify');
  assert.deepStrictEqual(snapshot(b.data), before);
});

// ---- Classic Cart Studio's own data folder: many games known by content, adopted as a library (the --play saves) ----
test('a Classic Cart Studio data folder is adopted as a library: each game by its content, originals untouched, games kept apart', async () => {
  const {store, data} = library(); fs.mkdirSync(data, {recursive: true}); legacyFolder(data, 'P'); legacyFolder(data, 'Q');
  fs.mkdirSync(path.join(data, 'game-settings')); fs.writeFileSync(path.join(data, 'game-settings', 'defaults.json'), '{}');
  const orig = snapshot(data);
  const lib = {kind: 'library', edition: 'ccs'}, byContent = s => ({content_sha256: s, build_content_sha256: s, cart_layout: null});
  assert.strictEqual((await M.bindRoot(store, lib)).marker, null);
  const res = await M.adoptLegacy(store, lib, null, byContent); assert.ok(res.adopted);
  const after = snapshot(data); for (const k of Object.keys(orig)) assert.strictEqual(after[k], orig[k], 'original kept: ' + k);
  const d = await M.describe(store); assert.ok(d.games['c-' + H('P')] && d.games['c-' + H('Q')]);
  const p = await play(store, byContent(H('P')), []); assert.strictEqual(p.seen, 'LEGACY-CART'); assert.strictEqual(p.decision.kind, 'same');
  assert.ok(text(await p.view.get('/data/game-settings/defaults.json')) !== undefined);
  assert.ok((await p.view.all()).every(f => !f.path.includes(H('Q'))), 'game Q\'s files are not part of game P\'s session');
});
