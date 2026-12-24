"""Back Up Console and Prepare Console inside Install on Console (Classic Cart Studio for Windows). The backup and the preparation are made
by the CCS Console Workbench engine installed with the app, run headless: the Workbench program started with --backup-worker (its
WorkerHost; one console operation per process, JSON lines over its standard input and output, no window). Its own engine identifies the
console, checks it, reads, saves, verifies and keeps the console lock; this module only starts it, follows it and answers it, and never
reads or writes a console or a backup file itself. Whether a backup lets a change proceed is decided afterwards, from scratch, by the
installation's own backup prerequisite (backup_admission), never by what this task reported.
  destination()        where new backups go (the Workbench's own settings file, which its library and the backup prerequisite read): the
                       backup folder and the second backup copy, each with its state now. A folder saved there that is not there now is
                       "saved-missing": never made again without the person's own choice
  choose(which, path)  the folder chosen in the app's own folder dialog for "primary" or "archive", checked, then saved in those settings
                       (every other setting kept); the two destinations are never the same folder
  start(...)           one task: the PC's USB driver checked (and set up only when the person asks, with Windows' permission); for the
                       review's backup (mode "backup") the worker first tries Back Up Console's automatic start (its "entry": "auto": the
                       prepared console, on its menu in its normal mode, restarted into the backup program by hakchi's own memory boot, with
                       nothing written to its storage); when that cannot run (the worker says why: "entry-manual") or the person chose the
                       manual start, the console is waited for in recovery mode (FEL), then the worker started for exactly the console this
                       review was made for (its key and model: any other console is refused by the engine before anything is read)
  status, cancel, driver_setup, confirm, finish, end   the task as it goes on; finish restarts the console through the engine. A backup
                       task's session that is let go (a new task, the wizard closed) is ended the same way: the backup program, which only
                       reads, restarts the console into its own system, so it never keeps running in the console's memory after its task
                       (a Super NES Classic running it may not switch off with POWER). A preparation's session is only let go (quit).
                       First-time setup is the exception: when the next task goes on with the same console (identify, then its first backup
                       or Prepare Console; a first backup, then Prepare Console), the backup program is left running (quit) and the next
                       task uses it ("resume"); for Prepare Console the backup program starts the preparation program in the console's RAM
                       in its place (the engine's hand-over), so the backup and the preparation need one start in recovery mode
  start("identify")    Install on Console's first-time setup: the console in recovery mode identified (its key and model) and nothing else
                       read, so the page can offer only that console's own verified first backup (setup_backups) or a new one
  setup_backups()      Set Up This Console's first backups already made on this PC (the Workbench's worker lists its library: setup-backups),
                       with the console this app last set up (setup-binding.json: its key, model, backup and when it was verified), so a
                       preparation can go on after a failure, a retry, another screen or a restart of the app without a new backup.
                       start("prepare") takes a console only from that list or from the setup backup just made; the preparation's own
                       backup prerequisite then checks the backup again on the console it identifies
  pc_drives, media_check, start("media")   the console's USB drives and SD cards, moved to this PC while the console is off: listed, checked
                       and backed up by the Workbench's own storage backup (its worker's storage-list, storage-check, storage-backup)
Only one task at a time; while it runs, the app's other console operations wait (console_home.Dispatcher asks owns_console()).
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import hashlib, json, math, os, re, secrets, subprocess, sys, threading, time
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
from common import data_path

NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)
MODELS = ("nes-classic-edition", "snes-classic-edition")
SHORT = {"nes-classic-edition": "NES Classic", "snes-classic-edition": "SNES Classic"}   # = CcsBackup ConsoleModels ShortName (backup file names)
PREPARED = ("prepared", "already-prepared")   # Preparation's own finished states for hakchi alone (PrepOutcome.Ok, without add-ons)
POLL = 1.5   # seconds between two looks for the console in recovery mode
# what the worker can say it sees on the USB while it waits (RecoverySessions.AwaitEntry; its usb-wait event)
USB_MODES = ("none", "fel", "update", "shell", "shell-other", "restart-held", "restarting", "restarted", "running", "several", "other", "handoff", "handoff-failed", "connecting")
# of those, the ones that need the person to do something with the console (start it in recovery mode, connect only one console): the task's
# state is "waiting" then, and the page shows the steps; every other mode is the console or the worker going on by itself ("running")
USB_ACTION = ("none", "restarted", "shell-other", "several", "other", "handoff-failed")
# (the worker says itself whether its usb-wait needs the person, "act": RecoverySessions.NeedsPerson; USB_ACTION is used only when it does not)
# test only (route_test_backend.py sets them in its own process; the app never does): SIMULATED() -> {"backup": folder, "prepare": folder},
# the simulated consoles the worker opens in place of a real one; DRIVER(action) in place of the Workbench's --driver-check / --driver-setup
SIMULATED = None
DRIVER = None
USB_LOOK = None   # test only: the Workbench's --usb-look answer

def _sim() -> dict | None:
    s = SIMULATED() if callable(SIMULATED) else SIMULATED
    return s if isinstance(s, dict) else None

def console_key(hwid) -> str:
    """the key the Workbench gives a console (ConsoleNameBook.KeyOf): SHA-256 of its hardware ID without spaces, in lowercase hex"""
    n = str(hwid or "").replace(" ", "").lower()
    return hashlib.sha256(n.encode("ascii", "replace")).hexdigest() if n else ""

# ---- where new backups go (the Workbench's settings; Library/Records.cs Settings.Load / Write) ----
def settings_path() -> str:
    return os.environ.get("CCS_WORKBENCH_SETTINGS") or os.path.join(os.environ.get("LOCALAPPDATA") or "", "CCS Console Backup", "settings.json")

def _documents() -> str:
    """this person's Documents folder as Windows knows it (it may be redirected), as Environment.SpecialFolder.MyDocuments reads it"""
    if os.name == "nt":
        try:
            import ctypes, uuid
            from ctypes import wintypes
            g = uuid.UUID("{FDD39AD0-238F-46AF-ADB4-6C85480369C7}").bytes_le; p = ctypes.c_wchar_p()
            f = ctypes.windll.shell32.SHGetKnownFolderPath; f.argtypes = (ctypes.c_char_p, wintypes.DWORD, wintypes.HANDLE, ctypes.POINTER(ctypes.c_wchar_p))
            if f(g, 0, None, ctypes.byref(p)) == 0 and p.value:
                v = p.value; ctypes.windll.ole32.CoTaskMemFree(p); return v
        except Exception: pass
    return os.path.join(os.environ.get("USERPROFILE") or os.path.expanduser("~"), "Documents")

def _rooted(p) -> bool: return isinstance(p, str) and bool(re.match(r"^([A-Za-z]:[\\/]|\\\\[^\\/?.])", p)) and len(p) <= 1024 and not any(c in p for c in '"<>|?*\0')

def place(p) -> str:
    """ready (a folder), new (made when the backup is saved: its nearest existing parent is a folder), missing (its drive or share is not
    there now), or invalid (not a complete folder path, or a file)"""
    if not _rooted(p): return "invalid"
    try:
        if os.path.isdir(p): return "ready"
        if os.path.exists(p): return "invalid"
        q = os.path.abspath(p)
        while True:
            up = os.path.dirname(q)
            if up == q: return "missing"
            if os.path.exists(up): return "new" if os.path.isdir(up) else "invalid"
            q = up
    except (OSError, ValueError): return "missing"

def _settings() -> dict:
    """the Workbench's settings as saved ({} when there are none or they cannot be read)"""
    try:
        with open(settings_path(), "rb") as f: raw = f.read(1 << 20)
        d = json.loads(raw.decode("utf-8-sig"))
    except (OSError, ValueError, UnicodeDecodeError): return {}
    return d if isinstance(d, dict) else {}

