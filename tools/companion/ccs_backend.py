"""NES Classic catalog companion — a loopback-only local server (no network access, no background service: it runs
while the window is open and exits with Ctrl+C or when the Start-Catalog window is closed).

It serves reports/ (the catalog page, art and brand assets) from http://127.0.0.1:<port>/ so the page is same-origin
with the API, and exposes three JSON endpoints that only the served page can call:
  GET  /api/status            environment (hakchi path/hash check, running, console attached) — no secrets
  POST /api/preview           body {manifest} -> validates, saves reports/exports/<ts>-selection.json, returns the plan
  POST /api/apply             body {manifest, manifest_file} -> transactional PC-side staging into hakchi, verify (it never opens Hakchi2 CE)
  POST /api/install-hakchi    body {dry_run?} -> set up the pinned Hakchi2 CE 3.9.3 portable build from the verified package (only when absent):
                              starts the one setup at a time and answers at once {started, job}; a second request while it runs is refused
  GET  /api/install-hakchi/status  that setup's stage and outcome ({job}: running / done / failed, "changed") and what is on this computer now
  POST /api/install-driver    refused: Hakchi2 CE's own driver installer is never run (Connect Console sets up and repairs the connection)
  GET  /api/console/connection         the console's USB connection on this computer: its state and the repair Classic Cart Studio can make
  POST /api/console/connection/repair  body {instance, repair} -> that repair, with Windows' permission, then the connection checked again
  GET  /api/console/home/tasks, /api/console/home/task?id=  Task Details (console_tasks.py): each confirmed console operation and verification;
                              POST /api/console/home/task-export {id} -> the app's Save dialog -> the record as a JSON file
  POST /api/console/home/backup-folder  body {which: "primary"|"archive"} -> the app's own folder dialog -> that backup folder, saved in the backup settings
  GET  /api/library/local     read-only view of the console-management library on this computer (factory + custom games, checked state, content matches)
  GET  /api/personal          the personal game entries (Add Your Own Game / adopted local games)
  POST /api/personal/pick     native file picker -> identify (exact content match or new personal entry with a managed copy)
  POST /api/personal/relink   body {id} -> picker; accepted only when the content hash matches the entry
  POST /api/personal/replace-review  body {id} -> picker -> the chosen file read now and compared with the game's kept file ({token, kind,
                              old, new, changes}; nothing changed); replace-apply {token} makes that change once; replace-finish {id}
                              removes a replaced entry and its copy after the collections use the new one
  POST /api/personal/update   body {id, user:{title, version_label, description, year, publisher}}
  POST /api/personal/merge    body {id, meta:{title, version_label, description, year, publisher}, art?: data:image/jpeg|png, edited?, user?} (merge policy;
                              edited/user: a Studio backup's own edits kept with a collection, never over an edit or real value here)
  POST /api/personal/art      body {id} -> picker (image) -> stored thumbnail
  POST /api/personal/remove   body {id, delete_copy?}
  POST /api/library/adopt     create personal entries for local custom games the inventory does not know (read-only towards Hakchi)
  POST /api/personal/ingest-path  body {path}  (rehearsal/test configurations only: no dialog)
  GET  /api/version           public: app id, version, protocol number, whether this caller is the desktop app (CORS for allow-listed origins only)
  POST /api/import/pick       body {mode: files|folder, paths} -> the files or folder chosen in the app's own dialog -> background import job {job}
  GET  /api/import/status?job=..  progress, per-file results, errors; POST /api/import/cancel {job}
  GET  /api/library/store     managed copies of known versions (files the person imported) — what can be prepared without the dev store
  POST /api/library/locate    body {version_id, path} -> accepted only when the chosen file's content hash is that version
  POST /api/files/*           the app's own Open, Save and folder dialog (local_files.py): places, list, mkdir, stat, grant, write;
                              GET /api/files/read?token=: a file the person chose (desktop principal only)
  /api/discovery/*            deep ROM discovery (discovery_api.py): start, status, pause, resume, cancel, results, revalidate, roots,
                              jobs: a search reads files and reports what is in them and changes nothing; add, add-status, add-cancel:
                              the person's final Add (discovery_add.py: a verified copy, or a link to where the game was found)
                              (desktop principal only)
Security: binds 127.0.0.1 only and refuses any Host header other than 127.0.0.1/localhost (DNS rebinding). Two callers exist:
  * the page served by the companion itself (same origin): POSTs carry X-CCS-Token = the per-process token embedded in the page;
  * Classic Cart Studio for Windows (its window shows the bundled site under an allow-listed origin): CORS with an exact-origin
    allow list, OPTIONS preflight (incl. Private Network Access), and Authorization: Bearer <the per-run host token>.
  The public website never authenticates: it may only hand over a collection or a .ccs package (handoff endpoints below).
Tokens never appear in URLs or in the public page source; a request whose Origin is not allow-listed gets no CORS headers (the
browser blocks the response) and a 403. No generic command or path parameters are accepted (the hakchi executable comes from
companion.json and must hash-match the recorded 3.9.3 build); manifests are written only under the exports folder. It never
touches the console.
"""
from __future__ import annotations
import os, sys, json, secrets, time, re, mimetypes, http.server, socketserver, threading, webbrowser, argparse, hashlib, urllib.parse
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
import hakchi_bridge as hb
import bundle_integrity   # noqa: E402  the installation's integrity (nothing is ever downloaded to repair it)
import hakchi_inspect as hi
import personal as ps
import console_runs as cr   # console engine runs: one worker process per run (Gate G1 in code inside the worker)
from version import VERSION, CHANNEL, PROTOCOL, APP_ID, SITE_ORIGINS, SITE_URL
from common import SITE_ROOT, DATA_ROOT, FROZEN, data_path, art_alias

CFG = hb.load_cfg(); TOKEN = secrets.token_urlsafe(24); ROOT = SITE_ROOT
mimetypes.add_type("application/json", ".json"); mimetypes.add_type("audio/mp4", ".m4a")   # HOME Music
LOCK = threading.Lock()
SETUP = {"job": None}; SETUP_LOCK = threading.Lock()   # Set Up Hakchi2 CE: one at a time; its last stage and outcome kept for the page to read again
ORIGIN_RE = re.compile(r"^https://[a-z0-9.-]+$|^http://(127\.0\.0\.1|localhost)(:\d+)?$")
def allowed_origins(port: int) -> set:
    own = {f"http://127.0.0.1:{port}", f"http://localhost:{port}"}
    extra = {o.rstrip("/") for o in (CFG.get("allowed_origins") or []) if isinstance(o, str) and ORIGIN_RE.match(o.rstrip("/"))}
    return set(SITE_ORIGINS) | own | extra
ALLOWED: set = set()


# ---- desktop host channel: Classic Cart Studio for Windows starts this backend headless and hands it a per-run token through the
#      environment. Requests carrying that token (Authorization: Bearer) from the website's origin are the "desktop" principal:
#      an exact-origin, authenticated caller (the only one besides this server's own page). The token never appears in URLs, logs or pages of other origins.
HOST_TOKEN = os.environ.pop("CCS_HOST_TOKEN", "") or ""
HOST_PID = int(os.environ.pop("CCS_HOST_PID", "0") or 0)
CAPABILITIES = ["library", "personal", "import", "locate", "prepare", "handoff", "ccs-package", "ccs-package-2", "package-save", "package-jobs", "studio-backup", "game-saves", "desktop-state", "shutdown", "console-sim", "native-home-package", "native-preview", "content-overrides", "play-on-pc", "play-embedded", "included-games", "file-dialog", "rom-discovery"]
SERVER_REF: dict = {"srv": None}
def _desktop_principal(auth: str, origin: str) -> dict | None:
    if not HOST_TOKEN or not auth.startswith("Bearer "): return None
    tok = auth[7:].strip()
    if len(tok) != len(HOST_TOKEN) or not secrets.compare_digest(tok, HOST_TOKEN): return None
    if origin not in ALLOWED: return None
    return {"origin": origin, "expires": 2 ** 31, "desktop": True, "token": "desktop"}

# ---- website -> desktop collection handoff: a bounded inbox of offered collections (the website may only ADD; only the desktop
#      principal can list, take or discard). Non-destructive, idempotent by offer id, expires, capped. ----
HANDOFF: dict = {}
# A connection that sends nothing for this long is closed: a stalled upload cannot hold a thread, a partial file or a socket. It is an
# inactivity limit, not a duration limit: every received piece restarts it, so a large transfer that keeps arriving is never cut off.
# 120 s covers real pauses on this computer (a sleeping drive spinning up, antivirus scanning, a cloud file still downloading) with room
# to spare. CCS_HELPER_IDLE_TIMEOUT is for tests only (shorter waits); there is no user setting.
try: IDLE_TIMEOUT = min(3600.0, max(1.0, float(os.environ.get("CCS_HELPER_IDLE_TIMEOUT") or 120)))
except ValueError: IDLE_TIMEOUT = 120.0
HANDOFF_MAX, HANDOFF_TTL, HANDOFF_MAX_BYTES, HANDOFF_RATE = 8, 20 * 60, 32_000_000, 30   # a complete library with loadouts fits
_handoff_times: list = []
OFFER_ID = re.compile(r"^[A-Za-z0-9-]{8,64}$")
def handoff_path(): return data_path("handoff-inbox.json")
def handoff_load():
    try:
        j = json.load(open(handoff_path(), encoding="utf-8"))
        if isinstance(j, dict): HANDOFF.update({k: v for k, v in j.items() if isinstance(v, dict)})
    except Exception: pass
def handoff_save():
    try:
        os.makedirs(DATA_ROOT, exist_ok=True); tmp = handoff_path() + ".tmp"
        json.dump(HANDOFF, open(tmp, "w", encoding="utf-8")); os.replace(tmp, handoff_path())
    except Exception: pass
def handoff_prune():
    now = time.time()
    for k in [k for k, v in HANDOFF.items() if now - v.get("received", 0) > HANDOFF_TTL]: HANDOFF.pop(k, None)
    while len(HANDOFF) > HANDOFF_MAX: HANDOFF.pop(min(HANDOFF, key=lambda k: HANDOFF[k].get("received", 0)), None)
def handoff_validate(body: dict) -> tuple[dict | None, str]:
    oid = str(body.get("id") or "")
    if not OFFER_ID.match(oid): return None, T("studio.backend.handoff_could_not_read_reload_page")
    man = body.get("collection")
    if not isinstance(man, dict): return None, T("studio.backend.collection_could_not_read_reload_page")
    if not isinstance(man.get("schema"), str) or not man["schema"].startswith("nes-classic-collection/"): return None, T("studio.backend.collection_comes_from_unknown_newer_version")
    import platform_ids
    tgt = platform_ids.resolve_target(man, "collection", man.get("selections"), man.get("games"), man.get("personal_library"))
    if not tgt["ok"]: return None, tgt["text"]
    import rom_identity   # a game listed for one game system whose game file is another system's: the collection is not used
    if rom_identity.system_conflicts(man.get("selections"), man.get("games"), personal_entries=rom_identity.personal_entries(man.get("personal_library"))):
        return None, T("studio.snes_files.collection_other_system")
    games = man.get("selections") if isinstance(man.get("selections"), list) else man.get("games")   # schema 4 uses "selections"; older files "games"
    if not isinstance(games, list) or len(games) > 2000: return None, T("studio.backend.collection_has_more_than_2000_games")
    for g in games:
        gid = (g.get("version_id") or g.get("game_id")) if isinstance(g, dict) else None
        if not isinstance(gid, str) or not gid or len(gid) > 128: return None, T("studio.backend.game_collection_has_no_version_reload")
    name = str(man.get("name") or body.get("name") or T("studio.backend.collection"))[:120]
    return {"id": oid, "name": name, "count": len(games), "schema": man["schema"], "collection": man, "fingerprint": hashlib.sha256(json.dumps(man, sort_keys=True, separators=(",", ":")).encode()).hexdigest()}, ""

