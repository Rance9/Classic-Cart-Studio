"""Task details for every confirmed console operation (install, update, removal, recovery) and every verification: kept on this computer
under the app's data folder (console/tasks), shown in the app and saved to a file only when the person chooses Save Task Details.

What a record holds, from the operation itself (never from a screenshot or an exit code alone):
  versions     Classic Cart Studio and its console engine
  console      the model, region and system the check read, and the short console code the app shows (a hash, never the console's own
               identifier or serial)
  confirmation when the person confirmed exactly this operation for exactly this plan and console, and the backup prerequisite's answer
  plan         its SHA-256, delivery, the collection's games with the exact game file prepared for each (bytes and SHA-256), the game content
               SHA-256, and the form Hakchi stores where that is what is sent
  review       the games as the preflight compared them with the console before the change (added, replaced, removed, unchanged, not
               compared, not sent)
  games        per game, which stage was reached: "prepared" (in the plan), "sent" (written to the console), "read back" (read from the
               console after a sync with its page cache dropped, and equal to the prepared SHA-256); a stage not reached or not checked is
               said as such, never assumed
  outcome      the engine's result, why it stopped, whether it was undone, the verification's mismatches
  connection   the connection repairs the person made through the app since the previous task ended, up to this one's end (what was
               repaired, and how it ended): the Connect step's repair before an install belongs to that install
No path on this computer, no console identifier and no game file bytes are kept."""
from __future__ import annotations
import hashlib, json, os, re, secrets, threading, time
from common import data_path

TASK_DIR = data_path("console", "tasks")
SCHEMA = "ccs-console-task/1"
MAX_TASKS = 200
LOCK = threading.Lock()
CONNECTION: list[dict] = []   # the connection repairs made through the app (most recent last; bounded), each numbered
_SEQ = {"next": 1, "taken": 0}   # the next repair's number; the last number a finished task took
NAMES = {"install": "Install on Console", "update": "Update on Console", "uninstall": "Remove from Console", "recover": "Recover an Interrupted Attempt", "verify": "Verify"}

def _now() -> str: return time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())

def note_connection(event: dict):
    """a connection repair the app made (console_connection.repair's answer, without any device identifier)"""
    keep = {k: event.get(k) for k in ("repair", "outcome", "state", "verified", "restart_required", "denied") if k in event}
    with LOCK:
        CONNECTION.append({"seq": _SEQ["next"], "at": _now(), **keep}); _SEQ["next"] += 1; del CONNECTION[:-50]

def _path(tid: str) -> str:
    if not re.fullmatch(r"[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}", tid or ""): raise ValueError("That task is not known.")
    return os.path.join(TASK_DIR, tid + ".json")

def _write(t: dict):
    os.makedirs(TASK_DIR, exist_ok=True); p = _path(t["id"])
    with open(p + ".tmp", "w", encoding="utf-8", newline="\n") as f: json.dump(t, f, indent=1, ensure_ascii=False)
    os.replace(p + ".tmp", p)
    names = sorted(n for n in os.listdir(TASK_DIR) if n.endswith(".json"))
    for n in names[:-MAX_TASKS]:
        try: os.remove(os.path.join(TASK_DIR, n))
        except OSError: pass

def _versions() -> dict:
    out = {}
    try:
        from version import VERSION; out["classic_cart_studio"] = VERSION
    except Exception: out["classic_cart_studio"] = None
    try:
        from console_engine import ENGINE_VERSION; out["console_engine"] = ENGINE_VERSION
    except Exception: out["console_engine"] = None
    return out

def _plan_games(plan: dict | None) -> list[dict]:
    out = []
    for g in (plan or {}).get("game_list") or []:
        row = {"id": g.get("id"), "title": g.get("title"), "kind": g.get("kind")}
        if g.get("kind") == "builtin": row["note"] = "the console's own built-in game: never written"
        elif g.get("unavailable"): row["not_sent"] = g["unavailable"]
        else:
            row["prepared"] = {"bytes": (g.get("rom") or {}).get("bytes"), "sha256": (g.get("rom") or {}).get("sha256"), "content_sha256": g.get("content_sha256"), "header_hex": g.get("header_hex")}
            if g.get("hakchi_copy"): row["hakchi_form"] = dict(g["hakchi_copy"])
        out.append(row)
    return out

