r"""Replace with Rebuilt File, from the page's own code (collections.js, studio.js and desktop.js's whole durable-copy path), run in node over
a stand-in browser storage that survives "reopening" the page: the earlier game file is removed only after every saved copy a reopened
Studio reads names the rebuilt one instead. Two collections use the replaced game: the open one and another saved one.
  refused    the collections cannot be written (the browser's storage refuses them): the earlier file is kept and nothing asks for its
             removal; the storage warning is still shown; the saved collections still name the earlier game, so it still plays (both
             files are kept until the change is saved)
  reopened   the page opened again with storage working: both collections, the open collection's own keys and favorites now name the
             rebuilt game, read back from storage; the earlier file is removed once; a retry removes nothing more
  unreadable a store that cannot be read is never taken to mean "nothing uses it": nothing is changed or removed
  open keys  the open collection's own keys cannot be written: kept, finished after reopening
In Classic Cart Studio for Windows the app's durable copy is part of it. The page starts through its real start-up (onDesktopConnected,
desktopStateStart, desktopStateRestore, desktopSettled) and writes through its real queue (desktopStatePush, desktopStateCommit) against a
stand-in backend that keeps the real backend's contract (a revision per write, a write naming an older revision refused, "absent" for a
first start, "unreadable" never shown as empty, the removal refused while the durable copy names the game):
  start      the startup read fails, throws, returns a malformed copy or an unreadable one: the page is not ready, writes nothing, removes
             nothing, says so once; the durable copy (with a collection only it holds) is unchanged. Tried again and read: the newer
             durable copy is taken, all its collections move to the rebuilt game, and the earlier file is removed exactly once
  first      a first start (no durable copy at all) is a successful read: the page writes its copy and the replacement finishes
  held       an earlier automatic write still on its way when a replacement is confirmed: the removal waits for it; it lands first; the
             durable copy ends naming only the rebuilt game
  late       an earlier write the page gave up on (no answer in time) that reaches the backend after the replacement's commit is refused as
             stale; one that reaches it before is written over: either way the durable copy ends naming only the rebuilt game
  commit     the durable write fails: nothing is removed; once it works, the removal happens once
  edit       a later ordinary change after the replacement is written normally (no stale refusal)
  python test_replace_collections.py      Exit 0 = PASS."""
from __future__ import annotations
import json, os, shutil, subprocess, sys
HERE = os.path.dirname(os.path.abspath(__file__)); S = os.path.join(HERE, "studio")
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{k}={'PASS' if v else 'FAIL'}" + (f" ({str(n)[:600]})" if n and not v else ""), flush=True)
def src(n):
    with open(os.path.join(S, n), encoding="utf-8") as f: return f.read()
c, s, d = src("collections.js"), src("studio.js"), src("desktop.js")
def cut(t, a, b): i = t.index(a); return t[i:t.index(b, i)]
def block(t):   # a script's messages (the block tools/l10n/generate.py writes between its markers): the code cut from it reads them
    a, b = t.find("/* ccs-l10n:begin */"), t.find("/* ccs-l10n:end */"); return t[a:b] if 0 <= a < b else ""
JS = "\n".join([block(d),
                c[:c.index("// ---- start (idempotent)")],
                next(l for l in c.split("\n") if l.startswith("function csSaveActiveNow")),
                cut(c, "function csLoadWorking", "function csSwitch"),
                cut(s, "function rrInColls", "async function replaceRebuilt"),
                cut(d, "let DSTATE_T", "// ---- hooks into the existing flows ----"),   # the durable copy: write queue, start-up read, settle
                "function csMigrateStore(){ return false; }",   # (the stores here are already this version's)
                cut(c, "if(typeof desktopApplyState==='function'){", "// the store's active collection is authoritative")])
