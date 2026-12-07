"""Personal games and the local console-management library — companion-side, PC-only, read-only towards Hakchi.

Personal entries (Add Your Own Game): the user's file is treated as untrusted input — ZIP members checked for traversal, links,
encryption, duplicate names and compression ratio before reading, each copied in 1 MB pieces while it is identified (no size or count
limit; memory stays bounded), refused when it holds more or less data than declared or the drive lacks the space, only ROM members
considered, nothing is ever executed. The original file is never modified;
a managed copy is kept under reports/personal/files so the collection keeps working if the original moves. Identity: SHA-256 of the file,
SHA-256 of the headerless content (what the Studio's inventory keys on); an exact content match means "this is a known version" and the
known entry is used instead of creating a personal one. Detected metadata (iNES header fields, compatibility rule) is stored apart from
the user's own metadata (title, version label, description, year, publisher, artwork).

Local library (Load Existing Collection → Games already on this computer): reads config\\config.json, games_originals\\ and games\\ of the
configured Hakchi tree, hashes every custom game's ROM, matches by content hash, reports checked state, missing files and ownership.
Nothing is written to the tree."""
from __future__ import annotations
import os, sys, json, hashlib, zlib, zipfile, time, shutil, re, secrets
HERE = os.path.dirname(os.path.abspath(__file__)); PIPE = os.path.normpath(os.path.join(HERE, "..", "rom-pipeline")); sys.path.insert(0, PIPE)
from common import PROJECT, REPORTS, DB_PATH, detect_format, SITE_ROOT, DATA_ROOT, site_path, data_path
from catalog import compat
import hakchi_inspect as hi

PERSONAL_DIR = os.environ.get("CCS_PERSONAL_DIR") or data_path("personal"); FILES_DIR = os.path.join(PERSONAL_DIR, "files"); ART_DIR = os.path.join(PERSONAL_DIR, "art"); INDEX = os.path.join(PERSONAL_DIR, "index.json")
LIB_FILES_DIR = os.path.join(PERSONAL_DIR, "library"); LIB_STORE = os.path.join(PERSONAL_DIR, "library-store.json")   # managed copies of files whose bytes are known versions
ROM_EXT = (".nes", ".unh", ".unif", ".bin", ".rom", ".fds"); INCOMING = os.path.join(PERSONAL_DIR, "incoming")   # files being copied in
MAX_RATIO = 400                  # per ZIP member: refuses decompression bombs (the rule .ccs packages use); not a size limit
CHUNK = 1 << 20; SPACE_MARGIN = 64 * 1024 * 1024
NES_MAGIC = b"NES\x1a"

def load_index() -> dict:
    return json.load(open(INDEX, encoding="utf-8")) if os.path.exists(INDEX) else {"version": 1, "entries": {}}

def save_index(idx: dict):
    os.makedirs(PERSONAL_DIR, exist_ok=True); tmp = INDEX + ".tmp"; json.dump(idx, open(tmp, "w", encoding="utf-8"), indent=1, ensure_ascii=False); os.replace(tmp, INDEX)

# A header replacement writes the new revision to a file of its own (<id>.<first 16 of its SHA-256>.nes), records it in JOURNAL first, and
# only then commits the index; the earlier copy stays until that commit lists it under "cleanup". At every point a reopened library
# uses one complete revision whose file and index agree: recover_replacements() keeps a committed change and removes an uncommitted one.
JOURNAL = os.path.join(PERSONAL_DIR, "replace-journal.json")
import threading; _REV_LOCK = threading.RLock()   # (the backend answers requests on several threads)
def _same_path(a: str, b: str) -> bool: return bool(a and b) and os.path.normcase(os.path.abspath(a)) == os.path.normcase(os.path.abspath(b))
def _in_files(p: str) -> bool: return bool(p) and _same_path(os.path.dirname(os.path.abspath(p)), FILES_DIR)
def _referenced(idx: dict, path: str) -> bool: return any(_same_path(e.get("managed_copy") or "", path) for e in idx["entries"].values())

def _journal_write(j: dict):
    os.makedirs(PERSONAL_DIR, exist_ok=True); tmp = JOURNAL + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f: json.dump(j, f, indent=1)
    os.replace(tmp, JOURNAL)

def _tidy(idx: dict) -> dict:
    """Remove the earlier copies a committed change listed (idx["cleanup"]): only files in the personal files folder that no entry uses.
    A file that cannot be removed now stays listed and is tried again later."""
    was = list(idx.get("cleanup") or []); left = []
    for q in was:
        if not _in_files(q) or _referenced(idx, q): continue
        try:
            if os.path.exists(q): os.remove(q)
        except OSError: left.append(q)
    if left != was:
        if left: idx["cleanup"] = left
        else: idx.pop("cleanup", None)
        save_index(idx)
    return idx

def _retire(idx: dict, old_path, new_path: str):
    """list the earlier copy for removal in the same index commit that stops naming it"""
    if old_path and not _same_path(old_path, new_path): idx["cleanup"] = list(dict.fromkeys((idx.get("cleanup") or []) + [old_path]))

def _new_revision(eid: str, ident: dict, tmp: str, old: dict, commit):
    """Write an entry's new file to a path of its own, recorded in the journal first; commit(new_path) changes and saves the index. Any
    failure settles back to the earlier revision (recover_replacements); the earlier copy goes only after the commit."""
    ext = ".nes" if ident["format"] != "headerless" else ".unh"
    new_path = os.path.join(FILES_DIR, f"{eid}.{ident['file_sha256'][:16]}{ext}"); os.makedirs(FILES_DIR, exist_ok=True)
    _journal_write({"schema": "ccs-personal-revision/1", "entry": eid, "old_path": old.get("managed_copy") or "", "old_sha256": old.get("file_sha256") or "",
                    "new_path": new_path, "new_sha256": ident["file_sha256"], "at": time.strftime("%Y-%m-%dT%H:%M:%S")})
    try:
        _place(tmp, new_path, ident["file_sha256"], replace=True); commit(new_path)
    except BaseException:
        try: recover_replacements()
        except Exception: pass
        raise
    try: recover_replacements()   # committed: the journal goes, then the earlier copy
    except OSError: pass          # (what is left is settled at the next start)
    return new_path

def recover_replacements() -> dict:
    """Settle a header replacement that stopped part way (the app closed, or a write failed). Its journal names the new revision's file:
    when the index already uses that file, the change was committed; otherwise the index still names the complete earlier revision and the
    new file is removed. Then the earlier copies a committed change listed are removed. A journal that cannot be read is left as it is."""
    with _REV_LOCK: return _recover()

def _recover() -> dict:
    out = {"journal": None}
    if os.path.exists(JOURNAL):
        try:
            with open(JOURNAL, encoding="utf-8") as f: j = json.load(f)
        except (OSError, ValueError): j = None
        if not isinstance(j, dict): out["journal"] = "unreadable"
        else:
            idx = load_index(); e = idx["entries"].get(str(j.get("entry") or "")) or {}; np = str(j.get("new_path") or "")
            if _same_path(e.get("managed_copy") or "", np) and e.get("file_sha256") == j.get("new_sha256"): out["journal"] = "committed"
            else:
                if _in_files(np) and not _referenced(idx, np) and os.path.exists(np): os.remove(np)
                out["journal"] = "rolled back"
            os.remove(JOURNAL)
    if os.path.exists(INDEX): _tidy(load_index())
    return out

