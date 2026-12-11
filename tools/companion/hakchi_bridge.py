"""PC-side bridge between a validated schema-3 collection manifest and Hakchi2 CE 3.9.3's portable folder.

Everything here is PC-only. It never talks to the console. It changes exactly two things inside the hakchi portable
tree, transactionally and with a rollback snapshot: (1) config/config.json -> gamesCollectionSettings.NES.OriginalGames
(the checked factory games) and .SelectedGames (the checked custom games); (2) folders games/<code>/ for additional games
managed by this integration (each carries a nes-classic-catalog.json ownership marker). Nothing else in the tree is
touched; unrelated custom games keep their folders (they are only unchecked, because the manifest is exclusive).

Reconciliation, not import: every apply() computes the desired state from the manifest and the authoritative project
data (reports/catalog.json, reports/builtin.json, the payload store), diffs it against the current PC-side state, and
makes only the changes needed. Running the same manifest twice is a no-op apart from a new audit record.
"""
from __future__ import annotations
import os, sys, json, hashlib, time, shutil, re, sqlite3, subprocess, threading, zlib
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
HERE = os.path.dirname(os.path.abspath(__file__))
PIPE = os.path.normpath(os.path.join(HERE, "..", "rom-pipeline"))
sys.path.insert(0, PIPE)
from common import PROJECT, REPORTS, DB_PATH, fmt_size, SITE_ROOT, DATA_ROOT, DEV_MODE, FROZEN, site_path, data_path, art_alias  # noqa: E402
from import_selected import builtin_class, factory_reference, SCHEMAS, V3_POLICIES  # noqa: E402
from manifest_v4 import SCHEMA4, normalize as normalize_manifest, validate_v4  # noqa: E402
from library_lookup import resolve as resolve_version, evidence_header  # noqa: E402
try:
    from PIL import Image
except ImportError:  # art is optional
    Image = None

HAKCHI_SHA256 = "8e1fe79585ae2aceacab21157d10a74e0b3e64456e1efdd750c1eb61e3391a2b"   # hakchi.exe 3.9.3.0 as installed (docs/research.md)
HAKCHI_VERSION = "3.9.3"   # pinned build; the companion never installs or launches any other build
# the official portable package ships inside the Windows installer (_internal\packages); the application never downloads it
# (the release build fetches and verifies it: tools/publish/fetch_hakchi_package.py). docs/research.md §2.3
HAKCHI_PACKAGE = {"name": "hakchi2-ce-3.9.3-portable.zip", "size": 75518132, "sha256": "46520c8b9a3c768b5ee7c2cb4878adc11e3da1869aae281000d75012b7e9f122", "entries": 914}
# what Classic Cart Studio's features need from the package (all inside the verified zip; checked again after extraction)
HAKCHI_REQUIRED = ["hakchi.exe", "basehmods.tar", "driver/classic_driver.exe", "tools/arm/kexec.static", "tools/arm/mke2fs.static", "tools/arm/sfdisk.static",
                   "tools/arm/unpackbootimg.static", "tools/arm/detached-fallback", "tools/mksquashfs", "data/desktop_entries.tar", "data/nescarts.xml"]
DRIVER_EXE_SHA256 = "88a2c6bc3e296c81ca3544557a2e254e894c867ceb0d60e14c2fc2e5d610462d"   # driver\classic_driver.exe inside the package
DRIVER_HWID = "USB\\VID_1F3A&PID_EFE8"   # NES Classic in FEL mode; the libwdi-generated INF carries it as signer name
DRIVER_INF_NAME = "nintendo_classic.inf"
CFG_PATH = data_path("companion.json") if FROZEN else os.path.join(HERE, "companion.json")
LEDGER_NAME = "ledger.json"
MARKER = "nes-classic-catalog.json"
COLLECTION = "NES"   # gamesCollectionSettings key for the 2018 NA NES Classic (verified in config.json)
KACHI_EXEC = "/bin/clover-kachikachi-wr {rom} --guest-overscan-dimensions 0,0,9,3 --initial-fadein-durations 3,2 --volume 75 --enable-armet"   # NesGame.Patch (NesGame.cs:51-52)
# Mapper 30 (UNROM 512): Nintendo's built-in NES emulator cannot run it (CE 3.9.3 NesGame.cs supportedMappers has no 30); CCS HOME, the
# console menu that runs Classic Cart Studio's own player, can. Said wherever a game would otherwise go to Nintendo's emulator.
M30_NOTICE = T("studio.hakchi_bridge.game_needs_ccss_player_nintendos_built")
M30_ROUTE = (T("studio.hakchi_bridge.plays_ccs_home_classic_cart_studio"))
SYSTEM_NAME = "Nintendo - Nintendo Entertainment System"   # CoreCollection.Systems entry for NES (metadata.json "System")

def load_cfg() -> dict:
    d = {"hakchi_exe": (data_path("hakchi", "hakchi2-ce-3.9.3", "hakchi.exe") if FROZEN else os.path.join(PROJECT, "hakchi", "hakchi2-ce-3.9.3", "hakchi.exe")), "hakchi_args": ["/portable"], "exports_dir": data_path("exports"), "staging_dir": data_path("hakchi-staging"), "port": 8765}
    path = os.environ.get("CCS_COMPANION_CONFIG") or CFG_PATH   # tests point this at a config for the disposable rehearsal tree
    if os.path.exists(path): d.update(json.load(open(path, encoding="utf-8")))
    return d

def sha256_file(p: str) -> str:
    h = hashlib.sha256()
    with open(p, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""): h.update(chunk)
    return h.hexdigest()

# ------------------------------------------------------------------ environment
def hakchi_exe_ok(path: str) -> tuple[bool, str]:
    if not path or os.path.basename(path).lower() != "hakchi.exe": return False, "path must point to a file named hakchi.exe"
    if not os.path.isfile(path): return False, T("studio.hakchi_bridge.file_not_found")
    h = sha256_file_cached(path)
    if h != HAKCHI_SHA256: return False, T("studio.hakchi_bridge.sha_256_does_not_match_recorded", sha=h[:16])
    return True, "ok"

def pwsh() -> str:
    """PowerShell 7 is required for the UI Automation read-back (Windows PowerShell 5.1 cannot see hakchi's DataGridView rows); 5.1 is enough for the process/device queries."""
    for c in (r"C:\Program Files\PowerShell\pwsh.exe", "pwsh.exe"):
        if os.path.exists(c) or c == "pwsh.exe": return c
    return "powershell.exe"

# ---- timing + caches: status calls must stay cheap (the website shows "Connected" before any of this runs) ----
LAST_TIMINGS: dict = {}
_TIMINGS_LOCK = threading.Lock()   # the background check and a request's quick status time their checks at the same moment
def _timed(name: str, fn):
    t0 = time.time()
    try: return fn()
    finally:
        with _TIMINGS_LOCK: LAST_TIMINGS[name] = round(time.time() - t0, 3)
def _timings() -> dict:
    with _TIMINGS_LOCK: return dict(LAST_TIMINGS)
_hash_cache: dict = {}
def sha256_file_cached(path: str) -> str:
    """SHA-256 keyed by (size, mtime): an unchanged hakchi.exe is hashed once, not on every status request."""
    try: key = (os.path.normcase(path), os.path.getsize(path), int(os.path.getmtime(path)))
    except OSError: return ""
    if key not in _hash_cache: _hash_cache[key] = sha256_file(path)
    return _hash_cache[key]
_ver_cache: dict = {}
NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)   # the queries below are console programs run without a person: no console window of their own (output is captured)
def hakchi_running() -> list[dict]:
    try:
        out = subprocess.run(["powershell.exe", "-NoProfile", "-Command", "Get-Process hakchi -ErrorAction SilentlyContinue | Select-Object Id, Path | ConvertTo-Json"], capture_output=True, text=True, creationflags=NO_WINDOW, timeout=10).stdout.strip()
        if not out: return []
        j = json.loads(out); return j if isinstance(j, list) else [j]
    except Exception: return []

# USB identities. 1F3A:EFE8 is the console's own Allwinner boot ROM in FEL mode (and hakchi's clovershell gadget).
# 04E8:6863 is Samsung's USB tethering ID: Hakchi2 CE's recovery shell borrows it for its RNDIS gadget (S92rndis), so it also
# appears for real Samsung phones. It is only taken for the console when the device's own product string is hakchi's
# ("classic", set by S92rndis); otherwise it is reported as ambiguous, never as an NES Classic.
FEL_ID = "VID_1F3A&PID_EFE8"
HAKCHI_RNDIS_ID = "VID_04E8&PID_6863"
HAKCHI_RNDIS_PRODUCT = "classic"

