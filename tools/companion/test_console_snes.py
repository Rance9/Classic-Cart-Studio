r"""Super NES games on the consoles, PC only: the real package builders on a collection of NES and Super NES games (the catalogs' own
records; every game file is made here: tiny cartridge images, no game anyone made), the plans for each console model, the stand-in
consoles (disposable folders) and the launcher Original Menu's entries run, under hakchi's own BusyBox 1.29 (qemu-arm, in WSL). Nothing
here is a real console.
  package    a mixed collection's console package: each game's system, its file (.nes or .sfc), each playable game's own session (play/),
             the launcher (bin/ccs-play), both cores named; a Super NES game the player would refuse (a chip it does not have) is listed with
             the reason and no file of it is sent; HOME's games with their covers and system; the notices complete
  placement  the review for each model, before anything is confirmed: where every game runs (CCS HOME; Original Menu with the NES Classic's
             own emulator or with Classic Cart Studio's game player) and which games cannot run there at all, with why
  entries    Original Menu's entries: on the NES Classic the NES games as before and the Super NES games through the player; on the Super NES
             Classic every game through the player (an NES Classic built-in game without its file is left out with the reason); no game
             file in a player entry; Super NES codes in Hakchi's U form; the games copy without CCS Mod carries the player and its notices
  install    a plan made for one model is refused on the other, nothing changed; a Super NES Classic stand-in gets the collection's games in
             Original Menu through the player (with and without CCS Mod), verified, and removed again
  launcher   bin/ccs-play under hakchi's BusyBox 1.29: one game of an installed copy in the player (its own session, the controller map, the
             heartbeat), waiting while the screen is held; refused before anything for a bad game id, a copy elsewhere, a linked copy, a
             missing session or player
  python tools/companion/test_console_snes.py      Exit 0 = PASS. The launcher part is skipped (never passed) without WSL, qemu-arm or
             the extracted console files (CCS_H0_ROOTFS, CCS_H0_INITRAMFS, passed to WSL with WSLENV)."""
from __future__ import annotations
import hashlib, json, os, shutil, subprocess, sys, tempfile, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path[:0] = [HERE, os.path.join(HERE, "..", "rom-pipeline")]
import console_test_guard   # noqa: E402,F401  (first: the controlled console boundary, k3e)
_T = tempfile.mkdtemp(prefix="ccs-snes-console-"); os.environ.setdefault("CCS_STUDIO_DATA", _T); os.environ.setdefault("CCS_STUDIO_SITE", os.path.join(REPO, "site-data"))
from console_engine import ccs_install as CI, hakchi_publish as HP, games_only as GO   # noqa: E402
from native_home import package as P, console_package as CPK, notices as NT   # noqa: E402
import library_lookup as LL, snes_cart   # noqa: E402
from test_ccs_install import rd, tree, changes   # noqa: E402
NES, SNES = "nes-classic-edition", "snes-classic-edition"
def sha(b: bytes) -> str: return hashlib.sha256(b).hexdigest()

def nes_rom(tag: str) -> bytes:
    """an NROM cartridge image (16 KB program, 8 KB pictures) that is no game: its bytes come from tag"""
    body = (hashlib.shake_256(tag.encode()).digest(24576))
    return b"NES\x1a\x01\x01" + bytes(10) + body

def snes_rom(chip: int = 0x02, title: str = "CCS SNES TEST", fill: int = 0xFF) -> bytes:
    """a 32 KB LoROM cartridge image with a valid header (tools/player/tests/test_snes_play.py's form) that is no game; chip: its header's
    cartridge type (0xF9 with the expanded header's subtype 0x00: SPC7110, which the player does not run)"""
    rom = bytearray(bytes([fill]) * 0x8000); h = 0x7FC0; rom[h:h + 21] = title.encode().ljust(21); rom[h - 1] = 0x00
    rom[h + 0x15] = 0x20; rom[h + 0x16] = chip; rom[h + 0x17] = 0x05; rom[h + 0x18] = 0x01; rom[h + 0x19] = 0x01
    rom[0x7FFC:0x7FFE] = b"\x00\x80"; rom[0x7FEA:0x7FEC] = b"\x00\x80"
    rom[0x7FDC:0x7FE0] = b"\xFF\xFF\x00\x00"; s = sum(rom) & 0xFFFF; rom[0x7FDC:0x7FE0] = bytes([(s ^ 0xFFFF) & 0xFF, (s ^ 0xFFFF) >> 8, s & 0xFF, s >> 8])
    return bytes(rom)

