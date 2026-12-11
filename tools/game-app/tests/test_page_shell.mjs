// The page side of the phone shells' bridge (shells/BRIDGE.md, host/web/web-host.js), in headless Microsoft Edge, with a JAVASCRIPT
// STAND-IN for the Android/iPhone shell: it posts one MessageChannel port to the page as a shell does and answers the bridge's requests
// with an in-memory store that applies the bridge's rules, and answers the two file-picker requests as a picker would (a file chosen, or
// the picker closed). It is not a phone and not the Java/Swift shells: their own checks are shells/android/run_checks.py (plain Java) and
// the built app's checks (build_android.py); the Swift shell is unbuilt here.
//   node test_page_shell.mjs --edge <msedge.exe> --www <a bundle built with --mode android> --out <new scratch folder>
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
import fs from 'node:fs'; import path from 'node:path'; import http from 'node:http'; import net from 'node:net'; import {spawn} from 'node:child_process'; import {createHash} from 'node:crypto';
const arg = k => { const i = process.argv.indexOf('--' + k); return i > 0 ? process.argv[i + 1] : null; };
const EDGE = arg('edge'), WWW = arg('www'), OUT = arg('out');
if (!EDGE || !WWW || !OUT) { console.error('use: --edge <msedge.exe> --www <android bundle> --out <new folder>'); process.exit(2); }
fs.mkdirSync(OUT, {recursive: true});
const checks = []; const ok = (k, v, d) => { checks.push([k, !!v]); console.log((v ? 'PASS ' : 'FAIL ') + k + (!v && d !== undefined ? '  (' + JSON.stringify(d).slice(0, 400) + ')' : '')); };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const TYPES = {'.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.wasm': 'application/wasm', '.json': 'application/json', '.png': 'image/png', '.txt': 'text/plain', '.md': 'text/plain'};
const asked = []; let ROM_OVERRIDE = null;
function madeUpBatteryRom() {   // a made-up test ROM (not a game): NROM with battery memory that its few instructions keep changing
  const prg = Buffer.alloc(16384, 0xEA), code = [0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xEE, 0x00, 0x60, 0x4C, 0x05, 0xC0, 0x40];
  Buffer.from(code).copy(prg, 0); prg.writeUInt16LE(0xC00B, 0x3FFA); prg.writeUInt16LE(0xC000, 0x3FFC); prg.writeUInt16LE(0xC00B, 0x3FFE);
  return Buffer.concat([Buffer.from([0x4E, 0x45, 0x53, 0x1A, 1, 1, 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0]), prg, Buffer.alloc(8192)]); }
const srv = http.createServer((q, r) => { let u = decodeURIComponent(new URL(q.url, 'http://x').pathname); asked.push(u); if (u.endsWith('/')) u += 'index.html';
  if (ROM_OVERRIDE && u === '/game/rom') { r.writeHead(200, {'content-type': 'application/octet-stream'}); return r.end(ROM_OVERRIDE); }
  if (ROM_OVERRIDE && u === '/game/manifest.json') { const j = JSON.parse(fs.readFileSync(path.join(WWW, 'game', 'manifest.json'), 'utf8')); j.manifest.rom.content_sha256 = createHash('sha256').update(ROM_OVERRIDE.subarray(16)).digest('hex');
    r.writeHead(200, {'content-type': 'application/json'}); return r.end(JSON.stringify(j)); }
  const f = path.join(WWW, u.replace(/^\/+/, '')); if (!f.startsWith(WWW) || !fs.existsSync(f) || fs.statSync(f).isDirectory()) { r.writeHead(404); return r.end(); }
  r.writeHead(200, {'content-type': TYPES[path.extname(f)] || 'application/octet-stream', 'cache-control': 'no-store'}); r.end(fs.readFileSync(f)); });
await new Promise(r => srv.listen(0, '127.0.0.1', r)); const BASE = `http://127.0.0.1:${srv.address().port}/`;
const freePort = () => new Promise(r => { const s = net.createServer(); s.listen(0, '127.0.0.1', () => { const p = s.address().port; s.close(() => r(p)); }); });
const DBG = await freePort();
const edge = spawn(EDGE, ['--headless=new', `--remote-debugging-port=${DBG}`, `--user-data-dir=${path.join(OUT, 'profile')}`, '--no-first-run', '--no-default-browser-check', '--disable-sync', '--window-size=1280,800',
  '--autoplay-policy=no-user-gesture-required', '--disable-background-timer-throttling', '--disable-renderer-backgrounding', 'about:blank'], {stdio: 'ignore'});
