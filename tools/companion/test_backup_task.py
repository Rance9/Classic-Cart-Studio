"""Back Up Console from Install on Console (backup_task.py): where the backup goes, read as CCS Console Workbench reads its own settings
(Records.cs Settings.Load), saved folders that are gone, the folder one wizard chose for its own task, and the task's result as the
Workbench's result file says it.
Temporary files only; nothing is started (the launch is replaced).
    python test_backup_task.py"""
from __future__ import annotations
import json, os, shutil, string, sys, tempfile, time, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [HERE, os.path.join(os.path.dirname(HERE), "rom-pipeline")]
T = tempfile.mkdtemp(prefix="ccs-backup-task-")
os.environ["CCS_WORKBENCH_SETTINGS"] = os.path.join(T, "settings.json"); os.environ["CCS_STUDIO_DATA"] = os.path.join(T, "data")
import backup_task as bt   # noqa: E402
bt._documents = lambda: os.path.join(T, "Documents")   # never this PC's own Documents folder

MISSING = next(L for L in reversed(string.ascii_uppercase) if not os.path.exists(L + ":\\")) + ":\\"


class Destination(unittest.TestCase):
    def setUp(self): bt.CHOSEN.clear()
    def settings(self, d):
        with open(os.environ["CCS_WORKBENCH_SETTINGS"], "w", encoding="utf-8") as f: json.dump(d, f)

    def test_10_as_the_workbench_reads_its_settings(self):
        default = os.path.join(bt._documents(), "CCS Console Backups")
        self.settings({"primary_folder": T}); d = bt.destination()
        self.assertEqual((d["primary"], d["primary_state"], d["archive"], d["archive_from"]), (T, "ready", os.path.join(default, "Second Copy"), "default"))
        self.settings({"primary_folder": T, "archive_folder": ""}); d = bt.destination(); self.assertIsNone(d["archive"]); self.assertEqual(d["primary_state"], "ready")
        self.settings({"primary_folder": "relative\\folder", "archive_folder": os.path.join(T, "copies")})
        d = bt.destination(); self.assertEqual((d["primary"], d["primary_from"], d["archive"], d["archive_state"]), (default, "default", os.path.join(T, "copies"), "saved-missing"))

    def test_15_saved_folders_that_are_gone_are_not_made_again(self):
        # the Workbench's own default folders, saved in its settings and since removed (their parent is still there): not "new", not usable
        default = os.path.join(bt._documents(), "CCS Console Backups"); os.makedirs(bt._documents(), exist_ok=True)
        self.settings({"primary_folder": default, "archive_folder": os.path.join(default, "Second Copy")}); d = bt.destination()
        self.assertEqual((d["primary_state"], d["primary_from"], d["usable"], d["archive_state"], d["archive_from"]), ("saved-missing", "saved", False, "saved-missing", "saved"))
        r = bt.start("sim-0001"); self.assertEqual((r["ok"], r["code"]), (False, "bad-folder"))
        # nothing saved yet: the defaults are made when the backup is saved
        os.remove(os.environ["CCS_WORKBENCH_SETTINGS"]); d = bt.destination()
        self.assertEqual((d["primary"], d["primary_state"], d["primary_from"], d["usable"], d["archive_state"]), (default, "new", "default", True, "new"))

    def test_20_missing_drive_is_not_usable_and_a_chosen_folder_is_this_wizards_only(self):
        self.settings({"primary_folder": MISSING + "CCS Console Backups", "archive_folder": os.path.join(T, "copies")})
        d = bt.destination("w1"); self.assertEqual((d["primary_state"], d["usable"], d["chosen"]), ("missing", False, False))
        self.assertFalse(bt.choose(MISSING + "Other", "w1")["ok"]); self.assertFalse(bt.choose("not a full path", "w1")["ok"])
        self.assertFalse(bt.choose(os.path.join(T, "chosen"), "")["ok"])   # a choice belongs to one wizard
        os.makedirs(os.path.join(T, "chosen"), exist_ok=True)
        r = bt.choose(os.path.join(T, "chosen"), "w1"); self.assertTrue(r["ok"])
        self.assertEqual((r["destination"]["primary"], r["destination"]["usable"], r["destination"]["chosen"], r["destination"]["primary_state"]), (os.path.join(T, "chosen"), True, True, "ready"))
        self.assertFalse(bt.destination("w2")["chosen"]); self.assertFalse(bt.destination()["chosen"])   # another wizard (or none) never sees it
        self.assertTrue(bt.destination("w1")["chosen"])
        bt.end_scope("w2"); self.assertTrue(bt.destination("w1")["chosen"])
        bt.end_scope("w1"); self.assertFalse(bt.destination("w1")["chosen"])   # the wizard closed: its choice went with it
        # a later change to the Workbench's own settings wins over a choice made before it
        bt.choose(os.path.join(T, "chosen"), "w3"); self.settings({"primary_folder": T}); d = bt.destination("w3")
        self.assertEqual((d["chosen"], d["primary"]), (False, T)); self.assertEqual(bt.CHOSEN, {})


