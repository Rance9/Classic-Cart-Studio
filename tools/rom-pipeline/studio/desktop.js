// ---- Classic Cart Studio for Windows: website -> desktop collection handoff, durable desktop state and the first-run onboarding ----
//      Website (Edge): "Continue in Desktop App" offers the current collection (schema 4 manifest, exact versions) to the backend on
//      127.0.0.1 (exact origin, bounded, idempotent by offer id), then opens the app through classiccartstudio://handoff?offer=<id> (an id,
//      never data). Desktop (WebView2): the page asks the backend for pending offers (desktop principal), shows a confirmation, keeps
//      the current collection as a snapshot, applies the manifest through the same code path as a collection file, and stores the
//      browser-side state durably through the backend (desktop-state.json) so it survives WebView2 profile loss.
const HKEY='studio-handoff-v1', DSKEY='studio-handoff-done-v1';
const DESKTOP_KEYS=[KEY,FKEY,VKEY,DKEY,CKEY,SKEY,EKEY,WKEY];
function uuid(){ try{ if(crypto.randomUUID) return crypto.randomUUID(); }catch(e){} return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g,c=>{ const r=Math.random()*16|0; return (c==='x'?r:(r&3|8)).toString(16); }); }
function offerId(){ const fp=collFingerprint(); let h=null; try{ h=JSON.parse(localStorage.getItem(HKEY)||'null'); }catch(e){} if(!h||h.fp!==fp){ h={id:uuid(),fp}; try{ localStorage.setItem(HKEY,JSON.stringify(h)); }catch(e){} } return h.id; }
// Classic Cart Studio for Windows runs on Windows PCs only: offer it in a Windows desktop browser (whatever the window width), never on a
// phone, tablet or Mac. The browser's own platform report decides, not the screen size.
function ccsWindowsDesktop(){ const ua=navigator.userAgent||'', p=(navigator.userAgentData&&navigator.userAgentData.platform)||''; if(p&&p!=='Windows') return false; return /Windows NT/.test(ua)&&!/Android|iPhone|iPad|iPod|Windows Phone|Mobile/i.test(ua); }
function desktopAvailable(){ return CO.hosted&&!CO.desktop&&!CO.file&&ccsWindowsDesktop(); }
// ---- the invitation (website on a Windows PC only; never in the installed application). Elsewhere, what needs the Windows app says so ----
function desktopInvite(reason){
 if(CO.hosted&&!CO.desktop&&!CO.file&&!ccsWindowsDesktop()){ openColl('Needs a Windows PC','', `${reason?`<div class="msgbox">${esc(reason)}</div>`:''}<p class="lead">Classic Cart Studio for Windows runs on a Windows PC. On this device you can build, organize and back up collections.</p><div class="acts"><span class="sp"></span><button class="btn" id="dvOk">OK</button></div>`); $('dvOk').onclick=closeColl; return true; }
 if(!desktopAvailable()) return false; const n=sel.size;
 openColl('Classic Cart Studio for Windows','', `<p class="lead">${reason?esc(reason)+' ':''}${n?`"${esc(COLL.name)}" (${n} game${n===1?'':'s'}) comes with you.`:''}</p>
  <p class="small">If it is installed, it opens. If not, you can download it. If your browser asks to open Classic Cart Studio or to reach apps on this device, choose <b>Open</b> or <b>Allow</b>.</p>
  <div class="acts"><button class="btn ghost" id="dvKeep">Not Now</button><span class="sp"></span><button class="btn hk" id="dvGo">Open or Install the Windows App</button></div>`);
 $('dvKeep').onclick=closeColl; $('dvGo').onclick=startHandoff; return true; }
