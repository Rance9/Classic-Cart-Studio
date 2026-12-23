"""Stage D — build the offline game-selection catalog (reports/nes-catalog.html).

Embeds reports/catalog.json (metadata only; no ROM bytes). Features: list and grid views sharing one selection,
search, filters (year, publisher, licensed, emulator, identification, built-in, genre, players, favorites, selection),
alphabetical jump, favorites (separate from selection), selection tray with warnings, details panel, lazy box-art
thumbnails from reports/art/, standardized hover preview, click-anywhere row/card selection, keyboard toggling,
localStorage persistence keyed by stable game_id (payload SHA-256 prefix), and JSON manifest export compatible with
import_selected.py (schema nes-classic-selection/1).

Visual theme: dark "retro hardware" design system with red accents. Decorative artwork is Classic Cart Studio's own cast, drawn in code
by tools/publish/make_ccs_cast.py (site-data/brand/ccs/: characters with two walking frames, items, interface icons, the walkway tile),
and the OFL-licensed Press Start 2P font (brand/fonts/). Box art identifies the games. No CDN, no runtime network access.
"""
from __future__ import annotations
import os, sys, json, re, shutil
import html as _html
sys.path.insert(0, os.path.dirname(__file__))
from common import REPORTS
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))), "tools", "l10n")); import l10n   # the one message source (locales/contract)

CCS = os.path.join(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))), "site-data", "brand", "ccs")   # the CCS cast (make_ccs_cast.py)
# ---- PUBLIC build (--public --out <site>): the SAME approved visual presentation as the private build (
#      hero, 27-character parade, interface icons, wordmark, box art). Only the data source (sanitized copies in <site>), the page
#      title/meta and the legal paragraph differ. tools/publish/build_site_ci.py copies brand/ccs, fonts and art into <site>. ----
PUBLIC = "--public" in sys.argv
OUT = sys.argv[sys.argv.index("--out") + 1] if "--out" in sys.argv else REPORTS
SRC = OUT if PUBLIC else REPORTS
if PUBLIC and os.path.isdir(os.path.join(OUT, "brand", "ccs")): CCS = os.path.join(OUT, "brand", "ccs")

# ---- the page's words: every message this file builds into the page comes from the one message source (locales/contract), read here
#      at build time through tools/l10n/l10n.py (l10n.T). The static HTML of TEMPLATE, the menus and the footer name them as tokens:
#      {{t:KEY}} for text and {{a:KEY}} for an attribute value. _fill_page() replaces the tokens once, when this module builds TEMPLATE
#      (after the menus and the copyright line are in it), and only outside the page script (its <script> line through __STUDIO_JS__),
#      so the script and everything main() inserts later (the data, the studio parts) are never touched. Python strings read the same
#      messages through _t (plain text), _th (HTML text) and _ta (an attribute value).
#      Text: the message with & < > escaped, except the message's own inline tags; an indexed tag (<a1>…</a1>, <span1>…</span1>) becomes
#      the real tag _TAGS gives for that key (its closing tag is the plain one). Attribute: the message escaped for a quoted attribute.
#      The contract's English is what a person reads (no entities), so the page is byte for byte what it was before.
#      A message that the page's script shows again after start-up with live values (through page-messages.js, the page's own adapter)
#      is built here with the values the page starts with (_STATIC); an element the script fills is left empty. ----
_MSG = l10n.load()
_TAGS = {   # the real opening tag of each indexed tag, by key
    "studio.build_html.hero.games_in_catalog": {"b1": '<b id="heroGames">'},
    "studio.build_html.hero.in_collection": {"b1": '<b id="heroSel">', "span1": '<span id="heroSelL">'},
    "studio.build_html.hero.favorites": {"b1": '<b id="heroFav">'},
    "studio.build_html.list.col_emulator_notes": {"span1": '<span class="tcol">'},
    "studio.build_html.howto.step_play": {"span1": '<span class="w-ptr">', "span2": '<span class="w-tch">'},
    "studio.build_html.howto.no_downloads": {"a1": '<a href="#" data-guide="tech">'},
    "studio.build_html.footer.copyright": {"a1": '<a href="https://Rance9.com" target="_blank" rel="noopener">'},
    "studio.build_html.footer.legal_private": {"a1": '<a href="https://github.com/TeamShinkansen/Hakchi2-CE" rel="noopener">'},
    "studio.build_html.footer.legal_public": {"a1": '<a href="https://github.com/TeamShinkansen/Hakchi2-CE" rel="noopener">', "a2": '<a href="https://ClassicCartStudio.com/source" rel="noopener">'},
    "studio.build_html.footer.catalog_library": {"span1": '<span id="gen">'},
}
_STATIC = {   # key: (the values the page starts with, the indexed element the script fills and the static page leaves empty)
    "studio.build_html.hero.games_in_catalog": ({"count": 0}, "b1"),
    "studio.build_html.hero.in_collection": ({"count": "0"}, None),
    "studio.build_html.hero.favorites": ({"count": 0}, None),
    "studio.build_html.footer.catalog_library": ({"date": "", "count": 0, "titles": 0}, "span1"),
}

def _t(key: str, **args) -> str:
    """a message as plain text (placeholders filled from args)"""
    if key not in _MSG: raise SystemExit(f"{key}: not in the message contract (locales/contract)")
    return l10n.T(key, **args)

def _th(key: str, **args) -> str:
    """a message as HTML text: & < > escaped except the message's own inline tags, each indexed tag replaced by its real tag (_TAGS); with
    no args, a message the page's script shows again after start-up is built as the page starts (_STATIC)"""
    empty = None
    if not args and key in _STATIC: args, empty = _STATIC[key]
    s = _t(key, **args)
    if empty: s = re.sub(rf"<{empty}>.*?</{empty}>", f"<{empty}></{empty}>", s, flags=re.S)
    tags = sorted(_MSG[key].get("markup") or [], key=len, reverse=True)
    if tags:
        parts = re.split(r"(</?(?:%s)\d*>)" % "|".join(tags), s)
        s = "".join(p if i % 2 else _html.escape(p, quote=False) for i, p in enumerate(parts))
    else: s = _html.escape(s, quote=False)
    for name, real in _TAGS.get(key, {}).items():
        s = s.replace(f"<{name}>", real).replace(f"</{name}>", "</" + name.rstrip("0123456789") + ">")
    if re.search(r"</?[a-z]+\d+>", s): raise SystemExit(f"{key}: an indexed tag without its real tag (_TAGS)")
    return s

def _ta(key: str, **args) -> str:
    """a message as the value of a quoted attribute"""
    if _MSG.get(key, {}).get("markup"): raise SystemExit(f"{key}: a message with markup cannot be an attribute value")
    return _html.escape(_t(key, **args), quote=True)

_TOKEN = re.compile(r"\{\{([ta]):([a-z][a-z0-9_]*(?:\.[a-z0-9_]+){2,})\}\}")
def _fill(text: str) -> str:
    """every {{t:KEY}} / {{a:KEY}} token in a piece of the page's HTML replaced by its message"""
    return _TOKEN.sub(lambda m: _th(m.group(2)) if m.group(1) == "t" else _ta(m.group(2)), text)

_SCRIPT_OPEN, _SCRIPT_END = '<div id="tip" role="tooltip"></div>\n<script>', "\n__STUDIO_JS__\n"
def _fill_page(page: str) -> str:
    """the template's tokens filled outside the page script (from its <script> line through __STUDIO_JS__, left exactly as it is)"""
    if page.count(_SCRIPT_OPEN) != 1 or page.count(_SCRIPT_END) != 1 or page.index(_SCRIPT_END) < page.index(_SCRIPT_OPEN):
        raise SystemExit("the page script is not where expected in TEMPLATE")
    a = page.index(_SCRIPT_OPEN) + len(_SCRIPT_OPEN) - len("<script>"); b = page.index(_SCRIPT_END) + len(_SCRIPT_END)
    if _TOKEN.search(page, a, b): raise SystemExit("a message token inside the page script: the script reads its messages through CCSL10N.t")
    head, tail = _fill(page[:a]), _fill(page[b:])
    if any(x in s for x in ("{{t:", "{{a:") for s in (head, tail)): raise SystemExit("a message token that is not a key was left in the page")
    return head + page[a:b] + tail

APP_NAME = "Classic Cart Studio"
TAGLINE = _t("studio.build_html.page.description")
DISCLAIMER = "{{t:studio.build_html.footer.disclaimer}}"   # (filled with the rest of the public footer, LEGAL_PUBLIC)

# The header parade: the Classic Cart Studio cast (folder, file stem, pixel scale, css class), left to right. Characters walk (two frames);
# items float. "lg" ones are hidden on narrow headers.
HERO = [("ccs", "star", 2, "float f1"), ("ccs", "carty-0", 2, ""), ("ccs", "padd-0", 2, ""), ("ccs", "hero-0", 2, ""), ("ccs", "astro-0", 2, ""), ("ccs", "gem", 2, "float f3"),
    ("ccs", "boltbot-0", 2, ""), ("ccs", "wizzy-0", 2, ""), ("ccs", "knightly-0", 2, "lg"), ("ccs", "dino-0", 2, ""), ("ccs", "coin", 2, "float f2"), ("ccs", "slimo-0", 2, "lg"),
    ("ccs", "ghosty-0", 2, "lg"), ("ccs", "batty-0", 2, "float f2 lg"), ("ccs", "racer-0", 2, "lg"), ("ccs", "heart", 2, "float f1 lg")]
# Secondary decorations: tray empty state, how-to panel, filters dialog (folder, stem, scale)
EMPTY_CAST = [("ccs", "carty-0", 3), ("ccs", "padd-0", 3), ("ccs", "hero-0", 3), ("ccs", "astro-0", 3), ("ccs", "wizzy-0", 3)]
HOWTO_CAST = [("ccs", "boltbot-0", 2), ("ccs", "wizzy-0", 2), ("ccs", "carty-0", 2)]
FILTERS_CAST = [("ccs", "knightly-0", 2), ("ccs", "slimo-0", 2)]

