"""Set Up This Console, Prepare Console: the plan as one stage of the progress, and the console's POWER switch note.

The Background Helper's own _read, status and confirm are fed a stand-in worker's lines (the worker's own event shapes; the sentences
about the POWER switch are the engine's generated English), and every answer is played through the page's own wzBkPoll, wzBkView and
wzPrepConfirm from install.js:

1. Before the plan the stages show the one under way ("Using the backup made just now"), with the amounts the worker gives.
2. At the plan the same stages stay, as the same list (one stage per row, never a shorter variant): what is done is ticked, "Review and confirm the plan" is the one under way, the check of
   the backups, the change, its verification and the restart are still ahead, and the page says nothing has been changed yet. The plan
   and ONE confirmation follow on the same screen.
3. From the click on Confirm Prepare Console the progress is shown at once, while the request is on its way: no Cancel, no amounts from
   before the plan. The task's answer follows; the stages then move forward only (check, change, verification).
4. A confirmation whose answer never comes keeps the plan closed: the same progress says "Checking whether your confirmation was
   received…", with the cable warning and the time so far, no Prepare Console, no Cancel, nothing about "nothing changed", and the
   wizard cannot be closed (title bar, Escape). The task's own state settles it: accepted (the progress goes on), or a state made after
   the task could last have accepted it that still says none was (the plan again, said as not received). An older status changes
   nothing. One the task refused brings the plan back as not made. When nothing can be learned (checks without an answer, the time
   over, a task no longer known) the page says so, with Check Again (one reading of the task's state) and Close: nothing is canceled,
   ended, restarted or confirmed again, and no confirmation is ever sent by the page itself.
5. The POWER switch: a note with the console program's own words under Technical Details while the switch cannot turn the console
   off, could not be checked, or a power-off waits for the step under way; none while the switch is watched, once the console said it
   turns itself off, or after the session ended. The helper's log line names the console program and its words, and no console.

The stand-in worker is a few lines of JSON: no console, no USB and no Workbench program.

  python tools/rom-pipeline/test_prepare_plan_progress.py [--source path/to/install.js]
"""
import io, json, os, queue, re, subprocess, sys, tempfile, threading, time

HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n as L10N

JS = r"""
const vm = require('vm'), src = process.argv[1], { flows, en } = JSON.parse(require('fs').readFileSync(0, 'utf8'));
const s = require('fs').readFileSync(src, 'utf8');
const a = s.indexOf('function wzCableHtml('), b = s.indexOf('// ---- Install: the change', a); if (a < 0 || b < 0) throw Error('not found: the backup task screens');
const pick = (from, to) => { const i = s.indexOf(from), j = s.indexOf(to, i); if (i < 0 || j < 0) throw Error('not found: ' + from); return s.slice(i, j); };
// the wizard's own footer and close, and the panel's own Escape (navigation.js), as the page has them
const foot = pick('function wzFootHtml(', 'function wzDraw('), close = pick('function wzClose(', '\n');
const nav = /hkpanel:\{esc:\(\)=>\{(.*?)\}\},/.exec(require('fs').readFileSync(process.argv[2], 'utf8')); if (!nav) throw Error('not found: the panel\'s Escape');
const text = h => String(h).replace(/<[^>]*>/g, ' ').replace(/&amp;/g, '&').replace(/&quot;/g, '"').replace(/\s+/g, ' ').trim();
async function play(c) {
  const posts = [], asofs = [], calls = [], next = { state: null }; let tick = null, draws = 0, answer = null, sent = null;
  const panel = { classList: { remove: () => { calls.push('panel-closed'); } }, contains: () => false };
  const cx = { CCSL10N: { t: (k, v) => { if (!(k in en)) throw Error('no message ' + k); let m = en[k]; for (const n in (v || {})) m = m.split('{' + n + '}').join(String(v[n])); return m; } },
    esc: x => String(x).replace(/[&<>"]/g, m => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[m])), fmtB: n => String(n) + ' B',
    WZ: { screen: 'setup', sid: 1, bt: Object.assign({ t0: Date.now() - 200000 }, c.start), st: null, bkRet: null }, WZ_MED_PHASE: {}, WZS: {}, WZE: {}, WZW: {}, WZL: {},
    wzLive: () => true, wzStMine: () => false, wzBkCon: () => 'Super NES Classic', wzBkFamily: () => 'snes', consoleService: () => 'ready', wzBkDestHtml: () => '', wzBkReady: () => true,
    wzDraw: () => { draws++; }, wzFocusTop: () => {}, wzEsc: () => false, wzTimer: f => { tick = f; }, setTimeout: () => 0, clearTimeout: () => {}, $: id => id === 'hkpanel' ? panel : null, document: { activeElement: null, querySelectorAll: () => [] },
    PROC: { hkpanel: null }, procSet: (k, v) => { cx.PROC[k] = v; },
    wzBtActive: () => true, wzBtWorking: () => false, Date, Math, Number, String, Object, Array, JSON, Promise, Set,
    hkPost: async (url, body) => { const bt = cx.WZ.bt, op = url.split('/').pop(); posts.push(op);
      if (body.task !== bt.task) throw Error('another task was named');
      if (op === 'backup-confirm') { if (body.digest !== bt.plan.digest || body.nonce !== bt.plan.nonce) throw Error('not the plan shown'); asofs.push(body.asof === undefined ? null : body.asof); return await new Promise(r => { answer = r; }); }
      if (op === 'backup-state') return await next.state;
      if (op === 'backup-end' || op === 'backup-cancel' || op === 'backup-finish') return { ok: true };   // (written down in posts: the checks say whether one was made)
      throw Error('not expected here: ' + op); } };
  vm.createContext(cx);
  vm.runInContext(s.slice(a, b) + '\n' + foot + '\n' + close + '\nthis.wzBkView=wzBkView;this.wzPrepConfirm=wzPrepConfirm;this.wzBkPoll=wzBkPoll;', cx);
  let bt = cx.WZ.bt; const seen = []; cx.wzBkPoll();
  const act = f => f === cx.wzClose ? 'close' : f === cx.wzBkCancel ? 'cancel' : f && f === cx.wzConfLook ? 'look' : 'other';
  const look = st => { const v = cx.wzBkView(bt); return { at: st.at || st.do, html: v.html, text: text(v.html), back: v.back !== false, quiet: v.quiet ? { label: v.quiet.label, off: !!v.quiet.off } : null,
    primary: v.primary ? { label: v.primary.label, ok: !!v.primary.ok } : null, confirming: !!bt.confirming, open: bt.confOpen || 0, confirmed: bt.confirmed === true, state: bt.state, draws,
    foot: cx.wzFootHtml(v), quietAct: v.quiet ? act(v.quiet.act) : null, primaryAct: v.primary ? act(v.primary.act) : null, panel: cx.PROC.hkpanel || null, unknown: !!bt.confUnknown,
    note: cx.WZ.bkNote || null, posts: posts.slice(), closed: calls.filter(x => x === 'panel-closed').length }; };
  // the wizard closed (its panel lost "open"): what its own closing does to the task (wzDispose: wzBkEnd)
  const closing = f => { const n = calls.length; f(); if (calls.length > n) { cx.wzBkEnd(); } };
  for (const st of c.steps) {
    if (st.do === 'status') { next.state = st.answer; await tick(); }
    else if (st.do === 'press') { cx.wzBkView(bt).primary.act(); }   // (the screen's main button: Prepare Console)
    else if (st.do === 'back') { cx.wzBkView(bt).quiet.act(); }      // (the confirmation's Back)
    else if (st.do === 'confirm-sent') { bt.t0 = Date.now() - 200000; sent = cx.wzPrepConfirm(); await Promise.resolve(); if (!answer) throw Error('the confirmation was not asked for'); }
    else if (st.do === 'confirm-answer') { const r = answer; answer = null; r(st.answer); await sent; }
    else if (st.do === 'age') { if (bt.confAt) bt.confAt -= st.ms; }                                    // (time passes since the click)
    else if (st.do === 'look-again') { const v = cx.wzBkView(bt); if (act(v.primary.act) === 'look') { next.state = st.answer; await v.primary.act(); } }   // (Check Again)
    else if (st.do === 'close') { const v = cx.wzBkView(bt); if (v.quiet && act(v.quiet.act) === 'close') closing(v.quiet.act); }   // (the footer's Close)
    else if (st.do === 'header-close') { closing(cx.wzClose); }                                         // (the title bar's close)
    else if (st.do === 'escape') { closing(() => vm.runInContext('(()=>{' + nav[1] + '})()', cx)); }   // (Escape on the panel)
    else if (st.do === 'reopen') { bt = cx.WZ.bt = Object.assign({ t0: Date.now() - 200000 }, st.answer); if (typeof cx.wzConfAgain === 'function') cx.wzConfAgain(bt, st.answer); cx.wzBkPoll(); }   // (the wizard opened again: the task shown again)
    else throw Error('step ' + st.do);
    seen.push(look(st));
  }
  return { name: c.name, seen, posts, asofs };
}
(async () => { const out = []; for (const c of flows) out.push(await play(c)); console.log(JSON.stringify(out)); })().catch(e => { console.error(e && e.stack || e); process.exit(1); });
"""

