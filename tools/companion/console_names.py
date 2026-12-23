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
  first_seen, last_seen, updated_utc, last_state   when this PC first and last identified it, when the entry last changed, and what it
           reported then (Manage Consoles shows it as last known, never as a current reading)
A console taken off the list (Forget Console, in either program) leaves a note in console_names_forgotten (its key, model, number and when):
its number is never given again, and the Workbench's saves keep it off the list (ConsoleNameBook.Merge); a later identification adds it
again with a new number.
Every entry this module does not change is kept, and so is every other setting; the file is never written from a copy that could not be read.
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import datetime, re, threading, unicodedata
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
import backup_task

MAX_NAME = 40   # = ConsoleNameBook.MaxName (UTF-16 code units, as the Workbench counts them)
SEEN_EVERY = 600   # seconds: a console checked again sooner (with the same state) does not rewrite the settings just for its time
STAMP_RE = re.compile(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z")

def _now() -> str:
    """a time as the Workbench writes it (Record.Now: UTC, milliseconds)"""
    return datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%f")[:-3] + "Z"

def _stamp(v) -> str | None: return v if isinstance(v, str) and STAMP_RE.fullmatch(v) else None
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
        x = {k2: v for k2, v in e.items() if k2 not in ("key", "model", "number", "name", "first_seen", "last_seen", "updated_utc", "last_state")}   # a newer version's fields, kept
        x.update({"key": k, "model": m, "number": n, "name": nm if nm and problem(nm) is None else None, "first_seen": _stamp(e.get("first_seen")),
                  "last_seen": _stamp(e.get("last_seen")), "updated_utc": _stamp(e.get("updated_utc")), "last_state": e.get("last_state") if isinstance(e.get("last_state"), dict) else None})
        out.append(x); seen.add(k)
    return out

def _forgotten(d: dict) -> list:
    """the consoles taken off the list (= ConsoleNameBook.FromJson's forgotten notes)"""
    out, seen = [], set()
    for e in d.get("console_names_forgotten") or [] if isinstance(d.get("console_names_forgotten"), list) else []:
        if not isinstance(e, dict): continue
        k, n, m = e.get("key"), e.get("number"), e.get("model")
        if not is_key(k) or k in seen or type(n) is not int or not 1 <= n <= 100000 or not isinstance(m, str) or not m or len(m) > 64: continue
        out.append({"key": k, "model": m, "number": n, "at": _stamp(e.get("forgotten_utc")) or ""}); seen.add(k)
    return out

def _next_number(d: dict, es: list, model: str) -> int:
    """one more than the highest number any console of this model has had on this PC, forgotten ones included (never given again)"""
    return 1 + max([x["number"] for x in es if x["model"] == model] + [x["number"] for x in _forgotten(d) if x["model"] == model] or [0])

def _new(d: dict, es: list, key: str, model: str | None) -> dict:
    now = _now(); m = model or "unknown"
    return {"key": key, "model": m, "number": _next_number(d, es, m), "name": None, "first_seen": now, "last_seen": now, "updated_utc": now, "last_state": None}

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
        for f in ("first_seen", "last_seen", "updated_utc", "last_state"):
            if e.get(f) is not None: j[f] = e[f]
        j.update({k: v for k, v in e.items() if k not in j and k not in ("name", "first_seen", "last_seen", "updated_utc", "last_state")})
        lst.append(j)
    d["console_names"] = lst
    backup_task._write_settings(d)

def _same_state(a, b) -> bool:
    strip = lambda x: {k: v for k, v in (x or {}).items() if k != "at"}
    return strip(a) == strip(b)

def _age(stamp) -> float:
    try: return (datetime.datetime.now(datetime.timezone.utc) - datetime.datetime.strptime(stamp, "%Y-%m-%dT%H:%M:%S.%fZ").replace(tzinfo=datetime.timezone.utc)).total_seconds()
    except (TypeError, ValueError): return float("inf")

def note(key: str, model: str | None, state: dict | None = None) -> dict | None:
    """the console with this key (a genuine identification: Studio read it), given its number the first time it is seen, with when it was
    seen and what it reported (state: kept as its last known state); then saved with every other setting kept. A console that was forgotten
    comes back as a new entry with a new number. None when the key is not one, or the settings cannot be read now (the console is then shown
    by its model's name only; nothing is written)"""
    if not is_key(key): return None
    with _lock:
        d, ok = _read()
        if not ok: return None
        es = _entries(d); now = _now()
        st = {**state, "at": now} if isinstance(state, dict) and state else None
        e = next((x for x in es if x["key"] == key), None)
        if e is not None:
            if _age(e.get("last_seen")) < SEEN_EVERY and (st is None or _same_state(st, e.get("last_state"))): return public(e)   # nothing new: nothing is written
            e["last_seen"] = e["updated_utc"] = now; e["first_seen"] = e.get("first_seen") or now
            if st: e["last_state"] = st
        else:
            e = _new(d, es, key, model); e["last_state"] = st; es.append(e); e["_new"] = True
        added = e.pop("_new", False)
        try: _write(d, es)
        except OSError: return None if added else public(e)   # a new console's number is given only once it is saved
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
        if e is None: e = _new(d, es, key, model); es.append(e)
        e["name"] = c or None; e["updated_utc"] = _now()
        try: _write(d, es)
        except OSError as ex: return {"ok": False, "code": "settings", "error": T("studio.backup_task.settings_not_saved", error=str(ex))}
        return {"ok": True, "name": public(e)}
