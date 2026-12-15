"""A console read does not depend on a console package, and every way the transport worker or the console can fail to answer is said
in plain words, with its cause kept on this computer. Through the app's own Worker, its shipped opener (_open_real ->
open_worker_console) and the real transport worker program (ccs-console-worker.exe, as the app bundles it): the program is started as
the app starts it and answers "capabilities"; "connect" is stopped here before it is written, so the program never looks for a console
and no console is reached by this test.
  read       no console package on this computer (as after a fresh installation): the program starts without one, answers, and
             the read goes on to connect; nothing is made in the package's place
  no answer  no link answers: said plainly ("no-answer"), each link tried, the reason kept in the operation record
  stopped    a program that stops before its first answer: said plainly ("helper-failed"), tried once (not again for the next link),
             its exit code and its own error output in the operation record
  change     a change is given the package folder when it exists; a missing or changed package refuses before any program starts;
             a removal, which sends no package file, starts the program without one
  program    the real program itself: it answers with no argument and with an existing folder, and stops (exit 2) with its reason on
             its error output when the folder it is given does not exist
Skipped (never passed) without the program.
  python tools/companion/test_console_helper_start.py [ccs-console-worker.exe]   (or CCS_TEST_CONSOLE_WORKER_EXE)
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import io, json, os, shutil, subprocess, sys, tempfile, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [HERE]
import console_test_guard as guard   # noqa: E402  (first: the controlled console boundary)
from console_engine import ccs_install as CI, worker as W, worker_console as WC   # noqa: E402
from ccs_l10n import T   # noqa: E402
from test_ccs_install import make_package   # noqa: E402

EXE = next((a for a in sys.argv[1:] if a.lower().endswith(".exe")), os.environ.get("CCS_TEST_CONSOLE_WORKER_EXE") or "")
if EXE in sys.argv: sys.argv.remove(EXE)
DEVICE = "test-console-0001"

class ConnectWithheld(RuntimeError):
    """this test's stop at "connect": raised before the request is written, so the program is never asked to look for a console"""

class NoLink(ConnectionError):
    """this test's stand-in for a link that did not answer, raised at "connect" before the request is written"""

class Boundary:
    """the app's own opener, with the real program as the bundled transport worker, every start recorded and "connect" stopped"""
    def __init__(self, at_connect=ConnectWithheld, force_package=None):
        self.at_connect, self.force = at_connect, force_package; self.starts, self.asked, self.at = [], [], []
    def __enter__(self):
        self.saved = (WC.worker_exe, WC.open_worker_console, WC.WorkerConsole.call, subprocess.Popen); me = self; real_popen, real_call = self.saved[3], self.saved[2]
        def popen(args, *a, **k): me.starts.append([str(x) for x in args]); return real_popen(args, *a, **k)
        def call(c, cmd, args=None, raw=False):
            me.asked.append(cmd)
            if cmd == "connect":
                me.at.append({"tier": c.tier, "answered": getattr(c, "answered", None), "running": c.p.poll() is None})
                raise me.at_connect(f"connect stopped by the test ({(args or {}).get('transport')})")
            return real_call(c, cmd, args, raw)
        def opener(kind, package_dir=None, tier="install"): return guard._guarded.original(kind, me.force if me.force is not None else package_dir, tier=tier)
        WC.worker_exe = lambda: EXE; subprocess.Popen = popen; WC.WorkerConsole.call = call; WC.open_worker_console = opener
        return self
    def __exit__(self, *e): WC.worker_exe, WC.open_worker_console, WC.WorkerConsole.call, subprocess.Popen = self.saved

def note(name: str, **k): print(json.dumps({"case": name, **k}, ensure_ascii=False), flush=True)   # the evidence of each case, as it ran

