"""Set Up This Console: what the result says, from the worker's lines to the words on the page.

1. The wait for the console ended while its one request to end a console program stood refused or unconfirmed. The worker's result
   ("code": "restart-held", with the safe instruction and the reason as its "problem") is read by the Background Helper's own _read, told
   to the page by its own status (Task.public), and drawn by the page's own wzBkResultHtml from install.js with the generated English.
   Three results: a held cancellation, a held time limit, and an ordinary cancellation.
2. Prepare Console after its confirmation. The helper's own confirm and status answers (the plan from the worker's own event; the
   confirmation is never set here) are played through the page's own wzPrepConfirm, wzBkPoll and wzBkResultHtml: a step finished and a
   later one stopped; the same when a status asked for before the confirmation arrives after it; when the confirmation's own answer
   never comes (the next status tells it; a task that is no longer known leaves it open and said as not known, never as ended with
   nothing done); a result that records finished steps alone; and, before any confirmation, a cancellation, a confirmation the helper
   did not accept, and one that never reached it. Then an ordinary success. Every confirmation is made with the clock of the task's
   state the page saw last.

The stand-in worker is a few lines of JSON: no console, no USB and no Workbench program.

  python tools/rom-pipeline/test_backup_held_result.py [--source path/to/install.js]
"""
import io, json, os, queue, subprocess, sys, tempfile, threading, time

HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n as L10N

JS = r"""
const vm = require('vm'), src = process.argv[1], { cases, flows: flowCases, en } = JSON.parse(require('fs').readFileSync(0, 'utf8'));
const s = require('fs').readFileSync(src, 'utf8');
const i = s.indexOf('function wzBkOk('), j = s.indexOf('function wzRstKind(', i); if (i < 0 || j < 0) throw Error('not found: wzBkResultHtml');
const out = [];
for (const c of cases) {
  const cx = { CCSL10N: { t: (k, a) => { if (!(k in en)) throw Error('no message ' + k); let m = en[k]; for (const n in (a || {})) m = m.split('{' + n + '}').join(String(a[n])); return m; } },
    esc: x => String(x).replace(/[&<>"]/g, m => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[m])), WZ: { screen: 'setup' } };
  vm.createContext(cx); vm.runInContext(s.slice(i, j) + '\nthis.wzBkResultHtml=wzBkResultHtml;', cx);
  const html = cx.wzBkResultHtml(c.task);
  out.push({ name: c.name, html, text: html.replace(/<[^>]*>/g, ' ').replace(/&amp;/g, '&').replace(/\s+/g, ' ').trim() });
}
// Prepare Console: the helper's own answers, in the order given, through the page's own confirm, poll and result code
const k1 = s.indexOf('async function wzPrepConfirm('), k2 = s.indexOf('// ---- Install: the change', k1), p1 = s.indexOf('function wzBkPoll('), p2 = s.indexOf('function wzBkProc(', p1);
if (k1 < 0 || k2 < 0 || p1 < 0 || p2 < 0) throw Error('not found: wzPrepConfirm or wzBkPoll');
// (what the page keeps about a confirmation whose outcome is open: defined beside wzPrepSent; an earlier revision has none of it)
const c1 = s.indexOf('const WZ_CONF='), c2 = c1 < 0 ? -1 : s.indexOf('\n', s.indexOf('function wzPrepSent(', c1)), conf = c1 < 0 || c2 < 0 ? '' : s.slice(c1, c2) + '\n';
const never = n => () => { throw Error('not expected here: ' + n); };
async function play(c) {
  const posts = [], asofs = [], next = { confirm: null, state: null }; let tick = null;
  const cx = { CCSL10N: { t: (k, a) => { if (!(k in en)) throw Error('no message ' + k); let m = en[k]; for (const n in (a || {})) m = m.split('{' + n + '}').join(String(a[n])); return m; } },
    esc: x => String(x).replace(/[&<>"]/g, m => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[m])), WZ: { screen: 'setup', sid: 1, bt: Object.assign({}, c.start) },
    WZ_FIN_WAIT: 45000, WZ_FIN_LOST: 5, WZ_END_ASKS: 8, wzLive: () => true, wzRstWaiting: () => false, wzRstContact: never('wzRstContact'), wzRstEnded: never('wzRstEnded'),
    wzBkRetStart: never('wzBkRetStart'), wzBkProc: () => {}, wzDraw: () => {}, wzTimer: f => { tick = f; }, setTimeout: () => 0, $: () => null, document: { activeElement: null },
    hkPost: async (url, body) => { const bt = cx.WZ.bt, op = url.split('/').pop(); posts.push(op);
      if (body.task !== bt.task) throw Error('another task was named');
      if (op === 'backup-confirm') { if (body.digest !== bt.plan.digest || body.nonce !== bt.plan.nonce) throw Error('not the plan shown'); asofs.push(body.asof === undefined ? null : body.asof); return await next.confirm; }
      if (op === 'backup-state') return await next.state;
      throw Error('not expected here: ' + op); } };
  vm.createContext(cx); vm.runInContext(conf + s.slice(i, j) + s.slice(k1, k2) + s.slice(p1, p2) + '\nthis.wzBkResultHtml=wzBkResultHtml;this.wzPrepConfirm=wzPrepConfirm;this.wzBkPoll=wzBkPoll;', cx);
  const bt = cx.WZ.bt, seen = []; cx.wzBkPoll(); let held = null, heldRun = null;
  const look = () => { const html = cx.wzBkResultHtml(bt); return { confirmed: bt.confirmed === undefined ? null : bt.confirmed, open: bt.confOpen || 0, state: bt.state, final: !!bt.final, unknown: !!bt.confUnknown, gone: !!bt.gone,
    text: html.replace(/<[^>]*>/g, ' ').replace(/&amp;/g, '&').replace(/\s+/g, ' ').trim() }; };
  for (const st of c.steps) {
    if (st.do === 'confirm') { bt.confirming = true; next.confirm = st.answer; await cx.wzPrepConfirm(); }
    else if (st.do === 'status') { next.state = st.answer; await tick(); }
    else if (st.do === 'status-asked') { next.state = new Promise(r => { held = r; }); heldRun = tick(); await Promise.resolve(); }   // (asked for; its answer comes later)
    else if (st.do === 'status-arrives') { held(st.answer); await heldRun; }
    else throw Error('step ' + st.do);
    seen.push(Object.assign({ do: st.do }, look()));
  }
  return { name: c.name, seen, posts, asofs, text: seen[seen.length - 1].text };
}
(async () => { const flows = []; for (const c of flowCases) flows.push(await play(c)); console.log(JSON.stringify({ out, flows })); })().catch(e => { console.error(e && e.stack || e); process.exit(1); });
"""

