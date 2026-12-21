r"""Super NES game files and their saves in Classic Cart Studio for Windows. Synthetic files only, made here (test_ccs_package.make_snes:
filler bytes with a structurally plausible cartridge header, no program, nobody's game); every record is written to a scratch folder.
  rules       studio_backup's save rules are the game player's own (gp.h, gp_save.c) for both cores; the browser's full backup and the
              player page's engine.json carry the same core versions
  personal    a Super NES file added as one of this computer's own games, without and with a copier header: recorded with its game system
              and a title from its file name only; a file whose bytes are a Super NES Game Library version is kept as that version; a game
              of one system never replaces a game of the other
  package     a .ccs package with an NES and a Super NES game: written, read back and imported; package_api finds both files; an NES
              package's records are as before
  saves       a save state as the player checks it (NES: the Windows and browser players' states; Super NES: each player's own); a Game
              Saves file brings in a Super NES game's cartridge save but never its save states (listed as not imported, nothing written
              for them, the file untouched); a full backup's check takes them; NES states as before
  game        Play on PC: a Super NES file's game carries its system and no iNES header, a copier header left out of its content; the
              HOME's session names the system of each game; an NES file as before
  python test_snes_files.py      Exit 0 = PASS."""
from __future__ import annotations
import hashlib, json, os, re, shutil, sys, tempfile, unittest, zipfile, zlib
HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path[:0] = [HERE, os.path.join(HERE, "..", "rom-pipeline"), os.path.join(REPO, "tools", "publish")]
_SCRATCH = tempfile.mkdtemp(prefix="ccs-snes-files-")   # this computer's own game records and saved games for the whole run: never the real ones
os.environ["CCS_PERSONAL_DIR"] = os.path.join(_SCRATCH, "personal"); os.environ["CCS_STUDIO_DATA"] = os.path.join(_SCRATCH, "data")
import ccs_package as cp
import personal as ps
import rom_identity as RI
import studio_backup as sb
import saves_transfer as st
import package_api as PA
import play as PL
import test_ccs_package as TCP
from ccs_l10n import T

GP_H = open(os.path.join(REPO, "tools", "player", "core", "gp.h"), encoding="utf-8").read()
GP_SAVE = open(os.path.join(REPO, "tools", "player", "core", "gp_save.c"), encoding="utf-8").read()
def define(name: str) -> str: return re.search(rf'#define {name} "([^"]+)"', GP_H).group(1)
def platform_for(cond: str) -> str: return re.search(rf'#(?:el)?if defined\({cond}\)\s*\n#define GP_PLATFORM "([^"]+)"', GP_H).group(1)

def data_path(*p): return os.path.join(os.environ["CCS_STUDIO_DATA"], *p)
def state(sha: str, core: str, version: str, platform: str, payload: bytes = b"\x5a" * 64) -> bytes:
    """a .ccsstate as the player writes it (CCSSTATE, header length, JSON header, payload)"""
    h = json.dumps({"schema": sb.STATE_SCHEMA, "rom_content_sha256": sha, "core": core, "core_version": version, "core_build": version + "+patches", "platform": platform,
                    "size": len(payload), "crc32": f"{zlib.crc32(payload) & 0xFFFFFFFF:08x}", "created": "2026-12-20T00:00:00Z"}).encode()
    return sb.STATE_MAGIC + len(h).to_bytes(4, "little") + h + payload
def nes_state(sha, platform="windows-x86_64"): return state(sha, sb.CORE_ID, sb.CORE_VERSION, platform)
def snes_state(sha, platform="windows-x86_64"): return state(sha, sb.SNES_CORE_ID, sb.SNES_CORE_VERSION, platform)
def library_with(*images) -> dict:
    """a made-up Super NES Game Library (rom_identity's index) holding versions whose reference bytes are these images"""
    by, ids = {}, {}
    for n, img in enumerate(images):
        s1 = hashlib.sha1(img).hexdigest(); v = {"id": s1[:16], "sha1": s1, "size": len(img), "name": f"Made-Up Game {n} (USA)", "title": f"Made-Up Game {n}", "title_id": f"t{n}", "curated": False}
        by[s1] = v; ids[v["id"]] = v
    return {"by_sha1": by, "all_by_sha1": {k: [v] for k, v in by.items()}, "by_id": ids, "titles": {}, "sizes": {len(i) for i in images}, "generated": "test"}


