r"""ClassicCartStudio.exe --play FILE (tools/desktop/ClassicCartStudio/PlayFile.cs, companion_app.py --play-session, play.play_session): the
built launcher started for real, with its backend (the installed ClassicCartStudioBackend.exe beside it, or, for a launcher built in a
checkout, this source through CCS_DEV/CCS_BACKEND_SOURCE) and the shared game player's page given here. A synthetic original game file (an
iNES file made here, not a real game, at a path with spaces and letters outside ASCII); a new data folder (CCS_STUDIO_DATA); no console, no
network. Windows are opened, so this runs in Windows Sandbox (never on a person's desktop).
  play        only the game player's window opens (no Classic Cart Studio window), with the game's own title and no HOME; the file's current
              bytes are played and never copied anywhere; its saves are the content's own in the data folder (the shared saved-games
              layout, bound to that data folder as its library); closing the window ends the command with 0; the file is unchanged, nothing
              is added to the library or a collection, and no run folder is left
  rebuilt     the same file name with new bytes: the next run plays the new bytes (their own saves)
  busy        a second --play while a game is open ends with 4 at once and leaves the open game as it is
  close early a close of the player's window the moment it shows (while the player is still starting) is never lost: it ends with 0
  studio open with a Classic Cart Studio open (its single-instance lock taken): a real one is never touched and its window is not brought
              forward; otherwise a stand-in holds the lock with its link pipe listening, and --play neither waits for it nor sends it anything
  refusals    no such file: 3; --play without a file: 2; a file without a header whose content no record knows: 3; no player page: 5 (a
              launcher built in a checkout only: an installed layout always has its own)
  python test_play_file.py --launcher <ClassicCartStudio.exe> --page <player page folder> [--site <built site>]
  Exit 0 = PASS."""
from __future__ import annotations
import argparse, ctypes, ctypes.wintypes as wt, hashlib, json, os, shutil, subprocess, sys, tempfile, threading, time
HERE = os.path.dirname(os.path.abspath(__file__))
ap = argparse.ArgumentParser(); ap.add_argument("--launcher", required=True); ap.add_argument("--page", required=True); ap.add_argument("--site")
A = ap.parse_args()
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{k}={'PASS' if v else 'FAIL'}" + (f" ({str(n)[:300]})" if n and not v else ""), flush=True)
def sha(b): return hashlib.sha256(b).hexdigest()
def game(seed: str) -> bytes:   # an iNES file made here: 32 KB of program and 8 KB of picture data from a hash chain (not a game; the player runs it as one)
    body = bytearray(); h = hashlib.sha256(("CCS-PLAY-FILE-TEST " + seed).encode()).digest()
    while len(body) < 40960: h = hashlib.sha256(h).digest(); body += h
    body = bytearray(body[:40960]); body[0x7FFC:0x7FFE] = b"\x00\x80"   # the reset vector points into the program
    return bytes([0x4E, 0x45, 0x53, 0x1A, 2, 1, 0, 0]) + bytes(8) + bytes(body)
T = tempfile.mkdtemp(prefix="ccs-playfile-"); DATA = os.path.join(T, "data")
FOLDER = os.path.join(T, "play test", "Ünïcödé gämes ✓"); os.makedirs(FOLDER); ROM = os.path.join(FOLDER, "Test Game.nes")
ENV = dict(os.environ, CCS_STUDIO_DATA=DATA, CCS_PLAYER_WEB=A.page, CCS_DEV="1", CCS_BACKEND_SOURCE=HERE, CCS_WORK=os.path.join(T, "work"), PYTHONDONTWRITEBYTECODE="1",
           PATH=os.path.dirname(sys.executable) + os.pathsep + os.environ.get("PATH", ""))
if A.site: ENV["CCS_STUDIO_SITE"] = A.site
ENV.pop("CCS_HOST_TOKEN", None)
INSTALLED = os.path.isfile(os.path.join(os.path.dirname(os.path.abspath(A.launcher)), "ClassicCartStudioBackend.exe"))   # the launcher's own backend beside it
if INSTALLED: ENV.pop("CCS_DEV", None); ENV.pop("CCS_BACKEND_SOURCE", None); ENV.pop("CCS_PLAYER_WEB", None)
U = ctypes.windll.user32
def windows_of(pid):
    out = []
    @ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
    def cb(h, l):
        p = wt.DWORD(); U.GetWindowThreadProcessId(h, ctypes.byref(p))
        if p.value == pid and U.IsWindowVisible(h):
            n = U.GetWindowTextLengthW(h); b = ctypes.create_unicode_buffer(n + 1); U.GetWindowTextW(h, b, n + 1); out.append((h, b.value))
        return True
    U.EnumWindows(cb, 0); return out
