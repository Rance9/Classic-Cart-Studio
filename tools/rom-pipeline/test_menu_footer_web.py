r"""The collection menu keeps its name and the footer's contributions paragraph has its own row (built website, headless Edge, one fresh
profile; the Windows app and the installed web app show the same page):
  name      the toolbar's collection button is named My Collections (text and accessible name, a menu button) with no collection open,
            with an empty and a filled collection, after creating, switching, renaming (a long name), restoring and deleting one; the
            open collection is the menu's checked first row with its game count, and the status bar's report names it
  menu      its groups in order (choose, make or manage a collection; the open collection's actions; games and HOME; backups; the
            console in the Windows app only; the other platform last), and every name and command, the long name too, wraps inside the
            menu with nothing cut off, at a wide and a narrow window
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
