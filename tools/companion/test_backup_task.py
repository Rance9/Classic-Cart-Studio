"""Back Up Console and Set Up This Console from Install on Console (backup_task.py): where the backup goes, read and saved as CCS Console
Workbench reads and writes its own settings (Records.cs Settings.Load), the two folders chosen on their own, and the task: this PC's USB
driver, the console in recovery mode, then the Workbench engine run headless (--backup-worker) for exactly the checked console.
Temporary files only; the worker is a small stand-in program that answers as the engine's worker protocol does.
    python test_backup_task.py"""
from __future__ import annotations
import json, os, shutil, string, subprocess, sys, tempfile, time, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [HERE, os.path.join(os.path.dirname(HERE), "rom-pipeline")]
T = tempfile.mkdtemp(prefix="ccs-backup-task-")
os.environ["CCS_WORKBENCH_SETTINGS"] = os.path.join(T, "settings.json"); os.environ["CCS_STUDIO_DATA"] = os.path.join(T, "data")
import backup_task as bt   # noqa: E402
bt._documents = lambda: os.path.join(T, "Documents")   # never this PC's own Documents folder
bt.POLL = 0.05

MISSING = next(L for L in reversed(string.ascii_uppercase) if not os.path.exists(L + ":\\")) + ":\\"
HWID, OTHER = "0461aaaa881800001e6700006c118000", "0461bbbb881800001e6700006c118000"
KEY, OTHER_KEY = bt.console_key(HWID), bt.console_key(OTHER)

# the stand-in worker: its first line is the request; then it plays the scenario (send an event, or wait for a command); after the
# scenario it waits as the engine's AfterOperation does (finish: "finished"; quit or the end of input: it ends)
WORKER = os.path.join(T, "worker.py")
with open(WORKER, "w", encoding="utf-8") as f:
    f.write(r'''import json, os, sys
sc = json.load(open(os.environ["FAKE_SCENARIO"], encoding="utf-8"))
log = open(os.environ["FAKE_LOG"], "a", encoding="utf-8")
log.write(json.dumps({"args": sys.argv[1:]}) + "\n"); log.flush()
def send(o): sys.stdout.write(json.dumps(o) + "\n"); sys.stdout.flush()
def recv():
    line = sys.stdin.readline()
    if not line: return None
    o = json.loads(line); log.write(json.dumps({"got": o}) + "\n"); log.flush(); return o
recv()
for st in sc:
    if "send" in st: send(st["send"])
    elif "wait" in st:
        while True:
            o = recv()
            if o is None: sys.exit(0)
            if o.get("cmd") == st["wait"]: break
    elif "exit" in st: sys.exit(st["exit"])
while True:
    o = recv()
    if o is None or o.get("cmd") == "quit": break
    if o.get("cmd") == "finish": send({"event": "finished", "restarting": True}); break
''')
_popen = subprocess.Popen
def popen(args, **kw):   # the Workbench program's place, with the stand-in in it
    return _popen([sys.executable, "-I", WORKER] + list(args[1:]), **kw)
bt.subprocess.Popen = popen
os.environ["CCS_WORKBENCH_EXE"] = sys.executable


def saved():
    with open(os.environ["CCS_WORKBENCH_SETTINGS"], encoding="utf-8") as f: return json.load(f)

def settings(d):
    with open(os.environ["CCS_WORKBENCH_SETTINGS"], "w", encoding="utf-8") as f: json.dump(d, f)

def wait(tid, pred, secs=15.0):
    end = time.time() + secs
    while time.time() < end:
        s = bt.status(tid)
        if pred(s): return s
        time.sleep(0.03)
    raise AssertionError("never reached: " + json.dumps(bt.status(tid)))