def begin(op: str, plan: dict | None, console: dict, confirmed: bool, backup: dict | None, subject: str = "") -> str:
    """the record of an operation the dispatcher has just admitted (its confirmation used up); returns its id"""
    tid = time.strftime("%Y%m%dT%H%M%SZ", time.gmtime()) + "-" + secrets.token_hex(4)
    ident = (console or {}).get("identity") or {}
    t = {"schema": SCHEMA, "id": tid, "operation": op, "name": NAMES.get(op, op), "started": _now(), "order": time.time_ns(), "finished": None, "state": "running",
         "versions": _versions(),
         "console": {"code": hashlib.sha256(str((console or {}).get("device") or "").encode()).hexdigest()[:8] if (console or {}).get("device") else None,
                     **{k: ident.get(k) for k in ("model", "model_name", "region", "system", "hakchi")}, "simulated": bool((console or {}).get("simulated"))},
         "confirmation": {"confirmed": bool(confirmed), "at": _now() if confirmed else None, "subject_sha256": subject or None,
                          "backup": {"ok": bool((backup or {}).get("ok")), "data_only": bool((backup or {}).get("data_only"))} if backup is not None else None},
         "plan": None if not plan else {"sha256": plan.get("hash"), "delivery": plan.get("delivery"), "version": plan.get("version"), "label": plan.get("label"),
                                        "files": len(plan.get("files") or []), "bytes": plan.get("bytes")},
         "games": _plan_games(plan), "review": None, "outcome": None, "connection": []}
    with LOCK: _write(t)
    return tid

def _stage_games(t: dict, res: dict, plan: dict | None):
    """per game: the furthest stage the result establishes (and only that)"""
    k = res.get("result") or ("verified" if res.get("verified") is True else "not verified" if "verified" in res else "")
    delivery = (plan or {}).get("delivery"); review = {r.get("id"): r for r in (res.get("game_changes") or (res.get("preflight") or {}).get("game_changes") or {}).get("rows") or []}
    for g in t["games"]:
        if g.get("kind") == "builtin" or g.get("not_sent"): continue
        rv = review.get(g["id"]) or {}
        if t["operation"] == "verify":
            g["delivered"] = {"stage": "read back" if res.get("verified") is True else "not verified",
                              "note": "every file of the plan read from the console and equal to its SHA-256" if res.get("verified") is True else
                                      ("these files differ or are missing: " + ", ".join(res.get("mismatches") or [])) if res.get("mismatches") else (res.get("why") or "the console does not have this plan's copy")}
            continue
        if k == "no-change": g["delivered"] = {"stage": "already there", "note": "nothing was sent: the console already had this plan's copy, checked by its record and every file's SHA-256"}
        elif k in ("installed", "cleanup-stopped", "incomplete") and res.get("verified") is True:
            if delivery == "games" and g.get("hakchi_form"):
                g["delivered"] = {"stage": "sent", "sha256": g["hakchi_form"]["sha256"], "bytes": g["hakchi_form"]["bytes"],
                                  "note": "sent in the form Hakchi stores, its SHA-256 checked where it was written; the console program put it in the game's Hakchi entry, which is not read back file by file"
                                          + ("" if (res.get("hakchi") or {}).get("ok") else "; the Hakchi games were not all added")}
            else:
                g["delivered"] = {"stage": "read back", "sha256": (g.get("prepared") or {}).get("sha256"), "bytes": (g.get("prepared") or {}).get("bytes"),
                                  "note": "read from the console after a sync with its page cache dropped, equal to the prepared SHA-256" + (" (unchanged on the console)" if rv.get("state") == "unchanged" else "")}
        elif k in ("stopped", "cancelled"):
            g["delivered"] = {"stage": "not delivered", "note": ("the change was undone and read back" if (res.get("rolled_back") or {}).get("ok") else "the change stopped; see the outcome") }
        else: g["delivered"] = {"stage": "not delivered", "note": res.get("why") or k or "the operation did not finish"}