def launch(*args): return subprocess.Popen([A.launcher] + list(args), env=ENV)
def player_window(p, title="Test Game", timeout=90):   # the --play window: the launcher's own, with the game's title
    t0 = time.time()
    while time.time() - t0 < timeout and p.poll() is None:
        w = [x for x in windows_of(p.pid) if x[1] == title]
        if w: return w[0][0]
        time.sleep(0.1)
    return None
def close_window(p, h):
    """the window's close button (WM_CLOSE), again every 2 s until the command has ended (a page still starting up may not take it yet)"""
    t0 = time.time()
    while p.poll() is None and time.time() - t0 < 40:
        U.PostMessageW(h, 0x0010, 0, 0)
        for _ in range(8):
            if p.poll() is not None: return
            time.sleep(0.25)
def opened(cs, timeout=180):   # the page has opened this content's game: its own saves folder in the data folder (a slow machine takes a while)
    t0 = time.time(); p = os.path.join(DATA, "games", "c-" + cs, "identity.json")
    while time.time() - t0 < timeout:
        if os.path.isfile(p): return True
        time.sleep(0.25)
    return False
def files_of(d):
    out = []
    for r, _ds, fs in os.walk(d):
        for f in fs:
            if f in ("saves-writer.lock",) or "webview2-player" in r: continue
            out.append(os.path.join(r, f))
    return out
