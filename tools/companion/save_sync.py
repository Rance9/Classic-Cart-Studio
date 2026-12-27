"""Sync Saves in Classic Cart Studio for Windows: the cartridge saves of Classic Cart Studio's game player on a console, compared with
this computer's saved games. Part of Classic Cart Studio: GNU GPL v3 or later.

Everything here stays on this computer, under the app's data folder (common.data_path, which honors CCS_STUDIO_DATA):
  console/save-sync/v1/incoming/<run>/    what one console read found (inventory.json) and the bytes of each save it read (<sha>.sav),
                                          written by the console worker in the same session as its check; the newest few are kept
  console/save-sync/v1/<console key>/<system>/<content SHA-256>/<layout>.json
                                          the comparison record of one game's cartridge save on one console: the last save both sides had
                                          (its SHA-256 and size), the operation and the generation on this computer that hold it, the
                                          pairs the person was already asked about (unresolved), bound to this computer's library of saved
                                          games and to the console's number on this computer's console list
  console/save-sync/v1/held/<console key>/<content SHA-256>/<sha>.sav (+ .json)
                                          a console's save of a game this computer does not have yet (or of a save folder no installed game
                                          names: orphans), kept until it is brought in
  console/save-sync/v1/sizes.json         the cartridge save size the game player reports for an exact local game file (--save-size)
  console/save-sync/v1/library-instance.json
                                          which library of saved games the records were made with
None of this is part of a Game Saves export, a shared bundle, a collection or a Full Studio Backup, and nothing here goes to a console.
A record is a comparison aid only: a save's bytes are always read again, and times are never compared. A forgotten console (its number on
the console list changes or it is no longer listed), another library of saved games or a restore or import of this computer's saves
(studio_backup.apply_items calls invalidate_library) makes every record stale, and a stale record is never used.

A game is the same game on both sides only when this computer has exactly the file the console's player runs (its SHA-256 and the header
it is given) and this computer's game player reports the same core and core build for it as the console's copy names (save_routes); a
console save of a game this computer does not have exactly is kept here, with that identity, until the exact game is here. This computer's
side is read with its bytes checked while its saved games are held (the page's own saved-games session, or this program's hold of their one
writer): a common save is recorded only when both sides are verified to have the same bytes.

The decision for one game (decide) uses the save the console has now (c), the save this computer plays now (p) and the record's common save
(b): equal saves need nothing; a save only the console has or only it changed is brought in (a new generation, made the one this computer
plays; the earlier one stays in Saved Progress); a save only this computer has or only it changed is offered for the review, not chosen; a
save changed on both sides, or two saves with no common point, is kept on both sides and the person is asked once for that pair; a save
that is gone from one side is never removed from the other; a console save that this computer already had as an earlier save is not taken
as newer. A save that cannot be read, measured or matched to its game is left as it is."""
from __future__ import annotations
import hashlib, json, os, re, secrets, shutil, subprocess, threading, time
from common import data_path

SHA_RE = re.compile(r"^[0-9a-f]{64}$")
RUN_RE = re.compile(r"^[0-9]{8}T[0-9]{6}-[0-9a-f]{12}$")
LAYOUT_RE = re.compile(r"^(nes|snes)-[a-z0-9]{1,16}-[0-9]{1,7}$")
INV_SCHEMA = "ccs-save-sync-inventory/1"; REC_SCHEMA = "ccs-save-sync/1"; LIB_SCHEMA = "ccs-save-sync-library/1"; HELD_SCHEMA = "ccs-save-sync-held/1"
SIZE_SCHEMA = "ccs-save-size/1"
SAVE_MAX = 1 << 20   # the game player reads no larger cartridge save
KEEP_RUNS = 4        # console reads kept in incoming/
SEEN_MAX = 8         # earlier common saves a record remembers (a console save equal to one of them is not newer)
UNRESOLVED_MAX = 16
PROBE_TIMEOUT = 30
_LOCK = threading.RLock()

def _root(console_root: str | None = None) -> str:
    return os.path.join(console_root or data_path("console"), "save-sync", "v1")
def _sha(b: bytes) -> str: return hashlib.sha256(b).hexdigest()
def _now() -> str: return time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())

def _write(p: str, b: bytes):
    """b as p, written whole to a new file beside it, flushed, then renamed over it (a failure keeps the earlier file)"""
    os.makedirs(os.path.dirname(p), exist_ok=True)
    tmp = f"{p}.{secrets.token_hex(4)}.tmp"
    try:
        with open(tmp, "wb") as f: f.write(b); f.flush(); os.fsync(f.fileno())
        os.replace(tmp, p)
    finally:
        if os.path.exists(tmp):
            try: os.remove(tmp)
            except OSError: pass
def _write_json(p: str, o): _write(p, (json.dumps(o, ensure_ascii=False, indent=1, sort_keys=True) + "\n").encode("utf-8"))
def _read_json(p: str):
    try:
        with open(p, "rb") as f: b = f.read(4_000_000)
        return json.loads(b.decode("utf-8"))
    except FileNotFoundError: return None
    except (OSError, ValueError, UnicodeDecodeError): return False   # there, but not readable as a record

# ---------------- one console read (written by the console worker in its session) ----------------
def new_run() -> str: return time.strftime("%Y%m%dT%H%M%S", time.gmtime()) + "-" + secrets.token_hex(6)

def stage(console_root: str, ckey: str, model, inv: dict) -> str:
    """keep what one read of a console found: inventory.json (no bytes) and each save read as <sha>.sav, each read back; the newest
    KEEP_RUNS reads are kept. Returns the read's run name"""
    run = new_run(); d = os.path.join(_root(console_root), "incoming", run); os.makedirs(d, exist_ok=True)
    files = {}
    for cs, b in (inv.get("_bytes") or {}).items():
        h = _sha(b); p = os.path.join(d, h + ".sav")
        if not os.path.exists(p): _write(p, b)
        with open(p, "rb") as f: back = f.read(SAVE_MAX + 1)
        if _sha(back) != h: raise OSError("a save read from the console could not be kept on this computer")
        files[cs] = h
    pub = {k: v for k, v in inv.items() if k != "_bytes"}
    _write_json(os.path.join(d, "inventory.json"), {"schema": INV_SCHEMA, "run": run, "console": ckey, "model": model, "at": _now(), "files": files, **pub})
    _prune_runs(console_root)
    return run

def _prune_runs(console_root: str | None = None):
    d = os.path.join(_root(console_root), "incoming")
    try: runs = sorted(n for n in os.listdir(d) if RUN_RE.match(n))
    except OSError: return
    for n in runs[:-KEEP_RUNS]: shutil.rmtree(os.path.join(d, n), ignore_errors=True)

def load_run(run, console_root: str | None = None) -> dict | None:
    if not isinstance(run, str) or not RUN_RE.match(run): return None
    inv = _read_json(os.path.join(_root(console_root), "incoming", run, "inventory.json"))
    return inv if isinstance(inv, dict) and inv.get("schema") == INV_SCHEMA and inv.get("run") == run and SHA_RE.match(str(inv.get("console") or "")) else None

def run_bytes(run: str, cs: str, console_root: str | None = None) -> bytes | None:
    """the bytes the read kept for this game's save, checked against what the console said (its SHA-256 and size)"""
    inv = load_run(run, console_root)
    if not inv or not SHA_RE.match(str(cs or "")): return None
    it = next((x for x in list(inv.get("items") or []) + list(inv.get("orphans") or []) if x.get("content_sha256") == cs and x.get("state") == "ok"), None)
    h = (inv.get("files") or {}).get(cs)
    if not it or h != it.get("sha256"): return None
    try:
        with open(os.path.join(_root(console_root), "incoming", run, h + ".sav"), "rb") as f: b = f.read(SAVE_MAX + 1)
    except OSError: return None
    return b if _sha(b) == h and len(b) == it.get("size") else None

