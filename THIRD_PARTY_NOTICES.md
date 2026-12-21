# Open Source Credits & Licenses

## Classic Cart Studio

Copyright (C) 2026 Rance9 (Classic Cart Studio).

The project's own code (Python tools, the backend, the Windows application host in C#, the website's HTML/CSS/JavaScript, and the native HOME renderer and runtime) is free software: you can redistribute it and/or modify it under the terms of the **GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version** (`LICENSE`). It is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.

The project's license does **not** cover the third-party material below, which remains under its owners' rights and licenses. This file records what is bundled, what is downloaded separately, and where each item comes from.

## Code incorporated from other projects

| Code | Where | License | Source |
|---|---|---|---|
| stb_image v2.30 | image decoding in the native HOME renderer (`tools/console-simulator/core/third_party/stb_image.h`) | public domain (Unlicense) or MIT, at the user's choice | https://github.com/nothings/stb |
| FCEUmm (libretro-fceumm), commit `ac0d00a7fc01166f84c7bac01d1084ebfd2b865e` with two Mapper 30 fixes prepared for upstream submission (`tools/player/third_party/fceumm/patches`, core build `ac0d00a7+patches.6dcff395`) | the NES emulator inside the game player: Play on PC (`ccs-player.exe`), the website's player (`ccs-player.wasm`) and the console's player (`ccs-player-armv7`), all built from `tools/player/third_party/fceumm` with the same patches (`VENDORED.md` lists what is compiled and what the patches change) | GNU GPL version 2 or (at your option) any later version; the combined player is distributed under GPL version 3 | https://github.com/libretro/libretro-fceumm |
| Beetle Supafaust (libretro/supafaust, a Super NES emulator from Mednafen), commit `642d1d1b6684aa7e306a02a89885f3f5456a5157` with one recorded patch (`tools/player/third_party/supafaust/patches`, core build `642d1d1b+patches.8eee8d29`) | the Super NES emulator inside the game player: Play on PC (`ccs-player.exe`), the website's player (`ccs-player.wasm`) and the console's player (`ccs-player-armv7`), all built from `tools/player/third_party/supafaust` with the same patch (`VENDORED.md` lists what is compiled, what the patch changes and how cartridge chips are handled; no console or chip firmware is included) | GNU GPL version 2 or (at your option) any later version; the combined player is distributed under GPL version 3 | https://github.com/libretro/supafaust |
| libretro API header (`libretro.h`) | inside the Supafaust sources | MIT permission notice in the file (the RetroArch team) | https://github.com/libretro/RetroArch |
| libretro-common (the parts FCEUmm compiles) | inside the FCEUmm sources (`src/drivers/libretro/libretro-common`) | MIT-style permission notice in each file | https://github.com/libretro/libretro-common |
| pic16c5x | inside the FCEUmm sources (`src/boards/pic16c5x.c`) | BSD-3-Clause (Tony La Porta, from MAME) | https://github.com/mamedev/mame |
| emu2413 0.60, as modified for FCE Ultra and FCEUmm | inside the FCEUmm sources (`src/boards/emu2413.c`, `emu2413.h`), the YM2413 (VRC7) sound of a few cartridges | MIT License, Copyright (c) 2001-2019 Mitsutaka Okazaki: the license of the author's emu2413 project (full text below and in `tools/player/third_party/fceumm/LICENSE.emu2413.txt`); the FCE Ultra/FCEUmm changes come with FCEUmm (GPL v2 or later) | https://github.com/digital-sound-antiques/emu2413 (LICENSE) |
| SDL_GameControllerDB, commit `07af1d50187e94c861c9f9f5d8a55b148f11306b` | the layouts of known game controllers, as data: `tools/player/core/gp_pad_db.h` in the game player and `play/pad-db.json` on the website (`tools/player/third_party/sdl_gamecontrollerdb`, `VENDORED.md`); no SDL code | zlib License (`tools/player/third_party/sdl_gamecontrollerdb/LICENSE`) | https://github.com/mdqinc/SDL_GameControllerDB |
| minimp3, commit `142823796ab8efa55e1bf11406028f3be77ecceb` | HOME Music as MP3 in the console's game player (`tools/player/core/gp_mp3.c` with `tools/player/third_party/minimp3`, `VENDORED.md`), compiled only into the player built with it (`ccs-player-armv7-mp3`), which this version builds and checks but does not ship: the console's HOME Music stays the PCM file until the MP3 is approved | CC0 1.0 Universal (`tools/player/third_party/minimp3/LICENSE`) | https://github.com/lieff/minimp3 |
| wasi-libc, with its musl, cloudlibc and dlmalloc parts (as carried by zig 0.17.0) | the C library inside the website's game player (`play/ccs-player.wasm`) | Apache-2.0 with LLVM Exceptions, or Apache-2.0, or MIT, at your choice; musl parts MIT; cloudlibc parts BSD-2-Clause; dlmalloc CC0 (texts in `tools/player/third_party/zig-runtime`) | https://github.com/WebAssembly/wasi-libc |
| mingw-w64 runtime (as carried by zig 0.17.0) | the C runtime inside the Windows game player (`ccs-player.exe`), the archive reader (`ccs-archive-reader.exe`) and the CCS Console Workbench's native host (`tools/console-backup/native-host`) | Zope Public License 2.1, except parts marked public domain, BSD or LGPL; Copyright (c) 2009 - 2013 by the mingw-w64 project (text in `tools/player/third_party/zig-runtime/mingw-w64-COPYING`) | https://www.mingw-w64.org |
| musl libc (as carried by zig 0.17.0) | the C library inside the console's game player and HOME program (`ccs-player-armv7`, `ccs-home-armv7`, in every console HOME package) and the CCS Console Workbench's ccsboot (`tools/console-backup/ram/ccsboot`), each linked statically | MIT (text in `tools/player/third_party/zig-runtime/musl-COPYRIGHT`) | https://musl.libc.org |
| compiler-rt (as carried by zig 0.17.0) | low-level arithmetic routines inside the game players (Windows, website and console), the console HOME program, the archive reader (`ccs-archive-reader.exe`) and the CCS Console Workbench's native host | Apache-2.0 with LLVM Exceptions | https://github.com/llvm/llvm-project |
| libc++, libc++abi and libunwind (as carried by zig 0.17.0) | the C++ standard library inside the CCS Console Workbench's native host (`tools/console-backup/native-host`), used by par2cmdline's library | Apache-2.0 with LLVM Exceptions | https://github.com/llvm/llvm-project |
| par2cmdline 1.4.0 (release tarball `par2cmdline-1.4.0.tar.gz`, SHA-256 `f738242adf3bbfe0b041b3263e5be4d76e4b16a4e938952a38265efd94c7869d`; tag `v1.4.0`, commit `3a27718ac77e638bd4ad5c2f14a2349759fcec15`) | its library (libpar2), unmodified, linked into the CCS Console Workbench's native host for PAR2 parity (`tools/console-backup/native-host`, `build_host.sh` lists the files) | GNU GPL version 2 or (at your option) any later version; the combined Workbench is distributed under GPL version 3. Copyright (C) 2003 Peter Brian Clements and the par2cmdline authors (Marcel Partap, Ike Devolder, Jussi Kansanen, Michael Nahas and contributors) | https://github.com/Parchive/par2cmdline |
| libarchive 3.8.11 (release archive `libarchive-3.8.11.tar.xz`, SHA-256 `a3dc0872b1b39da34dc18ef1b944f0f11ffd37425d70ae04be679279f1cf43d2`) | its 7-Zip and RAR readers, unmodified, compiled into the archive reader of Find Games on This Computer (`ccs-archive-reader.exe` in the Windows app's `_internal\archive-reader`; `tools/archive-reader/third_party/libarchive`, `VENDORED.md` lists what is compiled) | BSD-2-Clause, Copyright (c) 2003-2018 Tim Kientzle and the libarchive authors; its BLAKE2 files CC0-1.0, its PPMd files public domain; two compiled files adapt code under their own notices, the University of California's BSD license (`archive_entry.c`) and the PostgreSQL license (`archive_windows.c`), quoted in `tools/archive-reader/LICENSE.libarchive-adapted.txt` (texts in `tools/archive-reader/third_party/libarchive/COPYING`, that file and the installed `archive-reader\licenses`) | https://www.libarchive.org |
| zlib 1.3.2 (release archive `zlib-1.3.2.tar.xz`, SHA-256 `d7a0654783a4da529d1bb793b7ad9c3318020af77667bcae35f95d0e42a792f3`) | its decompressor (inflate), unmodified, in the archive reader (`ccs-archive-reader.exe`; `tools/archive-reader/third_party/zlib`) | zlib License, Copyright (C) 1995-2026 Jean-loup Gailly and Mark Adler (`tools/archive-reader/third_party/zlib/LICENSE`) | https://zlib.net |
| bzip2 1.0.8 (release archive `bzip2-1.0.8.tar.gz`, SHA-256 `ab5a03176ee106d3f0fa90e381da478ddae405918153cca248e682cd0c4a2269`) | its library, unmodified, in the archive reader (`ccs-archive-reader.exe`; `tools/archive-reader/third_party/bzip2`) | bzip2 license (BSD-style), Copyright (C) 1996-2019 Julian R Seward (`tools/archive-reader/third_party/bzip2/LICENSE`) | https://sourceware.org/bzip2/ |
| xz 5.8.5: liblzma (release archive `xz-5.8.5.tar.xz`, SHA-256 `753b33d20371fc0765e202763ef7771000b255fcb0b73951cf8c2baa86be47d2`) | its LZMA, LZMA2, delta and branch-filter decoders, unmodified, in the archive reader (`ccs-archive-reader.exe`; `tools/archive-reader/third_party/xz`) | BSD Zero Clause License (0BSD) (`tools/archive-reader/third_party/xz/COPYING`, `COPYING.0BSD`) | https://tukaani.org/xz/ |
| Hakchi2 CE 3.9.3 (tag `v3.9.3`, commit `25bfcfd04b8ed12f7d513dc87c2a0f7096d38ebc`): its clovershell connection, its SSH connection and its console identification | adapted into the console transport worker (`tools/console-worker`, `ccs-console-worker.exe` in the Windows app's `_internal\console-worker`), which Classic Cart Studio uses to reach a console. `tools/console-worker/SOURCE.md` lists each adapted file and the changes | GNU GPL v3; the worker is distributed under GPL-3.0-or-later with its own `NOTICE` | https://github.com/TeamShinkansen/Hakchi2-CE (tag `v3.9.3`). Original hakchi2 by madmonkey and ClusterM; thank you to Team Shinkansen |
| SSH.NET, Team Shinkansen's fork at commit `32181aeb4ce69e8f07e5e1d585fd592a44017bc1` (the Hakchi2 CE 3.9.3 submodule) | compiled unmodified from that source into `Renci.SshNet.dll` beside the console transport worker | MIT License (text in `tools/console-worker/licenses`) | https://github.com/TeamShinkansen/SSH.NET |
| LibUsbDotNet 2.2.29 | `LibUsbDotNet.LibUsbDotNet.dll` beside the console transport worker, and inside CCS Console Workbench (the standalone program, which the Windows installer also installs) (the NuGet package's file, unmodified; Hakchi2 CE 3.9.3 uses the same package) | the repository's `LICENSE` is the GNU LGPL v3; its source files state the GNU GPL v2 or (at your option) any later version. Copyright (C) 2006-2010 Travis Robinson (texts in `tools/console-backup/NOTICE`) | https://github.com/LibUsbDotNet/LibUsbDotNet at commit `5dd91a2fda393cf11db2072f2b45c3aee2750388`, the commit the package names; an archive of that commit is attached to each release |
| FelLib, commit `e28ddfed0e2dea29279fb37fa379329329fa6cca` (the Hakchi2 CE 3.9.3 submodule); and, for the USB update mode's two questions only, FelLib commit `3f118ca2881537215f0bd9a011aa8b1c0a0eeea7` (`Fel.cs` and `UMassBbb`) | adapted into CCS Console Workbench's console loader (`tools/console-loader/CcsConsole/FelLib`, inside `CcsConsole.dll`; the update mode's questions in `FelLib/UsbUpdate.cs` and the update-mode endpoint check in `Usb/LibUsbFelUsb.cs`); each changed file carries a dated notice | GNU GPL v3 | https://github.com/TeamShinkansen/FelLib |
| Hakchi2 CE commit `643d35df60c805603d89c6ec02bdaf59a98ba9ec` (`hakchi_gui/WaitingFelForm.cs`, after 3.9.3): the order of the switch from the USB update mode to FEL (probe, enter FEL, let go, wait for the FEL device) | adapted into CCS Console Workbench's console loader (`tools/console-loader/CcsConsole/RamBoot/FelEntry.cs`, inside `CcsConsole.dll`), with a bounded wait and its own checks; the file lists the changes | GNU GPL v3 | https://github.com/TeamShinkansen/Hakchi2-CE |
| nQuant 1.0.3 by Matt Wrock (its WuQuantizer: Xiaolin Wu's color quantizer with transparency; the same library Hakchi2 CE 3.9.3 uses for its Original Menu covers) | adapted into Python in `tools/companion/console_engine/wu_quantize.py` (the file lists the changes), for the smaller Original Menu covers that are built and tested in this version but not used | Apache License 2.0 (full text below) | the NuGet package nQuant 1.0.3 (https://www.nuget.org/packages/nQuant/1.0.3); its project page was http://nquant.codeplex.com/ |

Classic Cart Studio offers its own code under GPL-3.0-or-later. The console transport worker and CCS Console Workbench also contain code adapted from Hakchi2 CE, FelLib and hakchi's `sntool`, which those projects publish with the GNU GPL version 3 text and without an "or any later version" statement; Classic Cart Studio does not change the terms of those files. The Hakchi2 CE package carried by the Windows installer is a separate, unmodified program under its own license (see below).

## CCS Console Workbench's console programs

CCS Console Workbench (in Classic Cart Studio for Windows and as the standalone `CCS-Console-Workbench.exe`) carries five console programs that it sends to the console's memory: backup, restore, preparation, rescue and files. They are built from Hakchi2 CE 3.9.3's prebuilt hakchi package (`hakchi-v1.0.4-126`, SHA-256 `003994b46504959895f40b0b9e91b16951ef4a638feb6312314c8fc4fdbff592`) with a changed start-up recorded in each program's `MANIFEST.json`, and the preparation program installs hakchi on the console as Hakchi2 CE does. They carry that package's programs unmodified: the madmonkey Linux kernel 3.4.113 and its modules, u-boot 2011.09 and fes1 (GNU GPL v2; fes1 contains Allwinner's prebuilt DRAM initialization object), sntool and hakchi's scripts (GNU GPL v3), BusyBox (GNU GPL v2), the GNU C Library 2.22, util-linux libraries, e2fsprogs, cryptsetup, dropbear, rsync, kexec-tools, llmnrd, tinysvcmdns, sunxi-tools, the clovershell daemon, alsa-utils aplay, fbgrab, xdelta 3.1.1 (Apache License 2.0) and Realtek's rtl8188fu firmware, each under its own license. Beside the backup program it carries two unmodified files of the Hakchi2 CE 3.9.3 package, which Back Up Console's automatic start sends into the console's memory as Hakchi2 CE's own memory boot does: `tools/arm/detached-fallback` (hakchi's script, GNU GPL v3) and `tools/arm/kexec.static` (kexec-tools 2.0.15, GNU GPL v2, statically linked with the GNU C Library, GNU LGPL v2.1 or later). The full list, the notices those licenses require and the license texts are in `tools/console-backup/NOTICE`, which the Workbench window shows. For the kernel and its modules, u-boot's exact build, sntool and BusyBox's exact snapshot and configuration, the exact corresponding source has not been identified in any public location searched; `tools/console-backup/NOTICE` names the sources that have been. Classic Cart Studio's own console tools in them (`ccsboot`, built from source in this repository and linked with musl libc, MIT license) and the CCS Mod and CCS Nucleus packages (scripts and pictures only) are part of this repository.

## emu2413 license (MIT)

The game player compiles emu2413 as carried in FCEUmm (Mitsutaka Okazaki's version 0.60, modified in 2004 by xodnizel for FCE Ultra and
since then in FCEUmm). The author's emu2413 project grants:

> The MIT License (MIT)
>
> Copyright (c) 2001-2019 Mitsutaka Okazaki
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the
> "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge,
> publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so,
> subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
> MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR
> ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH
> THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## nQuant license (Apache License 2.0)

`tools/companion/console_engine/wu_quantize.py` is adapted from nQuant 1.0.3 by Matt Wrock (WuQuantizerBase and WuQuantizer), which is published under the Apache License, Version 2.0:

```
Apache License
Version 2.0, January 2004
http://www.apache.org/licenses/

TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

1. Definitions.

"License" shall mean the terms and conditions for use, reproduction, and distribution as defined by Sections 1 through 9 of this document.

"Licensor" shall mean the copyright owner or entity authorized by the copyright owner that is granting the License.

"Legal Entity" shall mean the union of the acting entity and all other entities that control, are controlled by, or are under common control with that entity. For the purposes of this definition, "control" means (i) the power, direct or indirect, to cause the direction or management of such entity, whether by contract or otherwise, or (ii) ownership of fifty percent (50%) or more of the outstanding shares, or (iii) beneficial ownership of such entity.

"You" (or "Your") shall mean an individual or Legal Entity exercising permissions granted by this License.

"Source" form shall mean the preferred form for making modifications, including but not limited to software source code, documentation source, and configuration files.

"Object" form shall mean any form resulting from mechanical transformation or translation of a Source form, including but not limited to compiled object code, generated documentation, and conversions to other media types.

"Work" shall mean the work of authorship, whether in Source or Object form, made available under the License, as indicated by a copyright notice that is included in or attached to the work (an example is provided in the Appendix below).

"Derivative Works" shall mean any work, whether in Source or Object form, that is based on (or derived from) the Work and for which the editorial revisions, annotations, elaborations, or other modifications represent, as a whole, an original work of authorship. For the purposes of this License, Derivative Works shall not include works that remain separable from, or merely link (or bind by name) to the interfaces of, the Work and Derivative Works thereof.

"Contribution" shall mean any work of authorship, including the original version of the Work and any modifications or additions to that Work or Derivative Works thereof, that is intentionally submitted to Licensor for inclusion in the Work by the copyright owner or by an individual or Legal Entity authorized to submit on behalf of the copyright owner. For the purposes of this definition, "submitted" means any form of electronic, verbal, or written communication sent to the Licensor or its representatives, including but not limited to communication on electronic mailing lists, source code control systems, and issue tracking systems that are managed by, or on behalf of, the Licensor for the purpose of discussing and improving the Work, but excluding communication that is conspicuously marked or otherwise designated in writing by the copyright owner as "Not a Contribution."

"Contributor" shall mean Licensor and any individual or Legal Entity on behalf of whom a Contribution has been received by Licensor and subsequently incorporated within the Work.

2. Grant of Copyright License.

Subject to the terms and conditions of this License, each Contributor hereby grants to You a perpetual, worldwide, non-exclusive, no-charge, royalty-free, irrevocable copyright license to reproduce, prepare Derivative Works of, publicly display, publicly perform, sublicense, and distribute the Work and such Derivative Works in Source or Object form.

3. Grant of Patent License.

Subject to the terms and conditions of this License, each Contributor hereby grants to You a perpetual, worldwide, non-exclusive, no-charge, royalty-free, irrevocable (except as stated in this section) patent license to make, have made, use, offer to sell, sell, import, and otherwise transfer the Work, where such license applies only to those patent claims licensable by such Contributor that are necessarily infringed by their Contribution(s) alone or by combination of their Contribution(s) with the Work to which such Contribution(s) was submitted. If You institute patent litigation against any entity (including a cross-claim or counterclaim in a lawsuit) alleging that the Work or a Contribution incorporated within the Work constitutes direct or contributory patent infringement, then any patent licenses granted to You under this License for that Work shall terminate as of the date such litigation is filed.

4. Redistribution.

You may reproduce and distribute copies of the Work or Derivative Works thereof in any medium, with or without modifications, and in Source or Object form, provided that You meet the following conditions:

You must give any other recipients of the Work or Derivative Works a copy of this License; and
You must cause any modified files to carry prominent notices stating that You changed the files; and
You must retain, in the Source form of any Derivative Works that You distribute, all copyright, patent, trademark, and attribution notices from the Source form of the Work, excluding those notices that do not pertain to any part of the Derivative Works; and
If the Work includes a "NOTICE" text file as part of its distribution, then any Derivative Works that You distribute must include a readable copy of the attribution notices contained within such NOTICE file, excluding those notices that do not pertain to any part of the Derivative Works, in at least one of the following places: within a NOTICE text file distributed as part of the Derivative Works; within the Source form or documentation, if provided along with the Derivative Works; or, within a display generated by the Derivative Works, if and wherever such third-party notices normally appear. The contents of the NOTICE file are for informational purposes only and do not modify the License. You may add Your own attribution notices within Derivative Works that You distribute, alongside or as an addendum to the NOTICE text from the Work, provided that such additional attribution notices cannot be construed as modifying the License.
You may add Your own copyright statement to Your modifications and may provide additional or different license terms and conditions for use, reproduction, or distribution of Your modifications, or for any such Derivative Works as a whole, provided Your use, reproduction, and distribution of the Work otherwise complies with the conditions stated in this License.

5. Submission of Contributions.

Unless You explicitly state otherwise, any Contribution intentionally submitted for inclusion in the Work by You to the Licensor shall be under the terms and conditions of this License, without any additional terms or conditions. Notwithstanding the above, nothing herein shall supersede or modify the terms of any separate license agreement you may have executed with Licensor regarding such Contributions.

6. Trademarks.

This License does not grant permission to use the trade names, trademarks, service marks, or product names of the Licensor, except as required for reasonable and customary use in describing the origin of the Work and reproducing the content of the NOTICE file.

7. Disclaimer of Warranty.

Unless required by applicable law or agreed to in writing, Licensor provides the Work (and each Contributor provides its Contributions) on an "AS IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied, including, without limitation, any warranties or conditions of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A PARTICULAR PURPOSE. You are solely responsible for determining the appropriateness of using or redistributing the Work and assume any risks associated with Your exercise of permissions under this License.

8. Limitation of Liability.

In no event and under no legal theory, whether in tort (including negligence), contract, or otherwise, unless required by applicable law (such as deliberate and grossly negligent acts) or agreed to in writing, shall any Contributor be liable to You for damages, including any direct, indirect, special, incidental, or consequential damages of any character arising as a result of this License or out of the use or inability to use the Work (including but not limited to damages for loss of goodwill, work stoppage, computer failure or malfunction, or any and all other commercial damages or losses), even if such Contributor has been advised of the possibility of such damages.

9. Accepting Warranty or Additional Liability.

While redistributing the Work or Derivative Works thereof, You may choose to offer, and charge a fee for, acceptance of support, warranty, indemnity, or other liability obligations and/or rights consistent with this License. However, in accepting such obligations, You may act only on Your own behalf and on Your sole responsibility, not on behalf of any other Contributor, and only if You agree to indemnify, defend, and hold each Contributor harmless for any liability incurred by, or claims asserted against, such Contributor by reason of your accepting any such warranty or additional liability.

END OF TERMS AND CONDITIONS
```

## Bundled and referenced material

| Item | What it is | Bundled? | License / status | Source |
|---|---|---|---|---|
| Hakchi2 CE 3.9.3 | Console-side software (custom kernel, user storage, game sync). Classic Cart Studio prepares collections in its format and starts it. It is a separate program, included unmodified with its own license. | **Yes**, in the Windows installer: the official `hakchi2-ce-3.9.3-portable.zip` (with its `LICENSE`) in `_internal\packages`, verified by size and SHA-256 before use, so Hakchi setup and its console driver need no download. Thank you to Team Shinkansen and everyone behind hakchi2. | GNU GPL v3 (the package includes its license); its components keep their own licenses | Source of Hakchi2 CE's own program: https://github.com/TeamShinkansen/Hakchi2-CE (tag `v3.9.3`); a source archive of that tag with its submodules (`hakchi2-ce-3.9.3-source.tar.gz`) is attached to each Classic Cart Studio release. The package also contains prebuilt files that this source does not build: the hakchi package `hakchi.hmod` (inside `basehmods.tar`; its programs are listed under "CCS Console Workbench's console programs" above), fes1, the ARM tools in `tools/arm` and `tools/mksquashfs`, the mods in `user_mods`, and data files; their sources are not part of that archive. Original hakchi2 by madmonkey and ClusterM |
| Console USB driver | WinUSB driver bundled inside the Hakchi2 CE package (`driver\classic_driver.exe`, a libwdi-generated installer); installed only on request with administrator approval. | Inside the bundled Hakchi package (see above) | libwdi: LGPL v3; WinUSB: Microsoft redistributable | https://github.com/pbatard/libwdi — thank you to Pete Batard |
| Press Start 2P | Pixel font used for labels | Yes (`site-data/brand/fonts`) | SIL Open Font License 1.1 (`OFL-PressStart2P.txt`) | Copyright 2012 The Press Start 2P Project Authors |
| Noto Sans, Noto Sans CJK JP | Fonts for the interface languages: Noto Sans for Latin and Cyrillic text the other faces lack, Noto Sans CJK JP for Japanese (unmodified upstream files; listed in `tools/l10n/fonts/FONTS.json`) | Yes (`tools/l10n/fonts`) | SIL Open Font License 1.1 (`OFL-NotoSans.txt`, `OFL-NotoSansCJK.txt`) | Copyright 2015-2021 Google LLC; Copyright 2018 The Noto Project Authors (Noto Sans) · © 2014-2021 Adobe (Noto Sans CJK JP) |
| Barlow, Silkscreen, Cinzel, VT323, Pixelify Sans, Space Mono | Fonts of the console HOME (Preview on TV and the console runtime), the high-resolution Browser HOME (Barlow, `tools/publish/assets/home/hd`) and the game player's menus (Play on PC; atlases baked from Barlow and Silkscreen) | Yes (`tools/publish/assets/home/fonts`, `tools/publish/assets/home/hd`, `tools/companion/native_home/fonts`, the player's `player/fonts`) | SIL Open Font License 1.1 (the `OFL-*.txt` beside each font) | their authors, named in each OFL file |
| Classic Cart Studio cast | `site-data/brand/ccs`: the Studio's pixel characters (two walking frames each), items, interface icons and walkway tile | Yes | Original artwork of this project, drawn in code by `tools/publish/make_ccs_cast.py`; GPL-3.0-or-later with the rest of the project | this repository |
| HOME theme art | `tools/publish/assets/home` (the four HOME theme scenes, overlays and thumbnails, cut from image-generator mockups made for this project; their decorations show Classic Cart Studio's own characters) | Yes | Made for this project with image generators; they are meant to show no game's characters, and this project's license does not cover them | this project (generation records kept privately) |
| Shared HOME scene backgrounds | `site-data/art/scenes`: five static backgrounds, each composed by `tools/publish/make_scenes.py` from one environment's own layer files at native size, cropped to 16:9 and enlarged by a whole number with nearest-neighbor sampling (nothing drawn, generated or retouched; no animation). Magic Cliffs Environment; Sunnyland Forest of Illusion; Night Town Background and Old Dark Castle Interior (Gothicvania Patreon's Collection); Sunny Rocky Mountains (Sideview Fantasy Patreon Collection) | Yes | Pixel art by Luis Zuno (Ansimuz). Magic Cliffs: CC BY 3.0 (https://creativecommons.org/licenses/by/3.0/), credited here with the changes just described. The other four: CC0 (public domain dedication), credited by choice. This project's license does not cover them | https://opengameart.org/content/magic-cliffs-environment, https://opengameart.org/content/sunnyland-forest-of-illusion, https://opengameart.org/content/gothicvania-patreons-collection, https://opengameart.org/content/sideview-fantasy-patreon-collection — thank you to Luis Zuno (https://ansimuz.com) |
| Game box art, screenshots and title screens | `site-data/art`: the NES games' cover thumbnails, game screenshots and title screens (the SNES pictures in the same folder are the SNES game artwork row's; the website and the Windows installer carry the same optimized images, never the original scans) | Yes | publishers' works; community scans from libretro-thumbnails (Game Details names the source and links the source file); no license claimed | https://github.com/libretro-thumbnails/Nintendo_-_Nintendo_Entertainment_System — thank you to the libretro-thumbnails contributors |
| No-Intro database | Names and hashes used to identify verified releases | Identification data only (`site-data/*.json`) | No-Intro DAT files are provided for identification; see their site for terms | https://datomatic.no-intro.org |
| SNES game artwork | `site-data/art`: the SNES cover pictures listed in `site-data/snes/art-index.json`. Each is one composite picture of one game (game screens, the cartridge, the retail box and the title logo), flattened onto black, scaled to 480 pixels wide and saved as JPEG; the original image files are not included. `tools/rom-pipeline/snes_catalog.py` gives a picture to a game version only when the game file the picture came with is that version by content | Yes | publishers' works: the games' names, characters, artwork, logos and trademarks belong to their owners. The pictures come from the image set of an SNES game collection supplied by Classic Cart Studio's developer; their creator is not established; no license claimed | creator not established |
| SNES game identification data | Names, regions and hashes of SNES releases (`site-data/snes/library.json`, `site-data/snes/catalog.json`) from the SNES DAT files of No-Intro, TOSEC and libretro-dats, with the year, genre, developer, publisher, player count and enhancement-chip facts of libretro-database's metadat files, all as kept in libretro-database (the commit and each file's address are listed in the data's `source`) | Identification data only | each database's own terms; see their sites | https://datomatic.no-intro.org, https://www.tosecdev.org, https://github.com/libretro/libretro-database — thank you to their contributors |
| Mesen game database, NES 2.0 XML database, NesCartDB | Cartridge board, mapper, header and default-input data | Identification data only | Mesen 2's `MesenNesDB.txt` (generated 2022-07-21; Mesen 2 is GPL-3.0-or-later) from NewRisingSun's NES 2.0 XML Database (2021-12-25), BootGod's NesCartDB (2017-08-21 data) and Nestopia UE's database (2015-10-22); see their sources | https://github.com/SourMesen/Mesen2 (UI/Dependencies/MesenNesDB.txt), https://forums.nesdev.org/viewtopic.php?t=19940, https://nescartdb.com/ |
| Ranking sources | Third-party "best NES games" lists cited by name and link in each game's details | Links and positions only | each list belongs to its publisher | linked in the Studio |
| Microsoft Edge WebView2 | Displays Classic Cart Studio's interface inside its Windows window. The SDK (`Microsoft.Web.WebView2` NuGet package: `Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.Wpf.dll`, `WebView2Loader.dll`) is part of the application. The Runtime is a separate Microsoft component, shared by the apps that use it: Windows 11 includes it and most Windows 10 computers have it. Classic Cart Studio's complete offline Setup carries Microsoft's own Evergreen Standalone Installers (x64 and ARM64); its x64 and Arm64 Setups carry Microsoft's Evergreen Bootstrapper, which downloads the Runtime from Microsoft. Each is unmodified and signed by Microsoft; its source, version, size and SHA-256 are in `legal\setup-prereqs.json`. Setup runs one, silently, only when no usable Runtime is found and the person chooses Install for Me. Removing Classic Cart Studio never removes the Runtime. The Runtime includes Microsoft Defender SmartScreen. | SDK yes; Runtime installers yes (in the installer, used only when needed); the Runtime itself is installed by Microsoft's installer | Microsoft Software License Terms for the WebView2 SDK; Microsoft Software License Terms for the Microsoft Edge WebView2 Runtime (https://developer.microsoft.com/microsoft-edge/api/eula/webview2) | Microsoft Corporation (the installers are acquired directly from Microsoft) |
| Electron 45.5.0 (with Chromium) | The browser runtime of a fixed-game app (one game, `tools/game-app`): the project's official `electron-v45.5.0-win32-x64.zip`, used unchanged apart from leaving out its sample app and the interface languages other than US English | Yes, in each fixed-game app only | MIT (Electron, `LICENSE` beside the program); Chromium and the components it carries: `LICENSES.chromium.html` beside the program | https://github.com/electron/electron |
| CCS Steam helper | The Steam edition's separate helper program (`tools/steam-helper`): tells the game which Steam account is playing and what Steam Input reports; it never touches saves | Yes, in the Steam edition of a fixed-game app only | MIT (`tools/steam-helper/LICENSE`), Copyright (c) 2026 Rance9 | this repository |
| Steamworks API redistributable (`steam_api64.dll`) | Valve's library the Steam helper uses to talk to the Steam client; nothing else loads it | Yes, beside the helper in the Steam edition only | Valve's Steamworks SDK terms; not open source, and no part of the Steamworks SDK is in this repository or its source archives | https://partner.steamgames.com |
| .NET Framework 4.8 and 4.8.1 | Runs the Windows application host (`ClassicCartStudio.exe`) and CCS Console Workbench; on Windows 11 on Arm the Arm64 Workbench needs 4.8.1, the first with a native Arm64 runtime | Its installers only: Microsoft's .NET Framework 4.8 and 4.8.1 offline installers in the complete offline Setup, the 4.8 web installer in the x64 Setup and the 4.8.1 web installer in the Arm64 Setup (the web installers download it from Microsoft), each unmodified and signed by Microsoft and recorded in `legal\setup-prereqs.json`; Setup runs one only when Windows lacks the version this computer needs and the person chooses Install for Me (4.8 is part of Windows 10 1903+ and Windows 11; 4.8.1 is part of Windows 11 from version 22H2, and Microsoft's 4.8.1 installer adds its Arm64 runtime on the first Windows 11 release) | Microsoft .NET Framework redistributable license terms | https://dotnet.microsoft.com |
| Python 3 and the standard library, with the components its Windows build carries | The backend's runtime (frozen with PyInstaller): OpenSSL, SQLite, Tcl/Tk (file and folder pickers), libffi, bzip2, xz, zlib, expat, mpdecimal and Microsoft's Visual C++ runtime | Yes, in the installer | PSF license; OpenSSL: Apache License 2.0; expat, libffi: MIT; mpdecimal: BSD; zlib, bzip2, Tcl/Tk: their own permissive licenses; SQLite, xz: public domain. Texts: `licenses/python/LICENSE.txt` and `licenses/runtime/` in the installed app | https://www.python.org |
| Pillow | Reads and writes images (artwork, console packages, previews), with the image libraries it carries (libjpeg-turbo, libpng, zlib, libwebp, FreeType, Little CMS, OpenJPEG, libtiff, HarfBuzz, Brotli and others); its AVIF codec is not included | Yes, in the installer | MIT-CMU (HPND) and each library's own license: `licenses/pillow/LICENSE` in the installed app | https://python-pillow.org |
| PyInstaller bootloader | Starts the frozen companion | Yes, in the installer | GPL with the bootloader exception that permits distributing frozen programs under their own license | https://pyinstaller.org |
| Inno Setup | Builds the installer | No (build tool only) | Inno Setup license | https://jrsoftware.org/isinfo.php |
| GitHub Actions actions | Build and deploy workflows (`actions/checkout`, `setup-python`, `upload-pages-artifact`, `deploy-pages`, `attest-build-provenance`, `upload-artifact`) | No (CI only) | MIT | https://github.com/actions |

The page uses no JavaScript frameworks; everything in it is this project's code plus the assets above. On the public website, Cloudflare (the site's host network) adds its Web Analytics script (see PRIVACY.md); the Windows app's copy of the site has none.

## Artwork and data

Box art is shown to identify the games and is attributed as far as its origins are known; the HOME theme art was made for this project with image generators, and the shared scene backgrounds are Luis Zuno's pixel art under the licenses listed above; neither is covered by this project's license. A rights holder's request to remove material will be honored. Game identification data (names and hashes) comes from the No-Intro, NesCartDB and Mesen databases, under their respective terms. SNES identification data comes from the No-Intro, TOSEC and libretro-database data listed above, and the SNES covers are described in the table above.

## Included Games

The games in the Included Games collection (`site-data/included`, listed with their licenses in `site-data/included/index.json`) are their authors' own unchanged game files, included because their published licenses allow it: **Thwaite** and **Concentration Room** by Damian Yerrick (https://pineight.com), each under the GNU GPL version 3 or later (Concentration Room also allows exact copies without source). Their complete source code, as the authors published it, is beside them in `site-data/included/source` and in the installed app. Their covers (`site-data/included/art`) are the author's own screens from those archives (Thwaite's title screen, Concentration Room's in-game screen), enlarged 2x on a plain black card, under the same license. They are not covered by Classic Cart Studio's own license grant and belong to their authors. Classic Cart Studio supplies no commercial game.

## Console startup images

The five images a console can show while it starts (Forgotten Keep, Galactic Frontier, Kingdoms Beyond, Neon Highway and Pixel Worlds; `tools/publish/assets/startup`, and in the Windows app the console packages it builds) were made for Classic Cart Studio and chosen by the project owner (Rance9). They are creative assets shipped with Classic Cart Studio, not part of the software: this project's GPL-3.0-or-later license does not apply to them. Each is a 1280 x 720 copy of the owner's master (the whole picture, resampled; nothing else changed); the masters themselves are not published. The website carries only small preview copies.

## HOME Music

The theme every HOME plays (`brand/home/music/ccs-home-theme-7d07857f25e3.m4a` on the website; `home-music/ccs-home-theme.wav` in the Windows app and in each console HOME package) was created by the Classic Cart Studio project owner (Rance9) with Suno, under the owner's own Suno subscription, and chosen by the owner for the HOME. It is a creative asset shipped with Classic Cart Studio, not part of the software: this project's GPL-3.0-or-later license does not apply to it. The website file carries the song's original AAC stream unchanged; the native file is the same stream decoded once to 16-bit stereo PCM at 48,000 Hz. Neither is shortened, faded or remixed. Its identity is recorded in `tools/publish/assets/home-music/music.json`.

## Application icon

The application icons are original artwork drawn in code by `tools/publish/make_icon.py`, which reads no input file (it uses the Pillow version pinned in `tools/publish/requirements-build.txt`). Classic Cart Studio's icon (`tools/publish/assets/app.ico`, the website favicon and web-app icon set, and the icon in the installer wizard images) is a gray cartridge with a red label. CCS Console Workbench's icon (`tools/publish/assets/workbench.ico`) is a gray open-end wrench with a red handle grip. Neither contains a controller, lettering or a Nintendo wordmark or logo. The website's hero drawings of the console and controller are original drawings made from photographs. Nintendo and NES are trademarks of Nintendo; this project is independent and not affiliated with or endorsed by Nintendo.

## Rance9 logo

The Rance9 logo at the lower left of the Windows Setup's pages is Rance9 LLC's logo, unchanged: `tools/publish/assets/installer/rance9-mark.svg` is the logo file rance9.com serves (`https://rance9.com/assets/icons/favicon.svg`), and `tools/publish/make_setup_logo.py` draws it at each display scale (`rance9-logo-*.png`) without changing its shapes, colors or proportions. The logo is a creative asset and a mark of Rance9 LLC, not part of the software: this project's GPL-3.0-or-later license does not apply to it, and it is not licensed for use by other projects. The script that draws it is part of Classic Cart Studio (GPL-3.0-or-later).

## “AS SEEN ON TV” badge

`tools/publish/assets/as-seen-on-tv.png` (served as `brand/public/as-seen-on-tv.png`, 320 × 250) is the Wikimedia Commons file `As_seen_on_TV.png` (https://commons.wikimedia.org/wiki/File:As_seen_on_TV.png, original file https://commons.wikimedia.org/wiki/Special:Redirect/file/As_seen_on_TV.png), which its creator released into the public domain. The only change is that the white area outside the red shape was made transparent so the badge sits on the dark toolbar; the red shape and its white lettering are the original pixels. It is shown scaled proportionally, at most 48 px wide, as the **Preview on TV** button in the catalog toolbar (to the right of List / Grid) and nowhere else. The public-domain status of this reproduction does not resolve every possible trademark question, and its use here is not a claim that Classic Cart Studio was advertised on television or is sponsored or endorsed by any television marketer.

## Photographs of the NES Classic Edition in the Help & User Guide

`tools/publish/assets/help/photo-nes-classic-front.jpg` and `photo-nes-classic-back.jpg` (served as `brand/help/`) are the Wikimedia Commons files "NES Classic Edition front right corner view" and "NES Classic Edition back right corner view" by **DemonDays64**, licensed [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) (https://commons.wikimedia.org/wiki/File:NES_Classic_Edition_front_right_corner_view.jpg, https://commons.wikimedia.org/wiki/File:NES_Classic_Edition_back_right_corner_view.jpg). Changes: resized to 1600 px and re-encoded as JPEG. The photographs show Nintendo's product; Nintendo, Nintendo Entertainment System and NES Classic Edition are trademarks of Nintendo, and the use here is identification only.

## mingw-w64 runtime license (ZPL 2.1)

The Windows game player (`ccs-player.exe`) and the archive reader (`ccs-archive-reader.exe`) contain parts of the mingw-w64 runtime that zig links into Windows programs. Its license, as
carried in zig 0.17.0 (`lib/libc/mingw/COPYING`):

```
With exception of certain parts that are prominently marked as being
in the Public Domain, BSD, or LGPL this Software is provided under the
Zope Public License (ZPL) Version 2.1.

Copyright (c) 2009 - 2013 by the mingw-w64 project

See the AUTHORS file for the list of contributors to the mingw-w64 project.

This license has been certified as open source. It has also been designated
as GPL compatible by the Free Software Foundation (FSF).

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

   1. Redistributions in source code must retain the accompanying copyright
      notice, this list of conditions, and the following disclaimer.
   2. Redistributions in binary form must reproduce the accompanying
      copyright notice, this list of conditions, and the following disclaimer
      in the documentation and/or other materials provided with the
      distribution.
   3. Names of the copyright holders must not be used to endorse or promote
      products derived from this software without prior written permission
      from the copyright holders.
   4. The right to distribute this software or to use it for any purpose does
      not give you the right to use Servicemarks (sm) or Trademarks (tm) of
      the copyright holders.  Use of them is covered by separate agreement
      with the copyright holders.
   5. If any files are modified, you must cause the modified files to carry
      prominent notices stating that you changed the files and the date of
      any change.

Disclaimer

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS ``AS IS'' AND ANY EXPRESSED
OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES
OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO
EVENT SHALL THE COPYRIGHT HOLDERS BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, 
OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF
LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING
NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE,
EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```