// ---- is the app installed? The browser hands a classiccartstudio:// link to the app only when it is installed, and the page then loses focus
//      (the browser asks to open it, or the app comes to the front). No sign of that within a few seconds: not installed ----
function appLaunchProbe(url, wait){ return new Promise(res=>{ let done=false; const onB=()=>fin(true), onV=()=>{ if(document.hidden) fin(true); };
 const fin=v=>{ if(done) return; done=true; removeEventListener('blur',onB); document.removeEventListener('visibilitychange',onV); hoLog('probe '+v); res(v); };
 addEventListener('blur',onB); document.addEventListener('visibilitychange',onV);
 let f=$('ccsLaunch'); if(!f){ f=document.createElement('iframe'); f.id='ccsLaunch'; f.setAttribute('aria-hidden','true'); f.style.cssText='display:none;width:0;height:0;border:0'; document.body.appendChild(f); }
 try{ f.src=url; }catch(e){} setTimeout(()=>fin(false), wait||3000); }); }
// not installed: ask whether to download it (the newest release); the collection waits in this browser
function appInstallOffer(){ openColl('Install Classic Cart Studio?','', `<p class="lead">Classic Cart Studio for Windows is not installed on this computer. Download it now? It is free.</p><p class="small">Your collections stay here. After installing, choose <b>Open or Install the Windows App</b> again.</p><div class="acts"><button class="btn ghost" id="aiNo">Not Now</button><span class="sp"></span><button class="btn hk" id="aiGo">Download CCS</button></div>`);
 $('aiNo').onclick=closeColl; $('aiGo').onclick=()=>{ closeColl(); ccsDownloadLatest(); }; }
// no collection yet: open (or install) the app without a handoff
async function openAppOnly(){ openColl('Classic Cart Studio for Windows','', '<div class="msgbox">Looking for Classic Cart Studio on this computer…</div>');
 if(!await appLaunchProbe('classiccartstudio://open')) return appInstallOffer();
 openColl('Classic Cart Studio for Windows','', `<div class="msgbox ok">Opening Classic Cart Studio. If Windows asks, choose <b>Open</b>.</div><div class="acts"><span class="sp"></span><button class="btn" id="hoClose">Close</button></div>`); $('hoClose').onclick=closeColl; }
