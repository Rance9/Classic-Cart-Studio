"""Check the archive reader's vendored sources (tools/archive-reader/third_party) against their record, vendor.json.

  python check_vendor.py                      every vendored file is listed in vendor.json with its size and SHA-256, and nothing else
                                              is there (offline; the release workflow runs this before it builds the reader)
  python check_vendor.py --sources DIR        also: each pinned release archive in DIR (named as its download address ends) has the
                                              recorded SHA-256, and every vendored file is byte for byte the same file in that archive
  python check_vendor.py --sources DIR --record   write vendor.json's file list from the current files, after the archive check passes

Exit 0 only when everything matches. Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import argparse, hashlib, json, os, sys, tarfile

HERE = os.path.dirname(os.path.abspath(__file__)); THIRD = os.path.join(HERE, "third_party"); RECORD = os.path.join(HERE, "vendor.json")


def sha256(b: bytes) -> str: return hashlib.sha256(b).hexdigest()


def present() -> dict:
    out = {}
    for d, _, names in os.walk(THIRD):
        for n in names:
            p = os.path.join(d, n); rel = os.path.relpath(p, THIRD).replace("\\", "/")
            with open(p, "rb") as f: b = f.read()
            out[rel] = {"size": len(b), "sha256": sha256(b)}
    return dict(sorted(out.items()))


def check_archives(rec: dict, files: dict, src_dir: str) -> list[str]:
    bad = []
    for top, s in rec["sources"].items():
        arc = os.path.join(src_dir, s["url"].rsplit("/", 1)[1])
        try:
            with open(arc, "rb") as f: data = f.read()
        except OSError as e: bad.append(f"{top}: {arc} not readable ({e})"); continue
        if sha256(data) != s["sha256"]: bad.append(f"{top}: {arc} SHA-256 {sha256(data)} is not the recorded {s['sha256']}"); continue
        with tarfile.open(arc) as t:
            for rel in [r for r in files if r.split("/", 1)[0] == top]:
                name = s["root"] + "/" + rel.split("/", 1)[1]
                try: m = t.extractfile(name)
                except KeyError: m = None
                if m is None: bad.append(f"{rel}: not a file in {os.path.basename(arc)}"); continue
                if sha256(m.read()) != files[rel]["sha256"]: bad.append(f"{rel}: differs from {name} in {os.path.basename(arc)}")
    return bad


def main() -> int:
    ap = argparse.ArgumentParser(); ap.add_argument("--sources"); ap.add_argument("--record", action="store_true"); a = ap.parse_args()
    rec = json.load(open(RECORD, encoding="utf-8")); now = present(); bad = []
    unknown = [r for r in now if r.split("/", 1)[0] not in rec["sources"]]
    if unknown: bad.append(f"files outside every recorded source: {unknown[:5]}")
    if a.sources:
        bad += check_archives(rec, now, a.sources)
    if a.record:
        if not a.sources: print("--record needs --sources (the release archives the files come from)"); return 2
        if bad: print("\n".join(bad)); print("RESULT: FAIL (nothing recorded)"); return 1
        head = json.dumps({k: v for k, v in rec.items() if k != "files"}, indent=1)[:-2]   # one line per file below
        body = ",\n".join(f"  {json.dumps(r)}: {json.dumps(v)}" for r, v in now.items())
        with open(RECORD, "w", encoding="utf-8", newline="\n") as f: f.write(head + ',\n "files": {\n' + body + "\n }\n}\n")
        print(f"recorded {len(now)} files"); return 0
    want = rec.get("files") or {}
    missing = [r for r in want if r not in now]; extra = [r for r in now if r not in want]
    changed = [r for r in want if r in now and now[r] != want[r]]
    if missing: bad.append(f"missing: {missing[:5]}")
    if extra: bad.append(f"not recorded: {extra[:5]}")
    if changed: bad.append(f"changed: {changed[:5]}")
    print("\n".join(bad) if bad else f"{len(now)} vendored files match vendor.json" + (" and their release archives" if a.sources else ""))
    print("RESULT:", "PASS" if not bad else "FAIL"); return 0 if not bad else 1


if __name__ == "__main__": sys.exit(main())
