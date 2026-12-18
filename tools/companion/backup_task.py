"""Back Up Console from Install on Console (Classic Cart Studio for Windows). The installed CCS Console Workbench does the backup with its own
engine, identity checks, archive format and verification: Studio opens it on its own Back Up Console page for the one console the review
was made for (by the key of that console's hardware ID, which the Workbench compares with the console it identifies; another console is
refused before anything is read), and the Workbench writes what happened to a small result file in Studio's data folder
(console\\backup-task\\<task>.json). Nothing here reads or writes a console or a backup. Whether a backup lets a change proceed is decided
afterwards, from scratch, by the installation's own backup prerequisite (backup_admission), never by this result.
  destination(scope)  where new backups go, from the Workbench's own settings file (read only), and whether each folder can be used now.
                      A folder saved there that is not there now is "saved-missing": never made again without the person's own choice
  choose(path, scope) the folder the person chose in the app's own folder dialog, checked; kept only for that wizard's task (scope), and only
                      while the Workbench's settings stay as they were (the Workbench saves it in its own settings when the task opens)
  end_scope(scope)    the wizard closed: its chosen folder is let go
  start(hwid, model, scope)  opens the Workbench's backup task: {"ok", "task", "console_tag"} or {"ok": False, "code", "error"}
  status(task)        what the result file says: "starting" (no answer yet), "open" (the window shows Back Up Console), "complete" or
                      "complete-one-copy" (saved and checked), "canceled", "failed", "refused", "busy" (the Workbench was busy with another
                      task), "wrong-console", or "closed" (the window went without a result)
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import hashlib, json, os, re, secrets, subprocess, threading, time
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
from common import data_path

SCHEMA = "ccs-workbench-task/1"
STATES = ("open", "complete", "complete-one-copy", "canceled", "failed", "refused", "busy", "wrong-console", "closed")
FINAL = ("complete", "complete-one-copy", "canceled", "failed", "refused", "busy", "wrong-console", "closed")
START_GRACE = 20   # seconds a newly opened Workbench may take to show its page before a missing window counts as closed
_lock = threading.Lock(); _tasks: dict = {}
CHOSEN: dict = {}   # {"scope", "folder", "settings"}: the folder one wizard chose, for its own task only

def task_dir() -> str: return os.path.join(data_path("console"), "backup-task")

def console_key(hwid) -> str:
    """the key the Workbench gives a console (ConsoleNameBook.KeyOf): SHA-256 of its hardware ID without spaces, in lowercase hex"""
    n = str(hwid or "").replace(" ", "").lower()
    return hashlib.sha256(n.encode("ascii", "replace")).hexdigest() if n else ""

# ---- where new backups go (the Workbench's settings; Library/Records.cs Settings.Load) ----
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

def _settings():
    """the Workbench's settings as saved (read only) and a short fingerprint of the file (it changes whenever the Workbench saves them)"""
    try:
        with open(settings_path(), "rb") as f: raw = f.read(1 << 20)
    except OSError: return {}, "absent"
    try: d = json.loads(raw.decode("utf-8-sig"))
    except ValueError: d = {}
    return (d if isinstance(d, dict) else {}), hashlib.sha256(raw).hexdigest()[:16]

def _saved(st: str) -> str:
    """a folder saved in the Workbench's settings that is not there now is never "new": the person chooses it (or another) again"""
    return "saved-missing" if st == "new" else st

def _chosen(scope: str, sig: str):
    """the folder this wizard chose, while its task may still use it: the same wizard (scope), the Workbench's settings unchanged since"""
    c = CHOSEN
    if not c or not scope or c.get("scope") != scope: return None
    if c.get("settings") != sig: CHOSEN.clear(); return None   # a later saved preference wins (the task's own opening saves the choice)
    return c.get("folder")

def destination(scope: str = "") -> dict:
    """{"primary", "primary_state", "primary_from", "archive", "archive_state", "archive_from", "usable", "chosen"}: the folders the Workbench
    saves new backups to (its settings, or its defaults: Documents\\CCS Console Backups and its Second Copy folder), or the folder this
    wizard chose for its task. A state is ready, new (a default folder made when the backup is saved), saved-missing (saved in the
    Workbench's settings but not there now), missing (its drive or share is not there now) or invalid"""
    d, sig = _settings()
    default = os.path.join(_documents(), "CCS Console Backups")
    p = d.get("primary_folder") if _rooted(d.get("primary_folder")) else None
    chosen = _chosen(scope, sig)
    if chosen: primary, pfrom, ps = chosen, "chosen", place(chosen)
    elif p: primary, pfrom, ps = p, "saved", _saved(place(p))
    else: primary, pfrom, ps = default, "default", place(default)
    # as the Workbench reads its settings (Records.cs Settings.Load): without an archive_folder entry its second copy goes to the default
    # folder's Second Copy, wherever the primary folder is; an empty entry means no additional copy
    if "archive_folder" in d:
        a = d.get("archive_folder") if _rooted(d.get("archive_folder")) else None; afrom = "saved"; ast = _saved(place(a)) if a else None
    else: a = os.path.join(default, "Second Copy"); afrom = "default"; ast = place(a)
    return {"primary": primary, "primary_state": ps, "primary_from": pfrom, "archive": a, "archive_state": ast, "archive_from": afrom if a else None,
            "usable": ps in ("ready", "new"), "chosen": bool(chosen)}