async function offerCollection(body){ try{ const resp=await fetch(CO.base+'/api/handoff/offer',lnaInit({method:'POST',headers:{'Content-Type':'application/json','X-CCS-Protocol':String(CO.REQ_PROTOCOL)},body:JSON.stringify(body),cache:'no-store'})); const j=await resp.json().catch(()=>({})); return {ok:resp.ok&&!!j.ok,status:resp.status,error:j.error,pending:j.pending}; }catch(e){ return {ok:false,unreachable:true,denied:await lnaDenied()}; } }
function launchApp(id){ const u='classiccartstudio://handoff?offer='+encodeURIComponent(id); let f=$('ccsLaunch'); if(!f){ f=document.createElement('iframe'); f.id='ccsLaunch'; f.setAttribute('aria-hidden','true'); f.style.cssText='display:none;width:0;height:0;border:0'; document.body.appendChild(f); } try{ f.src=u; }catch(e){} }
window.HO_DBG=(()=>{ try{ return JSON.parse(sessionStorage.getItem('ccs-trace')||'[]'); }catch(e){ return []; } })(); function hoLog(x){ try{ HO_DBG.push([Date.now()%100000,x]); if(HO_DBG.length>80) HO_DBG.shift(); sessionStorage.setItem('ccs-trace',JSON.stringify(HO_DBG)); }catch(e){} }
hoLog('page load nav='+((performance.getEntriesByType('navigation')[0]||{}).type||'?'));
(function(){ const _o=openColl,_c=closeColl; window.openColl=function(t){ hoLog('openColl '+t); return _o.apply(this,arguments); }; window.closeColl=function(){ hoLog('closeColl from '+((new Error().stack||'').split(String.fromCharCode(10))[2]||'').trim().slice(0,80)); return _c.apply(this,arguments); }; window.addEventListener('beforeunload',()=>hoLog('unload')); })();
async function startHandoff(ids){ hoLog('start avail='+desktopAvailable()+' sel='+sel.size); if(!desktopAvailable()) return; if(Array.isArray(ids)&&typeof suEnsure==='function'){ try{ await suEnsure(ids.map(id=>CS.items[id]).filter(Boolean)); }catch(e){ toast(`Nothing was sent: ${e.message}.`); return; } } const bundle=Array.isArray(ids)&&typeof csBundle==='function'?csBundle(ids, {export:true}).collections:null; if(!sel.size&&!(bundle&&bundle.some(r=>(r.sel||[]).length))){ openAppOnly(); return; } const id=bundle?uuid():offerId(); const man=buildManifest(); if(bundle) man.ccs_collections=bundle; const body={id,name:bundle&&bundle.length>1?`${bundle.length} collections`:COLL.name,collection:man}; const n=man.count; const stage=t=>{ openColl('Classic Cart Studio for Windows','', `<div class="msgbox">${t}</div><div class="acts"><span class="sp"></span><button class="btn ghost" id="hoStop">Cancel</button></div>`); $('hoStop').onclick=closeColl; procSet('collm','running'); };
 stage('Looking for Classic Cart Studio on this computer…');
 let r=await offerCollection(body); hoLog('first offer '+JSON.stringify(r));
 if(r.ok){ launchApp(id); return handoffDone(id,n,true); }
 if(r.denied) return handoffFallback(id,n,'denied');
 if(!r.unreachable) return handoffFallback(id,n,'refused',r.error);
 if(!await appLaunchProbe('classiccartstudio://handoff?offer='+encodeURIComponent(id))){ appInstallOffer();
  for(let i=0;i<20;i++){ await new Promise(res=>setTimeout(res,3000)); if(!$('collm').classList.contains('open')||$('collTitle').textContent!=='Install Classic Cart Studio?') return; r=await offerCollection(body); if(r.ok) return handoffDone(id,n,false); }
  return; }
 stage('Opening Classic Cart Studio… If Windows asks, choose <b>Open</b>. Waiting up to a minute for the app to start.');
 await new Promise(res=>setTimeout(res,4000));   /* the app needs a few seconds; probing a closed port repeatedly makes the browser back off from it, so wait first and poll gently */
 for(let i=0;i<20;i++){ await new Promise(res=>setTimeout(res,3000)); if(!$('collm').classList.contains('open')||$('collTitle').textContent!=='Classic Cart Studio for Windows'){ hoLog('loop left: '+($('collm').classList.contains('open')?'title='+$('collTitle').textContent:'closed')); return; }   /* Cancel or Close stops offering */ r=await offerCollection(body); hoLog('poll '+i+' '+JSON.stringify(r)); if(r.ok) return handoffDone(id,n,false); if(r.denied) return handoffFallback(id,n,'denied'); if(!r.unreachable) return handoffFallback(id,n,'refused',r.error); }
 handoffFallback(id,n,'absent'); }
function handoffDone(id,n,wasRunning){ openColl('Collection Sent to the Windows App','', `<div class="msgbox ok"><b>"${esc(COLL.name)}" (${n} game${n===1?'':'s'}) was sent to Classic Cart Studio.</b> ${wasRunning?'Switch to its window.':'Switch to its window (if Windows asks, choose Open).'} The app asks before adding it. It also stays in this browser.</div><div class="acts"><button class="btn ghost" id="hoAgain">It Did Not Open</button><span class="sp"></span><button class="btn" id="hoOk">Done</button></div>`); $('hoOk').onclick=closeColl; $('hoAgain').onclick=()=>handoffFallback(id,n,'absent'); }
function handoffFallback(id,n,why,err){ const dl=why==='absent';
 openColl(dl?'Classic Cart Studio Did Not Start':'Could Not Send the Collection','', `<div class="msgbox warn">${dl?'Classic Cart Studio did not answer. Start it from the Start menu, then choose <b>Open or Install the Windows App</b> again. If it is not installed, download it below. Your collection stays in this browser.':why==='denied'?'Your browser blocked this website from reaching apps on your device. Allow it under the lock icon → <b>Permissions for this site</b> → <b>Local network access</b> and try again, or use the file below.':`Classic Cart Studio did not accept the collection${err?' ('+esc(err)+')':''}. It may be out of date: update it, or use the file below.`}</div>
  ${dl?'<div class="msgbox" id="dl"><b>Download Classic Cart Studio</b><div class="small">Looking up the latest version…</div></div>':''}
  <div class="msgbox"><b>Use a Collection File Instead</b><div class="small">Save "${esc(COLL.name)}" as a collection file (.json: the list of games, without game files), then in Classic Cart Studio choose <b>My Collections → Restore From a Backup File…</b> and pick that file.</div><div class="acts" style="margin-top:8px"><button class="btn hk" id="hoFile">Save Collection File</button><button class="btn ghost" id="hoRetry">Try Again</button><span class="sp"></span><button class="btn" id="hoClose">Close</button></div></div>`);
 if(dl) renderDownload($('dl')); $('hoFile').onclick=()=>$('export').click(); $('hoRetry').onclick=startHandoff; $('hoClose').onclick=closeColl; }
