"""Synthetic test material for the ROM discovery tests (test_discovery.py) and its measurements: game-shaped files made of seeded
random bytes, reference libraries naming them, and small archives written here byte by byte. No game, firmware or other real
content is in any of it.

  NES files:  an iNES (or NES 2.0) header over random program and character banks; the payload is the bytes after the header.
  SNES files: random banks with a structurally plausible internal cartridge header (map mode, size bytes, a checksum pair and a reset
              vector), optionally after a 512-byte copier prefix.
  Archives:   ZIP, tar, gzip, bzip2 and xz through Python's own modules; 7-Zip (copy or LZMA2, one folder per file, optionally marked
              as AES-encrypted), RAR 4 (stored, optionally with an encrypted file or encrypted headers) and RAR 5 (stored, optionally
              with an encrypted file) are written here following their published formats, since no compressor for them is assumed.

Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import contextlib, hashlib, io, lzma, random, struct, tarfile, time, zipfile, zlib, gzip, bz2

COPIER = 512


def rand(n: int, seed) -> bytes:
    return random.Random(f"ccs-discovery-test:{seed}").randbytes(n)


# ============================================================ game-shaped files ======================================================
def nes(seed, prg: int = 2, chr_: int = 1, trainer: bool = False, nes2: bool = False, mapper: int = 0) -> tuple[bytes, bytes]:
    """(file, payload): an iNES file of prg x 16 KB program and chr_ x 8 KB character banks; the payload is what follows the header
    (and trainer)"""
    payload = rand(prg * 16384 + chr_ * 8192, ("nes", seed))
    f6 = ((mapper & 0x0F) << 4) | (0x04 if trainer else 0); f7 = (mapper & 0xF0) | (0x08 if nes2 else 0)
    head = b"NES\x1a" + bytes([prg, chr_, f6, f7]) + bytes(8)
    return head + (rand(512, ("trainer", seed)) if trainer else b"") + payload, payload

def snes(seed, size: int = 0x40000, hirom: bool = False, title: bytes = b"CCS TEST CART", copier: bool = False, region: int = 1,
         plausible: bool = True) -> tuple[bytes, bytes]:
    """(file, payload): an SNES cartridge image of size bytes (whole 32 KB banks) with a plausible internal header (LoROM at 0x7FC0,
    HiROM at 0xFFC0); plausible=False leaves the header random"""
    b = bytearray(rand(size, ("snes", seed)))
    if plausible:
        at = 0xFFC0 if hirom else 0x7FC0
        t = (title + b" " * 21)[:21]
        b[at:at + 21] = t
        b[at + 0x15] = 0x21 if hirom else 0x20          # map mode
        b[at + 0x16] = 0x02                             # ROM + RAM + battery
        rs = max(0x07, min(0x0D, (size // 1024).bit_length() - 1))
        b[at + 0x17] = rs; b[at + 0x18] = 0x03; b[at + 0x19] = region; b[at + 0x1A] = 0x33; b[at + 0x1B] = 0x00
        b[at + 0x1C:at + 0x20] = b"\xff\xff\x00\x00"
        b[at + 0x3C:at + 0x3E] = struct.pack("<H", 0x8000 | (seed_int(seed) & 0x7FF0))   # reset vector
        chk = sum(b) & 0xFFFF
        b[at + 0x1C:at + 0x20] = struct.pack("<HH", chk ^ 0xFFFF, chk)
    payload = bytes(b)
    return (rand(COPIER, ("copier", seed)) if copier else b"") + payload, payload

def seed_int(seed) -> int:
    return int.from_bytes(hashlib.sha256(repr(seed).encode()).digest()[:4], "little")


# ============================================================ reference libraries ====================================================
class Library:
    """reference versions for synthetic payloads, put in place of the NES library (personal._LIB) and the SNES library
    (rom_identity._SNES) while a test runs"""
    def __init__(self): self.nes_titles = {}; self.nes_versions = []; self.snes_titles = {}; self.snes_versions = []
    def add_nes(self, vid: str, title: str, payload: bytes, region: str = "USA", rev: str = ""):
        tid = "t-" + vid; self.nes_titles[tid] = {"id": tid, "title": title, "curated": True}
        sha = hashlib.sha256(payload).hexdigest()
        self.nes_versions.append({"id": vid, "title_id": tid, "name": f"{title} ({region})", "size": len(payload), "regions": [region], "rev": rev,
                                  "sha256": sha, "content_sha256": sha, "curated": True})
        return self
    def add_snes(self, vid: str, title: str, payload: bytes, region: str = "USA", rev: str = ""):
        tid = "s-" + vid; self.snes_titles[tid] = {"id": tid, "title": title}
        self.snes_versions.append({"id": vid, "title_id": tid, "name": f"{title} ({region})", "size": len(payload), "region": region, "rev": rev,
                                   "sha1": hashlib.sha1(payload).hexdigest(), "sha256": hashlib.sha256(payload).hexdigest()})
        return self
    @contextlib.contextmanager
    def installed(self):
        import personal, rom_identity as RI
        old_nes, old_snes = personal._LIB, RI._SNES
        by_sha, by_id = {}, {}
        for v in self.nes_versions: by_sha.setdefault(v["content_sha256"], v); by_id[v["id"]] = v
        personal._LIB = {"titles": dict(self.nes_titles), "by_sha": by_sha, "by_id": by_id, "by_norm": {}}
        by1, every, ids, sizes = {}, {}, {}, set()
        for v in self.snes_versions: by1.setdefault(v["sha1"], v); every.setdefault(v["sha1"], []).append(v); ids.setdefault(v["id"], v); sizes.add(v["size"])
        RI._SNES = {"by_sha1": by1, "all_by_sha1": every, "by_id": ids, "titles": dict(self.snes_titles), "sizes": sizes, "generated": "test"}
        try: yield self
        finally: personal._LIB, RI._SNES = old_nes, old_snes


# ============================================================ archives (standard library) ============================================
def zip_bytes(entries: list, method: int = zipfile.ZIP_DEFLATED, encrypted_names: tuple = ()) -> bytes:
    """a ZIP of (name, bytes) entries. Names in encrypted_names are marked encrypted (the flag in both headers; their bytes are not
    really enciphered, which is all a reader that never asks for a password can see)"""
    bio = io.BytesIO()
    with zipfile.ZipFile(bio, "w", method) as z:
        for n, b in entries: z.writestr(zipfile.ZipInfo(n, (2020, 1, 1, 0, 0, 0)), b, compress_type=method)
    data = bytearray(bio.getvalue())
    for n in encrypted_names:
        nb = n.encode()
        for sig, flag_at, name_len_at, name_at in ((b"PK\x03\x04", 6, 26, 30), (b"PK\x01\x02", 8, 28, 46)):
            i = 0
            while (i := data.find(sig, i)) >= 0:
                ln = struct.unpack_from("<H", data, i + name_len_at)[0]
                if data[i + name_at:i + name_at + ln] == nb: data[i + flag_at] |= 0x01
                i += 4
    return bytes(data)

def tar_bytes(entries: list) -> bytes:
    bio = io.BytesIO()
    with tarfile.open(fileobj=bio, mode="w", format=tarfile.USTAR_FORMAT) as t:
        for n, b in entries:
            ti = tarfile.TarInfo(n); ti.size = len(b); ti.mtime = 1577836800; t.addfile(ti, io.BytesIO(b))
    return bio.getvalue()

def gz_bytes(b: bytes) -> bytes: return gzip.compress(b, mtime=0)
def bz2_bytes(b: bytes) -> bytes: return bz2.compress(b)
def xz_bytes(b: bytes) -> bytes: return lzma.compress(b, format=lzma.FORMAT_XZ)


# ============================================================ 7-Zip ===================================================================
def _num(v: int) -> bytes:
    """7-Zip's variable-length number"""
    first, mask, i = 0, 0x80, 0
    while i < 8:
        if v < (1 << (7 * (i + 1))): first |= v >> (8 * i); break
        first |= mask; mask >>= 1; i += 1
    return bytes([first & 0xFF]) + bytes((v >> (8 * k)) & 0xFF for k in range(i))