# ---------------- which library of saved games the records were made with ----------------
def _root_record_sha() -> str | None:
    try:
        with open(data_path("ccs-root.json"), "rb") as f: return _sha(f.read(1_000_000))
    except FileNotFoundError: return None
    except OSError: return "unreadable"

def library_instance(console_root: str | None = None) -> str:
    """the id of this computer's library of saved games as the records know it: a new id when the library's own root record changed
    (another library, or one restored), so that no record made with the earlier one is used"""
    with _LOCK:
        p = os.path.join(_root(console_root), "library-instance.json"); d = _read_json(p); now = _root_record_sha()
        if isinstance(d, dict) and d.get("schema") == LIB_SCHEMA and re.fullmatch(r"[0-9a-f]{16}", str(d.get("id") or "")):
            if d.get("root") == now: return d["id"]
            if d.get("root") is None and now not in (None, "unreadable"): d["root"] = now; _write_json(p, d); return d["id"]   # the library made since
        d = {"schema": LIB_SCHEMA, "id": secrets.token_hex(8), "root": now if now != "unreadable" else None, "at": _now()}
        _write_json(p, d); return d["id"]

def invalidate_library(console_root: str | None = None):
    """this computer's saved games were restored or replaced: every record made before is stale from now"""
    with _LOCK:
        _write_json(os.path.join(_root(console_root), "library-instance.json"), {"schema": LIB_SCHEMA, "id": secrets.token_hex(8), "root": _root_record_sha(), "at": _now()})

# ---------------- comparison records ----------------
def layout_key(system: str, core: str, cart_bytes: int) -> str:
    k = f"{system}-{re.sub(r'[^a-z0-9]', '', str(core).lower())[:16] or 'core'}-{int(cart_bytes)}"
    return k if LAYOUT_RE.match(k) else ""

def _rec_path(ckey: str, system: str, cs: str, layout: str, console_root: str | None = None) -> str | None:
    if not (SHA_RE.match(ckey or "") and system in ("nes", "snes") and SHA_RE.match(cs or "") and LAYOUT_RE.match(layout or "")): return None
    return os.path.join(_root(console_root), ckey, system, cs, layout + ".json")

def console_number(ckey: str):
    """the console's number on this computer's console list (shared with CCS Console Workbench), or None when it is not listed (forgotten,
    or the list cannot be read): a record is bound to it, so Forget Console in either program makes its records stale"""
    try:
        import console_names as CN
        e = CN.find(ckey); return e.get("number") if isinstance(e, dict) else None
    except Exception: return None

def record_load(ckey, system, cs, layout, library: str, number, console_root: str | None = None) -> dict | None:
    p = _rec_path(ckey, system, cs, layout, console_root)
    if not p: return None
    r = _read_json(p)
    if not isinstance(r, dict) or r.get("schema") != REC_SCHEMA: return None
    if r.get("library") != library or number is None or r.get("number") != number or r.get("console") != ckey or r.get("content_sha256") != cs or r.get("layout") != layout: return None
    com = r.get("common")
    if com is not None and not (isinstance(com, dict) and SHA_RE.match(str(com.get("sha256") or "")) and isinstance(com.get("size"), int)): return None
    return r

def record_save(ckey, system, cs, layout, library, number, rec: dict, console_root: str | None = None):
    p = _rec_path(ckey, system, cs, layout, console_root)
    if not p or number is None: return
    out = {"schema": REC_SCHEMA, "console": ckey, "number": number, "system": system, "content_sha256": cs, "layout": layout, "library": library,
           "common": rec.get("common"), "seen": list(rec.get("seen") or [])[-SEEN_MAX:], "op": rec.get("op"), "generation": rec.get("generation"),
           "unresolved": list(rec.get("unresolved") or [])[-UNRESOLVED_MAX:], "at": _now()}
    _write_json(p, out)

def console_display(ckey: str) -> str:
    """the console's name as this computer's console list shows it ("" when it is not listed)"""
    try:
        import console_names as CN
        e = CN.find(ckey); return str(e.get("display") or "") if isinstance(e, dict) else ""
    except Exception: return ""

def forget(ckey: str, console_root: str | None = None):
    """Forget Console: this console's comparison records go (the saves on both sides, and the saves kept for games not here yet, stay)"""
    if SHA_RE.match(str(ckey or "")): shutil.rmtree(os.path.join(_root(console_root), ckey), ignore_errors=True)

# ---------------- saves kept for games this computer does not have yet ----------------
def hold(ckey: str, item: dict, b: bytes, kind: str = "missing", console_root: str | None = None, ident: dict | None = None) -> bool:
    """a console's save kept here (kind "missing": of a game this computer does not have exactly, with what the console's player runs it as,
    ident; "orphan": of a save folder no installed game names, kept apart and never brought in by itself)"""
    cs, h = item.get("content_sha256"), _sha(b)
    if not (SHA_RE.match(str(ckey or "")) and SHA_RE.match(str(cs or ""))) or len(b) > SAVE_MAX: return False
    d = os.path.join(_root(console_root), "held", ckey, cs); p = os.path.join(d, h + ".sav")
    if not os.path.exists(p): _write(p, b)
    with open(p, "rb") as f:
        if _sha(f.read(SAVE_MAX + 1)) != h: return False
    _write_json(os.path.join(d, h + ".json"), {"schema": HELD_SCHEMA, "kind": kind, "content_sha256": cs, "system": item.get("system"), "title": item.get("title") or "",
                                               "version_label": item.get("version_label") or "", "sha256": h, "size": len(b), "at": _now(), "console_name": console_display(ckey),
                                               **({"ident": ident} if kind == "missing" and ident_ok(ident) else {})})
    return True

def held_items(ckey: str | None = None, console_root: str | None = None) -> list:
    out = []; base = os.path.join(_root(console_root), "held")
    for ck in ([ckey] if ckey else (sorted(os.listdir(base)) if os.path.isdir(base) else [])):
        d0 = os.path.join(base, ck)
        if not SHA_RE.match(str(ck or "")) or not os.path.isdir(d0): continue
        for cs in sorted(os.listdir(d0)):
            d = os.path.join(d0, cs)
            if not SHA_RE.match(cs) or not os.path.isdir(d): continue
            for n in sorted(os.listdir(d)):
                if n.endswith(".json") and SHA_RE.match(n[:-5]):
                    m = _read_json(os.path.join(d, n))
                    if isinstance(m, dict) and m.get("schema") == HELD_SCHEMA and m.get("sha256") == n[:-5]: out.append({**m, "console": ck})
    return out

def held_bytes(ckey: str, cs: str, h: str, console_root: str | None = None) -> bytes | None:
    if not (SHA_RE.match(str(ckey or "")) and SHA_RE.match(str(cs or "")) and SHA_RE.match(str(h or ""))): return None
    try:
        with open(os.path.join(_root(console_root), "held", ckey, cs, h + ".sav"), "rb") as f: b = f.read(SAVE_MAX + 1)
    except OSError: return None
    return b if _sha(b) == h else None

