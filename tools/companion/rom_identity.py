"""Content identity of game files for every game system Classic Cart Studio supports (NES and SNES).

A file is identified only by its bytes. Names, extensions, archive metadata and titles are never evidence of identity:
  NES   the file SHA-256 and the content SHA-256 (the bytes after an iNES/NES 2.0 header and trainer), matched against the NES library
        (site-data/library.json), exactly as personal.identify_bytes does
  SNES  the SHA-1 and CRC-32 of the whole file and, for a file whose length is 512 bytes past a multiple of 1,024 (a copier header), of the
        bytes after those 512, matched against the SNES library (site-data/snes/library.json, reference fingerprints only). A match by the
        payload after a copier prefix is the validated payload identity; the whole file stays as it is.
A file that matches no reference is "unknown": an NES file needs its iNES header to be usable at all; an SNES file is reported as a
possible SNES game only when its internal cartridge header is structurally plausible, which never names a title.

Streaming: Identifier takes the file in pieces of any size (memory stays bounded) and keeps only small windows of the bytes it needs.
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import hashlib, json, os, sys, zlib, threading

HERE = os.path.dirname(os.path.abspath(__file__)); PIPE = os.path.normpath(os.path.join(HERE, "..", "rom-pipeline"))
if PIPE not in sys.path: sys.path.insert(0, PIPE)

NES_MAGIC = b"NES\x1a"
COPIER = 512
SNES_HEADER_AT = (0x7FC0, 0xFFC0, 0x40FFC0)   # LoROM, HiROM, ExHiROM internal header
WIN_BEFORE, WIN_AFTER = 16, 64              # read from 16 bytes before it (the expanded header) to the vectors' end
MIN_NES_CONTENT = 8192                       # one 8 KB NES program bank
MIN_SNES_PAYLOAD = 0x8000                     # one 32 KB LoROM bank
MAX_SNES_PAYLOAD = 0x800000                   # 8 MB (64 Mbit), the largest documented SNES cartridge address space used by games

# special chips by the cartridge type byte's high nibble (types 0x03 and up); 0xE_ and 0xF_ name the chip in the expansion byte
SNES_CHIPS = {0x0: "dsp", 0x1: "superfx", 0x2: "obc1", 0x3: "sa1", 0x4: "sdd1", 0x5: "srtc", 0xE: "other", 0xF: "custom"}
SNES_CUSTOM = {0x00: "spc7110", 0x01: "st010", 0x02: "st018", 0x10: "cx4"}


def _windows():
    """the absolute file ranges an SNES identification reads: each internal header position, with and without a copier prefix"""
    out = []
    for base in (0, COPIER):
        for off in SNES_HEADER_AT: out.append((base + off - WIN_BEFORE, base + off + WIN_AFTER))
    return out
_WIN = _windows()


class Identifier:
    """Streams one file's bytes. finish() gives the hashes every system needs; identify() then looks them up."""
    def __init__(self, declared: int | None = None):
        self.declared = declared
        self.size = 0
        self.file_sha256 = hashlib.sha256(); self.file_sha1 = hashlib.sha1(); self.file_crc = 0
        self.head = bytearray()                  # the first 16 bytes
        self.nes_skip = None                     # bytes before NES content (16, or 16 + 512 with a trainer), once known
        self.nes_sha256 = hashlib.sha256(); self.nes_crc = 0; self.nes_size = 0
        self.cp_sha1 = hashlib.sha1(); self.cp_sha256 = hashlib.sha256(); self.cp_crc = 0; self.cp_size = 0   # after a 512-byte prefix
        self.win = {w: bytearray() for w in _WIN}
        self._pending = bytearray()

    def update(self, b: bytes):
        if not b: return
        start = self.size; self.size += len(b)
        self.file_sha256.update(b); self.file_sha1.update(b); self.file_crc = zlib.crc32(b, self.file_crc)
        if len(self.head) < 16: self.head += b[:16 - len(self.head)]
        for (a, z), buf in self.win.items():
            if start < z and self.size > a:
                buf += b[max(0, a - start):min(len(b), z - start)]
        if self.size > COPIER:
            part = b[max(0, COPIER - start):]
            self.cp_sha1.update(part); self.cp_sha256.update(part); self.cp_crc = zlib.crc32(part, self.cp_crc); self.cp_size += len(part)
        # NES content: decided once the first 16 bytes are known
        if self.nes_skip is None:
            self._pending += b
            if len(self.head) < 16: return
            h = bytes(self.head); self.nes_skip = (16 + (512 if h[6] & 0x04 else 0)) if h[:4] == NES_MAGIC else 0
            b = bytes(self._pending); self._pending = bytearray(); start = 0
        if self.size > self.nes_skip:
            part = b[max(0, self.nes_skip - start):]
            self.nes_sha256.update(part); self.nes_crc = zlib.crc32(part, self.nes_crc); self.nes_size += len(part)

    def finish(self) -> dict:
        if self.nes_skip is None:   # shorter than 16 bytes: never an NES header
            self.nes_skip = 0; b = bytes(self._pending); self._pending = bytearray()
            self.nes_sha256.update(b); self.nes_crc = zlib.crc32(b, self.nes_crc); self.nes_size = len(b)
        head = bytes(self.head)
        out = {"size": self.size, "file_sha256": self.file_sha256.hexdigest(), "file_sha1": self.file_sha1.hexdigest(),
               "file_crc32": f"{self.file_crc & 0xFFFFFFFF:08X}", "head": head, "nes_magic": head[:4] == NES_MAGIC,
               "nes_content_sha256": self.nes_sha256.hexdigest(), "nes_content_size": self.nes_size, "nes_content_crc32": f"{self.nes_crc & 0xFFFFFFFF:08X}"}
        if self.size > COPIER:
            out.update(copier_sha1=self.cp_sha1.hexdigest(), copier_sha256=self.cp_sha256.hexdigest(), copier_crc32=f"{self.cp_crc & 0xFFFFFFFF:08X}", copier_size=self.cp_size)
        out["snes_headers"] = {base: snes_header({off: bytes(self.win[(base + off - WIN_BEFORE, base + off + WIN_AFTER)]) for off in SNES_HEADER_AT}, self.size - base)
                               for base in (0, COPIER) if self.size > base}
        return out


