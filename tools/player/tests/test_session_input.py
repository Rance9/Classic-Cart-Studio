r"""What a GAME receives from the controllers, through the shared session (tools/player/core/gp_session.c), on the headless player
(host_headless.c: INJECTED logical controller events and virtual time; no window, no sound device, nothing here is a hardware test).
The game file is an iNES file made here from a hash chain (not a game; the player runs it as one). Checked:
  immediate   SELECT and START reach the game at the next step after they are pressed, and leave it at the next step after release:
              no 100 ms withholding and no shortest press (a 16 ms tap arrives as a 16 ms press)
  together    A, B and a direction pressed in the same moment arrive in the same frame; SELECT of player 1 and START of player 2 are
              two presses, not the menu hold
  hold        SELECT + START held: both reach the game at once and the game keeps running (frames go on) while the note shows; released
              before 3 seconds, the game simply goes on; held 3 seconds, the Game Menu opens (the game pauses only then)
  no stuck    a button still held when a screen changes (the A that started the game, the B that closed the menu, SELECT + START held
              into and out of the menu, A held while the window lost focus) counts only after its release, and the game is told it was
              released; a hold carried out of the menu does not open the menu again
  python test_session_input.py --headless <ccs-player-headless.exe> --fonts <player fonts folder> [--keep <folder>]    Exit 0 = PASS."""
from __future__ import annotations
import argparse, hashlib, json, os, shutil, subprocess, sys, tempfile

ap = argparse.ArgumentParser(); ap.add_argument("--headless", required=True); ap.add_argument("--fonts", required=True); ap.add_argument("--keep")
A = ap.parse_args()
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{'PASS' if v else 'FAIL'} {k}" + (f"  ({str(n)[:400]})" if n and not v else ""), flush=True)

def game(seed: str) -> bytes:   # 32 KB of program and 8 KB of picture data from a hash chain, the reset vector into the program
    body = bytearray(); h = hashlib.sha256(("CCS-SESSION-INPUT-TEST " + seed).encode()).digest()
    while len(body) < 40960: h = hashlib.sha256(h).digest(); body += h
    body = bytearray(body[:40960]); body[0x7FFC:0x7FFE] = b"\x00\x80"
    return bytes([0x4E, 0x45, 0x53, 0x1A, 2, 1, 0, 0]) + bytes(8) + bytes(body)

T = A.keep or tempfile.mkdtemp(prefix="ccs-session-input-"); os.makedirs(T, exist_ok=True)
rom = game("one"); rp = os.path.join(T, "game.nes"); open(rp, "wb").write(rom); cs = hashlib.sha256(rom[16:]).hexdigest()

def run(tag: str, script: list[str]) -> dict:
    d = os.path.join(T, tag); shutil.rmtree(d, ignore_errors=True); os.makedirs(os.path.join(d, "scratch"))
    s = {"schema": "ccs-play-session/1", "mode": "direct", "saves_root": os.path.join(d, "saves"), "fonts_dir": A.fonts, "scratch_dir": os.path.join(d, "scratch"),
         "result_path": os.path.join(d, "result.json"), "settings_path": os.path.join(d, "player-settings.json"), "display_path": os.path.join(d, "player-display.json"),
         "game_settings_dir": os.path.join(d, "game-settings"), "studio_pid": 0, "direct_id": "g1", "home": {"pack": "", "state_dir": ""},
         "games": [{"id": "g1", "title": "Input Test", "version_label": "", "rom": rp, "header_hex": "", "content_sha256": cs}]}
    sp = os.path.join(d, "session.json"); json.dump(s, open(sp, "w", encoding="utf-8"))
    scr = os.path.join(d, "script.txt"); open(scr, "w").write("\n".join(script) + "\n"); tr = os.path.join(d, "trace.jsonl")
    r = subprocess.run([A.headless, "--session", sp, "--trace", tr, "--script", scr], capture_output=True, text=True, timeout=600)
    ev = [json.loads(l) for l in open(tr, encoding="utf-8") if l.strip()] if os.path.exists(tr) else []
    return {"rc": r.returncode, "err": r.stderr[-800:], "ev": ev}

START = ["500 press p1 a", "600 release p1 a"]   # Start New Game (the start choices' first highlighted choice with no save)
EXIT = ["30000 esc", "30200 press p1 down", "30250 release p1 down", "30400 press p1 down", "30450 release p1 down", "30600 press p1 a", "30650 release p1 a"]   # Game Menu > Exit Without Saving
out = run("main", START + [
    # immediate: a 16 ms SELECT tap, a START press
    "1000 press p1 select", "1016 release p1 select", "2000 press p1 start", "2100 release p1 start",
    # together
    "3000 press p1 a", "3000 press p1 b", "3000 press p1 right", "3200 release p1 a", "3200 release p1 b", "3200 release p1 right",
    "3500 press p1 select", "3500 press p2 start", "3700 release p1 select", "3700 release p2 start",
    # hold released after 1 s: the game goes on
    "4000 press p1 select", "4000 press p1 start", "5000 release p1 select", "5000 release p1 start",
    # hold 3 s: the menu; released in the menu; B keeps playing (B held into the game counts after release)
    "6000 press p1 select", "6000 press p1 start", "9500 release p1 select", "9500 release p1 start", "10000 press p1 b", "10100 release p1 b",
    # SELECT + START held into the menu and out of it again (Esc: Keep Playing), released later: no new menu, the game told they were released
    "11000 press p1 select", "11000 press p1 start", "14500 esc", "16000 release p1 select", "16000 release p1 start",
    # A held while the window loses focus; back, released, Keep Playing chosen with A (held into the game, counts after release)
    "17000 press p1 a", "17100 focus lost", "17500 focus gained", "17700 release p1 a", "17800 press p1 a", "17900 release p1 a",
] + EXIT)
ev = out["ev"]
ok("session_ran_and_ended", out["rc"] == 0 and any(e.get("ev") == "state" for e in ev), (out["rc"], out["err"]))
gi = [e for e in ev if e.get("ev") == "game_input"]
def first(btn, down, after, before=10**12, player=1):
    return next((e for e in gi if e["button"] == btn and e["down"] == down and e["player"] == player and after <= e["t"] < before), None)
