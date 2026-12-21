"""K3 install engine (console_engine/ccs_install.py), PC only: every install, update, repair, failure, interruption, recovery, uninstall and data
export runs against a disposable folder standing in for a console that runs hakchi. No device, socket or shell is opened; a real console is
reached only through the console transport worker, which the test boundary blocks here. The fault cases fail every console change in turn, before it happens and after it happened (a call can change
the console and still fail), and require the stand-in to be byte for byte as it was, or the result to say exactly what is not.
  python tools/companion/test_ccs_install.py"""
from __future__ import annotations
import atexit, base64, hashlib, json, os, shutil, subprocess, sys, tempfile, time, unittest
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import console_test_guard   # noqa: E402,F401  (first: the controlled console boundary, k3e)
from console_engine import ccs_install as CI, gate   # noqa: E402
# the number of earlier CCS HOME versions to keep is read from CCS Console Workbench's settings (ccs_install.earlier_setting): in tests, from a
# file that is never written (the default) unless a test sets its own; never this PC's own settings
os.environ.setdefault("CCS_WORKBENCH_SETTINGS", os.path.join(tempfile.gettempdir(), f"ccs-tests-no-workbench-settings-{os.getpid()}.json"))

def sha(b): return hashlib.sha256(b).hexdigest()
def rd(p, mode="rb"):
    with open(p, mode) as f: return f.read()
def wr(p, b):
    os.makedirs(os.path.dirname(p), exist_ok=True)
    with open(p, "wb" if isinstance(b, bytes) else "w") as f: f.write(b)
def chooser_standin(d: str) -> dict:
    """the startup chooser package's own inputs for stand-in consoles: a stand-in program and one stand-in menu font with its license file (the
    real program and fonts are what the app ships; tools/console-nucleus/test_nucleus.py runs the chooser itself under qemu-arm)"""
    wr(os.path.join(d, "ccs-home-armv7"), b"\x7fELF\x01 stand-in chooser program for the tests")
    wr(os.path.join(d, "fonts", "silk17.ccsf"), b"CCSF stand-in font for the tests"); wr(os.path.join(d, "fonts", "OFL-Stand-in.txt"), b"stand-in license file for the tests\n")
    return {"program": os.path.join(d, "ccs-home-armv7"), "fonts": os.path.join(d, "fonts")}
CHOOSER_IN = tempfile.mkdtemp(prefix="ccs-chooser-in-"); atexit.register(shutil.rmtree, CHOOSER_IN, True)
CI.CHOOSER_INPUTS = chooser_standin(CHOOSER_IN)   # every stand-in console below builds the chooser package from these
def chooser_env() -> dict:   # the same inputs for a worker or backend process started by a test
    return {"CCS_CHOOSER_PROGRAM": CI.CHOOSER_INPUTS["program"], "CCS_CHOOSER_FONTS": CI.CHOOSER_INPUTS["fonts"]}
def registry_line(root: str) -> str | None: return CI.nucleus_start_state(CI.FakeConsole(root)).get("line")

def make_package(d: str, tag: str = "a", layout: str = "mod", extra: dict | None = None, modes: dict | None = None) -> str:
    files = {"bin/ccs-player-armv7": b"\x7fELF\x01" + tag.encode() * 4000, "session.json": json.dumps({"schema": "ccs-play-session/1", "tag": tag}).encode(),
             "home/pack.json": b'{"schema":"ccs-native-home-pack/2"}', "roms/" + "ab" * 32 + ".nes": b"NES\x1a" + bytes(24576), "startup/startup.json": b'{"choice":"random"}',
             "config/controller-map.txt": b"key 304 a\n"} | (extra or {})
    for rel, b in files.items(): wr(os.path.join(d, *rel.split("/")), b)
    man = {"schema": "ccs-console-package/1", "layout": layout, "label": f"test {tag}", "games": 1, "playable": 1, "startup": {"choice": "random"}, "player": {"sha256": sha(files["bin/ccs-player-armv7"])},
           "console_paths": {"pkg": "/tmp/ccs/pkg"} if layout in ("install", "mod", "nucleus") else {"pkg": "/hakchi/ccs/pkg"},
           "files": {rel: {"size": len(b), "sha256": sha(b), "kind": "x", "mode": (modes or {}).get(rel, "0o755" if rel.startswith("bin/") else "0o644")} for rel, b in files.items()}}
    wr(os.path.join(d, "MANIFEST.json"), json.dumps(man)); return d
def tree(root: str) -> dict:   # the whole stand-in, byte for byte (its link table included)
    out = {}
    for r, ds, fs in os.walk(root):
        for x in ds: q = os.path.join(r, x); out[os.path.relpath(q, root).replace("\\", "/") + "/"] = "dir"
        for f in fs: q = os.path.join(r, f); out[os.path.relpath(q, root).replace("\\", "/")] = sha(rd(q))
    return out
def changes(a: dict, b: dict) -> list: return sorted(k for k in set(a) | set(b) if a.get(k) != b.get(k))
def journal_ops(j): return [e.get("op") for e in CI.Installer.entries(j)]

class Base(unittest.TestCase):
    def setUp(self):
        self.t = tempfile.mkdtemp(prefix="ccs-k3-"); os.environ["CCS_WORKBENCH_SETTINGS"] = os.path.join(self.t, "workbench-settings.json")   # never this PC's own settings
        self.pkg = make_package(os.path.join(self.t, "pkg-a")); self.plan = CI.build_plan(self.pkg)
        self.root = os.path.join(self.t, "console"); CI.make_stand_in(self.root, "hakchi-ready"); self.jdir = os.path.join(self.t, "journals"); os.makedirs(self.jdir); self.n = 0
    def tearDown(self): shutil.rmtree(self.t, ignore_errors=True)
    def jnew(self): self.n += 1; return os.path.join(self.jdir, f"j{self.n}.jsonl")
    def con(self, root=None, **faults): return CI.FakeConsole(root or self.root, faults)
    def inst(self, plan=None, pkg=None, root=None, journal=None, **faults):
        return CI.Installer(self.con(root, **faults), plan or self.plan, pkg or self.pkg, journal or self.jnew())
    def pointer(self, root=None): c = self.con(root); b = c.read(CI.POINTER, 64); return b.decode().strip() if b else None
    def fork(self, name):   # a copy of the stand-in as it is now
        d = os.path.join(self.t, name); shutil.copytree(self.root, d); return d

class Plan(Base):
    def test_01_plan_is_immutable_and_named_by_its_hash(self):
        self.assertEqual(self.plan, CI.build_plan(self.pkg))
        f = CI.save_plan(self.plan, os.path.join(self.t, "plans")); self.assertTrue(f.endswith(self.plan["hash"] + ".json")); self.assertEqual(CI.load_plan(f), self.plan)
        j = json.loads(rd(f)); j["bytes"] += 1; wr(f, json.dumps(j))
        with self.assertRaises(CI.PlanError): CI.load_plan(f)
        self.assertIn("pack_install", " ".join(self.plan["never_written"]), "the plan says that hakchi's module install writes its overlay and uninstall list")
        self.assertIn("never removed", " ".join(self.plan["never_written"]), "the plan says that an add-on the console has is never removed")
    def test_02_ram_test_changed_and_misplaced_packages_are_refused(self):
        with self.assertRaises(CI.PlanError): CI.build_plan(make_package(os.path.join(self.t, "ram"), layout="ram-test"))
        with self.assertRaises(CI.PlanError) as e: CI.build_plan(make_package(os.path.join(self.t, "s81"), layout="install"))
        self.assertIn("removes at every start", str(e.exception), "a package for the earlier start-up module is refused: hakchi deletes that start file at every start")
        self.assertEqual(self.plan["layout"], "mod"); self.assertEqual(self.plan["addons"], CI.STUDIO_CHOICE, "Studio's default: CCS Mod, no CCS Nucleus")
        self.assertEqual({a: x["name"] for a, x in self.plan["packages"].items()}, {"mod": "ccs-mod"}); self.assertIsNone(self.plan["start_line"]); self.assertNotIn("start", self.plan["steps"])
        with self.assertRaises(CI.PlanError) as e: CI.build_plan(make_package(os.path.join(self.t, "nu"), layout="nucleus"))
        self.assertIn("prepare the HOME menu again", str(e.exception), "there is one CCS HOME layout: a package made for another is refused")
        b = make_package(os.path.join(self.t, "bad")); wr(os.path.join(b, "session.json"), rd(os.path.join(b, "session.json")) + b"x")
        with self.assertRaises(CI.PlanError): CI.build_plan(b)
        m = make_package(os.path.join(self.t, "old-place")); man = json.loads(rd(os.path.join(m, "MANIFEST.json"))); man["console_paths"] = {"pkg": "/var/lib/ccs/pkg/current"}; wr(os.path.join(m, "MANIFEST.json"), json.dumps(man))
        with self.assertRaises(CI.PlanError): CI.build_plan(m)
    def test_03_package_paths_and_modes_are_validated(self):
        for i, (rel, mode) in enumerate((("../escape", None), ("roms/../../x", None), ("a//b", None), (".hidden", None), ("roms/..x", None), ("ok/file", "0o4755"), ("notbin/run", "0o755"), ("a\\b", None))):
            d = os.path.join(self.t, f"v{i}"); make_package(d)
            man = json.loads(rd(os.path.join(d, "MANIFEST.json"))); man["files"][rel] = {"size": 1, "sha256": sha(b"x"), "mode": mode or "0o644"}; wr(os.path.join(d, "MANIFEST.json"), json.dumps(man))
            if CI.REL_RE.match(rel) and ".." not in rel: wr(os.path.join(d, *rel.split("/")), b"x")
            with self.assertRaises((CI.PlanError, OSError), msg=rel): CI.build_plan(d)
        d = os.path.join(self.t, "dup"); make_package(d, extra={"Session.JSON": b"{}"})
        with self.assertRaises(CI.PlanError): CI.build_plan(d)

class Install(Base):
    def test_10_preflight_refusals_change_nothing(self):
        def case(name, setup, words):
            root = self.fork(name); setup(root); before = tree(root); r = self.inst(root=root).run()
            self.assertFalse(r["ok"], name); self.assertEqual(r["result"], "refused", (name, r)); self.assertIn(words, r["why"], name); self.assertEqual(changes(before, tree(root)), [], name)
        def cfg(**k): return lambda root: wr(os.path.join(root, "console.json"), json.dumps(json.loads(rd(os.path.join(root, "console.json"))) | k))
        case("stock", cfg(kernel="3.4.113"), "must be set up first (Set Up This Console in Install on Console)")
        case("full", cfg(free_bytes=1000), "not enough room")
        case("foreign-current", lambda root: CI.FakeConsole(root).link(CI.POINTER, "/var/lib/ccs/pkg/someone-elses"), "not this program's pointer")
        case("unknown-pointer", lambda root: wr(os.path.join(root, "var/lib/ccs/pkg/current"), "0123456789abcdef.01234567\n"), "records do not know")
        case("root-link", lambda root: (shutil.rmtree(os.path.join(root, "var/lib/ccs")), CI.FakeConsole(root).link("/var/lib/ccs", "/var/saves")), "a link")
        case("foreign-ccs-home", lambda root: (wr(os.path.join(root, "var/lib/hakchi/rootfs/etc/init.d/S81clover-mcp"), b"#!/bin/sh\nnot ours\n"),
                                               wr(os.path.join(root, "var/lib/hakchi/hmod/uninstall-ccs-home"), 'rm -f "$rootfs/./etc/init.d/S81clover-mcp"\n')), "did not make")
        nuc = CI.addon_package("nucleus"); mod = CI.addon_package("mod"); cho = CI.addon_package("nucleus-chooser")
        case("other-addon", lambda root: CI.FakeConsole(root).pack_install(nuc["name"], nuc["hmod"]), CI.REMOVES_TEXT)   # Studio's default choice would take CCS Nucleus away
        def changed(root): CI.FakeConsole(root).pack_install(mod["name"], mod["hmod"]); wr(os.path.join(root, "var/lib/hakchi/rootfs/bin/ccs-mod"), b"#!/bin/sh\n# changed by someone\n")
        case("changed-method", changed, "were changed")
        def unknown(root): CI.FakeConsole(root).pack_install(mod["name"], mod["hmod"]); f = os.path.join(root, "var/lib/hakchi/rootfs/etc/ccs/mod/VERSION"); wr(f, rd(f).replace(mod["package_id"].encode(), b"not-a-package-record"))
        case("unknown-method-package", unknown, "does not recognize")
        case("program-without-package", lambda root: wr(os.path.join(root, "var/lib/hakchi/rootfs/bin/ccs-mod"), b"#!/bin/sh\n"), "hakchi does not list its package")
        case("chooser-program-without-package", lambda root: wr(os.path.join(root, "var/lib/hakchi/rootfs/etc/ccs/nucleus/chooser/bin/ccs-home-armv7"), b"\x7fELF"), "hakchi does not list its package")
        def chooser_alone(root): c = CI.FakeConsole(root); c.pack_install(nuc["name"], nuc["hmod"]); c.pack_install(cho["name"], cho["hmod"]); c.pack_uninstall(nuc["name"])
        case("chooser-without-nucleus", chooser_alone, "does not recognize")   # CCS Nucleus's removal took its chooser's files and hakchi still lists the chooser
        def bad_registry(root): CI.FakeConsole(root).pack_install(nuc["name"], nuc["hmod"]); wr(os.path.join(root, "var/lib/ccs/nucleus/registry"), b"schema=ccs-boot-registry/1\ndefault=native\nend=0\n")
        case("nucleus-settings-unreadable", bad_registry, "CCS Nucleus's settings on this console cannot be read")
        case("damaged-record", lambda root: wr(os.path.join(root, "var/lib/ccs/install/v-0123456789abcdef.01234567.json"), b"{not json"), "cannot all be read")
        case("pending-attempt", lambda root: wr(os.path.join(root, "var/lib/ccs/install/attempt-0badc0de.json"), json.dumps({"schema": "ccs-install-attempt/1", "attempt": "0badc0de"})), "did not finish")
        case("other-saves", lambda root: wr(os.path.join(root, "var/lib/ccs/data/IDENTITY.json"), json.dumps({"schema": "ccs-console-data/1", "state_identity": {"platform": "windows-x86_64", "core": "fceumm", "core_version": "ac0d00a7"}})), "another player build")
    def test_11_install_places_verifies_and_keeps_everything_else(self):
        before = tree(self.root); r = self.inst().run(); self.assertTrue(r["ok"], r); self.assertEqual(r["result"], "installed")
        copy = r["copy"]; self.assertRegex(copy, CI.COPY_RE); self.assertEqual(self.pointer(), copy); c = self.con()
        for f in self.plan["files"]: self.assertEqual(c.sha256(f"{CI.PKG_DIR}/{copy}/{f['path']}"), f["sha256"])
        mp = CI.addon_package("mod"); mf = c.method_files("ccs-mod")
        self.assertEqual(mf["package"], mp["package_id"]); self.assertEqual({p: s for p, s in mf["files"].items()}, mp["files"], "CCS Mod's package installed through hakchi's pack_install: every file it lists, unchanged")
        self.assertFalse(os.path.exists(os.path.join(self.root, "var/lib/hakchi/rootfs/etc/init.d/S81clover-mcp")), "no start file that hakchi deletes at every start is written")
        self.assertTrue(rd(os.path.join(self.root, "var/lib/hakchi/hmod/uninstall-ccs-mod")).startswith(b"# CCS Mod for Hakchi: removal"), "hakchi keeps the package's own removal ahead of its generated list")
        ch = changes(before, tree(self.root))
        self.assertTrue(all(k.startswith(("var/lib/ccs/pkg/" + copy, "var/lib/ccs/pkg/current", "var/lib/ccs/install", "var/lib/ccs/data", "var/lib/hakchi/rootfs/bin/ccs-mod", "var/lib/hakchi/rootfs/etc/ccs", "var/lib/hakchi/hmod/uninstall-ccs-mod"))
                            or k in ("var/lib/hakchi/rootfs/bin/", "var/lib/hakchi/rootfs/etc/", "var/lib/clover/profiles/0/shutdown.txt", "var/lib/ccs/auto-shutdown") for k in ch), ch)
        # the first setup by this program turns the console's own Auto-Shutdown off (the stand-in starts with its default, On), with the note
        self.assertEqual(rd(os.path.join(self.root, "var/lib/clover/profiles/0/shutdown.txt")), b"0"); self.assertEqual(rd(os.path.join(self.root, "var/lib/ccs/auto-shutdown")), b"off\n")
        self.assertTrue(r["auto_shutdown"]["ok"], r); self.assertEqual(r["menu"]["restarted"], True, r)
        self.assertEqual(CI.stock_digest(self.root), {rel: sha(b) for rel, b in CI.STOCK_SAMPLE.items()}, "stock games, saves, the stock script, hakchi's other module and the unknown folder unchanged")
        recs = CI.read_records(c); self.assertEqual(list(recs["versions"]), [copy]); self.assertEqual(recs["attempts"], {}, "the attempt record is closed"); self.assertEqual(len(recs["modules"]), 1)
        self.assertTrue(r["record_closed"]); self.assertIn("/var/lib/ccs/pkg/someone-elses", r["kept_changed_or_unknown"])
    def test_12_the_same_plan_again_changes_nothing(self):
        self.assertTrue(self.inst().run()["ok"]); before = tree(self.root); c = self.con()
        r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run(); self.assertEqual(r["result"], "no-change"); self.assertEqual(c.writes, []); self.assertEqual(changes(before, tree(self.root)), [])
    def test_13_update_keeps_data_and_the_earlier_versions_the_setting_keeps(self):
        a = self.inst().run(); self.assertTrue(a["ok"])
        wr(os.path.join(self.root, "var/lib/ccs/data/saves/x/slot1.ccsstate"), b"my slot")
        pkg_b = make_package(os.path.join(self.t, "pkg-b"), "b"); plan_b = CI.build_plan(pkg_b); r = self.inst(plan_b, pkg_b).run(); self.assertTrue(r["ok"], r)
        self.assertEqual(plan_b["earlier_home_versions"], 1, "one earlier version by default")
        self.assertEqual(self.pointer(), r["copy"]); self.assertEqual(rd(os.path.join(self.root, "var/lib/ccs/data/saves/x/slot1.ccsstate")), b"my slot")
        old = os.path.join(self.root, "var/lib/ccs/pkg", a["copy"]); self.assertIn("MANIFEST.json", os.listdir(old), "the default keeps the copy before, whole")
        self.assertEqual(r["preflight"]["earlier"]["remove"], []); self.assertEqual(json.loads(rd(os.path.join(self.root, f"var/lib/ccs/install/v-{r['copy']}.json")))["previous"], a["copy"])
        vr = json.loads(rd(os.path.join(self.root, f"var/lib/ccs/install/v-{r['copy']}.json")))
        self.assertRegex(vr["installed_utc"], r"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$", "the copy record says when it was installed (this PC's time)")
        rv = {x["copy"]: x for x in r["preflight"]["earlier"]["copies"]}
        self.assertTrue(rv[a["copy"]]["in_use_now"] and rv[r["copy"]]["in_use"] and rv[r["copy"]]["new"] and rv[a["copy"]]["installed_utc"] is not None and rv[a["copy"]]["allocated_bytes"] is None,
                        ("the review: the copy in use now with its date, the new copy, and the space on the storage not measured here (unknown)", rv))
        # keep none: the clean copy before goes once the new one is in use and read back; a copy with a file the owner added stays whole
        wr(os.path.join(old, "owner-notes.txt"), b"KEEP"); mid = os.path.join(self.root, "var/lib/ccs/pkg", r["copy"])
        pkg_c = make_package(os.path.join(self.t, "pkg-c"), "c"); plan_c = CI.build_plan(pkg_c, earlier=0); rc = self.inst(plan_c, pkg_c).run(); self.assertTrue(rc["ok"], rc)
        self.assertEqual(sorted(rc["preflight"]["earlier"]["remove"]), sorted([r["copy"], a["copy"]]), "the review names both earlier copies (each is checked again before it goes)")
        self.assertFalse(os.path.exists(mid), "keep none: the clean earlier copy removed")
        self.assertIn("owner-notes.txt", os.listdir(old)); self.assertIn("MANIFEST.json", os.listdir(old), "a changed earlier copy is kept whole, never in part")
        ear = next(t["earlier"] for t in rc["tidy"] if "earlier" in t); self.assertEqual(ear["why"][a["copy"]], "changed since it was installed")
        self.assertTrue(any(t.get("copy") == r["copy"] and t.get("removed") and "Console Restore" in t.get("restore", "") for t in rc["tidy"]))
        self.assertEqual(rd(os.path.join(self.root, "var/lib/ccs/data/saves/x/slot1.ccsstate")), b"my slot", "saves untouched by the clean-up")
    def test_13b_the_setting_comes_from_the_workbench_settings(self):
        f = os.environ["CCS_WORKBENCH_SETTINGS"]
        wr(f, json.dumps({"schema": "ccs-console-backup-settings/1", "earlier_home_versions": 3}).encode()); self.assertEqual(CI.build_plan(self.pkg)["earlier_home_versions"], 3)
        wr(f, json.dumps({"schema": "ccs-console-backup-settings/1", "earlier_home_versions": 0}).encode()); self.assertEqual(CI.build_plan(self.pkg)["earlier_home_versions"], 0, "none is a valid choice")
        for bad in (-1, 10, "2", True, None):
            wr(f, json.dumps({"earlier_home_versions": bad}).encode()); self.assertEqual(CI.build_plan(self.pkg)["earlier_home_versions"], 1, f"{bad!r} is not a valid number: the default")
        wr(f, b"not json"); self.assertEqual(CI.build_plan(self.pkg)["earlier_home_versions"], 1)
        self.assertEqual(CI.build_plan(self.pkg, earlier=2)["earlier_home_versions"], 2, "a request's own choice comes first")
    def test_14_repair_never_touches_the_copy_in_use_until_the_switch(self):
        a = self.inst().run(); live = os.path.join(self.root, "var/lib/ccs/pkg", a["copy"]); s = os.path.join(live, "session.json"); wr(s, rd(s) + b" ")
        snap = tree(self.root); n = len(self.plan["files"]) + 4
        r = self.inst(before=n).run(); self.assertFalse(r["ok"]); self.assertTrue(r["rolled_back"]["ok"], r); self.assertEqual(changes(snap, tree(self.root)), [], "a failed repair leaves everything as it was")
        r = self.inst().run(); self.assertTrue(r["ok"], r); self.assertNotEqual(r["copy"], a["copy"]); self.assertEqual(self.pointer(), r["copy"])
        self.assertIn("MANIFEST.json", os.listdir(live), "the earlier copy, changed after it was installed, is kept whole")

    def test_15_another_version_of_ccs_mod_is_updated_by_its_own_install(self):
        mp = CI.addon_package("mod"); CI.FakeConsole(self.root).pack_install(mp["name"], mp["hmod"])   # e.g. placed by an earlier Workbench
        f = os.path.join(self.root, "var/lib/hakchi/rootfs/etc/ccs/mod/VERSION"); wr(f, rd(f).replace(mp["package_id"].encode(), b"a" * 64))
        r = self.inst().run(); self.assertTrue(r["ok"], r); self.assertEqual((r["preflight"]["update"], r["preflight"]["add"]), (["ccs-mod"], []))
        self.assertEqual(r["updated"], ["ccs-mod"])
        self.assertEqual(self.con().method_files("ccs-mod")["package"], mp["package_id"], "CCS Mod's own install updated it")