let ws, nextId = 1; const pending = new Map();
for (let i = 0; i < 100 && !ws; i++) { try { const l = await (await fetch(`http://127.0.0.1:${DBG}/json`)).json(); const t = l.find(x => x.type === 'page'); if (t) { ws = new WebSocket(t.webSocketDebuggerUrl); await new Promise(r => ws.addEventListener('open', r)); } } catch (e) {} if (!ws) await sleep(200); }
ws.addEventListener('message', m => { const d = JSON.parse(m.data); if (d.id && pending.has(d.id)) { pending.get(d.id)(d); pending.delete(d.id); } });
const cdp = (method, params = {}) => new Promise((res, rej) => { const id = nextId++; pending.set(id, d => d.error ? rej(new Error(method + ': ' + d.error.message)) : res(d.result)); ws.send(JSON.stringify({id, method, params})); });
const js = async e => { const r = await cdp('Runtime.evaluate', {expression: e, awaitPromise: true, returnByValue: true}); if (r.exceptionDetails) throw new Error(e.slice(0, 80) + ': ' + JSON.stringify(r.exceptionDetails).slice(0, 300)); return r.result.value; };
const until = async (e, ms = 20000, what) => { const t0 = Date.now(); for (;;) { const v = await js(e).catch(() => null); if (v) return v; if (Date.now() - t0 > ms) throw new Error('timed out: ' + (what || e.slice(0, 80))); await sleep(60); } };
const key = async code => { const vk = {Enter: 13, ArrowDown: 40, Escape: 27}[code] || 0; await cdp('Input.dispatchKeyEvent', {type: 'keyDown', code, key: code, windowsVirtualKeyCode: vk}); await sleep(80); await cdp('Input.dispatchKeyEvent', {type: 'keyUp', code, key: code, windowsVirtualKeyCode: vk}); await sleep(160); };
async function pick(label) { const m = await js(`CP_TRACE.filter(e=>e.ev==='menu_items').pop()`); const i = m.items.findIndex(x => x[0].startsWith(label)); if (i < 0) throw new Error('no item ' + label);
  let f = m.focus; while (f !== i) { f = (f + 1) % m.items.length; if (m.items[f][2]) await key('ArrowDown'); } await key('Enter'); }
