r"""The platform registry and its boundaries in the Windows app's backend and on the website.
  registry      platform_ids.py carries tools/platform/ccs-platform-registry.json byte for byte; what it hands out is a copy
  vectors       tools/platform/target-vectors.json decided as expected here, and (with Node.js) by the website's platform-ids.js as
                build_html.py builds it: the same decisions in both (the C# engine runs the same vectors: CcsBackup.Tests --only platform)
  NES unchanged files written now carry no ccs_target (.ccs packages, Game Saves files); files without one, and files with an explicit
                NES target, read exactly as before
  boundaries    a .ccs package, a collection (HOME configuration, the page's handoff), a console package plan, a Game Saves file and a
                worker request that name a game system this version does not have, or a reserved core, boot option, provider or capability,
                are refused with the plain reason; the Super NES game system is accepted where a game's content is checked, and a game
                listed for one system whose game file is the other's is not used
  inputs        the NES controller definition is the eight actions the players already use, in their order
  build         only the supported core is vendored and pinned as the registry says; no other core, nothing for the reserved one
  claims        what pages, windows and Help say about the Super NES is true: no Super NES Classic save conversion is offered, and no
                game needing a chip the player refuses is said to play (the page refuses exactly the player's chips); the recovery
                programs have no input that names a system or provider
  python tools/companion/test_platform_ids.py      Exit 0 = PASS (a missing Node.js skips only the website half, and says so)."""
from __future__ import annotations
import hashlib, io, json, os, re, shutil, subprocess, sys, tempfile, unittest, zipfile
HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path[:0] = [HERE, os.path.join(HERE, "..", "rom-pipeline")]
_SCRATCH = tempfile.mkdtemp(prefix="ccs-platform-data-")   # the games records the readers consult: a scratch folder, never this computer's own
__import__("atexit").register(shutil.rmtree, _SCRATCH, True)
os.environ.setdefault("CCS_PERSONAL_DIR", os.path.join(_SCRATCH, "personal")); os.environ.setdefault("CCS_STUDIO_DATA", os.path.join(_SCRATCH, "data"))
import platform_ids as P
import ccs_package as cp
import test_ccs_package as TCP
PLATFORM = os.path.join(REPO, "tools", "platform"); STUDIO = os.path.join(REPO, "tools", "rom-pipeline", "studio")
VECTORS = json.load(open(os.path.join(PLATFORM, "target-vectors.json"), encoding="utf-8"))["vectors"]
SNES_TARGET = {"schema": "ccs-target/1", "game_system": "snes"}
OTHER_SYSTEM_TEXT = __import__("ccs_l10n").T("studio.snes_files.collection_other_system")

def decide_py(v: dict) -> dict:
    if "request" in v: return P.check_request(v["request"])
    doc = v["doc"]; lists = [doc.get(v["entries"])] if v.get("entries") else []
    return P.resolve_target(doc, v["doc_kind"], *lists)

def expected(v: dict, d: dict) -> bool:
    ok = d["code"] == v["expect"] and d["ok"] == (v["expect"] == "ok")
    if ok and "legacy" in v: ok = d["legacy"] == v["legacy"]
    if ok and "target" in v: ok = d["target"] == v["target"]
    if ok and not d["ok"]: ok = bool(d["text"]) and "snes" not in d["text"].lower()
    return ok

def platform_js() -> str:
    """platform-ids.js exactly as build_html.py puts it into the page (its own _platform_registry, run from its source)"""
    import ast
    src = open(os.path.join(REPO, "tools", "rom-pipeline", "build_html.py"), encoding="utf-8").read()
    fn = next(n for n in ast.parse(src).body if isinstance(n, ast.FunctionDef) and n.name == "_platform_registry")
    ns = {"os": os, "json": json, "__file__": os.path.join(REPO, "tools", "rom-pipeline", "build_html.py")}
    exec(compile(ast.Module(body=[fn], type_ignores=[]), "build_html._platform_registry", "exec"), ns)
    assert "part(\"platform-ids.js\").replace(\"__PLATFORM__\", _platform_registry())" in src, "build_html.py no longer builds platform-ids.js into the page"
    return open(os.path.join(STUDIO, "platform-ids.js"), encoding="utf-8").read().replace("__PLATFORM__", ns["_platform_registry"]())