def desktop_state_path(): return data_path("desktop-state.json")
def home_state_path(): return data_path("home-state.json")
# ---- native HOME packages (N2): one build at a time, in the background, from the configuration the page sends ----
NATIVE_JOBS: dict[str, dict] = {}

def _same_console_package(cur: str, new: str, cpk) -> bool:
    """the package staged before (cur) is the new one again: their manifests name the same files with the same sizes and SHA-256 and say
    the same of everything else, apart from the time each was built, and the earlier package itself still checks out whole (every file
    read). Anything unreadable or different: not the same"""
    try:
        with open(os.path.join(cur, "MANIFEST.json"), "rb") as f: a = json.loads(f.read())
        with open(os.path.join(new, "MANIFEST.json"), "rb") as f: b = json.loads(f.read())
        if not isinstance(a, dict) or not isinstance(b, dict): return False
        a.pop("created_utc", None); b.pop("created_utc", None)
        return a == b and bool(cpk.verify(cur, notices=True)["ok"])
    except (OSError, ValueError, KeyError, TypeError, AttributeError): return False

def console_package_stage(manifest, home, pack_dir) -> dict:
    """the console package of this configuration, staged under <native HOME root>/console/current/mod in CCS HOME's one layout (CCS Mod
    provides CCS HOME; its leave item, Choose Another Menu, is decided on the console: CCS Nucleus's startup chooser when that is installed,
    otherwise Original Menu). Built into a new folder, checked, then put in place of the previous one as a whole (which is removed only after
    that). When the new package is the previous one again (every file the same; only the time it was built differs) and the previous one
    still checks out, the previous one stays as it is: a console that already has it is then told so by the installation's own comparison
    of every file, and nothing is copied to it again. Nothing is sent anywhere"""
    from native_home import package as nhp, console_package as cpk; import shutil
    root = os.path.join(nhp.package_root(), "console"); os.makedirs(root, exist_ok=True); stage = os.path.join(root, "staging-" + secrets.token_hex(4)); os.makedirs(stage)
    r = cpk.build_console(manifest, home, os.path.join(stage, "mod"), layout="mod", pack_dir=pack_dir, label=str(manifest.get("name") or "HOME")[:80])
    if not r.get("ok"): shutil.rmtree(stage, ignore_errors=True); return {"ok": False, "error": r.get("error")}
    un = (r.get("manifest") or {}).get("unavailable") or []
    if un:   # the whole collection or nothing: a console package never leaves out a game whose ROM file is not usable here
        shutil.rmtree(stage, ignore_errors=True); import play as _pl
        return {"ok": False, "code": "incomplete", "error": _pl._incomplete_text(un), "unavailable": un[:50]}
    v = cpk.verify(os.path.join(stage, "mod"), notices=True)
    if not v["ok"]: shutil.rmtree(stage, ignore_errors=True); return {"ok": False, "error": T("studio.backend.console_package_did_not_check_out", problems="; ".join(v["problems"][:3]))}
    cur = os.path.join(root, "current"); old = os.path.join(root, "previous-" + secrets.token_hex(4)); m = r["manifest"]
    if _same_console_package(os.path.join(cur, "mod"), os.path.join(stage, "mod"), cpk): shutil.rmtree(stage, ignore_errors=True)
    else:
        if os.path.isdir(cur): os.replace(cur, old)
        os.replace(stage, cur); shutil.rmtree(old, ignore_errors=True)
    return {"ok": True, "games": m["games"], "playable": m["playable"], "unavailable": m["unavailable"][:50], "startup": m["startup"], "sizes": m["sizes"], "total_bytes": m["total_bytes"], "files": len(m["files"]), "layout": "mod"}

def native_package_start(manifest, home) -> dict:
    """starts building the console's native HOME package from the user's collection and HOME configuration (staged on this PC
    only; nothing is sent to a console). One build at a time; a second request while one runs returns that job."""
    with LOCK:
        run = next((j for j in NATIVE_JOBS.values() if j["state"] == "running"), None)
        if run: return {"ok": False, "busy": True, "job": run["id"], "error": T("studio.backend.native_home_package_already_being_prepared")}
        jid = secrets.token_hex(6); job = {"id": jid, "state": "running", "started": time.time(), "progress": {"stage": "configuration", "done": 0, "total": 0, "text": ""}, "result": None}
        NATIVE_JOBS.clear(); NATIVE_JOBS[jid] = job
    def progress(stage, done, total, text=""):
        with LOCK: job["progress"] = {"stage": stage, "done": done, "total": total, "text": str(text)[:120]}
    def run():
        try:
            from native_home import package as nhp
            res = nhp.build(manifest, home, progress=progress)
        except Exception as e: res = {"ok": False, "status": "failed", "ready": False, "error": T("studio.backend.native_home_package_could_not_prepared", error=e)}
        if res.get("ok"):   # the console package beside it (the player, the exact ROM files, the startup images, the installed session)
            progress("console", 0, 0, T("studio.backend.console_package"))
            try: res["console"] = console_package_stage(manifest, home, res["package_dir"])
            except Exception as e: res["console"] = {"ok": False, "error": T("studio.backend.console_package_could_not_prepared", error=e)}
        with LOCK: job["result"] = res; job["state"] = "done"; job["finished"] = time.time()
    threading.Thread(target=run, daemon=True, name="native-home-package").start()
    return {"ok": True, "job": jid}

def native_package_status(jid: str) -> dict | None:
    with LOCK:
        j = NATIVE_JOBS.get(jid)
        return None if not j else {"id": j["id"], "state": j["state"], "progress": dict(j["progress"]), "result": j["result"]}

def home_state_load() -> dict:
    try: return json.load(open(home_state_path(), encoding="utf-8"))
    except Exception: return {}
def home_state_save(state: dict) -> dict:
    state = dict(state); state["saved_at"] = time.strftime("%Y-%m-%dT%H:%M:%S"); tmp = home_state_path() + ".tmp"
    json.dump(state, open(tmp, "w", encoding="utf-8"), ensure_ascii=False); os.replace(tmp, home_state_path()); return state
# The app's durable copy of the page's own storage (desktop-state.json). It carries a revision number: a write names the revision it
# replaces and is accepted only while that is still the current one, so a write that arrives late (an earlier request still on its way)
# can never land over a newer one. Reads and writes hold DSTATE_LOCK (requests are answered on several threads). A copy that cannot be
# read is never treated as missing: it is reported as unreadable and never written over.
DSTATE_LOCK = threading.RLock()
class DesktopStateUnreadable(Exception): pass
class DesktopStateStale(Exception):
    def __init__(self, rev: int): super().__init__("stale"); self.rev = rev
def _dstate_valid(j) -> bool:
    ls = j.get("ls") if isinstance(j, dict) else None
    return isinstance(ls, dict) and all(isinstance(k, str) and isinstance(v, str) for k, v in ls.items()) and isinstance(j.get("rev", 0), int)
def desktop_state_read() -> tuple[str, dict | None]:
    """("absent", None) when no durable copy was ever written; ("ok", state) with its "rev" (0 for a copy written before revisions);
    ("unreadable", None) when one exists but cannot be read or is not a durable copy. A save interrupted by an earlier version (its file
    moved aside, its new one complete beside it) is read from the newest complete file it left."""
    p = desktop_state_path(); cands = [p] if os.path.exists(p) else [q for q in (p + ".tmp", p + ".bak") if os.path.exists(q)]
    if not cands: return "absent", None
    for q in cands:
        try:
            with open(q, encoding="utf-8") as f: j = json.load(f)
        except (OSError, ValueError): continue
        if _dstate_valid(j): return "ok", dict(j, rev=int(j.get("rev", 0)))
    return "unreadable", None
DURABLE_GAME_KEYS = ("studio-collections-v2", "nes-classic-selection-v1", "nes-classic-decisions-v1", "studio-collection-v1", "nes-classic-favorites-v1")
def desktop_state_uses(game_id: str) -> bool:
    """the app's durable copy of the page's collections still names this game (or cannot be read: never taken to mean "not used")"""
    q = json.dumps(game_id)
    with DSTATE_LOCK:
        st, j = desktop_state_read()
    if st == "absent": return False
    if st != "ok": return True
    try:
        ls = j.get("ls") or {}
        for k in DURABLE_GAME_KEYS:
            v = ls.get(k)
            if v is None: continue
            o = json.loads(v)
            for r in ((o.get("items") or {}).values() if k == "studio-collections-v2" and isinstance(o, dict) else [o]):
                if isinstance(r, dict):
                    r = dict(r); r.pop("personalCache", None)
                    if isinstance(r.get("coll"), dict): r["coll"] = {a: b for a, b in r["coll"].items() if a != "personalCache"}
                if q in json.dumps(r): return True
        return False
    except Exception: return True
def desktop_state_save(state: dict, base_rev: int) -> dict:
    """Write the durable copy when base_rev is the current revision (DesktopStateStale otherwise; DesktopStateUnreadable when the current
    copy cannot be read: it is kept as it is). The new copy is complete on disk before it replaces the old one; the old one is kept beside
    it as .bak. Returns the saved state with its new "rev"."""
    import shutil
    with DSTATE_LOCK:
        cur, j = desktop_state_read()
        if cur == "unreadable": raise DesktopStateUnreadable()
        now = int(j["rev"]) if cur == "ok" else 0
        if int(base_rev) != now: raise DesktopStateStale(now)
        os.makedirs(DATA_ROOT, exist_ok=True); p = desktop_state_path(); tmp = p + ".tmp"
        state = dict(state); state["saved_at"] = time.strftime("%Y-%m-%dT%H:%M:%S"); state["rev"] = now + 1
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump(state, f); f.flush(); os.fsync(f.fileno())
        if os.path.exists(p): shutil.copyfile(p, p + ".bak")
        os.replace(tmp, p); return state

def host_watchdog():
    """When the desktop host that started us goes away, stop too (no orphaned backend holding the port)."""
    if not HOST_PID: return
    import ctypes
    k32 = ctypes.windll.kernel32; SYNCHRONIZE = 0x00100000
    h = k32.OpenProcess(SYNCHRONIZE, False, HOST_PID)
    if not h: return
    def run():
        k32.WaitForSingleObject(h, 0xFFFFFFFF)   # INFINITE: returns when the host process ends
        srv = SERVER_REF.get("srv")
        if srv: threading.Thread(target=srv.shutdown, daemon=True).start()
    threading.Thread(target=run, daemon=True, name="host-watchdog").start()