def snes_header(windows: dict, payload_size: int) -> dict | None:
    """the most plausible SNES internal header among the three positions, or None. windows: {offset: the 64 bytes there}. Structure only:
    a plausible header shows the bytes are laid out as a cartridge image; it never establishes which game they are. Each window starts
    WIN_BEFORE bytes before the header (the expanded header's last byte, the chip subtype, is just before it)."""
    best = None
    for off, ww in windows.items():
        if len(ww) < WIN_BEFORE + WIN_AFTER or off + WIN_AFTER > payload_size: continue
        sub = ww[WIN_BEFORE - 1]; w = ww[WIN_BEFORE:]
        mode, ctype, rsize, ssize, region = w[0x15], w[0x16], w[0x17], w[0x18], w[0x19]
        comp = w[0x1C] | (w[0x1D] << 8); chk = w[0x1E] | (w[0x1F] << 8); reset = w[0x3C] | (w[0x3D] << 8)
        score = 0
        if comp ^ chk == 0xFFFF: score += 4
        if (mode & 0xE0) == 0x20:
            score += 2
            lo = (mode & 0x0F) in (0x0, 0x2, 0x3)   # LoROM, LoROM + S-DD1-style, SA-1
            if (off == 0x7FC0) == lo or (off == 0x40FFC0 and (mode & 0x0F) == 0x5): score += 1
        if 0x07 <= rsize <= 0x0D: score += 1
        if ssize <= 0x08: score += 1
        if region <= 0x14: score += 1
        if reset >= 0x8000: score += 2
        title = w[0x00:0x15]
        if all(0x20 <= c < 0x7F or 0xA1 <= c <= 0xDF for c in title) and any(c != 0x20 for c in title): score += 2
        if best is None or score > best["score"]:
            best = {"offset": off, "score": score, "map_mode": mode, "cart_type": ctype, "rom_size": rsize, "sram_size": ssize, "region": region,
                    "checksum": chk, "complement": comp, "checksum_pair": comp ^ chk == 0xFFFF, "chip": snes_chip(ctype, sub),
                    "battery": ctype in (0x02, 0x05, 0x06) or (ctype >= 0x03 and (ctype & 0x0F) in (0x05, 0x06, 0x09, 0x0A))}
    return best


