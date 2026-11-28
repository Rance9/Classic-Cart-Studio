r"""ClassicCartStudio.exe --play FILE on the shared player, the backend's part (companion_app.py --play-session, play.play_session), driven
over its pipes as the launcher drives it; no window. A synthetic iNES file made here (not a game), a new data folder (CCS_STUDIO_DATA),
no console, no network.
  ready         the file is read once, now: the first line carries its identity and bytes and the player page's folder; the file is unchanged
                and nothing is copied anywhere
  refusals      no such file 3; too small 3; a file without a header whose content no record knows 3; the page missing 5
  one writer    while one session holds the data folder's saved games, a second ends with 4 and changes nothing; after the first ends (or
                is killed: the operating system lets go) the next one starts
  store         list, limits, a put read back, through the real store; a path outside the saved games is refused
  native lock   an earlier native player's session.lock that a program holds open is "live" (and is not taken); an abandoned one is "held"
                by the session, so no other program can open it meanwhile; after the session ends it is free again; the file stays
  exchange      an export is a new file in Documents\Classic Cart Studio\Saved Progress\<game>, listed and read back (a scratch Documents)
  python test_play_session.py --page <player page folder>        Exit 0 = PASS."""
from __future__ import annotations
import argparse, base64, ctypes, ctypes.wintypes as wt, hashlib, json, os, shutil, subprocess, sys, tempfile, time
HERE = os.path.dirname(os.path.abspath(__file__))
ap = argparse.ArgumentParser(); ap.add_argument("--page", required=True); A = ap.parse_args()
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{'PASS' if v else 'FAIL'} {k}" + (f"  ({str(n)[:300]})" if n and not v else ""), flush=True)
def sha(b): return hashlib.sha256(b).hexdigest()
def game(seed: str) -> bytes:
    body = bytearray(); h = hashlib.sha256(("CCS-PLAY-SESSION-TEST " + seed).encode()).digest()
    while len(body) < 40960: h = hashlib.sha256(h).digest(); body += h
    body = bytearray(body[:40960]); body[0x7FFC:0x7FFE] = b"\x00\x80"
    return bytes([0x4E, 0x45, 0x53, 0x1A, 2, 1, 0, 0]) + bytes(8) + bytes(body)
T = tempfile.mkdtemp(prefix="ccs-play-session-", dir=os.environ.get("CCS_TEST_TMP")); DATA = os.path.join(T, "data"); DOCS = os.path.join(T, "docs")
os.makedirs(DOCS); ROM = os.path.join(T, "files", "Test Game.nes"); os.makedirs(os.path.dirname(ROM)); rom = game("one"); open(ROM, "wb").write(rom); cs = sha(rom[16:])
ENV = dict(os.environ, CCS_STUDIO_DATA=DATA, CCS_DEV="1", CCS_WORK=os.path.join(T, "work"), CCS_PLAYER_WEB=A.page, CCS_TEST_DOCUMENTS=DOCS); ENV.pop("CCS_HOST_TOKEN", None)
class Session:
    def __init__(self, path, env=None):
        self.p = subprocess.Popen([sys.executable, "-u", os.path.join(HERE, "companion_app.py"), "--play-session", path], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, env=env or ENV, cwd=HERE)
        self.first = json.loads(self.p.stdout.readline() or b"{}"); self.n = 0
    def call(self, op, **kw):
        self.n += 1; self.p.stdin.write((json.dumps(dict(kw, id=self.n, op=op)) + "\n").encode()); self.p.stdin.flush()
        return json.loads(self.p.stdout.readline())
    def end(self):
        try: self.p.stdin.write(b'{"op":"end"}\n'); self.p.stdin.flush(); self.p.stdin.close()
        except OSError: pass
        return self.p.wait(30)
k32 = ctypes.WinDLL("kernel32", use_last_error=True); k32.CreateFileW.restype = wt.HANDLE
k32.CreateFileW.argtypes = [wt.LPCWSTR, wt.DWORD, wt.DWORD, wt.LPVOID, wt.DWORD, wt.DWORD, wt.HANDLE]
def hold_open(p):   # a program holding a native lock open, as the native player does (no sharing)
    return k32.CreateFileW(p, 0x40000000, 0, None, 4, 0x80, None)
