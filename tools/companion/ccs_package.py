r"""Classic Cart Studio collection packages (.ccs): the complete, portable form of a collection, on the website and in the Windows app.

Format (CCS-FORMAT.md beside this file is the specification): a ZIP archive (stored or deflate entries, no encryption; ZIP64 whenever
needed) containing
  ccs-manifest.json   {"format": "classic-cart-studio-package", "schema": "ccs-package/2", "kind": "collection", "created", "app",
                       "summary": {...}, "files": [{"path", "sha256", "size", "kind", ...}], "roms": {"included": [...]}}
  collection.json     the schema-4 collection with the Studio record in "ccs_collection" (every game id in "sel", exact versions,
                      personal entries, loadouts, HOME settings)
  roms/<id>.nes|.unh|.sfc|.smc  exactly one ROM file per game in ccs_collection.sel (exact bytes; NES: .nes with an iNES header,
                      .unh without; Super NES: .smc with a copier's 512-byte header, .sfc without)
  art/<id>.jpg|.png   thumbnails of the collection's own artwork (personal games, replaced covers)
  README.txt          what the file is and how to open it
Every packaged file is listed in the manifest with its SHA-256 and size; nothing else may be in the archive.

Game identity (a file's system is recognized by its content, never its name): NES: a ROM's content is the file without its 16-byte
iNES header (and without a 512-byte trainer when the header declares one); content_sha256 = SHA-256 of the content. A library version
id is content_sha256[:16]; a personal id is "p_" + content_sha256[:16]. Super NES: the content is the cartridge image (the file without
a copier's 512-byte header); a Super NES Game Library version id is the first 16 hex digits of its reference SHA-1 (whole file or image),
a personal id "p_" + content_sha256[:16]; its records say "game_system": "snes" and carry the image's SHA-1 (payload_sha1). An NES
game's records name no system, as before.
A package is complete and exact: every game has its ROM and every ROM is the exact version its id names. Placeholder ids (games whose
file is unknown) cannot be packaged. There is no package size, ROM size or game count limit; ROM entries are streamed (hashing while
copying), so multi-gigabyte packages never sit in memory. Only the two JSON files are parsed in memory (bounded at 1 GB each).

Reading treats the package as untrusted input: entry names are checked (no absolute paths, drive letters, backslashes, '.', '..',
control characters; only the known paths), duplicates, links, encryption and unknown compression methods are refused, a compression
ratio above 400:1 is refused (decompression bombs), decompression stops at each entry's declared size, every listed file must be present
and match its size and checksum, and every ROM must be the exact version of its game id. Nothing in a package is ever executed. ROM files
are only stored after the user accepts them, after the WHOLE package has been verified, into the Studio's managed stores (personal.py),
where each file is identified by its own content hash: exact versions only, never a substitute.
This module never uses the network."""
from __future__ import annotations
import hashlib, json, os, re, stat, time, zipfile, zlib
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
import startup_picture, platform_ids, rom_identity

FORMAT = "classic-cart-studio-package"; SCHEMA = "ccs-package/2"; MANIFEST = "ccs-manifest.json"; KIND = "collection"
MEDIA_TYPE = "application/vnd.classiccartstudio.collection+zip"
MAX_JSON = 1024 ** 3          # ccs-manifest.json and collection.json are parsed in memory (shown to people as 1.07 GB: fmt_size)
MAX_RATIO = 400               # decompression-bomb guard (per entry)
CHUNK = 1 << 20
NES_MAGIC = b"NES\x1a"
LIB_ID = re.compile(r"^[0-9a-f]{16}$"); PERSONAL_ID = re.compile(r"^p_[0-9a-f]{16}$")
ROM_RE = re.compile(r"^roms/((?:p_)?[0-9a-f]{16})\.(nes|unh|sfc|smc)$"); SNES_EXT = ("sfc", "smc"); HEX40 = re.compile(r"^[0-9a-f]{40}$"); ART_RE = re.compile(r"^art/[A-Za-z0-9_.-]{1,96}\.(jpg|png)$")
HEX64 = re.compile(r"^[0-9a-f]{64}$")
FIXED = {MANIFEST: "manifest", "collection.json": "collection", "README.txt": "readme"}
# Full Studio Backup (kind "studio", the same format): studio.json instead of collection.json, every listed game's ROM as above, and the
# Windows app's saved progress and custom content as plain hashed files. Released readers refuse this kind ("not a collection package").
KIND_STUDIO = "studio"; STUDIO_SCHEMA = "ccs-studio-archive/1"; KINDS = (KIND, KIND_STUDIO)
PROG_RE = re.compile(r"^progress/[0-9a-f]{64}/(cart\.sav|slot[1-4]\.ccsstate|last-used\.json|continue\.ccsstate|game\.json|slot-names\.json|cart-set-aside-[0-9]{1,20}(-[0-9]{1,3})?\.sav)$")
CUSTOM_RE = re.compile(r"^custom/[A-Za-z0-9_.-]{1,64}(/[A-Za-z0-9_.-]{1,96}){0,3}$")
FIXED_STUDIO = {MANIFEST: "manifest", "studio.json": "studio", "README.txt": "readme"}
README = T("studio.package.classic_cart_studio_collection_package_ccs")
README_STUDIO = T("studio.package.classic_cart_studio_full_studio_backup")

class PackageError(ValueError):
    """A plain, user-facing reason. `details` carries structured lists (missing, mismatched, unidentified) for the API."""
    def __init__(self, msg: str, **details):
        super().__init__(msg); self.details = details

# ---------------- identity ----------------
def is_identity_id(gid: str) -> bool:
    return isinstance(gid, str) and bool(LIB_ID.match(gid) or PERSONAL_ID.match(gid))

def id_matches(gid: str, content_sha256: str) -> bool:
    """True when the content hash IS the game id (library: content_sha256[:16]; personal: "p_" + content_sha256[:16])."""
    if not isinstance(content_sha256, str) or not HEX64.match(content_sha256): return False
    return gid == content_sha256[:16] or gid == "p_" + content_sha256[:16]

