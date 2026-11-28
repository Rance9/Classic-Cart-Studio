r"""The shared player's timing, measured (collect_timing.mjs), against the budgets frozen before any result was collected. Each number says
which layer it comes from; none is inferred from another:
  layer 1  emulation    each emulated frame's id and finishing time (the player's own record)
  layer 2  submission   each display refresh's callback and the frame id put on the canvas then (offered to the compositor, not shown)
  layer 3a presentation Chromium's own trace of its compositor (presentations per refresh; NOT matched to frame ids unless the trace says so)
  layer 3b physical     what the screen shows and physical input-to-screen latency: a camera, never this tool (always UNTESTED here)
  sound                 the worklet's queue (milliseconds of the game's sound waiting) and its silence for want of data while playing
  input (software)      a press's event time to the first emulated frame that had it: a diagnostic, never the physical latency
A run in Windows Sandbox (software rendering, no GPU, no physical display) is smoke evidence only: it shows the recording works and the
emulation runs, never a pass against a display budget.
Pauses: while the game does not play (the Game Menu, a shared screen, a lost focus: the refresh record's view is not 1 or 2) nothing is
timed. A pause is neither a stall nor a gap in any layer, and the rate of a 60 s window is frames per second PLAYED. The first 5 s after
the game first plays are warm-up and not judged; nothing after a resume is left out.
Layer 2 counts every refresh: one with no new frame left the previous picture on the canvas (recorded as frame 0) and is counted as such,
never dropped. It says what the page put on its canvas, not what the screen showed.
  python analyze_timing.py <collected folder> --conditions "<where and how it ran>" [--refresh <Hz>|auto] [--out report.json]
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import argparse, json, os, statistics, sys

NOMINAL = 60.0988; RATE_LO, RATE_HI = 60.0687506, 60.1288494; WARMUP_S = 5.0; STALL_MS = 50.0
PRESENT_NAMES = ("Display::DrawAndSwap", "Graphics.Pipeline.DrawAndSwap", "DrawAndSwap", "BufferPresented", "Gpu.PresentationFeedback", "PresentationFeedback", "SwapBuffers", "SkiaOutputSurfaceImplOnGpu::SwapBuffers")

def pct(xs, q):
    if not xs: return None
    s = sorted(xs); k = (len(s) - 1) * q; i = int(k); return s[i] if i + 1 >= len(s) else s[i] + (s[i + 1] - s[i]) * (k - i)

def runs(rows, playing):
    """the rows in runs of consecutive playing rows (a row that does not play ends a run): pairs are only ever taken inside a run"""
    out, cur = [], []
    for r in rows:
        if playing(r): cur.append(r)
        elif cur: out.append(cur); cur = []
    if cur: out.append(cur)
    return out

def pauses_of(sub):
    """the times (the page's clock, the refresh record's second field) the game did not play between two runs of play"""
    rs = runs(sub, lambda s: s[5] in (1, 2)); return [(a[-1][1], b[0][1]) for a, b in zip(rs, rs[1:])]

def paused_between(pauses, a, b):
    return sum(max(0.0, min(b, e) - max(a, s)) for s, e in pauses)

def analyze(d: str, conditions: str, refresh) -> dict:
    m = json.load(open(os.path.join(d, "measure.json"), encoding="utf-8")); col = {}
    if os.path.isfile(os.path.join(d, "collect.json")): col = json.load(open(os.path.join(d, "collect.json"), encoding="utf-8"))
    rep = {"schema": "ccs-timing-report/2", "conditions": conditions, "collect": col, "budgets": "fixed before any result was collected: the constants and budget fields of analyze_timing.py", "results": {}}
    R = rep["results"]; pauses = pauses_of(m.get("sub") or [])
    # ---- layer 1: emulation (time played: a pause is taken out of every gap and every window) ----
    emu = m.get("emu") or []
    if emu:
        played = lambda t: t - paused_between(pauses, float("-inf"), t)   # this moment on the clock of time played
        t_first = played(emu[0][1]); steady = [(e[0], played(e[1])) for e in emu if played(e[1]) - t_first >= WARMUP_S * 1000]
        back = sum(1 for a, b in zip(emu, emu[1:]) if b[0] <= a[0]); missing = sum(max(0, b[0] - a[0] - 1) for a, b in zip(emu, emu[1:]))
        gaps = [b[1] - a[1] for a, b in zip(steady, steady[1:])]
        wins = []
        if len(steady) > 1:
            i = 0
            while i < len(steady):
                j = i
                while j < len(steady) and steady[j][1] - steady[i][1] < 60000: j += 1
                if j >= len(steady): break
                wins.append((steady[j][0] - steady[i][0]) / ((steady[j][1] - steady[i][1]) / 1000)); i = j
        overall = (steady[-1][0] - steady[0][0]) / ((steady[-1][1] - steady[0][1]) / 1000) if len(steady) > 1 else None
        R["layer1_emulation"] = {"frames": len(emu), "steady_frames": len(steady), "rate_overall": overall, "rate_60s_windows": wins,
            "budget": f"{RATE_LO}..{RATE_HI} per 60 s window of time played", "pass": (bool(wins) and all(RATE_LO <= w <= RATE_HI for w in wins)) if wins else None,
            "out_of_order": back, "ids_missing": missing, "longest_gap_ms": max(gaps) if gaps else None, "gaps_over_50ms": sum(1 for g in gaps if g > STALL_MS),
            "pauses": len(pauses), "paused_seconds": sum(e - s for s, e in pauses) / 1000,
            "note": "no full 60 s window: the rate is reported, not judged" if not wins else ""}
    # ---- layer 2: submission (every refresh while playing; a refresh with no new frame is counted, never dropped) ----
    sub = m.get("sub") or []
    playing_rows = [s for s in sub if s[5] in (1, 2)]
    if playing_rows:
        t0 = playing_rows[0][0]; segs = [[s for s in r if s[0] - t0 >= WARMUP_S * 1000] for r in runs(sub, lambda s: s[5] in (1, 2))]; segs = [r for r in segs if r]
        st = [s for r in segs for s in r]; iv = [b[0] - a[0] for r in segs for a, b in zip(r, r[1:])]
        hz = 1000 / statistics.median(iv) if iv else None; Rhz = hz if refresh in ("auto", None) else float(refresh)
        kept = sum(1 for s in st if not s[2])   # the canvas kept the picture it had: no new frame was put on it at this refresh
        shown = [s[2] for s in st if s[2]]
        again = sum(1 for a, b in zip(shown, shown[1:]) if b == a)   # the same frame put on the canvas a second time
        skip = sum(max(0, b - a - 1) for a, b in zip(shown, shown[1:])); back = sum(1 for a, b in zip(shown, shown[1:]) if b < a)
        secs = sum((r[-1][0] - r[0][0]) / 1000 for r in segs); n_iv = len(iv); emu_rate = R.get("layer1_emulation", {}).get("rate_overall") or NOMINAL
        # from the rates alone: each refresh interval puts at most one new frame on the canvas; with uneven intervals a repeat and a
        # frame never submitted can come in pairs beyond these
        made = emu_rate * secs; exp_rep = max(0.0, n_iv - made) if n_iv else None; exp_skip = max(0.0, made - n_iv) if n_iv else None
        R["layer2_submission"] = {"refreshes": len(st), "seconds": secs, "refresh_hz_measured": hz, "refresh_hz_used": Rhz,
            "callback_interval_ms": {"p05": pct(iv, 0.05), "median": statistics.median(iv) if iv else None, "p95": pct(iv, 0.95)},
            "frames_repeated": kept + again, "refreshes_without_new_frame": kept, "same_frame_submitted_again": again, "expected_repeats": exp_rep,
            "unexplained_repeats": None if exp_rep is None else max(0.0, kept + again - exp_rep),
            "frames_never_submitted": skip, "expected_never_submitted": exp_skip, "unexplained_never_submitted": None if exp_skip is None else max(0.0, skip - exp_skip),
            "out_of_order": back, "callback_gaps_over_50ms": sum(1 for g in iv if g > STALL_MS), "longest_callback_gap_ms": max(iv) if iv else None,
            "paced_by": {"sound": sum(1 for s in st if s[4] == 1), "clock": sum(1 for s in st if s[4] == 2)}, "pauses": len(segs) - 1 if segs else 0,
            "note": "submission is not presentation: what the page put on its canvas at each refresh; whether the screen showed it is layer 3a/3b"}
    # ---- sound (while playing; a pause is not silence for want of data) ----
    au = m.get("au") or []; src = m.get("src_rate") or 48000
    if any(a[5] == 1 for a in au):
        a0 = next(a for a in au if a[5] == 1)[0]; segs = [[a for a in r if a[0] - a0 >= WARMUP_S * 1000] for r in runs(au, lambda a: a[5] == 1)]; segs = [r for r in segs if r]
        st = [a for r in segs for a in r]; q = [a[1] / src * 1000 for a in st]
        deltas = [[max(0, b[2] - a[2]) for a, b in zip(r, r[1:])] for r in segs]
        starved = sum(sum(ds) for ds in deltas); episodes = sum(1 for ds in deltas for i, x in enumerate(ds) if x and (i == 0 or not ds[i - 1]))
        R["sound"] = {"reports": len(st), "queue_ms": {"min": min(q) if q else None, "median": statistics.median(q) if q else None, "max": max(q) if q else None}, "queue_budget_ms": "20..100",
            "queue_pass": (min(q) >= 20 and max(q) <= 100) if q else None, "silent_samples_while_playing": starved, "underruns": episodes if st else None,
            "underrun_budget": "0 in 10 minutes at each rate", "ratio": m.get("ratio"), "ratio_budget": "0.995..1.005", "ratio_pass": 0.995 <= (m.get("ratio") or 1) <= 1.005,
            "device_rate": m.get("ctx_rate"), "source_rate": src, "base_latency_s": m.get("base_latency"), "output_latency_s": m.get("output_latency")}
    # ---- input, software ----
    inp = m.get("inp") or []
    if inp:
        lat = [b - a for a, b, _f, _k in inp]
        R["input_software"] = {"presses": len(inp), "event_to_emulated_frame_ms": {"median": statistics.median(lat), "p95": pct(lat, 0.95), "max": max(lat)},
            "note": "software diagnostic only (no budget): physical input-to-screen latency needs a camera (layer 3b)"}
    # ---- layer 3a: Chromium's compositor ----
    tp = os.path.join(d, "trace.json")
    if os.path.isfile(tp):
        try: tr = json.load(open(tp, encoding="utf-8"))
        except ValueError: tr = {}
        evs = tr.get("traceEvents", tr if isinstance(tr, list) else []); names = {}
        for e in evs:
            n = e.get("name");
            if n in PRESENT_NAMES and e.get("ph") in ("X", "B", "I", "i", "n", "b"): names.setdefault(n, []).append(e.get("ts", 0) / 1000)
            elif n == "SwapEndToPresentationCompositorFrame" and e.get("ph") == "e": names.setdefault("presentation feedback (end of SwapEndToPresentationCompositorFrame)", []).append(e.get("ts", 0) / 1000)
        out = {}
        for n, ts in names.items():
            ts.sort(); iv = [b - a for a, b in zip(ts, ts[1:])]
            out[n] = {"count": len(ts), "per_second": (len(ts) - 1) / ((ts[-1] - ts[0]) / 1000) if len(ts) > 1 and ts[-1] > ts[0] else None,
                      "interval_ms": {"median": statistics.median(iv) if iv else None, "p95": pct(iv, 0.95), "max": max(iv) if iv else None}, "gaps_over_50ms": sum(1 for g in iv if g > STALL_MS)}
        R["layer3a_presentation"] = {"events": out, "matched_to_frame_ids": False, "trace_events_total": len(evs),
            "note": "presentations are counted from Chromium's own trace; they are not matched to emulated frame ids (never guessed)" if out else "no presentation events in this trace (this environment did not record them)"}
    R["layer3b_physical"] = {"status": "UNTESTED", "note": "tearing and physical input-to-screen latency need a camera on a real display"}
    return rep

def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0]); ap.add_argument("folder"); ap.add_argument("--conditions", required=True); ap.add_argument("--refresh", default="auto"); ap.add_argument("--out")
    a = ap.parse_args(argv); rep = analyze(a.folder, a.conditions, a.refresh)
    out = a.out or os.path.join(a.folder, "report.json"); json.dump(rep, open(out, "w", encoding="utf-8"), indent=1)
    for k, v in rep["results"].items(): print(k, json.dumps({x: y for x, y in v.items() if x not in ("rate_60s_windows", "events")})[:600])
    return 0

if __name__ == "__main__":
    sys.exit(main())