class Faults(Base):
    """every console change of a first install, an update and a repair fails in turn, before and after it happens"""
    def count(self, setup):
        root = self.fork("count"); setup(root); c = self.con(root); r = CI.Installer(c, *self.args(root), self.jnew()).run(); self.assertTrue(r["ok"], r)
        es = CI.Installer.entries(self.j_last()); return c.nchanges
    def j_last(self): return os.path.join(self.jdir, f"j{self.n}.jsonl")
    def args(self, root): return self.plan_x, self.pkg_x
    def sweep(self, label, setup):
        total = self.count(setup); seen = {"rolled": 0, "installed": 0}
        for n in range(1, total + 1):
            for kind in ("before", "after"):
                with self.subTest(case=label, change=n, kind=kind):
                    root = self.fork(f"{label}-{kind}-{n}"); setup(root); before = tree(root); j = self.jnew()
                    r = CI.Installer(self.con(root, **{kind: n}), *self.args(root), j).run()
                    if "installed" in journal_ops(j):
                        seen["installed"] += 1
                        if "cleanup-stopped" in journal_ops(j):   # a change after the verification was not confirmed: nothing more was written, the attempt stays open
                            self.assertFalse(r["ok"], r); self.assertEqual(r["result"], "cleanup-stopped"); self.assertTrue(r["verified"]); self.assertFalse(r["record_closed"])
                            self.assertEqual(journal_ops(j)[-2:], ["cleanup-stopped", "end"]); self.assertIn("No further writes", r["next"])
                        else: self.assertTrue(r["ok"], r); self.assertEqual(r["result"], "installed"); self.assertTrue(r["record_closed"])
                        if CI.read_records(self.con(root))["attempts"]:   # the record could not be closed: the next run refuses until that attempt is finished
                            self.assertEqual(self.inst(*self.args(root), root=root).run()["result"], "refused")
                            fin = CI.Installer(self.con(root), *self.args(root), j).resume(); self.assertEqual(fin["result"], "installed", fin)
                            self.assertEqual(CI.read_records(self.con(root))["attempts"], {})
                    else:
                        seen["rolled"] += 1; self.assertFalse(r["ok"]); self.assertTrue(r["rolled_back"]["ok"], r)
                        self.assertEqual(changes(before, tree(root)), [], f"{label}: change {n} {kind}: the stand-in is exactly as before")
                    shutil.rmtree(root, ignore_errors=True)
        self.assertGreater(seen["rolled"], 10); self.assertGreater(seen["installed"], 0)
    def test_20_first_install(self):
        self.plan_x, self.pkg_x = self.plan, self.pkg; self.sweep("first", lambda root: None)
    def test_21_update(self):
        self.assertTrue(self.inst().run()["ok"]); pkg_b = make_package(os.path.join(self.t, "pkg-b"), "b"); self.plan_x, self.pkg_x = CI.build_plan(pkg_b), pkg_b; self.sweep("update", lambda root: None)
    def test_22_repair_over_the_earlier_start_up_module(self):
        """a console where an earlier version installed its start-up module ccs-home (recorded; its start file already deleted by hakchi at a
        start): the repair installs CCS Mod and only then retires the earlier module through hakchi's pack_uninstall of its own list"""
        self.assertTrue(self.inst().run()["ok"]); copy = self.pointer()
        s = os.path.join(self.root, "var/lib/ccs/pkg", copy, "session.json"); wr(s, rd(s) + b" ")
        CI.FakeConsole(self.root).pack_uninstall("ccs-mod"); os.remove(os.path.join(self.root, f"var/lib/ccs/install/module-{CI.addon_package('mod')['sha256'][:16]}.json"))
        old = CI.S81_OVERRIDE.encode()
        wr(os.path.join(self.root, "var/lib/hakchi/hmod/uninstall-ccs-home"), '\n# auto-generated\nrm -f "$rootfs/./etc/init.d/S81clover-mcp"\nrmdir --ignore-fail-on-non-empty "$rootfs/./etc/init.d"\n')
        wr(os.path.join(self.root, f"var/lib/ccs/install/module-{sha(old)[:16]}.json"), json.dumps({"schema": "ccs-owned-module/1", "name": "ccs-home", "path": CI.LEGACY_FILE, "sha256": sha(old)}))
        self.plan_x, self.pkg_x = self.plan, self.pkg; self.sweep("repair", lambda root: None)
        r = self.inst().run(); self.assertTrue(r["ok"], r); c = self.con()
        self.assertEqual(c.pack_files("ccs-home"), {}, "the earlier module retired"); self.assertEqual(c.method_files("ccs-mod")["package"], CI.addon_package("mod")["package_id"])
        self.assertNotIn(f"module-{sha(old)[:16]}.json", os.listdir(os.path.join(self.root, "var/lib/ccs/install")), "and its record tidied once nothing of it is installed")
    def test_23_a_crash_after_any_change_is_recovered_from_that_attempts_journal(self):
        self.assertTrue(self.inst().run()["ok"]); pkg_b = make_package(os.path.join(self.t, "pkg-b"), "b"); plan_b = CI.build_plan(pkg_b)
        self.plan_x, self.pkg_x = plan_b, pkg_b; total = self.count(lambda root: None)
        for n in range(1, total + 1):
            with self.subTest(change=n):
                root = self.fork(f"crash-{n}"); before = tree(root); j = self.jnew()
                with self.assertRaises(SystemExit): CI.Installer(self.con(root, crash_after=n), plan_b, pkg_b, j).run()
                if CI.read_records(self.con(root))["attempts"]: self.assertEqual(self.inst(plan_b, pkg_b, root=root).run()["result"], "refused", "a new attempt waits for the interrupted one")
                r = CI.Installer(self.con(root), plan_b, pkg_b, j).resume()
                if "installed" in journal_ops(j): self.assertEqual(r["result"], "installed", r)
                else: self.assertEqual(r["result"], "rolled-back", r); self.assertEqual(changes(before, tree(root)), [], f"crash after change {n}")
                self.assertEqual(CI.read_records(self.con(root))["attempts"], {})
                self.assertEqual(CI.Installer(self.con(root), plan_b, pkg_b, j).resume()["result"], "nothing to resume", "a finished recovery is never repeated")
                shutil.rmtree(root, ignore_errors=True)
    def test_23b_keep_none_never_loses_the_copy_in_use_before_the_switch(self):
        """earlier versions to keep: none. A crash after any change before the switch is read back rolls back to exactly the state before,
        the copy in use whole (the only one to go back to); after it, the new copy is in use and the attempt finishes"""
        a = self.inst().run(); self.assertTrue(a["ok"]); pkg_b = make_package(os.path.join(self.t, "pkg-b"), "b"); plan_b = CI.build_plan(pkg_b, earlier=0)
        self.plan_x, self.pkg_x = plan_b, pkg_b; total = self.count(lambda root: None)
        for n in range(1, total + 1):
            with self.subTest(change=n):
                root = self.fork(f"crash0-{n}"); before = tree(root); j = self.jnew()
                with self.assertRaises(SystemExit): CI.Installer(self.con(root, crash_after=n), plan_b, pkg_b, j).run()
                r = CI.Installer(self.con(root), plan_b, pkg_b, j).resume()
                if "installed" in journal_ops(j): self.assertEqual(r["result"], "installed", r); self.assertNotEqual(rd(os.path.join(root, "var/lib/ccs/pkg/current")).strip().decode(), a["copy"])
                else:
                    self.assertEqual(r["result"], "rolled-back", r); self.assertEqual(changes(before, tree(root)), [], f"crash after change {n}")
                    self.assertIn("MANIFEST.json", os.listdir(os.path.join(root, "var/lib/ccs/pkg", a["copy"])), "the copy in use is whole: nothing went before the switch")
                shutil.rmtree(root, ignore_errors=True)

class Recovery(Base):
    def test_30_a_journal_is_never_reused_and_a_finished_attempt_never_undone(self):
        j = self.jnew(); self.assertTrue(CI.Installer(self.con(), self.plan, self.pkg, j).run()["ok"]); snap = tree(self.root)
        r = CI.Installer(self.con(), self.plan, self.pkg, j).run(); self.assertEqual(r["result"], "refused"); self.assertIn("never reused", r["why"])
        r = CI.Installer(self.con(), self.plan, self.pkg, j).resume(); self.assertEqual(r["result"], "nothing to resume"); self.assertEqual(changes(snap, tree(self.root)), [])
    def test_31_recovery_is_bound_to_its_attempt_plan_and_console(self):
        j = self.jnew()
        with self.assertRaises(SystemExit): CI.Installer(self.con(crash_after=6), self.plan, self.pkg, j).run()
        rec = [n for n in os.listdir(os.path.join(self.root, "var/lib/ccs/install")) if n.startswith("attempt-")][0]; p = os.path.join(self.root, "var/lib/ccs/install", rec)
        good = rd(p); bad = json.loads(good); bad["plan"] = "0" * 64; wr(p, json.dumps(bad)); snap = tree(self.root)
        r = CI.Installer(self.con(), self.plan, self.pkg, j).resume(); self.assertEqual(r["result"], "refused"); self.assertEqual(changes(snap, tree(self.root)), [])
        wr(p, good); other = make_package(os.path.join(self.t, "pkg-other"), "o")
        self.assertEqual(CI.Installer(self.con(), CI.build_plan(other), other, j).resume()["result"], "refused", "another plan's recovery does not use this journal")
        self.assertEqual(CI.Installer(self.con(), self.plan, self.pkg, j).resume()["result"], "rolled-back")
    def test_32_a_real_console_stops_and_never_rolls_back_by_itself(self):
        before = tree(self.root); j = self.jnew(); i = CI.Installer(self.con(after=7), self.plan, self.pkg, j); i.auto_rollback = False   # the physical policy
        r = i.run(); self.assertEqual(r["result"], "stopped"); self.assertIsNone(r["rolled_back"]); self.assertIn("G3", r["next"])
        self.assertNotEqual(changes(before, tree(self.root)), [], "left as it was when it stopped"); self.assertTrue(CI.read_records(self.con())["attempts"])
        r = CI.Installer(self.con(), self.plan, self.pkg, j).resume(); self.assertEqual(r["result"], "rolled-back"); self.assertEqual(changes(before, tree(self.root)), [])
    def test_33_a_failed_rollback_is_reported_not_claimed(self):
        class Flaky(CI.FakeConsole):
            def rmdir(self, path): raise ConnectionError("the console stopped answering")
            def remove(self, path, h):
                if "/install/" in path: raise ConnectionError("the console stopped answering")
                return super().remove(path, h)
        r = CI.Installer(Flaky(self.root, {"before": 12}), self.plan, self.pkg, self.jnew()).run()
        self.assertFalse(r["ok"]); self.assertFalse(r["rolled_back"]["ok"]); self.assertIn("no further writes", r["rolled_back"]["next"]); self.assertTrue(r["rolled_back"]["problems"])
    def test_34_cancel_before_the_switch_rolls_back(self):
        before = tree(self.root); calls = {"n": 0}
        def cancel(): calls["n"] += 1; return calls["n"] > 3
        r = CI.Installer(self.con(), self.plan, self.pkg, self.jnew(), cancel=cancel).run(); self.assertEqual(r["result"], "cancelled"); self.assertTrue(r["rolled_back"]["ok"]); self.assertEqual(changes(before, tree(self.root)), [])

class Uninstall(Base):
    def test_40_uninstall_shows_what_goes_and_what_stays_then_restores_stock_start(self):
        pristine = tree(self.root); a = self.inst().run(); self.assertTrue(a["ok"])
        wr(os.path.join(self.root, "var/lib/ccs/data/saves/x/cart.sav"), b"battery"); wr(os.path.join(self.root, "var/lib/ccs/pkg", a["copy"], "owner-notes.txt"), b"KEEP")
        wr(os.path.join(self.root, "var/lib/ccs/pkg/0123456789abcdef.staging/owner.txt"), b"KEEP")
        p = CI.uninstall_plan(self.con()); self.assertTrue(p["ok"]); self.assertTrue(any("CCS Mod (ccs-mod" in x for x in p["remove"]), p["remove"])
        self.assertTrue(any("owner-notes.txt" in x for x in p["keep"]) and any("0123456789abcdef.staging" in x for x in p["keep"]) and any("saves" in x for x in p["keep"]), p)
        r = CI.uninstall(self.con()); self.assertTrue(r["ok"], r); self.assertEqual(r["data"], "kept")
        self.assertIsNone(self.con().method_files("ccs-mod")); self.assertIsNone(self.con().overlay_sha256("/bin/ccs-mod")); self.assertFalse(os.path.exists(os.path.join(self.root, "var/lib/hakchi/hmod/uninstall-ccs-mod")))
        self.assertEqual(rd(os.path.join(self.root, "var/lib/ccs/data/saves/x/cart.sav")), b"battery"); self.assertTrue(os.path.isfile(os.path.join(self.root, "var/lib/ccs/pkg", a["copy"], "owner-notes.txt")))
        self.assertTrue(os.path.isfile(os.path.join(self.root, "var/lib/ccs/pkg/0123456789abcdef.staging/owner.txt"))); self.assertEqual(CI.stock_digest(self.root), {k: sha(v) for k, v in CI.STOCK_SAMPLE.items()})
        self.assertIn("its own menu", r["after_restart"])
        r = CI.uninstall(self.con(), keep_data=False); self.assertTrue(r["ok"]); self.assertFalse(os.path.exists(os.path.join(self.root, "var/lib/ccs/data")))
    def test_41_uninstall_keeps_a_package_it_does_not_recognize_and_changed_method_files(self):
        self.assertTrue(self.inst().run()["ok"]); f = os.path.join(self.root, "var/lib/hakchi/rootfs/etc/ccs/mod/VERSION")
        good = rd(f); wr(f, good.replace(CI.addon_package("mod")["package_id"].encode(), b"not-a-package-record"))
        p = CI.uninstall_plan(self.con()); self.assertTrue(p["ok"]); self.assertFalse(any(a["op"] == "addon-uninstall" for a in p["actions"])); self.assertTrue(any("does not recognize" in k for k in p["keep"]), p["keep"])
        wr(f, good); wr(os.path.join(self.root, "var/lib/hakchi/rootfs/etc/ccs/mod/entry.png"), b"changed by someone")
        r = CI.uninstall(self.con()); self.assertTrue(r["verified"]["module_removed"], r)
        self.assertEqual(rd(os.path.join(self.root, "var/lib/hakchi/rootfs/etc/ccs/mod/entry.png")), b"changed by someone", "the package's own removal keeps a file someone changed")
    def test_42_an_interrupted_uninstall_is_finished_by_running_it_again(self):
        self.assertTrue(self.inst().run()["ok"]); base = self.fork("installed"); c = self.con(self.fork("count-u")); self.assertTrue(CI.uninstall(c)["ok"]); total = c.nchanges
        for n in range(1, total + 1):
            for kind in ("before", "after"):
                with self.subTest(change=n, kind=kind):
                    root = os.path.join(self.t, f"u-{kind}-{n}"); shutil.copytree(base, root)
                    try: CI.uninstall(self.con(root, **{kind: n}))
                    except (ConnectionError, OSError): pass
                    r = CI.uninstall(self.con(root)); self.assertTrue(r["ok"], r)
                    self.assertIsNone(self.con(root).method_files("ccs-mod")); self.assertEqual(CI.stock_digest(root), {k: sha(v) for k, v in CI.STOCK_SAMPLE.items()})
                    shutil.rmtree(root, ignore_errors=True)
    def test_43_data_export_copies_verifies_and_never_follows_a_link(self):
        self.assertTrue(self.inst().run()["ok"]); c = self.con()
        wr(os.path.join(self.root, "var/lib/ccs/data/saves/ab/slot1.ccsstate"), b"CCSSTATE" + bytes(300)); wr(os.path.join(self.root, "var/lib/ccs/data/game-settings/ab.json"), b"{}")
        c.link("/var/lib/ccs/data/saves/escape", "/var/saves")
        # k3c: a link left out makes the export partial, not ok (it was ok with the skip listed before)
        out = os.path.join(self.t, "export"); r = CI.export_data(c, out); self.assertFalse(r["ok"], r); self.assertEqual(r["status"], "partial"); self.assertEqual(r["files"], 3)
        self.assertTrue(any(s["path"] == "saves/escape" for s in r["skipped"])); self.assertTrue(CI.verify_export(out)["ok"])
        man = json.loads(rd(os.path.join(out, "EXPORT.json"))); self.assertEqual(man["schema"], "ccs-console-data-export/2"); self.assertEqual(man["identity"]["state_identity"], CI.STATE_IDENTITY)
        wr(os.path.join(out, "data/saves/ab/slot1.ccsstate"), b"tampered"); self.assertFalse(CI.verify_export(out)["ok"])

