/* The page's only way to the host (sandboxed preload): the save store and the end of the session. Nothing here reads or writes a path the
 * page chooses outside this game's own save folder, and nothing here can load another game. Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const {contextBridge, ipcRenderer} = require('electron');
const why = e => { const m = String((e && e.message) || e || ''); const i = m.lastIndexOf('Error: '); return i >= 0 ? m.slice(i + 7) : m; };
const call = (ch, ...a) => ipcRenderer.invoke(ch, ...a).catch(e => { const x = new Error(why(e)); x.ccsWhy = why(e); throw x; });
contextBridge.exposeInMainWorld('ccsHost', {
  kind: 'windows',
  gameBase: 'game/',   // the checked package, served by the host from memory on the page's own origin
  storeList: () => call('store:list'),
  storeLimits: () => call('store:limits'),
  storeGet: p => call('store:get', p),
  storeApply: j => call('store:apply', j),
  quit: () => ipcRenderer.invoke('host:quit'),
  // Saved Progress: exports and imports through this game's one exchange folder (the host names every path; the page never does)
  savesExport: bytes => call('saves:export', bytes),
  savesImports: () => call('saves:imports'),
  savesImportRead: name => call('saves:import-read', name),
  measurementBuild: (() => { try { return ipcRenderer.sendSync('host:measurement-build') === true; } catch (e) { return false; } })(),   // asked of the host itself
  runtimeNotice: "This app's browser engine (Electron, with Chromium) keeps its own licenses: the files LICENSE and LICENSES.chromium.html beside this program.",
  onCloseRequested: fn => { ipcRenderer.on('host:close-requested', () => { try { fn(); } catch (e) {} }); },
  closeState: s => { if (s === 'asked' || s === 'kept') ipcRenderer.send('host:close-state', s); },
});
