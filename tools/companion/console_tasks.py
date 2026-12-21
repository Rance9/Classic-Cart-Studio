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
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
from common import data_path

TASK_DIR = data_path("console", "tasks")
SCHEMA = "ccs-console-task/1"
MAX_TASKS = 200
LOCK = threading.Lock()
CONNECTION: list[dict] = []   # the connection repairs made through the app (most recent last; bounded), each numbered
_SEQ = {"next": 1, "taken": 0}   # the next repair's number; the last number a finished task took
NAMES = {"install": T("studio.console_tasks.install_console"), "update": T("studio.console_tasks.update_console"), "uninstall": T("studio.console_tasks.remove_from_console"), "recover": T("studio.console_tasks.recover_interrupted_attempt"), "verify": T("studio.console_tasks.verify")}

def _now() -> str: return time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())

def note_connection(event: dict):
    """a connection repair the app made (console_connection.repair's answer, without any device identifier)"""
    keep = {k: event.get(k) for k in ("repair", "outcome", "state", "verified", "restart_required", "denied") if k in event}
    with LOCK:
        CONNECTION.append({"seq": _SEQ["next"], "at": _now(), **keep}); _SEQ["next"] += 1; del CONNECTION[:-50]

def _path(tid: str) -> str:
    if not re.fullmatch(r"[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}", tid or ""): raise ValueError(T("studio.console_tasks.task_not_known"))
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
        if g.get("system") == "snes": row["system"] = "snes"   # a Super NES game (an NES game names no system, as before)
        if g.get("kind") == "builtin": row["note"] = T("studio.console_tasks.console_s_own_built_game_never")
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
                              "note": T("studio.console_tasks.every_file_plan_read_from_console") if res.get("verified") is True else
                                      (T("studio.console_tasks.these_files_differ_missing_join_res", mismatches=", ".join(res.get("mismatches") or []))) if res.get("mismatches") else (res.get("why") or T("studio.console_tasks.console_does_not_have_plan_s_2"))}
            continue
        if k == "no-change": g["delivered"] = {"stage": "already there", "note": T("studio.console_tasks.nothing_sent_console_already_had_plan")}
        elif k in ("installed", "cleanup-stopped", "incomplete") and res.get("verified") is True:
            if delivery == "games" and g.get("hakchi_form"):
                g["delivered"] = {"stage": "sent", "sha256": g["hakchi_form"]["sha256"], "bytes": g["hakchi_form"]["bytes"],
                                  "note": T("studio.console_tasks.note_sent_hakchi_form" if (res.get("hakchi") or {}).get("ok") else "studio.console_tasks.note_sent_hakchi_form_not_all")}
            else:
                g["delivered"] = {"stage": "read back", "sha256": (g.get("prepared") or {}).get("sha256"), "bytes": (g.get("prepared") or {}).get("bytes"),
                                  "note": T("studio.console_tasks.note_read_back_unchanged" if rv.get("state") == "unchanged" else "studio.console_tasks.note_read_back")}
        elif k in ("stopped", "cancelled"):
            g["delivered"] = {"stage": "not delivered", "note": (T("studio.console_tasks.change_undone_read_back") if (res.get("rolled_back") or {}).get("ok") else T("studio.console_tasks.change_stopped_see_outcome")) }
        else: g["delivered"] = {"stage": "not delivered", "note": res.get("why") or k or T("studio.console_tasks.operation_did_not_finish")}

