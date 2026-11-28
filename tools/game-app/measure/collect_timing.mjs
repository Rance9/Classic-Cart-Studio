// Records the shared player's timing in a MEASUREMENT build of a fixed-game app (build_game_app.py --measurement), over its debugging port:
// the player's own layers (each emulated frame's id and time; each display refresh's callback time and the frame put on the canvas; the
// sound worklet's queue and silence for want of data; each press and the first emulated frame that had it: ccs-play.js CCSPLAY.measure)
// and, at the same time, Chromium's own trace of its compositor (the presentation layer: categories viz, gpu, benchmark and the frame
// timeline). The game must already be playing; nothing here presses anything unless --press is given (then the stand-in controller of a
// test press A once a second, for the software input-latency diagnostic).
//   node collect_timing.mjs --attach <port> --seconds 60 --out <new folder> [--pattern] [--press]
// Writes measure.json (the player's layers), trace.json (Chromium's) and collect.json (what was asked, when, on which build).
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
import fs from 'node:fs'; import path from 'node:path';
const arg = k => { const i = process.argv.indexOf('--' + k); return i > 0 ? process.argv[i + 1] : null; }, has = k => process.argv.includes('--' + k);
const PORT = +arg('attach'), SECONDS = +(arg('seconds') || 60), OUT = arg('out');
if (!PORT || !OUT) { console.error('use: --attach <port> --seconds N --out <new folder> [--pattern] [--press]'); process.exit(2); }
fs.mkdirSync(OUT, {recursive: true});
const sleep = ms => new Promise(r => setTimeout(r, ms));
const list = await (await fetch(`http://127.0.0.1:${PORT}/json`)).json(), pages = list.filter(t => t.type === 'page');
const target = pages.find(t => /\/(game|play-file)\.html/.test(t.url)) || pages[0];   // the player's own page (a browser may list others)
const browserUrl = (await (await fetch(`http://127.0.0.1:${PORT}/json/version`)).json()).webSocketDebuggerUrl;
// two connections: the page (the player's own record) and the browser (Chromium's trace lives there)
async function conn(url) { const ws = new WebSocket(url); await new Promise(r => ws.addEventListener('open', r)); let id = 0; const wait = new Map(), events = [];
  ws.addEventListener('message', m => { const d = JSON.parse(m.data); if (d.id && wait.has(d.id)) { wait.get(d.id)(d); wait.delete(d.id); } else if (d.method) events.push(d); });
  return {ws, events, call: (method, params = {}) => new Promise((res, rej) => { const i = ++id; wait.set(i, d => d.error ? rej(new Error(method + ': ' + d.error.message)) : res(d.result)); ws.send(JSON.stringify({id: i, method, params})); })}; }
const page = await conn(target.webSocketDebuggerUrl), browser = await conn(browserUrl), cdp = page.call, bcdp = browser.call, events = browser.events, ws = page.ws;
const js = async e => { const r = await cdp('Runtime.evaluate', {expression: e, awaitPromise: true, returnByValue: true}); if (r.exceptionDetails) throw new Error(JSON.stringify(r.exceptionDetails).slice(0, 300)); return r.result.value; };
const info = {schema: 'ccs-timing-collect/1', started: new Date().toISOString(), seconds: SECONDS, pattern: has('pattern'), press: has('press'), target: target.url,
  build: await js(`fetch('engine.json').then(r=>r.json()).catch(()=>null)`), view: await js('CCSPLAY.view()'), screen: await js('({w:screen.width,h:screen.height,dpr:devicePixelRatio,inner:[innerWidth,innerHeight]})')};
if (!(await js(`CCSPLAY.measure(true, {pattern:${has('pattern')}})`))) { console.error('not a measurement build: the player does not record timing'); process.exit(3); }
await bcdp('Tracing.start', {transferMode: 'ReturnAsStream', traceConfig: {recordMode: 'recordContinuously', includedCategories: ['viz', 'benchmark', 'disabled-by-default-devtools.timeline.frame']}});
const t0 = Date.now();
while (Date.now() - t0 < SECONDS * 1000) {
  if (has('press')) { await js(`(()=>{ const p=window.__pad; if(!p) return 0; p.buttons[0]={pressed:true,touched:true,value:1}; p.timestamp++; return 1; })()`); await sleep(80); await js(`(()=>{ const p=window.__pad; if(!p) return 0; p.buttons[0]={pressed:false,touched:false,value:0}; p.timestamp++; return 1; })()`); await sleep(920); }
  else await sleep(1000);
}
const dump = await js('CCSPLAY.measureDump()'); await js('CCSPLAY.measure(false)');   // the player's record ends with the run, before the trace is read out
const done = new Promise(r => { const f = () => { const e = events.find(x => x.method === 'Tracing.tracingComplete'); if (e) r(e.params); else setTimeout(f, 100); }; f(); });
await bcdp('Tracing.end'); const tc = await done;
let trace = ''; for (;;) { const r = await bcdp('IO.read', {handle: tc.stream, size: 1 << 20}); trace += r.base64Encoded ? Buffer.from(r.data, 'base64').toString() : r.data; if (r.eof) break; } await bcdp('IO.close', {handle: tc.stream});
fs.writeFileSync(path.join(OUT, 'trace.json'), trace);
fs.writeFileSync(path.join(OUT, 'measure.json'), JSON.stringify(dump));
info.ended = new Date().toISOString(); info.view_after = await js('CCSPLAY.view()'); fs.writeFileSync(path.join(OUT, 'collect.json'), JSON.stringify(info, null, 1));
console.log(`recorded ${dump.emu.length} emulated frames, ${dump.sub.length} refreshes, ${dump.au.length} sound reports, ${dump.inp.length} presses; trace ${trace.length} bytes`);
ws.close(); browser.ws.close();