class Gate(Base):
    def test_50_a_real_console_goes_only_through_the_transport_worker_and_a_closed_tier_refuses_it(self):
        self.assertTrue(gate.PHYSICAL_WRITE_ENABLED and gate.PHYSICAL_INSPECT_ENABLED, "both tiers are open in this version")
        for kind in ("ssh", "clovershell"):   # the shipped opener (the transport worker): blocked here by the test boundary before any worker starts
            with self.assertRaises(console_test_guard.RealConsoleBlocked): CI.open_console(kind, "169.254.13.37")
        for kind in ("fel", "usb", "rndis", "", None):
            with self.assertRaises(ValueError): CI.open_console(kind, "169.254.13.37")   # no other kind of console connection exists
        try: os.remove(console_test_guard.LOG)
        except OSError: pass
        class Real(CI.FakeConsole): simulated = False
        r = Real(self.root); was = (gate.PHYSICAL_INSPECT_ENABLED, gate.PHYSICAL_WRITE_ENABLED)
        try:
            gate.PHYSICAL_INSPECT_ENABLED = gate.PHYSICAL_WRITE_ENABLED = False   # a build whose tiers are closed in code
            with self.assertRaises(gate.GateClosed): CI.Installer(r, self.plan, self.pkg, self.jnew())
            with self.assertRaises(gate.GateClosed): CI.uninstall(r)
            with self.assertRaises(gate.GateClosed): CI.export_data(r, os.path.join(self.t, "x"))
            with self.assertRaises(gate.GateClosed): CI.Installer.resume(type("I", (), {"c": r})())
            gate.PHYSICAL_INSPECT_ENABLED = True   # reads open, writes closed: a real console is read, never changed
            with self.assertRaises(gate.GateClosed): CI.Installer(r, self.plan, self.pkg, self.jnew()).run()
            with self.assertRaises(gate.GateClosed): CI.uninstall(r)
        finally: gate.PHYSICAL_INSPECT_ENABLED, gate.PHYSICAL_WRITE_ENABLED = was

class Method(Base):
    """the start-up is the add-ons' own (CCS Mod's tile, CCS Nucleus's start), never the start file hakchi deletes (what the add-ons do on a
    console, with hakchi's own pack_install, preinit and rcS: tools/console-nucleus/test_nucleus.py under qemu-arm)"""
    def test_60_the_addon_packages_are_the_workbench_preparation_images_pinned_builds(self):
        sys.path.insert(0, os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "console-backup", "ram")))
        import build_images as BI
        self.assertEqual(set(BI.METHOD_SHAS), set(CI.ADDONS.values()), "the Workbench pins exactly the three add-on packages")
        for a in ("mod", "nucleus"): self.assertEqual(CI.addon_package(a)["sha256"], BI.METHOD_SHAS[CI.ADDONS[a]], f"{CI.ADDONS[a]}: the app installs the same bytes the Workbench places")
        worker = rd(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "console-worker", "CcsWorker", "Ops", "ConsolePath.cs")).decode()
        for n, s in BI.METHOD_SHAS.items(): self.assertIn(f'{{ "{n}", "{s}" }}', worker, f"the transport worker pins {n} to the same build")
        import re as _re
        self.assertEqual(len(_re.findall(r'\{ "ccs-[a-z-]+", "[0-9a-f]{64}" \}', worker.split("MethodPackages", 1)[1].split("};", 1)[0])), 3, "the transport worker pins three packages, no more")
    @unittest.skipUnless(os.environ.get("CCS_CHOOSER_PROGRAM") and os.environ.get("CCS_CHOOSER_FONTS"),
                         "the startup chooser's release inputs (CCS_CHOOSER_PROGRAM: the console build of ccs-home-armv7; CCS_CHOOSER_FONTS: the player's menu fonts) are not given, so its pinned bytes cannot be rebuilt here")
    def test_62_the_chooser_package_from_its_release_inputs_is_the_pinned_build(self):
        sys.path.insert(0, os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "console-backup", "ram")))
        import build_images as BI
        keep = CI.CHOOSER_INPUTS
        try: CI.CHOOSER_INPUTS = None; self.assertEqual(CI.addon_package("nucleus-chooser")["sha256"], BI.METHOD_SHAS["ccs-nucleus-chooser"])
        finally: CI.CHOOSER_INPUTS = keep
    def test_63_without_its_inputs_the_chooser_is_refused_in_plain_words(self):
        keep = CI.CHOOSER_INPUTS; env = {k: os.environ.pop(k) for k in ("CCS_CHOOSER_PROGRAM", "CCS_CHOOSER_FONTS", "CCS_NATIVE_HOME_RUNTIME", "CCS_PLAYER_FONTS") if k in os.environ}
        try:
            CI.CHOOSER_INPUTS = {"program": os.path.join(self.t, "no-program"), "fonts": os.path.join(self.t, "no-fonts")}
            with self.assertRaises(CI.Refused) as e: CI.build_plan(self.pkg, {"nucleus": "chooser"})
            self.assertEqual(e.exception.why, CI.CHOOSER_MISSING)
            self.assertEqual(CI.build_plan(self.pkg, {"nucleus": "direct"})["addons"]["nucleus"], "direct", "CCS Nucleus without its chooser needs no such inputs")
        finally: CI.CHOOSER_INPUTS = keep; os.environ.update(env)
    def test_61_nothing_installs_the_start_file_hakchi_removes(self):
        self.assertNotIn(CI.LEGACY_FILE, json.dumps({k: v for k, v in self.plan.items() if k != "never_written"}), "the plan names no S81clover-mcp")
        self.assertTrue(self.inst().run()["ok"])
        self.assertFalse(os.path.exists(os.path.join(self.root, "var/lib/hakchi/rootfs" + CI.LEGACY_FILE)) and not os.path.exists(os.path.join(self.root, "var/lib/hakchi/hmod/uninstall-ccs-home")))
        hp = CI.make_stand_in(os.path.join(self.t, "nu"), "with-nucleus"); before = tree(hp.root); r = self.inst(root=hp.root).run()
        self.assertEqual(r["result"], "refused"); self.assertEqual(r["why"], CI.REMOVES_TEXT); self.assertEqual(changes(before, tree(hp.root)), [], "a choice that would take CCS Nucleus away: refused, nothing changed")
        self.assertFalse(os.path.exists(os.path.join(self.root, "var/lib/hakchi/rootfs/etc/init.d/S81ccs-mod")), "CCS Mod has no start script of its own")
        self.assertFalse(os.path.exists(os.path.join(self.root, "var/lib/ccs/policy")), "and there is no policy file")

class EarlierCopiesAndMenus(Base):
    """the earlier copies an installation removes after the switch: never one an entry of the console's menus names or may name (read
    when the review is made, after this collection's entries are written and again just before each copy goes); a removal the console does
    not confirm stops every write that would follow, the attempt's record stays open and the result says what is known"""
    OTHER = "/var/lib/hakchi/games/nes-usa/CLV-L-OTHER/CLV-L-OTHER.desktop"
    OWN = "var/lib/ccs/owned/published.own"
    def entry(self, root, path, copy, kind="pkg"):   # an Original Menu entry of another program that launches a file of one of this program's copies
        wr(os.path.join(root, *path.strip("/").split("/")), f"[Desktop Entry]\nName=Other\nExec=/bin/sh /var/lib/ccs/{kind}/{copy}/bin/ccs-player-armv7 --other\n".encode())
    def install(self, tag, root=None, earlier=None, console=None, **faults):
        pkg = make_package(os.path.join(self.t, f"pkg-{tag}"), tag); plan = CI.build_plan(pkg, earlier=earlier)
        return CI.Installer(console or CI.FakeConsole(root or self.root, faults), plan, pkg, self.jnew()).run()
    def games_copy(self, root, copy="dddddddddddddddd.eeeeeeee"):   # an earlier games copy of this program's, recorded, its file unchanged
        b = b"NES\x1a" + bytes(16); wr(os.path.join(root, "var/lib/ccs/games", copy, "roms/piece.nes"), b)
        wr(os.path.join(root, "var/lib/ccs/install", f"games-{copy}.json"), json.dumps({"schema": CI.GO.RECORD, "copy": copy, "version": copy.split(".")[0], "files": {"roms/piece.nes": sha(b)}}))
        return copy
    def earlier(self, r): return next(x for x in r["tidy"] if "earlier" in x)

    def test_70_an_earlier_copy_another_menu_entry_names_is_kept_with_the_default_setting(self):
        a = self.install("a"); b = self.install("b"); self.assertTrue(a["ok"] and b["ok"])
        control = self.fork("control"); self.entry(self.root, self.OTHER, a["copy"])
        r = self.install("c")
        self.assertTrue(r["ok"], r); self.assertEqual(r["result"], "installed"); self.assertTrue(r["record_closed"])
        rev = r["preflight"]["earlier"]; self.assertEqual(rev["keep"], 1); self.assertNotIn(a["copy"], rev["remove"], "the review does not offer a copy an entry names")
        self.assertEqual(rev["why"][a["copy"]], CI.NAMED_YES); self.assertEqual({x["copy"]: x["named"] for x in rev["copies"]}[a["copy"]], "yes")
        t = self.earlier(r); self.assertEqual(t["earlier"]["remove"], []); self.assertEqual(t["earlier"]["why"][b["copy"]], "an earlier version kept")
        self.assertEqual(t["named_by"], {a["copy"]: [self.OTHER]})
        c = self.con()
        for f in self.plan["files"]: self.assertIsNotNone(c.sha256(f"{CI.PKG_DIR}/{a['copy']}/{f['path']}"), f["path"])
        self.assertTrue(os.path.isfile(os.path.join(self.root, *self.OTHER.strip("/").split("/"))), "the other program's entry stays")
        self.assertEqual(sorted(CI.read_records(c)["versions"]), sorted([a["copy"], b["copy"], r["copy"]]))
        rc = self.install("c2", root=control); self.assertTrue(rc["ok"], rc)   # the same installation where nothing names the oldest copy
        self.assertFalse(os.path.exists(os.path.join(control, "var/lib/ccs/pkg", a["copy"])), "without the entry the oldest copy goes, as the setting says")

    def test_71_entries_that_cannot_all_be_read_keep_every_earlier_copy(self):
        a = self.install("a"); self.assertTrue(a["ok"])
        def case(name, setup, **faults):
            root = self.fork(name); setup(root); before = tree(root); r = self.install("b", root=root, earlier=0, **faults)
            self.assertTrue(r["ok"], (name, r)); self.assertEqual(r["result"], "installed", name)
            t = self.earlier(r); self.assertEqual(t["earlier"]["remove"], [], name); self.assertEqual(t["earlier"]["why"][a["copy"]], CI.NAMED_UNKNOWN, name)
            self.assertEqual(r["preflight"]["earlier"]["remove"], [], name); self.assertEqual(r["preflight"]["earlier"]["why"][a["copy"]], CI.NAMED_UNKNOWN, name)
            gone = [k for k in changes(before, tree(root)) if k.startswith(("var/lib/ccs/pkg/" + a["copy"], "var/lib/ccs/install/v-" + a["copy"]))]
            self.assertEqual(gone, [], f"{name}: nothing of the earlier copy changed")
            return t
        unread = "/var/lib/hakchi/games/nes-usa/CLV-L-UNREAD/CLV-L-UNREAD.desktop"
        case("unreadable-entry", lambda root: wr(os.path.join(root, *unread.strip("/").split("/")), b"[Desktop Entry]\nExec=/bin/other\n"), menu_unreadable=unread)
        case("a-session-that-cannot-list-entries", lambda root: None, menu_refs_fail=True)
        t = case("the-usb-drive-folder-is-a-link", lambda root: CI.FakeConsole(root).link("/media/hakchi", "/var/lib/elsewhere"))
        self.assertIn("could be read", t["named_why"])
        # the console program's own record of entries on a USB drive or SD card that is not connected, and a record that cannot be read
        c = self.con(); name = "pkg/" + a["copy"]
        wr(os.path.join(self.root, *self.OWN.split("/")), ("schema=ccs-ownership/1\nmethod=published\npackage=none\nfile=" + "c" * 64 + " 0644 /media/hakchi/games/nes-usa/000/CLV-L-CCS/CLV-L-CCS.desktop\n").encode())
        n = CI.menu_names(c, [name]); self.assertEqual(n["named"], {name: "unknown"}); self.assertIn("USB drive or SD card", n["why"])
        os.makedirs(os.path.join(self.root, "media/hakchi")); self.assertEqual(CI.menu_names(c, [name])["named"], {name: "no"}, "the drive is there and read: nothing names it")
        os.remove(os.path.join(self.root, *self.OWN.split("/"))); os.makedirs(os.path.join(self.root, *self.OWN.split("/")))
        n = CI.menu_names(c, [name]); self.assertEqual(n["named"], {name: "unknown"}); self.assertIn("cannot be read", n["why"])

    def test_72_an_entry_on_a_connected_usb_drive_is_read_too(self):
        a = self.install("a"); self.assertTrue(a["ok"])
        named = self.fork("named"); self.entry(named, "/media/hakchi/games/nes-usa/000/CLV-L-USB/CLV-L-USB.desktop", a["copy"])
        r = self.install("b", root=named, earlier=0); self.assertTrue(r["ok"], r)
        self.assertEqual(self.earlier(r)["earlier"]["why"][a["copy"]], CI.NAMED_YES); self.assertTrue(os.path.isdir(os.path.join(named, "var/lib/ccs/pkg", a["copy"])))
        other = self.fork("other"); wr(os.path.join(other, "media/hakchi/games/nes-usa/000/CLV-L-USB/CLV-L-USB.desktop"), b"[Desktop Entry]\nExec=/bin/other\n")
        r = self.install("b", root=other, earlier=0); self.assertTrue(r["ok"], r)
        self.assertFalse(os.path.exists(os.path.join(other, "var/lib/ccs/pkg", a["copy"])), "the drive is there and read: nothing names the copy, so it goes")

    def test_73_a_copy_is_checked_again_just_before_it_goes(self):
        a = self.install("a"); self.assertTrue(a["ok"]); test = self
        class Moving(CI.FakeConsole):   # the console changes between the clean-up's decision and the removal
            def __init__(self, *x, change=None, **k): super().__init__(*x, **k); self.calls = 0; self.change = change
            def menu_refs(self, names):
                self.calls += 1
                if self.calls == 3: self.change(self.root)   # 1: the review, 2: the clean-up's decision, 3: just before the copy goes
                return super().menu_refs(names)
        for name, change, words in (("named-meanwhile", lambda root: test.entry(root, test.OTHER, a["copy"]), CI.NAMED_YES),
                                    ("changed-meanwhile", lambda root: wr(os.path.join(root, "var/lib/ccs/pkg", a["copy"], "session.json"), b"changed"), "it changed since it was checked")):
            root = self.fork(name); r = self.install("b", root=root, earlier=0, console=Moving(root, change=change))
            self.assertTrue(r["ok"], (name, r)); self.assertEqual(r["result"], "installed", name); self.assertTrue(r["record_closed"], f"{name}: a refusal is not a failure")
            self.assertEqual(self.earlier(r)["earlier"]["remove"], [a["copy"]], f"{name}: the decision was to remove it")
            t = next(x for x in r["tidy"] if x.get("copy") == a["copy"]); self.assertTrue(t["refused"], name); self.assertFalse(t["removed"], name); self.assertEqual(t["why"], words, name)
            self.assertTrue(os.path.isfile(os.path.join(root, "var/lib/ccs/pkg", a["copy"], "bin/ccs-player-armv7")), f"{name}: nothing of it removed")

    def stop_case(self, acted: bool):
        a = self.install("a"); b = self.install("b"); self.assertTrue(a["ok"] and b["ok"]); games = self.games_copy(self.root)
        target = f"{CI.PKG_DIR}/{b['copy']}/bin/ccs-player-armv7"
        class Failing(CI.FakeConsole):   # the removal of the first file of the clean-up is not confirmed: lost before it acts, or after
            def __init__(self, *x, **k): super().__init__(*x, **k); self.failed = False; self.after = []
            def _change(self, what, act):
                if self.failed: self.after.append(what)
                return super()._change(what, act)
            def remove(self, path, h):
                if path == target and not self.failed:
                    if acted: super().remove(path, h)   # the failing call's own change, before the failure is reported
                    self.failed = True
                    raise ConnectionError("the console stopped answering")
                return super().remove(path, h)
        c = Failing(self.root); r = self.install("c", earlier=0, console=c); j = os.path.join(self.jdir, f"j{self.n}.jsonl")
        self.assertTrue(c.failed); self.assertEqual(c.after, [], "no write after the failed removal")
        self.assertFalse(r["ok"], r); self.assertEqual(r["result"], "cleanup-stopped"); self.assertTrue(r["verified"]); self.assertFalse(r["record_closed"])
        self.assertEqual(self.pointer(), r["copy"], "the new HOME, verified, stays in use")
        self.assertEqual(r["cleanup"]["uncertain"], [target]); self.assertIn("stopped", r["why"]); self.assertIn("No further writes", r["next"])
        self.assertTrue(CI.read_records(self.con())["attempts"], "the attempt's record stays open on the console")
        self.assertTrue(os.path.isdir(os.path.join(self.root, "var/lib/ccs/pkg", a["copy"])), "the next copy in the clean-up is not touched")
        self.assertTrue(os.path.isfile(os.path.join(self.root, "var/lib/ccs/games", games, "roms/piece.nes")), "the games copy queued after it is not touched")
        self.assertTrue(os.path.isfile(os.path.join(self.root, "var/lib/ccs/install", f"games-{games}.json")))
        t = next(x for x in r["tidy"] if x.get("copy") == b["copy"]); self.assertTrue(t["stopped"]); self.assertEqual(t["uncertain"], [target])
        ops = journal_ops(j); self.assertIn("cleanup-stopped", ops); self.assertNotIn("finish", ops); self.assertEqual(ops[-1], "end")
        self.assertEqual(os.path.exists(os.path.join(self.root, *target.strip("/").split("/"))), not acted)
        return r, j

    def test_74_a_removal_that_fails_before_it_acts_stops_every_later_write(self):
        r, j = self.stop_case(acted=False)
        before = sorted(f["path"] for f in CI.build_plan(os.path.join(self.t, "pkg-b"))["files"] if f["path"] < "bin/ccs-player-armv7")
        self.assertEqual(r["cleanup"]["partial"]["removed_files"], len(before), "the files that sort before it were removed, and only those")

    def test_75_a_removal_that_fails_after_it_may_have_acted_is_reported_as_not_known(self):
        r, j = self.stop_case(acted=True); self.assertIn("Whether this changed is not known", r["why"])

    def test_76_the_attempt_left_open_is_finished_by_its_own_recovery(self):
        r, j = self.stop_case(acted=False)
        again = self.install("d"); self.assertEqual(again["result"], "refused"); self.assertIn("did not finish", again["why"])
        pkg = os.path.join(self.t, "pkg-c"); rr = CI.Installer(self.con(), CI.build_plan(pkg, earlier=0), pkg, j).resume()
        self.assertTrue(rr["ok"], rr); self.assertEqual(rr["result"], "installed"); self.assertEqual(CI.read_records(self.con())["attempts"], {})

    def test_77_an_earlier_games_copy_another_entry_names_is_kept(self):
        a = self.install("a"); self.assertTrue(a["ok"]); g1 = self.games_copy(self.root); g2 = self.games_copy(self.root, "eeeeeeeeeeeeeeee.ffffffff")
        self.entry(self.root, self.OTHER, g1, kind="games")
        r = self.install("b"); self.assertTrue(r["ok"], r)
        t1 = next(x for x in r["tidy"] if x.get("copy") == g1); self.assertTrue(t1["refused"]); self.assertEqual(t1["why"], CI.NAMED_YES)
        self.assertTrue(os.path.isfile(os.path.join(self.root, "var/lib/ccs/games", g1, "roms/piece.nes")))
        self.assertFalse(os.path.exists(os.path.join(self.root, "var/lib/ccs/games", g2)), "a games copy nothing names goes")

    def test_79_a_read_that_fails_during_the_clean_up_stops_it_too(self):
        a = self.install("a"); self.assertTrue(a["ok"])
        class Lost(CI.FakeConsole):   # the connection is lost while the clean-up lists the menu entries (after the installation was verified)
            def __init__(self, *x, **k): super().__init__(*x, **k); self.calls = 0; self.lost = False; self.after = []
            def menu_refs(self, names):
                self.calls += 1
                if self.calls == 2: self.lost = True; raise ConnectionError("the console stopped answering")
                return super().menu_refs(names)
            def _change(self, what, act):
                if self.lost: self.after.append(what)
                return super()._change(what, act)
        c = Lost(self.root); r = self.install("b", earlier=0, console=c)
        self.assertTrue(c.lost); self.assertEqual(c.after, [], "no write after the lost read")
        self.assertFalse(r["ok"]); self.assertEqual(r["result"], "cleanup-stopped"); self.assertTrue(r["verified"]); self.assertFalse(r["record_closed"])
        self.assertIn("reading the console during the clean-up", r["why"]); self.assertEqual(r["cleanup"]["uncertain"], [], "a read changes nothing")
        self.assertTrue(os.path.isdir(os.path.join(self.root, "var/lib/ccs/pkg", a["copy"])), "the earlier copy is untouched")
        self.assertEqual(self.pointer(), r["copy"])

    def test_80_a_folder_link_that_may_hide_entries_keeps_the_earlier_copy_with_the_default_setting(self):
        a = self.install("a"); b = self.install("b"); self.assertTrue(a["ok"] and b["ok"])
        G = "/var/lib/hakchi/games/nes-usa"
        def case(name, setup, kept):
            root = self.fork(name); c = CI.FakeConsole(root); setup(root, c); r = self.install("c", root=root)
            self.assertTrue(r["ok"], (name, r)); self.assertEqual(r["result"], "installed", name); t = self.earlier(r)
            self.assertEqual(t["earlier"]["keep"], 1, name)
            if kept:
                self.assertEqual(t["earlier"]["remove"], [], name); self.assertEqual(t["earlier"]["why"][a["copy"]], CI.NAMED_UNKNOWN, name)
                self.assertIn("folder link", t["named_why"], name); self.assertTrue(os.path.isdir(os.path.join(root, "var/lib/ccs/pkg", a["copy"])), name)
            else:
                self.assertEqual(t["earlier"]["remove"], [a["copy"]], name); self.assertFalse(os.path.exists(os.path.join(root, "var/lib/ccs/pkg", a["copy"])), name)
            return r
        def hidden(root, c):   # an entry naming the oldest copy, in a folder outside hakchi's folders that a link in the menu leads to
            self.entry(root, "/var/lib/elsewhere/CLV-L-HIDDEN.desktop", a["copy"]); c.link(G + "/000/CLV-L-HIDDEN", "/var/lib/elsewhere")
        case("hidden-behind-a-folder-link", hidden, kept=True)
        def dangling(root, c): os.makedirs(os.path.join(root, *(G + "/000/CLV-L-X").strip("/").split("/"))); c.link(G + "/000/CLV-L-X/autoplay", G + "/.storage/CLV-L-X/autoplay")
        case("a-link-that-leads-nowhere", dangling, kept=True)
        def ordinary(root, c):   # Hakchi2 CE's own links: a game's media folder in its .storage, an original game's in the console's system image
            for d in (G + "/.storage/CLV-L-S/autoplay", "/var/squashfs/usr/share/games/nes/kachikachi/CLV-P-NAAAE/autoplay", G + "/000/CLV-L-S", G + "/000/CLV-P-NAAAE"):
                os.makedirs(os.path.join(root, *d.strip("/").split("/")))
            c.link(G + "/000/CLV-L-S/autoplay", G + "/.storage/CLV-L-S/autoplay"); c.link(G + "/000/CLV-P-NAAAE/autoplay", "/var/squashfs/usr/share/games/nes/kachikachi/CLV-P-NAAAE/autoplay")
        case("hakchi-s-own-links", ordinary, kept=False)
        def outside(root, c): c.link("/var/lib/hakchi/rootfs/usr/game/save", "/var/lib")   # hakchi's own: not where menus list games
        case("a-link-outside-the-menus-folders", outside, kept=False)
        def overlay(root, c): os.makedirs(os.path.join(root, "var/lib/elsewhere"), exist_ok=True); c.link("/var/lib/hakchi/rootfs/usr/share/games/nes-linked", "/var/lib/elsewhere")
        case("a-link-in-the-overlay-games-folder", overlay, kept=True)

    def test_78_the_review_leaves_out_only_this_collections_own_unchanged_entries(self):
        a = self.install("a"); self.assertTrue(a["ok"]); c = self.con(); name = "pkg/" + a["copy"]
        own_path = "/var/lib/hakchi/games/nes-usa/000/CLV-L-CCS/CLV-L-CCS.desktop"; self.entry(self.root, own_path, a["copy"])
        own_sha = sha(rd(os.path.join(self.root, *own_path.strip("/").split("/"))))
        wr(os.path.join(self.root, *self.OWN.split("/")), f"schema=ccs-ownership/1\nmethod=published\npackage=none\nfile={own_sha} 0644 {own_path}\n".encode())
        self.assertEqual(CI.menu_names(c, [name], rewritten=True)["named"], {name: "no"}, "its own entry, as it wrote it: the installation rewrites it")
        self.assertEqual(CI.menu_names(c, [name])["named"], {name: "yes"}, "after the installation every entry counts")
        self.entry(self.root, self.OTHER, a["copy"])
        self.assertEqual(CI.menu_names(c, [name], rewritten=True)["named"], {name: "yes"}, "another program's entry counts in the review")
        os.remove(os.path.join(self.root, *self.OTHER.strip("/").split("/")))
        q = os.path.join(self.root, *own_path.strip("/").split("/")); wr(q, rd(q) + b"# changed\n")
        self.assertEqual(CI.menu_names(c, [name], rewritten=True)["named"], {name: "yes"}, "its own entry changed since: it counts")

