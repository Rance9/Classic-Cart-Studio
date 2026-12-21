r"""An SNES game in the shared player (tools/player/core/gp_session.c with Beetle Supafaust, tools/player/core/gp_snes.cpp), on the
headless player (host_headless.c: INJECTED logical controller events and virtual time; no window, no sound device, nothing here is a
hardware test). The game file is a small SNES program written here (65816 code, not a game): every frame it adds the buttons the
controller holds to two bytes of its battery memory and shows them as the background color. Checked:
  starts      a session naming the SNES system starts the SNES core; frames run and pictures are presented
  buttons     X, Y, L and R (and A, B, SELECT, START, the D-pad) reach the SNES game from the keyboard keys and an injected controller
  cartridge   the battery memory is written to the game's cart.sav at exit and read back at the next start (the program keeps what it
              found), keyed by the game's content (the SHA-256 without a copier header)
  copier      the same game with a 512-byte copier header in front plays as the same game (same saves)
  chips       a game whose header names a chip this player does not run is refused before it starts, with the chip named
  system      a session naming a game system this player does not have lists the game as unavailable
  python test_snes_play.py --headless <ccs-player-headless.exe> --fonts <player fonts folder> [--keep <folder>]    Exit 0 = PASS."""
from __future__ import annotations
import argparse, hashlib, json, os, shutil, subprocess, sys, tempfile

ap = argparse.ArgumentParser(); ap.add_argument("--headless", required=True); ap.add_argument("--fonts", required=True); ap.add_argument("--keep")
A = ap.parse_args()
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{'PASS' if v else 'FAIL'} {k}" + (f"  ({str(n)[:400]})" if n and not v else ""), flush=True)


def program() -> bytes:
    """65816 code at $8000 (emulation mode): battery memory $70:0010 = $A5 marks it as set up (else $70:0000-0001 are cleared first);
    then every frame, after the automatic controller read: $70:0000 |= $4218 (A X L R), $70:0001 |= $4219 (B Y SELECT START and the
    D-pad), and the background color = the buttons held now."""
    c = bytearray()
    c += bytes([0x78])                                   # sei
    c += bytes([0xA9, 0x01, 0x8D, 0x00, 0x42])           # lda #$01 ; sta $4200   (automatic controller read, no NMI)
    c += bytes([0xA9, 0x0F, 0x8D, 0x00, 0x21])           # lda #$0F ; sta $2100   (screen on)
    c += bytes([0xAF, 0x10, 0x00, 0x70])                 # lda $700010
    c += bytes([0xC9, 0xA5])                             # cmp #$A5
    clear = bytes([0xA9, 0x00, 0x8F, 0x00, 0x00, 0x70, 0x8F, 0x01, 0x00, 0x70, 0xA9, 0xA5, 0x8F, 0x10, 0x00, 0x70])
    c += bytes([0xF0, len(clear)]) + clear               # beq +n ; (clear both bytes, write the mark)
    loop = 0x8000 + len(c)
    body = bytearray()
    body += bytes([0xAD, 0x12, 0x42, 0x29, 0x01])        # lda $4212 ; and #$01
    body += bytes([0xD0, 0x100 - 7])                     # bne loop  (the automatic read is still busy)
    body += bytes([0xAF, 0x00, 0x00, 0x70, 0x0D, 0x18, 0x42, 0x8F, 0x00, 0x00, 0x70])   # $700000 |= $4218
    body += bytes([0xAF, 0x01, 0x00, 0x70, 0x0D, 0x19, 0x42, 0x8F, 0x01, 0x00, 0x70])   # $700001 |= $4219
    body += bytes([0x9C, 0x21, 0x21, 0xAD, 0x18, 0x42, 0x8D, 0x22, 0x21, 0xAD, 0x19, 0x42, 0x29, 0x7F, 0x8D, 0x22, 0x21])   # color 0
    body += bytes([0x4C, loop & 0xFF, loop >> 8])        # jmp loop
    return bytes(c + body)


