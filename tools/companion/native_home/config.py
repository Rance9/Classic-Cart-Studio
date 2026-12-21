r"""Effective native HOME configuration: the user's collection (schema nes-classic-collection/4, the manifest the Install
stepper already sends to the console planner) plus the HOME model the Studio keeps (theme, canonical order, titles as HOME shows
them, folders, favorites, settings), resolved against the whole library: curated catalog versions, Extended Library versions
(4,465 versions of 3,056 titles) and personal imports. Nothing here depends on the 773-game default catalog being the source.

Rules (the Studio's own, not new ones):
  identity      a HOME entry is the exact version id the collection selected; an id the library cannot resolve is an error
  titles        as the HOME model shows them (factory-kept games carry their factory title there)
  metadata      catalog row; Extended versions: version, then the curated sibling, then the title (studio.js extRow);
                personal: the user's own fields
  cover         catalog: approved art, else the marked generated cover; Extended: the version's own scan, else a same-region scan of the same title
                (art_family, N3.1 art audit; studio.js extRow); never another region's box; personal: the user's uploaded art; otherwise none (the runtime's title placeholder)
  hero          every game's background is the shared scene of its genre (native_home/scenes.py, the same rule as the website's
                HOME); a game without a listed genre gets the fallback scene. No per-game background exists any more.
  texts         the approved description dataset by exact id (Official description + Game overview); other versions of a curated
                title share its approved overview (same game identity); other library identities use the researched library
                overview (reports/descriptions-library.json, by title identity); personal: the user's own description; otherwise none
  overrides     N3: the user's Windows customizations (tools/companion/overrides.py, keyed by the exact version id) win over the
                canonical content field by field: art = user > authentic > NES-style mock cover; overview = user > canonical;
                Official description = user (labeled "edited", or "custom" when no canonical text exists) > canonical > empty
  factory games the collection decides: hidden factory games are not in HOME; kept ones appear with their factory title
  theme         N3: the HOME theme the Windows app chose becomes the package's default theme (all four themes are installed and
                switchable on the console); "apply" asks the console to switch to it once, over its saved choice
"""
from __future__ import annotations
import base64, hashlib, json, os, re, sys
HERE = os.path.dirname(os.path.abspath(__file__)); TOOLS = os.path.normpath(os.path.join(HERE, "..", ".."))
for p in (os.path.join(TOOLS, "rom-pipeline"), os.path.join(TOOLS, "companion")):
    if p not in sys.path: sys.path.insert(0, p)
import library_lookup as LL   # noqa: E402
from native_home import scenes as SC   # noqa: E402
from common import site_path, data_path, art_alias, REPORTS, PROJECT   # noqa: E402
from ccs_l10n import T   # noqa: E402  (the messages, from the one message source: locales/contract)

CONFIG_SCHEMA = "ccs-native-home-config/1"
HOME_THEMES = ("arcade-grid", "box-art-showcase", "featured-shelf", "adventure-map")
COLLECTION_SCHEMAS = ("nes-classic-collection/4",)

class ConfigError(Exception):
    """the configuration cannot become a package (empty, sample, inconsistent, unknown game): never packaged anyway"""

def _jload(p: str):
    with open(p, encoding="utf-8") as f: return json.load(f)

def _descriptions() -> dict:
    for p in (site_path("descriptions.json"), site_path("site-data", "descriptions.json"), os.path.join(REPORTS, "descriptions.json")):
        if os.path.isfile(p):
            d = _jload(p)
            if d.get("schema") == "ccs-descriptions/1": return d["games"]
    return {}

def _library_overviews() -> dict:
    for p in (site_path("descriptions-library.json"), site_path("site-data", "descriptions-library.json"), os.path.join(REPORTS, "descriptions-library.json")):
        if os.path.isfile(p):
            with open(p, encoding="utf-8") as f: d = json.load(f)
            if d.get("schema") == "ccs-descriptions-library/1": return d.get("titles") or {}
    return {}

def _overrides_module():
    """the Windows override store (tools/companion/overrides.py); absent in a build without customization support"""
    try:
        import overrides as OV   # noqa: F401
        return OV
    except Exception:
        return None