def game_rom(seed: int, flags6: int = 0) -> bytes:   # synthetic: an iNES header in front of made-up bytes, not a game
    import random
    return b"NES\x1a" + bytes([2, 1, flags6, 0]) + bytes(8) + random.Random(seed).randbytes(2 * 16384 + 8192)
def games_package(d: str, tag: str, games: list) -> str:
    """a package whose session.json and home/games.json list these games: ("file", id, title, rom bytes) or ("builtin", id, title, code)"""
    extra, sess, meta = {}, [], []
    for kind, gid, title, x in games:
        if kind == "builtin":
            sess.append({"id": gid, "title": title, "version_label": "", "rom": "", "header_hex": "", "content_sha256": "", "unavailable": ""})
            meta.append({"id": gid, "title": title, "home_kind": "factory", "builtin_code": x})
        else:
            cs = sha(x[16:]); extra[f"roms/{cs}.nes"] = x
            sess.append({"id": gid, "title": title, "version_label": "", "rom": f"/tmp/ccs/pkg/roms/{cs}.nes", "header_hex": x[:16].hex(), "content_sha256": cs, "unavailable": ""})
            meta.append({"id": gid, "title": title})
    extra["session.json"] = json.dumps({"schema": "ccs-play-session/1", "tag": tag, "games": sess}).encode()
    extra["home/games.json"] = json.dumps({"games": meta}).encode()
    return make_package(d, tag, extra=extra)

class GameReview(Base):
    """the review's games (game_changes in the preflight): what the console has from this program now and what the plan sends, game by game,
    with each game file's exact bytes and SHA-256; a rebuilt game that Replace with Rebuilt File records is shown as replaced; then the install
    reads every file back"""
    def test_50_added_replaced_removed_unchanged_and_read_back(self):
        r1, r2, r3, r7 = game_rom(1), game_rom(2), game_rom(3), game_rom(7)
        pid = lambda b: "p_" + sha(b[16:])[:16]
        a = games_package(os.path.join(self.t, "ga"), "ga", [("file", pid(r1), "One", r1), ("file", pid(r2), "Two", r2), ("file", pid(r3), "Three", r3),
                                                            ("file", pid(r7), "Seven", r7), ("builtin", "b1", "Built-in One", "CLV-H-AAAAA")])
        pa = CI.build_plan(a)
        self.assertEqual([g["kind"] for g in pa["game_list"]], ["file"] * 4 + ["builtin"])
        self.assertEqual(pa["game_list"][0]["rom"], {"path": f"roms/{sha(r1[16:])}.nes", "bytes": len(r1), "sha256": sha(r1)}, "the exact file sent")
        first = CI.Installer(self.con(), pa, a, self.jnew()).preflight()["game_changes"]
        self.assertEqual((first["source"], first["count"]["added"]), ("none", 5), "a console with nothing from this program: every game is added")
        self.assertEqual(self.inst(plan=pa, pkg=a).run()["result"], "installed")
        r2h = r2[:6] + bytes([0x01]) + r2[7:]   # the same game with another header (vertical mirroring)
        r4 = game_rom(4); r5 = game_rom(5)       # r4: Three rebuilt (other program bytes, the same length)
        self.assertEqual(len(r4), len(r3))
        b = games_package(os.path.join(self.t, "gb"), "gb", [("file", pid(r1), "One", r1), ("file", pid(r2h), "Two", r2h), ("file", pid(r4), "Three", r4),
                                                            ("file", pid(r5), "Five", r5), ("builtin", "b1", "Built-in One", "CLV-H-AAAAA")])
        pb = CI.build_plan(b, lineage={pid(r4): [pid(r3)], "not-in-plan": ["x"]})
        self.assertEqual(pb["lineage"], {pid(r4): [pid(r3)]}, "only this plan's games")
        g = CI.Installer(self.con(), pb, b, self.jnew()).preflight()["game_changes"]
        st = {r["title"]: (r["state"], r.get("change")) for r in g["rows"]}
        self.assertEqual(g["source"], "home-copy")
        self.assertEqual(st, {"One": ("unchanged", None), "Two": ("replaced", "header"), "Three": ("replaced", "game"), "Five": ("added", None), "Seven": ("removed", None), "Built-in One": ("unchanged", None)})
        three = next(r for r in g["rows"] if r["title"] == "Three")
        self.assertEqual((three["from"]["rom_sha256"], three["to"]["rom_sha256"], three["to"]["rom_bytes"]), (sha(r3), sha(r4), len(r4)), "both files by their bytes")
        two = next(r for r in g["rows"] if r["title"] == "Two")
        self.assertEqual((two["from"]["rom_sha256"], two["to"]["rom_sha256"]), (sha(r2), sha(r2h)))
        self.assertEqual(g["count"], {"added": 1, "replaced": 2, "removed": 1, "unchanged": 2, "not compared": 0, "not sent": 0}); self.assertEqual(g["builtin_shown"], 1)
        nolin = CI.Installer(self.con(), CI.build_plan(b), b, self.jnew()).preflight()["game_changes"]
        self.assertEqual(sorted(r["state"] for r in nolin["rows"] if r["title"] == "Three"), ["added", "removed"], "without the app's record a rebuilt game is a new one, and the old one goes")
        res = self.inst(plan=pb, pkg=b).run(); self.assertEqual((res["result"], res["verified"]), ("installed", True))
        c = self.con(); v = CI.verify_installed(c, pb); self.assertTrue(v["verified"], v)
        cp = f"{CI.PKG_DIR}/{v['copy']}"
        self.assertEqual(c.sha256(f"{cp}/roms/{sha(r4[16:])}.nes"), sha(r4)); self.assertEqual(c.sha256(f"{cp}/roms/{sha(r2h[16:])}.nes"), sha(r2h), "the header change itself was delivered")
        again = CI.Installer(self.con(), pb, b, self.jnew()).preflight()
        self.assertTrue(again["already"]); self.assertEqual(again["game_changes"]["count"]["unchanged"], 5, "afterwards every game is as sent")

THEMES = ["adventure-map", "arcade-grid", "box-art-showcase", "featured-shelf"]
def theme_package(d: str, theme: str, epoch: int | None, games: bytes = b'{"games":["g1"]}') -> str:
    """a stand-in package whose HOME carries a theme request as the native HOME package writes it (package.py): pack.json, config.json and
    the HOME manifest name the theme, its one-time apply number (None: keep the console's own theme) and fingerprints over them"""
    fp = sha(f"{theme}/{epoch}".encode())
    pk = json.dumps({"schema": "ccs-native-home-pack/2", "stage": [1280, 720], "theme_default": theme, "theme_apply": epoch, "themes": {t: {"name": t} for t in THEMES}, "games": "games.json", "map_folders": [{"path": [[0, 1], [2, 3]]}]}).encode()
    cf = json.dumps({"schema": "ccs-home-config/1", "mode": "deployment", "theme": theme, "theme_apply": epoch is not None, "theme_apply_epoch": epoch, "games": ["g1"], "fingerprint": fp}).encode()
    mf = json.dumps({"configuration": {"fingerprint": fp, "content_fingerprint": sha(theme.encode()), "theme_default": theme, "theme_apply": epoch, "themes_installed": THEMES},
                     "files": [{"path": n, "size": len(b), "sha256": sha(b)} for n, b in (("config.json", cf), ("games.json", games), ("pack.json", pk))], "sizes": {"total": len(cf) + len(games) + len(pk)}}).encode()
    return make_package(d, "t", extra={"home/pack.json": pk, "home/config.json": cf, "home/manifest.json": mf, "home/games.json": games})

class KeepTheme(Base):
    """Verify of a plan that keeps the console's own theme: the copy from an earlier installation that chose a theme differs from it only in
    that request, so it is as planned while the console keeps a valid theme of its own; a plan that names a theme is compared exactly"""
    def prefs(self, theme, epoch):
        p = os.path.join(self.root, *CI.HOME_PREFS.lstrip("/").split("/"))
        if theme is None:
            if os.path.exists(p): os.remove(p)
            return
        os.makedirs(os.path.dirname(p), exist_ok=True); wr(p, json.dumps({"schema": "ccs-home-prefs/1", "theme": theme, "applied_epoch": epoch}) + "\n")
    def test_60_keep_current_theme_accepts_the_consoles_saved_theme(self):
        a = theme_package(os.path.join(self.t, "ta"), "adventure-map", 7); pa = CI.build_plan(a)
        b = theme_package(os.path.join(self.t, "tb"), "featured-shelf", None); pb = CI.build_plan(b)
        self.assertEqual((pa["home_theme"]["keep"], pb["home_theme"]["keep"]), (False, True))
        self.assertEqual(sorted(pb["home_theme"]["free"]), sorted(CI.THEME_PATHS)); self.assertEqual(pb["home_theme"]["themes"], THEMES)
        self.assertNotEqual(pa["manifest_sha256"], pb["manifest_sha256"])
        r = self.inst(plan=pa, pkg=a).run(); self.assertEqual((r["result"], r["verified"]), ("installed", True), r)
        v = lambda p: CI.verify_installed(self.con(), p)
        self.prefs(None, 0); self.assertIs(v(pb)["verified"], False, "no saved theme of the console's own: not shown as kept")
        self.prefs("adventure-map", 0); self.assertIs(v(pb)["verified"], False, "the copy's own request is not applied yet: that theme opens first")
        self.prefs("not-a-theme", 7); self.assertIs(v(pb)["verified"], False, "a saved theme the package does not carry")
        self.prefs("arcade-grid", 7); k = v(pb)
        self.assertEqual((k["verified"], k["theme_kept"], k["mismatches"]), (True, "arcade-grid", []), k)
        self.assertEqual((v(pa)["verified"], v(pa)["theme_kept"]), (True, None), "the installed plan itself: exact, as before")
        c = theme_package(os.path.join(self.t, "tc"), "box-art-showcase", 9); self.assertIs(v(CI.build_plan(c))["verified"], False, "a plan that names a theme is compared exactly")
        e = theme_package(os.path.join(self.t, "te"), "featured-shelf", None, games=b'{"games":["g1","g2"]}')
        self.assertIs(v(CI.build_plan(e))["verified"], False, "any other difference stays visible")
        f = os.path.join(self.root, *CI.PKG_DIR.lstrip("/").split("/"), k["copy"], "home", "config.json"); keep = rd(f)
        j = json.loads(keep); j["games"] = ["g9"]; wr(f, json.dumps(j))
        self.assertIs(v(pb)["verified"], False, "a theme-carrying file changed beyond its theme request"); wr(f, keep)
        self.assertTrue(v(pb)["verified"])
        r = self.inst(plan=pb, pkg=b).run(); self.assertEqual((r["result"], r["verified"]), ("installed", True), r)
        self.assertEqual((v(pb)["verified"], v(pb)["theme_kept"]), (True, None), "once installed, the keep plan is the console's own copy")

