// The fixed-game page with the shared player and its screens, in headless Microsoft Edge (no window): the page files and game package of a
// BUILT app are served from this machine only (127.0.0.1); a stand-in host supplies an in-memory save store, an exchange folder and
// a controller (a standard, Xbox-compatible layout, through navigator.getGamepads); keys and touches are sent as the browser's own input
// events. Nothing here is a hardware test: it shows what the page does with these inputs.
//   immediate     SELECT tapped for one frame reaches the game at once (the player's own trace of what the game was given)
//   hold          SELECT + START held: the game keeps running, the note shows over its picture, the Game Menu opens after 3 seconds
//   prompts       the menu's button prompts are pictures of the controller's actual buttons (Xbox layout: A at the bottom)
//   screens       under More: Button Pictures (a choice made by controller, kept in the game's save area), About, Licenses & Source
//                 (read by scrolling); on the Game Menu: Saved Progress (export; Slot 1 saved twice, the earlier save removed and its
//                 files gone): every one opened, worked and closed by controller only, back to the menu
//   ccs mark      selecting the CCS mark over the running game pauses it, shows the information page, and the game goes on after B
//   keyboard      arrow keys and Z reach the game; a lost focus releases what was held
//   touch         two fingers on A and B at once, a finger sliding off a button, a canceled touch: nothing stays held
//   node test_page_input.mjs --edge <msedge.exe> --app <built app folder> --out <new scratch folder>        exit 0 = PASS
//   node test_page_input.mjs --attach <debugging port> --app <built app folder> --out <folder> --local <the game's Local folder>
//        --exchange <its Saved Progress exchange folder>: the same checks in a running BUILT app (its real host, save store and exchange
//        folder; Windows Sandbox), where only the controller is a stand-in
//   [--slow N] waits N times as long for each screen; [--measure S] records S seconds of timing while the game plays (collect_timing.mjs)
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
import fs from 'node:fs'; import path from 'node:path'; import http from 'node:http'; import {spawn} from 'node:child_process'; import net from 'node:net';
const arg = k => { const i = process.argv.indexOf('--' + k); return i > 0 ? process.argv[i + 1] : null; };
const EDGE = arg('edge'), APP = arg('app'), OUT = arg('out'), ATTACH = arg('attach'), LOCAL = arg('local'), EXCH = arg('exchange');
if ((!EDGE && !ATTACH) || !APP || !OUT) { console.error('use: --edge <msedge.exe> | --attach <port> --local <dir> --exchange <dir>, --app <built app folder> --out <new folder>'); process.exit(2); }
fs.mkdirSync(OUT, {recursive: true});
const PAGE = path.join(APP, 'resources', 'app', 'page'), GAME = path.join(APP, 'resources', 'game');
const pkg = JSON.parse(fs.readFileSync(path.join(GAME, 'package.json'), 'utf8'));
const info = JSON.parse(fs.readFileSync(path.join(GAME, pkg.presentation.ccs_info), 'utf8'));
const checks = [], log = {};
const ok = (k, v, d) => { checks.push([k, !!v]); console.log((v ? 'PASS ' : 'FAIL ') + k + (!v && d !== undefined ? '  (' + JSON.stringify(d).slice(0, 400) + ')' : '')); };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const TYPES = {'.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.wasm': 'application/wasm', '.json': 'application/json', '.png': 'image/png', '.txt': 'text/plain', '.md': 'text/plain'};
const srv = http.createServer((q, r) => { const u = decodeURIComponent(new URL(q.url, 'http://x').pathname);
  const send = (b, t) => { r.writeHead(200, {'content-type': t || 'application/octet-stream', 'cache-control': 'no-store'}); r.end(b); };
  if (u === '/game/manifest.json') return send(JSON.stringify({manifest: pkg, info, mode: 'local', site_link: false}), 'application/json');
  if (u === '/game/rom') return send(fs.readFileSync(path.join(GAME, pkg.rom.path)));
  if (u.startsWith('/game/file/')) { const rel = u.slice(11); if (!pkg.files.some(f => f.path === rel) || rel === pkg.rom.path) { r.writeHead(404); return r.end(); } return send(fs.readFileSync(path.join(GAME, rel)), TYPES[path.extname(rel)]); }
  const f = path.join(PAGE, u.replace(/^\/+/, '')); if (!f.startsWith(PAGE) || !fs.existsSync(f) || fs.statSync(f).isDirectory()) { r.writeHead(404); return r.end(); }
  send(fs.readFileSync(f), TYPES[path.extname(f)]); });
if (!ATTACH) await new Promise(r => srv.listen(0, '127.0.0.1', r)); const SRV = ATTACH ? 0 : srv.address().port;
const freePort = () => new Promise(r => { const s = net.createServer(); s.listen(0, '127.0.0.1', () => { const p = s.address().port; s.close(() => r(p)); }); });
const DBG = ATTACH ? +ATTACH : await freePort();
const edge = ATTACH ? {kill() {}} : spawn(EDGE, ['--headless=new', `--remote-debugging-port=${DBG}`, `--user-data-dir=${path.join(OUT, 'profile')}`, '--no-first-run', '--no-default-browser-check', '--window-size=1280,800',
  '--autoplay-policy=no-user-gesture-required', '--disable-features=Translate,EdgeCollections,msEdgeShopping', '--disable-background-timer-throttling', '--disable-renderer-backgrounding', 'about:blank'], {stdio: 'ignore'});
