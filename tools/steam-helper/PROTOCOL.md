# Protocol `ccs-steam-helper/1`

The Steam edition of a Classic Cart Studio game app starts `ccs-steam-helper.exe` as a child process and speaks to it over the child's
standard input (host to helper) and standard output (helper to host). These are anonymous pipes that only the parent holds: there is no
named pipe, port or file another program could open. Standard error is not used.

Every message is one JSON object on one line, ended by `\n`. The helper reads a line of at most 4096 bytes; the host reads a line of at
most 8192 bytes. Anything that is not exactly a message below ends the session: the helper ends; the host stops that helper and starts a
new one.

## Starting

The host's first line, within 5 seconds of the start:

```
{"t":"hello","proto":1,"nonce":"<32 lowercase hex digits, new for every start>","app_id":<the package's Steam App ID>,"parent_pid":<the host's process ID>,"actions":["up","down","left","right","a","b","select","start","menu"]}
```

The helper accepts it only with exactly these six members, without spaces or escapes. It also checks that `parent_pid` is the process
that started it and that this process was created before it, so a reused process ID is not taken for its parent.

If the nonce is valid but anything else is wrong, the helper answers with `health` (below) and ends. Exit code 2 is a protocol fault and
3 is the wrong parent. Without a valid nonce it ends silently with code 2.

Every line the helper writes carries `"n"`, the hello's nonce, and `"q"`, a sequence number that starts at 0 and grows by 1 with each
line. The host accepts only its own session's nonce and the next number. A line from an earlier helper therefore never counts.

The helper's first line:

```
{"t":"hello","n":"…","q":0,"proto":1,"pid":<its process ID>,"backend":"steam"}
```

`pid` must be the child the host started. `backend` is `steam`, or `standin` for the test stand-in. A release host refuses `standin`; only a
test build (`app.json` `steam_standin: true`) accepts it.

## From the helper

| Line | Meaning |
|---|---|
| `{"t":"identity","state":"confirmed","steam_id":"<SteamID64>","owner_steam_id":"<SteamID64 or 0>","name":"…"}` | The account Steam is running this game for **now**: the current player (`ISteamUser::GetSteamID`), never the app owner. The owner (`ISteamApps::GetAppOwner`; Family Sharing can make it differ) is reported only so the host can tell the two apart. `name` is the display name: shown only, never used to choose saves. A SteamID64 must be an individual account in the public universe with an account number. |
| `{"t":"identity","state":"unavailable","why":"…"}` | No account is confirmed. `why` is one of: `starting`, `no-steam` (no Steam client), `not-from-steam` (the game was not started by Steam), `steam-version`, `wrong-app` (Steam runs another App ID), `steam-closed`, `no-account`, `init-failed`. |
| `{"t":"connectivity","logged_on":true}` | Whether Steam's servers are reachable (`BLoggedOn`). This is separate from identity: being offline is **not** losing the account. |
| `{"t":"steam_input","state":"…"}` | Whether Steam Input serves this game's actions: `starting` (the action set is being looked up), `ready` (the action set `ccs_play` and every action resolve), `unconfigured` (Steam has no configuration with these actions for this game) or `unavailable` (Steam Input could not start). Sent before the controllers it allows, and again when it changes. Only `ready` comes with controllers. A `controllers` line with any controller while the state is not `ready` ends the session. Otherwise the player reads controllers itself. |
| `{"t":"controllers","active":"<handle hex or 0>","list":[{"h":"<handle hex>","profile":"steam-deck","bind":{"a":["face-east"],"up":["dpad-up","lstick-up"],…}}]}` | The controllers Steam Input reports (at most 8): each one's picture profile (`steam-deck`, `xbox`, `playstation`, `switch-pro`, `generic`) and, for every action of the hello, the controls bound to it now (at most 4, in the player's own control names: `face-south`, `face-east`, `face-west`, `face-north`, `l1`–`l5`, `r1`–`r5`, `view`, `menu`, `guide`, `dpad`, `dpad-up` …, `lstick`, `lstick-up` …, `rstick` …, `ltrack`, `rtrack`, `touchpad`, `unknown`). A remap changes them. `active` is the controller with the latest new press; being connected alone never makes one active. Sent when anything in it changes. |
| `{"t":"input","h":"<handle hex>","bits":<n>}` | The actions held on that controller: bit *i* is the hello's action *i*. Sent when they change, and for every controller after each `controllers` line. |
| `{"t":"pong","k":<n>}` | The answer to the host's `ping`. |
| `{"t":"health","state":"error","why":"…"}` | Why the helper is ending (`protocol`, `app-id`, `not-parent`, `line`). |

No line carries a path, a file name or any save data.

## From the host

| Line | Meaning |
|---|---|
| `{"t":"ping","k":<n>}` | Every second. With no answer for 3 seconds, the host stops the helper. |
| `{"t":"bye"}` | The game is ending. The helper shuts Steam down and ends. |

## Ending

The helper ends at `bye`, when its input pipe closes, when its parent process ends, at a line it does not accept, or when the host stops
it. It never outlives the game. The host stops only this one helper, through its own process handle. It never ends Steam or any other
program.

When the helper stops unexpectedly, the host lets go of every control the helper reported as held and starts a new helper: after 0.5, 2
and 5 seconds. More than three stops within a minute and it gives up. Until a helper confirms the account again, the session is paused
(the account rules in `tools/game-app/host/electron/steam-link.js`).