def effective(gid: str, rec: dict) -> dict:
    """applies the user's overrides for this exact version id, field by field (canonical content is never changed)"""
    OV = _overrides_module(); o = {}
    if OV is not None:
        try: o = OV.game(gid) or {}
        except Exception: o = {}
    art = o.get("art") or {}
    if art:
        try: master = OV.art_master_path(gid)
        except Exception: master = None
        if master and os.path.isfile(master): rec["art_user"] = {"path": master, "crop": art.get("crop"), "sha256": art.get("sha256")}
    t = rec.get("texts"); ov_off = (o.get("official") or {}).get("text"); ov_ovr = (o.get("overview") or {}).get("text")
    if rec.get("source") == "personal":
        if ov_ovr: rec["texts"] = {"description": ov_ovr}
        return rec
    if ov_off is not None or ov_ovr is not None:
        canon_off = (t or {}).get("official"); t = dict(t or {"official": None, "overview": None})
        if ov_off is not None: t["official"] = ov_off.strip() or None; t["official_label"] = ("edited" if canon_off else "custom") if t["official"] else None
        if ov_ovr is not None: t["overview"] = ov_ovr.strip() or None
        rec["texts"] = t if (t.get("official") or t.get("overview")) else None
    return rec

def _art_path(rel: str | None) -> str | None:
    """catalog/library art paths are relative to the site (development: reports\\); personal art to the data folder"""
    if not rel or rel.startswith(("http:", "https:", "data:")) or os.path.isabs(rel) or ":" in rel or ".." in rel.replace("\\", "/").split("/"): return None
    for root in (site_path(), REPORTS, data_path()):
        p = os.path.join(root, rel.replace("/", os.sep))
        if os.path.isfile(p): return p
    alias = art_alias(rel.split("?")[0])   # the installed site keeps one copy of byte-identical covers (art/aliases.json)
    if alias != rel.split("?")[0] and os.path.isfile(site_path(*alias.split("/"))): return site_path(*alias.split("/"))
    p = os.path.join(PROJECT, "site-data", rel.replace("/", os.sep))   # last: the development checkout's own site data (its Super NES covers)
    return p if os.path.isfile(p) else None

_INCL_COVERS = None
_INCL_GENRES = None
def included_genre(content_sha256) -> str | None:
    """an Included Game's genre (site included/index.json) by exact content identity: it chooses the game's HOME scene, as for a catalog game"""
    global _INCL_GENRES
    if _INCL_GENRES is None:
        _INCL_GENRES = {}
        try: d = json.load(open(site_path("included", "index.json"), encoding="utf-8"))
        except (OSError, ValueError): d = {}
        for g in list(d.get("games") or []) + list(d.get("known_builds") or []):
            if g.get("content_sha256") and isinstance(g.get("genre"), str) and g["genre"]: _INCL_GENRES[g["content_sha256"]] = g["genre"]
    return _INCL_GENRES.get(content_sha256) if isinstance(content_sha256, str) else None

def included_cover(content_sha256) -> str | None:
    """an Included Game's own cover (its author's screen on a black card; site included/index.json "cover") by exact content identity,
    for a personal record without an image of the person's own; None for any other game"""
    global _INCL_COVERS
    if _INCL_COVERS is None:
        _INCL_COVERS = {}
        try: d = json.load(open(site_path("included", "index.json"), encoding="utf-8"))
        except (OSError, ValueError): d = {}
        for g in list(d.get("games") or []) + list(d.get("known_builds") or []):
            c = g.get("cover") or {}
            if c.get("file") and g.get("content_sha256"): _INCL_COVERS[g["content_sha256"]] = "included/" + c["file"]
    return _INCL_COVERS.get(content_sha256) if isinstance(content_sha256, str) else None

def cover_source(g: dict) -> dict:
    """the one effective-cover rule for a resolved game record (the Studio's catalog view applies the same order: customize.js ovApply,
    studio.js extRow): the user's replacement > authentic art (catalog art; Extended: the version's own scan, else its title family)
    > the NES-style mock cover. {"kind": user|authentic|mock, "path": file to derive from, "rel": the site art path, "problem": text
    when art is listed but cannot be found (the release checks treat that as a failure; at run time the mock cover is shown)}"""
    u = g.get("art_user")
    if u and u.get("path") and os.path.isfile(u["path"]): return {"kind": "user", "path": u["path"], "rel": None, "problem": None}
    rel = g.get("art")
    if rel and not g.get("cover_generated"):
        p = _art_path(rel)
        if p: return {"kind": "authentic", "path": p, "rel": rel.split("?")[0], "problem": None}
        return {"kind": "mock", "path": None, "rel": rel, "problem": T("home.config.artwork_missing", path=rel)}
    return {"kind": "mock", "path": None, "rel": None, "problem": None}