// the stand-in shell: one port, posted once to the page after it loaded; an in-memory store with the bridge's rules
const SHELL = (opts = {}) => `(()=>{ const W=window, files=new Map(), seen=[]; let opened=null, held=null; W.__shell={files, seen, puts:[], refusePut:null, noise:false, silent:null, chooseExport:true, chooseImport:null, exported:null};
  const SEG=/^[A-Za-z0-9][A-Za-z0-9._-]*$/, ok=p=>typeof p==='string'&&p.startsWith('/data/')&&p.length<=400&&(s=>s.length>0&&s.length<=8&&s.every(x=>SEG.test(x)&&!x.endsWith('.')&&!x.endsWith('.writing')))(p.slice(6).split('/'));
  const answer=q=>{ seen.push(q.op); const no=(why,code)=>({id:q.id, ok:false, why, code});
    if(q.op==='open'){ if(!/^[a-z0-9][a-z0-9-]{0,47}$/.test(q.key||'')) return no('bad key','name'); if(opened&&opened!==q.key) return no('one game only','name'); opened=q.key; return {id:q.id, ok:true, value:null}; }
    if(!opened) return no('No save folder is open.','store');
    if(q.op==='limits') return {id:q.id, ok:true, value:{files:4000, bytes:268435456}};
    if(q.op==='list') return {id:q.id, ok:true, value:[...files].map(([p,b])=>({path:p, size:atob(b).length}))};
    if(q.op==='get'){ if(!ok(q.p)) return no('This save path is not one the player uses.','name'); return {id:q.id, ok:true, value:files.has(q.p)?files.get(q.p):null}; }
    if(q.op==='put'){ if(!ok(q.p)) return no('This save path is not one the player uses.','name'); if(W.__shell.refusePut&&W.__shell.refusePut.test(q.p)) return no('This app could not store it (IOException). The previous save is kept.','write'); files.set(q.p, q.b64); W.__shell.puts.push(q.p); return {id:q.id, ok:true, value:true}; }
    if(q.op==='del'){ if(!ok(q.p)) return no('This save path is not one the player uses.','name'); files.delete(q.p); return {id:q.id, ok:true, value:true}; }
    if(q.op==='move'){ if(!ok(q.p)||!ok(q.to)) return no('This save path is not one the player uses.','name'); if(!files.has(q.p)) return no('This save is not there.','missing'); if(files.has(q.to)) return no('A save with that name already exists.','exists'); files.set(q.to, files.get(q.p)); files.delete(q.p); return {id:q.id, ok:true, value:true}; }
    // the two picker requests, answered as the phone's document picker would end: a place or file chosen, or the picker closed
    if(q.op==='export'){ if(!W.__shell.chooseExport) return no('No place was chosen, so nothing was exported.','cancelled'); W.__shell.exported=q.b64; return {id:q.id, ok:true, value:{where:'the place you chose', name:'Saved progress.zip'}}; }
    if(q.op==='imports'){ const c=W.__shell.chooseImport; if(!c) return {id:q.id, ok:true, value:{where:'this phone', files:[]}}; held=c; return {id:q.id, ok:true, value:{where:'this phone', files:[{name:c.name, size:atob(c.b64).length}]}}; }
    if(q.op==='import-read'){ if(!held||held.name!==q.name) return no('That file is not chosen any more. Nothing was imported.','missing'); const b=held.b64; held=null; return {id:q.id, ok:true, value:b}; }
    if(q.op==='quit'){ W.__shell.quit=(W.__shell.quit||0)+1; return {id:q.id, ok:true, value:true}; }
    return no('Not a request this app answers.','name'); };
  ${opts.noPort ? '' : `addEventListener('load', ()=>{ const ch=new MessageChannel(); W.__shell.port=ch.port1; ch.port1.onmessage=e=>{ const q=JSON.parse(e.data); if(W.__shell.silent===q.op){ seen.push(q.op+' (not answered)'); return; }
      // answers that are not well formed come first when noise is on: the page must ignore them and still take the real answer
      if(W.__shell.noise) for(const n of ['not json', '[]', JSON.stringify({id:String(q.id), ok:true, value:'x'}), JSON.stringify({id:q.id, ok:'yes', value:'x'}), JSON.stringify({id:q.id+1000, ok:true})]) ch.port1.postMessage(n);
      setTimeout(()=>ch.port1.postMessage(JSON.stringify(answer(q))), q.op==='export'||q.op==='imports'?300:0); }; W.postMessage('ccs-bridge', '*', [ch.port2]); });`}
  })();`;
let script = null;
async function open(opts) { await cdp('Page.enable'); await cdp('Runtime.enable'); await cdp('Emulation.setFocusEmulationEnabled', {enabled: true});
  if (script) await cdp('Page.removeScriptToEvaluateOnNewDocument', {identifier: script}); script = (await cdp('Page.addScriptToEvaluateOnNewDocument', {source: SHELL(opts)})).identifier;
  await cdp('Page.navigate', {url: BASE + 'index.html?shell=android'}); await until(`!!document.getElementById('splash')`, 10000, 'page'); }