PLAN = {"digest": "a" * 64, "nonce": "b" * 32, "text": "What Prepare Console will do.", "steps": ["files", "kernel"]}
IMAGE = "ccs-prepare/1/41cc50a95d6b262b"
KEY = "9f" * 16   # (a made-up console key: it must never reach the helper's log line)


class Stages(list):
    """the stages drawn on a screen; one that is not there is None (a failed check, never an error)"""
    def __getitem__(self, i): return list.__getitem__(self, i) if isinstance(i, slice) or -len(self) <= i < len(self) else None


class Shift:
    """the helper's time module with a clock that can be moved forward (the task's window for a confirmation, without waiting for it)"""
    def __init__(self, real): self._real = real; self.plus = 0.0
    def __getattr__(self, n): return getattr(self._real, n)
    def monotonic(self): return self._real.monotonic() + self.plus


class Session:
    """a worker that says its lines when told to, read by the helper's own _read on its own thread"""
    def __init__(self): self.q = queue.Queue(); self.stdout = self; self.stdin = self; self.sent = b""; self.ended = False; self.returncode = 0; self.said = 0; self.reads = 0
    def write(self, b): self.sent += b; return len(b)   # (what the helper tells the worker)
    def flush(self): pass
    def readline(self): self.reads += 1; return self.q.get()
    def say(self, ev):
        """one line, and back only when the helper has dealt with it (it has come for the next one)"""
        self.said += 1; self.q.put(json.dumps(ev).encode("utf-8") + b"\n"); end = time.time() + 10
        while self.reads <= self.said:
            if time.time() > end: raise RuntimeError("the helper did not read the line")
            time.sleep(0.005)
    def close(self): self.q.put(b"")
    def wait(self, *a): self.ended = True; return 0
    def poll(self): return 0 if self.ended else None