class AsdHelpers:
    """the stand-in's Auto-Shutdown setting, this program's note and the menu's own save, read and set as files"""
    F = "var/lib/clover/profiles/0/shutdown.txt"; R = "var/lib/ccs/auto-shutdown"; M = CI.MENU_SAVE.lstrip("/")
    def f(self, root=None): q = os.path.join(root or self.root, self.F); return rd(q) if os.path.isfile(q) else None
    def r(self, root=None): q = os.path.join(root or self.root, self.R); return rd(q) if os.path.isfile(q) else None
    def menu(self, root=None): s = self.con(root).menu_state(); s.pop("paused_token", None); return s   # the pause request's own token: its own tests read it
    def count(self, plan=None):   # on a copy of the stand-in, a whole install's changes up to the Auto-Shutdown step's last one (the attempt's record is closed after it), and that step's own
        c = self.con(self.fork(f"count-{self.n}")); self.n += 1; i = CI.Installer(c, plan or self.plan, self.pkg, self.jnew())
        a = i.preflight()["auto_shutdown"]; at, step = {}, i._auto_shutdown
        def counted(pf): at["start"] = c.nchanges; r = step(pf); at["end"] = c.nchanges; return r
        i._auto_shutdown = counted; self.assertTrue(i.run()["ok"])
        k = (a["value"] is not None) + bool(a["flag"]) + (a["record_want"] is not None); self.assertEqual(at["end"] - at["start"], k)
        return at["end"], k
    def save(self, root=None):   # the menu's own save and its check file as they are (None: no save)
        q = os.path.join(root or self.root, self.M); return (rd(q), rd(q + ".hash")) if os.path.isfile(q) else None
    def set_save(self, root, state):   # "set" (its Settings screen was opened before), "unset", "bad" (a check value that does not match) or "absent"
        q = os.path.join(root, self.M)
        for x in (q, q + ".hash"):
            if os.path.exists(x): os.remove(x)
        if state == "absent": return
        js = CI.menu_save_sample(state != "set"); os.makedirs(os.path.dirname(q), exist_ok=True); wr(q, js); wr(q + ".hash", b"0" * 16 if state == "bad" else CI.menu_save_crc(js).encode())
    def settings_opened(self, root=None):
        """a scripted MODEL, not the console: the NES Classic menu's first opening of its Settings screen as its own program reads (its
        compiled Lua read, never run): when its save's autoShutdown_initialized is not set (absent, false or null; 0 counts as set), the
        flag is set and Auto-Shutdown shows On, which the screen keeps (the one-hour time); otherwise the file's setting is shown as it is"""
        root = root or self.root; s = self.save(root); d = json.loads(s[0]) if s else {}
        if d.get(CI.MENU_SAVE_FLAG) is None or d.get(CI.MENU_SAVE_FLAG) is False:
            d[CI.MENU_SAVE_FLAG] = True; js = json.dumps(d, separators=(",", ":")).encode(); q = os.path.join(root, self.M)
            os.makedirs(os.path.dirname(q), exist_ok=True); wr(q, js); wr(q + ".hash", CI.menu_save_crc(js).encode()); wr(os.path.join(root, self.F), b"3600")

class AutoShutdown(AsdHelpers, Base):
    """the console's own Auto-Shutdown (default Off) and the protection of the work from its idle timer, on the stand-in: its menu, its idle
    timer (one tick per change while the menu runs with Auto-Shutdown on) and its setting file"""

    def test_90_the_first_setup_turns_it_off_and_the_consoles_own_later_choice_stays(self):
        pf = self.inst().preflight(); a = pf["auto_shutdown"]
        self.assertEqual((a["now"], a["want"], a["change"], a["value"], a["record"]), ("on", "off", "value", "0", None), a)
        self.assertIn("Turns Auto-Shutdown off", a["text"]); self.assertIn("Turns Auto-Shutdown off", pf["changes_text"])
        r = self.inst().run(); self.assertTrue(r["ok"], r); self.assertEqual(self.f(), b"0"); self.assertEqual(self.r(), b"off\n")
        self.assertEqual(r["menu"]["restarted"], True); self.assertEqual(self.menu(), {"manager": True, "menu": True, "paused_here": False, "paused_by": None})
        # the person turns it on again on the console: every later update keeps their setting (only the first setup proposes Off)
        wr(os.path.join(self.root, self.F), b"3600"); other = make_package(os.path.join(self.t, "pkg-b"), "b"); pb = CI.build_plan(other)
        a = CI.Installer(self.con(), pb, other, self.jnew()).preflight()["auto_shutdown"]; self.assertEqual((a["now"], a["want"], a["change"]), ("on", "on", None), a)
        r = CI.Installer(self.con(), pb, other, self.jnew()).run(); self.assertTrue(r["ok"], r); self.assertEqual(self.f(), b"3600"); self.assertEqual(self.r(), b"off\n", "the note is written once")
        self.assertIsNone(r["auto_shutdown"]["change"])
        # hakchi's network scripts or its download helper delete the file (the console is back at its own one-hour default): the choice of
        # Off made here is proposed again; the console's own Settings screen never deletes it
        os.remove(os.path.join(self.root, self.F)); self.off_again(pb, other)

    def off_again(self, pb, other):
        a = CI.Installer(self.con(), pb, other, self.jnew()).preflight()["auto_shutdown"]
        self.assertEqual((a["now"], a["want"], a["change"], a["value"], a["record"]), ("on", "off", "value", "0", "off"), a)
        self.assertIn("Turns Auto-Shutdown off", a["text"])
        r = CI.Installer(self.con(), pb, other, self.jnew()).run(); self.assertTrue(r["ok"], r); self.assertEqual((self.f(), self.r()), (b"0", b"off\n"))
        self.assertEqual(r["auto_shutdown"]["change"], "value")

    def test_91_an_explicit_choice_is_written_and_a_consoles_own_time_is_never_replaced_by_a_made_up_one(self):
        wr(os.path.join(self.root, self.F), b"1800"); on = CI.build_plan(self.pkg, auto_shutdown="on")
        a = CI.Installer(self.con(), on, self.pkg, self.jnew()).preflight()["auto_shutdown"]
        self.assertEqual((a["want"], a["change"], a["value"], a["record_want"]), ("on", "record", None, "on"), a); self.assertIn("30 minutes", a["text"])
        r = CI.Installer(self.con(), on, self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r); self.assertEqual(self.f(), b"1800", "kept On with the console's own time"); self.assertEqual(self.r(), b"on\n")
        root = self.fork("off-then-on"); wr(os.path.join(root, self.F), b"0"); os.remove(os.path.join(root, self.R))
        r = CI.Installer(self.con(root), on, self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r); self.assertEqual(self.f(root), b"3600", "On from Off is the console's own hour"); self.assertEqual(self.r(root), b"on\n")
        r = CI.Installer(self.con(), CI.build_plan(self.pkg, auto_shutdown="off"), self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r); self.assertEqual(self.f(), b"0"); self.assertEqual(self.r(), b"off\n")
        with self.assertRaises(CI.Refused): CI.build_plan(self.pkg, auto_shutdown="sometimes")

    def test_92_a_super_nes_classic_has_no_setting_and_nothing_is_made_up_for_it(self):
        root = os.path.join(self.t, "snes"); CI.make_stand_in(root, "snes-ready"); before = tree(root)
        a = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).preflight()["auto_shutdown"]
        self.assertEqual((a["setting"], a["now"], a["change"]), (False, "none", None), a); self.assertIn("has no Auto-Shutdown", a["now_text"])
        r = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r)
        self.assertIsNone(self.f(root)); self.assertIsNone(self.r(root)); self.assertNotIn(self.F, changes(before, tree(root)))
        root2 = os.path.join(self.t, "snes2"); CI.make_stand_in(root2, "snes-ready"); before = tree(root2)
        r = CI.Installer(self.con(root2), CI.build_plan(self.pkg, auto_shutdown="off"), self.pkg, self.jnew()).run()
        self.assertEqual(r["result"], "refused", r); self.assertIn("no Auto-Shutdown setting to change", r["why"]); self.assertEqual(changes(before, tree(root2)), [])

    def test_93_a_setting_that_cannot_be_read_is_left_as_it_is_and_never_changed_on_request(self):
        for name, setup in (("text", lambda root: wr(os.path.join(root, self.F), b"soon")), ("large", lambda root: wr(os.path.join(root, self.F), b"1" * 40)),
                            ("link", lambda root: (os.remove(os.path.join(root, self.F)), CI.FakeConsole(root).link(CI.AUTO_SHUTDOWN_FILE, "/var/saves/x"))),
                            ("note", lambda root: wr(os.path.join(root, self.R), b"maybe\n"))):
            with self.subTest(name):
                root = self.fork("u-" + name); setup(root); before = tree(root)
                a = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).preflight()["auto_shutdown"]
                if name == "note": self.assertEqual(a["record"], "unknown")
                else: self.assertEqual((a["now"], a["change"]), ("unknown", None), a)
                r = CI.Installer(self.con(root), CI.build_plan(self.pkg, auto_shutdown="off"), self.pkg, self.jnew()).run()
                self.assertEqual(r["result"], "refused", r); self.assertIn("could not be read", r["why"]); self.assertEqual(changes(before, tree(root)), [])
                if name != "note":
                    r = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r)
                    self.assertNotIn(self.F, changes(before, tree(root)), "left as it is"); self.assertIsNone(self.r(root))

    def test_94_another_console_answering_before_the_setting_gets_no_change(self):
        n, k = self.count(); root = self.fork("swap"); r = CI.Installer(self.con(root, swap_after=n - k), self.plan, self.pkg, self.jnew()).run()
        self.assertEqual(self.f(root), b"3600", "the setting is never written on a console that was not reviewed"); self.assertIsNone(self.r(root))
        self.assertFalse((r.get("auto_shutdown") or {}).get("ok", False), r)

    def test_95_an_interrupted_setting_write_is_reported_from_what_the_console_reads(self):
        n, k = self.count(); self.assertEqual(k, 2, "the setting, then the note")
        root = self.fork("lost-before"); r = CI.Installer(self.con(root, before=n - k + 1), self.plan, self.pkg, self.jnew()).run()
        self.assertEqual(r["result"], "installed", r); self.assertFalse(r["auto_shutdown"]["ok"]); self.assertIn("could not be set", r["auto_shutdown"]["text"])
        self.assertIn(r["auto_shutdown"]["text"], r["warnings"]); self.assertIn("To set Auto-Shutdown, open Install on Console again", r["auto_shutdown_next"]); self.assertEqual(self.f(root), b"3600")
        self.assertEqual(self.menu(root)["menu"], True, "the menu is started again: everything else finished")
        r2 = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r2["ok"], r2); self.assertEqual(self.f(root), b"0", "installing again sets it")
        # the setting written and the note lost: said as partly set (never as not set), and the next installation writes only the note
        root = self.fork("lost-note"); r = CI.Installer(self.con(root, before=n), self.plan, self.pkg, self.jnew()).run()
        self.assertEqual(r["result"], "installed", r); self.assertFalse(r["auto_shutdown"]["ok"]); self.assertIn("not all of the choice could be saved", r["auto_shutdown"]["text"])
        self.assertEqual((self.f(root), self.r(root), r["auto_shutdown"]["parts"]), (b"0", None, {"setting": True, "record": False, "flag": True}))
        a = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).preflight()["auto_shutdown"]
        self.assertEqual((a["want"], a["change"], a["value"], a["record_want"]), ("off", "record", None, "off"), a)
        r2 = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r2["ok"], r2); self.assertEqual((self.f(root), self.r(root)), (b"0", b"off\n"))
        root = self.fork("lost-after"); r = CI.Installer(self.con(root, after=n), self.plan, self.pkg, self.jnew()).run()
        self.assertTrue(r["auto_shutdown"]["ok"], r); self.assertEqual(self.f(root), b"0"); self.assertEqual(self.r(root), b"off\n")
        root = self.fork("flipped"); r = CI.Installer(self.con(root, corrupt=n), self.plan, self.pkg, self.jnew()).run()
        self.assertFalse(r["auto_shutdown"]["ok"], r); self.assertIn("did not read back", r["auto_shutdown"]["text"])
        root = self.fork("changed"); i = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()); pf = i.preflight(); wr(os.path.join(root, self.F), b"1200")
        r = i._auto_shutdown(pf); self.assertFalse(r["ok"]); self.assertIn("changed on the console after the review", r["text"]); self.assertEqual(self.f(root), b"1200")

    def test_96_the_idle_timer_cannot_switch_the_console_off_in_the_middle_of_a_protected_install(self):
        root = self.fork("idle-raw"); c = self.con(root, idle_off_after=2)   # unprotected: the stand-in's own timer ends the second change
        c.put("/var/lib/ccs/idle-a", b"x")
        with self.assertRaises(ConnectionError) as e: c.put("/var/lib/ccs/idle-b", b"x")
        self.assertIn("switched itself off", str(e.exception))
        root = self.fork("idle-protected"); c = self.con(root, idle_off_after=2); r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run()
        self.assertTrue(r["ok"], r); self.assertGreater(c.nchanges, 2); self.assertEqual(c.menu_log, ["pause", "resume"])
        root = self.fork("idle-kept-on"); c = self.con(root, idle_off_after=2)   # the person keeps On: still protected, and still On afterwards
        r = CI.Installer(c, CI.build_plan(self.pkg, auto_shutdown="on"), self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r)
        self.assertEqual(self.f(root), b"3600"); self.assertEqual(self.r(root), b"on\n"); self.assertEqual(c.menu_log, ["pause", "resume"])

    def test_97_without_protection_nothing_is_written(self):
        for name, faults, info, words in (("stuck", {"menu_stuck": True}, None, "did not pause"), ("game", {}, "game", "A game is open on the console. Close it")):
            with self.subTest(name):
                root = self.fork("q-" + name)
                if info: wr(os.path.join(root, "console.json"), json.dumps(json.loads(rd(os.path.join(root, "console.json"))) | {"menu": info}))
                before = tree(root); c = self.con(root, **faults); r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run()
                self.assertEqual(r["result"], "refused", r); self.assertIn(words, r["why"]); self.assertEqual(c.nchanges, 0); self.assertEqual(changes(before, tree(root)), [])
                self.assertFalse(self.menu(root)["paused_here"], "a menu this program began to pause is started again, a game is never ended")
                if name == "game":   # the same kind of program found in several checks in a row; Try Again may go on (nothing was written)
                    q = r.get("quiet") or {}
                    self.assertTrue(r.get("retry") is True and q.get("state") == "program" and q.get("kind") == "game" and q.get("count") == CI.MENU_SCREEN_CHECKS, r)
        for name, info, words in (("ccs-home", {"menu": "home"}, "CCS Home is open on the console."), ("chooser", {"menu": "chooser"}, "The CCS Nucleus chooser is open on the console.")):
            with self.subTest(name):   # each kind said as what it is; nothing written, nothing ended
                root = self.fork("q-" + name); wr(os.path.join(root, "console.json"), json.dumps(json.loads(rd(os.path.join(root, "console.json"))) | info))
                before = tree(root); c = self.con(root); r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run()
                self.assertEqual(r["result"], "refused", r); self.assertIn(words, r["why"]); self.assertTrue(r.get("retry"), r); self.assertEqual(changes(before, tree(root)), [])
        # a menu still starting (the menu manager running, nothing on the screen yet) is waited for, then paused: the change goes on
        root = self.fork("q-starting"); wr(os.path.join(root, "console.json"), json.dumps(json.loads(rd(os.path.join(root, "console.json"))) | {"menu": "starting", "menu_ready_after": 3}))
        seen = []; c = self.con(root)
        r = CI.menu_quiet(c, "studio-test", progress=lambda stage, **k: seen.append((stage, k.get("state"))))
        self.assertTrue(r.get("paused"), r); self.assertEqual(seen, [("menu-wait", "not-ready")] * 2, "each check that waited is said, as a menu still starting")
        self.assertTrue(CI.menu_restart(c, True, "studio-test").get("restarted"), "and started again by the same owner")
        # a program that only passes through (it ends after two checks) is not a refusal: the menu comes back and is paused
        root = self.fork("q-passing"); wr(os.path.join(root, "console.json"), json.dumps(json.loads(rd(os.path.join(root, "console.json"))) | {"menu": "chooser", "screen_ends": 2}))
        c = self.con(root); r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r)
        # a menu that never appears: refused after the bounded wait, said as not ready, Try Again offered; nothing written
        root = self.fork("q-never"); wr(os.path.join(root, "console.json"), json.dumps(json.loads(rd(os.path.join(root, "console.json"))) | {"menu": "starting"}))
        keep = CI.MENU_READY_WAIT; CI.MENU_READY_WAIT = 2.5
        try: before = tree(root); c = self.con(root); r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run()
        finally: CI.MENU_READY_WAIT = keep
        self.assertEqual(r["result"], "refused", r); self.assertIn("The console's menu isn't ready.", r["why"]); self.assertTrue(r.get("retry"), r)
        self.assertEqual((r.get("quiet") or {}).get("state"), "not-ready", r); self.assertEqual(c.nchanges, 0); self.assertEqual(changes(before, tree(root)), [])
        root = self.fork("q-home"); wr(os.path.join(root, "console.json"), json.dumps(json.loads(rd(os.path.join(root, "console.json"))) | {"menu": "none"}))
        c = self.con(root); r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run()   # CCS HOME opened at power-on: no menu, no timer, nothing to pause
        self.assertTrue(r["ok"], r); self.assertEqual(c.menu_log, [], "a menu that was not running is never started"); self.assertEqual(self.menu(root)["menu"], False)

    def test_97b_the_consoles_automatic_demo_is_ended_for_the_pause_and_never_taken_for_a_game(self):
        # the menu's automatic demo alone on the TV: ended for the pause by the demo pause (the console's Demo setting is left as it is), the change goes on
        for name, extra, stages in (("demo", {}, ["demo-end"]), ("demo-changed", {"demo_changes": 1}, ["demo-end", "menu-wait", "demo-end"])):
            with self.subTest(name):
                root = self.fork("q-" + name); wr(os.path.join(root, "console.json"), json.dumps(json.loads(rd(os.path.join(root, "console.json"))) | {"menu": "demo", **extra}))
                seen = []; c = self.con(root)
                r = CI.menu_quiet(c, "studio-test", progress=lambda stage, **k: seen.append(stage))
                self.assertTrue(r.get("paused") is True and r.get("demo_ended") is True, r)
                self.assertEqual(seen, stages, "the demo's end is said; a demo that changed between the look and the pause is looked at again from the start")
                self.assertEqual(c.menu_log, ["pause-demo"]); self.assertEqual(self.menu(root)["paused_here"], True)
                self.assertTrue(CI.menu_restart(c, True, "studio-test").get("restarted"), "the menu this pause stopped is started again by the same owner")
        root = self.fork("q-demo-install"); wr(os.path.join(root, "console.json"), json.dumps(json.loads(rd(os.path.join(root, "console.json"))) | {"menu": "demo"}))
        c = self.con(root); r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run()
        self.assertTrue(r["ok"], r); self.assertEqual(c.menu_log, ["pause-demo", "resume"], "the install goes on with the demo playing, and the menu comes back afterwards")
        self.assertEqual(self.menu(root), {"manager": True, "menu": True, "paused_here": False, "paused_by": None})
        # a Nintendo emulator whose launch could not be told apart: refused as that, never called a game someone started; nothing written or ended
        root = self.fork("q-unclear"); wr(os.path.join(root, "console.json"), json.dumps(json.loads(rd(os.path.join(root, "console.json"))) | {"menu": "unclear"}))
        before = tree(root); c = self.con(root); r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run()
        self.assertEqual(r["result"], "refused", r); self.assertIn("could not be confirmed as its automatic demo", r["why"]); self.assertNotIn("A game is open", r["why"])
        q = r.get("quiet") or {}
        self.assertTrue(r.get("retry") is True and q.get("kind") == "unclear" and q.get("count") == CI.MENU_SCREEN_CHECKS, r)
        self.assertEqual(c.nchanges, 0); self.assertEqual(changes(before, tree(root)), []); self.assertEqual(c.menu_log, [])
        with self.assertRaises(ValueError): self.con(root).menu_pause("studio-test", None, "0 1 " + "0" * 64)   # a demo identity outside its form: refused before anything

    def test_98_a_stopped_attempt_leaves_the_menu_paused_until_its_recovery_ends(self):
        j = self.jnew(); i = CI.Installer(self.con(after=7), self.plan, self.pkg, j); i.auto_rollback = False
        r = i.run(); self.assertEqual(r["result"], "stopped", r); self.assertEqual(r["menu"], "paused"); self.assertIn("stays paused", r["menu_text"])
        self.assertEqual(self.menu(), {"manager": False, "menu": False, "paused_here": True, "paused_by": "studio-" + i.attempt})
        r = CI.Installer(self.con(), self.plan, self.pkg, j).resume(); self.assertEqual(r["result"], "rolled-back", r); self.assertEqual(r["menu"]["restarted"], True)
        self.assertEqual(self.menu(), {"manager": True, "menu": True, "paused_here": False, "paused_by": None}); self.assertEqual(self.f(), b"3600", "a rolled-back install changes no setting")

    def test_99_uninstall_removes_the_note_and_keeps_the_consoles_setting(self):
        self.assertTrue(self.inst().run()["ok"]); p = CI.uninstall_plan(self.con()); self.assertTrue(any("note of your Auto-Shutdown choice" in x for x in p["remove"]), p["remove"])
        c = self.con(); r = CI.uninstall(c); self.assertTrue(r["ok"], r); self.assertIsNone(self.r()); self.assertEqual(self.f(), b"0", "the console's own setting stays as it is")
        self.assertEqual(r["menu"]["restarted"], True); self.assertEqual(c.menu_log, ["pause", "resume"])

    def test_9a_a_menu_that_does_not_start_again_is_said(self):
        r = self.inst(menu_no_start=True).run(); self.assertTrue(r["ok"], r); self.assertEqual(r["menu_text"], CI.T("studio.install.menu_not_restarted"))