class T_(unittest.TestCase):
    @classmethod
    def tearDownClass(cls): RI.reset_cache(); shutil.rmtree(_SCRATCH, ignore_errors=True)
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="t-", dir=_SCRATCH); RI.reset_cache()
        for d in (os.environ["CCS_PERSONAL_DIR"], os.environ["CCS_STUDIO_DATA"]): shutil.rmtree(d, ignore_errors=True)
    def tearDown(self): RI._SNES = None
    def file(self, name: str, data: bytes) -> str:
        p = os.path.join(self.tmp, name); open(p, "wb").write(data); return p

    # ---------------- the player's own rules ----------------
    def test_rules_are_the_players(self):
        self.assertEqual((sb.CORE_ID, sb.CORE_VERSION), (define("GP_CORE_ID"), define("GP_CORE_VERSION")), "the NES core and its save-state version")
        self.assertEqual((sb.SNES_CORE_ID, sb.SNES_CORE_VERSION), (define("GP_SNES_CORE_ID"), define("GP_SNES_CORE_VERSION")), "the Super NES core and its save-state version")
        win, web = platform_for("_WIN32"), platform_for("__wasm__")
        self.assertEqual(sb.PLATFORM, win, "this app's own player platform")
        same = re.search(r"static const char \*SAME\[\] = \{([^}]*)\}", GP_SAVE).group(1)
        self.assertEqual(set(sb.PLATFORMS_OK), set(re.findall(r'"([^"]+)"', same)), "NES: the platforms whose states load in each other's players (gp_platform_ok)")
        self.assertRegex(GP_SAVE, r"if \(system != GP_SYS_NES\) return 0;", "Super NES: a player loads only its own platform's states")
        self.assertEqual(sb.CORES[sb.SNES_CORE_ID], (sb.SNES_CORE_VERSION, (win, web)), "Super NES: the states of this app's two players (HOME's and the Play on PC window's), each its own")
        self.assertEqual(sb.CORES[sb.CORE_ID], (sb.CORE_VERSION, sb.PLATFORMS_OK))
        self.assertEqual(sb.OWN_STATES_ONLY, (sb.SNES_CORE_ID,))
        fb = open(os.path.join(REPO, "tools", "rom-pipeline", "studio", "full-backup.js"), encoding="utf-8").read()
        m = re.search(r"const FB_PLATFORMS=\{fceumm:\[([^\]]*)\], supafaust:\[([^\]]*)\]\};", fb)
        self.assertTrue(m, "the browser's full backup names each core's platforms")
        self.assertEqual(set(re.findall(r"'([^']+)'", m.group(1))), set(sb.PLATFORMS_OK)); self.assertEqual(re.findall(r"'([^']+)'", m.group(2)), [web], "the browser has only its own player")
        import player_bundle
        info = player_bundle.engine_info(self.file("ccs-player.wasm", b"\0asm"))
        self.assertEqual(info["cores"], {sb.CORE_ID: sb.CORE_VERSION, sb.SNES_CORE_ID: sb.SNES_CORE_VERSION}); self.assertEqual(info["core"], f"{sb.CORE_ID} {sb.CORE_VERSION}", "the NES core line as before")

    def test_state_check_per_core(self):
        sha = hashlib.sha256(b"a made-up game").hexdigest()
        for platform, want in (("windows-x86_64", "ok"), ("web-wasm32", "ok"), ("linux-armv7", "incompatible")):
            self.assertEqual(sb.state_check(nes_state(sha, platform), sha)[0], want, f"NES state from {platform}")
            self.assertEqual(sb.state_check(snes_state(sha, platform), sha)[0], want, f"Super NES state from {platform}")
        self.assertEqual(sb.state_check(state(sha, sb.SNES_CORE_ID, sb.CORE_VERSION, "windows-x86_64"), sha)[0], "incompatible", "another core's version is never this core's")
        self.assertEqual(sb.state_check(state(sha, "snes9x", sb.SNES_CORE_VERSION, "windows-x86_64"), sha)[0], "incompatible", "a core this app does not have")
        self.assertEqual(sb.state_check(snes_state(sha), "0" * 64)[0], "invalid", "a state of another game file")
        self.assertTrue(sb.own_only("slot1.ccsstate", snes_state(sha))); self.assertFalse(sb.own_only("slot1.ccsstate", nes_state(sha)))
        self.assertFalse(sb.own_only("cart.sav", snes_state(sha))); self.assertFalse(sb.own_only("slot1.ccsstate", b"not a state"))

    # ---------------- this computer's own games ----------------
    def test_personal_import_headerless_and_copier(self):
        img, content = TCP.make_snes("personal-a")
        r = ps.ingest(self.file("My Own Game (USA).sfc", img)); e = r["entry"]
        self.assertEqual((e["id"], r["content_sha256"]), ("p_" + content[:16], content))
        self.assertEqual(e["game_system"], "snes"); self.assertEqual(e["format"], "SNES"); self.assertEqual(e["detected"]["title"], "My Own Game")
        self.assertEqual((e["detected"]["core"], e["detected"]["copier_header"], e["detected"]["battery"]), ("supafaust", False, True))
        self.assertEqual(e["relatives"], [], "a Super NES file names no NES relatives")
        rec = ps.load_index()["entries"][e["id"]]; self.assertTrue(rec["managed_copy"].endswith(".sfc")); self.assertEqual(open(rec["managed_copy"], "rb").read(), img)
        img2, content2 = TCP.make_snes("personal-b", copier=True)
        e2 = ps.ingest(self.file("Another.smc", img2))["entry"]
        self.assertEqual(e2["id"], "p_" + content2[:16], "the content is the image without the copier's 512 bytes")
        self.assertEqual(hashlib.sha256(img2[512:]).hexdigest(), content2); self.assertTrue(e2["detected"]["copier_header"])
        self.assertTrue(ps.load_index()["entries"][e2["id"]]["managed_copy"].endswith(".smc"))
        with self.assertRaises(ValueError) as cm: ps.identify_bytes(img[:0x1000])   # too small to be either system's game
        self.assertTrue(str(cm.exception))

    def test_personal_title_never_from_reference_it_does_not_match(self):
        img, content = TCP.make_snes("personal-c"); other, _ = TCP.make_snes("personal-d")
        RI._SNES = library_with(other)   # a library version with other bytes, whatever its name
        e = ps.ingest(self.file("Made-Up Game 0 (USA).sfc", img))["entry"]
        self.assertEqual(e["id"], "p_" + content[:16]); self.assertNotIn("known", e)

    def test_personal_import_known_version(self):
        img, content = TCP.make_snes("known-a"); RI._SNES = library_with(img); vid = hashlib.sha1(img).hexdigest()[:16]
        r = ps.ingest(self.file("whatever.sfc", img))
        self.assertEqual(r["known"]["version_id"], vid); self.assertEqual(r["known"]["game_system"], "snes"); self.assertEqual(r["known"]["title"], "Made-Up Game 0")
        lc = r["library_copy"]; self.assertEqual((lc["game_system"], lc["content_sha256"]), ("snes", content)); self.assertTrue(lc["path"].endswith(".sfc"))
        r2 = ps.ingest(self.file("whatever.smc", TCP.make_content(b"a copier", 512) + img))
        self.assertEqual(r2["known"]["version_id"], vid, "the same version with a copier header")
        self.assertEqual(ps.locate_version(vid, self.file("again.sfc", img)).get("version_id", vid), vid)
        self.assertEqual(PA.classify(vid, "", {})[0], "available"); self.assertEqual(PA.classify(vid, "", {})[1]["game_system"], "snes")
        self.assertEqual(PA.full_inventory([content])[0]["state"], "available", "the kept copy is found by its content")

    def test_add_rom_files_job(self):
        """Add ROM Files (start_import): a folder with a Super NES file and a ZIP holding a copier-headed one and a Game Library version"""
        import time
        a, ca = TCP.make_snes("job-a"); b, cb = TCP.make_snes("job-b", copier=True); k, ck = TCP.make_snes("job-known"); RI._SNES = library_with(k)
        d = os.path.join(self.tmp, "folder"); os.makedirs(d); open(os.path.join(d, "First Game.sfc"), "wb").write(a)
        with zipfile.ZipFile(os.path.join(d, "more.zip"), "w") as z: z.writestr("Second Game.smc", b); z.writestr("Known.sfc", k); z.writestr("readme.txt", b"not a game")
        jid = ps.start_import([d]); end = time.time() + 60
        while not (ps.job_status(jid) or {}).get("finished") and time.time() < end: time.sleep(0.05)
        j = ps.job_status(jid); self.assertTrue(j["finished"]); self.assertEqual(j["errors"], [], j["items"])
        self.assertEqual((j["personal"], j["known"]), (2, 1)); self.assertEqual(sorted(j["ids"]), sorted(["p_" + ca[:16], "p_" + cb[:16], hashlib.sha1(k).hexdigest()[:16]]))
        idx = ps.load_index()["entries"]
        for pid in ("p_" + ca[:16], "p_" + cb[:16]): self.assertEqual((idx[pid]["game_system"], idx[pid]["relatives"]), ("snes", []))
        self.assertEqual(idx["p_" + cb[:16]]["detected"]["title"], "Second Game")

    def test_one_system_never_replaces_the_other(self):
        nes, _ = TCP.make_rom("replace-nes"); e = ps.ingest(self.file("nes game.nes", nes))["entry"]
        img, _ = TCP.make_snes("replace-snes")
        with self.assertRaises(ValueError) as cm: ps.replace_review(e["id"], self.file("snes game.sfc", img))
        self.assertEqual(str(cm.exception), T("studio.snes_files.replace_other_system"))
        s = ps.ingest(self.file("snes game 2.sfc", TCP.make_snes("replace-snes-2")[0]))["entry"]
        with self.assertRaises(ValueError) as cm: ps.replace_review(s["id"], self.file("nes again.nes", nes))
        self.assertEqual(str(cm.exception), T("studio.snes_files.replace_other_system"))

    # ---------------- .ccs packages ----------------
    def test_package_mixed_round_trip(self):
        nes, nsha = TCP.make_rom("pkg-nes"); snes, ssha = TCP.make_snes("pkg-snes", copier=True); known, ksha = TCP.make_snes("pkg-known")
        RI._SNES = library_with(known); kid = hashlib.sha1(known).hexdigest()[:16]
        nid, sid = "p_" + nsha[:16], "p_" + ssha[:16]   # (an NES file that is no Game Library version is one of the own games)
        coll = dict(TCP.collection([nid, sid, kid]), selections=[{"version_id": nid, "title": "N"}, {"version_id": sid, "title": "S", "game_system": "snes"}, {"version_id": kid, "title": "K", "game_system": "snes"}])
        out = os.path.join(self.tmp, "mixed.ccs")
        cp.write(out, collection=coll, roms=[{"version_id": nid, "path": self.file("n.nes", nes), "title": "N"}, {"version_id": sid, "path": self.file("s.smc", snes), "title": "S"},
                                             {"version_id": kid, "path": self.file("k.sfc", known), "title": "K"}])
        info = cp.inspect(out); self.assertTrue(info["ok"], info.get("problems"))
        with zipfile.ZipFile(out) as z: man = json.loads(z.read(cp.MANIFEST))
        recs = {r["version_id"]: r for r in man["roms"]["included"]}
        self.assertEqual(recs[nid]["path"], f"roms/{nid}.nes"); self.assertNotIn("game_system", recs[nid]); self.assertNotIn("payload_sha1", recs[nid])
        self.assertEqual((recs[sid]["path"], recs[sid]["game_system"]), (f"roms/{sid}.smc", "snes")); self.assertEqual(recs[sid]["content_sha256"], ssha)
        self.assertEqual(recs[sid]["payload_sha1"], hashlib.sha1(snes[512:]).hexdigest())
        self.assertEqual((recs[kid]["path"], recs[kid]["game_system"], recs[kid]["payload_sha1"]), (f"roms/{kid}.sfc", "snes", hashlib.sha1(known).hexdigest()))
        res = cp.import_roms(out)
        self.assertEqual(sorted(i["version_id"] for i in res["imported"]), sorted([nid, sid, kid]), res); self.assertEqual(res["rejected"], [])
        self.assertEqual(ps.load_index()["entries"][sid]["game_system"], "snes"); self.assertEqual(ps.load_store()[kid]["game_system"], "snes")
        for vid, system in ((nid, None), (sid, "snes"), (kid, "snes")):
            status, rec, path, ident = PA.classify(vid, "", {})
            self.assertEqual(status, "available", vid); self.assertEqual(rec.get("game_system"), system); self.assertEqual(ident.get("system"), system or "nes")
        # a record that says Super NES for an NES file (or a Super NES path for an NES file) is never taken
        bad = TCP.craft(os.path.join(self.tmp, "bad.ccs"), TCP.collection([nid]), {nid: nes}, man_patch=lambda m: dict(m, roms={"included": [dict(m["roms"]["included"][0], game_system="snes")]},
                        files=[dict(f, game_system="snes") if f["kind"] == "rom" else f for f in m["files"]]))
        try: ok = cp.inspect(bad)["ok"]
        except cp.PackageError: ok = False
        self.assertFalse(ok, "an NES file recorded as a Super NES game")

    def test_nes_package_reads_as_before(self):
        nes, nsha = TCP.make_rom("plain-nes"); unh, usha = TCP.make_rom("plain-unh", header=False)
        out = TCP.craft(os.path.join(self.tmp, "nes.ccs"), TCP.collection([nsha[:16], usha[:16]]), {nsha[:16]: nes, usha[:16]: unh})
        info = cp.inspect(out); self.assertTrue(info["ok"], info.get("problems"))
        self.assertEqual(sorted(r["path"] for r in info["roms"]), sorted([f"roms/{nsha[:16]}.nes", f"roms/{usha[:16]}.unh"]))
        self.assertTrue(all("game_system" not in r for r in info["roms"]))

    # ---------------- saved games ----------------
    def saves_file(self, games: list, name="saves.zip") -> str:
        """a Game Saves file: games [(content sha, title, {file: bytes})]"""
        p = os.path.join(self.tmp, name); listed = []
        with zipfile.ZipFile(p, "w", zipfile.ZIP_DEFLATED) as z:
            for sha, title, files in games:
                listed.append({"content_sha256": sha, "title": title, "files": [{"name": n, "bytes": len(b), "sha256": hashlib.sha256(b).hexdigest(), "kind": st.kind_of(n)} for n, b in files.items()]})
                for n, b in files.items(): z.writestr(f"saves/{sha}/{n}", b)
            z.writestr(st.MANIFEST, json.dumps({"schema": st.SCHEMA, "app": "test", "made": "2026-12-20T00:00:00Z", "platform": "windows-x86_64", "games": listed}))
        return p

    def test_game_saves_file_never_brings_super_nes_states(self):
        nsha, ssha = hashlib.sha256(b"nes game").hexdigest(), hashlib.sha256(b"snes game").hexdigest()
        ncart, scart = b"\x11" * 8192, b"\x22" * 8192
        p = self.saves_file([(nsha, "NES Game", {"cart.sav": ncart, "slot1.ccsstate": nes_state(nsha), "slot2.ccsstate": nes_state(nsha, "web-wasm32")}),
                             (ssha, "Super NES Game", {"cart.sav": scart, "slot1.ccsstate": snes_state(ssha), "slot3.ccsstate": snes_state(ssha, "web-wasm32")})])
        before = hashlib.sha256(open(p, "rb").read()).hexdigest()
        plan = st.plan(data_path, p)
        files = {g["sha"]: sorted(f["name"] for f in g["files"]) for g in plan["games"]}
        self.assertEqual(files, {nsha: ["cart.sav", "slot1.ccsstate", "slot2.ccsstate"], ssha: ["cart.sav"]}, "NES states as before; a Super NES game's cartridge save only")
        self.assertEqual(sorted((x["sha"], x["name"]) for x in plan["not_imported"]), [(ssha, "slot1.ccsstate"), (ssha, "slot3.ccsstate")])
        self.assertEqual(plan["rejected"], [], "not imported is not the same as damaged")
        res = st.apply(data_path, p, plan["token"], {})
        self.assertTrue(res.get("ok"), res)
        for sha, name, b in ((nsha, "cart.sav", ncart), (nsha, "slot1.ccsstate", nes_state(nsha)), (nsha, "slot2.ccsstate", nes_state(nsha, "web-wasm32")), (ssha, "cart.sav", scart)):
            self.assertEqual(open(data_path("saves", sha, name), "rb").read(), b, name)
        for name in ("slot1.ccsstate", "slot3.ccsstate"): self.assertFalse(os.path.exists(data_path("saves", ssha, name)), "a Super NES state is never written from a Game Saves file")
        self.assertEqual(hashlib.sha256(open(p, "rb").read()).hexdigest(), before, "the file is left as it was")
        only = self.saves_file([(ssha, "Super NES Game", {"slot2.ccsstate": snes_state(ssha)})], "only-states.zip")
        plan = st.plan(data_path, only); self.assertEqual(plan["games"], []); self.assertEqual(len(plan["not_imported"]), 1)
        # an export keeps what is here as it is (its states included); the import on the other side decides
        games, skipped = st.collect(data_path)
        self.assertEqual({g["sha"]: sorted(n for n, _, _ in g["files"]) for g in games}, {nsha: ["cart.sav", "slot1.ccsstate", "slot2.ccsstate"], ssha: ["cart.sav"]}); self.assertEqual(skipped, [])

    def test_full_backup_keeps_super_nes_states(self):
        ssha, nsha = hashlib.sha256(b"snes game").hexdigest(), hashlib.sha256(b"nes game").hexdigest()
        p = os.path.join(self.tmp, "backup.zip"); members = {f"progress/{ssha}/cart.sav": b"\x33" * 2048, f"progress/{ssha}/slot1.ccsstate": snes_state(ssha),
                                                               f"progress/{ssha}/slot2.ccsstate": snes_state(ssha, "web-wasm32"), f"progress/{ssha}/slot3.ccsstate": snes_state(ssha, "linux-armv7"),
                                                               f"progress/{nsha}/slot1.ccsstate": nes_state(nsha, "web-wasm32")}
        with zipfile.ZipFile(p, "w") as z:
            for n, b in members.items(): z.writestr(n, b)
        got = {(x["sha"], x["file"]): x["status"] for x in sb.progress_check(p, {"progress": sorted(members), "data": {}})}
        self.assertEqual(got, {(ssha, "cart.sav"): "ok", (ssha, "slot1.ccsstate"): "ok", (ssha, "slot2.ccsstate"): "ok", (ssha, "slot3.ccsstate"): "incompatible", (nsha, "slot1.ccsstate"): "ok"},
                         "a person's own full backup restores Super NES states made by this app's players; another platform's is kept in the backup, not restored")

    # ---------------- Play on PC ----------------
    def test_play_on_pc_game(self):
        img, content = TCP.make_snes("play-a", copier=True)
        code, msg, game, data = PL._identify_file(self.file("Some Game.smc", img))
        self.assertEqual(code, PL.PLAY_OK, msg); self.assertEqual(data, img, "the file's own bytes go to the window")
        self.assertEqual((game["system"], game["header_hex"], game["headered"], game["content_sha256"], game["id"]), ("snes", "", False, content, "p_" + content[:16]))
        self.assertEqual(game["title"], "Some Game")
        RI._SNES = library_with(img[512:]); code, _, game, _ = PL._identify_file(self.file("x.smc", img))
        self.assertEqual((game["id"], game["title"]), (hashlib.sha1(img[512:]).hexdigest()[:16], "Made-Up Game 0"), "its Game Library version")
        code, msg, _, _ = PL._identify_file(self.file("tiny.sfc", img[512:512 + 0x1000]))
        self.assertEqual(code, PL.PLAY_FILE, "too small to be a game file of either system")
        nes, nsha = TCP.make_rom("play-nes"); code, msg, game, _ = PL._identify_file(self.file("nes.nes", nes))
        self.assertEqual(code, PL.PLAY_OK, msg); self.assertNotIn("system", game, "an NES game's description is as before"); self.assertEqual((game["content_sha256"], game["headered"]), (nsha, True))

    def test_home_session_names_each_games_system(self):
        nes, nsha = TCP.make_rom("home-nes"); img, ssha = TCP.make_snes("home-snes")
        n = ps.ingest(self.file("n.nes", nes))["entry"]["id"]; s = ps.ingest(self.file("s.sfc", img))["entry"]["id"]
        self.assertEqual(PL.rom_for(s, "S"), {"playable": True, "rom": ps.load_index()["entries"][s]["managed_copy"], "header_hex": "", "content_sha256": ssha, "system": "snes"})
        self.assertNotIn("system", PL.rom_for(n, "N"))
        pack = os.path.join(self.tmp, "pack"); os.makedirs(pack); json.dump({"games": [{"id": n, "title": "N"}, {"id": s, "title": "S"}]}, open(os.path.join(pack, "games.json"), "w"))
        from native_home import package as NP
        seen = {}; orig_build, orig_start = NP.build, PL._start
        NP.build = lambda manifest, home, mode="play": {"ok": True, "package_dir": pack}
        PL._start = lambda mode, title, games, **kw: seen.update(games=games) or {"ok": True}
        try: self.assertTrue(PL.start_home({"name": "Mixed"}, {})["ok"])
        finally: NP.build, PL._start = orig_build, orig_start
        g = {x["id"]: x for x in seen["games"]}
        self.assertEqual((g[s]["system"], g[s]["header_hex"], g[s]["content_sha256"], g[s]["unavailable"]), ("snes", "", ssha, ""))
        self.assertNotIn("system", g[n]); self.assertEqual(g[n]["content_sha256"], nsha)


if __name__ == "__main__":
    unittest.main(verbosity=2)
