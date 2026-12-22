r"""Route-test rig for Install on Console (test support only): the built page exactly as Classic Cart Studio for Windows shows it, served by
the app's own Background Helper from a temporary data folder, in a headless Edge that carries the desktop session (window.__CCS_DESKTOP,
as the Windows app's host injects it for its own origin), and the console simulated at the device boundary only
(tools/companion/route_test_backend.py: the console test boundary, a stand-in console, the connection check's answer, and HTTP
delay/hold/drop rules for the page's requests). Nothing here reaches a real console, a driver, this computer's installed app data or
another program: every folder the helper is given is a new temporary folder, the console worker is the in-process stand-in, and
Rig.boundary() reports what the helper itself says it uses. Back Up Console's task opens only the test's simulated consoles
(set_backup_consoles), run by the Workbench program a test names (start_backend(extra_env={"CCS_WORKBENCH_EXE": ...})); its USB driver step
answers from set_driver.
    rig = Rig(src_root, site, tmp_parent); rig.start(); ... rig.close()
src_root: the source tree whose app runs (tools/companion and tools/rom-pipeline); site: that tree's built site (build_site_ci.py)."""
from __future__ import annotations
import json, os, secrets, shutil, subprocess, sys, tempfile, time, urllib.request
HERE = os.path.dirname(os.path.abspath(__file__)); TOOLS = os.path.dirname(HERE); sys.path[:0] = [HERE, os.path.join(TOOLS, "companion")]
from studio_harness import EdgeSession, free_port, READY, SETTLED, CALM   # noqa: E402

