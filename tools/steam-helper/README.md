# CCS Steam helper

A small separate program that ships in the Steam edition of a Classic Cart Studio game app (`resources\steam` beside the game) and is
the only part of Classic Cart Studio that talks to Steam. The game player, its emulation core, the ROM, the browser and page scripts and
the Windows host contain no Steamworks code and load none. The host starts the helper with the game, without a window, and ends it with
the game. The helper tells the host:

- **who is playing:** the account Steam runs this game for now, never the app owner. The host opens a save folder only for that account,
  and only after Steam confirms it.
- **whether Steam's servers are reachable.** Being offline is not losing the account.
- **the controllers Steam Input sees:** their type, the controls each action is bound to now (remaps included) and the actions held. The
  player's own button pictures are drawn from these; no Steam glyph artwork is used.

It reads, writes, moves and names no save file and gives the host no path. Saves stay ordinary files the game writes itself; Steam Cloud
copies them through Auto-Cloud.

The protocol is in [PROTOCOL.md](PROTOCOL.md).

## What is here

| Path | What it is |
|---|---|
| `src/helper.c` | the protocol, the checks on the parent and the lifecycle (MIT) |
| `src/backend.h` | what the helper asks of Steam, behind one small interface |
| `src/backend_steam.cpp` | the Steamworks backend, through the SDK's flat (C) interface. Built only with the Steamworks SDK, which is not in this repository |
| `src/backend_standin.c` | a **test stand-in**: plays back a script (`CCS_STEAM_STANDIN`) so the protocol and the host can be tested without Steam. It is not Steam and proves nothing about Steam's own behavior. It is built as `ccs-steam-helper-standin.exe`, says `standin` in its hello, and is accepted only by a test build. It never ships |
| `build.sh` | builds either one with the project's pinned zig (inside WSL on Windows) |

## Building

```
bash tools/steam-helper/build.sh <out> standin
STEAMWORKS_SDK=<the SDK's sdk folder> bash tools/steam-helper/build.sh <out> steam
```

The real helper needs the **Steamworks SDK**, version 1.59 or later (for `SteamAPI_InitFlat`). Each builder obtains it from Valve,
through a Steamworks partner account and under Valve's terms. No part of the SDK is in this repository or in its source archives. The
build compiles `backend_steam.cpp` against the SDK's `public/steam` headers and links `redistributable_bin/win64/steam_api64.lib`.

The result, `ccs-steam-helper.exe`, needs the SDK's `steam_api64.dll` beside it. `build_game_app.py --mode steam --steam-helper
<folder>` takes both from that folder (see Steam Input below for what else a Steam build carries).

## What Steamworks must be set to for a game (applied in the game's Steamworks account)

`build-info.json` of a Steam-edition build lists these under `steam.partner_settings`:

- **Auto-Cloud:** root `WinAppDataLocal`, subdirectory `CCS/<storage key>/Steam/{64BitSteamID}`, pattern `*`, recursive. No other rule:
  never the Guest or Local areas, a parent folder or every account's folders.
- **Steam Input:** the game's actions are one action set, `ccs_play`, with the digital actions `up`, `down`, `left`, `right`, `a`, `b`,
  `select`, `start` and `menu` (`tools/game-app/steam_input.py`). Valve documents two different files, and the build keeps them apart.
  - **Authoring:** the build writes the In-Game Actions file (`"In Game Actions"`) as `<app>-steam-partner/game_actions_<App ID>.vdf`,
    beside the app and never in it. With it in Steam's `controller_config` folder, Steam Input layout dev mode makes a configuration for
    each controller type, and each one is exported.
  - **Shipping:** with a list of those exported configurations (`build_game_app.py --steam-input-configs`), the build writes the Action
    Manifest (`"Action Manifest"`, with `configurations`) as `resources/steam/ccs-action-manifest.vdf`, with the configurations beside it.
    The game's Steam Input setting is then "Custom Configuration (Bundled with game)" with that path, and Steam loads the manifest by
    itself. The helper hands Steam no file.
  - **Without configurations:** no manifest is shipped and none is made up; no other game's configuration is used. The helper reports
    Steam Input as not configured for this game, and the player reads controllers itself.
  - **Reported states:** the helper reports Steam Input as `ready` only when the action set and every action resolve. Until then it is
    `starting`, then `unconfigured` (or `unavailable`). It reports controllers, and the bindings actually in effect, only while ready.

## License

MIT (`LICENSE`). The game player it ships beside is GPL-3.0-or-later. Each one is a separate program with its own license. Whether this
arrangement satisfies every obligation is a question for the release review, not something this file settles. The Steamworks SDK and its
redistributable `steam_api64.dll` are Valve's and keep Valve's terms.