def choose(path, scope="") -> dict:
    """the folder chosen in the app's own folder dialog: kept for this wizard's backup task when it can be used"""
    scope = str(scope or "")
    if not scope: return {"ok": False, "code": "bad-folder", "error": T("studio.backup_task.folder_cannot_be_used")}
    st = place(path)
    if st not in ("ready", "new"): return {"ok": False, "code": "bad-folder", "error": T("studio.backup_task.folder_cannot_be_used")}
    CHOSEN.clear(); CHOSEN.update({"scope": scope, "folder": os.path.abspath(path), "settings": _settings()[1]})
    return {"ok": True, "destination": destination(scope)}

def end_scope(scope) -> dict:
    """the wizard that chose a folder closed (or was let go): its choice goes with it"""
    if scope and CHOSEN.get("scope") == str(scope): CHOSEN.clear()
    return {"ok": True}

# ---- the task ----
def _workbench():
    """the installed Workbench and the launch context Studio gives it (CCS_WORKBENCH_EXE, CCS_WORKBENCH_ARGS: one argument per line), as the
    Windows app's host passes them to this helper"""
    exe = os.environ.get("CCS_WORKBENCH_EXE") or ""; args = [a for a in (os.environ.get("CCS_WORKBENCH_ARGS") or "").split("\n") if a]
    return (exe if exe and os.path.isfile(exe) else None), args

def _launch(args: list, cwd: str):
    """the Workbench as a program of its own: not waited for, never ended by Studio"""
    flags = getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0) | getattr(subprocess, "CREATE_BREAKAWAY_FROM_JOB", 0)
    try: subprocess.Popen(args, cwd=cwd, close_fds=True, creationflags=flags)
    except OSError: subprocess.Popen(args, cwd=cwd, close_fds=True, creationflags=getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0))

def _running() -> bool:
    try:
        import app_update
        return app_update.workbench_running()
    except Exception: return False

LAUNCH = _launch; RUNNING = _running   # a test replaces both (route_test_backend.py)

def _tidy(d: str):
    """this helper's own earlier result files (a task id's name) older than a day"""
    try:
        for n in os.listdir(d):
            f = os.path.join(d, n)
            if re.fullmatch(r"[0-9a-f]{16}\.json", n) and time.time() - os.path.getmtime(f) > 86400: os.remove(f)
    except OSError: pass

_MODEL = re.compile(r"^[a-z0-9][a-z0-9-]{0,39}$")

def start(hwid, model=None, scope="") -> dict:
    """the Workbench's Back Up Console for the console the review was made for: its key, and its model as the console said it (the Workbench
    shows that console family's steps; it still identifies the console itself)"""
    key = console_key(hwid)
    if not key: return {"ok": False, "code": "check-console", "error": T("studio.backup_task.check_console_first")}
    scope = str(scope or ""); dest = destination(scope)
    if not dest["usable"]: return {"ok": False, "code": "bad-folder", "error": T("studio.backup_task.folder_cannot_be_used"), "destination": dest}
    exe, base = _workbench()
    if not exe and LAUNCH is _launch: return {"ok": False, "code": "no-workbench", "error": T("studio.backup_task.workbench_missing")}
    d = task_dir(); os.makedirs(d, exist_ok=True); _tidy(d)
    tid = secrets.token_hex(8); f = os.path.join(d, tid + ".json")
    args = [exe or "CCS-Console-Workbench.exe", *base, "--task", "backup", "--task-console", key, "--task-result", f]
    if isinstance(model, str) and _MODEL.match(model): args += ["--task-model", model]
    if dest["chosen"]: args += ["--task-folder", dest["primary"]]
    try: LAUNCH(args, os.path.dirname(exe) if exe else d)
    except OSError as e: return {"ok": False, "code": "workbench-start", "error": T("studio.backup_task.workbench_could_not_open", error=str(e))}
    with _lock: _tasks[tid] = {"key": key, "file": f, "at": time.time(), "scope": scope}
    return {"ok": True, "task": tid, "console_tag": key[:8], "destination": dest}

def status(tid) -> dict:
    tid = str(tid or "")
    with _lock: t = _tasks.get(tid)
    if not t: return {"ok": False, "code": "no-task", "error": T("studio.backup_task.no_such_task")}
    r = None
    try:
        with open(t["file"], encoding="utf-8") as f: r = json.load(f)
    except (OSError, ValueError): r = None
    if not (isinstance(r, dict) and r.get("schema") == SCHEMA and r.get("state") in STATES and r.get("console_key") == t["key"]): r = None
    st = r["state"] if r else "starting"
    if st in ("starting", "open") and time.time() - t["at"] > START_GRACE and not RUNNING(): st = "closed"   # the window went without a result
    if st in ("complete", "complete-one-copy"): end_scope(t.get("scope"))   # done: the next task starts from the Workbench's own settings
    out = {"ok": True, "task": tid, "state": st, "final": st in FINAL, "console_tag": t["key"][:8]}
    for k in ("problem", "primary", "archive", "two_copies", "same_disk", "seen_tag", "copy_problem"):
        if r and r.get(k) is not None: out[k] = r[k]
    return out