def settings_read() -> tuple[dict, bool]:
    """the settings for a change: ({...}, True), ({}, True) when there is no file yet, or ({}, False) when a file is there but cannot be read
    now (the Workbench may be writing it): then nothing is written, so a copy without its other settings never replaces it"""
    try:
        with open(settings_path(), "rb") as f: raw = f.read(1 << 20)
    except FileNotFoundError: return {}, True
    except OSError: return {}, False
    try: d = json.loads(raw.decode("utf-8-sig"))
    except (ValueError, UnicodeDecodeError): return {}, False
    return (d, True) if isinstance(d, dict) else ({}, False)

def _saved(st: str) -> str:
    """a folder saved in the Workbench's settings that is not there now is never "new": the person chooses it (or another) again"""
    return "saved-missing" if st in ("new", "missing") else st

def _same(a, b) -> bool:
    try: return bool(a and b) and os.path.normcase(os.path.abspath(a)).rstrip("\\/") == os.path.normcase(os.path.abspath(b)).rstrip("\\/")
    except (OSError, ValueError): return False

def _volume(p):
    """the volume a folder (or its nearest existing parent) is on, as Windows names it; None when it cannot be told"""
    try:
        q = os.path.abspath(p)
        while not os.path.exists(q):
            up = os.path.dirname(q)
            if up == q: return None
            q = up
        if os.name == "nt":
            import ctypes
            buf = ctypes.create_unicode_buffer(1024)
            if ctypes.windll.kernel32.GetVolumePathNameW(q, buf, 1024): return buf.value.lower()
        return os.stat(q).st_dev
    except (OSError, ValueError, AttributeError): return None

def _free(p):
    try:
        q = os.path.abspath(p)
        while not os.path.exists(q):
            up = os.path.dirname(q)
            if up == q: return None
            q = up
        import shutil
        return shutil.disk_usage(q).free
    except (OSError, ValueError): return None

def destination() -> dict:
    """{"primary", "primary_state", "primary_from", "archive", "archive_state", "archive_from", "archive_off", "same_drive", "usable", "settings"}:
    the folders the Workbench saves new backups to (its settings, or its defaults: Documents\\CCS Console Backups and its Second Copy folder).
    archive_off: the settings say no second copy. A state is ready, new (a default folder made when the backup is saved), saved-missing
    (saved in the settings but not there now) or invalid"""
    d = _settings(); default = os.path.join(_documents(), "CCS Console Backups")
    p = d.get("primary_folder") if _rooted(d.get("primary_folder")) else None
    if p: primary, pfrom, ps = p, "saved", _saved(place(p))
    else: primary, pfrom, ps = default, "default", place(default)
    # as the Workbench reads its settings: without an archive_folder entry its second copy goes to the default folder's Second Copy,
    # wherever the primary folder is; an empty entry means no second copy
    if "archive_folder" in d:
        a = d.get("archive_folder") if _rooted(d.get("archive_folder")) else None; afrom = "saved"; ast = _saved(place(a)) if a else None
    else: a = os.path.join(default, "Second Copy"); afrom = "default"; ast = place(a)
    if a and _same(a, primary): ast = "same"
    same = bool(a) and ast in ("ready", "new") and ps in ("ready", "new") and _volume(primary) is not None and _volume(primary) == _volume(a)
    return {"primary": primary, "primary_state": ps, "primary_from": pfrom, "primary_free": _free(primary) if ps in ("ready", "new") else None,
            "archive": a, "archive_state": ast, "archive_from": afrom if a else None, "archive_off": not a, "archive_free": _free(a) if a and ast in ("ready", "new") else None,
            "same_drive": same, "usable": ps in ("ready", "new"), "archive_usable": not a or ast in ("ready", "new"), "settings": settings_path()}

def _write_settings(d: dict):
    """the settings file written whole and then put in place (Durable.WriteAtomic's order); every entry this app does not change is kept"""
    f = settings_path(); os.makedirs(os.path.dirname(f), exist_ok=True)
    tmp = f + "." + secrets.token_hex(4) + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as h: json.dump(d, h, indent=2, ensure_ascii=False); h.flush(); os.fsync(h.fileno())
    for wait in (0.05, 0.1, 0.2, 0.4, None):   # Windows refuses the replace for a moment while the Workbench reads the file
        try: os.replace(tmp, f); return
        except PermissionError:
            if wait is None:
                try: os.remove(tmp)
                except OSError: pass
                raise
            time.sleep(wait)

def choose(which: str, path) -> dict:
    """the folder chosen in the app's own folder dialog for the backup folder ("primary") or the second backup copy ("archive"): checked,
    then saved in the Workbench's settings for every later backup (in Classic Cart Studio and in CCS Console Workbench)"""
    if which not in ("primary", "archive"): return {"ok": False, "code": "bad-folder", "error": T("studio.backup_task.folder_cannot_be_used")}
    if place(path) not in ("ready", "new"): return {"ok": False, "code": "bad-folder", "error": T("studio.backup_task.folder_cannot_be_used")}
    full = os.path.abspath(path); now = destination()
    other = now["archive"] if which == "primary" else now["primary"]
    if other and _same(full, other): return {"ok": False, "code": "same-folder", "error": T("studio.backup_task.same_folder"), "destination": now}
    d, readable = settings_read()
    if not readable: return {"ok": False, "code": "settings", "error": T("studio.backup_task.settings_not_saved", error=T("studio.backup_task.settings_unreadable")), "destination": now}
    d.setdefault("schema", "ccs-console-backup-settings/1")
    if which == "primary":
        if "archive_folder" not in d: d["archive_folder"] = now["archive"] or ""   # the second copy stays where it was (its default named, not moved with the backup folder)
        d["primary_folder"] = full
    else:
        if "primary_folder" not in d: d["primary_folder"] = now["primary"]
        d["archive_folder"] = full
    with _lock:
        if _busy(): return {"ok": False, "code": "busy", "error": T("studio.backup_task.busy"), "destination": now}
        try: os.makedirs(full, exist_ok=True)   # the person's own choice: a folder saved here is there (a saved folder that goes missing later is never made again)
        except OSError: return {"ok": False, "code": "bad-folder", "error": T("studio.backup_task.folder_cannot_be_used"), "destination": now}
        try: _write_settings(d)
        except OSError as e: return {"ok": False, "code": "settings", "error": T("studio.backup_task.settings_not_saved", error=str(e)), "destination": now}
    return {"ok": True, "destination": destination(), "saved": which}

def suggested_name(model: str | None, key: str | None, friendly: str | None = None) -> str:
    """the suggested name of a new backup file at this minute: the console's friendly name and the date and time ("NES Classic (1) Backup
    2026-12-18 1405", as the Workbench suggests it); without one, the name the engine gives it (BackupFormat.FileStem)"""
    now = time.strftime('%Y-%m-%d %H%M')
    if friendly: return T("studio.backup_task.console_backup", friendly=friendly, now=now)
    short = SHORT.get(model or "", "NES Classic"); tag = (key or "")[:8]
    return f"{short} Backup {now}" + (f" (console {tag})" if tag else "")

# ---- the task ----
def _workbench() -> str | None:
    """the Workbench program installed with the app (CCS_WORKBENCH_EXE, as the Windows app's host passes it to this helper)"""
    exe = os.environ.get("CCS_WORKBENCH_EXE") or ""
    return exe if exe and os.path.isfile(exe) else None

_lock = threading.RLock(); _task = None   # the one task (the newest); a finished one stays until the next starts or the wizard ends it

def _busy() -> bool:
    t = _task
    return bool(t and not t.closed())

def owns_console() -> bool:
    """while a task looks for the console, runs on it or waits for it to restart, no other console operation of this app starts"""
    return _busy()

def worker_alive() -> bool:
    t = _task
    return bool(t and t.alive())

