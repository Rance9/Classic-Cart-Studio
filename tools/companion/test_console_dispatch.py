"""The production dispatcher (console_home.Dispatcher -> console_runs -> console_engine.worker -> ccs_install) for the physical console
operations, proven through private injected sessions: the worker runs in-process over pipes (the same line protocol console_runs speaks to
the frozen worker), its console opener replaced by one that returns an already simulated stand-in, and its gate and the confirmations given
by the test. Nothing here opens a device; the app's own instance (console_home.DISPATCH) asks the gate in code (both tiers open in this
version), and a dispatcher whose tiers are closed refuses everything before any worker. The flow: check the console, check the plan,
confirm, install, verify, copy the saves, review and remove, on an NES Classic and on a Super NES Classic (by its own model); also a lost
connection that stops (no rollback by itself) and its separately confirmed recovery, another console answering, an old check, a confirmation
used twice or for something else, one operation at a time, a cancel before the switch, a plan whose package changed, and the review's backup
admission used once by its own Install (one verification, never beside a backup); and the worker's records and plans written by several
writers at the same moment.
  python tools/companion/test_console_dispatch.py"""
from __future__ import annotations
import hashlib, io, json, os, shutil, subprocess, sys, tempfile, threading, time, unittest, unittest.mock
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE); sys.path.insert(0, os.path.join(HERE, "..", "rom-pipeline"))
import console_test_guard   # noqa: E402,F401  (first: the controlled console boundary, k3e)
_T = tempfile.mkdtemp(prefix="ccs-dispatch-"); os.environ["CCS_STUDIO_DATA"] = _T   # console_runs' folder: never real app data
os.environ["CCS_WORKBENCH_SETTINGS"] = os.path.join(_T, "workbench-settings.json")   # where new backups go: never this PC's own settings
import console_runs, console_home, console_confirm as CC   # noqa: E402
console_home.backup_task._documents = lambda: os.path.join(_T, "Documents")   # nor its own Documents folder
from console_engine import gate, ccs_install as CI   # noqa: E402
from console_engine.worker import Worker, read_home_records   # noqa: E402
from test_ccs_install import make_package, wr, rd, tree, changes   # noqa: E402
from test_k3_boundaries import boot_state   # noqa: E402

class InProc:
    """a Popen-like worker: console_engine.worker.Worker.serve in a thread, its input and output over OS pipes"""
    def __init__(self, **kw):
        r1, w1 = os.pipe(); r2, w2 = os.pipe()
        self.stdin = io.TextIOWrapper(os.fdopen(w1, "wb"), encoding="utf-8", line_buffering=True); self.stdout = io.TextIOWrapper(os.fdopen(r2, "rb"), encoding="utf-8")
        self.stderr = io.StringIO(); inp = io.TextIOWrapper(os.fdopen(r1, "rb"), encoding="utf-8"); out = io.TextIOWrapper(os.fdopen(w2, "wb"), encoding="utf-8", line_buffering=True)
        w = Worker(out=out, **kw)
        def run():
            try: w.serve(inp)
            finally:
                try: out.close()
                except OSError: pass
        self.t = threading.Thread(target=run, daemon=True); self.t.start()
    def poll(self): return None if self.t.is_alive() else 0
    def wait(self, timeout=None):
        self.t.join(timeout)
        if self.t.is_alive(): raise subprocess.TimeoutExpired("in-process worker", timeout)
        return 0
    def kill(self): pass

class Clock:
    def __init__(self): self.t = 1_000_000.0
    def __call__(self): return self.t