class Destination(unittest.TestCase):
    def test_10_as_the_workbench_reads_its_settings(self):
        default = os.path.join(bt._documents(), "CCS Console Backups")
        settings({"primary_folder": T}); d = bt.destination()
        self.assertEqual((d["primary"], d["primary_state"], d["archive"], d["archive_from"]), (T, "ready", os.path.join(default, "Second Copy"), "default"))
        settings({"primary_folder": T, "archive_folder": ""}); d = bt.destination(); self.assertIsNone(d["archive"]); self.assertTrue(d["archive_off"] and d["archive_usable"])
        settings({"primary_folder": "relative\\folder", "archive_folder": os.path.join(T, "copies")})
        d = bt.destination(); self.assertEqual((d["primary"], d["primary_from"], d["archive"], d["archive_state"]), (default, "default", os.path.join(T, "copies"), "saved-missing"))

    def test_15_saved_folders_that_are_gone_are_not_made_again(self):
        default = os.path.join(bt._documents(), "CCS Console Backups"); os.makedirs(bt._documents(), exist_ok=True)
        settings({"primary_folder": default, "archive_folder": os.path.join(default, "Second Copy")}); d = bt.destination()
        self.assertEqual((d["primary_state"], d["usable"], d["archive_state"], d["archive_usable"]), ("saved-missing", False, "saved-missing", False))
        r = bt.start("backup", key=KEY, model="nes-classic-edition"); self.assertEqual((r["ok"], r["code"]), (False, "bad-folder"))
        os.remove(os.environ["CCS_WORKBENCH_SETTINGS"]); d = bt.destination()   # nothing saved yet: the defaults are made when the backup is saved
        self.assertEqual((d["primary"], d["primary_state"], d["primary_from"], d["usable"], d["archive_state"]), (default, "new", "default", True, "new"))

    def test_20_each_folder_chosen_on_its_own_and_saved(self):
        settings({"primary_folder": MISSING + "CCS Console Backups", "archive_folder": os.path.join(T, "copies"), "keep": {"x": 1}})
        d = bt.destination(); self.assertEqual((d["primary_state"], d["usable"]), ("saved-missing", False))
        self.assertFalse(bt.choose("primary", MISSING + "Other")["ok"]); self.assertFalse(bt.choose("primary", "not a full path")["ok"]); self.assertFalse(bt.choose("other", T)["ok"])
        os.makedirs(os.path.join(T, "main"), exist_ok=True)
        r = bt.choose("primary", os.path.join(T, "main")); self.assertTrue(r["ok"], r); self.assertEqual(r["saved"], "primary")
        s = saved()
        self.assertEqual((s["primary_folder"], s["archive_folder"], s["keep"]), (os.path.join(T, "main"), os.path.join(T, "copies"), {"x": 1}))   # the other entries stay
        r = bt.choose("archive", os.path.join(T, "main")); self.assertEqual((r["ok"], r["code"]), (False, "same-folder"))   # never the other folder
        r = bt.choose("archive", os.path.join(T, "second")); self.assertTrue(r["ok"]); d = r["destination"]   # a new folder the person chose: made now
        self.assertEqual((d["archive"], d["archive_state"], d["archive_usable"]), (os.path.join(T, "second"), "ready", True))
        os.rmdir(os.path.join(T, "second")); d = bt.destination()   # later gone: never made again without a new choice
        self.assertEqual((d["archive_state"], d["archive_usable"]), ("saved-missing", False)); self.assertFalse(os.path.exists(os.path.join(T, "second")))

    def test_25_defaults_named_when_the_primary_folder_is_chosen(self):
        if os.path.exists(os.environ["CCS_WORKBENCH_SETTINGS"]): os.remove(os.environ["CCS_WORKBENCH_SETTINGS"])
        os.makedirs(os.path.join(T, "main"), exist_ok=True); r = bt.choose("primary", os.path.join(T, "main")); self.assertTrue(r["ok"])
        s = saved()
        self.assertEqual(s["archive_folder"], os.path.join(bt._documents(), "CCS Console Backups", "Second Copy"))   # the second copy stays where it was

    def test_27_settings_that_cannot_be_read_now_are_never_replaced(self):
        p = os.environ["CCS_WORKBENCH_SETTINGS"]
        if os.path.exists(p): os.remove(p)
        self.assertEqual(bt.settings_read(), ({}, True))   # no file yet: a change may make one
        with open(p, "w", encoding="utf-8") as f: f.write('{"primary_folder": "half wr')   # the Workbench in the middle of writing it
        self.assertEqual(bt.settings_read(), ({}, False))
        os.makedirs(os.path.join(T, "main"), exist_ok=True); r = bt.choose("primary", os.path.join(T, "main"))
        self.assertEqual((r["ok"], r["code"]), (False, "settings"))
        with open(p, encoding="utf-8") as f: self.assertEqual(f.read(), '{"primary_folder": "half wr')   # left exactly as it was

    def test_28_the_suggested_name_uses_the_console_name(self):
        n = bt.suggested_name("nes-classic-edition", KEY, "Living Room NES")
        self.assertRegex(n, r"^Living Room NES Backup \d{4}-\d{2}-\d{2} \d{4}$")
        self.assertRegex(bt.suggested_name("nes-classic-edition", KEY), r"^NES Classic Backup \d{4}-\d{2}-\d{2} \d{4} \(console " + KEY[:8] + r"\)$")


