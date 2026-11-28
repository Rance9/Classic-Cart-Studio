"""ccs_save_store.py: Classic Cart Studio's save store for the shared saved-games model. Ordinary use; only the saved games' names in the
data folder; two data folders never see each other (CCS_STUDIO_DATA isolation); links and junctions refused at every level and after a
completed replacement; complete writes with every fault keeping the previous save; the staging copy removed only where the chain is still
ours. Every case uses a new temporary folder and made-up files.   python tools/companion/test_ccs_save_store.py   (CCS_TEST_TMP=<scratch>)
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import hashlib, os, sys, tempfile, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import ccs_save_store as S   # noqa: E402

try: import _winapi
except ImportError: _winapi = None
ROOT = tempfile.mkdtemp(prefix="ccs-store-", dir=os.environ.get("CCS_TEST_TMP") or None)
_n = [0]

def junction(target: str, link: str) -> None:
    if _winapi is None: raise unittest.SkipTest("junctions are a Windows feature")
    _winapi.CreateJunction(target, link)

def snap(d: str) -> dict:
    out = {}
    for b, ds, fs in os.walk(d):
        for f in fs:
            p = os.path.join(b, f)
            with open(p, "rb") as h: out[os.path.relpath(p, d)] = hashlib.sha256(h.read()).hexdigest()
    return out

def data_folder() -> str:
    _n[0] += 1; d = os.path.join(ROOT, f"data{_n[0]}"); os.makedirs(d)
    with open(os.path.join(d, "library.json"), "w") as f: f.write('{"collections":"not saves"}')
    return d

def put(s, p, b): return s.apply({"op": "put", "p": p, "bytes": b})
def wr(p, b):
    with open(p, "wb") as f: f.write(b)
def rd(p):
    with open(p, "rb") as f: return f.read()

class Store(unittest.TestCase):
    def refused(self, fn, code=None):
        with self.assertRaises(S.StoreError) as cm: fn()
        if code: self.assertEqual(cm.exception.code, code, cm.exception.ccs_why)
        self.assertTrue(cm.exception.ccs_why)

    def test_ordinary_saves(self):
        d = data_folder(); s = S.for_studio_data(d)
        put(s, "/data/games/abc/builds/x/slot1.ccsstate", b"one"); put(s, "/data/games/abc/builds/x/slot1.ccsstate", b"two")
        self.assertEqual(s.get("/data/games/abc/builds/x/slot1.ccsstate"), b"two")
        put(s, "/data/player-settings.json", b"{}")
        self.assertEqual(sorted(p for p, _ in s.all()), ["/data/games/abc/builds/x/slot1.ccsstate", "/data/player-settings.json"])
        s.apply({"op": "move", "p": "/data/games/abc/builds/x/slot1.ccsstate", "to": "/data/games/abc/builds/x/slot2.ccsstate"})
        self.assertIsNone(s.get("/data/games/abc/builds/x/slot1.ccsstate"))
        self.refused(lambda: s.apply({"op": "move", "p": "/data/games/abc/builds/x/nothing", "to": "/data/games/y"}), "missing")
        s.apply({"op": "del", "p": "/data/games/abc/builds/x/slot2.ccsstate"}); s.apply({"op": "del", "p": "/data/games/abc/builds/x/never"})
        self.assertEqual([p for p, _ in s.all()], ["/data/player-settings.json"])

    def test_list_gives_names_and_sizes_without_opening_a_file(self):
        d = data_folder(); s = S.for_studio_data(d)
        put(s, "/data/saves/" + "a" * 64 + "/cart.sav", b"FOREIGN-PRIVATE"); put(s, "/data/ccs-root.json", b"{}")
        import builtins; real = builtins.open; opened = []
        def watch(p, *a, **k): opened.append(str(p)); return real(p, *a, **k)
        builtins.open = watch
        try: got = s.list()
        finally: builtins.open = real
        self.assertEqual(sorted(got), [("/data/ccs-root.json", 2), ("/data/saves/" + "a" * 64 + "/cart.sav", 15)])
        self.assertEqual(opened, [], "list opens no file")

    def test_only_the_saved_games_names(self):
        d = data_folder(); s = S.for_studio_data(d); before = snap(d)
        self.assertEqual(s.all(), [], "library.json is not listed"); self.assertEqual(s.list(), [])
        for p in ("/data/library.json", "/data/collections/x.json", "/data/../x", "/data/saves/../x", "/data/games/con", "/data/games/x.writing", "data/x", "/data/games/a\\b"):
            self.refused(lambda p=p: put(s, p, b"x"), "name")
        self.assertEqual(snap(d), before)

    def test_two_data_folders_never_see_each_other(self):
        a, b = data_folder(), data_folder(); sa, sb = S.for_studio_data(a), S.for_studio_data(b)
        put(sa, "/data/saves/" + "a" * 64 + "/cart.sav", b"A-ONLY"); before = snap(b)
        self.assertEqual(sb.all(), []); self.assertEqual(sb.list(), []); self.assertIsNone(sb.get("/data/saves/" + "a" * 64 + "/cart.sav")); self.assertEqual(snap(b), before)

    def test_links_refused_at_every_level(self):
        for where in ("games", "games/abc", "games/abc/builds"):
            with self.subTest(where=where):
                d = data_folder(); s = S.for_studio_data(d); put(s, "/data/player-settings.json", b"{}")
                out = os.path.join(ROOT, f"outside{_n[0]}"); os.makedirs(os.path.join(out, "x")); wr(os.path.join(out, "x", "slot1.ccsstate"), b"OUTSIDE")
                before = snap(out); os.makedirs(os.path.dirname(os.path.join(d, *where.split("/"))), exist_ok=True); junction(out, os.path.join(d, *where.split("/")))
                for fn in (lambda: s.all(), lambda: s.list(), lambda: s.get("/data/games/abc/builds/x/slot1.ccsstate"), lambda: put(s, "/data/games/abc/builds/x/slot1.ccsstate", b"new"),
                           lambda: s.apply({"op": "del", "p": "/data/games/abc/builds/x/slot1.ccsstate"}),
                           lambda: s.apply({"op": "move", "p": "/data/player-settings.json", "to": "/data/games/abc/builds/x/moved.json"})):
                    self.refused(fn, "redirect")
                self.assertEqual(snap(out), before)

    def test_replaced_data_folder_after_start_is_refused(self):
        d = data_folder(); s = S.for_studio_data(d); put(s, "/data/player-settings.json", b"MINE")
        out = os.path.join(ROOT, f"foreign{_n[0]}"); os.makedirs(out); wr(os.path.join(out, "player-settings.json"), b"FOREIGN"); before = snap(out)
        os.rename(d, d + "-kept"); junction(out, d)
        for fn in (lambda: s.all(), lambda: s.list(), lambda: s.get("/data/player-settings.json"), lambda: put(s, "/data/player-settings.json", b"x")):
            self.refused(fn, "redirect")
        self.assertEqual(snap(out), before)

    def test_staging_link_and_hard_link_refused(self):
        d = data_folder(); s = S.for_studio_data(d); put(s, "/data/player-settings.json", b"MINE")
        out = os.path.join(ROOT, f"o{_n[0]}"); os.makedirs(out); wr(os.path.join(out, "f"), b"OUTSIDE"); before = snap(out)
        junction(out, os.path.join(d, "player-settings.json.writing"))
        self.refused(lambda: put(s, "/data/player-settings.json", b"new"), "redirect"); self.assertEqual(s.get("/data/player-settings.json"), b"MINE")
        os.makedirs(os.path.join(d, "prefs")); os.link(os.path.join(out, "f"), os.path.join(d, "prefs", "x.json"))
        self.refused(lambda: s.get("/data/prefs/x.json"), "hardlink"); self.refused(lambda: put(s, "/data/prefs/x.json", b"y"), "hardlink")
        self.assertEqual(snap(out), before)

    # ---- complete writes ----
    def faulty(self, **calls):
        d = data_folder(); put(S.for_studio_data(d), "/data/player-settings.json", b"PREVIOUS-COMPLETE")
        class Ops(S._Ops): pass
        for k, v in calls.items(): setattr(Ops, k, staticmethod(v))
        return d, S.CcsSaveStore(S.anchor(d, "data"), ops=Ops())
    def kept(self, d):
        with open(os.path.join(d, "player-settings.json"), "rb") as f: self.assertEqual(f.read(), b"PREVIOUS-COMPLETE")
        self.assertFalse(os.path.exists(os.path.join(d, "player-settings.json.writing")), "no partial payload left or promoted")
    def test_partial_writes_complete_the_whole_payload(self):
        d, s = self.faulty(write=lambda fd, b: os.write(fd, bytes(b[:3])))
        put(s, "/data/player-settings.json", b"NEW-COMPLETE-SAVE" * 5)
        self.assertEqual(rd(os.path.join(d, "player-settings.json")), b"NEW-COMPLETE-SAVE" * 5)
    def test_faults_keep_the_previous_save(self):
        def boom(*a): raise OSError(5, "I/O error")
        cases = {"no progress": dict(write=lambda fd, b: 0), "impossible count": dict(write=lambda fd, b: len(b) + 1),
                 "error after a prefix": dict(write=(lambda st: lambda fd, b: (os.write(fd, bytes(b[:2])) if not st.append(1) and len(st) == 1 else boom()))([])),
                 "flush": dict(fsync=boom), "close": dict(close=lambda fd: (os.close(fd), boom())), "rename": dict(replace=boom)}
        for name, calls in cases.items():
            with self.subTest(name=name):
                d, s = self.faulty(**calls); self.refused(lambda: put(s, "/data/player-settings.json", b"NEW-COMPLETE-SAVE"), "write"); self.kept(d)
    def test_cleanup_never_goes_through_a_replaced_folder(self):
        d = data_folder(); s0 = S.for_studio_data(d); put(s0, "/data/prefs/progress.json", b"PREVIOUS-COMPLETE")
        out = os.path.join(ROOT, f"foreign-clean{_n[0]}"); os.makedirs(out)
        wr(os.path.join(out, "progress.json"), b"FOREIGN-COMPLETE"); wr(os.path.join(out, "progress.json.writing"), b"FOREIGN-UNFINISHED")
        before = snap(out); prefs = os.path.join(d, "prefs")
        class Ops(S._Ops):
            @staticmethod
            def close(fd): os.close(fd); os.rename(prefs, prefs + "-kept"); junction(out, prefs)
        s = S.CcsSaveStore(S.anchor(d, "data"), ops=Ops())
        self.refused(lambda: put(s, "/data/prefs/progress.json", b"NEW"), "redirect")
        self.assertEqual(snap(out), before, "the foreign complete and unfinished files are unchanged")
        self.assertEqual(rd(os.path.join(prefs + "-kept", "progress.json")), b"PREVIOUS-COMPLETE")

if __name__ == "__main__":
    unittest.main(verbosity=1)
