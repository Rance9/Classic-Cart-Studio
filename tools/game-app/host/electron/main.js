/* The fixed-game Windows host: one window, one game, the shared game player (ccs-play.js and ccs-player.wasm, the same files the website
 * plays with). The same Windows build runs on a Windows PC and on Steam Deck through Proton.
 *   - The game package (resources/game) is checked completely by ccs-game-package.js before any window opens. A package that fails
 *     is refused with its plain reason: no window, no game, no save folder.
 *   - The page and everything it loads come from inside the app (ccs-app://); every other request is refused. Nothing here reaches a
 *     network, and there is no way to open another game: no library, no file picker, no address to load.
 *   - Saves are ordinary files in this game's own folder: %LOCALAPPDATA%\CCS\<storage key>\Local (the outside-Steam edition). One program
 *     at a time writes there: the folder is held exclusively (save-store.js holdWriter) before anything in it is read, until this ends.
 *   - Saved Progress exports and imports use one fixed folder, Documents\Classic Cart Studio\Saved Progress\<storage key>: the page names
 *     no path (no text entry, no file picker); an export is a new file there, an import reads a file listed there.
 *   - Folder boundaries (fs-boundary.js): the installed app's folder and Windows' per-user app data folder are taken as they resolve;
 *     below them no folder may be a link or junction (package, page files, save folders, Engine folder, the log). A redirect is refused
 *     without reading or changing what it leads to.
 *   - The Steam edition (app.json mode "steam"): the Steam helper (resources\steam, a separate MIT program; steam-link.js) starts with the
 *     game and ends with it. No save folder is opened until the page asks for one, once: the account Steam confirms as playing now (only
 *     that account's own %LOCALAPPDATA%\CCS\<storage key>\Steam\<SteamID64>, never Local or another account's), or, when no account is
 *     confirmed and the person chose to play as Guest, the Guest folder (%LOCALAPPDATA%\CCS\<storage key>\Guest: this Windows user's,
 *     shared by everyone using it, never covered by Steam Cloud). Steam recognizing an account later changes no save folder. If Steam stops
 *     confirming the account of account play, the game pauses and its save operations wait in memory until the same account is confirmed
 *     again. During account play the Guest folder can also be opened (held the same way) to move its progress into that account. The
 *     helper never sees a save.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const {app, BrowserWindow, protocol, session, ipcMain, dialog, Menu} = require('electron');
const path = require('path'), fs = require('fs');

const APP_DIR = __dirname, RES = path.dirname(APP_DIR), GAME_DIR = path.join(RES, 'game');
const SCHEME = 'ccs-app', PAGE_URL = `${SCHEME}://player/game.html`;
// The splash's website address is shown as text. Whether it becomes a link is not decided yet; it stays off until then, and
// when on, leaving the app still needs the player's own button press. This line is the only switch.
const SPLASH_SITE_LINK = false;
let APP_ANCHOR = null;   // the app's own folder as it resolved at start; its page folder is checked again from here for every file

const {loadPackage} = require('./package/node-io.js');
const APP_CONFIG = JSON.parse(fs.readFileSync(path.join(APP_DIR, 'app.json'), 'utf8'));   // written by the build: {schema, mode, ...}

protocol.registerSchemesAsPrivileged([{scheme: SCHEME, privileges: {standard: true, secure: true, supportFetchAPI: true, codeCache: true}}]);
app.commandLine.appendSwitch('autoplay-policy', 'no-user-gesture-required');   // a controller alone starts the game's sound (no click needed)
app.commandLine.appendSwitch('disable-features', 'SpareRendererForSitePerProcess,MediaRouter,DialMediaRouteProvider');   // nothing that looks for devices on the network
Menu.setApplicationMenu(null);

const {anchor, ownedDir} = require('./package/fs-boundary.js');
const {gameRoots, createSaveStore, holdWriter, appendLog, pageFile} = require('./save-store.js');

let PKG = null, STORE = null, WIN = null, LOG = null, WRITER = null, EXCHANGE = null, closing = false;
let STEAM = null;   // the Steam edition: {link, account, roots, error, area: null | 'account' | 'guest', guest: the Guest store during account play}
// the host's own log, only while it is a plain file in this game's Engine folder (a link there turns logging off)
// LOG: {anchor, chain} of this game's Engine folder; the chain is checked from the anchor for every line, and a link there turns logging off
const log = (...a) => { if (!LOG) return; if (!appendLog(LOG.anchor, LOG.chain, 'host-log.txt', new Date().toISOString() + ' ' + a.join(' ') + '\n')) LOG = null; };

function localAppData() {
  const v = process.env.LOCALAPPDATA;
  if (v && path.isAbsolute(v)) return v;
  return path.join(app.getPath('home'), 'AppData', 'Local');
}

function refuse(title, msg, code) {
  try { dialog.showErrorBox(title, msg); } catch (e) {}
  app.exit(code);
}

// ---- the save store the page uses (CCSPLAY.useStore): save-store.js, only for this game's own page ----
const SEG = /^[A-Za-z0-9][A-Za-z0-9._-]*$/;
function fromPage(e) { const u = e.senderFrame && e.senderFrame.url; return typeof u === 'string' && u.startsWith(`${SCHEME}://player/`); }
function storeHandlers() {
  const wrap = fn => async (e, ...a) => {
    if (!fromPage(e)) throw new Error('refused');
    try { if (!STORE) throw Object.assign(new Error('no save folder'), {ccsWhy: 'No save folder is open.'}); return await fn(...a); }
    catch (err) { log('store error', err && err.code, err && err.message); const why = err && err.ccsWhy ? err.ccsWhy : `This device could not save it (${(err && err.code) || 'error'}).`; const x = new Error(why); x.ccsWhy = why; throw x; }
  };
  ipcMain.handle('store:list', wrap(() => STORE.list()));   // names and sizes only; the page's saved-games model reads what it checked
  ipcMain.handle('store:limits', wrap(() => STORE.limits()));   // the most the store holds, so the model admits only what fits
  ipcMain.handle('store:get', wrap(p => STORE.get(p)));
  ipcMain.handle('store:apply', wrap(j => STORE.apply(j)));
  ipcMain.handle('host:quit', e => { if (!fromPage(e)) return; closing = true; log('quit from the page'); setImmediate(() => app.quit()); });
  ipcMain.on('host:measurement-build', e => { e.returnValue = fromPage(e) && APP_CONFIG.measurement === true; });   // a measurement build (never a release) may record timing
  ipcMain.on('host:edition', e => { e.returnValue = fromPage(e) ? APP_CONFIG.mode : null; });
  if (STEAM) {   // the account: what Steam decided first (the page waits for it), then each change; nothing about a save
    ipcMain.handle('steam:account', async e => { if (!fromPage(e)) throw new Error('refused'); const v = await STEAM.account.first(); return accountView(v); });
    // the controllers now (Steam Input's state, numbered): the page subscribes to the changes first, then asks for this, and keeps whichever
    // is newer, so a controller connected before the window opened is never missed
    ipcMain.handle('steam:pads-now', e => fromPage(e) ? Object.assign({actions: require('./steam-link.js').ACTIONS}, STEAM.link.pads()) : null);
    ipcMain.handle('steam:held', e => fromPage(e) && STORE && STORE.held ? STORE.held() : 0);
    ipcMain.handle('steam:drop-held', e => { if (!fromPage(e) || !STORE || !STORE.dropHeld) return 0; const n = STORE.dropHeld(); log('closing while paused: held save operations not saved', n); return n; });
    // the page's one choice of save folder: the account Steam confirms now, or Guest (asked only when no account is confirmed); never both,
    // never changed later
    ipcMain.handle('steam:use-account', e => { if (!fromPage(e)) throw new Error('refused'); return useAccount(); });
    ipcMain.handle('steam:use-guest', e => { if (!fromPage(e)) throw new Error('refused'); return useGuest(); });
    // during account play: the Guest folder beside it, for a move of its progress into this account
    ipcMain.handle('steam:guest-open', e => { if (!fromPage(e)) throw new Error('refused'); return openGuestBeside(); });
    const gwrap = fn => async (e, ...a) => {
      if (!fromPage(e)) throw new Error('refused');
      try { if (!STEAM.guest) throw Object.assign(new Error('no guest folder'), {ccsWhy: 'The guest folder is not open.'}); return await fn(...a); }
      catch (err) { log('guest store error', err && err.code, err && err.message); const why = err && err.ccsWhy ? err.ccsWhy : `This device could not read or write it (${(err && err.code) || 'error'}).`; const x = new Error(why); x.ccsWhy = why; throw x; }
    };
    ipcMain.handle('guest:list', gwrap(() => STEAM.guest.list()));
    ipcMain.handle('guest:limits', gwrap(() => STEAM.guest.limits()));
    ipcMain.handle('guest:get', gwrap(p => STEAM.guest.get(p)));
    ipcMain.handle('guest:apply', gwrap(j => STEAM.guest.apply(j)));
  }
  // Saved Progress: an export written as a new file in the exchange folder; the exchange folder's files listed; one listed file read
  ipcMain.handle('saves:export', wrap((bytes) => exportFile(bytes)));
  ipcMain.handle('saves:imports', wrap(() => importList()));
  ipcMain.handle('saves:import-read', wrap(name => importRead(name)));
}
// ---- the exchange folder for Saved Progress (Documents\Classic Cart Studio\Saved Progress\<storage key>): the Documents folder taken as
// it resolves, every folder below it real (no link); files named by this host only ----
const EXCHANGE_MAX = 256 * 1024 * 1024 + 1024 * 1024, EXCHANGE_FILES = 200;
function exchangeDir(create) { if (!EXCHANGE) throw Object.assign(new Error('no Documents'), {ccsWhy: 'This computer has no Documents folder for exported saved progress.'}); return ownedDir(EXCHANGE.anchor, EXCHANGE.chain, {create, what: 'The folder for exported saved progress'}); }
function exchangeWhere() { return path.join(EXCHANGE.anchor, ...EXCHANGE.chain); }
function exportFile(bytes) {
  const b = Buffer.from(bytes || []); if (!b.length || b.length > EXCHANGE_MAX) throw Object.assign(new Error('This export is larger than the player writes.'), {ccsWhy: 'This export is larger than the player writes.'});
  const dir = exchangeDir(true), t = new Date(), p2 = n => String(n).padStart(2, '0');
  const base = `Saved progress ${t.getFullYear()}-${p2(t.getMonth() + 1)}-${p2(t.getDate())} ${p2(t.getHours())}${p2(t.getMinutes())}${p2(t.getSeconds())}`;
  for (let k = 0; k < 100; k++) { const name = base + (k ? ` (${k + 1})` : '') + '.zip', p = path.join(dir, name);
    let fd; try { fd = fs.openSync(p, 'wx'); } catch (e) { if (e.code === 'EEXIST') continue; throw e; }
    try { let off = 0; while (off < b.length) { const n = fs.writeSync(fd, b, off, b.length - off, off); if (!(n > 0)) throw new Error('short write'); off += n; } fs.fsyncSync(fd); } catch (e) { fs.closeSync(fd); try { fs.unlinkSync(p); } catch (x) {} throw Object.assign(new Error('The export could not be written completely.'), {ccsWhy: 'The export could not be written completely.'}); }
    fs.closeSync(fd); log('exported', name, b.length); return {where: path.join(exchangeWhere(), name), name}; }
  throw Object.assign(new Error('An export file name was not free.'), {ccsWhy: 'An export file name was not free.'}); }
function importList() {
  const dir = exchangeDir(false); if (!dir) return {where: exchangeWhere(), files: []};
  const out = [];
  for (const n of fs.readdirSync(dir)) { if (!/\.zip$/i.test(n) || n.length > 120 || !SEG.test(n.replace(/[ ()]/g, '_'))) continue; const st = fs.lstatSync(path.join(dir, n)); if (!st.isFile() || st.nlink > 1 || st.size > EXCHANGE_MAX) continue; out.push({name: n, size: st.size, mtime: st.mtimeMs}); }
  out.sort((a, b) => b.mtime - a.mtime); return {where: exchangeWhere(), files: out.slice(0, EXCHANGE_FILES).map(f => ({name: f.name, size: f.size}))}; }
function importRead(name) {
  const l = importList(); if (!l.files.some(f => f.name === name)) throw Object.assign(new Error('That file is not in the folder any more.'), {ccsWhy: 'That file is not in the folder any more. Nothing was imported.'});
  const {path: p, st} = require('./package/fs-boundary.js').plainFile(exchangeDir(false), name, 'That file'); if (!st || st.size > EXCHANGE_MAX) throw Object.assign(new Error('That file cannot be read.'), {ccsWhy: 'That file cannot be read. Nothing was imported.'});
  return fs.readFileSync(p); }

// ---- what the page may load: our own page files, and the checked package from memory ----
const TYPES = {'.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.wasm': 'application/wasm', '.json': 'application/json', '.png': 'image/png', '.ccsf': 'application/octet-stream', '.txt': 'text/plain; charset=utf-8', '.ico': 'image/x-icon'};
function reply(bytes, type) { return new Response(bytes, {status: 200, headers: {'content-type': type, 'cache-control': 'no-store', 'x-content-type-options': 'nosniff'}}); }
function notFound() { return new Response('not found', {status: 404, headers: {'content-type': 'text/plain'}}); }
function serve(req) {
  let u; try { u = new URL(req.url); } catch (e) { return notFound(); }
  if (req.method !== 'GET' || u.host !== 'player') return notFound();   // one origin: the page, the player and the package
  const p = decodeURIComponent(u.pathname);
  if (p.startsWith('/game/')) {   // the checked package, from memory (never read from disk again after the check)
    const q = p.slice(5);
    if (q === '/manifest.json') return reply(Buffer.from(JSON.stringify({manifest: PKG.manifest, info: PKG.info, mode: APP_CONFIG.mode, site_link: SPLASH_SITE_LINK})), 'application/json');
    if (q === '/rom') return reply(Buffer.from(PKG.rom), 'application/octet-stream');
    if (q.startsWith('/file/')) { const rel = q.slice(6), b = PKG.files.get(rel); if (!b || rel === PKG.manifest.rom.path) return notFound(); return reply(Buffer.from(b), TYPES[path.extname(rel).toLowerCase()] || 'application/octet-stream'); }
    return notFound();
  }
  const segs = p.split('/').filter(Boolean);   // our own page and player files: real folders and plain files below the page folder
  if (!segs.length || segs.length > 4 || segs.some(s => !SEG.test(s))) return notFound();
  try {
    const f = pageFile(APP_ANCHOR, segs); if (!f) return notFound();   // the page folder checked from the app's anchor for every file
    return reply(fs.readFileSync(f), TYPES[path.extname(f).toLowerCase()] || 'application/octet-stream');
  } catch (e) { log('page file refused', p, e && e.code); return notFound(); }
}

function createWindow() {
  const g = PKG.manifest.game;
  WIN = new BrowserWindow({
    width: 1280, height: 800, minWidth: 640, minHeight: 400, backgroundColor: '#000000', show: false, title: g.title, autoHideMenuBar: true,
    webPreferences: {preload: path.join(APP_DIR, 'preload.js'), contextIsolation: true, sandbox: true, nodeIntegration: false, spellcheck: false,
      backgroundThrottling: false, webviewTag: false, navigateOnDragDrop: false, devTools: !app.isPackaged || APP_CONFIG.devtools === true},
  });
  const wc = WIN.webContents;
  wc.setWindowOpenHandler(() => ({action: 'deny'}));
  wc.on('will-navigate', (e, url) => { if (url !== PAGE_URL) e.preventDefault(); });
  wc.on('will-redirect', e => e.preventDefault());
  wc.on('render-process-gone', (e, d) => { log('page process ended', d.reason, d.exitCode); if (!closing) { try { dialog.showErrorBox(g.title, 'The game stopped unexpectedly. Its last saved progress is kept.'); } catch (x) {} app.exit(4); } });
  wc.on('console-message', (e) => { if (APP_CONFIG.log_console) log('page:', e.message); });
  WIN.once('ready-to-show', () => WIN.show());
  WIN.on('page-title-updated', e => e.preventDefault());
  // the window's close button: the game asks first, as the player's own Exit does (it saves the cartridge and closes cleanly). The page says
  // at once that the game is answering (time spent choosing is not an unanswered page) and when the person kept playing (the next X asks
  // again). Only a page that has not answered for 15 seconds is closed by a later X: an unresponsive page
  const close = {sent: 0, answered: false};
  ipcMain.on('host:close-state', (e, s) => { if (e.sender !== wc) return; if (s === 'asked') close.answered = true; else if (s === 'kept') { close.sent = 0; close.answered = false; } });
  WIN.on('close', e => {
    if (closing) return;
    e.preventDefault();
    if (close.sent && !close.answered && Date.now() - close.sent > 15000) { closing = true; log('close: the page did not answer in time'); app.quit(); return; }
    if (!close.sent) { close.sent = Date.now(); close.answered = false; }
    wc.send('host:close-requested');
  });
  WIN.loadURL(PAGE_URL);
}

async function start() {
  let pkg;
  try { pkg = await loadPackage(GAME_DIR); }
  catch (e) {
    const why = e && e.name === 'PackageError' ? e.message : 'The game package could not be read.';
    refuse('This game cannot start', why + '\n\nNothing was changed on this computer.', 3); return;
  }
  if (!pkg.manifest.distribution.modes.includes(APP_CONFIG.mode)) { refuse('This game cannot start', 'This game package is not made for this edition.\n\nNothing was changed on this computer.', 3); return; }
  if (APP_CONFIG.mode !== 'local' && APP_CONFIG.mode !== 'steam') { refuse('This game cannot start', 'This edition of the player is not finished yet.', 3); return; }
  if (app.isReady()) { refuse('This game cannot start', 'The player started in the wrong order.', 5); return; }
  PKG = pkg;
  const key = pkg.manifest.game.storage_key;
  // this game's folders below Windows' per-user app data folder (the anchor, as it resolves): CCS\<key>\Local (saves; the outside-Steam
  // edition's only area, never Steam's Guest or account folders) and CCS\<key>\Engine (the browser engine's own state, never a Cloud folder)
  // (the Steam edition: no save area yet; it is opened when Steam confirms the account, openAccount below)
  let roots, steamDir = null;
  try { APP_ANCHOR = anchor(APP_DIR, 'The app\'s folder'); if (!ownedDir(APP_ANCHOR, ['page'], {what: 'The app\'s player files'})) throw new Error('The app\'s player files are missing.');
    if (APP_CONFIG.mode === 'steam') steamDir = ownedDir(anchor(RES, 'The app\'s folder'), ['steam'], {what: 'The app\'s Steam helper folder'});   // missing: no account can be confirmed (steam-link)
    roots = gameRoots(anchor(localAppData(), 'This computer\'s app data folder'), key, APP_CONFIG.mode === 'steam' ? null : 'local'); }
  catch (e) { refuse('This game cannot start', (e && e.ccsWhy) || ((e && e.message) || 'Its folders could not be prepared.') + '\n\nNothing was read or changed there.', 3); return; }   // a boundary refusal already says so
  if (roots.saveChain) STORE = createSaveStore(roots.anchor, roots.saveChain);   // the save chain is checked from the anchor on every call
  app.setName(pkg.manifest.game.title);
  app.setPath('userData', roots.engineRoot);
  app.setPath('sessionData', roots.engineRoot);
  app.setAppUserModelId(`CCS.Game.${key}`);
  if (!app.requestSingleInstanceLock()) { app.exit(0); return; }   // this game is already open: that window is brought forward
  app.on('second-instance', () => { if (WIN) { if (WIN.isMinimized()) WIN.restore(); WIN.focus(); } });
  // one writer per save folder: held before anything in it is read, kept until this program ends (released by Windows even after a crash)
  if (roots.saveChain) {
    try { WRITER = holdWriter(roots.anchor, roots.saveChain, {who: {program: path.basename(process.execPath), edition: APP_CONFIG.mode}}); }
    catch (e) { refuse('This game cannot start', ((e && e.ccsWhy) || 'Its save folder could not be opened.') + '\n\nNothing was read or changed there.', 6); return; }
  }
  if (APP_CONFIG.mode === 'steam') startSteam(pkg, roots, steamDir);   // early: Steam's answer arrives during the splash
  try { EXCHANGE = {anchor: anchor(app.getPath('documents'), 'Your Documents folder'), chain: ['Classic Cart Studio', 'Saved Progress', key]}; } catch (e) { EXCHANGE = null; }
  await app.whenReady();
  LOG = {anchor: roots.anchor, chain: roots.engineChain};
  log('start', app.getVersion(), process.versions.electron, process.versions.chrome, 'mode', APP_CONFIG.mode, 'game', pkg.manifest.game.id, 'rom', pkg.manifest.rom.sha256);
  const ses = session.defaultSession;
  ses.webRequest.onBeforeRequest({urls: ['<all_urls>']}, (d, cb) => { const ok = d.url.startsWith(`${SCHEME}://`); if (!ok) log('refused request', d.url.slice(0, 80)); cb({cancel: !ok}); });
  ses.setPermissionRequestHandler((wc, perm, cb) => cb(perm === 'fullscreen'));
  ses.setPermissionCheckHandler((wc, perm) => perm === 'fullscreen');
  ses.on('will-download', e => e.preventDefault());
  protocol.handle(SCHEME, serve);
  storeHandlers();
  createWindow();
  app.on('window-all-closed', () => app.quit());
  app.on('will-quit', () => { if (STEAM) STEAM.link.stop(); });   // the helper ends with the game (it also ends by itself when this process does)
}

// ---- the Steam edition ----
// what the page learns of the account: its state, Steam's display name and Steam ID (the ID tells two equal names apart); never the owner
function accountView(v) {
  if (STEAM && STEAM.error && v.state === 'confirmed') return {state: 'error', why: STEAM.error, account: v.account && {name: v.account.name, steamId: v.account.steamId}};
  return {state: v.state, why: v.why, account: v.account ? {name: v.account.name, steamId: v.account.steamId} : null, loggedOn: v.loggedOn};
}
function startSteam(pkg, roots, steamDir) {
  const SL = require('./steam-link.js');
  const standin = APP_CONFIG.steam_standin === true;   // a test build only (build_game_app.py --steam-standin): the scripted stand-in, never Steam
  const exe = steamDir ? path.join(steamDir, standin ? 'ccs-steam-helper-standin.exe' : 'ccs-steam-helper.exe') : '';
  const exists = p => { if (!p) return false; try { const st = fs.lstatSync(p); return st.isFile() && st.nlink === 1; } catch (e) { return false; } };
  const link = SL.createHelperLink({exe, appId: pkg.manifest.steam.app_id, spawn: require('child_process').spawn, exists, allowStandin: standin, log});
  const account = SL.createAccount(link, {log});
  STEAM = {link, account, roots, error: null, area: null, guest: null};
  account.on(v => { if (WIN && !WIN.isDestroyed()) WIN.webContents.send('steam:account', accountView(v)); });   // recognizing an account opens no folder
  // every change, numbered (bits: bit i is actions[i]); one made before the window exists is in the snapshot the page asks for (steam:pads-now)
  link.on('pads', p => { if (WIN && !WIN.isDestroyed()) WIN.webContents.send('steam:pads', Object.assign({actions: SL.ACTIONS}, p)); });
  link.start();
}
// the confirmed account's own save folder, held by this program before anything in it is read; its operations wait while the account is paused
function useAccount() {
  if (STEAM.area) return {ok: false, why: 'A save folder is already open.'};
  const v = STEAM.account.view(); if (v.state !== 'confirmed' || !v.account) return {ok: false, state: v.state};
  try {
    const r = gameRoots(STEAM.roots.anchor, PKG.manifest.game.storage_key, {steam: v.account.steamId});
    WRITER = holdWriter(r.anchor, r.saveChain, {who: {program: path.basename(process.execPath), edition: 'steam'}});
    STORE = require('./steam-link.js').holdingStore(createSaveStore(r.anchor, r.saveChain), STEAM.account, {log});
    STEAM.area = 'account'; STEAM.steamId = v.account.steamId; log('steam account confirmed: save folder opened');
    return {ok: true, account: {name: v.account.name, steamId: v.account.steamId}};
  } catch (e) { STEAM.error = (e && e.ccsWhy) || 'Its save folder could not be opened.'; log('steam account folder refused', e && e.code); return {ok: false, why: STEAM.error}; }
}
// the Guest folder: this Windows user's, shared by everyone using it; held by this program before anything in it is read
function guestStore() {
  const r = gameRoots(STEAM.roots.anchor, PKG.manifest.game.storage_key, 'guest');
  const w = holdWriter(r.anchor, r.saveChain, {who: {program: path.basename(process.execPath), edition: 'steam-guest'}});
  return {store: createSaveStore(r.anchor, r.saveChain), writer: w};
}
function useGuest() {
  if (STEAM.area) return {ok: false, why: 'A save folder is already open.'};
  try { const g = guestStore(); STORE = g.store; WRITER = g.writer; STEAM.area = 'guest'; log('playing as guest: guest folder opened'); return {ok: true}; }
  catch (e) { log('guest folder refused', e && e.code); return {ok: false, why: (e && e.ccsWhy) || 'Its guest folder could not be opened.'}; }
}
function openGuestBeside() {
  if (STEAM.area !== 'account') return {ok: false, why: 'The guest folder is opened beside an account\'s only.'};
  if (STEAM.guest) return {ok: true};
  try { // a Windows user who never played as Guest has no Guest folder: none is made just to look
    if (!ownedDir(STEAM.roots.anchor, ['CCS', PKG.manifest.game.storage_key, 'Guest'], {what: 'This game\'s guest folder'})) return {ok: true, absent: true};
    const g = guestStore(); STEAM.guest = g.store; STEAM.guestWriter = g.writer; log('guest folder opened beside the account'); return {ok: true}; }
  catch (e) { log('guest folder refused', e && e.code); return {ok: false, why: (e && e.ccsWhy) || 'Its guest folder could not be opened.'}; }
}

// anything start() did not foresee ends the program with its reason, never as a process left running without a window
start().catch(e => { try { log('start failed', e && e.stack); } catch (x) {} refuse('This game cannot start', 'It stopped while starting (' + ((e && e.message) || 'unknown') + ').\n\nIts saves were not changed.', 7); });