def sha256(b: bytes) -> str: return hashlib.sha256(b).hexdigest()

def parse_header(b: bytes) -> dict:
    """iNES / NES 2.0 header fields, only when the magic is present. Never guessed."""
    if len(b) < 16 or b[:4] != NES_MAGIC: return {}
    f6, f7, f8, f9 = b[6], b[7], b[8], b[9]; nes2 = (f7 & 0x0C) == 0x08
    mapper = (f6 >> 4) | (f7 & 0xF0); sub = 0; prg = b[4] * 16384; chr_ = b[5] * 8192
    if nes2:
        mapper |= (f8 & 0x0F) << 8; sub = f8 >> 4
        if (f9 & 0x0F) != 0x0F: prg = ((f9 & 0x0F) << 8 | b[4]) * 16384
        if (f9 >> 4) != 0x0F: chr_ = ((f9 >> 4) << 8 | b[5]) * 8192
    mirroring = "four-screen" if f6 & 0x08 else ("vertical" if f6 & 0x01 else "horizontal")
    if mapper == 30:   # UNROM 512 reads its two layout bits its own way (boards/unrom512.c; nesdev.org/wiki/UNROM_512): bit 3 with bit 0 set is
        #                four-screen, bit 3 alone is one-screen switched by the game, and submapper 3 switches horizontal/vertical itself
        mirroring = "switchable" if sub == 3 else ("horizontal", "vertical", "one-screen", "four-screen")[(f6 & 0x01) | ((f6 & 0x08) >> 2)]
    return {"format": "NES 2.0" if nes2 else "iNES", "mapper": mapper, "submapper": sub, "prg": prg, "chr": chr_, "mirroring": mirroring, "battery": bool(f6 & 0x02), "trainer": bool(f6 & 0x04), "header_hex": b[:16].hex()}

def _rm(p: str):
    try: os.remove(p)
    except OSError: pass

def _zip_roms(z: zipfile.ZipFile, path: str) -> list:
    """The ROM members of a ZIP, checked before anything is read: safe names, no links, no encryption, no duplicate names, a plausible
    compression ratio. An unsafe archive raises ValueError and nothing from it is used. There is no size or member-count limit."""
    out, seen = [], set()
    for m in z.infolist():
        name = m.filename.replace("\\", "/")
        if m.is_dir() or os.path.splitext(name)[1].lower() not in ROM_EXT: continue
        if name.startswith("/") or ".." in name.split("/") or (len(name) > 1 and name[1] == ":"): raise ValueError(f"The ZIP file contains an unsafe path ({name[:80]}), so it was not used.")
        if (m.external_attr >> 16) & 0o170000 == 0o120000: raise ValueError(f"The ZIP file contains a link ({name[:80]}), so it was not used.")
        if m.flag_bits & 0x1: raise ValueError(f"{os.path.basename(path)} is password-protected, so it was not opened.")
        if name.lower() in seen: raise ValueError(f"The ZIP file lists {name[:80]} more than once, so it was not used.")
        if m.file_size and (m.compress_size == 0 or m.file_size / m.compress_size > MAX_RATIO): raise ValueError(f"{name[:80]} has an unsafe compression ratio, so the ZIP file was not opened.")
        seen.add(name.lower()); out.append(m)
    return out

def _candidates(path: str, single: bool = False):
    """Yield (open function, declared size, display file name, note) for every ROM in a file: the file itself, or each ROM member of a ZIP.
    single: the file must hold exactly one ROM (Add Your Own Game, Locate). Untrusted input rules apply; nothing is read here."""
    if not os.path.isfile(path): raise ValueError("The file was not found. Choose it again.")
    if os.path.islink(path): raise ValueError("Links to files are not accepted. Choose the game file itself.")
    ext = os.path.splitext(path)[1].lower()
    if ext == ".zip":
        try: z = zipfile.ZipFile(path)
        except (zipfile.BadZipFile, OSError, ValueError): raise ValueError(f"{os.path.basename(path)} is not a readable ZIP file (it may be damaged).")
        with z:
            roms = _zip_roms(z, path)
            if not roms: raise ValueError("The ZIP file has no game file (.nes, .unh, .bin or .fds) in it.")
            if single and len(roms) > 1: raise ValueError("The ZIP file holds more than one game file. Use Add Games from Files to add them all, or extract the one you want.")
            for m in roms: yield (lambda m=m: z.open(m)), m.file_size, os.path.basename(m.filename.replace("\\", "/")), f"from archive {os.path.basename(path)}"
        return
    if ext in (".7z", ".rar"): raise ValueError("7z and RAR files are not supported. Extract the game file first.")
    if ext not in ROM_EXT: raise ValueError(f"This is an unsupported file type ({ext or 'no extension'}). Choose an NES game file or a ZIP file.")
    yield (lambda: open(path, "rb")), os.path.getsize(path), os.path.basename(path), ""

def spool(open_fn, declared: int, fname: str, cancel=lambda: False) -> tuple[str, dict]:
    """Copy one ROM into a temporary file under the personal folder while identifying it, 1 MB at a time (memory stays bounded whatever
    its size). Refuses more or less data than declared (a decompression bomb stops at its declared size) and a drive without the space.
    Returns (temporary path, identity as identify_bytes gives it); the caller adopts or removes the file."""
    from ccs_package import IdentityHasher
    os.makedirs(INCOMING, exist_ok=True)
    try: free = shutil.disk_usage(INCOMING).free
    except OSError: free = None
    if free is not None and declared + SPACE_MARGIN > free: raise ValueError(f"There isn't enough free space on this computer to add {fname}. Free up some space, then try again.")
    tmp = os.path.join(INCOMING, f"{os.getpid()}-{threading.get_ident()}-{time.time_ns()}.part"); h = IdentityHasher(); n = 0
    try:
        with open_fn() as src, open(tmp, "wb") as out:
            while True:
                if cancel(): raise ValueError("Canceled.")
                b = src.read(min(CHUNK, declared - n + 1))
                if not b: break
                n += len(b)
                if n > declared: raise ValueError(f"{fname} holds more data than its archive declares, so it was not used.")
                h.update(b); out.write(b)
        if n != declared: raise ValueError(f"{fname} ended early (the file is damaged or changed while it was read).")
        got = h.finish()
        if got["size"] - (16 if got["magic"] else 0) < MIN_CONTENT: raise ValueError("The file is too small to be an NES game file.")
    except (zipfile.BadZipFile, zlib.error, EOFError, NotImplementedError):
        _rm(tmp); raise ValueError(f"{fname} is damaged or uses an unsupported compression, so it was not used.")
    except BaseException:
        _rm(tmp); raise
    hdr = parse_header(got["head"]) if got["magic"] else {}
    return tmp, {"format": "NES2.0" if hdr.get("format") == "NES 2.0" else ("iNES" if hdr else "headerless"), "file_sha256": got["sha256"], "file_size": got["size"],
                 "content_sha256": got["content_sha256"], "content_size": got["content_size"], "content_crc32": f"{got['content_crc32']:08X}", "header": hdr}

def _file_sha(p: str) -> str:
    h = hashlib.sha256()
    with open(p, "rb") as f:
        for b in iter(lambda: f.read(CHUNK), b""): h.update(b)
    return h.hexdigest()

