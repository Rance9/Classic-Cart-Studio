# What a phone or web build of a game carries, and under which terms

Every Android app, iPhone app and per-game web app of a game is the same web bundle (`build_game_web.py`) plus, for the phones, the thin
shell in this folder. Nothing in a bundle is fetched later; the list below is the whole content.

| Component | Where | Terms |
|---|---|---|
| The game player (`ccs-play.js`, `ccs-play-ui.js`, `ccs-saves.js`, `ccs-play.css`, `game-app.js`, `web-host.js`, the page) and its WebAssembly build (`ccs-player.wasm`, engine `engine.json`) | every bundle | GPL-3.0-or-later (the combined player), with the components below |
| FCEUmm (libretro-fceumm) and the two Mapper 30 patches, compiled into `ccs-player.wasm` | every bundle | GPL version 2 or (at your option) any later version; distributed in the combined player under GPL version 3 |
| emu2413 (inside FCEUmm) | `ccs-player.wasm` | MIT (Mitsutaka Okazaki), with the FCE Ultra/FCEUmm changes under GPL v2 or later |
| SDL_GameControllerDB (data only) | `pad-db.json` | zlib License |
| The player's menu fonts, baked into the player | `ccs-player.wasm`, `fonts/` | as listed in `THIRD_PARTY_NOTICES.md` (shipped in `licenses/`) |
| The CCS wordmark and app icons | `brand-wordmark.png`, `icon-*.png` | Rance9 LLC; see `THIRD_PARTY_NOTICES.md` |
| The Android shell (`shells/android/src`, Java) and iPhone shell (`shells/ios`, Swift) | phone apps | GPL-3.0-or-later (this project's own code) |
| The game: its ROM, art and other package files | `game/` | the game's own license and notices, from its package (`licenses` in the package); never relicensed by the player's terms |

Not shipped in a phone app: the phone's own web view (Android System WebView, Apple's WebKit) is part of the phone's system and keeps its
own terms there; the JDK and Android SDK tools only build the app (their terms cover the build, not the app's content). The Android shell
links nothing from AndroidX or any other library. Button-picture art: our own pictures are GPL-3.0-or-later with editable sources; the
current placeholder badges are not approved final art, and the controller-symbol rights review stays open.

## Source that goes with every phone or web release

The exact source of the player and core with the patches (`tools/player`, `tools/rom-pipeline/studio`), the page and hosts
(`tools/game-app/host`), the shells (`tools/game-app/shells`), the build scripts (`build_game_web.py`, `shells/android/build_android.py`) with
their tool versions, the editable sources of our GPL artwork, and the game package's own notices. The offline Licenses & Source page inside
every bundle shows the licenses and where the source is; it works without a network, by touch on a phone and by controller.

## Open

- iPhone App Store: OPEN. The player is GPL-3.0-or-later and contains FCEUmm (GPL v2 or later, copyright of its many authors). Distribution
  through Apple's App Store adds Apple's terms of use to each copy; whether that is compatible with the GPL for this package has not been
  resolved, and the permission of FCEUmm's copyright holders cannot be assumed or invented. No App Store submission or distribution happens
  before this is resolved (with counsel if needed). The presence of other emulators in the store does not settle it.
- Google Play: the same GPL obligations (complete corresponding source with every distributed build, no additional restrictions) apply;
  Play's terms are not known to conflict, but nothing is uploaded until the publisher decides to and does it.
