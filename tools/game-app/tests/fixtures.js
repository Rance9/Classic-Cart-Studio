/* Made-up test data for the game-app tests: an inert NROM image (never a real game), CCSGAME records and complete packages in a
 * temporary folder. Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const fs = require('fs'), path = require('path'), crypto = require('crypto');
const P = require('../package/ccs-game-package.js');
const sha = b => crypto.createHash('sha256').update(b).digest('hex');
const u8 = b => new Uint8Array(b);

// 16 KiB PRG of 0xFF, 8 KiB CHR of zero
function fakeRom({prgUnits = 1, chrUnits = 1, trainer = false} = {}) {
  const h = Buffer.from([0x4E, 0x45, 0x53, 0x1A, prgUnits, chrUnits, trainer ? 4 : 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
  return Buffer.concat([h, Buffer.alloc(trainer ? 512 : 0), Buffer.alloc(prgUnits * 16384, 0xFF), Buffer.alloc(chrUnits * 8192)]);
}
function uuidBytes(s) { return Buffer.from(s.replace(/-/g, ''), 'hex'); }
function record({id, family, region = 5, tv = 1, layout = 0, build = 7, version = 1, size = 64, flags = 0, crcFix = 0}) {
  const r = Buffer.alloc(64); Buffer.from([0x43, 0x43, 0x53, 0x47, 0x41, 0x4D, 0x45, 0x1A]).copy(r, 0);
  r[8] = version; r[9] = size; r[10] = region; r[11] = tv; r.writeUInt16LE(layout, 12); r.writeUInt16LE(flags, 14);
  uuidBytes(id).copy(r, 16); uuidBytes(family).copy(r, 32); r.writeUInt32LE(build, 48);
  r.writeUInt32LE((P.crc32(u8(r), 0, 60) + crcFix) >>> 0, 60); return r;
}
const ID = '0d6a1f4e-2b7c-4c1d-9e8f-123456789abc', FAM = '7f3e2d1c-0b9a-4876-a543-210fedcba987';
const OTHER = '11111111-2222-4333-8444-555555555555';

// a complete package in tmp/name built from made-up files; tweak(m, dir) may change it before package.json is written
function makePackage(tmp, name, {rom = fakeRom(), ccsgame = 'absent', tweak} = {}) {
  const dir = path.join(tmp, name); fs.mkdirSync(path.join(dir, 'rom'), {recursive: true}); fs.mkdirSync(path.join(dir, 'info')); fs.mkdirSync(path.join(dir, 'licenses'));
  const info = Buffer.from(JSON.stringify({schema: 'ccs-info-page/1', title: 'Classic Cart Studio', sections: [{heading: 'H', text: 'T'}]}));
  const lic = Buffer.from('license text\n');
  fs.writeFileSync(path.join(dir, 'rom', 'game.nes'), rom); fs.writeFileSync(path.join(dir, 'info', 'ccs-info.json'), info); fs.writeFileSync(path.join(dir, 'licenses', 'l.txt'), lic);
  const trainer = rom[6] & 4 ? 512 : 0;
  const m = {schema: P.SCHEMA, package: {revision: 1},
    game: {id: ID, region: 'world', tv_system: 'ntsc', title: 'Test Game', version: '1.0', storage_key: 'test-game'},
    save_family: {id: FAM, cart_layout: 0, reads_cart_layouts: []},
    rom: {path: 'rom/game.nes', sha256: sha(rom), length: rom.length, content_sha256: sha(rom.subarray(16 + trainer)), ccsgame},
    files: [{path: 'rom/game.nes', sha256: sha(rom), length: rom.length, kind: 'rom'}, {path: 'info/ccs-info.json', sha256: sha(info), length: info.length, kind: 'data'}, {path: 'licenses/l.txt', sha256: sha(lic), length: lic.length, kind: 'text'}],
    presentation: {splash: {lines: ['Test Game']}, about: [{heading: 'About', text: 'A test.'}], ccs_info: 'info/ccs-info.json'},
    licenses: [{title: 'Test license', covers: 'Test Game', path: 'licenses/l.txt'}], notices: [],
    distribution: {modes: ['local']}, platforms: {windows: {exe_name: 'Test Game'}}};
  if (tweak) tweak(m, dir);
  fs.writeFileSync(path.join(dir, 'package.json'), JSON.stringify(m)); return dir;
}

// every file below dir with its SHA-256, never following a link (a link is listed as such): to show something stayed unchanged
function snapshot(dir) {
  const out = {};
  const walk = (d, rel) => { for (const n of fs.readdirSync(d).sort()) { const p = path.join(d, n), st = fs.lstatSync(p), r = rel ? rel + '/' + n : n;
    if (st.isSymbolicLink()) out[r] = 'link'; else if (st.isDirectory()) { out[r + '/'] = 'dir'; walk(p, r); } else out[r] = sha(fs.readFileSync(p)); } };
  walk(dir, ''); return out;
}
// a folder outside every tested area holding one known file
function sentinel(tmp, name) { const d = path.join(tmp, name); fs.mkdirSync(d, {recursive: true}); fs.writeFileSync(path.join(d, 'sentinel.txt'), 'outside: must stay unchanged\n'); return d; }

module.exports = {sha, u8, fakeRom, record, ID, FAM, OTHER, makePackage, snapshot, sentinel};
