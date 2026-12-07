# The phone shells' bridge (Android and iPhone)

The Android and iPhone apps are thin shells around ONE copy of the game's web bundle (`build_game_web.py --mode android|ios`): the same page,
shared player (`ccs-play.js`, `ccs-player.wasm`), screens and saved-games model as every other host. The shell adds only what a page cannot
do safely itself, through one message port. The page side is `host/web/web-host.js`.

## What the shell does

- Serves the bundle from inside the app at one fixed origin (Android: `https://appassets.androidplatform.net/`; iPhone: `ccs-app://player/`),
  and starts the page at `index.html?shell=android` or `?shell=ios`. Nothing is fetched from a network: every request is answered from the
  app's own files or refused. The Android app asks for no permission at all (no network permission).
- Refuses every navigation away from that origin and opens no new windows. The CCS mark opens the in-app CCS page, as on every host.
- Gives the port only to the game's own page: the main document at that origin's `/index.html` (Android: `WebView.postWebMessage` with the
  origin as target, after that page finished loading; a reloaded page gets a new port and the old one answers nothing more. iPhone: a reply
  message handler that answers only the main frame of `ccs-app://player/index.html`). No other page or frame can reach it.
- Keeps the saves of the game it carries only: the storage key in `open` must be the one in the app's own packaged `game/manifest.json`.
- Lifecycle: when the app is sent away (another app, a call, the lock screen), the page is told first (`{"event":"away"}`): the page pauses
  the game and writes its cartridge save through the bridge. Only then does Android pause the web view (never its timers, so that save can
  finish); the iPhone shell asks iOS for a short background time for it. Coming back, the game waits for the person (Keep Playing). The
  system Back button (Android; on Android 13 and later through the back callback) posts `{"event":"close-requested"}`, which the page answers
  like a window's close button.

## Requests and answers

Each request is a JSON object `{"id": <number>, "op": <name>, ...}` with EXACTLY the fields its operation names below, each a string; `id` is a
whole number from 1 to 2^53 − 1. Anything else (missing or extra fields, a field of another type, a fraction or text as `id`, an unknown
operation, text that is not one JSON object) is refused before anything is read or changed, with `code` `"request"` (naming the request
when its `id` could be read, otherwise `id` 0, which no page request waits for). Bytes travel as base64 in its one canonical spelling
(padding included, no stray bits); its length is checked before it is decoded. A missing or broken payload is never taken as an empty one.
An explicitly empty payload (`"b64": ""`) is a valid empty file for `put`; an export is never empty.

Each answer is `{"id": <the same>, "ok": true, "value": ...}` or `{"id": ..., "ok": false, "why": "<plain words>", "code": "<code>"}`. The
page ignores anything that is not such an answer, and refuses a request the shell has not answered within 60 seconds (nothing is taken as
done); the two picker requests wait for the person instead.

| op | fields | value |
|---|---|---|
| `open` | `key` | null: the save folder `CCS/<key>/Local/data` in the app's private storage is ready. Only the packaged game's key |
| `list` | | `[{path, size}]` of every plain file below `data` (no file is read) |
| `limits` | | `{files: 4000, bytes: 268435456}` |
| `get` | `p` | base64 of the file, or null |
| `put` | `p`, `b64` | true: written completely to `<name>.writing`, flushed, then renamed over the file |
| `del` | `p` | true |
| `move` | `p`, `to` | true; refused when `to` exists |
| `export` | `b64` | the phone's document picker opens; the person chooses where the file goes: `{where: "the place you chose", name}`, or `code` `"cancelled"` when the picker is closed |
| `imports` | | the phone's document picker opens; the one file the person chooses is read once (at most an export's size) and held: `{where: "this phone", files: [{name, size}]}` (the page then says "Choose an exported file from this phone"); the picker closed: `{where: "this phone", files: []}` |
| `import-read` | `name` | base64 of the held file, once, by the name it was shown |
| `quit` | | the app's game screen ends (Android) or the page starts again at its splash (iPhone apps do not quit themselves) |

## The rules the shell applies again (as `save-store.js` does on Windows)

- A path is `/data/` plus 1 to 8 plain names (`^[A-Za-z0-9][A-Za-z0-9._-]*$`), none ending in a dot, none a reserved device name, none
  ending in `.writing`; at most 400 characters.
- Every folder on the way and the file itself must be real (no symbolic link); the store never follows one.
- At most 4000 files and 256 MiB in all, and 16 MiB a write; a write that would leave more is refused before anything is written. Requests
  are answered one at a time, in order, so the room counted for a write is the room it uses.
- Saved progress is exchanged only through the phone's own document picker (Android: the Storage Access Framework; iPhone: the system
  document picker): no storage permission, no other file listed or opened. A chosen file larger than an export can be is refused.

## Where this is checked

- Android, as Java: `android/run_checks.py` compiles the shell's plain-Java classes (`Json`, `Bridge`, `NativeStore`, `Exchange`, `Lifecycle`,
  the same files the app is built from) with a desktop JDK and runs `android/test/ShellChecks.java`: every malformed request, the storage
  rules and limits, the held import and the lifecycle order. This is Java on a PC, not Android's runtime or WebView.
- Android, the built app: `android/build_android.py` builds the APK and checks it with the build tools (no permission, package and Android
  versions, the assets byte for byte the bundle, the code, the signature).
- The page side: `tests/test_page_shell.mjs` runs the real page with a JavaScript stand-in of a shell (not a phone).
- iPhone: `ios/Bridge.swift`, `ios/NativeStore.swift` and `ios/GameViewController.swift` apply the same contract but are UNBUILT here (no
  Mac); see `ios/README.md`.
- No phone has run either app.
