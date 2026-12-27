r"""Play on PC (Classic Cart Studio for Windows). One game plays in the shared game player's own window (ClassicCartStudio.exe --play with
the game's own file: the same player, saved games and settings as that command). The configured HOME (HOME Mode, the Preview's) is the
native game player, ccs-player.exe (tools/player), given a session file and nothing else: the games it may run (each by its exact content
identity, with the file this computer holds and, for a headerless file, the iNES header from the Game Library's own data; nothing is
guessed and nothing is matched by title), its settings and where to write its result; its games' saved games are this data folder's
shared ones, opened and written through the page's saved-games model while this backend holds them (remote saves, below). One player at a
time.

  GET  /api/play/availability?ids=a,b   -> {ok, games: {id: {playable, reason}}}          (desktop principal only)
  POST /api/play/direct  {id}           -> {ok, mode, title} | {ok: false, error, busy?}   (the shared player's own window)
  POST /api/saves/held   {id}           -> {ok, content_sha256?, title?, held: [{console, name, sha256, size, b64}]}   saves a console had of
       this exact game file while this computer did not have it (Sync Saves kept them), that this computer's game player can play
  POST /api/saves/held-done {console, content_sha256, sha256} -> {ok} | {ok: false, code}   one of them, now in this computer's saved
       games (checked there), no longer kept apart
  GET  /api/play/saves-wait?session=&after=N -> {ok, ended, requests: [{i, msg}]}   the native player's save requests, for the page's model
  POST /api/play/saves-reply {session, lines} -> {ok}                                the page's answers, given to that player in order
  POST /api/play/store {session, op, p?, job?} -> {ok, value} | {ok: false, why, code} the data folder's store, only while that player runs
  POST /api/play/home    {manifest, home, embed?, select?} -> {ok, mode, games, playable, unavailable}
  POST /api/play/home-refresh {manifest, home} -> {ok}   the running embedded HOME's package rebuilt (the page then tells the player "reload")
       embed: {"pipe": "ccs-embed-<32 hex>"}: the Studio window's pipe for the Preview's game player; the player draws into the
       Preview and takes its input from there. select: the game id highlighted in the Preview (kept when the HOME opens)
  GET  /api/play/status                 -> {ok, running, mode, title, last: <the last result>}
  GET  /api/play/settings / POST /api/play/settings {keys, display, swap_pads} -> the player's settings (validated key names)
  GET  /api/play/game-settings?sha=<64 hex> -> {ok, defaults, record, display}   one exact game's Game Settings (record: only its choices)
  POST /api/play/game-settings {sha, title, version, record}                   replaced atomically; an empty record removes it (Reset)
  GET  /api/play/game-defaults / POST /api/play/game-defaults {rapid}          the Gameplay Defaults (rapid fire for every game)
The game settings are the game player's own files (tools/player/core/gp.h): game-settings/<sha>.json and game-settings/defaults.json.
"""
from __future__ import annotations
import json, os, re, shutil, stat, subprocess, sys, threading, time
HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path: sys.path.insert(0, HERE)
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
from common import FROZEN, APP_ROOT, WORK, data_path   # noqa: E402

PROBLEM: str | None = None
def player_binary() -> str | None:
    """the player installed with the application (verified against the installation's file list), or a development build"""
    global PROBLEM; PROBLEM = None
    env = os.environ.get("CCS_PLAYER_EXE")
    if env and os.path.isfile(env): return env
    if FROZEN:
        import bundle_integrity as bi
        try: return next(p for p in bi.require("player") if p.lower().endswith("ccs-player.exe"))
        except bi.ComponentError as e: PROBLEM = str(e); return None
        except StopIteration: PROBLEM = T("studio.play.game_player_missing_from_installation"); return None
    p = os.path.join(WORK, "m23", "build", "ccs-player.exe")
    return p if os.path.isfile(p) else None
def fonts_dir() -> str:
    env = os.environ.get("CCS_PLAYER_FONTS")
    if env and os.path.isdir(env): return env
    if FROZEN: return os.path.join(APP_ROOT, "_internal", "player", "fonts")
    return os.path.join(WORK, "m23", "build", "fonts")

# ---------------- exact ROMs ----------------
def _header_for(vid: str, content_sha256: str) -> str:
    """the iNES header for a headerless file of this exact content: personal games carry their own; library versions use the header the
    Game Library records for that payload (library.json); none means the game cannot be played (never guessed)"""
    sys.path.insert(0, os.path.join(HERE, "..", "rom-pipeline"))
    try:
        import library_lookup as LL
        if vid.startswith("p_"):
            e = (LL.personal_index().get("entries") or {}).get(vid) or {}; h = ((e.get("detected") or {}).get("header_hex") or "")
        else:
            pl = (LL._library().get("payloads") or {}).get(content_sha256) or {}; h = ((pl.get("header") or {}).get("hex") or "")
            if not h: r = LL.resolve(vid) or {}; h = r.get("header_hex") or ""
    except Exception: h = ""
    return h if isinstance(h, str) and re.fullmatch(r"(?i)4e45531a[0-9a-f]{24}", h or "") else ""
REASONS = {"missing": T("studio.play.game_file_game_not_computer_add"),
           "mismatched": T("studio.play.game_file_computer_different_version_game_2"),
           "no_identity": T("studio.play.entry_has_no_exact_game_identity"),
           "no_header": T("studio.play.game_file_has_no_header_game")}
def rom_for(vid: str, title: str = "", ctx: dict | None = None) -> dict:
    import package_api as PA, ccs_package as cp
    if not cp.is_identity_id(vid): return {"playable": False, "code": "no_identity", "reason": REASONS["no_identity"]}
    status, rec, path, ident = PA.classify(vid, title, ctx if ctx is not None else {})
    if status != "available" or not path or not ident: return {"playable": False, "code": status if status in REASONS else "missing", "reason": REASONS.get(status, REASONS["missing"])}
    if ident.get("system") == "snes":   # a Super NES game file has no iNES header: the player reads its own header from the file
        return {"playable": True, "rom": path, "header_hex": "", "content_sha256": ident["content_sha256"], "system": "snes"}
    hdr = "" if ident.get("headered") else _header_for(vid, ident["content_sha256"])
    if not ident.get("headered") and not hdr: return {"playable": False, "code": "no_header", "reason": REASONS["no_header"]}
    return {"playable": True, "rom": path, "header_hex": hdr, "content_sha256": ident["content_sha256"]}

# ---------------- the player process (one at a time) ----------------
# Every game this app plays uses the app's one saved-games model (ccs-saves.js) over this data folder's store: the Studio's Play on PC
# opens the shared player's own window (ClassicCartStudio.exe --play, with its own backend holding the saved games for the game's run), and
# the Preview's HOME (the native player, ccs-player.exe, for its presentation) gets its games' saved games through the page, which runs the
# model over this backend's store: the player's save requests come on its standard output, wait here for the page (saves-wait), the page's
# answers go back on its standard input (saves-reply), and the page reads and writes the store through this backend (store), all while
# this backend holds the data folder's one writer for the player's whole run. Nothing of a game's saves is written by the player itself.
class Run:
    def __init__(self):
        self.lock = threading.RLock(); self.proc = None; self.mode = None; self.title = None; self.dir = None; self.last = None; self.started = None; self.hold = None
        self.store = None; self.store_lock = threading.Lock(); self.cv = threading.Condition(); self.reqs = []; self.ended = True; self.kind = None
