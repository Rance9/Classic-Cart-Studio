r"""Adding what a search found (discovery_add.py and the add routes of discovery_api.py), offline, on synthetic files only
(discovery_testdata.py: seeded random bytes with game-shaped headers and a reference library made for them; no real game, firmware or
other content).
  copy      a chosen game is kept as a verified copy through the import Add Game Files uses; the found file is left as it was
  link      a game used where it was found, a plain file and a file inside a ZIP archive: no copy is kept, and every use (the game file
            check, a collection backup) gets its bytes through the one resolver, which reads and checks them first
  resolver  a linked file that changed, is gone, or whose archive no longer holds it is reported as changed, missing or member missing
            and never used; a backup of a collection holding such a game is refused and says why
  already   a game that is already usable is not added twice; a Copy of a linked game keeps its own copy and drops the link
  unknown   an unknown NES game is linked as the person's own game; the page sees its file's name and whether it is there, never its path
  locate    Locate Game File with the same bytes somewhere else moves the link (nothing is copied)
  snes      Super NES games the same way: a file with a copier header copied, a file without one linked inside a ZIP archive, and an
            unknown one linked as the person's own Super NES game
  routes    the add routes: desktop only, nothing to add, an unknown search or Add, one Add at a time, its status, and the regions
  python tools/companion/test_discovery_add.py      Exit 0 = PASS"""
from __future__ import annotations
import hashlib, json, os, shutil, sys, tempfile, time, unittest, zipfile
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, "..", "rom-pipeline")]
import common
import discovery as D
import discovery_add as DADD
import discovery_api as API
import discovery_testdata as TD
import package_api as PA
import personal as ps

NES_A, PAY_A = TD.nes("add-a", prg=2, chr_=1)
NES_B, PAY_B = TD.nes("add-b", prg=1, chr_=1)
NES_U, _ = TD.nes("add-unknown", prg=2, chr_=0)
VID_A, VID_B = hashlib.sha256(PAY_A).hexdigest()[:16], hashlib.sha256(PAY_B).hexdigest()[:16]   # library ids as the catalog makes them
SNES_C, PAY_C = TD.snes("add-snes-copier", copier=True)                       # a Super NES file with a 512-byte copier header
SNES_H, PAY_H = TD.snes("add-snes-hirom", size=0x80000, hirom=True)          # one without
SNES_U, _ = TD.snes("add-snes-unknown", title=b"CCS OWN CART")               # one the library does not know
VID_C, VID_H = hashlib.sha1(PAY_C).hexdigest()[:16], hashlib.sha1(PAY_H).hexdigest()[:16]   # Super NES library ids: the cartridge data's SHA-1
PS_NAMES = ("PERSONAL_DIR", "FILES_DIR", "ART_DIR", "INDEX", "LIB_FILES_DIR", "LIB_STORE", "INCOMING", "JOURNAL")

def sha(b: bytes) -> str: return hashlib.sha256(b).hexdigest()
def write(path: str, data: bytes):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f: f.write(data)
def read(path: str) -> bytes:
    with open(path, "rb") as f: return f.read()
def same(a: str, b: str) -> bool: return os.path.normcase(os.path.abspath(a)) == os.path.normcase(os.path.abspath(b))
def inside(p: str, folder: str) -> bool: return os.path.normcase(os.path.abspath(p)).startswith(os.path.normcase(os.path.abspath(folder)) + os.sep)
def tree_state(root: str) -> dict:
    out = {}
    for d, _, files in os.walk(root):
        for n in files:
            p = os.path.join(d, n); st = os.stat(p); out[p] = (sha(read(p)), st.st_size, st.st_mtime_ns)
    return out