# Prepare Console's confirmation is accepted only while it is fresh. Every state of a task carries this app's clock ("clock", which
# never goes back) and CONFIRM_WINDOW; the page sends the clock of the state it last saw with the confirmation ("asof"), and the
# confirmation is accepted only within CONFIRM_WINDOW seconds of it. The check and every state are made under the same lock. So a
# state with a clock later than asof + CONFIRM_WINDOW that does not say "confirmed" settles a confirmation whose answer never came,
# by reading alone: it was not accepted, and one that arrives after that state is refused ("late"). The clock is given rounded down,
# so the clock a state shows is never later than the clock it was made at.
CONFIRM_WINDOW = 10.0
def _clock() -> float: return math.floor(time.monotonic() * 1000) / 1000

class Task:
    FINAL = ("done", "restarted", "canceled", "failed")
    def __init__(self, mode: str, key: str | None, model: str | None, one_copy: bool, name: str, sources: list | None = None):
        self.id = secrets.token_hex(8); self.mode = mode; self.key = key or None; self.model = model or None; self.one_copy = one_copy; self.name = name
        self.sources = sources or []   # mode "media": the USB drives and SD cards chosen on this PC ({"key", "mode"})
        self.state = "driver-check"; self.conn = None; self.driver = None; self.progress = None; self.console = None; self.usual = None
        self.result = None; self.plan = None; self.restart = None; self.error = None; self.proc = None; self.stop = False; self.confirmed = False
        self.at = time.time(); self.cond = threading.Condition(_lock); self.seen = []
        self.manual = False; self.entry = None; self.fallback = False   # the automatic start: not tried (manual), why it did not run (entry), go on to the manual start (fallback)
        self.usb = None   # what the worker sees on the USB while it waits for the console in recovery mode ({"mode", "text", "detail"}: its usb-wait event)
        self.resume = False   # the console program of the previous first-time setup step was left running for this task
        self.handoff = None   # why the backup program could not start the preparation program in its place (the engine's own words), once said
        self.safety = None   # Prepare Console: how the console as it is now is proved ("reuse": the backup made just before; "match": checked against
                             # the newest backup; "protect": a new safety backup), from the engine's progress
        self.power_off = False   # the console was switched off with its POWER switch and turns itself off (the worker said so): not a lost connection
        self.ask = None   # Prepare Console: why a safety backup is needed (the engine's own words) while the engine waits for the person's answer
        self.finish_asked = False   # a restart of the console was asked of the worker and its answer ("finished") has not come yet
        self.leaving = False   # the session is being let go (_let_go): a restart the console refuses is not asked for again
        self.power_watch = None   # what the console program in memory says about the console's POWER switch (the worker's power-watch event):
                                  # {"available", "state", "words"[, "text", "detail"]}. It reports only; power_off alone says the console turns itself off

    # (the lock is held for every change below)
    def alive(self) -> bool: return bool(self.proc and self.proc.poll() is None)
    def closed(self) -> bool: return self.state in self.FINAL and not self.alive()

    def public(self) -> dict:
        r = self.result or {}
        out = {"ok": True, "task": self.id, "mode": self.mode, "state": self.state, "alive": self.alive(), "final": self.state in self.FINAL,
               "expected_tag": (self.key or "")[:8] or None, "expected_model": self.model if self.key and self.model in MODELS else None, "one_copy": self.one_copy, "progress": self.progress, "console": self.console, "usual": self.usual,
               "conn": self.conn, "driver": self.driver, "plan": self.plan, "restart": self.restart, "error": self.error, "entry": self.entry, "usb": self.usb,
               "resume": self.resume, "handoff": self.handoff, "safety": self.safety, "ask": self.ask, "power_off": self.power_off, "power_watch": self.power_watch,
               # (Prepare Console: this task accepted the person's confirmation (confirm), so its steps may have changed the console.
               # Said in the answer to the confirmation and in every status after it; a task never takes it back)
               "confirmed": self.mode == "prepare" and self.confirmed,
               "clock": _clock(), "confirm_window": CONFIRM_WINDOW,
               "can_cancel": self.state in ("driver-check", "driver", "waiting", "running", "plan", "safety") and not (self.mode == "prepare" and self.confirmed)}
        if self.result is not None:
            out["result"] = {k: r.get(k) for k in ("operation", "state", "problem", "primary", "archive", "partial", "copy_problem", "two_copies", "same_disk", "bytes",
                                                   "simulated", "console_tag", "state_text", "recovery_baseline", "external", "done", "record", "sources", "scope_complete", "protected",
                                                   "why", "reason", "menu", "stage", "program", "carried")}
            out["result"]["details"] = _lines(r.get("details"))
            # (a wait that ended while its one request to end a console program stood refused or unconfirmed: the page keeps the
            # instruction and the reason, "problem", on the result; no other code is passed on)
            if r.get("code") == "restart-held": out["result"]["code"] = "restart-held"
            if self.mode == "prepare": out["result"]["prepared"] = r.get("state") in PREPARED
        return out

    def send(self, req: dict) -> bool:
        p = self.proc
        if not p or p.poll() is not None or not p.stdin: return False
        try: p.stdin.write((json.dumps(req, ensure_ascii=False).replace("\n", " ") + "\n").encode("utf-8")); p.stdin.flush(); return True
        except (OSError, ValueError): return False

def _driver(exe: str, action: str) -> dict:
    """the Workbench's own USB driver check (reads only) or setup (Windows asks for permission): its JSON answer"""
    if DRIVER is not None: return DRIVER(action)
    args = [exe, "--driver-check" if action == "check" else "--driver-setup", "--settings", settings_path()]
    try: p = subprocess.run(args, capture_output=True, timeout=60 if action == "check" else 1800, creationflags=NO_WINDOW)
    except (OSError, subprocess.TimeoutExpired) as e: return {"state": "unreadable", "message": T("studio.backup_task.driver_check_failed", error=type(e).__name__)}
    try: return json.loads(p.stdout.decode("utf-8"))
    except (ValueError, UnicodeDecodeError): return {"state": "unreadable", "message": T("studio.backup_task.driver_check_failed", error=f"exit {p.returncode}")}

def _driver_view(d: dict) -> dict:
    return {k: d.get(k) for k in ("state", "kind", "elevation", "available", "message", "notes", "details", "blocker", "result", "ok", "restart_pending", "refused")}

def _look() -> dict | None:
    """one look at the console's USB connection (reads only; no network probe): the connection check's assessment"""
    import console_connection as cc
    r = cc.check(data_path("connection-repair.json"), probe=False)
    return r.get("assessment") if r.get("ok") and isinstance(r.get("assessment"), dict) else {"state": "Unchecked", "usable": False, "title": "", "detail": r.get("error") or ""}

USB_SEEN = ("none", "several", "fel", "update", "shell", "other", "busy")

def usb_look() -> dict:
    """{"ok", "seen", "why"}: which mode the console connected over USB shows now (the Workbench's --usb-look: recovery mode "fel", its USB
    update mode "update", a console program still running "shell", none, several, other), read only: the device is opened only to read its
    endpoints. Never while a task of this app or another console operation has the console ("busy")"""
    if _busy(): return {"ok": True, "seen": "busy", "why": None}
    if USB_LOOK is not None: r = USB_LOOK()
    else:
        exe = _workbench()
        if not exe: return {"ok": False, "code": "no-workbench", "error": T("studio.backup_task.workbench_missing")}
        try:
            p = subprocess.run([exe, "--usb-look"], capture_output=True, timeout=30, creationflags=NO_WINDOW)
            r = json.loads(p.stdout.decode("utf-8"))
        except (OSError, subprocess.TimeoutExpired, ValueError, UnicodeDecodeError): r = {"seen": "other", "why": None}
    seen = r.get("seen") if isinstance(r, dict) and r.get("seen") in USB_SEEN else "other"
    return {"ok": True, "seen": seen, "why": (str(r.get("why"))[:300] if isinstance(r, dict) and r.get("why") else None)}