class Base(unittest.TestCase):
    def setUp(self):
        self.t = tempfile.mkdtemp(prefix="ccs-disp-", dir=_T); self.pkg = make_package(os.path.join(self.t, "staged"))
        self.root = os.path.join(self.t, "console"); CI.make_stand_in(self.root, "hakchi-ready"); self.wroot = os.path.join(self.t, "worker")
        self.faults = {}; self.opened = []; self.clock = Clock(); self.spawned = 0
        def factory(tier, pkg):
            self.opened.append(tier); return CI.FakeConsole(self.root, dict(self.faults))
        def spawn():
            self.spawned += 1; return InProc(root=self.wroot, console_package=self.pkg, console_factory=factory, allowed=lambda t: True)
        self.admitted = []   # the backup prerequisite answered by the test (its real validation: tools/console-backup CcsBackup.Tests, test_backup_admission.py)
        def admit(hwid, op, subject): self.admitted.append((hwid, op, subject)); return {"ok": True, "ticket": "0" * 32}
        self.d = console_home.Dispatcher(allowed=lambda t: True, confirmations=CC.Confirmations(allowed=lambda t: True, clock=self.clock), clock=self.clock, spawn=spawn, admit=admit)
        # an installation is confirmed with the Auto-Shutdown review the person saw, and the installation names it again (as the page sends
        # them): an installation sent with a confirmation made here carries the review it was made with, unless the test names one itself
        self.reviewed = {}; post = self.d.post
        def post_as_the_page(op, body):
            if op in CC.REVIEWED and "reviewed" not in body and body.get("confirmation") in self.reviewed: body = {**body, "reviewed": self.reviewed[body["confirmation"]]}
            return post(op, body)
        self.d.post = post_as_the_page
    def tearDown(self): shutil.rmtree(self.t, ignore_errors=True)
    def wait(self, rid, timeout=120):
        end = time.time() + timeout
        while time.time() < end:
            p = console_runs.poll(rid, 0)
            if p and p["done"]: return p
            time.sleep(0.05)
        self.fail(f"run {rid} did not finish")
    def run_op(self, op, **body):
        code, r = self.d.post(op, body); self.assertEqual(code, 200, (op, r)); p = self.wait(r["run"])
        self.assertEqual(p["result"]["event"], "result", (op, p["result"])); return p["result"]["result"], p
    def plan(self):
        code, r = self.d.post("plan", {}); self.assertEqual(code, 200, r); return r["result"]["hash"]
    def review(self, h):
        """the plan's review on the checked console (Review Changes): the digest of its Auto-Shutdown review. A check that was refused has no
        review the page would let anyone confirm; the test confirms one anyway with a review that names nothing, to show that the change
        itself refuses before anything is written"""
        res, _ = self.run_op("check", plan_hash=h); return (res.get("auto_shutdown") or {}).get("token") or "0" * 64
    def confirm(self, op, **subject):
        if op in CC.REVIEWED and "reviewed" not in subject: subject["reviewed"] = self.review(subject["plan_hash"])
        code, r = self.d.post("confirm", {"operation": op, **subject}); self.assertEqual(code, 200, r); self.assertIn("Once, within 5 minutes", r["covers"])
        if op in CC.REVIEWED: self.reviewed[r["confirmation"]] = subject["reviewed"]
        return r["confirmation"]

