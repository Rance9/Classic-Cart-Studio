"""Is a signed Windows program exactly a given unsigned build with an Authenticode signature added, and nothing else?

Signing (SignTool) changes three things in a PE file: it appends the certificate table (after zero padding to an 8-byte boundary), points
the optional header's security directory at it, and rewrites the header checksum. same_build() compares the two files with those three
put back: the checksum field set to zero in both, the security directory set to zero in both, the signed file cut where its certificate
table starts, and only zero padding (fewer than 8 bytes) allowed between the raw file's end and that point. Every other byte must be equal.
This is how CCS Console Workbench's own release checks that the one signed file it publishes is its own reproducible build, so the bundled
and the standalone downloads stay the same bytes. Reads only.
  python authenticode_strip.py RAW SIGNED      exit 0: SIGNED is RAW with a signature added; 1: it is not
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import struct, sys

def _layout(b: bytes) -> tuple[int, int]:
    """(offset of the CheckSum field, offset of the security directory entry); ValueError for a file that is not a PE image"""
    if len(b) < 0x40 or b[:2] != b"MZ": raise ValueError("not an MZ file")
    pe = struct.unpack_from("<I", b, 0x3C)[0]
    if pe + 24 > len(b) or b[pe:pe + 4] != b"PE\0\0": raise ValueError("no PE header")
    opt = pe + 24; magic = struct.unpack_from("<H", b, opt)[0]
    if magic == 0x10B: dirs = opt + 96
    elif magic == 0x20B: dirs = opt + 112
    else: raise ValueError(f"unknown optional header 0x{magic:x}")
    sec = dirs + 4 * 8
    if sec + 8 > len(b): raise ValueError("no security directory entry")
    return opt + 64, sec

def unsigned_view(b: bytes) -> bytes:
    """the file with its checksum and security directory zeroed and its certificate table (if any) cut off"""
    chk, sec = _layout(b)
    off, size = struct.unpack_from("<II", b, sec)
    v = bytearray(b); v[chk:chk + 4] = b"\0\0\0\0"; v[sec:sec + 8] = b"\0" * 8
    if off:
        if off > len(b) or off + size != len(b): raise ValueError("the certificate table is not at the end of the file")
        del v[off:]
    return bytes(v)

def same_build(raw: bytes, signed: bytes) -> tuple[bool, str]:
    r = unsigned_view(raw)
    if struct.unpack_from("<II", raw, _layout(raw)[1]) != (0, 0): return False, "the raw build already carries a signature"
    chk, sec = _layout(signed); off, size = struct.unpack_from("<II", signed, sec)
    if not off or not size: return False, "the signed file carries no signature"
    s = unsigned_view(signed)
    if len(s) < len(r) or len(s) - len(r) >= 8: return False, f"sizes differ beyond signature padding ({len(r)} and {len(s)} bytes)"
    if s[:len(r)] != r: return False, "the program bytes differ"
    if any(s[len(r):]): return False, "the padding before the signature is not zeros"
    return True, "the signed file is this build with a signature added"

if __name__ == "__main__":
    if len(sys.argv) != 3: print(__doc__); sys.exit(2)
    ok, why = same_build(open(sys.argv[1], "rb").read(), open(sys.argv[2], "rb").read())
    print(why); sys.exit(0 if ok else 1)