PLAYER = b"\x7fELF\x01\x01\x01" + bytes(9) + b"\x02\x00\x28\x00" + b"stand-in game player" * 50   # an ARM program's header (no program)

def collection(t: str):
    """a collection of an NES game, two of the NES Classic's own games (one with its file, one without), two Super NES games and one the
    player refuses: the catalogs' records, and a resolver giving each game its file made here"""
    cat = LL._catalog(); sc = json.load(open(os.path.join(REPO, "site-data", "snes", "catalog.json"), encoding="utf-8"))["games"]
    nes = next(k for k, g in sorted(cat.items()) if not g.get("builtin_code") and g.get("art"))
    fac = [k for k, g in sorted(cat.items()) if g.get("builtin_status") == "BUILT-IN: EXACT MATCH"][:2]
    snes = [g["game_id"] for g in sc if g.get("art")][:3]
    sels, hg = [], []
    for gid in [nes] + fac:
        g = cat[gid]; factory = g.get("builtin_status") == "BUILT-IN: EXACT MATCH"
        sels.append({"game_id": gid, "version_id": gid, "title_id": LL.title_id_for(gid), "display_title": g["display_title"], "nointro_name": g.get("nointro_name"), "source": "catalog",
                     "builtin_code": g.get("builtin_code"), "install_required": not factory})
        hg.append({"id": gid, "title": g["display_title"], "version_label": g.get("nointro_name"), "kind": "factory" if factory else "added"})
    sg = {g["game_id"]: g for g in sc}
    for gid in snes:
        g = sg[gid]; sels.append({"game_id": gid, "version_id": gid, "display_title": g["display_title"], "nointro_name": g.get("nointro_name"), "source": "catalog", "game_system": "snes", "install_required": True})
        hg.append({"id": gid, "title": g["display_title"], "version_label": g.get("nointro_name"), "kind": "added"})
    ids = [nes] + fac + snes
    man = {"schema": "nes-classic-collection/4", "name": "Mixed systems", "selections": sels, "hidden_factory_games": []}
    home = {"schema": "ccs-home-collection/1", "theme": "arcade-grid", "order": ids, "games": hg, "folders": [], "favorites": {"items": {}}, "settings": {"reduced_motion": False, "hints": True}, "sample": False}
    files = {nes: nes_rom("nes-a"), fac[0]: nes_rom("factory-a"), snes[0]: snes_rom(title="CCS SNES ONE"), snes[1]: snes_rom(title="CCS SNES TWO", fill=0xEA), snes[2]: snes_rom(0xF9, "CCS CHIP TEST")}
    paths = {}
    for gid, b in files.items():
        p = os.path.join(t, gid + (".sfc" if gid in snes else ".nes"))
        with open(p, "wb") as f: f.write(b)
        paths[gid] = p
    def resolver(vid, title, ctx):
        if vid not in paths: return {"playable": False, "code": "missing", "reason": "no game file in this test"}
        b = files[vid]
        if vid in snes: return {"playable": True, "rom": paths[vid], "header_hex": "", "content_sha256": snes_cart.content_sha256(b), "system": "snes"}
        return {"playable": True, "rom": paths[vid], "header_hex": b[:16].hex(), "content_sha256": sha(b[16:])}
    return man, home, resolver, {"nes": nes, "factory": fac, "snes": snes, "files": files}

