# Classic Cart Studio

**Free, open-source tools for the NES Classic and the SNES Classic.** Classic Cart Studio collects, organizes and plays your own NES and Super NES games, in your web browser, in the installable website app or in Classic Cart Studio for Windows, with the open-source FCEUmm (NES) and Beetle Supafaust (Super NES) emulators built in, and prepares collections for a Nintendo NES Classic Edition or Super NES Classic Edition.

**CCS Console Workbench**, part of the same project, is a Windows program for the consoles themselves: backing up, restoring, repairing and composing an NES Classic or SNES Classic, and browsing, checking and repairing those backups on a PC. Classic Cart Studio for Windows includes it, and it is also available on its own as a single file that runs without installation. Its source is in [`tools/console-backup`](tools/console-backup).

**Downloads:** Classic Cart Studio for Windows and CCS Console Workbench are both at [ClassicCartStudio.com/app/](https://ClassicCartStudio.com/app/), with their checksums. The website is [ClassicCartStudio.com](https://ClassicCartStudio.com).

**License summary**

- Classic Cart Studio's own code, CCS Console Workbench included, is licensed under the GNU General Public License version 3 or later ([LICENSE](LICENSE)). Code adapted from other projects keeps its own license; [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) lists each one.
- The names Classic Cart Studio, CCS Console Workbench and Rance9, and the Rance9 logo, are not licensed for use by other projects.
- The HOME theme illustrations, the console startup pictures and the HOME theme music, made for this project and already excluded from the GPL in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md), remain the property of Rance9 LLC; all rights reserved. The characters, icons and walkway drawn in code are covered by the GPL, and Luis Zuno's scene backgrounds keep their own licenses (Magic Cliffs CC BY 3.0, the other four CC0).
- Game covers, screenshots and identification data remain the property of their respective owners; their public availability does not grant permission to use them.

> **Current development preview:** signed by Rance9 LLC. CCS Console Workbench and Classic Cart Studio work with a real NES Classic Mini or SNES Classic Mini: a backup or check-up only reads the console, and every task that changes a console backs it up as its rules require and shows exactly what will change before you confirm. The standalone Workbench is a separate preview. Pinned upstream binaries remain bundled with unresolved source/redistribution questions disclosed in [SOURCE-AUDIT.md](tools/console-backup/SOURCE-AUDIT.md); available source archives do not establish complete corresponding source.

Classic Cart Studio is one Studio in two places. The **website** lets you browse the NES and Super NES game libraries, add your own game files and play them in the browser, build and save collections, and read the complete Help & User Guide, with nothing to install. **Classic Cart Studio for Windows** shows the same Studio in its own application window, installed with it so it works offline, and adds everything that needs your computer: finding the game files already on your PC, loading the games you set up in Hakchi2 CE, keeping managed copies, and preparing a collection and installing it on your console. A collection you build on the website continues in the Windows application with **Open or Install the Windows App**; your selections, including the exact versions you chose, come with you.

> Classic Cart Studio is an independent, open-source project and is not produced, licensed, sponsored, approved, or endorsed by Nintendo. Nintendo, Nintendo Entertainment System, NES, NES Classic Edition, Super Nintendo Entertainment System, Super NES, SNES and Super NES Classic Edition are trademarks of Nintendo. Game titles, publisher names, artwork and box art are used to identify and present games; all rights remain with their owners. **No original commercial game files, Nintendo firmware or Nintendo software are distributed by this project;** the only game files it supplies are its Included Games, homebrew whose authors license or permit it to share them. The Windows installer includes the separate open-source Hakchi2 CE 3.9.3 package, unmodified, with its own license (see below).

## What you can do