class Flow(Base):
    def test_01_check_confirm_install_verify_export_review_and_remove(self):
        h = self.plan(); stock = CI.stock_digest(self.root)
        code, r = self.d.post("check", {"plan_hash": h}); self.assertEqual((code, r.get("code")), (409, "check-console"))   # nothing before the console is checked
        ins, _ = self.run_op("inspect"); self.assertTrue(ins["ok"]); self.assertEqual(ins["module"], "absent"); s = self.d.public_console(); self.assertIsNotNone(s); self.assertEqual(s["identity"]["system"], "nes-usa")
        chk, _ = self.run_op("check", plan_hash=h); self.assertTrue(chk["ok"], chk); self.assertFalse(chk["already"])
        code, r = self.d.post("install", {"plan_hash": h}); self.assertEqual((code, r.get("code")), (403, "not-confirmed"))   # a write needs its confirmation
        tok = self.confirm("install", plan_hash=h)
        res, p = self.run_op("install", plan_hash=h, confirmation=tok); self.assertTrue(res["ok"], res); self.assertEqual(res["result"], "installed"); self.assertTrue(res["simulated"])
        self.assertTrue(any(e.get("stage") == "stage" for e in p["events"])); self.assertEqual(boot_state(self.root), f"ccs:{res['copy']}")
        code, r = self.d.post("install", {"plan_hash": h, "confirmation": tok}); self.assertEqual(code, 403)   # used up
        code, r = self.d.post("confirm", {"operation": "update", "plan_hash": h}); self.assertEqual((code, r.get("code")), (409, "check-console"))   # written since the check
        v, _ = self.run_op("verify", plan_hash=h); self.assertTrue(v["verified"], v)
        wr(os.path.join(self.root, "var/lib/ccs/data/saves/ab/slot1.ccsstate"), os.urandom(1_200_000))
        x, _ = self.run_op("export"); self.assertEqual(x["status"], "complete", x); self.assertTrue(os.path.isfile(os.path.join(self.wroot, "exports", x["folder"], "data/saves/ab/slot1.ccsstate")))
        self.run_op("inspect"); rv, _ = self.run_op("uninstall-review"); self.assertTrue(rv["ok"], rv)
        tok = self.confirm("uninstall", review=rv["hash"]); u, _ = self.run_op("uninstall", review=rv["hash"], confirmation=tok); self.assertTrue(u["ok"], u)
        self.assertEqual(boot_state(self.root), "nintendo"); self.assertEqual(CI.stock_digest(self.root), stock)
        self.assertTrue(os.path.isfile(os.path.join(self.root, "var/lib/ccs/data/saves/ab/slot1.ccsstate")))   # saves kept
        recs = read_home_records(os.path.join(self.wroot, "records"), None)
        self.assertTrue({"inspect", "check", "install", "verify", "export", "uninstall-review", "uninstall"} <= {o.get("kind") for o in recs["operations"]}, [o.get("kind") for o in recs["operations"]])
        self.assertTrue(all(o.get("simulated") is True for o in recs["operations"]))

    def test_02_a_lost_connection_stops_and_recovery_is_its_own_confirmed_operation(self):
        h = self.plan(); before = tree(self.root); self.run_op("inspect"); self.faults = {"after": 14}
        res, _ = self.run_op("install", plan_hash=h, confirmation=self.confirm("install", plan_hash=h)); self.assertEqual(res["result"], "stopped", res); self.assertIsNone(res["rolled_back"])
        self.assertNotEqual(changes(before, tree(self.root)), []); self.faults = {}
        self.run_op("inspect"); rr, _ = self.run_op("recover-review"); self.assertEqual(len(rr["attempts"]), 1); a = rr["attempts"][0]; self.assertTrue(a["recoverable"], a)
        code, r = self.d.post("recover", {"attempt": a["attempt"]}); self.assertEqual(code, 403)
        rec, _ = self.run_op("recover", attempt=a["attempt"], confirmation=self.confirm("recover", attempt=a["attempt"])); self.assertEqual(rec["result"], "rolled-back", rec)
        self.assertEqual(changes(before, tree(self.root)), [])