def flows_of(bt, eng):
    """the scenarios: the page's task at its start, the steps with the helper's own answers, and what the helper knows"""
    wire = lambda x: json.loads(json.dumps(x))   # (as the page gets it: through JSON)
    lost = {"ok": False, "error": "no answer", "unreachable": True}   # (what the page's request gives when no answer comes)
    watch = lambda words, available, text=None: dict({"event": "power-watch", "state": words.split(" ")[0], "available": available, "words": words, "image": IMAGE},
                                                     **({"text": eng[text], "detail": eng["workbench.power_watch.tech"].replace("{words}", words)} if text else {}))
    def begin():
        t = bt.Task("prepare", None, None, False, "check"); t.state = "running"; w = Session(); t.proc = w; bt._task = t
        th = threading.Thread(target=bt._read, args=(t,), daemon=True); th.start(); return t, w, th
    def to_plan(w, t, power=None):
        """the worker's lines up to the plan, with the helper's status after each"""
        st = []
        def tell(at, ev): w.say(ev); st.append(dict(do="status", at=at, answer=wire(bt.status(t.id))))
        tell("loading", {"event": "usb-wait", "mode": "handoff", "text": "The preparation software is starting.", "act": False})
        tell("identified", {"event": "console", "console_tag": "T1", "console_key": KEY, "physical_model": "snes-usa", "model": "Super NES Classic"})
        if power: tell("power told", power)
        tell("backups being checked", {"event": "progress", "phase": "validate", "text": "Checking the backup file...", "done": 250, "total": 1000})
        tell("backup checked", {"event": "progress", "phase": "reuse", "text": "Using the backup made just now…", "done": 0, "total": 0})
        tell("backup verified", {"event": "progress", "phase": "reuse", "text": "Verifying the backup made just now…", "done": 500, "total": 1000})
        tell("plan", {"event": "prep-plan", "plan": PLAN})
        return st
    flows = []
    def add(name, start, steps, t, **more): flows.append(dict(name=name, start=start, steps=steps, helper=dict(confirmed=t.confirmed, sent=t.proc.sent.decode("utf-8"), **more)))
    clk = bt.time; window = bt.CONFIRM_WINDOW
    click = lambda again="": [dict(do="press", at="confirmation shown" + again), dict(do="confirm-sent", at="confirmation on its way" + again)]
    def asof(steps):
        """the clock of the task's state the page saw last: what its confirmation is sent with"""
        return [x["answer"]["clock"] for x in steps if x["do"] == "status" and isinstance(x["answer"].get("clock"), (int, float))][-1]
    confirm = lambda t, a: wire(bt.confirm(t.id, PLAN["digest"], PLAN["nonce"], a))
    refusal = lambda r: dict(r, status=409)                                    # (as the page gets the helper's refusal)
    unknown_task = lambda: refusal(wire(bt.status("no-such-task")))             # (the helper's own answer about a task it does not know)

    # 1. the whole way: the switch unavailable from the start (the recorded case's words), the plan, the confirmation, the stages, the result
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t, watch("unsupported no-line", "no", "workbench.power_watch.unavailable")); a = asof(steps)
    steps += click()
    reply = confirm(t, a); steps.append(dict(do="confirm-answer", at="confirmation answered", answer=reply))
    def tell(at, ev): w.say(ev); steps.append(dict(do="status", at=at, answer=wire(bt.status(t.id))))
    tell("rechecking", {"event": "progress", "phase": "validate", "text": "Checking the backups again...", "done": 0, "total": 0})
    tell("writing", {"event": "progress", "phase": "prepare", "text": "Preparing: the startup software. Do not unplug the console.", "done": 0, "total": 0})
    tell("reading back", {"event": "progress", "phase": "verify", "text": "Reading the console back...", "done": 0, "total": 0})
    tell("an earlier phase said late", {"event": "progress", "phase": "prepare", "text": "Preparing.", "done": 0, "total": 0})
    tell("prepared", {"event": "result", "operation": "prepare", "state": "prepared", "done": ["files", "kernel"], "record": "check.json"})
    tell("switched off", {"event": "power-off"})
    w.close(); th.join(10); steps.append(dict(do="status", at="session ended", answer=wire(bt.status(t.id))))
    add("the whole way", start, steps, t, reply=reply, asofs=[a])

    # 2. the confirmation never reached the helper and no answer came: checked, closed, until a state of the task made after its window
    #    says that none was accepted; the plan again, and a second confirmation only by the person's own click
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t); a = asof(steps)
    steps += click() + [dict(do="confirm-answer", at="no answer", answer=lost), dict(do="status", at="within the window", answer=wire(bt.status(t.id))),
                        dict(do="header-close", at="title bar close while checking"), dict(do="escape", at="Escape while checking")]
    clk.plus += window + 1; late = confirm(t, a)   # (the same confirmation, were it to arrive only now)
    steps.append(dict(do="status", at="after the window", answer=wire(bt.status(t.id)))); a2 = asof(steps)
    steps += click(" again"); reply = confirm(t, a2); steps.append(dict(do="confirm-answer", at="second confirmation answered", answer=reply))
    add("no answer, never received", start, steps, t, late=late, reply=reply, asofs=[a, a2])

    # 3. the confirmation's answer never comes, and the helper accepted it: checked, closed, until the next status tells it
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t); a = asof(steps)
    steps += click(); accepted = confirm(t, a)
    steps += [dict(do="confirm-answer", at="no answer", answer=lost), dict(do="status", at="told by the status", answer=wire(bt.status(t.id)))]
    add("no answer, accepted", start, steps, t, accepted=accepted, asofs=[a])

    # 3b. the same, and statuses made before the confirmation arrive after it (they still say the plan): nothing goes back
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t); a = asof(steps); older = wire(bt.status(t.id))
    steps += click(); confirm(t, a)
    steps += [dict(do="confirm-answer", at="no answer", answer=lost), dict(do="status", at="an older status arrives", answer=older), dict(do="status", at="another older status", answer=older),
              dict(do="status", at="the current status", answer=wire(bt.status(t.id))), dict(do="status", at="an older status after that", answer=older)]
    add("no answer, then older statuses", start, steps, t, older=older, asofs=[a])

    # 4. a confirmation the helper did not accept (the plan it holds by then is another one)
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t); a = asof(steps)
    steps += click()
    w.say({"event": "prep-plan", "plan": dict(PLAN, digest="c" * 64)}); refused = confirm(t, a)
    steps.append(dict(do="confirm-answer", at="not accepted", answer=refusal(refused)))
    add("not accepted", start, steps, t, refused=refused, asofs=[a])

    # 4b. a confirmation that reaches the helper after its window: refused there, and the plan stands
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t); a = asof(steps)
    steps += click(); clk.plus += window + 1; refused = confirm(t, a)
    steps += [dict(do="confirm-answer", at="not accepted", answer=refusal(refused)), dict(do="status", at="the plan stands", answer=wire(bt.status(t.id)))]
    add("arrived too late", start, steps, t, refused=refused, asofs=[a])

    # 5. a status asked for before the confirmation arrives while the confirmation is on its way (it still says the plan and the earlier amounts)
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t); a = asof(steps); older = wire(bt.status(t.id))
    steps += click() + [dict(do="status", at="an older status meanwhile", answer=older)]
    reply = confirm(t, a); steps.append(dict(do="confirm-answer", at="confirmation answered", answer=reply))
    add("an older status while the confirmation is on its way", start, steps, t, older=older, asofs=[a])

    # 5b. nothing gets through after the click (the helper did accept it): checks without an answer, then said as not known; Check
    #     Again and Close send nothing but a reading; the wizard opened again shows the same task as it is
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t); a = asof(steps)
    steps += click(); confirm(t, a)
    steps += [dict(do="confirm-answer", at="no answer", answer=lost)] + [dict(do="status", at=f"check {i} without an answer", answer=lost) for i in range(1, 6)]
    steps += [dict(do="status", at="still no answer", answer=lost), dict(do="look-again", at="Check Again, no answer", answer=lost), dict(do="escape", at="Escape"), dict(do="close", at="closed"),
              dict(do="reopen", at="opened again", answer=wire(bt.current())), dict(do="status", at="the task as it is", answer=wire(bt.status(t.id)))]
    add("nothing gets through", start, steps, t, asofs=[a])

    # 5c. never received, one check fails, then the time is over: said as not known; when the task answers again it tells it
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t); a = asof(steps)
    steps += click() + [dict(do="confirm-answer", at="no answer", answer=lost), dict(do="status", at="one check without an answer", answer=lost), dict(do="age", at="46 s later", ms=46000),
                        dict(do="status", at="time over", answer=lost)]
    clk.plus += window + 1; steps.append(dict(do="status", at="answers again", answer=wire(bt.status(t.id))))
    add("the time is over", start, steps, t, asofs=[a])

    # 5d. no answer, and then the helper does not know the task: said as not known, never as a task that ended with nothing done
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t); a = asof(steps)
    steps += click() + [dict(do="confirm-answer", at="no answer", answer=lost), dict(do="status", at="not known", answer=unknown_task()), dict(do="status", at="not known, later", answer=unknown_task()),
                        dict(do="look-again", at="Check Again", answer=unknown_task()), dict(do="close", at="closed")]
    add("the task is no longer known", start, steps, t, asofs=[a])

    # 5e. Check Again after the time was over, and the task answers: it settles the confirmation (accepted here)
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t); a = asof(steps)
    steps += click(); confirm(t, a)
    steps += [dict(do="confirm-answer", at="no answer", answer=lost), dict(do="age", at="46 s later", ms=46000), dict(do="status", at="time over", answer=lost),
              dict(do="look-again", at="Check Again, answered", answer=wire(bt.status(t.id)))]
    add("Check Again tells it", start, steps, t, asofs=[a])

    # 6. the confirmation's Back: the plan again, nothing asked
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t)
    steps += [dict(do="press", at="confirmation shown"), dict(do="back", at="back at the plan")]
    add("back from the confirmation", start, steps, t)

    # 7. the switch watched, then a power-off that waits for the step under way
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = to_plan(w, t, watch("watching 359 table", "yes"))
    steps += [dict(do="press", at="confirmation shown"), dict(do="confirm-sent", at="confirmation on its way")]
    reply = confirm(t, asof(steps)); steps.append(dict(do="confirm-answer", at="confirmation answered", answer=reply))
    w.say({"event": "progress", "phase": "prepare", "text": "Preparing.", "done": 0, "total": 0}); w.say(watch("off-deferred 359 table", "yes", "workbench.power_watch.deferred"))
    steps.append(dict(do="status", at="switched off during a step", answer=wire(bt.status(t.id))))
    add("watched, then deferred", start, steps, t)

    # 8. the switch could not be checked; then no backup shows the console as it is now (the engine asks)
    t, w, th = begin(); start = wire(bt.status(t.id)); steps = []
    w.say({"event": "usb-wait", "mode": "handoff", "text": "Starting.", "act": False}); w.say(watch("unknown", "unknown", "workbench.power_watch.not_checked"))
    w.say({"event": "safety-ask", "reason": "The newest backup does not match the console."}); steps.append(dict(do="status", at="safety asked", answer=wire(bt.status(t.id))))
    add("not checked, safety asked", start, steps, t)
    return flows


