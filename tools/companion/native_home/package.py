r"""Classic Cart Studio native HOME packaging (milestones N2, N3): just in time, from the user's effective configuration.

  python -m native_home.package build --collection collection.json --home home.json [--root DIR]     deployment package
  python -m native_home.package dev-full-catalog [--root DIR]                                          development only
  python -m native_home.package inspect [--root DIR]                                                   the current package

Deployment builds exactly what the configured HOME can reach in the native runtime, nothing more. N3: the user can switch
between all four themes on the console, so every theme is reachable and installed; per-game content is still only the
selected games' (the union of what the four themes draw for them):
  games         the collection's games, in the HOME order (folders and favorites are recorded, but the native runtime cannot show
                Browse or Favorites yet, so folder artwork is unreachable and not packaged)
  per game      its effective cover (user replacement > authentic art > NES-style mock cover; fitted whole; one image serves all
                four themes and Details), the shared scene of its genre as the Details backdrop (no theme's main
                HOME shows a genre scene), the catalog game's own screen behind it in Featured Shelf (snap/, the site's 256 x 240 PNG as
                it is: the HOME scales it nearest-neighbor, so it stays crisp), its effective texts (user overrides > canonical) and the
                short previews the themes show
  shared        each theme's scene, the sprites its renderer draws (with the own pixels of each one it draws over the background, for a
                HOME design's background: own_sprites.py) and its picker thumbnail, the icons at the sizes drawn, the
                fonts baked per role for the
                characters the package shows, the native runtime executable, and the licenses that must travel with them
  theme         the Windows-chosen default theme; with "apply", a one-time request that the console switch to it
An empty, sample or inconsistent configuration is refused (no package); deployment never falls back to the full catalog. The
development full-catalog package and the TV Preview package are separate, explicitly named modes whose manifests say they are
not installable.

Staging: a new directory per build, validated (every file listed with its size and SHA-256, every reference resolved, nothing
extra), then swapped into place atomically; the previous package is removed only after the swap and only if it carries this
packager's ownership marker. Derivations come from a content-addressed cache, so rebuilding after a small change re-derives only
what is new, and nothing in the cache reaches a package unless the configuration asks for it.
"""
from __future__ import annotations
import argparse, json, os, shutil, struct, sys, time, uuid
HERE = os.path.dirname(os.path.abspath(__file__)); TOOLS = os.path.normpath(os.path.join(HERE, "..", ".."))
if os.path.dirname(HERE) not in sys.path: sys.path.insert(0, os.path.dirname(HERE))
from native_home import derive as DV, config as CF, pages as PG   # noqa: E402
from console_engine import storage_model as SM   # noqa: E402  (the shared storage accounting: block size, rounding)
from common import FROZEN, APP_ROOT, site_path, data_path, WORK   # noqa: E402
from ccs_l10n import T   # noqa: E402  (the messages, from the one message source: locales/contract)

PACKAGE_SCHEMA = "ccs-native-home-package/2"; PACK_SCHEMA = "ccs-native-home-pack/2"; GAMES_SCHEMA = "ccs-native-home-games/2"
PAGES_DIR = "font/pages"   # the shared tier pages (pack.json "pages"): Japanese for every role, read by the runtime when first drawn
OWNED = ".ccs-native-home-owned"
HOME_THEMES = ("arcade-grid", "box-art-showcase", "featured-shelf", "adventure-map")
CATEGORIES = ("executable", "shared", "theme-arcade-grid", "theme-box-art-showcase", "theme-featured-shelf", "theme-adventure-map", "game-covers",
              "game-details-artwork", "game-theme-artwork", "folder-artwork", "font", "music", "catalog", "descriptions", "configuration", "home-design", "other")
# what the native runtime (tools/console-simulator/core) can display: reachability is decided against this, not against what the
# Windows application or the browser HOME can show. N3: all four themes and switching between them on the console.
RUNTIME_FEATURES = {"all-games": True, "game-details": True, "themes": list(HOME_THEMES), "theme-switching": True, "theme-preference-persistence": True,
                    "browse-folders": True, "categories": True, "favorites": False, "recently-played": False, "search": False, "settings": False, "launch": False,
                    "home-music": True,   # START > Settings offers HOME Music On / Off; the console keeps the choice in its state folder
                    "home-design": True}  # HOME Designer: a compiled design (design/, from the one C# compiler) skins its base theme
THEMES = {   # theme -> what its native renderer draws (sprites by name; the scene; the card trim for Arcade Grid)
    "arcade-grid": {"scene": "scene-arcade-grid.png", "thumb": "thumb-arcade-grid.jpg", "card_trim": "sprite-arcade-grid-card-trim.png",
                    "sprites": ["card-frame", "tab-bar", "tab-active", "badge-a", "icon-games", "icon-folder", "icon-star", "icon-clock", "icon-gear", "stat-icon-games"]},
    "box-art-showcase": {"scene": "scene-box-art-showcase.png", "thumb": "thumb-box-art-showcase.jpg",
                         "sprites": ["badge-brand", "seal", "logo-mark", "arrow-l", "arrow-r"]},
    "featured-shelf": {"scene": "scene-featured-shelf.png", "thumb": "thumb-featured-shelf.jpg",
                       "sprites": ["side-active", "icon-home", "icon-star", "icon-folder", "icon-gear", "hero-frame", "shelf-focus", "badge-a", "arrow-l", "arrow-r"]},
    "adventure-map": {"scene": "scene-adventure-map.png", "thumb": "thumb-adventure-map.jpg",
                      "sprites": ["card-frame", "card-pointer", "marker", "panel-frame", "sign", "sign-start", "shelf-focus", "shelf-frame", "badge-dpad", "badge-a", "badge-b", "arrow-l", "arrow-r", "hero"]},
}
def sprite_moved(sp: dict, scale) -> bool:
    """a sprite whose stage box is not where it was cut from its theme's picture (box_master at the stage scale of home-art.json, within
    rounding): drawn there, the pixels around its shape would be a patch of another part of the picture"""
    bm, bs = sp.get("box_master"), sp.get("box_stage")
    if not bm or not bs or not scale: return False
    cut = (bm[0] * scale[0], bm[1] * scale[1], bm[2] * scale[0], bm[3] * scale[1])
    return max(abs(c - b) for c, b in zip(cut, bs)) > 1.5
THEME_NAMES = {"arcade-grid": "Arcade Grid", "box-art-showcase": "Box Art Showcase", "featured-shelf": "Featured Shelf", "adventure-map": "Adventure Map"}

def overview_preview(text: str | None, mx: int) -> str:
    """home-model.js homeOverviewPreview: the first paragraph, cut at a word boundary with an ellipsis when longer than mx"""
    import re
    first = re.split(r"\n\s*\n", text or "")[0].strip()
    if len(first) <= mx: return first
    cut = first[:mx]; sp = cut.rfind(" ")
    return re.sub(r"[\s,;:.]+$", "", cut[:sp] if sp > mx * 0.6 else cut) + "…"