class AutoShutdownReview(AsdHelpers, Base):
    """the Auto-Shutdown review bound through confirmation and the change, an explicit choice remembered when the console already has
    it, the menu's own first-Settings flag set with Off, and the console's menu this program paused always started again on the safe paths"""
    def test_a0_the_confirmed_review_is_compared_before_anything_is_written(self):
        pf = self.inst().preflight(); tok = pf["auto_shutdown"]["token"]; self.assertRegex(tok, r"^[0-9a-f]{64}$")
        self.assertEqual(self.inst().preflight()["auto_shutdown"]["token"], tok, "the same console state gives the same review")
        for name, change in (("setting", lambda root: wr(os.path.join(root, self.F), b"1200")), ("note", lambda root: wr(os.path.join(root, self.R), b"on\n")),
                             ("menu save", lambda root: self.set_save(root, "unset"))):
            with self.subTest(name):
                root = self.fork("rv-" + name.replace(" ", "-")); change(root); before = tree(root)
                self.assertNotEqual(CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).preflight()["auto_shutdown"]["token"], tok, "the review changes with it")
                r = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew(), reviewed=tok).run()
                self.assertEqual((r["result"], r["at"], r.get("review_again"), r["changed"]), ("refused", "auto-shutdown", True, False), r)
                self.assertIn("not what the review showed", r["why"]); self.assertEqual(changes(before, tree(root)), [], "nothing written, not even the games")
                self.assertEqual(self.menu(root)["paused_here"], False, "the menu was never paused")
        r = CI.Installer(self.con(), self.plan, self.pkg, self.jnew(), reviewed=tok).run(); self.assertTrue(r["ok"], r); self.assertEqual((self.f(), self.r()), (b"0", b"off\n"))

    def test_a0b_the_menu_saving_its_own_state_as_it_pauses_does_not_stop_the_reviewed_choice(self):
        # On (one hour) from its file, no note, an explicit Off; the menu rewrites its own save as it stops. With the flag already set
        # nothing of the save is needed; with it unset, the flag is set over the save as the menu left it (its own change kept)
        off = CI.build_plan(self.pkg, auto_shutdown="off")
        for state, flag in (("set", False), ("unset", True)):
            with self.subTest(state):
                root = self.fork("own-save-" + state); self.set_save(root, state); js0, _ = self.save(root); j = self.jnew()
                a = CI.Installer(self.con(root), off, self.pkg, self.jnew()).preflight()["auto_shutdown"]
                self.assertEqual((a["now"], a["seconds"], a["source"], a["record"], a["want"], a["value"], a["flag"]), ("on", 3600, "file", None, "off", "0", flag), a)
                r = CI.Installer(self.con(root, menu_saves_on_stop=True), off, self.pkg, j, reviewed=a["token"]).run()
                self.assertTrue(r["ok"], r); self.assertTrue(r["auto_shutdown"]["ok"], r["auto_shutdown"])
                js, h = self.save(root); d = json.loads(js); self.assertNotEqual(js, js0, "the menu did rewrite its save")
                self.assertEqual((self.f(root), self.r(root), d[CI.MENU_SAVE_FLAG], d["recently_count"], h), (b"0", b"off\n", True, 1, CI.menu_save_crc(js).encode()))
                self.assertNotIn("changed", [e.get("state") for e in CI.Installer.entries(j) if e.get("op") == "auto-shutdown"])
        # the save rewritten by the menu between the review and the confirmation is still the same review
        root = self.fork("own-save-review"); a = CI.Installer(self.con(root), off, self.pkg, self.jnew()).preflight()["auto_shutdown"]
        c = self.con(root, menu_saves_on_stop=True); c._menu_saves_on_stop()
        self.assertEqual(CI.Installer(self.con(root), off, self.pkg, self.jnew()).preflight()["auto_shutdown"]["token"], a["token"])

    def test_a0c_a_real_change_after_the_review_is_refused_before_any_write_and_named(self):
        off = CI.build_plan(self.pkg, auto_shutdown="off")
        F = lambda root: os.path.join(root, self.F)
        for name, save, change, parts in (("time", "set", lambda root: wr(F(root), b"1200"), ["seconds"]),
                                          ("off-on-console", "set", lambda root: wr(F(root), b"0"), ["now", "seconds", "change", "value"]),
                                          ("file-deleted", "set", lambda root: os.remove(F(root)), ["source"]),
                                          ("note", "set", lambda root: wr(os.path.join(root, self.R), b"on\n"), ["record"]),
                                          ("settings-opened", "unset", lambda root: self.settings_opened(root), ["flag", "menu_save"])):
            with self.subTest(name):
                root = self.fork("conflict-" + name); self.set_save(root, save); j = self.jnew()
                i = CI.Installer(self.con(root), off, self.pkg, j); pf = i.preflight(); change(root); before = tree(root)
                r = i._auto_shutdown(pf)
                self.assertFalse(r["ok"], r); self.assertEqual(r["changed"], parts); self.assertIn("changed on the console after the review", r["text"])
                self.assertEqual(changes(before, tree(root)), [], "nothing written")
                e = [x for x in CI.Installer.entries(j) if x.get("op") == "auto-shutdown"]
                self.assertEqual([(x["state"], x["changed"]) for x in e], [("changed", parts)])
                self.assertNotIn("json_sha256", json.dumps(e)); self.assertNotIn("b64", json.dumps(e))
                self.assertEqual((e[0]["review"]["seconds"], e[0]["review"]["source"]), (3600, "file"))

    def test_a1_a_real_console_is_never_changed_without_the_review_it_was_confirmed_with(self):
        c = self.con(); c.simulated = False; before = tree(self.root)   # the stand-in answering as a real console would: no review, no change
        r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run()
        self.assertEqual((r["result"], r["at"], r["changed"]), ("refused", "auto-shutdown", False), r); self.assertEqual(changes(before, tree(self.root)), [])

    def test_a2_an_explicit_choice_the_console_already_has_is_remembered_both_ways(self):
        self.assertTrue(self.inst().run()["ok"]); self.assertEqual((self.f(), self.r()), (b"0", b"off\n"))
        wr(os.path.join(self.root, self.F), b"3600")   # On set on the console's own Settings screen; the note still says Off
        on = CI.build_plan(self.pkg, auto_shutdown="on"); i = CI.Installer(self.con(), on, self.pkg, self.jnew())
        a = i.preflight()["auto_shutdown"]; self.assertEqual((a["want"], a["change"], a["value"], a["record_want"], a["flag"]), ("on", "record", None, "on", False), a)
        self.assertIn("Keeps Auto-Shutdown on", a["text"])
        c = i.c; r = i.run(); self.assertTrue(r["ok"], r); self.assertEqual((self.f(), self.r()), (b"3600", b"on\n"))
        self.assertNotIn(CI.AUTO_SHUTDOWN_FILE, c.writes, "the console's own setting is never written again when it already is as chosen")
        os.remove(os.path.join(self.root, self.F))   # hakchi's scripts delete the file: the remembered On is kept, never turned Off
        a = self.inst().preflight()["auto_shutdown"]; self.assertEqual((a["want"], a["change"]), ("on", None), a)
        # the reverse: Off chosen where the console is already Off and the note says On; only the note changes, and a deleted file is Off again
        wr(os.path.join(self.root, self.F), b"0"); off = CI.build_plan(self.pkg, auto_shutdown="off"); i = CI.Installer(self.con(), off, self.pkg, self.jnew())
        a = i.preflight()["auto_shutdown"]; self.assertEqual((a["want"], a["change"], a["value"], a["record_want"]), ("off", "record", None, "off"), a)
        c = i.c; r = i.run(); self.assertTrue(r["ok"], r); self.assertEqual((self.f(), self.r()), (b"0", b"off\n")); self.assertNotIn(CI.AUTO_SHUTDOWN_FILE, c.writes)
        os.remove(os.path.join(self.root, self.F)); a = self.inst().preflight()["auto_shutdown"]; self.assertEqual((a["want"], a["change"], a["value"]), ("off", "value", "0"), a)
        # the default never rewrites a note that is there: On set on the console after Off was noted is kept as it is
        wr(os.path.join(self.root, self.F), b"1800"); a = self.inst().preflight()["auto_shutdown"]; self.assertEqual((a["want"], a["change"]), ("on", None), a)

    def test_a3_a_partly_written_choice_is_said_and_finished_by_the_next_review(self):
        self.set_save(self.root, "unset"); n, k = self.count(); self.assertEqual(k, 3, "the setting, the menu's save, then the note")
        for name, fault, more, after, parts in (("menu", n - 1, {}, (b"0", None, "unset"), {"setting": True, "record": False, "flag": False}),
                                                ("menu-unknown", n - 1, {"request_begin_lost": 1}, (b"0", None, "unset"), {"setting": True, "record": False, "flag": False}),
                                                ("note", n, {}, (b"0", None, "set"), {"setting": True, "record": False, "flag": True})):
            with self.subTest(name):
                root = self.fork("part-" + name); j = self.jnew(); r = CI.Installer(self.con(root, before=fault, **more), self.plan, self.pkg, j).run()
                # a lost answer while the menu's save was being changed. The console establishes that the request has ended and cannot
                # write any more: the pair is as it was (nothing of it happened), nothing is left open. A console that cannot be asked:
                # the attempt stays open (its command's end is not known) until its recovery establishes that, reads the pair and closes it
                self.assertEqual(r["result"], "cleanup-stopped" if name == "menu-unknown" else "installed", r); self.assertFalse(r["auto_shutdown"]["ok"]); self.assertIn("not all of the choice could be saved", r["auto_shutdown"]["text"])
                self.assertEqual((self.f(root), self.r(root), CI.menu_save_state(*self.save(root))["state"]), after); self.assertEqual(r["auto_shutdown"]["parts"], parts)
                if name == "menu-unknown":
                    self.assertEqual((r["menu"], self.record_open(root)), ("paused", True), r)
                    r1 = CI.Installer(self.con(root), self.plan, self.pkg, j, device=r["device"]).resume(); self.assertEqual((r1["result"], r1["auto_shutdown"]["pair"]), ("installed", "before"), r1)
                else: self.assertEqual((r["menu"]["restarted"], self.record_open(root)), (True, False), r)
                a = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).preflight()["auto_shutdown"]
                self.assertEqual((a["want"], a["value"], a["record_want"], a["flag"]), ("off", None, "off", name != "note"), a)
                r2 = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r2["ok"], r2)
                self.assertEqual((self.f(root), self.r(root), CI.menu_save_state(*self.save(root))["state"]), (b"0", b"off\n", "set"))

    def test_a4_off_sets_the_menus_first_settings_flag_so_opening_settings_keeps_off(self):
        self.set_save(self.root, "unset"); js0, h0 = self.save()
        ctl = self.fork("model-control"); self.settings_opened(ctl)   # the model on an untouched console: its first opening shows On
        self.assertEqual(self.f(ctl), b"3600")
        a = self.inst().preflight()["auto_shutdown"]
        self.assertEqual((a["want"], a["change"], a["value"], a["flag"], a["lasting"]), ("off", "value", "0", True, True), a); self.assertNotIn("lasting_text", a)
        r = self.inst().run(); self.assertTrue(r["ok"], r); js, h = self.save()
        d0, d = json.loads(js0), json.loads(js)
        self.assertEqual((d[CI.MENU_SAVE_FLAG], {k: v for k, v in d.items() if k != CI.MENU_SAVE_FLAG}, list(d)[:-1]), (True, d0, list(d0)), "only the flag is added")
        self.assertEqual(js, js0[:-1] + b',"autoShutdown_initialized":true}'); self.assertEqual(h, CI.menu_save_crc(js).encode()); self.assertNotEqual(h, h0)
        self.assertEqual((self.f(), self.r()), (b"0", b"off\n"))
        self.settings_opened(); self.assertEqual(self.f(), b"0", "the model's first opening of Settings now shows the file's Off and keeps it")
        a = self.inst().preflight()["auto_shutdown"]; self.assertEqual(a["change"], None, a)
        # later intentional choices: On, then Off again; the menu's save is left as it is
        for want, val in (("on", b"3600"), ("off", b"0")):
            r = CI.Installer(self.con(), CI.build_plan(self.pkg, auto_shutdown=want), self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r)
            self.assertEqual((self.f(), self.r(), self.save()), (val, (want + "\n").encode(), (js, h)))
        # Off already and noted, the save unset again (replaced since): the flag alone
        self.set_save(self.root, "unset"); i = CI.Installer(self.con(), self.plan, self.pkg, self.jnew()); a = i.preflight()["auto_shutdown"]
        self.assertEqual((a["change"], a["value"], a["record_want"], a["flag"]), ("record", None, None, True), a)
        c = i.c; r = i.run(); self.assertTrue(r["ok"], r); self.assertEqual(self.save(), (js, h)); self.assertEqual([w for w in c.writes if w in (CI.AUTO_SHUTDOWN_FILE, CI.AUTO_SHUTDOWN_RECORD)], [])

    def test_a5_a_save_that_cannot_take_the_flag_is_never_written_and_the_review_says_off_may_not_last(self):
        for state in ("absent", "bad"):
            with self.subTest(state):
                root = self.fork("ms-" + state); self.set_save(root, state); s0 = self.save(root)
                a = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).preflight()["auto_shutdown"]
                self.assertEqual((a["want"], a["flag"], a["lasting"]), ("off", False, False), a); self.assertIn("may turn it back on the first time", a["lasting_text"])
                r = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r)
                self.assertEqual((self.f(root), self.save(root)), (b"0", s0), "Off set; the save never made or written")
                self.settings_opened(root); self.assertEqual(self.f(root), b"3600", "the model: the first opening of Settings puts On back, as the review said it may")

    def test_a6_a_confirmed_pause_whose_check_is_lost_starts_the_menu_again(self):
        before = tree(self.root); c = self.con(menu_state_lost=True); r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run()
        self.assertEqual((r["result"], r["changed"]), ("refused", False), r); self.assertEqual(changes(before, tree(self.root)), [])
        self.assertEqual(self.menu(), {"manager": True, "menu": True, "paused_here": False, "paused_by": None}, "the menu this attempt paused is started again")
        self.assertEqual(c.menu_log, ["pause", "resume"])

    def test_a7_a_finished_attempt_whose_menu_restart_was_lost_is_finished_by_the_next_operation_or_its_recovery(self):
        for how in ("again", "recovery", "changes"):
            with self.subTest(how):
                root = self.fork("lost-restart-" + how); jd = os.path.join(self.t, "jd-" + how); os.makedirs(jd); c = self.con(root, menu_resume_lost="before")   # the app's own journals folder
                i = CI.Installer(c, self.plan, self.pkg, jd); r = i.run(); self.assertTrue(r["ok"], r); self.assertEqual(r["menu"]["restarted"], False); self.assertTrue(r["menu_text"])
                self.assertEqual(self.menu(root), {"manager": False, "menu": False, "paused_here": True, "paused_by": "studio-" + i.attempt})
                if how == "again":
                    r2 = CI.Installer(self.con(root), self.plan, self.pkg, jd).run(); self.assertEqual(r2["result"], "no-change", r2)
                elif how == "changes":   # the next installation has changes of its own: the menu it found paused is started again once its writes are done
                    other = make_package(os.path.join(self.t, "pkg-lost-b"), "b"); pb = CI.build_plan(other)
                    r2 = CI.Installer(self.con(root), pb, other, jd).run(); self.assertTrue(r2["ok"], r2); self.assertEqual(r2["result"], "installed", r2)
                else:
                    r2 = CI.Installer(self.con(root), self.plan, self.pkg, i.journal, device=r["preflight"]["identity"]["hwid"]).resume(); self.assertEqual(r2["result"], "nothing to resume", r2)
                self.assertEqual(r2["menu"]["restarted"], True, r2); self.assertEqual(r2["menu"]["finished_for"], "studio-" + i.attempt)
                self.assertEqual(self.menu(root), {"manager": True, "menu": True, "paused_here": False, "paused_by": None})

    def test_a8_a_menu_paused_by_an_unfinished_or_unknown_operation_is_left_paused(self):
        # an attempt stopped in the middle (its journal open): the next operation is refused and the menu stays paused
        j = self.jnew(); i = CI.Installer(self.con(after=7), self.plan, self.pkg, j); i.auto_rollback = False; self.assertEqual(i.run()["result"], "stopped")
        held = self.menu(); self.assertTrue(held["paused_here"])
        r = CI.Installer(self.con(), self.plan, self.pkg, os.path.join(os.path.dirname(j), "next.jsonl")).run(); self.assertFalse(r["ok"], r)
        self.assertEqual(self.menu(), held, "an unfinished change keeps the menu paused")
        # a mark that names an operation unknown here, or one for another console: left alone and said
        for name, by, jfile in (("unknown", "studio-0badc0de", None), ("other-console", None, "other")):
            with self.subTest(name):
                root = os.path.join(self.t, "mark-" + name); CI.make_stand_in(root, "hakchi-ready"); jd = os.path.join(self.t, "jd-" + name); os.makedirs(jd)
                if jfile:   # a finished attempt on another console, whose mark this console somehow shows
                    other = os.path.join(self.t, "other-" + name); CI.make_stand_in(other, "hakchi-ready")
                    oi = CI.Installer(CI.FakeConsole(other, {"menu_resume_lost": "before"}), self.plan, self.pkg, jd); self.assertTrue(oi.run()["ok"]); by = "studio-" + oi.attempt
                c = CI.FakeConsole(root); m = c._menu(); m.update(manager=False, menu=False, mark=True, by=by); c._menu_save(m)
                info = json.loads(rd(os.path.join(root, "console.json"))); info["hwid"] = "sim-THISONE"; wr(os.path.join(root, "console.json"), json.dumps(info))
                m2 = CI.menu_finish(CI.FakeConsole(root), jd, "sim-THISONE")
                self.assertEqual((m2["restarted"], m2["why"], m2["paused_by"]), (False, "not-ours", by), m2)
                self.assertEqual(CI.FakeConsole(root).menu_state()["paused_here"], True, "left paused")

    def test_a9_a_pause_whose_own_answer_is_lost_after_its_stop_ended_starts_the_menu_again(self):
        # unlike a6 (the pause answered, the check after it lost): the pause request's own answer is lost once its stop has ended
        before = tree(self.root); c = self.con(menu_pause_lost=True); r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run()
        self.assertEqual((r["result"], r["changed"]), ("refused", False), r); self.assertEqual(changes(before, tree(self.root)), [])
        self.assertEqual((r["menu"]["restarted"], r["menu"]["after"]), (True, "answer-lost"), r)
        self.assertEqual(self.menu(), {"manager": True, "menu": True, "paused_here": False, "paused_by": None}, "the menu this request paused is started again")
        self.assertEqual(c.menu_log, ["pause", "resume"])

    def test_b0_a_pause_whose_stop_may_still_run_is_never_started_again_blindly(self):
        wait = CI.MENU_PAUSE_WAIT; CI.MENU_PAUSE_WAIT = 1.2
        try:
            # its stop still running when the wait ends: nothing is started again (that stop could undo a restart), and the refusal says the
            # menu may stay paused; the mark stays this operation's
            root = self.fork("stop-running"); before = tree(root); c = self.con(root, menu_stop_running=True); jd = os.path.join(self.t, "jd-stop-running"); os.makedirs(jd)
            i = CI.Installer(c, self.plan, self.pkg, jd); r = i.run()
            self.assertEqual((r["result"], r["changed"]), ("refused", False), r); self.assertEqual(changes(before, tree(root)), [])
            self.assertEqual((r["menu"]["restarted"], r["menu"]["pending"], r["menu"]["paused_by"]), (False, True, "studio-" + i.attempt), r)
            self.assertIn(CI.T("studio.install.menu_pause_unknown"), r["why"]); self.assertEqual(c.menu_log, [], "never started again")
            st = c.menu_state(); self.assertEqual((st["paused_here"], st["paused_by"], st["paused_token"]), (True, "studio-" + i.attempt, None))
            # that stop ends later (the menu and its manager gone, the mark still without this request's token): the next change on this
            # console starts the menu again once it is finished, as the refusal says
            q = root + CI.MENU_FILE
            with open(q, encoding="utf-8") as f: m = json.load(f)
            m.update(manager=False, menu=False, stopping=0); m.pop("stopping_token", None)
            with open(q, "w", encoding="utf-8") as f: json.dump(m, f)
            r2 = CI.Installer(self.con(root), self.plan, self.pkg, jd).run(); self.assertTrue(r2["ok"], r2)
            self.assertEqual((r2["menu"]["restarted"], r2["menu"]["finished_for"]), (True, "studio-" + i.attempt), r2)
            self.assertEqual(self.menu(root), {"manager": True, "menu": True, "paused_here": False, "paused_by": None})
            # its stop ends while it is awaited: its own token is then on the mark, and the menu is started again
            root = self.fork("stop-ends"); c = self.con(root, menu_stop_running=2); r = CI.Installer(c, self.plan, self.pkg, self.jnew()).run()
            self.assertEqual(r["result"], "refused", r); self.assertEqual((r["menu"]["restarted"], r["menu"]["after"]), (True, "answer-lost"), r)
            self.assertEqual(self.menu(root), {"manager": True, "menu": True, "paused_here": False, "paused_by": None}); self.assertEqual(c.menu_log, ["pause", "resume"])
        finally: CI.MENU_PAUSE_WAIT = wait

    def test_b1_a_lost_pause_answer_never_restarts_another_operations_pause_or_another_console(self):
        dev = CI.FakeConsole(self.root).identity(fresh=True)["hwid"]; tok = "0123456789abcdef"
        for name, mark, device, faults, want in (
                ("another operation's pause", {"by": "studio-0badc0de", "token": "fedcba9876543210"}, dev, {}, None),
                ("this request's stop still runs", {"by": "studio-12345678", "token": None, "stopping": -1}, dev, {}, "pending"),
                ("this request's stop was ended before it finished", {"by": "studio-12345678", "token": None}, dev, {}, "ended"),
                ("the console cannot be asked whether it ended", {"by": "studio-12345678", "token": tok}, dev, {"request_begin_lost": 0}, "pending"),
                ("another console answers", {"by": "studio-12345678", "token": tok}, "sim-ANOTHER", {}, "pending"),
                ("the menu cannot be read", {"by": "studio-12345678", "token": tok}, dev, {"menu_state_lost": True}, "pending"),
                ("this request's own finished stop", {"by": "studio-12345678", "token": tok}, dev, {}, "restarted")):
            with self.subTest(name):
                root = self.fork("pu-" + name.replace(" ", "-").replace("'", "")); c = CI.FakeConsole(root, faults); m = c._menu(); m.update(manager=False, menu=False, mark=True, **mark); c._menu_save(m)
                wait = CI.MENU_PAUSE_WAIT; CI.MENU_PAUSE_WAIT = 0.6
                try: rs = CI._pause_unknown(c, "studio-12345678", tok, device)
                finally: CI.MENU_PAUSE_WAIT = wait
                st = CI.FakeConsole(root).menu_state()
                if want is None: self.assertIsNone(rs); self.assertEqual((st["paused_by"], st["menu"]), ("studio-0badc0de", False), "another operation's pause is left as it is")
                elif want == "pending": self.assertEqual((rs["restarted"], rs["pending"]), (False, True), rs); self.assertEqual((st["paused_here"], st["menu"]), (True, False), "left paused")
                else: self.assertEqual((rs["restarted"], rs["after"], rs["stop"]), (True, "answer-lost", "finished" if want == "restarted" else "ended"), rs); self.assertEqual((st["paused_here"], st["menu"]), (False, True))

    def staged(self, root=None):   # this program's staged copies of the menu's save left beside it
        q = os.path.join(root or self.root, self.M); return [x for x in (".ccs-new", ".ccs-old", ".hash.ccs-new") if os.path.exists(q + x)]
    def pair(self, root=None):   # the menu's save and its check value as their state reads (with the earlier save this program keeps)
        q = os.path.join(root or self.root, self.M); js, hs = self.save(root); old = rd(q + ".ccs-old") if os.path.isfile(q + ".ccs-old") else None
        return CI.menu_save_state(js, hs, old)["state"]
    def record_open(self, root=None): return bool(CI.read_records(self.con(root))["attempts"])

    def test_b2_a_menu_save_change_stopped_at_either_move_is_finished_and_never_left_apart(self):
        self.set_save(self.root, "unset"); n, k = self.count(); self.assertEqual(k, 3); js0, h0 = self.save()
        # the control: as a whole the change leaves the save, its check value and nothing staged beside them
        root = self.fork("ms-whole"); r = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r)
        self.assertEqual((self.pair(root), self.staged(root), self.record_open(root)), ("set", [], False))
        # its answer lost after both moves: the pair the change makes is read and kept; nothing stops
        root = self.fork("ms-after"); r = CI.Installer(self.con(root, after=n - 1), self.plan, self.pkg, self.jnew()).run()
        self.assertEqual(r["result"], "installed", r); self.assertEqual((self.pair(root), self.record_open(root)), ("set", False))
        # the process is ended before the first move, and the console establishes that it has ended: the pair is as it was, nothing of the
        # change is left and nothing stays open (the same request, its end not established, keeps the attempt open: the next cases)
        root = self.fork("ms-ended-first"); r = CI.Installer(self.con(root, asd_menu="first"), self.plan, self.pkg, self.jnew()).run()
        self.assertEqual((r["result"], r["menu"]["restarted"], r["auto_shutdown"]["ok"]), ("installed", True, False), r); self.assertEqual((self.pair(root), self.record_open(root)), ("unset", False))
        r3 = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r3["ok"], r3); self.assertEqual((self.f(root), self.r(root), self.pair(root), self.staged(root)), (b"0", b"off\n", "set", []))
        for name, fault, state in (("first", {"asd_menu": "first", "request_begin_lost": 1}, "unset"), ("second", {"asd_menu": "second"}, "interrupted")):
            with self.subTest(name):
                # the process stops before the first move with its end not established, or between the two (nothing can be finished from
                # here): the attempt stays open and the menu paused, with the words that say so; recovering it settles the pair, then closes it
                root = self.fork("ms-" + name); j = self.jnew(); i = CI.Installer(self.con(root, **fault), self.plan, self.pkg, j); r = i.run()
                self.assertEqual((r["result"], r["menu"], r["menu_save_open"]), ("cleanup-stopped", "paused", True), r)
                self.assertEqual(r["menu_text"], CI.T("studio.install.menu_save_open")); self.assertEqual(r["auto_shutdown"]["menu_pair"], {"first": "before", "second": "half"}[name], r)
                self.assertEqual((self.pair(root), self.record_open(root)), (state, True)); self.assertEqual(self.menu(root)["paused_by"], "studio-" + i.attempt)
                r2 = CI.Installer(self.con(root), self.plan, self.pkg, j, device=r["device"]).resume(); self.assertEqual(r2["result"], "installed", r2)
                self.assertEqual((r2["auto_shutdown"]["pair"], self.record_open(root), r2["menu"]["restarted"]), ({"first": "before", "second": "done"}[name], False, True), r2)
                self.assertEqual(self.pair(root), {"first": "unset", "second": "set"}[name])
                if name == "second": self.assertEqual(self.staged(root), [], "the earlier save kept by its second name goes once the change is whole")
                r3 = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r3["ok"], r3)   # the next review finishes the rest of the choice
                self.assertEqual((self.f(root), self.r(root), self.pair(root), self.staged(root)), (b"0", b"off\n", "set", []))

    def test_b3_a_failed_restoration_is_kept_open_for_its_recovery_and_never_written_again_at_once(self):
        self.set_save(self.root, "unset")
        # the check value's move and putting the earlier save back both fail (the worker ends there and says so): nothing is written again
        # from here; the attempt stays open and the menu paused, and recovering it finishes the save
        root = self.fork("rs-once"); j = self.jnew(); c = self.con(root, asd_menu="restore"); r = CI.Installer(c, self.plan, self.pkg, j).run()
        self.assertEqual((r["result"], r["menu"], r["auto_shutdown"]["menu_pair"], r["menu_text"]), ("cleanup-stopped", "paused", "half", CI.T("studio.install.menu_save_open")), r)
        self.assertEqual((self.pair(root), self.record_open(root)), ("interrupted", True)); self.assertEqual(c.writes.count(CI.MENU_SAVE_HASH + ".ccs-new"), 1, "written once, never again at once")
        r2 = CI.Installer(self.con(root), self.plan, self.pkg, j, device=r["device"]).resume(); self.assertEqual(r2["result"], "installed", r2)
        self.assertEqual((self.pair(root), self.staged(root), self.record_open(root), r2["menu"]["restarted"]), ("set", [], False, True))
        # finishing it fails in its first recovery: the attempt stays open and the menu paused again; then it is finished
        root = self.fork("rs-kept"); j = self.jnew(); r = CI.Installer(self.con(root, asd_menu="restore"), self.plan, self.pkg, j).run()
        self.assertEqual((r["result"], r["menu"], r["auto_shutdown"]["menu_pair"]), ("cleanup-stopped", "paused", "half"), r); self.assertEqual(self.pair(root), "interrupted")
        c = self.con(root, asd_menu="finish"); r2 = CI.Installer(c, self.plan, self.pkg, j, device=r["device"]).resume()
        self.assertEqual((r2["result"], r2["menu"], r2["auto_shutdown"]["pair"]), ("cleanup-stopped", "paused", "half"), r2); self.assertEqual(r2["menu_text"], CI.T("studio.install.menu_save_open"))
        self.assertIn(CI.T("studio.install.menu_save_left_apart", pair="half"), r2["why"]); self.assertTrue(self.record_open(root))
        r3 = CI.Installer(self.con(root), self.plan, self.pkg, j, device=r["device"]).resume(); self.assertEqual(r3["result"], "installed", r3)
        self.assertEqual((self.pair(root), self.staged(root), self.record_open(root), r3["menu"]["restarted"]), ("set", [], False, True))

    def test_b4_a_pair_this_change_did_not_leave_is_never_written_and_another_console_is_refused(self):
        self.set_save(self.root, "unset"); j = self.jnew(); r = CI.Installer(self.con(asd_menu="second"), self.plan, self.pkg, j).run(); self.assertEqual(r["result"], "cleanup-stopped", r)
        # another console answers the recovery: refused, nothing written
        other = self.fork("rc-other"); info = json.loads(rd(os.path.join(other, "console.json"))); info["hwid"] = "sim-ANOTHER"; wr(os.path.join(other, "console.json"), json.dumps(info))
        before = tree(other); r2 = CI.Installer(self.con(other), self.plan, self.pkg, j, device=r["device"]).resume(); self.assertEqual(r2["result"], "refused", r2); self.assertEqual(changes(before, tree(other)), [])
        # the save changed since (not this change's pair any more): left exactly as it is, and the attempt closed
        root = self.fork("rc-changed"); q = os.path.join(root, self.M); js = rd(q).replace(b'"autoShutdown_initialized":true', b'"autoShutdown_initialized":true,"later":1')
        wr(q, js); wr(q + ".hash", CI.menu_save_crc(js).encode()); s1 = self.save(root)
        r3 = CI.Installer(self.con(root), self.plan, self.pkg, j, device=r["device"]).resume(); self.assertEqual((r3["result"], r3["auto_shutdown"]["pair"]), ("installed", "other"), r3)
        self.assertEqual(self.save(root), s1, "a later change of the save is never written over"); self.assertFalse(self.record_open(root))

    def test_b5_a_review_finds_this_programs_interrupted_pair_and_finishes_only_that(self):
        self.set_save(self.root, "unset"); q = os.path.join(self.root, self.M); js0, h0 = self.save(); js1, h1 = CI.menu_save_edit(js0)
        def leave(root, old):   # this program's change of the flag stopped between its two moves (an earlier version closed its attempt anyway)
            qq = os.path.join(root, self.M); wr(qq, js1); wr(qq + ".hash", h0)
            if old is not None: wr(qq + ".ccs-old", old)
        root = self.fork("rv-ours"); leave(root, js0); self.assertEqual(self.pair(root), "interrupted")
        a = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).preflight()["auto_shutdown"]
        self.assertEqual((a["flag"], a["lasting"]), (True, True), a); self.assertIn(CI.T("studio.install.auto_shutdown_finish_interrupted"), a["text"])
        r = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r)
        self.assertEqual(self.save(root), (js1, h1)); self.assertEqual(self.staged(root), [])
        # the earlier save kept by its second name missing, or not the one this change was made from: not proven this program's; never written
        for name, old in (("no earlier save", None), ("another earlier save", js0.replace(b"{", b'{"other":1,', 1))):
            with self.subTest(name):
                root = self.fork("rv-" + name.replace(" ", "-")); leave(root, old); s = self.save(root); self.assertEqual(self.pair(root), "unverified")
                a = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).preflight()["auto_shutdown"]; self.assertFalse(a["flag"], a)
                r = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r["ok"], r); self.assertEqual(self.save(root), s, "never written")