def _extended(version_id: str) -> dict | None:
    lib = LL._library(); v = lib["versions"].get(version_id)
    if not v: return None
    t = lib["titles"].get(v["title_id"], {}); cat = LL._catalog()
    cur = next((cat[x] for x in (t.get("versions") or []) if x in cat), None)   # the curated sibling of the same title (studio.js CUR_BY_TITLE)
    pick = lambda *xs: next((str(x) for x in xs if x not in (None, "")), None)
    return {"title": t.get("title") or v.get("name"), "version_label": v.get("name"), "year": pick(v.get("year"), cur and cur.get("year"), t.get("year")),
            "players": pick(cur and cur.get("players")), "genre": pick(v.get("genre"), cur and cur.get("genre"), t.get("genre")),
            "publisher": pick(v.get("publisher"), cur and cur.get("publisher"), (t.get("publisher") or "").title() or None), "developer": None,
            "art": v.get("art") or v.get("art_family") or None, "hero": None, "source": "extended", "title_id": v["title_id"]}

def resolve_game(gid: str, descriptions: dict, library_overviews: dict | None = None) -> dict | None:
    """the native record of one version id from wherever the library keeps it (canonical content); None when the id is unknown"""
    cat = LL._catalog(); library_overviews = library_overviews if library_overviews is not None else {}
    if gid in cat:
        g = cat[gid]; s = lambda k: str(g[k]) if g.get(k) not in (None, "") else None
        texts = descriptions.get(gid)
        return {"source": "catalog", "title": g.get("display_title"), "version_label": g.get("nointro_name"), "year": s("year"), "players": s("players"), "genre": s("genre"),
                "publisher": s("publisher"), "developer": s("developer"), "art": g.get("art") or g.get("art_generated") or None, "cover_generated": not g.get("art") and bool(g.get("art_generated")),
                "hero": None, "texts": {"official": texts.get("official") or None, "overview": texts.get("overview") or None} if texts is not None and (texts.get("official") or texts.get("overview")) else None,
                "builtin_code": g.get("builtin_code") or None, "title_id": LL.title_id_for(gid),
                "snap": g.get("art_snap") if re.fullmatch(r"art/snaps/[0-9a-f]{16}\.png", str(g.get("art_snap") or "")) else None}   # the game's own screen (Featured Shelf)
    if gid.startswith("p_"):
        e = LL.personal_index()["entries"].get(gid)
        if not e: return None
        u = e.get("user") or {}; det = e.get("detected") or {}
        return {"source": "personal", "title": u.get("title") or det.get("title") or e.get("file_name"), "version_label": u.get("version_label") or None, "year": u.get("year") or None,
                "players": None, "genre": included_genre(e.get("content_sha256")), "publisher": u.get("publisher") or None, "developer": None, "art": u.get("art") or included_cover(e.get("content_sha256")), "hero": None,
                "texts": {"description": u.get("description")} if u.get("description") else None, "title_id": e.get("title_id") or None}
    x = _extended(gid)
    if x:   # another version of a curated title is the same game: it shares the approved overview (never the release-specific
        # Official text); any other identity uses its researched library overview, if one exists
        lib = LL._library(); t = lib["titles"].get(x["title_id"], {}); sib = next((v for v in (t.get("versions") or []) if v in cat and (descriptions.get(v) or {}).get("overview")), None)
        le = library_overviews.get(x["title_id"]) or {}
        ov = (descriptions.get(sib) or {}).get("overview") if sib else le.get("overview")
        off = le.get("official")   # a verified Official description of this identity's own release (Nintendo of Europe page), if one exists
        x["texts"] = {"official": off, "overview": ov} if (ov or off) else None; x["overview_source"] = "curated-title" if sib else ("library" if ov else None)
    return x

