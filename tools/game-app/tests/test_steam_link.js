/* The Steam edition's link to its helper and the account rules (host/electron/steam-link.js), node --test.
 *   - Every line from the helper is checked completely: anything else stops that helper (it is started again).
 *   - The account: the current player's, never the app owner's; not being logged on to Steam's servers is not losing the account; another
 *     account, no account or a stopped helper pauses the session, and only the same account confirmed again resumes it.
 *   - While paused, the save store's operations wait in memory, in order; nothing reaches any folder until that account is back.
 *   - With the TEST STAND-IN helper (tools/steam-helper, built by build.sh standin; CCS_STEAM_STANDIN_EXE names it): the real process
 *     lifecycle, crashes, malformed lines, a hang, a missing helper, a wrong App ID, remaps, release of held controls, no process left.
 *     The stand-in is not Steam: these prove the protocol and the host's handling, not Steam's own behavior.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), path = require('path'), os = require('os'), {spawn} = require('child_process');
const SL = require('../host/electron/steam-link.js');
const {gameRoots} = require('../host/electron/save-store.js');

const PLAYER = '76561198000000001', OWNER = '76561198000000002', OTHER = '76561198000000003';
const STANDIN = process.env.CCS_STEAM_STANDIN_EXE || '';
const haveStandin = !!STANDIN && fs.existsSync(STANDIN);
const TMP = process.env.CCS_TEST_TMP || os.tmpdir();
const sleep = ms => new Promise(r => setTimeout(r, ms));
async function until(f, ms = 8000, what = 'condition') { const t = Date.now(); while (Date.now() - t < ms) { if (f()) return; await sleep(20); } throw new Error('timed out waiting for ' + what); }
const alive = pid => { try { process.kill(pid, 0); return true; } catch (e) { return false; } };

// ---- every line checked ----
const NONCE = 'a'.repeat(32);
const ctx0 = over => Object.assign({nonce: NONCE, seq: 1, actions: SL.ACTIONS, pads: new Set(['1a']), pid: 42, allowStandin: false, pinged: 3}, over);
const line = (o, q = 1) => JSON.stringify(Object.assign({n: NONCE, q}, o));
const BIND = Object.fromEntries(SL.ACTIONS.map(a => [a, ['face-south']]));
const ok = (o, c) => SL.parseLine(line(o, (c && c.seq) ?? 1), ctx0(c));
const no = (o, c, raw) => assert.throws(() => SL.parseLine(raw !== undefined ? raw : line(o, (c && c.seq) ?? 1), ctx0(c)), SL.LineError, JSON.stringify(o || raw).slice(0, 80));

test('lines the protocol allows are accepted with exactly their values', () => {
  assert.deepStrictEqual(ok({t: 'hello', proto: 1, pid: 42, backend: 'steam'}, {seq: 0}), {t: 'hello', backend: 'steam'});
  assert.deepStrictEqual(ok({t: 'hello', proto: 1, pid: 42, backend: 'standin'}, {seq: 0, allowStandin: true}), {t: 'hello', backend: 'standin'});
  const id = ok({t: 'identity', state: 'confirmed', steam_id: PLAYER, owner_steam_id: OWNER, name: 'Player\u0007 One'});
  assert.deepStrictEqual(id, {t: 'identity', state: 'confirmed', steamId: PLAYER, ownerSteamId: OWNER, name: 'Player One'});
  assert.deepStrictEqual(ok({t: 'identity', state: 'unavailable', why: 'not-from-steam'}), {t: 'identity', state: 'unavailable', why: 'not-from-steam'});
  assert.deepStrictEqual(ok({t: 'connectivity', logged_on: false}), {t: 'connectivity', loggedOn: false});
  const c = ok({t: 'controllers', active: '1a', list: [{h: '1a', profile: 'steam-deck', bind: Object.assign({}, BIND, {a: ['face-east', 'l4'], up: ['dpad-up', 'lstick-up']})}]});
  assert.strictEqual(c.active, '1a'); assert.deepStrictEqual(c.list[0].bind.a, ['face-east', 'l4']);
  assert.strictEqual(ok({t: 'controllers', active: '0', list: []}).active, null);
  assert.deepStrictEqual(ok({t: 'input', h: '1a', bits: 511}), {t: 'input', h: '1a', bits: 511});
  assert.deepStrictEqual(ok({t: 'pong', k: 3}), {t: 'pong', k: 3});
  for (const s of ['starting', 'ready', 'unconfigured', 'unavailable']) assert.deepStrictEqual(ok({t: 'steam_input', state: s}), {t: 'steam_input', state: s});
  for (const s of ['Ready', 'loaded', '', 1]) assert.throws(() => ok({t: 'steam_input', state: s}), SL.LineError);
  assert.throws(() => ok({t: 'steam_input', state: 'ready', manifest: 'C:\\x.vdf'}), SL.LineError, 'no path ever crosses');
});
test('anything else is refused: nonce, order, members, values, lengths, identities, backends', () => {
  no({t: 'pong', k: 1, n: 'b'.repeat(32)});                                         // another session's nonce
  no(null, null, JSON.stringify({n: NONCE, q: 2, t: 'pong', k: 1}));                // out of order
  no(null, {seq: 0}, line({t: 'pong', k: 0}, 0));                                   // hello first
  no({t: 'hello', proto: 1, pid: 42, backend: 'steam'});                            // a second hello
  no({t: 'hello', proto: 2, pid: 42, backend: 'steam'}, {seq: 0});
  no({t: 'hello', proto: 1, pid: 43, backend: 'steam'}, {seq: 0});                  // not the child this host started
  no({t: 'hello', proto: 1, pid: 42, backend: 'standin'}, {seq: 0});               // the stand-in, in a build that is not a test build
  no({t: 'pong', k: 1, path: 'C:\\x'});                                             // an extra member (the helper names no path)
  no({t: 'pong', k: 4});                                                            // a pong for a ping never sent
  no({t: 'shout'}); no(null, null, '{"t":'); no(null, null, '[]'); no(null, null, 'x'.repeat(9000));
  for (const id of ['76561197960265728' /* account 0 */, '148618787703226369' /* another universe */, '103582791429521412' /* a group */, '1' + PLAYER, '7656119800000000a', 76561198000000001, ''])
    no({t: 'identity', state: 'confirmed', steam_id: id, owner_steam_id: OWNER, name: 'x'});
  no({t: 'identity', state: 'confirmed', steam_id: PLAYER, owner_steam_id: OWNER, name: 'x'.repeat(401)});
  no({t: 'identity', state: 'confirmed', steam_id: PLAYER, name: 'x'});            // the owner member is required (and reported apart)
  no({t: 'identity', state: 'unavailable', why: 'Not Allowed'}); no({t: 'identity', state: 'lost', why: 'x'});
  no({t: 'connectivity', logged_on: 0});
  no({t: 'controllers', active: '1a', list: [{h: '1a', profile: 'gamecube', bind: BIND}]});
  no({t: 'controllers', active: '1a', list: [{h: '1a', profile: 'xbox', bind: Object.assign({}, BIND, {a: ['C:\\saves']})}]});
  no({t: 'controllers', active: '1a', list: [{h: '1a', profile: 'xbox', bind: Object.assign({}, BIND, {a: ['face-south', 'l1', 'r1', 'l2', 'r2']})}]});
  const fewer = Object.assign({}, BIND); delete fewer.menu; no({t: 'controllers', active: '1a', list: [{h: '1a', profile: 'xbox', bind: fewer}]});
  no({t: 'controllers', active: '1a', list: [{h: '1a', profile: 'xbox', bind: Object.assign({extra: []}, BIND)}]});
  no({t: 'controllers', active: '2b', list: [{h: '1a', profile: 'xbox', bind: BIND}]});
  no({t: 'controllers', active: '0', list: [{h: '1a', profile: 'xbox', bind: BIND}, {h: '1a', profile: 'xbox', bind: BIND}]});
  no({t: 'controllers', active: '0', list: Array.from({length: 9}, (_, i) => ({h: (i + 1).toString(16), profile: 'xbox', bind: BIND}))});
  no({t: 'input', h: '2b', bits: 1}); no({t: 'input', h: '1a', bits: 512}); no({t: 'input', h: '1a', bits: -1}); no({t: 'input', h: '1a', bits: 1.5});
});
test('mutated lines never yield anything but a refusal or a checked value', () => {
  const good = [line({t: 'identity', state: 'confirmed', steam_id: PLAYER, owner_steam_id: OWNER, name: 'P'}), line({t: 'controllers', active: '1a', list: [{h: '1a', profile: 'xbox', bind: BIND}]}), line({t: 'input', h: '1a', bits: 5})];
  let seed = 7; const rnd = n => { seed = (seed * 1103515245 + 12345) & 0x7fffffff; return seed % n; };
  for (let i = 0; i < 4000; i++) {
    const g = good[rnd(good.length)].split(''); const k = 1 + rnd(4);
    for (let j = 0; j < k; j++) { const at = rnd(g.length); const op = rnd(3); if (op === 0) g.splice(at, 1); else if (op === 1) g.splice(at, 0, String.fromCharCode(32 + rnd(95))); else g[at] = String.fromCharCode(32 + rnd(95)); }
    let r; try { r = SL.parseLine(g.join(''), ctx0()); } catch (e) { assert.ok(e instanceof SL.LineError, e.message); continue; }
    if (r.t === 'identity' && r.state === 'confirmed') assert.ok(SL.steamIdOk(r.steamId));
    if (r.t === 'controllers') for (const c of r.list) for (const v of Object.values(c.bind)) for (const x of v) assert.match(x, SL.CONTROL);
    if (r.t === 'input') assert.ok(r.bits >= 0 && r.bits < 512);
  }
});

