"""Which games on a console keep a cartridge save in Classic Cart Studio's shared data folder, and those saves as the console has them
(reads only). Part of Classic Cart Studio: GNU GPL v3 or later.

A game counts only when this program's own installation evidence on the console, read now, proves that Classic Cart Studio's game
player runs it with its saves in /var/lib/ccs/data/saves/<content SHA-256>/cart.sav:
  CCS HOME     the copy the pointer names (pkg/current), its record, its session.json, its MANIFEST.json and its player, and the game's
               file in that copy, each hash equal to the record, read now; the session names the shared saves folder
  Original     an entry of this program's published index whose .desktop file is this program's own (its ownership journal), unchanged,
  Menu         and whose launch line, read as data and never run, is exactly "/bin/sh <copy root>/<copy>/bin/ccs-play <id>" for a copy
               this program recorded (a CCS HOME copy or a games-only copy), with that copy's launcher, player, play/<id>.json and game
               file equal to its record and play/<id>.json naming the same game, system and shared saves folder
Both routes share the data folder's identity (IDENTITY.json): without it, or with another player build's, no game counts. The content
SHA-256 comes from that evidence only: a game file is never read off the console to match a save. Each route also names exactly what that
player runs: the game file's own SHA-256 (the record's, equal to the file read now), the header the session gives it (a NES game whose file
has none) and the core and core build of that copy's player (CCS HOME's and every package copy's MANIFEST.json, a games copy's record); a
copy that does not say is not supported, and a game whose routes name different files, headers or cores is excluded as conflicting. A NES
game on a NES Classic that the console's own emulator runs from the Original Menu keeps its saves in the console's own place: it is listed
as excluded and its saves are never read. Equivalent launches of one game (CCS HOME and an Original Menu entry, or two entries) are one
row. Evidence that is missing, changed, foreign or contradictory excludes the
game with the reason; it never makes another copy eligible.

The saves are read with the console worker's save-state (each save folder and file: a real folder that is root's and only root can
change, its number, a regular file with one name, its owner, size, file number and SHA-256, and whether the game player runs) before and
after the bytes are read; a save that differs between the two, or is read while the game player runs, is not taken, and a save in a
folder that is not root's alone is never read."""
from __future__ import annotations
import base64, hashlib, json, re
from . import ccs_install as CI, hakchi_publish as HP

SAVES_DIR = CI.DATA_DIR + "/saves"; CART = "cart.sav"; SAVE_MAX = 1 << 20   # gp_sram_load's limit: the largest cartridge save the player reads
IDENTITY_FILE = CI.DATA_DIR + "/IDENTITY.json"
SESSION_SCHEMA = "ccs-play-session/1"
PKG_LINK = "/tmp/ccs/pkg"   # where the launcher and CCS HOME's start link the copy they run (console_package.py LAYOUTS["mod"])
LAUNCH_RE = re.compile(r"^/bin/sh (/var/lib/ccs/(?:pkg|games))/([0-9a-f]{16}\.[0-9a-f]{8})/bin/ccs-play ([A-Za-z0-9_-][A-Za-z0-9_.-]{0,63})$")
ROM_RE = re.compile(r"^/tmp/ccs/pkg/roms/([0-9a-f]{64})\.(nes|sfc)$")
SHA_RE = re.compile(r"^[0-9a-f]{64}$")
HDR_RE = re.compile(r"^(?:[0-9a-f]{32})?$")   # the header a session gives a NES game whose file has none (16 bytes), or none
KEYS_MAX = 500   # the most save folders one read takes (View Connected Console reads as many)
BATCH = 32   # keys per save-state request
STOCK_MODELS = HP.NES_EMULATOR_MODELS   # the models whose own emulator runs a NES game from the Original Menu

def _sha(b: bytes) -> str: return hashlib.sha256(b).hexdigest()