# Super NES games: the curated SNES catalog (site-data/snes/catalog.json) and the SNES reference library (site-data/snes/library.json), by
# the exact version id (the first 16 hex of the cartridge image's SHA-1). Their records name the game; nothing of a game file is read here
_SNES = None
def _snes_data() -> tuple[dict, dict, dict]:
    """(catalog games by id, library versions by id, library titles by id); empty when this build has no SNES data"""
    global _SNES
    if _SNES is None:
        def load(name):
            for p in (site_path("snes", name), site_path("site-data", "snes", name), os.path.join(PROJECT, "site-data", "snes", name)):
                if os.path.isfile(p):
                    try: return _jload(p)
                    except (OSError, ValueError): return {}
            return {}
        cat, lib = load("catalog.json"), load("library.json")
        _SNES = ({g["game_id"]: g for g in cat.get("games") or [] if isinstance(g, dict) and g.get("game_id")},
                 {v["id"]: v for v in lib.get("versions") or [] if isinstance(v, dict) and v.get("id")},
                 {t["id"]: t for t in lib.get("titles") or [] if isinstance(t, dict) and t.get("id")})
    return _SNES

def resolve_snes(gid: str) -> dict | None:
    """the native record of one Super NES version id (catalog row, else library version with its title); None when the id is unknown"""
    cat, vers, titles = _snes_data(); v = vers.get(gid); g = cat.get(gid)
    if not g and not v: return None
    t = titles.get((v or {}).get("title_id")) or {}
    pick = lambda *xs: next((str(x) for x in xs if x not in (None, "")), None)
    src = g or {}
    return {"source": "snes-catalog" if g else "snes-library", "system": "snes", "title": pick(src.get("display_title"), (v or {}).get("title"), t.get("title"), gid),
            "version_label": pick(src.get("nointro_name"), (v or {}).get("name")), "year": pick(src.get("year"), (v or {}).get("year"), t.get("year")),
            "players": pick(src.get("players"), (v or {}).get("players"), t.get("players")), "genre": pick(src.get("genre"), (v or {}).get("genre"), t.get("genre")),
            "publisher": pick(src.get("publisher"), (v or {}).get("publisher"), t.get("publisher")), "developer": pick(src.get("developer"), (v or {}).get("developer"), t.get("developer")),
            "art": pick(src.get("art"), (v or {}).get("art"), t.get("art")), "hero": None, "texts": None, "builtin_code": None, "title_id": (v or {}).get("title_id") or None}

def with_scene(g: dict) -> dict:
    """a game's background is the shared scene of its genre, for every game whatever its source (native_home/scenes.py)"""
    sc = SC.scene_for(g.get("genre")); g["hero"] = sc["file"]; g["hero_title"] = sc["title"]; g["scene"] = sc["id"]; return g

def _kept_text(v, n: int = 200) -> str | None:
    return v.strip()[:n] if isinstance(v, str) and v.strip() else None

KEPT_ART_MAX = 4_000_000
def _kept_art(src) -> tuple[str | None, dict | None]:
    """a kept entry's cover: a site art path, or an embedded JPEG/PNG (a data: URL from the collection; validated, at most 4 MB) stored
    once by its content hash in the data folder. Anything else (remote URLs, other types) is ignored: the runtime's title placeholder"""
    if not isinstance(src, str) or not src: return None, None
    if re.fullmatch(r"art/[0-9a-f]{16}\.jpg", src): return src, None
    m = re.fullmatch(r"data:image/(?:jpeg|png);base64,([A-Za-z0-9+/=]+)", src)
    if not m or len(m.group(1)) > KEPT_ART_MAX * 4 // 3 + 8: return None, None
    try: raw = base64.b64decode(m.group(1), validate=True)
    except Exception: return None, None
    png = raw[:8] == bytes.fromhex("89504e470d0a1a0a")
    if len(raw) > KEPT_ART_MAX or not (raw[:3] == bytes.fromhex("ffd8ff") or png): return None, None
    h = hashlib.sha256(raw).hexdigest(); d = data_path("kept-art"); os.makedirs(d, exist_ok=True)
    p = os.path.join(d, h + (".png" if png else ".jpg"))
    if not os.path.isfile(p):
        tmp = p + ".part"
        with open(tmp, "wb") as f: f.write(raw)
        os.replace(tmp, p)
    return None, {"path": p, "crop": None, "sha256": h}

