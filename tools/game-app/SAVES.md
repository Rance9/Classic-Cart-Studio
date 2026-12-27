# Saved games, schema `ccs-game-saves/2`

One model of saved games for every place the game player runs, implemented once in
`tools/rom-pipeline/studio/ccs-saves.js`. Each host supplies only a store of plain files under `/data/` with its own folder rules: the
fixed-game apps on Windows and Steam (`host/electron/save-store.js`), Classic Cart Studio for Windows (`tools/companion/ccs_save_store.py`,
its own data folder, which honors `CCS_STUDIO_DATA`), and later the phone shells and the website's browser storage. A store offers `list`
(names and sizes only; it reads no save), `limits` (the most it holds), `get` and `apply` (put, delete, move). The game player itself (`tools/player`) is unchanged: for
each play session the model presents exactly the per-build files the player has always written and turns its writes into the records below.

The game player on a console and Classic Cart Studio's website keep plain files instead: one current cartridge save per game
(`cart.sav`) and the slots, with no generations or history. The website loading `ccs-saves.js` does not by itself make its browser
storage a library of this kind. Sync Saves (Classic Cart Studio for Windows) brings a console's cartridge save in as a generation of its
own and sends back only the bytes of a save in use, as a plain file; a Full Studio Backup and a Game Saves export carry the saves in use,
and only an export of a game's Saved Progress carries its earlier generations.

## Layout of a store root

| Path | What it is |
|---|---|
| `ccs-root.json` | the root record (`ccs-save-root/1`): `kind` `game` (one fixed game: its permanent game ID, region and storage key) or `library` (Classic Cart Studio), and the `edition` (`local`, a Steam account as `steam:<SteamID64>`, Guest, `ccs`). A Steam account's root is bound to that account: another account's folder is refused, never read. |
| `games/<game key>/identity.json` | binds the game's folder to its identity (`ccs-save-identity/1`). The game key is the package's permanent game ID, or `c-<content SHA-256>` for a game file known only by its exact content. |
| `games/<game key>/cart/<save family>/gNNNNNN.json` | a cartridge-save generation's record (`ccs-cart-generation/2`): its generation ID, layout, the build that started it, its committed version with that version's SHA-256 and length, the version before it, where it came from, and any progress kept beside it |
| `games/<game key>/cart/<save family>/gNNNNNN.vNNNNNN.sav` | a version of that generation's cartridge save; `gNNNNNN.hNNNNNN.sav` is progress an import kept beside it |
| `games/<game key>/cart/<save family>/active.json` | which generation the family plays from (`ccs-cart-active/1`) |
| `games/<game key>/cart/<save family>/start.json` | the synced start (`ccs-cart-start/1`, a library root only): a console save that Sync Saves made the one in use, not started from yet (below). This computer's own note: never exported, imported or copied |
| `games/<game key>/builds/<content SHA-256>/slotN.json` | one save slot of one exact ROM build (`ccs-state-slot/1`): its state generations, each with its own identity (the build, core, core version and platform its header names, its size and check, and where it came from), and which one is active. `continue` is the earlier players' automatic continuation, kept the same way. |
| `games/<game key>/builds/<content SHA-256>/slotN.sNNNNNN.ccsstate` | a state generation, exactly as the game player wrote it |
| `games/<game key>/builds/<content SHA-256>/` (other files) | that build's slot names, last-used note and title note, and cartridge saves the player set aside |
| `prefs/` | the player's settings: controllers, keys, picture, per-game settings |
| `journal/` | adoption journals and transfer receipts |

## Rules

- **Identity first.** Every step checks the root record, then the game's own record, before any save is read. A root or game bound to
  another game, region or storage key is refused, never read, shared or adopted. A record that cannot be read is refused; it is never
  replaced as though it were missing. A root holding new-style saves without its record is refused, unless those files are exactly the
  planned copies of an interrupted adoption of this same root (below). Different regional releases are different games: they never share
  progress, even with equal titles or save sizes.