// ---- the account rules, over a link stand-in that the test drives ----
function fakeLink() { const L = {}; return {on: (t, f) => (L[t] = L[t] || []).push(f), emit: (t, v) => (L[t] || []).forEach(f => f(v))}; }
const conf = (id, name = 'Player One') => ({t: 'identity', state: 'confirmed', steamId: id, ownerSteamId: OWNER, name});
test('the session account is the current player (never the owner); offline keeps it; anything else pauses until it is back', async () => {
  const l = fakeLink(), a = SL.createAccount(l, {firstWaitMs: 500}), seen = []; a.on(v => seen.push(v.state + ':' + (v.why || '')));
  l.emit('identity', {t: 'identity', state: 'unavailable', why: 'starting'}); assert.strictEqual(a.state, 'waiting');
  l.emit('identity', conf(PLAYER)); const v = await a.first();
  assert.strictEqual(v.state, 'confirmed'); assert.strictEqual(v.account.steamId, PLAYER); assert.strictEqual(v.account.ownerSteamId, OWNER);
  l.emit('connectivity', {loggedOn: false}); assert.strictEqual(a.state, 'confirmed', 'not logged on to Steam\'s servers is not losing the account'); assert.strictEqual(a.view().loggedOn, false);
  l.emit('identity', conf(OTHER, 'Player One')); assert.deepStrictEqual([a.state, a.view().why], ['paused', 'other-account'], 'another account, even with the same name');
  l.emit('identity', conf(PLAYER, 'Renamed')); assert.strictEqual(a.state, 'confirmed'); assert.strictEqual(a.view().account.name, 'Renamed');
  l.emit('identity', {t: 'identity', state: 'unavailable', why: 'steam-closed'}); assert.deepStrictEqual([a.state, a.view().why], ['paused', 'unconfirmed']);
  l.emit('identity', conf(PLAYER)); l.emit('down', {why: 'exit 9'}); assert.deepStrictEqual([a.state, a.view().why], ['paused', 'helper']);
  l.emit('identity', conf(OTHER)); assert.strictEqual(a.state, 'paused', 'after a restart, another account still does not resume');
  l.emit('identity', conf(PLAYER)); assert.strictEqual(a.state, 'confirmed');
  assert.strictEqual(a.view().account.steamId, PLAYER, 'the session account never changes');
  assert.deepStrictEqual(seen.filter((s, i) => s !== 'confirmed:' && s !== seen[i - 1]), ['paused:other-account', 'paused:unconfirmed', 'paused:helper', 'paused:other-account']);
});
test('no account: Steam\'s reason, a helper that is missing or keeps stopping, or no answer in time', async () => {
  let l = fakeLink(), a = SL.createAccount(l); l.emit('identity', {t: 'identity', state: 'unavailable', why: 'not-from-steam'}); assert.deepStrictEqual([(await a.first()).state, a.view().why], ['unconfirmed', 'not-from-steam']);
  l.emit('identity', conf(PLAYER)); assert.strictEqual(a.state, 'confirmed', 'a later confirmation (Steam started) is the first account');
  l = fakeLink(); a = SL.createAccount(l); l.emit('gave-up', {why: 'missing'}); assert.deepStrictEqual([a.state, a.view().why], ['unconfirmed', 'no-helper']);
  l = fakeLink(); a = SL.createAccount(l); l.emit('down', {why: 'exit 9'}); assert.strictEqual(a.state, 'waiting', 'a restart may still confirm it');
  l.emit('gave-up', {why: 'line'}); assert.deepStrictEqual([a.state, a.view().why], ['unconfirmed', 'helper']);
  l = fakeLink(); a = SL.createAccount(l, {firstWaitMs: 100}); const t = Date.now(); const v = await a.first(); assert.deepStrictEqual([v.state, v.why], ['unconfirmed', 'timeout']); assert.ok(Date.now() - t >= 90);
});

