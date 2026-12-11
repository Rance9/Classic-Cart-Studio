r"""The save store of Classic Cart Studio for Windows: the same plain-file store the fixed-game apps' host gives the shared player
(tools/game-app/host/electron/save-store.js), for this app's own data folder (common.DATA_ROOT: CCS_STUDIO_DATA when set). The shared
saved-games model (tools/rom-pipeline/studio/ccs-saves.js, ccs-game-saves/2) runs in the page and reads and writes through it.

  /data/<plain names>   -> <data folder>/<plain names>, only under the names of saved games and the player's settings (SAVE_NAMES); the
                           rest of the data folder (collections, library, covers) is never listed, read or written through it
  list()                every such file's name and size, nothing read: [(path, size)]
  all()                 every such file: [(path, bytes)]
  limits()              the most it holds: {"files": 4000, "bytes": 256 MiB}; listing refuses more, and a put that would leave more (a
                        replaced save counted at its new size) is refused before anything is written
  get(path)             bytes or None
  apply(job)            {"op": "put", "p", "bytes"} | {"op": "del", "p"} | {"op": "move", "p", "to"}
  lock_state(path)      an earlier native player's /data/saves/<content>/session.lock: "live" (a program holds it open), "held" (nobody
                        did: this store now holds it itself until close(), so no native player can open that game meanwhile), "gone"
  close()               lets go of every native lock this store holds

One writer per data folder: hold_writer(data folder) takes an exclusive hold on <data folder>\saves-writer.lock (beside the saved games,
never one of them) before the store is used and keeps it until released; Windows releases it when the program ends, also after a crash,
so a crashed run never blocks the next. Whether it is in use is the hold itself, never the file's age or contents. writer_busy(data folder)
asks without holding (the Studio asks before it restores or imports saves). The store's cached sizes rely on this.

The data folder is the trusted anchor, taken as it resolved when the store was made. EVERY call checks the whole chain again from it
(the anchor still a real folder, every folder on the way real, the file a plain file): a link or junction anywhere is refused and nothing
is read or changed through it; a hard-linked save is refused. A save is written completely (every byte, honoring each write's count) to a
new staging file, flushed, closed, the chain checked once more, then renamed over the save; any failure keeps the previous save, and the
staging copy is removed only where the whole chain still checks out (otherwise it is left where it is). Each check is made just before its
use; a folder replaced by a link in that instant is not detected.
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import os, re, stat
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)

SEG = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]*$")
RESERVED = re.compile(r"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?$", re.I)
SAVE_NAMES = frozenset({"saves", "games", "prefs", "journal", "ccs-root.json", "player-settings.json", "player-pads.json", "player-assign.json",
                        "player-display.json", "game-settings"})
LIMITS = {"files": 4000, "bytes": 256 * 1024 * 1024, "write": 16 * 1024 * 1024, "depth": 8, "stalls": 3}
_LINK_TAGS = (0xA000000C, 0xA0000003)   # symbolic link, junction (mount point); other reparse kinds (cloud files) are ordinary files

class StoreError(Exception):
    def __init__(self, why: str, code: str = "store"):
        super().__init__(why); self.ccs_why = why; self.code = code

def _lstat(p):
    try: return os.lstat(p)
    except (FileNotFoundError, NotADirectoryError): return None

def _is_link(st) -> bool:
    return stat.S_ISLNK(st.st_mode) or getattr(st, "st_reparse_tag", 0) in _LINK_TAGS

# what a refusal names (the subject of its message: each message is a select over these): anchor() data_folder or documents;
# owned_dir() folder, saves_folder or export_folder; plain_file() file, that_file, lock, save, save_copy or saved_file (with shown)
def anchor(p: str, what: str) -> str:
    """an existing folder accepted as it resolves (the data folder may itself sit behind a link the person or Windows made)"""
    try: real = os.path.realpath(p, strict=True)
    except OSError: raise StoreError(T("studio.save_store.not_found", subject=what), "anchor")
    if not os.path.isdir(real): raise StoreError(T("studio.save_store.not_folder", subject=what), "anchor")
    return real

def owned_dir(anchor_path: str, segs, create: bool = False, what: str = "folder"):
    """anchor/segs..., the anchor still a real folder and every step below it a real folder; None when missing and not created"""
    st = _lstat(anchor_path)
    if st is None: raise StoreError(T("studio.save_store.not_found", subject=what), "anchor")
    if _is_link(st): raise StoreError(T("studio.save_store.link", subject=what, shown=""), "redirect")
    if not stat.S_ISDIR(st.st_mode): raise StoreError(T("studio.save_store.not_folder", subject=what), "anchor")
    p = anchor_path
    for s in segs:
        if not s or s in (".", "..") or "/" in s or "\\" in s: raise StoreError(T("studio.save_store.bad_name", subject=what), "name")
        p = os.path.join(p, s); st = _lstat(p)
        if st is None:
            if not create: return None
            try: os.mkdir(p)
            except FileExistsError: pass
            st = _lstat(p)
            if st is None: raise StoreError(T("studio.save_store.not_made", subject=what), "create")
        if _is_link(st): raise StoreError(T("studio.save_store.link_in_path", subject=what, name=s), "redirect")
        if not stat.S_ISDIR(st.st_mode): raise StoreError(T("studio.save_store.file_in_path", subject=what, name=s), "notdir")
    return p

def plain_file(d: str, name: str, what: str = "file", shown: str = ""):
    """d/name as a plain file: (path, stat or None); a link, a folder or a hard-linked file is refused (shown: the name a saved_file
    refusal names)"""
    p = os.path.join(d, name); st = _lstat(p)
    if st is None: return p, None
    if _is_link(st): raise StoreError(T("studio.save_store.link", subject=what, shown=shown), "redirect")
    if not stat.S_ISREG(st.st_mode): raise StoreError(T("studio.save_store.not_plain", subject=what, shown=shown), "notfile")
    if st.st_nlink > 1: raise StoreError(T("studio.save_store.hard_link", subject=what, shown=shown), "hardlink")
    return p, st

# ---- exclusive holds: a file opened with no sharing (Windows; Proton's Windows layer the same), released by the operating system when the
# program ends; elsewhere an flock. Never through a link (the chain is checked first; the last name is opened without following it) ----
if os.name == "nt":
    import ctypes, ctypes.wintypes as _wt
    _k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    _CreateFileW = _k32.CreateFileW; _CreateFileW.restype = _wt.HANDLE
    _CreateFileW.argtypes = [_wt.LPCWSTR, _wt.DWORD, _wt.DWORD, _wt.LPVOID, _wt.DWORD, _wt.DWORD, _wt.HANDLE]
    _CloseHandle = _k32.CloseHandle; _CloseHandle.argtypes = [_wt.HANDLE]
    _INVALID = _wt.HANDLE(-1).value
    def _exclusive(path: str, create: bool):
        """a handle with no sharing; "busy" when another program has the file open; None when it is not there (and create is false)"""
        h = _CreateFileW(path, 0x80000000 | 0x40000000, 0, None, 4 if create else 3, 0x80 | 0x00200000, None)   # read/write, share none, OPEN_ALWAYS/EXISTING, normal + open-reparse-point
        if h == _INVALID or h is None:
            err = ctypes.get_last_error()
            if err in (32, 33): return "busy"     # ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
            if err in (2, 3): return None         # not found
            raise StoreError(T("studio.save_store.lock_could_not_opened_error", error=err), "lock")
        return h
    def _release(h) -> None:
        try: _CloseHandle(h)
        except OSError: pass
else:
    import fcntl
    def _exclusive(path: str, create: bool):
        try: fd = os.open(path, os.O_RDWR | (os.O_CREAT if create else 0) | getattr(os, "O_NOFOLLOW", 0), 0o644)
        except FileNotFoundError: return None
        try: fcntl.flock(fd, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError: os.close(fd); return "busy"
        return fd
    def _release(fd) -> None:
        try: os.close(fd)
        except OSError: pass

class WriterHold:
    def __init__(self, h): self._h = h
    def release(self) -> None:
        if self._h is not None: _release(self._h); self._h = None
    def held(self) -> bool: return self._h is not None

WRITER_FILE = "saves-writer.lock"
def hold_writer(data_anchor: str) -> WriterHold:
    """the one writer of this data folder's saved games, until released (or this program ends)"""
    st = _lstat(os.path.join(data_anchor, WRITER_FILE))
    if st is not None and (_is_link(st) or not stat.S_ISREG(st.st_mode)): raise StoreError(T("studio.save_store.app_s_saved_games_lock_not"), "redirect")
    h = _exclusive(os.path.join(data_anchor, WRITER_FILE), True)
    if h == "busy": raise StoreError(T("studio.save_store.app_s_saved_games_use_now"), "busy")
    return WriterHold(h)

