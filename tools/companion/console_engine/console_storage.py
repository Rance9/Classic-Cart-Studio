"""The console's storage, measured for Install on Console's review chart: read only, from the console's own answers (the worker's storage:
its partition list, its mounted file systems and their figures, and how much a few fixed folders hold). Copyright (C) 2026 Rance9,
GPL-3.0-or-later.

Built-in storage is the console's own NAND, as both models are laid out (ccs_install.DATA_MOUNT: the device nand, its data part nandc),
whatever is mounted at /var/lib now: hakchi can put the console's data folder on a USB drive, and that drive is then a drive, never the
built-in storage. Its total is the whole NAND as the console lists it (or, when the console lists only its parts, the sum of those parts:
"listed"). Its parts other than the data part are Nintendo's system and built-in games. The data part is measured on its own file system,
wherever that is mounted: its use (divided into what each fixed folder holds when those folders are on it: Nintendo's saves and settings
with hakchi's games; hakchi and other add-ons; CCS HOME and its games; the rest, "other"), the space its file system keeps for itself (the
part beyond the file system's own total, plus any of the device no part lists), the space it reserves, and its free space. When the data
part is not mounted, or its figures do not fit inside it, its size stays in the total as "not measured" ("unmeasured"): never a guess.
The parts always add up to the total. When a folder could not be measured, or another view of the data storage is mounted inside the
folders (it would count twice), the use is one "in use" figure.

Each USB drive or SD card volume (a partition of one, or one used whole with a file system directly on it) gets one bar, however many
places it is mounted: its total, free space and, when its hakchi folder can be measured, that folder's size; a volume the console lists but
has not mounted is "not readable". Memory file systems, the system's own read-only images (loop and mapper devices) and repeated mounts of
one volume never add to a total. Nothing names a device, a folder's contents or the console itself; sizes are bytes.

What is measured is short and stops early: the layout is one answer; each folder is its own answer, bounded on the console (the worker's
storage), and a cancel is honored between answers. A layout-only read (layout=True; the worker's "identity_only") answers the storage's identity alone (sig: which
volumes there are, their sizes and where they are mounted, never their use), so a change of drives can be noticed without measuring the
folders again."""
from __future__ import annotations
import hashlib, json, re

SCHEMA = "ccs-console-storage/1"
DATA_MOUNT = "/var/lib"
INTERNAL_DISK, INTERNAL_DATA = "nand", "nandc"   # the built-in NAND and its data part (ccs_install.DATA_MOUNT: both models)
BUILTIN_ROOTS = ("/var/lib/clover", "/var/lib/hakchi", "/var/lib/ccs")
MAX_DRIVES = 5   # drives whose hakchi folder is measured (with the three built-in folders, the worker's limit of eight)
ROOT_RE = re.compile(r"^(/var/lib/(clover|hakchi|ccs)|/(media|mnt)(/(?!\.\.?(/|$))[A-Za-z0-9._-]{1,64}){0,2}/hakchi)$")   # ConsoleOps.StorageRoot
_PART_RE = re.compile(r"^(?:(nand)([a-z])|(mmcblk\d+)p(\d+)|(sd[a-z]+)(\d+))$")
_DRIVE_DISK_RE = re.compile(r"^(sd[a-z]+|mmcblk\d+)$")
KB = 1024


def _unescape(s: str) -> str:   # /proc/mounts writes a space, tab, newline and backslash as \040 \011 \012 \134
    return re.sub(r"\\([0-7]{3})", lambda m: chr(int(m.group(1), 8)), s)


def parse_partitions(lines) -> dict:
    """{name: KiB} from /proc/partitions (its #blocks are 1 KiB blocks); the heading and anything else not in that form are left out"""
    out = {}
    for l in lines or []:
        f = str(l).split()
        if len(f) == 4 and f[0].isdigit() and f[1].isdigit() and f[2].isdigit() and re.fullmatch(r"[A-Za-z0-9._-]{1,32}", f[3]): out[f[3]] = int(f[2])
    return out