def theme_root() -> str:
    for p in (os.environ.get("CCS_HOME_ASSETS"), os.path.join(TOOLS, "publish", "assets", "home"), site_path("brand", "home")):
        if p and os.path.isfile(os.path.join(p, "home-art.json")): return p
    raise FileNotFoundError("the HOME theme assets (home-art.json) were not found")
def package_root() -> str:
    return os.environ.get("CCS_NATIVE_HOME_ROOT") or (data_path("native-home") if FROZEN else os.path.join(WORK, "native-home"))
RUNTIME_PROBLEM: str | None = None
def runtime_binary() -> str | None:
    """the native HOME runtime for the console (32-bit ARM Linux, static): the copy installed with the application (verified against
    the installation's file list before use; a missing or damaged copy means the installation needs repair, RUNTIME_PROBLEM), or the
    development build"""
    global RUNTIME_PROBLEM; RUNTIME_PROBLEM = None
    env = os.environ.get("CCS_NATIVE_HOME_RUNTIME")
    if env and os.path.isfile(env): return env
    if FROZEN:
        import bundle_integrity as bi
        try: return bi.require("native-runtime")[0]
        except bi.ComponentError as e: RUNTIME_PROBLEM = str(e); return None
    p = os.path.join(os.environ.get("CCS_SIM_BUILD_WIN") or os.path.join(WORK, "console-simulator", "build"), "arm-musl-device", "ccs-home-armv7")
    return p if os.path.isfile(p) else None

def _elf_info(p: str) -> dict:
    with open(p, "rb") as f: b = f.read(64)
    if b[:4] != b"\x7fELF": return {"format": "not ELF"}
    return {"format": "ELF", "class": {1: "32-bit", 2: "64-bit"}.get(b[4]), "machine": {40: "ARM", 62: "x86-64", 183: "AArch64"}.get(int.from_bytes(b[18:20], "little"), "other")}

def _atlas_chars(p: str) -> set[str]:
    """the characters a baked atlas holds (CCSF2 header: magic, px, ascent, descent, gap, glyph count, kerning count; glyph records)"""
    with open(p, "rb") as f: d = f.read()
    n = struct.unpack_from("<I", d, 6 + 16)[0]; rec = struct.calcsize("<IihhHHI")
    return {chr(struct.unpack_from("<I", d, 6 + 24 + i * rec)[0]) for i in range(n)}

def _touch(p: str):
    with open(p, "w"): pass

def _jload(p: str):
    with open(p, encoding="utf-8") as f: return json.load(f)

# A console package's HOME Music: "wav" (the PCM song: what this version ships) or "mp3" (the held MP3, home_music.MP3_FILE, played only by
# the game player's MP3 build). A module constant for a private build that proves the MP3; no setting chooses it.
HOME_MUSIC_FORMAT = "wav"

