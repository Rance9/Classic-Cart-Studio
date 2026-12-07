"""Install on Console's connection check and repair in the backend (console_connection.py): what it asks the console worker, and what it
refuses to ask. The worker itself is replaced by a recorder; the worker's own code is tested in the engine's connection group
(tools/console-backup/CcsBackup.Tests/TestsConnection.cs).
  python test_console_connection.py      Exit 0 = PASS. Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import json, os, subprocess, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import console_connection as cc

calls = []; answers = []
class P:
    def __init__(self, code, out): self.returncode, self.stdout = code, out
def fake_run(args, **kw):
    calls.append((args, kw)); code, obj = answers.pop(0)
    return P(code, json.dumps(obj).encode("utf-8") if obj is not None else b"not json")
cc.subprocess.run = fake_run
passed = failed = 0
def check(ok, what):
    global passed, failed
    print(("ok   " if ok else "FAIL ") + what); passed += ok; failed += (not ok)

EXE = r"C:\fake\ccs-console-worker.exe"; MEM = r"C:\fake\connection-repair.json"; CON = r"USB\VID_04E8&PID_6863\5&1A2B3C&0&4"
answers.append((0, {"assessment": {"state": "WrongDriver", "repair": "BindMicrosoftRndis", "usable": False}, "snapshot": {}}))
r = cc.check(MEM, exe=EXE)
a, kw = calls[-1]
check(r["ok"] and r["assessment"]["state"] == "WrongDriver" and a == [EXE, "--connection-check", "--probe", "--memory", MEM] and kw.get("creationflags") == cc.NO_WINDOW,
      "check: the worker's read-only check with the probe and the memory file, without a window; its assessment is returned")
answers.append((0, None)); r = cc.check(MEM, exe=EXE)
check(not r["ok"], "check: a worker answer that is not JSON is a failure, never a state")
n = len(calls)
for bad in ("Uninstall", "", "BindMicrosoftRndis;x"):
    r = cc.repair(MEM, CON, bad, exe=EXE); check(not r["ok"] and len(calls) == n, f"repair: an unknown repair {bad!r} is refused before the worker is asked")
for bad in ("", "C:\\Windows", "USB\\VID_04E8&PID_6863\\x\" --other", None, 5):
    r = cc.repair(MEM, bad, "Enable", exe=EXE); check(not r["ok"] and len(calls) == n, f"repair: a device name that is not one USB device instance ({bad!r}) is refused before the worker is asked")
answers.append((0, {"verified": True, "after": {"state": "Ready", "usable": True}}))
r = cc.repair(MEM, CON, "BindMicrosoftRndis", exe=EXE); a, kw = calls[-1]
check(r["ok"] and r["result"]["verified"] and a == [EXE, "--connection-repair", "--memory", MEM, "--expect-instance", CON, "--expect-repair", "BindMicrosoftRndis"] and kw.get("timeout") == 1800,
      "repair: the worker is asked for exactly the agreed repair on exactly that device (it waits for Windows' permission prompt)")
answers.append((4, {"changed": True, "assessment": {"state": "Ready"}}))
r = cc.repair(MEM, CON, "Enable", exe=EXE)
check(r["ok"] and r["result"]["changed"] and r["exit"] == 4, "repair: a device that changed before anything was done comes back as 'changed' (exit 4), not as a failure or a success")
answers.append((7, {"x": 1}))
r = cc.repair(MEM, CON, "Enable", exe=EXE)
check(not r["ok"], "repair: any other exit code is a failure")
src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "ccs_backend.py"), encoding="utf-8").read()
check("launch=False)   # never opens Hakchi2 CE" in src and 'if path == "/api/install-driver":' in src and "return self._json(410," in src,
      "backend: preparing never opens Hakchi2 CE, and Hakchi2 CE's own driver installer is never run (410)")
print(f"RESULT {passed}/{passed + failed}"); sys.exit(0 if failed == 0 else 1)
