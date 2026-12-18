r"""Install on Console's review storage chart, its busy dialog, the one Install click and Back Up Console inside the flow: the built page as
Classic Cart Studio for Windows shows it, against the app's own Background Helper (temporary data only; the console, its backup
prerequisite and CCS Console Workbench are the stand-ins at the device boundary, see install_route_harness.py and route_test_backend.py).
Every step is a real click on (or a key pressed at) a visible control.
  picker     Options part 1's starting theme list: on a tall window the dialog grows to show the whole open list without scrolling; on a
             short one it stops at the window's height and only its content scrolls; the footer stays on screen in both
  wording    Startup: two peer choices with the console's power-on outcome now, CCS Nucleus's details only once it is chosen; the
             review's Auto-Shutdown row shows only the planned setting
  forward    every forward action goes through the busy dialog: a held Collection Next paints "Please wait…" before its work and says it
             only once it is still working; more clicks and Enter start nothing; an instant step (Options part 1 to part 2) says nothing
  chart      the review's console storage: the built-in storage (Nintendo's system and games, games and saves, add-ons, CCS HOME, other,
             overhead, reserved, free) and one bar per readable USB drive, a drive the console cannot read said as such; each bar's parts
             add up to its total, the built-in total is the whole storage device; every bar has a text label; a drive removed while the
             review waits is noticed from the storage's identity and the chart measured again; the chart never holds up Install
  legend     size first: each row its swatch, its amount, then its short name, in the bar's order; the amounts share one right-aligned
             column per bar and each name starts 8-12 px after its amount; at most two content-sized groups, inside the chart, at a
             desktop and a narrow width (a group below the other where two do not fit); Free space stands out
  busy       the Install click paints the busy dialog before the delayed console check answers, and announces it once it is still
             working; a storage read still running is asked to stop and Install's own console read is sent at once (the app lets it
             wait for that read's current answer, never longer); more clicks and Enter start nothing; that one click reaches the
             explicit confirmation (nothing written)
  review     the review's Backup line is one compact status: with no verified backup "A verified backup is required before installation."
             (amber) and the footer's one primary action is Back Up Console, which opens the backup step itself (no console check, no
             confirmation); no folder, second copy or folder button on the review, also when the saved folder is gone or on a missing
             drive; after a verified backup "Backup verified" (green) and Install on Console
  backup     with no verified backup the one Install click reaches Back Up Console in the flow (nothing confirmed); a backup folder saved
             in the Workbench's settings that is not there now (its parent is) is named, never made, and stops it, as does one on a
             drive that is not there; Choose a Backup Folder (the app's folder dialog) makes it usable for this wizard's task; a wrong
             console, a failed backup and a backup left in the Workbench (Back: "canceled") each say so and advance nothing, and Try
             Again opens it again with the plan and the chosen folder kept; a verified backup of the same console, then Check the
             Console Again: the same reviewed plan with the verified backup (the chosen folder ended with its task), and Install reaches
             the explicit confirmation (nothing written)
  shortcut   the window's status bar names the open collection as a Change collection button (window.__ccsCollectionPicker, as the window
             calls it; its message channel stood in): the toolbar's My Collections menu opens at the lower left above the bar with the
             keyboard on its first row; Escape cancels and sends the keyboard back to the bar; a row clicked switches as the toolbar's
             menu does, and the bar follows the switch and a rename; a row chosen with the keyboard switches and returns the keyboard; a
             second press closes it
  boundary   the helper's folders are temporary; no real console session was asked for
    python test_install_wizard_storage_backup_web.py --site <built site> [--src <source tree>] [--tmp DIR] [--out result.json] [--shots DIR]
Needs headless Edge and the private cdp_edge module on PYTHONPATH (as the other *_web.py tests)."""
from __future__ import annotations
import argparse, hashlib, json, os, re, string, sys, time
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
from install_route_harness import Rig   # noqa: E402

LOOK = r"""(()=>{ const P=$('hkpanel'), B=$('hkBody'), F=$('hkFoot'), box=P.querySelector('.mbox'); const r=e=>{ const x=e.getBoundingClientRect(); return [Math.round(x.left),Math.round(x.top),Math.round(x.right),Math.round(x.bottom)]; };
 const prim=[...P.querySelectorAll('#hkFoot .btn.hk')].filter(e=>e.getClientRects().length>0);
 return JSON.stringify({screen:WZ.screen, title:$('hkTitle').textContent, text:B.innerText, prim:prim.map(b=>b.textContent.trim()+(b.disabled?' (off)':'')), back:!!$('wzBack'),
  box:r(box), body:r(B), foot:F?r(F):null, sh:B.scrollHeight, ch:B.clientHeight, vh:innerHeight, vw:innerWidth}); })()"""
BUSY = r"""(()=>{ const o=$('wzBusy'); return JSON.stringify({shown:!!o&&!o.hidden&&o.getClientRects().length>0, label:o?$('wzBusyT').textContent:'', focus:document.activeElement&&document.activeElement.id,
 role:o?$('wzBusyBox').getAttribute('role'):null, said:o?$('wzBusyS').textContent:'', inert:!!$('hkBody').inert&&!!$('hkFoot').inert, bm:!!WZ.bm}); })()"""