let ws, nextId = 1; const pending = new Map(), events = [];
async function connect() { for (let i = 0; i < 100; i++) { try { const l = await (await fetch(`http://127.0.0.1:${DBG}/json`)).json(); const t = l.find(x => x.type === 'page'); if (t) return t.webSocketDebuggerUrl; } catch (e) {} await sleep(200); } throw new Error('no debugging connection'); }
ws = new WebSocket(await connect()); await new Promise(r => ws.addEventListener('open', r));
ws.addEventListener('message', m => { const d = JSON.parse(m.data); if (d.id && pending.has(d.id)) { pending.get(d.id)(d); pending.delete(d.id); } else if (d.method) events.push(d); });
const cdp = (method, params = {}) => new Promise((res, rej) => { const id = nextId++; pending.set(id, d => d.error ? rej(new Error(method + ': ' + d.error.message)) : res(d.result)); ws.send(JSON.stringify({id, method, params})); });
const js = async (expr) => { const r = await cdp('Runtime.evaluate', {expression: expr, awaitPromise: true, returnByValue: true}); if (r.exceptionDetails) throw new Error(expr.slice(0, 80) + ': ' + JSON.stringify(r.exceptionDetails).slice(0, 300)); return r.result.value; };
const SLOW = +(arg('slow') || 1);   // a slower machine (Windows Sandbox: no GPU) waits that many times as long
const until = async (expr, ms = 20000, what) => { ms *= SLOW; const t0 = Date.now(); for (;;) { const v = await js(expr).catch(() => null); if (v) return v; if (Date.now() - t0 > ms) throw new Error('timed out: ' + (what || expr.slice(0, 80))); await sleep(50); } };
const shot = async name => { try { const r = await cdp('Page.captureScreenshot', {format: 'png'}); fs.writeFileSync(path.join(OUT, name + '.png'), Buffer.from(r.data, 'base64')); } catch (e) {} };
const HOST = `(()=>{ const files=new Map(), W=window; W.__quit=0; W.__exports=[];
  const host={kind:'bench', gameBase:'game/', storeList:async()=>[...files].map(([p,b])=>({path:p,size:b.length})), storeLimits:async()=>({files:4000, bytes:268435456}),
    storeGet:async p=>files.has(p)?{path:p, bytes:files.get(p).slice()}:undefined,
    storeApply:async j=>{ if(j.op==='put') files.set(j.p, new Uint8Array(j.bytes)); else if(j.op==='del') files.delete(j.p); else if(j.op==='move'){ const b=files.get(j.p); if(!b) throw new Error('missing'); files.delete(j.p); files.set(j.to, b); } return true; },
    quit:async()=>{ W.__quit++; }, onCloseRequested:f=>{ W.__close=f; },
    savesExport:async b=>{ W.__exports.push(new Uint8Array(b)); return {where:'the bench exchange folder', name:'x.zip'}; },
    savesImports:async()=>({where:'the bench exchange folder', files:W.__exports.map((b,i)=>({name:'export-'+(i+1)+'.zip', size:b.length}))}),
    savesImportRead:async n=>W.__exports[+n.match(/[0-9]+/)[0]-1], measurementBuild:true, runtimeNotice:'This stand-in host has no browser engine of its own.'};
  W.__files=files; Object.defineProperty(W,'ccsHost',{value:host});
  W.__pad={index:0, id:'Xbox 360 Controller (XInput STANDARD GAMEPAD Vendor: 045e Product: 028e)', mapping:'standard', connected:true, timestamp:1, buttons:Array.from({length:17},()=>({pressed:false,touched:false,value:0})), axes:[0,0,0,0]};
  W.__pads=[W.__pad]; Object.defineProperty(W.navigator,'getGamepads',{configurable:true,value:()=>W.__pads.slice()}); })();`;
const PAD_ONLY = `(()=>{ const W=window; W.__pad={index:0, id:'Xbox 360 Controller (XInput STANDARD GAMEPAD Vendor: 045e Product: 028e)', mapping:'standard', connected:true, timestamp:1, buttons:Array.from({length:17},()=>({pressed:false,touched:false,value:0})), axes:[0,0,0,0]};
  W.__pads=[W.__pad]; Object.defineProperty(W.navigator,'getGamepads',{configurable:true,value:()=>W.__pads.slice()}); })();`;
// what the game's save area holds (in a real app: its files on this computer; in the stand-in host: its memory)
const prefNow = async () => ATTACH ? (() => { try { return JSON.parse(fs.readFileSync(path.join(LOCAL, 'data', 'prefs', 'button-pictures.json'), 'utf8')).value; } catch (e) { return null; } })()
  : js(`(()=>{ const b=window.__files.get('/data/prefs/button-pictures.json'); return b?JSON.parse(new TextDecoder().decode(b)).value:null; })()`);