class Builder:
    def __init__(self, cfg: dict, root: str, progress=None, cache_root: str | None = None):
        self.cfg = cfg; self.root = root; self.progress = progress or (lambda stage, done, total, text="": None)
        self.cache = DV.Cache(cache_root or os.path.join(root, "cache")); self.files: dict[str, dict] = {}; self.blockers: list[dict] = []; self.warnings: list[str] = []
        self.excluded: list[dict] = []; self.stage = None; self.design_tmp = None; self.design_result = None; self.font_files: dict[str, str] = {}
        self.pages_summary: dict | None = None   # the shared tier pages, when the package's text needs the CJK face

    def put(self, rel: str, src: str, category: str, kind: str, **meta):
        """place one file into the staging tree (relative path, deduplicated by path); records category and type for accounting. A PNG is
        placed in its smallest exact encoding (derive.png_exact: the same decoded pixels, cached by its content)"""
        if rel in self.files: return rel
        if rel.endswith(".png"): src = self.cached("png", DV.sha256_file(src), "exact", ".png", lambda out, s=src: DV.png_exact(s, out))
        dst = os.path.join(self.stage, rel.replace("/", os.sep)); os.makedirs(os.path.dirname(dst), exist_ok=True); shutil.copyfile(src, dst)
        self.files[rel] = {"category": category, "type": kind, **meta}; return rel
    def put_font(self, rel: str, src: str) -> str:
        """a baked font atlas; one whose bytes equal an atlas already placed is not stored again: pack.json names that file for both"""
        h = DV.sha256_file(src)
        if h in self.font_files: return self.font_files[h]
        self.font_files[h] = self.put(rel, src, "font", "font-atlas"); return self.font_files[h]
    def place_pages(self, chars: set, hd: bool) -> str:
        """the package's shared tier pages (pages.py) for the characters only the CJK face draws, in PAGES_DIR with their license
        files; built once per character set into the derivation cache. hd: the twice-size tiers too (the computer's full-resolution
        HOME). Returns the folder pack.json names; self.pages_summary reports its characters, files and bytes."""
        chars = sorted(chars) + [c for c in PG.autonym_chars() if c not in chars]   # every page set holds the eight language names
        key = DV.sha256_bytes(("".join(sorted(set(chars))) + f"|{PG.SCHEMA}|{PG.TIERS}|{hd}|{PG.PAGE_LIMIT}|{DV.COVERAGE_EXP}|{DV.FALLBACK_VERSION}").encode())
        d = os.path.join(self.cache.root, "pages", key[:2], key)
        if os.path.isfile(os.path.join(d, "pages.json")): self.cache.hits += 1
        else:
            tmp = f"{d}.tmp-{uuid.uuid4().hex[:6]}"; PG.build_pages(chars, tmp, PG.TIERS, hd)
            if os.path.isdir(d): shutil.rmtree(d)
            os.replace(tmp, d); self.cache.misses += 1
        files = PG.set_files(d, hd); self.pages_summary = {"dir": PAGES_DIR, **PG.set_summary(files)}
        for prob in self.pages_summary.pop("problems"): self.blockers.append({"code": "pages-limit", "text": prob})
        for n, b in sorted(files.items()):
            self.put_bytes(f"{PAGES_DIR}/{n}", b, "font", "font-page-index" if n == "pages.idx" else "font-page" if n.endswith(".ccsf") else "license")
        return PAGES_DIR
    def put_bytes(self, rel: str, data: bytes, category: str, kind: str, **meta):
        dst = os.path.join(self.stage, rel.replace("/", os.sep)); os.makedirs(os.path.dirname(dst), exist_ok=True)
        with open(dst, "wb") as f: f.write(data)
        self.files[rel] = {"category": category, "type": kind, **meta}; return rel

    def build(self) -> dict:
        os.makedirs(self.root, exist_ok=True); _touch(os.path.join(self.root, OWNED))
        self.stage = os.path.join(self.root, f"staging-{time.strftime('%Y%m%d-%H%M%S')}-{uuid.uuid4().hex[:6]}"); os.makedirs(self.stage); _touch(os.path.join(self.stage, OWNED))
        try:
            res = self._assemble(); res.update(self._validate())
            if self.design_result: res["design"] = self.design_result
            if not res["valid"]: return {"ok": False, "status": "invalid", "ready": False, "error": T("home.package.not_valid", problems="; ".join(res["problems"][:5])), **res}
            final = self._swap(); res["package_dir"] = final; return res
        finally:
            if self.stage and os.path.isdir(self.stage): self._remove_owned(self.stage)
            if self.design_tmp: shutil.rmtree(self.design_tmp, ignore_errors=True)

    def cached(self, kind: str, src_hash: str, params: str, ext: str, make) -> str: return self.cache.get(kind, src_hash, params, ext, make)

    def hd_thumb(self, scene2: str) -> str:
        """the theme picker's preview at twice the approved thumbnail's size (640 x 360), from the redrawn 2x scene"""
        from PIL import Image
        def make(out):
            with Image.open(scene2) as im: DV.save_jpeg(im.convert("RGB").resize((640, 360), Image.LANCZOS), out, q=90)
        return self.cached("hd-thumb", DV.sha256_file(scene2), "640x360|q90", ".jpg", make)

    def hd_scene(self, theme: str, src: str, geometry: dict) -> str | None:
        """the background picture at 2x with its painted panels redrawn (hd_sprites.scene_hd), cached by the picture, layout and version"""
        from PIL import Image
        from native_home import hd_sprites as HDS
        if theme not in HDS.SCENES: return None
        def make(out):
            with Image.open(src) as im: HDS.scene_hd(theme, im, geometry).save(out, "PNG", optimize=True)
        return self.cached("hd-scene", DV.sha256_file(src), f"{theme}|{json.dumps(geometry, sort_keys=True)}|{HDS.VERSION}", ".png", make)

    def own_sprite(self, theme: str, name: str, src: str) -> str | None:
        """the sprite with only its own pixels, for a HOME design's background (own_sprites.py), cached by the sprite and the rule version"""
        from PIL import Image
        from native_home import own_sprites as OS
        if not OS.has(theme, name): return None
        def make(out):
            with Image.open(src) as im: OS.render(theme, name, im).save(out, "PNG", optimize=True)
        return self.cached("own-sprite", DV.sha256_file(src), f"{theme}|{name}|{OS.VERSION}", ".png", make)

    def hd_sprite(self, theme: str, name: str, src: str) -> str | None:
        """the high-resolution redrawing of a theme overlay (hd_sprites.py), cached by the sprite's content and the drawing version"""
        from PIL import Image
        from native_home import hd_sprites as HDS
        if not HDS.has(theme, name): return None
        def make(out):
            with Image.open(src) as im: HDS.render(theme, name, im.convert("RGBA")).save(out, "PNG", optimize=True)
        return self.cached("hd-sprite", DV.sha256_file(src), f"{theme}|{name}|{HDS.VERSION}", ".png", make)

    def game_cover(self, g: dict) -> tuple[str | None, str, str | None]:
        """effective cover (config.cover_source: the user's replacement > authentic art > the NES-style mock cover; always one image
        per game) -> (package path, kind, the site art path it was derived from)"""
        reduced = self.cfg["mode"] != "play" and DV.REDUCED_CONSOLE_COVERS   # a console's covers (derive.CONSOLE_COVER_SCALE), from the source
        p, kind, rel = self.cover_file(g, reduced)
        d = DV.sha256_file(p); return self.put(f"cover/{d[:16]}.jpg", p, "game-covers", "cover-jpeg", art=kind), kind, rel

    def cover_file(self, g: dict, reduced: bool) -> tuple[str, str, str | None]:
        """the game's effective cover made (or found) in the derivation cache -> (cached file, kind, site art path). reduced: a console's
        cover (derive.CONSOLE_COVER_SCALE); otherwise the Details fit at quality 85 (the computer's "play" HOME: twice the box)"""
        cs = CF.cover_source(g); kind = cs["kind"]; box = DV.COVER_BOX_HI if self.cfg["mode"] == "play" else DV.COVER_BOX   # the computer: full resolution
        rk = f"|console{DV.CONSOLE_COVER_SCALE[0]}q{DV.CONSOLE_COVER_QUALITY}" if reduced else ""
        if cs["problem"]: self.warnings.append(T("home.package.mock_cover", title=g['title'], problem=cs['problem']))
        if kind == "user":
            u = g["art_user"]; crop = json.dumps(u.get("crop"), sort_keys=True); h = u.get("sha256") or DV.sha256_file(u["path"])
            p = self.cached("user-cover", h, f"{crop}|{box}{rk}", ".jpg", lambda out: DV.user_cover(u["path"], u.get("crop"), out, box, reduced))
        elif kind == "authentic":
            src = cs["path"]; p = self.cached("cover", DV.sha256_file(src), f"contain{box}{rk}", ".jpg", lambda out: DV.cover(src, out, box, reduced))
        else:
            key = DV.sha256_bytes(json.dumps([g["id"], g.get("title"), g.get("publisher"), g.get("year")], ensure_ascii=False).encode())
            p = self.cached("mock", key, f"mock-2|{box}{rk}", ".jpg", lambda out: DV.mock(g.get("title") or g["id"], g.get("publisher"), g.get("year"), g["id"], out, theme_root(), box, reduced))
        return p, kind, cs["rel"]

    def _assemble(self) -> dict:
        cfg = self.cfg; troot = theme_root(); art = _jload(os.path.join(troot, "home-art.json")); games = cfg["games"]
        steps = len(games) + 8; done = 0; tick = lambda text="": self.progress("assemble", done, steps, text)
        # every theme: scene, the sprites its renderer draws (byte-identical approved files), theme-picker thumbnail
        themes = {}
        for tid, th in THEMES.items():
            tdef = art["themes"][tid]; cat = f"theme-{tid}"; sprites = {}
            scene = self.put(f"theme/{tid}/scene.png", os.path.join(troot, th["scene"]), cat, "scene-png")
            scene2 = self.hd_scene(tid, os.path.join(troot, th["scene"]), tdef["geometry"]) if self.cfg["mode"] == "play" else None   # the computer
            for name in th["sprites"]:
                sp = tdef["sprites"][name]; sprites[name] = {"file": self.put(f"theme/{tid}/sprite-{name}.png", os.path.join(troot, sp["file"]), cat, "sprite-png"), "box": sp["box_stage"]}
                if sprite_moved(sp, art.get("scale")): sprites[name]["moved"] = True   # drawn away from where it was cut: the runtime draws only its own pixels
                if self.cfg["mode"] == "play":   # the computer: the overlay redrawn in high resolution, when it has a redrawing
                    p2 = self.hd_sprite(tid, name, os.path.join(troot, sp["file"]))
                    if p2: sprites[name]["file_2x"] = self.put(f"theme/{tid}/sprite-{name}-2x.png", p2, cat, "sprite-png")
            for name in tdef["sprites"]:
                if name not in th["sprites"]: self.excluded.append({"asset": f"{THEME_NAMES[tid]} sprite {name}", "reason": "not drawn by the native renderer"})
            if th.get("card_trim"):   # the card frame's own pixels, cut once from the theme's approved design by derive.card_trim (the design's reference picture no longer ships)
                sprites["card-trim"] = {"file": self.put(f"theme/{tid}/sprite-card-trim.png", os.path.join(troot, th["card_trim"]), cat, "sprite-png"), "box": tdef["geometry"]["card"]["frame"]}
            for name, s in sprites.items():   # over a HOME design's own background: each sprite drawn over the background, with only its own pixels
                po = self.own_sprite(tid, name, os.path.join(troot, th["card_trim"] if name == "card-trim" else tdef["sprites"][name]["file"]))
                if po: s["file_own"] = self.put(f"theme/{tid}/sprite-{name}-own.png", po, cat, "sprite-png")
            tsrc = os.path.join(troot, th["thumb"]); tp = self.cached("thumb", DV.sha256_file(tsrc), "q88", ".jpg", lambda out, tsrc=tsrc: DV.thumb(tsrc, out))
            themes[tid] = {"name": THEME_NAMES[tid], "scene": scene, "thumb": self.put(f"theme/{tid}/thumb.jpg", tp, "shared", "thumb-jpeg"), "geometry": tdef["geometry"], "sprites": sprites}
            if scene2:
                themes[tid]["scene_2x"] = self.put(f"theme/{tid}/scene-2x.png", scene2, cat, "scene-png")
                themes[tid]["thumb_2x"] = self.put(f"theme/{tid}/thumb-2x.jpg", self.hd_thumb(scene2), "shared", "thumb-jpeg")   # the picker preview
        icons = {}; icons2 = {}
        for k, sizes in DV.ICON_SIZES.items():
            for sz in sizes:
                p = self.cached("icon", DV.sha256_bytes(k.encode()), str(sz), ".png", lambda out, k=k, sz=sz: DV.meta_icon(k, out, sz)); icons[f"{k}-{sz}"] = self.put(f"theme/icon-{k}-{sz}.png", p, "shared", "icon-png")
                if cfg["mode"] == "play":   # the computer: the same icon drawn at twice the size
                    p2 = self.cached("icon", DV.sha256_bytes(k.encode()), str(sz * 2), ".png", lambda out, k=k, sz=sz: DV.meta_icon(k, out, sz * 2)); icons2[f"{k}-{sz}"] = self.put(f"theme/icon-{k}-{sz}-2x.png", p2, "shared", "icon-png")
        done += 4; tick("themes")
        # games: effective cover (user > authentic > mock), the Details backdrop (the shared scene of the game's genre, config.py; the
        # same five source images as the website's HOME; one file per scene), effective texts and their previews
        recs = []; chars = set(DV.UI_TEXT); titles = set(); n_kind = {"user": 0, "authentic": 0, "mock": 0}
        design = None   # a compiled HOME design: its bytes as the C# compiler wrote them; its labels and folder names need their glyphs
        if cfg.get("design_embed") is not None and not cfg.get("design_compiled_dir"):   # the collection's carried .ccshome: compiled by the one C# compiler for these games
            import tempfile
            from native_home import design_compile as DC
            self.design_tmp = tempfile.mkdtemp(prefix="ccs-design-"); out = os.path.join(self.design_tmp, "design")
            r = DC.compile_carried(cfg["design_embed"], games, out); cfg["design_compiled_dir"] = out
            self.design_result = {k: r.get(k) for k in ("id", "schema_name", "theme", "name", "left_out", "not_shown")}
        if cfg.get("design_compiled_dir"):
            from native_home import design_ingest as DI
            design = DI.place(self, cfg["design_compiled_dir"])
            ddoc = json.loads(open(os.path.join(cfg["design_compiled_dir"], DI.JSON_NAME), encoding="utf-8").read())
            for t in [l.get("text") or "" for l in ddoc.get("layers") or [] if l.get("kind") == "label"] + [f.get("name") or "" for f in ddoc.get("folders") or []]: chars |= set(t); titles |= set(t)
        for g in games:
            rec = {k: g.get(k) for k in ("id", "title", "version_label", "year", "players", "genre", "publisher", "developer")}
            rec["home_kind"] = g.get("home_kind"); rec["source"] = g.get("source"); rec["builtin_code"] = g.get("builtin_code")
            if g.get("system") == "snes": rec["system"] = "snes"   # a Super NES game (absent: NES): the console package's player starts it with its own core
            rec["cover"], kind, rec["cover_source"] = self.game_cover(g); rec["cover_kind"] = kind; n_kind[kind] += 1
            hs = CF._art_path(g.get("hero"))
            if not hs: raise CF.ConfigError(f"the shared scene image {g.get('hero')!r} is missing (tools/publish/make_scenes.py)")
            if hs:
                h = DV.sha256_file(hs)
                p = self.cached("hero", h, f"hero{DV.DETAILS_ART}", ".jpg", lambda out, hs=hs: DV.hero(hs, "hero", out)); rec["hero"] = self.put(f"hero/{DV.sha256_file(p)[:16]}.jpg", p, "shared", "backdrop-jpeg")
                rec["hero_kind"] = "hero"; rec["scene"] = g.get("scene")
            sp = CF._art_path(g.get("snap"))   # the game's own screen behind it in Featured Shelf: the site's picture with every pixel unchanged (put() stores its smallest exact PNG encoding), named by the site file's checksum (one per screen)
            if sp: rec["snap"] = self.put(f"snap/{DV.sha256_file(sp)[:16]}.png", sp, "game-theme-artwork", "snap-png")
            t = g.get("texts")
            if t:
                body = {k: v for k, v in t.items() if v is not None}
                if body.get("official_label"): body["official_label"] = {"edited": T("home.package.official_edited"), "custom": T("home.package.custom_description")}[body["official_label"]]
                raw = json.dumps(body, ensure_ascii=False).encode("utf-8"); d = DV.sha256_bytes(raw)
                rec["text"] = self.put_bytes(f"text/{d[:16]}.json", raw, "descriptions", "text-json")
                for v in body.values(): chars |= set(v or "")
            else: rec["text"] = None
            desc = (t or {}).get("description"); ov = (t or {}).get("overview")
            # the browser HOME's short texts (home-themes.js): Box Art blurb, Adventure Map panel text, Featured Shelf text
            rec["blurb"] = desc[:180] if desc else overview_preview(ov, 240) or None
            rec["mblurb"] = desc[:220] if desc else overview_preview(ov, 160) or None
            rec["ftext"] = desc or None
            for k in ("title", "version_label", "year", "players", "genre", "publisher", "developer", "blurb", "mblurb", "ftext"): chars |= set(rec.get(k) or "")
            titles |= set(rec.get("title") or "") | set(rec.get("genre") or "") | set(rec.get("publisher") or "") | set(rec.get("year") or "")
            recs.append(rec); done += 1; tick(g.get("title") or "")
        # Browse (N3.1): the collection's folders in the Windows order and nesting, the games in each (indices into games.json), a
        # folder's custom artwork as its tile image, the automatic categories (home-model.js homeCategories) and Adventure Map's
        # two folder shortcuts. Only folders of this collection are packaged; a folder without custom art shows its covers' collage.
        browse = browse_index(cfg, recs)
        listed = {f.get("id") for f in cfg.get("folders") or [] if f.get("art")}
        for f, src in zip(browse["folders"], browse.pop("_art_src")):
            chars |= set(f["name"]); titles |= set(f["name"])
            if f["id"] in listed and not src: self.warnings.append(T("home.package.folder_art_missing", folder=f['name']))
            if src:
                p = self.cached("folder-art", DV.sha256_file(src), f"tile{DV.FOLDER_TILE}", ".jpg", lambda out, src=src: DV.folder_tile(src, out))
                f["art"] = self.put(f"folder/{DV.sha256_file(p)[:16]}.jpg", p, "folder-artwork", "folder-jpeg")
        for c in browse["categories"]: chars |= set(c["label"])
        # fonts: per role, only the characters that role can draw (plus both cases, for the uppercase labels)
        def both(cs): return {DV.native_upper(c) for c in cs} | {c.lower() for c in cs if len(c.lower()) == 1} | set(cs)   # the console's capitals
        ui = set(DV.UI_TEXT) | set("0123456789/.,:;!?'\"()-&+#%*") | {"…", "·"}
        autonyms = set(DV.AUTONYM_TEXT.replace(" ", ""))   # the eight language names as written (ENGLISH … 日本語): the text roles can draw them
        sets = {"all": both(chars | ui) | autonyms, "titles": both(titles | ui), "upper": {DV.native_upper(c) for c in titles | ui}}
        fonts = {}; missing = set(); fb_used = set(); page_chars = set()
        for spec in DV.FONTS:
            name, fam, w, px = spec[:4]; cs = spec[4] if len(spec) > 4 else "all"
            want = sorted(c for c in (sets[cs] if fam != "sym" else set(DV.SYMBOLS)) if c.isprintable() or c == " ")
            if fam == "sym": want = [c for c in want if c in DV.SYMBOLS]
            hd = DV.HD_FACES.get(fam)   # F19: no pixel typeface anywhere: the console's 1280 x 720 HOME too sets its text in the smooth stand-in, at its own size
            gf = (hd[0], hd[1], max(1, round(px * hd[2])), hd[3]) if hd else None
            if fam != "sym":   # faces other languages' letters come from; a character this role would draw from the CJK face goes into the shared pages instead
                fbu = DV.fallback_used(fam, w, px, want, troot, glyphs_from=gf if hd else None); fb_used |= set(fbu)
                cjk = set(fbu.get(PG.CJK_FACE, ""))
                if cjk: want = [c for c in want if c not in cjk]; page_chars |= cjk
            src_id = DV.sha256_bytes(("".join(want) + fam + str(w) + str(px)).encode())
            if hd:
                p = self.cached("font", src_id, f"{name}|hd-{gf}|{DV.COVERAGE_EXP}|{DV.FALLBACK_VERSION}", ".ccsf", lambda out, name=name, fam=fam, w=w, px=px, want=want, gf=gf: DV.bake_font(name, fam, w, px, want, troot, out, glyphs_from=gf))
            else:
                p = self.cached("font", src_id, f"{name}|{DV.COVERAGE_EXP}|{DV.FALLBACK_VERSION}", ".ccsf", lambda out, name=name, fam=fam, w=w, px=px, want=want: DV.bake_font(name, fam, w, px, want, troot, out))
            fonts[name] = {"file": self.put_font(f"font/{name}.ccsf", p), "px": px, "family": DV.FAMILY_LABEL[hd[0] if hd else fam]}   # the face its glyphs are drawn from
            if hd: fonts[name]["layout"] = DV.FAMILY_LABEL[fam]   # the approved design's metrics the smooth face keeps (F19)
            if cfg["mode"] == "play":   # the computer's full-resolution HOME draws these glyphs (the 1x face still lays out)
                src2 = DV.sha256_bytes(("".join(want) + fam + str(w) + str(px * 2)).encode())
                gf2 = (hd[0], hd[1], max(1, round(px * 2 * hd[2])), hd[3]) if hd else None
                p2 = self.cached("font", src2, f"{name}@2x|{gf2 or ''}|{DV.COVERAGE_EXP}|{DV.FALLBACK_VERSION}", ".ccsf", lambda out, name=name, fam=fam, w=w, px=px, want=want, gf2=gf2: DV.bake_font(name, fam, w, px * 2, want, troot, out, glyphs_from=gf2))
                fonts[name]["file_2x"] = self.put_font(f"font/{name}-2x.ccsf", p2)
            missing |= {c for c in want if c.strip()} - _atlas_chars(p)
        if missing: self.warnings.append(T("home.package.missing_glyphs", count=len(missing), characters=''.join(sorted(missing))[:40]))
        pages = self.place_pages(page_chars, hd=cfg["mode"] == "play") if page_chars else None   # one set for every role (pages.py), read when first drawn
        for lic, src in {**DV.font_licenses(troot), **DV.fallback_licenses(fb_used)}.items(): self.put(f"licenses/{lic}", src, "font", "license")
        self.put_bytes("licenses/THIRD-PARTY.txt", ("Native HOME runtime third-party notices\n\nstb_image v2.30 (https://github.com/nothings/stb), Sean Barrett: public domain (Unlicense) or MIT, at the user's choice.\n"
                                                    "Fonts baked into font/*.ccsf, all under the SIL Open Font License 1.1 (license texts in this folder): Barlow (OFL-Barlow.txt), "
                                                    "Silkscreen (OFL-Silkscreen.txt), Cinzel (OFL-Cinzel.txt), VT323 (OFL-VT323.txt), Space Mono (OFL-SpaceMono.txt), Press Start 2P (OFL-PressStart2P.txt)"
                                                    + (", Noto Sans (OFL-NotoSans.txt, COPYRIGHT-NotoSans.txt)" if "NotoSans-Regular.ttf" in fb_used else "")
                                                    + (", Noto Sans CJK JP (OFL-NotoSansCJK.txt, COPYRIGHT-NotoSansCJK.txt)" if fb_used & {"NotoSansCJKjp-Autonyms.otf", "NotoSansCJKjp-Regular.otf"} else "")
                                                    + ".\n").encode(), "other", "license")
        done += 2; tick("fonts")
        # runtime executable
        rb = runtime_binary(); runtime = None
        if rb:
            info = _elf_info(rb); runtime = {"file": self.put("bin/ccs-home-armv7", rb, "executable", "elf-executable", **info), **info, "protocol": "ccs-sim-core/1"}
            if not (info.get("machine") == "ARM" and info.get("class") == "32-bit"): self.blockers.append({"code": "runtime-arch", "text": T("home.package.runtime_arch", bits=str(info.get('class')), machine=str(info.get('machine')))})
        elif cfg["mode"] == "deployment": self.blockers.append({"code": "runtime-missing", "text": RUNTIME_PROBLEM or T("home.package.runtime_missing")})
        done += 1; tick("runtime")
        # HOME Music: an installation carries the song once (PCM, played by the runtime's device adapter), unless Include HOME music was
        # left out (then it carries none: no song on the console, and HOME Music says it is not part of this installation); a TV Preview
        # package only says that HOME Music exists and what this computer's choice is (the page plays it; generating frames never plays
        # sound); a Play on PC package has none (the game window plays it from the application)
        music = None
        if cfg["mode"] == "deployment" and cfg.get("include_music") is False: pass
        elif cfg["mode"] == "deployment" and HOME_MUSIC_FORMAT == "mp3":   # (a private build proving the held MP3; never this version's default)
            import home_music as HMU
            mp = HMU.mp3_asset()
            if mp: music = {"file": self.put("music/" + HMU.MP3_FILE, mp, "music", "mp3"), "default": "on", "format": "mp3", "rate": 48000, "channels": 2, "frames": HMU.MP3_FRAMES, "sha256": HMU.MP3_SHA256}
            else: self.blockers.append({"code": "music-mp3-missing", "text": T("home.package.music_mp3_missing")})
        elif cfg["mode"] == "deployment":
            import home_music as HMU
            mp, mi = HMU.asset(), HMU.info().get("native") or {}
            if mp: music = {"file": self.put("music/" + HMU.FILE, mp, "music", "pcm-wav"), "default": "on", "format": "s16le", "rate": 48000, "channels": 2, "frames": mi.get("frames"), "sha256": mi.get("sha256")}
            else: self.warnings.append(T("home.package.no_music"))
        elif cfg["mode"] == "preview": music = {"file": None, "default": "off" if cfg.get("home_music") == "off" else "on"}
        # the runtime index (pack.json, games.json) and the configuration snapshot
        pack = {"schema": PACK_SCHEMA, "stage": [1280, 720], "theme_default": cfg["theme"], "theme_apply": cfg.get("theme_apply_epoch"), "themes": themes, "icons": icons, **({"icons_2x": icons2} if icons2 else {}),
                "fonts": fonts, **({"pages": pages} if pages else {}), **({"music": music} if music else {}), "games": "games.json", "count": len(recs), "counts": {"games": len(recs), "folders": len(cfg.get("folders") or []), "favorites": len(cfg.get("favorites") or [])}, "map_shortcuts": cfg.get("map_shortcuts") or [None, None], "map_folders": browse["map_folders"], "browse": {"folders": browse["folders"], "categories": browse["categories"]}}
        if design: pack["design"] = design   # the console HOME shows it when the console has no design of its own (design.h read order)
        from native_home import design_ingest as DI
        pack["design_schemas"] = list(DI.SCHEMAS)   # the compiled designs this package's HOME shows (an earlier HOME sets a /2 design aside): DesignApplyEngine.PackageRefuses
        gdoc = {"schema": GAMES_SCHEMA, "collection": cfg["collection"].get("name"), "count": len(recs), "games": recs}
        self.put_bytes("games.json", json.dumps(gdoc, ensure_ascii=False, indent=0).encode("utf-8"), "catalog", "games-json")
        self.put_bytes("pack.json", json.dumps(pack, ensure_ascii=False, indent=1).encode("utf-8"), "catalog", "pack-json")
        snap = {k: cfg.get(k) for k in ("schema", "mode", "theme", "theme_apply", "theme_apply_epoch", "themes_enabled", "collection", "folders", "favorites", "hidden_factory_codes", "settings", "fingerprint")}
        if cfg.get("include_music") is False: snap["include_music"] = False   # (recorded only when the song was left out)
        snap["games"] = [g["id"] for g in recs]
        self.put_bytes("config.json", json.dumps(snap, ensure_ascii=False, indent=1).encode("utf-8"), "configuration", "config-json")
        done += 1; tick("manifest")
        return {"games": len(recs), "runtime": runtime, "covers": n_kind}

    def _manifest(self) -> dict:
        files = []; totals = {}
        for rel in sorted(self.files):
            p = os.path.join(self.stage, rel.replace("/", os.sep)); size = os.path.getsize(p); m = self.files[rel]
            files.append({"path": rel, "size": size, "sha256": DV.sha256_file(p), **m}); totals[m["category"]] = totals.get(m["category"], 0) + size
        cfg = self.cfg; ready = cfg["mode"] == "deployment" and not self.blockers
        why = {"development": "development full-catalog package: never an installation", "preview": "TV Preview package: rendered on this computer only, never an installation", "play": "Play on PC package: the HOME played on this computer, never an installation"}
        return {"schema": PACKAGE_SCHEMA, "mode": cfg["mode"], "installable": ready,
                "not_installable_reason": None if ready else (why.get(cfg["mode"]) or "; ".join(b["text"] for b in self.blockers)),
                "configuration": {"fingerprint": cfg["fingerprint"], "content_fingerprint": cfg.get("content_fingerprint"), "collection": cfg["collection"], "theme_default": cfg["theme"], "theme_apply": cfg.get("theme_apply_epoch"), "themes_installed": list(HOME_THEMES)},
                "games": [g["id"] for g in cfg["games"]], "folders": [{"id": f["id"], "name": f["name"], "games": len(f["order"])} for f in cfg.get("folders") or []], "favorites": cfg.get("favorites") or [],
                "runtime": {"features": RUNTIME_FEATURES, "renderer": "native HOME (tools/console-simulator/core), framebuffer 1280x720", "target": "32-bit ARM Linux (static, Cortex-A7)", "device_adapter": "ccs-home-armv7 --device: Linux framebuffer and evdev controller (console test mode)"},
                "files": files, "sizes": {"total": sum(f["size"] for f in files), "by_category": {c: totals.get(c, 0) for c in CATEGORIES}, "rom_data": "not included (ROMs are prepared and measured by the console plan, never by this package)", **({"pages": self.pages_summary} if self.pages_summary else {})}, "excluded": self.excluded, "warnings": self.warnings, "blockers": self.blockers}

    def _validate(self) -> dict:
        problems = []; man = self._manifest()
        listed = {f["path"] for f in man["files"]}
        on_disk = set()
        for r, _, fs in os.walk(self.stage):
            for f in fs:
                rel = os.path.relpath(os.path.join(r, f), self.stage).replace(os.sep, "/")
                if rel != OWNED: on_disk.add(rel)
        if on_disk != listed: problems.append(T("home.package.check_files_differ", extra=str(sorted(on_disk - listed)[:3]), missing=str(sorted(listed - on_disk)[:3])))
        pack = _jload(os.path.join(self.stage, "pack.json")); gd = _jload(os.path.join(self.stage, "games.json"))
        refs = [pack["games"]] + list(pack["icons"].values()) + list((pack.get("icons_2x") or {}).values()) + [f["file"] for f in pack["fonts"].values()] + [f["file_2x"] for f in pack["fonts"].values() if f.get("file_2x")]
        for t in pack["themes"].values(): refs += [t["scene"], t["thumb"]] + [t[k] for k in ("scene_2x", "thumb_2x") if t.get(k)] + [s["file"] for s in t["sprites"].values()] + [s[k] for s in t["sprites"].values() for k in ("file_2x", "file_own") if s.get(k)]
        for g in gd["games"]: refs += [x for x in (g.get("cover"), g.get("hero"), g.get("snap"), g.get("text")) if x]
        refs += [f["art"] for f in (pack.get("browse") or {}).get("folders") or [] if f.get("art")]   # folder tile artwork (Browse)
        if (pack.get("music") or {}).get("file"): refs.append(pack["music"]["file"])   # HOME Music
        refs += (pack.get("design") or {}).get("files") or []   # a compiled HOME design
        if pack.get("pages"):   # the shared tier pages: the index, every page it lists (at the size it lists), their license files
            pd = pack["pages"]; ip = os.path.join(self.stage, *pd.split("/"), "pages.idx")
            try:
                idx = PG.read_index(ip); refs.append(f"{pd}/pages.idx")
                for t in idx["tiers"]:
                    for pg in t["pages"]:
                        refs.append(f"{pd}/{pg['file']}"); fp = os.path.join(self.stage, *pd.split("/"), pg["file"])
                        if os.path.isfile(fp) and os.path.getsize(fp) != pg["bytes"]: problems.append(T("home.package.check_unresolved", path=f"{pd}/{pg['file']}"))
                refs += [f for f in listed if f.startswith(pd + "/") and f.rsplit("/", 1)[1].startswith(("OFL-", "COPYRIGHT-"))]
            except (OSError, ValueError, struct.error): problems.append(T("home.package.check_unresolved", path=f"{pd}/pages.idx"))
        if set(pack["themes"]) != set(HOME_THEMES): problems.append(T("home.package.check_themes"))
        for r in refs:
            if r not in listed: problems.append(T("home.package.check_unresolved", path=r))
        used = set(refs) | {"pack.json", "config.json"} | {f for f in listed if f.startswith(("licenses/", "bin/"))}
        unused = sorted(listed - used)
        if unused: problems.append(T("home.package.check_unreferenced", files=str(unused[:3])))
        if not gd["games"]: problems.append(T("home.package.check_no_games"))
        man_bytes = json.dumps(man, ensure_ascii=False, indent=1).encode("utf-8")
        with open(os.path.join(self.stage, "manifest.json"), "wb") as f: f.write(man_bytes)
        man["sizes"]["manifest"] = len(man_bytes); man["sizes"]["total_with_manifest"] = man["sizes"]["total"] + len(man_bytes)
        bs = SM.SPEC["policies"]["default_block_bytes"]   # each file in whole blocks (the block size of both dated console references)
        man["sizes"]["allocated"] = {"block_bytes": bs, "bytes": sum(SM.rounded(f["size"], bs) for f in man["files"]) + SM.rounded(len(man_bytes), bs), "files": len(man["files"]) + 1}
        status = "ready" if man["installable"] and not problems else (self.cfg["mode"] if self.cfg["mode"] != "deployment" else "not-ready")
        return {"ok": not problems, "valid": not problems, "problems": problems, "status": status, "ready": status == "ready", "manifest": {k: man[k] for k in ("schema", "mode", "installable", "not_installable_reason", "configuration", "sizes", "warnings", "blockers", "excluded")},
                "files": len(man["files"]), "cache": {"hits": self.cache.hits, "misses": self.cache.misses}}

    def _swap(self) -> str:
        """the validated staging tree replaces the current package in one rename; the previous package goes after the swap"""
        name = {"deployment": "current", "development": "development", "preview": "preview", "play": "play"}[self.cfg["mode"]]; final = os.path.join(self.root, name); old = None
        if os.path.isdir(final): old = final + f".old-{uuid.uuid4().hex[:6]}"; _replace_retry(final, old)
        _replace_retry(self.stage, final); self.stage = None
        if old: self._remove_owned(old)
        return final

    def _remove_owned(self, d: str):
        """removes a directory only when it is this packager's own output (ownership marker) inside the package root"""
        d = os.path.abspath(d)
        if os.path.dirname(d) != os.path.abspath(self.root) or not os.path.isfile(os.path.join(d, OWNED)): raise RuntimeError(f"refusing to remove {d}: not a native HOME package directory")
        shutil.rmtree(d)