- Browse 773 curated North American NES releases and 2,269 Super NES titles, plus an extended index of regional releases, revisions, translations and other versions, with version chips, technical details (mapper, header, hashes, emulator) and controller-compatibility notes.
- Open HOME (the AS SEEN ON TV badge): your collection as a console-style game menu at the TV's 16:9 shape. Browse it and play its games right there. It is the same menu an NES Classic shows once the collection is installed.
- Build a collection from the game files you own and the Included Games. On an NES Classic, a built-in game in the collection stays visible; one left out is hidden there, never deleted. Back the collection up as a complete `.ccs` file (every game with its game file) or back up everything at once, keep automatic snapshots, and restore.
- Continue in the Windows application: the collection you built on the website is handed over as it is (names, exact game versions, built-in game choices). The application then helps you find the matching game files on your computer: individual files, several files, ZIP archives or whole folders, every file identified by its exact content, never by file name.
- Add your own homebrew with artwork, load the games already set up on your computer (an existing Hakchi2 CE library), and prepare the collection for Hakchi2 CE.
- Put the collection on your console with **Install on Console** in the Windows application: it reads the console, needs a verified backup of it first, and changes nothing until you confirm the reviewed changes.

## Website vs Windows application

| | Website only | Classic Cart Studio for Windows |
|---|---|---|
| Browse, filter, plan, save/load collections, read the guide | yes | yes (the same Studio, installed with it) |
| Add your own game files and play them | yes, in the browser | yes |
| Find the games you already have | in the files or the folder you pick, and inside ZIP archives | in folders, drives or the whole computer, and inside ZIP, 7-Zip and RAR archives |
| Continue a website collection without starting over | — | yes (Open or Install the Windows App) |
| Load the games already set up in Hakchi2 CE | no | yes |
| Prepare a collection for Hakchi2 CE | no | yes |
| Write to a console | never | only when you choose to, after a verified backup, a review of the changes and your confirmation |
| Sync cartridge saves with your console | no | yes, both ways |

