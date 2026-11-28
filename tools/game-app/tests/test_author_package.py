"""author_package.py: every destination is checked before anything is created (no writing outside the new package folder), and valid
default and custom information-page paths still make packages the runtime checker accepts. Inputs are a made-up NROM image (never run)
and new text files in a temporary folder. Copyright (C) 2026 Rance9, GPL-3.0-or-later.
  python tools/game-app/tests/test_author_package.py        (CCS_TEST_TMP=<scratch folder>; node on PATH for the runtime check)"""
from __future__ import annotations
import hashlib, json, os, shutil, subprocess, sys, tempfile, unittest

HERE = os.path.dirname(os.path.abspath(__file__)); TOOL = os.path.join(HERE, "..", "package", "author_package.py")
NODE_IO = os.path.join(HERE, "..", "package", "node-io.js").replace("\\", "/")
ROOT = tempfile.mkdtemp(prefix="ccs-author-", dir=os.environ.get("CCS_TEST_TMP") or None)

def wr(p, b):
    with open(p, "wb") as f: f.write(b)

def rd(p):
    with open(p, "rb") as f: return f.read()

def tree(d):
    out = {}
    for b, _, fs in os.walk(d):
        for f in fs: p = os.path.join(b, f); out[os.path.relpath(p, d)] = hashlib.sha256(rd(p)).hexdigest()
    return out