def kept_game(h: dict) -> dict | None:
    """an entry the collection keeps without a library record on this computer (an imported game: M2-4): the HOME model's sanitized
    details as plain text (the page cleaned them with csCleanMissing; lengths are bounded again here). No ROM is implied by it."""
    k = h.get("kept") if isinstance(h, dict) and isinstance(h.get("kept"), dict) else None
    if k is None: return None
    rel, user = _kept_art(k.get("art")); desc = _kept_text(k.get("description"), 4000)
    rec = {"source": "kept", "title": _kept_text(h.get("title"), 120) or T("home.config.unknown_game"), "version_label": _kept_text(h.get("version_label"), 120),
           "year": _kept_text(k.get("year"), 16), "players": _kept_text(k.get("players"), 16), "genre": _kept_text(k.get("genre"), 60),
           "publisher": _kept_text(k.get("publisher"), 120), "developer": None, "art": rel, "hero": None, "hero_title": None,
           "texts": {"description": desc} if desc else None, "builtin_code": None, "title_id": None}
    if user: rec["art_user"] = user
    return rec

def fingerprint(obj) -> str: return hashlib.sha256(json.dumps(obj, sort_keys=True, ensure_ascii=False, separators=(",", ":")).encode("utf-8")).hexdigest()

def resolve(manifest: dict, home: dict) -> dict:
    """the effective configuration (deployment): exactly the games the configured HOME can show, in its order"""
    if not isinstance(manifest, dict) or manifest.get("schema") not in COLLECTION_SCHEMAS: raise ConfigError(T("home.config.no_collection"))
    import platform_ids   # a collection for a game system this version does not support is never configured as NES
    tgt = platform_ids.resolve_target(manifest, "collection", manifest.get("selections"), manifest.get("personal_library"))
    if not tgt["ok"]: raise ConfigError(tgt["text"])
    import rom_identity   # a game listed for one game system whose game file is another system's is never configured
    if rom_identity.system_conflicts(manifest.get("selections"), personal_entries=rom_identity.personal_entries(manifest.get("personal_library"))):
        raise ConfigError(T("studio.snes_files.collection_other_system"))
    if not isinstance(home, dict): raise ConfigError(T("home.config.no_home"))
    if home.get("sample"): raise ConfigError(T("home.config.tray_empty"))
    theme = home.get("theme")
    if theme not in HOME_THEMES: raise ConfigError(T("home.config.unknown_theme", theme=repr(theme)))
    apply_theme = bool(home.get("apply_theme"))   # a theme chosen for this installation (Install on Console's Starting theme): the console opens in it once
    sels = [s for s in manifest.get("selections") or [] if isinstance(s, dict)]
    ids = [s.get("game_id") or s.get("version_id") for s in sels]
    if not sels or not all(ids): raise ConfigError(T("home.config.no_games"))
    if len(set(ids)) != len(ids): raise ConfigError(T("home.config.game_twice"))
    order = [str(x) for x in home.get("order") or []]
    if sorted(order) != sorted(ids): raise ConfigError(T("home.config.order_mismatch"))
    hg = {g.get("id"): g for g in home.get("games") or [] if isinstance(g, dict)}
    by_sel = {(s.get("game_id") or s.get("version_id")): s for s in sels}; D = _descriptions(); LO = _library_overviews(); games = []; unknown = []
    for gid in order:
        snes = by_sel[gid].get("game_system") == "snes" or tgt["target"].get("game_system") == "snes"   # a Super NES game: its own catalog and library
        rec = (resolve_snes(gid) if snes and not gid.startswith("p_") else resolve_game(gid, D, LO)); h = hg.get(gid) or {}
        if rec is None and (by_sel[gid].get("source") == "kept"): rec = kept_game(h)   # an imported game this computer cannot resolve
        if rec is None: unknown.append(gid); continue
        s = by_sel[gid]
        rec["id"] = gid; rec["title"] = h.get("title") or s.get("display_title") or rec["title"]; rec["version_label"] = h.get("version_label") if h.get("version_label") is not None else rec.get("version_label")
        rec["home_kind"] = h.get("kind") or ("factory" if s.get("builtin_code") and not s.get("install_required") else ("personal" if s.get("source") == "personal" else "added"))
        rec["builtin_code"] = s.get("builtin_code") or rec.get("builtin_code"); rec["install_required"] = bool(s.get("install_required"))
        if snes: rec["system"] = "snes"; rec["builtin_code"] = None   # (a Super NES game is never one of the NES Classic's own games)
        g = rec if rec.get("source") == "kept" else effective(gid, rec)
        games.append(with_scene(g))
    if unknown: raise ConfigError(T("home.config.unknown_games", count=len(unknown), games=", ".join(unknown[:5])))
    installed = set(order)
    folders = [{"id": f.get("id"), "name": f.get("name"), "parent": f.get("parent"), "pos": f.get("pos") or 0, "order": [x for x in f.get("order") or [] if x in installed], "art": bool((f.get("art") or {}).get("src"))}
               for f in home.get("folders") or [] if isinstance(f, dict) and f.get("id")]
    favorites = sorted(k for k, v in ((home.get("favorites") or {}).get("items") or {}).items() if isinstance(v, dict) and v.get("on") and k in installed)
    hidden = sorted(h.get("code") for h in manifest.get("hidden_factory_games") or [] if isinstance(h, dict) and h.get("code"))
    by_folder = {f["id"]: f["name"] for f in folders}   # Adventure Map's two folder shortcuts (labels of their signs)
    shortcuts = [by_folder.get(x) if isinstance(x, str) else None for x in (home.get("map_shortcuts") or [None, None])[:2]]
    while len(shortcuts) < 2: shortcuts.append(None)
    shortcut_ids = [x if isinstance(x, str) and x in by_folder else None for x in (home.get("map_shortcuts") or [None, None])[:2]]
    while len(shortcut_ids) < 2: shortcut_ids.append(None)
    cfg = {"schema": CONFIG_SCHEMA, "mode": "deployment", "theme": theme, "theme_apply": apply_theme, "themes_enabled": list(HOME_THEMES), "collection": {"name": manifest.get("name"), "fingerprint": fingerprint(manifest.get("selections"))},
           "games": games, "folders": folders, "favorites": favorites, "hidden_factory_codes": hidden, "map_shortcuts": shortcuts, "map_shortcut_ids": shortcut_ids, "settings": {k: v for k, v in (home.get("settings") or {}).items() if k in ("reduced_motion", "hints")}}
    cfg["fingerprint"] = fingerprint({k: cfg[k] for k in ("theme", "theme_apply", "themes_enabled", "games", "folders", "favorites", "hidden_factory_codes", "map_shortcuts", "settings")})
    cfg["content_fingerprint"] = fingerprint({k: cfg[k] for k in ("theme", "games", "folders", "favorites", "hidden_factory_codes", "map_shortcuts", "settings")})   # what the HOME shows (the one-time apply request excluded)
    if home.get("include_music") is False:   # Include HOME music, left out: the console's HOME package carries no song (a package with it is another package)
        cfg["include_music"] = False; cfg["fingerprint"] = fingerprint({"package": cfg["fingerprint"], "include_music": False})
    return cfg

