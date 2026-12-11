r"""The Windows app's durable copy of the page's storage (desktop-state.json) and the removal of a replaced game's earlier file, from the real
backend: its own functions in a throwaway data folder, then the backend process on loopback (never the person's data) driven over HTTP,
and finally by the page's own code (collections.js, studio.js and desktop.js's durable-copy path, run in node) through that backend.
  read      no durable copy at all is "absent" (a first start); a copy that cannot be read is "unreadable", never shown as empty, and is never
            written over; a copy written before revisions reads as revision 0; a save interrupted by an earlier version is read from the
            complete file it left
  revision  each write names the revision it replaces: the current one is accepted (the revision moves on, the earlier copy kept as .bak);
            an older one is refused as stale; of several writes naming the same revision at once exactly one is accepted and the file stays whole
  http      GET answers absent / the copy with its revision / 503 unreadable; POST answers the new revision, 409 stale, 400 without a revision,
            503 over an unreadable copy (left unchanged)
  guard     replace-finish keeps the earlier file while the durable copy names the game; once the copy no longer does, the file goes; a
            stale write naming the game afterwards is refused, so the durable copy cannot name the removed game again
  page      the page's real start-up over an unreadable durable copy: not ready, nothing written, the earlier file kept, the copy's bytes
            unchanged; the copy repaired and read on the page's retry: its newer collections (one only it holds) are taken, all move to the
            rebuilt game and the earlier file is removed once. An earlier automatic write still on its way when the replacement is confirmed
            lands first; a write the page gave up on that arrives after the replacement is refused; the durable copy ends naming only the
            rebuilt game
  python test_desktop_state.py      Exit 0 = PASS. Starts and stops only its own backend."""
from __future__ import annotations
import hashlib, json, os, secrets, shutil, socket, subprocess, sys, tempfile, threading, time, urllib.error, urllib.request
HERE = os.path.dirname(os.path.abspath(__file__)); RP = os.path.join(HERE, "..", "rom-pipeline")
TMP = tempfile.mkdtemp(prefix="ccs-dstate-")
os.environ["CCS_STUDIO_DATA"] = os.path.join(TMP, "unit-data"); os.environ["CCS_PERSONAL_DIR"] = os.path.join(TMP, "unit-data", "personal")
os.environ["CCS_STUDIO_SITE"] = os.path.join(TMP, "site"); os.makedirs(os.environ["CCS_STUDIO_SITE"], exist_ok=True)
sys.path[:0] = [HERE, RP]
import ccs_backend as be   # noqa: E402

CHECKS = []
def ok(name, cond, detail=""):
    CHECKS.append((name, bool(cond))); print(("ok   " if cond else "FAIL ") + name + (f"  ({str(detail)[:500]})" if detail and not cond else ""), flush=True)
OLD, NEW = "p_" + "1" * 16, "p_" + "2" * 16
def store(colls, saved):
    return json.dumps({"schema": "ccs-collections-store/1", "model": "collections/2", "active": "one", "saved": saved, "items": colls})
def raw(p):
    with open(p, "rb") as f: return f.read()

