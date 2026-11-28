r"""Classic Cart Studio's own game players and ClassicCartStudio.exe --play keep ONE set of saved games, through the app's real routes, in a new
data folder (never a person's), PC only (no window: the native player is its headless build, the Studio page's side is the real
studio/play-saves.js in Node, the --play window's page is its model calls over the real --play backend's pipes).
  home -> play    a HOME session (POST /api/play/home; the native player, its saves remote) launches Thwaite, starts it, saves to Slot 1
                  and returns to the HOME: the state is stored by the shared model in the data folder's shared layout (never the player's
                  own folder); the --play backend then presents exactly that state in Slot 1
  play -> home    the --play page writes Slot 2 from it; the next HOME session loads Slot 2 (the native player is given it)
  one writer      while a HOME session runs, a --play game ends with 4 and the Play on PC Settings are refused, nothing changed
  Play on PC      POST /api/play/direct opens ClassicCartStudio.exe --play with the game's own file (a stand-in launcher records it), with no
                  host token; its exit code is its result; one at a time
  python test_studio_saves.py --site <built site> --player <ccs-player-headless.exe> --fonts <player fonts> [--node node]      Exit 0 = PASS."""
from __future__ import annotations
import argparse, hashlib, json, os, shutil, subprocess, sys, tempfile, threading, time
HERE = os.path.dirname(os.path.abspath(__file__)); TOOLS = os.path.dirname(HERE)
ap = argparse.ArgumentParser(); ap.add_argument("--site", required=True); ap.add_argument("--player", required=True); ap.add_argument("--fonts", required=True); ap.add_argument("--node", default="node")
A = ap.parse_args()
T = tempfile.mkdtemp(prefix="ccs-studio-saves-", dir=os.environ.get("CCS_TEST_TMP") or None); D = os.path.join(T, "data"); os.makedirs(D)
SCRIPT = os.path.join(T, "script.txt"); PAGE = os.path.join(T, "page"); os.makedirs(PAGE)
STANDIN = os.path.join(T, "standin"); os.makedirs(STANDIN); LAUNCHER = os.path.join(STANDIN, "launcher.cmd")
open(LAUNCHER, "w").write('@echo off\r\necho %*> "%~dp0args.txt"\r\nset > "%~dp0env.txt"\r\nping -n 4 127.0.0.1 > nul\r\nset /p CODE=<"%~dp0code.txt"\r\nexit /b %CODE%\r\n')
open(os.path.join(STANDIN, "code.txt"), "w").write("0\n")
os.environ.update(CCS_PLAYER_EXE=os.path.abspath(A.player), CCS_PLAYER_FONTS=os.path.abspath(A.fonts), CCS_PLAYER_SCRIPT=SCRIPT, CCS_PLAYER_TRACE="1", CCS_LAUNCHER_EXE=LAUNCHER, CCS_STUDIO_SITE=A.site, CCS_STUDIO_DATA=D)
sys.path.insert(0, HERE); sys.path.insert(0, os.path.join(TOOLS, "rom-pipeline"))
from test_included_backend import Backend   # noqa: E402
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{'PASS' if v else 'FAIL'} {k}" + (f"  ({str(n)[:400]})" if n and not v else ""), flush=True)
def sha(b): return hashlib.sha256(b).hexdigest()
for f in ("play-file.html", "play-file.js", "ccs-play.js", "ccs-play-ui.js", "ccs-saves.js", "ccs-play.css", "ccs-play-worklet.js", "ccs-player.wasm", "engine.json"): open(os.path.join(PAGE, f), "wb").write(b"")
def bridge(b):
    p = subprocess.Popen([A.node, os.path.join(TOOLS, "game-app", "tests", "studio_bridge.js"), b.base, b.tok], stdout=subprocess.PIPE, text=True, encoding="utf-8")
    lines = []
    def rd():
        for l in p.stdout:
            try: lines.append(json.loads(l))
            except ValueError: pass
    threading.Thread(target=rd, daemon=True).start(); return p, lines
def call(b, path, body=None, timeout=120):   # a route's answer, also a refusal (HTTP 409 and its body)
    import urllib.error
    try: return b.call(path, body, timeout=timeout)
    except urllib.error.HTTPError as e:
        try: return json.loads(e.read())
        except ValueError: return {"ok": False, "http": e.code}
def until_ended(b, secs=180):
    t0 = time.time()
    while time.time() - t0 < secs:
        s = b.call("/api/play/status", get=True)
        if not s.get("running"): return s
        time.sleep(0.3)
    return None
