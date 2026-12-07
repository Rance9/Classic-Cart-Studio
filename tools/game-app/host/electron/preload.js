/* The page's only way to the host (sandboxed preload): the save store and the end of the session. Nothing here reads or writes a path the
 * page chooses outside this game's own save folder, and nothing here can load another game. Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const {contextBridge, ipcRenderer} = require('electron');
const why = e => { const m = String((e && e.message) || e || ''); const i = m.lastIndexOf('Error: '); return i >= 0 ? m.slice(i + 7) : m; };
const call = (ch, ...a) => ipcRenderer.invoke(ch, ...a).catch(e => { const x = new Error(why(e)); x.ccsWhy = why(e); throw x; });
// the edition, asked of the host itself: the Steam edition adds the account and its controllers (from the host's Steam helper)
const edition = (() => { try { return ipcRenderer.sendSync('host:edition') === 'steam' ? 'steam' : 'local'; } catch (e) { return 'local'; } })();
const on = ch => fn => { ipcRenderer.on(ch, (e, v) => { try { fn(v); } catch (x) {} }); };
const bridge = {
  edition,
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
};
if (edition === 'steam') bridge.steam = {
  account: () => call('steam:account'),     // the session's account once Steam decided (confirmed or not), then its changes:
  onAccount: on('steam:account'),           // {state: confirmed | paused | unconfirmed, why, account: {name, steamId}, loggedOn}
  onPads: on('steam:pads'),                 // each change of the controllers Steam Input reports: {seq, input, active, list: [{h, profile, bind, bits}]}
  padsNow: () => call('steam:pads-now'),    // the same, now (subscribe first, then ask; keep the higher seq)
  held: () => call('steam:held'),           // save operations waiting while the account is paused
  dropHeld: () => call('steam:drop-held'),  // the game closes while paused: what waits is not saved
  useAccount: () => call('steam:use-account'),   // the one save folder of this session: the confirmed account's ({ok, account} or {ok: false})
  useGuest: () => call('steam:use-guest'),       // or Guest's, when no account is confirmed and the person chose it
  guestOpen: () => call('steam:guest-open'),     // during account play: the Guest folder beside it, for a move into this account
  guestList: () => call('guest:list'), guestLimits: () => call('guest:limits'), guestGet: p => call('guest:get', p), guestApply: j => call('guest:apply', j),
};
contextBridge.exposeInMainWorld('ccsHost', bridge);