# ---------------------------------------------------------------- read / revision (the backend's own functions)
def unit():
    p = be.desktop_state_path(); os.makedirs(os.path.dirname(p), exist_ok=True)
    ok("read: nothing written yet is absent", be.desktop_state_read() == ("absent", None) and be.desktop_state_uses(OLD) is False)
    s1 = be.desktop_state_save({"ls": {"k": "1"}}, 0)
    ok("revision: the first write names revision 0 and makes 1", s1["rev"] == 1 and be.desktop_state_read()[1]["rev"] == 1)
    try: be.desktop_state_save({"ls": {"k": "late"}}, 0); stale = None
    except be.DesktopStateStale as ex: stale = ex.rev
    ok("revision: a write naming an older revision is refused as stale, nothing changed", stale == 1 and be.desktop_state_read()[1]["ls"] == {"k": "1"})
    be.desktop_state_save({"ls": {"k": "2"}}, 1)
    with open(p + ".bak", encoding="utf-8") as f: bak = json.load(f)
    ok("revision: the next write moves on; the earlier copy is kept as .bak", be.desktop_state_read()[1]["rev"] == 2 and bak["rev"] == 1 and bak["ls"] == {"k": "1"})
    with open(p, "w", encoding="utf-8") as f: json.dump({"ls": {"k": "old format"}}, f)
    ok("read: a copy written before revisions is revision 0", be.desktop_state_read()[1]["rev"] == 0)
    with open(p, "w", encoding="utf-8") as f: f.write('{"ls": {"studio-collections-v2": ')
    before = raw(p)
    st, _ = be.desktop_state_read()
    try: be.desktop_state_save({"ls": {"k": "x"}}, 0); refused = False
    except be.DesktopStateUnreadable: refused = True
    ok("read: a copy that cannot be read is unreadable, not empty", st == "unreadable")
    ok("read: an unreadable copy is never written over", refused and raw(p) == before)
    ok("guard: an unreadable copy counts as naming the game", be.desktop_state_uses(OLD) is True)
    os.remove(p)
    with open(p + ".tmp", "w", encoding="utf-8") as f: json.dump({"ls": {"k": "complete new"}, "rev": 7}, f)
    ok("read: a save interrupted by an earlier version is read from the complete file it left", be.desktop_state_read()[1]["ls"] == {"k": "complete new"} and be.desktop_state_read()[1]["rev"] == 7)
    be.desktop_state_save({"ls": {"k": "after"}}, 7)
    results = []
    def racer(i):
        nonlocal results
        try: be.desktop_state_save({"ls": {"k": f"racer {i}"}}, 8); results.append("ok")
        except be.DesktopStateStale: results.append("stale")
    th = [threading.Thread(target=racer, args=(i,)) for i in range(8)]
    for t in th: t.start()
    for t in th: t.join()
    st, j = be.desktop_state_read()
    ok("revision: of eight writes naming the same revision at once exactly one is accepted; the file stays whole", results.count("ok") == 1 and results.count("stale") == 7 and st == "ok" and j["rev"] == 9, (results, st))
try: unit()
except Exception as ex: ok("read/revision: the backend's durable-copy functions ran", False, repr(ex))

# ---------------------------------------------------------------- the backend process over HTTP
class Backend:
    def __init__(self, data):
        with socket.socket() as s: s.bind(("127.0.0.1", 0)); self.port = s.getsockname()[1]
        self.base = f"http://127.0.0.1:{self.port}"; self.tok = secrets.token_urlsafe(24); self.data = data; os.makedirs(data, exist_ok=True)
        env = {**os.environ, "CCS_STUDIO_SITE": os.environ["CCS_STUDIO_SITE"], "CCS_STUDIO_DATA": data, "CCS_HOST_TOKEN": self.tok, "CCS_COMPANION_CONFIG": os.path.join(data, "companion.json")}
        env.pop("CCS_PERSONAL_DIR", None)
        self.log = open(data + "-backend.log", "w", encoding="utf-8")
        self.p = subprocess.Popen([sys.executable, os.path.join(HERE, "ccs_backend.py"), "--port", str(self.port), "--no-browser"], cwd=HERE, env=env, stdout=self.log, stderr=subprocess.STDOUT)
        for _ in range(150):
            try:
                if self.call("/api/ping", get=True)[0] == 200: return
            except Exception: pass
            time.sleep(0.2)
        raise RuntimeError("the backend did not start")
    def call(self, path, body=None, get=False):
        q = urllib.request.Request(self.base + path, data=None if get else json.dumps(body or {}).encode(), headers={"Content-Type": "application/json", "Origin": self.base, "Authorization": "Bearer " + self.tok})
        try:
            with urllib.request.urlopen(q, timeout=60) as r: return r.status, json.loads(r.read())
        except urllib.error.HTTPError as e: return e.code, json.loads(e.read() or b"{}")
    def stop(self):
        self.p.terminate()
        try: self.p.wait(timeout=10)
        except subprocess.TimeoutExpired: self.p.kill()
        self.log.close()

data = os.path.join(TMP, "http-data"); bk = Backend(data); dp = os.path.join(data, "desktop-state.json")
personal = os.path.join(data, "personal"); files = os.path.join(personal, "files"); os.makedirs(files, exist_ok=True)
def replaced_pair():
    """a replaced game (OLD, its managed copy) and the rebuilt one (NEW), as Replace with Rebuilt File leaves them"""
    f = os.path.join(files, OLD + ".nes")
    with open(f, "wb") as h: h.write(b"NES\x1a synthetic earlier file")
    with open(os.path.join(personal, "index.json"), "w", encoding="utf-8") as h:
        json.dump({"version": 1, "entries": {OLD: {"id": OLD, "replaced_by": NEW, "managed_copy": f}, NEW: {"id": NEW}}}, h)
    return f
