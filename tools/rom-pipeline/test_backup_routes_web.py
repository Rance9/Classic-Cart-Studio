r"""Backups include the game files, on every route that offers one (built website, headless Edge, one fresh profile):
  fallback   when a collection could not be sent to the Windows app, the box offered instead opens Back Up This Collection (the complete
             .ccs backup with the game files) and never saves the list-only collection file; with no game file in this browser the
             backup says which game files are missing and cannot be saved (its own refusal; test_ccs_web.py covers it with them)
  tray       the tray's Back Up… opens the same complete backup, never the list-only file
  python test_backup_routes_web.py <built site folder> [--out results.json]      Exit 0 = PASS."""
from __future__ import annotations
import argparse, json, os, re, sys, tempfile, time
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
from studio_harness import EdgeSession, READY, CALM, serve

# every list-only save goes through the hidden #export button and a download link: both are recorded
WATCH = """(()=>{ window.__exp=0; window.__dl=[]; const e=$('export'), o=e.onclick; e.onclick=function(){ window.__exp++; return o&&o.apply(this,arguments); };
 const c=HTMLAnchorElement.prototype.click; HTMLAnchorElement.prototype.click=function(){ if(this.download) window.__dl.push(this.download); return c.apply(this,arguments); }; return 1; })()"""
STATE = "({title:$('collTitle').textContent, body:$('collBody').textContent, save:!!$('ccsExp'), saveOn:!!$('ccsExp')&&!$('ccsExp').disabled, exp:window.__exp, dl:window.__dl.slice()})"

def main() -> int:
    ap = argparse.ArgumentParser(); ap.add_argument("site"); ap.add_argument("--out", default=""); a = ap.parse_args()
    srv = serve(a.site); url = f"http://127.0.0.1:{srv.server_address[1]}/index.html"; res = []
    def ok(n, c, d=""):
        res.append((n, bool(c))); print(("PASS " if c else "FAIL ") + n + (f"  ({str(d)[:400]})" if d and not c else ""), flush=True)
    try:
        with EdgeSession(profile=tempfile.mkdtemp(prefix="ccs-bkr-"), width=1440, height=950) as ed:
            ed.navigate(url); ed.wait_for(READY, timeout=120); ed.js(CALM)
            ed.wait_for("CS.starter&&CS.starter.state==='done'", timeout=120); time.sleep(1.0)
            T = ed.js("({title:CCSL10N.t('studio.ccs.backup.title'), save:CCSL10N.t('studio.ccs.backup.save_file'), contents:CCSL10N.t('studio.ccs.backup_ack.contents'),"
                      " missing:CCSL10N.t('studio.ccs.backup.missing_explain'), fb_head:CCSL10N.t('studio.desktop.fallback.backup_heading'),"
                      " fb_text:CCSL10N.t('studio.desktop.fallback.backup_text', {name:'Route Check'}), fb_save:CCSL10N.t('studio.desktop.fallback.save_backup')})")
            ids = ed.js("(()=>{ csNew('Route Check'); const ids=DATA.games.slice(0,2).map(g=>g.game_id); ids.forEach(i=>sel.add(i)); persist(); render(); csSaveActiveNow(); ROMSRC.clear(); return ids; })()")
            ed.js(WATCH)
            # the fallback box, as the website shows it when the app did not take the collection
            ed.js("handoffFallback('route-check', 2, 'refused'); 1"); time.sleep(0.5)
            box = ed.js("({body:$('collBody').textContent, btn:($('hoFile')||{}).textContent||'', heads:[...$('collBody').querySelectorAll('.msgbox b')].map(b=>b.textContent)})")
            # the box has its own heading, text and button; its button opens the complete backup (checked next)
            ok("fallback_offers_the_complete_backup", box["btn"] == T["fb_save"] and T["fb_head"] in box["heads"] and re.sub(r"<[^>]+>", "", T["fb_text"]) in box["body"] and "without game files" not in box["body"], box)
            ed.js("$('hoFile').click(); 1"); ed.wait_for("$('collTitle').textContent===%s&&!!$('ccsNo')" % json.dumps(T["title"]), timeout=60); time.sleep(0.5)
            s = ed.js(STATE)
            ok("fallback_button_opens_back_up_this_collection", s["title"] == T["title"] and s["exp"] == 0 and not s["dl"], s)
            ok("without_game_files_the_backup_says_so_and_cannot_be_saved", T["missing"] in s["body"] and s["save"] and not s["saveOn"], s)
            ed.js("closeColl(); 1"); time.sleep(0.3)
            # the tray's Back Up…
            ed.js("$('trayExport').click(); 1"); ed.wait_for("$('collTitle').textContent===%s&&!!$('ccsNo')" % json.dumps(T["title"]), timeout=60); time.sleep(0.5)
            s = ed.js(STATE)
            ok("tray_back_up_opens_the_complete_backup", s["title"] == T["title"] and s["exp"] == 0 and not s["dl"], s)
            ed.js("closeColl(); 1")
            ok("no_list_only_file_was_saved", ed.js("window.__exp===0&&window.__dl.length===0"), ed.js("({exp:window.__exp, dl:window.__dl})"))
    finally:
        srv.shutdown()
    passed = sum(1 for _, c in res if c); print(f"RESULT {passed}/{len(res)}")
    if a.out: json.dump({"results": res}, open(a.out, "w", encoding="utf-8"), indent=1)
    return 0 if res and passed == len(res) else 1

if __name__ == "__main__":
    sys.exit(main())
