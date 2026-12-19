"""Friendly console names (console_names.py), in the settings file CCS Console Workbench reads (its console_names, ConsoleNameBook): a number
given once per model, the person's own name with the console's kind beside it, a name that is too long refused, a name only a label, every
other setting kept, and settings that cannot be read now never replaced. Temporary files only; no console.
    python test_console_names.py"""
from __future__ import annotations
import json, os, shutil, sys, tempfile, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [HERE, os.path.join(os.path.dirname(HERE), "rom-pipeline")]
T = tempfile.mkdtemp(prefix="ccs-console-names-")
os.environ["CCS_WORKBENCH_SETTINGS"] = os.path.join(T, "settings.json"); os.environ["CCS_STUDIO_DATA"] = os.path.join(T, "data")
import backup_task as bt, console_names as cn   # noqa: E402

A, B, S = bt.console_key("0461aaaa881800001e6700006c118000"), bt.console_key("0461bbbb881800001e6700006c118000"), bt.console_key("snes-1")
NES, SNES = "nes-classic-edition", "snes-classic-edition"


def saved():
    with open(os.environ["CCS_WORKBENCH_SETTINGS"], encoding="utf-8") as f: return json.load(f)


class Names(unittest.TestCase):
    def setUp(self):
        with open(os.environ["CCS_WORKBENCH_SETTINGS"], "w", encoding="utf-8") as f: json.dump({"primary_folder": T, "keep": {"x": 1}}, f)

    def test_10_numbers_given_once_per_model(self):
        self.assertEqual(cn.note(A, NES)["display"], "NES Classic (1)"); self.assertEqual(cn.note(B, NES)["display"], "NES Classic (2)")
        self.assertEqual(cn.note(S, SNES)["display"], "SNES Classic (1)"); self.assertEqual(cn.note(A, NES)["number"], 1)   # the same console: the same number
        s = saved(); self.assertEqual((s["primary_folder"], s["keep"]), (T, {"x": 1}))   # every other setting kept
        self.assertEqual([(e["key"], e["model"], e["number"]) for e in s["console_names"]], [(A, NES, 1), (B, NES, 2), (S, SNES, 1)])
        self.assertNotIn("0461aaaa", json.dumps(s))   # the hardware ID itself is never written
        self.assertIsNone(cn.note("not a key", NES))

    def test_20_rename_reset_and_too_long(self):
        cn.note(A, NES)
        r = cn.rename(A, NES, "  Living   Room\t "); self.assertTrue(r["ok"], r)   # spaces made one, a control character removed (as ConsoleNameBook.CleanName)
        self.assertEqual((r["name"]["display"], r["name"]["name"], r["name"]["custom"], r["name"]["usual"]), ("Living Room (NES Classic)", "Living Room", True, "NES Classic (1)"))
        self.assertEqual(cn.find(A)["display"], "Living Room (NES Classic)"); self.assertEqual(saved()["console_names"][0]["name"], "Living Room")
        r = cn.rename(A, NES, "x" * 41); self.assertEqual((r["ok"], r["code"]), (False, "bad-name")); self.assertEqual(cn.find(A)["name"], "Living Room")
        r = cn.rename(A, NES, ""); self.assertTrue(r["ok"]); self.assertEqual((r["name"]["display"], r["name"]["custom"]), ("NES Classic (1)", False))
        self.assertNotIn("name", saved()["console_names"][0])   # back to the model's name and number
        r = cn.rename(B, NES, "Den"); self.assertTrue(r["ok"]); self.assertEqual(r["name"]["number"], 2)   # a console renamed before it was noted gets its number then
        self.assertEqual(cn.rename("not a key", NES, "x")["code"], "check-console")

    def test_30_settings_that_cannot_be_read_are_never_replaced(self):
        with open(os.environ["CCS_WORKBENCH_SETTINGS"], "w", encoding="utf-8") as f: f.write('{"console_names": [')
        self.assertIsNone(cn.note(A, NES)); self.assertIsNone(cn.find(A))
        self.assertEqual(cn.rename(A, NES, "Den")["code"], "settings")
        with open(os.environ["CCS_WORKBENCH_SETTINGS"], encoding="utf-8") as f: self.assertEqual(f.read(), '{"console_names": [')

    def test_40_entries_the_workbench_would_leave_out_are_left_out(self):
        with open(os.environ["CCS_WORKBENCH_SETTINGS"], "w", encoding="utf-8") as f:
            json.dump({"console_names": [{"key": A, "model": NES, "number": 4, "name": "Den"}, {"key": A, "model": NES, "number": 9},
                                         {"key": "short", "model": NES, "number": 1}, {"key": B, "model": NES, "number": 0}]}, f)
        self.assertEqual(cn.find(A)["display"], "Den (NES Classic)"); self.assertIsNone(cn.find(B))
        self.assertEqual(cn.note(B, NES)["number"], 5)   # one more than the highest number any NES Classic has had


if __name__ == "__main__":
    try: unittest.main(verbosity=2, exit=False)
    finally: shutil.rmtree(T, ignore_errors=True)
