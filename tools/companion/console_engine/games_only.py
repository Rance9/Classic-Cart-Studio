"""A collection's games without CCS HOME: when CCS Mod is not chosen, Classic Cart Studio puts on the console only what the collection's
Hakchi game entries in Original Menu need (hakchi_publish.py), never CCS HOME's program, themes, pictures or music. Classic Cart
Studio's game player, its fonts, settings and each such game's own session come only for the games Original Menu starts with that player
(the "player" route: every Super NES game, and every NES game on the Super NES Classic). Copyright (C) 2026 Rance9, GPL-3.0-or-later.

Where (written by ccs_install.Installer, recorded like every copy it makes):
  /var/lib/ccs/games/<version>.<attempt>/   one copy per installation attempt, never changed afterwards:
      roms/<content SHA-256>.nes|.sfc       the game files the Hakchi entries launch where they are (the same bytes as in the collection's
                                            console package; an Included Game's own file always travels, with its license)
      bin/ccs-player-armv7, bin/ccs-play,   only with a game of the player route: the game player and the launcher its entries run, the
      fonts/, config/, play/<id>.json       player's fonts and settings and each such game's own session, as the console package has them
      licenses/NOTICE.txt                   each game file's terms and source, in the words every console package uses (native_home/notices.py)
      licenses/<game>-<license file>        the license texts those games require, byte for byte from their records
  /var/lib/ccs/install/games-<copy>.json    this program's record of the copy (its files and their SHA-256)
Nothing here is a HOME: no pointer names it (pkg/current is never changed for it), it is not under pkg/, it has no HOME session and no
menu entry opens a HOME from it. A game whose Hakchi entry carries Hakchi's own copy of its file (a file without its header, or one whose header Hakchi
rewrites) needs nothing here; a built-in game is a reference to the console's own game. When CCS Mod is added later, CCS HOME's own copy
arrives under pkg/, the Hakchi entries are written again naming the game files in it (one copy of each game on the console), and the games
copy is removed once no entry names it."""
from __future__ import annotations
import hashlib, json
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)

GAMES_DIR = "/var/lib/ccs/games"
RECORD = "ccs-owned-games/1"
SCHEMA = "ccs-games-copy/1"

def _sha(b: bytes) -> str: return hashlib.sha256(b).hexdigest()

def size_text(n: int) -> str:
    """a byte count in plain decimal units (1 KB = 1,000 bytes)"""
    if n < 1000: return T("studio.games_only.bytes", count=n)
    for unit, d in (("KB", 1e3), ("MB", 1e6), ("GB", 1e9)):
        if n < d * 1000 or unit == "GB": return f"{n / d:.1f} {unit}"
    return f"{n:,} bytes"

PLAYER_FILES = ("bin/ccs-player-armv7", "bin/ccs-play", "config/player-settings.json", "config/controller-map.txt")   # with fonts/ and play/<id>.json
def is_player_file(rel: str) -> bool:
    """a file of the games copy that is the game player's (not a game file or a notice)"""
    return rel in PLAYER_FILES or rel.startswith(("fonts/", "play/"))

def player_files(sp: dict, package_files: dict) -> list[str]:
    """the package's files the games of the player route need (none when the collection has no such game): the player, its launcher,
    fonts and settings, and each such game's own session"""
    ids = [g["ccs_id"] for g in sp["games"] if g.get("status") == "publish" and g.get("route") == "player"]
    if not ids: return []
    out = list(PLAYER_FILES) + sorted(r for r in package_files if r.startswith("fonts/")) + [f"play/{i}.json" for i in ids]
    return sorted(dict.fromkeys(out))

def needed_roms(sp: dict) -> list[str]:
    """the package's game files the Hakchi entries need on the console (paths in the package, roms/<SHA-256>.nes): each game added as a
    Hakchi game whose entry launches its file where it is, and each Included Game added as a Hakchi game (its own unchanged file travels
    with its license even where its entry carries Hakchi's copy)"""
    from native_home import notices as NT
    inc = NT.included(); out = []
    for g in sp["games"]:
        if g.get("status") != "publish" or g.get("kind") != "file" or not g.get("rom"): continue
        if g.get("copy") is None or g.get("content_sha256") in inc: out.append(g["rom"])
    return sorted(dict.fromkeys(out))