def console_usb() -> list[dict]:
    """present USB devices that may be the NES Classic: [{"id", "kind": "fel" | "hakchi-network" | "ambiguous", "product"}]"""
    ps = ("Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -match '" + FEL_ID + "|" + HAKCHI_RNDIS_ID + "' -and $_.InstanceId -notmatch '&MI_|&RNDIS' } | "
          "ForEach-Object { $d = (Get-PnpDeviceProperty -InstanceId $_.InstanceId -KeyName DEVPKEY_Device_BusReportedDeviceDesc -ErrorAction SilentlyContinue).Data; \"$($_.InstanceId)`t$d\" }")
    try: out = subprocess.run(["powershell.exe", "-NoProfile", "-Command", ps], capture_output=True, text=True, timeout=15, creationflags=NO_WINDOW).stdout
    except Exception: return []
    res = []
    for line in out.splitlines():
        if not line.strip(): continue
        iid, _, product = line.partition("\t"); product = product.strip()
        kind = "fel" if FEL_ID in iid.upper() else "hakchi-network" if product.lower() == HAKCHI_RNDIS_PRODUCT else "ambiguous"
        res.append({"id": iid.strip(), "kind": kind, "product": product})
    return res

def console_connected() -> list[str]:
    """devices that may be the NES Classic. Conservative for the "disconnect it first" guards: an ambiguous 04E8:6863 device
    (a Samsung phone, or hakchi's gadget whose product string Windows did not report) also counts; console_usb() tells them apart."""
    return [d["id"] for d in console_usb()]

def env_status(cfg: dict, quick: bool = False) -> dict:
    """quick=True: only cheap, cached facts (path, cached hash check, config presence, install state) — no process, USB or driver enumeration.
    quick=False: the full picture; each slow check is timed into LAST_TIMINGS and has a bounded timeout."""
    ok, why = _timed("hakchi_exe_check", lambda: hakchi_exe_ok(cfg["hakchi_exe"])); root = os.path.dirname(cfg["hakchi_exe"])
    st = {"hakchi_path": cfg["hakchi_exe"], "hakchi_found": ok, "hakchi_check": why, "hakchi_root": root, "config_exists": os.path.exists(os.path.join(root, "config", "config.json")),
          "exports_dir": cfg["exports_dir"], "staging_dir": cfg["staging_dir"], "install": _timed("install_status", lambda: hakchi_install_status(cfg))}
    if quick: st.update({"hakchi_running": None, "console_connected": None, "console_usb": None, "driver": None, "quick": True}); return st
    st.update({"hakchi_running": bool(_timed("hakchi_running", hakchi_running)), "console_connected": bool(usb := _timed("console_usb", console_usb)), "console_usb": usb, "driver": _timed("driver_status", lambda: driver_status(cfg)), "quick": False, "timings": _timings()})
    return st

def file_version(path: str) -> str:
    try: key = (os.path.normcase(path), os.path.getsize(path), int(os.path.getmtime(path)))
    except OSError: return ""
    if key in _ver_cache: return _ver_cache[key]
    try: v = subprocess.run(["powershell.exe", "-NoProfile", "-Command", f"(Get-Item -LiteralPath '{path}').VersionInfo.FileVersion"], capture_output=True, text=True, timeout=15, creationflags=NO_WINDOW).stdout.strip()
    except Exception: v = ""
    if v: _ver_cache[key] = v
    return v

def packages_dir(cfg: dict) -> str:
    """where the pinned package lives: inside the installed application (_internal/packages) or, in a development checkout, the
    project's packages folder (tests may point packages_dir elsewhere). Never a download location."""
    if FROZEN: return os.path.join(getattr(sys, "_MEIPASS", ""), "packages")
    return cfg.get("packages_dir") or os.path.join(PROJECT, "packages")
def bundled_package() -> str | None:
    """the pinned package installed with the application, so Hakchi setup and its console driver need no download"""
    p = os.path.join(getattr(sys, "_MEIPASS", ""), "packages", HAKCHI_PACKAGE["name"]) if FROZEN else ""
    return p if p and os.path.isfile(p) else None
def package_path(cfg: dict) -> str:
    return os.path.join(packages_dir(cfg), HAKCHI_PACKAGE["name"])

_pkg_cache: dict = {}
def package_verified(path: str) -> bool:
    """Size + SHA-256 check of a release package, cached per (size, mtime) so status calls stay cheap."""
    try: key = (path, os.path.getsize(path), int(os.path.getmtime(path)))
    except OSError: return False
    if key not in _pkg_cache: _pkg_cache[key] = key[1] == HAKCHI_PACKAGE["size"] and sha256_file(path) == HAKCHI_PACKAGE["sha256"]
    return _pkg_cache[key]

def hakchi_install_status(cfg: dict) -> dict:
    """ok = the pinned 3.9.3 build is at the configured path (hash match); missing = nothing there; different-version = some other
    hakchi.exe (never replaced automatically: the pin is deliberate)."""
    exe = cfg["hakchi_exe"]; root = os.path.dirname(exe); pk = package_path(cfg)
    st = {"path": exe, "root": root, "pinned_version": HAKCHI_VERSION, "expected_sha256": HAKCHI_SHA256, "package_name": HAKCHI_PACKAGE["name"], "package_size": HAKCHI_PACKAGE["size"], "package_sha256": HAKCHI_PACKAGE["sha256"],
          "package_source": T("studio.hakchi_bridge.installed_classic_cart_studio") if FROZEN else "development checkout (packages folder)", "package_local": os.path.isfile(pk), "package_bundled": FROZEN and os.path.isfile(pk),
          "package_local_verified": package_verified(pk) if os.path.isfile(pk) else None, "version": "", "sha256": "", "root_nonempty": False}
    st["package_state"] = "ok" if st["package_local_verified"] else ("damaged" if st["package_local"] else "missing")
    if st["package_state"] != "ok": st["package_problem"] = package_problem(st["package_state"])
    if os.path.isfile(exe):
        st["sha256"] = sha256_file_cached(exe); st["state"] = "ok" if st["sha256"] == HAKCHI_SHA256 else "different-version"
        # the pinned build's version is known from its hash; Windows is asked (a PowerShell process, slow when it is first started) only
        # for another build, whose version the page names
        st["version"] = HAKCHI_VERSION if st["state"] == "ok" else file_version(exe)
    else:
        st["state"] = "missing"; st["root_nonempty"] = os.path.isdir(root) and bool(os.listdir(root))
    st["config_exists"] = os.path.exists(os.path.join(root, "config", "config.json"))
    return st

def parse_pnputil(text: str) -> list[dict]:
    """Blocks of 'Key: value' lines from `pnputil /enum-drivers` (blank-line separated; indented continuation lines are appended)."""
    blocks, cur = [], {}
    for line in text.splitlines():
        if not line.strip():
            if cur: blocks.append(cur); cur = {}
            continue
        m = re.match(r"^([A-Za-z][A-Za-z ]+?):\s*(.*)$", line)
        if m: cur[m.group(1).strip().lower().replace(" ", "_")] = m.group(2).strip()
        elif cur and line[:1].isspace(): k = list(cur)[-1]; cur[k] = (cur[k] + " " + line.strip()).strip()
    if cur: blocks.append(cur)
    return [b for b in blocks if "published_name" in b]

def driver_status(cfg: dict | None = None, pnputil_text: str | None = None) -> dict:
    """Is the console's FEL driver (libwdi-generated WinUSB INF for USB\\VID_1F3A&PID_EFE8) in the Windows driver store? Read-only
    (`pnputil /enum-drivers`, no elevation). Also reports whether Hakchi's bundled installer is present and matches the recorded hash."""
    cfg = cfg or load_cfg(); root = os.path.dirname(cfg["hakchi_exe"]); inst = os.path.join(root, "driver", "classic_driver.exe")
    st = {"hwid": DRIVER_HWID, "installed": False, "inf": None, "original_name": None, "provider": None, "version": None, "installer": inst, "installer_present": os.path.isfile(inst), "installer_verified": None, "simulated": False}
    if st["installer_present"]: st["installer_verified"] = sha256_file(inst) == DRIVER_EXE_SHA256
    if pnputil_text is None:
        try: pnputil_text = subprocess.run(["pnputil.exe", "/enum-drivers"], capture_output=True, text=True, timeout=25, errors="replace", creationflags=NO_WINDOW).stdout
        except Exception as e: st["error"] = T("studio.hakchi_bridge.pnputil_unavailable", error=e); pnputil_text = ""
    for b in parse_pnputil(pnputil_text):
        blob = " ".join(b.values()).lower()
        if (b.get("provider_name") or "").lower() == "libwdi" and ("vid_1f3a&pid_efe8" in blob or (b.get("original_name") or "").lower() == DRIVER_INF_NAME):
            st.update(installed=True, inf=b.get("published_name"), original_name=b.get("original_name"), provider=b.get("provider_name"), version=b.get("driver_version")); break
    if cfg.get("rehearsal_tree") and cfg.get("simulate_driver_missing"): st.update(installed=False, inf=None, original_name=None, version=None, simulated=True)   # rehearsal/screenshot hook only
    st["state"] = "installed" if st["installed"] else ("missing" if st["installer_verified"] else "installer-unavailable")
    return st