@unittest.skipUnless(EXE and os.path.isfile(EXE), f"SKIPPED: the console worker program is not given ({EXE or 'none'}) (not a pass)")
class T_(unittest.TestCase):
    def setUp(self):
        self.t = tempfile.mkdtemp(prefix="ccs-helper-start-"); os.environ["CCS_WORKBENCH_SETTINGS"] = os.path.join(self.t, "workbench-settings.json")
        self.pkg_root = os.path.join(self.t, "native-home", "console", "current")   # where the app keeps its console package (none was ever prepared)
    def tearDown(self): shutil.rmtree(self.t, ignore_errors=True)
    def worker(self, pkg=None):
        out = io.StringIO(); return W.Worker(os.path.join(self.t, "engine"), out=out, console_package=pkg or self.pkg_root), out
    def ask(self, w, out, cmd, args=None):
        w.handle(json.dumps({"v": 1, "id": "q", "cmd": cmd, "args": args or {}})); return json.loads(out.getvalue().splitlines()[-1])
    def records(self, w):
        d = w.records
        return [json.load(open(os.path.join(d, n), encoding="utf-8")) for n in sorted(os.listdir(d)) if n.startswith("op-")] if os.path.isdir(d) else []
    def stage(self):
        make_package(os.path.join(self.pkg_root, CI.HOME_LAYOUT)); w, out = self.worker(); ev = self.ask(w, out, "home-plan", {})
        self.assertEqual(ev["event"], "result", ev); return w, out, ev["result"]["hash"]

    def test_01_a_read_with_no_console_package_starts_the_worker_and_goes_on_to_connect(self):
        w, out = self.worker(); self.assertFalse(os.path.exists(self.pkg_root))
        with Boundary() as b: ev = self.ask(w, out, "home-inspect")
        note("read_without_package", starts=[s[1:] for s in b.starts], asked=b.asked, at_connect=b.at, event=ev)
        self.assertEqual([s[1:] for s in b.starts], [[]], "one start, with no package argument")
        self.assertEqual(b.asked[:2], ["capabilities", "connect"]); self.assertEqual(b.at, [{"tier": "inspect", "answered": True, "running": True}], "the program answered and was running at connect")
        self.assertEqual((ev["event"], ev["code"]), ("error", "worker-error")); self.assertIn("ConnectWithheld", ev["text"])
        self.assertFalse(os.path.exists(self.pkg_root), "nothing is made in the package's place")

    def test_02_no_console_answering_is_said_in_plain_words(self):
        w, out = self.worker()
        with Boundary(at_connect=NoLink) as b: ev = self.ask(w, out, "home-inspect")
        recs = self.records(w); note("no_console_answers", starts=[s[1:] for s in b.starts], asked=b.asked, event=ev, record=recs[-1] if recs else None)
        self.assertEqual([s[1:] for s in b.starts], [[], []], "each link tried, each start without a package")
        self.assertEqual((ev["event"], ev["code"], ev["text"]), ("error", "no-answer", T("studio.worker.console_no_answer")))
        for word in ("Error", "worker", "prepare", "Prepare"): self.assertNotIn(word, ev["text"])
        self.assertEqual((recs[-1]["kind"], recs[-1]["outcome"]), ("inspect", "not-started")); self.assertIn("ConsoleNoAnswer", recs[-1]["why"]); self.assertIn("NoLink", recs[-1]["last_link"])

    def test_03_a_worker_that_stops_before_answering_is_a_problem_on_this_computer(self):
        w, out = self.worker(); missing = os.path.join(self.t, "no-such-folder")
        with Boundary(force_package=missing) as b: ev = self.ask(w, out, "home-inspect")   # the program is given a folder that does not exist: it stops at once
        recs = self.records(w); note("worker_stops_before_answering", starts=[s[1:] for s in b.starts], asked=b.asked, event=ev, record=recs[-1] if recs else None)
        self.assertEqual(len(b.starts), 1, "tried once: the next link would start the same program"); self.assertEqual(b.at, [], "no connect")
        self.assertEqual((ev["event"], ev["code"], ev["text"]), ("error", "helper-failed", T("studio.worker.helper_not_started")))
        for word in ("Error", "worker", "prepare", "Prepare", "cannot be used"): self.assertNotIn(word, ev["text"])
        r = recs[-1]; self.assertEqual((r["kind"], r["outcome"]), ("inspect", "not-started")); self.assertIn("WorkerNotStarted", r["why"])
        self.assertEqual(r["worker"]["exit_code"], 2); self.assertIn("package folder", r["worker"]["stderr"], "the program's own reason is kept")

    def test_04_a_change_is_given_the_package_when_it_exists_and_refused_without_it(self):
        w, out, h = self.stage(); args = {"plan_hash": h, "device": DEVICE, "operation": "install", "admission": {"ticket": "0" * 32, "operation": "install", "subject": h}}
        with Boundary() as b: ev = self.ask(w, out, "home-execute", args)
        note("install_with_package", starts=[s[1:] for s in b.starts], asked=b.asked, event=ev)
        self.assertEqual([s[1:] for s in b.starts], [["--package", self.pkg_root]], "the package folder is given to a change"); self.assertNotIn("admit", b.asked)
        self.assertIn("ConnectWithheld", ev["text"])
        with open(os.path.join(self.pkg_root, CI.HOME_LAYOUT, "MANIFEST.json"), "a", encoding="utf-8") as f: f.write(" ")   # the package changed after its plan
        with Boundary() as b: ev = self.ask(w, out, "home-execute", args)
        note("install_with_changed_package", starts=b.starts, event=ev)
        self.assertEqual((ev["event"], ev["code"]), ("error", "plan-obsolete")); self.assertEqual(b.starts, [], "refused before any program started")
        shutil.rmtree(os.path.join(self.t, "native-home"))
        with Boundary() as b: evs = [self.ask(w, out, "home-execute", args), self.ask(w, out, "home-plan", {})]
        note("install_without_package", starts=b.starts, events=evs)
        self.assertEqual([e["code"] for e in evs], ["plan-obsolete", "not-found"]); self.assertEqual(b.starts, [], "refused before any program started")
        rv = "c" * 64   # a removal sends no package file: it starts the program without a package (its review and admission are its own)
        with Boundary() as b: ev = self.ask(w, out, "home-uninstall", {"device": DEVICE, "review": rv, "keep_data": True, "admission": {"ticket": "0" * 32, "operation": "uninstall", "subject": rv}})
        note("removal_without_package", starts=[s[1:] for s in b.starts], asked=b.asked, event=ev)
        self.assertEqual([s[1:] for s in b.starts], [[]]); self.assertEqual(b.asked[:1], ["connect"]); self.assertNotIn("admit", b.asked); self.assertIn("ConnectWithheld", ev["text"])

    def test_05_the_opener_says_how_the_program_stopped(self):
        missing = os.path.join(self.t, "no-such-folder")
        with Boundary() as b:
            with self.assertRaises(ConnectionError) as e: guard._guarded.original("ssh", missing, tier="inspect")
        x = e.exception; note("opener_program_stopped", error=f"{type(x).__name__}: {x}", exit_code=getattr(x, "exit_code", None), stderr=getattr(x, "stderr", None))
        self.assertIsInstance(x, WC.WorkerNotStarted); self.assertEqual(x.exit_code, 2); self.assertIn("package folder", x.stderr); self.assertFalse(x.answered)

    def test_06_the_real_program_starts_without_a_package_and_refuses_a_missing_one(self):
        def run(*argv):
            p = subprocess.run([EXE, *argv], input=(json.dumps({"v": 1, "id": "c", "cmd": "capabilities", "args": {}}) + "\n" + json.dumps({"v": 1, "id": "s", "cmd": "shutdown", "args": {}}) + "\n").encode(),
                               capture_output=True, timeout=60, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            lines = [json.loads(x) for x in p.stdout.decode("utf-8", "replace").splitlines() if x.strip()]
            return {"argv": list(argv), "exit": p.returncode, "answers": [(x.get("id"), x.get("event")) for x in lines],
                    "write_tier": "write-tier" in ((next((x for x in lines if x.get("id") == "c"), {}).get("result") or {}).get("features") or []), "stderr": p.stderr.decode("utf-8", "replace").strip()}
        rows = [run(), run("--package", self.t), run("--package", os.path.join(self.t, "no-such-folder"))]
        note("program_start", rows=rows)
        for r in rows[:2]: self.assertEqual((r["exit"], r["answers"], r["write_tier"], r["stderr"]), (0, [("c", "result"), ("s", "result")], True, ""), r)
        self.assertEqual((rows[2]["exit"], rows[2]["answers"]), (2, []), rows[2]); self.assertIn("package folder", rows[2]["stderr"])

if __name__ == "__main__": unittest.main(verbosity=2)
