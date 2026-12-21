"""Deep ROM discovery: finds NES and SNES game files on this computer by their bytes, reads them only, and reports what it found.

What is searched (a scope): folders the person chose in the app's own dialog, whole drives the person chose, or the entire computer
(its local and removable drives; network drives only when the person includes them). Nothing found is copied, linked, imported or
changed here: the results list each game file's sources, and the person's final Add (elsewhere) copies a source after revalidate()
or materialize() has read its bytes again.

Identity comes only from bytes (rom_identity): never from a file or folder name, an extension, a volume label, an archive's member
names, sizes or checksums, or a title. Names and extensions are not even used to decide what to open: every file of at least
MIN_SNIFF bytes has its first SNIFF bytes read, and the bytes decide whether it is an archive, a compressed stream or a possible game.
Sizes decide only what is worth reading in full: a file can equal a reference version only if its length is one of the library's
payload lengths (with or without an NES header or an SNES copier prefix), so that test loses nothing; an NES file with its header
magic and an SNES-shaped file whose internal cartridge header is plausible are read too, to report them as unknown games.

Modes:
  fast       loose files and the members of one container level: a ZIP, 7-Zip, RAR or tar archive, or one gzip, bzip2 or xz
             compressed file (a compressed tar such as .tar.gz is one level). A container inside a container is not opened; each one
             is counted in the results as left for a thorough search.
  thorough   also containers inside containers, up to THOROUGH_DEPTH levels, within the limits below (each limit reached is reported).
Archive support: ZIP (stored, deflate, bzip2, LZMA; ZIP64) through Python's zipfile; gzip, bzip2, xz and tar through Python's own
modules, streamed; 7-Zip and RAR (1.5 to 4.x and 5) through the bundled read-only reader program (tools/archive-reader), one
process per archive, with a memory and processor-time limit. Encrypted archives and members are reported as encrypted: no password
is ever asked for. Split (multi-volume) archives are read as far as their first part goes; self-extracting programs are not opened
(only the start of a file is looked at, and found files are never run).

Limits (reported when reached, never silent): THOROUGH_DEPTH container levels; per file found on disk, unpacked bytes up to
max(EXPANSION_MIN, EXPANSION_FACTOR x its size); a nested archive is unpacked to a temporary file (under data_path("discovery"))
only when it is at most NESTED_MAX bytes and the drive keeps SPOOL_MARGIN free; the archive reader's memory (READER_MEMORY) and
processor time (READER_CPU_BASE + READER_CPU_PER_MB per MB of the archive). Files larger than MAX_GAME are never read as games.

Folders: links to other places (junctions, symbolic links, mount points) are not followed and are counted; a folder reached twice
(by another chosen folder, or another path to the same folder) is searched once; chosen folders inside other chosen folders are
merged. Files stored only online (cloud placeholders) are not opened, so nothing is downloaded; they are counted. The Windows
folder and Classic Cart Studio's own data folder are left out of every scope (unless a chosen folder is inside them) and the
results say so; the discovery folder itself is always left out.

Index (data_path("discovery", "index.sqlite")): every file read is recorded by its path, size, times and file ID with what was in
it. A later search (or a resumed one) reuses a record whose file is unchanged (size, write time, change time and file ID) instead
of reading it again; an archive identical (by SHA-256) to one already read is not unpacked again. A file whose size, write time or
identity changed while it was read gives no result: what it gave is withdrawn and the change is reported. One whose change time
alone moved (attributes, security or extended attributes, as an antivirus scan may set) keeps its results but is not recorded.
revalidate() never trusts the index: it reads the bytes, so a file changed in place with the same size and dates is caught.

Progress events (Job.status): "found" (a source, its group and its reference), "problem" (an error or a limit, with its text) and
"withdrawn" (a source taken back because its file changed while it was read; group_removed when its group has no source left).

Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import contextlib, ctypes, gzip, bz2, hashlib, json, lzma, os, queue, secrets, shutil, sqlite3, struct, subprocess, sys, tarfile, threading, time, zipfile, zlib
HERE = os.path.dirname(os.path.abspath(__file__)); _PIPE = os.path.normpath(os.path.join(HERE, "..", "rom-pipeline"))
for _p in (HERE, _PIPE):
    if _p not in sys.path: sys.path.insert(0, _p)
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
import rom_identity as RI
from regions import split_regions, region_group
import common
from common import data_path, FROZEN

SCHEMA = 1
MODES = ("fast", "thorough")
CHUNK = 1 << 20
SNIFF = 512                       # the first bytes of every file: enough for every container's magic (tar's is at 257)
MIN_SNIFF = 18                    # smaller files are neither a game nor an archive that could hold one
NES_MIN = RI.MIN_NES_CONTENT
MAX_GAME = 16 * 1024 * 1024 + 528 # the largest file ever read as a possible game (an NES header and trainer over 16 MiB)
SNES_BANK = 0x8000
THOROUGH_DEPTH = 5
EXPANSION_MIN = 2_000_000_000; EXPANSION_FACTOR = 50
NESTED_MAX = 4_000_000_000; SPOOL_MARGIN = 256_000_000
READER_MEMORY = 1_000_000_000; READER_CPU_BASE = 60; READER_CPU_PER_MB = 2
WORKERS = 4; QUEUE_MAX = 4096; PROBLEM_CAP = 2000; EXAMPLES = 5
CONTAINERS = ("zip", "7z", "rar", "tar", "gzip", "bzip2", "xz")
TRANSIENT = {"access_denied", "in_use", "unreadable", "no_reader", "limit_space", "limit_reader", "changed_during"}   # may pass: never remembered
# Windows file attributes
A_HIDDEN, A_SYSTEM, A_DIR, A_REPARSE, A_OFFLINE = 0x2, 0x4, 0x10, 0x400, 0x1000
A_RECALL_ON_OPEN, A_RECALL_ON_DATA_ACCESS = 0x40000, 0x400000
SURROGATE = 0x20000000            # a reparse tag with this bit names another place (symbolic link, junction, mount point)
ROOT_SYSTEM_NAMES = {"pagefile.sys", "hiberfil.sys", "swapfile.sys", "dumpstack.log.tmp", "dumpstack.log", "$recycle.bin", "system volume information"}

# the reasons a result or a problem carries (stored as these codes, shown in the person's language)
REASONS = {
    "unreadable": "studio.discovery.unreadable", "access_denied": "studio.discovery.access_denied", "in_use": "studio.discovery.in_use",
    "folder_unreadable": "studio.discovery.folder_unreadable", "encrypted_archive": "studio.discovery.encrypted_archive",
    "encrypted_entry": "studio.discovery.encrypted_entry", "damaged_archive": "studio.discovery.damaged_archive",
    "damaged_entry": "studio.discovery.damaged_entry", "unsupported": "studio.discovery.unsupported", "no_reader": "studio.discovery.no_reader",
    "nested_fast": "studio.discovery.nested_fast", "limit_depth": "studio.discovery.limit_depth", "limit_expansion": "studio.discovery.limit_expansion",
    "limit_nested_size": "studio.discovery.limit_nested_size", "limit_space": "studio.discovery.limit_space", "limit_reader": "studio.discovery.limit_reader",
    "changed_during": "studio.discovery.changed_during", "unknown_nes": "studio.discovery.unknown_nes", "unknown_snes": "studio.discovery.unknown_snes",
    "ambiguous": "studio.discovery.ambiguous", "excluded_windows": "studio.discovery.excluded_windows", "excluded_app_data": "studio.discovery.excluded_app_data",
    "excluded_discovery": "studio.discovery.excluded_discovery", "excluded_system": "studio.discovery.excluded_system", "excluded_chosen": "studio.discovery.excluded_chosen",
    "excluded_network": "studio.discovery.excluded_network", "excluded_not_ready": "studio.discovery.excluded_not_ready", "merged_root": "studio.discovery.merged_root",
    "missing_root": "studio.discovery.missing_root", "links_skipped": "studio.discovery.links_skipped", "cloud_skipped": "studio.discovery.cloud_skipped",
    "reval_verified": "studio.discovery.reval_verified", "reval_changed": "studio.discovery.reval_changed", "reval_missing": "studio.discovery.reval_missing",
    "reval_member_missing": "studio.discovery.reval_member_missing", "reval_unreadable": "studio.discovery.reval_unreadable",
    "nested_fast_count": "studio.discovery.nested_fast_count",
}
STAGES = {"listing": "studio.discovery.stage_listing", "reading": "studio.discovery.stage_reading", "paused": "studio.discovery.stage_paused",
          "done": "studio.discovery.stage_done", "canceled": "studio.discovery.stage_canceled", "failed": "studio.discovery.stage_failed",
          "interrupted": "studio.discovery.stage_interrupted"}


def text(reason: str, args: dict | None = None) -> str:
    """a stored reason in the person's language (a value a record lacks is left empty)"""
    k = REASONS.get(reason) or STAGES.get(reason)
    if not k: return reason
    import ccs_l10n
    a = {n: "" for n in (ccs_l10n.MESSAGES.get(k, {}).get("placeholders") or {})}; a.update(args or {})
    try: return T(k, **a)
    except (KeyError, IndexError, ValueError, TypeError): return reason


def mode_texts() -> list:
    return [{"id": "fast", "text": T("studio.discovery.mode_fast")}, {"id": "thorough", "text": T("studio.discovery.mode_thorough", depth=THOROUGH_DEPTH)}]


class Canceled(Exception): pass
class Limit(Exception):
    def __init__(self, reason: str, **args): super().__init__(reason); self.reason = reason; self.args_ = args
class Problem(Exception):
    def __init__(self, reason: str, **args): super().__init__(reason); self.reason = reason; self.args_ = args