class PackageUnavailable(RuntimeError):
    """the bundled Hakchi package cannot be used; the message tells the user how to repair the installation"""

def package_problem(state: str) -> str:
    if FROZEN: return T("studio.hakchi_bridge.package_problem", state="missing" if state == "missing" else "other")
    # a development checkout (never the installed app): developer words
    what = "is missing" if state == "missing" else "is damaged (its size or SHA-256 does not match the recorded package)"
    return f"The Hakchi2 CE 3.9.3 package in the development checkout's packages folder {what}. Put the verified {HAKCHI_PACKAGE['name']} there (python tools/publish/fetch_hakchi_package.py packages)."

def obtain_package(cfg: dict) -> dict:
    """The pinned 3.9.3 portable package that ships with the application, verified by size and SHA-256 right before every use. There is
    no other source: a missing or damaged package is reported as an installation that needs repair; nothing is downloaded or substituted."""
    pk = package_path(cfg)
    if not os.path.isfile(pk): raise PackageUnavailable(package_problem("missing"))
    _pkg_cache.clear()   # always a fresh SHA-256 right before extraction
    if not package_verified(pk): raise PackageUnavailable(package_problem("damaged"))
    if FROZEN:   # and it is the file the installer put there (the installation's file list)
        import bundle_integrity as bi
        try: bi.require("hakchi")
        except bi.ComponentError as e: raise PackageUnavailable(str(e)) from e
    return {"path": pk, "source": T("studio.hakchi_bridge.installed_classic_cart_studio") if FROZEN else "development checkout", "sha256": HAKCHI_PACKAGE["sha256"]}

def install_hakchi(cfg: dict, dry_run: bool = False, progress=None) -> dict:
    """Set up the pinned Hakchi2 CE 3.9.3 portable build at the configured path from the verified package — only when nothing is there.
    An existing or different build is never replaced. Portable = extraction only: no installer, no registry, no configuration written
    (hakchi creates config\\config.json itself; ConfigIni.Load falls back to defaults when the file is absent). progress(stage, done, total):
    where the setup is ("checking", "extracting", "verifying", "placing"). The result's "changed" says whether anything is different on this
    computer afterwards: False only when nothing was written, or what was written was removed again ("removed": the partly extracted files)."""
    import zipfile
    say = progress or (lambda stage, done=0, total=0: None)
    say("checking")
    st = hakchi_install_status(cfg); res = {"ok": False, "changed": False, "state_before": st["state"], "root": st["root"], "dry_run": dry_run}
    if st["state"] == "ok": res.update(ok=True, already=True, message=T("studio.hakchi_bridge.hakchi2_ce_already_set_up_verified", hakchi_version=HAKCHI_VERSION, path=st['path'])); return res
    if st["state"] == "different-version": res["message"] = (T("studio.hakchi_bridge.different_build_version", path=st['path'], version=st['version'], sha=st['sha256'][:16], pinned=HAKCHI_VERSION) if st['version']
                                                          else T("studio.hakchi_bridge.different_build", path=st['path'], sha=st['sha256'][:16], pinned=HAKCHI_VERSION)); return res
    if st["root_nonempty"]: res["message"] = T("studio.hakchi_bridge.exists_not_empty_but_has_no", root=st['root']); return res
    if st["package_state"] != "ok": res.update(message=st["package_problem"], repair_required=FROZEN, package_state=st["package_state"]); return res
    if dry_run: res.update(ok=True, message=T("studio.hakchi_bridge.dry_run_would_extract_verified", name=HAKCHI_PACKAGE['name'], package_source=st['package_source'], root=st['root'])); return res
    try: pk = obtain_package(cfg)
    except PackageUnavailable as e: res.update(message=str(e), repair_required=FROZEN, package_state="damaged"); return res
    res["package"] = pk
    tmp = st["root"].rstrip("\\/") + ".installing"; placed = False
    try:
        shutil.rmtree(tmp, ignore_errors=True); os.makedirs(tmp); res["changed"] = True   # from here on something is written (this setup's own staging folder)
        with zipfile.ZipFile(pk["path"]) as z:
            names = z.namelist()
            for n in names:
                if n.startswith(("/", "\\")) or ".." in re.split(r"[\\/]", n) or (len(n) > 1 and n[1] == ":"): raise RuntimeError(T("studio.hakchi_bridge.unsafe_path_package", name=n))
            for i, n in enumerate(names, 1):
                z.extract(n, tmp)
                if i % 25 == 0 or i == len(names): say("extracting", i, len(names))
        say("verifying")
        if sha256_file(os.path.join(tmp, "hakchi.exe")) != HAKCHI_SHA256: raise RuntimeError("extracted hakchi.exe does not match the recorded hash")
        if sha256_file(os.path.join(tmp, "driver", "classic_driver.exe")) != DRIVER_EXE_SHA256: raise RuntimeError(T("studio.hakchi_bridge.extracted_driver_installer_does_not_match"))
        missing = [r for r in HAKCHI_REQUIRED if not os.path.isfile(os.path.join(tmp, *r.split("/")))]
        if missing: raise RuntimeError(T("studio.hakchi_bridge.package_lacks_required_components_join_missing", missing=', '.join(missing)))
        say("placing")
        if os.path.isdir(st["root"]) and not os.listdir(st["root"]): os.rmdir(st["root"])
        os.makedirs(os.path.dirname(st["root"]), exist_ok=True)
        for attempt in range(6):   # a virus scanner or indexer may hold the freshly extracted folder for a moment
            try: os.replace(tmp, st["root"]); placed = True; break
            except PermissionError:
                if attempt == 5: raise
                time.sleep(1.0)
    except Exception as e:
        shutil.rmtree(tmp, ignore_errors=True); left = os.path.exists(tmp)
        res.update(changed=left, removed=not left, error=str(e)[:300],
                   message=T("studio.hakchi_bridge.setup_failed_left", error=str(e)[:300], folder=tmp) if left else T("studio.hakchi_bridge.setup_failed_removed", error=str(e)[:300]))
        return res
    say("checking")
    after = hakchi_install_status(cfg)
    res.update(ok=after["state"] == "ok", changed=True, state_after=after["state"], entries=len(names), version=after["version"],
               message=(T("studio.hakchi_bridge.hakchi2_ce_extracted_entries_package_hakchi", version=HAKCHI_VERSION, folder=st['root'], entries_count=str(len(names)), components_count=str(len(HAKCHI_REQUIRED)), source=pk['source'])
                        if after["state"] == "ok" else T("studio.hakchi_bridge.hakchi2_ce_s_files_were_placed", root=st['root'], state=after['state'])))
    return res

def install_driver(cfg: dict, dry_run: bool = False) -> dict:
    """Run Hakchi's bundled console driver installer (driver\\classic_driver.exe, libwdi WinUSB for USB\\VID_1F3A&PID_EFE8) elevated: Windows shows a UAC
    prompt the person must accept. Only on an explicit click in the catalog, never when the driver
    is already in the driver store, and only with the hash-verified installer."""
    st = driver_status(cfg); res = {"ok": False, "dry_run": dry_run, "state_before": st["state"], "installer": st["installer"], "hwid": DRIVER_HWID}
    if st["installed"]: res["message"] = T("studio.hakchi_bridge.console_driver_already_installed_nothing_do", inf=st['inf'], provider=st['provider'], version=st['version']); return res
    if not st["installer_verified"]: res["message"] = T("studio.hakchi_bridge.driver_classic_driver_exe_missing_does"); return res
    ps = f"$p = Start-Process -FilePath '{st['installer']}' -WorkingDirectory '{os.path.dirname(st['installer'])}' -Verb RunAs -Wait -PassThru; exit $p.ExitCode"
    res["command"] = ps
    if dry_run or st["simulated"]: res.update(ok=True, message=T("studio.hakchi_bridge.dry_run_would_start_installer_elevated")); return res
    try: p = subprocess.run(["powershell.exe", "-NoProfile", "-Command", ps], capture_output=True, text=True, timeout=600, creationflags=NO_WINDOW); res["exit_code"] = p.returncode; res["stderr"] = p.stderr.strip()[-300:]   # only the waiting PowerShell is windowless: the installer and the Windows administrator prompt show as before
    except subprocess.TimeoutExpired: res["message"] = T("studio.hakchi_bridge.installer_did_not_finish_within_10"); return res
    after = driver_status(cfg); res.update(state_after=after["state"], inf=after.get("inf"), ok=bool(after["installed"]) and res["exit_code"] == 0)
    res["message"] = T("studio.hakchi_bridge.console_driver_installed", inf=after.get('inf'), provider=after.get('provider'), version=after.get('version')) if after["installed"] else (T("studio.hakchi_bridge.driver_not_in_store_declined", code=res['exit_code']) if res["exit_code"] != 0 else T("studio.hakchi_bridge.driver_not_in_store", code=res['exit_code']))
    return res

