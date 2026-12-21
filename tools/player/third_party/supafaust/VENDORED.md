# Beetle Supafaust (libretro supafaust), vendored

- Upstream: https://github.com/libretro/supafaust (the libretro port of Mednafen's snes_faust module, by the Mednafen Team)
- Commit: `642d1d1b6684aa7e306a02a89885f3f5456a5157` (2026-08-23). Source: GitHub's source archive of that commit,
  https://codeload.github.com/libretro/supafaust/tar.gz/642d1d1b6684aa7e306a02a89885f3f5456a5157 (as downloaded: 138 files, SHA-256
  `257b3e3d5c6a1db16b9fe8d3b6fff956732df7d8c8b0a4865ca6d6534fc9145c`; the archive's own comment names the commit).
- Copied: `mednafen/` (125 files), `libretro.cpp`, `libretro.h`, `COPYING` (GNU GPL version 2 text), `README`, `README.md`,
  `Makefile.common` (its source list is the one tools/player/scripts/build_player.sh compiles). Not copied: `jni/` (Android build),
  `Makefile`, `link.T`, `.gitlab-ci.yml`, `.gitignore`, `.editorconfig`.
- Patches: one, in `patches/` (a git format-patch mailbox file, applied to the upstream commit above; stored byte for byte,
  .gitattributes `-text`). It changes one file, `libretro.cpp`:
  - `0001-Honor-the-supafaust_renderer-option.patch`, SHA-256
    `677aafdbc4cb7a7ceb9bfa93501e3b7f91725be8abdfb55a7be4d385ee3c3053`: `retro_load_game` set `snes_faust.renderer` to "mt" after the
    frontend's `supafaust_renderer` option had been applied, so the option (README.md: "st" disables the multithreaded PPU renderer)
    had no effect. The value from the option is now kept; its default stays "mt". The browser player has no threads and asks for "st".
- Core build identity: `642d1d1b+patches.8eee8d29` (`tools/player/core/gp.h` GP_SNES_CORE_BUILD, written into every SNES save
  state's header as `core_build`). `8eee8d29` is the first 8 hex digits of the SHA-256 of the patch's SHA-256 value followed by a
  newline. SNES save states keep the identity `642d1d1b` (GP_SNES_CORE_VERSION): the patch does not change save-state data.
- Every other file is byte-identical to the upstream commit (the archive has no CRLF text files). Added here: this file and `patches/`.
- Check: `python tools/player/scripts/check_supafaust_vendor.py --upstream <the source archive above>` compares every file with the
  upstream commit (and `libretro.cpp` with the base plus the patch), the patch file with its SHA-256 here, the left-out parts with the
  list above, and gp.h's SNES core build identity with the series; it exits 0 only when all of them match.

## Licenses of the compiled files

- The Mednafen sources carry the GNU GPL "version 2 of the License, or (at your option) any later version" notice (98 files); no
  file says version 2 only. Files with no notice of their own (`libretro.cpp`, `mednafen/config.h`, `types.h`, `video.h`, some other
  headers and the include files of the resampler and PPU) are part of the same work and covered by its `COPYING` (GNU GPL version 2;
  with no version stated for those files, GPL section 9 allows any version). Classic Cart Studio is GPL-3.0-or-later, so the combined
  player is distributed under GPL version 3.
- `libretro.h`: the libretro API header, the RetroArch team's MIT permission notice in the file.

## Firmware and chip data

No console or cartridge-chip firmware is included, and none is read at run time:

- The SPC700 sound CPU's boot program (IPL) is emulated at a high level (`MDFN_SNES_FAUST_SPC700_IPL_HLE`, `snes_faust/apu.cpp`);
  no IPL image is in the sources.
- DSP-1 is emulated at a high level (`snes_faust/cart/dsp1.cpp`). Its data table `cart/dsp1-datarom-synth.h` (1,024 values) is
  synthesized: upstream generates it from formulas (`SynthDataROM`, kept in the file under `#if 0`), and the table's reciprocal,
  square-root and cosine sections were checked against those formulas (within 2 units).
- CX4's data table (`cart/cx4.cpp`, 1,024 values) is computed at start from the formulas in that file (reciprocal, square root, sine,
  arcsine, tangent, cosine).
- DSP-2, the Super FX, the SA-1 and the S-DD1 are emulated in code. Games needing other chips (DSP-3, DSP-4, OBC1, SPC7110, ST010/ST011,
  ST018, Super Game Boy, BS-X) are refused by the player before they start (`tools/player/core/gp_snes.cpp`
  gp_snes_chip_unsupported, following the core's own detection in `cart.cpp`).

## Builds

Compiled with `-std=c++11 -fsigned-char -fwrapv -fno-strict-aliasing -DLSB_FIRST -DPSS_STYLE=1 -D__LIBRETRO__ -DNDEBUG`, with every
`retro_*` function renamed to `gp_snes_retro_*` (`tools/player/core/gp_snes_rename.h`, so FCEUmm's libretro functions and these live in
one program), and reached only through `tools/player/core/gp_snes.cpp`. The same sources build every target of
tools/player/scripts/build_player.sh: the Windows player `ccs-player.exe` (Windows x64; Windows on Arm runs it through its x64
emulation), the console players (Cortex-A7, the NES and SNES Classic), and the browser player `ccs-player.wasm` (no threads: a
single-thread stand-in for Mednafen's threading, `tools/player/core/gp_snes_wasm.cpp`).