def notice(roms: list[str], label: str, player: list[str] | None = None, player_mp3: bool = False) -> dict[str, bytes]:
    """licenses/ for these game files (and, with games of the player route, the game player's files): the license texts their records
    require and NOTICE.txt, whose parts are the ones every console package carries (native_home/notices.py build), under a heading for a
    folder of game files"""
    from native_home import notices as NT
    out, mx = NT.build(list(roms) + list(player or []), [], label, player_mp3)
    texts = {n: b for n, b in out.items() if n != "NOTICE.txt"}
    L = [f"Notices for the game files of this collection ({label}), made by Classic Cart Studio", "=" * 76,
         "The game files of this collection that its Hakchi games in Original Menu use, with who made each one, the terms it comes under and",
         "where its exact source is" + (", and Classic Cart Studio's game player, which Original Menu starts for some of them" if player else "")
         + ". The license texts these require are in this folder. No CCS HOME is in this folder.", ""]
    for c in mx["parts"]:
        fs = c["files"]
        L.append(c["title"]); L.append("  Files: " + (", ".join(fs) if len(fs) <= 6 else f"{len(fs)} files, among them " + ", ".join(fs[:4])))
        for k, v in (("What it is", c["what"]), ("Terms", c["terms"]), ("Source", c["source"])):
            if v: L.append(f"  {k}: {v}")
        if c["texts"]: L.append("  Texts in this folder: " + ", ".join(c["texts"]))
        L.append("")
    if texts: L += ["The license texts in this folder", "-" * 32] + [f"  {n} ({len(b):,} bytes, SHA-256 {_sha(b)})" for n, b in sorted(texts.items())]
    return {**texts, "NOTICE.txt": ("\n".join(L) + "\n").encode("utf-8")}

def files_for(package_dir: str, package_files: dict, sp: dict, label: str) -> tuple[list[dict], dict[str, bytes]]:
    """the games copy for a collection's console package: ([{"path", "size", "sha256", "mode", "from": "package" (the same path in the package)
    or "made"}], {path: bytes} of the files made here). package_files: the package's checked {path: SHA-256}. Deterministic: the same
    package and records always give the same copy"""
    import os
    files, made = [], {}; pl = player_files(sp, package_files); mp3 = False
    for rel in needed_roms(sp) + pl:
        if rel not in package_files: raise ValueError(T("studio.games_only.not_console_package", file=rel))
        with open(os.path.join(package_dir, *rel.split("/")), "rb") as f: b = f.read()
        if _sha(b) != package_files[rel]: raise ValueError(T("studio.games_only.differs_from_package_s_manifest", file=rel))
        if rel == "bin/ccs-player-armv7":
            from native_home import notices as NT
            mp3 = NT.MP3_MARK in b
        files.append({"path": rel, "size": len(b), "sha256": package_files[rel], "mode": "0o755" if rel.startswith("bin/") else "0o644", "from": "package"})
    rels = [f["path"] for f in files if not is_player_file(f["path"])]
    if rels:
        for n, b in sorted(notice(rels, label, [f["path"] for f in files if is_player_file(f["path"])], mp3).items()):
            made["licenses/" + n] = b; files.append({"path": "licenses/" + n, "size": len(b), "sha256": _sha(b), "mode": "0o644", "from": "made"})
    return sorted(files, key=lambda f: f["path"]), made

def version(files: list[dict]) -> str:
    """the copy's version: the SHA-256 of its file list (paths, SHA-256 and modes), as a copy name begins with its first 16 hex"""
    return _sha(json.dumps([[f["path"], f["sha256"], f["mode"]] for f in files], separators=(",", ":")).encode())
