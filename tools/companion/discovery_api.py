"""HTTP routes of the deep ROM discovery (discovery.py), dispatched from ccs_backend.py. Desktop principal only.

A search reads files and reports what it found; it copies, links, imports or changes nothing. Only the person's final Add (the add
routes below, discovery_add.py) keeps games, after discovery.materialize() has read each chosen source's bytes again.

  GET  /api/discovery/roots                 {ok, drives: [{path, kind, ready, label}], modes: [{id, text}], how, limits}
  GET  /api/discovery/jobs                  {ok, jobs: [{id, created, updated, state, stage_text, mode, scope}]}   (recent searches, newest first)
  GET  /api/discovery/status?job=&cursor=&limit=
                                            {ok, job, mode, state, stage_text, listing_done, elapsed_s, eta_s, current, counts, results,
                                             problems, events: [...], cursor, more, error}: events after the cursor (found sources,
                                             problems, and sources withdrawn because their file changed while it was read, as they
                                             come); ask again with the returned cursor
  GET  /api/discovery/results?job=          {ok, results}: the whole result (discovery.Job.results)
  POST /api/discovery/start                 {scope: {kind: folders|drives|computer, paths?, drives?, include_network?, exclude?}, mode:
                                             fast|thorough} -> {ok, job, status}. Folder paths (and excluded folders) are those the person
                                             chose in the app's own dialog.
  POST /api/discovery/pause    {job}        -> {ok, state}
  POST /api/discovery/resume   {job}        -> {ok, state, job}: a paused search goes on; a search that was stopped or interrupted is
                                             run again under its ID, reusing everything the index holds from it
  POST /api/discovery/cancel   {job}        -> {ok, state}
  POST /api/discovery/revalidate {job, source} -> {ok, state: verified|changed|missing|member_missing|unreadable, reason, text, identity?}:
                                             the source's bytes read again now (nothing is copied)
The person's final Add (discovery_add.py), the only route that changes anything:
  POST /api/discovery/add      {job, items: [{group, source, mode: copy|link|skip}]} -> {ok, add, status}: each chosen game kept from the
                                             chosen source, as a verified copy or linked where it was found (one Add at a time)
  GET  /api/discovery/add-status?add=       {ok, add, job, state: running|done|canceled|failed, done, total, current, results: [{group,
                                             source, mode, outcome: added|already|skipped|failed, id, title, system, linked, text}],
                                             summary: {added, already, skipped, failed, linked, copied}, ids, error}
  POST /api/discovery/add-cancel {add}      -> {ok, changed, state}: stops before the next game (a game being kept is finished first)
Results name each version's regions (reference.regions, reference.region_group: regions.py) also for a search saved before they did.

Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import re, urllib.parse
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
import discovery as D
import discovery_add as DA
import local_files as lf
from regions import split_regions, region_group

JOB_RE = re.compile(r"^[0-9a-f]{12}$"); SOURCE_RE = re.compile(r"^[0-9a-f]{16}$"); GROUP_RE = re.compile(r"^(nes|snes|amb):[0-9a-f]{64}$")
MAX_ADD = 100_000


def _desktop(h) -> bool:
    b = h._bearer(); return bool(b and b.get("desktop"))

def _q(qs: str) -> dict:
    return {k: v[0] for k, v in urllib.parse.parse_qs(qs or "").items() if v}

def _int(v, default: int, lo: int, hi: int) -> int:
    try: return max(lo, min(hi, int(v)))
    except (TypeError, ValueError): return default

def _job_id(v) -> str | None:
    return v if isinstance(v, str) and JOB_RE.match(v) else None

def _regions(r: dict) -> dict:
    """every reference of a result with its region names and region group (a search saved before references carried them)"""
    for k in ("identified", "unknown", "ambiguous"):
        for g in r.get(k) or []:
            for ref in [g.get("reference")] + list(g.get("candidates") or []):
                if isinstance(ref, dict) and "region_group" not in ref:
                    names = split_regions(ref.get("region")); ref["regions"] = names; ref["region_group"] = region_group(names)
    return r


def handle_get(h, path: str, qs: str):
    if not _desktop(h): return h._json(403, {"ok": False, "error": T("studio.discovery.api_desktop_only")})
    q = _q(qs)
    if path == "/api/discovery/roots":
        return h._json(200, {"ok": True, "drives": D.drives(), "modes": D.mode_texts(), "how": T("studio.discovery.how"),
                             "limits": {"depth": D.THOROUGH_DEPTH, "expansion_min": D.EXPANSION_MIN, "expansion_factor": D.EXPANSION_FACTOR,
                                        "nested_max": D.NESTED_MAX, "max_game": D.MAX_GAME}})
    if path == "/api/discovery/jobs": return h._json(200, {"ok": True, "jobs": D.saved_jobs()})
    jid = _job_id(q.get("job"))
    if path == "/api/discovery/status":
        j = D.get(jid) if jid else None
        if not j:
            rec = D.index().job(jid) if jid else None
            if not rec: return h._json(404, {"ok": False, "error": T("studio.discovery.api_no_job")})
            st = rec["state"] if rec["state"] in ("done", "canceled", "failed") else "interrupted"
            r = rec.get("results") or {}
            return h._json(200, {"ok": True, "job": jid, "mode": rec["mode"], "state": st, "stage_text": D.text(st), "listing_done": st == "done",
                                 "elapsed_s": None, "eta_s": None, "current": "", "counts": r.get("stats") or {},
                                 "results": {k: len(r.get(k) or []) for k in ("identified", "unknown", "ambiguous")}, "problems": (r.get("stats") or {}).get("problems", 0),
                                 "events": [], "cursor": _int(q.get("cursor"), 0, 0, 1 << 62), "more": False, "error": None})
        return h._json(200, {"ok": True, **j.status(_int(q.get("cursor"), 0, 0, 1 << 62), _int(q.get("limit"), 500, 1, 5000))})
    if path == "/api/discovery/results":
        r = D.results(jid) if jid else None
        if r is None: return h._json(404, {"ok": False, "error": T("studio.discovery.api_no_job")})
        return h._json(200, {"ok": True, "results": _regions(r)})
    if path == "/api/discovery/add-status":
        a = DA.get_add(q.get("add") or "") if JOB_RE.match(q.get("add") or "") else None
        if not a: return h._json(404, {"ok": False, "error": T("studio.discovery.add_unknown")})
        return h._json(200, {"ok": True, **a.status()})
    return h._json(404, {"ok": False, "error": T("studio.discovery.api_unknown")})


def _scope(body: dict) -> dict | None:
    """the scope as the person chose it: folders from the app's own dialog, drives from this computer's list"""
    s = body.get("scope") if isinstance(body.get("scope"), dict) else {}
    kind = s.get("kind")
    out = {"kind": kind, "include_network": bool(s.get("include_network")), "exclude": lf.chosen_list(s, "exclude")}
    if kind == "folders":
        out["paths"] = lf.chosen_list(s, "paths")
        if not out["paths"]: return None
    elif kind == "drives":
        have = {d["path"].upper() for d in D.drives()}
        out["drives"] = [d for d in (str(x).upper() for x in (s.get("drives") or [])[:64] if isinstance(x, str)) if d in have]
        if not out["drives"]: return None
    elif kind != "computer": return None
    return out

def handle_post(h, path: str, body: dict):
    if not _desktop(h): return h._json(403, {"ok": False, "error": T("studio.discovery.api_desktop_only")})
    body = body if isinstance(body, dict) else {}
    if path == "/api/discovery/start":
        if body.get("mode") not in D.MODES: return h._json(400, {"ok": False, "error": T("studio.discovery.api_mode")})
        scope = _scope(body)
        if scope is None: return h._json(400, {"ok": False, "error": T("studio.discovery.api_scope")})
        try: j = D.start(scope, body["mode"])
        except RuntimeError: return h._json(409, {"ok": False, "error": T("studio.discovery.api_busy")})
        return h._json(200, {"ok": True, "job": j.id, "status": j.status()})
    jid = _job_id(body.get("job"))
    if path in ("/api/discovery/pause", "/api/discovery/cancel"):
        j = D.get(jid) if jid else None
        if not j: return h._json(404, {"ok": False, "error": T("studio.discovery.api_no_job")})
        ok = j.pause() if path.endswith("pause") else j.cancel()
        return h._json(200, {"ok": True, "changed": ok, "state": j.state})
    if path == "/api/discovery/resume":
        j = D.get(jid) if jid else None
        if j and j.state == "paused": j.resume(); return h._json(200, {"ok": True, "job": j.id, "state": j.state})
        if j and j.state in ("listing", "reading"): return h._json(200, {"ok": True, "job": j.id, "state": j.state})
        try: j = D.resume_saved(jid) if jid else None
        except KeyError: j = None
        except RuntimeError: return h._json(409, {"ok": False, "error": T("studio.discovery.api_busy")})
        if not j: return h._json(404, {"ok": False, "error": T("studio.discovery.api_no_job")})
        return h._json(200, {"ok": True, "job": j.id, "state": j.state})
    if path == "/api/discovery/add":
        items = body.get("items") if isinstance(body.get("items"), list) else []
        items = [{"group": it["group"], "source": it.get("source") if isinstance(it.get("source"), str) and SOURCE_RE.match(it.get("source")) else "",
                  "mode": it.get("mode") if it.get("mode") in DA.MODES else "skip"}
                 for it in items[:MAX_ADD] if isinstance(it, dict) and isinstance(it.get("group"), str) and GROUP_RE.match(it["group"])]
        if not jid: return h._json(404, {"ok": False, "error": T("studio.discovery.api_no_job")})
        if not any(it["mode"] != "skip" for it in items): return h._json(400, {"ok": False, "error": T("studio.discovery.add_nothing")})
        try: a = DA.start_add(jid, items)
        except KeyError: return h._json(404, {"ok": False, "error": T("studio.discovery.api_no_job")})
        except RuntimeError: return h._json(409, {"ok": False, "error": T("studio.discovery.add_busy")})
        return h._json(200, {"ok": True, "add": a.id, "status": a.status()})
    if path == "/api/discovery/add-cancel":
        aid = body.get("add") if isinstance(body.get("add"), str) else ""
        a = DA.get_add(aid) if JOB_RE.match(aid) else None
        if not a: return h._json(404, {"ok": False, "error": T("studio.discovery.add_unknown")})
        return h._json(200, {"ok": True, "changed": a.cancel(), "state": a.state})
    if path == "/api/discovery/revalidate":
        sid = body.get("source") if isinstance(body.get("source"), str) and SOURCE_RE.match(body.get("source")) else None
        src = D.find_source(jid, sid) if jid and sid else None
        if not src: return h._json(404, {"ok": False, "error": T("studio.discovery.api_no_source")})
        return h._json(200, {"ok": True, **D.revalidate(src)})
    return h._json(404, {"ok": False, "error": T("studio.discovery.api_unknown")})