def _json(c, path: str, cap: int):
    b = c.read(path, cap) if c.stat(path)["type"] == "file" else None
    if b is None: return None, None
    try: return json.loads(b.decode("utf-8")), _sha(b)
    except (ValueError, UnicodeDecodeError): return None, _sha(b)

def data_identity(c) -> str:
    """the shared data folder's identity, as an install wrote it: "ok" (this player build's saves), "none" (no identity yet: no saves of
    the game player there), "other" (another player build's saves, or a record that cannot be read)"""
    t = c.stat(IDENTITY_FILE)["type"]
    if t == "none": return "none"
    d, _ = _json(c, IDENTITY_FILE, 65536)
    return "ok" if isinstance(d, dict) and d.get("schema") == "ccs-console-data/1" and d.get("state_identity") == CI.STATE_IDENTITY else "other"

def _game_of(sess: dict, gid: str | None = None):
    """the session's games with a proven file in the copy: [(id, content SHA-256, system, title, version_label, rom file in the copy, the
    header the session gives it)]"""
    out = []
    for g in sess.get("games") or []:
        if not isinstance(g, dict) or g.get("unavailable"): continue
        i, cs = str(g.get("id") or ""), str(g.get("content_sha256") or "")
        if gid is not None and i != gid: continue
        m = ROM_RE.match(str(g.get("rom") or "")); snes = g.get("system") == "snes"; hdr = g.get("header_hex") or ""
        if not (HP.PLAY_ID.match(i) and SHA_RE.match(cs) and m and m.group(1) == cs and m.group(2) == ("sfc" if snes else "nes")): continue
        if not (isinstance(hdr, str) and HDR_RE.match(hdr) and not (snes and hdr)): continue
        out.append((i, cs, "snes" if snes else "nes", str(g.get("title") or "")[:200], str(g.get("version_label") or "")[:200], f"roms/{cs}.{m.group(2)}", hdr))
    return out

def _session_ok(sess, mode: str, direct: str | None = None) -> bool:
    return (isinstance(sess, dict) and sess.get("schema") == SESSION_SCHEMA and sess.get("mode") == mode and sess.get("saves_root") == SAVES_DIR
            and (direct is None or sess.get("direct_id") == direct))

CORE_RE = re.compile(r"^[a-z0-9]{1,16}( [0-9a-z.+-]{1,64})?$"); BUILD_RE = re.compile(r"^[0-9A-Za-z.+_-]{1,80}$")
def cores_of(player, system: str):
    """the core and core build a copy's player runs a game of this system with (a MANIFEST.json "player" or a games copy record's): ("fceumm",
    "ac0d00a7+patches.6dcff395"), or None when the copy does not say"""
    if not isinstance(player, dict): return None
    c = (player.get("cores") or {}).get(system) if isinstance(player.get("cores"), dict) else None
    if c is None and system == "nes" and "cores" not in player: c = {"core": player.get("core"), "core_build": player.get("core_build")}
    if not isinstance(c, dict) or not isinstance(c.get("core"), str) or not isinstance(c.get("core_build"), str): return None
    if not CORE_RE.match(c["core"]) or not BUILD_RE.match(c["core_build"]): return None
    return c["core"].split(" ", 1)[0], c["core_build"]

IDENT = ("rom", "header", "core", "core_build")   # what a route says its player runs (the same for every route of one game)
def ident(route: dict) -> dict: return {k: route.get(k) for k in IDENT}
def receives(g) -> bool:
    """every route of the game opens it in a game player its session asks to keep a sent save safe (its start choices and slot loads): only
    such a game is sent a save; one an earlier copy opens is read, never sent to"""
    rs = [r for r in ((g or {}).get("routes") or []) if isinstance(r, dict)]
    return bool(rs) and all(r.get("sync") is True for r in rs)