RUN = Run()
def _running() -> bool: return RUN.proc is not None and RUN.proc.poll() is None
def _end_run(proc):
    with RUN.lock:
        if RUN.proc is not proc: return
        RUN.proc = None
        with RUN.store_lock:
            if RUN.store: RUN.store.close(); RUN.store = None
        if RUN.hold: RUN.hold.release(); RUN.hold = None   # the game's run has ended: its saved games are free again
    with RUN.cv: RUN.ended = True; RUN.cv.notify_all()
def _watch(proc, d):
    rc = proc.wait(); res = None
    try: res = json.load(open(os.path.join(d, "result.json"), encoding="utf-8"))
    except Exception: res = {"exit": "no_result", "error": T("studio.play.game_player_closed_without_result")}
    with RUN.lock: RUN.last = {"rc": rc, "result": res, "mode": RUN.mode, "title": RUN.title, "ended": time.time()}
    _end_run(proc)
def _relay(proc):
    """the player's save requests (one JSON line each on its standard output), kept in order for the page"""
    try:
        for line in proc.stdout:
            try: m = json.loads(line.decode("utf-8"))
            except (UnicodeDecodeError, ValueError): continue
            if not isinstance(m, dict) or not isinstance(m.get("saves"), str): continue
            with RUN.cv: RUN.reqs.append({"i": len(RUN.reqs) + 1, "msg": m}); RUN.cv.notify_all()
    except (OSError, ValueError): pass
def _prune_sessions(root: str, keep: int = 5):
    try: ds = sorted(d for d in os.listdir(root) if d.startswith("session-"))
    except OSError: return
    for d in ds[:-keep]: shutil.rmtree(os.path.join(root, d), ignore_errors=True)
def embed_pipe(body) -> str:
    """the Studio window's pipe name for the embedded player, or "" (only the exact form the window makes is accepted)"""
    em = body.get("embed") if isinstance(body, dict) else None; n = em.get("pipe") if isinstance(em, dict) else None
    return n if isinstance(n, str) and re.fullmatch(r"ccs-embed-[0-9a-f]{32}", n) else ""
def _pipe_listening(name: str) -> bool:
    """the Studio window still listens on the Preview's pipe (listed, never opened: opening it would take the player's place)"""
    try: return name in os.listdir("\\\\.\\pipe\\")
    except OSError: return True   # not listed here: the player finds out itself (it ends when the pipe is gone)