def parse_mounts(lines) -> list:
    """[(device, mount point, type)] from /proc/mounts, in the console's order"""
    out = []
    for l in lines or []:
        f = str(l).split()
        if len(f) >= 3: out.append((_unescape(f[0]), _unescape(f[1]), f[2]))
    return out


def parse_df(lines) -> dict:
    """{mount point: (file system, total KiB, used KiB, available KiB)} from df -k (a long file system name on a line of its own is joined
    with the figures on the next)"""
    out = {}; carry = None
    for l in lines or []:
        f = str(l).split()
        if not f or f[0] == "Filesystem": carry = None; continue
        if len(f) == 1: carry = f[0]; continue
        if carry is not None and len(f) >= 5 and f[0].isdigit(): f = [carry] + f
        carry = None
        if len(f) < 6 or not (f[1].isdigit() and f[2].isdigit() and f[3].isdigit()): continue
        out[" ".join(f[5:])] = (f[0], int(f[1]), int(f[2]), int(f[3]))
    return out


def parse_du(lines, root: str) -> dict | None:
    """{path: KiB} from du -k -d 1 of root (its first level and itself); {root: 0} when the console answered that root is not a folder
    there ("-"); None when the answer has no line for root itself (not measured: never counted as empty)"""
    if lines is None: return None
    if list(lines) == ["-"]: return {root: 0}
    out = {}
    for l in lines:
        m = re.match(r"^(\d+)\s+(/.*)$", str(l))
        if m: out[m.group(2)] = int(m.group(1))
    return out if root in out else None


def _dev(d: str) -> str | None:
    return d[5:] if d.startswith("/dev/") and re.fullmatch(r"[A-Za-z0-9._-]{1,32}", d[5:]) else None


def _disk_of(name: str) -> str | None:
    m = _PART_RE.match(name)
    if not m: return None
    return m.group(1) or m.group(3) or m.group(5)


def _drive_volume(name: str) -> bool:
    """a USB drive's or SD card's volume: one of its partitions, or the whole drive used with a file system directly on it"""
    if not name or name.startswith("nand"): return False
    return bool(_DRIVE_DISK_RE.match(name)) or (_disk_of(name) is not None and _DRIVE_DISK_RE.match(_disk_of(name)) is not None)


def _under(path: str, mount: str) -> bool:
    m = mount.rstrip("/") or "/"
    return m == "/" or path == m or path.startswith(m + "/")


def _owner(mounts: list, path: str) -> str | None:
    """the device of the file system path is on: the mount with the longest mount point above it (of several there, the last mounted)"""
    best = None
    for d, m, _t in mounts:
        mm = m.rstrip("/") or "/"
        if _under(path, mm) and (best is None or len(mm) >= len(best[1])): best = (d, mm)
    return best[0] if best else None


def _figures(name: str, mounts: list, df: dict):
    """the df figures of volume name, read where it is mounted (one of its mounts whose df line is that volume's), or None"""
    dev = "/dev/" + name
    mine = sorted({m for d, m, _t in mounts if d == dev}, key=lambda m: (m != DATA_MOUNT and not re.match(r"^/(media|mnt)(/|$)", m), len(m), m))
    mnt = next((m for m in mine if m in df and df[m][0] == dev), None)
    return (mnt, df[mnt]) if mnt else (None, None)


def breakable(mounts: list) -> bool:
    """the fixed folders are on the built-in data part, each on that one file system, with no other view of it mounted inside them: what
    du -x reads of them is the data part's own use, counted once"""
    dev = "/dev/" + INTERNAL_DATA
    if not all(_owner(mounts, r) == dev for r in BUILTIN_ROOTS): return False
    return not any(d == dev and any(_under(m, r) for r in BUILTIN_ROOTS) for d, m, _t in mounts)


def _seg(key: str, kib: int) -> dict: return {"key": key, "bytes": int(kib) * KB}


