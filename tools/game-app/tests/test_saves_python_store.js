/* The shared saved-games model (ccs-saves.js) over Classic Cart Studio's real save store (tools/companion/ccs_save_store.py), through the
 * test-only bridge py_store_bridge.py: the store contract both sides keep. Each case uses a new temporary data folder holding made-up saves
 * and made-up library files; nothing else is read or run. Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_saves_python_store.js    (CCS_PYTHON=<python.exe>, CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto'), {spawn} = require('child_process');
const M = require('../../rom-pipeline/studio/ccs-saves.js');
const {snapshot} = require('./fixtures.js');
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-pystore-'));
const PY = process.env.CCS_PYTHON || 'python', COMPANION = path.join(__dirname, '..', '..', 'companion');
const sha = b => crypto.createHash('sha256').update(b).digest('hex'), H = n => sha('build ' + n), B = s => new Uint8Array(Buffer.from(s));
const str = b => b && Buffer.from(b).toString();
const LIB = {kind: 'library', edition: 'ccs'}, byContent = s => ({content_sha256: s, build_content_sha256: s, cart_layout: null});
let n = 0;

// one data folder with the app's own non-save files beside the saves, and its store through the bridge
function dataFolder() {
  const d = path.join(TMP, 'data' + (++n)); fs.mkdirSync(path.join(d, 'collections'), {recursive: true}); fs.mkdirSync(path.join(d, 'covers'));
  fs.writeFileSync(path.join(d, 'library.json'), '{"collections":"not saves"}'); fs.writeFileSync(path.join(d, 'collections', 'mine.json'), '{"games":[]}'); fs.writeFileSync(path.join(d, 'covers', 'x.png'), 'PNG');
  return d; }
function bridge(d) {
  const p = spawn(PY, ['-I', '-B', path.join(__dirname, 'py_store_bridge.py'), COMPANION, d], {stdio: ['pipe', 'pipe', 'inherit']});
  let buf = '', next = 0; const wait = new Map();
  p.stdout.on('data', c => { buf += c; let i; while ((i = buf.indexOf('\n')) >= 0) { const line = buf.slice(0, i); buf = buf.slice(i + 1); const r = JSON.parse(line); const w = wait.get(r.id); wait.delete(r.id); w(r); } });
  const call = req => new Promise((res, rej) => { const id = ++next; wait.set(id, r => r.ok ? res(r.value) : rej(Object.assign(new Error(r.why), {ccsWhy: r.why, code: r.code}))); p.stdin.write(JSON.stringify(Object.assign({id}, req)) + '\n'); });
  return {
    store: {list: () => call({op: 'list'}), get: async q => { const v = await call({op: 'get', p: q}); return v == null ? undefined : {path: q, bytes: new Uint8Array(Buffer.from(v, 'base64'))}; },
      apply: j => { const b = j.u8 || j.bytes; return call({op: 'apply', job: {op: j.op, p: j.p, to: j.to, bytes: b ? Buffer.from(b).toString('base64') : null}}); }},
    fault: (k, mode) => call({op: 'fault', k, mode}), close: () => new Promise(r => { p.on('close', r); p.stdin.end(); }) }; }
const others = d => Object.fromEntries(Object.entries(snapshot(d)).filter(([k]) => /^(library\.json|collections|covers)/.test(k)));
async function play(store, idn, writes) { const {view} = await M.session(store, idn); for (const [p, b] of writes) await view.apply({op: 'put', p: `/data/saves/${idn.build_content_sha256}/${p}`, u8: b}); return view; }
function state(build, payload) { const p = Buffer.from(payload), h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', rom_content_sha256: H(build), core: 'fceumm', core_version: 'ac0d00a7', platform: 'windows-x86_64', size: p.length, crc32: M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0')}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }

test('the Python store starts for this check', async () => { const b = bridge(dataFolder()); assert.deepStrictEqual(await b.store.list(), []); await b.close(); });

test('a data folder is bound as a library; the app\'s other files are never listed, read or changed; two data folders stay apart', async () => {
  const d1 = dataFolder(), d2 = dataFolder(), a = bridge(d1), b = bridge(d2), before = others(d1);
  try {
    assert.ok((await M.bindRoot(a.store, LIB)).created); await play(a.store, byContent(H('P')), [['cart.sav', B('P-PROGRESS')], ['slot1.ccsstate', state('P', 'S1')]]);
    assert.ok((await a.store.list()).every(f => /^\/data\/(ccs-root\.json|games\/)/.test(f.path)), 'only the saved games are listed');
    await M.exportBundle(a.store); assert.deepStrictEqual(others(d1), before, 'the library, collections and covers are unchanged');
    await M.bindRoot(b.store, LIB); assert.deepStrictEqual(Object.keys((await M.describe(b.store)).games), [], 'the other data folder sees nothing of the first');
    await M.bindRoot(b.store, LIB); await assert.rejects(M.bindRoot(b.store, {kind: 'game', edition: 'local', game: {game_id: '0d6a1f4e-2b7c-4c1d-9e8f-123456789abc', region: 'na', storage_key: 'x'}}), e => e.code === 'root');
  } finally { await a.close(); await b.close(); }
});

test('a normal save is written, read back, exported and imported through the Python store', async () => {
  const d = dataFolder(), a = bridge(d), e = bridge(dataFolder());
  try {
    await M.bindRoot(a.store, LIB); await play(a.store, byContent(H('P')), [['cart.sav', B('ONE')], ['cart.sav', B('TWO')], ['slot1.ccsstate', state('P', 'FIRST')], ['slot1.ccsstate', state('P', 'SECOND')]]);
    const view = (await M.session(a.store, byContent(H('P')))).view;
    assert.strictEqual(str((await view.get(`/data/saves/${H('P')}/cart.sav`)).bytes), 'TWO');
    assert.ok(str((await view.get(`/data/saves/${H('P')}/slot1.ccsstate`)).bytes).endsWith('SECOND'));
    const g = (await M.describe(a.store)).games['c-' + H('P')]; assert.strictEqual(g.builds[H('P')].slots.slot1.generations.length, 2, 'both state generations kept');
    await M.bindRoot(e.store, LIB); await M.importBundle(e.store, (await M.exportBundle(a.store)).bytes, {accept: i => byContent(i.content_sha256)});
    const f = Object.values((await M.describe(e.store)).games['c-' + H('P')].families)[0]; assert.strictEqual(str(f.generations[f.active].bytes), 'TWO');
  } finally { await a.close(); await e.close(); }
});

test('an update interrupted at any write through the Python store reopens complete and agreeing with its record, and a retry commits', async () => {
  for (let k = 1; k <= 3; k++) for (const mode of ['before', 'after']) {
    const d = dataFolder(), a = bridge(d);
    try {
      await M.bindRoot(a.store, LIB); await play(a.store, byContent(H('P')), [['cart.sav', B('EARLIER')]]);
      await a.fault(k, mode); await play(a.store, byContent(H('P')), [['cart.sav', B('NEWER')]]).catch(() => {}); await a.fault(0);
      let f = Object.values((await M.describe(a.store)).games['c-' + H('P')].families)[0], x = f.generations[f.active];
      assert.ok(x.ok, `k=${k} ${mode}: the active save matches its record`); assert.ok(['EARLIER', 'NEWER'].includes(str(x.bytes)), `k=${k} ${mode}`);
      await M.exportBundle(a.store); await play(a.store, byContent(H('P')), [['cart.sav', B('NEWER')]]);
      f = Object.values((await M.describe(a.store)).games['c-' + H('P')].families)[0]; x = f.generations[f.active];
      assert.strictEqual(str(x.bytes), 'NEWER'); assert.strictEqual(x.meta.previous.sha256, sha('EARLIER'), 'the earlier version is kept');
    } finally { await a.close(); }
  }
});

test('earlier content-keyed saves in a data folder are adopted through the Python store; the originals stay as they were', async () => {
  const d = dataFolder(), sd = path.join(d, 'saves', H('P')); fs.mkdirSync(sd, {recursive: true}); fs.writeFileSync(path.join(sd, 'cart.sav'), 'LEGACY'); fs.writeFileSync(path.join(sd, 'slot2.ccsstate'), state('P', 'OLD'));
  const orig = snapshot(path.join(d, 'saves')), a = bridge(d);
  try {
    assert.strictEqual((await M.bindRoot(a.store, LIB)).marker, null);
    await a.fault(3, 'before'); await assert.rejects(M.adoptLegacy(a.store, LIB, null, byContent)); await a.fault(0);   // interrupted, then resumed
    assert.ok((await M.adoptLegacy(a.store, LIB, null, byContent)).adopted);
    assert.deepStrictEqual(snapshot(path.join(d, 'saves')), orig);
    const view = (await M.session(a.store, byContent(H('P')))).view; assert.strictEqual(str((await view.get(`/data/saves/${H('P')}/cart.sav`)).bytes), 'LEGACY');
  } finally { await a.close(); }
});