# ============================================================ Windows file access (read only; no recall of cloud files) ============
NT = os.name == "nt"
if NT:
    import msvcrt
    from ctypes import wintypes
    _K = ctypes.WinDLL("kernel32", use_last_error=True)
    class _FT(ctypes.Structure): _fields_ = [("lo", wintypes.DWORD), ("hi", wintypes.DWORD)]
    class _BHFI(ctypes.Structure):
        _fields_ = [("attrs", wintypes.DWORD), ("ctime", _FT), ("atime", _FT), ("mtime", _FT), ("vol", wintypes.DWORD), ("size_hi", wintypes.DWORD),
                    ("size_lo", wintypes.DWORD), ("links", wintypes.DWORD), ("idx_hi", wintypes.DWORD), ("idx_lo", wintypes.DWORD)]
    class _BASIC(ctypes.Structure):
        _fields_ = [("created", ctypes.c_int64), ("accessed", ctypes.c_int64), ("written", ctypes.c_int64), ("changed", ctypes.c_int64), ("attrs", wintypes.DWORD)]
    _K.CreateFileW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, wintypes.LPVOID, wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE]
    _K.CreateFileW.restype = wintypes.HANDLE
    _K.GetFileInformationByHandle.argtypes = [wintypes.HANDLE, ctypes.POINTER(_BHFI)]; _K.GetFileInformationByHandle.restype = wintypes.BOOL
    _K.GetFileInformationByHandleEx.argtypes = [wintypes.HANDLE, ctypes.c_int, wintypes.LPVOID, wintypes.DWORD]; _K.GetFileInformationByHandleEx.restype = wintypes.BOOL
    _K.CloseHandle.argtypes = [wintypes.HANDLE]; _K.CloseHandle.restype = wintypes.BOOL
    _INVALID = wintypes.HANDLE(-1).value
    _EPOCH = 116444736000000000

def _ext(p: str) -> str:
    """the \\\\?\\ form Windows reads any length of path in"""
    if p.startswith("\\\\?\\"): return p
    if p.startswith("\\\\"): return "\\\\?\\UNC\\" + p[2:]
    return "\\\\?\\" + p

def _ns(t: int) -> int: return (t - _EPOCH) * 100 if t else 0

def _oserror(where: str) -> OSError:
    e = ctypes.get_last_error(); return OSError(e, ctypes.FormatError(e).strip(), where) if NT else OSError(where)

def _reason_of(e: OSError) -> tuple[str, dict]:
    w = getattr(e, "winerror", None) or getattr(e, "errno", None)
    if w in (5, 13): return "access_denied", {}
    if w in (32, 33): return "in_use", {}
    return "unreadable", {"error": (e.strerror or str(e))[:200]}

class Meta:
    __slots__ = ("path", "size", "mtime", "ctime", "vol", "fid", "attrs")
    def __init__(self, path, size, mtime, ctime, vol, fid, attrs=0):
        self.path, self.size, self.mtime, self.ctime, self.vol, self.fid, self.attrs = path, size, mtime, ctime, vol, fid, attrs
    def key(self) -> tuple: return (self.size, self.mtime, self.ctime, self.vol, self.fid)   # the index's: any change means read it again
    def written(self) -> tuple: return (self.size, self.mtime, self.vol, self.fid)   # what a change to the file's bytes moves

def _handle_meta(h, path: str) -> Meta:
    i = _BHFI()
    if not _K.GetFileInformationByHandle(h, ctypes.byref(i)): raise _oserror(path)
    b = _BASIC(); ch = 0
    if _K.GetFileInformationByHandleEx(h, 0, ctypes.byref(b), ctypes.sizeof(b)): ch = _ns(b.changed)
    return Meta(path, (i.size_hi << 32) | i.size_lo, _ns((i.mtime.hi << 32) | i.mtime.lo), ch, i.vol, (i.idx_hi << 32) | i.idx_lo, i.attrs)

def open_file(path: str):
    """(binary file object, Meta) for a file, read only, shared with other programs; never recalls a file stored online"""
    if not NT:
        f = open(path, "rb"); st = os.fstat(f.fileno())
        return f, Meta(path, st.st_size, st.st_mtime_ns, st.st_ctime_ns, st.st_dev, st.st_ino)
    h = _K.CreateFileW(_ext(path), 0x80000000, 7, None, 3, 0x08000000 | 0x00100000, None)   # GENERIC_READ, share all, OPEN_EXISTING, SEQUENTIAL_SCAN | OPEN_NO_RECALL
    if h == _INVALID or h is None: raise _oserror(path)
    try:
        m = _handle_meta(h, path)
        if m.attrs & A_DIR: raise IsADirectoryError(path)
        fd = msvcrt.open_osfhandle(h, os.O_RDONLY | os.O_BINARY)
    except BaseException:
        _K.CloseHandle(h); raise
    return open(fd, "rb", buffering=1 << 16), m

def stat_file(path: str) -> Meta | None:
    try:
        f, m = open_file(path); f.close(); return m
    except OSError: return None

class _Entry:
    __slots__ = ("name", "is_dir", "attrs", "tag", "size", "mtime", "ctime", "fid")

def list_dir(path: str, root: bool) -> tuple[tuple, list]:
    """((volume, folder ID), entries) of a folder. A folder that is itself a link is refused unless it is a chosen root."""
    if not NT:
        st = os.stat(path, follow_symlinks=root); out = []
        with os.scandir(path) as it:
            for d in it:
                e = _Entry(); e.name = d.name
                try:
                    s = d.stat(follow_symlinks=False); e.is_dir = d.is_dir(follow_symlinks=False); e.attrs = 0
                    e.tag = SURROGATE if d.is_symlink() else 0; e.size = s.st_size; e.mtime = s.st_mtime_ns; e.ctime = s.st_ctime_ns; e.fid = s.st_ino
                except OSError: continue
                out.append(e)
        return (st.st_dev, st.st_ino), out
    flags = 0x02000000 | (0 if root else 0x00200000)   # BACKUP_SEMANTICS (a folder), OPEN_REPARSE_POINT below a root
    h = _K.CreateFileW(_ext(path), 0x0001 | 0x00100000, 7, None, 3, flags, None)   # FILE_LIST_DIRECTORY | SYNCHRONIZE
    if h == _INVALID or h is None: raise _oserror(path)
    try:
        i = _BHFI()
        if not _K.GetFileInformationByHandle(h, ctypes.byref(i)): raise _oserror(path)
        if not root and i.attrs & A_REPARSE: raise OSError(4390, "a link", path)
        key = (i.vol, (i.idx_hi << 32) | i.idx_lo); out = []; buf = ctypes.create_string_buffer(1 << 16)
        while True:
            if not _K.GetFileInformationByHandleEx(h, 10, buf, len(buf)):   # FileIdBothDirectoryInfo
                err = ctypes.get_last_error()
                if err == 18: break   # no more files
                if err in (1, 50, 87) and not out: return key, _scandir_entries(path)   # a file system without this listing (some network shares)
                raise OSError(err, ctypes.FormatError(err).strip(), path)
            raw = buf.raw; off = 0
            while True:
                nxt, _, _, _, wt, ct, eof, _, attrs, nlen, ea = struct.unpack_from("<IIqqqqqqIII", raw, off)
                fid = struct.unpack_from("<q", raw, off + 96)[0]
                name = raw[off + 104: off + 104 + nlen].decode("utf-16-le", "surrogatepass")
                if name not in (".", ".."):
                    e = _Entry(); e.name = name; e.attrs = attrs; e.is_dir = bool(attrs & A_DIR); e.tag = ea if attrs & A_REPARSE else 0
                    e.size = eof; e.mtime = _ns(wt); e.ctime = _ns(ct); e.fid = fid & 0xFFFFFFFFFFFFFFFF; out.append(e)
                if not nxt: break
                off += nxt
        return key, out
    finally: _K.CloseHandle(h)

def _scandir_entries(path: str) -> list:
    out = []
    with os.scandir(_ext(path)) as it:
        for d in it:
            try: s = d.stat(follow_symlinks=False)
            except OSError: continue
            e = _Entry(); e.name = d.name; e.attrs = getattr(s, "st_file_attributes", 0); e.is_dir = bool(e.attrs & A_DIR)
            e.tag = getattr(s, "st_reparse_tag", 0) if e.attrs & A_REPARSE else 0; e.size = s.st_size; e.mtime = s.st_mtime_ns; e.ctime = s.st_ctime_ns; e.fid = 0
            out.append(e)
    return out

def _background(on: bool):
    """this thread's disk and processor priority lowered while it searches (Windows background mode)"""
    if NT:
        try: ctypes.windll.kernel32.SetThreadPriority(ctypes.windll.kernel32.GetCurrentThread(), 0x00010000 if on else 0x00020000)
        except Exception: pass


# ============================================================ drives and places ======================================================
def drives() -> list:
    """this computer's drives: [{path, kind: fixed|removable|network|cdrom|ramdisk, ready, label}]"""
    out = []
    if not NT: return [{"path": "/", "kind": "fixed", "ready": True, "label": ""}]
    import string
    mask = ctypes.windll.kernel32.GetLogicalDrives()
    for i, letter in enumerate(string.ascii_uppercase):
        if not mask & (1 << i): continue
        root = letter + ":\\"; t = ctypes.windll.kernel32.GetDriveTypeW(root)
        kind = {2: "removable", 3: "fixed", 4: "network", 5: "cdrom", 6: "ramdisk"}.get(t)
        if not kind: continue
        name = ctypes.create_unicode_buffer(261); fs = ctypes.create_unicode_buffer(261)
        ready = bool(ctypes.windll.kernel32.GetVolumeInformationW(root, name, 261, None, None, None, fs, 261)) if kind != "network" else os.path.isdir(root)
        out.append({"path": root, "kind": kind, "ready": ready, "label": name.value if ready else ""})
    return out


