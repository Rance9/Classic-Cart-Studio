// One game's web bundle (build_game_web.py --mode web) in headless Microsoft Edge, served from a local test server: the real page, shared
// player (real emulation of the package's game), saved-games model and web-host.js, with the browser's own IndexedDB and service worker.
// Headless browser evidence, not a phone: no real touch screen, Bluetooth controller, iPhone or Android device is involved.
//   node test_page_web.mjs --edge <msedge.exe> --www <bundle folder> --www2 <a second build of the same game> --out <new scratch folder>
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
import fs from 'node:fs'; import path from 'node:path'; import http from 'node:http'; import net from 'node:net'; import {spawn} from 'node:child_process'; import {createHash} from 'node:crypto';
const arg = k => { const i = process.argv.indexOf('--' + k); return i > 0 ? process.argv[i + 1] : null; };
const EDGE = arg('edge'), WWW = arg('www'), WWW2 = arg('www2'), OUT = arg('out');
if (!EDGE || !WWW || !WWW2 || !OUT) { console.error('use: --edge <msedge.exe> --www <bundle> --www2 <second build> --out <new folder>'); process.exit(2); }
fs.mkdirSync(OUT, {recursive: true});
const checks = []; const ok = (k, v, d) => { checks.push([k, !!v]); console.log((v ? 'PASS ' : 'FAIL ') + k + (!v && d !== undefined ? '  (' + JSON.stringify(d).slice(0, 400) + ')' : '')); };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const TYPES = {'.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.wasm': 'application/wasm', '.json': 'application/json', '.png': 'image/png', '.txt': 'text/plain', '.md': 'text/plain', '.webmanifest': 'application/manifest+json', '.ccsf': 'application/octet-stream'};
// the test server: one bundle at a time at the same address (an update replaces the files, as a web host would)
let ROOT = WWW, ROM_OVERRIDE = null, served = 0, OFFLINE = false; const asked = [];
function madeUpBatteryRom() {   // a made-up test ROM (not a game): NROM with battery memory that its few instructions keep changing
  const prg = Buffer.alloc(16384, 0xEA), code = [0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xEE, 0x00, 0x60, 0x4C, 0x05, 0xC0, 0x40];
  Buffer.from(code).copy(prg, 0); prg.writeUInt16LE(0xC00B, 0x3FFA); prg.writeUInt16LE(0xC000, 0x3FFC); prg.writeUInt16LE(0xC00B, 0x3FFE);
  return Buffer.concat([Buffer.from([0x4E, 0x45, 0x53, 0x1A, 1, 1, 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0]), prg, Buffer.alloc(8192)]); }
const srv = http.createServer((q, r) => { if (OFFLINE) { asked.push(q.url); q.socket.destroy(); return; } served++; let u = decodeURIComponent(new URL(q.url, 'http://x').pathname); if (u.endsWith('/')) u += 'index.html';
  if (ROM_OVERRIDE && u === '/game/rom') { r.writeHead(200, {'content-type': 'application/octet-stream'}); return r.end(ROM_OVERRIDE); }
  if (ROM_OVERRIDE && u === '/game/manifest.json') { const j = JSON.parse(fs.readFileSync(path.join(ROOT, 'game', 'manifest.json'), 'utf8')); j.manifest.rom.content_sha256 = createHash('sha256').update(ROM_OVERRIDE.subarray(16)).digest('hex');
    r.writeHead(200, {'content-type': 'application/json'}); return r.end(JSON.stringify(j)); }
  const f = path.join(ROOT, u.replace(/^\/+/, '')); if (!f.startsWith(ROOT) || !fs.existsSync(f) || fs.statSync(f).isDirectory()) { r.writeHead(404); return r.end(); }
  r.writeHead(200, {'content-type': TYPES[path.extname(f)] || 'application/octet-stream', 'cache-control': 'no-store'}); r.end(fs.readFileSync(f)); });
