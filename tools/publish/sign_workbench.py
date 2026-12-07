r"""ONE canonical signed CCS Console Workbench per architecture: the single-file programs build_host.sh made (x64\ and arm64\ in HOST, with
its build-record.json) signed here, once, before anything uses them. Classic Cart Studio's Setups carry these exact bytes, and the
Workbench's own release publishes them (workbench-release.yml takes them from this build and checks, with authenticode_strip.py, that each
is its own reproducible build with only a signature added).
build-record.json keeps the build's own identity of each file (raw_sha256, raw_bytes) and records the shipped file's (sha256, bytes) with
its signature (publisher, timestamped); signatures.json beside it says what was verified. Without signing configured the files stay as
built and both records say unsigned (refused when CCS_REQUIRE_SIGNED is 1).
  python sign_workbench.py HOST
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import hashlib, importlib.util, json, os, shutil, sys

HERE = os.path.dirname(os.path.abspath(__file__))
def _load(name, file):
    s = importlib.util.spec_from_file_location(name, os.path.join(HERE, file)); m = importlib.util.module_from_spec(s); s.loader.exec_module(m); return m
signing = _load("ccs_signing", "signing.py"); strip = _load("ccs_authenticode_strip", "authenticode_strip.py")

def sha(p): h = hashlib.sha256(); f = open(p, "rb"); [h.update(c) for c in iter(lambda: f.read(1 << 20), b"")]; f.close(); return h.hexdigest()

def main(host: str) -> int:
    recp = os.path.join(host, "build-record.json"); rec = json.load(open(recp, encoding="utf-8"))
    outs = {o["arch"]: o for o in rec["outputs"]}
    files = {a: os.path.join(host, *outs[a]["exe"].split("/")) for a in ("x64", "arm64")}
    for a, p in files.items():
        if sha(p) != outs[a]["sha256"] or os.path.getsize(p) != outs[a]["bytes"]: raise SystemExit(f"sign_workbench: {a} is not the file its build record names")
    if not signing.mode() and os.environ.get("CCS_REQUIRE_SIGNED") == "1": raise SystemExit("sign_workbench: this build must be signed, but signing is not configured")
    raw = {}
    for a, p in files.items():
        keep = p + ".raw"; shutil.copyfile(p, keep); raw[a] = keep
        outs[a]["raw_sha256"] = outs[a]["sha256"]; outs[a]["raw_bytes"] = outs[a]["bytes"]
    signed = False; records = []
    if signing.mode():
        records = signing.sign(list(files.values()))   # signs, timestamps and verifies (publisher, chain, timestamp); stops on any problem
        for a, p in files.items():
            ok, why = strip.same_build(open(raw[a], "rb").read(), open(p, "rb").read())
            if not ok: raise SystemExit(f"sign_workbench: {a}: the signed file is not its own build with a signature added ({why})")
        signed = True
    for i, (a, p) in enumerate(files.items()):
        os.remove(raw[a])
        r = records[i] if signed else {}   # signing.sign returns one record per file, in the order given
        outs[a]["sha256"] = sha(p); outs[a]["bytes"] = os.path.getsize(p)
        outs[a]["signature"] = {"signed": signed, "publisher": sorted(signing.A.subject_names(r.get("subject", ""))), "timestamped": bool(r.get("timestamped"))} if signed else {"signed": False}
    rec["signed"] = signed
    json.dump(rec, open(recp, "w", encoding="utf-8", newline="\n"), separators=(",", ":"))
    json.dump({"schema": "ccs-workbench-signatures/1", "signed": signed, "files": {a: {k: outs[a][k] for k in ("raw_sha256", "raw_bytes", "sha256", "bytes", "signature")} for a in files}},
              open(os.path.join(host, "signatures.json"), "w", encoding="utf-8", newline="\n"), indent=1)
    for a in files: print(f"{a:6} raw {outs[a]['raw_sha256']}  shipped {outs[a]['sha256']}  {'signed' if signed else 'UNSIGNED'}")
    return 0

if __name__ == "__main__":
    if len(sys.argv) != 2: print(__doc__); sys.exit(2)
    sys.exit(main(sys.argv[1]))
