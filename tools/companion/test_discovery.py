r"""Deep ROM discovery (discovery.py, discovery_api.py), offline, on synthetic files only (discovery_testdata.py: seeded random bytes
with game-shaped headers, and reference libraries made for them; no real game, firmware or other content).
  identity      games are recognized by their bytes alone: renamed files and files without extensions are found, names that look like
                a library title find nothing, an SNES copier prefix is recognized, bytes several versions have are ambiguous, and an
                unknown NES or SNES file stays unidentified (an SNES one without a title)
  groups        the same game in several folders and archives is one result with every source, its header differences kept
  archives      ZIP, 7-Zip (stored and LZMA2), RAR 4, RAR 5, tar, gzip, bzip2 and xz; encrypted archives and entries and damaged ones
                are reported, and the rest of the archive is still read
  modes         a fast search opens one level and counts what it leaves; a thorough search opens the levels below
  limits        nesting depth, unpacked bytes and the size of a nested archive stop the search there and are reported
  folders       a junction loop ends, overlapping chosen folders are searched once, nothing outside the scope is read
  control       pause and resume; cancel, then resume reusing what was read; a second search reuses the index and reads nothing;
                a file written while it is read gives no result (one whose change time alone moved keeps its results)
  revalidation  a file changed in place with the same size and dates is caught; a gone file or member is reported; a verified
                copy is the same bytes, and the search itself copies or changes nothing
  api           the routes: desktop only, start, status with events, results, pause, resume, cancel, revalidate
7-Zip and RAR need the archive reader (tools/archive-reader; CCS_ARCHIVE_READER names a build): without it those cases are skipped,
unless CCS_REQUIRE_ARCHIVE_READER=1 (then they fail).
  python tools/companion/test_discovery.py      Exit 0 = PASS"""
from __future__ import annotations
import hashlib, os, shutil, subprocess, sys, tempfile, time, unittest, zipfile
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, "..", "rom-pipeline")]
import common
import discovery as D
import discovery_api as DA
import discovery_testdata as TD

READER = D.reader_binary()
NEED_READER = os.environ.get("CCS_REQUIRE_ARCHIVE_READER") == "1"

def need_reader(test):
    if READER or NEED_READER: return test
    return unittest.skip("the archive reader is not built (CCS_ARCHIVE_READER)")(test)


# ---- the synthetic games of every case ----
NES_A, NES_A_PAY = TD.nes("a", prg=2, chr_=1)
NES_B, NES_B_PAY = TD.nes("b", prg=8, chr_=0, nes2=True)
NES_T, NES_T_PAY = TD.nes("t", prg=1, chr_=1, trainer=True)
SNES_L, SNES_L_PAY = TD.snes("l", size=0x40000)
SNES_H, SNES_H_PAY = TD.snes("h", size=0x80000, hirom=True)
SNES_C, SNES_C_PAY = TD.snes("c", size=0x20000, copier=True)
AMBIG = TD.rand(0x8000, "ambiguous")
UNKNOWN_NES, _ = TD.nes("unknown", prg=2, chr_=1)
UNKNOWN_SNES, _ = TD.snes("unknown-snes", size=0x20000, title=b"NOT IN ANY LIBRARY")

def library() -> TD.Library:
    L = TD.Library()
    L.add_nes("n-a", "Test Quest", NES_A_PAY).add_nes("n-b", "Second Test", NES_B_PAY, region="Europe", rev="1").add_nes("n-t", "Trainer Test", NES_T_PAY)
    L.add_snes("s-l", "Low Test", SNES_L_PAY).add_snes("s-h", "High Test", SNES_H_PAY, region="Japan").add_snes("s-c", "Copier Test", SNES_C_PAY)
    L.add_nes("n-x", "Shared One", AMBIG).add_nes("n-y", "Shared Two", AMBIG, region="Europe")
    return L

def sha(b: bytes) -> str: return hashlib.sha256(b).hexdigest()

def write(path: str, data: bytes):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f: f.write(data)

def read(path: str) -> bytes:
    with open(path, "rb") as f: return f.read()

def settle(root: str, quiet: float = 1.5, limit: float = 15.0):
    """waits until no file under root has had its change time moved by someone else for a while: an antivirus or security program
    may mark a newly written file shortly after it is made, which moves the change time and makes a search read that file again
    (the cases that count reuse need files that stay put)"""
    def ctimes():
        out = {}
        for d, _, files in os.walk(root):
            for n in files:
                p = os.path.join(d, n); m = D.stat_file(p); out[p] = m.ctime if m else None
        return out
    end = time.time() + limit; last = ctimes(); since = time.time()
    while time.time() < end and time.time() - since < quiet:
        time.sleep(0.25); now = ctimes()
        if now != last: last = now; since = time.time()

