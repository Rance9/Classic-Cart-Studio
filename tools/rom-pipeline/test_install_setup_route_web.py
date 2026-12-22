r"""Install on Console's Console step and Set Up This Console, in the built page as Classic Cart Studio for Windows shows it, against the
app's own Background Helper (temporary data only). The console in normal mode is the stand-in at the device boundary; the CCS Console
Workbench worker is the route backend's scenario stand-in (route_test_backend.py, CCS_TEST_WORKER_STANDIN): it answers the USB look and the
list of verified first backups, and plays scripted events for each preparation it is asked for. Nothing reads a console, a backup archive or
a kernel image; every step is a real click on a visible control.
  ways       no console answering: two lists of steps side by side, instructions only (Previously prepared console: connect it with its USB
             cable, switch POWER on, wait for it to be detected; First-time preparation: POWER off with the cable connected, hold RESET while
             switching POWER on, release after about 5 seconds), the same in look, with nothing in them to press or select; one Check Again
             outside them; the status only "Waiting for a console to respond." and neutral (never green), Next off
  unread     a device on the USB whose mode is not known: the same two lists, unchanged, the status neutral, Next off, no console read
  usb        a console seen in a USB start mode (here a program still in its memory), after the one Check Again: said as such with what
             Continue does, never green, never read as if it were on its menu (no console read sent); the USB looked at once for that
             appearance while the step watches the connection; the lists unchanged; the footer's one action is Continue
  stable     the Console step redrawn continuously (as its connection watch can): its controls stay the same elements; one click on Continue
             is one transition, and a second click at the same place moments later starts nothing on the next screen; Check Again is one
             read, never Practice
  names      an NES Classic read, then gone: its name does not stay in the title; a Super NES Classic read: its own name, never the NES's
  resume     a new wizard with the console in recovery mode: Continue (its one action) lists the verified first backup (its console's name, tag, date and copies); Continue to
             Prepare Console sends exactly that console (its key; its model from the list) to the worker; while it waits, the worker's
             own words for the USB with the time so far, the Super NES Classic's recovery-mode steps and its power note
  retry      a preparation refused because another console is connected: that said with the backup's console, nothing confirmed, Try
             Again; Try Again sends the same backup's console again and reaches the plan, which still needs its own confirmation; then
             the result, Restart Console and the console read again under its own name
  boundary   temporary folders only; no real console session
(an app opened again lists the same backups from the Workbench's library and the setup's own record: test_backup_task.py test_64)
    python test_install_setup_route_web.py --site <built site> [--src <source tree>] [--tmp DIR] [--out result.json] [--shots DIR]
Needs headless Edge and the private cdp_edge module on PYTHONPATH (as the other *_web.py tests)."""
from __future__ import annotations
import argparse, hashlib, json, os, re, sys, time
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
from install_route_harness import Rig   # noqa: E402
from test_install_route_web import LOOK   # noqa: E402

HW_N, HW_S = "0461aaaa881800001e6700006c118000", "0461cccc881800001e6700006c118000"
KN, KS = (hashlib.sha256(h.encode()).hexdigest() for h in (HW_N, HW_S))
CONSOLE_DEV = {"instance_id": "USB\\VID_1F3A&PID_EFE8\\SETUPROUTE1", "service": "WinUSB", "provider": "", "inf": "", "problem_code": 0}
def assess(state, usable, title):
    return {"schema": "ccs-connection-assessment/1", "state": state, "usable": usable, "repair": "None", "title": title, "detail": "", "person_steps": [],
            "ignored": [], "wait_and_recheck": False, "console": dict(CONSOLE_DEV) if state != "NotConnected" else {}}
OFF = assess("NotConnected", False, "No console is connected.")
# a console in a USB start mode, as the console worker's connection check reports it: "connected" and usable, the case that was shown green
USB_MODE = assess("FelReady", True, "The console is connected")
PLAN = {"digest": "d" * 64, "nonce": "e" * 32, "steps": ["files", "kernel"], "text": "Prepare Console installs hakchi on this console."}
SNES_SEEN = {"event": "console", "console_tag": KS[:8], "console_key": KS, "physical_model": "snes-classic-edition", "model": "Super NES Classic"}