class Mixed(unittest.TestCase):
    """one console package of the mixed collection, built once by the real builders (CCS HOME's one layout, mod)"""
    @classmethod
    def setUpClass(cls):
        cls.t = tempfile.mkdtemp(prefix="mixed-", dir=_T); man, home, res, cls.g = collection(cls.t)
        fd = os.path.join(cls.t, "fonts"); os.makedirs(fd)   # the player's menu fonts: stand-ins (the real ones are what the app ships)
        for n, b in (("silk17.ccsf", b"CCSF stand-in font"), ("OFL-Silkscreen.txt", b"stand-in license file\n")): open(os.path.join(fd, n), "wb").write(b)
        os.environ["CCS_PLAYER_FONTS"] = fd
        r = P.build(man, home, mode="deployment", root=os.path.join(cls.t, "pk")); assert r.get("ok"), r
        cls.pack = r["package_dir"]; pl = os.path.join(cls.t, "player"); open(pl, "wb").write(PLAYER)
        cls.out = os.path.join(cls.t, "mod"); c = CPK.build_console(man, home, cls.out, layout="mod", rom_resolver=res, player=pl, pack_dir=cls.pack, created_utc="2026-12-21T00:00:00Z")
        assert c.get("ok"), c.get("error")
        cls.man = json.loads(rd(os.path.join(cls.out, "MANIFEST.json"))); cls.sess = json.loads(rd(os.path.join(cls.out, "session.json")))
        cls.files = {rel: f["sha256"] for rel, f in cls.man["files"].items()}
    @classmethod
    def tearDownClass(cls): shutil.rmtree(cls.t, ignore_errors=True)
    def game(self, gid): return next(g for g in self.sess["games"] if g["id"] == gid)
    def snes_ok(self): return self.g["snes"][:2]
    def plan(self, model, mod=True, hakchi=True): return CI.build_plan(self.out, {"mod": mod}, hakchi, model=model)
    def rows(self, p): return {r["id"]: r for r in p["placement"]["rows"]}

    # ------------------------------------------------------------ package
    def test_01_the_package_carries_each_game_with_its_own_system(self):
        g = self.g; nes = self.game(g["nes"])
        self.assertNotIn("system", nes); self.assertTrue(nes["rom"].endswith(".nes")); self.assertTrue(nes["header_hex"])
        for gid in self.snes_ok():
            s = self.game(gid); cs = snes_cart.content_sha256(g["files"][gid])
            self.assertEqual((s["system"], s["content_sha256"], s["header_hex"], s["unavailable"]), ("snes", cs, "", ""))
            self.assertEqual(s["rom"], f"/tmp/ccs/pkg/roms/{cs}.sfc"); self.assertEqual(rd(os.path.join(self.out, "roms", cs + ".sfc")), g["files"][gid])
        chip = self.game(g["snes"][2]); self.assertEqual((chip["system"], chip["rom"]), ("snes", "")); self.assertIn("SPC7110", chip["unavailable"])
        cb = g["files"][g["snes"][2]]
        self.assertFalse(any(f["sha256"] == sha(cb) for f in self.man["files"].values()), "no file of a game the player refuses")
        self.assertIn({"id": g["snes"][2], "code": "snes-chip"}, [{k: u[k] for k in ("id", "code")} for u in self.man["unavailable"]])
        self.assertEqual(self.man["systems"], {"nes": 3, "snes": 3})
        self.assertEqual(self.man["player"]["cores"]["snes"], CPK.SNES_CORE); self.assertEqual(self.man["player"]["launcher"], "bin/ccs-play")
        self.assertEqual((self.man["files"]["bin/ccs-play"]["mode"], self.man["files"]["bin/ccs-play"]["kind"]), ("0o755", "executable"))
        self.assertEqual(rd(os.path.join(self.out, "bin", "ccs-play")), CPK.PLAY_LAUNCHER.encode())
        self.assertTrue(CPK.verify(self.out)["ok"]); self.assertEqual(NT.check_dir(self.out), [])
        notice = rd(os.path.join(self.out, "licenses", "NOTICE.txt")).decode("utf-8"); self.assertIn("Supafaust", notice); self.assertIn("bin/ccs-play", notice)

    def test_02_each_playable_game_has_its_own_session_for_the_launcher(self):
        avail = [x for x in self.sess["games"] if not x["unavailable"]]
        self.assertEqual(sorted(r for r in self.files if r.startswith("play/")), sorted(f"play/{x['id']}.json" for x in avail))
        for x in avail:
            one = json.loads(rd(os.path.join(self.out, "play", x["id"] + ".json")))
            self.assertEqual((one["mode"], one["direct_id"], one["games"]), ("direct", x["id"], [x])); self.assertNotIn("home", one)
            self.assertEqual({k: v for k, v in one.items() if k not in ("mode", "direct_id", "games")}, {k: v for k, v in self.sess.items() if k not in ("mode", "direct_id", "games", "home")},
                             "the same saves, settings and places as CCS HOME")

    def test_03_home_lists_both_systems_with_their_covers(self):
        gj = json.loads(rd(os.path.join(self.out, "home", "games.json")))["games"]; by = {x["id"]: x for x in gj}
        for gid in self.g["snes"]:
            self.assertEqual(by[gid].get("system"), "snes"); self.assertTrue(by[gid].get("cover")); self.assertIn("home/" + by[gid]["cover"], self.files)
        self.assertNotIn("system", by[self.g["nes"]])

    # ------------------------------------------------------------ placement and entries, NES Classic
    def test_10_nes_classic_review_says_where_each_game_runs(self):
        p = self.plan(NES); g = self.g; r = self.rows(p); self.assertEqual(p["model"], NES)
        self.assertEqual((r[g["nes"]]["home"], r[g["nes"]]["menu"]), (True, "nes-emulator"))
        self.assertEqual(r[g["factory"][0]]["menu"], "builtin"); self.assertEqual(r[g["factory"][1]]["menu"], "builtin")
        for gid in self.snes_ok(): self.assertEqual((r[gid]["system"], r[gid]["home"], r[gid]["menu"]), ("snes", True, "player"))
        un = p["placement"]["unsupported"]; self.assertEqual([u["id"] for u in un], [g["snes"][2]]); self.assertIn("SPC7110", un[0]["why"])
        txt = p["placement"]["text"]
        self.assertIn("Original Menu starts 2 games with Classic Cart Studio's game player.", txt); self.assertIn("1 game cannot run on this console", txt)
        self.assertIn("Original Menu starts 3 games with the console's own NES emulator.", txt)

    def test_11_nes_classic_entries_super_nes_through_the_player(self):
        sp = HP.spec(self.out, self.files, NES); by = {x["ccs_id"]: x for x in sp["games"]}; g = self.g
        self.assertNotIn("route", by[g["nes"]]); self.assertNotIn("system", by[g["nes"]]); self.assertEqual(by[g["factory"][0]]["kind"], "builtin")
        for gid in self.snes_ok():
            e = by[gid]; self.assertEqual((e["status"], e["route"], e["system"]), ("publish", "player", "snes")); self.assertRegex(e["code"], r"^CLV-U-[A-Z]{5}$")
            self.assertEqual(e["id"], "snes-" + snes_cart.content_sha256(g["files"][gid])[:32])
        self.assertEqual(by[g["snes"][2]]["status"], "skip"); self.assertIn("SPC7110", by[g["snes"][2]]["reason"])
        lay = HP.layout(sp, "storage", "0123456789abcdef.01234567")
        ents = {e.get("game"): e for e in lay["entries"] if e["kind"] == "game"}
        for gid in self.snes_ok():
            e = ents[by[gid]["id"]]; code = by[gid]["code"]
            self.assertEqual(sorted(e["files"]), sorted([f"{code}.png", f"{code}_small.png", f"{code}.desktop"]), "no game file in a player entry")
            d = e["files"][f"{code}.desktop"].decode()
            self.assertIn(f"\nExec=/bin/sh /var/lib/ccs/pkg/0123456789abcdef.01234567/bin/ccs-play {gid}\n", d); self.assertIn(f"\nPath=/var/saves/{code}\n", d)
        ne = ents[by[g["nes"]]["id"]]["files"][f"{by[g['nes']]['code']}.desktop"].decode(); self.assertIn("Exec=/bin/clover-kachikachi-wr", ne)

    def test_12_an_nes_only_projection_is_the_one_earlier_versions_made(self):
        sp = HP.spec(self.out, self.files, NES)
        for x in sp["games"]:
            if x.get("system") != "snes": self.assertNotIn("route", x)

    # ------------------------------------------------------------ placement and entries, Super NES Classic
    def test_20_super_nes_classic_review_and_entries(self):
        p = self.plan(SNES); g = self.g; r = self.rows(p); self.assertEqual(p["model"], SNES)
        self.assertEqual((r[g["nes"]]["home"], r[g["nes"]]["menu"]), (True, "player"))
        self.assertEqual((r[g["factory"][0]]["home"], r[g["factory"][0]]["menu"]), (True, "player"), "an NES Classic game with its file: the player")
        self.assertEqual((r[g["factory"][1]]["home"], r[g["factory"][1]]["menu"]), (False, None))
        for gid in self.snes_ok(): self.assertEqual(r[gid]["menu"], "player")
        un = {u["id"]: u for u in p["placement"]["unsupported"]}; self.assertEqual(sorted(un), sorted([g["factory"][1], g["snes"][2]]))
        self.assertIn("SPC7110", un[g["snes"][2]]["why"])
        self.assertIn("Original Menu starts 4 games with Classic Cart Studio's game player.", p["placement"]["text"])
        self.assertNotIn("NES emulator", p["placement"]["text"])
        sp = HP.spec(self.out, self.files, SNES); by = {x["ccs_id"]: x for x in sp["games"]}
        self.assertEqual((by[g["factory"][1]]["status"], by[g["factory"][1]]["reason"]), ("skip", "one of the NES Classic's own games, which this console does not have, and its game file is not in this collection"))
        self.assertRegex(by[g["nes"]]["code"], r"^CLV-H-[A-Z]{5}$"); self.assertEqual(by[g["nes"]]["copy"], None, "no Hakchi copy: the player reads the package's own file")

    def test_21_without_ccs_mod_the_games_copy_carries_the_player_for_its_games(self):
        p = self.plan(SNES, mod=False); self.assertEqual(p["delivery"], "games")
        fs = {f["path"]: f for f in p["files"]}; g = self.g
        for rel in ("bin/ccs-player-armv7", "bin/ccs-play"): self.assertEqual(fs[rel]["mode"], "0o755")
        self.assertIn("config/controller-map.txt", fs); self.assertTrue(any(k.startswith("fonts/") for k in fs))
        want = sorted(f"play/{x}.json" for x in [g["nes"], g["factory"][0]] + self.snes_ok())
        self.assertEqual(sorted(k for k in fs if k.startswith("play/")), want)
        self.assertEqual(p["games_only"]["player_bytes"], sum(f["size"] for k, f in fs.items() if GO.is_player_file(k)))
        self.assertIn("Classic Cart Studio's game player", p["hakchi_text"])
        self.assertIn("licenses/NOTICE.txt", fs); self.assertIn("licenses/Supafaust-COPYING.txt", fs, "the player's license texts come with it")
        self.assertTrue(p.get("player_saves"), "its saves go where CCS HOME's do")
        q = self.plan(NES, mod=False); fq = {f["path"] for f in q["files"]}
        self.assertEqual(sorted(k for k in fq if k.startswith("play/")), sorted(f"play/{x}.json" for x in self.snes_ok()), "on the NES Classic only the Super NES games")

    def test_22_a_plan_for_an_unknown_model_is_refused(self):
        with self.assertRaises(CI.Refused) as c: CI.build_plan(self.out, {"mod": True}, True, model="sfc-classic-mini")
        self.assertIn("is not one Classic Cart Studio supports", str(c.exception))

    # ------------------------------------------------------------ the stand-in consoles
    def stand_in(self, profile):
        root = os.path.join(self.t, f"{profile}-{len(os.listdir(self.t))}"); CI.make_stand_in(root, profile); return root
    def run_inst(self, root, plan):
        j = os.path.join(self.t, f"j{len(os.listdir(self.t))}.jsonl")
        return CI.Installer(CI.FakeConsole(root), plan, self.out, j).run()
    def supplied(self):   # this test only: the Super NES Classic's add-on capability and the NES Classic's saves allowance (test_install_methods.SuperNes)
        import platform_ids as PI
        from console_engine import storage_model as SM
        was, pol = PI.allowed, SM.SPEC["policies"]["saves_allowance_bytes"]; had = pol.get(SNES)
        PI.allowed = lambda k, i: True if (k, i) == ("capability", "snes-classic-addons") else was(k, i)
        pol[SNES] = pol[NES]
        def undo(): PI.allowed = was; pol[SNES] = had
        self.addCleanup(undo)
    def desktops(self, root) -> dict:
        out = {}
        for d, _, fs in os.walk(root):
            for f in fs:
                if f.endswith(".desktop"): out[os.path.relpath(os.path.join(d, f), root).replace(os.sep, "/")] = open(os.path.join(d, f), encoding="utf-8").read()
        return out

    def test_30_a_plan_made_for_the_other_model_is_refused_with_nothing_changed(self):
        root = self.stand_in("hakchi-ready"); before = tree(root)
        r = self.run_inst(root, self.plan(SNES)); self.assertEqual(r["result"], "refused", r)
        self.assertIn("made for the Super NES Classic Edition, but the console connected now is the NES Classic Edition", r["why"]); self.assertEqual(changes(before, tree(root)), [])

    def test_31_nes_classic_installs_both_systems(self):
        root = self.stand_in("hakchi-ready"); p = self.plan(NES); r = self.run_inst(root, p); self.assertEqual(r["result"], "installed", r)
        self.assertTrue(CI.verify_installed(CI.FakeConsole(root), p)["verified"])
        ds = self.desktops(root); pl = [t for t in ds.values() if "/bin/ccs-play " in t]
        self.assertEqual(len(pl), 2, list(ds)); cur = CI.FakeConsole(root).read(CI.POINTER, 64).decode().strip()
        for gid in self.snes_ok(): self.assertTrue(any(f"Exec=/bin/sh /var/lib/ccs/pkg/{cur}/bin/ccs-play {gid}\n" in t for t in pl), gid)
        self.assertTrue(any("clover-kachikachi-wr" in t for t in ds.values()), "the NES games keep Nintendo's own emulator")
        copy = os.path.join(root, "var", "lib", "ccs", "pkg", cur)
        for gid in self.snes_ok(): self.assertTrue(os.path.isfile(os.path.join(copy, "play", gid + ".json")))

    def test_32_super_nes_classic_installs_every_game_through_the_player_and_removes_it(self):
        self.supplied()
        for mod in (False, True):
            root = self.stand_in("snes-usa"); before = tree(root); stock = CI.stock_digest(root)
            p = self.plan(SNES, mod=mod); r = self.run_inst(root, p); self.assertEqual(r["result"], "installed", (mod, r))
            self.assertTrue(CI.verify_installed(CI.FakeConsole(root), p)["verified"]); self.assertEqual(CI.stock_digest(root), stock, "the built-in games and their saves as they were")
            ds = self.desktops(root); ours = {k: t for k, t in ds.items() if "/bin/ccs-play " in t}
            self.assertEqual(len(ours), 4, (mod, sorted(ds))); self.assertFalse(any("clover-kachikachi" in t for t in ours.values()))
            where = "games" if not mod else "pkg"
            self.assertTrue(all(f"Exec=/bin/sh /var/lib/ccs/{where}/" in t for t in ours.values()), (mod, list(ours.values())[:1]))
            self.assertFalse(any(k.endswith((".nes", ".sfc", ".sfrom")) and "/games/snes-usa/" in k for k in changes(before, tree(root))), "no game file in an entry")
            rv = CI.uninstall_plan(CI.FakeConsole(root)); self.assertTrue(rv["ok"], rv); u = CI.uninstall(CI.FakeConsole(root), expect=rv["hash"]); self.assertTrue(u["ok"], u)
            self.assertEqual([k for k in self.desktops(root) if "/bin/ccs-play " in self.desktops(root)[k]], [], mod)
            self.assertEqual(CI.stock_digest(root), stock)