// ---- the save store while paused ----
function memStore() { const files = new Map(), log = []; return {files, log,
  list: () => { log.push('list'); return [...files.keys()].map(n => ({name: n, size: files.get(n).length})); }, limits: () => ({files: 4000, bytes: 1e6}),
  get: p => { log.push('get ' + p); return files.has(p) ? {bytes: files.get(p)} : null; },
  apply: j => { log.push(j.op + ' ' + j.p); if (j.op === 'put') files.set(j.p, j.bytes); else if (j.op === 'del') files.delete(j.p); return true; }}; }
test('while paused every save operation waits in memory, in order, and goes on only when the same account is back', async () => {
  const l = fakeLink(), a = SL.createAccount(l); l.emit('identity', conf(PLAYER));
  const m = memStore(), s = SL.holdingStore(m, a);
  await s.apply({op: 'put', p: '/data/a', bytes: Buffer.from('1')}); assert.deepStrictEqual(m.log, ['put /data/a']);
  l.emit('identity', conf(OTHER));
  const p1 = s.apply({op: 'put', p: '/data/b', bytes: Buffer.from('22')}), p2 = s.get('/data/b'), p3 = s.apply({op: 'del', p: '/data/a'});
  await sleep(50); assert.deepStrictEqual(m.log, ['put /data/a'], 'nothing reached the store while another account was reported');
  assert.strictEqual(s.held(), 2); assert.strictEqual(s.heldBytes(), 2);
  l.emit('identity', {t: 'identity', state: 'unavailable', why: 'steam-closed'}); await sleep(20); assert.strictEqual(m.log.length, 1);
  l.emit('identity', conf(PLAYER));
  await p1; assert.deepStrictEqual((await p2).bytes.toString(), '22', 'a read after a held write sees it'); await p3;
  assert.deepStrictEqual(m.log, ['put /data/a', 'put /data/b', 'get /data/b', 'del /data/a']); assert.strictEqual(s.held(), 0);
});
test('closing while paused: what waits is not saved; more than the bound is refused at once', async () => {
  const l = fakeLink(), a = SL.createAccount(l); l.emit('identity', conf(PLAYER)); l.emit('down', {why: 'x'});
  const m = memStore(), s = SL.holdingStore(m, a, {maxHeldBytes: 10});
  const p1 = s.apply({op: 'put', p: '/data/a', bytes: Buffer.alloc(8)});
  await assert.rejects(s.apply({op: 'put', p: '/data/b', bytes: Buffer.alloc(8)}), e => e.message === 'held' && e.ccsWhy === 'HELD_FULL');
  assert.strictEqual(s.dropHeld(), 1); await assert.rejects(p1, e => e.ccsWhy === 'NOT_SAVED');
  l.emit('identity', conf(PLAYER)); await sleep(20); assert.deepStrictEqual(m.log, [], 'nothing dropped is written later');
});