TEMPLATE = r"""<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<link rel="icon" href="favicon.ico" sizes="16x16 32x32 48x48"><link rel="icon" type="image/png" sizes="32x32" href="icon-32.png"><link rel="apple-touch-icon" sizes="180x180" href="apple-touch-icon.png"><link rel="apple-touch-icon" sizes="167x167" href="apple-touch-icon-167.png"><link rel="apple-touch-icon" sizes="152x152" href="apple-touch-icon-152.png"><link rel="manifest" href="manifest.webmanifest"><meta name="theme-color" content="#101014">
<title>{{t:studio.build_html.page.title}}</title>
<meta name="ccs-backend-token" content="">
<style>
@font-face{font-family:"Press Start 2P";src:url("brand/fonts/PressStart2P-Regular.ttf") format("truetype");font-display:swap}
:root{
 --bg0:#0a0a0c;--bg1:#121216;--bg2:#1a1a20;--s1:#1f1f26;--s2:#26262e;--s3:#2f2f38;--line:rgba(255,255,255,.08);--line2:rgba(255,255,255,.16);
 --ink:#f3f1ec;--ink2:#d8d6d0;--muted:#9c9a95;--dim:#6f6e6a;--silver:#c9c9ce;
 --red:#e4000f;--red2:#b8000c;--red3:#ff3b45;--glow:rgba(228,0,15,.38);--gold:#f2b632;--sky:#5c94fc;--pipe:#1fab4a;--info:#4a9bff;--warn:#f0a030;--bad:#ff5a5a;--ok:#39d37a;
 --r1:6px;--r2:10px;--r3:16px;--sh1:0 2px 6px rgba(0,0,0,.35);--sh2:0 10px 28px rgba(0,0,0,.5);--sh3:0 24px 60px rgba(0,0,0,.6);
 --font:"Segoe UI Variable Text","Segoe UI",system-ui,-apple-system,Roboto,sans-serif;--display:"Bahnschrift","Segoe UI Variable Display","Segoe UI",system-ui,sans-serif;--pixel:"Press Start 2P",monospace;
 --tb-h:160px;--maxw:4800px;--gap:12px;--ease:cubic-bezier(.2,.7,.2,1);
 --sf1:#23242c;--sf2:#1a1c23;--sfl:#3a3c48;--sfe:#4b414a;--sfi:#34313e;--sfm:#b3b3c1;--sfk:#c0b7c1;--acc:#ff616f;--acc2:#c9334a;--hot1:#46272e;--hot2:#2c242c;--hotb:#76414c;--mint:#83dcb5;
 --surface:linear-gradient(90deg,var(--acc),var(--acc2)) top/100% 3px no-repeat,linear-gradient(180deg,var(--sf1),var(--sf2));
 --vvh:100dvh;--kb:0px;--vph:100dvh;--vpt:0px;--mpt:clamp(10px,8vh,70px);--mpb:clamp(10px,2.5vh,18px)}   /* --vvh/--kb: the visible height and a software keyboard's overlap; --vph/--vpt: the visible page area for full-height panels, unchanged by pinch zoom (navigation.js) */
*{box-sizing:border-box}[hidden]{display:none!important}html{scroll-behavior:smooth}body{margin:0;font:14px/1.45 var(--font);background:var(--bg0);color:var(--ink);-webkit-font-smoothing:antialiased}
a{color:var(--red3)}img{display:block}.px{image-rendering:pixelated;image-rendering:crisp-edges}
.skip{position:absolute;left:-9999px;top:8px;background:var(--red);color:#fff;padding:8px 12px;border-radius:var(--r1);z-index:200}.skip:focus{left:8px}
:focus-visible{outline:2px solid var(--red3);outline-offset:2px}
button,select,input{font:inherit;color:inherit}
.btn{display:inline-flex;align-items:center;gap:7px;padding:7px 12px;border:1px solid var(--line2);border-radius:var(--r2);background:linear-gradient(180deg,var(--s3),var(--s1));color:var(--ink);cursor:pointer;line-height:1.2;box-shadow:var(--sh1);transition:transform .08s,border-color .15s,background .15s,box-shadow .15s;white-space:nowrap}
.btn:hover{border-color:rgba(255,255,255,.3);box-shadow:var(--sh2)}.btn:active{transform:translateY(1px);box-shadow:none}.btn.active{background:linear-gradient(180deg,#3a3a44,#2a2a32);border-color:var(--silver);color:#fff}
.btn.primary{background:linear-gradient(180deg,#ff2a36,var(--red2));border-color:#ff5a63;color:#fff;font-weight:600;box-shadow:0 2px 10px var(--glow)}.btn.primary:hover{box-shadow:0 4px 18px var(--glow)}
.btn.ghost{background:transparent;box-shadow:none}.btn .ico{width:12px;height:12px}.btn.sm{padding:5px 9px;font-size:12.5px}
.seg{display:inline-flex;border:1px solid var(--line2);border-radius:var(--r2);overflow:hidden;box-shadow:var(--sh1)}.seg .btn{border:0;border-radius:0;box-shadow:none}.seg .btn+.btn{border-left:1px solid var(--line2)}
select,input[type=search]{padding:7px 10px;border:1px solid var(--line2);border-radius:var(--r2);background:var(--s1);color:var(--ink);box-shadow:inset 0 1px 2px rgba(0,0,0,.4)}
select{appearance:none;-webkit-appearance:none;padding-right:28px;background:var(--s1) url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='10' height='6'%3E%3Cpath d='M0 0l5 6 5-6z' fill='%239c9a95'/%3E%3C/svg%3E") no-repeat right 10px center;cursor:pointer}
select:hover,input[type=search]:hover{border-color:rgba(255,255,255,.3)}select:focus,input[type=search]:focus{border-color:var(--red3);outline:none;box-shadow:0 0 0 3px rgba(228,0,15,.25)}
input[type=search]{min-width:260px;flex:1;max-width:560px;background:var(--s1) url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='16' height='16' fill='none' stroke='%239c9a95' stroke-width='2'%3E%3Ccircle cx='7' cy='7' r='5'/%3E%3Cpath d='M11 11l4 4'/%3E%3C/svg%3E") no-repeat 10px center;padding-left:32px}
input[type=checkbox],input[type=radio]{appearance:none;-webkit-appearance:none;width:20px;height:20px;border:2px solid var(--silver);border-radius:5px;background:var(--bg1);display:inline-grid;place-content:center;cursor:pointer;margin:0;vertical-align:middle;flex:none;transition:background .12s,border-color .12s}
input[type=radio]{border-radius:50%}
input[type=checkbox]::before{content:"";width:12px;height:12px;transform:scale(0);background:#fff;clip-path:polygon(14% 44%,0 65%,50% 100%,100% 16%,80% 0,43% 62%);transition:transform .12s}
input[type=radio]::before{content:"";width:8px;height:8px;border-radius:50%;transform:scale(0);background:#fff;transition:transform .12s}
input[type=checkbox]:hover,input[type=radio]:hover{border-color:var(--ink)}
input[type=checkbox]:checked,input[type=checkbox]:indeterminate,input[type=radio]:checked{background:var(--red);border-color:var(--red3)}input[type=checkbox]:checked::before,input[type=radio]:checked::before{transform:scale(1)}
input[type=checkbox]:indeterminate::before{clip-path:polygon(8% 40%,92% 40%,92% 60%,8% 60%);transform:scale(1)}
input[type=checkbox]:checked:hover,input[type=checkbox]:indeterminate:hover,input[type=radio]:checked:hover{background:var(--red3)}
input[type=checkbox]:disabled,input[type=radio]:disabled{opacity:.45;cursor:default}
input[type=checkbox]:disabled:not(:checked):not(:indeterminate):hover,input[type=radio]:disabled:not(:checked):hover{border-color:var(--silver)}input:is([type=checkbox],[type=radio]):disabled:is(:checked,:indeterminate):hover{background:var(--red)}
label>input[type=checkbox],label>input[type=radio]{margin-inline-end:4px}label:has(>input[type=checkbox]:disabled),label:has(>input[type=radio]:disabled){cursor:default}
.small{font-size:12px;color:var(--muted)}.muted{color:var(--muted)}.mono{font-family:Consolas,"Cascadia Mono",monospace;font-size:12px}
.tag{display:inline-flex;align-items:center;padding:2px 8px;border-radius:999px;font-size:11px;font-weight:600;letter-spacing:.2px;border:1px solid var(--line2);background:rgba(255,255,255,.04);color:var(--ink2);margin:1px 4px 1px 0;white-space:nowrap;line-height:1.5}
.tag.k{border-color:rgba(57,211,122,.45);color:var(--ok);background:rgba(57,211,122,.08)}.tag.r{border-color:rgba(240,160,48,.5);color:var(--warn);background:rgba(240,160,48,.08)}
.tag.u{border-color:rgba(255,90,90,.5);color:var(--bad);background:rgba(255,90,90,.08)}.tag.b{border-color:rgba(74,155,255,.5);color:var(--info);background:rgba(74,155,255,.1)}.tag.g{border-color:var(--line2);color:var(--silver)}
.warnline{color:var(--warn);font-size:12px}
/* ---------- hero ---------- */
.hero{position:relative;overflow:hidden;background:radial-gradient(1200px 500px at 18% -10%,rgba(228,0,15,.28),transparent 60%),radial-gradient(900px 400px at 85% 10%,rgba(92,148,252,.12),transparent 60%),linear-gradient(180deg,#1b1b21 0%,#111115 60%,#0b0b0e 100%);border-bottom:1px solid var(--line)}
.hero::before{content:"";position:absolute;inset:0;background-image:radial-gradient(rgba(255,255,255,.07) 1px,transparent 1.2px);background-size:22px 22px;opacity:.5;mask-image:linear-gradient(180deg,rgba(0,0,0,.9),transparent 85%);-webkit-mask-image:linear-gradient(180deg,rgba(0,0,0,.9),transparent 85%);pointer-events:none}
.hero::after{content:"";position:absolute;left:-10%;top:0;width:60%;height:100%;background:linear-gradient(100deg,transparent 40%,rgba(228,0,15,.07) 50%,transparent 60%);pointer-events:none}
.hero-inner{position:relative;max-width:min(var(--maxw),2200px);margin:0 auto;padding:14px 28px 4px;display:grid;grid-template-columns:minmax(0,1.5fr) minmax(300px,.9fr);gap:18px;align-items:center;z-index:1}
.wordmark{height:22px;width:auto;filter:drop-shadow(0 2px 0 rgba(0,0,0,.6))}
.hero h1{font-family:var(--display);font-weight:700;font-size:clamp(26px,2.3vw,40px);line-height:1;letter-spacing:-.3px;margin:6px 0 5px;text-transform:uppercase;color:#fff;text-shadow:0 2px 0 rgba(0,0,0,.5),0 12px 40px rgba(0,0,0,.6);white-space:nowrap}
.hero h1 span{color:var(--red3);font-weight:inherit;letter-spacing:inherit;margin:0}
.hero p{max-width:680px;color:var(--ink2);font-size:13px;line-height:1.4;margin:0 0 8px}
.pills{display:flex;flex-wrap:wrap;gap:6px}.pill{display:inline-flex;align-items:center;gap:6px;padding:3px 9px;border-radius:999px;background:rgba(255,255,255,.06);border:1px solid var(--line2);font-size:11.5px;color:var(--ink2)}
.pill b{font-family:var(--display);font-size:13px;color:#fff}.pill .led{width:8px;height:8px;border-radius:50%;background:var(--red3);box-shadow:0 0 8px var(--red3),0 0 2px #fff inset}
.pixlabel{font-family:var(--pixel);font-size:9px;letter-spacing:1px;color:var(--silver);text-transform:uppercase}
.hardware{position:relative;display:flex;flex-direction:row;align-items:flex-end;justify-content:flex-end;gap:12px;filter:drop-shadow(0 18px 24px rgba(0,0,0,.7))}
.hardware svg{width:100%;max-width:250px;height:auto}.hardware .pad{max-width:140px;margin:0 0 6px}
.parade{position:relative;height:86px;margin-top:0}
.parade .ground{position:absolute;left:0;right:0;bottom:0;height:22px;background:url("brand/ccs/ground.png") repeat-x;background-size:22px 22px;image-rendering:pixelated;border-top:2px solid rgba(0,0,0,.4);box-shadow:0 -12px 24px rgba(0,0,0,.35)}
.parade .cast{position:absolute;left:0;right:0;bottom:22px;display:flex;justify-content:center;align-items:flex-end;gap:clamp(8px,1.1vw,22px);padding:0 16px;overflow:hidden}
.parade .cast img{flex:none;filter:drop-shadow(0 3px 0 rgba(0,0,0,.35))}.parade .cast img.float{margin-bottom:18px}.parade .cast img.f2{margin-bottom:30px}.parade .cast img.f3{margin-bottom:10px}
@keyframes bob{0%,100%{transform:translateY(0)}50%{transform:translateY(-4px)}}.parade .cast img.float{animation:bob 3.2s ease-in-out infinite}.parade .cast img.f2{animation-duration:4.1s}.parade .cast img.f3{animation-duration:2.6s}
@media (max-width:1180px){.parade .cast img.lg{display:none}}
/* ---------- sticky toolbar ---------- */
.toolbar{position:sticky;top:0;z-index:30;background:rgba(18,18,22,.975);border-bottom:1px solid var(--line2);box-shadow:0 8px 30px rgba(0,0,0,.45)}
.toolbar .in{max-width:var(--maxw);margin:0 auto;padding:10px 20px 8px;display:flex;flex-direction:column;gap:8px}
.row{display:flex;flex-wrap:wrap;gap:8px;align-items:center}
.brand{display:flex;align-items:center;gap:10px}.row.bar{justify-content:space-between;flex-wrap:nowrap}.actions{display:flex;align-items:center;gap:8px;flex-wrap:wrap;justify-content:flex-end}.row.tools{padding-top:2px}
.brand .led{width:9px;height:9px;border-radius:50%;background:var(--red3);box-shadow:0 0 10px var(--red3)}.brand .nm{font-family:var(--display);font-weight:700;letter-spacing:1.5px;font-size:15px;text-transform:uppercase;color:#fff}.brand .nm small{display:block;font-family:var(--pixel);font-size:7px;letter-spacing:1px;color:var(--muted);margin-top:3px}
.stats{font-weight:600;color:var(--ink2);padding:0 6px;white-space:nowrap}.stats b{color:#fff}.stats .over{color:var(--bad)}
.letters{gap:3px}.letters .lbl{font-family:var(--pixel);font-size:8px;color:var(--muted);margin-right:6px;letter-spacing:1px}.letters a{display:inline-block;min-width:24px;text-align:center;padding:3px 4px;border-radius:5px;color:var(--ink2);font-weight:600;font-size:12.5px;cursor:pointer;text-decoration:none;border:1px solid transparent}.letters a:hover{background:rgba(255,255,255,.08);border-color:var(--line2);color:#fff}
.notice{display:flex;align-items:center;gap:10px;font-size:12px;color:var(--ink2);white-space:nowrap;cursor:help}.notice b{color:#fff}.notice .meter{flex:none;width:120px;height:8px;border-radius:999px;background:rgba(255,255,255,.08);overflow:hidden;border:1px solid var(--line2)}.notice .meter i{display:block;height:100%;background:linear-gradient(90deg,var(--pipe),var(--gold) 70%,var(--red3));width:0%;transition:width .3s}.notice .meter.over i{background:var(--red)}

/* ---------- filters modal, select menu, chips, secondary line ---------- */
.modal{position:fixed;inset:0;background:rgba(0,0,0,.66);backdrop-filter:blur(5px);display:none;z-index:45;align-items:flex-start;justify-content:center;padding:var(--mpt) 18px var(--mpb)}.modal.open{display:flex}
.mbox{background:var(--surface);border:2px solid var(--red);border-radius:18px;width:min(960px,100%);box-shadow:var(--sh3);--mbpt:18px;--mbpx:20px;padding:var(--mbpt) var(--mbpx) 20px;animation:pop .2s var(--ease);max-height:calc(var(--vvh) - var(--mpt) - var(--mpb));overflow:auto}
.mhd{display:flex;align-items:center;gap:12px;margin-bottom:14px;padding-bottom:12px;border-bottom:1px solid var(--sfl)}.mhd h2{font-family:var(--display);font-size:21px;font-weight:700;line-height:1.2;margin:0;letter-spacing:.3px;flex:1;min-width:0;overflow-wrap:break-word}
.fgrid{display:grid;grid-template-columns:repeat(auto-fit,minmax(260px,1fr));gap:12px 16px}.fgrid label{display:flex;flex-direction:column;gap:5px;font-size:11.5px;color:var(--muted);font-weight:600;letter-spacing:.4px;text-transform:uppercase}.fgrid select{width:100%;font-size:14px;text-transform:none;letter-spacing:0;font-weight:400}
.badge{display:inline-grid;place-content:center;min-width:18px;height:18px;padding:0 5px;border-radius:999px;background:var(--red);color:#fff;font-size:11px;font-weight:700;margin-left:2px}.badge.zero{background:rgba(255,255,255,.12);color:var(--silver)}
.chips{gap:6px}.chip{display:inline-flex;align-items:center;gap:6px;padding:3px 8px 3px 10px;border-radius:999px;background:rgba(228,0,15,.12);border:1px solid rgba(255,59,69,.45);font-size:12px;color:var(--ink)}.chip b{color:var(--red3);font-weight:600}.chip .rm{cursor:pointer;color:var(--muted);font-weight:700;padding:0 2px;border-radius:50%}.chip .rm:hover{color:#fff;background:var(--red2)}.chips .lbl{font-family:var(--pixel);font-size:8px;color:var(--muted);letter-spacing:1px;margin-right:4px}
.row.sub{justify-content:space-between;align-items:center;gap:14px}.row.sub .letters{display:flex;flex-wrap:wrap;align-items:center;gap:2px;flex:1;min-width:0}

/* ---------- compatibility icons + tooltip, install labels, rankings, empty tray ---------- */
.ci{display:inline-grid;place-content:center;width:20px;height:20px;border-radius:50%;border:1px solid var(--line2);background:rgba(255,255,255,.05);color:var(--silver);cursor:help;padding:0;margin-left:5px;vertical-align:middle;font:inherit;line-height:1}
.ci svg{width:12px;height:12px}.ci:hover,.ci:focus-visible{border-color:currentColor;background:rgba(255,255,255,.1)}
.ci-info{color:var(--info)}.ci-alt{color:var(--warn);border-color:rgba(240,160,48,.5)}.ci-uncertain{color:var(--gold)}.ci-blocker{color:var(--bad);border-color:rgba(255,90,90,.6)}
#tip{position:fixed;z-index:80;display:none;max-width:380px;background:linear-gradient(180deg,#26262e,#17171c);border:1px solid var(--line2);border-radius:var(--r2);box-shadow:var(--sh3);padding:12px 14px;font-size:13px;color:var(--ink2);line-height:1.45}
#tip.open{display:block}#tip h4{margin:0 0 6px;font-family:var(--display);font-size:14px;letter-spacing:.3px;color:#fff;display:flex;align-items:center;gap:8px}#tip h4 i{display:inline-grid;place-content:center;width:18px;height:18px;border-radius:50%;border:1px solid currentColor}#tip h4 i svg{width:11px;height:11px}
#tip.alt h4{color:var(--warn)}#tip.uncertain h4{color:var(--gold)}#tip.blocker h4{color:var(--bad)}#tip.info h4{color:var(--info)}#tip p{margin:0 0 5px}#tip p:last-child{margin:0}#tip .ev{color:var(--muted);font-size:12px;margin-top:6px;padding-top:6px;border-top:1px solid var(--line)}
.inst{font-weight:700}.inst.i-builtin{border-color:rgba(74,155,255,.55);color:var(--info);background:rgba(74,155,255,.12)}.inst.i-revision{border-color:rgba(242,182,50,.55);color:var(--gold);background:rgba(242,182,50,.1)}.inst.i-review{border-color:rgba(255,90,90,.55);color:var(--bad);background:rgba(255,90,90,.1)}.inst.i-new{border-color:rgba(57,211,122,.45);color:var(--ok);background:rgba(57,211,122,.08)}
.rk{font-family:var(--display);font-weight:700;color:var(--silver);white-space:nowrap}.rk.top{color:var(--gold)}.rk .dash{color:var(--dim);font-weight:400}.rk small{display:block;font-family:var(--font);font-weight:400;font-size:10.5px;color:var(--muted)}
.rankbadge{position:absolute;right:8px;top:8px;z-index:2;padding:3px 7px;border-radius:999px;background:rgba(20,20,24,.85);border:1px solid var(--line2);color:var(--silver);font-family:var(--pixel);font-size:6.5px;letter-spacing:.5px;pointer-events:none;backdrop-filter:blur(4px)}.rankbadge.top{border-color:rgba(242,182,50,.7);color:var(--gold)}
.sortsel{max-width:220px}
#details .ranks{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:8px;margin:6px 0 8px}#details .ranks .rb{background:rgba(255,255,255,.04);border:1px solid var(--line);border-radius:var(--r2);padding:8px 10px}#details .ranks .rb b{display:block;font-family:var(--display);font-size:20px;color:#fff}#details .ranks .rb.top b{color:var(--gold)}#details .ranks .rb span{font-size:11.5px;color:var(--muted)}
#tray li.empty{flex-direction:column;align-items:center;text-align:center;padding:26px 22px 22px;border-bottom:0;gap:6px}#tray li.empty .scene{position:relative;width:100%;max-width:330px;height:150px;margin:0 auto 6px;border-radius:var(--r3);background:radial-gradient(260px 120px at 50% 100%,rgba(228,0,15,.22),transparent 70%),linear-gradient(180deg,rgba(255,255,255,.04),rgba(255,255,255,.01));border:1px solid var(--line);overflow:hidden}
#tray li.empty .scene svg{position:absolute;left:50%;top:10px;transform:translateX(-50%);width:120px;height:auto;filter:drop-shadow(0 10px 16px rgba(0,0,0,.6))}#tray li.empty .scene .cast{position:absolute;left:0;right:0;bottom:16px;display:flex;justify-content:center;align-items:flex-end;gap:14px}#tray li.empty .scene .ground{position:absolute;left:0;right:0;bottom:0;height:16px;background:url("brand/ccs/ground.png") repeat-x;background-size:16px 16px;image-rendering:pixelated}
#tray li.empty h3{margin:4px 0 0;font-family:var(--display);font-size:18px;letter-spacing:1.5px;text-transform:uppercase;color:#fff}#tray li.empty p{margin:0;color:var(--ink2);font-size:13px;max-width:300px}#tray li.empty .hint{display:inline-flex;align-items:center;gap:8px;margin-top:8px;padding:6px 10px;border-radius:999px;border:1px solid var(--line2);background:rgba(255,255,255,.04);font-size:12px;color:var(--muted)}
#tray .dec{font-size:12px;padding:3px 24px 3px 8px;margin-top:4px;max-width:100%}
.howto .box{position:relative;padding-right:150px}.howto .deco{position:absolute;right:18px;bottom:14px;display:flex;gap:12px;align-items:flex-end;opacity:.9}.mhd .deco{display:flex;gap:8px;align-items:flex-end;margin-right:4px}
@media (max-width:900px){.howto .deco{display:none}.howto .box{padding-right:18px}}
.ci-input{color:#c58bff;border-color:rgba(197,139,255,.5)}.ci-input-opt{color:#8ab4ff}.ci-input-unk{color:var(--dim)}#tip.input h4{color:#c58bff}#tip.input-opt h4{color:#8ab4ff}#tip.input-unk h4{color:var(--silver)}
.policy{margin-top:6px;padding:7px 9px;border-radius:var(--r2);border:1px solid rgba(74,155,255,.35);background:rgba(74,155,255,.07);font-size:12px;color:var(--ink2)}.policy b{color:#fff}.policy .pend{display:block;margin-top:3px;color:var(--muted);font-size:11.5px}
.hwwarn{margin-top:6px;padding:6px 9px;border-radius:var(--r2);border:1px solid rgba(197,139,255,.45);background:rgba(197,139,255,.08);font-size:12px;color:var(--ink2)}
/* ---------- Open in Hakchi ---------- */
.btn.hk{background:linear-gradient(180deg,#ff2a36,var(--red2));border-color:#ff5a63;color:#fff;font-weight:700;letter-spacing:.3px;box-shadow:0 2px 12px var(--glow);padding:8px 14px}.btn.hk .ico,.btn.tray .ico{width:12px;height:12px}.btn.hk.off{background:linear-gradient(180deg,#3a3a44,#2a2a32);border-color:var(--line2);color:var(--silver);box-shadow:none}.btn.hk .cnt{font-family:var(--display);font-size:14px;margin:0 2px}
.btn.secondary{background:transparent;border-color:var(--line2);color:var(--ink2)}
#hkpanel .mbox{width:min(1100px,100%)}#hkpanel .sum{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:8px;margin:6px 0 12px}#hkpanel .sum .sb{background:rgba(255,255,255,.04);border:1px solid var(--line);border-radius:var(--r2);padding:8px 10px}#hkpanel .sum .sb b{display:block;font-family:var(--display);font-size:22px;color:#fff}#hkpanel .sum .sb span{font-size:11.5px;color:var(--muted)}#hkpanel .sum .sb.warn b{color:var(--warn)}#hkpanel .sum .sb.bad b{color:var(--bad)}#hkpanel .sum .sb.ok b{color:var(--ok)}#hkpanel .sum .sb.info b{color:var(--info)}
#hkpanel table.pv{width:100%;min-width:640px;table-layout:fixed;border-collapse:separate;border-spacing:0;font-size:12.5px}#hkpanel table.pv col.g{width:31%}#hkpanel table.pv col.k{width:12%}#hkpanel table.pv col.s{width:18%}#hkpanel table.pv col.e{width:11%}#hkpanel table.pv col.d{width:28%}
#hkpanel table.pv th{font-family:var(--display);font-size:11.5px;letter-spacing:.5px;text-transform:uppercase;color:var(--silver);text-align:left;padding:7px 8px;border-bottom:1px solid var(--line2);position:sticky;top:0;z-index:1;background:#1d1d24;box-shadow:1px 0 0 #1d1d24}   /* the shadow covers the hairline seam between header cells at fractional widths */
#hkpanel table.pv thead th:first-child{border-top-left-radius:calc(var(--r2) - 1px)}#hkpanel table.pv thead th:last-child{border-top-right-radius:calc(var(--r2) - 1px)}
#hkpanel table.pv td{padding:6px 8px;border-bottom:1px solid var(--line);vertical-align:top;overflow-wrap:anywhere;white-space:normal}#hkpanel table.pv td.g b{display:block;overflow-wrap:normal;word-break:normal}#hkpanel table.pv td.g .small{margin-top:2px;color:var(--muted)}
@media (max-width:900px){#hkpanel table.pv col.g{width:29%}#hkpanel table.pv col.k{width:11%}#hkpanel table.pv col.s{width:23%}#hkpanel table.pv col.e{width:12%}#hkpanel table.pv col.d{width:25%}}   /* a status label stays on one line */
#hkpanel table.pv th,#hkpanel table.pv td{display:table-cell}   /* the game list's narrow-window column rules (nth-child) are not this table's: every column stays */
#hkpanel table.pv tbody tr:last-child td{border-bottom:0}#hkpanel table.pv tbody.pvgrp td{padding:0;background:rgba(255,255,255,.025);border-top:1px solid var(--line2)}
#hkpanel .pvtog{display:flex;align-items:center;gap:8px;width:100%;padding:8px;background:none;border:0;color:var(--silver);font:inherit;font-weight:600;text-align:left;cursor:pointer}#hkpanel .pvtog:hover{color:#fff;background:rgba(255,255,255,.04)}#hkpanel .pvtog:focus-visible{outline:2px solid var(--info);outline-offset:-2px}
#hkpanel .pvtog .ar{display:inline-block;width:1em;transition:transform .15s}#hkpanel .pvtog[aria-expanded="true"] .ar{transform:rotate(90deg)}#hkpanel .pvtog .small{font-weight:400;color:var(--muted)}
#hkpanel .pvwrap{max-height:38vh;overflow:auto;border:1px solid var(--line);border-radius:var(--r2);background:#18181e;color-scheme:dark}
@media not (forced-colors:active){#hkpanel .pvwrap::-webkit-scrollbar{width:12px;height:12px}#hkpanel .pvwrap::-webkit-scrollbar-track{background:#18181e}#hkpanel .pvwrap::-webkit-scrollbar-corner{background:#18181e}
#hkpanel .pvwrap::-webkit-scrollbar-thumb{background:#4a4a58;border-radius:999px;border:3px solid #18181e}#hkpanel .pvwrap::-webkit-scrollbar-thumb:hover{background:#6c6c80}#hkpanel .pvwrap::-webkit-scrollbar-thumb:active{background:#8a8aa0}}
@supports not selector(::-webkit-scrollbar){#hkpanel .pvwrap{scrollbar-color:#4a4a58 #18181e}}
@media (prefers-reduced-motion:reduce){#hkpanel .pvtog .ar{transition:none}}
.st{display:inline-block;padding:1px 7px;border-radius:999px;font-size:11px;font-weight:600;border:1px solid var(--line2)}.st.ok{color:var(--ok);border-color:rgba(57,211,122,.45)}.st.info{color:var(--info);border-color:rgba(74,155,255,.5)}.st.warn{color:var(--warn);border-color:rgba(240,160,48,.5)}.st.bad{color:var(--bad);border-color:rgba(255,90,90,.5)}.st.dim{color:var(--muted)}
#hkpanel .msg{margin-top:10px;padding:9px 12px;border-radius:var(--r2);border:1px solid var(--line2);background:rgba(255,255,255,.04);font-size:13px;color:var(--ink2);line-height:1.5}#hkpanel .msg.bad{border-color:rgba(255,90,90,.5);background:rgba(255,90,90,.08)}#hkpanel .msg.ok{border-color:rgba(57,211,122,.45);background:rgba(57,211,122,.07)}#hkpanel .msg.warn{border-color:rgba(240,160,48,.5);background:rgba(240,160,48,.08)}#hkpanel .msg code{font-family:Consolas,monospace;font-size:12px;background:rgba(0,0,0,.35);padding:1px 5px;border-radius:4px}
#hkpanel .msg.envl{font-size:12px}#hkpanel .msg.envl .btn{padding:4px 9px;font-size:12px}#hkpanel .acts{display:flex;gap:8px;flex-wrap:wrap;align-items:center;margin-top:12px}#hkpanel .acts .sp{flex:1}
#hkpanel ol{margin:6px 0 0 18px;padding:0}#hkpanel li{margin:3px 0}
/* ---------- main ---------- */
main{max-width:var(--maxw);margin:0 auto;padding:16px 20px 30px}
.view{animation:fadein .25s var(--ease)}@keyframes fadein{from{opacity:0;transform:translateY(4px)}to{opacity:1;transform:none}}
table{width:100%;border-collapse:separate;border-spacing:0;background:var(--bg1);border:1px solid var(--line2);border-radius:var(--r2)}thead th:first-child{border-top-left-radius:var(--r2)}thead th:last-child{border-top-right-radius:var(--r2)}
th,td{padding:8px 10px;vertical-align:top;text-align:left}th{position:sticky;top:var(--tb-h);background:#202028;cursor:pointer;user-select:none;z-index:2;font-family:var(--display);font-weight:600;font-size:12.5px;letter-spacing:.6px;text-transform:uppercase;color:var(--silver);border-bottom:1px solid var(--line2)}th:hover{color:#fff}
tr.pick{cursor:pointer}tr.pick td{border-top:1px solid var(--line)}tbody tr.pick.alt:not(.sel):not(.review) td{background:rgba(255,255,255,.035)}
tr.pick:hover td{background:rgba(255,255,255,.05)}tr.sel td{background:rgba(228,0,15,.10)!important}tr.review td{background:rgba(242,182,50,.07)}
td .ttl{font-weight:700;font-size:14.5px;color:#fff}.det{display:inline-flex;align-items:center;cursor:pointer;color:var(--silver);border:1px solid var(--line2);border-radius:999px;padding:1px 9px;font-size:11px;margin-left:8px;background:rgba(255,255,255,.04);line-height:1.5}.det:hover{color:#fff;border-color:var(--red3);background:rgba(228,0,15,.15)}
button.det,button.star{font:inherit}
.thumb{width:48px;height:68px;object-fit:cover;border-radius:4px;background:#000;box-shadow:var(--sh1);border:1px solid rgba(255,255,255,.1)}
.star{cursor:pointer;color:#55545a;font-size:19px;line-height:1;user-select:none;background:none;border:0;padding:2px 4px;border-radius:6px;transition:transform .12s,color .12s}.star:hover{transform:scale(1.2);color:#9a8a4a}.star.on{color:var(--gold);text-shadow:0 0 8px rgba(242,182,50,.6)}
.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(188px,1fr));gap:14px}
.card{background:linear-gradient(180deg,var(--s2),var(--s1));border:1px solid var(--line2);border-radius:var(--r3);position:relative;display:flex;flex-direction:column;cursor:pointer;overflow:hidden;box-shadow:var(--sh1);transition:transform .18s var(--ease),box-shadow .18s,border-color .18s;max-width:300px;width:100%}
.card:hover{transform:translateY(-4px);box-shadow:var(--sh2);border-color:rgba(255,255,255,.3)}.card.sel{border-color:var(--red3);box-shadow:0 0 0 1px var(--red),0 10px 30px var(--glow)}.card.review{border-color:rgba(242,182,50,.5)}
.card .cover{position:relative;aspect-ratio:3/4.3;background:#000;border-bottom:1px solid var(--line)}.card .cover img,.card .cover .ph{width:100%;height:100%;object-fit:cover;aspect-ratio:auto}
.card .cover::after{content:"";position:absolute;inset:0;background:linear-gradient(180deg,rgba(0,0,0,.15),transparent 30%,transparent 80%,rgba(0,0,0,.35));pointer-events:none}
.card .selbadge{position:absolute;left:8px;top:8px;z-index:2;display:none;align-items:center;gap:5px;padding:3px 8px;border-radius:999px;background:var(--red);color:#fff;font-family:var(--pixel);font-size:7px;letter-spacing:1px;box-shadow:0 2px 10px var(--glow);pointer-events:none}.card.sel .selbadge{display:inline-flex}
.card .body{padding:10px 11px 8px;display:flex;flex-direction:column;gap:5px;flex:1}
.card .t{font-weight:700;font-size:14px;line-height:1.25;color:#fff}.card .m{font-size:12px;color:var(--muted)}
.card .ctl{display:flex;justify-content:space-between;align-items:center;margin-top:auto;padding-top:6px;border-top:1px solid var(--line);gap:6px}.card .ctl label{display:inline-flex;align-items:center;gap:6px;font-size:12.5px;color:var(--ink2);cursor:pointer}
.ph{display:flex;align-items:center;justify-content:center;background:linear-gradient(135deg,#3a3a44,#17171b);color:#e6e6e6;font-family:var(--pixel);font-size:8px;text-align:center;padding:6px;border-radius:4px;aspect-ratio:3/4.3;cursor:pointer;letter-spacing:1px}
.ph span{border:2px solid var(--red);padding:6px 8px;border-radius:4px;line-height:1.8}
/* ---------- tray ---------- */
/* the panel fills the part of the window that is actually visible: its bottom is the bottom of the fixed layer (above a phone browser's
   toolbar, where 100vh is the taller toolbar-hidden height) and never below the measured visible viewport (--vpt/--vph, navigation.js) */
#tray{position:fixed;right:0;top:var(--vpt,0px);bottom:0;max-height:var(--vph,100dvh);width:min(440px,100vw);background:linear-gradient(180deg,#1b1b21,#121216);border-left:1px solid var(--line2);box-shadow:-20px 0 60px rgba(0,0,0,.6);transform:translateX(102%);transition:transform .28s var(--ease);z-index:40;display:flex;flex-direction:column;overflow-y:auto}   /* overflow: a last resort when even the fixed parts do not fit (a keyboard over a short phone) */
#tray.open{transform:none}#tray .hd{padding:14px 16px;border-bottom:1px solid var(--line2);display:flex;justify-content:space-between;align-items:center;gap:10px;background:linear-gradient(rgba(228,0,15,.06),rgba(228,0,15,.06)),#1b1b21}
#tray .hd .ttl{font-family:var(--display);font-weight:700;font-size:18px;letter-spacing:1px;text-transform:uppercase;flex:1 1 auto;min-width:0;overflow-wrap:anywhere;position:relative;padding-left:30px;display:-webkit-box;-webkit-box-orient:vertical;-webkit-line-clamp:3;overflow:hidden}#tray .hd .ttl img{position:absolute;left:0;top:50%;transform:translateY(-50%)}   /* a long name wraps (three lines at most), its icon stays beside it */
#tray .sub{padding:10px 16px;border-bottom:1px solid var(--line);font-size:12.5px;color:var(--ink2);display:flex;flex-direction:column;gap:6px}
/* a short window: the header, the summary and the buttons never push the list out; the summary gives way first (it scrolls), the list
   keeps room for its rows. If even that does not fit, the panel itself scrolls between its header and its buttons, which stay pinned
   (title and Close never leave the visible page). A very short visible page (html.vp-short, navigation.js: a keyboard over a short phone)
   gets a one-line title and tighter header and footer padding (the 44 px buttons stay), and the summary and the list scroll as one region
   between them (no strip-sized scrollers, no half-cut line) */
#tray>.hd,#tray>.ft,#tray>.notice{flex:none}#tray>.sub{flex:0 1 auto;min-height:0;overflow-y:auto}#tray>.hd{position:sticky;top:0;z-index:3}#tray>.ft{position:sticky;bottom:0;z-index:3}
#tray ul{list-style:none;margin:0;padding:0;overflow:auto;flex:1 1 0;min-height:min(132px,40%)}@media (max-height:500px){#tray .hd .ttl{-webkit-line-clamp:1}#tray ul{min-height:min(96px,35%)}}
html.vp-short #tray .hd .ttl{-webkit-line-clamp:1}html.vp-short #tray>.sub,html.vp-short #tray ul{flex:none;min-height:0;overflow:visible}html.vp-short #tray ul{margin-bottom:2px}html.vp-short #tray>.hd{padding-top:6px;padding-bottom:6px}html.vp-short #tray>.ft{padding-top:6px;padding-bottom:calc(6px + env(safe-area-inset-bottom))}#tray li{display:flex;gap:10px;padding:9px 16px;border-bottom:1px solid var(--line);align-items:flex-start}#tray li:hover{background:rgba(255,255,255,.03)}
#tray li img{width:36px;height:51px;object-fit:cover;border-radius:3px;background:#000;border:1px solid var(--line2)}#tray li.empty .scene .cast img{width:auto;height:auto;object-fit:unset;border-radius:0;background:transparent;border:0}#tray .tl{cursor:pointer;color:#fff}#tray .tl:hover{color:var(--red3)}
#tray .x{cursor:pointer;color:var(--muted);font-weight:700;margin-left:auto;border:1px solid transparent;border-radius:6px;padding:2px 7px;line-height:1.2}#tray .x:hover{color:#fff;background:var(--red2);border-color:var(--red3)}
#tray .ft{padding:12px 16px;border-top:1px solid var(--line2);display:flex;gap:8px;justify-content:space-between;align-items:center;background:var(--bg1)}

/* ---------- docked My Collection (wide screens): the page keeps its full-width hero and reflows beside the panel ---------- */
:root{--dockw:440px}
@media (min-width:1000px){body.dock{padding-right:var(--dockw)}body.dock .hero{margin-right:calc(-1*var(--dockw))}body.dock #tray{box-shadow:none;border-left:1px solid var(--line2)}}
/* ---------- details ---------- */
#details{position:fixed;inset:0;background:rgba(0,0,0,.72);backdrop-filter:blur(6px);display:none;z-index:50;align-items:center;justify-content:center;padding:var(--mpb)}
#details.open{display:flex}#details .box{background:linear-gradient(180deg,#22222a,#15151a);border:2px solid var(--red);border-radius:var(--r3);max-width:1040px;width:100%;max-height:calc(var(--vvh) - 2*var(--mpb));overflow:auto;padding:22px;display:grid;grid-template-columns:300px 1fr;gap:24px;box-shadow:var(--sh3);position:relative;animation:pop .22s var(--ease)}
@keyframes pop{from{opacity:0;transform:scale(.97) translateY(8px)}to{opacity:1;transform:none}}
#details img{width:100%;border-radius:var(--r2);background:#000;box-shadow:var(--sh2);border:1px solid var(--line2)}
#details h2{font-family:var(--display);font-size:30px;line-height:1.05;margin:0 0 4px;color:#fff;letter-spacing:-.3px}
#details .sec{margin-top:16px;padding-top:10px;border-top:1px solid var(--line)}#details .sec.dtext p{margin:0 0 8px;line-height:1.6;max-width:68ch}#details .sec.dtext p.miss{color:var(--muted,#9a9a9a);font-style:italic}#details .sec h3{margin:0 0 6px;font-family:var(--pixel);font-size:8px;letter-spacing:1.5px;color:var(--red3);text-transform:uppercase}
#details dl{display:grid;grid-template-columns:max-content 1fr;gap:4px 14px;font-size:13.5px;margin:0}#details dt{color:var(--muted)}#details dd{margin:0;color:var(--ink2)}
#details .dframe{position:relative;max-width:1040px;width:100%;display:flex;flex-direction:column;max-height:100%}#details .dframe>.box{max-width:none}
#details .close{position:absolute;right:16px;top:12px;z-index:6;background:rgba(26,26,32,.92);font-size:20px;cursor:pointer;color:var(--muted);width:34px;height:34px;display:grid;place-content:center;border-radius:50%;border:1px solid transparent}#details .close:hover{color:#fff;background:rgba(255,255,255,.08);border-color:var(--line2)}
#details .side{display:flex;flex-direction:column;gap:10px}#details .side label{display:inline-flex;align-items:center;gap:8px;cursor:pointer}
/* ---------- hover preview ---------- */
#hover{position:fixed;z-index:60;pointer-events:auto;cursor:default;display:none;background:linear-gradient(180deg,#26262e,#16161b);border:1px solid var(--line2);border-top:3px solid var(--red);border-radius:var(--r2);box-shadow:var(--sh3);padding:8px}#hover img{width:360px;max-width:80vw;height:auto;display:block;border-radius:6px}#hover .cap{font-size:12.5px;color:var(--ink2);margin-top:6px;max-width:360px;font-weight:600}
/* ---------- misc ---------- */
.toast{position:fixed;left:50%;bottom:22px;transform:translateX(-50%) translateY(10px);background:#1d1d23;color:#fff;padding:10px 16px;border-radius:var(--r2);font-size:13px;opacity:0;transition:opacity .2s,transform .2s;z-index:70;pointer-events:none;border:1px solid var(--line2);border-left:4px solid var(--red);box-shadow:var(--sh2);max-width:min(560px,90vw)}.toast.show{opacity:1;transform:translateX(-50%)}
.howto{max-width:var(--maxw);margin:0 auto;padding:0 20px 30px}.howto .box{background:var(--bg1);border:1px solid var(--line2);border-radius:var(--r3);padding:16px 170px 16px 18px}@media (max-width:900px){.howto .box{padding-right:18px}}
.howto h2{font-family:var(--display);font-size:18px;margin:0 0 10px;letter-spacing:1px;text-transform:uppercase}.steps{display:grid;grid-template-columns:repeat(auto-fit,minmax(240px,1fr));gap:12px}.step{display:flex;gap:10px;font-size:13px;color:var(--ink2)}.step .n{flex:none;width:26px;height:26px;border-radius:50%;background:var(--red);color:#fff;display:grid;place-content:center;font-family:var(--pixel);font-size:9px}
footer{border-top:1px solid var(--line2);background:linear-gradient(180deg,#0f0f12,#070708);padding:22px 20px 26px}footer .in{max-width:var(--maxw);margin:0 auto}
footer .support{font-size:12.5px;color:var(--muted);max-width:1100px;margin:14px auto 0;text-align:center;line-height:1.6}footer .support.supportnote{display:block;margin-top:4px}footer .support a{color:var(--ink2);font-weight:600;text-decoration:none;display:inline-flex;align-items:center;gap:6px}footer .support a:hover{color:#fff;text-decoration:underline}footer .support .heart{image-rendering:pixelated;flex:none}
footer .legal{font-size:12px;color:var(--dim);max-width:1100px;margin:14px auto 0;text-align:center;line-height:1.6}footer .legal .copyright{display:block;color:var(--muted);margin-bottom:4px}footer .legal .copyright a{color:inherit;font-weight:600}
@media (prefers-reduced-motion:reduce){*,*::before,*::after{animation:none!important;transition:none!important;scroll-behavior:auto!important}}
@media (max-width:1400px){.row.sub{flex-direction:column;align-items:flex-start;gap:4px}.row.sub .letters{flex:none;width:100%}.notice{white-space:normal}.toolbar .in{padding:6px 12px 6px;gap:5px}.toolbar input[type=search]{min-width:180px}.toolbar .btn{padding:5px 8px;font-size:12.5px}.toolbar select,.toolbar input[type=search]{padding:5px 8px;font-size:13px}.brand .nm{font-size:14px}.stats{font-size:12.5px}.letters a{min-width:20px;padding:1px 3px;font-size:12px}.notice{font-size:11.5px}.notice>span:last-child{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}.notice .meter{width:110px}}
@media (max-width:1100px){.hero h1{font-size:clamp(24px,5vw,36px);white-space:normal}}
@media (max-width:900px){.hardware svg{max-width:120px}.hardware .pad{max-width:60px}}
@media (max-width:640px){.hero-inner{grid-template-columns:1fr}.hardware{display:none}}
@media (max-width:900px){th:nth-child(6),td:nth-child(6),th:nth-child(8),td:nth-child(8),th:nth-child(11),td:nth-child(11){display:none}#details .box{grid-template-columns:minmax(0,1fr)}#details .mono{overflow-wrap:anywhere}.brand .nm small{display:none}.parade{height:64px}.parade .cast{gap:6px}}
@media (max-width:640px){th:nth-child(7),td:nth-child(7),th:nth-child(10),td:nth-child(10),th:nth-child(13),td:nth-child(13){display:none}.hero-inner{padding:22px 16px 6px}.toolbar .in{padding:8px 12px}main{padding:12px}.grid{grid-template-columns:repeat(auto-fill,minmax(150px,1fr));gap:10px}.howto,footer{padding-left:12px;padding-right:12px}}
__STUDIO_CSS__
@font-face{font-family:"Silkscreen";src:url("brand/home/fonts/Silkscreen-Regular.ttf") format("truetype");font-display:swap}
@font-face{font-family:"VT323";src:url("brand/home/fonts/VT323-Regular.ttf") format("truetype");font-display:swap}
@font-face{font-family:"Cinzel";src:url("brand/home/fonts/Cinzel.ttf") format("truetype");font-weight:400 900;font-display:swap}
@font-face{font-family:"Pixelify Sans";src:url("brand/home/fonts/PixelifySans.ttf") format("truetype");font-weight:400 700;font-display:swap}
@font-face{font-family:"Space Mono";src:url("brand/home/fonts/SpaceMono-Regular.ttf") format("truetype");font-weight:400;font-display:swap}
@font-face{font-family:"Space Mono";src:url("brand/home/fonts/SpaceMono-Bold.ttf") format("truetype");font-weight:700;font-display:swap}
@font-face{font-family:"CCS HD Sans";src:url("brand/home/hd/fonts/Barlow-Regular.ttf") format("truetype");font-weight:100 500;font-display:swap}
@font-face{font-family:"CCS HD Sans";src:url("brand/home/hd/fonts/Barlow-SemiBold.ttf") format("truetype");font-weight:600;font-display:swap}
@font-face{font-family:"CCS HD Sans";src:url("brand/home/hd/fonts/Barlow-Bold.ttf") format("truetype");font-weight:700 900;font-display:swap}
@font-face{font-family:"CCS HD px";src:url("brand/home/hd/fonts/Barlow-Bold.ttf") format("truetype");font-weight:100 900;size-adjust:143%;font-display:swap}
@font-face{font-family:"CCS HD silk";src:url("brand/home/hd/fonts/Barlow-SemiBold.ttf") format("truetype");font-weight:100 900;size-adjust:90%;font-display:swap}
@font-face{font-family:"CCS HD vt";src:url("brand/home/hd/fonts/Barlow-Regular.ttf") format("truetype");font-weight:100 900;size-adjust:80%;font-display:swap}
</style></head><body>
<a class="skip" href="#main">{{t:studio.build_html.page.skip_to_catalog}}</a>
<div class="stickyhead" id="stickyHead">
<header class="hero" id="hero">
 <div class="hero-inner">
  <div>
   <div class="lockup"><h1><a class="brandhome wmark" id="brandHome" href="./" aria-label="{{a:studio.build_html.hero.home_label}}" title="{{a:studio.build_html.hero.home_tooltip}}"><span class="wm1">Classic Cart</span><span class="wm2">Studio</span></a></h1>
   <p class="lede tagline">{{t:studio.build_html.hero.tagline}}</p></div>
   <div class="pills"><span class="pill"><span class="led"></span>{{t:studio.build_html.hero.games_in_catalog}}</span><span class="pill">{{t:studio.build_html.hero.in_collection}}</span><span class="pill">{{t:studio.build_html.hero.favorites}}</span></div>
  </div>
  <div class="hardware dlwrap"><a class="dlbtn" id="dlApp" aria-label="{{a:studio.build_html.hero.download_label}}" href="https://github.com/Rance9/Classic-Cart-Studio/releases/latest" rel="noopener"><span class="dlic" aria-hidden="true"><svg viewBox="0 0 16 16" fill="currentColor"><path d="M1 1h6.6v6.6H1zM8.4 1H15v6.6H8.4zM1 8.4h6.6V15H1zM8.4 8.4H15V15H8.4z"/></svg></span><span class="dlt">{{t:studio.build_html.hero.download_button}}</span></a></div>
  <div class="hardware dlwrap cbrwrap" id="cbrWrap" hidden><button class="dlbtn" id="consoleBackupBtn" type="button" aria-label="CCS Console Workbench" title="{{a:studio.build_html.hero.workbench_tooltip}}"><span class="dlic wb" aria-hidden="true">__WRENCH__</span><span class="dlt"><b>Console</b><small>Workbench</small></span></button></div>
 </div>
 <div class="parade" aria-hidden="true"><div class="lane"><div class="cast">__HERO_CAST__</div></div><div class="ground"></div></div>
</header>
<div class="toolbar" id="toolbar"><div class="in">
<div class="row bar">
 <button class="tvbtn" id="tvBtn" type="button" title="{{a:studio.build_html.toolbar.open_home_tooltip}}"><img src="brand/public/as-seen-on-tv.png" alt="" width="48" height="38"><span class="tvbl"><b>{{t:studio.build_html.toolbar.open_home}}</b></span></button>
 <div class="menuwrap" id="collWrap"><button id="collBtn" class="btn collbtn" aria-haspopup="menu" title="{{a:studio.build_html.toolbar.collections_tooltip}}"><img class="px ico" src="brand/ccs/icon-cartridge.png" alt="" onerror="this.remove()"><span class="cl"><span id="collName">{{t:studio.build_html.menu.coll.label}}</span><span class="clo" id="collLoName" hidden></span></span><svg class="ico chev" viewBox="0 0 10 6"><path d="M0 0l5 6 5-6z" fill="currentColor"/></svg></button>
__M_COLL__</div>
 <div class="actions">
 <button id="addBtn" class="btn hk" type="button" aria-label="{{a:studio.build_html.toolbar.add_game_files}}" title="{{a:studio.build_html.toolbar.add_game_files_tooltip}}"><svg class="ico" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round"><path d="M8 3v10M3 8h10"/></svg><span class="bl">{{t:studio.build_html.toolbar.add_game_files}}</span><span class="bls">{{t:studio.build_html.toolbar.add_game_files_short}}</span></button>
 <button id="restoreBtn" class="btn" type="button" aria-label="{{a:studio.build_html.toolbar.restore}}" title="{{a:studio.build_html.toolbar.restore_tooltip}}"><svg class="ico" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M2.5 8a5.5 5.5 0 1 0 1.6-3.9"/><path d="M2.5 2.8v2.6h2.6"/></svg><span class="bl">{{t:studio.build_html.toolbar.restore}}</span></button>
 <button class="btn" id="hkBtn" type="button" aria-label="{{a:studio.build_html.toolbar.install}}" title="{{a:studio.build_html.toolbar.install_tooltip}}"><img class="px ico" src="brand/ccs/icon-a.png" alt="" onerror="this.remove()"><span id="hkLabel">{{t:studio.build_html.toolbar.install}}</span></button>
 <span class="barhidden" hidden><button id="trayBtn" class="btn tray" type="button">{{t:studio.build_html.toolbar.games_in_collection}}<span class="badge" id="trayBadge">0</span></button><button class="btn" id="homeBtn" type="button" hidden>{{t:studio.build_html.toolbar.home_settings}}</button></span>
 <div class="menuwrap right"><button id="appBtn" class="btn appbtn" aria-haspopup="menu" aria-label="{{a:studio.build_html.toolbar.studio_menu_label}}" title="{{a:studio.build_html.toolbar.studio_menu_tooltip}}"><svg class="ico" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"><path d="M2.5 4h11M2.5 8h11M2.5 12h11"/></svg><span class="fl">Studio</span></button>
__M_APP__</div>
 </div>
 <button id="export" hidden></button><button id="importBtn" hidden></button><button id="foldBtn" hidden aria-expanded="true"></button><span id="foldBadge" hidden></span>
 <input type="file" id="sdFile" accept="application/json,.json" hidden><input type="file" id="import" accept="application/json" hidden>
</div>
<div class="toolsfold" id="toolsFold">
<div class="row tools">
 <input id="q" type="search" placeholder="{{a:studio.build_html.toolbar.search}}" aria-label="{{a:studio.build_html.toolbar.search}}" title="{{a:studio.build_html.toolbar.search_tooltip}}">
 <button id="filtersBtn" class="btn" aria-haspopup="dialog"><svg class="ico" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8"><path d="M2 3h12M4 8h8M6 13h4"/></svg><span class="fl">{{t:studio.build_html.toolbar.filter_sort}}</span><span class="badge" id="filtersBadge" hidden></span></button>
 <select id="sysSel" class="btn sysbtn" aria-label="{{a:studio.systems.toolbar.system_label}}" title="{{a:studio.systems.toolbar.system_label}}"><option value="">{{t:studio.systems.filter.system_all}}</option></select>
 <div class="menuwrap right" id="moreWrap"><button id="moreBtn" class="btn iconbtn" aria-haspopup="menu" aria-label="{{a:studio.build_html.toolbar.more_actions}}" title="{{a:studio.build_html.toolbar.more_actions}}"><svg class="ico" viewBox="0 0 16 16" fill="currentColor"><circle cx="3" cy="8" r="1.6"/><circle cx="8" cy="8" r="1.6"/><circle cx="13" cy="8" r="1.6"/></svg></button>
__M_MORE__</div>
 <div class="menuwrap"><button id="selectBtn" class="btn" aria-haspopup="menu">{{t:studio.build_html.toolbar.view_menu}} <svg class="ico chev" viewBox="0 0 10 6"><path d="M0 0l5 6 5-6z" fill="currentColor"/></svg></button>
__M_SELECT__</div>
 <div class="seg" role="group" aria-label="{{a:studio.build_html.toolbar.view_group}}"><button id="vGrid" class="btn active">{{t:studio.build_html.toolbar.grid}}</button><button id="vList" class="btn">{{t:studio.build_html.toolbar.list}}</button></div>
 <button id="catBtn" class="btn" title="{{a:studio.build_html.toolbar.catalog_tooltip}}" aria-label="{{a:studio.build_html.toolbar.catalog}}"><svg class="ico" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"><path d="M2.5 3.2c2-.9 3.8-.9 5.5.4v9.6c-1.7-1.3-3.5-1.3-5.5-.4z"/><path d="M13.5 3.2c-2-.9-3.8-.9-5.5.4v9.6c1.7-1.3 3.5-1.3 5.5-.4z"/></svg><span class="cbl">{{t:studio.build_html.toolbar.catalog}}</span><span class="cbs" aria-hidden="true">{{t:studio.build_html.toolbar.catalog_short}}</span></button>
</div>
<div class="row sub" id="subRow"><span class="stats" id="stats"></span><div class="letters" id="letters"></div><div class="chips" id="chips" hidden></div><div class="subinfo"><button class="conn" id="connPill" title="{{a:studio.build_html.toolbar.connection_tooltip}}"><span class="dot"></span>{{t:studio.build_html.toolbar.connection_checking}}</button></div></div>
<button class="foldhide" id="foldHide" type="button" hidden></button>
</div>
</div></div>
</div>
<main id="main">
<div id="cvPanel" class="cvpanel" hidden></div>
<div id="listView" class="view"><div class="tablewrap" id="tablewrap"><table id="t"><thead><tr><th class="cvth"><span class="vh">{{t:studio.build_html.list.col_play}}</span></th><th>{{t:studio.build_html.list.col_art}}</th><th data-k="display_title">{{t:studio.build_html.list.col_title}}</th><th data-k="rank:consensus" id="thRank" title="{{a:studio.build_html.list.col_rank_tooltip}}">{{t:studio.build_html.list.col_rank}}</th><th data-k="year">{{t:studio.build_html.list.col_year}}</th><th data-k="publisher">{{t:studio.build_html.list.col_publisher}}</th><th data-k="genre">{{t:studio.build_html.list.col_genre}}</th><th data-k="players">{{t:studio.build_html.list.col_players}}</th><th data-k="builtin_status">{{t:studio.build_html.list.col_built_in}}</th><th data-k="mapper">{{t:studio.build_html.list.col_mapper}}</th><th>{{t:studio.build_html.list.col_identity_header}}</th><th data-k="recommended_emulator">{{t:studio.build_html.list.col_emulator_notes}}</th><th data-k="payload_size">{{t:studio.build_html.list.col_size}}</th><th>★</th></tr></thead><tbody id="tb"></tbody></table></div></div>
<div id="gridView" class="grid view" hidden></div>
<div id="noMatch" class="nomatch" role="status" hidden><b>{{t:studio.build_html.list.no_match}}</b><div class="small" id="noMatchWhy"></div><div class="nmacts"><button class="btn sm" id="nmSearch">{{t:studio.build_html.list.clear_search}}</button><button class="btn sm secondary" id="nmFilters">{{t:studio.build_html.list.clear_filters}}</button></div></div>
</main>
<div id="playv" class="playv" role="dialog" aria-modal="true" aria-labelledby="playvTitle" hidden><div class="playvhd"><b id="playvTitle"></b><span class="small">{{t:studio.build_html.player.menu_hint}}</span><button type="button" class="btn sm" id="playvMenu">{{t:studio.build_html.player.game_menu}}</button></div><div class="playvhost" id="playvHost"></div></div>
<section class="howto"><div class="box"><span class="deco" aria-hidden="true">__HOWTO_CAST__</span><h2>{{t:studio.build_html.howto.title}}</h2><div class="steps">
<div class="step"><span class="n">1</span><div>{{t:studio.build_html.howto.step_play}}</div></div>
<div class="step"><span class="n">2</span><div>{{t:studio.build_html.howto.step_add}}</div></div>
<div class="step"><span class="n">3</span><div>{{t:studio.build_html.howto.step_home}} <button class="btn sm secondary" type="button" data-guide="start">{{t:studio.build_html.howto.open_guide}}</button></div></div>
</div><p class="small" style="margin:12px 0 0">{{t:studio.build_html.howto.no_downloads}}</p></div></section>
<footer><div class="in">
<p class="support"><a href="#" data-guide="legal" class="legallink">{{t:studio.build_html.footer.legal_privacy}}</a><span class="dotsep"> · </span><a href="https://classic-cart-studio.printful.me/" target="_blank" rel="noopener" class="merchlink" title="{{a:studio.build_html.footer.merch_tooltip}}"><span aria-hidden="true">👕</span>{{t:studio.build_html.footer.merch}}</a><span class="dotsep"> · </span><a href="https://github.com/sponsors/Rance9" rel="noopener" title="{{a:studio.build_html.footer.sponsors_tooltip}}"><svg class="heart" viewBox="0 0 9 8" width="14" height="12" aria-hidden="true" shape-rendering="crispEdges"><path fill="#e4000f" d="M1 0h2v1h1v1h1V1h1V0h2v1h1v3H8v1H7v1H6v1H5v1H4V7H3V6H2V5H1V4H0V1h1z"/><path fill="#ff6b73" d="M1 1h1v1H1z"/></svg>{{t:studio.build_html.footer.support}}</a></p>
<p class="support supportnote small">{{t:studio.build_html.footer.support_note}}</p>
<p class="legal">__COPYRIGHT__{{t:studio.build_html.footer.legal_private}} {{t:studio.build_html.footer.catalog_library}}</p></div></footer>
<div id="hkpanel" class="modal" role="dialog" aria-modal="true" aria-labelledby="hkTitle"><div class="mbox"><div class="mhd"><h2 id="hkTitle">{{t:studio.build_html.install_panel.title}}</h2><span class="small" id="hkSub"></span><button type="button" class="mclose" id="hkClose" aria-label="{{a:studio.build_html.install_panel.close}}" title="{{a:studio.build_html.install_panel.close}}">✕</button></div><div id="hkBody" data-terms></div></div></div>
<div id="filters" class="modal" role="dialog" aria-modal="true" aria-labelledby="filtersTitle"><div class="mbox">
<div class="mhd"><h2 id="filtersTitle">{{t:studio.build_html.filters.title}}</h2><span class="deco" aria-hidden="true">__FILTERS_CAST__</span><span class="small" id="filtersCount"></span></div>
<div class="fsec"><h3>{{t:studio.build_html.filters.sort_heading}}</h3><div class="fgrid">
<label>{{t:studio.build_html.filters.sort_by}}<select id="sortSel"></select></label>
<label>{{t:studio.build_html.filters.direction}}<select id="sortDir"><option value="asc">{{t:studio.build_html.filters.ascending}}</option><option value="desc">{{t:studio.build_html.filters.descending}}</option></select></label>
</div></div>
<div class="fsec"><h3>{{t:studio.build_html.filters.library_heading}}</h3><div class="fgrid">
<label class="ext" id="extLabel" title="{{a:studio.build_html.filters.extended_tooltip}}"><span>{{t:studio.build_html.filters.catalog_scope}}</span><span class="extrow"><input type="checkbox" id="extToggle"> {{t:studio.build_html.filters.extended_library}} <button type="button" class="info" id="extInfo" aria-label="{{a:studio.build_html.filters.extended_info}}">i</button></span><span class="small">{{t:studio.build_html.filters.extended_note}}</span></label>
<label>{{t:studio.systems.filter.system_label}}<select id="fSys"><option value="">{{t:studio.systems.filter.system_all}}</option></select></label>
<label>{{t:studio.build_html.filters.built_in_label}}<select id="fBuilt"><option value="" selected>{{t:studio.build_html.filters.all_games}}</option><option value="hideexact">{{t:studio.build_html.filters.built_in_hide}}</option><option value="exact">{{t:studio.build_html.filters.built_in_only}}</option><option value="other">{{t:studio.build_html.filters.built_in_other_versions}}</option><option value="not">{{t:studio.build_html.filters.built_in_not}}</option></select></label>
<label>{{t:studio.build_html.filters.show_label}}<select id="fSel"><option value="">{{t:studio.build_html.filters.show_all}}</option><option value="1">{{t:studio.build_html.filters.show_checked}}</option><option value="0">{{t:studio.build_html.filters.show_not_checked}}</option><option value="fav">{{t:studio.build_html.filters.show_favorites}}</option></select></label>
<label class="ext" title="{{a:studio.build_html.filters.tech_columns_tooltip}}"><span>{{t:studio.build_html.filters.list_label}}</span><span class="extrow"><input type="checkbox" id="techCols"> {{t:studio.build_html.filters.tech_columns}}</span></label>
</div></div>
<div class="fsec"><h3>{{t:studio.build_html.filters.details_heading}}</h3><div class="fgrid">
<label>{{t:studio.build_html.filters.genre_label}}<select id="fGenre"><option value="">{{t:studio.build_html.filters.genre_any}}</option></select></label>
<label>{{t:studio.build_html.filters.publisher_label}}<select id="fPub"><option value="">{{t:studio.build_html.filters.publisher_any}}</option></select></label>
<label>{{t:studio.systems.filter.region_label}}<select id="fRegion"><option value="">{{t:studio.systems.filter.region_any}}</option></select></label>
<label>{{t:studio.build_html.filters.year_label}}<select id="fYear"><option value="">{{t:studio.build_html.filters.year_any}}</option></select></label>
<label>{{t:studio.build_html.filters.players_label}}<select id="fPlayers"><option value="">{{t:studio.build_html.filters.players_any}}</option><option value="1">{{t:studio.build_html.filters.players_one}}</option><option value="2">{{t:studio.build_html.filters.players_two}}</option><option value="2sim">{{t:studio.build_html.filters.players_two_together}}</option><option value="2alt">{{t:studio.build_html.filters.players_two_turns}}</option><option value="3+">{{t:studio.build_html.filters.players_three_plus}}</option><option value="?">{{t:studio.build_html.filters.players_unknown}}</option></select></label>
<label id="fRankLabel">{{t:studio.build_html.filters.ranking_label}}<select id="fRank"><option value="">{{t:studio.build_html.filters.all_games}}</option><option value="top10">{{t:studio.build_html.filters.ranking_top_10}}</option><option value="top25">{{t:studio.build_html.filters.ranking_top_25}}</option><option value="top50">{{t:studio.build_html.filters.ranking_top_50}}</option><option value="top100">{{t:studio.build_html.filters.ranking_top_100}}</option><option value="any">{{t:studio.build_html.filters.ranking_any_list}}</option><option value="two">{{t:studio.build_html.filters.ranking_two_lists}}</option><option value="unranked">{{t:studio.build_html.filters.ranking_not_ranked}}</option></select></label>
</div></div>
<details class="fsec"><summary><h3>{{t:studio.build_html.filters.technical_heading}}</h3></summary><div class="fgrid">
<label>{{t:studio.build_html.filters.emulator_label}}<select id="fEmu"><option value="">{{t:studio.build_html.filters.emulator_any}}</option><option value="kachikachi">{{t:studio.build_html.filters.emulator_built_in}}</option><option value="RetroArch">RetroArch</option><option value="unknown">{{t:studio.build_html.filters.emulator_unknown}}</option></select></label>
<label>{{t:studio.build_html.filters.identity_label}}<select id="fVer"><option value="">{{t:studio.build_html.filters.identity_any}}</option><option value="verified">{{t:studio.build_html.filters.identity_verified}}</option><option value="cartdb">{{t:studio.build_html.filters.identity_cartdb}}</option><option value="xval">{{t:studio.build_html.filters.identity_cross_validated}}</option><option value="single">{{t:studio.build_html.filters.identity_single_source}}</option><option value="review">{{t:studio.build_html.filters.identity_needs_review}}</option></select></label>
<label>{{t:studio.build_html.filters.licensed_label}}<select id="fLic"><option value="">{{t:studio.build_html.filters.licensed_any}}</option><option value="licensed">{{t:studio.build_html.filters.licensed_licensed}}</option><option value="unlicensed">{{t:studio.build_html.filters.licensed_unlicensed}}</option></select></label>
<label>{{t:studio.build_html.filters.controllers_label}}<select id="fInput"><option value="">{{t:studio.build_html.filters.all_games}}</option><option value="standard">{{t:studio.build_html.filters.controllers_standard}}</option><option value="required">{{t:studio.build_html.filters.controllers_required}}</option><option value="optional">{{t:studio.build_html.filters.controllers_optional}}</option><option value="lightgun">{{t:studio.build_html.filters.controllers_light_gun}}</option><option value="unknown">{{t:studio.build_html.filters.controllers_unknown}}</option></select></label>
</div></details>
<div class="acts facts"><button class="btn sm ghost" id="filtersReset" title="{{a:studio.build_html.filters.reset_tooltip}}">{{t:studio.build_html.filters.reset}}</button><span class="small">{{t:studio.build_html.filters.note}}</span><span class="sp"></span><button class="btn sm secondary" id="filtersCancel">{{t:studio.build_html.filters.cancel}}</button><button class="btn primary sm" id="filtersDone">{{t:studio.build_html.filters.apply}}</button></div>
</div></div>
<aside id="tray" aria-label="{{a:studio.build_html.tray.label}}"><div class="hd"><span class="ttl"><img class="px" src="brand/ccs/icon-cartridge.png" alt="" width="24" height="24" onerror="this.remove()"> {{t:studio.build_html.tray.title}}</span><span id="trayCount" class="small"></span><button id="trayClose" class="btn sm">{{t:studio.build_html.tray.close}}</button></div>
<button class="notice" id="storage" type="button" title="{{a:studio.build_html.tray.storage_tooltip}}"></button>
<div class="sub" id="traySub"></div><ul id="trayList"></ul><div class="ft"><span class="sp"></span><button class="btn secondary sm" id="trayExport">{{t:studio.build_html.tray.back_up}}</button> <button class="btn hk sm" id="trayHk">{{t:studio.build_html.tray.install}}</button></div></aside>
<nav class="mbar" id="mbar" aria-label="{{a:studio.build_html.mobile_bar.label}}"><button type="button" id="mbGoHome" aria-label="{{a:studio.build_html.mobile_bar.home_label}}"><svg viewBox="0 0 16 16" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"><path d="M2 7.5L8 2.5l6 5V14H10v-4H6v4H2z"/></svg><span>{{t:studio.build_html.mobile_bar.home}}</span></button><button type="button" id="mbColl" aria-label="{{a:studio.build_html.mobile_bar.collections_label}}"><svg viewBox="0 0 20 20" aria-hidden="true"><rect x="3" y="4" width="14" height="12" rx="2" fill="none" stroke="currentColor" stroke-width="1.7"/><path d="M6 8h8M6 11h5" stroke="currentColor" stroke-width="1.7" stroke-linecap="round"/></svg><span>{{t:studio.build_html.mobile_bar.collections}}</span><b class="mbadge" id="mbTrayN">0</b></button><button type="button" id="mbAdd" aria-label="{{a:studio.build_html.toolbar.add_game_files}}"><svg viewBox="0 0 20 20" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round"><path d="M10 4v12M4 10h12"/></svg><span>{{t:studio.build_html.mobile_bar.add}}</span></button><button type="button" id="mbHome" aria-label="{{a:studio.build_html.toolbar.open_home}}"><svg viewBox="0 0 20 20" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linejoin="round"><rect x="2.5" y="4" width="15" height="10" rx="1.5"/><path d="M7 17h6M10 14v3"/></svg><span>HOME</span></button><button type="button" id="mbMenu" aria-label="{{a:studio.build_html.toolbar.studio_menu_label}}"><svg viewBox="0 0 20 20" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"><path d="M4 6h12M4 10h12M4 14h12"/></svg><span>Studio</span></button></nav>
<div id="details" role="dialog" aria-modal="true"><div class="dframe" id="detailsFrame"><span class="close" id="dClose" role="button" tabindex="0" aria-label="{{a:studio.build_html.details.close}}">✕</span><div class="box" id="detailsBox"></div></div></div>
__STUDIO_HTML__
<div class="toast" id="toast" role="status" aria-live="polite"></div>
<div id="hover"><img id="hoverImg" alt=""><div class="cap" id="hoverCap"></div></div>
<div id="tip" role="tooltip"></div>
<script>
__PAGE_MESSAGES_JS__
const DATA = __DATA__;
const SNESC = __SNES__; sysExpand(DATA, SNESC);   // the Super NES catalog beside the NES one: its rows join DATA.games (studio/systems.js)
let games = DATA.games; const byId = Object.fromEntries(games.map(g=>[g.game_id,g]));
// Default-catalog descriptions (reports/descriptions.json, built offline): the verified official description and the neutral game
// overview, texts only. Every default-catalog row gets both fields (null = not available). Details shows the Official description only
// when there is one (no "unavailable" panel); the Game overview follows. studio/customize.js layers the library overviews and, in the
// Windows app, the person's own texts on top (g.official_label: 'edited' | 'custom' | null).
if(DATA.descriptions){ for(const g of games){ if(g.system==='snes') continue; const d=DATA.descriptions[g.game_id]||{}; g.official_description=d.official||null; g.game_overview=d.overview||null; } }
const NO_OFFICIAL='No verified official description available.';
function descParas(t){ return String(t).split(/\n\s*\n/).map(p=>`<p>${esc(p.trim())}</p>`).join(''); }
function officialHeading(g){ return g.official_label==='custom'?CCSL10N.t('studio.build_html.details.official_heading_custom'):g.official_label==='edited'?CCSL10N.t('studio.build_html.details.official_heading_edited'):CCSL10N.t('studio.build_html.details.official_heading'); }
// the game's own title screen and gameplay screen (catalog art_title / art_snap: authentic identification material), when it has them;
// each opens in the screenshot viewer
function shotsHtml(g){ const ok=p=>/^art\/(snaps|titles)\/[0-9a-f]{16}\.png$/.test(p||'')?p:''; const L=[[ok(g.art_title),'title'],[ok(g.art_snap),'gameplay']].filter(x=>x[0]); if(!L.length) return ''; const T=CCSL10N.t;
 return `<div class="sec dshots"><h3>${esc(T('studio.build_html.details.screens_heading'))}</h3><div class="dshotrow">${L.map(([p,k])=>`<figure><button type="button" class="dshot" data-shot="${esc(T('studio.build_html.details.screen_viewer_caption',{kind:k,title:g.display_title}))}" aria-label="${T('studio.build_html.details.screen_show_larger',{kind:k,title:esc(g.display_title)})}"><img src="${esc(p)}" alt="${T('studio.build_html.details.screen_alt',{kind:k,title:esc(g.display_title)})}" loading="lazy" width="256" height="240"></button><figcaption>${esc(T('studio.build_html.details.screen_caption',{kind:k}))}</figcaption></figure>`).join('')}</div></div>`; }
function descSections(g){ const has=g.official_description!==undefined||g.game_overview!==undefined, ed=!!(window.ovEditable&&ovEditable(g)); if(!has&&!ed) return '';
 return `${g.official_description?`<div class="sec dtext" id="dOfficial"><h3>${esc(officialHeading(g))}</h3>${descParas(g.official_description)}</div>`:''}<div class="sec dtext" id="dOverview"><h3>${esc(CCSL10N.t('studio.build_html.details.overview_heading'))}</h3>${g.game_overview?descParas(g.game_overview):`<p class="miss">${esc(CCSL10N.t('studio.build_html.details.no_overview'))}</p>`}</div>`; }
const KEY='nes-classic-selection-v1', FKEY='nes-classic-favorites-v1', VKEY='nes-classic-view-v1', DKEY='nes-classic-decisions-v1';
// the open collection's own keys, read once: a key that cannot be read (storage blocked, or a value that is not what this page wrote) is
// noted in LS_BAD and nothing is written over it (collections.js marks the Studio unreadable instead of starting it as new)
const LS_BAD=[]; function lsJson(k, dflt, ok){ let v; try{ v=localStorage.getItem(k); }catch(e){ LS_BAD.push(k); return dflt; } if(v==null) return dflt; try{ const o=JSON.parse(v); if(ok(o)) return o; }catch(e){} LS_BAD.push(k); return dflt; }
let sel = new Set(lsJson(KEY, [], Array.isArray)), fav = new Set(lsJson(FKEY, [], Array.isArray));
let decisions = lsJson(DKEY, {}, o=>!!o&&typeof o==='object'&&!Array.isArray(o));   // game_id -> 'factory' | 'alternate' for different-revision / identity-only matches
const RK = DATA.rankings||{}, SRC = DATA.ranking_sources||[];
const EMPTY_CAST = `__EMPTY_CAST__`;
const FACTORY = DATA.factory_inventory||{codes:[]}; const FACTORY_CODES = FACTORY.codes||[]; const FACTORY_TITLES = Object.fromEntries(games.filter(g=>g.builtin_code).map(g=>[g.builtin_code, g.builtin_title]));
let view = (()=>{ try{ return localStorage.getItem(VKEY)||'grid'; }catch(e){ return 'grid'; } })(), sortK='display_title', sortDir=1;
let CV_MODE='collection';   // what the list shows: the open collection (always at start), or the Game Catalog while it is looked up (studio/collview.js)
const $=id=>document.getElementById(id);
const TOUCH=(()=>{ try{ return matchMedia('(hover: none) and (pointer: coarse)').matches; }catch(e){ return false; } })(); const esc=s=>String(s??'').replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
function persist(){ if(typeof CS_STATE!=='undefined'&&CS_STATE!=='ok') return;   /* unreadable stored collections: nothing is written over them */ localStorage.setItem(KEY, JSON.stringify([...sel])); localStorage.setItem(FKEY, JSON.stringify([...fav])); localStorage.setItem(VKEY, view); localStorage.setItem(DKEY, JSON.stringify(decisions)); }
// ---- installation semantics (selection = the collection; installation is derived, never assumed) ----
function installClass(g){ const b=g.builtin_status||'NOT BUILT-IN'; return b==='BUILT-IN: EXACT MATCH'?'builtin':b==='BUILT-IN: DIFFERENT REVISION'?'revision':b==='BUILT-IN: IDENTITY ONLY'?'review':'new'; }
function comparisonStatus(g){ return {builtin:'exact-match',revision:'different-revision',review:'identity-only',new:'not-built-in'}[installClass(g)]; }
function decisionOf(g){ const c=installClass(g); return (c==='revision'||c==='review')?(decisions[g.game_id]||'factory'):null; }
function installRequired(g){ const c=installClass(g); if(c==='new') return true; if(c==='builtin') return false; return decisionOf(g)==='alternate'; }
const INST_LABEL={get builtin(){ return [CCSL10N.t('studio.build_html.inst.builtin'),CCSL10N.t('studio.build_html.inst.builtin_full')]; },get revision(){ return [CCSL10N.t('studio.build_html.inst.revision'),CCSL10N.t('studio.build_html.inst.revision_full')]; },get review(){ return [CCSL10N.t('studio.build_html.inst.review'),CCSL10N.t('studio.build_html.inst.review_full')]; },get new(){ return ['New',CCSL10N.t('studio.build_html.inst.new_full')]; }};   // [short tag, full label], read when shown; instTag never shows the short label of a game that is not built in
function instTag(g, full){ const c=installClass(g); const t=INST_LABEL[c][full?1:0]; const tip=c==='builtin'?CCSL10N.t('studio.build_html.inst.tip_builtin',{title:g.builtin_title}):c==='revision'?CCSL10N.t('studio.build_html.inst.tip_revision',{version:g.builtin_factory_version||g.builtin_title}):c==='review'?CCSL10N.t('studio.build_html.inst.tip_review',{version:g.builtin_factory_version||g.builtin_title}):CCSL10N.t('studio.build_html.inst.tip_new'); return (c==='new'&&!full)?'':`<span class="tag inst i-${c}" title="${esc(tip)}">${esc(t)}</span>`; }
// ---- rankings (consensus across verified Top 100 lists; absent = unranked, never a fabricated position) ----
function rankOf(g){ return RK[g.game_id]||null; }
function rankCell(g){ const r=rankOf(g); if(!r||!r.consensus) return '<span class="rk"><span class="dash">—</span></span>'; return `<span class="rk ${r.consensus<=10?'top':''}">${CCSL10N.t('studio.build_html.list.rank_position',{rank:String(r.consensus)})}<small>${CCSL10N.t('studio.build_html.list.rank_lists',{count:r.count,total:SRC.length})}</small></span>`; }
function rankBadge(g){ const r=rankOf(g); if(!r||!r.consensus||r.consensus>100) return ''; return `<span class="rankbadge ${r.consensus<=10?'top':''}">${r.consensus<=10?'TOP 10':r.consensus<=25?'TOP 25':r.consensus<=50?'TOP 50':'TOP 100'} · #${r.consensus}</span>`; }
// ---- a game record's explanations: the catalog pipeline and the personal-game path write fixed English into a record (catalog.json,
// library.json, the app's personal entries). A known one is shown in the person's language by its key (studio.record.*, found by its
// English: CCSL10N.reason); a list of notes note by note; names, numbers and quotations inside stay as recorded, and any other value is
// shown exactly as recorded. Records keep their values: nothing is rewritten.
function recText(v){ return CCSL10N.reason(String(v==null?'':v)); }
function recNotes(v){ return String(v==null?'':v).split(';').map(x=>x.trim()).filter(Boolean).map(recText); }
function recNoteText(v){ const s=String(v==null?'':v), p=s.split(';').map(x=>x.trim()).filter(Boolean), r=p.map(recText); return r.some((x,i)=>x!==p[i])?r.join('; '):s; }   // as recorded when no note is known
function recHeader(v){ const s=String(v==null?'':v), m=/^CONFLICT: ([\s\S]*)$/.exec(s); return m?CCSL10N.t('studio.record.header_conflict',{details:recNoteText(m[1])}):recText(s); }
// ---- compatibility: one classification used by list icons, grid icons, tooltips, tray and details ----
function compatInfo(g){ if(g.system==='snes') return sysCompat(g);   /* Super NES: the chips the player cannot run, accessories (studio/systems.js) */ const notes=recNotes(g.compat_notes); const cap=x=>x.charAt(0).toUpperCase()+x.slice(1)+(/[.!?。！？]$/.test(x)?'':'.'); let level='none', title='';
 if(g.recommended_emulator==='unknown'||g.compat_confidence==='none'){ level='blocker'; title=CCSL10N.t('studio.build_html.compat.title_blocker'); }
 else if(g.recommended_emulator==='RetroArch'){ level='alt'; title=CCSL10N.t('studio.build_html.compat.title_retroarch'); }
 else if(g.compat_confidence==='low'){ level='uncertain'; title=CCSL10N.t('studio.build_html.compat.title_uncertain'); }
 else if(notes.length){ level='info'; title=CCSL10N.t('studio.build_html.compat.title_note'); }
 const lines=[]; if(level==='alt') lines.push(CCSL10N.t('studio.build_html.compat.retroarch_line',{core:g.core||'FCEUmm',mapper:g.mapper??'?'})); notes.forEach(n=>lines.push(cap(n)));
 return {level,title,lines,evidence:recText(g.compat_evidence||'')}; }   // where the information comes from (no confidence score: the no-dev-notes rule)
const CI_ICON={info:'<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8"><circle cx="8" cy="8" r="6.2"/><path d="M8 7.2v4M8 4.8v.2"/></svg>',alt:'<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8"><path d="M8 2.2l6 11H2z"/><path d="M8 6.5v3.2M8 12v.2"/></svg>',uncertain:'<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8"><circle cx="8" cy="8" r="6.2"/><path d="M6 6.3a2 2 0 1 1 3 1.7c-.7.4-1 .8-1 1.5M8 12v.2"/></svg>',blocker:'<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8"><circle cx="8" cy="8" r="6.2"/><path d="M5.5 5.5l5 5M10.5 5.5l-5 5"/></svg>'};
// ---- controller / accessory requirements (separate from emulator compatibility) ----
const INPUT_SUPPORT_TEXT={get supported(){ return CCSL10N.t('studio.build_html.input.support_supported'); },get partial(){ return CCSL10N.t('studio.build_html.input.support_partial'); },get unverified(){ return CCSL10N.t('studio.build_html.input.support_unverified'); },get unsupported(){ return CCSL10N.t('studio.build_html.input.support_unsupported'); },get unknown(){ return CCSL10N.t('studio.build_html.input.support_unknown'); }};
function inputInfo(g){ const L=g.input_level||'unknown'; if(L==='none') return {level:'none'}; const T=CCSL10N.t, acc={named:g.input_special_accessory?'yes':'no',accessory:g.input_special_accessory}; const req=g.input_accessory_requirement; const sup=g.input_nes_classic_support||'unknown';
 const title=L==='required'?T('studio.build_html.input.title_required',acc):L==='partial'?T('studio.build_html.input.title_partial',acc):L==='optional'?T('studio.build_html.input.title_optional',acc):L==='unknown'?T('studio.build_html.input.title_unknown'):T('studio.build_html.input.title_note');
 const lines=[]; if(L==='required') lines.push(T('studio.build_html.input.line_required',acc)); if(L==='partial') lines.push(g.input_notes||T('studio.build_html.input.line_partial',acc)); if(L==='optional') lines.push(T('studio.build_html.input.line_optional',acc)); if(L==='unknown') lines.push(g.input_notes||T('studio.build_html.input.line_no_record'));
 if((g.input_modes||[]).includes('light-gun')) lines.push(T('studio.build_html.input.line_zapper'));
 lines.push(INPUT_SUPPORT_TEXT[sup]||''); const ev=[...new Set((g.input_evidence||[]).map(e=>e.source+(e.device?': '+e.device:'')))].join('; ');
 return {level:L,title,lines:lines.filter(Boolean),evidence:T('studio.build_html.input.evidence',{form:ev?'with_evidence':'support_only',support:sup,evidence:ev})}; }
const INPUT_ICON={required:'<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6"><path d="M2 6.5a2.5 2.5 0 0 1 2.5-2.5h7A2.5 2.5 0 0 1 14 6.5v3a2.5 2.5 0 0 1-2.5 2.5h-7A2.5 2.5 0 0 1 2 9.5z"/><path d="M5 7v3M3.5 8.5h3M10.5 7.5h.01M12 9h.01"/></svg>',partial:'<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6"><path d="M2 6.5a2.5 2.5 0 0 1 2.5-2.5h7A2.5 2.5 0 0 1 14 6.5v3a2.5 2.5 0 0 1-2.5 2.5h-7A2.5 2.5 0 0 1 2 9.5z"/><path d="M5 7v3M3.5 8.5h3M10.5 7.5h.01M12 9h.01"/></svg>',optional:'<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6"><path d="M2 6.5a2.5 2.5 0 0 1 2.5-2.5h7A2.5 2.5 0 0 1 14 6.5v3a2.5 2.5 0 0 1-2.5 2.5h-7A2.5 2.5 0 0 1 2 9.5z"/><path d="M5 7v3M3.5 8.5h3M10.5 7.5h.01M12 9h.01"/></svg>',unknown:'<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6"><path d="M2 6.5a2.5 2.5 0 0 1 2.5-2.5h7A2.5 2.5 0 0 1 14 6.5v3a2.5 2.5 0 0 1-2.5 2.5h-7A2.5 2.5 0 0 1 2 9.5z"/><path d="M8 6.2v2.2M8 10.2v.1"/></svg>'};
function inBtn(g){ const c=inputInfo(g); if(c.level==='none') return ''; const cls=c.level==='required'||c.level==='partial'?'ci-input':c.level==='optional'?'ci-input-opt':'ci-input-unk'; return `<button type="button" class="ci ${cls}" data-in="${esc(g.game_id)}" aria-label="${CCSL10N.t('studio.build_html.input.button_label',{title:esc(c.title)})}">${INPUT_ICON[c.level]}</button>`; }
function factoryVisible(g){ const c=installClass(g); return !!g.builtin_code && (c==='builtin' || ((c==='revision'||c==='review') && decisionOf(g)==='factory')); }
function needsHardware(g){ const sc=g.input_standard_controller_playable; return g.input_level==='required' || (sc!=='true'&&sc!=='partial'&&g.input_level!=='none'); }
// a game's name where games are listed for a decision: its title; for a game the person added from a file whose title is still that file's
// name (Add Game Files names a game after its file until the person names it), the file too, so a short or odd file name reads as a name
function gameLabel(g){ const inc=!!(g&&(g.inc||(g.personal&&g.personal.origin==='included')));   // an Included Game (listed, or in a collection) has its own title
 const t=String((g&&g.display_title)||''); const f=g&&g.source==='personal'&&!inc?String(g.archive||''):''; if(!f) return t;
 const stem=f.replace(/\.[^.]*$/,'').replace(/\s*\(.*?\)|\s*\[.*?\]/g,'').trim(); return !t||t===f||t.toLowerCase()===stem.toLowerCase()?CCSL10N.t('studio.build_html.games.label_from_file',{title:t||stem,file:f}):t; }
// the warnings before a collection is installed or saved to a file, in plain words: an empty list, games that need a special controller,
// games whose controller needs are not known. Shown in Classic Cart Studio's own dialog (never the browser's), with Cancel and Continue
function exportWarnings(){ const chosen=window.selectedGames?selectedGames():games.filter(g=>sel.has(g.game_id)); const hw=chosen.filter(needsHardware);
 return {empty:!chosen.length, req:hw.filter(g=>g.input_level==='required'), unk:hw.filter(g=>g.input_level!=='required')}; }   /* "needs" only when it is known; otherwise it is not known */
function exportWarningsHtml(w){ const li=a=>`<ul>${a.map(x=>`<li>${x}</li>`).join('')}</ul>`; const out=[]; const T=CCSL10N.t;
 if(w.empty) out.push(`<div class="msg warn">${T('studio.build_html.export_warn.empty')}</div>`);
 if(w.req.length) out.push(`<div class="msg warn">${T('studio.build_html.export_warn.special',{count:String(w.req.length),games:li(w.req.map(g=>T('studio.build_html.export_warn.special_item',{named:g.input_special_accessory?'yes':'no',game:`<span data-no-terms>${esc(gameLabel(g))}</span>`,accessory:esc(g.input_special_accessory)})))})}</div>`);
 if(w.unk.length) out.push(`<div class="msg warn">${T('studio.build_html.export_warn.unknown',{count:String(w.unk.length),games:li(w.unk.map(g=>`<span data-no-terms>${esc(gameLabel(g))}</span>`))})}</div>`);
 return out.join(''); }
function exportWarningsAny(w){ return w.empty||w.req.length>0||w.unk.length>0; }
// a question with a title and formatted text in Classic Cart Studio's own dialog (never the browser's): resolves true for the go-ahead
// button, false for Cancel, the close button, Escape or anything else that closes the dialog. Its own name: the page is one script, and
// ccsAsk (files.js) is the one-text question
function ccsAskHtml(title, html, okLabel, cancelLabel){
 return new Promise(res=>{ let done=false; const m=$('collm'); let obs=null; const fin=v=>{ if(done) return; done=true; if(obs) obs.disconnect(); if(m.classList.contains('open')) closeColl(); res(v); };
  openColl(title,'', html+`<div class="acts"><span class="sp"></span><button class="btn secondary" id="askNo">${esc(cancelLabel||CCSL10N.t('studio.build_html.ask.cancel'))}</button><button class="btn hk" id="askYes">${esc(okLabel||CCSL10N.t('studio.build_html.ask.continue'))}</button></div>`);
  $('askNo').onclick=()=>fin(false); $('askYes').onclick=()=>fin(true);
  obs=new MutationObserver(()=>{ if(!m.classList.contains('open')) fin(false); }); obs.observe(m,{attributes:true,attributeFilter:['class']}); }); }
function confirmExportWarnings(){ const w=exportWarnings(); return exportWarningsAny(w)?ccsAskHtml(CCSL10N.t('studio.build_html.export_warn.title'), exportWarningsHtml(w)):Promise.resolve(true); }
function visibilityText(g){ const c=installClass(g); if(c==='new') return sel.has(g.game_id)?'Selected: will be installed and visible in the intended TV collection.':'Not selected: not installed.'; return sel.has(g.game_id)?'Selected: visible in the intended TV collection; uses the existing factory installation.':'Not selected: hidden from the intended TV collection; original factory game preserved (console-side enforcement pending).'; }
function ciBtn(g){ const c=compatInfo(g); if(c.level==='none') return ''; return `<button type="button" class="ci ci-${c.level}" data-ci="${esc(g.game_id)}" aria-label="${CCSL10N.t('studio.build_html.compat.button_label',{title:esc(c.title)})}">${CI_ICON[c.level]}</button>`; }
function toast(m){ const t=$('toast'); t.textContent=m; t.classList.add('show'); clearTimeout(t._h); t._h=setTimeout(()=>t.classList.remove('show'),3500); }
function fill(id, vals){ const s=$(id); vals.forEach(v=>{const o=document.createElement('option');o.value=v;o.textContent=v;s.appendChild(o);}); }
fill('fYear',[...new Set(DATA.games.map(g=>g.year).filter(Boolean))].sort());
fill('fPub',[...new Set(DATA.games.map(g=>g.publisher).filter(Boolean))].sort());
fill('fGenre',[...new Set(DATA.games.flatMap(g=>(g.genre||'').split(',').map(x=>x.trim()).filter(Boolean)))].sort());
const letters=[...new Set(games.map(g=>{const c=(g.display_title||'')[0].toUpperCase();return /[A-Z]/.test(c)?c:'#'}))].sort();
$('letters').innerHTML='<span class="lbl">'+esc(CCSL10N.t('studio.build_html.jump.label'))+'</span>'+letters.map(l=>`<a data-l="${l}" href="#" role="button" title="${CCSL10N.t('studio.build_html.jump.letter_title',{letter:l})}">${l}</a>`).join('');
function stickyH(){ const h=$('stickyHead'); return getComputedStyle(h).position==='sticky'?h.offsetHeight:$('toolbar').offsetHeight; }
function jumpTo(letter){ if(sortK!=='display_title'){ sortK='display_title'; sortDir=1; render(); toast(CCSL10N.t('studio.build_html.jump.sorted_by_title')); } if(typeof foldForJump==='function') foldForJump(); const idx=VL.items.findIndex(g=>letterOf(g)===letter); if(idx<0){ toast(CCSL10N.t('studio.build_html.jump.no_titles',{letter})); return false; } const r=Math.floor(idx/VL.cols); const head=view==='list'?(document.querySelector('#t thead')||{offsetHeight:0}).offsetHeight:0; const tgt=VL.items[idx]; const want=stickyH()+head+(view==='list'?2:10); for(let k=0;k<5;k++){ const el=document.querySelector(`#${view==='list'?'tb':'gridView'} [data-g="${CSS.escape(tgt.game_id)}"]`); if(el){ const d=el.getBoundingClientRect().top-want; if(Math.abs(d)<2) break; scrollBy({top:d,behavior:'instant'}); } else { const y=vlBase().getBoundingClientRect().top+scrollY+vlOffset(r)-want; scrollTo({top:Math.max(0,y),behavior:'instant'}); } vlPaint(false); } return true; }
$('letters').onclick=e=>{ const a=e.target.closest('a[data-l]'); if(a){ e.preventDefault(); jumpTo(a.dataset.l); } };
const mibToMb=x=>Number(x)*1048576/1e6; const fmtMb=x=>mibToMb(x).toLocaleString('en-US',{maximumFractionDigits:1})+' MB';
// ---- NES Classic storage: source-aware. 'reference-estimate' = a documented stock-console model (never a visitor's measurement);
//      'measured' = a device-specific read-only measurement with its time (not produced by this version); 'unknown' = no usable figure. ----
let st=DATA.storage||{}; let capMiB=0;
function storageModel(){ const m=st.model||(st.conservative_usable_mib?'reference-estimate':'unknown'); return m; }
function storageNote(){ const m=storageModel(); return m==='measured'?CCSL10N.t('studio.build_html.storage.note_measured',{capacity:fmtMb(st.conservative_usable_mib),time:st.measured_at||''}):m==='unknown'?CCSL10N.t('studio.build_html.storage.note_unknown'):CCSL10N.t('studio.build_html.storage.note_reference',{capacity:fmtMb(st.conservative_usable_mib)}); }
function storageTrayLine(bytes,mib,over){ const m=storageModel(); if(m==='unknown') return `<div class="small" style="margin-top:4px">${CCSL10N.t('studio.build_html.storage.tray_unknown',{size:fmt(bytes||0),note:esc(storageNote())})}</div>`;
 const word=m==='measured'?'measured':'estimated'; return `<div style="display:flex;align-items:center;gap:10px;margin-top:4px"><span class="meter" style="flex:none;width:140px;height:8px;border-radius:999px;background:rgba(255,255,255,.08);overflow:hidden;border:1px solid var(--line2);display:inline-block"><i style="display:block;height:100%;width:${(capMiB?Math.min(100,mib/capMiB*100):0).toFixed(1)}%;background:${over?'var(--red)':'linear-gradient(90deg,var(--pipe),var(--gold))'}"></i></span><span>${CCSL10N.t('studio.build_html.storage.tray_space',{state:word+(over?'_over':''),size:fmt(bytes||0),capacity:fmtMb(capMiB)}).replace('<b1>','<b style="color:var(--bad)">').replace('</b1>','</b>')}</span></div><div class="small">${esc(storageNote())}</div>`; }
function renderStorage(){ st=DATA.storage||{}; const m=storageModel(); capMiB=(m==='unknown')?0:(st.conservative_usable_mib||0); const el=$('storage'); if(!el) return; const use='<span id="storageUse"></span>';
 if(m==='measured'){ el.innerHTML=`<span class="meter" id="meter"><i></i></span><span>${CCSL10N.t('studio.build_html.storage.bar_measured',{capacity:fmtMb(st.conservative_usable_mib),time:esc(st.measured_at||''),usage:use}).replace('<span1>','<span class="mut">').replace('</span1>','</span>')}</span>`; }
 else if(m==='unknown'){ el.innerHTML=`<span>${CCSL10N.t('studio.build_html.storage.bar_unknown',{usage:use})}</span>`; }
 else { el.innerHTML=`<span class="meter" id="meter"><i></i></span><span>${CCSL10N.t('studio.build_html.storage.bar_estimated',{capacity:fmtMb(st.conservative_usable_mib),usage:use})}</span>`; }
 el.title=m==='measured'?CCSL10N.t('studio.build_html.storage.bar_tip_measured'):m==='unknown'?CCSL10N.t('studio.build_html.storage.bar_tip_unknown'):CCSL10N.t('studio.build_html.storage.bar_tip_reference',{input:TOUCH?'tap':'click'}); }
function storageDetails(){ const m=storageModel(); const o=st.overhead_estimates_mib||{}; const T=CCSL10N.t; const rows=m==='unknown'?'':`<table class="pv"><tr><th>${esc(T('studio.build_html.storage.details_col_figure'))}</th><th>${esc(T('studio.build_html.storage.details_col_value'))}</th></tr><tr><td>${esc(T('studio.build_html.storage.details_partition'))}</td><td>${fmtMb(st.measured_partition_mib)}</td></tr><tr><td>${esc(T('studio.build_html.storage.details_free_before'))}</td><td>${fmtMb(st.measured_free_mib_before_mod)}</td></tr><tr><td>${esc(T('studio.build_html.storage.details_root_reserved'))}</td><td>${fmtMb(st.root_reserved_mib)}</td></tr><tr><td>${esc(T('studio.build_html.storage.details_hakchi'))}</td><td>${fmtMb(o.hakchi_install||0)}</td></tr><tr><td>${esc(T('studio.build_html.storage.details_retroarch'))}</td><td>${fmtMb(o.retroarch_plus_cores||0)}</td></tr><tr><td>${esc(T('studio.build_html.storage.details_saves'))}</td><td>${fmtMb(o.saves_and_states_reserve||0)}</td></tr><tr><td>${esc(T('studio.build_html.storage.details_slack'))}</td><td>${T('studio.build_html.storage.details_slack_value',{percent:o.filesystem_slack_pct||0})}</td></tr><tr><td><b>${esc(T('studio.build_html.storage.details_estimated'))}</b></td><td><b>${fmtMb(st.conservative_usable_mib)}</b></td></tr></table>`;
 const src=m==='measured'?`<p>${T('studio.build_html.storage.details_measured',{time:esc(st.measured_at||''),source:esc(st.measured_source||'')})}</p>`:m==='unknown'?`<p>${esc(T('studio.build_html.storage.details_unknown'))}</p>`:`<p>${T('studio.build_html.storage.details_reference')}</p>`;
 openColl(T('studio.build_html.storage.details_title'),T('studio.build_html.storage.details_subtitle'), `<div class="msgbox">${src}</div>${rows}<p class="small" style="margin-top:8px">${esc(T('studio.build_html.storage.details_units'))}</p>`); }
renderStorage(); $('storage').onclick=storageDetails;
function verClass(g){ return g.selection_status==='review'?'review':(g.nointro_match?'verified':'cartdb'); }
function playersClass(g){ const p=g.players||''; if(!p) return '?'; if(p==='1') return '1'; if(p==='2') return g.simultaneous==='simultaneous'?'2sim':g.simultaneous==='alternating'?'2alt':'2'; return '3+'; }

// ---- intelligent search: not a literal substring test ----
// Case, punctuation and accents are ignored; words match in any order by prefix; roman numerals and digits are interchangeable
// (Zelda 2 = Zelda II); common abbreviations expand both ways (dr/doctor, mr/mister, bros/brothers, vs/versus, jr/junior, st/saint, &/and);
// a run-together query matches the words joined (megaman) or the initials (smb3); one typo is tolerated in words of five letters or more, but only when nothing matches as typed;
// the title, No-Intro name, built-in title, publisher, year and genre are all searched. With the default title order, results are ranked:
__SEARCH_JS__
const HOME_STARTUP_IMAGES=__HOME_STARTUP_IMAGES__;   // the five supplied startup pictures' names and previews (tools/publish/assets/startup/startup-images.json; home-model.js HOME_STARTUP)
__HOME_JS__
const HOME_CSS_TEXT=__HOME_CSS__;
const STORAGE_MODEL=__STORAGE_MODEL__;
const HOME_ART=__HOME_ART__;
const HOME_SCENES=__HOME_SCENES__;   // the five shared scenes and their genre rule (site-data/art/scenes/index.json, also read by native_home/scenes.py)
const INCL_COVERS=__INCL_COVERS__;   // the Included Games' covers, genres and controller needs by exact content identity: {sha: {src, kind, genre, input}} (site-data/included/index.json; studio.js perRow)
const HOME_HD=__HOME_HD__;
// the rows listed: the open collection's games (every one of them, kept entries included), or the Game Catalog's titles while it is looked up
function listRows(){ if(CV_MODE==='catalog') return games; const out=[]; sel.forEach(id=>{ const g=byId[id]||(window.keptRow&&keptRow(id)); if(g) out.push(g); }); return out; }
function visible(){ const all=listRows();
 const q=searchQuery($('q').value); const fz=q?searchFuzzy(q, all):false; const y=$('fYear').value,p=$('fPub').value,l=$('fLic').value,ge=$('fGenre').value,pl=$('fPlayers').value,e=$('fEmu').value,v=$('fVer').value,bi=$('fBuilt').value,s=$('fSel').value,rkf=$('fRank').value,inf=$('fInput').value;
 return all.filter(g=>{
  if(q){ const sc=searchScore(g,q,fz); if(!sc) return false; g._ss=sc; }
  if(y && g.year!==y) return false; if(p && g.publisher!==p) return false; if(l && g.licensed!==l) return false;
  if(ge && !(g.genre||'').split(',').map(x=>x.trim()).includes(ge)) return false;
  if(pl){ const pc=playersClass(g); if(pl==='2'){ if(!(pc==='2'||pc==='2sim'||pc==='2alt')) return false; } else if(pc!==pl) return false; }
  if(e && g.recommended_emulator!==e) return false;
  if(v){ if(v==='verified'&&!g.nointro_match) return false; if(v==='cartdb'&&(g.nointro_match||g.system==='snes')) return false; if(v==='xval'&&g.header_validation_short!=='cross-validated') return false; if(v==='single'&&g.header_validation_short!=='single-source') return false; if(v==='review'&&g.selection_status!=='review') return false; }
  const bs=g.builtin_status||'NOT BUILT-IN';
  if(bi==='hideexact'&&bs==='BUILT-IN: EXACT MATCH') return false; if(bi==='exact'&&bs!=='BUILT-IN: EXACT MATCH') return false; if(bi==='other'&&!(bs.startsWith('BUILT-IN')&&bs!=='BUILT-IN: EXACT MATCH')) return false; if(bi==='not'&&bs!=='NOT BUILT-IN') return false;
  if(s==='1'&&!sel.has(g.game_id)) return false; if(s==='0'&&sel.has(g.game_id)) return false; if(s==='fav'&&!fav.has(g.game_id)) return false;
  if(inf){ const L=g.input_level||'unknown', sc=g.input_standard_controller_playable; if(inf==='standard'&&!(sc==='true'||sc==='partial')) return false; if(inf==='required'&&g.input_accessory_requirement!=='required') return false; if(inf==='optional'&&!(g.input_accessory_requirement==='optional'||g.input_accessory_requirement==='mode-specific')) return false; if(inf==='lightgun'&&!(g.input_modes||[]).includes('light-gun')) return false; if(inf==='unknown'&&L!=='unknown') return false; }
  if(rkf){ const r=rankOf(g); const cons=r&&r.consensus||0, cnt=r&&r.count||0; if(rkf==='top10'&&!(cons&&cons<=10)) return false; if(rkf==='top25'&&!(cons&&cons<=25)) return false; if(rkf==='top50'&&!(cons&&cons<=50)) return false; if(rkf==='top100'&&!(cons&&cons<=100)) return false; if(rkf==='any'&&cnt<1) return false; if(rkf==='two'&&cnt<2) return false; if(rkf==='unranked'&&cnt>0) return false; }
  return true; }); }
// user-facing sizes are decimal (1 KB = 1,000 B; 1 MB = 1,000,000 B; 1 GB = 1e9 B) computed from exact byte counts; internal byte and *_mib fields are untouched
// the one size formatter of the page (website and Windows app; ccs_package.fmt_size is the same rule): bytes below 1,000, then KB/MB/GB/TB
// with 1 or 2 decimals; a value that would round to 1,000 of a unit is shown in the next one (999,999 B = 1 MB); never "0" for a non-zero size
const FMT_U=[['KB',1e3,1],['MB',1e6,2],['GB',1e9,2],['TB',1e12,2]];
function fmt(n){ n=Math.max(0,Number(n)||0); if(n<1000) return Math.round(n).toLocaleString('en-US')+' B'; let i=0; while(i<FMT_U.length-1&&n>=FMT_U[i+1][1]) i++;
 if(i<FMT_U.length-1&&Number((n/FMT_U[i][1]).toFixed(FMT_U[i][2]))>=1000) i++; const [u,d,p]=FMT_U[i]; return (n/d).toLocaleString('en-US',{minimumFractionDigits:0,maximumFractionDigits:p})+' '+u; }
function emuTag(g){ return g.system==='snes'?'<span class="tag b">Beetle Supafaust</span>':g.recommended_emulator==='kachikachi'?`<span class="tag k">kachikachi</span>`:g.recommended_emulator==='RetroArch'?`<span class="tag r">RetroArch ${esc(g.core||'')}</span>`:'<span class="tag u">'+esc(CCSL10N.t('studio.build_html.list.emulator_unknown'))+'</span>'; }
function idTag(g){ const T=CCSL10N.t; return g.nointro_match?`<span class="tag k" title="${esc(T('studio.build_html.list.identity_verified_tip'))}">${esc(T('studio.build_html.list.identity_verified'))}</span>`:`<span class="tag r" title="${esc(T('studio.build_html.list.identity_cartdb_tip'))}">${esc(T('studio.build_html.list.identity_cartdb'))}</span>`; }
function hdrTag(g){ if(g.system==='snes') return ''; const h=g.header_validation_short, T=CCSL10N.t; return h==='cross-validated'?`<span class="tag k" title="${esc(T('studio.build_html.list.header_two_sources_tip'))}">${esc(T('studio.build_html.list.header_two_sources'))}</span>`:h==='single-source'?`<span class="tag r" title="${esc(T('studio.build_html.list.header_one_source_tip'))}">${esc(T('studio.build_html.list.header_one_source'))}</span>`:h==='conflict'?`<span class="tag u">${esc(T('studio.build_html.list.header_conflict'))}</span>`:`<span class="tag u">${esc(T('studio.build_html.list.header_none'))}</span>`; }
function builtTag(g){ const b=g.builtin_status||'NOT BUILT-IN'; if(b==='NOT BUILT-IN') return ''; return `<span class="tag b" title="${esc(g.builtin_code||'')} ${esc(g.builtin_title||'')}">${esc(b)}</span>`; }
function artSrc(g){ return g.art||g.art_generated||(window.mockCoverUrl?mockCoverUrl(g):''); }   // the person's image or authentic art first (g.art is the effective value); otherwise the generated cover (its GENERATED COVER mark is in the image; studio/mock-cover.js draws it for rows without a pre-made one)
function artEl(g, cls){ const src=artSrc(g); if(src) return `<img class="${cls}${g.art?'':' gen'}${g.art&&g.system==='snes'?' wide':''}" loading="lazy" src="${esc(src)}" alt="" data-id="${esc(g.game_id)}"${g.art?'':` title="${esc(CCSL10N.t('studio.build_html.list.generated_cover_tip'))}"`}>`; return `<div class="ph ${cls}" data-id="${esc(g.game_id)}"><span>${g.system==='snes'?'SNES':'NES'}</span></div>`; }
function warnings(g){ const w=[], T=CCSL10N.t; const c=installClass(g); if(c==='builtin') w.push(T('studio.build_html.game_warn.builtin')); if(c==='revision') w.push(decisionOf(g)==='alternate'?T('studio.build_html.game_warn.revision_replaces'):T('studio.build_html.game_warn.revision_kept')); if(c==='review') w.push(decisionOf(g)==='alternate'?T('studio.build_html.game_warn.release_replaces'):T('studio.build_html.game_warn.release_review')); const ii=inputInfo(g); if(ii.level==='required') w.push(T('studio.build_html.game_warn.needs_accessory',{accessory:g.input_special_accessory})); else if(ii.level==='unknown') w.push(T('studio.build_html.game_warn.controller_unknown')); const ci=compatInfo(g); if(ci.level==='alt') w.push(T('studio.build_html.game_warn.needs_retroarch')); if(ci.level==='uncertain') w.push(T('studio.build_html.game_warn.compat_uncertain')); if(ci.level==='blocker') w.push(g.system==='snes'?ci.title:T('studio.build_html.game_warn.emulator_unknown')); if(g.ambiguity) w.push(T('studio.build_html.game_warn.review',{reason:g.ambiguity})); return w; }
function notesCell(g){ const w=warnings(g); const alt=g.group_size>1?`alternates: ${esc(g.alternates)}`:''; return [w.map(esc).join(' · '), alt].filter(Boolean).join(' · '); }
function starBtn(g){ const on=fav.has(g.game_id); return `<button type="button" class="star ${on?'on':''}" data-fav="${esc(g.game_id)}" title="${esc(CCSL10N.t('studio.build_html.fav.star_title',{state:on?'on':'off'}))}" aria-label="${esc(favLabelOf(g.game_id,on))}" aria-pressed="${on}">★</button>`; }
// ---- library favorites (the Game Library's stars; HOME keeps its own per-collection favorites): one path for every star ----
function favLabelOf(id, on){ const g=gameOf(id); return CCSL10N.t('studio.build_html.fav.star_label',{state:on?'on':'off',title:g?(g.display_title||g.title||id):id}); }
// every control showing this game's star (cards, list rows, the open Game Details, a menu) takes the stored state, in place
function favSync(id){ const on=fav.has(id); document.querySelectorAll('[data-fav]').forEach(b=>{ if(b.dataset.fav!==id) return; b.classList.toggle('on', on); b.setAttribute('aria-pressed', String(on)); b.title=CCSL10N.t('studio.build_html.fav.star_title',{state:on?'on':'off'}); b.setAttribute('aria-label', favLabelOf(id, on)); }); }
function favRead(){ try{ const v=JSON.parse(localStorage.getItem(FKEY)||'[]'); return Array.isArray(v)?v.filter(x=>typeof x==='string'):null; }catch(e){ return null; } }
// add or remove one favorite: the stored list is read again (another tab may have changed it), this one change is applied and written;
// a write that fails changes nothing and says so (never a favorite that only looks saved)
function favSet(id, on){
 if(typeof CS_STATE!=='undefined'&&CS_STATE!=='ok'){ favSync(id); toast(CCSL10N.t('studio.build_html.fav.unreadable')); return false; }
 const stored=favRead(), next=new Set(stored===null?[...fav]:stored); on?next.add(id):next.delete(id);
 try{ localStorage.setItem(FKEY, JSON.stringify([...next])); }
 catch(e){ favSync(id); toast(CCSL10N.t('studio.build_html.fav.save_failed',{why:e&&e.name==='QuotaExceededError'?'full':'not_writable'})); return false; }
 fav.clear(); next.forEach(x=>fav.add(x)); favSync(id); if(typeof desktopStateDirty==='function') desktopStateDirty(); render(); if(window.favLabelRefresh) favLabelRefresh(); return true; }
function favToggle(id){ return favSet(id, !fav.has(id)); }
// another tab of this site changed the favorites: take them, and update every star that differs
addEventListener('storage', e=>{ if(e.key!==FKEY) return; const v=favRead(); if(!v) return; const old=new Set(fav); fav.clear(); v.forEach(x=>fav.add(x)); new Set([...old, ...fav]).forEach(id=>{ if(old.has(id)!==fav.has(id)) favSync(id); }); render(); if(window.favLabelRefresh) favLabelRefresh(); });
function detBtn(g){ return `<button type="button" class="det" data-det="${esc(g.game_id)}" title="Details" aria-label="Details: ${esc(g.display_title)}">details</button>`; }
function rankKey(g,k){ const r=rankOf(g); if(!r) return null; if(k==='rank:consensus') return r.consensus||null; return (r.sources||{})[k.slice(5)]||null; }
// ---- windowed list: only the rows (list) or card rows (grid) near the viewport exist in the page, whatever the library size.
//      Heights are measured from what is painted; the rest is estimated with a running average and corrected as rows come into view.
//      The spacer rows carry a single cell on purpose: a colspan would add phantom columns to the fixed-layout tables (641-1000 px).
var VL={items:[],cols:1,gap:0,avg:85,h:new Map(),start:-1,end:-1,raf:0,pad:700,all:false};
function letterOf(g){ const u=((g.display_title||'')[0]||'').toUpperCase(); return /[A-Z]/.test(u)?u:'#'; }
function vlAnchor(i){ const g=VL.items[i], p=VL.items[i-1]; const l=letterOf(g); return (!p||letterOf(p)!==l)?` data-l="${l}"`:''; }
function rowHtml(g,i){ return `<tr class="pick ${i%2?'alt ':''}${CV_MODE==='catalog'&&sel.has(g.game_id)?'sel ':''}${g.selection_status==='review'?'review':''}" data-g="${esc(g.game_id)}"${vlAnchor(i)}><td class="cvcell">${window.cvCardActs?cvCardActs(g):''}</td><td>${artEl(g,'thumb')}</td><td><button type="button" class="ttl topen" data-open="${esc(g.game_id)}">${esc(g.display_title)}</button>${window.rdyBadge?rdyBadge(g):''}${CV_MODE==='catalog'&&window.verChip?verChip(g):''}${window.srcBadge?srcBadge(g):''}${window.sysBadge?sysBadge(g):''}${installClass(g)!=='new'?`<span class="tbuilt">${instTag(g)}</span>`:''}<div class="small">${esc(g.nointro_name)}</div></td><td>${rankCell(g)}</td><td>${esc(g.year||'')}</td><td>${esc(g.publisher||'')}</td><td class="small">${esc(g.genre||CCSL10N.t('studio.build_html.list.genre_unknown'))}</td><td class="small">${esc(g.players||'?')}${g.simultaneous?' '+esc(g.simultaneous):''}</td><td>${instTag(g)}${g.ambiguity?'<br><span class="tag u" title="'+esc(g.ambiguity)+'">'+esc(CCSL10N.t('studio.build_html.list.review_tag'))+'</span>':''}</td><td class="mono">${esc(g.mapper??'')}</td><td>${idTag(g)}<br>${hdrTag(g)}</td><td style="white-space:nowrap"><span class="tcol">${emuTag(g)}</span>${ciBtn(g)}${inBtn(g)}</td><td class="mono" style="white-space:nowrap">${fmt(g.payload_size+(g.system==='snes'?0:16))}</td><td>${starBtn(g)}</td></tr>`; }
function cardHtml(g,i){ const v=CV_MODE==='catalog'&&window.verChip&&TITLES[g.title_id]&&TITLES[g.title_id].versions.length>1; const rb=window.rdyBadge?rdyBadge(g):''; return `<div class="card ${rb?'rdyprob ':''}" data-g="${esc(g.game_id)}"${vlAnchor(i)}><div class="cover"><span class="cstar">${starBtn(g)}</span>${artEl(g,'')}${rb?`<span class="crdy">${rb}</span>`:''}</div><div class="body"><div class="t"><button type="button" class="topen" data-open="${esc(g.game_id)}">${esc(g.display_title)}</button></div><div class="m">${window.sysBadge?sysBadge(g):''}${[g.year,g.publisher,g.genre&&g.genre.split(',')[0]].filter(Boolean).map(esc).join(' · ')}</div>${v?`<div class="cv">${verChip(g)}</div>`:''}<div class="cacts">${window.cvCardActs?cvCardActs(g):''}</div></div></div>`; }
function vlReset(items){ VL.items=items; VL.start=VL.end=-1; }
function vlRows(){ return VL.cols>1?Math.ceil(VL.items.length/VL.cols):VL.items.length; }
function vlRowKey(r){ const g=VL.items[r*VL.cols]; return g?g.game_id:''; }
function vlRowH(r){ return VL.h.get(vlRowKey(r))||VL.avg; }
function vlOffset(r){ let y=0; for(let i=0;i<r;i++) y+=vlRowH(i); return y; }
function vlIndexAt(y){ let acc=0; const n=vlRows(); for(let i=0;i<n;i++){ const h=vlRowH(i); if(acc+h>y) return i; acc+=h; } return n; }
function vlBase(){ return view==='list'?$('tb'):$('gridView'); }
function vlWindow(){ const n=vlRows(); if(!n) return [0,0]; if(VL.all) return [0,n]; const top=vlBase().getBoundingClientRect().top+scrollY; const y0=scrollY+stickyH()-top-VL.pad, y1=scrollY+innerHeight-top+VL.pad; let s=vlIndexAt(Math.max(0,y0)), e=vlIndexAt(Math.max(0,y1))+1; s=Math.max(0,Math.min(s,n)); e=Math.max(s,Math.min(e,n)); return [s,e]; }
function vlPaint(force){ const [s,e]=vlWindow(); if(!force&&s===VL.start&&e===VL.end) return; VL.start=s; VL.end=e; const n=vlRows(); const before=Math.round(vlOffset(s)); let after=0; for(let i=e;i<n;i++) after+=vlRowH(i); after=Math.round(after);
  // a game whose markup is unchanged keeps its element (and so its decoded cover image): scrolling and repainting never recreate the covers
  // that stay on screen, which made them flash on iPhone Safari; only rows entering the window, or whose markup changed, are built
  const list=view==='list', box=list?$('tb'):$('gridView'), old=new Map(); box.querySelectorAll(':scope>[data-g]').forEach(el=>old.set(el.dataset.g, el));
  const tpl=document.createElement(list?'tbody':'div'), make=html=>{ tpl.innerHTML=html; return tpl.firstElementChild; };
  const sp=h=>h>0?make(list?`<tr class="vsp" aria-hidden="true"><td style="height:${h}px"></td></tr>`:`<div class="vsp" aria-hidden="true" style="height:${h}px"></div>`):null;
  const nodes=[], add=n=>{ if(n) nodes.push(n); }; add(sp(before));
  const from=list?s:s*VL.cols, to=list?e:Math.min(e*VL.cols,VL.items.length);
  for(let i=from;i<to;i++){ const g=VL.items[i], html=list?rowHtml(g,i):cardHtml(g,i); let el=old.get(g.game_id); if(!el||el.__h!==html){ el=make(html); el.__h=html; } add(el); }
  add(sp(after)); const ae=document.activeElement, keep=ae&&box.contains(ae)?ae:null; box.replaceChildren(...nodes); if(keep&&keep.isConnected&&document.activeElement!==keep) keep.focus({preventScroll:true});
  vlMeasure(); if(!VL.hold) VL.pin=vlPin(); }   /* held while a restore settles: only real scrolling or redrawing moves the pin */
function vlMeasure(){ let sum=0,n=0; if(view==='list'){ $('tb').querySelectorAll('tr.pick').forEach(r=>{ const h=r.offsetHeight; if(h){ VL.h.set(r.dataset.g,h); sum+=h; n++; } }); }
  else { const cards=$('gridView').querySelectorAll('.card'); for(let i=0;i<cards.length;i+=VL.cols){ const h=cards[i].offsetHeight; if(h){ VL.h.set(cards[i].dataset.g,h+VL.gap); sum+=h+VL.gap; n++; } } }
  if(n) VL.avg=Math.max(20,Math.round(sum/n)); }
// the first game on screen keeps its place when the list's layout changes (a rotation, the Tray docking beside the list or leaving):
// after every paint the list notes that game and its distance below the toolbar; after a layout change the list reflows and vlRestore() scrolls it back to that spot
function vlPin(){ const lim=Math.max(0, $('toolbar').getBoundingClientRect().bottom); const el=[...document.querySelectorAll(view==='list'?'#tb tr.pick[data-g]':'#gridView .card[data-g]')].find(e=>{ const r=e.getBoundingClientRect(); return r.height>0&&r.bottom>lim+4; }); return el?{id:el.dataset.g, dy:el.getBoundingClientRect().top-lim}:null; }
function vlRestore(p){ if(!p) return; VL.hold=true; clearTimeout(VL.holdT); VL.holdT=setTimeout(()=>{ VL.hold=false; }, 800); VL.pin=p; VL.busy=true; try{ vlAdjust(p); } finally { VL.busy=false; } }
// one restore: up to four corrections (rows measured on the way can move the game again)
function vlAdjust(p){ for(let k=0;k<4;k++){ const lim=Math.max(0, $('toolbar').getBoundingClientRect().bottom); const el=vlBase().querySelector(`[data-g="${CSS.escape(p.id)}"]`);
  if(el){ const d=el.getBoundingClientRect().top-lim-p.dy; if(Math.abs(d)<0.5) return; window.scrollTo({top:Math.round(scrollY+d), left:scrollX, behavior:'instant'}); vlPaint(false); }
  else { const i=VL.items.findIndex(g=>g.game_id===p.id); if(i<0) return; const r=list_row(i); window.scrollTo({top:vlBase().getBoundingClientRect().top+scrollY+vlOffset(r)-lim-p.dy, left:scrollX, behavior:'instant'}); vlPaint(true); } } }
function list_row(i){ return view==='list'?i:Math.floor(i/VL.cols); }
function vlReflow(force){ let cols=1, gap=0; if(view==='grid'){ const cs=getComputedStyle($('gridView')); cols=Math.max(1,cs.gridTemplateColumns.split(' ').length); gap=parseFloat(cs.rowGap)||0; }
  if(cols!==VL.cols||gap!==VL.gap||force){ VL.h.clear(); VL.cols=cols; VL.gap=gap; VL.start=VL.end=-1; } vlPaint(true); }
function vlSchedule(){ if(VL.raf) return; VL.raf=requestAnimationFrame(()=>{ VL.raf=0; vlPaint(false); if(!VL.hold) VL.pin=vlPin(); else if(VL.pin&&!VL.busy){ VL.busy=true; try{ vlAdjust(VL.pin); } finally { VL.busy=false; } } }); }   /* every scroll frame notes the first game (a scroll inside the painted rows repaints nothing); while a restore settles, repaints keep the pinned game in place */
addEventListener('scroll',vlSchedule,{passive:true});
['wheel','touchstart','pointerdown','keydown'].forEach(t=>addEventListener(t,()=>{ if(VL.hold){ VL.hold=false; clearTimeout(VL.holdT); } },{capture:true, passive:true}));   /* the person's own scrolling, tapping or keys end a restore at once: it never pulls their scroll back */
function render(){ if(FSNAP&&!FSHOWN&&JSON.stringify(fsnapshot().f)!==JSON.stringify(FSNAP.f)) FSHOWN=true;   /* drawn with staged Filter & Sort values (Cancel must redraw) */
 const vis=visible(); const rel=!!searchQuery($('q').value)&&sortK==='display_title'; vis.sort((a,b)=>{ if(rel&&a._ss!==b._ss) return a._ss-b._ss; if(sortK.startsWith('rank:')){ const x=rankKey(a,sortK), y=rankKey(b,sortK); if(x==null&&y==null) return a.display_title.localeCompare(b.display_title); if(x==null) return 1; if(y==null) return -1; return (x-y)*sortDir; } let x=a[sortK],y=b[sortK]; if(sortK==='sel'){x=sel.has(a.game_id)?1:0;y=sel.has(b.game_id)?1:0;} if(typeof x==='string'){x=x.toLowerCase();y=(y||'').toLowerCase();} return (x>y?1:x<y?-1:0)*sortDir; });
 if(!$('filters').classList.contains('open')){ $('sortSel').value=sortK; $('sortDir').value=((sortK==='sel')?sortDir>0:sortDir<0)?'desc':'asc'; }
 if(view==='list'){ $('listView').hidden=false; $('gridView').hidden=true; } else { $('listView').hidden=true; $('gridView').hidden=false; }
 // measured row heights stay valid while the same games are listed in the same order and view (a check or uncheck changes neither): only a
 // different list starts from estimates again. Clearing them on every render moved the rows on screen by the gap between the estimate and the
 // real heights above them (a row's height on a phone; M2-5)
 const vsig=view+'|'+vis.length+'|'+vis.map(g=>g.game_id).join('|'), vsame=VL.sig===vsig; VL.sig=vsig; vlReset(vis); vlReflow(!vsame); { const nm=$('noMatch'); if(nm){ const q=!!$('q').value.trim(), f=activeFilters().length>0; nm.hidden=vis.length>0; $('nmSearch').hidden=!q; $('nmFilters').hidden=!f; $('noMatchWhy').textContent=q&&f?CCSL10N.t('studio.build_html.no_match.search_and_filters'):q?CCSL10N.t('studio.build_html.no_match.search'):f?CCSL10N.t('studio.build_html.no_match.filters'):''; } } document.documentElement.dataset.rows=vis.length; document.documentElement.dataset.ready='1';
 { const p=$('heroGames').parentNode; p.innerHTML='<span class="led"></span>'+CCSL10N.t('studio.build_html.hero.games_in_catalog',{count:games.filter(g=>extOn||!g.ext).length}).replace('<b1>','<b id="heroGames">').replace('</b1>','</b>'); }   // the whole count (build_html.py builds the same message as the page starts)
 const chosen=window.selectedGames?selectedGames():games.filter(g=>sel.has(g.game_id)); const toInstall=chosen.filter(installRequired); const bytes=toInstall.reduce((a,g)=>a+g.payload_size+16,0); const mib=bytes/1048576; const over=capMiB&&mib>capMiB;
 const selB=[...sel].filter(id=>{ const g=byId[id]; return g&&g.builtin_status&&g.builtin_status.startsWith('BUILT-IN'); }).length;
 $('stats').innerHTML=window.statsHtml?statsHtml(vis.length,toInstall.length,bytes,over):`${vis.length} shown · <b>${sel.size} selected</b>${selB?` <span class="mut">(${selB} built-in + ${sel.size-selB} added)</span>`:''} · <span class="mut">${window.libCountText?libCountText():games.length+' games'}</span> · ${toInstall.length} to install · ~${fmt(bytes)}${over?` <span class="over">(exceeds the ${storageModel()==='measured'?'measured':'estimated'} space)</span>`:''} · ${fav.size} ★`; $('trayBadge').textContent=sel.size; $('trayBadge').classList.toggle('zero',!sel.size);
 $('heroSel').parentNode.innerHTML=CCSL10N.t('studio.build_html.hero.in_collection',{count:String(sel.size)}).replace('<b1>','<b id="heroSel">').replace('</b1>','</b>').replace('<span1>','<span id="heroSelL">').replace('</span1>','</span>'); $('heroFav').parentNode.innerHTML=CCSL10N.t('studio.build_html.hero.favorites',{count:fav.size}).replace('<b1>','<b id="heroFav">').replace('</b1>','</b>');
 const m=$('meter'); if(m){ m.classList.toggle('over',!!over); m.firstElementChild.style.width=(capMiB?Math.min(100,mib/capMiB*100):0).toFixed(1)+'%'; }
 $('storageUse').textContent=capMiB?CCSL10N.t('studio.build_html.storage.usage',{size:fmt(bytes),percent:(mib/capMiB*100).toFixed(1)}):'';
 $('trayCount').textContent=CCSL10N.t('studio.build_html.tray.count',{count:String(sel.size)}); renderTray(bytes, mib, over); renderChips(); if(window.hkLabelUpdate) hkLabelUpdate(); }
function renderTray(bytes, mib, over){ const list=(window.selectedGames?selectedGames():games.filter(g=>sel.has(g.game_id))).sort((a,b)=>a.display_title.localeCompare(b.display_title));
 const cls=c=>list.filter(g=>installClass(g)===c); const nInst=list.filter(installRequired).length, nB=cls('builtin').length, nRev=cls('revision').filter(g=>!installRequired(g)).length, nRevAlt=cls('revision').filter(installRequired).length, nRv=cls('review').filter(g=>!installRequired(g)).length, nRvAlt=cls('review').filter(installRequired).length, nr=list.filter(g=>installRequired(g)&&g.recommended_emulator==='RetroArch').length;
 const T=CCSL10N.t; $('traySub').innerHTML=list.length?`<div class="small"><b style="color:#fff;font-size:13px">${T('studio.build_html.tray.summary_games',{count:String(list.length)})}</b> · ${T('studio.build_html.tray.summary_builtin',{count:String(nB+nRev+nRv)})} · ${T('studio.build_html.tray.summary_to_add',{count:String(nInst)})}${nr?` · ${T('studio.build_html.tray.summary_need_retroarch',{count:nr})}`:''}${nRevAlt+nRvAlt?` · ${T('studio.build_html.tray.summary_need_approval',{count:(nRevAlt+nRvAlt)})}`:''}${nRv?` · ${T('studio.build_html.tray.summary_to_review',{count:String(nRv)})}`:''}</div>${(()=>{ const hw=list.filter(needsHardware); const hidden=FACTORY_CODES.filter(cd=>!list.some(g=>g.builtin_code===cd&&factoryVisible(g))).length; return `${hidden?`<div class="policy small">${T('studio.build_html.tray.hidden_builtin',{hidden:hidden,total:FACTORY_CODES.length})}</div>`:''}${hw.length?`<div class="hwwarn">${T('studio.build_html.tray.hardware_warning',{count:String(hw.length),games:esc(hw.map(gameLabel).join(', '))})}</div>`:''}`; })()}${storageTrayLine(bytes,mib,over)}`:`<div class="small">${esc(storageNote())}</div>`;
 const decSel=g=>{ const c=installClass(g); if(c!=='revision'&&c!=='review') return ''; const d=decisionOf(g); return `<select class="dec" data-dec="${esc(g.game_id)}" aria-label="${esc(T('studio.build_html.tray.decision_label'))}"><option value="factory" ${d==='factory'?'selected':''}>${esc(T('studio.build_html.tray.decision_keep'))}</option><option value="alternate" ${d==='alternate'?'selected':''}>${esc(T('studio.build_html.tray.decision_use'))}</option></select>`; };
 $('trayList').innerHTML=list.map(g=>`<li>${artSrc(g)?`<img loading="lazy" src="${esc(artSrc(g))}" alt="" data-id="${esc(g.game_id)}"${g.system==='snes'&&g.art?' class="wide"':''}>`:`<div class="ph" style="width:36px;height:51px;padding:0;font-size:7px"><span style="border:none">${g.system==='snes'?'SNES':'NES'}</span></div>`}<div style="min-width:0;flex:1"><button type="button" class="tl topen" data-id="${esc(g.game_id)}" data-open="${esc(g.game_id)}">${esc(g.display_title)}</button>${window.verChip?verChip(g):''}${window.srcBadge?srcBadge(g):''}<div class="small">${esc(g.year||'')}${g.publisher?' · '+esc(g.publisher):''}${installRequired(g)?' · '+fmt(g.payload_size+16):''}</div><div class="small">${instTag(g)}${ciBtn(g)}${inBtn(g)}</div>${decSel(g)}${warnings(g).length?`<div class="warnline">${esc(warnings(g).join(' · '))}</div>`:''}</div><span class="x" data-rm="${esc(g.game_id)}" title="${esc(T('studio.build_html.tray.remove_title'))}" aria-label="${T('studio.build_html.tray.remove_label',{title:esc(g.display_title)})}" role="button" tabindex="0">✕</span></li>`).join('')||`<li class="empty"><div class="scene"><svg viewBox="0 0 120 150" xmlns="http://www.w3.org/2000/svg"><defs><linearGradient id="gc" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#bdbdbd"/><stop offset="1" stop-color="#8f8f8f"/></linearGradient></defs><rect x="4" y="4" width="112" height="142" rx="6" fill="url(#gc)"/><rect x="4" y="4" width="112" height="14" rx="6" fill="#d8d8d8"/><g fill="#6f6f6f"><rect x="12" y="22" width="4" height="60"/><rect x="20" y="22" width="4" height="60"/><rect x="28" y="22" width="4" height="60"/><rect x="36" y="22" width="4" height="60"/><rect x="44" y="22" width="4" height="60"/><rect x="52" y="22" width="4" height="60"/><rect x="60" y="22" width="4" height="60"/><rect x="68" y="22" width="4" height="60"/><rect x="76" y="22" width="4" height="60"/><rect x="84" y="22" width="4" height="60"/><rect x="92" y="22" width="4" height="60"/><rect x="100" y="22" width="4" height="60"/></g><rect x="14" y="88" width="92" height="48" rx="3" fill="#1c1c22"/><rect x="14" y="88" width="92" height="6" fill="#e4000f"/><text x="60" y="113" text-anchor="middle" font-family="Press Start 2P,monospace" font-size="7" fill="#f3f1ec">YOUR</text><text x="60" y="126" text-anchor="middle" font-family="Press Start 2P,monospace" font-size="7" fill="#ff3b45">COLLECTION</text></svg><div class="cast" aria-hidden="true">${EMPTY_CAST}</div><div class="ground"></div></div><h3>${esc(T('studio.build_html.tray.empty_title'))}</h3><p>${esc(T('studio.build_html.tray.empty_text'))}</p><p><button type="button" class="btn ghost" id="trayIncluded" onclick="inclAdd()">${esc(T('studio.build_html.tray.empty_included'))}</button></p><span class="hint"><svg width="14" height="14" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" aria-hidden="true"><circle cx="7" cy="7" r="4.5"/><path d="M10.4 10.4L14 14"/></svg>${esc(T('studio.build_html.tray.empty_tip'))}</span></li>`; }
// one display lookup for a game id: a Game Library record, or an entry of the open collection kept from its details (collections.js keptRow;
// never added to byId). Ids are data: they reach the page only through esc() and CSS.escape()
function gameOf(id){ return byId[id]||(window.keptRow&&keptRow(id))||null; }
function toggleSel(id,on){ const g=gameOf(id); if(g&&g.kept&&window.keptOff&&!(typeof LO!=='undefined'&&LO)) keptOff(id, !on); if(on){ sel.add(id); const c=g?installClass(g):'new'; if(c==='revision') toast(CCSL10N.t('studio.build_html.pick.revision_kept',{title:g.display_title})); else if(c==='review') toast(CCSL10N.t('studio.build_html.pick.review_first',{title:g.display_title})); } else sel.delete(id); persist(); render(); }
document.body.addEventListener('change',e=>{ if(e.target.matches('select.dec')){ decisions[e.target.dataset.dec]=e.target.value; persist(); render(); } });
document.body.addEventListener('change',e=>{ if(e.target.matches('input[type=checkbox][data-id]')) toggleSel(e.target.dataset.id, e.target.checked); });
document.body.addEventListener('click',e=>{ const t=e.target;
  const fb=t.closest&&t.closest('[data-fav]'); if(fb){ favToggle(fb.dataset.fav); return; }   // any star (also a click on something inside it)
  const op=t.closest&&t.closest('[data-open]'); if(op){ hvHide(); openDetails(op.dataset.open); return; }   // a game's title (card, list, Tray)
  if(t.closest&&t.closest('.dshot')){ const z=t.closest('.dshot'); if(window.openImageViewer) openImageViewer(z.querySelector('img'), z.dataset.shot, z); return; }   // a game screen in Game Details: larger
  if(t.closest&&t.closest('#dZoom')){ const z=t.closest('#dZoom'); if(window.openImageViewer) openImageViewer(z.querySelector('img'), CCSL10N.t('studio.build_html.details.box_art_viewer'), z); return; }   // the cover in Game Details: the full image
  if(t.dataset.rm){ toggleSel(t.dataset.rm, false); return; }   // the Tray's remove: the same as unchecking the game's box, by any input (keydown below)
  if(t.dataset.det){ openDetails(t.dataset.det); return; }
  if(t.closest('#tray')||t.closest('#details')){ if(t.classList.contains('tl')||((t.tagName==='IMG'||t.classList.contains('ph'))&&t.dataset.id)) openDetails(t.dataset.id); return; }
  if(t.closest('input,label,a,button,select,.star,.det')) return;           // their own handlers
  // anywhere else on a game card or list row (cover, title area, background) opens its Game Details; selecting is the checkbox
  const row=t.closest('[data-g]'); if(row&&row.closest('#gridView,#listView')){ const gs=getSelection&&getSelection(); if(gs&&!gs.isCollapsed&&row.contains(gs.anchorNode)&&String(gs).length) return;   /* text being selected in this game's card or row: not a click (a selection elsewhere on the page does not block it) */ hvHide(); openDetails(row.dataset.g); } });
document.body.addEventListener('keydown',e=>{ const t=e.target; if((e.key==='Enter'||e.key===' ')&&t.dataset&&t.dataset.rm){ e.preventDefault(); toggleSel(t.dataset.rm, false); } });
function openDetails(id){ const g=gameOf(id); if(!g) return; const T=CCSL10N.t; const w=warnings(g); const c=compatInfo(g), ii=inputInfo(g); const r=rankOf(g);
 const artCap=(g.system==='snes'&&sysArtCap(g))||(g.art_custom?T('studio.build_html.details_side.art_own_image'):g.art_source==='libretro-equivalent'?T('studio.build_html.details_side.art_other_version'):g.art_source==='libretro-thumbnails'&&g.art_class==='equivalent'?T('studio.build_html.details_side.art_this_game_may_differ'):g.art_source==='libretro-thumbnails'?T('studio.build_html.details_side.art_community_scan'):g.art_source==='oem-backup'?T('studio.build_html.details_side.art_nintendo_cover'):g.art_source==='personal'?T('studio.build_html.details_side.art_own_image'):g.art_source==='included'?(g.art_kind==='title screen'?T('studio.build_html.details_side.art_title_screen'):T('studio.build_html.details_side.art_game_screen')):T('studio.build_html.details_side.art_generated'));
 const fact=(k,v)=>v?`<dt>${k}</dt><dd>${v}</dd>`:'';
 const notes=[c.level!=='none'?`<div class="dnote"><span class="ci ci-${c.level}" style="cursor:default">${CI_ICON[c.level]}</span><div><b>${esc(c.title)}</b>${c.lines.map(l=>'<br>'+esc(l)).join('')}</div></div>`:'', ii.level!=='none'?`<div class="dnote"><span class="ci ${ii.level==='required'||ii.level==='partial'?'ci-input':ii.level==='optional'?'ci-input-opt':'ci-input-unk'}" style="cursor:default">${INPUT_ICON[ii.level]}</span><div><b>${esc(ii.title)}</b>${(ii.lines||[]).map(l=>'<br>'+esc(l)).join('')}</div></div>`:''].join('');
 $('detailsBox').innerHTML=`<div class="side"><div class="dcover" id="dCover">${artSrc(g)?`<button type="button" class="dzoom" id="dZoom" title="${T('studio.build_html.details_side.zoom_title')}" aria-label="${T('studio.build_html.details_side.zoom_label',{title:esc(g.display_title)})}"><img src="${esc(artSrc(g))}"${g.system==='snes'&&g.art?' class="wide"':''} alt="${T('studio.build_html.details_side.cover_alt',{title:esc(g.display_title)})}"></button>`:`<div class="ph" style="aspect-ratio:3/4.3"><span>${g.system==='snes'?'SNES':'NES'}</span></div>`}</div><div class="small" id="dArtCap">${artCap}</div><div class="dpickslot"></div><div class="dfav">${starBtn(g)} <span class="small">${T('studio.build_html.details_side.favorite')}</span></div>${installClass(g)!=='new'?`<div>${instTag(g,true)}</div>`:''}${(installClass(g)==='revision'||installClass(g)==='review')?`<label class="small">${T('studio.build_html.details_side.decision_label')}<select class="dec" data-dec="${esc(g.game_id)}" style="margin-top:4px;font-size:12px;display:block"><option value="factory" ${decisionOf(g)==='factory'?'selected':''}>${T('studio.build_html.details_side.decision_keep')}</option><option value="alternate" ${decisionOf(g)==='alternate'?'selected':''}>${T('studio.build_html.details_side.decision_use')}</option></select></label>`:''}</div>
 <div><h2>${esc(g.display_title)}</h2><div class="small dver">${esc(g.nointro_name)}</div>
 <dl class="dfacts">${fact(T('studio.build_html.details_facts.year'),esc(g.year||''))}${fact(T('studio.build_html.details_facts.publisher'),esc(g.publisher||''))}${fact(T('studio.build_html.details_facts.genre'),esc(g.genre||''))}${fact(T('studio.build_html.details_facts.players'),esc(g.players||'')+(g.simultaneous?' ('+esc(g.simultaneous)+')':''))}${r&&r.consensus?fact(T('studio.build_html.details_facts.rank'),T('studio.build_html.details_facts.rank_value',{rank:r.consensus,count:r.count,total:SRC.length}).replace('<span1>','<span class="small">').replace('</span1>','</span>')):''}${g.licensed==='unlicensed'?fact(T('studio.build_html.details_facts.licensed'),T('studio.build_html.details_facts.unlicensed_release')):''}${g.kind==='personal'&&g.description?fact(T('studio.build_html.details_facts.description'),esc(g.description)):''}${sysFacts(g,fact)}</dl>
 ${notes?`<div class="sec dnotes">${notes}</div>`:''}${shotsHtml(g)}${descSections(g)}
 <details class="sec dmore"><summary>${T('studio.build_html.details_more.summary')}</summary>
 ${SRC.length&&g.system!=='snes'?`<h3>${T('studio.build_html.details_more.rankings')}</h3>${r&&r.consensus?`<div class="ranks"><div class="rb ${r.consensus<=10?'top':''}">${T('studio.build_html.details_more.rank_average',{rank:String(r.consensus),count:String(r.count)})}</div>${SRC.map(sc=>`<div class="rb"><b>${(r.sources||{})[sc.key]?T('studio.build_html.details_more.rank_in_list',{rank:String((r.sources||{})[sc.key])}):'—'}</b><span><a href="${esc(sc.url)}" rel="noopener">${esc(sc.name)}</a>${sc.date?' · '+esc(sc.date):''}</span></div>`).join('')}</div>`:`<div class="small">${T('studio.build_html.details_more.not_ranked',{count:SRC.length,lists:SRC.map(sc=>esc(sc.name)).join(', ')})}</div>`}<div class="small">${esc(DATA.ranking_method||'')}</div>`:''}
 ${g.system==='snes'?sysMore(g):`<h3>${T('studio.build_html.details_more.nes_classic')}</h3><dl><dt>${T('studio.build_html.details_more.built_in')}</dt><dd>${installClass(g)==='new'?T('studio.build_html.details_more.built_in_no'):g.builtin_title?esc(g.builtin_title):T('studio.build_html.details_more.built_in_yes')}${g.builtin_factory_version?` <span class="small">(${esc(g.builtin_factory_version)})</span>`:''}</dd><dt>${T('studio.build_html.details_more.emulator')}</dt><dd>${emuTag(g)}<div class="small mono">${esc(g.launch_command||'')}</div></dd>${g.compat_notes?`<dt>${T('studio.build_html.details_more.notes')}</dt><dd class="small">${esc(recNoteText(g.compat_notes))}</dd>`:''}${w.length?`<dt>${T('studio.build_html.details_more.status')}</dt><dd class="small">${esc(w.join(' · '))}</dd>`:''}</dl>`}
 ${g.system==='snes'?'':`<h3>${T('studio.build_html.details_more.controllers_heading')}</h3><dl><dt>${T('studio.build_html.details_more.input')}</dt><dd>${g.input_modes&&g.input_modes.length>1?T('studio.build_html.details_more.input_modes',{input:esc(g.input_primary||'standard-controller'),modes:esc(g.input_modes.join(', '))}):esc(g.input_primary||'standard-controller')}</dd><dt>${T('studio.build_html.details_more.controllers')}</dt><dd>${esc(String(g.input_min_controllers||1))}</dd><dt>${T('studio.build_html.details_more.accessory')}</dt><dd>${g.input_special_accessory?esc(g.input_special_accessory):T('studio.build_html.details_more.accessory_none')}${g.input_accessory_requirement&&g.input_accessory_requirement!=='none'?' ('+esc(g.input_accessory_requirement)+')':''}</dd><dt>${T('studio.build_html.details_more.nes_classic_support')}</dt><dd>${esc(g.input_nes_classic_support||'unknown')}</dd><dt>${T('studio.build_html.details_more.sources')}</dt><dd class="small">${(g.input_evidence||[]).map(e=>(e.url?`<a href="${esc(e.url)}" rel="noopener">${esc(e.source)}${e.device?': '+esc(e.device):''}</a>`:esc(e.source))+(e.note?` (${esc(e.note)})`:'')).join('<br>')||T('studio.build_html.details_more.sources_none')}${g.input_notes?'<br>'+esc(g.input_notes):''}</dd></dl>`}
 </details></div>`;
 $('details').classList.add('open'); $('dClose').onclick=()=>$('details').classList.remove('open'); $('dClose').onkeydown=e=>{ if(e.key==='Enter'||e.key===' ') $('details').classList.remove('open'); }; if(typeof artCredit==='function') artCredit(g); }
$('details').onclick=e=>{ if(e.target.id==='details') $('details').classList.remove('open'); };
// ---- Hover cover previews: a cover held still under a mouse or pen for about half a second shows the enlarged box art beside
//      that cover (never following the pointer). Merely crossing covers shows nothing; a little jitter is allowed. Scrolling, a click, a
//      drag, a key, leaving the window, a dialog or menu opening, or Escape dismisses it, and a cover that moved under a still pointer
//      (scrolling, a list that redrew) waits for the pointer to move again. Escape keeps it closed until the pointer leaves that cover.
//      The enlargement can be reached with the pointer to look at it. One at a time; no animation. Fingers never show it (a tap opens
//      Game Details, which has the full-size image). Hover Cover Previews in the View menu turns it off (remembered, on by default).
//      W3C content on hover: dismissible, hoverable, persistent (https://www.w3.org/WAI/WCAG22/Understanding/content-on-hover-or-focus.html)
const hv=$('hover'), hvImg=$('hoverImg'), hvCap=$('hoverCap');
const HV={on:true, t:0, id:null, el:null, x:-1, y:-1, shown:null, quiet:null, armed:true, scrollAt:0, leaveT:0}; const HV_DWELL=500, HV_JITTER=6, HV_KEY='ccs-hover-previews-v1';
try{ HV.on=localStorage.getItem(HV_KEY)!=='off'; }catch(e){}
const hvInput=e=>e.pointerType==='mouse'||e.pointerType==='pen';
function hvBlocked(){ return !HV.on||document.hidden||!document.hasFocus()||!!document.querySelector('.modal.open,#collm.open,#details.open,#tv.open,#playv.open,#filters.open,.menu:not([hidden]),#verpop.open'); }
function hvHide(){ clearTimeout(HV.t); HV.t=0; clearTimeout(HV.leaveT); HV.leaveT=0; if(HV.shown){ hv.style.display='none'; hv.removeAttribute('data-id'); } HV.shown=null; HV.id=null; HV.el=null; }
function hvCover(t){ return t&&t.tagName==='IMG'&&t.dataset&&t.dataset.id&&t.closest&&t.closest('#gridView,#listView,#trayList')?t:null; }
function hvPlace(){ const el=HV.el; if(!el||!el.isConnected){ hvHide(); return; } const r=el.getBoundingClientRect(), gap=12, w=hv.offsetWidth||380, h=hv.offsetHeight||520;
 let L=r.right+gap; if(L+w>innerWidth-8) L=r.left-gap-w; if(L<8) L=Math.max(8, Math.min(innerWidth-w-8, r.right+gap));   // beside the cover: right, else left, else as near as the window allows
 const T=Math.max(8, Math.min(r.top, innerHeight-h-8)); hv.style.left=Math.round(L)+'px'; hv.style.top=Math.round(T)+'px'; }
function hvShow(){ HV.t=0; const el=HV.el; if(!el||!el.isConnected||hvBlocked()||!el.matches(':hover')) return; const g=gameOf(el.dataset.id); if(!g||!artSrc(g)) return;
 hvImg.onload=()=>{ if(HV.shown===el.dataset.id) hvPlace(); }; hvImg.src=artSrc(g); hvCap.textContent=g.year?CCSL10N.t('studio.build_html.hover.caption_year',{title:g.display_title,year:g.year}):String(g.display_title); hv.style.display='block'; hv.dataset.id=el.dataset.id; HV.shown=el.dataset.id; hvPlace(); }
document.addEventListener('pointermove',e=>{ if(!hvInput(e)) return; const moved=Math.abs(e.clientX-HV.x)>1||Math.abs(e.clientY-HV.y)>1, far=Math.abs(e.clientX-HV.x)>HV_JITTER||Math.abs(e.clientY-HV.y)>HV_JITTER;
 if(e.buttons){ hvHide(); return; }   // a drag
 if(hv.contains(e.target)){ clearTimeout(HV.leaveT); HV.leaveT=0; return; }   // the pointer is on the enlargement itself: it stays
 if(!HV.armed){ if(!moved||performance.now()-HV.scrollAt<200) return; HV.armed=true; }   // after scrolling: only a real move, once scrolling settled
 const el=hvCover(e.target), id=el?el.dataset.id:null;
 if(!el){ if(HV.shown){ if(!HV.leaveT) HV.leaveT=setTimeout(hvHide, 180); } else { clearTimeout(HV.t); HV.t=0; HV.el=null; HV.id=null; } HV.quiet=null; HV.x=e.clientX; HV.y=e.clientY; return; }
 if(HV.quiet===id) { HV.x=e.clientX; HV.y=e.clientY; return; }   // closed with Escape: not again until the pointer leaves this cover
 if(HV.shown===id){ clearTimeout(HV.leaveT); HV.leaveT=0; HV.el=el; return; }
 if(HV.id!==id){ if(!moved) return;   // a cover that came under a still pointer (the list moved or redrew): wait for the pointer to move
  if(HV.shown) hvHide(); HV.id=id; HV.el=el; HV.x=e.clientX; HV.y=e.clientY; clearTimeout(HV.t); HV.t=setTimeout(hvShow, HV_DWELL); return; }
 HV.el=el; if(far){ HV.x=e.clientX; HV.y=e.clientY; clearTimeout(HV.t); HV.t=setTimeout(hvShow, HV_DWELL); } }, {passive:true});
document.addEventListener('pointerleave',()=>hvHide());
document.addEventListener('pointerdown',e=>{ const id=HV.id||HV.shown; hvHide(); if(id&&hvInput(e)) HV.quiet=id; }, true);   // a click on the cover opens Game Details: no enlargement on top
document.addEventListener('scroll',()=>{ hvHide(); HV.armed=false; HV.scrollAt=performance.now(); },true); addEventListener('wheel',()=>{ HV.scrollAt=performance.now(); },{passive:true});
addEventListener('blur',()=>hvHide()); addEventListener('resize',()=>hvHide()); addEventListener('hashchange',()=>hvHide()); document.addEventListener('visibilitychange',()=>hvHide());
document.addEventListener('focusin',e=>{ if(HV.shown&&e.target&&e.target.closest&&e.target.closest('.modal,#collm,#details,#tv,#playv,.menu')) hvHide(); });
hv.addEventListener('pointerleave',e=>{ if(!hvCover(e.relatedTarget)) { if(!HV.leaveT) HV.leaveT=setTimeout(hvHide, 180); } });
function hvSetPref(on){ HV.on=!!on; try{ localStorage.setItem(HV_KEY, on?'on':'off'); }catch(e){} if(!on) hvHide(); const b=$('hvPref'); if(b) b.setAttribute('aria-checked', String(HV.on)); }
document.addEventListener('keydown',e=>{ if(e.key==='Escape'&&HV.shown){ HV.quiet=HV.shown; hvHide(); } else if(e.key!=='Escape') hvHide(); }, true);
document.addEventListener('keydown',e=>{ if(e.key==='Escape'){ $('details').classList.remove('open'); $('tray').classList.remove('open'); $('filters').classList.remove('open'); if(!(typeof PROC!=='undefined'&&PROC.hkpanel)) $('hkpanel').classList.remove('open'); $('selectMenu').hidden=true; } });   // an installation step that is running closes only through its own Cancel
// ---- filters modal, select menu, active-filter chips ----
const FILTERS=[['fYear',CCSL10N.t('studio.build_html.chips.filter_year')],['fPub',CCSL10N.t('studio.build_html.chips.filter_publisher')],['fLic',CCSL10N.t('studio.build_html.chips.filter_licensed')],['fGenre',CCSL10N.t('studio.build_html.chips.filter_genre')],['fPlayers',CCSL10N.t('studio.build_html.chips.filter_players')],['fEmu',CCSL10N.t('studio.build_html.chips.filter_emulator')],['fVer',CCSL10N.t('studio.build_html.chips.filter_identity')],['fBuilt',CCSL10N.t('studio.build_html.chips.filter_built_in')],['fSel',CCSL10N.t('studio.build_html.chips.filter_selection')],['fInput',CCSL10N.t('studio.build_html.chips.filter_controllers')],['fRank',CCSL10N.t('studio.build_html.chips.filter_ranking')]]; const FDEF={};
if(!SRC.length){ $('fRankLabel').hidden=true; $('thRank').hidden=true; }
function activeFilters(){ return FILTERS.filter(([id])=>$(id).value!==(FDEF[id]||'')); }
function sortLabel(){ const o=[...$('sortSel').options].find(o=>o.value===sortK); const base=o?o.textContent:sortK; const desc=(sortK==='sel')?sortDir>0:sortDir<0; return desc?CCSL10N.t('studio.build_html.chips.sort_descending',{sort:base}):String(base); }
function renderChips(){ const T=CCSL10N.t; const a=activeFilters(); const sortActive=!(sortK==='display_title'&&sortDir===1); const n=a.length+(sortActive?1:0)+(extOn?1:0); $('filtersBadge').hidden=!n; $('filtersBadge').textContent=n; $('chips').hidden=!n;   /* shown only when something is active */
 $('chips').innerHTML=n?'<span class="lbl">'+T('studio.build_html.chips.active')+'</span>'+(extOn?`<span class="chip ext"><b>${T('studio.build_html.chips.extended_library')}</b><span class="rm" data-cf="ext" title="${T('studio.build_html.chips.remove')}" aria-label="${T('studio.build_html.chips.remove_extended_library')}" role="button" tabindex="0">✕</span></span>`:'')+(sortActive?`<span class="chip">${T('studio.build_html.chips.sort',{sort:esc(sortLabel())})}<span class="rm" data-cf="sort" title="${T('studio.build_html.chips.remove')}" aria-label="${T('studio.build_html.chips.remove_sort')}" role="button" tabindex="0">✕</span></span>`:'')+a.map(([id,l])=>`<span class="chip">${T('studio.build_html.chips.filter',{filter:l,value:esc($(id).selectedOptions[0].textContent)})}<span class="rm" data-cf="${id}" title="${T('studio.build_html.chips.remove')}" aria-label="${T('studio.build_html.chips.remove_filter')}" role="button" tabindex="0">✕</span></span>`).join('')+`<button class="btn sm ghost" id="chipsClear">${T('studio.build_html.chips.clear_all')}</button>`:'<span class="lbl">'+T('studio.build_html.chips.active')+'</span><span class="none">'+T('studio.build_html.chips.none_active')+'</span>';
 if($('filters').classList.contains('open')) updateFilterCount(); }
// ---- Filter & Sort modal: changes are staged (live count), Apply commits, Cancel/Escape/backdrop discard ----
var FSNAP=null, FSHOWN=false;   /* the snapshot taken on opening; FSHOWN: the list was drawn with staged filters while the dialog was open (render() reads the filter controls) */
function fsnapshot(){ return {f:Object.fromEntries(FILTERS.map(([id])=>[id,$(id).value])), sort:$('sortSel').value, dir:$('sortDir').value, ext:$('extToggle').checked}; }
function frestore(sn){ if(!sn) return; FILTERS.forEach(([id])=>{ $(id).value=sn.f[id]; }); $('sortSel').value=sn.sort; $('sortDir').value=sn.dir; $('extToggle').checked=sn.ext; }
function updateFilterCount(){ const rows=listRows(); const scope=$('extToggle').checked?rows.length:rows.filter(g=>!g.ext).length; $('filtersCount').textContent=CCSL10N.t('studio.build_html.filter_dialog.games_match',{shown:visible().length,count:scope}); }
function fapply(){ const ext=$('extToggle').checked; if(ext!==extOn) setExt(ext); const v=$('sortSel').value; sortK=v; sortDir=$('sortDir').value==='desc'?-1:1; if(v==='sel'&&$('sortDir').value==='asc') sortDir=-1; render(); }
$('filtersBtn').onclick=()=>{ FSNAP=fsnapshot(); FSHOWN=false; $('sortSel').value=sortK; $('sortDir').value=(sortDir<0&&sortK!=='sel')||(sortK==='sel'&&sortDir>0)?'desc':'asc'; $('extToggle').checked=extOn; updateFilterCount(); $('filters').classList.add('open'); $('sortSel').focus(); };
$('filtersDone').onclick=()=>{ fapply(); FSNAP=null; FSHOWN=false; $('filters').classList.remove('open'); };
function fcancel(){ const redraw=FSHOWN; frestore(FSNAP); FSNAP=null; FSHOWN=false; $('filters').classList.remove('open'); if(redraw) render(); }   /* staged values only changed the dialog (and its live count), never the list, so discarding them leaves the list as drawn: no redraw, no shift. Only a list drawn mid-dialog with staged filters is redrawn */
$('filtersCancel').onclick=fcancel;
$('filtersReset').onclick=()=>{ FILTERS.forEach(([id])=>$(id).value=FDEF[id]||''); $('sortSel').value='display_title'; $('sortDir').value='asc'; $('extToggle').checked=false; updateFilterCount(); };
$('filters').onclick=e=>{ if(e.target.id==='filters') fcancel(); };
document.addEventListener('keydown',e=>{ if(e.key==='Escape'&&$('filters').classList.contains('open')){ e.preventDefault(); fcancel(); } });
$('chips').addEventListener('click',e=>{ const t=e.target.closest&&e.target.closest('[data-cf],#chipsClear'); if(!t) return; if(t.dataset.cf==='sort'){ sortK='display_title'; sortDir=1; render(); } else if(t.dataset.cf==='ext'){ setExt(false); } else if(t.dataset.cf){ $(t.dataset.cf).value=FDEF[t.dataset.cf]||''; render(); } else if(t.id==='chipsClear'){ FILTERS.forEach(([id])=>$(id).value=FDEF[id]||''); sortK='display_title'; sortDir=1; if(extOn) setExt(false); else render(); } });   /* Clear all clears every active chip, the Extended Library switch included; clicks on a chip's inner text or icon count as the chip */
$('selectBtn').onclick=e=>{ e.stopPropagation(); $('selectMenu').hidden=!$('selectMenu').hidden; };
document.addEventListener('click',e=>{ if(!e.target.closest('.menuwrap')) $('selectMenu').hidden=true; });
$('selectMenu').addEventListener('click',e=>{ if(e.target.closest('.mi')) $('selectMenu').hidden=true; });

$('q').oninput=render; ['fYear','fPub','fLic','fGenre','fPlayers','fEmu','fVer','fBuilt','fSel','fRank','fInput'].forEach(id=>$(id).oninput=updateFilterCount);
// ---- sort control (works for list and grid; column headers stay clickable) ----
(function(){ const T=CCSL10N.t, opts=[['display_title',T('studio.build_html.sort_menu.title')],['year',T('studio.build_html.sort_menu.year')],['publisher',T('studio.build_html.sort_menu.publisher')],['sel',T('studio.build_html.sort_menu.checked_first')],['payload_size',T('studio.build_html.sort_menu.size')]]; if(SRC.length){ opts.push(['rank:consensus',T('studio.build_html.sort_menu.rank_all_lists')]); SRC.forEach(sc=>opts.push(['rank:'+sc.key,T('studio.build_html.sort_menu.rank_list',{list:sc.name})])); }
 $('sortSel').innerHTML=opts.map(([v,l])=>`<option value="${v}">${esc(l)}</option>`).join(''); $('sortSel').onchange=$('sortDir').onchange=updateFilterCount; })();
// ---- compatibility tooltip: hover, keyboard focus, click/tap; never toggles selection ----
const tip=$('tip'); let tipFor=null, tipPinned=false;
function showTip(btn){ const g=gameOf(btn.dataset.ci||btn.dataset.in); if(!g) return; const isIn=!!btn.dataset.in; const c=isIn?inputInfo(g):compatInfo(g); tip.className='open '+(isIn?(c.level==='required'||c.level==='partial'?'input':c.level==='optional'?'input-opt':'input-unk'):c.level); tip.innerHTML=`<h4><i>${isIn?INPUT_ICON[c.level]:CI_ICON[c.level]}</i>${esc(c.title)}</h4>${c.lines.map(l=>`<p>${esc(l)}</p>`).join('')}<div class="ev">${esc(c.evidence)}</div>`; tipFor=btn; btn.setAttribute('aria-describedby','tip'); tip.style.visibility='hidden'; tip.style.display='block';
 const r=btn.getBoundingClientRect(), w=tip.offsetWidth, h=tip.offsetHeight; let L=Math.min(Math.max(8,r.left+r.width/2-w/2),innerWidth-w-8), T=r.bottom+8; if(T+h>innerHeight-8) T=Math.max(8,r.top-h-8); tip.style.left=L+'px'; tip.style.top=T+'px'; tip.style.visibility=''; }
function hideTip(force){ if(tipPinned&&!force) return; tip.className=''; tip.style.display=''; if(tipFor) tipFor.removeAttribute('aria-describedby'); tipFor=null; tipPinned=false; }
document.body.addEventListener('mouseover',e=>{ const b=e.target.closest&&e.target.closest('button.ci'); if(b&&(b.dataset.ci||b.dataset.in)&&b!==tipFor&&!tipPinned) showTip(b); });
document.body.addEventListener('mouseout',e=>{ const b=e.target.closest&&e.target.closest('button.ci'); if(b&&!tipPinned&&!(e.relatedTarget&&e.relatedTarget.closest&&e.relatedTarget.closest('#tip'))) hideTip(); });
document.body.addEventListener('focusin',e=>{ const b=e.target.closest&&e.target.closest('button.ci'); if(b&&(b.dataset.ci||b.dataset.in)){ tipPinned=false; showTip(b); } });
document.body.addEventListener('focusout',e=>{ const b=e.target.closest&&e.target.closest('button.ci'); if(b&&!tipPinned) hideTip(); });
document.body.addEventListener('click',e=>{ const b=e.target.closest&&e.target.closest('button.ci'); if(b&&(b.dataset.ci||b.dataset.in)){ e.stopPropagation(); if(tipFor===b&&tipPinned){ hideTip(true); } else { showTip(b); tipPinned=true; } } else if(!e.target.closest('#tip')) hideTip(true); }, true);
document.addEventListener('scroll',()=>hideTip(true),true); document.addEventListener('keydown',e=>{ if(e.key==='Escape') hideTip(true); });
$('vList').onclick=()=>{view='list';$('vList').classList.add('active');$('vGrid').classList.remove('active');persist();render();};
$('vGrid').onclick=()=>{view='grid';$('vGrid').classList.add('active');$('vList').classList.remove('active');persist();render();};
if(view==='list'){$('vList').classList.add('active');$('vGrid').classList.remove('active');}

$('trayBtn').onclick=()=>$('tray').classList.toggle('open'); $('trayClose').onclick=()=>$('tray').classList.remove('open');
/* docked panel: on wide screens the open tray is a column beside the page; its top edge follows the bottom of the hero (characters and ground) while the page scrolls */
(function(){ const tray=$('tray'), hero=$('hero'); let raf=0;
 function place(){ raf=0; const on=tray.classList.contains('open')&&window.innerWidth>=1000; const was=document.body.classList.contains('dock'), top=scrollY<1; if(was!==on&&VL.items.length&&!VL.hold){ vlPaint(false); VL.pin=vlPin(); } const pin=top?null:VL.pin;   /* at the very top the page stays at the top (Home with the Tray docked) */   /* measured now, before the dock changes the layout (the page may have moved since the last paint: Home, a scroll by the page) */ document.body.classList.toggle('dock',on); if(was!==on&&VL.items.length){ vlReflow(false); vlRestore(pin); requestAnimationFrame(()=>vlRestore(pin)); }   /* again once the narrower toolbar has settled */ if(!on){ tray.style.top=''; tray.style.maxHeight=''; return; } const b=Math.max(0,Math.round(hero.getBoundingClientRect().bottom)); const t='max(var(--vpt,0px), '+b+'px)'; tray.style.top=t; tray.style.maxHeight='calc(var(--vpt,0px) + var(--vph,100dvh) - '+t+')'; }   /* bottom:0 (CSS) ends it at the visible bottom; its top is never above the visible page */
 function ask(){ if(!raf) raf=requestAnimationFrame(place); }
 new MutationObserver(ask).observe(tray,{attributes:true,attributeFilter:['class']}); addEventListener('scroll',ask,{passive:true}); addEventListener('resize',ask); place(); window.placeTray=place; })();
document.querySelectorAll('th[data-k]').forEach(th=>th.onclick=()=>{ if(sortK===th.dataset.k) sortDir=-sortDir; else {sortK=th.dataset.k; sortDir=1;} render(); });
// ---- ONE authoritative manifest builder (schema 3). Export JSON and Open in Hakchi both call it. Collection-defining
// fields are serialized deterministically (games sorted by game_id, codes sorted); only `exported` varies between runs.
function buildManifest(){ const chosen=games.filter(g=>sel.has(g.game_id)).sort((a,b)=>a.game_id<b.game_id?-1:1); const visibleCodes=new Set(chosen.filter(factoryVisible).map(g=>g.builtin_code)); const codes=[...FACTORY_CODES].sort(); const hiddenFactory=codes.filter(cd=>!visibleCodes.has(cd)).map(cd=>({code:cd,title:FACTORY_TITLES[cd]||cd})); const hw=chosen.filter(needsHardware);
 return {schema:'nes-classic-selection/3',collection_mode:'exclusive',factory_game_policy:'hide_unselected',exported:new Date().toISOString(),catalog_generated:DATA.generated,factory_inventory:{file:FACTORY.file,sha256:FACTORY.sha256,count:FACTORY.count,codes:codes},count:chosen.length,
  hidden_factory_games:hiddenFactory, deployment:{required_capabilities:['hide_unselected_factory_games','install_additional_games','preserve_factory_roms','reversible'],console_enforcement:'pending',note:'Unselected factory games are intended to be hidden during deployment. Console-side enforcement has not yet been configured.'},
  summary:{collection:chosen.length,already_installed:chosen.filter(g=>installClass(g)==='builtin').length,factory_default:chosen.filter(g=>installClass(g)==='revision'&&!installRequired(g)).length,review:chosen.filter(g=>installClass(g)==='review'&&!installRequired(g)).length,alternates_pending_approval:chosen.filter(g=>installClass(g)!=='new'&&installRequired(g)).length,to_install:chosen.filter(installRequired).length,install_bytes:chosen.filter(installRequired).reduce((a,g)=>a+g.payload_size+16,0),factory_visible:visibleCodes.size,factory_hidden:hiddenFactory.length,input_hardware_warnings:hw.length},
  games:chosen.map(g=>({game_id:g.game_id,display_title:g.display_title,nointro_name:g.nointro_name,payload_sha256:g.payload_sha256,recommended_emulator:g.recommended_emulator,builtin_status:g.builtin_status,builtin_code:g.builtin_code||null,builtin_factory_version:g.builtin_factory_version||null,comparison_status:comparisonStatus(g),install_required:installRequired(g),revision_decision:decisionOf(g),consensus_rank:(rankOf(g)||{}).consensus||null,input_requirements:{primary:g.input_primary,modes:g.input_modes,min_controllers:g.input_min_controllers,special_accessory:g.input_special_accessory||null,requirement:g.input_accessory_requirement,standard_controller_playable:g.input_standard_controller_playable,nes_classic_support:g.input_nes_classic_support,level:g.input_level}}))}; }
$('export').onclick=async()=>{ if(!(await confirmExportWarnings())) return; const m=buildManifest();
 const b=new Blob([JSON.stringify(m,null,1)],{type:'application/json'}); const a=document.createElement('a'); a.href=URL.createObjectURL(b); a.download='selection.json'; a.click(); toast(`Exported ${m.count} game(s) to selection.json`); };
$('trayExport').onclick=()=>ccsBackupDialog(CS.active);   // Back Up: the complete backup with the game files (ccs.js), never the list-only file $('trayHk').onclick=()=>$('hkBtn').click();
$('importBtn').onclick=()=>$('import').click();
$('import').onchange=e=>{ const f=e.target.files[0]; if(!f) return; f.text().then(t=>{ const m=JSON.parse(t); if(!['nes-classic-selection/1','nes-classic-selection/2','nes-classic-selection/3'].includes(m.schema)){ toast('Not a selection manifest (unknown schema)'); return; } let n=0; (m.games||[]).forEach(g=>{ if(byId[g.game_id]){ sel.add(g.game_id); n++; if(g.revision_decision==='alternate'||g.revision_decision==='factory') decisions[g.game_id]=g.revision_decision; } }); persist(); render(); toast(`Loaded ${n} game${n===1?"":"s"} from ${m.schema==='nes-classic-selection/3'?'exclusive ':m.schema==='nes-classic-selection/1'?'legacy ':''}manifest`); e.target.value=''; }); };
// ---- Open in Hakchi: talks only to the local companion that served this page (same origin; CSRF token embedded by the companion) ----
const COMPANION={ok:false,info:null,token:(document.querySelector('meta[name="ccs-backend-token"]')||{}).content||'',served:location.protocol==='http:'&&/^(127\.0\.0\.1|localhost)$/.test(location.hostname)&&!!(document.querySelector('meta[name="ccs-backend-token"]')||{}).content};
async function companionStatus(){ if(!COMPANION.served){ try{ await fetch('http://127.0.0.1:8765/api/ping',{mode:'no-cors',cache:'no-store'}); COMPANION.reachable=true; }catch(e){ COMPANION.reachable=false; } return; }
 try{ const r=await fetch('/api/status',{cache:'no-store'}); COMPANION.info=await r.json(); COMPANION.ok=!!COMPANION.info.ok; }catch(e){ COMPANION.ok=false; COMPANION.info=null; } }
function hkLabelUpdate(){ const n=sel.size; const b=$('hkBtn'); if(!COMPANION.served){ b.classList.add('off'); $('hkLabel').textContent='Open in Hakchi (set up)'; b.title='The local companion is not serving this page; click for setup instructions'; return; } b.classList.toggle('off',!COMPANION.ok||!!(COMPANION.info&&COMPANION.info.install&&COMPANION.info.install.state!=='ok')); $('hkLabel').textContent=n?`Open ${n} game${n===1?'':'s'} in Hakchi`:'Open in Hakchi'; b.title=COMPANION.ok?'Validate the collection, save the manifest and stage it into Hakchi for review':'Companion status unavailable — click for details'; }
const STATUS_TXT={get 'missing ROM payload'(){ return CCSL10N.t('studio.build_html.hakchi_preview.status_missing_game_file'); },get 'reused existing ROM'(){ return CCSL10N.t('studio.build_html.hakchi_preview.status_reused_game_file'); }};   // shown words for the backend's status keys (the keys stay as they are)
function stTag(cls,txt){ return `<span class="st ${cls}">${esc(txt)}</span>`; }
const STATUS_CLS={'already installed':'info','factory game retained':'info','factory game hidden':'dim','ready to prepare':'ok','prepared for Hakchi':'ok','reused existing ROM':'ok','emulator prerequisite':'warn','revision approval required':'warn','controller warning':'warn','needs review':'warn','missing ROM payload':'bad','blocked':'bad','unchecked (no longer selected)':'dim'};
function renderPreview(pv, mode){ const S=pv.summary||{}; const sb=(v,l,c)=>`<div class="sb ${c||''}"><b>${v}</b><span>${l}</span></div>`, T=CCSL10N.t;   // each box: a number and its label (the label's form follows the number)
 let h=`<div class="sum">${sb(S.collection,T('studio.build_html.hakchi_preview.box_games',{count:S.collection}))}${sb(S.factory_visible,T('studio.build_html.hakchi_preview.box_built_in_shown',{count:S.factory_visible}),'info')}${sb(S.factory_hidden,T('studio.build_html.hakchi_preview.box_built_in_hidden',{count:S.factory_hidden}),'')}${sb(S.to_prepare_total,T('studio.build_html.hakchi_preview.box_games_to_add',{count:S.to_prepare_total}),'ok')}${sb(S.retroarch,T('studio.build_html.hakchi_preview.box_need_retroarch',{count:S.retroarch}),S.retroarch?'warn':'')}${sb(S.controller_warnings,T('studio.build_html.hakchi_preview.box_controller_notes',{count:S.controller_warnings}),S.controller_warnings?'warn':'')}${sb(S.revision_pending,T('studio.build_html.hakchi_preview.box_decisions_pending',{count:S.revision_pending}),S.revision_pending?'warn':'')}${sb(S.install_size||fmt(S.install_bytes||0),T('studio.build_html.hakchi_preview.box_estimated_size'))}${(()=>{ const G=pv.games||[]; const miss=G.filter(g=>(g.statuses||[]).includes('missing ROM payload')).length, rev=G.filter(g=>(g.statuses||[]).some(x=>x==='needs review'||x==='revision approval required')).length, avail=Math.max(0,(S.to_prepare_total||0)-miss); return sb(avail,T('studio.build_html.hakchi_preview.box_files_on_computer',{count:avail}),avail?'ok':'')+sb(miss,T('studio.build_html.hakchi_preview.box_files_missing',{count:miss}),miss?'bad':'')+sb(rev,T('studio.build_html.hakchi_preview.box_need_review',{count:rev}),rev?'warn':''); })()}</div>`;
 if(pv.problems&&pv.problems.length) h+=`<div class="msg bad"><b>${T('studio.build_html.hakchi_preview.fix_first')}</b><ol>${pv.problems.map(x=>`<li>${esc(x)}</li>`).join('')}</ol></div>`;
 if(pv.warnings&&pv.warnings.length) h+=`<div class="msg warn">${pv.warnings.map(x=>`<div>⚠ ${esc(x)}</div>`).join('')}</div>`;
 // the built-in games this collection leaves out, only to say so (nothing to decide, nothing wrong): one closed group with their count;
 // every other row (chosen, changed, a problem or something to review) stays in view
 const row=g=>`<tr><td class="g"><b>${esc(g.title)}</b><div class="small">${esc(g.nointro_name||g.code||'')}</div></td><td class="small">${esc(g.kind)}</td><td>${(g.statuses||[]).map(st=>stTag(STATUS_CLS[st]||'dim',STATUS_TXT[st]||st)).join(' ')}</td><td class="small">${esc(g.emulator||'')}</td><td class="small">${esc(g.detail||'')}${(g.statuses||[]).includes('missing ROM payload')&&g.game_id&&typeof COMPANION!=='undefined'&&COMPANION.ok?`<div><button class="btn sm" data-locate="${esc(g.game_id)}">${T('studio.build_html.hakchi_preview.locate_game_file')}</button></div>`:''}</td></tr>`;
 const quiet=g=>g.kind==='factory'&&(g.statuses||[]).length===1&&g.statuses[0]==='factory game hidden';
 const G=pv.games||[], shown=G.filter(g=>!quiet(g)), hid=G.filter(quiet), gid='pvHid'+(++PV_GROUPS);
 h+=`<div class="pvwrap"><table class="pv"><colgroup><col class="g"><col class="k"><col class="s"><col class="e"><col class="d"></colgroup><thead><tr><th scope="col">${T('studio.build_html.hakchi_preview.col_game')}</th><th scope="col">${T('studio.build_html.hakchi_preview.col_kind')}</th><th scope="col">${T('studio.build_html.hakchi_preview.col_status')}</th><th scope="col">${T('studio.build_html.hakchi_preview.col_emulator')}</th><th scope="col">${T('studio.build_html.hakchi_preview.col_detail')}</th></tr></thead><tbody>${shown.map(row).join('')}</tbody>`
  +(hid.length?`<tbody class="pvgrp"><tr><td colspan="5"><button type="button" class="pvtog" aria-expanded="false" aria-controls="${gid}"><span class="ar" aria-hidden="true">▸</span>${T('studio.build_html.hakchi_preview.hidden_group',{count:String(hid.length)}).replace('<span1>','<span class="small">').replace('</span1>','</span>')}</button></td></tr></tbody><tbody id="${gid}" class="pvhid" hidden>${hid.map(row).join('')}</tbody>`:'')
  +`</table></div>`;
 return h; }
let PV_GROUPS=0;
document.addEventListener('click',e=>{ const b=e.target&&e.target.closest&&e.target.closest('.pvtog'); if(!b) return; const open=b.getAttribute('aria-expanded')!=='true', g=document.getElementById(b.getAttribute('aria-controls'));
 b.setAttribute('aria-expanded',String(open)); if(g) g.hidden=!open; });
function hkEnvLine(env){ const i=env.install||{}, d=env.driver||{}; const wait=!env.rehearsal&&!!env.diag&&env.diag.state!=='ok'&&!env.driver;   /* this computer's checks have not answered yet: never shown as "no" */
 const T=CCSL10N.t, drv=T('studio.build_html.hakchi_status.driver',{state:wait?'checking':d.installed?'installed':d.state==='installer-unavailable'?'needs_hakchi':'not_installed'});   /* four facts, each its own message, separated by the line's dots */
 return `<div class="msg envl">${T('studio.build_html.hakchi_status.hakchi',{state:i.state==='ok'?'verified':i.state==='different-version'?(i.version?'different':'different_unknown'):'not_set_up',version:esc(i.version||'3.9.3')})} · ${drv}${d.simulated?' <span class="small">'+T('studio.build_html.hakchi_status.simulated')+'</span>':''} · ${T('studio.build_html.hakchi_status.hakchi_open',{state:wait?'checking':env.hakchi_running?'yes':'no'})} · ${T('studio.build_html.hakchi_status.console_connected',{state:wait?'checking':env.console_connected?'yes':'no'})}${(!wait&&!d.installed&&d.state==='missing')?` <button class="btn secondary" id="hkDrvBtn" style="margin-left:8px">${T('studio.build_html.hakchi_status.install_usb_driver')}</button>`:''}</div>`; }
function hkWireDriver(){ const b=$('hkDrvBtn'); if(b) b.remove(); }   // Hakchi2 CE's driver installer is never run: Connect Console sets up and repairs the connection
function hkInstallPanel(inst, env){ const T=CCSL10N.t;
 if(inst.state==='different-version'){ hkOpenPanel(T('studio.build_html.hakchi_setup.title'),T('studio.build_html.hakchi_setup.different_subtitle'), `<div class="msg bad">${T('studio.build_html.hakchi_setup.different_body',{version_state:inst.version?'known':'unknown',folder:esc(inst.root||inst.path||''),version:esc(inst.version||'')})}</div>
  <p class="small">${T('studio.build_html.hakchi_setup.different_move')}</p>`+hkEnvLine(env)); hkWireDriver(); return; }
 hkOpenPanel(T('studio.build_html.hakchi_setup.title'),T('studio.build_html.hakchi_setup.missing_subtitle'), `<div class="msg">${T('studio.build_html.hakchi_setup.missing_body',{package_state:inst.package_state==='ok'?'ok':inst.package_problem?'problem':'unavailable',problem:esc(inst.package_problem||'')})}</div>${inst.root_nonempty?`<div class="msg bad">${T('studio.build_html.hakchi_setup.folder_not_empty',{folder:esc(inst.root||'')})}</div>`:''}
  ${hkEnvLine(env)}
  <div class="acts"><span class="small">${T('studio.build_html.hakchi_setup.nothing_changes_console')}</span><span class="sp"></span><button class="btn secondary" id="hkCancel">${T('studio.build_html.hakchi_setup.cancel')}</button><button class="btn hk" id="hkInstall" ${inst.root_nonempty||(inst.package_state&&inst.package_state!=='ok')?'disabled':''}>${T('studio.build_html.hakchi_setup.set_up')}</button></div>`);
 hkWireDriver(); $('hkCancel').onclick=()=>$('hkpanel').classList.remove('open');
 hkSetupGet().then(s=>{ if(s&&s.ok&&s.job&&s.job.state==='running'&&$('hkInstall')){ $('hkInstall').disabled=true; hkSetupWatch(false); } });   // a setup already under way: its progress, never a second one
 $('hkInstall').onclick=async()=>{ const b=$('hkInstall'); b.disabled=true; b.textContent=T('studio.build_html.hakchi_setup.starting'); let r;
  try{ r=await hkPost('/api/install-hakchi',{}); }catch(e){ r={unreachable:true}; }
  if(r.started||r.running||r.timeout||r.unreachable) return hkSetupWatch(!(r.started||r.running));   // no answer: the setup may have started, so its outcome is read, never guessed
  hkSetupShow({ok:true,job:{state:'failed',changed:r.changed===false?false:null,error:r.error||''},install:{}}); }; }
// Set Up Hakchi2 CE runs in Classic Cart Studio's background (one at a time): its stage while it runs, then the outcome together with what is
// on this computer now. "Nothing was changed" is said only when Classic Cart Studio established it.
function hkSetupStage(j){ const s=(j&&j.stage)||'checking'; return s==='extracting'&&j.total?CCSL10N.t('studio.build_html.hakchi_setup.copying_files',{done:String(j.done),total:String(j.total)}):CCSL10N.t('studio.build_html.hakchi_setup.stage',{stage:['checking','verifying','placing','reading'].includes(s)?s:'other'}); }
async function hkSetupGet(){ try{ if(typeof capi==='function') return await capi('/api/install-hakchi/status'); const r=await fetch('/api/install-hakchi/status',{cache:'no-store'}); return await r.json(); }catch(e){ return {ok:false,error:String(e&&e.message||e)}; } }
async function hkSetupWatch(lost){ const t0=Date.now(); let miss=0;
 while(Date.now()-t0<20*60000){ const s=await hkSetupGet();
  if(!s||!s.ok){ if(++miss>=8) break; }   // the answer did not arrive: asked again a few times, then said plainly
  else { miss=0; const j=s.job;
   if(j&&j.state==='running'){ const w=hkSetupStage(j); if($('hkInstall')) $('hkInstall').textContent=w; if($('hkSetupMsg')) $('hkSetupMsg').textContent=w; }
   else if(!(lost&&!j&&(s.install||{}).state!=='ok'&&Date.now()-t0<60000)) return hkSetupShow(s); }   // right after a lost answer the setup may still be starting
  await new Promise(r=>setTimeout(r,1000)); }
 return hkSetupShow(null); }
function hkSetupShow(s){ const T=CCSL10N.t, j=s&&s.job, res=(j&&j.result)||{}, now=(s&&s.install)||{}, set=now.state==='ok'; let kind, head, text='';
 if(set){ kind='ok'; head=T('studio.build_html.hakchi_setup.result_set_up'); }
 else if(!s){ kind='warn'; head=T('studio.build_html.hakchi_setup.result_unconfirmed'); text=T('studio.build_html.hakchi_setup.result_unconfirmed_next'); }
 else if(j&&j.state==='failed'){ kind='bad'; head=j.changed===false?T('studio.build_html.hakchi_setup.result_nothing_changed'):T('studio.build_html.hakchi_setup.result_failed'); text=res.message||j.error||''; }
 else { kind='warn'; head=T('studio.build_html.hakchi_setup.result_not_set_up'); text=T('studio.build_html.hakchi_setup.result_not_finished'); }
 $('hkTitle').textContent=T('studio.build_html.hakchi_setup.title'); $('hkSub').textContent=set?T('studio.build_html.hakchi_setup.ready_subtitle'):(!s?T('studio.build_html.hakchi_setup.unconfirmed_subtitle'):T('studio.build_html.hakchi_setup.failed_subtitle'));
 $('hkBody').innerHTML=`<div class="msg ${kind}"><b>${esc(head)}</b> ${esc(text)}</div>`+(res.env?hkEnvLine(res.env):'')+`<div class="acts"><span class="sp"></span><button class="btn secondary" id="hkDone">${T('studio.build_html.hakchi_setup.close')}</button>${!s?'<button class="btn hk" id="hkRecheck">'+T('studio.build_html.hakchi_setup.check_again')+'</button>':''}${set?'<button class="btn hk" id="hkAgain">'+T('studio.build_html.hakchi_setup.continue')+'</button>':''}</div>`;
 hkWireDriver(); $('hkDone').onclick=()=>$('hkpanel').classList.remove('open');
 if($('hkRecheck')) $('hkRecheck').onclick=()=>{ $('hkBody').innerHTML='<div class="msg" id="hkSetupMsg">'+T('studio.build_html.hakchi_setup.rechecking')+'</div>'; hkSetupWatch(false); };
 if($('hkAgain')) $('hkAgain').onclick=()=>{ $('hkpanel').classList.remove('open'); companionStatus().then(()=>{ hkLabelUpdate(); $('hkBtn').click(); }); }; }
function hkOpenPanel(title, sub, body){ $('hkTitle').textContent=title; $('hkSub').textContent=sub||''; $('hkBody').innerHTML=body; $('hkpanel').classList.add('open'); }
$('hkClose').onclick=()=>$('hkpanel').classList.remove('open'); $('hkpanel').onclick=e=>{ if(e.target.id==='hkpanel') $('hkpanel').classList.remove('open'); };
async function hkPost(path, body){ const r=await fetch(path,{method:'POST',headers:{'Content-Type':'application/json','X-CCS-Token':COMPANION.token},body:JSON.stringify(body),cache:'no-store'}); const j=await r.json().catch(()=>({ok:false,error:'bad response'})); if(!r.ok&&!j.error) j.error='HTTP '+r.status; return j; }
$('hkBtn').onclick=async()=>{
 if(!COMPANION.served){ await companionStatus(); hkOpenPanel('Open in Hakchi — setup needed','', `<div class="msg">This page was opened as a local file, so the browser cannot hand your collection to Hakchi from here. The catalog talks to Hakchi through a small <b>local companion</b> that runs only on this PC (no network, no background service) and serves this same catalog from <code>http://127.0.0.1:8765/</code>.</div>
  <ol><li>Double-click <code>Start-Catalog.cmd</code> in the project folder (<code>tools\\companion\\</code>). It starts the companion and opens the catalog in Edge.</li><li>Use that catalog window from now on; the Open in Hakchi button works there.</li><li>Your selection lives in this browser profile per page origin. To carry the current selection over, click <b>Export JSON</b> here, then <b>Select ▾ Load selection manifest…</b> in the companion catalog.</li></ol>
  <div class="msg ${COMPANION.reachable?'ok':''}">${COMPANION.reachable?'The companion appears to be running now: <a href="http://127.0.0.1:8765/nes-catalog.html">open the companion catalog</a>.':'The companion is not running at the moment.'}</div>
  <div class="small" style="margin-top:8px">Nothing is sent to the console by any of this.</div>`); return; }
 await companionStatus(); hkLabelUpdate();
 if(!COMPANION.ok){ hkOpenPanel('Open in Hakchi — companion unavailable','', `<div class="msg bad">The companion that served this page is not responding. Restart it with <code>Start-Catalog.cmd</code> and reload this page.</div>`); return; }
 const info=COMPANION.info; const inst=info.install||{state:info.hakchi_found?'ok':'missing',path:info.hakchi_path,root:info.hakchi_root};
 if(inst.state!=='ok'){ hkInstallPanel(inst, info); return; }
 if(!(await confirmExportWarnings())) return;
 const m=buildManifest();
 hkOpenPanel('Open in Hakchi — preview',`${m.count} selected`, `<div class="msg">Validating the collection against the factory inventory and the game file store…</div>`);
 const pv=await hkPost('/api/preview',{manifest:m});
 if(!pv.ok){ $('hkBody').innerHTML=`<div class="msg bad">${esc(pv.error||'validation failed')}</div>`+(pv.preview?renderPreview(pv.preview):''); return; }
 const can=pv.preview.can_apply; const env=pv.env||{};
 $('hkSub').textContent=`${m.count} selected · manifest saved as ${esc(pv.manifest_file||'')}`;
 $('hkBody').innerHTML=renderPreview(pv.preview)+hkEnvLine(env)+`<div class="msg ${can?'':'bad'}">${env.rehearsal?'<b>Rehearsal mode:</b> this companion is pointed at a disposable copy of the Hakchi tree.<br>':''}${env.hakchi_running&&!env.rehearsal?'<b>Hakchi is currently open.</b> Close it first — the companion never edits Hakchi\'s configuration while Hakchi is running and never closes it for you.<br>':''}${env.console_connected&&!env.rehearsal?'<b>The console is connected over USB.</b> Disconnect it first — the companion refuses to open Hakchi with the console attached so that nothing can be written to it.<br>':''}${can?`Applying will: back up Hakchi\'s PC-side configuration (SHA-256 recorded), set the NES original-game selection to exactly the ${pv.preview.summary.factory_visible} selected factory games, prepare ${pv.preview.summary.to_prepare} additional game file(s) into Hakchi\'s games library (reusing ${pv.preview.summary.reused} already prepared), uncheck entries no longer selected, verify the result, then open Hakchi for your review. <b>Nothing is sent to the console.</b>`:'Resolve the problems above, then try again.'}</div>
  <div class="acts"><span class="small">Manifest: <code>${esc(pv.manifest_file||'')}</code></span><span class="sp"></span><button class="btn secondary" id="hkCancel">Cancel</button><button class="btn hk" id="hkApply" ${can&&(env.rehearsal||(!env.hakchi_running&&!env.console_connected))?'':'disabled'}>Stage in Hakchi and open it</button></div>`;
 $('hkCancel').onclick=()=>$('hkpanel').classList.remove('open'); hkWireDriver();
 $('hkApply').onclick=async()=>{ $('hkApply').disabled=true; $('hkApply').textContent='Staging…'; const res=await hkPost('/api/apply',{manifest:m,manifest_file:pv.manifest_file});
  const r=res.result||{}; const ver=r.verification||{}; const okAll=res.ok&&ver.match===true;
  $('hkTitle').textContent=res.ok?'Open in Hakchi — staged for review':'Open in Hakchi — not applied'; $('hkSub').textContent=r.run_id?`run ${r.run_id}`:'';
  $('hkBody').innerHTML=(r.preview?renderPreview(r.preview):'')+`<div class="msg ${okAll?'ok':'bad'}"><b>${esc(res.ok?(okAll?'Staged and verified.':'Staged, but verification did not fully match.'):'Nothing was changed.')}</b> ${esc(res.error||r.message||'')}<br>
   Factory games enabled in Hakchi: <b>${ver.factory_enabled_count??'?'}</b> (manifest ${ver.factory_expected_count??'?'}) · additional games checked: <b>${ver.custom_checked_count??'?'}</b> (manifest ${ver.custom_expected_count??'?'}) · prepared now: ${r.prepared??0} · reused: ${r.reused??0} · unchecked (no longer selected): ${r.unchecked??0}<br>
   PC-side configuration match: <b>${ver.match===true?'yes':ver.match===false?'NO':'unverified'}</b>${ver.mismatches&&ver.mismatches.length?' — '+esc(ver.mismatches.join('; ')):''}<br>
   Hakchi launched: <b>${r.launched?'yes (PID '+r.hakchi_pid+')':'no'}</b> · Hakchi window game list: <b>${esc(r.ui_verification||'unverified')}</b><br>
   Rollback snapshot: <code>${esc(r.backup_dir||'none')}</code>${r.rolled_back?'<br><b>The previous configuration was restored.</b>':''}<br>
   <span class="small">Nothing was sent to the console. Review the collection in Hakchi2 CE before you sync.</span></div>
   <div class="acts"><span class="sp"></span><button class="btn secondary" id="hkDone">Close</button></div>`; $('hkDone').onclick=()=>$('hkpanel').classList.remove('open'); };
};
{ const g=$('gen'), b=g.previousSibling, a=g.nextSibling, w=CCSL10N.t('studio.build_html.footer.catalog_library',{date:'',count:'0',titles:'0'}).split(/<span1>[\s\S]*?<\/span1>/);   // the words the page starts with around the empty span (build_html.py): the whole sentence goes into the span
 if(w.length===2){ if(b&&b.nodeType===3&&b.nodeValue.endsWith(w[0])) b.nodeValue=b.nodeValue.slice(0,b.nodeValue.length-w[0].length); if(a&&a.nodeType===3&&a.nodeValue.startsWith(w[1])) a.nodeValue=a.nodeValue.slice(w[1].length); }
 g.textContent=CCSL10N.t(DATA.lib_counts?'studio.build_html.footer.catalog_library':'studio.build_html.footer.catalog',{date:String(DATA.generated||'').slice(0,10),count:DATA.games.length,titles:DATA.lib_counts?DATA.lib_counts.titles:0}).replace(/<\/?span1>/g,''); }
{ const p=$('heroGames').parentNode; p.innerHTML='<span class="led"></span>'+CCSL10N.t('studio.build_html.hero.games_in_catalog',{count:DATA.games.length}).replace('<b1>','<b id="heroGames">').replace('</b1>','</b>'); }
// keep the sticky table header just below the sticky toolbar
const tb=$('stickyHead'); const setTb=()=>{ document.documentElement.style.setProperty('--tb-h',(getComputedStyle(tb).position==='sticky'?tb.offsetHeight:$('toolbar').offsetHeight)+'px'); if(window.VL&&VL.items.length) vlSchedule(); }; if(window.ResizeObserver){ const ro=new ResizeObserver(setTb); ro.observe(tb); ro.observe($('toolbar')); } setTb(); addEventListener('resize',setTb);
// ---- collapsible tools section: search, filters, view, stats, connection, alphabet strip and storage fold away; Help, My Collection, Save / Load, Tray and Install stay.
//      Narrow screens: collapsed until opened. Wide screens: open at the top of the page, collapsed automatically once the reader scrolls into the list; a click pins the choice until the page is scrolled back to the top.
const FOLD={auto:false,pinned:true,cramped:false,narrow:()=>FOLD.cramped||matchMedia('(max-width:640px)').matches};   // pinned = the reader opened it: stays open until the reader closes it
function foldOpen(){ return !$('toolsFold').classList.contains('collapsed'); }
function setFold(open){ if(foldOpen()===!!open) return; $('toolsFold').classList.toggle('collapsed',!open); $('foldBtn').setAttribute('aria-expanded',String(open)); $('foldBtn').classList.toggle('on',open); setTb(); }
function foldAuto(){ if(!FOLD.auto||FOLD.pinned) return; setFold(FOLD.narrow()?false:scrollY<=120); }
function foldForJump(){ if(FOLD.auto&&!FOLD.pinned&&!FOLD.narrow()) setFold(false); }
function foldBadge(n){ const b=$('foldBadge'); if(!b) return; b.textContent=n; b.hidden=!n; }
// Does the tools row (search … connection pill) fit on ONE line at the current width? Measured, not guessed: the row is laid out
// unwrapped (invisibly when the section is collapsed) and compared with the space it has. If it would need a second line the section
// is "cramped": it collapses at once, and when opened it uses the stacked grid (search / three controls / stats + connection) so
// nothing is ever left scattered across two half-filled lines.
// The row's own items count, not an open menu's: a menu that opens out of the row is not something the row has to make room for (measured by
// its scroll width, an open View menu made the row "not fit" and the row moved under the menu).
function foldFits(){ const f=$('toolsFold'), r=f.querySelector('.row.tools'); const was=f.className; f.className='toolsfold measuring';
  const box=r.getBoundingClientRect(), cs=getComputedStyle(r), end=box.right-(parseFloat(cs.paddingRight)||0)-(parseFloat(cs.borderRightWidth)||0);
  const right=[...r.children].filter(e=>e.offsetParent!==null&&!/^(absolute|fixed)$/.test(getComputedStyle(e).position)).reduce((m,e)=>Math.max(m,e.getBoundingClientRect().right),box.left);
  const fits=right<=end+1; const split=!chipsFit(); f.className=was; $('subRow').classList.toggle('split',split); return fits; }
// Active-filter chips and the letter strip share one line only when both fit at their natural widths (measured in the same invisible pass).
// The collection's counts open the same line, so they count too (at their own one-line width); a part that is not shown counts nothing.
function chipsFit(){ const sub=$('subRow'), L=$('letters'), C=$('chips'), S=$('stats'); if(!C||C.hidden) return true; const nat=el=>{ if(!el||el.offsetParent===null) return 0; const g=parseFloat(getComputedStyle(el).columnGap)||0; const k=[...el.children].filter(c=>c.offsetParent!==null); return k.reduce((a,c)=>a+c.offsetWidth,0)+g*Math.max(0,k.length-1); };
  const gap=parseFloat(getComputedStyle(sub).columnGap)||0, sw=S&&S.offsetParent!==null&&S.offsetWidth?S.offsetWidth+gap:0; return sw+nat(L)+gap+nat(C)<=sub.clientWidth-1; }
function foldMeasure(){ const cramped=!foldFits(); if(cramped===FOLD.cramped) return; FOLD.cramped=cramped; $('toolsFold').classList.toggle('stack',cramped);
  if(FOLD.pinned) return;   /* opened by the reader: only the layout (stacked or one line) changes, never the open state */
  FOLD.auto=true; if(cramped) setFold(false); else foldAuto(); }
$('foldBtn').onclick=()=>{ FOLD.auto=false; setFold(!foldOpen()); FOLD.pinned=foldOpen(); if(foldOpen()&&!FOLD.narrow()){ const q=$('q'); if(q&&scrollY<=120) q.focus({preventScroll:true}); } };
addEventListener('scroll',()=>{ if(!FOLD.auto&&!FOLD.pinned&&scrollY<=10) FOLD.auto=true; foldAuto(); },{passive:true});
// top bar: centered lines whenever it wraps (measured)
function barMeasure(){ const bar=$('toolbar').querySelector('.row.bar'); const items=[...bar.querySelectorAll(':scope>*, :scope>.actions>*, :scope>.actions>.pair>*')].filter(e=>e.offsetParent&&getComputedStyle(e).display!=='none'&&e.tagName!=='SPAN'); if(items.length<2) return;
  const tops=items.map(e=>e.getBoundingClientRect().top); bar.classList.toggle('wrapped',Math.max(...tops)-Math.min(...tops)>4); }
// toolbar: search and its controls on the left, Preview · My Collections · Studio on the right, on one line when both fit at their natural
// widths; otherwise the buttons take the first line and the search line the second, both from the left (measured, not guessed). On two
// lines both have one width (--tbspan): the buttons' natural width, or the search line's when that needs more (its search box at least
// 200 px), never more than the toolbar; the search box takes what its line has left, so both lines end at the same right edge. Widths are
// measured to the fraction of a pixel and the shared width rounded up: rounded-down whole pixels left the buttons' line a fraction too
// narrow, and its last buttons moved to a second row
function tbLayout(){ const t=$('toolbar'); if(matchMedia('(max-width:640px)').matches){ t.classList.remove('tb-two'); return; }
  const inn=t.querySelector('.in'), bar=t.querySelector('.row.bar'), tools=$('toolsFold').querySelector('.row.tools'), cs=getComputedStyle(inn);
  const nat=(row,extra)=>{ const k=[...row.children].filter(e=>e.offsetParent&&!(e.type==='search')); const g=parseFloat(getComputedStyle(row).columnGap)||8; return k.reduce((a,e)=>a+e.getBoundingClientRect().width,0)+g*Math.max(0,k.length-1+(extra?1:0))+(extra||0); };
  const barW=nat(bar,0), toolsW=nat(tools,260), pl=parseFloat(cs.paddingLeft)||0, pr=parseFloat(cs.paddingRight)||0;   /* 260: the search box's comfortable width */
  const two=toolsW+barW+24>inn.clientWidth-pl-pr; t.classList.toggle('tb-two',two);
  const avail=inn.clientWidth-pl-pr, span=Math.min(avail, Math.max(barW, nat(tools,200))); t.classList.toggle('tb-span',two);   /* both lines share one width (buttons that need more wrap within it) */
  inn.style.setProperty('--tbspan',Math.ceil(span)+'px');
  inn.style.setProperty('--barw',(two?0:Math.ceil(barW)+16)+'px'); inn.style.setProperty('--tbpt',(parseFloat(cs.paddingTop)||0)+'px'); inn.style.setProperty('--tbpr',pr+'px'); }
// the header's walkers: their lane runs from the wordmark to the download button (measured); the whole width when the header stacks
function heroLane(){ const p=document.querySelector('.hero .parade'), lk=document.querySelector('.hero .lockup'), dl=$('dlApp'); if(!p||!lk) return;
  const r=p.getBoundingClientRect(), stacked=matchMedia('(max-width:640px)').matches, d=dl&&dl.offsetParent?dl.getBoundingClientRect():null;
  p.style.setProperty('--pl',(stacked?0:Math.max(0,Math.round(lk.getBoundingClientRect().right-r.left+28)))+'px');
  p.style.setProperty('--pr',(stacked?0:Math.max(0,Math.round(r.right-(d?d.left:r.right-20)+28)))+'px');
  /* one endless line (never a break or a reset): copies of the cast fill the lane and one more, and the line moves by exactly
     one copy's width per cycle, so the end of a cycle looks exactly like its start at every lane width */
  const cast=p.querySelector('.cast'), lane=p.querySelector('.lane'); if(!cast||!lane) return;
  if(!cast.querySelector('.set')){ const s=document.createElement('span'); s.className='set'; s.append(...cast.childNodes); cast.append(s); }
  const sets=cast.querySelectorAll('.set'), w=sets[0].getBoundingClientRect().width; if(!w) return;
  const need=Math.ceil(lane.clientWidth/w)+1;
  for(let i=sets.length;i<need;i++){ const c=sets[0].cloneNode(true); c.setAttribute('aria-hidden','true'); cast.append(c); }
  for(let i=sets.length-1;i>=need;i--) sets[i].remove();
  cast.style.setProperty('--from',(-w).toFixed(2)+'px'); cast.style.setProperty('--dur',Math.max(8,w/34).toFixed(1)+'s'); }   /* about 34 px a second at every width */
window.heroLane=heroLane; if(document.fonts&&document.fonts.ready) document.fonts.ready.then(heroLane); addEventListener('load',heroLane);
// after the toolbar is laid out again (a new width, new words), a menu that is open is fitted into the window again (studio.js menuFit)
let foldRaf=0; const foldOnResize=()=>{ if(foldRaf) return; foldRaf=requestAnimationFrame(()=>{ foldRaf=0; tbLayout(); heroLane(); barMeasure(); foldMeasure(); foldAuto(); setTb();
  if(typeof menuFit==='function') document.querySelectorAll('#toolbar .menu').forEach(m=>{ if(!m.hidden) menuFit(m); }); }); }; window.foldKick=foldOnResize;
addEventListener('resize',foldOnResize); if(window.ResizeObserver) new ResizeObserver(foldOnResize).observe($('toolbar'));
// window resize: pause the decorative animations and transitions while the edge is being dragged; re-lay the list out once the size settles
let rzT=0, rzPin=null; addEventListener('resize',()=>{ if(!rzT) rzPin=scrollY<1?null:VL.pin;   /* the first game on screen before this resize (a rotation): later paints must not replace it */
 document.documentElement.classList.add('resizing'); clearTimeout(rzT); rzT=setTimeout(()=>{ rzT=0; document.documentElement.classList.remove('resizing'); if(VL.items.length){ vlReflow(false); vlRestore(rzPin); } rzPin=null; },140); });
$('foldHide').onclick=()=>{ FOLD.auto=false; FOLD.pinned=false; setFold(false); $('foldBtn').focus({preventScroll:true}); };
if(window.MutationObserver) new MutationObserver(foldOnResize).observe($('toolsFold').querySelector('.row.tools'),{childList:true,characterData:true,subtree:true,attributes:true,attributeFilter:['hidden','class']});
if(window.MutationObserver) new MutationObserver(foldOnResize).observe($('chips'),{childList:true,subtree:true,attributes:true,attributeFilter:['hidden']});
// the buttons' own words change their width (the open collection's name, a button's label): measured again then, and once the fonts are in
if(window.MutationObserver) new MutationObserver(foldOnResize).observe($('toolbar').querySelector('.row.bar'),{childList:true,characterData:true,subtree:true,attributes:true,attributeFilter:['hidden']});
if(document.fonts&&document.fonts.ready) document.fonts.ready.then(foldOnResize);
tbLayout(); heroLane(); requestAnimationFrame(heroLane); barMeasure(); FOLD.cramped=!foldFits(); $('toolsFold').classList.toggle('stack',FOLD.cramped); foldAuto();
__STUDIO_JS__
render();
</script></body></html>"""

