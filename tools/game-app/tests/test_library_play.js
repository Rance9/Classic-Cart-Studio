/* Classic Cart Studio's own data folder as a library root for ClassicCartStudio.exe --play, through the real Python store and the test-only
 * bridge (py_store_bridge.py): an earlier native player's session.lock (held by a program: the adoption stops; abandoned: the store holds it
 * for the session and it is never copied or changed), a game's earlier files caught up after the folder was bound (a game first played
 * elsewhere, newer progress from the app's other player kept beside the saves in use), and the player's settings files staying where the
 * app keeps them. Made-up saves in new temporary data folders. Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_library_play.js    (CCS_PYTHON=<python.exe>, CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto'), {spawn} = require('child_process');
const M = require('../../rom-pipeline/studio/ccs-saves.js');
const {snapshot: snap} = require('./fixtures.js');
// every file with its SHA-256, except a native lock (a held lock cannot be read: its presence is checked on its own)
const snapshot = d => snapLocked(d);
function snapLocked(d) { const out = {}; const walk = (x, rel) => { for (const name of fs.readdirSync(x).sort()) { const p = path.join(x, name), st = fs.lstatSync(p), r = rel ? rel + '/' + name : name;
  if (st.isDirectory()) { out[r + '/'] = 'dir'; walk(p, r); } else if (name === 'session.lock') out[r] = 'lock ' + st.size; else out[r] = sha(fs.readFileSync(p)); } }; walk(d, ''); return out; }
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-libplay-'));
const PY = process.env.CCS_PYTHON || 'python', COMPANION = path.join(__dirname, '..', '..', 'companion');
const sha = b => crypto.createHash('sha256').update(b).digest('hex'), H = n => sha('build ' + n), B = s => new Uint8Array(Buffer.from(s));
const str = b => b && Buffer.from(b).toString();
const LIB = {kind: 'library', edition: 'ccs'}, byContent = s => ({content_sha256: s, build_content_sha256: s, cart_layout: null});
let n = 0;
function bridge(d) {
  const p = spawn(PY, ['-I', '-B', path.join(__dirname, 'py_store_bridge.py'), COMPANION, d], {stdio: ['pipe', 'pipe', 'inherit']});
  let buf = '', next = 0; const wait = new Map();
  p.stdout.on('data', c => { buf += c; let i; while ((i = buf.indexOf('\n')) >= 0) { const line = buf.slice(0, i); buf = buf.slice(i + 1); const r = JSON.parse(line); const w = wait.get(r.id); wait.delete(r.id); w(r); } });
  const call = req => new Promise((res, rej) => { const id = ++next; wait.set(id, r => r.ok ? res(r.value) : rej(Object.assign(new Error(r.why), {ccsWhy: r.why, code: r.code}))); p.stdin.write(JSON.stringify(Object.assign({id}, req)) + '\n'); });
  return {store: {list: () => call({op: 'list'}), limits: () => call({op: 'limits'}), lockState: q => call({op: 'lockState', p: q}),
      get: async q => { const v = await call({op: 'get', p: q}); return v == null ? undefined : {path: q, bytes: new Uint8Array(Buffer.from(v, 'base64'))}; },
      apply: j => { const b = j.u8 || j.bytes; return call({op: 'apply', job: {op: j.op, p: j.p, to: j.to, bytes: b ? Buffer.from(b).toString('base64') : null}}); }},
    close: () => new Promise(r => { p.on('close', r); p.stdin.end(); })}; }
function state(build, payload) { const p = Buffer.from(payload), h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', rom_content_sha256: H(build), core: 'fceumm', core_version: 'ac0d00a7', platform: 'windows-x86_64', size: p.length, crc32: M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0')}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }
// an earlier native player's saves for one game (by its content), as that player writes them
function legacy(d, build, cart, slots = {}) { const f = path.join(d, 'saves', H(build)); fs.mkdirSync(f, {recursive: true}); if (cart) fs.writeFileSync(path.join(f, 'cart.sav'), cart);
  for (const [s, b] of Object.entries(slots)) fs.writeFileSync(path.join(f, s + '.ccsstate'), b);
  fs.writeFileSync(path.join(f, 'game.json'), JSON.stringify({schema: 'ccs-save-game/1', rom_content_sha256: H(build), last_title: 'G', updated: '2026-11-01T00:00:00Z'})); return f; }
function dataFolder() { const d = path.join(TMP, 'data' + (++n)); fs.mkdirSync(d, {recursive: true}); fs.writeFileSync(path.join(d, 'library.json'), '{}'); return d; }
// a program holding a native lock open as the native player does (no sharing), in its own process
function holder(p) { return new Promise(res => { const c = spawn(PY, ['-I', '-B', '-c', `import ctypes,ctypes.wintypes as w,sys,time
k=ctypes.WinDLL('kernel32',use_last_error=True);k.CreateFileW.restype=w.HANDLE;k.CreateFileW.argtypes=[w.LPCWSTR,w.DWORD,w.DWORD,w.LPVOID,w.DWORD,w.DWORD,w.HANDLE]
h=k.CreateFileW(sys.argv[1],0x40000000,0,None,4,0x80,None);print('refused' if h in (None,w.HANDLE(-1).value) else 'held',flush=True);sys.stdin.read()`, p], {stdio: ['pipe', 'pipe', 'inherit']});
  c.stdout.once('data', d => res({got: String(d).trim(), end: () => new Promise(r => { c.on('close', r); c.stdin.end(); })})); }); }
async function play(store, idn, writes) { const {view} = await M.session(store, idn); for (const [p, b] of writes) await view.apply({op: 'put', p: `/data/saves/${idn.build_content_sha256}/${p}`, u8: b}); return view; }
async function cartNow(store, idn) { const {view} = await M.session(store, idn); const c = await view.get(`/data/saves/${idn.build_content_sha256}/cart.sav`); return str(c && c.bytes); }

test('an abandoned native lock: adopted around it, never copied or changed, held by the store while it runs and free after', async () => {
  const d = dataFolder(); legacy(d, 'P', 'P-CART'); const lock = path.join(d, 'saves', H('P'), 'session.lock'); fs.writeFileSync(lock, '');
  const before = snapshot(path.join(d, 'saves')); const b = bridge(d);
  assert.strictEqual((await M.bindRoot(b.store, LIB)).marker, null);
  assert.ok((await M.adoptLegacy(b.store, LIB, byContent(H('P')), byContent)).adopted);
  assert.strictEqual(await cartNow(b.store, byContent(H('P'))), 'P-CART');
  assert.deepStrictEqual(snapshot(path.join(d, 'saves')), before, 'the earlier saves and the lock are as they were');
  assert.ok(!(await b.store.list()).some(f => f.path.startsWith('/data/games/') && f.path.endsWith('session.lock')), 'the lock is not copied');
  const meanwhile = await holder(lock); await meanwhile.end(); assert.strictEqual(meanwhile.got, 'refused', 'while the store runs, no other program opens it');
  await b.close(); const after = await holder(lock); await after.end(); assert.strictEqual(after.got, 'held', 'free again once the store let go');
  assert.ok(fs.existsSync(lock), 'the lock file stays');
});

test('a native lock held by a program: the adoption stops before anything is copied; nothing changed', async () => {
  const d = dataFolder(); legacy(d, 'P', 'P-CART'); legacy(d, 'Q', 'Q-CART'); const lock = path.join(d, 'saves', H('Q'), 'session.lock');
  const h = await holder(lock); assert.strictEqual(h.got, 'held'); const before = snapshot(d); const b = bridge(d);
  await assert.rejects(M.adoptLegacy(b.store, LIB, byContent(H('P')), byContent), e => e.code === 'busy' && /open in another player/.test(e.message));
  assert.deepStrictEqual(snapshot(d), before, 'nothing was written');
  await h.end(); await b.close();
  const b2 = bridge(d); assert.ok((await M.adoptLegacy(b2.store, LIB, byContent(H('P')), byContent)).adopted, 'once that program closed, the adoption goes ahead'); await b2.close();
});

test('a store that cannot tell a native lock\'s state never takes it as abandoned', async () => {
  const d = dataFolder(); legacy(d, 'P', 'P-CART'); fs.writeFileSync(path.join(d, 'saves', H('P'), 'session.lock'), ''); const b = bridge(d);
  const blind = Object.assign({}, b.store); delete blind.lockState;
  await assert.rejects(M.adoptLegacy(blind, LIB, byContent(H('P')), byContent), e => e.code === 'adopt' && /cannot tell/.test(e.message)); await b.close();
});

test('a game first played elsewhere after the folder was bound is caught up when it is opened: its saves in use, the originals unchanged', async () => {
  const d = dataFolder(); legacy(d, 'P', 'P-CART'); const b = bridge(d);
  await M.adoptLegacy(b.store, LIB, byContent(H('P')), byContent);
  legacy(d, 'R', 'R-CART', {slot1: state('R', 'R-S1')}); const before = snapshot(path.join(d, 'saves', H('R')));
  const r = await M.catchUp(b.store, byContent(H('R'))); assert.ok(r.added >= 2, JSON.stringify(r));
  assert.strictEqual(await cartNow(b.store, byContent(H('R'))), 'R-CART');
  const {view} = await M.session(b.store, byContent(H('R'))); assert.ok(str((await view.get(`/data/saves/${H('R')}/slot1.ccsstate`)).bytes).endsWith('R-S1'));
  assert.deepStrictEqual(snapshot(path.join(d, 'saves', H('R'))), before);
  assert.strictEqual((await M.catchUp(b.store, byContent(H('R')))).added, 0, 'done again, nothing is added twice'); await b.close();
});

test('newer progress the app\'s other player made is kept beside the saves in use, never replacing them; choosing it in Saved Progress plays it', async () => {
  const d = dataFolder(); legacy(d, 'P', 'P-OLD', {slot1: state('P', 'S-OLD')}); const b = bridge(d);
  await M.adoptLegacy(b.store, LIB, byContent(H('P')), byContent);
  await play(b.store, byContent(H('P')), [['cart.sav', B('P-PLAYED-HERE')]]);   // progress made in the shared player
  legacy(d, 'P', 'P-NEWER-ELSEWHERE', {slot1: state('P', 'S-NEWER')});          // and later, by the app's other player
  await M.catchUp(b.store, byContent(H('P')));
  assert.strictEqual(await cartNow(b.store, byContent(H('P'))), 'P-PLAYED-HERE', 'the save in use stays in use');
  const g = (await M.describe(b.store)).games['c-' + H('P')], fam = Object.values(g.families)[0], gens = Object.values(fam.generations);
  const newer = gens.find(x => str(x.bytes) === 'P-NEWER-ELSEWHERE'); assert.ok(newer && newer.meta.generation !== fam.active);
  const sl = g.builds[H('P')].slots.slot1; assert.ok(sl.generations.some(x => str(x.bytes).endsWith('S-NEWER')) && !str(sl.generations.find(x => x.state === sl.active).bytes).endsWith('S-NEWER'));
  await M.useCart(b.store, byContent(H('P')), newer.meta.generation); assert.strictEqual(await cartNow(b.store, byContent(H('P'))), 'P-NEWER-ELSEWHERE');
  await b.close();
});

test('the player\'s settings stay where the app keeps them: read in place, never copied; a change the app makes is seen next time', async () => {
  const d = dataFolder(); legacy(d, 'P', 'P-CART'); fs.writeFileSync(path.join(d, 'player-settings.json'), '{"keys":{"p1":{"a":"Z"}}}');
  fs.mkdirSync(path.join(d, 'game-settings')); fs.writeFileSync(path.join(d, 'game-settings', H('P') + '.json'), '{"swap_ab":true}');
  const b = bridge(d); await M.adoptLegacy(b.store, LIB, byContent(H('P')), byContent);
  assert.ok(!(await b.store.list()).some(f => f.path.startsWith('/data/prefs/player-settings') || f.path.startsWith('/data/prefs/game-settings')), 'no copies');
  let {view} = await M.session(b.store, byContent(H('P'))); assert.strictEqual(str((await view.get('/data/player-settings.json')).bytes), '{"keys":{"p1":{"a":"Z"}}}');
  fs.writeFileSync(path.join(d, 'player-settings.json'), '{"keys":{"p1":{"a":"X"}}}');   // the app's settings page changes it
  ({view} = await M.session(b.store, byContent(H('P')))); assert.strictEqual(str((await view.get('/data/player-settings.json')).bytes), '{"keys":{"p1":{"a":"X"}}}');
  await view.apply({op: 'put', p: '/data/player-pads.json', u8: B('{"web:045e-028e":[100,102,103,101,0,1,8,9]}')});   // the player's own controller setup
  assert.strictEqual(fs.readFileSync(path.join(d, 'player-pads.json'), 'utf8'), '{"web:045e-028e":[100,102,103,101,0,1,8,9]}', 'written where the app reads it');
  assert.strictEqual(str((await view.get(`/data/game-settings/${H('P')}.json`)).bytes), '{"swap_ab":true}'); await b.close();
});
