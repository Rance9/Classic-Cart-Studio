"""Backend-owned confirmations for physical console operations (docs/console-install-architecture.md sections 5 and 14). The backend's
instance asks Gate G1 (console_engine.gate, code constants, both tiers open in this version) before it makes anything; it is what binds a
person's confirmation to exactly one operation:
  - made by the backend only, after the gate allows that operation's tier, for one operation (install, update, uninstall, recover, saves,
    inspect, export), one subject (the plan's SHA-256 for install and update, the reviewed removal's hash for uninstall, the attempt's id for
    recover, the digest of the reviewed saves for saves; none for inspect/export) and one console (its hardware id as the checked session
    read it); an installation or update that also sends saves names that digest too (saves), and is used up only with the same one;
  - shown in the app's own window (the host), never written to disk, never in a URL or a log (only its SHA-256 is kept, in memory);
  - single use, and it expires (5 minutes);
  - invalidated when the plan or the console changes (a new package, loadout, HOME setup or another console): an earlier confirmation never
    covers different bytes or a different console.
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import hashlib, re, secrets, threading, time
from ccs_l10n import T   # this program's messages (generated from the message contract by tools/l10n/generate.py)
from console_engine import gate

OPS = {"install": "install", "update": "install", "uninstall": "install", "recover": "install", "saves": "install", "inspect": "inspect", "export": "inspect"}
TTL = 300
HWID_RE = re.compile(r"^[0-9a-zA-Z-]{4,64}$"); PLAN_RE = re.compile(r"^[0-9a-f]{64}$"); ATTEMPT_RE = re.compile(r"^[0-9a-f]{8}$")
REVIEWED = ("install", "update"); REVIEWED_RE = re.compile(r"^[0-9a-f]{64}$")   # an installation confirms its Auto-Shutdown review with it (ccs_install.auto_shutdown_review's token)
WITH_SAVES = ("install", "update")   # an installation or update may also send the reviewed saves (their digest, bound to the same confirmation)

class ConfirmationRefused(PermissionError):
    def __init__(self, code: str, text: str): self.code = code; super().__init__(text)

def _h(token: str) -> str: return hashlib.sha256(token.encode()).hexdigest()

class Confirmations:
    def __init__(self, allowed=gate.allowed, clock=time.time, ttl: int = TTL):
        self.allowed, self.clock, self.ttl = allowed, clock, ttl; self.lock = threading.Lock(); self.live: dict[str, dict] = {}
    def _check(self, op: str, plan_hash: str | None, device: str):
        if op not in OPS: raise ConfirmationRefused("bad-operation", "unknown operation")
        if not self.allowed(OPS[op]): raise gate.GateClosed(OPS[op], f"confirm {op}")   # first: nothing is made while the tier is closed
        if OPS[op] == "install" and op != "recover" and not (isinstance(plan_hash, str) and PLAN_RE.match(plan_hash)): raise ConfirmationRefused("bad-plan", T("studio.console_confirm.operation_needs_plan_reviewed_removal_confirms"))
        if op == "recover" and not (isinstance(plan_hash, str) and ATTEMPT_RE.match(plan_hash)): raise ConfirmationRefused("bad-attempt", T("studio.console_confirm.recovery_confirms_exactly_one_interrupted_attempt"))
        if not (isinstance(device, str) and HWID_RE.match(device)): raise ConfirmationRefused("bad-device", T("studio.console_confirm.console_s_identity_session_read_needed"))
    def mint(self, op: str, plan_hash: str | None, device: str, reviewed: str | None = None, saves: str | None = None) -> dict:
        """reviewed: what else the person reviewed and confirmed with it (an installation's Auto-Shutdown review digest): the operation
        consumes the confirmation only with the same, and the change itself compares the console with it before anything is written.
        saves: the digest of the reviewed saves an installation or update also sends (only with the same one)"""
        self._check(op, plan_hash, device); self._reviewed(op, reviewed); self._saves(op, saves); token = secrets.token_urlsafe(24); now = self.clock()
        with self.lock:
            self.live = {k: v for k, v in self.live.items() if v["expires"] > now}
            self.live[_h(token)] = {"op": op, "plan": plan_hash, "device": device, "reviewed": reviewed, "saves": saves, "expires": now + self.ttl}
        return {"token": token, "op": op, "plan": plan_hash, "device": device, "reviewed": reviewed, "saves": saves, "expires_in": self.ttl}
    @staticmethod
    def _saves(op: str, saves: str | None):
        if saves is not None and (op not in WITH_SAVES or not (isinstance(saves, str) and REVIEWED_RE.match(saves))): raise ConfirmationRefused("bad-review", T("studio.console_confirm.review_again_before_confirming"))
    @staticmethod
    def _reviewed(op: str, reviewed: str | None):
        if op in REVIEWED and not (isinstance(reviewed, str) and REVIEWED_RE.match(reviewed)): raise ConfirmationRefused("bad-review", T("studio.console_confirm.review_again_before_confirming"))
        if op not in REVIEWED and reviewed is not None: raise ConfirmationRefused("bad-review", T("studio.console_confirm.review_again_before_confirming"))
    def consume(self, token: str, op: str, plan_hash: str | None, device: str, reviewed: str | None = None, saves: str | None = None) -> None:
        """the operation may start: the confirmation matches it exactly (with what was reviewed, and the saves it also sends) and was not used;
        it is used up now (raises otherwise)"""
        self._check(op, plan_hash, device)
        with self.lock: rec = self.live.pop(_h(str(token or "")), None)
        if not rec: raise ConfirmationRefused("not-confirmed", T("studio.console_confirm.operation_not_confirmed_confirmation_used_already"))
        if rec["expires"] <= self.clock(): raise ConfirmationRefused("expired", T("studio.console_confirm.confirmation_expired_confirm_again"))
        self._reviewed(op, reviewed); self._saves(op, saves)   # (a confirmation sent without the review it was made with is used up, as with any other mismatch)
        if (rec["op"], rec["plan"], rec["device"], rec.get("reviewed"), rec.get("saves")) != (op, plan_hash, device, reviewed, saves): raise ConfirmationRefused("mismatch", T("studio.console_confirm.confirmation_another_operation_plan_console_confirm"))
    def invalidate(self, plan_hash: str | None = None, device: str | None = None) -> int:
        with self.lock:
            drop = [k for k, v in self.live.items() if (plan_hash and v["plan"] == plan_hash) or (device and v["device"] == device) or (plan_hash is None and device is None)]
            for k in drop: self.live.pop(k, None)
        return len(drop)

BACKEND = Confirmations()   # the backend's own: asks the gate in code
