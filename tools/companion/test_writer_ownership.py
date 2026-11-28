r"""One writer per data folder's saved games, through the app's real routes, in new temporary data folders (never a person's), with separate
processes: the --play game's backend (companion_app.py --play-session, play.play_session: it holds the writer for the whole game), a Full
Studio Backup restore (studio_backup.restore), its Try Again (studio_backup.recover), a Game Saves import (saves_transfer.apply), the
player's settings (play.owned_change) and the app's own game player start (play._start, with a stand-in for the player program).
  guard first    a restore's hold taken first: a --play game started meanwhile is refused (exit 4) before it reads or writes anything
  player first   a --play game open: restore, import, Try Again, settings and the app's own player are refused; nothing is changed
  the review     inside the restore's hold, another process cannot take the writer, and the restore's own write goes ahead alone
  two folders    a --play game in one data folder and a restore in another both go ahead
  crash          a holder that is killed lets go at once: the next restore goes ahead (nothing judged by a lock file's age)
  app player     the app's own game player holds the writer for its whole run and lets go when it ends
  python test_writer_ownership.py      Exit 0 = PASS. (CCS_TEST_TMP: where the temporary data folders go.)"""
from __future__ import annotations
import base64, hashlib, json, os, shutil, subprocess, sys, tempfile, time, zipfile
HERE = os.path.dirname(os.path.abspath(__file__))
TMP = tempfile.mkdtemp(prefix="ccs-writer-", dir=os.environ.get("CCS_TEST_TMP") or None)
ROOT_A = os.path.join(TMP, "data-a"); os.makedirs(ROOT_A)
os.environ["CCS_STUDIO_DATA"] = ROOT_A; os.environ["CCS_WORK"] = os.path.join(TMP, "work")
sys.path.insert(0, HERE); sys.path.insert(0, os.path.join(HERE, "..", "rom-pipeline"))
import common, play, studio_backup as sb, saves_transfer as st, ccs_save_store as SS   # noqa: E402
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{'PASS' if v else 'FAIL'} {k}" + (f"  ({str(n)[:300]})" if n and not v else ""), flush=True)
def snap(d):   # every file of the data folder except the writer's own lock file and the app's diagnostic log (logs/: not saved games)
    out = {}
    for r, _ds, fs in os.walk(d):
        if os.path.relpath(r, d).split(os.sep)[0] == "logs": continue
        for f in fs:
            if f == SS.WRITER_FILE: continue
            p = os.path.join(r, f); out[os.path.relpath(p, d)] = hashlib.sha256(open(p, "rb").read()).hexdigest()
    return out
A = hashlib.sha256(b"writer test game").hexdigest()
def backup(root) -> tuple[str, dict]:   # a Full Studio Backup holding one game's cartridge save (made-up bytes)
    z = os.path.join(TMP, f"backup-{os.urandom(3).hex()}.ccs")
    with zipfile.ZipFile(z, "w") as f: f.writestr(f"progress/{A}/cart.sav", b"\xAB" * 8192)
    return z, {"data": {}, "progress": [f"progress/{A}/cart.sav"], "manifest": {}}
def dp(root): return lambda *p: os.path.join(root, *p)
PAGE = os.path.join(TMP, "page"); os.makedirs(PAGE)
for f in play.WEB_FILES: open(os.path.join(PAGE, f), "wb").write(b"")   # the player page's files (the backend only checks they are there)
ROM = os.path.join(TMP, "Writer Test.nes")
body = bytearray(); h = hashlib.sha256(b"writer rom").digest()
while len(body) < 40960: h = hashlib.sha256(h).digest(); body += h
open(ROM, "wb").write(bytes([0x4E, 0x45, 0x53, 0x1A, 2, 1, 0, 0]) + bytes(8) + bytes(body[:40960]))
def session(root):
    """the --play game's backend for this data folder, in its own process: (process, its first line)"""
    env = dict(os.environ, CCS_STUDIO_DATA=root, CCS_PLAYER_WEB=PAGE, PYTHONDONTWRITEBYTECODE="1"); env.pop("CCS_HOST_TOKEN", None)
    p = subprocess.Popen([sys.executable, "-I", "-B", os.path.join(HERE, "companion_app.py"), "--play-session", ROM], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, env=env, cwd=HERE, text=True, encoding="utf-8")
    first = json.loads(p.stdout.readline() or "{}"); return p, first
