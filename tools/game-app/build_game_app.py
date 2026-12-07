"""Assemble a fixed-game Windows app (the outside-Steam edition; the Steam edition follows the same layout) from three separate inputs:
the generic player host (this folder and the shared player files), a bundled browser runtime (Electron, used unchanged) and ONE game
package. Nothing game-specific is compiled: two games' apps carry byte-identical player and host files and differ only in resources/game
(and the program file's name). Copyright (C) 2026 Rance9, GPL-3.0-or-later.

  python build_game_app.py --electron <Electron folder> --wasm <ccs-player.wasm> --package <package folder> --out <new folder>
                           [--mode local|steam] [--steam-helper <folder>] [--steam-input-configs <list.json>] [--steam-standin]
                           [--devtools] [--keep-locales] [--measurement]
  --mode steam    the Steam edition: also resources/steam (the Steam helper, a separate MIT program, from --steam-helper: the folder
                  holding ccs-steam-helper.exe built with the Steamworks SDK and the SDK's steam_api64.dll) and the Steam screens' text.
                  The package must be made for Steam (its App ID and Auto-Cloud rule). Beside the app, <out>-steam-partner holds the
                  Steam Input authoring file (In-Game Actions, game_actions_<App ID>.vdf; steam_input.py); build-info.json lists the
                  Steamworks settings the game needs
  --steam-input-configs  a list of Steam Input configurations exported for this game (steam_input.py): with it, resources/steam
                  also holds the Action Manifest (ccs-action-manifest.vdf) and those files; without it, no manifest is shipped and the
                  game's Steam Input is reported as not configured
  --steam-standin a TEST build of the Steam edition with the scripted stand-in (ccs-steam-helper-standin.exe) instead of the helper: it
                  is not Steam and proves nothing about Steam; app.json and build-info.json say so, and it is never a release
  --measurement   a measurement build: the page may record its frame, sound and input timing (ccs-play.js CCSPLAY.measure). Never a
                  release: build-info.json says so, and the release host never turns it on

Layout of the result:
  <exe_name>.exe, Electron's own files     the browser runtime, unchanged (its LICENSE and LICENSES.chromium.html stay beside it)
  resources/app/                            the host (main.js, preload.js, the package checker) and page/ (the shared player)
  resources/app/app.json                    the edition (mode) and the player's identity
  resources/game/                           the game package, checked again in full every time the app starts
  resources/steam/                          the Steam edition only: the helper, steam_api64.dll and, when configurations were supplied,
                                            ccs-action-manifest.vdf with input/ (the exported configurations)
  licenses/                                 the player's license and notices"""
from __future__ import annotations
import argparse, hashlib, json, os, shutil, sys

HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(REPO, "tools", "publish")); import player_bundle   # noqa: E402
sys.path.insert(0, HERE); import steam_input   # noqa: E402

def sha_file(p: str) -> str:
    h = hashlib.sha256()
    with open(p, "rb") as f:
        for b in iter(lambda: f.read(1 << 20), b""): h.update(b)
    return h.hexdigest()

def tree_digest(root: str) -> tuple[str, dict]:
    """SHA-256 over every file's relative path and SHA-256 (sorted): the identity of a folder's content."""
    files = {}
    for d, _, fs in os.walk(root):
        for f in fs:
            p = os.path.join(d, f); files[os.path.relpath(p, root).replace("\\", "/")] = sha_file(p)
    h = hashlib.sha256()
    for k in sorted(files): h.update(k.encode() + b"\0" + bytes.fromhex(files[k]))
    return h.hexdigest(), files