def resolve(c, dev: dict, recs: dict | None = None) -> dict:
    """the games whose cartridge saves the console's game player keeps in the shared data folder (reads only):
    {"data": data_identity, "games": {content SHA-256: {"content_sha256", "system", "title", "version_label", "routes": [{"route": "home" |
    "menu", "copy", "id", "player": SHA-256 of the copy's player, "sync": the session asks the player to protect a synced save, "rom": the
    game file's SHA-256, "header": the header the session gives it ("": none), "core", "core_build"}]}}, "excluded": [{"content_sha256" |
    "title", "why"}]}. why: stock-emulator (the console's own emulator runs it), not-ours, changed, unsupported, no-record, conflicting,
    no-core (the copy does not say which core and core build its player runs: an earlier games copy until it is installed again), no-data
    (no data identity, or another player build's: no game counts)"""
    recs = recs if recs is not None else CI.read_records(c)
    model = dev.get("model"); games: dict = {}; excluded: list = []
    data = data_identity(c)
    def add(cs, system, title, label, route):
        g = games.get(cs)
        if g is None: games[cs] = {"content_sha256": cs, "system": system, "title": title, "version_label": label, "routes": [route]}; return
        if g["system"] != system or ident(g["routes"][0]) != ident(route): g["conflict"] = True; return
        if not g["title"] and title: g["title"] = title
        if route not in g["routes"]: g["routes"].append(route)
    # CCS HOME: the copy in use
    pst = c.stat(CI.POINTER)["type"]; pb = c.read(CI.POINTER, 64) if pst == "file" else None
    pv = pb.decode("ascii", "replace").strip() if pb is not None else None
    cur = pv if pv and CI.COPY_RE.match(pv) and pv in recs["versions"] and pb == CI.pointer_bytes(pv) else None
    if cur:
        rec = recs["versions"][cur]; files = rec.get("files") or {}; base = f"{CI.PKG_DIR}/{cur}"
        sess, ssha = _json(c, f"{base}/session.json", 4_000_000); man, msha = _json(c, f"{base}/MANIFEST.json", 4_000_000)
        rows = _game_of(sess) if _session_ok(sess, "home") else []
        need = ["bin/ccs-player-armv7"] + [r[5] for r in rows]
        got = CI.hashes_of(c, [f"{base}/{p}" for p in need]) if rows else {}
        player = files.get("bin/ccs-player-armv7")
        ok = (bool(rows) and ssha is not None and files.get("session.json") == ssha and isinstance(player, str) and got.get(f"{base}/bin/ccs-player-armv7") == player
              and msha is not None and msha == rec.get("manifest_sha256") and isinstance(man, dict) and (man.get("player") or {}).get("sha256") == player)
        if not ok and (rows or not _session_ok(sess, "home")): excluded.append({"copy": cur, "why": "changed" if sess is not None else "unsupported"})
        for gid, cs, system, title, label, rel, hdr in rows if ok else ():
            if files.get(rel) != got.get(f"{base}/{rel}") or not isinstance(files.get(rel), str): excluded.append({"content_sha256": cs, "title": title, "why": "changed"}); continue
            core = cores_of(man.get("player"), system)
            if core is None: excluded.append({"content_sha256": cs, "title": title, "why": "no-core"}); continue
            add(cs, system, title, label, {"route": "home", "copy": cur, "id": gid, "player": player, "sync": sess.get("cart_sync") == "console",
                                           "rom": files[rel], "header": hdr, "core": core[0], "core_build": core[1]})
    # the Original Menu: this program's published entries
    hs = CI.hakchi_state(c, recs); idx = hs.get("index")
    if isinstance(idx, dict) and isinstance(idx.get("games"), dict):
        owned = {}
        jb = c.read(HP.JOURNAL, 4_000_000) if c.stat(HP.JOURNAL)["type"] == "file" else None
        for line in HP._sealed_lines(jb, "ccs-ownership/1") or []:
            if line.startswith("file="):
                parts = line[5:].split(" ", 2)
                if len(parts) == 3 and SHA_RE.match(parts[0]): owned[parts[2]] = parts[0]
        bases = idx.get("bases") if isinstance(idx.get("bases"), dict) else {}
        copies: dict = {}   # (root, copy) -> its record's files and the files' hashes now (read once per copy)
        mans: dict = {}     # (root, copy) -> what its player runs each system with (a package copy's MANIFEST.json, read once; a games copy's record)
        for g in idx["games"].values():
            if not isinstance(g, dict) or g.get("status") != "published" or g.get("kind") != "file": continue
            cs, title = str(g.get("content_sha256") or ""), str(g.get("title") or "")[:200]; system = "snes" if g.get("system") == "snes" else "nes"
            ent = g.get("entry") if isinstance(g.get("entry"), dict) else {}; base = bases.get(str(ent.get("base") or "")); ep = str(ent.get("path") or "")
            if not SHA_RE.match(cs) or not isinstance(base, str) or not base or "/" not in ep or ".." in ep.split("/"): continue
            dp = f"{base}/{ep}"
            if dp not in owned or not hs.get("program"): excluded.append({"content_sha256": cs, "title": title, "why": "not-ours"}); continue
            db = c.read(dp, 65536) if c.stat(dp)["type"] == "file" else None
            if db is None or _sha(db) != owned[dp]: excluded.append({"content_sha256": cs, "title": title, "why": "changed"}); continue
            ex = next((l.rstrip("\r")[5:] for l in db.decode("utf-8", "replace").split("\n") if l.startswith("Exec=")), None)   # read as data, never run
            if ex is not None and ex.split(" ", 1)[0] == HP.HAKCHI_NES_EXEC:
                excluded.append({"content_sha256": cs, "title": title, "why": "stock-emulator" if model in STOCK_MODELS and system == "nes" else "unsupported"}); continue
            m = LAUNCH_RE.match(ex or "")
            if not m: excluded.append({"content_sha256": cs, "title": title, "why": "unsupported"}); continue
            root, copy, pid = m.groups()
            rec = (recs["versions"] if root == CI.PKG_DIR else recs["games"]).get(copy)
            if not rec: excluded.append({"content_sha256": cs, "title": title, "why": "no-record"}); continue
            files = rec.get("files") or {}; cbase = f"{root}/{copy}"
            play, psha = _json(c, f"{cbase}/play/{pid}.json", 1_000_000)
            rows = _game_of(play, pid) if _session_ok(play, "direct", pid) and len(play.get("games") or []) == 1 else []
            if not rows or rows[0][1] != cs or rows[0][2] != system: excluded.append({"content_sha256": cs, "title": title, "why": "changed"}); continue
            rel = rows[0][5]; need = ("bin/ccs-play", "bin/ccs-player-armv7", rel)
            if (root, copy) not in copies: copies[(root, copy)] = {}
            have = copies[(root, copy)]; want = [p for p in need if p not in have]
            if want: have.update({p[len(cbase) + 1:]: h for p, h in CI.hashes_of(c, [f"{cbase}/{p}" for p in want]).items()})
            if (psha is None or files.get(f"play/{pid}.json") != psha or any(not isinstance(files.get(p), str) or files.get(p) != have.get(p) for p in need)):
                excluded.append({"content_sha256": cs, "title": title, "why": "changed"}); continue
            if (root, copy) not in mans:
                pl = None
                if root == CI.PKG_DIR:   # a package copy: its MANIFEST.json, the one its record names, for the player the record names
                    man, msha = _json(c, f"{cbase}/MANIFEST.json", 4_000_000)
                    if msha is not None and msha == rec.get("manifest_sha256") and isinstance(man, dict) and (man.get("player") or {}).get("sha256") == files["bin/ccs-player-armv7"]: pl = man.get("player")
                else:                    # a games copy: its record, made with it, for the player it names
                    rp = rec.get("player")
                    if isinstance(rp, dict) and rp.get("sha256") == files["bin/ccs-player-armv7"]: pl = rp
                mans[(root, copy)] = pl
            core = cores_of(mans[(root, copy)], system)
            if core is None: excluded.append({"content_sha256": cs, "title": title, "why": "no-core"}); continue
            add(cs, system, rows[0][3] or title, rows[0][4], {"route": "menu", "copy": copy, "id": pid, "player": files["bin/ccs-player-armv7"], "sync": play.get("cart_sync") == "console",
                                                               "rom": files[rel], "header": rows[0][6], "core": core[0], "core_build": core[1]})
    for cs, g in list(games.items()):
        if g.pop("conflict", False): excluded.append({"content_sha256": cs, "title": g["title"], "why": "conflicting"}); del games[cs]
    if data != "ok":   # no data identity (an installation of the game player always writes one) or another player build's: none counts
        excluded += [{"content_sha256": cs, "title": g["title"], "why": "no-data"} for cs, g in games.items()]; games = {}
    return {"data": data, "games": games, "excluded": excluded}

