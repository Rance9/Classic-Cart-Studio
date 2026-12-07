r"""Replace with Rebuilt File (personal.py replace_review / replace_apply / finish_replacement): a newer build of one of the person's own
games. Python only; an isolated data folder; synthetic ROMs (random bytes behind an iNES header, not games); no network.
  fresh-read     a rebuild written to the SAME path with the SAME length but other bytes is read again and seen as a different file
                 (no file-name, size or timestamp shortcut), even with the earlier modification time put back
  same           the identical file: nothing to replace, no token, nothing changes
  header         only the 16-byte header differs: the game keeps its entry; its kept copy, file identity, header details and history change
  payload        the program differs: a new entry carries the old one's title, details and picture and names what it replaces; the old
                 entry is marked; finishing removes it and its managed copy (no stale copy, no duplicate entry)
  confirm        a review changes nothing; its token works once; a token after the kept file changed is refused; an unknown token is refused
  relink         Locate refuses a same-content file with another header (it is a replacement, reviewed as one)
  finish-guard   an entry that was not replaced is never removed by finish_replacement
  python test_replace_rebuilt.py      Exit 0 = PASS."""
from __future__ import annotations
import hashlib, json, os, random, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [HERE, os.path.join(HERE, "..", "rom-pipeline")]
TMP = tempfile.mkdtemp(prefix="ccs-replace-")
os.environ["CCS_PERSONAL_DIR"] = os.path.join(TMP, "personal"); os.environ["CCS_STUDIO_DATA"] = os.path.join(TMP, "studio-data")
import personal as ps

CHECKS = []
def ok(name, cond, detail=""):
    CHECKS.append((name, bool(cond))); print(("ok   " if cond else "FAIL ") + name + (f"  ({detail})" if detail and not cond else ""))

def header(prg_banks=2, chr_banks=1, flags6=0x00):
    return b"NES\x1a" + bytes([prg_banks, chr_banks, flags6, 0]) + bytes(8)

def body(seed, n=2 * 16384 + 8192):
    return random.Random(seed).randbytes(n)

def write(path, data, mtime=None):
    os.makedirs(os.path.dirname(path), exist_ok=True); open(path, "wb").write(data)
    if mtime is not None: os.utime(path, (mtime, mtime))

def sha(b): return hashlib.sha256(b).hexdigest()

src = os.path.join(TMP, "build", "mygame.nes")
v1 = header() + body(1); write(src, v1, mtime=1_700_000_000)
first = ps.ingest(src); eid = first["entry"]["id"]; ps.update_user(eid, {"title": "My Game", "version_label": "dev"})
ok("setup: a personal entry", eid.startswith("p_") and first["entry"]["file_sha256"] == sha(v1))

# same: nothing to replace
r = ps.replace_review(eid, src)
ok("same: recognized", r["kind"] == "same" and r["token"] is None and r["new_id"] == eid)

# fresh-read: same path, same length, other bytes, earlier time put back
v2 = header() + body(2)
ok("fresh-read: same length", len(v2) == len(v1))
write(src, v2, mtime=1_700_000_000)
r = ps.replace_review(eid, src)
ok("fresh-read: rebuilt bytes seen", r["kind"] == "payload" and r["new"]["file_sha256"] == sha(v2) and r["old"]["file_sha256"] == sha(v1), r.get("kind"))
ok("fresh-read: same path and same size said", r["same_path"] is True and any("same size" in c for c in r["changes"]))
before = json.load(open(ps.INDEX, encoding="utf-8"))
ok("confirm: a review changes nothing", before["entries"].keys() == {eid} and before["entries"][eid]["file_sha256"] == sha(v1))

# payload: apply
a = ps.replace_apply(r["token"])
idx = ps.load_index()["entries"]; new = idx.get(a["new_id"]); old = idx.get(eid)
ok("payload: new entry with the old details", a["kind"] == "payload" and new and new["user"]["title"] == "My Game" and new["user"]["version_label"] == "dev" and new["file_sha256"] == sha(v2))
ok("payload: lineage recorded", new["replaces"] == [eid] and old["replaced_by"] == a["new_id"] and new["replacements"][-1]["to_file_sha256"] == sha(v2))
ok("payload: the new managed copy holds the rebuilt bytes", open(new["managed_copy"], "rb").read() == v2)
try: ps.replace_apply(r["token"]); once = False
except ValueError: once = True
ok("confirm: a used token is refused", once)
old_copy = old["managed_copy"]
fin = ps.finish_replacement(eid)
idx = ps.load_index()["entries"]
ok("payload: finishing removes the old entry and its copy", fin["removed"] == eid and eid not in idx and not os.path.exists(old_copy) and list(idx) == [a["new_id"]])
nid = a["new_id"]

# header only
v3 = header(flags6=0x01) + v2[16:]
write(src, v3)
r = ps.replace_review(nid, src)
ok("header: recognized as header only", r["kind"] == "header" and r["new_id"] == nid and r["old"]["content_sha256"] == r["new"]["content_sha256"] and r["new"]["header"]["mirroring"] == "vertical")
# the kept copy changes after the review: the review's token is refused, nothing replaced
e = ps.load_index()["entries"][nid]; mc = e["managed_copy"]; real = open(mc, "rb").read()
p = ps.PENDING[r["token"]]; open(p["tmp"], "ab").write(b"x")
try: ps.replace_apply(r["token"]); refused = False
except ValueError: refused = True
ok("confirm: a changed review copy is refused", refused and open(mc, "rb").read() == real)
r = ps.replace_review(nid, src); a = ps.replace_apply(r["token"])
e = ps.load_index()["entries"][nid]
ok("header: the same entry, new file identity and header details", a["kind"] == "header" and a["new_id"] == nid and e["file_sha256"] == sha(v3) and e["detected"]["mirroring"] == "vertical" and open(e["managed_copy"], "rb").read() == v3)
ok("header: history kept", [s["kind"] for s in e["replacements"]] == ["payload", "header"])
ok("header: one entry only", list(ps.load_index()["entries"]) == [nid])

# relink refuses a same-content file with another header
v4 = header(flags6=0x00) + v2[16:]; other = os.path.join(TMP, "elsewhere", "copy.nes"); write(other, v4)
try: ps.relink(nid, other); refused = False
except ValueError as ex: refused = "Replace with Rebuilt File" in str(ex)
ok("relink: header change refused with the way to do it", refused and ps.load_index()["entries"][nid]["file_sha256"] == sha(v3))

# finish-guard
try: ps.finish_replacement(nid); guarded = False
except ValueError: guarded = True
ok("finish-guard: a game that was not replaced is kept", guarded and nid in ps.load_index()["entries"])

write(src, header() + body(9)); r = ps.replace_review(nid, src); c = ps.replace_cancel(r["token"])
try: ps.replace_apply(r["token"]); after_cancel = False
except ValueError: after_cancel = True
ok("confirm: a cancelled review is gone", c["cancelled"] and after_cancel and list(ps.load_index()["entries"]) == [nid])
try: ps.replace_apply("0" * 24); unknown = False
except ValueError: unknown = True
ok("confirm: an unknown token is refused", unknown)
left = [f for f in os.listdir(ps.INCOMING) if f.endswith(".part")] if os.path.isdir(ps.INCOMING) else []
ok("no temporary files left", not left, str(left))

bad = [n for n, c in CHECKS if not c]
print(f"RESULT {len(CHECKS) - len(bad)}/{len(CHECKS)}"); sys.exit(1 if bad else 0)