class TaskDetails(Base):
    """Task Details (console_tasks.py) from the same consumer flow: an install and a verification each leave a record with the versions, the
    console (by its short code, never its identifier), the confirmation, the plan's games with the exact file prepared for each, the review,
    each game's stage (read back after the install), the outcome and the connection repairs made meanwhile; Save Task Details writes it"""
    def test_30_install_and_verify_records_and_the_saved_file(self):
        import console_tasks as ctk
        from test_ccs_install import games_package, game_rom
        ctk.TASK_DIR = os.path.join(self.t, "tasks"); ctk.CONNECTION.clear(); ctk._SEQ.update(next=1, taken=0)
        r1, r2 = game_rom(11), game_rom(12)
        self.pkg = games_package(os.path.join(self.t, "staged-games"), "tg", [("file", "p_" + hashlib.sha256(r1[16:]).hexdigest()[:16], "First Test Game", r1),
                                                                             ("file", "p_" + hashlib.sha256(r2[16:]).hexdigest()[:16], "Second Test Game", r2),
                                                                             ("builtin", "b1", "Built-in", "CLV-H-AAAAA")])
        self.d.tasks = ctk; self.d.plans = os.path.join(self.wroot, "plans", "home")
        h = self.plan(); self.run_op("inspect")
        ctk.note_connection({"repair": "BindMicrosoftRndis", "outcome": "verified", "verified": True, "instance": r"USB\VID_04E8&PID_6863\SECRET"})
        code, r = self.d.post("install", {"plan_hash": h, "confirmation": self.confirm("install", plan_hash=h)}); self.assertEqual(code, 200, r); self.assertTrue(r["task"])
        self.wait(r["run"]); tid = r["task"]
        for _ in range(100):
            if ctk.get(tid)["state"] != "running": break
            time.sleep(0.05)
        t = ctk.get(tid)
        self.assertEqual((t["operation"], t["state"], t["outcome"]["result"], t["outcome"]["verified"]), ("install", "done", "installed", True))
        self.assertTrue(t["confirmation"]["confirmed"]); self.assertTrue(t["confirmation"]["backup"]["ok"]); self.assertEqual(t["console"]["model"], "nes-classic-edition")
        self.assertEqual(t["versions"]["console_engine"], __import__("console_engine").ENGINE_VERSION)
        g = {x["title"]: x for x in t["games"]}
        self.assertEqual(g["First Test Game"]["prepared"]["sha256"], hashlib.sha256(r1).hexdigest()); self.assertEqual(g["First Test Game"]["prepared"]["bytes"], len(r1))
        self.assertEqual(g["First Test Game"]["delivered"]["stage"], "read back"); self.assertEqual(g["Second Test Game"]["delivered"]["stage"], "read back")
        self.assertEqual(g["Built-in"]["kind"], "builtin"); self.assertNotIn("delivered", g["Built-in"])
        self.assertEqual(t["review"]["count"]["added"], 3)
        self.assertEqual([e["repair"] for e in t["connection"]], ["BindMicrosoftRndis"]); self.assertNotIn("SECRET", json.dumps(t), "no device identifier is kept")
        self.assertNotIn("sim-", json.dumps(t), "the console's identifier is never kept, only its short code")
        v, _ = self.run_op("verify", plan_hash=h); self.assertTrue(v["verified"])
        lst = ctk.listing(); self.assertEqual([x["operation"] for x in lst[:2]], ["verify", "install"])
        tv = ctk.get(lst[0]["id"]); self.assertEqual({x["delivered"]["stage"] for x in tv["games"] if x.get("prepared")}, {"read back"}); self.assertFalse(tv["confirmation"]["confirmed"])
        self.assertEqual(tv["connection"], [], "a repair belongs to the first task after it, once")
        out = os.path.join(self.t, "saved.json"); e = ctk.export(tid, out); doc = json.loads(rd(out))
        self.assertEqual(doc["id"], tid); self.assertTrue(any("read back" in l for l in doc["summary"])); self.assertNotIn(self.t.replace("\\", "/"), json.dumps(doc).replace("\\\\", "/"))
        self.assertGreater(e["bytes"], 500)
        # an operation that ends without a result: every game's stage is unknown, never assumed delivered
        t4 = ctk.begin("install", CI.load_plan(os.path.join(self.d.plans, f"plan-{h}.json")), {"device": "sim-x", "identity": {}}, True, {"ok": True}, h)
        ctk.finish(t4, {"event": "error", "text": "the worker stopped answering"}); t4 = ctk.get(t4)
        self.assertEqual(t4["state"], "failed"); self.assertEqual({x["delivered"]["stage"] for x in t4["games"] if x.get("prepared")}, {"unknown"})
        # a stopped install that was undone: not delivered
        t5 = ctk.begin("install", CI.load_plan(os.path.join(self.d.plans, f"plan-{h}.json")), {"device": "sim-x", "identity": {}}, True, {"ok": True}, h)
        ctk.finish(t5, {"event": "result", "result": {"ok": False, "result": "stopped", "why": "lost", "rolled_back": {"ok": True}}}); t5 = ctk.get(t5)
        self.assertEqual({x["delivered"]["stage"] for x in t5["games"] if x.get("prepared")}, {"not delivered"})

    def test_31_tasks_started_in_the_same_second_list_newest_first(self):
        """tasks started within one second list by their start order (newest first), whatever their ids' random part; a record made
        before the start order was kept still lists by its start time"""
        import console_tasks as ctk
        ctk.TASK_DIR = os.path.join(self.t, "tasks"); os.makedirs(ctk.TASK_DIR)
        def put(tid, op, started, order=None):
            t = {"schema": ctk.SCHEMA, "id": tid, "operation": op, "started": started}
            if order is not None: t["order"] = order
            with open(os.path.join(ctk.TASK_DIR, tid + ".json"), "w", encoding="utf-8") as f: json.dump(t, f)
        put("20261204T101010Z-ffffffff", "install", "2026-12-04T10:10:10Z", 100)   # (its random part sorts after the later task's)
        put("20261204T101010Z-00000000", "verify", "2026-12-04T10:10:10Z", 200)
        put("20261204T090000Z-aaaaaaaa", "update", "2026-12-04T09:00:00Z")
        self.assertEqual([x["operation"] for x in ctk.listing()], ["verify", "install", "update"])