class Base(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="ccs-discovery-add-"); self.data = os.path.join(self.tmp, "data"); self.root = os.path.join(self.tmp, "found")
        os.makedirs(self.data); os.makedirs(self.root)
        self._old = (common.DATA_ROOT, {n: getattr(ps, n) for n in PS_NAMES})
        common.DATA_ROOT = self.data; pd = os.path.join(self.data, "personal")
        for n, v in {"PERSONAL_DIR": pd, "FILES_DIR": os.path.join(pd, "files"), "ART_DIR": os.path.join(pd, "art"), "INDEX": os.path.join(pd, "index.json"),
                     "LIB_FILES_DIR": os.path.join(pd, "library"), "LIB_STORE": os.path.join(pd, "library-store.json"), "INCOMING": os.path.join(pd, "incoming"),
                     "JOURNAL": os.path.join(pd, "replace-journal.json")}.items(): setattr(ps, n, v)
        D.reset_index(); D.JOBS.clear(); DADD.ADDS.clear(); DADD._PLAIN.clear()
        self.lib = (TD.Library().add_nes(VID_A, "Copy Test", PAY_A).add_nes(VID_B, "Link Test", PAY_B, region="Europe")
                    .add_snes(VID_C, "Super Copy Test", PAY_C).add_snes(VID_H, "Super Link Test", PAY_H, region="Japan").installed()); self.lib.__enter__()
    def tearDown(self):
        for j in list(D.JOBS.values()):
            j.cancel()
            for t in j.threads: t.join(30)
        D.JOBS.clear(); D.reset_index(); DADD.ADDS.clear(); DADD._PLAIN.clear(); self.lib.__exit__(None, None, None)
        common.DATA_ROOT = self._old[0]
        for n, v in self._old[1].items(): setattr(ps, n, v)
        shutil.rmtree(self.tmp, ignore_errors=True)
    def p(self, *parts) -> str: return os.path.join(self.root, *parts)
    def scan(self, mode: str = "fast") -> D.Job:
        j = D.start({"kind": "folders", "paths": [self.root]}, mode, workers=2, background=False); end = time.time() + 120
        while j.state not in ("done", "canceled", "failed"):
            if time.time() > end: j.cancel(); self.fail(f"the search did not finish: {j.status()}")
            time.sleep(0.02)
        for t in j.threads: t.join(30)
        self.assertEqual(j.state, "done", j.error); return j
    def pick(self, r: dict, mode: str, ref: str | None = None, status: str = "identified") -> dict:
        g = next(g for g in r[status] if ref is None or (g.get("reference") or {}).get("id") == ref)
        return {"group": g["key"], "source": g["sources"][0]["id"], "mode": mode}
    def add(self, job: str, items: list, timeout: float = 60) -> dict:
        a = DADD.start_add(job, items); end = time.time() + timeout
        while a.state == "running":
            if time.time() > end: a.cancel(); self.fail("the Add did not finish")
            time.sleep(0.02)
        return a.status()
    def usable(self, vid: str) -> tuple:
        state, rec, path, _ = PA.classify(vid, "test", {"fresh": True}); return state, rec, path
    def export(self, ids: list, out: str) -> dict:
        """a collection backup (.ccs) of these games, as Back Up Collection makes it"""
        coll = {"schema": "nes-classic-collection/4", "name": "Test", "count": len(ids), "selections": [{"version_id": i, "title": i} for i in ids],
                "ccs_collection": {"schema": "ccs-collection/1", "name": "Test", "sel": list(ids), "loadouts": []}}
        j = PA._new_job("export", "Test"); PA._export_job(j, coll, list(ids), {}, {}, {}, "test", out, None); return j


class Copy(Base):
    def test_a_copy_is_kept_and_the_found_file_is_untouched(self):
        write(self.p("dir", "renamed.bin"), NES_A); before = tree_state(self.root)
        j = self.scan(); st = self.add(j.id, [self.pick(j.results(), "copy", VID_A)])
        self.assertEqual((st["state"], st["summary"]["added"], st["summary"]["copied"], st["ids"]), ("done", 1, 1, [VID_A]))
        rec = ps.load_store()[VID_A]; self.assertNotIn("link", rec); self.assertTrue(inside(rec["path"], ps.LIB_FILES_DIR))
        self.assertEqual(sha(read(rec["path"])), rec["file_sha256"])
        state, _, path = self.usable(VID_A); self.assertEqual(state, "available"); self.assertTrue(same(path, rec["path"]))
        self.assertEqual(tree_state(self.root), before, "the found file is read, never changed or moved")


