/* Moving a Steam edition's Guest progress into a confirmed Steam account (ccs-saves.js moveScan / offerState / offerSet / movePlan /
 * moveRun / moveOpen) through the real Windows host store (save-store.js), node --test. Every case uses new temporary folders and made-up
 * saves (no game file, no real save, no Steam). Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_guest_move.js       (CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto');
const M = require('../../rom-pipeline/studio/ccs-saves.js');
const P = require('../package/ccs-game-package.js');
const {gameRoots, createSaveStore, holdWriter} = require('../host/electron/save-store.js');
const {snapshot} = require('./fixtures.js');
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-guest-'));
const H = n => crypto.createHash('sha256').update('build ' + n).digest('hex');
const B = s => new Uint8Array(Buffer.from(s));
const str = b => b && Buffer.from(b).toString();
const A = '76561198000000001', BB = '76561198000000002';
const GAME = {game_id: '0d6a1f4e-2b7c-4c1d-9e8f-123456789abc', region: 'na', save_family: '7f3e2d1c-0b9a-4876-a543-210fedcba987', storage_key: 'test-game', title: 'Test Game'};
const TWO = {game_id: '5b1e2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c5d', region: 'na', save_family: '9a8b7c6d-5e4f-4321-8a9b-0c1d2e3f4a5b', storage_key: 'game-two', title: 'Game Two'};
const id = (g = GAME, build = 'A') => Object.assign({}, g, {build_content_sha256: H(build), cart_layout: 1, reads_cart_layouts: [1]});
const expect = (g, edition) => ({kind: 'game', edition, game: {game_id: g.game_id, region: g.region, storage_key: g.storage_key}});
function state(build, payload = 'STATE') { const p = Buffer.from(payload);
  const h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', kind: 'manual', rom_content_sha256: H(build), core: 'fceumm', core_version: 'ac0d00a7', platform: 'web-wasm32', size: p.length, crc32: M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0'), frames: 1, created: '2026-11-26T00:00:00Z'}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }
let n = 0;
// one Windows user's app data: this game's Guest, two accounts and Local, and a second game's (each its own folder, store and record)
async function machine() {
  const base = path.join(TMP, 'm' + (++n)); fs.mkdirSync(base);
  const area = (g, a, ed) => { const r = gameRoots(base, g.storage_key, a); return {store: createSaveStore(r.anchor, r.saveChain), data: path.join(r.saveRoot, 'data'), ed, g}; };
  const m = {base, guest: area(GAME, 'guest', 'guest'), a: area(GAME, {steam: A}, 'steam:' + A), b: area(GAME, {steam: BB}, 'steam:' + BB), local: area(GAME, 'local', 'local'),
    guest2: area(TWO, 'guest', 'guest'), a2: area(TWO, {steam: A}, 'steam:' + A)};
  for (const k of ['a', 'b', 'local', 'a2']) await M.bindRoot(m[k].store, expect(m[k].g, m[k].ed));
  return m; }
async function guestRoot(m, g = GAME) { await M.bindRoot((g === GAME ? m.guest : m.guest2).store, expect(g, 'guest')); }
async function play(store, idn, writes) { const {view} = await M.session(store, idn, {});
  for (const [p, b] of writes) await view.apply({op: 'put', p: `/data/saves/${idn.build_content_sha256}/${p}`, u8: b}); return view; }
const fam = async (store, g = GAME) => { const d = (await M.describe(store)).games[g.game_id]; return d ? d.families[g.save_family] : null; };
const activeCart = async (store, g = GAME) => { const f = await fam(store, g); return f && f.active ? str(f.generations[f.active].bytes) : null; };
const slot = async (store, s = 'slot1', g = GAME, build = 'A') => { const d = (await M.describe(store)).games[g.game_id]; return d && d.builds[H(build)] ? d.builds[H(build)].slots[s] : null; };
const activeState = async (store, s) => { const x = await slot(store, s); if (!x || !x.active) return null; const e = x.generations.find(y => y.state === x.active); return str(e.bytes).slice(-40); };
const pref = async store => M.prefGet(store, 'button-pictures');
async function consistent(store) { const d = await M.describe(store);
  for (const g of Object.values(d.games)) { for (const f of Object.values(g.families)) { assert.ok(!f.active_missing); for (const x of Object.values(f.generations)) { assert.ok(x.ok); for (const h of x.held) assert.ok(h.ok); } }
    for (const b of Object.values(g.builds)) for (const sl of Object.values(b.slots)) for (const x of sl.generations) assert.ok(x.ok); }
  await M.exportBundle(store); return d; }
// every cartridge-save and state checksum the account holds, counted (a double import shows as a count above 1)
async function counts(store, g = GAME) { const d = (await M.describe(store)).games[g.game_id], c = new Map(); if (!d) return c; const add = k => c.set(k, (c.get(k) || 0) + 1);
  for (const f of Object.values(d.families)) for (const x of Object.values(f.generations)) { add('cart:' + x.meta.sha256); for (const h of x.held) add('held:' + h.sha256); }   // by checksum: generation IDs differ between machines
  for (const b of Object.values(d.builds)) for (const [s, sl] of Object.entries(b.slots)) for (const x of sl.generations) add('state:' + s + ':' + x.sha256);
  return c; }
const run = (m, plan, o) => M.moveRun(m.guest.store, m.a.store, id(), plan, o);
const plan = m => M.movePlan(m.guest.store, m.a.store, id(), A);
const guestEmpty = async m => (await M.moveScan(m.guest.store, id(), {steamId: A})).entries.length === 0;
// a store whose writes and reads can fail where a test says
function faulty(store, f) { return {list: () => store.list(), limits: () => store.limits(), get: p => f.get ? f.get(p, () => store.get(p)) : store.get(p), apply: j => f.apply ? f.apply(j, () => store.apply(j)) : store.apply(j)}; }
const power = () => Object.assign(new Error('power lost'), {ccsWhy: 'power lost'});

// ---- roots: two games, two accounts, Guest and Local never share a folder or a record ----
test('two games, two accounts, Guest and Local: six separate folders, each bound to its own game and edition', async () => {
  const m = await machine(); await guestRoot(m); await guestRoot(m, TWO); await M.bindRoot(m.guest.store, expect(GAME, 'guest'));
  const dirs = ['guest', 'a', 'b', 'local', 'guest2', 'a2'].map(k => m[k].data); assert.strictEqual(new Set(dirs).size, 6);
  assert.deepStrictEqual(dirs.map(d => path.relative(m.base, d).split(path.sep).slice(1, 4).join('/')),
    ['test-game/Guest/data', `test-game/Steam/${A}`, `test-game/Steam/${BB}`, 'test-game/Local/data', 'game-two/Guest/data', `game-two/Steam/${A}`]);
  for (const [k, ed] of [['guest', 'guest'], ['a', 'steam:' + A], ['b', 'steam:' + BB], ['local', 'local']]) assert.strictEqual(JSON.parse(fs.readFileSync(path.join(m[k].data, 'ccs-root.json'))).edition, ed);
  // a root opened as another edition or another game is refused before any save is read
  await assert.rejects(M.bindRoot(m.guest.store, expect(GAME, 'steam:' + A)), e => e.code === 'root');
  await assert.rejects(M.bindRoot(m.a.store, expect(GAME, 'steam:' + BB)), e => e.code === 'root');
  await assert.rejects(M.bindRoot(m.a.store, expect(GAME, 'guest')), e => e.code === 'root');
  await assert.rejects(M.bindRoot(m.local.store, expect(GAME, 'guest')), e => e.code === 'root');
  await assert.rejects(M.bindRoot(m.a2.store, expect(GAME, 'steam:' + A)), e => e.code === 'conflict');
  // progress in one is in none of the others
  await play(m.guest.store, id(), [['cart.sav', B('GUEST')]]); await play(m.a.store, id(), [['cart.sav', B('ACCOUNT A')]]); await play(m.b.store, id(), [['cart.sav', B('ACCOUNT B')]]);
  await play(m.local.store, id(), [['cart.sav', B('LOCAL')]]); await play(m.a2.store, id(TWO), [['cart.sav', B('GAME TWO A')]]);
  assert.deepStrictEqual(await Promise.all([m.guest, m.a, m.b, m.local].map(x => activeCart(x.store))), ['GUEST', 'ACCOUNT A', 'ACCOUNT B', 'LOCAL']);
  assert.strictEqual(await activeCart(m.a2.store, TWO), 'GAME TWO A'); assert.strictEqual(await fam(m.a2.store), null, 'game two\'s account folder holds nothing of game one');
});

test('a move names its account: another account\'s folder, Local, or another game\'s Guest is refused before anything is read or written', async () => {
  const m = await machine(); await guestRoot(m); await play(m.guest.store, id(), [['cart.sav', B('GUEST')]]);
  await guestRoot(m, TWO); const before = [m.guest, m.a, m.b, m.local, m.guest2].map(x => snapshot(x.data));
  await assert.rejects(M.movePlan(m.guest.store, m.b.store, id(), A), e => e.code === 'root', 'account B\'s folder for a move into A');
  await assert.rejects(M.movePlan(m.guest.store, m.local.store, id(), A), e => e.code === 'root', 'Local is not an account');
  await assert.rejects(M.movePlan(m.local.store, m.a.store, id(), A), e => e.code === 'root', 'Local is not Guest');
  await assert.rejects(M.movePlan(m.guest2.store, m.a.store, id(), A), e => e.code === 'conflict', 'another game\'s Guest');
  await assert.rejects(M.movePlan(m.guest.store, m.a.store, id(), '1234'), e => e.code === 'identity', 'not a SteamID64');
  assert.deepStrictEqual([m.guest, m.a, m.b, m.local, m.guest2].map(x => snapshot(x.data)), before);
});

// ---- offers ----
test('offers: none for an empty Guest; once per new set per account; declining suppresses the unchanged set; new progress is new; a queued move is not offered again', async () => {
  const m = await machine();
  assert.deepStrictEqual(await M.offerState(m.guest.store, id(), A), {offer: false, queued: false, digest: null}, 'a Guest area never used: nothing is offered and nothing is created');
  assert.ok(!fs.existsSync(m.guest.data) || !fs.readdirSync(m.guest.data).length);
  await guestRoot(m); assert.strictEqual((await M.offerState(m.guest.store, id(), A)).offer, false, 'bound but empty');
  await play(m.guest.store, id(), [['cart.sav', B('G1')]]);
  const s1 = await M.offerState(m.guest.store, id(), A); assert.ok(s1.offer && s1.digest);
  await M.offerSet(m.guest.store, id(), A, 'declined', s1.digest);
  assert.strictEqual((await M.offerState(m.guest.store, id(), A)).offer, false, 'declined: not offered again to A');
  assert.strictEqual((await M.offerState(m.guest.store, id(), BB)).offer, true, 'another account is offered the same set');
  await play(m.guest.store, id(), [['cart.sav', B('G2')]]);
  const s2 = await M.offerState(m.guest.store, id(), A); assert.ok(s2.offer && s2.digest !== s1.digest, 'new progress: offered again');
  await play(m.guest.store, id(), [['slot1.ccsstate', state('A', 'S1')]]);
  assert.ok((await M.offerState(m.guest.store, id(), A)).offer, 'a new state is new progress');
  await M.offerSet(m.guest.store, id(), A, 'queued', (await M.offerState(m.guest.store, id(), A)).digest);
  const q = await M.offerState(m.guest.store, id(), A); assert.ok(q.queued && !q.offer);
  await play(m.guest.store, id(), [['cart.sav', B('G3')]]);
  assert.ok(!(await M.offerState(m.guest.store, id(), A)).offer, 'still queued: the move checks everything again at the next start from Steam');
  await M.offerSet(m.guest.store, id(), A, 'clear'); assert.ok((await M.offerState(m.guest.store, id(), A)).offer);
});

// ---- a whole move ----
test('no account progress: everything eligible moves together, becomes active, Button Pictures move; Guest entries are deleted; a receipt in the account', async () => {
  const m = await machine(); await guestRoot(m);
  await play(m.guest.store, id(), [['cart.sav', B('GUEST CART')], ['slot1.ccsstate', state('A', 'GUEST S1')], ['slot2.ccsstate', state('A', 'GUEST S2')]]);
  await play(m.guest.store, id(), [['slot1.ccsstate', state('A', 'GUEST S1 b')]]);   // two generations of slot 1: both move
  await M.prefSet(m.guest.store, 'button-pictures', 'xbox');
  await M.offerSet(m.guest.store, id(), A, 'queued', (await M.offerState(m.guest.store, id(), A)).digest);
  const p = await plan(m); assert.deepStrictEqual(p.conflicts, []); assert.strictEqual(p.fills.length, 3);
  assert.deepStrictEqual(p.pictures, {guest: 'xbox', account: null, question: false, equal: false});
  const stages = []; const r = await run(m, p, {stage: s => stages.push(s)});
  assert.strictEqual(r.state, 'done'); assert.deepStrictEqual(stages, ['copy', 'verify', 'finish', 'delete']);
  assert.strictEqual(await activeCart(m.a.store), 'GUEST CART'); assert.ok((await activeState(m.a.store, 'slot1')).endsWith('GUEST S1 b'));
  assert.ok((await activeState(m.a.store, 'slot2')).endsWith('GUEST S2')); assert.strictEqual((await slot(m.a.store, 'slot1')).generations.length, 2, 'the history moves too');
  assert.strictEqual(await pref(m.a.store), 'xbox'); assert.strictEqual(await pref(m.guest.store), undefined, 'Guest now uses Automatic');
  assert.ok(await guestEmpty(m)); assert.strictEqual(await activeCart(m.guest.store), null);
  const receipts = fs.readdirSync(path.join(m.a.data, 'journal')).filter(f => f.startsWith('receipt-')); assert.strictEqual(receipts.length, 1);
  assert.strictEqual(JSON.parse(fs.readFileSync(path.join(m.a.data, 'journal', receipts[0]))).kind, 'guest-move');
  assert.strictEqual((await M.offerState(m.guest.store, id(), A)).queued, false, 'the queued move is cleared');
  assert.ok(!fs.existsSync(path.join(m.b.data, 'games')), 'account B untouched'); await consistent(m.a.store); await consistent(m.guest.store);
});

test('conflicts: both versions kept in the account, the account\'s stays active unless Guest is chosen, the other reachable in history', async () => {
  const m = await machine(); await guestRoot(m);
  await play(m.a.store, id(), [['cart.sav', B('ACCOUNT CART')], ['slot1.ccsstate', state('A', 'ACCOUNT S1')], ['slot2.ccsstate', state('A', 'ACCOUNT S2')]]);
  await play(m.guest.store, id(), [['cart.sav', B('GUEST CART')], ['slot1.ccsstate', state('A', 'GUEST S1')], ['slot2.ccsstate', state('A', 'GUEST S2')]]);
  const p = await plan(m); assert.strictEqual(p.conflicts.length, 3);
  for (const c of p.conflicts) { assert.ok(c.account.recorded && c.guest.recorded, 'both recorded dates are shown'); }
  const k = t => p.conflicts.find(c => c.kind === t[0] && (t[0] === 'cart' || c.slot === t[1])).key;
  const r = await run(m, p, {choices: {[k(['state', 'slot1'])]: 'guest'}}); assert.strictEqual(r.state, 'done');
  assert.strictEqual(await activeCart(m.a.store), 'ACCOUNT CART', 'default: the account stays active');
  assert.ok((await activeState(m.a.store, 'slot1')).endsWith('GUEST S1'), 'chosen: Guest active');
  assert.ok((await activeState(m.a.store, 'slot2')).endsWith('ACCOUNT S2'));
  const f = await fam(m.a.store); assert.deepStrictEqual(Object.values(f.generations).map(x => str(x.bytes)).sort(), ['ACCOUNT CART', 'GUEST CART'], 'both cartridge saves kept');
  for (const s of ['slot1', 'slot2']) assert.strictEqual((await slot(m.a.store, s)).generations.length, 2, s + ': both states kept');
  assert.ok(await guestEmpty(m)); await consistent(m.a.store);
});

test('the same generation with other bytes: kept beside the account\'s; chosen, it becomes a generation of its own; dates never choose', async () => {
  const m = await machine(); await guestRoot(m);
  await play(m.a.store, id(), [['cart.sav', B('SHARED START')]]);
  // Guest holds the same generation (same ID), then Guest progress moved it on
  const ex = await M.exportBundle(m.a.store); await M.importBundle(m.guest.store, ex.bytes, {accept: x => x.game_id === GAME.game_id ? id() : null});
  await play(m.guest.store, id(), [['cart.sav', B('GUEST LATER')]]);
  await play(m.a.store, id(), [['cart.sav', B('ACCOUNT LATER')]]);
  const p = await plan(m); assert.strictEqual(p.conflicts.length, 1);
  const r = await run(m, p, {choices: {[p.conflicts[0].key]: 'guest'}}); assert.strictEqual(r.state, 'done');
  assert.strictEqual(await activeCart(m.a.store), 'GUEST LATER');
  const f = await fam(m.a.store), all = Object.values(f.generations).flatMap(x => [str(x.bytes), ...x.held.map(h => str(h.bytes))]);
  assert.ok(all.includes('ACCOUNT LATER') && all.filter(x => x === 'GUEST LATER').length === 2, 'the account\'s generation and the kept copy stay; the chosen copy is a generation of its own');
  await consistent(m.a.store);
});

test('Button Pictures: equal (no question, Guest\'s entry recorded as moved and deleted); different and kept (Guest\'s stays); different and Guest\'s chosen (moved, deleted)', async () => {
  for (const [g, a, answer, wantA, wantG] of [['nes', 'nes', null, 'nes', undefined], ['nes', 'xbox', 'account', 'xbox', 'nes'], ['nes', 'xbox', 'guest', 'nes', undefined], [null, 'xbox', null, 'xbox', undefined]]) {
    const m = await machine(); await guestRoot(m); await play(m.guest.store, id(), [['cart.sav', B('G')]]);
    if (g) await M.prefSet(m.guest.store, 'button-pictures', g); await M.prefSet(m.a.store, 'button-pictures', a);
    const p = await plan(m); assert.strictEqual(p.pictures.question, !!g && g !== a); assert.strictEqual(p.pictures.equal, g === a);
    await run(m, p, {pictures: answer});
    assert.strictEqual(await pref(m.a.store), wantA, `${g}/${a}/${answer}: the account's choice`); assert.strictEqual(await pref(m.guest.store), wantG, `${g}/${a}/${answer}: Guest's`);
  }
});

test('what cannot move stays in Guest unchanged, with its reason; everything eligible still moves', async () => {
  const m = await machine(); await guestRoot(m);
  await play(m.guest.store, id(), [['cart.sav', B('GOOD CART')], ['slot1.ccsstate', state('A', 'GOOD S1')], ['slot2.ccsstate', state('A', 'BAD S2')]]);
  const base = path.join(m.guest.data, 'games', GAME.game_id), b2 = path.join(base, 'builds', H('A'));
  // slot 2's state no longer matches its record; an unknown file the player never writes; a slot 3 whose header names another build
  const s2 = JSON.parse(fs.readFileSync(path.join(b2, 'slot2.json'))); fs.writeFileSync(path.join(b2, s2.generations[0].file), Buffer.from('changed bytes'));
  fs.writeFileSync(path.join(base, 'mystery.bin'), 'not a save');
  const wrong = state('Z', 'OTHER BUILD'), sid = 's000001'; fs.writeFileSync(path.join(b2, `slot3.${sid}.ccsstate`), wrong);
  fs.writeFileSync(path.join(b2, 'slot3.json'), JSON.stringify({schema: 'ccs-state-slot/1', build: H('A'), slot: 'slot3', active: sid, generations: [{state: sid, file: `slot3.${sid}.ccsstate`, sha256: crypto.createHash('sha256').update(wrong).digest('hex'), length: wrong.length}]}));
  const keep = snapshot(m.guest.data);
  const p = await plan(m); const why = p.refused.map(r => r.why).sort(); assert.deepStrictEqual(why, ['format', 'integrity', 'state']);
  const r = await run(m, p); assert.strictEqual(r.state, 'done');
  assert.strictEqual(await activeCart(m.a.store), 'GOOD CART'); assert.ok((await activeState(m.a.store, 'slot1')).endsWith('GOOD S1'));
  assert.strictEqual(await slot(m.a.store, 'slot2'), undefined, 'the damaged state did not move');
  const now = snapshot(m.guest.data);
  for (const f of [path.join('games', GAME.game_id, 'mystery.bin'), path.join('games', GAME.game_id, 'builds', H('A'), 'slot2.json'), path.join('games', GAME.game_id, 'builds', H('A'), s2.generations[0].file),
    path.join('games', GAME.game_id, 'builds', H('A'), 'slot3.json'), path.join('games', GAME.game_id, 'builds', H('A'), `slot3.${sid}.ccsstate`)].map(x => x.replace(/\\/g, '/')))
    assert.strictEqual(now[f], keep[f], f + ' stays exactly as it was');
});

test('a file the store cannot read stays with its reason ("could not be read")', async () => {
  const m = await machine(); await guestRoot(m); await play(m.guest.store, id(), [['cart.sav', B('C')], ['slot1.ccsstate', state('A', 'S')]]);
  const g = faulty(m.guest.store, {get: (p, go) => /slot1\.s[0-9]+\.ccsstate$/.test(p) ? Promise.reject(power()) : go()});
  const p = await M.movePlan(g, m.a.store, id(), A); assert.deepStrictEqual(p.refused.map(x => x.why), ['read']); assert.strictEqual(p.entries.length, 1);
});

// ---- interruptions at every write, then a retry: no double import, nothing deleted before verification, nothing lost ----
async function setupConflictMove() {
  const m = await machine(); await guestRoot(m);
  await play(m.a.store, id(), [['cart.sav', B('ACCOUNT CART')], ['slot1.ccsstate', state('A', 'ACCOUNT S1')]]);
  await play(m.guest.store, id(), [['cart.sav', B('GUEST CART')], ['slot1.ccsstate', state('A', 'GUEST S1')], ['slot2.ccsstate', state('A', 'GUEST S2')]]);
  await M.prefSet(m.guest.store, 'button-pictures', 'playstation');
  return m; }
test('a failure at every write of the move (before or after the write lands), then a retry: the end state is exactly the uninterrupted one', async () => {
  // the uninterrupted move
  const ref = await setupConflictMove(); const rp = await plan(ref); const want = {choices: {[rp.conflicts.find(c => c.kind === 'state').key]: 'guest'}};
  let writes = 0; await M.moveRun(faulty(ref.guest.store, {apply: (j, go) => { writes++; return go(); }}), faulty(ref.a.store, {apply: (j, go) => { writes++; return go(); }}), id(), rp, want);
  const wantCounts = await counts(ref.a.store), wantCart = await activeCart(ref.a.store), wantS1 = await activeState(ref.a.store, 'slot1'), wantS2 = await activeState(ref.a.store, 'slot2');
  assert.ok(writes > 12, 'the move makes ' + writes + ' writes');
  for (let k = 1; k <= writes; k++) for (const mode of ['before', 'after']) {
    const m = await setupConflictMove(), p = await plan(m); const ch = {choices: {[p.conflicts.find(c => c.kind === 'state').key]: 'guest'}};
    const guestBefore = snapshot(m.guest.data); let i = 0, failedAt = null;
    const f = store => faulty(store, {apply: (j, go) => { if (++i === k) { failedAt = j.op + ' ' + j.p; if (mode === 'after') go(); throw power(); } return go(); }});
    let threw = false, res = null, jid = null; try { res = await M.moveRun(f(m.guest.store), f(m.a.store), id(), p, ch); } catch (e) { threw = true; jid = e.journal || null; }
    // before the account's copies were verified, no Guest save file was touched
    const open = await M.moveOpen(m.guest.store, id(), A);
    if (threw && open && !open.verified) { const now = snapshot(m.guest.data); for (const [f2, h] of Object.entries(guestBefore)) if (!f2.startsWith('journal/')) assert.strictEqual(now[f2], h, `k=${k} ${mode}: ${f2} unchanged before verification`); }
    // the retry: the plan again (it finds the unfinished move), then the move, until done; a plan that lists the failed attempt's move as
    // done says it finished after all (the error came after its last record landed)
    for (let t = 0; t < 3 && (threw || (res && res.state !== 'done')); t++) { const p2 = await plan(m); threw = false;
      if (!p2.open && jid && p2.done.includes(jid)) { res = {state: 'done'}; break; }
      try { res = await run(m, p2, ch); } catch (e) { threw = true; jid = e.journal || jid; } }
    assert.ok(!threw && res.state === 'done', `k=${k} ${mode} (${failedAt}): finished on retry`);
    assert.deepStrictEqual(await counts(m.a.store), wantCounts, `k=${k} ${mode} (${failedAt}): every save once, nothing imported twice`);
    assert.strictEqual(await activeCart(m.a.store), wantCart); assert.strictEqual(await activeState(m.a.store, 'slot1'), wantS1); assert.strictEqual(await activeState(m.a.store, 'slot2'), wantS2);
    assert.ok(await guestEmpty(m), `k=${k} ${mode}: the moved Guest entries are gone`); assert.strictEqual(await pref(m.a.store), 'playstation');
    assert.strictEqual(fs.readdirSync(path.join(m.a.data, 'journal')).filter(x => x.startsWith('receipt-')).length, 1, 'one receipt');
    await consistent(m.a.store); await consistent(m.guest.store);
  }
});

test('a copy that does not read back stops the move before activation; nothing in Guest is deleted; the retry finishes', async () => {
  const m = await setupConflictMove(); const p = await plan(m); let lie = false;   // the copy reads back; then, at verification, it does not
  const a = faulty(m.a.store, {get: async (p2, go) => { const r = await go(); if (lie && r && /slot2\.s[0-9]+\.ccsstate$/.test(p2)) return {path: p2, bytes: B('not the bytes')}; return r; }});
  const before = snapshot(m.guest.data);
  await assert.rejects(M.moveRun(m.guest.store, a, id(), p, {stage: s => { if (s === 'verify') lie = true; }}), e => e.code === 'verify');
  const now = snapshot(m.guest.data); for (const [f, h] of Object.entries(before)) assert.strictEqual(now[f], h, f);
  assert.strictEqual(await activeCart(m.a.store), 'ACCOUNT CART'); assert.strictEqual((await M.moveOpen(m.guest.store, id(), A)).verified, false);
  lie = false; const r = await run(m, await plan(m)); assert.strictEqual(r.state, 'done');
});

test('cleanup interrupted after verification: the Guest entries remain, their completed transfers are recorded (not offered or imported again); newer Guest progress under the same names is never deleted', async () => {
  const m = await setupConflictMove(); const p = await plan(m);
  const g = faulty(m.guest.store, {apply: (j, go) => j.op === 'del' ? Promise.reject(power()) : go()});
  const r = await M.moveRun(g, m.a.store, id(), p); assert.strictEqual(r.state, 'incomplete');
  const open = await M.moveOpen(m.guest.store, id(), A); assert.ok(open.verified && open.state === 'deleting');
  assert.strictEqual((await M.offerState(m.guest.store, id(), A)).offer, false, 'not offered again'); assert.strictEqual((await M.moveScan(m.guest.store, id(), {steamId: BB})).entries.length, 0, 'not offered to another account either');
  const counted = await counts(m.a.store);
  // Guest is played meanwhile: the cartridge save and slot 2 get newer progress under the same names
  await play(m.guest.store, id(), [['cart.sav', B('GUEST NEWER')], ['slot2.ccsstate', state('A', 'GUEST S2 NEWER')]]);
  const r2 = await run(m, await plan(m)); assert.strictEqual(r2.state, 'done'); assert.ok(r2.kept_newer >= 1);
  assert.deepStrictEqual(await counts(m.a.store), counted, 'finishing imports nothing again');
  assert.strictEqual(await activeCart(m.guest.store), 'GUEST NEWER', 'newer Guest progress kept');
  const left = await M.moveScan(m.guest.store, id(), {steamId: A}); assert.ok(left.entries.some(e => e.kind === 'cart') && left.entries.some(e => e.kind === 'state' && e.slot === 'slot2'), 'and offered as new progress');
  assert.ok((await M.offerState(m.guest.store, id(), A)).offer);
});

test('the account changes during the move: it stops before its next write, nothing more is deleted, and it finishes later with that same account', async () => {
  for (const at of ['copy', 'verify', 'finish', 'delete']) {
    const m = await setupConflictMove(); const p = await plan(m); let stage = null, live = true;
    const bBefore = snapshot(m.b.data);
    await assert.rejects(run(m, p, {stage: s => { stage = s; if (s === at) live = false; }, ok: () => live}), e => e.code === 'account-changed', at);
    assert.deepStrictEqual(snapshot(m.b.data), bBefore, 'the other account is never touched');
    if (at !== 'delete') for (const s of ['slot1', 'slot2']) assert.strictEqual((await slot(m.guest.store, s)).generations.length, 1, at + ': no Guest state deleted');
    const pB = await M.movePlan(m.guest.store, m.b.store, id(), BB), openA = (await M.moveOpen(m.guest.store, id(), A)).journal;
    await assert.rejects(M.moveRun(m.guest.store, m.b.store, id(), Object.assign(pB, {open: openA})), e => e.code === 'account-changed', 'A\'s move never continues into B');
    const r = await run(m, await plan(m)); assert.strictEqual(r.state, 'done', at); assert.ok(await guestEmpty(m));
  }
});

test('an unfinished move into one account: its progress is not offered or moved to another account; the rest is', async () => {
  const m = await setupConflictMove(); const p = await plan(m);
  { let live = true; await assert.rejects(run(m, p, {stage: s => { if (s === 'verify') live = false; }, ok: () => live}), e => e.code === 'account-changed'); }   // lost once its copies were made
  const sb = await M.moveScan(m.guest.store, id(), {steamId: BB}); assert.strictEqual(sb.entries.length, 0, 'everything is in A\'s unfinished move');
  await play(m.guest.store, id(), [['slot3.ccsstate', state('A', 'GUEST S3 FOR B')]]);
  const pb = await M.movePlan(m.guest.store, m.b.store, id(), BB); assert.deepStrictEqual(pb.entries.map(e => e.slot), ['slot3']);
  const rb = await M.moveRun(m.guest.store, m.b.store, id(), pb); assert.strictEqual(rb.state, 'done');
  assert.ok((await activeState(m.b.store, 'slot3')).endsWith('GUEST S3 FOR B')); assert.strictEqual(await activeCart(m.b.store), null, 'B got only what was not in A\'s move');
  const ra = await run(m, await plan(m)); assert.strictEqual(ra.state, 'done'); assert.strictEqual(await activeCart(m.a.store), 'ACCOUNT CART');
});

test('two games: moving one game\'s Guest progress changes nothing of the other game', async () => {
  const m = await machine(); await guestRoot(m); await guestRoot(m, TWO);
  await play(m.guest.store, id(), [['cart.sav', B('ONE')]]); await play(m.guest2.store, id(TWO), [['cart.sav', B('TWO')]]); await M.bindRoot(m.a2.store, expect(TWO, 'steam:' + A));
  const two = [snapshot(m.guest2.data), snapshot(m.a2.data)];
  assert.strictEqual((await run(m, await plan(m))).state, 'done');
  assert.deepStrictEqual([snapshot(m.guest2.data), snapshot(m.a2.data)], two);
});

// ---- Steam Cloud: the only rule covers one account's own folder ----
test('the Auto-Cloud rule covers exactly one account\'s tree: never Guest, Local, Engine, another game or the folders above', () => {
  const rule = P.steamCloudRule('test-game');
  assert.deepStrictEqual(rule, {root: 'WinAppDataLocal', subdirectory: 'CCS/test-game/Steam/{64BitSteamID}', pattern: '*', recursive: true});
  // the files Steam would carry for the account playing: the rule's folder with {64BitSteamID} that account's, recursive, every name
  const covers = (rel, steamId) => { const dir = rule.subdirectory.replace('{64BitSteamID}', steamId) + '/'; return rel.startsWith(dir) && rel.length > dir.length; };
  const files = [`CCS/test-game/Steam/${A}/data/games/x/cart/f/g000001.v000001.sav`, `CCS/test-game/Steam/${A}/data/journal/receipt-1.json`, `CCS/test-game/Steam/${A}/steam_autocloud.vdf`,
    'CCS/test-game/Guest/data/games/x/cart/f/g000001.v000001.sav', 'CCS/test-game/Guest/data/journal/move-1.json', 'CCS/test-game/Guest/data/journal/guest-offers.json',
    'CCS/test-game/Local/data/ccs-root.json', `CCS/test-game/Locks/Steam-${A}.lock`, 'CCS/test-game/Locks/Guest.lock', 'CCS/test-game/Engine/Local State', `CCS/test-game/Steam/${BB}/data/ccs-root.json`, `CCS/game-two/Steam/${A}/data/ccs-root.json`, 'CCS/test-game/host-log.txt'];
  assert.deepStrictEqual(files.filter(f => covers(f, A)), files.slice(0, 3));
});

test('the files Auto-Cloud would carry after real play and a move: only the account\'s saves and records; no lock, no Guest, no move journal; Steam\'s own steam_autocloud.vdf is tolerated', async () => {
  const m = await machine(); await guestRoot(m);
  const ra = gameRoots(m.base, 'test-game', {steam: A}), rg = gameRoots(m.base, 'test-game', 'guest');
  const ha = holdWriter(ra.anchor, ra.saveChain), hg = holdWriter(rg.anchor, rg.saveChain);   // as the host holds them during account play
  try {
    // Steam itself writes steam_autocloud.vdf into the rule's folder; one is also put inside data\ to show the saves tolerate it there
    fs.writeFileSync(path.join(ra.saveRoot, 'steam_autocloud.vdf'), '"steam_autocloud.vdf"\n{\n\t"accountid"\t"39734273"\n}\n');
    fs.writeFileSync(path.join(ra.saveRoot, 'data', 'steam_autocloud.vdf'), '"steam_autocloud.vdf"\n{\n}\n');
    await play(m.a.store, id(), [['slot2.ccsstate', state('A', 'ACCOUNT S2')]]);
    await play(m.guest.store, id(), [['cart.sav', B('GUEST CART')], ['slot1.ccsstate', state('A', 'GUEST S1')]]);
    assert.strictEqual((await run(m, await plan(m))).state, 'done');
    await consistent(m.a.store);
  } finally { ha.release(); hg.release(); }
  const rule = P.steamCloudRule('test-game'), dir = path.join(m.base, ...rule.subdirectory.replace('{64BitSteamID}', A).split('/'));
  const carried = []; const walk = (d, rel) => { for (const e of fs.readdirSync(d, {withFileTypes: true})) { const r = rel ? rel + '/' + e.name : e.name; if (e.isDirectory()) walk(path.join(d, e.name), r); else carried.push(r); } };
  walk(dir, '');
  assert.ok(carried.every(f => f === 'steam_autocloud.vdf' || f.startsWith('data/')), carried.join(', '));
  assert.ok(!carried.some(f => /lock|writing|move-|guest-offers/i.test(f)), 'no lock, unfinished copy, move journal or offers record');
  assert.ok(carried.some(f => /^data\/journal\/receipt-/.test(f)) && carried.filter(f => /\.ccsstate$/.test(f)).length === 2 && carried.some(f => /\.sav$/.test(f)));
  assert.strictEqual(fs.readFileSync(path.join(dir, 'steam_autocloud.vdf'), 'utf8').includes('accountid'), true, 'Steam\'s file left exactly as it was');
  assert.ok(fs.existsSync(path.join(m.base, 'CCS', 'test-game', 'Locks', `Steam-${A}.lock`)) && fs.existsSync(path.join(m.base, 'CCS', 'test-game', 'Locks', 'Guest.lock')), 'the locks are beside, not inside');
  fs.writeFileSync(path.join(m.base, 'carried-files.json'), JSON.stringify(carried, null, 1));
});

// ---- the account lost between any two storage operations of a move ----
const cartOf = async store => { const f = await fam(store); return f ? Object.values(f.generations).map(x => ({id: x.meta.gen_id, bytes: str(x.bytes), held: x.held.map(h => str(h.bytes))})) : []; };
test('the account lost after ANY storage operation of a move (copy, verification, pointers, Button Pictures, receipt, deletions, cleanup, records): nothing more is read, written or deleted, no success is reported, and the same account finishes it later', async () => {
  // the uninterrupted move: how many storage operations it makes, and its end state
  const ref = await setupConflictMove(); const rp = await plan(ref), ch = {choices: {[rp.conflicts.find(c => c.kind === 'state').key]: 'guest'}};
  let ops = 0; const count = s => faulty(s, {get: (p, go) => { ops++; return go(); }, apply: (j, go) => { ops++; return go(); }});
  await M.moveRun(count(ref.guest.store), count(ref.a.store), id(), rp, ch);
  const want = {counts: await counts(ref.a.store), cart: await activeCart(ref.a.store), s1: await activeState(ref.a.store, 'slot1'), s2: await activeState(ref.a.store, 'slot2')};
  assert.ok(ops > 40, 'the move makes ' + ops + ' storage operations');
  for (let k = 1; k <= ops; k++) {
    const m = await setupConflictMove(), p = await plan(m); const c = {choices: {[p.conflicts.find(x => x.kind === 'state').key]: 'guest'}};
    const bBefore = snapshot(m.b.data); let n = 0, live = true, after = [];
    const spy = s => faulty(s, {get: async (p2, go) => { if (!live) after.push('get ' + p2); const r = await go(); if (++n === k) live = false; return r; },
      apply: async (j, go) => { if (!live) after.push(j.op + ' ' + j.p); const r = await go(); if (++n === k) live = false; return r; }});
    let err = null, res = null; try { res = await M.moveRun(spy(m.guest.store), spy(m.a.store), id(), p, Object.assign({ok: () => live}, c)); } catch (e) { err = e; }
    assert.deepStrictEqual(after, [], `k=${k}: nothing reached either store after the loss`);
    assert.ok(err && err.code === 'account-changed' && !res, `k=${k}: stopped as account-changed, never reported done (${err && err.code})`);
    assert.deepStrictEqual(snapshot(m.b.data), bBefore, `k=${k}: another account untouched`);
    // the same account again: the plan finds the move (or that it finished), and it completes to the uninterrupted end state
    const p2 = await plan(m);
    if (!(err.journal && !p2.open && p2.done.includes(err.journal))) { let r2 = await run(m, p2, c);
      // a Guest deletion the folder refused (the journal records why) leaves the move to finish: Move Needs Finishing, then its retry
      if (r2.state === 'incomplete') { const o = await M.moveOpen(m.guest.store, id(), A), why = o.journal.items.filter(x => x.failed).map(x => x.key.split(':')[0] + ':' + x.failed);
        console.log(`k=${k}: a Guest deletion was refused (${why.join(', ')}); finishing it again`); assert.ok(why.length, 'its reason is recorded'); r2 = await run(m, await plan(m), c); }
      assert.strictEqual(r2.state, 'done', `k=${k}: finished by the same account`); }
    assert.deepStrictEqual(await counts(m.a.store), want.counts, `k=${k}: every save once`);
    assert.strictEqual(await activeCart(m.a.store), want.cart); assert.strictEqual(await activeState(m.a.store, 'slot1'), want.s1); assert.strictEqual(await activeState(m.a.store, 'slot2'), want.s2);
    assert.ok(await guestEmpty(m), `k=${k}`); await consistent(m.a.store); await consistent(m.guest.store);
  }
});

test('the account lost right after Guest\'s active pointer is deleted, the generation record and bytes stay; the same account deletes them later', async () => {
  const m = await machine(); await guestRoot(m); await play(m.guest.store, id(), [['cart.sav', B('ONLY GUEST PROGRESS')]]);
  const p = await plan(m); let live = true, lost = false; const after = [];
  const g = faulty(m.guest.store, {apply: async (j, go) => { if (lost) after.push(j.op + ' ' + j.p); const r = await go(); if (!lost && j.op === 'del' && j.p.endsWith('/active.json')) { lost = true; live = false; } return r; }});
  await assert.rejects(M.moveRun(g, m.a.store, id(), p, {ok: () => live}), e => e.code === 'account-changed');
  assert.ok(lost); assert.deepStrictEqual(after, [], 'no Guest deletion or record after the loss');
  const f = await fam(m.guest.store); assert.strictEqual(Object.values(f.generations).map(x => str(x.bytes)).join(), 'ONLY GUEST PROGRESS', 'the generation and its bytes are still in Guest');
  assert.strictEqual((await M.moveOpen(m.guest.store, id(), A)).state, 'deleting', 'the journal says where it stopped');
  assert.strictEqual(await activeCart(m.a.store), 'ONLY GUEST PROGRESS', 'the account already holds the verified copy');
  assert.strictEqual((await run(m, await plan(m))).state, 'done'); assert.ok(await guestEmpty(m));
});

// ---- generation identity ----
test('equal bytes, different generation IDs: both generations stay in the account with their own IDs; a retry of the same source imports nothing twice', async () => {
  const m = await machine(); await guestRoot(m);
  await play(m.a.store, id(), [['cart.sav', B('SAME PROGRESS')]]); await play(m.guest.store, id(), [['cart.sav', B('SAME PROGRESS')]]);
  const ga = (await cartOf(m.a.store))[0].id, gg = (await cartOf(m.guest.store))[0].id; assert.notStrictEqual(ga, gg);
  const p = await plan(m); assert.deepStrictEqual(p.conflicts, [], 'the same bytes in use: no choice to make');
  const g = faulty(m.guest.store, {apply: (j, go) => j.op === 'del' ? Promise.reject(power()) : go()});
  assert.strictEqual((await M.moveRun(g, m.a.store, id(), p)).state, 'incomplete');
  assert.strictEqual((await run(m, await plan(m))).state, 'done');
  const after = await cartOf(m.a.store);
  assert.deepStrictEqual(after.map(x => x.id).sort(), [ga, gg].sort(), 'both generation IDs kept');
  assert.ok(after.every(x => x.bytes === 'SAME PROGRESS')); assert.strictEqual(after.length, 2, 'not imported twice');
  assert.strictEqual(await activeCart(m.a.store), 'SAME PROGRESS'); assert.strictEqual((await fam(m.a.store)).generations[(await fam(m.a.store)).active].meta.gen_id, ga, 'the account keeps its own active');
  assert.ok(await guestEmpty(m));
});

// ---- held history is not active progress ----
async function heldSetup() {
  const m = await machine(); await guestRoot(m);
  await play(m.a.store, id(), [['cart.sav', B('SHARED START')]]);
  await M.importBundle(m.guest.store, (await M.exportBundle(m.a.store)).bytes, {accept: x => x.game_id === GAME.game_id ? id() : null});
  await play(m.guest.store, id(), [['cart.sav', B('GUEST LATER')]]); await play(m.a.store, id(), [['cart.sav', B('ACCOUNT LATER')]]);
  await M.importBundle(m.a.store, (await M.exportBundle(m.guest.store)).bytes, {accept: x => x.game_id === GAME.game_id ? id() : null});   // Guest's bytes now held beside the account's generation
  return m; }
for (const answer of ['account', 'guest']) {
  test(`Guest's bytes held beside the account's generation are not its active progress: the conflict is offered; ${answer === 'account' ? 'default: the account stays active' : 'Guest chosen: Guest\'s progress becomes active'}; both stay reachable`, async () => {
    const m = await heldSetup();
    assert.ok((await cartOf(m.a.store)).some(x => x.held.includes('GUEST LATER')), 'set up: held, not active'); assert.strictEqual(await activeCart(m.a.store), 'ACCOUNT LATER');
    const p = await plan(m); assert.strictEqual(p.conflicts.length, 1); assert.strictEqual(p.conflicts[0].kind, 'cart');
    const r = await run(m, p, answer === 'guest' ? {choices: {[p.conflicts[0].key]: 'guest'}} : {}); assert.strictEqual(r.state, 'done');
    assert.strictEqual(await activeCart(m.a.store), answer === 'guest' ? 'GUEST LATER' : 'ACCOUNT LATER');
    const all = (await cartOf(m.a.store)).flatMap(x => [x.bytes, ...x.held]);
    assert.ok(all.includes('ACCOUNT LATER') && all.includes('GUEST LATER'), 'both versions reachable');
    assert.ok(await guestEmpty(m)); await consistent(m.a.store);
  });
}

// ---- a persisted plan never overrides what the account saved since ----
async function stopBeforeActivation(m, p, o) { await assert.rejects(run(m, p, Object.assign({stage: s => { if (s === 'finish') throw Object.assign(new Error('stopped before activation'), {code: 'test-stop'}); }}, o)), e => e.code === 'test-stop'); }
test('interrupted before activation, then the account plays on (same generation, new version): the retry keeps the account\'s newer progress active; Guest\'s is in history; no question, no duplicate', async () => {
  const m = await machine(); await guestRoot(m);
  await play(m.a.store, id(), [['cart.sav', B('ACCOUNT BEFORE')]]); await play(m.guest.store, id(), [['cart.sav', B('GUEST VERSION')]]);
  const p = await plan(m); await stopBeforeActivation(m, p, {choices: {[p.conflicts[0].key]: 'guest'}});
  await play(m.a.store, id(), [['cart.sav', B('ACCOUNT NEW SINCE INTERRUPTED MOVE')]]);
  const r = await run(m, await plan(m)); assert.strictEqual(r.state, 'done'); assert.strictEqual(r.kept_account, 1);
  assert.strictEqual(await activeCart(m.a.store), 'ACCOUNT NEW SINCE INTERRUPTED MOVE');
  const all = (await cartOf(m.a.store)).flatMap(x => [x.bytes, ...x.held]); assert.ok(all.includes('GUEST VERSION'), 'Guest\'s progress reachable in history');
  assert.strictEqual((await cartOf(m.a.store)).filter(x => x.bytes === 'GUEST VERSION').length, 1, 'imported once');
});
test('interrupted before activation with nothing changed since: the retry carries out the choice once', async () => {
  const m = await machine(); await guestRoot(m);
  await play(m.a.store, id(), [['cart.sav', B('ACCOUNT BEFORE')]]); await play(m.guest.store, id(), [['cart.sav', B('GUEST VERSION')]]);
  const p = await plan(m); await stopBeforeActivation(m, p, {choices: {[p.conflicts[0].key]: 'guest'}});
  const r = await run(m, await plan(m)); assert.strictEqual(r.state, 'done'); assert.strictEqual(r.kept_account, 0);
  assert.strictEqual(await activeCart(m.a.store), 'GUEST VERSION'); assert.strictEqual((await cartOf(m.a.store)).length, 2);
});
test('interrupted right after the activation or the receipt landed: the retry finishes once, nothing twice', async () => {
  for (const at of ['/active.json', '/journal/receipt-']) {
    const m = await machine(); await guestRoot(m);
    await play(m.a.store, id(), [['cart.sav', B('ACCOUNT BEFORE')]]); await play(m.guest.store, id(), [['cart.sav', B('GUEST VERSION')]]);
    const p = await plan(m); let hit = false;
    const a = faulty(m.a.store, {apply: async (j, go) => { const r = await go(); if (!hit && j.op === 'put' && j.p.includes(at)) { hit = true; throw power(); } return r; }});
    await assert.rejects(M.moveRun(m.guest.store, a, id(), p, {choices: {[p.conflicts[0].key]: 'guest'}})); assert.ok(hit, at);
    const r = await run(m, await plan(m)); assert.strictEqual(r.state, 'done', at); assert.strictEqual(r.kept_account, 0, at + ': its own landed activation is not "changed"');
    assert.strictEqual(await activeCart(m.a.store), 'GUEST VERSION', at); assert.strictEqual((await cartOf(m.a.store)).length, 2, at);
    assert.strictEqual(fs.readdirSync(path.join(m.a.data, 'journal')).filter(x => x.startsWith('receipt-')).length, 1, at); assert.ok(await guestEmpty(m), at);
  }
});
test('the same protection for a slot: a newer account save in the slot since the choice stays in use', async () => {
  const m = await machine(); await guestRoot(m);
  await play(m.a.store, id(), [['slot1.ccsstate', state('A', 'ACCOUNT S1')]]); await play(m.guest.store, id(), [['slot1.ccsstate', state('A', 'GUEST S1')]]);
  const p = await plan(m); await stopBeforeActivation(m, p, {choices: {[p.conflicts[0].key]: 'guest'}});
  await play(m.a.store, id(), [['slot1.ccsstate', state('A', 'ACCOUNT S1 NEWER')]]);
  const r = await run(m, await plan(m)); assert.strictEqual(r.kept_account, 1);
  assert.ok((await activeState(m.a.store, 'slot1')).endsWith('ACCOUNT S1 NEWER')); assert.strictEqual((await slot(m.a.store, 'slot1')).generations.length, 3, 'all three states kept');
});
test('the same protection for Button Pictures: a choice the account made since stays; Guest\'s then stays in Guest; the move still finishes', async () => {
  const m = await machine(); await guestRoot(m); await play(m.guest.store, id(), [['cart.sav', B('G')]]);
  await M.prefSet(m.guest.store, 'button-pictures', 'nes'); await M.prefSet(m.a.store, 'button-pictures', 'xbox');
  const p = await plan(m); assert.ok(p.pictures.question); await stopBeforeActivation(m, p, {pictures: 'guest'});
  await M.prefSet(m.a.store, 'button-pictures', 'generic');
  const r = await run(m, await plan(m)); assert.strictEqual(r.state, 'done'); assert.strictEqual(r.kept_account, 1);
  assert.strictEqual(await pref(m.a.store), 'generic'); assert.strictEqual(await pref(m.guest.store), 'nes', 'not moved, so it stays in Guest');
  // unchanged: the choice moves once
  const m2 = await machine(); await guestRoot(m2); await play(m2.guest.store, id(), [['cart.sav', B('G')]]);
  await M.prefSet(m2.guest.store, 'button-pictures', 'nes'); await M.prefSet(m2.a.store, 'button-pictures', 'xbox');
  const p2 = await plan(m2); await stopBeforeActivation(m2, p2, {pictures: 'guest'});
  assert.strictEqual((await run(m2, await plan(m2))).state, 'done'); assert.strictEqual(await pref(m2.a.store), 'nes'); assert.strictEqual(await pref(m2.guest.store), undefined);
});

// ---- move journals written before the snapshot existed (their preconditions are bare names) ----
// such a journal is made here exactly as the earlier format wrote it: a current journal with each target's precondition reduced to its name
async function olderJournal(m) { const dir = path.join(m.guest.data, 'journal'), f = fs.readdirSync(dir).find(x => /^move-/.test(x)), p = path.join(dir, f), j = JSON.parse(fs.readFileSync(p, 'utf8'));
  for (const t of j.targets) if (t.before && typeof t.before === 'object') t.before = t.before.generation || t.before.state;
  fs.writeFileSync(p, JSON.stringify(j, null, 1) + '\n'); return j.targets.map(t => t.before); }
async function cartConflict(m, accountText = 'ACCOUNT BEFORE', guestText = 'GUEST VERSION') { await guestRoot(m); await play(m.a.store, id(), [['cart.sav', B(accountText)]]); await play(m.guest.store, id(), [['cart.sav', B(guestText)]]); }
test('an older journal (name-only precondition) and newer account progress in the same generation: the account\'s newer progress stays in use, Guest\'s is in history, Guest deleted only after its verified copy', async () => {
  const m = await machine(); await cartConflict(m);
  const p = await plan(m); await stopBeforeActivation(m, p, {choices: {[p.conflicts[0].key]: 'guest'}});
  assert.deepStrictEqual(await olderJournal(m), ['g000001'], 'a bare generation name, as the earlier format wrote');
  await play(m.a.store, id(), [['cart.sav', B('NEW ACCOUNT PROGRESS')]]);
  const r = await run(m, await plan(m)); assert.strictEqual(r.state, 'done'); assert.strictEqual(r.kept_account, 1);
  assert.strictEqual(await activeCart(m.a.store), 'NEW ACCOUNT PROGRESS');
  const all = (await cartOf(m.a.store)).flatMap(x => [x.bytes, ...x.held]); assert.ok(all.includes('GUEST VERSION'), 'Guest\'s verified copy reachable');
  assert.ok(await guestEmpty(m)); await consistent(m.a.store);
});
test('an older journal with NOTHING changed since: still no replacement on a bare name (the account\'s current stays); Guest\'s copy reachable', async () => {
  const m = await machine(); await cartConflict(m);
  const p = await plan(m); await stopBeforeActivation(m, p, {choices: {[p.conflicts[0].key]: 'guest'}}); await olderJournal(m);
  const r = await run(m, await plan(m)); assert.strictEqual(r.state, 'done'); assert.strictEqual(r.kept_account, 1);
  assert.strictEqual(await activeCart(m.a.store), 'ACCOUNT BEFORE');
  assert.ok((await cartOf(m.a.store)).some(x => x.bytes === 'GUEST VERSION')); assert.ok(await guestEmpty(m));
});
test('an older journal whose choice had already landed: it finishes once, Guest\'s progress in use, nothing twice', async () => {
  const m = await machine(); await cartConflict(m);
  const p = await plan(m); let hit = false;
  const a = faulty(m.a.store, {apply: async (j, go) => { const r = await go(); if (!hit && j.op === 'put' && j.p.endsWith('/active.json')) { hit = true; throw power(); } return r; }});
  await assert.rejects(M.moveRun(m.guest.store, a, id(), p, {choices: {[p.conflicts[0].key]: 'guest'}})); await olderJournal(m);
  const r = await run(m, await plan(m)); assert.strictEqual(r.state, 'done'); assert.strictEqual(r.kept_account, 0, 'its own landed choice is recognized');
  assert.strictEqual(await activeCart(m.a.store), 'GUEST VERSION'); assert.strictEqual((await cartOf(m.a.store)).length, 2);
  assert.strictEqual(fs.readdirSync(path.join(m.a.data, 'journal')).filter(x => x.startsWith('receipt-')).length, 1);
});
test('an older journal\'s slot precondition (a bare state name): a changed slot and an unchanged one both keep the account\'s state in use; every state kept', async () => {
  for (const changed of [true, false]) {
    const m = await machine(); await guestRoot(m);
    await play(m.a.store, id(), [['slot1.ccsstate', state('A', 'ACCOUNT S1')]]); await play(m.guest.store, id(), [['slot1.ccsstate', state('A', 'GUEST S1')]]);
    const p = await plan(m); await stopBeforeActivation(m, p, {choices: {[p.conflicts[0].key]: 'guest'}});
    assert.deepStrictEqual(await olderJournal(m), ['s000001']);
    if (changed) await play(m.a.store, id(), [['slot1.ccsstate', state('A', 'ACCOUNT S1 NEWER')]]);
    const r = await run(m, await plan(m)); assert.strictEqual(r.kept_account, 1, String(changed));
    assert.ok((await activeState(m.a.store, 'slot1')).endsWith(changed ? 'ACCOUNT S1 NEWER' : 'ACCOUNT S1'), String(changed));
    assert.strictEqual((await slot(m.a.store, 'slot1')).generations.length, changed ? 3 : 2, 'every state kept'); assert.ok(await guestEmpty(m));
  }
});
test('a current journal is unaffected: unchanged, the choice is carried out once', async () => {
  const m = await machine(); await cartConflict(m);
  const p = await plan(m); await stopBeforeActivation(m, p, {choices: {[p.conflicts[0].key]: 'guest'}});
  const r = await run(m, await plan(m)); assert.strictEqual(r.kept_account, 0); assert.strictEqual(await activeCart(m.a.store), 'GUEST VERSION');
});

// ---- the player's interface language: Automatic or one of the eight languages, moved with Guest progress like Button Pictures ----
const lang = store => M.prefGet(store, 'interface-language');
const receiptOf = m => { const d = path.join(m.a.data, 'journal'); const r = fs.readdirSync(d).filter(x => x.startsWith('receipt-')); assert.strictEqual(r.length, 1); return JSON.parse(fs.readFileSync(path.join(d, r[0]), 'utf8')); };
async function guestWithLanguage(m, value) { await guestRoot(m); await play(m.guest.store, id(), [['cart.sav', B('GUEST CART')]]); if (value) await M.prefSet(m.guest.store, 'interface-language', value); }
test('interface language: only Automatic or the eight languages are kept; no file is no choice; an explicit Automatic is kept as a choice', async () => {
  const m = await machine();
  assert.strictEqual(await lang(m.a.store), undefined, 'no choice yet');
  for (const bad of ['xx', 'en-US', 'pt', '../ja', '', null, 7]) await assert.rejects(() => M.prefSet(m.a.store, 'interface-language', bad), e => e.code === 'value', 'refused: ' + bad);
  await M.prefSet(m.a.store, 'interface-language', 'automatic'); assert.strictEqual(await lang(m.a.store), 'automatic');
  await M.prefSet(m.a.store, 'interface-language', 'pt-BR'); assert.strictEqual(await lang(m.a.store), 'pt-BR');
  await assert.rejects(() => M.prefSet(m.a.store, 'menu-language', 'ja'), e => e.code === 'name', 'only the preferences the player keeps');
});
test('interface language: the account has no choice, so Guest\'s moves with the progress; Guest then uses Automatic; the receipt names it', async () => {
  const m = await machine(); await guestWithLanguage(m, 'ja');
  const p = await plan(m); assert.deepStrictEqual(p.language, {guest: 'ja', account: null, question: false, equal: false});
  assert.strictEqual((await run(m, p)).state, 'done');
  assert.strictEqual(await lang(m.a.store), 'ja'); assert.strictEqual(await lang(m.guest.store), undefined, 'the moved Guest choice is deleted');
  assert.strictEqual(receiptOf(m).interface_language, 'ja');
});
test('interface language: different explicit choices ask; without "use Guest\'s" the account keeps its own and Guest\'s stays in Guest', async () => {
  const m = await machine(); await guestWithLanguage(m, 'ja'); await M.prefSet(m.a.store, 'interface-language', 'fr');
  const p = await plan(m); assert.strictEqual(p.language.question, true);
  assert.strictEqual((await run(m, p)).state, 'done');
  assert.strictEqual(await lang(m.a.store), 'fr'); assert.strictEqual(await lang(m.guest.store), 'ja', 'not moved, so it stays in Guest');
  assert.strictEqual(receiptOf(m).interface_language, null);
});
test('interface language: answering "use Guest\'s" moves it; an equal choice needs no question and Guest\'s copy goes', async () => {
  let m = await machine(); await guestWithLanguage(m, 'ja'); await M.prefSet(m.a.store, 'interface-language', 'automatic');
  let p = await plan(m); assert.strictEqual(p.language.question, true, 'an explicit Automatic is a real choice');
  assert.strictEqual((await run(m, p, {language: 'guest'})).state, 'done'); assert.strictEqual(await lang(m.a.store), 'ja'); assert.strictEqual(await lang(m.guest.store), undefined);
  m = await machine(); await guestWithLanguage(m, 'ru'); await M.prefSet(m.a.store, 'interface-language', 'ru');
  p = await plan(m); assert.deepStrictEqual(p.language, {guest: 'ru', account: 'ru', question: false, equal: true});
  assert.strictEqual((await run(m, p)).state, 'done'); assert.strictEqual(await lang(m.a.store), 'ru'); assert.strictEqual(await lang(m.guest.store), undefined);
});
test('interface language: a choice the account made after the plan is never overwritten by an older plan; Guest\'s stays', async () => {
  const m = await machine(); await guestWithLanguage(m, 'ja'); await M.prefSet(m.a.store, 'interface-language', 'fr');
  const p = await plan(m); await M.prefSet(m.a.store, 'interface-language', 'de');
  const r = await run(m, p, {language: 'guest'}); assert.strictEqual(r.state, 'done'); assert.strictEqual(r.kept_account, 1);
  assert.strictEqual(await lang(m.a.store), 'de'); assert.strictEqual(await lang(m.guest.store), 'ja');
});
test('interface language: a plan made before this preference existed (no language part) moves the progress and leaves the language where it is', async () => {
  const m = await machine(); await guestWithLanguage(m, 'ja');
  const p = await plan(m); delete p.language;
  assert.strictEqual((await run(m, p)).state, 'done');
  assert.strictEqual(await activeCart(m.a.store), 'GUEST CART'); assert.strictEqual(await lang(m.a.store), undefined); assert.strictEqual(await lang(m.guest.store), 'ja');
  assert.ok(!('interface_language' in receiptOf(m)), 'the receipt is as before');
});
test('interface language: a Guest value outside the eight languages is no choice: never moved, never deleted', async () => {
  const m = await machine(); await guestWithLanguage(m, null);
  const p0 = path.join(m.guest.data, 'prefs'); fs.mkdirSync(p0, {recursive: true});
  fs.writeFileSync(path.join(p0, 'interface-language.json'), JSON.stringify({schema: 'ccs-pref/1', name: 'interface-language', value: 'klingon', updated: '2026-01-01T00:00:00Z'}));
  const p = await plan(m); assert.strictEqual(p.language.guest, null);
  assert.strictEqual((await run(m, p)).state, 'done'); assert.strictEqual(await lang(m.a.store), undefined);
  assert.ok(fs.existsSync(path.join(p0, 'interface-language.json')), 'the unreadable choice is left as it was');
});
test('interface language: a Guest area holding only a language choice offers no move', async () => {
  const m = await machine(); await guestRoot(m); await M.prefSet(m.guest.store, 'interface-language', 'ja');
  const sc = await M.moveScan(m.guest.store, id(), {steamId: A}); assert.strictEqual(sc.entries.length, 0);
  assert.strictEqual((await M.offerState(m.guest.store, id(), A)).offer, false);
});

// ---- a preference Guest changes after the plan is never moved or deleted by that plan (Button Pictures and the interface language) ----
for (const [name, first, later] of [['interface-language', 'ja', 'es'], ['button-pictures', 'xbox', 'playstation']]) {
  test(`${name}: changed after the plan: the progress moves, the newer Guest choice stays and the account does not get the earlier one`, async () => {
    const m = await machine(); await guestRoot(m); await play(m.guest.store, id(), [['cart.sav', B('GUEST CART')]]); await M.prefSet(m.guest.store, name, first);
    const p = await plan(m); await M.prefSet(m.guest.store, name, later);
    const r = await run(m, p, {language: 'guest', pictures: 'guest'});
    assert.strictEqual(r.state, 'done'); assert.strictEqual(r.kept_newer, 1); assert.strictEqual(await activeCart(m.a.store), 'GUEST CART');
    assert.strictEqual(await M.prefGet(m.a.store, name), undefined, 'the account has no choice from the earlier plan');
    assert.strictEqual(await M.prefGet(m.guest.store, name), later, 'the newer Guest choice stays');
  });
  test(`${name}: changed while the move runs (before it is written): nothing is written or deleted for it`, async () => {
    const m = await machine(); await guestRoot(m); await play(m.guest.store, id(), [['cart.sav', B('GUEST CART')]]); await M.prefSet(m.guest.store, name, first);
    const p = await plan(m);
    const r = await run(m, p, {language: 'guest', pictures: 'guest', stage: async st => { if (st === 'finish') await M.prefSet(m.guest.store, name, later); }});
    assert.strictEqual(r.state, 'done'); assert.strictEqual(await M.prefGet(m.a.store, name), undefined); assert.strictEqual(await M.prefGet(m.guest.store, name), later);
  });
  test(`${name}: changed after it was written, before Guest's copy is deleted: the account keeps the moved choice, Guest keeps the newer one`, async () => {
    const m = await machine(); await guestRoot(m); await play(m.guest.store, id(), [['cart.sav', B('GUEST CART')]]); await M.prefSet(m.guest.store, name, first);
    const p = await plan(m);
    const r = await run(m, p, {language: 'guest', pictures: 'guest', stage: async st => { if (st === 'delete') await M.prefSet(m.guest.store, name, later); }});
    assert.strictEqual(r.state, 'done'); assert.strictEqual(await M.prefGet(m.a.store, name), first); assert.strictEqual(await M.prefGet(m.guest.store, name), later);
  });
  test(`${name}: a plan without the planned file's hash (an earlier version's plan) moves the progress but never this preference`, async () => {
    const m = await machine(); await guestRoot(m); await play(m.guest.store, id(), [['cart.sav', B('GUEST CART')]]); await M.prefSet(m.guest.store, name, first);
    const p = await plan(m); delete p.prefs_src;
    assert.strictEqual((await run(m, p, {language: 'guest', pictures: 'guest'})).state, 'done');
    assert.strictEqual(await M.prefGet(m.a.store, name), undefined); assert.strictEqual(await M.prefGet(m.guest.store, name), first, 'kept: nothing proves it is the planned file');
  });
}
test('interface language: explicit Automatic moves like any choice and an unchanged source is deleted once moved; a move stopped before deletion finishes on retry', async () => {
  const m = await machine(); await guestRoot(m); await play(m.guest.store, id(), [['cart.sav', B('GUEST CART')]]); await M.prefSet(m.guest.store, 'interface-language', 'automatic');
  const p = await plan(m); let stopped = false;
  const g = faulty(m.guest.store, {apply: (j, go) => { if (!stopped && JSON.stringify(j).includes('interface-language')) { stopped = true; throw power(); } return go(); }});
  assert.strictEqual((await M.moveRun(g, m.a.store, id(), p, {})).state, 'incomplete', 'a deletion that fails leaves the move to be finished');
  assert.strictEqual(await M.prefGet(m.a.store, 'interface-language'), 'automatic', 'written before the stop');
  const p2 = await plan(m); assert.ok(p2.open, 'the unfinished move is found again');
  assert.strictEqual((await run(m, p2)).state, 'done');
  assert.strictEqual(await M.prefGet(m.guest.store, 'interface-language'), undefined, 'Guest now uses Automatic');
});