class Binding(Base):
    def test_10_another_console_answering_changes_nothing(self):
        h = self.plan(); self.run_op("inspect"); tok = self.confirm("install", plan_hash=h)
        p = os.path.join(self.root, "console.json"); info = json.loads(rd(p)); info["hwid"] = "sim-ANOTHER"; wr(p, json.dumps(info)); before = tree(self.root)
        res, _ = self.run_op("install", plan_hash=h, confirmation=tok); self.assertEqual(res["result"], "refused", res); self.assertIn("not the console that was checked", res["why"])
        self.assertEqual(changes(before, tree(self.root)), [])

    def test_11_an_old_check_a_new_check_and_wrong_confirmations(self):
        h = self.plan(); self.run_op("inspect"); tok = self.confirm("install", plan_hash=h)
        code, r = self.d.post("install", {"plan_hash": "0" * 64, "confirmation": tok}); self.assertEqual((code, r["code"]), (403, "mismatch"))   # another plan
        tok = self.confirm("install", plan_hash=h); code, r = self.d.post("update", {"plan_hash": h, "confirmation": tok}); self.assertEqual((code, r["code"]), (403, "mismatch"))   # another operation
        tok = self.confirm("install", plan_hash=h); self.run_op("inspect")   # a new check voids it
        code, r = self.d.post("install", {"plan_hash": h, "confirmation": tok}); self.assertEqual((code, r["code"]), (403, "not-confirmed"))
        tok = self.confirm("install", plan_hash=h); self.clock.t += 301
        code, r = self.d.post("install", {"plan_hash": h, "confirmation": tok}); self.assertEqual((code, r["code"]), (403, "expired"))
        self.clock.t += 600; code, r = self.d.post("confirm", {"operation": "install", "plan_hash": h}); self.assertEqual((code, r["code"]), (409, "check-console"))
        self.assertEqual(boot_state(self.root), "nintendo")

    def test_12_an_unsupported_model_is_never_a_checked_console(self):
        for prof in ("sfc-jpn", "region-mismatch", "model-mismatch", "no-model", "data-elsewhere"):
            with self.subTest(prof):
                CI.make_stand_in(os.path.join(self.t, prof), prof); self.root = os.path.join(self.t, prof); before = tree(self.root)
                ins, _ = self.run_op("inspect"); self.assertFalse(ins["ok"], ins); self.assertIsNone(self.d.public_console())
                code, r = self.d.post("confirm", {"operation": "install", "plan_hash": self.plan()}); self.assertEqual(code, 409)
                self.assertEqual(changes(before, tree(self.root)), [])

    def test_12b_a_european_nes_classic_is_checked_and_installed_on_as_an_nes_classic(self):
        # an NES Classic whose software names REGION EUR (hakchi's nes-eur): the same model, the same checks and the same change as a North
        # American one
        prof = "nes-eur"; CI.make_stand_in(os.path.join(self.t, prof), prof); self.root = os.path.join(self.t, prof)
        ins, _ = self.run_op("inspect"); self.assertTrue(ins["ok"], ins); s = self.d.public_console()
        self.assertEqual((s["identity"]["model"], s["identity"]["system"], s["identity"]["region"]), ("nes-classic-edition", "nes-eur", "EUR")); self.assertTrue(s["label"].startswith("NES Classic Edition ("), s["label"])
        h = self.plan(); res, _ = self.run_op("install", plan_hash=h, confirmation=self.confirm("install", plan_hash=h)); self.assertEqual(res["result"], "installed", res)

    def test_13_a_super_nes_classic_is_checked_as_one_and_its_change_follows_its_models_capability(self):
        # a North American Super NES Classic with hakchi: checked as that model (its own software's board and region); installing CCS HOME
        # on it needs the platform registry's snes-classic-addons capability and the storage specification's room for its saves: while
        # either is missing the run is refused before any change, with that reason
        import platform_ids
        from console_engine import storage_model as SM
        room = SM.SPEC["policies"]["saves_allowance_bytes"].get("snes-classic-edition") is not None
        for prof in ("snes-usa", "snes-eur"):
            with self.subTest(prof):
                CI.make_stand_in(os.path.join(self.t, prof), prof); self.root = os.path.join(self.t, prof); before = tree(self.root)
                ins, _ = self.run_op("inspect"); self.assertTrue(ins["ok"], ins); s = self.d.public_console()
                self.assertEqual((s["identity"]["model"], s["identity"]["system"]), ("snes-classic-edition", prof)); self.assertTrue(s["label"].startswith("Super NES Classic Edition ("), s["label"])
                h = self.plan(); res, _ = self.run_op("install", plan_hash=h, confirmation=self.confirm("install", plan_hash=h))
                cap = platform_ids.allowed("capability", "snes-classic-addons")
                if cap and room: self.assertEqual(res["result"], "installed", res)
                else:
                    self.assertEqual((res["ok"], res["result"]), (False, "refused"), res)
                    self.assertIn("Super NES Classic Edition" if not cap else "room needed on the console cannot be confirmed", res["why"])
                    self.assertEqual(changes(before, tree(self.root)), [], "nothing on the console changed")
                ex, _ = self.run_op("inspect"); self.assertTrue(ex["ok"])