// ---- desktop side: pending offers, confirmation, onboarding ----
let HANDOFF_BUSY=false, INBOX_T=null;
function doneSet(){ try{ return new Set(JSON.parse(localStorage.getItem(DSKEY)||'[]')); }catch(e){ return new Set(); } }
function markDone(id){ const s=doneSet(); s.add(id); try{ localStorage.setItem(DSKEY,JSON.stringify([...s].slice(-50))); }catch(e){} }
window.__ccsHandoff=function(id){ if(!/^[A-Za-z0-9-]{8,64}$/.test(String(id||''))) return; if(!CO.desktop||!CO.ok){ window.__ccsPendingOffer=id; return; } desktopOfferDialog(id); };
async function desktopCheckInbox(){ if(!CO.desktop||!CO.ok||HANDOFF_BUSY) return; const r=await capi('/api/handoff/pending',{timeout:6000}); if(!r.ok) return; hoLog('inbox '+(r.pending||[]).length); const done=doneSet(); const item=(r.pending||[]).find(p=>!done.has(p.id)); if(item) desktopOfferDialog(item.id); }   // a taken offer that was never confirmed (the dialog did not get to open) is offered again; confirmed ones are in the done set
function manifestItems(m){ return m.schema==='nes-classic-collection/4'?(m.selections||[]):(m.games||[]); }
async function desktopOfferDialog(id){ if(HANDOFF_BUSY) return; HANDOFF_BUSY=true; hoLog('offer dialog '+id); const t0=Date.now(); const r=await capi('/api/handoff/take',{method:'POST',body:{id},timeout:30000}); hoLog('take '+r.ok+' '+(Date.now()-t0)+'ms '+(r.error||'')+' '+(r.status||'')); if(!r.ok){ HANDOFF_BUSY=false; toast(r.error||'That collection is no longer available'); return; }
 const o=r.offer, m=o.collection||{}; const many=Array.isArray(m.ccs_collections)?m.ccs_collections:null; const items=manifestItems(m); const n=many?many.reduce((a,c)=>a+((c&&c.sel)||[]).length,0):items.length; const alt=items.filter(s=>s.revision_decision==='alternate'||s.multiple_versions).length; const unknown=items.filter(s=>!byId[s.version_id||s.game_id]).length; const cur=sel.size; const st=collStatus();
 openColl(many&&many.length>1?'Collections from the Website':'Collection from the Website','', `<div class="msgbox ok">${many&&many.length>1?`<b>${many.length} collections</b> (${many.map(c=>esc(c.name)).join(', ')})`:`<b>"${esc(o.name)}"</b>`} · ${n} game${n===1?'':'s'}${alt?` · ${alt} with a chosen version`:''}${unknown?` · <span style="color:var(--warn)">${unknown} not in this Game Library</span>`:''}</div>
  <p class="small">Every game keeps the exact version chosen; game files are not included.</p>
  <p class="small">${many&&many.length>1?'They are added':'It is added'} to <b>My Collections</b> as ${many&&many.length>1?'new collections':'a new collection'}. Your collections here are not changed${cur?` ("${esc(COLL.name)}" stays as it is)`:''}.</p>
  <div class="acts"><button class="btn ghost" id="hoCancel">Not Now</button><span class="sp"></span><button class="btn hk" id="hoOpen">Save to My Collections</button></div>`);
 hoLog('dialog open'); $('hoCancel').onclick=()=>{ hoLog('cancel clicked'); HANDOFF_BUSY=false; closeColl(); };
 if($('hoSnap')) $('hoSnap').onclick=()=>{ snapshotFromManifest(m,o.name); markDone(id); capi('/api/handoff/discard',{method:'POST',body:{id}}); HANDOFF_BUSY=false; closeColl(); toast(`"${o.name}" kept as a snapshot`); };
 $('hoOpen').onclick=async()=>{ if(many) await csImportObject({schema:CBUNDLE_SCHEMA, collections:many}, o.name); else await csImportObject(m, o.name); markDone(id); capi('/api/handoff/discard',{method:'POST',body:{id}}); HANDOFF_BUSY=false; collectionReady(); }; }
