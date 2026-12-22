r"""Install on Console's review storage chart, its busy dialog, the one Install click and Back Up Console inside the flow: the built page as
Classic Cart Studio for Windows shows it, against the app's own Background Helper (temporary data only; the console in normal mode is the
stand-in at the device boundary, see install_route_harness.py and route_test_backend.py). Back Up Console and Set Up This Console run the
real CCS Console Workbench program headless (--backup-worker) against simulated consoles made by the engine's test program, and the backup
prerequisite is the engine's own Admission over the backups saved. Every step is a real click on (or a key pressed at) a visible control.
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
  busy       the review is the confirmation: the Install click shows the Install step (Step 5 of 5) with its checks at once, each
             ticked in order with the time so far; a storage read still running is asked to stop and Install's own console read is sent
             at once (the app lets it wait for that read's current answer, never longer); more clicks and Enter start nothing; Cancel
             while a check runs goes back to the review, nothing asked for or written
  review     the review's Backup line is one compact status: with no verified backup "A verified backup is required before installation."
             (amber, Step 4 of 6) and the footer's one primary action is Back Up Console, which opens the backup step itself (no console
             check, no confirmation); while the backup is verified the footer says Checking Backup… (off); no folder, second copy or folder button on the review, also when the saved folder is gone or on a
             missing drive; after a verified backup "Backup verified (date)" (green) and Install on Console
  backup     with no verified backup the review's Back Up Console reaches "Back up this console" (Step 5 of 6; the console's name, the required
             sentence, the console's USB drives as choices); a saved backup folder or second copy that is not there now (its parent is), or on a drive
             that is not there, says "This folder is unavailable. Choose another folder." in its own line, is never made, and Start Backup
             waits; each folder has its own Choose Folder (canceled: the choice stays; the other folder refused; a new folder made and
             saved for later backups); one copy only when said, for this backup; long paths stay inside their line. Start Backup: why
             recovery mode is needed, the recovery-mode steps (the TV stays dark) and the amber "Keep the USB cable connected." while it
             waits; a different console, a backup that fails and one canceled while waiting each say so, advance nothing and offer Try
             Again, and the page reads nothing from the console while the task has it; then progress (reading before verifying, Cancel
             offered, the cable warning, the time so far, the backup-size note beside the amounts), "Backup verified" with where it is
             saved and the second copy, both files there, the Workbench program running headless (--backup-worker, no window)
  progress   while the console's backup software starts (no total yet): a moving bar, the time so far and "Starting the backup software
             on your console… This can take more than a minute.", the engine's own words only in Technical Details
  return     Restart Console, then the way back is ONE operation (WZ.bkRet) in stages (restarting, its usual menu, the same console, the
             review), with the cable warning and the time so far: Check the Console Again while it waits for the menu is the same
             operation (no second read); three checks that fail are said with Try Again; while the console's read is held across many
             of the task's poll ticks, a click and a second request start nothing; once it answers, exactly one advance (to the review,
             the same reviewed plan, the verified backup found again by the engine's Admission, with Create New Backup beside it); Create
             New Backup opens the backup step (Step 5 of 6) with nothing checked or confirmed, and Back returns to the verified review
  steps      a new wizard for a console with an eligible backup has five steps (Console 2 of 5, Review Changes 4 of 5)
  names      the Console step names the console "NES Classic (n)"; Rename Console: Escape cancels, a name is saved (spaces made one) in the
             Workbench's settings (console_names) and shown with its kind in the window's title, the review and Back Up Console, and in
             the suggested backup name; Use the Usual Name gives the usual name back; the console's technical identity in its details
  media      the console's USB drive chosen with a second backup (the admission refused): after the console's verified backup, Next: the
             USB drive (Skip offered); the console switched off and the drive moved to this PC (a folder that stands in for it, listed by
             the Workbench's own storage list): only the drive that matches what the console showed can be chosen (another one cannot),
             its estimate, its backup by the Workbench's StorageBackup (verified, both copies), then back into the console; a console
             without drives and a storage read that did not answer say so; a DIFFERENT console found on the way back goes to Console
  picker     the app's own folder dialog: a click chooses a row and fills the Folder field, Ctrl+click and Ctrl+Space let it go, a click
             on the list's empty space chooses none, the field typed in chooses the row; New Folder asks "Create folder in …" in place
             of the footer (one footer, nothing chosen, the rest waits), Escape gives the earlier choice back, Enter makes the folder and
             chooses it; a double-click opens a folder
  setup      a stock console (nothing on USB in normal mode): Set Up This Console from the Console step: its first verified backup, then
             Continue to Prepare Console: the engine's plan with nothing written, its own confirmation, the preparation, Restart Console,
             and the console read in normal mode on the Console step, ready for its options
  shortcut   the window's status bar names the open collection as a Change collection button (window.__ccsCollectionPicker, as the window
             calls it; its message channel stood in): the toolbar's My Collections menu opens at the lower left above the bar with the
             keyboard on its first row; Escape cancels and sends the keyboard back to the bar; a row clicked switches as the toolbar's
             menu does, and the bar follows the switch and a rename; a row chosen with the keyboard switches and returns the keyboard; a
             second press closes it
  boundary   the helper's folders are temporary; no real console session was asked for
    python test_install_wizard_storage_backup_web.py --site <built site> --workbench <CCS-Console-Workbench.exe> --engine-tests <CcsBackup.Tests.exe>
        --fixtures <engine test fixtures> --kernel <a stock kernel image> [--src <source tree>] [--tmp DIR] [--out result.json] [--shots DIR]
Needs headless Edge and the private cdp_edge module on PYTHONPATH (as the other *_web.py tests)."""
from __future__ import annotations
import argparse, json, os, re, shutil, string, subprocess, sys, time
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
from install_route_harness import Rig   # noqa: E402

LOOK = r"""(()=>{ const P=$('hkpanel'), B=$('hkBody'), F=$('hkFoot'), box=P.querySelector('.mbox'); const r=e=>{ const x=e.getBoundingClientRect(); return [Math.round(x.left),Math.round(x.top),Math.round(x.right),Math.round(x.bottom)]; };
 const prim=[...P.querySelectorAll('#hkFoot .btn.hk')].filter(e=>e.getClientRects().length>0);
 return JSON.stringify({screen:WZ.screen, title:$('hkTitle').textContent, text:B.innerText, prim:prim.map(b=>b.textContent.trim()+(b.disabled?' (off)':'')), back:!!$('wzBack'),
  box:r(box), body:r(B), foot:F?r(F):null, sh:B.scrollHeight, ch:B.clientHeight, vh:innerHeight, vw:innerWidth}); })()"""
BUSY = r"""(()=>{ const o=$('wzBusy'); return JSON.stringify({shown:!!o&&!o.hidden&&o.getClientRects().length>0, label:o?$('wzBusyT').textContent:'', focus:document.activeElement&&document.activeElement.id,
 role:o?$('wzBusyBox').getAttribute('role'):null, said:o?$('wzBusyS').textContent:'', inert:!!$('hkBody').inert&&!!$('hkFoot').inert, bm:!!WZ.bm}); })()"""
# Install's checks as shown: the step line, its heading, the checks done, the one under way, the time so far, the footer and the busy dialog
CHECKS = r"""(()=>{ const P=$('hkpanel'), o=$('wzBusy'), q=$('wzQuiet'), st=$('wzStep'), h=document.querySelector('#hkBody .wzckh b'), l=[...document.querySelectorAll('#hkBody .wzchecks li')];
 return JSON.stringify({screen:WZ.screen, step:st?st.querySelector('span').textContent:'', head:h?h.textContent:'', list:l.length===4, done:l.filter(x=>x.classList.contains('done')).map(x=>x.innerText.trim().replace(/^✓\s*/,'')),
  now:(l.find(x=>x.classList.contains('now'))||{innerText:''}).innerText.trim(), since:((document.querySelector('#hkBody .wzckh .wzsince')||{}).textContent||''),
  busy:!!o&&!o.hidden, quiet:q?q.textContent.trim()+(q.disabled?' (off)':''):null, prim:[...P.querySelectorAll('#hkFoot .btn.hk')].map(b=>b.textContent.trim())}); })()"""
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
# the simulated consoles' own hardware IDs (as a console reports them): the reviewed console, another one, and a stock console to set up
HW_A, HW_B, HW_S = "0461aaaa 88180000 1e670000 6c118000", "0461bbbb 88180000 1e670000 6c118000", "0461cccc 88180000 1e670000 6c118000"
# the console's USB connection as the backup task looks at it: recovery mode, and nothing connected (a stock console in normal mode)
FEL = {"schema": "ccs-connection-assessment/1", "state": "FelReady", "usable": False, "repair": "None", "title": "The console is in recovery mode.", "detail": "", "person_steps": [],
       "ignored": [], "wait_and_recheck": False, "console": {"instance_id": "USB\\VID_1F3A&PID_EFE8\\TEST0001", "service": "WinUSB", "provider": "libwdi", "inf": "", "problem_code": 0}}