class Link(Base):
    def test_a_plain_file_is_used_where_it_is(self):
        f = self.p("keep", "b.nes"); write(f, NES_B); before = tree_state(self.root)
        j = self.scan(); st = self.add(j.id, [self.pick(j.results(), "link", VID_B)])
        self.assertEqual((st["summary"]["added"], st["summary"]["linked"], st["results"][0]["linked"]), (1, 1, True))
        rec = ps.load_store()[VID_B]; self.assertEqual(rec["path"], ""); self.assertTrue(same(rec["link"]["path"], f)); self.assertEqual(rec["link"]["chain"], [])
        kept = os.listdir(ps.LIB_FILES_DIR) if os.path.isdir(ps.LIB_FILES_DIR) else []; self.assertEqual(kept, [], "no copy is kept")
        state, _, path = self.usable(VID_B); self.assertEqual(state, "available"); self.assertTrue(same(path, f))
        self.assertEqual(tree_state(self.root), before)

    def test_a_file_inside_an_archive_is_read_from_it_when_used(self):
        write(self.p("set.zip"), TD.zip_bytes([("games/b.nes", NES_B), ("notes.txt", b"x" * 100)]))
        j = self.scan(); self.add(j.id, [self.pick(j.results(), "link", VID_B)])
        rec = ps.load_store()[VID_B]; self.assertEqual([e["format"] for e in rec["link"]["chain"]], ["zip"])
        state, _, path = self.usable(VID_B); self.assertEqual(state, "available"); self.assertEqual(read(path), NES_B)
        self.assertTrue(inside(path, DADD.cache_dir()), "the member's bytes, checked, in the app's own folder")
        out = os.path.join(self.tmp, "backup.ccs"); jb = self.export([VID_B], out); self.assertEqual(jb["phase"], "done", jb.get("error"))
        with zipfile.ZipFile(out) as z: held = {sha(z.read(n)) for n in z.namelist()}
        self.assertIn(sha(NES_B), held, "a backup holds a linked game's bytes")


class Resolver(Base):
    def test_changed_gone_and_member_missing_files_are_never_used(self):
        f = self.p("b.nes"); write(f, NES_B); z = self.p("a.zip"); write(z, TD.zip_bytes([("a.nes", NES_A), ("pad.bin", b"\0" * 64)]))
        j = self.scan(); r = j.results(); st = self.add(j.id, [self.pick(r, "link", VID_B), self.pick(r, "link", VID_A)])
        self.assertEqual(st["summary"]["linked"], 2)
        for vid in (VID_A, VID_B): self.assertEqual(self.usable(vid)[0], "available")
        s = os.stat(f); b = bytearray(NES_B); b[100] ^= 0xFF; write(f, bytes(b)); os.utime(f, ns=(s.st_atime_ns, s.st_mtime_ns + 20_000_000))
        state, rec, path = self.usable(VID_B); self.assertEqual((state, rec.get("linked"), path), ("missing", "changed", None)); self.assertIn("b.nes", rec["linked_text"])
        os.remove(f); state, rec, _ = self.usable(VID_B); self.assertEqual((state, rec.get("linked")), ("missing", "missing"))
        write(z, TD.zip_bytes([("pad.bin", b"\0" * 64)])); state, rec, _ = self.usable(VID_A); self.assertEqual((state, rec.get("linked")), ("missing", "member_missing"))
        out = os.path.join(self.tmp, "x.ccs"); jb = self.export([VID_A, VID_B], out)
        self.assertEqual(jb["phase"], "error"); self.assertFalse(os.path.exists(out), "no backup without every game file")
        self.assertEqual(sorted(m.get("linked") for m in jb["missing"]), ["member_missing", "missing"]); self.assertTrue(all(m.get("linked_text") for m in jb["missing"]))
        self.assertEqual(DADD.resolve({"schema": "something else"})["state"], "unreadable", "a record that is not a link is never used")