def junction(link: str, target: str) -> bool:
    r = subprocess.run(["cmd", "/c", "mklink", "/J", link, target], capture_output=True)
    return r.returncode == 0 and os.path.isdir(link)

def tree_state(root: str) -> dict:
    out = {}
    for d, dirs, files in os.walk(root):
        dirs[:] = [x for x in dirs if not os.path.islink(os.path.join(d, x)) and not getattr(os.path, "isjunction", lambda p: False)(os.path.join(d, x))]
        for n in files:
            p = os.path.join(d, n); st = os.stat(p)
            out[p] = (sha(read(p)), st.st_size, st.st_mtime_ns)
    return out


class Base(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="ccs-discovery-"); self.junctions = []
        self.data = os.path.join(self.tmp, "data"); self.root = os.path.join(self.tmp, "search"); os.makedirs(self.data); os.makedirs(self.root)
        self._old = (common.DATA_ROOT, D.EXPANSION_MIN, D.EXPANSION_FACTOR, D.NESTED_MAX, D.THOROUGH_DEPTH)
        common.DATA_ROOT = self.data; D.reset_index(); D.JOBS.clear()
        self.lib = library().installed(); self.lib.__enter__()
    def tearDown(self):
        for j in D.JOBS.values(): j.cancel()
        for j in list(D.JOBS.values()):
            for t in j.threads: t.join(30)
        D.JOBS.clear(); D.reset_index(); self.lib.__exit__(None, None, None)
        common.DATA_ROOT, D.EXPANSION_MIN, D.EXPANSION_FACTOR, D.NESTED_MAX, D.THOROUGH_DEPTH = self._old
        for j in self.junctions:
            try: os.rmdir(j)
            except OSError: pass
        shutil.rmtree(self.tmp, ignore_errors=True)
    def p(self, *parts) -> str: return os.path.join(self.root, *parts)
    def run_scan(self, mode="fast", paths=None, workers=2, timeout=120, scope=None) -> D.Job:
        j = D.start(scope or {"kind": "folders", "paths": paths or [self.root]}, mode, workers=workers, background=False)
        return self.wait(j, timeout)
    def wait(self, j: D.Job, timeout=120, states=("done", "canceled", "failed")) -> D.Job:
        end = time.time() + timeout
        while j.state not in states:
            if time.time() > end: j.cancel(); self.fail(f"the search did not finish: {j.status()}")
            time.sleep(0.02)
        for t in j.threads: t.join(30)
        self.assertNotEqual(j.state, "failed", j.error)
        return j
    def groups(self, r: dict, status="identified") -> dict:
        return {g["key"]: g for g in r[status]}
    def by_ref(self, r: dict) -> dict:
        return {g["reference"]["id"]: g for g in r["identified"]}
    def reasons(self, r: dict, kind="errors") -> list:
        return sorted(p["reason"] for p in r[kind])
    def junction(self, link, target):
        if not junction(link, target): self.skipTest("a junction could not be made here")
        self.junctions.append(link)
    def slow(self, seconds: float):
        """every file opened by the search waits a moment first (so a pause or a cancel lands while it runs)"""
        real = D.open_file
        def opened(path):
            time.sleep(seconds); return real(path)
        D.open_file = opened; self.addCleanup(setattr, D, "open_file", real)