def held_ready(cs: str, ctx: dict | None = None, console_root: str | None = None, vid: str | None = None) -> list:
    """the saves kept here for this game while this computer did not have it, which it can play now: each one's identity (the exact game
    file, its header, the core and core build of the console's player) is a local game file's (vid: that file only), its size is the
    cartridge save size this computer's game player reports for that file, and its bytes are as kept. [{"console", "console_name" (as
    the console list shows it now, else as it did when the save was kept), "sha256", "size", "title", "vid", "_bytes"}] (no console is
    read: it may be gone; a save without that identity, or of a save folder no game named, is never brought in by itself)"""
    if not SHA_RE.match(str(cs or "")): return []
    ctx = ctx if ctx is not None else {}; out = []
    for m in held_items(None, console_root):
        if m.get("content_sha256") != cs or m.get("kind") != "missing" or not ident_ok(m.get("ident")): continue
        w = m["ident"]; game = local_game(cs, ctx, w, vid)
        if game is None: continue
        sz = cart_size(game, cs, console_root)
        if not same_core(sz, w) or sz.get("cart_bytes") != m.get("size") or not m.get("size"): continue
        b = held_bytes(m["console"], cs, m["sha256"], console_root)
        if b is None or len(b) != m["size"]: continue
        out.append({"console": m["console"], "console_name": console_display(m["console"]) or str(m.get("console_name") or ""), "sha256": m["sha256"], "size": m["size"],
                    "title": m.get("title") or "", "vid": game["vid"], "_bytes": b})
    return out

def held_done(ckey: str, cs: str, h: str, console_root: str | None = None) -> dict:
    """a kept save brought into this computer's saved games (by the page's model): checked there now, under their hold (a generation of
    this game whose bytes are h), then no longer kept here. {"ok"} or {"ok": False, "code"}"""
    if not (SHA_RE.match(str(ckey or "")) and SHA_RE.match(str(cs or "")) and SHA_RE.match(str(h or ""))): return {"ok": False, "code": "args"}
    if held_bytes(ckey, cs, h, console_root) is None: return {"ok": False, "code": "gone"}
    with _pc_held() as st:
        if st is None: return {"ok": False, "code": "pc-busy"}
        if not pc_has(cs, h, st): return {"ok": False, "code": "not-there"}
    held_drop(ckey, cs, h, console_root); return {"ok": True}

def held_drop(ckey: str, cs: str, h: str, console_root: str | None = None):
    """a kept save that is now in this computer's saved games (checked by the caller) is no longer kept here"""
    if not (SHA_RE.match(str(ckey or "")) and SHA_RE.match(str(cs or "")) and SHA_RE.match(str(h or ""))): return
    d = os.path.join(_root(console_root), "held", ckey, cs)
    for n in (h + ".sav", h + ".json"):
        try: os.remove(os.path.join(d, n))
        except OSError: pass
    try: os.rmdir(d)
    except OSError: pass

# ---------------- the exact local game, and the cartridge save size its game player reports ----------------
def _file_sha(path: str, ctx: dict) -> str | None:
    """the SHA-256 of a whole local file, read now (kept for this ctx by the file's size and last write)"""
    try: st = os.stat(path)
    except OSError: return None
    c = ctx.setdefault("_file_sha", {}); k = (os.path.normcase(os.path.abspath(path)), st.st_size, st.st_mtime_ns)
    if k not in c:
        h = hashlib.sha256()
        try:
            with open(path, "rb") as f:
                for chunk in iter(lambda: f.read(1 << 20), b""): h.update(chunk)
        except OSError: return None
        c[k] = h.hexdigest()
    return c[k]

HDR_RE = re.compile(r"^(?:[0-9a-f]{32})?$")
def want_of(item: dict) -> dict | None:
    """what the console's player runs for a read's game (save_routes: every route of it the same): {"system", "rom", "header", "core",
    "core_build"}; None when its routes do not say"""
    rs = [r for r in (item or {}).get("routes") or [] if isinstance(r, dict)]
    if not rs: return None
    w = {"system": "snes" if item.get("system") == "snes" else "nes", **{k: rs[0].get(k) for k in ("rom", "header", "core", "core_build")}}
    if any({k: r.get(k) for k in ("rom", "header", "core", "core_build")} != {k: w[k] for k in ("rom", "header", "core", "core_build")} for r in rs): return None
    return w if ident_ok(w) else None

def ident_ok(w) -> bool:
    return (isinstance(w, dict) and w.get("system") in ("nes", "snes") and SHA_RE.match(str(w.get("rom") or "")) is not None and isinstance(w.get("header"), str)
            and HDR_RE.match(w["header"]) is not None and not (w["system"] == "snes" and w["header"]) and isinstance(w.get("core"), str) and 0 < len(w["core"]) <= 32
            and isinstance(w.get("core_build"), str) and 0 < len(w["core_build"]) <= 80)

def local_game(cs: str, ctx: dict | None = None, want: dict | None = None, vid: str | None = None) -> dict | None:
    """this computer's own file of the game with this content SHA-256, checked now by its content identity (play.rom_for): {"vid", "rom",
    "rom_sha256" (the whole file's), "header_hex", "system"}; with want (want_of) only exactly that file with that header and system; with
    vid only that game entry's file. None when this computer has no usable file of exactly that game"""
    if not SHA_RE.match(str(cs or "")): return None
    import play as PL
    ctx = ctx if ctx is not None else {}
    if vid is not None:
        for g in _local_cands(cs, [vid], want, ctx, PL): return g
        return None
    cands = ["p_" + cs[:16]]
    try:
        import sys
        sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "rom-pipeline"))
        import library_lookup as LL
        by = ctx.get("_by_sha")
        if by is None:
            by = {}
            for vid, v in (LL._library().get("versions") or {}).items():
                if isinstance(v, dict) and SHA_RE.match(str(v.get("sha256") or "")): by.setdefault(v["sha256"], []).append(vid)
            ctx["_by_sha"] = by
        cands += by.get(cs, [])
    except Exception: pass
    for g in _local_cands(cs, cands, want, ctx, PL): return g
    return None

def _local_cands(cs, cands, want, ctx, PL):
    for vid in cands:
        try: r = PL.rom_for(vid, "", ctx)
        except Exception: continue
        if not (r.get("playable") and r.get("content_sha256") == cs): continue
        g = {"vid": vid, "rom": r["rom"], "header_hex": str(r.get("header_hex") or "").lower(), "system": "snes" if r.get("system") == "snes" else "nes"}
        if want is not None and (g["system"] != want.get("system") or g["header_hex"] != want.get("header")): continue
        g["rom_sha256"] = _file_sha(g["rom"], ctx)
        if g["rom_sha256"] is None or (want is not None and g["rom_sha256"] != want.get("rom")): continue
        yield g

def same_core(sz: dict, want: dict) -> bool:
    """this computer's game player runs the game with the core and core build the console's copy names"""
    return bool(sz.get("ok")) and sz.get("core") == want.get("core") and sz.get("core_build") == want.get("core_build")

_PLAYER_SHA: dict = {}
def _player_id(exe: str) -> str:
    st = os.stat(exe); k = (exe, st.st_size, st.st_mtime_ns)
    if k not in _PLAYER_SHA:
        h = hashlib.sha256()
        with open(exe, "rb") as f:
            for chunk in iter(lambda: f.read(1 << 20), b""): h.update(chunk)
        _PLAYER_SHA.clear(); _PLAYER_SHA[k] = h.hexdigest()
    return _PLAYER_SHA[k]

