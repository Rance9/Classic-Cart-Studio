r"""The collection menu keeps its name and the footer's contributions paragraph has its own row (built website, headless Edge, one fresh
profile; the Windows app and the installed web app show the same page):
  name      the toolbar's collection button is named My Collections (text and accessible name, a menu button) with no collection open,
            with an empty and a filled collection, after creating, switching, renaming (a long name), restoring and deleting one; the
            open collection is the menu's checked first row with its game count, and the status bar's report names it
  menu      its groups in order (choose, make or manage a collection; the open collection's actions; games and HOME; backups; the
            console in the Windows app only; the other platform last), and every name and command, the long name too, wraps inside the
            menu with nothing cut off, at a wide and a narrow window
  studio    the Studio menu: Home, then its groups in order, each a gray heading over its rows, as the website shows it and with the
            Windows app's rows shown; a group whose rows are all hidden hides whole with its divider, also while the menu is open; the
            arrows walk only the rows shown, Home/End reach the ends, Escape closes it and returns to the Studio button; its help rows
            and merch still do what they did and the Workbench row keeps its mark; nothing cut off at a wide and a narrow window
  footer    the paragraph sits below the whole legal, merch and support link group, never beside one of its links, at a wide, a narrow and
            a short window and at twice the scale; its words and the three links' destinations are unchanged
  python test_menu_footer_web.py <built site folder> [--out results.json] [--shots DIR]      Exit 0 = PASS."""
from __future__ import annotations
import argparse, json, os, sys, tempfile, time
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
from studio_harness import EdgeSession, READY, CALM, serve
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "l10n")); import l10n
ENGLISH = l10n.load()

NAME = """(()=>{ const b=$('collBtn'); csMenuRefresh(); const cur=document.querySelector('#csQuick [data-cs-cur]');
 return {text:$('collName').textContent, aria:b.getAttribute('aria-haspopup'), label:b.innerText.trim(), cur:cur?cur.textContent.replace(/\\s+/g,' ').trim():null,
         checked:cur?cur.getAttribute('aria-checked'):null, active:CS.active?CS.items[CS.active].name:null, n:sel.size}; })()"""
FOOT = """(()=>{ const f=document.querySelector('footer'); f.scrollIntoView({block:'end'}); const links=document.querySelector('footer p.support:not(.supportnote)'), note=document.querySelector('footer p.supportnote');
 const a=[...links.querySelectorAll('a')].map(x=>({href:x.getAttribute('href'), r:x.getBoundingClientRect()})); const g=links.getBoundingClientRect(), n=note.getBoundingClientRect();
 const lb=Math.max(...a.map(x=>x.r.bottom)); return {note:note.textContent, hrefs:a.map(x=>x.href), below:n.top>=lb-0.5&&n.top>=g.bottom-0.5, overlapX:a.some(x=>x.r.bottom>n.top+0.5),
 inLinks:links.contains(note), w:innerWidth}; })()"""
# My Collections opened from the toolbar: its visible rows and group headings in order, and any name or command cut off (its words wider
# than their row, or the row past the menu's edge). The headings are written into the page when it is built: HEADS is each heading's
# English words and the name the check gives it
MENU_HEADS = {ENGLISH[f"studio.build_html.menu.coll.{k}_heading"]["en"]: "#" + k for k in ("open", "current", "games", "backup", "console")}
MENU_GEO = """(()=>{ const m=$('collMenu'); if(m.hidden) $('collBtn').click(); const r=m.getBoundingClientRect();
 const vis=e=>!e.hidden&&e.offsetParent!==null&&getComputedStyle(e).display!=='none', heads=HEADS;""".replace("HEADS", json.dumps(MENU_HEADS)) + """
 const items=[...m.querySelectorAll('.mlabel,.mi')].filter(vis);
 const order=items.map(e=>e.classList.contains('mlabel')?(heads[e.textContent.trim()]||'#?'+e.textContent.trim()):(e.id||(e.dataset.csCur?'cur':e.dataset.cs?'cs':e.dataset.csAll?'more':'?')));
 const cut=items.filter(e=>e.classList.contains('mi')).filter(e=>{ const b=e.querySelector('.mtx b')||e, q=e.getBoundingClientRect(); return b.scrollWidth>b.clientWidth+1||q.right>r.right+1||q.left<r.left-1; }).map(e=>e.id||e.innerText.slice(0,40));
 return {open:!m.hidden, order, cut, texts:items.map(e=>e.innerText.replace(/\\s+/g,' ').trim()), box:[Math.round(r.left),Math.round(r.right)], vw:innerWidth}; })()"""