class IdentityHasher:
    """Streams a ROM file's bytes; computes the file SHA-256 and the content SHA-256 the game player checks, for the game system the bytes
    are (rom_identity): a file with an iNES header is NES, its content the bytes after the header and trainer, exactly as
    personal.identify_bytes does (a header is present when the file starts with NES<1A> and is at least 16 bytes long). Any other file is
    SNES only when its bytes are a Super NES Game Library version or carry a structurally plausible Super NES cartridge header; its content
    is the cartridge image without a copier's 512-byte header (a file 512 bytes longer than a multiple of 1,024), the player's own rule
    (gp_util.c gp_rom_load). Every other file is NES without a header, as before. finish() also gives "system" ("nes" | "snes") and, for
    SNES, "snes": {payload_sha1 (the reference SHA-1 it matched, else the image's), ids (the library ids its bytes are), known_id, title,
    copier, header}."""
    def __init__(self):
        self.file = hashlib.sha256(); self.content = hashlib.sha256(); self.size = 0; self.content_size = 0; self.crc = 0; self.head = b""
        self._pre = bytearray(); self._skip = None; self._pos = 0; self.magic = False; self._id = None
    def update(self, b: bytes):
        if not b: return
        if self._skip is None:
            self._pre += b
            if len(self._pre) < 16: return
            self._start(bytes(self._pre[:16])); b = bytes(self._pre); self._pre = bytearray()
        if self._id is not None: self._id.update(b); return
        self.file.update(b); self.size += len(b); self._feed(b)
    def _start(self, head: bytes):
        self.head = head; self.magic = head[:4] == NES_MAGIC
        self._skip = (16 + (512 if len(head) >= 16 and head[6] & 0x04 else 0)) if self.magic and len(head) >= 16 else 0
        if not self.magic: self._id = rom_identity.Identifier()   # no iNES header: which system the bytes are is decided at the end
    def _feed(self, b: bytes):   # b starts at file offset self._pos
        start = self._pos; self._pos += len(b)
        if self._pos > self._skip:
            part = b[max(0, self._skip - start):]; self.content.update(part); self.content_size += len(part); self.crc = zlib.crc32(part, self.crc)
    def finish(self) -> dict:
        if self._skip is None:   # shorter than 16 bytes: never a header (identify_bytes needs 16 bytes)
            b = bytes(self._pre); self._pre = bytearray(); self._start(b[:16])
            if self._id is not None: self._id.update(b)
            else: self.file.update(b); self.size += len(b); self._feed(b)
        if self._id is None:
            return {"sha256": self.file.hexdigest(), "content_sha256": self.content.hexdigest(), "size": self.size, "content_size": self.content_size,
                    "headered": self._skip > 0, "magic": self.magic, "content_crc32": self.crc & 0xFFFFFFFF, "head": self.head, "system": "nes"}
        h = self._id.finish(); r = rom_identity.identify(h)
        out = {"sha256": h["file_sha256"], "size": h["size"], "headered": False, "magic": False, "head": self.head}
        if r["system"] != "snes":
            out.update(content_sha256=h["nes_content_sha256"], content_size=h["nes_content_size"], content_crc32=int(h["nes_content_crc32"], 16), system="nes"); return out
        cop = h["size"] % 1024 == rom_identity.COPIER and "copier_sha1" in h   # the player's image: without a copier's 512 bytes
        sha, size, crc, sha1 = (h["copier_sha256"], h["copier_size"], h["copier_crc32"], h["copier_sha1"]) if cop else (h["file_sha256"], h["size"], h["file_crc32"], h["file_sha1"])
        known = rom_identity.snes_known(r["known"]); hd = r.get("header") or {}
        out.update(content_sha256=sha, content_size=size, content_crc32=int(crc, 16), system="snes",
                   snes={"payload_sha1": (r.get("payload") or {}).get("sha1") if known else sha1, "ids": sorted({h["file_sha1"][:16]} | ({h["copier_sha1"][:16]} if cop else set())),
                         "known_id": known["version_id"] if known else None, "title": known["title"] if known else "", "copier": bool(cop),
                         "header": {k: hd.get(k) for k in ("offset", "map_mode", "cart_type", "rom_size", "sram_size", "region", "chip", "battery", "checksum_pair")} if hd else {}})
        return out

def ident_matches(gid: str, ident: dict) -> bool:
    """True when a file's identity (IdentityHasher.finish) IS the game id: NES as id_matches; SNES a Game Library id its bytes are (the
    first 16 hex digits of the reference SHA-1, whole or after a copier header) or "p_" + its content SHA-256[:16]"""
    if not isinstance(ident, dict): return False
    if ident.get("system") == "snes":
        c = ident.get("content_sha256")
        if not isinstance(c, str) or not HEX64.match(c) or not isinstance(gid, str): return False
        return gid == "p_" + c[:16] or (bool(LIB_ID.match(gid)) and gid in ((ident.get("snes") or {}).get("ids") or []))
    return id_matches(gid, ident.get("content_sha256"))

def rom_ext(ident: dict) -> str:
    """a package's file name extension for a ROM: .nes (iNES header) or .unh (none) for NES; .smc (a copier header) or .sfc for SNES"""
    if ident.get("system") == "snes": return ".smc" if (ident.get("snes") or {}).get("copier") else ".sfc"
    return ".nes" if ident.get("magic", ident.get("headered")) else ".unh"

def fmt_size(n: int) -> str:
    """Sizes for people: decimal units from the exact byte count (1 KB = 1,000 B), the same rule as the page's fmt(): bytes below 1,000,
    then KB (1 decimal), MB/GB/TB (2 decimals); a value that would round to 1,000 of a unit is shown in the next one."""
    n = max(0, int(n or 0))
    if n < 1000: return f"{n:,} B"
    units = [("KB", 10**3, 1), ("MB", 10**6, 2), ("GB", 10**9, 2), ("TB", 10**12, 2)]; i = 0
    while i < len(units) - 1 and n >= units[i + 1][1]: i += 1
    if i < len(units) - 1 and round(n / units[i][1], units[i][2]) >= 1000: i += 1
    u, d, p = units[i]; return f"{n / d:,.{p}f}".rstrip("0").rstrip(".") + " " + u

def identify_file(path: str, cancel=lambda: False, progress=None) -> dict:
    h = IdentityHasher()
    with open(path, "rb") as f:
        while True:
            if cancel(): raise PackageError(T("studio.package.export_canceled_no_file_saved"))
            b = f.read(CHUNK)
            if not b: break
            h.update(b)
            if progress: progress(len(b))
    return h.finish()

def identify_bytes(data: bytes) -> dict:
    h = IdentityHasher(); h.update(data); return h.finish()

