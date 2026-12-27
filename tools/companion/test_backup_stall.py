"""Install on Console's console tasks when the automatic part stops, is canceled or ends slowly: the Background Helper's own start, status,
cancel, confirm and end (backup_task.py), with a stand-in worker that is a real child process speaking the worker's JSON lines.

1. The automatic part's stage (the worker's stage events): what is waited for, the time in all and since its last progress, the bytes
   sent; the time since progress keeps growing while nothing arrives, and a new stage starts it again.
2. Cancel: acknowledged at once ("canceling"); the worker ends and the task says canceled. A worker that does not end within
   CANCEL_CONFIRM: "unconfirmed" with its reason, and nothing stops it; a status (the page's Check Again) sends nothing. A late answer
   after Cancel: a result is told as the worker said it; a plan that arrives after Cancel cannot be confirmed.
3. A worker whose last line says Windows still has its USB calls ("exiting", io_pending): the task says so until its process has ended,
   and the app's other console operations wait meanwhile.
4. Prepare Console's automatic part stopped (stalled, usb-stuck, previous-running): the first backup and the console are kept, and Try
   Again starts the preparation again on the same console with no new backup.
5. One task at a time: a second start while one runs is refused; on reopen, an earlier worker's session record on this PC (its process
   still running) is told and keeps the app's other console operations waiting. A task the helper no longer knows is answered as
   no-task with whether such a program still runs ("running", with the helper's clock): true while that record's process runs, false
   once it has ended.
6. The worker log (console\\backup-worker.log): appended across workers, also in a new data folder, and kept once as
   backup-worker.previous.log past LOG_KEEP.
8. Prepare Console canceled at its plan, before any confirmation: the worker answers with its canceled result. The engine then ends
   that session by itself (WorkerHost.AfterOperation); the stand-in here waits for its input instead, the slowest case. The helper
   closes that input by itself, sends nothing more, and the worker ends: no Close is needed. Until it has ended its task says it is closing and no other console task starts; one that does not end stays said as
   ending, and a USB call it still has as pending; nothing stops it. A canceled result with a held restart, and one after a
   confirmation, are kept as before (their input stays open for the person's choice).
7. The first backup's one complete check, carried to the preparation: the file is held open for reading only while the worker that
   checked it still runs, never told to the page, sent with the preparation's request (within CARRY_MAX), carried to Try Again, and
   let go when the preparation ends or the wizard closes. A record that does not name the same unchanged file, or that comes after its
   worker ended, is not held.

No console, no USB and no Workbench program: the stand-in is started in the Workbench's place and says what this test tells it.
The clock of the helper is moved forward instead of waiting (CANCEL_CONFIRM, the stage's times). Parts that need Windows file handles
or process times are skipped elsewhere.

  python tools/companion/test_backup_stall.py
"""
import json, os, shutil, subprocess, sys, tempfile, threading, time

HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.dirname(os.path.dirname(HERE))
WIN = os.name == "nt"

STANDIN = r'''
import json, os, sys, threading, time
d = sys.argv[1]; got = os.path.join(d, "got.jsonl"); lock = threading.Lock()
def flag(n): return os.path.exists(os.path.join(d, n))
def emit(ev):
    with lock: sys.stdout.write(json.dumps(ev) + "\n"); sys.stdout.flush()
def reader():
    for raw in sys.stdin.buffer:
        line = raw.decode("utf-8").rstrip("\r\n")
        with open(got, "ab") as f: f.write((line + "\n").encode("utf-8"))
        try: req = json.loads(line)
        except ValueError: continue
        cmd = req.get("cmd")
        if cmd in ("quit", "finish") and not flag("hold"): os._exit(0)
        if cmd == "cancel" and flag("cancel-waits"): emit({"event": "result", "state": "canceled", "problem": "Canceled before anything was changed."}); continue
        if cmd == "cancel" and not flag("ignore-cancel"): emit({"event": "result", "state": "canceled", "problem": "Canceled before anything was changed."}); os._exit(0)
    if not flag("hold"): os._exit(0)   # (its input ended: as the worker, it ends)
threading.Thread(target=reader, daemon=True).start()
n = 0
while True:
    p = os.path.join(d, "say-%04d.json" % n)
    if os.path.exists(p):
        try:
            with open(p, encoding="utf-8") as f: text = f.read()
            os.remove(p)
        except PermissionError: time.sleep(0.01); continue   # (just put there: Windows may still have it open for a moment)
        n += 1
        if text.startswith("EXIT "): sys.stdout.flush(); os._exit(int(text[5:]))
        emit(json.loads(text)); continue
    time.sleep(0.01)
'''

KEY = "5a" * 32; MODEL = "snes-classic-edition"
PLAN = {"digest": "a" * 64, "nonce": "b" * 32, "text": "What Prepare Console will do.", "steps": ["files"]}


class Shift:
    """the helper's time module with a clock that can be moved forward"""
    def __init__(self, real): self._real = real; self.plus = 0.0
    def __getattr__(self, n): return getattr(self._real, n)
    def monotonic(self): return self._real.monotonic() + self.plus


