"""The installer's console, reached through the console transport worker (tools/console-worker: ccs-console-worker.exe, GPL-3.0-or-later, derived
from Hakchi2 CE 3.9.3's clovershell and SSH code). The same operations as the stand-in (ccs_install.FakeConsole), sent as the worker's
typed commands over its line protocol (version 1): the worker composes and quotes every console command itself, checks every path against
its own roots (writes only under /var/lib/ccs and /tmp/ccs) and never takes shell text, a host or a device from here.

open_worker_console is the only way to a real console; the gate is asked first (console_engine.gate in this program; the worker's own
Gate.cs asks again at "connect", before any device is looked for: both tiers are open in this version). A session keeps the tier it was
opened for: one opened to inspect refuses every change here, before the worker is asked, and the worker asks its own write tier again for
each changing command ("write-tier"); every change also needs the backup admission the worker checks ("admit"). The test host (CcsWorker.Tests.exe --serve-busybox, test project only)
serves the same protocol with the console's own BusyBox running in a disposable folder: a stand-in, constructed with simulated=True by the
tests, never by the application. Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import base64, hashlib, json, os, re, secrets, subprocess, threading
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
from . import gate

# the console's automatic demo as the worker names it ("PID START SHA-256": its process number, start time in clock ticks and the SHA-256
# of its arguments; DemoCheck.Identity)
DEMO_ID_RE = re.compile(r"\A[1-9][0-9]{0,9} [0-9]{1,20} [0-9a-f]{64}\Z")

PROTOCOL = 1
MAX_B64 = 600_000   # a file sent inline (the worker's line limit is 1,000,000 bytes); larger files go by their place in the package
HOOK_OVERLAY = "/var/lib/hakchi/rootfs"   # hakchi's overlay: the install method's files are read there (the worker's read places)

class WorkerError(OSError):
    def __init__(self, code: str, text: str, why: str | None = None): self.code = code; self.why = why; super().__init__(f"{code}: {text}")

class ConsoleLinkLost(ConnectionError):
    """the worker answered that its connection to the console is gone or did not answer in time (code: connection-lost, timeout or
    not-connected)"""
    def __init__(self, code: str, text: str): self.code = code; super().__init__(f"{code}: {text}")

def _raise(code: str, text: str, why: str | None = None):
    if code == "cancelled": raise ConnectionError(T("studio.worker_console.canceled_transfer_stopped_before_file_complete"))   # (US wording; the worker's own text is not shown)
    if code in ("connection-lost", "timeout", "not-connected"): raise ConsoleLinkLost(code, text)
    if code == "exists": raise FileExistsError(text)
    if code == "physical-disabled": raise gate.GateClosed("install", text)
    if code == "path-refused": raise PermissionError(text)
    if code == "pointer-changed":
        from .ccs_install import PointerChanged
        raise PointerChanged(text)
    raise WorkerError(code, text, why)

class ReadOnlySession(gate.GateClosed):
    """a change asked of a console session opened to inspect: refused here, whatever the gate says (the worker answers physical-disabled too)"""
    def __init__(self, what: str): self.tier = "install"; PermissionError.__init__(self, T("studio.worker_console.console_session_opened_inspect_never_changes", what=what))

STDERR_KEEP = 4000   # the last bytes of the worker's own error output kept for this computer's records (never shown as the reason)

class WorkerEnded(ConnectionError):
    """the transport worker stopped answering: its output ended. exit_code (None while it was still running) and stderr (the end of
    its own error output) say why, for this computer's records; answered: whether it had answered anything in this session"""
    def __init__(self, text: str, exit_code=None, stderr: str = "", answered: bool = False):
        super().__init__(text); self.exit_code, self.stderr, self.answered = exit_code, stderr, answered
    def diagnostics(self) -> dict: return {"exit_code": self.exit_code, "stderr": self.stderr}

class WorkerNotStarted(WorkerEnded):
    """the transport worker did not start, or stopped before its first answer: no console was asked anything in this session (a
    problem on this computer, never a finding about the console)"""

class WorkerMissing(WorkerNotStarted, FileNotFoundError):
    """the transport worker is not part of this program (a source run, or an incomplete installation): nothing was started"""