# ------------------------------------------------------------------ manifest validation + plan
def code_for(crc32: int) -> str:
    """hakchi custom-game code = GenerateCode(crc32, 'H') (NesApplication.cs:1236-1245, v3.9.3): 'CLV-H-' + five letters
    'A'+(crc%26), 'A'+((crc>>5)%26), 'A'+((crc>>10)%26), 'A'+((crc>>15)%26), 'A'+((crc>>20)%26); crc = headerless PRG+CHR CRC32."""
    return "CLV-H-" + "".join(chr(ord("A") + ((crc32 >> sh) % 26)) for sh in (0, 5, 10, 15, 20))

def plan(man: dict, approve_alternates: bool = False) -> dict:
    """Validate the manifest against project data and compute the desired hakchi state. Fails closed: any problem -> can_apply False."""
    cat = {g["game_id"]: g for g in json.load(open(site_path("catalog.json"), encoding="utf-8"))["games"]}
    bpath = site_path("builtin.json"); factory_ref, factory = factory_reference(bpath)
    problems, warnings, rows = [], [], []
    if man.get("schema") == SCHEMA4: problems += validate_v4(man, factory_ref, factory, lambda vid: cat.get(vid) or resolve_version(vid))
    man = normalize_manifest(man)
    if man.get("schema") not in (SCHEMAS[2], SCHEMA4): problems.append(T("studio.hakchi_bridge.collection_must_schema_3_4_got", schema=repr(man.get('schema'))))
    for k, allowed in V3_POLICIES.items():
        if man.get(k) not in allowed: problems.append(T("studio.hakchi_bridge.not", field=k, get=repr(man.get(k)), allowed=sorted(allowed)))
    fi = man.get("factory_inventory") or {}
    if fi.get("sha256") != factory_ref["sha256"]: problems.append(T("studio.hakchi_bridge.factory_inventory_sha256_does_not_match"))
    if fi.get("count") != factory_ref["count"] or sorted(fi.get("codes", [])) != factory_ref["codes"]: problems.append(T("studio.hakchi_bridge.factory_inventory_codes_count_differ_from"))
    ids = [g.get("game_id") for g in man.get("games", [])]
    dup = sorted({i for i in ids if ids.count(i) > 1})
    if dup: problems.append(T("studio.hakchi_bridge.duplicate_game_ids", dup=dup))
    stored, ident = {}, {}
    if os.path.exists(DB_PATH):   # development checkout: the pipeline's payload store
        con = sqlite3.connect(DB_PATH); stored = {r[0]: r[1] for r in con.execute("SELECT sha256, stored FROM payloads")}; ident = {r[0]: r[1] for r in con.execute("SELECT sha256, header_hex FROM ident")}; con.close()
    visible, custom, seen_codes = set(), [], {}
    for g in man.get("games", []):
        c = cat.get(g.get("game_id")) or resolve_version(g.get("game_id") or "")
        if not c: problems.append(T("studio.hakchi_bridge.not_catalog_extended_library_personal_library", display_title=repr(g.get('display_title') or g.get('title') or g.get('game_id')))); continue
        cls, b = builtin_class(c, factory); dec = (g.get("revision_decision") or "").lower()
        if g.get("payload_sha256") and g.get("payload_sha256") != c["payload_sha256"]: problems.append(T("studio.hakchi_bridge.manifest_payload_hash_differs_from_catalog", display_title=c['display_title']))
        if (cls.startswith("revision") or cls.startswith("identity")) and dec not in ("factory", "alternate"): problems.append(T("studio.hakchi_bridge.revision_decision_unresolved_got_expected_factory", display_title=c['display_title'], revision_decision=repr(g.get('revision_decision'))))
        want_install = (dec == "alternate") if (cls.startswith("revision") or cls.startswith("identity")) else (not cls.startswith("exact"))
        if "install_required" in g and bool(g.get("install_required")) != want_install: problems.append(T("studio.hakchi_bridge.install_required_inconsistent", kind="factory" if not want_install else "other", title=c['display_title'], value=repr(g.get('install_required'))))
        inp = {k[6:]: c.get(k) for k in c if k.startswith("input_")}
        row = {"game_id": c["game_id"], "title": c["display_title"], "nointro_name": c["nointro_name"], "emulator": c.get("recommended_emulator"), "core": c.get("core"), "statuses": [], "detail": "", "kind": "", "code": c.get("builtin_code") or "", "source": c.get("source", "catalog")}
        if c.get("recommended_emulator") == "unknown" and not c.get("header_hex"): problems.append(T("studio.hakchi_bridge.no_header_information_game_file_so", display_title=c['display_title'])); row["statuses"].append("missing ROM payload"); row["detail"] = T("studio.hakchi_bridge.no_evidence_based_ines_header_studio") 
        hw = inp.get("standard_controller_playable") != "true" and inp.get("nes_classic_support") in ("unverified", "unsupported", "unknown")
        if hw: row["statuses"].append("controller warning"); row["detail"] = T("studio.hakchi_bridge.controller_note", accessory=inp.get('special_accessory'), support=inp.get('nes_classic_support')) if inp.get('special_accessory') else T("studio.hakchi_bridge.controller_note_input", support=inp.get('nes_classic_support'))
        if cls.startswith("exact"):
            row["kind"] = "factory"; row["statuses"].insert(0, "already installed"); row["statuses"].insert(1, "factory game retained")
            if cls == "exact": visible.add(c["builtin_code"])
            else: problems.append(T("studio.hakchi_bridge.catalog_says_exact_factory_match_but", display_title=c['display_title']))
        elif cls.startswith("revision") or cls.startswith("identity"):
            row["kind"] = T("studio.hakchi_bridge.factory_revision") if cls.startswith("revision") else T("studio.hakchi_bridge.factory_title_other_release")
            if dec == "alternate":
                row["statuses"].insert(0, "revision approval required"); row["detail"] = (row["detail"] + "; " if row["detail"] else "") + T("studio.hakchi_bridge.detail_catalog_over_factory", factory=c.get('builtin_factory_version') or '')
                if approve_alternates and not cls.endswith("unverified"):
                    row["statuses"] = [s for s in row["statuses"] if s != "revision approval required"] + ["ready to prepare"]; custom.append((c, row))
                    if cls.startswith("revision"): pass   # the factory copy stays hidden: the alternate replaces it
                else: problems.append(T("studio.hakchi_bridge.revision_decision_alternate_needs_explicit_approval", display_title=c['display_title']))
            else:
                if cls.startswith("revision"): row["statuses"].insert(0, "factory game retained"); visible.add(c["builtin_code"])
                else:
                    visible.add(c["builtin_code"])   # factory title kept visible for the count; the problem below still blocks apply
                    row["statuses"].insert(0, "needs review"); row["detail"] = (row["detail"] + "; " if row["detail"] else "") + T("studio.hakchi_bridge.detail_same_title_other_release", factory=c.get('builtin_factory_version') or '')
                    problems.append(T("studio.hakchi_bridge.identity_only_match_needs_review_select", display_title=c['display_title']))
        else:
            row["kind"] = {"personal": T("studio.hakchi_bridge.personal_game"), "extended": T("studio.hakchi_bridge.additional_extended_library")}.get(c.get("source"), "additional"); custom.append((c, row))
        if c.get("mapper") == 30: row["statuses"].append("needs CCS’s player"); row["detail"] = (row["detail"] + "; " if row["detail"] else "") + M30_NOTICE + " " + M30_ROUTE   # two keyed sentences
        if c.get("recommended_emulator") == "RetroArch": row["statuses"].append("emulator prerequisite"); row["detail"] = (row["detail"] + "; " if row["detail"] else "") + T("studio.hakchi_bridge.detail_needs_retroarch", core=c.get('core'))
        rows.append(row)
    # custom games: the game file found the way every other part of the app finds it (package_api.classify: the Game Library's managed
    # copy, a personal game's own copy or file, the development payload store; each candidate checked by its content, read now, never
    # cached past this plan), then the header the prepared copy gets: the catalog's evidence-based header for a Game Library version (a
    # headered file's own header is taken off first, so there is never a second one), a personal game's own header as it is
    plan_custom = []; ctx = {}
    import package_api as PA
    for c, row in custom:
        if "missing ROM payload" in row["statuses"]: continue   # already reported above (no header information)
        status, rec, path, fid = PA.classify(c["game_id"], c["display_title"], ctx)
        if status != "available":
            why = {"mismatched": T("studio.hakchi_bridge.game_file_computer_different_version_game"),
                   "unreadable": T("studio.hakchi_bridge.game_file_unreadable", error=rec.get('error')) if rec.get('error') else T("studio.hakchi_bridge.game_file_unreadable_read_error")}.get(status if status == "mismatched" else rec.get("reason"), T("studio.hakchi_bridge.game_file_not_computer"))
            row["statuses"].append("missing ROM payload"); row["detail"] = (row["detail"] + "; " if row["detail"] else "") + T("studio.hakchi_bridge.detail_locate_game_file", reason=why)
            problems.append(f"{c['display_title']}: {why}"); continue
        off = 0
        if fid.get("headered"): off = 16 + (512 if fid["head"][6] & 0x04 else 0)
        evidence = c.get("header_hex") or ident.get(c["payload_sha256"]) or evidence_header(c["payload_sha256"])
        own = bool(fid.get("headered")) and (c.get("source") == "personal" or not evidence)   # the file's own header is the one it keeps
        if own and off != 16: row["statuses"].append("missing ROM payload"); problems.append(T("studio.hakchi_bridge.game_file_carries_trainer_which_not", display_title=c['display_title'])); continue
        hdr = fid["head"].hex() if own else evidence
        if not hdr: row["statuses"].append("missing ROM payload"); problems.append(T("studio.hakchi_bridge.no_evidence_based_header", display_title=c['display_title'])); continue
        if not own and off > 16: row["statuses"].append("missing ROM payload"); problems.append(T("studio.hakchi_bridge.game_file_carries_trainer_which_not", display_title=c['display_title'])); continue
        if "ready to prepare" not in row["statuses"]: row["statuses"].insert(0, "ready to prepare")
        plan_custom.append({"game": c, "row": row, "payload_path": path, "header_hex": hdr, "content_offset": off, "own_header": own, "content_size": fid["content_size"],
                            "converted_sha256": fid["sha256"] if own else c.get("converted_sha256"), "headered_file": bool(fid.get("headered"))})
    hidden = [cd for cd in factory_ref["codes"] if cd not in visible]
    declared = sorted(h.get("code") for h in man.get("hidden_factory_games", []))
    if man.get("schema") == SCHEMAS[2] and declared != sorted(hidden): problems.append(T("studio.hakchi_bridge.manifest_hidden_factory_games_disagrees_derived", declared_count=str(len(declared)), hidden_count=str(len(hidden))))
    if not man.get("games"): problems.append(T("studio.hakchi_bridge.collection_empty_every_factory_game_would"))
    for cd in hidden: rows.append({"game_id": "", "title": factory[cd]["factory_title"], "code": cd, "kind": "factory", "statuses": ["factory game hidden"], "emulator": "kachikachi (factory)", "detail": T("studio.hakchi_bridge.not_selected_original_game_preserved_console")})
    S = {"collection": len(man.get("games", [])), "factory_visible": len(visible), "factory_hidden": len(hidden), "to_prepare_total": len(plan_custom), "to_prepare": len(plan_custom), "reused": 0,
         "retroarch": sum(1 for r in rows if "emulator prerequisite" in r["statuses"]), "controller_warnings": sum(1 for r in rows if "controller warning" in r["statuses"]), "revision_pending": sum(1 for r in rows if "revision approval required" in r["statuses"] or "needs review" in r["statuses"]),
         "install_bytes": sum(p["content_size"] + 16 for p in plan_custom)}
    S["install_size"] = fmt_size(S["install_bytes"])
    m30 = sum(1 for r in rows if "needs CCS’s player" in r["statuses"])
    if m30: warnings.append(T("studio.hakchi_bridge.warning_mapper30", count=m30) + " " + M30_NOTICE + " " + M30_ROUTE)
    if S["retroarch"]: warnings.append(T("studio.hakchi_bridge.selected_game_s_routed_retroarch_which", retroarch=S['retroarch']))
    if S["controller_warnings"]: warnings.append(T("studio.hakchi_bridge.selected_game_s_have_controller_note", controller_warnings=S['controller_warnings']))
    return {"can_apply": not problems, "problems": problems, "warnings": warnings, "summary": S, "games": rows, "visible_codes": sorted(visible), "hidden_codes": hidden, "custom": plan_custom, "factory_ref": factory_ref, "factory": factory}

