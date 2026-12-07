// The shared player's own screens (tools/rom-pipeline/studio/ccs-play-ui.js) in headless Microsoft Edge: only the topmost screen acts,
// once per press, by keyboard, controller and pointer; a question over a screen leaves it inert; closing a screen closes what was opened over
// it; a held button never acts on the next screen; a running action is not started again. The controller is a stand-in (CCSPLAY.padNav);
// the screens and Saved Progress are the real module, over a stand-in saved-games model that counts every change it is asked for.
//   node test_screens.mjs [--src <a source tree>] [--out <a new scratch folder>] [--edge <msedge.exe>]      Exit 0 = PASS.
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
import fs from 'node:fs'; import path from 'node:path'; import http from 'node:http'; import net from 'node:net'; import os from 'node:os'; import {spawn} from 'node:child_process';
const arg = (k, d) => { const i = process.argv.indexOf(k); return i > 0 ? process.argv[i + 1] : d; };
const SRC = path.resolve(arg('--src', path.join(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..', '..', '..')));
const OUT = path.resolve(arg('--out', fs.mkdtempSync(path.join(os.tmpdir(), 'ccs-screens-'))));
const EDGE = arg('--edge', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe');
fs.mkdirSync(OUT, {recursive: true});
const UI = fs.readFileSync(path.join(SRC, 'tools/rom-pipeline/studio/ccs-play-ui.js'));
const CSS = fs.readFileSync(path.join(SRC, 'tools/rom-pipeline/studio/ccs-play.css'));
// a stand-in for the player runtime: the controller's NES actions (window.__nav), no controller connected, the keyboard as the input
const PAGE = `<!doctype html><html><head><meta charset="utf-8"><link rel="stylesheet" href="/ui.css"></head><body style="margin:0;width:1280px;height:800px">
<script>window.__nav={};window.CCSPLAY={padNav:()=>window.__nav,pads:()=>[],activeInput:()=>({kind:'keyboard'}),noteInput:()=>{},onActiveInput:()=>{},
keyBindings:()=>({p1:{a:['KeyZ'],b:['KeyX'],select:['KeyS'],start:['KeyM'],up:['ArrowUp'],down:['ArrowDown'],left:['ArrowLeft'],right:['ArrowRight']}})};</script>
<script src="/ui.js"></script></body></html>`;
const srv = http.createServer((q, r) => { const u = q.url.split('?')[0]; const [t, b] = u === '/ui.js' ? ['text/javascript', UI] : u === '/ui.css' ? ['text/css', CSS] : ['text/html', PAGE]; r.writeHead(200, {'content-type': t}); r.end(b); });
await new Promise(r => srv.listen(0, '127.0.0.1', r));
const dbg = await new Promise(r => { const s = net.createServer(); s.listen(0, '127.0.0.1', () => { const p = s.address().port; s.close(() => r(p)); }); });
const edge = spawn(EDGE, ['--headless=new', `--remote-debugging-port=${dbg}`, `--user-data-dir=${path.join(OUT, 'profile')}`, '--no-first-run', '--no-default-browser-check', '--disable-background-networking', '--window-size=1280,800', 'about:blank'], {windowsHide: true, stdio: 'ignore'});
const sleep = ms => new Promise(r => setTimeout(r, ms));
const results = []; let ws, n = 0; const pending = new Map();
const check = (name, ok, detail) => { results.push({name, ok: !!ok, detail}); console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${ok ? '' : '  (' + JSON.stringify(detail) + ')'}`); };
try {
  let target; for (let i = 0; i < 150; i++) { try { target = (await (await fetch(`http://127.0.0.1:${dbg}/json`)).json()).find(x => x.type === 'page'); if (target) break; } catch {} await sleep(100); }
  if (!target) throw Error('Edge did not open its debugging connection');
  ws = new WebSocket(target.webSocketDebuggerUrl); await new Promise(r => ws.addEventListener('open', r));
  ws.addEventListener('message', m => { const d = JSON.parse(m.data); if (d.id && pending.has(d.id)) { pending.get(d.id)(d); pending.delete(d.id); } });
  const cdp = (method, params = {}) => new Promise((res, rej) => { const id = ++n; pending.set(id, d => d.error ? rej(Error(JSON.stringify(d.error))) : res(d.result)); ws.send(JSON.stringify({id, method, params})); });
  const js = async expression => { const r = await cdp('Runtime.evaluate', {expression, awaitPromise: true, returnByValue: true}); if (r.exceptionDetails) throw Error(JSON.stringify(r.exceptionDetails).slice(0, 600)); return r.result.value; };
  await cdp('Emulation.setFocusEmulationEnabled', {enabled: true});
  const load = async () => { const url = `http://127.0.0.1:${srv.address().port}/?c=${Date.now()}`; await cdp('Page.navigate', {url}); for (let i = 0; i < 200; i++) { if (await js(`location.href===${JSON.stringify(url)}&&!!window.CCSUI`)) return; await sleep(25); } throw Error('the screens did not load'); };
  const key = async (k, code) => { await cdp('Input.dispatchKeyEvent', {type: 'keyDown', key: k, code: code || k, windowsVirtualKeyCode: {Enter: 13, Escape: 27, ArrowDown: 40, ArrowUp: 38}[k] || 0}); await cdp('Input.dispatchKeyEvent', {type: 'keyUp', key: k, code: code || k}); await sleep(60); };
  // a press timed inside the page (not two debugging round trips apart)
const pad = async (btn, holdMs = 70) => { await js(`(()=>{window.__nav={${btn}:true};setTimeout(()=>{window.__nav={};},${holdMs});})()`); await sleep(holdMs + 70); };
  const tap = async sel => { const r = await js(`(()=>{const e=[...document.querySelectorAll('.cpui:not([inert]) button')].find(b=>b.textContent.startsWith(${JSON.stringify(sel)}));if(!e)return null;e.scrollIntoView({block:'center'});const q=e.getBoundingClientRect();return [q.left+q.width/2,q.top+q.height/2];})()`);
    if (!r) return false; for (const type of ['mousePressed', 'mouseReleased']) await cdp('Input.dispatchMouseEvent', {type, x: r[0], y: r[1], button: 'left', clickCount: 1}); await sleep(80); return true; };
  const open = () => js("[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)");
  // the parent/child question of the review, by Enter and by the controller's A: the parent acts once, the question answers once
  for (const input of ['keyboard', 'controller', 'pointer']) {
    await load();
    await js(`(()=>{window.acts=0;window.answers=[];window.P=CCSUI.screen({title:'Parent',build:api=>api.button('OPEN CONFIRMATION',async()=>{acts++;answers.push(await CCSUI.ask('Confirm action','Choose once',[{label:'YES',value:true},{label:'BACK',value:false}]));})});})()`); await sleep(120);
    if (input === 'pointer') await tap('OPEN CONFIRMATION'); else if (input === 'keyboard') await key('Enter'); else await pad('a');
    const mid = await js(`({acts,parentInert:P.el.inert,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    // the parent's own button, clicked while the question is over it (a script click: what an inert screen would still receive)
    await js(`P.el.querySelector('button').click()`);
    if (input === 'pointer') await tap('YES'); else if (input === 'keyboard') await key('Enter'); else await pad('a');
    await sleep(120);
    const end = await js(`({acts,answers,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent),focused:document.activeElement&&document.activeElement.textContent,parentInert:P.el.inert})`);
    check(`${input}: the question opens over the parent, which is inert`, mid.acts === 1 && mid.parentInert === true && JSON.stringify(mid.open) === '["Parent","Confirm action"]', mid);
    check(`${input}: one press acts once (parent once, the question answered once)`, end.acts === 1 && JSON.stringify(end.answers) === '[true]' && JSON.stringify(end.open) === '["Parent"]', end);
    check(`${input}: the parent takes input again with its focus where it was`, end.parentInert === false && end.focused === 'OPEN CONFIRMATION', end);
  }
  // Saved Progress (the real screen) over a stand-in model: every change it asks for is counted
  const model = (opts = {}) => `(()=>{window.calls={useCart:0,useHeld:0,useState:0,exportNow:0,importFile:0,usage:0};window.done=[];const meta=(g,d)=>({generation:g,created:d,updated:d,source:{kind:'new'}});
    const st=(s,d)=>({state:s,file:'slot1.'+s+'.ccsstate',written:d,ok:true,header:{platform:'web-wasm32'}});
    window.API={build:'b'.repeat(64),family:'f',importWhere:'the import folder',
      describe:async()=>({game:{families:Object.assign({f:{family:'f',active:'g000002',generations:{g000001:{meta:meta('g000001','2026-11-20T00:00:00Z'),ok:true,held:[]},g000002:{meta:meta('g000002','2026-11-27T00:00:00Z'),ok:true,held:[]}}}},
          ${opts.versions ? "{old:{family:'old',active:'g000001',generations:{g000001:{meta:meta('g000001','2026-10-01T00:00:00Z'),ok:true,held:[]},g000002:{meta:meta('g000002','2026-10-02T00:00:00Z'),ok:true,held:[]}}}}" : '{}'}),
        builds:Object.assign({['b'.repeat(64)]:{slots:{slot1:{active:'s000002',generations:[st('s000001','2026-11-20T00:00:00Z'),st('s000002','2026-11-27T00:00:00Z')]}}}},
          ${opts.versions ? "{['c'.repeat(64)]:{slots:{slot1:{active:'s000002',generations:[st('s000001','2026-10-01T18:00:00Z'),st('s000002','2026-10-02T18:00:00Z')]}}}}" : '{}'})}}),
      usage:async()=>{calls.usage++;return{files:5,bytes:100,limits:{files:4000,bytes:268435456}};},
      useCart:async()=>{calls.useCart++;}, useHeld:async()=>{calls.useHeld++;},
      useState:async()=>{calls.useState++;${opts.stateFails ? "throw Object.assign(new Error('x'),{ccsWhy:'That save could not be put back. Nothing was changed.'});" : ''}},
      exportNow:async()=>{calls.exportNow++;await new Promise(r=>setTimeout(r,${opts.slowExport || 0}));${opts.exportFails ? "throw Object.assign(new Error('x'),{ccsWhy:'The export folder is full.'});" : ''}return{where:'the export folder'};},
      imports:async()=>[{name:'Saved progress 2026-11-27.zip',size:2048}],
      importFile:async()=>{calls.importFile++;return{summary:'1 save was added beside the ones here.'};},
      removeCart:async(f,g,o)=>{calls.full.push(['cart',f,g,!!(o&&o.otherVersionInUse)]);calls.removed.push(['cart',g]);await new Promise(r=>setTimeout(r,${opts.slowRemove || 0}));${opts.removeFails ? "throw Object.assign(new Error('x'),{ccsWhy:'A save is still being stored. Try again in a moment; nothing was removed.'});" : ''}return{removed:'cart'};},
      removeHeld:async(f,g,h)=>{calls.full.push(['held',f,g,h]);calls.removed.push(['held',g,h]);return{removed:'held'};},
      removeState:async(b,slot,s,o)=>{calls.full.push(['state',b,slot,s,!!(o&&o.emptySlot)]);calls.removed.push(['state',slot,s,!!(o&&o.emptySlot)]);return{removed:'state',emptied:!!(o&&o.emptySlot)};}};
    calls.removed=[];calls.full=[];
    CCSUI.savesScreen(API,r=>done.push(r||null));})()`;
  const waitOpen = async title => { for (let i = 0; i < 100; i++) { const o = await open(); if (o[o.length - 1] === title) return true; await sleep(30); } return false; };
  const focusTo = async (text, input) => { for (let i = 0; i < 30; i++) { if (await js(`(()=>{const t=document.activeElement;return !!t&&t.textContent.startsWith(${JSON.stringify(text)});})()`)) return true; if (input === 'controller') await pad('down'); else await key('ArrowDown'); } return false; };
  const press = async (input, text) => { if (input === 'pointer') return tap(text); if (!(await focusTo(text, input))) return false; if (input === 'keyboard') await key('Enter'); else await pad('a'); return true; };
  const confirmRemove = async input => { if (input === 'pointer') return tap('REMOVE'); await sleep(60); if (input === 'keyboard') { await key('ArrowUp'); await key('Enter'); } else { await pad('up'); await pad('a'); } return true; };
  const confirm = async (input, text) => { if (input === 'pointer') return tap(text); await sleep(60); if (input === 'keyboard') await key('Enter'); else await pad('a'); return true; };
  for (const input of ['keyboard', 'controller', 'pointer']) {
    // Play From This Save, confirmed: used once, Saved Progress closes for the restart, nothing is left open
    await load(); await js(model()); await waitOpen('Saved Progress');
    await press(input, 'Play From This Save'); await waitOpen('Play From This Save?'); await confirm(input, 'PLAY FROM THIS SAVE'); await sleep(200);
    let s = await js(`({calls,done,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    check(`${input}: Play From This Save confirmed: used once, nothing left open`, s.calls.useCart === 1 && s.done.length === 1 && s.done[0] && s.done[0].restart === true && s.open.length === 0, s);
    // the same, canceled: nothing changes, Saved Progress stays with its focus
    await load(); await js(model()); await waitOpen('Saved Progress');
    await press(input, 'Play From This Save'); await waitOpen('Play From This Save?');
    if (input === 'pointer') await tap('BACK'); else if (input === 'keyboard') await key('Escape'); else await pad('b');
    await sleep(150); s = await js(`({calls,done,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent),focused:document.activeElement&&document.activeElement.textContent})`);
    check(`${input}: Play From This Save canceled: nothing changes, Saved Progress stays`, s.calls.useCart === 0 && s.done.length === 0 && JSON.stringify(s.open) === '["Saved Progress"]' && /^Play From This Save/.test(s.focused || ''), s);
    // an earlier state put back in its slot: once; Saved Progress opens again (one screen)
    await load(); await js(model()); await waitOpen('Saved Progress');
    await press(input, 'Put Back in Slot 1'); await sleep(300); s = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    check(`${input}: Put Back in Slot 1: once, one Saved Progress screen`, s.calls.useState === 1 && JSON.stringify(s.open) === '["Saved Progress"]', s);
    // its failure: said once, nothing more asked of the model
    await load(); await js(model({stateFails: true})); await waitOpen('Saved Progress');
    await press(input, 'Put Back in Slot 1'); await sleep(300); s = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    const failShown = JSON.stringify(s.open) === '["Saved Progress","Saved Progress"]';
    await confirm(input, 'CLOSE'); await sleep(150); const s2 = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    check(`${input}: a failed put-back is said once and changes nothing more`, failShown && s2.calls.useState === 1 && JSON.stringify(s2.open) === '["Saved Progress"]', {s, s2});
    // export: once (a slow export pressed again meanwhile is not started again); its message; closing the message returns to Saved Progress
    await load(); await js(model({slowExport: 400})); await waitOpen('Saved Progress');
    await press(input, 'Export Saved Progress');
    if (input === 'pointer') { await tap('Export Saved Progress'); } else if (input === 'keyboard') await key('Enter'); else await pad('a');
    await waitOpen('Saved Progress Exported'); s = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    await confirm(input, 'CLOSE'); await sleep(150); const e2 = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    check(`${input}: Export: once even when pressed again while it runs; its message then Saved Progress`, s.calls.exportNow === 1 && JSON.stringify(s.open) === '["Saved Progress","Saved Progress Exported"]' && JSON.stringify(e2.open) === '["Saved Progress"]', {s, e2});
    // an export that fails: said once, then Saved Progress
    await load(); await js(model({exportFails: true})); await waitOpen('Saved Progress');
    await press(input, 'Export Saved Progress'); await waitOpen('Saved Progress Was Not Exported'); s = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    check(`${input}: a failed export is said once`, s.calls.exportNow === 1 && JSON.stringify(s.open) === '["Saved Progress","Saved Progress Was Not Exported"]', s);
    // import: the folder's file chosen once; its summary; Saved Progress again
    await load(); await js(model()); await waitOpen('Saved Progress');
    await press(input, 'Import Saved Progress'); await waitOpen('Import Saved Progress');
    if (input === 'pointer') await tap('Saved progress 2026-11-27.zip'); else if (input === 'keyboard') await key('Enter'); else await pad('a');
    await waitOpen('Saved Progress Imported'); s = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    await confirm(input, 'CLOSE'); await waitOpen('Saved Progress'); await sleep(200); const i2 = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    check(`${input}: Import: once, its summary, then Saved Progress`, s.calls.importFile === 1 && i2.calls.importFile === 1 && JSON.stringify(i2.open) === '["Saved Progress"]', {s, i2});
    // removal offered only where it is allowed: the earlier cartridge save and the earlier state have Remove This Save…; the cartridge save
    // in use has none (its line says how to remove it); the state in use only Remove and Empty Slot 1…
    await load(); await js(model()); await waitOpen('Saved Progress');
    const offered = await js(`({rm:[...document.querySelectorAll('.cpui:not([inert]) button')].map(b=>b.textContent).filter(t=>/^Remove/.test(t)),inUse:[...document.querySelectorAll('.cpui-on')].map(e=>e.textContent)})`);
    check(`${input}: removal is offered only for saves not in use (the slot's save in use only with the slot emptied)`,
      offered.rm.length === 3 && offered.rm.filter(t => t.startsWith('Remove This Save')).length === 2 && offered.rm.filter(t => t.startsWith('Remove and Empty Slot 1')).length === 1 && offered.inUse.some(t => /cannot be removed: to remove it, choose another save first/.test(t)), offered);
    // removing the earlier cartridge save, confirmed (pressed twice while it runs): removed once, said once with the folder's use, then Saved Progress
    await load(); await js(model({slowRemove: 300})); await waitOpen('Saved Progress');
    await press(input, 'Remove This Save'); await waitOpen('Remove This Save?');
    const askText = await js(`[...document.querySelectorAll('.cpui')].pop().textContent`), askFocus = await js(`document.activeElement&&document.activeElement.textContent`);
    await confirmRemove(input); if (input === 'pointer') await tap('REMOVE'); else if (input === 'keyboard') await key('Enter'); else await pad('a');
    await waitOpen('Save Removed'); s = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent),text:[...document.querySelectorAll('.cpui')].pop().textContent})`);
    await confirm(input, 'CLOSE'); await waitOpen('Saved Progress'); await sleep(200); const r2 = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    check(`${input}: Remove This Save confirmed: asked first (which save, for good; the question starts on Back), removed once, said once, then one Saved Progress`,
      /cannot be undone/.test(askText) && (input === 'pointer' || askFocus === 'BACK') && JSON.stringify(s.calls.removed) === '[["cart","g000001"]]' && JSON.stringify(s.open) === '["Saved Progress","Save Removed"]' && /now holds 5 files/.test(s.text)
      && JSON.stringify(r2.calls.removed) === '[["cart","g000001"]]' && JSON.stringify(r2.open) === '["Saved Progress"]', {askText, askFocus, s, r2});
    // canceled: nothing removed, Saved Progress stays with its focus on the same button
    await load(); await js(model()); await waitOpen('Saved Progress');
    await press(input, 'Remove This Save'); await waitOpen('Remove This Save?');
    if (input === 'pointer') await tap('BACK'); else if (input === 'keyboard') await key('Escape'); else await pad('b');
    await sleep(150); s = await js(`({calls,done,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent),focused:document.activeElement&&document.activeElement.textContent})`);
    check(`${input}: Remove canceled: nothing is removed, Saved Progress stays with its focus`, s.calls.removed.length === 0 && s.done.length === 0 && JSON.stringify(s.open) === '["Saved Progress"]' && /^Remove This Save/.test(s.focused || ''), s);
    // a removal the host refuses (a save still being stored): said once, nothing more asked, Saved Progress again
    await load(); await js(model({removeFails: true})); await waitOpen('Saved Progress');
    await press(input, 'Remove This Save'); await waitOpen('Remove This Save?'); await confirmRemove(input);
    await sleep(250); s = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent),text:[...document.querySelectorAll('.cpui')].pop().textContent})`);
    await confirm(input, 'CLOSE'); await waitOpen('Saved Progress'); await sleep(200); const f2 = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    check(`${input}: a refused removal is said once and nothing more is asked`, s.calls.removed.length === 1 && /still being stored/.test(s.text) && JSON.stringify(f2.open) === '["Saved Progress"]' && f2.calls.removed.length === 1, {s, f2});
    // the state in use: removed only with its slot emptied (the model is asked exactly that)
    await load(); await js(model()); await waitOpen('Saved Progress');
    await press(input, 'Remove and Empty Slot 1'); await waitOpen('Remove This Save and Empty Slot 1?'); await confirmRemove(input);
    await waitOpen('Save Removed'); s = await js(`({calls})`);
    check(`${input}: Remove and Empty Slot 1: the state in use goes only with its slot emptied`, JSON.stringify(s.calls.removed) === '[["state","slot1","s000002",true]]', s);
    // another version's saves (its own family and build, with the SAME generation and state IDs as this version's): listed and removable,
    // never played from; each removal passes that entry's own family or build
    await load(); await js(model({versions: true})); await waitOpen('Saved Progress');
    const lst = await js(`(()=>{const bs=[...document.querySelectorAll('.cpui:not([inert]) button')].map(b=>b.textContent);return {other:[...document.querySelectorAll('.cpui-saves h2,.cpui-saves h3')].map(h=>h.textContent),
      play:bs.filter(t=>t.startsWith('Play From This Save')).length,putBack:bs.filter(t=>t.startsWith('Put Back')).length,
      oldRemoves:bs.filter(t=>/another version/.test(t)&&/^Remove/.test(t)).length,emptyThat:bs.filter(t=>t.startsWith('Remove and Empty That Slot')).length};})()`);
    check(`${input}: another version's saves are listed with Remove only (no Play From This Save, no Put Back)`, lst.play === 1 && lst.putBack === 1 && lst.oldRemoves === 4 && lst.emptyThat === 1, lst);
    if (input === 'pointer') { await js(`(()=>{const h=[...document.querySelectorAll('.cpui-saves *')].find(e=>e.children.length===0&&e.textContent==='Other versions of this game');if(h)h.scrollIntoView({block:'start'});})()`); await sleep(200);
      const pic = await cdp('Page.captureScreenshot', {format: 'png'}); fs.writeFileSync(path.join(OUT, 'saved-progress-other-versions.png'), Buffer.from(pic.data, 'base64')); }
    const pressIncl = async (text) => { if (input === 'pointer') { const r = await js(`(()=>{const e=[...document.querySelectorAll('.cpui:not([inert]) button')].find(b=>b.textContent.includes(${JSON.stringify(text)}));if(!e)return null;e.scrollIntoView({block:'center'});const q=e.getBoundingClientRect();return [q.left+q.width/2,q.top+q.height/2];})()`);
        if (!r) return false; for (const type of ['mousePressed', 'mouseReleased']) await cdp('Input.dispatchMouseEvent', {type, x: r[0], y: r[1], button: 'left', clickCount: 1}); await sleep(80); return true; }
      for (let i = 0; i < 40; i++) { if (await js(`(()=>{const t=document.activeElement;return !!t&&t.textContent.includes(${JSON.stringify(text)});})()`)) { if (input === 'keyboard') await key('Enter'); else await pad('a'); return true; } if (input === 'controller') await pad('down'); else await key('ArrowDown'); } return false; };
    // the earlier version's earlier Slot 1 save (state ID s000001, as this version's own earlier one)
    await pressIncl('Slot 1 of another version of this game (its file cccccccc…), saved Oct 1'); await waitOpen('Remove This Save?'); await confirmRemove(input); await waitOpen('Save Removed');
    s = await js(`({calls})`); await confirm(input, 'CLOSE'); await waitOpen('Saved Progress');
    check(`${input}: another version's slot save: removed by its own build, with the state ID it shares with this version`, JSON.stringify(s.calls.full) === JSON.stringify([['state', 'c'.repeat(64), 'slot1', 's000001', false]]), s.calls.full);
    // the cartridge save the earlier version uses (generation g000001, as this version's own earlier one): removed only as "the one that version uses"
    await load(); await js(model({versions: true})); await waitOpen('Saved Progress');
    await pressIncl('(the one that version uses)'); const qt = await js(`[...document.querySelectorAll('.cpui')].pop().textContent`); await confirmRemove(input); await waitOpen('Save Removed');
    s = await js(`({calls})`);
    check(`${input}: another version's cartridge save in use: asked as such, removed by its own family`, /That version then starts without a cartridge save/.test(qt) && JSON.stringify(s.calls.full) === JSON.stringify([['cart', 'old', 'g000001', true]]), {qt, full: s.calls.full});
    // canceled: nothing
    await load(); await js(model({versions: true})); await waitOpen('Saved Progress');
    await pressIncl('Slot 1 of another version of this game (its file cccccccc…), saved Oct 2'); await waitOpen('Remove This Save and Empty Slot 1 of That Version?');
    if (input === 'pointer') await tap('BACK'); else if (input === 'keyboard') await key('Escape'); else await pad('b');
    await sleep(150); s = await js(`({calls,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
    check(`${input}: another version's removal canceled: nothing`, s.calls.full.length === 0 && JSON.stringify(s.open) === '["Saved Progress"]', s);
  }
  // Button Pictures: a profile chosen once is saved once; a failed save is said once and the earlier choice stays
  for (const input of ['keyboard', 'controller', 'pointer']) {
    for (const fails of [false, true]) {
      await load(); await js(`(()=>{window.saves=[];CCSUI.setPictureChoice('automatic',async v=>{saves.push(v);await new Promise(r=>setTimeout(r,200));${fails ? "throw Object.assign(new Error('x'),{ccsWhy:'The choice could not be saved.'});" : ''}});CCSUI.picturesScreen(()=>{});})()`);
      await waitOpen('Button Pictures');
      if (input === 'pointer') { await tap('Xbox'); await tap('Xbox'); } else { await focusTo('Xbox', input); if (input === 'keyboard') { await key('Enter'); await key('Enter'); } else { await pad('a'); await pad('a'); } }
      await sleep(400); const s = await js(`({saves,choice:CCSUI.pictureChoice(),open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
      check(`${input}: Button Pictures ${fails ? 'save that fails: said once, the earlier choice stays' : 'choice saved once'}`,
        JSON.stringify(s.saves) === '["xbox"]' && s.choice === (fails ? 'automatic' : 'xbox') && JSON.stringify(s.open) === (fails ? '["Button Pictures","Button Pictures"]' : '["Button Pictures"]'), s);
    }
  }
  // a controller button held when a question opens over its screen acts only after it is released and pressed again
  await load();
  await js(`(()=>{window.acts=0;window.answers=[];CCSUI.screen({title:'Parent',build:api=>api.button('OPEN CONFIRMATION',async()=>{acts++;answers.push(await CCSUI.ask('Confirm action','',[{label:'YES',value:true},{label:'BACK',value:false}]));})});})()`);
  await sleep(150); await js('window.__nav={a:true}'); await sleep(400); let h = await js(`({acts,answers,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
  await js('window.__nav={}'); await sleep(120); const h2 = await js(`({acts,answers,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
  await pad('a'); const h3 = await js(`({acts,answers,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent)})`);
  check('a held controller A does not answer the question it opened; released and pressed again, it does', h.acts === 1 && h.answers.length === 0 && h2.answers.length === 0 && JSON.stringify(h3.answers) === '[true]' && h3.acts === 1, {h, h2, h3});
  // closing a screen closes the question opened over it (which answers its Back); nothing stays open, no input goes anywhere
  await load();
  await js(`(()=>{window.answers=[];window.P=CCSUI.screen({title:'Parent',build:api=>api.button('OPEN CONFIRMATION',async()=>{answers.push(await CCSUI.ask('Confirm action','',[{label:'YES',value:true},{label:'BACK',value:false}]));})});P.el.querySelector('button').click();})()`);
  await sleep(100); await js('P.close()'); await sleep(100); await key('Enter');
  const c = await js(`({answers,open:[...document.querySelectorAll('.cpui')].map(e=>e.querySelector('h1').textContent),left:document.querySelectorAll('.cpui').length})`);
  check('closing a screen closes the question over it: it answers its Back, nothing is left open', JSON.stringify(c.answers) === '[false]' && c.open.length === 0 && c.left === 0, c);
  const shot = await cdp('Page.captureScreenshot', {format: 'png'}); fs.writeFileSync(path.join(OUT, 'last.png'), Buffer.from(shot.data, 'base64'));
  await cdp('Browser.close').catch(() => {});
} catch (e) { check('the screens test ran', false, String(e && e.stack || e)); }
finally {
  // the browser itself is closed (Edge's launcher detaches at once, so ending it alone would leave the browser running)
  try { const v = await (await fetch(`http://127.0.0.1:${dbg}/json/version`)).json(); const b = new WebSocket(v.webSocketDebuggerUrl);
    await new Promise(r => b.addEventListener('open', r)); b.send(JSON.stringify({id: 1, method: 'Browser.close'})); await new Promise(r => setTimeout(r, 800)); try { b.close(); } catch {} } catch {}
  try { ws && ws.close(); } catch {} try { edge.kill(); } catch {} srv.close(); }
const failed = results.filter(r => !r.ok).length;
fs.writeFileSync(path.join(OUT, 'results.json'), JSON.stringify(results, null, 1));
console.log(`RESULT: ${failed ? 'FAIL' : 'PASS'} (${results.length - failed}/${results.length} checks)`); process.exit(failed ? 1 : 0);
