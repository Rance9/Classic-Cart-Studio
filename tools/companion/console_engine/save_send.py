"""Sending reviewed cartridge saves to a console: Sync Saves' Send Selected Saves, and an installation or update that also sends the saves
its review selected (after the installation itself is verified). Part of Classic Cart Studio: GNU GPL v3 or later.

What is sent is exactly one reviewed set (save_sync.review_make, confirmed by its digest and admitted with its own backup admission), and
each game of it is found again first, on the writing connection:
  - the same console (its identity read again), the shared data folder of this game player's saves (IDENTITY.json);
  - the game still runs in Classic Cart Studio's game player with its saves in the shared folder (save_routes.resolve, the same evidence
    the read used), with exactly what the review found its player runs (the game file, its header, the core and core build): for Send
    Selected Saves the routes the review named, for an installation the routes its plan placed the game on, in the copy this installation
    verified (owner: the installation's own pause of the menu, which the send keeps);
  - the console's save folder is still the same real folder, root's alone (its number), or there still is none, and its file is still the
    one the review expected, or there still is none;
  - this computer's save in use is still the reviewed one (its generation, SHA-256 and size) and its copy of the file the send replaces is
    still exactly that file.
This computer's saved games are held for the whole send (the data folder's one writer, ccs_save_store.hold_writer): no game player opens
meanwhile and none of its saves changes. Each game's send is kept on this computer's disk before it is sent (save_sync.send_begin), then
sent by the worker's save-write (one rename on the console's storage, read back) and recorded as the game's common save on that console
once this computer's save is read again as the same bytes; only then does the kept send end. A send whose answer did not come, or whose
record could not be written here, stays pending with its protective copy and is settled by the next read of the console
(save_sync.reconcile), never sent again by itself. Nothing else on the console is changed: no other save, save slot, setting, game, menu entry or program."""
from __future__ import annotations
import secrets
from . import save_routes as SR

STALE = ("changed", "stale-pc", "protect")   # a reviewed file that is not as it was reviewed: the person's consent no longer holds, nothing is sent

ROUTE_KEYS = ("route", "copy", "id", "player", "sync") + SR.IDENT

def _routes_live(it: dict, live: dict | None, copy: str | None) -> bool:
    """the game still runs where the review saw it (Send Selected Saves: each reviewed route, exactly) or where the installation placed it
    (copy: the copy it verified; at least one planned route live in it), and every route of it runs exactly what the review found (the game
    file, its header, the core and core build, read now)"""
    if not isinstance(live, dict) or not isinstance(it.get("ident"), dict) or not SR.receives(live): return False
    lr = [r for r in live.get("routes") or [] if isinstance(r, dict)]
    if not lr or any(SR.ident(r) != it["ident"] for r in lr): return False
    if it.get("planned") is not None:
        return bool(copy) and any(any(r.get("route") == p.get("route") and r.get("id") == p.get("id") and r.get("copy") == copy for r in lr) for p in it["planned"])
    want = it.get("routes") or []
    have = [{k: r.get(k) for k in ROUTE_KEYS} for r in lr]
    return bool(want) and all({k: w.get(k) for k in ROUTE_KEYS} in have for w in want)

def _expect(e: dict, exp: dict | None) -> dict | None:
    """what the worker's save-write must find again (save_state's entry e now): the same safe save folder (its number) or still none, and the
    reviewed file or still none; None when the console no longer has what the review saw"""
    if exp is None:
        if e.get("dir") == "none" and e.get("file") == "none": return {"absent": True, "dir_id": "none"}
        if SR.safe_dir(e) and e.get("file") == "none": return {"absent": True, "dir_id": e["dir_id"]}
        return None
    if SR.plain(e) and e.get("uid") == 0 and e.get("sha256") == exp["sha256"] and e.get("size") == exp["size"]:
        return {f: e.get(f) for f in ("sha256", "size", "file_id", "mode", "uid", "gid", "dir_id")}
    return None

