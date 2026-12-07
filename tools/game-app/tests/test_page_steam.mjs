// The fixed-game page of the Steam edition in headless Microsoft Edge, against a stand-in host the test drives (no Electron, no helper,
// no Steam): the account decides before any save is read; the approved account message; the save area bound to the account's edition;
// Steam Input's controllers as the only controllers while they are reported (no press twice), their remaps in the pictures, everything
// let go when they go; a paused account holds the game under its screen, and closing then is asked first.
//   node test_page_steam.mjs --edge <msedge.exe> --app <a built Steam-edition app folder> --out <new scratch folder>     exit 0 = PASS
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
import fs from 'node:fs'; import path from 'node:path'; import http from 'node:http'; import net from 'node:net'; import {spawn} from 'node:child_process';
const arg = k => { const i = process.argv.indexOf('--' + k); return i > 0 ? process.argv[i + 1] : null; };
const EDGE = arg('edge'), APP = arg('app'), OUT = arg('out');
if (!EDGE || !APP || !OUT) { console.error('use: --edge <msedge.exe> --app <built Steam-edition app folder> --out <new folder>'); process.exit(2); }
fs.mkdirSync(OUT, {recursive: true});
const PAGE = path.join(APP, 'resources', 'app', 'page'), GAME = path.join(APP, 'resources', 'game');
const pkg = JSON.parse(fs.readFileSync(path.join(GAME, 'package.json'), 'utf8'));
const info = JSON.parse(fs.readFileSync(path.join(GAME, pkg.presentation.ccs_info), 'utf8'));
const TEXT = JSON.parse(fs.readFileSync(path.join(PAGE, 'steam-text.json'), 'utf8')).text;
const checks = []; const ok = (k, v, d) => { checks.push([k, !!v]); console.log((v ? 'PASS ' : 'FAIL ') + k + (!v && d !== undefined ? '  (' + JSON.stringify(d).slice(0, 400) + ')' : '')); };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const TYPES = {'.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.wasm': 'application/wasm', '.json': 'application/json', '.png': 'image/png', '.txt': 'text/plain', '.md': 'text/plain'};
const srv = http.createServer((q, r) => { const u = decodeURIComponent(new URL(q.url, 'http://x').pathname);
  const send = (b, t) => { r.writeHead(200, {'content-type': t || 'application/octet-stream', 'cache-control': 'no-store'}); r.end(b); };
  if (u === '/game/manifest.json') return send(JSON.stringify({manifest: pkg, info, mode: 'steam', site_link: false}), 'application/json');
  if (u === '/game/rom') return send(fs.readFileSync(path.join(GAME, pkg.rom.path)));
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
const PLAYER = '76561198000000001';
// the stand-in host: a memory store (counting every call), and the Steam bridge the test drives through window.__steam
// The host's controller state starts as snap (before the page subscribes, as a controller connected before the window opened); padsNow
// answers with the state as it is when asked, after delay ms; W.__steam.emit(p) is a change (numbered with the next seq)
const HOST = (first, snap = null, delay = 0) => `(()=>{ const files=new Map(), W=window; W.__quit=0; W.__calls=0; W.__dropped=0;
  const S={acc:null, pads:null, first:${JSON.stringify(first)}, held:0, seq:0, now:null, asked:0}; W.__steam=S;
  S.set=p=>{ S.seq++; S.now=Object.assign({actions:${JSON.stringify(['up', 'down', 'left', 'right', 'a', 'b', 'select', 'start', 'menu'])}, seq:S.seq}, p); return S.now; };
  S.emit=p=>{ const v=S.set(p); if(S.pads) S.pads(v); return v.seq; };
  ${snap ? `S.set(${JSON.stringify(snap)});` : ''}
  const padsNow=()=>{ S.asked++; const v=S.now; return new Promise(r=>setTimeout(()=>r(v), ${delay})); };
  const host={kind:'bench', edition:'steam', gameBase:'game/',
    storeList:async()=>{ W.__calls++; return [...files].map(([p,b])=>({path:p,size:b.length})); }, storeLimits:async()=>{ W.__calls++; return {files:4000, bytes:268435456}; },
    storeGet:async p=>{ W.__calls++; return files.has(p)?{path:p, bytes:files.get(p).slice()}:undefined; },
    storeApply:async j=>{ W.__calls++; if(j.op==='put') files.set(j.p, new Uint8Array(j.bytes)); else if(j.op==='del') files.delete(j.p); else if(j.op==='move'){ const b=files.get(j.p); files.delete(j.p); files.set(j.to, b); } return true; },
    quit:async()=>{ W.__quit++; }, onCloseRequested:f=>{ W.__close=f; }, closeState:s=>{ (W.__closeStates=W.__closeStates||[]).push(s); },
    runtimeNotice:'This stand-in host has no browser engine of its own.',
    steam:{account:async()=>{ const v=S.first; if(S.lossAfterAnswer) setTimeout(()=>S.acc&&S.acc(S.lossAfterAnswer), 0); return v; }, onAccount:f=>{ S.acc=f; }, onPads:f=>{ S.pads=f; }, padsNow,
      held:async()=>S.held, dropHeld:async()=>{ W.__dropped++; S.held=0; return 0; },
      // the one save folder: the confirmed account's (this bench's memory store), or Guest's (the Guest bench, test_page_guest.mjs)
      useAccount:async()=>S.first.state==='confirmed'&&S.first.account?{ok:true, account:{name:S.first.account.name, steamId:S.first.account.steamId}}:{ok:false, state:S.first.state},
      useGuest:async()=>({ok:true}), guestOpen:async()=>({ok:true, absent:true})}};
  W.__files=files; Object.defineProperty(W,'ccsHost',{value:host});
  W.__pad={index:0, id:'Xbox 360 Controller (XInput STANDARD GAMEPAD Vendor: 045e Product: 028e)', mapping:'standard', connected:true, timestamp:1, buttons:Array.from({length:17},()=>({pressed:false,touched:false,value:0})), axes:[0,0,0,0]};
  W.__pads=[W.__pad]; Object.defineProperty(W.navigator,'getGamepads',{configurable:true,value:()=>W.__pads.slice()}); })();`;
let script = null;
async function open(first, snap, delay, extra = '') {
  await cdp('Page.enable'); await cdp('Runtime.enable'); await cdp('Emulation.setFocusEmulationEnabled', {enabled: true});   // headless: the page counts as in front
  if (script) await cdp('Page.removeScriptToEvaluateOnNewDocument', {identifier: script});
  script = (await cdp('Page.addScriptToEvaluateOnNewDocument', {source: HOST(first, snap, delay) + extra})).identifier;
  await cdp('Page.navigate', {url: `http://127.0.0.1:${SRV}/game.html`});
  await until(`!!window.ccsHost && !!document.getElementById('splash')`, 10000, 'page');
}
const textNow = () => js('document.body.innerText');
const ACTIONS = ['up', 'down', 'left', 'right', 'a', 'b', 'select', 'start', 'menu'];
const BIND = Object.fromEntries(ACTIONS.map(a => [a, {a: ['face-east'], b: ['face-south'], select: ['view'], start: ['menu'], menu: ['l4']}[a] || ['dpad-' + a]]));
const pads = (list, active = list.length ? list[0].h : '0', input = 'ready') => js(`window.__steam.emit(${JSON.stringify({input, active, list})})`);
const deck = (b = 0, bind = BIND) => [{h: '1a', profile: 'steam-deck', bind, bits: b}];
// a press and release of Steam actions, timed inside the page
const steamTap = async (names, ms = 90) => { await js(`(()=>{ const S=window.__steam, p=JSON.parse(JSON.stringify(S.now)); p.list[0].bits=${bits(...names)}; delete p.seq; S.emit(p);
  setTimeout(()=>{ const q=JSON.parse(JSON.stringify(S.now)); q.list[0].bits=0; delete q.seq; S.emit(q); }, ${ms}); return 1; })()`); await sleep(ms + 150); };
const frames = () => js('CCSPLAY.debug().frames');
const view = () => js('CCSPLAY.view()');
const advancing = async (ms = 700) => { const f0 = await frames(); await sleep(ms); return (await frames()) - f0; };
// the start choices: move to Start New Game by the Steam controller's own Down and choose it with its A
async function startGame() {
  await until(`CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 30000, 'start choices');
  const t = await js('CP_TRACE.slice()'), m = t.filter(e => e.ev === 'menu_items').pop(); const i = m.items.findIndex(x => x[0].startsWith('Start New Game'));
  let f = m.focus; while (f !== i) { f = (f + 1) % m.items.length; if (m.items[f][2]) await steamTap(['down']); }
  await steamTap(['a']); await until(`CCSPLAY.view()===1`, 20000, 'playing');
}
const bits = (...names) => names.reduce((v, n) => v | (1 << ACTIONS.indexOf(n)), 0);
const account = v => js(`window.__steam.acc(${JSON.stringify(v)}), 1`);
const confirmed = {state: 'confirmed', why: null, account: {name: 'Player One', steamId: PLAYER}, loggedOn: true};

try {
  // 1. no confirmed account: the approved message, nothing read or written, the page ends
  await open({state: 'unconfirmed', why: 'not-from-steam', account: null});
  await until(`document.body.innerText.includes(${JSON.stringify(TEXT.account_message.text.replace('{game}', pkg.game.title))})`, 15000, 'account message');
  await shot('01-account-message');
  ok('unconfirmed: the approved account message, with the game\'s own name', true);
  ok('unconfirmed: nothing in the save store was read or written', (await js('window.__calls')) === 0, await js('window.__calls'));
  await js(`window.dispatchEvent(new KeyboardEvent('keydown', {key: 'Escape'})), 1`); await until('window.__quit>0', 5000, 'quit');
  ok('unconfirmed: closing the message (its Back) ends the page', true);
  await open({state: 'unconfirmed', why: 'wrong-app', account: null});
  await until(`document.body.innerText.includes(${JSON.stringify(TEXT.wrong_app.text.replace('{game}', pkg.game.title))})`, 15000, 'wrong app');
  ok('wrong App ID: its own message (draft wording)', (await js('window.__calls')) === 0);

  // 1b. controllers at startup: a Steam controller connected before the window opened, idle, is there from the first screen (the
  // splash and the account message), and the prompts show its own binding, not keyboard keys
  if (!process.argv.includes('--skip-startup')) {   // (--skip-startup: the later sections alone, e.g. against a build without the startup state)
  // the picture of the A action's prompt ("Select"; the row also has Choose and the Back choice's own prompt)
  const msgPic = `(()=>{ const e=[...document.querySelectorAll('.cpui .cpui-prompts .cpprompt')].find(x=>x.querySelector('.cpprompt-words').textContent==='Select'); const p=e&&e.querySelector('.cpic'); return p?{control:p.dataset.control, deck:p.classList.contains('cpic-steam-deck')}:null; })()`;
  const msgText = JSON.stringify(TEXT.account_message.text.replace('{game}', pkg.game.title));
  await open({state: 'unconfirmed', why: 'not-from-steam', account: null}, {input: 'ready', active: '1a', list: deck(0)});
  await until(`!document.getElementById('splash').hidden`, 10000, 'splash');
  ok('startup: the Steam controller connected before the window is a controller during the splash', await js(`CCSPLAY.pads(window).length===1&&!!CCSPLAY.pads(window)[0].steam`));
  await until(`document.body.innerText.includes(${msgText})`, 15000, 'account message');
  let pic = await js(msgPic);
  ok('startup: the first prompt shows the Steam binding of the controller, drawn as a Steam Deck control (no keyboard key)', pic && pic.control === 'face-east' && pic.deck, pic);
  ok('startup: the host\'s state was asked for once', (await js('window.__steam.asked')) === 1);
  // an older snapshot never replaces a newer change: the answer is slow (600 ms) and a remap arrives before it
  await open({state: 'unconfirmed', why: 'not-from-steam', account: null}, {input: 'ready', active: '1a', list: deck(0)}, 600,
    // the remap is made once the page has subscribed and asked (its slow answer still on the way), never at a fixed time that a slower load could miss
    `{ const t=setInterval(()=>{ const S=window.__steam; if(!S||!S.pads||!S.asked) return; clearInterval(t); S.emit({input:'ready', active:'1a', list:[{h:'1a', profile:'steam-deck', bind:Object.assign(${JSON.stringify(BIND)}, {a:['r4']}), bits:0}]}); }, 5); }`);
  await until(`document.body.innerText.includes(${msgText})`, 15000, 'account message 2'); await sleep(700);
  pic = await js(msgPic);
  ok('startup: a remap during startup wins over the older snapshot that arrives after it', pic && pic.control === 'r4', pic);
  // a button already held at startup: it never answers the first screen; released and pressed again, it does
  await open({state: 'unconfirmed', why: 'not-from-steam', account: null}, {input: 'ready', active: '1a', list: deck(bits('a'))});
  await until(`document.body.innerText.includes(${msgText})`, 15000, 'account message 3'); await sleep(900);
  ok('startup: a held A does not answer the account message', (await js('window.__quit')) === 0);
  await pads(deck(0)); await sleep(200); await steamTap(['a']); await until(`[...document.querySelectorAll('.cpui h1')].some(h=>h.textContent===${JSON.stringify(TEXT.guest_warning.title)})`, 5000, 'answered by Steam A');
  ok('startup: released and pressed again, the Steam A answers it (PLAY AS GUEST: its warning)', true);
  // the helper stopping, and Steam Input not ready: Steam's controllers go, nothing stays held, the browser's controllers count
  await open({state: 'unconfirmed', why: 'not-from-steam', account: null}, {input: 'ready', active: '1a', list: deck(bits('up'))});
  await until(`document.body.innerText.includes(${msgText})`, 15000, 'account message 4');
  await pads([], '0', null); await sleep(150);
  ok('startup: the helper stopped: no Steam controller, nothing held, the browser controller counts', await js(`(()=>{ const p=CCSPLAY.pads(window), n=CCSPLAY.padNav(window); return p.length===1&&!p[0].steam&&!n.up; })()`));
  await pads(deck(bits('up')), '1a', 'unconfigured'); await sleep(150);
  ok('startup: Steam Input not set up for the game: its reports are not used as controllers', await js(`(()=>{ const p=CCSPLAY.pads(window), n=CCSPLAY.padNav(window); return p.length===1&&!p[0].steam&&!n.up; })()`));
  }

  // 2. a confirmed account: the save area is that account's edition
  await open(confirmed);
  await until('typeof CCSPLAY!=="undefined"&&CCSPLAY.running()', 30000, 'game running');
  // the start menu's button prompts sit where the player put them (the bottom of its panel), never in the page's flow over the menu
  await until(`(()=>{ const b=document.querySelector('.cpprompts'); return b&&!b.hidden&&b.childElementCount>0; })()`, 15000, 'menu prompts');
  await sleep(500);
  const pr = await js(`(()=>{ const b=document.querySelector('.cpprompts'), r=b.getBoundingClientRect(), s=document.querySelector('.cpmenu:not([hidden])')||document.querySelector('.cpgame'), q=s.getBoundingClientRect();
    return {top:b.style.top, vis:getComputedStyle(b).visibility, rel:(r.top-q.top)/q.height, rb:r.bottom, qb:q.bottom}; })()`);
  ok('the start menu\'s prompts have their place, in the lower part of the picture', pr.top !== '' && pr.vis !== 'hidden' && pr.rel > 0.6 && pr.rb <= pr.qb + 1, pr);
  await shot('01b-start-menu');
  const mark = await js(`(()=>{ const m=document.querySelector('.cpbrand.cpbrand-on'); if(!m) return null; const r=m.getBoundingClientRect();
    const cs=getComputedStyle(m), px=k=>parseFloat(cs[k])||0, pad=Math.min(px('paddingTop'),px('paddingRight'),px('paddingBottom'),px('paddingLeft'));
      return {w:r.width-px('paddingLeft')-px('paddingRight'), h:r.height-px('paddingTop')-px('paddingBottom'), pad, radius:px('borderTopRightRadius'), clip:cs.backgroundClip, shownText:[...m.querySelectorAll('*')].filter(e=>getComputedStyle(e).display!=='none').map(e=>e.textContent)}; })()`);
  ok('the CCS mark is the wordmark picture alone (none of the player\'s text mark shows through it)', mark && mark.w === 96 && mark.h === 23 && mark.shownText.length === 0 && mark.radius <= mark.pad && mark.clip === 'content-box', mark);
  const root = await js(`(()=>{ const b=window.__files.get('/data/ccs-root.json'); return b?JSON.parse(new TextDecoder().decode(b)):null; })()`);
  ok('confirmed: the save area is bound to the account\'s own edition', root && root.edition === 'steam:' + PLAYER, root);

  // 3. Steam Input's controllers: the only controllers while reported; the remap in the pictures; let go when they go
  await pads([{h: '1a', profile: 'steam-deck', bind: BIND, bits: bits('a')}]);
  await sleep(100);
  const nav1 = await js('CCSPLAY.padNav(window)'), act1 = await js('CCSPLAY.activeInput()');
  ok('Steam Input: A held arrives as A', nav1.a === true && nav1.b === false, nav1);
  ok('Steam Input: the controller in use is Steam\'s, with its type', act1.kind === 'steam' && act1.profile === 'steam-deck', act1);
  await js(`(()=>{ const p=window.__pad; p.buttons[1]={pressed:true,touched:true,value:1}; p.buttons[0]={pressed:true,touched:true,value:1}; p.timestamp++; return 1; })()`);
  await sleep(100);
  const nav2 = await js('CCSPLAY.padNav(window)'), list2 = await js('CCSPLAY.pads(window).map(p=>p.steam?p.steam.profile:"browser")');
  ok('no press twice: the browser\'s own view of a controller is set aside while Steam Input reports one', nav2.b === false && list2.join() === 'steam-deck', {nav2, list2});
  await pads([{h: '1a', profile: 'steam-deck', bind: Object.assign({}, BIND, {a: ['r4']}), bits: 0}]); await sleep(100);
  ok('a remap: the pictures show the new binding', JSON.stringify(await js(`CCSUI.bindingsFor('a')`)) === '["r4"]', await js(`CCSUI.bindingsFor('a')`));
  await pads([{h: '1a', profile: 'xbox', bind: BIND, bits: bits('up', 'b')}]); await sleep(100);
  ok('held directions and buttons', (await js('CCSPLAY.padNav(window)')).up === true);
  await pads([], '0'); await sleep(100);
  await js(`(()=>{ const p=window.__pad; p.buttons[0]={pressed:false,touched:false,value:0}; p.buttons[1]={pressed:false,touched:false,value:0}; p.timestamp++; return 1; })()`); await sleep(100);
  const nav3 = await js('CCSPLAY.padNav(window)');
  ok('Steam\'s controllers gone: what they held is let go, the browser\'s controllers count again', !nav3.up && !nav3.b && (await js('CCSPLAY.pads(window).length')) === 1, nav3);

  // 3b. the account paused during actual play: the emulation stops (its own menu, under the account screen); the same account back and
  // the game that was playing goes on, frames advancing again; a button held meanwhile is not pressed into the game
  const paused = why => account({state: 'paused', why, account: confirmed.account, loggedOn: true});
  await pads(deck(0)); await sleep(100); await startGame();
  ok('play: the game runs (frames advance)', (await advancing()) > 20);
  await paused('other-account'); await until(`!!document.querySelector('.cpui')`, 5000, 'pause screen (play)');
  await until('CCSPLAY.view()===0', 3000, 'its menu');
  ok('play: paused, the emulation stops', (await advancing(600)) <= 1);
  await pads(deck(bits('right'))); await js('CP_TRACE.length=0');
  await account(confirmed); await until(`!document.querySelector('.cpui')`, 5000, 'pause screen gone (play)');
  await until('CCSPLAY.view()===1', 3000, 'playing again');
  ok('play: the same account back, the game goes on (view 1, frames advance)', (await advancing()) > 20);
  ok('play: it went on by the menu\'s own way back to the game (no button press made up)', await js(`CP_TRACE.some(e=>e.ev==='hold_resumed')&&CP_TRACE.some(e=>e.ev==='panel_closed'&&e.how===2)`));
  await pads(deck(0)); await sleep(100);
  // repeated losses and returns in quick succession
  for (let i = 0; i < 3; i++) { await paused('unconfirmed'); await sleep(60); await account(confirmed); await sleep(60); }
  await until(`!document.querySelector('.cpui')&&CCSPLAY.view()===1`, 4000, 'playing after repeated losses');
  ok('play: after repeated losses and returns the game is playing', (await advancing()) > 20);
  // a menu that was already open stays open
  await js('CCSPLAY.menu(), 1'); await until('CCSPLAY.view()===0', 3000, 'menu open');
  await paused('unconfirmed'); await until(`!!document.querySelector('.cpui')`, 5000, 'pause over menu'); await account(confirmed); await until(`!document.querySelector('.cpui')`, 5000, 'pause gone over menu');
  await sleep(800); ok('play: a menu open before the pause stays open after it', (await view()) === 0 && (await advancing(500)) <= 1);
  await steamTap(['menu']); await until('CCSPLAY.view()===1', 3000, 'back to play by its menu button');
  // a shared screen that was already open stays open
  await js('CCSPLAY.openInfo(), 1'); await until('CCSPLAY.panelOpen()===1&&!!document.querySelector(".cpui")', 5000, 'information screen');
  await paused('unconfirmed'); await until(`document.querySelectorAll('.cpui').length===2`, 5000, 'pause over the information screen');
  await account(confirmed); await until(`document.querySelectorAll('.cpui').length===1`, 5000, 'pause gone over the information screen'); await sleep(600);
  ok('play: a shared screen open before the pause stays open after it', (await js('CCSPLAY.panelOpen()')) === 1 && (await view()) === 0);
  await steamTap(['b']); await until('CCSPLAY.panelOpen()===0&&CCSPLAY.view()===1', 5000, 'back to play from the information screen');
  // the same account back while the close question is open: the question answers its Back, the game goes on, nothing closes
  await paused('unconfirmed'); await until(`!!document.querySelector('.cpui')`, 5000, 'pause (close)'); await js('window.__closeStates=[]; window.__close(), 1');
  await until(`!!document.querySelector('.cpui-ask')`, 5000, 'close question (return)');
  await account(confirmed); await until(`!document.querySelector('.cpui')`, 5000, 'question and pause gone');
  await until('CCSPLAY.view()===1', 3000, 'playing after the question');
  ok('play: the account back during the close question: it closes as Back, the game goes on, nothing ends', (await js('window.__quit')) === 0 && (await js('window.__dropped')) === 0
    && JSON.stringify(await js('window.__closeStates')) === '["asked","kept"]' && (await advancing()) > 20, await js('window.__closeStates'));

  // 4. the account paused: the game holds still under its screen; the same account back resumes it
  await account({state: 'paused', why: 'other-account', account: confirmed.account, loggedOn: true});
  await until(`document.body.innerText.includes('different account')`, 5000, 'pause screen');
  await shot('02-paused-other-account');
  ok('paused (another account): its screen, with the Steam ID shown', (await textNow()).includes(PLAYER));
  ok('paused: the game holds still', await js('CPL.s&&CPL.s.blocked===true'));
  await account(confirmed); await until(`!document.querySelector('.cpui')`, 5000, 'pause screen gone');
  ok('the same account back: the screen goes, the game goes on', await js('CPL.s&&CPL.s.blocked===false'));
  await account({state: 'paused', why: 'unconfirmed', account: confirmed.account, loggedOn: false});
  await until(`document.body.innerText.includes(${JSON.stringify(TEXT.paused_unconfirmed.title)})`, 5000, 'pause screen 2');
  // the window's X while paused: asked first, KEEP WAITING is where the focus starts
  await js('window.__close(), 1');
  await until(`document.body.innerText.includes(${JSON.stringify(TEXT.close_paused.title)})`, 5000, 'close question');
  await shot('03-close-paused');
  const focus = await js(`document.querySelector('.cpui-ask .cpui-choice.focus')?.textContent`);
  ok('closing while paused is asked first, the focus on KEEP WAITING', focus === TEXT.close_paused.keep, focus);
  await js(`[...document.querySelectorAll('.cpui-ask .cpui-choice')].find(b=>b.textContent===${JSON.stringify(TEXT.close_paused.keep)}).click(), 1`); await sleep(200);
  ok('KEEP WAITING: still paused, nothing ended', (await js('window.__quit')) === 0 && (await js('window.__dropped')) === 0 && (await textNow()).includes(TEXT.paused_unconfirmed.title));
  await js(`[...document.querySelectorAll('.cpui .cpui-choice')].find(b=>b.textContent===${JSON.stringify(TEXT.close_paused.button)}).click(), 1`);
  await until(`!!document.querySelector('.cpui-ask')`, 5000, 'question again');
  await js(`[...document.querySelectorAll('.cpui-ask .cpui-choice')].find(b=>b.textContent===${JSON.stringify(TEXT.close_paused.close)}).click(), 1`);
  await until('window.__quit>0', 5000, 'quit');
  ok('CLOSE WITHOUT SAVING: what waits is let go, then the page ends', (await js('window.__dropped')) === 1);

  // 5. the account lost while the game is still starting (just after Steam answered): the game starts held, its start choices stay as
  // they are; the same account back and they work again
  await open(confirmed, {input: 'ready', active: '1a', list: deck(0)}, 0, `window.__steam.lossAfterAnswer=${JSON.stringify({state: 'paused', why: 'unconfirmed', account: confirmed.account, loggedOn: true})};`);
  await until('typeof CCSPLAY!=="undefined"&&CCSPLAY.running()', 30000, 'game running (loss at start)');
  await until(`CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 30000, 'start choices (loss at start)');
  ok('startup loss: the game starts held, under the account screen', await js(`CPL.s.blocked===true&&!!document.querySelector('.cpui')`));
  await steamTap(['a']); await sleep(500);
  ok('startup loss: nothing reaches the held start choices', (await view()) === 0 && (await advancing(500)) <= 1);
  await account(confirmed); await until(`!document.querySelector('.cpui')`, 5000, 'pause gone (loss at start)'); await sleep(600);
  ok('startup loss: the same account back, the start choices are as they were', (await view()) === 0 && await js('CPL.s.blocked===false'));
  await startGame();
  ok('startup loss: then the game starts and runs', (await advancing()) > 20);
} catch (e) { ok('the run finished', false, String(e && e.stack || e)); await shot('99-failure'); }
// the browser itself is closed (Edge's launcher detaches at once, so ending it alone would leave the browser running)
try { const v = await (await fetch(`http://127.0.0.1:${DBG}/json/version`)).json(); const b = new WebSocket(v.webSocketDebuggerUrl);
  await new Promise(r => b.addEventListener('open', r)); b.send(JSON.stringify({id: 1, method: 'Browser.close'})); await sleep(800); try { b.close(); } catch (e) {} } catch (e) {}
try { ws.close(); } catch (e) {} edge.kill(); srv.close();
const fail = checks.filter(c => !c[1]).length;
console.log(fail ? `FAIL ${fail} of ${checks.length}` : `PASS ${checks.length} of ${checks.length}`);
fs.writeFileSync(path.join(OUT, 'result.json'), JSON.stringify({checks}, null, 1));
process.exit(fail ? 1 : 0);