def finish(tid: str, ev: dict | None, plan: dict | None = None):
    """the operation's end, from its final event (an error event or the engine's result)"""
    with LOCK:
        try: t = json.load(open(_path(tid), encoding="utf-8"))
        except (OSError, ValueError): return
        t["finished"] = _now()
        if (ev or {}).get("event") != "result":
            t["state"] = "failed"; t["outcome"] = {"ok": False, "error": str((ev or {}).get("text") or (ev or {}).get("code") or T("studio.console_tasks.operation_ended_without_result"))[:500]}
            for g in t["games"]:
                if g.get("prepared"): g["delivered"] = {"stage": "unknown", "note": T("studio.console_tasks.operation_ended_without_result_check_console")}
        else:
            res = ev.get("result") or {}
            t["state"] = "done"
            keep = ("ok", "result", "verified", "at", "why", "next", "changed", "switched", "written_bytes", "warnings", "mismatches", "start_text", "record_closed")
            t["outcome"] = {k: res.get(k) for k in keep if k in res}
            if isinstance(res.get("rolled_back"), dict): t["outcome"]["rolled_back"] = {"ok": res["rolled_back"].get("ok")}
            if isinstance(res.get("cleanup"), dict): t["outcome"]["cleanup"] = {k: res["cleanup"].get(k) for k in ("stopped", "at", "why", "uncertain")}
            if isinstance(res.get("hakchi"), dict): t["outcome"]["hakchi"] = {k: res["hakchi"].get(k) for k in ("action", "ok", "published", "text", "why")}
            # the console's own Auto-Shutdown (what the review chose and what the console read back) and its menu, paused for the work
            if isinstance(res.get("auto_shutdown"), dict): t["outcome"]["auto_shutdown"] = {k: res["auto_shutdown"].get(k) for k in ("ok", "change", "want", "now", "text")}
            if res.get("menu") is not None: t["outcome"]["menu"] = res["menu"] if isinstance(res["menu"], str) else {k: res["menu"].get(k) for k in ("restarted", "already")}
            if res.get("menu_text"): t["outcome"]["menu_text"] = res["menu_text"]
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

K = "studio.console_tasks."
def text(t: dict) -> str:
    """the same record in plain lines (the saved file carries both)"""
    # each line is its own message; " · " joins a line's fields and two spaces indent a game's line (the saved file's layout)
    c = t["console"]
    L = [T(K + "line_task", name=t['name'], started=t['started'], finished=t['finished']) if t.get('finished') else T(K + "line_task_running", name=t['name'], started=t['started']),
         T(K + "line_versions", version=t['versions'].get('classic_cart_studio'), engine=t['versions'].get('console_engine')),
         T(K + "line_console", model=c.get('model_name') or c.get('model') or T(K + "unknown_model"), region=c.get('region') or '?', code=c.get('code') or '?') + (" · " + T(K + "simulated") if c.get("simulated") else ""),
         T(K + "line_confirmed", at=str(t['confirmation']['at'])) if t['confirmation']['confirmed'] else T(K + "line_not_a_change")]
    if t.get("plan"): L.append(T(K + "line_plan", sha=str(t['plan']['sha256'])[:16], delivery=t['plan']['delivery'], files=t['plan']['files'], bytes=str(t['plan']['bytes'])))
    o = t.get("outcome") or {}
    L.append(T(K + "line_outcome", result=str(o.get("result") or o.get("error") or T(K + "running"))) + ("" if o.get("verified") is None else " · " + T(K + "verified_yes" if o.get("verified") else K + "verified_no")) + (f" · {o.get('why')}" if o.get("why") else ""))
    for x in ((o.get("auto_shutdown") or {}).get("text"), o.get("menu_text")):
        if x: L.append("  " + x)
    for g in t.get("games") or []:
        if g.get("kind") == "builtin": L.append("  " + T(K + "line_builtin", title=g['title'])); continue
        if g.get("not_sent"): L.append("  " + T(K + "line_not_sent", title=g['title'], reason=g['not_sent'])); continue
        p = g.get("prepared") or {}; d = g.get("delivered") or {}
        L.append("  " + T(K + "line_prepared", title=g['title'], bytes=str(p.get('bytes')), sha=str(p.get('sha256'))) + " · " + (d.get('stage') or T(K + "not_reached")) + (f" ({d.get('note')})" if d.get("note") else ""))
    for e in t.get("connection") or []: L.append("  " + T(K + "line_connection_repair", at=e['at'], repair=e.get('repair'), outcome=e.get('outcome') or e.get('state')))
    return "\n".join(L) + "\n"

def export(tid: str, out_path: str) -> dict:
    """Save Task Details: the record and its plain lines, to the file the person chose"""
    t = get(tid); doc = dict(t, summary=text(t).splitlines())
    tmp = out_path + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f: json.dump(doc, f, indent=1, ensure_ascii=False)
    os.replace(tmp, out_path); return {"saved": os.path.basename(out_path), "bytes": os.path.getsize(out_path)}