def scenario():
    return {
        "usb-look": {"seen": "shell"},
        "setup-backups": {"backups": [{"id": "setup-snes-1", "key": KS, "tag": KS[:8], "model": "snes-classic-edition", "name": "Super NES Classic",
                                       "created_utc": "2026-12-21T15:04:00Z", "two_copies": True, "simulated": False}]},
        "prepare-plan": [
            # 1: another console in recovery mode: the engine refuses it before anything is read
            [{"send": {"event": "usb-wait", "mode": "none", "text": "Waiting for the console in recovery mode…"}}, {"hold": "p1"},
             {"send": {"event": "usb-wait", "mode": "fel", "text": "The console is in recovery mode."}},
             {"send": {"event": "console", "console_tag": KN[:8], "console_key": KN, "physical_model": "nes-classic-edition", "model": "NES Classic"}},
             {"send": {"event": "result", "operation": "prepare", "state": "wrong-console", "problem": "A different console is connected."}}],
            # 2: the backup's own console: the plan, its confirmation, the result
            [{"send": {"event": "usb-wait", "mode": "none", "text": "Waiting for the console in recovery mode…"}}, {"hold": "p2"},
             {"send": {"event": "usb-wait", "mode": "fel", "text": "The console is in recovery mode."}}, {"send": SNES_SEEN},
             {"send": {"event": "prep-plan", "plan": PLAN}}, {"wait": "prepare-confirm"},
             {"send": {"event": "progress", "phase": "prepare", "text": "Preparing"}},
             {"send": {"event": "result", "operation": "prepare", "state": "prepared", "console_key": KS}}]]}

# the two lists of steps: side by side, the same in look (each property compared), nothing in them to press or select, one Check Again outside
# and under them, and the status
WAYS = ("JSON.stringify((()=>{ const R=$('wzPathReady'), N=$('wzPathNew'), r=R.getBoundingClientRect(), n=N.getBoundingClientRect(), m=$('wzConStatus').querySelector('.msg');"
        " const cs=(e,ps)=>{ const c=getComputedStyle(e); return ps.map(p=>c.getPropertyValue(p)).join('|'); }, box=['border-top-color','border-top-width','background-color','border-radius','padding-top','font-size','color'], txt=['font-size','font-weight','color','text-align','line-height'];"
        " const look=e=>[cs(e,box), cs(e.querySelector('h4'),txt), [...e.querySelectorAll('li')].map(x=>cs(x,txt)).join(';'), e.className].join('#');"
        " const a=[...$('wzC').querySelectorAll('#wzConAgain')], ab=a.length?a[0].getBoundingClientRect():null;"
        " return {side:Math.abs(r.top-n.top)<4&&r.right<=n.left&&Math.abs(r.width-n.width)<2, same_look:look(R)===look(N), inert:$('wzPaths').querySelectorAll('button,a,input,select,textarea,label,summary,[role],[tabindex],[aria-selected],[aria-pressed],[aria-checked],[aria-current]').length,"
        " steps:[R.querySelectorAll('ol li').length, N.querySelectorAll('ol li').length], ready:R.innerText, fresh:N.innerText, paths:$('wzPaths').innerText, html:$('wzPaths').outerHTML,"
        " again:a.length, again_below:!!ab&&!$('wzPaths').contains(a[0])&&ab.top>=Math.max(r.bottom,n.bottom), green:!!$('wzC').querySelector('.msg.ok,.ok'), status:m?m.className:''}; })())")

# a click as a person makes it, at a control's centre now (the control may be redrawn meanwhile)
def press(rig, x, y):
    for t in ("mouseMoved", "mousePressed", "mouseReleased"):
        rig.ed.call("Input.dispatchMouseEvent", {"type": t, "x": x, "y": y, "button": "left" if t != "mouseMoved" else "none", "clickCount": 1})

