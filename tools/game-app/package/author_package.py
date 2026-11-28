"""Make a fixed-game package (ccs-game-package/1, SPEC.md) from its package source, a JSON file kept with the game's own records.
Copyright (C) 2026 Rance9, GPL-3.0-or-later.

  python author_package.py new <source.json> --title T --version V --region R --tv ntsc --storage-key KEY --rom FILE
        writes a NEW package source with freshly assigned permanent IDs (game ID and save family ID). It refuses to replace an existing
        file: IDs are assigned once, when a game is first packaged, and never again (a new build reuses its source).
  python author_package.py build <source.json> <out dir> [--root DIR]
        copies every input the source names (paths relative to --root, by default the source's folder) into a new package folder, works out
        each file's length and SHA-256, and writes its package.json. It never assigns or changes an ID. <out dir> must not exist yet.

A package holds only data: the game file, pictures, fonts, plain license texts and JSON text. The player checks all of it again
(ccs-game-package.js) before any game starts; this tool's own checks only catch mistakes early."""
from __future__ import annotations
import argparse, hashlib, json, os, re, shutil, sys, uuid

HERE = os.path.dirname(os.path.abspath(__file__)); SHARED = os.path.normpath(os.path.join(HERE, "..", "shared"))
SOURCE_SCHEMA = "ccs-game-package-source/1"; SCHEMA = "ccs-game-package/1"
KINDS = {"rom": (".nes",), "image": (".png",), "icon": (".ico", ".png"), "font": (".ttf", ".otf", ".woff2", ".ccsf"), "text": (".txt",), "data": (".json",)}
SEG = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]*$")
RESERVED = re.compile(r"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?$", re.I)   # Windows device names (as ccs-game-package.js)
STORAGE_KEY = re.compile(r"^[a-z0-9](?:[a-z0-9-]{0,46}[a-z0-9])?$")
PATH_CHARS, PATH_DEPTH = 160, 6

def sha(b: bytes) -> str: return hashlib.sha256(b).hexdigest()

def content_sha(rom: bytes) -> str:
    if rom[:4] != b"NES\x1a": raise SystemExit("the game file has no iNES header")
    return sha(rom[16 + (512 if rom[6] & 4 else 0):])   # the content identity Classic Cart Studio uses everywhere: after the header and trainer

def pkg_path(p, what: str = "package path") -> str:
    """A destination inside the package: the same rules ccs-game-package.js applies (plain names, no device names, at most 6 levels)."""
    if not isinstance(p, str) or not p or len(p) > PATH_CHARS or p.startswith("/") or "\\" in p or re.match(r"^[A-Za-z]:", p): raise SystemExit(f"not a plain {what}: {p!r}")
    segs = p.split("/")
    if len(segs) > PATH_DEPTH or any(not SEG.match(s) or s.endswith(".") or RESERVED.match(s) for s in segs): raise SystemExit(f"not a plain {what}: {p!r}")
    return p

def storage_key(k) -> str:
    if not isinstance(k, str) or not STORAGE_KEY.match(k) or RESERVED.match(k): raise SystemExit(f"not a usable storage key (lowercase letters, digits and dashes; not a Windows device name): {k!r}")
    return k

def cmd_new(a) -> int:
    storage_key(a.storage_key)
    if os.path.exists(a.source): raise SystemExit(f"{a.source} exists: a package source is made once, so its IDs never change")
    src = {"schema": SOURCE_SCHEMA, "package": {"revision": 1},
           "game": {"id": str(uuid.uuid4()), "region": a.region, "tv_system": a.tv, "title": a.title, "version": a.version, "storage_key": a.storage_key},
           "save_family": {"id": str(uuid.uuid4()), "cart_layout": 1, "reads_cart_layouts": [1]},
           "rom": {"from": a.rom, "path": "rom/" + os.path.basename(a.rom).lower().replace(" ", "-"), "ccsgame": "absent"},
           "files": [], "presentation": {"splash": {"lines": [a.title]}, "about": [{"heading": a.title, "text": "About this game."}]},
           "licenses": [], "notices": [], "distribution": {"modes": ["local"]}, "platforms": {"windows": {"exe_name": re.sub(r"[^A-Za-z0-9 ._-]", "", a.title).strip() or "Game"}}}
    os.makedirs(os.path.dirname(os.path.abspath(a.source)), exist_ok=True)
    with open(a.source, "x", encoding="utf-8") as f: json.dump(src, f, indent=1); f.write("\n")
    print("new package source:", a.source, "game", src["game"]["id"], "save family", src["save_family"]["id"]); return 0