class Ctl:
    """one stand-in worker: what it is told to say, and what it received (complete lines only)"""
    def __init__(self, d): self.d = d; self.n = 0
    def _put(self, text):
        tmp = os.path.join(self.d, "next.tmp")
        with open(tmp, "w", encoding="utf-8") as f: f.write(text)
        os.replace(tmp, os.path.join(self.d, "say-%04d.json" % self.n)); self.n += 1
    def say(self, ev): self._put(json.dumps(ev))
    def exit(self, code=0): self._put("EXIT %d" % code)
    def flag(self, name): open(os.path.join(self.d, name), "w").close()
    def lines(self):
        try:
            with open(os.path.join(self.d, "got.jsonl"), "rb") as f: raw = f.read()
        except FileNotFoundError: return []
        return [x.decode("utf-8") for x in raw.split(b"\n")[:-1] if x.strip()]
    def got(self): return [json.loads(x) for x in self.lines()]


def until(cond, what, secs=10.0):
    end = time.time() + secs
    while True:
        try:
            if cond(): return True
        except Exception: pass
        if time.time() > end: raise RuntimeError("did not happen: " + what)
        time.sleep(0.01)


def file_ids(path):
    """the file's identity as the worker gives it (volume and file number, size, last write), from a handle opened here"""
    import msvcrt
    with open(path, "rb") as f: return bt._file_ids(msvcrt.get_osfhandle(f.fileno()))


def writable(path) -> bool:
    try:
        with open(path, "r+b"): return True
    except PermissionError: return False


def created_of(pid):
    """a process's start time as Windows gives it (GetProcessTimes), as a worker's session record names it"""
    import ctypes
    from ctypes import wintypes
    k = ctypes.WinDLL("kernel32", use_last_error=True)
    k.OpenProcess.restype = wintypes.HANDLE; k.OpenProcess.argtypes = (wintypes.DWORD, wintypes.BOOL, wintypes.DWORD)
    h = k.OpenProcess(0x1000, False, pid)
    try:
        c, e, kt, ut = (ctypes.c_ulonglong() for _ in range(4))
        if not k.GetProcessTimes(h, ctypes.byref(c), ctypes.byref(e), ctypes.byref(kt), ctypes.byref(ut)): raise OSError("GetProcessTimes")
        return c.value
    finally: k.CloseHandle(h)


checks = []
def ok(name, cond, detail=""):
    checks.append((name, bool(cond))); print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + str(detail)[:500]))
def skip(name): print("SKIP " + name + " (Windows only)")


def main():
    global bt
    root = tempfile.mkdtemp(prefix="ccs-stall-"); kit = os.path.join(root, "kit"); data = os.path.join(root, "data"); ctrl = os.path.join(root, "workers")
    for p in (kit, data, ctrl, os.path.join(data, "backups"), os.path.join(data, "second"), os.path.join(data, "records")): os.makedirs(p)
    standin = os.path.join(kit, "standin_worker.py")
    with open(standin, "w", encoding="utf-8") as f: f.write(STANDIN)
    with open(os.path.join(data, "settings.json"), "w", encoding="utf-8") as f:
        json.dump({"schema": "ccs-console-backup-settings/1", "primary_folder": os.path.join(data, "backups"), "archive_folder": os.path.join(data, "second")}, f)
    os.environ.update({"CCS_STUDIO_DATA": data, "CCS_WORKBENCH_SETTINGS": os.path.join(data, "settings.json"), "CCS_WORKBENCH_EXE": standin,
                       "CCS_SESSION_RECORDS": os.path.join(data, "records")})
    sys.path[:0] = [HERE, os.path.join(REPO, "tools", "rom-pipeline")]
    import backup_task as bt
    globals()["bt"] = bt
    clock = Shift(time); bt.time = clock
    bt.DRIVER = lambda action: {"state": "ready"}   # (this PC's USB driver: never looked at here)
    bt._look = lambda: {"state": "FelReady"}         # (the console in recovery mode: never looked at here)
    workers = []; nxt = set()
    def args(exe, one_copy):
        d = tempfile.mkdtemp(prefix="w", dir=ctrl); c = Ctl(d)
        for fl in nxt: c.flag(fl)
        nxt.clear(); workers.append(c)
        return [sys.executable, "-I", standin, d]
    bt._worker_args = args
    logpath = os.path.join(root, "helper-log.txt")
    err = sys.stderr; log = open(logpath, "w", encoding="utf-8"); sys.stderr = log   # (the helper's own log lines)
    sleepers = []
    try: run(bt, clock, workers, nxt, data, sleepers, logpath)
    finally:
        sys.stderr = err; log.close()
        for p in sleepers:
            if p.poll() is None: p.terminate(); p.wait(10)
        for c in workers:
            try: c.exit(0)
            except OSError: pass
        t = bt._task
        if t and t.proc:
            try: t.proc.wait(10)
            except subprocess.TimeoutExpired: pass
        if t:
            with bt._lock: bt._release_held(t)
    bad = [n for n, v in checks if not v]
    print("RESULT:", "PASS" if not bad else "FAIL", f"({len(checks) - len(bad)}/{len(checks)})")
    if not bad: shutil.rmtree(root, ignore_errors=True)
    else: print("kept for a look:", root)
    return 0 if not bad else 1