class OutstandingRequests(AsdHelpers, Base):
    """a request to the console whose answer did not come (a pause whose stop still runs, a write of the menu's save held at one of its
    steps) stays outstanding until the console itself tells that it has ended: nothing is paused, written, settled, closed or started
    again before that, by the same attempt, the next installation, a recovery, a removal or a repeated review; once it has ended
    (finished, or ended where it stood) the next operation works"""
    def setUp(self):
        super().setUp(); self.wait = CI.MENU_PAUSE_WAIT; CI.MENU_PAUSE_WAIT = 0.6
        self.other = make_package(os.path.join(self.t, "pkg-next"), "b"); self.pb = CI.build_plan(self.other)
    def tearDown(self): CI.MENU_PAUSE_WAIT = self.wait; super().tearDown()
    def raw(self, root):
        with open(root + CI.MENU_FILE, encoding="utf-8") as f: return json.load(f)
    def staged(self, root=None):
        q = os.path.join(root or self.root, self.M); return [x for x in (".ccs-new", ".ccs-old", ".hash.ccs-new") if os.path.exists(q + x)]
    def pair(self, root=None):
        q = os.path.join(root or self.root, self.M); js, hs = self.save(root); old = rd(q + ".ccs-old") if os.path.isfile(q + ".ccs-old") else None
        return CI.menu_save_state(js, hs, old)["state"]
    def record_open(self, root=None): return bool(CI.read_records(self.con(root))["attempts"])
    def refused_everywhere(self, root, jd, i, device, open_attempt):
        """every way in, while the request of attempt i is outstanding: refused before anything is read to settle it, written or started
        (open_attempt: its record is open on the console, so another installation is refused for that first, as always)"""
        before = tree(root); held = self.raw(root); out = {}; attempt = i.attempt
        r = CI.Installer(self.con(root), self.pb, self.other, jd).run(); out["install"] = r
        if open_attempt: self.assertEqual((r["result"], r["at"], r["changed"]), ("refused", "preflight", False), r)
        else:
            self.assertEqual((r["result"], r["at"], r["changed"], r["why"]), ("refused", "request", False, CI.T("studio.install.request_outstanding")), r)
            tok = CI.Installer(self.con(root), self.pb, self.other, jd).preflight()["auto_shutdown"]["token"]   # a repeated review reads; its confirmed installation is refused all the same
            r = CI.Installer(self.con(root), self.pb, self.other, jd, reviewed=tok).run(); self.assertEqual((r["result"], r["at"], r["changed"]), ("refused", "request", False), r)
        out["recover"] = CI.Installer(self.con(root), i.plan, i.pkg, i.journal, device=device).resume()
        r = CI.uninstall(self.con(root), device=device); out["uninstall"] = r; self.assertEqual((r["result"], r["changed"]), ("refused", False), r)
        if not open_attempt: self.assertEqual(r["why"], CI.T("studio.install.request_outstanding"), r)
        for call in (lambda c: c.menu_resume("studio-" + attempt), lambda c: c.menu_pause("studio-0badc0de", "0123456789abcdef"), lambda c: c.auto_shutdown_set("keep", "absent", "on", "none")):
            with self.assertRaises(OSError) as e: call(self.con(root))
            self.assertEqual(e.exception.code, "request-outstanding")
        self.assertEqual(changes(before, tree(root)), [], "nothing written while it is outstanding"); now = self.raw(root)
        self.assertEqual({k: now.get(k) for k in ("manager", "menu", "mark", "by", "token", "stopping", "held")}, {k: held.get(k) for k in ("manager", "menu", "mark", "by", "token", "stopping", "held")}, "the menu is as the request left it")
        return out

    def test_c0_the_console_tells_whether_a_request_still_runs_and_acts_only_for_the_operation_that_began_last(self):
        a = self.con(); self.assertEqual(a.request_begin(), {"begun": True}); b = self.con(); b.request_begin()
        with self.assertRaises(OSError) as e: a.menu_pause("studio-12345678", "0123456789abcdef")
        self.assertEqual(e.exception.code, "request-superseded"); self.assertEqual(self.menu()["manager"], True, "a request of an operation that was given up does nothing")
        self.assertEqual(b.menu_pause("studio-12345678", "0123456789abcdef"), {"paused": True, "already": False}); self.assertEqual(b.menu_resume("studio-12345678")["started"], True)
        c = self.con(menu_stop_running=True)
        with self.assertRaises(ConnectionError): c.menu_pause("studio-12345678", "0123456789abcdef")
        for x in (c, self.con()):
            with self.assertRaises(OSError) as e: x.request_begin()
            self.assertEqual(e.exception.code, "request-outstanding"); self.assertFalse(CI.request_ended(x, 0))
        c.stop_end(finish=False); self.assertTrue(CI.request_ended(self.con(), 0), "ended where it stood: nothing of it runs any more")

    def test_c1_nothing_bypasses_a_pause_whose_stop_still_runs_and_its_end_lets_the_next_operation_work(self):
        self.assertTrue(self.inst().run()["ok"])   # this plan is installed: installing it again changes nothing (the path that only starts a menu left paused)
        for end in ("finished", "ended where it stood"):
            for nxt in ("install", "same", "recover"):
                with self.subTest(end=end, next=nxt):
                    root = self.fork(f"stop-{end[:5]}-{nxt}"); jd = os.path.join(self.t, f"jd-{end[:5]}-{nxt}"); os.makedirs(jd)
                    c = self.con(root, menu_stop_running=True); i = CI.Installer(c, self.pb, self.other, jd); r = i.run(); dev = c.identity()["hwid"]
                    self.assertEqual((r["result"], r["changed"], r["menu"]["pending"]), ("refused", False, True), r); self.assertIn(CI.T("studio.install.menu_pause_unknown"), r["why"])
                    # the stop has ended the menu and its manager, and still runs (hakchi's uistop ends what is on the TV last): no token yet
                    m = self.raw(root); m.update(manager=False, menu=False); c._menu_save(m); self.assertEqual((m["stopping"], m["token"]), (-1, None))
                    out = self.refused_everywhere(root, jd, i, dev, False)
                    self.assertEqual(out["recover"]["result"], "nothing to resume", out["recover"]); self.assertEqual((out["recover"]["menu"]["restarted"], out["recover"]["menu"]["why"]), (False, "request-outstanding"))
                    r = CI.Installer(self.con(root), self.plan, self.pkg, jd).run(); self.assertEqual((r["result"], r["at"]), ("refused", "request"), "the installation that would change nothing starts no menu either")
                    self.assertEqual(self.menu(root), {"manager": False, "menu": False, "paused_here": True, "paused_by": "studio-" + i.attempt}, "never started while its stop runs")
                    c.stop_end(finish=end == "finished"); self.assertEqual(self.con(root).menu_state()["paused_token"] is not None, end == "finished")
                    if nxt == "install": r2 = CI.Installer(self.con(root), self.pb, self.other, jd).run(); self.assertEqual((r2["ok"], r2["result"]), (True, "installed"), r2)
                    elif nxt == "same": r2 = CI.Installer(self.con(root), self.plan, self.pkg, jd).run(); self.assertEqual(r2["result"], "no-change", r2)
                    else: r2 = CI.Installer(self.con(root), self.pb, self.other, i.journal, device=dev).resume(); self.assertEqual(r2["result"], "nothing to resume", r2)
                    self.assertEqual((r2["menu"]["restarted"], r2["menu"]["finished_for"]), (True, "studio-" + i.attempt), r2)
                    self.assertEqual(self.menu(root), {"manager": True, "menu": True, "paused_here": False, "paused_by": None}, "once it has ended, the next operation starts the menu")

    def test_c2_another_programs_pause_and_another_console_stay_as_they_are(self):
        root = self.fork("ctl"); jd = os.path.join(self.t, "jd-ctl"); os.makedirs(jd); c = self.con(root, menu_stop_running=True); i = CI.Installer(c, self.pb, self.other, jd); r = i.run()
        self.assertEqual(r["result"], "refused", r); dev = c.identity()["hwid"]; c.stop_end(finish=False)
        # another console answers the recovery of that attempt: refused before anything is asked of it (no operation begins there)
        other = self.fork("ctl-other"); info = json.loads(rd(os.path.join(other, "console.json"))); info["hwid"] = "sim-ANOTHER"; wr(os.path.join(other, "console.json"), json.dumps(info))
        m = self.raw(root); m.pop("fence", None); CI.FakeConsole(other)._menu_save(m); before = tree(other)
        r2 = CI.Installer(self.con(other), self.pb, self.other, i.journal, device=dev).resume(); self.assertNotEqual(r2.get("menu", {}).get("restarted"), True, r2)
        r3 = CI.Installer(self.con(other), self.pb, self.other, jd, device=dev).run(); self.assertEqual(r3["result"], "refused", r3)
        self.assertEqual(changes(before, tree(other)), []); self.assertEqual(self.raw(other), m, "the other console's menu and its mark are as they were; no operation began there")
        # the mark names an operation this computer does not know (another program's, or another computer's): the next installation works and leaves that pause alone
        root2 = self.fork("ctl-unknown"); m2 = self.raw(root); m2.update(by="studio-0badc0de"); CI.FakeConsole(root2)._menu_save(m2)
        r4 = CI.Installer(self.con(root2), self.pb, self.other, jd).run(); self.assertTrue(r4["ok"], r4); self.assertEqual((r4["menu"]["restarted"], r4["menu"]["why"]), (False, "not-ours"), r4)
        self.assertEqual(self.menu(root2), {"manager": False, "menu": False, "paused_here": True, "paused_by": "studio-0badc0de"})

    def test_c3_a_write_of_the_menus_save_that_still_runs_is_never_settled_closed_or_followed_by_a_restart(self):
        self.set_save(self.root, "unset"); js0, h0 = self.save()
        for at, kill, left, pair_after in (("first", False, "unset", "done"), ("second", False, "interrupted", "done"), ("after", False, "set", "done"),
                                           ("first", True, "unset", "before"), ("second", True, "interrupted", "done"), ("after", True, "set", "done")):
            with self.subTest(at=at, kill=kill):
                root = self.fork(f"held-{at}-{kill}"); jd = os.path.join(self.t, f"jd-held-{at}-{kill}"); os.makedirs(jd)
                c = self.con(root, asd_hold=at); i = CI.Installer(c, self.plan, self.pkg, jd); r = i.run(); dev = c.identity()["hwid"]
                # the answer is lost while the command still runs: whatever the pair reads at that moment, the attempt stays open and the menu paused
                self.assertEqual((r["result"], r["menu"], r["record_closed"]), ("cleanup-stopped", "paused", False), r); self.assertEqual(r["menu_text"], CI.T("studio.install.menu_save_open"))
                self.assertEqual((self.pair(root), self.record_open(root), self.raw(root)["held"]["at"]), (left, True, at))
                self.assertEqual(self.menu(root), {"manager": False, "menu": False, "paused_here": True, "paused_by": "studio-" + i.attempt})
                out = self.refused_everywhere(root, jd, i, dev, True)
                self.assertEqual((out["recover"]["result"], out["recover"]["at"], out["recover"]["why"]), ("refused", "request", CI.T("studio.install.request_outstanding")), out["recover"])
                self.assertNotIn("menu", out["recover"]); self.assertEqual((self.pair(root), self.record_open(root)), (left, True), "the recovery settled and closed nothing")
                # the command goes on to its end (or is ended where it stands): only now, with the menu still paused and the record still open
                c.held_release(kill=kill)
                if not kill: self.assertEqual([(x["at"], x["manager"], x["menu"], x["mark"]) for x in c.late], [(at, False, False, True)], "its late write found the menu paused and nothing claimed finished")
                self.assertTrue(self.record_open(root))
                r2 = CI.Installer(self.con(root), self.plan, self.pkg, i.journal, device=dev).resume()
                self.assertEqual((r2["result"], r2["auto_shutdown"]["pair"], r2["menu"]["restarted"]), ("installed", pair_after, True), r2)
                self.assertEqual((self.record_open(root), self.pair(root)), (False, "unset" if pair_after == "before" else "set"))
                self.assertEqual(self.menu(root), {"manager": True, "menu": True, "paused_here": False, "paused_by": None})
                tail = tree(root); time.sleep(0.05); self.assertIsNone(c.held_release()); self.assertEqual(changes(tail, tree(root)), [], "nothing of the earlier request is left to write")
                r3 = CI.Installer(self.con(root), self.plan, self.pkg, self.jnew()).run(); self.assertTrue(r3["ok"], r3)   # the next review finishes the rest of the choice
                self.assertEqual((self.f(root), self.r(root), self.pair(root), self.staged(root)), (b"0", b"off\n", "set", []))

    def test_c4_a_setting_write_without_the_menus_save_that_still_runs_keeps_the_record_open_too(self):
        root = self.fork("held-note"); jd = os.path.join(self.t, "jd-held-note"); os.makedirs(jd); c = self.con(root, asd_hold="after"); i = CI.Installer(c, self.plan, self.pkg, jd)
        self.assertFalse(i.preflight()["auto_shutdown"]["flag"]); r = i.run(); dev = c.identity()["hwid"]
        self.assertEqual((r["result"], r["menu"], r["record_closed"], r["cleanup"]["at"]), ("cleanup-stopped", "paused", False, CI.T("studio.install.setting_auto_shutdown")), r)
        self.assertEqual((self.f(root), self.r(root), self.record_open(root)), (b"0", None, True))
        out = self.refused_everywhere(root, jd, i, dev, True); self.assertEqual((out["recover"]["result"], out["recover"]["at"]), ("refused", "request"), out["recover"])
        c.held_release(); self.assertEqual([(x["manager"], x["mark"], x["wrote"]) for x in c.late], [(False, True, [CI.AUTO_SHUTDOWN_RECORD])]); self.assertEqual(self.r(root), b"off\n")
        r2 = CI.Installer(self.con(root), self.plan, self.pkg, i.journal, device=dev).resume(); self.assertEqual((r2["result"], r2["menu"]["restarted"], self.record_open(root)), ("installed", True, False), r2)

    def test_c5_finishing_an_interrupted_pair_in_a_recovery_waits_for_its_own_request_as_well(self):
        self.set_save(self.root, "unset"); root = self.fork("fin-held"); jd = os.path.join(self.t, "jd-fin-held"); os.makedirs(jd)
        i = CI.Installer(self.con(root, asd_menu="second"), self.plan, self.pkg, jd); r = i.run(); self.assertEqual((r["result"], self.pair(root)), ("cleanup-stopped", "interrupted"), r)
        c = self.con(root, asd_hold="second"); r2 = CI.Installer(c, self.plan, self.pkg, i.journal, device=r["device"]).resume()
        self.assertEqual((r2["result"], r2["menu"], r2["auto_shutdown"]["pair"]), ("cleanup-stopped", "paused", "running"), r2); self.assertIn(CI.T("studio.install.menu_save_left_apart", pair="running"), r2["why"])
        self.assertEqual((self.pair(root), self.record_open(root)), ("interrupted", True))
        out = self.refused_everywhere(root, jd, i, r["device"], True); self.assertEqual((out["recover"]["result"], out["recover"]["at"]), ("refused", "request"), out["recover"])
        c.held_release(); self.assertEqual([(x["manager"], x["mark"]) for x in c.late], [(False, True)]); self.assertEqual(self.pair(root), "set")
        r3 = CI.Installer(self.con(root), self.plan, self.pkg, i.journal, device=r["device"]).resume()
        self.assertEqual((r3["result"], r3["auto_shutdown"]["pair"], r3["menu"]["restarted"], self.record_open(root), self.staged(root)), ("installed", "done", True, False, []), r3)

    def test_c6_a_save_changed_by_something_else_meanwhile_is_left_exactly_as_it_is(self):
        self.set_save(self.root, "unset"); root = self.fork("held-changed"); jd = os.path.join(self.t, "jd-held-changed"); os.makedirs(jd)
        c = self.con(root, asd_hold="first"); i = CI.Installer(c, self.plan, self.pkg, jd); r = i.run(); self.assertEqual(r["result"], "cleanup-stopped", r)
        c.held_release(kill=True); q = os.path.join(root, self.M); js = rd(q).replace(b"{", b'{"later":1,', 1); wr(q, js); wr(q + ".hash", CI.menu_save_crc(js).encode()); s1 = self.save(root)
        r2 = CI.Installer(self.con(root), self.plan, self.pkg, i.journal, device=r["device"]).resume(); self.assertEqual((r2["result"], r2["auto_shutdown"]["pair"]), ("installed", "other"), r2)
        self.assertEqual(self.save(root), s1, "a later change of the save is never written over"); self.assertFalse(self.record_open(root))


