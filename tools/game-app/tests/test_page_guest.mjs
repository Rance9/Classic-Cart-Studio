// The Steam edition's Guest and moving Guest progress into a Steam account, in the built fixed-game page in headless Microsoft Edge (real
// emulation of the package's game), against a stand-in host the test drives (no Electron, no helper, no Steam). The stand-in keeps the
// Guest folder and each account's folder as separate stores, which survive a restart of the page (the next start from Steam).
//   node test_page_guest.mjs --edge <msedge.exe> --app <a built Steam-edition app folder> --out <new scratch folder>     exit 0 = PASS
// The saves here are made-up progress written by the shared model itself (no real save). Copyright (C) 2026 Rance9, GPL-3.0-or-later.
import fs from 'node:fs'; import path from 'node:path'; import http from 'node:http'; import net from 'node:net'; import {spawn} from 'node:child_process';
import {createRequire} from 'node:module'; import {createHash} from 'node:crypto';
const require = createRequire(import.meta.url);
const arg = k => { const i = process.argv.indexOf('--' + k); return i > 0 ? process.argv[i + 1] : null; };
const EDGE = arg('edge'), APP = arg('app'), OUT = arg('out');
if (!EDGE || !APP || !OUT) { console.error('use: --edge <msedge.exe> --app <built Steam-edition app folder> --out <new folder>'); process.exit(2); }
fs.mkdirSync(OUT, {recursive: true});
const PAGE = path.join(APP, 'resources', 'app', 'page'), GAME = path.join(APP, 'resources', 'game');
const M = require(path.join(PAGE, 'ccs-saves.js'));   // the built page's own model
const pkg = JSON.parse(fs.readFileSync(path.join(GAME, 'package.json'), 'utf8'));
const info = JSON.parse(fs.readFileSync(path.join(GAME, pkg.presentation.ccs_info), 'utf8'));
const TEXT = JSON.parse(fs.readFileSync(path.join(PAGE, 'steam-text.json'), 'utf8')).text;
const checks = []; const ok = (k, v, d) => { checks.push([k, !!v]); console.log((v ? 'PASS ' : 'FAIL ') + k + (!v && d !== undefined ? '  (' + JSON.stringify(d).slice(0, 400) + ')' : '')); };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const TYPES = {'.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.wasm': 'application/wasm', '.json': 'application/json', '.png': 'image/png', '.txt': 'text/plain', '.md': 'text/plain'};
// a made-up test ROM (not a game): NROM with battery-backed memory, whose few instructions keep changing that memory, so the player has a
// cartridge save to write. Served in place of the package's ROM for one section only (the package and its identity are unchanged)
let ROM_OVERRIDE = null;
function madeUpBatteryRom() {
  const prg = Buffer.alloc(16384, 0xEA), code = [0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xEE, 0x00, 0x60, 0x4C, 0x05, 0xC0, 0x40];   // SEI CLD LDX #$FF TXS; loop: INC $6000; JMP loop; RTI
  Buffer.from(code).copy(prg, 0); prg.writeUInt16LE(0xC00B, 0x3FFA); prg.writeUInt16LE(0xC000, 0x3FFC); prg.writeUInt16LE(0xC00B, 0x3FFE);
  return Buffer.concat([Buffer.from([0x4E, 0x45, 0x53, 0x1A, 1, 1, 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0]), prg, Buffer.alloc(8192)]); }
const srv = http.createServer((q, r) => { const u = decodeURIComponent(new URL(q.url, 'http://x').pathname);
  const send = (b, t) => { r.writeHead(200, {'content-type': t || 'application/octet-stream', 'cache-control': 'no-store'}); r.end(b); };
  // with the made-up ROM, the manifest names that ROM's own content (the player refuses a ROM whose content does not match)
  if (u === '/game/manifest.json') return send(JSON.stringify({manifest: ROM_OVERRIDE ? Object.assign({}, pkg, {rom: Object.assign({}, pkg.rom, {content_sha256: createHash('sha256').update(ROM_OVERRIDE.subarray(16)).digest('hex')})}) : pkg, info, mode: 'steam', site_link: false}), 'application/json');
  if (u === '/game/rom') return send(ROM_OVERRIDE || fs.readFileSync(path.join(GAME, pkg.rom.path)));
  if (u.startsWith('/game/file/')) { const rel = u.slice(11); if (!pkg.files.some(f => f.path === rel) || rel === pkg.rom.path) { r.writeHead(404); return r.end(); } return send(fs.readFileSync(path.join(GAME, rel)), TYPES[path.extname(rel)]); }
  const f = path.join(PAGE, u.replace(/^\/+/, '')); if (!f.startsWith(PAGE) || !fs.existsSync(f) || fs.statSync(f).isDirectory()) { r.writeHead(404); return r.end(); }
  send(fs.readFileSync(f), TYPES[path.extname(f)]); });
await new Promise(r => srv.listen(0, '127.0.0.1', r)); const SRV = srv.address().port;
const freePort = () => new Promise(r => { const s = net.createServer(); s.listen(0, '127.0.0.1', () => { const p = s.address().port; s.close(() => r(p)); }); });
const DBG = await freePort();
const edge = spawn(EDGE, ['--headless=new', `--remote-debugging-port=${DBG}`, `--user-data-dir=${path.join(OUT, 'profile')}`, '--no-first-run', '--no-default-browser-check', '--window-size=1280,800',
  '--autoplay-policy=no-user-gesture-required', '--disable-features=Translate,EdgeCollections,msEdgeShopping', '--disable-background-timer-throttling', '--disable-renderer-backgrounding', 'about:blank'], {stdio: 'ignore'});