def snes_chip(ctype: int, sub: int) -> str:
    """the special chip a cartridge type byte names ('' for a plain cartridge); 0xF_ names it in the expanded header's chip subtype byte"""
    if ctype < 0x03: return ""
    hi = ctype >> 4
    if hi == 0xF: return SNES_CUSTOM.get(sub, "custom")
    return SNES_CHIPS.get(hi, "unknown")


def snes_plausible(h: dict | None) -> bool:
    """a structurally plausible SNES cartridge header: the checksum pair holds, or the map mode, reset vector and title all fit"""
    return bool(h) and (h["score"] >= 9 or (h["checksum_pair"] and h["score"] >= 7))


# ---- the reference libraries (loaded once, read-only) ----
_LOCK = threading.Lock(); _SNES = None

def _site_path(*p):
    from common import site_path
    return site_path(*p)

def snes_library() -> dict:
    """site-data/snes/library.json indexed by payload SHA-1: {"by_sha1": {sha1: version}, "all_by_sha1": {sha1: [every version with
    it]}, "titles": {id: title}, "sizes": set of payload sizes}. Absent data gives an empty library (nothing is then identified as an
    SNES reference version)."""
    global _SNES
    with _LOCK:
        if _SNES is None:
            try: lib = json.load(open(_site_path("snes", "library.json"), encoding="utf-8"))
            except (OSError, ValueError): lib = {"titles": [], "versions": [], "payloads": {}}
            by = {}; every = {}; ids = {}; sizes = set()
            for v in lib.get("versions") or []:
                s = str(v.get("sha1") or "").lower()
                if s: by.setdefault(s, v); every.setdefault(s, []).append(v); sizes.add(int(v.get("size") or 0))
                if isinstance(v.get("id"), str): ids.setdefault(v["id"], v)
            _SNES = {"by_sha1": by, "all_by_sha1": every, "by_id": ids, "titles": {t["id"]: t for t in lib.get("titles") or []}, "sizes": sizes, "generated": lib.get("generated", "")}
        return _SNES

def reset_cache():
    global _SNES
    with _LOCK: _SNES = None

def snes_version(vid: str) -> dict | None:
    """the SNES library version with this id (the first 16 hex digits of its reference SHA-1), or None"""
    return snes_library()["by_id"].get(vid) if isinstance(vid, str) else None

def snes_known(v: dict | None) -> dict | None:
    """an SNES library version as a known version is described to the rest of the app (personal.match_known's form, with its system)"""
    if not v: return None
    t = snes_library()["titles"].get(v.get("title_id")) or {}
    return {"version_id": v["id"], "name": v.get("name") or "", "title": v.get("title") or t.get("title") or v.get("name") or "", "title_id": v.get("title_id") or "",
            "curated": bool(v.get("curated")), "game_system": "snes"}

def id_system(vid: str, personal_entries: dict | None = None) -> str | None:
    """the game system a game id names, from the records this computer has: an NES Game Library version, an SNES Game Library version, or
    one of the person's own games (its recorded system; a record without one is NES). None: the id is not known here, so nothing is said"""
    if not isinstance(vid, str) or not vid: return None
    if vid.startswith("p_"):
        e = (personal_entries or {}).get(vid)
        return (e.get("game_system") or "nes") if isinstance(e, dict) else None
    try:
        import personal
        if vid in personal._lib()["by_id"]: return "nes"
    except Exception: pass
    return "snes" if snes_version(vid) else None

def personal_entries(*carried) -> dict:
    """the person's own games as this computer records them, with the entries a document carries for games not recorded here (a
    collection's personal_library): {id: entry}. A record that cannot be read adds nothing (the document's own entries still count)"""
    out = {}
    for lst in carried:
        for e in lst if isinstance(lst, list) else []:
            if isinstance(e, dict) and isinstance(e.get("id"), str): out.setdefault(e["id"], e)
    try:
        import personal
        out.update({k: v for k, v in (personal.load_index().get("entries") or {}).items() if isinstance(v, dict)})
    except Exception: pass
    return out

def system_conflicts(*entry_lists, personal_entries: dict | None = None) -> list:
    """the games of a document's entry lists whose declared game_system is not the system their id names here (a selection whose game
    file is another system's): [id]. An entry that declares no system, or an id this computer does not know, is not a conflict"""
    out = []
    for lst in entry_lists:
        if not isinstance(lst, list): continue
        for it in lst:
            if not isinstance(it, dict) or not isinstance(it.get("game_system"), str): continue
            gid = it.get("version_id") or it.get("game_id") or it.get("id")
            have = id_system(gid, personal_entries)
            if have and have != it["game_system"]: out.append(str(gid))
    return out


