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
  - Install on Console's Back Up Console runs the real Workbench program headless (CCS_WORKBENCH_EXE, CCS_WORKBENCH_SETTINGS) against
    the test's simulated consoles (CCS_TEST_BACKUP_CONSOLE), its USB driver step answered from CCS_TEST_DRIVER_FILE (backup_consoles);
    with CCS_TEST_ADMIT_EXE, while the test's admit file says "engine", the backup prerequisite is the engine's own Admission over the
    saved backups (engine_admission); otherwise the stand-in's answer;
  - or, with CCS_TEST_WORKER_STANDIN (a JSON scenario file, read at each start), the Workbench program's place is taken by a small
    stand-in that answers as the engine's worker protocol does (worker_standin): its USB look, its list of verified first backups, and
    for each start of a backup or preparation the next of that kind's scripted events; nothing on this computer or a console is read.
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
WSTAND = os.environ.get("CCS_TEST_WORKER_STANDIN") or ""
BACKUP = os.environ.get("CCS_TEST_BACKUP_CONSOLE") or ""; DRIVERF = os.environ.get("CCS_TEST_DRIVER_FILE") or ""; ADMIT_EXE = os.environ.get("CCS_TEST_ADMIT_EXE") or ""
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

def connection_check(memory: str, exe=None, timeout: int = 60, probe: bool = True) -> dict:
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

def backup_consoles():
    """Back Up Console's worker opens the test's simulated consoles (CCS_TEST_BACKUP_CONSOLE, read at each start: {"backup": folder,
    "prepare": folder}) in place of a real one, never a real console (without the file: a folder that is not there, so the task fails);
    its USB driver check and setup answer from CCS_TEST_DRIVER_FILE ({"check": answer,
    "setup": answer}; without the file the driver is not part of a simulated console's task, as in the Workbench). The worker itself is the
    Workbench program the test names in CCS_WORKBENCH_EXE, with its engine, identity checks, archive format and verification"""
    import backup_task as bt
    def sim():
        try:
            with open(BACKUP, encoding="utf-8") as h: j = json.load(h)
        except (OSError, ValueError): j = None
        return j if isinstance(j, dict) else {"backup": BACKUP + ".none", "prepare": BACKUP + ".none"}
    bt.SIMULATED = sim
    if not WSTAND:   # the console's USB mode as the test sets it (<CCS_TEST_BACKUP_CONSOLE>.usb-look: {"seen": ...}), never a look at this PC's USB
        def usb_look():
            try:
                with open(BACKUP + ".usb-look", encoding="utf-8") as h: j = json.load(h)
            except (OSError, ValueError): j = None
            _log({"t": round(time.time(), 3), "usb-look": True})
            return j if isinstance(j, dict) else {"seen": "other", "why": None}
        bt.USB_LOOK = usb_look
    if DRIVERF:
        def driver(action):
            try:
                with open(DRIVERF, encoding="utf-8") as h: spec = json.load(h)
            except (OSError, ValueError): spec = {}
            _log({"t": round(time.time(), 3), "driver": action})
            return spec.get(action) or ({"state": "ready"} if action == "check" else {"ok": True, "result": "installed"})
        bt.DRIVER = driver

def engine_admission():
    """the backup prerequisite answered by the Workbench engine's own Admission (CCS_TEST_ADMIT_EXE: the engine's test program, which runs
    it for simulated consoles' backups) over the backups the test's settings name (CCS_WORKBENCH_SETTINGS), as the app's console worker
    answers it for a real console's, while the test's admit file (CCS_TEST_ADMIT_FILE) says "engine"; the stand-in's answer otherwise"""
    import console_home, subprocess
    stand_admit = console_home.DISPATCH.admit
    def engine():
        try:
            with open(os.environ.get("CCS_TEST_ADMIT_FILE") or "", encoding="utf-8") as f: return f.read().strip() == "engine"
        except (OSError, TypeError): return False
    def run(hwid, op, subject, preview):
        args = [ADMIT_EXE, "--admit-simulated", "--settings", os.environ.get("CCS_WORKBENCH_SETTINGS") or "", "--hwid", str(hwid), "--operation", op, "--subject", str(subject or "review")] + (["--preview"] if preview else [])
        try: p = subprocess.run(args, capture_output=True, timeout=900, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0)); r = json.loads(p.stdout.decode("utf-8"))
        except (OSError, subprocess.TimeoutExpired, ValueError, UnicodeDecodeError): r = {}
        _log({"t": round(time.time(), 3), "admission": op, "preview": preview, "ok": r.get("ok") is True, "code": r.get("code")})
        return r if isinstance(r, dict) else {}
    def admit(hwid, op, subject):
        if not engine(): return stand_admit(hwid, op, subject)
        r = run(hwid, op, subject, False)
        if r.get("ok") is not True: return {"ok": False, "code": str(r.get("code") or "backup-required"), "text": str(r.get("text") or "")}
        return {"ok": True, "ticket": r.get("ticket"), "data_only": r.get("data_only") is True, "text": r.get("text"), "baseline_utc": r.get("baseline_utc"), "current_utc": r.get("current_utc")}
    console_home.DISPATCH.admit = admit