class Identity(Base):
    def test_renamed_and_extensionless_files_are_found_by_their_bytes(self):
        write(self.p("notes.txt"), NES_A); write(self.p("holiday photo.jpg"), NES_B_PAY); write(self.p("noext"), SNES_L)
        write(self.p("sub", "a.dat"), SNES_C); write(self.p("sub", "Trainer"), NES_T); write(self.p("sub", "song.mp3"), SNES_H)
        r = self.run_scan().results(); ids = self.by_ref(r)
        self.assertEqual(sorted(ids), ["n-a", "n-b", "n-t", "s-c", "s-h", "s-l"])
        self.assertEqual(ids["n-a"]["reference"]["title"], "Test Quest"); self.assertEqual(ids["n-b"]["reference"]["region"], "Europe")
        self.assertEqual(ids["n-b"]["reference"]["rev"], "1"); self.assertEqual(ids["s-h"]["system"], "snes")
        self.assertEqual(ids["s-c"]["sources"][0]["form"]["copier_prefix"], 512, "the copier prefix is reported")
        self.assertEqual(ids["n-a"]["sources"][0]["form"]["header"], "ines"); self.assertIsNone(ids["n-b"]["sources"][0]["form"]["header"])
        self.assertTrue(ids["n-t"]["sources"][0]["form"]["trainer"])
        self.assertEqual(ids["n-a"]["payload"]["sha256"], sha(NES_A_PAY))
        self.assertEqual(r["unknown"], []); self.assertEqual(r["ambiguous"], []); self.assertEqual(r["errors"], [])

    def test_names_that_look_like_a_title_find_nothing(self):
        decoy = TD.rand(len(NES_A_PAY), "decoy")   # a library payload's length, other bytes
        write(self.p("Test Quest (USA).nes"), decoy); write(self.p("Low Test (USA).sfc"), TD.rand(len(SNES_L_PAY), "decoy2"))
        write(self.p("High Test.smc"), TD.snes("decoy3", size=0x80000, plausible=False)[0])
        write(self.p("Test Quest.zip"), TD.zip_bytes([("Test Quest (USA).nes", decoy)]))
        r = self.run_scan("thorough").results()
        self.assertEqual((r["identified"], r["unknown"], r["ambiguous"]), ([], [], []), "no result may come from a name")

    def test_unknown_games_stay_unidentified(self):
        write(self.p("x.bin"), UNKNOWN_NES); write(self.p("y.bin"), UNKNOWN_SNES)
        r = self.run_scan().results(); u = {g["system"]: g for g in r["unknown"]}
        self.assertEqual(sorted(u), ["nes", "snes"]); self.assertEqual(r["identified"], [])
        self.assertNotIn("reference", u["snes"]); self.assertNotIn("reference", u["nes"])
        self.assertEqual(u["snes"]["reason"], "unknown_snes"); self.assertTrue(u["snes"]["text"])
        self.assertIn("header", u["snes"])

    def test_bytes_of_several_versions_are_ambiguous(self):
        write(self.p("s.bin"), AMBIG)
        r = self.run_scan().results()
        self.assertEqual(r["identified"], []); self.assertEqual(len(r["ambiguous"]), 1)
        self.assertEqual(sorted(c["id"] for c in r["ambiguous"][0]["candidates"]), ["n-x", "n-y"])

    def test_names_are_never_matched(self):
        import personal
        old = personal.probable_relatives
        def refuse(*a, **k): raise AssertionError("a name was looked up")
        personal.probable_relatives = refuse
        try:
            write(self.p("Test Quest.nes"), NES_A); self.assertEqual(len(self.run_scan().results()["identified"]), 1)
        finally: personal.probable_relatives = old