def _replace_retry(src: str, dst: str, tries: int = 8):
    """a folder rename that waits out a moment's lock (a virus scanner or the search indexer reading the freshly written files)"""
    for i in range(tries):
        try: os.replace(src, dst); return
        except PermissionError:
            if i == tries - 1: raise
            time.sleep(0.25 * (i + 1))

def next_apply_epoch(root: str) -> int:
    """each build that asks the console to open its theme once (a theme chosen in Install on Console's Starting theme) gets a new number;
    the console applies a number once and then keeps the player's own later choice (the runtime stores the last number it applied with
    its saved theme). The number is larger than this computer's last one and follows the clock (seconds since 2023-11-14), so another
    computer's number, or one after this computer's record was reset, does not repeat a number the console already applied. It stays a
    positive 32-bit number (home.c reads it as one) until 2091"""
    os.makedirs(root, exist_ok=True); p = os.path.join(root, "apply-epoch.json")
    n = max((_jload(p).get("last", 0) if os.path.isfile(p) else 0) + 1, int(time.time()) - 1_700_000_000)
    with open(p + ".tmp", "w", encoding="utf-8") as f: json.dump({"last": n}, f)
    os.replace(p + ".tmp", p); return n

def _folder_art_wide(folder_id: str) -> str | None:
    """the folder's custom artwork, landscape derivative (tools/companion/folder_art.py); None when the folder uses the collage"""
    try:
        import folder_art as FA
        p = os.path.join(FA.FOLDER_ART_DIR, f"{FA._fid(folder_id)}-wide.jpg")
        return p if os.path.isfile(p) else None
    except Exception: return None

