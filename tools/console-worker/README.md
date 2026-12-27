# Classic Cart Studio console transport worker

Copyright (C) 2026 Rance9. GPL-3.0-or-later. Parts are derived from Hakchi2 CE 3.9.3 (GPL-3.0). See `NOTICE` and `SOURCE.md`.

`ccs-console-worker.exe` is the separate program Classic Cart Studio uses to talk to an NES Classic or a Super NES Classic that runs hakchi: the clovershell
USB shell and the SSH shell from Hakchi2 CE, and the operations K3 needs (identification, with the model its software names by board and region and where its data storage is mounted, free space, stat/list/hash/read (whole small files, or any file in bounded pieces), a guarded
write with readback, folders, rename, owned-file removal, the version pointer (optionally only from the state it expects), `sync` (the console's
storage flushed; it has nothing to do with Sync Saves), hakchi's own module install/uninstall, and the cartridge saves of Classic Cart Studio's game
player (`save-state` reads them; `save-write` sends one save the person reviewed and confirmed, below)). It speaks the
worker protocol (version 1, newline-delimited JSON on stdin/stdout) to the Classic Cart Studio backend, which starts it as a child process.

**The physical tiers are decided in code (Gate G1), and both are open in this version.** `Gate.PhysicalInspectEnabled` and
`Gate.PhysicalWriteEnabled` are compile-time constants (`true`); `connect` asks the first before any USB enumeration, device handle, socket
or discovery, and connects only through clovershell or SSH (any other transport is refused before anything is looked for). Each command
that changes the console asks the second again, and needs the backup admission the backend obtained for exactly that console, operation
and subject (`admit`). An admission for Sync Saves on its own (`save-sync`) covers `save-write` only for exactly the saves it names, and the
request that begins its operation; it never covers a package, a module, a file, a setting, pausing or starting the menu, or a restart. An
installation's admission that also names saves covers those saves the same way. Each `save-write` must name the file the review saw there (or
that there was none) and the new bytes the review named, and a save folder is sent to at most once in a session. There is no option, setting,
environment variable or second executable that changes the constants; changing them is a reviewed code change.

