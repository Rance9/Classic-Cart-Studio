# Building a fixed-game app from source

How to rebuild a fixed-game app (Windows, web, Android) from this repository's source, and how to check that the result is what was
built. Every input is pinned and checked before use; nothing here downloads anything by itself.

## Inputs (each obtained separately, checked by its published checksum)

| Input | Version | Where it comes from | Checked by |
|---|---|---|---|
| Python | 3.13.17 | python.org | `tools/publish/check_build_env.py` |
| The game player (`ccs-player.wasm`) | built from `tools/player` (FCEUmm is vendored in `tools/player/third_party/fceumm`) | this repository | `tools/publish/build_web_player.py` (the zig toolchain from `toolchain.lock.json`: version, URL and SHA-256) |
| Electron (Windows apps) | 45.5.0, `electron-v45.5.0-win32-x64.zip` | the Electron project's GitHub release | SHA-256 `20155c8b8aa5b1f575f3757bdf21490e0bac2f19a65a26ce9ba99bcf9f2c69bd` (its release's `SHASUMS256.txt`) |
| JDK (Android apps) | 21.0.13.1+2 | an OpenJDK build of that version | its publisher's checksum |
| Android SDK Build-Tools / Platform | 37.0 / 37.2 | Google's Android SDK repository | the repository's published checksum |
| A game package | `package/SPEC.md` | `package/author_package.py build` from a package source (examples in `examples/`) | the package checker, at build time and at every start |

The Windows Steam edition also needs the Steam helper (`tools/steam-helper`), built with the Steamworks SDK. The SDK is obtained by
the game's publisher through Valve's partner site and is not part of this repository. Without it, only the helper's test stand-in
builds; an app made with the stand-in is for tests only and never ships.

The iPhone shell (`shells/ios`) is Swift source for Xcode on a Mac; it is not built here.

## Steps

From the repository root, with the inputs above in folders of your choice:

```
python tools/publish/build_web_player.py build/web-player
python tools/game-app/package/author_package.py build tools/game-app/examples/thwaite/package-source.json build/pk/thwaite --root .
python tools/game-app/build_game_app.py --electron <electron folder> --wasm build/web-player/ccs-player.wasm --package build/pk/thwaite --out build/apps/thwaite-windows
python tools/game-app/build_game_web.py --package build/pk/thwaite --wasm build/web-player/ccs-player.wasm --out build/apps/thwaite-web --mode web
python tools/game-app/shells/android/build_android.py --package build/pk/thwaite --wasm build/web-player/ccs-player.wasm --out build/apps/thwaite-android --jdk <jdk> --build-tools <build-tools> --platform <platform>
```

A package source names which builds it allows (`distribution.modes`: `local`, `steam`, `web`, `android`, `ios`) and, for phones, the
app's identifier (`platforms`). The examples allow the Windows app only; a package for other builds lists them.

## What each build records

- `build_game_app.py` writes `build-info.json` in the app's folder: `player_files_sha256` (every host and player file; equal for every
  game built from the same source), `engine_sha256` (the player program), `runtime_exe_sha256` (Electron's program under the app's
  name) and `package_sha256`. The app's `licenses/` folder holds the player's license and
  the notices of what it carries; Electron's own `LICENSE` and `LICENSES.chromium.html` stay beside its program.
- `build_game_web.py` writes `<out>.build-info.json` with the build's digest and every file's SHA-256; the bundle's game files are
  exactly the bytes the package checker verified.
- `build_android.py` writes `apk-check.json`: the app's permissions (none), its Android versions, its signature, and that every file
  under `assets/www` is byte for byte the web bundle. A test build is signed with a key made for that build only; a store release is
  signed with the publisher's own key.

## Checking a rebuild

The player program (`ccs-player.wasm`) built from the same commit with the pinned toolchain has the same SHA-256. Compare it, then
`player_files_sha256` and `package_sha256`, with the values a release lists. Timestamps inside archives (the Android app) and
signatures differ between builds; the files they hold do not.

## Source

The complete source of the player, the hosts, the phone shells, the Steam helper and these tools is this repository at the release's
commit (`git archive <commit>`), including the vendored emulator core and its license. Each game's own license and source are named in
its package (`licenses`, `notices`) and shown on the app's Licenses & Source screen, which works without a network connection.
