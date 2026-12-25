"""Install on Console, Set Up This Console: what the page shows while the automatic part of opening the console session is under way,
when it is canceled and when it stopped. The task states are the Background Helper's own (backup_task.Task.public, through JSON); each
is drawn by the page's own wzBkView from install.js, in English generated from the message contract:

1. The stage under way (wzStageHtml in the progress): what Studio waits for, the bytes sent, the time since the step last made progress,
   with the time so far. Every stage the worker names has its own words; another stage, one past its limit, or a task that ended shows
   none.
2. Cancel chosen: Canceling (the button off) and the note that the task stops at its next safe point.
3. Cancel unconfirmed: the reason (the program has not ended; or Windows still has its USB requests), a read-only Check Again (one
   reading of the task's state, nothing else sent) and Close. No advice to switch the console off, unplug it or use RESET.
4. The automatic part stopped (stalled, usb-stuck, previous-running) before anything was confirmed: nothing changed, the backup and the
   choices kept, its Technical details, and Try Again, which starts only when it is pressed. Once a confirmation was accepted, nothing
   is said to be unchanged.
5. A task whose program said its last line but has not ended: the note that Windows still has its USB requests, until it has ended.

  python tools/rom-pipeline/test_prepare_stall_web.py [--source path/to/install.js]
"""
import json, os, re, subprocess, sys, tempfile, time

HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n as L10N

JS = r"""
const vm = require('vm'), src = process.argv[1], { cases, en } = JSON.parse(require('fs').readFileSync(0, 'utf8'));
const s = require('fs').readFileSync(src, 'utf8');
const a = s.indexOf('function wzCableHtml('), b = s.indexOf('// ---- Install: the change', a); if (a < 0 || b < 0) throw Error('not found: the backup task screens');
const pick = (from, to) => { const i = s.indexOf(from), j = s.indexOf(to, i); if (i < 0 || j < 0) throw Error('not found: ' + from); return s.slice(i, j); };
const close = pick('function wzClose(', '\n');
const text = h => String(h).replace(/<[^>]*>/g, ' ').replace(/&amp;/g, '&').replace(/&quot;/g, '"').replace(/&#39;/g, "'").replace(/\s+/g, ' ').trim();
async function play(c) {
  const posts = [], starts = [];
  const panel = { classList: { remove: () => {} }, contains: () => false };
  const cx = { CCSL10N: { t: (k, v) => { if (!(k in en)) throw Error('no message ' + k); let m = en[k]; for (const n in (v || {})) m = m.split('{' + n + '}').join(String(v[n])); return m; } },
    esc: x => String(x).replace(/[&<>"]/g, m => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[m])), fmtB: n => String(n) + ' B',
    WZ: { screen: c.screen || 'setup', sid: 1, bt: null, st: null, bkRet: null }, WZ_MED_PHASE: {}, WZS: {}, WZE: {}, WZW: {}, WZL: {},
    wzLive: () => true, wzStMine: () => false, wzBkCon: () => 'Super NES Classic', wzBkFamily: () => 'snes', consoleService: () => 'ready', wzBkDestHtml: () => '', wzBkReady: () => true,
    wzDraw: () => {}, wzFocusTop: () => {}, wzEsc: () => false, wzTimer: () => {}, setTimeout: () => 0, clearTimeout: () => {}, $: id => id === 'hkpanel' ? panel : null, document: { activeElement: null, querySelectorAll: () => [] },
    PROC: { hkpanel: null }, procSet: (k, v) => { cx.PROC[k] = v; },
    wzBtActive: () => true, wzBtWorking: () => false, Date, Math, Number, String, Object, Array, JSON, Promise, Set,
    hkPost: async (url, body) => { posts.push(url.split('/').pop()); return c.answer || { ok: false }; } };
  vm.createContext(cx);
  vm.runInContext(s.slice(a, b) + '\n' + close + '\nthis.wzBkView=wzBkView;', cx);
  cx.wzBkStart = (...x) => { starts.push(x); };   // (Try Again: written down, nothing started)
  const bt = cx.WZ.bt = Object.assign({ t0: Date.now() - (c.t0ms || 0) }, c.state);
  const act = f => !f ? null : f === cx.wzClose ? 'close' : f === cx.wzBkCancel ? 'cancel' : f === cx.wzCancelLook ? 'look' : 'other';
  const look = () => { const v = cx.wzBkView(bt); return { html: v.html, text: text(v.html), back: v.back !== false,
    quiet: v.quiet ? { label: v.quiet.label, off: !!v.quiet.off, act: act(v.quiet.act) } : null, primary: v.primary ? { label: v.primary.label, ok: !!v.primary.ok, act: act(v.primary.act) } : null }; };
  const out = { name: c.name, before: look(), startsBefore: starts.length, postsBefore: posts.slice() };
  if (c.press) { await cx.wzBkView(bt).primary.act(); out.after = look(); }
  out.posts = posts; out.starts = starts;
  return out;
}
(async () => { const out = []; for (const c of cases) out.push(await play(c)); console.log(JSON.stringify(out)); })().catch(e => { console.error(e && e.stack || e); process.exit(1); });
"""

