r"""Install on Console through the person's own route, in the built page as Classic Cart Studio for Windows shows it, against the app's own
Background Helper (temporary data only; the console is the stand-in at the device boundary, see install_route_harness.py). Every step is a
real click on (or a key pressed at) a visible control; delays, lost answers and console faults are made at the helper's HTTP boundary and at
the stand-in console (route_test_backend.py); the page's controller, its requests and the answers are the app's own.
  screens    every stable screen has exactly one footer and exactly one primary action, in that footer; no forward or install control in
             the content; Back only where there is a previous screen; nothing past the window's edges
  route      Collection -> Console -> Options (add-ons, startup) -> Review; the add-ons screen's one forward action leads to the startup
             screen (no way past it); Back through every screen keeps every choice; Forward again shows them in the review
  keys       Tab moves through the screen's controls, then Back, Cancel and the primary action; Enter on it takes the same transition
  help       Help with this step opens a dialog with a heading (focus on it), Escape closes it and focus returns; an outside click closes it
  options    Options part 1 in order (CCS HOME with its starting theme and music, then the games in Original Menu), no author line; the
             Starting theme picker shows each of the four themes with its own picture inside the opened list; Escape and Tab close it
             without a change, the keyboard (arrows, Home, Enter) and the mouse choose; the chosen theme is in the package the review
             was made from and on the review (applied once), Back and Forward keep it; on the next update the picker starts at Keep
             current theme and the package asks for no theme; Practice keeps its own theme choice
  service    Back while one of the app's status checks is still running keeps the steps (no "needs the latest" advice); close and reopen
             while it runs checks the files and opens; the late answer changes nothing; a lost game-file answer is asked again
  files      a missing file, and changed bytes at the same path, size and time, are named on the Collection screen and stop it; put back,
             Check Again lets it go on
  install    review (the confirmation) -> Install: its checks shown at once -> written, read back and verified by itself -> result with Task
             Details
  shutdown   the console's own Auto-Shutdown: Off proposed the first time (the person's choice either way), the review names only the
             planned setting, set with the installation, kept as it is afterwards
  changed    the console swapped, a game file changed, or the console's own Auto-Shutdown changed, between the review and its Install
             click: back to that screen (the review again for Auto-Shutdown), nothing asked for or written
  backup     no verified backup: the review's one button is Back Up Console, in the flow, before any change; Back returns to the review;
             with a verified one, Create New Backup in its row opens the same step (six steps) and asks for nothing; a backup that ends
             verified: Restart Console, the console found and identified again, then Step 6 with the reviewed plan's one button (nothing
             written or confirmed meanwhile); Back shows the review
  reading    the console read while it is under way: "Connected — checking your console", what it does now and the time so far; the
             footer's button says Checking Console… and waits
  menu       the console's menu not on the TV when the change is chosen: a game open is said while it is checked, then refused with
             nothing written and the game never ended; Try Again keeps the plan and its backup and checks everything again; a menu still
             starting is waited for; one confirmation each time
  cancel     Cancel while the installation runs (before it takes effect): the engine's own outcome
  interrupt  the connection lost while writing: the engine's outcome and Console Tools' recovery (review, confirm, recover)
  readback   a file damaged on its way: the engine's outcome, never a success
  tools      verify, copy the saves, removal (review, confirm), task history, each from Console Tools; Back returns to where it was opened
  models     the Super NES Classic through the same flow (its title, the review's 21 built-in games); a console change is said
  view       View Connected Console from My Collections: the console's setup, storage and games (each once, in groups, searchable),
             no plan, confirmation or write; Refresh reads another console as itself; it fits a narrow window
  practice   every example situation and practice run, separate from the real flow: no real confirmation, write or result, and nothing of
             it carries into the real review
  late       a real console read still on its way when Practice is entered: it finishes in the app and changes nothing (the same clicks
             with the answers on time give the example's own add-ons); an example's check still on its way: the busy dialog covers the
             example choices (no other example meanwhile, clicks and keys start nothing) and its answer leads on to that example's
             options; the wizard closed meanwhile: the real choices are restored and the late answer changes nothing; no write or
             confirmation is asked for
  watch      after the console was identified the Console screen notices, with no Check Again: the console gone (said, Next waits,
             the choices stay), the same console back (identified freshly), another device (that console identified), NES and SNES;
             a review and its confirmation do not outlast the console (the app refuses the old confirmation); one connection check at a
             time every few seconds, not multiplied by Back/Forward or opening again, none once closed, an answer for a left screen ignored
  layout     narrow (390x844), short (1280x600), 200% scale, a long collection name and expanded text: footer visible, nothing overflows
  old        an answered protocol refusal (426) from the service: only then the latest-version advice
  boundary   the helper's folders are temporary; no real console session was asked for
    python test_install_route_web.py --site <built site> [--src <source tree>] [--tmp DIR] [--out result.json] [--shots DIR]
    python test_install_route_web.py --baseline --site <old built site> --src <old tree>   (the old wizard: the screen-structure checks only)
Needs headless Edge and the private cdp_edge module on PYTHONPATH (as the other *_web.py tests)."""
from __future__ import annotations
import argparse, json, os, re, sys, time
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
from install_route_harness import Rig   # noqa: E402

NEED_LATEST = "These steps need the latest Classic Cart Studio for Windows"
# the panel as a person sees it: the visible footers, the visible primary actions and where they are, forward controls in the content
LOOK = r"""(()=>{ const P=$('hkpanel'), B=$('hkBody'); const vis=e=>!!e&&e.getClientRects().length>0&&getComputedStyle(e).visibility!=='hidden'&&!e.closest('[hidden]');
 const prim=[...P.querySelectorAll('.btn.hk')].filter(vis); const foots=[...P.querySelectorAll('#hkFoot,.hkfoot')].filter(vis); const f=foots[0];
 const r=e=>{ const x=e.getBoundingClientRect(); return [Math.round(x.left),Math.round(x.top),Math.round(x.right),Math.round(x.bottom)]; };
 const fwd=[...B.querySelectorAll('button')].filter(vis).filter(b=>/^(Next|Install|Update|Confirm|Rehearse|Review Changes)/.test(b.textContent.trim())||b.classList.contains('hk'));
 return JSON.stringify({open:P.classList.contains('open'), mode:typeof WZ!=='undefined'?WZ.mode:null, screen:typeof WZ!=='undefined'?WZ.screen:INST.step, title:$('hkTitle').textContent,
  foots:foots.length, prim:prim.map(b=>b.textContent.trim()+(b.disabled?' (off)':'')), primInFoot:prim.every(b=>!!f&&f.contains(b)), fwdInContent:fwd.map(b=>b.textContent.trim()),
  back:!!$('wzBack')&&vis($('wzBack')), quiet:!!$('wzQuiet')&&vis($('wzQuiet'))?$('wzQuiet').textContent.trim():null,
  foot:f?r(f):null, body:r(B), box:r(P.querySelector('.mbox')), vw:innerWidth, vh:innerHeight, hover:B.scrollWidth-B.clientWidth, text:B.innerText, dialog:$('collm').classList.contains('open')?$('collBody').innerText:'',
  ok:COMPANION.ok, busy:typeof WZ!=='undefined'?WZ.busy:null}); })()"""

# the starting theme picker as a person sees it: open or not, focus, its options with their pictures (loaded, drawn size, inside the window)
PICK = r"""(()=>{ const l=$('thList'), b=$('thBtn'); const o=[...l.querySelectorAll('[role=option]')]; const v=e=>!!e&&e.getClientRects().length>0&&!e.closest('[hidden]');
 return JSON.stringify({open:v(l)&&TH.open?true:!v(l)&&!TH.open?false:'mismatch', exp:b.getAttribute('aria-expanded'), focus:document.activeElement.id, act:l.getAttribute('aria-activedescendant'), name:$('thBtnName').textContent,
  btnImg:(b.querySelector('img')||{}).currentSrc||'', theme:CONSOLE.theme, coll:nhTheme(), metas:HOME_THEME_META.map(t=>[t.id,t.name]),
  opts:o.map(x=>{ const i=x.querySelector('img'), r=x.getBoundingClientRect(); return {id:x.dataset.v, name:x.querySelector('.thname').textContent, sel:x.getAttribute('aria-selected'),
   img:i?i.currentSrc:'', loaded:!!i&&i.complete&&i.naturalWidth>0, w:i?Math.round(i.getBoundingClientRect().width):0, inView:r.top>=0&&r.bottom<=innerHeight+1&&r.left>=0&&r.right<=innerWidth+1}; })}); })()"""

