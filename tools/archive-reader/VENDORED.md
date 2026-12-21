# Archive reader: vendored libarchive, zlib, bzip2 and liblzma

`ccs-archive-reader.exe` is the read-only 7-Zip and RAR reader of Find Games on This Computer (`tools/companion/discovery.py`). It is
this folder's own `reader.c` (GPL-3.0-or-later) compiled together with parts of four pinned upstream releases, kept byte for byte in
`third_party/`. ZIP, tar, gzip, bzip2 and xz are read by the backend's own Python; the reader handles only 7-Zip and RAR.

## Sources

| Folder | Release | Download | SHA-256 of the download | License |
|---|---|---|---|---|
| `third_party/libarchive` | libarchive 3.8.11 | https://github.com/libarchive/libarchive/releases/download/v3.8.11/libarchive-3.8.11.tar.xz | `a3dc0872b1b39da34dc18ef1b944f0f11ffd37425d70ae04be679279f1cf43d2` | BSD-2-Clause (`COPYING`); `archive_blake2*`: CC0-1.0 (chosen from CC0-1.0, OpenSSL or Apache-2.0); `archive_ppmd*`: public domain |
| `third_party/zlib` | zlib 1.3.2 | https://github.com/madler/zlib/releases/download/v1.3.2/zlib-1.3.2.tar.xz | `d7a0654783a4da529d1bb793b7ad9c3318020af77667bcae35f95d0e42a792f3` | Zlib (`LICENSE`) |
| `third_party/bzip2` | bzip2 1.0.8 | https://sourceware.org/pub/bzip2/bzip2-1.0.8.tar.gz | `ab5a03176ee106d3f0fa90e381da478ddae405918153cca248e682cd0c4a2269` | bzip2-1.0.6 (`LICENSE`) |
| `third_party/xz` | xz 5.8.5 (liblzma) | https://github.com/tukaani-project/xz/releases/download/v5.8.5/xz-5.8.5.tar.xz | `753b33d20371fc0765e202763ef7771000b255fcb0b73951cf8c2baa86be47d2` | liblzma: 0BSD (`COPYING`, `COPYING.0BSD`) |

How each download was checked: the libarchive, zlib and xz archives against the SHA-256 digest GitHub publishes for the release asset;
bzip2 against the SHA-512 sum published at https://sourceware.org/pub/bzip2/sha512.sum. Each project also publishes a signature
(`.asc` or `.sig` beside the download); those signatures were not checked, because the signing keys were not obtained from an
independent source.

## What is kept

- Only the files the reader's build reads (`build_reader.sh` lists the compiled sources; the headers they include are kept with them)
  and each project's license texts: 140 files (libarchive 56, xz 58, zlib 16, bzip2 10). Every kept file has the same path under
  `third_party/<project>/` as under the release archive's top folder and the same bytes; nothing is patched.
- libarchive is built with its 7-Zip and RAR (1.5 to 4.x and 5) readers only: no writers, no other formats, no filters beyond "none",
  and no cryptography library. An encrypted entry or archive is reported as encrypted; no password is ever asked for or tried.
- From liblzma only the decoders 7-Zip uses: LZMA, LZMA2, delta and the branch filters (x86, PowerPC, IA-64, ARM, ARM-Thumb, ARM64,
  SPARC, RISC-V). No encoders.
- From zlib only inflate; from bzip2 its library (compression files are part of its single library source and are compiled with it).
- Two compiled libarchive files adapt code under notices of their own besides libarchive's `COPYING`: `archive_entry.c` (the
  University of California's BSD license, 1993) and `archive_windows.c` (the PostgreSQL license). `LICENSE.libarchive-adapted.txt`
  quotes both notices exactly; the installed app carries it with the other license texts.
- Configuration: the hand-written `config/libarchive-config.h` and `config/lzma/config.h` (part of this repository, GPL-3.0-or-later)
  replace the projects' configure scripts.
- `third_party/**` is stored with `-text` in `.gitattributes`, so a checkout never changes its line endings.

## Check

`python tools/archive-reader/check_vendor.py` compares every file under `third_party/` with `vendor.json` (size and SHA-256 of each,
and nothing unlisted). With `--sources <folder holding the four downloads>` it also checks each download's SHA-256 and that every kept
file is byte for byte the file at the same path in its download. The release workflow runs the offline check before it builds the
reader.

## Build

`build_reader.sh <out dir> [windows|windows-arm64]` compiles with the project's pinned zig toolchain (the one the game player uses,
`tools/console-simulator/scripts/wsl_setup.sh`), on Linux or inside WSL. The build is reproducible: the release workflow builds the
reader twice in different folders and requires the two files to be identical. The Windows app ships the x86-64 build only (its
backend is an x86-64 program on every Windows edition); `windows-arm64` is a build check. The installed app carries the reader in
`_internal\archive-reader\` with the license texts above in `_internal\archive-reader\licenses\`.

## Updating a project

Download the new release into a scratch folder, check it against its published digest, copy the files the build reads (same paths),
then run `check_vendor.py --sources <scratch folder> --record` and update the table above, `vendor.json`'s source entry and
THIRD_PARTY_NOTICES.md.