try:
    code, j = bk.call("/api/desktop/state", get=True)
    ok("http: GET with nothing saved is absent, revision 0", code == 200 and j.get("absent") is True and j.get("state") is None and j.get("rev") == 0, (code, j))
    code, j = bk.call("/api/desktop/state", {"state": {"ls": {"k": "v"}}})
    ok("http: POST without the revision it replaces is refused", code == 400, (code, j))
    code, j = bk.call("/api/desktop/state", {"state": {"ls": {"k": "v"}}, "base_rev": 0})
    ok("http: POST naming the current revision is saved", code == 200 and j.get("rev") == 1, (code, j))
    code, j = bk.call("/api/desktop/state", {"state": {"ls": {"k": "late"}}, "base_rev": 0})
    ok("http: POST naming an older revision is refused as stale", code == 409 and j.get("stale") is True and j.get("rev") == 1, (code, j))
    code, j = bk.call("/api/desktop/state", get=True)
    ok("http: GET gives the copy and its revision", code == 200 and j["state"]["ls"] == {"k": "v"} and j["rev"] == 1, (code, j))
    with open(dp, "w", encoding="utf-8") as f: f.write("{broken")
    before = raw(dp)
    code, j = bk.call("/api/desktop/state", get=True)
    ok("http: GET of an unreadable copy is 503 unreadable, never an empty copy", code == 503 and j.get("unreadable") is True and "state" not in j, (code, j))
    code, j = bk.call("/api/desktop/state", {"state": {"ls": {"k": "over it"}}, "base_rev": 0})
    ok("http: POST over an unreadable copy is refused and the copy is unchanged", code == 503 and raw(dp) == before, (code, j))
    # the guard and a stale write after the removal
    f = replaced_pair()
    with open(dp, "w", encoding="utf-8") as h: json.dump({"ls": {"studio-collections-v2": store({"one": {"id": "one", "name": "Open", "sel": [OLD]}}, "2026-12-01T00:00:00.000Z")}, "rev": 4}, h)
    code, j = bk.call("/api/personal/replace-finish", {"id": OLD})
    ok("guard: the earlier file is kept while the durable copy names the game", code == 409 and os.path.exists(f), (code, j))
    newer = {"ls": {"studio-collections-v2": store({"one": {"id": "one", "name": "Open", "sel": [NEW]}}, "2026-12-02T00:00:00.000Z")}}
    code, j = bk.call("/api/desktop/state", {"state": newer, "base_rev": 4})
    code2, j2 = bk.call("/api/personal/replace-finish", {"id": OLD})
    ok("guard: once the durable copy names the rebuilt game, the earlier file goes", code == 200 and code2 == 200 and j2.get("removed") == OLD and not os.path.exists(f), (code, j, code2, j2))
    older = {"ls": {"studio-collections-v2": store({"one": {"id": "one", "name": "Open", "sel": [OLD]}}, "2026-12-01T00:00:00.000Z")}}
    code, j = bk.call("/api/desktop/state", {"state": older, "base_rev": 4})
    _c, cur = bk.call("/api/desktop/state", get=True)
    ok("guard: an older write naming the removed game afterwards is refused; the copy still names only the rebuilt game", code == 409 and OLD not in json.dumps(cur["state"]) and NEW in json.dumps(cur["state"]), (code, cur))

    # ---------------------------------------------------------------- the page's own code through this backend
    def src(n):
        with open(os.path.join(RP, "studio", n), encoding="utf-8") as h: return h.read()
    c, s, d = src("collections.js"), src("studio.js"), src("desktop.js")
    def cut(t, a, b): i = t.index(a); return t[i:t.index(b, i)]
    def block(t):   # a script's messages (the block tools/l10n/generate.py writes between its markers): the code cut from it reads them
        a, b = t.find("/* ccs-l10n:begin */"), t.find("/* ccs-l10n:end */"); return t[a:b] if 0 <= a < b else ""
    JS = "\n".join([block(d), c[:c.index("// ---- start (idempotent)")], next(l for l in c.split("\n") if l.startswith("function csSaveActiveNow")),
                    cut(c, "function csLoadWorking", "function csSwitch"), cut(s, "function rrInColls", "async function replaceRebuilt"),
                    cut(d, "let DSTATE_T", "// ---- hooks into the existing flows ----"), "function csMigrateStore(){ return false; }",
                    cut(c, "if(typeof desktopApplyState==='function'){", "// the store's active collection is authoritative")])
    HARNESS = r"""
const [, BASE, TOK, DP]=process.argv.slice(1); const vm=require('vm'), fs=require('fs'); const JS=fs.readFileSync(0,'utf8');   // the page's code comes on stdin (with its messages it is too long for a command line)
const OLD='p_1111111111111111', NEW='p_2222222222222222', X1='p_3333333333333333';
const K={store:'studio-collections-v2', sel:'nes-classic-selection-v1', dec:'nes-classic-decisions-v1', coll:'studio-collection-v1', fav:'nes-classic-favorites-v1', home:'studio-home-v1'};
const idle=async(n)=>{ for(let i=0;i<(n||40);i++) await new Promise(r=>setImmediate(r)); };
const http=async(path,opt)=>{ const r=await fetch(BASE+path,{method:(opt&&opt.method)||'GET', headers:{'Content-Type':'application/json', Origin:BASE, Authorization:'Bearer '+TOK}, body:opt&&opt.body?JSON.stringify(opt.body):undefined}); const j=await r.json().catch(()=>({})); j.status=r.status; return j; };
const T={hold:null, ghost:null, posts:0};
function page(seedColls, saved){ const disk=new Map(), timers=new Map(); let tid=0, toasts=[];
 disk.set(K.store, JSON.stringify({schema:'ccs-collections-store/1', model:'collections/2', active:'one', saved, items:seedColls}));
 disk.set(K.sel, JSON.stringify(seedColls.one.sel)); disk.set(K.dec,'{}'); disk.set(K.coll, JSON.stringify({name:'Open'})); disk.set(K.fav, JSON.stringify([OLD])); disk.set(K.home, JSON.stringify(seedColls.one.home||{}));
 const capi=async(route,opt)=>{ if(opt&&opt.method==='POST'){ T.posts++;
   if(T.ghost==='arm'){ T.ghost={body:opt.body}; return {ok:false, timeout:true, error:'Classic Cart Studio did not answer in time. Try again.'}; }
   if(T.hold==='arm'){ return new Promise(res=>{ T.hold={release:()=>http(route,opt).then(res)}; }); } }
  return http(route,opt); };
 const ctx={console, localStorage:{getItem:k=>disk.has(k)?disk.get(k):null, setItem:(k,v)=>disk.set(k,String(v)), removeItem:k=>disk.delete(k)}, toast:m=>toasts.push(m),
  setTimeout:(f,ms)=>{ timers.set(++tid,{f,ms:ms||0}); return tid; }, clearTimeout:id=>timers.delete(id), setInterval:()=>0, clearInterval(){},
  render(){}, updateStatusLine(){}, csMenuRefresh(){}, hoLog(){}, desktopCheckInbox(){}, desktopOfferDialog(){}, INBOX_T:null, byId:{}, KEPT_OFF:null,
  KEY:K.sel, DKEY:K.dec, CKEY:K.coll, FKEY:K.fav, VKEY:'nes-classic-view-v1', EKEY:'studio-ext-v1', HOME_KEY:K.home, DESKTOP_KEYS:[K.sel,K.fav,'nes-classic-view-v1',K.dec,K.coll],
  CO:{desktop:true, ok:true}, window:{}, PERSONAL:{[OLD]:{id:OLD, replaced_by:NEW}}, capi, hkPost:(route,body)=>http(route,{method:'POST', body})};
 vm.createContext(ctx); vm.runInContext(JS, ctx); const R=x=>vm.runInContext(x, ctx);
 ctx.__st=JSON.parse(disk.get(K.store)); R('CS=__st; CS_STATE="ok"; sel=new Set(CS.items.one.sel); decisions={}; COLL={name:"Open"}; fav=new Set(["'+OLD+'"]);');
 const runTimers=async()=>{ for(const [id,t] of [...timers]){ if(t.ms>=60000) continue; timers.delete(id); try{ await t.f(); }catch(e){} } await idle(); };
 return {R, disk, toasts, runTimers}; }
const durable=()=>JSON.parse(fs.readFileSync(DP,'utf8'));
const collsNaming=(ls,id)=>Object.values(JSON.parse(ls[K.store]).items).filter(r=>(r.sel||[]).includes(id)).map(r=>r.name).sort();
const names=(ls,id)=>Object.values(ls).some(v=>v.includes(JSON.stringify(id)));
(async()=>{ const out={}; const pageColls={one:{id:'one', name:'Open', sel:[OLD,X1], decisions:{}, coll:{}, home:{favorites:[OLD]}}, two:{id:'two', name:'Other', sel:[X1,OLD], decisions:{}, coll:{}}};
 // 1. an unreadable durable copy at start, then repaired (with a newer store holding a fourth collection) and read on the page's retry
 fs.writeFileSync(DP, '{broken'); const bytes=fs.readFileSync(DP);
 let p=page(pageColls, '2026-12-01T00:00:00.000Z'); T.posts=0;
 await p.R('onDesktopConnected()'); await idle(); p.R('rrResume()'); await idle(80);
 out.unreadable={ready:!!(await p.R('window.__dstateReady')), posts:T.posts, finished:await p.R(`rrFinish('${OLD}','${NEW}')`), unchanged:fs.readFileSync(DP).equals(bytes), oldFile:fs.existsSync(process.argv[5]), toasts:p.toasts};
 const four=Object.assign(JSON.parse(JSON.stringify(pageColls)), {four:{id:'four', name:'Only in the durable copy', sel:[OLD], decisions:{}, coll:{}}});
 const ls={[K.store]:JSON.stringify({schema:'ccs-collections-store/1', model:'collections/2', active:'one', saved:'2026-12-02T00:00:00.000Z', items:four}), [K.sel]:JSON.stringify([OLD,X1]), [K.fav]:JSON.stringify([OLD]), [K.dec]:'{}', [K.coll]:JSON.stringify({name:'Open'})};
 fs.writeFileSync(DP, JSON.stringify({ls, collection_name:'Open', count:2, rev:5}));
 await p.runTimers(); await idle(150);
 for(let i=0;i<50&&!(await p.R('window.__dstateReady'));i++){ await new Promise(r=>setTimeout(r,50)); await p.runTimers(); }
 for(let i=0;i<100;i++){ await new Promise(r=>setTimeout(r,50)); const d=durable(); if(!names(d.ls,OLD)) break; }
 await new Promise(r=>setTimeout(r,300)); let d=durable();
 out.retry={ready:!!(await p.R('window.__dstateReady')), pageColls:await p.R('csList().length'), durableOld:collsNaming(d.ls,OLD), durableNew:collsNaming(d.ls,NEW), oldNamed:names(d.ls,OLD), rev:d.rev};
 // the replacement already finished: asking again changes nothing
 out.retryFinish=await p.R(`rrFinish('${OLD}','${NEW}')`);
 console.log(JSON.stringify({phase:1, out})); })().catch(e=>{ console.log(JSON.stringify({error:String(e&&e.stack||e)})); process.exit(1); });
"""
    node = shutil.which("node")
    if not node: ok("page: node is available (not a pass when skipped)", False)
    else:
        f = replaced_pair()
        r = subprocess.run([node, "-e", HARNESS, "-", bk.base, bk.tok, dp, f], input=JS, capture_output=True, text=True, encoding="utf-8", timeout=300)
        out = json.loads(r.stdout.strip().splitlines()[-1]) if r.stdout.strip() else {"error": r.stderr[-800:]}
        ok("page: harness ran (start-up and retry)", "error" not in out, out.get("error"))
        if "error" not in out:
            o = out["out"]; u = o["unreadable"]
            ok("page: an unreadable durable copy at start: not ready, nothing written, nothing removed, the copy unchanged", not u["ready"] and u["posts"] == 0 and u["finished"] is False and u["unchanged"], u)
            ok("page: an unreadable durable copy at start: the earlier file is kept", u["oldFile"] is True, u)
            rt = o["retry"]
            ok("page: retried and read: the newer durable copy is taken (with the collection only it held)", rt["ready"] and rt["pageColls"] == 3, rt)
            ok("page: retried and read: every collection moves to the rebuilt game; the durable copy no longer names the earlier one", rt["durableOld"] == [] and not rt["oldNamed"] and rt["durableNew"] == ["Only in the durable copy", "Open", "Other"], rt)
            ok("page: retried and read: the earlier file is removed, once", not os.path.exists(f) and OLD not in (json.load(open(os.path.join(personal, "index.json"), encoding="utf-8"))["entries"]), rt)

        # 2/3. an earlier write on its way, and one the page gave up on, around a confirmed replacement (each from a fresh replaced pair)
        H2 = HARNESS[:HARNESS.index("(async()=>{ const out={};")] + r"""
(async()=>{ const out={}; const pageColls={one:{id:'one', name:'Open', sel:[OLD,X1], decisions:{}, coll:{}, home:{favorites:[OLD]}}, two:{id:'two', name:'Other', sel:[X1,OLD], decisions:{}, coll:{}}};
 const mode=process.argv[5];
 const cur=await http('/api/desktop/state'); const ls={[K.store]:JSON.stringify({schema:'ccs-collections-store/1', model:'collections/2', active:'one', saved:'2026-12-01T00:00:00.000Z', items:pageColls}), [K.sel]:JSON.stringify([OLD,X1]), [K.fav]:JSON.stringify([OLD]), [K.dec]:'{}', [K.coll]:JSON.stringify({name:'Open'})};
 await http('/api/desktop/state',{method:'POST', body:{state:{ls}, base_rev:cur.rev||0}});
 const p=page(pageColls, '2026-12-01T00:00:00.000Z'); p.R('PERSONAL={}');
 await p.R('onDesktopConnected()'); await idle(); await p.runTimers();
 p.disk.set('nes-classic-view-v1', mode);   // an ordinary change for the automatic write to carry (the collections still name the earlier game)
 if(mode==='held'){ T.hold='arm'; const pushing=p.R('desktopStatePush()'); await idle();
  const finishing=p.R(`rrFinish('${OLD}','${NEW}')`); await new Promise(r=>setTimeout(r,500)); const whileHeld={oldFile:fs.existsSync(process.argv[6]), named:names(durable().ls,OLD)};
  T.hold.release(); const done=await finishing; await pushing; T.hold=null; const d=durable(); out.r={whileHeld, done, oldFile:fs.existsSync(process.argv[6]), oldNamed:names(d.ls,OLD), durableNew:collsNaming(d.ls,NEW)}; }
 else { T.ghost='arm'; const gave=await p.R('desktopStatePush()'); const g=T.ghost.body; T.ghost=null;
  const done=await p.R(`rrFinish('${OLD}','${NEW}')`); const late=await http('/api/desktop/state',{method:'POST', body:g}); const d=durable();
  out.r={gave, done, late:{status:late.status, stale:late.stale}, oldFile:fs.existsSync(process.argv[6]), oldNamed:names(d.ls,OLD), durableNew:collsNaming(d.ls,NEW)}; }
 console.log(JSON.stringify(out)); })().catch(e=>{ console.log(JSON.stringify({error:String(e&&e.stack||e)})); process.exit(1); });
"""
        for mode in ("held", "late"):
            f = replaced_pair()
            r = subprocess.run([node, "-e", H2, "-", bk.base, bk.tok, dp, mode, f], input=JS, capture_output=True, text=True, encoding="utf-8", timeout=300)
            out = json.loads(r.stdout.strip().splitlines()[-1]) if r.stdout.strip() else {"error": r.stderr[-800:]}
            ok(f"page {mode}: harness ran", "error" not in out, out.get("error"))
            if "error" in out: continue
            x = out["r"]
            if mode == "held":
                ok("page held: while the earlier write is on its way, the earlier file is kept", x["whileHeld"]["oldFile"], x)
                ok("page held: it lands first; the replacement then finishes; the durable copy names only the rebuilt game", x["done"] is True and not x["oldFile"] and not x["oldNamed"] and x["durableNew"] == ["Open", "Other"], x)
            else:
                ok("page late: the write the page gave up on, arriving after the replacement, is refused as stale", x["gave"] is False and x["done"] is True and x["late"] == {"status": 409, "stale": True}, x)
                ok("page late: the earlier file is gone and the durable copy names only the rebuilt game", not x["oldFile"] and not x["oldNamed"] and x["durableNew"] == ["Open", "Other"], x)
finally:
    bk.stop()
failed = [n for n, ok_ in CHECKS if not ok_]
print(f"\n{len(CHECKS) - len(failed)}/{len(CHECKS)} checks passed")
shutil.rmtree(TMP, ignore_errors=True)
sys.exit(1 if failed else 0)