def finish(tid: str, ev: dict | None, plan: dict | None = None):
    """the operation's end, from its final event (an error event or the engine's result)"""
    with LOCK:
        try: t = json.load(open(_path(tid), encoding="utf-8"))
        except (OSError, ValueError): return
        t["finished"] = _now()
        if (ev or {}).get("event") != "result":
            t["state"] = "failed"; t["outcome"] = {"ok": False, "error": str((ev or {}).get("text") or (ev or {}).get("code") or "the operation ended without a result")[:500]}
            for g in t["games"]:
                if g.get("prepared"): g["delivered"] = {"stage": "unknown", "note": "the operation ended without a result: check the console again"}
        else:
            res = ev.get("result") or {}
            t["state"] = "done"
            keep = ("ok", "result", "verified", "at", "why", "next", "changed", "switched", "written_bytes", "warnings", "mismatches", "start_text", "record_closed")
            t["outcome"] = {k: res.get(k) for k in keep if k in res}
            if isinstance(res.get("rolled_back"), dict): t["outcome"]["rolled_back"] = {"ok": res["rolled_back"].get("ok")}
            if isinstance(res.get("cleanup"), dict): t["outcome"]["cleanup"] = {k: res["cleanup"].get(k) for k in ("stopped", "at", "why", "uncertain")}
            if isinstance(res.get("hakchi"), dict): t["outcome"]["hakchi"] = {k: res["hakchi"].get(k) for k in ("action", "ok", "published", "text", "why")}
            gc = res.get("game_changes") or (res.get("preflight") or {}).get("game_changes")
            if gc: t["review"] = {"source": gc.get("source"), "count": gc.get("count"), "rows": [{k: r.get(k) for k in ("id", "title", "kind", "state", "change", "why", "from", "to")} for r in gc.get("rows") or []]}
            _stage_games(t, res, plan)
        t["connection"] = [{k: v for k, v in e.items() if k != "seq"} for e in CONNECTION if e["seq"] > _SEQ["taken"]]
        if CONNECTION: _SEQ["taken"] = max(_SEQ["taken"], CONNECTION[-1]["seq"])
        _write(t)

def get(tid: str) -> dict:
    return json.load(open(_path(tid), encoding="utf-8"))

def listing() -> list[dict]:
    if not os.path.isdir(TASK_DIR): return []
    out = []
    for n in os.listdir(TASK_DIR):
        if not n.endswith(".json"): continue
        try:
            with open(os.path.join(TASK_DIR, n), encoding="utf-8") as f: t = json.load(f)
        except (OSError, ValueError): continue
        out.append(({k: t.get(k) for k in ("id", "operation", "name", "started", "finished", "state")} | {"result": (t.get("outcome") or {}).get("result"), "verified": (t.get("outcome") or {}).get("verified"),
                    "simulated": (t.get("console") or {}).get("simulated")}, (str(t.get("started") or ""), t.get("order") if isinstance(t.get("order"), int) else 0, n)))
    return [x for x, _k in sorted(out, key=lambda o: o[1], reverse=True)]   # newest first; tasks started in the same second by their start order

def text(t: dict) -> str:
    """the same record in plain lines (the saved file carries both)"""
    L = [f"{t['name']} · started {t['started']} · finished {t.get('finished') or 'not yet'}",
         f"Classic Cart Studio {t['versions'].get('classic_cart_studio')} · console engine {t['versions'].get('console_engine')}",
         f"Console: {t['console'].get('model_name') or t['console'].get('model') or 'unknown'} ({t['console'].get('region') or '?'}), console code {t['console'].get('code') or '?'}" + (" · SIMULATED" if t["console"].get("simulated") else ""),
         f"Confirmed: {'yes, at ' + str(t['confirmation']['at']) if t['confirmation']['confirmed'] else 'not a change (no confirmation needed)'}"]
    if t.get("plan"): L.append(f"Plan {str(t['plan']['sha256'])[:16]} · {t['plan']['delivery']} · {t['plan']['files']} files, {t['plan']['bytes']} bytes")
    o = t.get("outcome") or {}
    L.append("Outcome: " + (str(o.get("result") or o.get("error") or "running") + ("" if o.get("verified") is None else f" · verified: {'yes' if o.get('verified') else 'no'}") + (f" · {o.get('why')}" if o.get("why") else "")))
    for g in t.get("games") or []:
        if g.get("kind") == "builtin": L.append(f"  {g['title']}: built-in game (never written)"); continue
        if g.get("not_sent"): L.append(f"  {g['title']}: not sent ({g['not_sent']})"); continue
        p = g.get("prepared") or {}; d = g.get("delivered") or {}
        L.append(f"  {g['title']}: prepared {p.get('bytes')} bytes SHA-256 {p.get('sha256')} · {d.get('stage') or 'not reached'}" + (f" ({d.get('note')})" if d.get("note") else ""))
    for e in t.get("connection") or []: L.append(f"  Connection repair at {e['at']}: {e.get('repair')} → {e.get('outcome') or e.get('state')}")
    return "\n".join(L) + "\n"

def export(tid: str, out_path: str) -> dict:
    """Save Task Details: the record and its plain lines, to the file the person chose"""
    t = get(tid); doc = dict(t, summary=text(t).splitlines())
    tmp = out_path + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f: json.dump(doc, f, indent=1, ensure_ascii=False)
    os.replace(tmp, out_path); return {"saved": os.path.basename(out_path), "bytes": os.path.getsize(out_path)}