def categories(recs: list) -> list:
    """home-model.js homeCategories: genre, year, publisher and player-count groups of the installed games (the HOME order),
    genres first, then years (newest first), publishers and player counts, alphabetical inside a kind"""
    import re as _re
    groups, idx = [], {}
    def add(kind, key, label):
        if (kind, key) not in idx: idx[(kind, key)] = {"id": f"cat:{kind}:{key}", "kind": kind, "label": label, "games": []}; groups.append(idx[(kind, key)])
        return idx[(kind, key)]
    for i, r in enumerate(recs):
        for ge in [x.strip() for x in str(r.get("genre") or "").split(",") if x.strip()]: add("genre", ge, ge)["games"].append(i)
        if r.get("year"): add("year", str(r["year"]), str(r["year"]))["games"].append(i)
        if r.get("publisher"): add("publisher", r["publisher"], r["publisher"])["games"].append(i)
        if r.get("players"):
            n = str(r["players"]); lab = "1 player" if _re.fullmatch(r"1", n) else ("2 players" if "2" in n else n + " players"); add("players", lab, lab)["games"].append(i)
    order = {"genre": 0, "year": 1, "publisher": 2, "players": 3}
    years = sorted([g for g in groups if g["kind"] == "year"], key=lambda g: g["label"], reverse=True)
    rest = sorted([g for g in groups if g["kind"] != "year"], key=lambda g: (order[g["kind"]], g["label"].lower()))
    return [g for g in rest if order[g["kind"]] < 1] + years + [g for g in rest if order[g["kind"]] > 1]