def game(chip_type: int = 0x02, sub: int = 0x00, title: str = "CCS SNES TEST") -> bytes:
    rom = bytearray(b"\xFF" * 0x8000); code = program(); rom[0:len(code)] = code
    h = 0x7FC0; rom[h:h + 21] = title.encode().ljust(21)
    rom[0x7FBF] = sub; rom[h + 0x15] = 0x20; rom[h + 0x16] = chip_type; rom[h + 0x17] = 0x05; rom[h + 0x18] = 0x01; rom[h + 0x19] = 0x01; rom[h + 0x1A] = 0x00; rom[h + 0x1B] = 0x00
    rom[0x7FFC:0x7FFE] = b"\x00\x80"; rom[0x7FEA:0x7FEC] = b"\x00\x80"   # reset; NMI (unused)
    rom[0x7FDC:0x7FE0] = b"\xFF\xFF\x00\x00"; s = sum(rom) & 0xFFFF; rom[0x7FDC:0x7FE0] = bytes([(s ^ 0xFFFF) & 0xFF, (s ^ 0xFFFF) >> 8, s & 0xFF, s >> 8])
    return bytes(rom)


T = A.keep or tempfile.mkdtemp(prefix="ccs-snes-play-"); os.makedirs(T, exist_ok=True)
rom = game(); rp = os.path.join(T, "game.sfc"); open(rp, "wb").write(rom); cs = hashlib.sha256(rom).hexdigest()
saves = os.path.join(T, "saves"); shutil.rmtree(saves, ignore_errors=True)


def run(tag: str, script: list[str], rom_path: str = rp, sha: str = cs, system: str = "snes") -> dict:
    d = os.path.join(T, tag); shutil.rmtree(d, ignore_errors=True); os.makedirs(os.path.join(d, "scratch"))
    s = {"schema": "ccs-play-session/1", "mode": "direct", "saves_root": saves, "fonts_dir": A.fonts, "scratch_dir": os.path.join(d, "scratch"),
         "result_path": os.path.join(d, "result.json"), "settings_path": os.path.join(d, "player-settings.json"), "display_path": os.path.join(d, "player-display.json"),
         "game_settings_dir": os.path.join(d, "game-settings"), "studio_pid": 0, "direct_id": "g1", "home": {"pack": "", "state_dir": ""},
         "games": [{"id": "g1", "title": "SNES Test", "version_label": "", "rom": rom_path, "header_hex": "", "content_sha256": sha, "system": system}]}
    sp = os.path.join(d, "session.json"); json.dump(s, open(sp, "w", encoding="utf-8"))
    scr = os.path.join(d, "script.txt"); open(scr, "w").write("\n".join(script) + "\n"); tr = os.path.join(d, "trace.jsonl")
    r = subprocess.run([A.headless, "--session", sp, "--trace", tr, "--script", scr, "--shots", d], capture_output=True, text=True, timeout=600)
    ev = [json.loads(l) for l in open(tr, encoding="utf-8") if l.strip()] if os.path.exists(tr) else []
    res = None
    try: res = json.load(open(os.path.join(d, "result.json"), encoding="utf-8"))
    except (OSError, ValueError): pass
    return {"rc": r.returncode, "err": r.stderr[-800:], "ev": ev, "result": res, "dir": d}


def evs(o, name): return [e for e in o["ev"] if e.get("ev") == name]
def cart() -> bytes:
    p = os.path.join(saves, cs, "cart.sav"); return open(p, "rb").read() if os.path.exists(p) else b""


START = ["500 press p1 a", "600 release p1 a"]   # Start New Game
EXIT = ["9000 esc", "9200 press p1 down", "9250 release p1 down", "9400 press p1 down", "9450 release p1 down", "9600 press p1 a", "9650 release p1 a"]   # Game Menu > Exit Without Saving (the battery save is still written)

# 1: X, L and R from the keyboard's keys as the player maps them (gp_settings.c: X V, Y C, L Q, R E), then Y
o = run("first", START + ["2000 press p1 x", "2100 release p1 x", "2300 press p1 l", "2400 release p1 l", "2600 press p1 r", "2700 release p1 r",
                          "3000 press p1 y", "3500 shot held_y", "3600 release p1 y"] + EXIT)
ok("snes_session_ran_and_ended", o["rc"] == 0 and o["result"] is not None, (o["rc"], o["err"], o["result"]))
st = evs(o, "game_start"); ok("snes_game_started", st and st[0].get("state_size", 0) > 0, st[:1])
gi = evs(o, "game_input"); got = {e["button"] for e in gi if e.get("down")}
ok("x_y_l_r_reach_the_game", {"x", "y", "l", "r"} <= got, sorted(got))
sec = evs(o, "second"); ok("snes_frames_ran", sec and sec[-1].get("frames", 0) > 100, sec[-1:])
ok("snes_sound_produced", any(e.get("audio_frames", 0) > 0 for e in sec), sec[-2:])
c1 = cart(); ok("cart_save_written_at_exit", len(c1) >= 2, len(c1))
ok("battery_memory_has_x_l_r", len(c1) >= 2 and (c1[0] & 0x70) == 0x70 and (c1[1] & 0x40) == 0x40 and (c1[0] & 0x80) == 0, c1[:2].hex())
shot = os.path.join(o["dir"], "held_y.ppm"); ok("picture_presented", os.path.exists(shot) and os.path.getsize(shot) > 1000)