# ============================================================ the reference libraries (a snapshot per search) =======================
class Refs:
    """every reference version by the hashes identity uses (several versions with the same bytes make a file ambiguous) and the
    file lengths worth reading in full"""
    def __init__(self):
        import personal
        lib = personal._lib(); self.nes_titles = lib.get("titles") or {}
        self.nes: dict = {}; sizes = set(); self.any_size = False
        for v in (lib.get("by_id") or {}).values():
            for k in {v.get("content_sha256"), v.get("sha256")}:
                if k: self.nes.setdefault(k, []).append(v)
            s = int(v.get("size") or 0)
            if s: sizes.update((s, s + 16, s + 528, s - 16, s - 528))
            else: self.any_size = True
        sl = RI.snes_library(); self.snes_titles = sl.get("titles") or {}
        every = sl.get("all_by_sha1")
        self.snes = every if every is not None else {k: [v] for k, v in (sl.get("by_sha1") or {}).items()}
        for s in sl.get("sizes") or ():
            if s: sizes.update((s, s + RI.COPIER))
        self.sizes = {s for s in sizes if s >= NES_MIN}

    def size_wanted(self, size: int) -> bool:
        return self.any_size or size in self.sizes

    def ref(self, system: str, v: dict) -> dict:
        titles = self.nes_titles if system == "nes" else self.snes_titles
        t = titles.get(v.get("title_id")) or {}; reg = v.get("regions") if v.get("regions") is not None else v.get("region")
        names = split_regions(reg)   # the reference's own region names, sorted into the catalog's region groups (regions.py)
        return {"system": system, "id": str(v.get("id") or ""), "title": str(t.get("title") or v.get("title") or ""), "name": str(v.get("name") or ""),
                "region": ", ".join(names), "regions": names, "region_group": region_group(names), "rev": str(v.get("rev") or "")}

    def matches(self, h: dict) -> list:
        """[(system, version, payload)] every reference version these bytes are, without repeats"""
        out, seen = [], set()
        def add(system, vs, pay):
            for v in vs or ():
                k = (system, str(v.get("id") or id(v)))
                if k not in seen: seen.add(k); out.append((system, v, pay))
        if h["nes_magic"] or h["size"] >= NES_MIN:
            add("nes", self.nes.get(h["nes_content_sha256"]), _nes_payload(h))
        add("snes", self.snes.get(h["file_sha1"]), {"sha256": h["file_sha256"], "sha1": h["file_sha1"], "crc32": h["file_crc32"], "size": h["size"], "prefix": 0})
        if h["size"] % 1024 == RI.COPIER and h.get("copier_sha1"):
            add("snes", self.snes.get(h["copier_sha1"]), {"sha256": h["copier_sha256"], "sha1": h["copier_sha1"], "crc32": h["copier_crc32"], "size": h["copier_size"], "prefix": RI.COPIER})
        return out

def _nes_payload(h: dict) -> dict:
    return {"sha256": h["nes_content_sha256"], "crc32": h["nes_content_crc32"], "size": h["nes_content_size"]}

def snes_shape(size: int) -> bool:
    """a length an SNES cartridge image can have: whole 32 KB banks from 32 KB to 8 MB, after an optional 512-byte copier prefix"""
    p = size - (RI.COPIER if size % 1024 == RI.COPIER else 0)
    return RI.MIN_SNES_PAYLOAD <= p <= RI.MAX_SNES_PAYLOAD and p % SNES_BANK == 0

def classify(h: dict, refs: Refs) -> dict | None:
    """what a finished identity is: {status: identified|ambiguous|unknown, system, key, payload, reference|candidates, form}, or None
    (not a game file). Identity is the bytes alone."""
    ms = refs.matches(h); form = _form(h)
    if len(ms) > 1:
        pay = ms[0][2]
        return {"status": "ambiguous", "system": None, "key": "amb:" + pay["sha256"], "payload": pay, "candidates": [refs.ref(s, v) for s, v, _ in ms],
                "reason": "ambiguous", "args": {"count": len(ms)}, "form": form}
    if ms:
        s, v, pay = ms[0]
        if s == "snes": form = {"copier_prefix": pay.get("prefix", 0)}
        return {"status": "identified", "system": s, "key": f"{s}:{pay['sha256']}", "payload": pay, "reference": refs.ref(s, v), "form": form}
    r = RI.identify(h)
    if r.get("system") == "nes" and h["nes_magic"] and h["nes_content_size"] >= NES_MIN:
        pay = _nes_payload(h)
        return {"status": "unknown", "system": "nes", "key": "nes:" + pay["sha256"], "payload": pay, "reason": "unknown_nes", "args": {}, "form": form}
    if r.get("system") == "snes" and not r.get("known"):
        pay = r["payload"]
        if pay["size"] % SNES_BANK: return None
        hd = r.get("header") or {}
        return {"status": "unknown", "system": "snes", "key": "snes:" + pay["sha256"], "payload": {k: pay[k] for k in ("sha256", "sha1", "crc32", "size", "prefix")},
                "reason": "unknown_snes", "args": {}, "form": {"copier_prefix": pay.get("prefix", 0)},
                "header": {k: hd.get(k) for k in ("offset", "map_mode", "rom_size", "sram_size", "region", "chip", "battery", "checksum_pair")}}
    return None

def _form(h: dict) -> dict:
    if not h["nes_magic"]: return {"header": None}
    head = h["head"]; return {"header": "nes2" if (head[7] & 0x0C) == 0x08 else "ines", "trainer": bool(head[6] & 0x04)}


# ============================================================ identity records (stored in the index) ================================
def h_dump(h: dict) -> dict:
    d = dict(h); d["head"] = h["head"].hex(); d["snes_headers"] = {str(k): v for k, v in (h.get("snes_headers") or {}).items()}; return d

def h_load(d: dict) -> dict:
    h = dict(d); h["head"] = bytes.fromhex(d.get("head") or ""); h["snes_headers"] = {int(k): v for k, v in (d.get("snes_headers") or {}).items()}; return h


# ============================================================ byte sources ==========================================================
def sniff(b: bytes) -> str | None:
    """what the first bytes say a file is: a container kind, "nes" (an NES header), or None"""
    if b[:4] in (b"PK\x03\x04", b"PK\x05\x06", b"PK\x07\x08"): return "zip"
    if b[:6] == b"7z\xbc\xaf\x27\x1c": return "7z"
    if b[:7] == b"Rar!\x1a\x07\x00" or b[:8] == b"Rar!\x1a\x07\x01\x00": return "rar"
    if b[:3] == b"\x1f\x8b\x08": return "gzip"
    if b[:3] == b"BZh" and len(b) >= 10 and 0x31 <= b[3] <= 0x39 and b[4:10] in (b"\x31\x41\x59\x26\x53\x59", b"\x17\x72\x45\x38\x50\x90"): return "bzip2"
    if b[:6] == b"\xfd7zXZ\x00": return "xz"
    if len(b) >= 512 and b[257:262] == b"ustar" and _tar_sum_ok(b): return "tar"
    if b[:4] == RI.NES_MAGIC: return "nes"
    return None

def _tar_sum_ok(b: bytes) -> bool:
    try: want = int(b[148:156].replace(b"\0", b" ").strip() or b"-1", 8)
    except ValueError: return False
    return want == sum(b[:148]) + 256 + sum(b[156:512])

def read_full(stream, n: int) -> bytes:
    out = bytearray()
    while len(out) < n:
        b = stream.read(n - len(out))
        if not b: break
        out += b
    return bytes(out)

class Prefixed:
    """a stream whose first bytes were already read (they are given back first)"""
    def __init__(self, prefix: bytes, stream): self.p = prefix; self.s = stream
    def read(self, n: int = -1) -> bytes:
        if self.p:
            if n is None or n < 0: b = self.p + self.s.read(); self.p = b""; return b
            b = self.p[:n]; self.p = self.p[n:]
            if len(b) < n: b += self.s.read(n - len(b))
            return b
        return self.s.read(n)
    def readable(self): return True

class Counted:
    """unpacked bytes charged to a file's expansion budget as they are read (a decompression bomb stops at the budget)"""
    def __init__(self, stream, ctx): self.s = stream; self.ctx = ctx
    def read(self, n: int = -1) -> bytes:
        b = self.s.read(n if n is not None and n >= 0 else CHUNK)
        self.ctx.charge(len(b)); return b
    def readable(self): return True

class DiskCounted:
    """a file read from the disk, its bytes counted for the search's statistics (zipfile seeks through it)"""
    def __init__(self, f, job): self.f = f; self.job = job
    def read(self, n: int = -1) -> bytes:
        b = self.f.read(n); self.job.count("bytes_read", len(b)); return b
    def seek(self, *a): return self.f.seek(*a)
    def tell(self): return self.f.tell()
    def seekable(self): return True
    def readable(self): return True
    def close(self): pass


# ============================================================ the archive reader program (7-Zip and RAR) ============================
def reader_binary() -> str | None:
    """the archive reader installed with the application (verified against the installation's file list), or a development build"""
    env = os.environ.get("CCS_ARCHIVE_READER")
    if env and os.path.isfile(env): return env
    if FROZEN:
        import bundle_integrity as bi
        try: return next(p for p in bi.require("archive-reader") if p.lower().endswith("ccs-archive-reader.exe"))
        except (bi.ComponentError, StopIteration): return None
    p = os.path.join(HERE, "..", "archive-reader", "build", "ccs-archive-reader.exe")
    return os.path.abspath(p) if os.path.isfile(p) else None

class ReaderGone(Exception):
    def __init__(self, reason: str, **args): super().__init__(reason); self.reason = reason; self.args_ = args