OFF = {"schema": "ccs-connection-assessment/1", "state": "NotConnected", "usable": False, "repair": "None", "title": "No console is connected.", "detail": "", "person_steps": [],
       "ignored": [], "wait_and_recheck": True, "console": None}
STICKS = os.environ.get("CCS_TEST_C_WORK", r"C:\NES\c-work")   # a test folder on another drive than the temporary folders (stand-in USB drives)
READS = ("/api/console/home/inspect", "/api/console/home/check", "/api/console/home/storage", "/api/console/connection")   # the page's own console reads
# the way back after Restart Console: the operation's stage, the stage the list marks, the ones done, the cable warning, the time so far
RET = r"""JSON.stringify((()=>{ const o=WZ.bkRet, t=l=>l.innerText.replace(/^[✓•!]\s*/,'').trim(), n=document.querySelector('#wzRetStages li.now, #wzRetStages li.bad');
 return {stage:o?o.stage:null, now:n?t(n):null, done:[...document.querySelectorAll('#wzRetStages li.done')].map(t), cable:!!$('wzBkCable'), cableText:$('wzBkCable')?$('wzBkCable').innerText:'', since:!!document.querySelector('#wzBkAfter [data-since]'),
  fail:$('wzRetFail')?$('wzRetFail').innerText:null, go:(window.__go||[]).slice()}; })())"""
# the app's own folder dialog as it is now: chosen rows, the focused row, the Folder field, the New Folder question and what waits meanwhile
FD = r"""JSON.stringify((()=>{ const m=$('ccsfd'); if(!m) return null; const q=s=>m.querySelector(s), rows=[...m.querySelectorAll('.fd-row')], nm=r=>r.querySelector('.fd-nm').textContent, ask=q('.fd-ask');
 const vis=e=>!!e&&!e.hidden&&e.getClientRects().length>0;
 return {rows:rows.map(nm), sel:rows.filter(r=>r.getAttribute('aria-selected')==='true').map(nm), fx:(rows.find(r=>r.classList.contains('fx'))||{querySelector:()=>({textContent:null})}).querySelector('.fd-nm').textContent,
  name:$('ccsfdN').value, addr:q('.fd-addr').value, making:m.classList.contains('fd-making'), ask:vis(ask)?ask.innerText:null, askLabel:$('ccsfdNewL')?$('ccsfdNewL').textContent:null,
  input:$('ccsfdNew')?{value:$('ccsfdNew').value, focus:document.activeElement===$('ccsfdNew'), selected:$('ccsfdNew').selectionStart===0&&$('ccsfdNew').selectionEnd===$('ccsfdNew').value.length}:null,
  foot:vis(q('.fd-foot')), acts:vis(q('.fd-acts')), inert:['.fd-bar','.fd-mid','.fd-foot','.fd-acts'].every(s=>q(s).inert),
  buttons:[...m.querySelectorAll('button')].filter(vis).map(b=>b.textContent.trim()).filter(t=>/Create Folder|Cancel|Choose|New Folder/.test(t)), active:document.activeElement&&(document.activeElement.className||document.activeElement.id)}; })())"""