KEY = "5a" * 32; MODEL = "snes-classic-edition"
STAGES = ("connect", "identify", "stage-loader", "stage-image", "start", "reconnect", "recognize")
CODES = ("stalled", "usb-stuck", "previous-running")
# advice never given on these screens: to switch the console off or on, to unplug or disconnect it, to use RESET or recovery mode again
ADVICE = re.compile(r"unplug|disconnect|\breset\b|power[- ]?cycle|switch (it|the console) (off|on)|turn (it|the console) (off|on)|recovery mode|hold", re.I)


def main():
    src = sys.argv[sys.argv.index("--source") + 1] if "--source" in sys.argv else os.path.join(HERE, "studio", "install.js")
    data = tempfile.mkdtemp(prefix="ccs-stall-web-")
    os.environ["CCS_STUDIO_DATA"] = data; os.environ["CCS_WORKBENCH_SETTINGS"] = os.path.join(data, "settings.json")
    os.environ["CCS_SESSION_RECORDS"] = os.path.join(data, "records")
    sys.path[:0] = [os.path.join(REPO, "tools", "companion"), HERE]
    import backup_task as bt
    live = subprocess.Popen([sys.executable, "-I", "-c", "import time; time.sleep(120)"])   # (a worker still running: only its process)
    dead = subprocess.Popen([sys.executable, "-I", "-c", "pass"]); dead.wait()             # (a worker that has ended)
    try: cases = cases_of(bt, live, dead)
    finally: live.terminate(); live.wait(10)
    en = {k: e["en"] for k, e in L10N.load().items() if k.startswith("studio.") and isinstance(e.get("en"), str)}   # (placeholders filled by the page)
    r = subprocess.run(["node", "-e", JS, src], input=json.dumps({"cases": cases, "en": en}), capture_output=True, text=True, encoding="utf-8")
    if r.returncode: print(r.stderr); print("RESULT: FAIL (the page's functions did not run)"); return 1
    page = {g["name"]: g for g in json.loads(r.stdout)}
    S = lambda k, **v: fill(en["studio.studio_install." + k], v)
    checks = []
    def ok(name, cond, detail=""): checks.append((name, bool(cond))); print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + str(detail)[:600]))
    def plain(x): return re.sub(r"\s+", " ", x).strip()
    def el(html, eid):
        """the text of the element with this id, its own nested elements included; None when it is not there"""
        m = re.search(r'<(\w+)\b[^>]*\bid="' + re.escape(eid) + r'"[^>]*>', html)
        if not m: return None
        depth, start, inner = 1, m.end(), None
        for t in re.finditer(r'<(/?)' + m.group(1) + r'\b[^>]*>', html[start:]):
            depth += -1 if t.group(1) else 1
            if depth == 0: inner = html[start:start + t.start()]; break
        return plain(re.sub(r"<[^>]*>", " ", html[start:] if inner is None else inner)).replace("&amp;", "&")

    # ---- 1. the stage under way
    x = page["stage"]["before"]; line = el(x["html"], "wzBkStage")
    want = S("wz_stage_now", what=S("wz_stage_stage_image")) + " · " + S("wz_stage_sent", done="1000000 B", total="4000000 B") + " · " + S("wz_stage_quiet", time="0:03")
    ok("the stage under way: what Studio waits for, the bytes sent and the time since the last progress", line == want, [line, want])
    ok("with the time so far beside it", S("wz_elapsed", time="2:05") in x["text"], x["text"])
    ok("the stage is named for the page (its own data, no markup)", 'data-stage="stage-image"' in x["html"])
    ok("while it is under way: Cancel is offered and on, no other step", x["quiet"] == {"label": S("cancel"), "off": False, "act": "cancel"} and x["primary"]["ok"] is False, [x["quiet"], x["primary"]])
    for g in STAGES:
        y = page["begin " + g]["before"]; line = el(y["html"], "wzBkStage")
        words = S("wz_stage_" + g.replace("-", "_"))
        ok(f"stage {g}: its own words, no bytes before any were counted, and the time since progress from its start",
           line == S("wz_stage_now", what=words) + " · " + S("wz_stage_quiet", time="0:00"), [line, words])
    for n in ("stage other", "stage timeout", "stage done", "stage cancel"):
        ok(f"{n}: no stage line", 'id="wzBkStage"' not in page[n]["before"]["html"], el(page[n]["before"]["html"], "wzBkStage"))
    ok("a task that ended: no stage line, even when its last stage was under way", 'id="wzBkStage"' not in page["stage after the end"]["before"]["html"])

    # ---- 2. Cancel chosen
    x = page["canceling"]["before"]
    ok("Cancel chosen: the button says Canceling and is off", x["quiet"] == {"label": S("canceling"), "off": True, "act": "cancel"}, x["quiet"])
    ok("and the note says the task stops at its next safe point", el(x["html"], "wzBkCanceling") == plain(S("wz_canceling_note")), el(x["html"], "wzBkCanceling"))
    ok("the stage stays shown while it stops", el(x["html"], "wzBkStage") is not None)
    ok("a canceled task that ended: no Canceling note", 'id="wzBkCanceling"' not in page["canceled, ended"]["before"]["html"])

    # ---- 3. Cancel unconfirmed
    for n, why in (("unconfirmed running", "wz_cancel_unconfirmed_running"), ("unconfirmed pending", "wz_cancel_unconfirmed_pending")):
        g = page[n]; x = g["before"]; box = el(x["html"], "wzCancelLost") or ""
        ok(f"{n}: said as unconfirmed, with its reason", 'id="wzCancelLost"' in x["html"] and plain(S("wz_cancel_unconfirmed")) in box and plain(S(why)) in box, box)
        ok(f"{n}: Check Again looks once more and Close leaves; nothing else is offered (no Back, no Cancel, no Try Again)",
           x["primary"] == {"label": S("check_again"), "ok": True, "act": "look"} and x["quiet"] == {"label": S("close"), "off": False, "act": "close"} and not x["back"], [x["primary"], x["quiet"]])
        ok(f"{n}: says what Check Again and Close do", plain(S("wz_cancel_unconfirmed_leave")) in box)
        ok(f"{n}: no advice to switch the console off, unplug it, use RESET or start recovery mode", not ADVICE.search(x["text"]), ADVICE.search(x["text"]) and x["text"])
        ok(f"{n}: Check Again sends one reading of the task's state and nothing else (no cancel, no end, no restart, no start)",
           g["postsBefore"] == [] and g["posts"] == ["backup-state"] and g["starts"] == [], [g["posts"], g["starts"]])
    y = page["unconfirmed running"]["after"]
    ok("still unconfirmed at that reading: the same screen", 'id="wzCancelLost"' in y["html"] and y["primary"]["act"] == "look")
    y = page["unconfirmed, then ended"]["after"]
    ok("ended at that reading: the result, canceled", 'id="wzCancelLost"' not in y["html"] and S("wz_setup_canceled") in (el(y["html"], "wzBkResult") or ""), y["text"])

    # ---- 4. the automatic part stopped
    for code in CODES:
        g = page["stopped " + code]; x = g["before"]; res = el(x["html"], "wzBkResult") or ""
        ok(f"{code}: the problem, and that nothing on the console was changed and the choices are kept",
           S("wz_setup_failed", problem="The automatic part did not move on.") in res and plain(S("wz_setup_nothing")) in res, res)
        ok(f"{code}: the backup and the choices are kept, and Try Again goes on without a new backup", el(x["html"], "wzBkKept") == plain(S("wz_stalled_kept")), el(x["html"], "wzBkKept"))
        ok(f"{code}: its own numbers under Technical details", "start: no progress for 60 s; 4.0 MB sent of 4.0 MB" in (el(x["html"], "wzBkStallTech") or "") or "start: no progress for 60 s; 4.0 MB sent of 4.0 MB" in x["html"], x["html"][-600:])
        ok(f"{code}: Try Again is offered, and nothing starts until it is pressed", x["primary"] == {"label": S("wz_bk_retry"), "ok": True, "act": "other"} and g["startsBefore"] == 0 and g["postsBefore"] == [], [x["primary"], g["startsBefore"]])
        ok(f"{code}: pressing Try Again starts Prepare Console once (the page's own start, which names no new backup)", g["starts"] == [["prepare"]], g["starts"])
        ok(f"{code}: no advice to switch the console off, unplug it, use RESET or start recovery mode", not ADVICE.search(res), res)
    x = page["stopped after a confirmation"]["before"]; res = el(x["html"], "wzBkResult") or ""
    ok("stopped after a confirmation was accepted: never said to be unchanged, and no kept line", plain(S("wz_setup_nothing")) not in res and 'id="wzBkKept"' not in x["html"]
       and plain(S("wz_setup_see_record")) in res, res)
    x = page["identify stopped"]["before"]; res = el(x["html"], "wzBkResult") or ""
    ok("an identification that stopped: nothing changed and the choices kept, but no word about a backup kept (none was made)", plain(S("wz_setup_nothing")) in res and 'id="wzBkKept"' not in x["html"], res)
    x = page["stopped, other code"]["before"]
    ok("another failure (no code of the three): no kept line and no stall details", 'id="wzBkKept"' not in x["html"] and 'id="wzBkStallTech"' not in x["html"])

    # ---- 5. the program said its last line but has not ended
    x = page["exit pending"]["before"]; note = el(x["html"], "wzBkExitPending")
    ok("canceled, its program not ended: the note that Windows still has its USB requests", note == plain(S("wz_exit_pending")) and S("wz_setup_canceled") in (el(x["html"], "wzBkResult") or ""), [note, x["text"]])
    ok("that note gives no advice to switch the console off, unplug it or use RESET", not ADVICE.search(note or ""))
    ok("once its program has ended: no note", 'id="wzBkExitPending"' not in page["exit ended"]["before"]["html"])
    x = page["stopped usb-stuck, exit pending"]["before"]
    ok("usb-stuck with its program not ended: the kept line and the exit note together", el(x["html"], "wzBkKept") is not None and el(x["html"], "wzBkExitPending") == plain(S("wz_exit_pending")), x["text"])

    bad = [n for n, v in checks if not v]
    print("RESULT:", "PASS" if not bad else "FAIL", f"({len(checks) - len(bad)}/{len(checks)})")
    return 0 if not bad else 1