class Lifetime(Base):
    def test_20_one_operation_at_a_time_and_a_cancel_before_the_switch(self):
        big = make_package(os.path.join(self.t, "big"), tag="big", extra={f"roms/{i:02x}" + "cd" * 31 + ".nes": os.urandom(400_000) for i in range(60)})
        shutil.rmtree(self.pkg); shutil.copytree(big, self.pkg); h = self.plan(); self.run_op("inspect")
        code, r = self.d.post("install", {"plan_hash": h, "confirmation": self.confirm("install", plan_hash=h)}); self.assertEqual(code, 200); rid = r["run"]
        code2, r2 = self.d.post("verify", {"plan_hash": h}); self.assertEqual((code2, r2.get("code")), (409, "busy"))
        time.sleep(0.2); self.assertEqual(self.d.post("cancel", {"run": rid})[0], 200)
        res = self.wait(rid)["result"]["result"]; self.assertEqual(res["result"], "cancelled", res); self.assertEqual(res["switched"], "no"); self.assertEqual(boot_state(self.root), "nintendo")

    def test_22_the_reviews_storage_read_gives_way_to_the_next_operation_and_never_overlaps_it(self):
        h = self.plan(); self.run_op("inspect"); self.run_op("check", plan_hash=h)
        lay, _ = self.run_op("storage", identity_only=True); self.assertEqual(set(lay) - {"simulated"}, {"schema", "ok", "sig"})   # identity only (the stand-in's answer says it is one)
        full, _ = self.run_op("storage"); self.assertEqual(full["sig"], lay["sig"]); self.assertIn("builtin", full)
        for op, body in (("check", {"plan_hash": h}), ("confirm", {"operation": "install", "plan_hash": h, "reviewed": self.review(h)})):
            self.faults = {"storage_delay": 1.5}   # each of the console's storage answers takes this long
            code, r = self.d.post("storage", {}); self.assertEqual(code, 200, r); rid = r["run"]
            time.sleep(0.4); self.faults = {}
            t0 = time.monotonic(); code, r = self.d.post(op, body); waited = time.monotonic() - t0
            self.assertEqual(code, 200, (op, r)); self.assertLess(waited, console_home.STORAGE_YIELD, op)   # it waited for the read's current answer, not a fixed time
            self.assertTrue(console_runs.poll(rid, 0)["done"], op)   # the read had ended before this operation was admitted
            if op == "check": self.wait(r["run"])

    def test_21_a_plan_whose_package_changed_is_obsolete(self):
        h = self.plan(); self.run_op("inspect"); tok = self.confirm("install", plan_hash=h)
        man = os.path.join(self.pkg, "MANIFEST.json"); m = json.loads(rd(man)); m["label"] = "changed"; wr(man, json.dumps(m))
        code, r = self.d.post("install", {"plan_hash": h, "confirmation": tok}); self.assertEqual(code, 200); p = self.wait(r["run"])
        self.assertEqual(p["result"]["code"], "plan-obsolete"); self.assertEqual(boot_state(self.root), "nintendo")

