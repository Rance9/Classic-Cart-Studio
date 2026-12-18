"""Test support only (never imported by the app, so never bundled): the Background Helper as the page's route tests start it. It is
console_test_backend.py (the console boundary first, no Windows device list or driver store read, the stand-in console with
CCS_TEST_STANDIN) plus two controls at the edges of the app, read from files the test writes, each in this process only:
  - the console's USB connection check answers from CCS_TEST_CONNECTION_FILE (a JSON connection assessment, as the console worker's
    --connection-check prints it; a missing file is a working connection to one console). No worker program is started for it;
  - the HTTP server's requests follow CCS_TEST_HTTP_RULES (a JSON list of rules, read at each request): a rule matches a method and a path
    (exact, or a prefix ending in "*") and, for its "times" uses (1 by default), holds the request until the file <rules>.release-<hold>
    exists, waits "delay" seconds, closes the connection without an answer ("drop": the page's request fails as on a lost connection)
    or answers with "status" and "json". The request itself is then the app's own. Every request is recorded in CCS_TEST_HTTP_LOG;
  - the stand-in console's changes can be slowed (CCS_TEST_CONSOLE_DELAY_FILE: {"change": seconds}, read at each change), so a person's
    Cancel can reach a running installation before its switch, as on a real console's slower USB;
  - Install on Console's Back Up Console opens a stand-in for the installed CCS Console Workbench (CCS_TEST_WORKBENCH_FILE, read when the
    task opens): {"outcome": "complete" | "complete-one-copy" | "failed" | "canceled" | "refused" | "busy" | "wrong-console" | "closed",
    "open_after": seconds, "after": seconds, "problem": text, "seen_tag": 8 hex}. It writes the result file the Workbench writes and,
    after a saved backup, lets the test's backup prerequisite admit (CCS_TEST_ADMIT_FILE, "made:<time>"). It reads and writes no console
    and no backup. Each opening is recorded in CCS_TEST_HTTP_LOG with its arguments.
The page, its routes, the dispatcher, the confirmations, the worker protocol, the installation engine and the Task Details records are the app's own.
  python route_test_backend.py [--src <tools/companion folder>] <companion_app.py arguments...>
--src runs another source tree's own app (a reviewed baseline) with these same controls.
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import json, os, runpy, socket, sys, threading, time

def _src() -> str:
    a = sys.argv[1:]
    if a[:1] == ["--src"]: sys.argv[1:] = a[2:]; return os.path.abspath(a[1])
    return os.path.dirname(os.path.abspath(__file__))

SRC = _src(); sys.path[:0] = [SRC, os.path.join(SRC, "..", "rom-pipeline")]
import console_test_backend as ctb   # noqa: E402  (the console boundary, the empty device and driver probes, the stand-in console)

RULES = os.environ.get("CCS_TEST_HTTP_RULES") or ""; LOG = os.environ.get("CCS_TEST_HTTP_LOG") or ""; CONN = os.environ.get("CCS_TEST_CONNECTION_FILE") or ""
DELAY = os.environ.get("CCS_TEST_CONSOLE_DELAY_FILE") or ""
WORKBENCH = os.environ.get("CCS_TEST_WORKBENCH_FILE") or ""; ADMIT = os.environ.get("CCS_TEST_ADMIT_FILE") or ""
_used: dict = {}; _lock = threading.Lock()

def _log(rec: dict):
    if not LOG: return
    with _lock:
        with open(LOG, "a", encoding="utf-8") as f: f.write(json.dumps(rec) + "\n")

def _rule(method: str, path: str) -> dict | None:
    if not RULES: return None
    try:
        with open(RULES, encoding="utf-8") as f: rules = json.load(f)
    except (OSError, ValueError): return None
    with _lock:
        for i, r in enumerate(rules if isinstance(rules, list) else []):
            p = str(r.get("path") or ""); key = str(r.get("id") or i)
            if r.get("method") and r["method"] != method: continue
            if not (path == p or (p.endswith("*") and path.startswith(p[:-1]))): continue
            if _used.get(key, 0) >= int(r.get("times", 1)): continue
            _used[key] = _used.get(key, 0) + 1; return dict(r, _key=key)
    return None

def connection_check(memory: str, exe=None, timeout: int = 60) -> dict:
    """the stand-in for the console worker's --connection-check: the assessment the test wrote (reads nothing on this computer)"""
    try:
        with open(CONN, encoding="utf-8") as f: j = json.load(f)
    except (OSError, ValueError, TypeError): j = None
    if isinstance(j, dict) and j.get("error"): return {"ok": False, "error": str(j["error"])}
    a = (j or {}).get("assessment") if isinstance(j, dict) else None
    if not isinstance(a, dict):
        a = {"schema": "ccs-connection-assessment/1", "state": "Ready", "usable": True, "repair": "None", "title": "The console is connected.",
             "detail": "", "person_steps": [], "ignored": [], "wait_and_recheck": False,
             "console": {"instance_id": "USB\\VID_1F3A&PID_EFE8\\TEST0001", "service": "usbrndis", "provider": "Microsoft", "inf": "netrndis.inf", "problem_code": 0}}
    return {"ok": True, "assessment": a, "snapshot": None, "simulated": True}

