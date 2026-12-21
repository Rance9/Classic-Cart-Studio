"""The game player's files, the same set for every place it runs: the website's play/ folder (build_site_ci.py) and every fixed-game app
(tools/game-app/build_game_app.py). One function writes them, so the website and the apps can never carry different player files.
  ccs-player.wasm         the engine (tools/player, host_web.c), built by tools/player/scripts/build_player.sh web with the pinned zig
  ccs-play-worklet.js     the sound worklet (tools/rom-pipeline/studio)
  pad-db.json             the known-controllers table (tools/player/third_party/sdl_gamecontrollerdb), the Windows player's own
  fonts/                  the menus' fonts, baked from the HOME's fonts (tools/player/bake_fonts.py), with their licenses
  engine.json             the engine's SHA-256, core, core build and toolchain: a page never mixes an engine with another build's runtime"""
from __future__ import annotations
import hashlib, json, os, re, shutil, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))

def engine_info(wasm: str) -> dict:
    gh = open(os.path.join(REPO, "tools", "player", "core", "gp.h"), encoding="utf-8").read()
    core = " ".join(re.search(rf'#define {k} "([^"]+)"', gh).group(1) for k in ("GP_CORE_ID", "GP_CORE_VERSION"))
    core_build = re.search(r'#define GP_CORE_BUILD "([^"]+)"', gh).group(1)   # the built core: the pin with its recorded patches (VENDORED.md)
    # every game system's core and its save-state version (core: the NES one, as before): {id: version}
    cores = {re.search(rf'#define {p}CORE_ID "([^"]+)"', gh).group(1): re.search(rf'#define {p}CORE_VERSION "([^"]+)"', gh).group(1) for p in ("GP_", "GP_SNES_")}
    zig = json.load(open(os.path.join(REPO, "tools", "console-simulator", "toolchain.lock.json"), encoding="utf-8"))["zig"]["version"]   # the pinned toolchain that built it
    h = hashlib.sha256(open(wasm, "rb").read()).hexdigest()
    return {"schema": "ccs-web-player/1", "engine_sha256": h, "core": core, "core_build": core_build, "cores": cores, "toolchain": f"zig {zig} wasm32-wasi"}

def write(pd: str, wasm: str) -> dict:
    """Write the player's files into pd (created if missing); returns engine.json's content."""
    os.makedirs(pd, exist_ok=True); shutil.copy2(wasm, os.path.join(pd, "ccs-player.wasm"))
    shutil.copy2(os.path.join(REPO, "tools", "rom-pipeline", "studio", "ccs-play-worklet.js"), pd)
    shutil.copy2(os.path.join(REPO, "tools", "player", "third_party", "sdl_gamecontrollerdb", "pad-db.json"), pd)   # known controllers (F17), the Windows player's table
    subprocess.run([sys.executable, os.path.join(REPO, "tools", "player", "bake_fonts.py"), os.path.join(REPO, "tools", "publish", "assets", "home"), os.path.join(pd, "fonts")], check=True, stdout=subprocess.DEVNULL)
    info = engine_info(wasm); json.dump(info, open(os.path.join(pd, "engine.json"), "w"))
    return info