def fill(m, v):
    for n, x in v.items(): m = m.replace("{" + n + "}", str(x))
    return m


def cases_of(bt, live, dead):
    """each case: a task's state as the helper gives it to the page (Task.public through JSON), and what is done on the page"""
    def state(mode="prepare", alive=True, tid=None, **f):
        t = bt.Task(mode, KEY, MODEL, False, ""); t.proc = live if alive else dead
        if tid: t.id = tid   # (a later state of the same task)
        for k, v in f.items(): setattr(t, k, v)
        with bt._lock: return json.loads(json.dumps(t.public()))
    now = time.monotonic
    def stage(name, st="progress", quiet=0.0, done=None, total=None):
        return {"stage": name, "state": st, "elapsed": 125.0, "quiet": quiet, "done": done, "total": total, "last": "stage-loader", "at": now()}
    def stopped(code, mode="prepare", **f):
        r = {"operation": mode, "state": "refused" if code == "previous-running" else "stalled", "code": code, "problem": "The automatic part did not move on.", "stage": "start",
             "detail": "start: no progress for 60 s; 4.0 MB sent of 4.0 MB"}
        return state(mode, False, state="done", result=r, **f)
    cases = [dict(name="stage", t0ms=125000, state=state(state="running", stage=stage("stage-image", quiet=3.0, done=1_000_000, total=4_000_000)))]
    cases += [dict(name="begin " + g, t0ms=1000, state=state(state="running", stage=stage(g, "begin"))) for g in STAGES]
    cases += [dict(name="stage other", state=state(state="running", stage=stage("other", "begin"))),
              dict(name="stage timeout", state=state(state="running", stage=stage("start", "timeout"))),
              dict(name="stage done", state=state(state="running", stage=stage("start", "done"))),
              dict(name="stage cancel", state=state(state="running", stage=stage("start", "cancel"))),
              dict(name="stage after the end", state=state(alive=False, state="failed", stage=stage("start", "progress"), error="The program ended."))]
    cases += [dict(name="canceling", state=state(state="running", stop=True, canceling=True, cancel_at=now(), stage=stage("reconnect", "begin"))),
              dict(name="canceled, ended", state=state(alive=False, state="done", stop=True, canceling=True, cancel_at=now() - 2, result={"operation": "prepare", "state": "canceled", "problem": "Canceled."}))]
    late = now() - bt.CANCEL_CONFIRM - 5
    unc = state(state="running", stop=True, canceling=True, cancel_at=late)
    pend = state(state="running", stop=True, canceling=True, cancel_at=late, exit={"code": 0, "io_pending": 2})
    cases += [dict(name="unconfirmed running", state=unc, press=True, answer=unc),
              dict(name="unconfirmed pending", state=pend, press=True, answer=pend),
              dict(name="unconfirmed, then ended", state=unc, press=True,
                   answer=state(alive=False, tid=unc["task"], state="canceled", stop=True, canceling=True, cancel_at=late))]
    cases += [dict(name="stopped " + c, state=stopped(c), press=True) for c in CODES]
    cases += [dict(name="stopped after a confirmation", state=stopped("stalled", confirmed=True)),
              dict(name="identify stopped", state=stopped("stalled", "identify")),
              dict(name="stopped, other code", state=state(alive=False, state="done", result={"operation": "prepare", "state": "refused", "code": "backup-required", "problem": "No backup stands for this console.", "detail": "x"}))]
    cases += [dict(name="exit pending", state=state(state="done", result={"operation": "prepare", "state": "canceled", "problem": "Canceled."}, exit={"code": 0, "io_pending": 1}, canceling=True, cancel_at=now())),
              dict(name="exit ended", state=state(alive=False, state="done", result={"operation": "prepare", "state": "canceled", "problem": "Canceled."}, exit={"code": 0, "io_pending": 1})),
              dict(name="stopped usb-stuck, exit pending", state=state(state="done", result={"operation": "prepare", "state": "stalled", "code": "usb-stuck", "problem": "A USB request did not return.",
                                                                                                "stage": "stage-image", "detail": "stage-image: a USB request did not return"}, exit={"code": 0, "io_pending": 1}))]
    return cases


if __name__ == "__main__": sys.exit(main())