# ---- menus: one row anatomy (icon box, label, optional one-line detail, optional trail) shared with studio.js miHtml(); the library
#      actions are ONE list rendered as the desktop Select menu (ids, real handlers) and the phone ⋯ menu (proxies that click them) ----
def _wrench() -> str:
    """CCS Console Workbench's own wrench (tools/publish/make_icon.py: workbench-20.png, and workbench-40.png for 2x displays), as an inline
    picture for the Console Workbench button and its Studio-menu entry"""
    import base64
    a = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "publish", "assets")
    b20, b40 = (base64.b64encode(open(os.path.join(a, f"workbench-{n}.png"), "rb").read()).decode() for n in (20, 40))
    return (f'<img class="wbmark" alt="" width="20" height="20" src="data:image/png;base64,{b20}" '
            f'srcset="data:image/png;base64,{b20} 1x, data:image/png;base64,{b40} 2x">')
def _mi(id_="", ic="", label="", sub="", cls="", attrs="", trail="", hidden=False, role="menuitem"):
    return ('<button type="button"' + (f' id="{id_}"' if id_ else "") + f' class="mi{" " + cls if cls else ""}" role="{role}"' + (f" {attrs}" if attrs else "") + (" hidden" if hidden else "") + ">"
            + f'<span class="mic" aria-hidden="true">{ic}</span><span class="mtx"><b>{label}</b>' + "</span>"
            + (f'<span class="mtr" aria-hidden="true">{trail}</span>' if trail else "") + "</button>")