class HeldAdmission(Base):
    """the review's backup admission (backup-status) serves the Install of exactly its plan on exactly its console, once: the backups are
    verified for the review and not again by the app before that Install (the run's own worker checks the admission itself). A new check of
    the same console keeps it, as the Install checks the console first; another console, another plan or operation, a used admission or a
    backup task drops it, and it lasts HELD_TTL. A backup never starts while a verification runs, and nothing is verified while a backup is
    being made"""
    def status(self, h, op="install"):
        code, r = self.d.post("backup-status", {"operation": op, "plan_hash": h}); self.assertEqual(code, 200, r); self.assertTrue(r["backup"]["ok"], r); return r
    def install_confirmation(self, h, op="install", subject=None):
        """the Install's own steps after the review: the console and the plan checked again, then its confirmation (for subject: another plan)"""
        self.run_op("inspect"); rvw = self.review(h)
        code, r = self.d.post("confirm", {"operation": op, "plan_hash": subject or h, "reviewed": rvw}); self.assertEqual(code, 200, r)
        self.reviewed[r["confirmation"]] = rvw; return r

    def test_40_the_review_and_its_install_verify_the_backups_once(self):
        h = self.plan(); self.run_op("inspect"); self.review(h); self.status(h); self.assertEqual(len(self.admitted), 1)
        r = self.install_confirmation(h); self.assertEqual(r["admission"], "held", r); self.assertEqual(len(self.admitted), 1, "the confirmation verifies nothing")
        res, _ = self.run_op("install", plan_hash=h, confirmation=r["confirmation"]); self.assertEqual(res["result"], "installed", res)
        self.assertEqual(len(self.admitted), 1, self.admitted); self.assertIsNone(self.d.held)

    def test_41_it_is_used_once_whatever_happens_next(self):
        h = self.plan(); self.run_op("inspect"); self.review(h); self.status(h); r = self.install_confirmation(h)
        code, x = self.d.post("install", {"plan_hash": h, "confirmation": "0" * 32}); self.assertEqual(code, 403, x)   # refused after the admission was taken
        self.assertIsNone(self.d.held); self.assertEqual(len(self.admitted), 1)
        res, _ = self.run_op("install", plan_hash=h, confirmation=r["confirmation"]); self.assertEqual(res["result"], "installed", res)
        self.assertEqual(len(self.admitted), 2, "a new admission: verified again")

    def test_42_only_for_its_own_plan_operation_and_console_and_only_while_fresh(self):
        h = self.plan(); self.run_op("inspect"); self.review(h)
        self.status(h); self.assertEqual(self.install_confirmation(h, subject="1" * 64)["admission"], "verify")   # another plan
        self.status(h); self.assertEqual(self.install_confirmation(h, op="update")["admission"], "verify")   # another operation
        self.status(h); self.clock.t += console_home.HELD_TTL + 1; self.assertEqual(self.install_confirmation(h)["admission"], "verify")   # too old
        self.status(h); p = os.path.join(self.root, "console.json"); info = json.loads(rd(p)); real = info["hwid"]
        info["hwid"] = "sim-ANOTHER"; wr(p, json.dumps(info)); self.run_op("inspect"); self.assertIsNone(self.d.held, "another console drops it")
        info["hwid"] = real; wr(p, json.dumps(info)); self.assertEqual(self.install_confirmation(h)["admission"], "verify")   # and it stays dropped
        self.status(h); self.assertEqual(self.install_confirmation(h)["admission"], "held")   # the same console checked again keeps it

    def test_43_a_backup_and_a_verification_never_overlap(self):
        h = self.plan(); self.run_op("inspect"); self.review(h)
        gate_in, gate_out, started = threading.Event(), threading.Event(), []
        def slow_admit(hwid, op, subject): self.admitted.append((hwid, op, subject)); gate_in.set(); gate_out.wait(10); return {"ok": True, "ticket": "0" * 32}
        self.d.admit = slow_admit; out = {}
        th = threading.Thread(target=lambda: out.update(r=self.d.post("backup-status", {"operation": "install", "plan_hash": h}))); th.start()
        self.assertTrue(gate_in.wait(10))
        with unittest.mock.patch.object(console_home.backup_task, "start", lambda *a, **k: started.append(a) or {"ok": True, "task": "t"}):
            code, r = self.d.post("backup-start", {"mode": "backup"}); self.assertEqual((code, r.get("code")), (409, "busy"), r)
            self.assertEqual(r["error"], console_home.VERIFY_BUSY["error"]); self.assertEqual(started, [], "no backup beside a verification")
            gate_out.set(); th.join(10); self.assertEqual(out["r"][0], 200, out)
            self.assertIsNotNone(self.d.held); code, r = self.d.post("backup-start", {"mode": "backup"}); self.assertEqual(code, 200, r); self.assertEqual(len(started), 1)
            self.assertIsNone(self.d.held, "a review made after this backup asks again")
        c = self.install_confirmation(h); n = len(self.admitted)
        with unittest.mock.patch.object(console_home.backup_task, "owns_console", lambda: True):   # a backup is being made from here
            code, r = self.d.post("backup-status", {"operation": "install", "plan_hash": h}); self.assertEqual((code, r["error"]), (409, console_home.BACKUP_BUSY["error"]))
            code, r = self.d.post("install", {"plan_hash": h, "confirmation": c["confirmation"]}); self.assertEqual((code, r["error"]), (409, console_home.BACKUP_BUSY["error"]))
        self.assertEqual(len(self.admitted), n, "nothing verified while a backup is made")