# ------------------------------------------------------------------ hakchi tree access
class HakchiTree:
    def __init__(self, root: str):
        self.root = root; self.cfg_path = os.path.join(root, "config", "config.json"); self.games_dir = os.path.join(root, "games")
    def read_cfg(self) -> dict:
        """config\\config.json. Absent on a freshly extracted tree: ConfigIni.Load (hakchi_gui/ConfigIni.cs) then starts from `new ConfigIni()` and JSON.NET
        leaves absent fields at their C# defaults, so the bridge starts from the same empty collection state and writes only the fields it manages."""
        if not os.path.exists(self.cfg_path): return {"gamesCollectionSettings": {COLLECTION: {"SelectedGames": [], "OriginalGames": []}}}
        return json.load(open(self.cfg_path, encoding="utf-8"))
    def write_cfg_atomic(self, cfg: dict):
        os.makedirs(os.path.dirname(self.cfg_path), exist_ok=True)
        tmp = self.cfg_path + ".nes-staging"
        try: open(tmp, "w", encoding="utf-8").write(json.dumps(cfg, indent=2)); os.replace(tmp, self.cfg_path)
        except Exception:
            if os.path.exists(tmp): os.remove(tmp)   # never leave a half-written staging file next to hakchi's config
            raise
    def custom_entries(self) -> dict:
        """code -> {folder, desktop, marker (ours) or None, rom_sha256 (if a .nes exists)}"""
        out = {}
        if not os.path.isdir(self.games_dir): return out
        for code in os.listdir(self.games_dir):
            d = os.path.join(self.games_dir, code)
            if not os.path.isdir(d): continue
            desk = os.path.join(d, code + ".desktop"); mk = os.path.join(d, MARKER); mk_obj = mk_err = None
            if os.path.exists(mk):
                try:
                    with open(mk, encoding="utf-8") as f: mk_obj = json.load(f)
                    if not isinstance(mk_obj, dict): mk_obj, mk_err = None, T("studio.hakchi_bridge.not_ownership_record")
                except (OSError, ValueError) as ex: mk_err = str(ex)
            e = {"folder": d, "desktop": desk if os.path.exists(desk) else None, "marker": mk_obj, "marker_error": mk_err, "rom_sha256": None}
            roms = [f for f in os.listdir(d) if f.lower().endswith(".nes")]
            if roms: e["rom_sha256"] = sha256_file(os.path.join(d, roms[0]))
            out[code] = e
        return out

def desktop_text(code: str, title: str, rom_name: str, exec_cmd: str, players: str, simultaneous: str, year: str, publisher: str, copyright_: str, battery: bool) -> str:
    """Byte layout of hakchi CE 3.9.3 DesktopFile.GetConfig (LF endings, UTF-8). Path=/var/saves/<code>; Icon=/var/games/<code>/<code>.png."""
    rel = f"{year}-01-01" if re.match(r"^\d{4}$", year or "") else "1900-01-01"
    sort_title = re.sub(r"^the\s+", "", (title or "").lower())
    return "\n".join(["[Desktop Entry]", "Type=Application", f"Exec={exec_cmd}", f"Path=/var/saves/{code}", f"Name={title}", "CePrefix=", f"Icon=/var/games/{code}/{code}.png", "",
                      "[X-CLOVER Game]", f"Code={code}", "TestID=0", "ID=0", f"Players={'2' if (players or '1') != '1' else '1'}", f"Simultaneous={'1' if simultaneous == 'simultaneous' else '0'}", f"ReleaseDate={rel}", f"SaveCount={'3' if battery else '0'}",
                      f"SortRawTitle={sort_title}", f"SortRawPublisher={(publisher or 'UNKNOWN').upper()}", f"Copyright={copyright_}", "", "[m2engage]", "regionTag=", "sortRawGenre=", "index=", "demo_time=", "country=", "", "[Description]", "Text = ", ""])

def exec_for(game: dict, code: str, rom_name: str) -> tuple[str, str]:
    """Exec line and metadata Core for the game's recommended emulator. kachikachi: NesGame.Patch command. RetroArch: the
    catalog's recorded core launch command ('/bin/<core> {rom}', hakchi CE libretro convention) — the core binary exists on
    the console only once the RetroArch module is installed (deployment prerequisite)."""
    rom = f"/var/games/{code}/{rom_name}"
    if game.get("recommended_emulator") == "RetroArch" and game.get("launch_command"):
        cmd = game["launch_command"].replace("{rom}", rom); core = cmd.split()[0].rsplit("/", 1)[-1]; return cmd, core
    return KACHI_EXEC.replace("{rom}", rom), "clover-kachikachi-wr"

def metadata_json(core: str, original_filename: str, crc32: int) -> str:
    return json.dumps({"System": SYSTEM_NAME, "Core": core, "OriginalFilename": original_filename, "OriginalCrc32": crc32, "CustomCoverArt": True}, indent=2) + "\n"

