"""The console's USB connection on this computer, for Install on Console's Connect Console step: the check and the repair run in the
console worker installed with the app (ccs-console-worker.exe --connection-check / --connection-repair, the same code as CCS Console
Workbench: tools/console-backup/CcsBackup/Driver/ConnectionCli.cs). The check reads only. The repair is the one the person chose for the
device that was assessed; the worker does it only while that is still the repair for that device, Windows asks for an administrator's
permission, and the worker reads the PC back and checks the connection again before it answers. Nothing here changes a driver itself,
and no answer is taken as a working connection unless the worker's own check after it says so. Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import json, re, subprocess

REPAIRS = ("BindMicrosoftRndis", "Enable", "RestartDevice", "AutomaticAddress")
NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)

def _run(args: list[str], exe: str | None, timeout: int) -> tuple[int, dict | None, str]:
    if exe is None:
        from console_engine.worker_console import worker_exe
        exe = worker_exe()
    if not exe: return -1, None, "The connection check is not part of this installation."
    try: p = subprocess.run([exe] + args, capture_output=True, timeout=timeout, creationflags=NO_WINDOW)
    except subprocess.TimeoutExpired: return -1, None, "The connection check did not finish in time."
    except OSError as e: return -1, None, f"The connection check could not run ({type(e).__name__})."
    try: return p.returncode, json.loads(p.stdout.decode("utf-8")), ""
    except (ValueError, UnicodeDecodeError): return p.returncode, None, "The connection check gave no answer."

def check(memory: str, exe: str | None = None, timeout: int = 60) -> dict:
    """{"ok": True, "assessment": …, "snapshot": …} or {"ok": False, "error": …}; reads only"""
    code, out, err = _run(["--connection-check", "--probe", "--memory", memory], exe, timeout)
    if out is None or code != 0 or not isinstance(out.get("assessment"), dict): return {"ok": False, "error": err or "The connection check failed."}
    return {"ok": True, "assessment": out["assessment"], "snapshot": out.get("snapshot"), "simulated": out.get("simulated") is True}   # (simulated: a test's devices, CCS_CONNECTION_SIMULATE)

def repair(memory: str, instance: str, kind: str, exe: str | None = None, timeout: int = 1800) -> dict:
    """the agreed repair: {"ok": True, "result": the worker's answer (verified / restart_required / permission_refused / changed, with the
    assessment after)} or {"ok": False, "error": …}"""
    if kind not in REPAIRS: return {"ok": False, "error": "Unknown repair."}
    if not isinstance(instance, str) or not re.fullmatch(r"USB\\VID_[0-9A-Fa-f]{4}&PID_[0-9A-Fa-f]{4}\\[^\s\"]{1,200}", instance): return {"ok": False, "error": "That is not a console device."}
    code, out, err = _run(["--connection-repair", "--memory", memory, "--expect-instance", instance, "--expect-repair", kind], exe, timeout)
    if out is None or code not in (0, 1, 4): return {"ok": False, "error": err or f"The repair stopped (exit {code})."}
    return {"ok": True, "result": out, "exit": code}