def main():
    src = sys.argv[sys.argv.index("--source") + 1] if "--source" in sys.argv else os.path.join(HERE, "studio", "install.js")
    data = tempfile.mkdtemp(prefix="ccs-plan-")
    os.environ["CCS_STUDIO_DATA"] = data; os.environ["CCS_WORKBENCH_SETTINGS"] = os.path.join(data, "settings.json")
    sys.path[:0] = [os.path.join(REPO, "tools", "companion"), HERE]
    import backup_task as bt
    bt.time = Shift(time)
    msgs = L10N.load()
    en = {k: e["en"] for k, e in msgs.items() if k.startswith("studio.") and isinstance(e.get("en"), str)}   # (placeholders filled by the page)
    eng = {k: e["en"] for k, e in msgs.items() if k.startswith("workbench.power_watch.") and isinstance(e.get("en"), str)}
    log = io.StringIO(); err = sys.stderr; sys.stderr = log   # (the helper's own log lines, as logs\server.log gets them)
    try: flows = flows_of(bt, eng)
    finally: sys.stderr = err
    nav = os.path.join(os.path.dirname(src), "navigation.js"); nav = nav if os.path.isfile(nav) else os.path.join(HERE, "studio", "navigation.js")
    r = subprocess.run(["node", "-e", JS, src, nav], input=json.dumps({"flows": flows, "en": en}), capture_output=True, text=True, encoding="utf-8")
    if r.returncode: print(r.stderr); print("RESULT: FAIL (the page's functions did not run)"); return 1
    page = {g["name"]: g for g in json.loads(r.stdout)}; hp = {c["name"]: c["helper"] for c in flows}
    S = lambda k: en["studio.studio_install." + k]
    checks = []
    def ok(name, cond, detail=""): checks.append((name, cond)); print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + str(detail)[:600]))
    def at(flow, where): return next(x for x in page[flow]["seen"] if x["at"] == where)
    def stages(x):
        """the stage list as drawn: (class, text) in order, and whether it is the compact one"""
        m = re.search(r'<ol class="wzstages( compact)?" id="wzPrepStages">(.*?)</ol>', x["html"], re.S)
        if not m: return None, Stages()
        return bool(m.group(1)), Stages([(c, re.sub(r"<[^>]*>", "", t).lstrip("✓•").strip()) for c, t in re.findall(r'<li class="(done|now|todo)"[^>]*>(.*?)</li>', m.group(2), re.S)])
    names = lambda safety: [S("wz_prep_st_entry"), S("wz_prep_st_load"), S("wz_prep_st_identify"), S(safety), S("wz_prep_st_plan"), S("wz_prep_st_recheck"), S("wz_prep_st_write"),
                            S("wz_prep_st_verify"), S("wz_prep_st_restart")]
    def marks(x): return "".join({"done": "d", "now": "N", "todo": "-"}[c] for c, _ in stages(x)[1])
    for n in page: print("  " + n + ": " + " | ".join(f'{x["at"]}={marks(x) or "no stages"}' for x in page[n]["seen"]))
    reuse = names("wz_prep_st_safety_reuse"); unavailable = eng["workbench.power_watch.unavailable"]; cancel = S("cancel")

    # ---- 1. before the plan
    n = "the whole way"; x = at(n, "loading")
    ok("before the plan: loading the software is the stage under way", marks(x) == "dN-------" and not stages(x)[0], marks(x))
    x = at(n, "backups being checked")
    ok("before the plan: while this console's backups are checked, that is the stage under way, with the amounts and no word about software starting",
       marks(x) == "dddN-----" and stages(x)[1][3] == ("now", S("wz_prep_st_safety")) and ("25%" in x["text"] or "250 B" in x["text"]) and S("wz_prep_starting_sw") not in x["text"], (marks(x), x["text"]))
    x = at(n, "backup checked")
    ok("before the plan: the backup made just now is the stage under way, named so", marks(x) == "dddN-----" and [t for _, t in stages(x)[1]] == reuse, stages(x))
    ok("before the plan: its heading is the same words, with no word about software starting", f'<b>{S("wz_prep_st_safety_reuse")}</b>' in x["html"] and S("wz_prep_starting_sw") not in x["text"], x["text"])
    x = at(n, "backup verified")
    ok("before the plan: the worker's amounts are shown", "50%" in x["text"] or "500 B" in x["text"], x["text"])
    ok("before the plan: Cancel is offered and nothing is called written", x["quiet"] and x["quiet"]["label"] == cancel and 'id="wzPrepWriting"' not in x["html"], x["quiet"])

    # ---- 2. at the plan
    x = at(n, "plan"); compact, st = stages(x)
    ok("the plan: the same stages stay, as the same list (no shorter variant)", compact is False and [t for _, t in st] == reuse, st)
    ok("the plan: what is done is ticked, the plan is the stage under way, and four stages are still ahead", marks(x) == "ddddN----", marks(x))
    ok("the plan: the stage under way is 'Review and confirm the plan', said once as the heading", st[4] == ("now", "Review and confirm the plan") and x["html"].count("<b>Review and confirm the plan</b>") == 1, st[4])
    ok("the plan: checking the backups, preparing, verifying and restarting are the ones ahead",
       [t for c, t in st if c == "todo"] == ["Checking your backups once more", "Preparing the console", "Verifying the changes", "Restarting the console"], st)
    ok("the plan: it says that nothing on the console has been changed yet", 'id="wzPrepUnchanged"' in x["html"] and S("wz_prep_unchanged") in x["text"], x["text"])
    ok("the plan: one stage list and no second counter", x["html"].count('id="wzPrepStages"') == 1 and x["html"].count("<ol") == 2, x["html"].count("<ol"))   # (the stages and the plan's own steps)
    ok("the plan: the plan itself follows on the same screen", 0 <= x["html"].find('id="wzPrepAt"') < x["html"].find('id="wzPrepPlan"') and PLAN["text"] in x["text"], x["text"])
    ok("the plan: Prepare Console and Cancel, no confirmation yet", x["primary"] == {"label": S("wz_setup_prepare_btn"), "ok": True} and x["quiet"]["label"] == cancel and 'id="wzConfirm"' not in x["html"], x["primary"])
    ok("the plan: no bar, no spinner and nothing about writing", 'id="wzBkBar"' not in x["html"] and "wzspin" not in x["html"] and 'id="wzPrepWriting"' not in x["html"], "")
    x = at(n, "confirmation shown"); compact, st = stages(x)
    ok("the confirmation: the same screen keeps the stages, as the same list, and the plan", compact is False and marks(x) == "ddddN----" and 'id="wzPrepPlan"' in x["html"] and 'id="wzPrepUnchanged"' in x["html"], marks(x))
    ok("the confirmation: one confirmation, with its own button and Back", x["html"].count('id="wzConfirm"') == 1 and x["primary"] == {"label": S("wz_setup_confirm_btn"), "ok": True} and x["quiet"]["label"] == S("back"), x["primary"])
    ok("the confirmation: nothing was asked of the helper yet", page[n]["posts"].count("backup-confirm") == 1 and x["open"] == 0, x["open"])   # (one in the whole flow, made later)
    x = at("back from the confirmation", "back at the plan")
    ok("Back from the confirmation: the plan again, nothing asked", marks(x) == "ddddN----" and 'id="wzConfirm"' not in x["html"] and "backup-confirm" not in page["back from the confirmation"]["posts"]
       and hp["back from the confirmation"]["confirmed"] is False, x["primary"])

    # ---- 3. from the click on Confirm
    x = at(n, "confirmation on its way"); compact, st = stages(x)
    ok("the click: the progress is shown at once, before the task's answer", x["state"] == "plan" and not x["confirmed"] and 'id="wzBkProg"' in x["html"] and 'id="wzPrepPlan"' not in x["html"] and x["draws"] >= 1, x["state"])
    ok("the click: the plan is ticked and checking the backups is the stage under way", marks(x) == "dddddN---" and not compact and st[5] == ("now", S("wz_prep_st_recheck")), marks(x))
    ok("the click: a moving bar and no amounts from before the plan", 'class="pbar ind"' in x["html"] and "500 B" not in x["text"] and "50%" not in x["text"], x["text"])
    ok("the click: no word about software starting", S("wz_prep_starting_sw") not in x["text"] and S("working") in x["text"], x["text"])
    ok("the click: no Cancel, and the warning to leave the console connected and on", x["quiet"] is None and 'id="wzPrepWriting"' in x["html"] and S("wz_setup_writing") in x["text"], x["quiet"])
    ok("the click: the time so far keeps counting from the start of this setup step", re.search(r"Time so far: 3:\d\d", x["text"]) is not None, x["text"])
    x = at(n, "confirmation answered")
    ok("the answer: the helper accepted it once and told the worker once", hp[n]["reply"].get("confirmed") is True and hp[n]["sent"].count('"prepare-confirm"') == 1, hp[n]["sent"])
    ok("the answer: the same progress goes on", x["confirmed"] and x["state"] == "running" and marks(x) == "dddddN---" and x["quiet"] is None and 'id="wzPrepWriting"' in x["html"], marks(x))
    ok("after the confirmation: checking the backups again", marks(at(n, "rechecking")) == "dddddN---", marks(at(n, "rechecking")))
    ok("after the confirmation: preparing the console", marks(at(n, "writing")) == "ddddddN--" and f'<b>{S("wz_prep_st_write")}</b>' in at(n, "writing")["html"], marks(at(n, "writing")))
    ok("after the confirmation: verifying the changes (the console read back)", marks(at(n, "reading back")) == "dddddddN-" and f'<b>{S("wz_prep_st_verify")}</b>' in at(n, "reading back")["html"], marks(at(n, "reading back")))
    ok("after the confirmation: a stage once reached is not left for an earlier one", marks(at(n, "an earlier phase said late")) == "dddddddN-", marks(at(n, "an earlier phase said late")))
    ok("after the confirmation: nothing says 'changed yet' or shows the plan again", all('id="wzPrepUnchanged"' not in at(n, w)["html"] and 'id="wzPrepPlan"' not in at(n, w)["html"]
       for w in ("confirmation on its way", "confirmation answered", "rechecking", "writing", "reading back")), "")
    x = at(n, "prepared")
    ok("the result: the console is prepared", "✓ " + S("wz_setup_done") in x["text"] and x["primary"]["label"] == S("wz_bk_restart_btn"), x["text"])
    clicks = {c["name"]: sum(1 for x in c["steps"] if x["do"] == "confirm-sent") for c in flows}
    ok("one request for each click on Confirm Prepare Console, and none by the page itself", all(page[f]["posts"].count("backup-confirm") == clicks[f] for f in page),
       {f: (page[f]["posts"].count("backup-confirm"), clicks[f]) for f in page})
    ok("each confirmation is sent with the clock of the task's state the page saw last", all(page[f]["asofs"] == hp[f]["asofs"] for f in page if "asofs" in hp[f]),
       {f: (page[f]["asofs"], hp[f].get("asofs")) for f in page if "asofs" in hp[f] and page[f]["asofs"] != hp[f]["asofs"]})

    # ---- 4. a confirmation whose answer did not come, or that the task did not accept
    CHK = S("wz_conf_checking"); nothing = (S("wz_prep_unchanged"), S("wz_setup_nothing"))
    harm = ("backup-end", "backup-cancel", "backup-finish", "backup-safety")   # (anything but a reading of the task's state and the one confirmation)
    def shut(x):
        """the plan stays closed: no plan, no Prepare Console, no Cancel, no Back, and nothing said about 'nothing changed'"""
        return ('id="wzPrepPlan"' not in x["html"] and 'id="wzPrepUnchanged"' not in x["html"] and not any(w in x["text"] for w in nothing) and x["quiet"] is None and x["back"] is False
                and x["primary"]["ok"] is False and x["primary"]["label"] != S("wz_setup_prepare_btn") and 'id="wzQuiet"' not in x["foot"] and 'id="wzBack"' not in x["foot"]
                and re.search(r'id="wzNext" disabled', x["foot"]) is not None)
    def checking(x):
        """the live progress, said as a check of the confirmation: the cable warning, the time so far, a moving bar, and a wizard that stays open"""
        return (shut(x) and f"<b>{CHK}</b>" in x["html"] and 'id="wzConfMaybe"' in x["html"] and S("wz_conf_maybe") in x["text"] and 'id="wzBkCable"' in x["html"]
                and re.search(r"Time so far: 3:\d\d", x["text"]) is not None and 'class="pbar ind"' in x["html"] and marks(x) == "dddddN---" and x["panel"] == "running"
                and x["open"] == 1 and not x["unknown"] and x["primary"]["label"] == S("wz_conf_checking_btn") and x["state"] == "plan" and not x["confirmed"])
    # (nothing on that screen tells the person to do anything to the console; the cable warning above it says only to leave the cable in)
    advice = ("turn the console off", "turn it off", "switch the console", "switch it off", "power cycle", "hold reset", "restart the console", "try again", "unplug the", "unplug and")
    notice = " ".join(S(k) for k in ("wz_conf_unknown", "wz_conf_unknown_text", "wz_conf_unknown_leave")).lower()
    def not_known(x):
        """said as not known: the one instruction, Check Again and Close, and nothing else to choose"""
        return ('id="wzConfLost"' in x["html"] and all(S(k) in x["text"] for k in ("wz_conf_unknown", "wz_conf_unknown_text", "wz_conf_unknown_leave")) and 'id="wzBkCable"' in x["html"]
                and re.search(r"Time so far: 3:\d\d", x["text"]) is not None and 'id="wzPrepPlan"' not in x["html"] and 'id="wzPrepUnchanged"' not in x["html"] and not any(w in x["text"] for w in nothing)
                and x["quiet"] == {"label": S("close"), "off": False} and x["quietAct"] == "close" and x["primary"] == {"label": S("check_again"), "ok": True} and x["primaryAct"] == "look"
                and x["back"] is False and 'id="wzBack"' not in x["foot"] and re.search(r'id="wzNext" *>', x["foot"]) is not None and S("wz_setup_prepare_btn") not in x["foot"] and cancel not in text_of(x["foot"])
                and x["panel"] is None and x["open"] == 1 and x["unknown"] and not any(w in x["text"].lower() for w in advice) and 'id="wzBkResult"' not in x["html"] and 'id="wzPowerNote"' not in x["html"])
    text_of = lambda h: re.sub(r"<[^>]*>", " ", h)
    ok("the notice's own words ask for nothing but to keep the console on and the cable connected", not any(w in notice for w in advice + ("unplug", "cancel it", "confirm again", "prepare console again"))
       and "keep the console on" in notice and "leave the usb cable connected" in notice, notice)
    sent_after = lambda f, frm, to: [o for o in at(f, to)["posts"][len(at(f, frm)["posts"]):]]

    n2 = "no answer, never received"; x = at(n2, "confirmation on its way")
    ok(n2 + ": the progress while the request is on its way, and the wizard stays open", 'id="wzBkProg"' in x["html"] and x["quiet"] is None and x["panel"] == "running" and 'id="wzPrepWriting"' in x["html"], (x["quiet"], x["panel"]))
    x = at(n2, "no answer")
    ok(n2 + ": no answer to the request: the same progress says that the confirmation is being checked; the plan stays closed", checking(x), (marks(x), x["quiet"], x["primary"], x["panel"], x["text"][:300]))
    x = at(n2, "within the window")
    ok(n2 + ": a state of the task that could still be followed by an acceptance changes nothing", checking(x) and x["note"] is None, (x["open"], x["note"]))
    x = at(n2, "title bar close while checking")
    ok(n2 + ": the title bar's close does nothing while it is being checked", checking(x) and x["closed"] == 0 and not any(o in x["posts"] for o in harm), (x["closed"], x["posts"]))
    x = at(n2, "Escape while checking")
    ok(n2 + ": Escape does nothing while it is being checked", checking(x) and x["closed"] == 0 and not any(o in x["posts"] for o in harm), (x["closed"], x["posts"]))
    ok(n2 + ": the helper refuses the same confirmation once its window is over, and nothing is told to the worker", hp[n2]["late"].get("ok") is False and hp[n2]["late"].get("code") == "late"
       and hp[n2]["late"].get("error") == en["studio.backup_task.confirm_late"], hp[n2]["late"])
    x = at(n2, "after the window")
    ok(n2 + ": a state made after the task could last have accepted it, with none accepted: the plan again, said as not received", marks(x) == "ddddN----" and 'id="wzPrepPlan"' in x["html"] and x["open"] == 0
       and x["note"] == S("wz_conf_not_received") and x["primary"] == {"label": S("wz_setup_prepare_btn"), "ok": True} and x["quiet"]["label"] == cancel and x["panel"] is None, (marks(x), x["note"], x["primary"], x["panel"]))
    ok(n2 + ": only readings of the task's state were made meanwhile", set(sent_after(n2, "no answer", "after the window")) <= {"backup-state"}, sent_after(n2, "no answer", "after the window"))
    x = at(n2, "second confirmation answered")
    ok(n2 + ": a second confirmation is made only by the person's own click, and the task accepts that one", page[n2]["posts"].count("backup-confirm") == 2 and x["confirmed"] and marks(x) == "dddddN---"
       and hp[n2]["reply"].get("confirmed") is True and hp[n2]["sent"].count('"prepare-confirm"') == 1 and x["note"] is None, (page[n2]["posts"].count("backup-confirm"), hp[n2]["sent"]))

    n3 = "no answer, accepted"; x = at(n3, "no answer")
    ok(n3 + ": the helper accepted the confirmation whose answer was lost", hp[n3]["accepted"].get("confirmed") is True and hp[n3]["sent"].count('"prepare-confirm"') == 1, hp[n3]["accepted"])
    ok(n3 + ": the plan stays closed while that is not known (no Prepare Console, no Cancel, nothing about 'nothing changed')", checking(x), (marks(x), x["quiet"], x["primary"], x["text"][:300]))
    x = at(n3, "told by the status")
    ok(n3 + ": the next status tells it, and the progress goes on with no Cancel", x["confirmed"] and x["open"] == 0 and marks(x) == "dddddN---" and x["quiet"] is None and 'id="wzPrepWriting"' in x["html"]
       and f"<b>{CHK}</b>" not in x["html"] and page[n3]["posts"].count("backup-confirm") == 1, (marks(x), x["open"]))

    n3b = "no answer, then older statuses"
    ok(n3b + ": the older status still says the plan, with no confirmation", hp[n3b]["older"]["state"] == "plan" and hp[n3b]["older"]["confirmed"] is False, hp[n3b]["older"].get("state"))
    for where in ("an older status arrives", "another older status"):
        x = at(n3b, where)
        ok(f"{n3b}, {where}: nothing goes back to the plan", checking(x) and x["note"] is None, (marks(x), x["quiet"], x["primary"], x["note"]))
    x = at(n3b, "the current status")
    ok(n3b + ": the current status tells it", x["confirmed"] and x["open"] == 0 and marks(x) == "dddddN---" and x["state"] == "running", (x["state"], x["open"]))
    x = at(n3b, "an older status after that")
    ok(n3b + ": an older status after that is not taken", x["confirmed"] and x["state"] == "running" and marks(x) == "dddddN---" and x["quiet"] is None and 'id="wzPrepPlan"' not in x["html"], (x["state"], marks(x)))

    n4 = "not accepted"; x = at(n4, "not accepted")
    ok(n4 + ": the helper's answer says so", hp[n4]["refused"].get("code") == "plan" and hp[n4]["confirmed"] is False and "prepare-confirm" not in hp[n4]["sent"], hp[n4]["refused"])
    ok(n4 + ": the plan comes back as not confirmed, with Cancel and the helper's words", marks(x) == "ddddN----" and x["open"] == 0 and x["quiet"]["label"] == cancel and 'id="wzPrepUnchanged"' in x["html"]
       and x["note"] == hp[n4]["refused"]["error"] and x["panel"] is None, (marks(x), x["open"], x["note"]))
    n4b = "arrived too late"; x = at(n4b, "not accepted")
    ok(n4b + ": the helper refuses it and tells the worker nothing", hp[n4b]["refused"].get("code") == "late" and hp[n4b]["confirmed"] is False and "prepare-confirm" not in hp[n4b]["sent"], hp[n4b]["refused"])
    ok(n4b + ": the plan comes back with the helper's words", marks(x) == "ddddN----" and x["open"] == 0 and x["note"] == en["studio.backup_task.confirm_late"] and x["primary"] == {"label": S("wz_setup_prepare_btn"), "ok": True}, (marks(x), x["note"]))
    x = at(n4b, "the plan stands")
    ok(n4b + ": the task is still at its plan", x["state"] == "plan" and not x["confirmed"] and marks(x) == "ddddN----", x["state"])

    n5 = "an older status while the confirmation is on its way"; x = at(n5, "an older status meanwhile")
    ok(n5 + ": the helper's older status still says the plan and the earlier amounts", hp[n5]["older"]["state"] == "plan" and (hp[n5]["older"].get("progress") or {}).get("total") == 1000, hp[n5]["older"].get("progress"))
    ok(n5 + ": the progress stays, with no amounts from before the plan", marks(x) == "dddddN---" and "500 B" not in x["text"] and 'id="wzPrepPlan"' not in x["html"] and x["quiet"] is None, x["text"])
    x = at(n5, "confirmation answered")
    ok(n5 + ": the answer is taken", x["confirmed"] and marks(x) == "dddddN---", marks(x))

    n6 = "nothing gets through"
    for i in range(1, 5):
        x = at(n6, f"check {i} without an answer")
        ok(f"{n6}: check {i} without an answer: still being checked, the plan closed", checking(x), (x["unknown"], x["panel"], x["primary"]))
    x = at(n6, "check 5 without an answer")
    ok(n6 + ": after five checks without an answer it is said as not known, with Check Again and Close", not_known(x), (x["text"][:400], x["quiet"], x["primary"], x["panel"], x["foot"]))
    x = at(n6, "still no answer")
    ok(n6 + ": it stays so while no answer comes", not_known(x), (x["unknown"], x["open"]))
    before = len(x["posts"]); x = at(n6, "Check Again, no answer")
    ok(n6 + ": Check Again makes one reading of the task's state and nothing else; without an answer nothing changes", x["posts"][before:] == ["backup-state"] and not_known(x), x["posts"][before:])
    x = at(n6, "Escape")
    ok(n6 + ": Escape closes the wizard now, and that sends nothing", x["closed"] == 1 and not any(o in x["posts"] for o in harm) and page[n6]["posts"].count("backup-confirm") == 1, (x["closed"], x["posts"]))
    x = at(n6, "closed")
    ok(n6 + ": Close closes it, and that sends nothing either (nothing canceled, ended or restarted)", x["closed"] == 2 and not any(o in x["posts"] for o in harm), (x["closed"], x["posts"]))
    x = at(n6, "opened again")
    ok(n6 + ": opened again, the same task is shown as it is: the accepted confirmation, the progress, no Cancel", x["confirmed"] and x["open"] == 0 and marks(x) == "dddddN---" and x["quiet"] is None
       and 'id="wzPrepPlan"' not in x["html"], (x["confirmed"], x["open"], marks(x)))
    ok(n6 + ": in the whole flow one confirmation, readings of the task's state, and nothing else", set(page[n6]["posts"]) == {"backup-confirm", "backup-state"} and page[n6]["posts"].count("backup-confirm") == 1
       and hp[n6]["sent"].count('"prepare-confirm"') == 1 and '"cancel"' not in hp[n6]["sent"], sorted(set(page[n6]["posts"])))

    n7c = "the time is over"; x = at(n7c, "one check without an answer")
    ok(n7c + ": one check without an answer: still being checked", checking(x), (x["unknown"], x["panel"]))
    x = at(n7c, "time over")
    ok(n7c + ": 45 seconds after the click with nothing learned: said as not known", not_known(x), (x["text"][:300], x["quiet"], x["primary"]))
    x = at(n7c, "answers again")
    ok(n7c + ": the task answers again and tells it: never received, the plan again", marks(x) == "ddddN----" and x["open"] == 0 and not x["unknown"] and x["note"] == S("wz_conf_not_received")
       and x["primary"] == {"label": S("wz_setup_prepare_btn"), "ok": True} and hp[n7c]["confirmed"] is False and "prepare-confirm" not in hp[n7c]["sent"], (marks(x), x["note"]))
    ok(n7c + ": one confirmation in the whole flow", page[n7c]["posts"].count("backup-confirm") == 1 and not any(o in page[n7c]["posts"] for o in harm), page[n7c]["posts"])

    n8d = "the task is no longer known"; x = at(n8d, "not known")
    ok(n8d + ": said as not known, never as a task that ended with nothing done", not_known(x) and S("wz_bk_task_gone") not in x["text"] and S("wz_bk_retry") not in x["foot"], (x["text"][:300], x["primary"]))
    before = len(x["posts"]); x = at(n8d, "not known, later")
    ok(n8d + ": nothing more is asked by itself", x["posts"][before:] == [] and not_known(x), x["posts"][before:])
    before = len(x["posts"]); x = at(n8d, "Check Again")
    ok(n8d + ": Check Again makes one reading, and it stays not known", x["posts"][before:] == ["backup-state"] and not_known(x), x["posts"][before:])
    x = at(n8d, "closed")
    ok(n8d + ": Close closes the wizard and sends nothing", x["closed"] == 1 and not any(o in x["posts"] for o in harm) and page[n8d]["posts"].count("backup-confirm") == 1, (x["closed"], x["posts"]))

    n9e = "Check Again tells it"; x = at(n9e, "time over")
    ok(n9e + ": the time is over: said as not known", not_known(x), (x["unknown"], x["primary"]))
    before = len(x["posts"]); x = at(n9e, "Check Again, answered")
    ok(n9e + ": Check Again makes one reading; the task says it accepted the confirmation, and the progress goes on", x["posts"][before:] == ["backup-state"] and x["confirmed"] and x["open"] == 0 and not x["unknown"]
       and marks(x) == "dddddN---" and x["quiet"] is None and x["panel"] == "running" and 'id="wzPrepWriting"' in x["html"], (x["posts"][before:], x["confirmed"], marks(x), x["panel"]))

    opened = [x for f in page.values() for x in f["seen"] if x["open"] and not x["confirmed"]]
    ok("while a confirmation's outcome is open, no screen offers Prepare Console or Cancel, shows the plan or says that nothing changed",
       len(opened) > 20 and all('id="wzPrepPlan"' not in x["html"] and not any(w in x["text"] for w in nothing) and S("wz_setup_prepare_btn") not in x["foot"] and cancel not in text_of(x["foot"])
                                and x["quietAct"] != "cancel" for x in opened), len(opened))
    ok("while a confirmation's outcome is open, nothing but the confirmation and readings of the task's state is sent", all(not any(o in x["posts"] for o in harm) for x in opened), "")

    # ---- 5. the POWER switch
    for where in ("power told", "backup checked", "plan", "confirmation shown", "confirmation on its way", "confirmation answered", "rechecking", "writing", "reading back", "prepared"):
        x = at(n, where)
        ok(f"POWER unavailable, {where}: the note says so once, with the console program's own words under Technical Details",
           x["html"].count('id="wzPowerNote"') == 1 and unavailable in x["text"] and "POWER switch: unsupported no-line" in x["text"] and 'id="wzPowerTech"' in x["html"], x["text"][-300:])
    x = at(n, "identified")
    ok("POWER: no note before the console program has said anything", 'id="wzPowerNote"' not in x["html"], "")
    x = at(n, "switched off")
    ok("POWER: no note once the console said it turns itself off", 'id="wzPowerNote"' not in x["html"], x["text"])
    x = at(n, "session ended")
    ok("POWER: no note after the session ended", 'id="wzPowerNote"' not in x["html"], x["text"])
    n7 = "watched, then deferred"
    ok(n7 + ": no note while the switch is watched", all('id="wzPowerNote"' not in at(n7, w)["html"] for w in ("power told", "plan", "confirmation shown", "confirmation on its way", "confirmation answered")), "")
    x = at(n7, "switched off during a step")
    ok(n7 + ": a power-off that waits for the step is said, with the words", eng["workbench.power_watch.deferred"] in x["text"] and "POWER switch: off-deferred 359 table" in x["text"] and marks(x) == "ddddddN--", x["text"][-300:])
    ok(n7 + ": the step goes on (no Cancel, the warning stays)", x["quiet"] is None and 'id="wzPrepWriting"' in x["html"], x["quiet"])
    n8 = "not checked, safety asked"; x = at(n8, "safety asked")
    ok(n8 + ": the note says it could not be checked, on the question's own screen", eng["workbench.power_watch.not_checked"] in x["text"] and 'id="wzPrepSafety"' in x["html"] and "POWER switch: unknown" in x["text"], x["text"][-300:])
    every = [x for f in page.values() for x in f["seen"]]
    notes = [m for x in every for m in re.findall(r'id="wzPowerNote" role="note"><span data-no-terms>(.*?)</span>', x["html"], re.S)]
    ok("the note asks for nothing but the buttons on the screen (never to unplug, reset or switch the console off or on)",
       len(notes) > 10 and not any(w in m.lower() for m in notes for w in ("unplug", "cable", "reset", "switch the console", "switch it", "turn the console off and", "turn it off", "power cycle")), sorted(set(notes)))
    ok("no screen says the console was switched off from the switch's note alone", not any("was switched off" in x["text"] for x in every if x["at"] not in ("switched off during a step", "switched off", "session ended")), "")
    lines = [l for l in log.getvalue().splitlines() if "power-watch" in l]
    ok("the helper's log: one line for each change, with the mode, the console program and its words",
       any(re.fullmatch(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ backup task - power-watch prepare " + re.escape(IMAGE) + r" unsupported no-line available=no", l) for l in lines)
       and sum("off-deferred 359 table available=yes" in l for l in lines) == 1 and sum("watching 359 table available=yes" in l for l in lines) == 1 and len(lines) == 4, lines)
    said = re.sub(r"(?m)^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ ", "", log.getvalue())   # (each line's time stamp: "T1" is also an hour from 10 to 19)
    ok("the helper's log: no console key, tag or name", not any(w in said for w in (KEY, "T1", "Super NES", "snes-usa")), said[:400])
    bad = [n for n, v in checks if not v]
    print("RESULT:", "PASS" if not bad else "FAIL", f"({len(checks) - len(bad)}/{len(checks)})"); return 0 if not bad else 1


if __name__ == "__main__": sys.exit(main())
