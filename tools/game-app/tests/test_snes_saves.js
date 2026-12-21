/* Super NES save states in the shared saved-games model (ccs-saves.js): an imported saved-progress file brings in a Super NES game's
 * cartridge save but never its save states (the receipt counts what was left out; the file itself is not changed); a transfer between this
 * person's own save roots carries them; NES states are imported as before. Made-up saves only, over the Windows host's real store.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   node --test tools/game-app/tests/test_snes_saves.js    (CCS_TEST_TMP=<scratch folder>) */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto');
const M = require('../../rom-pipeline/studio/ccs-saves.js');
const {gameRoots, createSaveStore} = require('../host/electron/save-store.js');
const TMP = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-snes-saves-'));
test.after(() => fs.rmSync(TMP, {recursive: true, force: true}));
const sha = b => crypto.createHash('sha256').update(b).digest('hex'), B = s => new Uint8Array(Buffer.from(s));
const LIB = {kind: 'library', edition: 'ccs'};
const NES = sha('a made-up NES game'), SNES = sha('a made-up Super NES game');
const id = build => ({content_sha256: build, build_content_sha256: build, cart_layout: null});
const accept = i => id(i.content_sha256);
function state(build, core, text) {
  const p = Buffer.from(text), h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', rom_content_sha256: build, core, core_version: core === 'supafaust' ? '642d1d1b' : 'ac0d00a7',
    platform: 'web-wasm32', size: p.length, crc32: M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0')}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }
let n = 0;
function root() { const base = path.join(TMP, 'r' + (++n)); fs.mkdirSync(base); const r = gameRoots(base, 'snes'); return createSaveStore(r.anchor, r.saveChain, {}); }
const view = async (st, build) => (await M.session(st, id(build))).view;
const slot = async (st, build, k) => ((await M.describe(st)).games['c-' + build]?.builds[build]?.slots['slot' + k]) || null;
const cart = async (st, build) => (await view(st, build)).get(`/data/saves/${build}/cart.sav`);
// a root with an NES game (cartridge save and two states) and a Super NES game (cartridge save and two states)
async function source() {
  const st = root(); await M.bindRoot(st, LIB);
  const nv = await view(st, NES); await nv.apply({op: 'put', p: `/data/saves/${NES}/cart.sav`, u8: B('NES-CART')});
  await nv.apply({op: 'put', p: `/data/saves/${NES}/slot1.ccsstate`, u8: state(NES, 'fceumm', 'N1')}); await nv.apply({op: 'put', p: `/data/saves/${NES}/slot2.ccsstate`, u8: state(NES, 'fceumm', 'N2')});
  const sv = await view(st, SNES); await sv.apply({op: 'put', p: `/data/saves/${SNES}/cart.sav`, u8: B('SNES-CART')});
  await sv.apply({op: 'put', p: `/data/saves/${SNES}/slot1.ccsstate`, u8: state(SNES, 'supafaust', 'S1')}); await sv.apply({op: 'put', p: `/data/saves/${SNES}/slot3.ccsstate`, u8: state(SNES, 'supafaust', 'S3')});
  return st; }
const text = b => b && Buffer.from(b.bytes || b).toString();

test('an imported saved-progress file: a Super NES game\'s cartridge save comes in, its save states do not; NES states as before', async () => {
  const src = await source(), out = (await M.exportBundle(src)).bytes, copy = Buffer.from(out);
  const dst = root(); await M.bindRoot(dst, LIB);
  const rc = await M.importBundle(dst, out, {accept});
  assert.strictEqual(rc.state, 'done'); assert.strictEqual(rc.states_not_imported, 2, 'the receipt counts the two states left out');
  assert.ok(Buffer.from(out).equals(copy), 'the file is not changed');
  assert.strictEqual(text(await cart(dst, SNES)), 'SNES-CART'); assert.strictEqual(text(await cart(dst, NES)), 'NES-CART');
  for (const k of [1, 3]) { const sl = await slot(dst, SNES, k); assert.ok(!sl || !sl.generations.length, `Super NES slot ${k} stays empty`); }
  for (const k of [1, 2]) assert.strictEqual((await slot(dst, NES, k)).generations.length, 1, `NES slot ${k} imported`);
  assert.strictEqual(text(await (await view(dst, NES)).get(`/data/saves/${NES}/slot1.ccsstate`)).slice(-2), 'N1');
});

test('an NES-only file: nothing is said about states left out', async () => {
  const st = root(); await M.bindRoot(st, LIB); const v = await view(st, NES); await v.apply({op: 'put', p: `/data/saves/${NES}/slot1.ccsstate`, u8: state(NES, 'fceumm', 'ONLY')});
  const dst = root(); await M.bindRoot(dst, LIB);
  const rc = await M.importBundle(dst, (await M.exportBundle(st)).bytes, {accept});
  assert.strictEqual(rc.states_not_imported, undefined); assert.strictEqual((await slot(dst, NES, 1)).generations.length, 1);
});

test('a transfer between this person\'s own roots carries the Super NES states', async () => {
  const src = await source(), dst = root(); await M.bindRoot(dst, LIB);
  const rc = await M.transfer(src, dst, {accept});
  assert.strictEqual(rc.state, 'done'); assert.strictEqual(rc.states_not_imported, undefined);
  for (const k of [1, 3]) assert.strictEqual((await slot(dst, SNES, k)).generations.length, 1, `Super NES slot ${k} carried`);
  assert.strictEqual(text(await (await view(dst, SNES)).get(`/data/saves/${SNES}/slot3.ccsstate`)).slice(-2), 'S3');
});