PROBLEM = "The console is still finishing a task. Keep it on and leave the USB cable connected. The console's answer: result finish refused working (status 16)."
RESULTS = [   # (name, the worker's result line)
    ("held cancellation", {"event": "result", "state": "canceled", "code": "restart-held", "problem": PROBLEM}),
    ("held time limit", {"event": "result", "state": "refused", "code": "restart-held", "problem": PROBLEM}),
    ("ordinary cancellation", {"event": "result", "state": "canceled", "problem": "Canceled before the console answered. Nothing on the console was changed."}),
    ("ordinary cancellation with another code", {"event": "result", "state": "canceled", "code": "other", "problem": "Canceled before the console answered."}),
]


class Worker:
    """a worker that said one result line and ended"""
    def __init__(self, ev): self.stdout = io.BytesIO(json.dumps(ev).encode("utf-8") + b"\n"); self.stdin = io.BytesIO()
    def wait(self, *a): return 0
    def poll(self): return 0


class Session:
    """a worker that says its lines when told to, read by the helper's own _read on its own thread"""
    def __init__(self): self.q = queue.Queue(); self.stdout = self; self.stdin = self; self.sent = b""; self.ended = False; self.returncode = 0
    def write(self, b): self.sent += b; return len(b)   # (what the helper tells the worker)
    def flush(self): pass
    def readline(self): return self.q.get()
    def say(self, ev): self.q.put(json.dumps(ev).encode("utf-8") + b"\n")
    def close(self): self.q.put(b"")
    def wait(self, *a): self.ended = True; return 0
    def poll(self): return 0 if self.ended else None