def _place(tmp: str, managed: str, sha: str, replace: bool = False):
    """Move a spooled file to its managed path after checking it again; an identical existing copy is kept (deduplicated)."""
    if not replace and os.path.exists(managed) and _file_sha(managed) == sha: _rm(tmp); return
    if _file_sha(tmp) != sha: _rm(tmp); raise ValueError("The copy saved on this computer did not match the original, so it was not kept. Try again.")
    os.replace(tmp, managed)

def _spool_one(path: str) -> tuple[str, dict, str, str]:
    g = _candidates(path, single=True)
    try: open_fn, declared, fname, note = next(g); tmp, ident = spool(open_fn, declared, fname)
    finally: g.close()
    return tmp, ident, fname, note

MIN_CONTENT = 8192   # no NES program is smaller than one 8 KiB bank; anything smaller is not a game file
UNH_WHY = ("has no NES header, and its contents are not a game Classic Cart Studio knows, so the cartridge hardware it needs cannot be "
           "determined. Use the .nes file with its header")
def known_header(content_sha256: str) -> str:
    """the recorded iNES header of an Included Games build or a known build (site included/index.json, ccs-included/1 or /2) of exactly this
    content, else "" (never guessed from a name)"""
    try: idx = json.load(open(site_path("included", "index.json"), encoding="utf-8"))
    except (OSError, ValueError): return ""
    for g in list(idx.get("games") or []) + list(idx.get("known_builds") or []):
        h = str(g.get("header_hex") or "")
        if g.get("content_sha256") == content_sha256 and re.fullmatch(r"4e45531a[0-9a-f]{24}", h): return h
    return ""
def version_known(version_id: str) -> bool: return version_id in _lib()["by_id"]
def identify_bytes(data: bytes) -> dict:
    if len(data) - (16 if data[:4] == NES_MAGIC else 0) < MIN_CONTENT: raise ValueError("The file is too small to be an NES game file.")
    fmt = detect_format(data)
    if fmt == "unknown":
        fmt = "iNES" if data[:4] == NES_MAGIC else "headerless"
    hdr = parse_header(data) if data[:4] == NES_MAGIC else {}
    content = data[16:] if hdr else data
    if hdr and hdr.get("trainer"): content = data[16 + 512:]
    return {"format": "NES2.0" if hdr.get("format") == "NES 2.0" else ("iNES" if hdr else "headerless"), "file_sha256": sha256(data), "file_size": len(data), "content_sha256": sha256(content), "content_size": len(content),
            "content_crc32": f"{zlib.crc32(content) & 0xFFFFFFFF:08X}", "header": hdr}

def match_known(content_sha256: str) -> dict | None:
    """Exact content match in the Studio's inventory → the known version (never a title-string guess)."""
    lib = _lib()
    v = lib["by_sha"].get(content_sha256)
    return {"version_id": v["id"], "name": v["name"], "title": lib["titles"][v["title_id"]]["title"], "title_id": v["title_id"], "curated": v["curated"]} if v else None

_LIB = None
def _lib():
    global _LIB
    if _LIB is None:
        p = site_path("library.json")
        lib = json.load(open(p, encoding="utf-8")) if os.path.exists(p) else {"titles": [], "versions": []}
        pays = lib.get("payloads") or {}
        for v in lib["versions"]: v["content_sha256"] = (pays.get(v["sha256"]) or {}).get("content_sha256") or v["sha256"]   # headered payloads: match by the bytes after the header too
        _LIB = {"titles": {t["id"]: t for t in lib["titles"]}, "by_sha": {}, "by_id": {v["id"]: v for v in lib["versions"]}, "by_norm": {}}
        for v in lib["versions"]: _LIB["by_sha"].setdefault(v["content_sha256"], v); _LIB["by_sha"].setdefault(v["sha256"], v)
        for t in lib["titles"]: _LIB["by_norm"].setdefault(re.sub(r"[^a-z0-9]+", " ", t["title"].lower()).strip(), []).append(t["id"])
    return _LIB

def probable_relatives(name: str) -> list:
    """Titles whose normalized name equals the file's name stem — reported separately, never used as an exact match."""
    stem = re.sub(r"\s*\(.*?\)|\s*\[.*?\]", "", os.path.splitext(name)[0]); key = re.sub(r"[^a-z0-9]+", " ", stem.lower()).strip()
    lib = _lib(); return [{"title_id": tid, "title": lib["titles"][tid]["title"], "curated": lib["titles"][tid]["curated"]} for tid in lib["by_norm"].get(key, [])][:5]

def ingest(path: str, origin: str = "file", local_code: str = "", local_name: str = "") -> dict:
    """Identify a user file; return either {'known': ...} (exact content match) or the new/updated personal entry (managed copy made)."""
    tmp, ident, fname, note = _spool_one(path)
    return adopt(tmp, ident, fname, path, note, origin, local_code, local_name)

def adopt(tmp: str, ident: dict, fname: str, src: str, note: str, origin: str = "file", local_code: str = "", local_name: str = "") -> dict:
    """Keep a spooled ROM: an exact content match becomes the known version's library copy, anything else a personal entry. The temporary
    file is always consumed (moved into place or removed)."""
    try:
        known = match_known(ident["content_sha256"])
        if known: return {"known": known, "identity": ident, "file_name": fname, "note": note, "library_copy": keep_known_copy(known["version_id"], tmp, ident, fname, src, note), "content_sha256": ident["content_sha256"]}
        return _personal_entry(tmp, ident, fname, src, note, origin, local_code, local_name)
    finally: _rm(tmp)

def _personal_entry(tmp: str, ident: dict, fname: str, src: str, note: str, origin: str, local_code: str, local_name: str) -> dict:
    hdr = ident["header"]
    if not hdr:   # F2: a headerless file is usable only when its exact content's header is known
        kh = known_header(ident["content_sha256"])
        if kh: hdr = parse_header(bytes.fromhex(kh)); hdr["header_hex"] = kh
        elif origin == "file": raise ValueError(f"{fname} {UNH_WHY}.")   # Add ROM Files and Locate; a restore keeps a backup's exact files as before
    det = {"title": re.sub(r"\s*\(.*?\)|\s*\[.*?\]", "", os.path.splitext(fname)[0]).strip() or fname, **{k: hdr.get(k) for k in ("mapper", "submapper", "prg", "chr", "mirroring", "battery", "header_hex")}}
    if hdr:
        cp = compat({"title": det["title"], "mapper": hdr["mapper"], "four_screen": hdr["mirroring"] == "four-screen", "licensed": "unknown", "cart_system": "", "mesen_system": "", "mesen_mapper": None, "cart_board": ""})
        det.update(emulator=cp["recommended_emulator"], core=cp["core"], launch_command=cp["launch_command"], compat_notes=cp["compat_notes"], compat_confidence=cp["compat_confidence"])
    else: det.update(emulator="unknown", core="", launch_command="", compat_notes="no header: the game file's mapper is unknown, so it cannot be prepared for the console", compat_confidence="none")
    with _REV_LOCK:
        idx = load_index(); eid = "p_" + ident["content_sha256"][:16]; os.makedirs(FILES_DIR, exist_ok=True)
        ext = ".nes" if ident["format"] != "headerless" else ".unh"; old = idx["entries"].get(eid, {})
        def entry(managed: str) -> dict:
            return {"id": eid, "origin": old.get("origin") or origin, "added": old.get("added") or time.strftime("%Y-%m-%dT%H:%M:%S"), "file_name": fname, "source_path": src, "note": note, "format": ident["format"], "file_sha256": ident["file_sha256"], "file_size": ident["file_size"],
                    "content_sha256": ident["content_sha256"], "content_size": ident["content_size"], "content_crc32": ident["content_crc32"], "managed_copy": managed, "detected": det, "user": old.get("user") or {"title": local_name or det["title"], "version_label": "", "description": "", "year": "", "publisher": "", "art": _kept_art(eid)},
                    "local_code": local_code or old.get("local_code", ""), "relatives": probable_relatives(fname), "identity": "personal"}
        if old.get("file_sha256") and old["file_sha256"] != ident["file_sha256"]:   # the same game with another file: a new revision, never written over the kept one
            def commit(np: str):
                idx["entries"][eid] = entry(np); _retire(idx, old.get("managed_copy"), np); save_index(idx)
            _new_revision(eid, ident, tmp, old, commit)
            e = load_index()["entries"][eid]; return {"entry": public(e), "content_sha256": ident["content_sha256"]}
        managed = old["managed_copy"] if _in_files(old.get("managed_copy") or "") else os.path.join(FILES_DIR, eid + ext)
        _place(tmp, managed, ident["file_sha256"])
        e = entry(managed); idx["entries"][eid] = e; save_index(idx); return {"entry": public(e), "content_sha256": ident["content_sha256"]}