# ---------------------------------------------------------------- the launcher, under hakchi's BusyBox 1.29 (qemu-arm in WSL)
FID = os.path.join(REPO, "tools", "console-worker", "CcsWorker.Tests", "fidelity")
def wpath(p: str) -> str:
    p = os.path.abspath(p); return "/mnt/" + p[0].lower() + p[2:].replace("\\", "/") if os.name == "nt" else p
LAUNCH = r"""set -u
SIM=$(bash "@FID@/setup.sh") || { echo "UNAVAILABLE"; exit 0; }
HB="$SIM/.hkbin"; R="$SIM/r"; C=0123456789abcdef.01234567
mkdir -p "$SIM/stubs" "$R/var/lib/ccs/pkg/$C/bin" "$R/var/lib/ccs/pkg/$C/play" "$R/var/lib/ccs/pkg/$C/config" "$R/tmp"
cat > "$SIM/stubs/lsof" <<'EOF'
#!/bin/sh
F="${0%/stubs/lsof}/fb-held"
if [ -f "$F" ]; then h=$(cat "$F"); if [ "$h" = always ]; then echo "123 /dev/fb0"; elif [ "$h" -gt 0 ] 2>/dev/null; then echo $((h - 1)) > "$F"; echo "123 /dev/fb0"; fi; fi
exit 0
EOF
chmod 755 "$SIM/stubs/lsof"
cp "@IN@/ccs-play" "$R/var/lib/ccs/pkg/$C/bin/ccs-play"
cat > "$R/var/lib/ccs/pkg/$C/bin/ccs-player-armv7" <<'EOF'
#!/bin/sh
D="${0%/bin/ccs-player-armv7}"; printf '%s\n' "$@" > "$D/../args.$$"; mv "$D/../args.$$" "$D/../args"; sleep 2; exit 7
EOF
chmod 755 "$R/var/lib/ccs/pkg/$C/bin/ccs-player-armv7"
echo '{}' > "$R/var/lib/ccs/pkg/$C/play/g1.json"; echo 'key 304 a' > "$R/var/lib/ccs/pkg/$C/config/controller-map.txt"
mkdir -p "$R/var/lib/ccs/games"; cp -r "$R/var/lib/ccs/pkg/$C" "$R/var/lib/ccs/games/$C"
mkdir -p "$R/var/lib/ccs/pkg/current/bin" "$R/other/$C"; cp -r "$R/var/lib/ccs/pkg/$C/." "$R/var/lib/ccs/pkg/current/"; cp -r "$R/var/lib/ccs/pkg/$C/." "$R/other/$C/"
ln -s "$R/var/lib/ccs/games/$C" "$R/var/lib/ccs/pkg/fedcba9876543210.01234567"
run(){   # $1 label, $2 the launcher's path, $3 the game id: hakchi's BusyBox sh, its applets only (and the lsof stand-in)
  rm -f "$R/var/lib/ccs/pkg/args" "$R/var/lib/ccs/games/args" "$R/other/args"
  ( cd "$SIM" && env -i HOME=/ PATH="$SIM/stubs:$HB" CCS_ROOT="$R" "$HB/sh" "$2" "$3" > "$SIM/out" 2>&1 ); rc=$?
  a=""; for f in "$R/var/lib/ccs/pkg/args" "$R/var/lib/ccs/games/args" "$R/other/args"; do [ -f "$f" ] && a="$a$(tr '\n' ' ' < "$f")"; done
  echo "CASE $1 rc=$rc args=[$a] out=[$(tr '\n' ' ' < "$SIM/out")] link=[$(readlink "$R/tmp/ccs/pkg" 2>/dev/null)] hb=[$([ -f "$R/tmp/.heartbeat" ] && echo yes)] dirs=[$([ -d "$R/var/lib/ccs/data/saves" ] && [ -d "$R/tmp/ccs/logs" ] && echo yes)]"
  rm -f "$R/tmp/.heartbeat"
}
P="$R/var/lib/ccs/pkg/$C/bin/ccs-play"
run ok "$P" g1
run games "$R/var/lib/ccs/games/$C/bin/ccs-play" g1
echo 3 > "$SIM/fb-held"; run wait "$P" g1; echo "LEFT $(cat "$SIM/fb-held")"
echo always > "$SIM/fb-held"; run busy "$P" g1; rm -f "$SIM/fb-held"
run dots "$P" ../g1
run slash "$P" a/b
run empty "$P" ""
run hidden "$P" .g1
run long "$P" aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
run nosession "$P" g2
run current "$R/var/lib/ccs/pkg/current/bin/ccs-play" g1
run elsewhere "$R/other/$C/bin/ccs-play" g1
run linked "$R/var/lib/ccs/pkg/fedcba9876543210.01234567/bin/ccs-play" g1
chmod 644 "$R/var/lib/ccs/pkg/$C/bin/ccs-player-armv7"; run noplayer "$P" g1
bash "@FID@/teardown.sh" "$SIM"
"""