def _mhead(badge, title, sub="", sub_id="", close="Close menu"):   # the menu's name only (a counted span some code updates stays, hidden)
    return (f'<div class="mhead"><span class="mbadge" aria-hidden="true">{badge}</span><div class="mht"><b>{title}</b>' + (f'<span id="{sub_id}" hidden></span>' if sub_id else "") + '</div>'
            f'<button type="button" class="mclose" aria-label="{close}" title="{_ta("studio.build_html.menu.close_tooltip")}">✕</button></div>')
CART_ICON = '<img class="px" src="brand/ccs/icon-cartridge.png" alt="" width="24" height="24" onerror="this.remove()">'
M_COLL = ('<div class="menu wide" id="collMenu" role="menu" aria-label="{{a:studio.build_html.menu.coll.label}}" hidden>' + _mhead(CART_ICON, "{{t:studio.build_html.menu.coll.label}}", "", "csTotal", "{{a:studio.build_html.menu.coll.close}}")
    + '<div class="mcard" id="collCard" hidden><span class="mic" aria-hidden="true">🎮</span><div class="mct"><b id="collNameHead"></b><span class="mmeta"><span id="collGames">{{t:studio.build_html.menu.coll.games}}</span><span class="stt" id="collStatus"><i></i>{{t:studio.build_html.menu.coll.status_new}}</span></span></div><span class="mstate">{{t:studio.build_html.menu.coll.open_state}}</span></div>'
    + '<div class="mlabel" id="csSwitchL">{{t:studio.build_html.menu.coll.open_heading}}</div><div class="mlist mtree" id="csQuick" role="group" aria-labelledby="csSwitchL"></div>'
    # choosing a collection, then making or managing one; the open collection's own actions; its games and HOME; its backups; the
    # connected console (Windows app); moving to the other platform last. Each group is a short gray heading; a group without rows hides
    + _mi("mNew", "", "{{t:studio.build_html.menu.coll.new}}") + _mi("mManage", "", "{{t:studio.build_html.menu.coll.manage}}")
    + '<div class="sep" id="csCurSep"></div><div class="mlabel" id="csCurL">{{t:studio.build_html.menu.coll.current_heading}}</div>'
    + _mi("mRename", "", "{{t:studio.build_html.menu.coll.rename}}") + _mi("mDup", "", "{{t:studio.build_html.menu.coll.duplicate}}") + _mi("mDel", "", "{{t:studio.build_html.menu.coll.remove}}", cls="danger")
    + '<div class="sep"></div><div class="mlabel">{{t:studio.build_html.menu.coll.games_heading}}</div>'
    + _mi("mIncluded", "", "{{t:studio.build_html.menu.coll.included_games}}") + _mi("mLoadLocal", "", "{{t:studio.build_html.menu.coll.import_local}}", hidden=True) + _mi("mHomeSet", "", "{{t:studio.build_html.menu.coll.home_settings}}")
    + '<div class="sep"></div><div class="mlabel">{{t:studio.build_html.menu.coll.backup_heading}}</div>'
    + _mi("mShare", "", "{{t:studio.build_html.menu.coll.back_up}}") + _mi("mImport", "", "{{t:studio.build_html.menu.coll.restore}}") + _mi("mRestore", "", "{{t:studio.build_html.menu.coll.earlier_version}}")
    + '<div class="sep" id="mConSep" hidden></div><div class="mlabel" id="mConL" hidden>{{t:studio.build_html.menu.coll.console_heading}}</div>'
    + _mi("mConsoleView", "", "{{t:studio.build_html.menu.coll.view_console}}", hidden=True)
    + '<div class="sep" id="mDesktopSep"></div>' + _mi("mDesktop", "", "{{t:studio.build_html.menu.coll.windows_app}}", hidden=True)
    + _mi("mToWeb", "", "{{t:studio.build_html.menu.coll.to_website}}", hidden=True) + "</div>")
