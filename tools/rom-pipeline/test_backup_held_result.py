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
3. Prepare Console canceled at the plan, before any confirmation, with nothing left to decide: the helper closes the worker's input by
   itself and sends it nothing more; while that program on this PC is closing, the page's own wzExitOpenView says so in one line, with
   the canceled result as a status (not an error), Close, and nothing to press (no Check Again). Its last line with no USB request
   pending changes none of that; one with some pending says so once, with Check Again. A program that stays open past the helper's
   wait, or past the page's own, is said as ending, with Check Again; when no answer came for the page's whole wait, or the helper no
   longer knows the task while a console task's program of this app still runs, that its end could not be confirmed, with Check Again
   and Close (never Try Again); once it has ended, or nothing runs, the canceled result alone.
4. The page's own wait for that program to end, through its own wzBkPoll with a controlled clock and the helper's own states: readings
   that fail, a reading that hangs (no second one meanwhile), answers that keep saying closing, an older answer, one about another
   task, a task another one replaced, and its last line with no USB request pending or with some. Each is said once the wait is over,
   and a later answer settles it; nothing but a reading of the task's state is ever sent. The helper sends that count once, so an
   answer whose count alone changes is derived from its own: it is drawn again each time.

The stand-in worker is a few lines of JSON: no console, no USB and no Workbench program.

  python tools/rom-pipeline/test_backup_held_result.py [--source path/to/install.js]
