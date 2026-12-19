"""Friendly console names in Classic Cart Studio, shared with CCS Console Workbench: the same list in the same settings file (its
console_names; CcsBackup Library/ConsoleNames.cs, ConsoleNameBook). What both programs call each console they have identified: "NES Classic
(1)", or a name the person gave it ("Living Room", shown with its kind: "Living Room (NES Classic)"). A name is only a label on this PC: it
never identifies a console, never takes part in a backup's admission, a review, a confirmation or any other decision, never renames a backup
file and is never written to a console.
  key      the console's complete hardware ID in its one normalized form, as its full SHA-256 in lowercase hex (backup_task.console_key =
           ConsoleNameBook.KeyOf). The ID itself is not written to the settings file
  number   given once, when a console of that model is first identified: one more than the highest number any console of the same model has
           had; never given again and never changed
  name     the person's own (Rename Console); none means the model's short name and number
Every entry this module does not change is kept, and so is every other setting; the file is never written from a copy that could not be read.
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import re, threading, unicodedata
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
import backup_task

MAX_NAME = 40   # = ConsoleNameBook.MaxName (UTF-16 code units, as the Workbench counts them)
_lock = threading.Lock()

def is_key(k) -> bool: return isinstance(k, str) and re.fullmatch(r"[0-9a-f]{64}", k) is not None

def short(model) -> str:
    """the model's short name ("NES Classic"), as the Workbench's ConsoleModels name it"""
    return backup_task.SHORT.get(model or "") or T("studio.console_names.console")

def _units(s: str) -> int: return len(s.encode("utf-16-le", "surrogatepass")) // 2

def clean(name) -> str:
    """a typed name in its kept form (= ConsoleNameBook.CleanName): halves of character pairs and control characters removed, runs of spaces
    made one, trimmed, in Unicode's composed form"""
    s = "".join(ch for ch in str(name or "") if not 0xD800 <= ord(ch) <= 0xDFFF)
    out, space = [], False
    for ch in unicodedata.normalize("NFC", s):
        if unicodedata.category(ch) == "Cc": continue   # char.IsControl first: a tab or a line break is removed, as there
        if ch.isspace(): space = bool(out); continue
        if space: out.append(" "); space = False
        out.append(ch)
    return "".join(out)

def problem(cleaned: str) -> str | None:
    """why a (cleaned) name cannot be kept (= ConsoleNameBook.NameProblem), or None"""
    if _units(cleaned) > MAX_NAME: return T("studio.console_names.too_long", max=str(MAX_NAME))
    return None

def _read():
    """the settings as saved (backup_task.settings_read): never written from a copy that could not be read"""
    return backup_task.settings_read()

def _entries(d: dict) -> list:
    """the settings' console_names as the Workbench reads them (= ConsoleNameBook.FromJson): entries that are not well formed are left out;
    a key listed twice keeps its first entry"""
    out, seen = [], set()
    for e in d.get("console_names") or [] if isinstance(d.get("console_names"), list) else []:
        if not isinstance(e, dict): continue
        k, n, m = e.get("key"), e.get("number"), e.get("model")
        if not is_key(k) or k in seen or type(n) is not int or not 1 <= n <= 100000 or not isinstance(m, str) or not m or len(m) > 64: continue
        nm = clean(e.get("name")) if isinstance(e.get("name"), str) else ""
        out.append({"key": k, "model": m, "number": n, "name": nm if nm and problem(nm) is None else None}); seen.add(k)
    return out

def public(e: dict | None) -> dict | None:
    """what the page shows: the name (display), whether it is the person's own, the model's short name and its number"""
    if not e: return None
    s = short(e["model"])
    own = bool(e.get("name"))
    return {"display": f"{e['name']} ({s})" if own else f"{s} ({e['number']})", "name": e.get("name") or "", "custom": own, "short": s, "number": e["number"],
            "usual": f"{s} ({e['number']})"}

def _write(d: dict, entries: list):
    d.setdefault("schema", "ccs-console-backup-settings/1")
    lst = []
    for e in entries:
        j = {"key": e["key"], "model": e["model"], "number": e["number"]}
        if e.get("name"): j["name"] = e["name"]
        lst.append(j)
    d["console_names"] = lst
    backup_task._write_settings(d)

def note(key: str, model: str | None) -> dict | None:
    """the console with this key, given its number the first time it is seen (then saved with every other setting kept). None when the key is
    not one, or the settings cannot be read now (the console is then shown by its model's name only; nothing is written)"""
    if not is_key(key): return None
    with _lock:
        d, ok = _read()
        if not ok: return None
        es = _entries(d)
        for e in es:
            if e["key"] == key: return public(e)
        m = model or "unknown"
        e = {"key": key, "model": m, "number": 1 + max([x["number"] for x in es if x["model"] == m] or [0]), "name": None}
        try: _write(d, es + [e])
        except OSError: return None
        return public(e)

def find(key: str) -> dict | None:
    if not is_key(key): return None
    d, ok = _read()
    if not ok: return None
    return public(next((e for e in _entries(d) if e["key"] == key), None))

def rename(key: str, model: str | None, name) -> dict:
    """Rename Console: the person's name for this console (empty: back to the model's name and number). Only a label: nothing about the
    console, its backups or how either program recognizes it changes"""
    if not is_key(key): return {"ok": False, "code": "check-console", "error": T("studio.console_names.not_identified")}
    c = clean(name)
    why = problem(c) if c else None
    if why: return {"ok": False, "code": "bad-name", "error": why}
    with _lock:
        d, ok = _read()
        if not ok: return {"ok": False, "code": "settings", "error": T("studio.console_names.settings_unreadable")}
        es = _entries(d); e = next((x for x in es if x["key"] == key), None)
        if e is not None and (e.get("name") or "") == c: return {"ok": True, "name": public(e)}   # nothing changes: nothing is written
        if e is None:
            m = model or "unknown"
            e = {"key": key, "model": m, "number": 1 + max([x["number"] for x in es if x["model"] == m] or [0]), "name": None}; es.append(e)
        e["name"] = c or None
        try: _write(d, es)
        except OSError as ex: return {"ok": False, "code": "settings", "error": T("studio.backup_task.settings_not_saved", error=str(ex))}
        return {"ok": True, "name": public(e)}
