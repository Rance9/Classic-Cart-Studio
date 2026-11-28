# The CCSGAME record (version 1)

Status: version 1 of the byte layout below has been reviewed and accepted. The identity rules it carries are settled. No game carries
the record yet; a game's author adds it to their own game. Any later change to this layout is a new record version, never an edit of
version 1.

A CCSGAME record is 64 bytes a game's author may place in the game's program ROM so that the game file itself states its permanent
identity. It is **data only**: the game never calls it, the player only reads it before the game starts, and it is not a channel between
the game and anything outside the emulated NES. A game without a record is fully supported; its package's permanent IDs and its exact
ROM digest identify it.

## Where it is

- Inside PRG ROM only: the bytes after the 16-byte iNES header and the 512-byte trainer (when the header says there is one), for the PRG
  length the header states (iNES or NES 2.0; the NES 2.0 exponent size form is not read).
- At an offset that is a multiple of 64 from the start of PRG ROM (an assembler's `.align 64` in the bank that holds it).
- The player looks at every such boundary for the 8-byte magic. A game file may have at most one record.

## Layout

All integers are little-endian (the 6502's own order). UUIDs are 16 bytes in the RFC 9562 byte order (the order of the hex digits in
the usual text form, e.g. `8f0c...` stores `0x8F` first).

| Offset | Size | Field | Value |
|---|---|---|---|
| 0x00 | 8 | magic | `43 43 53 47 41 4D 45 1A` ("CCSGAME" then 0x1A) |
| 0x08 | 1 | record version | 1 |
| 0x09 | 1 | record length | 64 |
| 0x0A | 1 | region | 1 North America, 2 Europe, 3 Japan, 4 Australia, 5 World (one release for every region) |
| 0x0B | 1 | TV system | 1 NTSC, 2 PAL, 3 Dendy |
| 0x0C | 2 | cartridge save layout | 0-65535: the version of the game's own battery-save format |
| 0x0E | 2 | flags | 0 in version 1 (any other value: refused) |
| 0x10 | 16 | permanent game ID | the regional game identity (UUID) |
| 0x20 | 16 | save family ID | the save family (UUID); never equal to the game ID |
| 0x30 | 4 | build number | the author's own build counter: informational, never identity |
| 0x34 | 8 | reserved | all zero in version 1 (anything else: refused) |
| 0x3C | 4 | CRC-32 | IEEE 802.3 CRC-32 (reflected, initial 0xFFFFFFFF, final XOR 0xFFFFFFFF) of bytes 0x00-0x3B; its standard check value: the ASCII bytes "123456789" give 0xCBF43926 |

## How it is checked (before the game starts, before any save is read or written)

1. Look at each 64-byte boundary of PRG ROM for the magic.
2. A magic whose version is not 1, whose length is not 64, whose CRC-32 does not match, whose flags or reserved bytes are not zero, or
   whose region, TV system or UUIDs are not valid makes the whole package refused, with a plain reason. It is never skipped or guessed.
3. Two valid records: refused.
4. The package states `"ccsgame": "present"` or `"absent"`. Present but not found, or found but declared absent: refused.
5. A found record must agree with its package: game ID, save family ID, region, TV system and cartridge save layout. Any difference:
   refused. The build number is not compared.

## Identity rules it carries (settled)

- Each regional release is its own game identity and its own save family. Different regions never share progress because titles or save
  sizes match.
- Revisions within a region may share a save family and compatible cartridge saves; the cartridge save layout says when they are
  compatible. A revision does not become a different game because its ROM digest changed.
- IDs are assigned once when a game is first packaged and never regenerated. A display name, file name, Steam App ID or checksum is never
  a permanent game identity.

## Why these choices

- Fixed 64-byte boundary: cheap to find, and a false match needs the 8-byte magic and a matching CRC-32 at an aligned offset.
- Little-endian: what 6502 code and its assemblers write naturally.
- CRC-32 rather than a cryptographic hash: the record protects against damage and accidents, not against a deliberately edited game file
  (the package's SHA-256 of the whole ROM does that).
- Flags and reserved bytes must be zero, so a later version can use them without an older player misreading them.