def build(a) -> dict:
    out = os.path.abspath(a.out)
    if os.path.exists(out): raise SystemExit(f"{out} exists: an app is built into a new folder")
    with open(os.path.join(a.package, "package.json"), encoding="utf-8") as f: m = json.load(f)
    if a.mode not in m["distribution"]["modes"]: raise SystemExit(f"the package is not made for the {a.mode} edition")
    if a.mode == "steam":
        if not m.get("steam"): raise SystemExit("a Steam edition needs the package's Steam section")
        helper = os.path.join(a.steam_helper or "", "ccs-steam-helper-standin.exe" if a.steam_standin else "ccs-steam-helper.exe")
        if not a.steam_helper or not os.path.isfile(helper): raise SystemExit(f"no Steam helper at {helper}")
        if not a.steam_standin and not os.path.isfile(os.path.join(a.steam_helper, "steam_api64.dll")): raise SystemExit("the Steam helper needs steam_api64.dll beside it")
        partner = out + "-steam-partner"   # the files for the game's Steamworks settings, beside the app and never part of it
        if os.path.exists(partner): raise SystemExit(f"{partner} exists: the Steam settings files are written into a new folder")
        try: configs = steam_input.check_configs(a.steam_input_configs) if a.steam_input_configs else None
        except steam_input.ConfigError as e: raise SystemExit(f"Steam Input configurations: {e}")
    elif a.steam_helper or a.steam_standin or a.steam_input_configs: raise SystemExit("--steam-helper, --steam-standin and --steam-input-configs are for --mode steam only")
    exe = m["platforms"]["windows"]["exe_name"] + ".exe"
    # 1. the browser runtime, unchanged; only its sample app and (unless asked) the interface languages other than US English are left out
    def skip(d, names):
        rel = os.path.relpath(d, a.electron).replace("\\", "/"); out_ = set()
        if rel == "resources": out_ |= {n for n in names if n == "default_app.asar"}
        if rel == "locales" and not a.keep_locales: out_ |= {n for n in names if n != "en-US.pak"}
        return out_
    shutil.copytree(a.electron, out, ignore=skip)
    os.replace(os.path.join(out, "electron.exe"), os.path.join(out, exe))
    # 2. the host and the shared player
    app = os.path.join(out, "resources", "app"); page = os.path.join(app, "page"); os.makedirs(page)
    for f in ("main.js", "preload.js", "save-store.js", "steam-link.js"): shutil.copy2(os.path.join(HERE, "host", "electron", f), app)
    os.makedirs(os.path.join(app, "package")); [shutil.copy2(os.path.join(HERE, "package", f), os.path.join(app, "package")) for f in ("ccs-game-package.js", "node-io.js", "fs-boundary.js")]
    for f in ("game.html", "game-app.js", "game-app.css"): shutil.copy2(os.path.join(HERE, "host", "page", f), page)
    studio = os.path.join(REPO, "tools", "rom-pipeline", "studio")
    for f in ("ccs-play.js", "ccs-play-ui.js", "ccs-play.css", "ccs-saves.js"): shutil.copy2(os.path.join(studio, f), page)   # the shared player, its screens and saved-games model, unchanged
    os.makedirs(os.path.join(page, "licenses"))   # what Licenses & Source shows of the player itself (the package brings the game's own)
    shutil.copy2(os.path.join(REPO, "LICENSE"), os.path.join(page, "licenses", "player-GPL-3.0.txt")); shutil.copy2(os.path.join(REPO, "THIRD_PARTY_NOTICES.md"), os.path.join(page, "licenses", "THIRD_PARTY_NOTICES.md"))
    shutil.copy2(os.path.join(REPO, "tools", "publish", "assets", "brand-wordmark.png"), page)   # the approved wordmark
    if a.mode == "steam": shutil.copy2(os.path.join(HERE, "shared", "steam-text.json"), page)     # the Steam screens' text (the outside-Steam edition has none)
    engine = player_bundle.write(page, a.wasm)                                                    # the same bundle the website's play/ holds
    version = open(os.path.join(REPO, "VERSION"), encoding="utf-8").read().strip()
    json.dump({"name": "ccs-game-app", "version": version, "main": "main.js", "private": True}, open(os.path.join(app, "package.json"), "w"), indent=1)
    conf = {"schema": "ccs-game-app/1", "mode": a.mode, "devtools": bool(a.devtools), "measurement": bool(a.measurement), "player": engine}
    if a.steam_standin: conf["steam_standin"] = True   # a test build: the host accepts the stand-in only when this says so
    json.dump(conf, open(os.path.join(app, "app.json"), "w"), indent=1)
    # 3. the game package, as it is (checked again in full at every start)
    shutil.copytree(a.package, os.path.join(out, "resources", "game"))
    steam = None
    if a.mode == "steam":   # the helper (unchanged), the SDK's redistributable beside it (not for the stand-in) and the Steam Input actions
        sd = os.path.join(out, "resources", "steam"); os.makedirs(sd)
        names = ["ccs-steam-helper-standin.exe"] if a.steam_standin else ["ccs-steam-helper.exe", "steam_api64.dll"]
        for n in names: shutil.copy2(os.path.join(a.steam_helper, n), sd)
        # Steam Input: the authoring file beside the app (never in it); an Action Manifest in it only from configurations exported for this game
        si = steam_input.write(sd, partner, m["steam"]["app_id"], configs)
        # the game's Steamworks settings, exactly as this build needs them, beside the app for whoever sets them (nothing here sets them)
        cloud = m["steam"]["auto_cloud"]
        with open(os.path.join(partner, "steamworks-settings.json"), "w", encoding="utf-8", newline="\n") as f:
            json.dump({"schema": "ccs-steamworks-settings/1", "app_id": m["steam"]["app_id"], "applied": False,
                "auto_cloud": {"rules": [cloud], "only_rule": True, "dynamic_cloud_sync": False,
                    "note": ("The game's Steam Cloud setting: this one Auto-Cloud rule and no other. It carries one Steam account's own saves "
                             f"(%LOCALAPPDATA%\\CCS\\{m['game']['storage_key']}\\Steam\\<that account's SteamID64>, every file below it). The Guest "
                             "folder, the Local folder (the outside-Steam edition), the Engine folder, the Locks folder (this machine's save-folder locks) and every other "
                             "account's folder stay "
                             "outside it, and no rule may name the game's folder above them. A local copy passing verification is not a Steam "
                             "Cloud backup. The effective paths on Windows and in Proton are checked on the real client.")},
                "steam_input": si}, f, indent=1)
        shipped = sorted(os.path.relpath(os.path.join(d, f), sd).replace("\\", "/") for d, _, fs in os.walk(sd) for f in fs)
        steam = {"app_id": m["steam"]["app_id"], "standin": bool(a.steam_standin), "files": {n: sha_file(os.path.join(sd, *n.split("/"))) for n in shipped},
                 # what Steamworks must be set to for this game (the package describes it; only the game's Steamworks account can apply it)
                 "partner_settings": {"auto_cloud": m["steam"]["auto_cloud"], "steam_input": si}}
    # 4. the player's license and the notices of what it carries
    lic = os.path.join(out, "licenses"); os.makedirs(lic)
    shutil.copy2(os.path.join(REPO, "LICENSE"), os.path.join(lic, "classic-cart-studio-player-GPL-3.0.txt"))
    shutil.copy2(os.path.join(REPO, "THIRD_PARTY_NOTICES.md"), os.path.join(lic, "THIRD_PARTY_NOTICES.md"))
    # identities: the host+player (resources/app without app.json, which names the edition) must be the same for every game
    host_digest, host_files = tree_digest(app); host_files.pop("app.json", None)
    h = hashlib.sha256()
    for k in sorted(host_files): h.update(k.encode() + b"\0" + bytes.fromhex(host_files[k]))
    info = {"schema": "ccs-game-app-build/1", "version": version, "mode": a.mode, "measurement_build": bool(a.measurement), "exe": exe, "game_id": m["game"]["id"], "storage_key": m["game"]["storage_key"],
            "player_files_sha256": h.hexdigest(), "engine_sha256": engine["engine_sha256"], "runtime_exe_sha256": sha_file(os.path.join(out, exe)),
            "package_sha256": tree_digest(os.path.join(out, "resources", "game"))[0], "app_bytes": sum(os.path.getsize(os.path.join(d, f)) for d, _, fs in os.walk(out) for f in fs)}
    if steam: info["steam"] = steam
    json.dump(info, open(os.path.join(out, "build-info.json"), "w"), indent=1)
    print(json.dumps(info, indent=1)); return info

def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--electron", required=True); ap.add_argument("--wasm", required=True); ap.add_argument("--package", required=True); ap.add_argument("--out", required=True)
    ap.add_argument("--mode", default="local", choices=["local", "steam"]); ap.add_argument("--steam-helper"); ap.add_argument("--steam-standin", action="store_true"); ap.add_argument("--steam-input-configs"); ap.add_argument("--devtools", action="store_true"); ap.add_argument("--keep-locales", action="store_true")
    ap.add_argument("--measurement", action="store_true")
    build(ap.parse_args(argv)); return 0

if __name__ == "__main__":
    sys.exit(main())