def load_store() -> dict:
    return json.load(open(LIB_STORE, encoding="utf-8")) if os.path.exists(LIB_STORE) else {}

def save_store(st: dict):
    os.makedirs(PERSONAL_DIR, exist_ok=True); tmp = LIB_STORE + ".tmp"; json.dump(st, open(tmp, "w", encoding="utf-8"), indent=1, ensure_ascii=False); os.replace(tmp, LIB_STORE)

def keep_known_copy(version_id: str, tmp: str, ident: dict, fname: str, src: str, note: str) -> dict:
    """A known version imported by the user: keep ONE managed copy per version (deduplicated by content hash) so the collection can be prepared
    without the development payload store. The original file is never modified. Returns the store record."""
    st = load_store(); rec = st.get(version_id)
    if rec and os.path.isfile(rec["path"]) and rec.get("content_sha256") == ident["content_sha256"] and rec.get("file_sha256") and _file_sha(rec["path"]) == rec["file_sha256"]:   # the kept copy is still the file it was (a changed one is replaced)
        rec["seen"] = rec.get("seen", 1) + 1; st[version_id] = rec; save_store(st); return dict(rec, reused=True)
    os.makedirs(LIB_FILES_DIR, exist_ok=True); ext = ".nes" if ident["format"] != "headerless" else ".unh"; managed = os.path.join(LIB_FILES_DIR, version_id + ext)
    _place(tmp, managed, ident["file_sha256"], replace=True)
    rec = {"version_id": version_id, "path": managed, "format": ident["format"], "file_sha256": ident["file_sha256"], "content_sha256": ident["content_sha256"], "file_size": ident["file_size"], "source_name": fname, "source_archive": os.path.basename(src) if note else "", "added": time.strftime("%Y-%m-%dT%H:%M:%S"), "seen": 1}
    st[version_id] = rec; save_store(st); return dict(rec, reused=False)

def public(e: dict) -> dict:
    """What the page sees (no absolute paths beyond the managed copy's existence)."""
    out = {k: v for k, v in e.items() if k not in ("managed_copy", "source_path")}
    out["file_present"] = bool(e.get("managed_copy") and os.path.exists(e["managed_copy"])); out["source_folder"] = os.path.basename(os.path.dirname(e.get("source_path") or "")); return out

def relink(entry_id: str, path: str) -> dict:
    idx = load_index(); e = idx["entries"].get(entry_id)
    if not e: raise ValueError("That game is no longer among your own games.")
    tmp, ident, fname, note = _spool_one(path)
    try:
        if ident["content_sha256"] != e["content_sha256"]: raise ValueError("This is a different game file than the one this game was added with, so nothing was changed.")
        if e.get("file_sha256") and ident["file_sha256"] != e["file_sha256"]:   # the same game with another header: a replacement, reviewed as one
            raise ValueError("This file has the same game with a different header, so nothing was changed. To use it, choose Replace with Rebuilt File.")
        os.makedirs(FILES_DIR, exist_ok=True); managed = e.get("managed_copy") or os.path.join(FILES_DIR, entry_id + (".nes" if ident["format"] != "headerless" else ".unh"))
        _place(tmp, managed, ident["file_sha256"], replace=True)
    finally: _rm(tmp)
    e["managed_copy"] = managed; e["source_path"] = path; e["file_name"] = fname; save_index(idx); return {"entry": public(e)}

def locate_exact(entry_id: str, path: str, content_sha256: str) -> dict:
    """Locate for a game a collection names by its exact content when this computer has no record of it yet (Codex v1p4 F2): the chosen
    file is kept only when its content IS that game, the way Add ROM Files keeps it (a known Game Library version's managed copy, else a
    personal entry); anything else changes nothing."""
    if not re.fullmatch(r"[0-9a-f]{64}", content_sha256 or "") or entry_id != "p_" + content_sha256[:16]: raise ValueError("That game is no longer among your own games.")
    tmp, ident, fname, note = _spool_one(path)
    if ident["content_sha256"] != content_sha256: _rm(tmp); raise ValueError("This is a different game file than the one the collection names, so nothing was changed.")
    return adopt(tmp, ident, fname, path, note)

def update_user(entry_id: str, user: dict) -> dict:
    idx = load_index(); e = idx["entries"].get(entry_id)
    if not e: raise ValueError("That game is no longer among your own games.")
    allowed = ("title", "version_label", "description", "year", "publisher"); edited = set(e["user"].get("edited") or [])
    for k in allowed:
        if k in user:
            v = str(user[k])[:200]
            if v != e["user"].get(k, ""): edited.add(k)   # a field the person changed: never replaced by a package's details
            e["user"][k] = v
    e["user"]["edited"] = sorted(edited); save_index(idx); return {"entry": public(e)}

def set_art(entry_id: str, path: str) -> dict:
    from PIL import Image
    idx = load_index(); e = idx["entries"].get(entry_id)
    if not e: raise ValueError("That game is no longer among your own games.")
    if (Image.MAX_IMAGE_PIXELS or 0) < 200_000_000: Image.MAX_IMAGE_PIXELS = 200_000_000   # no file-size limit (N3.1); only the decompression-bomb ceiling
    os.makedirs(ART_DIR, exist_ok=True); im = Image.open(path); im.verify(); im = Image.open(path)
    if im.width * im.height > 200_000_000: raise ValueError("The image is too large (more than 200 million pixels).")
    im = im.convert("RGB"); im.thumbnail((480, 640)); out = os.path.join(ART_DIR, entry_id + ".jpg"); im.save(out, "JPEG", quality=88)
    e["user"]["art"] = "personal/art/" + entry_id + ".jpg"; e["user"]["edited"] = sorted(set(e["user"].get("edited") or []) | {"art"}); save_index(idx); return {"entry": public(e)}