def _start(mode: str, title: str, games: list, direct_id: str = "", pack: str = "", state_dir: str = "", embed: str = "", select: str = "") -> dict:
    with RUN.lock:
        if _running(): return {"ok": False, "busy": True, "error": (T("studio.play.game_open_named", title=RUN.title) if RUN.title else T("studio.play.game_open"))}
        exe = player_binary()
        if not exe: return {"ok": False, "error": PROBLEM or T("studio.play.game_player_not_available_installation"), "repair_required": bool(PROBLEM)}
        root = data_path("play"); os.makedirs(root, exist_ok=True); _prune_sessions(root)
        d = os.path.join(root, time.strftime("session-%Y%m%d-%H%M%S-") + os.urandom(3).hex()); os.makedirs(os.path.join(d, "scratch"))
        sess = {"schema": "ccs-play-session/1", "mode": mode, "saves_root": "/data/saves", "saves_remote": True, "fonts_dir": fonts_dir(), "scratch_dir": os.path.join(d, "scratch"),
                "result_path": os.path.join(d, "result.json"), "settings_path": data_path("player-settings.json"), "display_path": data_path("player-display.json"), "game_settings_dir": data_path("game-settings"),
                "studio_pid": int(os.environ.get("CCS_HOST_PID") or os.getppid() or 0), "games": games, "direct_id": direct_id, "home": {"pack": pack, "state_dir": state_dir or (os.path.join(d, "home-state") if mode == "home" else "")}}
        sess["cart_sync"] = "store"   # its saves model (the page's session view) keeps a synced cartridge save apart
        if embed: sess["embed"] = {"pipe": "\\\\.\\pipe\\" + embed}   # the Preview's player: pictures and input through the Studio window
        if select and isinstance(select, str) and len(select) <= 40: sess["home"]["select"] = select
        if mode == "home": import home_music as HMU; sess["home"]["music"] = {"asset": HMU.asset() or "", "pref": HMU.pref_path()}   # the game window plays HOME Music itself; its On / Off is the one saved for this computer
        p = os.path.join(d, "session.json"); json.dump(sess, open(p, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
        args = [exe, "--session", p]
        if os.environ.get("CCS_PLAYER_TRACE") == "1": args += ["--trace", os.path.join(d, "trace.jsonl")]   # tests: the player's own event trace
        if os.environ.get("CCS_PLAYER_TEST_INPUT") == "1": args += ["--test-posted-input"]   # tests: keys posted to the player's window count without focus (labeled in its trace)
        if not FROZEN and os.environ.get("CCS_PLAYER_SCRIPT"): args += ["--script", os.environ["CCS_PLAYER_SCRIPT"]]   # tests (a development backend only): the headless player's injected input
        if embed and not _pipe_listening(embed): return {"ok": False, "error": T("studio.play.preview_closed_before_home_started")}   # no late start: the Preview closed while this HOME was prepared
        # the data folder's saved games are this game's for its whole run (their one writer, held here for the player this program starts):
        # a --play game, a restore or an import holding them refuses the start; they are free again when the player has ended
        import ccs_save_store as SS
        try: os.makedirs(data_path(), exist_ok=True); anchor = SS.anchor(data_path(), "data_folder"); hold = SS.hold_writer(anchor)
        except SS.StoreError as e: return {"ok": False, "busy": e.code == "busy", "error": e.ccs_why}
        try: store = SS.CcsSaveStore(anchor)
        except (OSError, SS.StoreError) as e: hold.release(); return {"ok": False, "error": getattr(e, "ccs_why", None) or T("studio.play.app_s_saved_games_could_not")}
        try: proc = subprocess.Popen(args, cwd=d, close_fds=True, stdin=subprocess.PIPE, stdout=subprocess.PIPE)
        except OSError as e: store.close(); hold.release(); return {"ok": False, "error": T("studio.play.game_player_could_not_start", error=e)}
        with RUN.cv: RUN.reqs = []; RUN.ended = False
        RUN.hold = hold; RUN.store = store; RUN.proc = proc; RUN.mode = mode; RUN.title = title; RUN.dir = d; RUN.started = time.time(); RUN.embedded = bool(embed); RUN.kind = "player"
        threading.Thread(target=_relay, args=(proc,), daemon=True).start()
        threading.Thread(target=_watch, args=(proc, d), daemon=True).start()
        return {"ok": True, "mode": mode, "title": title, "session": os.path.basename(d), "saves": "remote"}
def _session_ok(sid) -> bool:
    with RUN.lock: return _running() and RUN.kind == "player" and RUN.dir is not None and isinstance(sid, str) and sid == os.path.basename(RUN.dir)
def saves_wait(sid, after: int, wait: float = 25.0) -> dict:
    """the player's save requests after the one numbered `after`, waiting up to `wait` seconds for one; ended once the player has ended"""
    if not _session_ok(sid): return {"ok": True, "ended": True, "requests": []}
    t0 = time.time()
    with RUN.cv:
        while not RUN.ended and not any(r["i"] > after for r in RUN.reqs) and time.time() - t0 < wait: RUN.cv.wait(max(0.05, wait - (time.time() - t0)))
        return {"ok": True, "ended": RUN.ended, "requests": [r for r in RUN.reqs if r["i"] > after][:64]}
def saves_reply(sid, lines) -> dict:
    """the page's answers to the player's save requests, given to the player in order"""
    if not _session_ok(sid): return {"ok": False, "ended": True, "error": T("studio.play.game_has_closed")}
    if not isinstance(lines, list) or len(lines) > 400: return {"ok": False, "error": T("studio.play.not_reply")}
    proc = RUN.proc
    try:
        for m in lines:
            if not isinstance(m, dict) or not isinstance(m.get("saves"), str): continue
            proc.stdin.write((json.dumps(m, separators=(",", ":")) + "\n").encode("utf-8"))
        proc.stdin.flush()
    except (OSError, ValueError): return {"ok": False, "ended": True, "error": T("studio.play.game_has_closed")}
    return {"ok": True}
def store_op(sid, req) -> dict:
    """the page's saved-games model reading and writing this data folder's store, only while the game it answers for runs (the one writer)"""
    import base64, ccs_save_store as SS
    if not _session_ok(sid): return {"ok": False, "ended": True, "why": T("studio.play.game_has_closed_so_saves_not"), "code": "ended"}
    op = req.get("op") if isinstance(req, dict) else None
    try:
        with RUN.store_lock:
            s = RUN.store
            if s is None: return {"ok": False, "ended": True, "why": T("studio.play.game_has_closed_so_saves_not"), "code": "ended"}
            if op == "list": v = [{"path": p, "size": n} for p, n in s.list()]
            elif op == "limits": v = s.limits()
            elif op == "get": b = s.get(req.get("p")); v = None if b is None else base64.b64encode(b).decode("ascii")
            elif op == "apply":
                j = req.get("job") if isinstance(req.get("job"), dict) else {}
                v = s.apply({"op": j.get("op"), "p": j.get("p"), "to": j.get("to"), "bytes": base64.b64decode(j["bytes"]) if isinstance(j.get("bytes"), str) else None})
            elif op == "lockState": v = s.lock_state(req.get("p"))
            else: raise SS.StoreError(T("studio.play.not_save_request"))
        return {"ok": True, "value": v}
    except SS.StoreError as e: return {"ok": False, "why": e.ccs_why, "code": e.code}
    except Exception as e: return {"ok": False, "why": T("studio.play.app_could_not_save", error_type=type(e).__name__), "code": "store"}

# ---------------- the saved games for one task of the app's own (Sync Saves: a save brought from a console, or the console's save kept on
# this computer before a save from here replaces it): the page's saved-games model over this data folder's store, with a lifetime of its
# own: one at a time, holding the data folder's one writer from its open to its close, ended by its close, by LIB_IDLE seconds without a
# request, or when this program ends. It is refused while a game is open in any player, and no game starts while it is open (the writer
# is held: the start says the saved games are in use). Only the desktop application asks for it; nothing of a console is read here
LIB_IDLE = 120
class Lib:
    def __init__(self): self.lock = threading.Lock(); self.sid = None; self.hold = None; self.store = None; self.last = 0.0; self.watch = None
LIB = Lib()
def lib_active() -> bool:
    with LIB.lock: _lib_expire(); return LIB.sid is not None
def _lib_end():   # (LIB.lock is held)
    if LIB.store:
        try: LIB.store.close()
        except Exception: pass
    if LIB.hold:
        try: LIB.hold.release()
        except Exception: pass
    LIB.sid = None; LIB.hold = None; LIB.store = None
def _lib_expire():   # (LIB.lock is held) a lifetime nobody asked of for LIB_IDLE seconds ends
    if LIB.sid and time.monotonic() - LIB.last > LIB_IDLE: _lib_end()
def _lib_watch():
    while True:
        time.sleep(5)
        with LIB.lock:
            _lib_expire()
            if not LIB.sid: LIB.watch = None; return
def lib_open(purpose) -> dict:
    import secrets, ccs_save_store as SS
    if purpose != "sync": return {"ok": False, "code": "purpose", "why": T("studio.play.not_save_request")}
    with RUN.lock:
        if _running() or player_busy(): return {"ok": False, "busy": True, "code": "game-open", "why": T("studio.save_store.app_s_saved_games_use_now")}
        with LIB.lock:
            _lib_expire()
            if LIB.sid: return {"ok": False, "busy": True, "code": "busy", "why": T("studio.save_store.app_s_saved_games_use_now")}
            try: os.makedirs(data_path(), exist_ok=True); anchor = SS.anchor(data_path(), "data_folder"); hold = SS.hold_writer(anchor)
            except SS.StoreError as e: return {"ok": False, "busy": e.code == "busy", "code": "busy" if e.code == "busy" else e.code, "why": e.ccs_why}
            except OSError: return {"ok": False, "code": "store", "why": T("studio.play.app_s_saved_games_could_not")}
            try: store = SS.CcsSaveStore(anchor)
            except (OSError, SS.StoreError) as e: hold.release(); return {"ok": False, "code": "store", "why": getattr(e, "ccs_why", None) or T("studio.play.app_s_saved_games_could_not")}
            LIB.sid = secrets.token_hex(16); LIB.hold = hold; LIB.store = store; LIB.last = time.monotonic()
            if LIB.watch is None: LIB.watch = threading.Thread(target=_lib_watch, daemon=True, name="saves-library"); LIB.watch.start()
            return {"ok": True, "session": LIB.sid, "ttl_ms": LIB_IDLE * 1000}
def lib_store(sid, req) -> dict:
    """the same requests as store_op (list, limits, get, apply, lockState), on the library lifetime sid only"""
    import base64, ccs_save_store as SS
    op = req.get("op") if isinstance(req, dict) else None
    with LIB.lock:
        _lib_expire()
        if not LIB.sid or not isinstance(sid, str) or sid != LIB.sid: return {"ok": False, "ended": True, "code": "ended", "why": T("studio.play.app_s_saved_games_could_not")}
        LIB.last = time.monotonic(); s = LIB.store
        try:
            if op == "list": v = [{"path": p, "size": n} for p, n in s.list()]
            elif op == "limits": v = s.limits()
            elif op == "get": b = s.get(req.get("p")); v = None if b is None else base64.b64encode(b).decode("ascii")
            elif op == "apply":
                j = req.get("job") if isinstance(req.get("job"), dict) else {}
                v = s.apply({"op": j.get("op"), "p": j.get("p"), "to": j.get("to"), "bytes": base64.b64decode(j["bytes"]) if isinstance(j.get("bytes"), str) else None})
            elif op == "lockState": v = s.lock_state(req.get("p"))
            else: raise SS.StoreError(T("studio.play.not_save_request"))
            return {"ok": True, "value": v}
        except SS.StoreError as e: return {"ok": False, "why": e.ccs_why, "code": e.code}
        except Exception as e: return {"ok": False, "why": T("studio.play.app_could_not_save", error_type=type(e).__name__), "code": "store"}
def lib_close(sid) -> dict:
    with LIB.lock:
        if LIB.sid and isinstance(sid, str) and sid == LIB.sid: _lib_end()
    return {"ok": True}

# ---------------- the Studio's Play on PC: the game's own window, the shared player (ClassicCartStudio.exe --play FILE) ----------------
WINDOW_EXIT = {1: T("studio.play.game_player_ended_error"), 2: T("studio.play.game_player_not_started_expected"), 3: T("studio.play.game_file_cannot_played"),
               4: T("studio.play.game_already_open_player_app_s"), 5: T("studio.play.game_player_could_not_start_run")}
def launcher_exe() -> str | None:
    """the installation's own ClassicCartStudio.exe beside this backend (a development backend: CCS_LAUNCHER_EXE)"""
    env = os.environ.get("CCS_LAUNCHER_EXE") if not FROZEN else None
    if env and os.path.isfile(env): return env
    p = os.path.join(APP_ROOT, "ClassicCartStudio.exe") if FROZEN else None
    return p if p and os.path.isfile(p) else None
def _watch_window(proc):
    rc = proc.wait()
    with RUN.lock: RUN.last = {"rc": rc, "result": {"exit": "normal" if rc == 0 else "error", "error": "" if rc == 0 else WINDOW_EXIT.get(rc, WINDOW_EXIT[1])}, "mode": RUN.mode, "title": RUN.title, "ended": time.time()}
    _end_run(proc)
def _start_window(title: str, path: str) -> dict:
    """the game file in the shared player's own window: the file read fresh then, its saved games the data folder's (held by that window's
    own backend for the game's run), the same window and saves as ClassicCartStudio.exe --play"""
    with RUN.lock:
        if _running(): return {"ok": False, "busy": True, "error": (T("studio.play.game_open_named", title=RUN.title) if RUN.title else T("studio.play.game_open"))}
        if player_busy(): return {"ok": False, "busy": True, "error": T("studio.play.game_already_open_classic_cart_studio")}
        if lib_active(): return {"ok": False, "busy": True, "error": T("studio.save_store.app_s_saved_games_use_now")}   # (a save being brought in or kept: the window's backend could not hold them)
        exe = launcher_exe()
        if not exe: return {"ok": False, "error": T("studio.play.game_player_not_available_installation_run"), "repair_required": True}
        env = dict(os.environ); env.pop("CCS_HOST_TOKEN", None)
        try: proc = subprocess.Popen([exe, "--play", path], env=env, close_fds=True)
        except OSError as e: return {"ok": False, "error": T("studio.play.game_player_could_not_start", error=e)}
        RUN.proc = proc; RUN.mode = "direct"; RUN.title = title; RUN.dir = None; RUN.started = time.time(); RUN.embedded = False; RUN.kind = "window"
        with RUN.cv: RUN.reqs = []; RUN.ended = False
        threading.Thread(target=_watch_window, args=(proc,), daemon=True).start()
        return {"ok": True, "mode": "direct", "title": title}
# ---------------- one game file from the command line: ClassicCartStudio.exe --play FILE (ClassicCartStudio/PlayFile.cs) ----------------
# The exit codes the command returns (the launcher passes them on): 0 the player closed normally, also when it was closed at its start
# choice (not a report that the game ran correctly); 1 the player ended with an error; 2 the command was not used as documented (the
# launcher's own check); 3 the file cannot be played (not there, not readable, or not an
# NES game file the player can start: a file without a header whose content no record knows); 4 a game is already open in the player (it is
# left as it is); 5 the player could not start (a missing or damaged installation).
PLAY_OK, PLAY_ERROR, PLAY_USAGE, PLAY_FILE, PLAY_BUSY, PLAY_START = 0, 1, 2, 3, 4, 5
PLAY_MAX = 64 * 1000 * 1000   # larger than any NES game file
def player_busy() -> bool:
    """a game is open in the player now (the player's own lock, the named mutex Local\\ClassicCartStudio.Player: only looked at, never held)"""
    if os.name != "nt": return False
    import ctypes
    h = ctypes.windll.kernel32.OpenMutexW(0x00100000, False, "Local\\ClassicCartStudio.Player")   # SYNCHRONIZE: only to ask whether it exists
    if h: ctypes.windll.kernel32.CloseHandle(h); return True
    return False
# ---------------- the same command on the shared player: ClassicCartStudio.exe --play FILE runs the game in the shared web player
# (ccs-play.js and ccs-player.wasm, the website's and the game apps' own) in Classic Cart Studio's own window (PlayFile.cs), and this
# backend serves that window the game file and the saved-games store (ccs_save_store.py, through the shared model ccs-saves.js in the
# page). Nothing is served on the network. One JSON line per message on standard output and input:
#   first line out    {"ready": true, "game": {...}, "rom": <base64 of the bytes read now>, "page": <the player page's folder>}
#                     or {"exit": N, "message": "..."} (then this ends with N: 3 the file, 4 a game already open, 5 the installation)
#   then in           {"id", "op": "list" | "limits" | "get" (p) | "apply" (job: op, p, to, bytes base64) | "lockState" (p)} -> {"id", "ok", "value"}
#                     or {"id", "ok": false, "why", "code"}; {"op": "end"} ends it (the store lets go of every lock it took)
# The file is read once, now, and never written, copied, moved or held open: its bytes go to the window in this message only. The saves
# folder is held by this program for the whole game (one writer: ccs_save_store.hold_writer), so nothing else writes there meanwhile.
WEB_FILES = ("play-file.html", "play-file.js", "ccs-play.js", "ccs-play-ui.js", "ccs-saves.js", "ccs-play.css", "ccs-play-worklet.js", "ccs-player.wasm", "engine.json")
def web_page_dir() -> str | None:
    """the shared player's page installed with the application (player/web), or a development folder (CCS_PLAYER_WEB); None when incomplete"""
    d = os.environ.get("CCS_PLAYER_WEB") if not FROZEN else None
    if not d: d = os.path.join(APP_ROOT, "_internal", "player", "web") if FROZEN else os.path.join(WORK, "player-web")
    return d if all(os.path.isfile(os.path.join(d, f)) for f in WEB_FILES) else None

def _identify_file(path: str):
    """(code, message, game, data): the file read once, now; its identity as play_file finds it"""
    import ccs_package as cp, personal as ps
    p = os.path.abspath(path)
    if not os.path.isfile(p): return PLAY_FILE, T("studio.play.there_no_game_file_at", path=p), None, None
    try:
        if os.path.getsize(p) > PLAY_MAX: return PLAY_FILE, T("studio.play.too_large_nes_game_file", path=os.path.basename(p)), None, None
        with open(p, "rb") as f: data = f.read()
    except OSError as e: return PLAY_FILE, T("studio.play.could_not_read", path=os.path.basename(p), error=e.strerror or e), None, None
    ident = cp.identify_bytes(data); cs = ident["content_sha256"]
    if ident.get("system") == "snes": return _identify_snes(p, ident, data)
    if ident["content_size"] < ps.MIN_CONTENT: return PLAY_FILE, T("studio.play.too_small_nes_game_file", path=os.path.basename(p)), None, None
    hdr = ""
    if not ident["headered"]:   # the header a record holds for exactly this content: the Game Library's, this computer's own games', or a known one
        hdr = _header_for(cs[:16], cs) or _header_for("p_" + cs[:16], cs) or ps.known_header(cs)
        if not hdr: return PLAY_FILE, T("studio.play.has_no_nes_header_content_not", path=os.path.basename(p)), None, None
    title = os.path.splitext(os.path.basename(p))[0][:120] or T("studio.play.game")
    try:
        sys.path.insert(0, os.path.join(HERE, "..", "rom-pipeline")); import library_lookup as LL
        known = LL._catalog().get(cs[:16]); vid = cs[:16] if known else "p_" + cs[:16]
        if known: title = known.get("display_title") or title
        else:   # one of this app's own games (Play on PC opens its file, which is named by its id): the title the library shows for it
            own = LL.resolve(vid) or {}; title = (own.get("display_title") or title)[:120]
    except Exception: vid = "p_" + cs[:16]
    game = {"id": vid, "title": title, "version_label": os.path.basename(p)[:200], "header_hex": hdr, "content_sha256": cs, "headered": bool(ident["headered"])}
    return PLAY_OK, "", game, data
def _identify_snes(p: str, ident: dict, data: bytes):
    """a Super NES game file (recognized by its content): its Super NES Game Library version when its bytes are one, else this computer's
    own game "p_" + its content; the player reads the file's own header (none is looked up)"""
    import rom_identity as RI
    cs = ident["content_sha256"]
    if not RI.MIN_SNES_PAYLOAD <= ident["content_size"] <= RI.MAX_SNES_PAYLOAD: return PLAY_FILE, T("studio.snes_files.play_not_snes_size", path=os.path.basename(p)), None, None
    sn = ident.get("snes") or {}; vid = sn.get("known_id") or "p_" + cs[:16]
    title = (sn.get("title") or os.path.splitext(os.path.basename(p))[0])[:120] or T("studio.play.game")
    if not sn.get("known_id"):
        try:
            sys.path.insert(0, os.path.join(HERE, "..", "rom-pipeline")); import library_lookup as LL
            title = ((LL.resolve(vid) or {}).get("display_title") or title)[:120]
        except Exception: pass
    game = {"id": vid, "title": title, "version_label": os.path.basename(p)[:200], "header_hex": "", "content_sha256": cs, "headered": False, "system": "snes"}
    return PLAY_OK, "", game, data

# Saved Progress exports and imports of --play: one fixed folder per game, Documents\Classic Cart Studio\Saved Progress\<title> (<content>),
# named by this backend only (the page names no path); the Documents folder taken as it resolves, every folder below it real (no link)
EXCHANGE_MAX = 256 * 1024 * 1024 + 1024 * 1024
def _documents() -> str:
    t = os.environ.get("CCS_TEST_DOCUMENTS") if not FROZEN else None   # tests (a development backend only): a scratch Documents folder
    if t: return t
    if os.name == "nt":
        import ctypes, ctypes.wintypes as wt, uuid
        g = uuid.UUID("FDD39AD0-238F-46AF-ADB4-6C85480369C7")   # FOLDERID_Documents
        class GUID(ctypes.Structure): _fields_ = [("a", ctypes.c_byte * 16)]
        gid = GUID(); ctypes.memmove(ctypes.byref(gid), g.bytes_le, 16); p = ctypes.c_wchar_p()
        if ctypes.windll.shell32.SHGetKnownFolderPath(ctypes.byref(gid), 0, None, ctypes.byref(p)) == 0:
            try: return p.value
            finally: ctypes.windll.ole32.CoTaskMemFree(p)
    return os.path.join(os.path.expanduser("~"), "Documents")
def _exchange_dir(title: str, cs: str, create: bool):
    import ccs_save_store as SS
    safe = re.sub(r"[^A-Za-z0-9 ._()-]+", " ", title or "Game").strip(" .")[:60] or "Game"
    a = SS.anchor(_documents(), "documents")
    return SS.owned_dir(a, ("Classic Cart Studio", "Saved Progress", f"{safe} ({cs[:8]})"), create, "export_folder"), os.path.join(a, "Classic Cart Studio", "Saved Progress", f"{safe} ({cs[:8]})")
def exchange_export(title: str, cs: str, data: bytes) -> dict:
    import ccs_save_store as SS
    if not data or len(data) > EXCHANGE_MAX: raise SS.StoreError(T("studio.play.export_larger_than_player_writes"), "bounds")
    d, where = _exchange_dir(title, cs, True); base = time.strftime("Saved progress %Y-%m-%d %H%M%S")
    for k in range(100):
        name = base + (f" ({k + 1})" if k else "") + ".zip"; p = os.path.join(d, name)
        try: fd = os.open(p, os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, "O_BINARY", 0), 0o644)
        except FileExistsError: continue
        try: SS.write_all(SS._Ops(), fd, data); os.fsync(fd)
        except BaseException:
            os.close(fd)
            try: os.unlink(p)
            except OSError: pass
            raise SS.StoreError(T("studio.play.export_could_not_written_completely"), "write")
        os.close(fd); return {"where": os.path.join(where, name), "name": name}
    raise SS.StoreError(T("studio.play.export_file_name_not_free"), "write")
def exchange_list(title: str, cs: str) -> dict:
    import ccs_save_store as SS
    d, where = _exchange_dir(title, cs, False)
    if d is None: return {"where": where, "files": []}
    out = []
    for n in os.listdir(d):
        if not n.lower().endswith(".zip") or len(n) > 120: continue
        st = os.lstat(os.path.join(d, n))
        if SS._is_link(st) or not stat.S_ISREG(st.st_mode) or st.st_nlink > 1 or st.st_size > EXCHANGE_MAX: continue
        out.append((st.st_mtime, n, st.st_size))
    out.sort(reverse=True); return {"where": where, "files": [{"name": n, "size": z} for _t, n, z in out[:200]]}
def exchange_read(title: str, cs: str, name: str) -> bytes:
    import ccs_save_store as SS
    if not any(f["name"] == name for f in exchange_list(title, cs)["files"]): raise SS.StoreError(T("studio.play.file_not_folder_any_more_nothing"), "missing")
    d, _w = _exchange_dir(title, cs, False); p, st = SS.plain_file(d, name, "that_file")
    if st is None or st.st_size > EXCHANGE_MAX: raise SS.StoreError(T("studio.play.file_cannot_read_nothing_imported"), "missing")
    with open(p, "rb") as f: return f.read()

def _carry_pads() -> None:
    """controllers set up in this app's earlier Play on PC window (its setups by device) are written by model too, so the shared player knows
    them (ccs-player --carry-pads: the connected ones; a model's own setup is never replaced). Run while this program holds the saved games"""
    exe = player_binary(); pp = data_path("player-pads.json")
    if not exe or not os.path.isfile(pp): return
    try: subprocess.run([exe, "--carry-pads", pp], timeout=15, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    except (OSError, subprocess.SubprocessError): pass   # best effort: a controller not carried is set up again in the shared player when first used
def play_session(path: str, inp, out) -> int:
    import base64, ccs_save_store as SS
    def say(o) -> None: out.write(json.dumps(o) + "\n"); out.flush()
    code, msg, game, data = _identify_file(path)
    if code: say({"exit": code, "message": msg}); return code
    if player_busy() or _running(): say({"exit": PLAY_BUSY, "message": T("studio.play.game_already_open_classic_cart_studio_2")}); return PLAY_BUSY
    page = web_page_dir()
    if not page: say({"exit": PLAY_START, "message": T("studio.play.game_player_not_complete_installation_reinstall")}); return PLAY_START
    try: os.makedirs(data_path(), exist_ok=True); anchor = SS.anchor(data_path(), "data_folder")
    except (OSError, SS.StoreError) as e: say({"exit": PLAY_START, "message": getattr(e, "ccs_why", None) or T("studio.play.app_s_data_folder_could_not")}); return PLAY_START
    try: writer = SS.hold_writer(anchor)
    except SS.StoreError as e: say({"exit": PLAY_BUSY if e.code == "busy" else PLAY_START, "message": e.ccs_why}); return PLAY_BUSY if e.code == "busy" else PLAY_START
    _carry_pads()
    store = SS.CcsSaveStore(anchor)
    try:
        say({"ready": True, "game": game, "rom": base64.b64encode(data).decode("ascii"), "page": page}); del data
        for line in inp:
            if not line.strip(): continue
            try: req = json.loads(line)
            except ValueError: continue
            if not isinstance(req, dict): continue
            op, rid = req.get("op"), req.get("id")
            if op == "end": break
            res = {"id": rid}
            try:
                if op == "list": res["value"] = [{"path": p, "size": n} for p, n in store.list()]
                elif op == "limits": res["value"] = store.limits()
                elif op == "get":
                    b = store.get(req.get("p")); res["value"] = None if b is None else base64.b64encode(b).decode("ascii")
                elif op == "apply":
                    j = req.get("job") if isinstance(req.get("job"), dict) else {}
                    j = {"op": j.get("op"), "p": j.get("p"), "to": j.get("to"), "bytes": base64.b64decode(j["bytes"]) if isinstance(j.get("bytes"), str) else None}
                    res["value"] = store.apply(j)
                elif op == "lockState": res["value"] = store.lock_state(req.get("p"))
                elif op == "exchangeExport": res["value"] = exchange_export(game["title"], game["content_sha256"], base64.b64decode(req.get("bytes") or ""))
                elif op == "exchangeList": res["value"] = exchange_list(game["title"], game["content_sha256"])
                elif op == "exchangeRead": res["value"] = base64.b64encode(exchange_read(game["title"], game["content_sha256"], str(req.get("name") or ""))).decode("ascii")
                else: raise SS.StoreError(T("studio.play.not_save_request"))
                res["ok"] = True
            except SS.StoreError as e: res.update(ok=False, why=e.ccs_why, code=e.code)
            except Exception as e: res.update(ok=False, why=T("studio.play.app_could_not_save", error_type=type(e).__name__), code="store")
            say(res)
    finally:
        store.close(); writer.release()
    return PLAY_OK

def start_direct(vid: str, embed: str = "") -> dict:
    sys.path.insert(0, os.path.join(HERE, "..", "rom-pipeline")); import library_lookup as LL
    row = None
    try: row = LL.resolve(vid)
    except Exception: row = None
    title = (row or {}).get("display_title") or vid; label = (row or {}).get("nointro_name") or ""
    r = rom_for(vid, title)
    if not r["playable"]: return {"ok": False, "error": r["reason"], "code": r["code"]}
    # the shared player's own window, as ClassicCartStudio.exe --play: the same player, saved games, settings and controllers (embed: a
    # single game is never drawn in the Preview; the Preview plays its HOME)
    return _start_window(title, r["rom"])
def _incomplete_text(missing: list) -> str:
    names = ", ".join(m.get("title") or m.get("id") or "?" for m in missing[:6])
    return T("studio.play.incomplete_more" if len(missing) > 6 else "studio.play.incomplete", count=str(len(missing)), names=names)
def start_home(manifest: dict, home: dict, embed: str = "", select: str = "") -> dict:
    with RUN.lock:
        if _running(): return {"ok": False, "busy": True, "error": (T("studio.play.game_open_named", title=RUN.title) if RUN.title else T("studio.play.game_open"))}
    from native_home import package as P
    res = P.build(manifest, home, mode="play")
    if not res.get("ok"): return {"ok": False, "error": res.get("error") or "; ".join(res.get("problems") or []) or T("studio.play.home_could_not_prepared")}
    pack = res["package_dir"]; pg = json.load(open(os.path.join(pack, "games.json"), encoding="utf-8")).get("games") or []
    games, ctx, ready, missing = [], {}, 0, []
    for e in pg:
        vid = str(e.get("id") or ""); title = str(e.get("title") or vid)[:200]
        r = rom_for(vid, title, ctx)
        g = {"id": vid, "title": title, "version_label": str(e.get("version_label") or "")[:200], "rom": r.get("rom", ""), "header_hex": r.get("header_hex", ""),
             "content_sha256": r.get("content_sha256", ""), "unavailable": "" if r["playable"] else r["reason"]}
        if r.get("system") == "snes": g["system"] = "snes"   # the player starts the game's own system (absent: NES)
        games.append(g); ready += 1 if r["playable"] else 0
        if not r["playable"]: missing.append({"id": vid, "title": title, "code": r["code"]})
    if not games: return {"ok": False, "error": T("studio.play.home_has_no_games")}
    # the whole collection or nothing: HOME never opens with a game whose ROM file is not usable here; the games are named
    if missing: return {"ok": False, "code": "incomplete", "error": _incomplete_text(missing), "unavailable": missing[:50], "unavailable_count": len(missing)}
    out = _start("home", (manifest.get("name") or "HOME"), games, pack=pack, embed=embed, select=select)   # HOME preferences in the session's own folder: as Preview on TV, no theme carried over
    if out.get("ok"): out.update({"games": len(games), "playable": ready, "unavailable": missing[:50], "unavailable_count": len(missing)})
    return out
def status() -> dict:
    with RUN.lock:
        on = _running(); sid = os.path.basename(RUN.dir) if on and RUN.kind == "player" and RUN.dir else None
        return {"ok": True, "running": on, "mode": RUN.mode if on else None, "title": RUN.title if on else None, "embedded": bool(on and getattr(RUN, "embedded", False)),
                "saves_session": sid, "last": RUN.last}   # saves_session: the player whose saved games this page answers for (saves-wait)
def refresh_home(manifest: dict, home: dict) -> dict:
    """the embedded HOME's package again (same folder): the collection, loadout or HOME settings changed while it is open"""
    from native_home import package as P
    res = P.build(manifest, home, mode="play")
    return {"ok": True} if res.get("ok") else {"ok": False, "error": res.get("error") or "; ".join(res.get("problems") or []) or T("studio.play.home_could_not_prepared")}

# ---------------- a change of the player's settings files in this data folder (the saved games' own folder: every player reads them there)
# is made only by their one writer: this program's game player lock and the data folder's writer held for the change (as a restore holds
# them), so a game open in any player, or a restore or import running, refuses it at once with nothing changed ----------------
SETTINGS_BUSY = T("studio.play.game_open_app_s_saved_games")
def owned_change(fn):
    import ccs_save_store as SS
    with RUN.lock:
        if _running(): return {"ok": False, "busy": True, "error": SETTINGS_BUSY}
        try: os.makedirs(data_path(), exist_ok=True); hold = SS.hold_writer(SS.anchor(data_path(), "data_folder"))
        except SS.StoreError as e: return {"ok": False, "busy": e.code == "busy", "error": SETTINGS_BUSY if e.code == "busy" else e.ccs_why}
        except OSError as e: return {"ok": False, "error": T("studio.play.settings_could_not_saved_computer_nothing", error=e.strerror or e)}
        try: return fn()
        finally: hold.release()

# ---------------- settings (keys by name; Esc is the menu key and cannot be assigned) ----------------
KEYS = {*(chr(c) for c in range(65, 91)), *(str(d) for d in range(10)), *(f"F{i}" for i in range(1, 13)), *(f"Numpad{d}" for d in range(10)),
        "Up", "Down", "Left", "Right", "Enter", "Backspace", "Space", "Tab", "Shift", "LShift", "RShift", "Ctrl", "LCtrl", "RCtrl", "Home", "End", "PageUp", "PageDown",
        "Insert", "Delete", "Comma", "Period", "Slash", "Semicolon", "Quote", "LeftBracket", "RightBracket", "Minus", "Equals", "Backslash", "Backquote"}
ACTIONS = ("up", "down", "left", "right", "a", "b", "select", "start")
DEFAULT = {"schema": "ccs-player-settings/1", "keys": {"p1": {"up": "Up", "down": "Down", "left": "Left", "right": "Right", "a": "Z|Enter", "b": "X|Backspace", "select": "S", "start": "M"},
                                                       "p2": {"up": "I", "down": "K", "left": "J", "right": "L", "a": "H", "b": "G", "select": "T", "start": "Y"}},
           "display": {"aspect": "tv", "integer": False}, "swap_pads": False}
def settings_load() -> dict:
    try: s = json.load(open(data_path("player-settings.json"), encoding="utf-8"))
    except Exception: s = {}
    out = json.loads(json.dumps(DEFAULT))
    if isinstance(s, dict):
        for p in ("p1", "p2"):
            for a in ACTIONS:
                v = ((s.get("keys") or {}).get(p) or {}).get(a)
                if isinstance(v, str) and (v == "" or all(k in KEYS for k in v.split("|")) and len(v.split("|")) <= 2): out["keys"][p][a] = v
        d = s.get("display") or {}
        if d.get("aspect") in ("tv", "square"): out["display"]["aspect"] = d["aspect"]
        if isinstance(d.get("integer"), bool): out["display"]["integer"] = d["integer"]
        if isinstance(s.get("swap_pads"), bool): out["swap_pads"] = s["swap_pads"]
    return out
def settings_save(body: dict) -> dict:
    cur = settings_load(); keys = body.get("keys") if isinstance(body, dict) else None; bad = []
    if isinstance(keys, dict):
        for p in ("p1", "p2"):
            for a in ACTIONS:
                v = (keys.get(p) or {}).get(a)
                if v is None: continue
                if not isinstance(v, str) or len(v.split("|")) > 2 or not all(k in KEYS for k in v.split("|") if k) : bad.append(f"{p}.{a}"); continue
                cur["keys"][p][a] = v
    d = body.get("display") if isinstance(body, dict) else None
    if isinstance(d, dict):
        if d.get("aspect") in ("tv", "square"): cur["display"]["aspect"] = d["aspect"]
        if isinstance(d.get("integer"), bool): cur["display"]["integer"] = d["integer"]
    if isinstance(body.get("swap_pads") if isinstance(body, dict) else None, bool): cur["swap_pads"] = body["swap_pads"]
    if bad: return {"ok": False, "error": T("studio.play.these_keys_cannot_used_join_bad", bad=", ".join(bad))}
    p = data_path("player-settings.json"); os.makedirs(os.path.dirname(p), exist_ok=True); tmp = p + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f: json.dump(cur, f, indent=1); f.flush(); os.fsync(f.fileno())
    os.replace(tmp, p); return {"ok": True, "settings": cur}

# ---------------- Game Settings (the player's model: one record per exact game, the defaults; tools/player/core/gp.h) ----------------
SPEEDS = ("slow", "medium", "fast")
BUILTIN_DEFAULTS = {"rapid": {"p1": {"a": False, "b": False}, "p2": {"a": False, "b": False}, "speed": "medium"}}
def _gs_dir() -> str: return data_path("game-settings")
def _sha_ok(sha) -> bool: return isinstance(sha, str) and re.fullmatch(r"[0-9a-f]{64}", sha) is not None
def _atomic_json(path: str, obj) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True); tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f: f.write(json.dumps(obj, ensure_ascii=False, separators=(",", ":")) + "\n"); f.flush(); os.fsync(f.fileno())
    os.replace(tmp, path)
def clean_record(r) -> dict:
    """only well-formed choices (unknown keys dropped); False is a choice, a missing field means Use Default"""
    out: dict = {}
    if not isinstance(r, dict): return out
    rp = r.get("rapid")
    if isinstance(rp, dict):
        q: dict = {}
        for p in ("p1", "p2"):
            x = rp.get(p); y = {k: x[k] for k in ("a", "b") if isinstance(x, dict) and isinstance(x.get(k), bool)}
            if y: q[p] = y
        if rp.get("speed") in SPEEDS: q["speed"] = rp["speed"]
        if q: out["rapid"] = q
    c = r.get("controls")
    if isinstance(c, dict) and isinstance(c.get("swap_ab"), bool): out["controls"] = {"swap_ab": c["swap_ab"]}
    pi = r.get("picture")
    if isinstance(pi, dict):
        q = {}
        if pi.get("aspect") in ("tv", "square"): q["aspect"] = pi["aspect"]
        if isinstance(pi.get("integer"), bool): q["integer"] = pi["integer"]
        if q: out["picture"] = q
    return out
def clean_defaults(d) -> dict:
    out = json.loads(json.dumps(BUILTIN_DEFAULTS)); rp = d.get("rapid") if isinstance(d, dict) else None
    if isinstance(rp, dict):
        for p in ("p1", "p2"):
            for k in ("a", "b"):
                v = (rp.get(p) or {}).get(k) if isinstance(rp.get(p), dict) else None
                if isinstance(v, bool): out["rapid"][p][k] = v
        if rp.get("speed") in SPEEDS: out["rapid"]["speed"] = rp["speed"]
    return out
def defaults_load() -> dict:
    try: d = json.load(open(os.path.join(_gs_dir(), "defaults.json"), encoding="utf-8"))
    except Exception: d = None
    return clean_defaults(d if isinstance(d, dict) and d.get("schema") == "ccs-game-defaults/1" else None)
def defaults_save(body) -> dict:
    d = clean_defaults(body if isinstance(body, dict) else None)
    try: _atomic_json(os.path.join(_gs_dir(), "defaults.json"), {"schema": "ccs-game-defaults/1", **d})
    except OSError as e: return {"ok": False, "error": T("studio.play.defaults_could_not_saved_computer_earlier", error=e.strerror or e)}
    return {"ok": True, "defaults": d}
def record_load(sha: str) -> dict | None:
    try: r = json.load(open(os.path.join(_gs_dir(), sha + ".json"), encoding="utf-8"))
    except FileNotFoundError: return {}
    except Exception: return None   # unreadable: shown as such, never guessed
    if not isinstance(r, dict) or r.get("schema") != "ccs-game-prefs/1" or r.get("rom_content_sha256") != sha: return None
    return clean_record(r)
def record_save(sha: str, title, version, rec) -> dict:
    clean = clean_record(rec); path = os.path.join(_gs_dir(), sha + ".json")
    try:
        if not clean:
            if os.path.exists(path): os.remove(path)
            return {"ok": True, "record": {}}
        _atomic_json(path, {"schema": "ccs-game-prefs/1", "rom_content_sha256": sha, "title": str(title or "")[:200], "version": str(version or "")[:200], **clean})
    except OSError as e: return {"ok": False, "error": T("studio.play.game_settings_could_not_saved_computer", error=e.strerror or e)}
    return {"ok": True, "record": clean}

# ---------------- HTTP routes (desktop principal only; dispatched from ccs_backend.py) ----------------
def _desktop(h) -> bool:
    b = h._bearer(); return bool(b and b.get("desktop"))
def handle_get(h, path: str, qs: str):
    if not _desktop(h): return h._json(403, {"ok": False, "error": T("studio.play.play_pc_works_only_classic_cart")})
    if path == "/api/play/status": return h._json(200, status())
    if path == "/api/play/saves-wait":
        import urllib.parse
        q = urllib.parse.parse_qs(qs); sid = (q.get("session") or [""])[0]
        try: after = int((q.get("after") or ["0"])[0])
        except ValueError: after = 0
        return h._json(200, saves_wait(sid, after))
    if path == "/api/play/settings": return h._json(200, {"ok": True, "settings": settings_load()})
    if path == "/api/play/home-music": import home_music as HMU; return h._json(200, {"ok": True, **HMU.get(), "available": bool(HMU.asset())})   # this computer's HOME Music choice
    if path == "/api/play/game-defaults": return h._json(200, {"ok": True, "defaults": defaults_load()})
    if path == "/api/play/game-settings":
        import urllib.parse
        sha = (urllib.parse.parse_qs(qs).get("sha") or [""])[0]
        if not _sha_ok(sha): return h._json(400, {"ok": False, "error": T("studio.play.game_s_exact_identity_required")})
        rec = record_load(sha); disp = settings_load()["display"]
        if rec is None: return h._json(200, {"ok": True, "defaults": defaults_load(), "record": {}, "unreadable": True, "display": disp})
        return h._json(200, {"ok": True, "defaults": defaults_load(), "record": rec, "display": disp})
    if path == "/api/play/availability":
        import urllib.parse
        q = urllib.parse.parse_qs(qs); ids = [x for x in ",".join(q.get("ids", [""])).split(",") if x][:400]; ctx = {}; out = {}
        for vid in ids:
            r = rom_for(vid, "", ctx); out[vid] = {"playable": r["playable"], "code": r.get("code"), "reason": r.get("reason")}
        win = bool(launcher_exe())   # a single game plays in the shared player's own window (ClassicCartStudio.exe --play)
        return h._json(200, {"ok": True, "games": out, "player": win, "problem": None if win else T("studio.play.game_player_not_available_installation_run")})
    return h._json(404, {"ok": False, "error": T("studio.play.unknown_play_endpoint")})
def held_for(vid: str) -> dict:
    """the cartridge saves consoles had of this exact game file (vid), kept on this computer while it did not have it (save_sync.held_ready:
    the same game file, header and system as the console's player ran, this game player's core and core build, and the cartridge save size
    it reports). The page's saved-games model brings one in only where this computer has no save of the game; anything else stays kept"""
    import base64, save_sync as SY
    try: r = rom_for(vid, "", {})
    except Exception: return {"ok": True, "held": []}
    if not r.get("playable"): return {"ok": True, "held": []}
    try: items = SY.held_ready(r["content_sha256"], {}, None, vid)
    except Exception: items = []
    return {"ok": True, "content_sha256": r["content_sha256"], "title": (items[0].get("title") or "") if items else "",
            "held": [{"console": i["console"], "name": i["console_name"] or T("studio.console_names.console"), "sha256": i["sha256"], "size": i["size"], "b64": base64.b64encode(i["_bytes"]).decode("ascii")}
                     for i in items]}
def handle_post(h, path: str, body: dict):
    if not _desktop(h): return h._json(403, {"ok": False, "error": T("studio.play.play_pc_works_only_classic_cart")})
    body = body if isinstance(body, dict) else {}
    if path == "/api/play/home-music":
        import home_music as HMU; r = HMU.save(body.get("music") if isinstance(body.get("music"), str) else "")
        return h._json(200 if r.get("ok") else 400 if r.get("error") == T("studio.home_music.home_music_off") else 500, r)   # the refusal of a value other than on/off (the same message in every language)
    if path == "/api/play/direct":
        vid = body.get("id")
        if not isinstance(vid, str) or len(vid) > 40: return h._json(400, {"ok": False, "error": T("studio.play.game_required")})
        try: r = start_direct(vid, embed_pipe(body))
        except Exception as e: r = {"ok": False, "error": T("studio.play.game_could_not_start", error=e)}
        return h._json(200 if r.get("ok") else 409, r)
    if path == "/api/play/home":
        man, home = body.get("manifest"), body.get("home")
        if not isinstance(man, dict) or not isinstance(home, dict): return h._json(400, {"ok": False, "error": T("studio.play.collection_home_configuration_required")})
        try: r = start_home(man, home, embed_pipe(body), body.get("select") if isinstance(body.get("select"), str) else "")
        except Exception as e: r = {"ok": False, "error": T("studio.play.home_could_not_start", error=e)}
        return h._json(200 if r.get("ok") else 409, r)
    if path == "/api/play/home-refresh":
        man, home = body.get("manifest"), body.get("home")
        if not isinstance(man, dict) or not isinstance(home, dict): return h._json(400, {"ok": False, "error": T("studio.play.collection_home_configuration_required")})
        try: r = refresh_home(man, home)
        except Exception as e: r = {"ok": False, "error": T("studio.play.home_could_not_prepared_2", error=e)}
        return h._json(200 if r.get("ok") else 409, r)
    if path == "/api/play/saves-reply": r = saves_reply(body.get("session"), body.get("lines")); return h._json(200 if r.get("ok") else 409, r)
    if path == "/api/play/store": return h._json(200, store_op(body.get("session"), body))
    if path == "/api/saves/held":
        vid = body.get("id")
        if not isinstance(vid, str) or len(vid) > 40: return h._json(400, {"ok": False, "error": T("studio.play.game_required")})
        return h._json(200, held_for(vid))
    if path == "/api/saves/held-done":
        import save_sync as SY
        r = SY.held_done(str(body.get("console") or ""), str(body.get("content_sha256") or ""), str(body.get("sha256") or ""))
        return h._json(200 if r.get("ok") else 409, r)
    if path == "/api/saves/library/open": r = lib_open(body.get("purpose")); return h._json(200 if r.get("ok") else 409, r)
    if path == "/api/saves/library/store": return h._json(200, lib_store(body.get("session"), body))
    if path == "/api/saves/library/close": return h._json(200, lib_close(body.get("session")))
    if path == "/api/play/settings": r = owned_change(lambda: settings_save(body)); return h._json(200 if r.get("ok") else 409 if r.get("busy") else 400, r)
    if path == "/api/play/game-defaults": r = owned_change(lambda: defaults_save(body)); return h._json(200 if r.get("ok") else 409 if r.get("busy") else 500, r)
    if path == "/api/play/game-settings":
        sha = body.get("sha")
        if not _sha_ok(sha): return h._json(400, {"ok": False, "error": T("studio.play.game_s_exact_identity_required")})
        r = owned_change(lambda: record_save(sha, body.get("title"), body.get("version"), body.get("record"))); return h._json(200 if r.get("ok") else 409 if r.get("busy") else 500, r)
    return h._json(404, {"ok": False, "error": T("studio.play.unknown_play_endpoint")})