class WorkerConsole:
    """one worker process, one console session; every call is one request and its one answer (progress events are passed to on_progress)"""
    kind = "worker"
    def __init__(self, proc: subprocess.Popen, simulated: bool, kind: str = "worker", package_root: str | None = None, on_progress=None, tier: str = "install"):
        self.p, self.simulated, self.kind = proc, simulated, kind; self.n = 0; self.lock = threading.Lock(); self.on_progress = on_progress
        self.tier = tier   # what the session was opened for: "inspect" (reads only) or "install" (a stand-in from the tests is always simulated)
        self.package_root = os.path.abspath(package_root) if package_root else None   # the folder the worker was given (--package)
        self.writes: list[str] = []; self.written_bytes = 0; self._ident = None; self.answered = False
        self.fence = None   # this session's operation word on the console (request_begin)
        self._err = bytearray(); self._err_reader = None
        if getattr(proc, "stderr", None) is not None:   # its error output is read all the time (a full pipe would stop it), the end kept
            self._err_reader = threading.Thread(target=self._read_stderr, daemon=True, name="console-worker-stderr"); self._err_reader.start()
    def _read_stderr(self):
        try:
            for chunk in iter(lambda: self.p.stderr.read1(4096) if hasattr(self.p.stderr, "read1") else self.p.stderr.read(4096), b""):
                self._err += chunk; del self._err[:-STDERR_KEEP]
        except (OSError, ValueError): pass
    def stderr_text(self) -> str:
        if self._err_reader is not None: self._err_reader.join(2)   # whatever it wrote before it stopped
        return bytes(self._err).decode("utf-8", "replace").strip()
    def _ended(self) -> WorkerEnded:
        """the worker's output ended: how it stopped (its exit code, the end of its error output), as an exception"""
        try: code = self.p.wait(5)
        except subprocess.TimeoutExpired: code = None
        cls = WorkerEnded if self.answered else WorkerNotStarted
        return cls(T("studio.worker_console.console_worker_ended"), exit_code=code, stderr=self.stderr_text(), answered=self.answered)
    def call(self, cmd: str, args: dict | None = None, raw: bool = False) -> dict:
        with self.lock:
            self.n += 1; rid = f"r{self.n}"
            try: self.p.stdin.write((json.dumps({"v": PROTOCOL, "id": rid, "cmd": cmd, "args": args or {}}) + "\n").encode()); self.p.stdin.flush()
            except OSError: raise self._ended() from None   # it has already stopped: said with how it stopped
            while True:
                line = self.p.stdout.readline()
                if not line: raise self._ended()
                ev = json.loads(line); self.answered = True
                if ev.get("id") != rid: continue
                if ev.get("event") == "progress":
                    if self.on_progress: self.on_progress(ev)
                    continue
                if ev.get("event") == "result": return ev.get("result") or {}
                if raw: return {"error": ev.get("code"), "text": ev.get("text"), **({"why": ev["why"]} if isinstance(ev.get("why"), str) else {})}
                _raise(str(ev.get("code")), str(ev.get("text")), ev.get("why") if isinstance(ev.get("why"), str) else None)
    def close(self):
        try: self.call("shutdown")
        except Exception: pass
        for s in (self.p.stdin, self.p.stdout) + (() if self._err_reader is not None else (self.p.stderr,)):   # (the reader closes its own)
            try: s and s.close()
            except OSError: pass
        try: self.p.wait(15)
        except subprocess.TimeoutExpired: self.p.kill(); self.p.wait(10)
        if self._err_reader is not None:
            self._err_reader.join(5)
            try: self.p.stderr.close()
            except OSError: pass
    # reading
    def identity(self, fresh: bool = False) -> dict:
        """the console's identity as hakchi's own identification reads it (the worker's identify); fresh: read again now, not the session's
        first answer (the installer does at each commit point, so another console answering is noticed)"""
        if self._ident is None or fresh:
            r = self.call("identify"); self._ident = {"kernel": r.get("kernel"), "hakchi": r.get("hakchi_version"), "system": r.get("system"), "hwid": r.get("hwid"),
                                                      "can_interact": r.get("can_interact"), "custom_firmware": r.get("custom_firmware"),
                                                      "board": r.get("board"), "region": r.get("region"), "data_mount": r.get("data_mount"), "simulated": self.simulated}
        return self._ident
    def free_bytes(self, path: str) -> int: return int(self.call("df", {"path": "/var/lib"})["free_bytes"])
    def stat(self, path: str) -> dict:
        r = self.call("stat", {"path": path}); return {k: r[k] for k in ("type", "size", "target") if r.get(k) is not None}
    def exists(self, path: str) -> bool: return self.stat(path)["type"] != "none"
    def readlink(self, path: str) -> str | None: s = self.stat(path); return s.get("target") if s["type"] == "link" else None
    def listdir(self, path: str) -> list[str]:
        r = self.call("list", {"path": path}, raw=True)
        if r.get("error") == "not-a-folder": return []
        if r.get("error"): _raise(r["error"], r.get("text", ""))
        return sorted(r.get("names") or [])
    def sha256(self, path: str) -> str | None: return (self.call("sha256", {"paths": [path]}).get("hashes") or {}).get(path)
    def sha256_many(self, paths: list[str]) -> dict:
        """each path's SHA-256 in one request (None: not a regular file); at most 256 paths, as the worker takes them"""
        h = self.call("sha256", {"paths": list(paths)}).get("hashes") or {}
        if any(p not in h for p in paths): raise ValueError("the console did not answer for every file")
        return {p: h[p] for p in paths}
    def menu_refs(self, names: list[str]) -> dict:
        """read only: the console's menu entries (.desktop files in hakchi's folders on the data storage and on a USB drive or SD card) that
        name one of this program's copies ("pkg/COPY" or "games/COPY"): the worker's menu-refs, {"roots", "refs": [{"name", "sha256",
        "path"}], "unreadable", "complete"}"""
        return self.call("menu-refs", {"names": list(names)})
    def menu_list(self) -> dict:
        """read only: every menu entry the console's menus can list (hakchi's folders on the data storage and on a USB drive or SD card,
        and the console's own system image when it is mounted read-only) with its first Name, Code and Exec lines, and the game folders
        under the console's saves that hold something: the worker's menu-list, {"roots", "entries": [{"path", "code", "name", "exec"}],
        "more", "saves", "unreadable", "linked", "complete"}"""
        return self.call("menu-list")
    def read(self, path: str, max_bytes: int = 1_000_000) -> bytes | None:
        r = self.call("read", {"path": path, "max_bytes": min(max_bytes, 1_000_000)}, raw=True)
        if r.get("error") in ("not-a-file", "too-large"): return None
        if r.get("error"): _raise(r["error"], r.get("text", ""))
        return base64.b64decode(r.get("b64") or "")
    def read_chunk(self, path: str, offset: int, length: int) -> dict | None:
        """one bounded piece of a file (the worker's chunked read: whole 4,096-byte blocks, at most 262,144 bytes per answer)"""
        r = self.call("read", {"path": path, "offset": offset, "length": length}, raw=True)
        if r.get("error") == "not-a-file": return None
        if r.get("error"): _raise(r["error"], r.get("text", ""))
        d = base64.b64decode(r.get("b64") or "")
        if len(d) != r.get("size") or r.get("offset") != offset or not isinstance(r.get("file_size"), int): raise WorkerError("bad-answer", T("studio.worker_console.worker_s_answer_at_does_not", path=path, offset=offset))
        return {"data": d, "file_size": r["file_size"]}
    def sync(self, drop_caches: bool = False):
        r = self.call("sync", {"drop_caches": bool(drop_caches)})
        if r.get("synced") is not True: raise WorkerError("not-synced", T("studio.worker_console.console_did_not_confirm_sync"))
    def save_state(self, keys: list[str]) -> dict:
        """read only: the cartridge saves of Classic Cart Studio's game player under /var/lib/ccs/data/saves for these save folder names
        (64 lowercase hex, at most 48): the worker's save-state, {"chain": "ok" when /var/lib/ccs, its data folder and saves are plain
        folders, "players": how many game players run, "screen": {"menu", "manager", "held", "kind", "usual": the console shows its usual
        menu and nothing else runs, ...}, "keys": {name: {"dir", "dir_id": its number, "dir_uid", "dir_safe": a real folder, root's, that
        only root can change, "file", "size", "mode", "uid", "gid", "file_id", "sha256", "nlink"}}}. No lock is taken, nothing is followed
        through a link and nothing is changed"""
        r = self.call("save-state", {"keys": list(keys)})
        if not isinstance(r.get("keys"), dict) or r.get("chain") is None: raise WorkerError("bad-answer", "save-state")
        return r
    # changing: each asks the write tier first (a real session opened to inspect never writes; the stand-in is the tests' own)
    def _write(self, what: str):
        if self.simulated is True: return
        if self.tier != "install": raise ReadOnlySession(what)
        gate.require("install", what)
    def put(self, path: str, data: bytes, mode: str = "0o644", source: str | None = None) -> str:
        self._write("put"); h = hashlib.sha256(data).hexdigest(); a = {"path": path, "mode": {"0o644": "0644", "0o755": "0755"}[mode], "sha256": h}
        rel = os.path.relpath(os.path.abspath(source), self.package_root).replace(os.sep, "/") if source and self.package_root else None
        if rel and not rel.startswith(".."): a["source"] = rel   # the worker reads it inside its own package folder and checks the hash
        elif len(data) <= MAX_B64: a["b64"] = base64.b64encode(data).decode()
        else: raise WorkerError("too-large", T("studio.worker_console.larger_files_sent_their_place_package", path=path))
        r = self.call("put", a); self.writes.append(path); self.written_bytes += len(data); return r.get("sha256") or ""
    def mkdir(self, path: str): self._write("mkdir"); self.call("mkdir", {"path": path}); self.writes.append(path + "/")
    def rmdir(self, path: str): self._write("rmdir"); self.call("rmdir", {"path": path}); self.writes.append("-" + path + "/")
    def rename(self, a: str, b: str): self._write("rename"); self.call("rename", {"from": a, "to": b}); self.writes.append(b)
    def remove(self, path: str, sha256: str) -> bool:
        self._write("remove"); r = self.call("remove", {"path": path, "sha256": sha256}); ok = bool(r.get("removed"))
        if ok: self.writes.append("-" + path)
        return ok
    def save_write(self, key: str, data: bytes, expect: dict, attempt: str, owner: str | None = None, clean: list | None = None) -> dict:
        """one cartridge save sent to the console (the worker's save-write): data becomes /var/lib/ccs/data/saves/KEY/cart.sav in one rename
        on the same storage, only while the file there is still exactly expect ({"sha256", "size", "file_id", "mode", "uid", "gid",
        "dir_id"?} as save_state read it, or {"absent": True, "dir_id"?: the folder's number or "none"}), its save folder is still that real
        folder, root's alone, no game player, Nintendo emulator or other program runs and the console shows its usual menu (owner: the menu
        paused by that operation instead); the game player's own locks of the folder are held from before the file is staged until it is
        read back; the file carries the sync's mark; a new save folder is the only folder it makes; the owner and access stay as they were;
        read back before it answers. One request of this session's operation (its word, request_begin). Its answer: {"result":
        "committed", "sha256", "size", "file_id", "mode", "uid", "gid", "mark", "players_after", "made_dir"}. Refusals (WorkerError code):
        save-busy (why: home, game, chooser, program, not-ready, menu-running, paused-other), save-folder, save-changed, save-staging,
        save-unmarked (the console could not give the file the mark: nothing changed), no-space, write-failed, cancelled, save-unconfirmed.
        clean: earlier attempts' ids (at most 8) whose staging copy in that save folder, a plain file, is removed first"""
        self._write("save-write")
        if len(data) > MAX_B64: raise WorkerError("too-large", "save-write")   # (every layout the player keeps is smaller: Mapper 30 flash is 524,800 bytes)
        a = {"key": key, "b64": base64.b64encode(data).decode(), "sha256": hashlib.sha256(data).hexdigest(), "size": len(data),
             "expect": dict(expect), "attempt": attempt, "fence": self._word(), **({"owner": owner} if owner else {}), **({"clean": list(clean)} if clean else {})}
        r = self.call("save-write", a); self.writes.append(f"/var/lib/ccs/data/saves/{key}/cart.sav"); self.written_bytes += len(data)
        if r.get("result") != "committed" or r.get("sha256") != a["sha256"] or r.get("size") != len(data): raise WorkerError("save-unconfirmed", "save-write")
        return r
    def set_pointer(self, path: str, value: str, expect: str | None = None):
        self._write("pointer"); self.call("pointer", {"path": path, "value": value, **({"expect": expect} if expect else {})}); self.writes.append(path)
    # hakchi's own package commands (pack_install / pack_uninstall through the worker). Only the add-on packages (CCS Mod, CCS Nucleus and
    # its startup chooser) are installed, and only the exact builds the worker pins (the same bytes the CCS Console Workbench's preparation
    # image carries); the earlier start-up module "ccs-home" is only read and removed
    def pack_install(self, name: str, hmod: bytes):
        self._write("module-install")
        self.call("module-install", {"name": name, "hmod": {"b64": base64.b64encode(hmod).decode(), "sha256": hashlib.sha256(hmod).hexdigest()}}); self.writes.append(f"hakchi:pack_install {name}")
    def pack_files(self, name: str) -> dict:
        """the earlier start-up module's files as hakchi's uninstall list names them, with their SHA-256 now ({} when not listed)"""
        r = self.call("module-files", {"name": name}); return dict(r.get("files") or {}) if r.get("present") else {}
    def method_files(self, name: str) -> dict | None:
        """a CCS add-on package as the console holds it: None when hakchi does not list it; else its VERSION's package id and the SHA-256 now of
        every file its own FILES list names"""
        r = self.call("module-files", {"name": name})
        return {"package": r.get("package"), "files": dict(r.get("files") or {})} if r.get("present") else None
    def pack_uninstall(self, name: str): self._write("module-uninstall"); self.call("module-uninstall", {"name": name}); self.writes.append(f"hakchi:pack_uninstall {name}")
    def nucleus_start(self, default: str, chooser: str, home: str, selection: str = "default", timeout: str = "10") -> str:
        """what opens at power-on, by CCS Nucleus's own command on the console (the worker's nucleus-start: "ccs-nucleus start DEFAULT CHOOSER
        HOME SELECTION TIMEOUT", only while hakchi lists CCS Nucleus); its result line (the worker raises for anything but its success)"""
        self._write("nucleus-start")
        r = self.call("nucleus-start", {"default": default, "chooser": chooser, "home": home, "selection": selection, "timeout": str(timeout)})
        self.writes.append("ccs-nucleus:start"); return str(r.get("result") or "")
    def collections(self, command: str, stage: str | None = None) -> str:
        """the console program for Hakchi games (the worker's collections: where, check STAGE, apply STAGE, remove, status, retire STAGE,
        unretire STAGE), only the exact program and library the worker pins, in the folder named by the program's pin; its output (its lines
        and its result line, success or not: the caller reads the result line). apply, remove, retire and unretire change the console"""
        changes = command in ("apply", "remove", "retire", "unretire")
        if changes: self._write("collections")
        r = self.call("collections", {"command": command, **({"stage": stage} if stage else {})})
        if changes: self.writes.append(f"ccs-collections:{command}")
        return str(r.get("output") or "")
    def overlay_sha256(self, path: str) -> str | None: return self.sha256(HOOK_OVERLAY + path)
    def overlay_read(self, path: str) -> bytes | None: return self.read(HOOK_OVERLAY + path, 65536)
    # the console's storage, read only (the worker's storage): for the review's chart (console_storage.py)
    def storage_layout(self) -> dict:
        """{"partitions", "mounts", "df"}: the lines of the console's partition list, its mounted file systems and their df -k figures"""
        r = self.call("storage", {"part": "layout"})
        return {k: [x for x in (r.get(k) or []) if isinstance(x, str)] for k in ("partitions", "mounts", "df")}
    def storage_use(self, roots: list[str]) -> dict:
        """{root: the lines of du -x -k -d 1 of that folder, or None when its answer was not whole}, for the worker's fixed folders only"""
        r = self.call("storage", {"part": "use", "roots": list(roots)}); du = r.get("du") or {}
        return {k: ([x for x in du[k] if isinstance(x, str)] if isinstance(du.get(k), list) else None) for k in roots}
    # the console's menu and its own Auto-Shutdown setting (the worker's menu-state, menu-pause, menu-resume, auto-shutdown, auto-shutdown-set)
    def menu_state(self) -> dict:
        """read only: {"manager": the menu manager (clover-mcp, which keeps Auto-Shutdown's timer) runs, "menu": its menu runs, "paused_here":
        this program's mark that it paused the menu is in the console's memory, "paused_by": the operation the mark names (None: none),
        "paused_token": the pause request's token the mark carries (written once that request's stop finished; None: none)}"""
        r = self.call("menu-state"); by = r.get("paused_by"); tk = r.get("paused_token")
        return {"manager": r.get("manager") is True, "menu": r.get("menu") is True, "paused_here": r.get("paused_here") is True, "paused_by": by if isinstance(by, str) else None,
                "paused_token": tk if isinstance(tk, str) else None}
    def request_begin(self) -> dict:
        """an operation begins on the console (the worker's request-begin): only while no earlier request of this program that pauses or
        starts the menu, or writes Auto-Shutdown, still runs there (the worker's request-outstanding otherwise: the console itself tells,
        by the lock each such request holds until it and everything it started have ended). Its new word is the one the console acts on
        from then on: a request of an earlier operation does nothing, whenever it starts (request-superseded)"""
        self._write("request-begin"); self.fence = None; w = secrets.token_hex(8)
        r = self.call("request-begin", {"fence": w}); self.fence = w
        return dict(r)
    def _word(self) -> str:
        if self.fence is None: self.request_begin()
        return self.fence
    def menu_pause(self, owner: str | None = None, token: str | None = None, demo: str | None = None) -> dict:
        """the console's menu paused by hakchi's own uistop and checked gone, this program's mark naming owner (the operation) and, once
        both are gone, carrying token (this request's own): {"paused": this call paused it, "already": neither ran}. When the menu is not
        on the TV nothing is written or ended, and the answer says why: "state" "not-ready" (the menu is still starting or changing
        screens), "demo" (the console's automatic demo alone holds the screen; "demo": its identity, for the demo pause) or "program" (a
        program holds the screen; "kind": game, ccs-home, chooser, program, or unclear: a Nintendo emulator whose launch could not be
        told), with what the console showed ("screen": the screen's program names, "screen_count", "restart_pending", "menu_switch",
        "manager_count", "menu_count", "screen_modes": each emulator's mode as booleans, never its arguments). demo: the identity an
        earlier answer gave; that same demo, checked again in the same command, is ended for the pause (the menu's own stop), anything
        different is "not-ready" ("demo_changed"). Nothing is done while an earlier request still runs (request-outstanding)"""
        if demo is not None and DEMO_ID_RE.match(demo) is None: raise ValueError("bad-args")
        self._write("menu-pause"); r = self.call("menu-pause", {"fence": self._word(), **({"owner": owner} if owner else {}), **({"token": token} if token else {}), **({"demo": demo} if demo else {})})
        if r.get("paused"): self.writes.append("menu:pause")
        out = {"paused": r.get("paused") is True, "already": r.get("already") is True, **({"demo_ended": True} if r.get("paused") is True and r.get("demo") is True else {})}
        if r.get("state") in ("not-ready", "program", "demo"):
            dm = r.get("demo") if r.get("state") == "demo" and isinstance(r.get("demo"), str) and DEMO_ID_RE.match(r["demo"]) else None
            if r["state"] == "demo" and dm is None: raise ValueError("bad-answer: the demo's identity")
            out |= {"state": r["state"], "kind": r.get("kind") if r.get("kind") in ("game", "ccs-home", "chooser", "program", "unclear") else None,
                    "screen": [x for x in (r.get("screen") or []) if isinstance(x, str)][:6],
                    **{k: int(r[k]) for k in ("screen_count", "manager_count", "menu_count") if isinstance(r.get(k), int) and not isinstance(r.get(k), bool)},
                    "restart_pending": r.get("restart_pending") is True, "menu_switch": r.get("menu_switch") is True,
                    "screen_modes": [{k: v for k, v in x.items() if isinstance(v, bool) or k == "mode" and v in ("game", "demo", "unknown", "other")} for x in (r.get("screen_modes") or []) if isinstance(x, dict)][:6],
                    **({"demo": dm} if dm else {}), **({"demo_changed": True} if r.get("demo_changed") is True else {})}
        return out
    def menu_resume(self, owner: str | None = None) -> dict:
        """the console's menu started again by hakchi's own restart request, only when this program's mark names owner (the worker's
        not-paused-here or not-ours otherwise): {"started": it runs now, "already": it already ran}"""
        self._write("menu-resume"); r = self.call("menu-resume", {"fence": self._word(), **({"owner": owner} if owner else {})}); self.writes.append("menu:resume")
        return {"started": r.get("started") is True, "already": r.get("already") is True}
    def auto_shutdown(self) -> dict:
        """read only: the console's Auto-Shutdown setting and this program's record of the choice made in it (the worker's auto-shutdown)"""
        return dict(self.call("auto-shutdown"))
    def menu_save(self) -> dict:
        """read only: the console's menu's own save, its check value and this program's second name of an earlier save (the worker's
        auto-shutdown with "menu"): {"folder": "dir", "none" or "other", "json", "hash", "old": none, link, other, large or file, with
        "json_b64", "hash_b64", "old_b64" for a file}"""
        return dict(self.call("auto-shutdown", {"menu": True}))
    def auto_shutdown_set(self, value: str, expect: str, record: str, record_expect: str = "keep", menu: dict | None = None) -> dict:
        """the console's Auto-Shutdown as reviewed, only while the menu is paused and only over what was read (expect: "absent" or the
        setting's SHA-256, always checked): the setting (seconds, "0" never; "keep"), the menu's own save with its first-Settings flag set
        (menu: {"json_sha256", "hash_sha256"} read, {"json_b64", "hash"} written; None: kept) and this program's record ("on" or "off" over
        record_expect "none", "on" or "off"; "keep"); all read back"""
        self._write("auto-shutdown-set")
        r = self.call("auto-shutdown-set", {"fence": self._word(), "value": value, "expect": expect, "record": record, "record_expect": record_expect, **({"menu": menu} if menu else {})}); self.writes.append("auto-shutdown")
        return dict(r)

