r"""Classic Cart Studio's Play on PC, end to end with the built launcher (Windows opens windows, so this runs in Windows Sandbox, never on a
person's desktop): the app's backend (a new data folder) opens a library game through its real route (POST /api/play/direct), which starts
ClassicCartStudio.exe --play with the game's own file; the shared player's window plays it and its own backend holds the data folder's one
writer; a save made in that window is stored by the shared model in the data folder's shared layout, and the next Play on PC shows it.
  route         the route starts the window for exactly this game; a second Play on PC meanwhile is refused (one at a time)
  one writer    while the window is open, the data folder's saved games are held by its backend: Classic Cart Studio's own restore and
                import (studio_backup.player_state) find them "open", and no other program can take the hold
  saves         Slot 1 saved in the window: stored in the shared layout (games/c-<content>/builds/<content>/slot1.json and its state),
                nothing in the earlier player's own folder; the window's Exit Game ends with 0 and the route reports a normal end
  again         the next Play on PC of the game: its Slot 1 is the one saved before (the shared player's own slot list)
  no import     the library's game file is unchanged and no copy of it is made in the data folder
The game is Thwaite, one of the Included Games (its license allows this).
  python test_play_on_pc.py --site <built site> --launcher <ClassicCartStudio.exe> --page <player page folder>      Exit 0 = PASS.
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import argparse, hashlib, json, os, shutil, sys, tempfile, time
HERE = os.path.dirname(os.path.abspath(__file__)); TOOLS = os.path.dirname(HERE)
ap = argparse.ArgumentParser(); ap.add_argument("--site", required=True); ap.add_argument("--launcher", required=True); ap.add_argument("--page", required=True); ap.add_argument("--port", type=int, default=9571)
A = ap.parse_args()
T = tempfile.mkdtemp(prefix="ccs-playonpc-", dir=os.environ.get("CCS_TEST_TMP") or None); D = os.path.join(T, "data"); os.makedirs(D)
os.environ.update(CCS_STUDIO_DATA=D, CCS_STUDIO_SITE=os.path.abspath(A.site), CCS_LAUNCHER_EXE=os.path.abspath(A.launcher), CCS_PLAYER_WEB=os.path.abspath(A.page), CCS_DEV="1", CCS_BACKEND_SOURCE=HERE, CCS_WORK=os.path.join(T, "work"),
                  PYTHONDONTWRITEBYTECODE="1", PATH=os.path.dirname(sys.executable) + os.pathsep + os.environ.get("PATH", ""),
                  CCS_BROWSER_ARGS=f"--remote-debugging-port={A.port} --disable-features=CalculateNativeWinOcclusion --disable-renderer-backgrounding --disable-background-timer-throttling --disable-gpu-vsync")   # the development launcher passes it to its WebView2
sys.path.insert(0, HERE); sys.path.insert(0, os.path.join(TOOLS, "rom-pipeline"))
from test_included_backend import Backend   # noqa: E402
from test_window_kit import window, page, until, choose, menu_has, to_front, close_button   # noqa: E402
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{'PASS' if v else 'FAIL'} {k}" + (f"  ({str(n)[:400]})" if n and not v else ""), flush=True)
def sha(b): return hashlib.sha256(b).hexdigest()
def files(root):   # every file and its checksum (the window's own WebView2 profile and the writer lock left out: held open)
    return {os.path.relpath(os.path.join(r, f), root): sha(open(os.path.join(r, f), "rb").read()) for r, _d, fs in os.walk(root) if "webview2-player" not in r for f in fs if f != "saves-writer.lock"}
def until_ended(b, secs=120):
    t0 = time.time()
    while time.time() - t0 < secs:
        s = b.call("/api/play/status", get=True)
        if not s.get("running"): return s
        time.sleep(0.3)
    return None
def call(b, path, body=None):   # a route's answer, also a refusal (HTTP 409 and its body)
    import urllib.error
    try: return b.call(path, body)
    except urllib.error.HTTPError as e:
        try: return json.loads(e.read())
        except ValueError: return {"ok": False, "http": e.code}
def open_game(B, th, title):
    r = call(B, "/api/play/direct", {"id": th}); c = page(A.port, 300) if r.get("ok") else None; w = c is not None   # the window's page, by its address
    if c:
        h = window(None, title, 60)   # the window is titled after the game (another program started it: brought forward, as a click would)
        if h: to_front(h[0])   # (window, process)
        c.call("Page.bringToFront"); until(c, "typeof CCSPLAY!=='undefined'&&CCSPLAY.running()&&CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)", 240)
    return r, w, c
cfg = os.path.join(T, "config.json"); json.dump({"rehearsal_tree": os.path.join(T, "tree")}, open(cfg, "w")); os.makedirs(os.path.join(T, "tree"))
B = None
try:
    B = Backend(A.site, D, cfg); B.call("/api/personal/included"); E = B.entries()
    th = next((i for i, e in E.items() if "thwaite" in (e.get("user") or {}).get("title", "").lower()), None)
    import play   # noqa: E402  (this process: the same data folder, for the game file's place)
    rom = play.rom_for(th, "Thwaite")["rom"]; rom_sha = sha(open(rom, "rb").read()); cs = sha(open(rom, "rb").read()[16:])
    title = (E[th].get("user") or {}).get("title") or "Thwaite"
    ok("thwaite_is_in_the_library", th and os.path.isfile(rom), rom)
    lib_before = files(os.path.dirname(rom))
    # ---- route: the window opens for exactly this game; one at a time
    r, w, c = open_game(B, th, title)
    ok("play_on_pc_opens_the_shared_players_window", r.get("ok") and r.get("mode") == "direct" and w and c, r)
    r2 = call(B, "/api/play/direct", {"id": th}); ok("a_second_play_on_pc_meanwhile_is_refused", not r2.get("ok") and r2.get("busy"), r2)
    # ---- one writer: the window's own backend holds the data folder's saved games
    import studio_backup, ccs_save_store   # noqa: E402
    with studio_backup.player_state(D) as st: ok("studio_restore_and_import_find_the_saves_open", st == "open", st)
    try: h = ccs_save_store.hold_writer(D); h.release(); took = True
    except ccs_save_store.StoreError: took = False
    ok("no_other_program_can_take_the_hold", not took)
    # ---- saves: Start New Game, play, Slot 1 through the game's own menu, Exit Game
    STATE = "JSON.stringify({visible:document.visibilityState,focus:document.hasFocus(),running:typeof CCSPLAY!=='undefined'&&CCSPLAY.running(),view:typeof CCSPLAY!=='undefined'&&CCSPLAY.view(),ui:[...document.querySelectorAll('.cpui h1')].map(e=>e.textContent),trace:typeof CP_TRACE!=='undefined'?CP_TRACE.slice(-14):null})"
    named = c.js("(CP_TRACE.filter(e=>e.ev==='menu').pop()||{}).title")
    ok("the_window_names_the_game_as_the_library_does", named == title, (named, title))
    raf = c.js("new Promise(r=>{let n=0;const t0=performance.now();const f=()=>{n++;if(performance.now()-t0<1000)requestAnimationFrame(f);else r(n)};requestAnimationFrame(f);setTimeout(()=>r(n),1500)})")
    print("display callbacks in 1 s: %s" % raf, flush=True)
    played = None
    for attempt in range(3):   # a key the page did not see at all (its window not yet in front) is pressed again; the start choices stay
        if c.js("CCSPLAY.view()") == 0: choose(c, "Start New Game")
        played = until(c, "CCSPLAY.view()===1", 30)
        if played: break
    ok("the_game_plays", played, c.js(STATE)[:2500])
    if not played: raise SystemExit("the game did not start: " + c.js(STATE)[:2500])
    time.sleep(3)
    c.key("Escape", "Escape", 27); menu_has(c, "Save to a Slot"); choose(c, "Save to a Slot"); menu_has(c, "Name a Slot"); choose(c, "Slot 1")
    saved = menu_has(c, "Name This Slot", 60); ok("slot_1_saved_in_the_window", saved)
    choose(c, "Exit Game"); end = until_ended(B, 120)
    ok("exit_game_ends_normally", end and (end.get("last") or {}).get("result", {}).get("exit") == "normal" and (end.get("last") or {}).get("rc") == 0, end)
    gk = os.path.join(D, "games", "c-" + cs); rec_p = os.path.join(gk, "builds", cs, "slot1.json")
    rec = json.load(open(rec_p, encoding="utf-8")) if os.path.isfile(rec_p) else {}
    act = next((x for x in rec.get("generations", []) if x.get("state") == rec.get("active")), None)
    st_sha = sha(open(os.path.join(gk, "builds", cs, act["file"]), "rb").read()) if act else None
    ok("slot_1_in_the_shared_layout", act and st_sha == act.get("sha256"), rec)
    ok("nothing_in_the_earlier_players_own_folder", not os.path.exists(os.path.join(D, "saves", cs)), os.listdir(os.path.join(D, "saves")) if os.path.isdir(os.path.join(D, "saves")) else None)
    # ---- again: the next Play on PC shows that Slot 1
    r, w, c = open_game(B, th, title); ok("play_on_pc_again_opens_the_window", r.get("ok") and w and c, r)
    # the start choices offer the slot saved before: Load Last Used Save and Load a Save Slot are available (1 of 4 slots saved)
    menu_has(c, "Load a Save Slot"); m = c.js("CP_TRACE.filter(e=>e.ev==='menu_items').pop()"); it = {x[0].rstrip("…"): x[2] for x in m["items"]}
    ok("slot_1_saved_before_can_be_loaded_here", it.get("Load Last Used Save") == 1 and it.get("Load a Save Slot") == 1, m)
    hw = window(None, title, 30)   # closed with its close button at the start choices (nothing played: the window simply closes)
    if hw: close_button(hw[0])
    end = until_ended(B, 120)
    ok("the_close_button_ends_the_second_window_normally", end and (end.get("last") or {}).get("rc") == 0, end)
    # ---- no import: the library's file unchanged, no copy of it in the data folder
    ok("the_librarys_game_file_is_unchanged", files(os.path.dirname(rom)) == lib_before and sha(open(rom, "rb").read()) == rom_sha)
    copies = [p for p, h in files(D).items() if h == rom_sha and os.path.join(D, p) != rom]
    ok("no_copy_of_the_game_file_is_made", not copies, copies)
finally:
    if B: B.stop()
    shutil.rmtree(T, ignore_errors=True)
n = sum(1 for _, v in checks if v); print(f"RESULT: {'PASS' if n == len(checks) else 'FAIL'} ({n}/{len(checks)} checks)")
sys.exit(0 if n == len(checks) else 1)
