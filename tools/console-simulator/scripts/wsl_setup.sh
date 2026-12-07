#!/bin/bash
# Console Simulator toolchain setup (runs inside the WSL Ubuntu distribution or on a Linux CI runner; no root, no sudo, no system-wide change).
#   zig (pinned, SHA-256 verified) -> $CCS_SIM_TOOLCHAIN/zig
#   qemu-user and libc6-armhf-cross (dpkg-deb -x) -> $CCS_SIM_TOOLCHAIN/deb. Their metadata comes from a package index this script refreshes
#   itself, into $CCS_SIM_TOOLCHAIN/apt, from Ubuntu's own package sources with apt's signature and freshness checks and the system's
#   trusted keys; the system's own index is neither used nor changed. That one refreshed index answers every lookup: the version, the file
#   name, its SHA-256 and the download (apt-get download of exactly that version). When Ubuntu's servers cannot serve the file, the same
#   file from another full Ubuntu mirror, accepted only with the SHA-256 the refreshed index lists for it.
#   A refresh that fails, even in part, stops the setup with apt's reason; an earlier index is never used instead.
# Everything lands under one user-owned prefix (default ~/.cache/ccs-sim/toolchain); `clean --toolchain` removes it.
# Test seams (tools/console-simulator/test_toolchain_fetch.py): CCS_SIM_APT_SOURCES = one sources file used instead of Ubuntu's own;
# CCS_SIM_MIRRORS = the fallback mirrors.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"; LOCK="$HERE/../toolchain.lock.json"
TC="${CCS_SIM_TOOLCHAIN:-$HOME/.cache/ccs-sim/toolchain}"; mkdir -p "$TC/dl" "$TC/deb"
j() { python3 -c "import json,sys; d=json.load(open('$LOCK')); print(eval('d'+sys.argv[1]))" "$1"; }
ZV=$(j "['zig']['version']"); ZU=$(j "['zig']['linux_x86_64']['url']"); ZS=$(j "['zig']['linux_x86_64']['sha256']")
echo "== toolchain prefix: $TC"
if [ ! -x "$TC/zig/zig" ]; then
  f="$TC/dl/zig-x86_64-linux-$ZV.tar.xz"
  if [ ! -f "$f" ]; then echo "downloading zig $ZV"; curl -fsSL -o "$f.part" "$ZU" && mv "$f.part" "$f"; fi
  echo "$ZS  $f" | sha256sum -c - >/dev/null && echo "zig archive SHA-256 verified" || { echo "zig archive SHA-256 MISMATCH: refusing to install"; rm -f "$f"; exit 2; }
  rm -rf "$TC/zig.tmp" && mkdir -p "$TC/zig.tmp" && tar -xJf "$f" -C "$TC/zig.tmp" --strip-components=1 && mv "$TC/zig.tmp" "$TC/zig"
  echo "zig installed: $("$TC/zig/zig" version)"
else echo "zig present: $("$TC/zig/zig" version)"; fi
MIRRORS="${CCS_SIM_MIRRORS:-https://mirrors.kernel.org/ubuntu https://mirrors.edge.kernel.org/ubuntu https://mirrors.mit.edu/ubuntu https://mirror.math.princeton.edu/pub/ubuntu}"

# the user-owned index: every apt-get and apt-cache call below passes APT_OPTS, so all of them read this index and nothing else
APT_DIR="$TC/apt"
APT_OPTS=(-o "Dir::State=$APT_DIR/state" -o "Dir::State::status=$APT_DIR/state/status" -o "Dir::Cache=$APT_DIR/cache"
          -o "Dir::Etc::sourcelist=$APT_DIR/sources.list" -o "Dir::Etc::sourceparts=$APT_DIR/sources.list.d" -o "Acquire::Languages=none")
