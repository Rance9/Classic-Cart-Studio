#!/usr/bin/env bash
# Build the Steam helper with the project's pinned zig (inside WSL on Windows; the same toolchain as the game player).
#   build.sh <out dir> standin     ccs-steam-helper-standin.exe: the TEST STAND-IN (scripted, no Steam); for tests only, never shipped
#   build.sh <out dir> steam       ccs-steam-helper.exe: the real helper. Needs the Steamworks SDK, which each builder obtains from Valve
#                                  under Valve's terms; it is never part of this repository. STEAMWORKS_SDK names the SDK's "sdk" folder
#                                  (the one holding public/steam and redistributable_bin/win64). The result needs steam_api64.dll from
#                                  that SDK's redistributable_bin/win64 beside it.
# Copyright (c) 2026 Rance9. MIT License (LICENSE).
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"; OUT="${1:?out dir}"; WHAT="${2:?standin or steam}"
TC="${CCS_SIM_TOOLCHAIN:-$HOME/.cache/ccs-sim/toolchain}"; ZIG="$TC/zig/zig"
[ -x "$ZIG" ] || { echo "zig not installed at $ZIG: run tools/console-simulator/scripts/wsl_setup.sh first"; exit 2; }
mkdir -p "$OUT"; S="$HERE/src"
FLAGS="-target x86_64-windows-gnu -O2 -Wall -Wextra -Wno-unused-parameter"
LIBS="-lkernel32 -lwinmm -Wl,--subsystem,windows"   # a Windows program with no console: nothing appears on screen
case "$WHAT" in
  standin)
    "$ZIG" cc $FLAGS -std=c11 -o "$OUT/ccs-steam-helper-standin.exe" "$S/helper.c" "$S/backend_standin.c" $LIBS ;;
  steam)
    SDK="${STEAMWORKS_SDK:?STEAMWORKS_SDK must name the Steamworks SDK folder}"
    [ -f "$SDK/public/steam/steam_api_flat.h" ] || { echo "no Steamworks SDK headers at $SDK/public/steam"; exit 2; }
    [ -f "$SDK/redistributable_bin/win64/steam_api64.lib" ] || { echo "no steam_api64.lib at $SDK/redistributable_bin/win64"; exit 2; }
    "$ZIG" cc $FLAGS -std=c11 -c "$S/helper.c" -o "$OUT/helper.o"
    "$ZIG" c++ $FLAGS -std=c++17 -fno-exceptions -fno-rtti -I"$SDK/public" -I"$S" -c "$S/backend_steam.cpp" -o "$OUT/backend_steam.o"
    "$ZIG" c++ $FLAGS -o "$OUT/ccs-steam-helper.exe" "$OUT/helper.o" "$OUT/backend_steam.o" "$SDK/redistributable_bin/win64/steam_api64.lib" $LIBS
    rm -f "$OUT/helper.o" "$OUT/backend_steam.o" ;;
  *) echo "build.sh: unknown target $WHAT"; exit 2 ;;
esac
echo "built $WHAT into $OUT"