def builtin(parts: dict, mounts: list, df: dict, du: dict) -> dict:
    """the built-in storage's bar (see the module's description); du: {root: parse_du result or None}"""
    mine = {n: k for n, k in parts.items() if _disk_of(n) == INTERNAL_DISK}
    if INTERNAL_DATA not in mine: return {"ok": False, "why": "no-layout"}
    whole = parts.get(INTERNAL_DISK); listed = sum(mine.values())
    total = whole if whole is not None and whole >= listed else listed
    dp = mine[INTERNAL_DATA]; system = listed - dp; beyond = total - listed
    base = {"ok": True, "total": total * KB, "listed": whole is None or whole < listed}
    mnt, fig = _figures(INTERNAL_DATA, mounts, df)
    if fig is None or fig[1] > dp or fig[2] + fig[3] > fig[1]:   # not mounted, or its figures do not fit inside it: its size, not measured
        return {**base, "breakdown": False, "measured": False, "segments": [_seg("system", system), _seg("unmeasured", dp), _seg("overhead", beyond)]}
    _fs, t, u, a = fig
    overhead = (dp - t) + beyond; reserved = t - u - a
    segs = [_seg("system", system)]
    breakdown = None
    if breakable(mounts):
        clover, hakchi, ccs = (du.get(r) for r in BUILTIN_ROOTS)
        if clover is not None and hakchi is not None and ccs is not None:
            games = hakchi.get("/var/lib/hakchi/games", 0)
            s_games = clover["/var/lib/clover"] + games; s_add = hakchi["/var/lib/hakchi"] - games; s_ccs = ccs["/var/lib/ccs"]
            other = u - s_games - s_add - s_ccs
            if s_add >= 0 and other >= 0: breakdown = [_seg("games", s_games), _seg("addons", s_add), _seg("ccs", s_ccs), _seg("other", other)]
    segs += breakdown if breakdown is not None else [_seg("inuse", u)]
    segs += [_seg("overhead", overhead), _seg("reserved", reserved), _seg("free", a)]
    return {**base, "breakdown": breakdown is not None, "measured": True, "segments": segs}


def _drive_mounts(mounts: list) -> tuple[dict, list]:
    """{volume: [its mount points]} and the volumes in the console's order: each USB drive or SD card volume mounted, once"""
    seen, order = {}, []
    for d, m, _t in mounts:
        n = _dev(d)
        if not n or not _drive_volume(n): continue
        if n not in seen: seen[n] = []; order.append(n)
        if m not in seen[n]: seen[n].append(m)
    return seen, order


def _drive_root(ms: list) -> str | None:
    """the drive's hakchi folder, by one of its mount points (under /media or /mnt first)"""
    roots = [m.rstrip("/") + "/hakchi" for m in sorted(ms, key=lambda m: (not re.match(r"^/(media|mnt)/", m + "/"), len(m), m))]
    return next((r for r in roots if ROOT_RE.match(r)), None)


def _kind(name: str) -> str:
    """"sd" for an SD card (mmcblk), "usb" for a USB drive (sd*)"""
    return "sd" if name.startswith("mmcblk") else "usb"