function snapshotFromManifest(m,name){ const items=manifestItems(m); const ids=items.map(s=>s.version_id||s.game_id).filter(id=>byId[id]); const dec={}; items.forEach(s=>{ const id=s.version_id||s.game_id; if(byId[id]&&(s.revision_decision==='alternate'||s.revision_decision==='factory')) dec[id]=s.revision_decision; }); const multi={}; items.forEach(s=>{ const g=byId[s.version_id||s.game_id]; if(g&&s.multiple_versions&&g.title_id) multi[g.title_id]=true; });
 const snaps=JSON.parse(localStorage.getItem(SKEY)||'[]'); snaps.unshift({at:new Date().toISOString(),reason:'sent from the website',name:name||m.name||'Collection',sel:ids,decisions:dec,pref:{},multi,avail:(m.available_library||[]).filter(id=>byId[id]),fav:[...fav],baseline:m.baseline||null,fp:null}); localStorage.setItem(SKEY, JSON.stringify(snaps.slice(0,12))); desktopStateDirty(); }
function collectionReady(){ const n=sel.size; openColl('Collection Added','', `<p class="lead">The collection has <b>${n} game${n===1?'':'s'}</b>. Next, find their game files on this computer so they can be prepared for your NES Classic.</p>
  <p class="small">Only the folder you choose is scanned, and your files are never changed. Games without a game file stay in the collection, marked as missing.</p>
  <div class="acts"><button class="btn ghost" id="crLater">Later</button><button class="btn secondary" id="crReview">Review Collection</button><span class="sp"></span><button class="btn hk" id="crFind">Find Game Files…</button></div>`);
 $('crLater').onclick=closeColl; $('crReview').onclick=()=>{ closeColl(); $('trayBtn').click(); }; $('crFind').onclick=()=>importGames('folder'); }