# ------------------------------------------------------------------ details and artwork from .ccs packages
# Merge policy, field by field (title, version_label, description, year, publisher, artwork):
#   1. a field the person edited here (update_user / set_art; listed in user.edited) is never changed;
#   2. otherwise a local value that is a real description is kept: the first real value wins, so a second package or collection with
#      other details for the same game changes nothing;
#   3. an empty value, or an automatic one (the game id, a package ROM file name, the title derived from the file name it was added
#      with), is replaced by the incoming value when that is a real description; automatic incoming values are ignored;
#   4. artwork is set only when the game has none (or its file is gone); an image already kept for this game is used first.
# Identity (content hashes, the id) and detection (header fields, compatibility) are never touched. Incoming text is untrusted: control
# and formatting characters are removed and each field is bounded; images are checked and re-encoded as a JPEG thumbnail.
META_LIMITS = {"title": 120, "version_label": 160, "description": 4000, "year": 8, "publisher": 80}
PERSONAL_ID = re.compile(r"^p_[0-9a-f]{16}$")
ART_MAX_PIXELS = 40_000_000

def _clean_text(v, field: str) -> str:
    import unicodedata
    if not isinstance(v, (str, int)) or isinstance(v, bool): return ""
    keep = "\n" if field == "description" else ""
    s = "".join(c for c in str(v).replace("\r\n", "\n").replace("\t", " ") if c in keep or unicodedata.category(c) not in ("Cc", "Cf", "Cs", "Co"))
    return s.strip()[:META_LIMITS[field]].strip()

def _auto_title(t: str, e: dict) -> bool:
    from ccs_package import generic_text
    t = str(t or "").strip(); det = str((e.get("detected") or {}).get("title") or "").strip(); stem = re.sub(r"\s*\(.*?\)|\s*\[.*?\]", "", os.path.splitext(str(e.get("file_name") or ""))[0]).strip()
    return generic_text(t) or t == e.get("id") or (bool(det) and t == det) or (bool(stem) and t == stem)

def _art_file(entry_id: str) -> str: return os.path.join(ART_DIR, entry_id + ".jpg")
def _kept_art(entry_id: str) -> str: return "personal/art/" + entry_id + ".jpg" if os.path.isfile(_art_file(entry_id)) else ""

def thumb(data: bytes) -> bytes | None:
    """a package's or backup's image as the JPEG thumbnail this computer keeps (checked, re-encoded in memory); None when not usable
    (not a JPEG/PNG, too large, damaged)"""
    from PIL import Image
    from ccs_package import MAX_ART
    if not isinstance(data, (bytes, bytearray)) or not data or len(data) > MAX_ART: return None
    import io
    try:
        with Image.open(io.BytesIO(data)) as im:
            if im.format not in ("JPEG", "PNG") or im.width * im.height > ART_MAX_PIXELS: return None
            im.verify()
        with Image.open(io.BytesIO(data)) as im:
            im = im.convert("RGB"); im.thumbnail((480, 640)); out = io.BytesIO(); im.save(out, "JPEG", quality=88); return out.getvalue()
    except Exception: return None

def keep_art(entry_id: str, data: bytes) -> str:
    """Store a package's artwork for a personal game id as personal/art/<id>.jpg (a checked, re-encoded thumbnail). An image already kept
    for that id is never replaced. Returns the relative path, or "" when the image was not usable (not a JPEG/PNG, too large, damaged)."""
    if not PERSONAL_ID.match(entry_id or ""): raise ValueError("Artwork can be kept only for a personal game.")
    if _kept_art(entry_id): return _kept_art(entry_id)
    b = thumb(data)
    if not b: return ""
    try:
        os.makedirs(ART_DIR, exist_ok=True); tmp = _art_file(entry_id) + f".{os.getpid()}.tmp"
        with open(tmp, "wb") as f: f.write(b)
    except OSError: return ""
    os.replace(tmp, _art_file(entry_id)); return "personal/art/" + entry_id + ".jpg"

# The person's own edits in a Studio backup: user.edited names the fields the person chose here (a blank one is a deliberate
# clear). Studio backups carry it; ordinary packages and collection files never use it (their details merge as in rule 3 above).
EDITABLE = ("title", "version_label", "description", "year", "publisher", "art")
def portable_edits(user) -> dict | None:
    """The person's own edits a backup's personal record names, strictly checked: user.edited must be a list of distinct names from
    EDITABLE and each edited text field's value text (or absent: blank). {"fields": {field: cleaned text, "" included}, "art": bool};
    None when it names none; ValueError when the list or a value is not valid (the edits are then not used, the details still are)."""
    if not isinstance(user, dict) or user.get("edited") is None: return None
    ed = user["edited"]
    if not isinstance(ed, list) or len(ed) > len(EDITABLE) or not all(isinstance(x, str) and x in EDITABLE for x in ed) or len(set(ed)) != len(ed):
        raise ValueError("its record of the person's own edits is damaged")
    fields = {}
    for f in ed:
        if f == "art": continue
        v = user.get(f)
        if v is not None and not isinstance(v, str): raise ValueError("an edited value in it is not text")
        fields[f] = _clean_text(v or "", f)
    return {"fields": fields, "art": "art" in ed} if ed else None

def _free(f: str, cur: str, e: dict) -> bool:
    """rule 3: this computer's value is empty or automatic, so a real incoming value may take its place"""
    from ccs_package import generic_text
    return _auto_title(cur, e) if f == "title" else (not cur.strip() or (f == "version_label" and generic_text(cur)))

def plan_details(e: dict, meta: dict, edits: dict | None = None, replace: bool = False) -> tuple[dict, dict]:
    """The merge policy above on a COPY of a personal game's details (artwork apart); nothing is written. edits (portable_edits): each
    field the backup's person chose is taken where this computer's value is empty or automatic (a blank one too) and marked as edited here;
    this computer's own edit or real value is kept unless replace. Returns (new user, {field: "added" | "marked" | "replaced" | "kept"})."""
    from ccs_package import generic_text
    u = dict(e.get("user") or {}); edited = set(u.get("edited") or []); out = {}; ex = (edits or {}).get("fields") or {}
    for f in META_LIMITS:
        cur = str(u.get(f) or "")
        if f in ex:
            v = ex[f]
            if v == cur:
                if f not in edited: edited.add(f); out[f] = "marked"
            elif f in edited:
                if replace: u[f] = v; out[f] = "replaced"
                else: out[f] = "kept"
            elif _free(f, cur, e): u[f] = v; edited.add(f); out[f] = "added"
            elif replace: u[f] = v; edited.add(f); out[f] = "replaced"
            else: out[f] = "kept"
            continue
        v = _clean_text((meta or {}).get(f), f)
        if not v or generic_text(v) or v == e.get("id") or f in edited: continue
        if _free(f, cur, e) and v != cur: u[f] = v; out[f] = "added"
    if ex and edited != set(u.get("edited") or []): u["edited"] = sorted(edited)
    return u, out

def merge_metadata(entry_id: str, meta: dict, art: bytes | None = None, edits: dict | None = None) -> dict:
    """Apply a package's (or a collection's kept) details to a personal game under the merge policy above. edits: a Studio backup's own
    edits kept with a collection (portable_edits; keep-current: never over an edit or a real value here). {"entry", "changed": [fields]}"""
    if not PERSONAL_ID.match(entry_id or ""): raise ValueError("Details can be merged only into a personal game.")
    idx = load_index(); e = idx["entries"].get(entry_id)
    if not e: raise ValueError("That game is not among your own games on this computer.")
    u, out = plan_details(e, meta, edits); changed = [f for f in META_LIMITS if out.get(f) in ("added", "marked")]; edited = set(u.get("edited") or [])
    if "art" not in edited and not (u.get("art") and os.path.isfile(os.path.join(ART_DIR, os.path.basename(str(u["art"]))))):
        kept = _kept_art(entry_id); rel = kept or (keep_art(entry_id, art) if art else "")
        if rel:
            u["art"] = rel; changed.append("art")
            if edits and edits.get("art") and not kept: u["edited"] = sorted(edited | {"art"})   # the backup's own chosen image, now kept here
    if changed: e["user"] = u; save_index(idx)
    return {"entry": public(e), "changed": changed}