# when the busy dialog was painted and when it was announced, from the click on the footer's forward button (the page's own clock)
WATCH = r"""(()=>{ if(window.__bzObs) window.__bzObs.disconnect(); const z=window.__bz={click:null, say:null, shows:0}; const now=()=>Math.round(performance.now());
 document.addEventListener('click', e=>{ if(e.target&&e.target.id==='wzNext'&&z.click===null) z.click=now(); }, {capture:true, once:true});
 const o=new MutationObserver(ms=>{ for(const m of ms){ if(m.type==='attributes'&&m.target.id==='wzBusyBox'&&m.attributeName==='role'&&m.target.getAttribute('role')&&z.say===null) z.say=now();
   if((m.type==='attributes'&&m.target.id==='wzBusy'&&!m.target.hidden)||[...(m.addedNodes||[])].some(n=>n.id==='wzBusy')) z.shows++; } });
 o.observe($('hkpanel'), {attributes:true, childList:true, subtree:true, attributeFilter:['hidden','role']}); window.__bzObs=o; return 1; })()"""
SPACE = {"usb": [{"name": "sda1", "mount": "/media", "total_kb": 7_800_000, "used_kb": 1_200_000, "hakchi_kb": 900_000, "views": ["/mnt/usb"], "overhead_kb": 4_096},
                 {"name": "sdb1", "size_kb": 31_000_000, "unmounted": True}],
         "use_kb": {"/var/lib/ccs/home": 41_000, "/var/lib/hakchi/games/nes-usa/x": 12_000}, "delay": 1.5}
# each part's full description (the bar's spoken description and its tooltips) and its short legend name
SEGS = {"system": "Nintendo’s built-in system and games", "games": "Games and saves on the console", "addons": "Hakchi and other add-ons", "ccs": "CCS HOME and its games",
        "other": "Other or unclassified", "overhead": "File system and layout overhead", "reserved": "Reserved by the file system", "free": "Free",
        "drive_hakchi": "Hakchi games and saves on this drive", "drive_other": "Other files"}
LEG = {"system": "Nintendo system and games", "games": "Games and saves", "addons": "Hakchi and add-ons", "ccs": "CCS HOME and games", "other": "Other files",
       "overhead": "File system overhead", "reserved": "Reserved space", "free": "Free space", "drive_hakchi": "Hakchi games and saves", "drive_other": "Other files"}
# each legend's geometry: its groups and, per row, the amount column's width, the amount's right edge and the name's left edge
GEO = r"""JSON.stringify([...document.querySelectorAll('#wzStorage .wzstd')].filter(d=>d.querySelector('.wzstg')).map(d=>{ const R=e=>e.getBoundingClientRect(), box=R(d.querySelector('.wzstl')), gs=[...d.querySelectorAll('.wzstg')];
 const rows=gs.map(g=>[...g.querySelectorAll('li')].map(l=>{ const a=R(l.querySelector('.wzsta')), v=R(l.querySelector('.wzstv')), k=l.querySelector('.wzstk'), n=R(k);
  return {key:[...l.classList].find(c=>c.startsWith('k-')).slice(2), aw:+a.width.toFixed(1), vr:+v.right.toFixed(1), nl:+n.left.toFixed(1), gap:+(n.left-v.right).toFixed(1), fw:+getComputedStyle(k).fontWeight, text:l.innerText.replace(/\s+/g,' ').trim()}; }));
 return {groups:gs.length, tops:gs.map(g=>Math.round(R(g).top)), lefts:gs.map(g=>Math.round(R(g).left)), rights:gs.map(g=>Math.round(R(g).right)), box:[Math.round(box.left),Math.round(box.right)], rows}; }))"""
BKLINE = r"""JSON.stringify((()=>{ const e=$('wzBackupLine'); if(!e) return null; const c=getComputedStyle(e); return {cls:e.className, text:e.innerText, border:c.borderLeftColor, status:getComputedStyle(e.querySelector('.wzbks')).color, btns:[...e.querySelectorAll('button')].map(b=>b.textContent.trim())}; })())"""
MENU = r"""JSON.stringify((()=>{ const m=$('collMenu'), r=m.getBoundingClientRect(), a=document.activeElement; return {open:!m.hidden, atbar:m.classList.contains('atbar'), r:[Math.round(r.left),Math.round(r.top),Math.round(r.right),Math.round(r.bottom)], vh:innerHeight, vw:innerWidth,
 focus:a&&a.closest&&a.closest('#collMenu')?'menu':(a&&(a.id||a.tagName)), rows:[...m.querySelectorAll('#csQuick .mi')].map(b=>b.innerText.replace(/\s+/g,' ').trim()), active:CS.active, posted:(window.__posted||[]).slice()}; })())"""


