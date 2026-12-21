"""A Super NES game file as the console's game player reads it, on this computer: its cartridge image, its game identity and whether the
player runs it. The same rules as tools/player/core/gp_util.c (gp_rom_load) and tools/player/core/gp_snes.cpp (gp_snes_chip_unsupported),
so a package never sends a game the player would refuse and the review can say so before anything is written.
Copyright (C) 2026 Rance9, GPL-3.0-or-later.
  image(b)             the cartridge image: the file without a copier's 512-byte header (a size 512 more than a multiple of 1,024)
  content_sha256(b)    the game identity: SHA-256 of the cartridge image (what the player checks before it starts the game)
  refusal(b)           None when the player runs the file, else (code, chip): "size" (smaller than 32 KB or larger than 8 MB, or a file the
                       player does not read, over 16 MB) or "chip" with the coprocessor the player's core cannot run without its chip program"""
from __future__ import annotations
import hashlib

MIN_IMAGE = 0x8000; MAX_IMAGE = 0x800000; MAX_FILE = 16 << 20   # gp_rom_load: the image's bounds, and gp_read_file's limit for the file
UNSUPPORTED_CHIPS = ("DSP-3", "DSP-4", "OBC1", "SPC7110", "ST010/ST011", "ST018", "Super Game Boy / BS-X")   # gp_snes_chip_unsupported's names

def image(b: bytes) -> bytes:
    return b[512:] if len(b) % 1024 == 512 else b

def content_sha256(b: bytes) -> str:
    return hashlib.sha256(image(b)).hexdigest()

def _rd16(r: bytes | bytearray, i: int) -> int: return r[i] | r[i + 1] << 8

def chip_unsupported(rom: bytes) -> str | None:
    """the cartridge chip the core would detect and cannot run (gp_snes_chip_unsupported, line for line: Supafaust's CART_Init on a copy of the
    image padded to 8 MiB as the core pads it), else None"""
    size = len(rom); MAX = 8192 * 1024
    if size < 0x8000 or size > MAX: return None
    R = bytearray(MAX); R[:size] = rom
    s, i = size, 0
    while s < MAX:
        if s & (1 << i): R[s:s + (1 << i)] = R[s - (1 << i):s]; s += 1 << i
        i += 1
    NONE, LOROM, HIROM, EXLOROM, EXHIROM = range(5)
    maybe_exrom = size >= 4 * 1024 * 1024 + 32768
    rv = (_rd16(R, 0x7FFC), _rd16(R, 0xFFFC), _rd16(R, 0x407FFC), _rd16(R, 0x40FFFC))
    layout = EXHIROM if maybe_exrom and rv[3] >= 0x8000 else HIROM if rv[0] < 0x8000 and rv[1] >= 0x8000 else LOROM
    OK = ""; found = 0; chip = None
    for s in range(4):
        if found > 0: break
        t = (s & 1) * 0x8000 + (0x400000 if s & 2 else 0)
        if rv[s] < 0x8000: continue
        ram, romsz, country, speed, chipset, dev, sub = R[t + 0x7FD8], R[t + 0x7FD7], R[t + 0x7FD9], R[t + 0x7FD5], R[t + 0x7FD6], R[t + 0x7FDA], R[t + 0x7FBF]
        if romsz < 0x01 or romsz > 0x0D or ram > 0x09: continue
        if R[t + 0x7FDC] != (R[t + 0x7FDE] ^ 0xFF) or R[t + 0x7FDD] != (R[t + 0x7FDF] ^ 0xFF):
            if (speed & 0xEE) != 0x20: continue
            if chipset not in (0x02, 0x00): continue
            if country > 0x14: continue
            if found: continue
            found = -1
        else: found = 1
        if speed in (0x30, 0x20): layout = LOROM
        elif speed in (0x31, 0x21): layout = HIROM
        elif speed == 0x32: layout = EXLOROM
        elif speed == 0x35: layout = EXHIROM
        else: layout = ((EXHIROM if s & 1 else EXLOROM) if maybe_exrom and s & 2 else (HIROM if s & 1 else LOROM))
        if layout == HIROM and rv[1] < 0x8000 and rv[0] >= 0x8000: layout = LOROM
        elif layout == LOROM and rv[0] < 0x8000 and rv[1] >= 0x8000: layout = HIROM
        ln, hn = chipset & 0xF, chipset >> 4
        if 0x3 <= ln <= 0xA and ln not in (0x7, 0x8):
            if hn == 0x0:
                if layout == LOROM and ram == 0x05 and romsz == 0x0A: chip = OK                    # DSP-2
                elif layout == LOROM and ram == 0x03 and romsz == 0x0A and dev == 0xB2: chip = "DSP-3"
                elif layout == LOROM and ram == 0x00 and romsz == 0x0A and dev == 0x33: chip = "DSP-4"
                else: chip = OK                                                                     # DSP-1
            elif hn in (0x1, 0x3, 0x4): chip = OK                                                   # Super FX, SA-1, S-DD1
            elif hn == 0x2: chip = "OBC1"
            elif hn == 0xE: chip = "Super Game Boy / BS-X"
            elif hn == 0xF:
                if sub == 0x00: chip = "SPC7110"
                elif sub == 0x01: chip = "ST010/ST011"
                elif sub == 0x02: chip = "ST018"
                elif sub == 0x10: chip = OK                                                         # CX4
    return chip if chip else None

def refusal(b: bytes) -> tuple[str, str] | None:
    """None when the console's game player runs this Super NES file, else (code, detail): ("size", "") or ("chip", the chip's name)"""
    img = image(b)
    if len(b) > MAX_FILE or not MIN_IMAGE <= len(img) <= MAX_IMAGE: return ("size", "")
    c = chip_unsupported(img)
    return ("chip", c) if c else None