class _Job:
    """a Windows job object: the reader's memory and processor-time limits, and it ends with this process"""
    def __init__(self, proc, memory: int, cpu_s: int):
        self.h = None
        if not NT: return
        class BASIC(ctypes.Structure):
            _fields_ = [("user", ctypes.c_int64), ("job_user", ctypes.c_int64), ("flags", ctypes.c_uint32), ("minws", ctypes.c_size_t), ("maxws", ctypes.c_size_t),
                        ("procs", ctypes.c_uint32), ("affinity", ctypes.c_size_t), ("prio", ctypes.c_uint32), ("sched", ctypes.c_uint32)]
        class EXT(ctypes.Structure):
            _fields_ = [("basic", BASIC), ("io", ctypes.c_uint64 * 6), ("proc_mem", ctypes.c_size_t), ("job_mem", ctypes.c_size_t), ("peak_proc", ctypes.c_size_t), ("peak_job", ctypes.c_size_t)]
        k = ctypes.windll.kernel32; k.CreateJobObjectW.restype = ctypes.c_void_p
        h = k.CreateJobObjectW(None, None)
        if not h: return
        x = EXT(); x.basic.flags = 0x2 | 0x100 | 0x400 | 0x2000   # PROCESS_TIME, PROCESS_MEMORY, DIE_ON_UNHANDLED_EXCEPTION, KILL_ON_JOB_CLOSE
        x.basic.user = cpu_s * 10_000_000; x.proc_mem = memory
        k.SetInformationJobObject.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_void_p, ctypes.c_uint32]
        k.AssignProcessToJobObject.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
        if k.SetInformationJobObject(h, 9, ctypes.byref(x), ctypes.sizeof(x)) and k.AssignProcessToJobObject(h, int(proc._handle)): self.h = h
        else: k.CloseHandle(ctypes.c_void_p(h))
    def close(self):
        if self.h: ctypes.windll.kernel32.CloseHandle(ctypes.c_void_p(self.h)); self.h = None