// ---- the folders: no save area before an account; only that account's own afterwards ----
test('the Steam edition opens no save area before confirmation, then only Steam\\<SteamID64>', () => {
  const root = fs.mkdtempSync(path.join(TMP, 'ccs-steam-roots-'));
  try {
    const r0 = gameRoots(root, 'test-game', null); assert.strictEqual(r0.saveChain, null);
    assert.deepStrictEqual(fs.readdirSync(path.join(root, 'CCS', 'test-game')), ['Engine'], 'no Local, Guest or Steam folder before an account');
    const r1 = gameRoots(root, 'test-game', {steam: PLAYER}); assert.deepStrictEqual(r1.saveChain, ['CCS', 'test-game', 'Steam', PLAYER]);
    assert.deepStrictEqual(fs.readdirSync(path.join(root, 'CCS', 'test-game')).sort(), ['Engine', 'Steam']);
    for (const bad of [{steam: '..'}, {steam: 'Guest'}, {steam: '0'}, {steam: PLAYER + '/x'}, {guest: true}, 'Steam']) assert.throws(() => gameRoots(root, 'test-game', bad), /save area/);
  } finally { fs.rmSync(root, {recursive: true, force: true}); }
});

// ---- the real helper process: the test stand-in ----
const BINDS = 'a=face-east b=face-south start=menu select=view up=dpad-up,lstick-up down=dpad-down left=dpad-left right=dpad-right menu=l4';
function run(script, over = {}) {
  const env = Object.assign({}, process.env, {CCS_STEAM_STANDIN: script}); const events = [], pads = [];
  const sp = (exe, args, o) => spawn(exe, args, Object.assign({}, o, {env}));
  const link = SL.createHelperLink(Object.assign({exe: STANDIN, appId: 999001, spawn: sp, exists: p => fs.existsSync(p), allowStandin: true, restarts: [100, 100, 100], silentMs: 1500}, over));
  const acc = SL.createAccount(link, {firstWaitMs: 4000});
  for (const t of ['hello', 'identity', 'connectivity', 'controllers', 'down', 'gave-up']) link.on(t, m => events.push([t, m]));
  link.on('pads', p => pads.push(JSON.parse(JSON.stringify(p))));
  link.start(); RUNS.push(link); return {link, acc, events, pads, has: (t, f = () => true) => events.some(e => e[0] === t && f(e[1]))};
}
const RUNS = []; test.afterEach(() => { for (const l of RUNS.splice(0)) l.stop(); });
const opt = {skip: haveStandin ? false : 'CCS_STEAM_STANDIN_EXE is not set to the built stand-in (build.sh <out> standin)'};
test('stand-in: the current player is the account (the owner differs), offline keeps it, a clean stop leaves no process', opt, async () => {
  const r = run(`0 ident ${PLAYER} ${OWNER} Player One;0 pad 1a steam-deck ${BINDS};300 logged 0`);
  const v = await r.acc.first(); assert.strictEqual(v.state, 'confirmed'); assert.strictEqual(v.account.steamId, PLAYER); assert.notStrictEqual(v.account.steamId, OWNER);
  await until(() => r.acc.view().loggedOn === false, 3000, 'offline');
  assert.strictEqual(r.acc.state, 'confirmed');
  r.link.stop(); await sleep(300);
  assert.ok(!r.has('down'), 'no stop was taken for a failure');
});
test('stand-in: another account and a lost account pause; only the same account resumes', opt, async () => {
  const r = run(`0 ident ${PLAYER} ${PLAYER} Player One;400 ident ${OTHER} ${OTHER} Player One;800 noident steam-closed;1200 ident ${PLAYER} ${PLAYER} Player One`);
  const states = []; r.acc.on(v => { const k = v.state + ':' + (v.why || ''); if (states[states.length - 1] !== k) states.push(k); });   // changes only (connectivity reports repeat the state)
  await until(() => states.includes('paused:unconfirmed') && r.acc.state === 'confirmed', 5000, 'pause then resume');
  assert.deepStrictEqual(states, ['confirmed:', 'paused:other-account', 'paused:unconfirmed', 'confirmed:']);
  r.link.stop();
});
test('stand-in: a crash, a malformed line and a hang each stop that helper; held controls are let go; it starts again', opt, async () => {
  for (const fault of ['crash', 'garbage', 'hang']) {
    const r = run(`0 ident ${PLAYER} ${PLAYER} P;0 pad 1a xbox ${BINDS};100 press 1a a;400 ${fault}`);
    await until(() => r.pads.some(p => p.list.some(x => x.bits === 16)), 3000, fault + ' press');
    await until(() => r.has('down'), 6000, fault + ' detected');
    const after = r.pads[r.pads.length - 1]; assert.ok(!after.list.some(x => x.bits), fault + ': nothing stays held');
    assert.strictEqual(r.acc.state, 'paused', fault + ': the account pauses while no helper confirms it');
    await until(() => r.link.starts >= 2 && r.acc.state === 'confirmed', 6000, fault + ' restart');   // the script starts again with the same account
    r.link.stop(); await sleep(200);
  }
});
test('stand-in: no helper, a helper that never works, a wrong App ID, Steam not running the game', opt, async () => {
  let r = run('', {exe: STANDIN + '.missing'}); assert.deepStrictEqual([(await r.acc.first()).state, r.acc.view().why], ['unconfirmed', 'no-helper']);
  r = run(`0 ident ${PLAYER} ${PLAYER} P`, {allowStandin: false}); const v = await r.acc.first();
  assert.deepStrictEqual([v.state, v.why], ['unconfirmed', 'helper'], 'a stand-in in a release build is refused; it is given up after its restarts');
  assert.strictEqual(r.link.starts, 4);
  r = run('0 appid 12345'); assert.deepStrictEqual([(await r.acc.first()).state, r.acc.view().why], ['unconfirmed', 'wrong-app']); r.link.stop();
  r = run('0 initfail not-from-steam'); assert.deepStrictEqual([(await r.acc.first()).state, r.acc.view().why], ['unconfirmed', 'not-from-steam']); r.link.stop();
});
test('stand-in: Steam Input not set up for the game: no controllers are reported, and controllers before "ready" stop the helper', opt, async () => {
  const r = run(`0 ident ${PLAYER} ${PLAYER} P;0 input unconfigured;0 pad 1a steam-deck ${BINDS};100 press 1a a`);
  await r.acc.first(); await sleep(500);
  const now = r.link.pads();
  assert.strictEqual(now.input, 'unconfigured'); assert.deepStrictEqual(now.list, [], 'no controller while Steam Input is not ready');
  assert.ok(!r.has('down'), 'a helper that reports no controllers is fine');
  r.link.stop();
  // a helper that says "ready" later: then its controllers come
  const r2 = run(`0 ident ${PLAYER} ${PLAYER} P;0 input starting;0 pad 1a xbox ${BINDS};400 input ready`);
  await until(() => r2.link.pads().list.length === 1, 4000, 'controllers once ready');
  assert.strictEqual(r2.link.pads().input, 'ready');
  const seqs = r2.pads.map(p => p.seq); assert.ok(seqs.every((s, i) => i === 0 || s > seqs[i - 1]), 'every change numbered, in order');
  r2.link.stop();
});
test('the controller snapshot is numbered with the changes, so a late snapshot never replaces a newer change', () => {
  // a helper process stand-in that answers in the test itself: hello, Steam Input ready, one controller
  const {EventEmitter} = require('events'); const {PassThrough} = require('stream');
  let child; const sp = () => { child = new EventEmitter(); child.pid = 4242; child.stdin = new PassThrough(); child.stdout = new PassThrough(); child.kill = () => {}; return child; };
  const link = SL.createHelperLink({exe: 'x', appId: 1, spawn: sp, exists: () => true, allowStandin: true});
  const seen = []; link.on('pads', p => seen.push(p)); link.start();
  const nonce = JSON.parse(child.stdin.read().toString()).nonce; let q = 0;
  const say = o => child.stdout.write(JSON.stringify(Object.assign({n: nonce, q: q++}, o)) + '\n');
  // (the hello names the child's pid as the test's own process here)
  return new Promise(res => setImmediate(res)).then(() => {
    say({t: 'hello', proto: 1, pid: 4242, backend: 'standin'}); say({t: 'steam_input', state: 'ready'});
    say({t: 'controllers', active: '0', list: [{h: '1a', profile: 'xbox', bind: BIND}]}); say({t: 'input', h: '1a', bits: 16});
    return new Promise(r => setTimeout(r, 50));
  }).then(() => {
    const snap = link.pads();
    assert.strictEqual(snap.seq, seen[seen.length - 1].seq, 'the snapshot carries the number of the last change');
    assert.deepStrictEqual(snap.list.map(p => [p.h, p.bits]), [['1a', 16]]); assert.strictEqual(snap.input, 'ready');
    assert.ok(seen.length >= 3 && seen.every((p, i) => i === 0 || p.seq === seen[i - 1].seq + 1), 'one number per change');
    child.emit('exit', 1);   // the helper stops: the change that lets go is numbered too
    const last = seen[seen.length - 1]; assert.ok(last.seq > snap.seq && last.list.length === 0 && last.input === null);
    link.stop();
  });
});
test('stand-in: controllers, the one in use, remaps and disconnects', opt, async () => {
  const r = run(`0 ident ${PLAYER} ${PLAYER} P;0 pad 1a xbox ${BINDS};0 pad 2b playstation ${BINDS};300 press 2b b;400 release 2b b;500 pad 2b playstation ${BINDS.replace('a=face-east', 'a=r4')};700 press 1a up;800 unpad 1a`);
  await until(() => r.has('controllers', m => m.list.length === 1), 4000, 'unplug');
  const ctl = r.events.filter(e => e[0] === 'controllers').map(e => e[1]);
  assert.ok(ctl.some(c => c.active === '2b'), 'the controller pressed becomes the one in use (connected alone does not)');
  assert.strictEqual(ctl[0].active, null);
  assert.ok(ctl.some(c => c.list.some(x => x.h === '2b' && x.bind.a[0] === 'r4')), 'a remap is reported as the new binding');
  assert.ok(r.pads.some(p => p.list.some(x => x.h === '2b' && x.bits === 32)), 'B held (bit 5)');
  assert.ok(r.pads.some(p => p.list.some(x => x.h === '1a' && x.bits === 1)), 'up held');
  const last = r.pads[r.pads.length - 1]; assert.deepStrictEqual(last.list.map(x => x.h), ['2b'], 'the unplugged controller is gone, with what it held');
  r.link.stop();
});
test('stand-in: the hello is checked by the helper too (parent, protocol, length); it ends with its parent', opt, async () => {
  const direct = (hello, extra) => new Promise(res => { const c = spawn(STANDIN, [], {stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true}); let out = '';
    c.stdout.on('data', d => { out += d; }); c.on('exit', code => res({code, out})); c.stdin.write(hello + '\n'); if (extra) c.stdin.write(extra); setTimeout(() => { try { c.kill(); } catch (e) {} }, 4000); });
  const h = o => JSON.stringify(Object.assign({t: 'hello', proto: 1, nonce: 'c'.repeat(32), app_id: 999001, parent_pid: process.pid, actions: SL.ACTIONS}, o));
  let r = await direct(h({parent_pid: process.pid + 1})); assert.strictEqual(r.code, 3); assert.match(r.out, /"why":"not-parent"/);
  r = await direct(h({proto: 2})); assert.strictEqual(r.code, 2); assert.match(r.out, /"why":"protocol"/);
  r = await direct(h({nonce: 'C'.repeat(32)})); assert.strictEqual(r.code, 2); assert.strictEqual(r.out, '', 'nothing is said without a valid nonce');
  r = await direct(h({}) + ' '); assert.strictEqual(r.code, 2);
  r = await direct(h({}), 'x'.repeat(5000)); assert.strictEqual(r.code, 2, 'a line longer than the protocol allows ends it');
  r = await direct(h({}), '{"t":"ping","k":1}\n{"t":"bye"}\n'); assert.strictEqual(r.code, 0); assert.match(r.out, /"t":"pong","n":"c{32}","q":\d+,"k":1/);
  // its parent ends without a word: the helper ends too (a node process that starts it and exits at once)
  const parent = spawn(process.execPath, ['-e', `const c=require('child_process').spawn(${JSON.stringify(STANDIN)},[],{stdio:['pipe','pipe','ignore'],windowsHide:true});c.stdin.write(${JSON.stringify(h({parent_pid: 0}).replace('"parent_pid":0', '"parent_pid":PID'))}.replace('PID',process.pid)+'\\n');c.stdout.once('data',()=>{process.stdout.write(String(c.pid));process.exit(0);});`], {stdio: ['ignore', 'pipe', 'ignore']});
  let pid = ''; parent.stdout.on('data', d => { pid += d; }); await new Promise(r2 => parent.on('exit', r2));
  assert.ok(+pid > 0, 'the helper started'); await until(() => !alive(+pid), 4000, 'the helper to end with its parent');
});