The Windows application starts a small backend that listens only on your own computer (`127.0.0.1`). The application window talks to it over a session that exists only while the application runs; there is no pairing step inside the application. The public website never connects to that backend on its own: when you choose something that needs your computer, it hands your collection to the application (Edge asks once whether the website may access apps on your device; see the guide chapter *Opening in the Windows App*), or sends you to [ClassicCartStudio.com/app](https://ClassicCartStudio.com/app) to install it.

## Installation (Windows 10/11)

1. On the website, choose **Open or Install the Windows App…** (in the collection menu) or go to the download page, [ClassicCartStudio.com/app/](https://ClassicCartStudio.com/app/).
2. Download the Setup for your PC: `ClassicCartStudio-Setup-<version>-x64.exe` (Windows on Intel or AMD processors),
   `ClassicCartStudio-Setup-<version>-arm64.exe` (Windows 11 on Arm), or the complete offline `ClassicCartStudio-Setup-<version>.exe`
   (one file for both, with Microsoft's prerequisite installers inside, for a PC without internet). All three install the same Classic
   Cart Studio. On Windows 11 on Arm, Classic Cart Studio itself runs as an x64 program through Windows' x64 emulation; the CCS Console
   Workbench it installs there is the Arm64 build. Windows 10 on Arm is not supported (it has no x64 emulation and no native Arm64
   .NET Framework 4.8.1), and the Setups say so before installing anything.
3. **Check it** (recommended): in PowerShell run
   `Get-FileHash -Algorithm SHA256 "$env:USERPROFILE\Downloads\<the file you downloaded>"`
   and compare the result with `SHA256SUMS.txt` on the release (the website shows the same value with a Copy button).
4. Run the installer. It shows the Installation Terms, the GNU General Public License and the third-party notices, and installs only after you check the agreement box. It installs for your user account only (no administrator rights), under `%LOCALAPPDATA%\Programs\ClassicCartStudio`, adds a Start-menu entry **Classic Cart Studio**, and keeps a copy of those documents in the program's `legal` folder. A silent installation (`/SILENT`, `/VERYSILENT`) shows no pages and records no agreement.
5. Start Classic Cart Studio from the Start menu. It opens the Studio in its own window with the backend already connected. If you came from the website with Open or Install the Windows App, the application shows what arrived and asks before adding it.

Classic Cart Studio needs .NET Framework 4.8 on an Intel or AMD PC (it is part of Windows 10 version 1903 and later, and Windows 11), or .NET Framework 4.8.1 on Windows 11 on Arm, where the Arm64 CCS Console Workbench needs its native Arm64 runtime (it is part of Windows 11 from version 22H2; on the first Windows 11 release, Microsoft's 4.8.1 installer adds it), and the Microsoft Edge WebView2 Runtime, a separate Microsoft component (not the Microsoft Edge browser) that Windows 11 includes and most Windows 10 computers already have. Setup checks for both before it installs anything. When one is missing or not working, its Windows Components page says so and offers **Install for Me** (Microsoft's own installer: the offline Setup carries it, the x64 and Arm64 Setups download the large part from Microsoft; for .NET Framework Windows asks for an administrator's permission), Microsoft's download page to install it yourself, and **Continue**, which checks again. A failed download, a refused permission or a restart that Windows needs is said in plain words; nothing of Classic Cart Studio is installed until both are ready. On a Windows 11 on Arm release that already includes .NET Framework 4.8.1 but where Setup cannot find it, the page points to Windows Update. Removing Classic Cart Studio leaves the Runtime in place, because other apps share it. No internet connection is needed to use it (it checks classiccartstudio.com for updates when it can, which you can turn off): its interface, library and artwork are installed with it.

**Upgrading from an earlier release**: from 0.11.0 on, the app offers new versions itself (**Update Now**); or run the new installer; there is one installation per Windows account, and it replaces the program and keeps your data (imported games, personal games, collections, Hakchi setup) in `%LOCALAPPDATA%\ClassicCartStudio`. **Uninstalling**: Windows Settings → Apps. Your data folder stays until you delete it yourself.

### Signed downloads, and how to check one

From 0.13.0, the Setups, Classic Cart Studio's own programs inside them and CCS Console Workbench are signed by **Rance9 LLC** (Microsoft Artifact Signing), with a timestamp, so Windows names the publisher. Earlier previews were not signed. A signature does not make Windows SmartScreen trust a new download at once: it can still warn until Windows has seen the download often enough. Each release says whether it is signed and lists what was verified (`signatures.json`). In addition, every release is built by a public GitHub Actions workflow from the tagged source, the workflow run is linked from the release notes, a build-provenance attestation is attached, and the SHA-256 of each file is published. If the hash you compute does not match, do not run the file. A matching hash proves the download is the file the workflow built; it does not by itself prove who published it, which is what the attestation and the public workflow are for.

### Hakchi2 CE and the console driver

Preparing a collection needs [Hakchi2 CE](https://github.com/TeamShinkansen/Hakchi2-CE) 3.9.3 (GPL v3, a separate program by Team Shinkansen; thank you). The installer includes the unmodified official release package with its license, verified by size and SHA-256 against the values pinned in `tools/companion/hakchi_bridge.py`, so the application sets up the portable build without downloading anything. On the console, CCS HOME runs on top of Hakchi2 CE's kernel and files. If your PC has no USB driver for the console, the application asks first and then sets one up (Windows asks for an administrator's permission); a suitable driver already on the PC is used as it is. Classic Cart Studio and CCS Console Workbench write to a console only for a change you reviewed and confirmed, after a verified backup of that console, and they read every file back afterwards.

## Your game files

Apart from its Included Games (homebrew it hosts and ships under each author's license or permission, fetched only from ClassicCartStudio.com or the installed app when you play or add one), the Studio never downloads or ships games. It works with files **you already own**, for example dumps of your own cartridges. When you add files, the application keeps its own copy, or uses your file where it is when you choose Link, and never modifies, moves or deletes your original. A game in a collection whose file is gone is marked **Game file missing**: use **Find Game Files…** or **Locate Game File…** to point the Studio at your copy; it accepts the file only if its content is exactly that version (no substitutions). The Internet Archive and similar sites are referenced in the documentation only as *provenance* of public identification data (hashes, names); this project includes no downloader and does not encourage downloading copyrighted games.

### Play one game file from the command line

Classic Cart Studio for Windows can open one game file straight in its game player, for example a homebrew game you are building:

```
ClassicCartStudio.exe --play "C:\Games\My Game.nes"
```

- **The file**: one `.nes` file with its header (or a file without one whose content the Game Library knows), or one Super NES game file recognized by its content. Quote a path that has spaces; any letters work. A relative path is read from the folder the command runs in.
- **What opens**: only the game player's window, with that game. No Classic Cart Studio window opens; one that is already open is not brought forward or changed. There is no HOME screen.
- **How it starts**: like every launch, the player first offers its start choice (**Load Last Used Save**, **Load a Save Slot…**, **Start New Game**); the game runs once you choose.
- **The file itself**: read as it is at that moment, every time, so a file rebuilt under the same name runs its new bytes. It is never written, moved, copied, held open or added to the Game Library or a collection.
- **The player**: the same game player as the website and the single-game apps, in Classic Cart Studio's own window. Its Game Menu also has **Saved Progress…** (every kept save of the game, which one is in use, export, import, and removing a save you no longer want after a confirmation; nothing is removed by itself) and **More…** (**Button Pictures…**, **About Classic Cart Studio** and **Licenses & Source**); every screen works with a controller, the keyboard or the mouse.
- **Saves and settings**: the game's saves follow its content, not its file name, and are kept in `%LOCALAPPDATA%\ClassicCartStudio` (or the folder `CCS_STUDIO_DATA` names when it is set) in the saved-games format the Windows app and the single-game apps share (`games`, `ccs-root.json`). The first time, the earlier saves in that folder (`saves`) are copied into it after their identities are checked; the originals stay as they were. After that, earlier saves of a game that are not there yet are added beside the saves in use and shown in the game's **Saved Progress**, where you can choose them; nothing in use is replaced. Play on PC in the app (one game) opens this same window with the game's own file, and the games of the Preview's HOME use the same saved games, so every way of playing a game in the app continues the same progress. The game and controller settings are the ones the app keeps in that folder (`player-settings.json`, `game-settings`, `player-pads.json`; a controller set up in the earlier Play on PC window is carried over when it is connected). While a game is open, it alone writes that folder's saved games: a restore, a saves import and a change of the Play on PC or Game Settings wait until it is closed. No working folder is created. **Sync Saves** adds new cartridge saves from your console to the same place, and sends the saves you select back after you confirm.
- **Which file ran**: the file's full SHA-256 identifies its exact bytes. Saves follow the game's content (the file without its header), so two files that differ only in their header share saves, and a save shows which game ran, not which of those files.
- **A separate data folder**: set `CCS_STUDIO_DATA` to a full path for that command only (`set CCS_STUDIO_DATA=D:\Test\CCS` in that command window, or `$env:CCS_STUDIO_DATA='D:\Test\CCS'` in that PowerShell window) and the player, its saves and its settings use that folder; nothing else on the computer changes. A Classic Cart Studio window started the same way uses that folder for everything: its library, its saves and its Hakchi2 CE preparation (with its own copy of the included Hakchi2 CE). It never hands a file or a link to a window that uses another folder; when that other window already holds the app's connection on this computer, it says so, and you close the other window first. Keep that folder's path to about 65 characters or fewer: Hakchi2 CE's own files inside it need up to about 195 more within Windows' 260-character path limit. `NES_STUDIO_DATA` is not read: while it is set, the command and the app refuse to start (exit code `2`) rather than use the normal folder, so a command that sets it must set `CCS_STUDIO_DATA` instead.
- **Waiting**: the command ends when the player window closes. It is a Windows program, so in a command window use `start "" /wait ClassicCartStudio.exe --play "C:\Games\My Game.nes"` and read `%ERRORLEVEL%`; in PowerShell, `(Start-Process ClassicCartStudio.exe -ArgumentList '--play','"C:\Games\My Game.nes"' -Wait -PassThru).ExitCode`.
- **Exit codes**: `0` the player closed normally, including when it is closed at its start choice (this is not a report that the game ran correctly); `1` the player ended with an error; `2` the command was not used as above (including while `NES_STUDIO_DATA` is set: nothing runs); `3` the file cannot be played (not there, not readable, or not an NES or Super NES game file the player can start); `4` a game is already open in the player (it is left as it is: close it first); `5` the player could not start (a missing or damaged installation).
- **Messages**: a failure is shown in a small message window and written to the command window when there is one; add `--quiet` to leave out the message window.

## Privacy

The website keeps your collections and settings, and the games you import or choose to play with their saved games, in your browser's storage for this site; the browser can clear it, and on an iPhone Safari and the Home Screen app keep separate stores, so keep your `.ccs` backups. The Windows application keeps its data in `%LOCALAPPDATA%\ClassicCartStudio` on your PC. Game files and backups are never uploaded. The website loads its own files (GitHub Pages, delivered through Cloudflare), asks GitHub for the latest release, and counts visits and page performance with Cloudflare Web Analytics (no cookies); the Windows app's own interface does not include it. Optional **Usage Reporting** sends a few counts, such as "a game started" with the release version and browser family, to the project's Cloudflare collector, never game files, names, saves or identifiers. On the website nothing is sent until you turn it on. The Windows setup asks on its own page, separate from the Installation Terms: the box starts checked (unchecked in the EU, the EEA, the UK and Switzerland; uncheck it to send nothing), and a choice already saved on the computer is kept. Change it anytime in the Studio menu; every feature works either way. Turning it off does not cover the website's Cloudflare Web Analytics or the ordinary delivery of the website and downloads by GitHub and Cloudflare, which process connection information under their own terms. There is no account and no advertising. Details: [PRIVACY.md](PRIVACY.md).

## Building

This repository holds what is needed to build the application and the website; the two workflows in `.github/workflows/` are the build. `release.yml` builds Classic Cart Studio for Windows in order, with its checks: the native HOME renderer and game player, the console transport worker, the console programs, CCS Console Workbench (which the installer carries), the backend, the Windows application and the installer, then the release layout, desktop self-test, content scans, checksums and build attestation. `pages.yml` builds, checks and deploys the website. CCS Console Workbench's own release workflow is on the `CCS-Console-Workbench` branch. Every build uses Python 3.13.17 with the exact packages in `tools/publish/requirements-build.txt`:

```
python -m pip install -r tools/publish/requirements-build.txt
python tools/publish/build_site_ci.py build/site                     # the website (and the copy the application bundles) from site-data/
```

Layout: `tools/rom-pipeline/` (data model, page generator, the Studio front end in `studio/`), `tools/companion/` (the backend, Hakchi bridge, native HOME packager, installer script), `tools/desktop/ClassicCartStudio/` (the Windows application), `tools/console-simulator/` (the native HOME renderer: C sources and the pinned toolchain), `tools/player/` (the game player), `tools/console-backup/` (CCS Console Workbench), `tools/console-worker/` (the console transport worker), `tools/console-nucleus/` (CCS Mod, CCS Nucleus and the CCS HOME package), `tools/publish/` (website build, content scanner, release helpers, assets), `site-data/` (library data and artwork).

## Support

Classic Cart Studio is free and open source. If you've found it useful, optional contributions through [GitHub Sponsors](https://github.com/sponsors/Rance9) are always appreciated and help support continued independent development. Nothing in the Studio depends on it: no paid features, no gates, no prompts.

The console the creator used was bought from an eBay seller recommended in the guide's "Getting an NES Classic" chapter. That is a personal recommendation, not a sponsored listing or affiliate relationship: no commission or referral compensation is received, and it is independent of GitHub Sponsors.

## How Classic Cart Studio is made

Classic Cart Studio runs on two open-source emulators written by their own authors: FCEUmm for NES games, which I build from commit [ac0d00a7](https://github.com/libretro/libretro-fceumm/commit/ac0d00a7fc01166f84c7bac01d1084ebfd2b865e) with two Mapper 30 fixes prepared for upstream submission, and Beetle Supafaust for Super NES games, which I build from commit [642d1d1b](https://github.com/libretro/supafaust/commit/642d1d1b6684aa7e306a02a89885f3f5456a5157) with one recorded patch. The included homebrew games are their creators' builds, unchanged, and the games you add are your own files. The underlying emulators and the games are the work of their respective authors.

The app around them is what I build: the collection tools, the menus, the player, the installer and the help. It's been a second job since day one, part-time every week on top of my full-time one.

Console operations are enabled for NES Classic and SNES Classic. Automated checks back that up: pinned emulator versions, game identification by file contents, and a public build record for every release.

The pixel characters and many of the icons and diagrams are drawn in code. Artwork by other artists is credited separately and kept apart from those characters. Game covers and screenshots are scans and captures of the original games. The console transfer component is adapted from Hakchi2 CE source, credited here. Its license notices ship with the app, and its source is published alongside each release.

Classic Cart Studio is developed by Rance9 and published by Rance9 LLC.

## Credits and licenses

- This project's code: GNU General Public License v3 or later, `GPL-3.0-or-later` (see `LICENSE` and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)).
- The Studio's pixel characters, interface icons and walkway are original Classic Cart Studio artwork drawn in code (`tools/publish/make_ccs_cast.py`). The four HOME theme designs and the console startup pictures were made for this project and show Classic Cart Studio's own characters, not characters from the games. The five scene backgrounds behind the HOME and on game details are pixel art by Luis Zuno (Ansimuz): Magic Cliffs under CC BY 3.0, the others under CC0 (each composed from the artist's own layers, cropped and enlarged by whole pixels; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)). The HOME music was made for this project.
- Included Games: Thwaite and Concentration Room by Damian Yerrick, GNU GPL v3 or later, the author's own builds with their source (`site-data/included`).
- [FCEUmm](https://github.com/libretro/libretro-fceumm) (libretro-fceumm, GPL v2 or later) is the NES emulator inside the game player, built from upstream commit `ac0d00a7fc01166f84c7bac01d1084ebfd2b865e` with two Mapper 30 fixes prepared for upstream submission (the patches and what they change: [VENDORED.md](tools/player/third_party/fceumm/VENDORED.md)). Box art from community thumbnail collections identifies the games. All rights in the games remain with their owners; third-party material is not covered by this project's license (see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)).
- [Beetle Supafaust](https://github.com/libretro/supafaust) (libretro/supafaust, a Super NES emulator from Mednafen by its authors and libretro contributors, GPL v2 or later) is the Super NES emulator inside the game player, built from upstream commit `642d1d1b6684aa7e306a02a89885f3f5456a5157` with one recorded patch (`tools/player/third_party/supafaust/patches`).
- [Hakchi2 CE](https://github.com/TeamShinkansen/Hakchi2-CE) 3.9.3 by TeamShinkansen and contributors (GPL v3), which builds on hakchi by madmonkey and hakchi2 by ClusterM, provides the kernel and console files that CCS HOME runs on top of. The Windows installer includes its official, unmodified portable package so that everything works offline; its license and source information are in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
- Microsoft Edge WebView2 (the SDK, and Microsoft's Runtime installers for computers without the Runtime) displays the Studio's interface inside the Windows application; .NET Framework 4.8 (4.8.1 on Windows 11 on Arm) runs the host.
- "Press Start 2P" font: SIL Open Font License; the interface's other fonts are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
- Game identification data comes from the No-Intro, NesCartDB and Mesen databases (NES) and the No-Intro, TOSEC and libretro-database data (Super NES).
- Super NES game pictures: one composite picture per game (game screens, cartridge, box and title logo) from the image set of a Super NES game collection; their creator is not established. They identify the games; all rights remain with their owners, and they are not covered by this project's license.

## Legal, privacy and third-party notices

- [LICENSE](LICENSE): GNU General Public License v3 for this project's own code (GPL-3.0-or-later).
- [Installation Terms](tools/publish/assets/legal/INSTALLATION-TERMS.md) (version 1.3): the terms and risk notices the Windows setup shows before it installs. They do not replace or restrict the GPL; they are also in the Studio's Help & User Guide → Installation Terms (EULA).
- [PRIVACY.md](PRIVACY.md): what the website and the Windows application store and transmit.
- Game files, backups and copyright: Classic Cart Studio supplies no game files except its Included Games (homebrew shared under each author's license or permission), and it never uploads your game files or backups or hosts them. Users supply their own game files and are responsible for having the rights to use and back them up; creating a backup does not grant permission to distribute it. The full statement is in the Help & User Guide → Legal, Privacy & Disclaimers.
- [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md): Hakchi2 CE, WebView2, fonts, identification databases, artwork and build tools, with what is bundled and what is downloaded separately.
- The same information, in plain words, is in the Studio's Help & User Guide → Legal, Privacy & Disclaimers.

## Security

See `SECURITY.md` for what the Windows application and its backend do, how to verify downloads and how to report a problem.
