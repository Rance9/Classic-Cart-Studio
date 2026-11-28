/* Room in a save store: both real stores (the Windows host's save-store.js and Classic Cart Studio's ccs_save_store.py, the latter through
 * the test-only py_store_bridge.py) and the shared saved-games model over them. A store never takes a write that would leave it beyond its
 * own bounds; a step that cannot fit is refused before it writes anything, and earlier progress stays loadable and exportable. One case
 * each runs at the real 4000-file bound with saved state history; the rest use smaller bounds. Made-up saves only.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_capacity.js    (CCS_PYTHON=<python.exe>, CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto'), {spawn} = require('child_process');
const M = require('../../rom-pipeline/studio/ccs-saves.js');
const {gameRoots, createSaveStore} = require('../host/electron/save-store.js');
const {snapshot} = require('./fixtures.js');
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-capacity-'));
const PY = process.env.CCS_PYTHON || 'python', COMPANION = path.join(__dirname, '..', '..', 'companion');
const sha = b => crypto.createHash('sha256').update(b).digest('hex'), B = s => new Uint8Array(Buffer.from(s)), str = b => b && Buffer.from(b).toString();
const BUILD = sha('capacity build'), ID = {content_sha256: BUILD, build_content_sha256: BUILD, cart_layout: null}, LIB = {kind: 'library', edition: 'ccs'};
const VP = `/data/saves/${BUILD}/slot1.ccsstate`, CP = `/data/saves/${BUILD}/cart.sav`, GDIR = ['games', 'c-' + BUILD];
let n = 0;
function state(text) { const p = Buffer.from(text), h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', rom_content_sha256: BUILD, core: 'fceumm', core_version: 'fixture', platform: 'web-wasm32', size: p.length, crc32: M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0')}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }
// the Windows host's real store, with its real bounds or smaller ones
function nodeRoot(limits) { const base = path.join(TMP, 'n' + (++n)); fs.mkdirSync(base); const r = gameRoots(base, 'cap'); return {store: createSaveStore(r.anchor, r.saveChain, limits ? {limits} : {}), data: path.join(r.saveRoot, 'data'), close: async () => {}}; }
// Classic Cart Studio's real store through the test bridge
function pyRoot(limits) {
  const d = path.join(TMP, 'p' + (++n)); fs.mkdirSync(d);
  const p = spawn(PY, ['-I', '-B', path.join(__dirname, 'py_store_bridge.py'), COMPANION, d].concat(limits ? [`${limits.files},${limits.bytes}`] : []), {stdio: ['pipe', 'pipe', 'inherit']});
  let buf = '', next = 0; const wait = new Map();
  p.stdout.on('data', c => { buf += c; let i; while ((i = buf.indexOf('\n')) >= 0) { const r = JSON.parse(buf.slice(0, i)); buf = buf.slice(i + 1); const w = wait.get(r.id); wait.delete(r.id); w(r); } });
  const call = q => new Promise((res, rej) => { const id = ++next; wait.set(id, r => r.ok ? res(r.value) : rej(Object.assign(new Error(r.why), {ccsWhy: r.why, code: r.code}))); p.stdin.write(JSON.stringify(Object.assign({id}, q)) + '\n'); });
  return {data: d, fault: (k, mode) => call({op: 'fault', k, mode}), close: () => new Promise(r => { p.on('close', r); p.stdin.end(); }),
    store: {list: () => call({op: 'list'}), limits: () => call({op: 'limits'}), get: async q => { const v = await call({op: 'get', p: q}); return v == null ? undefined : {path: q, bytes: new Uint8Array(Buffer.from(v, 'base64'))}; },
      apply: j => { const b = j.u8 || j.bytes; return call({op: 'apply', job: {op: j.op, p: j.p, to: j.to, bytes: b ? Buffer.from(b).toString('base64') : null}}); }}}; }
const use = async st => { const l = await st.list(); return {files: l.length, bytes: l.reduce((a, f) => a + f.size, 0)}; };
const full = e => e.code === 'full';
const opened = async st => (await M.session(st, ID)).view;
const slotOf = async st => (await M.describe(st)).games['c-' + BUILD].builds[BUILD].slots.slot1;
const famOf = async st => Object.values((await M.describe(st)).games['c-' + BUILD].families)[0];
// readable as a whole: listed, described with every record matching, exported, opened for play
async function readable(st) { await st.list(); const d = await M.describe(st);
  for (const g of Object.values(d.games)) { for (const f of Object.values(g.families)) for (const x of Object.values(f.generations)) assert.ok(x.ok, 'a cartridge save matches its record');
    for (const b of Object.values(g.builds)) for (const sl of Object.values(b.slots)) for (const x of sl.generations) assert.ok(x.ok, 'a state matches its record'); }
  await M.exportBundle(st); return (await opened(st)).all(); }
// the store filled to exactly `count` files: with further generations of slot 1 named in its record (saved state history), or with inert
// settings-shaped files
async function fill(st, data, count, how) {
  const now = (await st.list()).length;
  if (how === 'history') {
    const rp = (await st.list()).find(f => f.path.endsWith('/slot1.json')).path, rec = JSON.parse(str((await st.get(rp)).bytes)), first = rec.generations[0];
    const dir = path.join(data, ...rp.slice(6).split('/').slice(0, -1)), bytes = fs.readFileSync(path.join(dir, first.file));
    for (let i = now; i < count; i++) { const s = 's' + String(i - now + 2).padStart(6, '0'), file = `slot1.${s}.ccsstate`; fs.writeFileSync(path.join(dir, file), bytes, {flag: 'wx'}); rec.generations.push(Object.assign({}, first, {state: s, file})); }
    await st.apply({op: 'put', p: rp, bytes: new Uint8Array(Buffer.from(JSON.stringify(rec)))});   // a replacement: the count stays
  } else { const d = path.join(data, 'prefs', 'game-settings'); fs.mkdirSync(d, {recursive: true}); for (let i = now; i < count; i++) fs.writeFileSync(path.join(d, `filler${i}.json`), '', {flag: 'wx'}); }
  assert.strictEqual((await st.list()).length, count); }

// ---- the real bound: 4000 files, both stores ----
for (const [label, make] of [['the Windows host store', () => nodeRoot()], ['Classic Cart Studio\'s store', () => pyRoot()]]) for (const how of ['history', 'settings']) {
  test(`${label} at its real 4000-file bound (${how === 'history' ? 'saved state history' : 'other saved files'}): the next state save is refused; everything stays readable`, async () => {
    const R = make(); try {
      await M.bindRoot(R.store, LIB); const view = await opened(R.store), first = state('EARLIER-STATE'), next = state('NEXT-STATE');
      await view.apply({op: 'put', p: VP, u8: first}); await fill(R.store, R.data, 4000, how);
      assert.deepStrictEqual(await R.store.limits(), M.STORE_LIMITS); await readable(R.store);
      const before = snapshot(R.data);
      await assert.rejects(view.apply({op: 'put', p: VP, u8: next}), full);
      assert.deepStrictEqual(snapshot(R.data), before, 'nothing written');
      assert.strictEqual((await R.store.list()).length, 4000);
      const all = await readable(R.store); assert.ok(all.some(f => f.path === VP && sha(f.bytes) === sha(first)), 'the earlier state is what the player sees');
      await assert.rejects(Promise.resolve().then(() => R.store.apply({op: 'put', p: '/data/prefs/one-more.json', bytes: B('{}')})), full, 'the store itself takes no 4001st file');
      const rp = (await R.store.list()).find(f => f.path.endsWith('/slot1.json')).path;
      await R.store.apply({op: 'put', p: rp, bytes: (await R.store.get(rp)).bytes});   // a replacement at the bound is fine
      assert.strictEqual((await R.store.list()).length, 4000); await readable(R.store);
    } finally { await R.close(); }
  });
}

// ---- the stores' own bounds: files and bytes, just below, exactly at, beyond; a replacement counted at its new size ----
for (const [label, make] of [['the Windows host store', l => nodeRoot(l)], ['Classic Cart Studio\'s store', l => pyRoot(l)]]) {
  test(`${label} keeps its file and byte bounds on every write`, async () => {
    const R = make({files: 5, bytes: 1000}); try {
      const st = R.store, put = (p, len) => Promise.resolve().then(() => st.apply({op: 'put', p: '/data/prefs/' + p, bytes: new Uint8Array(len)}));
      assert.deepStrictEqual(await st.limits(), {files: 5, bytes: 1000});
      for (let i = 1; i <= 4; i++) await put(`f${i}.json`, 100);                    // 4 files, 400 bytes
      await put('f5.json', 600);                                                     // exactly at both bounds: 5 files, 1000 bytes
      assert.deepStrictEqual(await use(st), {files: 5, bytes: 1000});
      await assert.rejects(put('f6.json', 0), full, 'a sixth file');
      await assert.rejects(put('f1.json', 101), full, 'a replacement one byte larger');
      await put('f1.json', 90); await put('f1.json', 100);                          // smaller, then back to exactly the bound
      await st.apply({op: 'del', p: '/data/prefs/f5.json'}); await put('f6.json', 600);   // room made by a removal is room
      await assert.rejects(put('f7.json', 1), full);
      assert.deepStrictEqual(await use(st), {files: 5, bytes: 1000}); await st.list();
      assert.ok(!fs.existsSync(path.join(R.data, 'prefs', 'f7.json')) && !fs.readdirSync(path.join(R.data, 'prefs')).some(x => x.endsWith('.writing')), 'a refused write leaves nothing');
    } finally { await R.close(); }
  });
}

// ---- the model: a step that adds history is admitted exactly when it and the reserve fit ----
// the change a step makes, measured on an identical root with room to spare (records hold equal-length times, so sizes repeat exactly)
async function measure(prepare, step) { const R = nodeRoot(); await prepare(R.store); const a = await use(R.store); await step(R.store); const b = await use(R.store); return {before: a, files: b.files - a.files, bytes: b.bytes - a.bytes}; }
const smallestBytes = need => { for (let L = need; ; L++) if (need + M.reserveOf({files: 1e6, bytes: L}).bytes <= L) return L; };
const smallestFiles = need => { for (let L = need; ; L++) if (need + M.reserveOf({files: L, bytes: 1 << 30}).files <= L) return L; };
const prepStates = k => async st => { await M.bindRoot(st, LIB); const v = await opened(st); for (let i = 0; i < k; i++) await v.apply({op: 'put', p: VP, u8: state('S' + i)}); };
const saveState = t => async st => (await opened(st)).apply({op: 'put', p: VP, u8: state(t)});
test('a state save is admitted when it fits with the reserve, and refused one byte or one file short', async () => {
  const m = await measure(prepStates(2), saveState('NEXT'));
  assert.strictEqual(m.files, 1);
  const Lb = smallestBytes(m.before.bytes + m.bytes), Lf = smallestFiles(m.before.files + m.files);
  for (const [lim, ok] of [[{files: 1e6, bytes: Lb}, true], [{files: 1e6, bytes: Lb - 1}, false], [{files: Lf, bytes: 1 << 30}, true], [{files: Lf - 1, bytes: 1 << 30}, false]]) {
    const R = nodeRoot(lim); await prepStates(2)(R.store); const before = snapshot(R.data);
    if (ok) { await saveState('NEXT')(R.store); assert.strictEqual((await slotOf(R.store)).generations.length, 3); }
    else { await assert.rejects(saveState('NEXT')(R.store), full, JSON.stringify(lim)); assert.deepStrictEqual(snapshot(R.data), before, 'refused: nothing written'); }
    const u = await use(R.store), rv = M.reserveOf(lim); assert.ok(u.files <= lim.files - (ok ? rv.files : 0) && u.bytes <= lim.bytes - (ok ? rv.bytes : 0), 'never into the reserve');
    await readable(R.store);
  }
});
test('once state history fills the store, the game\'s own save, notes and settings still have room; nothing is pruned', async () => {
  const R = nodeRoot({files: 30, bytes: 1 << 30}); await M.bindRoot(R.store, LIB); const v = await opened(R.store);
  await v.apply({op: 'put', p: CP, u8: B('CART-0')});
  let saved = 0; for (;;) { try { await v.apply({op: 'put', p: VP, u8: state('H' + saved)}); saved++; } catch (e) { assert.ok(full(e)); break; } }
  const sl = await slotOf(R.store); assert.strictEqual(sl.generations.length, saved, 'every accepted state kept'); assert.ok(saved >= 10);
  assert.ok((await use(R.store)).files <= 30 - M.reserveOf({files: 30, bytes: 1 << 30}).files);
  for (let i = 1; i <= 12; i++) await v.apply({op: 'put', p: CP, u8: B('CART-' + i)});   // the game's own save keeps being written
  await v.apply({op: 'put', p: `/data/saves/${BUILD}/slot-names.json`, u8: B('{"names":{}}')}); await v.apply({op: 'put', p: '/data/player-settings.json', u8: B('{}')});
  assert.strictEqual(str((await famOf(R.store)).generations.g000001.bytes), 'CART-12'); assert.ok((await use(R.store)).files <= 30);
  assert.strictEqual((await slotOf(R.store)).generations.length, saved, 'no state removed'); await readable(R.store);
});
test('a new cartridge generation (a revision\'s first save) is history: refused without room for it and the reserve, the earlier one stays active', async () => {
  const B2 = sha('capacity build 2'), id2 = Object.assign({}, ID, {content_sha256: BUILD, build_content_sha256: B2});
  const R = nodeRoot({files: 12, bytes: 1 << 30}); await M.bindRoot(R.store, LIB); const v = await opened(R.store); await v.apply({op: 'put', p: CP, u8: B('OLD')});
  await fill(R.store, R.data, 12 - M.reserveOf({files: 12, bytes: 1}).files - 1, 'settings');   // one file short of what a generation needs with the reserve
  const before = snapshot(R.data), v2 = (await M.session(R.store, id2, {choice: 'fresh'})).view;   // a revision without a declared layout: the person chose to start without it
  await assert.rejects(v2.apply({op: 'put', p: `/data/saves/${B2}/cart.sav`, u8: B('NEW')}), full); assert.deepStrictEqual(snapshot(R.data), before);
  const f = await famOf(R.store); assert.strictEqual(str(f.generations[f.active].bytes), 'OLD'); await readable(R.store);
});
test('at the very bound, the game\'s own save is refused safely; a leftover of its own interrupted write, or a version a commit replaced, is removed to make room', async () => {
  const L = {files: 20, bytes: 1 << 30};
  // nothing of its own to remove: refused, the committed save as it was
  let R = nodeRoot(L); await M.bindRoot(R.store, LIB); let v = await opened(R.store);
  await v.apply({op: 'put', p: CP, u8: B('V1')}); await v.apply({op: 'put', p: CP, u8: B('V2')}); await fill(R.store, R.data, 20, 'settings');
  let before = snapshot(R.data); await assert.rejects(v.apply({op: 'put', p: CP, u8: B('V3')}), full); assert.deepStrictEqual(snapshot(R.data), before);
  let f = await famOf(R.store); assert.strictEqual(str(f.generations.g000001.bytes), 'V2'); assert.strictEqual(f.generations.g000001.meta.previous.sha256, sha('V1')); await readable(R.store);
  // a copy an interrupted write left (data written, record not): removed, then the save commits; the version before stays
  R = nodeRoot(L); await M.bindRoot(R.store, LIB); v = await opened(R.store); await v.apply({op: 'put', p: CP, u8: B('V1')}); await v.apply({op: 'put', p: CP, u8: B('V2')});
  let k = 0; const failRecord = {list: () => R.store.list(), limits: () => R.store.limits(), get: p => R.store.get(p), apply: j => { if (j.op === 'put' && j.p.endsWith('/g000001.json') && ++k === 1) throw new Error('power lost'); return R.store.apply(j); }};
  await assert.rejects((await M.session(failRecord, ID)).view.apply({op: 'put', p: CP, u8: B('LOST-WRITE')}));
  const dir = path.join(R.data, ...GDIR, 'cart', 'c-' + BUILD); assert.ok(fs.readdirSync(dir).includes('g000001.v000003.sav'), 'the interrupted copy is there');
  await fill(R.store, R.data, 20, 'settings'); v = await opened(R.store); await v.apply({op: 'put', p: CP, u8: B('V3')});
  f = await famOf(R.store); assert.strictEqual(str(f.generations.g000001.bytes), 'V3'); assert.strictEqual(f.generations.g000001.meta.previous.sha256, sha('V2'), 'the version before is kept');
  assert.ok(!fs.readdirSync(dir).includes('g000001.v000003.sav')); assert.ok((await use(R.store)).files <= 20); await readable(R.store);
  // a version a commit replaced whose removal failed: removed first, then the save commits
  R = nodeRoot(L); await M.bindRoot(R.store, LIB); v = await opened(R.store); await v.apply({op: 'put', p: CP, u8: B('V1')}); await v.apply({op: 'put', p: CP, u8: B('V2')});
  const noDel = {list: () => R.store.list(), limits: () => R.store.limits(), get: p => R.store.get(p), apply: j => { if (j.op === 'del') throw new Error('locked'); return R.store.apply(j); }};
  await (await M.session(noDel, ID)).view.apply({op: 'put', p: CP, u8: B('V3')});
  assert.deepStrictEqual((await famOf(R.store)).generations.g000001.meta.superseded, ['g000001.v000001.sav']);
  const dir3 = path.join(R.data, ...GDIR, 'cart', 'c-' + BUILD); fs.writeFileSync(path.join(dir3, 'notes.txt'), 'NOT OURS'); await fill(R.store, R.data, 20, 'settings');
  v = await opened(R.store); await v.apply({op: 'put', p: CP, u8: B('V4')}); f = await famOf(R.store);
  assert.strictEqual(str(f.generations.g000001.bytes), 'V4'); assert.strictEqual(fs.readFileSync(path.join(dir3, 'notes.txt'), 'utf8'), 'NOT OURS', 'another file is never removed');
  assert.deepStrictEqual(fs.readdirSync(dir3).filter(x => x.endsWith('.sav')).sort(), ['g000001.v000003.sav', 'g000001.v000004.sav']); await readable(R.store);
});
test('a state save interrupted at the boundary: reopened readable, and the retry fits (its own copy reused, or a copy of other bytes removed first)', async () => {
  const lim = {files: 1e6, bytes: smallestBytes((await measure(prepStates(2), saveState('NEXT'))).before.bytes + (await measure(prepStates(2), saveState('NEXT'))).bytes)};
  // the retry saves the same bytes again, or other bytes of the same size
  for (const retry of ['NEXT', 'LAST']) for (const mode of ['before', 'after']) for (let k = 1; k <= 2; k++) {
    const R = nodeRoot(lim); await prepStates(2)(R.store); let i = 0;
    const faulty = {list: () => R.store.list(), limits: () => R.store.limits(), get: p => R.store.get(p), apply: j => { if (++i === k) { if (mode === 'after') R.store.apply(j); throw new Error('power lost'); } return R.store.apply(j); }};
    const r = await (await M.session(faulty, ID)).view.apply({op: 'put', p: VP, u8: state('NEXT')}).then(() => 'ok', () => 'failed');
    await readable(R.store); assert.ok((await use(R.store)).bytes <= lim.bytes, `k=${k} ${mode}: within the bound (${r})`);
    const mid = await slotOf(R.store), committed = mid.generations.length === 3;
    if (committed && retry !== 'NEXT') {   // it did commit (the failure came after its record): a further, different state has no room, and is refused
      const before = snapshot(R.data); await assert.rejects(saveState(retry)(R.store), full); assert.deepStrictEqual(snapshot(R.data), before); await readable(R.store); continue; }
    await saveState(retry)(R.store); const sl = await slotOf(R.store);
    assert.ok(str(sl.generations.find(x => x.state === sl.active).bytes).endsWith(retry), `k=${k} ${mode} retry ${retry}: committed`);
    assert.ok(sl.generations.some(x => str(x.bytes).endsWith('S0')) && sl.generations.some(x => str(x.bytes).endsWith('S1')), 'earlier states kept');
    const bdir = path.join(R.data, ...GDIR, 'builds', BUILD), onDisk = fs.readdirSync(bdir).filter(x => x.endsWith('.ccsstate')).map(x => str(fs.readFileSync(path.join(bdir, x))));
    assert.strictEqual(onDisk.length, 3, `k=${k} ${mode} retry ${retry}: exactly the three listed states on disk`);
    if (retry === 'LAST') assert.ok(!onDisk.some(x => x.endsWith('NEXT')), 'the interrupted copy of other bytes was the one removed');
    assert.ok((await use(R.store)).bytes <= lim.bytes); await readable(R.store);
  }
});
test('an adoption that cannot fit is refused before anything is written; one that fits is adopted', async () => {
  const legacy = data => { const d = path.join(data, 'saves', BUILD); fs.mkdirSync(d, {recursive: true}); fs.writeFileSync(path.join(d, 'cart.sav'), 'LEGACY'); fs.writeFileSync(path.join(d, 'slot1.ccsstate'), state('OLD')); };
  const ok = nodeRoot(); legacy(ok.data); const u0 = await use(ok.store); await M.adoptLegacy(ok.store, LIB, null, s => ({content_sha256: s, build_content_sha256: s, cart_layout: null})); const u1 = await use(ok.store);
  const need = {files: u1.files - u0.files, bytes: u1.bytes - u0.bytes};
  const tight = nodeRoot({files: u0.files + need.files + M.reserveOf({files: 1000, bytes: 1}).files - 1, bytes: 1 << 30}); legacy(tight.data); const before = snapshot(tight.data);
  await assert.rejects(M.adoptLegacy(tight.store, LIB, null, s => ({content_sha256: s, build_content_sha256: s, cart_layout: null})), full);
  assert.deepStrictEqual(snapshot(tight.data), before, 'nothing written, the earlier files as they were');
  const room = nodeRoot({files: smallestFiles(u0.files + need.files + 1), bytes: 1 << 30}); legacy(room.data);
  assert.ok((await M.adoptLegacy(room.store, LIB, null, s => ({content_sha256: s, build_content_sha256: s, cart_layout: null}))).adopted); await readable(room.store);
});
test('an import that cannot fit is refused before its receipt; one that fits completes; a transfer whose source has no room for its record is refused first', async () => {
  const src = nodeRoot(); await prepStates(3)(src.store); await (await opened(src.store)).apply({op: 'put', p: CP, u8: B('SRC-CART')}); const out = (await M.exportBundle(src.store)).bytes;
  const dst = nodeRoot({files: 14, bytes: 1 << 30}); await M.bindRoot(dst.store, LIB); await (await opened(dst.store)).apply({op: 'put', p: CP, u8: B('MINE')});
  await fill(dst.store, dst.data, 6, 'settings'); const before = snapshot(dst.data);
  await assert.rejects(M.importBundle(dst.store, out, {accept: i => ({content_sha256: i.content_sha256, build_content_sha256: i.content_sha256, cart_layout: null})}), full);
  assert.deepStrictEqual(snapshot(dst.data), before, 'not even a receipt');
  const roomy = nodeRoot({files: 40, bytes: 1 << 30}); await M.bindRoot(roomy.store, LIB); await (await opened(roomy.store)).apply({op: 'put', p: CP, u8: B('MINE')});
  const rc = await M.importBundle(roomy.store, out, {accept: i => ({content_sha256: i.content_sha256, build_content_sha256: i.content_sha256, cart_layout: null})});
  assert.strictEqual(rc.state, 'done'); assert.strictEqual((await slotOf(roomy.store)).generations.length, 3); assert.ok((await use(roomy.store)).files <= 40); await readable(roomy.store);
  // the source of a transfer has no room for its own record of it: nothing is sent
  const s2 = nodeRoot({files: 9, bytes: 1 << 30}); await prepStates(2)(s2.store); await fill(s2.store, s2.data, 9, 'settings');
  const d2 = nodeRoot(); await M.bindRoot(d2.store, LIB); const d2before = snapshot(d2.data);
  await assert.rejects(M.transfer(s2.store, d2.store, {accept: i => ({content_sha256: i.content_sha256, build_content_sha256: i.content_sha256, cart_layout: null})}), full);
  assert.deepStrictEqual(snapshot(d2.data), d2before, 'the destination is unchanged');
});
test('an import interrupted at any write near the bound: reopened readable, retried to the same result, never beyond the bound', async () => {
  const src = nodeRoot(); await prepStates(2)(src.store); await (await opened(src.store)).apply({op: 'put', p: CP, u8: B('SRC-CART')}); const out = (await M.exportBundle(src.store)).bytes;
  const acc = {accept: i => ({content_sha256: i.content_sha256, build_content_sha256: i.content_sha256, cart_layout: null})};
  const lim = {files: 22, bytes: 1 << 30};
  const prep = async () => { const R = nodeRoot(lim); await M.bindRoot(R.store, LIB); await (await opened(R.store)).apply({op: 'put', p: CP, u8: B('MINE')}); await fill(R.store, R.data, 5, 'settings'); return R; };
  const c = await prep(); let total = 0; await M.importBundle({list: () => c.store.list(), limits: () => c.store.limits(), get: p => c.store.get(p), apply: j => { total++; return c.store.apply(j); }}, out, acc);
  for (let k = 1; k <= total; k++) for (const mode of ['before', 'after']) {
    const R = await prep(); let i = 0;
    await M.importBundle({list: () => R.store.list(), limits: () => R.store.limits(), get: p => R.store.get(p), apply: j => { if (++i === k) { if (mode === 'after') R.store.apply(j); throw new Error('power lost'); } return R.store.apply(j); }}, out, acc).catch(() => {});
    await readable(R.store); assert.ok((await use(R.store)).files <= lim.files);
    const rc = await M.importBundle(R.store, out, acc); assert.strictEqual(rc.state, 'done', `k=${k} ${mode}`);
    assert.strictEqual((await slotOf(R.store)).generations.length, 2); const f = await famOf(R.store); assert.strictEqual(str(f.generations[f.active].bytes), 'MINE');
    assert.ok((await use(R.store)).files <= lim.files); await readable(R.store);
  }
});

// ---- Classic Cart Studio's store under the model, with smaller bounds ----
test('over Classic Cart Studio\'s store: state history stops at the reserve, the game\'s own save goes on, everything stays readable', async () => {
  const R = pyRoot({files: 24, bytes: 1 << 30}); try {
    await M.bindRoot(R.store, LIB); const v = await opened(R.store); await v.apply({op: 'put', p: CP, u8: B('CART-0')});
    let saved = 0; for (;;) { try { await v.apply({op: 'put', p: VP, u8: state('P' + saved)}); saved++; } catch (e) { assert.ok(full(e), e.message); break; } }
    assert.ok(saved >= 5); assert.ok((await use(R.store)).files <= 24 - M.reserveOf({files: 24, bytes: 1}).files);
    for (let i = 1; i <= 6; i++) await v.apply({op: 'put', p: CP, u8: B('CART-' + i)});
    await R.fault(1, 'before'); await v.apply({op: 'put', p: CP, u8: B('CART-LOST')}).catch(() => {}); await R.fault(0);
    await v.apply({op: 'put', p: CP, u8: B('CART-7')});
    const f = await famOf(R.store); assert.strictEqual(str(f.generations[f.active].bytes), 'CART-7'); assert.strictEqual((await slotOf(R.store)).generations.length, saved);
    assert.ok((await use(R.store)).files <= 24); await readable(R.store);
  } finally { await R.close(); }
});