PREVIEW_LOCK = threading.Lock()   # one collection check at a time (save_manifest, the plan and the reuse count read and write shared files)
PREVIEW_QUEUE_WAIT = 300.0        # seconds a second check waits for the one running
PREVIEW_ENV_WAIT = 2.0            # seconds a check waits for this computer's own checks before it answers with "checking"
def save_manifest(man: dict) -> str:
    """the checked collection as a new file of its own: created exclusively, so two saves in the same second never share a name"""
    os.makedirs(CFG["exports_dir"], exist_ok=True)
    stamp = time.strftime("%Y%m%d-%H%M%S"); data = json.dumps(man, indent=1).encode("utf-8")
    for k in range(1, 1000):
        p = os.path.join(CFG["exports_dir"], f"{stamp}-selection.json" if k == 1 else f"{stamp}-selection-{k}.json")
        try: fd = os.open(p, os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, "O_BINARY", 0))
        except FileExistsError: continue
        with os.fdopen(fd, "wb") as f: f.write(data)
        return p
    raise OSError(T("studio.backend.no_free_name_checked_collection_s"))

# ---- Classic Cart Studio's HOME on the console (K3; docs/console-install-architecture.md sections 13 and 14) ----
HOME_OPS = [   # the distinct operations, in the order the app shows them; availability is read from the gate in code, never from the page
    {"id": "prepare", "label": T("studio.backend.prepare_console_package"), "tier": None, "text": T("studio.backend.builds_home_menu_game_player_exact")},
    {"id": "rehearse", "label": T("studio.backend.rehearse_simulated_console"), "tier": "simulate", "text": T("studio.backend.runs_every_step_against_disposable_stand")},
    {"id": "inspect", "label": T("studio.backend.check_console"), "tier": "inspect", "text": T("studio.backend.reads_your_console_over_usb_model")},
    {"id": "first-setup", "label": T("studio.backend.first_time_console_setup"), "tier": "workbench", "text": T("studio.backend.console_needs_hakchi_from_hakchi2_ce")},
    {"id": "install", "label": T("studio.backend.install_update_home"), "tier": "install", "text": T("studio.backend.installs_reviewed_plan_checked_console_after")},
    {"id": "recover", "label": T("studio.backend.recover_remove"), "tier": "install", "text": T("studio.backend.recovers_interrupted_installation_removes_home_exactly")},
    {"id": "export", "label": T("studio.backend.copy_console_s_saves"), "tier": "inspect", "text": T("studio.backend.copies_ccs_home_s_saves_slots")},
]
HOME_PROFILES_UI = [{"name": "hakchi-ready", "label": T("studio.backend.nes_classic_hakchi_room_spare")}, {"name": "nearly-full", "label": T("studio.backend.nes_classic_hakchi_nearly_full")},
                    {"name": "with-mod", "label": T("studio.backend.nes_classic_ccs_mod_already_installed")},
                    {"name": "with-nucleus", "label": T("studio.backend.nes_classic_ccs_nucleus_already_installed")},
                    {"name": "with-mod-nucleus", "label": T("studio.backend.nes_classic_ccs_mod_ccs_nucleus")},
                    {"name": "with-chooser", "label": T("studio.backend.nes_classic_ccs_nucleus_startup_chooser")},
                    {"name": "with-all", "label": T("studio.backend.nes_classic_ccs_mod_ccs_nucleus_2")},
                    {"name": "stock", "label": T("studio.backend.nes_classic_without_hakchi_first_time")},
                    {"name": "snes-ready", "label": T("studio.backend.super_nes_classic_hakchi_room_spare")}]
HOME_SCENARIOS_UI = {"first-install": T("studio.backend.first_installation"), "update": T("studio.backend.update_from_earlier_home"), "repeat": T("studio.backend.same_home_again"), "repair": T("studio.backend.repair_changed_file"), "interrupted": T("studio.backend.connection_lost_during_installation")}
def _transport_worker() -> dict:
    """the console transport worker shipped beside the app (tools/console-worker): identified here, never started for a connection here"""
    from console_engine.worker_console import worker_exe
    exe = worker_exe()
    if not exe: return {"present": False}
    try:
        with open(exe, "rb") as f: h = hashlib.sha256(f.read()).hexdigest()
    except OSError: return {"present": False}
    rec = None
    try:
        with open(os.path.join(bundle_integrity.BUNDLE, bundle_integrity.MANIFEST_NAME), encoding="utf-8") as f: rec = (json.load(f).get("files") or {}).get("console-worker/ccs-console-worker.exe")
    except (OSError, ValueError): pass
    from console_engine import gate as cg
    return {"present": True, "sha256": h, "recorded": bool(rec) and rec.get("sha256") == h, "physical": cg.allowed("inspect"), "text": T("studio.backend.present") if cg.allowed("inspect") else T("studio.backend.present_real_connections_turned_off_build")}
def console_home_status() -> dict:
    """read directly (no worker is started): the staged package, the PC-side records, the gate, the checked console"""
    from native_home import package as nhp
    from console_engine import gate as cg
    from console_engine.worker import read_home_records
    from console_engine import ccs_install as CI
    import console_home
    man = None; staged = None   # the staged package's MANIFEST.json SHA-256
    d = CI.staged_package(os.path.join(nhp.package_root(), "console", "current"))
    if d:
        try:
            with open(os.path.join(d, "MANIFEST.json"), "rb") as fh: mb = fh.read()
            m = json.loads(mb); staged = hashlib.sha256(mb).hexdigest()
            man = {"label": m.get("label"), "games": m.get("games"), "playable": m.get("playable"), "total_bytes": m.get("total_bytes"), "startup": m.get("startup"),
                   "layout": m.get("layout"), "version": staged[:16], "unavailable": (m.get("unavailable") or [])[:50]}
        except (OSError, ValueError): man = None; staged = None
    recs = read_home_records(os.path.join(cr.ROOT, "records"), staged)
    allowed = console_home.DISPATCH.allowed   # the dispatcher's gate: the code constants in the app (a test's own dispatcher answers for itself)
    st = cg.state(); ops = [dict(o, available=(o["tier"] in (None, "simulate", "workbench") or (o["tier"] in ("inspect", "install") and allowed(o["tier"])))) for o in HOME_OPS]
    return {"ok": True, "staged": man, "records": recs, "gate": st, "operations": ops, "profiles": HOME_PROFILES_UI, "scenarios": HOME_SCENARIOS_UI, "transport_worker": _transport_worker(),
            "console": console_home.DISPATCH.status_console()}
def console_home_post(h, op: str, body: dict):
    """one dispatcher (console_home.py) for the rehearsals and the physical operations; the gate is asked there first"""
    import console_home
    code, obj = console_home.DISPATCH.post(op, body if isinstance(body, dict) else {})
    return h._json(code, obj)