class Reader:
    """one archive read by the reader program, entry by entry (protocol in tools/archive-reader/reader.c)"""
    def __init__(self, exe: str, path: str, archive_size: int):
        flags = (0x08000000 | 0x00004000) if NT else 0   # CREATE_NO_WINDOW, BELOW_NORMAL_PRIORITY_CLASS
        self.p = subprocess.Popen([exe, path], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, creationflags=flags)
        self.job = _Job(self.p, READER_MEMORY, READER_CPU_BASE + READER_CPU_PER_MB * max(1, archive_size // 1_000_000))
        self.raw = 0; self.entry = None
        t, b = self._frame()
        if t != b"V": self._gone()
    def _frame(self):
        h = read_full(self.p.stdout, 5)
        if len(h) < 5: return None, b""
        n = struct.unpack("<I", h[1:])[0]; b = read_full(self.p.stdout, n)
        if len(b) < n: return None, b""
        return h[:1], b
    def _send(self, code: bytes, arg: int = 0):
        try: self.p.stdin.write(code + struct.pack("<Q", arg)); self.p.stdin.flush()
        except OSError: pass
    def _gone(self):
        try: rc = self.p.wait(10)
        except subprocess.TimeoutExpired: self.p.kill(); rc = self.p.wait()
        if NT and rc in (0x705, 1816, 0xC0000044, 0xC0000017): raise ReaderGone("limit_reader")   # a job limit (time or memory) ended it
        raise ReaderGone("damaged_archive", error=f"the archive reader stopped ({rc})")
    def next(self) -> dict | None:
        """the next entry's header, or None at the end. An archive error raises Problem."""
        t, b = self._frame()
        if t is None: self._gone()
        d = json.loads(b.decode("utf-8", "replace") or "{}")
        if "raw" in d: self.raw = max(self.raw, int(d["raw"] or 0))
        if t == b"Z": return None
        if t == b"X":
            if d.get("enc"): raise Problem("encrypted_archive")
            if "alloc" in str(d.get("error") or "").lower(): raise Problem("limit_reader")   # the memory limit
            raise Problem("damaged_archive", error=str(d.get("error") or "")[:200])
        if t != b"H": self._gone()
        self.entry = EntryStream(self, d); return d
    def close(self):
        try:
            if self.p.poll() is None: self._send(b"Q"); self.p.wait(5)
        except Exception: pass
        if self.p.poll() is None:
            try: self.p.kill(); self.p.wait(5)
            except Exception: pass
        for s in (self.p.stdin, self.p.stdout):
            try: s.close()
            except Exception: pass
        self.job.close()

class EntryStream:
    """the current entry's bytes: read(n) asks the reader for the next n bytes (P), finish() ends the entry (S)"""
    def __init__(self, r: Reader, hdr: dict): self.r = r; self.hdr = hdr; self.sent = 0; self.eof = False; self.done = False; self.buf = bytearray()
    def read(self, n: int = -1) -> bytes:
        if n is None or n < 0: n = CHUNK
        while len(self.buf) < n and not self.eof and not self.done:
            self.r._send(b"P", self.sent + max(n - len(self.buf), 1))
            while True:
                t, b = self.r._frame()
                if t is None: self.r._gone()
                if t == b"D": self.buf += b; self.sent += len(b); continue
                d = json.loads(b.decode("utf-8", "replace") or "{}")
                if "raw" in d: self.r.raw = max(self.r.raw, int(d["raw"] or 0))
                if t == b"K": self.eof = bool(d.get("eof")); break
                if t == b"E":
                    self.done = True
                    if d.get("error"): raise Problem("encrypted_entry" if d.get("enc") else "damaged_entry", error=str(d.get("error"))[:200])
                    self.eof = bool(d.get("eof")); break
                self.r._gone()
        out = bytes(self.buf[:n]); del self.buf[:n]; return out
    def finish(self):
        if self.done: return
        self.done = True; self.r._send(b"S")
        t, b = self.r._frame()
        if t is None: self.r._gone()
        if t != b"E": self.r._gone()
        d = json.loads(b.decode("utf-8", "replace") or "{}")
        if "raw" in d: self.r.raw = max(self.r.raw, int(d["raw"] or 0))
        if d.get("fatal"): raise Problem("damaged_archive", error=str(d.get("error") or "")[:200])
    def readable(self): return True


# ============================================================ the index =============================================================
def _pkey(path: str) -> bytes: return hashlib.sha256(os.path.normcase(path).encode("utf-8", "surrogatepass")).digest()[:16]

class Index:
    def __init__(self, path: str):
        os.makedirs(os.path.dirname(path), exist_ok=True)
        self.lock = threading.RLock(); self.db = sqlite3.connect(path, check_same_thread=False, isolation_level=None, timeout=30)
        self.db.execute("PRAGMA journal_mode=WAL"); self.db.execute("PRAGMA synchronous=NORMAL")
        self.db.execute("CREATE TABLE IF NOT EXISTS files (k BLOB PRIMARY KEY, size INT, mtime INT, ctime INT, vol INT, fid INT, mode TEXT, complete INT, rec TEXT) WITHOUT ROWID")
        self.db.execute("CREATE TABLE IF NOT EXISTS archives (sha256 TEXT PRIMARY KEY, size INT, mode TEXT, complete INT, rec TEXT)")
        self.db.execute("CREATE INDEX IF NOT EXISTS archives_size ON archives(size)")
        self.db.execute("CREATE TABLE IF NOT EXISTS jobs (id TEXT PRIMARY KEY, created REAL, updated REAL, state TEXT, mode TEXT, scope TEXT, results TEXT)")
        self.pending = 0; self.db.execute("BEGIN")
    def file(self, m: Meta, mode: str) -> dict | None:
        with self.lock:
            r = self.db.execute("SELECT size, mtime, ctime, vol, fid, mode, complete, rec FROM files WHERE k=?", (_pkey(m.path),)).fetchone()
        if not r or tuple(r[:5]) != m.key(): return None
        rec = json.loads(r[7]) if r[7] else {}
        return rec if _fits(r[5], r[6], rec, mode) else None
    def put_file(self, m: Meta, mode: str, complete: bool, rec: dict | None):
        with self.lock:
            self.db.execute("INSERT OR REPLACE INTO files VALUES (?,?,?,?,?,?,?,?,?)", (_pkey(m.path), *m.key(), mode, int(complete), json.dumps(rec, separators=(",", ":")) if rec else None))
            self._tick()
    def archive(self, sha: str, mode: str) -> dict | None:
        with self.lock: r = self.db.execute("SELECT mode, complete, rec FROM archives WHERE sha256=?", (sha,)).fetchone()
        if not r: return None
        rec = json.loads(r[2])
        return rec if _fits(r[0], r[1], rec, mode) else None
    def put_archive(self, sha: str, size: int, mode: str, complete: bool, rec: dict):
        with self.lock: self.db.execute("INSERT OR REPLACE INTO archives VALUES (?,?,?,?,?)", (sha, size, mode, int(complete), json.dumps(rec, separators=(",", ":")))); self._tick()
    def put_job(self, jid: str, created: float, state: str, mode: str, scope: dict, results: dict | None):
        with self.lock:
            self.db.execute("INSERT OR REPLACE INTO jobs VALUES (?,?,?,?,?,?,?)", (jid, created, time.time(), state, mode, json.dumps(scope), json.dumps(results) if results is not None else None))
            self.commit()
            old = [r[0] for r in self.db.execute("SELECT id FROM jobs ORDER BY created DESC LIMIT -1 OFFSET 20")]
            for o in old: self.db.execute("DELETE FROM jobs WHERE id=?", (o,))
            self.commit()
    def job(self, jid: str) -> dict | None:
        with self.lock: r = self.db.execute("SELECT id, created, updated, state, mode, scope, results FROM jobs WHERE id=?", (jid,)).fetchone()
        if not r: return None
        return {"id": r[0], "created": r[1], "updated": r[2], "state": r[3], "mode": r[4], "scope": json.loads(r[5] or "{}"), "results": json.loads(r[6]) if r[6] else None}
    def jobs(self) -> list:
        with self.lock: rows = self.db.execute("SELECT id, created, updated, state, mode, scope FROM jobs ORDER BY created DESC").fetchall()
        return [{"id": r[0], "created": r[1], "updated": r[2], "state": r[3], "mode": r[4], "scope": json.loads(r[5] or "{}")} for r in rows]
    def _tick(self):
        self.pending += 1
        if self.pending >= 500: self.commit()
    def commit(self):
        with self.lock:
            try: self.db.execute("COMMIT")
            except sqlite3.OperationalError: pass
            self.db.execute("BEGIN"); self.pending = 0
    def close(self):
        with self.lock:
            try: self.db.execute("COMMIT")
            except sqlite3.OperationalError: pass
            self.db.close()

def _fits(was: str, complete, rec: dict, mode: str) -> bool:
    """whether a record made by one mode answers another: a fast record whose file held no container inside a container answers a
    thorough search; a thorough record that opened no container inside a container answers a fast one"""
    if was == mode: return True
    if mode == "thorough": return bool(complete)
    return not rec.get("deep")

_INDEX = None; _INDEX_LOCK = threading.Lock()
def index() -> Index:
    global _INDEX
    with _INDEX_LOCK:
        if _INDEX is None: _INDEX = Index(data_path("discovery", "index.sqlite"))
        return _INDEX

def reset_index():
    """close the index (tests point the data folder somewhere else between cases)"""
    global _INDEX
    with _INDEX_LOCK:
        if _INDEX is not None: _INDEX.close(); _INDEX = None

def spool_dir() -> str: return data_path("discovery", "spool")


# ============================================================ one file found on the disk ============================================
class FileCtx:
    """what reading one file found: game files (by their container chain), problems, and its expansion budget"""
    def __init__(self, job, meta: Meta):
        self.job = job; self.meta = meta; self.items: list = []; self.problems: list = []; self.complete = True; self.deep = False
        self.budget = max(EXPANSION_MIN, EXPANSION_FACTOR * meta.size); self.unpacked = 0
    def charge(self, n: int):
        self.unpacked += n; self.job.count("bytes_unpacked", n)
        if self.unpacked > self.budget: raise Limit("limit_expansion", size=_size_text(self.budget))
    def problem(self, chain: list, reason: str, kind: str | None = None, **args):
        kind = kind or ("limit" if reason.startswith("limit") else "error")
        if kind == "nested": self.complete = False
        self.problems.append({"chain": chain, "reason": reason, "kind": kind, "args": args})
    def check(self): self.job.checkpoint()

def _size_text(n: int) -> str:
    try:
        import ccs_l10n
        return ccs_l10n.format_size(ccs_l10n.locale(), int(n))
    except Exception: return f"{n:,} B"

def _el(fmt: str, name: str | None, index: int) -> dict: return {"format": fmt, "name": name or "", "index": index}

def scan_bytes(ctx: FileCtx, chain: list, stream, size: int | None, prefix: bytes, depth: int, path: str | None = None, seekable=None):
    """one byte source (a loose file at depth 0, or a member): opens it as a container, or reads it as a possible game"""
    kind = sniff(prefix)
    if kind in CONTAINERS:
        if depth >= ctx.job.max_depth:
            if ctx.job.mode == "fast": ctx.problem(chain, "nested_fast", "nested")
            else: ctx.problem(chain, "limit_depth", depth=THOROUGH_DEPTH)
            return
        if depth >= 1: ctx.deep = True
        return open_container(ctx, chain, kind, stream, size, prefix, depth, path, seekable)
    plan = plan_read(ctx.job.refs, size, prefix)
    if not plan: return
    if plan == "check-snes" and seekable is not None:
        if not _snes_windows_plausible(seekable, size): return
        plan = "read"
    h = identify_stream(ctx, Prefixed(prefix, stream), size, plan)
    if h: ctx.items.append({"chain": chain, "h": h_dump(h)}); ctx.job.found(ctx.meta, chain, h)

def plan_read(refs: Refs, size: int | None, prefix: bytes) -> str | None:
    """whether a byte source is worth reading in full: "read", "check-snes" (its cartridge header decides), or None"""
    if prefix[:4] == RI.NES_MAGIC: return "read" if size is None or size <= MAX_GAME else None
    if size is None: return "read"
    if size < NES_MIN or size > MAX_GAME: return None
    if refs.size_wanted(size): return "read"
    if snes_shape(size): return "check-snes"
    return None

def _snes_check_ok(ident, size: int, upto: int) -> bool | None:
    """True/False once the bytes read so far decide whether the SNES cartridge header is plausible; None: read further"""
    base = RI.COPIER if size % 1024 == RI.COPIER else 0
    ws = {}
    for off in RI.SNES_HEADER_AT:
        a, z = base + off - RI.WIN_BEFORE, base + off + RI.WIN_AFTER
        if z <= upto: ws[off] = bytes(ident.win[(a, z)])
    if RI.snes_plausible(RI.snes_header(ws, size - base)): return True
    last = max(base + off + RI.WIN_AFTER for off in RI.SNES_HEADER_AT if off + RI.WIN_AFTER <= size - base)
    return False if upto >= last else None

def _snes_windows_plausible(f, size: int) -> bool:
    """a loose file's SNES cartridge header windows, read by seeking (a few hundred bytes)"""
    base = RI.COPIER if size % 1024 == RI.COPIER else 0; ws = {}
    try:
        for off in RI.SNES_HEADER_AT:
            a = base + off - RI.WIN_BEFORE
            if off + RI.WIN_AFTER > size - base: continue
            f.seek(a); ws[off] = read_full(f, RI.WIN_BEFORE + RI.WIN_AFTER)
        f.seek(SNIFF)
    except OSError: return False
    return RI.snes_plausible(RI.snes_header(ws, size - base))

def identify_stream(ctx: FileCtx, stream, size: int | None, plan: str) -> dict | None:
    """the identity of a byte source read to its end (at most MAX_GAME bytes); None when it is not a game file after all"""
    ident = RI.Identifier(size); n = 0; deciding = plan == "check-snes"
    while True:
        ctx.check()
        want = CHUNK
        b = stream.read(want)
        if not b: break
        n += len(b)
        if n > MAX_GAME: return None
        ident.update(b)
        if deciding:
            ok = _snes_check_ok(ident, size, n)
            if ok is False: return None
            if ok: deciding = False
    if size is not None and n != size: raise Problem("damaged_entry", error=f"{n} of {size} bytes")
    if deciding: return None
    return ident.finish()


def open_container(ctx: FileCtx, chain: list, kind: str, stream, size, prefix: bytes, depth: int, path: str | None, seekable):
    job = ctx.job
    job.count("archives_opened")
    if kind in ("zip", "7z", "rar") and path is None and seekable is None:
        with spooled(ctx, chain, Prefixed(prefix, stream), size) as sp:
            if sp is None: return
            return open_container(ctx, chain, kind, None, os.path.getsize(sp), prefix, depth, sp, None)
    if kind == "zip": return _zip(ctx, chain, seekable if seekable is not None else path, depth)
    if kind in ("7z", "rar"): return _reader(ctx, chain, kind, path, size, depth)
    src = Prefixed(prefix, stream)
    if kind == "tar": return _tar(ctx, chain, src, depth + 1)
    el = _el(kind, None, 0)
    try:
        inner = Counted({"gzip": lambda: gzip.GzipFile(fileobj=src, mode="rb"), "bzip2": lambda: bz2.BZ2File(src, "rb"), "xz": lambda: lzma.LZMAFile(src, "rb")}[kind](), ctx)
        ip = read_full(inner, SNIFF)
    except (OSError, EOFError, zlib.error, lzma.LZMAError, ValueError) as e:
        return ctx.problem(chain + [el], "damaged_archive", error=str(e)[:200])
    try:
        if sniff(ip) == "tar": return _tar(ctx, chain + [el], Prefixed(ip, inner), depth + 1)   # a compressed tar: one level
        scan_bytes(ctx, chain + [el], inner, None, ip, depth + 1)
    except (OSError, EOFError, zlib.error, lzma.LZMAError) as e:
        ctx.problem(chain + [el], "damaged_archive", error=str(e)[:200])

@contextlib.contextmanager
def spooled(ctx: FileCtx, chain: list, stream, size: int | None):
    """a nested archive unpacked to a temporary file (zipfile and the reader need a file); None when a limit stops it"""
    d = spool_dir(); os.makedirs(d, exist_ok=True)
    if size is not None and size > NESTED_MAX: ctx.problem(chain, "limit_nested_size", size=_size_text(NESTED_MAX)); yield None; return
    try: free = shutil.disk_usage(d).free
    except OSError: free = None
    if free is not None and (size or 0) + SPOOL_MARGIN > free: ctx.problem(chain, "limit_space"); yield None; return
    p = os.path.join(d, f"job-{ctx.job.id}-{secrets.token_hex(6)}.part")
    try:
        n = 0
        with open(p, "wb") as out:
            while True:
                ctx.check(); b = stream.read(CHUNK)
                if not b: break
                n += len(b)
                if n > NESTED_MAX: ctx.problem(chain, "limit_nested_size", size=_size_text(NESTED_MAX)); break
                out.write(b)
        yield p if n <= NESTED_MAX else None
    finally:
        try: os.remove(p)
        except OSError: pass

def _zip(ctx: FileCtx, chain: list, src, depth: int):
    try: z = zipfile.ZipFile(src)
    except (zipfile.BadZipFile, OSError, ValueError, EOFError) as e: return ctx.problem(chain, "damaged_archive", error=str(e)[:200])
    with z:
        try: infos = z.infolist()
        except Exception as e: return ctx.problem(chain, "damaged_archive", error=str(e)[:200])
        for i, m in enumerate(infos):
            ctx.check(); el = _el("zip", m.filename, i); ctx.job.count("members")
            if m.is_dir() or (m.external_attr >> 16) & 0o170000 == 0o120000: continue
            if m.flag_bits & 0x1: ctx.problem(chain + [el], "encrypted_entry"); continue
            if m.file_size < MIN_SNIFF: continue
            try:
                with z.open(m) as f:
                    cf = Counted(f, ctx); prefix = read_full(cf, SNIFF)
                    scan_bytes(ctx, chain + [el], cf, m.file_size, prefix, depth + 1)
            except NotImplementedError as e: ctx.problem(chain + [el], "unsupported", error=str(e)[:200])
            except RuntimeError as e: ctx.problem(chain + [el], "encrypted_entry" if "encrypt" in str(e).lower() or "password" in str(e).lower() else "damaged_entry", error=str(e)[:200])
            except (zipfile.BadZipFile, zlib.error, EOFError, lzma.LZMAError, OSError, ValueError) as e: ctx.problem(chain + [el], "damaged_entry", error=str(e)[:200])

def _reader(ctx: FileCtx, chain: list, kind: str, path: str, size: int, depth: int):
    exe = reader_binary()
    if not exe: return ctx.problem(chain, "no_reader")
    try: r = Reader(exe, path, size or 0)
    except OSError: return ctx.problem(chain, "no_reader")
    except ReaderGone as g: return ctx.problem(chain, g.reason, **g.args_)
    try:
        while True:
            ctx.check()
            try: hdr = r.next()
            except Problem as p: return ctx.problem(chain, p.reason, **p.args_)
            if hdr is None: break
            ctx.job.count("members")
            el = _el(kind, hdr.get("name") or "", int(hdr.get("i") or 0)); es = r.entry
            try:
                if hdr.get("type") != "file": continue
                if hdr.get("enc"): ctx.problem(chain + [el], "encrypted_entry"); continue
                sz = hdr.get("size")
                if sz is not None and sz < MIN_SNIFF: continue
                before = ctx.unpacked
                cs = Counted(es, ctx); prefix = read_full(cs, SNIFF)
                scan_bytes(ctx, chain + [el], cs, sz, prefix, depth + 1)
                # a far higher unpacked-to-read ratio than any game archive has: stop (an archive built to exhaust the reader)
                if ctx.unpacked > 64_000_000 and r.raw and ctx.unpacked / r.raw > 2000: raise Limit("limit_expansion", size=_size_text(ctx.unpacked))
            except Problem as p: ctx.problem(chain + [el], p.reason, **p.args_)
            finally:
                if not es.done:
                    try: es.finish()
                    except Problem as p: return ctx.problem(chain, p.reason, **p.args_)
        if not chain: ctx.job.count("bytes_read", r.raw)   # a nested archive's bytes come from a temporary file, not from the disk searched
    except ReaderGone as g: ctx.problem(chain, g.reason, **g.args_)
    finally: r.close()

def _tar(ctx: FileCtx, chain: list, stream, depth: int):
    try: tf = tarfile.open(fileobj=stream, mode="r|")
    except (tarfile.TarError, OSError, EOFError, zlib.error) as e: return ctx.problem(chain, "damaged_archive", error=str(e)[:200])
    i = -1
    try:
        for m in tf:
            i += 1; ctx.check(); ctx.job.count("members"); el = _el("tar", m.name, i)
            if not m.isreg() or m.size < MIN_SNIFF: continue
            f = tf.extractfile(m)
            if f is None: continue
            prefix = read_full(f, SNIFF)
            scan_bytes(ctx, chain + [el], f, m.size, prefix, depth)
    except (tarfile.TarError, OSError, EOFError, zlib.error, lzma.LZMAError) as e: ctx.problem(chain, "damaged_archive", error=str(e)[:200])
    finally:
        try: tf.close()
        except Exception: pass


# ============================================================ a search ==============================================================
class Job:
    def __init__(self, jid: str, scope: dict, mode: str, roots: list, exclusions: list, notes: list, workers: int = WORKERS, background: bool = True):
        self.id = jid; self.scope = scope; self.mode = mode; self.max_depth = 1 if mode == "fast" else THOROUGH_DEPTH
        self.roots = roots; self.excluded = exclusions; self.notes = notes; self.workers = max(1, workers); self.background = background
        self.refs = Refs(); self.index = index(); self.lock = threading.RLock(); self.created = time.time()
        self.state = "listing"; self.started = None; self.active_s = 0.0; self.resumed_at = None
        self.pause_ev = threading.Event(); self.pause_ev.set(); self.cancel_ev = threading.Event()
        self.q: queue.Queue = queue.Queue(QUEUE_MAX); self.walk_done = False
        self.c = {k: 0 for k in ("folders", "files_found", "bytes_found", "files_done", "bytes_done", "bytes_read", "bytes_unpacked", "reused", "archives_opened",
                                 "archives_reused", "members", "nested_skipped", "links_skipped", "cloud_skipped", "problems")}
        self.link_examples: list = []; self.cloud_examples: list = []; self.current = ""
        self.groups: dict = {}; self.sources: dict = {}; self.problems: list = []; self.events: list = []; self.seq = 0
        self.problem_counts: dict = {}; self.nested: list = []; self.error = None; self.threads: list = []

    # ---- control ----
    def checkpoint(self):
        if self.cancel_ev.is_set(): raise Canceled()
        if not self.pause_ev.is_set():
            self.pause_ev.wait()
            if self.cancel_ev.is_set(): raise Canceled()
    def count(self, k: str, n: int = 1):
        with self.lock: self.c[k] = self.c.get(k, 0) + n
    def pause(self):
        with self.lock:
            if self.state in ("listing", "reading"):
                self.pause_ev.clear(); self._account(); self.prior = self.state; self.state = "paused"; self._save()
                return True
            return False
    def resume(self):
        with self.lock:
            if self.state == "paused":
                self.state = getattr(self, "prior", "reading"); self.resumed_at = time.time(); self.pause_ev.set(); return True
            return False
    def cancel(self):
        with self.lock:
            if self.state in ("done", "canceled", "failed"): return False
            self.cancel_ev.set(); self.pause_ev.set(); return True
    def _account(self):
        if self.resumed_at: self.active_s += time.time() - self.resumed_at; self.resumed_at = None
    def elapsed(self) -> float: return self.active_s + (time.time() - self.resumed_at if self.resumed_at else 0)

    # ---- results ----
    def _event(self, e: dict):
        self.seq += 1; e["seq"] = self.seq; self.events.append(e)
        if len(self.events) > 20000: del self.events[:5000]
    def found(self, meta: Meta, chain: list, h: dict):
        cl = classify(h, self.refs)
        if not cl: return
        with self.lock:
            sid = source_id(meta.path, chain)
            if sid in self.sources: return
            g = self.groups.get(cl["key"])
            if g is None:
                g = {k: v for k, v in cl.items() if k not in ("form", "args")}; g["sources"] = []
                if cl.get("reason"): g["text"] = text(cl["reason"], cl.get("args"))
                self.groups[cl["key"]] = g
            src = {"id": sid, "path": meta.path, "chain": chain, "display": display(meta.path, chain), "size": h["size"], "form": cl["form"],
                   "details": {"file_sha256": h["file_sha256"], "file_sha1": h["file_sha1"], "file_crc32": h["file_crc32"], "header_hex": h["head"].hex() if h["nes_magic"] else "",
                               "container": {"size": meta.size, "mtime": meta.mtime, "ctime": meta.ctime, "vol": meta.vol, "fid": meta.fid}}}
            g["sources"].append(src); self.sources[sid] = (src, cl["key"])
            self._event({"type": "found", "status": cl["status"], "group": cl["key"], "system": cl["system"], "reference": cl.get("reference"), "source": src})
    def withdraw(self, meta: Meta, items: list):
        """takes back what one file gave while it was read (it changed meanwhile): its sources leave the results, a group left with no
        source goes, and a "withdrawn" event tells a page that already shows them"""
        with self.lock:
            for it in items:
                sid = source_id(meta.path, it["chain"]); hit = self.sources.pop(sid, None)
                if hit is None: continue
                src, key = hit; g = self.groups.get(key)
                if g is not None:
                    g["sources"] = [x for x in g["sources"] if x["id"] != sid]
                    if not g["sources"]: del self.groups[key]
                self._event({"type": "withdrawn", "group": key, "source": sid, "group_removed": key not in self.groups})
    def add_problem(self, path: str, p: dict):
        """a problem, a limit reached, or a container left for a thorough search (counted; the first ones kept as examples)"""
        with self.lock:
            rec = {"path": path, "chain": p["chain"], "display": display(path, p["chain"]), "kind": p["kind"], "reason": p["reason"], "args": p.get("args") or {}}
            if p["kind"] == "nested":
                self.c["nested_skipped"] += 1
                if len(self.nested) < EXAMPLES * 4: rec["text"] = text(p["reason"], p.get("args")); self.nested.append(rec)
                return
            self.problem_counts[p["reason"]] = self.problem_counts.get(p["reason"], 0) + 1; self.c["problems"] += 1
            if len(self.problems) >= PROBLEM_CAP: return
            rec["text"] = text(p["reason"], p.get("args")); self.problems.append(rec); self._event({"type": "problem", **rec})

    def results(self) -> dict:
        with self.lock:
            out = {"identified": [], "unknown": [], "ambiguous": []}
            for g in self.groups.values(): out[g["status"]].append(g)
            for k in out: out[k] = sorted(out[k], key=lambda g: ((g.get("reference") or {}).get("title") or "", g["key"]))
            errors = [p for p in self.problems if p["kind"] == "error"]; limits = [p for p in self.problems if p["kind"] == "limit"]
            nested = {"count": self.c["nested_skipped"], "examples": list(self.nested)}
            if self.mode == "fast" and self.c["nested_skipped"]: nested["text"] = text("nested_fast_count", {"count": self.c["nested_skipped"]})
            return {"schema": SCHEMA, "job": self.id, "mode": self.mode, "identified": out["identified"], "unknown": out["unknown"], "ambiguous": out["ambiguous"],
                    "errors": errors, "limits": limits, "nested": nested,
                    "problem_counts": dict(self.problem_counts), "problems_capped": self.c["problems"] > len(self.problems),
                    "exclusions": self.exclusion_list(), "stats": dict(self.c), "state": self.state, "details_fields": DETAILS_FIELDS}
    def exclusion_list(self) -> list:
        out = [dict(x, text=text(x["reason"], x.get("args"))) for x in self.excluded + self.notes]
        if self.c["links_skipped"]: out.append({"reason": "links_skipped", "args": {"count": self.c["links_skipped"]}, "examples": self.link_examples, "text": text("links_skipped", {"count": self.c["links_skipped"]})})
        if self.c["cloud_skipped"]: out.append({"reason": "cloud_skipped", "args": {"count": self.c["cloud_skipped"]}, "examples": self.cloud_examples, "text": text("cloud_skipped", {"count": self.c["cloud_skipped"]})})
        return out
    def status(self, cursor: int = 0, limit: int = 500) -> dict:
        with self.lock:
            ev = [e for e in self.events if e["seq"] > cursor][:limit]
            el = self.elapsed(); c = dict(self.c); eta = None
            if self.walk_done and self.state == "reading" and el > 5 and c["bytes_done"] > 0:
                left = max(0, c["bytes_found"] - c["bytes_done"]); rate = c["bytes_done"] / el
                if rate > 0: eta = int(left / rate)
            counts = {k: sum(1 for g in self.groups.values() if g["status"] == k) for k in ("identified", "unknown", "ambiguous")}
            return {"job": self.id, "mode": self.mode, "state": self.state, "stage_text": text(self.state), "listing_done": self.walk_done, "elapsed_s": round(el, 1),
                    "eta_s": eta, "current": self.current, "counts": c, "results": counts, "problems": c["problems"], "events": ev,
                    "cursor": ev[-1]["seq"] if ev else max(cursor, 0), "more": bool(ev) and ev[-1]["seq"] < self.seq, "error": self.error}

    # ---- running ----
    def start(self):
        self.started = self.resumed_at = time.time()
        t = threading.Thread(target=self._run, name=f"discovery-{self.id}", daemon=True); self.threads.append(t); t.start()
    def _run(self):
        try:
            workers = [threading.Thread(target=self._worker, daemon=True) for _ in range(self.workers)]
            for w in workers: w.start()
            try: self._walk()
            except Canceled: pass
            finally:
                self.walk_done = True
                for _ in workers: self.q.put(None)
            for w in workers: w.join()
            with self.lock:
                self._account(); self.state = "canceled" if self.cancel_ev.is_set() else "done"
        except Exception as e:   # an unexpected failure ends the search with its reason; what was found stays
            with self.lock: self._account(); self.state = "failed"; self.error = str(e)[:300]
        finally:
            try: self.index.commit()
            except Exception: pass
            self._save(); _cleanup_spool(self.id)
    def _save(self):
        try: self.index.put_job(self.id, self.created, self.state, self.mode, self.scope, self.results())
        except Exception: pass

    def _walk(self):
        if self.background: _background(True)
        visited = set(); exl = [os.path.normcase(x["path"]) for x in self.excluded if x.get("path")]
        def excluded(p):
            n = os.path.normcase(p); return any(n == x or n.startswith(x.rstrip("\\/") + os.sep) for x in exl)
        for root in self.roots:
            self.checkpoint()
            if os.path.isfile(root) and not os.path.isdir(root):
                m = stat_file(root)
                if m: self._queue(m)
                continue
            stack = [(root, True)]
            while stack:
                self.checkpoint()
                d, is_root = stack.pop()
                if excluded(d): continue
                try: key, entries = list_dir(d, is_root)
                except OSError as e:
                    if getattr(e, "errno", None) == 4390 or getattr(e, "winerror", None) == 4390: continue
                    r, a = _reason_of(e); self._problem_at(d, [], "folder_unreadable", "error", error=a.get("error") or e.strerror or "")
                    continue
                if key in visited and key != (0, 0): continue
                visited.add(key); self.count("folders"); self.current = d
                top = len(d) <= 3 or (d.startswith("\\\\") and d.count("\\") <= 3)
                subs = []
                for e in sorted(entries, key=lambda e: e.name.lower()):
                    full = os.path.join(d, e.name)
                    if top and e.name.lower() in ROOT_SYSTEM_NAMES: self._note_system(); continue
                    if e.attrs & A_REPARSE and e.tag & SURROGATE:
                        with self.lock:
                            self.c["links_skipped"] += 1
                            if len(self.link_examples) < EXAMPLES: self.link_examples.append(full)
                        continue
                    if e.is_dir:
                        if e.attrs & (A_RECALL_ON_OPEN | A_RECALL_ON_DATA_ACCESS | A_OFFLINE): self._cloud(full); continue
                        subs.append(full); continue
                    if e.attrs & (A_RECALL_ON_DATA_ACCESS | A_OFFLINE | A_RECALL_ON_OPEN): self._cloud(full); continue
                    if e.size < MIN_SNIFF: continue
                    self._queue(Meta(full, e.size, e.mtime, e.ctime, key[0], e.fid, e.attrs))
                for s in reversed(subs):
                    if not excluded(s): stack.append((s, False))
        with self.lock:
            if self.state == "listing": self.state = "reading"
    def _cloud(self, p: str):
        with self.lock:
            self.c["cloud_skipped"] += 1
            if len(self.cloud_examples) < EXAMPLES: self.cloud_examples.append(p)
    def _note_system(self):
        with self.lock:
            if not any(n["reason"] == "excluded_system" for n in self.notes): self.notes.append({"reason": "excluded_system", "args": {}})
    def _queue(self, m: Meta):
        with self.lock: self.c["files_found"] += 1; self.c["bytes_found"] += m.size
        while True:
            self.checkpoint()
            try: self.q.put(m, timeout=0.5); return
            except queue.Full: continue
    def _problem_at(self, path: str, chain: list, reason: str, kind: str = "error", **args):
        self.add_problem(path, {"chain": chain, "reason": reason, "kind": kind, "args": args})

    def _worker(self):
        if self.background: _background(True)
        while True:
            m = self.q.get()
            if m is None: return
            try:
                self.checkpoint(); self._file(m)
            except Canceled:
                while True:   # drain so the walker is never left blocked
                    try:
                        if self.q.get_nowait() is None: return
                    except queue.Empty: time.sleep(0.05)
            except Exception as e:
                self._problem_at(m.path, [], "unreadable", error=str(e)[:200])
            with self.lock: self.c["files_done"] += 1; self.c["bytes_done"] += m.size

    def _replay(self, m: Meta, rec: dict):
        for it in rec.get("items") or []: self.found(m, it["chain"], h_load(it["h"]))
        for p in rec.get("problems") or []: self.add_problem(m.path, p)

    def _file(self, listed: Meta):
        rec = self.index.file(listed, self.mode)
        if rec is not None:
            self.count("reused"); self._replay(listed, rec); return
        try: f, m = open_file(listed.path)
        except OSError as e:
            r, a = _reason_of(e); return self._problem_at(listed.path, [], r, **a)
        self.current = listed.path
        with f:
            ctx = FileCtx(self, m); df = DiskCounted(f, self); store_archive = False
            try:
                prefix = read_full(df, SNIFF); kind = sniff(prefix)
                if kind in CONTAINERS and self._archive_reuse(ctx, df, m, kind): pass
                else:
                    if kind in CONTAINERS: f.seek(0); df = DiskCounted(f, self); prefix = read_full(df, SNIFF)
                    scan_bytes(ctx, [], df, m.size, prefix, 0, path=m.path, seekable=df if kind in ("zip", None, "nes") else None)
                    store_archive = kind in CONTAINERS
            except Limit as l: ctx.problem([], l.reason, **l.args_)
            except Problem as p: ctx.problem([], p.reason, **p.args_)
            except OSError as e:
                r, a = _reason_of(e); ctx.problem([], r, **a)
        after = stat_file(m.path)
        if after is None or after.written() != m.written():   # its size, write time or identity changed while it was read
            self.withdraw(m, ctx.items)
            ctx.problems = [{"chain": [], "reason": "changed_during", "kind": "error", "args": {}}]; ctx.items = []
        elif after.ctime != m.ctime:
            # only its change time moved (Windows records attribute, security and extended-attribute changes there, which an
            # antivirus program's scan can make): the results stand, since a found file's bytes are read again before it is used,
            # but nothing is remembered, so the next search reads the file again
            pass
        elif not any(p["reason"] in TRANSIENT for p in ctx.problems):   # a passing problem is not remembered: the next search reads the file again
            self.index.put_file(m, self.mode, ctx.complete, {"items": ctx.items, "problems": ctx.problems, "deep": ctx.deep} if (ctx.items or ctx.problems or ctx.deep) else None)
            if store_archive: self._archive_store(ctx, m)   # only an archive that stayed the same while it was read
        for p in ctx.problems: self.add_problem(m.path, p)

    def _archive_reuse(self, ctx: FileCtx, df, m: Meta, kind: str) -> bool:
        """an archive byte for byte the same as one read before (any path, this search or an earlier one) is not unpacked again: its
        record is used. Finding that out reads it once (its SHA-256), which is far cheaper than unpacking it."""
        ctx.sha = _sha_file(df, ctx)
        rec = self.index.archive(ctx.sha, self.mode)
        if rec is None: return False
        self.count("archives_reused")
        for it in rec.get("items") or []:
            ctx.items.append(it); self.found(m, it["chain"], h_load(it["h"]))
        ctx.problems.extend(rec.get("problems") or []); ctx.complete = bool(rec.get("complete", True)); ctx.deep = bool(rec.get("deep"))
        return True
    def _archive_store(self, ctx: FileCtx, m: Meta):
        sha = getattr(ctx, "sha", None)
        if sha and not any(p["reason"] in TRANSIENT for p in ctx.problems):
            self.index.put_archive(sha, m.size, self.mode, ctx.complete, {"items": ctx.items, "problems": ctx.problems, "complete": ctx.complete, "deep": ctx.deep})

def _sha_file(df, ctx: FileCtx) -> str:
    h = hashlib.sha256(); df.seek(0)
    while True:
        ctx.check(); b = df.read(CHUNK)
        if not b: break
        h.update(b)
    df.seek(0); return h.hexdigest()

def _cleanup_spool(jid: str):
    d = spool_dir()
    try:
        for n in os.listdir(d):
            if n.startswith("job-" + jid + "-") and n.endswith(".part"):
                try: os.remove(os.path.join(d, n))
                except OSError: pass
    except OSError: pass

DETAILS_FIELDS = ["details", "payload", "header", "form", "chain"]   # technical fields a review screen shows only on request

def source_id(path: str, chain: list) -> str:
    return hashlib.sha256((os.path.normcase(path) + "\0" + json.dumps([(c["format"], c["name"], c["index"]) for c in chain])).encode("utf-8", "surrogatepass")).hexdigest()[:16]

def display(path: str, chain: list) -> str:
    return " > ".join([path] + [c["name"] or c["format"] for c in chain])


# ============================================================ scopes ================================================================
def plan_scope(scope: dict) -> tuple[list, list, list]:
    """(roots, exclusions, notes) for a scope: {"kind": "folders"|"drives"|"computer", "paths": [...], "drives": [...],
    "include_network": bool, "exclude": [...]}. Paths are full Windows paths the person chose (checked by the caller)."""
    kind = scope.get("kind"); notes, roots = [], []
    if kind == "folders":
        for p in scope.get("paths") or []:
            if os.path.exists(p): roots.append(os.path.normpath(p))
            else: notes.append({"reason": "missing_root", "args": {"path": p}, "path": p})
    elif kind in ("drives", "computer"):
        want = {d.upper() for d in scope.get("drives") or []}
        for d in drives():
            if kind == "drives" and d["path"].upper() not in want: continue
            if d["kind"] == "network" and not scope.get("include_network"):
                if kind == "computer": notes.append({"reason": "excluded_network", "args": {"path": d["path"]}, "path": d["path"]})
                else: roots.append(d["path"]) if d["path"].upper() in want else None
                continue
            if not d["ready"]: notes.append({"reason": "excluded_not_ready", "args": {"path": d["path"]}, "path": d["path"]}); continue
            roots.append(d["path"])
        for d in want - {x["path"].upper() for x in drives()}: notes.append({"reason": "missing_root", "args": {"path": d}, "path": d})
    else: raise ValueError("scope")
    # chosen folders inside other chosen folders are searched once, with the outer one
    keep = []
    for r in sorted(set(roots), key=lambda p: (len(p), p.lower())):
        n = os.path.normcase(r)
        outer = next((k for k in keep if n == os.path.normcase(k) or n.startswith(os.path.normcase(k).rstrip("\\/") + os.sep)), None)
        if outer: notes.append({"reason": "merged_root", "args": {"path": r, "outer": outer}, "path": r}); continue
        keep.append(r)
    ex = []
    def under(p, base): n, b = os.path.normcase(p), os.path.normcase(base).rstrip("\\/"); return n == b or n.startswith(b + os.sep)
    disc = data_path("discovery"); ex.append({"reason": "excluded_discovery", "args": {"path": disc}, "path": disc})
    for reason, p in (("excluded_windows", os.environ.get("SystemRoot") or os.environ.get("windir") or ""), ("excluded_app_data", common.DATA_ROOT)):
        if p and not any(under(r, p) for r in keep): ex.append({"reason": reason, "args": {"path": p}, "path": p})
    for p in scope.get("exclude") or []: ex.append({"reason": "excluded_chosen", "args": {"path": p}, "path": p})
    return keep, ex, notes


# ============================================================ searches by ID ========================================================
JOBS: dict = {}; JOBS_LOCK = threading.Lock()

def start(scope: dict, mode: str, workers: int = WORKERS, background: bool = True, jid: str | None = None) -> Job:
    if mode not in MODES: raise ValueError("mode")
    with JOBS_LOCK:
        if any(j.state in ("listing", "reading", "paused") for j in JOBS.values()): raise RuntimeError("busy")
        roots, ex, notes = plan_scope(scope)
        j = Job(jid or secrets.token_hex(6), scope, mode, roots, ex, notes, workers, background); JOBS[j.id] = j
    j._save(); j.start(); return j

def get(jid: str) -> Job | None:
    with JOBS_LOCK: return JOBS.get(jid)

def resume_saved(jid: str, **kw) -> Job:
    """a search that ended before it finished (canceled, or the app closed during it) run again under the same ID: everything the
    index holds from it is used without reading again"""
    rec = index().job(jid)
    if not rec: raise KeyError(jid)
    with JOBS_LOCK:
        old = JOBS.get(jid)
        if old and old.state in ("listing", "reading", "paused"): raise RuntimeError("busy")
        JOBS.pop(jid, None)
    return start(rec["scope"], rec["mode"], jid=jid, **kw)

def saved_jobs() -> list:
    out = []
    for r in index().jobs():
        live = get(r["id"]); st = live.state if live else ("interrupted" if r["state"] in ("listing", "reading", "paused") else r["state"])
        out.append({**r, "state": st, "stage_text": text(st)})
    return out

def results(jid: str) -> dict | None:
    j = get(jid)
    if j: return j.results()
    rec = index().job(jid)
    return rec and rec.get("results")

def find_source(jid: str, sid: str) -> dict | None:
    j = get(jid)
    if j:
        with j.lock:
            s = j.sources.get(sid); return s and s[0]
    r = results(jid) or {}
    for k in ("identified", "unknown", "ambiguous"):
        for g in r.get(k) or []:
            for s in g.get("sources") or []:
                if s.get("id") == sid: return s
    return None


# ============================================================ revalidation and use of a source ======================================
def _descend(path: str, chain: list, sink, stack: contextlib.ExitStack):
    """streams the bytes at the end of a chain into sink(stream) (reads them again; raises Problem("reval_...") when gone)"""
    f, m = open_file(path); stack.enter_context(f)
    cur, cur_path, seek = f, path, f
    for lvl, el in enumerate(chain):
        last = lvl == len(chain) - 1; fmt = el["format"]
        if fmt in ("zip", "7z", "rar") and cur_path is None:
            tmp = os.path.join(spool_dir(), f"reval-{secrets.token_hex(6)}.part"); os.makedirs(spool_dir(), exist_ok=True)
            stack.callback(lambda p=tmp: os.path.exists(p) and os.remove(p))
            with open(tmp, "wb") as out: shutil.copyfileobj(cur, out, CHUNK)
            cur_path = tmp; seek = None
        if fmt == "zip":
            z = stack.enter_context(zipfile.ZipFile(seek if seek is not None else cur_path))
            infos = z.infolist()
            if el["index"] >= len(infos) or infos[el["index"]].filename != el["name"]: raise Problem("reval_member_missing")
            cur = stack.enter_context(z.open(infos[el["index"]]))
        elif fmt in ("7z", "rar"):
            exe = reader_binary()
            if not exe: raise Problem("no_reader")
            r = Reader(exe, cur_path, os.path.getsize(cur_path)); stack.callback(r.close)
            while True:
                hdr = r.next()
                if hdr is None: raise Problem("reval_member_missing")
                if int(hdr.get("i") or 0) == el["index"]:
                    if (hdr.get("name") or "") != el["name"]: raise Problem("reval_member_missing")
                    if hdr.get("enc"): raise Problem("encrypted_entry")
                    cur = r.entry; break
                r.entry.finish()
        elif fmt == "tar":
            tf = stack.enter_context(tarfile.open(fileobj=cur, mode="r|")); found = None
            for i, mm in enumerate(tf):
                if i == el["index"]:
                    if mm.name != el["name"] or not mm.isreg(): raise Problem("reval_member_missing")
                    found = tf.extractfile(mm); break
            if found is None: raise Problem("reval_member_missing")
            cur = found
        elif fmt in ("gzip", "bzip2", "xz"):
            cur = {"gzip": lambda s: gzip.GzipFile(fileobj=s, mode="rb"), "bzip2": lambda s: bz2.BZ2File(s, "rb"), "xz": lambda s: lzma.LZMAFile(s, "rb")}[fmt](cur)
        else: raise Problem("reval_member_missing")
        cur_path = None; seek = None
    return sink(cur), m

def revalidate(src: dict, copy_to: str | None = None) -> dict:
    """reads a source's bytes again, now, whatever the index says: {"state": verified|changed|missing|member_missing|unreadable,
    "reason", "text", "identity"?}. copy_to: also writes the bytes there while reading them (materialize)."""
    path = src["path"]; chain = src.get("chain") or []; want = (src.get("details") or {}).get("file_sha256")
    def out(state, reason, **a): return {"state": state, "reason": reason, "text": text(reason, a), **({"error": a["error"]} if "error" in a else {})}
    if not os.path.exists(path): return out("missing", "reval_missing")
    def sink(stream):
        ident = RI.Identifier(); n = 0
        w = open(copy_to, "wb") if copy_to else None
        try:
            while True:
                b = stream.read(CHUNK)
                if not b: break
                n += len(b)
                if n > MAX_GAME: raise Problem("reval_changed")
                ident.update(b)
                if w: w.write(b)
        finally:
            if w: w.close()
        return ident.finish()
    try:
        with contextlib.ExitStack() as st: h, m = _descend(path, chain, sink, st)
    except Problem as p:
        if p.reason == "reval_member_missing": return out("member_missing", "reval_member_missing")
        if p.reason == "reval_changed": return out("changed", "reval_changed")
        return out("unreadable", "reval_unreadable", error=text(p.reason, p.args_))
    except FileNotFoundError: return out("missing", "reval_missing")
    except ReaderGone as g: return out("unreadable", "reval_unreadable", error=text(g.reason, g.args_))
    except (OSError, EOFError, zipfile.BadZipFile, tarfile.TarError, zlib.error, lzma.LZMAError, RuntimeError, NotImplementedError) as e:
        return out("unreadable", "reval_unreadable", error=str(e)[:200])
    if h["file_sha256"] != want: return out("changed", "reval_changed")
    r = out("verified", "reval_verified"); r["identity"] = {k: h[k] for k in ("file_sha256", "file_sha1", "file_crc32", "size")}
    return r

@contextlib.contextmanager
def materialize(src: dict):
    """the source's bytes in a temporary file, verified while they were copied (the same bytes the search found); the file is removed
    when the block ends. Raises ValueError with the reason's text when the source is no longer the same."""
    d = spool_dir(); os.makedirs(d, exist_ok=True); p = os.path.join(d, f"use-{secrets.token_hex(8)}.bin")
    try:
        r = revalidate(src, copy_to=p)
        if r["state"] != "verified": raise ValueError(r["text"])
        yield p
    finally:
        try: os.remove(p)
        except OSError: pass