def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--src", default=os.path.dirname(os.path.dirname(HERE))); ap.add_argument("--site", required=True)
    ap.add_argument("--tmp", default=None); ap.add_argument("--out"); ap.add_argument("--shots"); ap.add_argument("--baseline", action="store_true"); a = ap.parse_args()
    res = {}; notes = {}
    def ok(k, c, d=None):
        res[k] = bool(c); print(f"{k}={'PASS' if c else 'FAIL'}" + ("" if c else f" ({str(d)[:700]})"), flush=True)
    rig = Rig(a.src, a.site, a.tmp or os.path.join(os.path.dirname(os.path.abspath(a.site)), "tmp"), name="route")
    look = lambda: json.loads(rig.ed.js(LOOK))
    js = lambda x: rig.ed.js(x)
    def shot(n):
        if a.shots: rig.shot(os.path.join(a.shots, n + ".png"))
    def screen(name, back=True, primary=None, enabled=None):
        """one stable screen: one footer, one primary action in it, no forward control in the content, Back as expected, inside the window"""
        time.sleep(0.4); s = look(); shot(name)
        good = (s["foots"] == 1 and len(s["prim"]) == 1 and s["primInFoot"] and not s["fwdInContent"] and s["back"] == back
                and (primary is None or s["prim"][0].startswith(primary)) and (enabled is None or (not s["prim"][0].endswith("(off)")) == enabled)
                and s["foot"] and s["foot"][3] <= s["vh"] + 1 and s["foot"][2] <= s["vw"] + 1 and s["box"][0] >= -1 and s["hover"] <= 1 and s["body"][3] <= s["foot"][1] + 1)
        ok("screen_" + name, good, {k: s[k] for k in ("screen", "foots", "prim", "primInFoot", "fwdInContent", "back", "foot", "body", "box", "vw", "vh", "hover")})
        return s
    def wait(expr, t=120, what=None): return rig.wait(expr, t, what)
    def nxt(): rig.click("#wzNext")
    def to_review():
        wait("WZ.screen==='collection'&&!!$('wzNext')&&!$('wzNext').disabled", 240, "the files checked"); nxt()
        wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!$('wzNext').disabled", 120, "the console read"); nxt()
        wait("WZ.screen==='addons'", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt()
        wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&!$('wzNext').disabled", 600, "the review")
    def open_wizard():
        if js("$('hkpanel').classList.contains('open')"): rig.click("#hkClose"); time.sleep(0.4)
        rig.click("#hkBtn"); wait("$('hkpanel').classList.contains('open')&&!!$('hkFoot')", 60, "the wizard")
    def install_from_review():
        """the review's Install (or Update): the review is the confirmation, so one click starts the change (its checks first)"""
        wait("WZ.screen!=='review'||!$('wzNext').disabled||(WZ.rv&&WZ.rv.note&&!WZ.busy)", 240, "the review's primary action")   # never while the backup is still being checked
        if js("WZ.screen!=='review'||$('wzNext').disabled"): return False
        nxt(); wait("WZ.screen!=='install'||(!!WZ.task&&!!WZ.task.result&&!WZ.task.verifying&&!PROC.hkpanel&&!!$('wzNext'))", 600, "the result")
        return js("WZ.screen==='install'")
    def music(on):   # from the review: the HOME look's music choice on Options part 1, then back to the review (another package, so another plan)
        rig.click("#wzBack"); wait("WZ.screen==='startup'", 30); rig.click("#wzBack"); wait("WZ.screen==='addons'", 30)
        if js("$('nhMusic').checked") != on: rig.click("#nhMusic"); wait("NHP.music===" + ("true" if on else "false"), 10)
        nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&!$('wzNext').disabled", 600, "the review")
    def recover(tag, shots=False):   # from a result that offers it: Console Tools' recovery, reviewed, chosen, confirmed; then back to the flow
        rig.click("#wzToRecover"); wait("WZ.mode==='tools'&&WZ.screen==='t-recover'&&!!WZ.target&&WZ.target.ok", 120, "recovery")
        if shots: screen("22-tools-recover", primary="Review Recovery", enabled=True)
        nxt(); wait("!!(WZ.ts&&WZ.ts.recovery)", 120)
        rig.click("input[name='wzAttempt']:not([disabled])"); time.sleep(0.3)
        if shots: screen("23-tools-recover-attempt", primary="Recover", enabled=True)
        nxt(); wait("!!(WZ.ts&&WZ.ts.confirm)", 120)
        if shots: screen("24-tools-recover-confirm", primary="Confirm Recovery")
        nxt(); wait("!!(WZ.ts&&WZ.ts.result)&&!PROC.hkpanel", 300, "recovered"); s = screen(tag, back=False, primary="Done")
        good = "Recovered: undone and checked" in s["text"]
        wait("!WZ.idBusy&&!WZ.reading", 120, "the console's check after the recovery")   # Done once the screen has settled (the console is checked again after a change)
        nxt(); wait("WZ.screen==='tools'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 120, "the console read again"); rig.click("#wzBack"); wait("WZ.mode==='real'&&WZ.screen==='console'", 60); return good, s["text"][:300]
    def result_kind(): return js("(()=>{ const r=WZ.task&&WZ.task.result; if(!r) return null; return r.event==='result'?((r.result||{}).result||(r.result||{}).status):'error:'+(r.code||''); })()")
    STEADY = "sel.size>=2&&!rdyS().busy&&rdyS().st.size>=2&&[...rdyS().st.values()].every(v=>v==='ready')&&(!CS.starter||CS.starter.state==='done')"
    try:
        rig.start_backend(); ed = rig.start_page()
        rig.wait(STEADY, 240, "the Included Games and their first game-file check")
        for _ in range(3): time.sleep(1.5); rig.wait(STEADY, 120, "the open collection settled")
        if a.baseline:   # the old wizard: its own forward controls (hkNext, pInspect) to the add-ons page; the same screen-structure checks
            rig.click("#hkBtn"); wait("$('hkpanel').classList.contains('open')&&!!$('hkNext')&&INST.step==='check'", 240, "the wizard")
            s = look(); ok("baseline_check_one_primary", len(s["prim"]) == 1 and not s["fwdInContent"], s["prim"]); shot("baseline-check")
            rig.click("#hkNext"); wait("INST.step==='prepare'&&!!NHP.result&&!$('hkNext').disabled", 600)
            rig.click("#hkNext"); wait("INST.step==='connect'&&!$('hkNext').disabled", 90); rig.click("#hkNext"); wait("INST.step==='inspect'&&!!$('pInspect')", 90)
            rig.click("#pInspect"); wait("!PHYS.busy&&!!PHYS.result&&!$('hkNext').disabled", 120); time.sleep(0.5)
            s = look(); shot("baseline-console-state"); ok("baseline_console_state_one_primary", len(s["prim"]) == 1, s["prim"])
            rig.click("#hkNext"); wait("INST.step==='review'&&!!$('cPlan')&&!/Reading|Comparing/.test($('cPlan').innerText)", 180); time.sleep(1)
            s = look(); shot("baseline-review-addons"); ok("baseline_review_addons_one_forward_action", len(s["prim"]) == 1, s["prim"])
            raise SystemExit
        # ---- the route: one footer and one primary action on every screen; the add-ons' forward action leads to the startup screen
        open_wizard(); wait("WZ.screen==='collection'&&!!$('wzNext')&&!$('wzNext').disabled", 240, "the files checked")
        s = screen("01-collection", back=False, primary="Next: Connect Console", enabled=True)
        ok("collection_says_files_checked", "game files are here and unchanged" in s["text"] and "Space on the console" in s["text"], s["text"][:400])
        nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!$('wzNext').disabled", 120, "the console read")
        s = screen("02-console", primary="Next: Options", enabled=True)
        ok("console_identified_from_the_console", re.fullmatch(r"Install on NES Classic \(\d+\)", s["title"]) is not None and "free on the console" in s["text"] and "Practice without a console" in s["text"] and "Console Tools" in s["text"]
           and "Simulated console" not in s["text"] and "What this app can do" not in s["text"], (s["title"], s["text"][:500]))
        nxt(); wait("WZ.screen==='addons'", 30); s = screen("03-options-addons", primary="Next: Startup", enabled=True)
        # ---- keys: Tab order (content, then Back, Cancel, the primary action); the help dialog
        js("$('wzQ').focus(); 1"); seen = []
        for _ in range(40):
            rig.key("Tab"); i = js("document.activeElement.id||document.activeElement.name||document.activeElement.tagName"); seen.append(i)
            if i == "wzNext": break
        tail = [x for x in seen if x in ("wzBack", "wzQuiet", "wzNext")]
        ok("keys_tab_reaches_content_then_footer_in_order", tail == ["wzBack", "wzQuiet", "wzNext"] and seen.index("wzBack") > seen.index("cMod") and seen.index("wzHelpBtn") < seen.index("cMod"), seen)
        rig.click("#wzHelpBtn"); time.sleep(0.4)
        h = json.loads(js("JSON.stringify({exp:$('wzHelpBtn').getAttribute('aria-expanded'), vis:!$('wzHelp').hidden, role:$('wzHelp').getAttribute('role'), head:$('wzHelpH').textContent, focus:document.activeElement.id})"))
        shot("03b-options-help")
        ok("help_opens_with_heading_and_focus", h["exp"] == "true" and h["vis"] and h["role"] == "dialog" and h["head"] == "Choose your add-ons" and h["focus"] == "wzHelpH", h)
        rig.key("Escape"); time.sleep(0.3)
        h = json.loads(js("JSON.stringify({exp:$('wzHelpBtn').getAttribute('aria-expanded'), vis:!$('wzHelp').hidden, focus:document.activeElement.id, open:$('hkpanel').classList.contains('open')})"))
        ok("help_escape_closes_it_and_focus_returns", h == {"exp": "false", "vis": False, "focus": "wzHelpBtn", "open": True}, h)
        js("$('wzHelpBtn').focus(); 1"); rig.key("Enter"); time.sleep(0.3); k1 = js("!$('wzHelp').hidden")
        rig.click("#wzQ"); time.sleep(0.3); k2 = js("!$('wzHelp').hidden")
        ok("help_opens_by_keyboard_and_an_outside_click_closes_it", k1 and not k2, (k1, k2))
        # ---- choices on both Options screens, Back through every screen, Forward again
        # ---- Options part 1 as a whole: one heading; CCS HOME with its starting theme and music; the games in Original Menu; no author line
        t1 = look()["text"]
        ok("options_part1_choices_in_order", all(x in t1 for x in ("CCS HOME", "Starting theme", "All four themes are included. Choose which one opens first in CCS HOME.", "Include HOME music", "Also show these games in Original Menu"))
           and t1.index("Starting theme") < t1.index("Include HOME music") < t1.index("Also show these games in Original Menu")
           and not any(x in t1 for x in ("Rance9", "Included with Classic Cart Studio", "Also apply it at the next installation", "Choose what you want to add", "Opens from:")), t1[:900])
        # ---- the starting theme picker: each of the four themes with its own picture inside the opened list; a first installation starts
        # with the collection's theme and offers no "keep"
        p0 = json.loads(js(PICK))
        ok("theme_picker_first_install_starts_with_the_collections_theme", p0["open"] is False and p0["exp"] == "false" and p0["theme"] is None and p0["name"] == dict(p0["metas"])[p0["coll"]]
           and ("thumb-" + p0["coll"]) in p0["btnImg"], p0)
        rig.click("#thBtn"); wait("TH.open&&document.activeElement.id==='thList'", 10); time.sleep(0.8)
        p1 = json.loads(js(PICK)); shot("03c-options-theme-picker-open")
        ok("theme_picker_open_shows_the_four_themes_each_with_its_picture", p1["open"] is True and p1["exp"] == "true" and p1["focus"] == "thList" and len(p1["opts"]) == 4
           and [o["id"] for o in p1["opts"]] == [m[0] for m in p1["metas"]] and [o["sel"] for o in p1["opts"]].count("true") == 1
           and all(o["name"] == dict(p1["metas"])[o["id"]] and o["loaded"] and ("thumb-" + o["id"]) in o["img"] and o["w"] >= 90 and o["inView"] for o in p1["opts"]), p1)
        notes["theme_picker"] = [(o["id"], o["img"].rsplit("/", 2)[-2:], o["w"]) for o in p1["opts"]]
        rig.key("Escape"); time.sleep(0.3); p2 = json.loads(js(PICK))
        ok("theme_picker_escape_closes_it_without_a_change", p2["open"] is False and p2["focus"] == "thBtn" and p2["theme"] is None and js("$('hkpanel').classList.contains('open')"), p2)
        ids = [m[0] for m in p0["metas"]]; target = "arcade-grid" if p0["coll"] != "arcade-grid" else "adventure-map"
        rig.key("ArrowDown"); wait("TH.open", 10); rig.key("Home")
        for _ in range(ids.index("box-art-showcase")): rig.key("ArrowDown")
        rig.key("Tab"); time.sleep(0.3); p3 = json.loads(js(PICK))
        ok("theme_picker_tab_closes_it_without_a_change", p3["open"] is False and p3["theme"] is None and p3["name"] == p0["name"], p3)
        rig.click("#thBtn"); wait("TH.open", 10); rig.click("#thOpt-adventure-map"); time.sleep(0.3); p5 = json.loads(js(PICK))
        ok("theme_picker_mouse_choice_is_the_draft", p5["open"] is False and p5["theme"] == "adventure-map" and p5["name"] == "Adventure Map" and p5["coll"] == p0["coll"], p5)
        js("$('thBtn').focus(); 1"); rig.key("ArrowDown"); wait("TH.open", 10); rig.key("Home")
        for _ in range(ids.index(target)): rig.key("ArrowDown")
        a4 = js("$('thList').getAttribute('aria-activedescendant')"); rig.key("Enter"); time.sleep(0.3); p4 = json.loads(js(PICK))
        ok("theme_picker_keyboard_choice_is_the_draft", a4 == "thOpt-" + target and p4["open"] is False and p4["focus"] == "thBtn" and p4["theme"] == target and p4["name"] == dict(p4["metas"])[target]
           and p4["coll"] == p0["coll"], (a4, p4))
        TNAME = dict(p4["metas"])[target]; shot("03d-options-theme-chosen")
        rig.click("#cHakchi"); wait("CONSOLE.hakchi===true", 10)
        js("$('wzNext').focus(); 1"); rig.key("Enter"); wait("WZ.screen==='startup'", 30)
        ok("addons_forward_leads_to_startup_only", js("WZ.screen") == "startup")
        screen("04-options-startup", primary="Review Changes", enabled=True)
        # the console's own Auto-Shutdown: Off proposed the first time Classic Cart Studio sets up this console (the stand-in reads On, no note yet)
        AQ = "document.querySelector(\"input[name='cAsd'][value='%s']\")"
        a0 = json.loads(js("JSON.stringify({card:!!$('cAsdCard'), off:!!(" + AQ % "off" + "||{}).checked, choice:CONSOLE.autoShutdown, text:($('cAsdCard')||{}).innerText||''})"))
        ok("auto_shutdown_first_use_proposes_off", a0["card"] and a0["off"] and a0["choice"] == "off" and "Now on this console: On (the console switches itself off after an hour without controller input)" in a0["text"]
           and "not a setting of this computer" in a0["text"], a0)
        rig.click("input[name='cAsd'][value='on']"); wait("CONSOLE.autoShutdown==='on'", 10); a1 = js("!!(" + AQ % "on" + "||{}).checked")
        rig.click("input[name='cAsd'][value='off']"); wait("CONSOLE.autoShutdown==='off'", 10); a2 = js("!!(" + AQ % "off" + "||{}).checked")
        ok("auto_shutdown_choice_is_the_persons", a1 and a2, (a1, a2))
        # ---- Startup: two peer choices, the console's current power-on outcome at the first; CCS Nucleus's details only when it is chosen
        wait("!!$('cStartNucL')&&!!$('cStartNucL').querySelector('.gterm')", 10, "the CCS Nucleus help term")   # marked after the screen is drawn
        st0 = json.loads(js("JSON.stringify({keep:$('cStartKeep').checked, nuc:$('cStartNuc').checked, details:!!$('cNucDetails'), text:$('cNucCard').innerText, term:!!$('cStartNucL').querySelector('.gterm')})"))
        ok("startup_two_peer_choices_with_the_power_on_outcome", st0["keep"] and not st0["nuc"] and not st0["details"] and st0["term"] and "Keep the console’s current startup" in st0["text"]
           and "Use CCS Nucleus" in st0["text"] and "Now on this console:" in st0["text"], st0)
        rig.click("#cStartNuc"); wait("CONSOLE.addons.nucleus==='direct'&&!!$('cNucDetails')", 10); rig.click("input[name='cNucMode'][value='chooser']"); wait("CONSOLE.addons.nucleus==='chooser'", 10)
        nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&!$('wzNext').disabled", 600, "the review")
        s = screen("05-review", primary="Install on Console", enabled=True)
        ok("review_shows_the_choices_and_backup", "CCS Nucleus — show the startup chooser" in s["text"] and "This collection’s games in Original Menu, as Hakchi games" in s["text"] and "Backup verified" in s["text"]
           and "This plan against the checked console: ready" in s["text"] and "SIMULATION" not in s["text"], s["text"][:900])
        # ---- spacing as drawn: the heading to the first panel and panel to panel 8 to 12 px; the review's lists (Changed and the others)
        # show every line in the page's own scroll, with no scroll bar of their own
        sp = json.loads(js(r"""(()=>{ const h=document.querySelector('#hkpanel .wzhead'), c=$('wzC'); const vis=e=>e.getClientRects().length>0&&getComputedStyle(e).display!=='none';
         const kids=[...c.children].filter(vis); const gaps=[]; let prev=h.getBoundingClientRect().bottom;
         kids.slice(0,6).forEach(k=>{ const r=k.getBoundingClientRect(); gaps.push(Math.round(r.top-prev)); prev=r.bottom; });
         const lists=[...c.querySelectorAll('.diff .d ul')].filter(vis).map(u=>({max:getComputedStyle(u).maxHeight, over:getComputedStyle(u).overflowY, extra:u.scrollHeight-u.clientHeight}));
         return JSON.stringify({gaps, lists}); })()"""))
        ok("review_spacing_and_lists_without_their_own_scroll_bar", sp["gaps"] and 8 <= sp["gaps"][0] <= 12 and all(0 <= g <= 14 for g in sp["gaps"])
           and all(l["max"] == "none" and l["extra"] <= 1 for l in sp["lists"]), sp)
        cfg = json.loads(js("JSON.stringify((NHP.result&&NHP.result.manifest&&NHP.result.manifest.configuration)||null)"))
        ok("review_shows_the_chosen_theme_from_its_package", re.search(r"Starting theme\s+" + re.escape(TNAME), s["text"]) is not None and cfg and cfg["theme_default"] == target
           and isinstance(cfg["theme_apply"], int) and cfg["theme_apply"] > 0 and sorted(cfg["themes_installed"]) == sorted(ids) and js("!!WZ.rv&&!!WZ.rv.plan&&WZ.rv.key===wzInputs()")
           and js("nhTheme()") == p0["coll"], (cfg, s["text"][:900]))
        ok("auto_shutdown_review_shows_only_the_planned_setting", re.search(r"Auto-Shutdown\s+Off \(the console stays on until you switch it off\)", s["text"]) is not None
           and "Afterwards: " not in s["text"] and "Now: On" not in s["text"], s["text"][:1200])
        rig.click("#wzBack"); wait("WZ.screen==='startup'", 30); b1 = js("$('cStartNuc').checked&&document.querySelector(\"input[name='cNucMode'][value='chooser']\").checked")
        rig.click("#wzBack"); wait("WZ.screen==='addons'", 30); b2 = js("$('cHakchi').checked&&$('cMod').checked&&CONSOLE.theme===%s&&$('thBtnName').textContent===%s" % (json.dumps(target), json.dumps(TNAME)))
        rig.click("#wzBack"); wait("WZ.screen==='console'", 30); b3 = js("!!WZ.target&&WZ.target.ok")
        rig.click("#wzBack"); wait("WZ.screen==='collection'", 30); s = screen("06-back-collection", back=False)
        ok("back_keeps_every_choice_and_the_checked_console", b1 and b2 and b3, (b1, b2, b3))
        wait("!$('wzNext').disabled", 120); nxt(); wait("WZ.screen==='console'&&!$('wzNext').disabled", 120); nxt(); wait("WZ.screen==='addons'", 30)
        f1 = js("$('cHakchi').checked"); nxt(); wait("WZ.screen==='startup'", 30); f2 = js("document.querySelector(\"input[name='cNucMode'][value='chooser']\").checked")
        nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600, "the review again"); f3 = "show the startup chooser" in look()["text"]
        ok("forward_again_shows_the_same_choices", f1 and f2 and f3, (f1, f2, f3))
        # back to the plain choices for the installation below (no Hakchi games, no CCS Nucleus)
        rig.click("#wzBack"); wait("WZ.screen==='startup'", 30); rig.click("#cStartKeep"); wait("CONSOLE.addons.nucleus==='none'&&!$('cNucDetails')", 10)
        rig.click("#wzBack"); wait("WZ.screen==='addons'", 30); rig.click("#cHakchi"); wait("CONSOLE.hakchi===false", 10)
        # ---- service: Back while a status check of the app's service is still running; close and reopen while it runs; its late answer
        nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600)
        rig.rules([{"id": "v1", "method": "GET", "path": "/api/version", "hold": "v", "times": 1}])
        js("companionStatus(); 1"); time.sleep(0.8)
        rig.click("#wzBack"); time.sleep(1.5); s = look(); shot("07-back-during-status-check")
        ok("service_back_during_a_status_check_keeps_the_steps", s["open"] and s["screen"] == "startup" and NEED_LATEST not in s["text"] and "Windows app" not in s["text"], s["text"][:300])
        rig.click("#wzQuiet"); time.sleep(0.5); rig.click("#hkBtn"); time.sleep(4.0); s = look(); shot("08-reopen-during-status-check")
        ok("service_reopen_checks_the_files_and_opens", s["open"] and s["screen"] == "collection" and "not ready yet" not in s["dialog"] and not s["dialog"], (s["screen"], s["dialog"][:200]))
        rig.release("v"); time.sleep(6.0); s = look()
        ok("service_late_status_answer_changes_nothing", s["open"] and s["screen"] == "collection" and not s["dialog"] and s["ok"] and "game files are here" in s["text"], s["text"][:300])
        rig.click("#wzQuiet"); time.sleep(0.5)
        rig.rules([{"id": "l1", "method": "POST", "path": "/api/package/rom-check", "drop": True, "times": 1}])
        rig.click("#hkBtn"); time.sleep(8.0); s = look(); shot("09-reopen-after-lost-answer")
        ok("service_lost_file_answer_is_asked_again", s["open"] and s["screen"] == "collection" and "game files are here" in s["text"], s["text"][:300]); rig.rules([])
        # ---- files: missing, then changed bytes at the same path, size and time; then put back
        rig.click("#wzQuiet"); time.sleep(0.5)
        pf = os.path.join(rig.t, "personal", "files"); files = sorted(os.path.join(pf, f) for f in os.listdir(pf) if f.endswith(".nes")); keep = {f: open(f, "rb").read() for f in files}
        ip = os.path.join(rig.t, "personal", "index.json"); ix = json.load(open(ip, encoding="utf-8"))
        for e in ix["entries"].values(): e["source_path"] = os.path.join(rig.t, "originals-removed", os.path.basename(str(e.get("source_path") or "x.nes")))
        json.dump(ix, open(ip, "w", encoding="utf-8"))
        os.replace(files[0], files[0] + ".away"); rig.click("#hkBtn"); wait("WZ.screen==='collection'&&!!$('wzCollBad')", 60, "the missing file named")
        s = screen("10-collection-missing", back=False, primary="Next: Connect Console", enabled=False)
        ok("files_missing_is_named_and_stops", "Game file missing" in s["text"] and "need" in s["text"], s["text"][:400])
        os.replace(files[0] + ".away", files[0]); b = bytearray(keep[files[1]]); b[-1] ^= 0xFF; b[-2] ^= 0x5A
        st1 = os.stat(files[1]); open(files[1], "wb").write(bytes(b)); os.utime(files[1], ns=(st1.st_atime_ns, st1.st_mtime_ns))
        rig.click("#wzCollAgain"); time.sleep(4.0); wait("WZ.screen==='collection'&&!!$('wzCollBad')&&!rdyS().inflight", 60, "the changed file named"); s = look(); shot("11-collection-changed")
        ok("files_changed_bytes_are_named_and_stop", s["prim"] == ["Next: Connect Console (off)"] and js("[...rdyS().st.values()].filter(v=>v!=='ready').length") >= 1, s["text"][:400])
        open(files[1], "wb").write(keep[files[1]]); os.utime(files[1], ns=(st1.st_atime_ns, st1.st_mtime_ns))
        rig.click("#wzCollAgain"); wait("WZ.screen==='collection'&&!!$('wzCollOk')&&!$('wzNext').disabled", 60, "the files back")
        ok("files_put_back_go_on", True)
        # ---- install: the review is the confirmation -> Install shows its checks at once -> written, read back, verified -> result
        to_review(); s = screen("12-review-ready", primary="Install on Console", enabled=True)
        ok("review_says_install_is_the_confirmation", "Choosing Install on Console makes these changes on this console." in s["text"] and not js("!!$('wzConfirm')"), s["text"][-600:])
        js("window.__ck=0; window.__ckMo=new MutationObserver(()=>{ if(document.querySelector('#hkBody .wzchecks')&&WZ.screen==='install') window.__ck++; }); window.__ckMo.observe($('hkBody'),{childList:true,subtree:true})")
        n_conf = len([r for r in rig.requests() if r["method"] == "POST" and r["path"].endswith("/confirm")])
        nxt(); at_once = js("WZ.screen==='install'&&!!WZ.task&&!!WZ.task.checks&&!!document.querySelector('#hkBody .wzchecks')")
        wait("WZ.screen==='install'&&!!WZ.task&&!!WZ.task.result&&!WZ.task.verifying&&!PROC.hkpanel&&!!$('wzNext')", 600, "the result"); js("window.__ckMo.disconnect()")
        confs = len([r for r in rig.requests() if r["method"] == "POST" and r["path"].endswith("/confirm")]) - n_conf
        ok("install_click_shows_the_install_step_with_its_checks_at_once", at_once and js("window.__ck") >= 1 and confs == 1, (at_once, js("window.__ck"), confs))
        s = screen("13-install-result", back=False, primary="Done", enabled=True)
        ok("auto_shutdown_set_with_the_installation", "Turns Auto-Shutdown off: the console stays on until you switch it off." in s["text"] and not js("!!$('pAsdWarn')"), s["text"][:600])
        ok("install_written_read_back_and_verified", result_kind() == "installed" and "Installed and checked" in s["text"] and "The console has this plan’s games, every file checked" in s["text"] and "starts this plan" not in s["text"] and re.fullmatch(r"Install on NES Classic \(\d+\)", s["title"]) is not None, (result_kind(), s["title"], s["text"][:500]))
        rig.click("#pTask"); wait("$('collm').classList.contains('open')", 30); s = look(); shot("14-task-details")
        ok("install_task_details_from_the_engine", "Task Details" in js("$('collTitle').textContent") and "verified: yes" in s["dialog"] and "read back" in s["dialog"], s["dialog"][:400])
        rig.click("#tdClose"); time.sleep(0.4); nxt(); time.sleep(0.5); ok("install_done_closes", not js("$('hkpanel').classList.contains('open')"))
        # ---- reopen: the installed add-on stays chosen and cannot be cleared here; the review offers an update
        open_wizard(); wait("WZ.screen==='collection'&&!$('wzNext').disabled", 240); nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok", 120); nxt(); wait("WZ.screen==='addons'", 30)
        ok("installed_addon_is_kept", js("$('cMod').checked&&$('cMod').disabled") and "It stays" in look()["text"], look()["text"][:400])
        pu = json.loads(js(PICK)); rig.click("#thBtn"); wait("TH.open", 10); time.sleep(0.6); pu2 = json.loads(js(PICK)); shot("14b-options-update-picker-open"); rig.key("Escape"); time.sleep(0.3)
        ok("theme_picker_update_starts_at_keep_current_theme", pu["theme"] is None and pu["name"] == "Keep current theme" and [o["id"] for o in pu2["opts"]] == ["keep"] + ids
           and pu2["open"] is True and pu2["opts"][0]["sel"] == "true" and all(o["loaded"] for o in pu2["opts"][1:]), (pu, pu2))
        nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600)
        s = screen("15-review-update", primary="Update on Console")
        cfu = json.loads(js("JSON.stringify((NHP.result&&NHP.result.manifest&&NHP.result.manifest.configuration)||null)"))
        ok("review_update_keeps_the_consoles_theme", re.search(r"Starting theme\s+Keep current theme", s["text"]) is not None and cfu and cfu["theme_apply"] is None
           and cfu["theme_default"] == p0["coll"], (cfu, s["text"][:900]))
        ok("auto_shutdown_kept_after_the_first_setup", "Auto-Shutdown" in s["text"] and "Off (the console stays on until you switch it off)" in s["text"] and "Afterwards: " not in s["text"] and js("CONSOLE.autoShutdown") == "off", s["text"][:1200])
        # ---- changed between the review and the confirmation: another console; a game file's bytes
        rig.set_console(hwid="sim-ROUTE-OTHER"); nxt(); wait("WZ.screen==='console'&&!WZ.busy&&!!WZ.target", 240, "back to the console")
        s = screen("16-console-changed", primary="Next: Options")
        ok("changed_console_is_read_again_and_said", "A different console is connected now" in s["text"] and js("!WZ.task&&!WZ.rv"), s["text"][:400])
        nxt(); wait("WZ.screen==='addons'", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600)
        b = bytearray(keep[files[0]]); b[100] ^= 0x01; st0 = os.stat(files[0]); open(files[0], "wb").write(bytes(b)); os.utime(files[0], ns=(st0.st_atime_ns, st0.st_mtime_ns))
        nxt(); wait("WZ.screen==='collection'&&!rdyS().inflight", 240, "back to the files"); s = look(); shot("17-file-changed-before-confirm")
        ok("changed_file_before_the_change_stops_at_the_files", s["screen"] == "collection" and "need" in s["text"] and js("!WZ.task"), s["text"][:300])
        open(files[0], "wb").write(keep[files[0]]); os.utime(files[0], ns=(st0.st_atime_ns, st0.st_mtime_ns)); rig.click("#wzCollAgain"); wait("!!$('wzCollOk')", 60)
        # ---- the console's own Auto-Shutdown changed between the review and its Install click (its menu set On): the review again, saying
        # what changed and planned against the console as it is now (the plan turns it off again); nothing asked for or written
        nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading&&!$('wzNext').disabled", 120); nxt(); wait("WZ.screen==='addons'&&!$('wzNext').disabled", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt()
        wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&!$('wzNext').disabled", 600, "the review")
        af = os.path.join(rig.standin, "var", "lib", "clover", "profiles", "0", "shutdown.txt"); a_keep = open(af, "rb").read() if os.path.isfile(af) else None
        open(af, "wb").write(b"3600")
        n_conf = len([r for r in rig.requests() if r["method"] == "POST" and r["path"].endswith("/confirm")])
        nxt(); wait("WZ.screen==='review'&&!WZ.task&&!!WZ.rv&&!!WZ.rv.note&&!WZ.busy&&WZ.rv.state==='ready'", 600, "the review again"); s = look(); shot("17b-auto-shutdown-changed-before-install")
        ok("changed_auto_shutdown_before_the_change_shows_the_review_again", s["screen"] == "review" and js("!WZ.task") and len([r for r in rig.requests() if r["method"] == "POST" and r["path"].endswith("/confirm")]) == n_conf
           and "Something changed since this review, so here it is again." in s["text"] and js("$('wzRvNote').innerText").strip().endswith("Auto-Shutdown")
           and "Turns Auto-Shutdown off: the console stays on until you switch it off." in s["text"], (js("$('wzRvNote').innerText"), s["text"][-1200:]))
        if a_keep is None: os.remove(af)
        else: open(af, "wb").write(a_keep)
        for back_to in ("startup", "addons", "console", "collection"): rig.click("#wzBack"); wait("WZ.screen==='%s'" % back_to, 60)
        wait("!!$('wzCollOk')&&!$('wzNext').disabled", 120)
        # ---- Back from a ready review; a new choice needs a new review
        # (each Next only once the screen has finished any read of the console it is doing)
        nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading&&!$('wzNext').disabled", 120); nxt(); wait("WZ.screen==='addons'&&!$('wzNext').disabled", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt()
        wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600)
        # (the setting was changed back on the console after the console was identified: the review stands on what its own check read)
        wait("WZ.screen!=='review'||!$('wzNext').disabled", 240, "the review's primary action")
        ok("review_after_the_setting_changed_back_can_be_installed_without_another_review", js("WZ.screen==='review'&&!$('wzNext').disabled&&!WZ.rv.note"), look()["text"][:600])
        rig.click("#wzBack"); wait("WZ.screen==='startup'", 30); w1 = js("!WZ.task")
        rig.click("#cStartNuc"); wait("CONSOLE.addons.nucleus==='direct'", 10); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600)
        wait("WZ.screen==='review'&&wzBkState()!=='checking'", 600, "the new review's backup line")   # until then the footer says Checking Backup
        s = look(); ok("changed_choice_needs_a_new_review", w1 and not js("!!WZ.task") and s["prim"][0].startswith("Update on Console") and "CCS Nucleus — open" in s["text"], (w1, s["prim"]))
        rig.click("#wzBack"); wait("WZ.screen==='startup'", 30); rig.click("#cStartKeep"); wait("CONSOLE.addons.nucleus==='none'", 10)
        # ---- no verified backup: the review's one button is Back Up Console, in this flow (nothing written); Back returns to the review
        rig.set_admit(False); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&!!WZ.bk&&WZ.bk.state!=='checking'&&!$('wzNext').disabled", 600, "the review")
        nxt(); wait("WZ.screen==='backup'&&!WZ.bm&&!!$('wzBkDest')", 240, "Back Up Console"); s = screen("18-backup-step", primary="Start Backup")
        ok("backup_missing_leads_to_back_up_console_before_any_change", not js("!!WZ.task||!!WZ.bt") and "Back up this console" in s["title"] + s["text"] and s["back"]
           and "A verified backup is required before installing. Your installation choices are saved." in s["text"] and "Step 5 of 6 — Back Up Console" in s["text"]
           and js("!!$('wzBkC-primary')&&!!$('wzBkC-archive')"), s["text"][:600])
        rig.set_admit(True); rig.click("#wzBack"); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600, "the review after Back")
        s = look(); ok("back_from_backup_keeps_the_reviews_own_answer", js("wzBkState()") == "needed" and bool(s["prim"]) and s["prim"][0].startswith("Back Up Console"), (js("wzBkState()"), s["prim"]))
        # ---- a verified backup (made the review again: its backup line asks again): Create New Backup in its row opens the Back Up Console
        # step (six steps), asks for nothing; Back keeps the review
        rig.click("#wzBack"); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600, "the review again")
        wait("WZ.screen==='review'&&wzBkState()==='ok'&&!!$('wzBkNew')&&!$('wzNext').disabled", 600, "the verified backup row")
        n0 = len([r for r in rig.requests() if r["method"] == "POST" and re.search(r"/(confirm|backup-start|install|update)$", r["path"])])
        rig.click("#wzBkNew"); wait("WZ.screen==='backup'&&!WZ.bm&&!!$('wzBkDest')", 240, "Create New Backup"); s = screen("18b-create-new-backup", primary="Start Backup")
        n1 = len([r for r in rig.requests() if r["method"] == "POST" and re.search(r"/(confirm|backup-start|install|update)$", r["path"])])
        ok("create_new_backup_opens_the_backup_step_and_asks_for_nothing", "Step 5 of 6 — Back Up Console" in s["text"] and s["back"] and n1 == n0 and js("!WZ.task&&!WZ.bt"), (n0, n1, s["text"][:400]))
        ok("create_new_backup_says_it_is_one_more_backup", "This makes a new backup beside your earlier ones." in s["text"] and "A verified backup is required" not in s["text"], s["text"][:400])
        rig.click("#wzBack"); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&wzBkState()==='ok'&&!$('wzNext').disabled", 600, "the review after Back")
        ok("create_new_backup_back_keeps_the_verified_review", look()["prim"][0].startswith("Update on Console"), look()["prim"])
        # ---- a backup that ends verified (the task's answers made at the helper's boundary: no Workbench runs here): Restart Console, the
        # console found and identified once in normal mode, then forward to Step 6 with the reviewed plan and its one button; Back shows the
        # review; nothing written or confirmed meanwhile
        os.makedirs(os.path.join(rig.t, "backups", "Second Copy"), exist_ok=True)
        rig.set_admit(False); rig.click("#wzBack"); wait("WZ.screen==='startup'", 30); nxt()
        wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&!!WZ.bk&&WZ.bk.state!=='checking'&&!$('wzNext').disabled", 600, "the review")
        nxt(); wait("WZ.screen==='backup'&&!WZ.bm&&!!$('wzBkDest')&&wzBkReady(WZ.bkPlace)&&!$('wzNext').disabled", 240, "Back Up Console with its folders")
        TID = "0f1e2d3c4b5a6978"; done = {"state": "complete", "two_copies": True, "primary": os.path.join(rig.t, "backups"), "archive": os.path.join(rig.t, "backups", "Second Copy"), "bytes": 535_000_000}
        bk = lambda **k: {"ok": True, "task": TID, "mode": "backup", "one_copy": False, **k}
        rig.rules([{"id": "bf-start", "method": "POST", "path": "/api/console/home/backup-start", "status": 200, "json": bk(state="waiting", final=False, alive=True), "times": 1},
                   {"id": "bf-run", "method": "POST", "path": "/api/console/home/backup-state", "status": 200, "json": bk(state="running", final=False, alive=True, progress={"done": 3, "total": 9}), "times": 2},
                   {"id": "bf-done", "method": "POST", "path": "/api/console/home/backup-state", "status": 200, "json": bk(state="complete", final=True, alive=True, result=done), "times": 100000}])
        w0 = len([r for r in rig.requests() if r["method"] == "POST" and re.search(r"/(confirm|install|update)$", r["path"])])
        nxt(); wait("!!$('wzBkResult')&&WZ.bt&&WZ.bt.final", 60, "the verified backup")
        s = screen("18c-backup-verified", primary="Restart Console", enabled=True)
        ok("backup_forward_verified_offers_restart", "Backup verified" in s["text"] and "Step 5 of 6" in s["text"], s["text"][:500])
        rig.set_admit(True)
        rig.rules([{"id": "bf-fin", "method": "POST", "path": "/api/console/home/backup-finish", "status": 200, "json": {"ok": True}, "times": 1},
                   {"id": "bf-rst", "method": "POST", "path": "/api/console/home/backup-state", "status": 200, "json": bk(state="complete", final=True, alive=False, restart=True, result=done), "times": 100000},
                   {"id": "bf-end", "method": "POST", "path": "/api/console/home/backup-end", "status": 200, "json": {"ok": True}, "times": 100}])
        nxt(); wait("WZ.screen==='ready'&&wzBkState()==='ok'&&!$('wzNext').disabled", 240, "the ready screen after the restart"); rig.rules([])
        s = screen("18d-ready-after-backup", primary="Update on Console", enabled=True)
        w1 = len([r for r in rig.requests() if r["method"] == "POST" and re.search(r"/(confirm|install|update)$", r["path"])])
        ok("backup_forward_goes_to_step6_ready", "Step 6 of 6" in s["text"] and "Ready to update" in s["text"] + s["title"] and "This is the same console, and the plan you reviewed has not changed." in s["text"]
           and "Choosing Update on Console makes these changes on this console." in s["text"] and w1 == w0 and not js("!!WZ.task||!!WZ.bt"), (w0, w1, s["text"][:700]))
        ok("backup_forward_heading_is_not_the_restart", "Restart" not in s["title"] and "Restart Console" not in " ".join(s["prim"]), (s["title"], s["prim"]))
        rig.click("#wzBack"); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&wzBkState()==='ok'&&!$('wzNext').disabled", 600, "the review after Back")
        ok("backup_forward_back_shows_the_review", look()["prim"][0].startswith("Update on Console") and "Step 4 of 6" in look()["text"], look()["text"][:300])
        # ---- Cancel while the installation runs, before the switch (a plan the console does not have yet: without HOME music)
        music(False); rig.set_delay(0.05); nxt(); wait("WZ.screen==='install'&&!!WZ.task&&!!WZ.task.run&&wzCanCancel()&&!!$('wzQuiet')&&!$('wzQuiet').disabled", 240, "Cancel during the installation")
        s = look(); shot("19-installing"); ok("cancel_offered_only_while_it_can_be_honored", s["quiet"] == "Cancel" and s["prim"] == [] and not s["back"], s)
        rig.click("#wzQuiet"); wait("!!WZ.task.result&&!WZ.task.verifying&&!PROC.hkpanel", 600, "the canceled result"); rig.set_delay(0)
        s = screen("20-canceled", back=False, primary="Done"); ok("cancel_shows_the_engines_outcome", result_kind() == "cancelled" and "Canceled before the new installation took effect" in s["text"] and "Recovery in Console Tools" in s["text"], (result_kind(), s["text"][:300]))
        good, t = recover("20b-canceled-recovered"); ok("cancel_attempt_recovered_through_its_own_confirmation", good, t)
        # ---- interrupted while writing: the engine's outcome, then recovery from Console Tools
        nxt(); wait("WZ.screen==='addons'", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&!$('wzNext').disabled", 600, "the review")
        rig.set_faults({"after": 6}); install_from_review(); rig.set_faults(None)
        s = screen("21-interrupted", back=False, primary="Done")
        ok("interrupt_shows_the_engines_outcome_and_recovery", result_kind() not in ("installed", "no-change") and "Recovery in Console Tools" in s["text"], (result_kind(), s["text"][:400]))
        good, t = recover("25-tools-recovered", shots=True); ok("interrupt_recovered_through_its_own_confirmation", good, t); ok("tools_back_returns_to_the_flow", js("WZ.mode==='real'&&WZ.screen==='console'"))
        # ---- a file damaged on its way: never a success
        nxt(); wait("WZ.screen==='addons'", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600)
        rig.set_faults({"corrupt": 40}); install_from_review(); rig.set_faults(None); s = screen("26-readback-failed", back=False, primary="Done")
        ok("readback_failure_is_never_a_success", result_kind() not in ("installed", "no-change") and "Installed and checked" not in s["text"], (result_kind(), s["text"][:400]))
        if js("!!$('wzToRecover')"): good, t = recover("26b-readback-recovered"); ok("readback_attempt_recovered", good, t)
        else: nxt(); time.sleep(0.4)
        # ---- Console Tools: verify (after a good installation), copy the saves, removal, task history
        if js("$('hkpanel').classList.contains('open')"): rig.click("#hkClose"); time.sleep(0.4)
        # ---- the console read while it is still under way: said (connected, what it does now, the time so far), its button says why it waits
        open_wizard(); wait("WZ.screen==='collection'&&!!$('wzNext')&&!$('wzNext').disabled", 240, "the files checked")
        rig.rules([{"id": "ins-hold", "method": "POST", "path": "/api/console/home/inspect", "hold": "ins", "times": 1}])
        nxt(); wait("WZ.screen==='console'&&WZ.reading&&!!$('wzConPhase')", 120, "the console check under way"); time.sleep(1.2)
        s = look(); shot("02b-console-checking")
        ok("console_check_shows_its_state_and_why_next_waits", "Connected — checking your console" in s["text"] and "can take a minute or two" in s["text"] and re.search(r"\d+ s|\d+:\d\d", s["text"]) is not None
           and s["prim"] == ["Checking Console… (off)"], (s["prim"], s["text"][:500]))
        rig.release("ins"); rig.rules([]); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!$('wzNext').disabled", 120, "the console read"); nxt()
        wait("WZ.screen==='addons'", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt()
        wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&!$('wzNext').disabled", 600, "the review")
        # ---- the console's menu not on the TV when the change is chosen (the stand-in's menu, kept beside its folder as the console keeps
        # it in memory): a game open is checked a few times, then said, with nothing written and the game never ended; Try Again keeps the
        # reviewed plan and its backup, checks everything again and, while the menu is still starting, waits for it; one confirmation each
        menu_f = rig.standin + ".fake-menu.json"
        def set_menu(**m):
            d = json.load(open(menu_f, encoding="utf-8")); d.update(menu=False, manager=True, mark=False, by=None, token=None); d.pop("screen", None); d.pop("starting", None); d.update(m)
            json.dump(d, open(menu_f, "w", encoding="utf-8"))
        posts = lambda: [r["path"].rsplit("/", 1)[1] for r in rig.requests() if r["method"] == "POST" and re.search(r"/(confirm|install|update)$", r["path"])]
        ok("menu_stand_in_kept_beside_its_folder", os.path.isfile(menu_f), menu_f)
        set_menu(screen="game"); p0 = len(posts())
        nxt(); wait("!!$('wzMenuWait')||(!!WZ.task&&!!WZ.task.result)", 120, "the wait for the menu"); s = look(); shot("21b-menu-game-open")
        mw = s["text"]
        wait("WZ.screen==='install'&&!!WZ.task&&!!WZ.task.result&&!WZ.task.verifying&&!PROC.hkpanel", 240, "the refusal"); s = screen("21c-menu-game-refused", back=False, primary="Try Again", enabled=True)
        p1 = posts(); mf = json.load(open(menu_f, encoding="utf-8"))
        ok("menu_game_open_is_said_while_waiting", "A game is open on the console. Close it and go back to the console's menu." in mw, mw[:500])
        ok("menu_game_open_refused_with_nothing_changed", result_kind() == "refused" and js("WZ.task.result.result.changed===false&&WZ.task.result.result.retry===true")
           and "A game is open on the console. Close it and go back to the console's menu, then try again. Nothing was changed." in s["text"], (result_kind(), s["text"][:600]))
        ok("menu_game_never_ended_or_paused", mf.get("screen") == "game" and mf.get("manager") is True and not mf.get("mark"), mf)
        ok("menu_refusal_one_confirmation", p1[p0:].count("confirm") == 1 and len([x for x in p1[p0:] if x in ("install", "update")]) == 1, p1[p0:])
        set_menu(starting=4)
        nxt(); wait("!!$('wzMenuWait')&&/isn.t on the TV yet/.test($('wzMenuWait').textContent)", 120, "the wait for a starting menu"); shot("21d-menu-starting-wait")
        mw = look()["text"]; install_done = "WZ.screen==='install'&&!!WZ.task&&!!WZ.task.result&&!WZ.task.verifying&&!PROC.hkpanel&&!!$('wzNext')"
        wait(install_done, 600, "the result"); p2 = posts()
        ok("menu_starting_is_waited_for", "The console's menu isn't on the TV yet. Classic Cart Studio waits for it." in mw, mw[:500])
        ok("tools_setup_installed", result_kind() == "installed", result_kind())
        ok("menu_try_again_one_confirmation_same_plan", p2[len(p1):].count("confirm") == 1 and len([x for x in p2[len(p1):] if x in ("install", "update")]) == 1, p2[len(p1):])
        nxt(); time.sleep(0.4)
        open_wizard(); wait("WZ.screen==='collection'&&!$('wzNext').disabled", 240); nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok", 120)
        rig.click("#wzTools"); wait("WZ.mode==='tools'&&WZ.screen==='tools'&&!!WZ.target&&WZ.target.ok", 120)
        s = screen("27-tools", primary="Continue", enabled=True); ok("tools_title_and_tasks", s["title"] == "Console Tools" and all(x in s["text"] for x in ("Verify the Installation", "Copy the Console’s Saves", "Remove from Console", "Recover an Interrupted Installation", "Task History")), s["text"][:500])
        rig.click("input[name='wzTool'][value='verify']"); nxt(); wait("WZ.screen==='t-verify'", 30); screen("28-tools-verify", primary="Verify"); nxt(); wait("!!(WZ.ts&&WZ.ts.result)", 300)
        s = screen("29-tools-verified", back=False, primary="Done"); ok("tools_verify", "every file checked" in s["text"], s["text"][:300]); ok("tools_result_offers_only_done", not js("!!$('wzQuiet')")); nxt(); wait("WZ.screen==='tools'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 120, "the console read again")
        rig.click("input[name='wzTool'][value='export']"); nxt(); wait("WZ.screen==='t-export'", 30); nxt(); wait("!!(WZ.ts&&WZ.ts.result)", 300)
        s = screen("30-tools-export", back=False, primary="Done"); ok("tools_copy_saves", js("WZ.ts.result.event==='result'"), s["text"][:300]); nxt(); wait("WZ.screen==='tools'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 120, "the console read again")
        rig.click("input[name='wzTool'][value='remove']"); nxt(); wait("WZ.screen==='t-remove'", 30); screen("31-tools-remove", primary="Review Removal"); nxt(); wait("!!(WZ.ts&&WZ.ts.review)", 300)
        s = screen("32-tools-remove-reviewed", primary="Remove from Console"); ok("tools_removal_reviewed_first", "Removes:" in s["text"] and "Keeps:" in s["text"], s["text"][:400])
        nxt(); wait("!!(WZ.ts&&WZ.ts.confirm)", 120); screen("33-tools-remove-confirm", primary="Confirm Removal"); nxt(); wait("!!(WZ.ts&&WZ.ts.result)&&!PROC.hkpanel", 300)
        s = screen("34-tools-removed", back=False, primary="Done"); ok("tools_removal_through_its_confirmation", "Removed and checked" in s["text"], s["text"][:300]); ok("tools_removal_keep_box_locked_after_it_ran", js("$('pKeep').disabled")); nxt(); wait("WZ.screen==='tools'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 120, "the console read again")
        rig.click("input[name='wzTool'][value='history']"); nxt(); wait("WZ.screen==='t-history'&&!!WZ.ts&&!!WZ.ts.tasks", 60)
        s = screen("35-tools-history", primary="Done"); ok("tools_task_history", js("WZ.ts.tasks.length") >= 3 and js("document.querySelectorAll('#wzHistory [data-wztask]').length") >= 3, s["text"][:300])
        rig.click("#wzHistory [data-wztask]"); wait("$('collm').classList.contains('open')", 30); ok("tools_history_opens_task_details", "Task Details" in js("$('collTitle').textContent")); rig.click("#tdClose"); time.sleep(0.3)
        nxt(); wait("WZ.screen==='tools'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 120, "the console read again"); rig.click("#wzBack"); wait("WZ.mode==='real'&&WZ.screen==='console'", 60)
        # ---- the Super NES Classic through the same flow
        rig.set_console(system="snes-usa", board="dp-shvc", region="USA", hwid="sim-ROUTE-SNES"); rig.click("#wzConAgain"); wait("!!WZ.target&&WZ.target.ok&&!WZ.reading&&WZ.target.label.indexOf('snes')>=0", 120, "the Super NES Classic")
        s = screen("36-console-snes", primary="Next: Options", enabled=True)
        ok("models_snes_identified_and_change_said", re.fullmatch(r"Install on SNES Classic \(\d+\)", s["title"]) is not None and "A different console is connected now" in s["text"], (s["title"], s["text"][:300]))
        nxt(); wait("WZ.screen==='addons'", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600)
        s = screen("37-review-snes", primary="Install on Console"); ok("models_snes_review", "The 21 built-in games" in s["text"], s["text"][:500])
        install_from_review(); s = screen("38-installed-snes", back=False, primary="Done")
        ok("models_snes_installed_and_verified", result_kind() == "installed" and "every file checked" in s["text"] and re.fullmatch(r"Install on SNES Classic \(\d+\)", s["title"]) is not None, (result_kind(), s["title"]))
        nxt(); time.sleep(0.4)
        # ---- View Connected Console (My Collections): no collection, plan or backup check; the console's own answers in groups, read only;
        # Refresh reads another console connected since as itself; the window fits a narrow width
        if js("$('hkpanel').classList.contains('open')"): rig.click("#hkClose"); time.sleep(0.4)
        writes = lambda: len([r for r in rig.requests() if r["method"] == "POST" and re.search(r"/(confirm|backup-start|backup-status|install|update|uninstall|recover|plan|check)$", r["path"])])
        w0 = writes(); js("(window.__cvwTask0=WZ.task, 1)"); rig.click("#collBtn"); wait("!$('collMenu').hidden&&!!$('mConsoleView')&&!$('mConsoleView').hidden", 30, "the menu's View Connected Console")
        rig.click("#mConsoleView"); wait("$('collm').classList.contains('open')&&!!CVW.s&&CVW.s.phase==='done'", 300, "the console view")
        cv = lambda: js("$('cvw').innerText"); t = cv(); shot("39-console-view")
        ok("view_console_reads_the_console_and_its_setup", js("$('collTitle').textContent") == "Connected Console" and "Connected. Read just now." in t and "CCS HOME" in t and "Installed" in t and "Console storage" in t, t[:600])
        kv = js("(()=>{ const o={}; document.querySelectorAll('#cvwSetup dt').forEach(d=>{ o[d.textContent]=d.nextElementSibling.textContent; }); return JSON.stringify(o); })()")
        kv = json.loads(kv) if isinstance(kv, str) else {}
        ok("view_console_says_what_starts_at_power_on_once", kv.get("Add-ons", "").startswith("This console has") and kv.get("At power on") and kv["At power on"] not in kv.get("Add-ons", ""), kv)
        ok("view_console_lists_the_games_once_in_groups", js("[...document.querySelectorAll('#cvw .cvwgrp')].map(d=>d.dataset.g).join(',')") == "home,other,stock"
           and js("document.querySelectorAll('#cvw .cvwgrp[data-g=stock] li').length") == 1 and "A built-in game" in t and "A game Hakchi added" in t, t[:900])
        # the installation that ended before (kept until the wizard opens again) is still the same one: the view started none
        ok("view_console_changes_nothing_and_needs_no_plan", writes() == w0 and js("WZ.task===window.__cvwTask0"), (w0, writes()))
        rig.click("#cvwQ"); rig.ed.js("(()=>{ const q=$('cvwQ'); q.value='hakchi'; q.dispatchEvent(new Event('input')); })()"); time.sleep(0.3)
        ok("view_console_search_filters_the_list", js("[...document.querySelectorAll('#cvw .cvwgrp li')].filter(l=>!l.hidden).every(l=>l.dataset.t.includes('hakchi'))")
           and js("[...document.querySelectorAll('#cvw .cvwgrp')].filter(d=>!d.hidden).map(d=>d.dataset.g).join(',')") == "other", cv()[:400])
        rig.set_console(system="nes-usa", board="dp-nes", region="USA", hwid="sim-ROUTE-VIEW"); rig.click("#cvwRefresh")
        wait("!!CVW.s&&CVW.s.phase==='done'", 300, "the console view again"); t = cv()
        ok("view_console_refresh_reads_another_console_as_itself", "A different console is connected now. This shows what it has." in t and "Connected. Read just now." in t, t[:400])
        ed.call("Emulation.setDeviceMetricsOverride", {"width": 390, "height": 844, "deviceScaleFactor": 2, "mobile": True}); time.sleep(1.2); shot("39b-console-view-narrow")
        # (a narrow window shows dialogs as bottom sheets whose button row reaches the sheet's edges by design: what counts is that nothing
        # reaches past the sheet, which itself is inside the window, and that nothing in it scrolls sideways)
        fit = ("(()=>{ const m=$('collm').querySelector('.mbox'), b=m.getBoundingClientRect(), out=[...m.querySelectorAll('*')].filter(e=>{ const r=e.getBoundingClientRect(); return r.width>0&&(r.left<b.left-1||r.right>b.right+1); });"
               " const side=[m,...m.querySelectorAll('*')].filter(e=>e.scrollWidth>e.clientWidth+1&&/auto|scroll/.test(getComputedStyle(e).overflowX));"
               " return JSON.stringify({w:innerWidth, box:[b.left,b.right], out:out.slice(0,6).map(e=>e.tagName+'#'+e.id+'.'+e.className), side:side.slice(0,6).map(e=>e.tagName+'#'+e.id+'.'+e.className)}); })()")
        f = json.loads(js(fit))
        ok("view_console_fits_a_narrow_window", f["box"][0] >= -1 and f["box"][1] <= f["w"] + 1 and not f["out"] and not f["side"], f)
        ed.call("Emulation.clearDeviceMetricsOverride", {}); time.sleep(0.8); rig.click("#cvwClose"); wait("!$('collm').classList.contains('open')", 30)
        rig.set_console(system="nes-usa", board="dp-nes", region="USA", hwid="sim-ROUTE-NES2")
        # ---- a console that needs preparation first (another Hakchi setup): refused with its one guided action; nothing goes on
        rig.set_console(hakchi="v1.0.3-111"); open_wizard(); wait("WZ.screen==='collection'&&!$('wzNext').disabled", 240); nxt()
        wait("WZ.screen==='console'&&!!WZ.target&&!WZ.target.ok&&!WZ.reading", 120, "the refused console"); s = screen("38b-console-needs-preparation", primary="Next: Options", enabled=False)
        ok("console_needing_preparation_says_what_to_do", "This console cannot be used" in s["text"] and "Hakchi2 CE 3.9.3" in s["text"] and js("!!document.querySelector('#wzConBad a[href*=\"Hakchi2-CE/releases\"]')"), s["text"][:400])
        rig.set_console(hakchi="v1.0.4-126"); rig.click("#wzConAgain"); wait("!!WZ.target&&WZ.target.ok&&!WZ.reading", 120, "the console after its update")
        ok("console_read_again_after_preparation", js("!$('wzNext').disabled"))
        # ---- a read that ends without the console's answer: said as not read (no verdict on the console, no preparation advice), the
        #      run's own plain reason or the general one; Check Again never shows that failure beside its own check, and reads the console
        for code, text, shown in (("helper-failed", "Classic Cart Studio could not start the part of it that talks to the console, so the console was not reached and nothing on it was changed.", True),
                                  ("worker-start", "The console operation could not start: OSError: [WinError 4551] test", False)):
            rig.rules([{"id": "nr-" + code, "method": "POST", "path": "/api/console/home/inspect", "status": 500, "json": {"ok": False, "code": code, "error": text}, "times": 1}])
            rig.click("#wzConAgain"); wait("WZ.screen==='console'&&!!WZ.target&&!WZ.target.ok&&!WZ.reading&&!WZ.idBusy", 120, "the read without an answer")
            s = screen("38c-console-not-read-" + code, primary="Next: Options", enabled=False); rig.rules([])
            nr = js("(($('wzConNotRead')||{}).innerText||'')")   # the read's own message: no verdict on the console (the first-time path beside it is general guidance)
            ok("console_not_read_" + code.replace("-", "_") + "_said_plainly", "The console could not be read" in nr and (text in nr if shown else ("The check could not run. Try again." in nr and "OSError" not in s["text"]))
               and "cannot be used" not in s["text"] and "Prepare Console" not in nr and js("!$('wzConBad')&&!!$('wzConNotRead')"), nr[:500])
        js("window.__both=false; window.__mo&&window.__mo.disconnect(); window.__mo=new MutationObserver(()=>{ const b=$('hkBody'); if(b&&b.querySelector('#wzConNotRead,#wzConBad')&&/Checking the console/.test(b.innerText)) window.__both=true; }); window.__mo.observe($('hkpanel'),{subtree:true,childList:true,characterData:true}); true")
        rig.click("#wzConAgain"); wait("!!WZ.target&&WZ.target.ok&&!WZ.reading&&!WZ.idBusy", 120, "the console read after the failed read")
        ok("console_check_again_never_shows_the_old_failure_beside_its_check", js("window.__mo.disconnect(); window.__both===false") and js("!$('wzNext').disabled")); rig.click("#wzQuiet"); time.sleep(0.4)
        # ---- practice: every situation and practice run, apart from the real flow
        open_wizard(); wait("WZ.screen==='collection'&&!$('wzNext').disabled", 240); nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok", 120)
        nxt(); wait("WZ.screen==='addons'", 30); rig.click("#thBtn"); wait("TH.open", 10); rig.click("#thOpt-box-art-showcase"); wait("CONSOLE.theme==='box-art-showcase'&&!TH.open", 10)
        rig.click("#wzBack"); wait("WZ.screen==='console'", 30)
        before = [r for r in rig.requests() if r["method"] == "POST"]; nb = len(before)
        rig.click("#wzPractice"); wait("WZ.mode==='practice'&&WZ.screen==='p-intro'&&document.querySelectorAll(\"input[name='wzProfile']\").length>0", 60)
        s = screen("39-practice-intro", back=False, primary="Next: Options", enabled=True)
        ok("practice_has_its_own_title_and_boundary", s["title"] == "Practice: Install on Console" and "does not connect to or change a real console" in s["text"] and s["quiet"] == "Exit Practice", (s["title"], s["quiet"]))
        profiles = json.loads(js("JSON.stringify([...document.querySelectorAll(\"input[name='wzProfile']\")].map(x=>x.value))"))
        scenarios = json.loads(js("JSON.stringify([...document.querySelectorAll(\"input[name='wzScenario']\")].map(x=>x.value))"))
        runs = [("hakchi-ready", sc) for sc in scenarios] + [(p, "first-install") for p in profiles if p != "hakchi-ready"]
        outcomes = {}
        for i, (prof, sc) in enumerate(runs):
            if i: rig.click("#wzBack"); wait("WZ.screen==='p-review'", 60); rig.click("#wzBack"); wait("WZ.screen==='startup'", 30); rig.click("#wzBack"); wait("WZ.screen==='addons'", 30); rig.click("#wzBack"); wait("WZ.screen==='p-intro'", 30)
            rig.click(f"input[name='wzProfile'][value='{prof}']"); rig.click(f"input[name='wzScenario'][value='{sc}']"); nxt(); wait("WZ.screen==='addons'", 300, "practice options")
            if i == 0:
                screen("40-practice-addons", primary="Next: Startup"); pp = json.loads(js(PICK))
                ok("practice_theme_choice_starts_on_its_own", pp["theme"] is None and pp["name"] != "Box Art Showcase", pp)
                rig.click("#thBtn"); wait("TH.open", 10); rig.click("#thOpt-adventure-map"); wait("CONSOLE.theme==='adventure-map'", 10)
            nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='p-review'&&WZ.rv&&(WZ.rv.state==='ready'||WZ.rv.state==='failed')", 600, "practice review")
            if i == 0:
                s = screen("41-practice-review", primary="Rehearse", enabled=True)
                ok("practice_review_shows_its_own_theme", "Adventure Map" in s["text"] and "Box Art Showcase" not in s["text"], s["text"][:900])
            if not js("!$('wzNext').disabled"): outcomes[f"{prof}/{sc}"] = "no-plan"; continue
            nxt(); wait("WZ.screen==='p-run'&&!!CONSOLE.result&&!PROC.hkpanel", 600, "the practice run")
            if i == 0: screen("42-practice-result", primary="Exit Practice")
            t = look()["text"]; outcomes[f"{prof}/{sc}"] = js("(CONSOLE.result.result&&CONSOLE.result.result.install&&CONSOLE.result.result.install.result)||CONSOLE.result.event") + ("+rehearsal" if "This was a rehearsal" in t and "SIMULATION" in t else "")
        notes["practice"] = outcomes
        ok("practice_every_situation_and_run", len(outcomes) == len(runs) and all(v.endswith("+rehearsal") for v in outcomes.values()), outcomes)
        posts = [r["path"] for r in rig.requests() if r["method"] == "POST"][nb:]
        ok("practice_never_writes_or_confirms_a_real_console", not any(p.rsplit("/", 1)[-1] in ("install", "update", "uninstall", "recover", "confirm", "export", "inspect", "check", "verify") for p in posts), posts)
        nxt(); wait("WZ.mode==='real'&&WZ.screen==='console'", 60); s = look()
        ok("practice_exit_returns_with_nothing_carried", s["title"].startswith("Install on") and js("!WZ.task&&!WZ.rv&&!CONSOLE.result&&CONSOLE.theme==='box-art-showcase'"), (s["title"], js("JSON.stringify({c:!!WZ.confirm, rv:!!WZ.rv})")))
        wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!!$('wzNext')&&!$('wzNext').disabled", 120, "the real console read again")
        nxt(); wait("WZ.screen==='addons'", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600)
        t9 = look()["text"]; c9 = json.loads(js("JSON.stringify((NHP.result&&NHP.result.manifest&&NHP.result.manifest.configuration)||null)"))
        ok("practice_real_review_is_the_real_consoles", "This plan against the checked console" in t9 and "SIMULATION" not in t9 and "Box Art Showcase" in t9 and "Adventure Map" not in t9
           and c9 and c9["theme_default"] == "box-art-showcase" and isinstance(c9["theme_apply"], int), (c9, t9[:600]))
        # ---- late: an answer that arrives after its mode, example or request has changed changes nothing (each against the same clicks
        # with the answer on time, which give the example's own add-ons: CCS Nucleus opening straight away for with-nucleus)
        ST = ("JSON.stringify({mode:WZ.mode, screen:WZ.screen, prefilled:CONSOLE.prefilled, addons:CONSOLE.addons, addonsNow:CONSOLE.addonsNow, preflight:!!CONSOLE.preflight,"
              " target:WZ.target&&{ok:WZ.target.ok, label:WZ.target.label, at:WZ.target.at}, task:!!WZ.task, busy:WZ.busy})")
        st = lambda: json.loads(js(ST))
        shown = lambda: json.loads(js("JSON.stringify({choice:(document.querySelector(\"input[name='cStart']:checked\")||{}).value||null, nucleus:CONSOLE.addons.nucleus})"))
        posts_to = lambda *names: [r["path"] for r in rig.requests() if r["method"] == "POST" and r["path"].rsplit("/", 1)[-1] in names]
        def app_finished(t=90):   # the app's own answer: the read that was let go has finished there (no console operation running)
            end = time.time() + t
            while time.time() < end:
                if not json.loads(js("capi('/api/console/home/status').then(r=>JSON.stringify(!!(r.console&&r.console.busy)))")): return True
                time.sleep(0.5)
            return False
        def held(rule, t=60):   # the held request has reached the app's boundary
            end = time.time() + t
            while time.time() < end:
                if any(r.get("rule") == rule for r in rig.requests()): return True
                time.sleep(0.2)
            return False
        WRITE_OPS = ("install", "update", "uninstall", "recover", "confirm"); nw = len(posts_to(*WRITE_OPS))
        rig.click("#wzBack"); wait("WZ.screen==='startup'", 30); rig.click("#wzBack"); wait("WZ.screen==='addons'", 30); rig.click("#wzBack")
        wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 120); real0 = st()
        # the same clicks with every answer on time: the example's own add-ons
        rig.click("#wzPractice"); wait("WZ.mode==='practice'&&WZ.screen==='p-intro'&&document.querySelectorAll(\"input[name='wzProfile']\").length>0", 60)
        rig.click("input[name='wzProfile'][value='hakchi-ready']"); rig.click("input[name='wzProfile'][value='with-nucleus']")
        nxt(); wait("WZ.screen==='addons'", 300, "the example's options"); c1 = st(); nxt(); wait("WZ.screen==='startup'", 30); c2 = shown()
        ok("late_control_example_options_are_its_own", c1["addons"]["nucleus"] == "direct" and (c1["addonsNow"] or {}).get("nucleus") == "direct" and c2 == {"choice": "keep", "nucleus": "direct"}, (c1, c2))
        rig.click("#wzBack"); wait("WZ.screen==='addons'", 30); rig.click("#wzBack"); wait("WZ.screen==='p-intro'", 30); rig.click("#wzQuiet")
        wait("WZ.mode==='real'&&WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 120)
        # a real console read still on its way when Practice is entered: it finishes in the app, and changes neither the example's
        # choices nor the console the real flow acts on
        rig.rules([{"id": "late-inspect", "method": "POST", "path": "/api/console/home/inspect", "hold": "late-inspect"}])
        rig.click("#wzConAgain"); wait("WZ.reading", 60, "the real read on its way")
        rig.click("#wzPractice"); wait("WZ.mode==='practice'&&WZ.screen==='p-intro'&&document.querySelectorAll(\"input[name='wzProfile']\").length>0", 60)
        rig.click("input[name='wzProfile'][value='hakchi-ready']"); rig.click("input[name='wzProfile'][value='with-nucleus']")
        rig.release("late-inspect"); fin = app_finished(); time.sleep(2.5); s1 = st()
        nxt(); wait("WZ.screen==='addons'", 300, "the example's options"); s2 = st(); shot("49-late-real-read-practice-options"); nxt(); wait("WZ.screen==='startup'", 30); s3 = shown()
        ok("late_real_read_after_practice_entry_changes_nothing", fin and not s1["prefilled"] and s1["addonsNow"] is None and (s1["target"] or {}).get("at") == (real0["target"] or {}).get("at")
           and s2["addons"]["nucleus"] == "direct" and (s2["addonsNow"] or {}).get("nucleus") == "direct" and s3 == {"choice": "keep", "nucleus": "direct"}, (fin, s1, s2, s3))
        # an example's check still on its way: the busy dialog covers the example choices, so no other example can be chosen meanwhile and
        # clicks and keys start nothing; the check's own answer then leads on to that example's options
        rig.click("#wzBack"); wait("WZ.screen==='addons'", 30); rig.click("#wzBack"); wait("WZ.screen==='p-intro'", 30)
        rig.click("input[name='wzProfile'][value='hakchi-ready']"); rig.click("input[name='wzProfile'][value='with-nucleus']"); npf = len(posts_to("preflight"))
        rig.rules([{"id": "late-pf", "method": "POST", "path": "/api/console/home/preflight", "hold": "late-pf"}]); nxt(); h1 = held("late-pf", 300)
        cover = json.loads(js("(()=>{const r=document.querySelector(\"input[name='wzProfile'][value='hakchi-ready']\").getBoundingClientRect(), e=document.elementFromPoint(r.x+r.width/2, r.y+r.height/2), b=$('wzBusy');"
                              " return JSON.stringify({busy:!!b&&!b.hidden, label:($('wzBusyT')||{}).textContent||'', covered:!!b&&b.contains(e), inert:!!$('hkBody').inert&&!!$('hkFoot').inert})})()"))
        shot("50-late-example-check-busy"); rig.key("Enter"); rig.key(" "); time.sleep(0.5)
        s4 = st(); pick = js("(document.querySelector(\"input[name='wzProfile']:checked\")||{}).value||null"); npf1 = len(posts_to("preflight"))
        rig.release("late-pf"); wait("WZ.screen==='addons'&&!WZ.bm", 300, "the example's options after its check"); s5 = st(); nxt(); wait("WZ.screen==='startup'", 30); s6 = shown()
        ok("late_example_check_holds_the_example_choices", h1 and cover["busy"] and cover["label"] == "Preparing the example console…" and cover["covered"] and cover["inert"] and pick == "with-nucleus"
           and s4["screen"] == "p-intro" and npf1 == npf + 1 and s5["addons"]["nucleus"] == "direct" and (s5["addonsNow"] or {}).get("nucleus") == "direct" and s6 == {"choice": "keep", "nucleus": "direct"},
           (h1, cover, pick, npf1 - npf, s4, s5, s6))
        # an example's check still on its way when the wizard is closed (the title bar's close stays available while the busy dialog shows):
        # the session ends, the real choices are restored as Exit Practice restores them, and the late answer changes nothing
        rig.click("#wzBack"); wait("WZ.screen==='addons'", 30); rig.click("#wzBack"); wait("WZ.screen==='p-intro'", 30)
        rig.click("input[name='wzProfile'][value='hakchi-ready']"); rig.click("input[name='wzProfile'][value='with-nucleus']")   # another example and back: checked again
        rig.rules([{"id": "late-pf2", "method": "POST", "path": "/api/console/home/preflight", "hold": "late-pf2"}]); nxt(); h2 = held("late-pf2", 300)
        rig.click("#hkClose"); wait("!$('hkpanel').classList.contains('open')&&!WZ.on&&!WZ.bm", 30, "the wizard closed"); rig.release("late-pf2"); time.sleep(3.0); s7 = st()
        ok("late_example_check_after_the_wizard_closed_changes_nothing", h2 and s7["mode"] == "real" and s7["prefilled"] == real0["prefilled"] and s7["addons"] == real0["addons"]
           and s7["addonsNow"] == real0["addonsNow"] and not s7["preflight"] and js("!WZ.on&&!WZ.bm&&!$('hkpanel').classList.contains('open')"), (h2, s7, real0))
        ok("late_answers_never_reach_real_write_authority", len(posts_to(*WRITE_OPS)) == nw and not js("!!WZ.task"), posts_to(*WRITE_OPS)[nw:]); rig.rules([])
        open_wizard(); wait("WZ.screen==='collection'&&!$('wzNext').disabled", 240); nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 120, "the real console again")
        # ---- watch: the Console screen keeps the connection current after the console was identified, on its own (no Check Again):
        # gone -> said, Next waits, the choices stay; back -> identified freshly; another device -> that console identified. NES and SNES
        NOT_CONNECTED = {"schema": "ccs-connection-assessment/1", "state": "NotConnected", "usable": False, "repair": "None", "title": "No console is connected.",
                         "detail": "", "person_steps": [], "ignored": [], "wait_and_recheck": True, "console": None}
        def plugged(n): return {"schema": "ccs-connection-assessment/1", "state": "Ready", "usable": True, "repair": "None", "title": "The console is connected.", "detail": "",
                                "person_steps": [], "ignored": [], "wait_and_recheck": False,
                                "console": {"instance_id": "USB\\VID_1F3A&PID_EFE8\\TEST000" + str(n), "service": "usbrndis", "provider": "Microsoft", "inf": "netrndis.inf", "problem_code": 0}}
        conn_gets = lambda: len([r for r in rig.requests() if r["method"] == "GET" and r["path"] == "/api/console/connection"])
        rig.connection(plugged(1)); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 120)
        def away_and_back(name, n, model):
            nxt(); wait("WZ.screen==='addons'", 30); rig.click("#cHakchi"); pick = js("CONSOLE.hakchi"); rig.click("#wzBack"); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok", 60)
            ni = len(posts_to("inspect")); rig.connection(NOT_CONNECTED)
            wait("WZ.screen==='console'&&!WZ.target&&!!$('cnStatus')&&$('wzNext').disabled", 20, "the disconnection noticed")
            s = screen(name + "-gone", primary="Next: Options", enabled=False); gone = "No console is connected." in s["text"] and not js("!!$('wzConOk')") and s["title"] == "Install on Console"
            rig.connection(plugged(n)); wait("!!WZ.target&&WZ.target.ok&&!WZ.reading&&!$('wzNext').disabled", 30, "the console back")
            s = screen(name + "-back", primary="Next: Options", enabled=True); fresh = len(posts_to("inspect")) > ni and re.fullmatch(model, s["title"]) is not None
            nxt(); wait("WZ.screen==='addons'", 30); kept = js("CONSOLE.hakchi") == pick and js("$('cHakchi').checked") == pick; rig.click("#wzBack"); wait("WZ.screen==='console'", 30)
            ok(f"watch_{name}_gone_said_back_identified_freshly_choices_kept", gone and fresh and kept, (gone, fresh, kept, s["text"][:300]))
        def other_console(name, n, model, **ident):
            rig.set_console(**ident); rig.connection(plugged(n))
            wait("!!WZ.target&&WZ.target.ok&&!WZ.reading&&WZ.target.label.indexOf(%s)>=0" % json.dumps("(" + ident["system"] + ","), 30, "the other console identified")
            s = screen(name, primary="Next: Options", enabled=True)
            ok(f"watch_{name}_identified_without_check_again", re.fullmatch(model, s["title"]) is not None and "A different console is connected now" in s["text"], (s["title"], s["text"][:300]))
        # the title names the console as this PC knows it (console_names: its kind and number, or a name the person gave it)
        away_and_back("51-watch-nes", 1, r"Install on NES Classic \(\d+\)")
        other_console("52-watch-nes-to-snes", 2, r"Install on SNES Classic \(\d+\)", system="snes-usa", board="dp-shvc", region="USA", hwid="sim-ROUTE-WSNES")
        away_and_back("53-watch-snes", 2, r"Install on SNES Classic \(\d+\)")
        other_console("54-watch-snes-to-nes", 1, r"Install on NES Classic \(\d+\)", system="nes-usa", board="dp-nes", region="USA", hwid="sim-ROUTE-WNES")
        # a review and a confirmation made for it do not outlast the console they were made for; the old confirmation is refused by the app
        nxt(); wait("WZ.screen==='addons'", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'&&!$('wzNext').disabled", 600, "the review")
        old = json.loads(js("(()=>{ const rv=WZ.rv, st=WZ.target.state||{}, op=st.in_use||(st.games_copies||[]).length?'update':'install'; return hkPost('/api/console/home/confirm',{operation:op, plan_hash:rv.plan.hash,"
                            " reviewed:rv.check.auto_shutdown.token}).then(r=>JSON.stringify({c:r.confirmation||null, plan:rv.plan.hash, op, ok:!!r.ok})); })()"))
        rig.connection(NOT_CONNECTED); wait("WZ.screen==='console'&&!WZ.task&&!WZ.rv&&!WZ.target&&$('wzNext').disabled", 20, "the review withdrawn")
        s = screen("55-watch-review-withdrawn", primary="Next: Options", enabled=False)
        rig.connection(plugged(1)); wait("!!WZ.target&&WZ.target.ok&&!WZ.reading&&!$('wzNext').disabled", 30, "the console back")
        refused = json.loads(js("hkPost('/api/console/home/%s',{plan_hash:%s, confirmation:%s}).then(r=>JSON.stringify({ok:!!r.ok, code:r.code||null, status:r.status||null}))"
                                % (old["op"], json.dumps(old["plan"]), json.dumps(old["c"]))))
        nxt(); wait("WZ.screen==='addons'", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600, "a new review"); s2 = look()
        ok("watch_stale_review_and_confirmation_not_reused", old["ok"] and "No console is connected." in s["text"] and not refused["ok"] and refused["status"] in (403, 409)
           and not js("!!WZ.task") and not s2["prim"][0].startswith("Confirm"), (old["ok"], refused, s2["prim"]))
        # one check at a time every few seconds while the screen is shown; not multiplied by Back/Forward or by closing and opening again;
        # none once it is closed; an answer that arrives after its screen was left changes nothing
        rig.click("#wzBack"); wait("WZ.screen==='startup'", 30); rig.click("#wzBack"); wait("WZ.screen==='addons'", 30); rig.click("#wzBack")
        wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 60); time.sleep(1.0); g = conn_gets(); time.sleep(11); g1 = conn_gets() - g
        for _ in range(3): rig.click("#wzBack"); wait("WZ.screen==='collection'&&!$('wzNext').disabled", 240); nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok", 60)
        time.sleep(1.0); g = conn_gets(); time.sleep(11); g2 = conn_gets() - g
        rig.click("#wzQuiet"); time.sleep(1.0); g = conn_gets(); time.sleep(8); g3 = conn_gets() - g
        open_wizard(); wait("WZ.screen==='collection'&&!$('wzNext').disabled", 240); nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 120)
        time.sleep(1.0); g = conn_gets(); time.sleep(11); g4 = conn_gets() - g
        rig.rules([{"id": "old-conn", "method": "GET", "path": "/api/console/connection", "hold": "old-conn"}]); h3 = held("old-conn", 15)
        rig.click("#wzBack"); wait("WZ.screen==='collection'", 30); rig.connection(NOT_CONNECTED); rig.release("old-conn"); time.sleep(2.5)
        stale_ignored = js("WZ.screen==='collection'&&!!WZ.target&&WZ.target.ok")
        rig.connection(plugged(1)); rig.rules([])
        ok("watch_checks_bounded_stop_when_closed_and_old_answers_ignored", 1 <= g1 <= 3 and 1 <= g2 <= 3 and g3 == 0 and 1 <= g4 <= 3 and h3 and stale_ignored, (g1, g2, g3, g4, h3, stale_ignored))
        notes["watch_connection_checks_per_11s"] = [g1, g2, g3, g4]
        wait("!$('wzNext').disabled", 240); nxt(); wait("WZ.screen==='console'&&!!WZ.target&&WZ.target.ok&&!WZ.reading", 120)
        nxt(); wait("WZ.screen==='addons'", 30); nxt(); wait("WZ.screen==='startup'", 30); nxt(); wait("WZ.screen==='review'&&WZ.rv&&WZ.rv.state==='ready'", 600, "the review")
        # ---- layout: narrow, short, 200% and long text
        rig.click("#wzBack"); wait("WZ.screen==='startup'", 30); rig.click("#wzBack"); wait("WZ.screen==='addons'", 30)
        def view(w, h, sc, name):
            ed.call("Emulation.setDeviceMetricsOverride", {"width": w, "height": h, "deviceScaleFactor": sc, "mobile": w < 500}); time.sleep(1.2); js("wzDraw(true); 1"); time.sleep(0.5)
            return screen(name, primary="Next: Startup")
        view(390, 844, 2, "43-narrow-390")
        rig.click("#thBtn"); wait("TH.open", 10); time.sleep(0.6); pn = json.loads(js(PICK)); shot("43b-narrow-390-picker-open")
        ok("layout_narrow_picker_fits", pn["open"] is True and all(o["loaded"] for o in pn["opts"] if o["id"] != "keep") and json.loads(js("JSON.stringify((()=>{ const r=$('thList').getBoundingClientRect(); return r.left>=0&&r.right<=innerWidth+1; })())")), pn)
        rig.key("Escape"); time.sleep(0.3)
        view(1280, 600, 1, "44-short-1280x600"); view(800, 500, 2, "45-scale-200")
        js("COLL.name='The Collection With A Rather Long Name For Every Console In The House And Garage'; wzDraw(true); 1")
        # expanded text (each shown sentence 40% longer, as the longest of the eight languages can be), through the page's own message catalog
        js(r"""(()=>{ const C={}; const P=s=>s+' '+s.slice(0, Math.ceil(s.length*0.4));
           const add=k=>{ try{ const e=CCSL10N.t(k,{}); if(typeof e==='string'&&!/undefined/.test(e)) C[k]={text:P(e)}; }catch(x){} };
           ['studio.studio_install.next_startup','studio.studio_install.back','studio.studio_install.cancel','studio.studio_install.choose_addons','studio.studio_install.starting_theme_label','studio.studio_install.themes_included','studio.studio_install.music_effect','studio.studio_install.theme_keep','studio.studio_install.mod_tagline','studio.studio_install.wz_help_button','studio.studio_install.hakchi_checkbox','studio.studio_install.see_home','studio.studio_install.wz_footer_label','studio.studio_install.hakchi_with_mod','studio.studio_install.music_note','studio.studio_install.themes_included'].forEach(add);
           CCSL10N.use('de', C); wzDraw(true); return 1; })()""")
        view(390, 844, 2, "46-narrow-long-text"); view(1600, 1000, 1, "47-wide-long-text")
        js("CCSL10N.use('en', {}); wzDraw(true); 1")
        # ---- an answered protocol refusal: only then the latest-version advice
        rig.click("#wzBack"); wait("WZ.screen==='console'", 30)
        rig.rules([{"id": "o1", "path": "/api/console/*", "status": 426, "json": {"ok": False, "error": "older", "protocol": 9, "version": "9.9.9"}, "times": 999}])
        rig.click("#wzConAgain"); time.sleep(3.0); s = look(); shot("48-answered-protocol-refusal")
        ok("old_only_an_answered_refusal_asks_for_the_latest_app", NEED_LATEST in s["text"] and s["prim"] == ["Next: Options (off)"], s["text"][:300]); rig.rules([])
        # ---- the boundary
        bd = rig.boundary(); reqs = rig.requests()
        ok("boundary_temporary_data_only", bd["data_in_temp"] and bd["env_in_temp"] and bd["site"], bd)
        ok("boundary_no_real_console_session", not bd["guard_log"] and not any("/api/console/connection/repair" in r["path"] for r in reqs), bd["guard_log"])
        ok("no_page_errors", not ed.exceptions, ed.exceptions[:3])
    except SystemExit: pass
    except Exception as e:   # a step that did not come: what the screen showed then, never a pass
        try:
            shot("stopped"); s = look(); print("stopped at:", json.dumps({k: s[k] for k in ("mode", "screen", "title", "prim", "text", "dialog")})[:1800], flush=True)
            print("last requests:", json.dumps([(r["method"], r["path"]) for r in rig.requests()[-12:]]), flush=True); print("exceptions:", rig.ed.exceptions[:3])
        except Exception: pass
        ok("route_completed", False, e)
    finally:
        rig.close(keep=bool(os.environ.get("CCS_ROUTE_KEEP")))
    n = sum(res.values()); print(f"RESULT: {'PASS' if n == len(res) else 'FAIL'} ({n}/{len(res)})")
    if notes: print("notes:", json.dumps(notes))
    if a.out: json.dump({"checks": res, "notes": notes}, open(a.out, "w"), indent=1)
    sys.exit(0 if n == len(res) else 1)

if __name__ == "__main__": main()