def cart_size(game: dict, cs: str, console_root: str | None = None) -> dict:
    """the cartridge save size of this exact local game file as the game player itself reports it (ccs-player --save-size), kept per whole
    file (its SHA-256: two files of the same content with different headers can differ), header and player build, and kept only when the
    file is the same before and after the player read it; never taken from a save's own length: {"ok", "cart_bytes", "core", "core_build"}
    or {"ok": False}"""
    import play as PL
    exe = PL.player_binary()
    if not exe: return {"ok": False, "why": "player"}
    try: pid = _player_id(exe)
    except OSError: return {"ok": False, "why": "player"}
    system = "snes" if game.get("system") == "snes" else "nes"; hdr = str(game.get("header_hex") or "").lower()
    fsha = game.get("rom_sha256") if SHA_RE.match(str(game.get("rom_sha256") or "")) else _file_sha(game["rom"], {})
    if fsha is None: return {"ok": False, "why": "probe"}
    key = f"{cs}:{fsha}:{system}:{hdr}:{pid}"; p = os.path.join(_root(console_root), "sizes.json")
    with _LOCK:
        cache = _read_json(p); cache = cache if isinstance(cache, dict) and cache.get("schema") == "ccs-save-sync-sizes/1" else {"schema": "ccs-save-sync-sizes/1", "sizes": {}}
        hit = (cache.get("sizes") or {}).get(key)
        if isinstance(hit, dict) and isinstance(hit.get("cart_bytes"), int): return {"ok": True, **hit}
    args = [exe, "--save-size", game["rom"], "--system", system] + (["--header", hdr] if hdr else [])
    try:
        r = subprocess.run(args, capture_output=True, timeout=PROBE_TIMEOUT, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        line = r.stdout.decode("utf-8", "replace").strip().splitlines()[-1] if r.stdout else ""
        o = json.loads(line[:65536]) if line else {}
    except (OSError, subprocess.TimeoutExpired, ValueError, IndexError): return {"ok": False, "why": "probe"}
    n = o.get("cart_bytes") if isinstance(o, dict) else None
    if not (isinstance(o, dict) and o.get("schema") == SIZE_SCHEMA and o.get("ok") is True and o.get("system") == system and type(n) is int and 0 <= n <= SAVE_MAX):
        return {"ok": False, "why": "probe"}
    if _file_sha(game["rom"], {}) != fsha: return {"ok": False, "why": "probe"}   # the file changed while the player read it: not this file's size
    val = {"cart_bytes": n, "core": str(o.get("core") or "")[:32], "core_build": str(o.get("core_build") or "")[:80]}
    with _LOCK:
        cache = _read_json(p); cache = cache if isinstance(cache, dict) and cache.get("schema") == "ccs-save-sync-sizes/1" else {"schema": "ccs-save-sync-sizes/1", "sizes": {}}
        sz = cache.setdefault("sizes", {}); sz[key] = val
        while len(sz) > 2000: sz.pop(next(iter(sz)))
        try: _write_json(p, cache)
        except OSError: pass
    return {"ok": True, **val}

# ---------------- one game's decision ----------------
STATUS = ("same", "changed-console", "changed-pc", "changed-both", "different", "only-console", "only-pc", "gone-console", "gone-pc", "none", "unchecked")

def _pc_shas(pc: dict) -> set:
    return {g.get("sha256") for g in (pc.get("generations") or []) if isinstance(g, dict) and SHA_RE.match(str(g.get("sha256") or ""))}

def decide(rec: dict | None, con: dict, pc: dict | None, cart_bytes: int | None) -> dict:
    """one game: the console's save now (con: its read item), this computer's (pc: cartState), the record (rec) and the size the game player
    reports (cart_bytes). {"status", "action": none | import | offer | ask | hold | blocked, "kind"?: different | changed | gone-console |
    gone-pc, "why"?}"""
    st = con.get("state")
    if st == "busy": return {"status": "unchecked", "action": "blocked", "why": "busy"}
    if st not in ("ok", "none"): return {"status": "unchecked", "action": "blocked", "why": con.get("why") or "read"}
    if cart_bytes is None: return {"status": "unchecked", "action": "blocked", "why": "size"}
    if st == "ok" and con.get("size") != cart_bytes: return {"status": "unchecked", "action": "blocked", "why": "size"}
    if cart_bytes == 0: return {"status": "none", "action": "none"}
    if not isinstance(pc, dict) or pc.get("ok") is False: return {"status": "unchecked", "action": "blocked", "why": "pc"}
    pa = pc.get("active") if isinstance(pc.get("active"), dict) else None
    if pa is not None and (not SHA_RE.match(str(pa.get("sha256") or "")) or pa.get("length") != cart_bytes): return {"status": "unchecked", "action": "blocked", "why": "pc-size"}
    c = con.get("sha256") if st == "ok" else None; p = pa.get("sha256") if pa else None
    b = ((rec or {}).get("common") or {}).get("sha256")
    if c is None and p is None: return {"status": "none", "action": "none"}
    if c == p: return {"status": "same", "action": "none"}
    earlier = (_pc_shas(pc) | set((rec or {}).get("seen") or [])) - {p, b}
    if c is not None and c in earlier:   # the console has a save this computer already had before: never taken as newer
        return {"status": "changed-both" if b else "different", "action": "ask", "kind": "changed" if b else "different"}
    if b is None:
        if c and not p: return {"status": "only-console", "action": "import"}
        if p and not c: return {"status": "only-pc", "action": "offer"}
        return {"status": "different", "action": "ask", "kind": "different"}
    if c == b:
        return {"status": "changed-pc", "action": "offer"} if p else {"status": "gone-pc", "action": "ask", "kind": "gone-pc"}
    if p == b:
        return {"status": "changed-console", "action": "import"} if c else {"status": "gone-console", "action": "ask", "kind": "gone-console"}
    if c and p: return {"status": "changed-both", "action": "ask", "kind": "changed"}
    if c: return {"status": "gone-pc", "action": "ask", "kind": "gone-pc"}
    return {"status": "gone-console", "action": "ask", "kind": "gone-console"}

def _pair(kind: str, c, p) -> dict: return {"kind": kind, "console": c, "pc": p}
def _asked(rec: dict | None, pair: dict) -> bool:
    return any(isinstance(u, dict) and u.get("kind") == pair["kind"] and u.get("console") == pair["console"] and u.get("pc") == pair["pc"] for u in (rec or {}).get("unresolved") or [])

# ---------------- a console read compared with this computer's saved games ----------------
def compare(run: str, pcs: dict, console_root: str | None = None) -> dict:
    """the read's games, each with its decision. pcs: {content SHA-256: this computer's cartState for that game, as the page's saved-games
    model read it just now}; this computer's save in use is read again here with its bytes checked, while its saved games are held, and a
    page's view that is not that save leaves the game as it is. A game an earlier copy of the game player opens there has its decision as
    any other, with "receives": False (nothing is sent to it on its own). Saves of games this computer does not have exactly are kept here (held).
    Nothing is written to this computer's saved games here: the page brings in what is to be brought in, then commit() records it"""
    from console_engine import save_routes as SR
    inv = load_run(run, console_root)
    if not inv: return {"ok": False, "code": "stale", "why": "run"}
    ckey = inv["console"]; lib = library_instance(console_root); number = console_number(ckey); ctx: dict = {}; out = []; pre = []
    # first what needs no hold: the exact local game, the size its game player reports, the record
    for it in inv.get("items") or []:
        cs = it.get("content_sha256"); system = "snes" if it.get("system") == "snes" else "nes"
        row = {"content_sha256": cs, "system": system, "title": it.get("title") or "", "version_label": it.get("version_label") or "",
               "console": {k: it.get(k) for k in ("state", "sha256", "size", "why") if it.get(k) is not None}, "routes": len(it.get("routes") or [])}
        want = want_of(it); game = local_game(cs, ctx, want) if want else None; sz = cart_size(game, cs, console_root) if game else None
        pre.append((it, row, want, game, sz))
    with _pc_held() as st:
        if st is None: return {"ok": False, "code": "pc-busy"}
        for it, row, want, game, sz in pre:
            cs = row["content_sha256"]; system = row["system"]
            pcv = pc_save(cs, None, st)
            rc = reconcile(ckey, it, pcv, console_root)   # an earlier send whose answer did not come, settled by this read first
            if rc: row["reconciled"] = rc
            if want is None:   # the console's copy does not say what its player runs the game with: left as it is
                row.update(local=False, status="unchecked", action="blocked", why="unsupported"); out.append(row); continue
            if game is None:
                row["local"] = False
                if it.get("state") == "ok":
                    b = run_bytes(run, cs, console_root)
                    kept = bool(b) and hold(ckey, it, b, "missing", console_root, ident=want)
                    row.update(status="only-console", action="hold" if kept else "blocked", **({} if kept else {"why": "keep"}))
                elif it.get("state") == "none": row.update(status="none", action="none")
                else: row.update(status="unchecked", action="blocked", why="busy" if it.get("state") == "busy" else (it.get("why") or "read"))
                out.append(row); continue
            row["local"] = True; row["vid"] = game["vid"]
            if not sz.get("ok"): row.update(status="unchecked", action="blocked", why="size"); out.append(row); continue
            if not same_core(sz, want): row.update(status="unchecked", action="blocked", why="core"); out.append(row); continue
            layout = layout_key(system, sz["core"], sz["cart_bytes"]); row["layout"] = layout; row["cart_bytes"] = sz["cart_bytes"]
            rec = record_load(ckey, system, cs, layout, lib, number, console_root) if layout else None
            pc = pcs.get(cs) if isinstance(pcs, dict) else None
            if sz["cart_bytes"] > 0 and not _pc_agrees(pc, pcv):   # the page's view is not the save in use here (or that save cannot be read)
                row.update(status="unchecked", action="blocked", why="pc"); out.append(row); continue
            d = decide(rec, it, pc, sz["cart_bytes"])
            if rc in ("other", "diverged") and d.get("action") in ("import", "offer"):   # a send whose answer did not come and a change since: kept and reviewed, never taken over
                d = {"status": "different", "action": "ask", "kind": "different"}
            if not SR.receives(it):   # an earlier copy of the game player opens it there: its save is read and can come here (an import, Use the
                # Console's Save, Copy to This Computer, Decide Later); a save goes to it only with an installation or update that puts the game
                # in the current game player (review_make's plan; save_send checks the copy it verified), never by itself ("player")
                row["receives"] = False
            row.update(d)
            sv = (pcv or {}).get("save") if (pcv or {}).get("ok") else None
            row["pc"] = {"sha256": sv["sha256"], "generation": sv["generation"], "size": sv["size"]} if sv else None
            if d.get("action") == "ask":
                pr = _pair(d["kind"], row["console"].get("sha256"), (sv or {}).get("sha256")); row["pair"] = pr; row["ask"] = not _asked(rec, pr)
            if rec and rec.get("common"): row["common"] = rec["common"]["sha256"]
            out.append(row)
        orphans = []
        for o in inv.get("orphans") or []:
            cs = o.get("content_sha256")
            reconcile(ckey, o, pc_save(cs, None, st), console_root)
            if o.get("state") == "ok":
                b = run_bytes(run, cs, console_root)
                if b: hold(ckey, {"content_sha256": cs, "system": None, "title": ""}, b, "orphan", console_root)
            orphans.append({"content_sha256": cs, "state": o.get("state"), **({"sha256": o.get("sha256"), "size": o.get("size")} if o.get("state") == "ok" else {})})
    _write_json(os.path.join(_root(console_root), "incoming", run, "compare.json"), {"schema": "ccs-save-sync-compare/1", "run": run, "library": lib, "number": number, "items": out, "at": _now()})
    return {"ok": True, "run": run, "items": out, "orphans": orphans, "busy": bool(inv.get("busy")), "data": inv.get("data"),
            "excluded": [{k: e.get(k) for k in ("title", "why")} for e in inv.get("excluded") or [] if e.get("why") != "stock-emulator"]}

def _pc_agrees(pc, pcv) -> bool:
    """the page's view of this computer's save in use (cartState) is the save read now with its bytes checked (pc_save): the same generation,
    SHA-256 and size, or none on both"""
    if not isinstance(pc, dict) or pc.get("ok") is False or not isinstance(pcv, dict) or not pcv.get("ok"): return False
    pa = pc.get("active") if isinstance(pc.get("active"), dict) else None; sv = pcv.get("save")
    if pa is None or sv is None: return pa is None and sv is None
    return pa.get("generation") == sv["generation"] and pa.get("sha256") == sv["sha256"] and pa.get("length") == sv["size"]

def _compared(run: str, console_root: str | None = None) -> dict | None:
    c = _read_json(os.path.join(_root(console_root), "incoming", run, "compare.json")) if isinstance(run, str) and RUN_RE.match(run) else None
    return c if isinstance(c, dict) and c.get("schema") == "ccs-save-sync-compare/1" and c.get("run") == run else None

def commit(run: str, results: dict, console_root: str | None = None) -> dict:
    """what the page did with a compared read, recorded: results {content SHA-256: {"done": "added" | "reused" | "same" | "asked" |
    "deferred" | "kept-console", "generation"?, "sha256"?}}. A common save is recorded only when this computer's save in use, read now with
    its bytes checked while its saved games are held, is the save the read kept (its SHA-256); a send whose answer did not come is settled by
    that agreement too, and only once it is recorded (a record that cannot be kept here leaves the send pending and the console's save
    held: "unrecorded"). A pair the person was asked about is kept as asked."""
    inv = load_run(run, console_root); cmp = _compared(run, console_root)
    if not inv or not cmp: return {"ok": False, "code": "stale"}
    ckey = inv["console"]; lib = library_instance(console_root); number = console_number(ckey)
    if lib != cmp.get("library") or number != cmp.get("number") or number is None: return {"ok": False, "code": "stale"}
    done = []; unverified = []; unrecorded = []
    with _LOCK, _pc_held() as st:
        if st is None: return {"ok": False, "code": "pc-busy"}
        for row in cmp.get("items") or []:
            cs = row.get("content_sha256"); r = (results or {}).get(cs) if isinstance(results, dict) else None
            layout = row.get("layout")
            if not layout: continue
            c = (row.get("console") or {}).get("sha256"); what = r.get("done") if isinstance(r, dict) else None
            agree = what in ("added", "reused", "same", "kept-console") and r.get("sha256") == c and c and row.get("action") in ("import", "ask", "none")
            if not (agree or (row.get("status") == "same" and c) or (what in ("asked", "deferred") and isinstance(row.get("pair"), dict))): continue
            rec = record_load(ckey, row["system"], cs, layout, lib, number, console_root) or {}
            if what in ("asked", "deferred") and not agree:
                if not _asked(rec, row["pair"]):
                    rec["unresolved"] = list(rec.get("unresolved") or []) + [dict(row["pair"], at=_now())]
                    try: record_save(ckey, row["system"], cs, layout, lib, number, rec, console_root)
                    except Exception: unrecorded.append(cs); continue
                done.append(cs); continue
            pcv = pc_save(cs, None, st); sv = pcv.get("save") if pcv.get("ok") else None
            if not sv or sv["sha256"] != c or sv["size"] != (row.get("console") or {}).get("size"):   # not the same bytes on both sides: nothing recorded
                unverified.append(cs); continue
            if (rec.get("common") or {}).get("sha256") != c or agree:
                seen = list(rec.get("seen") or []); old = (rec.get("common") or {}).get("sha256")
                if old and old != c: seen.append(old)
                rec.update(common={"sha256": c, "size": sv["size"]}, seen=seen, op=run, generation=sv["generation"],
                           unresolved=[u for u in rec.get("unresolved") or [] if u.get("console") != c])
                try: record_save(ckey, row["system"], cs, layout, lib, number, rec, console_root)
                except Exception: unrecorded.append(cs); continue   # (not recorded: the pending send and the held save stay)
            _settle_send(ckey, cs, c, console_root)
            if agree: held_drop(ckey, cs, c, console_root)
            done.append(cs)
    return {"ok": True, "recorded": done, **({"unverified": unverified} if unverified else {}), **({"unrecorded": unrecorded} if unrecorded else {})}

def _settle_send(ckey: str, cs: str, c: str, console_root: str | None = None):
    """a send whose answer did not come, settled now that both sides are known to have the same save c: committed when that is the file it
    sent, otherwise not sent (its staging copy, if any, is cleaned by a later send)"""
    p = _send_path(ckey, cs, console_root); j = _read_json(p) if p else None
    if not isinstance(j, dict) or j.get("schema") != SEND_SCHEMA or j.get("state") != "sending": return
    send_end(ckey, cs, "committed" if (j.get("new") or {}).get("sha256") == c else "not-sent", console_root)

def record_sent(ckey: str, system: str, cs: str, layout: str, sha: str, size: int, op: str, generation: str | None, console_root: str | None = None) -> bool:
    """a save sent to the console and read back there: the common save of that game on that console from now"""
    lib = library_instance(console_root); number = console_number(ckey)
    if number is None: return False
    with _LOCK:
        rec = record_load(ckey, system, cs, layout, lib, number, console_root) or {}
        seen = list(rec.get("seen") or []); old = (rec.get("common") or {}).get("sha256")
        if old and old != sha: seen.append(old)
        rec.update(common={"sha256": sha, "size": size}, seen=seen, op=op, generation=generation, unresolved=[])
        record_save(ckey, system, cs, layout, lib, number, rec, console_root)
    return True

# ---------------- this computer's saves as the saved-games model keeps them (read only) ----------------
GEN_RE = re.compile(r"^g[0-9]{6}$"); GENFILE_RE = re.compile(r"^g[0-9]{6}\.v[0-9]{6}\.sav$")
REVIEW_SCHEMA = "ccs-save-sync-review/1"; SEND_SCHEMA = "ccs-save-sync-send/1"
REVIEW_TTL = 600     # seconds a reviewed set of saves to send can be confirmed
REVIEW_RE = re.compile(r"^[0-9a-f]{16}$"); ATTEMPT_RE = re.compile(r"^[0-9a-f]{8}$")
LEFTOVERS_MAX = 8

def _store():
    import ccs_save_store as SS
    from common import DATA_ROOT
    os.makedirs(DATA_ROOT, exist_ok=True)
    return SS.for_studio_data(DATA_ROOT)

def _gen_dir(cs: str) -> str: return f"/data/games/c-{cs}/cart/c-{cs}/"

from contextlib import contextmanager
@contextmanager
def _pc_held():
    """this computer's saved games held while they are read for one decision, so that nothing writes them meanwhile: within the page's own
    saved-games session (play.LIB, the data folder's one writer; its requests wait meanwhile), or else this program's own hold of that one
    writer for the time of the read. Yields the store, or None when another program has them (a game open)"""
    import play as PL, ccs_save_store as SS
    from common import DATA_ROOT
    with PL.LIB.lock:
        PL._lib_expire()
        if PL.LIB.sid is not None and PL.LIB.store is not None:
            try: yield PL.LIB.store
            finally: PL.LIB.last = time.monotonic()
            return
    try:
        os.makedirs(DATA_ROOT, exist_ok=True); h = SS.hold_writer(SS.anchor(DATA_ROOT, "data_folder"))
    except Exception:
        yield None; return
    try: yield _store()
    finally: h.release()

def pc_has(cs: str, h: str, st) -> bool:
    """this computer's saved games hold this cartridge save of the game: a generation whose bytes, read now, are h"""
    d = _gen_dir(cs)
    try: names = sorted({p[len(d):-5] for p, _n in st.list() if p.startswith(d) and p.endswith(".json") and GEN_RE.match(p[len(d):-5])})
    except Exception: return False
    for g in names:
        r = pc_save(cs, g, st)
        if r.get("ok") and (r.get("save") or {}).get("sha256") == h: return True
    return False

def pc_save(cs: str, generation: str | None = None, st=None) -> dict:
    """this computer's cartridge save of this game as the saved-games model keeps it (its records and the bytes they name, read now; nothing
    is written): the one in use (generation None) or a named generation. {"ok": True, "save": {"generation", "sha256", "size", "kind", "path"}
    | None, "_bytes"} or {"ok": False, "why": "record" | "damaged" | "store"}"""
    if not SHA_RE.match(str(cs or "")) or (generation is not None and not GEN_RE.match(str(generation))): return {"ok": False, "why": "record"}
    try:
        st = st or _store(); d = _gen_dir(cs)
        if generation is None:
            a = st.get(d + "active.json")
            if a is None: return {"ok": True, "save": None}
            a = json.loads(a.decode("utf-8")); generation = a.get("generation") if isinstance(a, dict) and a.get("schema") == "ccs-cart-active/1" else None
            if not GEN_RE.match(str(generation or "")): return {"ok": False, "why": "record"}
        rb = st.get(d + generation + ".json")
        r = json.loads(rb.decode("utf-8")) if rb is not None else None
        if not (isinstance(r, dict) and r.get("schema") == "ccs-cart-generation/2" and r.get("generation") == generation and GENFILE_RE.match(str(r.get("file") or ""))
                and SHA_RE.match(str(r.get("sha256") or "")) and type(r.get("length")) is int): return {"ok": False, "why": "record"}
        b = st.get(d + r["file"])
        if b is None or len(b) != r["length"] or _sha(b) != r["sha256"]: return {"ok": False, "why": "damaged"}
        src = r.get("source"); kind = src.get("kind") if isinstance(src, dict) and isinstance(src.get("kind"), str) else None
        return {"ok": True, "save": {"generation": generation, "sha256": r["sha256"], "size": len(b), "kind": kind,
                                     "path": os.path.join(st.anchor, "games", f"c-{cs}", "cart", f"c-{cs}", r["file"])}, "_bytes": b}
    except (ValueError, UnicodeDecodeError): return {"ok": False, "why": "record"}
    except Exception: return {"ok": False, "why": "store"}

# ---------------- a reviewed set of saves to send to one console ----------------
def _canon(o) -> bytes: return json.dumps(o, ensure_ascii=False, sort_keys=True, separators=(",", ":")).encode("utf-8")

def save_set(rec: dict) -> list:
    """the admission's set (backup_admission.save_set_digest) of a reviewed set: each save folder, the file it replaces or none, the new file,
    and this computer's copy of the file it replaces"""
    out = []
    for it in rec.get("items") or []:
        e, k = it.get("expect"), it.get("kept")
        out.append({"key": it["content_sha256"], "expect": e["sha256"] if e else None, "expect_size": e["size"] if e else None,
                    "new": it["source"]["sha256"], "new_size": it["source"]["size"], "kept": {"path": k["path"], "sha256": k["sha256"], "size": k["size"]} if e else None})
    return out

def review_make(ckey: str, model, operation: str, run: str, picks: list, plan: dict | None = None, console_root: str | None = None) -> dict:
    """the reviewed set of saves to send to one console (Review Changes, Sync Saves): exactly the games the person selected, each as the
    screen showed it (picks: [{"content_sha256", "pc": {"generation", "sha256", "size"} this computer's save in use as shown, "console":
    {"state": "ok", "sha256", "size"} or {"state": "none"} the console's file or its proved absence as shown, "route"?: for a review, where the
    plan places the game as shown ({"home", "menu"}), "kept"?: the generation that keeps the console's save on this computer, for a save the
    send replaces}]); a game whose save here or on the console is not exactly what was shown is not taken (the screen is checked again, never
    another save put in its place). For each, everything the send must find again before it writes: the console's file as this console's
    latest read found it (its SHA-256 and size, or none), where the game runs (the read's verified routes; for an installation or update the
    plan's own placement, plan), exactly what the console's player runs (the game file, its header, the core and core build: the same as this
    computer's own file and game player), the save in use on this computer (its generation, SHA-256 and size), this computer's copy of the
    file it replaces, the game's system and save layout. Kept on this computer under its id; its digest is what the person confirms. {"ok",
    "review", "digest", "set_digest", "items", "problems", "bytes", "peak"}"""
    import backup_admission as BA
    from console_engine import save_routes as SR
    inv = load_run(run, console_root); cmp = _compared(run, console_root)
    if not inv or inv.get("console") != ckey: return {"ok": False, "code": "stale", "problems": []}
    rows = {r.get("content_sha256"): r for r in (cmp or {}).get("items") or []}
    have = {i.get("content_sha256"): i for i in inv.get("items") or []}; orph = {o.get("content_sha256"): o for o in inv.get("orphans") or []}
    planned: dict = {}
    if plan is not None:   # where the plan's games run (Review Changes' placement): only a game Classic Cart Studio's game player runs
        place = {str(r.get("id")): r for r in ((plan.get("placement") or {}).get("rows") or []) if isinstance(r, dict)}
        player = plan.get("player") if isinstance(plan.get("player"), dict) else plan.get("games_player")
        for g in plan.get("game_list") or []:
            cs = g.get("content_sha256") if isinstance(g, dict) else None
            if not isinstance(g, dict) or g.get("kind") != "file" or g.get("unavailable") or not SHA_RE.match(str(cs or "")): continue
            pr = place.get(str(g.get("id"))) or {}
            route = "home" if pr.get("home") else ("menu" if pr.get("menu") == "player" else None)
            if not route: continue
            system = "snes" if g.get("system") == "snes" else "nes"; core = SR.cores_of(player, system)
            w = {"system": system, "rom": (g.get("rom") or {}).get("sha256"), "header": str(g.get("header_hex") or "").lower(),
                 "core": core[0] if core else None, "core_build": core[1] if core else None}
            e = planned.setdefault(cs, {"system": system, "title": g.get("title") or "", "version_label": g.get("version_label") or "", "routes": [], "want": w, "shown": []})
            if e["want"] != w: e["conflict"] = True
            e["routes"].append({"route": route, "id": str(g.get("id"))}); e["shown"].append({"home": bool(pr.get("home")), "menu": pr.get("menu") or None})
    items = []; problems = []; seen = set(); ctx: dict = {}
    with _pc_held() as st:
        if st is None: return {"ok": False, "code": "pc-busy", "problems": [{"content_sha256": (p or {}).get("content_sha256"), "title": "", "why": "pc-busy"} for p in picks if isinstance(p, dict)]}
        for p in picks if isinstance(picks, list) else []:
            cs = (p or {}).get("content_sha256") if isinstance(p, dict) else None
            if not SHA_RE.match(str(cs or "")) or cs in seen: continue
            seen.add(cs); it = have.get(cs); pl = planned.get(cs)
            def bad(why): problems.append({"content_sha256": cs, "title": (it or pl or rows.get(cs) or {}).get("title") or "", "why": why})
            if (plan is not None and (pl is None or pl.get("conflict"))) or (plan is None and it is None): bad("not-eligible"); continue
            if plan is None and not SR.receives(it): bad("player"); continue   # an earlier copy of the game player opens it there: never sent to
            want = pl["want"] if plan is not None else want_of(it)
            if not ident_ok(want): bad("size"); continue
            shown_pc, shown_con = p.get("pc"), p.get("console")
            if not isinstance(shown_pc, dict) or not isinstance(shown_con, dict) or (plan is not None and p.get("route") not in pl["shown"]): bad("changed"); continue
            con = it if it is not None else orph.get(cs)   # a new game's save folder left on the console earlier is what its save replaces
            if con is None or con.get("state") == "none": expect = None
            elif con.get("state") == "ok" and SHA_RE.match(str(con.get("sha256") or "")) and type(con.get("size")) is int: expect = {"sha256": con["sha256"], "size": con["size"]}
            else: bad("unchecked"); continue
            if (expect is None) != (shown_con.get("state") == "none") or (expect is not None and (shown_con.get("state") != "ok" or shown_con.get("sha256") != expect["sha256"] or shown_con.get("size") != expect["size"])):
                bad("changed"); continue   # the console's file is not the one the screen showed
            system = want["system"]
            game = local_game(cs, ctx, want)
            if game is None: bad("pc-game"); continue
            sz = cart_size(game, cs, console_root)
            if not sz.get("ok") or not same_core(sz, want): bad("size"); continue
            n = sz["cart_bytes"]; layout = layout_key(system, sz["core"], n)
            if not layout or n < 1: bad("size"); continue
            pc = pc_save(cs, None, st)
            if not pc.get("ok") or pc.get("save") is None: bad("pc"); continue
            src = pc["save"]; src_d = {k2: src[k2] for k2 in ("generation", "sha256", "size")}
            if src_d != {k2: shown_pc.get(k2) for k2 in ("generation", "sha256", "size")}: bad("pc"); continue   # this computer's save is not the one the screen showed
            if src["size"] != n or (expect and expect["size"] != n): bad("size"); continue
            if expect and expect["sha256"] == src["sha256"]: bad("same"); continue
            kept = None
            if expect:
                k = pc_save(cs, (p or {}).get("kept"), st) if GEN_RE.match(str((p or {}).get("kept") or "")) else {"ok": False}
                ks = k.get("save") if k.get("ok") else None
                if not ks or ks.get("kind") != "console-kept" or ks["sha256"] != expect["sha256"] or ks["size"] != expect["size"]: bad("protect"); continue
                kept = {"generation": ks["generation"], "path": ks["path"], "sha256": ks["sha256"], "size": ks["size"]}
            items.append({"content_sha256": cs, "system": system, "title": (it or pl).get("title") or "", "version_label": (it or pl).get("version_label") or "",
                          "layout": layout, "cart_bytes": n, "op": "replace" if expect else "add", "ident": {k2: want[k2] for k2 in SR.IDENT},
                          "routes": [{k2: r.get(k2) for k2 in ("route", "copy", "id", "player", "sync") + SR.IDENT} for r in (it.get("routes") or [])] if it is not None and plan is None else None,
                          "planned": pl["routes"] if plan is not None else None, "data": inv.get("data"), "expect": expect, "source": src_d, "kept": kept})
    if not items: return {"ok": False, "code": "nothing", "problems": problems}
    if problems: return {"ok": False, "code": "changed", "problems": problems}   # the set the person confirms is exactly the set selected, or none
    rid = secrets.token_hex(8)
    rec = {"schema": REVIEW_SCHEMA, "id": rid, "console": ckey, "model": model, "operation": operation, "plan": (plan or {}).get("hash"), "run": run,
           "created": _now(), "expires": int(time.time()) + REVIEW_TTL, "items": items}
    rec["digest"] = hashlib.sha256(_canon(rec)).hexdigest(); rec["set_digest"] = BA.save_set_digest(save_set(rec))
    _write_json(os.path.join(_root(console_root), "reviews", rid + ".json"), rec)
    _prune_reviews(console_root)
    total = sum(i["source"]["size"] for i in items); grow = sum(i["source"]["size"] - (i["expect"] or {}).get("size", 0) for i in items)
    return {"ok": True, "review": rid, "digest": rec["digest"], "set_digest": rec["set_digest"], "problems": problems, "bytes": total,
            "peak": max(0, grow) + max(i["source"]["size"] for i in items),
            "items": [{k2: i[k2] for k2 in ("content_sha256", "system", "title", "version_label", "op", "cart_bytes", "routes", "planned")} for i in items]}

def _prune_reviews(console_root: str | None = None):
    d = os.path.join(_root(console_root), "reviews")
    try: names = sorted((os.path.getmtime(os.path.join(d, n)), n) for n in os.listdir(d) if n.endswith(".json") and REVIEW_RE.match(n[:-5]))
    except OSError: return
    for _, n in names[:-16]:
        try: os.remove(os.path.join(d, n))
        except OSError: pass

def review_load(rid, digest=None, console_root: str | None = None) -> dict | None:
    """a reviewed set by its id, exactly as it was made (its digest checked again; digest: the one the person confirmed), still within its
    time; None otherwise"""
    if not isinstance(rid, str) or not REVIEW_RE.match(rid): return None
    rec = _read_json(os.path.join(_root(console_root), "reviews", rid + ".json"))
    if not isinstance(rec, dict) or rec.get("schema") != REVIEW_SCHEMA or rec.get("id") != rid: return None
    body = {k: v for k, v in rec.items() if k not in ("digest", "set_digest")}
    if hashlib.sha256(_canon(body)).hexdigest() != rec.get("digest") or (digest is not None and digest != rec.get("digest")): return None
    if not isinstance(rec.get("expires"), int) or rec["expires"] < time.time(): return None
    return rec

# ---------------- each send, kept on this computer before it is sent (the per-game journal) ----------------
def _send_path(ckey: str, cs: str, console_root: str | None = None) -> str | None:
    if not (SHA_RE.match(str(ckey or "")) and SHA_RE.match(str(cs or ""))): return None
    return os.path.join(_root(console_root), "sends", ckey, cs + ".json")

def send_begin(ckey: str, item: dict, review: str, attempt: str, console_root: str | None = None, set_digest: str | None = None):
    """one game's send, on this computer's disk before anything is sent (raises when it cannot be written: then nothing is sent): which review
    and backup admission (its save set's digest), which attempt, the console's file it expects, this computer's copy of that file (kept) and
    the new file. It stays until both sides are known to hold the same save, or the console is known not to have the new file. An earlier
    attempt whose staging copy may still be on the console is kept as a leftover until a later send cleans it"""
    p = _send_path(ckey, item["content_sha256"], console_root)
    old = _read_json(p) if p else None
    left = list((old or {}).get("leftovers") or []) if isinstance(old, dict) else []
    if isinstance(old, dict) and ATTEMPT_RE.match(str(old.get("attempt") or "")) and old.get("state") == "sending": left.append(old["attempt"])
    _write_json(p, {"schema": SEND_SCHEMA, "console": ckey, "content_sha256": item["content_sha256"], "system": item["system"], "layout": item["layout"], "review": review,
                    "attempt": attempt, "expect": item.get("expect"), "kept": item.get("kept"), "set_digest": set_digest, "ident": item.get("ident"), "new": item["source"],
                    "state": "sending", "leftovers": left[-LEFTOVERS_MAX:], "at": _now()})
    j = _read_json(p)
    if not isinstance(j, dict) or j.get("attempt") != attempt or j.get("state") != "sending": raise OSError("the send could not be kept on this computer")

def send_leftovers(ckey: str, cs: str, console_root: str | None = None) -> list:
    p = _send_path(ckey, cs, console_root); j = _read_json(p) if p else None
    if not isinstance(j, dict) or j.get("schema") != SEND_SCHEMA: return []
    left = [a for a in (j.get("leftovers") or []) if isinstance(a, str) and ATTEMPT_RE.match(a)]
    if j.get("state") == "sending" and ATTEMPT_RE.match(str(j.get("attempt") or "")): left.append(j["attempt"])
    return sorted(set(left))[-LEFTOVERS_MAX:]

def send_end(ckey: str, cs: str, state: str, console_root: str | None = None, cleaned: bool = False):
    """the send's outcome: "committed" (the console holds the new file, read back), "not-sent" (the console's file is as it was; nothing of this
    attempt is left but possibly its staging copy) or "unknown" (kept as sending: the next read of the console settles it)"""
    p = _send_path(ckey, cs, console_root); j = _read_json(p) if p else None
    if not isinstance(j, dict) or j.get("schema") != SEND_SCHEMA or state == "unknown": return
    left = [] if cleaned else list(j.get("leftovers") or [])
    if state == "not-sent" and not cleaned and ATTEMPT_RE.match(str(j.get("attempt") or "")): left.append(j["attempt"])
    if not left:
        try: os.remove(p)
        except OSError: pass
        return
    j.update(state="settled", leftovers=sorted(set(left))[-LEFTOVERS_MAX:], at=_now()); _write_json(p, j)

def reconcile(ckey: str, it: dict, pcv: dict | None = None, console_root: str | None = None) -> str | None:
    """a send whose answer did not come, settled by this read of the console (read only) and this computer's save in use (pcv: pc_save, read
    while its saved games are held): "converged" (the console has the new file and this computer still plays exactly it: recorded as the
    common save), "diverged" (the console has the new file, but this computer's save changed since or cannot be read as the same bytes: both
    kept, and the person is asked), "not-sent" (the console's file is the one the send expected: nothing reached it), "other" (a third file:
    kept as it is and reviewed), None (no send pending, or the console's save could not be read: still unknown). Only "converged" and
    "not-sent" end the pending send: it stays, with its protective copy and the review it was sent for, until both sides agree; nothing is
    sent again by itself"""
    p = _send_path(ckey, it.get("content_sha256"), console_root); j = _read_json(p) if p else None
    if not isinstance(j, dict) or j.get("schema") != SEND_SCHEMA or j.get("state") != "sending": return None
    st = it.get("state")
    if st not in ("ok", "none"): return None
    c = it.get("sha256") if st == "ok" else None; new = (j.get("new") or {}).get("sha256"); exp = (j.get("expect") or {}).get("sha256")
    if c is not None and c == new:
        sv = pcv.get("save") if isinstance(pcv, dict) and pcv.get("ok") else None
        if not sv or sv["sha256"] != new: return "diverged"
        try: ok = record_sent(ckey, j["system"], j["content_sha256"], j["layout"], new, (j.get("new") or {}).get("size"), j.get("review"), sv["generation"], console_root)
        except Exception: ok = False
        if not ok: return None   # (this computer could not record it: still pending; the read's own decision finds both sides the same)
        send_end(ckey, j["content_sha256"], "committed", console_root); return "converged"
    if c == exp:
        send_end(ckey, j["content_sha256"], "not-sent", console_root); return "not-sent"
    return "other"