def identify(h: dict) -> dict:
    """What a finished Identifier says the file is. Returns
      {"system": "nes"|"snes"|None, "known": version or None, "match": "file"|"payload"|None, "payload": {...}, "header": {...}, "unknown_reason": ...}
    NES known versions are looked up by personal.match_known (the NES library keyed by content SHA-256); SNES by SHA-1."""
    res = {"system": None, "known": None, "match": None, "file": {"sha256": h["file_sha256"], "sha1": h["file_sha1"], "crc32": h["file_crc32"], "size": h["size"]}}
    # NES first: its magic is explicit, and a headerless NES payload is known only by its exact content
    if h["nes_magic"] or h["size"] >= MIN_NES_CONTENT:
        try:
            import personal
            k = personal.match_known(h["nes_content_sha256"])
        except Exception:
            k = None
        if k:
            res.update(system="nes", known=k, match="payload", payload={"sha256": h["nes_content_sha256"], "size": h["nes_content_size"], "crc32": h["nes_content_crc32"]})
            return res
        if h["nes_magic"]:
            res.update(system="nes", payload={"sha256": h["nes_content_sha256"], "size": h["nes_content_size"], "crc32": h["nes_content_crc32"]})
            return res
    lib = snes_library()
    v = lib["by_sha1"].get(h["file_sha1"])
    if v:
        res.update(system="snes", known=v, match="file", payload={"sha1": h["file_sha1"], "sha256": h["file_sha256"], "crc32": h["file_crc32"], "size": h["size"], "prefix": 0},
                   header=h["snes_headers"].get(0))
        return res
    if h["size"] % 1024 == COPIER and "copier_sha1" in h:
        v = lib["by_sha1"].get(h["copier_sha1"])
        if v:
            res.update(system="snes", known=v, match="payload", payload={"sha1": h["copier_sha1"], "sha256": h["copier_sha256"], "crc32": h["copier_crc32"], "size": h["copier_size"], "prefix": COPIER},
                       header=h["snes_headers"].get(COPIER))
            return res
    # unknown SNES: only a structurally plausible internal header, at the base the length suggests
    base = COPIER if h["size"] % 1024 == COPIER else 0
    hd = h["snes_headers"].get(base); psize = h["size"] - base
    if snes_plausible(hd) and MIN_SNES_PAYLOAD <= psize <= MAX_SNES_PAYLOAD:
        pay = {"sha1": h["copier_sha1"], "sha256": h["copier_sha256"], "crc32": h["copier_crc32"], "size": h["copier_size"], "prefix": COPIER} if base else \
              {"sha1": h["file_sha1"], "sha256": h["file_sha256"], "crc32": h["file_crc32"], "size": h["size"], "prefix": 0}
        res.update(system="snes", payload=pay, header=hd)
    return res


def identify_bytes(data: bytes) -> dict:
    i = Identifier(len(data)); i.update(data); return identify(i.finish())


def identify_stream(read, declared: int | None = None, chunk: int = 1 << 20, cancel=lambda: False) -> dict:
    """read(n) -> bytes; reads to the end, at most `declared` bytes when given (more data is an error)"""
    i = Identifier(declared); n = 0
    while True:
        if cancel(): raise InterruptedError("canceled")
        b = read(chunk)
        if not b: break
        n += len(b)
        if declared is not None and n > declared: raise ValueError("more data than declared")
        i.update(b)
    return identify(i.finish())


def payload_key(res: dict) -> str:
    """the game key a library or collection uses for an identified file: NES known/personal content SHA-256 prefix; SNES known: the
    reference payload SHA-1 prefix; SNES unknown (personal): 'p_' + payload SHA-256 prefix"""
    p = res.get("payload") or {}
    if res.get("system") == "snes":
        if res.get("known"): return str(res["known"].get("id") or p.get("sha1", "")[:16])
        return "p_" + p.get("sha256", "")[:16]
    if res.get("system") == "nes":
        return (res["known"] or {}).get("version_id") or "p_" + p.get("sha256", "")[:16]
    return ""