def _conn_view(a: dict) -> dict:
    c = a.get("console") or {}
    return {"state": a.get("state"), "usable": a.get("usable") is True, "title": a.get("title") or "", "detail": a.get("detail") or "", "repair": a.get("repair") or "None",
            "person_steps": a.get("person_steps") or [], "instance": c.get("instance_id"), "console": c}

def _run(t: Task, exe: str | None):
    """the task's own thread: the driver, the console in recovery mode, then the worker; every step looks at t.stop first"""
    sim = _sim().get("prepare" if t.mode == "prepare" else "backup") if _sim() else None
    try:
        if t.mode == "media": _run_media(t, exe); return
        # 1. this PC's USB driver for the console in recovery mode (a simulated console never touches drivers, as in the Workbench)
        if not sim or DRIVER is not None:
            look = True
            while True:
                if look:
                    d = _driver(exe, "check")
                    with _lock:
                        if t.stop: return
                        t.driver = _driver_view(d)
                        if d.get("state") == "ready": break
                        t.state = "driver"; t.cond.notify_all()
                with _lock:   # the person sets it up (driver_setup), checks again (driver_again) or cancels
                    while not t.stop and t.state == "driver": t.cond.wait(1.0)
                    if t.stop: return
                    go = t.state
                if go != "driver-setup": look = True; continue
                r = _driver(exe, "setup")
                with _lock:
                    if t.stop: return
                    if r.get("ok") and not r.get("restart_pending"): t.state = "driver-check"; look = True; continue
                    t.driver = dict(_driver_view(r), state="restart" if r.get("ok") else "setup-failed"); t.state = "driver"; t.cond.notify_all()
                look = False
        # 2a. Back Up Console's automatic start (the review's backup only: its console was read in normal mode just now), unless the console
        #     is already in recovery mode or the person chose the manual start: the worker restarts the console into the backup program and
        #     makes the backup; when it cannot start that way it says why ("entry-manual") and nothing on the console was changed: 2b
        if t.mode == "backup" and not t.manual:
            if not exe and not sim:
                with _lock: t.state = "failed"; t.error = T("studio.backup_task.workbench_missing"); return
            a = _look() if not sim else {"state": "Unchecked"}
            with _lock:
                if t.stop: return
                t.conn = _conn_view(a)
            if a.get("state") != "FelReady":
                if not _worker(t, exe, sim, entry=True): return
                _read(t)
                with _lock:
                    if not t.fallback or t.stop: return
                    t.fallback = False; t.proc = None; t.progress = None
        # 2b. the console in recovery mode: the person switches it off, holds RESET, switches it on; this waits (no time limit, Cancel stops it).
        #     Not for a step that goes on with the console program the previous first-time setup step left running (resume): its worker
        #     finds that program itself, so nothing is asked of the person and the task stays under way
        if not t.resume:
            with _lock:
                if t.stop: return
                t.state = "waiting"; t.cond.notify_all()
            while True:
                a = _look()
                with _lock:
                    if t.stop: return
                    t.conn = _conn_view(a)
                    if a.get("state") == "FelReady": break
                time.sleep(POLL)
        # 3. the worker: the Workbench program, headless, for exactly this console
        if not exe:
            with _lock: t.state = "failed"; t.error = T("studio.backup_task.workbench_missing"); return
        if not _worker(t, exe, sim, entry=False): return
        _read(t)
    except Exception as e:   # never a verified result: the task says it stopped
        with _lock:
            if t.state not in Task.FINAL: t.state = "failed"; t.error = T("studio.backup_task.worker_stopped", detail=type(e).__name__)
    finally:
        with _lock:
            if t.stop and t.state not in Task.FINAL: t.state = "canceled"
            t.cond.notify_all()

def _worker(t: Task, exe: str | None, sim: str | None, entry: bool) -> bool:
    """the Workbench program started headless for this task and asked for its operation (entry: Back Up Console's automatic start first);
    False: it could not start, or the task was canceled (the task says so)"""
    args = _worker_args(exe, t.one_copy) if exe else None
    if args is None:
        with _lock: t.state = "failed"; t.error = T("studio.backup_task.workbench_missing"); return False
    try: log = open(os.path.join(data_path("console"), "backup-worker.log"), "ab" if not entry and t.entry or t.resume else "wb")
    except OSError: log = subprocess.DEVNULL
    with _lock:
        if t.stop: return False
        try: t.proc = subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=log, cwd=os.path.dirname(exe), creationflags=NO_WINDOW)
        except OSError as e: t.state = "failed"; t.error = T("studio.backup_task.worker_could_not_start", error=str(e)); return False
        finally:
            if log is not subprocess.DEVNULL: log.close()   # the worker has its own handle
        t.state = "running"; t.progress = None; t.power_watch = None; t.cond.notify_all()   # (a new worker: what an earlier one said about the POWER switch is not this one's)
        req = {"cmd": {"prepare": "prepare-plan", "identify": "identify"}.get(t.mode, "backup"), "console": "simulated" if sim else "real"}
        if sim: req["folder"] = sim
        if t.mode in ("backup", "setup-backup"): req["name"] = "ask"
        if t.mode == "setup-backup": req["carry"] = True   # its verified backup is handed to the preparation that follows on the same running program
        if t.mode == "prepare": req["safety"] = "ask"   # a safety backup is made only after the person is told why (Engine/Continuity.cs)
        if t.resume: req["resume"] = True
        if t.key: req["expect_console"] = t.key
        if t.key and t.model: req["expect_model"] = t.model
        if entry: req["entry"] = "auto"
        t.send(req)
    return True

def _worker_args(exe: str, one_copy: bool) -> list:
    return [exe, "--backup-worker", "--installed", "--settings", settings_path()] + (["--no-second-copy"] if one_copy else [])

def _run_media(t: Task, exe: str | None):
    """mode "media": the chosen USB drives and SD cards, now connected to this PC, backed up by the Workbench's own storage backup (its
    worker's storage-backup: the drives checked again by their identity, the backup verified, the second copy as for console backups). No
    console takes part: the console is switched off while its storage is connected here"""
    if not exe:
        with _lock: t.state = "failed"; t.error = T("studio.backup_task.workbench_missing"); return
    try: log = open(os.path.join(data_path("console"), "backup-worker.log"), "wb")
    except OSError: log = subprocess.DEVNULL
    with _lock:
        if t.stop: return
        try: t.proc = subprocess.Popen(_worker_args(exe, t.one_copy), stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=log, cwd=os.path.dirname(exe), creationflags=NO_WINDOW)
        except OSError as e: t.state = "failed"; t.error = T("studio.backup_task.worker_could_not_start", error=str(e)); return
        finally:
            if log is not subprocess.DEVNULL: log.close()
        t.state = "running"; t.progress = None; t.cond.notify_all()
        t.send({"cmd": "storage-backup", "sources": t.sources, "entry": "studio"})
    _read(t)

def _ask(req: dict, one_copy: bool = False, timeout: float = 600) -> dict:
    """one question to the Workbench's worker that ends with its result (storage-list, storage-check): its result event, or why there is none.
    Its input stays open until the answer (an input that ends is a cancel)"""
    exe = _workbench()
    if not exe: return {"state": "failed", "problem": T("studio.backup_task.workbench_missing")}
    try: p = subprocess.Popen(_worker_args(exe, one_copy), stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, cwd=os.path.dirname(exe), creationflags=NO_WINDOW)
    except OSError as e: return {"state": "failed", "problem": T("studio.backup_task.worker_could_not_start", error=str(e))}
    out = {"state": "failed", "problem": T("studio.backup_task.worker_stopped", detail="no answer")}
    timer = threading.Timer(timeout, lambda: p.kill()); timer.start()
    try:
        p.stdin.write((json.dumps(req, ensure_ascii=False) + "\n").encode("utf-8")); p.stdin.flush()
        for raw in iter(p.stdout.readline, b""):
            try: ev = json.loads(raw.decode("utf-8"))
            except (ValueError, UnicodeDecodeError): continue
            if isinstance(ev, dict) and ev.get("event") == "result": out = ev; break
            if isinstance(ev, dict) and ev.get("event") == "error": out = {"state": "failed", "problem": str(ev.get("text") or "")}; break
    except (OSError, ValueError): pass
    finally:
        timer.cancel()
        for h in (p.stdin, p.stdout):
            try: h and h.close()
            except (OSError, ValueError): pass
        try: p.wait(10)
        except subprocess.TimeoutExpired: p.kill()
    return out