def browse_index(cfg: dict, recs: list) -> dict:
    gi = {r["id"]: i for i, r in enumerate(recs)}; flist = [f for f in cfg.get("folders") or [] if f.get("id")]; ids = {f["id"] for f in flist}
    def kids(pid): return sorted([f for f in flist if (f.get("parent") if f.get("parent") in ids else None) == pid], key=lambda f: f.get("pos") or 0)
    ordered = []
    def walk(pid, depth=0):
        for f in kids(pid):
            if f in ordered or depth > 8: continue
            ordered.append(f); walk(f["id"], depth + 1)
    walk(None)
    fidx = {f["id"]: i for i, f in enumerate(ordered)}
    folders = [{"id": f["id"], "name": f.get("name") or T("home.package.folder_default"), "parent": fidx.get(f.get("parent"), -1), "games": [gi[x] for x in f.get("order") or [] if x in gi], "art": None} for f in ordered]
    art = [(_folder_art_wide(f["id"]) if f.get("art") else None) for f in ordered]
    return {"folders": folders, "_art_src": art, "categories": categories(recs), "map_folders": [fidx.get(x, -1) if x else -1 for x in (cfg.get("map_shortcut_ids") or [None, None])[:2]]}

import threading as _threading
_BUILD_LOCK = _threading.Lock()   # one build at a time: Preview, Play on PC and installation share the derivation cache (its files are renamed into place)
def native_cover_sources(manifest: dict, home: dict, cache_root: str) -> dict[str, bytes]:
    """the pictures Original Menu's covers are made from (console_engine/hakchi_publish.art_pngs), one per game: the game's cover in the
    Details fit at quality 85, from the same source as its CCS HOME cover. That is the picture CCS HOME's console cover was before
    console covers became smaller (derive.CONSOLE_COVER_SCALE), so Original Menu's covers stay exactly as they were. They stay on this
    computer: the console package lists them apart from its files (console_package.py pc_files) and never sends them to a console.
    -> {game id (games.json): JPEG bytes}"""
    with _BUILD_LOCK:
        cfg = CF.resolve(manifest, home); cfg["mode"] = "deployment"
        b = Builder(cfg, cache_root, cache_root=cache_root); out = {}
        for g in cfg["games"]:
            p, _, _ = b.cover_file(g, False)
            with open(p, "rb") as f: out[g["id"]] = f.read()
        return out