# the Studio menu (build_html.py M_APP): each visible row and group heading in order, the dividers shown, rows cut off, and whether a
# heading stands without a row or a divider without a heading
APP_HEADS = {ENGLISH[f"studio.build_html.menu.app.{k}_heading"]["en"]: "#" + k for k in ("console", "backups", "app", "help", "shop")}
APP_GEO = """(()=>{ const m=$('appMenu'); if(m.hidden) $('appBtn').click(); const r=m.getBoundingClientRect();
 const vis=e=>!e.hidden&&e.offsetParent!==null&&getComputedStyle(e).display!=='none', heads=HEADS;""".replace("HEADS", json.dumps(APP_HEADS)) + """
 const items=[...m.querySelectorAll('.sep,.mlabel,.mi')].filter(vis);
 const order=items.filter(e=>!e.classList.contains('sep')).map(e=>e.classList.contains('mlabel')?(heads[e.textContent.trim()]||'#?'+e.textContent.trim()):e.id);
 const lone=items.some((e,i)=>e.classList.contains('mlabel')&&!(items[i+1]&&items[i+1].classList.contains('mi')))||items.some((e,i)=>e.classList.contains('sep')&&!(items[i+1]&&items[i+1].classList.contains('mlabel')));
 const cut=items.filter(e=>e.classList.contains('mi')).filter(e=>{ const b=e.querySelector('.mtx b')||e, q=e.getBoundingClientRect(); return b.scrollWidth>b.clientWidth+1||q.right>r.right+1||q.left<r.left-1; }).map(e=>e.id);
 const g=[...m.querySelectorAll('.mgrp')].map(x=>({id:x.id, hidden:x.hidden, role:x.getAttribute('role'), named:!!(x.getAttribute('aria-labelledby')&&$(x.getAttribute('aria-labelledby')))}));
 return {open:!m.hidden, order, lone, cut, seps:items.filter(e=>e.classList.contains('sep')).length, groups:g, box:[Math.round(r.left),Math.round(r.right)], vw:innerWidth}; })()"""
APP_ORDER = ["mGoHome", "#console", "mConsoles", "mConsoleBackup", "mPlaySet", "#backups", "mBackupAll", "sdImport", "mSavesOut", "mSavesIn", "mSavesKept",
             "#app", "mInstall", "mUpdate", "mUpdChk", "mUpdAuto", "#help", "howBtn", "mDevs", "mCredits", "mLegal", "mUsage", "#shop", "mMerch", "mStore"]
CLOSE = "(()=>{ document.querySelectorAll('.menu').forEach(x=>x.hidden=true); return 1; })()"
APP_SHOW = "(r=>{ r.forEach(k=>{ const e=$(k); if(e) e.hidden=false; }); return 1; })"
APP_HIDE = "(r=>{ r.forEach(k=>{ const e=$(k); if(e) e.hidden=true; }); return 1; })"
MENU_ORDER = ["cur", "cs", "more", "mNew", "mManage", "mRename", "mDup", "mDel", "mIncluded", "mLoadLocal", "mHomeSet", "mShare", "mImport", "mRestore", "mConsoleView", "mDesktop", "mToWeb"]
MENU_NEEDED = ["cur", "cs", "mNew", "mManage", "mRename", "mDup", "mDel", "mIncluded", "mHomeSet", "mShare", "mImport", "mRestore"]