def _mgrp(gid, heading, *rows):
    """one group of a menu: a quiet divider, its short gray heading and its rows. A group whose rows are all hidden hides whole, heading
    and divider with it (studio.js menuGroups follows rows shown or hidden later); one that starts with every row hidden starts hidden"""
    shut = all(r.split(">", 1)[0].endswith(" hidden") for r in rows)   # each row's opening tag (_mi)
    return (f'<div class="mgrp" id="{gid}" role="group" aria-labelledby="{gid}L"' + (" hidden" if shut else "") + '><div class="sep"></div>'
            + f'<div class="mlabel" id="{gid}L">{heading}</div>' + "".join(rows) + "</div>")
# the Studio menu: Home, then short groups like My Collections' (text rows, gray headings, a quiet divider between groups): the console and
# play on PC (Windows app); backups and game saves; the app and its updates; help and information; the shop last. Rows the window cannot
# use are hidden by their own code (console-backup.js, play.js, pwa.js, update.js, navigation.js), and a group with none left hides
M_APP = ('<div class="menu wide" id="appMenu" role="menu" aria-label="{{a:studio.build_html.menu.app.label}}" hidden>' + _mhead('<img src="icon-192.png" alt="" width="26" height="26" onerror="this.remove()">', "{{t:studio.build_html.menu.app.title}}", close="{{a:studio.build_html.menu.app.close}}")
    + _mi("mGoHome", "", "{{t:studio.build_html.menu.app.home}}")
    + _mgrp("mgConsole", "{{t:studio.build_html.menu.app.console_heading}}",
            _mi("mConsoles", "", "{{t:studio.build_html.menu.app.manage_consoles}}", hidden=True), _mi("mConsoleBackup", _wrench(), "{{t:studio.build_html.menu.app.workbench}}", hidden=True),
            _mi("mPlaySet", "", "{{t:studio.build_html.menu.app.play_settings}}", hidden=True))
    + _mgrp("mgBackups", "{{t:studio.build_html.menu.app.backups_heading}}",
            _mi("mBackupAll", "", "{{t:studio.build_html.menu.app.back_up_all}}"), _mi("sdImport", "", "{{t:studio.build_html.menu.app.restore}}"),
            _mi("mSavesOut", "", "{{t:studio.build_html.menu.app.export_saves}}"), _mi("mSavesIn", "", "{{t:studio.build_html.menu.app.import_saves}}"), _mi("mSavesKept", "", "{{t:studio.build_html.menu.app.replaced_saves}}"))
    + _mgrp("mgApp", "{{t:studio.build_html.menu.app.app_heading}}",
            _mi("mInstall", "", "{{t:studio.build_html.menu.app.install_web_app}}", hidden=True), _mi("mUpdate", "", "{{t:studio.build_html.menu.app.update_ready}}", hidden=True),
            _mi("mUpdChk", "", "{{t:studio.build_html.menu.app.check_updates}}", hidden=True), _mi("mUpdAuto", "", "{{t:studio.build_html.menu.app.check_updates_auto}}", hidden=True, role="menuitemcheckbox"))
    + _mgrp("mgHelp", "{{t:studio.build_html.menu.app.help_heading}}",
            _mi("howBtn", "", "{{t:studio.build_html.menu.app.help}}"), _mi("mDevs", "", "{{t:studio.build_html.menu.app.homebrew}}"), _mi("mCredits", "", "{{t:studio.build_html.menu.app.credits}}"),
            _mi("mLegal", "", "{{t:studio.build_html.menu.app.legal}}"), _mi("mUsage", "", "{{t:studio.build_html.menu.app.usage}}"))
    + _mgrp("mgShop", "{{t:studio.build_html.menu.app.shop_heading}}",
            _mi("mMerch", "", "{{t:studio.build_html.menu.app.merch}}", trail="↗"), _mi("mStore", "", "{{t:studio.build_html.menu.app.store}}", hidden=True, trail="↗")) + "</div>")