- **Generations, not overwrites.** A build writes into its own generation. Playing a revision from another build's progress starts a new
  generation from those bytes; the earlier one stays exactly as it was. Compatibility comes only from the package's declared cartridge save
  layouts (`save_family.cart_layout`, `reads_cart_layouts`); otherwise the person chooses ("Use your existing progress?"), and either answer
  keeps the existing progress.
- **Committed versions.** Each write of a generation is a new version file; it counts only once the generation's record names it with its
  SHA-256 and length. An interruption at any point leaves the earlier committed version or the new one, never a save that disagrees with its
  record. The record keeps the version before the current one; a generation's older versions are removed after a later commit, by their own
  names only. Nothing else in the folder is ever removed, except a save the person removes in Saved Progress (below).
- **States belong to their exact build.** A save state stays with the build its own header names and is never shown to another build.
  Saving to a slot adds a state generation; earlier ones stay, reachable, in the export and in transfers. Emptying a slot keeps its states.
  A state being stored or transferred does not make it loadable: the game player decides that for its exact build, core version and
  platform. A state whose header names another build, or that is not a Classic Cart Studio state, is refused.
- **Earlier saves are adopted, never moved.** A root that still holds earlier (version 1) files is adopted only after the earlier folders'
  names show they are this game's (anything else refuses the whole adoption before any of them is read) and the files' own identities agree
  (a save state's header must name the build its folder names). The journal plans every copy and record, with their checksums, before
  anything is copied; each copy is read back; the root record comes last. The earlier files stay byte-identical. An interrupted adoption is
  resumed exactly as its journal planned; if the earlier files changed since, its own copies are removed (each checked against the plan
  first) and it starts over.
- **Imports and transfers never replace active progress.** A version 2 bundle (`ccs-game-saves.json` plus members) or an earlier Game Saves
  file (`ccs-game-saves/1`) is checked completely before anything is written (names, sizes, SHA-256, the game and region, every family's
  pointer, the states' builds). Every save family of a game travels with its generations, versions, generation IDs and active choice; a
  family or slot with no active progress takes the file's choice, one with active progress keeps its own. A generation already here with the
  same bytes is a duplicate; with other bytes, the incoming progress is kept beside it, not made active. Two generations with the same bytes
  stay two generations. A state already in its slot is not stored again. Every import and transfer writes a receipt; a retry after an
  interruption completes it and the earlier receipt says so; a transfer between editions also records it at its source, which keeps
  everything.
- **Room.** A store holds at most 4000 files and 256 MiB. Listing refuses more, and the store refuses any write that would leave more (a
  replaced file counts at its new size), so no write can make a store unreadable. Before any write, the model checks that a step fits.
  A step that adds history (a save state, a cartridge-save generation, progress kept beside one, an import, an adoption) must fit
  completely, with room to spare: 1/250 of the files (at least 4) and 1/16 of the bytes. That spare room keeps the game's own saves,
  notes and settings, and the recovery of an interrupted write, possible after history has filled the store. A step that does not fit
  is refused before anything is written ("This game's save folder has no room for this, so it was not saved. Your earlier progress is
  kept."), and everything earlier stays loadable and exportable. The only things ever removed to make room are a step's own leftovers:
  versions an earlier commit already replaced, and copies an interrupted write left that no record names. Committed history and other
  files are never removed to make room, and no history is pruned by itself: only the person removes a save (below). An export does not
  free room; it copies.
- **One writer per root.** A host holds its save root exclusively before anything in it is read and until it ends (the Windows game apps:
  one lock file per save area in the game's `Locks` folder, outside every save folder, so a Steam account's Auto-Cloud folder holds no
  lock: `Local.lock`, `Guest.lock`, `Steam-<SteamID64>.lock`; Classic Cart Studio: `saves-writer.lock` in its data folder). Windows lets go of the hold when the program
  ends, also after a crash, so a crashed run never blocks the next one; a second program on the same root is refused while the first runs.
  Whether a root is in use is the hold itself, never a file's age or contents. The stores' size bookkeeping relies on it. In Classic
  Cart Studio every change of the data folder's saved games takes the same hold for its whole run, from what it reads first to its last
  write, its undo and its Try Again: a game in any player, a Full Studio Backup restore, a Game Saves import and a change of the player's
  settings. Whichever holds it first goes ahead; the other is refused at once, with nothing read or changed. Data folders are
  independent of each other.
- **A library root (Classic Cart Studio's data folder).** Every way of playing a game in the app uses it, through this one model: the
  shared player's own window (`ClassicCartStudio.exe --play`, which the app's Play on PC opens with the game's file) and the Preview's HOME,
  whose native player (kept for the HOME's own presentation) holds no saves of its own: before a game starts, the page opens its saves with
  this model and gives the player exactly the files it presents (the approved question when one is needed); every write the player makes
  is sent to the page, stored by the model and confirmed, or refused and put back. Games are known by their content. The player's settings files
  (`player-*.json`, `game-settings/`) stay where the app keeps and edits them; they are read and written in place, never copied, so every
  way of playing a game there uses the same ones. When a game is opened, its earlier per-build files are caught up: a game whose earlier
  files were never copied gets them, in use; earlier files whose bytes are not among its kept saves (progress the app's other player made
  since) are added beside the saves in use, a cartridge save as a generation that is not active and a state as a generation of its slot
  that is not active. Nothing kept is replaced, and the earlier files never change. Everything is checked before anything is written:
  every earlier file's name, the lock, every file read and within its size, every state's header naming this build, every note's build,
  the game's own record and room for the whole copy. The copy is then planned exactly in `journal/catchup-<id>.json` (each file and record
  with its checksum, and what each record replaces) and written in order: the game's record, the saves, their records, a new pointer last.
  An interrupted copy is finished the next time the game opens when the earlier files are still the ones it planned; otherwise only its
  own outputs are undone (each checked against the plan) and it is planned again. A refusal before writing says that nothing changed; a
  copy stopped after writing says that some saves were copied and that it is finished the next time.
- **An earlier native player's lock.** An earlier saves folder may hold that player's `session.lock`. A store that can tell decides: held
  by a program, that game's saves may be changing, so nothing is copied and the step stops with a plain reason; abandoned, the store holds
  the lock itself until it ends (no native player can open that game meanwhile) and the lock is skipped. The lock file is never copied,
  changed or removed. A store that cannot tell never takes a lock as abandoned.
- **Choosing a kept save (Saved Progress).** Another generation of the build's own save family can become the cartridge save in use; a
  copy kept beside a generation becomes a new generation of its own when chosen; an earlier state of a slot can be put back in the slot.
  The choice is a record naming the save in use: nothing kept is deleted, overwritten or converted, and the chosen copy must still match
  its record. The cartridge save is read when a game starts, so the page closes the game (its own save written as at any exit) and starts
  it again from the chosen save. A state of another build is shown as kept, never offered to this build.
- **Removing a kept save (Saved Progress).** Only the person removes a save, one at a time, after a question that names it and says it
  cannot be undone (its focus starts on Back): a cartridge-save generation (its record, every version and every copy kept beside it), one
  copy kept beside a generation, or one state of a slot (`removeCart`, `removeHeld`, `removeState`). Exactly that save goes, with the
  files only it owns; every other save, game and family stays as it is. The save in use is never removed from under the game: the
  cartridge save in use is refused, with what to do instead (choose another save with Play From This Save first), and a slot's state in
  use goes only when the person chooses Remove and Empty Slot, which leaves the slot empty. The record changes first (from then on the
  save is no longer kept), then its files are deleted; an interruption leaves only files that no record names, which are never read and
  which the next removal of anything of the game deletes (in every one of its families and builds), with everything kept still readable
  and exportable. A removal needs no room; the room it frees is there for the next save. It takes the same one-writer hold as every
  change, and a host refuses it while a save of the game is still being stored.
- **Another version's saves.** Saved progress of other versions of the same game also takes room: their cartridge saves (another save
  family) and their slot states (another build) are listed under Other versions of this game, by their own records, and can be removed
  the same way; they are never loaded, converted or offered to play from. A removal names its target explicitly (`removeCart` and
  `removeHeld` with `family`, `removeState` with `build`), and the model checks it against the selected entry's own record: generation and
  state IDs repeat across families and builds, so an ID alone never selects a save. The running version's cartridge save in use is never
  removed; the one another version uses goes only when the person chooses exactly that (that version then starts without one), and a
  slot's state in use only with that slot emptied. Both hosts use one removal path (`screenRemovals`).
- **Synced saves (Sync Saves, a library root).** A cartridge save read from a console comes in as a generation of its own: source
  `console` when it becomes the save in use (`consoleAdd`), `console-kept` when the console's save is copied here before a send replaces
  it on the console (`consoleKeep`, never made the save in use). Both open the game as a game open does (the library bound, earlier saves
  adopted and caught up, the native lock judged) and write only that game's records. `consoleAdd` refuses when the save in use is no
  longer the one the caller compared against; the same bytes as the save in use change nothing; a console save already kept with the same
  bytes is used again rather than kept twice. The save that was in use stays kept. A synced save's bytes are never changed: the first
  write with other bytes starts a new generation (`continued`, naming the generation it continued from) and that one is in use from then
  on; a write of the same bytes (every launch from it) writes nothing. Without room for that new generation the write is refused and the
  synced save stays as it came. The same holds when the person makes a synced save the one in use again with Play From This Save. A
  synced save's source holds only its kind: nothing kept, exported or imported names a console, a computer, a path or a sync. No
  exported source carries a local reference either (the path an earlier save was copied from, a journal or a receipt). `cartState`
  reads the records only (the save in use, every generation with its kind, and the synced start while it is pending).
- **The synced start.** `consoleAdd` also writes `start.json`: the generation, its SHA-256 and length, and the build's slots with the
  state each held then. It is pending only while that generation is the save in use with those bytes, and goes as soon as it is not. For
  the game player the session presents `cart-sync.json` in the build's folder (`ccs-player-sync/1`, mode `store`): `pending`, `before`
  (the slots that still hold the state they held then) and `guard` (`room` or `full` while the save given to the game is a synced one:
  full means its first different write would find no room for the new generation). It is there only when pending or guarded, and is
  never a file of the store. The player's record that the game was started from it, or that a slot was loaded (`consumed`), removes the
  synced start; nothing else is accepted at that name. An import never makes a synced save or a synced start: an imported generation's
  source is an import's, with the bundle's source inside it in that same portable form.
- **Preferences of a root.** `prefs/button-pictures.json` keeps the Button Pictures choice for everyone using the root (`prefGet`,
  `prefSet`), after the root's record is checked; only known preference names are kept.

## Guest, and moving its progress into a Steam account (the Steam edition)

- **Three areas, never mixed.** A Steam account's root (`%LOCALAPPDATA%\CCS\<game>\Steam\<SteamID64>`, edition `steam:<SteamID64>`),
  the Guest root (`...\<game>\Guest`, edition `guest`: one per Windows user, shared by everyone using it) and the outside-Steam edition's
  Local root are separate folders, each bound to its game and edition by its own record. The host opens exactly one of them for play, once,
  when the page asks: the account Steam confirms at the start, or, when none is confirmed and the person chose Guest after its warning,
  Guest. A confirmed account never falls back to Guest or Local; Steam recognizing an account during Guest play changes no folder. During
  account play the host can also open Guest beside it, only to move its progress (a Windows user who never played as Guest has no Guest
  folder, and none is made just to look).
- **What moves** (`moveScan`, `movePlan`): every cartridge-save generation with its kept copies, every slot state with its history, the
  set-aside cartridge saves, and a build's notes with its states; everything eligible together, nothing converted. What cannot move stays
  in Guest unchanged with its reason code (`region`, `family`, `state`, `format`, `integrity`, `read`): another game's or region's saves, a
  record that does not validate, a state whose header names another build, a file this player never writes, bytes that do not match their
  record, a file that cannot be read.
- **Offers** (`offerState`, `offerSet`): Guest's own record (`journal/guest-offers.json`) per account. A declined set (its digest) is not
  offered again to that account until Guest holds new progress; a move accepted during Guest play is queued and checked again (the final
  check) after the next normal start from Steam. The menu command is always there. Progress an earlier move already copied and verified
  (not deleted yet), or that an unfinished move into another account holds, is not offered or moved again.
- **Conflicts.** Where the account and Guest both have active progress in the same save family or slot with other bytes, both are kept in
  the account; the account's stays active unless the person chooses Guest's. Dates never decide. What decides is what each side PLAYS FROM:
  Guest's bytes kept beside the account's generation in history (an earlier import) are not the account's active progress, so the choice
  is still offered. Guest bytes for a generation the account already has (same generation ID) are kept beside it; chosen, they become a
  generation of their own.
- **Generation identity.** A cartridge-save generation keeps its permanent generation ID through a move. Another generation with equal
  bytes is not the same generation: both stay, each under its own ID. A copy is recognized (on a retry) only under the source's own ID
  with its verified bytes and kept copies.
- **The move** (`moveRun`), each step recorded first in a move journal in Guest (`journal/move-<id>.json`, never in an account's folder):
  copy (history only, nothing made active), verify (every account copy read back with the moved checksum), finish (the active choices;
  Button Pictures; the account's receipt `journal/receipt-<id>.json`), delete (each moved Guest entry, only when its account copy reads back
  and the Guest entry is still exactly what was moved: newer Guest progress under the same name is kept, and offered as new). No recovery
  archive. An interruption anywhere is finished from the journal: copies are found again by identity and checksum (never imported twice).
  The confirmed account is checked before EVERY storage operation of the move, in Guest and in the account (copies, verification,
  pointers, Button Pictures, the receipt, deletions, cleanup, the journal and the offers record): after a loss or change, the operation
  already running finishes and nothing more is read, written or deleted; the move is never reported done, and it finishes only with that
  same account. An error carries the move's journal ID, so a retry recognizes a move that had finished after all.
- **The person's choice is bound to what the account had.** The plan keeps a snapshot of what the account played from when the person
  chose: a cartridge save's pointer, generation ID, version and bytes; a slot's state and bytes; the Button Pictures choice. A resumed move
  carries out the choice only where that is still exactly so. Anything the account saved or chose since stays in use (the moved copy stays
  in history; Guest's Button Pictures choice then stays in Guest). An unchanged retry, or one after the change already landed, finishes once. A journal written before
  the snapshot existed records only a name, which never authorizes replacing what the account plays from: the account's current choice
  stays and the moved copy stays in history (a choice that had already landed is recognized).
- **Button Pictures.** Guest's choice moves when the account has none; when both have one and they differ, the person chooses; equal ones
  are recorded as moved. A moved choice is deleted from Guest (Guest then uses Automatic); a kept account choice leaves Guest's in place.
- **Steam Cloud.** The only Auto-Cloud rule is the account's own folder (`WinAppDataLocal`, `CCS/<game>/Steam/{64BitSteamID}`, `*`,
  recursive); the build writes it, with the Steam Input route, to `<app>-steam-partner/steamworks-settings.json` for whoever sets the game's
  Steamworks settings. Guest, Local, the Engine folder, the Locks folder, move journals and every other account's folder are outside it. A local copy passing
  verification is not a Steam Cloud backup.
- **Saving during Guest play** is the player's ordinary saving into the Guest folder, with the player's own screens when the folder refuses
  a write: a slot save says "Slot N Was Not Saved" (the earlier save in that slot unchanged) with Try Again while the game stays open; a
  cartridge save refused after it was handed to the folder pauses the game once with "The Cartridge Save Was Not Written" (what it saved
  stays in the game's memory) and Try Again, which is said written only once the folder confirms it. Steam's own `steam_autocloud.vdf`
  (written into an account's folder by the Steam client) is not a save and is left as it is.