def trace(st):   # the last session's own trace (CCS_PLAYER_TRACE)
    d = os.path.join(D, "play"); last = sorted(x for x in os.listdir(d) if x.startswith("session-"))[-1]
    try: return [json.loads(l) for l in open(os.path.join(d, last, "trace.jsonl"), encoding="utf-8") if l.strip()]
    except OSError: return []
def play_page(rom, op=""):
    r = subprocess.run([A.node, os.path.join(TOOLS, "game-app", "tests", "play_page.js"), sys.executable, HERE, rom, D, PAGE] + ([op] if op else []), capture_output=True, text=True, encoding="utf-8", timeout=180)
    try: return json.loads(r.stdout.strip().splitlines()[-1])
    except (ValueError, IndexError): return {"error": r.stdout[-300:] + r.stderr[-300:]}
CLOSE = ["8000 close", "8300 press p1 up", "8350 release p1 up", "8600 press p1 a", "8650 release p1 a"]   # Close the HOME? > Close and Return to Studio
cfg = os.path.join(T, "config.json"); json.dump({"rehearsal_tree": os.path.join(T, "tree")}, open(cfg, "w")); os.makedirs(os.path.join(T, "tree"))
B = None; br = None
try:
    B = Backend(A.site, D, cfg)
    r = B.call("/api/personal/included"); E = {e["id"]: e for e in B.call("/api/personal", get=True)["entries"]}
    th = next((i for i, e in E.items() if "thwaite" in (e.get("user") or {}).get("title", "").lower()), None); ids = [th] + [i for i in E if i != th]
    ok("the_included_games_are_here", th is not None and len(ids) >= 2, list(E))
    import play   # noqa: E402  (this process: the same data folder, for the game file's place)
    rom = play.rom_for(th, "Thwaite")["rom"]; ok("thwaite_has_its_file", os.path.isfile(rom), rom)
    titles = {i: (E[i].get("user") or {}).get("title") or i for i in ids}
    man = {"schema": "nes-classic-collection/4", "name": "Saves test", "selections": [{"game_id": i, "version_id": i, "display_title": titles[i], "source": "personal", "install_required": True} for i in ids], "hidden_factory_games": []}
    home = {"schema": "ccs-home-collection/1", "theme": "arcade-grid", "order": ids, "games": [{"id": i, "title": titles[i], "version_label": "", "kind": "personal"} for i in ids], "folders": [],
            "favorites": {"items": {}}, "settings": {"reduced_motion": False, "hints": True}, "sample": False}
    br, out = bridge(B)
    # ---- session 1: launch Thwaite from the HOME, start, save to Slot 1, return to the HOME, close
    open(SCRIPT, "w").write("\n".join(["800 press p1 a", "900 release p1 a", "2000 press p1 a", "2100 release p1 a", "4000 esc", "4300 press p1 down", "4350 release p1 down",
                                        "4500 press p1 a", "4550 release p1 a", "4800 press p1 a", "4850 release p1 a", "6000 press p1 down", "6050 release p1 down", "6200 press p1 down", "6250 release p1 down",
                                        "6600 press p1 a", "6650 release p1 a"] + CLOSE) + "\n")
    s = call(B, "/api/play/home", {"manifest": man, "home": home}, timeout=300); ok("home_starts_with_remote_saves", s.get("ok") and s.get("saves") == "remote" and s.get("session"), s)
    end = until_ended(B); tr = trace(s); ev = [e.get("ev") for e in tr]
    ok("home_1_ended", end is not None, end)
    ok("home_1_game_opened_through_the_model", "saves_prepare" in ev and "saves_ready" in ev, [e for e in tr if str(e.get("ev", "")).startswith("saves")])
    ok("home_1_slot_1_saved", any(e.get("ev") == "saved" and e.get("name") == "slot1" for e in tr), [e for e in tr if e.get("ev") in ("saved", "save_failed", "io_done")])
    gk = os.path.join(D, "games", "c-" + sha(open(rom, "rb").read()[16:]))
    cs = sha(open(rom, "rb").read()[16:]); slot = os.path.join(gk, "builds", cs, "slot1.json")
    rec = json.load(open(slot, encoding="utf-8")) if os.path.isfile(slot) else {}
    st1 = next((x for x in rec.get("generations", []) if x.get("state") == rec.get("active")), None)
    st1_sha = sha(open(os.path.join(gk, "builds", cs, st1["file"]), "rb").read()) if st1 else None
    ok("home_1_state_in_the_shared_layout", st1 is not None and st1_sha == st1.get("sha256"), rec)
    ok("home_1_nothing_in_the_players_own_folder", not os.path.exists(os.path.join(D, "saves", cs, "slot1.ccsstate")), os.listdir(os.path.join(D, "saves")) if os.path.isdir(os.path.join(D, "saves")) else None)
    # ---- --play presents exactly that state in Slot 1, and writes Slot 2 from it
    pp = play_page(rom, "copy-1-to-2")
    ok("play_presents_the_homes_slot_1", pp.get("ready") and pp.get("slot1") == st1_sha, pp)
    ok("play_wrote_slot_2", pp.get("wrote_slot2") == st1_sha and not pp.get("error"), pp)
    # ---- session 2: the HOME loads Slot 2 (written by --play)
    open(SCRIPT, "w").write("\n".join(["800 press p1 a", "900 release p1 a", "2000 press p1 down", "2050 release p1 down", "2200 press p1 a", "2250 release p1 a",
                                        "2500 press p1 down", "2550 release p1 down", "2700 press p1 a", "2750 release p1 a", "5000 esc",
                                        "5300 press p1 down", "5350 release p1 down", "5500 press p1 down", "5550 release p1 down", "5700 press p1 down", "5750 release p1 down", "6000 press p1 a", "6050 release p1 a"] + CLOSE) + "\n")
    s = call(B, "/api/play/home", {"manifest": man, "home": home}, timeout=300); end = until_ended(B); tr = trace(s)
    files = [l for x in out if "reply" in x for l in x["reply"] if l.get("saves") == "file" and l.get("p", "").endswith("slot2.ccsstate")]
    ok("home_2_given_slot_2_from_play", any(f.get("sha256") == st1_sha for f in files), files)
    ok("home_2_loaded_slot_2", any(e.get("ev") == "loaded" and e.get("name") == "slot2" for e in tr), [e for e in tr if e.get("ev") in ("loaded", "load_failed", "slots")])
    # ---- one writer: while a HOME session waits for its game's saves (the page side not answering yet), --play and the settings are refused
    br.kill(); br.wait(30); br = None
    open(SCRIPT, "w").write("\n".join(["800 press p1 a", "900 release p1 a", "2000 press p1 a", "2100 release p1 a", "4000 esc", "4300 press p1 down", "4350 release p1 down",
                                        "4500 press p1 down", "4550 release p1 down", "4700 press p1 down", "4750 release p1 down", "5000 press p1 a", "5050 release p1 a"] + CLOSE) + "\n")
    before = {os.path.relpath(os.path.join(r, f), D): sha(open(os.path.join(r, f), "rb").read()) for r, _d, fs in os.walk(os.path.join(D, "games")) for f in fs}
    s = call(B, "/api/play/home", {"manifest": man, "home": home}, timeout=300); time.sleep(3)
    pp = play_page(rom); r2 = call(B, "/api/play/settings", {"swap_pads": True})
    after = {os.path.relpath(os.path.join(r, f), D): sha(open(os.path.join(r, f), "rb").read()) for r, _d, fs in os.walk(os.path.join(D, "games")) for f in fs}
    ok("one_writer_play_refused_with_4", pp.get("ready") is False and pp.get("exit") == 4, pp)
    ok("one_writer_settings_refused", not r2.get("ok") and r2.get("busy"), r2)
    ok("one_writer_nothing_changed", before == after)
    br, out = bridge(B); end = until_ended(B); tr = trace(s)
    ok("one_writer_the_waiting_game_then_opens", "saves_ready" in [e.get("ev") for e in tr] and end is not None)
    # ---- Play on PC: the game's own file in the shared window (a stand-in launcher), one at a time, its exit code its result
    br.kill(); br.wait(30); br = None
    r = call(B, "/api/play/direct", {"id": th}); ok("play_on_pc_opens_the_window", r.get("ok") and r.get("mode") == "direct", r)
    r2 = call(B, "/api/play/direct", {"id": th}); ok("play_on_pc_one_at_a_time", not r2.get("ok") and r2.get("busy"), r2)
    end = until_ended(B, 60); time.sleep(0.5)
    args = open(os.path.join(STANDIN, "args.txt")).read().strip() if os.path.isfile(os.path.join(STANDIN, "args.txt")) else ""
    envt = open(os.path.join(STANDIN, "env.txt")).read() if os.path.isfile(os.path.join(STANDIN, "env.txt")) else ""
    ok("play_on_pc_command_is_play_with_the_games_file", args.startswith("--play") and os.path.basename(rom) in args, args)
    ok("play_on_pc_no_host_token", envt and "CCS_HOST_TOKEN=" not in envt and f"CCS_STUDIO_DATA={D}" in envt)
    ok("play_on_pc_normal_end", end and (end.get("last") or {}).get("result", {}).get("exit") == "normal", end)
    open(os.path.join(STANDIN, "code.txt"), "w").write("4\n"); call(B, "/api/play/direct", {"id": th}); end = until_ended(B, 60)
    ok("play_on_pc_exit_4_said", end and "already open" in ((end.get("last") or {}).get("result", {}).get("error") or ""), end)
    B.stop(); B = None
    # ======== earlier saves of the app's earlier native player (saves/<content>/, as Play on PC kept them): adopted once through the checked
    # journal, the originals unchanged; a later wrong-build state and a held native lock are refused with nothing changed; opened again,
    # nothing is copied twice ========
    D2 = os.path.join(T, "data2"); os.makedirs(D2); B = Backend(A.site, D2, cfg); call(B, "/api/personal/included")
    E2 = {e["id"]: e for e in B.call("/api/personal", get=True)["entries"]}; ids2 = [th] + [i for i in E2 if i != th]; cr = ids2[1]
    def legacy_state(build, payload, made=None):
        p = payload.encode(); h = json.dumps({"schema": "ccs-save-state/1", "rom_content_sha256": made or build, "core": "fceumm", "core_version": "ac0d00a7", "platform": "windows-x86_64",
                                               "size": len(p), "crc32": f"{__import__('zlib').crc32(p) & 0xffffffff:08x}", "created": "2026-11-01T00:00:00Z"}).encode()
        return b"CCSSTATE" + len(h).to_bytes(4, "little") + h + p
    def content_of(i):   # the content identity the backend's own personal record holds for a game
        e = E2[i]; c = (e.get("detected") or {}).get("content_sha256") or e.get("content_sha256")
        return c
    crs = content_of(cr); ok("second_game_identity", isinstance(crs, str) and len(crs) == 64, E2[cr])
    leg_t = os.path.join(D2, "saves", cs); leg_c = os.path.join(D2, "saves", crs or "x"); os.makedirs(leg_t); os.makedirs(leg_c)
    open(os.path.join(leg_t, "slot3.ccsstate"), "wb").write(legacy_state(cs, "EARLIER THWAITE STATE")); open(os.path.join(leg_c, "cart.sav"), "wb").write(b"\x5A" * 8192)
    open(os.path.join(leg_t, "game.json"), "w").write(json.dumps({"schema": "ccs-save-game/1", "rom_content_sha256": cs, "last_title": "Thwaite", "updated": "2026-11-01T00:00:00Z"}))
    orig = {os.path.relpath(os.path.join(r, f), D2): sha(open(os.path.join(r, f), "rb").read()) for r, _d, fs in os.walk(os.path.join(D2, "saves")) for f in fs}
    man2 = {**man, "selections": [{"game_id": i, "version_id": i, "display_title": (E2[i].get("user") or {}).get("title") or i, "source": "personal", "install_required": True} for i in ids2]}
    home2 = {**home, "order": ids2, "games": [{"id": i, "title": (E2[i].get("user") or {}).get("title") or i, "version_label": "", "kind": "personal"} for i in ids2]}
    def trace2():
        d = os.path.join(D2, "play"); last = sorted(x for x in os.listdir(d) if x.startswith("session-"))[-1]
        try: return [json.loads(l) for l in open(os.path.join(d, last, "trace.jsonl"), encoding="utf-8") if l.strip()]
        except OSError: return []
    def v2(): return {os.path.relpath(os.path.join(r, f), D2): sha(open(os.path.join(r, f), "rb").read()) for r, _d, fs in os.walk(os.path.join(D2, "games")) for f in fs}
    BACK_HOME = ["2500 press p1 b", "2550 release p1 b"]   # the start choices' Back: to the HOME
    OK_HOME = ["2500 press p1 a", "2550 release p1 a"]     # a message's OK: to the HOME
    br, out = bridge(B)
    # the second game (one to the right): the data folder is bound, every earlier save adopted through the journal
    open(SCRIPT, "w").write("\n".join(["600 press p1 right", "650 release p1 right", "900 press p1 a", "950 release p1 a"] + BACK_HOME + CLOSE) + "\n")
    s = call(B, "/api/play/home", {"manifest": man2, "home": home2}, timeout=300); until_ended(B); tr = trace2()
    root = json.load(open(os.path.join(D2, "ccs-root.json"), encoding="utf-8")) if os.path.isfile(os.path.join(D2, "ccs-root.json")) else {}
    jn = [f for f in os.listdir(os.path.join(D2, "journal"))] if os.path.isdir(os.path.join(D2, "journal")) else []
    ok("adopted_once_through_the_journal", "saves_ready" in [e.get("ev") for e in tr] and (root.get("adopted") or {}).get("files") == 3 and any(f.startswith("adopt-") for f in jn), (root, jn))
    t3 = os.path.join(D2, "games", "c-" + cs, "builds", cs, "slot3.json"); ok("adopted_the_earlier_thwaite_state", os.path.isfile(t3) and json.load(open(t3, encoding="utf-8")).get("active"))
    ok("adopted_the_second_games_cartridge_save", os.path.isdir(os.path.join(D2, "games", "c-" + str(crs), "cart")))
    after = {os.path.relpath(os.path.join(r, f), D2): sha(open(os.path.join(r, f), "rb").read()) for r, _d, fs in os.walk(os.path.join(D2, "saves")) for f in fs}
    ok("the_earlier_files_unchanged", after == orig, (orig, after))
    # a later wrong-build state in Thwaite's earlier folder: Thwaite does not start, nothing is written
    open(os.path.join(leg_t, "slot4.ccsstate"), "wb").write(legacy_state(cs, "ANOTHER BUILD", made="0" * 64)); base = v2()
    open(SCRIPT, "w").write("\n".join(["900 press p1 a", "950 release p1 a"] + OK_HOME + CLOSE) + "\n")
    s = call(B, "/api/play/home", {"manifest": man2, "home": home2}, timeout=300); until_ended(B); tr = trace2()
    rf = [e for e in tr if e.get("ev") == "saves_refused"]
    ok("wrong_build_refused_with_its_reason", rf and "another game build" in rf[0].get("why", ""), rf)
    ok("wrong_build_nothing_written", v2() == base)
    os.remove(os.path.join(leg_t, "slot4.ccsstate"))
    # a native player holding the second game's lock (a program has it open): the second game does not start, nothing is written
    code = "import ctypes,ctypes.wintypes as w,sys\nk=ctypes.WinDLL('kernel32',use_last_error=True);k.CreateFileW.restype=w.HANDLE;k.CreateFileW.argtypes=[w.LPCWSTR,w.DWORD,w.DWORD,w.LPVOID,w.DWORD,w.DWORD,w.HANDLE]\nh=k.CreateFileW(sys.argv[1],0x40000000,0,None,4,0x80,None);print('held',flush=True);sys.stdin.readline()"
    hp = subprocess.Popen([sys.executable, "-I", "-c", code, os.path.join(leg_c, "session.lock")], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True); hp.stdout.readline(); base = v2()
    open(SCRIPT, "w").write("\n".join(["600 press p1 right", "650 release p1 right", "900 press p1 a", "950 release p1 a"] + OK_HOME + CLOSE) + "\n")
    s = call(B, "/api/play/home", {"manifest": man2, "home": home2}, timeout=300); until_ended(B); tr = trace2()
    rf = [e for e in tr if e.get("ev") == "saves_refused"]
    ok("live_native_lock_refused", rf and "open in another player" in rf[0].get("why", ""), rf)
    ok("live_native_lock_nothing_written", v2() == base)
    hp.stdin.write("\n"); hp.stdin.flush(); hp.wait(30); base = v2()
    # released (abandoned): opened again, nothing more is copied; the lock file stays as it was
    open(SCRIPT, "w").write("\n".join(["600 press p1 right", "650 release p1 right", "900 press p1 a", "950 release p1 a"] + BACK_HOME + CLOSE) + "\n")
    s = call(B, "/api/play/home", {"manifest": man2, "home": home2}, timeout=300); until_ended(B); tr = trace2()
    now = v2(); grew = sorted(set(now) - set(base))
    ok("opened_again_nothing_copied_twice", "saves_ready" in [e.get("ev") for e in tr] and not [p for p in grew if "/cart/" in p.replace(os.sep, "/") or "slot3." in p], grew)
    ok("the_native_lock_file_kept", os.path.isfile(os.path.join(leg_c, "session.lock")))
finally:
    if br: br.kill()
    if B: B.stop()
    shutil.rmtree(T, ignore_errors=True)
n = sum(1 for _, v in checks if v); print(f"RESULT: {'PASS' if n == len(checks) else 'FAIL'} ({n}/{len(checks)} checks)")
sys.exit(0 if n == len(checks) else 1)
