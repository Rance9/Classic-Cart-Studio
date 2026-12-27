"""The backup prerequisite for Classic Cart Studio's console maintenance writes: before the backend starts an installation, update,
repair, removal or recovery on a console, the console must have a verified backup. This module asks the shipped console worker
(ccs-console-worker.exe --admit-backup), which runs the SAME validation as Console Backup & Restore (tools/console-backup/CcsBackup,
Engine/Admission.cs): the console's backups are verified from scratch, the oldest complete recovery baseline (with the original Nintendo
kernel) is required, and an operation that can remove what was made since needs a backup newer than the console's last change. The answer
is a single-use admission for exactly this console, operation and subject, which the run's own worker checks again before its first write.
Sending saves (save-sync) is its own operation: its subject is the digest of the exact reviewed set of saves (save_set_digest), and it also
needs this computer's copy of every save it can replace, read again from scratch here and by the run's worker; it admits nothing else. An
installation or update that also sends saves carries the same set in its own ticket, beside the plan it admits.
Nothing here can grant an admission by itself: no setting, environment variable, request field or fallback. Copyright (C) 2026 Rance9,
GPL-3.0-or-later."""
from __future__ import annotations
import hashlib, json, os, re, subprocess, tempfile
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)

OPERATIONS = ("prepare", "install", "update", "repair", "uninstall", "uninstall-data", "recover", "save-sync")
SAVE_KEY = re.compile(r"^[0-9a-f]{64}$")
SENDS_SAVES = ("save-sync", "install", "update")   # the operations whose ticket can carry a reviewed set of saves to send

def save_set_digest(items) -> str:
    """the subject of a save-sync admission: one line per save folder, sorted by its name, "KEY EXPECT NEW NEWSIZE" (EXPECT "absent" when
    no file is expected there), SHA-256 of the lines in UTF-8 (the same as CcsBackup Engine/Admission.cs SaveSet.Digest)"""
    rows = sorted(items, key=lambda i: i["key"])
    text = "".join(f"{i['key']} {i.get('expect') or 'absent'} {i['new']} {int(i['new_size'])}\n" for i in rows)
    return hashlib.sha256(text.encode("utf-8")).hexdigest()

def save_set_ok(items) -> bool:
    """the set as the worker accepts it: each save folder once, its new bytes named and sized, and for a file it replaces the copy on this
    computer (a full path, the same SHA-256 and size)"""
    if not isinstance(items, list) or not 0 < len(items) <= 500: return False
    seen = set()
    for i in items:
        if not isinstance(i, dict) or not SAVE_KEY.match(str(i.get("key") or "")) or i["key"] in seen or not SAVE_KEY.match(str(i.get("new") or "")): return False
        seen.add(i["key"]); n = i.get("new_size")
        if type(n) is not int or not 0 < n <= 1 << 20: return False
        e, k = i.get("expect"), i.get("kept")
        if e is None:
            if k is not None: return False
            continue
        es = i.get("expect_size")
        if not SAVE_KEY.match(str(e)) or type(es) is not int or not 0 <= es <= 1 << 20 or not isinstance(k, dict) or k.get("sha256") != e or k.get("size") != es: return False
        if not isinstance(k.get("path"), str) or not os.path.isabs(k["path"]): return False
    return True

def operation_for(op: str, body: dict | None = None) -> str:
    """the admission's operation for a dispatcher operation (a removal that also deletes the console's Classic Cart Studio data is its own kind)"""
    if op == "uninstall" and (body or {}).get("keep_data") is False: return "uninstall-data"
    if op == "saves": return "save-sync"   # Send Selected Saves
    return op

def admit(hwid: str, operation: str, subject: str, exe: str | None = None, settings: str | None = None, timeout: int = 1800, saves: list | None = None) -> dict:
    """{"ok": True, "ticket": …, "baseline": …, "current": …} or {"ok": False, "code": …, "text": …}; never raises for a refusal. saves: the
    exact reviewed set of saves to send: required for save-sync (subject must be its digest), allowed for an installation or update that also
    sends them (one ticket binds the plan and that set); no other operation takes one"""
    if operation not in OPERATIONS: return {"ok": False, "code": "bad-operation", "text": T("studio.backup_admission.unknown_maintenance_operation")}
    if (operation == "save-sync" and saves is None) or (saves is not None and (operation not in SENDS_SAVES or not save_set_ok(saves) or (operation == "save-sync" and save_set_digest(saves) != subject))):
        return {"ok": False, "code": "backup-required", "text": T("studio.backup_admission.review_saves_again")}
    if not re.fullmatch(r"[0-9a-fA-F ]{8,64}", str(hwid or "")): return {"ok": False, "code": "no-console", "text": T("studio.backup_admission.check_console_first")}
    if exe is None:
        from console_engine.worker_console import worker_exe
        exe = worker_exe()
    if not exe: return {"ok": False, "code": "backup-required", "text": T("studio.backup_admission.backup_check_not_available_installation_so")}
    args = [exe, "--admit-backup", "--hwid", str(hwid), "--operation", operation, "--subject", str(subject or "")] + (["--settings", settings] if settings else [])
    sf = None
    try:
        if saves is not None:   # the set goes to the worker as a file of its own (it names this computer's copies of the saves it can replace)
            fd, sf = tempfile.mkstemp(prefix="ccs-save-set-", suffix=".json")
            with os.fdopen(fd, "w", encoding="utf-8") as f: json.dump({"saves": saves}, f)
            args += ["--saves", sf]
        p = subprocess.run(args, capture_output=True, timeout=timeout, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    except (OSError, subprocess.TimeoutExpired) as e: return {"ok": False, "code": "backup-required", "text": T("studio.backup_admission.backup_check_could_not_run_nothing", error_type=type(e).__name__)}
    finally:
        if sf:
            try: os.remove(sf)
            except OSError: pass
    try: r = json.loads(p.stdout.decode("utf-8"))
    except (ValueError, UnicodeDecodeError): return {"ok": False, "code": "backup-required", "text": T("studio.backup_admission.backup_check_gave_no_answer_nothing")}
    if p.returncode != 0 or r.get("ok") is not True or not re.fullmatch(r"[0-9a-f]{32}", str(r.get("ticket") or "")):
        return {"ok": False, "code": str(r.get("code") or "backup-required"), "text": str(r.get("text") or T("studio.backup_admission.back_up_console_first"))}
    return {"ok": True, "ticket": r["ticket"], "baseline": r.get("baseline"), "current": r.get("current"), "baseline_utc": r.get("baseline_utc"), "current_utc": r.get("current_utc"), "text": r.get("text"),
            "data_only": r.get("data_only") is True}
