r"""Replace with Rebuilt File, interrupted (personal.py): a failure or a stop at every step of a header replacement, of a re-added file of
the same game with another header, and of removing the replaced copy. After each, the library is opened again from disk
(recover_replacements, as the app does when it lists the games) and must use ONE complete revision whose managed file, file SHA-256 and
header all agree: the earlier one (its bytes unchanged) or the exact reviewed one. A retry finishes once. Also: the identity a review
described is checked again before its change is made, and the backend never removes a replaced game while the app's saved collections
still name it. Python only; an isolated data folder; synthetic ROMs (random bytes behind an iNES header, not games); no network.
  python test_replace_recovery.py      Exit 0 = PASS."""
from __future__ import annotations
import glob, hashlib, json, os, random, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [HERE, os.path.join(HERE, "..", "rom-pipeline")]
TMP = tempfile.mkdtemp(prefix="ccs-replace-rec-")
os.environ["CCS_PERSONAL_DIR"] = os.path.join(TMP, "personal"); os.environ["CCS_STUDIO_DATA"] = os.path.join(TMP, "studio-data")
import personal as ps

CHECKS = []
def ok(name, cond, detail=""):
    CHECKS.append((name, bool(cond))); print(("ok   " if cond else "FAIL ") + name + (f"  ({detail})" if detail and not cond else ""))