REFRESHED=""
apt_sources() {   # Ubuntu's own package sources only: another repository configured on the machine neither supplies these packages nor can stop the setup
  rm -rf "$APT_DIR/sources.list.d"; mkdir -p "$APT_DIR/sources.list.d"; : > "$APT_DIR/sources.list"
  if [ -n "${CCS_SIM_APT_SOURCES:-}" ]; then cp "$CCS_SIM_APT_SOURCES" "$APT_DIR/sources.list.d/"
  else
    if [ -f /etc/apt/sources.list ]; then cp /etc/apt/sources.list "$APT_DIR/sources.list"; fi
    if [ -f /etc/apt/sources.list.d/ubuntu.sources ]; then cp /etc/apt/sources.list.d/ubuntu.sources "$APT_DIR/sources.list.d/"; fi
  fi
  if ! grep -qsE '^[[:space:]]*(deb[[:space:]]|Types:.*deb)' "$APT_DIR/sources.list" "$APT_DIR/sources.list.d/"*; then
    echo "no Ubuntu package source found (/etc/apt/sources.list.d/ubuntu.sources or /etc/apt/sources.list)"; return 1; fi
}
apt_refresh() {   # once per run, and only when a package must be fetched; the previous index is removed first, so none can stand in for a failed refresh
  [ -n "$REFRESHED" ] && return 0
  apt_sources || return 1
  rm -rf "$APT_DIR/state" "$APT_DIR/cache" "$APT_DIR/refreshed.json"
  mkdir -p "$APT_DIR/state/lists/partial" "$APT_DIR/cache/archives/partial"; : > "$APT_DIR/state/status"
  echo "refreshing the signed package index (Ubuntu's own sources -> $APT_DIR; the system's index is not used)"
  if ! apt-get "${APT_OPTS[@]}" -q --error-on=any update > "$APT_DIR/update.log" 2>&1; then
    echo "refreshing the signed package index FAILED; no earlier index is used instead. apt reported:"
    grep -E '^(E|W|Err):' "$APT_DIR/update.log" | head -20 || tail -20 "$APT_DIR/update.log"
    rm -rf "$APT_DIR/state/lists"; return 1; fi
  if ! compgen -G "$APT_DIR/state/lists/*Release" >/dev/null; then
    echo "the refreshed index holds no signed Release file"; rm -rf "$APT_DIR/state/lists"; return 1; fi
  python3 - "$APT_DIR" <<'EOF' || { echo "could not record the refreshed index"; return 1; }
import datetime, glob, json, os, sys
d = sys.argv[1]; rel = []
for f in sorted(glob.glob(os.path.join(d, "state", "lists", "*Release"))):
    if f.endswith("_Release") and os.path.exists(f[:-len("Release")] + "InRelease"): continue
    fields = {}
    for line in open(f, encoding="utf-8", errors="replace"):
        if line.startswith(" ") or ":" not in line: continue
        k, v = line.split(":", 1)
        if k in ("Origin", "Suite", "Codename", "Date", "Valid-Until") and k not in fields: fields[k] = v.strip()
    rel.append(dict(fields, file=os.path.basename(f)))
json.dump({"refreshed": datetime.datetime.now(datetime.timezone.utc).isoformat(), "sources": sorted(os.listdir(os.path.join(d, "sources.list.d"))),
           "releases": rel}, open(os.path.join(d, "refreshed.json"), "w"), indent=1)
print("index refreshed: %d signed Release files (%s)" % (len(rel), ", ".join(sorted({r.get("Suite", "?") for r in rel}))))
EOF
  REFRESHED=1; }