def add_copy(tmp: str, ident: dict, fname: str, src: str, note: str) -> dict:
    """A Full Studio Backup's ROM file: added only where this computer does not have it. Nothing already here changes: an existing game's
    details, its record and its file stay exactly as they are (a managed copy that is missing is put back at the record's own path in
    this computer's own folders); a new game gets a new record (automatic details; the restore's transaction applies the backup's).
    The temporary file is always consumed. {"known" | "entry", "state": "added" | "present" | "file_added" | "different"}"""
    try:
        known = match_known(ident["content_sha256"])
        if known:
            rec = load_store().get(known["version_id"])
            if not isinstance(rec, dict): return {"known": known, "state": "added", "library_copy": keep_known_copy(known["version_id"], tmp, ident, fname, src, note)}
            return {"known": known, "state": _fill_copy(tmp, rec.get("path"), rec.get("content_sha256") == ident["content_sha256"], ident, LIB_FILES_DIR)}
        eid = "p_" + ident["content_sha256"][:16]; e = load_index()["entries"].get(eid)
        if not isinstance(e, dict): return dict(_personal_entry(tmp, ident, fname, src, note, "package", "", ""), state="added")
        return {"entry": public(e), "state": _fill_copy(tmp, e.get("managed_copy"), e.get("content_sha256") == ident["content_sha256"], ident, FILES_DIR)}
    finally: _rm(tmp)

def _fill_copy(tmp: str, path, same: bool, ident: dict, folder: str) -> str:
    if not same or not isinstance(path, str) or not path: return "different"
    if os.path.exists(path): return "present" if _file_sha(path) == ident["file_sha256"] else "different"
    if os.path.normcase(os.path.dirname(os.path.abspath(path))) != os.path.normcase(os.path.abspath(folder)): return "different"   # never a place outside this computer's own folders
    os.makedirs(folder, exist_ok=True); _place(tmp, path, ident["file_sha256"]); return "file_added"

# ------------------------------------------------------------------ Replace with a Rebuilt File: a newer build of one of the person's own games
# The chosen file is read again in full every time (never a cached copy, a file name, a size or a timestamp): a rebuild at the same path with
# the same length but other bytes is a different file. The review says what changes before anything does; the person confirms it; only then
# is the managed copy replaced. "header": the same game content with another header (the game keeps its entry); "payload": other game
# content (a new entry carries the old one's details, every collection is moved to it, and the old managed copy is removed); "known": the
# rebuilt file is a Game Library version (the collections are moved to that version). A file identical to the kept one changes nothing.
REPLACE_TTL = 600
PENDING: dict = {}
def _header_words(h: dict) -> dict:
    if not h: return {"format": "no header"}
    return {"format": h.get("format"), "mapper": h.get("mapper"), "submapper": h.get("submapper"), "prg_bytes": h.get("prg"), "chr_bytes": h.get("chr"),
            "mirroring": h.get("mirroring"), "battery": h.get("battery"), "trainer": h.get("trainer")}

def _side(file_name: str, file_size: int, file_sha: str, content_sha: str, content_size: int, hdr: dict) -> dict:
    return {"file_name": file_name, "file_bytes": int(file_size), "file_sha256": file_sha, "content_sha256": content_sha, "content_bytes": int(content_size), "header": _header_words(hdr)}

def _drop_pending():
    now = time.time()
    for k in [k for k, v in PENDING.items() if now - v["at"] > REPLACE_TTL]: _rm(PENDING.pop(k)["tmp"])

def replace_review(entry_id: str, path: str) -> dict:
    """Read the chosen file now, identify it, and say what replacing the game's kept file with it would change. Nothing is changed; the
    review's token is used by replace_apply (once, within REPLACE_TTL seconds)."""
    _drop_pending(); recover_replacements()
    idx = load_index(); e = idx["entries"].get(entry_id)
    if not e: raise ValueError("That game is no longer among your own games.")
    if e.get("replaced_by"): raise ValueError("This game was already replaced by a rebuilt file. Use that game instead.")
    tmp, ident, fname, note = _spool_one(path)
    try:
        old_hdr = parse_header(bytes.fromhex(e["detected"]["header_hex"])) if (e.get("detected") or {}).get("header_hex") else {}
        old = _side(e.get("file_name") or "", e.get("file_size") or 0, e.get("file_sha256") or "", e.get("content_sha256") or "", e.get("content_size") or 0, old_hdr)
        new = _side(fname, ident["file_size"], ident["file_sha256"], ident["content_sha256"], ident["content_size"], ident["header"])
        known = match_known(ident["content_sha256"])
        if ident["file_sha256"] == e.get("file_sha256"): kind = "same"
        elif known: kind = "known"
        elif ident["content_sha256"] == e.get("content_sha256"): kind = "header"
        else: kind = "payload"
        if kind == "payload" and not ident["header"] and not known_header(ident["content_sha256"]): raise ValueError(f"{fname} {UNH_WHY}.")
        new_id = entry_id if kind in ("same", "header") else (known["version_id"] if known else "p_" + ident["content_sha256"][:16])
        title = (e.get("user") or {}).get("title") or (e.get("detected") or {}).get("title") or fname
        changes = []
        if kind == "same": changes.append("The chosen file is exactly the file this game already uses: nothing would change.")
        else:
            if ident["file_size"] == e.get("file_size"): changes.append("The chosen file is the same size as the kept one, but its bytes differ.")
            if kind == "header": changes.append("The game's program and graphics are the same; only its 16-byte header differs: " + (", ".join(f"{k} {old['header'].get(k)} → {new['header'].get(k)}" for k in new["header"] if old["header"].get(k) != new["header"].get(k)) or "its unused bytes") + ".")
            if kind == "payload": changes.append("The game's program or graphics differ: this is a rebuilt game. Your collections use the rebuilt file instead, with this game's title, details and picture.")
            if kind == "known": changes.append(f"The chosen file is a version in the Game Library ({known['name']}): your collections use that version instead.")
            changes.append("The file this game used is removed from Classic Cart Studio's own copies; your original file is never changed.")
            changes.append("Saved games made with the earlier file stay as they are; a game whose program changed may not load them.")
            changes.append("A console gets the rebuilt file only when you install the collection on it again; Install on Console shows it as replaced in its review.")
        token = None
        if kind != "same":   # (an identical file has nothing to apply: its copy goes now)
            for k in [k for k, v in PENDING.items() if v["entry"] == entry_id]: _rm(PENDING.pop(k)["tmp"])   # one open review per game
            token = secrets.token_hex(12)
            PENDING[token] = {"at": time.time(), "entry": entry_id, "tmp": tmp, "ident": ident, "fname": fname, "path": path, "note": note, "kind": kind, "known": known, "new_id": new_id,
                              "old_file_sha256": e.get("file_sha256") or "", "old_managed": e.get("managed_copy") or ""}
            tmp = None
        return {"token": token, "kind": kind, "title": title, "old_id": entry_id, "new_id": new_id, "old": old, "new": new,
                "same_path": os.path.normcase(os.path.abspath(path)) == os.path.normcase(os.path.abspath(e.get("source_path") or "")), "known": known, "changes": changes}
    finally:
        if tmp: _rm(tmp)

