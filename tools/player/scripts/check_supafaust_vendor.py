#!/usr/bin/env python3
"""Check the vendored Beetle Supafaust (tools/player/third_party/supafaust) against the upstream commit it is based on.

    python tools/player/scripts/check_supafaust_vendor.py --upstream <the upstream source archive of the base commit (.tar.gz)>

The archive is GitHub's source archive of the base commit (https://codeload.github.com/libretro/supafaust/tar.gz/<commit>); its own
comment names the commit, and the check refuses an archive of any other commit. Every vendored file must have the content it has at the
base commit, except the files the recorded patch series changes, which must equal the base content with every patch applied in order.
Upstream files left out of the copy must be in the left-out list (VENDORED.md); files the copy adds must be the recorded metadata. The
patch files must have the SHA-256 recorded here and in VENDORED.md, and the player's SNES core build identity (tools/player/core/gp.h
GP_SNES_CORE_BUILD) must name the base and this patch set. Exit status 0 when everything matches."""
import argparse, hashlib, os, re, subprocess, sys, tarfile, tempfile

BASE = "642d1d1b6684aa7e306a02a89885f3f5456a5157"
PATCHES = [("0001-Honor-the-supafaust_renderer-option.patch", "677aafdbc4cb7a7ceb9bfa93501e3b7f91725be8abdfb55a7be4d385ee3c3053")]
# copied from upstream (besides mednafen/)
ROOT_COPIED = ["libretro.cpp", "libretro.h", "COPYING", "README", "README.md", "Makefile.common"]
# added by this repository
ADDED = {"VENDORED.md"} | {"patches/" + n for n, _ in PATCHES}
# upstream parts this repository does not use (VENDORED.md): the Android and upstream build files, the CI and editor settings
LEFT_OUT = {"Makefile", "link.T", ".gitlab-ci.yml", ".gitignore", ".editorconfig"}
LEFT_OUT_PREFIXES = ("jni/",)


def patch_set_id() -> str:
    """The patch set's identity: the first 8 hex digits of the SHA-256 of the patches' SHA-256 values, one per line, in series order."""
    return hashlib.sha256("".join(h + "\n" for _, h in PATCHES).encode()).hexdigest()[:8]


def core_build() -> str:
    return BASE[:8] + "+patches." + patch_set_id()


def upstream_files(archive: str) -> dict:
    """path -> bytes of every file in the source archive (its one top-level folder removed)."""
    out = {}
    with tarfile.open(archive, "r:gz") as t:
        if t.pax_headers.get("comment") != BASE: raise SystemExit(f"the archive is not of commit {BASE} (its comment: {t.pax_headers.get('comment')!r})")
        for m in t.getmembers():
            if not m.isfile(): continue
            parts = m.name.split("/", 1)
            if len(parts) == 2: out[parts[1]] = t.extractfile(m).read()
    return out


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0]); ap.add_argument("--upstream", required=True); a = ap.parse_args()
    repo = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))
    vend = os.path.join(repo, "tools", "player", "third_party", "supafaust"); problems = []
    up = upstream_files(a.upstream)
    # the patch files
    for name, want in PATCHES:
        p = os.path.join(vend, "patches", name)
        got = hashlib.sha256(open(p, "rb").read()).hexdigest() if os.path.isfile(p) else "missing"
        if got != want: problems.append(f"patches/{name}: SHA-256 {got}, recorded {want}")
    on_disk = sorted(n for n in os.listdir(os.path.join(vend, "patches")) if not n.startswith(".")) if os.path.isdir(os.path.join(vend, "patches")) else []
    if on_disk != sorted(n for n, _ in PATCHES): problems.append(f"patches/ holds {on_disk}, the recorded series is {[n for n, _ in PATCHES]}")
    vmd = open(os.path.join(vend, "VENDORED.md"), encoding="utf-8").read()
    for name, h in PATCHES:
        if name not in vmd or h not in vmd: problems.append(f"VENDORED.md does not record {name} with its SHA-256")
    if core_build() not in vmd: problems.append(f"VENDORED.md does not name the core build {core_build()}")
    gph = open(os.path.join(repo, "tools", "player", "core", "gp.h"), encoding="utf-8").read()
    m = re.search(r'#define GP_SNES_CORE_BUILD "([^"]+)"', gph)
    if not m or m.group(1) != core_build(): problems.append(f"gp.h GP_SNES_CORE_BUILD is {m.group(1) if m else 'missing'}, expected {core_build()}")
    m = re.search(r'#define GP_SNES_CORE_VERSION "([^"]+)"', gph)
    if not m or m.group(1) != BASE[:8]: problems.append(f"gp.h GP_SNES_CORE_VERSION is {m.group(1) if m else 'missing'}, expected {BASE[:8]}")
    # the files the series changes, and their expected content: the base content with every patch applied in order
    affected = []
    for name, _ in PATCHES:
        for line in open(os.path.join(vend, "patches", name), "rb").read().decode("utf-8").splitlines():
            if line.startswith("+++ b/") and line[6:] not in affected: affected.append(line[6:])
    expected = {}
    with tempfile.TemporaryDirectory() as t:
        for f in affected:
            os.makedirs(os.path.dirname(os.path.join(t, f)) or t, exist_ok=True); open(os.path.join(t, f), "wb").write(up[f])
        for name, _ in PATCHES:
            r = subprocess.run(["git", "-c", "core.autocrlf=false", "apply", "--unsafe-paths", os.path.join(vend, "patches", name)], cwd=t, capture_output=True, text=True)
            if r.returncode: problems.append(f"patches/{name} does not apply to the base: {r.stderr.strip()[:300]}")
        for f in affected: expected[f] = open(os.path.join(t, f), "rb").read()
    # every upstream file at the base, against the copy
    counts = {"identical": 0, "patched as recorded": 0, "left out (recorded list)": 0}
    for path, base_bytes in up.items():
        mine = os.path.join(vend, *path.split("/"))
        if not (path.startswith("mednafen/") or path in ROOT_COPIED):
            if path in LEFT_OUT or path.startswith(LEFT_OUT_PREFIXES):
                counts["left out (recorded list)"] += 1
                if os.path.exists(mine): problems.append(f"{path}: recorded as left out but present in the copy")
            else: problems.append(f"{path}: an upstream file that is neither copied nor in the left-out list")
            continue
        if not os.path.isfile(mine): problems.append(f"{path}: missing from the copy"); continue
        have = open(mine, "rb").read()
        if path in expected:
            if have == expected[path]: counts["patched as recorded"] += 1
            else: problems.append(f"{path}: differs from the base with the recorded patches applied")
        elif have == base_bytes: counts["identical"] += 1
        else: problems.append(f"{path}: differs from the base commit (not a recorded patch)")
    # files the copy adds
    for dp, _, fs in os.walk(vend):
        for f in fs:
            rel = os.path.relpath(os.path.join(dp, f), vend).replace(os.sep, "/")
            if rel not in up and rel not in ADDED: problems.append(f"{rel}: in the copy but not at the base commit and not recorded metadata")
    for k, v in counts.items(): print(f"{k}: {v}")
    print(f"patch series: {len(PATCHES)} ({', '.join(n for n, _ in PATCHES)}); files changed: {', '.join(affected)}; core build {core_build()}")
    for p in problems: print("PROBLEM:", p)
    print("Supafaust copy: " + ("matches the base commit and the recorded patches" if not problems else f"{len(problems)} problem(s)"))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
