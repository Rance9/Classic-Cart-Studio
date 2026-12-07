"""Compile and run the plain-Java checks of the Android shell (test/ShellChecks.java) with a desktop JDK: the shell's own Json, Bridge,
NativeStore, Exchange and Lifecycle sources (the same files the app is built from), no Android classes. This checks the shell's request
contract and storage rules as Java code; it is not a phone, an emulator or Android's WebView.
  python run_checks.py --jdk <extracted JDK> --work <new scratch folder>
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import argparse, os, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
PLAIN = ["Json", "Bridge", "NativeStore", "Exchange", "Lifecycle"]   # the shell classes without Android classes

def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0]); ap.add_argument("--jdk", required=True); ap.add_argument("--work", required=True)
    a = ap.parse_args(argv)
    if os.path.exists(a.work): raise SystemExit(f"{a.work} exists: the checks run in a new folder")
    cls = os.path.join(a.work, "classes"); os.makedirs(cls); tmp = os.path.join(a.work, "tmp"); os.makedirs(tmp)
    src = os.path.join(HERE, "src", "com", "classiccartstudio", "game")
    files = [os.path.join(src, n + ".java") for n in PLAIN] + [os.path.join(HERE, "test", "ShellChecks.java")]
    javac, java = (os.path.join(a.jdk, "bin", n) for n in ("javac", "java"))
    r = subprocess.run([javac, "-encoding", "UTF-8", "-Xlint:all", "-Werror", "-d", cls] + files, capture_output=True, text=True)
    if r.returncode != 0: print(r.stdout + r.stderr); return 2
    r = subprocess.run([java, "-cp", cls, "com.classiccartstudio.game.ShellChecks", tmp], text=True)
    return r.returncode

if __name__ == "__main__": raise SystemExit(main())