class Archives(Base):
    def test_one_game_in_many_places_is_one_result_with_every_source(self):
        write(self.p("a", "one.nes"), NES_A); write(self.p("b", "two"), NES_A_PAY)
        write(self.p("c", "z.zip"), TD.zip_bytes([("inner/x.nes", NES_A), ("readme.txt", b"hello" * 10)]))
        write(self.p("c", "t.tar.gz"), TD.gz_bytes(TD.tar_bytes([("g/x.nes", NES_A)])))
        write(self.p("c", "x.xz"), TD.xz_bytes(NES_A)); write(self.p("c", "b.bz2"), TD.bz2_bytes(NES_A_PAY))
        write(self.p("c", "plain.tar"), TD.tar_bytes([("y", NES_A)]))
        expect = 7
        if READER:
            write(self.p("d", "s.7z"), TD.sevenzip_bytes([("g.nes", NES_A)], "lzma2")); write(self.p("d", "c.7z"), TD.sevenzip_bytes([("g.nes", NES_A)], "copy"))
            write(self.p("d", "r4.rar"), TD.rar4_bytes([("g.nes", NES_A)])); write(self.p("d", "r5.rar"), TD.rar5_bytes([("g.nes", NES_A)]))
            expect += 4
        r = self.run_scan().results(); g = self.by_ref(r)["n-a"]
        self.assertEqual(len(r["identified"]), 1); self.assertEqual(len(g["sources"]), expect, [s["display"] for s in g["sources"]])
        forms = {s["form"]["header"] for s in g["sources"]}; self.assertEqual(forms, {"ines", None}, "the header difference is kept")
        chains = {tuple(e["format"] for e in s["chain"]) for s in g["sources"]}
        self.assertIn(("gzip", "tar"), chains); self.assertIn(("zip",), chains); self.assertIn((), chains)
        z = next(s for s in g["sources"] if s["chain"] and s["chain"][0]["format"] == "zip")
        self.assertEqual(z["chain"][0]["name"], "inner/x.nes"); self.assertTrue(z["display"].endswith("inner/x.nes"))
        self.assertEqual(r["errors"], [])

    @need_reader
    def test_seven_zip_and_rar(self):
        write(self.p("a.7z"), TD.sevenzip_bytes([("x/a.nes", NES_A), ("b.sfc", SNES_L), ("n.txt", b"not a game" * 5)], "lzma2"))
        write(self.p("b.rar"), TD.rar4_bytes([("a", NES_B), ("note", b"x" * 100)])); write(self.p("c.rar"), TD.rar5_bytes([("c.smc", SNES_C), ("d", NES_T)]))
        r = self.run_scan().results()
        self.assertEqual(sorted(self.by_ref(r)), ["n-a", "n-b", "n-t", "s-c", "s-l"]); self.assertEqual(r["errors"], [])
        fmts = {s["chain"][0]["format"] for g in r["identified"] for s in g["sources"]}; self.assertEqual(fmts, {"7z", "rar"})

    @need_reader
    def test_encrypted_archives_and_entries_are_reported(self):
        write(self.p("z.zip"), TD.zip_bytes([("a.nes", NES_A), ("b.nes", NES_B)], encrypted_names=("a.nes",)))
        write(self.p("s.7z"), TD.sevenzip_bytes([("a.nes", NES_A)], "copy", encrypted=True))
        write(self.p("h.rar"), TD.rar4_bytes([("a.nes", NES_A)], encrypted_headers=True))
        write(self.p("f4.rar"), TD.rar4_bytes([("a.nes", NES_A), ("t.nes", NES_T)], encrypted_names=("a.nes",)))
        write(self.p("f5.rar"), TD.rar5_bytes([("a.nes", NES_A), ("s.sfc", SNES_L)], encrypted_names=("a.nes",)))
        r = self.run_scan().results()
        self.assertEqual(sorted(self.by_ref(r)), ["n-b", "n-t", "s-l"], "the readable entries of the same archives are still found")
        self.assertEqual(self.reasons(r), ["encrypted_archive", "encrypted_entry", "encrypted_entry", "encrypted_entry", "encrypted_entry"])
        self.assertTrue(all(p["text"] and "{" not in p["text"] for p in r["errors"]))

    def test_damaged_archives_are_reported(self):
        good = TD.zip_bytes([("a.nes", NES_A), ("b.nes", NES_B)], method=zipfile.ZIP_DEFLATED)
        bad = bytearray(good); i = bad.find(b"a.nes") + 5 + 200; bad[i:i + 64] = bytes(64)   # inside a.nes's deflate data
        write(self.p("bad member.zip"), bytes(bad)); write(self.p("cut.zip"), good[:len(good) // 2])
        write(self.p("cut.gz"), TD.gz_bytes(NES_A)[:5000]); write(self.p("junk.xz"), b"\xfd7zXZ\x00" + TD.rand(5000, "junk"))
        if READER:
            s = TD.sevenzip_bytes([("a.nes", NES_A)], "lzma2"); write(self.p("cut.7z"), s[:len(s) // 2])
            r5 = TD.rar5_bytes([("a.nes", NES_A)]); write(self.p("cut.rar"), r5[:len(r5) - 3000])
        r = self.run_scan().results(); rs = self.reasons(r)
        self.assertEqual(sorted(self.by_ref(r)), ["n-b"], "the undamaged member is still found")
        self.assertIn("damaged_entry", rs); self.assertGreaterEqual(rs.count("damaged_archive") + rs.count("damaged_entry"), 5 if READER else 3)
        self.assertTrue(all(p["text"] for p in r["errors"]))


class Modes(Base):
    def corpus(self):
        inner = TD.zip_bytes([("deep.nes", NES_A)])
        write(self.p("outer.zip"), TD.zip_bytes([("inner.zip", inner), ("top.nes", NES_B)]))
        write(self.p("wrapped.zip.gz"), TD.gz_bytes(TD.zip_bytes([("w.sfc", SNES_L)])))
        write(self.p("level.tar.gz"), TD.gz_bytes(TD.tar_bytes([("t.nes", NES_T)])))   # a compressed tar is one level
        if READER: write(self.p("in7z.7z"), TD.sevenzip_bytes([("r.rar", TD.rar5_bytes([("h.smc", SNES_H)]))], "lzma2"))

    def test_fast_opens_one_level_and_counts_the_rest(self):
        self.corpus(); r = self.run_scan("fast").results()
        self.assertEqual(sorted(self.by_ref(r)), ["n-b", "n-t"])
        self.assertEqual(r["nested"]["count"], 3 if READER else 2); self.assertTrue(r["nested"]["text"])
        self.assertTrue(all(x["reason"] == "nested_fast" for x in r["nested"]["examples"]))
        self.assertEqual(r["errors"], []); self.assertEqual(r["limits"], [])

    def test_thorough_opens_nested_containers(self):
        self.corpus(); r = self.run_scan("thorough").results()
        self.assertEqual(sorted(self.by_ref(r)), sorted(["n-a", "n-b", "n-t", "s-l"] + (["s-h"] if READER else [])))
        self.assertEqual(r["nested"]["count"], 0); self.assertEqual(r["errors"], [])
        deep = self.by_ref(r)["n-a"]["sources"][0]["chain"]; self.assertEqual([e["name"] for e in deep], ["inner.zip", "deep.nes"])
        self.assertEqual(os.listdir(D.spool_dir()) if os.path.isdir(D.spool_dir()) else [], [], "no temporary file is left")

    def test_fast_records_are_reread_by_a_thorough_search_only_where_needed(self):
        self.corpus(); write(self.p("plain.nes"), NES_A); settle(self.root)
        self.run_scan("fast"); D.JOBS.clear()
        j = self.run_scan("thorough"); r = j.results()
        self.assertIn("n-a", self.by_ref(r)); self.assertGreaterEqual(j.c["reused"], 2, "files without nested containers are not read again")
        self.assertLess(j.c["reused"], j.c["files_found"])


class Limits(Base):
    def test_depth_limit(self):
        D.THOROUGH_DEPTH = 3; b = NES_A
        for i in range(5): b = TD.zip_bytes([(f"level{i}.zip" if i else "g.nes", b)])
        write(self.p("deep.zip"), b)
        r = self.run_scan("thorough").results()
        self.assertEqual(r["identified"], []); self.assertEqual(self.reasons(r, "limits"), ["limit_depth"])
        self.assertIn("3", r["limits"][0]["text"])

    def test_expansion_limit(self):
        D.EXPANSION_MIN = 1_000_000; D.EXPANSION_FACTOR = 2
        write(self.p("bomb.gz"), TD.gz_bytes(bytes(3_000_000))); write(self.p("ok.nes"), NES_A)
        r = self.run_scan("thorough").results()
        self.assertEqual(self.reasons(r, "limits"), ["limit_expansion"]); self.assertIn("n-a", self.by_ref(r))

    def test_nested_archive_size_limit(self):
        D.NESTED_MAX = 20_000
        write(self.p("o.zip"), TD.zip_bytes([("big.zip", TD.zip_bytes([("x.nes", NES_A)], method=zipfile.ZIP_STORED))], method=zipfile.ZIP_STORED))
        r = self.run_scan("thorough").results()
        self.assertEqual(r["identified"], []); self.assertEqual(self.reasons(r, "limits"), ["limit_nested_size"])


class Folders(Base):
    def test_a_junction_loop_ends(self):
        write(self.p("g.nes"), NES_A); write(self.p("sub", "h.nes"), NES_B)
        self.junction(self.p("sub", "loop"), self.root)
        j = self.run_scan(); r = j.results()
        self.assertEqual(sorted(self.by_ref(r)), ["n-a", "n-b"]); self.assertEqual(len(self.by_ref(r)["n-a"]["sources"]), 1)
        x = next(e for e in r["exclusions"] if e["reason"] == "links_skipped"); self.assertEqual(x["args"]["count"], 1)

    def test_overlapping_roots_are_searched_once(self):
        write(self.p("g.nes"), NES_A); write(self.p("sub", "h.nes"), NES_B)
        other = os.path.join(self.tmp, "other"); os.makedirs(other); self.junction(os.path.join(other, "to-search"), self.root)
        j = self.run_scan(paths=[self.root, self.p("sub"), os.path.join(other, "to-search")]); r = j.results()
        self.assertEqual({k: len(g["sources"]) for k, g in self.by_ref(r).items()}, {"n-a": 1, "n-b": 1})
        self.assertIn("merged_root", [e["reason"] for e in r["exclusions"]])
        self.assertEqual(j.c["files_found"], 2)

    def test_excluded_and_missing_folders(self):
        write(self.p("g.nes"), NES_A); write(self.p("skip", "h.nes"), NES_B)
        r = self.run_scan(scope={"kind": "folders", "paths": [self.root, os.path.join(self.tmp, "gone")], "exclude": [self.p("skip")]}).results()
        self.assertEqual(sorted(self.by_ref(r)), ["n-a"])
        rs = [e["reason"] for e in r["exclusions"]]
        for want in ("excluded_chosen", "missing_root", "excluded_discovery"): self.assertIn(want, rs)
        self.assertTrue(all(e["text"] and "{" not in e["text"] for e in r["exclusions"]))

    def test_the_search_copies_and_changes_nothing(self):
        write(self.p("g.nes"), NES_A); write(self.p("z.zip"), TD.zip_bytes([("x.nes", NES_B)])); write(self.p("w.gz"), TD.gz_bytes(TD.zip_bytes([("y", SNES_L)])))
        before = tree_state(self.root)
        r = self.run_scan("thorough").results(); self.assertEqual(len(r["identified"]), 3)
        self.assertEqual(tree_state(self.root), before)
        self.assertEqual(os.listdir(self.data), ["discovery"], "nothing is written outside the search's own folder")
        self.assertEqual(sorted(os.listdir(os.path.join(self.data, "discovery"))) [:1], ["index.sqlite"])


class Control(Base):
    def many(self, n=240):
        for i in range(n):
            f, _ = TD.nes(("many", i), prg=1, chr_=1); write(self.p(f"f{i // 40}", f"{i:04}.bin"), f)
        write(self.p("f9", "known.nes"), NES_A)

    def test_pause_and_resume(self):
        self.many(); self.slow(0.002)
        j = D.start({"kind": "folders", "paths": [self.root]}, "fast", workers=1, background=False); j.pause()
        self.assertEqual(j.state, "paused"); time.sleep(0.3); n = j.c["files_done"]; time.sleep(0.4)
        self.assertEqual(j.c["files_done"], n, "nothing is read while paused"); self.assertEqual(j.status()["stage_text"], D.text("paused"))
        t0 = j.elapsed(); time.sleep(0.3); self.assertAlmostEqual(j.elapsed(), t0, delta=0.05)
        self.assertTrue(j.resume()); self.wait(j)
        self.assertEqual(j.state, "done"); self.assertEqual(j.c["files_done"], 241); self.assertEqual(len(j.results()["unknown"]), 240)

    def test_cancel_then_resume_reuses_what_was_read(self):
        self.many(); settle(self.root); self.slow(0.004)
        j = D.start({"kind": "folders", "paths": [self.root]}, "fast", workers=1, background=False)
        end = time.time() + 60
        while j.c["files_done"] < 30 and j.state not in ("done",) and time.time() < end: time.sleep(0.005)
        self.assertTrue(j.cancel()); self.wait(j); self.assertEqual(j.state, "canceled")
        done_before = j.c["files_done"]; self.assertLess(done_before, 241)
        self.assertEqual(D.saved_jobs()[0]["state"], "canceled")
        k = D.resume_saved(j.id, workers=2, background=False); self.wait(k)
        self.assertEqual(k.id, j.id); self.assertEqual(k.state, "done")
        self.assertGreaterEqual(k.c["reused"], done_before - 2); r = k.results()
        self.assertEqual(len(r["unknown"]), 240); self.assertEqual(sorted(self.by_ref(r)), ["n-a"])

    def test_a_second_search_reuses_the_index(self):
        write(self.p("g.nes"), NES_A); write(self.p("z.zip"), TD.zip_bytes([("x.nes", NES_B)])); write(self.p("u.bin"), UNKNOWN_NES)
        write(self.p("other.txt"), b"not a game at all" * 100); settle(self.root)
        a = self.run_scan(); D.JOBS.clear(); b = self.run_scan()
        self.assertEqual(b.c["reused"], b.c["files_found"]); self.assertEqual(b.c["bytes_read"], 0)
        strip = lambda r: {k: sorted((s["path"], s["details"]["file_sha256"]) for g in r[k] for s in g["sources"]) for k in ("identified", "unknown")}
        self.assertEqual(strip(a.results()), strip(b.results()))

    def test_a_file_that_changes_while_it_is_read(self):
        write(self.p("g.nes"), NES_A); write(self.p("h.nes"), NES_B); settle(self.root)
        real = D.stat_file; self.addCleanup(setattr, D, "stat_file", real)
        def moved(field):   # the file's metadata after the read differs in one field
            def st(path):
                m = real(path)
                if m is not None and path.endswith("g.nes"): setattr(m, field, getattr(m, field) + 1)
                return m
            return st
        D.stat_file = moved("mtime"); j = self.run_scan(); r = j.results()
        self.assertEqual(sorted(self.by_ref(r)), ["n-b"], "a file written while it was read gives no result")
        self.assertEqual(self.reasons(r), ["changed_during"])
        ev = j.status(0)["events"]; gone = [e for e in ev if e["type"] == "withdrawn"]
        self.assertEqual(len(gone), 1, "a page that already shows its result is told to take it back"); self.assertTrue(gone[0]["group_removed"])
        self.assertTrue(any(e["type"] == "found" and e["source"]["id"] == gone[0]["source"] for e in ev))
        D.JOBS.clear(); D.stat_file = moved("ctime"); j = self.run_scan(); r = j.results()
        self.assertEqual(sorted(self.by_ref(r)), ["n-a", "n-b"], "only the change time moved: the results stand"); self.assertEqual(r["errors"], [])
        self.assertEqual(j.c["reused"], 1, "the file changed during the first search is read again")
        D.JOBS.clear(); D.stat_file = real; k = self.run_scan()
        self.assertEqual(k.c["reused"], 1, "a file whose change time moved while it was read is not remembered")

    def test_identical_archives_are_not_unpacked_twice(self):
        z = TD.zip_bytes([("x.nes", NES_A), ("y.nes", NES_B)])
        write(self.p("1", "copy.zip"), z); write(self.p("2", "same.zip"), z)
        j = self.run_scan(workers=1); r = j.results()
        self.assertEqual(j.c["archives_reused"], 1); self.assertEqual({k: len(g["sources"]) for k, g in self.by_ref(r).items()}, {"n-a": 2, "n-b": 2})

    def test_status_events_come_with_a_cursor(self):
        write(self.p("g.nes"), NES_A); write(self.p("h.nes"), NES_B); write(self.p("bad.gz"), b"\x1f\x8b\x08" + bytes(100))
        j = self.run_scan(); s = j.status(0)
        found = [e for e in s["events"] if e["type"] == "found"]; self.assertEqual(len(found), 2)
        self.assertEqual(len([e for e in s["events"] if e["type"] == "problem"]), 1)
        self.assertEqual(j.status(s["cursor"])["events"], []); self.assertEqual(s["results"]["identified"], 2)
        self.assertEqual(len(j.status(0, limit=1)["events"]), 1); self.assertTrue(j.status(0, limit=1)["more"])
        self.assertTrue(s["listing_done"]); self.assertIsNone(s["eta_s"])


class Revalidation(Base):
    def source(self, r, ref, pred=lambda s: True):
        return next(s for s in self.by_ref(r)[ref]["sources"] if pred(s))

    def test_a_file_changed_in_place_is_caught(self):
        f = self.p("g.nes"); write(f, NES_A); write(self.p("h.nes"), NES_B)
        r = self.run_scan().results(); src = self.source(r, "n-a")
        self.assertEqual(D.revalidate(src)["state"], "verified")
        st = os.stat(f); b = bytearray(NES_A); b[5000] ^= 0xFF; write(f, bytes(b)); os.utime(f, ns=(st.st_atime_ns, st.st_mtime_ns))
        st2 = os.stat(f); self.assertEqual((st2.st_size, st2.st_mtime_ns), (st.st_size, st.st_mtime_ns))
        v = D.revalidate(src); self.assertEqual(v["state"], "changed"); self.assertTrue(v["text"])
        with self.assertRaises(ValueError):
            with D.materialize(src): pass
        os.remove(self.p("h.nes")); self.assertEqual(D.revalidate(self.source(r, "n-b"))["state"], "missing")

    def test_members_are_read_again(self):
        z = self.p("z.zip"); write(z, TD.zip_bytes([("a/x.nes", NES_A), ("y.sfc", SNES_L)]))
        write(self.p("t.tar.gz"), TD.gz_bytes(TD.tar_bytes([("n.nes", NES_B)])))
        if READER: write(self.p("r.rar"), TD.rar5_bytes([("q", NES_T)])); write(self.p("s.7z"), TD.sevenzip_bytes([("w", SNES_C)], "lzma2"))
        r = self.run_scan().results()
        for g in r["identified"]:
            for s in g["sources"]:
                v = D.revalidate(s); self.assertEqual(v["state"], "verified", (s["display"], v))
                with D.materialize(s) as path: data = read(path)
                self.assertEqual(sha(data), s["details"]["file_sha256"]); self.assertFalse(os.path.exists(path), "the temporary copy is removed")
        src = self.source(r, "n-a"); write(z, TD.zip_bytes([("y.sfc", SNES_L)]))
        self.assertEqual(D.revalidate(src)["state"], "member_missing")

    @need_reader
    def test_nested_members_are_read_again(self):
        write(self.p("o.7z"), TD.sevenzip_bytes([("in.zip", TD.zip_bytes([("deep.nes", NES_A)]))], "lzma2"))
        r = self.run_scan("thorough").results(); s = self.source(r, "n-a")
        self.assertEqual([e["format"] for e in s["chain"]], ["7z", "zip"]); self.assertEqual(D.revalidate(s)["state"], "verified")


class Api(Base):
    class H:
        def __init__(self, desktop=True): self.desktop = desktop; self.out = None
        def _bearer(self): return {"desktop": True} if self.desktop else None
        def _json(self, code, obj): self.out = (code, obj); return self.out

    def get(self, path, qs="", desktop=True):
        h = self.H(desktop); DA.handle_get(h, path, qs); return h.out
    def post(self, path, body, desktop=True):
        h = self.H(desktop); DA.handle_post(h, path, body); return h.out

    def test_routes(self):
        write(self.p("g.nes"), NES_A); write(self.p("z.zip"), TD.zip_bytes([("in.zip", TD.zip_bytes([("x", NES_B)]))]))
        self.assertEqual(self.get("/api/discovery/roots", desktop=False)[0], 403)
        self.assertEqual(self.post("/api/discovery/start", {"scope": {"kind": "folders", "paths": [self.root]}, "mode": "fast"}, desktop=False)[0], 403)
        code, roots = self.get("/api/discovery/roots"); self.assertEqual(code, 200)
        self.assertTrue(roots["drives"]); self.assertEqual([m["id"] for m in roots["modes"]], ["fast", "thorough"]); self.assertTrue(roots["how"])
        self.assertEqual(self.post("/api/discovery/start", {"scope": {"kind": "folders", "paths": [self.root]}, "mode": "deep"})[0], 400)
        self.assertEqual(self.post("/api/discovery/start", {"scope": {"kind": "folders", "paths": ["relative\\path"]}, "mode": "fast"})[0], 400)
        self.assertEqual(self.post("/api/discovery/start", {"scope": {"kind": "drives", "drives": ["?:\\"]}, "mode": "fast"})[0], 400)
        self.slow(0.2)
        code, st = self.post("/api/discovery/start", {"scope": {"kind": "folders", "paths": [self.root]}, "mode": "fast"}); self.assertEqual(code, 200)
        jid = st["job"]; self.post("/api/discovery/pause", {"job": jid})
        self.assertEqual(self.post("/api/discovery/start", {"scope": {"kind": "folders", "paths": [self.root]}, "mode": "fast"})[0], 409, "one search at a time")
        self.post("/api/discovery/resume", {"job": jid}); self.wait(D.get(jid))
        code, s = self.get("/api/discovery/status", f"job={jid}&cursor=0"); self.assertEqual((code, s["state"]), (200, "done"))
        self.assertEqual(s["results"]["identified"], 1)
        code, res = self.get("/api/discovery/results", f"job={jid}"); r = res["results"]; self.assertEqual(r["nested"]["count"], 1)
        sid = r["identified"][0]["sources"][0]["id"]
        code, v = self.post("/api/discovery/revalidate", {"job": jid, "source": sid}); self.assertEqual((code, v["state"]), (200, "verified"))
        self.assertEqual(self.post("/api/discovery/revalidate", {"job": jid, "source": "0" * 16})[0], 404)
        self.assertEqual(self.get("/api/discovery/status", "job=zzz")[0], 404)
        self.assertEqual(self.get("/api/discovery/jobs")[1]["jobs"][0]["id"], jid)
        code, x = self.post("/api/discovery/resume", {"job": jid}); self.assertEqual(code, 200); self.wait(D.get(jid))
        D.JOBS.clear()   # as after the app restarts: the status and results come from the index
        code, s = self.get("/api/discovery/status", f"job={jid}"); self.assertEqual((code, s["state"]), (200, "done"))
        self.assertEqual(self.get("/api/discovery/results", f"job={jid}")[1]["results"]["identified"][0]["reference"]["id"], "n-a")
        self.assertEqual(self.post("/api/discovery/revalidate", {"job": jid, "source": sid})[1]["state"], "verified")

    def test_pause_resume_cancel_routes(self):
        for i in range(150):
            f, _ = TD.nes(("api", i)); write(self.p(f"{i:04}.bin"), f)
        self.slow(0.01)
        code, st = self.post("/api/discovery/start", {"scope": {"kind": "folders", "paths": [self.root]}, "mode": "thorough"}); jid = st["job"]
        self.assertEqual(self.post("/api/discovery/pause", {"job": jid})[1]["state"], "paused")
        self.assertIn(self.post("/api/discovery/resume", {"job": jid})[1]["state"], ("listing", "reading"))
        self.assertEqual(self.post("/api/discovery/cancel", {"job": jid})[0], 200); self.wait(D.get(jid))
        self.assertEqual(D.get(jid).state, "canceled")
        self.assertEqual(self.post("/api/discovery/cancel", {"job": "nope"})[0], 404)


if __name__ == "__main__":
    r = unittest.main(verbosity=2, exit=False).result
    sys.exit(0 if r.wasSuccessful() else 1)