HARNESS = r"""
const JS=require('fs').readFileSync(0,'utf8'); const vm=require('vm');   // the page's code comes on stdin (with its messages it is too long for a command line)
const OLD='p_1111111111111111', NEW='p_2222222222222222', X1='p_3333333333333333', X2='p_4444444444444444';
const K={store:'studio-collections-v2', sel:'nes-classic-selection-v1', dec:'nes-classic-decisions-v1', coll:'studio-collection-v1', fav:'nes-classic-favorites-v1', home:'studio-home-v1'};
const disk=new Map();   // the browser's storage: it outlives every page
const idle=async(n)=>{ for(let i=0;i<(n||30);i++) await new Promise(r=>setImmediate(r)); };
// the stand-in backend: the personal games (the replacement's earlier entry) and the durable copy with the real backend's contract
const B={entries:{}, finish:0, removed:0, durable:null, rev:0, mode:'ok', posts:0, postFail:false, hold:null, ghost:null};
const names=(id,ls)=>{ const q=JSON.stringify(id), bare=o=>{ const c=JSON.parse(JSON.stringify(o)); if(c&&c.coll) delete c.coll.personalCache; if(c) delete c.personalCache; return JSON.stringify(c); };
 for(const k of [K.store,K.sel,K.dec,K.coll,K.fav]){ const v=ls&&ls[k]; if(v==null) continue; const o=JSON.parse(v); for(const r of (k===K.store?Object.values(o.items||{}):[o])) if(bare(r).includes(q)) return true; } return false; };
function serverWrite(body){ if(body.base_rev!==B.rev) return {ok:false, stale:true, rev:B.rev, status:409}; B.rev++; B.durable={...body.state, rev:B.rev}; return {ok:true, rev:B.rev}; }
function seed(o){ o=o||{}; disk.clear();
 disk.set(K.store, JSON.stringify({schema:'ccs-collections-store/1', model:'collections/2', active:'one', saved:'2026-12-01T00:00:00.000Z', items:{
  one:{id:'one', name:'Open', sel:[OLD,X1], decisions:{}, coll:{}, home:{favorites:[OLD]}},
  two:{id:'two', name:'Other', sel:[X1,OLD], decisions:{}, coll:{missing:{}}},
  three:{id:'three', name:'Unrelated', sel:[X2], decisions:{}, coll:{}}}}));
 disk.set(K.sel, JSON.stringify([OLD,X1])); disk.set(K.home, JSON.stringify({favorites:[OLD]})); disk.set(K.dec, '{}'); disk.set(K.coll, JSON.stringify({name:'Open'})); disk.set(K.fav, JSON.stringify([OLD]));
 B.entries={[OLD]:{replaced_by:NEW}, [NEW]:{}}; B.finish=0; B.removed=0; B.posts=0; B.postFail=false; B.hold=null; B.ghost=null; B.mode='ok'; B.rev=3;
 // the durable copy: the page's own, or (fourth) a newer one that also holds a collection the page does not have
 const st=JSON.parse(disk.get(K.store)); if(o.fourth){ st.items.four={id:'four', name:'Only in the durable copy', sel:[OLD], decisions:{}, coll:{}}; st.saved='2026-12-02T00:00:00.000Z'; }
 const ls={}; for(const k of [K.sel,K.fav,K.dec,K.coll]) ls[k]=disk.get(k); ls[K.store]=JSON.stringify(st); B.durable={ls, collection_name:'Open', count:2, rev:B.rev}; }
// a page opened over the storage (as the app reopens it: the stored collections and the open collection's own keys)
function page(o){ o=o||{}; const refuse=new Set(o.refuse||[]), toasts=[], timers=new Map(); let tid=0;
 const ls={getItem:k=>{ if(o.unreadable) throw new Error('storage cannot be read'); return disk.has(k)?disk.get(k):null; }, setItem:(k,v)=>{ if(refuse.has(k)) throw new Error('QuotaExceededError'); disk.set(k,String(v)); }, removeItem:k=>{ if(refuse.has(k)) throw new Error('refused'); disk.delete(k); }};
 const capi=async(route,opt)=>{ if(route!=='/api/desktop/state') return {ok:false};
  if(!(opt&&opt.method==='POST')){ const m=B.mode;
   if(m==='getfail') return {ok:false, error:'Classic Cart Studio is not reachable on this computer.', unreachable:true};
   if(m==='getthrow') throw new Error('transport failure');
   if(m==='unreadable') return {ok:false, unreadable:true, status:503};
   if(m==='malformed') return {ok:true, state:{ls:'not the page keys'}, rev:B.rev};
   if(m==='absent') return {ok:true, absent:true, state:null, rev:0};
   return {ok:true, state:JSON.parse(JSON.stringify(B.durable)), rev:B.rev}; }
  B.posts++; if(B.postFail) return {ok:false, error:'Could not save the app settings on this computer.', status:500};
  const body=JSON.parse(JSON.stringify(opt.body));
  if(B.ghost==='arm'){ B.ghost={body}; return {ok:false, error:'Classic Cart Studio did not answer in time. Try again.', timeout:true}; }   // reaches the backend later
  if(B.hold==='arm'){ return new Promise(res=>{ B.hold={release:()=>res(serverWrite(body))}; }); }   // still on its way
  return serverWrite(body); };
 const ctx={console, localStorage:ls, toast:m=>toasts.push(m), setTimeout:(f,ms)=>{ timers.set(++tid,{f,ms:ms||0}); return tid; }, clearTimeout:id=>timers.delete(id), setInterval:()=>0, clearInterval(){},
  render(){}, updateStatusLine(){}, csMenuRefresh(){}, hoLog(){}, desktopCheckInbox(){}, desktopOfferDialog(){}, INBOX_T:null, byId:{}, KEPT_OFF:null,
  KEY:K.sel, DKEY:K.dec, CKEY:K.coll, FKEY:K.fav, VKEY:'nes-classic-view-v1', EKEY:'studio-ext-v1', HOME_KEY:K.home, DESKTOP_KEYS:[K.sel,K.fav,'nes-classic-view-v1',K.dec,K.coll],
  CO:{desktop:!!o.desktop, ok:true}, window:{}, PERSONAL:o.personal||{[OLD]:{id:OLD, replaced_by:NEW}}, capi,
  hkPost:async(route,body)=>{ if(route!=='/api/personal/replace-finish') return {ok:false}; B.finish++;
   if(o.desktop&&names(body.id,B.durable&&B.durable.ls)) return {ok:false, status:409, error:'Your saved collections still use the earlier file, so it was kept.'};
   if(B.entries[body.id]){ delete B.entries[body.id]; B.removed++; return {ok:true, removed:body.id}; } return {ok:true, removed:null}; }};
 vm.createContext(ctx); vm.runInContext(JS, ctx); const R=x=>vm.runInContext(x, ctx);
 const st=(()=>{ try{ return JSON.parse(disk.get(K.store)); }catch(e){ return null; } })();
 if(st&&!o.unreadable){ ctx.__st=st; R('CS=__st; CS_STATE="ok";'); } else R('CS={schema:CS_SCHEMA, active:null, items:{}}; CS_STATE="unreadable";');
 ctx.__sel=JSON.parse(disk.get(K.sel)||'[]'); ctx.__fav=JSON.parse(disk.get(K.fav)||'[]'); ctx.__coll=JSON.parse(disk.get(K.coll)||'{}');
 R('sel=new Set(__sel); decisions={}; COLL=__coll; fav=new Set(__fav);');
 // the page's timers run when asked (the start-up's 90 s give-up timer never does here)
 const runTimers=async()=>{ for(const [id,t] of [...timers]){ if(t.ms>=60000) continue; timers.delete(id); try{ await t.f(); }catch(e){} } await idle(); };
 return {R, toasts, runTimers}; }
const named=(id)=>{ const st=JSON.parse(disk.get(K.store)); return {colls:Object.values(st.items).filter(r=>JSON.stringify(r).includes(JSON.stringify(id))).map(r=>r.name).sort(),
 sel:JSON.parse(disk.get(K.sel)).includes(id), fav:JSON.parse(disk.get(K.fav)).includes(id)}; };
const durableColls=(id)=>{ const s=JSON.parse(B.durable.ls[K.store]); return Object.values(s.items).filter(r=>(r.sel||[]).includes(id)).map(r=>r.name).sort(); };
const fin=async p=>{ try{ return await p.R(`rrFinish('${OLD}','${NEW}')`); }catch(e){ return 'threw: '+e.message; } };   // (a throw is reported as such, not as a result)
(async()=>{ const out={};
 // refused, then reopened
 seed(); let p=page({refuse:[K.store]}); out.refused={done:await fin(p), finish:B.finish, kept:!!B.entries[OLD], old:named(OLD), warned:p.toasts.some(t=>/Could not save collections/.test(t))};
 p=page(); out.reopened={done:await fin(p), finish:B.finish, removed:B.removed, old:named(OLD), now:named(NEW), sel:JSON.parse(disk.get(K.sel)),
  homeFav:JSON.parse(disk.get(K.store)).items.one.home.favorites, unrelated:JSON.parse(disk.get(K.store)).items.three.sel};
 p=page(); out.retry={done:await fin(p), finish:B.finish, removed:B.removed};
 // unreadable
 seed(); disk.set(K.store,'{not a collections store'); p=page(); out.badContent={done:await fin(p), finish:B.finish, store:disk.get(K.store)};
 seed(); p=page({unreadable:true}); out.unreadable={done:await fin(p), finish:B.finish};
 // the open collection's own keys refused
 seed(); p=page({refuse:[K.sel]}); out.openKeys={done:await fin(p), finish:B.finish, kept:!!B.entries[OLD]};
 p=page(); out.openKeysReopened={done:await fin(p), removed:B.removed, old:named(OLD)};

 // ---- the app: start-up read failures (the durable copy holds a fourth collection that names the earlier game)
 out.start={};
 for(const m of ['getfail','getthrow','malformed','unreadable']){
  seed({fourth:true}); B.mode=m; const before=JSON.stringify(B.durable); p=page({desktop:true});
  await p.R('onDesktopConnected()'); await idle();
  const resumed=p.R('rrResume()'); await idle();   // (waits for the start-up: it is not awaited here)
  const r={ready:!!(await p.R('window.__dstateReady')), done:await fin(p), posts:B.posts, finish:B.finish, kept:!!B.entries[OLD],
   unchanged:JSON.stringify(B.durable)===before, said:p.toasts.filter(t=>/could not read its saved copy/.test(t)).length};
  if(m==='getfail'){   // the same page, tried again once the read works: the normal start-up, then the replacement finishes once
   B.mode='ok'; await p.runTimers(); await idle(60);
   r.retry={ready:!!(await p.R('window.__dstateReady')), finish:B.finish, removed:B.removed, durableOld:durableColls(OLD), durableNew:durableColls(NEW), pageColls:await p.R('csList().length'),
    oldNamed:names(OLD,B.durable.ls), said:p.toasts.filter(t=>/^Classic Cart Studio read its saved copy/.test(t)).length};
   r.again={done:await fin(p), removed:B.removed}; }
  r.localUntouched=m!=='getfail'?JSON.parse(disk.get(K.store)).saved==='2026-12-01T00:00:00.000Z':true;
  out.start[m]=r; }
 // a first start: no durable copy at all
 seed(); B.mode='absent'; p=page({desktop:true}); await p.R('onDesktopConnected()'); await idle(60);
 out.first={ready:!!(await p.R('window.__dstateReady')), rev:B.rev, removed:B.removed, oldNamed:names(OLD,B.durable.ls)};
 // ---- the app: an earlier automatic write still on its way when the replacement is confirmed
 seed(); p=page({desktop:true, personal:{}}); await p.R('onDesktopConnected()'); await idle(); await p.runTimers();
 disk.set('nes-classic-view-v1','grid');   // an ordinary change the automatic write carries (the collections still name the earlier game)
 const rev0=B.rev; B.hold='arm'; const pushing=p.R('desktopStatePush()'); await idle();
 const finishing=fin(p); await idle(40); const whileHeld={finish:B.finish, kept:!!B.entries[OLD], rev:B.rev};
 B.hold.release(); const heldDone=await finishing; await pushing; await idle();
 out.held={whileHeld, done:heldDone, finish:B.finish, removed:B.removed, revs:[rev0,B.rev], oldNamed:names(OLD,B.durable.ls), durableNew:durableColls(NEW)};
 // a later ordinary change: written normally
 await p.R(`(sel.add('${X2}'), csSaveActiveNow(), true)`); await p.runTimers(); await idle();
 out.edit={rev:B.rev, openHas:JSON.parse(B.durable.ls[K.store]).items.one.sel, oldNamed:names(OLD,B.durable.ls)};
 // ---- the app: an earlier write the page gave up on, reaching the backend after (late) or before (early) the replacement's commit
 for(const when of ['late','early']){
  seed(); p=page({desktop:true, personal:{}}); await p.R('onDesktopConnected()'); await idle(); await p.runTimers();
  disk.set('nes-classic-view-v1','grid'); B.ghost='arm'; const gave=await p.R('desktopStatePush()'); if(!B.ghost||!B.ghost.body){ out[when]={sent:false}; continue; } const g=B.ghost.body;
  let early=null; if(when==='early') early=serverWrite(g);
  const done=await fin(p); const late=when==='late'?serverWrite(g):null;
  out[when]={gave, done, early, late, removed:B.removed, oldNamed:names(OLD,B.durable.ls), durableNew:durableColls(NEW)}; }
 // ---- the app: the durable write fails during the replacement
 seed(); p=page({desktop:true, personal:{}}); await p.R('onDesktopConnected()'); await idle(); await p.runTimers();
 B.postFail=true; const cf={done:await fin(p), finish:B.finish, kept:!!B.entries[OLD]}; B.postFail=false; cf.after={done:await fin(p), removed:B.removed}; cf.again={done:await fin(p), removed:B.removed}; out.commit=cf;
 console.log(JSON.stringify(out)); })().catch(e=>{ console.log(JSON.stringify({error:String(e&&e.stack||e)})); process.exit(1); });
"""
node = shutil.which("node")
if not node: print("SKIPPED: node is not installed (not a pass)"); sys.exit(2)
r = subprocess.run([node, "-e", HARNESS], input=JS, capture_output=True, text=True, encoding="utf-8", timeout=120)
out = json.loads(r.stdout.strip().splitlines()[-1]) if r.stdout.strip() else {"error": r.stderr[-800:]}
ok("harness_ran", "error" not in out, out.get("error"))
if "error" not in out:
    a = out["refused"]
    ok("refused_keeps_the_earlier_file", a["done"] is False and a["finish"] == 0 and a["kept"], a)
    ok("refused_saved_collections_still_name_the_earlier_game", a["old"]["colls"] == ["Open", "Other"], a)   # (the open collection's own keys may already name the rebuilt game, which is kept too)
    ok("refused_the_storage_warning_is_shown", a["warned"], a)
    b = out["reopened"]
    ok("reopened_finishes_and_removes_once", b["done"] is True and b["finish"] == 1 and b["removed"] == 1, b)
    ok("reopened_both_collections_and_the_open_keys_name_the_rebuilt_game", b["old"] == {"colls": [], "sel": False, "fav": False} and b["now"] == {"colls": ["Open", "Other"], "sel": True, "fav": True}, b)
    ok("reopened_membership_kept_in_order_and_others_untouched", b["sel"] == ["p_2222222222222222", "p_3333333333333333"] and b["homeFav"] == ["p_2222222222222222"] and b["unrelated"] == ["p_4444444444444444"], b)
    ok("retry_removes_nothing_more", out["retry"]["removed"] == 1, out["retry"])
    ok("unreadable_content_changes_and_removes_nothing", out["badContent"]["done"] is False and out["badContent"]["finish"] == 0 and out["badContent"]["store"] == "{not a collections store", out["badContent"])
    ok("unreadable_storage_removes_nothing", out["unreadable"]["done"] is False and out["unreadable"]["finish"] == 0, out["unreadable"])
    ok("open_keys_refused_keeps_the_earlier_file", out["openKeys"]["done"] is False and out["openKeys"]["finish"] == 0 and out["openKeys"]["kept"], out["openKeys"])
    ok("open_keys_finished_after_reopening", out["openKeysReopened"]["done"] is True and out["openKeysReopened"]["removed"] == 1 and out["openKeysReopened"]["old"]["colls"] == [], out["openKeysReopened"])
    for m, x in out["start"].items():
        ok(f"app_start_{m}_not_ready_nothing_written_nothing_removed", not x["ready"] and x["done"] is False and x["posts"] == 0 and x["finish"] == 0 and x["kept"] and x["unchanged"], x)
        ok(f"app_start_{m}_said_once", x["said"] == 1, x)
        ok(f"app_start_{m}_the_pages_collections_untouched_until_read", x["localUntouched"], x)
    rt = out["start"]["getfail"]["retry"]
    ok("app_start_retry_reads_and_takes_the_newer_durable_copy", rt["ready"] and rt["pageColls"] == 4 and rt["said"] == 1, rt)
    ok("app_start_retry_moves_every_collection_and_removes_once", rt["removed"] == 1 and rt["durableOld"] == [] and not rt["oldNamed"] and rt["durableNew"] == ["Only in the durable copy", "Open", "Other"], rt)
    ok("app_start_retry_finishes_only_once", out["start"]["getfail"]["again"]["removed"] == 1, out["start"]["getfail"]["again"])
    f = out["first"]
    ok("app_first_start_is_a_read_writes_and_finishes", f["ready"] and f["rev"] >= 1 and f["removed"] == 1 and not f["oldNamed"], f)
    h = out["held"]
    ok("app_held_earlier_write_removal_waits_for_it", h["whileHeld"]["finish"] == 0 and h["whileHeld"]["kept"] and h["whileHeld"]["rev"] == h["revs"][0], h)
    ok("app_held_earlier_write_lands_first_then_the_rebuilt_copy", h["done"] is True and h["finish"] == 1 and h["removed"] == 1 and h["revs"][1] == h["revs"][0] + 2 and not h["oldNamed"] and h["durableNew"] == ["Open", "Other"], h)
    e = out["edit"]
    ok("app_later_change_is_written_normally", e["rev"] == h["revs"][1] + 1 and "p_4444444444444444" in e["openHas"] and not e["oldNamed"], e)
    for w in ("late", "early"):
        x = out[w]
        ok(f"app_{w}_earlier_write_ends_naming_only_the_rebuilt_game", x.get("gave") is False and x.get("done") is True and x.get("removed") == 1 and not x.get("oldNamed", True) and x.get("durableNew") == ["Open", "Other"], x)
    ok("app_late_earlier_write_refused_as_stale", (out["late"].get("late") or {}).get("stale") is True, out["late"])
    ok("app_early_earlier_write_written_over", (out["early"].get("early") or {}).get("ok") is True, out["early"])
    x = out["commit"]
    ok("app_commit_failure_removes_nothing", x["done"] is False and x["finish"] == 0 and x["kept"], x)
    ok("app_commit_after_failure_removes_once", x["after"]["done"] is True and x["after"]["removed"] == 1 and x["again"]["removed"] == 1, x)
failed = [k for k, v in checks if not v]
print(f"\n{len(checks) - len(failed)}/{len(checks)} checks passed"); sys.exit(1 if failed else 0)