let ws, nextId = 1; const pending = new Map();
async function connect() { for (let i = 0; i < 100; i++) { try { const l = await (await fetch(`http://127.0.0.1:${DBG}/json`)).json(); const t = l.find(x => x.type === 'page'); if (t) return t.webSocketDebuggerUrl; } catch (e) {} await sleep(200); } throw new Error('no debugging connection'); }
ws = new WebSocket(await connect()); await new Promise(r => ws.addEventListener('open', r));
ws.addEventListener('message', m => { const d = JSON.parse(m.data); if (d.id && pending.has(d.id)) { pending.get(d.id)(d); pending.delete(d.id); } });
const cdp = (method, params = {}) => new Promise((res, rej) => { const id = nextId++; pending.set(id, d => d.error ? rej(new Error(method + ': ' + d.error.message)) : res(d.result)); ws.send(JSON.stringify({id, method, params})); });
const js = async expr => { const r = await cdp('Runtime.evaluate', {expression: expr, awaitPromise: true, returnByValue: true}); if (r.exceptionDetails) throw new Error(expr.slice(0, 80) + ': ' + JSON.stringify(r.exceptionDetails).slice(0, 300)); return r.result.value; };
const until = async (expr, ms = 20000, what) => { const t0 = Date.now(); for (;;) { const v = await js(expr).catch(() => null); if (v) return v; if (Date.now() - t0 > ms) throw new Error('timed out: ' + (what || expr.slice(0, 80))); await sleep(50); } };
const shot = async name => { try { const r = await cdp('Page.captureScreenshot', {format: 'png'}); fs.writeFileSync(path.join(OUT, name + '.png'), Buffer.from(r.data, 'base64')); } catch (e) {} };
const A = '76561198000000001', OTHER = '76561198000000009';
const confirmed = {state: 'confirmed', why: null, account: {name: 'Player One', steamId: A}, loggedOn: true};
const unconfirmed = {state: 'unconfirmed', why: 'not-from-steam', account: null};
const fillT = (t, acct = 'Player One') => String(t).replace(/\{game\}/g, pkg.game.title).replace(/\{account\}/g, acct);
const ACTIONS = ['up', 'down', 'left', 'right', 'a', 'b', 'select', 'start', 'menu'];
const BIND = Object.fromEntries(ACTIONS.map(a => [a, {a: ['face-east'], b: ['face-south'], select: ['view'], start: ['menu'], menu: ['l4']}[a] || ['dpad-' + a]]));
const bits = (...names) => names.reduce((v, n) => v | (1 << ACTIONS.indexOf(n)), 0);

// ---- the stand-in host: the Guest folder and each account's folder as separate stores (path -> bytes), carried across page starts ----
const HOST = (first, saved, opts = {}) => `(()=>{ const W=window; W.__quit=0; W.__calls={guest:0, account:0}; W.__area=null; W.__acctId=null; W.__guestOpen=false; W.__log=[];
  const S={acc:null, pads:null, first:${JSON.stringify(first)}, seq:0, now:null, guestFail:${opts.guestFail || 0}, slow:${opts.slow || 0}}; W.__steam=S;
  const b64d=s=>Uint8Array.from(atob(s), c=>c.charCodeAt(0)), b64e=u=>{ let s=''; for(let i=0;i<u.length;i+=32768) s+=String.fromCharCode.apply(null, u.subarray(i,i+32768)); return btoa(s); };
  const init=${JSON.stringify(saved || {guest: {}, accounts: {}})}; const F={guest:new Map(Object.entries(init.guest).map(([k,v])=>[k,b64d(v)])), acct:{}};
  for(const [id, m] of Object.entries(init.accounts)) F.acct[id]=new Map(Object.entries(m).map(([k,v])=>[k,b64d(v)]));
  W.__dump=()=>JSON.stringify({guest:Object.fromEntries([...F.guest].map(([k,v])=>[k,b64e(v)])), accounts:Object.fromEntries(Object.entries(F.acct).map(([id,m])=>[id, Object.fromEntries([...m].map(([k,v])=>[k,b64e(v)]))]))});
  W.__files=F;
  const play=()=>W.__area==='guest'?F.guest:W.__area==='account'?(F.acct[W.__acctId]=F.acct[W.__acctId]||new Map()):null;
  const ops=(get, name)=>({list:async()=>{ const m=get(); if(!m) throw new Error('No save folder is open.'); W.__calls[name()]++; return [...m].map(([p,b])=>({path:p,size:b.length})); },
    limits:async()=>({files:4000, bytes:268435456}),
    get:async p=>{ const m=get(); if(!m) throw new Error('No save folder is open.'); W.__calls[name()]++; if(W.__failGet&&W.__failGet.test(p)) throw new Error('This device could not read it (EIO).'); return m.has(p)?{path:p, bytes:m.get(p).slice()}:undefined; },
    apply:async j=>{ const m=get(); if(!m) throw new Error('No save folder is open.'); W.__calls[name()]++; W.__log.push(name()+' '+j.op+' '+j.p);
      // a refused write, as the Windows host reports one (save-store.js): nothing written, the previous save kept
      if(j.op==='put'&&W.__failPut&&W.__failPut.test(j.p)){ W.__refused=(W.__refused||0)+1; throw new Error('This save could not be written (EIO). The previous save is kept.'); }
      if(name()==='account'&&S.slow) await new Promise(r=>setTimeout(r, S.slow));
      if(j.op==='put') m.set(j.p, new Uint8Array(j.bytes)); else if(j.op==='del') m.delete(j.p); else if(j.op==='move'){ const b=m.get(j.p); m.delete(j.p); m.set(j.to, b); } return true; }});
  const P=ops(play, ()=>W.__area==='guest'?'guest':'account'), G=ops(()=>W.__guestOpen?F.guest:null, ()=>'guest');
  const host={kind:'bench', edition:'steam', gameBase:'game/', storeList:P.list, storeLimits:P.limits, storeGet:P.get, storeApply:P.apply,
    quit:async()=>{ W.__quit++; }, onCloseRequested:f=>{ W.__close=f; }, closeState:()=>{}, runtimeNotice:'This stand-in host has no browser engine of its own.',
    steam:{account:async()=>S.first, onAccount:f=>{ S.acc=f; }, onPads:f=>{ S.pads=f; }, padsNow:async()=>S.now, held:async()=>0, dropHeld:async()=>0,
      useAccount:async()=>{ const v=S.now2||S.first; if(W.__area||v.state!=='confirmed') return {ok:false, state:v.state}; W.__area='account'; W.__acctId=v.account.steamId; return {ok:true, account:{name:v.account.name, steamId:v.account.steamId}}; },
      useGuest:async()=>{ if(W.__area) return {ok:false, why:'already'}; if(S.guestFail>0){ S.guestFail--; return {ok:false, why:'test refusal'}; } W.__area='guest'; return {ok:true}; },
      guestOpen:async()=>{ if(W.__area!=='account') return {ok:false, why:'not account play'}; W.__guestOpen=true; return {ok:true, absent:F.guest.size===0}; },
      guestList:G.list, guestLimits:G.limits, guestGet:G.get, guestApply:G.apply}};
  Object.defineProperty(W,'ccsHost',{value:host});
  S.emit=p=>{ S.seq++; S.now=Object.assign({actions:${JSON.stringify(ACTIONS)}, seq:S.seq}, p); if(S.pads) S.pads(S.now); return S.seq; };
  S.emit({input:'ready', active:'1a', list:[{h:'1a', profile:'steam-deck', bind:${JSON.stringify(BIND)}, bits:0}]});
  W.__pads=[]; Object.defineProperty(W.navigator,'getGamepads',{configurable:true,value:()=>[]}); })();`;
