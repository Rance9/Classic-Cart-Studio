"""Classic Cart Studio's HOME on a console, the backend side (K3; docs/console-install-architecture.md sections 13 to 15). The one dispatcher behind
/api/console/home/*: the page names an operation and, where it applies, a plan by its hash, a reviewed removal by its hash, an attempt by its
id, a simulated profile, a rehearsal and, for a new plan, the add-ons the console should have afterwards (mod: true or false; nucleus:
"none", "direct" or "chooser"; start: "native" or "ccs-home"; auto: "menu", "last" or "wait"; hakchi_games: true or false, the collection's
games also added to Original Menu as ordinary Hakchi games; auto_shutdown: "default", "off" or "on", the console's own setting; what is not given is Studio's default: CCS Mod added, CCS Nucleus only when asked
for, Hakchi games when CCS Mod is not; without CCS Mod only the game files those Hakchi games need go to the console, never CCS HOME, and a
choice with neither CCS Mod nor Hakchi games is refused in plain words); nothing else reaches a worker. A check (the preflight against a simulated console, or check
against the checked console) reads that console's add-ons and CCS Nucleus's start and answers with what the reviewed plan adds or changes,
in plain words; a plan that would remove an add-on is refused there, with the console's add-ons and the nearest choice that keeps them.
inspect reports the console's add-ons and what opens at power-on in plain words. Rehearsals run against disposable stand-ins (the
simulation tier). The
physical operations run the same engine code (console_engine.ccs_install through console_engine.worker), each asking Gate G1 here first
(in code; both tiers open in this version), then again inside the worker, then in the transport worker:
  inspect   reads the console and makes it the checked console (its identity, for SESSION_TTL; a new check replaces it and voids every
            confirmation made for the console before). With "saves": true (a person's own request to look at the console) it also reads
            the cartridge saves of Classic Cart Studio's game player; nothing on the console is changed, and what is new is added to this
            computer's saved games by the page afterwards (saves-commit), never by the read
  check     the reviewed plan against the checked console (reads only)
  confirm   the backend makes a single-use confirmation (console_confirm.py) for exactly one operation, one subject (a plan, a reviewed
            removal or an attempt) and the checked console; it lasts 5 minutes and only its hash is kept. The answer says what it covers
  install / update / uninstall / recover   need a verified backup of the checked console first (backup_admission: the same validation as
            Console Backup & Restore, run by the shipped console worker; a single-use admission for exactly this console, operation and
            subject, checked again by the run's own worker before its first write), then use up that confirmation, then run on the checked
            console (bound by its identity, which the engine reads again inside the operation); a failure stops all writes and is never
            undone by itself (recovery is its own confirmed operation, G3); afterwards the console must be checked again before the next
            confirmation
  verify, uninstall-review, recover-review, export   reads only (export copies the console's saves into a new folder of the app's data)
  backup-status, backup-place, backup-start, backup-current, backup-state, backup-driver, backup-cancel, backup-confirm, backup-safety, backup-finish, backup-end,
  backup-setups (Set Up This Console's verified first backups on this PC), usb-look (the console's USB mode now, read only)
            the review's backup line (the backup prerequisite's own answer for the checked console and where new backups go). Its
            admission is kept here, never sent to the page: the Install or Update of exactly that plan on exactly that console uses it
            once (within HELD_TTL) instead of verifying the same backups again. A new check of the same console keeps it (the Install
            checks the console again first); another console, any change, any backup task or a used admission drops it. The run's own
            worker still verifies the backups again from scratch before its first write. Back Up Console (for exactly the checked console), Set Up This Console's first backup and its Prepare Console inside
            this flow: the CCS Console Workbench engine run headless and followed (backup_task.py); they never authorize a change. While
            such a task runs, every other console operation here waits
  consoles-list, consoles-rename, consoles-forget   Manage Consoles: the consoles this PC has identified (no console is read)
  saves-compare, saves-bytes, saves-commit, saves-review   Sync Saves on this computer (no console is read): the cartridge saves the
            checked console's latest read found compared with this computer's saved games (save_sync.compare), the bytes of a save that
            read kept, what the page added to this computer's saved games (commit: only this computer changes), and a reviewed set of
            saves to send (review: everything the send finds again first; its digest is what the person confirms)
  saves     Send Selected Saves: that reviewed set sent to the checked console, confirmed (its digest) and admitted (save-sync, its own
            backup admission, with this computer's copy of every save it replaces) like any other change; an install or update that also
            sends the reviewed saves names them ("saves": {"review", "digest"}) and is confirmed and admitted with them, and sends them
            only after the installation itself is verified. A package never carries saves (console_engine/save_send.py)
One physical operation at a time, decided under one lock from the state as it is then: an operation is admitted (its confirmation used up),
and at that moment a change counts as made (the checked console is marked changed and every confirmation is void) and a new check replaces
the old one (which is dropped, with its confirmations). The dispatcher stays busy until the run has ended, its worker has stopped and the
completion below has run; a completion acts only for the admission it belongs to, so a late one never touches a newer check. Nothing is ever
cleaned by a completion: no worker, no answer, a cancel or a worker that would not stop all leave the console to be checked again (a worker
that would not stop keeps the dispatcher busy until the app restarts). A test builds its own Dispatcher with an injected worker spawner (an
in-process worker over pipes, with an already simulated console) and its own gate and confirmations; the app's instance takes the defaults,
and nothing a request carries can change them. Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import hashlib, os, re, secrets, threading, time
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
import console_runs, backup_admission, backup_task, console_names, save_sync
import console_confirm as cc
from console_engine import gate as cg

SESSION_TTL = 600   # seconds: a console checked longer ago is checked again before anything is confirmed or run on it
HELD_TTL = 480   # seconds a review's admission is kept for its Install or Update (the admission itself lasts 10 minutes; the worker checks it)
ORIGINAL_UNAVAILABLE_TITLE = T("studio.console_home.returning_nintendo_s_original_software_unavailable")   # = CcsBackup Admission.OriginalUnavailableTitle/Text
ORIGINAL_UNAVAILABLE_TEXT = (T("studio.console_home.classic_cart_studio_can_back_up"))
WRITE = {"install": "home-execute", "update": "home-execute", "uninstall": "home-uninstall", "recover": "home-recover", "saves": "home-saves-send"}
READ = {"inspect": "home-inspect", "check": "home-check", "verify": "home-verify", "uninstall-review": "home-uninstall-review", "recover-review": "home-recover-review", "export": "home-export-console", "storage": "home-storage", "games": "home-games"}
TIER = {**{k: "inspect" for k in READ}, **{k: "install" for k in WRITE}}
CLOSED = {"inspect": T("studio.console_home.reading_real_console_turned_off_build"), "install": T("studio.console_home.changing_real_console_turned_off_build")}   # only when a tier is closed in code
BUSY = {"ok": False, "code": "busy", "error": T("studio.console_home.another_console_operation_still_running_wait")}
STUCK = {"ok": False, "code": "busy", "error": T("studio.console_home.last_console_operation_did_not_stop")}
BACKUP_BUSY = {"ok": False, "code": "busy", "error": T("studio.console_home.console_backup_running_wait")}
VERIFY_BUSY = {"ok": False, "code": "busy", "error": T("studio.console_home.backup_being_verified_wait")}
PC_GAME_OPEN = {"ok": False, "code": "pc-busy", "error": T("studio.console_home.close_game_check_again")}   # the saved games of this computer are in use (a game is open)
REVIEW_AGAIN = {"ok": False, "code": "review-saves", "error": T("studio.backup_admission.review_saves_again")}
BACKUP_OPS = {"backup-state": backup_task.status, "backup-cancel": backup_task.cancel, "backup-finish": backup_task.finish, "backup-end": backup_task.end,
              "backup-driver": None, "backup-confirm": None, "backup-safety": None}
SCENARIOS = ("first-install", "update", "repeat", "repair", "interrupted")
STORAGE_YIELD = 20   # seconds another operation waits for the review's storage read to end once asked to stop (it ends after its current short answer)
CHOICE = {"mod": bool, "nucleus": str, "start": str, "auto": str, "countdown": int, "at_start": bool, "hakchi_games": bool, "auto_shutdown": str, "model": str}   # a new plan's add-on choice (console_engine.ccs_install.addon_choice), its Hakchi games, the console's Auto-Shutdown and the console model it is for

def _hex(v, n: int) -> str: s = re.sub(r"[^0-9a-f]", "", str(v or ""))[:n]; return s if len(s) == n else ""

class Dispatcher:
    def __init__(self, runs=None, allowed=None, confirmations=None, clock=None, spawn=None, admit=None, tasks=None, plans=None, lineage=None):
        self.plans = plans   # where the worker keeps its plans (default: the app's console folder)
        own = runs is None and spawn is None   # the app's own dispatcher (a test passes its own worker)
        self.lineage = lineage or (Dispatcher.own_lineage if own else (lambda: {}))
        # tasks: where Task Details are kept (console_tasks); the app's own dispatcher keeps them, a test's only when it passes its own
        self.tasks = tasks if tasks is not None else (__import__("console_tasks") if own else None)
        # names: the friendly console names (console_names, in the Workbench's settings); a test's dispatcher keeps none unless it passes them
        # (with its own settings file), so no test ever writes this PC's own settings
        self.names = console_names if own else None
        self.runs = runs or console_runs; self.allowed = allowed or cg.allowed; self.conf = confirmations or cc.BACKEND
        self.admit = admit or backup_admission.admit   # (hwid, operation, subject) -> {"ok", "ticket", ...}: the backup prerequisite
        self.held: dict | None = None   # the review's admission (_backup_status) for one operation and plan on one console, until used or dropped
        self.verifying = 0; self.vlock = threading.Lock()   # backup verifications under way (a review's backup status, a change's own admission): no backup starts beside one
        self.clock = clock or time.time; self.spawn = spawn; self.lock = threading.Lock(); self.console: dict | None = None
        self.active: dict | None = None; self.last: str | None = None; self.epoch = 0   # the running operation; the last run; admissions so far
        # the latest read of a console's cartridge saves (its run, the console and the admission that made it): Sync Saves acts on that read
        # only; a newer read of the saves (even of the same console) or a check that finds another console ends it
        self.saves_run: dict | None = None

    # ---- the checked console (in memory only: its identity, when it was read, whether it has been written since, the admission it came from)
    def _session(self) -> dict | None:   # (the lock is held) an old check is dropped, with its confirmations
        s = self.console
        if s and self.clock() - s["at"] > SESSION_TTL: self.conf.invalidate(device=s["device"]); self.console = s = None
        return s
    def checked(self) -> dict | None:
        with self.lock: s = self._session(); return dict(s) if s else None
    def public_console(self) -> dict | None:
        s = self.checked()
        if not s: return None
        return {"session": s["id"], "label": s["label"], "checked_seconds_ago": int(self.clock() - s["at"]), "written_since": s["written"], "identity": s["identity"], "state": s.get("state"),
                "name": s.get("name")}
    def _inspected(self, epoch: int, ev: dict | None):   # (the lock is held) only the newest admission's check becomes the checked console
        r = (ev or {}).get("result") if (ev or {}).get("event") == "result" else None
        dev = (r or {}).get("device") if (r or {}).get("ok") else None
        if epoch != self.epoch or not dev or not cc.HWID_RE.match(str(dev.get("hwid") or "")): return
        sv = r.get("saves") if isinstance(r.get("saves"), dict) else None
        if sv and sv.get("ok") is True and isinstance(sv.get("run"), str): self.saves_run = {"device": dev["hwid"], "run": sv["run"], "epoch": epoch}
        elif self.saves_run and self.saves_run.get("device") != dev["hwid"]: self.saves_run = None
        self.console = {"id": secrets.token_hex(6), "epoch": epoch, "device": dev["hwid"], "at": self.clock(), "written": False, "simulated": bool(r.get("simulated")),
                        "label": (T("studio.console_home.console_label", model=dev.get('model_name'), system=dev.get('system'), hakchi=dev.get('hakchi'), code=hashlib.sha256(dev['hwid'].encode()).hexdigest()[:8]) if dev.get('model_name')
                                  else T("studio.console_home.console_label_unnamed", system=dev.get('system'), hakchi=dev.get('hakchi'), code=hashlib.sha256(dev['hwid'].encode()).hexdigest()[:8])),
                        "identity": {k: dev.get(k) for k in ("system", "kernel", "hakchi", "model", "model_name", "board", "region")},
                        "state": {k: r.get(k) for k in ("pointer", "module", "addons", "addons_text", "addons_problem", "start", "attempts", "copies", "games_copies", "in_use", "free_bytes",
                                                        "auto_shutdown", "menu")}}
        # its friendly name (shared with CCS Console Workbench; a label only, never part of any decision), given its number the first time
        # with what it reported now: Manage Consoles shows it as the console's last known state (never as a current reading)
        st = {k: v for k, v in (("startup", T("studio.console_home.state_hakchi", version=str(dev.get("hakchi"))) if dev.get("hakchi") else None),
                                ("addons", r.get("addons_text") if isinstance(r.get("addons_text"), str) else None),
                                ("free_bytes", r.get("free_bytes") if type(r.get("free_bytes")) is int and r.get("free_bytes") >= 0 else None), ("by", "studio")) if v is not None}
        try: self.console["name"] = self.names.note(backup_task.console_key(dev["hwid"]), dev.get("model"), st) if self.names else None
        except TypeError:   # a test's own names list without states
            try: self.console["name"] = self.names.note(backup_task.console_key(dev["hwid"]), dev.get("model"))
            except Exception: self.console["name"] = None
        except Exception: self.console["name"] = None
        # the review's admission stays with its console when that console is checked again (as the Install does before it asks for the
        # change); another console drops it
        h = self.held
        if h: self.held = {**h, "session": self.console["id"]} if h.get("device") == dev["hwid"] else None
    def _finished(self, epoch: int, op: str, ev: dict | None, stopped: bool = True):
        """a run's completion (console_runs calls it after the worker has stopped, without its own lock held). A change was already counted
        when it was admitted, so a write's completion has nothing to add; only an inspection's answer is used, and only if nothing was
        admitted after it."""
        with self.lock:
            try:
                if op == "inspect": self._inspected(epoch, ev)
            finally:
                if self.active and self.active["epoch"] == epoch: self.active = None if stopped else {**self.active, "stuck": True}

    # ---- requests
    def post(self, op: str, body: dict) -> tuple[int, dict]:
        hsh = _hex(body.get("plan_hash"), 64); prof = re.sub(r"[^a-z0-9-]", "", str(body.get("profile") or ""))[:40]
        if op == "plan":   # the add-on choice: only its fields, each of its own kind (the worker checks the values and says why one cannot be made)
            choice = {k: body[k] for k in CHOICE if body.get(k) is not None}
            if any(type(v) is not CHOICE[k] or (isinstance(v, str) and not re.fullmatch(r"[a-z0-9-]{1,31}", v)) for k, v in choice.items()):
                return 400, {"ok": False, "code": "bad-choice", "error": T("studio.console_home.choose_add_ons_again_then_make")}
            if "model" not in choice:   # the console model the page's review is for; else the console this app checked (the install compares it with the console it reads)
                with self.lock: s = self._session()
                m = ((s or {}).get("identity") or {}).get("model")
                if isinstance(m, str) and m: choice["model"] = m
            lin = self.lineage()   # what this app's Replace with Rebuilt File records (the review shows a rebuilt game as replaced, not removed and added)
            return self._res(self.runs.call("home-plan", {**choice, **({"lineage": lin} if lin else {})}, timeout=300, spawn=self.spawn))
        if op == "preflight":
            if not hsh or not prof: return 400, {"ok": False, "error": T("studio.console_home.prepare_review_plan_again_then_choose")}
            return self._res(self.runs.call("home-preflight", {"plan_hash": hsh, "profile": prof}, timeout=120, spawn=self.spawn))
        if op == "rehearse":
            sc = str(body.get("scenario") or "first-install"); then = [x for x in (body.get("then") or []) if x in ("uninstall", "export")][:2]
            if not hsh or not prof or sc not in SCENARIOS: return 400, {"ok": False, "error": T("studio.console_home.choose_simulated_console_rehearsal_then_try")}
            return 200, {"ok": True, "run": self.runs.start("home-simulate", {"plan_hash": hsh, "profile": prof, "scenario": sc, "then": then}, spawn=self.spawn), "simulated": True}
        if op == "cancel": return 200, {"ok": True, **self.runs.cancel(re.sub(r"[^A-Za-z0-9-]", "", str(body.get("run") or ""))[:40])}
        if op == "backup-status": return self._backup_status(body)
        if op == "backup-start": return self._backup_start(body)
        if op == "backup-current": return 200, backup_task.current()
        if op in ("backup-setups", "usb-look"):   # Set Up This Console: its verified first backups on this PC; the console's USB mode (reads only)
            if not self.allowed("install"): return 403, {"ok": False, "code": "physical-disabled", "physical": False, "error": CLOSED["install"]}
            if op == "usb-look":
                with self.lock:
                    if self.active: return 200, {"ok": True, "seen": "busy", "why": None}
                return 200, backup_task.usb_look()
            r = backup_task.setup_backups()
            return (200 if r.get("ok") else 409), r
        if op == "backup-place":
            if not self.allowed("install"): return 403, {"ok": False, "code": "physical-disabled", "physical": False, "error": CLOSED["install"]}
            with self.lock: s = self._session()
            nm = (s.get("name") or {}).get("display") if s else None
            sug = backup_task.suggested_name((s.get("identity") or {}).get("model"), backup_task.console_key(s["device"]), nm) if s else ""
            return 200, {"ok": True, "destination": backup_task.destination(), "suggested": sug}   # the suggested name of this console's backup now
        if op in ("backup-media-list", "backup-media-check", "backup-media-start"):   # the console's USB drives and SD cards, moved to this PC
            if not self.allowed("install"): return 403, {"ok": False, "code": "physical-disabled", "physical": False, "error": CLOSED["install"]}
            if op == "backup-media-list": r = backup_task.pc_drives()
            else:
                src = backup_task.media_sources(body.get("sources"))
                if not src: return 400, {"ok": False, "code": "bad-sources", "error": T("studio.backup_task.choose_drives")}
                if op == "backup-media-start": return self._backup_begin(lambda: backup_task.start("media", one_copy=body.get("one_copy") is True, sources=src))
                r = backup_task.media_check(src, body.get("one_copy") is True)
            return (200 if r.get("ok") else 409), r
        if op == "console-name": return self._console_name(body)
        if op in ("consoles-list", "consoles-rename", "consoles-forget"): return self._consoles(op, body)   # Manage Consoles (no console is read)
        if op in ("saves-compare", "saves-bytes", "saves-commit", "saves-review"): return self._saves_pc(op, body)   # Sync Saves on this computer (no console is read)
        if op in BACKUP_OPS:   # the running backup or preparation task, by its id (backup_task.py)
            tid = re.sub(r"[^0-9a-f]", "", str(body.get("task") or ""))[:16]
            if op == "backup-driver": r = backup_task.driver_setup(tid) if body.get("action") == "setup" else backup_task.driver_again(tid)
            elif op == "backup-safety": r = backup_task.safety(tid, body.get("answer") == "go")   # the safety backup before preparation: make it, or stop
            elif op == "backup-confirm": r = backup_task.confirm(tid, _hex(body.get("digest"), 64), re.sub(r"[^0-9a-fA-F]", "", str(body.get("nonce") or ""))[:64], body.get("asof"))
            elif op == "backup-end": r = backup_task.end(tid, body.get("quiet") is True)   # (quiet: Restart Console was already chosen)
            else: r = BACKUP_OPS[op](tid)
            return (200 if r.get("ok") else 409), r
        if op in TIER or op == "confirm":   # the console belongs to a backup or preparation while one runs (no read, check or change beside it)
            if backup_task.owns_console(): return 409, BACKUP_BUSY
        if op == "confirm": return self._confirm(body)
        if op in TIER: return self._physical(op, body)
        return 404, {"ok": False, "error": T("studio.console_home.unknown_console_operation")}

    @staticmethod
    def own_lineage() -> dict:
        """{game id: [the ids it replaces]} from this computer's own games (personal.py records it when the person confirms a replacement)"""
        try:
            import personal
            return {k: list(e["replaces"]) for k, e in personal.load_index()["entries"].items() if isinstance(e, dict) and isinstance(e.get("replaces"), list) and e["replaces"]}
        except Exception: return {}

    def _res(self, r: dict, code: int = 400) -> tuple[int, dict]:
        ok = r.get("event") == "result"
        return (200 if ok else 409 if r.get("code") in ("plan-obsolete", "refused") else code), {"ok": ok, "result": r.get("result"), "code": r.get("code"), "error": r.get("text")}

    def _subject(self, op: str, body: dict) -> str:
        if op in ("install", "update"): return _hex(body.get("plan_hash"), 64)
        if op == "uninstall": return _hex(body.get("review"), 64)
        if op == "recover": return _hex(body.get("attempt"), 8)
        if op == "saves": return _hex(body.get("digest"), 64)   # the reviewed set of saves (save_sync.review_make's digest)
        return ""

    @staticmethod
    def _saves_digest(op: str, body: dict) -> str | None:
        """the reviewed saves an install or update also sends, as the page names them: their review's digest (confirmed with the plan)"""
        sv = body.get("saves")
        return (_hex(sv.get("digest"), 64) or "bad") if op in ("install", "update") and isinstance(sv, dict) else None

    @staticmethod
    def _saves_args(op: str, body: dict) -> dict | None:
        """{"review", "digest"} of the reviewed saves the operation sends (Send Selected Saves, or an install or update with them)"""
        sv = body if op == "saves" else body.get("saves") if op in ("install", "update") else None
        if not isinstance(sv, dict): return None
        rid = re.sub(r"[^0-9a-f]", "", str(sv.get("review") or ""))[:16]; dg = _hex(sv.get("digest"), 64)
        return {"review": rid, "digest": dg} if len(rid) == 16 and dg else None

    @staticmethod
    def _reviewed(op: str, body: dict) -> str | None:
        """an installation's Auto-Shutdown review as the page showed it (its token): confirmed with the plan, compared again by the change"""
        return _hex(body.get("reviewed"), 64) or None if op in cc.REVIEWED else None

    def _confirm(self, body: dict) -> tuple[int, dict]:
        if not self.allowed("install"): return 403, {"ok": False, "code": "physical-disabled", "physical": False, "error": CLOSED["install"]}   # first, whatever was sent
        op = str(body.get("operation") or "")
        if op not in WRITE: return 400, {"ok": False, "error": T("studio.console_home.choose_operation_confirm")}
        if not self._yield_storage(): return 409, BUSY   # the review's storage read gives way here too
        with self.lock:   # the checked console as it is now: not while an operation runs, not after a change
            if self.active: return 409, STUCK if self.active.get("stuck") else BUSY
            s = self._session()
            if not s or s["written"]: return 409, {"ok": False, "code": "check-console", "error": T("studio.console_home.check_console_first_again_after_change")}
            subject = self._subject(op, body)
            if not subject: return 400, {"ok": False, "code": "bad-subject", "error": T("studio.console_home.review_plan_removal_recovery_again_then")}
            reviewed = self._reviewed(op, body); sd = self._saves_digest(op, body)
            if sd == "bad": return 400, REVIEW_AGAIN
            try: c = self.conf.mint(op, subject, s["device"], reviewed, sd) if sd else self.conf.mint(op, subject, s["device"], reviewed)
            except cg.GateClosed: return 403, {"ok": False, "code": "physical-disabled", "physical": False, "error": CLOSED["install"]}
            except cc.ConfirmationRefused as e: return 400, {"ok": False, "code": e.code, "error": str(e)}
            label = s["label"]; h = self._held_for(s, backup_admission.operation_for(op, body), subject)
        # the backup prerequisite is not asked here (the review asked it, and the change asks again or uses the review's own admission):
        # the answer says which, so the page can say whether the backup is verified now or was verified for this review
        return 200, {"ok": True, "confirmation": c["token"], "operation": op, "subject": subject, "console": label, "expires_in": c["expires_in"],
                     "admission": "held" if h else "verify", "backup": {"data_only": bool(h and h.get("data_only"))},
                     "covers": T("studio.console_home.covers", operation=op, minutes=str(c['expires_in'] // 60), console=label)}

    def _verified(self, admit) -> dict:
        """one backup verification (admit: the backup prerequisite), counted while it runs so that no backup starts beside it; refused while a
        backup or preparation has the console (its new backup is still being written). A verification that fails gives no admission"""
        with self.vlock:
            if backup_task.owns_console(): return {"ok": False, "code": "backup-running", "text": BACKUP_BUSY["error"]}
            self.verifying += 1
        try: return admit() or {}
        except Exception: return {}
        finally:
            with self.vlock: self.verifying -= 1

    def _backup_begin(self, start) -> tuple[int, dict]:
        """a backup task (Back Up Console, a first backup, Prepare Console, the console's drives on this PC) starts only when no backup is
        being verified: the two never overlap"""
        with self.vlock:
            if self.verifying: return 409, VERIFY_BUSY
            r = start()
        return (200 if r.get("ok") else 409), r

    def _held_for(self, s: dict, op: str, subject: str) -> dict | None:
        """(the lock is held) the review's admission when it is for exactly this checked console, operation and subject and still fresh"""
        h = self.held
        if not h or not s or h["session"] != s["id"] or h["device"] != s["device"] or s.get("written") or h["op"] != op or h["subject"] != subject or self.clock() - h["at"] > HELD_TTL: return None
        return h

    def _console_name(self, body: dict) -> tuple[int, dict]:
        """Rename Console: the person's name for the checked console (empty: its usual name), kept with the Workbench's console names. Only a
        label on this PC: the session, its admission, its confirmations and every backup stay exactly as they are. "task": a first-time setup's
        console, which its own task's worker identified in recovery mode (backup_task.identified): only that console, never one the page names"""
        if body.get("task") is not None:
            c = backup_task.identified(body.get("task"))
            if not c: return 409, {"ok": False, "code": "check-console", "error": T("studio.console_names.not_identified")}
            if not self.names: return 409, {"ok": False, "code": "settings", "error": T("studio.console_names.settings_unreadable")}
            r = self.names.rename(c["key"], c["model"], str(body.get("name") or "")[:400])
            if r.get("ok"): backup_task.renamed(c["key"], r["name"])
            return (200 if r.get("ok") else 409 if r.get("code") == "check-console" else 400), r
        with self.lock: s = self._session()
        if not s: return 409, {"ok": False, "code": "check-console", "error": T("studio.console_home.check_console_first_again_after_10")}
        if not self.names: return 409, {"ok": False, "code": "settings", "error": T("studio.console_names.settings_unreadable")}
        r = self.names.rename(backup_task.console_key(s["device"]), (s.get("identity") or {}).get("model"), str(body.get("name") or "")[:400])
        if r.get("ok"):
            with self.lock:
                if self.console and self.console["id"] == s["id"]: self.console["name"] = r["name"]
        return (200 if r.get("ok") else 409 if r.get("code") == "check-console" else 400), r

    def _consoles(self, op: str, body: dict) -> tuple[int, dict]:
        """Manage Consoles: the consoles this PC has identified (backup_task.consoles: the engine's list), a console's new name or its removal
        from the list. Opening it reads no console: "checked_seconds_ago" only for the console this app checked within its session time, and
        the running task's own console as connected now"""
        if op == "consoles-list":
            r = backup_task.consoles()
            if not r.get("ok"): return 409, r
            with self.lock: s = self._session()
            k = backup_task.console_key(s["device"]) if s and not s.get("simulated") else None
            for c in r["consoles"]:
                c["connected"] = c["key"] == r.get("running")
                if k and c["key"] == k: c["checked_seconds_ago"] = int(self.clock() - s["at"])
            return 200, r
        key = str(body.get("key") or "")
        r = backup_task.console_change("forget" if op == "consoles-forget" else "rename", key, body.get("name"))
        if r.get("ok") and op == "consoles-forget":   # its comparison records go too (the saves on both sides stay)
            try: save_sync.forget(key)
            except Exception: pass
        if r.get("ok"):
            with self.lock:
                if self.console and backup_task.console_key(self.console["device"]) == key:
                    self.console["name"] = None if op == "consoles-forget" else (self.names.find(key) if self.names else None)
        return (200 if r.get("ok") else 409), r

    @staticmethod
    def _pc_saves_busy() -> bool:
        """this computer's saved games are in use: a game is open in the game player, or the page's own saved-games session is still open
        (a send holds them for its whole run)"""
        try:
            import play, ccs_save_store as SS
            from common import DATA_ROOT
            return play.lib_active() or SS.writer_busy(DATA_ROOT)
        except Exception: return True

    def _saves_pc(self, op: str, body: dict) -> tuple[int, dict]:
        """Sync Saves on this computer (no console is read): the latest read of the checked console's saves only (its run, made by the
        newest read of the saves and naming that console); an earlier read's request, or one after another console was checked, is refused"""
        if not self.allowed("inspect"): return 403, {"ok": False, "code": "physical-disabled", "physical": False, "error": CLOSED["inspect"]}
        run = str(body.get("run") or "")
        with self.lock: s = self._session(); latest = dict(self.saves_run) if self.saves_run else None
        inv = save_sync.load_run(run)
        if (not s or s.get("simulated") or not inv or inv.get("console") != backup_task.console_key(s["device"]) or not latest or latest.get("run") != run
                or latest.get("device") != s["device"]):
            return 409, {"ok": False, "code": "check-console", "error": T("studio.console_home.check_console_first_again_after_10")}
        if op == "saves-compare":
            pc = body.get("pc") if isinstance(body.get("pc"), dict) else {}
            r = save_sync.compare(run, {k: v for k, v in pc.items() if isinstance(k, str) and isinstance(v, dict)})
        elif op == "saves-bytes":
            b = save_sync.run_bytes(run, str(body.get("content_sha256") or ""))
            r = {"ok": True, "b64": __import__("base64").b64encode(b).decode("ascii"), "size": len(b), "sha256": hashlib.sha256(b).hexdigest()} if b is not None else {"ok": False, "code": "stale"}
        elif op == "saves-commit":
            r = save_sync.commit(run, body.get("results") if isinstance(body.get("results"), dict) else {})
        else:   # saves-review: the reviewed set of saves to send (with an install or update: for exactly its plan)
            sop = body.get("operation") if body.get("operation") in ("saves", "install", "update") else "saves"; plan = None
            if sop != "saves":
                hsh = _hex(body.get("plan_hash"), 64)
                try:
                    from console_engine import ccs_install as CI
                    plan = CI.load_plan(os.path.join(self.plans or os.path.join(console_runs.ROOT, "plans", "home"), f"plan-{hsh}.json")) if hsh else None
                except Exception: plan = None
                if not plan: return 409, {"ok": False, "code": "plan-obsolete", "error": T("studio.console_home.prepare_review_plan_again")}
            r = save_sync.review_make(inv["console"], (s.get("identity") or {}).get("model"), sop, run, body.get("picks") if isinstance(body.get("picks"), list) else [], plan)
        return (200 if r.get("ok") else 409), r

    def _backup_status(self, body: dict) -> tuple[int, dict]:
        """the review's backup line: whether this console's backups admit the planned change now (the same check the change makes, without a
        ticket) and where new backups go. It never authorizes anything: the confirmation and the change itself check again."""
        if not self.allowed("install"): return 403, {"ok": False, "code": "physical-disabled", "physical": False, "error": CLOSED["install"]}
        if backup_task.owns_console(): return 409, BACKUP_BUSY   # a backup being made is never verified while it is written
        with self.lock: s = self._session()
        if not s: return 409, {"ok": False, "code": "check-console", "error": T("studio.console_home.check_console_first_again_after_10")}
        op = "update" if body.get("operation") == "update" else "install"; subject = _hex(body.get("plan_hash"), 64)
        # the same admission the change needs, made now (it verifies this console's backups from scratch); kept for that change only
        pv = self._verified(lambda: self.admit(s["device"], op, subject or "review"))
        if pv.get("code") == "backup-running": return 409, BACKUP_BUSY
        ok = pv.get("ok") is True and bool(re.fullmatch(r"[0-9a-f]{32}", str(pv.get("ticket") or "")))
        made = str(pv.get("made") or next((pv.get(k) for k in ("current_utc", "baseline_utc") if pv.get(k)), "") or "") if ok else ""
        b = {"ok": ok, "code": str(pv.get("code") or ""), "text": "" if ok else str(pv.get("text") or ""), "data_only": ok and pv.get("data_only") is True, "made": made}
        with self.lock:
            if ok and subject and self.console and self.console.get("id") == s["id"] and not s.get("written"):
                self.held = {"session": s["id"], "device": s["device"], "op": op, "subject": subject, "ticket": pv["ticket"], "at": self.clock(), "data_only": b["data_only"]}
        if not b["ok"] and not b["text"]: b["text"] = T("studio.console_home.back_up_console_first")
        if b["data_only"]: b.update(title=ORIGINAL_UNAVAILABLE_TITLE, notice=ORIGINAL_UNAVAILABLE_TEXT)
        return 200, {"ok": True, "session": s["id"], "backup": b, "destination": backup_task.destination()}

    def _backup_start(self, body: dict | None = None) -> tuple[int, dict]:
        """Back Up Console (for the checked console: its key and model, which the engine compares with the console it identifies), the
        identification of a console in recovery mode for a first-time setup (Set Up This Console), the first backup of a console this app
        cannot read yet (of the identified console, by its key and model) or its Prepare Console: the Workbench engine headless
        (backup_task.py), after this app's own storage read has ended; from then on the task has the console to itself. Nothing is read or
        written here"""
        if not self.allowed("install"): return 403, {"ok": False, "code": "physical-disabled", "physical": False, "error": CLOSED["install"]}
        b = body or {}; mode = str(b.get("mode") or "backup")
        if mode not in ("backup", "identify", "setup-backup", "prepare"): return 400, {"ok": False, "code": "bad-mode", "error": T("studio.console_home.unknown_console_operation")}
        if not self._yield_storage(): return 409, BUSY
        key = model = None
        with self.lock:
            if self.active: return 409, STUCK if self.active.get("stuck") else BUSY
            if mode == "backup":
                s = self._session()
                if not s: return 409, {"ok": False, "code": "check-console", "error": T("studio.console_home.check_console_first_again_after_10")}
                key, model = backup_task.console_key(s["device"]), (s.get("identity") or {}).get("model")
            if mode == "prepare" and self.console: self.conf.invalidate(device=self.console["device"]); self.console = None   # a change may follow: checked again afterwards
            self.held = None   # a review made after this backup asks again
        if mode == "prepare" and b.get("key") is not None:   # a verified first backup the person chose to go on with (backup_task checks it is listed)
            key = _hex(b.get("key"), 64) or None
            if not key: return 400, {"ok": False, "code": "check-console", "error": T("studio.backup_task.prepare_needs_backup")}
        if mode == "setup-backup" and b.get("key") is not None:   # the first backup of the console just identified (the engine refuses any other)
            key = _hex(b.get("key"), 64) or None
            model = b.get("model") if b.get("model") in backup_task.MODELS else None
            if not key: return 400, {"ok": False, "code": "check-console", "error": T("studio.backup_task.check_console_first")}
        return self._backup_begin(lambda: backup_task.start(mode, key=key, model=model, one_copy=b.get("one_copy") is True, name=str(b.get("name") or ""), manual=b.get("manual") is True))

    def _yield_storage(self) -> bool:
        """the review's storage read gives way to every other console operation: asked to stop (it stops between its short, bounded answers)
        and waited for, at most STORAGE_YIELD seconds, so the operation that asked never overlaps it and never waits on it longer. False
        when it still runs then: the operation is refused as busy, in plain words, and can be asked for again"""
        with self.lock: a = self.active
        if not a or a.get("op") != "storage": return True
        try: self.runs.cancel(a["run"])
        except Exception: pass
        end = time.monotonic() + STORAGE_YIELD
        while time.monotonic() < end:
            with self.lock:
                if self.active is None or self.active.get("run") != a["run"]: return True   # ended (an operation started meanwhile is refused below as busy)
            time.sleep(0.05)
        return False

    def _physical(self, op: str, body: dict) -> tuple[int, dict]:
        tier = TIER[op]
        if not self.allowed(tier): return 403, {"ok": False, "code": "physical-disabled", "physical": False, "error": CLOSED[tier]}
        if not self._yield_storage(): return 409, BUSY   # the chart's read never holds up a review, a check or a change (a newer read of the chart replaces it)
        ticket = None; rec = sva = None
        if op in WRITE:   # the backup prerequisite, outside the lock (it verifies whole backup files); the session is re-checked below
            with self.lock:
                if self.active: return 409, STUCK if self.active.get("stuck") else BUSY
                s0 = self._session()
                if not s0: return 409, {"ok": False, "code": "check-console", "error": T("studio.console_home.check_console_first_again_after_10")}
                sid, dev0, subject0 = s0["id"], s0["device"], self._subject(op, body)
                h = self._held_for(s0, backup_admission.operation_for(op, body), subject0) if subject0 else None
                self.held = None   # used once, whatever happens next; any other change drops it too
            if not subject0: return 400, {"ok": False, "code": "bad-subject", "error": T("studio.console_home.review_plan_removal_recovery_again_then")}
            # the reviewed saves it sends (Send Selected Saves, or an install or update with them): exactly as reviewed for this console,
            # operation and plan, still within their time; this computer's saved games not in use by a game (the send holds them)
            sva = self._saves_args(op, body); rec = None
            if op == "saves" or (op in ("install", "update") and body.get("saves") is not None):
                rec = save_sync.review_load(sva["review"], sva["digest"]) if sva else None
                if rec is None or rec.get("console") != backup_task.console_key(dev0) or rec.get("operation") != op or rec.get("plan") != (None if op == "saves" else subject0): return 409, REVIEW_AGAIN
                if self._pc_saves_busy(): return 409, PC_GAME_OPEN
            aop = backup_admission.operation_for(op, body); asub = rec["set_digest"] if op == "saves" else subject0
            # the review's admission for exactly this change, or a new one (which verifies this console's backups from scratch); a change that
            # sends saves always gets its own, which binds the reviewed set of saves (and this computer's copy of each save it replaces) too
            if rec is not None: adm = self._verified(lambda: self.admit(dev0, aop, asub, saves=save_sync.save_set(rec)))
            else: adm = {"ok": True, "ticket": h["ticket"], "data_only": h["data_only"], "held": True} if h else self._verified(lambda: self.admit(dev0, aop, asub))
            if adm.get("code") == "backup-running": return 409, BACKUP_BUSY
            if not adm.get("ok"): return 409, {"ok": False, "code": adm.get("code") or "backup-required", "error": adm.get("text") or T("studio.console_home.back_up_console_first")}
            ticket = adm["ticket"]
        with self.lock:   # admission: every check below reads the state as it is now
            if op in WRITE and (not self.console or self.console.get("id") != sid): return 409, {"ok": False, "code": "check-console", "error": T("studio.console_home.console_checked_again_while_backup_being")}
            if self.active: return 409, STUCK if self.active.get("stuck") else BUSY
            s = self._session() if op != "inspect" else None
            if op != "inspect" and not s: return 409, {"ok": False, "code": "check-console", "error": T("studio.console_home.check_console_first_again_after_10")}
            args = {"device": s["device"]} if s else {}
            if op in ("check", "verify", "install", "update"):
                if not _hex(body.get("plan_hash"), 64): return 400, {"ok": False, "error": T("studio.console_home.prepare_review_plan_again")}
                args["plan_hash"] = _hex(body.get("plan_hash"), 64)
            if op in ("uninstall-review", "uninstall"): args["keep_data"] = body.get("keep_data") is not False
            if op == "storage" and body.get("identity_only") is True: args["identity_only"] = True   # the storage's identity only: which volumes, never their use
            if op == "inspect" and body.get("saves") is True: args["saves"] = True   # a person's own request to look at the console: its cartridge saves are read too
            if op in WRITE:
                subject = self._subject(op, body); sd = self._saves_digest(op, body)
                try: self.conf.consume(str(body.get("confirmation") or ""), op, subject, s["device"], self._reviewed(op, body), **({"saves": sd} if sd else {}))
                except cg.GateClosed: return 403, {"ok": False, "code": "physical-disabled", "physical": False, "error": CLOSED[tier]}
                except cc.ConfirmationRefused as e: return 403, {"ok": False, "code": e.code, "error": str(e)}
                if s["written"]: return 409, {"ok": False, "code": "check-console", "error": T("studio.console_home.check_console_again_before_next_change")}
                if op in ("install", "update"):   # (the menu clean-up's choice goes with its own review token: the change refuses any other pair)
                    args["operation"] = op; args["reviewed"] = self._reviewed(op, body); args["menu_cleanup"] = body.get("menu_cleanup") is True
                if op == "uninstall": args["review"] = subject
                if op == "recover": args["attempt"] = subject
                if rec is not None: args["saves"] = sva   # the reviewed saves it sends (the worker loads them by their id and digest)
                args["admission"] = {"ticket": ticket, "operation": aop, "subject": asub}
            self.epoch += 1; epoch = self.epoch
            if op == "inspect":   # the new check replaces the old one now (and a new read of the saves every earlier one, also its late answer)
                self.console = None; self.conf.invalidate()
                if args.get("saves"): self.saves_run = None
            elif op in WRITE: s["written"] = True; self.conf.invalidate()      # the change counts from now, whatever happens next
            tid, plan = self._task_begin(op, args, s, ticket is not None, adm if op in WRITE else None)
            def done(ev, stopped=True):
                if tid:
                    try: self.tasks.finish(tid, ev, plan)
                    except Exception: pass
                self._finished(epoch, op, ev, stopped)
            try: rid = self.runs.start(WRITE.get(op) or READ[op], args, spawn=self.spawn, on_done=done)
            except Exception as e:
                if tid: done({"event": "error", "text": T("studio.console_home.console_operation_could_not_start", error=e)})
                return 500, {"ok": False, "code": "worker-start", "error": T("studio.console_home.console_operation_could_not_start", error=e)}
            self.active = {"run": rid, "epoch": epoch, "op": op, "task": tid}; self.last = rid
            return 200, {"ok": True, "run": rid, "operation": op, "physical": True, "task": tid}

    def _task_begin(self, op: str, args: dict, s: dict | None, confirmed: bool, adm: dict | None):
        """Task Details for a change (install, update, removal, recovery) or a verification: its record starts now, with the plan it names
        (read from the plans folder by its hash, checked); a record that cannot be written never stops the operation"""
        if not self.tasks or op not in ("install", "update", "uninstall", "recover", "verify"): return None, None
        plan = None
        try:
            if args.get("plan_hash"):
                from console_engine import ccs_install as CI
                plan = CI.load_plan(os.path.join(self.plans or os.path.join(console_runs.ROOT, "plans", "home"), f"plan-{args['plan_hash']}.json"))
        except Exception: plan = None
        try:
            return self.tasks.begin(op, plan, s or {}, confirmed, {"ok": bool((adm or {}).get("ok")), "data_only": (adm or {}).get("data_only") is True} if adm is not None else None,
                                    args.get("plan_hash") or args.get("review") or args.get("attempt") or ""), plan
        except Exception: return None, plan

    def status_console(self) -> dict:
        with self.lock: a, last = self.active, self.last
        return {"checked": self.public_console(), "busy": bool(a), "run": (a or {}).get("run") or last}

DISPATCH = Dispatcher()   # the app's own: the gate and the confirmations in code
