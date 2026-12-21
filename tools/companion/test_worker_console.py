"""The corrected installer through the console transport worker, end to end on a PC: ccs_install.Installer -> worker_console.WorkerConsole ->
the worker's line protocol -> the worker's own typed console commands -> the console's stock BusyBox 1.24.1 (and hakchi's own pack_install /
pack_uninstall with hakchi's BusyBox) under qemu-arm, in a disposable folder that stands in for the console. The worker is its test host
(CcsWorker.Tests.exe --serve-busybox, test project only: the shipped worker has no such mode and refuses every real connection). The stand-in's
identity (hakchi's kernel, a hardware id) is given here, as console.json gives it to the PC stand-in: identify itself is the worker's own test.
Skipped (never passed) when the test host, WSL or qemu-arm is not there.
  python tools/companion/test_worker_console.py [test host exe]"""
from __future__ import annotations
import base64, hashlib, json, os, shutil, subprocess, sys, tempfile, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [HERE]
import console_test_guard   # noqa: E402,F401  (first: the controlled console boundary, k3e)
from console_engine import ccs_install as CI, gate   # noqa: E402
from console_engine.worker_console import WorkerConsole, open_worker_console   # noqa: E402
from test_ccs_install import make_package   # noqa: E402
HOST = next((a for a in sys.argv[1:] if a.endswith(".exe")), r"C:\NES\work\cs\console-worker\bin\CcsWorker.Tests\Release\net48\CcsWorker.Tests.exe")
if HOST in sys.argv: sys.argv.remove(HOST)
def sha(b): return hashlib.sha256(b).hexdigest()

class StandIn(WorkerConsole):
    """the worker test host's disposable folder, identified as a console that runs hakchi"""
    def identity(self, fresh=False): return {"kernel": CI.HAKCHI_KERNEL, "hakchi": "v1.0.4-126", "system": "nes-usa", "hwid": "busybox-standin", "can_interact": True, "custom_firmware": False,
                                             "board": "dp-nes", "region": "EUR_USA", "data_mount": CI.DATA_MOUNT, "simulated": True}   # the fields the engine requires
class Faulty(StandIn):
    def __init__(self, *a, fault=None, **k): super().__init__(*a, **k); self.fault = fault or {}; self.nchanges = 0
    def _f(self, what, fn, *a):
        self.nchanges += 1
        if self.fault.get("before") == self.nchanges: raise ConnectionError(f"lost before {what}")
        r = fn(*a)
        if self.fault.get("after") == self.nchanges: raise ConnectionError(f"lost after {what}")
        return r
    def put(self, *a, **k): return self._f("put", lambda: WorkerConsole.put(self, *a, **k))
    def mkdir(self, p): return self._f("mkdir", WorkerConsole.mkdir, self, p)
    def rmdir(self, p): return self._f("rmdir", WorkerConsole.rmdir, self, p)
    def remove(self, p, h): return self._f("remove", WorkerConsole.remove, self, p, h)
    def set_pointer(self, p, v, expect=None): return self._f("pointer", WorkerConsole.set_pointer, self, p, v, expect)   # k3c: the checked pointer
    def pack_install(self, n, f): return self._f("pack_install", WorkerConsole.pack_install, self, n, f)
    def pack_uninstall(self, n): return self._f("pack_uninstall", WorkerConsole.pack_uninstall, self, n)

