"""build_game_web.py: a bundle ships exactly the bytes the package checker checked, and nothing it refused.

The package is the allowed Included Game Thwaite (examples/thwaite, made into a package here with the web, Android and iPhone editions);
the only other bytes are made-up text written here. Each case works on its own copy, in a new temporary folder.
  normal       all three editions build; the bundle's ROM and every package file are the package's declared bytes
  after        a package file replaced (by a hard link to a made-up file) right after the checker finished: the bundle still ships the
               checked bytes, never the replacement (the builder does not open the package again)
  hard link    a ROM or other package file that is a hard link before the check: refused, nothing is left behind
  root link    the package folder itself is a link (a junction) to a real package: refused
  parent link  the folder holding the package is reached through a junction: accepted (the parent is resolved once, as the person has it)
  python tools/game-app/tests/test_build_game_web.py      (CCS_TEST_TMP=<scratch folder>; node on PATH)
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import argparse, hashlib, importlib.util, io, json, os, shutil, subprocess, sys, tempfile, unittest
from contextlib import redirect_stdout

HERE = os.path.dirname(os.path.abspath(__file__)); GA = os.path.dirname(HERE); REPO = os.path.dirname(os.path.dirname(GA))
ROOT = tempfile.mkdtemp(prefix="ccs-webbuild-", dir=os.environ.get("CCS_TEST_TMP") or None)
WASM = os.environ.get("CCS_WEB_WASM")   # optional: a built ccs-player.wasm; otherwise a made-up stand-in file (the player is not run here)

def rd(p):
    with open(p, "rb") as f: return f.read()

def wr(p, b):
    with open(p, "wb") as f: f.write(b)

def rj(p):
    with open(p, encoding="utf-8") as f: return json.load(f)

def sha(p): return hashlib.sha256(rd(p)).hexdigest()

def load_builder():
    spec = importlib.util.spec_from_file_location("ccs_web_builder", os.path.join(GA, "build_game_web.py"))
    m = importlib.util.module_from_spec(spec); spec.loader.exec_module(m); return m

def make_package(where):
    """the Thwaite example with the phone and web editions, made by author_package.py into where/package"""
    src = rj(os.path.join(GA, "examples", "thwaite", "package-source.json"))
    src["distribution"]["modes"] = ["local", "web", "android", "ios"]
    src["platforms"]["android"] = {"application_id": "com.classiccartstudio.thwaite"}; src["platforms"]["ios"] = {"bundle_id": "com.classiccartstudio.thwaite"}
    os.makedirs(where); sp = os.path.join(where, "source.json"); wr(sp, json.dumps(src, indent=1).encode())
    out = os.path.join(where, "package")
    r = subprocess.run([sys.executable, os.path.join(GA, "package", "author_package.py"), "build", sp, out, "--root", REPO], capture_output=True, text=True)
    if r.returncode != 0: raise RuntimeError(r.stdout + r.stderr)
    return out

def wasm_for(where):
    if WASM: return WASM
    p = os.path.join(where, "ccs-player.wasm"); wr(p, b"\0asm\1\0\0\0made-up stand-in, never run"); return p

def build(builder, package, out, mode, wasm):
    with redirect_stdout(io.StringIO()):
        return builder.build(argparse.Namespace(package=package, out=out, mode=mode, wasm=wasm))

def junction(link, target):
    r = subprocess.run(["cmd", "/c", "mklink", "/J", link, target], capture_output=True, text=True)
    if r.returncode != 0: raise unittest.SkipTest("a junction could not be made here: " + r.stdout + r.stderr)

class WebBuild(unittest.TestCase):
    n = 0
    def setUp(self):
        WebBuild.n += 1; self.d = os.path.join(ROOT, f"case{WebBuild.n}"); self.pkg = make_package(self.d); self.wasm = wasm_for(self.d)
        m = rj(os.path.join(self.pkg, "package.json")); self.declared = {f["path"]: f["sha256"] for f in m["files"]}; self.rom = m["rom"]["path"]

    def shipped_ok(self, out):
        for p, s in self.declared.items():
            rel = os.path.join(out, "game", "rom") if p == self.rom else os.path.join(out, "game", "file", *p.split("/"))
            self.assertEqual(sha(rel), s, p)

    def test_normal_all_editions(self):
        for mode in ("web", "android", "ios"):
            out = os.path.join(self.d, "out-" + mode); info = build(load_builder(), self.pkg, out, mode, self.wasm)
            self.shipped_ok(out); self.assertEqual(info["mode"], mode)
            self.assertEqual(os.path.isfile(os.path.join(out, "sw.js")), mode == "web")

    def test_replaced_after_the_check_is_never_shipped(self):
        b = load_builder(); orig = b.checked_into; made_up = os.path.join(self.d, "made-up.json"); wr(made_up, b'{"made_up":"not this package"}')
        for target_rel in ("info/ccs-info.json", self.rom):
            target = os.path.join(self.pkg, *target_rel.split("/")); keep = rd(target)
            def hook(package, game_dir, target=target):
                r = orig(package, game_dir); os.unlink(target); os.link(made_up, target); return r   # the swap happens once the check is done
            b.checked_into = hook
            out = os.path.join(self.d, "out-after-" + target_rel.replace("/", "_")); build(b, self.pkg, out, "web", self.wasm)
            self.shipped_ok(out)   # the checked bytes, not the made-up file
            os.unlink(target); wr(target, keep); b.checked_into = orig

    def test_hard_link_before_the_check_is_refused(self):
        for target_rel in ("info/ccs-info.json", self.rom):
            target = os.path.join(self.pkg, *target_rel.split("/")); other = os.path.join(self.d, "other-name-" + os.path.basename(target))
            os.link(target, other)   # the same bytes, present under a second name outside the package
            out = os.path.join(self.d, "out-hard-" + os.path.basename(target))
            with self.assertRaises(SystemExit) as c: build(load_builder(), self.pkg, out, "android", self.wasm)
            self.assertIn("hard link", str(c.exception)); self.assertFalse(os.path.exists(out), "nothing is left behind")
            os.unlink(other)

    def test_package_folder_that_is_a_link_is_refused(self):
        via = os.path.join(self.d, "package-link"); junction(via, self.pkg)
        out = os.path.join(self.d, "out-rootlink")
        with self.assertRaises(SystemExit): build(load_builder(), via, out, "ios", self.wasm)
        self.assertFalse(os.path.exists(out))

    def test_parent_reached_through_a_junction_is_accepted(self):
        holder = os.path.join(self.d, "holder"); os.makedirs(holder); shutil.copytree(self.pkg, os.path.join(holder, "package"))
        via = os.path.join(self.d, "holder-link"); junction(via, holder)
        out = os.path.join(self.d, "out-parentlink"); build(load_builder(), os.path.join(via, "package"), out, "web", self.wasm); self.shipped_ok(out)

if __name__ == "__main__":
    r = unittest.main(exit=False, verbosity=2).result
    print(f"RESULT {r.testsRun - len(r.failures) - len(r.errors) - len(r.skipped)} / {r.testsRun} passed, {len(r.skipped)} skipped")
    sys.exit(0 if r.wasSuccessful() else 1)