# 2: the next start reads the battery save back (the program keeps what it found) and adds A and B
o2 = run("second", START + ["2000 press p1 a", "2100 release p1 a", "2300 press p1 b", "2400 release p1 b"] + EXIT)
c2 = cart(); ok("battery_save_read_back_and_kept", len(c2) >= 2 and (c2[0] & 0xF0) == 0xF0 and (c2[1] & 0xC0) == 0xC0, (c2[:2].hex(), o2["err"]))

# 3: the same game with a 512-byte copier header in front: the same game (its saves)
hp = os.path.join(T, "game-copier.smc"); open(hp, "wb").write(bytes(512) + rom)
o3 = run("copier", START + ["2000 press p1 start", "2100 release p1 start"] + EXIT, rom_path=hp)
c3 = cart(); ok("copier_header_plays_as_the_same_game", o3["rc"] == 0 and evs(o3, "game_start") and len(c3) >= 2 and (c3[1] & 0x10) and (c3[0] & 0xF0) == 0xF0, (o3["err"], c3[:2].hex()))

# 4: a save state: Game Menu > Save to a Slot > slot 1, then Exit Game; the next start's first choice (Load Last Used) continues from it
o6 = run("state_save", START + ["2000 press p1 r", "2100 release p1 r", "3000 esc", "3200 press p1 down", "3250 release p1 down", "3400 press p1 a", "3450 release p1 a",
                                "3600 press p1 a", "3650 release p1 a", "4000 press p1 down", "4050 release p1 down", "4200 press p1 down", "4250 release p1 down",
                                "4400 press p1 a", "4450 release p1 a"])   # the saved message: Keep Playing, Name This Slot, Exit Game
gd = os.path.join(saves, cs); states = [f for f in os.listdir(gd) if f.startswith("slot1")] if os.path.isdir(gd) else []
hdr = b"".join(open(os.path.join(gd, f), "rb").read()[:4096] for f in states)
ok("snes_state_saved_with_its_core", o6["rc"] == 0 and states and b"supafaust" in hdr and b"642d1d1b" in hdr, (states, o6["err"], hdr[:300]))
EXIT_LOADABLE = ["9000 esc", "9200 press p1 down", "9250 release p1 down", "9400 press p1 down", "9450 release p1 down", "9600 press p1 down", "9650 release p1 down",
                 "9800 press p1 a", "9850 release p1 a"]   # with a slot saved, Load a Save Slot is enabled: Exit Without Saving is the fourth choice
o7 = run("state_load", START + ["3000 press p1 x", "3100 release p1 x"] + EXIT_LOADABLE)
played = [e for e in evs(o7, "state") if e.get("to") == 2]; sm = evs(o7, "start_menu"); failed = "cannot_load" in json.dumps(o7["ev"]) or "could not" in json.dumps(o7["ev"]).lower()
ok("snes_state_loaded_and_played", o7["rc"] == 0 and sm and sm[0].get("last_slot") == 1 and played and evs(o7, "second") and not failed, (o7["err"], sm[:1], o7["ev"][-8:]))   # Load Last Used (slot 1) is the start screen's highlighted choice

# 5: a chip this player does not run (SPC7110: chip type $F9, subtype $00 at $FFBF): refused before it starts, the chip named
crom = game(0xF9, 0x00, "CCS CHIP TEST"); cp = os.path.join(T, "chip.sfc"); open(cp, "wb").write(crom)
o4 = run("chip", START + EXIT, rom_path=cp, sha=hashlib.sha256(crom).hexdigest())
words = json.dumps(o4["ev"]) + json.dumps(o4["result"] or {})
ok("unsupported_chip_refused_and_named", not evs(o4, "game_start") and "SPC7110" in words, words[-600:])

# 6: a game system this player does not have: the game is unavailable (never started)
o5 = run("system", START + EXIT, system="n64")
ok("unknown_system_not_started", not evs(o5, "game_start"), o5["ev"][-5:])

n = sum(1 for _, v in checks if v); print(f"RESULT: {'PASS' if n == len(checks) else 'FAIL'} ({n}/{len(checks)} checks)")
if not A.keep: shutil.rmtree(T, ignore_errors=True)
sys.exit(0 if n == len(checks) else 1)