def make_art(src_jpg: str, dest_dir: str, code: str):
    """Cover fitted inside 228x204 and thumbnail inside 40x40 (NesApplication image sizes, v3.9.3). Optional: missing art never blocks."""
    if not Image or not src_jpg or not os.path.exists(src_jpg): return False
    im = Image.open(src_jpg).convert("RGB")
    for name, box in ((code + ".png", (228, 204)), (code + "_small.png", (40, 40))):
        c = im.copy(); c.thumbnail(box, Image.LANCZOS); c.save(os.path.join(dest_dir, name))
    return True

# ------------------------------------------------------------------ apply (transactional)
def prepared_rom(item: dict) -> tuple[bytes, bytes]:
    """(content, file) of a planned game as the preparation writes it (plan()'s custom items): the content from where it starts in its
    file, and the file the console gets: the file as it is when it keeps its own header, else the evidence header and the content (never a
    second header). The file is read now, every time."""
    with open(item["payload_path"], "rb") as f: raw = f.read()
    data = raw[item.get("content_offset", 16 if item.get("headered_file") else 0):]
    return data, (raw if item.get("own_header") else bytes.fromhex(item["header_hex"]) + data)

def _tree_files(d: str) -> dict:
    """relative path -> size, SHA-256 and modification time (ns) of every file under d"""
    out = {}
    for base, _dirs, files in os.walk(d):
        for n in files:
            q = os.path.join(base, n); st = os.stat(q)
            out[os.path.relpath(q, d).replace("\\", "/")] = {"size": st.st_size, "sha256": sha256_file(q), "mtime_ns": st.st_mtime_ns}
    return out

def _same_bytes(a: dict, b: dict) -> bool:
    return {k: (v["size"], v["sha256"]) for k, v in a.items()} == {k: (v["size"], v["sha256"]) for k, v in b.items()}

def _write_json_atomic(path: str, obj) -> None:
    with open(path + ".new", "w", encoding="utf-8") as f: json.dump(obj, f, indent=1); f.flush(); os.fsync(f.fileno())
    os.replace(path + ".new", path)

def owned_names(code: str) -> set:
    """the files the Studio writes into a game folder it prepares"""
    return {code + ".nes", code + ".desktop", "metadata.json", code + ".png", code + "_small.png", MARKER}

def owned_replacement(code: str, existing: dict, ledger: dict, game: dict) -> tuple[dict | None, str]:
    """(the folder's files, "") when Hakchi2 CE's folder games/<code> is provably the entry this Studio prepared for this game, so a new file
    for the same game may replace it; (None, why) otherwise. All of it must agree: the ownership file names this Studio, this code, this game
    and its content; this Studio's preparation record (ledger) names the same game and the same game file; the game file there now is byte
    for byte that file; and the folder holds only files the Studio writes. Anything missing, unreadable or different refuses."""
    mk = existing.get("marker"); led = (ledger.get("managed") or {}).get(code)
    if existing.get("marker_error"): return None, T("studio.hakchi_bridge.classic_cart_studio_record_cannot_read")
    if not isinstance(mk, dict) or mk.get("managed_by") != "nes-classic-catalog": return None, T("studio.hakchi_bridge.classic_cart_studio_did_not_prepare")
    if mk.get("code") != code: return None, T("studio.hakchi_bridge.classic_cart_studio_record_names_another")
    if mk.get("game_id") != game["game_id"] or mk.get("payload_sha256") != game["payload_sha256"]: return None, T("studio.hakchi_bridge.holds_another_game_same_code")
    if not isinstance(led, dict): return None, T("studio.hakchi_bridge.studio_s_preparation_record_does_not")
    if led.get("game_id") != game["game_id"]: return None, T("studio.hakchi_bridge.studio_s_preparation_record_names_another")
    try: files = _tree_files(existing["folder"])
    except OSError as ex: return None, T("studio.hakchi_bridge.cannot_read_2", error=ex.strerror or ex)
    rom = files.get(code + ".nes")
    if not rom: return None, T("studio.hakchi_bridge.game_file_missing")
    if not (rom["sha256"] == mk.get("converted_sha256") == led.get("converted_sha256")): return None, T("studio.hakchi_bridge.game_file_not_one_studio_put")
    extra = sorted(r for r in files if r not in owned_names(code))
    if extra: return None, (T("studio.hakchi_bridge.holds_other_files_more", files=", ".join(extra[:3])) if len(extra) > 3 else T("studio.hakchi_bridge.holds_other_files", files=", ".join(extra[:3])))
    return files, ""

# Hakchi2 CE 3.9.3 decides what to send to the console by path, size and modification time, and treats two files of the same size whose
# times are less than three seconds apart as the same file (ApplicationFileInfo.Equals; SyncTask.CalculateRemoteDiff). A replaced file of
# the same size prepared soon after the old one would not be sent, so every changed file gets a time at least this far after the old one's.
SYNC_STEP_NS = 5 * 10**9

def sync_times(folder: str, old: dict) -> dict:
    """Set the modification time of every file in a staged game folder for Hakchi2 CE's comparison and return them (relative path -> ns):
    a file with the old file's exact bytes keeps the old time (CE sends nothing for it); a changed or new file gets the current time, or
    SYNC_STEP_NS after the old file's time when that is later. Times only make CE notice a change: they are no check of the bytes."""
    now = time.time_ns(); out = {}
    for rel, new in _tree_files(folder).items():
        o = old.get(rel)
        t = o["mtime_ns"] if o and o["sha256"] == new["sha256"] and o["size"] == new["size"] else max(now, o["mtime_ns"] + SYNC_STEP_NS if o else 0)
        t -= t % 100   # NTFS keeps 100 ns steps
        os.utime(os.path.join(folder, rel), ns=(t, t)); out[rel] = t
    return out

def already_prepared(pv: dict, tree: "HakchiTree") -> int:
    """how many of a plan's games Hakchi2 CE already has byte for byte (what apply() reuses); a game whose file changed is prepared again"""
    ex = tree.custom_entries(); n = 0
    for it in pv["custom"]:
        try: data, out = prepared_rom(it)
        except OSError: continue
        e = ex.get(code_for(zlib.crc32(data) & 0xffffffff))
        n += bool(e and e["desktop"] and e["rom_sha256"] == hashlib.sha256(out).hexdigest())
    return n

# test hook: the name of a step at which apply() stops with an error, to check the undo (never set outside tests)
FAULT_AT: str | None = None
def _checkpoint(name: str) -> None:
    if FAULT_AT == name: raise RuntimeError(f"stopped on purpose at {name}")