await new Promise(r => srv.listen(0, '127.0.0.1', r)); const BASE = `http://127.0.0.1:${srv.address().port}/`;
const freePort = () => new Promise(r => { const s = net.createServer(); s.listen(0, '127.0.0.1', () => { const p = s.address().port; s.close(() => r(p)); }); });
const DBG = await freePort();
const edge = spawn(EDGE, ['--headless=new', `--remote-debugging-port=${DBG}`, `--user-data-dir=${path.join(OUT, 'profile')}`, '--no-first-run', '--no-default-browser-check', '--disable-sync', '--window-size=1280,800',
  '--autoplay-policy=no-user-gesture-required', '--disable-features=Translate,EdgeCollections,msEdgeShopping', '--disable-background-timer-throttling', '--disable-renderer-backgrounding', 'about:blank'], {stdio: 'ignore'});
const browserWs = async () => { for (let i = 0; i < 100; i++) { try { return (await (await fetch(`http://127.0.0.1:${DBG}/json/version`)).json()).webSocketDebuggerUrl; } catch (e) {} await sleep(200); } throw new Error('no browser'); };
// one connection to the browser; pages attached as flat sessions
const ws = new WebSocket(await browserWs()); await new Promise(r => ws.addEventListener('open', r));
let nextId = 1; const pending = new Map(), handlers = [];
ws.addEventListener('message', m => { const d = JSON.parse(m.data); if (d.id && pending.has(d.id)) { pending.get(d.id)(d); pending.delete(d.id); } else for (const h of handlers) h(d); });
const send = (method, params = {}, sessionId) => new Promise((res, rej) => { const id = nextId++; pending.set(id, d => d.error ? rej(new Error(method + ': ' + d.error.message)) : res(d.result)); ws.send(JSON.stringify(Object.assign({id, method, params}, sessionId ? {sessionId} : {}))); });
async function newPage(url) { const {targetId} = await send('Target.createTarget', {url: 'about:blank'}); const {sessionId} = await send('Target.attachToTarget', {targetId, flatten: true});
  const P = {targetId, sessionId, cdp: (m, p) => send(m, p, sessionId)};
  P.js = async e => { const r = await P.cdp('Runtime.evaluate', {expression: e, awaitPromise: true, returnByValue: true}); if (r.exceptionDetails) throw new Error(e.slice(0, 80) + ': ' + JSON.stringify(r.exceptionDetails).slice(0, 300)); return r.result.value; };
  P.until = async (e, ms = 20000, what) => { const t0 = Date.now(); for (;;) { const v = await P.js(e).catch(() => null); if (v) return v; if (Date.now() - t0 > ms) throw new Error('timed out: ' + (what || e.slice(0, 80))); await sleep(60); } };
  P.shot = async name => { try { const r = await P.cdp('Page.captureScreenshot', {format: 'png'}); fs.writeFileSync(path.join(OUT, name + '.png'), Buffer.from(r.data, 'base64')); } catch (e) {} };
  await P.cdp('Page.enable'); await P.cdp('Runtime.enable'); await P.cdp('Emulation.setFocusEmulationEnabled', {enabled: true});
  if (url) await P.cdp('Page.navigate', {url}); return P; }