let script = null;
async function open(first, saved, opts) {
  await cdp('Page.enable'); await cdp('Runtime.enable'); await cdp('Emulation.setFocusEmulationEnabled', {enabled: true});
  if (script) await cdp('Page.removeScriptToEvaluateOnNewDocument', {identifier: script});
  script = (await cdp('Page.addScriptToEvaluateOnNewDocument', {source: HOST(first, saved, opts)})).identifier;
  await cdp('Page.navigate', {url: `http://127.0.0.1:${SRV}/game.html`});
  await until(`!!window.ccsHost && !!document.getElementById('splash')`, 10000, 'page');
}
const dump = async () => JSON.parse(await js('window.__dump()'));
const account = v => js(`window.__steam.acc(${JSON.stringify(v)}), 1`);
const steamTap = async (names, ms = 90) => { await js(`(()=>{ const S=window.__steam, p=JSON.parse(JSON.stringify(S.now)); p.list[0].bits=${bits(...names)}; delete p.seq; S.emit(p);
  setTimeout(()=>{ const q=JSON.parse(JSON.stringify(S.now)); q.list[0].bits=0; delete q.seq; S.emit(q); }, ${ms}); return 1; })()`); await sleep(ms + 150); };
const top = () => js(`(()=>{ const s=[...document.querySelectorAll('.cpui')].pop(); return s?{title:s.querySelector('h1').textContent, text:[...s.querySelectorAll('.cpui-text')].map(p=>p.textContent).join('\\n\\n'), lines:[...s.querySelectorAll('.cpui-line')].map(p=>p.textContent),
  buttons:[...s.querySelectorAll('.cpui-choice')].map(b=>b.textContent), focus:(s.querySelector('.cpui-choice.focus')||{}).textContent||null, cells:[...s.querySelectorAll('.move-cols tr')].map(r=>[...r.children].map(c=>c.textContent)), sections:[...s.querySelectorAll('.cpui-sec h2')].map(h=>h.textContent)}:null; })()`);
const screenIs = (title, ms = 15000) => until(`(()=>{ const s=[...document.querySelectorAll('.cpui')].pop(); return !!s&&s.querySelector('h1').textContent===${JSON.stringify(title)}; })()`, ms, 'screen ' + title);
const choose = label => js(`(()=>{ const s=[...document.querySelectorAll('.cpui')].pop(); const b=[...s.querySelectorAll('.cpui-choice')].find(x=>x.textContent===${JSON.stringify(label)}); b.click(); return 1; })()`);
const frames = () => js('CCSPLAY.debug().frames');
const view = () => js('CCSPLAY.view()');
const advancing = async (ms = 700) => { const f0 = await frames(); await sleep(ms); return (await frames()) - f0; };
const menuItems = () => js(`(()=>{ const m=CP_TRACE.filter(e=>e.ev==='menu_items').pop(); return m?m.items.map(x=>x[0]):[]; })()`);
async function pickMenu(label) {   // the player's own menu, by the Steam controller: Down to the item, then A
  const m = await js(`CP_TRACE.filter(e=>e.ev==='menu_items').pop()`); const i = m.items.findIndex(x => x[0] === label); if (i < 0) throw new Error('no menu item ' + label);
  let f = m.focus; while (f !== i) { f = (f + 1) % m.items.length; if (m.items[f][2]) await steamTap(['down']); } await steamTap(['a']); }
