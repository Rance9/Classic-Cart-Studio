# Fixed-game apps

A fixed-game app plays exactly one game, using Classic Cart Studio's own game player: the same `ccs-play.js` and `ccs-player.wasm` the
website plays with (the emulator, session, menus, controls and saves are the ones in `tools/player`). Nothing about a game is compiled
into the player or the host; each game is a separate package of data (`package/SPEC.md`) checked in full at every start.

## What is here

| Path | What it is |
|---|---|
| `package/ccs-game-package.js` | the one package checker and CCSGAME record reader, used by every host |
| `package/node-io.js` | the package folder for Node hosts: the root and everything below it must be real folders and plain files |
| `package/fs-boundary.js` | folder boundaries: a trusted anchor taken as it resolves, then no link or junction below it |
| `host/electron/save-store.js` | one game's folders (`CCS\<key>\Local` or `Steam\<SteamID64>`, and `Engine`) and the page's save store |
| `host/electron/steam-link.js` | the Steam edition: the helper process (`tools/steam-helper`, protocol `ccs-steam-helper/1`), every line it sends checked, the account rules, and save operations that wait while the account is paused |
| `steam_input.py` | the Steam edition's Steam Input files: the In-Game Actions authoring file (beside the app), and the Action Manifest only from configurations exported for the game, read only from below the list's own folder (nothing there may redirect) and copied from the bytes checked |
| `build_game_web.py` | one game's web bundle from its checked package: the same page, shared player and saved-games model with `host/web/web-host.js`. The bundle's game files are exactly the bytes the package checker checked (read once through its anchored chain, strict: no hard links), never reopened from the package folder; `--mode web` adds the PWA's manifest and a service worker that keeps exactly this build in one cache per game and build (`ccs-game/<storage key>/<build>`; each file checked against the build's SHA-256 as it is kept; only this game's own older builds are removed, never another game's, even one whose key starts the same way); `--mode android`/`ios` is the folder the phone shells carry |
| `host/web/web-host.js` | the page's host in a browser (IndexedDB per game, every change decided inside the transaction that makes it, so the store's limits hold even for requests at once; one writer per game through Web Locks, and no start where a browser lacks them; export as a download, import from a chosen file) and in the phone shells (their one message port: storage, Back, the app sent away; a request not answered in time is refused) |
| `shells/BRIDGE.md`, `shells/android/`, `shells/ios/`, `shells/LICENSES-PHONES.md` | the thin Android (Java, no Gradle or AndroidX; `build_android.py` builds and checks the app; `run_checks.py` runs the shell's plain-Java checks with a desktop JDK) and iPhone (Swift, unbuilt here) shells around the same bundle, their strict request contract, document-picker save exchange and lifecycle, and what a phone or web build carries and under which terms |
| `tests/test_steam_input.py` | both files read back (structure, actions, configurations and their paths), the configuration list's checks, its folder boundary (junctions, links, hard links, escaping names, a replacement during or after the check), nothing made up without configurations |
| `shared/steam-text.json` | the Steam edition's own screen text (`approved` marks the approved wording; the rest are drafts) |
| `SAVES.md` | the saved-games model every host uses (`ccs-game-saves/2`, in `tools/rom-pipeline/studio/ccs-saves.js`) |
| `package/author_package.py` | `new` assigns a game's permanent IDs once; `build` turns a package source into a package |
| `package/SPEC.md`, `package/CCSGAME-RECORD.md` | the package format and the 64-byte record |
| `shared/ccs-info.json` | the CCS information page every package carries unless its source names its own |
| `host/electron/` | the Windows host (Electron): one window, the checked package served from memory, saves as files |
| `host/page/` | the fixed-game page around the shared player |
| `build_game_app.py` | assembles an app from Electron (unchanged), the shared player files and one package |
| `BUILD.md` | rebuilding an app from source: the pinned inputs, the steps and how to check the result |
| `examples/` | package sources for the two Included Games, Thwaite and Concentration Room (their files stay in `site-data/included`) |
| `tests/test_package.js`, `tests/test_boundaries.js`, `tests/test_owned_roots.js`, `tests/test_saves_model.js` | the checker's, the folder boundaries' and the saved-games model's tests (`node --test`), on made-up data from `tests/fixtures.js` |
| `tests/test_capacity.js` | room in both save stores and the model over them (one case each at the real 4000-file bound) |
| `tests/test_saves_python_store.js`, `tests/py_store_bridge.py` | the saved-games model over Classic Cart Studio's own save store (`tools/companion/ccs_save_store.py`), through a test-only bridge (`CCS_PYTHON` names the Python to run) |
| `tests/test_author_package.py` | the authoring tool's tests (every destination checked before anything is written) |
| `tests/test_host_preload.js` | the Windows host's preload loads (against a stand-in electron module) and exposes exactly the page's bridge |
| `tests/test_saved_progress.js` | Saved Progress choices in the model and one writer per save folder (competing programs, a crashed holder, two games) |
| `tests/test_library_play.js` | Classic Cart Studio's data folder as a library root: a native lock held or abandoned, catching up a game's earlier files, settings in place |
| `tests/test_catchup.js` | catching up a game's earlier files: everything checked before anything is written, the journal, an interruption before or after each write |
| `tests/test_removal.js`, `tests/test_removal_versions.js` | removing a kept save in Saved Progress: exactly that save and its own files, of this version or (by its own family or build) of another version of the game, the save in use never removed from under the game, interruptions, the room it frees |
| `tests/test_steam_link.js` | the helper's lines, the account rules, waiting save operations and the Steam folders; with `CCS_STEAM_STANDIN_EXE`, the real process through the test stand-in: crashes, malformed lines, a hang, a missing helper, a wrong App ID, remaps, nothing left running |
| `tests/test_steam_boundaries.js` | no Steamworks in the player, core, page or host sources (and, with `CCS_STEAM_SCAN_DIR`, in a built app outside `resources\steam`); no file calls in the helper but its own pipes |
| `tests/test_guest_move.js` | moving Guest progress into a Steam account through the real Windows store (`node --test`): two games, two accounts, Guest and Local in separate folders; offers once per new set per account; everything eligible moving together; conflicts (both kept, the account's active unless Guest is chosen); Button Pictures; what stays in Guest and why; a failure at every write of a move, before or after it lands, then a retry (no double import, nothing deleted before verification); newer Guest progress never deleted; the account lost after any storage operation of a move (nothing more reaches either store; the same account finishes it); equal bytes under different generation IDs kept apart; Guest bytes held in the account's history still offered as a conflict; a resumed move never overriding what the account saved or chose since (older journals with name-only preconditions included); the Auto-Cloud rule's reach and the files it would carry after real play and a move (no lock; Steam's own `steam_autocloud.vdf` tolerated) |
| `tests/test_page_guest.mjs` | the Steam edition's Guest in headless Microsoft Edge with a stand-in host whose Guest and account folders survive a restart: the account message with PLAY AS GUEST and its warning, Guest's save failure, the session label, the menu command, the offer at the next pause, Finish After Starting from Steam, then the next start as that account (conflict, Button Pictures question, final check, the move), the account changing during a move and Try Again, an offer during account play and CANCEL MOVE there, the account message's CLOSE GAME, a wrong App ID (no Guest, no folder), a Guest scan that fails (never shown as empty), and an ordinary Guest save refused while playing: a slot save and, with a made-up battery test ROM, the cartridge save (the player's own keep-open Try Again), a cartridge conflict with Guest's bytes held in the account's history, and a stopped move resumed after newer account play |
| `tests/test_page_steam.mjs` | the Steam edition's page in headless Microsoft Edge with a stand-in host: Steam's controllers from the first screen (the host's state then its numbered changes, a held button, a remap during startup, the helper stopping, Steam Input not set up), the account message, the account's own save area, Steam Input as the only controllers, remaps, the paused account during actual play (frames stop, and go on when the same account is back; an open menu or screen stays open; repeated losses; the account back during the close question; a loss while the game is still starting) and closing then |
| `tests/test_page_web.mjs` | a game's web bundle in headless Microsoft Edge with its service worker: one cache per game and build, offline start (every connection refused), one writer across windows, saves after a reload, the game paused when hidden and resumed only by Keep Playing, export as a download, phone-size portrait and landscape with multitouch, diagonals, A+B, held SELECT and nothing held after a rotation, the cartridge save written when hidden, and a new build replacing the old one only once no page of it is open |
| `tests/test_page_shell.mjs` | the page side of the phone shells' bridge with a JavaScript stand-in of a shell (not a phone): no port means no start; the shell's store opened first and used; a refused write and Try Again; the shell's "away" (the cartridge save written through the shell) and Back events; answers that are not well formed ignored; an unanswered request refused in time; export and import through the stand-in's picker, chosen or closed |
| `tests/test_page_webkit.py` | the same web bundle in WebKit (Playwright's WebKit build for Windows: the Safari engine, not Safari or an iPhone): start, service worker, offline, an update beside other games' caches, one writer, the store's limits (`tests/web_store_cases.js`), no start without Web Locks, phone-size layouts with the controls off the picture, the pause and cartridge save when hidden; what this engine cannot do here is reported as not run |
| `tests/web_store_cases.js` | the browser store's limits under pressure, run inside a game page through its real host (two writes at once at the file limit, the byte limit, a failed or aborted write, a move and a delete at the limit); used by the Edge and WebKit runs |
| `tests/test_service_worker.js` | the generated service worker against a stand-in CacheStorage: only this game's older builds removed (keys that start the same way, other names and the website's kept), an install with one wrong or missing file installs nothing, only this build's files answered |
| `tests/test_build_game_web.py`, `tests/test_package_read.js` | the builder ships only checked bytes: a file replaced after the check is never shipped, hard links and a linked package folder are refused, a parent reached through a junction is accepted; the reader takes its bytes from the file it checked (a swap before the open, a file that grows, a folder replaced on the way: refused) |
| `tests/test_screens.mjs` | the shared screens in headless Microsoft Edge: only the top screen takes input, one action per press, questions, Saved Progress (removal too), Button Pictures, by controller, keyboard and pointer |
| `tests/test_page_input.mjs` | the page with the shared player and its screens in headless Microsoft Edge (or, with `--attach`, a running built app): input reaching the game at once, the SELECT + START hold, button prompts, every shared screen by controller, keyboard and touch |
| `build_play_page.py`, `host/page/play-file.*` | the page Classic Cart Studio for Windows shows for `ClassicCartStudio.exe --play FILE` (the same shared player and screens) |
| `measure/collect_timing.mjs`, `measure/analyze_timing.py` | timing of a measurement build (`build_game_app.py --measurement`): emulation, submission and Chromium's presentation trace, sound queue, software input timing, against the frozen budgets |
| `tests/test_timing_analysis.py` | the timing analysis over made-up recordings: 60, 120 and 144 refreshes per second, uneven intervals, stalls, reordering, pauses, warm-up, sound underruns |

## How one player serves every game

`build_game_app.py` copies the same host and player files into every app; only `resources/game` (the package) and the program's file
name differ. Each build writes `build-info.json` with `player_files_sha256`, the digest of every host and player file: two games built
from the same source show the same value. The player files come from `tools/publish/player_bundle.py`, the same function that writes
the website's `play/` folder, so the website and the apps carry identical player files.

## A Windows app at runtime

- The package is checked before any window opens. A package that fails is refused with its plain reason; no game starts and no save
  folder is made.
- The page and everything it loads come from inside the app (`ccs-app://`). Every other request is refused; the app needs no network.
- No library, file picker or address bar: the app has no way to open another game.
- Saves are ordinary files in `%LOCALAPPDATA%\CCS\<storage key>\Local` (the outside-Steam edition), each written by replacement so a file
  is always its old or its new version. The browser engine's own state is kept apart in `...\<storage key>\Engine`.
- Folder boundaries: the installed app's folder and Windows' per-user app data folder are taken as they resolve. Below them, the package,
  the player's own files, the game's folders and every save folder must be real folders and plain files: a link, a junction or a
  hard-linked save is refused, and the refusal reads and changes nothing where it leads. Each check is made just before its use; a folder
  replaced by a link in between is not detected.
- The Steam edition (`build_game_app.py --mode steam`) adds the Steam helper (`tools/steam-helper`), which starts with the game, has no
  window and ends with it. No save folder is opened until Steam confirms the account playing now (never the app owner). Then only
  `%LOCALAPPDATA%\CCS\<storage key>\Steam\<SteamID64>` is opened, never `Local` or another account's. Being offline keeps the account.
  If Steam stops confirming it (another account, none, the helper stopped), the game pauses. Its save operations wait in memory, and
  only that same account confirmed again lets them go on. Steam Input's controllers are then the only controllers, so a press never
  arrives twice, and the pictures follow their remaps. Without a confirmed account, the approved account message is shown and nothing
  is read or written.
- The window's close button asks the game first, as the player's own Exit does.
- One program writes a game's save folder at a time: it is held exclusively before anything in it is read (`holdWriter`).
- Saved Progress exports go to one fixed folder, `Documents\Classic Cart Studio\Saved Progress\<storage key>`, and imports are chosen from
  the files there: the page never names a path, and no text is typed.
- The player's own screens (`tools/rom-pipeline/studio/ccs-play-ui.js`, shared with every page that runs the player): the CCS information
  page (from the Game Menu or the CCS mark over the game, which pauses it), Button Pictures, Saved Progress and Licenses & Source. Each works
  with a controller, the keyboard or touch, and its button prompts are pictures of the controls actually bound.

## Building

```
python tools/game-app/package/author_package.py build tools/game-app/examples/thwaite/package-source.json <package folder> --root .
bash tools/player/scripts/build_player.sh <out> web          # ccs-player.wasm, with the pinned zig (inside WSL on Windows)
python tools/game-app/build_game_app.py --electron <Electron 45.5.0 win32-x64 folder> --wasm <out>/ccs-player.wasm --package <package folder> --out <app folder>
```

The Electron runtime is the project's official `electron-v45.5.0-win32-x64.zip`
(SHA-256 `20155c8b8aa5b1f575f3757bdf21490e0bac2f19a65a26ce9ba99bcf9f2c69bd`), used unchanged apart from leaving out its sample app and
the interface languages other than US English.

## Licenses

The player, the host and the page are GPL-3.0-or-later (`LICENSE`). The Steam helper is a separate program under the MIT license
(`tools/steam-helper/LICENSE`). The Steamworks SDK it is built with, and the redistributable `steam_api64.dll` that ships beside it, are
Valve's, under Valve's terms; neither is in this repository. Electron is MIT; Chromium and the components it carries are listed
in `LICENSES.chromium.html`, which stays beside the program in every app. Each game, its pictures and its texts keep their own licenses,
which travel in its package; the player's license does not relicense them.