class Task(unittest.TestCase):
    def setUp(self):
        self.launched = []; bt.LAUNCH = lambda args, cwd: self.launched.append(args); bt.RUNNING = lambda: False
        with open(os.environ["CCS_WORKBENCH_SETTINGS"], "w", encoding="utf-8") as f: json.dump({"primary_folder": T}, f)
        bt.CHOSEN.clear()

    def result(self, tid, **rec):
        f = bt._tasks[tid]["file"]
        with open(f, "w", encoding="utf-8") as h: json.dump({"schema": bt.SCHEMA, "at": "2026-12-17T00:00:00Z", **rec}, h)

    def test_30_the_result_file_for_this_console_only(self):
        r = bt.start("sim-0001"); self.assertTrue(r["ok"], r); tid = r["task"]; key = bt.console_key("sim-0001")
        a = self.launched[0]; self.assertEqual(a[a.index("--task-console") + 1], key); self.assertNotIn("--task-folder", a); self.assertNotIn("--task-model", a)
        self.assertEqual(bt.status(tid)["state"], "starting")
        self.result(tid, console_key=bt.console_key("sim-0002"), state="complete"); self.assertEqual(bt.status(tid)["state"], "starting")   # another console's file
        self.result(tid, console_key=key, state="wrong-console", seen_tag="0badc0de"); s = bt.status(tid)
        self.assertEqual((s["state"], s["final"], s["seen_tag"]), ("wrong-console", True, "0badc0de"))
        self.result(tid, console_key=key, state="complete", primary="P", archive="A", two_copies=True, same_disk=False); s = bt.status(tid)
        self.assertEqual((s["state"], s["primary"], s["two_copies"]), ("complete", "P", True))

    def test_40_a_window_gone_without_a_result_is_closed(self):
        r = bt.start("sim-0001"); tid = r["task"]; bt._tasks[tid]["at"] = time.time() - bt.START_GRACE - 1
        self.assertEqual(bt.status(tid)["state"], "closed"); self.assertFalse(bt.status("0" * 16)["ok"])

    def test_50_chosen_folder_and_model_go_to_this_wizards_task(self):
        os.makedirs(os.path.join(T, "chosen"), exist_ok=True)
        bt.choose(os.path.join(T, "chosen"), "w1"); r = bt.start("sim-0001", model="nes-classic-edition", scope="w1"); a = self.launched[-1]
        self.assertTrue(r["ok"]); self.assertEqual(a[a.index("--task-folder") + 1], os.path.join(T, "chosen")); self.assertEqual(a[a.index("--task-model") + 1], "nes-classic-edition")
        r = bt.start("sim-0001", model="nes classic; x", scope="w2"); a = self.launched[-1]
        self.assertTrue(r["ok"]); self.assertNotIn("--task-folder", a); self.assertNotIn("--task-model", a)   # another wizard; a model that is not one
        # a task that ends without a backup keeps the choice for a retry; a finished backup lets it go
        r = bt.start("sim-0001", scope="w1"); tid = r["task"]; key = bt.console_key("sim-0001")
        self.result(tid, console_key=key, state="canceled"); self.assertEqual(bt.status(tid)["state"], "canceled"); self.assertTrue(bt.destination("w1")["chosen"])
        r = bt.start("sim-0001", scope="w1"); tid = r["task"]; self.assertIn("--task-folder", self.launched[-1])
        self.result(tid, console_key=key, state="complete-one-copy", primary="P"); self.assertEqual(bt.status(tid)["state"], "complete-one-copy"); self.assertFalse(bt.destination("w1")["chosen"])
        with open(os.environ["CCS_WORKBENCH_SETTINGS"], "w", encoding="utf-8") as f: json.dump({"primary_folder": MISSING + "X"}, f)
        r = bt.start("sim-0001"); self.assertEqual((r["ok"], r["code"]), (False, "bad-folder")); self.assertFalse(bt.start("")["ok"])


if __name__ == "__main__":
    try: unittest.main(verbosity=2, exit=False)
    finally: shutil.rmtree(T, ignore_errors=True)