try {
  // 1. no port from the shell: the game does not start, nothing is read
  await open({noPort: true}); await until(`document.body.innerText.includes('could not reach its own storage')`, 15000, 'no port');
  ok('no port from the shell: "This app could not reach its own storage", the game does not start', !(await js('typeof CCSPLAY!=="undefined"&&CCSPLAY.running()')));
  // 2. with the port: the game's storage is the shell's (open first, with the package's storage key), the game runs, a slot is stored there
  await open(); await sleep(600); await key('Enter'); await until(`typeof CP_TRACE!=='undefined'&&CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 40000, 'start choices');
  const seen = await js('window.__shell.seen'); ok('the page opens the shell\'s store for this game first, then lists and reads through it', seen[0] === 'open' && seen.includes('list') && seen.includes('put'), seen.slice(0, 8));
  ok('no IndexedDB store is opened for the game in a shell', !(await js(`indexedDB.databases?indexedDB.databases().then(l=>l.some(d=>/^ccs-game:/.test(d.name))):false`)));
  await pick('Start New Game'); await until('CCSPLAY.view()===1', 20000, 'playing'); await sleep(800);
  await key('Escape'); await until('CCSPLAY.view()===0', 5000, 'menu'); await pick('Save to a Slot');
  await until(`CP_TRACE.filter(e=>e.ev==='menu_items').pop().items.some(x=>x[0].startsWith('Slot 1'))`, 5000, 'slots'); await pick('Slot 1');
  await until(`(()=>{ const m=CP_TRACE.filter(e=>e.ev==='menu').pop(); return m&&/Saved to Slot 1/.test(m.title); })()`, 10000, 'saved');
  ok('a slot save is stored by the shell (its own files)', (await js(`[...window.__shell.files.keys()].some(p=>/slot1\\.s000001\\.ccsstate$/.test(p))`)));
  // 3. the shell refuses a write: the player's own keep-open retry, nothing claimed saved
  await js(`window.__shell.refusePut=new RegExp('slot2[.]s[0-9]+[.]ccsstate$'), 1`);
  await pick('Keep Playing'); await until('CCSPLAY.view()===1', 5000, 'playing'); await key('Escape'); await until('CCSPLAY.view()===0', 5000, 'menu'); await pick('Save to a Slot');
  await until(`CP_TRACE.filter(e=>e.ev==='menu_items').pop().items.some(x=>x[0].startsWith('Slot 2'))`, 5000, 'slots 2'); await pick('Slot 2');
  await until(`(()=>{ const m=CP_TRACE.filter(e=>e.ev==='menu').pop(); return m&&/Was Not Saved/.test(m.title); })()`, 10000, 'not saved');
  const mt = await js(`CP_TRACE.filter(e=>e.ev==='menu').pop()`);
  ok('the shell\'s refusal: "Slot 2 Was Not Saved" with its reason, Try Again, the game still open', mt.title === 'Slot 2 Was Not Saved' && mt.text.includes('could not store it') && (await js('CCSPLAY.running()')), mt);
  await js('window.__shell.refusePut=null, 1'); await pick('Try Again');
  await until(`(()=>{ const m=CP_TRACE.filter(e=>e.ev==='menu').pop(); return m&&/Saved to Slot 2/.test(m.title); })()`, 10000, 'saved 2');
  ok('Try Again: stored by the shell', await js(`[...window.__shell.files.keys()].some(p=>/slot2\\.s[0-9]+\\.ccsstate$/.test(p))`));
  await pick('Keep Playing'); await until('CCSPLAY.view()===1', 5000, 'playing again');
  // 4. the shell's events: the app sent away (pauses), the system Back button (the game's close question)
  await js(`window.__shell.port.postMessage(JSON.stringify({event:'away'})), 1`); await until(`CP_TRACE.some(e=>e.ev==='focus_pause')`, 5000, 'away');
  ok('"away" from the shell: the game pauses ("Game Paused")', (await js(`CP_TRACE.filter(e=>e.ev==='menu').pop().title`)) === 'Game Paused');
  await window_focus(); await pick('Keep Playing'); await until('CCSPLAY.view()===1', 5000, 'playing after away');
  await js(`window.__shell.port.postMessage(JSON.stringify({event:'close-requested'})), 1`); await until('CCSPLAY.view()===0', 5000, 'close question');
  ok('Back from the shell: the game\'s own close question opens over the game (nothing ends by itself)', !(await js('window.__shell.quit||0')));
  await key('Escape'); await until('CCSPLAY.view()===1', 5000, 'back to the game');
  // 5. answers that are not well formed are ignored (the real answer still counts); a request the shell never answers is refused in time
  await js('window.__shell.noise=true, 1'); const listed = await js('ccsHost.storeList().then(l=>l.length)');
  ok('answers that are not well formed are ignored; the real answer still counts', listed === (await js('window.__shell.files.size')), listed);
  await js('window.__shell.noise=false, window.__shell.silent="limits", 1'); const t0 = Date.now();
  const unanswered = await js(`Promise.race([ccsHost.storeLimits().then(()=>'answered', e=>e.code), new Promise(r=>setTimeout(()=>r('still waiting after 70 s'), 70000))])`);
  ok('a request the shell never answers is refused after the time limit (nothing taken as done)', unanswered === 'timeout' && Date.now() - t0 >= 55000, {unanswered, ms: Date.now() - t0});
  await js('window.__shell.silent=null, 1');
  // 6. Saved Progress through the phone's document picker (stand-in): an export to the place chosen, or the picker closed; an import of the
  // file chosen (the one just exported), or the picker closed
  const screenBtn = async label => { await until(`[...document.querySelectorAll('.cpui .cpui-btn')].some(b=>b.textContent.startsWith(${JSON.stringify(label)}))`, 10000, label);
    await js(`[...document.querySelectorAll('.cpui .cpui-btn')].find(b=>b.textContent.startsWith(${JSON.stringify(label)})).click(), 1`); };
  await key('Escape'); await until('CCSPLAY.view()===0', 5000, 'menu'); await pick('Saved Progress');
  await screenBtn('Export Saved Progress'); await until(`document.body.innerText.includes('Saved Progress Exported')`, 10000, 'exported');
  ok('export: the picker\'s chosen place gets the saved progress ("written to the place you chose")', (await js(`document.body.innerText.includes('the place you chose')`)) && (await js(`atob(window.__shell.exported).slice(0,2)==='PK'`)));
  await screenBtn('CLOSE'); await js('window.__shell.chooseExport=false, 1'); await screenBtn('Export Saved Progress');
  await until(`document.body.innerText.includes('Saved Progress Was Not Exported')`, 10000, 'not exported');
  ok('export with the picker closed: "Saved Progress Was Not Exported", no place was chosen, nothing changed', await js(`document.body.innerText.includes('No place was chosen')`));
  await screenBtn('CLOSE'); await js('window.__shell.chooseImport=null, 1'); await screenBtn('Import Saved Progress');
  await until(`document.body.innerText.includes('No exported file was chosen. Choose Import again and select a file exported from Saved Progress.')`, 10000, 'no import');
  ok('import with the picker closed: nothing listed, nothing changed', true); await screenBtn('BACK');
  await js(`window.__shell.chooseImport={name:'Saved progress.zip', b64:window.__shell.exported}, 1`); await screenBtn('Import Saved Progress');
  await until(`[...document.querySelectorAll('.cpui .cpui-btn')].some(b=>b.textContent.startsWith('Saved progress.zip'))`, 10000, 'the chosen file offered');
  const shownText = await js(`[...document.querySelectorAll('.cpui')].map(e=>e.textContent).join(' | ')`);
  ok('import: the chosen file is offered ("Choose an exported file from this phone")', shownText.includes('Choose an exported file from this phone'), shownText.slice(-400));
  await screenBtn('Saved progress.zip'); await until(`document.body.innerText.includes('Saved Progress Imported')`, 10000, 'imported');
  ok('import of the chosen file: read once through the shell and checked by the shared model ("already here": the same saves)', await js(`document.body.innerText.includes('already here')||document.body.innerText.includes('added beside')`));
  // 7. the app sent away while a game with a battery-backed cartridge plays: its cartridge save reaches the shell's store
  ROM_OVERRIDE = madeUpBatteryRom(); await open(); await sleep(600); await key('Enter');
  await until(`typeof CP_TRACE!=='undefined'&&CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)`, 40000, 'start choices (battery)'); await pick('Start New Game');
  await until('CCSPLAY.view()===1', 20000, 'playing (battery)'); await sleep(1200); const before = await js('window.__shell.puts.length');
  await js(`window.__shell.port.postMessage(JSON.stringify({event:'away'})), 1`); await until(`CP_TRACE.some(e=>e.ev==='focus_pause')`, 5000, 'away (battery)'); await sleep(800);
  const after = await js('window.__shell.puts.slice(' + before + ')');
  ok('"away" while a battery game plays: the cartridge save is written through the shell at once', after.some(p => p.includes('/cart/')), after); ROM_OVERRIDE = null;
  // 8. the game page asked nothing of the server but its own bundle's files
  ok('only the bundle\'s own files were asked for', asked.every(u => fs.existsSync(path.join(WWW, u === '/' ? 'index.html' : u.replace(/^\/+/, '')))), asked.filter(u => !fs.existsSync(path.join(WWW, u.replace(/^\/+/, '')))));
} catch (e) { ok('the run finished', false, String(e && e.stack || e)); }
async function window_focus() { await js(`window.dispatchEvent(new Event('focus')), 1`); await sleep(200); }
try { const v = await (await fetch(`http://127.0.0.1:${DBG}/json/version`)).json(); const b = new WebSocket(v.webSocketDebuggerUrl); await new Promise(r => b.addEventListener('open', r)); b.send(JSON.stringify({id: 1, method: 'Browser.close'})); await sleep(800); try { b.close(); } catch (e) {} } catch (e) {}
try { ws.close(); } catch (e) {} edge.kill(); srv.close();
const fail = checks.filter(c => !c[1]).length;
console.log(fail ? `FAIL ${fail} of ${checks.length}` : `PASS ${checks.length} of ${checks.length}`);
fs.writeFileSync(path.join(OUT, 'result.json'), JSON.stringify({checks}, null, 1));
process.exit(fail ? 1 : 0);
