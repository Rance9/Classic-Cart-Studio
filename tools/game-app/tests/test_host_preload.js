/* The Windows host's preload (host/electron/preload.js) loads and exposes exactly the page's bridge: run here against a stand-in for the
 * electron module (no window, no Electron), node --test. Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), path = require('path'), vm = require('vm');
const SRC = path.join(__dirname, '..', 'host', 'electron', 'preload.js');
function load({syncAnswer = false, edition = 'local'} = {}) {
  const exposed = {}, sent = [];
  const electron = {contextBridge: {exposeInMainWorld: (k, v) => { exposed[k] = v; }},
    ipcRenderer: {invoke: (ch, ...a) => { sent.push([ch, a]); return Promise.resolve(ch === 'store:list' ? [] : null); }, on: () => {}, sendSync: ch => { sent.push([ch]); return ch === 'host:measurement-build' ? syncAnswer : ch === 'host:edition' ? edition : undefined; }}};
  const sandbox = {require: m => { if (m === 'electron') return electron; throw new Error('a sandboxed preload requires only electron: ' + m); }, module: {}, exports: {}, process: {}, console};
  vm.runInNewContext(fs.readFileSync(SRC, 'utf8'), sandbox, {filename: SRC});
  return {api: exposed.ccsHost, sent};
}
test('the preload parses and exposes the page bridge, nothing else', () => {
  const {api} = load(); assert.ok(api, 'window.ccsHost exposed');
  assert.strictEqual(api.edition, 'local'); assert.strictEqual(api.steam, undefined, 'the outside-Steam edition has no Steam bridge');
  assert.deepStrictEqual(Object.keys(api).sort(), ['closeState', 'edition', 'gameBase', 'kind', 'measurementBuild', 'onCloseRequested', 'quit', 'runtimeNotice', 'savesExport', 'savesImportRead', 'savesImports', 'storeApply', 'storeGet', 'storeLimits', 'storeList'].sort());
  for (const k of ['storeList', 'storeLimits', 'storeGet', 'storeApply', 'quit', 'onCloseRequested', 'savesExport', 'savesImports', 'savesImportRead']) assert.strictEqual(typeof api[k], 'function', k);
  assert.strictEqual(typeof api.runtimeNotice, 'string');
});
test('the measurement flag is the host\'s own answer, false unless the host says true', () => {
  assert.strictEqual(load().api.measurementBuild, false); assert.strictEqual(load({syncAnswer: true}).api.measurementBuild, true);
  assert.strictEqual(load({syncAnswer: 'yes'}).api.measurementBuild, false);
});
test('the bridge calls only the host\'s own channels', async () => {
  const {api, sent} = load(); await api.storeList(); await api.storeLimits(); await api.storeGet('/data/x'); await api.storeApply({op: 'del', p: '/data/x'});
  await api.savesImports(); await api.savesImportRead('x.zip'); await api.savesExport(new Uint8Array(1)); await api.quit();
  assert.deepStrictEqual([...new Set(sent.map(s => s[0]))].sort(), ['host:edition', 'host:measurement-build', 'host:quit', 'saves:export', 'saves:import-read', 'saves:imports', 'store:apply', 'store:get', 'store:limits', 'store:list'].sort());
});

test('the Steam edition adds the account and controllers bridge, and only when the host says it is the Steam edition', async () => {
  const {api, sent} = load({edition: 'steam'}); assert.strictEqual(api.edition, 'steam');
  assert.deepStrictEqual(Object.keys(api.steam).sort(), ['account', 'dropHeld', 'guestApply', 'guestGet', 'guestLimits', 'guestList', 'guestOpen', 'held', 'onAccount', 'onPads', 'padsNow', 'useAccount', 'useGuest']);
  await api.steam.account(); await api.steam.padsNow(); await api.steam.held(); await api.steam.dropHeld();
  await api.steam.useAccount(); await api.steam.useGuest(); await api.steam.guestOpen();
  await api.steam.guestList(); await api.steam.guestLimits(); await api.steam.guestGet('/data/x'); await api.steam.guestApply({op: 'del', p: '/data/x'});
  assert.deepStrictEqual(sent.filter(s => /^(steam|guest):/.test(s[0])).map(s => s[0]), ['steam:account', 'steam:pads-now', 'steam:held', 'steam:drop-held', 'steam:use-account', 'steam:use-guest', 'steam:guest-open',
    'guest:list', 'guest:limits', 'guest:get', 'guest:apply']);
  for (const odd of ['Steam', 'guest', null, 1]) { const l = load({edition: odd}); assert.strictEqual(l.api.edition, 'local'); assert.strictEqual(l.api.steam, undefined); }
});