_KEY24 = re.compile(r"[0-9a-f]{24}")

def media_sources(v) -> list | None:
    """the chosen drives as the page sends them: [{"key": 24 hex digits (the Workbench's SourceIdentity.Key), "mode": "files" | "image"}],
    each drive once, at most 8; None when that is not what was sent"""
    if not isinstance(v, list) or not 1 <= len(v) <= 8: return None
    out, seen = [], set()
    for x in v:
        if not isinstance(x, dict): return None
        k, m = str(x.get("key") or ""), x.get("mode") or "files"
        if not _KEY24.fullmatch(k) or m not in ("files", "image") or k in seen: return None
        seen.add(k); out.append({"key": k, "mode": m})
    return out

def pc_drives() -> dict:
    """the USB drives and SD cards connected to this PC now, as the Workbench lists them (removable volumes or volumes on a USB, SD or MMC
    drive; never the drive Windows runs from), each with what Windows reports about it"""
    if _busy(): return {"ok": False, "code": "busy", "error": T("studio.backup_task.busy")}
    r = _ask({"cmd": "storage-list"}, timeout=120)
    if r.get("state") != "listed": return {"ok": False, "code": "list", "error": str(r.get("problem") or T("studio.backup_task.drives_not_listed"))}
    keep = ("key", "display", "root", "label", "file_system", "total_bytes", "free_bytes", "removable", "kind", "disk")
    return {"ok": True, "drives": [{k: d.get(k) for k in keep} for d in (r.get("drives") or []) if isinstance(d, dict)], "image": r.get("image") is True,
            "destination": destination()}

def media_check(sources: list, one_copy: bool) -> dict:
    """the chosen drives checked as the backup will check them (they are there, none holds the backup location, enough free space): the
    Workbench's StorageBackup.Estimate"""
    if _busy(): return {"ok": False, "code": "busy", "error": T("studio.backup_task.busy")}
    dest = destination()
    if not dest["usable"]: return {"ok": False, "code": "bad-folder", "error": T("studio.backup_task.folder_cannot_be_used"), "destination": dest}
    one_copy = bool(one_copy) and not dest["archive_off"] and not dest["archive_usable"]
    if not dest["archive_usable"] and not one_copy: return {"ok": False, "code": "archive", "error": T("studio.backup_task.archive_unavailable"), "destination": dest}
    r = _ask({"cmd": "storage-check", "sources": sources}, one_copy=one_copy)
    if r.get("state") != "estimated": return {"ok": False, "code": "refused", "error": str(r.get("problem") or T("studio.backup_task.drives_not_listed")), "destination": dest}
    return {"ok": True, "estimate": {k: r.get(k) for k in ("data_bytes", "image_bytes", "backup_bytes", "copy_bytes", "total_bytes", "free_bytes", "fits", "files", "size_note")},
            "destination": dest}

POWER_AVAILABLE = ("yes", "no", "unknown", "pending", "none")   # the engine's PowerWatch.Available
def _plain(v, n: int) -> str:
    """a short word or two of the engine's (a state, a console program's image name), kept to plain characters"""
    return re.sub(r"[^A-Za-z0-9 ./=_-]", "?", v if isinstance(v, str) else "")[:n]
def _note(fact: str):
    """one line of this program's own log (logs\\server.log) for a fact worth keeping after the task: never a console's identity, a
    person's name or a folder"""
    try: sys.stderr.write(time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()) + " backup task - " + fact + "\n"); sys.stderr.flush()
    except (OSError, ValueError, AttributeError): pass

def _lines(v) -> list:
    """the engine's Technical Details lines (what the automatic start found), bounded: text lines only"""
    return [str(x)[:300] for x in v[:40] if isinstance(x, str)] if isinstance(v, list) else []

def _read(t: Task):
    """the worker's events, one JSON line each, until it ends"""
    p = t.proc
    for raw in iter(p.stdout.readline, b""):
        try: ev = json.loads(raw.decode("utf-8"))
        except (ValueError, UnicodeDecodeError): continue
        if not isinstance(ev, dict): continue
        k = ev.get("event")
        with _lock:
            if k == "power-off" or ev.get("power_off") is True: t.power_off = True   # the console was switched off: it turns itself off
            if k == "progress":
                t.progress = {"phase": ev.get("phase"), "text": ev.get("text"), "done": ev.get("done"), "total": ev.get("total")}
                ph = {"reuse": "reuse", "match": "match", "match-verify": "match", "protect": "protect"}.get(ev.get("phase"))
                if t.mode == "prepare" and ph and not t.confirmed: t.safety = ph; t.ask = None
                if t.state == "safety": t.state = "running"
            elif k == "safety-ask":   # no backup shows the console as it is now: the engine waits for the person (backup-safety)
                t.ask = str(ev.get("reason") or "")[:1200]; t.state = "safety"
            elif k == "console":
                t.console = {"tag": ev.get("console_tag"), "key": ev.get("console_key"), "model": ev.get("physical_model"), "name": ev.get("model"), "display": _display(ev.get("console_key")),
                             "pc_name": _pc_name(ev.get("console_key"))}
                if t.key and ev.get("console_key") != t.key: t.send({"cmd": "cancel"})   # the engine refuses another console first; never read on
            elif k == "backup-name":
                t.usual = ev.get("usual")
                t.send({"cmd": "backup-name", "name": t.name or _first_name(t, ev)})   # the name typed before Start Backup, or the engine's usual one
            elif k == "usb-wait":
                # the worker waits for the console in recovery mode (or its update mode) and says what it sees; it goes on by itself
                m = ev.get("mode") if ev.get("mode") in USB_MODES else "other"
                act = ev.get("act") if isinstance(ev.get("act"), bool) else m in USB_ACTION   # the person has something to do now (the worker says so)
                t.usb = {"mode": m, "text": str(ev.get("text") or "")[:400], "act": act}
                if isinstance(ev.get("detail"), str) and ev["detail"]: t.usb["detail"] = ev["detail"][:400]   # a hand-over's technical reason
                if t.state in ("running", "waiting"): t.state = "waiting" if act else "running"
                if m == "handoff-failed": t.handoff = t.usb["text"]
            elif k == "power-watch":
                # what the console program says about the console's POWER switch, whenever it changes (its own words, and whether the
                # switch can turn the console off right now). Kept for the page; every change is one line of this program's log
                a = ev.get("available") if ev.get("available") in POWER_AVAILABLE else "unknown"
                w = _plain(ev.get("words"), 80)
                t.power_watch = {"available": a, "state": _plain(ev.get("state"), 20), "words": w}
                for f in ("text", "detail"):
                    if isinstance(ev.get(f), str) and ev[f]: t.power_watch[f] = ev[f][:400]
                _note(f"power-watch {t.mode} {_plain(ev.get('image'), 60) or '-'} {w or '-'} available={a}")
            elif k == "prep-plan": t.plan = ev.get("plan") if isinstance(ev.get("plan"), dict) else None; t.state = "plan"
            elif k == "result" and ev.get("state") == "entry-manual":
                # the automatic start did not run (nothing on the console was changed): why, then the manual start (2b)
                # its Technical Details (the step reached and what each step found) stay with the task through the manual start
                t.entry = {"reason": ev.get("reason"), "problem": ev.get("problem"), "menu": ev.get("menu") if isinstance(ev.get("menu"), dict) else None,
                           "stage": ev.get("stage") if isinstance(ev.get("stage"), str) else None, "details": _lines(ev.get("details"))}
                t.fallback = True
            elif k == "result":
                r = dict(ev)
                ok = r.get("state") in ("complete", "complete-one-copy")
                if ok and t.mode != "prepare" and t.key and r.get("console_key") != t.key:   # never this review's backup unless it is this console's
                    r = {"operation": r.get("operation"), "state": "wrong-console", "problem": T("studio.backup_task.wrong_console_result"), "console_tag": r.get("console_tag")}
                t.result = r; t.state = "done"
                if t.mode != "prepare" and not t.key and ok: t.key = r.get("console_key")   # Set Up This Console: its preparation is bound to this console
                if t.mode == "identify" and r.get("state") == "identified" and re.fullmatch(r"[0-9a-f]{64}", str(r.get("console_key") or "")):
                    t.key = r.get("console_key"); t.model = r.get("physical_model") if r.get("physical_model") in MODELS else None
                if t.mode == "setup-backup" and ok and r.get("console_key"): _bind(t, r)
            elif k == "finished":
                # the answer to Restart Console, as the engine decided it (RestartOutcome.cs): restarting only when the console program
                # confirmed it; "off" when its POWER switch is off (it turns itself off); "deferred" when it refused in its own words
                # (a task is still finishing on it, or it could not check that: nothing was restarted or interrupted); otherwise
                # "unknown". After "deferred" the worker keeps the session ("again"), so the task stays "done" and Restart Console can
                # be chosen again; nothing here asks again by itself.
                t.finish_asked = False
                t.restart = _restart(ev.get("restarting") is True, ev.get("power_off") is True or t.power_off, str(ev.get("code") or ""),
                                     ev.get("problem"), ev.get("detail"), ev.get("again") is True)
                if t.restart["again"] and not t.leaving: t.state = "done"
                else:
                    t.state = "restarted"
                    if t.restart["again"]: t.restart["again"] = False; t.send({"cmd": "quit"})   # (let go: the session ends, nothing more is asked)
            elif k == "error": t.error = str(ev.get("text") or "")
            t.cond.notify_all()
    p.wait()
    for h in (p.stdout, p.stdin):   # the worker has ended: its pipes are let go now, not when the task is forgotten
        try: h and h.close()
        except (OSError, ValueError): pass
    with _lock:
        if t.state not in Task.FINAL and t.result is None and not (t.fallback and not t.stop):
            t.state = "canceled" if t.stop else "failed"
            if t.state == "failed" and not t.error: t.error = T("studio.backup_task.worker_stopped", detail=f"exit {p.returncode}")
        _ended(t)
        t.cond.notify_all()