// ---- durable desktop state: the browser-side keys mirrored into desktop-state.json through the backend ----
// Every write of the durable copy goes through one queue (desktopStateWrite): one at a time, its snapshot taken when its turn comes, each
// naming the durable copy's revision it replaces (DSTATE_REV: from the startup read, then from each accepted write). The backend refuses a
// write whose revision is no longer the current one, so a request that arrives late can never land over a newer copy. Nothing is written,
// and no replaced game's earlier file is removed, before the startup read succeeded (window.__dstateReady, desktopStateStart).
let DSTATE_T=null, DSTATE_LAST='', DSTATE_REV=null, DSTATE_Q=Promise.resolve(), DSTATE_FAILS=0, DSTATE_RETRY_T=null;
function desktopStateSnapshot(){ const ls={}; DESKTOP_KEYS.forEach(k=>{ const v=localStorage.getItem(k); if(v!=null) ls[k]=v; }); return {ls, collection_name:COLL.name, count:sel.size, modified:COLL.modified||null, app:'classic-cart-studio', page:1}; }
function desktopStateDirty(){ if(!CO.desktop) return; clearTimeout(DSTATE_T); DSTATE_T=setTimeout(desktopStatePush,1000); }
async function desktopStatePush(){ if(!CO.desktop||!CO.ok) return; if(typeof CS_STATE!=='undefined'&&CS_STATE!=='ok') return;   /* collections that could not be read are never pushed over the durable copy */ if(!window.__dstateReady){ desktopStateDirty(); return; }   /* never before the durable copy was read back: an empty start must not overwrite it */ return desktopStateWrite(false); }
function desktopStateWrite(force){ const run=DSTATE_Q.then(()=>desktopStateSend(force)); DSTATE_Q=run.catch(()=>false); return run; }
// one write (its turn in the queue): true when the durable copy now holds this page's copy. A refusal because an earlier write of this page
// landed meanwhile (the revision moved on) is written again over it, from the newer copy this page holds now
async function desktopStateSend(force){ if(!CO.desktop) return true;
 if(!CO.ok||(typeof CS_STATE!=='undefined'&&CS_STATE!=='ok')||!window.__dstateReady||!Number.isInteger(DSTATE_REV)) return false;
 for(let i=0;i<3;i++){ const st=desktopStateSnapshot(), s=JSON.stringify(st.ls); if(!force&&s===DSTATE_LAST) return true;
  let r; try{ r=await capi('/api/desktop/state',{method:'POST',body:{state:st, base_rev:DSTATE_REV},timeout:10000}); }catch(e){ return false; }
  if(r&&r.ok&&Number.isInteger(r.rev)){ DSTATE_REV=r.rev; DSTATE_LAST=s; return true; }
  if(!(r&&r.stale&&Number.isInteger(r.rev))) return false;
  DSTATE_REV=r.rev; DSTATE_LAST=''; }
 return false; }