class H(http.server.BaseHTTPRequestHandler):
    server_version = "ccs-backend/1.0"
    timeout = IDLE_TIMEOUT          # per receive/send on this connection (socket timeout); see IDLE_TIMEOUT
    protocol_version = "HTTP/1.1"   # keep-alive: Chromium reuses the connection it opened for a CORS preflight for the actual request; an
                                    # HTTP/1.0 server closing after the preflight left those requests waiting until the page's timeout
    def log_message(self, fmt, *a):
        # request lines for /api/ only. The server also calls this with other arguments: a timed-out idle kept-alive connection logs
        # ("Request timed out: %r", the exception), which is not a request line and is closed quietly (it was a TypeError before)
        if a and isinstance(a[0], str) and "/api/" in a[0] and sys.stderr is not None:   # a windowed (frozen) build may have no stderr
            try: sys.stderr.write("%s - %s\n" % (self.address_string(), fmt % a))
            except Exception: pass
    def log_failure(self, what: str):
        """a request that failed inside the backend: its reason and traceback in the backend's log (the page gets the reason as well)"""
        import traceback
        if sys.stderr is None: return
        try: sys.stderr.write("%s - %s failed: %s\n" % (self.address_string(), what, traceback.format_exc().rstrip()))
        except Exception: pass
    def _cors(self):
        """CORS headers only for an exact allow-listed Origin; anything else gets none (the browser then withholds the response)."""
        o = self.headers.get("Origin", "")
        if o and o in ALLOWED:
            self.send_header("Access-Control-Allow-Origin", o); self.send_header("Vary", "Origin"); self.send_header("Access-Control-Expose-Headers", "X-CCS-Protocol, X-CCS-Version")
        self.send_header("X-CCS-Protocol", str(PROTOCOL)); self.send_header("X-CCS-Version", VERSION)
    def _json(self, code: int, obj: dict):
        try:   # an unread request body must not leak into the next request on a kept-alive connection. A small one (a refused
            # request's JSON) is read and dropped: closing a socket with unread bytes makes Windows reset the connection, and the client
            # could lose this response. A large one is not read; the connection is closed after the response instead.
            n = int(self.headers.get("Content-Length", "0") or 0)
            if n > 0 and not getattr(self, "_body_read", False):
                self._body_read = True
                if n <= 1 << 20:
                    try: self._recv(n)
                    except Exception: self.close_connection = True
                else: self.close_connection = True
        except ValueError: self.close_connection = True
        b = json.dumps(obj).encode("utf-8"); self.send_response(code); self.send_header("Content-Type", "application/json; charset=utf-8"); self.send_header("Content-Length", str(len(b)))
        self.send_header("Cache-Control", "no-store"); self.send_header("X-Content-Type-Options", "nosniff"); self._cors(); self.end_headers(); self.wfile.write(b)
    def _host_ok(self) -> bool:
        """Defense in depth against DNS rebinding: the server answers only when addressed as 127.0.0.1 or localhost (any other Host header is refused outright)."""
        return bool(re.match(r"^(127\.0\.0\.1|localhost)(:\d+)?$", self.headers.get("Host", "")))
    def _origin(self) -> str:
        o = self.headers.get("Origin") or ""
        if not o and self.headers.get("Referer"): o = "/".join(self.headers["Referer"].split("/", 3)[:3])
        return o.rstrip("/")
    def _same_origin(self) -> bool:
        host = self.headers.get("Host", ""); o = self._origin()
        return self._host_ok() and bool(re.match(r"^http://(127\.0\.0\.1|localhost)(:\d+)?$", o)) and o.split("//", 1)[1] == host
    def _cross_site(self) -> bool:
        """True when the browser says the request did not come from this server's own origin (Origin header or Sec-Fetch-Site)."""
        o = self._origin(); sfs = self.headers.get("Sec-Fetch-Site", "")
        if o: return not self._same_origin()
        return sfs not in ("", "same-origin", "none")
    def _bearer(self) -> dict | None:
        """The desktop host's per-run token, from an allow-listed Origin (the only bearer this server accepts)."""
        a = self.headers.get("Authorization", ""); o = self._origin()
        if not a.startswith("Bearer ") or not o or o not in ALLOWED: return None
        return _desktop_principal(a, o)
    def _protocol_ok(self) -> bool:
        try: return int(self.headers.get("X-CCS-Protocol") or PROTOCOL) <= PROTOCOL
        except ValueError: return False
    def _authed(self) -> bool:
        """Same-origin page with the per-process token, or the desktop app with its host token."""
        if not self._host_ok(): return False
        if self._same_origin() and secrets.compare_digest(self.headers.get("X-CCS-Token", ""), TOKEN): return True
        return self._bearer() is not None
    def do_OPTIONS(self):
        """CORS preflight (incl. Chrome/Edge Private Network Access) for allow-listed origins only."""
        o = self.headers.get("Origin", "")
        if not self._host_ok() or o not in ALLOWED: self.send_response(403); self.send_header("Content-Length", "0"); self.end_headers(); return
        self.send_response(204); self._cors(); self.send_header("Access-Control-Allow-Methods", "GET, POST, OPTIONS"); self.send_header("Access-Control-Allow-Headers", "Content-Type, Authorization, X-CCS-Protocol")
        self.send_header("Access-Control-Max-Age", "600")
        if self.headers.get("Access-Control-Request-Private-Network", "").lower() == "true": self.send_header("Access-Control-Allow-Private-Network", "true")
        if self.headers.get("Access-Control-Request-Local-Network", "").lower() == "true": self.send_header("Access-Control-Allow-Local-Network", "true")
        self.send_header("Content-Length", "0"); self.end_headers()
    def _files_post(self, path: str):
        import local_files as lf
        lf.PLACES_OVERRIDE = CFG.get("file_places") if CFG.get("rehearsal_tree") and isinstance(CFG.get("file_places"), list) else None   # tests only
        if path == "/api/files/write":   # the page's bytes into the file the person chose to save to (its token, from /api/files/grant)
            tok = dict(x.split("=", 1) for x in (self.path.split("?", 1)[1] if "?" in self.path else "").split("&") if "=" in x).get("token", "")
            n = int(self.headers.get("Content-Length", "0") or 0)
            if n > 4_000_000_000: return self._json(413, {"ok": False, "error": T("studio.backend.file_too_large_save_way_4")})
            self._body_read = True
            def body(f):
                left = n
                while left > 0:
                    b = self._recv(min(1 << 20, left))
                    if not b: raise ValueError(T("studio.backend.file_stopped_arriving_so_not_saved"))
                    f.write(b); left -= len(b)
            r = lf.write_to(self, tok, body); return self._json(200 if r.get("ok") else 409, r)
        try: body = self._body()
        except Exception as e: return self._json(400, {"ok": False, "error": T("studio.backend.request_could_not_read", error=e)})
        if path == "/api/files/places": return self._json(200, {"ok": True, "places": lf.places()})
        if path == "/api/files/list": return self._json(200, lf.list_folder(body.get("path") or ""))
        if path == "/api/files/stat":
            ps_ = body.get("paths") if isinstance(body.get("paths"), list) else [body.get("path")]
            return self._json(200, {"ok": True, "items": [lf.stat(p) for p in ps_[:500]]})
        if path == "/api/files/mkdir": r = lf.make_folder(body.get("path") or "", body.get("name") or ""); return self._json(200 if r.get("ok") else 409, r)
        if path == "/api/files/grant":
            mode = str(body.get("mode") or "")
            r = lf.grant([str(p) for p in (body.get("paths") or []) if isinstance(p, str)], mode); return self._json(200 if r.get("ok") else 409, r)
        return self._json(404, {"ok": False, "error": T("studio.backend.unknown_endpoint")})
    def _send_chosen(self, token: str):
        import local_files as lf
        p = lf.read_path(token)
        if not p: return self._json(404, {"ok": False, "error": T("studio.backend.file_no_longer_ready_read_choose")})
        try:
            size = os.path.getsize(p)
            with open(p, "rb") as f:
                self.send_response(200); self.send_header("Content-Type", "application/octet-stream"); self.send_header("Content-Length", str(size))
                self.send_header("Cache-Control", "no-store"); self.send_header("X-Content-Type-Options", "nosniff"); self._cors(); self.end_headers()
                for chunk in iter(lambda: f.read(1 << 20), b""): self.wfile.write(chunk)
        except OSError as e:
            try: self._json(409, {"ok": False, "error": T("studio.backend.file_could_not_read", error=e.strerror or e)})
            except Exception: pass
    def _chosen(self, body: dict, key: str = "path") -> str:
        """the file or folder the person chose in the app's own dialog, as the page sent it (the desktop principal; a path in a rehearsal
        configuration too); '' when there is none"""
        import local_files as lf
        b = self._bearer()
        if not ((b and b.get("desktop")) or CFG.get("rehearsal_tree")): return ""
        return lf.chosen(body, key)
    def _chosen_list(self, body: dict) -> list:
        import local_files as lf
        b = self._bearer()
        if not ((b and b.get("desktop")) or CFG.get("rehearsal_tree")): return []
        return lf.chosen_list(body)
    def _html(self, code: int, html: str):
        b = html.encode("utf-8"); self.send_response(code); self.send_header("Content-Type", "text/html; charset=utf-8"); self.send_header("Content-Length", str(len(b))); self.send_header("Cache-Control", "no-store")
        self.send_header("X-Frame-Options", "DENY"); self.send_header("Content-Security-Policy", "frame-ancestors 'none'; default-src 'self' 'unsafe-inline'"); self.send_header("Referrer-Policy", "no-referrer"); self.end_headers(); self.wfile.write(b)
    def _recv(self, k: int) -> bytes:
        """One read of the request body. Nothing for IDLE_TIMEOUT seconds ends the request: the connection is closed after the error
        response and the caller removes what it had kept. The log records the route and the timing, never the content."""
        try: return self.rfile.read(k)
        except TimeoutError:
            self._stalled = True; self.close_connection = True
            try: sys.stderr.write(f"{self.address_string()} - request body stalled on {self.path.split('?')[0]}: nothing for {int(self.timeout)} s; connection closed\n")
            except Exception: pass
            raise ValueError(T("studio.backend.request_stopped_arriving_nothing_seconds_so", timeout=int(self.timeout)))
    def _body(self) -> dict:
        n = int(self.headers.get("Content-Length", "0") or 0)
        if n > 20_000_000: raise ValueError(T("studio.backend.body_too_large"))
        self._body_read = True
        return json.loads(self._recv(n).decode("utf-8") or "{}")
    def do_GET(self):
        path, _, qs = self.path.partition("?")
        if not self._host_ok(): return self._json(403, {"ok": False, "error": T("studio.backend.forbidden_host")})
        if path == "/api/ping": return self._json(200, {"ok": True})
        if path == "/api/version":   # public discovery endpoint: no local paths, no secrets
            b = self._bearer(); return self._json(200, {"ok": True, "app": APP_ID, "version": VERSION, "channel": CHANNEL, "protocol": PROTOCOL, "paired": b is not None, "desktop": bool(b and b.get("desktop")), "expires": int(b["expires"]) if b else None, "pair_required": self._cross_site(), "frozen": FROZEN, "capabilities": CAPABILITIES, "handoff_pending": len(HANDOFF) if (b and b.get("desktop")) else None})
        if path.startswith("/api/"):
            if not self._protocol_ok(): return self._json(426, {"ok": False, "error": T("studio.backend.classic_cart_studio_windows_computer_older"), "protocol": PROTOCOL, "version": VERSION})
            if self._cross_site() and not self._bearer(): return self._json(401, {"ok": False, "error": T("studio.backend.only_classic_cart_studio_windows_can"), "pair_required": True})
        if path == "/api/files/read":   # a file the person chose in the app's own dialog, for the page to read (desktop principal only)
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.available_only_classic_cart_studio_windows")})
            return self._send_chosen(dict(x.split("=", 1) for x in qs.split("&") if "=" in x).get("token", ""))
        if path.startswith(("/api/overrides", "/overrides/")): import overrides as ov; return ov.handle_get(self, path, qs)   # N3 content customization (desktop principal; images like personal art)
        if path.startswith("/api/preview/"): import native_preview as npv; return npv.handle_get(self, path, qs)   # N3: TV Preview drawn by the native HOME renderer (desktop principal)
        if path.startswith("/api/play/"): import play as pl; return pl.handle_get(self, path, qs)   # M3: Play on PC, the game player (desktop principal)
        if path.startswith("/api/discovery/"): import discovery_api as dapi; return dapi.handle_get(self, path, qs)   # deep ROM discovery: reads only (desktop principal)
        if path == "/api/install-hakchi/status":   # the setup's stage and outcome, and the installation as it is now (a lost answer is checked here, never guessed)
            with SETUP_LOCK: j = dict(SETUP["job"]) if SETUP["job"] else None
            try: inst = hb.hakchi_install_status(CFG); now = {"state": inst["state"], "version": inst.get("version"), "root": inst.get("root")}
            except Exception as e: now = {"state": "unknown", "error": str(e)[:200]}
            return self._json(200, {"ok": True, "job": j, "install": now})
        if path == "/api/status":
            q = dict(p.split("=", 1) for p in qs.split("&") if "=" in p); wait = min(float(q.get("wait", "0") or 0), 30.0)
            from console_engine import storage_model as SM   # the loadout meter counts the earlier CCS HOME versions the console keeps (Workbench's setting)
            return self._json(200, {"ok": True, **status_payload(wait), "bundle": bundle_integrity.check(), "version": VERSION, "protocol": PROTOCOL, "dev_store": os.path.exists(hb.DB_PATH),
                                    "earlier_home_versions": SM.earlier_keep(SM.earlier_setting())})
        if path == "/api/bundle":   # the installation's integrity: every installed file present with its size; ?full=1 also checks every SHA-256
            q = dict(p.split("=", 1) for p in qs.split("&") if "=" in p)
            return self._json(200, {"ok": True, "bundle": bundle_integrity.check(full=q.get("full") == "1")})
        if path == "/api/import/status":
            q = dict(p.split("=", 1) for p in qs.split("&") if "=" in p); j = ps.job_status(q.get("job", ""))
            return self._json(200 if j else 404, {"ok": bool(j), "job": j, "error": None if j else T("studio.backend.import_no_longer_running_start_again")})
        if path == "/api/library/store":
            import discovery_add as DA   # a game used where a search found it is present while its file is there (Install on Console reads it again)
            st = ps.load_store(); return self._json(200, {"ok": True, "store": {k: {"version_id": k, "present": os.path.exists(v["path"]) or bool(DA.link_of(v) and os.path.isfile(v["link"]["path"])), "linked": bool(DA.link_of(v)), "format": v.get("format"), "file_size": v.get("file_size"), "source_name": v.get("source_name"), "added": v.get("added")} for k, v in st.items()}})
        if path == "/api/library/local":
            try: return self._json(200, {"ok": True, "library": ps.read_local_library(os.path.dirname(CFG["hakchi_exe"]))})
            except Exception as e: return self._json(500, {"ok": False, "error": T("studio.backend.could_not_read_games_set_up", error=e)})
        if path == "/api/personal":
            try: ps.recover_replacements()   # a header replacement that stopped part way is settled first (personal.py)
            except OSError: pass
            return self._json(200, {"ok": True, "entries": [ps.public(e) for e in ps.load_index()["entries"].values()]})
        if path == "/api/handoff/pending":
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.available_only_classic_cart_studio_windows")})
            with LOCK: handoff_prune(); items = sorted(HANDOFF.values(), key=lambda v: v.get("received", 0), reverse=True)
            return self._json(200, {"ok": True, "pending": [{k: v[k] for k in ("id", "name", "count", "schema", "received", "fingerprint", "taken_at") if k in v} for v in items]})
        if path in ("/api/package/preview",):   # .ccs packages staged on this computer: desktop application only
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.available_only_classic_cart_studio_windows")})
            import package_api as pk; return pk.handle_get(self, path, qs, data_path)
        if path == "/api/metrics/choice": import metrics_relay as mr; return mr.handle(self, "GET", path, None, data_path, VERSION)   # optional usage counts: desktop principal
        if path == "/api/desktop/state":
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.available_only_classic_cart_studio_windows")})
            with DSTATE_LOCK: st, j = desktop_state_read()
            if st == "unreadable": return self._json(503, {"ok": False, "unreadable": True, "error": T("studio.backend.app_s_saved_copy_your_collections")})
            if st == "absent": return self._json(200, {"ok": True, "absent": True, "state": None, "rev": 0})   # nothing was ever saved here: a first start
            return self._json(200, {"ok": True, "state": j, "rev": j["rev"]})
        if path == "/api/home/state":   # console HOME model extras (folders, favorites, history, sorts, theme, shortcuts): desktop application only
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.available_only_classic_cart_studio_windows")})
            return self._json(200, {"ok": True, "home": home_state_load()})
        if path == "/api/home/native-package":   # a build's progress and result, or (no job) the current staged package
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.available_only_classic_cart_studio_windows")})
            q = urllib.parse.parse_qs(self.path.split("?", 1)[1] if "?" in self.path else ""); jid = re.sub(r"[^0-9a-f]", "", (q.get("job") or [""])[0])[:12]
            if jid:
                st = native_package_status(jid); return self._json(200 if st else 404, {"ok": bool(st), **(st or {"error": T("studio.backend.preparation_no_longer_running_start_again")})})
            from native_home import package as nhp
            m = nhp.inspect()
            return self._json(200, {"ok": True, "package": m and {k: m.get(k) for k in ("mode", "installable", "not_installable_reason", "configuration", "sizes", "warnings", "blockers")}, "root": nhp.package_root()})
        if path == "/api/home/console":   # the MOCK console store (a simulation of the HOME sync rules; no device)
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.available_only_classic_cart_studio_windows")})
            import home_sync as hs; return self._json(200, {"ok": True, "simulation": True, "console": hs.MockConsoleStore(data_path("mock-console.json")).load()})
        if path.startswith("/api/console/"):   # console engine (simulation tier): desktop application only; the website never sees these
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.available_only_classic_cart_studio_windows")})
            if path == "/api/console/capabilities":
                r = cr.call("capabilities", {}, timeout=60); return self._json(200 if r.get("event") == "result" else 500, {"ok": r.get("event") == "result", **({"capabilities": r.get("result")} if r.get("event") == "result" else {"error": r.get("text")})})
            if path == "/api/console/home/status": return self._json(200, console_home_status())
            if path == "/api/console/home/tasks":   # Task Details: the confirmed operations and verifications this app ran, newest first
                import console_tasks as ctk; return self._json(200, {"ok": True, "tasks": ctk.listing()})
            if path == "/api/console/home/task":
                import console_tasks as ctk
                q = urllib.parse.parse_qs(self.path.split("?", 1)[1] if "?" in self.path else "")
                try: t = ctk.get(str((q.get("id") or [""])[0]))
                except (OSError, ValueError): return self._json(404, {"ok": False, "error": T("studio.backend.task_not_known")})
                return self._json(200, {"ok": True, "task": t, "text": ctk.text(t)})
            if path == "/api/console/connection":   # the console's USB connection on this computer (reads only; console_connection.py)
                import console_connection as cc, backup_task as bt
                if bt.worker_alive(): return self._json(200, {"ok": False, "busy": True, "error": T("studio.console_home.console_backup_running_wait")})   # the backup owns it
                return self._json(200, cc.check(data_path("connection-repair.json")))
            if path == "/api/console/run":
                q = urllib.parse.parse_qs(self.path.split("?", 1)[1] if "?" in self.path else ""); rid = (q.get("id") or [""])[0]
                try: cur = int((q.get("cursor") or ["0"])[0])
                except ValueError: cur = 0
                r = cr.poll(re.sub(r"[^A-Za-z0-9-]", "", rid)[:40], max(0, cur))
                return self._json(200 if r else 404, {"ok": bool(r), **(r or {"error": T("studio.backend.rehearsal_no_longer_running_start_again")})})
            return self._json(404, {"ok": False, "error": T("studio.backend.unknown_endpoint")})
        if path.startswith("/api/"): return self._json(404, {"ok": False, "error": T("studio.backend.unknown_endpoint")})
        if path == "/": path = "/nes-catalog.html"
        rel = os.path.normpath(path.lstrip("/")).replace("\\", "/")
        if rel.startswith("..") or rel.startswith("/") or rel.startswith("rollback") or rel.startswith("exports") or rel.startswith("hakchi-staging") or rel.startswith("personal/files") or rel.startswith("personal/library") or rel.endswith(".json") and rel.startswith("personal/"): return self._json(403, {"ok": False, "error": "forbidden"})
        fp = os.path.join(DATA_ROOT if rel.startswith("personal/art/") else ROOT, rel)
        if not os.path.isfile(fp) and rel.startswith("art/"): fp = os.path.join(ROOT, art_alias(rel))   # the installed site keeps one copy of byte-identical covers
        if not os.path.isfile(fp): self.send_response(404); self.send_header("Content-Length", "0"); self.end_headers(); return   # keep-alive: an empty, complete response
        if rel == "nes-catalog.html":
            html = open(fp, encoding="utf-8").read().replace('<meta name="ccs-backend-token" content="">', f'<meta name="ccs-backend-token" content="{TOKEN}">', 1).encode("utf-8")
            self.send_response(200); self.send_header("Content-Type", "text/html; charset=utf-8"); self.send_header("Content-Length", str(len(html))); self.send_header("Cache-Control", "no-store"); self.end_headers(); self.wfile.write(html); return
        ctype = mimetypes.guess_type(fp)[0] or "application/octet-stream"
        with open(fp, "rb") as f: data = f.read()
        rng = re.match(r"^bytes=(\d*)-(\d*)$", self.headers.get("Range") or "") if ctype.startswith("audio/") else None   # HOME Music: a media element seeks and loops by range
        if rng and (rng.group(1) or rng.group(2)):
            n = len(data); a = int(rng.group(1)) if rng.group(1) else max(0, n - int(rng.group(2))); b = min(n - 1, int(rng.group(2))) if rng.group(1) and rng.group(2) else n - 1
            if a >= n or a > b: self.send_response(416); self.send_header("Content-Range", f"bytes */{n}"); self.send_header("Content-Length", "0"); self.end_headers(); return
            self.send_response(206); self.send_header("Content-Type", ctype); self.send_header("Content-Range", f"bytes {a}-{b}/{n}"); self.send_header("Accept-Ranges", "bytes"); self.send_header("Content-Length", str(b - a + 1)); self.send_header("Cache-Control", "max-age=3600"); self.end_headers(); self.wfile.write(data[a:b + 1]); return
        self.send_response(200); self.send_header("Content-Type", ctype); self.send_header("Content-Length", str(len(data))); self.send_header("Cache-Control", "max-age=3600")
        if ctype.startswith("audio/"): self.send_header("Accept-Ranges", "bytes")
        self.end_headers(); self.wfile.write(data)
    def _handoff_offer(self):
            o = self._origin()
            if o not in ALLOWED or o in (f"http://127.0.0.1:{PORT}", f"http://localhost:{PORT}"): return self._json(403, {"ok": False, "error": T("studio.backend.website_not_allowed_connect_classic_cart")})   # the website's origin (or a listed dev origin), never this backend's own page
            n = int(self.headers.get("Content-Length", "0") or 0)
            if n > HANDOFF_MAX_BYTES: return self._json(413, {"ok": False, "error": T("studio.backend.collection_too_large_hand_over_directly")})
            now = time.time(); _handoff_times[:] = [t for t in _handoff_times if now - t < 60]
            if len(_handoff_times) >= HANDOFF_RATE: return self._json(429, {"ok": False, "error": T("studio.backend.too_many_requests_last_minute_wait")})
            _handoff_times.append(now)
            self._body_read = True
            try: body = json.loads(self._recv(n).decode("utf-8") or "{}")
            except Exception: return self._json(408 if getattr(self, "_stalled", False) else 400, {"ok": False, "error": T("studio.backend.collection_could_not_read_reload_page")})
            item, err = handoff_validate(body if isinstance(body, dict) else {})
            if not item: return self._json(400, {"ok": False, "error": err})
            with LOCK:
                handoff_prune(); prev = HANDOFF.get(item["id"])
                if prev and prev.get("fingerprint") == item["fingerprint"]: return self._json(200, {"ok": True, "id": item["id"], "duplicate": True, "pending": len(HANDOFF)})
                dup = next((v for v in HANDOFF.values() if v.get("fingerprint") == item["fingerprint"] and not v.get("taken_at")), None)
                if dup: return self._json(200, {"ok": True, "id": dup["id"], "duplicate": True, "pending": len(HANDOFF)})
                item["received"] = now; item["origin"] = o; HANDOFF[item["id"]] = item; handoff_save()
            try: sys.stderr.write(f"handoff offer {item['id']} {item['count']} games from {o}\n")
            except Exception: pass
            return self._json(200, {"ok": True, "id": item["id"], "duplicate": False, "pending": len(HANDOFF)})
    def do_POST(self):
        path = self.path.split("?", 1)[0]
        if not path.startswith("/api/"): return self._json(404, {"ok": False, "error": T("studio.backend.unknown_endpoint")})
        if not self._host_ok(): return self._json(403, {"ok": False, "error": T("studio.backend.forbidden_host")})
        if not self._protocol_ok(): return self._json(426, {"ok": False, "error": T("studio.backend.classic_cart_studio_windows_computer_older"), "protocol": PROTOCOL, "version": VERSION})
        if path == "/api/handoff/offer": return self._handoff_offer()
        if path == "/api/handoff/package":   # a .ccs the person chose on the website, handed to this app on this computer (never readable back by a website)
            o = self._origin()
            if o not in ALLOWED or o in (f"http://127.0.0.1:{PORT}", f"http://localhost:{PORT}"): return self._json(403, {"ok": False, "error": T("studio.backend.website_not_allowed_connect_classic_cart")})
            now = time.time(); _handoff_times[:] = [t for t in _handoff_times if now - t < 60]
            if len(_handoff_times) >= HANDOFF_RATE: return self._json(429, {"ok": False, "error": T("studio.backend.too_many_requests_last_minute_wait")})
            _handoff_times.append(now)
            import package_api as pk; return pk.handle_website_package(self, data_path)
        if not self._authed():
            return self._json(401 if self._cross_site() and self._origin() in ALLOWED else 403, {"ok": False, "error": T("studio.backend.only_classic_cart_studio_windows_can") if self._cross_site() else T("studio.backend.request_not_authorized_reload_page_try"), "pair_required": self._cross_site()})
        if path.startswith(("/api/package/", "/api/studio/")):   # .ccs packages and Full Studio Backups: desktop application only; before _body(): uploads stream to disk
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.available_only_classic_cart_studio_windows")})
            import package_api as pk; return pk.handle_post(self, path, data_path, VERSION, CFG)
        if path.startswith("/api/overrides/"): import overrides as ov; return ov.handle_post(self, path, CFG)   # N3: before _body(): image uploads stream to disk
        if path.startswith("/api/files/"):   # the app's own Open, Save and folder dialog: desktop principal only (local_files.py)
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.choosing_files_folders_works_only_classic")})
            return self._files_post(path)
        try: body = self._body()
        except Exception as e: return self._json(408 if getattr(self, "_stalled", False) else 400, {"ok": False, "error": T("studio.backend.request_could_not_read", error=e)})
        if path.startswith("/api/preview/"): import native_preview as npv; return npv.handle_post(self, path, body)   # N3: TV Preview (desktop principal)
        if path.startswith(("/api/play/", "/api/saves/library/")): import play as pl; return pl.handle_post(self, path, body)   # M3: Play on PC; the saved games for Sync Saves (desktop principal)
        if path.startswith("/api/discovery/"): import discovery_api as dapi; return dapi.handle_post(self, path, body)   # deep ROM discovery: a search reads only; the final Add keeps the chosen games (desktop principal)
        if path.startswith("/api/metrics/"): import metrics_relay as mr; return mr.handle(self, "POST", path, body, data_path, VERSION)   # optional usage counts: desktop principal
        if path.startswith("/api/update/"):   # the update check and the in-place update (app_update.py): desktop principal only
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.available_only_classic_cart_studio_windows")})
            import app_update as au; return au.handle(self, path, body, data_path, VERSION)
        if path in ("/api/handoff/take", "/api/handoff/discard", "/api/desktop/state", "/api/shutdown") or path.startswith("/api/console/") or path.startswith("/api/home/"):
            b = self._bearer()
            if not (b and b.get("desktop")): return self._json(403, {"ok": False, "error": T("studio.backend.available_only_classic_cart_studio_windows")})
            if path == "/api/shutdown":
                self._json(200, {"ok": True, "stopping": True}); cr.shutdown(); srv = SERVER_REF.get("srv")
                if srv: threading.Thread(target=srv.shutdown, daemon=True).start()
                return
            if path.startswith("/api/console/"):
                # Console engine. Every call goes to an isolated worker process over the line protocol; the worker addresses plans by hash.
                # The older plan's routes below open only its fake transport (the older game sync through hakchi is not part of Classic Cart
                # Studio and has no route); only /api/console/home/* reaches a console.
                if path == "/api/console/home/task-export":   # Save Task Details: to the file chosen in the app's own Save dialog
                    import console_tasks as ctk
                    out = self._chosen(body)
                    if not out: return self._json(200, {"ok": False, "canceled": True})
                    if not out.lower().endswith(".json"): out += ".json"
                    try: return self._json(200, {"ok": True, **ctk.export(str(body.get("id") or ""), out)})
                    except (OSError, ValueError) as e: return self._json(400, {"ok": False, "error": T("studio.backend.task_details_were_not_saved", error=e)})
                if path == "/api/console/home/backup-folder":   # Back Up Console's Choose Folder: the folder chosen in the app's own dialog
                    import backup_task as bt
                    out = self._chosen(body)
                    if not out: return self._json(200, {"ok": False, "canceled": True})   # canceled: the current choice stays
                    return self._json(200, bt.choose("archive" if body.get("which") == "archive" else "primary", out))   # saved in the backup settings
                if path == "/api/console/connection/repair":
                    import backup_task as bt
                    if bt.worker_alive(): return self._json(200, {"ok": False, "error": T("studio.console_home.console_backup_running_wait")})   # the backup owns the console's USB connection
                if path.startswith("/api/console/home/"): return console_home_post(self, path[len("/api/console/home/"):], body)
                if path == "/api/console/connection/repair":   # the repair the person chose, with Windows' permission, then checked again
                    import console_connection as cc, console_tasks as ctk
                    rr = cc.repair(data_path("connection-repair.json"), body.get("instance"), str(body.get("repair") or ""))
                    res = rr.get("result") if isinstance(rr.get("result"), dict) else {}
                    if rr.get("ok"): ctk.note_connection({"repair": res.get("repair"), "verified": res.get("verified") is True, "restart_required": res.get("restart_required") is True, "denied": res.get("permission_refused") is True,
                                                          "outcome": "verified" if res.get("verified") else "restart required" if res.get("restart_required") else "permission refused" if res.get("permission_refused") else "changed" if res.get("changed") else ((res.get("after") or {}).get("state") or "not verified")})
                    return self._json(200, rr)
                op = path[len("/api/console/"):]; prof = re.sub(r"[^a-z0-9-]", "", str(body.get("profile") or ""))[:40]
                if op == "identify": r = cr.call("identify", {"profile": prof or "no-device"}); return self._json(200 if r.get("event") == "result" else 400, {"ok": r.get("event") == "result", "device": r.get("result"), "error": r.get("text")})
                if op == "plan":
                    man = body.get("manifest")
                    if not isinstance(man, dict): return self._json(400, {"ok": False, "error": T("studio.backend.no_collection_sent_reload_page_try")})
                    r = cr.call("plan", {"manifest": man, "profile": prof or None, "keep_foreign": bool(body.get("keep_foreign", True)), "approve_alternates": bool(CFG.get("approve_alternates", False))}, timeout=180)
                    if r.get("event") != "result": return self._json(400, {"ok": False, "error": r.get("text")})
                    pf = cr.call("preflight", {"plan_hash": r["result"]["plan"]["hash"]})
                    return self._json(200, {"ok": True, "plan": r["result"]["plan"], "preflight": pf.get("result") if pf.get("event") == "result" else {"ok": False, "blocks": [{"code": "preflight-failed", "text": pf.get("text")}], "warnings": []}})
                h = re.sub(r"[^0-9a-f]", "", str(body.get("plan_hash") or ""))[:64]
                if op == "simulate":
                    if len(h) != 64 or not prof: return self._json(400, {"ok": False, "error": T("studio.backend.choose_simulated_console_review_plan_again")})
                    rid = cr.start("simulate", {"plan_hash": h, "profile": prof}); return self._json(200, {"ok": True, "run": rid, "simulated": True})
                if op == "verify":
                    r = cr.call("verify", {"plan_hash": h, "profile": prof or "no-device"}); return self._json(200 if r.get("event") == "result" else 400, {"ok": r.get("event") == "result", "verify": r.get("result"), "error": r.get("text")})
                if op == "cancel": return self._json(200, {"ok": True, **cr.cancel(re.sub(r"[^A-Za-z0-9-]", "", str(body.get("run") or ""))[:40])})
                if op == "recover": r = cr.call("recover", {"stage": re.sub(r"[^a-z-]", "", str(body.get("stage") or ""))[:20]}); return self._json(200, {"ok": True, **(r.get("result") or {})})
                return self._json(404, {"ok": False, "error": T("studio.backend.unknown_console_operation")})
            if path == "/api/home/native-package":   # prepare the native HOME package for the console (staged on this PC; never sent anywhere)
                man = body.get("manifest") if isinstance(body, dict) else None; home = body.get("home") if isinstance(body, dict) else None
                if not isinstance(man, dict) or not isinstance(home, dict): return self._json(400, {"ok": False, "error": T("studio.backend.collection_home_settings_were_not_sent")})
                if len(json.dumps(body)) > 16_000_000: return self._json(413, {"ok": False, "error": T("studio.backend.collection_home_settings_too_large_prepare")})
                r = native_package_start(man, home); return self._json(200 if r["ok"] else 409, r)
            if path == "/api/home/folder-art":   # custom folder artwork: native picker (or a path in rehearsal configurations), validation, derivatives; or removal
                import folder_art as fa
                fid = str(body.get("folder") or ""); op = str(body.get("op") or "pick")
                try:
                    if op == "clear": return self._json(200, {"ok": True, "art": fa.clear(fid)})
                    if op == "describe": return self._json(200, {"ok": True, "art": fa.describe(fid)})
                    if op in ("pick", "set"):   # the picture the person chose in the app's own dialog
                        chosen = self._chosen(body)
                        if not chosen: return self._json(200, {"ok": False, "canceled": True})
                        return self._json(200, {"ok": True, "art": fa.set_art(fid, chosen)})
                    return self._json(400, {"ok": False, "error": T("studio.backend.unknown_artwork_operation")})
                except ValueError as e: return self._json(400, {"ok": False, "error": str(e)})
                except Exception as e: return self._json(500, {"ok": False, "error": T("studio.backend.image_could_not_used", error=e)})
            if path == "/api/home/state":   # desktop application only (checked above with the other desktop routes)
                st = body.get("home") if isinstance(body, dict) else None
                if not isinstance(st, dict): return self._json(400, {"ok": False, "error": T("studio.backend.home_settings_could_not_read_reload")})
                if len(json.dumps(st)) > 8_000_000: return self._json(413, {"ok": False, "error": T("studio.backend.home_settings_too_large_save_8")})
                try: saved = home_state_save(st)
                except Exception as e: return self._json(500, {"ok": False, "error": T("studio.backend.could_not_save_home_settings_computer", error=e)})
                return self._json(200, {"ok": True, "saved_at": saved.get("saved_at")})
            if path == "/api/home/sync":   # one sync round against the MOCK console store (a simulation of the HOME sync rules); never a device
                import home_sync as hs
                man = body.get("manifest") if isinstance(body, dict) else None; st = body.get("state") if isinstance(body, dict) else None
                if not isinstance(man, dict) or not isinstance(st, dict): return self._json(400, {"ok": False, "error": T("studio.backend.collection_home_settings_were_not_sent")})
                if len(json.dumps(body)) > 16_000_000: return self._json(413, {"ok": False, "error": T("studio.backend.collection_home_settings_too_large_sync")})
                try: res = hs.sync(hs.MockConsoleStore(data_path("mock-console.json")), man, st)
                except Exception as e: return self._json(500, {"ok": False, "error": T("studio.backend.could_not_sync_simulated_console", error=e)})
                if res.get("ok"):
                    try: cur = home_state_load(); cur["favorites"] = res["state"]["favorites"]; cur["history"] = res["state"]["history"]; home_state_save(cur)
                    except Exception: pass
                return self._json(200 if res.get("ok") else 422, res)
            if path == "/api/desktop/state":   # body was parsed above (bounded by _body)
                st = body.get("state") if isinstance(body, dict) else None
                if isinstance(st, dict) and len(json.dumps(st)) > 4_000_000: return self._json(413, {"ok": False, "error": T("studio.backend.app_settings_too_large_save_4")})
                br = body.get("base_rev")
                if not isinstance(st, dict) or not _dstate_valid(dict(st, rev=0)) or not isinstance(br, int) or isinstance(br, bool) or br < 0:
                    return self._json(400, {"ok": False, "error": T("studio.backend.app_settings_could_not_read_reload")})
                try: saved = desktop_state_save(st, br)
                except DesktopStateStale as e: return self._json(409, {"ok": False, "stale": True, "rev": e.rev, "error": T("studio.backend.newer_copy_app_settings_saved_meanwhile")})
                except DesktopStateUnreadable: return self._json(503, {"ok": False, "unreadable": True, "error": T("studio.backend.app_s_saved_copy_your_collections_2")})
                except Exception as e: return self._json(500, {"ok": False, "error": T("studio.backend.could_not_save_app_settings_computer", error=e)})
                return self._json(200, {"ok": True, "saved_at": saved.get("saved_at"), "rev": saved["rev"]})
            oid = str(body.get("id") or "")
            with LOCK: item = HANDOFF.get(oid)
            if not item: return self._json(404, {"ok": False, "error": T("studio.backend.collection_handoff_not_found_may_have")})
            if path == "/api/handoff/discard":
                with LOCK: HANDOFF.pop(oid, None); handoff_save()
                return self._json(200, {"ok": True})
            with LOCK: item["taken_at"] = item.get("taken_at") or time.strftime("%Y-%m-%dT%H:%M:%S"); handoff_save()
            return self._json(200, {"ok": True, "offer": {k: item[k] for k in ("id", "name", "count", "schema", "received", "fingerprint", "taken_at", "collection")}})
        if path.startswith("/api/import/") or path == "/api/library/locate":
            try:
                if path == "/api/import/pick":   # the files, or the one folder, the person chose in the app's own dialog
                    mode = str(body.get("mode") or "files")
                    items = self._chosen_list(body)
                    if mode == "folder": items = items[:1]
                    if not items: return self._json(200, {"ok": False, "canceled": True})
                    return self._json(200, {"ok": True, "job": ps.start_import(items), "items": len(items)})
                if path == "/api/import/start":
                    if not CFG.get("rehearsal_tree"): return self._json(403, {"ok": False, "error": "path import without a dialog is available only in rehearsal configurations"})
                    items = [str(x) for x in (body.get("paths") or []) if isinstance(x, str)]
                    return self._json(200, {"ok": True, "job": ps.start_import(items), "items": len(items)})
                if path == "/api/import/cancel": return self._json(200, {"ok": ps.cancel_job(str(body.get("job") or ""))})
                if path == "/api/library/locate":
                    vid = re.sub(r"[^0-9a-f]", "", str(body.get("version_id") or ""))[:16]
                    if not ps.version_known(vid): return self._json(409, {"ok": False, "error": T("studio.backend.game_version_not_game_library")})
                    f = self._chosen(body)
                    if not f: return self._json(200, {"ok": False, "canceled": True})
                    import discovery_add as DA; r = DA.relocate("library", vid, f)   # a linked game: the link follows the same file, else a copy is kept
                    return self._json(200, {"ok": True, **(r if r is not None else ps.locate_version(vid, f))})
            except ValueError as e: return self._json(409, {"ok": False, "error": str(e)})
            except Exception as e: return self._json(500, {"ok": False, "error": T("studio.backend.could_not_complete_action_try_again", error=e)})
            return self._json(404, {"ok": False, "error": T("studio.backend.unknown_endpoint")})
        if path == "/api/install-driver":   # Hakchi2 CE's own driver installer is never run: the console's connection is set up and repaired in Install on Console (Connect Console)
            return self._json(410, {"ok": False, "changed": False, "error": T("studio.backend.classic_cart_studio_sets_up_console")})
        if path in ("/api/install-hakchi", "/api/install-driver"):
            # explicit click in the catalog; same live guards as staging (never while hakchi runs or the console is attached)
            if path == "/api/install-hakchi":
                with SETUP_LOCK: j = SETUP["job"]
                if j and j["state"] == "running": return self._json(409, {"ok": False, "running": True, "job": dict(j), "error": T("studio.backend.hakchi2_ce_already_being_set_up")})
            if not CFG.get("rehearsal_tree"):
                if hb.hakchi_running(): return self._json(409, {"ok": False, "changed": False, "error": T("studio.backend.hakchi2_ce_open_close_then_try")})
                if hb.console_connected(): return self._json(409, {"ok": False, "changed": False, "error": T("studio.backend.console_connected_over_usb_disconnect_then")})
            if path == "/api/install-hakchi" and not body.get("dry_run"):
                job = start_setup()
                if job is None:
                    with SETUP_LOCK: j = dict(SETUP["job"])
                    return self._json(409, {"ok": False, "running": True, "job": j, "error": T("studio.backend.hakchi2_ce_already_being_set_up")})
                return self._json(202, {"ok": True, "started": True, "job": job})
            try:
                fn = hb.install_hakchi if path == "/api/install-hakchi" else hb.install_driver
                res = fn(CFG, dry_run=bool(body.get("dry_run"))); diag_refresh(force=True); res["env"] = status_payload(wait=20)
                return self._json(200 if res.get("ok") else 409, {"ok": bool(res.get("ok")), "error": None if res.get("ok") else res.get("message"), "result": res})
            except Exception as e: return self._json(500, {"ok": False, "error": T("studio.backend.could_not_complete_action_try_again", error=e)})
        if path.startswith("/api/personal/") or path == "/api/library/adopt":
            try:
                root = os.path.dirname(CFG["hakchi_exe"]); eid = str(body.get("id") or "")
                if path == "/api/personal/pick":   # the game file the person chose in the app's own dialog
                    f = self._chosen(body)
                    if not f: return self._json(200, {"ok": False, "canceled": True})
                    return self._json(200, {"ok": True, **ps.ingest(f)})
                if path == "/api/personal/included":   # the Included Games shipped in this app's site (included/index.json): each file checked against its record, then kept like a person's own game
                    # with the record's details (title, version, its text: description, author, year, license and source, year, author as
                    # publisher) merged under the personal store's merge policy: a field the person edited or deliberately cleared is never
                    # changed, and adding them again changes nothing the person wrote
                    idx = json.load(open(os.path.join(ROOT, "included", "index.json"), encoding="utf-8")); out = []
                    if idx.get("schema") not in ("ccs-included/1", "ccs-included/2"): return self._json(500, {"ok": False, "error": T("studio.backend.installation_s_included_games_list_not")})
                    want = body.get("keys"); want = {str(k) for k in want} if isinstance(want, list) else None   # some of them (Play / Add to Collection), or all
                    for g in idx.get("games") or []:
                        if want is not None and g.get("key") not in want: continue
                        if g.get("hosted") is False or (g.get("grant") or {}).get("windows_installer") is False: continue   # only builds whose grant covers this app
                        fn = os.path.basename(str(g.get("file_name") or "")); fp = os.path.join(ROOT, "included", fn)
                        if not fn.lower().endswith(".nes") or not os.path.isfile(fp): return self._json(500, {"ok": False, "error": T("studio.backend.included_game_missing_from_installation", file_name=fn or '?')})
                        with open(fp, "rb") as f: h = hashlib.sha256(f.read()).hexdigest()
                        if h != g.get("file_sha256") or os.path.getsize(fp) != g.get("size"): return self._json(500, {"ok": False, "error": T("studio.backend.included_game_does_not_match_record", file_name=fn)})
                        r = ps.ingest(fp, origin="included")
                        if r.get("entry"):
                            meta = {"title": g.get("title"), "version_label": g.get("version"), "description": g.get("text"), "year": g.get("year"), "publisher": g.get("creator")}
                            m = ps.merge_metadata(r["entry"]["id"], meta); r = dict(r, entry=m["entry"], details_added=m["changed"])
                        out.append(r)
                    return self._json(200, {"ok": True, "games": out})
                if path == "/api/personal/ingest-path":
                    if not CFG.get("rehearsal_tree"): return self._json(403, {"ok": False, "error": "path ingestion is available only in rehearsal configurations"})
                    return self._json(200, {"ok": True, **ps.ingest(str(body.get("path") or ""), origin=str(body.get("origin") or "file"), local_code=str(body.get("local_code") or ""), local_name=str(body.get("local_name") or ""))})
                if path == "/api/personal/relink":
                    f = self._chosen(body)
                    if not f: return self._json(200, {"ok": False, "canceled": True})
                    want = str(body.get("content_sha256") or "")   # a game a collection names by its content, with no record here yet
                    if want and eid not in (ps.load_index().get("entries") or {}): return self._json(200, {"ok": True, **ps.locate_exact(eid, f, want)})
                    import discovery_add as DA; r = DA.relocate("personal", eid, f)   # a linked game: the link follows the same file, else a copy is kept
                    return self._json(200, {"ok": True, **(r if r is not None else ps.relink(eid, f))})
                if path == "/api/personal/replace-review":   # Replace with Rebuilt File: the chosen file read now and compared (nothing changed yet)
                    f = self._chosen(body)
                    if not f: return self._json(200, {"ok": False, "canceled": True})
                    return self._json(200, {"ok": True, **ps.replace_review(eid, f)})
                if path == "/api/personal/replace-apply": return self._json(200, {"ok": True, **ps.replace_apply(str(body.get("token") or ""))})   # the confirmed review, once
                if path == "/api/personal/replace-cancel": return self._json(200, {"ok": True, **ps.replace_cancel(str(body.get("token") or ""))})
                if path == "/api/personal/replace-finish":   # the collections moved: the replaced entry and its copy go (never while the app's saved collections still name it)
                    with DSTATE_LOCK:   # (no durable write lands between the check and the removal)
                        if desktop_state_uses(eid): return self._json(409, {"ok": False, "error": T("studio.backend.your_saved_collections_still_use_earlier")})
                        return self._json(200, {"ok": True, **ps.finish_replacement(eid)})
                if path == "/api/personal/update": return self._json(200, {"ok": True, **ps.update_user(eid, body.get("user") or {})})
                if path == "/api/personal/merge":   # a collection's kept details (and artwork) for a game whose ROM file is now here (merge policy in personal.py)
                    art = None; a = str(body.get("art") or "")
                    m = re.match(r"^data:image/(jpeg|png);base64,([A-Za-z0-9+/=]+)$", a)
                    if m and len(m.group(2)) <= 1_400_000:
                        import base64; art = base64.b64decode(m.group(2))
                    edits = None   # a Studio backup's own edits kept with the collection (checked strictly, never over an edit or a real value here)
                    if body.get("edited") is not None:
                        try: edits = ps.portable_edits(dict(body.get("user") if isinstance(body.get("user"), dict) else {}, edited=body.get("edited")))
                        except ValueError: edits = None
                    return self._json(200, {"ok": True, **ps.merge_metadata(eid, body.get("meta") if isinstance(body.get("meta"), dict) else {}, art=art, edits=edits)})
                if path == "/api/personal/art":
                    f = self._chosen(body)
                    if not f: return self._json(200, {"ok": False, "canceled": True})
                    return self._json(200, {"ok": True, **ps.set_art(eid, f)})
                if path == "/api/personal/remove": return self._json(200, {"ok": True, **ps.remove(eid, bool(body.get("delete_copy")))})
                if path == "/api/library/adopt": lib = ps.read_local_library(root); return self._json(200, {"ok": True, "adopted": ps.adopt_unmatched(root, lib), "library": lib})
                if path == "/api/personal/rehearsal-mutate-config":   # test hook (rehearsal configurations only): simulate an external change to the DISPOSABLE tree's selection
                    if not CFG.get("rehearsal_tree"): return self._json(403, {"ok": False, "error": "rehearsal configurations only"})
                    cp = os.path.join(root, "config", "config.json"); c = json.load(open(cp, encoding="utf-8")); n = int(body.get("drop") or 1)
                    c["gamesCollectionSettings"]["NES"]["SelectedGames"] = c["gamesCollectionSettings"]["NES"]["SelectedGames"][:-n]; json.dump(c, open(cp, "w", encoding="utf-8"), indent=2)
                    return self._json(200, {"ok": True, "dropped": n})
                return self._json(404, {"ok": False, "error": T("studio.backend.unknown_endpoint")})
            except ValueError as e: return self._json(409, {"ok": False, "error": str(e)})
            except Exception as e: return self._json(500, {"ok": False, "error": T("studio.backend.could_not_complete_action_try_again", error=e)})
        man = body.get("manifest")
        if not isinstance(man, dict): return self._json(400, {"ok": False, "error": T("studio.backend.no_collection_sent_reload_page_try")})
        # divergence check: the collection's import baseline (the console-management sets when it was loaded) vs the sets now
        conflict = None
        base = man.get("baseline") if isinstance(man.get("baseline"), dict) else None
        if base:
            try:
                cur = hi.effective_collection(os.path.dirname(CFG["hakchi_exe"]))
                d_o = sorted(set(cur["originals_enabled"]) ^ set(base.get("originals_enabled") or [])); d_c = sorted(set(cur["customs_enabled"]) ^ set(base.get("customs_enabled") or []))
                if d_o or d_c: conflict = {"changed_factory": d_o, "changed_custom": d_c, "names": {c: cur["names"].get(c, c) for c in d_o + d_c}, "baseline_captured": base.get("captured")}
            except Exception as e: conflict = {"error": T("studio.backend.could_not_compare_games_set_up", error=e)}
        if path == "/api/preview":
            # one check at a time (a second request waits for the first: two checks never run side by side), and it never waits for this
            # computer's slower checks (Hakchi2 CE open, the console's USB connection, its driver): their last answer comes back as it is,
            # marked "checking" while a new one runs, and the page follows /api/status for it; preparing checks them again itself
            if not PREVIEW_LOCK.acquire(timeout=PREVIEW_QUEUE_WAIT): return self._json(409, {"ok": False, "busy": True, "error": T("studio.backend.another_check_collection_still_running_wait")})
            try:
                mf = save_manifest(man); pv = hb.plan(man, approve_alternates=bool(CFG.get("approve_alternates", False)))
                pv_out = {k: pv[k] for k in ("can_apply", "problems", "warnings", "summary", "games")}
                # reuse count for the preview
                try:
                    pv_out["summary"]["reused"] = hb.already_prepared(pv, hb.HakchiTree(os.path.dirname(CFG["hakchi_exe"])))
                    pv_out["summary"]["to_prepare"] = pv_out["summary"]["to_prepare_total"] - pv_out["summary"]["reused"]
                except Exception: pass
                env = status_payload(wait=PREVIEW_ENV_WAIT)
                answer = (200, {"ok": True, "manifest_file": os.path.basename(mf), "preview": pv_out, "env": env, "conflict": conflict})
            except Exception as e:
                self.log_failure("the collection check (/api/preview)")   # the technical reason and its traceback go to the log
                answer = (500, {"ok": False, "error": T("studio.backend.check_failed_file") if isinstance(e, OSError) else T("studio.backend.check_failed_collection")})
            finally: PREVIEW_LOCK.release()
            try: return self._json(*answer)
            except (ConnectionError, TimeoutError): return None   # the page went away before the answer: the check itself was not a failure
        if path == "/api/apply":
            mf = body.get("manifest_file") or ""
            if not re.match(r"^[0-9]{8}-[0-9]{6}-selection(-\d+)?\.json$", mf): return self._json(400, {"ok": False, "error": T("studio.backend.check_collection_again_then_apply")})
            full = os.path.join(CFG["exports_dir"], mf); rel = os.path.relpath(full, hb.PROJECT); mf = full if rel.startswith("..") or FROZEN else rel
            saved = json.load(open(full, encoding="utf-8")) if os.path.exists(full) else None
            if not saved or (saved.get("games") if saved.get("games") is not None else saved.get("selections")) != (man.get("games") if man.get("games") is not None else man.get("selections")): return self._json(409, {"ok": False, "error": T("studio.backend.collection_changed_after_checked_check_again")})
            if conflict and not body.get("override_conflict"): return self._json(409, {"ok": False, "error": T("studio.backend.games_set_up_hakchi_computer_changed"), "conflict": conflict})
            res = hb.apply(man, mf, CFG, approve_alternates=bool(CFG.get("approve_alternates", False)), launch=False)   # never opens Hakchi2 CE: Classic Cart Studio installs on the console itself (Install on Console)
            if res.get("ok") and res.get("launched"):
                try: res["ui_verification"] = ui_verify(res)
                except Exception as e: res["ui_verification"] = T("studio.backend.unverified", reason=e)
            return self._json(200 if res.get("ok") else 409, {"ok": bool(res.get("ok")), "error": res.get("error"), "result": res})
        return self._json(404, {"ok": False, "error": T("studio.backend.unknown_endpoint")})