def _restart(restarting: bool, power_off: bool, code: str, problem=None, detail=None, again: bool = False) -> dict:
    """what the page is told about a restart that was asked for (the worker's "finished" event, or its end without one): "outcome"
    "restarting" (confirmed), "off" (the console turns itself off: its POWER switch is off), "deferred" (the console refused in its own
    words: "code" "working" or "guard") or "unknown" (nothing establishes whether it restarted). "problem" is the engine's one instruction,
    "detail" the console's own answer and status or the error, "again" whether the same session can be asked again"""
    out = {"restarting": bool(restarting), "outcome": "restarting" if restarting else "off" if power_off else "deferred" if code in ("working", "guard") else "unknown", "again": False}
    if out["outcome"] in ("deferred", "unknown"):
        out["code"] = (code or "other")[:20]; out["again"] = bool(again) and out["outcome"] == "deferred"
        if isinstance(problem, str) and problem: out["problem"] = problem[:600]
        if isinstance(detail, str) and detail: out["detail"] = detail[:600]
    return out

def _ended(t: Task):
    """(lock held) the worker has ended. A restart that was asked for and never answered is unconfirmed (or, when the worker had said
    that the console's POWER switch is off, the console turns itself off): an operation that succeeded before is never taken as a sign
    that the console restarted. A restart the console refused can no longer be asked for again in this session."""
    if t.finish_asked and t.restart is None and t.state == "done":
        t.restart = _restart(False, t.power_off, "ended", None, T("studio.backup_task.restart_ended"))
        t.state = "restarted"
    elif t.restart and t.restart.get("again"):
        t.restart["again"] = False; t.state = "restarted"
    t.finish_asked = False

def _pc_name(key) -> dict | None:
    """the console's name on this PC with what Rename Console needs (console_names.public: the person's own name, the usual one), else None"""
    try:
        import console_names
        return console_names.find(key)
    except Exception: return None

def _first_name(t, ev) -> str:
    """a first-time setup's backup has no name field: its automatic name names the console as the person named it on this PC (Rename Console),
    otherwise the engine's usual one (empty)"""
    if t.mode != "setup-backup": return ""
    n = _pc_name(ev.get("console_key"))
    return suggested_name(ev.get("physical_model"), ev.get("console_key"), n["display"]) if n and n.get("custom") and n.get("display") else ""

def identified(tid) -> dict | None:
    """Rename Console in a first-time setup: the console this task's worker identified itself (its console event: key and model), never one
    named by the page; None for another task, or before the worker identified a console"""
    with _lock:
        t = _get(tid) if isinstance(tid, str) else None
        c = dict(t.console) if t and isinstance(t.console, dict) else None
    if not c or not re.fullmatch(r"[0-9a-f]{64}", str(c.get("key") or "")) or c.get("model") not in MODELS: return None
    return c

def renamed(key: str, name: dict):
    """(Rename Console) the task's own console shown by its new name on this PC; nothing else about the task changes"""
    with _lock:
        t = _task
        if t and isinstance(t.console, dict) and t.console.get("key") == key and isinstance(name, dict):
            t.console["display"] = name.get("display"); t.console["pc_name"] = name

def _display(key) -> str | None:
    """the name this PC gives the console with exactly this key (console_names: the person's own, or its model and number), else None"""
    try:
        import console_names
        return (console_names.find(key) or {}).get("display")
    except Exception: return None

# ---- the console this app last set up (Set Up This Console's first backup), kept beside the app's other console files ----
def _binding_path() -> str: return os.path.join(data_path("console"), "setup-binding.json")

