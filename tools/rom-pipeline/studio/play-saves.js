// ---- the saved games of a game the app's own native player plays (the Preview's HOME; Classic Cart Studio for Windows): the player asks,
// this page answers with the app's one saved-games model (ccs-saves.js) over the data folder's store, through the backend that holds that
// store for the player's whole run (its one writer). The same model, library and saves as ClassicCartStudio.exe --play and the Studio's
// Play on PC: a game opened here gets its earlier files caught up and the approved question when it needs one; every write the player
// makes is stored by the model and confirmed, or refused with the model's reason (said here too: the player puts its copy back). ----
const PSV={gen:0, session:null, ran:0};
const psvSleep=ms=>new Promise(r=>setTimeout(r, ms));
const psvB64=u8=>{ let s=''; for(let i=0;i<u8.length;i+=0x8000) s+=String.fromCharCode.apply(null, u8.subarray(i, i+0x8000)); return btoa(s); };
const psvUnB64=s=>{ const b=atob(s), u=new Uint8Array(b.length); for(let i=0;i<b.length;i++) u[i]=b.charCodeAt(i); return u; };
const psvWhy=e=>(e&&(e.ccsWhy||e.message))||String(e);
// the data folder's store as the model's store (names and sizes, limits, a file, a change, a native lock's state): only for this player's run
function psvStore(sid){
  const call=(op, x={})=>capi('/api/play/store',{method:'POST', body:Object.assign({session:sid, op}, x), timeout:120000}).then(r=>{
    if(r&&r.ok) return r.value; const e=new Error((r&&r.why)||'The saved games could not be reached.'); e.ccsWhy=e.message; e.code=(r&&r.code)||'store'; throw e; });
  return {list:()=>call('list'), limits:()=>call('limits'), lockState:p=>call('lockState',{p}),
    get:async p=>{ const v=await call('get',{p}); return v==null?undefined:{path:p, bytes:psvUnB64(v)}; },
    apply:j=>{ const u=j.u8||j.bytes; return call('apply',{job:{op:j.op, p:j.p, to:j.to, bytes:u?psvB64(new Uint8Array(u)):undefined}}); }}; }
// a game's files for the player: exactly what the model presents for this build (its cartridge save, slots and notes), then "ready"
async function psvFiles(seq, view){ const out=[];
  for(const f of await view.all()) if(f.path.startsWith('/data/saves/')) out.push({saves:'file', seq, p:f.path, b64:psvB64(new Uint8Array(f.bytes))});
  out.push({saves:'ready', seq}); return out; }
const SHA64=/^[0-9a-f]{64}$/;
async function psvAnswer(st, m){
  const seq=m.seq|0;
  if(m.saves==='prepare'){ if(!SHA64.test(m.sha||'')) return [{saves:'refused', seq, why:'This game has no exact identity, so its saves are not opened.'}];
    const id={content_sha256:m.sha, build_content_sha256:m.sha, cart_layout:null, title:String(m.title||'').slice(0,120)}; st.cur={seq, id, title:id.title};
    try{ const o=await CCSSaves.openLibraryGame(st.store, id); if(o.ask) return [{saves:'ask', seq, title:id.title}]; st.games.set(m.sha, o.view); return await psvFiles(seq, o.view); }
    catch(e){ return [{saves:'refused', seq, why:psvWhy(e)}]; } }
  if(m.saves==='choice'){ const c=st.cur; if(!c||c.seq!==seq) return [{saves:'refused', seq, why:'This game is not being opened any more.'}];
    if(m.choice==='back') return [{saves:'refused', seq, why:''}];
    try{ const o=await CCSSaves.openLibraryGame(st.store, c.id, {choice:m.choice==='fresh'?'fresh':'use'}); st.games.set(c.id.content_sha256, o.view); return await psvFiles(seq, o.view); }
    catch(e){ return [{saves:'refused', seq, why:psvWhy(e)}]; } }
  if(m.saves==='put'||m.saves==='del'||m.saves==='move'){ const sha=(/^\/data\/saves\/([0-9a-f]{64})\//.exec(m.p||'')||[])[1], view=sha&&st.games.get(sha);
    if(!view) return [{saves:'failed', seq, why:'This game\'s saves are not open, so this save was not stored.'}];
    try{ await view.apply({op:m.saves, p:m.p, to:m.to, u8:typeof m.b64==='string'?psvUnB64(m.b64):undefined}); return [{saves:'done', seq}]; }
    catch(e){ const why=psvWhy(e); try{ toast(`A save of ${(st.cur&&st.cur.title)||'the game'} was not stored: ${why}`); }catch(x){} return [{saves:'failed', seq, why}]; } }
  return []; }
// the answers go back in order, in parts the backend takes (a part holds lines up to about 12 MB)
async function psvSend(sid, lines){ let part=[], n=0;
  const flush=async()=>{ if(!part.length) return; const r=await capi('/api/play/saves-reply',{method:'POST', body:{session:sid, lines:part}, timeout:120000}).catch(()=>null); part=[]; n=0; return r; };
  for(const l of lines){ const k=(l.b64?l.b64.length:0)+200; if(n+k>12e6) await flush(); part.push(l); n+=k; } await flush(); }
// one player's run: its requests answered one at a time, in the order it made them, until it ends
async function psvRun(sid){
  if(!sid||PSV.session===sid) return; const gen=++PSV.gen; PSV.session=sid; PSV.ran++;
  const st={store:psvStore(sid), games:new Map(), cur:null}; let after=0;
  while(PSV.gen===gen){
    let r; try{ r=await capi('/api/play/saves-wait?session='+encodeURIComponent(sid)+'&after='+after,{timeout:40000}); }catch(e){ await psvSleep(1000); continue; }
    if(!r||!r.ok){ await psvSleep(500); continue; }
    for(const q of r.requests||[]){ if(PSV.gen!==gen) return; after=q.i; await psvSend(sid, await psvAnswer(st, q.msg||{})); }
    if(r.ended) break; }
  if(PSV.gen===gen) PSV.session=null; }