const exportsNow = async () => ATTACH ? (fs.existsSync(EXCH) ? fs.readdirSync(EXCH).filter(f => f.endsWith('.zip')).length : 0) : js('window.__exports.length');
const BTN = {a: 0, b: 1, x: 2, y: 3, select: 8, start: 9, up: 12, down: 13, left: 14, right: 15};
const pad = (b, on) => js(`(()=>{ const p=window.__pad; p.buttons[${BTN[b]}]={pressed:${on},touched:${on},value:${on ? 1 : 0}}; p.timestamp++; return 1; })()`);
// a tap timed inside the page: the press and its release are not two debugging round trips apart (their arrival could bunch into a
// press no poll sees, or spread into a hold that repeats)
const tap = async (b, ms = 60) => { await js(`(()=>{ const p=window.__pad, i=${BTN[b]}; p.buttons[i]={pressed:true,touched:true,value:1}; p.timestamp++; setTimeout(()=>{ p.buttons[i]={pressed:false,touched:false,value:0}; p.timestamp++; }, ${ms}); return 1; })()`); await sleep(ms + 120); };
const trace = () => js('CP_TRACE.slice()');
const lastItems = async () => (await trace()).filter(e => e.ev === 'menu_items').pop();
// the player's newest menu lists this item (it opened)
const untilItems = (label, ms = 8000) => until(`(CP_TRACE.filter(e=>e.ev==='menu_items').pop()||{items:[]}).items.some(x=>x[0].startsWith(${JSON.stringify(label)}))`, ms, 'menu with ' + label);
// how many files the game's save area holds (a real app: its folder on this computer; the stand-in host: its memory)
const localFiles = async () => { if (!ATTACH) return js('window.__files.size'); let n = 0; const walk = d => { for (const e of fs.readdirSync(d, {withFileTypes: true})) e.isDirectory() ? walk(path.join(d, e.name)) : n++; };
  try { walk(path.join(LOCAL, 'data')); return n; } catch (e) { return null; } };
async function choose(label) {   // the C menu: move to the item by its label (Down skips disabled items), then A. The highlight is the menu's
  // own (menu_items when it opened) or, after a shared screen closed over it, the one the session reported then (panel_closed)
  const t = await trace(), m = t.filter(e => e.ev === 'menu_items').pop(), im = t.lastIndexOf(m), pc = t.filter(e => e.ev === 'panel_closed' && e.state === m.state).pop();
  const i = m.items.findIndex(x => x[0].startsWith(label)); if (i < 0) throw new Error('no item ' + label + ' in ' + JSON.stringify(m.items.map(x => x[0])));
  const mf = t.slice(im + 1).filter(e => e.ev === 'menu_focus' && e.state === m.state).pop();   // a highlight moved after the menu opened
  let f = pc && t.lastIndexOf(pc) > im ? pc.focus : mf ? mf.focus : m.focus; while (f !== i) { f = (f + 1) % m.items.length; if (m.items[f][2]) await tap('down'); } await tap('a'); }
