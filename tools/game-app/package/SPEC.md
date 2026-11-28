# Fixed-game package, schema `ccs-game-package/1`

A fixed-game package is one game as separate data: the game file, its pictures and texts, and the facts that identify it. The same
generic player and host read it at startup; nothing about a game is compiled into them. The checker is `ccs-game-package.js`, the
one file every host uses (Windows and Steam through Node, the phone shells and the web page in their browser engines).

A package is a folder holding `package.json` and the files it lists. Nothing in a package is run.

## package.json

| Field | Meaning |
|---|---|
| `schema` | `"ccs-game-package/1"` |
| `package.revision` | whole number from 1: the revision of this package's own data |
| `game.id` | **permanent game identity**: a lowercase UUID assigned once, when the game is first packaged; never regenerated |
| `game.region` | the regional release: `na`, `eu`, `jp`, `au` or `world` (one release for every region). Each regional release is its own game identity |
| `game.tv_system` | `ntsc`, `pal` or `dendy` (recorded; the player's picture and sound settings are not changed by it) |
| `game.title`, `game.version` | what is shown: the display name and the game's version. Neither is identity |
| `game.storage_key` | **immutable** folder name for this game's saves: lowercase letters, digits and dashes (for example `%LOCALAPPDATA%\CCS\<storage_key>\Local`) |
| `save_family.id` | the save family (a lowercase UUID, never the game ID). Revisions of one regional game may share it; different regions never do |
| `save_family.cart_layout` | the version of the game's own battery-save format (0: the game keeps no battery save) |
| `save_family.reads_cart_layouts` | earlier layouts this build is known to read; a save of any other layout needs the player's own "Use your existing progress?" choice |
| `rom` | `path`, `sha256` and `length` of the exact game file; `content_sha256` (after the iNES header and trainer: the identity Classic Cart Studio uses for saves); `ccsgame`: `"present"` or `"absent"` (see CCSGAME-RECORD.md) |
| `files` | every file in the package, each with `path`, `sha256`, `length` and `kind`: `rom` (.nes, exactly one), `image` (.png), `icon` (.ico, .png), `font` (.ttf, .otf, .woff2, .ccsf), `text` (.txt), `data` (.json) |
| `presentation.splash` | `lines` of text and an optional `image` |
| `presentation.about` | sections of `heading` and plain `text` |
| `presentation.ccs_info` | the CCS information page: a `ccs-info-page/1` JSON file of headings and plain text |
| `licenses` | each license text (`path` to a .txt file), its `title` and what it `covers` |
| `notices` | copyright and source notices: `covers`, `text` and an optional https `source` |
| `distribution.modes` | where builds of this package may run: `local` (Windows outside Steam), `steam`, `android`, `ios`, `web` |
| `steam` | only for `steam`: `app_id` and `auto_cloud`, which must be exactly `{root: "WinAppDataLocal", subdirectory: "CCS/<storage_key>/Steam/{64BitSteamID}", pattern: "*", recursive: true}`. The package describes the rule; the game's Steamworks settings must be set to it separately |
| `platforms` | `windows.exe_name` (and optional `windows.icon`, an .ico), `android.application_id`, `ios.bundle_id` |

## What the checker refuses (before the game file is used and before any save is read or written)

- Any field it does not know, anywhere (never silently ignored); another schema version.
- A path that is not a plain relative path inside the package: `..`, `.`, an absolute path, a drive letter, a backslash, an empty segment,
  a name ending in a dot, a Windows device name (CON, NUL, COM1 ...), more than 6 levels, two paths differing only in case.
- A file of a kind or type it does not accept (programs, scripts, pages and anything else not in the list above).
- A file on disk the package does not list, a listed file that is missing, a folder holding nothing listed, any link, junction or
  special file (never followed).
- A file whose length or SHA-256 differs from its listing; a game file whose content digest differs.
- A game file without an iNES header, shorter than its header says, or using the NES 2.0 exponent size form.
- A CCSGAME record that is damaged, of another version, duplicated, missing when declared, present when not declared, or that disagrees
  with the package's game ID, save family, region, TV system or cartridge save layout.
- Sizes beyond the limits in `LIMITS` (package description 256 KiB, 256 files, 16 MiB per file, 8 MiB of game data, 128 MiB in all).
- An information page that is not `ccs-info-page/1` headings and plain text. Text is always shown as text, never as markup.

## Identity rules

- `game.id` and `save_family.id` are assigned once (`author_package.py new`) and kept in the game's package source; a build never
  assigns or changes them (`author_package.py build`).
- A display name, file name, Steam App ID or checksum is never a permanent identity. A new ROM digest for the same regional game keeps
  its game ID and save family; it does not silently become another game.
- A game file opened in Classic Cart Studio without any package keeps Classic Cart Studio's exact-content identity
  (`content_sha256`) until an explicit, evidence-based association is made.
