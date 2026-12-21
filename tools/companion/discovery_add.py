"""Adding the games a search found (discovery.py): the person's one final Add, and games used where they were found (linked).

Each chosen game is added from one of its sources, in one of two ways:
  copy   the source's bytes are read again and checked against what the search found (discovery.materialize), then kept exactly the way
         Add ROM Files keeps a file (personal.spool and personal.adopt): a Game Library version's managed copy, else one of the
         person's own games with its managed copy.
  link   the same, but no managed copy stays: the game's record (the Game Library store record, or the personal entry) names the
         source instead (its "link": LINK_SCHEMA, see make_link), with the identity of its file and of its game data.
Nothing is changed before the Add, and a game this computer can already use is reported as already in the library (a Copy of a game that
is only linked makes its managed copy).

A linked game's bytes are read whenever it is used: package_api.classify, which play, Install on Console, .ccs packages and backups all
use, asks linked_path() for the file. resolve() checks the bytes and says "verified" (with a file holding exactly those bytes),
"missing" (the file is gone), "changed" (its bytes are not the ones added), "member_missing" (the archive no longer holds the game) or
"unreadable"; wrong bytes are never handed out. A plain file is used where it is. A game inside an archive is read out to a cache file
(data_path("discovery", "linked")) that is used again only while the archive is unchanged (its size, times and file ID) and the cached
bytes are still the added ones; a cache file nothing used for a day is removed.

Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import hashlib, json, os, re, secrets, threading, time
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
from common import data_path
import discovery as D

LINK_SCHEMA = "ccs-link/1"
STATES = ("verified", "missing", "changed", "member_missing", "unreadable")
MODES = ("copy", "link", "skip")
CACHE_TTL = 24 * 3600; PRUNE_EVERY = 3600
HEX64 = re.compile(r"^[0-9a-f]{64}$")
_LOCK = threading.RLock()   # the archive-member cache: one writer at a time
_PLAIN: dict = {}           # a linked plain file -> (its Meta key, the bytes' SHA-256) when last verified: read again only after a change
_PRUNED = [0.0]


def cache_dir() -> str: return data_path("discovery", "linked")


# ============================================================ link records ==========================================================
def make_link(src: dict, group: dict) -> dict:
    """a link record for one source of one result group (both as discovery's results give them)"""
    d = src.get("details") or {}; chain = [{"format": str(c.get("format") or ""), "name": str(c.get("name") or ""), "index": int(c.get("index") or 0)} for c in src.get("chain") or []]
    return {"schema": LINK_SCHEMA, "path": src["path"], "chain": chain, "display": src.get("display") or D.display(src["path"], chain),
            "file_sha256": d.get("file_sha256") or "", "file_sha1": d.get("file_sha1") or "", "file_crc32": d.get("file_crc32") or "", "file_size": int(src.get("size") or 0),
            "payload_sha256": (group.get("payload") or {}).get("sha256") or "", "system": group.get("system") or "", "container": d.get("container") or {},
            "linked": time.strftime("%Y-%m-%dT%H:%M:%S")}

def valid(link) -> bool:
    return (isinstance(link, dict) and link.get("schema") == LINK_SCHEMA and isinstance(link.get("path"), str) and bool(link["path"])
            and isinstance(link.get("chain"), list) and all(isinstance(c, dict) for c in link["chain"]) and HEX64.match(str(link.get("file_sha256") or "")) is not None)

def link_of(rec) -> dict | None:
    """the link a store record or personal entry holds, when it is a valid one"""
    lk = rec.get("link") if isinstance(rec, dict) else None
    return lk if valid(lk) else None

def link_name(link: dict) -> str:
    """the linked file's own name (an archive member's name, else the file's): what the page may show (never a folder path)"""
    if link.get("chain"): return str(link["chain"][-1].get("name") or "").replace("\\", "/").split("/")[-1]
    return os.path.basename(link["path"])

def public(link: dict, present: bool) -> dict:
    """what the page sees of a linked game (personal.public): that it is linked, its file's name and folder, and whether that file is there"""
    return {"linked": True, "link_name": link_name(link), "source_folder": os.path.basename(os.path.dirname(link["path"])), "file_present": present or os.path.isfile(link["path"])}

def _src(link: dict) -> dict: return {"path": link["path"], "chain": link["chain"], "details": {"file_sha256": link["file_sha256"]}}
def _key(link: dict) -> str: return hashlib.sha256(json.dumps([os.path.normcase(link["path"]), link["chain"], link["file_sha256"]], sort_keys=True).encode("utf-8", "surrogatepass")).hexdigest()[:32]

def _text(state: str, link: dict, error: str = "") -> str:
    where = (link or {}).get("display") or (link or {}).get("path") or ""
    if state == "missing": return T("studio.discovery.link_missing", path=where)
    if state == "changed": return T("studio.discovery.link_changed", path=where)
    if state == "member_missing": return T("studio.discovery.link_member_missing", path=where)
    return T("studio.discovery.link_unreadable", path=where, error=error or "")

def _out(state: str, link: dict, error: str = "") -> dict: return {"state": state, "text": _text(state, link, error)}

def _sha(p: str) -> str:
    h = hashlib.sha256()
    try:
        with open(p, "rb") as f:
            for b in iter(lambda: f.read(1 << 20), b""): h.update(b)
    except OSError: return ""
    return h.hexdigest()

def _rm(p: str):
    try: os.remove(p)
    except OSError: pass


# ============================================================ the resolver ==========================================================
def resolve(link, memo: dict | None = None) -> dict:
    """the linked bytes, checked now: {"state": one of STATES, "text": what it means (empty when verified), "path": (verified) a file
    holding exactly the linked bytes}. memo (a dict a caller keeps for one batch) answers the same link once."""
    if not valid(link): return {"state": "unreadable", "text": _text("unreadable", link if isinstance(link, dict) else {}, "")}
    k = _key(link)
    if memo is not None and k in memo: return memo[k]
    try: r = _resolve(link)
    except Exception as e: r = _out("unreadable", link, str(e)[:200])   # never a guess: an unexpected failure is reported, never wrong bytes
    if memo is not None: memo[k] = r
    return r

def _resolve(link: dict) -> dict:
    path, want = link["path"], link["file_sha256"]
    if not os.path.exists(path): return _out("missing", link)
    m = D.stat_file(path)
    if m is None: return _out("unreadable", link, T("studio.discovery.link_not_opened"))
    if not link["chain"]:   # a plain file is used where it is: its bytes read now (unless it is unchanged since they last were)
        n = os.path.normcase(path)
        if _PLAIN.get(n) == (m.key(), want): return {"state": "verified", "text": "", "path": path}
        r = D.revalidate(_src(link))
        if r["state"] != "verified": _PLAIN.pop(n, None); return _out(r["state"], link, r.get("error", ""))
        m2 = D.stat_file(path)
        if m2 is not None and m2.key() == m.key(): _PLAIN[n] = (m.key(), want)
        return {"state": "verified", "text": "", "path": path}
    _prune()
    d = cache_dir(); k = _key(link); cp, side = os.path.join(d, k + ".bin"), os.path.join(d, k + ".json")
    rec = {"container": list(m.key()), "path": os.path.normcase(path), "chain": link["chain"], "file_sha256": want}
    with _LOCK:
        try:
            with open(side, encoding="utf-8") as f: had = json.load(f)
        except (OSError, ValueError): had = None
        if had == rec and _sha(cp) == want:   # the archive is as it was when this member was read out, and the cached bytes are the added ones
            try: os.utime(cp, None)
            except OSError: pass
            return {"state": "verified", "text": "", "path": cp}
        os.makedirs(d, exist_ok=True); tmp = os.path.join(d, f"{k}.{secrets.token_hex(4)}.part")
        try:
            r = D.revalidate(_src(link), copy_to=tmp)
            if r["state"] != "verified": return _out(r["state"], link, r.get("error", ""))
            m2 = D.stat_file(path)
            _rm(side)
            try: os.replace(tmp, cp)
            except OSError as e:   # the earlier cache file is open elsewhere: used only when it already holds exactly these bytes
                if _sha(cp) != want: return _out("unreadable", link, str(e)[:200])
            if m2 is not None and m2.key() == m.key():   # the archive did not change while it was read: the cache answers again until it does
                with open(side + ".tmp", "w", encoding="utf-8") as f: json.dump(rec, f)
                os.replace(side + ".tmp", side)
            return {"state": "verified", "text": "", "path": cp}
        finally: _rm(tmp)

def _prune():
    """removes cache files nothing used for CACHE_TTL (at most once every PRUNE_EVERY); one in use stays"""
    now = time.time()
    if now - _PRUNED[0] < PRUNE_EVERY: return
    _PRUNED[0] = now; d = cache_dir()
    try: names = os.listdir(d)
    except OSError: return
    for n in names:
        p = os.path.join(d, n)
        try:
            if n.endswith(".bin") and now - os.path.getmtime(p) > CACHE_TTL: os.remove(p); _rm(p[:-4] + ".json")
            elif n.endswith(".part") and now - os.path.getmtime(p) > CACHE_TTL: os.remove(p)
        except OSError: pass

def linked_path(vid: str, link, ctx: dict) -> str | None:
    """package_api._rom_candidates' one question for a linked game: the file holding its bytes, or None. Why not is kept in
    ctx["linked"][vid] ({"linked": state, "linked_text"}, with reason "unreadable" when the file is there but cannot be read now) for
    the answer classify gives."""
    r = resolve(link, ctx.setdefault("link_memo", {}))
    if r["state"] == "verified": return r["path"]
    why = {"linked": r["state"], "linked_text": r["text"]}
    if r["state"] == "unreadable": why.update(reason="unreadable", error=r["text"])   # there but not readable now: never called missing
    ctx.setdefault("linked", {})[vid] = why
    return None

# ============================================================ Locate for a linked game ==============================================
def relocate(kind: str, gid: str, path: str) -> dict | None:
    """Locate Game File for a linked game (kind "personal" or "library"). A chosen plain file whose bytes are exactly the linked file's
    becomes the link's new place (no copy). Any other file goes through the usual Locate (personal.relink / locate_version, which keep a
    managed copy) and the link is dropped once that copy is kept. None: the game is not linked (the caller does the usual Locate)."""
    import personal as ps
    with ps._REV_LOCK:
        if kind == "personal": rec = (ps.load_index().get("entries") or {}).get(gid)
        else: rec = ps.load_store().get(gid)
        lk = link_of(rec)
    if not lk: return None
    if os.path.isfile(path) and not os.path.islink(path):
        new = dict(lk, path=path, chain=[], display=path)
        if resolve(new)["state"] == "verified":
            with ps._REV_LOCK:
                if kind == "personal":
                    idx = ps.load_index(); e = idx["entries"].get(gid)
                    if not isinstance(e, dict): raise ValueError(T("studio.discovery.add_gone"))
                    e["link"] = new; e["file_name"] = os.path.basename(path); ps.save_index(idx); return {"entry": ps.public(e), "linked": True}
                st = ps.load_store(); r = st.get(gid)
                if not isinstance(r, dict): raise ValueError(T("studio.discovery.add_gone"))
                r["link"] = new; r["source_name"] = os.path.basename(path); st[gid] = r; ps.save_store(st)
                return {"version_id": gid, "linked": True, "library_copy": dict(r, reused=False)}
    out = ps.relink(gid, path) if kind == "personal" else ps.locate_version(gid, path)
    with ps._REV_LOCK:   # the managed copy is kept: the game is no longer linked
        if kind == "personal":
            idx = ps.load_index(); e = idx["entries"].get(gid)
            if isinstance(e, dict) and e.pop("link", None) is not None: ps.save_index(idx); out = dict(out, entry=ps.public(e))
        else:
            st = ps.load_store(); r = st.get(gid)
            if isinstance(r, dict) and r.pop("link", None) is not None: st[gid] = r; ps.save_store(st)
    return out


# ============================================================ the Add ===============================================================
ADDS: dict = {}; ADDS_LOCK = threading.Lock()

class Add:
    def __init__(self, aid: str, job: str, items: list):
        self.id = aid; self.job = job; self.items = items; self.total = len(items); self.done = 0; self.current = ""
        self.state = "running"; self.results: list = []; self.cancel_ev = threading.Event(); self.error = None; self.lock = threading.Lock()

    def summary(self) -> dict:
        s = {"added": 0, "already": 0, "skipped": 0, "failed": 0, "linked": 0, "copied": 0}
        for r in self.results:
            s[r["outcome"]] += 1
            if r["outcome"] == "added": s["linked" if r.get("linked") else "copied"] += 1
        return s

    def status(self) -> dict:
        with self.lock:
            return {"add": self.id, "job": self.job, "state": self.state, "done": self.done, "total": self.total, "current": self.current,
                    "results": list(self.results), "summary": self.summary(), "ids": [r["id"] for r in self.results if r.get("id") and r["outcome"] in ("added", "already")],
                    "error": self.error}

    def cancel(self) -> bool:
        if self.state != "running": return False
        self.cancel_ev.set(); return True

    def run(self):
        ctx: dict = {}
        try:
            for it in self.items:
                if self.cancel_ev.is_set(): break
                with self.lock: self.current = it.get("title") or ""
                try: r = self._one(it, ctx)
                except Exception as e:   # one game that fails does not stop the others
                    if self.cancel_ev.is_set(): break
                    r = _result(it, "failed", text=_plain(e))
                with self.lock: self.results.append(r); self.done += 1
            with self.lock: self.state = "canceled" if self.cancel_ev.is_set() else "done"
        except Exception as e:
            with self.lock: self.state = "failed"; self.error = _plain(e)
        finally:
            with self.lock: self.current = ""

    def _one(self, it: dict, ctx: dict) -> dict:
        import personal as ps, package_api as PA
        g, src, mode = it["group"], it["src"], it["mode"]
        if mode == "skip": return _result(it, "skipped")
        if src is None: return _result(it, "failed", text=T("studio.discovery.add_not_in_search"))
        if g.get("system") == "snes" and not hasattr(ps, "known_for"): return _result(it, "failed", text=T("studio.discovery.add_snes_not_here"))
        for gid in _expected_ids(g):   # a game this computer can already use is not read again (a Copy of a linked game makes its copy)
            if _usable(gid, ctx) and (mode == "link" or not _only_linked(gid)): return _result(it, "already", gid=gid)
        chain = src.get("chain") or []
        fname = (str(chain[-1].get("name") or "").replace("\\", "/").split("/")[-1] if chain else os.path.basename(src["path"])) or "game"
        note = T("studio.personal.from_archive", path=os.path.basename(src["path"])) if chain else ""
        with D.materialize(src) as p:   # the found bytes, read again now and checked against what the search found
            tmp, ident = ps.spool(lambda: open(p, "rb"), os.path.getsize(p), fname, cancel=self.cancel_ev.is_set)
        try:
            if g.get("system") == "snes" and ident.get("game_system") != "snes": return _result(it, "failed", text=T("studio.discovery.add_snes_not_here"))
            gid = _id_for(ps, ident)
            if _usable(gid, ctx) and (mode == "link" or not _only_linked(gid)): return _result(it, "already", gid=gid)
            with ps._REV_LOCK:   # Add ROM Files' own keeping of the file, then (Link) the managed copy given up for the source
                r = ps.adopt(tmp, ident, fname, src["path"], note, "file"); tmp = None
                known = "known" in r; gid = r["known"]["version_id"] if known else r["entry"]["id"]
                if mode == "link": _to_link(ps, gid, known, make_link(src, g), fname)
            ctx.pop("index", None); ctx.pop("store", None)   # the records changed: the next check reads them again
            title = (r["known"].get("title") if known else ((r["entry"].get("user") or {}).get("title"))) or ""
            return _result(it, "added", gid=gid, linked=mode == "link", title=title)
        finally:
            if tmp: ps._rm(tmp)

def _result(it: dict, outcome: str, gid: str = "", text: str = "", linked: bool = False, title: str = "") -> dict:
    g = it.get("group") or {}
    return {"group": g.get("key") or it.get("key") or "", "source": (it.get("src") or {}).get("id") or it.get("source") or "", "mode": it.get("mode"), "outcome": outcome,
            "id": gid, "title": title or it.get("title") or "", "system": g.get("system") or "", "linked": linked, "text": text or (T("studio.discovery.add_already") if outcome == "already" else "")}

def _plain(e: Exception) -> str:
    """a failure in plain words: the import's and the search's own reasons as they are, anything else named"""
    if isinstance(e, ValueError) and str(e): return str(e)
    return T("studio.discovery.add_failed", error=(getattr(e, "strerror", None) or str(e) or type(e).__name__)[:200])

def _expected_ids(g: dict) -> list:
    """the ids a group's bytes are known by before they are read again: an identified group's library version; an unknown NES game's
    personal id (the first 16 hex digits of its game data). An ambiguous group has none (which version is decided when it is kept)."""
    if g.get("status") == "identified" and (g.get("reference") or {}).get("id"): return [g["reference"]["id"]]
    if g.get("status") == "unknown" and g.get("system") == "nes" and HEX64.match(str((g.get("payload") or {}).get("sha256") or "")): return ["p_" + g["payload"]["sha256"][:16]]
    return []

def _id_for(ps, ident: dict) -> str:
    """the id adopt keeps these bytes under (its own rule: the known version, else the person's own game)"""
    kf = getattr(ps, "known_for", None)
    known = kf(ident) if kf else ps.match_known(ident["content_sha256"])
    return known["version_id"] if known else "p_" + ident["content_sha256"][:16]

def _usable(gid: str, ctx: dict) -> bool:
    import package_api as PA
    try: return PA.classify(gid, "", ctx)[0] == "available"
    except Exception: return False

def _only_linked(gid: str) -> bool:
    """the game's record holds a link and no managed copy"""
    import personal as ps
    rec = (ps.load_index().get("entries") or {}).get(gid) if gid.startswith("p_") else ps.load_store().get(gid)
    if not link_of(rec): return False
    p = rec.get("managed_copy") if gid.startswith("p_") else rec.get("path")
    return not (p and os.path.isfile(p))

def _to_link(ps, gid: str, known: bool, link: dict, fname: str):
    """the record adopt just wrote names the source instead of a managed copy, and that copy goes (only a file in the app's own game
    folders, and only when no other record names it)"""
    if known:
        st = ps.load_store(); rec = st.get(gid)
        if not isinstance(rec, dict): return
        old = rec.get("path") or ""; rec.update(path="", link=link, source_name=fname); st[gid] = rec; ps.save_store(st)
        if old and ps._same_path(os.path.dirname(os.path.abspath(old)), ps.LIB_FILES_DIR) and not any(ps._same_path((r or {}).get("path") or "", old) for r in st.values() if isinstance(r, dict)): ps._rm(old)
        return
    idx = ps.load_index(); e = idx["entries"].get(gid)
    if not isinstance(e, dict): return
    old = e.get("managed_copy") or ""; e.update(managed_copy="", source_path="", link=link, file_name=fname)
    ps._retire(idx, old, ""); ps.save_index(idx); ps._tidy(ps.load_index())

def start_add(job: str, items: list) -> Add:
    """the final Add of one search's results: items [{group: result group key, source: source id, mode: copy|link|skip}] in the order
    the person sees them. Raises KeyError (no such search) or RuntimeError (an Add is already running)."""
    res = D.results(job)
    if res is None: raise KeyError(job)
    groups = {g["key"]: g for k in ("identified", "unknown", "ambiguous") for g in res.get(k) or [] if isinstance(g, dict) and g.get("key")}
    work = []
    for it in items:
        g = groups.get(it.get("group")); mode = it.get("mode") if it.get("mode") in MODES else "skip"
        src = next((s for s in (g or {}).get("sources") or [] if s.get("id") == it.get("source")), None) if g else None
        title = ((g or {}).get("reference") or {}).get("title") or ""
        work.append({"group": g or {"key": str(it.get("group") or "")[:80]}, "src": src, "mode": mode, "title": title, "source": str(it.get("source") or "")[:32]})
    with ADDS_LOCK:
        if any(a.state == "running" for a in ADDS.values()): raise RuntimeError("busy")
        a = Add(secrets.token_hex(6), job, work); ADDS[a.id] = a
        for o in [x for x in ADDS if ADDS[x].state != "running"][:-8]: ADDS.pop(o, None)   # a few finished ones stay readable
    threading.Thread(target=a.run, name=f"discovery-add-{a.id}", daemon=True).start()
    return a

def get_add(aid: str) -> Add | None:
    with ADDS_LOCK: return ADDS.get(aid)