def elf32_arm(tag: bytes, size: int = 40000) -> bytes:
    """a stand-in for a console program (32-bit ARM ELF header, then filler): packaged and sent to the stand-in console, never run"""
    h = bytearray(52); h[0:4] = b"\x7fELF"; h[4] = 1; h[5] = 1; h[6] = 1; h[16] = 2; h[18] = 40; h[20] = 1
    return bytes(h) + (tag * (size // max(1, len(tag)) + 1))[:size]

class Rig:
    def __init__(self, src_root: str, site: str, tmp_parent: str, width: int = 1600, height: int = 1000, scale: float = 1, name: str = "rig"):
        self.src = os.path.abspath(src_root); self.site = os.path.abspath(site); self.width, self.height, self.scale = width, height, scale
        os.makedirs(tmp_parent, exist_ok=True); self.t = tempfile.mkdtemp(prefix=f"ccs-{name}-", dir=tmp_parent)
        self.port = free_port(); self.token = secrets.token_hex(32); self.proc = None; self.ed = None; self.log = None
        self.rules_file = os.path.join(self.t, "http-rules.json"); self.http_log = os.path.join(self.t, "http-log.jsonl")
        self.conn_file = os.path.join(self.t, "connection.json"); self.standin = os.path.join(self.t, "console")
        self.admit = os.path.join(self.t, "admit.txt"); self.faults = os.path.join(self.t, "faults.json"); self.data = os.path.join(self.t, "data")
        self.delay = os.path.join(self.t, "console-delay.json"); self.backup_consoles = os.path.join(self.t, "backup-consoles.json")
        self.driver = os.path.join(self.t, "driver.json")

    # ---- the helper ----
    def start_backend(self, profile: str = "hakchi-ready", extra_env: dict | None = None):
        comp = os.path.join(self.src, "tools", "companion"); sys.path.insert(0, comp)
        from console_engine import ccs_install as CI
        CI.make_stand_in(self.standin, profile); open(self.admit, "w").write("ok"); self.rules([])
        sim = os.path.join(self.t, "sim-build", "arm-musl-device"); os.makedirs(sim)
        open(os.path.join(sim, "ccs-home-armv7"), "wb").write(elf32_arm(b"home")); open(os.path.join(sim, "ccs-player-armv7"), "wb").write(elf32_arm(b"player"))
        fonts = os.environ.get("CCS_ROUTE_FONTS") or os.path.join(self.t, "fonts")
        if not os.environ.get("CCS_ROUTE_FONTS"):
            os.makedirs(fonts); open(os.path.join(fonts, "sans400_17.ccsf"), "wb").write(b"CCSF2" + bytes(64))
        os.makedirs(self.data)
        cfgp = os.path.join(self.t, "companion.json")
        json.dump({"hakchi_exe": os.path.join(self.t, "no-hakchi", "hakchi.exe"), "port": self.port, "no_launch": True, "exports_dir": os.path.join(self.t, "exports"),
                   "staging_dir": os.path.join(self.t, "staging")}, open(cfgp, "w"))
        # the startup chooser package's own inputs, stand-ins as the console tests give them (test_ccs_install.chooser_standin)
        cho = os.path.join(self.t, "chooser-in"); os.makedirs(os.path.join(cho, "fonts"))
        open(os.path.join(cho, "ccs-home-armv7"), "wb").write(b"\x7fELF\x01 stand-in chooser program for the tests")
        open(os.path.join(cho, "fonts", "silk17.ccsf"), "wb").write(b"CCSF stand-in font for the tests"); open(os.path.join(cho, "fonts", "OFL-Stand-in.txt"), "wb").write(b"stand-in license file for the tests\n")
        env = {k: v for k, v in os.environ.items() if not k.startswith(("CCS_", "NES_"))}
        env.update(CCS_COMPANION_CONFIG=cfgp, CCS_PERSONAL_DIR=os.path.join(self.t, "personal"), CCS_STUDIO_DATA=self.data, CCS_STUDIO_SITE=self.site,
                   CCS_NATIVE_HOME_ROOT=os.path.join(self.t, "native-home"), CCS_SIM_BUILD_WIN=os.path.dirname(sim), CCS_PLAYER_FONTS=fonts,
                   CCS_HOST_TOKEN=self.token, CCS_HOST_PID=str(os.getpid()), PYTHONIOENCODING="utf-8", CCS_TEST_STANDIN=self.standin,
                   CCS_TEST_ADMIT_FILE=self.admit, CCS_TEST_FAULTS_FILE=self.faults, CCS_TEST_HTTP_RULES=self.rules_file, CCS_TEST_HTTP_LOG=self.http_log,
                   CCS_TEST_CONNECTION_FILE=self.conn_file, CCS_TEST_CONSOLE_DELAY_FILE=self.delay, CCS_TEST_BACKUP_CONSOLE=self.backup_consoles, CCS_TEST_DRIVER_FILE=self.driver, CCS_WORKBENCH_SETTINGS=os.path.join(self.t, "workbench-settings.json"),
                   CCS_CHOOSER_PROGRAM=os.path.join(cho, "ccs-home-armv7"), CCS_CHOOSER_FONTS=os.path.join(cho, "fonts"), TEMP=os.path.join(self.t, "tmp"), TMP=os.path.join(self.t, "tmp"))
        os.makedirs(env["TEMP"]); env.update(extra_env or {})
        self.env = env; self.log = open(os.path.join(self.t, "helper.log"), "w", encoding="utf-8")
        self.set_backup_folder(os.path.join(self.t, "backups"))   # never this PC's own Documents folder (the Workbench's default)
        rt = os.path.join(TOOLS, "companion", "route_test_backend.py")
        self.proc = subprocess.Popen([sys.executable, "-u", "-B", rt, "--src", comp, "--headless", "--port", str(self.port)], env=env, stdout=self.log, stderr=subprocess.STDOUT)
        for _ in range(240):
            try:
                with urllib.request.urlopen(f"http://127.0.0.1:{self.port}/api/ping", timeout=1): return
            except Exception: time.sleep(0.25)
        raise RuntimeError("the helper did not start: " + open(os.path.join(self.t, "helper.log"), encoding="utf-8").read()[-1500:])

    def rules(self, rules: list):
        tmp = self.rules_file + ".tmp"; json.dump(rules, open(tmp, "w")); os.replace(tmp, self.rules_file)
    def release(self, name: str): open(self.rules_file + ".release-" + name, "w").write("1")
    def requests(self) -> list:
        try: return [json.loads(x) for x in open(self.http_log, encoding="utf-8") if x.strip()]
        except OSError: return []
    # ---- the stand-in console (read by the helper at each console session): its faults, its speed, its identity, the backup prerequisite ----
    def set_faults(self, faults: dict | None):
        if faults: json.dump(faults, open(self.faults, "w"))
        elif os.path.exists(self.faults): os.remove(self.faults)
    def set_delay(self, seconds: float): json.dump({"change": seconds}, open(self.delay, "w"))
    def set_console(self, **info):
        p = os.path.join(self.standin, "console.json"); j = json.load(open(p, encoding="utf-8")); j.update(info); json.dump(j, open(p, "w", encoding="utf-8"))
    def set_admit(self, ok): open(self.admit, "w").write("engine" if ok == "engine" else "ok" if ok else "refuse")   # "engine": the Workbench engine's own Admission
    def set_backup_consoles(self, backup: str | None = None, prepare: str | None = None):   # the simulated consoles Back Up Console's task opens
        json.dump({k: v for k, v in (("backup", backup), ("prepare", prepare)) if v}, open(self.backup_consoles, "w"))
    def set_usb_look(self, seen: str):   # the console's USB mode a simulated console's Console step sees (without a stand-in worker)
        json.dump({"seen": seen}, open(self.backup_consoles + ".usb-look", "w"))
    def set_driver(self, **spec): json.dump(spec, open(self.driver, "w"))   # the USB driver step's answers ({"check": ..., "setup": ...})
    def set_backup_folder(self, primary: str | None, archive: str | None = None):
        """the Workbench's own settings file as the helper reads it for the backup destination (never written by the app); the second
        copy beside the primary unless given (without an archive_folder entry the Workbench would use this PC's own Documents folder)"""
        if primary and archive is None: archive = os.path.join(primary, "Second Copy")
        with open(self.env["CCS_WORKBENCH_SETTINGS"], "w", encoding="utf-8") as f: json.dump({k: v for k, v in (("primary_folder", primary), ("archive_folder", archive)) if v}, f)
    def driver_steps(self) -> list: return [r["driver"] for r in self.requests() if "driver" in r]
    def connection(self, assessment: dict | None = None, error: str | None = None):
        json.dump({"error": error} if error else {"assessment": assessment} if assessment else {}, open(self.conn_file, "w"))

    def boundary(self) -> dict:
        """what the helper itself uses: its data, personal and native HOME folders and the console worker it would start"""
        logs = os.path.join(self.data, "logs", "companion.log"); line = ""
        try: line = next((x for x in open(logs, encoding="utf-8") if "headless backend listening" in x), "")
        except OSError: pass
        guard = os.path.join(self.src, "tools", "companion", ".console-guard-requests.txt")
        return {"temp_root": self.t, "listening": line.strip(), "data_in_temp": f"data={self.data}" in line, "site": f"site={self.site}" in line,
                "env_in_temp": all(os.path.abspath(self.env[k]).startswith(self.t) for k in ("CCS_STUDIO_DATA", "CCS_PERSONAL_DIR", "CCS_NATIVE_HOME_ROOT", "CCS_COMPANION_CONFIG", "CCS_TEST_STANDIN", "CCS_WORKBENCH_SETTINGS")),
                "guard_log": open(guard, encoding="utf-8").read() if os.path.exists(guard) else ""}

    # ---- the page ----
    def start_page(self, wait_settled: bool = True):
        self.ed = EdgeSession(profile=os.path.join(self.t, "edge-profile"), width=self.width, height=self.height, scale=self.scale)
        self.ed.start(); origin = f"http://127.0.0.1:{self.port}"
        boot = ("(function(){ if(location.origin!==%s) return; var d=Object.freeze({app:'classic-cart-studio',version:'0.13.0',token:%s,port:%d,ready:true}); "
                "Object.defineProperty(window,'__CCS_DESKTOP',{value:d,writable:false,configurable:false,enumerable:false}); })();") % (json.dumps(origin), json.dumps(self.token), self.port)
        self.ed.call("Page.addScriptToEvaluateOnNewDocument", {"source": boot})
        self.ed.navigate(origin + "/nes-catalog.html", READY, timeout=180); self.ed.js(CALM)
        if wait_settled: self.ed.wait_for(SETTLED, timeout=180, what="the Included Games ready")
        return self.ed

    def start(self, **kw):
        self.start_backend(**kw); return self.start_page()

    # ---- a person's input: the control must be on screen and the topmost thing at its centre, then a real mouse click there ----
    def where(self, sel: str):
        return self.ed.js("(()=>{ const e=document.querySelector(%s); if(!e) return null; e.scrollIntoView({block:'nearest',inline:'nearest'}); const r=e.getBoundingClientRect();"
                          " if(!r.width||!r.height) return {hidden:true}; const x=r.left+r.width/2, y=r.top+r.height/2; const t=document.elementFromPoint(x,y);"
                          " return {x, y, top:!!t&&(t===e||e.contains(t)), disabled:!!e.disabled, text:(e.innerText||e.value||'').trim().slice(0,80)}; })()" % json.dumps(sel))
    def click(self, sel: str, timeout: float = 30.0):
        end = time.time() + timeout; w = None
        while time.time() < end:
            w = self.where(sel)
            if w and not w.get("hidden") and w.get("top") and not w.get("disabled"): break
            time.sleep(0.2)
        else: raise AssertionError(f"{sel} is not a visible, enabled control on top ({w})")
        # a separate press of the same control comes after the page's double-click interval (a second click within it is the same activation)
        rest = self.ed.js("(()=>{ const e=document.querySelector(%s), c=e&&e.closest('button,a,[role=button]'), g=typeof WZ_CLICK_GAP==='number'?WZ_CLICK_GAP:0;"
                          " return c&&c._wzAt?Math.max(0, g+100-(Date.now()-c._wzAt)):0; })()" % json.dumps(sel))
        if rest: time.sleep(rest / 1000)
        for t in ("mouseMoved", "mousePressed", "mouseReleased"):
            self.ed.call("Input.dispatchMouseEvent", {"type": t, "x": w["x"], "y": w["y"], "button": "left" if t != "mouseMoved" else "none", "clickCount": 1})
        return w
    def key(self, key: str, code: str | None = None, shift: bool = False):
        vk = {"Tab": 9, "Enter": 13, "Escape": 27, " ": 32, "End": 35, "Home": 36, "ArrowLeft": 37, "ArrowUp": 38, "ArrowRight": 39, "ArrowDown": 40}.get(key, 0)
        for t in ("keyDown", "keyUp"):
            self.ed.call("Input.dispatchKeyEvent", {"type": t, "key": key, "code": code or key, "windowsVirtualKeyCode": vk, "modifiers": 8 if shift else 0,
                                                     **({"text": "\r" if key == "Enter" else key} if t == "keyDown" and key in ("Enter", " ") else {})})
    def wait(self, expr: str, timeout: float = 60.0, what: str | None = None): return self.ed.wait_for(expr, timeout=timeout, what=what)

    def shot(self, path: str):
        os.makedirs(os.path.dirname(path), exist_ok=True); open(path, "wb").write(self.ed.screenshot())

    def close(self, keep: bool = False):
        try:
            if self.ed: self.ed.close()
        finally:
            self.ed = None
            if self.proc:
                self.proc.terminate()
                try: self.proc.wait(20)
                except subprocess.TimeoutExpired: self.proc.kill(); self.proc.wait(10)
                self.proc = None
            if self.log: self.log.close(); self.log = None
            if not keep: shutil.rmtree(self.t, ignore_errors=True)
