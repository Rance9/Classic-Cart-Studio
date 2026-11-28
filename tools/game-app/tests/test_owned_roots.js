/* Owned roots are checked again on every operation, and a save is promoted only after it is completely written (node --test), through
 * the real save-store.js, node-io.js and fs-boundary.js code. Every case uses a new temporary folder: replacements and links point only at
 * made-up folders there, each outside folder is compared before and after, and write faults come from a stand-in for the file calls that
 * does real, offset-honoring writes into the test's own staging file. No real save, account, personal folder or disk fault is involved.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_owned_roots.js       (CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path');
const {gameRoots, createSaveStore, appendLog, pageFile} = require('../host/electron/save-store.js');
const {packageIo, loadPackage} = require('../package/node-io.js');
const {anchor} = require('../package/fs-boundary.js');
const FX = require('./fixtures.js'), {snapshot} = FX;
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-owned-'));
const J = (target, link) => fs.symlinkSync(target, link, 'junction');
let n = 0;
const put = (s, p, text) => s.apply({op: 'put', p, bytes: new Uint8Array(Buffer.from(text))});
const text = r => r && Buffer.from(r.bytes).toString();
const refused = (fn, code) => assert.throws(fn, e => { assert.ok(e.ccsWhy, 'a plain reason'); if (code) assert.strictEqual(e.code, code, e.message); return true; });

// a store made and used normally; then one folder of its chain (or its anchor) is renamed aside and replaced by a junction to a foreign
// folder that holds the same names. Every later operation must refuse, return nothing from the foreign folder and leave it unchanged.
function replacedArea(which) {
  const base = path.join(TMP, 'base' + (++n)); fs.mkdirSync(base);
  const roots = gameRoots(base, 'test-game'), store = createSaveStore(roots.anchor, roots.saveChain);
  put(store, '/data/saves/abc/cart.sav', 'OWNED'); put(store, '/data/plain.json', 'OWNED');
  const foreign = path.join(TMP, 'foreign' + n), below = {anchor: ['CCS', 'test-game', 'Local'], CCS: ['test-game', 'Local'], game: ['Local'], Local: []}[which];
  fs.mkdirSync(path.join(foreign, ...below, 'data', 'saves', 'abc'), {recursive: true});
  fs.writeFileSync(path.join(foreign, ...below, 'data', 'saves', 'abc', 'cart.sav'), 'OTHER-AREA'); fs.writeFileSync(path.join(foreign, ...below, 'data', 'plain.json'), 'OTHER-AREA');
  const replaced = {anchor: base, CCS: path.join(base, 'CCS'), game: path.join(base, 'CCS', 'test-game'), Local: path.join(base, 'CCS', 'test-game', 'Local')}[which];
  fs.renameSync(replaced, replaced + '-kept'); J(foreign, replaced);   // finished before the next store call: no timing involved
  return {store, foreign, before: snapshot(foreign), kept: replaced + '-kept'};
}
const OPS = {
  all: s => s.all(), names: s => s.list(), get: s => s.get('/data/saves/abc/cart.sav'), put: s => put(s, '/data/new.json', 'outside-write'),
  'put over': s => put(s, '/data/saves/abc/cart.sav', 'outside-write'), del: s => s.apply({op: 'del', p: '/data/plain.json'}),
  'move from': s => s.apply({op: 'move', p: '/data/plain.json', to: '/data/moved.json'}),
  'move to': s => s.apply({op: 'move', p: '/data/plain.json', to: '/data/saves/abc/moved.sav'}),
};
for (const which of ['CCS', 'game', 'Local', 'anchor']) {
  for (const [name, op] of Object.entries(OPS)) {
    test(`${which} replaced by a junction after the store was made: ${name} refused, nothing read from or written to the other folder`, () => {
      const a = replacedArea(which); let got;
      assert.throws(() => { got = op(a.store); }, e => { assert.ok(e.ccsWhy); assert.ok(['redirect', 'anchor'].includes(e.code), e.code + ' ' + e.message); return true; });
      assert.strictEqual(got, undefined); assert.deepStrictEqual(snapshot(a.foreign), a.before);
    });
  }
}
test('the owned save is still where it was after a refused replacement (nothing repaired, moved or deleted)', () => {
  const a = replacedArea('Local'); refused(() => a.store.get('/data/plain.json'), 'redirect');
  assert.strictEqual(fs.readFileSync(path.join(a.kept, 'data', 'plain.json'), 'utf8'), 'OWNED');
  assert.ok(fs.lstatSync(path.join(path.dirname(a.kept), 'Local')).isSymbolicLink(), 'the foreign link is left as it is');
});
test('a legitimate anchor behind a link still works for every operation (Windows\' own data folder as it resolves)', () => {
  const real = path.join(TMP, 'realbase'); fs.mkdirSync(real); const link = path.join(TMP, 'linkbase'); J(real, link);
  const roots = gameRoots(anchor(link, 'base'), 'test-game'), s = createSaveStore(roots.anchor, roots.saveChain);
  put(s, '/data/a/x.json', 'one'); put(s, '/data/a/x.json', 'two'); assert.strictEqual(text(s.get('/data/a/x.json')), 'two');
  s.apply({op: 'move', p: '/data/a/x.json', to: '/data/b/y.json'}); assert.deepStrictEqual(s.all().map(f => f.path), ['/data/b/y.json']);
  s.apply({op: 'del', p: '/data/b/y.json'}); assert.deepStrictEqual(s.all(), []);
  assert.ok(fs.existsSync(path.join(real, 'CCS', 'test-game', 'Local', 'data', 'b')));
});
test('a new link made at an owned folder after start does not become an anchor', () => {
  const base = path.join(TMP, 'base' + (++n)); fs.mkdirSync(base); const roots = gameRoots(base, 'test-game'), s = createSaveStore(roots.anchor, roots.saveChain);
  put(s, '/data/x.json', 'OWNED'); const elsewhere = path.join(TMP, 'elsewhere' + n); fs.mkdirSync(path.join(elsewhere, 'data'), {recursive: true});
  fs.renameSync(roots.saveRoot, roots.saveRoot + '-kept'); J(elsewhere, roots.saveRoot);
  refused(() => put(s, '/data/x.json', 'new'), 'redirect'); refused(() => gameRoots(base, 'test-game'), 'redirect');
  assert.deepStrictEqual(fs.readdirSync(path.join(elsewhere, 'data')), []);
});

// ---- the package: an io object made on an ordinary package, then its root replaced ----
test('a package root replaced by a junction after it was opened: list and read refused before reading the other folder', async () => {
  const parent = path.join(TMP, 'pkgparent'); fs.mkdirSync(parent); const pkg = FX.makePackage(parent, 'game');
  const io = packageIo(pkg); assert.ok((await io.list()).length > 0);
  const foreign = path.join(TMP, 'foreign-package'); fs.mkdirSync(path.join(foreign, 'licenses'), {recursive: true});
  fs.writeFileSync(path.join(foreign, 'item.txt'), 'FOREIGN-PACKAGE-AREA'); fs.writeFileSync(path.join(foreign, 'licenses', 'l.txt'), 'FOREIGN-PACKAGE-AREA');
  const before = snapshot(foreign); fs.renameSync(pkg, pkg + '-kept'); J(foreign, pkg);
  await assert.rejects(io.list(), e => e.name === 'PackageError' && e.code === 'path');
  await assert.rejects(io.read('licenses/l.txt'), e => e.name === 'PackageError' && e.code === 'path');
  await assert.rejects(loadPackage(pkg), e => e.name === 'PackageError' && e.code === 'path');
  assert.deepStrictEqual(snapshot(foreign), before);
});
test('a folder inside the package replaced after it was opened: that read refused', async () => {
  const parent = path.join(TMP, 'pkgparent2'); fs.mkdirSync(parent); const pkg = FX.makePackage(parent, 'game'); const io = packageIo(pkg);
  const foreign = path.join(TMP, 'foreign-lic'); fs.mkdirSync(foreign); fs.writeFileSync(path.join(foreign, 'l.txt'), 'FOREIGN');
  fs.renameSync(path.join(pkg, 'licenses'), path.join(pkg, 'licenses-kept')); J(foreign, path.join(pkg, 'licenses'));
  await assert.rejects(io.read('licenses/l.txt'), e => e.name === 'PackageError' && e.code === 'path');
});

// ---- the host's Engine log and page files ----
test('the Engine log: written while the chain is real, refused (and nothing written) after the Engine folder is replaced', () => {
  const base = path.join(TMP, 'base' + (++n)); fs.mkdirSync(base); const roots = gameRoots(base, 'test-game');
  assert.strictEqual(appendLog(roots.anchor, roots.engineChain, 'host-log.txt', 'one\n'), true);
  const foreign = path.join(TMP, 'foreign-engine' + n); fs.mkdirSync(foreign); const before = snapshot(foreign);
  fs.renameSync(roots.engineRoot, roots.engineRoot + '-kept'); J(foreign, roots.engineRoot);
  assert.strictEqual(appendLog(roots.anchor, roots.engineChain, 'host-log.txt', 'two\n'), false); assert.deepStrictEqual(snapshot(foreign), before);
  assert.strictEqual(fs.readFileSync(path.join(roots.engineRoot + '-kept', 'host-log.txt'), 'utf8'), 'one\n');
});
test('page files: served while the page folder is real, refused after it is replaced by a junction', () => {
  const app = path.join(TMP, 'app' + (++n)); fs.mkdirSync(path.join(app, 'page', 'fonts'), {recursive: true}); fs.writeFileSync(path.join(app, 'page', 'game.html'), 'ours'); fs.writeFileSync(path.join(app, 'page', 'fonts', 'a.ccsf'), 'ours');
  const A = anchor(app, 'app'); assert.ok(pageFile(A, ['game.html'])); assert.ok(pageFile(A, ['fonts', 'a.ccsf'])); assert.strictEqual(pageFile(A, ['missing.js']), null);
  const foreign = path.join(TMP, 'foreign-page' + n); fs.mkdirSync(foreign); fs.writeFileSync(path.join(foreign, 'game.html'), 'FOREIGN');
  fs.renameSync(path.join(app, 'page'), path.join(app, 'page-kept')); J(foreign, path.join(app, 'page'));
  refused(() => pageFile(A, ['game.html']), 'redirect');
});

// ---- complete writes: a stand-in for the store's file calls, doing real writes into the test's own staging file ----
function faultArea(faults) {
  const base = path.join(TMP, 'base' + (++n)); fs.mkdirSync(base); const roots = gameRoots(base, 'test-game');
  createSaveStore(roots.anchor, roots.saveChain).apply({op: 'put', p: '/data/progress.sav', bytes: new Uint8Array(Buffer.from('PREVIOUS-COMPLETE'))});
  const calls = {write: 0};
  const F = Object.assign({}, fs, faults(calls));
  return {roots, s: createSaveStore(roots.anchor, roots.saveChain, {fs: F}), calls, file: path.join(roots.saveRoot, 'data', 'progress.sav')};
}
const INTENDED = 'NEW-COMPLETE-SAVE: a longer payload than one write call takes'.repeat(4);
function assertKept(a) {
  assert.strictEqual(fs.readFileSync(a.file, 'utf8'), 'PREVIOUS-COMPLETE', 'the previous save is byte-identical');
  assert.strictEqual(text(createSaveStore(a.roots.anchor, a.roots.saveChain).get('/data/progress.sav')), 'PREVIOUS-COMPLETE', 'and usable');
  assert.deepStrictEqual(fs.readdirSync(path.dirname(a.file)).filter(f => f !== 'progress.sav'), [], 'no partial payload left or promoted');
}
test('partial writes followed by completion produce exactly the whole payload', () => {
  const a = faultArea(c => ({writeSync: (fd, buf, off, len, pos) => { c.write++; return fs.writeSync(fd, buf, off, Math.min(len, 7), pos); }}));
  assert.strictEqual(put(a.s, '/data/progress.sav', INTENDED), true); assert.ok(a.calls.write > 10, 'many short writes');
  assert.strictEqual(fs.readFileSync(a.file, 'utf8'), INTENDED);
});
test('a write that makes no progress is a failure; the previous save stays', () => {
  const a = faultArea(c => ({writeSync: () => { c.write++; return 0; }}));
  refused(() => put(a.s, '/data/progress.sav', INTENDED), 'write'); assertKept(a);
});
test('an error after a written prefix is a failure; the previous save stays', () => {
  const a = faultArea(c => ({writeSync: (fd, buf, off, len, pos) => { if (c.write++ === 0) return fs.writeSync(fd, buf, off, 5, pos); throw Object.assign(new Error('I/O error'), {code: 'EIO'}); }}));
  refused(() => put(a.s, '/data/progress.sav', INTENDED), 'write'); assertKept(a);
});
test('an impossible byte count is a failure; the previous save stays', () => {
  const a = faultArea(c => ({writeSync: (fd, buf, off, len) => len + 1}));
  refused(() => put(a.s, '/data/progress.sav', INTENDED), 'write'); assertKept(a);
});
test('a flush failure is a failure; the previous save stays', () => {
  const a = faultArea(() => ({fsyncSync: () => { throw Object.assign(new Error('flush failed'), {code: 'EIO'}); }}));
  refused(() => put(a.s, '/data/progress.sav', INTENDED), 'write'); assertKept(a);
});
test('a close failure is a failure; the previous save stays', () => {
  const a = faultArea(() => ({closeSync: fd => { fs.closeSync(fd); throw Object.assign(new Error('close failed'), {code: 'EIO'}); }}));
  refused(() => put(a.s, '/data/progress.sav', INTENDED), 'write'); assertKept(a);
});
test('a promotion (rename) failure is a failure; the previous save stays', () => {
  const a = faultArea(() => ({renameSync: () => { throw Object.assign(new Error('access denied'), {code: 'EPERM'}); }}));
  refused(() => put(a.s, '/data/progress.sav', INTENDED), 'write'); assertKept(a);
});
test('ordinary new and replacement saves still work through the same write path', () => {
  const base = path.join(TMP, 'base' + (++n)); fs.mkdirSync(base); const roots = gameRoots(base, 'test-game'), s = createSaveStore(roots.anchor, roots.saveChain);
  const big = Buffer.alloc(3 * 1024 * 1024); for (let i = 0; i < big.length; i++) big[i] = (i * 31) & 255;
  s.apply({op: 'put', p: '/data/saves/abc/slot1.ccsstate', bytes: new Uint8Array(big)}); assert.ok(Buffer.from(s.get('/data/saves/abc/slot1.ccsstate').bytes).equals(big));
  put(s, '/data/saves/abc/cart.sav', 'first'); put(s, '/data/saves/abc/cart.sav', 'second'); assert.strictEqual(text(s.get('/data/saves/abc/cart.sav')), 'second');
});

// ---- error cleanup obeys the same owned-chain rule: a redirect detected before promotion is never followed to remove the staging copy ----
// The real store's file calls with one change: closing the real staging file is followed, before the call returns, by a completed
// replacement of one owned folder with a junction to a foreign folder that holds its own complete and unfinished copies of the save.
for (const which of ['CCS', 'game', 'Local']) {
  test(`${which} replaced just before promotion: refused, the foreign complete and unfinished files and the link left alone`, () => {
    const base = path.join(TMP, 'base' + (++n)); fs.mkdirSync(base); const roots = gameRoots(base, 'test-game');
    put(createSaveStore(roots.anchor, roots.saveChain), '/data/progress.sav', 'PREVIOUS-COMPLETE');
    const below = {CCS: ['test-game', 'Local'], game: ['Local'], Local: []}[which];
    const replaced = {CCS: path.join(base, 'CCS'), game: roots.gameRoot, Local: roots.saveRoot}[which];
    const foreign = path.join(TMP, 'foreign-cleanup' + n), fdata = path.join(foreign, ...below, 'data'); fs.mkdirSync(fdata, {recursive: true});
    fs.writeFileSync(path.join(fdata, 'progress.sav'), 'FOREIGN-COMPLETE'); fs.writeFileSync(path.join(fdata, 'progress.sav.writing'), 'FOREIGN-UNFINISHED-KEEP');
    const before = snapshot(foreign); let swapped = false;
    const F = Object.assign({}, fs, {closeSync(fd) { fs.closeSync(fd); fs.renameSync(replaced, replaced + '-kept'); J(foreign, replaced); swapped = true; }});
    refused(() => put(createSaveStore(roots.anchor, roots.saveChain, {fs: F}), '/data/progress.sav', 'NEW-COMPLETE-SAVE'), 'redirect');
    assert.ok(swapped, 'the replacement happened before the check');
    assert.deepStrictEqual(snapshot(foreign), before, 'foreign complete and unfinished files byte-identical, nothing added or removed');
    assert.ok(fs.lstatSync(replaced).isSymbolicLink(), 'the foreign link is left as it is');
    const keptLocal = path.join(replaced + '-kept', ...below);
    assert.strictEqual(fs.readFileSync(path.join(keptLocal, 'data', 'progress.sav'), 'utf8'), 'PREVIOUS-COMPLETE', 'the previous complete save is unchanged');
    // the real staging copy may stay in the renamed original folder: its location is no longer trusted, so it is not touched
    assert.ok(fs.readdirSync(path.join(keptLocal, 'data')).every(f => f === 'progress.sav' || f === 'progress.sav.writing'));
  });
}
test('a save name replaced by a link just before promotion: refused, our own staging copy removed (the chain is still ours), the link left alone', () => {
  const base = path.join(TMP, 'base' + (++n)); fs.mkdirSync(base); const roots = gameRoots(base, 'test-game');
  const data = path.join(roots.saveRoot, 'data'); put(createSaveStore(roots.anchor, roots.saveChain), '/data/progress.sav', 'PREVIOUS-COMPLETE');
  const foreign = path.join(TMP, 'foreign-name' + n); fs.mkdirSync(foreign); fs.writeFileSync(path.join(foreign, 'x'), 'FOREIGN'); const before = snapshot(foreign);
  const F = Object.assign({}, fs, {closeSync(fd) { fs.closeSync(fd); fs.renameSync(path.join(data, 'progress.sav'), path.join(data, 'progress.sav.kept')); J(foreign, path.join(data, 'progress.sav')); }});
  refused(() => put(createSaveStore(roots.anchor, roots.saveChain, {fs: F}), '/data/progress.sav', 'NEW-COMPLETE-SAVE'), 'redirect');
  assert.deepStrictEqual(snapshot(foreign), before); assert.ok(fs.lstatSync(path.join(data, 'progress.sav')).isSymbolicLink());
  assert.strictEqual(fs.existsSync(path.join(data, 'progress.sav.writing')), false, 'our own unfinished copy in our own folder is removed');
  assert.strictEqual(fs.readFileSync(path.join(data, 'progress.sav.kept'), 'utf8'), 'PREVIOUS-COMPLETE');
});