class Author(unittest.TestCase):
    n = 0
    def case(self, **change):
        """a new folder holding inputs and a source; change: dotted keys into the source (presentation.ccs_info, ...)"""
        Author.n += 1; d = os.path.join(ROOT, f"case{Author.n}"); os.makedirs(d)
        rom = bytes([0x4E, 0x45, 0x53, 0x1A, 1, 1, 0, 0] + [0] * 8) + b"\xff" * 16384 + b"\0" * 8192
        open(os.path.join(d, "inert.nes"), "wb").write(rom); open(os.path.join(d, "license.txt"), "w").write("Made-up license text.\n")
        src = {"schema": "ccs-game-package-source/1", "package": {"revision": 1},
               "game": {"id": "0d6a1f4e-2b7c-4c1d-9e8f-123456789abc", "region": "world", "tv_system": "ntsc", "title": "Test", "version": "1", "storage_key": "test-game"},
               "save_family": {"id": "7f3e2d1c-0b9a-4876-a543-210fedcba987", "cart_layout": 0, "reads_cart_layouts": []},
               "rom": {"from": "inert.nes", "path": "rom/game.nes", "ccsgame": "absent"}, "files": [],
               "presentation": {"splash": {"lines": ["Test"]}, "about": [{"heading": "Test", "text": "Made-up."}]},
               "licenses": [{"title": "Test", "covers": "Test", "path": "licenses/test.txt", "from": "license.txt"}], "notices": [],
               "distribution": {"modes": ["local"]}, "platforms": {"windows": {"exe_name": "Test"}}}
        for k, v in change.items():
            o = src; ks = k.split(".")
            for x in ks[:-1]: o = o[x] if not x.isdigit() else o[int(x)]
            o[ks[-1] if not ks[-1].isdigit() else int(ks[-1])] = v
        wr(os.path.join(d, "source.json"), json.dumps(src).encode()); return d
    def build(self, d, out="pkg"):
        return subprocess.run([sys.executable, "-I", TOOL, "build", os.path.join(d, "source.json"), os.path.join(d, out)], capture_output=True, text=True)
    def node_accepts(self, pkg):
        r = subprocess.run(["node", "-e", f"require('{NODE_IO}').loadPackage(process.argv[1]).then(p=>console.log('OK '+p.manifest.presentation.ccs_info),e=>{{console.log('NO '+e.message);process.exit(1)}})", pkg], capture_output=True, text=True)
        return r.returncode == 0, r.stdout.strip()

    def refused_before_output(self, d, what):
        sent = os.path.join(d, "outside"); os.makedirs(sent); open(os.path.join(sent, "sentinel.txt"), "w").write("unchanged\n")
        if os.path.exists(os.path.join(d, "escaped-info.json")): os.remove(os.path.join(d, "escaped-info.json"))
        before_dir = tree(d); r = self.build(d)
        self.assertNotEqual(r.returncode, 0, what); self.assertFalse(os.path.exists(os.path.join(d, "pkg")), f"{what}: the output folder was made")
        self.assertEqual(tree(d), before_dir, f"{what}: something beside the output changed"); return r

    def test_information_page_traversal_is_refused_before_anything_is_written(self):
        d = self.case(**{"presentation.ccs_info": "../escaped-info.json"})
        r = self.refused_before_output(d, "ccs_info ../"); self.assertFalse(os.path.exists(os.path.join(d, "escaped-info.json"))); self.assertIn("information page path", r.stderr + r.stdout)
    def test_other_destinations_are_checked_the_same_way(self):
        for k, v in [("presentation.ccs_info", "info/../../x.json"), ("presentation.ccs_info", "/abs.json"), ("presentation.ccs_info", "C:/x.json"), ("presentation.ccs_info", "info\\x.json"),
                     ("presentation.ccs_info", "info/con.json"), ("presentation.ccs_info", "a/b/c/d/e/f/g.json"), ("licenses.0.path", "../lic.txt"), ("licenses.0.path", "licenses/nul.txt"),
                     ("rom.path", "../game.nes"), ("rom.path", "rom/aux.nes"), ("presentation.ccs_info", "package.json")]:
            with self.subTest(k=k, v=v): self.refused_before_output(self.case(**{k: v}), f"{k}={v}")
    def test_a_file_and_folder_clash_is_refused(self):
        d = self.case(**{"presentation.ccs_info": "licenses/test.txt/x.json"}); self.refused_before_output(d, "file/folder clash")
    def test_reserved_storage_key_is_refused(self):
        for key in ("con", "nul", "aux", "com1", "lpt1"):
            with self.subTest(key=key): self.refused_before_output(self.case(**{"game.storage_key": key}), key)
    def test_new_refuses_a_reserved_storage_key(self):
        d = os.path.join(ROOT, "new-reserved"); os.makedirs(d)
        r = subprocess.run([sys.executable, "-I", TOOL, "new", os.path.join(d, "s.json"), "--title", "T", "--version", "1", "--region", "world", "--storage-key", "com1", "--rom", "x.nes"], capture_output=True, text=True)
        self.assertNotEqual(r.returncode, 0); self.assertFalse(os.path.exists(os.path.join(d, "s.json")))
    def test_default_information_page_builds_an_accepted_package(self):
        d = self.case(); r = self.build(d); self.assertEqual(r.returncode, 0, r.stderr)
        ok, out = self.node_accepts(os.path.join(d, "pkg")); self.assertTrue(ok, out); self.assertEqual(out, "OK info/ccs-info.json")
    def test_custom_information_page_path_builds_an_accepted_package(self):
        d = self.case(**{"presentation.ccs_info": "pages/about-ccs.json"}); r = self.build(d); self.assertEqual(r.returncode, 0, r.stderr)
        ok, out = self.node_accepts(os.path.join(d, "pkg")); self.assertTrue(ok, out); self.assertEqual(out, "OK pages/about-ccs.json")
    def test_inputs_from_elsewhere_stay_supported_and_unchanged(self):
        d = self.case(); other = os.path.join(ROOT, "elsewhere"); os.makedirs(other, exist_ok=True); shutil.copy(os.path.join(d, "license.txt"), os.path.join(other, "lic.txt"))
        src = json.loads(rd(os.path.join(d, "source.json"))); src["licenses"][0]["from"] = os.path.join(other, "lic.txt"); wr(os.path.join(d, "source.json"), json.dumps(src).encode())
        before = tree(other); r = self.build(d); self.assertEqual(r.returncode, 0, r.stderr); self.assertEqual(tree(other), before)

if __name__ == "__main__":
    unittest.main(verbosity=1)