# (group, id, icon, label, where: both | phone, class)
LIB_ACTIONS = [("view", "favView", "⭐", "{{t:studio.build_html.menu.view.show_favorites}}", "both", "fav"), ("view", "vToggle", "▦", "{{t:studio.build_html.menu.view.grid_view}}", "phone", ""),
    ("view", "hvPref", "🖼️", "{{t:studio.build_html.menu.view.hover_previews}}", "desktop", "check"), ("own", "catBtn", "🔎", "{{t:studio.build_html.menu.view.catalog}}", "phone", "")]
def _lib_menu(phone):
    out, grp = [], None
    for g, id_, ic, label, where, cls in LIB_ACTIONS:
        if where == "phone" and not phone: continue
        if where == "desktop" and phone: continue
        if g != grp:
            out.append({"view": '<div class="mlabel">{{t:studio.build_html.menu.view.section}}</div>'}.get(g, '<div class="sep"></div>')); grp = g
        attrs = ('data-view="toggle"' if id_ == "vToggle" else f'data-proxy="{id_}"') if phone else ""
        out.append(_mi("" if phone else id_, ic, label, cls="" if cls == "check" else cls, attrs=(attrs + ' aria-checked="true"').strip() if cls == "check" else attrs, role="menuitemcheckbox" if cls == "check" else "menuitem"))
    mid = "moreMenu" if phone else "selectMenu"
    return (f'<div class="menu wide" id="{mid}" role="menu" aria-label="{_ta("studio.build_html.menu.view.label")}" hidden>' + _mhead("👁️", "{{t:studio.build_html.menu.view.label}}", close="{{a:studio.build_html.menu.view.close}}")
            + "".join(out) + "</div>")