def named(name: str, text: str) -> bool:
    """the name shown as itself (NES Classic (1) is not shown by SNES Classic (1))"""
    return re.search(r"(?<![A-Za-z])" + re.escape(name), text) is not None

def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--src", default=os.path.dirname(os.path.dirname(HERE))); ap.add_argument("--site", required=True)
    ap.add_argument("--tmp", default=None); ap.add_argument("--out"); ap.add_argument("--shots"); a = ap.parse_args()
    res = {}; notes = {}
    def ok(k, c, d=None):
        res[k] = bool(c); print(f"{k}={'PASS' if c else 'FAIL'}" + ("" if c else f" ({str(d)[:700]})"), flush=True)
    rig = Rig(a.src, a.site, a.tmp or os.path.join(os.path.dirname(os.path.abspath(a.site)), "tmp"), name="setup")
    look = lambda: json.loads(rig.ed.js(LOOK))
    js = lambda x: rig.ed.js(x)
    def shot(n):
        if a.shots: rig.shot(os.path.join(a.shots, n + ".png"))
    def wait(expr, t=120, what=None): return rig.wait(expr, t, what)
    def nxt(): rig.click("#wzNext")
    def count(path): return sum(1 for r in rig.requests() if r.get("path") == path)
    scen = os.path.join(rig.t, "worker-scenario.json")
    def worker_log():
        try: return [json.loads(x) for x in open(scen + ".log", encoding="utf-8") if x.strip()]
        except OSError: return []
    def set_look(seen):
        sc = scenario(); sc["usb-look"] = {"seen": seen}; tmp = scen + ".tmp"; json.dump(sc, open(tmp, "w", encoding="utf-8")); os.replace(tmp, scen)
    STEADY = "sel.size>=2&&!rdyS().busy&&rdyS().st.size>=2&&[...rdyS().st.values()].every(v=>v==='ready')&&(!CS.starter||CS.starter.state==='done')"
    POSTS = "window.__hk=window.__hk||hkPost; window.__posts=[]; hkPost=(p,b)=>{ window.__posts.push([p,b||{}]); return window.__hk(p,b); }; 1"
    try:
        json.dump(scenario(), open(scen, "w", encoding="utf-8"))
        rig.start_backend(extra_env={"CCS_WORKBENCH_EXE": sys.executable, "CCS_TEST_WORKER_STANDIN": scen, "CCS_TEST_BACKUP_CONSOLE": ""})
        rig.set_console(hwid=HW_N); ed = rig.start_page(); rig.wait(STEADY, 240, "the Included Games and their first game-file check")
        for _ in range(2): time.sleep(1.5); rig.wait(STEADY, 120, "the open collection settled")
        rig.click("#hkBtn"); wait("$('hkpanel').classList.contains('open')&&WZ.screen==='collection'&&!!$('wzNext')&&!$('wzNext').disabled", 240, "the files checked")
        js(POSTS)
        # ---- names: the NES Classic read under its own name
        nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading&&!$('wzNext').disabled", 120, "the NES Classic read")
        nes_title = js("$('hkTitle').textContent"); shot("01-nes-read")
        ok("names_nes_read_under_its_name", re.fullmatch(r"Install on NES Classic \(\d+\)", nes_title) is not None and not js("!!$('wzPaths')") and look()["prim"] == ["Next: Options"], (nes_title, look()["prim"]))
        nes_name = nes_title[len("Install on "):]
        # ---- ways: the console gone: two ways on, the status neutral, Next off, no name kept
        rig.connection(OFF); wait("!WZ.target&&!!$('wzPaths')&&!WZ.idBusy", 60, "the console gone"); time.sleep(0.6); s = look(); shot("02-two-ways")
        st = json.loads(js(WAYS))
        ok("ways_two_equal_instruction_lists", st["side"] and st["same_look"] and st["inert"] == 0 and st["steps"] == [3, 3] and "Previously prepared console" in st["ready"] and "USB switch" not in st["paths"]
           and "First-time preparation" in st["fresh"] and "Hold RESET and switch POWER on" in st["fresh"] and "about 5 seconds" in st["fresh"] and "USB cable" in st["fresh"]
           and "Set Up This Console" not in st["paths"], st)
        ok("ways_one_check_again_outside_status_neutral_next_off", st["again"] == 1 and st["again_below"] and not st["green"] and "warn" not in st["status"] and s["prim"] == ["Next: Options (off)"]
           and "Waiting for a console to respond." in js("$('wzConStatus').innerText") and s["fwdInContent"] == [], (st, s["prim"], s["fwdInContent"]))
        paths0 = st["html"]
        ok("names_none_kept_once_gone", js("$('hkTitle').textContent") == "Install on Console" and not named(nes_name, s["text"]), (js("$('hkTitle').textContent"), s["text"][:300]))
        # ---- unread: a device on the USB whose mode is not known: the same lists, nothing read, Next off
        i0 = count("/api/console/home/inspect"); u0 = len([x for x in worker_log() if x.get("usb-look")])
        set_look("other"); rig.connection(USB_MODE)
        wait(f"!!WZ.usb&&!WZ.usb.asking&&WZ.usb.seen==='other'&&!WZ.idBusy", 60, "the USB looked at"); time.sleep(0.6); s = look(); shot("03-usb-unknown")
        st = json.loads(js(WAYS))
        ok("unread_same_lists_status_neutral_next_off", st["html"] == paths0 and not js("!!$('wzConUsb')") and not st["green"] and s["prim"] == ["Next: Options (off)"]
           and count("/api/console/home/inspect") == i0 and not js("!!WZ.target"), (st["html"] == paths0, s["prim"], st["status"]))
        # ---- usb: a console program still in a console's memory, seen on the USB after the one Check Again: said as such, never green, never read
        u1 = len([x for x in worker_log() if x.get("usb-look")]); set_look("shell"); rig.click("#wzConAgain")
        wait("!!$('wzConUsb')&&!!$('wzConNext')&&!WZ.idBusy", 60, "the USB start mode said"); time.sleep(11.5); s = look(); shot("04-usb-program-running")
        u = json.loads(js("JSON.stringify({usb:$('wzConUsb').innerText, cls:$('wzConUsb').className, next:$('wzConNext').innerText, green:!!$('wzC').querySelector('.msg.ok,.ok'), paths:$('wzPaths').outerHTML})"))
        looks = len([x for x in worker_log() if x.get("usb-look")]) - u1
        ok("usb_program_in_memory_said_never_green", "still running in the console's memory" in u["usb"] and "unplug its USB cable" in u["usb"] and "choose Continue" in u["next"] and "ends that program safely first" in u["next"]
           and not u["green"] and u["paths"] == paths0 and s["prim"] == ["Continue"], (u, s["prim"]))
        ok("usb_never_read_as_if_on_its_menu", count("/api/console/home/inspect") == i0 and not js("!!WZ.target"), count("/api/console/home/inspect") - i0)
        ok("usb_looked_at_once_for_this_appearance", looks == 1 and u1 - u0 == 1, (looks, u1 - u0))
        # ---- stable: the step redrawn continuously; one click on Continue is one transition; a second click starts nothing
        js("window.__redraw=setInterval(()=>{ if(WZ.screen==='console') wzDraw(true); }, 40); 1")
        same = js("(()=>{ const a=$('wzNext'), b=$('wzConAgain'), l=$('wzPaths'); return new Promise(r=>setTimeout(()=>r(a===$('wzNext')&&a.isConnected&&b===$('wzConAgain')&&b.isConnected&&l===$('wzPaths')), 400)); })()")
        ok("stable_controls_stay_the_same_elements_while_redrawn", same is True, same)
        js("window.__posts.length=0; 1"); w = rig.where("#wzNext"); press(rig, w["x"], w["y"]); time.sleep(0.12); press(rig, w["x"], w["y"])
        wait("WZ.screen==='setup'&&!!WZ.setupList&&WZ.setupList.state==='ok'&&!!WZ.bkPlace", 60, "Continue"); time.sleep(1.2)
        posts = json.loads(js("JSON.stringify(window.__posts.map(p=>p[0]))"))
        ok("stable_one_click_one_transition", js("WZ.screen") == "setup" and js("WZ.on&&$('hkpanel').classList.contains('open')") and not js("!!WZ.bt") and "/api/console/home/backup-start" not in posts and js("WZ.mode") == "real", (js("WZ.screen"), posts))
        js("clearInterval(window.__redraw); 1")
        # ---- resume: the verified first backup listed, with its console, date and copies
        s = look(); shot("04-setup-resume")
        row = js("(document.querySelector('#wzSetupResume .wzresume')||{}).innerText||''")
        ok("resume_lists_the_verified_first_backup", "Continue with a verified first backup" in s["text"] and "Super NES Classic · console %s · " % KS[:8] in row and "two copies" in row and "2026" in row
           and "Or make a new first backup" in s["text"] and s["prim"] == ["Start Backup (off)"] and s["fwdInContent"] == [], (row, s["prim"], s["text"][:600]))
        # ---- the step redrawn continuously again, Check Again on an identified console: one read, never Practice (back on the Console step)
        rig.click("#wzBack"); wait("WZ.screen==='console'", 30); rig.connection(None); rig.set_console(hwid=HW_N)
        wait("!!WZ.target&&WZ.target.ok&&!WZ.reading&&!WZ.idBusy&&!!$('wzConAgain')", 120, "the NES Classic read again")
        js("window.__redraw=setInterval(()=>{ if(WZ.screen==='console') wzDraw(true); }, 40); 1"); i1 = count("/api/console/home/inspect")
        rig.click("#wzConAgain"); time.sleep(0.15); wait("!WZ.idBusy&&!WZ.reading&&!!WZ.target&&WZ.target.ok", 120, "Check Again's read")
        ok("stable_check_again_one_read_never_practice", js("WZ.mode") == "real" and js("WZ.screen") == "console" and count("/api/console/home/inspect") - i1 == 1, (js("WZ.mode"), js("WZ.screen"), count("/api/console/home/inspect") - i1))
        js("clearInterval(window.__redraw); 1")
        # ---- names: a Super NES Classic now: its own name, never the NES's
        rig.set_console(system="snes-usa", board="dp-shvc", region="USA", hwid=HW_S); time.sleep(0.7); rig.click("#wzConAgain")   # (a later press, not the same activation)
        wait("!!WZ.target&&WZ.target.ok&&!WZ.reading&&!WZ.idBusy&&WZ.target.label.indexOf('snes')>=0", 120, "the Super NES Classic"); time.sleep(0.4); s = look(); shot("05-snes-read")
        snes_title = js("$('hkTitle').textContent")
        ok("names_snes_its_own_name_never_the_nes", re.fullmatch(r"Install on SNES Classic \(\d+\)", snes_title) is not None and not named(nes_name, s["text"]) and not named(nes_name, snes_title), (snes_title, s["text"][:400]))
        snes_name = snes_title[len("Install on "):]
        # ---- resume in a new wizard: the console in recovery mode: Continue, then Continue with the listed backup
        set_look("fel"); rig.connection(USB_MODE); rig.click("#hkClose"); wait("!$('hkpanel').classList.contains('open')&&!window.dlgTop()", 30, "the wizard closed")
        rig.click("#hkBtn"); wait("$('hkpanel').classList.contains('open')&&WZ.screen==='collection'&&!!$('wzNext')&&!$('wzNext').disabled", 240, "the wizard again"); js(POSTS)
        nxt(); wait("WZ.screen==='console'&&!!$('wzConUsb')&&!!$('wzConNext')&&!WZ.idBusy&&!$('wzNext').disabled", 60, "the Console step with a console in recovery mode")
        s = look(); shot("05-recovery-mode"); rec = json.loads(js("JSON.stringify({usb:$('wzConUsb').innerText, paths:$('wzPaths').outerHTML, green:!!$('wzC').querySelector('.msg.ok,.ok')})"))
        ok("names_new_wizard_without_a_console_names_none", js("$('hkTitle').textContent") == "Install on Console", js("$('hkTitle').textContent"))
        ok("resume_recovery_mode_continue_is_the_one_action", "in recovery mode" in rec["usb"] and "Continue sets it up" in rec["usb"] and rec["paths"] == paths0 and not rec["green"]
           and s["prim"] == ["Continue"] and s["fwdInContent"] == [] and js("WZ.mode") == "real", (rec["usb"], s["prim"], s["fwdInContent"]))
        nxt(); wait("WZ.screen==='setup'&&!!WZ.setupList&&WZ.setupList.state==='ok'&&!!document.querySelector('#wzSetupResume [data-wzresume]')", 60, "the list again")
        rig.click("#wzSetupResume [data-wzresume='0']")   # (the console on USB in recovery mode: the PC waits for one before the worker starts)
        wait("!!WZ.bt&&WZ.bt.mode==='prepare'&&WZ.bt.state==='waiting'&&!!WZ.bt.usb&&!!$('wzBkLive')", 120, "the preparation waiting"); time.sleep(1.6); s = look(); shot("06-prepare-waiting")
        body = json.loads(js("JSON.stringify((window.__posts.find(p=>p[0]==='/api/console/home/backup-start')||[])[1]||null)"))
        req = next((x["got"] for x in worker_log() if isinstance(x.get("got"), dict) and x["got"].get("cmd") == "prepare-plan"), {})
        ok("resume_sends_exactly_that_console", body and body.get("mode") == "prepare" and body.get("key") == KS and req.get("expect_console") == KS and req.get("expect_model") == "snes-classic-edition"
           and req.get("console") == "real", (body, req))
        wt = json.loads(js("JSON.stringify({live:$('wzBkLive').innerText, fel:($('wzBkFel')||{}).innerText||'', power:($('wzBkSnesPower')||{}).innerText||'', since:!!$('wzBkLive').querySelector('[data-since]')})"))
        ok("resume_waiting_shows_the_workers_words_steps_and_power_note", "Waiting for the console in recovery mode" in wt["live"] and wt["since"] and "Switch the Super NES Classic off." in wt["fel"]
           and "can keep running after POWER is switched off" in wt["power"] and not named(nes_name, s["text"]) and not named(snes_name, s["text"]), wt)
        # ---- retry: another console in recovery mode: refused before anything is read; Try Again with the same backup's console
        open(scen + ".release-p1", "w").write("1")
        wait("!!WZ.bt&&WZ.bt.final&&!WZ.bm", 120, "the refusal"); time.sleep(0.5); s = look(); shot("07-prepare-wrong-console")
        ok("retry_refusal_names_the_backups_console", "A different console is connected than the console in this first backup (console %s)" % KS[:8] in s["text"]
           and s["prim"] == ["Try Again"] and not js("!!WZ.bt.confirmed") and not any(isinstance(x.get("got"), dict) and x["got"].get("cmd") == "prepare-confirm" for x in worker_log()), (s["prim"], s["text"][:500]))
        js("window.__posts.length=0; 1"); nxt()
        wait("!!WZ.bt&&WZ.bt.mode==='prepare'&&WZ.bt.state==='waiting'&&!WZ.bt.final", 120, "the second preparation waiting")
        body2 = json.loads(js("JSON.stringify((window.__posts.find(p=>p[0]==='/api/console/home/backup-start')||[])[1]||null)"))
        t_end = time.time() + 30
        while time.time() < t_end and sum(1 for x in worker_log() if isinstance(x.get("got"), dict) and x["got"].get("cmd") == "prepare-plan") < 2: time.sleep(0.2)
        reqs = [x["got"] for x in worker_log() if isinstance(x.get("got"), dict) and x["got"].get("cmd") == "prepare-plan"]
        ok("retry_sends_the_same_backups_console", body2 and body2.get("key") == KS and len(reqs) == 2 and all(r.get("expect_console") == KS and r.get("expect_model") == "snes-classic-edition" for r in reqs), (body2, reqs))
        open(scen + ".release-p2", "w").write("1")
        wait("!!WZ.bt&&WZ.bt.state==='plan'&&!WZ.bm", 120, "the plan"); time.sleep(0.4); s = look(); shot("08-prepare-plan")
        ok("retry_plan_needs_its_own_confirmation", "What Prepare Console changes" in s["text"] and s["prim"] == ["Prepare Console"] and not any(isinstance(x.get("got"), dict) and x["got"].get("cmd") == "prepare-confirm" for x in worker_log()), (s["prim"], s["text"][:500]))
        nxt(); wait("!!$('wzConfirm')", 30, "the confirmation"); s = look(); ok("retry_confirmation_asked", s["prim"] == ["Confirm Prepare Console"], s["prim"])
        # (pressed later: a second click within half a second is the same activation, never a confirmation)
        time.sleep(0.7); nxt(); wait("!!WZ.bt&&WZ.bt.final&&!WZ.bm", 120, "the preparation's result"); time.sleep(0.4); s = look(); shot("09-prepared")
        conf = [x["got"] for x in worker_log() if isinstance(x.get("got"), dict) and x["got"].get("cmd") == "prepare-confirm"]
        ok("retry_prepared_with_the_plans_confirmation", "The console is prepared." in s["text"] and s["prim"] == ["Restart Console"] and len(conf) == 1 and conf[0].get("digest") == PLAN["digest"]
           and conf[0].get("nonce") == PLAN["nonce"], (s["prim"], conf, s["text"][:400]))
        # ---- the restart: the console read again under its own name
        rig.set_console(system="snes-usa", board="dp-shvc", region="USA", hwid=HW_S); time.sleep(0.7); nxt(); wait("!!WZ.bt&&!!WZ.bt.restart&&!WZ.bt.alive&&!WZ.bm", 120, "the restart")
        rig.connection(None); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading&&!$('wzNext').disabled", 300, "the prepared console read"); time.sleep(0.4); s = look(); shot("10-set-up")
        ok("retry_restart_reads_the_console_under_its_own_name", js("$('hkTitle').textContent") == "Install on " + snes_name and not named(nes_name, s["text"]) and "The console is set up." in s["text"], (js("$('hkTitle').textContent"), s["text"][:400]))
        # ---- the boundary
        bd = rig.boundary()
        ok("boundary_temporary_data_only", bd["data_in_temp"] and bd["env_in_temp"] and bd["site"], bd)
        ok("boundary_no_real_console_session", not bd["guard_log"], bd["guard_log"])
        ok("no_page_errors", not ed.exceptions, ed.exceptions[:3])
    except SystemExit: pass
    except Exception as e:   # a step that did not come: what the screen showed then, never a pass
        try:
            shot("stopped"); s = look(); print("stopped at:", json.dumps({k: s[k] for k in ("mode", "screen", "title", "prim", "text", "dialog")})[:1800], flush=True)
            print("last requests:", json.dumps([(r.get("method"), r.get("path")) for r in rig.requests()[-12:]]), flush=True); print("exceptions:", rig.ed.exceptions[:3])
            print("worker log:", json.dumps(worker_log()[-8:])[:1500], flush=True)
        except Exception: pass
        ok("route_completed", False, e)
    finally:
        rig.close(keep=bool(os.environ.get("CCS_ROUTE_KEEP")))
    n = sum(res.values()); print(f"RESULT: {'PASS' if n == len(res) else 'FAIL'} ({n}/{len(res)})")
    if notes: print("notes:", json.dumps(notes))
    if a.out: json.dump({"checks": res, "notes": notes}, open(a.out, "w"), indent=1)
    sys.exit(0 if n == len(res) else 1)

if __name__ == "__main__": main()
