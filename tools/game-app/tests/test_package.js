/* The package checker's own tests (node --test). Only inert, made-up buffers and copies of the two example packages in a temporary
 * folder are used; no original game file is changed. Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_package.js         (CCS_TEST_PACKAGES=<folder holding thwaite/ and concentration-room/>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto');
const P = require('../package/ccs-game-package.js'), {loadPackage, packageIo} = require('../package/node-io.js');
const PKGS = process.env.CCS_TEST_PACKAGES;
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-pkg-'));
const FX = require('./fixtures.js'), {sha, u8, fakeRom, record, ID, FAM, OTHER} = FX;
const makePackage = (name, opts) => FX.makePackage(TMP, name, opts);
async function refused(dir, code) {
  await assert.rejects(loadPackage(dir), e => { assert.strictEqual(e.name, 'PackageError', e.message); if (code) assert.strictEqual(e.code, code, e.message); return true; });
}

test('a complete made-up package is accepted', async () => { const r = await loadPackage(makePackage('ok')); assert.strictEqual(r.manifest.game.id, ID); assert.strictEqual(r.record, null); });

test('the two example packages are accepted and keep their frozen identities', {skip: !PKGS}, async () => {
  const t = await loadPackage(path.join(PKGS, 'thwaite')), c = await loadPackage(path.join(PKGS, 'concentration-room'));
  assert.strictEqual(t.manifest.game.id, '78540f9f-501e-4cbd-b7cc-32ea961e3bed'); assert.strictEqual(c.manifest.game.id, '5a72fccc-952e-414a-9478-b1b00e29f55c');
  assert.notStrictEqual(t.manifest.game.storage_key, c.manifest.game.storage_key); assert.notStrictEqual(t.manifest.save_family.id, c.manifest.save_family.id);
  assert.strictEqual(t.rom.length, 24592); assert.strictEqual(sha(t.rom), '3543ebf804f80abb19acfde4630a909a7485e2d69487900fd93b5698c412adc5');
});

// ---- files ----
test('a changed game file is refused (digest)', async () => { const d = makePackage('rom-changed'); const f = path.join(d, 'rom', 'game.nes'); const b = fs.readFileSync(f); b[100] ^= 1; fs.writeFileSync(f, b); await refused(d, 'digest'); });
test('an unlisted file is refused', async () => { const d = makePackage('unlisted'); fs.writeFileSync(path.join(d, 'rom', 'extra.txt'), 'x'); await refused(d, 'unlisted'); });
test('an unused folder is refused', async () => { const d = makePackage('emptydir'); fs.mkdirSync(path.join(d, 'scripts')); await refused(d, 'path'); });
test('a listed file that is missing is refused', async () => { const d = makePackage('missing'); fs.unlinkSync(path.join(d, 'licenses', 'l.txt')); await refused(d, 'missing'); });
test('a link inside the package is refused, never followed', async () => {
  const d = makePackage('link'); const target = fs.mkdtempSync(path.join(TMP, 'outside-'));
  fs.symlinkSync(target, path.join(d, 'info', 'elsewhere'), 'junction'); await refused(d, 'path'); });
test('a program file is refused by its kind', async () => { await refused(makePackage('exe', {tweak: m => { m.files.push({path: 'tools/run.exe', sha256: '0'.repeat(64), length: 1, kind: 'data'}); }}), 'kind'); });
test('a script is refused (no kind accepts it)', async () => { await refused(makePackage('js', {tweak: m => { m.files.push({path: 'page/x.js', sha256: '0'.repeat(64), length: 1, kind: 'script'}); }}), 'kind'); });

// ---- paths ----
for (const [name, p] of [['parent', '../x.png'], ['absolute', '/x.png'], ['drive', 'C:/x.png'], ['backslash', 'art\\x.png'], ['dot', './x.png'], ['reserved', 'art/con.png'], ['empty-seg', 'art//x.png'], ['trailing-dot', 'art/x.png.'], ['deep', 'a/b/c/d/e/f/x.png']]) {
  test(`path "${p}" is refused`, async () => { await refused(makePackage('path-' + name, {tweak: m => { m.files.push({path: p, sha256: '0'.repeat(64), length: 1, kind: 'image'}); }}), 'path'); });
}
test('the same path twice (any case) is refused', async () => { await refused(makePackage('dup', {tweak: m => { m.files.push(Object.assign({}, m.files[1], {path: 'INFO/ccs-info.json'})); }}), 'path'); });

// ---- the manifest ----
test('an unknown field is refused, not ignored', async () => { await refused(makePackage('unknown', {tweak: m => { m.game.publisher = 'x'; }}), 'unknown_field'); });
test('a top-level unknown field is refused', async () => { await refused(makePackage('unknown2', {tweak: m => { m.scripts = []; }}), 'unknown_field'); });
test('another schema is refused', async () => { await refused(makePackage('schema', {tweak: m => { m.schema = 'ccs-game-package/2'; }}), 'schema'); });
test('a game ID that is not a UUID is refused', async () => { await refused(makePackage('id', {tweak: m => { m.game.id = 'Thwaite'; }}), 'identity'); });
test('the game ID used as the save family is refused', async () => { await refused(makePackage('idfam', {tweak: m => { m.save_family.id = m.game.id; }}), 'identity'); });
test('a storage key with a path in it is refused', async () => { await refused(makePackage('key', {tweak: m => { m.game.storage_key = '../other-game'; }}), 'identity'); });
test('a storage key naming a Steam area is refused', async () => { await refused(makePackage('key2', {tweak: m => { m.game.storage_key = 'Steam'; }}), 'identity'); });
for (const key of ['con', 'prn', 'aux', 'nul', 'com1', 'com9', 'lpt1', 'lpt9']) {
  test(`the Windows device name "${key}" is refused as a storage key`, async () => {
    const d = makePackage('reserved-' + key, {tweak: m => { m.game.storage_key = key; }});
    await refused(d, 'identity');
    assert.throws(() => P.checkManifest(JSON.parse(fs.readFileSync(path.join(d, 'package.json'), 'utf8'))), e => e.code === 'identity' && /device/.test(e.message)); });
}
test('storage keys that only look like device names stay usable', async () => {
  for (const key of ['con-game', 'console', 'com10', 'lpt-quest', 'aux2x', 'null']) await loadPackage(makePackage('nearly-' + key, {tweak: m => { m.game.storage_key = key; }})); });
test('CRC-32 is the standard one (check value of "123456789")', () => { assert.strictEqual(P.crc32(u8(Buffer.from('123456789'))), 0xCBF43926); });
test('a package root that is a junction is refused', async () => {
  const real = makePackage('root-real'); const link = path.join(TMP, 'root-link'); fs.symlinkSync(real, link, 'junction'); await refused(link, 'path'); });
test('a package reached through a linked parent folder (an installation path) is accepted', async () => {
  const real = path.join(TMP, 'install-real'); fs.mkdirSync(real); FX.makePackage(real, 'game');
  const link = path.join(TMP, 'install-link'); fs.symlinkSync(real, link, 'junction');
  const r = await loadPackage(path.join(link, 'game')); assert.strictEqual(r.manifest.game.id, ID); });
test('a file read through a linked folder inside the package is refused', async () => {
  const d = makePackage('read-through-link'); const outside = FX.sentinel(TMP, 'read-outside'); fs.copyFileSync(path.join(d, 'licenses', 'l.txt'), path.join(outside, 'l.txt'));
  fs.rmSync(path.join(d, 'licenses'), {recursive: true}); fs.symlinkSync(outside, path.join(d, 'licenses'), 'junction');
  await assert.rejects(packageIo(d).read('licenses/l.txt'), e => e.name === 'PackageError' && e.code === 'path'); await refused(d, 'path'); });
test('an unknown region is refused', async () => { await refused(makePackage('region', {tweak: m => { m.game.region = 'us'; }}), 'identity'); });
test('a second game file is refused', async () => { await refused(makePackage('tworoms', {tweak: m => { m.files.push({path: 'rom/b.nes', sha256: '0'.repeat(64), length: 40000, kind: 'rom'}); }}), 'rom'); });
test('a package larger than the limit is refused', async () => { await refused(makePackage('big', {tweak: m => { for (let i = 0; i < 9; i++) m.files.push({path: `art/p${i}.png`, sha256: '0'.repeat(64), length: 16 * 1024 * 1024, kind: 'image'}); }}), 'bounds'); });
test('markup in text is kept as text (control characters refused)', async () => { await refused(makePackage('ctl', {tweak: m => { m.presentation.about[0].text = 'a\u0007b'; }}), 'field'); });
test('a notice source must be an https address', async () => { await refused(makePackage('src', {tweak: m => { m.notices.push({covers: 'x', text: 'y', source: 'file:///C:/Windows'}); }}), 'field'); });
test('an information page that is not the CCS page format is refused', async () => {
  const d = makePackage('info'); const f = path.join(d, 'info', 'ccs-info.json'); const b = Buffer.from('{"schema":"html","title":"x","sections":[]}'); fs.writeFileSync(f, b);
  const m = JSON.parse(fs.readFileSync(path.join(d, 'package.json'))); m.files[1].sha256 = sha(b); m.files[1].length = b.length; fs.writeFileSync(path.join(d, 'package.json'), JSON.stringify(m)); await refused(d, 'schema'); });

// ---- distribution ----
test('a Steam package needs exactly its own Auto-Cloud rule', async () => {
  const ok = m => { m.distribution.modes = ['local', 'steam']; m.steam = {app_id: 480, auto_cloud: P.steamCloudRule('test-game')}; };
  await loadPackage(makePackage('steam-ok', {tweak: ok}));
  await refused(makePackage('steam-parent', {tweak: m => { ok(m); m.steam.auto_cloud.subdirectory = 'CCS/test-game'; }}), 'steam');
  await refused(makePackage('steam-guest', {tweak: m => { ok(m); m.steam.auto_cloud.subdirectory = 'CCS/test-game/Guest'; }}), 'steam');
  await refused(makePackage('steam-root', {tweak: m => { ok(m); m.steam.auto_cloud.root = 'WinMyDocuments'; }}), 'steam');
  await refused(makePackage('steam-id3', {tweak: m => { ok(m); m.steam.auto_cloud.subdirectory = 'CCS/test-game/Steam/{Steam3AccountID}'; }}), 'steam');
  await refused(makePackage('steam-none', {tweak: m => { m.distribution.modes = ['steam']; }}), 'steam');
  await refused(makePackage('steam-extra', {tweak: m => { m.steam = {app_id: 480, auto_cloud: P.steamCloudRule('test-game')}; }}), 'steam');
});
test('an unknown distribution mode is refused', async () => { await refused(makePackage('mode', {tweak: m => { m.distribution.modes = ['local', 'cloud']; }}), 'field'); });

// ---- the game file and its CCSGAME record ----
test('a file without an iNES header is refused', async () => { const r = fakeRom(); r[0] = 0; await refused(makePackage('nohdr', {rom: r}), 'rom'); });
test('a file shorter than its header says is refused', async () => { await refused(makePackage('short', {rom: fakeRom().subarray(0, 16 + 16384)}), 'rom'); });
test('a trainer is skipped for the content digest', async () => { await loadPackage(makePackage('trainer', {rom: fakeRom({trainer: true})})); });
function romWith(...recs) { const r = fakeRom(); for (const [off, rec] of recs) rec.copy(r, 16 + off); return r; }
const good = () => record({id: ID, family: FAM});
test('a matching record is read when the package says present', async () => { const r = await loadPackage(makePackage('rec-ok', {rom: romWith([128, good()]), ccsgame: 'present'})); assert.strictEqual(r.record.game_id, ID); assert.strictEqual(r.record.offset, 16 + 128); });
test('a record the package does not declare is refused', async () => { await refused(makePackage('rec-undeclared', {rom: romWith([128, good()])}), 'record'); });
test('a declared record that is missing is refused', async () => { await refused(makePackage('rec-missing', {ccsgame: 'present'}), 'record'); });
test('an unaligned record is not a record (declared present: refused)', async () => { await refused(makePackage('rec-unaligned', {rom: romWith([100, good()]), ccsgame: 'present'}), 'record'); });
test('a record with another game ID is refused', async () => { await refused(makePackage('rec-other', {rom: romWith([64, record({id: OTHER, family: FAM})]), ccsgame: 'present'}), 'record'); });
test('a record from another region is refused', async () => { await refused(makePackage('rec-region', {rom: romWith([64, record({id: ID, family: FAM, region: 1})]), ccsgame: 'present'}), 'record'); });
test('a record with another save layout is refused', async () => { await refused(makePackage('rec-layout', {rom: romWith([64, record({id: ID, family: FAM, layout: 2})]), ccsgame: 'present'}), 'record'); });
test('a damaged record is refused, never skipped', async () => { await refused(makePackage('rec-crc', {rom: romWith([64, record({id: ID, family: FAM, crcFix: 1})]), ccsgame: 'present'}), 'record'); });
test('a record of a later version is refused', async () => { await refused(makePackage('rec-ver', {rom: romWith([64, record({id: ID, family: FAM, version: 2})]), ccsgame: 'present'}), 'record'); });
test('a record with flags is refused', async () => { await refused(makePackage('rec-flags', {rom: romWith([64, record({id: ID, family: FAM, flags: 1})]), ccsgame: 'present'}), 'record'); });
test('two records are refused', async () => { await refused(makePackage('rec-two', {rom: romWith([64, good()], [192, good()]), ccsgame: 'present'}), 'record'); });
test('the build number is not identity', async () => { await loadPackage(makePackage('rec-build', {rom: romWith([64, record({id: ID, family: FAM, build: 99})]), ccsgame: 'present'})); });
test('a record in CHR ROM is not read', async () => { const r = fakeRom(); good().copy(r, 16 + 16384); await loadPackage(makePackage('rec-chr', {rom: r})); });

test.after(() => { try { fs.rmSync(TMP, {recursive: true, force: true}); } catch (e) {} });