def worker_exe() -> str | None:
    """the transport worker installed with the app (console-worker inside the bundle, covered by its file list), never a path from a client"""
    import sys
    base = os.path.join(getattr(sys, "_MEIPASS", os.path.dirname(os.path.abspath(sys.executable))), "console-worker")
    exe = os.path.join(base, "ccs-console-worker.exe")
    return exe if getattr(sys, "frozen", False) and os.path.isfile(exe) else None

def open_worker_console(kind: str, package_dir: str | None = None, tier: str = "install") -> WorkerConsole:
    """a real console through the shipped worker (kind: the transport, "ssh" or "clovershell"; tier: what the session is for, "inspect" or
    "install"): the gate is asked here first, and by the worker's own gate at "connect", before any device is looked for"""
    if tier not in ("inspect", "install"): raise ValueError("tier: inspect or install")
    if kind not in ("ssh", "clovershell"): raise ValueError(f"unknown console transport {kind!r}")
    gate.require(tier, f"open a {kind} console")
    exe = worker_exe()
    if not exe: raise WorkerMissing(T("studio.worker_console.console_worker_not_installed_app"))
    try:
        p = subprocess.Popen([exe] + (["--package", package_dir] if package_dir else []), stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                             creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))   # a helper without a window: it speaks only through its pipes
    except OSError as e: raise WorkerNotStarted(T("studio.worker_console.console_worker_ended"), stderr=f"{type(e).__name__}: {e}") from e   # (Windows refused to start it)
    c = WorkerConsole(p, simulated=False, kind=kind, package_root=package_dir, tier=tier)
    try:
        if tier == "inspect" and "write-tier" not in (c.call("capabilities").get("features") or []):   # before connect: a worker that cannot keep a session read-only is not used
            raise gate.GateClosed("install", T("studio.worker_console.console_worker_does_not_ask_write"))
        c.call("connect", {"transport": kind})
    except BaseException: c.close(); raise
    return c
