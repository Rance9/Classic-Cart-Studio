r"""The game-file check of the open collection when Classic Cart Studio for Windows starts, from the page's own code (collview.js: the check,
its marks, the status line and the HOME gate; ccs.js: which store the check asks; connect.js: the connection step), run in node over
stand-ins for the network and the drawing. In the app the page starts before the app's own service answers.
  starting   the app's service has not answered yet: no game is called missing (no mark, nothing in the status line), the browser's own
             game store is not asked (the app keeps the games, not the browser), and HOME refuses because the app is not ready yet
  connected  once the service answers, the check runs again by itself, through the app's own file check: every game with its file is
             ready, no mark is left
  missing    a game whose file really is gone is still reported missing by the app's check
  polls      a later status check of a connection that stayed up does not check the files again
  dropped    a check made while the connection was lost is made again when it comes back
  website    the website (not the app) still checks this browser's own game store, as before
  python test_app_start_check.py      Exit 0 = PASS."""
from __future__ import annotations
import json, os, shutil, subprocess, sys
HERE = os.path.dirname(os.path.abspath(__file__)); S = os.path.join(HERE, "studio")
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{k}={'PASS' if v else 'FAIL'}" + (f" ({str(n)[:600]})" if n and not v else ""), flush=True)
def src(n):
    with open(os.path.join(S, n), encoding="utf-8") as f: return f.read()
cv, cn, cc = src("collview.js"), src("connect.js"), src("ccs.js")
def cut(t, a, b=None): i = t.index(a); return t[i:t.index(b, i)] if b else t[i:]
def block(t):   # a script's messages (the block tools/l10n/generate.py writes between its markers): the code cut from it reads them
    a, b = t.find("/* ccs-l10n:begin */"), t.find("/* ccs-l10n:end */"); return t[a:b] if 0 <= a < b else ""
JS = "\n".join([block(cn), block(cv),
                next(l for l in cc.split("\n") if l.startswith("function ccsAppPackages")),
                cut(cv, "var RDY", "// ---- the mark on a card"),           # the check, a check soon, checked again on coming back
                cut(cv, "function rdyTexts", "function rdyExplain"),      # the mark on a card
                cut(cv, "async function rdyGate", "function cvToast"),     # every way into HOME
                cut(cv, "function statsHtml"),                             # the status line
                cut(cn, "async function companionStatusOnce", "// Stage 4:")])   # the connection step
HARNESS = r"""
const JS=require('fs').readFileSync(0,'utf8'); const vm=require('vm');   // the page's code comes on stdin (with its messages it is too long for a command line)
const A='p_1111111111111111', B='p_2222222222222222', C='0123456789abcdef';
const idle=async(n)=>{ for(let i=0;i<(n||20);i++){ await new Promise(r=>setImmediate(r)); await new Promise(r=>setTimeout(r,0)); } };
// a step that waits for the app's service polls it on a real clock (svcWait: every 200 ms), which a number of turns does not measure: on a
// system with fine timers 20 turns end long before one poll. Waits until f() holds, at most ms milliseconds of real time.
const until=async(f,ms)=>{ const end=Date.now()+ms; while(!f()&&Date.now()<end) await new Promise(r=>setTimeout(r,10)); await idle(); };
function page(o){
 const T={romChecks:[], browserAsked:0, said:'', backend:{gone:[]}, renders:0};
 const CO={REQ_PROTOCOL:1, desktop:!!o.desktop, hosted:true, ok:false, state:'unknown', base:'http://127.0.0.1:1', info:null};   // (connect.js sets REQ_PROTOCOL at load)
 const win={__CCS_DESKTOP:o.desktop?{token:'t', port:1, ready:true, version:'0.13.0'}:undefined};
 const ctx={console, setTimeout, clearTimeout, Promise, Map, Set, JSON, Date, String, Array, Object, Number,
  window:win, document:{addEventListener(){}, hidden:false}, addEventListener(){},
  COMPANION:CO, CO, sel:new Set([A,B,C]), fav:new Set(), CS_STATE:'ok', CV_MODE:'collection', COLL:{name:'Open'},
  gameOf:id=>({display_title:'Game '+id.slice(-4)}), byId:{}, esc:s=>String(s),
  $:()=>({onclick:null, querySelectorAll:()=>[]}), render(){ T.renders++; }, cvPanel(){}, cvDetailsRefresh(){}, csActive:()=>true, openColl:(t,s,h)=>{ T.said=h; }, cvSaid:(t,h)=>{ T.said=h; }, rdyStoreProblem(){}, closeColl(){},
  CCSPLAY:{supported:()=>true}, CCSROMS:{keys:async()=>{ T.browserAsked++; return new Set(); }},
  hkPost:async(path,body)=>{ if(path!=='/api/package/rom-check') return {ok:false}; T.romChecks.push(body.games.map(g=>g.version_id));
   const gone=new Set(T.backend.gone); return {ok:true, available:body.games.filter(g=>!gone.has(g.version_id)), missing:body.games.filter(g=>gone.has(g.version_id)), mismatched:[], unreadable:[]}; },
  // the connection step's surroundings
  connPill(){}, connDbg(){}, loadPair(){}, savePair(){}, lnaInit:x=>x, hdrs:()=>({}), lnaDenied:async()=>false, desktopRetry(){}, bundleNotice(){}, diagFollow(){},
  fetch:async()=>({json:async()=>({desktop:!!o.desktop, version:'0.13.0', protocol:1, paired:true, capabilities:['ccs-package']})}),
  capi:async(path)=>path==='/api/status'?{ok:true, version:'0.13.0', protocol:1, diag:{state:'ok'}}:{ok:true, store:{}},
  refreshPersonal:async()=>{}, titleRows:()=>[], games:[], updateStatusLine(){},
  STATUS_P:null, DESKT:null, companionStatus:async()=>{}};   // (connect.js's own: the status check in progress and the start-up retry timer)
 vm.createContext(ctx); vm.runInContext(JS, ctx);
 return {T, CO, ctx, run:(s)=>vm.runInContext(s, ctx)};
}
(async()=>{ const out={};
 // the app: the page starts, and its start-up check runs before the app's service answered (collview.js start)
 let p=page({desktop:true});
 p.run("if(CS_STATE==='ok'&&sel.size) rdyChanged(true)"); await idle();
 out.starting={missing:p.run('rdyProblems().missing.length'), stats:p.run('statsHtml(3)'), badges:p.run("[...sel].map(id=>rdyBadge({game_id:id}))"), browserAsked:p.T.browserAsked, romChecks:p.T.romChecks.length};
 out.startingGate={opened:await p.run("rdyGate('home')"), said:p.T.said};
 // the app's service answers: the real connection step
 await p.run('companionStatusOnce()'); await idle();
 out.connected={ok:p.CO.ok, state:p.CO.state, romChecks:p.T.romChecks.slice(), states:p.run("[...sel].map(id=>rdyS().st.get(id))"), stats:p.run('statsHtml(3)'), badges:p.run("[...sel].map(id=>rdyBadge({game_id:id}))").join(''), gate:await p.run("rdyGate('home')")};
 // a later status check while the connection stayed up: no second file check
 const before=p.T.romChecks.length; await p.run('companionStatusOnce()'); await idle(); out.polls={more:p.T.romChecks.length-before};
 // a file really gone: the app's own check says so
 p.T.backend.gone=[B]; p.run('rdyChanged(true)'); await idle();
 out.missing={states:p.run("[...sel].map(id=>rdyS().st.get(id))"), stats:p.run('statsHtml(3)')};
 // the connection is lost and a check runs meanwhile; then it comes back
 p.T.backend.gone=[]; p.CO.ok=false; p.run('rdyChanged(true)'); await idle();
 out.dropped={missing:p.run('rdyProblems().missing.length'), browserAsked:p.T.browserAsked};
 const n0=p.T.romChecks.length; await p.run('companionStatusOnce()');
 await until(()=>p.T.romChecks.length>n0&&p.run("[...sel].every(id=>rdyS().st.get(id)==='ready')"), 5000);   // (the waiting check continues at its next poll)
 out.dropped.after={more:p.T.romChecks.length-n0, states:p.run("[...sel].map(id=>rdyS().st.get(id))")};
 // the website: this browser's own game store, as before (empty here: every game missing)
 const w=page({desktop:false}); w.CO.ok=false;
 w.run("if(CS_STATE==='ok'&&sel.size) rdyChanged(true)"); await idle();
 out.website={states:w.run("[...sel].map(id=>rdyS().st.get(id))"), browserAsked:w.T.browserAsked, romChecks:w.T.romChecks.length};
 console.log(JSON.stringify(out));
})().catch(e=>{ console.log(JSON.stringify({error:String(e&&e.stack||e)})); });
"""