| Project | What it is |
|---|---|
| `CcsWorker` | The library: `Gate`, `Shell/` (clovershell and SSH shells, the real USB pipe and SSH session that only `RealTransports` may build), `Ops/` (console paths, the operations, the module archive, the game player's cartridge saves), `Protocol/WorkerServer`. |
| `ccs-console-worker` | The process: `ccs-console-worker [--package FOLDER]`. FOLDER is the console package the backend staged; `put` and `module-install` read their `source` files only inside it. A save `save-write` sends comes in the request itself (at most 600,000 bytes), never from a file. |
| `Renci.SshNet` | SSH.NET compiled in place from the pinned Hakchi2 CE 3.9.3 submodule (no copy, no change). |
| `CcsWorker.Tests` | Offline tests: gate, protocol, clovershell framing on a simulated device, the SSH adapter on a fake session and SSH.NET's own command code on an in-process server end (no network), the operations on scripted shells, and fidelity runs on the console's own BusyBox under qemu-arm. |

## Build

Needs Windows, the .NET SDK named in `global.json` (with the .NET Framework 4.8 reference assemblies), NuGet (LibUsbDotNet 2.2.29, checked
by its SHA-256) and the pinned Hakchi2 CE 3.9.3 source tree with its submodules (`SOURCE.md`). There is no default location for either:

    powershell -File tools\console-worker\get-hakchi-source.ps1 -Dest <new folder>
    powershell -File tools\console-worker\build-worker.ps1 -HakchiSource <that folder> -Out <new folder>

`get-hakchi-source.ps1` clones tag v3.9.3 with its eight submodules and checks every commit and, byte for byte, every upstream file the
worker compiles, links or derives from (`hakchi-inputs.sha256`). `build-worker.ps1` builds the worker and its tests, runs the offline
tests, builds the worker again in a second folder and requires the same bytes, then writes the release folder: the five program files,
`NOTICE`, `SOURCE.md`, `licenses\`, `BUILD-INFO.json` (every shipped file with its size and SHA-256, the upstream commits, the toolchain)
and `console-worker-source.zip` (the corresponding source). The Classic Cart Studio release build requires that folder
(`CCS_CONSOLE_WORKER_DIR`; `tools\companion\companion.spec` refuses to build without it or with any file that differs from its
`BUILD-INFO.json`). For development, `dotnet build ... -c Release -p:HakchiSource=<tree>` builds into the repository's ignored
`build\console-worker\` (property `CcsBuildRoot`).

Release builds carry no debug information, so the same source gives the same bytes in any build folder.

## Tests

`CcsWorker.Tests` prints one line per test and `RESULT passed/total`; exit 0 only when every test ran and passed (2 when some were
skipped: a skip is never a pass). `--only gate,protocol,clovershell,ssh,ops,fidelity` runs some categories.

The fidelity tests need WSL (Ubuntu) with the project's qemu-arm (`~/.cache/ccs-sim/toolchain`) and the extracted console files on
the development machine (stock root filesystem; hakchi's initramfs; `fidelity/setup.sh`; never distributed). They run each operation's real shell text with the console's stock BusyBox
1.24.1, and hakchi's own `pack_install`/`pack_uninstall` (from the pinned `hakchi.hmod`) with hakchi's BusyBox 1.29 and rsync, inside a
disposable WSL folder that is removed afterwards. QEMU is not a console: this shows what the console's tools do with the text, not the
console's storage, timing or USB/network transport.

`CcsWorker.Tests --serve-busybox [--package DIR]` (test only) serves the protocol with such a disposable folder already attached, for the
backend's own integration tests. Its `connect` goes to a test opener that refuses every transport, whatever the gate says.

## What the console's tools taught the design

The console's stock BusyBox 1.24.1 `mv` has no `-T`, and `mv a b` moves `a` into `b` when `b` resolves to a folder (a link to a folder
included). So no operation renames onto an existing path, the version in use is named by a small regular file (`pointer`, replaced by
`mv -f` after checking in the same command that it is a regular file), and every write checks that each folder on the way from
`/var/lib/ccs` (or `/tmp/ccs`) is a real folder, not a link. A write never replaces anything: `set -C` and an existence check refuse a
file, a link or a dangling link at the target. Removal is by expected SHA-256 only and never follows a link.

There is one exception, for one kind of file. `save-write` replaces a cartridge save of Classic Cart Studio's game player,
`/var/lib/ccs/data/saves/KEY/cart.sav` (KEY the game's content SHA-256), with a save the person reviewed and confirmed; it never takes a path
from a request. In one command, under the request lock below, it checks that `/var/lib/ccs`, its data folder and its saves folder are real
folders and the save folder is one or is not there yet (it is then the only folder made); that no game player, Nintendo emulator or other
program holds the screen and the console shows its usual menu, or the menu the same operation paused; and that the file there is exactly the
one the review saw (its SHA-256, size, file number, access and owner), or that nothing is there. The new bytes go into a staging file beside
it, made only where nothing is (`set -C`), counted and hashed, given the old file's owner and access, and flushed. The old file is checked
again and replaced in one `mv -f` of a regular file onto a regular file on the same storage; where nothing was, `ln` makes the name, and it
refuses one that exists. The save is never truncated or removed first. Then the storage is flushed again, the page cache dropped, and the file
read back and compared by SHA-256 and size. A refusal before the rename leaves the save as it was. It removes only staging files of its own,
named on this computer before they were sent. `put`, `rename` and every other write keep the rules above.

The stock BusyBox 1.24.1 has no `flock`, but the console's system has its own (`/usr/bin/flock`, util-linux), and hakchi's BusyBox 1.29
(the RAM images' shell) has one built in. A request that pauses or starts the menu, writes the menu's settings or sends a cartridge save opens a file in the
console's memory and takes the kernel's exclusive lock on that opening, which it never gives up or closes. The kernel grants the lock to
one opening at a time, in one step, and keeps it while any process still has the opening: a step the request started is covered after
the request's own shell has ended, and the lock is free when the last such process is gone. Whether an earlier request has ended is
never decided from a list of processes, a wait or this computer's record. Where the lock cannot be established (no lock program, or one
that fails or keeps nothing out), the request does nothing.
