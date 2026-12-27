r"""Sync Saves, PC only: the cartridge saves of Classic Cart Studio's game player on a console, compared with this computer's saved games
and sent back. The real save_routes, save_sync and save_send over stand-in consoles (disposable folders) that the real installer set up
from a real console package of a made-up collection (tiny cartridge images made here: no game anyone made); this computer's saves made by
the real saved-games model (ccs-saves.js, over this app's own store, through tools/game-app/tests/sync_driver.js); the cartridge save size
from the real game player (--save-size). Made-up saves only; nothing here is a real console.
  decide     one game's decision as a table: equal, new on the console, only on this computer, changed on either side, changed on both,
             different with no common save, gone from either side after a sync, a console save this computer had before (a reset or
             restored console: never newer), both absent, a save that cannot be read, measured or checked, no cartridge save
  routes     which games keep their saves in the shared folder: CCS HOME and Original Menu entries of one game as one row; a games-only copy
             (no CCS HOME, no pkg/current) on both models; NES games on the Super NES Classic and Super NES games on both; an NES game the
             NES Classic's own emulator runs from Original Menu (no sync); a launcher entry that changed, a game's own session that changed,
             entries this program cannot prove are its own
  compare    a console's read (save_routes.inventory, kept with save_sync.stage) compared with this computer's saves: NES battery, Mapper 30
             flash (the nearly empty 524,800-byte save) and Super NES battery saves brought in as new generations of their own and recorded;
             the same read again changes nothing; a change on either side; a divergence asked once; a game not on this computer (its save
             kept, brought in once the exact version is added); another version of the game is not that game; two consoles with records
             of their own; a forgotten console and a restored library (no record used); the earlier save stays in Saved Progress
  dispatch   the app's own dispatcher (console_home.Dispatcher -> console_runs -> the worker, in process over its line protocol) with its
             one-use confirmations, over a stand-in on its USB cable (not marked simulated): reading the saves changes nothing; Send Selected
             Saves on an otherwise unchanged CCS HOME (an add and a replacement, confirmed, admitted for exactly that set, read back, the
             replaced save kept on this computer; a save not selected and a different save not chosen left as they are), refused with nothing
             written for another set's confirmation, a review changed after it was made, this computer's saved games in use, no admitting
             backup and another console checked; never sent twice; an update that adds a game and sends its save and a replacement once the
             installation is verified, into the copy it made; and nothing local in what leaves this computer: a made-up console identifier,
             its nickname here and a marker in every folder of this computer the test uses are in no Game Saves file, no Full Studio Backup
             part and no saved Task Details, and the console's records stay out of each (the saved-games model's own export, an import of it
             and its export again: tools/game-app/tests/test_console_sync.js)
  send       the reviewed set (save_sync.review_make) sent by save_send: an add and a replacement, each read back, the replaced file kept on
             this computer first; nothing written when the console's save changed, this computer's save changed, the kept copy no longer
             matches, the game player runs, another console answers, the game is no longer where it was reviewed, the saves folder is a
             link or this computer's saves are in use; no room; an answer lost before and after the commit, settled by the next read and
             never sent again; a third save after a lost answer is kept and asked about; newer work on this computer is never replaced; a
             console set up before an installation made the saves folder, where no game has started yet: no save on it (never "could not
             be checked"), and a send makes no saves folder (only its game's own folder in one)
  library    the saved games for one Sync Saves task in the backend (POST /api/saves/library/open, store, close): only the desktop
             application, one at a time, refused while a game is open, this computer's one saved-games writer held until its close or its
             idle end (no game starts and no send runs meanwhile), nothing served to another session
  python tools/companion/test_save_sync.py      Exit 0 = PASS. Needs node (the saved-games model) and the game player built from this source
  (CCS_PLAYER_EXE: ccs-player.exe, for --save-size); without either the cases that need it are skipped (never passed).
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import base64, hashlib, io, json, os, secrets, shutil, subprocess, sys, tempfile, threading, time, unittest, zipfile
HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path[:0] = [HERE, os.path.join(HERE, "..", "rom-pipeline")]
import console_test_guard   # noqa: E402,F401  (first: the controlled console boundary)
PLACE = "fake-owner-93d0"   # a made-up marker in every folder of this computer the test uses (no path of this computer may leave it)
_T = tempfile.mkdtemp(prefix=f"ccs-save-sync-{PLACE}-", dir=os.environ.get("CCS_TEST_TMP") or None)
DATA = os.path.join(_T, "data"); os.makedirs(DATA)
os.environ["CCS_STUDIO_DATA"] = DATA; os.environ["CCS_PERSONAL_DIR"] = os.path.join(_T, "personal")   # never this computer's own saves or games
os.environ["CCS_WORKBENCH_SETTINGS"] = os.path.join(_T, "workbench-settings.json"); os.environ.setdefault("CCS_STUDIO_SITE", os.path.join(REPO, "site-data"))
os.environ["CCS_SESSION_RECORDS"] = os.path.join(_T, "session-records")   # console task records: never this computer's own
from console_engine import ccs_install as CI, save_routes as SR, save_send as SD   # noqa: E402
from native_home import package as P, console_package as CPK   # noqa: E402
import save_sync as SY, personal as PS, console_names as CN, backup_task as BT, ccs_save_store as SS, snes_cart, library_lookup as LL   # noqa: E402
import console_runs, console_home, console_confirm as CC   # noqa: E402
from console_engine.worker import Worker   # noqa: E402
from test_ccs_install import tree, changes   # noqa: E402

NES, SNES = "nes-classic-edition", "snes-classic-edition"
NODE = shutil.which("node"); DRIVER = os.path.join(REPO, "tools", "game-app", "tests", "sync_driver.js")
PLAYER_EXE = os.environ.get("CCS_PLAYER_EXE") if os.path.isfile(os.environ.get("CCS_PLAYER_EXE") or "") else None
NEEDS = unittest.skipUnless(NODE and PLAYER_EXE, "needs node and the game player (CCS_PLAYER_EXE)")
def sha(b: bytes) -> str: return hashlib.sha256(b).hexdigest()
def rdb(p) -> bytes:
    with open(p, "rb") as f: return f.read()
def wrb(p, b: bytes):
    with open(p, "wb") as f: f.write(b)
def apb(p, b: bytes):
    with open(p, "ab") as f: f.write(b)
def jl(p):
    with open(p, encoding="utf-8") as f: return json.load(f)
def jd(p, d):
    with open(p, "w", encoding="utf-8") as f: json.dump(d, f)

# ---------------------------------------------------------------- made-up cartridge images (no game anyone made)
def ines(prg16: int, chr8: int, f6: int, f7: int = 0, b8: int = 0, tag: str = "") -> bytes:
    return b"NES\x1a" + bytes([prg16, chr8, f6, f7, b8]) + bytes(7) + hashlib.shake_256(tag.encode()).digest(prg16 * 16384 + chr8 * 8192)
def nes_battery(tag): return ines(2, 1, 0x12, tag=tag)              # MMC1 with a battery: an 8,192-byte cartridge save
def nes_plain(tag): return ines(2, 1, 0x00, tag=tag)                # NROM: no cartridge save
def nes_flash(tag): return ines(32, 0, 0xE2, 0x18, 0x10, tag=tag)   # Mapper 30 (NES 2.0, submapper 1, battery): 524,800 bytes of flash save
def snes_sram(title: str, fill: int, ram: int = 3) -> bytes:
    """a 32 KB LoROM image with a valid header, ROM + RAM + battery (cartridge type 0x02) and 2^ram KB of save RAM"""
    rom = bytearray(bytes([fill]) * 0x8000); h = 0x7FC0; rom[h:h + 21] = title.encode().ljust(21); rom[h - 1] = 0x00
    rom[h + 0x15] = 0x20; rom[h + 0x16] = 0x02; rom[h + 0x17] = 0x05; rom[h + 0x18] = ram; rom[h + 0x19] = 0x01
    rom[0x7FFC:0x7FFE] = b"\x00\x80"; rom[0x7FEA:0x7FEC] = b"\x00\x80"
    rom[0x7FDC:0x7FE0] = b"\xFF\xFF\x00\x00"; s = sum(rom) & 0xFFFF; rom[0x7FDC:0x7FE0] = bytes([(s ^ 0xFFFF) & 0xFF, (s ^ 0xFFFF) >> 8, s & 0xFF, s >> 8])
    return bytes(rom)
PLAYER = b"\x7fELF\x01\x01\x01" + bytes(9) + b"\x02\x00\x28\x00" + b"stand-in game player" * 50   # an ARM program's header (no program)
def save(tag: str, n: int) -> bytes: return hashlib.shake_256(tag.encode()).digest(n)
def flash(tag: str) -> bytes:   # a nearly empty Mapper 30 flash save: erased (0xFF) but for a few bytes
    b = bytearray(b"\xff" * 524800); b[100:100 + len(tag)] = tag.encode(); return bytes(b)

class Fixture:
    """one made-up collection (three NES games: battery, Mapper 30 flash, no save; two Super NES games with save RAM) built once by the real
    builders into a console package (CCS HOME's one layout, mod)"""
    def __init__(self):
        self.t = os.path.join(_T, "fixture"); os.makedirs(self.t)
        cat = LL._catalog(); sc = jl(os.path.join(REPO, "site-data", "snes", "catalog.json"))["games"]
        nes = [k for k, g in sorted(cat.items()) if not g.get("builtin_code") and g.get("art")][:3]
        snes = [g["game_id"] for g in sc if g.get("art")][:2]; sg = {g["game_id"]: g for g in sc}
        self.files = {nes[0]: nes_battery("sync-battery"), nes[1]: nes_flash("sync-flash"), nes[2]: nes_plain("sync-plain"),
                      snes[0]: snes_sram("CCS SYNC ONE", 0xFF), snes[1]: snes_sram("CCS SYNC TWO", 0xEA)}
        self.ids = {"battery": nes[0], "flash": nes[1], "plain": nes[2], "snes1": snes[0], "snes2": snes[1]}
        self.snes = set(snes); sels, hg, self.paths = [], [], {}; self.order = nes + snes
        for gid in nes:
            g = cat[gid]; sels.append({"game_id": gid, "version_id": gid, "title_id": LL.title_id_for(gid), "display_title": g["display_title"], "nointro_name": g.get("nointro_name"), "source": "catalog", "install_required": True})
            hg.append({"id": gid, "title": g["display_title"], "version_label": g.get("nointro_name"), "kind": "added"})
        for gid in snes:
            g = sg[gid]; sels.append({"game_id": gid, "version_id": gid, "display_title": g["display_title"], "nointro_name": g.get("nointro_name"), "source": "catalog", "game_system": "snes", "install_required": True})
            hg.append({"id": gid, "title": g["display_title"], "version_label": g.get("nointro_name"), "kind": "added"})
        self.sels, self.hg = sels, hg
        for gid, b in self.files.items():
            p = os.path.join(self.t, gid + (".sfc" if gid in self.snes else ".nes")); wrb(p, b); self.paths[gid] = p
        def resolver(vid, title, ctx):   # (each game's file as Studio resolves it)
            if vid not in self.paths: return {"playable": False, "code": "missing", "reason": "no game file in this test"}
            b = self.files[vid]
            if vid in self.snes: return {"playable": True, "rom": self.paths[vid], "header_hex": "", "content_sha256": snes_cart.content_sha256(b), "system": "snes"}
            return {"playable": True, "rom": self.paths[vid], "header_hex": "", "content_sha256": sha(b[16:])}   # (its own header: none given)
        fd = os.path.join(self.t, "fonts"); os.makedirs(fd)   # the player's menu fonts: stand-ins
        for n, b in (("silk17.ccsf", b"CCSF stand-in font"), ("OFL-Silkscreen.txt", b"stand-in license file\n")): wrb(os.path.join(fd, n), b)
        os.environ["CCS_PLAYER_FONTS"] = fd
        self.resolver = resolver; self.pl = os.path.join(self.t, "player"); wrb(self.pl, PLAYER)
        self.out = self.build(self.order, "mod")
        self.sess = json.loads(rdb(os.path.join(self.out, "session.json")).decode("utf-8"))
        self.cs = {k: next(g["content_sha256"] for g in self.sess["games"] if g["id"] == gid) for k, gid in self.ids.items()}
        self.n = 0
    def build(self, ids, name) -> str:
        """these games of the collection (in its order) as a console package of their own, by the real builders"""
        keep = set(ids); order = [g for g in self.order if g in keep]
        man = {"schema": "nes-classic-collection/4", "name": "Sync test", "selections": [x for x in self.sels if x["game_id"] in keep], "hidden_factory_games": []}
        home = {"schema": "ccs-home-collection/1", "theme": "arcade-grid", "order": order, "games": [x for x in self.hg if x["id"] in keep], "folders": [],
                "favorites": {"items": {}}, "settings": {"reduced_motion": False, "hints": True}, "sample": False}
        r = P.build(man, home, mode="deployment", root=os.path.join(self.t, "pk-" + name)); assert r.get("ok"), r
        out = os.path.join(self.t, name)
        c = CPK.build_console(man, home, out, layout="mod", rom_resolver=self.resolver, player=self.pl, pack_dir=r["package_dir"], created_utc="2026-12-25T00:00:00Z")
        assert c.get("ok"), c.get("error")
        return out
    def plan(self, model, mod=True, out=None): return CI.build_plan(out or self.out, {"mod": mod}, True, model=model)
    def console(self, profile, model, mod=True, hwid=None, out=None) -> str:
        """a stand-in console the real installer set up with this collection (hwid: another console of the same kind; out: another package)"""
        self.n += 1; root = os.path.join(self.t, f"c{self.n}-{profile}"); CI.make_stand_in(root, profile)
        if hwid:
            p = os.path.join(root, "console.json"); i = jl(p); i["hwid"] = hwid; jd(p, i)
        r = CI.Installer(CI.FakeConsole(root), self.plan(model, mod, out), out or self.out, os.path.join(self.t, f"j{self.n}.jsonl")).run()
        assert r.get("result") == "installed", r
        return root

FX: Fixture | None = None
_UNDO = []
def setUpModule():
    global FX
    import platform_ids as PI
    from console_engine import storage_model as SM
    was, pol = PI.allowed, SM.SPEC["policies"]["saves_allowance_bytes"]; had = pol.get(SNES)   # this test only: the Super NES Classic's add-on capability
    PI.allowed = lambda k, i: True if (k, i) == ("capability", "snes-classic-addons") else was(k, i); pol[SNES] = pol[NES]
    def undo(): PI.allowed = was; pol[SNES] = had
    _UNDO.append(undo); FX = Fixture()
def tearDownModule():
    for u in _UNDO: u()
    shutil.rmtree(_T, ignore_errors=True)

# ---------------------------------------------------------------- console-side helpers
def con(root) -> CI.FakeConsole: return CI.FakeConsole(root)
def dev_of(root) -> dict: return CI.check_device(con(root).identity())
def key_of(root) -> str: return BT.console_key(dev_of(root)["hwid"])
def save_path(root, cs) -> str: return os.path.join(root, "var", "lib", "ccs", "data", "saves", cs, "cart.sav")
def put_save(root, cs, b: bytes):
    p = save_path(root, cs); os.makedirs(os.path.dirname(p), exist_ok=True); wrb(p, b)
def console_save(root, cs) -> bytes | None:
    p = save_path(root, cs); return rdb(p) if os.path.isfile(p) else None
def set_players(root, n: int):
    p = os.path.join(root, "console.json"); i = jl(p); i["players"] = n; jd(p, i)
def read(root, faults=None) -> dict:
    """a person's request to look at the console: its saves read and kept on this computer for the comparison (as the worker does)"""
    c = CI.FakeConsole(root, faults); dev = dev_of(root); CN.note(BT.console_key(dev["hwid"]), dev["model"])
    inv = SR.inventory(c, dev); run = SY.stage(None, BT.console_key(dev["hwid"]), dev["model"], inv)
    return {"run": run, "inv": inv, "dev": dev}

# ---------------------------------------------------------------- this computer's side
def model(reqs: list) -> list:
    """the saved-games model's own operations over this app's data folder (sync_driver.js)"""
    p = subprocess.run([NODE, DRIVER, sys.executable, HERE, DATA], input=json.dumps(reqs).encode(), capture_output=True, timeout=300)
    if p.returncode != 0: raise AssertionError(p.stderr.decode("utf-8", "replace")[-2000:])
    return json.loads(p.stdout.decode("utf-8").strip().splitlines()[-1])
def b64(b: bytes) -> str: return base64.b64encode(b).decode("ascii")
def m1(op: str, cs: str, **k):
    r = model([{"op": op, "content_sha256": cs, **k}])[0]
    if not r["ok"]: raise AssertionError((op, r))
    return r["value"]
def states(cs_list) -> dict:
    """{content SHA-256: cartState} as the page sends them with a comparison"""
    rs = model([{"op": "state", "content_sha256": cs} for cs in cs_list])
    return {cs: (r["value"] if r["ok"] else {"ok": False}) for cs, r in zip(cs_list, rs)}
def ingest(gid: str):
    """the exact game file added to this computer's games (its own personal entry)"""
    r = PS.ingest(FX.paths[gid]); assert r.get("entry") or r.get("known"), r
def pc_pair(row: dict):
    """this computer's save in use as a comparison showed it ({generation, sha256, length}; None: none there), as the page passes it with a
    save it brings in: only exactly that save is replaced"""
    p = row.get("pc"); return {"generation": p["generation"], "sha256": p["sha256"], "length": p["size"]} if p else None
def active_pair(state: dict):
    """the same, from a cartState"""
    a = (state or {}).get("active"); return {"generation": a["generation"], "sha256": a["sha256"], "length": a["length"]} if a else None
def page_bring_in(run: str, rows: list, which=("import",)) -> dict:
    """what the page does with a comparison: each save to bring in becomes the save in use (consoleAdd, against the save in use it compared),
    then the results are recorded (save_sync.commit)"""
    res = {}
    for r in rows:
        if r.get("action") not in which: continue
        b = SY.run_bytes(run, r["content_sha256"]); assert b is not None, r
        v = m1("add", r["content_sha256"], b64=b64(b), expect=pc_pair(r))
        res[r["content_sha256"]] = {"done": v["status"], "generation": v["generation"], "sha256": v["sha256"]}
    return res
def rows_of(cmp: dict) -> dict: return {r["content_sha256"]: r for r in cmp["items"]}
def older_on(root, gids):
    """these games' own sessions as an earlier copy of the game player has them (no "cart_sync": it does not keep a sent save safe), and
    recorded so: what an earlier installation left on a console. A games copy's sessions of these games; a package copy's own sessions of
    them and its HOME session (one for every game in it)"""
    inst = os.path.join(root, "var", "lib", "ccs", "install"); n = 0
    for name in sorted(os.listdir(inst)):
        kind, _, rest = name.partition("-"); copy = rest[:-5] if rest.endswith(".json") else ""
        if kind not in ("games", "v") or not CI.COPY_RE.match(copy): continue
        rp = os.path.join(inst, name); rec = jl(rp); base = os.path.join(root, "var", "lib", "ccs", "games" if kind == "games" else "pkg", copy)
        for rel in [f"play/{gid}.json" for gid in gids] + (["session.json"] if kind == "v" else []):
            sp = os.path.join(base, *rel.split("/"))
            if not os.path.isfile(sp): continue
            s = jl(sp)
            if "cart_sync" not in s: continue
            del s["cart_sync"]; b = (json.dumps(s, indent=1, ensure_ascii=False) + "\n").encode("utf-8"); wrb(sp, b); rec["files"][rel] = sha(b); n += 1
        jd(rp, rec)
    assert n, ("no session of these games on the console", gids)
def shown(row: dict, **k) -> dict:
    """one selected game as the screen showed it (the page's pick): this computer's save in use and the console's file or its proved absence,
    as the comparison gave them (k: "route" where a plan places it, "kept")"""
    c = row.get("console") or {}
    return {"content_sha256": row["content_sha256"], "pc": row.get("pc"), "console": {f: c[f] for f in ("state", "sha256", "size") if f in c}, **k}
def use_console(run: str, row: dict) -> dict:
    """Use the Console's Save (or a save brought in): it becomes the save in use here, recorded as the page records it"""
    b = SY.run_bytes(run, row["content_sha256"]); assert b is not None, row
    v = m1("add", row["content_sha256"], b64=b64(b), expect=pc_pair(row))
    return {row["content_sha256"]: {"done": v["status"], "generation": v["generation"], "sha256": v["sha256"]}}


class Decide(unittest.TestCase):
    def test_01_one_games_decision(self):
        A, B, C = sha(b"a"), sha(b"b"), sha(b"c"); N = 8192
        def rec(common=None, seen=()): return {"common": {"sha256": common, "size": N} if common else None, "seen": list(seen)}
        def cn(s=None, state=None, size=N): return {"state": state or ("ok" if s else "none"), **({"sha256": s, "size": size} if s else {})}
        def pc(s=None, gens=(), length=N): return {"active": {"sha256": s, "length": length, "generation": "g000001"} if s else None, "generations": [{"sha256": x} for x in gens] + ([{"sha256": s}] if s else [])}
        table = [   # (what, record, console, this computer, cartridge save size) -> (status, action, kind)
            ("equal, no record", None, cn(A), pc(A), N, ("same", "none", None)),
            ("equal after a sync", rec(A), cn(A), pc(A), N, ("same", "none", None)),
            ("new on the console", None, cn(A), pc(), N, ("only-console", "import", None)),
            ("only on this computer", None, cn(), pc(A), N, ("only-pc", "offer", None)),
            ("different, no common save", None, cn(A), pc(B), N, ("different", "ask", "different")),
            ("changed on the console", rec(A), cn(B), pc(A), N, ("changed-console", "import", None)),
            ("changed on this computer", rec(A), cn(A), pc(B), N, ("changed-pc", "offer", None)),
            ("changed on both", rec(A), cn(B), pc(C), N, ("changed-both", "ask", "changed")),
            ("gone from the console after a sync", rec(A), cn(), pc(A), N, ("gone-console", "ask", "gone-console")),
            ("gone from this computer after a sync", rec(A), cn(A), pc(), N, ("gone-pc", "ask", "gone-pc")),
            ("gone from the console, changed here", rec(A), cn(), pc(B), N, ("gone-console", "ask", "gone-console")),
            ("gone from here, changed on the console", rec(A), cn(B), pc(), N, ("gone-pc", "ask", "gone-pc")),
            ("a restored console: a save this computer had before", rec(B), cn(A), pc(B, gens=[A]), N, ("changed-both", "ask", "changed")),
            ("a reset console, no record: an earlier save here", None, cn(A), pc(B, gens=[A]), N, ("different", "ask", "different")),
            ("an earlier common save on the console", rec(B, seen=[A]), cn(A), pc(B), N, ("changed-both", "ask", "changed")),
            ("both absent", None, cn(), pc(), N, ("none", "none", None)),
            ("both gone after a sync", rec(A), cn(), pc(), N, ("none", "none", None)),
            ("no cartridge save", None, cn(), pc(), 0, ("none", "none", None)),
            ("the game player runs", None, cn(state="busy"), pc(A), N, ("unchecked", "blocked", None)),
            ("not readable", None, {"state": "unreadable", "why": "changed"}, pc(A), N, ("unchecked", "blocked", None)),
            ("size not known", None, cn(A), pc(A), None, ("unchecked", "blocked", None)),
            ("another size than the game's", None, cn(A, size=100), pc(), N, ("unchecked", "blocked", None)),
            ("this computer's save cannot be read", None, cn(A), {"ok": False}, N, ("unchecked", "blocked", None)),
            ("this computer's save of another size", None, cn(A), pc(B, length=100), N, ("unchecked", "blocked", None)),
        ]
        for what, r, c, p, n, want in table:
            with self.subTest(what):
                d = SY.decide(r, c, p, n); self.assertEqual((d["status"], d["action"], d.get("kind")), want, d)
        self.assertEqual(SY.decide(None, cn(state="busy"), pc(A), N)["why"], "busy")
        self.assertEqual(SY.decide(None, {"state": "unreadable", "why": "changed"}, pc(A), N)["why"], "changed", "the read's own reason")


class Routes(unittest.TestCase):
    """save_routes.resolve over consoles the real installer set up: which games keep their saves in the shared folder, and by which route"""
    def routes(self, root) -> dict:
        r = SR.resolve(con(root), dev_of(root)); self.assertEqual(r["data"], "ok", r); return r
    def kinds(self, g): return sorted(x["route"] for x in g["routes"])

    def test_10_nes_classic_with_ccs_home_one_row_per_game_and_the_consoles_own_emulator_excluded(self):
        root = FX.console("hakchi-ready", NES); r = self.routes(root); g = r["games"]; cs = FX.cs
        self.assertEqual(sorted(g), sorted(cs.values()), "every game of CCS HOME")
        for k in ("snes1", "snes2"): self.assertEqual(self.kinds(g[cs[k]]), ["home", "menu"], "CCS HOME and its Original Menu entry: one row")
        for k in ("battery", "flash", "plain"): self.assertEqual(self.kinds(g[cs[k]]), ["home"], k)
        self.assertTrue(all(x["sync"] for x in g[cs["snes1"]]["routes"]), "both sessions ask the player to keep a synced save safe")
        cur = con(root).read(CI.POINTER, 64).decode().strip(); self.assertEqual({x["copy"] for x in g[cs["snes1"]]["routes"]}, {cur})
        stock = {e.get("content_sha256") for e in r["excluded"] if e["why"] == "stock-emulator"}
        self.assertEqual(stock, {cs["battery"], cs["plain"]}, "the NES Classic's own emulator runs those entries: their saves are its own")

    def test_11_super_nes_classic_games_only_without_ccs_home(self):
        root = FX.console("snes-usa", SNES, mod=False); self.assertEqual(con(root).stat(CI.POINTER)["type"], "none", "no CCS HOME: no pkg/current")
        r = self.routes(root); g = r["games"]
        self.assertEqual(sorted(g), sorted(FX.cs.values()), "NES and Super NES games, through Classic Cart Studio's game player")
        copies = os.listdir(os.path.join(root, "var", "lib", "ccs", "games")); self.assertEqual(len(copies), 1)
        for cs in g.values():
            self.assertEqual([(x["route"], x["copy"], x["sync"]) for x in cs["routes"]], [("menu", copies[0], True)], cs)
        sd = os.path.join(root, "var", "lib", "ccs", "data", "saves"); self.assertTrue(os.path.isdir(sd), "the installation made the saves folder")
        self.assertEqual(os.listdir(sd), [], "and nothing in it")
        self.assertEqual(g[FX.cs["battery"]]["system"], "nes"); self.assertEqual(g[FX.cs["snes1"]]["system"], "snes")
        self.assertEqual(r["excluded"], [])

    def test_12_nes_classic_games_only_super_nes_games_only(self):
        root = FX.console("hakchi-ready", NES, mod=False); r = self.routes(root)
        self.assertEqual(sorted(r["games"]), sorted([FX.cs["snes1"], FX.cs["snes2"]]))
        self.assertEqual({e.get("content_sha256") for e in r["excluded"] if e["why"] == "stock-emulator"}, {FX.cs["battery"], FX.cs["plain"]})

    def test_13_super_nes_classic_with_ccs_home(self):
        root = FX.console("snes-usa", SNES); g = self.routes(root)["games"]
        for cs in FX.cs.values(): self.assertEqual(self.kinds(g[cs]), ["home", "menu"], cs)

    def test_14_launcher_entries_that_changed_or_cannot_be_proven_ours(self):
        root = FX.console("snes-usa", SNES, mod=False); cs = FX.cs
        gid = FX.ids["snes1"]; copy = os.listdir(os.path.join(root, "var", "lib", "ccs", "games"))[0]
        desk = [os.path.join(d, f) for d, _, fs in os.walk(root) for f in fs if f.endswith(".desktop") and f"/bin/ccs-play {gid}\n" in rdb(os.path.join(d, f)).decode("utf-8")]
        self.assertEqual(len(desk), 1)
        before = rdb(desk[0]); apb(desk[0], b"X-Changed=1\n")
        r = self.routes(root); self.assertNotIn(cs["snes1"], r["games"]); self.assertIn({"content_sha256": cs["snes1"], "title": r["excluded"][0]["title"], "why": "changed"}, r["excluded"])
        wrb(desk[0], before); self.assertIn(cs["snes1"], self.routes(root)["games"], "as it was: eligible again")
        sp = os.path.join(root, "var", "lib", "ccs", "games", copy, "play", FX.ids["snes2"] + ".json"); sb = rdb(sp)
        wrb(sp, sb.replace(b'"cart_sync"', b'"cart-sync"')); r = self.routes(root)
        self.assertNotIn(cs["snes2"], r["games"], "a game's own session that changed"); self.assertTrue(any(e.get("content_sha256") == cs["snes2"] and e["why"] == "changed" for e in r["excluded"]))
        wrb(sp, sb)
        from console_engine import hakchi_publish as HP
        jp = os.path.join(root, *HP.JOURNAL.strip("/").split("/")); jb = rdb(jp); wrb(jp, jb.replace(b"file=", b"file=0", 1))
        r = self.routes(root); self.assertEqual(r["games"], {}, "no entry this program cannot prove is its own")
        self.assertTrue(all(e["why"] in ("not-ours", "changed") for e in r["excluded"]) and r["excluded"])
        wrb(jp, jb)


@NEEDS
class Compare(unittest.TestCase):
    """reads compared with this computer's saves, over the real game player's cartridge save sizes"""
    @classmethod
    def setUpClass(cls):
        cls.root = FX.console("hakchi-ready", NES); cs = FX.cs; cls.key = key_of(cls.root)
        for k in ("battery", "flash", "snes1"): ingest(FX.ids[k])
        ingest(FX.ids["plain"])
        other = snes_sram("CCS SYNC TWO", 0xEB); p = os.path.join(FX.t, "two-other.sfc"); wrb(p, other); PS.ingest(p)   # another version of the second Super NES game
        cls.s = {"battery": save("battery-1", 8192), "flash": flash("flash-1"), "snes1": save("snes1-1", 8192), "snes2": save("snes2-1", 8192)}
        for k, b in cls.s.items(): put_save(cls.root, cs[k], b)
    def compare(self, root=None, local=None):
        r = read(root or self.root); local = local or [FX.cs[k] for k in ("battery", "flash", "snes1", "plain", "snes2")]
        c = SY.compare(r["run"], states(local)); self.assertTrue(c["ok"], c); return r["run"], c, rows_of(c)

    def test_20_first_read_then_the_same_read_then_changes(self):
        cs = FX.cs
        run, c, rows = self.compare()
        self.assertEqual({k: (rows[cs[k]]["status"], rows[cs[k]]["action"]) for k in ("battery", "flash", "snes1", "plain")},
                         {"battery": ("only-console", "import"), "flash": ("only-console", "import"), "snes1": ("only-console", "import"), "plain": ("none", "none")})
        self.assertEqual((rows[cs["flash"]]["cart_bytes"], rows[cs["battery"]]["cart_bytes"], rows[cs["snes1"]]["cart_bytes"]), (524800, 8192, 8192), "the game player's own sizes")
        self.assertEqual((rows[cs["snes2"]]["local"], rows[cs["snes2"]]["action"]), (False, "hold"), "the exact version is not on this computer; another version is not that game")
        held = {h["content_sha256"]: h for h in SY.held_items(self.key)}; self.assertIn(cs["snes2"], held)
        self.assertEqual(SY.held_bytes(self.key, cs["snes2"], held[cs["snes2"]]["sha256"]), self.s["snes2"], "its save kept on this computer")
        res = page_bring_in(run, c["items"]); self.assertEqual({v["done"] for v in res.values()}, {"added"})
        self.assertEqual(sorted(SY.commit(run, res)["recorded"]), sorted(cs[k] for k in ("battery", "flash", "snes1")))
        st = states([cs["battery"], cs["flash"], cs["snes1"]])
        for k in ("battery", "flash", "snes1"):
            a = st[cs[k]]["active"]; self.assertEqual((a["sha256"], a["length"], a["kind"]), (sha(self.s[k]), len(self.s[k]), "console"), k)
        # the same read again: nothing to do, nothing written
        run, c, rows = self.compare(); self.assertEqual({rows[cs[k]]["status"] for k in ("battery", "flash", "snes1")}, {"same"})
        self.assertEqual(page_bring_in(run, c["items"]), {})
        # a change on the console: brought in, the save in use before stays in Saved Progress
        b2 = save("battery-2", 8192); put_save(self.root, cs["battery"], b2)
        run, c, rows = self.compare(); self.assertEqual((rows[cs["battery"]]["status"], rows[cs["battery"]]["action"]), ("changed-console", "import"))
        res = page_bring_in(run, c["items"]); SY.commit(run, res); s2 = states([cs["battery"]])[cs["battery"]]
        self.assertEqual(s2["active"]["sha256"], sha(b2)); self.assertIn(sha(self.s["battery"]), {g["sha256"] for g in s2["generations"]}, "the earlier save kept")
        # a change on this computer: offered, never sent by itself
        m1("play", cs["snes1"], b64=b64(save("snes1-pc", 8192)))
        run, c, rows = self.compare(); self.assertEqual((rows[cs["snes1"]]["status"], rows[cs["snes1"]]["action"]), ("changed-pc", "offer"))
        self.assertEqual(console_save(self.root, cs["snes1"]), self.s["snes1"])
        # changed on both: asked once for that pair (Decide Later), then not asked again for the same pair
        put_save(self.root, cs["flash"], flash("flash-console-2")); m1("play", cs["flash"], b64=b64(flash("flash-pc-2")))
        run, c, rows = self.compare(); f = rows[cs["flash"]]; self.assertEqual((f["status"], f["action"], f["ask"]), ("changed-both", "ask", True))
        SY.commit(run, {cs["flash"]: {"done": "deferred"}})
        run, c, rows = self.compare(); self.assertEqual((rows[cs["flash"]]["action"], rows[cs["flash"]]["ask"]), ("ask", False), "the same pair: not asked again")
        # the exact version added later: its kept save is brought in, then no longer kept apart
        ingest(FX.ids["snes2"])
        run, c, rows = self.compare(); self.assertEqual((rows[cs["snes2"]]["local"], rows[cs["snes2"]]["action"]), (True, "import"))
        SY.commit(run, page_bring_in(run, [rows[cs["snes2"]]])); self.assertNotIn(cs["snes2"], {h["content_sha256"] for h in SY.held_items(self.key)})

    def test_21_two_consoles_forget_and_a_restored_library(self):
        cs = FX.cs; other = FX.console("hakchi-ready", NES, hwid="sim-0901"); k2 = key_of(other)
        self.assertNotEqual(k2, self.key)
        put_save(other, cs["snes1"], save("snes1-console-b", 8192))
        st = states([cs["snes1"]])
        if st[cs["snes1"]]["active"] is None:   # (this case alone: this computer has a save of it first)
            m1("add", cs["snes1"], b64=b64(save("snes1-a", 8192)), expect=None)
        run, c, rows = self.compare(other, [cs["snes1"]]); r = rows[cs["snes1"]]
        self.assertEqual((r["status"], r["action"]), ("different", "ask"), "the other console has no record of its own: never taken from the first console's")
        # a record of the first console, then Forget Console: that record is never used again (a new number when it is seen again)
        SY.commit(run, use_console(run, r))
        m1("play", cs["snes1"], b64=b64(save("snes1-pc-after-b", 8192)))
        run, c, rows = self.compare(other, [cs["snes1"]]); self.assertEqual(rows[cs["snes1"]]["status"], "changed-pc")
        code, fr = self.forget_by_dispatcher(k2); self.assertEqual((code, fr.get("state")), (200, "forgotten"), fr)
        run, c, rows = self.compare(other, [cs["snes1"]]); self.assertEqual(rows[cs["snes1"]]["status"], "different", "a forgotten console's record is not used")
        SY.commit(run, use_console(run, rows[cs["snes1"]])); m1("play", cs["snes1"], b64=b64(save("snes1-pc-after-forget", 8192)))
        run, c, rows = self.compare(other, [cs["snes1"]]); self.assertEqual(rows[cs["snes1"]]["status"], "changed-pc", "recorded again under its new number")
        SY.invalidate_library()
        run, c, rows = self.compare(other, [cs["snes1"]]); self.assertEqual(rows[cs["snes1"]]["status"], "different", "a restored library: no record made before is used")
        stale = SY.compare(run, states([cs["snes1"]])); SY.invalidate_library()
        self.assertEqual(SY.commit(run, {cs["snes1"]: {"done": "deferred"}}), {"ok": False, "code": "stale"}, "a comparison made with another library is not recorded")
        self.assertTrue(stale["ok"])
    def forget_by_dispatcher(self, key):
        """Manage Consoles' Forget Console through the app's own dispatcher (console_home: the engine's list, then this computer's records of
        that console); the engine's own request is answered here as the engine does it (forget)"""
        was = BT._ask
        def engine(req, timeout=60):
            if req.get("cmd") != "console-forget" or req.get("key") != key: return {"state": "refused"}
            self.forget(key); return {"state": "forgotten"}
        BT._ask = engine
        try: return console_home.Dispatcher(allowed=lambda t: True, spawn=lambda: None).post("consoles-forget", {"key": key})
        finally: BT._ask = was
    def forget(self, key):
        """Forget Console as the engine does it: off the list, with a note (its number never given again)"""
        d, ok = BT.settings_read(); self.assertTrue(ok)
        es = [e for e in d.get("console_names") or [] if e.get("key") != key]; gone = [e for e in d.get("console_names") or [] if e.get("key") == key]
        d["console_names"] = es; d["console_names_forgotten"] = list(d.get("console_names_forgotten") or []) + [{"key": e["key"], "model": e["model"], "number": e["number"], "forgotten_utc": "2026-12-25T00:00:00.000Z"} for e in gone]
        BT._write_settings(d)


@NEEDS
class Send(unittest.TestCase):
    """a reviewed set sent to the stand-in, and everything that must stop it"""
    @classmethod
    def setUpClass(cls):
        cls.root = FX.console("snes-usa", SNES, mod=False)
        for k in ("battery", "flash", "snes1", "snes2"): ingest(FX.ids[k])
    n = 0
    def setUp(self):
        self.cs = FX.cs; self.base = os.path.join(_T, f"send-{self._testMethodName}"); os.makedirs(self.base, exist_ok=True)
        self.root = os.path.join(self.base, "console"); shutil.copytree(Send.root, self.root)   # each case on its own copy of the console,
        Send.n += 1; p = os.path.join(self.root, "console.json"); i = jl(p)   # as a console of its own (its own records)
        i["hwid"] = f"sim-08{Send.n:02d}"; jd(p, i); self.key = key_of(self.root); self.dev = dev_of(self.root)
    def settle(self, keys):
        """each game's save made the same on both sides, the console's, and recorded as their common save"""
        run, c, rows = self.compare([self.cs[k] for k in keys]); res = {}
        for k in keys: res.update(use_console(run, rows[self.cs[k]]))
        self.assertEqual(sorted(SY.commit(run, res)["recorded"]), sorted(self.cs[k] for k in keys))
    def compare(self, local, root=None, faults=None):
        r = read(root or self.root, faults); c = SY.compare(r["run"], states(local)); self.assertTrue(c["ok"], c); return r["run"], c, rows_of(c)
    def pc_active(self, cs): return states([cs])[cs]["active"]
    def ensure_pc(self, cs, tag, n):
        """this computer plays its own save of the game (the save to send)"""
        b = save(tag, n) if n != 524800 else flash(tag); m1("play", cs, b64=b64(b)); return b
    def review(self, run, rows, keys, operation="saves"):
        """the page's review: each selected game as the comparison showed it, and for a save the send replaces, the console's file kept
        here first (consoleKeep)"""
        picks = []
        for k in keys:
            cs = self.cs[k]; p = shown(rows[cs])
            b = SY.run_bytes(run, cs)
            if b is not None: p["kept"] = m1("keep", cs, b64=b64(b))["generation"]
            picks.append(p)
        r = SY.review_make(self.key, self.dev["model"], operation, run, picks); self.assertTrue(r["ok"], r)
        rec = SY.review_load(r["review"], r["digest"]); self.assertIsNotNone(rec); return r, rec
    def send(self, rec, root=None, **k):
        return SD.send(CI.FakeConsole(root or self.root, k.pop("faults", None)), self.dev, rec, **k)
    def pending(self, cs):
        """this computer's record of a send to this console whose outcome is not settled (None when there is none)"""
        j = SY._read_json(SY._send_path(self.key, cs)); return j if isinstance(j, dict) and j.get("state") == "sending" else None

    def test_30_an_add_and_a_replacement_each_read_back_then_the_same(self):
        cs = self.cs; old = save("snes1-console-old", 8192); put_save(self.root, cs["snes1"], old)
        self.settle(["snes1"])
        mine = self.ensure_pc(cs["snes1"], "snes1-mine", 8192); fl = self.ensure_pc(cs["flash"], "flash-mine", 524800)
        run, c, rows = self.compare([cs["snes1"], cs["flash"]])
        self.assertEqual((rows[cs["snes1"]]["status"], rows[cs["flash"]]["status"]), ("changed-pc", "only-pc"))
        r, rec = self.review(run, rows, ["snes1", "flash"])
        self.assertEqual({i["content_sha256"]: i["op"] for i in r["items"]}, {cs["snes1"]: "replace", cs["flash"]: "add"})
        self.assertEqual(r["bytes"], 8192 + 524800); self.assertEqual(r["peak"], 524800 + 524800, "the new flash save and its staging copy at most")
        kept = {i["content_sha256"]: i for i in rec["items"]}[cs["snes1"]]["kept"]; self.assertEqual(rdb(kept["path"]), old, "the replaced file kept on this computer first")
        before = tree(self.root); out = self.send(rec)
        self.assertTrue(out["ok"], out); self.assertEqual(sorted(out["sent"]), sorted([cs["snes1"], cs["flash"]]))
        self.assertEqual((console_save(self.root, cs["snes1"]), console_save(self.root, cs["flash"])), (mine, fl), "read back on the console")
        self.assertEqual(sorted(changes(before, tree(self.root))), sorted([f"var/lib/ccs/data/saves/{cs['flash']}/", f"var/lib/ccs/data/saves/{cs['flash']}/cart.sav", f"var/lib/ccs/data/saves/{cs['snes1']}/cart.sav"]),
                         "only the two saves (and the new save's own folder)")
        self.assertEqual(SY.send_leftovers(self.key, cs["snes1"]), [])
        run, c, rows = self.compare([cs["snes1"], cs["flash"]]); self.assertEqual({rows[x]["status"] for x in (cs["snes1"], cs["flash"])}, {"same"}, "recorded as the common save")
        self.assertIsNone(SY.review_load(r["review"], "0" * 64), "only the digest the person confirmed")

    def test_31_nothing_is_written_when_the_review_no_longer_holds(self):
        cs = self.cs; old = save("s1-old", 8192); put_save(self.root, cs["snes1"], old)
        self.settle(["snes1"]); self.ensure_pc(cs["snes1"], "s1-mine", 8192)
        self.ensure_pc(cs["battery"], "b-mine", 8192)
        def fresh():
            run, c, rows = self.compare([cs["snes1"], cs["battery"]]); return self.review(run, rows, ["snes1", "battery"])[1]
        def nothing(rec, why, root=None, **k):
            root = root or self.root; before = tree(root); out = self.send(rec, root=root, **k)
            self.assertFalse(out["ok"], (why, out)); self.assertEqual(changes(before, tree(root)), [], why); self.assertEqual(out["sent"], [], why); return out
        rec = fresh(); put_save(self.root, cs["snes1"], save("s1-played-on-console", 8192))
        out = nothing(rec, "the console's save changed"); self.assertEqual(out["results"][cs["snes1"]]["state"], "changed"); self.assertEqual(out["results"][cs["battery"]]["state"], "deferred")
        put_save(self.root, cs["snes1"], old)
        rec = fresh(); self.ensure_pc(cs["battery"], "b-mine-2", 8192)
        self.assertEqual(nothing(rec, "this computer's save changed")["results"][cs["battery"]]["state"], "stale-pc")
        rec = fresh(); kp = {i["content_sha256"]: i for i in rec["items"]}[cs["snes1"]]["kept"]["path"]; kb = rdb(kp); wrb(kp, b"\0" + kb[1:])
        self.assertEqual(nothing(rec, "the kept copy no longer matches")["results"][cs["snes1"]]["state"], "protect"); wrb(kp, kb)
        rec = fresh(); set_players(self.root, 1)
        self.assertEqual(nothing(rec, "the game player runs")["stopped"], "console-busy"); set_players(self.root, 0)
        rec = fresh(); other = os.path.join(self.base, "other"); shutil.copytree(self.root, other)
        p = os.path.join(other, "console.json"); i = jl(p); i["hwid"] = "sim-0902"; jd(p, i)
        self.assertEqual(nothing(rec, "another console answers", root=other)["stopped"], "other-console")
        rec = fresh(); hold = SS.hold_writer(SS.anchor(DATA, "data_folder"))
        try: self.assertEqual(nothing(rec, "this computer's saves are in use")["stopped"], "pc-busy")
        finally: hold.release()
        rec = fresh(); sd = os.path.join(self.root, "var", "lib", "ccs", "data", "saves")
        CI.FakeConsole(self.root).link("/var/lib/ccs/data/saves", "/var/lib/ccs/data/elsewhere")
        self.assertEqual({v["state"] for v in nothing(rec, "the saves folder is a link")["results"].values()}, {"unchecked"})
        os.remove(os.path.join(self.root, ".fake-links.json")); self.assertTrue(os.path.isdir(sd))
        rec = fresh(); copy = os.listdir(os.path.join(self.root, "var", "lib", "ccs", "games"))[0]
        pp = os.path.join(self.root, "var", "lib", "ccs", "games", copy, "play", FX.ids["battery"] + ".json"); pb = rdb(pp); wrb(pp, pb + b" ")
        out = nothing(rec, "a game no longer where it was reviewed"); self.assertEqual(out["results"][cs["battery"]]["state"], "not-eligible"); self.assertEqual(out["results"][cs["snes1"]]["state"], "deferred")
        wrb(pp, pb)
        rec = fresh(); out = self.send(rec, faults={"no_space_after": 0})
        self.assertEqual(out["results"][cs["snes1"]]["state"], "no-space"); self.assertEqual(out["sent"], [])
        self.assertEqual(console_save(self.root, cs["snes1"]), old, "nothing replaced")

    def test_32_an_answer_lost_before_the_commit_is_settled_by_the_next_read_never_sent_again(self):
        cs = self.cs; mine = self.ensure_pc(cs["snes2"], "s2-mine", 8192)
        run, c, rows = self.compare([cs["snes2"]]); self.assertEqual(rows[cs["snes2"]]["status"], "only-pc")
        r, rec = self.review(run, rows, ["snes2"]); out = self.send(rec, faults={"save_lost": "before"})
        self.assertEqual(out["results"][cs["snes2"]]["state"], "uncertain"); self.assertIsNone(console_save(self.root, cs["snes2"]), "not committed")
        self.assertEqual(len(SY.send_leftovers(self.key, cs["snes2"])), 1, "its staging copy may be on the console")
        run, c, rows = self.compare([cs["snes2"]]); self.assertEqual(rows[cs["snes2"]]["reconciled"], "not-sent")
        self.assertEqual((rows[cs["snes2"]]["status"], rows[cs["snes2"]]["action"]), ("only-pc", "offer"), "offered again, never sent by itself")
        self.assertIsNone(console_save(self.root, cs["snes2"]))
        r, rec = self.review(run, rows, ["snes2"]); fc = CI.FakeConsole(self.root); out = SD.send(fc, self.dev, rec)
        self.assertTrue(out["ok"], out); self.assertEqual(console_save(self.root, cs["snes2"]), mine)
        left = [w for w in fc.writes if ".ccs-sync-" in w]; self.assertEqual(len(left), 1, ("the earlier attempt's staging copy cleaned", fc.writes))
        self.assertEqual([n for n in os.listdir(os.path.dirname(save_path(self.root, cs["snes2"]))) if n != "cart.sav"], [], "nothing of either attempt left")

    def test_33_an_answer_lost_after_the_commit_then_play_here_is_kept_on_both_sides_and_asked_never_taken_as_agreement(self):
        cs = self.cs; k = cs["battery"]; mine = self.ensure_pc(k, "bat-mine", 8192)
        run, c, rows = self.compare([k]); r, rec = self.review(run, rows, ["battery"])
        out = self.send(rec, faults={"save_lost": "after"}); self.assertEqual(out["results"][k]["state"], "uncertain")
        self.assertEqual(console_save(self.root, k), mine, "committed on the console; its answer was lost")
        self.assertEqual(self.pending(k)["new"]["sha256"], sha(mine), "the send kept pending here, with what it sent")
        newer = self.ensure_pc(k, "bat-newer-here", 8192)   # played on this computer meanwhile
        for again in (False, True):   # the next read, and the one after it: the same, nothing settled by itself
            before = tree(self.root); run, c, rows = self.compare([k]); x = rows[k]
            self.assertEqual(changes(before, tree(self.root)), [], "settled by reading only: nothing sent again")
            self.assertEqual((x["reconciled"], x["status"], x["action"]), ("diverged", "different", "ask"), ("the console has the sent save, this computer a newer one: both kept, asked", again))
            self.assertNotIn("common", x, "never recorded as the common save")
            self.assertEqual(self.pc_active(k)["sha256"], sha(newer), "the newer save here stays the save in use")
            self.assertIsNotNone(self.pending(k), "still pending, with its protective copy and its review")
        # Use the Console's Save: the sent save becomes the save in use here, the newer one stays in Saved Progress; only now both agree
        self.assertIn(k, SY.commit(run, use_console(run, rows[k]))["recorded"]); self.assertIsNone(self.pending(k), "agreement on both sides ends the pending send")
        run, c, rows = self.compare([k]); self.assertEqual((rows[k]["status"], rows[k].get("common")), ("same", sha(mine)))
        self.assertIn(sha(newer), {g["sha256"] for g in states([k])[k]["generations"]}, "the newer save kept in Saved Progress")
        self.assertEqual(SY.send_leftovers(self.key, k), [])

    def test_34_a_third_save_after_a_lost_answer_is_kept_and_asked_about(self):
        cs = self.cs; old = save("s1-third-old", 8192); put_save(self.root, cs["snes1"], old)
        self.settle(["snes1"]); self.ensure_pc(cs["snes1"], "s1-third-mine", 8192)
        run, c, rows = self.compare([cs["snes1"]]); r, rec = self.review(run, rows, ["snes1"])
        self.send(rec, faults={"save_lost": "before"}); third = save("s1-third-console", 8192); put_save(self.root, cs["snes1"], third)
        run, c, rows = self.compare([cs["snes1"]]); x = rows[cs["snes1"]]
        self.assertEqual((x["reconciled"], x["status"], x["action"]), ("other", "changed-both", "ask"), "kept on both sides and asked, never taken over")
        self.assertEqual(console_save(self.root, cs["snes1"]), third)

    def test_35_no_saves_folder_yet_no_save_there_and_a_send_makes_no_saves_folder(self):
        cs = self.cs; sd = os.path.join(self.root, "var", "lib", "ccs", "data", "saves"); os.rmdir(sd)   # as an earlier installation left it
        mine = self.ensure_pc(cs["snes2"], "s2-no-folder", 8192)
        r = read(self.root); self.assertEqual({i["state"] for i in r["inv"]["items"]}, {"none"}, "no saves folder: no save of any game there")
        c = SY.compare(r["run"], states([cs["snes2"]])); rows = rows_of(c)
        self.assertEqual((rows[cs["snes2"]]["status"], rows[cs["snes2"]]["action"]), ("only-pc", "offer"), "never shown as a save that could not be checked")
        rr, rec = self.review(r["run"], rows, ["snes2"]); before = tree(self.root); out = self.send(rec)
        self.assertEqual(out["results"][cs["snes2"]], {"state": "unchecked", "why": "no-folder"}); self.assertEqual(out["sent"], [])
        self.assertEqual(changes(before, tree(self.root)), [], "no saves folder made by a send"); self.assertFalse(os.path.exists(sd))
        os.mkdir(sd)   # a game started on the console: the game player makes its saves folder
        run, c, rows = self.compare([cs["snes2"]]); rr, rec = self.review(run, rows, ["snes2"]); out = self.send(rec)
        self.assertTrue(out["ok"], out); self.assertEqual(console_save(self.root, cs["snes2"]), mine)

    def test_36_the_same_game_content_with_another_header_is_another_game_never_compared_reviewed_or_sent(self):
        """the console's copy runs the game's content with another header (no battery: its player keeps no cartridge save) while this
        computer has the battery version: two games of the same content, never one"""
        gid, cs = FX.ids["battery"], self.cs["battery"]; old = FX.files[gid]; alt = old[:6] + bytes([0]) + old[7:]
        self.assertEqual(sha(alt[16:]), sha(old[16:]), "the same content"); self.assertNotEqual(sha(alt), sha(old))
        p = os.path.join(FX.t, "battery-nrom.nes"); wrb(p, alt); was = FX.files[gid], FX.paths[gid]; FX.files[gid], FX.paths[gid] = alt, p
        try: out = FX.build([gid], "battery-nrom")
        finally: FX.files[gid], FX.paths[gid] = was
        root = FX.console("snes-usa", SNES, mod=False, out=out); key, dev = key_of(root), dev_of(root)
        self.ensure_pc(cs, "bat-collide-mine", 8192)
        here = SY.local_game(cs); self.assertIsNotNone(here)
        n8 = SY.cart_size(here, cs); n0 = SY.cart_size({"rom": p, "header_hex": "", "system": "nes"}, cs)   # (in this order: the second file's own)
        self.assertEqual((n8.get("cart_bytes"), n0.get("cart_bytes")), (8192, 0), "each file's own cartridge save size, never another file's of the same content")
        r = read(root); x = rows_of(SY.compare(r["run"], states([cs])))[cs]
        self.assertEqual((x["local"], x["status"], x["action"]), (False, "none", "none"), "not this computer's game: its save here is never offered")
        a = self.pc_active(cs); pick = {"content_sha256": cs, "pc": {"generation": a["generation"], "sha256": a["sha256"], "size": a["length"]}, "console": {"state": "none"}}
        rv = SY.review_make(key, dev["model"], "saves", r["run"], [pick])
        self.assertEqual((rv["ok"], rv["code"], [q["why"] for q in rv["problems"]]), (False, "nothing", ["pc-game"]), "a page that asks anyway: nothing to send")
        # a console save of that game: kept here apart, never brought into this computer's game of the same content
        put_save(root, cs, save("bat-collide-console", 8192)); r = read(root); x = rows_of(SY.compare(r["run"], states([cs])))[cs]
        self.assertEqual((x["local"], x["status"], x["action"]), (False, "only-console", "hold"))
        self.assertEqual([h for h in SY.held_ready(cs) if h["console"] == key], [], "and never offered for this computer's game")
        # proposed: a plan installing that version on a console, reviewed with this computer's battery version: refused; the plan of the
        # version this computer has: reviewed (the valid control)
        run, c, rows = self.compare([cs]); x = rows[cs]
        def place(pl):
            q = next(q for q in pl["placement"]["rows"] if q["id"] == gid); return {"home": bool(q.get("home")), "menu": q.get("menu") or None}
        pa, pb = FX.plan(SNES, False, out), FX.plan(SNES, False)
        ra = SY.review_make(self.key, self.dev["model"], "update", run, [shown(x, route=place(pa))], pa)
        self.assertEqual((ra["ok"], [q["why"] for q in ra["problems"]]), (False, ["pc-game"]), ra)
        rb = SY.review_make(self.key, self.dev["model"], "update", run, [shown(x, route=place(pb))], pb)
        self.assertTrue(rb["ok"], rb); self.assertEqual([i["op"] for i in rb["items"]], ["add"])

    def test_37_without_its_data_identity_no_save_on_the_console_is_this_players_kept_or_sent_into(self):
        cs = self.cs; k = cs["snes1"]; put_save(self.root, k, save("s1-noid-console", 8192)); mine = self.ensure_pc(k, "s1-noid-mine", 8192)
        idp = os.path.join(self.root, *SR.IDENTITY_FILE.strip("/").split("/")); idb = rdb(idp)
        run, c, rows = self.compare([k]); rr, rec = self.review(run, rows, ["snes1"])   # reviewed while the data folder had its identity
        os.remove(idp)
        try:
            r = read(self.root); self.assertEqual((r["inv"]["data"], r["inv"]["items"]), ("none", []), "no data identity: no save there is read as this game player's")
            self.assertTrue(r["inv"]["excluded"]); self.assertEqual({e["why"] for e in r["inv"]["excluded"]}, {"no-data"})
            self.assertEqual(SY.compare(r["run"], states([k]))["items"], [], "nothing compared, offered or brought in")
            self.assertEqual([h for h in SY.held_items(self.key) if h["content_sha256"] == k], [], "and nothing kept to bring in later")
            before = tree(self.root); out = self.send(rec)
            self.assertEqual((out["results"][k]["state"], out["sent"]), ("data", []), out); self.assertEqual(changes(before, tree(self.root)), [], "nothing written")
        finally: wrb(idp, idb)
        out = self.send(rec); self.assertTrue(out["ok"], out); self.assertEqual(console_save(self.root, k), mine, "its identity there again: the same review sends")

    def test_38_a_save_folder_of_another_owner_is_never_read_as_the_games_save_or_sent_into(self):
        cs = self.cs; k, n = cs["snes1"], cs["snes2"]; put_save(self.root, k, save("s1-owner-console", 8192)); self.ensure_pc(k, "s1-owner-mine", 8192)
        r = read(self.root, {"save_dir_owner": {k: 55}}); it = next(i for i in r["inv"]["items"] if i["content_sha256"] == k)
        self.assertEqual((it["state"], it.get("why")), ("unreadable", "owner"), "a save folder another user owns: its file is not the game's save")
        x = rows_of(SY.compare(r["run"], states([k])))[k]; self.assertEqual((x["status"], x["action"]), ("unchecked", "blocked"))
        run, c, rows = self.compare([k]); rr, rec = self.review(run, rows, ["snes1"])   # reviewed while the folder was root's alone
        before = tree(self.root); out = self.send(rec, faults={"save_dir_owner": {k: 55}})
        self.assertEqual((out["results"][k]["state"], out["sent"]), ("changed", []), out); self.assertEqual(changes(before, tree(self.root)), [], "nothing written into it")
        # a new game's save folder, made since the review by another user: nothing goes into it; the same folder root's alone: sent
        self.ensure_pc(n, "s2-owner-mine", 8192); run, c, rows = self.compare([n]); rr, rec = self.review(run, rows, ["snes2"])
        os.makedirs(os.path.dirname(save_path(self.root, n))); before = tree(self.root); out = self.send(rec, faults={"save_dir_owner": {n: 55}})
        self.assertEqual((out["results"][n]["state"], out["sent"]), ("changed", []), out); self.assertEqual(changes(before, tree(self.root)), [])
        out = self.send(rec); self.assertTrue(out["ok"], out); self.assertEqual(out["sent"], [n])

    def test_39_this_computers_save_whose_bytes_no_longer_match_its_record_is_never_compared_reviewed_or_recorded(self):
        cs = self.cs; k = cs["flash"]; b = flash("fl-stale")
        put_save(self.root, k, b); m1("play", k, b64=b64(b))   # the same save on both sides, no record of it yet
        view = states([k])   # the page's view of this computer's save in use
        r = read(self.root); x = rows_of(SY.compare(r["run"], view))[k]; self.assertEqual((x["status"], x["action"]), ("same", "none"))
        p = SY.pc_save(k)["save"]["path"]; good = rdb(p); wrb(p, b"\x00" + good[1:])   # its file changed under its unchanged record
        try:
            self.assertEqual(SY.commit(r["run"], {}), {"ok": True, "recorded": [], "unverified": [k]}, "the comparison made before: nothing recorded as common")
            r2 = read(self.root); x2 = rows_of(SY.compare(r2["run"], view))[k]
            self.assertEqual((x2["status"], x2["action"], x2.get("why")), ("unchecked", "blocked", "pc"), "never shown as the same save, offered or brought in")
            rv = SY.review_make(self.key, self.dev["model"], "saves", r2["run"], [shown(x)])
            self.assertEqual((rv["ok"], [q["why"] for q in rv["problems"]]), (False, ["pc"]), rv)
        finally: wrb(p, good)
        run, c, rows = self.compare([k]); self.assertEqual(rows[k]["status"], "same"); self.assertNotIn("common", rows[k], "nothing recorded meanwhile")
        self.assertEqual(SY.commit(run, {})["recorded"], [k]); run, c, rows = self.compare([k]); self.assertEqual(rows[k].get("common"), sha(b), "recorded once its bytes are its record's")

    def test_60_a_record_that_cannot_be_kept_here_leaves_the_send_pending_until_it_is_recorded(self):
        cs = self.cs; k = cs["snes2"]; mine = self.ensure_pc(k, "s2-unrecorded", 8192)
        run, c, rows = self.compare([k]); rr, rec = self.review(run, rows, ["snes2"])
        was = SY.record_save
        def refuse(*a, **kw): raise OSError(28, "No space left on device")
        SY.record_save = refuse
        try:
            out = self.send(rec); self.assertEqual(out["results"][k], {"state": "sent", "record": "pending"}, out)
            self.assertEqual(console_save(self.root, k), mine, "read back on the console"); self.assertEqual(self.pending(k)["new"]["sha256"], sha(mine), "kept pending here")
            run, c, rows = self.compare([k]); self.assertNotIn("reconciled", rows[k], "not recorded: still pending")
            self.assertEqual(SY.commit(run, {}), {"ok": True, "recorded": [], "unrecorded": [k]}); self.assertIsNotNone(self.pending(k))
        finally: SY.record_save = was
        run, c, rows = self.compare([k]); self.assertEqual((rows[k]["reconciled"], rows[k]["status"], rows[k].get("common")), ("converged", "same", sha(mine)))
        self.assertIsNone(self.pending(k), "ended once recorded"); self.assertEqual(SY.send_leftovers(self.key, k), [])

    def test_61_a_restore_or_its_try_again_makes_every_earlier_record_unused_and_one_that_cannot_changes_nothing(self):
        import studio_backup as SB
        from common import data_path
        cs = self.cs; k = cs["snes1"]; put_save(self.root, k, save("s1-restore-console", 8192)); self.settle(["snes1"])
        def played(tag):
            self.ensure_pc(k, tag, 8192); run, c, rows = self.compare([k]); return run, rows[k]
        run, x = played("s1-restore-1"); self.assertEqual(x["status"], "changed-pc", "the record is used")
        made = [sha(b"sync test restored game " + bytes([i])) for i in range(3)]   # made-up games (no game here): saved progress all the same
        def backup(g, b):   # a Full Studio Backup of this same data folder holding one game's cartridge save
            z = os.path.join(self.base, f"backup-{g[:8]}.ccs")
            with zipfile.ZipFile(z, "w") as f: f.writestr(f"progress/{g}/cart.sav", b)
            return z, {"data": {}, "progress": [f"progress/{g}/cart.sav"], "manifest": {}}
        try:
            z, info = backup(made[0], b"\xAB" * 8192); r = SB.restore(data_path, z, info); self.assertTrue(r.get("ok"), r)
            run, c, rows = self.compare([k]); self.assertEqual((rows[k]["status"], rows[k]["action"]), ("different", "ask"), "after a restore no record made before it is used")
            SY.commit(run, use_console(run, rows[k])); run, x = played("s1-restore-2"); self.assertEqual(x["status"], "changed-pc", "recorded again after it")
            # Try Again after a restore that stopped (studio_backup.recover): the same, before anything is put back
            tx = "20261226-000000-5a7e5a7e"; t = data_path("saves", made[1], "cart.sav"); os.makedirs(os.path.dirname(t)); wrb(t, b"\x11" * 8192)
            SB._journal_write(data_path, tx, [{"target": t, "action": "add", "label": "progress", "before": None, "after": sha(b"\x11" * 8192), "applied": True}], "rollback incomplete")
            r = SB.recover(data_path, tx); self.assertTrue(r.get("ok"), r)
            run, c, rows = self.compare([k]); self.assertEqual(rows[k]["status"], "different", "after Try Again no earlier record is used")
            SY.commit(run, use_console(run, rows[k])); run, x = played("s1-restore-3"); self.assertEqual(x["status"], "changed-pc")
            # a restore whose records cannot be made unused changes nothing, and the records stay as they were
            was = SY.invalidate_library
            def refuse(*a, **kw): raise OSError(28, "No space left on device")
            SY.invalidate_library = refuse
            try:
                z, info = backup(made[2], b"\xCD" * 8192); r = SB.restore(data_path, z, info)
                self.assertFalse(r.get("ok"), r); self.assertTrue(r.get("nothing_changed"), r); self.assertFalse(os.path.exists(data_path("saves", made[2], "cart.sav")), "nothing applied")
            finally: SY.invalidate_library = was
            run, x = played("s1-restore-4"); self.assertEqual(x["status"], "changed-pc")
        finally:
            for g in made: shutil.rmtree(data_path("saves", g), ignore_errors=True)

    def test_62_a_console_save_kept_here_is_offered_at_play_once_this_exact_game_is_here_again_and_no_other(self):
        import play
        import package_api as PA
        cs = self.cs; k = cs["snes2"]; g = SY.local_game(k, {}); self.assertIsNotNone(g); vid = g["vid"]
        files = PA._rom_candidates(vid, {}); self.assertIn(g["rom"], files)   # every file of this game here (its own copy and the file it came from)
        kept = save("s2-kept-console", 8192); put_save(self.root, k, kept); here = self.ensure_pc(k, "s2-kept-here", 8192)
        for f in files: os.replace(f, f + ".aside")   # this computer does not have the game's file now
        try:
            self.assertIsNone(SY.local_game(k, {}))
            run, c, rows = self.compare([k]); x = rows[k]
            self.assertEqual((x["local"], x["status"], x["action"]), (False, "only-console", "hold"), "kept here, never brought in by itself")
            self.assertEqual(play.held_for(vid)["held"], [], "nothing offered while the game is not here")
        finally:
            for f in files: os.replace(f + ".aside", f)
        it = next(i for i in SY.load_run(run)["items"] if i["content_sha256"] == k); w = SY.want_of(it)
        shutil.rmtree(self.root)   # the console gone: nothing more is read from it
        ask = _Asker(False); play.handle_post(ask, "/api/saves/held", {"id": vid}); self.assertEqual(ask.out[0], 403, "only the desktop application asks")
        ask = _Asker(True); play.handle_post(ask, "/api/saves/held", {"id": vid}); self.assertEqual(ask.out[0], 200, ask.out)
        h = [i for i in ask.out[1]["held"] if i["console"] == self.key]
        self.assertEqual([(i["sha256"], i["size"], base64.b64decode(i["b64"])) for i in h], [(sha(kept), 8192, kept)], "the kept save, exactly as the console had it")
        self.assertEqual(ask.out[1]["content_sha256"], k)
        done = {"console": self.key, "content_sha256": k, "sha256": sha(kept)}
        ask = _Asker(True); play.handle_post(ask, "/api/saves/held-done", done); self.assertEqual((ask.out[0], ask.out[1].get("code")), (409, "not-there"), "not in this computer's saved games yet: still kept")
        # Use the Console's Save (asked: this computer plays another save of the game): it becomes the save in use, the other is kept
        m1("add", k, b64=b64(kept), expect=active_pair(states([k])[k]))
        ask = _Asker(True); play.handle_post(ask, "/api/saves/held-done", done); self.assertEqual(ask.out, (200, {"ok": True}))
        self.assertEqual([i for i in play.held_for(vid)["held"] if i["console"] == self.key], [], "no longer kept apart")
        s2 = states([k])[k]; self.assertEqual(s2["active"]["sha256"], sha(kept)); self.assertIn(sha(here), {q["sha256"] for q in s2["generations"]}, "the save played here kept in Saved Progress")
        # never offered: a kept save of another size than this game's, or of a save folder no installed game named
        self.assertTrue(SY.hold(self.key, {"content_sha256": k, "system": "snes", "title": ""}, save("s2-short", 100), "missing", ident=w))
        self.assertTrue(SY.hold(self.key, {"content_sha256": k, "system": None, "title": ""}, save("s2-orphan", 8192), "orphan"))
        self.assertEqual([i for i in play.held_for(vid)["held"] if i["console"] == self.key], [])

    def older(self, gids): older_on(self.root, gids)

    def test_63_a_game_an_earlier_copy_of_the_game_player_opens_is_read_its_save_comes_here_and_nothing_is_sent_to_it_by_itself(self):
        cs = self.cs; k, n = cs["snes1"], cs["snes2"]
        put_save(self.root, n, save("s2-earlier-a", 8192)); self.settle(["snes2"])   # the same on both sides, recorded
        here = self.ensure_pc(k, "s1-earlier-mine", 8192)
        run, c, rows = self.compare([k]); self.assertEqual(rows[k]["action"], "offer"); self.assertNotIn("receives", rows[k], "the current game player: nothing to say")
        r, rec = self.review(run, rows, ["snes1"])
        self.older([FX.ids["snes1"], FX.ids["snes2"]])   # then an earlier copy's sessions in their place, recorded as installed
        g = SR.resolve(con(self.root), self.dev)["games"]
        self.assertEqual([x["sync"] for x in g[k]["routes"]], [False], "read as that copy's own, as its record says")
        before = tree(self.root); out = self.send(rec)
        self.assertFalse(out["ok"], out); self.assertEqual(out["results"][k], {"state": "not-eligible", "why": "player"}); self.assertEqual(out["sent"], [])
        self.assertEqual(changes(before, tree(self.root)), [], "nothing written")
        b2 = save("s2-earlier-b", 8192); put_save(self.root, n, b2)   # played on the console since
        run, c, rows = self.compare([k, n])
        self.assertEqual((rows[k]["status"], rows[k]["action"], rows[k].get("receives")), ("only-pc", "offer", False), "its decision as for any game, and that nothing goes to it by itself")
        self.assertEqual((rows[n]["status"], rows[n]["action"], rows[n].get("receives")), ("changed-console", "import", False), "its save still comes to this computer")
        r = SY.review_make(self.key, self.dev["model"], "saves", run, [shown(rows[k])])
        self.assertEqual((r["ok"], [x["why"] for x in r.get("problems") or []]), (False, ["player"]), "Sync Saves on its own sends nothing to it")
        self.assertEqual(SY.commit(run, page_bring_in(run, [rows[n]]))["recorded"], [n], "the console's save brought in and recorded")
        self.assertEqual(states([n])[n]["active"]["sha256"], sha(b2))
        # a valid conflict with that copy: Decide Later and Use the Console's Save are the person's to choose, as for any game
        theirs = save("s1-console-other", 8192); put_save(self.root, k, theirs)
        run, c, rows = self.compare([k]); x = rows[k]
        self.assertEqual((x["status"], x["action"], x["kind"], x.get("receives"), x["ask"]), ("different", "ask", "different", False, True), x)
        self.assertEqual(SY.commit(run, {k: {"done": "deferred"}})["recorded"], [k], "Decide Later: kept as asked")
        run, c, rows = self.compare([k]); x = rows[k]; self.assertEqual((x["action"], x["ask"]), ("ask", False), "not asked again about the same pair")
        before = tree(self.root); self.assertEqual(SY.commit(run, use_console(run, x))["recorded"], [k], "Use the Console's Save")
        s1 = states([k])[k]; self.assertEqual(s1["active"]["sha256"], sha(theirs)); self.assertIn(sha(here), {q["sha256"] for q in s1["generations"]}, "the save played here kept")
        self.assertEqual(changes(before, tree(self.root)), [], "nothing written to the console")
        run, c, rows = self.compare([k]); self.assertEqual((rows[k]["status"], rows[k]["action"]), ("same", "none"))
        # an installation or update that puts the game in the current game player: the writer sends only to the copy it verified, and only
        # where that copy is the current game player
        r0 = g[k]["routes"][0]; it = {"ident": SR.ident(r0), "planned": [{"route": r0["route"], "id": r0["id"]}]}
        self.assertTrue(SD._routes_live(it, {"routes": [dict(r0, sync=True)]}, r0["copy"]), "the copy it verified")
        self.assertFalse(SD._routes_live(it, {"routes": [dict(r0, sync=False)]}, r0["copy"]), "that copy still opens it with an earlier game player: not sent")
        self.assertFalse(SD._routes_live(it, {"routes": [dict(r0, sync=True), dict(r0, copy="0" * 16 + ".00000000", sync=False)]}, r0["copy"]), "and a route an earlier copy opens: not sent")

    def test_64_a_save_brought_in_replaces_only_the_save_shown_here(self):
        cs = self.cs; k = cs["snes2"]
        self.ensure_pc(k, "s2-shown-here", 8192); theirs = save("s2-shown-console", 8192); put_save(self.root, k, theirs)
        run, c, rows = self.compare([k]); x = rows[k]; self.assertEqual((x["action"], x["kind"]), ("ask", "different"))
        later = self.ensure_pc(k, "s2-played-since", 8192)   # played here after the question was shown: the same generation, other bytes
        st = states([k])[k]; self.assertEqual((st["active"]["generation"], st["active"]["sha256"]), (x["pc"]["generation"], sha(later)), "the same generation, its bytes changed in place")
        b = SY.run_bytes(run, k)
        r = model([{"op": "add", "content_sha256": k, "b64": b64(b), "expect": pc_pair(x)}])[0]
        self.assertEqual((r["ok"], r.get("code")), (False, "changed"), "the answer about the save shown does not replace a newer one")
        st = states([k])[k]; self.assertEqual(st["active"]["sha256"], sha(later), "the newer progress stays in use")
        self.assertEqual(SY.run_bytes(run, k), theirs, "the console's save kept with the read")
        r = model([{"op": "add", "content_sha256": k, "b64": b64(b), "expect": x["pc"]["generation"]}])[0]
        self.assertEqual((r["ok"], r.get("code")), (False, "changed"), "a generation alone does not name the save shown")
        run, c, rows = self.compare([k]); y = rows[k]
        self.assertEqual((y["action"], y["kind"], y["pc"]["sha256"], y["ask"]), ("ask", "different", sha(later), True), "compared again: asked as it is now")
        v = m1("add", k, b64=b64(SY.run_bytes(run, k)), expect=pc_pair(y)); self.assertIn(v["status"], ("added", "reused"), "the answer about the save shown now: taken")
        st = states([k])[k]; self.assertEqual(st["active"]["sha256"], sha(theirs))
        self.assertIn(sha(later), {q["sha256"] for q in st["generations"]}, "the progress played here is kept in Saved Progress")
        # a save shown that is not the one here: refused, whatever is in use
        r = model([{"op": "add", "content_sha256": cs["flash"], "b64": b64(flash("f-x")), "expect": {"generation": "g000001", "sha256": "0" * 64, "length": 524800}}])[0]
        self.assertEqual((r["ok"], r.get("code")), (False, "changed"), "a save shown that is not there")


# ---------------------------------------------------------------- the app's dispatcher, its worker in this process
class InProc:
    """a Popen-like worker: console_engine.worker.Worker.serve in a thread, its input and output over OS pipes"""
    def __init__(self, **kw):
        r1, w1 = os.pipe(); r2, w2 = os.pipe()
        self.stdin = io.TextIOWrapper(os.fdopen(w1, "wb"), encoding="utf-8", line_buffering=True); self.stdout = io.TextIOWrapper(os.fdopen(r2, "rb"), encoding="utf-8")
        self.stderr = io.StringIO(); inp = io.TextIOWrapper(os.fdopen(r1, "rb"), encoding="utf-8"); out = io.TextIOWrapper(os.fdopen(w2, "wb"), encoding="utf-8", line_buffering=True)
        w = Worker(out=out, **kw)
        def run():
            try: w.serve(inp)
            finally:
                try: out.close()
                except OSError: pass
        self.t = threading.Thread(target=run, daemon=True); self.t.start()
    def poll(self): return None if self.t.is_alive() else 0
    def wait(self, timeout=None):
        self.t.join(timeout)
        if self.t.is_alive(): raise subprocess.TimeoutExpired("in-process worker", timeout)
        return 0
    def kill(self): pass

class Clock:
    def __init__(self): self.t = 1_000_000.0
    def __call__(self): return self.t

class ConsoleOnUsb(CI.FakeConsole):
    """the stand-in as the dispatcher sees a console on its USB cable: not marked simulated, so the console tiers, the review the person saw
    and the worker's admission all apply (the admission each session gets is kept here); its files are still the disposable folder's"""
    simulated = False; calls: list = []
    def identity(self, fresh: bool = False) -> dict: return {k: v for k, v in super().identity(fresh).items() if k != "simulated"}
    def call(self, cmd, a): ConsoleOnUsb.calls.append((cmd, dict(a))); return {"ok": True}

@NEEDS
class Dispatch(unittest.TestCase):
    """Sync Saves through the app's own dispatcher, the console runs, the worker (in process), the one-use confirmations and the backup
    admission's request (answered here: its own validation is the console engine's save-sync group)"""
    @classmethod
    def setUpClass(cls):
        for k in ("battery", "flash", "snes1", "snes2"): ingest(FX.ids[k])
        cls.small = FX.build([FX.ids[k] for k in ("battery", "flash", "plain", "snes1")], "mod-small")   # the collection before a game was added
    def setUp(self):
        self.cs = FX.cs; self.pkg = FX.out; self.root = None; self.faults = {}; self.admitted = []; self.refuse = None; ConsoleOnUsb.calls = []; self.cls = ConsoleOnUsb
        def factory(tier, pkg): return self.cls(self.root, dict(self.faults))
        def spawn(): return InProc(root=console_runs.ROOT, console_package=self.pkg, console_factory=factory, allowed=lambda t: True)
        def admit(hwid, op, subject, saves=None):
            self.admitted.append({"hwid": hwid, "op": op, "subject": subject, "saves": saves}); return self.refuse or {"ok": True, "ticket": secrets.token_hex(16)}
        self.clock = Clock()
        self.d = console_home.Dispatcher(allowed=lambda t: True, confirmations=CC.Confirmations(allowed=lambda t: True, clock=self.clock), clock=self.clock, spawn=spawn, admit=admit,
                                         tasks=__import__("console_tasks"))
    def own(self, root, hwid):
        """a copy of an installed stand-in, as a console of its own"""
        d = os.path.join(_T, f"disp-{self._testMethodName}-{hwid}"); shutil.copytree(root, d); p = os.path.join(d, "console.json"); i = jl(p); i["hwid"] = hwid; jd(p, i)
        CN.note(key_of(d), dev_of(d)["model"]); return d
    def post(self, op, **body): return self.d.post(op, body)
    def wait(self, rid, timeout=300):
        end = time.time() + timeout
        while time.time() < end:
            p = console_runs.poll(rid, 0)
            if p and p["done"]: return p
            time.sleep(0.05)
        self.fail(f"run {rid} did not finish")
    def op(self, op, **body):
        code, r = self.post(op, **body); self.assertEqual(code, 200, (op, r)); p = self.wait(r["run"])
        self.assertEqual(p["result"]["event"], "result", (op, p["result"])); return p["result"]["result"]
    def look(self):
        """a person's request to look at the console (View Connected Console, Check Again): its saves read too"""
        r = self.op("inspect", saves=True); self.assertTrue(r["ok"], r); self.assertTrue(r["saves"]["ok"], r["saves"]); return r["saves"]["run"]
    def compare(self, run, local):
        code, c = self.post("saves-compare", run=run, pc=states(local)); self.assertEqual(code, 200, c); return rows_of(c)
    def console_bytes(self, run, cs) -> bytes:
        code, b = self.post("saves-bytes", run=run, content_sha256=cs); self.assertEqual(code, 200, b); return base64.b64decode(b["b64"])
    def use_console(self, run, rows, keys):
        """Use the Console's Save (the page: its bytes become the save in use here, then the results are recorded)"""
        res = {}
        for k in keys:
            r = rows[self.cs[k]]; v = m1("add", r["content_sha256"], b64=b64(self.console_bytes(run, r["content_sha256"])), expect=pc_pair(r))
            res[r["content_sha256"]] = {"done": v["status"], "generation": v["generation"], "sha256": v["sha256"]}
        code, c = self.post("saves-commit", run=run, results=res); self.assertEqual(code, 200, c)
    def picks(self, run, keys, replace=(), rows=None, plan=None):
        """the selected saves as the screen showed them: each one's save in use here and the console's file (rows: the comparison; a game it
        does not list has none there), and on a plan's review where the plan places it; each one the send replaces kept on this computer
        first (the page's consoleKeep of the bytes the read found)"""
        st = states([self.cs[k] for k in keys]); place = {str(r.get("id")): r for r in (((plan or {}).get("placement") or {}).get("rows") or [])}
        out = []
        for k in keys:
            cs = self.cs[k]; row = (rows or {}).get(cs); a = (st.get(cs) or {}).get("active")
            x = shown(row) if row else {"content_sha256": cs, "pc": {"generation": a["generation"], "sha256": a["sha256"], "size": a["length"]} if a else None, "console": {"state": "none"}}
            if plan is not None: q = place.get(FX.ids[k]) or {}; x["route"] = {"home": bool(q.get("home")), "menu": q.get("menu") or None}
            if k in replace: x["kept"] = m1("keep", cs, b64=b64(self.console_bytes(run, cs)))["generation"]
            out.append(x)
        return out
    def fresh(self, profile, hwid):
        """a console as it comes to this program: hakchi set up, nothing of Classic Cart Studio on it yet"""
        d = os.path.join(_T, f"disp-{self._testMethodName}-{hwid}"); CI.make_stand_in(d, profile)
        p = os.path.join(d, "console.json"); i = jl(p); i["hwid"] = hwid; jd(p, i); CN.note(key_of(d), dev_of(d)["model"]); return d
    def play_here(self, k, tag, n=8192): b = save(tag, n); m1("play", self.cs[k], b64=b64(b)); return b

    def test_40_send_selected_saves_on_an_otherwise_unchanged_ccs_home(self):
        cs = self.cs; self.root = a = self.own(FX.console("hakchi-ready", NES), "sim-0940"); ka = key_of(a)
        old = save("d-snes1-console", 8192); put_save(a, cs["snes1"], old); other = save("d-snes2-console", 8192); put_save(a, cs["snes2"], other)
        before = tree(a); run = self.look(); self.assertEqual(changes(before, tree(a)), [], "reading the saves changes nothing on the console")
        rows = self.compare(run, [cs["snes1"]]); self.use_console(run, rows, ["snes1"])
        mine = self.play_here("snes1", "d-snes1-mine"); bat = self.play_here("battery", "d-battery-mine"); self.play_here("flash", "d-flash-not-sent", 524800)
        self.play_here("snes2", "d-snes2-here")
        run = self.look(); rows = self.compare(run, [cs[k] for k in ("snes1", "battery", "flash", "snes2")])
        self.assertEqual({k: rows[cs[k]]["status"] for k in ("snes1", "battery", "flash")}, {"snes1": "changed-pc", "battery": "only-pc", "flash": "only-pc"})
        self.assertEqual(rows[cs["snes2"]]["action"], "ask", "a different save on each side: asked, never sent by itself")
        code, rv = self.post("saves-review", run=run, operation="saves", picks=self.picks(run, ["snes1", "battery"], replace=("snes1",), rows=rows))
        self.assertEqual(code, 200, rv); self.assertEqual({i["content_sha256"]: i["op"] for i in rv["items"]}, {cs["snes1"]: "replace", cs["battery"]: "add"})
        rec = SY.review_load(rv["review"], rv["digest"]); kept = {i["content_sha256"]: i for i in rec["items"]}[cs["snes1"]]["kept"]
        self.assertEqual(rdb(kept["path"]), old, "the save the send replaces, kept on this computer before anything is sent")
        send = {"review": rv["review"], "digest": rv["digest"]}
        def confirm(digest):
            code, r = self.post("confirm", operation="saves", digest=digest); self.assertEqual(code, 200, r); return r["confirmation"]
        def refused(code_want, why, **body):
            t0 = tree(a); n0 = len(ConsoleOnUsb.calls); code, r = self.post("saves", **body)
            self.assertIn(code, code_want if isinstance(code_want, tuple) else (code_want,), (why, r)); self.assertEqual(changes(t0, tree(a)), [], why); self.assertEqual(len(ConsoleOnUsb.calls), n0, ("no session admitted", why)); return r
        # nothing written: another set's confirmation, a review changed after it was made, the saved games in use, no admitting backup
        refused(403, "a confirmation of another set of saves", confirmation=confirm("1" * 64), **send)
        refused(409, "a review changed after it was made", confirmation=confirm(rv["digest"]), review=rv["review"], digest="2" * 64)
        hold = SS.hold_writer(SS.anchor(DATA, "data_folder"))
        try: self.assertEqual(refused(409, "this computer's saved games in use", confirmation=confirm(rv["digest"]), **send)["code"], "pc-busy")
        finally: hold.release()
        self.refuse = {"ok": False, "code": "backup-required", "text": "No backup admits this change."}
        self.assertEqual(refused(409, "no backup that admits it", confirmation=confirm(rv["digest"]), **send)["code"], "backup-required"); self.refuse = None
        # another console checked since: the review was made for the first one
        self.root = b = self.own(FX.console("hakchi-ready", NES), "sim-0941"); self.look(); tok = confirm(rv["digest"])
        self.assertEqual(refused(409, "another console checked", confirmation=tok, **send)["code"], "review-saves"); self.assertEqual(console_save(b, cs["snes1"]), None)
        # the reviewed console again: confirmed, admitted for exactly this set, sent and read back
        self.root = a; self.look(); n = len(self.admitted); t0 = tree(a); tok = confirm(rv["digest"])
        out = self.op("saves", confirmation=tok, **send)
        self.assertEqual(out["result"], "saves-sent", out); self.assertEqual(sorted(out["saves"]["sent"]), sorted([cs["snes1"], cs["battery"]]))
        adm = self.admitted[n:]; self.assertEqual([(x["op"], x["subject"]) for x in adm], [("save-sync", rec["set_digest"])]); self.assertEqual(adm[0]["saves"], SY.save_set(rec))
        self.assertEqual({k: v for k, v in [c for c in ConsoleOnUsb.calls if c[0] == "admit"][-1][1].items() if k != "ticket"}, {"operation": "save-sync", "subject": rec["set_digest"]},
                         "the worker's session admitted for that set only")
        self.assertEqual((console_save(a, cs["snes1"]), console_save(a, cs["battery"])), (mine, bat))
        self.assertEqual(sorted(changes(t0, tree(a))), sorted([f"var/lib/ccs/data/saves/{cs['battery']}/", f"var/lib/ccs/data/saves/{cs['battery']}/cart.sav", f"var/lib/ccs/data/saves/{cs['snes1']}/cart.sav"]),
                         "only the two selected saves (and the new one's own folder)")
        self.assertEqual((console_save(a, cs["snes2"]), console_save(a, cs["flash"])), (other, None), "a save not chosen and one not selected left as they are")
        self.assertIn(sha(old), {g["sha256"] for g in states([cs["snes1"]])[cs["snes1"]]["generations"]}, "the replaced save in Saved Progress")
        # never sent twice: the confirmation is used, and the console was changed since it was checked
        refused((403, 409), "the same confirmation again", confirmation=tok, **send)
        code, r = self.post("confirm", operation="saves", digest=rv["digest"]); self.assertEqual((code, r.get("code")), (409, "check-console"), r)
        run = self.look(); rows = self.compare(run, [cs["snes1"], cs["battery"]]); self.assertEqual({rows[cs[k]]["status"] for k in ("snes1", "battery")}, {"same"})
        self.assertEqual(SY.send_leftovers(ka, cs["snes1"]), [])

    def test_42_a_first_installation_sends_the_reviewed_saves_once_it_is_verified_and_none_where_no_game_runs(self):
        cs = self.cs; mine = {k: self.play_here(k, f"f-{k}-mine") for k in ("battery", "snes1")}
        class LateGames(ConsoleOnUsb):   # the console's program never answers when the Hakchi games are put in its menu
            def collections(self, command, stage=None):
                if command == "apply": raise ConnectionError("connection-lost: the answer to the console program's apply was lost")
                return super().collections(command, stage)
        def first(hwid, cls):
            self.cls = cls; self.root = root = self.fresh("snes-usa", hwid)
            run = self.look(); self.assertEqual(SY.load_run(run)["items"], [], "nothing of Classic Cart Studio on it yet: no save there, as its read proved")
            self.assertEqual(self.compare(run, [cs["battery"], cs["snes1"]]), {}, "nothing to compare")
            code, pl = self.post("plan", mod=False, hakchi_games=True, model=SNES); self.assertEqual(code, 200, pl); h = pl["result"]["hash"]
            chk = self.op("check", plan_hash=h); reviewed = (chk.get("auto_shutdown") or {}).get("token"); self.assertTrue(reviewed, chk)
            code, rv = self.post("saves-review", run=run, operation="install", plan_hash=h, picks=self.picks(run, ["battery", "snes1"], plan=pl["result"]))
            self.assertEqual(code, 200, rv); self.assertEqual({i["content_sha256"]: i["op"] for i in rv["items"]}, {cs["battery"]: "add", cs["snes1"]: "add"})
            sv = {"review": rv["review"], "digest": rv["digest"]}
            code, cf = self.post("confirm", operation="install", plan_hash=h, reviewed=reviewed, saves=sv); self.assertEqual(code, 200, cf)
            return root, self.op("install", plan_hash=h, confirmation=cf["confirmation"], reviewed=reviewed, saves=sv)
        root, out = first("sim-0942", ConsoleOnUsb)
        self.assertEqual(out["result"], "installed", out); self.assertTrue(out["saves"]["ok"], out["saves"])
        self.assertEqual(sorted(out["saves"]["sent"]), sorted([cs["battery"], cs["snes1"]]))
        self.assertEqual({k: console_save(root, cs[k]) for k in mine}, mine, "read back on the console")
        run = self.look(); rows = self.compare(run, [cs["battery"], cs["snes1"]]); self.assertEqual({rows[cs[k]]["status"] for k in mine}, {"same"})
        # the same first installation where the Hakchi games could not be put in the console's menu: installed but not complete, and no game
        # runs where the plan placed it, so no save is sent (each one said so)
        root, out = first("sim-0943", LateGames)
        self.assertEqual((out["result"], out["ok"]), ("incomplete", False), out)
        self.assertEqual((out["saves"]["sent"], {v["state"] for v in out["saves"]["results"].values()}), ([], {"not-eligible"}), out["saves"])
        self.assertEqual({k: console_save(root, cs[k]) for k in mine}, {k: None for k in mine}, "nothing sent where no game runs")

    def test_43_only_the_newest_read_of_the_consoles_saves_is_acted_on(self):
        cs = self.cs; self.root = self.own(FX.console("hakchi-ready", NES), "sim-0944"); put_save(self.root, cs["snes1"], save("n-snes1-console", 8192))
        def refused(run, why):   # no comparison, no save's bytes to bring in, no record of a common save, no review
            for op, body in (("saves-compare", {"pc": states([cs["snes1"]])}), ("saves-bytes", {"content_sha256": cs["snes1"]}), ("saves-commit", {"results": {}}),
                             ("saves-review", {"operation": "saves", "picks": []})):
                code, r = self.post(op, run=run, **body); self.assertEqual((code, r.get("code")), (409, "check-console"), (op, why, r))
        r1 = self.look(); r2 = self.look(); refused(r1, "an earlier read of the same console"); self.assertIn(cs["snes1"], self.compare(r2, [cs["snes1"]]))
        code, r = self.post("inspect", saves=True); self.assertEqual(code, 200, r)
        refused(r2, "a newer read started: the one before it ends at once")
        p = self.wait(r["run"]); self.assertEqual(p["result"]["event"], "result", p["result"]); r3 = p["result"]["result"]["saves"]["run"]
        refused(r2, "and stays ended once the newer one is done"); self.assertIn(cs["snes1"], self.compare(r3, [cs["snes1"]]))
        self.op("inspect"); self.assertIn(cs["snes1"], self.compare(r3, [cs["snes1"]]), "a check of the same console that reads no saves keeps the read")
        self.root = self.own(FX.console("hakchi-ready", NES), "sim-0945"); self.op("inspect"); refused(r3, "another console checked since")

    def nickname(self, key, name):
        """the console's name here, as Rename Console keeps it (the engine's list)"""
        d, ok = BT.settings_read(); self.assertTrue(ok); es = d.get("console_names") or []
        for e in es:
            if e.get("key") == key: e["name"] = name
        self.assertTrue(any(e.get("key") == key for e in es)); d["console_names"] = es; BT._write_settings(d)
    def clean(self, parts: dict, marks: list, what: str):
        """no marker (any case) in any part's name or bytes"""
        for n, b in parts.items():
            t = (n + "\n" + bytes(b).decode("latin1")).lower()
            for m in marks: self.assertNotIn(m.lower(), t, f"{what}: {n}")

    def test_44_an_earlier_game_player_receives_a_save_only_through_a_reviewed_update_that_replaces_it(self):
        cs = self.cs; self.root = a = self.own(FX.console("hakchi-ready", NES, out=Dispatch.small), "sim-0946")
        old = save("e-snes1-console", 8192); put_save(a, cs["snes1"], old)
        run = self.look(); rows = self.compare(run, [cs["snes1"]]); self.use_console(run, rows, ["snes1"])
        older_on(a, [FX.ids["snes1"]])   # the console's copy opens it with an earlier game player
        mine = self.play_here("snes1", "e-snes1-mine")
        run = self.look(); rows = self.compare(run, [cs["snes1"]]); x = rows[cs["snes1"]]
        self.assertEqual((x["status"], x["action"], x.get("receives")), ("changed-pc", "offer", False), x)
        t0 = tree(a); code, rv = self.post("saves-review", run=run, operation="saves", picks=self.picks(run, ["snes1"], replace=("snes1",), rows=rows))
        self.assertEqual((code, [p["why"] for p in rv.get("problems") or []]), (409, ["player"]), rv); self.assertEqual(changes(t0, tree(a)), [], "nothing sent by itself")
        self.pkg = FX.out   # the update: the collection in the current game player
        code, pl = self.post("plan", mod=True, hakchi_games=True, model=NES); self.assertEqual(code, 200, pl); h = pl["result"]["hash"]
        chk = self.op("check", plan_hash=h); reviewed = (chk.get("auto_shutdown") or {}).get("token"); self.assertTrue(reviewed, chk)
        code, rv = self.post("saves-review", run=run, operation="update", plan_hash=h, picks=self.picks(run, ["snes1"], replace=("snes1",), rows=rows, plan=pl["result"]))
        self.assertEqual(code, 200, rv); self.assertEqual({i["content_sha256"]: i["op"] for i in rv["items"]}, {cs["snes1"]: "replace"})
        sv = {"review": rv["review"], "digest": rv["digest"]}
        code, cf = self.post("confirm", operation="update", plan_hash=h, reviewed=reviewed, saves=sv); self.assertEqual(code, 200, cf)
        out = self.op("update", plan_hash=h, confirmation=cf["confirmation"], reviewed=reviewed, saves=sv)
        self.assertEqual(out["result"], "installed", out); self.assertTrue(out["saves"]["ok"], out["saves"]); self.assertEqual(out["saves"]["sent"], [cs["snes1"]])
        self.assertEqual(console_save(a, cs["snes1"]), mine, "sent once the copy it verified opens it with the current game player")
        g = SR.resolve(con(a), dev_of(a))["games"]; self.assertEqual({x["sync"] for x in g[cs["snes1"]]["routes"]}, {True}, "the copy the update made")
        self.assertIn(sha(old), {q["sha256"] for q in states([cs["snes1"]])[cs["snes1"]]["generations"]}, "the replaced save in Saved Progress")

    def test_41_an_update_that_adds_a_game_sends_its_saves_once_the_installation_is_verified(self):
        DEVICE, NICK = "FAKE-DEVICE-7c41e2", "Nickname-Cobalt-Lantern-58"   # made up: the console's identifier and its name here
        cs = self.cs; self.root = a = self.own(FX.console("hakchi-ready", NES, out=Dispatch.small), DEVICE); ka = key_of(a); self.nickname(ka, NICK)
        old = save("u-snes1-console", 8192); put_save(a, cs["snes1"], old)
        run = self.look(); rows = self.compare(run, [cs["snes1"]]); self.use_console(run, rows, ["snes1"])
        mine = self.play_here("snes1", "u-snes1-mine"); new = self.play_here("snes2", "u-snes2-mine")
        run = self.look(); rows = self.compare(run, [cs["snes1"], cs["snes2"]]); self.assertNotIn(cs["snes2"], rows, "not on the console yet")
        self.pkg = FX.out   # the collection with the added game
        code, pl = self.post("plan", mod=True, hakchi_games=True, model=NES); self.assertEqual(code, 200, pl); h = pl["result"]["hash"]
        chk = self.op("check", plan_hash=h); reviewed = (chk.get("auto_shutdown") or {}).get("token"); self.assertTrue(reviewed, chk)
        code, rv = self.post("saves-review", run=run, operation="update", plan_hash=h, picks=self.picks(run, ["snes1", "snes2"], replace=("snes1",), rows=rows, plan=pl["result"]))
        self.assertEqual(code, 200, rv); self.assertEqual({i["content_sha256"]: i["op"] for i in rv["items"]}, {cs["snes1"]: "replace", cs["snes2"]: "add"})
        sv = {"review": rv["review"], "digest": rv["digest"]}; rec = SY.review_load(rv["review"], rv["digest"])
        code, cf = self.post("confirm", operation="update", plan_hash=h, reviewed=reviewed, saves=sv); self.assertEqual(code, 200, cf)
        n = len(self.admitted); out = self.op("update", plan_hash=h, confirmation=cf["confirmation"], reviewed=reviewed, saves=sv)
        self.assertEqual(out["result"], "installed", out); self.assertTrue(out["saves"]["ok"], out["saves"])
        self.assertEqual(sorted(out["saves"]["sent"]), sorted([cs["snes1"], cs["snes2"]]))
        adm = self.admitted[n:]; self.assertEqual([(x["op"], x["subject"]) for x in adm], [("update", h)]); self.assertEqual(adm[0]["saves"], SY.save_set(rec), "the update's admission binds the set too")
        self.assertEqual((console_save(a, cs["snes1"]), console_save(a, cs["snes2"])), (mine, new), "read back on the console")
        cur = con(a).read(CI.POINTER, 64).decode().strip(); self.assertEqual(cur, out["copy"], "into the copy the update made")
        g = SR.resolve(con(a), dev_of(a))["games"]; self.assertIn(cs["snes2"], g)
        run = self.look(); rows = self.compare(run, [cs["snes1"], cs["snes2"]]); self.assertEqual({rows[cs[k]]["status"] for k in ("snes1", "snes2")}, {"same"})
        # nothing local leaves this computer: the console's identifier, its key, its name here, this computer's folders, the kept copy's place
        import saves_transfer as ST, studio_backup as SB, console_tasks as CT
        from common import data_path
        kept = {i["content_sha256"]: i for i in rec["items"]}[cs["snes1"]]["kept"]["path"]
        marks = [DEVICE, NICK, PLACE, ka, rec["id"], os.path.basename(kept)]
        d = os.path.join(_T, "out"); os.makedirs(d, exist_ok=True)
        r = ST.export(data_path, os.path.join(d, "saves.zip")); self.assertTrue(r["ok"], r)
        with zipfile.ZipFile(os.path.join(d, "saves.zip")) as z: members = {i.filename: z.read(i) for i in z.infolist()}
        self.clean(members, marks, "a Game Saves file")
        man = json.loads(members[ST.MANIFEST]); known = {x["content_sha256"] for x in man["games"]} | {sha(b) for n, b in members.items() if n != ST.MANIFEST}
        for h in __import__("re").findall(r"[0-9a-f]{64}", json.dumps(man)): self.assertIn(h, known, "a 64-hex value in a Game Saves file that is no game and no file in it")
        self.assertEqual(members[f"saves/{cs['snes1']}/cart.sav"], mine, "the save in use, as sent")
        fields, extra = SB.app_parts(data_path, [])
        parts = {"studio.json": json.dumps(fields).encode()} | {n: (src if isinstance(src, (bytes, bytearray)) else rdb(src)) for n, k2, src in extra}
        self.clean(parts, marks, "a Full Studio Backup"); self.assertFalse(any("save-sync" in n or n.startswith("console/") for n in parts), "no console record in a backup")
        tid = next(t["id"] for t in CT.listing() if t["operation"] == "update"); CT.export(tid, os.path.join(d, "task.txt"))
        self.clean({"task.txt": rdb(os.path.join(d, "task.txt"))}, marks, "saved Task Details")
        lib = {os.path.relpath(os.path.join(r2, f), DATA): rdb(os.path.join(r2, f)) for r2, _, fs in os.walk(os.path.join(DATA, "games")) for f in fs}
        self.assertTrue(lib); self.clean(lib, [DEVICE, NICK, ka], "this computer's saved games (Saved Progress)")
        sy = {os.path.relpath(os.path.join(r2, f), DATA): rdb(os.path.join(r2, f)) for r2, _, fs in os.walk(os.path.join(DATA, "console", "save-sync")) for f in fs}
        self.assertTrue(sy); self.clean(sy, [DEVICE, NICK], "the console's records here (by its key only)")



class _Asker:   # a request to the backend's play routes: from the desktop application or not
    def __init__(self, desktop): self.desktop = desktop; self.out = None
    def _bearer(self): return {"desktop": True} if self.desktop else None
    def _json(self, code, body): self.out = (code, body)

class Library(unittest.TestCase):
    """the saved games for one Sync Saves task (play.lib_open, lib_store, lib_close; POST /api/saves/library/open, store, close): only the
    desktop application asks; one at a time; refused while a game is open; this data folder's one writer held from its open to its close
    or its end after LIB_IDLE seconds without a request, so the dispatcher refuses a send and no game starts meanwhile; nothing served to
    another session"""
    def test_50_one_lifetime_holding_this_computers_saved_games(self):
        import play
        busy = [False]; was = play.player_busy; play.player_busy = lambda: busy[0]   # (a game in the player: told, not looked at on this computer)
        try:
            self.assertFalse(play.lib_active()); self.assertFalse(SS.writer_busy(DATA))
            h = _Asker(False); play.handle_post(h, "/api/saves/library/open", {"purpose": "sync"})
            self.assertEqual(h.out[0], 403); self.assertFalse(play.lib_active()); self.assertFalse(SS.writer_busy(DATA))   # not the desktop application
            self.assertEqual(play.lib_open("play")["code"], "purpose")
            busy[0] = True; r = play.lib_open("sync"); busy[0] = False
            self.assertEqual((r["ok"], r["code"]), (False, "game-open")); self.assertFalse(SS.writer_busy(DATA))
            h = _Asker(True); play.handle_post(h, "/api/saves/library/open", {"purpose": "sync"}); code, a = h.out
            self.assertEqual(code, 200, a); self.assertEqual(a["ttl_ms"], play.LIB_IDLE * 1000); sid = a["session"]
            self.assertRegex(sid, r"^[0-9a-f]{32}$")
            self.assertTrue(play.lib_active()); self.assertTrue(SS.writer_busy(DATA)); self.assertTrue(console_home.Dispatcher._pc_saves_busy())
            r = play.lib_open("sync"); self.assertEqual((r["ok"], r["code"]), (False, "busy"))   # one at a time
            r = play._start_window("A made-up game", os.path.join(_T, "none.nes"))   # no game starts meanwhile (refused before any program is looked for)
            self.assertEqual((r["ok"], r.get("busy"), r["error"]), (False, True, play.T("studio.save_store.app_s_saved_games_use_now")))
            for other in ("0" * 32, None, sid.upper()): self.assertTrue(play.lib_store(other, {"op": "list"}).get("ended"), other)   # another session: nothing
            got = play.lib_store(sid, {"op": "list"}); self.assertTrue(got["ok"], got); self.assertIsInstance(got["value"], list)
            self.assertTrue(play.lib_store(sid, {"op": "limits"})["ok"]); self.assertFalse(play.lib_store(sid, {"op": "rename"})["ok"])
            self.assertEqual(play.lib_close("0" * 32), {"ok": True}); self.assertTrue(play.lib_active()); self.assertTrue(SS.writer_busy(DATA))
            h = _Asker(True); play.handle_post(h, "/api/saves/library/close", {"session": sid}); self.assertEqual(h.out, (200, {"ok": True}))
            self.assertFalse(play.lib_active()); self.assertFalse(SS.writer_busy(DATA)); self.assertTrue(play.lib_store(sid, {"op": "list"}).get("ended"))
            self.assertFalse(console_home.Dispatcher._pc_saves_busy())
            b = play.lib_open("sync"); self.assertTrue(b["ok"], b); self.assertNotEqual(b["session"], sid); self.assertTrue(SS.writer_busy(DATA))
            with play.LIB.lock: play.LIB.last -= play.LIB_IDLE + 1   # nobody asked for LIB_IDLE seconds: it ends by itself
            self.assertFalse(play.lib_active()); self.assertFalse(SS.writer_busy(DATA)); self.assertTrue(play.lib_store(b["session"], {"op": "list"}).get("ended"))
        finally:
            play.player_busy = was
            with play.LIB.lock: play._lib_end()


if __name__ == "__main__":
    unittest.main(verbosity=2)