def safe_name(n: str, kind: str = KIND) -> bool:
    if not isinstance(n, str) or not n or len(n) > 200 or n.startswith(("/", "\\")) or "\\" in n or ":" in n or any(ord(c) < 32 or ord(c) == 127 for c in n): return False
    if any(p in ("", ".", "..") for p in n.split("/")): return False
    if kind == KIND_STUDIO: return n in FIXED_STUDIO or bool(ROM_RE.match(n)) or bool(ART_RE.match(n)) or bool(PROG_RE.match(n)) or bool(CUSTOM_RE.match(n))
    return n in FIXED or bool(ROM_RE.match(n)) or bool(ART_RE.match(n))

def _names(ids: list, titles: dict, n: int = 6) -> str:
    shown = [str(titles.get(i) or i)[:80] for i in ids[:n]]
    return T("studio.package.names_and_more", names=", ".join(shown), count=str(len(ids) - n)) if len(ids) > n else ", ".join(shown)

def _game_ids(collection) -> list:
    if isinstance(collection, dict) and collection.get("schema") == STUDIO_SCHEMA:   # a Full Studio Backup: every game any collection lists
        g = collection.get("games")
        if not isinstance(g, list) or not all(isinstance(x, str) for x in g): return None
        return list(dict.fromkeys(g))
    cc = collection.get("ccs_collection") if isinstance(collection, dict) else None
    sel = cc.get("sel") if isinstance(cc, dict) else None
    if not isinstance(sel, list) or not all(isinstance(x, str) for x in sel): return None
    seen, out = set(), []
    for x in sel:
        if x not in seen: seen.add(x); out.append(x)
    return out

def _titles(collection: dict, roms: list) -> dict:
    t = {}
    for s in (collection.get("selections") or []) if isinstance(collection, dict) else []:
        if isinstance(s, dict) and s.get("version_id"): t.setdefault(s["version_id"], s.get("title") or s.get("name") or "")
    for r in roms or []:
        if isinstance(r, dict) and r.get("title"): t[r.get("version_id")] = r["title"]
    return {k: v for k, v in t.items() if v}

# ---------------- writing ----------------
def check_complete(collection: dict, roms: list, *, cancel=lambda: False, progress=None, identities: dict | None = None) -> list:
    """Everything write() needs, verified BEFORE anything is written: every game id has an identity, a ROM file on this computer, and that
    file is the exact version. Returns the ordered ROM plan [{version_id, title, path, sha256, size, content_sha256, ext}].
    identities: optional {path: identify_file result} already computed (e.g. by the API's rom check); write() re-hashes every ROM while
    streaming it into the package and refuses the package if a file changed, so a stale cached identity can never produce a wrong package."""
    ids = _game_ids(collection)
    if ids is None: raise PackageError(T("studio.package.collection_has_no_game_list_so"))
    bad = startup_picture.problems(collection, STUDIO_SCHEMA)   # a startup picture the backup names travels inside it, or nothing is written
    if bad: raise PackageError(T("studio.package.startup_picture_missing_more", collection=bad[0][0], reason=bad[0][1], count=str(len(bad) - 1)) if len(bad) > 1 else T("studio.package.startup_picture_missing", collection=bad[0][0], reason=bad[0][1]), startup=[{"collection": n, "why": w} for n, w in bad])
    titles = _titles(collection, roms); by = {}
    for r in roms or []:
        if isinstance(r, dict) and isinstance(r.get("version_id"), str): by.setdefault(r["version_id"], r)
    unidentified = [i for i in ids if not is_identity_id(i)]
    missing = [i for i in ids if is_identity_id(i) and not (by.get(i) and by[i].get("path") and os.path.isfile(by[i]["path"]))]
    plan, mismatched = [], []
    if not unidentified and not missing:
        for i in ids:
            p = by[i]["path"]; ident = (identities or {}).get(p)
            if ident and progress: progress(ident["size"])
            ident = ident or identify_file(p, cancel, progress)
            if not ident_matches(i, ident): mismatched.append(i); continue
            plan.append({"version_id": i, "title": str(by[i].get("title") or titles.get(i) or "")[:120], "path": p, "sha256": ident["sha256"], "size": ident["size"],
                         "content_sha256": ident["content_sha256"], "ext": rom_ext(ident),
                         **({"game_system": "snes", "payload_sha1": (ident.get("snes") or {}).get("payload_sha1")} if ident.get("system") == "snes" else {})})
    det = {"missing": missing, "mismatched": mismatched, "unidentified": unidentified}
    if unidentified: raise PackageError(T("studio.package.these_games_don_t_have_known", names=_names(unidentified, titles)), **det)
    if missing: raise PackageError(T("studio.package.game_files_these_games_aren_t", names=_names(missing, titles)), **det)
    if mismatched: raise PackageError(T("studio.package.these_game_files_different_version_than", names=_names(mismatched, titles)), **det)
    return plan