def ui_verify(res: dict) -> str:
    """Read Hakchi's game list through UI Automation (read-only) and compare the checked set with the applied selection."""
    import subprocess
    script = os.path.join(HERE, "Read-HakchiSelection.ps1")
    out = subprocess.run([hb.pwsh(), "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-ProcessId", str(res.get("hakchi_pid", 0)), "-WaitSeconds", "180"], capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=300, creationflags=hb.NO_WINDOW).stdout.strip()
    j = json.loads(out.splitlines()[-1]) if out else {}
    if not j.get("ok"): return T("studio.backend.unverified", reason=j["error"]) if "error" in j else T("studio.backend.unverified_no_window")
    ver = res["verification"]; want = set(ver["factory_enabled"]) | set(ver["custom_checked"]); n_want = len(want)
    listed = j.get("listed", []); got_names = j.get("checked", [])
    if j.get("rows"):
        # stable identifiers: window rows (name + group) -> codes through Hakchi's own desktop entries (hakchi_inspect), then set comparison
        import hakchi_inspect as hi
        m = hi.ui_rows_to_codes(j["rows"], res.get("tree_root") or os.path.dirname(CFG["hakchi_exe"])); got = set(m["checked_codes"])
        if m["ambiguous"] or m["unmapped"]: return T("studio.backend.unverified_ambiguous_unmapped_window_rows_checked", ambiguous_count=str(len(m['ambiguous'])), unmapped_count=str(len(m['unmapped'])), checked_count=str(len(got_names)), listed_count=str(len(listed)))
        if got == want: return T("studio.backend.matches_code_checked_listed_factory_additional", checked_count=str(len(got)), listed_count=str(len(listed)), factory_count=str(len(ver['factory_enabled'])), added_count=str(len(ver['custom_checked'])))
        return T("studio.backend.mismatch_code_missing_unexpected_checked_listed", missing=sorted(want - got), unexpected=sorted(got - want), checked_count=str(len(got)), listed_count=str(len(listed)))
    if len(got_names) == n_want: return T("studio.backend.matches_count_only_checked_listed_expected", checked_count=str(len(got_names)), listed_count=str(len(listed)), expected_count=str(n_want))
    return T("studio.backend.mismatch_expected_checked_window_shows_listed", expected_count=str(n_want), checked_count=str(len(got_names)), listed_count=str(len(listed)))