def replace_cancel(token: str) -> dict:
    """the person closed the review: its copy goes now"""
    p = PENDING.pop(str(token or ""), None)
    if p: _rm(p["tmp"])
    return {"cancelled": bool(p)}

def replace_apply(token: str) -> dict:
    """Make the change a review described (its token, once). The kept file is checked again against the identity the review read."""
    _drop_pending()
    p = PENDING.pop(str(token or ""), None)
    if not p: raise ValueError("This review is no longer current. Choose the rebuilt file again.")
    _REV_LOCK.acquire()
    try:
        recover_replacements()
        idx = load_index(); e = idx["entries"].get(p["entry"])
        if not e or e.get("replaced_by"): raise ValueError("That game changed since the review. Choose the rebuilt file again.")
        mc = e.get("managed_copy") or ""   # the kept file is still the one the review described
        moved = (mc or p["old_managed"]) and not _same_path(mc, p["old_managed"])
        if (e.get("file_sha256") or "") != p["old_file_sha256"] or moved or (mc and os.path.exists(mc) and _file_sha(mc) != p["old_file_sha256"]):
            raise ValueError("That game changed since the review. Choose the rebuilt file again.")
        if _file_sha(p["tmp"]) != p["ident"]["file_sha256"]: raise ValueError("The copy read for the review changed. Choose the rebuilt file again.")
        ident, kind, now = p["ident"], p["kind"], time.strftime("%Y-%m-%dT%H:%M:%S")
        if kind == "same": return {"kind": "same", "old_id": e["id"], "new_id": e["id"], "entry": public(e)}
        step = {"at": now, "kind": kind, "from_file_sha256": e.get("file_sha256"), "from_file_bytes": e.get("file_size"), "to_file_sha256": ident["file_sha256"], "to_file_bytes": ident["file_size"]}
        if kind == "header":   # a new revision under the journal: the kept file stays until the index names the new one
            hdr = ident["header"]; det = dict(e.get("detected") or {})
            det.update({k: hdr.get(k) for k in ("mapper", "submapper", "prg", "chr", "mirroring", "battery", "header_hex")})
            if hdr:
                cp = compat({"title": det.get("title") or "", "mapper": hdr["mapper"], "four_screen": hdr["mirroring"] == "four-screen", "licensed": "unknown", "cart_system": "", "mesen_system": "", "mesen_mapper": None, "cart_board": ""})
                det.update(emulator=cp["recommended_emulator"], core=cp["core"], launch_command=cp["launch_command"], compat_notes=cp["compat_notes"], compat_confidence=cp["compat_confidence"])
            prev = dict(e)
            def commit(np: str):
                e.update(managed_copy=np, source_path=p["path"], file_name=p["fname"], note=p["note"], format=ident["format"], file_sha256=ident["file_sha256"], file_size=ident["file_size"], detected=det,
                         replacements=(e.get("replacements") or []) + [step])
                _retire(idx, prev.get("managed_copy"), np); save_index(idx)
            _new_revision(e["id"], ident, p["tmp"], prev, commit)
            e = load_index()["entries"][e["id"]]; return {"kind": kind, "old_id": e["id"], "new_id": e["id"], "entry": public(e)}
        if kind == "known":
            lc = keep_known_copy(p["known"]["version_id"], p["tmp"], ident, p["fname"], p["path"], p["note"])
            idx = load_index(); e = idx["entries"][p["entry"]]; e["replaced_by"] = p["known"]["version_id"]; e["replacements"] = (e.get("replacements") or []) + [step]; save_index(idx)
            return {"kind": kind, "old_id": e["id"], "new_id": p["known"]["version_id"], "known": p["known"], "library_copy": lc}
        r = _personal_entry(p["tmp"], ident, p["fname"], p["path"], p["note"], e.get("origin") or "file", e.get("local_code", ""), "")
        idx = load_index(); e = idx["entries"][p["entry"]]; n = idx["entries"][r["entry"]["id"]]
        u = dict(e.get("user") or {})
        if u.get("art") and os.path.isfile(_art_file(e["id"])) and not os.path.isfile(_art_file(n["id"])):
            os.makedirs(ART_DIR, exist_ok=True); shutil.copyfile(_art_file(e["id"]), _art_file(n["id"]))
        u["art"] = _kept_art(n["id"]) or u.get("art", ""); n["user"] = u
        n["replaces"] = list(dict.fromkeys((n.get("replaces") or []) + (e.get("replaces") or []) + [e["id"]])); n["replacements"] = (e.get("replacements") or []) + [step]
        e["replaced_by"] = n["id"]; save_index(idx)
        return {"kind": kind, "old_id": e["id"], "new_id": n["id"], "entry": public(n)}
    finally: _REV_LOCK.release(); _rm(p["tmp"])

def finish_replacement(entry_id: str) -> dict:
    """After the collections use the rebuilt file: the replaced entry and its managed copy go (only an entry a replacement marked)."""
    recover_replacements(); idx = load_index(); e = idx["entries"].get(entry_id)
    if not e: return {"removed": None}
    if not e.get("replaced_by"): raise ValueError("That game was not replaced, so it was kept.")
    return remove(entry_id, delete_copy=True)

def remove(entry_id: str, delete_copy: bool = False) -> dict:
    """The index stops naming the game first (listing its copy for removal in the same commit); then the copy goes. A copy that cannot be
    removed now stays listed and is removed later (recover_replacements)."""
    with _REV_LOCK:
        idx = load_index(); e = idx["entries"].pop(entry_id, None)
        if not e: raise ValueError("That game is no longer among your own games.")
        mc = e.get("managed_copy") or ""
        if delete_copy and mc: _retire(idx, mc, "")
        save_index(idx); left = _tidy(load_index()).get("cleanup") or []
        return {"removed": entry_id, "copy_deleted": bool(delete_copy) and not (os.path.exists(mc) or mc in left)}

