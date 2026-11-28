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
| `host/electron/save-store.js` | one game's folders (`CCS\<key>\Local` and `Engine`) and the page's save store |
| `SAVES.md` | the saved-games model every host uses (`ccs-game-saves/2`, in `tools/rom-pipeline/studio/ccs-saves.js`) |
| `package/author_package.py` | `new` assigns a game's permanent IDs once; `build` turns a package source into a package |
| `package/SPEC.md`, `package/CCSGAME-RECORD.md` | the package format and the 64-byte record |
| `shared/ccs-info.json` | the CCS information page every package carries unless its source names its own |
| `host/electron/` | the Windows host (Electron): one window, the checked package served from memory, saves as files |
| `host/page/` | the fixed-game page around the shared player |
| `build_game_app.py` | assembles an app from Electron (unchanged), the shared player files and one package |
| `examples/` | package sources for the two Included Games, Thwaite and Concentration Room (their files stay in `site-data/included`) |
| `tests/test_package.js`, `tests/test_boundaries.js`, `tests/test_owned_roots.js`, `tests/test_saves_model.js` | the checker's, the folder boundaries' and the saved-games model's tests (`node --test`), on made-up data from `tests/fixtures.js` |
| `tests/test_capacity.js` | room in both save stores and the model over them (one case each at the real 4000-file bound) |
| `tests/test_saves_python_store.js`, `tests/py_store_bridge.py` | the saved-games model over Classic Cart Studio's own save store (`tools/companion/ccs_save_store.py`), through a test-only bridge (`CCS_PYTHON` names the Python to run) |
| `tests/test_author_package.py` | the authoring tool's tests (every destination checked before anything is written) |
| `tests/test_host_preload.js` | the Windows host's preload loads (against a stand-in electron module) and exposes exactly the page's bridge |
| `tests/test_saved_progress.js` | Saved Progress choices in the model and one writer per save folder (competing programs, a crashed holder, two games) |
| `tests/test_library_play.js` | Classic Cart Studio's data folder as a library root: a native lock held or abandoned, catching up a game's earlier files, settings in place |
| `tests/test_catchup.js` | catching up a game's earlier files: everything checked before anything is written, the journal, an interruption before or after each write |
| `tests/test_removal.js` | removing a kept save in Saved Progress: exactly that save and its own files, the save in use never removed from under the game, interruptions, the room it frees |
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

The player, the host and the page are GPL-3.0-or-later (`LICENSE`). Electron is MIT; Chromium and the components it carries are listed
in `LICENSES.chromium.html`, which stays beside the program in every app. Each game, its pictures and its texts keep their own licenses,
which travel in its package; the player's license does not relicense them.