def tree_sig(console):
    """a simulated console's storage (its dev folder) as it is now, each file's name, size and time: any write changes it"""
    out = []; folder = os.path.join(console, "dev")
    for root, _, files in os.walk(folder):
        for n in files:
            st = os.stat(os.path.join(root, n)); out.append((os.path.relpath(os.path.join(root, n), folder), st.st_size, st.st_mtime_ns))
    return sorted(out)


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
    ap.add_argument("--tmp", default=None); ap.add_argument("--out"); ap.add_argument("--shots")
    ap.add_argument("--workbench", required=True, help="CCS-Console-Workbench.exe built from the same source tree (run headless by the backup task)")
    ap.add_argument("--engine-tests", required=True, help="CcsBackup.Tests.exe (makes the simulated consoles; the engine's Admission over the saved backups)")
    ap.add_argument("--fixtures", required=True); ap.add_argument("--kernel", required=True); a = ap.parse_args()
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
    def mouse(x, y, ctrl=False, clicks=1):
        for t in ("mouseMoved", "mousePressed", "mouseReleased"):
            rig.ed.call("Input.dispatchMouseEvent", {"type": t, "x": x, "y": y, "button": "left" if t != "mouseMoved" else "none", "clickCount": clicks, "modifiers": 2 if ctrl else 0})
    def ctrl_click(sel): w = rig.where(sel); mouse(w["x"], w["y"], ctrl=True); return w
    def double_click(sel):
        w = rig.where(sel); mouse(w["x"], w["y"]); mouse(w["x"], w["y"], clicks=2); return w
    def ctrl_key(key, code):
        for t in ("keyDown", "keyUp"): rig.ed.call("Input.dispatchKeyEvent", {"type": t, "key": key, "code": code, "windowsVirtualKeyCode": 32 if key == " " else 0, "modifiers": 2})
    def type_text(t): rig.ed.call("Input.insertText", {"text": t})
    def names_saved(): return (json.load(open(rig.env["CCS_WORKBENCH_SETTINGS"], encoding="utf-8")).get("console_names") or [])
    REVIEW = "WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&!WZ.busy&&!WZ.bm&&!$('wzNext').disabled"
    STEADY = "sel.size>=2&&!rdyS().busy&&rdyS().st.size>=2&&[...rdyS().st.values()].every(v=>v==='ready')&&(!CS.starter||CS.starter.state==='done')"
    wb = os.path.abspath(a.workbench)
    def workbench_processes():
        """the Workbench program's processes from this build now: each one's command line and its main window (0: none)"""
        ps = ("$w=%s; @(Get-CimInstance Win32_Process -Filter \"Name='CCS-Console-Workbench.exe'\" | Where-Object { $_.ExecutablePath -eq $w } | ForEach-Object { "
              "$p=Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue; [pscustomobject]@{cmd=[string]$_.CommandLine; win=[int64]($(if($p){$p.MainWindowHandle}else{0}))} }) | ConvertTo-Json -Compress -AsArray") % ("'" + wb.replace("'", "''") + "'")
        o = subprocess.run(["pwsh", "-NoProfile", "-Command", ps], capture_output=True, text=True, timeout=120).stdout.strip()
        return json.loads(o) if o else []
    stick = other = None
    try:
        cons = os.path.join(rig.t, "consoles"); t0 = time.time()
        con_a, con_b, con_s = (os.path.join(cons, n) for n in ("reviewed", "another", "stock"))
        # the stock console is full size: the small consoles' data storage is a modified console's (with hakchi's files), which Prepare
        # Console rightly refuses as an earlier modification's leftovers
        for kind, hw, out, small in (("modified", HW_A, con_a, True), ("modified", HW_B, con_b, True), ("stock", HW_S, con_s, False)):
            p = subprocess.run([a.engine_tests, "--make-console", kind, "--hwid", hw, "--out", out, "--fixtures", a.fixtures, "--kernel", a.kernel] + (["--small"] if small else []), capture_output=True, text=True)
            if p.returncode: raise RuntimeError(f"--make-console {kind}: {p.returncode} {p.stderr[-600:]}")
        notes["consoles_made_s"] = round(time.time() - t0, 1)
        # the drives this PC has connected (the Workbench worker's storage list): folders that stand in for them; none yet. The console's
        # USB drive is a folder on another drive than the backup folders (the C: test folder), as a real one is
        pc_drives = os.path.join(rig.t, "pc-drives.json"); json.dump({"drives": []}, open(pc_drives, "w", encoding="utf-8"))
        stick, other = os.path.join(STICKS, "ccs-iwsb-stick-%d" % os.getpid()), os.path.join(STICKS, "ccs-iwsb-other-%d" % os.getpid())
        for d, files in ((stick, {"SAVES/kid-icarus.sav": b"\x01" * 8192, "hakchi/games/readme.txt": b"stand-in USB drive\n"}), (other, {"photos/a.txt": b"not the console's\n"})):
            for rel, data in files.items():
                p = os.path.join(d, *rel.split("/")); os.makedirs(os.path.dirname(p), exist_ok=True); open(p, "wb").write(data)
        rig.start_backend(extra_env={"CCS_WORKBENCH_EXE": wb, "CCS_TEST_ADMIT_EXE": os.path.abspath(a.engine_tests), "CCS_TEST_STORAGE_DRIVES": pc_drives}); rig.set_console(space=SPACE, hwid=HW_A.replace(" ", ""))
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
           and [g["key"] for g in drives[0]["segments"]] == ["drive_hakchi", "drive_other", "overhead", "free"] and (drives[0]["kind"], drives[0]["fs"], drives[0]["disk"]) == ("usb", "vfat", 1)
           and drives[1] == {"unreadable": True, "total": 31_000_000 * 1024, "kind": "usb", "disk": 2}, drives)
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
        ok("chart_drive_removed_while_the_review_waits_is_noticed", js("WZ.screen==='review'&&!WZ.task&&!WZ.bm") and js("WZ.st.r.builtin.total") == b["total"], js("JSON.stringify(WZ.st.r.drives)"))
        rig.set_console(space=SPACE)
        # ---- Install: the review is the confirmation. The click shows the Install step with its checks at once (no busy dialog, no second
        #      review); more clicks and Enter start nothing; a storage read still running is asked to stop and Install's own console read goes
        #      on at once; Cancel while a check runs goes back to the review (nothing asked for), which measures the storage again
        js("wzStRun(true); 1"); wait("!!WZ.st&&WZ.st.running", 10, "a new storage read")   # the chart measuring when Install is chosen
        c0, i0, k0 = count("/api/console/home/check"), count("/api/console/home/inspect"), count("/api/console/home/confirm")
        rig.rules([{"id": "chk", "method": "POST", "path": "/api/console/home/check", "hold": "chk", "times": 1}])
        tc = time.time(); at = rig.click("#wzNext")
        ck0 = json.loads(js(CHECKS)); shot("05-install-checks")
        ok("install_click_shows_the_install_step_with_its_checks_at_once", ck0["screen"] == "install" and ck0["list"] and ck0["step"] == "Step 5 of 5 — Install" and not ck0["busy"] and ck0["quiet"] == "Cancel" and ck0["prim"] == [], ck0)
        end = time.time() + 120
        while time.time() < end and count("/api/console/home/check") == c0: time.sleep(0.2)
        held = count("/api/console/home/check") == c0 + 1; ck1 = json.loads(js(CHECKS))
        for _ in range(3):
            for t in ("mouseMoved", "mousePressed", "mouseReleased"):
                rig.ed.call("Input.dispatchMouseEvent", {"type": t, "x": at["x"], "y": at["y"], "button": "left" if t != "mouseMoved" else "none", "clickCount": 1})
        rig.key("Enter"); rig.key("Enter"); time.sleep(1.0)
        ok("install_checks_ticked_in_order_with_the_time_so_far", held and ck1["done"] == ["The game files on this computer", "The console and what it has now"] and ck1["now"] == "The plan against the console"
           and ck1["since"].startswith("Time so far") and ck1["head"] == "Checking again before anything is written", (held, ck1))
        rq = [x for x in rig.requests() if x.get("t", 0) >= tc and x.get("method") == "POST"]
        can = next((x["t"] for x in rq if x["path"] == "/api/console/home/cancel"), None); ins = next((x["t"] for x in rq if x["path"] == "/api/console/home/inspect"), None)
        ok("busy_storage_read_asked_to_stop_and_install_goes_on_at_once", can is not None and ins is not None and 0 <= ins - can < 1.0 and js("WZ.st.stopped===true"), (can, ins))
        rig.click("#wzQuiet"); time.sleep(0.3); ck2 = json.loads(js(CHECKS))
        rig.release("chk"); wait("WZ.screen==='review'&&!WZ.task&&!WZ.bm", 240, "the review again"); wait(REVIEW, 600); rig.rules([])
        ok("busy_extra_clicks_and_enter_start_nothing", count("/api/console/home/check") == c0 + 2 and count("/api/console/home/inspect") == i0 + 1 and count("/api/console/home/confirm") == k0,
           (count("/api/console/home/check") - c0, count("/api/console/home/inspect") - i0, count("/api/console/home/confirm") - k0))
        ok("install_cancel_during_its_checks_returns_to_the_review", ck2["head"] == "Canceling…" and ck2["quiet"] == "Canceling… (off)" and count("/api/console/home/install") == 0 and count("/api/console/home/update") == 0, ck2)
        # the storage read Install's checks stopped is made again on the review (the chart and Back Up Console's choices stand on it)
        wait("!!WZ.st&&WZ.st.state==='ok'&&!WZ.st.running", 120, "the storage measured again")
        ok("review_again_measures_the_storage_again", js("!!$('wzStorage')&&!$('wzStAgain')"), js("WZ.st&&WZ.st.state"))
        # ---- backup: no verified backup (the Workbench engine's own Admission over the backups its settings name: none yet), and the
        #      folders saved in the Workbench's settings are gone (their parent is still there)
        retired = os.path.join(rig.t, "retired backups")
        rig.set_admit("engine"); rig.set_backup_folder(retired, os.path.join(retired, "Second Copy"))
        plan0, inputs0, label0 = js("WZ.rv.plan.hash"), js("wzInputs()"), js("WZ.target.label")
        nxt(); wait("WZ.screen==='backup'&&!WZ.bm&&!!$('wzBkDest')&&!!WZ.bkPlace", 240, "Back Up Console")
        wait("document.querySelectorAll('#wzMed [data-wzmed]').length===2", 120, "the console's USB drives as choices"); time.sleep(0.4); s = look(); shot("07a-backup-saved-folder-gone")
        mname = js("wzConName()")
        med = json.loads(js("JSON.stringify({rows:[...document.querySelectorAll('#wzMed label')].map(l=>l.innerText.replace(/\\s+/g,' ').trim()), checked:document.querySelectorAll('#wzMed [data-wzmed]:checked').length})"))
        ok("backup_review_button_reaches_back_up_console", s["prim"] == ["Start Backup (off)"] and s["back"] and not js("!!WZ.task||!!WZ.bt")
           and "Back up this console" in s["text"] and "A verified backup is required before installing. Your installation choices are saved." in s["text"]
           and "Step 5 of 6 — Back Up Console" in s["text"] and re.fullmatch(r"NES Classic \(\d+\)", mname or "") is not None and js("$('wzBkConsole').innerText").startswith(mname)
           and "Backup folder" in s["text"] and "Second backup copy" in s["text"] and "is not included" not in s["text"] and js("!$('wzBkFel')"), (mname, s["prim"], s["text"][:900]))
        ok("media_detected_drives_offered_each_with_its_size", "USB drives and SD cards on the console" in s["text"] and "This backup covers the console's built-in storage." in s["text"]
           and med["checked"] == 0 and len(med["rows"]) == 2 and med["rows"][0].startswith("USB drive 1 · ") and "GB" in med["rows"][0] and med["rows"][1].startswith("USB drive 2 · ")
           and "not readable on the console" in med["rows"][1] and "(also back it up on this computer)" in med["rows"][0], (med, s["text"][:900]))
        # a console without drives says nothing about storage that is not there; a storage read that did not answer says so, with Check Again
        rd = json.loads(js("(()=>{ const s=WZ.st, d=s.r.drives; s.r.drives=[]; const none=wzMedChoiceHtml(false); s.r.drives=d; WZ.st={state:'failed', label:s.label, msig:s.msig}; const unk=wzMedChoiceHtml(false); WZ.st=s; return JSON.stringify({none, unk}); })()"))
        ok("media_none_and_unknown_said", "No USB drive or SD card was found on the console." in rd["none"] and "not included" not in rd["none"] and "wzMedAgain" in rd["unk"]
           and "could not tell whether a USB drive or SD card is attached" in rd["unk"], rd)
        ok("backup_saved_folder_gone_named_and_never_made", retired in js("$('wzBkP-primary').innerText") and js("$('wzBkS-primary').innerText") == "This folder is unavailable. Choose another folder."
           and js("WZ.bkPlace.primary_state") == "saved-missing" and js("WZ.bkPlace.usable") is False and not os.path.exists(retired), s["text"][:900])
        rig.click("#wzBack"); wait(REVIEW, 600, "the review again")
        wait("!!WZ.bk&&WZ.bk.state==='needed'&&!$('wzNext').disabled", 120, "the backup status"); time.sleep(0.4); s = look(); bl = json.loads(js(BKLINE)); shot("07r-review-backup-needed")
        ok("review_backup_needed_compact_with_back_up_console", s["prim"] == ["Back Up Console"] and bl and "warn" in bl["cls"].split() and bl["btns"] == []
           and re.fullmatch(r"Backup\s+A verified backup is required before installation\.", bl["text"].strip()) is not None and "Step 4 of 6 — Review Changes" in s["text"]
           and retired not in s["text"] and "Second Copy" not in s["text"] and "choose a backup folder" not in s["text"].lower() and not js("!!$('wzBkDest')"), (s["prim"], bl, s["text"][:900]))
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
        nxt(); wait("WZ.screen==='backup'&&!WZ.bm&&!!$('wzBkDest')&&!!WZ.bkPlace&&WZ.bkPlace.primary_state==='saved-missing'&&WZ.bkPlace.primary.indexOf(%s)===0" % json.dumps(miss + ":\\"), 240, "Back Up Console"); time.sleep(0.4); s = look(); shot("07-backup-missing-destination")
        ok("review_back_up_console_opens_the_backup_step_itself", count("/api/console/home/check") == c1 and count("/api/console/home/confirm") == k1 and not js("!!WZ.task||!!WZ.bt"), (count("/api/console/home/check") - c1, count("/api/console/home/confirm") - k1))
        ok("backup_missing_destination_said", js("$('wzBkS-primary').innerText") == "This folder is unavailable. Choose another folder." and (miss + r":\CCS Console Backups") in js("$('wzBkP-primary').innerText")
           and js("$('wzBkS-archive').innerText") == "This folder is unavailable. Choose another folder." and s["prim"] == ["Start Backup (off)"], s["text"][:900])
        # ---- the two folders, each with its own Choose Folder (the app's folder dialog, answered as a person choosing would; null = canceled)
        chosen = os.path.join(rig.t, "chosen backups for the console in the family room"); copies = os.path.join(rig.t, "chosen second copies"); was_copy = os.path.join(rig.t, "second copies")
        js("window.__realFolder=window.__realFolder||CCSF.folder; 1")   # (the app's own folder dialog, kept for the picker checks)
        pick = lambda p: js("CCSF.folder=async o=>(%s); 1" % ("null" if p is None else json.dumps({"path": p})))
        pick(chosen); rig.click("#wzBkC-primary"); wait("!!WZ.bkPlace&&WZ.bkPlace.usable&&!WZ.bkPicking", 60, "the chosen folder"); time.sleep(0.4); s = look(); shot("08-backup-folder-chosen")
        ok("backup_choose_folder_makes_it_usable", js("WZ.bkPlace.primary") == chosen and os.path.isdir(chosen) and js("WZ.bkPlace.archive_state") == "saved-missing" and not os.path.exists(was_copy)
           and js("$('wzBkS-archive').innerText") == "This folder is unavailable. Choose another folder." and s["prim"] == ["Start Backup (off)"] and js("!!$('wzBkOne')&&!$('wzBkOne').checked")
           and js("WZ.screen==='backup'&&wzInputs()") == inputs0, s["text"][:900])
        pick(None); rig.click("#wzBkC-archive"); time.sleep(1.0)
        ok("backup_canceled_choice_keeps_the_current_one", js("WZ.bkPlace.archive") == was_copy and js("WZ.bkPlace.archive_state") == "saved-missing" and js("WZ.bkPlace.primary") == chosen and not os.path.exists(was_copy), js("JSON.stringify(WZ.bkPlace)"))
        pick(chosen); rig.click("#wzBkC-archive"); wait("!WZ.bkPicking&&!!(WZ.bkErr||{}).archive", 30, "the same folder refused"); time.sleep(0.3)
        ok("backup_one_folder_never_the_other", js("WZ.bkPlace.primary") == chosen and js("WZ.bkPlace.archive") == was_copy and js("!!$('wzBkE-archive')") and js("$('wzNext').disabled"), js("JSON.stringify([WZ.bkPlace, WZ.bkErr])"))
        rig.click("#wzBkOne"); wait("WZ.bkOne&&!$('wzNext').disabled", 10, "one copy for this backup"); s = look()
        ok("backup_one_copy_only_when_said", s["prim"] == ["Start Backup"] and "Continue with one copy for this backup" in s["text"] and "Your saved second-copy folder is not changed." in s["text"], s["text"][:900])
        rig.click("#wzBkOne"); wait("!WZ.bkOne&&$('wzNext').disabled", 10, "both copies again")
        pick(copies); rig.click("#wzBkC-archive"); wait("!!WZ.bkPlace&&WZ.bkPlace.archive_usable&&!WZ.bkPicking&&!$('wzNext').disabled", 60, "the second copy chosen"); time.sleep(0.4)
        saved = json.load(open(rig.env["CCS_WORKBENCH_SETTINGS"], encoding="utf-8"))
        ok("backup_both_folders_chosen_and_saved_for_later", saved.get("primary_folder") == chosen and saved.get("archive_folder") == copies and os.path.isdir(copies) and not js("!!$('wzBkOne')") and js("!WZ.bkOne")
           and not js("!!$('wzBkE-archive')"), saved)
        geo = json.loads(js("JSON.stringify((()=>{ const R=e=>{ const r=e.getBoundingClientRect(); return [Math.round(r.left),Math.round(r.right)]; }, b=$('hkBody'); return {dest:R($('wzBkDest')), rows:[...document.querySelectorAll('#wzBkDest .wzbkpick')].map(p=>({row:R(p), path:R(p.querySelector('.wzbkpath')), btn:R(p.querySelector('button'))})), hs:b.scrollWidth-b.clientWidth, vw:innerWidth}; })())"))
        ok("visual_desktop_destinations_contained", geo["hs"] <= 1 and len(geo["rows"]) == 2 and all(geo["dest"][0] - 1 <= r["path"][0] and r["path"][1] <= r["btn"][0] and r["btn"][1] <= geo["dest"][1] + 1 for r in geo["rows"]), geo)
        shot("08b-backup-both-folders"); notes["backup_destinations"] = geo
        # ---- the task: Start Backup runs the Workbench program headless for exactly this console (no window); a different console, a backup
        #      that fails and one canceled while it waits for recovery mode each say so, advance nothing and offer Try Again
        def task_end(what): wait("!!WZ.bt&&WZ.bt.final&&!WZ.bm", 900, what); time.sleep(0.4)
        def console_reads(): return sum(1 for r in rig.requests() if r.get("path") in READS)
        rig.set_backup_consoles(backup=con_b); r0 = console_reads()
        nxt(); wait("!!WZ.bt&&WZ.bt.state==='waiting'&&!WZ.bm", 120, "the console in recovery mode"); time.sleep(0.6); s = look(); shot("09-backup-waiting")
        cab = json.loads(js("JSON.stringify((()=>{ const c=$('wzBkCable'); if(!c) return null; const st=getComputedStyle(c); return {text:c.innerText, icon:!!c.querySelector('.wzcable-i'), bg:st.backgroundColor, border:st.borderLeftColor||st.borderColor, before:!!(c.compareDocumentPosition($('wzBkFel'))&Node.DOCUMENT_POSITION_FOLLOWING)}; })())"))
        ok("backup_waits_for_recovery_mode_with_the_steps", s["prim"] == ["Waiting for the Console (off)"] and js("$('wzQuiet')&&$('wzQuiet').textContent.trim()") == "Cancel"
           and all(x in s["text"] for x in ("Start the console in recovery mode", "Your console is connected and ready. To make a complete backup, Classic Cart Studio needs to start it temporarily in recovery mode.",
                                            "Switch the NES Classic off.", "Hold down its RESET button.", "Still holding RESET, switch POWER on.", "The TV stays dark.",
                                            "The backup software runs only in the console's memory and reads its built-in storage; nothing on the console is changed. When the backup is done, Restart Console returns it to its usual menu."))
           and js("!!$('wzBkLive')"), (s["prim"], s["text"][:1200]))
        ok("backup_cable_warning_amber_with_its_icon", cab and cab["icon"] and "Keep the USB cable connected. Unplugging it now interrupts the backup." in cab["text"] and cab["before"] and cab["bg"] not in ("rgba(0, 0, 0, 0)", "transparent"), cab)
        notes["cable_warning"] = cab
        rig.connection(FEL); task_end("the different console's end"); s = look(); shot("10-backup-wrong-console")
        ok("backup_wrong_console_said_and_nothing_advanced", "That was a different console, so the backup was stopped." in s["text"] and "Nothing was installed. Your choices and the review are kept." in s["text"]
           and s["prim"] == ["Try Again"] and not js("!!WZ.task") and js("WZ.screen") == "backup" and js("WZ.bt.result&&WZ.bt.result.state") == "wrong-console", (js("JSON.stringify(WZ.bt.result)"), s["text"][:600]))
        rig.set_backup_consoles(backup=os.path.join(rig.t, "consoles", "not there")); nxt(); task_end("the failed backup"); s = look(); shot("11-backup-failed")
        ok("backup_failed_said_and_nothing_advanced", "The backup did not finish" in s["text"] and "Backup verified" not in s["text"] and "Nothing was installed. Your choices and the review are kept." in s["text"]
           and s["prim"] == ["Try Again"] and not js("!!WZ.task") and js("WZ.bt.result==null||['complete','complete-one-copy'].indexOf(WZ.bt.result.state)<0"), (js("JSON.stringify([WZ.bt.state, WZ.bt.error, WZ.bt.result])"), s["text"][:600]))
        rig.set_backup_consoles(backup=con_a); rig.connection(OFF); nxt(); wait("!!WZ.bt&&WZ.bt.state==='waiting'&&!WZ.bm", 120, "waiting again"); time.sleep(0.8)
        rig.click("#wzQuiet"); task_end("the canceled backup"); s = look(); shot("12-backup-canceled")
        ok("backup_canceled_said_and_nothing_advanced", "The backup was canceled before it finished." in s["text"] and s["prim"] == ["Try Again"] and not js("!!WZ.task") and js("WZ.screen") == "backup"
           and js("$('hkpanel').classList.contains('open')"), s["text"][:600])
        ok("backup_failures_never_admit_the_change", not any(x.get("admission") and x.get("ok") for x in rig.requests()) and console_reads() == r0, (console_reads() - r0, [x for x in rig.requests() if x.get("admission")][-3:]))
        # ---- Try Again: this console's verified backup, with its progress (reading, saving, verifying), Cancel while it can be honored
        # (first, the progress while the console's backup software starts, as drawn for a start a minute ago: no total yet)
        pg = json.loads(js("(()=>{ const h=wzBkProgHtml({mode:'backup', progress:{phase:'connect', text:'Loading the RAM program at 0x43000000'}, runAt:Date.now()-65000}); const d=document.createElement('div'); d.innerHTML=h;"
                           " return JSON.stringify({ind:!!d.querySelector('#wzBkBar.pbar.ind'), amt:(d.querySelector('#wzBkAmt')||{}).textContent||'', since:(d.querySelector('[data-since]')||{}).textContent||'',"
                           " tech:(d.querySelector('#wzBkTech')||{}).textContent||'', cable:!!d.querySelector('#wzBkCable .wzcable-i'), size:!!d.querySelector('#wzBkSizeNote'), text:d.innerText}); })()"))
        ok("progress_starting_moving_bar_time_and_words", pg["ind"] and pg["amt"] == "Starting the backup software on your console… This can take more than a minute." and pg["since"] == "Time so far: 1:05"
           and "0x43000000" in pg["tech"] and "0x43000000" not in pg["amt"] and pg["cable"] and not pg["size"], pg)
        rig.connection(FEL); r0 = console_reads(); old_task = js("WZ.bt?WZ.bt.task:null"); nxt(); phases, cancel_seen, t0 = [], False, time.time()
        run_seen = {"cable": False, "since": False, "size": False, "amount": False}
        while time.time() - t0 < 900:
            st = json.loads(js("JSON.stringify(WZ.bt?{t:WZ.bt.task, s:WZ.bt.state, f:!!WZ.bt.final, p:(WZ.bt.progress||{}).phase||null, prog:!!$('wzBkProg'), c:!!$('wzQuiet')&&!$('wzQuiet').disabled&&$('wzQuiet').textContent.trim()==='Cancel',"
                               " cab:!!$('wzBkCable'), since:!!document.querySelector('#wzBkProg [data-since]'), size:!!$('wzBkSizeNote')&&$('wzBkSizeNote').innerText.indexOf(\"A backup can be larger than your console's storage\")>=0, amt:($('wzBkAmt')||{}).textContent||''}:null)"))
            if st and st["t"] == old_task: st = None   # (the canceled task until the new one has started)
            if st and st["p"] and (not phases or phases[-1] != st["p"]): phases.append(st["p"])
            if st and st["s"] == "running" and st["prog"]:
                cancel_seen = cancel_seen or st["c"]; run_seen["cable"] |= st["cab"]; run_seen["since"] |= st["since"]
                if "%" in st["amt"]: run_seen["amount"] = True; run_seen["size"] |= st["size"]
                if len(phases) == 1: shot("13-backup-running")
                if "%" in st["amt"] and st["size"] and not os.path.exists(os.path.join(a.shots or "", "13b-backup-size-note.png")): shot("13b-backup-size-note")
            if st and st["f"]: break
            time.sleep(0.2)
        task_end("the verified backup"); s = look(); shot("14-backup-verified"); r = json.loads(js("JSON.stringify(WZ.bt.result)"))
        notes["backup_phases"] = phases; notes["backup_running_seen"] = run_seen
        ok("backup_progress_reading_saving_verifying", "read" in phases and "verify" in phases and phases.index("read") < phases.index("verify") and cancel_seen, (phases, cancel_seen))
        ok("backup_progress_cable_time_and_size_note", run_seen["cable"] and run_seen["since"] and (run_seen["size"] or not run_seen["amount"]), run_seen)
        ok("backup_verified_size_note_beside_the_file_size", not js("!!$('wzBkFileSize')") or "A backup can be larger than your console's storage because it includes a full storage copy and separate parts for restoring and browsing." in js("$('wzBkFileSize').innerText"), js("$('wzBkFileSize')&&$('wzBkFileSize').innerText"))
        ok("backup_verified_with_its_location_and_second_copy", r.get("state") == "complete" and r.get("two_copies") is True and "Backup verified" in s["text"]
           and (r.get("primary") or "").startswith(chosen) and (r.get("archive") or "").startswith(copies) and os.path.isfile(r["primary"]) and os.path.isfile(r["archive"])
           and ("Saved in " + r["primary"]) in s["text"] and ("Second copy saved in " + r["archive"]) in s["text"] and s["prim"] == ["Restart Console"]
           and "Next, restart the console. Leave the USB cable connected." in s["text"] and not js("!!WZ.task"), (r, s["prim"], s["text"][:900]))
        procs = workbench_processes()
        ok("backup_ran_headless_with_no_workbench_window", len(procs) == 1 and "--backup-worker" in procs[0]["cmd"] and procs[0]["win"] == 0 and console_reads() == r0, (procs, console_reads() - r0))
        # ---- Restart Console: the worker restarts the console and ends; the same console back in normal mode is checked again and the same
        #      review is made again, now with the verified backup (the engine's Admission over the saved backups); Install reaches the confirmation
        js("window.__go=[]; if(!window.__wzGo0){ window.__wzGo0=wzGo; wzGo=function(){ window.__go.push(arguments[0]); return window.__wzGo0.apply(this, arguments); }; } 1")   # every move to another step
        nxt(); wait("!!WZ.bt&&!!WZ.bt.restart&&!WZ.bt.alive&&!WZ.bm&&!!WZ.bkRet&&WZ.bkRet.stage==='reconnecting'", 120, "the restart"); time.sleep(0.8); s = look(); rt = json.loads(js(RET)); shot("15-backup-restarting")
        ok("backup_restart_then_waits_for_normal_mode", "The console is restarting. Classic Cart Studio checks it again when its menu appears." in s["text"] and js("WZ.screen") == "backup"
           and s["prim"] == ["Check the Console Again"] and workbench_processes() == [], (s["prim"], s["text"][:600]))
        ok("return_stages_cable_and_time_so_far", rt["stage"] == "reconnecting" and rt["now"] == "Waiting for its usual menu" and rt["done"] == ["Restarting the console"] and rt["cable"] and rt["since"]
           and "Keep the USB cable connected. Leave it connected until the console is back on its usual menu." in rt["cableText"] and "interrupts" not in rt["cableText"]
           and "Looking for the console…" in s["text"] and "Time so far: " in s["text"] and rt["go"] == [], rt)
        js("window.__op=WZ.bkRet; 1"); i0, k0 = count("/api/console/home/inspect"), sum(1 for x in rig.requests() if x.get("path") == "/api/console/connection")
        nxt(); time.sleep(1.2)   # Check the Console Again while it waits for the menu: the same operation looks now
        k1 = sum(1 for x in rig.requests() if x.get("path") == "/api/console/connection")
        ok("return_check_again_is_the_same_operation", js("WZ.bkRet===window.__op&&WZ.bkRet.running") and k1 > k0 and count("/api/console/home/inspect") == i0 and js("window.__go.length") == 0, (k1 - k0, count("/api/console/home/inspect") - i0))
        # three checks of the console that fail (its read answers 503) are said, with Try Again; nothing advances
        rig.rules([{"id": "ins503", "method": "POST", "path": "/api/console/home/inspect", "status": 503, "json": {"ok": False, "error": "The console did not answer."}, "times": 3}])
        rig.connection(None); wait("!!WZ.bkRet&&WZ.bkRet.stage==='failed'&&!WZ.bkRet.running", 180, "three failed checks"); time.sleep(0.4); s = look(); rt = json.loads(js(RET)); shot("15b-return-failed")
        ok("return_failed_checks_said_with_try_again", rt["stage"] == "failed" and s["prim"] == ["Try Again"] and rt["fail"] and rt["fail"].startswith("The console could not be checked.")
           and "Make sure the console shows its usual menu and the USB cable is connected, then choose Try Again." in rt["fail"] and count("/api/console/home/inspect") == i0 + 3
           and rt["go"] == [] and js("WZ.screen") == "backup" and js("WZ.bkRet===window.__op"), (rt, s["prim"], count("/api/console/home/inspect") - i0))
        # Try Again: a new operation; its read of the console held across many poll ticks: the footer waits, a click and a second request
        # start nothing, then exactly one advance to the review
        rig.rules([{"id": "insheld", "method": "POST", "path": "/api/console/home/inspect", "hold": "ins", "times": 1}])
        c0 = count("/api/console/home/check"); nxt(); wait("!!WZ.bkRet&&WZ.bkRet!==window.__op&&WZ.bkRet.stage==='identifying'", 60, "the console identified again")
        end = time.time() + 30
        while count("/api/console/home/inspect") < i0 + 4 and time.time() < end: time.sleep(0.1)
        js("window.__op2=WZ.bkRet; 1"); time.sleep(3.0); s = look(); rt = json.loads(js(RET)); shot("15c-return-identifying"); ttl = js("$('hkTitle').textContent")
        same = js("wzBkRetStart(true)===window.__op2.p&&WZ.bkRet===window.__op2")
        rig.ed.call("Input.dispatchMouseEvent", {"type": "mousePressed", "x": rig.where("#wzNext")["x"], "y": rig.where("#wzNext")["y"], "button": "left", "clickCount": 1})
        rig.ed.call("Input.dispatchMouseEvent", {"type": "mouseReleased", "x": rig.where("#wzNext")["x"], "y": rig.where("#wzNext")["y"], "button": "left", "clickCount": 1}); time.sleep(1.0)
        ok("return_identifying_held_across_ticks_starts_nothing_more", rt["stage"] == "identifying" and rt["now"] == "Checking that it is the same console" and s["prim"] == ["Checking the Console… (off)"] and same
           and count("/api/console/home/inspect") == i0 + 4 and js("WZ.bkRet===window.__op2") and rt["go"] == [] and js("WZ.screen") == "backup", (rt, s["prim"], same, count("/api/console/home/inspect") - i0))
        ok("return_title_keeps_the_consoles_name", re.fullmatch(r"Install on NES Classic \(\d+\)", ttl or "") is not None, ttl)
        rig.release("ins"); wait(REVIEW, 600, "the review again"); time.sleep(0.6); s = look(); shot("16-review-after-backup")
        rig.rules([])
        ok("return_exactly_one_advance", js("JSON.stringify(window.__go)") == '["review"]' and count("/api/console/home/inspect") == i0 + 4 and count("/api/console/home/check") == c0 + 1 and js("WZ.bkRet===null"),
           (js("JSON.stringify(window.__go)"), count("/api/console/home/inspect") - i0, count("/api/console/home/check") - c0))
        ok("backup_returns_to_the_same_reviewed_plan", js("WZ.rv.plan.hash") == plan0 and js("wzInputs()") == inputs0 and js("WZ.target.label") == label0 and not js("!!WZ.task||!!WZ.bt")
           and "The backup is verified. The console was checked again; review the plan, then choose Install." in s["text"] and "Step 4 of 6 — Review Changes" in s["text"], (plan0, js("WZ.rv.plan.hash"), s["text"][:600]))
        wait("!!WZ.bk&&WZ.bk.state==='ok'&&!$('wzNext').disabled", 240, "the backup line"); time.sleep(0.3); s = look(); bl = json.loads(js(BKLINE)); shot("16b-review-backup-verified")
        ok("backup_review_shows_the_verified_backup", bl and "ok" in bl["cls"].split() and re.fullmatch(r"Backup\s+✓?\s*Backup verified \(.+\)\s*Create New Backup", bl["text"].strip()) is not None and bl["btns"] == ["Create New Backup"]
           and s["prim"] == ["Install on Console"] and chosen not in s["text"] and any(x.get("admission") and x.get("ok") for x in rig.requests()), (bl, s["prim"], s["text"][:900]))
        notes["review_backup_verified"] = bl
        # Create New Backup: with a verified backup, another one first (the earlier ones stay): the backup step itself, Step 5 of 6, with no
        # check, confirmation or backup verification of its own; Back returns to the same review, its backup still verified
        c2, k2, q2 = count("/api/console/home/check"), count("/api/console/home/confirm"), count("/api/console/home/backup-status")
        rig.click("#wzBkNew"); wait("WZ.screen==='backup'&&!WZ.bm&&!!$('wzBkDest')&&!!WZ.bkPlace", 120, "Create New Backup's backup step"); time.sleep(0.4); s = look(); shot("17-create-new-backup")
        ok("create_new_backup_opens_the_backup_step_with_six_steps", "Step 5 of 6 — Back Up Console" in s["text"] and s["prim"][0].startswith("Start Backup") and not js("!!WZ.task||!!WZ.bt")
           and count("/api/console/home/check") == c2 and count("/api/console/home/confirm") == k2 and count("/api/console/home/backup-status") == q2, (s["prim"], s["text"][:400]))
        rig.click("#wzBack"); wait("WZ.screen==='review'&&!!WZ.bk&&WZ.bk.state==='ok'&&!$('wzNext').disabled", 120, "the review again"); s = look()
        ok("create_new_backup_back_keeps_the_verified_review", s["prim"] == ["Install on Console"] and "Step 4 of 6 — Review Changes" in s["text"] and count("/api/console/home/install") == 0 and count("/api/console/home/update") == 0, (s["prim"], s["text"][:300]))
        # ---- a new wizard for a console with an eligible backup: five steps
        rig.click("#hkClose"); wait("!$('hkpanel').classList.contains('open')&&!window.dlgTop()", 30, "the wizard closed")
        rig.click("#hkBtn"); wait("$('hkpanel').classList.contains('open')&&WZ.screen==='collection'&&!!$('wzNext')&&!$('wzNext').disabled", 240, "the wizard again")
        nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading&&!$('wzNext').disabled", 120, "the console"); s2 = look()
        nxt(); wait("WZ.screen==='addons'&&!WZ.bm&&!$('wzNext').disabled", 60); nxt(); wait("WZ.screen==='startup'&&!WZ.bm", 60); nxt(); wait(REVIEW, 600, "the review")
        wait("!!WZ.bk&&WZ.bk.state==='ok'&&!$('wzNext').disabled", 240, "the backup line"); time.sleep(0.3); s = look(); shot("18-fresh-review-five-steps")
        ok("steps_fresh_wizard_with_an_eligible_backup_has_five", "Step 2 of 5 — Console" in s2["text"] and "Step 4 of 5 — Review Changes" in s["text"] and s["prim"] == ["Install on Console"] and js("!WZ.route6"), (s2["text"][:200], s["text"][:300]))
        # ---- Set Up This Console: a stock console (nothing on USB in normal mode): its first backup, then Prepare Console's plan, the
        #      explicit confirmation, the preparation and the restart, all in this window; then its options
        # ---- names: the Console step names the console; Rename Console (Escape cancels; a name saved, spaces made one); the name in the
        #      window's title, the review and Back Up Console, and in the suggested backup name; the technical identity in its details
        for back_to in ("startup", "addons", "console"): rig.click("#wzBack"); wait("WZ.screen==='%s'&&!WZ.bm" % back_to, 60)
        wait("!!WZ.target&&WZ.target.ok&&!WZ.reading&&!!$('wzConRename')", 120, "the console named"); s = look(); shot("25-console-named")
        nm0 = js("$('wzConTitle').innerText.trim()")
        ok("names_console_step_usual_name_and_identity_in_details", nm0 == mname and re.fullmatch(r"NES Classic \(\d+\)", nm0 or "") is not None and js("$('wzConLabel').textContent") == label0
           and js("!$('wzConTech').open") and label0 not in js("$('wzConTitle').innerText") and js("$('hkTitle').textContent").endswith(nm0), (nm0, js("$('hkTitle').textContent")))
        rig.click("#wzConRename"); wait("!!$('wzConName')&&document.activeElement===$('wzConName')", 10, "the name box"); type_text("Den"); rig.key("Escape"); time.sleep(0.4)
        ok("names_escape_cancels", js("!WZ.conEdit&&!$('wzConName')") and js("$('wzConTitle').innerText.trim()") == nm0 and js("$('hkpanel').classList.contains('open')") and js("document.activeElement===$('wzConRename')")
           and not any(e.get("name") for e in names_saved()), names_saved())
        rig.click("#wzConRename"); wait("!!$('wzConName')&&document.activeElement===$('wzConName')", 10, "the name box"); time.sleep(0.2); shot("26-console-rename")
        js("$('wzConName').select(); 1"); type_text("  Family   Room "); rig.key("Enter")
        wait("!WZ.conEdit&&$('wzConTitle').innerText.trim()==='Family Room (NES Classic)'", 30, "the name saved"); time.sleep(0.3); shot("27-console-renamed")
        saved_names = names_saved()
        ok("names_saved_in_the_workbench_settings_and_title", any(e.get("name") == "Family Room" for e in saved_names) and js("$('hkTitle').textContent").endswith("Family Room (NES Classic)")
           and js("$('wzConLabel').textContent") == label0 and js("WZ.target.label") == label0, (saved_names, js("$('hkTitle').textContent")))
        nxt(); wait("WZ.screen==='addons'&&!WZ.bm&&!$('wzNext').disabled", 60); nxt(); wait("WZ.screen==='startup'&&!WZ.bm", 60); nxt(); wait(REVIEW, 600, "the review")
        ok("names_on_the_review", js("$('hkTitle').textContent").endswith("Family Room (NES Classic)"), js("$('hkTitle').textContent"))
        # ---- media: a second backup (the admission refused now) with the console's USB drive 1 chosen; after the console's verified backup,
        #      the drive on this PC: only the matching drive can be chosen, its estimate, its verified backup, then back into the console; a
        #      DIFFERENT console is found on the way back and goes to Console
        rig.set_admit(False); js("wzBkStatus(true); 1"); wait("!!WZ.bk&&WZ.bk.state==='needed'&&!WZ.bm&&!$('wzNext').disabled", 120, "the backup needed again")
        nxt(); wait("WZ.screen==='backup'&&!WZ.bm&&!!$('wzBkDest')&&!!WZ.bkPlace&&WZ.bkPlace.usable&&!!$('wzBkName')&&$('wzBkName').value!==''", 240, "Back Up Console again")
        wait("document.querySelectorAll('#wzMed [data-wzmed]').length===2&&!!WZ.st&&WZ.st.state==='ok'&&!WZ.st.running", 120, "the console's USB drives as choices")
        bk2 = json.loads(js("JSON.stringify({con:$('wzBkConsole').innerText, name:$('wzBkName').value, title:$('hkTitle').textContent})"))
        ok("names_on_back_up_console_and_the_suggested_backup_name", bk2["con"].startswith("Family Room (NES Classic)") and bk2["name"].startswith("Family Room (NES Classic) Backup ")
           and bk2["title"].endswith("Family Room (NES Classic)"), bk2)
        rig.click('#wzMed [data-wzmed="d1"]'); wait("!!WZ.bkMedSel&&WZ.bkMedSel.has('d1')", 10); shot("28-backup-with-usb-drive")
        rig.set_backup_consoles(backup=con_a); rig.connection(FEL); nxt(); task_end("the second verified backup"); s = look(); shot("29-backup-verified-usb-next")
        ok("media_next_after_the_console_backup", js("WZ.bt.result.state") == "complete" and "Backup verified" in s["text"] and js("!!$('wzMedNext')") and "Next: the USB drive or SD card you chose" in s["text"]
           and "USB drive 1" in js("$('wzMedNext').innerText") and s["prim"] == ["Continue to USB or SD Backup"] and js("$('wzQuiet')&&$('wzQuiet').textContent.trim()") == "Skip", (s["prim"], s["text"][:900]))
        nxt(); wait("!!WZ.bkMed&&WZ.bkMed.stage==='move'&&!WZ.bt&&!WZ.bm", 30, "the drive to this PC"); s = look(); shot("30-usb-move")
        ok("media_move_the_drive_to_this_pc", js("!!$('wzMedMove')") and s["prim"] == ["Look for the Drive"] and js("$('wzQuiet').textContent.trim()") == "Skip" and not s["back"], (s["prim"], s["text"][:700]))
        rig.connection(OFF); fsb = js("WZ.bkMed.wanted[0].parts[0].fs_bytes")
        json.dump({"drives": [{"root": stick + "\\", "label": "NESUSB", "file_system": "FAT32", "total_bytes": fsb, "bus": "usb"},
                              {"root": other + "\\", "label": "Photos", "file_system": "NTFS", "total_bytes": 500_000_000_000, "bus": "usb"}]}, open(pc_drives, "w", encoding="utf-8"))
        nxt(); wait("WZ.bkMed.stage==='pick'&&!WZ.bkMed.listing&&!WZ.bkMed.checking&&!WZ.bm&&!!$('wzMedPick')", 180, "the drives on this PC"); time.sleep(0.4); s = look()
        pc = json.loads(js("JSON.stringify([...document.querySelectorAll('#wzMedPick .wzmedpc')].map(r=>({text:r.innerText.replace(/\\s+/g,' ').trim(), on:r.querySelector('[data-wzpc]').checked, off:r.querySelector('[data-wzpc]').disabled})))"))
        ok("media_nothing_chosen_for_the_person", len(pc) == 2 and not pc[0]["on"] and not pc[0]["off"] and "Same size and file system as the console's USB drive 1." in pc[0]["text"] and pc[1]["off"] and not pc[1]["on"]
           and "Does not match what the console showed." in pc[1]["text"] and js("WZ.bkMed.est===null") and js("$('wzNext').disabled"), (pc, s["prim"]))
        rig.click("#wzMedPick [data-wzpc]:not([disabled])"); wait("!!WZ.bkMed.est&&!WZ.bkMed.checking&&!WZ.bm", 180, "the estimate"); time.sleep(0.4); s = look(); shot("31-usb-pick")
        est = json.loads(js("JSON.stringify(WZ.bkMed.est)"))
        ok("media_the_chosen_drive_with_its_estimate", est.get("ok") and est["estimate"]["fits"] and s["prim"] == ["Start USB or SD Backup"] and js("Object.keys(WZ.bkMed.pick).length") == 1, (est, s["prim"]))
        nxt(); wait("WZ.bkMed.stage==='running'&&!!WZ.bt&&WZ.bt.mode==='media'&&WZ.bt.final&&!WZ.bm", 900, "the USB drive's backup"); time.sleep(0.4); s = look(); shot("32-usb-verified")
        mr = json.loads(js("JSON.stringify(WZ.bt.result)"))
        ok("media_backup_verified_on_this_pc", "USB or SD backup verified" in js("$('wzMedResult').innerText") and mr.get("state") == "complete" and (mr.get("primary") or "").startswith(chosen) and os.path.isfile(mr["primary"])
           and s["prim"] == ["Continue"] and os.path.isfile(os.path.join(stick, "SAVES", "kid-icarus.sav")), (mr, s["prim"], s["text"][:700]))
        nxt(); wait("WZ.bkMed.stage==='return'&&!WZ.bm", 30, "back into the console"); s = look(); shot("33-usb-return")
        ok("media_back_into_the_console", js("!!$('wzMedBack')") and s["prim"] == ["Look for the Console"] and "Put the drive back in the console" in s["text"], (s["prim"], s["text"][:600]))
        js("window.__go=[]; 1"); rig.set_console(hwid=HW_B.replace(" ", "")); rig.connection(None); nxt()
        wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 240, "another console found"); time.sleep(0.4); s = look(); shot("34-return-another-console")
        ok("return_another_console_goes_to_console", js("JSON.stringify(window.__go)") == '["console"]' and "A different console is connected now. The choices and the review start again from what this console has." in s["text"]
           and js("WZ.target.label") != label0 and not js("!!WZ.rv||!!WZ.bt||!!WZ.bkRet||!!WZ.bkMed"), (js("JSON.stringify(window.__go)"), s["text"][:500]))
        # ---- a new wizard with the reviewed console again: its name; Use the Usual Name gives it back
        rig.set_console(hwid=HW_A.replace(" ", "")); rig.set_admit("engine")
        rig.click("#hkClose"); wait("!$('hkpanel').classList.contains('open')&&!window.dlgTop()", 30, "the wizard closed")
        rig.click("#hkBtn"); wait("$('hkpanel').classList.contains('open')&&WZ.screen==='collection'&&!!$('wzNext')&&!$('wzNext').disabled", 240, "the wizard again")
        nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading&&!$('wzNext').disabled&&!!$('wzConRename')", 120, "the console")
        ok("names_kept_for_a_new_wizard", js("$('wzConTitle').innerText.trim()") == "Family Room (NES Classic)" and js("WZ.target.label") == label0, js("$('wzConTitle').innerText"))
        rig.click("#wzConRename"); wait("!!$('wzConNameReset')", 10); rig.click("#wzConNameReset"); wait("!WZ.conEdit&&$('wzConTitle').innerText.trim()===%s" % json.dumps(mname), 30, "the usual name")
        ok("names_usual_name_given_back", not any(e.get("name") for e in names_saved()) and js("$('hkTitle').textContent").endswith(mname), names_saved())
        rig.connection(OFF); wait("!WZ.target&&!!$('wzPaths')&&$('wzNext').disabled", 60, "a console that is not there"); s = look()
        ok("setup_instructions_on_the_console_step", "Step 2 of 5 — Console" in s["text"] and "First-time preparation" in s["text"] and js("$('wzNext').disabled"), s["text"][:400])
        rig.set_backup_consoles(backup=con_s, prepare=con_s); rig.set_usb_look("fel"); rig.connection(FEL); rig.click("#wzConAgain")
        wait("!!$('wzConNext')&&!$('wzNext').disabled&&$('wzNext').textContent.trim()==='Continue'", 60, "recovery mode detected"); nxt(); wait("WZ.screen==='setup'&&!WZ.bm&&!!$('wzBkDest')&&!!WZ.bkPlace&&!$('wzNext').disabled", 120, "Set Up This Console"); time.sleep(0.4)
        s = look(); shot("19-setup")
        ok("setup_starts_with_its_backup", "Set up this console" in s["text"] and "Step 2 of 5 — Console" in s["text"] and s["prim"] == ["Start Backup"] and js("WZ.bkPlace.primary") == chosen and js("WZ.bkPlace.archive") == copies, s["text"][:700])
        rig.connection(FEL); nxt(); task_end("the setup backup"); s = look(); shot("20-setup-backed-up")
        ok("setup_backup_verified_then_prepare_next", js("WZ.bt.result.state") == "complete" and "Backup verified" in s["text"] and js("!!$('wzPrepNext')") and s["prim"] == ["Continue to Prepare Console"], (js("JSON.stringify(WZ.bt.result)"), s["text"][:700]))
        before = tree_sig(con_s)
        nxt(); wait("!!WZ.bt&&WZ.bt.mode==='prepare'&&(WZ.bt.state==='plan'||WZ.bt.final)&&!WZ.bm", 900, "Prepare Console's plan"); time.sleep(0.4); s = look(); shot("21-setup-plan")
        ok("setup_plan_shown_and_nothing_written_before_the_confirmation", js("WZ.bt.state") == "plan" and "What Prepare Console changes" in s["text"] and len(s["prim"]) == 1 and not s["prim"][0].endswith("(off)") and tree_sig(con_s) == before, (s["prim"], s["text"][:800]))
        nxt(); wait("!!$('wzConfirm')", 30, "the confirmation"); s = look(); shot("22-setup-confirm")
        ok("setup_needs_its_own_confirmation", js("WZ.bt.state") == "plan" and tree_sig(con_s) == before and len(s["prim"]) == 1, (s["prim"], s["text"][:600]))
        nxt(); task_end("the preparation"); s = look(); shot("23-setup-prepared")
        ok("setup_prepared", js("WZ.bt.result&&WZ.bt.result.prepared===true") and "The console is prepared." in s["text"] and s["prim"] == ["Restart Console"] and tree_sig(con_s) != before, (js("JSON.stringify(WZ.bt.result)"), s["text"][:600]))
        rig.set_console(hwid=HW_S.replace(" ", "")); nxt(); wait("!!WZ.bt&&!!WZ.bt.restart&&!WZ.bt.alive&&!WZ.bm", 120, "the restart after preparing")
        rig.connection(None); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading&&!$('wzNext').disabled", 600, "the prepared console read"); time.sleep(0.4); s = look(); shot("24-setup-done")
        ok("setup_ends_on_the_console_step_ready_for_options", "The console is set up. Choose Next for its options." in s["text"] and not js("!!WZ.bt") and workbench_processes() == [], s["text"][:500])
        # ---- picker: the app's own folder dialog (as Choose Folder opens it): choosing and letting go of a row, the Folder field, New Folder
        pk = os.path.join(rig.t, "picker")
        for n in ("Alpha", "Beta"): os.makedirs(os.path.join(pk, n), exist_ok=True)
        fd = lambda: json.loads(js(FD))
        asked = lambda t: (t or "").rstrip("\\").lower() == ("Create folder in " + pk).rstrip("\\").lower()   # (the open folder as the app names it)
        js("window.__fdR=undefined; window.__realFolder({title:'Choose a Folder', purpose:'picker-test', newFolder:true, folder:%s}).then(r=>{ window.__fdR=r?r.path:'canceled'; }); 1" % json.dumps(pk))
        wait("!!$('ccsfd')&&document.querySelectorAll('#ccsfd .fd-row').length===2&&document.activeElement&&document.activeElement.classList.contains('fd-list')", 60, "the folder dialog")
        rig.click("#ccsfdR0"); time.sleep(0.3); f1 = fd()
        ctrl_click("#ccsfdR0"); time.sleep(0.3); f2 = fd()
        ok("picker_click_chooses_ctrl_click_lets_go", f1["rows"] == ["Alpha", "Beta"] and f1["sel"] == ["Alpha"] and f1["name"] == "Alpha" and f2["sel"] == [] and f2["name"] == "", (f1, f2))
        rig.click("#ccsfdR1"); time.sleep(0.3); f3 = fd()
        blank = json.loads(js("JSON.stringify((()=>{ const l=document.querySelector('#ccsfd .fd-list').getBoundingClientRect(), rs=[...document.querySelectorAll('#ccsfd .fd-row')], b=rs[rs.length-1].getBoundingClientRect();"
                              " const x=l.left+60, y=Math.min(l.bottom-8, b.bottom+24), t=document.elementFromPoint(x,y); return {x, y, list:!!t&&!!t.closest('.fd-list')&&!t.closest('.fd-row')}; })())"))
        mouse(blank["x"], blank["y"]); time.sleep(0.3); f4 = fd()
        ok("picker_blank_click_chooses_none", f3["sel"] == ["Beta"] and f3["name"] == "Beta" and blank["list"] and f4["sel"] == [] and f4["name"] == "", (f3, blank, f4))
        rig.key("ArrowUp"); time.sleep(0.2); f5 = fd(); ctrl_key(" ", "Space"); time.sleep(0.2); f6 = fd(); ctrl_key(" ", "Space"); time.sleep(0.2); f7 = fd()
        ok("picker_keyboard_ctrl_space_toggles", f5["sel"] == ["Alpha"] and f5["fx"] == "Alpha" and f6["sel"] == [] and f6["name"] == "" and f6["fx"] == "Alpha" and f7["sel"] == ["Alpha"] and f7["name"] == "Alpha", (f5, f6, f7))
        rig.click("#ccsfdN"); js("$('ccsfdN').select(); 1"); type_text("Beta"); time.sleep(0.3); f8 = fd()
        ok("picker_folder_field_chooses_the_row", f8["sel"] == ["Beta"] and f8["name"] == "Beta", f8)
        rig.click("#ccsfd [data-a='new']"); wait("!!$('ccsfdNew')&&document.activeElement===$('ccsfdNew')", 10, "New Folder's question"); time.sleep(0.3); f9 = fd(); shot("35-picker-new-folder")
        ok("picker_new_folder_asks_in_place_of_the_footer", f9["making"] and asked(f9["askLabel"]) and f9["input"] and f9["input"]["focus"] and f9["input"]["selected"]
           and f9["input"]["value"] == "New folder" and not f9["foot"] and not f9["acts"] and f9["inert"] and f9["sel"] == [] and f9["buttons"] == ["Create Folder", "Cancel"], f9)
        w = rig.where("#ccsfdR0"); mouse(w["x"], w["y"]); time.sleep(0.3); f10 = fd()
        ok("picker_new_folder_rest_waits", f10["making"] and f10["sel"] == [] and f10["input"] and asked(f10["askLabel"]), f10)
        rig.key("Escape"); time.sleep(0.3); f11 = fd()
        ok("picker_new_folder_escape_gives_the_choice_back", f11 and not f11["making"] and f11["sel"] == ["Beta"] and f11["name"] == "Beta" and f11["foot"] and f11["acts"] and not f11["inert"]
           and f11["input"] is None and not os.path.exists(os.path.join(pk, "New folder")) and js("window.__fdR===undefined"), f11)
        rig.click("#ccsfd [data-a='new']"); wait("!!$('ccsfdNew')&&document.activeElement===$('ccsfdNew')", 10, "New Folder's question again")
        js("$('ccsfdNew').select(); 1"); type_text("Gamma"); rig.key("Enter")
        wait("document.querySelectorAll('#ccsfd .fd-row').length===3&&!$('ccsfd').classList.contains('fd-making')", 30, "the new folder"); time.sleep(0.3); f12 = fd(); shot("36-picker-folder-made")
        ok("picker_enter_makes_the_folder_and_chooses_it", os.path.isdir(os.path.join(pk, "Gamma")) and f12["sel"] == ["Gamma"] and f12["name"] == "Gamma" and f12["foot"] and f12["acts"], f12)
        double_click("#ccsfdR0"); wait("$('ccsfd').querySelector('.fd-addr').value.endsWith('\\\\Alpha')", 30, "Alpha opened"); time.sleep(0.3)
        rig.key("Escape"); wait("window.__fdR!==undefined&&!$('ccsfd')", 10, "the folder dialog closed")
        ok("picker_double_click_opens_and_escape_cancels", js("window.__fdR") == "canceled" and js("$('hkpanel').classList.contains('open')"), js("window.__fdR"))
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
        for d in (stick, other):
            if d and os.path.basename(d).startswith("ccs-iwsb-"): shutil.rmtree(d, ignore_errors=True)
    fails = [k for k, v in res.items() if not v]
    print(f"RESULT: {'PASS' if res and not fails else 'FAIL'} ({sum(res.values())}/{len(res)})" + (f" failed: {fails}" if fails else ""))
    if a.out: json.dump({"result": res, "notes": notes}, open(a.out, "w", encoding="utf-8"), indent=1, ensure_ascii=False)
    sys.exit(0 if res and not fails else 1)


if __name__ == "__main__":
    main()