def main() -> int:
    ap = argparse.ArgumentParser(); ap.add_argument("site"); ap.add_argument("--out", default=""); ap.add_argument("--shots", default=""); a = ap.parse_args()
    srv = serve(a.site); url = f"http://127.0.0.1:{srv.server_address[1]}/index.html"; res = []
    def ok(n, c, d=""):
        res.append((n, bool(c))); print(("PASS " if c else "FAIL ") + n + (f"  ({str(d)[:400]})" if d and not c else ""), flush=True)
    def shot(ed, name):
        if not a.shots: return
        os.makedirs(a.shots, exist_ok=True); open(os.path.join(a.shots, name + ".png"), "wb").write(ed.screenshot())
    try:
        with EdgeSession(profile=tempfile.mkdtemp(prefix="ccs-menu-"), width=1440, height=950) as ed:
            ed.navigate(url); ed.wait_for(READY, timeout=120); ed.js(CALM)
            ed.wait_for("CS.starter&&CS.starter.state==='done'", timeout=120); time.sleep(1.0)
            want = ed.js("CCSL10N.t('studio.build_html.menu.coll.label')"); words = ENGLISH["studio.build_html.footer.support_note"]["en"]   # filled when the page is built
            states = []
            def state(tag): s = ed.js(NAME); states.append((tag, s)); return s
            state("as the page starts")
            ids = ed.js("DATA.games.slice(0,3).map(g=>g.game_id)")
            aid = ed.js("(()=>{ csNew('Alpha'); csSaveActiveNow(); return CS.active; })()"); state("a new, empty collection")
            ed.js(f"(()=>{{ {json.dumps(ids)}.forEach(i=>sel.add(i)); persist(); render(); csSaveActiveNow(); return 1; }})()"); state("three games selected")
            bid = ed.js("(()=>{ csNew('Bravo'); csSaveActiveNow(); return CS.active; })()"); state("another collection created")
            ed.js(f"csSwitch('{aid}')"); time.sleep(0.5); s = state("switched back")
            ok("the_open_collection_is_the_checked_first_row_with_its_count", s["cur"] and "Alpha" in s["cur"] and "3" in s["cur"] and s["checked"] == "true", s)
            long = "A Very Long Collection Name That Keeps Going Past Any Reasonable Width For A Toolbar Button"
            ed.js(f"csRename('{aid}', {json.dumps(long)})"); time.sleep(0.3); s = state("renamed with a long name")
            stored = s["active"]   # the name as the collection keeps it (the page limits a name's length)
            ok("a_long_name_stays_in_the_menu_row_not_the_button", stored and len(stored) > 60 and stored in s["cur"] and stored not in s["label"], s)
            bar = ed.js("appBarState()")
            ok("the_status_bar_report_still_names_the_open_collection_and_its_games", bar and bar.get("collection") == {"name": stored, "games": 3}, bar)
            # the menu itself, with the long name open: its groups in order (choose a collection, make or manage one; the open
            # collection's own actions; its games and HOME; its backups; the console in the Windows app only; the other platform last),
            # every name and command wrapping inside the menu (nothing cut off), at a wide and a narrow window
            for w, h, tag in ((1440, 950, "wide"), (390, 844, "narrow")):
                ed.call("Emulation.setDeviceMetricsOverride", {"width": w, "height": h, "deviceScaleFactor": 1, "mobile": w < 600}); time.sleep(0.8)
                m = ed.js(MENU_GEO); shot(ed, "menu-" + tag)
                seq = [x for x in m["order"] if not x.startswith("#")]
                ok(f"menu_groups_in_order ({tag})", seq == sorted(seq, key=MENU_ORDER.index) and all(x in seq for x in MENU_NEEDED) and "mConsoleView" not in seq
                   and [x for x in m["order"] if x.startswith("#")] == ["#open"] * (tag == "wide") + ["#current", "#games", "#backup"], m["order"])   # (narrow: the sheet's own title names the first group)
                ok(f"menu_long_names_and_commands_wrap_nothing_cut_off ({tag})", m["open"] and not m["cut"] and m["box"][0] >= -1 and m["box"][1] <= m["vw"] + 1 and any(stored in t for t in m["texts"]), m)
                ed.js("(()=>{ if(!$('collMenu').hidden) $('collBtn').click(); return 1; })()"); time.sleep(0.3)
            ed.call("Emulation.clearDeviceMetricsOverride", {}); time.sleep(0.6)
            # the Studio menu as the website shows it: Home, then groups each with its heading, no heading or divider alone
            ed.js(CLOSE); m = ed.js(APP_GEO)
            sub = [x for x in m["order"]]
            ok("studio_menu_website_groups_in_order", m["open"] and sub == sorted(sub, key=APP_ORDER.index) and sub[0] == "mGoHome" and not m["lone"]
               and all(x in sub for x in ("#backups", "mBackupAll", "sdImport", "mSavesOut", "mSavesIn", "mSavesKept", "#help", "howBtn", "mCredits", "mLegal", "#shop", "mMerch"))
               and "#console" not in sub and "mConsoleBackup" not in sub and all(g["role"] == "group" and g["named"] for g in m["groups"]), m)
            # with the Windows app's rows shown (and a Store with listings), every group, while open; then a whole group hidden and
            # shown again while the menu stays open
            ed.js(APP_SHOW + '(["mConsoles","mConsoleBackup","mPlaySet","mInstall","mUpdate","mUpdChk","mUpdAuto","mStore"])'); time.sleep(0.2)
            for w, h, tag in ((1440, 950, "wide"), (390, 844, "narrow")):
                ed.call("Emulation.setDeviceMetricsOverride", {"width": w, "height": h, "deviceScaleFactor": 1, "mobile": w < 600}); time.sleep(0.8)
                ed.js(CLOSE); m = ed.js(APP_GEO); shot(ed, "studio-menu-" + tag)
                ok(f"studio_menu_every_group_in_order ({tag})", m["open"] and m["order"] == APP_ORDER and not m["lone"] and m["seps"] == 5, m)
                ok(f"studio_menu_nothing_cut_off ({tag})", m["open"] and not m["cut"] and m["box"][0] >= -1 and m["box"][1] <= m["vw"] + 1, m)
            ed.call("Emulation.clearDeviceMetricsOverride", {}); time.sleep(0.6)
            ed.js(CLOSE); ed.js(APP_GEO)
            ed.js(APP_HIDE + '(["mConsoles","mConsoleBackup","mPlaySet"])'); time.sleep(0.2); m1 = ed.js(APP_GEO)
            ed.js(APP_SHOW + '(["mPlaySet"])'); time.sleep(0.2); m2 = ed.js(APP_GEO)
            ok("studio_menu_a_group_hides_and_returns_while_open", m1["open"] and "#console" not in m1["order"] and m1["seps"] == 4 and not m1["lone"]
               and m2["open"] and m2["order"][:3] == ["mGoHome", "#console", "mPlaySet"] and m2["seps"] == 5 and not m2["lone"], [m1, m2])
            # the keyboard: opening focuses Home; Down walks only the rows shown, in order; End and Home reach the ends; Escape closes
            # the menu and returns to the Studio button
            def key(k, code):
                for t in ("keyDown", "keyUp"): ed.call("Input.dispatchKeyEvent", {"type": t, "key": k, "code": k, "windowsVirtualKeyCode": code})
                time.sleep(0.08)
            ed.js(CLOSE); ed.js("$('appBtn').focus(); $('appBtn').click()"); time.sleep(0.3)
            rows = [x for x in ed.js(APP_GEO)["order"] if not x.startswith("#")]; seen = [ed.js("document.activeElement.id")]
            for _ in range(len(rows) - 1): key("ArrowDown", 40); seen.append(ed.js("document.activeElement.id"))
            key("ArrowDown", 40); wrap = ed.js("document.activeElement.id"); key("End", 35); end = ed.js("document.activeElement.id"); key("Home", 36); home = ed.js("document.activeElement.id")
            key("Escape", 27); esc = ed.js("({open:!$('appMenu').hidden, focus:document.activeElement.id, expanded:$('appBtn').getAttribute('aria-expanded')})")
            ok("studio_menu_keyboard_walks_rows_shown_and_escape_returns", seen == rows and wrap == rows[0] and end == rows[-1] and home == rows[0]
               and esc == {"open": False, "focus": "appBtn", "expanded": "false"}, {"rows": rows, "seen": seen, "wrap": wrap, "end": end, "home": home, "esc": esc})
            # its rows still do what they did: Help, Homebrew, Credits and Legal open their Help chapters; Merch opens its shop outside;
            # the Workbench row keeps the Workbench's mark
            ed.js("(()=>{ window.__R=[]; window.openGuide=s=>__R.push('guide:'+s); window.open=(u)=>{ __R.push('open:'+u); return null; }; return 1; })()")
            for rid in ("howBtn", "mDevs", "mCredits", "mLegal", "mMerch"):
                ed.js(CLOSE); ed.js("$('appBtn').click()"); time.sleep(0.2); ed.js(f"$('{rid}').click()"); time.sleep(0.2)
            rec = ed.js("__R"); mark = ed.js("(()=>{ const i=document.querySelector('#mConsoleBackup .mic img.wbmark'); return !!i&&getComputedStyle(i.parentNode).display!=='none'; })()")
            ok("studio_menu_rows_keep_their_actions", rec == ["guide:start", "guide:homebrew", "guide:credits", "guide:legal", "open:https://classic-cart-studio.printful.me/"] and mark, {"rec": rec, "mark": mark})
            ed.js(CLOSE)
            exp = ed.js(f"JSON.stringify(csFileFor(CS.items['{aid}']))")
            ed.js(f"csImportObject({exp}, 'restore.json')"); time.sleep(1.5); state("a collection restored from a file")
            ed.js(f"csDelete('{bid}')"); time.sleep(0.5); state("a collection deleted")
            for i in range(30):
                left = ed.js("csList().length")
                if not left: break
                ed.js("csDelete(CS.active||csList()[0].id)"); time.sleep(0.2)
            state("no collection left")
            bad = [(t, s) for t, s in states if s["text"] != want or s["aria"] != "menu" or want not in s["label"]]
            ok("the_menu_button_is_always_named_my_collections", not bad and len(states) >= 8, bad or states)
            for w, h, scale, tag in ((1440, 950, 1, "wide"), (900, 950, 1, "medium"), (390, 844, 1, "narrow"), (1280, 520, 1, "short"), (720, 900, 2, "twice the scale")):
                ed.call("Emulation.setDeviceMetricsOverride", {"width": w, "height": h, "deviceScaleFactor": scale, "mobile": w < 600})
                time.sleep(0.8); f = ed.js(FOOT); shot(ed, "footer-" + tag.replace(" ", "-"))
                ok(f"footer_paragraph_on_its_own_row_below_the_links ({tag}, {w}x{h})", f["below"] and not f["overlapX"] and not f["inLinks"], f)
            ok("footer_words_and_destinations_unchanged", f["note"] == words and f["hrefs"] == ["#", "https://classic-cart-studio.printful.me/", "https://github.com/sponsors/Rance9"], f)
    finally:
        srv.shutdown()
    passed = sum(1 for _, c in res if c); print(f"RESULT {passed}/{len(res)}")
    if a.out: json.dump({"results": res}, open(a.out, "w", encoding="utf-8"), indent=1)
    return 0 if res and passed == len(res) else 1

if __name__ == "__main__":
    sys.exit(main())