// the app's durable copy made equal to this page's now (the copy a lost WebView2 profile is reopened from): true only when the app saved it,
// after every earlier write of this page was settled (the queue). Outside the app there is no durable copy (true); in the app, not before
// that copy was read, nor while this page's own copy cannot be read
async function desktopStateCommit(){ if(!CO.desktop) return true; clearTimeout(DSTATE_T); DSTATE_T=null; return desktopStateWrite(true); }
function desktopApplyState(ls){ try{ if(ls[KEY]){ const ids=JSON.parse(ls[KEY]); sel.clear(); ids.forEach(i=>sel.add(i)); } if(ls[FKEY]){ const f=JSON.parse(ls[FKEY]); fav.clear(); f.forEach(i=>fav.add(i)); } if(ls[DKEY]){ const d=JSON.parse(ls[DKEY])||{}; Object.keys(decisions).forEach(k=>delete decisions[k]); Object.assign(decisions,d); } if(ls[CKEY]) COLL=Object.assign(COLL,JSON.parse(ls[CKEY])); if(ls[VKEY]) view=ls[VKEY]; if(ls[EKEY]!=null) setExt(ls[EKEY]==='1'); render(); updateStatusLine(); try{ hkLabelUpdate(); }catch(e){} return true; }catch(e){ hoLog('apply err '+e.message); return false; } }
// the startup read: {ok:true} when the durable copy was read (applied when it is the newer one), or when the app confirmed there is none
// (a first start); {ok:false} when it could not be read or used: then nothing is applied and nothing is written
async function desktopStateRestore(){ if(!CO.desktop||!CO.ok) return {ok:false, why:'not connected'}; const r=await capi('/api/desktop/state',{timeout:10000});
 if(!r||!r.ok) return {ok:false, why:(r&&r.unreadable)?'unreadable':((r&&r.error)||'not read')};
 if(r.absent===true&&r.state==null){ DSTATE_REV=Number.isInteger(r.rev)?r.rev:0; DSTATE_LAST=''; desktopStateDirty(); return {ok:true, absent:true}; }
 if(!desktopStateUsable(r.state)) return {ok:false, why:'unusable'};
 DSTATE_REV=Number.isInteger(r.rev)?r.rev:(Number.isInteger(r.state.rev)?r.state.rev:0); const ls=r.state.ls;
 const localColl=localStorage.getItem(CKEY); const localMod=(COLL.modified||''); const remoteMod=r.state.modified||''; const remoteHas=(r.state.count||0)>0||!!(r.state.collection_name&&r.state.collection_name!=='My Collection');
 // the durable copy holds collections (any of them, or a Studio the person emptied on purpose): it wins over a page that started with nothing
 // of the person's (a new WebView2 profile: CS_FRESH) or could not read its own copy (CS_STATE), so the Included Games are never set up over it
 const remoteStore=(()=>{ try{ const s=JSON.parse(ls[CSKEY]||'null'); return !!(s&&s.items&&typeof s.items==='object'&&(Object.keys(s.items).length||(s.starter&&s.starter.state==='done'))); }catch(e){ return false; } })();
 const localFresh=(typeof CS_FRESH!=='undefined'&&CS_FRESH)||(typeof CS_STATE!=='undefined'&&CS_STATE!=='ok');
 // which copy is newer: the collections store's own `saved` time when both have it (collections.js csMarkSaved: any change, including
 // opening another collection); a copy written before v1p3 has none, so the open collection's modified time decides, as before
 const savedOf=v=>{ try{ const o=JSON.parse(v||'null'); return (o&&typeof o.saved==='string')?o.saved:''; }catch(e){ return ''; } };
 const localSaved=savedOf(localStorage.getItem(CSKEY)), remoteSaved=savedOf(ls[CSKEY]);
 const remoteNewer=(localSaved&&remoteSaved)?remoteSaved>localSaved:(!!remoteMod&&remoteMod>localMod);
 const useRemote=(localFresh&&(remoteHas||remoteStore))||(!localColl&&remoteHas)||remoteNewer; hoLog('restore useRemote='+useRemote+' localColl='+!!localColl+' remoteHas='+remoteHas+' remoteSaved='+remoteSaved+' localSaved='+localSaved+' remoteMod='+remoteMod+' localMod='+localMod);
 if(!useRemote){ DSTATE_LAST=''; desktopStateDirty(); return {ok:true, applied:false}; }   /* (a page that could not read its own copy pushes nothing: desktopStatePush) */
 let changed=false; Object.keys(ls).forEach(k=>{ if(DESKTOP_KEYS.includes(k)&&localStorage.getItem(k)!==ls[k]){ localStorage.setItem(k,ls[k]); changed=true; } });
 DSTATE_LAST=JSON.stringify(ls); if(changed){ hoLog('restore applied in place'); desktopApplyState(ls); } return {ok:true, applied:changed}; }
// a durable copy this page can use: the page's own keys as text, and the collections store (when it has one) a collections store
function desktopStateUsable(st){ if(!st||typeof st!=='object'||!st.ls||typeof st.ls!=='object'||Array.isArray(st.ls)||Object.values(st.ls).some(v=>typeof v!=='string')) return false;
 const k=typeof CSKEY!=='undefined'?CSKEY:'studio-collections-v2'; if(st.ls[k]==null) return true;
 try{ const c=JSON.parse(st.ls[k]); return !!(c&&typeof c==='object'&&c.items&&typeof c.items==='object'&&!Array.isArray(c.items)&&(typeof CS_SCHEMA==='undefined'||c.schema===CS_SCHEMA)); }catch(e){ return false; } }
['persist','saveColl','snapshotNow','setExt'].forEach(n=>{ const f=window[n]; if(typeof f==='function') window[n]=function(){ const r=f.apply(this,arguments); try{ desktopStateDirty(); }catch(e){} return r; }; });
let DESK_CONN=false;
// the app's durable copy has been read (and applied when it wins): a new Studio's Included Games wait for this (studio/included.js)
let DSTATE_DONE=null; const DSTATE_SETTLED=new Promise(r=>{ DSTATE_DONE=r; });
function desktopSettled(){ if(!(typeof CO!=='undefined'&&CO.desktop)||window.__dstateReady) return Promise.resolve(); return Promise.race([DSTATE_SETTLED, new Promise((_,no)=>setTimeout(()=>no(new Error('Classic Cart Studio did not finish starting; try again in a moment')), 90000))]); }
async function onDesktopConnected(){ if(DESK_CONN) return; DESK_CONN=true; hoLog('onDesktopConnected'); await desktopStateStart();
 if(window.__ccsPendingOffer){ const id=window.__ccsPendingOffer; window.__ccsPendingOffer=null; desktopOfferDialog(id); } else desktopCheckInbox();
 clearInterval(INBOX_T); INBOX_T=setInterval(desktopCheckInbox,15000); }