def send(c, dev: dict, rec: dict, *, owner: str | None = None, copy: str | None = None, cancelled=None, emit=None, console_root: str | None = None) -> dict:
    """send the reviewed set rec on console c (dev: the console it was reviewed on). Returns {"ok", "results": {content SHA-256: {"state":
    sent | changed | stale-pc | protect | no-space | failed | uncertain | console-busy | pc-busy | other-console | not-eligible | data |
    unchecked | cancelled | deferred, "why"?, "text"?}}, "stopped"?, "sent": [...]} (one answer per reviewed game; nothing is claimed sent
    that the console did not read back)"""
    import save_sync as SY, ccs_save_store as SS
    from common import DATA_ROOT
    say = emit or (lambda stage: None); stop = cancelled or (lambda: False)
    def _end(ckey, cs, state, cleaned=False):   # (a kept send that could not be ended here stays pending: the next read settles it)
        try: SY.send_end(ckey, cs, state, console_root, cleaned=cleaned)
        except Exception: pass
    ckey = rec["console"]; items = list(rec.get("items") or []); results: dict = {}; sent: list = []
    def res(it, state, **k): results[it["content_sha256"]] = {"state": state, **{a: b for a, b in k.items() if b is not None}}
    def rest(state, **k):
        for it in items:
            if it["content_sha256"] not in results: res(it, state, **k)
    say("inspecting")
    try: hold = SS.hold_writer(SS.anchor(DATA_ROOT, "data_folder"))   # this computer's saved games, held for the whole send
    except Exception:
        rest("pc-busy"); return {"ok": False, "results": results, "stopped": "pc-busy", "sent": sent}
    try:
        if c.identity(fresh=True).get("hwid") != dev.get("hwid"):
            rest("other-console"); return {"ok": False, "results": results, "stopped": "other-console", "sent": sent}
        r = SR.resolve(c, dev)
        if r.get("data") != "ok":
            rest("data"); return {"ok": False, "results": results, "sent": sent}
        ready = []
        for it in items:
            g = (r.get("games") or {}).get(it["content_sha256"])
            if g is not None and not SR.receives(g): res(it, "not-eligible", why="player")   # a game player there that would not keep it safe
            elif _routes_live(it, g, copy): ready.append(it)
            else: res(it, "not-eligible")   # an installation's result that differs from its plan defers only those sends
        if not ready or (copy is None and len(ready) != len(items)):   # Send Selected Saves: a game no longer where it was reviewed voids the review
            rest("deferred"); return {"ok": False, "results": results, "sent": sent}
        stt = SR.save_states(c, [it["content_sha256"] for it in ready])
        if stt.get("chain") != "ok":   # a link or another file on the way, or no saves folder (an earlier installation where no game has
            # started yet): a send makes only its game's own folder, never the saves folder itself (an installation does)
            rest("unchecked", why="no-folder" if stt.get("chain") == "none" else "folder"); return {"ok": False, "results": results, "sent": sent}
        if int(stt.get("players") or 0) > 0:
            rest("console-busy", why="home"); return {"ok": False, "results": results, "stopped": "console-busy", "sent": sent}
        say("preserving")
        st = SY._store(); go = []
        for it in ready:
            cs = it["content_sha256"]; e = (stt.get("keys") or {}).get(cs) or {}; exp = it.get("expect")
            ex = _expect(e, exp)
            if ex is None: res(it, "changed"); continue
            pc = SY.pc_save(cs, None, st); src = (pc.get("save") or {}) if pc.get("ok") else {}
            if {k: src.get(k) for k in ("generation", "sha256", "size")} != it["source"]: res(it, "stale-pc"); continue
            if exp is not None:
                k = SY.pc_save(cs, (it.get("kept") or {}).get("generation"), st); ks = (k.get("save") or {}) if k.get("ok") else {}
                if ks.get("kind") != "console-kept" or ks.get("sha256") != exp["sha256"] or ks.get("size") != exp["size"] or ks.get("path") != (it.get("kept") or {}).get("path"):
                    res(it, "protect"); continue
            go.append((it, pc["_bytes"], ex))
        if any(v["state"] in STALE for v in results.values()):   # nothing is sent on a review that no longer holds
            rest("deferred"); return {"ok": False, "results": results, "sent": sent}
        say("sending")
        for it, data, ex in go:
            cs = it["content_sha256"]
            if stop(): res(it, "cancelled"); continue
            if any(v["state"] not in ("sent", "not-eligible") for v in results.values()): res(it, "deferred"); continue   # the first failure stops the run
            attempt = secrets.token_hex(4); left = [a for a in SY.send_leftovers(ckey, cs, console_root) if a != attempt]
            try: SY.send_begin(ckey, it, rec["id"], attempt, console_root, set_digest=rec.get("set_digest"))   # on this computer's disk before anything is sent
            except Exception as e:   # not kept here: nothing is sent
                res(it, "failed", text=f"{type(e).__name__}: {e}"[:400]); continue
            try: w = c.save_write(cs, data, ex, attempt, owner=owner, clean=left or None)
            except Exception as e:   # (the worker's refusals carry their code; a lost answer is a connection error or no code at all)
                code = str(getattr(e, "code", "") or ("no-space" if getattr(e, "errno", None) == 28 else ""))
                if isinstance(e, ConnectionError) or code in ("save-unconfirmed", "connection-lost", "timeout", "not-connected", "worker-ended") or (not code and not isinstance(e, ValueError)):
                    _end(ckey, cs, "unknown"); res(it, "uncertain"); continue   # whether it reached the console is not known
                _end(ckey, cs, "not-sent")
                if code == "save-busy": res(it, "console-busy", why=getattr(e, "why", None)); continue
                if code == "save-changed": res(it, "changed"); continue
                if code == "no-space": res(it, "no-space"); continue
                if code == "cancelled": res(it, "cancelled"); continue
                res(it, "failed", text=str(e)[:400]); continue
            # the console holds the new file (read back): recorded as the common save once this computer's save is read again as the same
            # bytes, and only then is the kept send ended; otherwise it stays pending (with its protective copy) for the next read to settle
            again = SY.pc_save(cs, None, st); sv = (again.get("save") or {}) if again.get("ok") else {}
            recorded = False
            if {k: sv.get(k) for k in ("generation", "sha256", "size")} == it["source"] and w.get("sha256") == sv.get("sha256") and w.get("size") == sv.get("size"):
                try: recorded = SY.record_sent(ckey, it["system"], cs, it["layout"], w["sha256"], w["size"], rec["id"], it["source"].get("generation"), console_root) is True
                except Exception: recorded = False
            if recorded: _end(ckey, cs, "committed", cleaned=True)
            res(it, "sent", **({} if recorded else {"record": "pending"})); sent.append(cs)
        if sent:   # read once more, as a separate request: what the console now holds for each save sent
            say("checking")
            try:
                s2 = SR.save_states(c, sent)
                for it in items:
                    cs = it["content_sha256"]
                    if cs not in sent: continue
                    e = (s2.get("keys") or {}).get(cs) or {}
                    if not (e.get("file") == "file" and e.get("sha256") == it["source"]["sha256"] and e.get("size") == it["source"]["size"]):
                        results[cs] = {**results[cs], "check": "changed"}   # the game player may have run since: the next read compares it
            except Exception: pass
        stopped = next((v["state"] for v in results.values() if v["state"] not in ("sent", "not-eligible", "deferred")), None)
        return {"ok": all(v["state"] == "sent" for v in results.values()), "results": results, "sent": sent, **({"stopped": stopped} if stopped else {})}
    finally:
        hold.release()