F_VER=""; F_DEB=""
fetch_deb() {   # the package's entry in the refreshed index: version, file name, SHA-256; apt-get download of exactly that version, else the same
                # file from another full Ubuntu mirror; either way the file is kept only when its SHA-256 is the one that entry lists
  local pkg="$1" info ver fn sha got out m
  F_VER=""; F_DEB=""
  info=$(apt-cache "${APT_OPTS[@]}" show --no-all-versions "$pkg" 2>/dev/null || true)
  ver=$(awk '/^Version:/{print $2; exit}' <<<"$info"); fn=$(awk '/^Filename:/{print $2; exit}' <<<"$info"); sha=$(awk '/^SHA256:/{print $2; exit}' <<<"$info")
  if [ -z "$ver" ] || [ -z "$fn" ] || [ -z "$sha" ]; then echo "$pkg has no complete entry (version, file, SHA-256) in the refreshed signed index"; return 1; fi
  echo "$pkg $ver in the refreshed index: $fn"
  rm -f "$TC/dl/${pkg}_"*.deb "$TC/dl/${pkg}_"*.part "$TC/dl/${pkg}_"*.FAILED
  if ( cd "$TC/dl" && apt-get "${APT_OPTS[@]}" -q download "$pkg=$ver" ) > "$APT_DIR/download-$pkg.log" 2>&1; then
    got=$(ls "$TC/dl/${pkg}_"*.deb 2>/dev/null | head -1 || true)
    if [ -n "$got" ] && echo "$sha  $got" | sha256sum -c --status -; then
      echo "$pkg: apt-get download, SHA-256 matches the refreshed index"; F_VER="$ver"; F_DEB="$got"; return 0; fi
    echo "$pkg: the downloaded file's SHA-256 is not the refreshed index's; discarded"; rm -f "$TC/dl/${pkg}_"*.deb
  else
    grep -E '^(E|W|Err):' "$APT_DIR/download-$pkg.log" | head -3 || true
    rm -f "$TC/dl/${pkg}_"*.FAILED   # apt-get keeps a file that failed its hash check under this name
  fi
  out="$TC/dl/$(basename "$fn")"
  for m in $MIRRORS; do
    echo "apt-get download of $pkg failed; trying $m"
    if curl -fsSL --retry 2 --max-time 300 -o "$out.part" "$m/$fn" && echo "$sha  $out.part" | sha256sum -c --status -; then
      mv "$out.part" "$out"; echo "$pkg from $m: SHA-256 matches the refreshed index"; F_VER="$ver"; F_DEB="$out"; return 0; fi
    rm -f "$out.part"
  done
  return 1; }
for pkg in qemu-user libc6-armhf-cross; do
  if [ ! -f "$TC/deb/.$pkg.done" ]; then
    apt_refresh || { echo "could not refresh the signed package index: nothing was fetched"; exit 5; }
    echo "fetching $pkg (no root)"; fetch_deb "$pkg" || { echo "could not fetch $pkg from any mirror"; exit 4; }
    deb="$F_DEB"; ver=$(dpkg-deb -f "$deb" Version)
    if [ "$(dpkg-deb -f "$deb" Package)" != "$pkg" ] || [ "$ver" != "$F_VER" ]; then echo "$deb is not $pkg $F_VER as the index lists"; rm -f "$deb"; exit 4; fi
    want=$(j "['debian_packages']['$pkg']['version']")
    if [ "$ver" != "$want" ]; then echo "WARNING: $pkg version $ver differs from the lock ($want); recording the actual version"; fi
    dpkg-deb -x "$deb" "$TC/deb"; sha=$(sha256sum "$deb" | cut -c1-64); echo "$pkg $ver sha256=$sha" > "$TC/deb/.$pkg.done"; echo "$pkg $ver extracted (deb sha256 $sha)"
  else echo "$(cat "$TC/deb/.$pkg.done") (present)"; fi
done
Q="$TC/deb/usr/bin/qemu-arm"; [ -x "$Q" ] || { echo "qemu-arm missing after extraction"; exit 3; }
echo "qemu-arm: $("$Q" --version | head -1)"
python3 - "$TC" <<'EOF'
import json, os, subprocess, sys, datetime
tc = sys.argv[1]
def run(*a):
    try: return subprocess.run(a, capture_output=True, text=True, timeout=60).stdout.strip().splitlines()[0]
    except Exception as e: return f"error: {e}"
idx = os.path.join(tc, "apt", "refreshed.json")
m = {"schema": "ccs-sim-toolchain-manifest/1", "generated": datetime.datetime.now(datetime.timezone.utc).isoformat(), "prefix": tc,
     "zig": run(os.path.join(tc, "zig", "zig"), "version"), "qemu_arm": run(os.path.join(tc, "deb", "usr", "bin", "qemu-arm"), "--version"),
     "gcc": run("gcc", "--version"), "packages": {n.split(".")[1].replace(".done", ""): open(os.path.join(tc, "deb", n)).read().strip() for n in os.listdir(os.path.join(tc, "deb")) if n.endswith(".done")},
     "package_index": json.load(open(idx)) if os.path.exists(idx) else None,
     "armhf_sysroot": os.path.join(tc, "deb", "usr", "arm-linux-gnueabihf")}
json.dump(m, open(os.path.join(tc, "manifest.json"), "w"), indent=1); print("manifest written:", os.path.join(tc, "manifest.json"))
EOF
echo "setup complete (no root used; nothing outside $TC was changed)"