def write(out_path: str, *, collection: dict, roms: list | None = None, art: dict | None = None, summary: dict | None = None, app_version: str = "",
          rom_compression: int = zipfile.ZIP_DEFLATED, cancel=lambda: False, progress=lambda done, total: None, identities: dict | None = None,
          stage=lambda name: None, rom_done=lambda n, total: None, kind: str = KIND, extra: list | None = None) -> dict:
    """Write a complete package. roms: [{"version_id", "path" (a local file), "title"}] covering every id in collection.ccs_collection.sel.
    Refuses (PackageError naming the games, details: missing/mismatched/unidentified) BEFORE writing anything when a game has no ROM, a
    ROM is a different version than its id, or an id has no content identity. ROM entries are streamed. Written to a temporary file
    next to out_path, then renamed: a cancelled or failed export leaves nothing behind. Returns the manifest.
    stage("check" | "write" | "roms") and rom_done(n, total) report what is happening for a progress display; cancel is checked every 1 MB.
    kind "studio": collection is the studio.json object (schema ccs-studio-archive/1, its games every listed id); extra: [(name, kind,
    a local file path or bytes)] for progress/ and custom/ entries, each hashed as written."""
    if not isinstance(collection, dict): raise PackageError(T("studio.package.there_nothing_export_open_collection_then"))
    rom_total = sum(os.path.getsize(r["path"]) for r in roms or [] if isinstance(r, dict) and r.get("path") and os.path.isfile(r["path"]))
    body = json.dumps(collection, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    total = 2 * rom_total + len(body); done = [0]
    def tick(n): done[0] += n; progress(done[0], total)
    stage("check"); plan = check_complete(collection, roms, cancel=cancel, progress=tick, identities=identities)
    if len(body) > MAX_JSON: raise PackageError(T("studio.package.collection_too_large_package_description_over", size=fmt_size(MAX_JSON)))
    files, included = [], []; tmp = out_path + ".part"; now = time.localtime()[:6]; stage("write")
    try:
        with zipfile.ZipFile(tmp, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6, allowZip64=True) as z:
            main = "studio.json" if kind == KIND_STUDIO else "collection.json"
            z.writestr(_zi(main, now, zipfile.ZIP_DEFLATED), body); files.append({"path": main, "sha256": _sha(body), "size": len(body), "kind": "studio" if kind == KIND_STUDIO else "collection"}); tick(len(body))
            for name, fkind, src in extra or []:   # saved progress and custom content (Full Studio Backup): small files, read whole
                if cancel(): raise PackageError(T("studio.package.export_canceled_no_file_saved"))
                if not safe_name(name, kind) or name in FIXED_STUDIO: raise PackageError(T("studio.package.unexpected_file_name_not_added_nothing", name=str(name)[:60]))
                data = src if isinstance(src, (bytes, bytearray)) else open(src, "rb").read()
                z.writestr(_zi(name, now, _bytes_method(data)), bytes(data)); files.append({"path": name, "sha256": _sha(data), "size": len(data), "kind": fkind})
            for name, data in sorted((art or {}).items()):
                n = "art/" + str(name)
                if not ART_RE.match(n) or not isinstance(data, (bytes, bytearray)): continue
                z.writestr(_zi(n, now, zipfile.ZIP_STORED), bytes(data)); files.append({"path": n, "sha256": _sha(data), "size": len(data), "kind": "art"})
            stage("roms")
            for r in plan:
                if cancel(): raise PackageError(T("studio.package.export_canceled_no_file_saved"))
                n = f"roms/{r['version_id']}{r['ext']}"
                method, check = (zipfile.ZIP_STORED, False) if rom_compression == zipfile.ZIP_STORED else _rom_method(r["path"], r["size"], cancel)
                start = z.fp.tell(); got = _write_rom(z, n, now, method, r, cancel, tick)
                zi = z.filelist[-1]
                if check and zi.compress_size and zi.file_size / zi.compress_size > MAX_RATIO / 2:
                    # compressed further than readers accept (mostly padding that the samples missed): take the entry back, store it
                    # (progress already counted these bytes once; it never moves backward, so the second write is not counted again)
                    z.fp.seek(start); z.fp.truncate(); z.start_dir = start; z.filelist.pop(); z.NameToInfo.pop(n, None)
                    got = _write_rom(z, n, now, zipfile.ZIP_STORED, r, cancel, lambda k: None)
                if got["sha256"] != r["sha256"] or got["size"] != r["size"]: raise PackageError(T("studio.package.game_file_changed_while_package_being", title=r['title'] or r['version_id']))
                rec = {"path": n, "sha256": r["sha256"], "size": r["size"], "kind": "rom", "version_id": r["version_id"], "title": r["title"], "content_sha256": r["content_sha256"]}
                if r.get("game_system") == "snes": rec.update(game_system="snes", payload_sha1=r["payload_sha1"])   # (an NES record names no system, as before)
                files.append(rec); included.append({k: rec[k] for k in ROM_KEYS if k in rec}); rom_done(len(included), len(plan))
            readme = (README_STUDIO if kind == KIND_STUDIO else README).encode("utf-8")
            z.writestr(_zi("README.txt", now, zipfile.ZIP_DEFLATED), readme); files.append({"path": "README.txt", "sha256": _sha(readme), "size": len(readme), "kind": "readme"})
            summ = dict(summary or {}); summ.update(games=len(plan), roms=len(included), rom_bytes=sum(r["size"] for r in included))
            summ.setdefault("name", str((collection.get("ccs_collection") or {}).get("name") or collection.get("name") or (T("studio.package.full_studio_backup") if kind == KIND_STUDIO else ""))[:200])
            summ.setdefault("personal", sum(1 for r in plan if r["version_id"].startswith("p_")))
            man = {"format": FORMAT, "schema": SCHEMA, "kind": kind, "created": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
                   "app": {"name": "Classic Cart Studio", "version": app_version}, "summary": summ, "files": files, "roms": {"included": included}}
            z.writestr(_zi(MANIFEST, now, zipfile.ZIP_DEFLATED), json.dumps(man, ensure_ascii=False, indent=1).encode("utf-8"))
        os.replace(tmp, out_path); return man
    except BaseException:
        try: os.remove(tmp)
        except OSError: pass
        raise

ROM_KEYS = ("version_id", "title", "path", "sha256", "size", "content_sha256", "game_system", "payload_sha1")

def rom_record_ok(r: dict) -> bool:
    """a package's ROM record names its game by the identity its system gives (before any byte is read): NES (no game_system) the content
    SHA-256 prefix; SNES ("game_system": "snes") an .sfc/.smc file whose id is "p_" + the content SHA-256 prefix or the prefix of the
    reference SHA-1 it records (payload_sha1)"""
    vid, c, mm = r.get("version_id"), r.get("content_sha256"), ROM_RE.match(r.get("path") or "") if isinstance(r.get("path"), str) else None
    if not mm: return False
    if r.get("game_system", "nes") == "snes":
        ps1 = r.get("payload_sha1")
        if mm.group(2) not in SNES_EXT or not isinstance(c, str) or not HEX64.match(c) or not isinstance(vid, str): return False
        return vid == "p_" + c[:16] or (bool(LIB_ID.match(vid)) and isinstance(ps1, str) and bool(HEX40.match(ps1)) and vid == ps1[:16])
    return mm.group(2) not in SNES_EXT and "payload_sha1" not in r and id_matches(vid, c)

def rom_bytes_ok(r: dict, got: dict) -> bool:
    """the bytes read (IdentityHasher.finish) are the record's game: SNES its system, content and id; NES its content by the NES rule (a
    file without an iNES header is its own content, also one whose bytes look like a Super NES cartridge)"""
    if r.get("game_system", "nes") == "snes":
        return got.get("system") == "snes" and got.get("content_sha256") == r.get("content_sha256") and ident_matches(r.get("version_id"), got)
    return (got.get("sha256") if got.get("system") == "snes" else got.get("content_sha256")) == r.get("content_sha256")

def _write_rom(z: zipfile.ZipFile, name: str, now, method: int, r: dict, cancel, tick) -> dict:
    """One ROM entry, streamed 1 MB at a time and hashed as it is written; returns its identity."""
    zi = _zi(name, now, method); zi.file_size = r["size"]; h = IdentityHasher()
    with open(r["path"], "rb") as f, z.open(zi, "w", force_zip64=r["size"] > 0x7FFFFFFF) as w:
        while True:
            if cancel(): raise PackageError(T("studio.package.export_canceled_no_file_saved"))
            b = f.read(CHUNK)
            if not b: break
            h.update(b); w.write(b); tick(len(b))
    return h.finish()

SAMPLE = 256 * 1024
def _rom_method(path: str, size: int, cancel=lambda: False) -> tuple[int, bool]:
    """How to store one ROM, from three 256 KB samples (start, middle, end) compressed once: (method, check the result afterwards).
    A ROM the samples cannot shrink by 3 % is stored: compressing it would cost most of the export time and save nothing. An ordinary ROM
    is compressed while it is written (one pass), and the written entry's ratio is checked. Samples that shrink more than 20:1 suggest a
    mostly padded image, so the whole file is measured first (_deflate_ok), as every ROM was before."""
    if not size: return zipfile.ZIP_STORED, False
    seen = got = 0
    with open(path, "rb") as f:
        for o in sorted({0, max(0, (size - SAMPLE) // 2), max(0, size - SAMPLE)}):
            f.seek(o); b = f.read(SAMPLE); seen += len(b); got += len(zlib.compress(b, 6))
    ratio = got / max(1, seen)
    if ratio >= 0.97: return zipfile.ZIP_STORED, False
    if ratio < 0.05: return (zipfile.ZIP_DEFLATED if _deflate_ok(path, cancel) else zipfile.ZIP_STORED), False
    return zipfile.ZIP_DEFLATED, True

def _deflate_ok(path: str, cancel=lambda: False) -> bool:
    """A ROM that deflates past half the readers' bomb ratio (e.g. a mostly-padded image) is stored instead, so every package this
    writer makes is one every reader accepts. One streaming pass; nothing is kept."""
    import zlib
    c = zlib.compressobj(6, zlib.DEFLATED, -15); size = out = 0
    with open(path, "rb") as f:
        while True:
            if cancel(): raise PackageError(T("studio.package.export_canceled_no_file_saved"))
            b = f.read(CHUNK)
            if not b: break
            size += len(b); out += len(c.compress(b))
    out += len(c.flush())
    return not size or size / max(1, out) <= MAX_RATIO / 2

def _bytes_method(data: bytes) -> int:
    """Saved progress and custom content are compressed, unless they compress past half the readers' bomb ratio (a Mapper 30 flash save is
    524,800 bytes, nearly all erased): those are stored, so every package this writer makes is one every reader accepts."""
    import zlib
    if not data: return zipfile.ZIP_STORED
    c = zlib.compressobj(6, zlib.DEFLATED, -15); out = len(c.compress(bytes(data))) + len(c.flush())
    return zipfile.ZIP_DEFLATED if len(data) / max(1, out) <= MAX_RATIO / 2 else zipfile.ZIP_STORED

def _zi(name: str, now, method: int) -> zipfile.ZipInfo:
    zi = zipfile.ZipInfo(name, date_time=now); zi.compress_type = method; zi.external_attr = 0o644 << 16
    if method == zipfile.ZIP_DEFLATED: zi.compress_level = 6
    return zi

def _sha(b: bytes) -> str: return hashlib.sha256(b).hexdigest()

# ---------------- reading ----------------
def _stream(z: zipfile.ZipFile, info: zipfile.ZipInfo, sink, cancel=lambda: False):
    """Decompress one entry into sink(chunk), refusing more data than it declares (a decompression bomb stops at the declared size).
    Returns the number of bytes, or raises PackageError / zipfile errors for damage."""
    n = 0
    with z.open(info) as f:
        while True:
            if cancel(): raise PackageError(T("studio.package.canceled_nothing_imported"))
            b = f.read(min(CHUNK, info.file_size - n + 1))
            if not b: break
            n += len(b)
            if n > info.file_size: raise PackageError(T("studio.package.package_contains_entry_more_data_than", filename=info.filename[:60]))
            sink(b)
    if n != info.file_size: raise PackageError(T("studio.package.package_contains_entry_less_data_than", filename=info.filename[:60]))
    return n

def _read_json_entry(z, info, what: str):
    if info.file_size > MAX_JSON: raise PackageError(T("studio.package.entry_too_large", what=what, size=fmt_size(MAX_JSON)))   # what: contents or collection
    buf = bytearray(); _stream(z, info, buf.extend); return bytes(buf)

def _verify_rom(z, info, cancel=lambda: False) -> dict:
    h = IdentityHasher(); _stream(z, info, h.update, cancel); return h.finish()

_DAMAGE = (zipfile.BadZipFile, zlib.error, EOFError, OSError)

def inspect(path: str, *, verify_roms: bool = True, cancel=lambda: False, progress=None) -> dict:
    """Validate a package completely and describe it (never extracts anything). Raises PackageError with a plain reason for anything that
    makes the package unusable as a whole; per-file damage (missing listed file, size or checksum difference, a ROM that is not the version
    its id names) is returned in "problems" with ok False. verify_roms=False checks everything except reading the ROM bytes (the listing,
    completeness, entry presence and sizes are still checked); those ROMs have verified None."""
    try: size = os.path.getsize(path)
    except OSError: raise PackageError(T("studio.package.file_could_not_read_check_still"))
    try: z = zipfile.ZipFile(path)
    except (zipfile.BadZipFile, OSError, ValueError, EOFError) as e: raise PackageError(T("studio.package.file_not_classic_cart_studio_package")) from e
    with z:
        infos = z.infolist(); names = [i.filename for i in infos]
        if len(set(names)) != len(names): raise PackageError(T("studio.package.package_has_duplicate_entries"))
        for i in infos:
            if i.is_dir(): raise PackageError(T("studio.package.package_contains_unexpected_folder_entry", filename=i.filename[:60]))
            mode = (i.external_attr >> 16) & 0xFFFF
            if mode and stat.S_ISLNK(mode): raise PackageError(T("studio.package.package_contains_link_which_not_allowed", filename=i.filename[:60]))
            if i.flag_bits & 0x1: raise PackageError(T("studio.package.encrypted_packages_not_supported"))
            if i.compress_type not in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED): raise PackageError(T("studio.package.package_uses_unsupported_compression_method"))
            if i.file_size and (i.compress_size == 0 or i.file_size / i.compress_size > MAX_RATIO): raise PackageError(T("studio.package.package_contains_entry_suspicious_compression_ratio", filename=i.filename[:60]))
            if i.compress_type == zipfile.ZIP_STORED and i.compress_size != i.file_size: raise PackageError(T("studio.package.package_contains_entry_less_more_data", filename=i.filename[:60]))
        by = {i.filename: i for i in infos}
        if MANIFEST not in by: raise PackageError(T("studio.package.not_classic_cart_studio_package"))
        try: man = json.loads(_read_json_entry(z, by[MANIFEST], "contents").decode("utf-8"))
        except (UnicodeDecodeError, json.JSONDecodeError) as e: raise PackageError(T("studio.package.package_contents_list_damaged")) from e
        except _DAMAGE as e: raise PackageError(T("studio.package.package_contents_list_damaged")) from e
        if not isinstance(man, dict) or man.get("format") != FORMAT: raise PackageError(T("studio.package.not_classic_cart_studio_package"))
        sch = man.get("schema"); m = re.fullmatch(r"ccs-package/(\d{1,6})", sch) if isinstance(sch, str) else None
        if not m: raise PackageError(T("studio.package.package_contents_list_damaged"))
        if int(m.group(1)) == 1: raise PackageError(T("studio.package.ccs_file_uses_older_format_doesn"))
        if int(m.group(1)) > 2: raise PackageError(T("studio.package.package_made_newer_version_classic_cart"))
        if man.get("kind") == "backup": raise PackageError(T("studio.package.ccs_file_old_studio_backup_not"))
        if man.get("kind") not in KINDS: raise PackageError(T("studio.package.ccs_file_not_collection_package_so"))
        kind = man["kind"]; main_name = "studio.json" if kind == KIND_STUDIO else "collection.json"
        rl0 = man.get("roms").get("included") if isinstance(man.get("roms"), dict) else None
        tgt = platform_ids.resolve_target(man, "ccs-package", rl0)   # a package (or a game file in it) for a game system this version does not support
        if not tgt["ok"]: raise PackageError(tgt["text"])
        for i in infos:
            if not safe_name(i.filename, kind): raise PackageError(T("studio.package.package_contains_unsafe_unexpected_entry", filename=i.filename[:60]))
        listed = man.get("files"); rl = man.get("roms")
        if not isinstance(listed, list) or not all(isinstance(f, dict) for f in listed): raise PackageError(T("studio.package.package_contents_list_damaged"))
        if not isinstance(rl, dict) or not isinstance(rl.get("included"), list) or not all(isinstance(r, dict) for r in rl["included"]): raise PackageError(T("studio.package.package_contents_list_damaged"))
        if rl.get("missing"): raise PackageError(T("studio.package.package_leaves_out_some_game_files"))
        lp = [f.get("path") for f in listed]
        if len(set(lp)) != len(lp): raise PackageError(T("studio.package.package_contents_list_names_file_twice"))
        for f in listed:
            p, sha, sz = f.get("path"), f.get("sha256"), f.get("size")
            if not isinstance(p, str) or not safe_name(p, kind) or p == MANIFEST: raise PackageError(T("studio.package.package_contents_list_names_unsafe_file"))
            if not (isinstance(sha, str) and HEX64.match(sha)) or not isinstance(sz, int) or isinstance(sz, bool) or sz < 0: raise PackageError(T("studio.package.package_contents_list_has_invalid_checksum", path=p[:60]))
        extra = set(names) - set(lp) - {MANIFEST}
        if extra: raise PackageError(T("studio.package.package_contains_files_contents_list_does", extra=sorted(extra)[0][:60]))
        for req in (main_name, "README.txt"):
            if req not in lp: raise PackageError(T("studio.package.package_contents_list_incomplete_does_not", req=req))
        # ---- the ROM listing: one per game, exact identity ----
        lmap = {f["path"]: f for f in listed}; inc_ids = []; rom_recs = []
        for r in rl["included"]:
            vid, p = r.get("version_id"), r.get("path"); mm = ROM_RE.match(p) if isinstance(p, str) else None
            if not mm or mm.group(1) != vid: raise PackageError(T("studio.package.package_contents_list_damaged_game_file"))
            f = lmap.get(p)
            if not f or f.get("sha256") != r.get("sha256") or f.get("size") != r.get("size") or (f.get("content_sha256") not in (None, r.get("content_sha256"))) \
               or f.get("game_system") != r.get("game_system") or f.get("payload_sha1") != r.get("payload_sha1"): raise PackageError(T("studio.package.package_contents_list_damaged_list_game"))
            if not rom_record_ok(r): raise PackageError(T("studio.package.package_lists_game_file_not_version", title=str(r.get('title') or vid)[:60]))
            inc_ids.append(vid); rom_recs.append(r)
        if len(set(inc_ids)) != len(inc_ids): raise PackageError(T("studio.package.package_contents_list_names_game_file"))
        listed_roms = {f["path"] for f in listed if f["path"].startswith("roms/")}
        if listed_roms != {r["path"] for r in rom_recs}: raise PackageError(T("studio.package.package_contains_game_files_game_list"))
        # ---- integrity of every listed file ----
        problems, roms, main = [], [], None; total_rom = sum(r["size"] for r in rom_recs)
        for f in listed:
            p, sha, sz = f["path"], f["sha256"], f["size"]
            if p not in by: problems.append({"path": p, "problem": T("studio.package.listed_but_missing_from_package")}); continue
            if by[p].file_size != sz: problems.append({"path": p, "problem": T("studio.package.size_differs_from_listed_size")}); continue
            if p.startswith("roms/"): continue
            try:
                if p == main_name:
                    data = _read_json_entry(z, by[p], "collection")
                    if _sha(data) != sha: problems.append({"path": p, "problem": T("studio.package.checksum_does_not_match_damaged_altered")}); continue
                    try: main = json.loads(data.decode("utf-8"))
                    except (UnicodeDecodeError, json.JSONDecodeError): raise PackageError(T("studio.package.collection_inside_package_not_valid"))
                else:
                    h = hashlib.sha256(); _stream(z, by[p], h.update, cancel)
                    if h.hexdigest() != sha: problems.append({"path": p, "problem": T("studio.package.checksum_does_not_match_damaged_altered")})
            except _DAMAGE: problems.append({"path": p, "problem": T("studio.package.damaged_could_not_read")})
        if main is None:
            if problems: raise PackageError(T("studio.package.collection_inside_package_damaged_so_nothing"))
            raise PackageError(T("studio.package.package_holds_no_collection"))
        if kind == KIND_STUDIO and (not isinstance(main, dict) or main.get("schema") != STUDIO_SCHEMA): raise PackageError(T("studio.package.backup_s_contents_not_valid"))
        if isinstance(main, dict):   # (anything else is refused below for having no game list)
            tgt = platform_ids.resolve_target(main, "collection", *[main.get(k) for k in ("selections", "games", "personal_library")])
            if not tgt["ok"]: raise PackageError(tgt["text"])
            sysof = {r.get("version_id"): r.get("game_system", "nes") for r in rom_recs}   # a game listed for another system than its game file
            for lst in (main.get("selections"), main.get("games"), main.get("personal_library")):
                for it in lst if isinstance(lst, list) else []:
                    gid = (it.get("version_id") or it.get("game_id") or it.get("id")) if isinstance(it, dict) else None
                    if isinstance(it, dict) and isinstance(it.get("game_system"), str) and gid in sysof and sysof[gid] != it["game_system"]:
                        raise PackageError(T("studio.package.package_lists_game_file_not_version", title=str(it.get("title") or gid)[:60]))
        ids = _game_ids(main)
        if ids is None: raise PackageError(T("studio.package.collection_inside_package_has_no_game"))
        unidentified = [i for i in ids if not is_identity_id(i)]
        if unidentified: raise PackageError(T("studio.package.package_includes_games_without_known_game", items=', '.join(x[:40] for x in unidentified[:3])))
        if set(ids) != set(inc_ids): raise PackageError(T("studio.package.package_doesn_t_include_game_file"))
        done = 0
        for r in rom_recs:
            rec = {k: r.get(k) for k in ("version_id", "title", "path", "sha256", "size", "content_sha256")}
            rec.update({k: r[k] for k in ("game_system", "payload_sha1") if k in r})
            if r["path"] not in by or by[r["path"]].file_size != r["size"]: roms.append(dict(rec, verified=False)); continue
            if not verify_roms: roms.append(dict(rec, verified=None)); continue
            try: got = _verify_rom(z, by[r["path"]], cancel)
            except _DAMAGE: problems.append({"path": r["path"], "problem": T("studio.package.damaged_could_not_read")}); roms.append(dict(rec, verified=False)); continue
            done += r["size"]
            if progress: progress(done, total_rom)
            if got["sha256"] != r["sha256"]: problems.append({"path": r["path"], "problem": T("studio.package.checksum_does_not_match_damaged_altered")}); roms.append(dict(rec, verified=False)); continue
            if not rom_bytes_ok(r, got): problems.append({"path": r["path"], "problem": T("studio.package.game_file_not_version_game_names")}); roms.append(dict(rec, verified=False)); continue
            roms.append(dict(rec, verified=True))
        order = {v: n for n, v in enumerate(ids)}; roms.sort(key=lambda r: order.get(r["version_id"], 0))
        return {"manifest": man, "kind": kind, "data": main, "roms": roms, "problems": problems, "size": size, "ok": not problems,
                "rom_count": len(roms), "rom_bytes": sum(r["size"] for r in roms), "games": len(ids), "art": sorted(p for p in lp if p.startswith("art/")),
                "progress": sorted(p for p in lp if p.startswith("progress/")), "custom": sorted(p for p in lp if p.startswith("custom/"))}

MAX_ART = 1 << 20      # art entries are thumbnails; larger ones are left unused (the website reader's limit too)
PERSONAL_RE = re.compile(r"^p_[0-9a-f]{16}$")
_ROM_NAME = re.compile(r"^(p_)?[0-9a-f]{16}(\.(nes|unh|sfc|smc|bin|fds|zip))?$", re.I)
def generic_text(v: str) -> bool:
    """an automatic value, not a description: blank, a game id, a package ROM file name, a ROM file name, 'Personal game'"""
    s = str(v or "").strip(); return not s or bool(_ROM_NAME.match(s)) or s.lower() in ("personal game", "unknown") or bool(re.search(r"\.(nes|unh|sfc|smc|swc|fig|bin|fds|zip)$", s, re.I))

def package_metadata(data: dict, manifest: dict | None = None) -> dict:
    """The descriptive details a package carries for each personal game (untrusted text; personal.merge_metadata cleans and bounds it),
    field by field from the first location that has a real value: personal_library[].user, ccs_collection.coll.missing, selections,
    personal_library[] itself, then the ROM listing's title (a Full Studio Backup: its "personal" records in the place of personal_library,
    and the kept details of any of its collections in the place of coll.missing). Automatic values (ids, file names) never count.
    {id: {field: text}}"""
    d = data if isinstance(data, dict) else {}; cc = d.get("ccs_collection") if isinstance(d.get("ccs_collection"), dict) else {}
    coll = cc.get("coll") if isinstance(cc.get("coll"), dict) else {}; miss = coll.get("missing") if isinstance(coll.get("missing"), dict) else {}
    pl = {p["id"]: p for p in d.get("personal_library") or [] if isinstance(p, dict) and isinstance(p.get("id"), str)}
    if d.get("schema") == STUDIO_SCHEMA:   # a Full Studio Backup: its personal-game records (the key is the identity), then any collection's kept details
        pm = d.get("personal") if isinstance(d.get("personal"), dict) else {}
        pl = {k: v for k, v in pm.items() if isinstance(k, str) and isinstance(v, dict)}; miss = {}
        sd = d.get("studio_data") if isinstance(d.get("studio_data"), dict) else {}
        for c in sd.get("collections") or [] if isinstance(sd.get("collections"), list) else []:
            m = ((c.get("coll") or {}).get("missing") if isinstance(c, dict) and isinstance(c.get("coll"), dict) else None) or {}
            for k, v in m.items() if isinstance(m, dict) else []:
                if isinstance(k, str) and isinstance(v, dict): miss.setdefault(k, v)
    sels = {}
    for s in d.get("selections") or []:
        if isinstance(s, dict): sels.setdefault(str(s.get("version_id") or s.get("game_id") or ""), s)
    rt = {}
    for r in ((manifest or {}).get("roms") or {}).get("included") or [] if isinstance((manifest or {}).get("roms"), dict) else []:
        if isinstance(r, dict) and isinstance(r.get("version_id"), str): rt[r["version_id"]] = r.get("title")
    ids = [i for i in (_game_ids(d) or list(sels)) if PERSONAL_RE.match(i)]
    out = {}
    for i in ids:
        p = pl.get(i) or {}; u = p.get("user") if isinstance(p.get("user"), dict) else {}; m = miss.get(i) if isinstance(miss.get(i), dict) else {}; s = sels.get(i) or {}
        cand = {"title": (u.get("title"), m.get("title"), s.get("display_title"), s.get("title"), p.get("title"), rt.get(i)),
                "version_label": (u.get("version_label"), m.get("version_label"), m.get("version"), s.get("version_label"), s.get("nointro_name"), p.get("version_label")),
                "description": (u.get("description"), m.get("description"), s.get("description")),
                "year": (u.get("year"), m.get("year"), s.get("year")), "publisher": (u.get("publisher"), m.get("publisher"), s.get("publisher"))}
        rec = {}
        for f, vs in cand.items():
            for v in vs:
                if isinstance(v, (str, int)) and not isinstance(v, bool) and not generic_text(str(v)) and str(v).strip() != i: rec[f] = str(v); break
        out[i] = rec
    return out

def art_entry(z: zipfile.ZipFile, gid: str) -> bytes | None:
    """a package's artwork for one game (art/<id>.jpg or .png), at most MAX_ART bytes; None when absent or too large"""
    for ext in (".jpg", ".png"):
        try: info = z.getinfo("art/" + gid + ext)
        except KeyError: continue
        if info.file_size > MAX_ART: return None
        buf = bytearray(); _stream(z, info, buf.extend); return bytes(buf)
    return None

def import_roms(path: str, accept: list[str] | None = None, *, ingest=None, cancel=lambda: False, progress=None, merge: bool = True) -> dict:
    """After the user accepted: verify the whole package again, then hand each accepted, verified ROM file to the Studio's managed stores
    (personal.py identifies it by its own content; a known version gets the library copy, anything else a personal entry). Files already
    there are reused (deduplicated by content hash), never overwritten. Returns {"imported": [{version_id, stored_as, ...}], "rejected": [...]}
    A Full Studio Backup (kind "studio") only ADDS ROM files: what this computer already has (a game's record, its details and artwork,
    its file) is never changed here, and the backup's details and artwork are applied inside the restore's own verified transaction
    (studio_backup.restore), so a restore that stops later leaves them as they were. Each imported entry says its state (added, present,
    file_added: a missing managed copy put back, different: another file of that game is kept here)."""
    info = inspect(path, verify_roms=True, cancel=cancel)
    if not info["ok"]: raise PackageError(T("studio.package.nothing_imported_package_failed_integrity_check", items="; ".join(f"{p['path']}: {p['problem']}" for p in info["problems"][:3])))
    ps = None
    if ingest is None:   # the Studio's stores: each ROM is copied to a temporary file while it is checked (memory stays bounded)
        import personal as ps
    additive = info["kind"] == KIND_STUDIO; merge = merge and not additive
    want = set(accept) if accept is not None else None; imported, rejected = [], []
    total = sum(r["size"] for r in info["roms"] if want is None or r["version_id"] in want)
    src, note = "package:" + os.path.basename(path), T("studio.package.from_classic_cart_studio_package")
    meta = package_metadata(info["data"], info["manifest"]) if merge and ps is not None else {}; merged = []
    try: _import_each(path, info, want, ps, ingest, cancel, progress, merge, meta, src, note, imported, rejected, merged, total)
    except (PackageError, OSError) as e:   # stopped part way: the files already added stay (each is a complete, verified copy) and are named
        msg = str(e) if isinstance(e, PackageError) else T("studio.package.game_files_could_not_saved_computer", error=e.strerror or e)
        raise PackageError(msg, imported=imported, rejected=rejected, merged=merged) from e
    return {"imported": imported, "rejected": rejected, "merged": merged}

def _import_each(path, info, want, ps, ingest, cancel, progress, merge, meta, src, note, imported, rejected, merged, total):
    done = 0
    with zipfile.ZipFile(path) as z:
        for r in info["roms"]:
            vid = r["version_id"]; fname = os.path.basename(r["path"])
            if want is not None and vid not in want: continue
            bad = lambda reason, vid=vid, r=r: rejected.append({"version_id": vid, "title": r.get("title", ""), "reason": reason})
            if ps is not None:
                if cancel(): raise PackageError(T("studio.package.canceled_nothing_more_imported"))
                zi = z.getinfo(r["path"])
                try: tmp, ident = ps.spool(lambda zi=zi: z.open(zi), zi.file_size, fname, cancel)
                except ps.NoSpace as e: raise PackageError(str(e))   # not enough free space ends the import; the message says so
                except ps.SpoolCanceled: raise PackageError(T("studio.package.canceled_nothing_more_imported"))
                except ValueError as e: bad(str(e)[:200]); continue
                if ident["file_sha256"] != r["sha256"] or not ident_matches(vid, ident): ps._rm(tmp); bad(T("studio.package.file_damaged_altered_checksum_does_not")); continue
                try: res = ps.add_copy(tmp, ident, fname, src, note) if info["kind"] == KIND_STUDIO else ps.adopt(tmp, ident, fname, src, note, "package")
                except ValueError as e: bad(str(e)[:200]); continue
            else:
                buf = bytearray(); h = IdentityHasher()
                def sink(b, buf=buf, h=h): buf.extend(b); h.update(b)
                try: _stream(z, z.getinfo(r["path"]), sink, cancel)
                except _DAMAGE: bad(T("studio.package.file_damaged_could_not_read")); continue
                got = h.finish()
                if got["sha256"] != r["sha256"] or not rom_bytes_ok(r, got): bad(T("studio.package.file_damaged_altered_checksum_does_not")); continue
                try: res = ingest(bytes(buf), fname, src, note, "package")
                except ValueError as e: bad(str(e)[:200]); continue
            got_id = (res.get("known") or {}).get("version_id") or (res.get("entry") or {}).get("id") or ""
            exact = got_id.removeprefix("p_") == vid.removeprefix("p_") and got_id != ""
            (imported if exact else rejected).append({"version_id": vid, "stored_as": got_id, "title": r.get("title", ""), "exact": exact, **({"state": res["state"]} if res.get("state") else {}),
                                                      "reason": "" if exact else T("studio.package.file_stored_under_different_identity_than")})
            if exact and merge and ps is not None and PERSONAL_RE.match(got_id):   # the package's details and artwork for a personal game
                try:
                    mr = ps.merge_metadata(got_id, meta.get(vid) or {}, art=art_entry(z, vid))
                    if mr["changed"]: merged.append({"version_id": vid, "fields": mr["changed"]})
                except Exception as e: merged.append({"version_id": vid, "fields": [], "problem": str(e)[:200]})   # the ROM is imported either way; the page keeps the details and tries again
            done += r["size"]
            if progress: progress(done, total)