class Task(unittest.TestCase):
    def setUp(self):
        bt.end(); deadline = time.time() + 10
        while bt._busy() and time.time() < deadline: time.sleep(0.05)
        os.makedirs(os.path.join(T, "main"), exist_ok=True); os.makedirs(os.path.join(T, "copy"), exist_ok=True)
        settings({"primary_folder": os.path.join(T, "main"), "archive_folder": os.path.join(T, "copy")})
        self.n = 0; self.new_log()
        self.looks = ["NotConnected", "Ready", "FelReady"]
        bt._look = lambda: {"state": self.looks.pop(0) if len(self.looks) > 1 else self.looks[0], "usable": False, "title": "t", "detail": "d"}
        self.driver = [{"state": "ready"}]; bt.DRIVER = lambda action: self.driver.pop(0) if len(self.driver) > 1 else self.driver[0]

    def new_log(self):   # one log per worker (Windows keeps a file another program has open)
        self.n += 1; self.log = os.path.join(T, f"log-{self.id().rsplit('.', 1)[-1]}-{self.n}.jsonl"); os.environ["FAKE_LOG"] = self.log

    def scenario(self, steps):
        p = os.path.join(T, f"sc-{self.id().rsplit('.', 1)[-1]}.json")
        with open(p, "w", encoding="utf-8") as f: json.dump(steps, f)
        os.environ["FAKE_SCENARIO"] = p

    def worker_log(self):
        try:
            with open(self.log, encoding="utf-8") as f: return [json.loads(x) for x in f]
        except OSError: return []

    def ok_backup(self, key=KEY):
        return [{"send": {"event": "console", "console_tag": key[:8], "console_key": key, "physical_model": "nes-classic-edition", "model": "NES Classic"}},
                {"send": {"event": "backup-name", "usual": "NES Classic Backup"}}, {"wait": "backup-name"},
                {"send": {"event": "progress", "phase": "read", "text": "Reading", "done": 5, "total": 10}},
                {"send": {"event": "result", "operation": "backup", "state": "complete", "primary": "P.zip", "archive": "A.zip", "two_copies": True, "console_key": key, "console_tag": key[:8], "recovery_baseline": True}}]

    def test_30_backup_of_the_checked_console_then_restart(self):
        self.scenario(self.ok_backup())
        r = bt.start("backup", key=KEY, model="nes-classic-edition", name="My backup"); self.assertTrue(r["ok"], r); tid = r["task"]
        self.assertTrue(bt.owns_console())
        r2 = bt.start("backup", key=KEY, model="nes-classic-edition"); self.assertEqual((r2["ok"], r2["code"]), (False, "busy"))   # one at a time
        s = wait(tid, lambda s: s["state"] == "done")
        self.assertEqual((s["result"]["state"], s["result"]["two_copies"], s["console"]["key"], s["usual"]), ("complete", True, KEY, "NES Classic Backup"))
        self.assertTrue(s["alive"]); self.assertTrue(bt.owns_console()); self.assertFalse(s["can_cancel"])
        log = self.worker_log(); args = log[0]["args"]; req = log[1]["got"]
        self.assertEqual(args[:2], ["--backup-worker", "--installed"]); self.assertEqual(args[args.index("--settings") + 1], os.environ["CCS_WORKBENCH_SETTINGS"]); self.assertNotIn("--no-second-copy", args)
        self.assertEqual((req["cmd"], req["console"], req["name"], req["expect_console"], req["expect_model"]), ("backup", "real", "ask", KEY, "nes-classic-edition"))
        self.assertEqual(log[2]["got"], {"cmd": "backup-name", "name": "My backup"})   # the name typed before Start Backup
        self.assertTrue(bt.finish(tid)["ok"]); s = wait(tid, lambda s: s["state"] == "restarted" and not s["alive"])
        self.assertIs(s["restart"]["restarting"], True); self.assertFalse(bt.owns_console())

    def test_35_the_recovery_mode_wait_and_the_driver(self):
        self.looks = ["Ready", "NotConnected", "FelReady"]
        self.driver = [{"state": "setup", "message": "needs a driver"}, {"ok": True}, {"state": "ready"}]
        self.scenario(self.ok_backup()); r = bt.start("backup", key=KEY, model="nes-classic-edition"); tid = r["task"]
        s = wait(tid, lambda s: s["state"] == "driver"); self.assertEqual(s["driver"]["state"], "setup"); self.assertEqual(self.worker_log(), [])   # nothing started yet
        self.assertFalse(bt.driver_again("0" * 16)["ok"]); self.assertTrue(bt.driver_setup(tid)["ok"])
        s = wait(tid, lambda s: s["state"] == "done"); self.assertEqual(s["result"]["state"], "complete")

    def test_40_another_console_is_never_this_reviews_backup(self):
        self.scenario([{"send": {"event": "console", "console_tag": OTHER_KEY[:8], "console_key": OTHER_KEY, "physical_model": "nes-classic-edition", "model": "NES Classic"}},
                       {"wait": "cancel"}, {"send": {"event": "result", "operation": "backup", "state": "complete", "console_key": OTHER_KEY}}])
        r = bt.start("backup", key=KEY, model="nes-classic-edition"); tid = r["task"]
        s = wait(tid, lambda s: s["state"] == "done"); self.assertEqual(s["result"]["state"], "wrong-console")
        self.assertIn({"got": {"cmd": "cancel"}}, self.worker_log())

    def test_45_one_copy_only_when_asked_and_only_for_an_unusable_second_copy(self):
        settings({"primary_folder": os.path.join(T, "main"), "archive_folder": MISSING + "copies"})
        r = bt.start("backup", key=KEY, model="nes-classic-edition"); self.assertEqual((r["ok"], r["code"]), (False, "archive"))
        self.scenario(self.ok_backup()); r = bt.start("backup", key=KEY, model="nes-classic-edition", one_copy=True); self.assertTrue(r["ok"]); tid = r["task"]
        wait(tid, lambda s: s["state"] == "done"); self.assertIn("--no-second-copy", self.worker_log()[0]["args"])
        s = saved(); self.assertEqual(s["archive_folder"], MISSING + "copies")   # the saved choice stays
        bt.end(tid); wait(tid, lambda s: not s["alive"])
        settings({"primary_folder": os.path.join(T, "main"), "archive_folder": os.path.join(T, "copy")}); self.new_log()
        r = bt.start("backup", key=KEY, model="nes-classic-edition", one_copy=True); tid = r["task"]   # both usable: two copies, whatever was sent
        wait(tid, lambda s: s["state"] == "done"); self.assertNotIn("--no-second-copy", self.worker_log()[0]["args"])

    def test_50_cancel_while_waiting_starts_nothing_and_a_worker_that_ends_is_never_verified(self):
        self.looks = ["NotConnected"]; self.scenario(self.ok_backup())
        r = bt.start("backup", key=KEY, model="nes-classic-edition", manual=True); tid = r["task"]; wait(tid, lambda s: s["state"] == "waiting")
        s = bt.cancel(tid); s = wait(tid, lambda s: s["state"] == "canceled"); self.assertFalse(bt.owns_console()); self.assertEqual(self.worker_log(), [])
        self.looks = ["FelReady"]; self.scenario([{"send": {"event": "progress", "phase": "read", "done": 1, "total": 9}}, {"exit": 3}])
        r = bt.start("backup", key=KEY, model="nes-classic-edition"); tid = r["task"]
        s = wait(tid, lambda s: s["final"] and not s["alive"]); self.assertEqual(s["state"], "failed"); self.assertIsNone(s.get("result")); self.assertTrue(s["error"])
        self.assertFalse(bt.status("0" * 16)["ok"]); self.assertFalse(bt.start("backup", key="not a key")["ok"])

    def test_55_the_automatic_start_and_its_manual_fallback(self):
        # a prepared console in its normal mode: the worker is asked for the automatic start first and makes the backup; no recovery-mode wait
        self.looks = ["NotConnected"]; self.scenario([{"send": {"event": "progress", "phase": "entry", "stage": "connect", "text": "Connecting", "done": 0, "total": 0}}] + self.ok_backup())
        r = bt.start("backup", key=KEY, model="nes-classic-edition"); tid = r["task"]
        s = wait(tid, lambda s: s["state"] == "done"); self.assertEqual(s["result"]["state"], "complete"); self.assertIsNone(s["entry"])
        req = self.worker_log()[1]["got"]; self.assertEqual((req["cmd"], req["entry"], req["expect_console"], req["expect_model"]), ("backup", "auto", KEY, "nes-classic-edition"))
        bt.end(tid); wait(tid, lambda s: not s["alive"])
        # the automatic start cannot run (the worker says why; nothing on the console was changed): the recovery-mode steps, then the same backup
        self.new_log(); first = self.log; self.looks = ["NotConnected"]
        self.scenario([{"send": {"event": "result", "operation": "backup", "state": "entry-manual", "reason": "not-prepared", "problem": "Use the steps below."}}, {"exit": 0}])
        r = bt.start("backup", key=KEY, model="nes-classic-edition"); tid = r["task"]
        s = wait(tid, lambda s: s["state"] == "waiting"); self.assertEqual(s["entry"]["reason"], "not-prepared"); self.assertIsNone(s.get("result")); self.assertTrue(s["can_cancel"])
        self.new_log(); self.scenario(self.ok_backup()); self.looks = ["FelReady"]
        s = wait(tid, lambda s: s["state"] == "done"); self.assertEqual(s["result"]["state"], "complete"); self.assertEqual(s["entry"]["reason"], "not-prepared")
        with open(first, encoding="utf-8") as f: self.assertEqual(json.loads(f.readlines()[1])["got"]["entry"], "auto")
        self.assertNotIn("entry", self.worker_log()[1]["got"], "the manual start's worker is asked for the backup in recovery mode only")
        bt.end(tid); wait(tid, lambda s: not s["alive"])
        # a game on the TV: refused as the worker says, never the recovery-mode steps (the game is not ended by them either)
        self.new_log(); self.looks = ["NotConnected"]
        self.scenario([{"send": {"event": "result", "operation": "backup", "state": "entry-refused", "why": "game", "problem": "A game is open."}}, {"exit": 4}])
        r = bt.start("backup", key=KEY, model="nes-classic-edition"); tid = r["task"]
        s = wait(tid, lambda s: s["final"] and not s["alive"]); self.assertEqual((s["state"], s["result"]["state"], s["result"]["why"]), ("done", "entry-refused", "game"))
        self.assertEqual(len([x for x in self.worker_log() if "args" in x]), 1, "one worker: no second start")
        # the person chose the recovery-mode steps, or the console is already in recovery mode: no automatic start
        self.new_log(); self.looks = ["NotConnected"]; self.scenario(self.ok_backup())
        r = bt.start("backup", key=KEY, model="nes-classic-edition", manual=True); tid = r["task"]
        wait(tid, lambda s: s["state"] == "waiting"); self.assertEqual(self.worker_log(), []); bt.cancel(tid); wait(tid, lambda s: s["state"] == "canceled")
        self.new_log(); self.looks = ["FelReady"]; self.scenario(self.ok_backup())
        r = bt.start("backup", key=KEY, model="nes-classic-edition"); tid = r["task"]
        wait(tid, lambda s: s["state"] == "done"); self.assertNotIn("entry", self.worker_log()[1]["got"])
        # Set Up This Console's first backup (a console Classic Cart Studio cannot read yet) keeps its recovery-mode start
        self.new_log(); self.looks = ["NotConnected"]; self.scenario(self.ok_backup())
        r = bt.start("setup-backup"); self.assertTrue(r["ok"], r); tid = r["task"]
        wait(tid, lambda s: s["state"] == "waiting"); self.assertEqual(self.worker_log(), []); bt.cancel(tid); wait(tid, lambda s: s["state"] == "canceled")

    def test_60_set_up_this_console_backup_then_prepare_confirmed(self):
        self.scenario(self.ok_backup())
        r = bt.start("setup-backup"); self.assertTrue(r["ok"]); tid = r["task"]
        s = wait(tid, lambda s: s["state"] == "done"); req = self.worker_log()[1]["got"]; self.assertNotIn("expect_console", req)
        plan = {"state": "original", "text": "x", "steps": ["files", "uboot", "slot68", "kernel"], "digest": "d" * 64, "nonce": "e" * 32}
        self.scenario([{"send": {"event": "progress", "phase": "protect", "done": 0, "total": 0}}, {"send": {"event": "prep-plan", "plan": plan}}, {"wait": "prepare-confirm"},
                       {"send": {"event": "result", "operation": "prepare", "state": "prepared"}}])
        self.new_log(); r = bt.start("prepare"); self.assertTrue(r["ok"], r); pid = r["task"]   # the earlier task's session ends; this one is bound to its console
        s = wait(pid, lambda s: s["state"] == "plan"); self.assertEqual(s["plan"]["steps"], plan["steps"]); self.assertTrue(s["can_cancel"])
        req = self.worker_log()[1]["got"]; self.assertEqual((req["cmd"], req["expect_console"]), ("prepare-plan", KEY))
        self.assertFalse(bt.confirm(pid, "0" * 64, plan["nonce"], s["clock"])["ok"])   # only the plan the person saw
        self.assertEqual(bt.confirm(pid, plan["digest"], plan["nonce"])["code"], "late")   # only with the clock of the state the page saw
        self.assertEqual(bt.confirm(pid, plan["digest"], plan["nonce"], s["clock"] - bt.CONFIRM_WINDOW - 1)["code"], "late")   # and only within the task's window of it
        self.assertEqual(bt.confirm(pid, plan["digest"], plan["nonce"], s["clock"] + 60)["code"], "late")
        s = bt.confirm(pid, plan["digest"], plan["nonce"], bt.status(pid)["clock"]); self.assertTrue(s["ok"]); self.assertFalse(s["can_cancel"])
        self.assertEqual(bt.cancel(pid)["code"], "writing")   # a confirmed preparation is never stopped from here
        s = wait(pid, lambda s: s["state"] == "done"); self.assertTrue(s["result"]["prepared"])
        self.assertEqual(bt.end(pid), {"ok": True}); wait(pid, lambda s: not s["alive"])

    def test_70_prepare_needs_a_backup_first(self):
        r = bt.start("prepare"); self.assertEqual((r["ok"], r["code"]), (False, "check-console"))

    def test_62_a_backup_task_let_go_restarts_the_console(self):
        # the backup program only reads; when its task is let go (a new task, the wizard closed) it is ended by the engine's finish, which
        # restarts the console into its own system, so it never keeps running in the console's memory (quit would leave it running)
        self.scenario(self.ok_backup()); r = bt.start("setup-backup"); tid = r["task"]; wait(tid, lambda s: s["state"] == "done")
        first = self.log; self.new_log(); self.scenario([{"wait": "prepare-confirm"}])
        r = bt.start("prepare"); self.assertTrue(r["ok"], r); pid = r["task"]
        with open(first, encoding="utf-8") as f: got = [json.loads(x).get("got") for x in f]
        self.assertIn({"cmd": "finish"}, got); self.assertNotIn({"cmd": "quit"}, got)   # (the new task started after its restart answer: start waits for it)
        # a preparation's program is only let go (quit): a later attempt finds it running and uses it again
        bt.end(pid); wait(pid, lambda s: not s["alive"])
        self.assertIn({"got": {"cmd": "quit"}}, self.worker_log()); self.assertNotIn({"got": {"cmd": "finish"}}, self.worker_log())
        # Back Up Console's task closed by the wizard: the same restart
        self.new_log(); self.scenario(self.ok_backup()); r = bt.start("backup", key=KEY, model="nes-classic-edition"); tid = r["task"]
        wait(tid, lambda s: s["state"] == "done"); bt.end(tid); s = wait(tid, lambda s: not s["alive"])
        self.assertIn({"got": {"cmd": "finish"}}, self.worker_log()); self.assertIs(s["restart"]["restarting"], True)

    def test_63_a_preparation_that_failed_is_tried_again_for_the_same_console(self):
        # the first backup, then Prepare Console fails before anything is written (the console program could not be sent); Try Again goes
        # on for the same console and model, never "check the console first"
        self.scenario(self.ok_backup()); r = bt.start("setup-backup"); tid = r["task"]; wait(tid, lambda s: s["state"] == "done")
        self.new_log(); self.scenario([{"send": {"event": "result", "operation": "prepare", "state": "failed", "problem": "The console program could not be sent."}}, {"exit": 1}])
        r = bt.start("prepare"); pid = r["task"]; s = wait(pid, lambda s: s["final"] and not s["alive"]); self.assertEqual(s["result"]["state"], "failed")
        self.new_log(); self.scenario([{"wait": "prepare-confirm"}])
        r = bt.start("prepare"); self.assertTrue(r["ok"], r); pid2 = r["task"]; self.assertEqual(bt.status(pid2)["expected_tag"], KEY[:8])
        deadline = time.time() + 10
        while time.time() < deadline and len(self.worker_log()) < 2: time.sleep(0.05)
        req = self.worker_log()[1]["got"]; self.assertEqual((req["cmd"], req["expect_console"], req["expect_model"]), ("prepare-plan", KEY, "nes-classic-edition"))
        bt.end(pid2); wait(pid2, lambda s: not s["alive"])

    def test_65_try_again_after_another_console_keeps_the_backups_model(self):
        # the first backup (an NES Classic), then a Super NES Classic in recovery mode: refused before anything is read. Try Again goes on
        # for the backup's console and model, never the model of the console that was refused, nor a model the page sends
        self.scenario(self.ok_backup()); r = bt.start("setup-backup"); tid = r["task"]; wait(tid, lambda s: s["state"] == "done")
        self.new_log(); self.scenario([{"send": {"event": "console", "console_tag": OTHER_KEY[:8], "console_key": OTHER_KEY, "physical_model": "snes-classic-edition", "model": "SNES Classic"}},
                                       {"wait": "cancel"}, {"send": {"event": "result", "operation": "prepare", "state": "wrong-console", "console_tag": OTHER_KEY[:8]}}, {"exit": 0}])
        r = bt.start("prepare"); pid = r["task"]; s = wait(pid, lambda s: s["final"] and not s["alive"]); self.assertEqual(s["result"]["state"], "wrong-console")
        for kw in ({}, {"key": KEY, "model": "snes-classic-edition"}):
            self.new_log(); self.scenario([{"wait": "prepare-confirm"}])
            r = bt.start("prepare", **kw); self.assertTrue(r["ok"], r); p2 = r["task"]; self.assertEqual(bt.status(p2)["expected_model"], "nes-classic-edition")
            deadline = time.time() + 10
            while time.time() < deadline and len(self.worker_log()) < 2: time.sleep(0.05)
            req = self.worker_log()[1]["got"]; self.assertEqual((req["cmd"], req["expect_console"], req["expect_model"]), ("prepare-plan", KEY, "nes-classic-edition"))
            bt.end(p2); wait(p2, lambda s: not s["alive"])

    def test_64_the_first_backup_is_kept_for_prepare_console(self):
        # a verified first backup is kept beside the app's console files: after a failure, another screen or a restart of the app (no task
        # left), Prepare Console goes on with it once the person chooses it; the model is the backup's own
        bind = os.path.join(os.environ["CCS_STUDIO_DATA"], "console", "setup-binding.json")
        if os.path.exists(bind): os.remove(bind)
        snes = [{"send": {"event": "console", "console_tag": OTHER_KEY[:8], "console_key": OTHER_KEY, "physical_model": "snes-classic-edition", "model": "SNES Classic"}},
                {"send": {"event": "backup-name", "usual": "SNES Classic Backup"}}, {"wait": "backup-name"},
                {"send": {"event": "result", "operation": "backup", "state": "complete-one-copy", "id": "b-snes", "primary": "P.zip", "two_copies": False,
                          "console_key": OTHER_KEY, "console_tag": OTHER_KEY[:8], "recovery_baseline": True}}]
        self.scenario(snes); r = bt.start("setup-backup"); tid = r["task"]; wait(tid, lambda s: s["state"] == "done")
        with open(bind, encoding="utf-8") as f: b = json.load(f)
        self.assertEqual((b["schema"], b["key"], b["model"], b["backup"], b["recovery_baseline"]), ("ccs-setup-binding/1", OTHER_KEY, "snes-classic-edition", "b-snes", True))
        bt.end(tid); wait(tid, lambda s: not s["alive"])
        with bt._lock: bt._task = None   # the app restarted: no task left
        listing = {"event": "result", "operation": "setup-backups", "state": "listed", "backups": [
            {"id": "b-nes", "key": KEY, "tag": KEY[:8], "model": "nes-classic-edition", "name": "NES Classic", "created_utc": "2026-12-21T10:00:00Z", "two_copies": True, "simulated": False},
            {"id": "b-snes", "key": OTHER_KEY, "tag": OTHER_KEY[:8], "model": "snes-classic-edition", "name": "SNES Classic", "created_utc": "2026-12-20T10:00:00Z", "two_copies": False, "simulated": False},
            {"id": "b-sim", "key": "c" * 64, "tag": "cccccccc", "model": "nes-classic-edition", "name": "x", "created_utc": "2026-12-19T10:00:00Z", "two_copies": True, "simulated": True},
            {"id": "b-bad", "key": "short", "model": "nes-classic-edition"}]}
        self.new_log(); self.scenario([{"send": listing}])
        r = bt.setup_backups(); self.assertTrue(r["ok"], r)
        self.assertEqual([x["id"] for x in r["backups"]], ["b-snes", "b-nes"]); self.assertEqual(r["last"], OTHER_KEY)   # the console last set up first; no simulated or bad entries
        self.assertEqual(self.worker_log()[1]["got"], {"cmd": "setup-backups"})
        r = bt.start("prepare", key="not a key"); self.assertEqual((r["ok"], r["code"]), (False, "check-console"))
        self.new_log(); self.scenario([{"send": listing}]); r = bt.start("prepare", key="d" * 64); self.assertEqual((r["ok"], r["code"]), (False, "no-backup"))
        self.new_log(); self.scenario([{"send": listing}]); r = bt.start("prepare", key=OTHER_KEY, model="nes-classic-edition"); self.assertTrue(r["ok"], r)
        self.new_log(); self.scenario([{"wait": "prepare-confirm"}])
        pid = r["task"]; self.assertEqual(bt.status(pid)["expected_tag"], OTHER_KEY[:8])
        log = wait(pid, lambda s: s["alive"]) and None
        deadline = time.time() + 10
        while time.time() < deadline and len(self.worker_log()) < 2: time.sleep(0.05)
        req = self.worker_log()[1]["got"]; self.assertEqual((req["cmd"], req["expect_console"], req.get("expect_model")), ("prepare-plan", OTHER_KEY, "snes-classic-edition"))
        bt.end(pid); wait(pid, lambda s: not s["alive"])
        # the library cannot be listed: nothing starts
        self.new_log(); self.scenario([{"send": {"event": "result", "operation": "setup-backups", "state": "failed", "problem": "Not listed."}}])
        r = bt.start("prepare", key=KEY); self.assertEqual((r["ok"], r["code"]), (False, "list"))

    def test_66_what_the_worker_sees_on_the_usb_while_it_waits(self):
        self.scenario([{"send": {"event": "usb-wait", "mode": "shell", "text": "still running"}}, {"wait": "go"},
                       {"send": {"event": "usb-wait", "mode": "fel", "text": "in recovery mode"}}, {"wait": "go2"},
                       {"send": {"event": "usb-wait", "mode": "nonsense", "text": "x"}}, {"wait": "cancel"},
                       {"send": {"event": "result", "operation": "backup", "state": "canceled"}}])
        r = bt.start("setup-backup"); tid = r["task"]
        s = wait(tid, lambda s: (s.get("usb") or {}).get("mode") == "shell"); self.assertEqual((s["state"], s["usb"]["text"]), ("waiting", "still running"))
        with bt._lock: bt._task.send({"cmd": "go"})
        s = wait(tid, lambda s: (s.get("usb") or {}).get("mode") == "fel"); self.assertEqual(s["state"], "running")
        with bt._lock: bt._task.send({"cmd": "go2"})
        s = wait(tid, lambda s: (s.get("usb") or {}).get("mode") == "other"); self.assertEqual(s["state"], "waiting")
        bt.cancel(tid); wait(tid, lambda s: s["final"])

    def test_68_the_usb_look(self):
        bt.USB_LOOK = lambda: {"seen": "shell", "why": None}
        try:
            self.assertEqual(bt.usb_look(), {"ok": True, "seen": "shell", "why": None})
            bt.USB_LOOK = lambda: {"seen": "nonsense"}; self.assertEqual(bt.usb_look()["seen"], "other")
            self.looks = ["FelReady"]; self.scenario([{"wait": "cancel"}, {"send": {"event": "result", "operation": "backup", "state": "canceled"}}])
            r = bt.start("setup-backup"); tid = r["task"]; wait(tid, lambda s: s["alive"])
            self.assertEqual(bt.usb_look()["seen"], "busy")   # never while a task has the console
            bt.cancel(tid); wait(tid, lambda s: s["final"])
        finally: bt.USB_LOOK = None

    def test_80_the_console_usb_drives_chosen_on_this_pc(self):
        K1, K2 = "a" * 24, "b" * 24
        self.assertIsNone(bt.media_sources([])); self.assertIsNone(bt.media_sources([{"key": "short"}])); self.assertIsNone(bt.media_sources([{"key": K1, "mode": "raw"}]))
        self.assertIsNone(bt.media_sources([{"key": K1}, {"key": K1}])); self.assertIsNone(bt.media_sources("x"))   # each drive once, only files or image
        self.assertEqual(bt.media_sources([{"key": K1}, {"key": K2, "mode": "image"}]), [{"key": K1, "mode": "files"}, {"key": K2, "mode": "image"}])
        r = bt.start("media", sources=[]); self.assertEqual((r["ok"], r["code"]), (False, "bad-sources")); self.assertEqual(self.worker_log(), [])
        drive = {"key": K1, "display": "CONSOLEUSB (E:)", "root": "E:\\", "label": "CONSOLEUSB", "file_system": "FAT32", "total_bytes": 8_000_000_000,
                 "free_bytes": 7_000_000_000, "removable": True, "kind": "usb", "disk": 1, "serial": "never passed on"}
        self.scenario([{"send": {"event": "result", "operation": "storage-list", "state": "listed", "drives": [drive], "image": False}}])
        r = bt.pc_drives(); self.assertTrue(r["ok"], r); self.assertEqual(r["drives"], [{k: v for k, v in drive.items() if k != "serial"}]); self.assertFalse(r["image"])
        self.assertEqual(self.worker_log()[1]["got"], {"cmd": "storage-list"})
        self.new_log(); self.scenario([{"send": {"event": "result", "operation": "storage-check", "state": "estimated", "files": 2, "fits": True, "total_bytes": 10}}])
        r = bt.media_check([{"key": K1, "mode": "files"}], False); self.assertTrue(r["ok"], r); self.assertEqual((r["estimate"]["files"], r["estimate"]["fits"]), (2, True))
        self.assertEqual(self.worker_log()[1]["got"], {"cmd": "storage-check", "sources": [{"key": K1, "mode": "files"}]})
        self.new_log(); self.scenario([{"send": {"event": "result", "operation": "storage-check", "state": "refused", "problem": "That drive is not connected."}}])
        r = bt.media_check([{"key": K2, "mode": "files"}], False); self.assertEqual((r["ok"], r["code"], r["error"]), (False, "refused", "That drive is not connected."))
        self.new_log(); self.scenario([{"send": {"event": "progress", "phase": "read", "done": 1, "total": 2}},
                                       {"send": {"event": "result", "operation": "storage-backup", "state": "complete", "primary": "P.zip", "archive": "A.zip", "two_copies": True,
                                                 "sources": [{"key": K1, "state": "complete", "files": 2}]}}])
        r = bt.start("media", sources=[{"key": K1}]); self.assertTrue(r["ok"], r); tid = r["task"]
        s = wait(tid, lambda s: s["state"] == "done"); self.assertEqual((s["mode"], s["result"]["state"], s["result"]["two_copies"]), ("media", "complete", True))
        self.assertEqual(s["result"]["sources"], [{"key": K1, "state": "complete", "files": 2}]); self.assertEqual(self.looks, ["NotConnected", "Ready", "FelReady"])   # no console looked for
        self.assertEqual(self.worker_log()[1]["got"], {"cmd": "storage-backup", "sources": [{"key": K1, "mode": "files"}], "entry": "studio"})
        self.assertEqual(bt.end(tid), {"ok": True}); wait(tid, lambda s: not s["alive"])


if __name__ == "__main__":
    try: unittest.main(verbosity=2, exit=False)
    finally:
        try: bt.end()
        except Exception: pass
        time.sleep(0.3); shutil.rmtree(T, ignore_errors=True)