def development_full_catalog(theme: str = "featured-shelf") -> dict:
    """development only (explicit): every curated catalog game, for exercising the renderer at scale; never an installation"""
    D = _descriptions(); cat = LL._catalog(); games = []
    for gid in cat:
        rec = resolve_game(gid, D, {}); rec["id"] = gid; g = cat[gid]
        # tv.js tvEntryFor with the default decisions (the development exporter's entry_for): factory-kept games show the factory
        # title and version; games already on the console are "factory"
        st = g.get("builtin_status") or "NOT BUILT-IN"; kept = st in ("BUILT-IN: DIFFERENT REVISION", "BUILT-IN: IDENTITY ONLY"); install = st not in ("BUILT-IN: EXACT MATCH",) and not kept
        if kept: rec["title"] = g.get("builtin_title") or g.get("display_title")
        version = (g.get("builtin_factory_version") or "factory version") if kept else (g.get("nointro_name") or g.get("display_title"))
        rec["version_label"] = ("" if version == "factory version" else version) or (T("home.config.factory_version") if g.get("builtin_code") and not install else "")   # "factory version" above: the sentinel for no version of its own
        rec["home_kind"] = "factory" if g.get("builtin_code") and not install else "added"; games.append(with_scene(rec))
    key = lambda r: ((r["title"] or "").lower()[4:] if (r["title"] or "").lower().startswith("the ") else (r["title"] or "").lower(), r["id"])
    games.sort(key=key)
    cfg = {"schema": CONFIG_SCHEMA, "mode": "development", "theme": theme, "theme_apply": False, "themes_enabled": list(HOME_THEMES), "collection": {"name": "development: full default catalog", "fingerprint": None},
           "games": games, "folders": [], "favorites": [], "hidden_factory_codes": [], "settings": {}}
    cfg["fingerprint"] = fingerprint({k: cfg[k] for k in ("theme", "games")}); return cfg