def build(manifest: dict | None, home: dict | None, *, mode: str = "deployment", root: str | None = None, progress=None, apply_epoch: int | None = None, cache_root: str | None = None) -> dict:
    """the one entry point (backend route and CLI): resolve the configuration, then build, validate and stage. cache_root: a
    derivation cache shared with another package root (default: the root's own cache)"""
    with _BUILD_LOCK: return _build(manifest, home, mode=mode, root=root, progress=progress, apply_epoch=apply_epoch, cache_root=cache_root)
def _build(manifest, home, *, mode, root, progress, apply_epoch, cache_root=None) -> dict:
    root = root or package_root()
    if mode in ("deployment", "preview", "play"):
        if manifest is None or home is None: return {"ok": False, "status": "invalid-configuration", "ready": False, "error": T("home.package.deployment_needs_config")}
        try: cfg = CF.resolve(manifest, home)
        except CF.ConfigError as e: return {"ok": False, "status": "invalid-configuration", "ready": False, "error": str(e)}
        cfg["mode"] = mode; cfg["home_music"] = "off" if isinstance(home, dict) and home.get("home_music") == "off" else "on"   # a TV Preview shows this computer's HOME Music choice
        if isinstance(home, dict) and home.get("design_compiled_dir"): cfg["design_compiled_dir"] = home["design_compiled_dir"]   # compiled by CcsBackup DesignCompiler (C#)
        elif isinstance(home, dict) and home.get("design") is not None: cfg["design_embed"] = home["design"]   # a carried design: compiled at the build by the same compiler (design_compile.py), never left out
        if cfg.get("theme_apply") and mode == "deployment": cfg["theme_apply_epoch"] = apply_epoch or next_apply_epoch(root)
    elif mode == "development": cfg = CF.development_full_catalog()
    else: return {"ok": False, "status": "invalid-configuration", "ready": False, "error": f"unknown mode {mode!r}"}
    t0 = time.time()
    try: res = Builder(cfg, root, progress, cache_root).build()
    except ValueError as e:   # a carried HOME design that cannot be used stops the build with its reason (it is never left out silently)
        from native_home import design_compile as DC
        if not isinstance(e, DC.CompileRefused): raise
        return {"ok": False, "status": "design", "ready": False, "error": str(e), "mode": mode}
    res["seconds"] = round(time.time() - t0, 2); res["mode"] = mode; return res

def inspect(root: str | None = None, name: str = "current") -> dict | None:
    p = os.path.join(root or package_root(), name, "manifest.json")
    return _jload(p) if os.path.isfile(p) else None

def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter); ap.add_argument("cmd", choices=["build", "dev-full-catalog", "inspect"])
    ap.add_argument("--collection"); ap.add_argument("--home"); ap.add_argument("--root"); a = ap.parse_args()
    if a.cmd == "inspect": m = inspect(a.root); print(json.dumps(m and {k: m[k] for k in ("mode", "installable", "configuration", "sizes")}, indent=1)); return
    if a.cmd == "dev-full-catalog": res = build(None, None, mode="development", root=a.root)
    else:
        if not (a.collection and a.home): sys.exit("build needs --collection and --home (deployment never packages without a configuration)")
        res = build(_jload(a.collection), _jload(a.home), root=a.root)
    print(json.dumps({k: res.get(k) for k in ("ok", "status", "ready", "error", "package_dir", "games", "files", "seconds", "cache")}, indent=1))
    if res.get("manifest"): print(json.dumps(res["manifest"]["sizes"], indent=1))
    sys.exit(0 if res.get("ok") else 1)

if __name__ == "__main__": main()
