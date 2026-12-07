/* Saved Progress choices (ccs-saves.js useCart, useHeld, useState, prefGet/prefSet, usage) and one writer per save folder (save-store.js
 * holdWriter), through the real Windows host store, node --test. Made-up saves in new temporary folders only.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_saved_progress.js       (CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto'), {spawn, spawnSync} = require('child_process');
const M = require('../../rom-pipeline/studio/ccs-saves.js');
const {gameRoots, createSaveStore, holdWriter, lockPlace} = require('../host/electron/save-store.js');
const {snapshot} = require('./fixtures.js');
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-progress-'));
const H = n => crypto.createHash('sha256').update('build ' + n).digest('hex');
const B = s => new Uint8Array(Buffer.from(s));
const str = b => b && Buffer.from(b).toString();
let n = 0;
function root(key = 'test-game') { const base = path.join(TMP, 'base' + (++n)); fs.mkdirSync(base); const r = gameRoots(base, key); return {base, r, store: createSaveStore(r.anchor, r.saveChain), data: path.join(r.saveRoot, 'data')}; }
const GAME = {game_id: '0d6a1f4e-2b7c-4c1d-9e8f-123456789abc', region: 'na', save_family: '7f3e2d1c-0b9a-4876-a543-210fedcba987', storage_key: 'test-game', title: 'Test Game'};
const id = (build, layout = 1) => Object.assign({}, GAME, {build_content_sha256: H(build), cart_layout: layout, reads_cart_layouts: [layout]});
const expect = {kind: 'game', edition: 'local', game: {game_id: GAME.game_id, region: GAME.region, storage_key: GAME.storage_key}};
function state(build, payload) { const p = Buffer.from(payload);
  const h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', kind: 'manual', rom_content_sha256: H(build), core: 'fceumm', core_version: 'ac0d00a7', platform: 'web-wasm32', size: p.length, crc32: M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0'), frames: 1, created: '2026-11-26T00:00:00Z'}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }
async function write(store, idn, cart, states = {}) { const {view} = await M.session(store, idn); if (cart) await view.apply({op: 'put', p: `/data/saves/${idn.build_content_sha256}/cart.sav`, u8: B(cart)});
  for (const [slot, b] of Object.entries(states)) await view.apply({op: 'put', p: `/data/saves/${idn.build_content_sha256}/${slot}.ccsstate`, u8: b}); return view; }
async function seen(store, idn, choice) { const {view} = await M.session(store, idn, {choice}); const c = await view.get(`/data/saves/${idn.build_content_sha256}/cart.sav`); return str(c && c.bytes); }
async function refused(f, code) { await assert.rejects(f, e => e instanceof M.SaveError && (!code || e.code === code)); }

test('choosing an earlier cartridge generation makes it the one played; every generation stays', async () => {
  const a = root(); await M.bindRoot(a.store, expect);
  await write(a.store, id('A'), 'FIRST');
  const g1 = (await M.describe(a.store)).games[M.gameKey(id('A'))].families[GAME.save_family].active;
  await write(a.store, id('B'), 'SECOND', {}); // a revision of the same layout: it plays from the earlier progress and writes a new generation
  const d = await M.describe(a.store), fam = d.games[M.gameKey(id('A'))].families[GAME.save_family];
  assert.equal(Object.keys(fam.generations).length, 2); assert.notEqual(fam.active, g1);
  assert.equal(await seen(a.store, id('A')), 'SECOND');
  await M.useCart(a.store, id('A'), g1);
  assert.equal(await seen(a.store, id('A')), 'FIRST');
  const d2 = await M.describe(a.store), fam2 = d2.games[M.gameKey(id('A'))].families[GAME.save_family];
  assert.equal(fam2.active, g1); assert.equal(Object.keys(fam2.generations).length, 2);
  assert.deepEqual(Object.values(fam2.generations).map(g => str(g.bytes)).sort(), ['FIRST', 'SECOND']);
});

test('a generation whose copy no longer matches its record is refused; the one in use stays', async () => {
  const a = root(); await M.bindRoot(a.store, expect);
  await write(a.store, id('A'), 'FIRST'); const k = M.gameKey(id('A'));
  const g1 = (await M.describe(a.store)).games[k].families[GAME.save_family].active;
  await write(a.store, id('B'), 'SECOND');
  const rec = (await M.describe(a.store)).games[k].families[GAME.save_family].generations[g1].meta;
  fs.writeFileSync(path.join(a.data, 'games', k, 'cart', GAME.save_family, rec.file), 'DAMAGED');
  const before = snapshot(a.data);
  await refused(() => M.useCart(a.store, id('A'), g1), 'damaged');
  assert.deepEqual(snapshot(a.data), before); assert.equal(await seen(a.store, id('A')), 'SECOND');
  await refused(() => M.useCart(a.store, id('A'), 'g000099'), 'missing');
});

test('progress kept beside a generation becomes a new generation of its own when chosen; the kept copy stays', async () => {
  const a = root(), b = root(); await M.bindRoot(a.store, expect); await M.bindRoot(b.store, expect);
  await write(a.store, id('A'), 'MINE');
  const ex = await M.exportBundle(a.store);   // the same generation elsewhere, with other bytes
  await M.importBundle(b.store, ex.bytes, {accept: () => id('A')});
  { const {view} = await M.session(b.store, id('A')); await view.apply({op: 'put', p: `/data/saves/${H('A')}/cart.sav`, u8: B('THEIRS')}); }
  await M.importBundle(a.store, (await M.exportBundle(b.store)).bytes, {accept: () => id('A')});
  const k = M.gameKey(id('A')), fam = (await M.describe(a.store)).games[k].families[GAME.save_family], g = fam.generations[fam.active];
  assert.equal(str(g.bytes), 'MINE'); assert.equal(g.held.length, 1); assert.equal(str(g.held[0].bytes), 'THEIRS');
  const r = await M.useHeld(a.store, id('A'), fam.active, g.held[0].held);
  assert.equal(await seen(a.store, id('A')), 'THEIRS');
  const f2 = (await M.describe(a.store)).games[k].families[GAME.save_family];
  assert.equal(f2.active, r.generation); assert.equal(f2.generations[r.generation].meta.source.kind, 'chosen');
  assert.equal(str(f2.generations[fam.active].bytes), 'MINE'); assert.equal(str(f2.generations[fam.active].held[0].bytes), 'THEIRS');
});

test('an earlier state of a slot is put back; the state it held stays in its history; another build\'s states are never offered', async () => {
  const a = root(); await M.bindRoot(a.store, expect);
  await write(a.store, id('A'), null, {slot1: state('A', 'ONE')}); await write(a.store, id('A'), null, {slot1: state('A', 'TWO')});
  const k = M.gameKey(id('A')), sl = (await M.describe(a.store)).games[k].builds[H('A')].slots.slot1;
  assert.equal(sl.generations.length, 2); const first = sl.generations[0].state, second = sl.active; assert.notEqual(first, second);
  await M.useState(a.store, id('A'), 'slot1', first);
  const {view} = await M.session(a.store, id('A')); const got = await view.get(`/data/saves/${H('A')}/slot1.ccsstate`);
  assert.ok(Buffer.from(got.bytes).toString().endsWith('ONE'));
  const sl2 = (await M.describe(a.store)).games[k].builds[H('A')].slots.slot1; assert.equal(sl2.active, first); assert.equal(sl2.generations.length, 2);
  await refused(() => M.useState(a.store, id('B'), 'slot1', first), 'missing');   // build B has no such slot: A's states stay A's
  await refused(() => M.useState(a.store, id('A'), 'slot9', first), 'name');
});

test('Button pictures: kept in the root after its record is checked; only known preferences; a root of another game is refused', async () => {
  const a = root(); await refused(() => M.prefSet(a.store, 'button-pictures', 'nes'), 'unbound');
  await M.bindRoot(a.store, expect);
  assert.equal(await M.prefGet(a.store, 'button-pictures'), undefined);
  await M.prefSet(a.store, 'button-pictures', 'switch-pro'); assert.equal(await M.prefGet(a.store, 'button-pictures'), 'switch-pro');
  await refused(() => M.prefSet(a.store, '../other', 'x'), 'name');
  const u = await M.usage(a.store); assert.ok(u.files >= 2 && u.limits.files === 4000 && u.reserve.files === 16);
});

test('Button pictures: a changed choice replaces its record within the bounds; without room it is refused and the earlier choice kept', async () => {
  const base = path.join(TMP, 'small' + (++n)); fs.mkdirSync(base); const r = gameRoots(base, 'test-game');
  const store = createSaveStore(r.anchor, r.saveChain, {limits: {files: 3, bytes: 1 << 20}}); await M.bindRoot(store, expect);
  await M.prefSet(store, 'button-pictures', 'nes');
  fs.writeFileSync(path.join(r.saveRoot, 'data', 'prefs', 'filler.json'), '{}');   // the store is exactly full (3 files)
  await M.prefSet(store, 'button-pictures', 'xbox'); assert.equal(await M.prefGet(store, 'button-pictures'), 'xbox');   // a replacement fits
  fs.writeFileSync(path.join(r.saveRoot, 'data', 'prefs', 'filler2.json'), '{}');  // now past the bound
  const pf = path.join(r.saveRoot, 'data', 'prefs', 'button-pictures.json'), before = fs.readFileSync(pf);
  await assert.rejects(() => M.prefSet(store, 'button-pictures', 'generic'));
  assert.deepEqual(fs.readFileSync(pf), before);
});

// ---- one writer per save folder ----
const HOLDER = `const {holdWriter}=require(${JSON.stringify(path.join(__dirname, '..', 'host', 'electron', 'save-store.js'))});
const [a, ...chain]=process.argv.slice(1); try{ const h=holdWriter(a, chain); process.stdout.write('held\\n'); setInterval(()=>{}, 1000); }catch(e){ process.stdout.write('refused '+(e.code||'')+'\\n'); process.exit(3); }`;
function holder(anchor, chain) { return new Promise(res => { const p = spawn(process.execPath, ['-e', HOLDER, anchor, ...chain], {stdio: ['ignore', 'pipe', 'inherit']}); let out = '';
  p.stdout.on('data', d => { out += d; if (/held|refused/.test(out)) res({p, out: out.trim()}); }); p.on('exit', c => res({p, out: out.trim(), code: c})); }); }

test('a second program on the same save folder is refused while the first holds it; nothing in the folder is changed', async () => {
  const a = root(); await M.bindRoot(a.store, expect); await write(a.store, id('A'), 'SAVE');
  const first = await holder(a.r.anchor, a.r.saveChain); assert.equal(first.out, 'held');
  const before = snapshot(a.data);
  const second = await holder(a.r.anchor, a.r.saveChain); assert.match(second.out, /^refused busy/);
  assert.throws(() => holdWriter(a.r.anchor, a.r.saveChain), e => e.code === 'busy');   // this program too
  assert.deepEqual(snapshot(a.data), before);
  first.p.kill(); await new Promise(r => first.p.on('exit', r));
  const h = holdWriter(a.r.anchor, a.r.saveChain); assert.ok(h.held()); h.release();
});

test('a program that crashed while holding the folder does not block the next one (Windows releases the hold)', async () => {
  const a = root(); const first = await holder(a.r.anchor, a.r.saveChain); assert.equal(first.out, 'held');
  spawnSync('taskkill', ['/PID', String(first.p.pid), '/F']); await new Promise(r => first.p.on('exit', r));
  assert.ok(fs.existsSync(path.join(a.r.anchor, 'CCS', 'test-game', 'Locks', 'Local.lock')));   // the file is still there; it is not what decides
  const next = await holder(a.r.anchor, a.r.saveChain); assert.equal(next.out, 'held'); next.p.kill();
});

test('two games\' folders are held independently; the hold names its holder for a person reading it', async () => {
  const a = root('game-one'), b = root('game-two');
  const ha = holdWriter(a.r.anchor, a.r.saveChain), hb = holdWriter(b.r.anchor, b.r.saveChain); assert.ok(ha.held() && hb.held());
  const other = await holder(b.r.anchor, b.r.saveChain); assert.match(other.out, /^refused/);
  ha.release(); hb.release(); const again = holdWriter(a.r.anchor, a.r.saveChain); again.release();
});

test('a writer lock behind a link is refused before anything is held or read', async () => {
  const a = root(), target = path.join(TMP, 'elsewhere' + (++n)); fs.mkdirSync(target); fs.writeFileSync(path.join(target, 'sentinel.txt'), 'x');
  fs.rmSync(a.r.saveRoot, {recursive: true}); fs.symlinkSync(target, a.r.saveRoot, 'junction');
  assert.throws(() => holdWriter(a.r.anchor, a.r.saveChain), e => e.code === 'redirect');
  assert.deepEqual(fs.readdirSync(target), ['sentinel.txt']);
});

// ---- where the locks are: outside every save folder (a Steam account's folder is carried whole by Steam Auto-Cloud) ----
test('each save area has its own lock outside every save folder: Local, Guest and each account, two games apart', async () => {
  const base = path.join(TMP, 'locks' + (++n)); fs.mkdirSync(base);
  const area = (key, a) => gameRoots(base, key, a), A1 = '76561198000000001', A2 = '76561198000000002';
  const roots = [area('game-one', 'local'), area('game-one', 'guest'), area('game-one', {steam: A1}), area('game-one', {steam: A2}), area('game-two', {steam: A1})];
  const holds = roots.map(r => holdWriter(r.anchor, r.saveChain)); assert.ok(holds.every(h => h.held()), 'five areas, five independent holds');
  assert.deepStrictEqual(roots.map(r => lockPlace(r.saveChain).name), ['Local.lock', 'Guest.lock', `Steam-${A1}.lock`, `Steam-${A2}.lock`, `Steam-${A1}.lock`]);
  assert.deepStrictEqual(fs.readdirSync(path.join(base, 'CCS', 'game-one', 'Locks')).sort(), ['Guest.lock', 'Local.lock', `Steam-${A1}.lock`, `Steam-${A2}.lock`]);
  assert.deepStrictEqual(fs.readdirSync(path.join(base, 'CCS', 'game-two', 'Locks')), [`Steam-${A1}.lock`], 'the same account in another game: that game\'s own lock');
  for (const r of roots) assert.ok(!fs.readdirSync(r.saveRoot).some(f => /lock/i.test(f)), 'no lock inside a save folder');
  // the same area from another program: refused; another area of the same game: held
  const other = await holder(base, roots[2].saveChain); assert.match(other.out, /^refused busy/);
  holds[2].release(); const next = await holder(base, roots[2].saveChain); assert.equal(next.out, 'held'); next.p.kill(); await new Promise(r => next.p.on('exit', r));
  for (const h of holds) h.release();
  assert.throws(() => holdWriter(base, ['CCS', 'game-one', 'Engine']), e => e.code === 'name', 'only a save area has a writer lock');
  assert.throws(() => holdWriter(base, ['CCS', 'game-one', 'Steam', '12345']), e => e.code === 'name');
});

test('a lock folder behind a link is refused before anything is held or read', async () => {
  const a = root(), locks = path.join(a.r.anchor, 'CCS', 'test-game', 'Locks'), target = path.join(TMP, 'elsewhere' + (++n)); fs.mkdirSync(target); fs.writeFileSync(path.join(target, 'sentinel.txt'), 'x');
  fs.rmSync(locks, {recursive: true, force: true}); fs.symlinkSync(target, locks, 'junction');
  assert.throws(() => holdWriter(a.r.anchor, a.r.saveChain), e => e.code === 'redirect');
  assert.deepEqual(fs.readdirSync(target), ['sentinel.txt']);
});