class Overview(Base):
    """View Connected Console's games (console_overview): only what the console answers, each game once, nothing changed"""
    def test_d1_the_menus_games_are_grouped_and_counted_once(self):
        wr(os.path.join(self.root, "var/lib/hakchi/games/nes-usa/000/CLV-P-NAAAE/CLV-P-NAAAE.desktop"), b"[Desktop Entry]\nName=A built-in game\nCode=CLV-P-NAAAE\n")
        wr(os.path.join(self.root, "var/lib/clover/profiles/0/CLV-P-NAAAE/save.sav"), b"a save"); os.makedirs(os.path.join(self.root, "var/lib/clover/profiles/0/CLV-H-AAAAA"))
        before = tree(self.root); o = CI.console_overview(self.con()); self.assertEqual(tree(self.root), before, "reads only")
        self.assertTrue(o["ok"], o); self.assertTrue(o["menu"]["complete"], o["menu"]); self.assertEqual(o["folders"], 1, "a menu folder is not a game")
        g = {x["code"]: x for x in o["games"]}
        self.assertEqual(sorted(g), ["CLV-H-AAAAA", "CLV-H-AAAAB", "CLV-P-NAAAE"])
        self.assertEqual((g["CLV-P-NAAAE"]["kind"], g["CLV-P-NAAAE"]["entries"], sorted(g["CLV-P-NAAAE"]["where"]), g["CLV-P-NAAAE"]["save"]), ("stock", 2, ["menu", "system"], True))
        self.assertEqual((g["CLV-H-AAAAA"]["kind"], g["CLV-H-AAAAA"]["title"], g["CLV-H-AAAAA"]["save"]), ("other", "A game Hakchi added", False), "an empty save folder is no save")
        self.assertEqual((o["home"]["source"], o["home_tile"], o["saves"]["console"]), ("none", False, 1))

    def test_d2_an_installed_home_and_the_tile_are_reported_apart_from_the_games(self):
        r = self.inst().run(); self.assertTrue(r["ok"], r)
        wr(os.path.join(self.root, "var/lib/hakchi/games/nes-usa/000/CLV-H-CCSMD/CLV-H-CCSMD.desktop"), b"[Desktop Entry]\nExec=/var/lib/hakchi/rootfs/bin/ccs-mod home\nName=CCS HOME\nCode=CLV-H-CCSMD\n")
        o = CI.console_overview(self.con(), r["device"]); self.assertTrue(o["ok"], o)
        self.assertEqual((o["home"]["source"], o["home_tile"]), ("home-copy", True)); self.assertNotIn("CLV-H-CCSMD", [x["code"] for x in o["games"]])
        self.assertEqual(o["saves"]["home"], 0, "CCS HOME's save folder read, none with a save")

    def test_d3_what_cannot_be_read_is_said_never_reported_as_none(self):
        o = CI.console_overview(self.con(menu_list_fail=True)); self.assertTrue(o["ok"], o)
        self.assertEqual((o["menu"]["read"], o["menu"]["complete"], o["games"], o["saves"]["console"]), (False, False, [], None))
        o = CI.console_overview(self.con(menu_unreadable="/var/lib/hakchi/games/nes-usa/000/CLV-H-AAAAA/CLV-H-AAAAA.desktop"))
        self.assertEqual((o["menu"]["read"], o["menu"]["complete"], o["menu"]["unreadable"]), (True, False, 1), o["menu"])
        o = CI.console_overview(self.con(), "sim-ANOTHER"); self.assertEqual((o["ok"], o.get("code")), (False, "other-console"), o)


if __name__ == "__main__":
    unittest.main(verbosity=2)