def drives(parts: dict, mounts: list, df: dict, du: dict) -> list:
    """one entry per USB drive or SD card volume: {"total", "breakdown", "segments", "kind", "fs", "fs_bytes", "disk"} or {"unreadable": True,
    "total": bytes or None, "kind", "disk"}; kind: usb or sd; fs: its file system as the console mounted it (vfat, exfat, ...); fs_bytes: the
    file system's own size; disk: which drive or card it is on (the same number for the volumes of one drive, in the console's order)"""
    seen, order = _drive_mounts(mounts)
    out, disks_n = [], {}
    def disk_no(n):
        k = _disk_of(n) if _PART_RE.match(n) else n
        return disks_n.setdefault(k, len(disks_n) + 1)
    for n in order:
        mnt, fig = _figures(n, mounts, df)
        if fig is None: out.append({"unreadable": True, "total": parts[n] * KB if n in parts else None, "kind": _kind(n), "disk": disk_no(n)}); continue
        _fs, t, u, a = fig
        size = parts.get(n)
        total = size if size is not None and size >= t else t
        reserved = max(0, t - u - a); overhead = total - t
        root = _drive_root(seen[n])
        h = du.get(root) if root else None
        segs = []
        if h is not None and h[root] <= u: segs += [_seg("drive_hakchi", h[root]), _seg("drive_other", u - h[root])]
        else: segs.append(_seg("inuse", u))
        if overhead: segs.append(_seg("overhead", overhead))
        if reserved: segs.append(_seg("reserved", reserved))
        segs.append(_seg("free", a))
        fs = next((ty for d, m, ty in mounts if d == "/dev/" + n and m == mnt), None)
        out.append({"total": total * KB, "breakdown": h is not None and h[root] <= u, "segments": segs, "kind": _kind(n), "fs": fs if isinstance(fs, str) and re.fullmatch(r"[a-z0-9._-]{1,16}", fs) else None,
                    "fs_bytes": t * KB, "disk": disk_no(n)})
    # a volume the console lists but has not mounted: a partition (or a whole drive without partitions) on no mount
    disks = {}
    for name in parts:
        k = _disk_of(name) if _PART_RE.match(name) else (name if _DRIVE_DISK_RE.match(name) else None)
        if k is None or not _DRIVE_DISK_RE.match(k): continue
        disks.setdefault(k, []).append(name)
    for k, names in sorted(disks.items()):
        subs = [x for x in names if x != k]
        for x in (subs or [k]):
            if x not in seen: out.append({"unreadable": True, "total": parts[x] * KB, "kind": _kind(x), "disk": disk_no(x)})
    return out


def signature(parts: dict, mounts: list) -> str:
    """the storage's identity (which volumes there are, their sizes and where each is mounted; never their use), as 16 hex digits"""
    vols = {n: k for n, k in parts.items() if _disk_of(n) == INTERNAL_DISK or n == INTERNAL_DISK or _drive_volume(n) or _DRIVE_DISK_RE.match(n)}
    where = sorted({(_dev(d), m) for d, m, _t in mounts if _dev(d) in vols})
    return hashlib.sha256(json.dumps([sorted(vols.items()), where]).encode()).hexdigest()[:16]


def report(c, cancelled=lambda: False, layout: bool = False) -> dict:
    """the chart's figures, read from console c (worker_console.WorkerConsole or the stand-in): {"schema", "ok", "sig", "builtin",
    "drives"}, or with layout only {"schema", "ok", "sig"}. Reads only; stops between the console's answers when cancelled() (raises
    InterruptedError)"""
    lay = c.storage_layout()
    parts = parse_partitions(lay.get("partitions")); mounts = parse_mounts(lay.get("mounts")); df = parse_df(lay.get("df"))
    sig = signature(parts, mounts)
    if layout: return {"schema": SCHEMA, "ok": True, "sig": sig}
    roots = list(BUILTIN_ROOTS) if breakable(mounts) else []
    seen, order = _drive_mounts(mounts)
    for n in order:
        r = _drive_root(seen[n])
        if r and r not in roots and _figures(n, mounts, df)[1] is not None and sum(1 for x in roots if x not in BUILTIN_ROOTS) < MAX_DRIVES: roots.append(r)
    du = {}
    for r in roots:   # one folder per answer, so a cancel waits for one short answer at most
        if cancelled(): raise InterruptedError("cancelled")
        try: got = c.storage_use([r])
        except (OSError, RuntimeError, ValueError): break   # a folder that could not be measured: unknown from here on, never zero
        du[r] = parse_du(got.get(r), r)
    b = builtin(parts, mounts, df, du)
    return {"schema": SCHEMA, "ok": b.get("ok") is True, "sig": sig, "builtin": b, "drives": drives(parts, mounts, df, du)}