def end(p):
    try: p.stdin.write('{"op":"end"}\n'); p.stdin.flush(); p.stdin.close()
    except OSError: pass
    try: return p.wait(30)
    except subprocess.TimeoutExpired: p.kill(); return None
def guard_child(root):
    """a restore's hold (studio_backup.player_state) taken in another process: (process, its state)"""
    code = ("import sys;sys.path.insert(0,sys.argv[1]);sys.path.insert(0,sys.argv[1]+'/../rom-pipeline');import studio_backup as sb\n"
            "with sb.player_state() as s:\n print(s,flush=True); sys.stdin.readline()\n")   # its data folder: CCS_STUDIO_DATA, as the app's own
    p = subprocess.Popen([sys.executable, "-I", "-B", "-c", code, HERE, root], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, env=dict(os.environ, CCS_STUDIO_DATA=root))
    return p, p.stdout.readline().strip()
def writer_child(root):
    code = "import sys;sys.path.insert(0,sys.argv[1]);import ccs_save_store as S;h=S.hold_writer(sys.argv[2]);print('held',flush=True);sys.stdin.readline()"
    p = subprocess.Popen([sys.executable, "-I", "-B", "-c", code, HERE, root], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
    return p, p.stdout.readline().strip()
def try_writer(root) -> str:   # another process asks for the writer once: "got" or why not
    code = "import sys;sys.path.insert(0,sys.argv[1]);import ccs_save_store as S\ntry:\n S.hold_writer(sys.argv[2]).release(); print('got')\nexcept S.StoreError as e: print(e.code)"
    return subprocess.run([sys.executable, "-I", "-B", "-c", code, HERE, root], capture_output=True, text=True).stdout.strip()
def pending_journal(root):   # an earlier restore whose rollback could not finish, naming saved progress (as Try Again finds it)
    tx = "20261127-000000-0badc0de"; t = os.path.join(root, "saves", A, "cart.sav"); os.makedirs(os.path.dirname(t), exist_ok=True); open(t, "wb").write(b"\x11" * 8192)
    sb._journal_write(dp(root), tx, [{"target": t, "action": "add", "label": "progress", "before": None, "after": hashlib.sha256(b"\x11" * 8192).hexdigest(), "applied": True}], "rollback incomplete")
    return tx
try:
    # ---- guard first: a restore's hold, then a --play game: refused before it reads or writes anything
    g, s0 = guard_child(ROOT_A); before = snap(ROOT_A)
    p, first = session(ROOT_A); rc = end(p) if first.get("ready") else p.wait(30)   # a game that started anyway is ended (and recorded as such)
    ok("guard_first_the_restore_holds", s0 == "closed", s0)
    ok("guard_first_play_refused_with_4", first.get("exit") == 4 and rc == 4, (first, rc))
    aft = snap(ROOT_A); ok("guard_first_play_changed_no_saved_games", aft == before, {k: (before.get(k), aft.get(k)) for k in set(before) | set(aft) if before.get(k) != aft.get(k)})
    g.stdin.write("\n"); g.stdin.flush(); g.wait(30)
    p, first = session(ROOT_A); ok("guard_released_play_starts", first.get("ready") is True, first); end(p)
    # ---- player first: a --play game holds the data folder; every route that writes saved games is refused, nothing changes
    p, first = session(ROOT_A); ok("player_first_play_holds", first.get("ready") is True, first)
    z, info = backup(ROOT_A); before = snap(ROOT_A)
    r = sb.restore(dp(ROOT_A), z, info); ok("player_first_restore_refused", not r.get("ok") and r.get("nothing_changed") and r.get("player") == "open", r)
    gz = os.path.join(TMP, "game-saves.zip"); SRC = os.path.join(TMP, "data-src"); os.makedirs(os.path.join(SRC, "saves", A))   # a Game Saves file the app's own export makes
    open(os.path.join(SRC, "saves", A, "cart.sav"), "wb").write(b"\xCD" * 8192); ex = st.export(dp(SRC), gz, None, "0.12.0"); ok("import_file_made", ex.get("ok"), ex)
    try: tok = st.read(gz)["token"]
    except Exception as e: tok = None; ok("import_file_reads", False, e)
    r = st.apply(dp(ROOT_A), gz, tok, {}); ok("player_first_import_refused", not r.get("ok") and r.get("nothing_changed") and r.get("player") == "open", r)
    change = getattr(play, "owned_change", lambda f: f())   # the settings route's own way of writing them
    r = change(lambda: play.settings_save({"swap_pads": True})); ok("player_first_settings_refused", not r.get("ok") and r.get("busy"), r)
    ok("player_first_nothing_changed", snap(ROOT_A) == before)
    tx = pending_journal(ROOT_A); before = snap(ROOT_A)
    r = sb.recover(dp(ROOT_A), tx); ok("player_first_try_again_refused", not r.get("ok") and r.get("blocked") and r.get("player") == "open", r)
    ok("player_first_try_again_nothing_changed", snap(ROOT_A) == before)
    end(p)
    r = sb.recover(dp(ROOT_A), tx); ok("closed_try_again_goes_ahead", r.get("ok"), r)
    r = sb.restore(dp(ROOT_A), z, info); ok("closed_restore_goes_ahead", r.get("ok") and open(os.path.join(ROOT_A, "saves", A, "cart.sav"), "rb").read() == b"\xAB" * 8192, r)
    r = change(lambda: play.settings_save({"swap_pads": True})); ok("closed_settings_go_ahead", r.get("ok"), r)
    # ---- the review's case: inside the restore's hold another process cannot take the writer; the restore's write goes ahead alone
    with sb.player_state() as stt:   # ROOT_A is this process's data folder
        other = try_writer(ROOT_A)
        t = os.path.join(ROOT_A, "saves", "a" * 64, "cart.sav"); os.makedirs(os.path.dirname(t), exist_ok=True)
        it = sb.Item(t, b"INERT RESTORED PROGRESS", "progress", sha="a" * 64, file="cart.sav", title="Synthetic Fixture"); it.action = "add"
        r = sb.apply_items(dp(ROOT_A), [it], {}, "import")
    ok("review_guard_closed_and_held", stt == "closed" and other == "busy", (stt, other))
    ok("review_write_alone", r.get("ok"), r)
    ok("review_released_after", try_writer(ROOT_A) == "got")
    # ---- two data folders: a --play game in one, a restore in the other
    ROOT_B = os.path.join(TMP, "data-b"); os.makedirs(ROOT_B)
    p, first = session(ROOT_B); z2, info2 = backup(ROOT_A)
    os.remove(os.path.join(ROOT_A, "saves", A, "cart.sav"))
    r = sb.restore(dp(ROOT_A), z2, info2); ok("two_folders_both_go_ahead", first.get("ready") is True and r.get("ok"), (first, r)); end(p)
    # ---- crash: a holder killed while it holds the writer lets go at once
    w, s1 = writer_child(ROOT_A); held = try_writer(ROOT_A); w.kill(); w.wait(30)
    ok("crash_the_holder_held", s1 == "held" and held == "busy", (s1, held))
    os.remove(os.path.join(ROOT_A, "saves", A, "cart.sav"))
    r = sb.restore(dp(ROOT_A), z2, info2); ok("crash_released_restore_goes_ahead", r.get("ok"), r)
    # ---- the app's own game player: the writer is held for its whole run (a stand-in program instead of the player) and let go after it
    real_popen, real_bin = play.subprocess.Popen, play.player_binary
    play.player_binary = lambda: sys.executable
    play.subprocess.Popen = lambda args, **k: real_popen([sys.executable, "-c", "import time;time.sleep(6)"], **k)
    try: r = play._start("direct", "Stand-in", [{"id": "x", "title": "x", "rom": ROM, "header_hex": "", "content_sha256": A, "unavailable": ""}], direct_id="x")
    finally: play.subprocess.Popen, play.player_binary = real_popen, real_bin
    ok("app_player_started", r.get("ok"), r)
    ok("app_player_holds_the_writer", try_writer(ROOT_A) == "busy")
    z3, info3 = backup(ROOT_A); before = snap(ROOT_A)
    r = sb.restore(dp(ROOT_A), z3, info3); ok("app_player_restore_refused", not r.get("ok") and r.get("player") == "open" and snap(ROOT_A) == before, r)
    p, first = session(ROOT_A); rc = end(p) if first.get("ready") else p.wait(30); ok("app_player_play_refused_4", first.get("exit") == 4 and rc == 4, (first, rc))
    t0 = time.time()
    while play._running() and time.time() - t0 < 30: time.sleep(0.2)
    time.sleep(0.5); ok("app_player_ended_lets_go", try_writer(ROOT_A) == "got")
finally:
    shutil.rmtree(TMP, ignore_errors=True)
n = sum(1 for _, v in checks if v); print(f"RESULT: {'PASS' if n == len(checks) else 'FAIL'} ({n}/{len(checks)} checks)")
sys.exit(0 if n == len(checks) else 1)
