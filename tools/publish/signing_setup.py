r"""The release workflow's signing tools (only when CCS_SIGNING is artifact-signing): SignTool from the Windows SDK build tools and Microsoft's
Artifact Signing client library (dlib), at pinned versions, each package checked against its recorded SHA-512 before anything is extracted,
then the signing metadata from the release environment's variables. Writes CCS_SIGNTOOL, CCS_SIGN_DLIB and CCS_SIGN_METADATA to GITHUB_ENV
for signing.py.
  python signing_setup.py <work folder>             the tools for signing (refuses a package whose SHA-512 is not the recorded one)
  python signing_setup.py --report <work folder>    for reviewing the pins: each package's SHA-512 as downloaded, NuGet's own published
                                                    hash for it (its catalog's packageHash), and whether NuGet's signatures on the package
                                                    verify with Microsoft as its author (dotnet nuget verify); changes nothing
The SHA-512 of each package is recorded here after that review. Until then this step stops: an intended signed release never continues
with unverified tools.
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import base64, gzip, hashlib, json, os, subprocess, sys, urllib.request, zipfile

PACKAGES = {   # name: (version, SHA-512 of the .nupkg as NuGet's packageHash (base64), the file inside it)
    "Microsoft.Windows.SDK.BuildTools": ("10.0.26100.4188", "OkiRhdDr0ngD6+wm0Ezdu1mgV8ZuknXdHwjzeHVZjYSXi9bCkYkq9Ns/X/ab9BoHb+Tq/5/RmXbdNWtC0qHipQ==", "bin/10.0.26100.0/x64/signtool.exe"),
    "Microsoft.ArtifactSigning.Client": ("1.0.128", "mPBqaR9Pwvoi8Z3PhVZzPphgf775GjEsRTubB5jMkIja4KyzbjibVSoRtNIyAyR4W4VBwrUQkackwFvF31y/lQ==", "bin/x64/Azure.CodeSigning.Dlib.dll"),
}

def _get(url: str) -> bytes:
    with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "ClassicCartStudio-build"}), timeout=180) as r: return r.read()

def _nupkg(name: str, ver: str) -> bytes:
    return _get(f"https://api.nuget.org/v3-flatcontainer/{name.lower()}/{ver}/{name.lower()}.{ver}.nupkg")

def _published_hash(name: str, ver: str) -> str:
    """NuGet's own record of the package: its registration leaf names the catalog entry, which holds packageHash (SHA512, base64)"""
    b = _get(f"https://api.nuget.org/v3/registration5-gz-semver2/{name.lower()}/{ver}.json")
    leaf = json.loads(gzip.decompress(b) if b[:2] == b"\x1f\x8b" else b)
    entry = leaf["catalogEntry"]; entry = entry if isinstance(entry, str) else entry["@id"]
    c = json.loads(_get(entry))
    if c.get("packageHashAlgorithm") != "SHA512": raise SystemExit(f"{name} {ver}: NuGet records a {c.get('packageHashAlgorithm')} hash, not SHA512")
    return c["packageHash"]

def report(work: str) -> int:
    os.makedirs(work, exist_ok=True); ok = True
    for name, (ver, pinned, inner) in PACKAGES.items():
        data = _nupkg(name, ver); got = base64.b64encode(hashlib.sha512(data).digest()).decode(); pub = _published_hash(name, ver)
        pkg = os.path.join(work, f"{name}.{ver}.nupkg"); open(pkg, "wb").write(data)
        with zipfile.ZipFile(pkg) as z: has_inner = inner in {n.replace("\\", "/") for n in z.namelist()}
        v = subprocess.run(["dotnet", "nuget", "verify", "--all", pkg, "-v", "n"], capture_output=True, text=True)
        out = v.stdout + v.stderr
        author_ms = v.returncode == 0 and "Signature type: Author" in out and "Microsoft Corporation" in out
        print(f"{name} {ver}: {len(data):,} bytes")
        print(f"  SHA-512 as downloaded:  {got}")
        print(f"  NuGet's packageHash:    {pub}  ({'same' if got == pub else 'DIFFERENT'})")
        print(f"  recorded pin:           {pinned or '(none yet)'}  ({'same' if pinned == got else 'not this' if pinned else '-'})")
        print(f"  contains {inner}: {has_inner}")
        print(f"  NuGet signatures verify (author Microsoft Corporation): {author_ms} (exit {v.returncode})")
        if not author_ms: print("  " + "\n  ".join(l for l in out.splitlines() if "Signature" in l or "Subject" in l or "error" in l.lower())[:2000])
        ok = ok and got == pub and has_inner and author_ms
    print("REPORT", "OK" if ok else "NOT OK"); return 0 if ok else 1

def main(work: str) -> int:
    missing = [n for n, (_, h, _) in PACKAGES.items() if not h]
    if missing: raise SystemExit("signing setup: record the reviewed SHA-512 (NuGet packageHash) of " + ", ".join(missing) + " in tools/publish/signing_setup.py first")
    os.makedirs(work, exist_ok=True); out = {}
    for name, (ver, want, inner) in PACKAGES.items():
        data = _nupkg(name, ver)
        got = base64.b64encode(hashlib.sha512(data).digest()).decode()
        if got != want: raise SystemExit(f"signing setup: {name} {ver} has SHA-512 {got}, not the recorded {want}")
        pkg = os.path.join(work, f"{name}.{ver}.nupkg"); open(pkg, "wb").write(data)
        with zipfile.ZipFile(pkg) as z:
            names = {n.replace("\\", "/"): n for n in z.namelist()}
            if inner not in names: raise SystemExit(f"signing setup: {name} {ver} has no {inner}")
            dest = os.path.join(work, name); z.extractall(dest)
        out[name] = os.path.join(dest, *inner.split("/"))
    meta = {"Endpoint": os.environ.get("CCS_SIGN_ENDPOINT", ""), "CodeSigningAccountName": os.environ.get("CCS_SIGN_ACCOUNT", ""), "CertificateProfileName": os.environ.get("CCS_SIGN_PROFILE", "")}
    if not all(meta.values()): raise SystemExit("signing setup: CCS_SIGN_ENDPOINT, CCS_SIGN_ACCOUNT and CCS_SIGN_PROFILE (the release environment's variables) are required")
    mp = os.path.join(work, "metadata.json"); json.dump(meta, open(mp, "w", encoding="utf-8"))
    env = os.environ.get("GITHUB_ENV")
    lines = [f"CCS_SIGNTOOL={out['Microsoft.Windows.SDK.BuildTools']}", f"CCS_SIGN_DLIB={out['Microsoft.ArtifactSigning.Client']}", f"CCS_SIGN_METADATA={mp}"]
    if env: open(env, "a", encoding="utf-8").write("\n".join(lines) + "\n")
    print("\n".join(lines)); return 0

if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] == "--report": sys.exit(report(sys.argv[2] if len(sys.argv) > 2 else "signing-tools"))
    sys.exit(main(sys.argv[1] if len(sys.argv) > 1 else "signing-tools"))