def writer_busy(data_root: str) -> bool:
    """another program holds this data folder's saved games now (asked without keeping the hold)"""
    p = os.path.join(data_root, WRITER_FILE)
    try: h = _exclusive(p, False)
    except StoreError: return True
    if h is None: return False
    if h == "busy": return True
    _release(h); return False

class _Ops:   # the file calls used for writing (tests replace them; nothing else does)
    open = staticmethod(os.open); write = staticmethod(os.write); fsync = staticmethod(os.fsync); close = staticmethod(os.close)
    replace = staticmethod(os.replace); unlink = staticmethod(os.unlink)

def write_all(ops, fd: int, data: bytes) -> None:
    view = memoryview(data); off = 0; stalls = 0
    while off < len(data):
        n = ops.write(fd, view[off:])
        if not isinstance(n, int) or n < 0 or n > len(data) - off: raise StoreError(T("studio.save_store.save_could_not_written_completely"), "write")
        if n == 0:
            stalls += 1
            if stalls > LIMITS["stalls"]: raise StoreError(T("studio.save_store.save_could_not_written_completely_disk"), "write")
            continue
        stalls = 0; off += n

class CcsSaveStore:
    """data_anchor: the data folder as resolved (anchor()); chain: owned folders below it (none for the app's own data folder)"""
    def __init__(self, data_anchor: str, chain=(), names=SAVE_NAMES, ops=None, limits=None):
        self.anchor, self.chain, self.names, self.ops = data_anchor, tuple(chain), names, ops or _Ops()
        lim = limits or LIMITS; self.cap = {"files": lim["files"], "bytes": lim["bytes"]}   # smaller bounds for tests only
        # the sizes the last listing found, kept current by this store's own writes, so a put is checked against the store as it will be
        # after it without walking every file again (one writer per data folder; every listing refreshes it). Sizes by save path only.
        self._known = None
        self._locks = {}   # native session.lock files this store holds for its session (abandoned ones only)
    W = "saves_folder"   # the subject this store's folder refusals name

    def _parse(self, p):
        if not isinstance(p, str) or not p.startswith("/data/") or len(p) > 400: raise StoreError(T("studio.save_store.save_path_not_one_player_uses"), "name")
        segs = p[6:].split("/")
        if not segs or len(segs) > LIMITS["depth"] or any(not SEG.match(s) or s.endswith(".") or RESERVED.match(s) or s.endswith(".writing") for s in segs):
            raise StoreError(T("studio.save_store.save_path_not_one_player_uses"), "name")
        if segs[0] not in self.names: raise StoreError(T("studio.save_store.path_not_one_saved_games"), "name")
        return segs

    def _dir_of(self, segs, create):
        return owned_dir(self.anchor, self.chain + tuple(segs[:-1]), create, self.W)

    def list(self):
        """the names and sizes only, [(path, size)]: no file is opened (the saved-games model lists first and reads what it checked)"""
        return [(p, st.st_size) for p, _f, st in self._walk()]

    def limits(self):
        """how much this store holds at most (the same bounds list and every write keep)"""
        return dict(self.cap)

    def lock_state(self, p):
        """an earlier native player's session.lock (/data/saves/<content SHA-256>/session.lock): "live" while a program holds it open (that
        game's saves may be changing), "held" when nobody did (this store takes it now and keeps it until close(): no native player can open
        that game meanwhile), "gone" when it is not there. The file itself is never copied, changed or removed."""
        if not isinstance(p, str) or not re.fullmatch(r"/data/saves/[0-9a-f]{64}/session\.lock", p): raise StoreError(T("studio.save_store.not_player_s_lock"), "name")
        if p in self._locks: return "held"
        segs = self._parse(p); d = self._dir_of(segs, False)
        if d is None: return "gone"
        fp, st = plain_file(d, segs[-1], "lock")
        if st is None: return "gone"
        h = _exclusive(fp, False)
        if h is None: return "gone"
        if h == "busy": return "live"
        self._locks[p] = h; return "held"

    def close(self) -> None:
        """lets go of every native lock this store took"""
        for h in self._locks.values(): _release(h)
        self._locks = {}

    def all(self):
        out = []
        for p, fp, _st in self._walk():
            with open(fp, "rb") as f: out.append((p, f.read()))
        return out

    def _walk(self):
        base = owned_dir(self.anchor, self.chain, False, self.W); out = []; total = 0
        if base is None:
            self._known = {"size": {}, "bytes": 0}; return out
        def walk(d, rel, depth):
            nonlocal total
            for n in sorted(os.listdir(d)):
                if not rel and n not in self.names: continue   # the rest of the data folder is not the saved games
                st = _lstat(os.path.join(d, n))
                if st is None: continue
                shown = (rel + "/" if rel else "") + n
                if _is_link(st): raise StoreError(T("studio.save_store.saves_folder_holds_link", name=shown), "redirect")
                if stat.S_ISDIR(st.st_mode):
                    if depth >= LIMITS["depth"]: raise StoreError(T("studio.save_store.saves_folder_too_deep"), "bounds")
                    walk(os.path.join(d, n), shown, depth + 1); continue
                if n.endswith(".writing"): continue
                p, fst = plain_file(d, n, "saved_file", shown)
                total += fst.st_size
                if len(out) >= self.cap["files"] or total > self.cap["bytes"]: raise StoreError(T("studio.save_store.saves_folder_too_much"), "bounds")
                out.append(("/data/" + shown, p, fst))
        walk(base, "", 1)
        self._known = {"size": {q: st.st_size for q, _f, st in out}, "bytes": sum(st.st_size for _q, _f, st in out)}
        return out

    def get(self, p):
        segs = self._parse(p); d = self._dir_of(segs, False)
        if d is None: return None
        fp, st = plain_file(d, segs[-1], "save")
        if st is None: return None
        with open(fp, "rb") as f: return f.read()

    def apply(self, job):
        if not isinstance(job, dict): raise StoreError(T("studio.save_store.not_save_request"))
        op, o = job.get("op"), self.ops
        if op == "put":
            data = job.get("bytes")
            if not isinstance(data, (bytes, bytearray)) or len(data) > LIMITS["write"]: raise StoreError(T("studio.save_store.save_larger_than_player_writes"), "bounds")
            segs = self._parse(job.get("p")); name = segs[-1]
            # the store as it would be after this write (a replaced save counts at its new size), within the same bounds as the list
            if self._known is None: self._walk()
            k = self._known; old = k["size"].get(job.get("p"))
            if len(k["size"]) + (0 if old is not None else 1) > self.cap["files"] or k["bytes"] - (old or 0) + len(data) > self.cap["bytes"]:
                raise StoreError(T("studio.save_store.saves_folder_full"), "full")
            d = self._dir_of(segs, True)
            plain_file(d, name, "save")
            tmp, tst = plain_file(d, name + ".writing", "save_copy")
            if tst is not None: o.unlink(tmp)
            fd = o.open(tmp, os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, "O_BINARY", 0), 0o644)
            done = False
            try:
                write_all(o, fd, bytes(data)); o.fsync(fd); done = True; o.close(fd)
                self._dir_of(segs, False)                      # the chain once more, just before the promotion
                plain_file(d, name, "save")
                o.replace(tmp, os.path.join(d, name))
                if self._known is not None:
                    k = self._known; k["bytes"] += len(data) - k["size"].get(job.get("p"), 0); k["size"][job.get("p")] = len(data)
            except BaseException as e:
                if not done:
                    try: o.close(fd)
                    except OSError: pass
                try:   # our own unfinished copy, only where the whole chain is still ours
                    if self._dir_of(segs, False) == d:
                        tp, ts = plain_file(d, name + ".writing", "save_copy")
                        if ts is not None: o.unlink(tp)
                except (StoreError, OSError): pass
                if isinstance(e, StoreError): raise
                raise StoreError(T("studio.save_store.save_could_not_written_previous_save", errno=getattr(e, 'errno', None) or type(e).__name__), "write") from e
            return True
        if op == "del":
            segs = self._parse(job.get("p")); d = self._dir_of(segs, False)
            if d is None: return True
            fp, st = plain_file(d, segs[-1], "save")
            if st is not None:
                o.unlink(fp)
                if self._known is not None and job.get("p") in self._known["size"]: self._known["bytes"] -= self._known["size"].pop(job.get("p"))
            return True
        if op == "move":
            a = self._parse(job.get("p")); b = self._parse(job.get("to")); da = self._dir_of(a, False)
            fa = plain_file(da, a[-1], "save") if da else (None, None)
            if fa[1] is None: raise StoreError(T("studio.save_store.save_not_there"), "missing")
            db = self._dir_of(b, True); fb, fbst = plain_file(db, b[-1], "save")
            if fbst is not None: raise StoreError(T("studio.save_store.save_name_already_exists"), "exists")
            o.replace(fa[0], fb)
            if self._known is not None:
                n = self._known["size"].pop(job.get("p"), None)
                if n is None: self._known = None
                else: self._known["size"][job.get("to")] = n
            return True
        raise StoreError(T("studio.save_store.not_save_request"))

def for_studio_data(data_root: str) -> CcsSaveStore:
    """the store of this app's own data folder (common.DATA_ROOT, which honors CCS_STUDIO_DATA)"""
    return CcsSaveStore(anchor(data_root, "data_folder"))
