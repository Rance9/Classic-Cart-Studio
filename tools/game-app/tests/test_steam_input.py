"""The Steam edition's Steam Input files (tools/game-app/steam_input.py), read back with a small KeyValues (VDF) reader:
  - the In-Game Actions file: wrapper "In Game Actions", the action set ccs_play with exactly the helper's actions, and their names;
  - the Action Manifest: wrapper "Action Manifest", the same actions and names, and configurations by controller type in priority order,
    each a "path" relative to the manifest that exists;
  - the configuration list is checked before anything is written (types Valve lists, files below the list's folder, readable configurations);
  - without configurations nothing is shipped but the helper (no manifest, nothing made up); the authoring file is never in the app.
The configuration files here are made-up test files, not configurations exported from Steam. python test_steam_input.py
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import json, os, re, shutil, sys, tempfile, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.dirname(HERE))
import steam_input as SI   # noqa: E402

def vdf(text: str) -> dict:
    """KeyValues text: "key" "value" pairs and "key" { ... } blocks (no includes or conditionals)."""
    toks = re.findall(r'"((?:[^"\\]|\\.)*)"|([{}])', text); i = 0
    def block() -> dict:
        nonlocal i; out = {}
        while i < len(toks):
            s, b = toks[i]
            if b == "}": i += 1; return out
            if b == "{": raise ValueError("a block without a key")
            i += 1; v, vb = toks[i]
            if vb == "{": i += 1; out[s] = block()
            elif vb == "}": raise ValueError("a key without a value")
            else: i += 1; out[s] = v
        return out
    doc = block()
    if i != len(toks): raise ValueError("text after the end")
    return doc

ACTIONS = [k for k, _ in SI.ACTIONS]
def rd(p: str, mode: str = "r") -> str:
    with open(p, mode, **({} if "b" in mode else {"encoding": "utf-8"})) as f: return f.read()
def wr(p: str, data, mode: str = "w") -> None:
    with open(p, mode, **({} if "b" in mode else {"encoding": "utf-8"})) as f: f.write(data)

class T(unittest.TestCase):
    def setUp(self): self.tmp = tempfile.mkdtemp(dir=os.environ.get("CCS_TEST_TMP"))
    def tearDown(self): shutil.rmtree(self.tmp, ignore_errors=True)
    def configs(self, spec: dict, files: dict) -> str:
        for name, text in files.items():
            p = os.path.join(self.tmp, "cfg", name); os.makedirs(os.path.dirname(p), exist_ok=True); wr(p, text)
        p = os.path.join(self.tmp, "cfg", "list.json"); os.makedirs(os.path.dirname(p), exist_ok=True); wr(p, json.dumps(spec)); return p

    def test_01_the_actions_are_the_helpers(self):
        js = rd(os.path.join(HERE, "..", "host", "electron", "steam-link.js"))
        m = re.search(r"const ACTIONS = \[([^\]]*)\]", js); self.assertEqual(re.findall(r"'([a-z]+)'", m.group(1)), ACTIONS)

    def test_02_in_game_actions_file(self):
        d = vdf(SI.iga_text()); self.assertEqual(list(d), ["In Game Actions"]); g = d["In Game Actions"]
        self.assertEqual(list(g), ["actions", "localization"])
        s = g["actions"]["ccs_play"]; self.assertEqual(s["title"], "#set_play"); self.assertEqual(list(s["Button"]), ACTIONS)
        self.assertEqual([s["Button"][k] for k in ACTIONS], ["#action_" + k for k in ACTIONS])
        loc = g["localization"]["english"]; self.assertEqual(loc["set_play"], "Play"); self.assertTrue(all(loc["action_" + k] for k in ACTIONS))

    def test_03_action_manifest(self):
        d = vdf(SI.manifest_text({"controller_xboxone": ["input/controller_xboxone-0.vdf"], "controller_neptune": ["input/controller_neptune-0.vdf", "input/controller_neptune-1.vdf"]}))
        self.assertEqual(list(d), ["Action Manifest"]); a = d["Action Manifest"]
        self.assertEqual(list(a), ["configurations", "actions", "localization"])
        c = a["configurations"]; self.assertEqual(list(c), ["controller_neptune", "controller_xboxone"], "in Valve's list order")
        self.assertEqual(c["controller_neptune"], {"0": {"path": "input/controller_neptune-0.vdf"}, "1": {"path": "input/controller_neptune-1.vdf"}})
        iga = vdf(SI.iga_text())["In Game Actions"]; self.assertEqual(a["actions"], iga["actions"]); self.assertEqual(a["localization"], iga["localization"])

    def test_04_the_list_is_checked_before_anything(self):
        good = '"controller_mappings"\n{\n\t"version"\t"3"\n}\n'
        ok = self.configs({"configurations": {"controller_neptune": ["deck.vdf"]}}, {"deck.vdf": good})
        self.assertEqual(SI.check_configs(ok), {"controller_neptune": [SI.Config("deck.vdf", "input/controller_neptune-0.vdf", good.replace("\n", os.linesep).encode())]})
        cases = [({"configurations": {"controller_gamecube": ["deck.vdf"]}}, "not a controller type"),
                 ({"configurations": {}}, "at least one"), ({"configs": {"controller_neptune": ["deck.vdf"]}}, "must be"),
                 ({"configurations": {"controller_neptune": []}}, "one to eight"), ({"configurations": {"controller_neptune": ["../deck.vdf"]}}, "below"),
                 ({"configurations": {"controller_neptune": [os.path.join(self.tmp, "x.vdf")]}}, "below"), ({"configurations": {"controller_neptune": ["deck.txt"]}}, "below"),
                 ({"configurations": {"controller_neptune": ["missing.vdf"]}}, "missing"), ({"configurations": {"controller_neptune": ["plain.vdf"]}}, "does not look"),
                 ({"configurations": {"controller_neptune": ["bin.vdf"]}}, "not readable")]
        for spec, why in cases:
            p = self.configs(spec, {"deck.vdf": good, "plain.vdf": "just words\n"})
            wr(os.path.join(self.tmp, "cfg", "bin.vdf"), b"\xff\xfe\x00bad", "wb")
            with self.assertRaises(SI.ConfigError) as e: SI.check_configs(p)
            self.assertIn(why, str(e.exception), spec)

    def test_05_without_configurations_nothing_is_made_up(self):
        sd, partner = os.path.join(self.tmp, "app", "resources", "steam"), os.path.join(self.tmp, "app-steam-partner"); os.makedirs(sd)
        s = SI.write(sd, partner, 999001, None)
        self.assertEqual(os.listdir(sd), [], "no manifest, no configuration in the app")
        self.assertEqual(os.listdir(partner), ["game_actions_999001.vdf"]); vdf(rd(os.path.join(partner, "game_actions_999001.vdf")))
        self.assertEqual(s["route"], "none"); self.assertIn("Custom Configuration (Bundled with game)", s["note"]); self.assertNotIn("action_manifest", s)

    def test_06_with_configurations_the_manifest_and_its_files(self):
        good = '"controller_mappings"\n{\n\t"title"\t"test configuration, not exported from Steam"\n}\n'
        p = self.configs({"configurations": {"controller_xboxone": ["x.vdf"], "controller_neptune": ["d1.vdf", "d2.vdf"]}}, {"x.vdf": good, "d1.vdf": good, "d2.vdf": good})
        sd, partner = os.path.join(self.tmp, "app", "resources", "steam"), os.path.join(self.tmp, "app-steam-partner"); os.makedirs(sd)
        s = SI.write(sd, partner, 999001, SI.check_configs(p))
        self.assertEqual(s["route"], "bundled"); self.assertEqual(s["action_manifest"], "resources/steam/" + SI.MANIFEST)
        with open(os.path.join(sd, SI.MANIFEST), encoding="utf-8") as f: mtext = f.read()
        m = vdf(mtext)["Action Manifest"]
        for ctype, prio in m["configurations"].items():
            for k, e in prio.items(): self.assertTrue(os.path.isfile(os.path.join(sd, *e["path"].split("/"))), (ctype, k))
        self.assertEqual(sorted(os.listdir(os.path.join(sd, "input"))), ["controller_neptune-0.vdf", "controller_neptune-1.vdf", "controller_xboxone-0.vdf"])
        self.assertFalse(os.path.exists(os.path.join(sd, "game_actions_999001.vdf")), "the authoring file is never in the app")

    # --- the list's folder is the boundary: made-up files only; the "outside" folder holds a synthetic marker -------------------------
    GOOD = '"controller_mappings"\n{\n\t"title"\t"inside test configuration"\n}\n'
    OUTSIDE = '"controller_mappings"\n{\n\t"title"\t"OUTSIDE-SYNTHETIC-MARKER"\n}\n'
    def outside(self) -> str:
        d = os.path.join(self.tmp, "outside"); os.makedirs(d, exist_ok=True)
        for n in ("d.vdf", "private.vdf"): wr(os.path.join(d, n), self.OUTSIDE)
        return d
    def junction(self, target: str, link: str) -> None:
        if os.name != "nt": os.symlink(target, link, target_is_directory=True); return
        import _winapi; _winapi.CreateJunction(target, link)

    def test_07_nested_files_and_a_linked_parent_are_accepted(self):
        p = self.configs({"configurations": {"controller_neptune": ["sub/deep/d.vdf", "sub\\e.vdf"]}}, {"sub/deep/d.vdf": self.GOOD, "sub/e.vdf": self.GOOD})
        got = SI.check_configs(p)["controller_neptune"]
        self.assertEqual([(c.source, c.dest, c.data) for c in got], [("sub/deep/d.vdf", "input/controller_neptune-0.vdf", self.GOOD.replace("\n", os.linesep).encode()), ("sub\\e.vdf", "input/controller_neptune-1.vdf", self.GOOD.replace("\n", os.linesep).encode())])
        via = os.path.join(self.tmp, "via"); self.junction(os.path.join(self.tmp, "cfg"), via)   # the list reached through a link above it
        self.assertEqual(len(SI.check_configs(os.path.join(via, "list.json"))["controller_neptune"]), 2, "a link above the list's folder is how the person reached it")

    def test_08_a_descendant_junction_is_refused_before_any_output(self):
        p = self.configs({"configurations": {"controller_neptune": ["redirect/private.vdf"]}}, {"keep.vdf": self.GOOD})
        self.junction(self.outside(), os.path.join(self.tmp, "cfg", "redirect"))
        with self.assertRaises(SI.ConfigError) as e: SI.check_configs(p)
        self.assertIn("leads outside the list's folder", str(e.exception)); self.assertNotIn("OUTSIDE", str(e.exception))
        # the same list through the build: refused before the app or its Steam settings folder exists
        import argparse, build_game_app as B
        pkg, hlp = os.path.join(self.tmp, "pkg"), os.path.join(self.tmp, "helper"); os.makedirs(pkg); os.makedirs(hlp)
        wr(os.path.join(pkg, "package.json"), json.dumps({"distribution": {"modes": ["steam"]}, "steam": {"app_id": 999001}}))
        wr(os.path.join(hlp, "ccs-steam-helper-standin.exe"), "test file, not a program")
        out = os.path.join(self.tmp, "app")
        a = argparse.Namespace(out=out, package=pkg, mode="steam", steam_helper=hlp, steam_standin=True, steam_input_configs=p, electron=os.path.join(self.tmp, "no-runtime"), keep_locales=False)
        with self.assertRaises(SystemExit) as e: B.build(a)
        self.assertIn("leads outside", str(e.exception))
        self.assertFalse(os.path.exists(out)); self.assertFalse(os.path.exists(out + "-steam-partner"))

    def test_09_names_that_could_leave_the_folder(self):
        self.outside()
        bad = ["C:d.vdf", "\\\\server\\share\\d.vdf", "\\\\?\\C:\\d.vdf", "/d.vdf", "\\d.vdf", "sub\\..\\..\\outside\\d.vdf", "sub/./d.vdf", "sub//d.vdf",
               "d.vdf:stream.vdf", "nul.vdf", "COM1.vdf", "sub./d.vdf", "sub /d.vdf", "d.vdf.", ""]
        for rel in bad:
            p = self.configs({"configurations": {"controller_neptune": [rel]}}, {"sub/d.vdf": self.GOOD, "d.vdf": self.GOOD})
            with self.assertRaises(SI.ConfigError, msg=rel) as e: SI.check_configs(p)
            self.assertIn("below the list's folder", str(e.exception), rel)

    def test_10_links_and_shared_files_are_refused(self):
        out_dir = self.outside()
        p = self.configs({"configurations": {"controller_neptune": ["hard.vdf"]}}, {"keep.vdf": self.GOOD})
        os.link(os.path.join(out_dir, "d.vdf"), os.path.join(self.tmp, "cfg", "hard.vdf"))
        with self.assertRaises(SI.ConfigError) as e: SI.check_configs(p)
        self.assertIn("hard link", str(e.exception))
        try: os.symlink(os.path.join(out_dir, "d.vdf"), os.path.join(self.tmp, "cfg", "soft.vdf"))
        except OSError: return   # creating a file link needs a Windows privilege this account may not hold; the junction tests cover redirects
        p = self.configs({"configurations": {"controller_neptune": ["soft.vdf"]}}, {})
        with self.assertRaises(SI.ConfigError) as e: SI.check_configs(p)
        self.assertIn("is a link", str(e.exception))

    def test_11_a_replacement_after_the_check_cannot_redirect_the_copy(self):
        out_dir = self.outside()
        p = self.configs({"configurations": {"controller_neptune": ["sub/d.vdf"]}}, {"sub/d.vdf": self.GOOD})
        checked = SI.check_configs(p)
        os.rename(os.path.join(self.tmp, "cfg", "sub"), os.path.join(self.tmp, "cfg", "sub-was"))
        self.junction(out_dir, os.path.join(self.tmp, "cfg", "sub"))          # the folder is now a junction to the outside folder
        sd, partner = os.path.join(self.tmp, "app", "resources", "steam"), os.path.join(self.tmp, "app-steam-partner"); os.makedirs(sd)
        SI.write(sd, partner, 999001, checked)
        self.assertEqual(rd(os.path.join(sd, "input", "controller_neptune-0.vdf"), "rb"), self.GOOD.replace("\n", os.linesep).encode(), "the checked bytes, not the outside file")
        for d, _, fs in os.walk(os.path.join(self.tmp, "app")):
            for f in fs: self.assertNotIn(b"OUTSIDE", rd(os.path.join(d, f), "rb"), f)

    def test_12_a_replacement_during_the_check_is_refused(self):
        out_dir = self.outside()
        p = self.configs({"configurations": {"controller_neptune": ["sub/d.vdf"]}}, {"sub/d.vdf": self.GOOD})
        def swap():
            os.rename(os.path.join(self.tmp, "cfg", "sub"), os.path.join(self.tmp, "cfg", "sub-was")); self.junction(out_dir, os.path.join(self.tmp, "cfg", "sub"))
        SI._between = swap
        try:
            with self.assertRaises(SI.ConfigError) as e: SI.check_configs(p)
        finally: SI._between = None
        self.assertIn("changed while it was checked", str(e.exception)); self.assertNotIn("OUTSIDE", str(e.exception))

if __name__ == "__main__":
    r = unittest.main(exit=False, verbosity=2).result
    print(f"RESULT {r.testsRun - len(r.failures) - len(r.errors)} / {r.testsRun}"); sys.exit(0 if r.wasSuccessful() else 1)