def sevenzip_bytes(entries: list, method: str = "lzma2", encrypted: bool = False) -> bytes:
    """a 7-Zip archive of (name, bytes) entries, one folder (coder chain) per entry: "copy" stores the bytes, "lzma2" compresses them.
    encrypted=True marks every folder with the AES-256 coder (its bytes are not really enciphered: a reader that never asks for a
    password stops at the coder)."""
    packs, folders = [], []
    for _, b in entries:
        if method == "copy": packed, coder = b, b"\x01\x00"                          # id size 1, id 00
        else:
            packed = lzma.compress(b, format=lzma.FORMAT_RAW, filters=[{"id": lzma.FILTER_LZMA2, "dict_size": 1 << 20}])
            coder = b"\x21\x21\x01\x10"                                               # id size 1 + properties, id 21, 1 byte: 1 MiB dictionary
        if encrypted: coder = b"\x24\x06\xf1\x07\x01" + _num(2) + b"\x13\x00"         # id size 4 + properties, AES-256 + SHA-256
        packs.append(packed); folders.append((coder, len(b), zlib.crc32(b)))
    h = bytearray(b"\x01\x04\x06") + _num(0) + _num(len(packs)) + b"\x09"
    for p in packs: h += _num(len(p))
    h += b"\x00\x07\x0b" + _num(len(folders)) + b"\x00"
    for coder, _, _ in folders: h += _num(1) + coder
    h += b"\x0c"
    for _, n, _ in folders: h += _num(n)
    h += b"\x0a\x01" + b"".join(struct.pack("<I", c) for _, _, c in folders) + b"\x00"   # each folder's CRC
    h += b"\x08\x00"                                                                        # substreams: one per folder
    h += b"\x00"                                                                            # end of streams info
    names = b"".join(n.encode("utf-16-le") + b"\x00\x00" for n, _ in entries)
    h += b"\x05" + _num(len(entries)) + b"\x11" + _num(len(names) + 1) + b"\x00" + names + b"\x00"   # files: names, end
    h += b"\x00"                                                                            # end of header
    body = b"".join(packs)
    start = struct.pack("<QQI", len(body), len(h), zlib.crc32(h))
    return b"7z\xbc\xaf\x27\x1c\x00\x04" + struct.pack("<I", zlib.crc32(start)) + start + body + bytes(h)