def save_states(c, keys: list[str]) -> dict:
    """the console worker's save-state for these save folders, in requests of BATCH keys: {"chain", "players", "screen", "keys": {key:
    {"dir", "dir_id", "dir_uid", "dir_safe", "file", "size", "mode", "uid", "gid", "file_id", "sha256", "nlink"}}}; the chain, players and
    screen are the last request's (a game player that starts between two requests is seen by the later one)"""
    out = {"chain": "ok", "players": 0, "keys": {}}
    if not keys: return out | c.save_state([])
    for i in range(0, len(keys), BATCH):
        r = c.save_state(keys[i:i + BATCH])
        out["chain"] = r.get("chain") if out["chain"] == "ok" else out["chain"]; out["players"] = max(out["players"], int(r.get("players") or 0))
        out["screen"] = r.get("screen"); out["keys"].update(r.get("keys") or {})
    return out

STATE_FIELDS = ("dir", "dir_id", "dir_uid", "dir_safe", "file", "size", "mode", "uid", "gid", "file_id", "sha256", "nlink")   # all the same before and after a read
def safe_dir(e: dict) -> bool:
    """a save folder that is a real folder, root's, and only root can change (the console worker's save-state)"""
    return (e.get("dir") == "dir" and type(e.get("dir_uid")) is int and e["dir_uid"] == 0 and e.get("dir_safe") is True and isinstance(e.get("dir_id"), str)
            and e["dir_id"].isdigit())