class T(unittest.TestCase):
    def setUp(self): self.tmp = tempfile.mkdtemp(prefix="ccs-platform-")
    def tearDown(self): shutil.rmtree(self.tmp, ignore_errors=True)

    # ---- the registry
    def test_registry_is_the_file(self):
        raw = open(os.path.join(PLATFORM, "ccs-platform-registry.json"), "rb").read()
        self.assertEqual(P.REGISTRY_TEXT.encode("utf-8"), raw)
        self.assertEqual(P.registry_sha256(), hashlib.sha256(raw).hexdigest())

    def test_registry_cannot_be_changed_through_what_it_hands_out(self):
        e = P.entry("boot-option", "ccs-snes"); e["status"] = "supported"
        lst = P.entries(); [x.update(status="supported") for x in lst]
        self.assertFalse(P.allowed("boot-option", "ccs-snes")); self.assertFalse(P.allowed("capability", "snes-stock-save-conversion")); self.assertFalse(P.allowed("core", "snes-unselected"))
        self.assertEqual(P.supported_ids("game-system"), ["nes", "snes"]); self.assertEqual(P.supported_ids("core"), ["fceumm", "supafaust"]); self.assertEqual(P.supported_ids("physical-model"), ["nes-classic-edition", "snes-classic-edition"])
        os.environ["CCS_ENABLE_SNES"] = "1"
        try: self.assertFalse(P.allowed("boot-option", "ccs-snes"), "no environment variable opens a reserved entry")
        finally: os.environ.pop("CCS_ENABLE_SNES", None)
        self.assertTrue(all(not P.allowed(x["kind"], x["id"]) for x in P.entries() if x["status"] == "reserved"))

    def test_vectors_python(self):
        bad = [(v["name"], decide_py(v)["code"]) for v in VECTORS if not expected(v, decide_py(v))]
        self.assertGreaterEqual(len(VECTORS), 30); self.assertEqual(bad, [])

    def test_vectors_website(self):
        node = shutil.which("node")
        if not node: self.skipTest("Node.js is not installed: the website half of the shared vectors was NOT run")
        js = platform_js() + "\n;const V=JSON.parse(" + json.dumps(json.dumps(VECTORS)) + ");\nconst out=V.map(v=>{ let d; if(v.request) d=ccsTargetRequest(v.request); else { const doc=JSON.parse(JSON.stringify(v.doc)); d=ccsTargetResolve(doc, v.doc_kind, ...(v.entries?[doc[v.entries]]:[])); } return {name:v.name, ok:d.ok, code:d.code, legacy:d.legacy, target:d.target, text:d.text}; });\n" \
             "out.push({name:'__inputs', actions:ccsInputActions('nes-pad'), snes:ccsInputActions('snes-pad'), allowedSnes:ccsAllowed('game-system','snes'), board:ccsModelForBoard('dp-nes'), board2:ccsModelForBoard('dp-shvc')});\nprocess.stdout.write(JSON.stringify(out));\n"
        # the vectors are JSON.parse'd, as the page reads every file: a "__proto__" key stays an own key there
        f = os.path.join(self.tmp, "vectors.js"); open(f, "w", encoding="utf-8").write(js)
        r = subprocess.run([node, f], capture_output=True, text=True, encoding="utf-8", timeout=60)
        self.assertEqual(r.returncode, 0, r.stderr[-800:])
        got = json.loads(r.stdout); extra = got.pop()
        bad = [g["name"] + " -> " + str(g["code"]) for v, g in zip(VECTORS, got) if not expected(v, g)]
        self.assertEqual(bad, [])
        for v, g in zip(VECTORS, got):   # the very same decision as here, field by field
            p = decide_py(v); self.assertEqual((g["ok"], g["code"], g["legacy"], g["target"]), (p["ok"], p["code"], p["legacy"], p["target"]), v["name"])
        self.assertEqual(extra["actions"], ["up", "down", "left", "right", "a", "b", "select", "start"]); self.assertEqual(len(extra["snes"]), 12)
        self.assertTrue(extra["allowedSnes"]); self.assertEqual(extra["board"], "nes-classic-edition"); self.assertIsNone(extra["board2"])

    def test_page_readers_ask_the_registry(self):
        """each page reader of a file that can carry ccs_target calls the shared rule before using the file (the rule itself: test_vectors_website)"""
        want = {"ccs.js": ["ccsTargetResolve(man,'ccs-package')", "ccsTargetResolve(data,'collection',data.selections,data.games,data.personal_library)"],
                "studio.js": ["ccsTargetResolve(m,'collection',m.selections,m.games,m.personal_library)"],
                "collections.js": ["ccsTargetResolve(obj,'collection',obj.selections,obj.games,obj.personal_library)"],
                "saves-transfer.js": ["ccsTargetResolve(man,'game-saves',man.games)"]}
        for f, calls in want.items():
            t = open(os.path.join(STUDIO, f), encoding="utf-8").read()
            for c in calls: self.assertIn(c, t, f)
        js = platform_js(); self.assertNotIn("__PLATFORM__", js); self.assertNotIn("localStorage", js); self.assertNotIn("location", js)
        # the page is one script: a name declared here and again in another part would silently replace one of them
        noblock = lambda t: re.sub(r"/\* ccs-l10n:begin \*/.*?/\* ccs-l10n:end \*/", "", t, flags=re.S)   # a generated message block keeps its names inside its own closure
        mine = re.findall(r"^function\s+([A-Za-z_$][\w$]*)", noblock(open(os.path.join(STUDIO, "platform-ids.js"), encoding="utf-8").read()), re.M)
        self.assertGreaterEqual(len(mine), 10)
        clash = []
        for f in sorted(os.listdir(STUDIO)):
            if not f.endswith(".js") or f == "platform-ids.js": continue
            t = noblock(open(os.path.join(STUDIO, f), encoding="utf-8").read())
            clash += [f"{n} in {f}" for n in mine if re.search(r"\bfunction\s+%s\b|\b(?:const|let|var|class)\s+%s\b|,\s*%s\s*=[^=]" % (n, n, n), t)]
        self.assertEqual(clash, [], "a platform-ids.js name is declared again in another part of the page")

    # ---- inputs: the NES definition is what the players already use
    def test_nes_input_definition_is_the_existing_actions(self):
        want = P.input_actions("nes-pad"); self.assertEqual(want, ["up", "down", "left", "right", "a", "b", "select", "start"])
        cp_js = open(os.path.join(STUDIO, "ccs-play.js"), encoding="utf-8").read(); play_js = open(os.path.join(STUDIO, "play.js"), encoding="utf-8").read()
        m = re.search(r"const CP_ACT=\[([^\]]*)\]", cp_js); acts = [x.strip(" '\"") for x in m.group(1).split(",")]
        self.assertEqual(acts[:8], want); self.assertEqual(sorted(acts), sorted(P.input_actions("snes-pad")), "the player's actions are the Super NES controller's (its first eight the NES controller's)")
        m = re.search(r"const PLAY_ACTIONS=\[(.*?)\];", play_js); self.assertEqual(re.findall(r"\['([a-z]+)',", m.group(1)), want)
        snes = P.input_actions("snes-pad"); self.assertTrue(set(want) <= set(snes) and {"x", "y", "l", "r"} <= set(snes)); self.assertTrue(P.allowed("input", "snes-pad"))

    # ---- NES files: unchanged, and read as before
    def _package(self, man_patch=lambda m: m, coll_patch=lambda c: c) -> str:
        rom, sha = TCP.make_rom("platform-a"); vid = sha[:16]
        return TCP.craft(os.path.join(self.tmp, "p-%d.ccs" % len(os.listdir(self.tmp))), coll_patch(TCP.collection([vid])), {vid: rom}, man_patch=man_patch)

    def test_ccs_package_nes_unchanged_snes_by_content(self):
        rom, sha = TCP.make_rom("platform-w"); vid = sha[:16]; rp = os.path.join(self.tmp, "w.nes"); open(rp, "wb").write(rom)
        out = os.path.join(self.tmp, "written.ccs")
        cp.write(out, collection=TCP.collection([vid]), roms=[{"version_id": vid, "path": rp, "title": "A"}])
        with zipfile.ZipFile(out) as z: man = json.loads(z.read(cp.MANIFEST)); coll = json.loads(z.read("collection.json"))
        self.assertNotIn("ccs_target", man); self.assertNotIn("ccs_target", coll)
        self.assertTrue(all("game_system" not in r and "payload_sha1" not in r for r in man["roms"]["included"]), "an NES package's records are as before")
        self.assertTrue(cp.inspect(out)["ok"], "a package written now reads as before")
        self.assertTrue(cp.inspect(self._package())["ok"], "a package without ccs_target is NES")
        self.assertTrue(cp.inspect(self._package(lambda m: dict(m, ccs_target={"schema": "ccs-target/1", "game_system": "nes", "core": "fceumm"})))["ok"], "an explicit NES target reads")
        # Super NES: a game file that is one by its content is accepted beside NES games, in the manifest and the collection
        srom, ssha = TCP.make_snes("platform-snes"); sid = "p_" + ssha[:16]
        mixed = dict(TCP.collection([vid, sid]), selections=[{"version_id": vid, "title": "N"}, {"version_id": sid, "title": "S", "game_system": "snes"}])
        info = cp.inspect(TCP.craft(os.path.join(self.tmp, "mixed.ccs"), mixed, {vid: rom, sid: srom}))
        self.assertTrue(info["ok"], info.get("problems")); self.assertEqual({r["version_id"]: r.get("game_system", "nes") for r in info["roms"]}, {vid: "nes", sid: "snes"})
        self.assertTrue(cp.inspect(TCP.craft(os.path.join(self.tmp, "snes-target.ccs"), dict(TCP.collection([sid]), ccs_target=SNES_TARGET), {sid: srom}, man_patch=lambda m: dict(m, ccs_target=SNES_TARGET)))["ok"],
                        "a package that names Super NES as its game system reads")
        for what, kw in (("the manifest names the reserved core", {"man_patch": lambda m: dict(m, ccs_target={"schema": "ccs-target/1", "core": "snes-unselected"})}),
                         ("a game system this version does not have", {"coll_patch": lambda c: dict(c, selections=[dict(s, game_system="n64") for s in c["selections"]])}),
                         ("the reserved boot option", {"man_patch": lambda m: dict(m, ccs_target={"schema": "ccs-target/1", "boot_option": "ccs-snes"})}),
                         ("a newer target schema", {"man_patch": lambda m: dict(m, ccs_target={"schema": "ccs-target/2"})})):
            with self.assertRaises(cp.PackageError, msg=what) as cm: cp.inspect(self._package(**kw))
            self.assertEqual(str(cm.exception), P.DOCUMENT_TEXT, what)
        # a game listed as Super NES whose file is an NES game (and the other way round) is never used as the other system
        for what, kw in (("an NES game listed as Super NES", {"coll_patch": lambda c: dict(c, selections=[dict(s, game_system="snes") for s in c["selections"]])}),):
            with self.assertRaises(cp.PackageError, msg=what) as cm: cp.inspect(self._package(**kw))
            self.assertNotEqual(str(cm.exception), P.DOCUMENT_TEXT, what)
        wrong = dict(TCP.collection([sid]), selections=[{"version_id": sid, "title": "S", "game_system": "nes"}])
        with self.assertRaises(cp.PackageError): cp.inspect(TCP.craft(os.path.join(self.tmp, "wrong.ccs"), wrong, {sid: srom}))

    def test_collection_configuration_refused(self):
        from native_home import config as CF
        man = TCP.collection(["0123456789abcdef"])
        for bad in (dict(man, ccs_target={"schema": "ccs-target/1", "game_system": "n64"}), dict(man, selections=[dict(man["selections"][0], game_system="n64")]),
                    dict(man, ccs_target={"schema": "ccs-target/1", "core": "snes-unselected"})):
            with self.assertRaises(CF.ConfigError) as cm: CF.resolve(bad, {"theme": "x"})
            self.assertEqual(str(cm.exception), P.DOCUMENT_TEXT)
        for fine in (man, dict(man, ccs_target=SNES_TARGET), dict(man, selections=[dict(man["selections"][0], game_system="snes")])):   # a Super NES game: on to the next check
            with self.assertRaises(CF.ConfigError) as cm: CF.resolve(fine, {"theme": "not-a-theme"})
            self.assertNotEqual(str(cm.exception), P.DOCUMENT_TEXT, "a collection of supported systems goes on to the next check, as before")
        pid = "p_" + "1" * 16   # a person's own NES game (its record carried with the collection) listed as Super NES: not configured
        other = dict(man, selections=[{"version_id": pid, "game_system": "snes"}], personal_library=[{"id": pid, "content_sha256": "1" * 64}])
        with self.assertRaises(CF.ConfigError) as cm: CF.resolve(other, {"theme": "not-a-theme"})
        self.assertEqual(str(cm.exception), OTHER_SYSTEM_TEXT)

    def test_page_handoff_refused(self):
        env = dict(os.environ, CCS_STUDIO_DATA=os.path.join(self.tmp, "data"), CCS_COMPANION_CONFIG=os.path.join(self.tmp, "none.json"), CCS_STUDIO_SITE=os.path.join(self.tmp, "site"),
                   CCS_PERSONAL_DIR=os.path.join(self.tmp, "personal"))
        code = ("import json,sys; sys.path.insert(0, %r); import ccs_backend as N\n"
                "c={'schema':'nes-classic-collection/4','selections':[{'version_id':'0123456789abcdef'}]}\n"
                "p='p_'+'2'*16\n"
                "out=[N.handoff_validate({'id':'abcdefgh1','collection':c})[1], N.handoff_validate({'id':'abcdefgh2','collection':dict(c, ccs_target={'schema':'ccs-target/1','game_system':'snes'})})[1],"
                " N.handoff_validate({'id':'abcdefgh3','collection':dict(c, selections=[{'version_id':'0123456789abcdef','game_system':'snes'}])})[1],"
                " N.handoff_validate({'id':'abcdefgh4','collection':dict(c, selections=[{'version_id':'0123456789abcdef','game_system':'n64'}])})[1],"
                " N.handoff_validate({'id':'abcdefgh5','collection':dict(c, ccs_target={'schema':'ccs-target/1','core':'snes-unselected'})})[1],"
                " N.handoff_validate({'id':'abcdefgh6','collection':dict(c, selections=[{'version_id':p,'game_system':'nes'}], personal_library=[{'id':p,'game_system':'snes'}])})[1]]\n"
                "print(json.dumps(out))") % HERE
        r = subprocess.run([sys.executable, "-I", "-c", code], capture_output=True, text=True, env=env, timeout=120)
        self.assertEqual(r.returncode, 0, r.stderr[-800:])
        ok, snes, game, unknown, reserved, other = json.loads(r.stdout.strip().splitlines()[-1])
        self.assertEqual((ok, snes, game), ("", "", ""), "NES, a Super NES collection and a Super NES game are taken")
        self.assertEqual(unknown, P.DOCUMENT_TEXT); self.assertEqual(reserved, P.DOCUMENT_TEXT)
        self.assertEqual(other, OTHER_SYSTEM_TEXT, "a Super NES game listed as NES is not taken")

    def test_console_package_plan_refused(self):
        from console_engine import ccs_install as CI
        from test_ccs_install import make_package
        ok = make_package(os.path.join(self.tmp, "nes"))
        self.assertTrue(CI.build_plan(ok), "a console package without ccs_target is planned as before")
        def with_target(tgt):
            d = make_package(os.path.join(self.tmp, "x-%d" % len(os.listdir(self.tmp))))
            m = json.load(open(os.path.join(d, "MANIFEST.json"))); m["ccs_target"] = tgt; json.dump(m, open(os.path.join(d, "MANIFEST.json"), "w")); return d
        for tgt in (SNES_TARGET, {"schema": "ccs-target/1", "physical_model": "snes-classic-edition"}):   # Super NES games, and the Super NES Classic: the method both consoles use
            self.assertTrue(CI.build_plan(with_target(tgt)), tgt)
        for tgt in ({"schema": "ccs-target/1", "game_system": "n64"}, {"schema": "ccs-target/1", "core": "snes-unselected"}, {"schema": "ccs-target/1", "boot_option": "ccs-snes"},
                    {"schema": "ccs-target/1", "method": "ccs-nucleus-unknown"}, {"schema": "ccs-target/1", "physical_model": "snes-classic-edition", "firmware": "nintendo-nes-classic"}):
            with self.assertRaises(CI.PlanError, msg=tgt) as cm: CI.build_plan(with_target(tgt))
            self.assertEqual(str(cm.exception), P.DOCUMENT_TEXT)

    def test_console_identity_is_the_model_its_board_and_region_name(self):
        from console_engine import ccs_install as CI
        base = {"hwid": "sim-0005", "kernel": CI.SUPPORTED["kernel"], "hakchi": CI.SUPPORTED["hakchi"], "can_interact": True, "custom_firmware": False, "data_mount": CI.DATA_MOUNT}
        # hakchi's system code is $sftype-$sfregion (its softwareCheck: REGION EUR is eur, anything else on an NES Classic is usa)
        for system, board, region, model in (("nes-usa", "dp-nes", "EUR_USA", "nes-classic-edition"), ("nes-eur", "dp-nes", "EUR", "nes-classic-edition"), ("snes-usa", "dp-shvc", "USA", "snes-classic-edition"), ("snes-eur", "dp-shvc", "EUR", "snes-classic-edition")):
            self.assertEqual(CI.check_device(base | {"system": system, "board": board, "region": region})["model"], model)
        for system, board, region in (("snes-usa", None, None), ("snes-usa", "dp-nes", "USA"), ("shvc-jpn", "dp-shvc", "JPN"), ("nes-usa", "dp-shvc", "USA"), ("hvcj-jpn", "dp-hvcj", "JPN"),
                                      ("nes-usa", "dp-nes", "EUR"), ("nes-eur", "dp-nes", "EUR_USA"), ("nes-jpn", "dp-nes", "JPN")):
            with self.assertRaises(CI.Refused, msg=(system, board, region)): CI.check_device(base | {"system": system, "board": board, "region": region})   # no model, another model, or not a supported one
        # a change on a Super NES Classic needs the registry's own capability for its add-ons; reserved here, so it is refused with its reason
        why = CI.model_refusal("snes-classic-edition")
        self.assertEqual(why is None, P.allowed("capability", "snes-classic-addons")); self.assertIsNone(CI.model_refusal("nes-classic-edition"))
        if why: self.assertIn(P.entry("capability", "snes-classic-addons")["reason"].rstrip("."), why)

    def test_worker_request_refused(self):
        from console_engine.worker import Worker
        w = Worker(os.path.join(self.tmp, "worker"), out=io.StringIO())
        def ask(args):
            w.out = io.StringIO(); w.handle(json.dumps({"v": 1, "id": "x", "cmd": "capabilities", "args": args})); return json.loads(w.out.getvalue().strip().splitlines()[-1])
        self.assertEqual(ask({})["event"], "result", "a request that names nothing: as before")
        self.assertEqual(ask({"game_system": "nes", "capability": "nes-gameplay"})["event"], "result")
        for args in ({"physical_model": "snes-classic-edition"}, {"capability": "snes-classic-backup"}, {"capability": "snes-classic-restore"}, {"capability": "snes-classic-preparation"},
                     {"capability": "snes-classic-return"}, {"capability": "snes-classic-rescue"}, {"capability": "snes-classic-developer"}, {"capability": "snes-classic-files"},
                     {"capability": "snes-classic-composition"}, {"capability": "snes-classic-addons"}, {"capability": "snes-classic-firmware"}, {"capability": "snes-classic-community"}):   # the console hardware, its supported operations
            self.assertEqual(ask(args)["event"], "result", args)
        for args in ({"capability": "snes-gameplay"}, {"game_system": "snes"}, {"ccs_target": SNES_TARGET}, {"input": "snes-pad"}, {"provider": {"kind": "core", "id": "supafaust"}}):   # Super NES games
            self.assertEqual(ask(args)["event"], "result", args)
        for args in ({"provider": {"kind": "core", "id": "snes-unselected"}}, {"boot_option": "ccs-snes"}, {"capability": "snes-stock-save-conversion"}):
            r = ask(args); self.assertEqual((r["event"], r["code"]), ("error", "unsupported-target"), args); self.assertEqual(r["text"], P.REQUEST_TEXT)
        w.out = io.StringIO(); w.handle(json.dumps({"v": 1, "id": "p", "cmd": "plan", "args": {"manifest": dict(TCP.collection(["0123456789abcdef"]), ccs_target=SNES_TARGET)}}))
        r = json.loads(w.out.getvalue().strip().splitlines()[-1]); self.assertNotEqual(r.get("code"), "unsupported-target", "a plan request whose collection names Super NES goes on to the plan's own checks")

    def test_game_saves_refused_and_unchanged(self):
        import saves_transfer as st
        def z(man, members=()):
            p = os.path.join(self.tmp, "gs-%d.zip" % len(os.listdir(self.tmp)))
            with zipfile.ZipFile(p, "w") as f:
                f.writestr(st.MANIFEST, json.dumps(man))
                for n, b in members: f.writestr(n, b)
            return p
        base = {"schema": st.SCHEMA, "platform": "web-wasm32", "games": []}
        self.assertEqual(st.read(z(base))["manifest"]["games"], [], "a Game Saves file without ccs_target reads as before")
        self.assertTrue(st.read(z(dict(base, ccs_target={"schema": "ccs-target/1", "game_system": "nes"}))))
        sha = hashlib.sha256(b"synthetic game").hexdigest(); cart = b"\x5a" * 8192
        game = {"content_sha256": sha, "title": "T", "files": [{"name": "cart.sav", "bytes": len(cart), "sha256": hashlib.sha256(cart).hexdigest(), "kind": "cart"}]}
        self.assertTrue(st.read(z(dict(base, games=[game]), [(f"saves/{sha}/cart.sav", cart)])))
        for fine in (dict(base, ccs_target=SNES_TARGET, games=[game]), dict(base, games=[dict(game, game_system="snes")])):   # a Super NES game's saves: read
            self.assertTrue(st.read(z(fine, [(f"saves/{sha}/cart.sav", cart)])))
        for bad in (dict(base, ccs_target={"schema": "ccs-target/1", "game_system": "n64"}), dict(base, games=[dict(game, game_system="n64")]),
                    dict(base, ccs_target={"schema": "ccs-target/1", "capability": "snes-stock-save-conversion"})):
            with self.assertRaises(st.SavesError) as cm: st.read(z(bad, [(f"saves/{sha}/cart.sav", cart)] if bad.get("games") else []))
            self.assertEqual(str(cm.exception), P.DOCUMENT_TEXT)
        self.assertNotIn("ccs_target", open(os.path.join(HERE, "saves_transfer.py"), encoding="utf-8").read().split("def export", 1)[1].split("def _member", 1)[0], "export writes no ccs_target (its files stay as they were)")

    # ---- build and licensing: only the supported core
    def test_only_the_supported_core_is_vendored(self):
      third = os.path.join(REPO, "tools", "player", "third_party")
      for core_id, define, name in (("fceumm", "GP_CORE_BUILD", "FCEUmm"), ("supafaust", "GP_SNES_CORE_BUILD", "Supafaust")):
        core = P.entry("core", core_id)
        self.assertIn(core["pin"], open(os.path.join(REPO, core["source"], "VENDORED.md"), encoding="utf-8").read())
        # the built core: the pin with the recorded patch series, as VENDORED.md and the player (gp.h GP_CORE_BUILD) name it
        self.assertIn(core["build"], open(os.path.join(REPO, core["source"], "VENDORED.md"), encoding="utf-8").read())
        self.assertIn('#define %s "%s"' % (define, core["build"]), open(os.path.join(REPO, "tools", "player", "core", "gp.h"), encoding="utf-8").read())
        self.assertTrue(core["build"].startswith(core["pin"][:8] + "+"), core["build"])
        for n in core["notices"]: self.assertTrue(os.path.isfile(os.path.join(REPO, n)), n)
        self.assertIn(name, open(os.path.join(REPO, "THIRD_PARTY_NOTICES.md"), encoding="utf-8").read())
      if True:
        self.assertEqual(sorted(os.listdir(third)), ["fceumm", "minimp3", "sdl_gamecontrollerdb", "supafaust", "zig-runtime"], "a new third-party folder needs its registry entry (and review) first")
        # FCEUmm and Supafaust are the emulator cores: the registry's bundled cores are exactly them (the reserved placeholder bundles nothing)
        self.assertEqual([e["id"] for e in P.entries() if e["kind"] == "core" and e.get("bundled")], ["fceumm", "supafaust"])
        # minimp3 is not a core: the MP3 decoder vendored for the console player's optional HOME Music as MP3 build (built for its proof,
        # not shipped). As reviewed when it was added: its pinned commit, its files unchanged (each SHA-256 VENDORED.md records), its
        # CC0 license and its notice; compiled only by core/gp_mp3.c and only in a build made with -DGP_HOME_MP3
        import hashlib
        mp3d = os.path.join(third, "minimp3"); mp3 = open(os.path.join(mp3d, "VENDORED.md"), encoding="utf-8").read(); pin = re.search(r"commit `([0-9a-f]{40})`", mp3).group(1)
        self.assertNotIn("minimp3", [e["id"] for e in P.entries() if e["kind"] == "core"])
        recorded = dict(re.findall(r"`([A-Za-z0-9_.]+)`[^`\n]*SHA-256 `([0-9a-f]{64})`", mp3))
        self.assertEqual(sorted(recorded), ["LICENSE", "minimp3.h", "minimp3_ex.h"], recorded)
        self.assertEqual(sorted(os.listdir(mp3d)), ["LICENSE", "VENDORED.md", "minimp3.h", "minimp3_ex.h"])
        for n, h in recorded.items():
            with open(os.path.join(mp3d, n), "rb") as f: self.assertEqual(hashlib.sha256(f.read()).hexdigest(), h, n)
        with open(os.path.join(mp3d, "LICENSE"), encoding="utf-8") as f: self.assertIn("CC0 1.0 Universal", f.read())
        with open(os.path.join(REPO, "THIRD_PARTY_NOTICES.md"), encoding="utf-8") as f: self.assertIn(f"minimp3, commit `{pin}`", f.read())
        users = []
        for r, ds, fs in os.walk(os.path.join(REPO, "tools", "player")):
            if os.path.basename(r) in ("third_party",): ds[:] = [d for d in ds if d != "minimp3"]
            for f in fs:
                if f.endswith((".c", ".h", ".zig", ".cpp")):
                    with open(os.path.join(r, f), encoding="utf-8", errors="replace") as fh:
                        if re.search(r"#\s*include\s*[<\"][^>\"]*minimp3", fh.read()): users.append(os.path.relpath(os.path.join(r, f), REPO).replace(os.sep, "/"))
        self.assertEqual(users, ["tools/player/core/gp_mp3.c"], "only the MP3 player source includes minimp3")
        with open(os.path.join(REPO, "tools", "player", "core", "gp_mp3.c"), encoding="utf-8") as f: src = f.read()
        self.assertLess(src.index("#ifdef GP_HOME_MP3"), src.index("minimp3_ex.h"), "minimp3 is compiled only in a build made with -DGP_HOME_MP3")
        snes = P.entry("core", "snes-unselected"); self.assertEqual((snes["bundled"], snes["license"], snes["pin"], snes["source"]), (False, None, None, None))
        hits = [os.path.join(r, f) for r, ds, fs in os.walk(os.path.join(REPO, "tools")) for f in fs + ds if re.search(r"snes9x|bsnes|higan|canoe|\.sfrom$|\.sfc$|\.smc$", f, re.I)]
        self.assertEqual(hits, [], "no other SNES core, firmware or game file is in the source tree")

    # ---- what people see about the Super NES is true; the recovery programs take no system
    def test_snes_claims_are_true(self):
        """the Super NES is a game system the player plays (Beetle Supafaust), and the Super NES Classic console's own tasks are supported;
        what a page, window or Help text says about them must be true: no sentence offers to convert a Super NES Classic's own (stock) saves
        (Classic Cart Studio has no such conversion), and no sentence says a game needing a chip the player refuses plays or runs (every
        sentence naming one of those chips says it cannot); the page's list of refused chips is the player's own"""
        sys.path.insert(0, os.path.join(REPO, "tools", "rom-pipeline")); import build_html as BH
        hdr = open(os.path.join(REPO, "tools", "player", "core", "gp_snes.h"), encoding="utf-8").read()
        note = hdr[hdr.index("the cartridge chip a game needs that the core does not run"):hdr.index("gp_snes_chip_unsupported")]
        player = {x.strip() for n in re.findall(r'"([^"]+)"', note) for x in n.split("/")}
        self.assertEqual({"BS-X" if c == "Satellaview (BS-X)" else c for c in BH.SNES_REFUSED_CHIPS}, player)   # the page refuses what the player refuses
        names = [re.escape(c) for c in sorted(BH.SNES_REFUSED_CHIPS | {"BS-X", "Satellaview", "SPC-7110", "OBC-1"}, key=len, reverse=True)]
        chip_re = re.compile(r"(?<![\w-])(" + "|".join(names) + r")(?![\w-])", re.I)
        system_re = re.compile(r"\b(snes|super nes|super nintendo|super famicom)\b", re.I)
        no_re = re.compile(r"\b(not|no|never|cannot|can't|without|refus\w*|unsupported)\b", re.I)
        hits = []
        def check(where, sentence):
            t = re.sub(r"<[^>]*>", "", sentence)
            if system_re.search(t) and re.search(r"\bsaves?\b", t, re.I) and re.search(r"\bconver(t|ts|ted|ting|sion|sions)\b", t, re.I) and not no_re.search(t):
                hits.append(f"{where}: offers a Super NES save conversion: {t.strip()[:140]}")
            if chip_re.search(t) and re.search(r"\b(play|plays|playing|playable|runs?|running|emulat\w*|supported|works?)\b", t, re.I) and not no_re.search(t):
                hits.append(f"{where}: says a refused chip plays: {t.strip()[:140]}")
        roots = [STUDIO, os.path.join(REPO, "tools", "console-backup", "CcsBackupUi"), os.path.join(REPO, "tools", "desktop")]
        for root in roots:
            for r, _, fs in os.walk(root):
                if os.sep + "bin" in r or os.sep + "obj" in r: continue
                for f in fs:
                    if not f.endswith((".js", ".html", ".css", ".cs", ".xaml", ".resx", ".txt")) or f == "platform-ids.js": continue
                    for line in open(os.path.join(r, f), encoding="utf-8", errors="replace"):
                        for m in re.finditer(r"[^.;<>]+[.;]?", line):
                            check(f, m.group(0))
        for f in ("build_html.py",):   # the page's own template
            for line in open(os.path.join(REPO, "tools", "rom-pipeline", f), encoding="utf-8"):
                for m in re.finditer(r"[^.;<>]+[.;]?", line): check(f, m.group(0))
        for f in sorted(os.listdir(os.path.join(REPO, "locales", "contract"))):   # every message's English
            doc = json.load(open(os.path.join(REPO, "locales", "contract", f), encoding="utf-8"))
            for k, e in doc["messages"].items():
                for v in ([e["en"]] if isinstance(e["en"], str) else [x for c, x in e["en"].items() if c not in ("select", "plural")]):
                    for m in re.finditer(r"[^.;<>]+[.;]?", v): check(f"{f} {k}", m.group(0))
        self.assertEqual(hits, [])
        self.assertNotIn("snes", P.DOCUMENT_TEXT.lower()); self.assertNotIn("snes", P.REQUEST_TEXT.lower())

    def test_recovery_programs_take_no_system_or_provider(self):
        ram = os.path.join(REPO, "tools", "console-backup", "ram")
        for f in ("ccsbr", "ccs-init", "ccsprep", "ccs-idle"):
            t = open(os.path.join(ram, f), encoding="utf-8").read().lower()
            self.assertFalse(re.search(r"\b(snes|game_system|provider|capabilit)", t), f + " names a system, provider or capability")
        br = open(os.path.join(ram, "ccsbr"), encoding="utf-8").read()
        self.assertIn('TARGETS="boot0 boot1 boot2 boot2-68 nand nanda nandb nandc nandd nande phy parttable"', br, "ccsbr's fixed targets")
        facts = open(os.path.join(REPO, "tools", "console-backup", "CcsBackup", "Device", "ConsoleFacts.cs"), encoding="utf-8").read()
        self.assertIn("var model = id.Model;", facts, "every console session's identity check asks the registry for the model (board and region)")
        models = open(os.path.join(REPO, "tools", "console-backup", "CcsBackup", "Device", "ConsoleModels.cs"), encoding="utf-8").read()
        self.assertIn("ById(Capabilities.ModelFor(board, region))", models)

if __name__ == "__main__":
    unittest.main(verbosity=2)