class Records(unittest.TestCase):
    def test_50_the_same_record_and_plan_written_at_the_same_moment_by_several_writers(self):
        """two plan requests with the same choices (Back and Next again in Practice) write the same record and the same plan file at once:
        each writer has its own temporary file, so no rename takes another writer's file away, and nothing temporary is left"""
        t = tempfile.mkdtemp(prefix="ccs-records-", dir=_T); w = Worker(os.path.join(t, "root"), out=io.StringIO()); plans = os.path.join(t, "plans")
        plan = {"schema": "test", "hash": "ab" * 32, "files": list(range(200))}; errors = []; go = threading.Event()
        def writer(n):
            go.wait()
            try:
                for i in range(40):
                    w._write_record("last-plan.json", {"writer": n, "i": i}); CI.save_plan(plan, plans)
            except Exception as e: errors.append(repr(e))
        ts = [threading.Thread(target=writer, args=(n,)) for n in range(6)]
        for x in ts: x.start()
        go.set()
        for x in ts: x.join(120)
        self.assertEqual(errors, [])
        with open(os.path.join(w.records, "last-plan.json"), encoding="utf-8") as f: self.assertEqual(sorted(json.load(f)), ["i", "writer"])
        self.assertEqual(os.listdir(plans), ["plan-" + "ab" * 32 + ".json"])
        self.assertEqual([n for n in os.listdir(w.records) if n.endswith(".tmp")], [])
        shutil.rmtree(t, ignore_errors=True)

class Gates(unittest.TestCase):
    def test_30_the_apps_dispatcher_asks_the_gate_in_code_and_a_closed_tier_refuses_before_any_worker(self):
        self.assertTrue(gate.PHYSICAL_INSPECT_ENABLED and gate.PHYSICAL_WRITE_ENABLED, "both tiers are open in this version")
        self.assertIs(console_home.DISPATCH.allowed, gate.allowed); self.assertIs(console_home.DISPATCH.conf, CC.BACKEND); self.assertIsNone(console_home.DISPATCH.spawn)
        self.assertIs(console_home.DISPATCH.admit, console_home.backup_admission.admit, "the app's own: the shared backup validation")
        spawned = []; d = console_home.Dispatcher(allowed=lambda t: False, spawn=lambda: spawned.append(1))   # a build whose tiers are closed
        for op in ("inspect", "check", "verify", "export", "uninstall-review", "recover-review", "storage", "install", "update", "uninstall", "recover", "confirm"):
            code, r = d.post(op, {"operation": "install", "plan_hash": "a" * 64, "confirmation": "x", "review": "b" * 64, "attempt": "c" * 8, "device": "sim-0001"})
            self.assertEqual((code, r.get("code")), (403, "physical-disabled"), (op, r))
        self.assertEqual(spawned, [])
        w = Worker(os.path.join(_T, "closed-worker"), out=io.StringIO(), allowed=lambda t: False, console_factory=lambda *a: self.fail("a closed tier opened a session"))
        for cmd in ("home-inspect", "home-check", "home-execute", "home-verify", "home-uninstall-review", "home-uninstall", "home-recover-review", "home-recover", "home-export-console", "home-storage"):
            w.out = io.StringIO(); w.handle(json.dumps({"v": 1, "id": "x", "cmd": cmd, "args": {"plan_hash": "a" * 64, "device": "sim-0001", "review": "b" * 64, "attempt": "c" * 8}}))
            self.assertEqual(json.loads(w.out.getvalue())["code"], "physical-disabled", cmd)

if __name__ == "__main__":
    try: unittest.main(verbosity=2)
    finally: shutil.rmtree(_T, ignore_errors=True)