PORT = int(CFG.get("port", 8765))

# ---- diagnostics cache: the slow checks (process list, USB devices, driver store) run in ONE background thread, never on the request path.
#      /api/status answers at once with cheap facts + the last snapshot (with its age); a refresh is started when the snapshot is stale. ----
DIAG = {"snapshot": None, "at": 0.0, "running": False, "started": 0.0, "error": None, "timings": {}}
DIAG_TTL = 20.0
def diag_refresh(force: bool = False):
    now = time.time()
    with LOCK:
        if DIAG["running"] and now - DIAG["started"] < 120: return
        if not force and DIAG["snapshot"] and now - DIAG["at"] < DIAG_TTL: return
        DIAG["running"] = True; DIAG["started"] = now
    def run():
        try:
            full = hb.env_status(CFG); snap = {"hakchi_running": full["hakchi_running"], "console_connected": full["console_connected"], "driver": full["driver"]}
            with LOCK: DIAG["snapshot"] = snap; DIAG["at"] = time.time(); DIAG["timings"] = full.get("timings", {}); DIAG["error"] = None
        except Exception as e:
            with LOCK: DIAG["error"] = str(e)[:200]; DIAG["at"] = time.time()
        finally:
            with LOCK: DIAG["running"] = False
    threading.Thread(target=run, daemon=True).start()