def legend_ok(geo):
    """at most two groups inside the chart; per group one amount column (right edges together) and names starting together 8-12 px after it;
    one amount width for the whole bar; Free space stands out"""
    bad = []
    for b in geo:
        rows = [r for g in b["rows"] for r in g]
        if not (1 <= b["groups"] <= 2): bad.append(("groups", b["groups"]))
        if any(l < b["box"][0] - 1 or r > b["box"][1] + 1 for l, r in zip(b["lefts"], b["rights"])): bad.append(("outside", b["lefts"], b["rights"], b["box"]))
        if max(r["aw"] for r in rows) - min(r["aw"] for r in rows) > 0.6: bad.append(("amount widths", [r["aw"] for r in rows]))
        for g in b["rows"]:
            if max(r["vr"] for r in g) - min(r["vr"] for r in g) > 0.6 or max(r["nl"] for r in g) - min(r["nl"] for r in g) > 0.6: bad.append(("columns", g))
        if any(not (8 <= r["gap"] <= 12) for r in rows): bad.append(("gap", [r["gap"] for r in rows]))
        if any(r["key"] == "free" and r["fw"] < 600 for r in rows): bad.append(("free", [r for r in rows if r["key"] == "free"]))
    return not bad, bad


def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--src", default=os.path.dirname(os.path.dirname(HERE))); ap.add_argument("--site", required=True)
    ap.add_argument("--tmp", default=None); ap.add_argument("--out"); ap.add_argument("--shots"); a = ap.parse_args()
    res = {}; notes = {}
    def ok(k, c, d=None):
        res[k] = bool(c); print(f"{k}={'PASS' if c else 'FAIL'}" + ("" if c else f" ({str(d)[:900]})"), flush=True)
    rig = Rig(a.src, a.site, a.tmp or os.path.join(os.path.dirname(os.path.abspath(a.site)), "tmp"), name="iwsb")
    js = lambda x: rig.ed.js(x)
    seen = []
    def look():
        m = json.loads(js(LOOK)); seen.append(m["text"]); return m
    def shot(n):
        if a.shots: rig.shot(os.path.join(a.shots, n + ".png"))
    def wait(expr, t=120, what=None): return rig.wait(expr, t, what)
    def nxt(): rig.click("#wzNext")
    def view(w, h): rig.ed.call("Emulation.setDeviceMetricsOverride", {"width": w, "height": h, "deviceScaleFactor": 1, "mobile": False}); time.sleep(0.6)
    def count(path): return sum(1 for r in rig.requests() if r.get("path") == path and r.get("method") == "POST")
    REVIEW = "WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&!WZ.busy&&!WZ.bm&&!$('wzNext').disabled"
    STEADY = "sel.size>=2&&!rdyS().busy&&rdyS().st.size>=2&&[...rdyS().st.values()].every(v=>v==='ready')&&(!CS.starter||CS.starter.state==='done')"
    try:
        rig.start_backend(); rig.set_console(space=SPACE)
        hwid = json.load(open(os.path.join(rig.standin, "console.json"), encoding="utf-8"))["hwid"]
        rig.start_page(); rig.wait(STEADY, 240, "the Included Games and their first game-file check")
        for _ in range(2): time.sleep(1.5); rig.wait(STEADY, 120, "the open collection settled")
        rig.click("#hkBtn"); wait("$('hkpanel').classList.contains('open')&&WZ.screen==='collection'&&!!$('wzNext')&&!$('wzNext').disabled", 240, "the files checked")
        # ---- forward: Collection Next held at its own work (its collection question, answered later): the wait is painted first, said later
        i0 = count("/api/console/home/inspect")
        js("window.__cew=confirmExportWarnings; confirmExportWarnings=()=>new Promise(r=>{ window.__cewGo=r; }); 1"); js(WATCH)
        at = rig.click("#wzNext"); h0 = json.loads(js(BUSY)); shot("00-collection-next-held")
        time.sleep(1.2); h1 = json.loads(js(BUSY)); z = json.loads(js("JSON.stringify(window.__bz)"))
        for t in ("mouseMoved", "mousePressed", "mouseReleased"):
            rig.ed.call("Input.dispatchMouseEvent", {"type": t, "x": at["x"], "y": at["y"], "button": "left" if t != "mouseMoved" else "none", "clickCount": 1})
        rig.key("Enter"); time.sleep(0.5); h2 = json.loads(js(BUSY))
        ok("forward_held_collection_next_paints_please_wait_first", h0["shown"] and h0["inert"] and h0["focus"] == "wzBusyBox" and h0["label"] == "Please wait…" and js("WZ.screen") == "collection", h0)
        ok("forward_held_collection_next_said_only_while_still_working", h1["role"] == "alertdialog" and h1["said"] == "Please wait…" and z["click"] is not None and z["say"] is not None
           and z["say"] - z["click"] >= 380, (h1, z))
        ok("forward_held_collection_next_more_clicks_start_nothing", h2["shown"] and js("WZ.screen") == "collection" and count("/api/console/home/inspect") == i0, (h2, count("/api/console/home/inspect") - i0))
        js("confirmExportWarnings=window.__cew; window.__cewGo(true); 1")
        wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading&&!$('wzNext').disabled", 120, "the console read")
        ok("forward_collection_next_goes_on_once", count("/api/console/home/inspect") == i0 + 1 and js("!WZ.bm&&$('wzBusy').hidden&&$('wzBusyBox').getAttribute('role')===null"), count("/api/console/home/inspect") - i0)
        nxt(); wait("WZ.screen==='addons'&&!WZ.bm", 60, "Options part 1")
        # ---- picker: the dialog grows with the open list up to the window's height, and scrolls only there
        for tag, (w, h) in (("tall", (1600, 1500)), ("short", (1280, 600))):
            view(w, h); js("$('hkBody').scrollTop=0; 1"); rig.click("#thBtn"); wait("TH.open", 10); time.sleep(0.8)
            m = look(); lst = json.loads(js("JSON.stringify((()=>{ const r=$('thList').getBoundingClientRect(), b=$('hkBody').getBoundingClientRect(); return [Math.round(r.top),Math.round(r.bottom),Math.round(b.top),Math.round(b.bottom)]; })())"))
            shot(f"01-picker-{tag}"); rig.key("Escape"); time.sleep(0.3)
            foot_on = m["foot"] and m["foot"][3] <= m["vh"] + 1 and m["foot"][1] >= 0
            if tag == "tall":
                ok("picker_tall_window_grows_without_scrolling", foot_on and m["sh"] <= m["ch"] + 1 and lst[0] >= lst[2] - 1 and lst[1] <= lst[3] + 1 and m["box"][3] <= m["vh"], (m, lst))
            else:
                ok("picker_short_window_scrolls_only_at_the_cap", foot_on and m["sh"] > m["ch"] + 1 and m["box"][3] <= m["vh"] + 1 and m["box"][3] - m["box"][1] >= m["vh"] * 0.8, (m, lst))
            notes["picker_" + tag] = {k: m[k] for k in ("box", "body", "foot", "sh", "ch", "vh")}
        view(1600, 1000)
        js(WATCH); nxt(); wait("WZ.screen==='startup'&&!WZ.bm", 60, "Options part 2"); time.sleep(0.6); z = json.loads(js("JSON.stringify(window.__bz)"))
        ok("forward_instant_step_says_nothing", z["say"] is None and js("$('wzBusy').hidden&&document.activeElement&&document.activeElement.id==='wzQ'"), z)
        # ---- wording: Startup's two peer choices; the review's Auto-Shutdown row (the help term: marked by the glossary once the screen is drawn)
        try: wait("!!$('cStartNucL').querySelector('.gterm')", 10, "the CCS Nucleus help term")
        except Exception: pass
        st = json.loads(js("JSON.stringify({keep:$('cStartKeep').checked, nuc:$('cStartNuc').checked, details:!!$('cNucDetails'), text:$('cNucCard').innerText, term:!!$('cStartNucL').querySelector('.gterm'), terms:document.querySelectorAll('#cNucCard .gterm').length, radios:document.querySelectorAll(\"input[name='cStart']\").length})"))
        shot("02-startup")
        ok("wording_startup_two_peer_choices", st["radios"] == 2 and st["keep"] and not st["nuc"] and not st["details"] and st["term"] and st["terms"] == 1 and "Keep the console’s current startup" in st["text"]
           and "Use CCS Nucleus" in st["text"] and "Now on this console:" in st["text"], st)
        rig.click("#cStartNuc"); wait("!!$('cNucDetails')", 10); d1 = js("!!$('cNucDetails')"); rig.click("#cStartKeep"); wait("!$('cNucDetails')&&CONSOLE.addons.nucleus==='none'", 10)
        ok("wording_nucleus_details_only_when_chosen", d1 and js("!$('cNucDetails')"))
        nxt(); wait(REVIEW, 600, "the review")
        s = look(); shot("03-review")
        ok("wording_review_auto_shutdown_planned_only", re.search(r"Auto-Shutdown\s+Off \(the console stays on until you switch it off\)", s["text"]) is not None
           and "Afterwards: " not in s["text"] and "Now: " not in s["text"], s["text"][:1500])
        # ---- chart: measured from the console after the review is ready; never in Install's way
        wait("!!WZ.st&&WZ.st.state==='ok'&&!!document.querySelector('#wzStorage .wzstbar')", 120, "the storage chart")
        time.sleep(0.3); shot("04-review-storage")
        ch = json.loads(js("JSON.stringify({r:WZ.st.r, bars:[...document.querySelectorAll('#wzStorage .wzstd')].map(d=>({name:(d.querySelector('.wzstn b')||{}).textContent||'', total:(d.querySelector('.wzstn span')||{}).textContent||'', aria:(d.querySelector('.wzstbar')||{getAttribute:()=>null}).getAttribute('aria-label'), legend:[...d.querySelectorAll('.wzstl li')].map(l=>l.innerText.replace(/\\s+/g,' ').trim()), text:d.innerText})), text:$('wzStorage').innerText, pos:[...document.querySelectorAll('#wzC > .msg, #wzC > div')].map(e=>e.id).filter(Boolean)})"))
        r = ch["r"]; b = r["builtin"]; drives = r["drives"]
        ssum = lambda x: sum(g["bytes"] for g in x["segments"])
        ok("chart_builtin_breakdown_reconciles", b["ok"] and b["breakdown"] and [g["key"] for g in b["segments"]] == ["system", "games", "addons", "ccs", "other", "overhead", "reserved", "free"]
           and ssum(b) == b["total"] and all(g["bytes"] >= 0 for g in b["segments"]) and b["segments"][0]["bytes"] == 37_748_736, b)   # Nintendo's parts outside the data storage (36 MiB)
        ok("chart_usb_drive_once_and_unreadable_said", len(drives) == 2 and ssum(drives[0]) == drives[0]["total"] == (7_800_000 + 4_096) * 1024
           and [g["key"] for g in drives[0]["segments"]] == ["drive_hakchi", "drive_other", "overhead", "free"] and drives[1] == {"unreadable": True, "total": 31_000_000 * 1024}, drives)
        bars = ch["bars"]
        ok("chart_bars_have_text_labels_and_totals", len(bars) == 3 and bars[0]["name"] == "Built-in storage" and bars[1]["name"] == "USB drive or SD card 1" and bars[2]["name"] == "USB drive or SD card 2"
           and all(SEGS[g["key"]] in bars[0]["aria"] for g in b["segments"]) and len(bars[0]["legend"]) == 8
           and "in all" in bars[0]["total"] and bars[1]["aria"] and len(bars[1]["legend"]) == 4 and "cannot read it" in bars[2]["text"] and "Free space" in ch["text"], bars)
        row = lambda g, l: re.fullmatch(r"[0-9][0-9.,]* ?[A-Za-z]+ " + re.escape(LEG[g["key"]]), l) is not None
        ok("legend_size_first_short_names_in_bar_order", all(row(g, l) for g, l in zip(b["segments"], bars[0]["legend"])) and all(row(g, l) for g, l in zip(drives[0]["segments"], bars[1]["legend"])), [x["legend"] for x in bars[:2]])
        geo = json.loads(js(GEO)); good, why = legend_ok(geo)
        ok("legend_desktop_one_amount_column_names_close_two_groups", good and len(geo) == 2 and all(x["groups"] == 2 for x in geo), (why, geo))
        notes["legend_desktop"] = geo
        view(720, 1000); time.sleep(0.6); shot("04b-review-storage-narrow"); geo = json.loads(js(GEO)); good, why = legend_ok(geo)
        ok("legend_narrow_width_same_rules_inside_the_chart", good and len(geo) == 2, (why, geo)); notes["legend_narrow"] = geo
        view(1600, 1000)
        ok("chart_names_no_device_or_place", "sda1" not in ch["text"] and "/media" not in ch["text"] and hwid not in ch["text"] and hwid not in json.dumps(r), ch["text"][:400])
        notes["chart"] = {"builtin": b, "drives": drives}
        sig0 = r["sig"]; rig.set_console(space={**SPACE, "usb": [SPACE["usb"][0]]})   # the drive the console could not read is taken out
        wait("!!WZ.st&&WZ.st.state==='ok'&&WZ.st.r.sig!==%s&&WZ.st.r.drives.length===1&&document.querySelectorAll('#wzStorage .wzstd').length===2" % json.dumps(sig0), 120, "the chart measured again")
        ok("chart_drive_removed_while_the_review_waits_is_noticed", js("WZ.screen==='review'&&!WZ.confirm&&!WZ.bm") and js("WZ.st.r.builtin.total") == b["total"], js("JSON.stringify(WZ.st.r.drives)"))
        rig.set_console(space=SPACE)
        # ---- busy: the Install click paints the dialog first; more clicks and Enter start nothing; one click reaches the confirmation
        js("wzStRun(true); 1"); wait("!!WZ.st&&WZ.st.running", 10, "a new storage read")   # the chart measuring when Install is chosen
        c0, i0, k0 = count("/api/console/home/check"), count("/api/console/home/inspect"), count("/api/console/home/confirm")
        rig.rules([{"id": "chk", "method": "POST", "path": "/api/console/home/check", "hold": "chk", "times": 1}])
        js(WATCH); tc = time.time(); at = rig.click("#wzNext"); b0 = json.loads(js(BUSY)); shot("05-busy")
        ok("busy_dialog_painted_at_the_click", b0["shown"] and b0["bm"] and b0["inert"] and b0["focus"] == "wzBusyBox" and b0["label"].endswith("…"), b0)
        end = time.time() + 120
        while time.time() < end and count("/api/console/home/check") == c0: time.sleep(0.2)
        held = count("/api/console/home/check") == c0 + 1; b1 = json.loads(js(BUSY))
        for _ in range(3):
            for t in ("mouseMoved", "mousePressed", "mouseReleased"):
                rig.ed.call("Input.dispatchMouseEvent", {"type": t, "x": at["x"], "y": at["y"], "button": "left" if t != "mouseMoved" else "none", "clickCount": 1})
        rig.key("Enter"); rig.key(" "); rig.key("Enter"); time.sleep(1.0)
        b2 = json.loads(js(BUSY))
        z = json.loads(js("JSON.stringify(window.__bz)"))
        ok("busy_dialog_stays_while_the_delayed_check_runs", held and b1["shown"] and b2["shown"] and b1["label"] == "Checking the plan against the console…" and not js("!!WZ.confirm"), (held, b1, b2))
        ok("busy_dialog_said_once_still_working", b1["role"] == "alertdialog" and b1["said"] == b1["label"] and z["say"] is not None and z["say"] - z["click"] >= 380, (b1, z))
        rq = [x for x in rig.requests() if x.get("t", 0) >= tc and x.get("method") == "POST"]
        can = next((x["t"] for x in rq if x["path"] == "/api/console/home/cancel"), None); ins = next((x["t"] for x in rq if x["path"] == "/api/console/home/inspect"), None)
        ok("busy_storage_read_asked_to_stop_and_install_goes_on_at_once", can is not None and ins is not None and 0 <= ins - can < 1.0 and js("WZ.st.stopped===true"), (can, ins))
        rig.release("chk"); wait("!!WZ.confirm&&!WZ.bm", 240, "the confirmation"); time.sleep(0.4); s = look(); shot("06-confirm")
        ok("busy_extra_clicks_and_enter_start_nothing", count("/api/console/home/check") == c0 + 1 and count("/api/console/home/inspect") == i0 + 1 and count("/api/console/home/confirm") == k0 + 1, (count("/api/console/home/check") - c0, count("/api/console/home/inspect") - i0, count("/api/console/home/confirm") - k0))
        ok("one_install_click_reaches_the_confirmation", s["screen"] == "review" and s["prim"] == ["Confirm and Install"] and not js("$('wzBusy')&&!$('wzBusy').hidden") and not js("!!WZ.task"), s)
        rig.rules([])
        rig.click("#wzBack"); wait("WZ.screen==='review'&&!WZ.confirm&&WZ.rv&&WZ.rv.state==='ready'&&!WZ.bm", 120, "the review again"); wait(REVIEW, 600)
        # ---- backup: no verified backup, and the folders saved in the Workbench's settings are gone (their parent is still there)
        retired = os.path.join(rig.t, "retired backups")
        rig.set_admit(False); rig.set_backup_folder(retired, os.path.join(retired, "Second Copy"))
        plan0, inputs0, label0 = js("WZ.rv.plan.hash"), js("wzInputs()"), js("WZ.target.label")
        nxt(); wait("WZ.screen==='backup'&&!WZ.bm&&!!$('wzBkDest')&&!!WZ.bkPlace", 240, "Back Up Console"); time.sleep(0.4); s = look(); shot("07a-backup-saved-folder-gone")
        ok("backup_one_install_click_reaches_back_up_console", s["prim"] == ["Open Back Up Console (off)"] and s["back"] and not js("!!WZ.confirm||!!WZ.task") and "Back up this console" in s["text"]
           and "Console:" in s["text"] and "Hold the console’s RESET button" in s["text"] and "A USB drive or SD card connected to the console is not included" in s["text"], s["text"][:900])
        ok("backup_saved_folder_gone_named_and_never_made", retired in s["text"] and "This folder is set in CCS Console Workbench’s Settings, but it is not there now. Choose a backup folder." in s["text"]
           and "but that folder is not there now. CCS Console Workbench asks about it when the backup starts." in s["text"] and "created when the backup starts" not in s["text"]
           and not os.path.exists(retired) and rig.workbench_launches() == [] and js("WZ.bkPlace.primary_state") == "saved-missing" and js("WZ.bkPlace.usable") is False, s["text"][:900])
        rig.click("#wzBack"); wait(REVIEW, 600, "the review again")
        wait("!!WZ.bk&&WZ.bk.state==='needed'&&!$('wzNext').disabled", 120, "the backup status"); time.sleep(0.4); s = look(); bl = json.loads(js(BKLINE)); shot("07r-review-backup-needed")
        ok("review_backup_needed_compact_with_back_up_console", s["prim"] == ["Back Up Console"] and bl and "warn" in bl["cls"].split() and bl["btns"] == []
           and re.fullmatch(r"Backup\s+A verified backup is required before installation\.", bl["text"].strip()) is not None
           and retired not in s["text"] and "Second Copy" not in s["text"] and "choose a backup folder" not in s["text"].lower() and not js("!!$('wzBkFolder')"), (s["prim"], bl, s["text"][:900]))
        notes["review_backup_needed"] = bl
        # ---- and on a drive that is not there
        miss = next(L for L in reversed(string.ascii_uppercase) if not os.path.exists(L + ":\\"))
        rig.set_backup_folder(miss + r":\CCS Console Backups", os.path.join(rig.t, "second copies"))
        q0 = count("/api/console/home/backup-status"); js("wzBkStatus(true); 1")
        wait("!!WZ.bk&&WZ.bk.state==='needed'&&!WZ.bm&&!$('wzNext').disabled", 120, "the backup status again")
        end = time.time() + 60
        while count("/api/console/home/backup-status") == q0 and time.time() < end: time.sleep(0.2)
        wait("!!WZ.bk&&WZ.bk.state==='needed'&&!WZ.bm&&!$('wzNext').disabled", 120, "the backup status again"); time.sleep(0.6); s = look()
        ok("review_missing_drive_not_on_the_review", count("/api/console/home/backup-status") > q0 and s["prim"] == ["Back Up Console"] and (miss + ":\\") not in s["text"] and "cannot be reached" not in s["text"], s["text"][:900])
        c1, k1 = count("/api/console/home/check"), count("/api/console/home/confirm")
        nxt(); wait("WZ.screen==='backup'&&!WZ.bm&&!!$('wzBkDest')&&!!WZ.bkPlace&&WZ.bkPlace.primary_state==='missing'", 240, "Back Up Console"); time.sleep(0.4); s = look(); shot("07-backup-missing-destination")
        ok("review_back_up_console_opens_the_backup_step_itself", count("/api/console/home/check") == c1 and count("/api/console/home/confirm") == k1 and not js("!!WZ.confirm||!!WZ.task"), (count("/api/console/home/check") - c1, count("/api/console/home/confirm") - k1))
        ok("backup_missing_destination_said", "This folder cannot be reached now" in s["text"] and (miss + r":\CCS Console Backups") in s["text"] and s["prim"] == ["Open Back Up Console (off)"] and rig.workbench_launches() == [], s["text"][:900])
        chosen = os.path.join(rig.t, "chosen backups")
        js("CCSF.folder=async o=>({path:%s}); 1" % json.dumps(chosen))   # the app's own folder dialog, answered as a person choosing a new folder would
        rig.click("#wzBkFolder"); wait("!!WZ.bkPlace&&WZ.bkPlace.chosen&&!$('wzNext').disabled", 60, "the chosen folder"); s = look(); shot("08-backup-folder-chosen")
        ok("backup_choose_folder_makes_it_usable", s["prim"] == ["Open Back Up Console"] and chosen in s["text"] and "created when the backup starts" in s["text"] and js("WZ.screen==='backup'&&wzInputs()") == inputs0, s["text"][:600])
        # a different console, then a failed backup: each said, nothing advanced
        for tag, spec, want in (("wrong", {"outcome": "wrong-console"}, "That was a different console"), ("failed", {"outcome": "failed", "problem": "the backup could not be read back"}, "The backup did not finish: the backup could not be read back"),
                                ("left", {"outcome": "canceled"}, "The backup was canceled before it finished.")):   # Back in the Workbench ends its task as canceled
            rig.set_workbench(**spec); nxt(); wait("!!WZ.bt&&WZ.bt.final&&!WZ.bm", 120, f"the {tag} result"); time.sleep(0.4); s = look(); shot(f"09-backup-{tag}")
            ok(f"backup_{tag}_said_and_nothing_advanced", want in s["text"] and "Nothing was installed. Your choices and the review are kept." in s["text"] and s["prim"] == ["Try Again"]
               and not js("!!WZ.confirm||!!WZ.task") and open(rig.admit).read() == "refuse" and js("WZ.screen") == "backup", s["text"][:600])
        launches = rig.workbench_launches()
        key = hashlib.sha256(hwid.replace(" ", "").lower().encode()).hexdigest()
        model = js("WZ.target.identity.model")
        ok("backup_workbench_opened_for_this_console_and_folder", len(launches) == 3 and all("--task" in x and x[x.index("--task") + 1] == "backup" and x[x.index("--task-console") + 1] == key
           and x[x.index("--task-folder") + 1] == chosen and "--task-model" in x and x[x.index("--task-model") + 1] == model for x in launches)
           and len({x[x.index("--task-result") + 1] for x in launches}) == 3 and js("WZ.rv.plan.hash") == plan0, launches)   # each try its own task, the plan and the folder kept
        # a verified backup of this console: Check the Console Again, then the same reviewed plan with its backup, and Install to the confirmation
        rig.set_workbench(outcome="complete"); nxt(); wait("!!WZ.bt&&WZ.bt.final&&!WZ.bm", 120, "the verified backup"); time.sleep(0.4); s = look(); shot("10-backup-verified")
        ok("backup_verified_result_and_normal_mode", "The backup is verified, and a second copy is saved." in s["text"] and ("Saved in " + chosen) in s["text"] and "return the console to normal mode" in s["text"]
           and s["prim"] == ["Check the Console Again"] and not js("!!WZ.confirm"), (s["prim"], s["text"][:700]))
        nxt(); wait(REVIEW, 600, "the review again"); time.sleep(0.4); s = look(); shot("11-review-after-backup")
        ok("backup_returns_to_the_same_reviewed_plan", js("WZ.rv.plan.hash") == plan0 and js("wzInputs()") == inputs0 and js("WZ.target.label") == label0 and not js("!!WZ.confirm")
           and "The backup is verified. The console was checked again" in s["text"], (plan0, js("WZ.rv.plan.hash"), s["text"][:600]))
        wait("!!WZ.bk&&WZ.bk.state==='ok'&&!$('wzNext').disabled", 120, "the backup line"); time.sleep(0.3); s = look(); bl = json.loads(js(BKLINE)); shot("11b-review-backup-verified")
        ok("backup_review_shows_the_verified_backup", bl and "ok" in bl["cls"].split() and re.fullmatch(r"Backup\s+✓?\s*Backup verified( \(.+\))?", bl["text"].strip()) is not None and bl["btns"] == []
           and s["prim"] == ["Install on Console"] and chosen not in s["text"] and js("WZ.bk.destination.chosen") is False, (bl, s["prim"], s["text"][:900]))   # the chosen folder was this backup task's own: it ended with it
        notes["review_backup_verified"] = bl
        nxt(); wait("!!WZ.confirm&&!WZ.bm", 240, "the confirmation after the backup"); time.sleep(0.4); s = look(); shot("12-confirm-after-backup")
        ok("backup_then_install_reaches_the_confirmation_without_writing", s["prim"] == ["Confirm and Install"] and not js("!!WZ.task") and count("/api/console/home/install") == 0 and count("/api/console/home/update") == 0, s)
        rig.click("#wzBack"); wait("WZ.screen==='review'&&!WZ.confirm", 60)
        # ---- shortcut: the status bar's collection name (Change collection) opens the toolbar's own My Collections menu from the bar's corner
        view(1280, 800); rig.click("#hkClose"); wait("!$('hkpanel').classList.contains('open')&&!window.dlgTop()", 30, "the wizard closed")
        js("window.__posted=[]; window.chrome=window.chrome||{}; window.chrome.webview={postMessage:m=>window.__posted.push(String(m))}; 1")   # the window's message channel
        a0, n0 = js("CS.active"), js("csActive().name"); d = json.loads(js("JSON.stringify((r=>({id:r.id, name:r.name}))(csDuplicate(CS.active)))"))   # a second collection
        menu = lambda: json.loads(js(MENU))
        js("window.__ccsCollectionPicker(true); 1"); wait("!$('collMenu').hidden", 10, "the menu from the status bar"); time.sleep(0.4); m1 = menu(); shot("13-collection-from-status-bar")
        ok("shortcut_opens_my_collections_at_the_bar", m1["open"] and m1["atbar"] and 8 <= m1["r"][0] <= 16 and m1["vh"] - 14 <= m1["r"][3] <= m1["vh"] - 6 and m1["r"][1] >= 0
           and m1["focus"] == "menu" and any(n0 in x for x in m1["rows"]) and any(d["name"] in x for x in m1["rows"]), m1)
        rig.key("Escape"); time.sleep(0.4); m2 = menu()
        ok("shortcut_escape_cancels_and_returns_the_keyboard", not m2["open"] and not m2["atbar"] and m2["active"] == a0 and "status-bar-focus" in m2["posted"], m2)
        js("window.__posted.length=0; window.__ccsCollectionPicker(false); 1"); wait("!$('collMenu').hidden", 10); time.sleep(0.3)
        rig.click("#collMenu [data-cs='%s']" % d["id"]); wait("CS.active===%s" % json.dumps(d["id"]), 30, "the switch"); time.sleep(0.6); m3 = menu(); bar3 = json.loads(js("JSON.stringify(appBarState())"))
        on = js("appBarOn()"); said = lambda nm, ps: any(p.startswith("status-bar ") and (json.loads(p[11:])["collection"] or {}).get("name") == nm for p in ps)
        ok("shortcut_switches_like_the_toolbar_menu", not m3["open"] and m3["active"] == d["id"] and bar3["collection"]["name"] == d["name"] and "status-bar-focus" not in m3["posted"]
           and (not on or said(d["name"], m3["posted"])), (on, m3, bar3))
        js("csRename(CS.active, 'Status Bar Name'); 1"); wait("appBarState().collection.name==='Status Bar Name'", 10, "the rename"); time.sleep(0.4)
        ok("shortcut_bar_follows_a_rename", not on or said("Status Bar Name", json.loads(js("JSON.stringify(window.__posted)"))), js("JSON.stringify(window.__posted)"))
        js("window.__posted.length=0; window.__ccsCollectionPicker(true); 1"); wait("!$('collMenu').hidden&&!!document.activeElement.closest('#collMenu')", 10, "the menu with the keyboard")
        for _ in range(12):
            if js("document.activeElement.dataset.cs||''") == a0: break
            rig.key("ArrowDown"); time.sleep(0.15)
        foc = js("document.activeElement.dataset.cs||''"); rig.key("Enter"); wait("CS.active===%s" % json.dumps(a0), 30, "the keyboard switch"); time.sleep(0.6); m4 = menu()
        ok("shortcut_keyboard_switch_returns_the_keyboard_to_the_bar", foc == a0 and not m4["open"] and m4["active"] == a0 and "status-bar-focus" in m4["posted"], (foc, m4))
        js("window.__ccsCollectionPicker(false); 1"); wait("!$('collMenu').hidden", 10); js("window.__ccsCollectionPicker(false); 1"); time.sleep(0.3)
        ok("shortcut_second_press_closes", not menu()["open"] and not js("$('collMenu').classList.contains('atbar')"))
        notes["shortcut"] = {"opened": m1, "app_bar_on": on}
        home = os.path.expanduser("~")
        ok("boundary_no_screen_shows_this_pcs_own_folders", seen and not any(home.lower() in t.lower() for t in seen), [t[:200] for t in seen if home.lower() in t.lower()][:2])
        bd = rig.boundary()
        ok("boundary_temporary_folders_and_no_real_console", bd["data_in_temp"] and bd["env_in_temp"] and "real" not in bd["guard_log"], bd)
    except SystemExit: pass
    except Exception as e:
        import traceback; traceback.print_exc(); ok("stopped_at", False, repr(e))
    finally:
        rig.close(keep=bool(a.tmp))
    fails = [k for k, v in res.items() if not v]
    print(f"RESULT: {'PASS' if res and not fails else 'FAIL'} ({sum(res.values())}/{len(res)})" + (f" failed: {fails}" if fails else ""))
    if a.out: json.dump({"result": res, "notes": notes}, open(a.out, "w", encoding="utf-8"), indent=1, ensure_ascii=False)
    sys.exit(0 if res and not fails else 1)


if __name__ == "__main__":
    main()