def main() -> int:
    node = shutil.which("node")
    if not node: print("node is required"); return 2
    r = subprocess.run([node, "-e", HARNESS], input=JS, capture_output=True, text=True, encoding="utf-8", timeout=120)
    try: o = json.loads(r.stdout.strip().splitlines()[-1])
    except Exception: print(r.stdout[-2000:], r.stderr[-2000:]); ok("harness_ran", False); return 1
    if "error" in o: ok("harness_ran", False, o["error"]); return 1
    st, sg, cn_, mi, dr, we = o["starting"], o["startingGate"], o["connected"], o["missing"], o["dropped"], o["website"]
    ok("starting_no_game_is_called_missing", st["missing"] == 0 and "need" not in st["stats"], st)
    ok("starting_no_mark_on_any_card", all(b == "" for b in st["badges"]), st["badges"])
    ok("starting_the_browsers_own_store_is_not_asked", st["browserAsked"] == 0, st)
    ok("starting_home_refuses_because_the_app_is_not_ready_yet", sg["opened"] is False and "not ready yet" in sg["said"] and "missing" not in sg["said"].lower(), sg)
    ok("connected_checked_again_through_the_apps_own_check", cn_["ok"] is True and len(cn_["romChecks"]) >= 1 and sorted(cn_["romChecks"][-1]) == sorted(["p_1111111111111111", "p_2222222222222222", "0123456789abcdef"]), cn_)
    ok("connected_every_game_ready_no_mark_left", cn_["states"] == ["ready"] * 3 and cn_["badges"] == "" and "need" not in cn_["stats"] and cn_["gate"] is True, cn_)
    ok("polls_no_second_file_check_while_connected", o["polls"]["more"] == 0, o["polls"])
    ok("missing_a_gone_file_is_still_reported", mi["states"] == ["ready", "missing", "ready"] and "1 needs its game file" in mi["stats"], mi)
    ok("dropped_no_game_called_missing_meanwhile", dr["missing"] == 0 and dr["browserAsked"] == 0, dr)
    ok("dropped_checked_again_when_it_comes_back", dr["after"]["more"] >= 1 and dr["after"]["states"] == ["ready"] * 3, dr["after"])
    ok("website_still_checks_this_browsers_store", we["browserAsked"] >= 1 and we["romChecks"] == 0 and we["states"] == ["missing"] * 3, we)
    bad = [k for k, v in checks if not v]
    print("RESULT:", "PASS" if not bad else "FAIL", f"({len(checks) - len(bad)}/{len(checks)})")
    return 0 if not bad else 1

if __name__ == "__main__":
    sys.exit(main())