def sha(b): return hashlib.sha256(b).hexdigest()
def rom(seed, flags6=0, flags10=0): return b"NES\x1a" + bytes([2, 1, flags6, 0, 0, 0, flags10]) + bytes(5) + random.Random(seed).randbytes(2 * 16384 + 8192)
def write(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f: f.write(data)
def read(path):
    with open(path, "rb") as f: return f.read()

class Stop(BaseException):   # the app closed at this point: nothing after it runs, not even the in-process recovery
    pass

REAL = {n: getattr(ps, n, None) for n in ("save_index", "_place", "_journal_write", "recover_replacements", "_tidy")}   # (None: a version without that step)
def restore():
    for n, f in REAL.items(): setattr(ps, n, f)
    ps.PENDING.clear()
def reopen():   # a new start of the app: no reviews in memory, then the library is settled as the game list is read
    restore(); return ps.recover_replacements() if ps.recover_replacements else None

def state(eid):
    """the entry as a reopened library sees it, and whether its file, SHA-256 and header agree"""
    e = ps.load_index()["entries"][eid]; b = read(e["managed_copy"]) if os.path.exists(e["managed_copy"]) else None
    agree = b is not None and sha(b) == e["file_sha256"] and len(b) == e["file_size"] and b[:16].hex() == (e.get("detected") or {}).get("header_hex")
    return e, b, agree
def leftovers():
    files = sorted(os.path.basename(p) for p in glob.glob(os.path.join(ps.FILES_DIR, "*")))
    idx = ps.load_index(); used = {os.path.basename(e["managed_copy"]) for e in idx["entries"].values() if e.get("managed_copy")}
    return [f for f in files if f not in used], os.path.exists(getattr(ps, "JOURNAL", "")), idx.get("cleanup") or []

case_n = [0]
def fresh_game():
    """a new game (its own content), added from a file; then that file rebuilt with another header (vertical mirroring)"""
    case_n[0] += 1; n = case_n[0]; src = os.path.join(TMP, "build", f"game{n}.nes")
    old, new = rom(100 + n), rom(100 + n, flags6=1); write(src, old)
    eid = ps.ingest(src)["entry"]["id"]; write(src, new)
    return eid, src, old, new

def header_case(name, arm, expect, stop=False):
    """arm(): set the fault up; expect: "old" or "new" after reopening"""
    eid, src, old, new = fresh_game(); review = ps.replace_review(eid, src); old_path = ps.load_index()["entries"][eid]["managed_copy"]
    ok(f"{name}: the review is a header change", review["kind"] == "header", review["kind"])
    arm(old_path)
    if stop: ps.recover_replacements = lambda: {"journal": None}
    err = None
    try: ps.replace_apply(review["token"])
    except (Stop, OSError, ValueError) as ex: err = ex
    reopen()
    e, b, agree = state(eid); extra, journal, cleanup = leftovers()
    want = old if expect == "old" else new
    ok(f"{name}: reopened, the index and its file agree (SHA-256, size, header)", agree, (e["file_sha256"], sha(b) if b else None))
    ok(f"{name}: reopened, the game is its {expect} revision", b == want and e["file_sha256"] == sha(want))
    if expect == "old": ok(f"{name}: the earlier copy is unchanged at its own place", os.path.exists(old_path) and read(old_path) == old)
    ok(f"{name}: no stray file, no journal, nothing left to remove", not extra and not journal and not cleanup, (extra, journal, cleanup))
    return eid, src, err

def fail_on(n, exc=OSError("injected failure")):
    def arm(old_path):
        def f(*a, **k): raise exc
        setattr(ps, n, f)
    return arm

# ---- header replacement: every step
header_case("journal write fails", fail_on("_journal_write"), "old")
header_case("placing the new file fails", fail_on("_place"), "old")
def after_place(exc):
    def arm(old_path):
        real = REAL["_place"]
        def f(*a, **k): real(*a, **k); raise exc
        ps._place = f
    return arm
header_case("failure after the new file is in place", after_place(OSError("injected failure")), "old")
header_case("stop after the new file is in place", after_place(Stop()), "old", stop=True)
eid_ix, src_ix, err = header_case("index commit fails", fail_on("save_index"), "old")
ok("index commit fails: the failure is reported, never taken for success", isinstance(err, OSError))
# a retry of that one: a new review, applied once
r2 = ps.replace_review(eid_ix, src_ix); a2 = ps.replace_apply(r2["token"]); e, b, agree = state(eid_ix)
ok("retry after a failed commit: the reviewed revision, once", a2["kind"] == "header" and agree and e["file_sha256"] == sha(read(src_ix)) and len(e.get("replacements") or []) == 1)
try: ps.replace_apply(r2["token"]); again = False
except ValueError: again = True
ok("retry after a failed commit: the same review cannot be applied twice", again)
ok("retry after a failed commit: nothing left over", leftovers() == ([], False, []), leftovers())
def stop_index_after_write(old_path):
    real = REAL["save_index"]
    def f(idx): real(idx); raise Stop()
    ps.save_index = f
header_case("stop right after the index commit", stop_index_after_write, "new", stop=True)
def stop_before_settle(old_path):
    pass
header_case("stop before the journal and the earlier copy are settled", stop_before_settle, "new", stop=True)

# cleanup of the earlier copy fails (it is held open, say): the change stands; the copy is listed and removed later
eid, src, old, new = fresh_game(); rv = ps.replace_review(eid, src); old_path = ps.load_index()["entries"][eid]["managed_copy"]
real_remove = os.remove
def held(p):
    if os.path.normcase(os.path.abspath(p)) == os.path.normcase(os.path.abspath(old_path)): raise PermissionError("in use")
    real_remove(p)
os.remove = held
try: a = ps.replace_apply(rv["token"])
finally: os.remove = real_remove
e, b, agree = state(eid)
ok("cleanup fails: the reviewed revision is in use, file and index agree", agree and e["file_sha256"] == sha(new))
ok("cleanup fails: the earlier copy is listed for removal, not forgotten", os.path.exists(old_path) and old_path in (ps.load_index().get("cleanup") or []))
reopen(); ok("cleanup fails: removed at the next start, and only then", not os.path.exists(old_path) and leftovers() == ([], False, []), leftovers())

# ---- the identity a review described is checked again before the change
eid, src, old, new = fresh_game(); rv = ps.replace_review(eid, src); mc = ps.load_index()["entries"][eid]["managed_copy"]
write(mc, old[:-1] + bytes([old[-1] ^ 1]))   # the kept copy changed after the review
try: ps.replace_apply(rv["token"]); refused = False
except ValueError as ex: refused = "changed since the review" in str(ex)
ok("a kept copy changed after the review: refused, nothing replaced", refused and ps.load_index()["entries"][eid]["file_sha256"] == sha(old) and leftovers()[0] == [], leftovers())
write(mc, old)
eid, src, old, new = fresh_game(); rv1 = ps.replace_review(eid, src); src2 = src + ".other.nes"
write(src2, rom(100 + case_n[0], flags6=3))
rv2 = ps.replace_review(eid, src2)   # (a second review of the same game replaces the first one's token)
try: ps.replace_apply(rv1["token"]); stale = False
except ValueError: stale = True
ok("only the latest review of a game can be applied", stale)
ps.replace_apply(rv2["token"]); e, b, agree = state(eid); ok("the latest review applied", agree and e["file_sha256"] == sha(read(src2)))

# ---- a re-added file of the same game with another header (Add ROM Files): a new revision, never written over the kept file
eid, src, old, new = fresh_game(); old_path = ps.load_index()["entries"][eid]["managed_copy"]
def boom(idx): raise OSError("injected failure")
ps.save_index = boom
try: ps.ingest(src); err = None
except OSError as ex: err = ex
reopen(); e, b, agree = state(eid)
ok("re-add, index commit fails: the earlier revision, unchanged", err is not None and agree and b == old and read(old_path) == old and leftovers() == ([], False, []), leftovers())
ps.ingest(src); e, b, agree = state(eid)
ok("re-add: the new revision, its own file; the earlier copy removed", agree and b == new and not os.path.exists(old_path) and leftovers() == ([], False, []), leftovers())

# ---- removing a replaced game (finish_replacement): the index first, then its copy; a retry finishes once
def payload_pair():
    case_n[0] += 1; n = case_n[0]; src = os.path.join(TMP, "build", f"pay{n}.nes"); v1 = rom(500 + n); write(src, v1)
    eid = ps.ingest(src)["entry"]["id"]; write(src, rom(900 + n)); rv = ps.replace_review(eid, src); a = ps.replace_apply(rv["token"]); return eid, a["new_id"]
old_id, new_id = payload_pair(); old_copy = ps.load_index()["entries"][old_id]["managed_copy"]
ps.save_index = boom
try: ps.finish_replacement(old_id); err = None
except OSError as ex: err = ex
reopen(); idx = ps.load_index()
ok("finishing, index commit fails: the replaced entry and its copy are both still there", err is not None and old_id in idx["entries"] and os.path.exists(old_copy) and idx["entries"][old_id].get("replaced_by") == new_id)
r = ps.finish_replacement(old_id); r2 = ps.finish_replacement(old_id)
ok("finishing retried: done once, then nothing more", r.get("removed") == old_id and r.get("copy_deleted") and r2 == {"removed": None} and not os.path.exists(old_copy) and new_id in ps.load_index()["entries"])
old_id, new_id = payload_pair(); old_copy = ps.load_index()["entries"][old_id]["managed_copy"]
os.remove = lambda p: (_ for _ in ()).throw(PermissionError("in use")) if os.path.normcase(p) == os.path.normcase(old_copy) else real_remove(p)
try: r = ps.finish_replacement(old_id)
except OSError as ex: r = {"error": str(ex)}
finally: os.remove = real_remove
ok("finishing, the copy cannot be removed now: the entry goes, the copy is listed and said not removed", r.get("removed") == old_id and not r.get("copy_deleted") and old_copy in (ps.load_index().get("cleanup") or []))
reopen(); ok("finishing: the listed copy is removed at the next start", not os.path.exists(old_copy) and leftovers() == ([], False, []), leftovers())

# ---- the backend never removes a replaced game while the app's saved collections name it
import ccs_backend as be
ds = be.desktop_state_path(); os.makedirs(os.path.dirname(ds), exist_ok=True)
gid = "p_" + "1" * 16
uses = getattr(be, "desktop_state_uses", None) or (lambda g: None)   # (None: a backend without the guard)
def durable(ls):
    with open(ds, "w", encoding="utf-8") as f: json.dump({"ls": ls}, f)
store = lambda sel, cache=None: json.dumps({"schema": "ccs-collections-store/1", "items": {"a": {"id": "a", "name": "Other", "sel": sel, "coll": ({"personalCache": cache} if cache else {})}}})
ok("backend guard: no saved copy of the app: nothing names the game", uses(gid) is False)
durable({"studio-collections-v2": store([gid])}); ok("backend guard: a saved collection names it", uses(gid) is True)
durable({"studio-collections-v2": store(["p_" + "2" * 16]), "nes-classic-selection-v1": json.dumps([gid])}); ok("backend guard: the open collection names it", uses(gid) is True)
durable({"studio-collections-v2": store(["p_" + "2" * 16], {gid: {"title": "x"}}), "nes-classic-selection-v1": "[]", "studio-collection-v1": json.dumps({"personalCache": {gid: {}}})})
ok("backend guard: only the details cache mentions it: not a use", uses(gid) is False)
with open(ds, "w", encoding="utf-8") as f: f.write("{not json")
ok("backend guard: a saved copy that cannot be read is never taken to mean not used", uses(gid) is True)
os.remove(ds)

restore()
failed = [n for n, c in CHECKS if not c]
print(f"\n{len(CHECKS) - len(failed)}/{len(CHECKS)} checks passed")
sys.exit(1 if failed else 0)