def _bind(t: Task, r: dict):
    """(lock held) a verified first backup: the console it was made of, its model, the backup and when, kept for Prepare Console. Only facts
    the engine reported; whether the backup still lets a preparation go on is decided again by the preparation's own backup prerequisite"""
    b = {"schema": "ccs-setup-binding/1", "key": r.get("console_key"), "tag": (r.get("console_key") or "")[:8], "model": (t.console or {}).get("model") or t.model,
         "backup": r.get("id"), "primary": r.get("primary"), "archive": r.get("archive"), "two_copies": r.get("two_copies") is True,
         "state": r.get("state"), "recovery_baseline": r.get("recovery_baseline") is True, "simulated": r.get("simulated") is True,
         "verified_utc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())}
    if not re.fullmatch(r"[0-9a-f]{64}", str(b["key"] or "")) or b["model"] not in MODELS: return
    try:
        f = _binding_path(); tmp = f + ".new"; os.makedirs(os.path.dirname(f), exist_ok=True)
        with open(tmp, "w", encoding="utf-8") as h: json.dump(b, h, ensure_ascii=False)
        os.replace(tmp, f)
    except OSError: pass   # the library listing (setup_backups) still finds the backup

def _binding() -> dict | None:
    try:
        with open(_binding_path(), "rb") as h: b = json.loads(h.read(1 << 16).decode("utf-8"))
    except (OSError, ValueError, UnicodeDecodeError): return None
    return b if isinstance(b, dict) and b.get("schema") == "ccs-setup-binding/1" and re.fullmatch(r"[0-9a-f]{64}", str(b.get("key") or "")) and b.get("model") in MODELS else None

def setup_backups() -> dict:
    """{"ok", "backups": [...], "last"}: the verified first backups on this PC a preparation can go on with (one per console, newest first:
    the Workbench's library, as its worker lists it), "last" the console this app last set up when its backup is among them. A simulated
    backup is listed only while the tests' simulated consoles are in use. The listing reads the library only (no console, no console lock),
    so it may run beside a task"""
    r = _ask({"cmd": "setup-backups"}, timeout=120)
    if r.get("state") != "listed": return {"ok": False, "code": "list", "error": str(r.get("problem") or T("studio.backup_task.backups_not_listed"))}
    sim = _sim() is not None; out = []
    for b in r.get("backups") or []:
        if not isinstance(b, dict) or not re.fullmatch(r"[0-9a-f]{64}", str(b.get("key") or "")) or b.get("model") not in MODELS: continue
        if (b.get("simulated") is True) != sim: continue
        out.append({k: b.get(k) for k in ("id", "key", "tag", "model", "name", "created_utc", "two_copies")})
    last = _binding(); last_key = last.get("key") if last and any(x["key"] == last.get("key") for x in out) else None
    out.sort(key=lambda x: (x["key"] != last_key,))   # the console last set up first; otherwise newest first, as listed
    return {"ok": True, "backups": out, "last": last_key}

# ---- Manage Consoles: the shared console names with each console's backups, from the Workbench engine (its worker; no console, no console
# lock, nothing scanned or verified) ----
CONSOLE_FIELDS = ("key", "tag", "model", "model_name", "short", "number", "name", "custom", "display", "usual", "first_seen", "last_seen", "last_state", "backups")

def consoles() -> dict:
    """{"ok", "consoles": [...]}: every console this PC has identified, also those not connected now (most recently seen first), each with
    when it was seen, what it last reported and its backups as the library's records say; "running": the console the running task's own
    worker identified (connected now)"""
    r = _ask({"cmd": "consoles"}, timeout=120)
    if r.get("state") != "listed": return {"ok": False, "code": "list", "error": str(r.get("problem") or T("studio.backup_task.consoles_not_listed"))}
    out = [{k: c.get(k) for k in CONSOLE_FIELDS} for c in r.get("consoles") or [] if isinstance(c, dict) and re.fullmatch(r"[0-9a-f]{64}", str(c.get("key") or ""))]
    with _lock:
        t = _task
        run = t.console.get("key") if t and t.alive() and isinstance(t.console, dict) else None
    return {"ok": True, "consoles": out, "running": run}

def console_change(op: str, key: str, name=None) -> dict:
    """Rename Console (op "rename"; empty name: the usual one) or Forget Console (op "forget") for a listed console, through the engine: only
    this PC's list changes (Forget keeps every backup, the console and every backup's admission exactly as they are)"""
    if not re.fullmatch(r"[0-9a-f]{64}", str(key or "")): return {"ok": False, "code": "check-console", "error": T("studio.console_names.not_identified")}
    req = {"cmd": "console-forget" if op == "forget" else "console-rename", "key": key}
    if op != "forget": req["name"] = str(name or "")[:400]
    r = _ask(req, timeout=60)
    if r.get("state") in ("renamed", "forgotten"):
        if r.get("state") == "renamed": renamed(key, _pc_name(key))
        return {"ok": True, "state": r.get("state")}
    return {"ok": False, "code": "refused" if r.get("state") == "refused" else "settings", "error": str(r.get("problem") or T("studio.backup_task.consoles_not_listed"))}

def _let_go(t: Task, keep: bool = False):
    """(lock held) the task's console session ends without a forced stop: an operation still running is canceled first (it stops at its
    next safe boundary). A backup task's program (it only reads) then restarts the console into its own system (the engine's finish:
    nothing is written), unless keep: the next first-time setup step goes on with the same console and uses the program still running;
    a preparation's program is only let go (quit), and a later attempt finds it still running and uses it again"""
    if not t.alive(): return
    if t.state not in Task.FINAL: t.send({"cmd": "cancel"})
    # (a restart the person already asked for is never asked for a second time here: one that is still awaited keeps its one request,
    # and one the console refused ends the session without another)
    if t.mode in ("backup", "setup-backup", "identify") and not keep and not t.finish_asked and not (t.restart and not t.restart.get("restarting")):
        t.leaving = True; t.send({"cmd": "finish"})   # the worker ends after the restart; its input stays open until then
    elif t.finish_asked: t.leaving = True   # the answer still awaited ends the session, whatever it is
    else:
        t.send({"cmd": "quit"})
        try: t.proc.stdin.close()
        except (OSError, ValueError, AttributeError): pass

def start(mode: str, key: str | None = None, model: str | None = None, one_copy: bool = False, name: str = "", sources: list | None = None, manual: bool = False) -> dict:
    """a new task (mode "backup": Back Up Console for the console this review was made for, by its key and model; "identify": which console
    is in recovery mode, for a first-time setup; "setup-backup": the first backup of a console Classic Cart Studio cannot read yet (of the
    identified console, by its key and model, when the page names it); "prepare": Prepare Console for the console that backup was made of;
    "media": the console's USB drives and SD cards, chosen on this PC, by their identity). manual: Back Up Console without its automatic
    start (the person chose the recovery-mode steps)"""
    global _task
    if mode not in ("backup", "identify", "setup-backup", "prepare", "media"): return {"ok": False, "code": "bad-mode", "error": T("studio.backup_task.check_console_first")}
    if mode == "setup-backup" and key and not re.fullmatch(r"[0-9a-f]{64}", key): return {"ok": False, "code": "check-console", "error": T("studio.backup_task.check_console_first")}
    if mode == "identify": key = model = None
    if mode == "media":
        sources = media_sources(sources)
        if not sources: return {"ok": False, "code": "bad-sources", "error": T("studio.backup_task.choose_drives")}
    if mode == "backup" and not (key and re.fullmatch(r"[0-9a-f]{64}", key)): return {"ok": False, "code": "check-console", "error": T("studio.backup_task.check_console_first")}
    if model is not None and model not in MODELS: model = None
    dest = destination()
    if mode not in ("prepare", "identify"):
        if not dest["usable"]: return {"ok": False, "code": "bad-folder", "error": T("studio.backup_task.folder_cannot_be_used"), "destination": dest}
        if not dest["archive_usable"] and not one_copy: return {"ok": False, "code": "archive", "error": T("studio.backup_task.archive_unavailable"), "destination": dest}
        one_copy = bool(one_copy) and not dest["archive_off"] and not dest["archive_usable"]   # only for a second copy that cannot be made now
    else: one_copy = False
    name = re.sub(r"[\x00-\x1f]", "", str(name or "")).strip()[:100]
    exe = _workbench()
    if not exe and not _sim(): return {"ok": False, "code": "no-workbench", "error": T("studio.backup_task.workbench_missing")}
    def setup_prev(o):   # the setup backup just made (its task is the newest), or the preparation that went on with one (Try Again after it
        # failed or was refused: the same console and backup), whose console a preparation goes on with
        if o and o.mode == "setup-backup" and (o.result or {}).get("state") in ("complete", "complete-one-copy") and o.key: return o
        return o if o and o.mode == "prepare" and o.key and o.model in MODELS else None
    def bound_model(o):   # the model of the console in that backup: a setup backup's own console, a preparation's bound model (never the
        # model of another console it was shown and refused)
        c = o.console or {}
        return c.get("model") if o.mode == "setup-backup" and c.get("key") == o.key and c.get("model") in MODELS else o.model
    listed = None
    if mode == "prepare": model = None   # (the backup's model only, never the page's)
    if mode == "prepare" and key:
        # a console named by the page: only one whose verified first backup is on this PC (setup_backups; the person chose to go on with
        # it). Its model is the backup's own, never the page's. The preparation's backup prerequisite checks that backup again, and the
        # engine refuses any other console than this one before anything is read
        if not re.fullmatch(r"[0-9a-f]{64}", key): return {"ok": False, "code": "check-console", "error": T("studio.backup_task.check_console_first")}
        with _lock: p0 = setup_prev(_task)
        if not p0 or p0.key != key:
            lst = setup_backups()
            if not lst.get("ok"): return {"ok": False, "code": "list", "error": lst.get("error")}
            listed = next((b for b in lst["backups"] if b["key"] == key), None)
            if not listed: return {"ok": False, "code": "no-backup", "error": T("studio.backup_task.no_setup_backup")}
            model = listed["model"]
    with _lock:
        old = _task
        if old and not old.closed():
            if old.state not in Task.FINAL or not old.alive(): return {"ok": False, "code": "busy", "error": T("studio.backup_task.busy")}
        if mode == "prepare":
            prev = setup_prev(old); pk = prev.key if prev else None; pm = bound_model(prev) if prev else None
            if not key: key, model = pk, pm
            elif key == pk: model = pm
            elif not listed or listed["key"] != key: key = None
            if not key: return {"ok": False, "code": "check-console", "error": T("studio.backup_task.prepare_needs_backup")}
        # first-time setup goes on with the same console: the console program of the step just finished stays running for this one (its
        # identification or verified first backup of exactly this console; for Prepare Console the engine has it start the preparation
        # program in RAM in its place). Anything else ends that session as before (a backup program restarts the console)
        ok_prev = old is not None and old.alive() and old.state == "done" and ((old.result or {}).get("state") in ("identified", "complete", "complete-one-copy"))
        # (a preparation program that identification found running serves only Prepare Console; a new backup needs the backup program)
        prog = (old.result or {}).get("program") if old else None
        keep = bool(ok_prev and key and old.key == key and ((old.mode == "identify" and (mode == "prepare" or (mode == "setup-backup" and prog != "preparation")))
                                                            or (old.mode == "setup-backup" and mode == "prepare")))
        if mode == "setup-backup" and keep and not model: model = old.model
        if old and old.alive(): _let_go(old, keep)   # its result is shown; its session ends now (a backup program restarts the console) or is kept
        t = Task(mode, key, model, one_copy, name, sources if mode == "media" else None); t.manual = bool(manual); t.resume = keep; _task = t
    if old and old.alive():
        try: old.proc.wait(15)   # a backup program's restart answers within 10 seconds
        except subprocess.TimeoutExpired: pass
    threading.Thread(target=_run, args=(t, exe), daemon=True, name="console backup").start()
    return {"ok": True, **t.public(), "destination": dest}

def current() -> dict:
    """the task this app still runs (a wizard opened again after a page reload shows it again and never starts another): its state, or none"""
    with _lock:
        t = _task
        return t.public() if t and not t.closed() else {"ok": True, "task": None}

def _get(tid: str) -> Task | None:
    t = _task
    return t if t and t.id == tid else None

def status(tid: str) -> dict:
    with _lock:
        t = _get(tid)
        return t.public() if t else {"ok": False, "code": "no-task", "error": T("studio.backup_task.no_such_task")}

def driver_setup(tid: str) -> dict:
    """the person chose Set Up USB Driver: the Workbench's own setup runs (Windows asks for permission), then the task goes on"""
    with _lock:
        t = _get(tid)
        if not t or t.state != "driver" or not t.driver or t.driver.get("state") not in ("setup", "setup-failed"): return {"ok": False, "code": "no-task", "error": T("studio.backup_task.no_such_task")}
        t.state = "driver-setup"; t.cond.notify_all(); return t.public()

def driver_again(tid: str) -> dict:
    with _lock:
        t = _get(tid)
        if not t or t.state != "driver": return {"ok": False, "code": "no-task", "error": T("studio.backup_task.no_such_task")}
        t.state = "driver-check"; t.cond.notify_all(); return t.public()

def cancel(tid: str) -> dict:
    """Cancel: before the worker starts, nothing was started; while it reads, it stops at its next safe boundary (a backup only reads the
    console); a confirmed preparation is never interrupted from here"""
    with _lock:
        t = _get(tid)
        if not t: return {"ok": False, "code": "no-task", "error": T("studio.backup_task.no_such_task")}
        if t.mode == "prepare" and t.confirmed: return {"ok": False, "code": "writing", **t.public()}
        t.stop = True
        if t.alive(): t.send({"cmd": "cancel"})
        elif t.state not in Task.FINAL: t.state = "canceled"
        t.cond.notify_all(); return t.public()

def confirm(tid: str, digest: str, nonce: str, asof=None) -> dict:
    """Prepare Console confirmed for the plan the person saw (its digest and nonce, which the engine checks again). asof: the clock of
    the task state the page last saw (CONFIRM_WINDOW, above): a confirmation without it, from a later clock than now or older than
    the window is refused ("late") and changes nothing"""
    with _lock:
        t = _get(tid); pl = (t.plan or {}) if t else {}
        if not t or t.mode != "prepare" or t.state != "plan" or not t.alive() or digest != pl.get("digest") or nonce != pl.get("nonce"):
            return {"ok": False, "code": "plan", "error": T("studio.backup_task.no_such_task")}
        if isinstance(asof, bool) or not isinstance(asof, (int, float)) or not 0 <= time.monotonic() - asof <= CONFIRM_WINDOW:
            return {"ok": False, "code": "late", "error": T("studio.backup_task.confirm_late")}
        t.confirmed = True; t.state = "running"; t.progress = None; t.send({"cmd": "prepare-confirm", "digest": digest, "nonce": nonce}); return t.public()

def safety(tid: str, go: bool) -> dict:
    """Prepare Console, when no backup shows the console as it is now: make the one safety backup the engine asked about (go), or stop"""
    with _lock:
        t = _get(tid)
        if not t or t.mode != "prepare" or t.state != "safety" or not t.alive(): return {"ok": False, "code": "no-task", "error": T("studio.backup_task.no_such_task")}
        if not go: t.stop = True
        t.state = "running"; t.progress = None; t.send({"cmd": "safety-go" if go else "safety-cancel"}); t.cond.notify_all(); return t.public()

def finish(tid: str) -> dict:
    """Restart Console: the engine asks the console program to restart the console, once per call (the person's own choice; never
    repeated by itself). The answer comes as the task's "restart" (_restart). It can be chosen again only while the session is open
    after the console refused (restart.again). A session that has already ended is not asked: the restart is then unconfirmed (the
    console turns itself off when the worker said its POWER switch is off), and the page offers its read-only check instead."""
    with _lock:
        t = _get(tid)
        if not t or t.state != "done": return {"ok": False, "code": "no-task", "error": T("studio.backup_task.no_such_task")}
        if t.finish_asked: return t.public()   # one request at a time: its answer is awaited
        if t.restart and not t.restart.get("again"): return t.public()
        if not (t.alive() and t.send({"cmd": "finish"})):
            if t.restart is None: t.restart = _restart(False, t.power_off, "not-sent", None, T("studio.backup_task.restart_not_sent")); t.state = "restarted"
            _ended(t); t.cond.notify_all(); return t.public()
        t.finish_asked = True; t.restart = None; return t.public()

def end(tid: str | None = None, quiet: bool = False) -> dict:
    """the wizard closed or moved on: the session ends (cancel before a result; then a backup program restarts the console, a preparation's
    program is let go: _let_go), never a forced stop. quiet: the person already chose Restart Console on the page, so ending asks the
    console for nothing (whether that one request arrived here or not, no other is made in its place)"""
    with _lock:
        t = _task if tid is None else _get(tid)
        if not t: return {"ok": True}
        if t.mode == "prepare" and t.confirmed and t.state not in Task.FINAL: return {"ok": True, "kept": True}   # a confirmed preparation runs to its end
        t.stop = t.stop or t.state not in Task.FINAL
        if t.alive(): _let_go(t, keep=quiet)
        elif t.state not in Task.FINAL: t.state = "canceled"
        t.cond.notify_all(); return {"ok": True}
