r"""What the release actually ships signed: every Windows program and library of Classic Cart Studio's own in the frozen tree (the window, the
backend's launcher, the game player, the preview core, the console worker and its libraries, the bundled CCS Console Workbench) and the
three Setups, each verified on its final bytes (signing.py verify: Windows' Authenticode check, the expected publisher, an RFC 3161
timestamp). Third-party files keep their own signatures or none and are not listed as Classic Cart Studio's. Writes OUT (JSON); the
release's build information takes "signed" from it, never from a setting. Without signing configured it records every file as unsigned;
with CCS_REQUIRE_SIGNED=1 anything not verified stops the release.
  python sign_report.py --dist DIST --release RELEASE --version V --out OUT
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import argparse, hashlib, importlib.util, json, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
_s = importlib.util.spec_from_file_location("ccs_signing", os.path.join(HERE, "signing.py")); signing = importlib.util.module_from_spec(_s); _s.loader.exec_module(signing)

OWN = ["ClassicCartStudio.exe", "ClassicCartStudioBackend.exe", "workbench/CCS-Console-Workbench.exe", "_internal/player/ccs-player.exe",
       "_internal/native/ccs-sim-core.exe", "_internal/console-worker/ccs-console-worker.exe", "_internal/console-worker/CcsWorker.dll",
       "_internal/console-worker/CcsBackup.dll", "_internal/console-worker/CcsConsole.dll"]

def sha(p): h = hashlib.sha256(); f = open(p, "rb"); [h.update(c) for c in iter(lambda: f.read(1 << 20), b"")]; f.close(); return h.hexdigest()

def main() -> int:
    ap = argparse.ArgumentParser(); ap.add_argument("--dist", required=True); ap.add_argument("--release", required=True); ap.add_argument("--version", required=True); ap.add_argument("--out", required=True)
    a = ap.parse_args()
    setups = [f"ClassicCartStudio-Setup-{a.version}.exe", f"ClassicCartStudio-Setup-{a.version}-x64.exe", f"ClassicCartStudio-Setup-{a.version}-arm64.exe"]
    paths = [(r, os.path.join(a.dist, *r.split("/"))) for r in OWN] + [(s, os.path.join(a.release, s)) for s in setups]
    missing = [r for r, p in paths if not os.path.isfile(p)]
    if missing: raise SystemExit("sign_report: missing: " + ", ".join(missing))
    names = signing.publishers()
    recs = signing.inspect([p for _, p in paths]); files = []; bad = []
    for (r, p), rec in zip(paths, recs):
        why = signing.A.problems(rec, names) if names else ["no expected publisher"]
        files.append({"file": r, "sha256": sha(p), "bytes": os.path.getsize(p), "status": rec.get("status"), "publisher": sorted(signing.A.subject_names(rec.get("subject", ""))),
                      "timestamped": bool(rec.get("timestamped")), "verified": not why})
        if why: bad.append(f"{r}: " + "; ".join(why))
    signed = bool(signing.mode()) and not bad
    out = {"schema": "ccs-release-signatures/1", "version": a.version, "signed": signed, "expected_publisher": names, "files": files}
    json.dump(out, open(a.out, "w", encoding="utf-8", newline="\n"), indent=1)
    print(f"{sum(f['verified'] for f in files)} of {len(files)} files verified as signed by {', '.join(names) or '(no publisher set)'}; release signed: {signed}")
    if os.environ.get("CCS_REQUIRE_SIGNED") == "1" and not signed: raise SystemExit("sign_report: this release must be signed: " + (" | ".join(bad) or "signing is not configured"))
    return 0

if __name__ == "__main__": sys.exit(main())