def start_setup() -> dict | None:
    """Set Up Hakchi2 CE in the background (hakchi_bridge.install_hakchi): the job's stage while it runs, then its outcome with the
    environment as it is afterwards. None when a setup is already running (never two at once: they would share one staging folder)"""
    with SETUP_LOCK:
        j = SETUP["job"]
        if j and j["state"] == "running": return None
        j = {"id": secrets.token_hex(6), "state": "running", "stage": "checking", "done": 0, "total": 0, "started": time.time(), "ended": None, "result": None, "error": None, "changed": None}
        SETUP["job"] = j
    def stage(name, done=0, total=0):
        with SETUP_LOCK: j.update(stage=name, done=done, total=total)
    def run():
        try:
            res = hb.install_hakchi(CFG, progress=stage); stage("reading")
            diag_refresh(force=True); res["env"] = status_payload(wait=20)
            with SETUP_LOCK: j.update(state="done" if res.get("ok") else "failed", result=res, changed=bool(res.get("changed")), ended=time.time())
        except Exception as e:   # an unexpected stop: what is on this computer is read again by the page, never assumed unchanged
            with SETUP_LOCK: j.update(state="failed", error=T("studio.backend.could_not_complete_setup", error=str(e)[:200]), changed=None, ended=time.time())
    threading.Thread(target=run, name="hakchi-setup", daemon=True).start()
    with SETUP_LOCK: return dict(j)