# ============================================================ RAR 4 ===================================================================
def _rar4_block(typ: int, flags: int, fields: bytes, data: bytes = b"") -> bytes:
    size = 7 + len(fields)
    body = bytes([typ]) + struct.pack("<HH", flags, size) + fields
    return struct.pack("<H", zlib.crc32(body) & 0xFFFF) + body + data

def rar4_bytes(entries: list, encrypted_names: tuple = (), encrypted_headers: bool = False) -> bytes:
    """a RAR 4 archive storing (name, bytes) entries (method "store"). Names in encrypted_names carry the encrypted-file flag;
    encrypted_headers sets the archive's encrypted-headers flag (in both cases nothing is really enciphered)."""
    out = bytearray(b"Rar!\x1a\x07\x00")
    out += _rar4_block(0x73, 0x0080 if encrypted_headers else 0, struct.pack("<HI", 0, 0))
    dos = ((2020 - 1980) << 25) | (1 << 21) | (1 << 16)
    for n, b in entries:
        nb = n.encode()
        flags = 0x8000 | (0x0004 if n in encrypted_names else 0)
        fields = struct.pack("<IIBIIBBHI", len(b), len(b), 2, zlib.crc32(b), dos, 20, 0x30, len(nb), 0x20) + nb
        out += _rar4_block(0x74, flags, fields, b)
    out += _rar4_block(0x7B, 0x4000, b"")
    return bytes(out)


# ============================================================ RAR 5 ===================================================================
def _vint(v: int) -> bytes:
    out = bytearray()
    while True:
        b = v & 0x7F; v >>= 7
        out.append(b | (0x80 if v else 0))
        if not v: return bytes(out)

def _rar5_header(typ: int, flags: int, body: bytes, extra: bytes = b"", data_size: int | None = None) -> bytes:
    f = flags | (0x0001 if extra else 0) | (0x0002 if data_size is not None else 0)
    inner = _vint(typ) + _vint(f) + (_vint(len(extra)) if extra else b"") + (_vint(data_size) if data_size is not None else b"") + body + extra
    hdr = _vint(len(inner)) + inner
    return struct.pack("<I", zlib.crc32(hdr)) + hdr

def rar5_bytes(entries: list, encrypted_names: tuple = ()) -> bytes:
    """a RAR 5 archive storing (name, bytes) entries. Names in encrypted_names carry a file encryption record (AES-256; the bytes are
    not really enciphered)"""
    out = bytearray(b"Rar!\x1a\x07\x01\x00")
    out += _rar5_header(1, 0, _vint(0))
    for n, b in entries:
        nb = n.encode()
        body = _vint(0x0004) + _vint(len(b)) + _vint(0x20) + struct.pack("<I", zlib.crc32(b)) + _vint(0) + _vint(0) + _vint(len(nb)) + nb
        extra = b""
        if n in encrypted_names:
            rec = _vint(1) + _vint(0) + _vint(0) + bytes([15]) + rand(16, ("salt", n)) + rand(16, ("iv", n))
            extra = _vint(len(rec)) + rec
        out += _rar5_header(2, 0, body, extra, len(b)) + b
    out += _rar5_header(5, 0, _vint(0))
    return bytes(out)