def apply(man: dict, manifest_file: str, cfg: dict | None = None, approve_alternates: bool = False, launch: bool = True, tree_root: str | None = None, dry_run: bool = False) -> dict:
    cfg = cfg or load_cfg(); root = tree_root or os.path.dirname(cfg["hakchi_exe"]); tree = HakchiTree(root)
    if cfg.get("rehearsal_tree") and os.path.normcase(os.path.abspath(root)) == os.path.normcase(os.path.abspath(os.path.join(PROJECT, "hakchi", "hakchi2-ce-3.9.3"))): raise RuntimeError("rehearsal_tree config must not point at the real hakchi tree")
    man = normalize_manifest(man)
    run_id = time.strftime("%Y%m%d-%H%M%S"); res = {"run_id": run_id, "tree_root": root, "ok": False, "launched": False, "prepared": 0, "reused": 0, "replaced": 0, "unchecked": 0, "backup_dir": None, "rolled_back": False, "verification": {"match": None}, "message": ""}
    pv = plan(man, approve_alternates); res["preview"] = {k: pv[k] for k in ("can_apply", "problems", "warnings", "summary", "games")}
    if not pv["can_apply"]: res["message"] = T("studio.hakchi_bridge.manifest_failed_validation_nothing_changed"); return res
    if cfg.get("rehearsal_tree"):   # test configuration pointing at a disposable copy: the live-hakchi / console checks are about the real tree
        tree_root = tree_root or root
    if not tree_root:
        if hakchi_running(): res["message"] = T("studio.hakchi_bridge.hakchi_running_close_first_companion_never"); return res
        if console_connected(): res["message"] = T("studio.hakchi_bridge.console_connected_over_usb_disconnect_first"); return res
    fresh = not os.path.exists(tree.cfg_path)   # freshly set-up tree: hakchi has not written its configuration yet
    if fresh and not os.path.isfile(os.path.join(root, "hakchi.exe")): res["message"] = T("studio.hakchi_bridge.hakchi_config_not_found", cfg_path=tree.cfg_path); return res
    staging = os.path.join(cfg["staging_dir"], run_id); n = 1
    while os.path.exists(staging): n += 1; staging = os.path.join(cfg["staging_dir"], f"{run_id}-{n}")   # two runs in one second keep separate undo records
    os.makedirs(staging); backup = os.path.join(staging, "backup"); os.makedirs(backup, exist_ok=True)
    ledger_path = os.path.join(cfg["staging_dir"], LEDGER_NAME); ledger = json.load(open(ledger_path, encoding="utf-8")) if os.path.exists(ledger_path) else {"managed": {}, "runs": []}
    # ---- backup config + inventory of games folders (hashes) ----
    if fresh: open(os.path.join(backup, "config-absent.txt"), "w", encoding="utf-8").write("config.json did not exist before this run (fresh Hakchi tree); rollback removes the file this run wrote\n"); hashes = {"config.json": None}
    else: shutil.copy2(tree.cfg_path, os.path.join(backup, "config.json")); hashes = {"config.json": sha256_file(tree.cfg_path)}
    before = tree.custom_entries(); json.dump({k: {"marker": v["marker"], "rom_sha256": v["rom_sha256"], "has_desktop": bool(v["desktop"])} for k, v in before.items()}, open(os.path.join(backup, "games-before.json"), "w", encoding="utf-8"), indent=1)
    if os.path.exists(ledger_path): shutil.copy2(ledger_path, os.path.join(backup, LEDGER_NAME)); hashes[LEDGER_NAME] = sha256_file(ledger_path)
    else: hashes[LEDGER_NAME] = None
    json.dump(hashes, open(os.path.join(backup, "SHA256SUMS.json"), "w", encoding="utf-8"), indent=1); res["backup_dir"] = staging
    journal = {"run_id": run_id, "manifest_file": manifest_file, "created_folders": [], "created_files": {}, "replaced_folders": [], "times": {}, "ledger_written": False,
               "config_before": hashes["config.json"], "ledger_path": ledger_path, "tree_root": root}
    def save_journal(): _write_json_atomic(os.path.join(staging, "journal.json"), journal)
    replace = {}   # code -> the files of an earlier prepared folder this run replaces (owned_replacement)
    # ---- desired state ----
    cfg_json = tree.read_cfg(); coll = cfg_json["gamesCollectionSettings"][COLLECTION]
    desired_originals = sorted(pv["visible_codes"]); desired_selected = []
    stage_dir = os.path.join(staging, "games"); os.makedirs(stage_dir, exist_ok=True)
    try:
        for item in pv["custom"]:
            g = item["game"]; data, out = prepared_rom(item)
            if hashlib.sha256(data).hexdigest() != g["payload_sha256"]: raise RuntimeError(T("studio.hakchi_bridge.stored_payload_hash_mismatch", display_title=g['display_title']))
            csha = hashlib.sha256(out).hexdigest()
            if item["converted_sha256"] and csha != item["converted_sha256"]: raise RuntimeError(T("studio.hakchi_bridge.converted_hash_differs_from_catalog", display_title=g['display_title']))
            crc = zlib.crc32(data) & 0xffffffff; code = code_for(crc)   # hakchi uses the headerless ROM CRC32
            existing = before.get(code)
            if existing and existing["rom_sha256"] == csha and existing["desktop"]:
                res["reused"] += 1; item["row"]["statuses"] = [s for s in item["row"]["statuses"] if s != "ready to prepare"] + ["reused existing ROM"]
            else:
                if existing:
                    old, why = owned_replacement(code, existing, ledger, g)
                    if old is None: raise RuntimeError(T("studio.hakchi_bridge.hakchi2_ce_already_has_game_folder", display_title=g['display_title'], code=code, reason=why))
                    replace[code] = old
                d = os.path.join(stage_dir, code); os.makedirs(d, exist_ok=True); rom_name = code + ".nes"
                with open(os.path.join(d, rom_name), "wb") as f: f.write(out)
                if sha256_file(os.path.join(d, rom_name)) != csha: raise RuntimeError(T("studio.hakchi_bridge.staged_file_verification_failed", display_title=g['display_title']))
                exec_cmd, core = exec_for(g, code, rom_name)
                with open(os.path.join(d, code + ".desktop"), "w", encoding="utf-8", newline="\n") as f: f.write(desktop_text(code, g["display_title"], rom_name, exec_cmd, g.get("players"), g.get("simultaneous"), g.get("year"), g.get("publisher"), f"{g['display_title']} ©{g.get('year') or ''} {g.get('publisher') or ''}".strip(), bool(g.get("battery"))))
                with open(os.path.join(d, "metadata.json"), "w", encoding="utf-8", newline="\n") as f: f.write(metadata_json(core, g["nointro_name"] + ".nes", crc))
                make_art(site_path(art_alias(g["art"])) if g.get("art") and os.path.exists(site_path(art_alias(g["art"]))) else "", d, code)
                json.dump({"managed_by": "nes-classic-catalog", "game_id": g["game_id"], "nointro_name": g["nointro_name"], "payload_sha256": g["payload_sha256"], "converted_sha256": csha, "headerless_crc32": crc, "code": code, "emulator": g.get("recommended_emulator"), "core": core, "created_run": run_id}, open(os.path.join(d, MARKER), "w", encoding="utf-8"), indent=1)
                journal["times"][code] = sync_times(d, replace.get(code) or {})
                item["row"]["statuses"] = [s for s in item["row"]["statuses"] if s != "ready to prepare"] + ["replaced the earlier prepared file" if code in replace else "prepared for Hakchi"]
                res["prepared"] += 1; res["replaced"] += code in replace
            desired_selected.append(code); ledger["managed"][code] = {"game_id": g["game_id"], "converted_sha256": csha, "last_run": run_id}
        desired_selected = sorted(set(desired_selected))
        # entries previously checked but no longer selected (managed or unrelated): unchecked, never deleted
        prev_selected = set(coll.get("SelectedGames", [])); res["unchecked"] = len(prev_selected - set(desired_selected))
        unrelated_checked = [c for c in prev_selected - set(desired_selected) if c not in ledger["managed"]]
        new_cfg = json.loads(json.dumps(cfg_json)); new_cfg["gamesCollectionSettings"][COLLECTION]["OriginalGames"] = desired_originals; new_cfg["gamesCollectionSettings"][COLLECTION]["SelectedGames"] = desired_selected
        # pin rule: hakchi must not download a newer hakchi.hmod / CE build at start-up (MainForm.cs:214-241)
        new_cfg["EnableHakchiUpdate"] = False; new_cfg["EnableCeUpdate"] = False
        # ---- validate the staged configuration before touching the tree ----
        if set(desired_originals) - set(pv["factory_ref"]["codes"]): raise RuntimeError("internal: desired originals contain unknown codes")
        if len(desired_originals) + len(pv["hidden_codes"]) != pv["factory_ref"]["count"]: raise RuntimeError("internal: visible + hidden != 30")
        if dry_run: res.update(ok=True, message=T("studio.hakchi_bridge.dry_run_staged_only_hakchi_tree"), staged_dir=stage_dir); res["verification"] = {"match": None}; return res
        # no-op detection by MEANING, not bytes: hakchi re-serializes config.json on every exit, so an equivalent file is left untouched
        same = (sorted(coll.get("OriginalGames", [])) == desired_originals and sorted(coll.get("SelectedGames", [])) == desired_selected
                and cfg_json.get("EnableHakchiUpdate") is False and cfg_json.get("EnableCeUpdate") is False and not os.listdir(stage_dir) and not fresh)
        res["noop"] = bool(same)
        # ---- commit: move staged folders, then write config ----
        os.makedirs(tree.games_dir, exist_ok=True)
        for code in sorted(os.listdir(stage_dir)):
            dest = os.path.join(tree.games_dir, code); staged = _tree_files(os.path.join(stage_dir, code))
            if code in replace:
                old = replace[code]
                try: now_files = _tree_files(dest)
                except OSError: now_files = None
                if now_files is None or not _same_bytes(now_files, old): raise RuntimeError(T("studio.hakchi_bridge.hakchi2_ce_s_folder_changed_while", code=code))
                keep = os.path.join(backup, "games", code); shutil.copytree(dest, keep)
                if not _same_bytes(_tree_files(keep), old): raise RuntimeError(T("studio.hakchi_bridge.copy_hakchi2_ce_s_folder_could", code=code))
                journal["replaced_folders"].append({"code": code, "backup": keep, "files": old, "new_files": staged}); save_journal()
                _checkpoint("before-remove-old")
                shutil.rmtree(dest); _checkpoint("after-remove-old")
            elif os.path.exists(dest): raise RuntimeError(T("studio.hakchi_bridge.folder_appeared_hakchi2_ce_while_collection", code=code))
            else: journal["created_folders"].append(code); journal["created_files"][code] = sorted(staged); save_journal()
            shutil.move(os.path.join(stage_dir, code), dest); _checkpoint("after-place-new")
        if not same: tree.write_cfg_atomic(new_cfg)
        _checkpoint("after-config")
        # ---- verify ----
        after_cfg = tree.read_cfg()["gamesCollectionSettings"][COLLECTION]; after_entries = tree.custom_entries()
        mism = []
        if sorted(after_cfg.get("OriginalGames", [])) != desired_originals: mism.append(T("studio.hakchi_bridge.originalgames_differ"))
        if sorted(after_cfg.get("SelectedGames", [])) != desired_selected: mism.append(T("studio.hakchi_bridge.selectedgames_differ"))
        full_after = tree.read_cfg()
        if full_after.get("EnableHakchiUpdate") or full_after.get("EnableCeUpdate"): mism.append(T("studio.hakchi_bridge.auto_update_flags_still_enabled"))
        for code in desired_selected:
            e = after_entries.get(code)
            if not e or not e["desktop"]: mism.append(T("studio.hakchi_bridge.folder_desktop_missing", code=code))
            elif e["rom_sha256"] != ledger["managed"][code]["converted_sha256"]: mism.append(T("studio.hakchi_bridge.game_file_hash_differs", code=code))
            for rel, t in journal["times"].get(code, {}).items():
                q = os.path.join(tree.games_dir, code, rel)
                if not os.path.exists(q) or os.stat(q).st_mtime_ns != t: mism.append(T("studio.hakchi_bridge.does_not_have_prepared_time", code=code, file=rel))
        res["verification"] = {"match": not mism, "mismatches": mism, "factory_enabled_count": len(after_cfg.get("OriginalGames", [])), "factory_expected_count": len(desired_originals), "custom_checked_count": len(after_cfg.get("SelectedGames", [])), "custom_expected_count": len(desired_selected), "factory_enabled": sorted(after_cfg.get("OriginalGames", [])), "custom_checked": sorted(after_cfg.get("SelectedGames", [])), "unrelated_unchecked": unrelated_checked}
        if mism: raise RuntimeError(T("studio.hakchi_bridge.post_apply_verification_failed_join_mism", mism="; ".join(mism)))
        journal["config_after"] = sha256_file(tree.cfg_path); journal["ledger_written"] = True; save_journal()
        ledger["runs"].append({"run_id": run_id, "manifest_file": manifest_file, "originals": desired_originals, "selected": desired_selected, "prepared": res["prepared"], "reused": res["reused"], "replaced": res["replaced"], "unchecked": res["unchecked"]})
        os.makedirs(os.path.dirname(ledger_path), exist_ok=True); _write_json_atomic(ledger_path, ledger); _checkpoint("after-ledger")
        res["ok"] = True; res["message"] = T("studio.hakchi_bridge.collection_already_applied_hakchi_configuration_left") if same else T("studio.hakchi_bridge.pc_side_hakchi_collection_reconciled_manifest")
        if launch and cfg.get("no_launch"): res["message"] += "; " + T("studio.hakchi_bridge.launch_disabled"); launch = False
        if launch:
            # the included Hakchi2 CE of this data folder, in portable mode, started in its own folder (its settings are that folder's)
            exe = cfg["hakchi_exe"] if not tree_root else os.path.join(root, "hakchi.exe"); ok, why = hakchi_exe_ok(exe)
            if ok:
                try: p = subprocess.Popen([exe] + list(cfg.get("hakchi_args", ["/portable"])), cwd=root); res["launched"] = True; res["hakchi_pid"] = p.pid
                except Exception as e: why = str(e)   # the collection IS applied and verified; only the launch failed: never roll back a verified state for that
            if not res["launched"]:
                res["launch_error"] = why; res["message"] += "; " + T("studio.hakchi_bridge.hakchi_not_opened", reason=why)
                res["recovery"] = T("studio.hakchi_bridge.games_prepared_checked_computer_only_opening", root=root)
        return res
    except Exception as e:
        res["message"] = f"failed: {e}"; res["error"] = str(e)
        save_journal()   # the journal must be on disk BEFORE rollback reads it (folders moved so far)
        try:
            rb = rollback(staging, tree, cfg); res["rolled_back"] = True; res["undo"] = rb
            res["recovery"] = T("studio.hakchi_bridge.recovery_nothing_changed" if not (rb["removed_folders"] or rb["restored_folders"] or rb["restored_ledger"] or rb["config_written"]) else "studio.hakchi_bridge.recovery_put_back")
        except Exception as e2:
            res["message"] += "; " + T("studio.hakchi_bridge.undo_not_finished", error=e2)
            res["recovery"] = T("studio.hakchi_bridge.undo_incomplete_recovery", journal=os.path.join(staging, 'journal.json'), backup=backup, ledger=LEDGER_NAME, games=os.path.join(backup, 'games'))
        save_journal(); return res