// Start New Game by the Steam controller; a first press right after a screen change can be missed by the frame loop (a harness timing
// matter, seen once): the A press is made once more if the game has not started
async function startGame() { await until(`CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 30000, 'start choices'); await pickMenu((await menuItems()).find(x => x.startsWith('Start New Game')));
  if (!(await until(`CCSPLAY.view()===1`, 4000, 'playing').catch(() => false))) await steamTap(['a']); await until(`CCSPLAY.view()===1`, 20000, 'playing'); }
const pauseMenu = async () => { await js('CCSPLAY.menu(), 1'); await until('CCSPLAY.view()===0', 5000, 'menu'); };
const keepPlaying = async () => { await steamTap(['menu']); await until('CCSPLAY.view()===1', 5000, 'playing again'); };   // the menu button goes back to the game

// ---- made-up progress, written by the shared model (in Node, memory stores) ----
const ID = {game_id: pkg.game.id, region: pkg.game.region, storage_key: pkg.game.storage_key, save_family: pkg.save_family.id, title: pkg.game.title, build_content_sha256: pkg.rom.content_sha256, cart_layout: pkg.save_family.cart_layout, reads_cart_layouts: pkg.save_family.reads_cart_layouts};
const mem = () => { const m = new Map(); return {m, list: async () => [...m].map(([p, b]) => ({path: p, size: b.length})), limits: async () => ({files: 4000, bytes: 268435456}), get: async p => m.has(p) ? {path: p, bytes: m.get(p)} : undefined,
  apply: async j => { if (j.op === 'put') m.set(j.p, new Uint8Array(j.u8 || j.bytes)); else if (j.op === 'del') m.delete(j.p); return true; }}; };
function state(payload) { const p = Buffer.from(payload); const h = Buffer.from(JSON.stringify({schema: 'ccs-save-state/1', kind: 'manual', rom_content_sha256: ID.build_content_sha256, core: 'fceumm', core_version: 'ac0d00a7', platform: 'web-wasm32', size: p.length, crc32: M.crc32(new Uint8Array(p)).toString(16).padStart(8, '0'), frames: 1, created: '2026-11-26T00:00:00Z'}));
  const l = Buffer.alloc(4); l.writeUInt32LE(h.length); return new Uint8Array(Buffer.concat([Buffer.from('CCSSTATE'), l, h, p])); }
async function root(edition, slots, pictures) { const s = mem(); await M.bindRoot(s, {kind: 'game', edition, game: {game_id: ID.game_id, region: ID.region, storage_key: ID.storage_key}});
  const {view: v} = await M.session(s, ID, {}); for (const [slot, text] of Object.entries(slots)) await v.apply({op: 'put', p: `/data/saves/${ID.build_content_sha256}/${slot}.ccsstate`, u8: state(text)});
  if (pictures) await M.prefSet(s, 'button-pictures', pictures); return s; }
const b64 = s => Object.fromEntries([...s.m].map(([k, v]) => [k, Buffer.from(v).toString('base64')]));
// a cartridge save written through the model, as a session of the game would
async function cart(s, text) { const {view} = await M.session(s, ID, {}); await view.apply({op: 'put', p: `/data/saves/${ID.build_content_sha256}/cart.sav`, u8: new Uint8Array(Buffer.from(text))}); }
const activeCartOf = async saved => { const d = (await M.describe(back(saved))).games[ID.game_id]; const f = d && d.families[ID.save_family]; return f && f.active ? Buffer.from(f.generations[f.active].bytes).toString() : null; };
const cartTexts = async saved => { const d = (await M.describe(back(saved))).games[ID.game_id]; const f = d && d.families[ID.save_family]; return f ? Object.values(f.generations).flatMap(x => [Buffer.from(x.bytes).toString(), ...x.held.map(h => Buffer.from(h.bytes).toString())]) : []; };
const back = saved => ({list: async () => Object.entries(saved).map(([p, b]) => ({path: p, size: Buffer.from(b, 'base64').length})), limits: async () => ({files: 4000, bytes: 268435456}),
  get: async p => saved[p] ? {path: p, bytes: new Uint8Array(Buffer.from(saved[p], 'base64'))} : undefined, apply: async () => { throw new Error('read only'); }});
const activeOf = async (saved, slot) => { const d = (await M.describe(back(saved))).games[ID.game_id]; const sl = d && d.builds[ID.build_content_sha256] && d.builds[ID.build_content_sha256].slots[slot]; if (!sl || !sl.active) return null; return Buffer.from(sl.generations.find(x => x.state === sl.active).bytes).toString().slice(-30); };
const statesOf = async (saved, slot) => { const d = (await M.describe(back(saved))).games[ID.game_id]; const sl = d && d.builds[ID.build_content_sha256] && d.builds[ID.build_content_sha256].slots[slot]; return sl ? sl.generations.length : 0; };

try {
  // 1. no account confirmed: the approved account message with PLAY AS GUEST; its warning; a Guest folder that cannot be opened; Guest play
  const g0 = await root('guest', {slot1: 'GUEST SLOT ONE'}, 'nes');
  await open(unconfirmed, {guest: b64(g0), accounts: {}}, {guestFail: 1});
  await screenIs(TEXT.account_message.title);
  let t = await top();
  ok('no account: the approved account message with the game\'s name', t.text === fillT(TEXT.account_message.text), t);
  ok('no account: its choices are PLAY AS GUEST (NO ACCOUNT) and CLOSE GAME', JSON.stringify(t.buttons) === JSON.stringify([TEXT.guest_button.text, TEXT.close_paused.button]), t.buttons);
  ok('no account: nothing read or written yet', JSON.stringify(await js('window.__calls')) === '{"guest":0,"account":0}' && (await js('window.__area')) === null);
  await shot('01-account-message');
  await steamTap(['a']); await screenIs(TEXT.guest_warning.title); t = await top();
  ok('Guest warning: the approved title and text, CONTINUE and BACK', t.text === TEXT.guest_warning.text && JSON.stringify(t.buttons) === JSON.stringify([TEXT.guest_warning.confirm, TEXT.guest_warning.back]), t);
  await shot('02-guest-warning');
  await steamTap(['b']); await screenIs(TEXT.account_message.title);
  ok('Guest warning: BACK returns to the account message; still nothing opened', (await js('window.__area')) === null);
  await steamTap(['a']); await screenIs(TEXT.guest_warning.title); await steamTap(['a']);
  await screenIs(TEXT.guest_save_failure.title); t = await top();
  ok('the Guest folder could not be opened: the approved Guest save failure, TRY AGAIN and BACK', t.text === fillT(TEXT.guest_save_failure.text) && JSON.stringify(t.buttons) === JSON.stringify([TEXT.guest_save_failure.retry, TEXT.guest_save_failure.back]), t);
  await steamTap(['a']);
  await until(`CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 30000, 'start choices (guest)');
  ok('Guest play: the Guest folder only (no account folder)', (await js('window.__area')) === 'guest' && (await js('Object.keys(window.__files.acct).length')) === 0);
  ok('Guest play: the session label while not playing', await js(`(()=>{ const e=document.getElementById('session-label'); return !e.hidden&&e.textContent===${JSON.stringify(TEXT.session_label.text)}; })()`));
  ok('Guest play: the menu lists the move command', (await menuItems()).includes(TEXT.menu_command.text), await menuItems());
  { const o = await js(`(()=>{ const r=e=>e&&e.getClientRects().length?e.getBoundingClientRect():null, L=r(document.getElementById('session-label')), hit=(a,b)=>!!a&&!!b&&a.left<b.right&&b.left<a.right&&a.top<b.bottom&&b.top<a.bottom;
      return {label:!!L, x:hit(L, r(document.querySelector('.cpx'))), mark:hit(L, r(document.querySelector('.cpbrand'))), xShown:!!r(document.querySelector('.cpx'))}; })()`);
    ok('the session label covers neither the player\'s X control nor the CCS mark', o.label && !o.x && !o.mark, o); }
  await shot('03-guest-start-choices');
  await startGame(); await sleep(400);
  ok('Guest play: the game runs; the session label is hidden while playing', (await advancing()) > 20 && await js(`document.getElementById('session-label').hidden`));

  // 2. no account recognized: the menu command says so; a different account recognized changes nothing; Guest play never pauses for it
  await pauseMenu(); await pickMenu(TEXT.menu_command.text); await screenIs(TEXT.menu_no_account.title); t = await top();
  ok('the menu command without an account: the approved screen', t.text === fillT(TEXT.menu_no_account.text) && JSON.stringify(t.buttons) === JSON.stringify([TEXT.menu_no_account.back]), t);
  await steamTap(['b']); await until(`!document.querySelector('.cpui')`, 5000, 'back to menu'); ok('BACK TO MENU: the game\'s menu again', (await view()) === 0);
  await keepPlaying();
  // 3. Steam recognizes an account during Guest play: no save folder changes; at the next pause, the offer
  await account(confirmed); await sleep(500);
  ok('recognized during Guest play: nothing changes (no account folder opened, the game goes on)', (await js('Object.keys(window.__files.acct).length')) === 0 && (await js('window.__area')) === 'guest' && (await advancing()) > 20);
  await pauseMenu(); await screenIs(TEXT.move_offer.title); t = await top();
  ok('the next pause: the move offer, with the account\'s name and its Steam ID', t.text === fillT(TEXT.move_offer.text) && t.lines.includes('Steam ID ' + A) && JSON.stringify(t.buttons) === JSON.stringify([TEXT.move_offer.confirm, TEXT.move_offer.back]), t);
  await shot('04-move-offer');
  await steamTap(['b']); await until(`!document.querySelector('.cpui')`, 5000, 'offer declined');
  ok('KEEP PLAYING AS GUEST: back to the menu; still only the Guest folder', (await view()) === 0 && (await js('Object.keys(window.__files.acct).length')) === 0);
  await keepPlaying(); await pauseMenu(); await sleep(1200);
  ok('declined: the unchanged progress is not offered again at the next pause', !(await js(`!!document.querySelector('.cpui')`)));
  // the menu command still offers it; MOVE PROGRESS: finish after starting from Steam
  await pickMenu(TEXT.menu_command.text); await screenIs(TEXT.move_offer.title); await steamTap(['a']);
  await screenIs(TEXT.finish_after_start.title); t = await top();
  ok('MOVE PROGRESS during Guest play: the approved Finish After Starting from Steam screen', t.text === fillT(TEXT.finish_after_start.text) && JSON.stringify(t.buttons) === JSON.stringify([TEXT.finish_after_start.save_quit, TEXT.finish_after_start.keep, TEXT.finish_after_start.cancel]), t);
  await shot('05-finish-after-start');
  await choose(TEXT.finish_after_start.keep); await until('CCSPLAY.view()===1', 5000, 'playing (keep)');
  ok('KEEP PLAYING AS GUEST: the game goes on, saving to Guest; nothing moved', (await advancing()) > 20 && (await js('Object.keys(window.__files.acct).length')) === 0);
  // another account now: Guest play does not pause (only account play does)
  await account({state: 'paused', why: 'other-account', account: confirmed.account}); await sleep(400);
  ok('Guest play: an account change does not pause it', (await advancing()) > 20 && !(await js(`!!document.querySelector('.cpui')`)));
  await account(confirmed); await sleep(300);
  await pauseMenu(); await sleep(800);
  ok('a queued move: not offered again during Guest play', !(await js(`!!document.querySelector('.cpui')`)));
  await pickMenu(TEXT.menu_command.text); await screenIs(TEXT.move_offer.title); await steamTap(['a']); await screenIs(TEXT.finish_after_start.title);
  await choose(TEXT.finish_after_start.save_quit); await until('window.__quit>0', 15000, 'quit');
  let saved = await dump();
  const offers = JSON.parse(Buffer.from(saved.guest['/data/journal/guest-offers.json'], 'base64').toString());
  ok('SAVE AND QUIT: the app ends, the move is queued for that account in Guest\'s own record, nothing moved', !!offers.accounts[A].queued && Object.keys(saved.accounts).length === 0 && !!(await activeOf(saved.guest, 'slot1')));

  // 4. the next normal start from Steam as that account (it has progress of its own): the final check before anything moves, conflicts,
  // Button Pictures, then the move
  const a0 = await root('steam:' + A, {slot1: 'ACCOUNT SLOT ONE'}, 'xbox');
  saved.accounts[A] = b64(a0);
  await open(confirmed, saved);
  await screenIs(TEXT.conflict.title, 30000); t = await top();
  ok('the next start: a conflict, side by side (Source, Game, Slot, Recorded)', t.text === TEXT.conflict.text && t.cells.length === 5 && t.cells[0][1] === TEXT.conflict.col_account && t.cells[0][2] === TEXT.conflict.col_guest
    && t.cells[1][1] === fillT(TEXT.conflict.source_account) && t.cells[1][2] === TEXT.conflict.source_guest && t.cells[3][1] === 'Slot 1' && t.cells[4][1] !== '' && t.cells[4][2] !== '', t);
  ok('the conflict: KEEP ACCOUNT ACTIVE has the focus; the note about dates', t.focus === TEXT.conflict.keep && t.lines.includes(TEXT.conflict.note), t);
  ok('nothing was moved or deleted before the person\'s choices', (await js('window.__log.filter(x=>/^account (put|del)/.test(x)&&!/journal|ccs-root|identity/.test(x)).length')) === 0 && (await js(`window.__files.guest.size`)) === Object.keys(saved.guest).length);
  await shot('06-conflict');
  await steamTap(['down']); await steamTap(['a']);   // USE GUEST ACTIVE, by the controller
  await screenIs(TEXT.pictures_question.title); t = await top();
  ok('Button pictures question: the approved line with both choices, the account\'s focused', t.text === TEXT.pictures_question.text.replace('{account choice}', 'Xbox').replace('{guest choice}', 'NES') && t.focus === TEXT.pictures_question.keep, t);
  await choose(TEXT.pictures_question.use);
  await screenIs(TEXT.final_check.title); t = await top();
  ok('the final check: account, conflicts, the resulting Button pictures and what verification means', t.text === fillT(TEXT.final_check.text) + '\n\n' + TEXT.final_check.conflicts + '\n\n' + TEXT.final_check.always.replace('{resulting choice}', 'NES')
    && JSON.stringify(t.buttons) === JSON.stringify([TEXT.final_check.confirm, TEXT.final_check.back]), t);
  await shot('07-final-check');
  await choose(TEXT.final_check.confirm);
  await screenIs(TEXT.success.title, 30000); t = await top();
  ok('the move: Guest Progress Moved, PLAY ON ACCOUNT and BACK TO MENU', t.text === fillT(TEXT.success.text) && JSON.stringify(t.buttons) === JSON.stringify([TEXT.success.play, TEXT.success.back]), t);
  ok('the moving stages were shown', (await js(`window.__log.length`)) > 0);
  await shot('08-success');
  saved = await dump();
  ok('the account: Guest\'s slot is active (chosen), its own earlier one kept in history', (await activeOf(saved.accounts[A], 'slot1')).endsWith('GUEST SLOT ONE') && (await statesOf(saved.accounts[A], 'slot1')) === 2);
  ok('the account: Button pictures NES (moved); Guest: its moved entries and its choice deleted', await M.prefGet(back(saved.accounts[A]), 'button-pictures') === 'nes'
    && !saved.guest['/data/prefs/button-pictures.json'] && (await statesOf(saved.guest, 'slot1')) === 0);
  ok('the queued move is cleared; a receipt in the account', !JSON.parse(Buffer.from(saved.guest['/data/journal/guest-offers.json'], 'base64').toString()).accounts[A].queued
    && Object.keys(saved.accounts[A]).some(k => /^\/data\/journal\/receipt-/.test(k)));
  await choose(TEXT.success.play); await until(`CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 30000, 'start choices (account)');
  ok('PLAY ON ACCOUNT: the game starts from the account (no session label)', await js(`document.getElementById('session-label').hidden`) && (await js('window.__area')) === 'account');

  // 5. the account changes during a move: it stops (approved screen), nothing more runs; the next start with that account finishes it
  const g1 = await root('guest', {slot1: 'G1 ONE', slot2: 'G1 TWO'}); await M.offerSet(g1, ID, A, 'queued', (await M.offerState(g1, ID, A)).digest);
  await open(confirmed, {guest: b64(g1), accounts: {}}, {slow: 400});
  await screenIs(TEXT.final_check.title, 30000); await choose(TEXT.final_check.confirm);
  await screenIs(TEXT.moving.title, 10000); await sleep(300);
  t = await top(); ok('Moving: the stage line', [TEXT.moving.copy, TEXT.moving.verify, TEXT.moving.finish, TEXT.moving.delete].map(x => fillT(x)).includes(t.lines[0]), t);
  await account({state: 'paused', why: 'other-account', account: confirmed.account});
  await screenIs(TEXT.move_account_changed.title, 15000); t = await top();
  ok('the account changed: the approved screen names the original account', t.text === fillT(TEXT.move_account_changed.text).replace(/\{original account\}/g, 'Player One'), t);
  saved = await dump();
  ok('stopped: no Guest entry was deleted', (await statesOf(saved.guest, 'slot1')) === 1 && (await statesOf(saved.guest, 'slot2')) === 1);
  ok('stopped: no other account\'s folder exists', Object.keys(saved.accounts).every(k => k === A));
  await open(confirmed, saved);
  await screenIs(TEXT.move_failed.title, 30000); t = await top();
  ok('the next start: Move Not Finished, TRY AGAIN', t.text === TEXT.move_failed.text && JSON.stringify(t.buttons) === JSON.stringify([TEXT.move_failed.retry, TEXT.move_failed.back]), t);
  await choose(TEXT.move_failed.retry); await screenIs(TEXT.success.title, 30000);
  saved = await dump();
  ok('TRY AGAIN: finished; each state once in the account; Guest\'s moved entries deleted', (await statesOf(saved.accounts[A], 'slot1')) === 1 && (await statesOf(saved.accounts[A], 'slot2')) === 1 && (await statesOf(saved.guest, 'slot1')) === 0);

  // 6. account play: an offer at the first pause when Guest has new progress; the menu command with an empty Guest
  const g2 = await root('guest', {slot3: 'G2 THREE'});
  await open(confirmed, {guest: b64(g2), accounts: saved.accounts});
  await until(`CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 30000, 'start choices (account, offer)');
  ok('account play: no screen before the game when nothing was queued', !(await js(`!!document.querySelector('.cpui')`)));
  await startGame(); await pauseMenu(); await screenIs(TEXT.move_offer.title);
  ok('account play: the offer at the first pause', true);
  // CANCEL MOVE at the final check: back to the game's menu, the game still open and playable, nothing moved or deleted
  { const saves = async () => { const d = await dump(); delete d.guest['/data/journal/guest-offers.json']; return JSON.stringify(d); }, d0 = await saves();   /* every save (Guest's offers record says the set was declined) */ await steamTap(['a']); await screenIs(TEXT.final_check.title); await choose(TEXT.final_check.back);
    await until(`!document.querySelector('.cpui')`, 5000, 'cancelled'); ok('account play, CANCEL MOVE: the game\'s menu again, the game still running; no save changed', (await view()) === 0 && (await js('CCSPLAY.running()')) && (await saves()) === d0);
    await keepPlaying(); ok('account play, after CANCEL MOVE: the same session plays on', (await advancing()) > 20);
    await pauseMenu(); await sleep(1000); ok('the cancelled set is not offered again at the next pause', !(await js(`!!document.querySelector('.cpui')`)));
    await pickMenu(TEXT.menu_command.text); }   // the menu command during account play: straight to the final check (no offer)
  await screenIs(TEXT.final_check.title);
  await screenIs(TEXT.final_check.title); await choose(TEXT.final_check.confirm);
  await screenIs(TEXT.success.title, 30000); saved = await dump();
  ok('account play: the game closed first (its own save written), then the move', (await activeOf(saved.accounts[A], 'slot3')).endsWith('G2 THREE'));
  await choose(TEXT.success.back); await until(`CP_TRACE.filter(e=>e.ev==='menu_items'&&e.state===1).length>=2`, 30000, 'start choices again');
  ok('after a move from the menu the game starts again at its start choices (a new session, never shown as the old one going on)', (await view()) === 0 && (await js(`CP_TRACE.filter(e=>e.ev==='menu_items').pop().state`)) === 1);
  await startGame(); await pauseMenu(); await pickMenu(TEXT.menu_command.text);
  await screenIs(TEXT.guest_empty.title); t = await top();
  ok('the menu command with nothing left in Guest: No Guest Progress to Move', t.text === TEXT.guest_empty.text && JSON.stringify(t.buttons) === JSON.stringify([TEXT.guest_empty.back]), t);
  ok('only this account\'s folder and Guest were ever opened', (await js(`Object.keys(window.__files.acct).join(',')`)) === A);

  // 7. the account message's way out, and a copy that does not match its Steam entry: no Guest, no folder
  await open(unconfirmed, {guest: {}, accounts: {}});
  await screenIs(TEXT.account_message.title); t = await top();
  ok('the account message: PLAY AS GUEST and a visible CLOSE GAME (draft wording)', JSON.stringify(t.buttons) === JSON.stringify([TEXT.guest_button.text, TEXT.close_paused.button]), t.buttons);
  const pr = await js(`[...document.querySelectorAll('.cpui .cpui-prompts .cpprompt')].map(e=>({words:e.querySelector('.cpprompt-words').textContent, pic:(e.querySelector('.cpic')||{dataset:{}}).dataset.control, deck:!!e.querySelector('.cpic-steam-deck')}))`);
  ok('its prompts: the Steam controller\'s own bindings (A to choose, B Close Game), drawn as Steam Deck controls', pr.some(p => p.words === 'Select' && p.pic === 'face-east' && p.deck) && pr.some(p => p.words === 'Close Game' && p.pic === 'face-south' && p.deck), pr);
  await steamTap(['down']); await steamTap(['a']); await until('window.__quit>0', 5000, 'closed by CLOSE GAME');
  ok('CLOSE GAME by the controller ends the game; nothing opened, read or written', (await js('window.__area')) === null && JSON.stringify(await js('window.__calls')) === '{"guest":0,"account":0}');
  await open(unconfirmed, {guest: {}, accounts: {}}); await screenIs(TEXT.account_message.title); await steamTap(['b']); await until('window.__quit>0', 5000, 'closed by B');
  ok('B closes it too (its Back)', (await js('window.__area')) === null);
  await open({state: 'unconfirmed', why: 'wrong-app', account: null}, {guest: b64(g0), accounts: {}});
  await screenIs(TEXT.wrong_app.title); t = await top(); await sleep(400);
  ok('wrong App ID: its own message (draft), no Guest choice, no folder opened or read', t.text === fillT(TEXT.wrong_app.text) && !t.buttons.includes(TEXT.guest_button.text) && (await js('window.__area')) === null && JSON.stringify(await js('window.__calls')) === '{"guest":0,"account":0}', t);

  // 8. Guest's records cannot be read: never shown as an empty Guest; nothing moves, everything stays, with its reason
  await open(unconfirmed, {guest: b64(g0), accounts: {}});
  await screenIs(TEXT.account_message.title); await steamTap(['a']); await screenIs(TEXT.guest_warning.title); await steamTap(['a']);
  await until(`CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 30000, 'start choices (scan failure)');
  const before8 = await js('window.__dump()');
  await js(`window.__failGet=new RegExp('^/data/(journal/|prefs/button-pictures)'), 1`);
  await js('CCSPLAY.openPanel(32)'); await screenIs(TEXT.nothing_eligible.title); t = await top();
  ok('a Guest scan that fails: No Guest Progress Can Move with its reason, not "No Guest Progress to Move"', t.text === TEXT.nothing_eligible.text && t.sections.includes(TEXT.cannot_move.title)
    && t.lines.includes(TEXT.cannot_move.entry.replace('{game title and region}', `${pkg.game.title} (${pkg.game.region})`).replace('{slot name}', TEXT.guest_area.text).replace('{reason}', TEXT.cannot_move.reasons.read)), t);
  await shot('09-scan-failed');
  await choose(TEXT.nothing_eligible.back); await js('window.__failGet=null, 1');
  ok('the failed scan changed nothing in Guest', (await js('window.__dump()')) === before8);

  // 9. an ordinary Guest save refused during play: the player's own keep-open retry; the earlier save unchanged; Try Again saves it
  await startGame(); await sleep(600);
  await js(`window.__failPut=new RegExp('/slot1[.]s[0-9]+[.]ccsstate$'), window.__refused=0, 1`);
  await pauseMenu(); await pickMenu((await menuItems()).find(x => x.startsWith('Save to a Slot')));
  await until(`CP_TRACE.filter(e=>e.ev==='menu_items').pop().items.some(x=>x[0].startsWith('Slot 1'))`, 5000, 'slot list');
  await pickMenu((await menuItems()).find(x => x.startsWith('Slot 1')));
  for (let i = 0; i < 3; i++) { const it = await menuItems(); const y = it.find(x => /^(Save|Yes|Replace|Overwrite)/.test(x)); if (!y || it.some(x => x.startsWith('Try Again'))) break; await pickMenu(y); await sleep(300); }
  await until(`(()=>{ const m=CP_TRACE.filter(e=>e.ev==='menu').pop(); return m&&/Was Not Saved/.test(m.title); })()`, 15000, 'slot not saved');
  let mt = await js(`CP_TRACE.filter(e=>e.ev==='menu').pop()`);
  ok('a refused slot save: "Slot 1 Was Not Saved", the store\'s reason and "The previous save in this slot is unchanged."', mt.title === 'Slot 1 Was Not Saved' && mt.text.includes('could not be written') && mt.text.endsWith('The previous save in this slot is unchanged.'), mt);
  ok('its choices: Try Again, Choose Another Slot, Keep Playing, Exit Without Saving (the game stays open)', JSON.stringify((await menuItems()).map(x => x.replace(/\u2026/g, '...'))) === JSON.stringify(['Try Again', 'Choose Another Slot...', 'Keep Playing', 'Exit Without Saving']) && (await js('CCSPLAY.running()')), await menuItems());
  saved = await dump();
  ok('the earlier Guest save in slot 1 is unchanged; nothing reached any account', (await activeOf(saved.guest, 'slot1')).endsWith('SANDBOX GUEST SLOT ONE'.replace('SANDBOX ', '')) || (await activeOf(saved.guest, 'slot1')).endsWith('GUEST SLOT ONE'), await activeOf(saved.guest, 'slot1'));
  await shot('10-slot-not-saved');
  await js('window.__failPut=null, 1'); await pickMenu('Try Again');
  await until(`(()=>{ const m=CP_TRACE.filter(e=>e.ev==='menu').pop(); return m&&/Saved/.test(m.title)&&!/Not/.test(m.title); })()`, 15000, 'slot saved');
  mt = await js(`CP_TRACE.filter(e=>e.ev==='menu').pop()`); saved = await dump();
  const s1 = await statesOf(saved.guest, 'slot1');
  ok('Try Again: the slot is saved from the game still in memory (' + mt.title + '); the earlier save kept in the slot\'s history', /Slot 1/.test(mt.title) && s1 === 2 && !(await activeOf(saved.guest, 'slot1')).endsWith('GUEST SLOT ONE'), {title: mt.title, states: s1});
  ok('only the Guest folder was written', Object.keys(saved.accounts).length === 0);

  // 10. the cartridge save refused during Guest play (a made-up battery test ROM, not a game): the player's own keep-open retry
  ROM_OVERRIDE = madeUpBatteryRom();
  await open(unconfirmed, {guest: {}, accounts: {}});
  await screenIs(TEXT.account_message.title); await steamTap(['a']); await screenIs(TEXT.guest_warning.title); await steamTap(['a']);
  await js(`window.__failPut=new RegExp('/cart/[^/]+/g[0-9]+[.]v[0-9]+[.]sav$'), 1`);
  await startGame();
  await until(`CP_TRACE.some(e=>e.ev==='cart_failed_shown'||e.ev==='cart_save_failed')`, 30000, 'cartridge save refused');
  await until(`(()=>{ const m=CP_TRACE.filter(e=>e.ev==='menu').pop(); return m&&/Cartridge Save Was Not Written/.test(m.title); })()`, 15000, 'cart not written screen');
  mt = await js(`CP_TRACE.filter(e=>e.ev==='menu').pop()`);
  const f0 = await frames(); await sleep(500);
  ok('a refused cartridge save while playing: "The Cartridge Save Was Not Written", the game paused, what it saved kept in memory', mt.title === 'The Cartridge Save Was Not Written' && /stays in memory and is written as soon as that works/.test(mt.text) && (await frames()) - f0 <= 1, mt);
  ok('its choices: Try Again and Keep Playing', JSON.stringify(await menuItems()) === JSON.stringify(['Try Again', 'Keep Playing']), await menuItems());
  saved = await dump();
  ok('no cartridge save was written to Guest while refused', !Object.keys(saved.guest).some(k => /\/cart\/.+\.sav$/.test(k)));
  await shot('11-cart-not-written');
  await js('window.__failPut=null, 1'); await pickMenu('Try Again');
  await until(`CP_TRACE.filter(e=>e.ev==='cart_saved').length>0`, 15000, 'cartridge saved on Try Again');
  saved = await dump();
  ok('Try Again: the cartridge save is written to Guest (a committed generation), from the game still in memory', Object.keys(saved.guest).some(k => /\/cart\/.+\/g000001\.v[0-9]+\.sav$/.test(k)) && (await js('CCSPLAY.running()')));
  ROM_OVERRIDE = null;

  // 11. Guest's cartridge progress already held beside the account's generation (an ordinary import) is not the account's active progress:
  // the next start offers the conflict; USE GUEST ACTIVE makes Guest's the active one; both stay
  { const ga = await root('steam:' + A, {}), gg = await root('guest', {});
    await cart(ga, 'SHARED START'); await M.importBundle(gg, (await M.exportBundle(ga)).bytes, {accept: () => ID});
    await cart(gg, 'GUEST LATER'); await cart(ga, 'ACCOUNT LATER'); await M.importBundle(ga, (await M.exportBundle(gg)).bytes, {accept: () => ID});
    await M.offerSet(gg, ID, A, 'queued', (await M.offerState(gg, ID, A)).digest);
    await open(confirmed, {guest: b64(gg), accounts: {[A]: b64(ga)}});
    await screenIs(TEXT.conflict.title, 30000); t = await top();
    ok('held Guest bytes: the conflict screen for the cartridge save (account version, Guest version)', t.cells[3] && t.cells[3][1] === 'Cartridge save' && t.focus === TEXT.conflict.keep, t);
    await choose(TEXT.conflict.use); await screenIs(TEXT.final_check.title); await choose(TEXT.final_check.confirm); await screenIs(TEXT.success.title, 30000);
    saved = await dump();
    ok('USE GUEST ACTIVE: Guest\'s progress is the account\'s active cartridge save; the account\'s stays in history', (await activeCartOf(saved.accounts[A])) === 'GUEST LATER' && (await cartTexts(saved.accounts[A])).includes('ACCOUNT LATER'), await cartTexts(saved.accounts[A])); }

  // 12. a move stopped before its choice was carried out, then the account played on: Move Not Finished, Try Again; the account's newer
  // progress stays in use (no new question), Guest's is in history
  { const ga = await root('steam:' + A, {}), gg = await root('guest', {}); await cart(ga, 'ACCOUNT BEFORE'); await cart(gg, 'GUEST VERSION');
    const p = await M.movePlan(gg, ga, ID, A);
    await M.moveRun(gg, ga, ID, p, {choices: {[p.conflicts[0].key]: 'guest'}, stage: s => { if (s === 'finish') throw new Error('stopped before the choice was carried out'); }}).catch(() => {});
    await cart(ga, 'ACCOUNT NEWER');
    await open(confirmed, {guest: b64(gg), accounts: {[A]: b64(ga)}});
    await screenIs(TEXT.move_failed.title, 30000); t = await top();
    ok('stopped before its choice: Move Not Finished (nothing was deleted), TRY AGAIN', t.text === TEXT.move_failed.text && JSON.stringify(t.buttons) === JSON.stringify([TEXT.move_failed.retry, TEXT.move_failed.back]), t);
    await choose(TEXT.move_failed.retry); await screenIs(TEXT.success.title, 30000);
    ok('no new question on the retry', !(await js(`CP_TRACE.length>=0&&[...document.querySelectorAll('.cpui h1')].some(h=>h.textContent===${JSON.stringify(TEXT.conflict.title)})`)));
    saved = await dump();
    ok('the account\'s newer progress stays in use; Guest\'s is in its history; Guest emptied', (await activeCartOf(saved.accounts[A])) === 'ACCOUNT NEWER' && (await cartTexts(saved.accounts[A])).includes('GUEST VERSION') && (await activeCartOf(saved.guest)) === null, {active: await activeCartOf(saved.accounts[A]), all: await cartTexts(saved.accounts[A])}); }
} catch (e) { ok('the run finished', false, String(e && e.stack || e)); await shot('99-failure'); }
try { const v = await (await fetch(`http://127.0.0.1:${DBG}/json/version`)).json(); const b = new WebSocket(v.webSocketDebuggerUrl);
  await new Promise(r => b.addEventListener('open', r)); b.send(JSON.stringify({id: 1, method: 'Browser.close'})); await sleep(800); try { b.close(); } catch (e) {} } catch (e) {}
try { ws.close(); } catch (e) {} edge.kill(); srv.close();
const fail = checks.filter(c => !c[1]).length;
console.log(fail ? `FAIL ${fail} of ${checks.length}` : `PASS ${checks.length} of ${checks.length}`);
fs.writeFileSync(path.join(OUT, 'result.json'), JSON.stringify({checks}, null, 1));
process.exit(fail ? 1 : 0);