def plain(e: dict) -> bool:
    """a safe save folder (safe_dir) holding a regular file with one name"""
    return safe_dir(e) and e.get("file") == "file" and type(e.get("nlink")) is int and e["nlink"] == 1

def _read_bytes(c, path: str, size: int) -> bytes | None:
    if size <= 1_000_000: return c.read(path, size)
    buf = bytearray(); off = 0
    while off < size:
        r = c.read_chunk(path, off, min(262144, max(4096, ((size - off + 4095) // 4096) * 4096)))
        if r is None or r["file_size"] != size: return None
        buf += r["data"]; off += len(r["data"])
        if not r["data"]: break
    return bytes(buf[:size]) if off >= size else None

def inventory(c, dev: dict, recs: dict | None = None, cancelled=None) -> dict:
    """the cartridge saves of the games resolve() proves, and of save folders no proven game names (kept apart: "orphans"), as the
    console has them now (reads only). {"ok", "data", "busy": the game player ran, "screen", "items": [{"content_sha256", "system",
    "title", "version_label", "routes", "state": ok | none | busy | unreadable, "why"?, "size"?, "sha256"?}], "orphans": [{"content_sha256",
    "state", ...}], "excluded"}, and the bytes of each ok save under "_bytes" {content SHA-256: bytes} (kept on this computer only)"""
    r = resolve(c, dev, recs); keys = sorted(r["games"]); data: dict = {}
    if r["data"] != "ok" and not keys:
        return {"ok": True, "data": r["data"], "busy": False, "items": [], "orphans": [], "excluded": r["excluded"], "_bytes": {}}
    folders = []
    if c.stat(SAVES_DIR)["type"] == "dir":
        folders = [n for n in c.listdir(SAVES_DIR) if SHA_RE.match(n)][:KEYS_MAX]
    orphans = sorted(set(folders) - set(keys))
    allk = keys + orphans
    before = save_states(c, allk)
    if before.get("chain") == "none":   # no saves folder yet (no game of the player has started here since an earlier installation): no save
        return {"ok": True, "data": r["data"], "busy": int(before.get("players") or 0) > 0, "chain": "none", "screen": before.get("screen"),
                "items": [dict(r["games"][k], state="none") for k in keys], "orphans": [], "excluded": r["excluded"], "_bytes": {}}
    if before.get("chain") != "ok":
        return {"ok": True, "data": r["data"], "busy": False, "chain": before.get("chain"), "items": [dict(g, state="unreadable", why="folder") for g in (r["games"][k] for k in keys)],
                "orphans": [], "excluded": r["excluded"], "_bytes": {}}
    busy = int(before.get("players") or 0) > 0
    read: dict = {}
    for k in allk:
        if cancelled and cancelled(): raise InterruptedError("canceled")
        e = (before["keys"] or {}).get(k) or {}
        if busy or e.get("dir") != "dir" or e.get("file") != "file" or not plain(e): continue
        if e.get("uid") != 0 or not isinstance(e.get("size"), int) or e["size"] > SAVE_MAX or not SHA_RE.match(str(e.get("sha256") or "")): continue
        b = _read_bytes(c, f"{SAVES_DIR}/{k}/{CART}", e["size"])
        if b is not None and len(b) == e["size"] and _sha(b) == e["sha256"]: read[k] = b
    after = save_states(c, sorted(read)) if read else {"players": before.get("players"), "keys": {}}
    busy = busy or int(after.get("players") or 0) > 0
    def state_of(k):
        e = (before["keys"] or {}).get(k) or {}; a = (after["keys"] or {}).get(k) or {}
        if e.get("dir") == "none": return {"state": "none"}
        if e.get("dir") == "dir" and e.get("file") == "none": return {"state": "none"} if safe_dir(e) else {"state": "unreadable", "why": "owner"}
        if busy: return {"state": "busy"}
        if e.get("dir") != "dir" or e.get("file") != "file" or e.get("nlink") != 1: return {"state": "unreadable", "why": "not-plain"}
        if e.get("uid") != 0 or not plain(e): return {"state": "unreadable", "why": "owner"}
        if not isinstance(e.get("size"), int) or e["size"] > SAVE_MAX: return {"state": "unreadable", "why": "too-large"}
        if k not in read: return {"state": "unreadable", "why": "read"}
        if any(a.get(f) != e.get(f) for f in STATE_FIELDS): return {"state": "unreadable", "why": "changed"}
        return {"state": "ok", "size": e["size"], "sha256": e["sha256"]}
    items = [dict(r["games"][k], **state_of(k)) for k in keys]
    orph = [dict({"content_sha256": k}, **state_of(k)) for k in orphans]
    orph = [o for o in orph if o["state"] != "none" and ((before["keys"] or {}).get(o["content_sha256"]) or {}).get("file") != "none"]   # (a folder without a save is no save)
    good = {i["content_sha256"] for i in items + orph if i["state"] == "ok"}
    return {"ok": True, "data": r["data"], "busy": busy, "screen": before.get("screen"), "items": items, "orphans": orph, "excluded": r["excluded"],
            "_bytes": {k: b for k, b in read.items() if k in good}}

def b64(b: bytes) -> str: return base64.b64encode(b).decode("ascii")