const view = () => js('CCSPLAY.view()');
const frames = () => js('CCSPLAY.debug().frames');
try {
  await cdp('Page.enable'); await cdp('Runtime.enable'); await cdp('Emulation.setFocusEmulationEnabled', {enabled: true});   // headless: the page counts as in front
  await cdp('Page.addScriptToEvaluateOnNewDocument', {source: ATTACH ? PAD_ONLY : HOST});
  if (ATTACH) await cdp('Page.reload', {ignoreCache: true}); else await cdp('Page.navigate', {url: `http://127.0.0.1:${SRV}/game.html`});
  // the splash goes on by itself after 2.5 s: on a slow machine the first look may come after it, with the game already opening
  try { await until(`!document.getElementById('splash').hidden||(typeof CCSPLAY!=='undefined'&&CCSPLAY.running())`, 30000, 'splash'); }
  catch (e) { log.no_splash = await js(`({url:location.href, host:typeof window.ccsHost, text:document.body.innerText.slice(0,600)})`).catch(x => String(x)); await shot('00-no-splash'); throw e; }
  if (await js(`!document.getElementById('splash').hidden`)) { await shot('01-splash'); await sleep(600); await tap('a'); }
  await until(`typeof CCSPLAY!=='undefined'&&CCSPLAY.running()&&CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 60000, 'start choices');
  await sleep(500); await shot('02-start-choices');
  // the outside-Steam edition has no Guest and no Steam account: no move command, no session label
  ok('outside_steam_no_guest_move_command', !(await lastItems()).items.some(x => /GUEST/.test(x[0])) && await js(`!document.getElementById('session-label')||document.getElementById('session-label').hidden`), (await lastItems()).items.map(x => x[0]));
  { const p = await js(`(()=>{ const b=document.querySelector('.cpprompts'); return b&&!b.hidden?[...b.querySelectorAll('.cpprompt')].map(e=>({words:e.querySelector('.cpprompt-words').textContent, pics:[...e.querySelectorAll('.cpic')].map(x=>x.dataset.control+':'+x.textContent+':'+x.className)})):null; })()`);
    log.prompts_start = p; log.input_at_start = await js(`({active:CCSPLAY.activeInput(), cur:CCSUI.currentInput(), pads:CCSPLAY.pads(window), raw:navigator.getGamepads().length, coarse:matchMedia('(pointer:coarse)').matches})`);
    ok('prompts_shown_as_pictures_under_the_start_choices', p && p.length >= 2, p);
    ok('prompts_follow_the_controller_used', p && p.some(x => x.words === 'Select' && x.pics[0].startsWith('face-south:A:') && /cpic-xbox/.test(x.pics[0])), p); }
  { // the prompt row sits where the player put it (the bottom of the start choices' panel), never in the page's flow over the menu; the
    // CCS mark is the wordmark picture alone, with none of the player's own text mark showing through it
    const pr = await js(`(()=>{ const b=document.querySelector('.cpprompts'), r=b.getBoundingClientRect(), s=document.querySelector('.cpmenu:not([hidden])')||document.querySelector('.cpgame'), q=s.getBoundingClientRect();
      return {top:b.style.top, vis:getComputedStyle(b).visibility, rel:(r.top-q.top)/q.height, rb:r.bottom, qb:q.bottom}; })()`);
    ok('prompts_placed_at_the_bottom_of_the_start_choices', pr.top !== '' && pr.vis !== 'hidden' && pr.rel > 0.6 && pr.rb <= pr.qb + 1, pr);
    const mark = await js(`(()=>{ const m=document.querySelector('.cpbrand.cpbrand-on'); if(!m) return null; const r=m.getBoundingClientRect();
      const cs=getComputedStyle(m), px=k=>parseFloat(cs[k])||0, pad=Math.min(px('paddingTop'),px('paddingRight'),px('paddingBottom'),px('paddingLeft'));
      return {w:r.width-px('paddingLeft')-px('paddingRight'), h:r.height-px('paddingTop')-px('paddingBottom'), pad, radius:px('borderTopRightRadius'), clip:cs.backgroundClip, shownText:[...m.querySelectorAll('*')].filter(e=>getComputedStyle(e).display!=='none').map(e=>e.textContent)}; })()`);
    ok('ccs_mark_is_the_wordmark_alone', mark && mark.w === 96 && mark.h === 23 && mark.shownText.length === 0 && mark.radius <= mark.pad && mark.clip === 'content-box', mark); }
  // Start New Game
  await choose('Start New Game'); await until(`CCSPLAY.view()===1`, 20000, 'playing');
  await sleep(800);
  { const f0 = await frames(); await sleep(1000); const f1 = await frames(); log.fps_smoke = f1 - f0; ok('the_game_runs', f1 - f0 > 20, f1 - f0); }
  if (arg('measure')) {   // a timing run while the game plays (collect_timing.mjs over this same debugging port), then the checks go on
    const r = await new Promise(res => { const c = spawn(process.execPath, [path.join(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..', 'measure', 'collect_timing.mjs'), '--attach', String(DBG), '--seconds', arg('measure'), '--out', path.join(OUT, 'measure'), '--press'], {stdio: 'inherit'}); c.on('exit', res); });
    ok('timing_recorded', r === 0, r); }
  // immediate SELECT (one short tap)
  { await js('CP_TRACE.length=0'); await tap('select', 30); await sleep(200);
    const t = (await trace()).filter(e => e.ev === 'game_input' && e.button === 'select'); log.select = t;
    ok('select_tap_reaches_the_game', t.length >= 2 && t[0].down === 1 && t[1].down === 0, t);
    ok('select_tap_short_as_held', t.length >= 2 && t[1].frame - t[0].frame <= 4, t); }
  // hold SELECT + START: the game runs on, the note shows, the menu after 3 s
  { await js('CP_TRACE.length=0'); const f0 = await frames(); await pad('select', true); await pad('start', true);
    await sleep(800); const over = await js(`!document.querySelector('.cpover').hidden`); await shot('03-hold-note'); const f1 = await frames();
    ok('hold_note_over_the_running_game', over); ok('the_game_runs_while_held', f1 - f0 > 20, [f0, f1]);
    const gi = (await trace()).filter(e => e.ev === 'game_input'); ok('both_buttons_reach_the_game_during_the_hold', gi.some(e => e.button === 'select' && e.down === 1) && gi.some(e => e.button === 'start' && e.down === 1), gi);
    await until(`CCSPLAY.view()===0`, 6000, 'menu after the hold'); const t = await trace(); const hm = t.find(e => e.ev === 'hold_menu');
    ok('menu_after_3_seconds', hm && hm.ms >= 2990 && hm.ms < 3600, hm);
    await pad('select', false); await pad('start', false); await sleep(400); await shot('04-game-menu');
    const m = await lastItems(); log.menu = m.items.map(x => x[0]);
    // Saved Progress directly on the Game Menu; Button Pictures, About and Licenses & Source under More
    ok('game_menu_lists_saved_progress_and_more', ['Saved Progress', 'More'].every(l => m.items.some(x => x[0].startsWith(l)))
      && !['Button Pictures', 'About Classic Cart Studio', 'Licenses & Source'].some(l => m.items.some(x => x[0].startsWith(l))), log.menu); }
  // More, by controller only: its three screens and Back
  { await choose('More'); await untilItems('Button Pictures'); const mm = await lastItems(); log.more = mm.items.map(x => x[0]);
    ok('more_lists_pictures_about_licenses_and_back', JSON.stringify(log.more) === JSON.stringify(['Button Pictures…', 'About Classic Cart Studio', 'Licenses & Source', 'Back']), log.more); await shot('04b-more'); }
  // Button Pictures, by controller only
  { await choose('Button Pictures'); await until(`document.querySelector('.cpui')`, 5000, 'pictures screen'); await sleep(300); await shot('05-button-pictures');
    const btns = await js(`[...document.querySelectorAll('.cpui [data-choice]')].map(b=>b.dataset.choice)`); log.profiles = btns;
    log.input_at_pictures = await js(`({active:CCSPLAY.activeInput(), cur:CCSUI.currentInput(), focus:[...document.querySelectorAll('.cpui [data-nav]')].findIndex(b=>b.classList.contains('focus'))})`);
    ok('seven_choices', JSON.stringify(btns) === JSON.stringify(['automatic', 'nes', 'steam-deck', 'xbox', 'playstation', 'switch-pro', 'generic']), btns);
    // the focus starts on the current choice (Automatic); Down three times: Xbox... choose PlayStation to see the drawing change
    for (let i = 0; i < 4; i++) await tap('down'); await tap('a'); await sleep(300);
    const chosen = await js(`[...document.querySelectorAll('.cpui [data-choice]')].find(b=>b.getAttribute('aria-pressed')==='true').dataset.choice`);
    const preview = await js(`[...document.querySelectorAll('.cpui-preview .cpic')].map(x=>x.dataset.control+':'+x.textContent)`); log.preview_ps = preview;
    await shot('06-button-pictures-playstation');
    ok('choice_made_by_controller', chosen === 'playstation', chosen);
    ok('manual_profile_changes_drawing_not_binding', preview[0] === 'face-south:×' && preview[1] === 'face-east:○', preview);
    const kept = await prefNow();
    ok('choice_kept_in_the_game_save_area', kept === 'playstation', kept);
    await tap('b'); await until(`!document.querySelector('.cpui')`, 5000, 'pictures closed'); await sleep(300);
    const t = await trace(); ok('closing_returns_to_the_menu', t.some(e => e.ev === 'panel_closed' && e.how === 1) && (await view()) === 0); }
  // About, Licenses & Source, Saved Progress
  { await choose('About Classic Cart Studio'); await until(`document.querySelector('.cpui-info')`, 5000); await sleep(300); await shot('07-about');
    const txt = await js(`document.querySelector('.cpui-info').innerText`); ok('about_shows_the_information_page', txt.includes(info.sections[0].heading) && txt.includes('FCEUmm'), txt.slice(0, 200));
    await tap('b'); await until(`!document.querySelector('.cpui')`, 5000); await sleep(200);
    await choose('Licenses & Source'); await until(`document.querySelector('.cpui-lic .cpui-reader')`, 8000); await sleep(400); await shot('08-licenses');
    const n = await js(`document.querySelectorAll('.cpui-lic .cpui-reader').length`); ok('licenses_game_and_player', n >= 3, n);
    // reach the player's license (a long text) and read down it with the D-pad
    let moved = false; for (let i = 0; i < 12 && !moved; i++) { const before = await js(`(()=>{ const f=document.querySelector('.cpui-lic .focus'); return f&&f.dataset.scroll?f.scrollTop:-1; })()`); await tap('down'); const after = await js(`(()=>{ const f=document.querySelector('.cpui-lic .focus'); return f&&f.dataset.scroll?f.scrollTop:-1; })()`); if (before >= 0 && after > before) moved = true; }
    ok('a_license_is_read_by_scrolling_with_the_dpad', moved); await shot('09-licenses-scrolled');
    await tap('b'); await until(`!document.querySelector('.cpui')`, 5000); await sleep(200);
    // More's Back: the Game Menu again, its focus on More
    await choose('Back'); await untilItems('Saved Progress'); { const t = await trace(), gm = t.filter(e => e.ev === 'menu_items').pop(), mf = t.slice(t.lastIndexOf(gm) + 1).filter(e => e.ev === 'menu_focus' && e.state === gm.state).pop(), fo = mf ? mf.focus : gm.focus;
      ok('more_back_returns_to_the_game_menu_on_more', gm.items[fo] && gm.items[fo][0].startsWith('More'), {gm, mf}); }
    // two saves of Slot 1 (the second over the first: the first is kept in Saved Progress), made through the player's own menus
    for (let k = 0; k < 2; k++) {
      await choose('Save to a Slot'); await untilItems('Name a Slot'); await choose('Slot 1');
      if (k) { await untilItems('Save Over Slot 1'); await choose('Save Over Slot 1'); }
      await untilItems('Name This Slot', 15000); await choose('Keep Playing'); await until(`CCSPLAY.view()===1`, 5000, 'playing after the save'); await sleep(600);
      await cdp('Input.dispatchKeyEvent', {type: 'keyDown', code: 'Escape', key: 'Escape', windowsVirtualKeyCode: 27}); await cdp('Input.dispatchKeyEvent', {type: 'keyUp', code: 'Escape', key: 'Escape', windowsVirtualKeyCode: 27});
      await untilItems('Saved Progress'); await sleep(200); }
    await choose('Saved Progress'); await until(`document.querySelector('.cpui-saves')`, 8000); await sleep(400); await shot('10-saved-progress');
    const sp = await js(`document.querySelector('.cpui-saves').innerText`); ok('saved_progress_shows_usage_and_actions', /holds [0-9,]+ files/.test(sp) && sp.includes('Export Saved Progress'), sp.slice(0, 300));
    // export by controller: Down to Export, A, then the message's A
    const labels = await js(`[...document.querySelectorAll('.cpui-saves [data-nav]')].map(b=>b.textContent)`); const ix = labels.findIndex(l => l.startsWith('Export')), exportsBefore = await exportsNow();
    for (let i = 0; i < ix; i++) await tap('down'); await tap('a'); await until(`document.querySelectorAll('.cpui').length>=2`, 8000, 'export message'); await shot('11-exported');
    ok('export_written_to_the_exchange_folder', (await exportsNow()) === exportsBefore + 1, [exportsBefore, await exportsNow()]);   // one new file (an earlier run's exports may be there)
    await tap('a'); await until(`document.querySelectorAll('.cpui').length===1`, 5000, 'export message closed'); await sleep(300);
    // removal by controller: the earlier save of Slot 1 (Down to its Remove, A; the question starts on Back: Up, A; the message's A); the
    // folder then holds fewer files and bytes, the save in Slot 1 stays, and the removed one is no longer listed
    const held = () => js(`(()=>{ const m=/holds ([0-9,]+) files \\(([0-9.]+) (KB|MB)\\)/.exec(document.querySelector('.cpui-saves').innerText); return m?[+m[1].replace(/,/g,''), +m[2]*(m[3]==='MB'?1e6:1e3)]:null; })()`);
    const before = await held(), filesBefore = await localFiles(); log.removal = {before, filesBefore};
    const rl = await js(`[...document.querySelectorAll('.cpui-saves [data-nav]')].map(b=>b.textContent)`); const ri = rl.findIndex(l => l.startsWith('Remove This Save')), fi = await js(`[...document.querySelectorAll('.cpui-saves [data-nav]')].findIndex(b=>b.classList.contains('focus'))`);
    ok('an_earlier_slot_save_can_be_removed', ri >= 0 && rl.some(l => l.startsWith('Remove and Empty Slot 1')), rl);
    for (let i = fi; i > ri; i--) await tap('up'); for (let i = fi; i < ri; i++) await tap('down'); await tap('a');
    await until(`[...document.querySelectorAll('.cpui')].pop().querySelector('h1').textContent==='Remove This Save?'`, 5000, 'removal question'); await shot('10b-remove-question');
    const qf = await js(`document.activeElement&&document.activeElement.textContent`); ok('removal_question_starts_on_back', qf === 'BACK', qf);
    await tap('up'); await tap('a'); await until(`[...document.querySelectorAll('.cpui')].pop().querySelector('h1').textContent==='Save Removed'`, 8000, 'removed'); await shot('10c-save-removed');
    await tap('a'); await until(`document.querySelectorAll('.cpui').length===1&&document.querySelector('.cpui-saves')`, 8000, 'Saved Progress after the removal'); await sleep(300);
    const after = await held(), filesAfter = await localFiles(), rl2 = await js(`[...document.querySelectorAll('.cpui-saves [data-nav]')].map(b=>b.textContent)`); log.removal.after = after; log.removal.filesAfter = filesAfter;
    ok('removal_frees_its_files_and_keeps_the_slot', before && after && after[0] < before[0] && after[1] < before[1] && !rl2.some(l => l.startsWith('Remove This Save')) && rl2.some(l => l.startsWith('Remove and Empty Slot 1'))
      && (filesBefore === null || filesAfter < filesBefore), {before, after, filesBefore, filesAfter, rl2});
    await tap('b'); await until(`!document.querySelector('.cpui')`, 5000); await sleep(200); }
  // Keep Playing, then the CCS mark over the running game
  { await choose('Keep Playing'); await until(`CCSPLAY.view()===1`, 5000); await sleep(500);
    const vis = await js(`(()=>{ const b=document.querySelector('.cpbrand'); const r=b.getBoundingClientRect(); return b.classList.contains('cpbrand-on')&&r.width>0; })()`); ok('ccs_mark_shown_over_the_game', vis);
    await js(`document.querySelector('.cpbrand').click()`); await until(`document.querySelector('.cpui-info')`, 5000, 'info from the mark'); await shot('12-info-from-mark');
    ok('mark_paused_the_game', (await view()) === 0);
    await tap('b'); await until(`CCSPLAY.view()===1`, 5000, 'resumed'); const t = await trace();
    ok('mark_closing_resumes_the_same_session', t.some(e => e.ev === 'panel_closed' && e.how === 2) && t.filter(e => e.ev === 'game_start').length <= 1); }
  // a screen over the running game owns the input: a key pressed while it is open never reaches the game, and the controller button that
  // closed it (still held) reaches the game only after it is released and pressed again
  { await sleep(400); await js(`document.querySelector('.cpbrand').click()`); await until(`document.querySelector('.cpui-info')`, 5000, 'info from the mark (held input)'); await sleep(300);
    await cdp('Input.dispatchKeyEvent', {type: 'keyDown', code: 'KeyZ', key: 'z', windowsVirtualKeyCode: 90}); await sleep(200);
    await js('CP_TRACE.length=0'); await pad('b', true); await until(`CCSPLAY.view()===1`, 5000, 'resumed with B held'); await sleep(500);
    let gi = (await trace()).filter(e => e.ev === 'game_input' && e.down === 1 && (e.button === 'b' || e.button === 'a')); log.held_after_screen = gi;
    ok('a_held_button_or_key_from_a_screen_does_not_reach_the_game', gi.length === 0, gi);
    await pad('b', false); await cdp('Input.dispatchKeyEvent', {type: 'keyUp', code: 'KeyZ', key: 'z', windowsVirtualKeyCode: 90}); await sleep(200); await tap('b', 120);
    gi = (await trace()).filter(e => e.ev === 'game_input' && e.down === 1 && e.button === 'b'); ok('released_and_pressed_again_it_does', gi.length >= 1, gi); }
  // the window's close button, asked of the game: the host hears 'asked' at once and 'kept' when the person goes back to the game
  if (!ATTACH) { await js('window.__closeStates=[];window.ccsHost.closeState=s=>window.__closeStates.push(s)'); await js('window.__close()'); await until(`CCSPLAY.view()===0`, 5000, 'menu by the close button');
    const asked = await js('window.__closeStates.slice()'); await sleep(300); await choose('Keep Playing'); await until(`CCSPLAY.view()===1`, 5000, 'kept playing'); await sleep(300);
    const kept = await js('window.__closeStates.slice()'); log.close_states = kept;
    ok('close_button_answered_at_once_then_kept_playing', JSON.stringify(asked) === '["asked"]' && JSON.stringify(kept) === '["asked","kept"]', {asked, kept}); }
  // keyboard: arrows and Z reach the game (the keyboard plays the player no controller plays: player 2 here); a lost focus pauses the game
  // behind its message and releases what was held: when play goes on the game is told they were released, even if the keys never came up
  { await js('CP_TRACE.length=0');
    await cdp('Input.dispatchKeyEvent', {type: 'keyDown', code: 'KeyZ', key: 'z', windowsVirtualKeyCode: 90}); await cdp('Input.dispatchKeyEvent', {type: 'keyDown', code: 'ArrowRight', key: 'ArrowRight', windowsVirtualKeyCode: 39});
    await sleep(200); let gi = (await trace()).filter(e => e.ev === 'game_input'); log.keyboard = gi;
    ok('keyboard_a_and_right_reach_the_game', gi.some(e => e.button === 'a' && e.down === 1) && gi.some(e => e.button === 'right' && e.down === 1), gi);
    { const a = await js('CCSPLAY.activeInput().kind'); ok('automatic_follows_the_keyboard_when_used', a === 'keyboard', a); }
    await js(`window.dispatchEvent(new Event('blur'))`); await sleep(400);
    ok('focus_loss_pauses_and_drops_held_keys', (await view()) === 0 && (await js('CPI.keys.size')) === 0);
    await js(`window.dispatchEvent(new Event('focus'))`); await sleep(300); await shot('13-focus-paused');
    await tap('a'); await until('CCSPLAY.view()===1', 5000, 'resumed after focus'); await sleep(300);
    const resumedAt = (await trace()).length; gi = (await trace()).filter(e => e.ev === 'game_input');
    ok('resumed_game_told_the_keys_were_released', gi.some(e => e.button === 'a' && e.down === 0) && gi.some(e => e.button === 'right' && e.down === 0), gi);
    await cdp('Input.dispatchKeyEvent', {type: 'keyUp', code: 'KeyZ', key: 'z', windowsVirtualKeyCode: 90}); await cdp('Input.dispatchKeyEvent', {type: 'keyUp', code: 'ArrowRight', key: 'ArrowRight', windowsVirtualKeyCode: 39});
    await sleep(300); gi = (await trace()).slice(resumedAt).filter(e => e.ev === 'game_input' && e.down === 1 && (e.button === 'a' || e.button === 'right'));
    ok('keys_held_across_the_pause_never_reach_the_game_again', gi.length === 0, gi); }
  // a controller disconnected while A is held: the game is told A was released, nothing stays pressed; connected again, it plays at once
  { await js('CP_TRACE.length=0'); await pad('a', true); await sleep(300); let gi = (await trace()).filter(e => e.ev === 'game_input' && e.button === 'a');
    ok('pad_a_reaches_the_game', gi.some(e => e.down === 1), gi);
    await js(`window.__pads=[]`); await sleep(400); gi = (await trace()).filter(e => e.ev === 'game_input' && e.button === 'a');
    ok('disconnect_while_held_releases_it', gi.some(e => e.down === 0), gi);
    await pad('a', false); await js(`window.__pads=[window.__pad]`); await sleep(300); await js('CP_TRACE.length=0'); await tap('b', 120);
    gi = (await trace()).filter(e => e.ev === 'game_input' && e.button === 'b'); ok('reconnected_controller_plays_at_once', gi.some(e => e.down === 1), gi); }
  if (ATTACH) throw 'done';   // a real app: the touch part runs in headless Edge only (it reloads the page as a touch screen)
  // ---- touch: a new page with touch emulated (the touch controls show on a touch screen) ----
  await cdp('Emulation.setTouchEmulationEnabled', {enabled: true, maxTouchPoints: 5});
  await cdp('Emulation.setEmulatedMedia', {features: [{name: 'pointer', value: 'coarse'}, {name: 'any-pointer', value: 'coarse'}]}).catch(() => {});
  await js(`window.__pads.length=0`).catch(() => {});
  await cdp('Page.navigate', {url: `http://127.0.0.1:${SRV}/game.html?touch`}); await sleep(500);
  await js(`window.__pads.length=0`);
  await until(`!document.getElementById('splash').hidden||(typeof CCSPLAY!=='undefined'&&CCSPLAY.running())`, 30000, 'splash (touch)');
  const touch = async (type, pts) => cdp('Input.dispatchTouchEvent', {type, touchPoints: pts.map((p, i) => ({x: p[0], y: p[1], id: p[2] ?? i + 1, radiusX: 4, radiusY: 4, force: 1}))});
  if (await js(`!document.getElementById('splash').hidden`)) { await touch('touchStart', [[640, 400]]); await touch('touchEnd', []); }
  await until(`typeof CCSPLAY!=='undefined'&&CCSPLAY.running()&&CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 60000, 'start choices (touch)'); await sleep(500);
  { const coarse = await js(`matchMedia('(pointer:coarse)').matches`); ok('touch_controls_shown_on_a_touch_screen', coarse && await js(`getComputedStyle(document.querySelector('.cptouch')).display!=='none'`), coarse);
    await shot('14-touch-start-choices');
    const p = await js(`[...document.querySelectorAll('.cpprompts .cpic')].map(x=>x.dataset.control+':'+x.className)`); log.prompts_touch = p;
    ok('touch_prompts_use_nes_pictures', p.length && p.every(x => /cpic-nes/.test(x)) && p.some(x => x.startsWith('touch-a')), p); }
  // the start choices by touch on the menu itself (a tap on Start New Game)
  { const lay = await js(`(()=>{ const c=document.querySelector('.cpmenu').getBoundingClientRect(); return {x:c.left, y:c.top, k:c.width/1280}; })()`);
    await js(`CCSPLAY.running()&&(CPL.s.layout=1)`); }
  // A by the touch controls on the start choices' highlighted Start New Game
  const rect = sel => js(`(()=>{ const r=document.querySelector(${JSON.stringify(sel)}).getBoundingClientRect(); return [r.left+r.width/2, r.top+r.height/2, r.width, r.height]; })()`);
  { const a = await rect('.cpab b[data-k=a]'); await touch('touchStart', [[a[0], a[1]]]); await sleep(80); await touch('touchEnd', []); }
  await until(`CCSPLAY.view()===1`, 20000, 'playing (touch)'); await sleep(600);
  { await js('CP_TRACE.length=0'); const a = await rect('.cpab b[data-k=a]'), b = await rect('.cpab b[data-k=b]');
    await touch('touchStart', [[a[0], a[1], 1], [b[0], b[1], 2]]); await sleep(200); await shot('15-touch-a-b');
    let gi = (await trace()).filter(e => e.ev === 'game_input' && e.down === 1); const fa = gi.find(e => e.button === 'a'), fb = gi.find(e => e.button === 'b');
    ok('two_fingers_a_and_b_together', fa && fb && Math.abs(fa.frame - fb.frame) <= 1, gi);
    await touch('touchMove', [[a[0] + a[2] * 3, a[1] - a[3] * 3, 1], [b[0], b[1], 2]]); await sleep(200);   // finger 1 slides off A
    gi = (await trace()).filter(e => e.ev === 'game_input'); ok('finger_sliding_off_a_releases_it_b_stays', gi.some(e => e.button === 'a' && e.down === 0) && !gi.some(e => e.button === 'b' && e.down === 0), gi);
    await touch('touchCancel', []); await sleep(200); gi = (await trace()).filter(e => e.ev === 'game_input');
    ok('canceled_touch_releases_everything', gi.some(e => e.button === 'b' && e.down === 0) && (await js('Object.keys(CPI.touch).length')) === 0, gi); }
  { await js('CP_TRACE.length=0'); const d = await rect('.cpdpad'); const r = d[2] * 0.36;
    await touch('touchStart', [[d[0] + r * 0.7071, d[1] - r * 0.7071]]); await sleep(200);   // up and to the right
    const gi = (await trace()).filter(e => e.ev === 'game_input' && e.down === 1); ok('dpad_diagonal_up_right', gi.some(e => e.button === 'up') && gi.some(e => e.button === 'right'), gi);
    await touch('touchEnd', []); await sleep(200); }
  { await js('CP_TRACE.length=0'); const s1 = await rect('.cpss b[data-k=select]'), s2 = await rect('.cpss b[data-k=start]');
    await touch('touchStart', [[s1[0], s1[1], 1], [s2[0], s2[1], 2]]); await sleep(600); await shot('16-touch-hold');
    const over = await js(`!document.querySelector('.cpover').hidden`), gi = (await trace()).filter(e => e.ev === 'game_input' && e.down === 1);
    ok('touch_select_start_reach_the_game_while_held_with_the_note', over && gi.some(e => e.button === 'select') && gi.some(e => e.button === 'start'), {over, gi});
    await touch('touchEnd', []); await sleep(300); ok('released_early_the_game_goes_on', (await view()) === 1); }
  { await js(`document.querySelector('.cpx').click()`); await until(`CCSPLAY.view()===0`, 5000, 'menu by X'); ok('touch_x_opens_the_game_menu', true); await shot('17-touch-x-menu'); }
} catch (e) { if (e !== 'done') ok('bench_ran', false, String(e && e.stack || e)); }
fs.writeFileSync(path.join(OUT, 'page-log.json'), JSON.stringify(Object.assign(log, {trace_tail: await js('CP_TRACE.slice(-80)').catch(() => null)}), null, 1));
// the whole browser closes (its own processes too), never any other Edge window
if (!ATTACH) try { const v = await (await fetch(`http://127.0.0.1:${DBG}/json/version`)).json(); const bw = new WebSocket(v.webSocketDebuggerUrl); await new Promise(r => bw.addEventListener('open', r)); bw.send(JSON.stringify({id: 1, method: 'Browser.close'})); await sleep(1500); } catch (e) {}
// the browser itself is closed (Edge's launcher detaches at once, so ending it alone would leave the browser running); never a running app's
if (!ATTACH) try { const v = await (await fetch(`http://127.0.0.1:${DBG}/json/version`)).json(); const b = new WebSocket(v.webSocketDebuggerUrl);
  await new Promise(r => b.addEventListener('open', r)); b.send(JSON.stringify({id: 1, method: 'Browser.close'})); await sleep(800); try { b.close(); } catch (e) {} } catch (e) {}
try { ws.close(); } catch (e) {} edge.kill(); if (!ATTACH) srv.close();
const n = checks.filter(c => c[1]).length; console.log(`RESULT: ${n === checks.length ? 'PASS' : 'FAIL'} (${n}/${checks.length} checks)`);
fs.writeFileSync(path.join(OUT, 'result.json'), JSON.stringify({checks, pass: n === checks.length}, null, 1));
process.exit(n === checks.length ? 0 : 1);
