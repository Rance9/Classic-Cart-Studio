/* The Windows host's preload (host/electron/preload.js) loads and exposes exactly the page's bridge: run here against a stand-in for the
 * electron module (no window, no Electron), node --test. Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), path = require('path'), vm = require('vm');
const SRC = path.join(__dirname, '..', 'host', 'electron', 'preload.js');
function load({syncAnswer = false} = {}) {
  const exposed = {}, sent = [];
  const electron = {contextBridge: {exposeInMainWorld: (k, v) => { exposed[k] = v; }},
    ipcRenderer: {invoke: (ch, ...a) => { sent.push([ch, a]); return Promise.resolve(ch === 'store:list' ? [] : null); }, on: () => {}, sendSync: ch => { sent.push([ch]); return ch === 'host:measurement-build' ? syncAnswer : undefined; }}};
  const sandbox = {require: m => { if (m === 'electron') return electron; throw new Error('a sandboxed preload requires only electron: ' + m); }, module: {}, exports: {}, process: {}, console};
  vm.runInNewContext(fs.readFileSync(SRC, 'utf8'), sandbox, {filename: SRC});
  return {api: exposed.ccsHost, sent};
}
test('the preload parses and exposes the page bridge, nothing else', () => {
  const {api} = load(); assert.ok(api, 'window.ccsHost exposed');
  assert.deepStrictEqual(Object.keys(api).sort(), ['closeState', 'gameBase', 'kind', 'measurementBuild', 'onCloseRequested', 'quit', 'runtimeNotice', 'savesExport', 'savesImportRead', 'savesImports', 'storeApply', 'storeGet', 'storeLimits', 'storeList'].sort());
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
  assert.deepStrictEqual([...new Set(sent.map(s => s[0]))].sort(), ['host:measurement-build', 'host:quit', 'saves:export', 'saves:import-read', 'saves:imports', 'store:apply', 'store:get', 'store:limits', 'store:list'].sort());
});