// the startup read, until it succeeds: only then is the page ready (its writes, the Included Games' first setup and the removal of a replaced
// game's earlier file all wait for it). A failure changes nothing, says so once and is tried again; a later success settles as a first
// success would and then finishes what waited
async function desktopStateStart(){ clearTimeout(DSTATE_RETRY_T); DSTATE_RETRY_T=null; if(window.__dstateReady) return true;
 let r; try{ r=await desktopStateRestore(); }catch(e){ r={ok:false, why:String(e&&e.message||e)}; }
 if(!r||!r.ok){ hoLog('durable copy not read: '+(r&&r.why)); if(!DSTATE_FAILS) toast('Classic Cart Studio could not read its saved copy of your collections. Nothing was changed; it tries again.');
  DSTATE_FAILS++; DSTATE_RETRY_T=setTimeout(desktopStateStart, Math.min(30000, 2000*DSTATE_FAILS)); return false; }
 const again=DSTATE_FAILS>0; DSTATE_FAILS=0; window.__dstateReady=true; if(DSTATE_DONE) DSTATE_DONE(); desktopStateDirty();
 if(again){ toast('Classic Cart Studio read its saved copy of your collections.'); try{ if(typeof inclStarter==='function') inclStarter(false); }catch(e){} }
 try{ if(typeof rrResume==='function') rrResume(); }catch(e){}
 return true; }
// ---- hooks into the existing flows ----
if(typeof onDiagUpdate!=='function') window.onDiagUpdate=function(){};
(function(){ const _status=companionStatusOnce; window.companionStatusOnce=async function(){ const was=CO.ok; const r=await _status.apply(this,arguments); if(CO.desktop&&CO.ok&&!was) onDesktopConnected(); return r; }; })();
if(CO.desktop){ (function soon(n){ if(CO.ok) onDesktopConnected(); else if(n>0) setTimeout(()=>soon(n-1), 250); })(40); }   // the startup check may already have connected before this script ran (or soon will): looked at every 250 ms for 10 s
if($('mDesktop')) $('mDesktop').onclick=()=>{ document.querySelectorAll('.menu').forEach(x=>x.hidden=true); desktopInvite(); };
function desktopMenuVisibility(){ if($('mDesktop')) $('mDesktop').hidden=!desktopAvailable(); }
desktopMenuVisibility(); document.addEventListener('visibilitychange',desktopMenuVisibility);
// Inside Classic Cart Studio for Windows the site's short links (/source, /app) must not be followed inside the window: the host
// only shows approved origins, and the short page's forwarding to GitHub would be cancelled mid-load and leave the window on its
// recovery screen. In the app the links resolve to their final targets and open as a new window, which the host hands to the
// user's ordinary browser. In a normal browser the short links stay exactly as published.
const SHORT_LINKS={source:'https://github.com/Rance9/Classic-Cart-Studio', app:'https://github.com/Rance9/Classic-Cart-Studio/releases/latest'};
function shortLinkTarget(href){ const m=/^https?:\/\/(?:www\.)?classiccartstudio\.com\/(source|app)\/?(?:[?#].*)?$/i.exec(String(href||'')); return m?SHORT_LINKS[m[1].toLowerCase()]:null; }
document.addEventListener('click',e=>{ if(!CO.desktop) return; const a=e.target.closest&&e.target.closest('a[href]'); if(!a) return; const t=shortLinkTarget(a.href); if(!t) return; e.preventDefault(); try{ hoLog('short link in app -> '+t); }catch(x){} window.open(t,'_blank','noopener'); },true);