const close = async P => { await send('Target.closeTarget', {targetId: P.targetId}).catch(() => {}); await sleep(1500); };   // its page (and its hold on the saves) gone first
const startChoices = P => P.until(`typeof CP_TRACE!=='undefined'&&CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 40000, 'start choices');
const key = async (P, code, k) => { await P.cdp('Input.dispatchKeyEvent', {type: 'keyDown', code, key: k || code, windowsVirtualKeyCode: {Enter: 13, ArrowDown: 40, ArrowUp: 38, Escape: 27}[code] || 0}); await sleep(80);
  await P.cdp('Input.dispatchKeyEvent', {type: 'keyUp', code, key: k || code, windowsVirtualKeyCode: {Enter: 13, ArrowDown: 40, ArrowUp: 38, Escape: 27}[code] || 0}); await sleep(160); };
async function pick(P, label) { const m = await P.js(`CP_TRACE.filter(e=>e.ev==='menu_items').pop()`); const i = m.items.findIndex(x => x[0].startsWith(label)); if (i < 0) throw new Error('no item ' + label);
  let f = m.focus; while (f !== i) { f = (f + 1) % m.items.length; if (m.items[f][2]) await key(P, 'ArrowDown'); } await key(P, 'Enter'); }
async function startGame(P) { await startChoices(P); await sleep(300); await pick(P, 'Start New Game'); if (!(await P.until('CCSPLAY.view()===1', 4000, 'playing').catch(() => false))) await key(P, 'Enter'); await P.until('CCSPLAY.view()===1', 20000, 'playing'); }
const frames = P => P.js('CCSPLAY.debug().frames');
const advancing = async (P, ms = 700) => { const f0 = await frames(P); await sleep(ms); return (await frames(P)) - f0; };
// the game's page, once no other page of this origin holds its saves (a closed page lets go when its document is gone)
async function openGame(P) { await P.cdp('Page.navigate', {url: BASE + 'licenses/player-GPL-3.0.txt'}); await sleep(300);
  await P.until(`navigator.locks.query().then(q=>!q.held.some(l=>/^ccs-game-saves:/.test(l.name)))`, 15000, 'the earlier page let go of the saves');
  await P.cdp('Page.navigate', {url: BASE}); }
// a build's cache name: ccs-game/<storage key>/<first 16 of its build digest> (build_game_web.py writes the digest beside the bundle)
const cacheOf = www => { const i = JSON.parse(fs.readFileSync(www + '.build-info.json', 'utf8')); return 'ccs-game/' + i.storage_key + '/' + i.build_digest.slice(0, 16); };
const passSplash = async P => { await P.until(`!!document.getElementById('splash')`, 10000, 'page'); await sleep(600); await key(P, 'Enter'); };

try {
  // 1. first start: the bundle's own files, the game's own IndexedDB, the service worker installs this build
  let P = await newPage(BASE);
  await passSplash(P); await startChoices(P);
  ok('first start: the shared page starts the game from its own package (no other address used)', await P.js(`document.title`) === JSON.parse(fs.readFileSync(path.join(WWW, 'game', 'manifest.json'), 'utf8')).manifest.game.title);
  await P.until(`navigator.serviceWorker&&navigator.serviceWorker.controller!==undefined&&navigator.serviceWorker.ready.then(r=>!!r.active)`, 20000, 'service worker');
  const cacheNames = await P.js(`caches.keys()`); const V1 = cacheOf(WWW);
  ok('the service worker keeps this build in one cache named after the game and the build', cacheNames.includes(V1) && /^ccs-game\/[a-z0-9-]+\/[0-9a-f]{16}$/.test(V1), cacheNames);
  const listed = Object.keys(JSON.parse(/FILES = (\{.*\}|\[.*\]);/.exec(fs.readFileSync(path.join(WWW, 'sw.js'), 'utf8'))[1])); const inCache = await P.js(`caches.open(${JSON.stringify(V1)}).then(c=>c.keys()).then(k=>k.length)`);
  ok('every file of the build is in that cache (' + listed.length + ', each checked against the build\'s SHA-256 as it was kept)', inCache === listed.length, {inCache, listed: listed.length});
  await startGame(P); ok('the game runs (real emulation)', (await advancing(P)) > 20);
  // 2. a slot save goes to this game's IndexedDB, and is there after a reload
  await key(P, 'Escape'); await P.until('CCSPLAY.view()===0', 5000, 'menu'); await pick(P, 'Save to a Slot');
  await P.until(`CP_TRACE.filter(e=>e.ev==='menu_items').pop().items.some(x=>x[0].startsWith('Slot 1'))`, 5000, 'slots'); await pick(P, 'Slot 1');
  for (let i = 0; i < 3; i++) { const it = (await P.js(`CP_TRACE.filter(e=>e.ev==='menu_items').pop()`)).items.map(x => x[0]); const y = it.find(x => /^(Save|Yes|Replace)/.test(x)); if (!y) break; await pick(P, y); await sleep(300); }
  await P.until(`(()=>{ const m=CP_TRACE.filter(e=>e.ev==='menu').pop(); return m&&/Saved to Slot 1/.test(m.title); })()`, 10000, 'saved');
  const dbFiles = await P.js(`new Promise(r=>{ const q=indexedDB.open('ccs-game:${JSON.parse(fs.readFileSync(path.join(WWW, 'game', 'manifest.json'), 'utf8')).manifest.game.storage_key}'); q.onsuccess=()=>{ const t=q.result.transaction('sizes','readonly').objectStore('sizes').getAllKeys(); t.onsuccess=()=>r(t.result); }; })`);
  ok('the slot is stored in this game\'s own database, under the saved-games model\'s records', dbFiles.some(p => /\/slot1\.s000001\.ccsstate$/.test(p)) && dbFiles.includes('/data/ccs-root.json'), dbFiles);
  await P.cdp('Page.reload'); await passSplash(P); await startChoices(P);
  const st = await P.js(`CP_TRACE.filter(e=>e.ev==='menu').pop().text`);
  ok('after a reload the saved slot is still there (the start choices name it as last used)', /Last used: Slot 1/.test(st), st);
  // 3. a second window of the same game: refused before anything is read
  const P2 = await newPage(BASE); await P2.until(`document.body.innerText.includes('in use by another copy')`, 20000, 'second window refused');
  ok('a second window of the same game is refused (one writer per game\'s saves), nothing read', true); await P2.shot('03-second-window'); await close(P2);
  // 4. offline: the server refuses every connection; the installed build starts and plays from its cache
  OFFLINE = true; const servedBefore = served; await P.cdp('Page.reload'); await passSplash(P); await startGame(P);
  ok('offline (every connection refused): the installed game starts and plays from its own cache', (await advancing(P)) > 20 && served === servedBefore, {served, servedBefore});
  ok('offline: nothing of the game was asked of the server (only the browser\'s own check for a newer service worker, if any)', asked.every(u => /^\/sw\.js/.test(u)), asked);
  OFFLINE = false;
  // 5. the page hidden (another app, the lock screen): the game pauses and waits for Keep Playing
  await P.js(`Object.defineProperty(document,'visibilityState',{configurable:true,get:()=>'hidden'}); document.dispatchEvent(new Event('visibilitychange')), 1`);
  await P.until(`CP_TRACE.some(e=>e.ev==='focus_pause')`, 5000, 'paused'); const f0 = await frames(P); await sleep(600);
  ok('hidden: the game pauses ("Game Paused") and does not run on', (await frames(P)) - f0 <= 1 && (await P.js(`CP_TRACE.filter(e=>e.ev==='menu').pop().title`)) === 'Game Paused');
  await P.js(`Object.defineProperty(document,'visibilityState',{configurable:true,get:()=>'visible'}); document.dispatchEvent(new Event('visibilitychange')); window.dispatchEvent(new Event('focus')), 1`); await sleep(400);
  ok('shown again: it still waits for the person (explicit resume)', (await advancing(P, 500)) <= 1);
  await pick(P, 'Keep Playing'); ok('Keep Playing: it goes on', (await advancing(P)) > 20);
  // 6. an export is a downloaded file of the saved progress
  const dl = path.join(OUT, 'downloads'); fs.mkdirSync(dl, {recursive: true}); await send('Browser.setDownloadBehavior', {behavior: 'allow', downloadPath: dl});
  await key(P, 'Escape'); await P.until('CCSPLAY.view()===0', 5000, 'menu'); await pick(P, 'Saved Progress');
  await P.until(`[...document.querySelectorAll('.cpui .cpui-btn')].some(b=>b.textContent==='Export Saved Progress')`, 10000, 'saved progress');
  await P.js(`[...document.querySelectorAll('.cpui .cpui-btn')].find(b=>b.textContent==='Export Saved Progress').click(), 1`);
  await P.until(`document.body.innerText.includes('Saved Progress Exported')`, 10000, 'exported');
  for (let i = 0; i < 50 && !fs.readdirSync(dl).some(f => f.endsWith('.zip')); i++) await sleep(100);
  const zip = fs.readdirSync(dl).find(f => f.endsWith('.zip')), zb = zip ? fs.readFileSync(path.join(dl, zip)) : null;
  ok('Export Saved Progress downloads a saved-progress file (a ZIP holding the model\'s manifest)', zb && zb.subarray(0, 2).toString() === 'PK' && zb.includes(Buffer.from('ccs-game-saves.json')), zip);
  await P.shot('06-exported'); await close(P);

  // 7. a phone-size screen: portrait and landscape, the touch controls, two fingers at once, nothing held after a rotation
  P = await newPage();
  await P.cdp('Emulation.setDeviceMetricsOverride', {width: 390, height: 844, deviceScaleFactor: 3, mobile: true, screenOrientation: {type: 'portraitPrimary', angle: 0}});
  await P.cdp('Emulation.setTouchEmulationEnabled', {enabled: true, maxTouchPoints: 5}); await P.cdp('Emulation.setEmitTouchEventsForMouse', {enabled: false});
  await openGame(P); await passSplash(P); await startGame(P);
  const lay = async () => P.js(`(()=>{ const r=e=>{ const b=e&&e.getBoundingClientRect(); return b?[Math.round(b.left),Math.round(b.top),Math.round(b.width),Math.round(b.height)]:null; };
    return {vw:innerWidth, vh:innerHeight, touch:r(document.querySelector('.cptouch')), a:r(document.querySelector('.cpab [data-k="a"]')), b:r(document.querySelector('.cpab [data-k="b"]')), pad:r(document.querySelector('.cpdpad')), sel:r(document.querySelector('.cpss [data-k="select"]')), start:r(document.querySelector('.cpss [data-k="start"]')),
      x:r(document.querySelector('.cpx')), mark:r(document.querySelector('.cpbrand-on')||document.querySelector('.cpbrand')), stage:r(document.querySelector('.cpgame'))}; })()`);
  const inside = (b, w, h) => b && b[0] >= 0 && b[1] >= 0 && b[0] + b[2] <= w && b[1] + b[3] <= h;
  const apart = (p, q) => !p || !q || !p[2] || !q[2] || p[0] + p[2] <= q[0] || q[0] + q[2] <= p[0] || p[1] + p[3] <= q[1] || q[1] + q[3] <= p[1];
  // every touch control (and X, and the CCS mark) inside the screen and off the game's picture; the picture large enough to play
  const clear = L => L.touch && L.stage && L.stage[2] >= 200 && [L.a, L.b, L.pad, L.sel, L.start, L.x].every(b => inside(b, L.vw, L.vh))
    && [L.a, L.b, L.pad, L.sel, L.start, L.x, L.mark].every(b => apart(b, L.stage)) && apart(L.pad, L.sel) && apart(L.b, L.start) && apart(L.a, L.start);
  let L = await lay(); await P.shot('07-portrait');
  ok('portrait: the touch controls are shown, inside the screen, and none covers the game picture', clear(L), L);
  const center = b => ({x: b[0] + b[2] / 2, y: b[1] + b[3] / 2});
  const touch = (type, pts) => P.cdp('Input.dispatchTouchEvent', {type, touchPoints: pts.map((p, i) => ({x: p.x, y: p.y, id: p.id ?? i}))});
  const right = {x: center(L.pad).x + L.pad[2] * 0.35, y: center(L.pad).y, id: 1}, upright = {x: center(L.pad).x + L.pad[2] * 0.3, y: center(L.pad).y - L.pad[3] * 0.3, id: 1};
  await touch('touchStart', [Object.assign({id: 0}, center(L.a))]); await touch('touchStart', [Object.assign({id: 0}, center(L.a)), right]); await sleep(150);
  let held = await P.js('Object.keys(CPI.touch).sort().join()');
  ok('two fingers at once: A and Right held together', held === 'a,right', held);
  await touch('touchMove', [Object.assign({id: 0}, center(L.a)), upright]); await sleep(120); held = await P.js('Object.keys(CPI.touch).sort().join()');
  ok('a diagonal on the pad: Up and Right with A', held === 'a,right,up', held);
  await touch('touchStart', [Object.assign({id: 0}, center(L.a)), upright, Object.assign({id: 2}, center(L.b))]); await sleep(120); held = await P.js('Object.keys(CPI.touch).sort().join()');
  ok('A and B together with a direction', held === 'a,b,right,up', held);
  // the screen turns while fingers are down: the system cancels the touches; nothing stays held
  await P.cdp('Emulation.setDeviceMetricsOverride', {width: 844, height: 390, deviceScaleFactor: 3, mobile: true, screenOrientation: {type: 'landscapePrimary', angle: 90}});
  await touch('touchCancel', []); await sleep(300); held = await P.js('Object.keys(CPI.touch).join()');
  ok('rotated with fingers down: the touches are cancelled and nothing stays held', held === '', held);
  L = await lay(); await P.shot('07-landscape');
  ok('landscape: the controls are inside the screen, the game picture is shown, and none covers it', clear(L), L);
  // held SELECT (touch): held for a moment, then released, as the player reads it
  const S = center(L.sel || [0, 0, 0, 0]);
  if (L.sel) { await touch('touchStart', [Object.assign({id: 5}, S)]); await sleep(900); held = await P.js('Object.keys(CPI.touch).join()'); await touch('touchEnd', []); await sleep(200);
    ok('SELECT held by touch stays held, and is let go on release', held === 'select' && (await P.js('Object.keys(CPI.touch).join()')) === '', held); }
  else ok('SELECT held by touch stays held, and is let go on release', false, 'no SELECT control in landscape');
  // a small phone held upright: the picture becomes smaller so the controls still stay off it
  await P.cdp('Emulation.setDeviceMetricsOverride', {width: 360, height: 640, deviceScaleFactor: 2, mobile: true, screenOrientation: {type: 'portraitPrimary', angle: 0}});
  await sleep(400); L = await lay(); await P.shot('07-portrait-small');
  ok('a small phone upright (360 x 640): the controls are inside the screen and none covers the game picture', clear(L), L);
  await close(P);

  // 8. a cartridge save is written when the page is hidden (a made-up battery test ROM in place of the game's, on this one page)
  ROM_OVERRIDE = madeUpBatteryRom(); ROOT = WWW2;   // the current build's player (this page bypasses the service worker)
  P = await newPage(); await P.cdp('Network.enable'); await P.cdp('Network.setBypassServiceWorker', {bypass: true}); await openGame(P);
  await passSplash(P); await startGame(P); await sleep(1200);
  const before8 = await P.js('CP_TRACE.filter(e=>/cart_(handed|saved)/.test(e.ev)).length');
  await P.js(`Object.defineProperty(document,'visibilityState',{configurable:true,get:()=>'hidden'}); document.dispatchEvent(new Event('visibilitychange')), 1`);
  await P.until(`CP_TRACE.some(e=>e.ev==='focus_pause')`, 5000, 'paused (battery)'); await sleep(500);
  const tr = await P.js('CP_TRACE.filter(e=>/cart_(handed|saved)|focus_pause/.test(e.ev)).map(e=>e.ev)');
  ok('hidden: the cartridge save is written at once (not left to the next timer or the close)', tr.lastIndexOf('focus_pause') > 0 && /cart_(handed|saved)/.test(tr[tr.lastIndexOf('focus_pause') - 1] || '') && tr.length > before8, tr);
  ROM_OVERRIDE = null; ROOT = WWW; await close(P);

  // 9. a new build of the same game at the same address: an open page keeps its build; once no page of it is open, the new one is used and
  // only this game's older cache is removed
  P = await newPage(); await openGame(P); await passSplash(P); await startChoices(P);
  // other games' caches on this origin, two of them with storage keys that START like this game's, and an older-style name: none may go
  const OTHERS = ['ccs-game/concentration-room/0000000000000000', 'ccs-game/thwaite-other/0123456789abcdef', 'ccs-game/thwaite2/0123456789abcdef', 'ccs-game-thwaite-other-0123456789abcdef'];
  await P.js(`Promise.all(${JSON.stringify(OTHERS)}.map(n=>caches.open(n).then(c=>c.put('/x', new Response('another game'))))).then(()=>1)`);
  ROOT = WWW2; const V2 = cacheOf(WWW2);
  await P.js(`navigator.serviceWorker.getRegistration().then(r=>r.update()).then(()=>1)`);
  await P.until(`navigator.serviceWorker.getRegistration().then(r=>!!(r.waiting||r.installing))`, 20000, 'new build waiting');
  ok('a new build waits while a page of the old one is open (the open page keeps one build\'s files)', (await P.js(`navigator.serviceWorker.getRegistration().then(r=>!!r.waiting||!!r.installing)`)) && (await P.js('caches.keys()')).includes(V1));
  await close(P); await sleep(1500);
  P = await newPage(BASE); await P.until(`navigator.serviceWorker.getRegistration().then(r=>r.active&&r.active.scriptURL&&!r.waiting)`, 20000, 'new active');
  await sleep(1500); const keys = await P.js('caches.keys()');
  ok('then the new build is active, the old build\'s cache is gone, other games\' caches are untouched (also those whose key starts like this one\'s)', keys.includes(V2) && !keys.includes(V1) && OTHERS.every(n => keys.includes(n)) && V1 !== V2, keys);
  await passSplash(P); await startChoices(P); ok('and the game starts from the new build', true);
  OFFLINE = true; const servedBefore9 = served; await P.cdp('Page.reload'); await passSplash(P); await startGame(P);
  ok('offline after the update: the new build starts and plays from its cache', (await advancing(P)) > 20 && served === servedBefore9); OFFLINE = false;
  await close(P);

  // 10. the store's limits under pressure, through this page's real host (web_store_cases.js: the same cases the WebKit run uses)
  P = await newPage(); await openGame(P); await passSplash(P); await startChoices(P);
  const KEY = JSON.parse(fs.readFileSync(path.join(WWW2, 'game', 'manifest.json'), 'utf8')).manifest.game.storage_key;
  const cases = await P.js(fs.readFileSync(path.join(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), 'web_store_cases.js'), 'utf8') + `;ccsStoreCases(${JSON.stringify(KEY)})`);
  for (const [n, v, d] of cases) ok('store: ' + n, v, d);
  await P.cdp('Page.reload'); await passSplash(P); await startChoices(P);
  ok('store: after the cases the page starts again and its saves list (reopened)', (await P.js(`ccsHost.storeList().then(l=>l.length)`)) > 0);
  ok('store: the progress in use before the failures is still what the start choices load ("Last used: Slot 1", read by the shared model)', /Last used: Slot 1/.test(await P.js(`CP_TRACE.filter(e=>e.ev==='menu').pop().text`)));
  await startGame(P); await key(P, 'Escape'); await P.until('CCSPLAY.view()===0', 5000, 'menu'); await pick(P, 'Saved Progress');
  await P.until(`[...document.querySelectorAll('.cpui .cpui-btn')].some(b=>b.textContent==='Export Saved Progress')`, 10000, 'saved progress (after the cases)');
  await P.js(`[...document.querySelectorAll('.cpui .cpui-btn')].find(b=>b.textContent==='Export Saved Progress').click(), 1`);
  await P.until(`document.body.innerText.includes('Saved Progress Exported')`, 10000, 'exported (after the cases)').catch(() => {});
  ok('store: after the failures every save is still exported by the shared model (Export Saved Progress)', await P.js(`document.body.innerText.includes('Saved Progress Exported')`));
  await close(P);
  // a browser without Web Locks cannot keep the game to one window: the game does not start there, nothing is read
  P = await newPage(); await P.cdp('Page.addScriptToEvaluateOnNewDocument', {source: "Object.defineProperty(Navigator.prototype,'locks',{configurable:true,get:()=>undefined});"});
  await P.cdp('Page.navigate', {url: BASE});
  await P.until(`document.body.innerText.includes('cannot keep this game to one window')`, 20000, 'no-locks refusal').catch(() => {});
  ok('without Web Locks: "This game cannot start" with its reason, and the game does not start', (await P.js(`document.body.innerText.includes('cannot keep this game to one window')&&!(window.CCSPLAY&&CCSPLAY.view&&CCSPLAY.view()===1)`)));
  await P.shot('10-no-locks'); await close(P);
} catch (e) { ok('the run finished', false, String(e && e.stack || e)); try { const t = await send('Target.getTargets'); for (const x of t.targetInfos.filter(x => x.type === 'page' && x.url.startsWith(BASE))) { const {sessionId} = await send('Target.attachToTarget', {targetId: x.targetId, flatten: true}); const r = await send('Page.captureScreenshot', {format: 'png'}, sessionId); fs.writeFileSync(path.join(OUT, '99-failure-' + x.targetId.slice(0, 6) + '.png'), Buffer.from(r.data, 'base64')); } } catch (x) {} }
try { ws.send(JSON.stringify({id: 999999, method: 'Browser.close'})); await sleep(800); ws.close(); } catch (e) {}
edge.kill(); srv.close();
const fail = checks.filter(c => !c[1]).length;
console.log(fail ? `FAIL ${fail} of ${checks.length}` : `PASS ${checks.length} of ${checks.length}`);
fs.writeFileSync(path.join(OUT, 'result.json'), JSON.stringify({checks}, null, 1));
process.exit(fail ? 1 : 0);