STOPPED = "A later preparation step stopped."
PLAN = {"digest": "a" * 64, "nonce": "b" * 32, "text": "What Prepare Console will do.", "steps": []}


def prepare_flows(bt):
    """the scenarios of part 2: the page's task at the plan, the steps with the helper's own answers, and what the helper knows"""
    wire = lambda x: json.loads(json.dumps(x))   # (as the page gets it: through JSON)
    lost = {"ok": False, "error": "no answer", "unreachable": True}   # (what the page's request gives when no answer comes)
    def until(cond):
        end = time.time() + 10
        while not cond():
            if time.time() > end: raise RuntimeError("the helper did not get there")
            time.sleep(0.01)
    def at_plan():
        t = bt.Task("prepare", None, None, False, "check"); t.state = "running"; w = Session(); t.proc = w; bt._task = t
        th = threading.Thread(target=bt._read, args=(t,), daemon=True); th.start()
        w.say({"event": "prep-plan", "plan": PLAN}); until(lambda: bt.status(t.id)["state"] == "plan")
        return t, w, th
    def result(t, w, th, ev):
        w.say(ev); w.close(); th.join(10); return wire(bt.status(t.id))
    stopped = {"event": "result", "operation": "prepare", "state": "stopped", "done": ["nstart"], "record": "check.json", "problem": STOPPED}
    canceled = {"event": "result", "operation": "prepare", "state": "canceled", "done": [], "problem": "Canceled."}
    flows = []
    def add(name, start, steps, t, **more): flows.append(dict(name=name, start=start, steps=steps, helper=dict(confirmed=t.confirmed, sent=t.proc.sent.decode("utf-8"), **more)))

    # a step finished, a later one stopped
    t, w, th = at_plan(); before = wire(bt.status(t.id)); reply = wire(bt.confirm(t.id, PLAN["digest"], PLAN["nonce"], before["clock"])); running = wire(bt.status(t.id)); after = result(t, w, th, stopped)
    add("stopped after a step", before, [dict(do="confirm", answer=reply), dict(do="status", answer=running), dict(do="status", answer=after)], t, reply=reply, running=running, after=after)
    # the same; a status asked for before the confirmation arrives after it
    t, w, th = at_plan(); before = wire(bt.status(t.id)); older = wire(bt.status(t.id)); reply = wire(bt.confirm(t.id, PLAN["digest"], PLAN["nonce"], before["clock"])); after = result(t, w, th, stopped)
    add("an older status after the confirmation", before, [dict(do="status-asked"), dict(do="confirm", answer=reply), dict(do="status-arrives", answer=older), dict(do="status", answer=after)], t, older=older)
    # the confirmation's own answer never comes; the next status tells it
    t, w, th = at_plan(); before = wire(bt.status(t.id)); bt.confirm(t.id, PLAN["digest"], PLAN["nonce"], before["clock"]); running = wire(bt.status(t.id)); after = result(t, w, th, stopped)
    add("the confirmation's answer missed, told by the next status", before, [dict(do="confirm", answer=lost), dict(do="status", answer=running), dict(do="status", answer=after)], t)
    # the confirmation's own answer never comes, and the result is the first thing the page hears
    t, w, th = at_plan(); before = wire(bt.status(t.id)); bt.confirm(t.id, PLAN["digest"], PLAN["nonce"], before["clock"]); after = result(t, w, th, stopped)
    add("the confirmation's answer missed, then the result", before, [dict(do="confirm", answer=lost), dict(do="status", answer=after)], t)
    # the confirmation's own answer never comes, and the task is no longer known
    t, w, th = at_plan(); before = wire(bt.status(t.id)); bt.confirm(t.id, PLAN["digest"], PLAN["nonce"], before["clock"]); result(t, w, th, stopped); bt._task = None; gone = wire(bt.status(t.id))
    add("the confirmation's answer missed, then the task is not known", before, [dict(do="confirm", answer=lost), dict(do="status", answer=gone)], t, gone=gone)
    # a result that records finished steps, on a page that was never told of the confirmation
    t, w, th = at_plan(); before = wire(bt.status(t.id)); bt.confirm(t.id, PLAN["digest"], PLAN["nonce"], before["clock"]); after = result(t, w, th, stopped); bare = dict(after); bare.pop("confirmed", None)
    add("a record of finished steps alone", before, [dict(do="status", answer=bare)], t)
    # before any confirmation: canceled at the plan
    t, w, th = at_plan(); before = wire(bt.status(t.id)); bt.cancel(t.id); after = result(t, w, th, canceled)
    add("canceled at the plan", before, [dict(do="status", answer=after)], t, after=after)
    # before any confirmation: the helper did not accept it (the plan it holds by then is another one), then canceled
    t, w, th = at_plan(); before = wire(bt.status(t.id)); w.say({"event": "prep-plan", "plan": dict(PLAN, digest="c" * 64)}); until(lambda: bt.status(t.id)["plan"]["digest"] == "c" * 64)
    refused = wire(bt.confirm(t.id, PLAN["digest"], PLAN["nonce"], before["clock"])); bt.cancel(t.id); after = result(t, w, th, canceled)
    add("a confirmation the helper did not accept, then canceled", before, [dict(do="confirm", answer=refused), dict(do="status", answer=after)], t, refused=refused)
    # before any confirmation: the request never reached the helper, then canceled
    t, w, th = at_plan(); before = wire(bt.status(t.id)); bt.cancel(t.id); after = result(t, w, th, canceled)
    add("a confirmation that never arrived, then canceled", before, [dict(do="confirm", answer=lost), dict(do="status", answer=after)], t)
    # an ordinary success
    t, w, th = at_plan(); before = wire(bt.status(t.id)); reply = wire(bt.confirm(t.id, PLAN["digest"], PLAN["nonce"], before["clock"]))
    after = result(t, w, th, {"event": "result", "operation": "prepare", "state": "prepared", "done": ["nstart", "kernel"], "record": "check.json"})
    add("an ordinary success", before, [dict(do="confirm", answer=reply), dict(do="status", answer=after)], t, after=after)
    return flows


