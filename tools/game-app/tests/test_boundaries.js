/* Folder boundaries of the Windows host's save store and game folders (node --test), through the real save-store.js code. Every case
 * is built in a new temporary folder: links and junctions point only at made-up folders there, and each outside folder is compared
 * before and after. No real save, account or personal folder is touched. Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_boundaries.js       (CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path');
const {gameRoots, createSaveStore} = require('../host/electron/save-store.js');
const {snapshot, sentinel} = require('./fixtures.js');
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-bound-'));
const J = (target, link) => fs.symlinkSync(target, link, 'junction');
let n = 0;
// a fresh per-game area: base (stands in for %LOCALAPPDATA%), its CCS\<key>\Local and a store on it
function area() { const base = path.join(TMP, 'base' + (++n)); fs.mkdirSync(base); const roots = gameRoots(base, 'test-game'); return {base, roots, store: createSaveStore(roots.anchor, roots.saveChain)}; }
const put = (s, p, text) => s.apply({op: 'put', p, bytes: new Uint8Array(Buffer.from(text))});
const refusedSync = (fn, code) => assert.throws(fn, e => { assert.ok(e.ccsWhy, 'a plain reason'); if (code) assert.strictEqual(e.code, code, e.message); return true; });

test('ordinary saves still work: put, get, list, move, delete, replace', () => {
  const {roots, store} = area();
  put(store, '/data/saves/abc/cart.sav', 'one'); put(store, '/data/saves/abc/cart.sav', 'two');
  assert.strictEqual(Buffer.from(store.get('/data/saves/abc/cart.sav').bytes).toString(), 'two');
  assert.deepStrictEqual(store.all().map(f => f.path), ['/data/saves/abc/cart.sav']);
  store.apply({op: 'move', p: '/data/saves/abc/cart.sav', to: '/data/saves/abc/slot1.ccsstate'});
  assert.strictEqual(store.get('/data/saves/abc/cart.sav'), undefined);
  assert.throws(() => store.apply({op: 'move', p: '/data/saves/abc/missing', to: '/data/saves/abc/x'}), e => e.code === 'missing');
  put(store, '/data/saves/abc/cart.sav', 'three');
  assert.throws(() => store.apply({op: 'move', p: '/data/saves/abc/slot1.ccsstate', to: '/data/saves/abc/cart.sav'}), e => e.code === 'exists');
  store.apply({op: 'del', p: '/data/saves/abc/slot1.ccsstate'}); store.apply({op: 'del', p: '/data/saves/abc/never'});
  assert.deepStrictEqual(store.all().map(f => f.path), ['/data/saves/abc/cart.sav']);
  for (const d of ['data', 'data/saves', 'data/saves/abc']) assert.ok(!fs.lstatSync(path.join(roots.saveRoot, d)).isSymbolicLink());
});
test('a leftover unfinished copy (a plain file) is replaced, never kept', () => {
  const {roots, store} = area(); put(store, '/data/x.json', 'a');
  fs.writeFileSync(path.join(roots.saveRoot, 'data', 'x.json.writing'), 'stale'); put(store, '/data/x.json', 'b');
  assert.strictEqual(fs.existsSync(path.join(roots.saveRoot, 'data', 'x.json.writing')), false); assert.strictEqual(Buffer.from(store.get('/data/x.json').bytes).toString(), 'b');
  assert.deepStrictEqual(store.all().map(f => f.path), ['/data/x.json']);
});
test('save names the player never uses are refused', () => {
  const {store} = area();
  for (const p of ['/data/../x', '/data/a/../../x', '/data/con', '/data/a/nul.json', '/data/x.writing', '/other/x', 'data/x', '/data/a\\b', '/data/.hidden', '/data/a./b'])
    refusedSync(() => put(store, p, 'x'), 'name');
});

// ---- links on the way to this game's folders ----
for (const step of [['CCS'], ['CCS', 'test-game'], ['CCS', 'test-game', 'Local'], ['CCS', 'test-game', 'Engine']]) {
  test(`a junction at ${step.join('\\')} stops the game before anything is read or written there`, () => {
    const base = path.join(TMP, 'root' + (++n)); fs.mkdirSync(base); const out = sentinel(TMP, 'outside' + n), before = snapshot(out);
    fs.mkdirSync(path.join(base, ...step.slice(0, -1)), {recursive: true}); J(out, path.join(base, ...step));
    refusedSync(() => gameRoots(base, 'test-game'), 'redirect'); assert.deepStrictEqual(snapshot(out), before);
  });
}
test('a base folder reached through a link (Windows\' own data folder as it resolves) is accepted', () => {
  const real = path.join(TMP, 'realbase'); fs.mkdirSync(real); const link = path.join(TMP, 'linkbase'); J(real, link);
  const {anchor} = require('../package/fs-boundary.js'); const roots = gameRoots(anchor(link, 'base'), 'test-game');
  put(createSaveStore(roots.anchor, roots.saveChain), '/data/ok.json', 'fine'); assert.ok(fs.existsSync(path.join(real, 'CCS', 'test-game', 'Local', 'data', 'ok.json')));
});

// ---- links inside the save folder: every operation refused, the outside unchanged ----
const OPS = {
  all: s => s.all(), names: s => s.list(), get: s => s.get('/data/saves/abc/cart.sav'), put: s => put(s, '/data/saves/abc/cart.sav', 'new'),
  del: s => s.apply({op: 'del', p: '/data/saves/abc/cart.sav'}),
  'move from': s => s.apply({op: 'move', p: '/data/saves/abc/cart.sav', to: '/data/elsewhere/cart.sav'}),
  'move to': s => s.apply({op: 'move', p: '/data/plain.json', to: '/data/saves/abc/moved.json'}),
};
// where: which step of /data/saves/abc/cart.sav is a junction to the outside folder (holding the same names, so a followed link would act)
for (const where of ['data', 'data/saves', 'data/saves/abc']) {
  for (const [name, op] of Object.entries(OPS)) {
    test(`a junction at Local\\${where.replace(/\//g, '\\')}: ${name} refused, outside unchanged`, () => {
      const {roots, store} = area(); put(store, '/data/plain.json', 'mine');
      const out = sentinel(TMP, 'outside' + (++n)); fs.mkdirSync(path.join(out, 'saves', 'abc'), {recursive: true}); fs.writeFileSync(path.join(out, 'saves', 'abc', 'cart.sav'), 'outside save');
      fs.mkdirSync(path.join(out, 'abc'), {recursive: true}); fs.writeFileSync(path.join(out, 'abc', 'cart.sav'), 'outside save'); fs.writeFileSync(path.join(out, 'cart.sav'), 'outside save');
      const before = snapshot(out), link = path.join(roots.saveRoot, ...where.split('/'));
      if (where === 'data') { const keep = path.join(TMP, 'kept' + n); fs.renameSync(path.join(roots.saveRoot, 'data'), keep); }   // the real data folder set aside
      else fs.mkdirSync(path.dirname(link), {recursive: true});
      J(where === 'data' ? out : where === 'data/saves' ? path.join(out, 'saves') : path.join(out, 'saves', 'abc'), link);
      refusedSync(() => op(store), 'redirect'); assert.deepStrictEqual(snapshot(out), before);
    });
  }
}
test('a junction where a save file belongs: get, put, delete and both sides of a move refused', () => {
  const {roots, store} = area(); put(store, '/data/saves/abc/other.sav', 'mine'); const out = sentinel(TMP, 'outside' + (++n)), before = snapshot(out);
  J(out, path.join(roots.saveRoot, 'data', 'saves', 'abc', 'cart.sav'));
  for (const op of [OPS.get, OPS.put, OPS.del, OPS['move from'], s => s.apply({op: 'move', p: '/data/saves/abc/other.sav', to: '/data/saves/abc/cart.sav'})]) refusedSync(() => op(store), 'redirect');
  refusedSync(() => store.all(), 'redirect'); refusedSync(() => store.list(), 'redirect'); assert.deepStrictEqual(snapshot(out), before);
});
test('a junction at the unfinished-copy name: put refused, outside unchanged', () => {
  const {roots, store} = area(); put(store, '/data/x.json', 'mine'); const out = sentinel(TMP, 'outside' + (++n)), before = snapshot(out);
  J(out, path.join(roots.saveRoot, 'data', 'x.json.writing'));
  refusedSync(() => put(store, '/data/x.json', 'new'), 'redirect'); assert.deepStrictEqual(snapshot(out), before);
  assert.strictEqual(Buffer.from(store.get('/data/x.json').bytes).toString(), 'mine');
});
test('a hard link to a file outside: get, put and list refused, the outside file unchanged', () => {
  const {roots, store} = area(); const out = sentinel(TMP, 'outside' + (++n)), before = snapshot(out);
  fs.mkdirSync(path.join(roots.saveRoot, 'data'), {recursive: true}); fs.linkSync(path.join(out, 'sentinel.txt'), path.join(roots.saveRoot, 'data', 'cart.sav'));
  refusedSync(() => store.get('/data/cart.sav'), 'hardlink'); refusedSync(() => put(store, '/data/cart.sav', 'x'), 'hardlink'); refusedSync(() => store.all(), 'hardlink'); refusedSync(() => store.list(), 'hardlink');
  assert.deepStrictEqual(snapshot(out), before);
});
test('a file symbolic link where a save belongs is refused (when this computer allows making one)', t => {
  const {roots, store} = area(); const out = sentinel(TMP, 'outside' + (++n)), before = snapshot(out); fs.mkdirSync(path.join(roots.saveRoot, 'data'), {recursive: true});
  try { fs.symlinkSync(path.join(out, 'sentinel.txt'), path.join(roots.saveRoot, 'data', 'cart.sav'), 'file'); } catch (e) { t.skip('file symbolic links need Developer Mode or elevation here (' + e.code + ')'); return; }
  refusedSync(() => store.get('/data/cart.sav'), 'redirect'); refusedSync(() => put(store, '/data/cart.sav', 'x'), 'redirect'); assert.deepStrictEqual(snapshot(out), before);
});

test.after(() => { /* the temporary folder is left for inspection; it holds only made-up data */ });