# the stand-in Workbench worker (worker_standin): its first line is the request (or --usb-look); it plays the scenario's next script for
# that request ({"send": event}, {"wait": command}, {"hold": name}: until <scenario>.release-<name> exists, {"exit": code}), then waits as
# the engine's AfterOperation does (finish: "finished", then it ends; quit or the end of its input: it ends). Every request and command
# it gets is logged to <scenario>.log
STANDIN_WORKER = r'''import json, os, sys, time
sp = os.environ["CCS_TEST_WORKER_STANDIN"]; log = open(sp + ".log", "a", encoding="utf-8")
def note(o): log.write(json.dumps(o) + "\n"); log.flush()
def scen():
    try: return json.load(open(sp, encoding="utf-8"))
    except (OSError, ValueError): return {}
if "--usb-look" in sys.argv:
    note({"usb-look": True}); sys.stdout.write(json.dumps(scen().get("usb-look") or {"seen": "other"}) + "\n"); sys.exit(0)
def send(o): sys.stdout.write(json.dumps(o) + "\n"); sys.stdout.flush()
def recv():
    line = sys.stdin.readline()
    if not line: return None
    o = json.loads(line); note({"got": o}); return o
req = recv() or {}; cmd = req.get("cmd")
if cmd == "setup-backups":
    send(dict({"event": "result", "state": "listed"}, **(scen().get("setup-backups") or {"backups": []}))); sys.exit(0)
runs = scen().get(cmd) or [[]]; cf = sp + "." + str(cmd) + ".count"
try: n = int(open(cf).read())
except (OSError, ValueError): n = 0
open(cf, "w").write(str(n + 1)); script = runs[min(n, len(runs) - 1)]
for st in script:
    if "send" in st: send(st["send"])
    elif "wait" in st:
        while True:
            o = recv()
            if o is None: sys.exit(0)
            if o.get("cmd") == st["wait"]: break
    elif "hold" in st:
        while not os.path.exists(sp + ".release-" + st["hold"]): time.sleep(0.1)
    elif "exit" in st: sys.exit(st["exit"])
while True:
    o = recv()
    if o is None or o.get("cmd") == "quit": break
    if o.get("cmd") == "finish": send({"event": "finished", "restarting": True}); break
'''

def worker_standin():
    """the Workbench program's place taken by the stand-in worker above (only its --backup-worker and --usb-look starts: the program named
    in CCS_WORKBENCH_EXE, which the test sets to this Python), the USB driver step answered as ready"""
    import backup_task as bt, subprocess
    script = WSTAND + ".worker.py"
    with open(script, "w", encoding="utf-8") as f: f.write(STANDIN_WORKER)
    exe = os.path.abspath(os.environ.get("CCS_WORKBENCH_EXE") or "")
    real = subprocess.Popen
    class Popen(real):
        def __init__(self, args, *a, **kw):
            if isinstance(args, (list, tuple)) and len(args) > 1 and os.path.abspath(str(args[0])) == exe and args[1] in ("--backup-worker", "--usb-look"):
                args = [sys.executable, "-I", "-u", script] + list(args[1:])
            super().__init__(args, *a, **kw)
    subprocess.Popen = Popen
    bt.DRIVER = lambda action: {"state": "ready"} if action == "check" else {"ok": True, "result": "installed"}

def install():
    if WSTAND: worker_standin()
    if DELAY: slow_changes()
    if BACKUP: backup_consoles()
    if ADMIT_EXE: engine_admission()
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
        if os.environ.get("CCS_WORKBENCH_SETTINGS"):   # the friendly console names, in the test's own Workbench settings file (never this PC's)
            import console_names; console_home.DISPATCH.names = console_names
    install()
    runpy.run_path(os.path.join(SRC, "companion_app.py"), run_name="__main__")
