"""The page Classic Cart Studio for Windows shows for ClassicCartStudio.exe --play FILE (PlayFile.cs): the shared game player and its screens,
the same files the website and the fixed-game apps carry (player_bundle.py and tools/rom-pipeline/studio), with the --play page itself.
The backend finds it in the installation as player/web (companion.spec) and the window serves it from there.
Copyright (C) 2026 Rance9, GPL-3.0-or-later.

  python build_play_page.py <new folder> --wasm <ccs-player.wasm>"""
from __future__ import annotations
import argparse, json, os, shutil, sys

HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(REPO, "tools", "publish")); import player_bundle   # noqa: E402

def build(out: str, wasm: str) -> dict:
    out = os.path.abspath(out)
    if os.path.exists(out): raise SystemExit(f"{out} exists: the page is built into a new folder")
    os.makedirs(out)
    page, studio = os.path.join(HERE, "host", "page"), os.path.join(REPO, "tools", "rom-pipeline", "studio")
    for f in ("play-file.html", "play-file.js", "game-app.css"): shutil.copy2(os.path.join(page, f), out)
    for f in ("ccs-play.js", "ccs-play-ui.js", "ccs-play.css", "ccs-saves.js"): shutil.copy2(os.path.join(studio, f), out)   # the shared player, unchanged
    shutil.copy2(os.path.join(REPO, "tools", "publish", "assets", "brand-wordmark.png"), out)
    shutil.copy2(os.path.join(HERE, "shared", "ccs-info.json"), out)
    os.makedirs(os.path.join(out, "licenses"))
    shutil.copy2(os.path.join(REPO, "LICENSE"), os.path.join(out, "licenses", "player-GPL-3.0.txt")); shutil.copy2(os.path.join(REPO, "THIRD_PARTY_NOTICES.md"), os.path.join(out, "licenses", "THIRD_PARTY_NOTICES.md"))
    engine = player_bundle.write(out, wasm)
    info = {"schema": "ccs-play-page/1", "engine": engine}
    json.dump(info, open(os.path.join(out, "play-page.json"), "w"), indent=1)
    return info

def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0]); ap.add_argument("out"); ap.add_argument("--wasm", required=True)
    a = ap.parse_args(argv); print(json.dumps(build(a.out, a.wasm), indent=1)); return 0

if __name__ == "__main__":
    sys.exit(main())