try:
    before = sha(open(ROM, "rb").read())
    s = Session(ROM); f = s.first
    ok("ready_carries_the_identity_and_bytes", f.get("ready") and f["game"]["content_sha256"] == cs and base64.b64decode(f["rom"]) == rom and f["game"]["title"] == "Test Game", {k: f.get(k) for k in ("ready", "exit", "message")})
    ok("ready_names_the_page", os.path.normcase(f.get("page") or "") == os.path.normcase(A.page))
    ok("file_unchanged_and_never_copied", sha(open(ROM, "rb").read()) == before and not any(open(os.path.join(d, x), "rb").read() == rom for d, _, fs in os.walk(DATA) for x in fs if x != "saves-writer.lock"))   # the held lock cannot even be read
    r = s.call("limits"); ok("store_limits", r.get("ok") and r["value"] == {"files": 4000, "bytes": 268435456}, r)
    r = s.call("apply", job={"op": "put", "p": "/data/ccs-root.json", "bytes": base64.b64encode(b'{"x":1}').decode()}); g = s.call("get", p="/data/ccs-root.json")
    ok("store_put_read_back", r.get("ok") and base64.b64decode(g["value"]) == b'{"x":1}', (r, g))
    r = s.call("get", p="/data/library.json"); ok("outside_the_saved_games_refused", not r.get("ok"), r)
    s2 = Session(ROM); ok("second_session_ends_with_4", s2.first.get("exit") == 4 and s2.p.wait(30) == 4, s2.first)
    # native locks: one held by a program, one abandoned
    live_dir, dead_dir = os.path.join(DATA, "saves", "a" * 64), os.path.join(DATA, "saves", "b" * 64)
    os.makedirs(live_dir); os.makedirs(dead_dir); open(os.path.join(dead_dir, "session.lock"), "wb").close()
    h = hold_open(os.path.join(live_dir, "session.lock"))
    r1 = s.call("lockState", p=f"/data/saves/{'a' * 64}/session.lock"); r2 = s.call("lockState", p=f"/data/saves/{'b' * 64}/session.lock")
    ok("held_native_lock_is_live", r1.get("value") == "live", r1); ok("abandoned_native_lock_is_held_by_the_session", r2.get("value") == "held", r2)
    h2 = hold_open(os.path.join(dead_dir, "session.lock")); ok("no_other_program_opens_it_meanwhile", h2 in (None, wt.HANDLE(-1).value), h2)
    r = s.call("lockState", p="/data/saves/../session.lock"); ok("a_lock_path_outside_the_saves_refused", not r.get("ok"), r)
    # the exchange folder
    r = s.call("exchangeExport", bytes=base64.b64encode(b"PK-test").decode()); l = s.call("exchangeList")
    ok("export_written_and_listed", r.get("ok") and l.get("ok") and len(l["value"]["files"]) == 1 and r["value"]["where"].startswith(DOCS), (r, l))
    rd = s.call("exchangeRead", name=l["value"]["files"][0]["name"]); ok("export_read_back", rd.get("ok") and base64.b64decode(rd["value"]) == b"PK-test", rd)
    rd = s.call("exchangeRead", name="..\\x.zip"); ok("unlisted_name_refused", not rd.get("ok"), rd)
    ok("first_session_ends_with_0", s.end() == 0)
    k32.CloseHandle(h)
    h3 = hold_open(os.path.join(dead_dir, "session.lock")); ok("abandoned_lock_free_again_after_the_session", h3 not in (None, wt.HANDLE(-1).value)); k32.CloseHandle(h3)
    ok("lock_files_never_removed", os.path.exists(os.path.join(dead_dir, "session.lock")) and os.path.exists(os.path.join(live_dir, "session.lock")))
    # killed while holding: the next starts
    s3 = Session(ROM); ok("third_session_starts", s3.first.get("ready")); s3.p.kill(); s3.p.wait(30)
    s4 = Session(ROM); ok("after_a_killed_session_the_next_starts", s4.first.get("ready"), s4.first); s4.end()
    # refusals
    ok("missing_file_3", Session(os.path.join(T, "files", "nope.nes")).first.get("exit") == 3)
    small = os.path.join(T, "files", "small.nes"); open(small, "wb").write(rom[:100]); ok("too_small_3", Session(small).first.get("exit") == 3)
    unknown = os.path.join(T, "files", "headerless.unh"); open(unknown, "wb").write(rom[16:]); ok("headerless_unknown_3", Session(unknown).first.get("exit") == 3)
    ok("missing_page_5", Session(ROM, dict(ENV, CCS_PLAYER_WEB=os.path.join(T, "no page"))).first.get("exit") == 5)
finally:
    shutil.rmtree(T, ignore_errors=True)
n = sum(1 for _, v in checks if v); print(f"RESULT: {'PASS' if n == len(checks) else 'FAIL'} ({n}/{len(checks)} checks)")
sys.exit(0 if n == len(checks) else 1)