# ------------------------------------------------------------------ local console-management library (read-only)
def read_local_library(root: str) -> dict:
    """Everything Hakchi would list in the NES collection: factory games (checked or not), custom games with content identity, match and file state."""
    eff = hi.effective_collection(root); cust = hi.hakchi_customs(root); orig = hi.hakchi_originals(root)
    lib = _lib(); entries = []
    for code, v in cust.items():
        d = os.path.join(root, "games", code); roms = [f for f in os.listdir(d) if f.lower().endswith((".nes", ".unh", ".fds"))]
        rec = {"code": code, "name": v["name"], "checked": code in eff["customs_enabled"], "managed": v["managed"], "file_present": bool(roms), "exec": v["exec"], "emulator": "RetroArch" if "/bin/km_" in v["exec"] or "retroarch" in v["exec"].lower() else "kachikachi"}
        if roms:
            data = open(os.path.join(d, roms[0]), "rb").read()
            try: ident = identify_bytes(data)
            except ValueError as e: rec.update(file_name=roms[0], format="unknown", file_sha256=sha256(data), content_sha256=sha256(data), content_size=len(data), match=None, unreadable=str(e)); entries.append(rec); continue
            rec.update(file_name=roms[0], format=ident["format"], file_sha256=ident["file_sha256"], content_sha256=ident["content_sha256"], content_size=ident["content_size"], header=ident["header"])
            if (ident["header"] or {}).get("mapper") == 30 and rec["emulator"] == "kachikachi":   # set to Nintendo's emulator, which cannot run it
                rec["notice"] = "This game needs CCS’s player. Nintendo’s built-in NES emulator does not support its cartridge type."
            k = lib["by_sha"].get(ident["content_sha256"]); rec["match"] = {"version_id": k["id"], "name": k["name"], "title": lib["titles"][k["title_id"]]["title"], "title_id": k["title_id"], "curated": k["curated"]} if k else None
            mk = os.path.join(d, "nes-classic-catalog.json")
            if os.path.exists(mk):
                try: rec["marker"] = json.load(open(mk, encoding="utf-8"))
                except Exception: rec["marker"] = None
        else: rec["match"] = None
        entries.append(rec)
    return {"root": root, "config_exists": eff["config_exists"], "config_sha256": eff["config_sha256"], "factory": [{"code": c, "name": orig[c]["name"], "checked": c in eff["originals_enabled"]} for c in sorted(orig)],
            "factory_checked": eff["originals_enabled"], "customs": entries, "customs_checked": eff["customs_enabled"], "summary": {"factory_total": len(orig), "factory_checked": len(eff["originals_enabled"]), "custom_total": len(entries), "custom_checked": len(eff["customs_enabled"]),
            "matched": sum(1 for e in entries if e.get("match")), "unmatched": sum(1 for e in entries if not e.get("match") and e["file_present"]), "missing_files": sum(1 for e in entries if not e["file_present"]), "managed_by_studio": sum(1 for e in entries if e["managed"])},
            "baseline": {"captured": time.strftime("%Y-%m-%dT%H:%M:%S"), "originals_enabled": eff["originals_enabled"], "customs_enabled": eff["customs_enabled"], "config_sha256": eff["config_sha256"]}}

def adopt_unmatched(root: str, library: dict) -> list:
    """Create personal entries (managed copies) for unmatched custom games whose ROM file exists; returns the public entries."""
    out = []
    for e in library["customs"]:
        if e.get("match") or not e["file_present"]: continue
        d = os.path.join(root, "games", e["code"]); r = ingest(os.path.join(d, e["file_name"]), origin="local-library", local_code=e["code"], local_name=e["name"])
        if "entry" in r: out.append(r["entry"])
    return out

# ------------------------------------------------------------------ bulk import (Add Games from Files): asynchronous, cancellable, deduplicated
import threading
JOBS: dict = {}
def _ingest_bytes(data: bytes, fname: str, src: str, note: str, origin: str = "file") -> dict:
    """ROM bytes already in memory (kept for callers that have them): the same path as a file, through a temporary copy."""
    import io
    tmp, ident = spool(lambda: io.BytesIO(data), len(data), fname)
    return adopt(tmp, ident, fname, src, note, origin)

def collect_paths(items: list[str]) -> list[str]:
    out = []
    for it in items:
        if os.path.isdir(it):
            for d, dirs, files in os.walk(it):
                dirs[:] = [x for x in dirs if not x.startswith(".")]
                for f in files:
                    if os.path.splitext(f)[1].lower() in ROM_EXT + (".zip",): out.append(os.path.join(d, f))
        elif os.path.isfile(it): out.append(it)
    return sorted(set(out))

def start_import(items: list[str], origin: str = "file") -> str:
    paths = collect_paths(items); jid = "imp_" + hashlib.sha256((str(time.time()) + "|".join(paths[:5])).encode()).hexdigest()[:12]
    job = {"id": jid, "started": time.strftime("%Y-%m-%dT%H:%M:%S"), "total": len(paths), "done": 0, "canceled": False, "finished": False, "current": "", "known": 0, "known_new_copies": 0, "personal": 0, "personal_new": 0, "duplicates": 0, "errors": [], "ids": [], "items": [], "seen_contents": set()}
    JOBS[jid] = job
    def run():
        for p in paths:
            if job["canceled"]: break
            job["current"] = os.path.basename(p)
            try:
                for open_fn, declared, fname, note in _candidates(p):   # every ROM of a ZIP, one at a time (an unsafe ZIP is refused as a whole)
                    if job["canceled"]: break
                    try:
                        tmp, ident = spool(open_fn, declared, fname, cancel=lambda: job["canceled"])
                        if ident["content_sha256"] in job["seen_contents"]: _rm(tmp); job["duplicates"] += 1; job["items"].append({"file": os.path.basename(p), "member": fname, "result": "duplicate (same bytes already imported in this run)"}); continue
                        job["seen_contents"].add(ident["content_sha256"])
                        r = adopt(tmp, ident, fname, p, note, origin)
                    except Exception as e:   # one damaged or unsuitable member does not stop the rest of its ZIP
                        if job["canceled"]: break
                        job["errors"].append({"file": os.path.basename(p), "member": fname, "error": str(e)[:160]}); job["items"].append({"file": os.path.basename(p), "member": fname, "result": "error: " + str(e)[:120]}); continue
                    job["ids"].append(r["known"]["version_id"] if "known" in r else r["entry"]["id"])   # every game this import verified (Add ROM Files adds them all)
                    if "known" in r:
                        job["known"] += 1; job["known_new_copies"] += 0 if r["library_copy"].get("reused") else 1
                        job["items"].append({"file": os.path.basename(p), "member": fname, "result": "known: " + r["known"]["name"], "version_id": r["known"]["version_id"], "title": r["known"]["title"], "curated": r["known"]["curated"], "reused": r["library_copy"].get("reused")})
                    else:
                        job["personal"] += 1; job["personal_new"] += 0 if r["entry"].get("origin") and r["entry"].get("added") and r["entry"]["added"] < job["started"] else 1
                        job["items"].append({"file": os.path.basename(p), "member": fname, "result": "personal: " + (r["entry"]["user"].get("title") or fname), "personal_id": r["entry"]["id"]})
            except Exception as e:
                job["errors"].append({"file": os.path.basename(p), "error": str(e)[:160]}); job["items"].append({"file": os.path.basename(p), "member": "", "result": "error: " + str(e)[:120]})
            job["done"] += 1
        job["finished"] = True; job["current"] = ""
    threading.Thread(target=run, daemon=True).start(); return jid

def job_status(jid: str) -> dict | None:
    j = JOBS.get(jid)
    if not j: return None
    out = {k: v for k, v in j.items() if k not in ("seen_contents", "items")}; out["items"] = j["items"][-400:]; out["unique_contents"] = len(j["seen_contents"]); return out

def cancel_job(jid: str) -> bool:
    j = JOBS.get(jid)
    if not j: return False
    j["canceled"] = True; return True

def locate_version(version_id: str, path: str) -> dict:
    """Locate Game File for a known version that has no file on this computer: accept the chosen file only when its content hash IS that
    version (exact identity; never a substitute), then keep a managed copy."""
    lib = _lib(); v = lib["by_id"].get(version_id)
    if not v: raise ValueError("This game version is not in the Game Library.")
    for open_fn, declared, fname, note in _candidates(path):
        try: tmp, ident = spool(open_fn, declared, fname)
        except ValueError as e:
            if "free space" in str(e): raise
            continue   # a member that is not a ROM; the others are still checked
        try:
            if ident["content_sha256"] == v.get("content_sha256", v["sha256"]) or ident["file_sha256"] == v["sha256"]:
                return {"version_id": version_id, "name": v.get("name"), "library_copy": keep_known_copy(version_id, tmp, ident, fname, path, note)}
        finally: _rm(tmp)
    raise ValueError(f"The chosen file is not this version ({v.get('name', version_id)}), so it was not used.")