try:
    rom1 = game("one"); open(ROM, "wb").write(rom1); before = sha(open(ROM, "rb").read()); cs1 = sha(rom1[16:])
    # ---- play
    p = launch("--play", ROM); h = player_window(p)
    wins = windows_of(p.pid)
    ok("play_opens_only_the_player_window", h is not None and len(wins) == 1, wins)
    ok("play_no_studio_window", not any(t.startswith("Classic Cart Studio") for _, t in wins), wins)
    ok("play_opens_the_game", opened(cs1))   # the page binds the data folder, opens the game and shows its start choices
    # ---- busy, while the first is open
    t0 = time.time(); q = subprocess.run([A.launcher, "--play", ROM, "--quiet"], env=ENV); took = time.time() - t0
    ok("busy_second_play_ends_with_4_at_once", q.returncode == 4 and took < 30, (q.returncode, took))
    ok("busy_the_open_game_is_left_as_it_is", p.poll() is None and player_window(p, timeout=5) == h)
    close_window(p, h); rc = p.wait(60)
    ok("play_close_ends_with_0", rc == 0, rc)
    ok("play_file_unchanged", sha(open(ROM, "rb").read()) == before)
    ok("play_never_copies_the_file", not any(open(f, "rb").read() == rom1 for f in files_of(DATA)) and not os.path.exists(os.path.join(DATA, "play")))
    ok("play_nothing_added_to_the_library", not os.path.exists(os.path.join(DATA, "personal", "index.json")) and not os.path.exists(os.path.join(DATA, "personal", "library-store.json")))
    root = json.load(open(os.path.join(DATA, "ccs-root.json"), encoding="utf-8")) if os.path.isfile(os.path.join(DATA, "ccs-root.json")) else {}
    ident = os.path.join(DATA, "games", "c-" + cs1, "identity.json")
    ok("play_saves_are_the_contents_own_in_the_data_folder", root.get("kind") == "library" and os.path.isfile(ident) and json.load(open(ident, encoding="utf-8")).get("content_sha256") == cs1, (root, os.listdir(os.path.join(DATA, "games")) if os.path.isdir(os.path.join(DATA, "games")) else None))
    ok("play_title_is_the_file_name", h is not None)
    # ---- rebuilt under the same name: the new bytes
    rom2 = game("two"); open(ROM, "wb").write(rom2); cs2 = sha(rom2[16:])
    p = launch("--play", ROM); h = player_window(p); opened(cs2)
    close_window(p, h) if h else None; rc = p.wait(60)
    ok("rebuilt_file_plays_its_new_bytes", os.path.isdir(os.path.join(DATA, "games", "c-" + cs2)), os.listdir(os.path.join(DATA, "games")))
    ok("rebuilt_close_ends_with_0", rc == 0, rc)
    # ---- the window's close the moment the window shows, while the player is still starting: one close, never lost
    p = launch("--play", ROM); t0 = time.time(); hw = None
    while hw is None and p.poll() is None and time.time() - t0 < 60:
        w = [x for x in windows_of(p.pid) if x[1] == "Test Game"]; hw = w[0][0] if w else None
    if hw: U.PostMessageW(hw, 0x0010, 0, 0)
    try: rc = p.wait(40)
    except subprocess.TimeoutExpired: rc = None
    ok("close_as_the_window_shows_ends_with_0", hw is not None and rc == 0, (hw is not None, rc))
    if rc is None: p.kill(); p.wait(30)
    # ---- a running Classic Cart Studio (its single-instance lock and link pipe): --play neither uses nor contacts it
    K = ctypes.windll.kernel32; K.CreateMutexW.restype = wt.HANDLE; K.CreateNamedPipeW.restype = wt.HANDLE
    mx = K.CreateMutexW(None, True, "Local\\ClassicCartStudio.Main"); real = K.GetLastError() == 183
    if real:
        U.GetForegroundWindow.restype = wt.HWND
        def fg_pid():
            q = wt.DWORD(); U.GetWindowThreadProcessId(U.GetForegroundWindow(), ctypes.byref(q)); return q.value
        before_fg = fg_pid(); p = launch("--play", ROM); h = player_window(p)
        ok("studio_open_play_still_opens_the_player", h is not None)
        studio_fg = fg_pid() not in (before_fg, p.pid, 0) and "ClassicCartStudio" in subprocess.run(["tasklist", "/FI", f"PID eq {fg_pid()}", "/FO", "CSV", "/NH"], capture_output=True, text=True).stdout
        close_window(p, h); rc = p.wait(60)
        ok("studio_open_its_window_not_brought_forward", rc == 0 and not studio_fg, (rc, studio_fg))
        K.CloseHandle(mx)
    else:
        got = []; rid = hashlib.sha256(os.path.abspath(DATA).rstrip("\\/").upper().encode("utf-8")).digest()[:8].hex()
        mx2 = K.CreateMutexW(None, True, "Local\\ClassicCartStudio.Main." + rid)
        PIPE = K.CreateNamedPipeW("\\\\.\\pipe\\ClassicCartStudio.ipc." + rid, 0x00000001, 0, 1, 8192, 8192, 0, None)
        def listen():
            if K.ConnectNamedPipe(PIPE, None) or K.GetLastError() == 535: got.append("connected")
        th = threading.Thread(target=listen, daemon=True); th.start()
        p = launch("--play", ROM); h = player_window(p)
        ok("studio_open_play_still_opens_the_player", h is not None)
        time.sleep(3); close_window(p, h) if h else None; rc = p.wait(60); time.sleep(0.5)
        ok("studio_open_nothing_sent_to_studio", rc == 0 and got == [], (rc, got))
        K.CreateFileW.restype = wt.HANDLE
        c = K.CreateFileW("\\\\.\\pipe\\ClassicCartStudio.ipc." + rid, 0x40000000, 0, None, 3, 0, None)
        th.join(10)
        if c and c != wt.HANDLE(-1).value: K.CloseHandle(c)
        K.CloseHandle(PIPE); K.ReleaseMutex(mx2); K.CloseHandle(mx2); K.ReleaseMutex(mx); K.CloseHandle(mx)
    # ---- refusals (--quiet: no message window)
    ok("missing_file_3", subprocess.run([A.launcher, "--play", os.path.join(FOLDER, "not here.nes"), "--quiet"], env=ENV).returncode == 3)
    ok("usage_2", subprocess.run([A.launcher, "--play", "--quiet"], env=ENV).returncode == 2)
    unknown = os.path.join(FOLDER, "headerless unknown.unh"); open(unknown, "wb").write(rom1[16:])
    ok("headerless_unknown_3", subprocess.run([A.launcher, "--play", unknown, "--quiet"], env=ENV).returncode == 3)
    if not INSTALLED:
        env5 = dict(ENV); env5["CCS_PLAYER_WEB"] = os.path.join(T, "no player page")
        ok("no_player_5", subprocess.run([A.launcher, "--play", ROM, "--quiet"], env=env5).returncode == 5)
    else: print("no_player_5=SKIPPED (an installed layout always has its own player page; not a pass)", flush=True)
    rel = subprocess.run([A.launcher, "--play", os.path.join("Ünïcödé gämes ✓", "not here either.nes"), "--quiet"], env=ENV, cwd=os.path.dirname(FOLDER)).returncode
    ok("relative_path_from_the_command_folder", rel == 3)
    env_old = dict(ENV); env_old["NES_STUDIO_DATA"] = DATA
    ok("old_data_name_refused_2", subprocess.run([A.launcher, "--play", ROM, "--quiet"], env=env_old).returncode == 2)
    ok("refusals_leave_no_run_folders", not os.path.exists(os.path.join(DATA, "play")))
finally:
    shutil.rmtree(T, ignore_errors=True)
n = sum(1 for _, v in checks if v); print(f"RESULT: {'PASS' if n == len(checks) else 'FAIL'} ({n}/{len(checks)} checks)")
sys.exit(0 if n == len(checks) else 1)