def main():
    src = sys.argv[sys.argv.index("--source") + 1] if "--source" in sys.argv else os.path.join(HERE, "studio", "install.js")
    data = tempfile.mkdtemp(prefix="ccs-held-")
    os.environ["CCS_STUDIO_DATA"] = data; os.environ["CCS_WORKBENCH_SETTINGS"] = os.path.join(data, "settings.json")
    sys.path[:0] = [os.path.join(REPO, "tools", "companion"), HERE]
    import backup_task as bt
    cases = []
    for name, ev in RESULTS:
        t = bt.Task("prepare", None, None, False, "check"); t.state = "running"; t.stop = ev["state"] == "canceled"; t.proc = Worker(ev)
        bt._task = t; bt._read(t)
        cases.append({"name": name, "task": json.loads(json.dumps(bt.status(t.id)))})   # (as the page gets it: through JSON)
    flows = prepare_flows(bt)
    en = {k: e["en"] for k, e in L10N.load().items() if k.startswith("studio.studio_install.wz_") and isinstance(e.get("en"), str)}   # (placeholders filled by the page)
    r = subprocess.run(["node", "-e", JS, src], input=json.dumps({"cases": cases, "flows": flows, "en": en}), capture_output=True, text=True, encoding="utf-8")
    if r.returncode: print(r.stderr); print("RESULT: FAIL (the page's function did not run)"); return 1
    page = json.loads(r.stdout); got = {g["name"]: g for g in page["out"]}; helper = {c["name"]: c["task"] for c in cases}
    canceled, nothing = en["studio.studio_install.wz_setup_canceled"], en["studio.studio_install.wz_setup_nothing"]
    failed = en["studio.studio_install.wz_setup_failed"].replace("{problem}", PROBLEM)
    checks = []
    def ok(name, cond, detail=""): checks.append((name, cond)); print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + str(detail)[:400]))
    for name in got: print("  " + name + ": " + got[name]["text"])
    h, g = helper["held cancellation"], got["held cancellation"]
    ok("held cancellation: the helper's result keeps the code and the reason", h["result"].get("code") == "restart-held" and h["result"]["problem"] == PROBLEM, h["result"])
    ok("held cancellation: canceled, then the instruction with the reason, then one line about what was changed", g["text"] == f"{canceled} {PROBLEM} {nothing}", g["text"])
    ok("held cancellation: the instruction is drawn as a warning", 'id="wzBkHeld"' in g["html"], g["html"])
    h, g = helper["held time limit"], got["held time limit"]
    ok("held time limit: the helper's result keeps the code and the reason", h["result"].get("code") == "restart-held" and h["result"]["problem"] == PROBLEM, h["result"])
    ok("held time limit: the instruction with the reason is the result's reason, then one line about what was changed", g["text"] == f"{failed} {nothing}", g["text"])
    for name in ("ordinary cancellation", "ordinary cancellation with another code"):
        h, g = helper[name], got[name]
        ok(name + ": no code is passed on", "code" not in h["result"], h["result"])
        ok(name + ": canceled and one line about what was changed, with no warning", g["text"] == f"{canceled} {nothing}" and 'id="wzBkHeld"' not in g["html"], g["text"])
    for name, g in got.items():
        ok(name + ": 'Nothing on the console was changed.' is said once", g["text"].count("Nothing on the console was changed.") == 1, g["text"])
        ok(name + ": nothing says to switch the console off or unplug it", not any(w in g["text"].lower() for w in ("unplug", "switch the console off", "switch it off", "reset")), g["text"])
    ok("the canceled sentence says nothing about what was changed (the line under it does)", "changed" not in canceled, canceled)
    # ---- Prepare Console after its confirmation
    fl = {g["name"]: g for g in page["flows"]}; hp = {c["name"]: c["helper"] for c in flows}
    see = en["studio.studio_install.wz_setup_see_record"]; stopped = en["studio.studio_install.wz_setup_failed"].replace("{problem}", STOPPED)
    gone = en["studio.studio_install.wz_setup_failed"].replace("{problem}", en["studio.studio_install.wz_bk_task_gone"])
    for name in fl: print("  " + name + ": " + fl[name]["text"])
    last = lambda n: fl[n]["seen"][-1]
    confirms = lambda n: fl[n]["posts"].count("backup-confirm")
    n = "stopped after a step"; h = hp[n]
    ok(n + ": the helper says the confirmation in its answer to it, in the status after it and with the result", h["reply"].get("confirmed") is True and h["running"].get("confirmed") is True and h["after"].get("confirmed") is True, [h["reply"].get("confirmed"), h["running"].get("confirmed"), h["after"].get("confirmed")])
    ok(n + ": the helper's result records the finished step", h["after"]["result"]["done"] == ["nstart"] and h["after"]["result"]["state"] == "stopped", h["after"]["result"])
    ok(n + ": the page has the confirmation from the answer on", [x["confirmed"] for x in fl[n]["seen"]] == [True, True, True], fl[n]["seen"])
    ok(n + ": the result says that changes may have been made", last(n)["text"] == f"{stopped} {see}", last(n)["text"])
    n = "an older status after the confirmation"
    ok(n + ": the older status says no confirmation (it was made before it)", hp[n]["older"].get("confirmed") is False and hp[n]["older"]["state"] == "plan", hp[n]["older"])
    ok(n + ": it does not undo the confirmation or bring the plan back", fl[n]["seen"][2]["confirmed"] is True and fl[n]["seen"][2]["state"] == "running", fl[n]["seen"][2])
    ok(n + ": the result says that changes may have been made", last(n)["text"] == f"{stopped} {see}", last(n)["text"])
    n = "the confirmation's answer missed, told by the next status"
    ok(n + ": nothing is called unchanged while the answer is missing", fl[n]["seen"][0]["confirmed"] is not True and fl[n]["seen"][0]["open"] == 1 and "Nothing on the console was changed" not in fl[n]["seen"][0]["text"], fl[n]["seen"][0])
    ok(n + ": the next status tells the page", fl[n]["seen"][1]["confirmed"] is True and fl[n]["seen"][1]["state"] == "running", fl[n]["seen"][1])
    ok(n + ": the result says that changes may have been made", last(n)["text"] == f"{stopped} {see}", last(n)["text"])
    n = "the confirmation's answer missed, then the result"
    ok(n + ": the result says that changes may have been made", last(n)["confirmed"] is True and last(n)["text"] == f"{stopped} {see}", last(n))
    n = "the confirmation's answer missed, then the task is not known"
    ok(n + ": the helper no longer knows the task", hp[n]["gone"].get("code") == "no-task", hp[n]["gone"])
    ok(n + ": the confirmation stays open and is said as not known: the task is not shown as ended, and nothing is called unchanged",
       last(n)["open"] == 1 and last(n)["unknown"] and last(n)["gone"] and not last(n)["final"] and last(n)["confirmed"] is not True and "Nothing on the console was changed" not in last(n)["text"], last(n))
    n = "a record of finished steps alone"
    ok(n + ": the result says that changes may have been made", last(n)["confirmed"] is not True and last(n)["text"] == f"{stopped} {see}", last(n))
    for n in ("stopped after a step", "an older status after the confirmation", "the confirmation's answer missed, told by the next status", "the confirmation's answer missed, then the result",
              "the confirmation's answer missed, then the task is not known", "a record of finished steps alone"):
        since = next((k for k, x in enumerate(fl[n]["seen"]) if x["do"] == "confirm"), 0)   # (from the confirmation on, where the page made one)
        ok(n + ": 'Nothing on the console was changed.' is never said", not any("Nothing on the console was changed" in x["text"] for x in fl[n]["seen"][since:]), [x["text"] for x in fl[n]["seen"]])
        ok(n + ": the helper accepted the confirmation once and sent it to the worker once", hp[n]["confirmed"] is True and hp[n]["sent"].count('"prepare-confirm"') == 1, hp[n])
    for n in ("canceled at the plan", "a confirmation the helper did not accept, then canceled", "a confirmation that never arrived, then canceled"):
        ok(n + ": the helper accepted no confirmation and sent none to the worker", hp[n]["confirmed"] is False and "prepare-confirm" not in hp[n]["sent"], hp[n])
        ok(n + ": canceled, and one line that nothing was changed", last(n)["confirmed"] is False and last(n)["text"] == f"{canceled} {nothing}", last(n))
    ok("a confirmation the helper did not accept: the helper's answer says so", hp["a confirmation the helper did not accept, then canceled"]["refused"].get("code") == "plan", hp["a confirmation the helper did not accept, then canceled"]["refused"])
    ok("a confirmation that never arrived: it stays open until the task itself says it ended without one", fl["a confirmation that never arrived, then canceled"]["seen"][0]["open"] == 1 and last("a confirmation that never arrived, then canceled")["open"] == 0, fl["a confirmation that never arrived, then canceled"]["seen"])
    n = "an ordinary success"
    ok(n + ": the helper's result is prepared, with the confirmation", hp[n]["after"]["result"].get("prepared") is True and hp[n]["after"].get("confirmed") is True, hp[n]["after"])
    ok(n + ": the page says the console is prepared", last(n)["text"] == "✓ " + en["studio.studio_install.wz_setup_done"], last(n)["text"])
    ok("each confirmation was sent with the clock of the task's state the page had", all(fl[n]["asofs"] == [c["start"]["clock"]] * confirms(n) for n in fl for c in flows if c["name"] == n),
       {n: fl[n]["asofs"] for n in fl})
    ok("each confirmation was asked for once (never repeated by the page)", all(confirms(n) == sum(1 for st in next(c for c in flows if c["name"] == n)["steps"] if st["do"] == "confirm") for n in fl), {n: confirms(n) for n in fl})
    bad = [n for n, v in checks if not v]
    print("RESULT:", "PASS" if not bad else "FAIL", f"({len(checks) - len(bad)}/{len(checks)})"); return 0 if not bad else 1


if __name__ == "__main__": sys.exit(main())
