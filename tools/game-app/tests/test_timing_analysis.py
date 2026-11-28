r"""The timing analysis (tools/game-app/measure/analyze_timing.py) over made-up recordings in the player's own record format (ccs-play.js
CCSPLAY.measureDump: emu [frame, time], sub [refresh time, page time, frame put on the canvas or 0, frames stepped, paced by, view],
au [time, queued, silent samples so far, used, worklet time, playing]). Nothing here is a display, a sound device or a hardware test: each
recording is generated here, the way the player's loop records, and its true counts are taken from the generated rows themselves, never
from the analysis. Checked:
  rates      60, 120 and 144 refreshes per second: every refresh that left the previous picture on the canvas is counted, as many as
             the rates make; frames never put on the canvas likewise (a 60 Hz screen); a plain 66 s recording at 120 Hz, counted exactly
  uneven     refresh intervals that vary (a variable-refresh display, a busy computer): repeats and frames never submitted as recorded
  drops      a stall of the page (no refresh for 150 ms): one gap in emulation and in refreshes; frames put on the canvas out of order
  pause      the Game Menu open for 10 s: no gap, no stall, no failed rate window, no repeats from it; the time played is judged
  warm-up    a stall in the first 5 s is not judged; the same stall later is
  sound      silence for want of data in one stretch, then recovered: one underrun, its silent samples; a pause's silence is not counted
  layers     emulation, submission, Chromium's compositor and the physical screen stay separate (the compositor is never matched to
             frames; the physical screen is never tested here)
  python test_timing_analysis.py    (CCS_TEST_TMP=<scratch folder>)    Exit 0 = PASS.
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import importlib.util, json, math, os, random, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("analyze_timing", os.path.join(HERE, "..", "measure", "analyze_timing.py"))
AT = importlib.util.module_from_spec(spec); spec.loader.exec_module(AT)
TMP = tempfile.mkdtemp(prefix="ccs-timing-", dir=os.environ.get("CCS_TEST_TMP") or None)
FPS = 60.0988; WARM = 5000.0
checks = []
def ok(k, f, n=""):   # f: the condition, evaluated here (a report without the field it needs fails this check, with the reason)
    try: v = bool(f())
    except Exception as e: v = False; n = f"{type(e).__name__}: {e}; {n}"
    checks.append((k, v)); print(f"{'PASS' if v else 'FAIL'} {k}" + (f"  ({str(n)[:500]})" if n and not v else ""), flush=True)

def record(times, *, pauses=(), stall_at=(), reorder_at=None, clock_from=None, clock_to=None):
    """the player's loop at the given refresh times: while playing, the frames due by the time played so far are stepped (at most 4 at a
    refresh, the rest at the next ones) and the newest is put on the canvas (0 when none); during a pause nothing is stepped (view 0);
    stall_at: refresh times after which the page stops for 150 ms; reorder_at: the refresh whose frame is put on the canvas after the next"""
    ts = sorted(set(list(times) + [t + 150.0 for t in stall_at]))
    for t in stall_at: ts = [x for x in ts if not (t < x < t + 150.0)]
    emu, sub, made, owed, paused = [], [], 0, 0, 0.0
    in_pause = lambda t: any(s <= t < e for s, e in pauses)
    for t in ts:
        if in_pause(t): sub.append([t, t, 0, 0, 0, 0]); continue
        played = t - sum(max(0.0, min(t, e) - s) for s, e in pauses if s < t)
        due = math.floor(played * FPS / 1000) - made; n = min(4, max(0, due))
        for _ in range(n): made += 1; emu.append([made, t])
        by = 2 if clock_from is not None and clock_from <= t < clock_to else 1
        sub.append([t, t, made if n else 0, n, by, 1])
    if reorder_at is not None:
        i = next(i for i, s in enumerate(sub) if s[0] >= reorder_at and s[2] and sub[i + 1][2])
        sub[i][2], sub[i + 1][2] = sub[i + 1][2], sub[i][2]
    return emu, sub

def truth(sub):
    """the true counts of a recording, from its own rows: what the analysis must report"""
    t0 = next(s[0] for s in sub if s[5] in (1, 2)); st = [s for s in sub if s[5] in (1, 2) and s[0] - t0 >= WARM]
    shown = [s[2] for s in st if s[2]]
    return {"kept": sum(1 for s in st if not s[2]), "again": sum(1 for a, b in zip(shown, shown[1:]) if a == b),
            "skip": sum(max(0, b - a - 1) for a, b in zip(shown, shown[1:])), "back": sum(1 for a, b in zip(shown, shown[1:]) if b < a), "refreshes": len(st)}

def analyze(name, emu, sub, au=None, trace=None):
    d = os.path.join(TMP, name); os.makedirs(d)
    json.dump({"schema": "ccs-play-measure/1", "emu": emu, "sub": sub, "au": au or [], "inp": [], "fps_nominal": FPS, "src_rate": 48000, "ratio": 1.0}, open(os.path.join(d, "measure.json"), "w"))
    if trace is not None: json.dump({"traceEvents": trace}, open(os.path.join(d, "trace.json"), "w"))
    return AT.analyze(d, "made-up recording, not hardware", "auto")["results"]

def steady(hz, seconds): return [i * 1000.0 / hz for i in range(1, int(seconds * hz))]

# ---- rates ----
for hz in (60, 120, 144):
    emu, sub = record(steady(hz, 70)); r = analyze(f"rate{hz}", emu, sub); L2 = r["layer2_submission"]; T = truth(sub)
    ok(f"{hz}hz_every_refresh_without_a_new_frame_is_counted", lambda: L2["refreshes_without_new_frame"] == T["kept"] and L2["frames_repeated"] == T["kept"] + T["again"], (L2, T))
    ok(f"{hz}hz_repeats_as_many_as_the_rates_make", lambda: abs(L2["frames_repeated"] - L2["expected_repeats"]) <= 2 and L2["unexplained_repeats"] <= 2, L2)
    ok(f"{hz}hz_frames_never_submitted_as_recorded_and_expected", lambda: L2["frames_never_submitted"] == T["skip"] and abs(T["skip"] - L2["expected_never_submitted"]) <= 2, (L2, T))
    ok(f"{hz}hz_refresh_rate_measured", lambda: abs(L2["refresh_hz_measured"] - hz) < 0.01, L2["refresh_hz_measured"])
    ok(f"{hz}hz_emulation_rate_within_its_budget", lambda: r["layer1_emulation"]["pass"] is True and r["layer1_emulation"]["gaps_over_50ms"] == 0, r["layer1_emulation"])
# a plain 66 s recording at 120 Hz (each refresh's frame is the one due at its time): 3,653 refreshes without a new frame, never 0
fps = FPS; sub = []; last = 0
for i in range(1, 66 * 120):
    t = i * 1000 / 120; frame = math.floor(t * fps / 1000); new = frame if frame != last else 0; sub.append([t, t, new, 1 if new else 0, 1, 1]); last = frame
r = analyze("plain120", [[i, i * 1000 / fps] for i in range(1, math.floor(66 * fps))], sub); L2 = r["layer2_submission"]
ok("plain_120hz_recording_counts_its_3653_repeats", lambda: L2["refreshes"] == 7319 and L2["frames_repeated"] == 3653 and abs(L2["expected_repeats"] - 3653) < 2, L2)

# ---- uneven intervals (variable refresh, a busy computer) ----
rng = random.Random(7); t = 0.0; times = []
while t < 70000: t += rng.uniform(4.0, 14.0); times.append(t)
emu, sub = record(times); r = analyze("uneven", emu, sub); L2 = r["layer2_submission"]; T = truth(sub)
ok("uneven_repeats_and_never_submitted_as_recorded", lambda: L2["frames_repeated"] == T["kept"] + T["again"] and L2["frames_never_submitted"] == T["skip"], (L2, T))
ok("uneven_rate_expectations_are_lower_bounds", lambda: L2["frames_repeated"] >= L2["expected_repeats"] - 2 and L2["frames_never_submitted"] >= L2["expected_never_submitted"] - 2, L2)
ok("uneven_intervals_reported", lambda: L2["callback_interval_ms"]["p05"] < L2["callback_interval_ms"]["median"] < L2["callback_interval_ms"]["p95"], L2.get("callback_interval_ms"))

# ---- real drops and reordering ----
emu, sub = record(steady(60, 70), stall_at=[30000.0], reorder_at=40000.0); r = analyze("drops", emu, sub); L1, L2 = r["layer1_emulation"], r["layer2_submission"]; T = truth(sub)
ok("stall_is_one_gap_in_emulation", lambda: L1["gaps_over_50ms"] == 1 and L1["longest_gap_ms"] >= 150, L1)
ok("stall_is_one_gap_in_refreshes", lambda: L2["callback_gaps_over_50ms"] == 1 and L2["longest_callback_gap_ms"] >= 150, L2)
ok("frames_stepped_at_one_refresh_are_never_submitted", lambda: L2["frames_never_submitted"] == T["skip"] and T["skip"] >= 3, (L2, T))
ok("frames_put_on_the_canvas_out_of_order_are_counted", lambda: L2["out_of_order"] == T["back"] == 1, (L2, T))

# ---- a pause (the Game Menu for 10 s) ----
emu, sub = record(steady(120, 90), pauses=[(30000.0, 40000.0)]); r = analyze("pause", emu, sub); L1, L2 = r["layer1_emulation"], r["layer2_submission"]; T = truth(sub)
ok("pause_is_not_a_gap_or_a_stall", lambda: L1["gaps_over_50ms"] == 0 and L2["callback_gaps_over_50ms"] == 0 and L1["pauses"] == 1 and L2["pauses"] == 1, (L1, L2))
ok("pause_does_not_fail_the_rate_of_time_played", lambda: L1["pass"] is True and all(AT.RATE_LO <= w <= AT.RATE_HI for w in L1["rate_60s_windows"]), L1)
ok("pause_is_not_counted_as_repeats", lambda: L2["frames_repeated"] == T["kept"] + T["again"] and abs(L2["frames_repeated"] - L2["expected_repeats"]) <= 3 and abs(L2["seconds"] - 75) < 0.2, L2)

# ---- warm-up ----
emu, sub = record(steady(60, 70), stall_at=[2000.0]); r = analyze("warmup", emu, sub)
ok("a_stall_in_the_warm_up_is_not_judged", lambda: r["layer1_emulation"]["gaps_over_50ms"] == 0 and r["layer2_submission"]["callback_gaps_over_50ms"] == 0, r["layer1_emulation"])
emu, sub = record(steady(60, 70), stall_at=[20000.0]); r = analyze("after-warmup", emu, sub)
ok("the_same_stall_later_is_judged", lambda: r["layer1_emulation"]["gaps_over_50ms"] == 1 and r["layer2_submission"]["callback_gaps_over_50ms"] == 1, r["layer1_emulation"])

# ---- sound: silence for want of data in one stretch, then recovered; a pause's silence is not counted ----
def sound(starve=(), pause=None):
    au, silent = [], 0
    for i in range(1, 700):
        t = i * 100.0; p = not (pause and pause[0] <= t < pause[1])
        if p and any(s <= t < e for s, e in starve): silent += 480; q = 0
        elif not p: silent += 4800; q = 0   # a paused worklet's silence (the queue was cleared): not for want of data
        else: q = 1920
        au.append([t, q, silent, 0, t / 1000, 1 if p else 0])
    return au
emu, sub = record(steady(60, 70), clock_from=20000.0, clock_to=21000.0)
r = analyze("starved", emu, sub, au=sound(starve=[(20000.0, 21000.0)], pause=(40000.0, 45000.0))); S = r["sound"]
ok("one_stretch_of_silence_is_one_underrun", lambda: S["underruns"] == 1 and S["silent_samples_while_playing"] == 480 * 10, S)
ok("while_starved_the_game_is_paced_by_the_clock", lambda: r["layer2_submission"]["paced_by"]["clock"] == 60 and r["layer2_submission"]["paced_by"]["sound"] > 0, r["layer2_submission"]["paced_by"])
r = analyze("sound-ok", emu, sub, au=sound(pause=(40000.0, 45000.0))); S = r["sound"]
ok("recovered_or_never_starved_sound_has_no_underrun_and_meets_its_queue", lambda: S["underruns"] == 0 and S["silent_samples_while_playing"] == 0 and S["queue_pass"] is True, S)

# ---- the layers stay separate ----
trace = [{"name": "Display::DrawAndSwap", "ph": "X", "ts": int(i * 1e6 / 60)} for i in range(600)]
emu, sub = record(steady(60, 70)); r = analyze("layers", emu, sub, trace=trace)
ok("compositor_counted_from_its_trace_never_matched_to_frames", lambda: r["layer3a_presentation"]["matched_to_frame_ids"] is False and abs(r["layer3a_presentation"]["events"]["Display::DrawAndSwap"]["per_second"] - 60) < 0.1, r["layer3a_presentation"])
ok("physical_screen_never_tested_here", lambda: r["layer3b_physical"]["status"] == "UNTESTED", r["layer3b_physical"])
ok("submission_says_it_is_not_presentation", lambda: "not presentation" in r["layer2_submission"]["note"], r["layer2_submission"]["note"])

failed = sum(1 for _, v in checks if not v)
print(f"RESULT: {'FAIL' if failed else 'PASS'} ({len(checks) - failed}/{len(checks)} checks)")
sys.exit(1 if failed else 0)
