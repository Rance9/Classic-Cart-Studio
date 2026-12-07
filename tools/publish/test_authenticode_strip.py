"""authenticode_strip.same_build on real signed programs (this Python's own python3X.dll, signed by the Python Software Foundation, and
signing.py's own test copies): a signed file is its own unsigned view with a signature added; a changed byte, a file that is not signed,
a signature over different bytes and a non-PE file are all refused.
  python test_authenticode_strip.py      Exit 0 = PASS. Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import glob, os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import authenticode_strip as A

passed = failed = 0
def check(ok, what):
    global passed, failed
    print(("ok   " if ok else "FAIL ") + what); passed += bool(ok); failed += (not ok)

dll = sorted(glob.glob(os.path.join(os.path.dirname(sys.executable), "python3*.dll")))[-1]
signed = open(dll, "rb").read()
off, size = struct.unpack_from("<II", signed, A._layout(signed)[1])
check(off > 0 and size > 0, f"{os.path.basename(dll)} carries a signature ({size} bytes at offset {off})")
raw = A.unsigned_view(signed)   # what the build was before signing (the checksum and the security directory are zero then)
ok, why = A.same_build(raw, signed)
check(ok, "a signed program is its unsigned build with a signature added: " + why)
check(len(signed) - len(raw) == size + (off - len(raw)) and off - len(raw) < 8, "only the certificate table and its padding were cut off")
bad = bytearray(raw); bad[len(bad) // 2] ^= 1
ok, why = A.same_build(bytes(bad), signed)
check(not ok and "differ" in why, "one changed byte in the program is refused: " + why)
ok, why = A.same_build(raw, raw)
check(not ok and "no signature" in why, "an unsigned file is not taken for the signed one: " + why)
ok, why = A.same_build(signed, signed)
check(not ok and "already" in why, "a 'raw build' that is itself signed is refused: " + why)
longer = raw + b"\x01"
ok, why = A.same_build(longer, signed)
check(not ok, "a build one byte longer is refused: " + why)
try: A.same_build(b"not a program at all", signed); refused = False
except ValueError: refused = True
check(refused, "a file that is not a Windows program is refused")
print(f"RESULT {passed}/{passed + failed}"); sys.exit(0 if failed == 0 else 1)