class Already(Base):
    def test_a_usable_game_is_not_added_twice_and_a_copy_replaces_a_link(self):
        f = self.p("b.nes"); write(f, NES_B); j = self.scan(); pick = self.pick(j.results(), "link", VID_B)
        self.assertEqual(self.add(j.id, [pick])["summary"]["added"], 1)
        st = self.add(j.id, [pick]); self.assertEqual(st["summary"]["already"], 1); self.assertTrue(st["results"][0]["text"]); self.assertEqual(st["ids"], [VID_B])
        st = self.add(j.id, [dict(pick, mode="copy")]); self.assertEqual(st["summary"]["added"], 1)
        rec = ps.load_store()[VID_B]; self.assertNotIn("link", rec); self.assertTrue(inside(rec["path"], ps.LIB_FILES_DIR))
        os.remove(f); self.assertEqual(self.usable(VID_B)[0], "available", "the copy works without the found file")
        st = self.add(j.id, [pick, {"group": pick["group"], "source": "0" * 16, "mode": "copy"}, dict(pick, mode="skip")])
        self.assertEqual([x["outcome"] for x in st["results"]], ["already", "failed", "skipped"]); self.assertTrue(st["results"][1]["text"])


class Unknown(Base):
    def test_an_unknown_game_is_linked_as_the_persons_own(self):
        f = self.p("mystery.nes"); write(f, NES_U); j = self.scan(); r = j.results()
        self.assertEqual((len(r["unknown"]), "reference" in r["unknown"][0]), (1, False), "no title from the file name")
        st = self.add(j.id, [self.pick(r, "link", status="unknown")]); self.assertEqual(st["summary"]["added"], 1)
        pid = st["ids"][0]; self.assertTrue(pid.startswith("p_"))
        e = ps.load_index()["entries"][pid]; self.assertEqual((e["managed_copy"], e["source_path"]), ("", ""))
        pub = ps.public(e); self.assertEqual((pub["linked"], pub["file_present"], pub["link_name"]), (True, True, "mystery.nes"))
        self.assertNotIn("link", pub); self.assertNotIn(os.path.normcase(self.root), os.path.normcase(json.dumps(pub)), "the page never sees the path")
        self.assertEqual(self.usable(pid)[0], "available")
        os.remove(f); self.assertFalse(ps.public(ps.load_index()["entries"][pid])["file_present"])


class Locate(Base):
    def test_the_same_bytes_somewhere_else_move_the_link(self):
        f = self.p("b.nes"); write(f, NES_B); j = self.scan(); self.add(j.id, [self.pick(j.results(), "link", VID_B)])
        new = os.path.join(self.tmp, "moved", "b-moved.nes"); os.makedirs(os.path.dirname(new)); shutil.move(f, new)
        self.assertEqual(self.usable(VID_B)[0], "missing")
        out = DADD.relocate("library", VID_B, new); self.assertTrue(out["linked"])
        rec = ps.load_store()[VID_B]; self.assertTrue(same(rec["link"]["path"], new)); self.assertEqual(rec["path"], "")
        state, _, path = self.usable(VID_B); self.assertEqual(state, "available"); self.assertTrue(same(path, new))
        self.assertIsNone(DADD.relocate("library", VID_A, new), "a game that is not linked takes the usual Locate")


class Snes(Base):
    def test_a_super_nes_file_with_a_copier_header_is_copied(self):
        write(self.p("snes", "cart.smc"), SNES_C); before = tree_state(self.root)
        j = self.scan(); g = next(g for g in j.results()["identified"] if (g.get("reference") or {}).get("id") == VID_C); self.assertEqual(g["system"], "snes")
        st = self.add(j.id, [self.pick(j.results(), "copy", VID_C)])
        self.assertEqual((st["state"], st["summary"]["added"], st["summary"]["copied"], st["ids"], st["results"][0]["system"]), ("done", 1, 1, [VID_C], "snes"))
        rec = ps.load_store()[VID_C]; self.assertNotIn("link", rec); self.assertTrue(inside(rec["path"], ps.LIB_FILES_DIR))
        self.assertEqual(sha(read(rec["path"])), rec["file_sha256"])
        state, _, path = self.usable(VID_C); self.assertEqual(state, "available"); self.assertTrue(same(path, rec["path"]))
        self.assertEqual(tree_state(self.root), before, "the found file is read, never changed or moved")

    def test_a_super_nes_file_inside_an_archive_is_linked(self):
        write(self.p("snes.zip"), TD.zip_bytes([("roms/link.sfc", SNES_H), ("readme.txt", b"y" * 80)]))
        j = self.scan(); st = self.add(j.id, [self.pick(j.results(), "link", VID_H)])
        self.assertEqual((st["summary"]["added"], st["summary"]["linked"], st["ids"]), (1, 1, [VID_H]))
        rec = ps.load_store()[VID_H]; self.assertEqual(rec["path"], ""); self.assertEqual([e["format"] for e in rec["link"]["chain"]], ["zip"])
        state, _, path = self.usable(VID_H); self.assertEqual(state, "available"); self.assertEqual(read(path), SNES_H)
        self.assertTrue(inside(path, DADD.cache_dir()), "the member's bytes, checked, in the app's own folder")

    def test_an_unknown_super_nes_game_is_linked_as_the_persons_own(self):
        f = self.p("own.sfc"); write(f, SNES_U); j = self.scan(); r = j.results()
        self.assertEqual([(g["system"], "reference" in g) for g in r["unknown"]], [("snes", False)])
        st = self.add(j.id, [self.pick(r, "link", status="unknown")]); self.assertEqual(st["summary"]["added"], 1)
        pid = st["ids"][0]; self.assertTrue(pid.startswith("p_"))
        e = ps.load_index()["entries"][pid]; self.assertEqual(e.get("game_system"), "snes"); self.assertEqual((e["managed_copy"], e["source_path"]), ("", ""))
        self.assertEqual(self.usable(pid)[0], "available")
        st = self.add(j.id, [self.pick(r, "link", status="unknown")]); self.assertEqual((st["summary"]["already"], st["ids"]), (1, [pid]), "not added twice")


