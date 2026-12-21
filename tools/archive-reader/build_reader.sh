#!/bin/bash
# Build Classic Cart Studio's archive reader (ccs-archive-reader.exe, the 7-Zip and RAR reader of the ROM discovery) with the project's
# pinned zig toolchain (inside WSL or on the release workflow's Linux runner; the same toolchain as the game player).
#   build_reader.sh <out dir> [targets]      targets: windows (x86_64, the one the Windows app ships; the app's backend is an x64
#                                            program on every Windows edition), windows-arm64 (aarch64: a build check only)
# Every source is a vendored, byte-exact file from a pinned release (VENDORED.md, check_vendor.py) or this folder's own reader.c and
# hand-written configuration headers (config/). The sources are copied to a Linux folder first (compiling through /mnt/c is slow).
set -uo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"; OUT="${1:?out dir}"; TARGETS="${2:-windows}"
TC="${CCS_SIM_TOOLCHAIN:-$HOME/.cache/ccs-sim/toolchain}"; ZIG="$TC/zig/zig"; W="${CCS_READER_WORK:-$HOME/.cache/ccs-reader-build}"
[ -x "$ZIG" ] || { echo "zig not installed at $ZIG: run tools/console-simulator/scripts/wsl_setup.sh first"; exit 2; }
mkdir -p "$W/src" "$OUT"
rsync -a --delete --checksum --exclude '__pycache__' "$HERE/" "$W/src/" || { echo "copy failed"; exit 2; }
S="$W/src"; T="${CCS_READER_THIRD_PARTY:-$S/third_party}"
LA="$T/libarchive/libarchive"; ZL="$T/zlib"; BZ="$T/bzip2"; XZ="$T/xz/src"
LA_SRC="archive_acl.c archive_check_magic.c archive_cryptor.c archive_entry.c archive_entry_sparse.c archive_entry_xattr.c archive_hmac.c
 archive_ppmd7.c archive_ppmd8.c archive_blake2s_ref.c archive_blake2sp_ref.c archive_read.c archive_read_add_passphrase.c
 archive_read_open_filename.c archive_read_set_options.c archive_options.c archive_read_support_filter_none.c
 archive_read_support_format_7zip.c archive_read_support_format_rar.c archive_read_support_format_rar5.c archive_string.c
 archive_string_sprintf.c archive_util.c archive_virtual.c archive_windows.c archive_time.c archive_random.c archive_version_details.c archive_crc32.c"
ZL_SRC="adler32.c crc32.c inffast.c inflate.c inftrees.c zutil.c"
BZ_SRC="bzlib.c blocksort.c compress.c crctable.c decompress.c huffman.c randtable.c"
XZ_SRC="liblzma/common/common.c liblzma/common/filter_common.c liblzma/common/filter_decoder.c liblzma/common/filter_flags_decoder.c
 liblzma/common/vli_decoder.c liblzma/common/vli_size.c liblzma/lz/lz_decoder.c liblzma/lzma/lzma_decoder.c liblzma/lzma/lzma2_decoder.c
 liblzma/delta/delta_common.c liblzma/delta/delta_decoder.c liblzma/simple/simple_coder.c liblzma/simple/simple_decoder.c
 liblzma/simple/x86.c liblzma/simple/powerpc.c liblzma/simple/ia64.c liblzma/simple/arm.c liblzma/simple/armthumb.c liblzma/simple/arm64.c
 liblzma/simple/sparc.c liblzma/simple/riscv.c"
CFLAGS="-O2 -std=gnu11 -fno-strict-aliasing -ffp-contract=off -w -ffile-prefix-map=$S=archive-reader"
rc=0
group() {   # object folder, flags file, source folder, sources...: compiled 8 at a time
  local od="$1" rsp="$2" sd="$3"; shift 3
  printf '%s\n' "$@" | xargs -P 8 -I{} sh -c 'o="'"$od"'/$(echo "{}" | tr / _)"; "'"$ZIG"'" cc @"'"$rsp"'" -c "'"$sd"'/{}" -o "${o%.c}.o" 2>>"'"$od"'.log"' || return 1; }
build() {   # name, target flags, output
  local name="$1" tf="$2" exe="$3"; local d="$W/$name"; rm -rf "$d"; mkdir -p "$d/zl" "$d/bz" "$d/xz" "$d/la"
  echo "== $exe"
  printf '%s\n' $tf $CFLAGS "-I$ZL" > "$d/zl.rsp"
  printf '%s\n' $tf $CFLAGS "-I$BZ" > "$d/bz.rsp"
  printf '%s\n' $tf $CFLAGS -DHAVE_CONFIG_H "-I$S/config/lzma" "-I$XZ/liblzma/api" "-I$XZ/liblzma/common" "-I$XZ/liblzma/check" "-I$XZ/liblzma/lz" \
    "-I$XZ/liblzma/rangecoder" "-I$XZ/liblzma/lzma" "-I$XZ/liblzma/delta" "-I$XZ/liblzma/simple" "-I$XZ/common" > "$d/xz.rsp"
  printf '%s\n' '-DPLATFORM_CONFIG_H=\"libarchive-config.h\"' "-I$S/config" "-I$LA" "-I$ZL" "-I$BZ" "-I$XZ/liblzma/api" > "$d/la-inc.rsp"
  { printf '%s\n' $tf $CFLAGS; cat "$d/la-inc.rsp"; } > "$d/la.rsp"
  group "$d/zl" "$d/zl.rsp" "$ZL" $ZL_SRC || { echo "FAILED: zlib"; tail -20 "$d/zl.log"; rc=1; return; }
  group "$d/bz" "$d/bz.rsp" "$BZ" $BZ_SRC || { echo "FAILED: bzip2"; tail -20 "$d/bz.log"; rc=1; return; }
  group "$d/xz" "$d/xz.rsp" "$XZ" $XZ_SRC || { echo "FAILED: liblzma"; tail -20 "$d/xz.log"; rc=1; return; }
  group "$d/la" "$d/la.rsp" "$LA" $LA_SRC || { echo "FAILED: libarchive"; tail -20 "$d/la.log"; rc=1; return; }
  { printf '%s\n' $tf -O2 -std=gnu11 -Wall -Wextra -Wno-unused-parameter "-ffile-prefix-map=$S=archive-reader"; cat "$d/la-inc.rsp"; } > "$d/reader.rsp"
  # -s: no debug directory, which also leaves out the link time and the debug-file identifier, so a rebuild is byte-identical
  if "$ZIG" cc @"$d/reader.rsp" -s -o "$OUT/$exe" "$S/reader.c" "$d"/zl/*.o "$d"/bz/*.o "$d"/xz/*.o "$d"/la/*.o -lshell32 -lbcrypt -ladvapi32 > "$d/link.log" 2>&1
  then echo "ok: $OUT/$exe ($(stat -c %s "$OUT/$exe") bytes, sha256 $(sha256sum "$OUT/$exe" | cut -c1-16))"; else echo "FAILED: $exe"; tail -30 "$d/link.log"; rc=1; fi; }
for t in $TARGETS; do case "$t" in
  windows) build win "-target x86_64-windows-gnu" ccs-archive-reader.exe ;;
  windows-arm64) build winarm "-target aarch64-windows-gnu" ccs-archive-reader-arm64.exe ;;
  *) echo "unknown target $t"; rc=1 ;; esac; done
exit $rc
