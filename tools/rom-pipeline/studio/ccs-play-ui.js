/* ccs-play-ui.js: the shared player's own screens around a game, one implementation for every page that runs the shared player (the
 * fixed-game apps on Windows and phones, Classic Cart Studio for Windows' --play window, later the website): questions and messages,
 * button prompts drawn as pictures of the actual controls, the Button Pictures choice, the CCS information page and Saved Progress.
 *
 * Every screen works with a controller (D-pad or left stick moves, A chooses, B goes back: the same NES actions and mapping as the game
 * player, CCSPLAY.padNav), the keyboard (arrows, Enter or Space, Escape or Backspace) and touch or a mouse. No screen needs text entry.
 * The highlighted choice has an outline and a marker (never color alone). A button already held when a screen opens counts only after
 * it is released.
 *
 * Button pictures: Automatic (follows the input used last: a controller by its own layout and model, the keyboard, the touch controls;
 * touch alone is NES) or one of six profiles: NES, Steam Deck, Xbox, PlayStation, Switch Pro, Generic. A profile changes how a control
 * is drawn, never which control is shown: the prompt always shows the control actually bound to that action (a remap moves it). A
 * control a profile has no picture for is drawn as a blank badge with that control's label. Pictures never stand in for input: every
 * screen works whatever is drawn. The pictures are the project's own artwork (PICTURE_SET below); until a profile's approved masters are
 * supplied, its controls are drawn by this file as labeled badges.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
(function(root){
'use strict';
const doc = () => root.document;
// the shared player's runtime (ccs-play.js, loaded first): a top-level const there, so not a property of window
const CP = () => typeof CCSPLAY !== 'undefined' ? CCSPLAY : null;
const PROFILES = [['automatic','Automatic'],['nes','NES'],['steam-deck','Steam Deck'],['xbox','Xbox'],['playstation','PlayStation'],['switch-pro','Switch Pro'],['generic','Generic']];
const PROFILE_NAME = Object.fromEntries(PROFILES);
const CHOICES = PROFILES.map(p => p[0]);
// the approved picture masters, by profile and control: {normal, pressed, w, h} (16x16 / 32x16 / 32x32 masters drawn at integer scale).
// Empty until the approved artwork is supplied: every control is then drawn as a labeled badge (picture() below)
const PICTURE_SET = {schema: 'ccs-button-pictures/1', approved: {}};

// ---- the controls, by position (the same names for every controller) and how each profile labels them ----
const STD_INDEX = ['face-south','face-east','face-west','face-north','l1','r1','l2','r2','view','menu','l3','r3','dpad-up','dpad-down','dpad-left','dpad-right','guide'];
const LABEL = {
  nes:          {'face-east':'A','face-south':'B',menu:'START',view:'SELECT'},
  'steam-deck': {'face-south':'A','face-east':'B','face-west':'X','face-north':'Y',l1:'L1',r1:'R1',l2:'L2',r2:'R2',l3:'L3',r3:'R3',l4:'L4',r4:'R4',l5:'L5',r5:'R5',view:'VIEW',menu:'MENU','ltrack':'L PAD','rtrack':'R PAD'},
  xbox:         {'face-south':'A','face-east':'B','face-west':'X','face-north':'Y',l1:'LB',r1:'RB',l2:'LT',r2:'RT',l3:'LS',r3:'RS',view:'VIEW',menu:'MENU'},
  playstation:  {'face-south':'\u00d7','face-east':'\u25cb','face-west':'\u25a1','face-north':'\u25b3',l1:'L1',r1:'R1',l2:'L2',r2:'R2',l3:'L3',r3:'R3',view:'CREATE',menu:'OPTIONS',touchpad:'TOUCH PAD'},
  'switch-pro': {'face-south':'B','face-east':'A','face-west':'Y','face-north':'X',l1:'L',r1:'R',l2:'ZL',r2:'ZR',l3:'LS',r3:'RS',view:'MINUS',menu:'PLUS'},
  generic:      {l1:'L1',r1:'R1',l2:'L2',r2:'R2',l3:'L3',r3:'R3',l4:'L4',r4:'R4',l5:'L5',r5:'R5',view:'SELECT',menu:'START',guide:'HOME'},
};
const GENERIC_FACE = {'face-south':'BOTTOM','face-east':'RIGHT','face-west':'LEFT','face-north':'TOP'};
const SPOKEN = {'\u00d7':'Cross','\u25cb':'Circle','\u25a1':'Square','\u25b3':'Triangle','\u2191':'Up arrow','\u2193':'Down arrow','\u2190':'Left arrow','\u2192':'Right arrow'};   // a picture's name for screen readers
const KEY_NAME = {ArrowUp:'↑',ArrowDown:'↓',ArrowLeft:'←',ArrowRight:'→',Enter:'ENTER',Backspace:'BACKSPACE',Escape:'ESC',Space:'SPACE',Tab:'TAB',ShiftLeft:'SHIFT',ShiftRight:'SHIFT',ControlLeft:'CTRL',ControlRight:'CTRL',Comma:',',Period:'.',Slash:'/',Semicolon:';',Quote:"'",Minus:'-',Equal:'='};
function keyLabel(code){ if(KEY_NAME[code]) return KEY_NAME[code]; let m=/^Key([A-Z])$/.exec(code)||/^Digit([0-9])$/.exec(code); return m?m[1]:String(code).replace(/^Numpad/,'NUM ').toUpperCase(); }
function shapeOf(c){ return /^(face-|button:)/.test(c)||/^touch-(a|b)$/.test(c)?'round':/^dpad/.test(c)||c==='touch-dpad'?'dpad':/^key:/.test(c)?'key':'wide'; }
// the label a control has in a profile; absent controls get their own neutral label on a blank badge (blank: true)
function labelOf(control, profile){
  if(/^key:/.test(control)) return {text:keyLabel(control.slice(4)), blank:profile!=='keyboard'&&profile!=='generic'};
  if(/^button:/.test(control)) return {text:'BUTTON '+(+control.slice(7)+1), blank:profile!=='generic'};
  if(/^axis:/.test(control)) return {text:'AXIS '+control.slice(5), blank:profile!=='generic'};
  if(control==='unknown') return {text:'?', blank:true};
  if(/^touch-/.test(control)){ const a=control.slice(6); return {text:a==='dpad'?'D-PAD':a.toUpperCase(), blank:profile!=='nes'}; }
  if(/^dpad/.test(control)) return {text:control==='dpad'?'D-PAD':'D-PAD '+control.slice(5).toUpperCase(), blank:false, dir:control.slice(5)};
  const m=/^(lstick|rstick)(?:-(up|down|left|right))?$/.exec(control); if(m) return {text:(m[1]==='lstick'?'L STICK':'R STICK')+(m[2]?' '+m[2].toUpperCase():''), blank:profile==='nes', dir:m[2]||''};
  const t=(LABEL[profile]||{})[control]; if(t) return {text:t, blank:false};
  const g=GENERIC_FACE[control]||LABEL.generic[control]||control.toUpperCase(); return {text:g, blank:true};
}
// one picture: the approved master when there is one, else a labeled badge in the profile's style (a blank badge where the profile has
// no such control)
function picture(control, profile, opts={}){
  const d=doc(), L=labelOf(control, profile), art=(PICTURE_SET.approved[profile]||{})[control];
  if(art){ const im=d.createElement('img'); im.className='cpic cpic-art'; im.src=opts.pressed&&art.pressed?art.pressed:art.normal; im.alt=L.text; im.width=art.w; im.height=art.h; return im; }
  const e=d.createElement('span'); e.className=`cpic cpic-${shapeOf(control)} cpic-${profile}${L.blank?' cpic-blank':''}${opts.pressed?' cpic-pressed':''}`; e.dataset.control=control;
  if(L.dir) e.dataset.dir=L.dir; e.textContent=shapeOf(control)==='dpad'?'':L.text; e.setAttribute('aria-label', SPOKEN[L.text]||L.text); e.title=SPOKEN[L.text]||L.text; return e; }

// ---- which control is bound to an NES action, for the input used last (the real binding: the game player's own mapping) ----
const STD_A = {xbox:['face-south','face-north'], other:['face-east','face-north']}, STD_B = {xbox:['face-east','face-west'], other:['face-south','face-west']};
const DIR = {up:'up', down:'down', left:'left', right:'right'};
// a generic controller's input code (gp_pads.c): 0..31 a button, 100..103 the hat (up, right, down, left), 200 + 2 * axis + (0 negative, 1
// positive) an axis direction: X and Y are the left stick, the others are named by their axis
function codeControl(code){ if(code>=0&&code<32) return 'button:'+code; if(code>=100&&code<104) return 'dpad-'+['up','right','down','left'][code-100];
  if(code>=200&&code<212){ const ax=(code-200)>>1, pos=(code-200)%2===1; if(ax===0) return pos?'lstick-right':'lstick-left'; if(ax===1) return pos?'lstick-down':'lstick-up'; return 'axis:'+ax+(pos?'+':'-'); }
  return 'unknown'; }
function activePad(active){ if(!CP()||!active||active.kind!=='pad') return null; return CCSPLAY.pads(root).find(p=>p.id===active.id)||null; }
// the input to draw for: the one used last; before anything was pressed, the first connected controller, else the touch controls on a
// touch screen, else the keyboard
function currentInput(){ const a=CP()?CCSPLAY.activeInput():{kind:'none'}; if(a&&a.kind!=='none') return a;
  const p=CP()?CCSPLAY.pads(root)[0]:null; if(p) return p.steam?{kind:'steam', id:p.id, profile:p.steam.profile, bindings:p.steam.bindings, rev:p.steam.rev}:{kind:'pad', id:p.id};
  try{ if(root.matchMedia&&root.matchMedia('(pointer:coarse)').matches) return {kind:'touch'}; }catch(e){} return {kind:'keyboard'}; }
function bindingsFor(action, active){
  active=active||currentInput();
  if(active.kind==='pad'){ const p=activePad(active); if(!p) return [];
    if(p.standard){ const x=p.xbox?'xbox':'other';
      if(action==='a') return STD_A[x]; if(action==='b') return STD_B[x]; if(action==='select') return ['view']; if(action==='start') return ['menu'];
      if(DIR[action]) return ['dpad-'+action,'lstick-'+action]; if(action==='dpad') return ['dpad']; return []; }
    if(!p.configured&&!DIR[action]&&action!=='dpad') return [];
    if(action==='dpad') return ['dpad'];
    const i=['up','down','left','right','a','b','select','start'].indexOf(action); const c=p.map&&i>=0?p.map[i]:-1; return c>=0?[codeControl(c)]:[]; }
  if(active.kind==='keyboard'){ if(action==='dpad'){ const kb=CCSPLAY.keyBindings().p1; return ['up','down','left','right'].map(d=>(kb[d]||[])[0]).filter(Boolean).map(k=>'key:'+k); }
    return ((CCSPLAY.keyBindings().p1[action])||[]).map(k=>'key:'+k); }
  if(active.kind==='steam'){ const b=active.bindings||{};   // Steam Input's actual bindings, remaps included (the Steam edition's helper)
    if(action==='dpad'){ const u=(b.up||[])[0]; return u?[/^dpad/.test(u)?'dpad':u.replace(/-up$/,'')]:[]; } return (b[action]||[]).slice(); }
  return [action==='dpad'||DIR[action]?'touch-dpad':'touch-'+action]; }
// the profile Automatic means for that input
function autoProfile(active){
  if(!active||active.kind==='none'||active.kind==='touch') return 'nes';
  if(active.kind==='keyboard') return 'keyboard';
  if(active.kind==='steam') return active.profile||'generic';
  const p=activePad(active); if(!p) return 'generic'; const v=p.vidpid?p.vidpid[0]:-1, d=p.vidpid?p.vidpid[1]:-1;
  if(v===0x056e&&d===0x2007) return 'nes'; if(v===0x28de) return 'steam-deck'; if(v===0x054c) return 'playstation'; if(v===0x057e&&(d===0x2009||d===0x2069)) return 'switch-pro';
  if(p.xbox||v===0x045e) return 'xbox'; return 'generic'; }
const PREF = {choice:'automatic', save:null, listeners:[]};
function profileNow(){ const c=PREF.choice; return c==='automatic'?autoProfile(currentInput()):c; }
function onPictures(f){ PREF.listeners.push(f); }
function changed(){ for(const f of PREF.listeners.slice()) try{ f(); }catch(e){} }
if(CP()&&CCSPLAY.onActiveInput) CCSPLAY.onActiveInput(()=>changed());

// a prompt: the pictures of the control(s) bound to an action, then its words
function buttonPrompt(action, words){
  const d=doc(), e=d.createElement('span'); e.className='cpprompt'; const prof=profileNow();
  const b=bindingsFor(action); const first=b[0];
  if(action==='dpad'&&b.length>1&&/^key:/.test(first)) for(const k of b) e.appendChild(picture(k, prof));   // the keyboard's four arrow keys
  else e.appendChild(first?picture(first, prof):picture('unknown', 'generic'));
  if(first==='unknown'||!first) e.lastChild.classList.add('cpic-unknown');
  const w=d.createElement('span'); w.className='cpprompt-words'; w.textContent=words; e.appendChild(w); return e; }
function promptRow(box, spec){ box.replaceChildren(); if(!spec){ box.hidden=true; return; } box.hidden=false;
  for(const part of String(spec).split(';')){ const i=part.indexOf('='); if(i<1) continue; box.appendChild(buttonPrompt(part.slice(0,i), part.slice(i+1))); } }

// ---- the open screens: one stack. Only the topmost screen takes input (keyboard, controller, pointer and touch); every screen below it
// is inert (it can be neither focused nor clicked) until the screens above it have closed, and then it takes input again with its focus
// where it was. Closing a screen closes the screens opened over it first (a question over it answers its Back). At every change of the
// top screen, a controller button that is held counts only after it is released, so a held A or B never acts on the new screen; a key
// held down only repeats the directions. While a screen's own action is still running (a question it asked, a save, an export) its
// choices do nothing: one press acts once. ----
const STACK=[];
const NAV={on:false, prev:{}, armed:false, rep:{dir:'', at:0}, lastT:0, kd:null};
const topScreen=()=>STACK[STACK.length-1]||null;
const navTrace=(a, repeat, from)=>{ if(typeof cpTrace==='function') cpTrace({ev:'ui_nav', a, repeat, from, depth:STACK.length}); };   // the shared player's trace (tests read it)
function navRearm(){ NAV.armed=false; NAV.rep={dir:'', at:0}; }
function navOn(){
  if(NAV.on) return; NAV.on=true; navRearm(); NAV.prev={};
  NAV.kd=e=>{ const t=topScreen(); if(!t) return; const k=e.key; let a=null;
    if(k==='ArrowUp') a='up'; else if(k==='ArrowDown') a='down'; else if(k==='ArrowLeft') a='left'; else if(k==='ArrowRight') a='right';
    else if(k==='Enter'||k===' ') a='a'; else if(k==='Escape'||k==='Backspace') a='b'; if(!a) return;
    e.preventDefault(); e.stopImmediatePropagation(); if(CP()) CCSPLAY.noteInput('keyboard');
    if(!e.repeat||/^(up|down|left|right)$/.test(a)){ navTrace(a, e.repeat?1:0, 'key'); t.act(a); } };
  root.addEventListener('keydown', NAV.kd, true);
  // a held direction repeats after 400 ms, then every 110 ms; never right after a long pause of this page (a stalled frame loop has not seen
  // whether the button was let go meanwhile), so a hitch never turns one press into two
  const tick=()=>{
    if(!STACK.length){ NAV.on=false; root.removeEventListener('keydown', NAV.kd, true); NAV.kd=null; return; }
    const n=CP()?CCSPLAY.padNav(root):{}, t=root.performance.now(); if(t-NAV.lastT>100) NAV.rep.at=Math.max(NAV.rep.at, t+110); NAV.lastT=t;
    if(!NAV.armed){ if(!Object.values(n).some(Boolean)) NAV.armed=true; }
    else { for(const a of ['a','b','start','menu']) if(n[a]&&!NAV.prev[a]){ const s=topScreen(); navTrace(a, 0, 'pad'); if(s) s.act(a==='start'?'a':a==='menu'?'b':a); if(!NAV.armed) break; }
      if(NAV.armed) for(const a of ['up','down','left','right']){ const s=topScreen(); if(!s) break;
        if(n[a]&&!NAV.prev[a]){ navTrace(a, 0, 'pad'); s.act(a); NAV.rep={dir:a, at:t+400}; } else if(n[a]&&NAV.rep.dir===a&&t>=NAV.rep.at){ navTrace(a, 1, 'pad'); s.act(a); NAV.rep.at=t+110; } } }
    NAV.prev=n; root.requestAnimationFrame(tick); };
  root.requestAnimationFrame(tick); }

// ---- a screen: a title, its body, focusable choices; moves through them in order, B does the screen's own back ----
// dismiss: what a screen says when it is closed because the screen under it closed (a question answers its Back)
function screen({title, text, build, back, prompts='dpad=Choose;a=Select;b=Back', cls='', dismiss}){
  const d=doc(), el=d.createElement('div'); el.className='cpui '+cls; el.setAttribute('role','dialog'); el.setAttribute('aria-modal','true');
  const box=d.createElement('div'); box.className='cpui-box'; el.appendChild(box);
  const h=d.createElement('h1'); h.textContent=title; box.appendChild(h); const tid='cpui-t'+Math.random().toString(36).slice(2,8); h.id=tid; el.setAttribute('aria-labelledby', tid);
  if(text){ for(const para of String(text).split('\n\n')){ const p=d.createElement('p'); p.className='cpui-text'; p.textContent=para; box.appendChild(p); } }
  const body=d.createElement('div'); body.className='cpui-body'; box.appendChild(body);
  const foot=d.createElement('div'); foot.className='cpui-prompts'; el.appendChild(foot);
  let focus=0, closed=false, busy=0; const items=()=>[...el.querySelectorAll('[data-nav]')].filter(x=>!x.closest('[hidden]'));
  const isTop=()=>topScreen()===api&&!closed;
  const show=()=>{ if(!isTop()) return; const it=items(); if(!it.length) return; focus=Math.max(0, Math.min(focus, it.length-1)); it.forEach((b,i)=>b.classList.toggle('focus', i===focus)); const f=it[focus]; try{ f.focus({preventScroll:true}); }catch(e){} f.scrollIntoView({block:'nearest'});
    if(api.onFocus) api.onFocus(f); };
  // an action of this screen (a choice or its Back): once, only while it is the top screen and no action of its own is still running
  const run=f=>{ if(!isTop()||busy) return; let r; try{ r=f(); }catch(e){ return; }
    if(r&&typeof r.then==='function'){ busy++; el.setAttribute('aria-busy','true'); const off=()=>{ busy--; if(!busy) el.removeAttribute('aria-busy'); }; r.then(off, off); } };
  const act=a=>{ if(!isTop()||busy) return; const it=items(), cur=it[focus];
    if(cur&&cur.dataset.scroll&&(a==='down'||a==='up')){ const step=Math.max(40, cur.clientHeight*0.8), max=cur.scrollHeight-cur.clientHeight;   // a long text: read it by scrolling
      if(a==='down'&&cur.scrollTop<max-1){ cur.scrollTop=Math.min(max, cur.scrollTop+step); return; } if(a==='up'&&cur.scrollTop>0){ cur.scrollTop=Math.max(0, cur.scrollTop-step); return; } }
    if(a==='down'||a==='right'){ if(it.length){ focus=(focus+1)%it.length; show(); } }
    else if(a==='up'||a==='left'){ if(it.length){ focus=(focus+it.length-1)%it.length; show(); } }
    else if(a==='a'){ const f=it[focus]; if(f&&!f.disabled&&!f.getAttribute('aria-disabled')) f.click(); }
    else if(a==='b'){ if(back) run(back); } };
  const repaint=()=>promptRow(foot, prompts);
  const api={el, body, foot, show, act, refresh:()=>{ show(); repaint(); }, setFocus(n){ focus=n; show(); }, get closed(){ return closed; }, get busy(){ return busy>0; },
    button(label, onClick, opts={}){ const b=d.createElement('button'); b.type='button'; b.className='cpui-btn'+(opts.cls?' '+opts.cls:''); b.dataset.nav='1'; b.textContent=label;
      if(opts.sub){ const s=d.createElement('span'); s.className='cpui-sub'; s.textContent=opts.sub; b.appendChild(s); }
      if(opts.disabled){ b.setAttribute('aria-disabled','true'); b.classList.add('off'); }
      b.addEventListener('click', ()=>{ if(opts.disabled||!onClick) return; const k=items().indexOf(b); if(k>=0&&isTop()) focus=k; run(onClick); });
      b.addEventListener('pointerup', e=>{ if(e.pointerType==='touch'&&CP()&&isTop()) CCSPLAY.noteInput('touch'); });
      (opts.into||body).appendChild(b); return b; },
    section(title, into){ const s=d.createElement('section'); s.className='cpui-sec'; if(title){ const h2=d.createElement('h2'); h2.textContent=title; s.appendChild(h2); } (into||body).appendChild(s); return s; },
    line(text, into, cls){ const p=d.createElement('p'); p.className='cpui-line'+(cls?' '+cls:''); p.textContent=text; (into||body).appendChild(p); return p; },
    readable(text, into){ const p=d.createElement('p'); p.className='cpui-read'; p.tabIndex=-1; p.dataset.nav='1'; p.textContent=text; (into||body).appendChild(p); return p; },
    reader(text, into){ const p=d.createElement('pre'); p.className='cpui-reader'; p.tabIndex=-1; p.dataset.nav='1'; p.dataset.scroll='1'; p.textContent=text; (into||body).appendChild(p); return p; },
    // closes this screen and, first, every screen opened over it; the screen under it takes input again (once), its held buttons rearmed
    close(){ if(closed) return; const i=STACK.indexOf(api);
      if(i>=0) while(STACK.length>i+1){ const t=STACK[STACK.length-1]; t._dismiss(); }
      closed=true; const k=PREF.listeners.indexOf(repaint); if(k>=0) PREF.listeners.splice(k,1); el.remove();
      const j=STACK.indexOf(api); if(j>=0) STACK.splice(j,1);
      if(j===STACK.length){ const t=topScreen(); navRearm(); if(t) t._resume(); } },
    _dismiss(){ if(closed) return; api.close(); if(dismiss) try{ dismiss(); }catch(e){} },
    _suspend(){ el.inert=true; el.setAttribute('aria-hidden','true'); },
    _resume(){ el.inert=false; el.removeAttribute('aria-hidden'); show(); } };
  const under=topScreen(); if(under) under._suspend();
  STACK.push(api); navRearm(); navOn(); d.body.appendChild(el); onPictures(repaint);
  if(build) build(api); repaint(); show(); return api; }

// ---- questions and messages ----
// a question answers once: its choice, or its Back (also when the screen under it closes first)
// a question: its last choice is its Back; the focus starts on the first choice, or on the one named (focus: a question whose first
// choice cannot be undone starts on Back)
function ask(title, text, choices, {focus=0}={}){ return new Promise(res=>{ let done=false; const answer=v=>{ if(done) return; done=true; s.close(); res(v); }, backValue=choices[choices.length-1].value;
  const s=screen({title, text, back:()=>answer(backValue), dismiss:()=>{ if(!done){ done=true; res(backValue); } },
    prompts:'dpad=Choose;a=Select;b='+titleCase(choices[choices.length-1].label), cls:'cpui-ask',
    build:api=>{ for(const c of choices) api.button(c.label, ()=>answer(c.value), {cls:'cpui-choice'}); } });
  if(focus) s.setFocus(focus); }); }
function message(title, text, {button='CLOSE'}={}){ return new Promise(res=>{ let done=false; const ok=()=>{ if(done) return; done=true; s.close(); res(); };
  const s=screen({title, text, back:ok, dismiss:()=>{ if(!done){ done=true; res(); } }, prompts:'a='+titleCase(button),
    build:api=>{ api.button(button, ok, {cls:'cpui-choice'}); } }); }); }
function titleCase(t){ return String(t).toLowerCase().replace(/\b[a-z]/g, c=>c.toUpperCase()); }

// ---- the Button Pictures choice ----
function picturesScreen(done){
  const s=screen({title:'Button Pictures', text:'How the buttons are drawn on these screens. Automatic follows the controller you use; a profile only changes the drawing, never which button is shown.',
    back:()=>{ s.close(); done&&done(); }, build:api=>{
      const now=api.line('', null, 'cpui-now'); const prev=api.section('', null); prev.classList.add('cpui-preview');
      const paint=()=>{ now.textContent='Now: '+PROFILE_NAME[PREF.choice]+(PREF.choice==='automatic'?' ('+(PROFILE_NAME[profileNow()]||'Keyboard')+')':'');
        prev.replaceChildren(); for(const [a,w] of [['a','A'],['b','B'],['select','SELECT'],['start','START'],['dpad','D-pad']]) prev.appendChild(buttonPrompt(a, w)); };
      for(const [k,name] of PROFILES){ const b=api.button(name, async ()=>{ const was=PREF.choice; PREF.choice=k; paint(); mark(); changed();
          if(PREF.save){ try{ await PREF.save(k); }catch(e){ PREF.choice=was; paint(); mark(); changed(); await message('Button Pictures', 'Your choice could not be saved, so it was not changed. '+((e&&(e.ccsWhy||e.message))||'')); s.refresh(); } } }, {cls:'cpui-radio'}); b.dataset.choice=k; }
      const mark=()=>api.el.querySelectorAll('[data-choice]').forEach(b=>{ const on=b.dataset.choice===PREF.choice; b.classList.toggle('on', on); b.setAttribute('aria-pressed', on?'true':'false'); });
      api.button('DONE', ()=>{ s.close(); done&&done(); }, {cls:'cpui-choice'});
      paint(); mark(); onPictures(paint);
      api.setFocus(Math.max(0, CHOICES.indexOf(PREF.choice))+0); } });
  return s; }

// ---- the CCS information page ----
function infoScreen(info, extra, done){
  const s=screen({title:info.title||'Classic Cart Studio', back:()=>{ s.close(); done&&done(); }, prompts:'dpad=Read;b=Back', cls:'cpui-info', build:api=>{
    const mark=doc().createElement('img'); mark.className='cpui-mark'; mark.src='brand-wordmark.png'; mark.alt='Classic Cart Studio'; api.body.appendChild(mark);
    for(const sec of info.sections||[]){ const x=api.section(sec.heading); api.readable(sec.text, x); }
    if(extra&&extra.length){ const x=api.section('This copy'); for(const l of extra) api.readable(l, x); }
    api.button('BACK TO THE GAME', ()=>{ s.close(); done&&done(); }, {cls:'cpui-choice'}); } });
  return s; }

// ---- Licenses & Source: the game's own licenses and notices (package data), the player's license and the notices of what it carries, and
// what the host says about its own parts (the browser engine). data: {game: [{title, covers, text}], notices: [{covers, text}],
// player: [{title, text}], host: [lines]}. Each license is read by scrolling (Up and Down), so a controller reads all of it ----
function licensesScreen(data, done){
  const s=screen({title:'Licenses & Source', back:()=>{ s.close(); done&&done(); }, prompts:'dpad=Read;b=Back', cls:'cpui-lic', build:api=>{
    if((data.game||[]).length||(data.notices||[]).length){ const x=api.section('This game');
      for(const n of data.notices||[]) api.readable(n.text, x);
      for(const l of data.game||[]){ api.line(l.title+(l.covers?' — '+l.covers:''), x, 'cpui-lic-title'); api.reader(l.text||'(The text of this license could not be read.)', x); } }
    if((data.player||[]).length){ const x=api.section('The game player'); for(const l of data.player){ api.line(l.title, x, 'cpui-lic-title'); api.reader(l.text||'(This text could not be read.)', x); } }
    if((data.host||[]).length){ const x=api.section('This app'); for(const l of data.host) api.readable(l, x); }
    api.button('BACK', ()=>{ s.close(); done&&done(); }, {cls:'cpui-choice'}); } });
  return s; }

// ---- Saved Progress: every kept save of this game (ccs-saves.js describe()), which ones are in use, export and import ----
// api: {id (the game's identity), describe(), useCart(family, generation), useHeld(family, generation, held), useState(build, slot, state),
//       usage(), exportNow() -> {where}, imports() -> [{name, size}], importFile(name) -> {summary}, gameRunning}
const D_MB=n=>n<1e6?(n/1e3).toFixed(1)+' KB':(n/1e6).toFixed(1)+' MB';   // decimal units, from bytes
function when(iso){ const d=new Date(iso); if(isNaN(d)) return 'at an unknown time'; return d.toLocaleString(undefined,{year:'numeric',month:'short',day:'numeric',hour:'numeric',minute:'2-digit',second:'2-digit'}); }   // with seconds: two saves made within a minute are told apart
function sourceWords(src){ const k=src&&src.kind||''; return k==='new'?'started in this version':k==='adopted'||k==='adopted-by-choice'?'continued from an earlier version':k==='new-by-choice'?'started over (the earlier save is kept)':k==='migration'?'copied from earlier save files':k==='import'?'imported':k==='transfer'?'moved from another place':k==='chosen'?'chosen from Saved Progress':k==='new-after-set-aside'?'started after an unusable save was set aside':'kept'; }
function savesScreen(api, done){
  let s;
  const reopen=async(focusText)=>{ if(s) s.close(); s=await build(); if(focusText){ const i=[...s.el.querySelectorAll('[data-nav]')].findIndex(b=>b.textContent.startsWith(focusText)); if(i>=0) s.setFocus(i); } };
  const build=async()=>{
    let info, use; try{ info=await api.describe(); use=await api.usage(); }catch(e){ await message('Saved Progress', ((e&&(e.ccsWhy||e.message))||'Saved progress could not be read.')+' Nothing was changed.'); done&&done(); return {close(){}, el:doc().createElement('div'), setFocus(){}}; }
    const why=e=>(e&&(e.ccsWhy||e.message))||String(e);
    return screen({title:'Saved Progress', text:'Every save of this game is kept here. The one in use is marked.', back:()=>{ s.close(); done&&done(); }, cls:'cpui-saves', build:x=>{
      const g=info.game;
      // a save the person chose to remove: asked first (exactly which save, and that it cannot be brought back), then removed, then said
      const rm=(label, title, text, fn, into, sub)=>{ if(!api.removeCart) return; x.button(label, async ()=>{ const yes=await ask(title, text, [{label:'REMOVE', value:true},{label:'BACK', value:false}], {focus:1});
          if(!yes){ s.refresh(); return; } let said;
          try{ await fn(); const u=await api.usage().catch(()=>null); said=['Save Removed', 'The save was removed from this computer.'+(u?' This game\'s save folder now holds '+u.files.toLocaleString('en-US')+' files ('+D_MB(u.bytes)+').':'')]; }
          catch(e){ said=['Saved Progress', why(e)]; }
          await message(said[0], said[1]); await reopen(); }, {into, sub, cls:'cpui-rm'}); };
      const GONE=' This cannot be undone: it is deleted from this computer, and Saved Progress no longer lists it.';
      if(!g){ x.line('No progress has been saved for this game yet.'); }
      else {
        const ownFam=f=>!api.family||f.family===api.family, others=Object.values(g.families).filter(f=>!ownFam(f));
        for(const fam of Object.values(g.families).filter(ownFam)){ const sec=x.section('Cartridge save');
          const gens=Object.values(fam.generations).sort((a,b)=>(b.meta.created||'').localeCompare(a.meta.created||''));
          for(const ge of gens){ const on=ge.meta.generation===fam.active, w=when(ge.meta.updated||ge.meta.created);
            const label=(on?'IN USE: ':'')+'Saved '+w, sub=sourceWords(ge.meta.source)+(ge.ok?'':' · this copy did not pass its check and is not used');
            if(on){ x.line(label+' — '+sub+'. The save in use cannot be removed: to remove it, choose another save first.', sec, 'cpui-on'); }
            else if(!ge.ok) x.line(label+' — '+sub, sec);
            else x.button('Play From This Save', async ()=>{ const yes=await ask('Play From This Save?', 'The game closes and starts again from the save of '+w+'. Your current cartridge save is kept in Saved Progress too.', [{label:'PLAY FROM THIS SAVE', value:true},{label:'BACK', value:false}]);
                if(!yes){ s.refresh(); return; } try{ await api.useCart(fam.family, ge.meta.generation); s.close(); done&&done({restart:true}); }catch(e){ await message('Saved Progress', why(e)); s.refresh(); } },
              {into:sec, sub:'Saved '+w+' · '+sub});
            if(!on) rm('Remove This Save…', 'Remove This Save?', 'The cartridge save from '+w+' ('+sub+') and the copies kept beside it are removed.'+GONE+' The save in use and every other save stay as they are.',
              ()=>api.removeCart(fam.family, ge.meta.generation), sec, 'Saved '+w);
            for(const h of ge.held||[]){ const hw=when(h.added||h.created), hs=(h.source&&h.source.kind==='import'?'imported ':'')+hw;
              if(!h.ok) x.line('A kept copy from '+hw+' did not pass its check and is not used.', sec);
              else x.button('Play From This Save', async ()=>{ const yes=await ask('Play From This Save?', 'The game closes and starts again from this kept copy ('+hs+'). Your current cartridge save is kept in Saved Progress too.', [{label:'PLAY FROM THIS SAVE', value:true},{label:'BACK', value:false}]);
                  if(!yes){ s.refresh(); return; } try{ await api.useHeld(fam.family, ge.meta.generation, h.held); s.close(); done&&done({restart:true}); }catch(e){ await message('Saved Progress', why(e)); s.refresh(); } },
                {into:sec, sub:'A copy kept beside it · '+hs});
              rm('Remove This Copy…', 'Remove This Copy?', 'The copy kept beside the save from '+w+' ('+hs+') is removed.'+GONE+' Every other save stays as it is.',
                ()=>api.removeHeld(fam.family, ge.meta.generation, h.held), sec, 'A copy kept beside it · '+hs); } } }
        const builds=Object.entries(g.builds); const mine=builds.filter(([b])=>b===api.build), other=builds.filter(([b])=>b!==api.build);
        if(!Object.values(g.families).some(ownFam)) x.line('No cartridge save has been kept for this game yet.', x.section('Cartridge save'));
        if(!mine.some(([,b])=>Object.keys(b.slots).length)) x.line('No slot has been saved in this version of the game yet.', x.section('Save slots'));
        for(const [build,b] of mine){ if(!Object.keys(b.slots).length) continue; const sec=x.section('Save slots');
          for(const [slot,sl] of Object.entries(b.slots).sort()){ const name=slot==='continue'?'The earlier automatic save':'Slot '+slot.slice(4);
            const gens=sl.generations.slice().reverse();
            for(const st of gens){ const on=st.state===sl.active, t=when(st.written), h=st.header||{};
              // stored is not the same as loadable: a state made by a player this one cannot load (another kind of device, another
              // emulation core) stays kept with its own identity and is never offered as if it would load (the game player decides)
              const foreign=api.canLoad&&!api.canLoad(h), made=foreign?' · made by '+(h.platform||'another player')+(h.core_version?' with emulation core '+h.core_version:'')+': this player cannot load it':'';
              if(on) x.line('IN USE: '+name+', saved '+t+made, sec, 'cpui-on');
              else if(!st.ok) x.line(name+', saved '+t+': this copy did not pass its check and is not used.', sec);
              else if(foreign) x.line('Kept: '+name+', saved '+t+made+'.', sec);
              else x.button('Put Back in '+name, async ()=>{ try{ await api.useState(build, slot, st.state); await reopen('Put Back'); }catch(e){ await message('Saved Progress', why(e)); s.refresh(); } },
                {into:sec, sub:'An earlier save in '+name+', saved '+t+(sl.active?'':' (the slot is empty now)')});
              if(on) rm('Remove and Empty '+name+'…', 'Remove This Save and Empty '+name+'?', 'The save in '+name+', saved '+t+', is removed, and '+name+' becomes empty.'+GONE+' Every other save stays as it is.',
                ()=>api.removeState(build, slot, st.state, {emptySlot:true}), sec, 'In use: '+name+', saved '+t);
              else rm('Remove This Save…', 'Remove This Save?', 'The earlier save in '+name+', saved '+t+', is removed.'+GONE+' The save in '+name+' and every other save stay as they are.',
                ()=>api.removeState(build, slot, st.state), sec, 'An earlier save in '+name+', saved '+t); } } }
        // another version's saves take room too: listed by their own records and removable one by one, never loaded or played here (this
        // version cannot use them); each removal names its own family or build, which the saves model checks against that save's record
        const VER='another version of this game', OTHER_NOTE=' This version cannot use it; removing it changes nothing in this version.';
        if(others.length||other.some(([,b])=>Object.values(b.slots).some(sl=>sl.generations.length))){ const sec=x.section('Other versions of this game');
          x.line('These saves belong to other versions of this game. This version cannot load or play from them; they stay until you remove them.', sec);
          for(const fam of others){ const gens=Object.values(fam.generations).sort((a,b)=>(b.meta.created||'').localeCompare(a.meta.created||''));
            for(const ge of gens){ const on=ge.meta.generation===fam.active, w=when(ge.meta.updated||ge.meta.created), lab='Cartridge save of '+VER+', saved '+w+(on?' (the one that version uses)':'');
              if(on) rm('Remove This Save…', 'Remove This Save?', 'The cartridge save from '+w+' that '+VER+' uses is removed, with the copies kept beside it. That version then starts without a cartridge save.'+GONE+OTHER_NOTE,
                ()=>api.removeCart(fam.family, ge.meta.generation, {otherVersionInUse:true}), sec, lab);
              else rm('Remove This Save…', 'Remove This Save?', 'The cartridge save from '+w+' of '+VER+' is removed, with the copies kept beside it.'+GONE+OTHER_NOTE,
                ()=>api.removeCart(fam.family, ge.meta.generation), sec, lab);
              for(const h of ge.held||[]){ const hw=when(h.added||h.created);
                rm('Remove This Copy…', 'Remove This Copy?', 'The copy kept beside the cartridge save from '+w+' of '+VER+' ('+hw+') is removed.'+GONE+OTHER_NOTE,
                  ()=>api.removeHeld(fam.family, ge.meta.generation, h.held), sec, 'A copy kept beside it · '+hw); } } }
          for(const [build,b] of other) for(const [slot,sl] of Object.entries(b.slots).sort()){ const name=slot==='continue'?'The earlier automatic save':'Slot '+slot.slice(4);
            for(const st of sl.generations.slice().reverse()){ const on=st.state===sl.active, t=when(st.written), lab=name+' of '+VER+' (its file '+build.slice(0,8)+'…), saved '+t+(on?' (in that slot)':'');
              if(on) rm('Remove and Empty That Slot…', 'Remove This Save and Empty '+name+' of That Version?', 'The save in '+name+' of '+VER+', saved '+t+', is removed, and that slot becomes empty for that version.'+GONE+OTHER_NOTE,
                ()=>api.removeState(build, slot, st.state, {emptySlot:true}), sec, lab);
              else rm('Remove This Save…', 'Remove This Save?', 'The save in '+name+' of '+VER+', saved '+t+', is removed.'+GONE+OTHER_NOTE,
                ()=>api.removeState(build, slot, st.state), sec, lab); } } }
      }
      if(use){ x.line('This game\'s save folder holds '+use.files.toLocaleString('en-US')+' files ('+D_MB(use.bytes)+') of at most '+use.limits.files.toLocaleString('en-US')+' files ('+D_MB(use.limits.bytes)+'). Nothing is removed by itself: a save goes only when you remove it here. When the folder is full, new saves are refused and the earlier ones stay.', null, 'cpui-usage'); }
      if(api.exportNow) x.button('Export Saved Progress', async ()=>{ try{ const r=await api.exportNow(); await message('Saved Progress Exported', 'Every save of this game was written to '+r.where+'.'); }catch(e){ await message('Saved Progress Was Not Exported', ((e&&(e.ccsWhy||e.message))||String(e))+' Nothing was changed.'); } s.refresh(); });
      if(api.imports) x.button('Import Saved Progress…', async ()=>{ await importScreen(api); await reopen('Import'); });
      x.button('DONE', ()=>{ s.close(); done&&done(); }, {cls:'cpui-choice'}); } }); };
  reopen(); }
async function importScreen(api){
  let list=[]; try{ list=await api.imports(); }catch(e){ await message('Import Saved Progress', ((e&&(e.ccsWhy||e.message))||String(e))+' Nothing was changed.'); return; }
  return new Promise(res=>{ const s=screen({title:'Import Saved Progress', text:list.length?'Choose an exported file from '+(api.importWhere||'the import folder')+'. Importing adds its saves beside the ones here; the saves in use stay in use.':'There is no exported file in '+(api.importWhere||'the import folder')+'. Put a file exported from Saved Progress there, then choose Import again.',
    back:()=>{ s.close(); res(); }, build:x=>{
      for(const f of list) x.button(f.name, async ()=>{ try{ const r=await api.importFile(f.name); await message('Saved Progress Imported', r.summary||'The saves were added.'); }catch(e){ await message('Nothing Was Imported', ((e&&(e.ccsWhy||e.message))||String(e))); } s.close(); res(); }, {sub:D_MB(f.size)});
      x.button('BACK', ()=>{ s.close(); res(); }, {cls:'cpui-choice'}); } }); }); }

// ---- the button prompts under the game player's own menus (gp_host_prompts), in the stage rectangle it names ----
function playerPrompts(p, surface){ const box=surface&&surface.promptsBox&&surface.promptsBox(); if(!box) return;
  if(!p){ box.hidden=true; box.replaceChildren(); box._p=null; return; } box._p=p; box._s=surface;
  // not shown until it has a place: a picture not laid out yet (no size) leaves it hidden, and it is tried again each frame until it has one
  const place=()=>{ const r=surface.stageRect(), er=surface.el.getBoundingClientRect(); if(!r.width){ box.style.visibility='hidden'; let n=0; const retry=()=>{ if(box._p!==p) return; const q=surface.stageRect(); if(q.width) place(); else if(++n<120) root.requestAnimationFrame(retry); }; root.requestAnimationFrame(retry); return; }
    box.style.visibility=''; const k=r.width/1280;
    box.style.left=(r.left-er.left+p.x*k)+'px'; box.style.top=(r.top-er.top+p.y*k)+'px'; box.style.width=(p.w*k)+'px'; box.style.height=(p.h*k)+'px'; box.style.fontSize=Math.max(12, Math.round(17*k))+'px'; };
  promptRow(box, p.spec); place();
  // placed again whenever the picture's size or place changes (a window that settles after the menu appeared, a resize, maximize):
  // never left where an earlier size put it
  box._place=place; if(!box._watch){ const again=()=>{ if(box._place&&!box.hidden) box._place(); }; box._watch=true;
    try{ new root.ResizeObserver(again).observe(surface.el); }catch(e){} root.addEventListener('resize', again); root.requestAnimationFrame(again); } }
onPictures(()=>{ for(const box of doc()?doc().querySelectorAll('.cpprompts'):[]) if(box._p) playerPrompts(box._p, box._s); });

const CCSUI = {PROFILES, CHOICES, PICTURE_SET, picture, labelOf, bindingsFor, autoProfile, profileNow, currentInput, prompt, promptRow, screen, ask, message, picturesScreen, infoScreen, licensesScreen, savesScreen, playerPrompts, openScreens:()=>STACK.map(s=>s.el.querySelector("h1").textContent),
  setPictureChoice(c, save){ PREF.choice=CHOICES.includes(c)?c:'automatic'; if(save!==undefined) PREF.save=save; changed(); }, pictureChoice:()=>PREF.choice};
root.CCSUI = CCSUI;
})(typeof window!=='undefined'?window:this);