def cmd_build(a) -> int:
    src = json.load(open(a.source, encoding="utf-8")); root = os.path.abspath(a.root or os.path.dirname(os.path.abspath(a.source)))
    if src.get("schema") != SOURCE_SCHEMA: raise SystemExit("not a package source (ccs-game-package-source/1)")
    out = os.path.abspath(a.out)
    if os.path.lexists(out): raise SystemExit(f"{out} exists: a package is written into a new folder")
    storage_key(src.get("game", {}).get("storage_key"))
    # 1. the whole output plan: every destination (the information page and license texts included) checked before anything is made
    entries = []   # (package path, input path, kind)
    rom = src["rom"]; entries.append((pkg_path(rom["path"], "game file path"), rom["from"], "rom"))
    for f in src.get("files", []): entries.append((pkg_path(f["path"], "file path"), f["from"], f["kind"]))
    info = pkg_path(src["presentation"].get("ccs_info") or "info/ccs-info.json", "information page path")   # the shared CCS page unless the source names its own
    if not any(p == info for p, _, _ in entries): entries.append((info, os.path.join(SHARED, "ccs-info.json"), "data"))
    for l in src.get("licenses", []): entries.append((pkg_path(l["path"], "license path"), l["from"], "text"))
    seen, plan = set(), []
    for p, frm, kind in entries:
        if p.lower() in seen or p.lower() == "package.json": raise SystemExit(f"{p} is named twice")
        seen.add(p.lower())
        if kind not in KINDS or not p.lower().endswith(KINDS[kind]): raise SystemExit(f"{p}: not a {kind} file type")
        dst = os.path.normpath(os.path.join(out, *p.split("/")))
        if os.path.commonpath([out, dst]) != out or dst == out: raise SystemExit(f"{p} would be written outside the package folder")
        ip = frm if os.path.isabs(frm) else os.path.join(root, frm)   # an input may come from anywhere the source names
        if not os.path.isfile(ip) or os.path.islink(ip): raise SystemExit(f"input not found or not a plain file: {ip}")
        plan.append((p, ip, kind, dst))
    for p, _, _, _ in plan:   # a file where another needs a folder (art.png and art.png/x.png)
        if any(q.lower().startswith(p.lower() + "/") for q, _, _, _ in plan): raise SystemExit(f"{p} is both a file and a folder")
    # 2. only now: the new folder and its files (never replacing anything)
    os.makedirs(out); files = []
    for p, ip, kind, dst in plan:
        b = open(ip, "rb").read(); os.makedirs(os.path.dirname(dst), exist_ok=True)
        with open(dst, "xb") as f: f.write(b)
        files.append({"path": p, "sha256": sha(b), "length": len(b), "kind": kind})
    rb = open(os.path.join(out, *rom["path"].split("/")), "rb").read()
    pres = json.loads(json.dumps(src["presentation"])); pres["ccs_info"] = info
    m = {"schema": SCHEMA, "package": src["package"], "game": src["game"], "save_family": src["save_family"],
         "rom": {"path": rom["path"], "sha256": sha(rb), "length": len(rb), "content_sha256": content_sha(rb), "ccsgame": rom.get("ccsgame", "absent")},
         "files": files, "presentation": pres,
         "licenses": [{"title": l["title"], "covers": l["covers"], "path": l["path"]} for l in src.get("licenses", [])],
         "notices": src.get("notices", []), "distribution": src["distribution"], "platforms": src["platforms"]}
    if "steam" in src: m["steam"] = src["steam"]
    with open(os.path.join(out, "package.json"), "x", encoding="utf-8") as f: json.dump(m, f, indent=1); f.write("\n")
    print("package:", out, len(files), "files, game", m["game"]["id"], "ROM", m["rom"]["sha256"][:16]); return 0

def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0]); sub = ap.add_subparsers(dest="cmd", required=True)
    n = sub.add_parser("new"); n.add_argument("source"); n.add_argument("--title", required=True); n.add_argument("--version", required=True)
    n.add_argument("--region", required=True, choices=["na", "eu", "jp", "au", "world"]); n.add_argument("--tv", default="ntsc", choices=["ntsc", "pal", "dendy"])
    n.add_argument("--storage-key", required=True); n.add_argument("--rom", required=True)
    b = sub.add_parser("build"); b.add_argument("source"); b.add_argument("out"); b.add_argument("--root")
    a = ap.parse_args(argv); return cmd_new(a) if a.cmd == "new" else cmd_build(a)

if __name__ == "__main__":
    sys.exit(main())