"""
import io, json, os, queue, subprocess, sys, tempfile, threading, time

HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n as L10N

JS = r"""
const vm = require('vm'), src = process.argv[1], { cases, flows: flowCases, exits, waits: waitCases, en } = JSON.parse(require('fs').readFileSync(0, 'utf8'));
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
    WZ_FIN_WAIT: 45000, WZ_FIN_LOST: 5, WZ_END_ASKS: 8, WZ_CANCEL_WAIT: 20000, wzLive: () => true, wzRstWaiting: () => false, wzRstContact: never('wzRstContact'), wzRstEnded: never('wzRstEnded'),
    wzBkRetStart: never('wzBkRetStart'), wzBkProc: () => {}, wzDraw: () => {}, wzTimer: f => { tick = f; }, setTimeout: () => 0, $: () => null, document: { activeElement: null },
    hkPost: async (url, body) => { const bt = cx.WZ.bt, op = url.split('/').pop(); posts.push(op);
      if (body.task !== bt.task) throw Error('another task was named');
      if (op === 'backup-confirm') { if (body.digest !== bt.plan.digest || body.nonce !== bt.plan.nonce) throw Error('not the plan shown'); asofs.push(body.asof === undefined ? null : body.asof); return await next.confirm; }
      if (op === 'backup-state') return await next.state;
      throw Error('not expected here: ' + op); } };
  vm.createContext(cx); vm.runInContext(conf + s.slice(i, j) + s.slice(k1, k2) + s.slice(p1, p2) + s.slice(e1, e2) + '\nthis.wzBkResultHtml=wzBkResultHtml;this.wzPrepConfirm=wzPrepConfirm;this.wzBkPoll=wzBkPoll;', cx);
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
// a task that is over whose program on this PC has not ended: the page's own wzExitOpen and wzExitOpenView, with the result above it
const e1 = s.indexOf('function wzExitOpen('), e2 = s.indexOf('async function wzCancelLook(', e1); if (e1 < 0 || e2 < 0) throw Error('not found: wzExitOpenView');
const ended = [];
for (const c of exits) {
  const cx = { CCSL10N: { t: (k, a) => { if (!(k in en)) throw Error('no message ' + k); let m = en[k]; for (const n in (a || {})) m = m.split('{' + n + '}').join(String(a[n])); return m; } },
    esc: x => String(x).replace(/[&<>"]/g, m => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[m])), WZ: { screen: 'setup' }, wzClose: () => 'close', wzCancelLook: () => 'look',
    WZ_CANCEL_WAIT: 20000, Date: { now: () => (c.clock || {}).now || 0 }, wzRstEnded: never('wzRstEnded') };
  vm.createContext(cx); vm.runInContext(s.slice(i, j) + s.slice(e1, e2) + '\nthis.wzBkResultHtml=wzBkResultHtml;this.wzExitOpen=wzExitOpen;this.wzExitOpenView=wzExitOpenView;'
    + 'this.wzBkMissing=typeof wzBkMissing==="function"?wzBkMissing:null;this.wzExitClock=typeof wzExitClock==="function"?wzExitClock:null;', cx);
  const bt = c.task;
  if (c.missing) { if (cx.wzBkMissing) cx.wzBkMissing(bt, c.missing); else Object.assign(bt, { final: true, alive: false, gone: true }); }   // (an earlier page: what its poll did)
  if (c.clock) { bt.exitAt = c.clock.exitAt; bt.seenAt = c.clock.seenAt; }
  if (cx.wzExitClock) cx.wzExitClock(bt);
  const html = cx.wzBkResultHtml(bt), open = cx.wzExitOpen(bt), v = open ? cx.wzExitOpenView(bt, html) : { html };
  ended.push({ name: c.name, open, gone: !!bt.gone, late: bt.exitLate || 0, html: v.html, text: v.html.replace(/<[^>]*>/g, ' ').replace(/&amp;/g, '&').replace(/\s+/g, ' ').trim(),
    primary: v.primary ? { label: v.primary.label, ok: !!v.primary.ok, act: v.primary.act() || null } : null, quiet: v.quiet ? { label: v.quiet.label, act: v.quiet.act() } : null });
}
// the page's own wait for that program to end: its own wzBkPoll, the helper's own states, readings that fail or hang, a controlled clock
async function waits(c) {
  const posts = []; let tick = null, clock = 1000, hang = null, draws = 0;
  const cx = { CCSL10N: { t: (k, a) => { if (!(k in en)) throw Error('no message ' + k); let m = en[k]; for (const n in (a || {})) m = m.split('{' + n + '}').join(String(a[n])); return m; } },
    esc: x => String(x).replace(/[&<>"]/g, m => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[m])), WZ: { screen: 'setup', sid: 1, bt: Object.assign({}, c.start) },
    WZ_FIN_WAIT: 45000, WZ_FIN_LOST: 5, WZ_END_ASKS: 8, WZ_CANCEL_WAIT: 20000, Date: { now: () => clock }, wzLive: () => true, wzRstWaiting: () => false, wzRstContact: never('wzRstContact'), wzRstEnded: never('wzRstEnded'),
    wzBkRetStart: never('wzBkRetStart'), wzBkProc: () => {}, wzDraw: () => { draws++; }, wzTimer: f => { tick = f; }, setTimeout: () => 0, $: () => null, document: { activeElement: null }, wzClose: () => 'close', wzCancelLook: () => 'look',
    hkPost: async (url, body) => { const op = url.split('/').pop(); posts.push(op); if (op !== 'backup-state' || body.task !== cx.WZ.bt.task) throw Error('not expected here: ' + op);
      return await next; } };
  let next = null;
  vm.createContext(cx); vm.runInContext(conf + s.slice(i, j) + s.slice(k1, k2) + s.slice(p1, p2) + s.slice(e1, e2) + '\nthis.wzBkResultHtml=wzBkResultHtml;this.wzBkPoll=wzBkPoll;this.wzExitOpen=wzExitOpen;this.wzExitOpenView=wzExitOpenView;', cx);
  const bt = cx.WZ.bt, seen = []; cx.wzBkPoll();
  const look = (d) => { const html = cx.wzBkResultHtml(bt), open = cx.wzExitOpen(bt), v = open ? cx.wzExitOpenView(bt, html) : { html };
    return { do: d, at: clock - 1000, open, alive: !!bt.alive, gone: !!bt.gone, state: bt.state, late: bt.exitLate || 0, posts: posts.length, draws, primary: v.primary ? v.primary.label : null, quiet: v.quiet ? v.quiet.label : null,
      html: v.html,
      text: v.html.replace(/<[^>]*>/g, ' ').replace(/&amp;/g, '&').replace(/\s+/g, ' ').trim() }; };
  for (const st of c.steps) {
    for (let n = 0; n < (st.times || 1); n++) {
      clock += st.ms || 700;
      if (st.do === 'status') { next = Promise.resolve(st.answer); await tick(); }
      else if (st.do === 'fail') { next = Promise.resolve({ ok: false, error: 'no answer', unreachable: true }); await tick(); }
      else if (st.do === 'hang') { next = new Promise(r => { hang = r; }); hang.run = tick(); await Promise.resolve(); }
      else if (st.do === 'tick') { await tick(); }
      else if (st.do === 'arrive') { const h = hang; h(st.answer); await h.run; }
      else throw Error('step ' + st.do);
    }
    seen.push(look(st.do));
  }
  return { name: c.name, seen, posts: [...new Set(posts)] };
}
(async () => { const flows = [], waited = []; for (const c of flowCases) flows.push(await play(c)); for (const c of waitCases) waited.push(await waits(c)); console.log(JSON.stringify({ out, flows, ended, waited })); })().catch(e => { console.error(e && e.stack || e); process.exit(1); });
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


class Lingers(Session):
    """a worker whose input is apart from its output: closing its input does not end it; it ends when told to here (end)"""
    def __init__(self): super().__init__(); self.stdin = self.Input(self)
    class Input:
        def __init__(self, w): self.w = w; self.closed = False
        def write(self, b): self.w.sent += b; return len(b)
        def flush(self): pass
        def close(self): self.closed = True
    def end(self): self.ended = True; self.q.put(b"")


def until(cond, what="the helper did not get there"):
    end = time.time() + 10
    while not cond():
        if time.time() > end: raise RuntimeError(what)
        time.sleep(0.01)


STOPPED = "A later preparation step stopped."
PLAN = {"digest": "a" * 64, "nonce": "b" * 32, "text": "What Prepare Console will do.", "steps": []}


def prepare_flows(bt):
    """the scenarios of part 2: the page's task at the plan, the steps with the helper's own answers, and what the helper knows"""
    wire = lambda x: json.loads(json.dumps(x))   # (as the page gets it: through JSON)
    lost = {"ok": False, "error": "no answer", "unreachable": True}   # (what the page's request gives when no answer comes)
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


def exit_cases(bt):
    """parts 3 and 4: the helper's own states, as the page gets them, of Prepare Console canceled at the plan while its program on this
    PC closes (then its last line, with no USB request pending or with two), past the helper's wait and once it has ended; and its answer
    about that task once another task has taken its place while a program still runs, and once nothing runs"""
    wire = lambda x: json.loads(json.dumps(x))
    def canceled():
        t = bt.Task("prepare", None, None, False, "check"); t.state = "running"; w = Lingers(); t.proc = w; bt._task = t
        th = threading.Thread(target=bt._read, args=(t,), daemon=True); th.start()
        w.say({"event": "prep-plan", "plan": PLAN}); until(lambda: bt.status(t.id)["state"] == "plan", "the helper did not get to the plan")
        plan = wire(bt.status(t.id))
        bt.cancel(t.id); w.say({"event": "result", "operation": "prepare", "state": "canceled", "done": [], "problem": "Canceled."})
        until(lambda: w.stdin.closed, "the helper did not let the worker go")
        return t, w, th, plan, wire(bt.status(t.id))
    def last(t, w, n):   # (the worker's last line, with n of its USB requests still pending in Windows)
        w.say({"event": "exiting", "code": 0, "io_pending": n}); until(lambda: bt.status(t.id)["exit"] is not None, "the helper did not read the last line")
        return wire(bt.status(t.id))
    a, wa, tha, plan_a, closing_a = canceled(); sent = wa.sent.decode("utf-8")
    series = [wire(bt.status(a.id)) for _ in range(30)]   # (answers that keep saying closing, each with its own clock)
    b, wb, thb, _, closing_b = canceled(); exit0 = last(b, wb, 0)
    c, wc, thc, _, closing_c = canceled(); exit2 = last(c, wc, 2)
    bt._task = b; taken = wire(bt.status(a.id))   # (another task took its place, and a console task's program of this app still runs)
    bt._task = a; a.released -= bt.EXIT_WAIT + 1; waited = wire(bt.status(a.id))   # (as if the helper's wait had passed)
    wa.end(); tha.join(10); ended_a = wire(bt.status(a.id))
    bt._task = b; wb.end(); thb.join(10); ended_b = wire(bt.status(b.id))
    bt._task = c; wc.end(); thc.join(10); ended_c = wire(bt.status(c.id))
    bt._task = None; gone = wire(bt.status(a.id))   # (and once nothing runs)
    late1, late2 = dict(now=22000, exitAt=1000, seenAt=21500), dict(now=22000, exitAt=1000, seenAt=1000)
    exits = [dict(name="closing", task=closing_a), dict(name="past the wait", task=waited), dict(name="ended", task=ended_a),
             dict(name="its last line, nothing pending", task=exit0), dict(name="its last line, two pending", task=exit2),
             dict(name="past the page's own wait", task=closing_a, clock=late1), dict(name="no answer for the page's whole wait", task=closing_a, clock=late2),
             dict(name="another task took its place", task=closing_a, missing=taken), dict(name="two pending, then another task took its place", task=exit2, missing=taken),
             dict(name="not known, and nothing runs", task=closing_a, missing=gone)]
    st = lambda x: dict(do="status", answer=x)
    waits = [dict(name="readings that fail", start=closing_a, steps=[dict(do="fail", times=10), dict(do="fail", times=21), st(ended_a)]),
             dict(name="a reading that hangs", start=closing_a, steps=[dict(do="hang"), dict(do="tick", times=10), dict(do="tick", times=20), dict(do="arrive", answer=ended_a)]),
             dict(name="answers that keep saying closing", start=closing_a, steps=[st(x) for x in series] + [st(ended_a)]),
             dict(name="an older answer and one about another task", start=series[-1], steps=[st(plan_a), st(exit2), st(ended_a)]),
             dict(name="another task took its place, then nothing runs", start=closing_a, steps=[st(taken), st(taken), st(gone)]),
             dict(name="closing, then its last line with nothing pending", start=closing_b, steps=[st(exit0), st(ended_b)]),
             dict(name="closing, then its last line with two pending", start=closing_c, steps=[st(exit2), st(ended_c)]),
             # (the count alone changes, nothing else: derived from the helper's own answer, which says the count once)
             dict(name="the count alone changes", start=exit0, steps=[st(dict(exit0, exit=dict(exit0["exit"], io_pending=2), clock=exit0["clock"] + 0.001)),
                                                                      st(dict(exit0, exit=dict(exit0["exit"], io_pending=0), clock=exit0["clock"] + 0.002))])]
    helper = dict(closing=closing_a, waited=waited, ended=ended_a, exit0=exit0, exit2=exit2, taken=taken, gone=gone, series=series)
    return exits, waits, dict(sent=sent, closed=wa.stdin.closed), helper


def main():
    src = sys.argv[sys.argv.index("--source") + 1] if "--source" in sys.argv else os.path.join(HERE, "studio", "install.js")
    data = tempfile.mkdtemp(prefix="ccs-held-")
    os.environ["CCS_STUDIO_DATA"] = data; os.environ["CCS_WORKBENCH_SETTINGS"] = os.path.join(data, "settings.json")
    os.environ["CCS_SESSION_RECORDS"] = os.path.join(data, "sessions")   # (no other console task's program on this PC counts here)
    sys.path[:0] = [os.path.join(REPO, "tools", "companion"), HERE]
    import backup_task as bt
    cases = []
    for name, ev in RESULTS:
        t = bt.Task("prepare", None, None, False, "check"); t.state = "running"; t.stop = ev["state"] == "canceled"; t.proc = Worker(ev)
        bt._task = t; bt._read(t)
        cases.append({"name": name, "task": json.loads(json.dumps(bt.status(t.id)))})   # (as the page gets it: through JSON)
    flows = prepare_flows(bt); exits, waits, worker, hx = exit_cases(bt)
    en = {k: e["en"] for k, e in L10N.load().items() if k.startswith("studio.studio_install.") and isinstance(e.get("en"), str)}   # (placeholders filled by the page)
    r = subprocess.run(["node", "-e", JS, src], input=json.dumps({"cases": cases, "flows": flows, "exits": exits, "waits": waits, "en": en}), capture_output=True, text=True, encoding="utf-8")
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
    # ---- 3. canceled at the plan: the program on this PC closes by itself
    ex = {g["name"]: g for g in page["ended"]}; ht = {c["name"]: c["task"] for c in exits if "clock" not in c and "missing" not in c}
    for name in ex: print("  " + name + ": " + ex[name]["text"])
    closing = en["studio.studio_install.wz_exit_closing"]; close_label = en["studio.studio_install.close"]
    ok("canceled at the plan: the helper closed the worker's input and sent it nothing but the Cancel", worker["closed"] is True and [json.loads(x)["cmd"] for x in worker["sent"].splitlines()] == ["cancel"], worker)
    g, h = ex["closing"], ht["closing"]
    ok("while it closes: the helper says so (closing, nothing pending), the task still alive", h["unresolved"] == {"why": "closing", "pending": 0} and h["alive"] is True and h["result"]["state"] == "canceled", h.get("unresolved"))
    ok("while it closes: canceled, nothing was changed, then one line that the program is closing", g["open"] and g["text"] == f"{canceled} {nothing} {closing}", g["text"])
    ok("while it closes: the canceled result is a status, not an error", 'class="msg" role="status" id="wzBkResult"' in g["html"] and 'msg bad' not in g["html"] and 'role="alert"' not in g["html"], g["html"][:300])
    ok("while it closes: Close leaves; nothing to press for it (no Check Again)", g["quiet"] == {"label": close_label, "act": "close"} and g["primary"]["ok"] is False and g["primary"]["act"] is None
       and g["primary"]["label"] == en["studio.studio_install.wz_busy_wait"] and en["studio.studio_install.check_again"] not in g["text"], (g["primary"], g["quiet"]))
    ok("while it closes: no instruction to stop or end anything, and nothing about the POWER switch", 'id="wzBkExitWait"' not in g["html"] and 'id="wzBkExitOpen"' not in g["html"] and "wzpower" not in g["html"], g["html"])
    g, h = ex["past the wait"], ht["past the wait"]
    ok("still open past the helper's wait: said as ending, with Check Again (a read only) and Close", h["unresolved"] == {"why": "ending", "pending": 0} and g["open"] and 'id="wzBkExitWait"' in g["html"]
       and g["primary"] == {"label": en["studio.studio_install.check_again"], "ok": True, "act": "look"} and g["quiet"] == {"label": close_label, "act": "close"}, (h.get("unresolved"), g["primary"]))
    g, h = ex["ended"], ht["ended"]
    ok("once it has ended: nothing unresolved, and the canceled result alone, as a status", h["unresolved"] is None and h["alive"] is False and not g["open"] and g["text"] == f"{canceled} {nothing}" and 'role="status"' in g["html"], (h.get("unresolved"), g["text"]))
    pending, leave, waitw, unknown = (en["studio.studio_install." + k] for k in ("wz_exit_pending", "wz_exit_leave", "wz_exit_wait", "wz_exit_unknown"))
    check_label, busy_label = en["studio.studio_install.check_again"], en["studio.studio_install.wz_busy_wait"]
    checking = lambda g: g["primary"] == {"label": check_label, "ok": True, "act": "look"} and g["quiet"] == {"label": close_label, "act": "close"}
    g, h = ex["its last line, nothing pending"], hx["exit0"]
    ok("its last line with no USB request pending: the helper still says closing, nothing pending", h["unresolved"] == {"why": "closing", "pending": 0} and h["exit"] == {"ended": False, "io_pending": 0} and h["alive"] is True, (h.get("unresolved"), h.get("exit")))
    ok("its last line with no USB request pending: the one closing line, no warning about USB requests, nothing to press", g["open"] and g["text"] == f"{canceled} {nothing} {closing}" and 'id="wzBkExitPending"' not in g["html"]
       and g["primary"]["label"] == busy_label and g["primary"]["ok"] is False and g["quiet"] == {"label": close_label, "act": "close"}, (g["text"], g["primary"]))
    g, h = ex["its last line, two pending"], hx["exit2"]
    ok("its last line with two USB requests pending: the helper says so", h["unresolved"] == {"why": "pending", "pending": 2} and h["exit"] == {"ended": False, "io_pending": 2}, (h.get("unresolved"), h.get("exit")))
    ok("its last line with two USB requests pending: said once, without the closing line, with Check Again and Close", g["open"] and g["html"].count('id="wzBkExitPending"') == 1
       and g["text"] == f"{canceled} {nothing} {pending} {leave}" and closing not in g["text"] and checking(g), (g["text"], g["primary"]))
    g = ex["past the page's own wait"]
    ok("closing past the page's own wait: said as not ended yet, with Check Again and Close", g["open"] and g["late"] == 1 and g["text"] == f"{canceled} {nothing} {waitw} {leave}" and checking(g), (g["late"], g["text"]))
    g = ex["no answer for the page's whole wait"]
    ok("no answer about it for the page's whole wait: that its end could not be confirmed, with Check Again and Close", g["open"] and g["late"] == 2 and g["text"] == f"{canceled} {nothing} {unknown} {leave}" and checking(g), (g["late"], g["text"]))
    h = hx["taken"]
    ok("another task took its place: the helper says no-task, that a console task's program still runs, and its clock", h.get("code") == "no-task" and h.get("running") is True and isinstance(h.get("clock"), (int, float)), h)
    g = ex["another task took its place"]
    ok("another task took its place: not taken as ended; that its end could not be confirmed, with Check Again and Close (no Try Again)", g["open"] and not g["gone"] and g["late"] == 2
       and g["text"] == f"{canceled} {nothing} {unknown} {leave}" and checking(g), (g["text"], g["primary"]))
    g = ex["two pending, then another task took its place"]
    ok("two pending, then another task took its place: the warning about USB requests once, and that its end could not be confirmed", g["open"] and g["html"].count('id="wzBkExitPending"') == 1
       and g["text"] == f"{canceled} {nothing} {pending} {unknown} {leave}" and checking(g), g["text"])
    h, g = hx["gone"], ex["not known, and nothing runs"]
    ok("not known, and nothing runs: the helper says so; the task has ended, with its canceled result", h.get("code") == "no-task" and h.get("running") is False and not g["open"] and g["gone"]
       and g["text"].startswith(f"{canceled} {nothing}"), (h, g["text"]))
    # ---- 4. the page's own wait for that program to end, through its own poll
    wt = {g["name"]: g for g in page["waited"]}
    for name, g in wt.items(): print("  " + name + ": " + " | ".join(f"{x['at'] / 1000:.1f} s {'open' if x['open'] else 'over'} late={x['late']} readings={x['posts']}: {x['text']}" for x in g["seen"]))
    def calm(x): return x["open"] and x["late"] == 0 and x["text"] == f"{canceled} {nothing} {closing}" and x["primary"] == busy_label
    def lost_view(x): return x["open"] and x["late"] == 2 and x["text"] == f"{canceled} {nothing} {unknown} {leave}" and x["primary"] == check_label and x["quiet"] == close_label
    def over(x): return not x["open"] and x["text"] == f"{canceled} {nothing}"
    s = wt["readings that fail"]["seen"]
    ok("readings that fail: within the page's wait, the closing line", calm(s[0]), s[0])
    ok("readings that fail: past it, that the end could not be confirmed, with Check Again and Close", lost_view(s[1]), s[1])
    ok("readings that fail: a later answer that it ended settles it, with nothing pressed", over(s[2]), s[2])
    s = wt["a reading that hangs"]["seen"]
    ok("a reading that hangs: no second reading meanwhile", [x["posts"] for x in s] == [1, 1, 1, 1], [x["posts"] for x in s])
    ok("a reading that hangs: within the page's wait, the closing line; past it, that the end could not be confirmed", calm(s[1]) and lost_view(s[2]), s[1:3])
    ok("a reading that hangs: its answer, when it comes, settles it", over(s[3]), s[3])
    s = wt["answers that keep saying closing"]["seen"]
    ok("answers that keep saying closing: the closing line within the page's wait", all(calm(x) for x in s[:29]), [x["late"] for x in s])
    ok("answers that keep saying closing: past it, said as not ended yet, with Check Again and Close", s[29]["open"] and s[29]["late"] == 1 and s[29]["text"] == f"{canceled} {nothing} {waitw} {leave}"
       and s[29]["primary"] == check_label and s[29]["quiet"] == close_label, s[29])
    ok("answers that keep saying closing: then the answer that it ended", over(s[30]), s[30])
    s = wt["an older answer and one about another task"]["seen"]
    ok("an older answer and one about another task: neither is taken, nothing is drawn", calm(s[0]) and calm(s[1]) and s[0]["state"] == s[1]["state"] == hx["series"][-1]["state"] != "plan" and s[1]["draws"] == 0, s[:2])
    ok("an older answer and one about another task: the task's own later answer is taken", over(s[2]), s[2])
    s = wt["another task took its place, then nothing runs"]["seen"]
    ok("another task took its place, through the poll: that the end could not be confirmed, new work blocked", lost_view(s[0]) and not s[0]["gone"], s[0])
    ok("another task took its place: the same answer again changes nothing and draws nothing", lost_view(s[1]) and s[1]["draws"] == s[0]["draws"], s[:2])
    ok("then nothing runs: the task has ended (Try Again comes)", not s[2]["open"] and s[2]["gone"] and s[2]["text"].startswith(f"{canceled} {nothing}"), s[2])
    s = wt["closing, then its last line with nothing pending"]["seen"]
    ok("its last line with nothing pending, through the poll: the one closing line, no warning", calm(s[0]) and 'id="wzBkExitPending"' not in s[0]["html"], s[0])
    ok("its last line with nothing pending: then the answer that it ended", over(s[1]), s[1])
    s = wt["closing, then its last line with two pending"]["seen"]
    ok("its last line with two pending, through the poll: drawn again, the warning once, Check Again", s[0]["open"] and s[0]["draws"] >= 1 and s[0]["html"].count('id="wzBkExitPending"') == 1
       and s[0]["primary"] == check_label and closing not in s[0]["text"], s[0])
    ok("its last line with two pending: then the answer that it ended", over(s[1]), s[1])
    s = wt["the count alone changes"]["seen"]
    ok("the count alone changes to two: drawn again, the warning once, Check Again", s[0]["open"] and s[0]["draws"] >= 1 and s[0]["html"].count('id="wzBkExitPending"') == 1
       and s[0]["text"] == f"{canceled} {nothing} {pending} {leave}" and s[0]["primary"] == check_label, s[0])
    ok("and back to none: drawn again, the one closing line", calm(s[1]) and s[1]["draws"] > s[0]["draws"], s[1])
    ok("the page's own wait sends nothing but readings of the task's state", all(g["posts"] == ["backup-state"] for g in wt.values()), {n: g["posts"] for n, g in wt.items()})
    bad = [n for n, v in checks if not v]
    print("RESULT:", "PASS" if not bad else "FAIL", f"({len(checks) - len(bad)}/{len(checks)})"); return 0 if not bad else 1


if __name__ == "__main__": sys.exit(main())