plays = [e["t"] for e in ev if e.get("ev") == "state" and e.get("to") == 2]
ok("start_a_never_reaches_the_game", not any(e["button"] == "a" and e["t"] < 1000 for e in gi), [e for e in gi if e["t"] < 1000])
s1, s0 = first("select", 1, 1000, 1100), first("select", 0, 1000, 1100)
ok("select_arrives_at_the_next_step", s1 is not None and s1["t"] - 1000 <= 18, s1)
ok("select_tap_of_16ms_is_a_16ms_press", s1 and s0 and 15 <= s0["t"] - s1["t"] <= 19 and s0["frame"] - s1["frame"] <= 2, (s1, s0))
t1, t0 = first("start", 1, 2000, 2200), first("start", 0, 2000, 2200)
ok("start_arrives_at_the_next_step_and_lasts_as_held", t1 and t0 and t1["t"] - 2000 <= 18 and 95 <= t0["t"] - t1["t"] <= 110, (t1, t0))
tog = [first(b, 1, 3000, 3100) for b in ("a", "b", "right")]
ok("a_b_right_together_in_one_frame", all(tog) and len({e["frame"] for e in tog}) == 1, tog)
hs = [e for e in ev if e.get("ev") == "hold_start"]; hc = [e for e in ev if e.get("ev") == "hold_cancel"]; hm = [e for e in ev if e.get("ev") == "hold_menu"]
ok("select_p1_and_start_p2_are_two_presses_not_the_hold", first("select", 1, 3500, 3600) and first("start", 1, 3500, 3600, player=2)
   and len(hs) == 3, [len(hs), first("select", 1, 3500, 3600), first("start", 1, 3500, 3600, player=2)])   # holds only at 4000, 6000 and 11000
h1s, h1t = first("select", 1, 4000, 4100), first("start", 1, 4000, 4100)
ok("hold_both_reach_the_game_at_once", h1s and h1t and h1s["t"] - 4000 <= 18 and h1t["t"] - 4000 <= 18, (h1s, h1t))
ok("hold_released_early_is_canceled_and_the_game_ran_throughout", len(hc) >= 1 and 950 <= hc[0]["ms"] <= 1050 and hc[0]["frames"] - hs[0]["frames"] >= 55, (hs[:1], hc[:1]))
notes = [e for e in ev if e.get("ev") == "hold_note"]
ok("hold_note_shown_then_gone", any(e["on"] == 1 and 300 <= e.get("ms", 0) <= 400 for e in notes) and any(e["on"] == 0 for e in notes), notes[:4])
h2s = first("select", 1, 6000, 6100)
ok("hold_3s_opens_the_menu_after_the_game_ran_3s", len(hm) >= 1 and 2990 <= hm[0]["ms"] <= 3050 and len(hs) >= 2 and hm[0]["frames"] - hs[1]["frames"] >= 175 and h2s is not None, (hs[1:2], hm[:1]))
ok("b_that_closed_the_menu_never_reaches_the_game", not any(e["button"] == "b" and 9000 <= e["t"] < 11000 for e in gi), [e for e in gi if 9000 <= e["t"] < 11000])
ok("select_start_released_for_the_game_at_resume", first("select", 0, 9000, 10500) and first("start", 0, 9000, 10500), [e for e in gi if 9000 <= e["t"] < 10500])
ok("hold_carried_out_of_the_menu_does_not_reopen_it", len(hm) == 2, [e.get("ms") for e in hm])   # the menus at 9000 and 14000, none after Esc at 14500
ok("held_into_the_game_released_for_the_game", first("select", 0, 14400, 15000) and first("start", 0, 14400, 15000), [e for e in gi if 14000 <= e["t"] < 16500])
ok("no_select_start_after_the_carried_hold_until_new_press", not any(e["button"] in ("select", "start") and e["down"] == 1 and 14400 <= e["t"] < 17000 for e in gi))
a_dn, a_up = first("a", 1, 17000, 17100), first("a", 0, 17100, 18500)
ok("a_held_at_focus_loss_is_released_for_the_game", a_dn is not None and a_up is not None, (a_dn, a_up))
ok("a_that_chose_keep_playing_never_reaches_the_game", not any(e["button"] == "a" and e["down"] == 1 and 17500 <= e["t"] < 18500 for e in gi), [e for e in gi if 17500 <= e["t"] < 18500])
ok("game_menu_exit_ends_the_session", any(e.get("ev") == "state" and e.get("to") == 10 for e in ev))
json.dump({"game_input": gi, "hold": {"start": hs, "cancel": hc, "menu": hm, "notes": notes}}, open(os.path.join(T, "main", "summary.json"), "w"), indent=1)
if not A.keep: shutil.rmtree(T, ignore_errors=True)
n = sum(1 for _, v in checks if v); print(f"RESULT: {'PASS' if n == len(checks) else 'FAIL'} ({n}/{len(checks)} checks)")
sys.exit(0 if n == len(checks) else 1)