def rollback(staging: str, tree: HakchiTree | None = None, cfg: dict | None = None) -> dict:
    """Undo one preparation run from its journal and backup, and check it: config.json as it was (or absent again), every folder the run
    created removed, every folder it replaced back byte for byte with its earlier times, and this Studio's preparation record as it was.
    Unrelated content is never touched. Raises when any of that cannot be done or checked; running it again retries."""
    cfg = cfg or load_cfg(); jp = os.path.join(staging, "journal.json")
    j = json.load(open(jp, encoding="utf-8")) if os.path.exists(jp) else {"created_folders": []}
    tree = tree or HakchiTree(j.get("tree_root") or os.path.dirname(cfg["hakchi_exe"]))
    sums = json.load(open(os.path.join(staging, "backup", "SHA256SUMS.json"), encoding="utf-8"))
    bk = os.path.join(staging, "backup", "config.json"); want = sums["config.json"]; config_written = False
    if want is None:   # fresh tree before the run: the run created config.json, so restoring means removing it
        if os.path.exists(tree.cfg_path): os.remove(tree.cfg_path); config_written = True
    elif not os.path.exists(tree.cfg_path) or sha256_file(tree.cfg_path) != want or os.stat(tree.cfg_path).st_mtime_ns != os.stat(bk).st_mtime_ns:   # same bytes written again: its time too
        if sha256_file(bk) != want: raise RuntimeError(T("studio.hakchi_bridge.saved_copy_hakchi2_ce_s_settings"))
        shutil.copy2(bk, tree.cfg_path); config_written = True
    if (os.path.exists(tree.cfg_path) if want is None else sha256_file(tree.cfg_path) != want): raise RuntimeError(T("studio.hakchi_bridge.hakchi2_ce_s_settings_could_not"))
    removed = []
    for code in j.get("created_folders", []):
        d = os.path.join(tree.games_dir, code)
        if not os.path.isdir(d): continue
        mine = set(j.get("created_files", {}).get(code, [])) or None
        if os.path.exists(os.path.join(d, MARKER)) and (mine is None or set(_tree_files(d)) <= mine): shutil.rmtree(d); removed.append(code)
        elif mine is not None and set(_tree_files(d)) <= mine: shutil.rmtree(d); removed.append(code)   # placed only in part
        else: raise RuntimeError(T("studio.hakchi_bridge.new_folder_holds_files_studio_did", code=code))
    restored = []
    for r in j.get("replaced_folders", []):
        code = r["code"]; d = os.path.join(tree.games_dir, code)
        if os.path.isdir(d):
            cur = _tree_files(d)
            if _same_bytes(cur, r["files"]) and all(cur[k]["mtime_ns"] == v["mtime_ns"] for k, v in r["files"].items()): continue   # never removed
            if set(cur) - set(r["files"]) - set(r.get("new_files", {})): raise RuntimeError(T("studio.hakchi_bridge.folder_holds_files_neither_earlier_nor", code=code))
        if not _same_bytes(_tree_files(r["backup"]), r["files"]): raise RuntimeError(T("studio.hakchi_bridge.saved_copy_folder_does_not_match", code=code))
        if os.path.isdir(d): shutil.rmtree(d)
        shutil.copytree(r["backup"], d)
        for k, v in r["files"].items(): os.utime(os.path.join(d, k), ns=(v["mtime_ns"], v["mtime_ns"]))   # the earlier times: Hakchi2 CE's sync sees it unchanged
        back = _tree_files(d)
        if not _same_bytes(back, r["files"]) or any(back[k]["mtime_ns"] != v["mtime_ns"] for k, v in r["files"].items()): raise RuntimeError(T("studio.hakchi_bridge.folder_could_not_put_back_exactly", code=code))
        restored.append(code)
    restored_ledger = False
    if j.get("ledger_written"):
        lp = j.get("ledger_path") or os.path.join(cfg["staging_dir"], LEDGER_NAME); lw = sums.get(LEDGER_NAME)
        if lw is None:
            if os.path.exists(lp): os.remove(lp); restored_ledger = True
        elif not os.path.exists(lp) or sha256_file(lp) != lw or os.stat(lp).st_mtime_ns != os.stat(os.path.join(staging, "backup", LEDGER_NAME)).st_mtime_ns:
            lb = os.path.join(staging, "backup", LEDGER_NAME)
            if sha256_file(lb) != lw: raise RuntimeError(T("studio.hakchi_bridge.saved_copy_preparation_record_does_not"))
            shutil.copy2(lb, lp); restored_ledger = True
        if (os.path.exists(lp) if lw is None else sha256_file(lp) != lw): raise RuntimeError(T("studio.hakchi_bridge.preparation_record_could_not_put_back"))
    return {"restored_config": True, "config_written": config_written, "removed_folders": removed, "restored_folders": restored, "restored_ledger": restored_ledger}
