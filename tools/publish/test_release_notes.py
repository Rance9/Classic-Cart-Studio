"""release_notes.notes() takes its signing line and its Files table from the build information alone (made-up build information here):
a build that recorded verified signatures says who signed it; one that did not says it is not signed and points to the hash check; every
Setup the build recorded is listed with its own name, SHA-256 and size; earlier builds that recorded one installer (and the old utility)
keep their rows; the signing line never follows a version number, and only the boolean true counts as signed. The license and
source-gap paragraph stays, and the notes never say that console tasks have not been tried.
  python tools/publish/test_release_notes.py      Exit 0 = PASS. Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import os, re, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import release_notes as RN

passed = failed = 0
def check(ok, what):
    global passed, failed
    print(("ok   " if ok else "FAIL ") + what); passed += bool(ok); failed += (not ok)

H = lambda c: c * 64
SETUPS = {"offline": {"name": "ClassicCartStudio-Setup-9.8.7.exe", "sha256": H("a"), "size": 1100000001},
          "x64": {"name": "ClassicCartStudio-Setup-9.8.7-x64.exe", "sha256": H("b"), "size": 330000002},
          "arm64": {"name": "ClassicCartStudio-Setup-9.8.7-arm64.exe", "sha256": H("c"), "size": 330000003}}
BASE = {"version": "9.8.7", "installer": "ClassicCartStudio-Setup-9.8.7.exe", "sha256": H("a"), "size": 1100000001, "source_revision": H("d")[:40],
        "workflow_run": "https://github.com/example/actions/runs/1", "built": "2026-01-01T00:00:00Z"}
signed = dict(BASE, signed=True, publisher="Example Publisher LLC", setups=SETUPS)
nopub = dict(BASE, signed=True, setups=SETUPS)
unsigned = dict(BASE, signed=False, setups=SETUPS)
legacy = dict(BASE, version="0.2.1")                                   # no "signed", no "setups": an early build
utility = dict(BASE, signed=False, utility={"name": "CCS-Console-Backup-Restore-Utility-9.8.7.exe", "sha256": H("e"), "size": 7000004})
as_text = dict(signed, signed="true")                                  # only the boolean counts
CAVEAT = re.compile(r"not (all )?been tried|tried on real consoles|has not been tried")
ROW = re.compile(r"^\| `([^`]+)` \| `([0-9a-f]*)` \| ([\d,]+) bytes \|$", re.M)

for name, bi, want_signed in [("signed", signed, True), ("signed, no publisher", nopub, True), ("unsigned", unsigned, False),
                              ("legacy", legacy, False), ("legacy with utility", utility, False), ("signed as text", as_text, False)]:
    for preview in (True, False):
        t = RN.notes(bi["version"], bi, preview); tag = f"{name}, {'preview' if preview else 'production'}"
        check(("**signed" in t) == want_signed and ("**not signed**" in t) == (not want_signed), f"{tag}: the signing line follows the recorded signatures only")
        check("attestation" in t, f"{tag}: build-provenance attestations are stated, separately from signing")
        check("Why the installer is not signed" not in t, f"{tag}: no link to a README section that no longer exists")
        check(not CAVEAT.search(t), f"{tag}: no testing-status sentence")
        check("unresolved corresponding-source or redistribution questions" in t and "SOURCE-AUDIT.md" in t, f"{tag}: the source-gap paragraph stays")
        check("only Microsoft's own .NET Framework installer" in t, f"{tag}: the install text names the .NET exception")
        check("NES Classic or SNES Classic" in t and "plays NES and Super NES games" in t and "NES games only" not in t and "special cartridge chip" in t and "alone or together" in t,
              f"{tag}: both consoles named; the game player plays both, mixed collections, the chip limit said without naming games")
        if preview: check(("— unsigned" in t) == (not want_signed), f"{tag}: the preview heading says unsigned only when unsigned")
        rows = ROW.findall(t)
        if bi.get("setups"):
            want = [bi["setups"][k] for k in ("x64", "arm64", "offline")]
            check([r[0] for r in rows] == [w["name"] for w in want], f"{tag}: the three Setups, in the download page's order")
            check(all(r[1] == w["sha256"] and r[2] == f"{w['size']:,}" for r, w in zip(rows, want)), f"{tag}: each Setup with its own SHA-256 and size")
        else:
            check(rows and rows[0][0] == bi["installer"] and rows[0][1] == bi["sha256"], f"{tag}: an earlier build keeps its one installer row")
        if bi.get("utility"): check(rows[-1][0] == bi["utility"]["name"], f"{tag}: the old utility row is kept")
t = RN.notes("9.8.7", signed, True)
check("signed by Example Publisher LLC and timestamped" in t, "the recorded publisher is named")
check("signed and timestamped** (the publisher is named in `signatures.json`)" in RN.notes("9.8.7", nopub, True), "without a recorded publisher, signatures.json is named instead")
check(RN.notes("1.0.0", unsigned, True).count("**not signed**") == 1 and "**signed" not in RN.notes("99.0.0", unsigned, True), "a higher version does not make a build signed")
print(f"{passed} passed, {failed} failed")
sys.exit(1 if failed else 0)