class Routes(Base):
    class H:
        def __init__(self, desktop=True): self.desktop = desktop; self.out = None
        def _bearer(self): return {"desktop": True} if self.desktop else None
        def _json(self, code, obj): self.out = (code, obj); return self.out
    def get(self, path, qs="", desktop=True):
        h = self.H(desktop); API.handle_get(h, path, qs); return h.out
    def post(self, path, body, desktop=True):
        h = self.H(desktop); API.handle_post(h, path, body); return h.out

    def test_add_routes(self):
        write(self.p("a.nes"), NES_A); write(self.p("b.nes"), NES_B); j = self.scan(); r = j.results(); pick = self.pick(r, "copy", VID_A)
        self.assertEqual(self.post("/api/discovery/add", {"job": j.id, "items": [pick]}, desktop=False)[0], 403)
        self.assertEqual(self.post("/api/discovery/add", {"job": j.id, "items": [dict(pick, mode="skip")]})[0], 400, "nothing to add")
        self.assertEqual(self.post("/api/discovery/add", {"job": j.id, "items": [{"group": "not a group", "source": "x", "mode": "copy"}]})[0], 400)
        self.assertEqual(self.post("/api/discovery/add", {"job": "0" * 12, "items": [pick]})[0], 404)
        busy = type("Running", (), {"state": "running"})(); DADD.ADDS["busy"] = busy
        self.assertEqual(self.post("/api/discovery/add", {"job": j.id, "items": [pick]})[0], 409, "one Add at a time"); DADD.ADDS.pop("busy")
        code, out = self.post("/api/discovery/add", {"job": j.id, "items": [pick, self.pick(r, "skip", VID_B)]}); self.assertEqual(code, 200)
        end = time.time() + 60
        while True:
            code, s = self.get("/api/discovery/add-status", f"add={out['add']}"); self.assertEqual(code, 200)
            if s["state"] != "running": break
            if time.time() > end: self.fail("the Add did not finish")
            time.sleep(0.05)
        self.assertEqual((s["summary"]["added"], s["summary"]["skipped"], s["ids"]), (1, 1, [VID_A]))
        self.assertEqual(self.get("/api/discovery/add-status", "add=" + "0" * 12)[0], 404)
        self.assertEqual(self.post("/api/discovery/add-cancel", {"add": out["add"]})[1]["changed"], False, "a finished Add has nothing to stop")
        refs = {g["reference"]["id"]: g["reference"] for g in self.get("/api/discovery/results", f"job={j.id}")[1]["results"]["identified"]}
        self.assertEqual((refs[VID_A]["regions"], refs[VID_A]["region_group"]), (["USA"], "usa"))
        self.assertEqual((refs[VID_B]["regions"], refs[VID_B]["region_group"]), (["Europe"], "europe"))


if __name__ == "__main__":
    r = unittest.main(verbosity=2, exit=False).result
    sys.exit(0 if r.wasSuccessful() else 1)
