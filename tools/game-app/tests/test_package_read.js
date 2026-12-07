// node-io.js packageIo().read(): the bytes come from the file that was checked, or the read is refused. Every input here is made-up text in
// a new temporary folder; the swaps happen at the exact moments a read could be fooled (fs calls wrapped for one step only).
//   node --test tests/test_package_read.js     (CCS_TEST_TMP=<scratch folder>)
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
'use strict';
const test = require('node:test'), assert = require('node:assert'), fs = require('fs'), path = require('path'), os = require('os'), cp = require('child_process');
const {packageIo} = require('../package/node-io.js');
const ROOT = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-pkgread-'));
let n = 0;
function pkg() { const d = path.join(ROOT, 'c' + (++n)), p = path.join(d, 'package'); fs.mkdirSync(path.join(p, 'info'), {recursive: true});
  fs.writeFileSync(path.join(p, 'info', 'page.json'), '{"made_up":"checked bytes"}'); fs.writeFileSync(path.join(d, 'other.json'), '{"made_up":"other bytes!"}'); return {d, p}; }
// wrap fs[name] for its next call only
function once(name, before) { const real = fs[name]; fs[name] = function (...a) { fs[name] = real; before(...a); return real.apply(fs, a); }; }
function junction(link, target) { cp.execFileSync('cmd', ['/c', 'mklink', '/J', link, target], {stdio: 'ignore'}); }

test('a normal read returns the file\'s bytes', async () => {
  const {p} = pkg(); assert.strictEqual(Buffer.from(await packageIo(p).read('info/page.json')).toString(), '{"made_up":"checked bytes"}');
});
test('a file replaced between the check and the open is refused (the open file is not the one checked)', async () => {
  const {d, p} = pkg(), io = packageIo(p), f = path.join(p, 'info', 'page.json');
  once('openSync', () => { fs.unlinkSync(f); fs.copyFileSync(path.join(d, 'other.json'), f); });
  await assert.rejects(io.read('info/page.json'), /changed while it was being read/);
});
test('a file that grows after the check is refused (exactly the size checked, no more)', async () => {
  const {p} = pkg(), io = packageIo(p), f = path.join(p, 'info', 'page.json');
  once('openSync', () => { fs.appendFileSync(f, 'more'); });
  await assert.rejects(io.read('info/page.json'), /changed while it was being read/);
});
test('a folder on the way replaced by a junction after the chain was checked, before the open, is refused (the chain is checked again after the read)', async () => {
  const {d, p} = pkg(), io = packageIo(p), info = path.join(p, 'info'), away = path.join(d, 'away'); fs.mkdirSync(away); fs.copyFileSync(path.join(info, 'page.json'), path.join(away, 'page.json'));
  // the read's own identity lstat (the one taken with bigint) comes right after the chain check: swap the folder just before it
  const real = fs.lstatSync; fs.lstatSync = function (q, o) { if (o && o.bigint) { fs.lstatSync = real; fs.renameSync(info, path.join(d, 'info-moved')); junction(info, away); } return real.apply(fs, arguments); };
  try { await assert.rejects(io.read('info/page.json'), /link/); } finally { fs.lstatSync = real; }
});
test('a hard-linked file: refused by a strict reader (a builder), still read by the ordinary reader (an app checks every file by its SHA-256)', async () => {
  const {d, p} = pkg(); fs.linkSync(path.join(p, 'info', 'page.json'), path.join(d, 'second-name.json'));
  await assert.rejects(packageIo(p, {strict: true}).read('info/page.json'), /hard link/);
  assert.strictEqual(Buffer.from(await packageIo(p).read('info/page.json')).toString(), '{"made_up":"checked bytes"}');
});