def run(bt, clock, workers, nxt, data, sleepers, logpath):
    fresh = not os.path.isdir(os.path.join(data, "console"))   # (a new data folder: no console folder before the first worker)
    st = lambda t: json.loads(json.dumps(bt.status(t.id)))   # (as the page gets it: through JSON)
    def first(c): until(lambda: len(c.got()) >= 1, "the worker's request"); return c.got()[0]
    def worker_started(n): until(lambda: len(workers) >= n, "a worker started"); return workers[n - 1]
    def ended(t): until(lambda: t.proc is not None and t.proc.poll() is not None and bt.status(t.id).get("alive") is False, "the worker ended")
    def close_task():
        t = bt._task
        if not t: return
        bt.end(t.id)
        if t.proc:
            if t.proc.poll() is None:
                for c in workers:
                    if t.proc.args[-1] == c.d: c.exit(0)
            try: t.proc.wait(10)
            except subprocess.TimeoutExpired: pass
        until(lambda: bt.status(t.id).get("alive") is False, "the task's worker ended")
        bt._task = None
    def backup_file(name, size=8192):
        p = os.path.join(data, "backups", name)
        with open(p, "wb") as f: f.write(os.urandom(size))
        return p
    def record(path, check=None):
        i, n, w = file_ids(path)
        return {"path": path, "id": i, "size": n, "written": w, "check": check or json.dumps({"schema": "ccs-check/1", "sha256": "c" * 64, "bytes": n})}
    def setup_backup(path=None, rec=None, flags=(), carried=True):
        """a first-time setup's first backup of KEY, verified, with its records when given; its worker keeps running (done)"""
        nxt.update(flags); n = len(workers)
        r = bt.start("setup-backup", KEY, MODEL)
        if not r.get("ok"): raise RuntimeError("setup backup not started: " + str(r))
        c = worker_started(n + 1); req = first(c); t = bt._task
        c.say({"event": "console", "console_tag": "5a5a5a5a", "console_key": KEY, "physical_model": MODEL, "model": "Super NES Classic"})
        res = {"event": "result", "operation": "backup", "state": "complete", "console_key": KEY, "id": "bk1", "primary": path or os.path.join(data, "backups", "none.zip"),
               "archive": os.path.join(data, "second", "copy.zip"), "two_copies": True, "carried": carried}
        if rec is not None: res["verified"] = rec if isinstance(rec, list) else [rec]
        c.say(res); until(lambda: bt.status(t.id)["state"] == "done", "the setup backup's result")
        return t, c, req

    # ================= 7 (with 1 and 4). the route: first backup with its check, Prepare Console, its stage, stalled, Try Again three times
    if WIN:
        f1 = backup_file("first.zip"); rec = record(f1)
        other = backup_file("other.zip"); bogus = record(other)
        t1, c1, req1 = setup_backup(f1, [rec, bogus])
        ok("the first backup's request asks the worker to keep its check for the preparation (carry)", req1.get("cmd") == "backup" and req1.get("carry") is True and req1.get("expect_console") == KEY, req1)
        s1 = st(t1); text1 = json.dumps(s1)
        ok("the first backup's file is held: one record, its own file only (not another file it names)", [r["path"] for _, r in t1.held] == [f1], [r["path"] for _, r in t1.held])
        ok("the record (identity and check) is never told to the page", "verified" not in s1["result"] and "c" * 64 not in text1 and rec["id"] not in text1 and s1["result"].get("carried") is True, s1["result"])
        ok("while it is held, the first backup's file cannot be opened for writing", not writable(f1))
        ok("the other file the result named is not held (it can be written)", writable(other))
        n = len(workers); r = bt.start("prepare")
        ok("Prepare Console starts for the console of that backup", r.get("ok") and r["mode"] == "prepare" and r["expected_tag"] == KEY[:8] and r["resume"] is True, r)
        until(lambda: t1.proc.poll() is not None, "the first backup's worker let go")
        ok("the first backup's worker is let go with quit (its program stays for the hand-over), never finish", [x.get("cmd") for x in c1.got()[1:]] == ["quit"], c1.got())
        c2 = worker_started(n + 1); req2 = first(c2); t2 = bt._task; line2 = c2.lines()[0]
        ok("the preparation's request carries the one record, and goes on with the running program (resume)", req2.get("cmd") == "prepare-plan" and req2.get("resume") is True and req2.get("verified") == [rec]
           and req2.get("expect_console") == KEY and req2.get("expect_model") == MODEL and req2.get("safety") == "ask", {k: v for k, v in req2.items() if k != "verified"})
        ok("that request is within CARRY_MAX", len(line2) < bt.CARRY_MAX, len(line2))
        ok("the file stays held, now by the preparation (not let go between the two)", [r["path"] for _, r in t2.held] == [f1] and t1.held == [] and not writable(f1))
        # 1. the stage, the time since progress, a new stage
        c2.say({"event": "stage", "stage": "stage-image", "state": "progress", "elapsed_ms": 40000, "quiet_ms": 3000, "done": 1_000_000, "total": 4_000_000, "last": "stage-loader"})
        until(lambda: (bt.status(t2.id).get("stage") or {}).get("stage") == "stage-image", "the stage")
        g = st(t2)["stage"]
        ok("the stage: what is waited for, its state, the bytes sent, the stage completed last", g["stage"] == "stage-image" and g["state"] == "progress" and g["done"] == 1_000_000 and g["total"] == 4_000_000 and g["last"] == "stage-loader", g)
        ok("the stage: the time in all and since its last progress, as the worker said them", 40 <= g["elapsed"] <= 41 and 3 <= g["quiet"] <= 4, g)
        clock.plus += 30; g2 = st(t2)["stage"]
        ok("nothing more from the worker for 30 seconds: both times grow by that, the bytes stay", 70 <= g2["elapsed"] <= 71 and 33 <= g2["quiet"] <= 34 and g2["done"] == 1_000_000, g2)
        c2.say({"event": "stage", "stage": "start", "state": "begin", "elapsed_ms": 71000, "quiet_ms": 0, "last": "stage-image"})
        until(lambda: (bt.status(t2.id).get("stage") or {}).get("stage") == "start", "the next stage")
        g3 = st(t2)["stage"]
        ok("the next stage starts its own time since progress again", g3["state"] == "begin" and g3["quiet"] <= 1 and 71 <= g3["elapsed"] <= 72 and g3["last"] == "stage-image" and g3["total"] is None, g3)
        c2.say({"event": "stage", "stage": "start", "state": "timeout", "elapsed_ms": 131000, "quiet_ms": 60000, "last": "stage-image"})
        until(lambda: (bt.status(t2.id).get("stage") or {}).get("state") == "timeout", "the stage's time limit")
        g4 = st(t2)["stage"]
        ok("a stage past its limit: only its name, state and the stage before it (no running times)", g4 == {"stage": "start", "state": "timeout", "last": "stage-image"}, g4)
        c2.say({"event": "stage", "stage": "<b>x</b>", "state": "begin", "elapsed_ms": -5, "quiet_ms": "a"})
        until(lambda: (bt.status(t2.id).get("stage") or {}).get("stage") == "?b?x?/b?", "the odd stage")
        g5 = st(t2)["stage"]
        ok("a stage event with odd values is kept plain (no markup, no negative or text times)", g5["elapsed"] == 0 and g5["quiet"] == 0, g5)
        c2.say({"event": "stage", "stage": "start", "state": "later", "elapsed_ms": 1}); time.sleep(0.3)
        ok("a stage event with a state that is not one of the worker's is not taken", st(t2)["stage"]["stage"] == "?b?x?/b?")
        # 4. stalled, then Try Again (no new backup), for each of the three codes
        binding = open(os.path.join(data, "console", "setup-binding.json"), encoding="utf-8").read()
        backups_before = sum(1 for c in workers if c.got() and c.got()[0].get("cmd") == "backup")
        prev, cprev = t2, c2
        for code, state in (("stalled", "stalled"), ("usb-stuck", "stalled"), ("previous-running", "refused")):
            cprev.say({"event": "result", "operation": "prepare", "state": state, "code": code, "problem": "The automatic part did not move on.", "stage": "start",
                       "detail": "start: no progress for 60 s; 4.0 MB sent of 4.0 MB"}); cprev.exit(4)
            ended(prev); s = st(prev)
            ok(f"{code}: the result is told with its code and its Technical details, and nothing was confirmed", s["result"].get("code") == code and s["result"].get("detail", "").startswith("start:")
               and s["result"].get("stage") == "start" and s["confirmed"] is False and s["final"] is True, s["result"])
            ok(f"{code}: the first backup's file stays held for Try Again after the preparation's worker ended", [r["path"] for _, r in prev.held] == [f1] and not writable(f1), [r for _, r in prev.held])
            n = len(workers); r = bt.start("prepare")
            cn = worker_started(n + 1); rq = first(cn); tn = bt._task
            ok(f"{code}: Try Again is a preparation of the same console and model, going on from where it stopped (resume)", r.get("ok") and tn.mode == "prepare" and tn.key == KEY and tn.model == MODEL and rq.get("resume") is True
               and rq.get("cmd") == "prepare-plan" and rq.get("expect_console") == KEY, rq)
            ok(f"{code}: Try Again carries the same record and the file is held by it", rq.get("verified") == [rec] and [x["path"] for _, x in tn.held] == [f1] and prev.held == [], rq.get("verified"))
            prev, cprev = tn, cn
        ok("Try Again never started a new backup", sum(1 for c in workers if c.got() and c.got()[0].get("cmd") == "backup") == backups_before)
        ok("the console's first backup on this PC is kept as it was", open(os.path.join(data, "console", "setup-binding.json"), encoding="utf-8").read() == binding and '"bk1"' in binding)
        # a preparation that ends for another reason (refused, no code of the three): the file is let go
        cprev.say({"event": "result", "operation": "prepare", "state": "refused", "code": "backup-required", "problem": "No backup stands for this console."}); cprev.exit(1)
        ended(prev)
        until(lambda: prev.held == [], "the file let go")
        ok("a preparation that ends otherwise lets the first backup's file go (it can be written again)", prev.held == [] and writable(f1))
        close_task()
    else: skip("the route with the carried check")

    # ================= 7. records that are not held, a worker that has ended, a long record, the wizard closed
    if WIN:
        f2 = backup_file("second.zip"); good = record(f2); o2 = backup_file("o2.zip")
        live = subprocess.Popen([sys.executable, "-I", "-c", "import time; time.sleep(120)"]); sleepers.append(live)
        t = bt.Task("setup-backup", KEY, MODEL, False, ""); t.proc = live
        def held(recs, primary=f2):
            with bt._lock: bt._hold_verified(t, recs, primary); n = len(t.held); bt._release_held(t)
            return n
        ok("a record of the same unchanged file is held", held([good]) == 1)
        ok("another file number: not held", held([dict(good, id=good["id"][:-1] + ("0" if good["id"][-1] != "0" else "1"))]) == 0)
        ok("another size: not held", held([dict(good, size=good["size"] + 1)]) == 0)
        ok("another last write: not held", held([dict(good, written=good["written"] + 1)]) == 0)
        ok("a record of another file than the backup's first copy: not held", held([record(o2)]) == 0)
        ok("a record without its check: not held", held([dict(good, check=None)]) == 0)
        ok("at most two records are looked at", held([record(o2), record(o2), good]) == 0)
        ok("the same file named another way (case, separators) is the same first copy", held([dict(good, path=f2.upper().replace("\\", "/"))], f2) == 1)
        ok("after the records were let go, the file can be written", writable(f2))
        dead = subprocess.Popen([sys.executable, "-I", "-c", "pass"]); dead.wait(); t.proc = dead
        ok("a record read after its worker has ended is not held (the two might not have overlapped)", held([good]) == 0 and writable(f2))
        t.proc = None
        ok("a task without a worker holds nothing", held([good]) == 0)
        live.terminate(); live.wait(10)
        # a record too long to carry: the preparation reads the file itself
        big = record(f2, "y" * 95_000)
        tb, cb, _ = setup_backup(f2, big)
        ok("a long record is still held with its file", len(tb.held) == 1 and not writable(f2))
        n = len(workers); bt.start("prepare"); cbp = worker_started(n + 1); rqb = first(cbp); lb = cbp.lines()[0]
        ok("a record longer than CARRY_MAX is not sent: the preparation's request goes without it, within the worker's line limit", "verified" not in rqb and len(lb) < 100_000 and rqb.get("resume") is True, len(lb))
        # the wizard closed: end() lets the file go at once
        r = bt.end(bt._task.id)
        ok("the wizard closed: the file is let go at once", r.get("ok") and bt._task.held == [] and writable(f2))
        close_task()
    else: skip("records that are not held")

    # ================= 2. Cancel: acknowledged at once, then the worker ends
    n = len(workers); bt.start("setup-backup", KEY, MODEL); c = worker_started(n + 1); first(c); t = bt._task
    until(lambda: bt.status(t.id)["state"] == "running", "the worker running")
    r = json.loads(json.dumps(bt.cancel(t.id)))
    ok("Cancel is acknowledged at once: canceling, its wait under way, the task not ended yet", r["canceling"] is True and r["cancel"] == {"state": "waiting"} and r["final"] is False, r)
    ended(t); s = st(t)
    ok("the worker canceled and ended: the task says canceled, with nothing pending", s["result"]["state"] == "canceled" and s["final"] and s["cancel"] is None and s["exit"] is None and not bt.owns_console(), s)
    ok("Cancel reached the worker once", [x.get("cmd") for x in c.got()].count("cancel") == 1, c.got())
    bt._task = None

    # a worker that does not end within CANCEL_CONFIRM: unconfirmed, nothing stops it; a status sends nothing
    nxt.update({"ignore-cancel"}); n = len(workers); bt.start("setup-backup", KEY, MODEL); c = worker_started(n + 1); first(c); t = bt._task
    until(lambda: bt.status(t.id)["state"] == "running", "the worker running")
    bt.cancel(t.id); at = t.cancel_at
    clock.plus += bt.CANCEL_CONFIRM - 2; s = st(t)
    ok("before CANCEL_CONFIRM: still waiting for the worker to end", s["cancel"] == {"state": "waiting"} and s["canceling"], s["cancel"])
    clock.plus += 3; s = st(t)
    ok("past CANCEL_CONFIRM: unconfirmed, because the worker is still running, with the time since Cancel", s["cancel"]["state"] == "unconfirmed" and s["cancel"]["why"] == "running" and s["cancel"]["pending"] == 0
       and s["cancel"]["seconds"] >= bt.CANCEL_CONFIRM, s["cancel"])
    ok("nothing stopped the worker (it still runs)", t.proc.poll() is None and s["alive"] is True)
    until(lambda: [x.get("cmd") for x in c.got()].count("cancel") == 1, "the Cancel at the worker")   # (counted from after its arrival)
    sent = len(c.lines()); st(t); st(t); time.sleep(0.2)
    ok("Check Again (a status) sends nothing to the worker", len(c.lines()) == sent, c.lines()[sent:])
    bt.cancel(t.id)
    ok("a second Cancel is the same one (its time is not started again)", t.cancel_at == at and st(t)["cancel"]["seconds"] >= bt.CANCEL_CONFIRM)
    ok("while it has not ended, no other console task of this app starts", bt.owns_console() and bt.start("setup-backup", KEY, MODEL).get("code") == "busy")
    c.say({"event": "exiting", "code": 0, "io_pending": 2}); until(lambda: (bt.status(t.id).get("exit") or {}).get("io_pending") == 2, "the exiting line")
    s = st(t)
    ok("the worker said Windows still has two USB calls: unconfirmed, pending, with the number", s["cancel"]["why"] == "pending" and s["cancel"]["pending"] == 2 and s["exit"] == {"ended": False, "io_pending": 2}, s)
    c.exit(0); ended(t); s = st(t)
    ok("the worker ended at last: canceled, nothing unconfirmed or pending, console operations free again", s["state"] == "canceled" and s["final"] and s["cancel"] is None and s["exit"] is None and not bt.owns_console(), s)
    bt._task = None

    # a late answer after Cancel: a result is told as the worker said it
    nxt.update({"ignore-cancel"}); n = len(workers); bt.start("setup-backup", KEY, MODEL); c = worker_started(n + 1); first(c); t = bt._task
    until(lambda: bt.status(t.id)["state"] == "running", "the worker running")
    bt.cancel(t.id)
    c.say({"event": "result", "operation": "backup", "state": "complete", "console_key": KEY, "id": "bk2", "primary": os.path.join(data, "backups", "late.zip"), "two_copies": True})
    until(lambda: bt.status(t.id)["state"] == "done", "the late result")
    s = st(t)
    ok("a backup that completed before the worker read Cancel is told as complete (the worker's own word)", s["result"]["state"] == "complete" and s["final"] and s["canceling"] is True, s["result"])
    close_task()

    # a plan that arrives after Cancel cannot be confirmed
    setup_backup(None, None, carried=False)
    nxt.update({"ignore-cancel"}); n = len(workers); bt.start("prepare"); c = worker_started(n + 1); first(c); t = bt._task
    until(lambda: bt.status(t.id)["state"] == "running", "the preparation running")
    bt.cancel(t.id)
    c.say({"event": "prep-plan", "plan": PLAN}); until(lambda: bt.status(t.id)["state"] == "plan", "the late plan")
    s = st(t); r = bt.confirm(t.id, PLAN["digest"], PLAN["nonce"], s["clock"]); time.sleep(0.2)
    ok("a plan that arrived after Cancel: its confirmation is refused, never sent to the worker, and the task says none was accepted",
       r.get("ok") is False and r.get("code") == "plan" and "prepare-confirm" not in [x.get("cmd") for x in c.got()] and st(t)["confirmed"] is False, [r, [x.get("cmd") for x in c.got()]])
    c.say({"event": "result", "operation": "prepare", "state": "canceled", "problem": "Canceled."}); c.exit(0); ended(t)
    ok("then the preparation ends canceled", st(t)["result"]["state"] == "canceled")
    bt._task = None

    # ================= 3. the worker's last line said Windows still has its USB calls
    tb, cb, _ = setup_backup(None, None, flags={"hold"}, carried=False)
    bt.end(tb.id); until(lambda: "finish" in [x.get("cmd") for x in cb.got()], "the session let go")
    cb.say({"event": "exiting", "code": 0, "io_pending": 1}); until(lambda: (bt.status(tb.id).get("exit") or {}).get("io_pending") == 1, "the exiting line")
    s = st(tb)
    ok("its last line said, its process not ended: the task says so (exit pending, one USB call)", s["exit"] == {"ended": False, "io_pending": 1} and s["alive"] is True, s["exit"])
    ok("meanwhile the app's other console operations wait (owns_console)", bt.owns_console())
    sys.stderr.flush()
    with open(logpath, encoding="utf-8") as f: helper_log = f.read()
    ok("the helper's own log keeps one line saying the worker ended with a USB call still pending", helper_log.count("worker setup-backup ended with 1 USB call(s) still pending") == 1, helper_log[-400:])
    cb.exit(0); ended(tb); s = st(tb)
    ok("its process ended: nothing pending, console operations free again", s["exit"] is None and not bt.owns_console(), s["exit"])
    bt._task = None

    # ================= 5. one task at a time; an earlier worker's record on reopen
    nxt.update({"hold"}); n = len(workers); bt.start("setup-backup", KEY, MODEL); c = worker_started(n + 1); first(c); t = bt._task
    until(lambda: bt.status(t.id)["state"] == "running", "the worker running")
    m = len(workers)
    rs = [bt.start("setup-backup", KEY, MODEL), bt.start("prepare"), bt.start("identify")]
    time.sleep(0.2)
    ok("while one runs, a second start of any kind is refused as busy, and no second worker starts", all(x.get("code") == "busy" for x in rs) and len(workers) == m and bt._task is t, rs)
    if WIN:
        rec_dir = os.environ["CCS_SESSION_RECORDS"]
        def write_rec(name, pid, created, op="prepare", pend=1):
            with open(os.path.join(rec_dir, name), "w", encoding="utf-8") as f: json.dump({"pid": pid, "created": created, "op": op, "io_pending": pend}, f)
        write_rec("own.json", t.proc.pid, 0, "backup", 0)
        ok("the current task's own worker's record is not an earlier one", bt.earlier() is None)
        c.exit(0); ended(t); bt._task = None; os.remove(os.path.join(rec_dir, "own.json"))
        sl = subprocess.Popen([sys.executable, "-I", "-c", "import time; time.sleep(120)"]); sleepers.append(sl)
        created = created_of(sl.pid)
        write_rec(f"{sl.pid}.json", sl.pid, created)
        cur = bt.current()
        ok("opened again with no task of its own: the earlier worker on this PC is told (its operation and USB calls)", cur.get("task") is None and cur.get("earlier") == {"op": "prepare", "io_pending": 1}, cur)
        ok("and the app's other console operations wait (owns_console)", bt.owns_console() is True)
        lost = bt.status(t.id)
        ok("a task this app no longer knows: no-task, which says that a console task's program on this PC still runs, with the helper's clock",
           lost.get("code") == "no-task" and lost.get("running") is True and isinstance(lost.get("clock"), float), lost)
        write_rec(f"{sl.pid}.json", sl.pid, created + 1)
        ok("a record whose process number now belongs to another start time is not an earlier worker", bt.earlier() is None and not bt.owns_console())
        write_rec(f"{sl.pid}.json", sl.pid, created)
        sl.terminate(); sl.wait(10)
        ok("once that process has ended, its record is not an earlier worker (records are only read here, never removed)", bt.earlier() is None and not bt.owns_console() and os.path.exists(os.path.join(rec_dir, f"{sl.pid}.json")))
        gone = bt.status(t.id)
        ok("then the same no-task answer says that nothing runs, with a later clock", gone.get("code") == "no-task" and gone.get("running") is False and gone.get("clock", 0) >= lost["clock"], gone)
        os.remove(os.path.join(rec_dir, f"{sl.pid}.json"))
    else:
        c.exit(0); ended(t); bt._task = None; skip("an earlier worker's record")

    # ================= 8. Prepare Console canceled at its plan, before any confirmation: its session is let go by the app itself
    def log_text():
        sys.stderr.flush()
        with open(logpath, encoding="utf-8") as f: return f.read()
    NOTE = "worker prepare canceled before its confirmation: its input closed, its session ends"
    # a worker that waits for its input after its result and ends when its input ends (the engine ends this session by itself: this is the
    # slowest case, and the helper's own part is the same)
    setup_backup(None, None, carried=False)
    nxt.update({"cancel-waits"}); n = len(workers); bt.start("prepare"); c = worker_started(n + 1); first(c); t = bt._task
    c.say({"event": "prep-plan", "plan": PLAN}); until(lambda: bt.status(t.id)["state"] == "plan", "the plan")
    before = log_text().count(NOTE); bt.cancel(t.id)
    ended(t); s = st(t); cmds = [x.get("cmd") for x in c.got()]
    ok("canceled at the plan: the worker ends by itself after its canceled result (its input closed by the helper), with no Close",
       s["result"]["state"] == "canceled" and s["final"] and s["alive"] is False and s["unresolved"] is None and s["exit"] is None and not bt.owns_console() and s["confirmed"] is False, s)
    ok("nothing is sent to the worker after Cancel (no quit, finish, end or confirmation): its input is only closed", cmds == ["prepare-plan", "cancel"], cmds)
    ok("the helper's log says once that it let the session go", log_text().count(NOTE) == before + 1, log_text()[-300:])
    n = len(workers); r = bt.start("setup-backup", KEY, MODEL)
    ok("once the worker has ended, another console task starts again", r.get("ok") is True, r)
    first(worker_started(n + 1)); close_task()

    # a worker that does not end when its input ends: said as closing, then as ending; nothing stops it; nothing else starts
    setup_backup(None, None, carried=False)
    nxt.update({"cancel-waits", "hold"}); n = len(workers); bt.start("prepare"); c = worker_started(n + 1); first(c); t = bt._task
    c.say({"event": "prep-plan", "plan": PLAN}); until(lambda: bt.status(t.id)["state"] == "plan", "the plan")
    bt.cancel(t.id); until(lambda: (bt.status(t.id).get("result") or {}).get("state") == "canceled" and t.released is not None, "the canceled result")
    s = st(t)
    ok("its result came and its input is closed, but its process runs on: the task says the program is closing (nothing to press)",
       s["unresolved"] == {"why": "closing", "pending": 0} and s["alive"] is True and t.proc.stdin.closed and t.proc.poll() is None, s["unresolved"])
    ok("meanwhile no other console task starts, also on a direct request (exit-pending)", bt.owns_console() and bt.start("setup-backup", KEY, MODEL).get("code") == "exit-pending")
    sent = len(c.lines()); st(t); st(t); time.sleep(0.2)
    ok("a status (Check Again) sends nothing to it", len(c.lines()) == sent and [x.get("cmd") for x in c.got()] == ["prepare-plan", "cancel"], c.lines()[sent:])
    clock.plus += bt.EXIT_WAIT + 1; s = st(t)
    ok("past EXIT_WAIT without ending: said as ending (Check Again and Close), still running, nothing stopped it",
       s["unresolved"] == {"why": "ending", "pending": 0} and t.proc.poll() is None and bt.owns_console() and bt.start("prepare").get("code") == "exit-pending", s["unresolved"])
    c.say({"event": "exiting", "code": 0, "io_pending": 1}); until(lambda: (bt.status(t.id).get("exit") or {}).get("io_pending") == 1, "the exiting line")
    ok("a USB call it still has is said as pending, with the number", st(t)["unresolved"] == {"why": "pending", "pending": 1})
    c.exit(0); ended(t); s = st(t)
    ok("its process ended at last: canceled, nothing unresolved, console operations free again", s["result"]["state"] == "canceled" and s["unresolved"] is None and not bt.owns_console(), s)
    bt._task = None

    # a canceled result with a held restart: its input stays open (the person's choice), nothing more is let go by the helper
    setup_backup(None, None, carried=False)
    nxt.update({"ignore-cancel", "hold"}); n = len(workers); bt.start("prepare"); c = worker_started(n + 1); first(c); t = bt._task
    c.say({"event": "prep-plan", "plan": PLAN}); until(lambda: bt.status(t.id)["state"] == "plan", "the plan")
    bt.cancel(t.id); until(lambda: "cancel" in [x.get("cmd") for x in c.got()], "the Cancel at the worker")
    c.say({"event": "result", "operation": "prepare", "state": "canceled", "code": "restart-held", "problem": "The console is still finishing a task."})
    until(lambda: (bt.status(t.id).get("result") or {}).get("state") == "canceled", "the canceled result"); time.sleep(0.2); s = st(t)
    ok("canceled with a held restart: the helper leaves its input open and the task is said as ending, not closing", t.released is None and not t.proc.stdin.closed and s["unresolved"] == {"why": "ending", "pending": 0}, s["unresolved"])
    close_task()

    # canceled after its confirmation: its input stays open as before
    setup_backup(None, None, carried=False)
    nxt.update({"ignore-cancel", "hold"}); n = len(workers); bt.start("prepare"); c = worker_started(n + 1); first(c); t = bt._task
    c.say({"event": "prep-plan", "plan": PLAN}); until(lambda: bt.status(t.id)["state"] == "plan", "the plan")
    r = bt.confirm(t.id, PLAN["digest"], PLAN["nonce"], st(t)["clock"]); until(lambda: "prepare-confirm" in [x.get("cmd") for x in c.got()], "the confirmation at the worker")
    rc = bt.cancel(t.id)   # (refused here once confirmed: the worker's own stop is the only way it ends canceled)
    c.say({"event": "result", "operation": "prepare", "state": "canceled", "problem": "Canceled."})
    until(lambda: (bt.status(t.id).get("result") or {}).get("state") == "canceled", "the canceled result"); time.sleep(0.2)
    ok("canceled after its confirmation: Cancel is refused here, and the helper leaves the worker's input open (not let go by itself)",
       r.get("ok") is True and rc.get("code") == "writing" and "cancel" not in [x.get("cmd") for x in c.got()] and st(t)["confirmed"] is True
       and t.released is None and not t.proc.stdin.closed, (r, rc.get("code")))
    close_task()

    # ================= 6. the worker log
    logf = os.path.join(data, "console", "backup-worker.log"); prev_log = os.path.join(data, "console", "backup-worker.previous.log")
    ok("the log is kept once past 4,000,000 bytes", bt.LOG_KEEP == 4_000_000, bt.LOG_KEEP)
    lines = open(logf, "rb").read().decode("ascii").splitlines()
    ok("a new data folder (no console folder before the first worker): the first worker's start is the log's first line",
       fresh and lines and lines[0].endswith(" worker start setup-backup"), (fresh, lines[:2]))
    ok("every worker's start is one line of the log, appended across workers", sum(1 for x in lines if " worker start " in x) == len(workers), (len(lines), len(workers)))
    keep = bt.LOG_KEEP
    try:
        bt.LOG_KEEP = 1000
        with open(logf, "ab") as f: f.write(b"z" * 1200)
        size = os.path.getsize(logf)
        h = bt._worker_log("prepare"); h.close()
        ok("past LOG_KEEP the earlier log is kept whole as backup-worker.previous.log and a new one starts with this worker's line",
           os.path.getsize(prev_log) == size and open(logf, "rb").read().decode("ascii").endswith(" worker start prepare\n") and len(open(logf, "rb").read().splitlines()) == 1)
        h = bt._worker_log("setup-backup"); h.close()
        ok("the next worker's line is appended (not past the limit: nothing kept aside again)", len(open(logf, "rb").read().splitlines()) == 2 and os.path.getsize(prev_log) == size)
        with open(logf, "wb") as f: f.write(b"a" * 1000)
        h = bt._worker_log("identify"); h.close()
        ok("a log of exactly LOG_KEEP bytes is not kept aside", os.path.getsize(prev_log) == size and os.path.getsize(logf) > 1000)
    finally: bt.LOG_KEEP = keep


if __name__ == "__main__": sys.exit(main())