# the first line of the footer's small print: Classic Cart Studio's publisher and copyright holder (its name opens Rance9.com in a new page)
COPYRIGHT = '<span class="copyright">{{t:studio.build_html.footer.copyright}}</span>'
TEMPLATE = TEMPLATE.replace("__COPYRIGHT__", COPYRIGHT).replace("__M_COLL__", M_COLL).replace("__M_APP__", M_APP).replace("__M_MORE__", _lib_menu(True)).replace("__M_SELECT__", _lib_menu(False))
TEMPLATE = _fill_page(TEMPLATE)   # the page's words from the message contract (above): every token outside the page script, once

LEGAL_PRIVATE =TEMPLATE[TEMPLATE.index('<p class="legal">'):TEMPLATE.index("</p></div></footer>") + len("</p></div></footer>")]
LEGAL_PUBLIC = _fill('<p class="legal">' + COPYRIGHT + DISCLAIMER + ' {{t:studio.build_html.footer.legal_public}} {{t:studio.build_html.footer.catalog_library}}</p></div></footer>')

L10N_BEGIN, L10N_END = "/* ccs-l10n:begin */", "/* ccs-l10n:end */"
def lift_messages(page: str) -> str:
    """every part's message block (tools/l10n/generate.py writes one into each studio/*.js file that shows messages) moves up beside the
    first one (page-messages.js, the first thing in the page script), so all of the page's messages are registered before any of its
    code runs: a part may call another part's function while the page loads. Each block only adds messages to the shared registry."""
    first = page.find(L10N_BEGIN)
    if first < 0: return page
    at = page.find(L10N_END, first) + len(L10N_END); out, moved, pos = [], [], at
    while True:
        a = page.find(L10N_BEGIN, pos)
        if a < 0: break
        b = page.find(L10N_END, a)
        if b < 0: raise SystemExit("a message block in the page has no end marker")
        out.append(page[pos:a + len(L10N_BEGIN)] + "\n"); moved.append(page[a + len(L10N_BEGIN):b].strip("\n")); pos = b
    out.append(page[pos:])
    return page[:at] + "".join("\n" + m for m in moved if m) + "".join(out)