class Launcher(unittest.TestCase):
    """the launcher an Original Menu entry runs (console_package.PLAY_LAUNCHER), as the console's menu runs it: /bin/sh is hakchi's BusyBox 1.29"""
    @classmethod
    def setUpClass(cls):
        if not os.path.isfile(os.path.join(FID, "setup.sh")): raise unittest.SkipTest("the fidelity stand-in is not in this tree")
        if not (os.environ.get("CCS_H0_ROOTFS") and os.environ.get("CCS_H0_INITRAMFS")): raise unittest.SkipTest("CCS_H0_ROOTFS and CCS_H0_INITRAMFS are not set")
        d = tempfile.mkdtemp(prefix="launch-", dir=_T)
        with open(os.path.join(d, "ccs-play"), "wb") as f: f.write(CPK.PLAY_LAUNCHER.encode())
        s = os.path.join(d, "run.sh")
        with open(s, "w", newline="\n") as f: f.write(LAUNCH.replace("@FID@", wpath(FID)).replace("@IN@", wpath(d)))
        env = dict(os.environ); w = [x for x in env.get("WSLENV", "").split(":") if x and not x.startswith(("CCS_H0_ROOTFS", "CCS_H0_INITRAMFS"))]
        env["WSLENV"] = ":".join(w + ["CCS_H0_ROOTFS/u", "CCS_H0_INITRAMFS/u"]) if os.name == "nt" else env.get("WSLENV", "")
        cmd = ["wsl.exe", "bash", wpath(s)] if os.name == "nt" else ["bash", s]
        try: r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=900, env=env)
        except (OSError, subprocess.TimeoutExpired) as e: raise unittest.SkipTest(f"WSL did not run: {e}")
        if "UNAVAILABLE" in r.stdout: raise unittest.SkipTest("qemu-arm or the console files are not there")
        said = (r.stdout + r.stderr).replace("\x00", "")
        if "CASE " not in said and "Wsl/" in said: raise unittest.SkipTest("WSL did not start: " + " ".join(said.split())[:300])   # WSL's own error, not the launcher's
        cls.out = r.stdout; cls.cases = {}
        for line in r.stdout.splitlines():
            if line.startswith("CASE "): k, rest = line[5:].split(" ", 1); cls.cases[k] = rest
        cls.left = next((l[5:].strip() for l in r.stdout.splitlines() if l.startswith("LEFT ")), "")
    def case(self, k): self.assertIn(k, self.cases, self.out[-2000:]); return self.cases[k]
    def test_40_one_game_of_the_copy_in_the_player(self):
        c = self.case("ok"); self.assertIn("rc=7 ", c, "the player's own exit code")
        R = "/tmp/ccsfid-"
        self.assertRegex(c, r"args=\[--session \S+/r/tmp/ccs/pkg/play/g1\.json --trace \S+/r/tmp/ccs/logs/trace\.jsonl --report \S+/r/tmp/ccs/logs/report\.json --map \S+/r/tmp/ccs/pkg/config/controller-map\.txt \]")
        self.assertRegex(c, r"link=\[\S+/r/var/lib/ccs/pkg/0123456789abcdef\.01234567\]"); self.assertIn("hb=[yes]", c); self.assertIn("dirs=[yes]", c); self.assertIn(R, c)
        g = self.case("games"); self.assertIn("rc=7 ", g); self.assertRegex(g, r"link=\[\S+/r/var/lib/ccs/games/0123456789abcdef\.01234567\]")
    def test_41_it_waits_while_the_screen_is_held(self):
        self.assertIn("rc=7 ", self.case("wait")); self.assertEqual(self.left, "0")
        b = self.case("busy"); self.assertIn("rc=6 ", b); self.assertIn("args=[]", b); self.assertIn("the screen is still in use", b)
    def test_42_refused_before_anything(self):
        for k, rc, words in (("dots", 2, "not a game id"), ("slash", 2, "not a game id"), ("empty", 2, "not a game id"), ("hidden", 2, "not a game id"), ("long", 2, "not a game id"),
                             ("nosession", 4, "not in the package"), ("current", 3, "not a package copy"), ("elsewhere", 3, "not a package copy"), ("linked", 4, "not in the package"),
                             ("noplayer", 4, "not in the package")):
            c = self.case(k); self.assertIn(f"rc={rc} ", c, k); self.assertIn("args=[]", c, k); self.assertIn(words, c, k)

if __name__ == "__main__":
    try: unittest.main(verbosity=2)
    finally: shutil.rmtree(_T, ignore_errors=True)