def slow_changes():
    """each change of the stand-in console waits the seconds the delay file names (none without the file)"""
    from console_engine import ccs_install as CI
    orig = CI.FakeConsole._change
    def change(self, what, act):
        try:
            with open(DELAY, encoding="utf-8") as f: d = float(json.load(f).get("change") or 0)
        except (OSError, ValueError, TypeError, AttributeError): d = 0.0
        if d > 0: time.sleep(min(d, 5.0))
        return orig(self, what, act)
    CI.FakeConsole._change = change

def stand_in_workbench():
    """the installed Workbench's backup task as the test describes it (CCS_TEST_WORKBENCH_FILE); see the notes above"""
    import backup_task as bt
    alive = {"n": 0}
    def write(f, key, state, **kw):
        rec = {"schema": bt.SCHEMA, "console_key": key, "state": state, "at": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()), **{k: v for k, v in kw.items() if v is not None}}
        tmp = f + ".tmp"
        with open(tmp, "w", encoding="utf-8") as h: json.dump(rec, h)
        for wait in (0.05, 0.1, 0.2, 0.3, 0.4, 0.5, 0.75, None):   # as the Workbench's own replace (Durable.Move): Windows refuses it while Studio reads the file
            try: os.replace(tmp, f); return
            except PermissionError:
                if wait is None: raise
                time.sleep(wait)
    def launch(args, cwd):
        a = list(args); opt = {a[i]: a[i + 1] for i in range(1, len(a) - 1) if a[i].startswith("--task")}
        try:
            with open(WORKBENCH, encoding="utf-8") as h: spec = json.load(h)
        except (OSError, ValueError): spec = {}
        _log({"t": round(time.time(), 3), "workbench": a[1:]})
        key, f, folder = opt.get("--task-console", ""), opt.get("--task-result", ""), opt.get("--task-folder")
        out = str(spec.get("outcome") or "complete")
        def run():
            alive["n"] += 1
            try:
                time.sleep(float(spec.get("open_after", 0.5)))
                if out == "busy": write(f, key, "busy"); return
                write(f, key, "open"); time.sleep(float(spec.get("after", 1.0)))
                if out in ("complete", "complete-one-copy"):
                    dest = bt.destination(); prim = folder or dest["primary"]; arch = dest["archive"]; two = out == "complete" and bool(arch)
                    if ADMIT:
                        with open(ADMIT, "w", encoding="utf-8") as h: h.write("made:" + time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()))
                    write(f, key, out, primary=os.path.join(prim, "stand-in-backup.zip"), archive=os.path.join(arch, "stand-in-backup.zip") if two else None,
                          two_copies=two, same_disk=two, copy_problem=None if two else spec.get("copy_problem"))
                elif out == "wrong-console": write(f, key, "wrong-console", seen_tag=str(spec.get("seen_tag") or "0badc0de"))
                elif out == "closed": write(f, key, "closed")
                else: write(f, key, out, problem=spec.get("problem"))
            finally: alive["n"] -= 1
        threading.Thread(target=run, daemon=True).start()
    bt.LAUNCH = launch; bt.RUNNING = lambda: alive["n"] > 0

def install():
    if DELAY: slow_changes()
    if WORKBENCH: stand_in_workbench()
    import console_connection as cc
    cc.check = connection_check
    cc.repair = lambda *a, **k: {"ok": False, "error": "no connection repair in a test"}
    import ccs_backend as nc
    def wrap(orig, method):
        def handler(self):
            path = self.path.split("?", 1)[0]; t0 = time.time(); r = _rule(method, path)
            _log({"t": round(t0, 3), "method": method, "path": path, "rule": (r or {}).get("_key")})
            if r:
                if r.get("hold"):
                    rel = RULES + ".release-" + str(r["hold"]); end = time.time() + float(r.get("hold_max", 600))
                    while not os.path.exists(rel) and time.time() < end: time.sleep(0.05)
                if r.get("delay"): time.sleep(float(r["delay"]))
                if r.get("drop"):
                    self.close_connection = True
                    try: self.connection.shutdown(socket.SHUT_RDWR)
                    except OSError: pass
                    return
                if r.get("status"): return self._json(int(r["status"]), r.get("json") or {"ok": False, "error": "test answer"})
            return orig(self)
        return handler
    nc.H.do_GET = wrap(nc.H.do_GET, "GET"); nc.H.do_POST = wrap(nc.H.do_POST, "POST")

if __name__ == "__main__":
    if os.environ.get("CCS_TEST_STANDIN"):
        ctb.install_stand_in(os.environ["CCS_TEST_STANDIN"], os.environ.get("CCS_TEST_ADMIT_FILE"), os.environ.get("CCS_TEST_FAULTS_FILE"))
        import console_home, console_tasks
        console_home.DISPATCH.tasks = console_tasks   # the app's own Task Details records (in the helper's own, temporary, data folder)
    install()
    runpy.run_path(os.path.join(SRC, "companion_app.py"), run_name="__main__")