DOCK_W = 440   # width of the docked My Collection panel (keep in sync with --dockw in the CSS)
DOCK_SKIP = (".hero", "#hero", ".parade", ".hardware", ".stickyhead", "#tray", "body.dock", "#guide", "#tech", "#hkpanel", "#details", "#filters", ".modal", ".tvmodal", ".tvbox", ".tvhd", ".tvt", ".tvmain", ".tvstage", ".tvpad", ".tvside", ".tvtools", "#verpop", "#glb", "#tip", "#hover", ".toast", "#collm")

def dock_twins(css: str) -> str:
    """Mirror every width media query for the docked state: the content beside the panel is laid out at (viewport - DOCK_W),
    so each rule gets a twin whose width thresholds are shifted by DOCK_W, gated to viewports of 1000 px and more (where the
    panel docks) and scoped to body.dock. Hero, parade, sticky header, tray and the viewport-fixed overlays are skipped."""
    out = []; i = 0; head = re.compile(r'@media([^{]*)\{')
    while True:
        m = head.search(css, i)
        if not m: break
        depth = 1; j = m.end()
        while depth and j < len(css):
            depth += {'{': 1, '}': -1}.get(css[j], 0); j += 1
        body = css[m.end(): j - 1]; q = m.group(1).strip(); i = j
        if "width" not in q: continue
        q2 = re.sub(r'\((max|min)-width:\s*(\d+)px\)', lambda w: f"({w.group(1)}-width:{int(w.group(2)) + DOCK_W}px)", q)
        rules = []
        for r in re.finditer(r'([^{}]+)\{([^{}]*)\}', body):
            sels = [s.strip() for s in r.group(1).split(',')]
            if any('@' in s or '{' in s for s in sels): continue
            keep = [s for s in sels if s and not s.startswith(DOCK_SKIP)]
            if not keep: continue
            keep = ["body.dock" + s[4:] if s.startswith("body") else ("body.dock " + s if not s.startswith("html") else s) for s in keep]
            rules.append(",".join(keep) + "{" + r.group(2).strip() + "}")
        if rules: out.append(f"@media (min-width:1000px) and {q2}{{" + "".join(rules) + "}")
    # the plain stylesheet overrides its narrow-screen overflow rules (hidden / auto on main, #listView, .tablewrap) with a later
    # unconditional clip rule; the body.dock twins outrank that rule, so the override is restated for the docked state (those
    # containers must never become scroll containers: that detaches the sticky table header)
    out.append("@media (min-width:1000px){body.dock main,body.dock #listView,body.dock .tablewrap{overflow-x:clip}}")
    return "\n/* docked My Collection: the responsive rules mirrored for the width beside the panel (generated) */\n" + "\n".join(out) + "\n"

def sprite(folder: str, stem: str, scale: int, index: dict, cls: str = "", title: str = "", loading: str = "lazy") -> str:
    f = index.get((folder, stem + ".png"))
    if not f: raise SystemExit(f"missing artwork: brand/{folder}/{stem}.png")   # never a silently missing picture
    walk = f' data-walk="brand/{folder}/{f["walk"]}"' if f.get("walk") else ""   # a character's second walking frame (cast.js)
    return f'<img class="px {cls}" src="brand/{folder}/{stem}.png"{walk} width="{f["w"]*scale}" height="{f["h"]*scale}" style="width:{f["w"]*scale}px;height:{f["h"]*scale}px" alt="" title="{title}" loading="{loading}">'

def _home_scenes() -> str:
    """the shared scene definition the page's HOME uses (only what the browser needs: the rule and each scene's image and lettering box)"""
    d = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "site-data", "art", "scenes", "index.json"), encoding="utf-8"))
    return json.dumps({"fallback": d["fallback"], "genres": d["genres"], "scenes": {k: {"file": v["file"], "title": v.get("title")} for k, v in d["scenes"].items()}}, separators=(",", ":")).replace("</", "<" + chr(92) + "/")

def _startup_images() -> str:
    """the five supplied console startup pictures as the page shows them (their manifest, tools/publish/assets/startup/startup-images.json):
    each one's id, name and preview file (served from brand/startup/). The ids stay the five every format names; a picture's name and
    files change with its manifest, never here"""
    d = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "publish", "assets", "startup", "startup-images.json"), encoding="utf-8"))
    return json.dumps([{"id": i["id"], "name": i["name"], "thumb": i["thumb"]["file"]} for i in d["images"]], separators=(",", ":"), ensure_ascii=False).replace("</", "<" + chr(92) + "/")

def _storage_model():
    """the shared storage accounting specification (tools/platform/ccs-storage-spec.json, which tools/companion/console_engine/storage_model.py
    carries byte for byte and the installation plan uses), loaded by path"""
    import importlib.util
    spec = importlib.util.spec_from_file_location("ccs_storage_model", os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "companion", "console_engine", "storage_model.py"))
    m = importlib.util.module_from_spec(spec); spec.loader.exec_module(m); return m.SPEC

def _platform_registry() -> str:
    """the platform registry (tools/platform/ccs-platform-registry.json) as one JS string literal: platform-ids.js parses it
    on every call, so the page reads exactly the file the C# engine embeds and the Windows app's backend carries"""
    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "platform", "ccs-platform-registry.json"), encoding="utf-8", newline="") as f: text = f.read()
    return json.dumps(text).replace("</", "<\\/")

def _glossary() -> str:
    """the shared glossary (studio/glossary.json: the words and explanations CCS Console Workbench carries too) for glossary.js"""
    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "studio", "glossary.json"), encoding="utf-8") as f: g = json.load(f)
    if g.get("schema") != "ccs-glossary/1": raise SystemExit("studio/glossary.json is not a ccs-glossary/1 file")
    return json.dumps({"terms": g["terms"]}, separators=(",", ":"), ensure_ascii=False).replace("</", "<\\/")

def _region_rule() -> str:
    """the shared region rule (regions.py) for discover.js: its region groups and the region names of each named group"""
    import regions as rg
    return json.dumps({"groups": list(rg.REGION_GROUPS), "usa": sorted(rg.USA), "europe": sorted(rg.EUROPE), "japan": sorted(rg.JAPAN)}, separators=(",", ":"))

def _included_data() -> str:
    """the Included Games list (site-data/included/index.json, ccs-included/2) for the page: each approved build's identity, credits, edition,
    links and grant, and the known builds (recognized, not hosted); the license texts stay in the file the site serves"""
    p = os.path.join(SRC, "included", "index.json")
    if not os.path.exists(p): return "null"
    d = json.load(open(p, encoding="utf-8"))
    keep = lambda g: {k: v for k, v in g.items() if k not in ("license_text", "original_archive")}
    out = {"schema": d.get("schema"), "games": [keep(g) for g in d.get("games") or []], "known_builds": [keep(g) for g in d.get("known_builds") or []]}
    return json.dumps(out, separators=(",", ":"), ensure_ascii=False).replace("</", "<\\/")

# an Included Game's controller needs ("input" in site-data/included/index.json): taken only from its author's own published information,
# each fact cited (evidence: a public http(s) source), in the catalog's own terms (input_requirements.py); a game without a record stays
# "not known" (never assumed playable)
INCLUDED_INPUT = {"primary": str, "modes": list, "min_controllers": int, "special_accessory": str, "accessory_requirement": ("none", "optional", "mode-specific", "required"),
                  "standard_controller_playable": ("true", "partial", "false"), "nes_classic_support": ("supported", "partial", "unverified", "unsupported"),
                  "level": ("none", "info", "optional", "partial", "required"), "notes": str, "evidence": list}

def _included_input(g: dict) -> dict:
    """one Included Game's "input" record as the page's input_* fields ({} when it has none); a record that is incomplete, uses other
    terms or cites nothing stops the build"""
    i = g.get("input")
    if i is None: return {}
    from input_requirements import curated_evidence
    if not isinstance(i, dict) or set(i) != set(INCLUDED_INPUT): raise SystemExit(f"included/index.json: {g.get('key')}: its input record needs exactly {sorted(INCLUDED_INPUT)}")
    for k, t in INCLUDED_INPUT.items():
        v = i[k]
        if isinstance(t, tuple) and v not in t: raise SystemExit(f"included/index.json: {g.get('key')}: input {k} is {v!r}, not one of {t}")
        if isinstance(t, type) and (not isinstance(v, t) or isinstance(v, bool)): raise SystemExit(f"included/index.json: {g.get('key')}: input {k} is not a {t.__name__}")
    if not i["evidence"] or not all(isinstance(e, dict) and e.get("source") for e in i["evidence"]): raise SystemExit(f"included/index.json: {g.get('key')}: its controller needs cite no source")
    if not all(isinstance(m, str) and m for m in i["modes"]) or not 1 <= i["min_controllers"] <= 4: raise SystemExit(f"included/index.json: {g.get('key')}: input modes or controllers are not valid")
    return {"input_" + k: (curated_evidence(v) if k == "evidence" else v) for k, v in i.items()}

def _included_covers(p: str = None) -> str:
    """the Included Games' covers (their authors' own screens on a black card, tools/publish/make_included_covers.py), genres (which choose
    their HOME scene, as for every catalog game) and controller needs (their authors' own published controls) by content identity"""
    p = p or os.path.join(SRC, "included", "index.json")
    if not os.path.exists(p): return "{}"
    d = json.load(open(p, encoding="utf-8")); out = {}
    for g in list(d.get("games") or []) + list(d.get("known_builds") or []):
        c = g.get("cover") or {}
        if not g.get("content_sha256"): continue
        e = {"genre": g["genre"]} if isinstance(g.get("genre"), str) and g["genre"] else {}
        if c.get("file"): e.update(src="included/" + c["file"], kind=c.get("kind") or "game screen")
        inp = _included_input(g)
        if inp: e["input"] = inp
        if e: out[g["content_sha256"]] = e
    return json.dumps(out, separators=(",", ":"), ensure_ascii=False).replace("</", "<\\/")

# ---- the Super NES catalog in the page (site-data/snes/library.json, built by snes_catalog.py). The page carries only what it shows:
#      each title with its facts and its versions in the library's order, each version by its id, the rest of its reference name, its
#      regions, revision, kind, size, cover and chip. Hashes other than the id, alternate names and sources stay in snes/library.json,
#      which the site serves beside the page (Technical Details reads it). studio/systems.js expands this into the page's game rows. ----
# what Classic Cart Studio's player cannot run (tools/player/core/gp_snes.cpp gp_snes_chip_unsupported): a cartridge with one of these
# chips is refused by name. The reference data names a chip only for some versions, so the titles known to need one are listed here by
# their exact library title; every name must be a title of the library (checked below).
SNES_REFUSED_CHIPS = {"DSP-3", "DSP-4", "OBC1", "SPC7110", "ST010", "ST011", "ST018", "Super Game Boy", "Satellaview (BS-X)"}
SNES_CHIP_ALIASES = {"OBC-1": "OBC1"}   # the reference data's spelling of a chip the player refuses
SNES_CHIP_TITLES = {"Tengai Makyou Zero": "SPC7110", "Tengai Makyou Zero - Shounen Jump no Shou": "SPC7110", "Momotarou Dentetsu Happy": "SPC7110",
                    "Super Power League 4": "SPC7110", "SD Gundam GX": "DSP-3", "Top Gear 3000": "DSP-4", "Planet's Champ TG 3000, The": "DSP-4",
                    "Metal Combat - Falcon's Revenge": "OBC1", "F1-ROC II - Race of Champions": "ST010", "Exhaust Heat II - F1 Driver e no Michi": "ST010",
                    "Hayazashi Nidan Morita Shougi": "ST011", "Hayazashi Nidan Morita Shougi 2": "ST018", "Super Game Boy": "Super Game Boy",
                    "Super Game Boy 2": "Super Game Boy"}
# cartridges that are accessories or service tools, not games (cheat devices, adapters, modems, test and demonstration cartridges): listed by
# exact library title, shown only with the Extended Library and marked as accessories
SNES_ACCESSORIES = ("Game Genie", "Game Saver", "Pro Action Replay MK3", "Super Game Boy", "Super Game Boy 2", "XBAND", "SuFami Turbo",
                    "Nintendo Power Menu Program", "Controller Test Cassette", "Hori GameCube Controller Test", "Super Famicom Aging Program Ver. 1.00",
                    "SNSP Aging Ver 1.02", "Super NES Control Deck Tester", "Super Famicom Box 4S Attraction", "Super MIDI Pak", "Tri-Star", "Super 8")
SNES_REFS = {"No-Intro": None, "TOSEC": "T", "libretro": "L"}

def _snes_data(aliases: dict) -> dict:
    """the compact Super NES catalog for the page (no titles when the site has none) and regions.py's region lists, which the page's
    region groups use for both systems. Version and title facts are written once: a version names a year, publisher, genre,
    developer, player count or licensed status only where it differs from its title's"""
    import regions as _R
    groups = {"usa": sorted(_R.USA), "europe": sorted(_R.EUROPE), "japan": sorted(_R.JAPAN)}
    p = os.path.join(SRC, "snes", "library.json")
    if not os.path.exists(p): return {"schema": "ccs-snes-page/1", "generated": "", "titles": [], "regions": groups}
    lib = json.load(open(p, encoding="utf-8")); V = {v["id"]: v for v in lib["versions"]}
    names = {t["title"] for t in lib["titles"]}
    missing = sorted(n for n in list(SNES_CHIP_TITLES) + list(SNES_ACCESSORIES) if n not in names)
    if missing: raise SystemExit(f"snes/library.json: no title named {missing} (build_html.py SNES_CHIP_TITLES / SNES_ACCESSORIES)")
    art = lambda a: (aliases.get(a, a) if a else "")
    aid = lambda a: a[4:-4] if re.fullmatch(r"art/[0-9a-f]{16}\.jpg", a or "") else None
    out = []
    for t in lib["titles"]:
        if not re.fullmatch(r"ts_[0-9a-f]{12}", t["id"]): raise SystemExit(f"snes/library.json: title id {t['id']!r}")
        e = {"i": t["id"][3:], "n": t["title"]}
        for k, s in (("publisher", "p"), ("developer", "d"), ("year", "y"), ("genre", "g"), ("players", "pl")):
            if t.get(k): e[s] = t[k]
        if t.get("licensed") == "unlicensed": e["u"] = 1
        if t.get("curated"): e["c"] = 1
        ta = art(t.get("art"))
        if ta:
            if aid(ta) is None: raise SystemExit(f"snes/library.json: {t['id']}: cover {ta!r}")
            e["a"] = aid(ta)
        chip = SNES_CHIP_TITLES.get(t["title"])
        vs = []
        for n, vid in enumerate(t["versions"]):
            v = V[vid]
            if not re.fullmatch(r"[0-9a-f]{16}", vid): raise SystemExit(f"snes/library.json: version id {vid!r}")
            c = SNES_CHIP_ALIASES.get(v.get("chip") or "", v.get("chip") or "")
            if c in SNES_REFUSED_CHIPS: chip = chip or c
            x = {"i": vid}
            nm = v["name"]
            if nm.startswith(t["title"] + " "): x["s"] = nm[len(t["title"]) + 1:]
            elif nm != t["title"]: x["m"] = nm
            if v.get("regions"):
                if _R.region_group(v["regions"]) != v.get("region_group"): raise SystemExit(f"snes/library.json: {vid}: region group {v.get('region_group')!r} is not regions.py's")
                x["r"] = ",".join(v["regions"])
            if v.get("rev"): x["v"] = v["rev"]
            if v.get("kind", "retail") != "retail": x["k"] = v["kind"]
            x["z"] = v["size"]
            va = art(v.get("art"))
            if va:
                if aid(va) is None: raise SystemExit(f"snes/library.json: {vid}: cover {va!r}")
                x["a"] = 1 if aid(va) == vid else aid(va)
            if v.get("chip"): x["c"] = v["chip"]
            if SNES_REFS.get(v.get("reference"), "?") == "?": raise SystemExit(f"snes/library.json: {vid}: reference {v.get('reference')!r}")
            if SNES_REFS[v["reference"]]: x["f"] = SNES_REFS[v["reference"]]
            for k, s in (("publisher", "p"), ("developer", "d"), ("year", "y"), ("genre", "g"), ("players", "pl")):
                if (v.get(k) or "") != (t.get(k) or ""): x[s] = v.get(k) or ""
            if (v.get("licensed") == "unlicensed") != (t.get("licensed") == "unlicensed"): x["u"] = 1 if v.get("licensed") == "unlicensed" else 0
            if vid == t["recommended"] and n: e["r"] = n
            vs.append(x)
        if t["recommended"] not in t["versions"]: raise SystemExit(f"snes/library.json: {t['id']}: recommended version is not one of its versions")
        if chip: e["x"] = chip
        if t["title"] in SNES_ACCESSORIES: e["ac"] = 1
        e["v"] = vs; out.append(e)
    return {"schema": "ccs-snes-page/1", "generated": lib.get("generated", ""), "titles": out, "regions": groups}

def main():
    data = json.load(open(os.path.join(SRC, "catalog.json"), encoding="utf-8"))
    bp = os.path.join(SRC, "builtin.json")
    if os.path.exists(bp): data["builtin_total"] = len(json.load(open(bp, encoding="utf-8"))["games"])   # 30 factory titles from the verified backup
    dp = os.path.join(SRC, "descriptions.json")   # public description texts only (built offline by game_descriptions.py export)
    if os.path.exists(dp): data["descriptions"] = json.load(open(dp, encoding="utf-8"))["games"]
    rp = os.path.join(SRC, "rankings.json")
    if os.path.exists(rp):
        rk = json.load(open(rp, encoding="utf-8"))
        data["rankings"] = rk["games"]; data["ranking_sources"] = rk["sources"]; data["ranking_method"] = rk.get("method_summary", "")
    index = {}; ccs_index = json.load(open(os.path.join(CCS, "index.json"), encoding="utf-8"))
    for c in ccs_index["characters"]:
        for fn in c["frames"]: index[("ccs", fn)] = {"w": c["size"][0], "h": c["size"][1], "walk": c["frames"][1] if fn == c["frames"][0] else None}
    for k in ("items", "icons", "tiles"):
        for it in ccs_index[k]: index[("ccs", it["file"])] = {"w": it["size"][0], "h": it["size"][1]}
    hero = "".join(sprite(d, st, sc, index, cls) for d, st, sc, cls in HERO)
    # ---- Studio partials + compact library index (titles + non-curated versions; curated rows already carry full data) ----
    sdir = os.path.join(os.path.dirname(os.path.abspath(__file__)), "studio")
    part = lambda n: open(os.path.join(sdir, n), encoding="utf-8").read()
    libp = os.path.join(SRC, "library.json"); lib = json.load(open(libp, encoding="utf-8")) if os.path.exists(libp) else {"generated": "", "titles": [], "versions": [], "counts": {}}
    tkeep = ("id", "title", "names", "publisher", "licensed", "versions", "recommended", "identity", "year", "genre", "art", "builtin_code", "curated")
    vkeep = ("id", "sha256", "name", "title_id", "regions", "rev", "kind", "identity", "size", "emulator", "core", "input_level", "input_accessory", "input_support", "input_requirement", "input_modes", "builtin_code", "builtin_status", "year", "genre", "art", "art_class", "art_family", "header_ok", "licensed", "publisher")
    LIBC = {"generated": lib.get("generated", ""), "counts": lib.get("counts", {}), "titles": [{k: t[k] for k in tkeep if t.get(k) not in ("", None, [])} for t in lib["titles"]], "versions": [{k: v[k] for k in vkeep if v.get(k) not in ("", None, [], False)} for v in lib["versions"] if not v["curated"]]}
    for t in LIBC["titles"]: t.setdefault("curated", False)
    # byte-identical covers are kept once in the built site (build_site_ci.py fold_covers, art/aliases.json): the page names the kept file,
    # and carries the map for covers a collection or a backup kept under another name (collections.js csArtAlias)
    try: _al = json.load(open(os.path.join(SRC, "art", "aliases.json"), encoding="utf-8")).get("aliases") or {}
    except (OSError, ValueError): _al = {}
    if _al:
        for rec, keys in [(g, ("art", "art_generated")) for g in data["games"]] + [(t, ("art",)) for t in LIBC["titles"]] + [(v, ("art", "art_family")) for v in LIBC["versions"]]:
            for k in keys:
                if rec.get(k) in _al: rec[k] = _al[rec[k]]
        data["art_aliases"] = _al
    data["lib_counts"] = {"titles": len(lib["titles"]), "versions": len(lib["versions"]), "curated": sum(1 for t in lib["titles"] if t["curated"])}
    snes = _snes_data(_al)
    GUIDE_CAST = {"homebrew": [("ccs", "carty-0"), ("ccs", "chest"), ("ccs", "star")], "start": [("ccs", "carty-0"), ("ccs", "star"), ("ccs", "padd-0")], "buy": [("ccs", "padd-0"), ("ccs", "coin"), ("ccs", "carty-0")], "app": [("ccs", "boltbot-0"), ("ccs", "carty-0"), ("ccs", "gem")], "website": [("ccs", "astro-0"), ("ccs", "padd-0"), ("ccs", "star")], "getapp": [("ccs", "boltbot-0"), ("ccs", "chest"), ("ccs", "carty-0")], "desktop": [("ccs", "padd-0"), ("ccs", "boltbot-0"), ("ccs", "coin")], "choose": [("ccs", "hero-0"), ("ccs", "gem"), ("ccs", "dino-0")], "versions": [("ccs", "wizzy-0"), ("ccs", "carty-0"), ("ccs", "carty-1")], "extended": [("ccs", "wizzy-0"), ("ccs", "star"), ("ccs", "ghosty-0")], "loading": [("ccs", "slimo-0"), ("ccs", "coin"), ("ccs", "dino-0")], "own": [("ccs", "hero-0"), ("ccs", "chest"), ("ccs", "astro-0")], "import": [("ccs", "racer-0"), ("ccs", "carty-0"), ("ccs", "gem")], "missing": [("ccs", "ghosty-0"), ("ccs", "chest"), ("ccs", "batty-0")], "rights": [("ccs", "knightly-0"), ("ccs", "heart"), ("ccs", "wizzy-0")], "saveload": [("ccs", "wizzy-0"), ("ccs", "chest"), ("ccs", "carty-0")], "play": [("ccs", "hero-0"), ("ccs", "padd-0"), ("ccs", "star")], "connect": [("ccs", "boltbot-0"), ("ccs", "padd-0"), ("ccs", "carty-0")], "prep": [("ccs", "carty-0"), ("ccs", "chest"), ("ccs", "boltbot-0")], "tv": [("ccs", "astro-0"), ("ccs", "star"), ("ccs", "padd-0")], "install": [("ccs", "knightly-0"), ("ccs", "carty-0"), ("ccs", "gem")], "update": [("ccs", "dino-0"), ("ccs", "coin"), ("ccs", "racer-0")], "sync": [("ccs", "racer-0"), ("ccs", "padd-0"), ("ccs", "boltbot-0")], "emu": [("ccs", "padd-0"), ("ccs", "hero-0"), ("ccs", "slimo-0")], "controllers": [("ccs", "padd-0"), ("ccs", "padd-1"), ("ccs", "heart")], "backup": [("ccs", "knightly-0"), ("ccs", "chest"), ("ccs", "carty-0")], "tech": [("ccs", "boltbot-0"), ("ccs", "gem"), ("ccs", "astro-0")], "legal": [("ccs", "knightly-0"), ("ccs", "wizzy-0"), ("ccs", "heart")], "credits": [("ccs", "carty-0"), ("ccs", "heart"), ("ccs", "padd-0")], "about": [("ccs", "carty-0"), ("ccs", "heart"), ("ccs", "star")], "trouble": [("ccs", "boltbot-0"), ("ccs", "ghosty-0"), ("ccs", "slimo-0")]}
    def guide_band(m):
        cast = "".join(sprite(d, st, 3, index) for d, st in GUIDE_CAST.get(m.group(1), GUIDE_CAST["start"]))
        return m.group(0) + '<div class="deco" aria-hidden="true">' + cast + '</div>'
    guide_html = re.sub(r'<section data-ch="([a-z-]+)"[^>]*>', guide_band, part("guide.html")).replace('<div class="deco">__G_START__</div>\n', '').replace('<div class="deco">__G_START__</div>', '')
    studio_js = part("studio.js").replace("__LIB__", json.dumps(LIBC, separators=(",", ":")).replace("</", "<\\/")) + "\n" + part("systems.js") + "\n" + part("platform-ids.js").replace("__PLATFORM__", _platform_registry()) + "\n" + part("connect.js") + "\n" + part("files.js") + "\n" + part("desktop.js") + "\n" + part("tv.js") + "\n" + part("home-folders.js") + "\n" + part("install.js") + "\n" + part("mock-cover.js") + "\n" + part("customize.js") + "\n" + part("tv-native.js") + "\n" + part("collections.js") + "\n" + part("share.js") + "\n" + part("navigation.js") + "\n" + part("storage-model.js") + "\n" + part("console-fit.js") + "\n" + part("ccs.js") + "\n" + part("play.js") + "\n" + part("game-settings.js") + "\n" + part("tv-landscape.js") + "\n" + part("full-backup.js") + "\n" + part("cast.js") + "\n" + part("home-music.js") + "\n" + part("ccs-play.js") + "\n" + part("ccs-saves.js") + "\n" + part("play-saves.js") + "\n" + part("tv-player.js") + "\n" + part("pwa.js") + "\n" + part("update.js") + "\n" + part("metrics.js").replace("__CCS_VERSION__", open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "VERSION"), encoding="utf-8").read().strip()) + "\n" + part("included.js").replace("__INCL__", _included_data()) + "\n" + part("saves-transfer.js") + "\n" + part("console-backup.js") + "\n" + part("collview.js") + "\n" + part("startup-custom.js") + "\n" + part("context-menu.js") + "\n" + part("glossary.js").replace("__GLOSSARY__", _glossary())   # optional usage counts: the release version they report
    studio_js += "\n" + part("discover.js").replace("/*__REGIONS__*/null", _region_rule())   # Find Games: the shared region rule (regions.py)
    studio_html = part("studio.html").replace("__GUIDE_SECTIONS__", guide_html)
    howto_loading = "eager"
    empty = "".join(sprite(d, st, sc, index) for d, st, sc in EMPTY_CAST)
    howto = "".join(sprite(d, st, sc, index, "", "", "eager") for d, st, sc in HOWTO_CAST)
    filt = "".join(sprite(d, st, sc, index) for d, st, sc in FILTERS_CAST)
    try:
        import make_placeholder_covers as _mpc; _m, _k = _mpc.ensure(data["games"]); print(f"generated covers: {_m} written, {_k} present")
    except Exception as _e: print("generated covers skipped:", _e)
    html = (TEMPLATE.replace("__PAGE_MESSAGES_JS__", part("page-messages.js")).replace("__DATA__", json.dumps(data).replace("</", "<\\/")).replace("__SNES__", json.dumps(snes, separators=(",", ":"), ensure_ascii=False).replace("</", "<\\/")).replace("__HERO_CAST__", hero).replace("__WRENCH__", _wrench())
            .replace("__EMPTY_CAST__", empty).replace("__HOWTO_CAST__", howto).replace("__FILTERS_CAST__", filt)
            .replace("__STUDIO_CSS__", part("studio.css") + "\n" + part("tv.css") + "\n" + part("ccs-play.css") + "\n" + part("customize.css")).replace("__SEARCH_JS__", part("search.js")).replace("__INCL_COVERS__", _included_covers()).replace("__STORAGE_MODEL__", json.dumps(_storage_model())).replace("__HOME_CSS__", json.dumps(part("home.css")).replace("</", "<"+chr(92)+"/")).replace("__HOME_JS__", part("home-model.js") + "\n" + part("home-state.js") + "\n" + part("home-themes.js")).replace("__HOME_SCENES__", _home_scenes()).replace("__HOME_STARTUP_IMAGES__", _startup_images()).replace("__HOME_ART__", open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "publish", "assets", "home", "home-art.json"), encoding="utf-8").read().replace("</", "<"+chr(92)+"/")).replace("__HOME_HD__", open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "publish", "assets", "home", "home-hd.json"), encoding="utf-8").read().replace("</", "<"+chr(92)+"/")).replace("__STUDIO_HTML__", studio_html).replace("__STUDIO_JS__", studio_js))
    css0, css1 = html.find("<style>") + 7, html.find("</style>"); html = html[:css1] + dock_twins(html[css0:css1]) + html[css1:]   # docked My Collection twins of every width rule
    html = lift_messages(html)
    if PUBLIC:
        desc = _html.escape(TAGLINE)   # the public page's description (an attribute value)
        html = (html.replace("<title>" + _th("studio.build_html.page.title") + "</title>", f"<title>{APP_NAME}</title><meta name=\"description\" content=\"{desc}\"><meta name=\"robots\" content=\"index,follow\"><meta property=\"og:title\" content=\"{APP_NAME}\"><meta property=\"og:description\" content=\"{desc}\">")
                .replace(LEGAL_PRIVATE, LEGAL_PUBLIC))
        # regression guard: the public page carries the CCS cast (every hero sprite present), no console-software or community sprite, and the box art
        assert LEGAL_PUBLIC in html and hero.count("<img") == len(HERO) and "brand/ccs/" in html and "brand/oem/" not in html and "brand/web/" not in html and sum(1 for g in data["games"] if g.get("art")) >= 740, "public build lost the approved visuals"   # 741 since N3.1: five scans that visibly show another region's box are hidden (art_audit.py)
    out = os.path.join(OUT, "nes-catalog.html")
    open(out, "w", encoding="utf-8").write(html)
    help_src = os.path.join(SRC_TOOLS, "publish", "assets", "help") if "SRC_TOOLS" in globals() else os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "publish", "assets", "help")
    home_src = os.path.join(os.path.dirname(help_src), "home")
    if os.path.isdir(home_src): shutil.copytree(home_src, os.path.join(REPORTS, "brand", "home"), dirs_exist_ok=True)   # console HOME theme scenery (from the approved masters): brand/home
    if os.path.isdir(help_src):   # Help & User Guide figures (screenshots and project illustrations) travel with the page: brand/help
        import shutil as _sh; _sh.copytree(help_src, os.path.join(os.path.dirname(out), "brand", "help"), dirs_exist_ok=True)
    print("wrote", out, "games:", len(data["games"]), "bytes:", len(html), "hero sprites:", hero.count("<img"), "ccs pictures:", len(index), "rankings:", len(data.get("rankings", {})))

if __name__ == "__main__":
    main()