def status_payload(wait: float = 0.0) -> dict:
    """Cheap status now; the diagnostics snapshot when one exists (or after waiting up to `wait` seconds for a fresh one)."""
    st = hb.env_status(CFG, quick=True); diag_refresh()
    if wait > 0:
        t0 = time.time()
        while time.time() - t0 < wait:
            with LOCK: fresh = DIAG["snapshot"] is not None and not DIAG["running"] and time.time() - DIAG["at"] < DIAG_TTL + 1
            if fresh: break
            time.sleep(0.2)
    with LOCK: snap = dict(DIAG["snapshot"] or {}); age = round(time.time() - DIAG["at"], 1) if DIAG["snapshot"] else None; running = DIAG["running"]; err = DIAG["error"]; tm = dict(DIAG["timings"])
    st.update({"hakchi_running": snap.get("hakchi_running"), "console_connected": snap.get("console_connected"), "driver": snap.get("driver"), "diag": {"state": "checking" if (running or not snap) else "ok", "age_s": age, "running": running, "error": err, "timings": tm}, "rehearsal": bool(CFG.get("rehearsal_tree"))})
    return st

class QuietServer(socketserver.ThreadingTCPServer):
    daemon_threads = True; block_on_close = False   # kept-alive connections must not hold the process open at shutdown
    request_queue_size = 64   # a page load opens many loopback connections at once (preflights, status, store, state, inbox); the default backlog of 5 made Chromium retry SYNs with a 30 s back-off
    """A client that drops its connection (tab closed, browser timeout) is not an error worth a traceback in the log."""
    def handle_error(self, request, client_address):
        import sys as _s
        e = _s.exc_info()[1]
        if isinstance(e, (ConnectionError, TimeoutError)): return
        super().handle_error(request, client_address)

def make_server(port: int):
    """Bind the loopback server (raises OSError when the port is taken) and freeze the origin allow list for this port."""
    global PORT, ALLOWED
    PORT = port; ALLOWED = allowed_origins(port)
    socketserver.TCPServer.allow_reuse_address = True
    srv = QuietServer(("127.0.0.1", port), H); SERVER_REF["srv"] = srv; handoff_load(); host_watchdog(); return srv

def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--port", type=int, default=PORT); ap.add_argument("--no-browser", action="store_true"); a = ap.parse_args()
    with make_server(a.port) as srv:
        url = f"http://127.0.0.1:{a.port}/nes-catalog.html"
        print(f"Classic Cart Studio backend {VERSION} (protocol {PROTOCOL}) listening on {url}  (loopback only; Ctrl+C to stop); trusted websites: {', '.join(sorted(ALLOWED))}")
        st = hb.env_status(CFG); print(f"hakchi: {st['hakchi_path']} -> {'OK' if st['hakchi_found'] else st['hakchi_check']}; install={st['install']['state']}; console driver={st['driver']['state']} ({st['driver'].get('inf')}); running={st['hakchi_running']}; console connected={st['console_connected']}")
        if not a.no_browser: threading.Timer(0.8, lambda: webbrowser.open(url)).start()
        try: srv.serve_forever()
        except KeyboardInterrupt: pass

if __name__ == "__main__":
    main()