class T(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if not os.path.isfile(HOST): raise unittest.SkipTest(f"SKIPPED: the worker's test host is not built ({HOST}) (not a pass)")
        cls.t = tempfile.mkdtemp(prefix="ccs-wc-"); cls.root = os.path.join(cls.t, "packages")
        cls.pa = make_package(os.path.join(cls.root, "a"), "a"); cls.pb = make_package(os.path.join(cls.root, "b"), "b")
        cls.plan_a, cls.plan_b = CI.build_plan(cls.pa), CI.build_plan(cls.pb); cls.j = os.path.join(cls.t, "journals"); os.makedirs(cls.j)
        import test_hakchi_publish as HPT   # a collection without CCS Mod: its game files only (games_only.py)
        cls.pg = HPT.make_package(os.path.join(cls.root, "g"), HPT.GAMES[:2]); cls.plan_g = CI.build_plan(cls.pg, {"mod": False})
    @classmethod
    def tearDownClass(cls): shutil.rmtree(cls.t, ignore_errors=True)
    def host(self, cls=StandIn, seed=(), links=(), trees=(), limit=0, **k):   # seed: (console path, file) placed in the stand-in first (another program's file); links: (console path, console target)
        # trees: (console folder, folder) placed whole; limit: a longer worker command ends the connection, as the console's SSH server does
        p = subprocess.Popen([HOST, "--serve-busybox", "--package", self.root] + [x for t in trees for x in ("--seed-tree", t[0], t[1])] + (["--exec-limit", str(limit)] if limit else [])
                             + [x for s in seed for x in ("--seed", s[0], s[1])] + [x for l in links for x in ("--link", l[0], l[1])],
                             stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        c = cls(p, simulated=True, kind="busybox-stand-in", package_root=self.root, **k)
        try: c.call("capabilities")
        except ConnectionError:
            err = p.stderr.read().decode(errors="replace"); c.close()
            if p.returncode == 3: raise unittest.SkipTest(f"SKIPPED: WSL / qemu-arm / the console files are not available ({err.strip()}) (not a pass)")
            raise
        self.addCleanup(c.close); return c
    def state(self, c):   # what the console would start from, read back through the worker
        b = c.read(CI.POINTER, 64); ptr = b.decode().strip() if b else None
        return {"pointer": ptr, "module": c.method_files("ccs-mod"), "overlay": c.overlay_sha256("/bin/ccs-mod"), "earlier": c.pack_files(CI.LEGACY_NAME), "pkg": sorted(c.listdir(CI.PKG_DIR)), "install": sorted(c.listdir(CI.INST_DIR)),
                "stock_s81": c.sha256("/etc/init.d/S81clover-mcp"), "unknown": c.sha256(CI.PKG_DIR + "/someone-elses/keep.txt")}
    def seed(self, c):
        for d in (CI.ROOT_DIR, CI.PKG_DIR, CI.PKG_DIR + "/someone-elses"): c.mkdir(d)
        c.put(CI.PKG_DIR + "/someone-elses/keep.txt", b"not ours")
    def test_01_install_repeat_update_uninstall_and_export_through_the_worker(self):
        c = self.host(); self.seed(c); stock = c.sha256("/etc/init.d/S81clover-mcp"); self.assertIsNotNone(stock)
        self.assertEqual(c.call("connect", {"transport": "ssh"}, raw=True)["error"], "physical-disabled", "the test host never connects: its connect goes to its own refusing opener, whatever the gate")
        r = CI.Installer(c, self.plan_a, self.pa, self.j).run(); self.assertTrue(r["ok"], r); self.assertEqual(r["result"], "installed")
        mp = CI.addon_package("mod"); s = self.state(c); self.assertEqual(s["pointer"], r["copy"]); self.assertEqual(s["module"], {"package": mp["package_id"], "files": mp["files"]}, "CCS Mod installed by hakchi's own pack_install, every file as its package lists it")
        self.assertEqual(s["overlay"], mp["files"]["/bin/ccs-mod"]); self.assertEqual(s["earlier"], {}); self.assertIsNone(c.sha256(CI.OVERLAY + CI.LEGACY_FILE), "no start file of the kind hakchi deletes at every start")
        self.assertEqual(s["unknown"], sha(b"not ours")); self.assertEqual(s["stock_s81"], stock, "the stock start script itself is never written (hakchi's overlay is)")
        for f in self.plan_a["files"]: self.assertEqual(c.sha256(f"{CI.PKG_DIR}/{r['copy']}/{f['path']}"), f["sha256"], f["path"])
        self.assertEqual(CI.Installer(c, self.plan_a, self.pa, self.j).run()["result"], "no-change")
        # the update with the setting keep none, so the earlier copy goes (the default keeps one earlier version: test_03 and test_ccs_install)
        u = CI.Installer(c, CI.build_plan(self.pb, earlier=0), self.pb, self.j).run(); self.assertTrue(u["ok"], u); self.assertEqual(self.state(c)["pointer"], u["copy"])
        self.assertNotIn(r["copy"], c.listdir(CI.PKG_DIR), "the earlier copy's own files and folders removed after the switch")
        c.mkdir(CI.DATA_DIR + "/saves"); c.put(CI.DATA_DIR + "/saves/cart.sav", b"\x01" * 8192)
        ex = os.path.join(self.t, "export"); e = CI.export_data(c, ex); self.assertTrue(e["ok"], e); self.assertEqual(e["files"], 2)
        plan = CI.uninstall_plan(c); self.assertTrue(plan["ok"], plan); self.assertTrue(any("someone-elses" in k for k in plan["keep"]))
        x = CI.uninstall(c); self.assertTrue(x["ok"], x); s = self.state(c)
        self.assertIsNone(s["module"]); self.assertIsNone(s["overlay"], "hakchi's pack_uninstall ran CCS Mod's own removal: its program is gone"); self.assertIsNone(s["pointer"])
        self.assertEqual(s["pkg"], ["someone-elses"]); self.assertEqual(s["unknown"], sha(b"not ours")); self.assertEqual(c.sha256(CI.DATA_DIR + "/saves/cart.sav"), sha(b"\x01" * 8192), "saves kept")
    def test_03_an_earlier_copy_another_menu_entry_names_is_kept_through_the_worker(self):
        """the worker's menu-refs on the console's own BusyBox: an Original Menu entry of another program that launches a file of the earlier
        copy keeps it; without that entry the same update removes it"""
        a_copy = f"{self.plan_a['version']}.0a0a0a0a"; other = os.path.join(self.t, "other.desktop")
        with open(other, "wb") as f: f.write(f"[Desktop Entry]\nName=Other\nExec=/bin/sh /var/lib/ccs/pkg/{a_copy}/bin/ccs-player-armv7\n".encode())
        plan_b0 = CI.build_plan(self.pb, earlier=0)
        for named in (True, False):
            with self.subTest(named=named):
                c = self.host(seed=[("/var/lib/hakchi/games/nes-usa/CLV-L-OTHER/CLV-L-OTHER.desktop", other)] if named else ())
                j = os.path.join(self.t, f"journals-named-{named}"); os.makedirs(j, exist_ok=True)   # the fixed attempt's journal is new in each case
                m = c.menu_refs(["pkg/" + a_copy]); self.assertTrue(m["complete"], m)
                self.assertEqual([x["path"] for x in m["refs"]], ["/var/lib/hakchi/games/nes-usa/CLV-L-OTHER/CLV-L-OTHER.desktop"] if named else [], "the worker's own answer")
                a = CI.Installer(c, self.plan_a, self.pa, j, attempt="0a0a0a0a").run(); self.assertTrue(a["ok"], a); self.assertEqual(a["copy"], a_copy)
                r = CI.Installer(c, plan_b0, self.pb, j).run(); self.assertTrue(r["ok"], r); self.assertEqual(r["result"], "installed")
                ear = next(x for x in r["tidy"] if "earlier" in x)
                if named:
                    self.assertEqual(ear["earlier"]["remove"], []); self.assertEqual(ear["earlier"]["why"][a_copy], CI.NAMED_YES)
                    self.assertEqual(ear["named_by"], {a_copy: ["/var/lib/hakchi/games/nes-usa/CLV-L-OTHER/CLV-L-OTHER.desktop"]})
                    self.assertIn(a_copy, c.listdir(CI.PKG_DIR)); self.assertEqual(r["preflight"]["earlier"]["why"][a_copy], CI.NAMED_YES, "the review says so first")
                else:
                    self.assertEqual(ear["earlier"]["remove"], [a_copy]); self.assertNotIn(a_copy, c.listdir(CI.PKG_DIR))
                c.close()
    def test_06_a_folder_link_that_hides_entries_keeps_the_earlier_copy_through_the_worker(self):
        """the worker's menu-refs on the console's own BusyBox and the installer with the default setting (keep one earlier version): a
        link to a folder outside hakchi's folders, where an entry names the oldest copy, keeps it (the listing is not complete); with
        Hakchi2 CE's own kind of link (a game's media folder inside its .storage) the same oldest copy goes"""
        a_copy = f"{self.plan_a['version']}.0b0b0b0b"; hidden = os.path.join(self.t, "hidden.desktop"); media = os.path.join(self.t, "media.txt")
        with open(hidden, "wb") as f: f.write(f"[Desktop Entry]\nExec=/bin/sh /var/lib/ccs/pkg/{a_copy}/bin/ccs-player-armv7\n".encode())
        with open(media, "wb") as f: f.write(b"media")
        G = "/var/lib/hakchi/games/nes-usa"
        cases = {"hidden": ([("/var/lib/elsewhere/hidden.desktop", hidden)], [(G + "/000/CLV-L-LINK", "/var/lib/elsewhere")]),
                 "ordinary": ([(G + "/.storage/CLV-L-S/autoplay/media.txt", media)], [(G + "/000/CLV-L-S/autoplay", G + "/.storage/CLV-L-S/autoplay")])}
        pc = make_package(os.path.join(self.root, "c6"), "c6"); plan_c = CI.build_plan(pc)
        for name, (seed, links) in cases.items():
            with self.subTest(case=name):
                c = self.host(seed=seed, links=links); j = os.path.join(self.t, f"journals-link-{name}"); os.makedirs(j, exist_ok=True)
                m = c.menu_refs(["pkg/" + a_copy]); self.assertEqual(m["complete"], name == "ordinary", m)
                if name == "hidden": self.assertEqual(m["linked"], [G + "/000/CLV-L-LINK"]); self.assertEqual(m["refs"], [], "the entry behind the link is not read")
                a = CI.Installer(c, self.plan_a, self.pa, j, attempt="0b0b0b0b").run(); self.assertTrue(a["ok"], a)
                b = CI.Installer(c, self.plan_b, self.pb, j).run(); self.assertTrue(b["ok"], b)
                r = CI.Installer(c, plan_c, pc, j).run(); self.assertTrue(r["ok"], r); self.assertEqual(r["result"], "installed")
                ear = next(x for x in r["tidy"] if "earlier" in x)["earlier"]; self.assertEqual(ear["keep"], 1)
                if name == "hidden":
                    self.assertEqual(ear["remove"], []); self.assertEqual(ear["why"][a_copy], CI.NAMED_UNKNOWN); self.assertIn(a_copy, c.listdir(CI.PKG_DIR))
                    self.assertEqual(r["preflight"]["earlier"]["why"][a_copy], CI.NAMED_UNKNOWN, "the review says so first")
                else:
                    self.assertEqual(ear["remove"], [a_copy]); self.assertNotIn(a_copy, c.listdir(CI.PKG_DIR)); self.assertIn(b["copy"], c.listdir(CI.PKG_DIR), "the one earlier version kept")
                c.close()
    def test_02_lost_connections_at_the_switch_and_the_module_are_undone_through_the_worker(self):
        # the console-changing calls of a first install here: mkdir install (1), attempt record (2), copy record (3), copy folder (4), its folders and
        # files, data folder, identity, pointer, module record, module. Faults at the copy, just after the switch, around the module and just before it
        for fault in ({"after": 5}, {"after": 16}, {"after": 19}, {"before": 21}, {"after": 21}):   # a folder, the last file, the switch, before and after hakchi's pack_install
            with self.subTest(fault=fault):
                c = self.host(Faulty, fault=fault); self.seed(c); before = self.state(c)
                r = CI.Installer(c, self.plan_a, self.pa, self.j).run(); self.assertFalse(r["ok"], r)
                self.assertTrue(r["rolled_back"]["ok"], r); self.assertEqual(self.state(c), before, f"{fault}: exactly as before, read back through the worker")
                c.fault = {}; self.assertEqual(CI.Installer(c, self.plan_a, self.pa, self.j).run()["result"], "installed", "and it installs afterwards"); c.close()
    def test_03_refusals_from_the_console_itself(self):
        c = self.host(); self.seed(c)
        c.call("mkdir", {"path": CI.PKG_DIR + "/current"})   # a folder where the pointer belongs: refused, nothing changed
        before = self.state(c); r = CI.Installer(c, self.plan_a, self.pa, self.j).run(); self.assertEqual(r["result"], "refused"); self.assertEqual(self.state(c), before)
        with self.assertRaises(PermissionError): c.put("/etc/init.d/S81clover-mcp.x", b"x")
        with self.assertRaises(PermissionError): c.mkdir("/var/saves/x")
    def test_05_without_ccs_mod_only_the_game_files_go_through_the_worker(self):
        c = self.host(); self.seed(c); stock = c.sha256("/etc/init.d/S81clover-mcp")
        r = CI.Installer(c, self.plan_g, self.pg, self.j).run()
        # the game files (streamed from the package) and their notices (sent as bytes) are written and read back through the worker; this
        # stand-in has no hakchi of its own to find the console menu's game folders with, so the games are not added to Original Menu here,
        # and the result says so plainly instead of claiming an installation
        self.assertEqual((r["result"], r["delivery"], r["ok"]), ("incomplete", "games", False), r); self.assertFalse(r["hakchi"]["ok"]); self.assertIn("Install the collection again", r["next"])
        for f in self.plan_g["files"]: self.assertEqual(c.sha256(f"{CI.GAMES_DIR}/{r['copy']}/{f['path']}"), f["sha256"], f["path"])
        s = self.state(c); self.assertEqual((s["pointer"], s["module"], s["overlay"]), (None, None, None), "nothing of CCS HOME: no pointer and no CCS Mod")
        self.assertEqual(s["pkg"], ["someone-elses"], "nothing under CCS HOME's folder"); self.assertEqual(c.stat(CI.DATA_DIR)["type"], "none", "no CCS HOME saves folder")
        self.assertEqual(s["stock_s81"], stock); self.assertEqual(s["unknown"], sha(b"not ours"))
        v = CI.verify_installed(c, self.plan_g); self.assertEqual((v["mismatches"], v["hakchi_as_planned"], v["verified"]), ([], False, False), v)
        x = CI.uninstall(c); self.assertTrue(x["ok"], x); self.assertEqual(c.stat(CI.GAMES_DIR)["type"], "none", "the games copy is removed with the rest")
        self.assertEqual(self.state(c)["pkg"], ["someone-elses"]); self.assertEqual(self.state(c)["unknown"], sha(b"not ours"))
    def test_07_a_large_hakchi_copy_is_streamed_from_the_package_through_the_worker(self):
        """the Hakchi entry's copy of a 786,448-byte MMC3 game (larger than one message): the installer's stage step puts it by its place in
        the package; the worker reads it there, checks its SHA-256 and writes it; a copy changed on this computer is refused and nothing is
        written; the same bytes cannot go within a message; the stage's own files are removed afterwards and the package stays as it was"""
        import test_hakchi_publish as HPT
        from console_engine import hakchi_publish as HP
        from console_engine.worker_console import WorkerError
        big = HPT.rom(4, battery=True, seed=31, prg=32, chr_=32); src = big[:8] + b"\x01" + big[9:]   # iNES byte 8 set: Hakchi rewrites the header
        pk = HPT.make_package(os.path.join(self.root, "big"), [{"id": "mmc3", "title": "Large Test Game", "rom": src, "players": "1"}])
        keep = {os.path.relpath(os.path.join(r, f), pk): sha(open(os.path.join(r, f), "rb").read()) for r, _, fs in os.walk(pk) for f in fs}
        sp = HP.spec(pk); lay = HP.layout(sp, "storage", "0" * 16 + "." + "0" * 8, CI.GAMES_DIR); staged = HP.stage_files(lay); sources = HP.stage_sources(lay)
        (rel, srel), = sources.items(); want = bytes.fromhex("4e45531a202042000000000000000000") + big[16:]
        self.assertEqual((staged[rel], len(staged[rel])), (want, 786_448))
        c = self.host()
        for d in ("/var/lib/ccs", HP.INTEGRATION): c.mkdir(d)
        inst = CI.Installer(c, CI.build_plan(pk, {"mod": False}), pk, self.j); stage = f"{HP.STAGE_ROOT}/{inst.attempt}"
        inst._stage_put(stage, staged, sources)
        for r, b in staged.items(): self.assertEqual(c.sha256(f"{stage}/{r}"), sha(b), r)
        self.assertEqual(c.stat(f"{stage}/{rel}")["size"], 786_448)
        inst._stage_remove(stage, staged); self.assertEqual(c.stat(HP.STAGE_ROOT)["type"], "none", "the stage's own files and folders are removed")
        with self.assertRaises(WorkerError) as e: c.put(f"{HP.INTEGRATION}/inline.nes", want)   # no place in the package: not sent within a message
        self.assertEqual(e.exception.code, "too-large"); self.assertEqual(c.stat(f"{HP.INTEGRATION}/inline.nes")["type"], "none")
        cp_ = os.path.join(pk, *srel.split("/")); good = open(cp_, "rb").read()
        try:
            with open(cp_, "r+b") as f: f.seek(4096); f.write(bytes([good[4096] ^ 0xFF]))   # changed after the check
            with self.assertRaises(WorkerError) as e: c.put(f"{HP.INTEGRATION}/changed.nes", want, source=cp_)
            self.assertEqual(e.exception.code, "source-mismatch"); self.assertEqual(c.stat(f"{HP.INTEGRATION}/changed.nes")["type"], "none", "nothing written")
        finally:
            with open(cp_, "wb") as f: f.write(good)
        self.assertEqual({os.path.relpath(os.path.join(r, f), pk): sha(open(os.path.join(r, f), "rb").read()) for r, _, fs in os.walk(pk) for f in fs}, keep, "the package is never changed")
    def test_08_the_console_s_own_auto_shutdown_through_the_worker(self):
        """the worker's menu-pause and auto-shutdown on the console's own BusyBox: on a console this program has not set up before (its
        profile folder without the setting's file: the menu's own On) the review's default is Off, written once over exactly what was read
        and read back, beside another file of that folder left alone; the next installation proposes nothing about it"""
        keep = os.path.join(self.t, "profile-other.txt")
        with open(keep, "wb") as f: f.write(b"another program's file\n")
        js0 = CI.menu_save_sample(True); save = self.files("asd", js0, CI.menu_save_crc(js0).encode())   # the menu's own save, its Settings screen never opened
        c = self.host(seed=[("/var/lib/clover/profiles/0/other.txt", keep)] + save); self.seed(c)
        st = CI.auto_shutdown_state(c, "nes-classic-edition")
        self.assertEqual((st["now"], st["seconds"], st["source"], st["record"], st["expect"]), ("on", 3600, "default", None, "absent"), "no file: the menu's own On; no note yet")
        self.assertEqual((st["menu_save"]["state"], st["menu_save"]["editable"]), ("unset", True), "the menu's save read through the worker's own read of it")
        j = os.path.join(self.t, "journals-asd"); os.makedirs(j, exist_ok=True)
        r = CI.Installer(c, self.plan_a, self.pa, j).run(); self.assertTrue(r["ok"], r)
        self.assertEqual((r["preflight"]["auto_shutdown"]["want"], r["preflight"]["auto_shutdown"]["change"], r["preflight"]["auto_shutdown"]["flag"]), ("off", "value", True), "the review proposed Off, with the menu's flag")
        self.assertTrue(r["auto_shutdown"]["ok"], r["auto_shutdown"])
        m = c.menu_save(); js1 = CI.menu_save_edit(js0)[0]
        self.assertEqual((m["folder"], base64.b64decode(m["json_b64"]), base64.b64decode(m["hash_b64"]), m["old"]), ("dir", js1, CI.menu_save_crc(js1).encode(), "none"), "only the flag added, its check value with it, nothing staged left")
        a = c.auto_shutdown()
        self.assertEqual((a["folder"], a["file"], a["file_text"], a["file_sha256"], a["record_text"]), ("dir", "file", "0", sha(b"0"), "off\n"), "the digits alone, and the note, read back through the worker")
        st = CI.auto_shutdown_state(c, "nes-classic-edition"); self.assertEqual((st["now"], st["seconds"], st["source"], st["record"]), ("off", 0, "file", "off"))
        self.assertFalse(c.menu_state()["paused_here"], "nothing ran on the TV, so nothing was paused here and nothing is left to start")
        j2 = os.path.join(self.t, "journals-asd2"); os.makedirs(j2, exist_ok=True)
        u = CI.Installer(c, CI.build_plan(self.pb, earlier=0), self.pb, j2).run(); self.assertTrue(u["ok"], u)
        self.assertIsNone(u["preflight"]["auto_shutdown"]["change"], "the choice noted: nothing proposed again")
        self.assertEqual(c.auto_shutdown()["file_text"], "0")
        c.close()
    def files(self, tag, js, hs, old=None):   # the menu's save, its check value (and this program's earlier save by its second name) to seed
        d = os.path.join(self.t, "menu-" + tag); os.makedirs(d, exist_ok=True); out = []
        for name, b in (("system-save.json", js), ("system-save.json.hash", hs), ("system-save.json.ccs-old", old)):
            if b is None: continue
            q = os.path.join(d, name)
            with open(q, "wb") as f: f.write(b)
            out.append((CI.MENU_SAVE.rsplit("/", 1)[0] + "/" + name, q))
        return out
    def test_09_a_menu_save_change_left_between_its_moves_is_finished_through_the_worker(self):
        """this program's change of the menu's flag that stopped between its two moves (the new save beside the earlier check value, the earlier
        save kept by its second name): read through the worker as this program's, finished by the next installation with only the check value
        of the save as it is; another pair is never written"""
        js0 = CI.menu_save_sample(True); js1 = CI.menu_save_edit(js0)[0]
        c = self.host(seed=self.files("half", js1, CI.menu_save_crc(js0).encode(), js0)); self.seed(c)
        st = CI.auto_shutdown_state(c, "nes-classic-edition"); self.assertEqual(st["menu_save"]["state"], "interrupted")
        j = os.path.join(self.t, "journals-half"); os.makedirs(j, exist_ok=True)
        r = CI.Installer(c, self.plan_a, self.pa, j).run(); self.assertTrue(r["ok"], r); self.assertTrue(r["preflight"]["auto_shutdown"]["flag"], r["preflight"]["auto_shutdown"])
        m = c.menu_save()
        self.assertEqual((base64.b64decode(m["json_b64"]), base64.b64decode(m["hash_b64"]), m["old"]), (js1, CI.menu_save_crc(js1).encode(), "none"), "the check value of the save as it was; the earlier save's second name gone")
        c.close()
        other = js0.replace(b"{", b'{"other":1,', 1)   # the earlier save by its second name is not the one this change was made from: not this program's to finish
        c = self.host(seed=self.files("other", js1, CI.menu_save_crc(js0).encode(), other)); self.seed(c)
        self.assertEqual(CI.auto_shutdown_state(c, "nes-classic-edition")["menu_save"]["state"], "unverified")
        j = os.path.join(self.t, "journals-other"); os.makedirs(j, exist_ok=True)
        r = CI.Installer(c, self.plan_a, self.pa, j).run(); self.assertTrue(r["ok"], r); self.assertFalse(r["preflight"]["auto_shutdown"]["flag"])
        m = c.menu_save(); self.assertEqual((base64.b64decode(m["json_b64"]), base64.b64decode(m["hash_b64"]), base64.b64decode(m["old_b64"])), (js1, CI.menu_save_crc(js0).encode(), other), "never written")
        c.close()
    def test_10_one_request_at_a_time_through_the_worker(self):
        """the worker's request-begin on the console's own BusyBox: an operation begins only with a word of its own, a request naming an
        earlier operation's word pauses, starts and writes nothing (the worker's request-superseded, as its own code), and the operation
        in force goes on"""
        js0 = CI.menu_save_sample(True)
        c = self.host(seed=self.files("guard", js0, CI.menu_save_crc(js0).encode())); self.seed(c)
        self.assertIn("request-guard", c.call("capabilities").get("features", []))
        self.assertTrue(CI.request_ended(c), "no request runs: an operation begins"); w1 = c.fence
        self.assertTrue(CI.request_ended(c)); w2 = c.fence
        self.assertTrue(w1 and w2 and w1 != w2 and len(w2) == 16, (w1, w2))
        before = c.menu_save(); asd = c.auto_shutdown()
        c.fence = w1   # a request of the operation that began first, arriving now
        for name, call in (("menu-pause", lambda: c.menu_pause("attempt-0000000000000001", "0" * 16)), ("menu-resume", lambda: c.menu_resume("attempt-0000000000000001")),
                           ("auto-shutdown-set", lambda: c.auto_shutdown_set("0", "absent", "off", "none"))):
            with self.assertRaises(Exception) as cm: call()
            self.assertEqual(getattr(cm.exception, "code", None), "request-superseded", f"{name}: {cm.exception}")
        self.assertEqual((c.menu_save(), c.auto_shutdown(), c.menu_state()["paused_here"]), (before, asd, False), "nothing paused, started or written")
        c.fence = w2
        j = os.path.join(self.t, "journals-guard"); os.makedirs(j, exist_ok=True)
        r = CI.Installer(c, self.plan_a, self.pa, j).run(); self.assertTrue(r["ok"], r); self.assertTrue(r["auto_shutdown"]["ok"], r["auto_shutdown"])
        self.assertNotIn(c.fence, (w1, w2), "the installation began an operation of its own")
        c.close()
    def test_11_the_console_check_reads_an_installed_home_copy_of_238_files_within_the_console_server_s_command_limit(self):
        """Install on Console's check of the console (inspect_console) where an installed CCS HOME copy has 238 files: its hashes go through
        the worker's own sha256 to the console's BusyBox, behind a server that ends the connection when a command is longer than 9,000
        bytes (hakchi's Dropbear). Every file is read and verified, and the connection stays up"""
        base = os.path.join(self.t, "home238"); kinds = ("roms/{h}.nes", "home/covers/cover-{i:04d}.ccsi", "home/shots/shot-{i:04d}.ccsi")
        extra = {kinds[i % 3].format(h=sha(f"game {i}".encode()), i=i): f"file {i}\n".encode() for i in range(231)}   # with the package's own 7 (its manifest included)
        pkg = make_package(os.path.join(base, "pkg"), "h", extra=extra); plan = CI.build_plan(pkg); self.assertEqual(len(plan["files"]), 238)
        standin = os.path.join(base, "console"); CI.make_stand_in(standin, "hakchi-ready"); j = os.path.join(base, "journals"); os.makedirs(j)
        r = CI.Installer(CI.FakeConsole(standin), plan, pkg, j).run(); self.assertTrue(r["ok"], r)   # installed earlier: its copy, its records, its pointer
        paths = [f"{CI.PKG_DIR}/{r['copy']}/{f['path']}" for f in plan["files"]]
        self.assertGreater(len(" ".join(f"'{p}'" for p in paths).encode()), 9000, "one command naming them all is past the server's limit")
        c = self.host(trees=[(CI.ROOT_DIR, os.path.join(standin, *CI.ROOT_DIR.strip("/").split("/")))], limit=9000)
        ins = CI.inspect_console(c)
        self.assertTrue(ins["ok"], ins); self.assertEqual(ins["pointer"], "this program's")
        self.assertEqual((ins["in_use"]["copy"], ins["in_use"]["files"], ins["in_use"]["changed"], ins["in_use"]["missing"]), (r["copy"], 238, [], []), "every file read and verified")
        got = CI.hashes_of(c, paths + [CI.PKG_DIR + "/" + r["copy"] + "/no-such-file"])   # the same connection, still up: the files again and one that is not there
        self.assertEqual({p: got[p] for p in paths}, {f"{CI.PKG_DIR}/{r['copy']}/{f['path']}": f["sha256"] for f in plan["files"]}, "each file's own hash")
        self.assertIsNone(got[CI.PKG_DIR + "/" + r["copy"] + "/no-such-file"], "a missing file is told apart")
        c.close()
    def test_12_original_menu_s_obsolete_folder_entries_are_reviewed_through_the_worker(self):
        """the review's obsolete Hakchi folder entries, read through the worker from hakchi's game storage on the console's own BusyBox exactly
        as the PC stand-in reads the same layout (made for this test): an "Original games" folder whose page holds a game and a way back, an
        "older" folder whose page is gone (the only one offered) and a folder whose page holds an entry with a space in its name (never asked
        about, so never called obsolete). Unticked, the installation goes ahead and leaves them alone. Ticked, this stand-in's console program
        cannot find hakchi's game folders (it has no hakchi of its own): the attempt stops there, and its undo, which needs the same folders,
        says it could not finish. Either way the entries stay as they were"""
        lay = os.path.join(self.t, "menu-layout"); gs = os.path.join(lay, "nes-usa"); want = {}
        def entry(page, code, title, exe):
            b = f"[Desktop Entry]\nType=Application\nExec={exe}\nPath=/var/saves/{code}\nName={title}\n".encode(); q = os.path.join(gs, page, code, code + ".desktop")
            os.makedirs(os.path.dirname(q), exist_ok=True)
            with open(q, "wb") as f: f.write(b)
            if " " not in code: want[f"/var/lib/hakchi/games/nes-usa/{page}/{code}/{code}.desktop"] = sha(b)
            return sha(b)
        entry("000", "CLV-S-70001", "Original games", "/bin/chmenu 071 /var/games")
        entry("071", "CLV-S-00000", "Back", "/bin/chmenu 000 /var/games")
        entry("071", "CLV-G-AAAAB", "A stand-in game", "/bin/clover-kachikachi-wr /var/games/CLV-G-AAAAB/CLV-G-AAAAB.nes")
        older = entry("000", "CLV-S-70002", "older", "/bin/chmenu 072 /var/games\r")
        entry("000", "CLV-S-70003", "Hand-made", "/bin/chmenu 073 /var/games")
        entry("073", "CLV-X 1", "An entry made by hand", "/bin/true")
        pc = os.path.join(self.t, "menu-standin"); CI.make_stand_in(pc, "hakchi-ready"); shutil.copytree(lay, os.path.join(pc, "var", "lib", "hakchi", "games"), dirs_exist_ok=True)
        expected = CI.obsolete_folders(CI.FakeConsole(pc), "nes-usa")
        self.assertEqual([(e["page"], e["code"], e["target"], e["name"], e["sha256"]) for e in expected["entries"]], [("000", "CLV-S-70002", "072", "older", older)], "the PC stand-in's own reading")
        c = self.host(trees=[("/var/lib/hakchi/games", lay)]); self.seed(c)
        self.assertEqual(CI.obsolete_folders(c, "nes-usa"), expected, "the same store, entries and digest through the worker")
        pf = CI.Installer(c, self.plan_a, self.pa, self.j).preflight(); mc = pf["menu_cleanup"]
        self.assertEqual((mc["store"], mc["entries"], mc["review"]), (expected["store"], expected["entries"], CI.cleanup_review(pf["auto_shutdown"]["token"], expected["digest"])))
        from console_engine.hakchi_publish import RETIRED
        def as_they_were(why):
            self.assertEqual({p: c.sha256(p) for p in want}, want, why); self.assertEqual(c.stat(RETIRED)["type"], "none", why)
        r = CI.Installer(c, self.plan_a, self.pa, self.j, reviewed=pf["auto_shutdown"]["token"], menu_cleanup=False).run()
        self.assertTrue(r["ok"], r); self.assertEqual(r["result"], "installed"); self.assertNotIn("menu_cleanup", r); as_they_were("left as they are when the person unticks it")
        pointer = self.state(c)["pointer"]; self.assertIsNotNone(pointer, "installed")
        pf = CI.Installer(c, self.plan_a, self.pa, self.j).preflight(); mc = pf["menu_cleanup"]
        self.assertEqual((mc["store"], mc["entries"]), (expected["store"], expected["entries"]), "still offered at the next review")
        r = CI.Installer(c, self.plan_a, self.pa, self.j, reviewed=mc["review"], menu_cleanup=True).run()
        self.assertEqual((r["ok"], r["result"], r["at"]), (False, "stopped", "menu-cleanup"), r); self.assertIn("could not be read", r["why"])
        self.assertFalse(r["rolled_back"]["ok"], r); self.assertIn("could not be read", " ".join(r["rolled_back"]["problems"]), r)
        self.assertEqual(self.state(c)["pointer"], pointer, "the installed copy stays in use"); as_they_were("nothing was moved aside")
    def test_13_the_consoles_automatic_demo_is_told_apart_through_the_worker(self):
        """the worker's menu-pause on the console's own BusyBox, its /proc stood in by files: the NES Classic's automatic demo (the stock
        launch's exact bytes, under the menu manager) is named by its identity, booleans only; a game someone started is a game. The demo's
        process number cannot exist on Linux, so its demo pause finds nothing to hold and changes nothing"""
        fixed = ["kachikachi", "--fullscreen", "--sync-guest-with-host", "--fds-initial-disk-insert-on-keypress", "--fds-auto-disk-side-switch", "--fds-disable-host-guest-sync-on-disk-op", "--keep-aspect-ratio"]
        rp = "/usr/share/games/nes/kachikachi/CLV-P-NAARE/autoplay/f5e4cd9f287a8233eee35ad1881b2770d9f2c453_0.inputs"
        demo = fixed + ["/var/squashfs/usr/share/games/nes/kachikachi/CLV-P-NAARE/CLV-P-NAARE.nes", "--volume", "70", "--load-state-file", rp + ".state", "--replay-inputs", rp]
        game = fixed + ["/var/lib/hakchi/games/nes-usa/.storage/CLV-H-ABCDE/CLV-H-ABCDE.nes", "--save-on-quit", "/var/cache/clover/volatile/CLV-H-ABCDE/0.state"]
        pid = "999999999"   # above Linux's largest process number
        def standin(tag, args):
            d = os.path.join(self.t, "proc-" + tag); os.makedirs(d, exist_ok=True); cmd = ("\0".join(args) + "\0").encode()
            files = {"/proc/4100/comm": b"clover-mcp\n", "/proc/4100/stat": b"4100 (clover-mcp) S 1 4100 4100 0 -1 4194560 100 0 0 0 10 5 0 0 20 0 3 0 500 123456 789\n",
                     f"/proc/{pid}/comm": b"kachikachi\n", f"/proc/{pid}/stat": f"{pid} (kachikachi) S 4100 {pid} {pid} 0 -1 4194560 100 0 0 0 10 5 0 0 20 0 3 0 777 123456 789\n".encode(),
                     f"/proc/{pid}/cmdline": cmd, "/dev/fb0": b""}
            seed = []
            for i, (p, b) in enumerate(files.items()):
                q = os.path.join(d, str(i))
                with open(q, "wb") as f: f.write(b)
                seed.append((p, q))
            return self.host(seed=seed, links=[(f"/proc/{pid}/fd/7", "/dev/fb0")]), cmd
        c, cmd = standin("demo", demo)
        r = c.menu_pause("studio-0123abcd", "0" * 16)
        self.assertEqual((r["paused"], r["state"], r.get("kind"), r.get("demo")), (False, "demo", None, f"{pid} 777 {sha(cmd)}"), r)
        self.assertEqual(r["screen_modes"], [{"mode": "demo", "readable": True, "replay": True, "save_options": False, "started_by_menu": True}])
        self.assertNotIn("CLV", json.dumps(r), "no game or path in the answer")
        d = c.menu_pause("studio-0123abcd", "1" * 16, demo=r["demo"])
        self.assertEqual((d["paused"], d.get("demo_changed")), (False, True), "no such process to hold: nothing stopped or written")
        self.assertFalse(c.menu_state()["paused_here"]); c.close()
        g, _ = standin("game", game)
        r = g.menu_pause("studio-0123abcd", "2" * 16)
        self.assertEqual((r["paused"], r["state"], r.get("kind"), r.get("demo")), (False, "program", "game", None), r)
        self.assertFalse(g.menu_state()["paused_here"]); g.close()

    def test_04_the_shipped_path_is_blocked_by_the_test_boundary(self):   # (both tiers open in this version: a test never reaches the shipped worker)
        refused = gate.GateClosed if not gate.allowed("install") else console_test_guard.RealConsoleBlocked
        with self.assertRaises(refused): open_worker_console("ssh")
        with self.assertRaises(refused): CI.open_console("clovershell")

if __name__ == "__main__":
    unittest.main(verbosity=2)
