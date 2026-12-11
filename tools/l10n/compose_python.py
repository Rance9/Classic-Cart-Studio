"""The website's static pages and the data and picture files people read, kept as their English sources and keyed as segments of the
message contract (the same shape as docs.py): each text of a page (a run of words between its blocks, its title, its description, a
picture's description), each named text field of a data file and each title or label of a drawing becomes a keyed message; a language's
copy of the file is composed from its approved segments (a missing segment keeps its English). Inline formatting becomes indexed tags a
translation keeps; link targets and attributes stay in the English file. Binding legal text is never segmented here.
  python tools/l10n/compose_python.py [--check]
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import html, json, os, re, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import l10n as L, docs as D

SITE, STORE = "Classic Cart Studio website", "Classic Cart Studio website Store"
# (path, key prefix, product, screen, kind, extra)
HTML = [("tools/publish/site-static/app/index.html", "site.index", SITE, "Windows Downloads page (/app/)"),
        ("tools/publish/site-static/source/index.html", "site.source_index", SITE, "Source Code page (/source/)"),
        ("tools/publish/site-static/store/index.html", "store.index", STORE, "the Store page (/store/)")]
SVG = [(f"tools/publish/assets/help/{n}.svg", "site." + n.replace("-", "_"), SITE, "Help & User Guide: a drawing (its title and labels)") for n in
       ("dev-controller", "dev-fourscore", "dev-keyboard", "dev-piano", "dev-powerpad", "dev-rob", "dev-vaus", "dev-zapper", "laptop-studio")]
# data files: the text fields people read, by path (* = every item of a list)
JSON_FILES = [("site-data/included/index.json", "studio.index", "Classic Cart Studio (website and Windows app)", "Included Games: a game's description", ["games.*.description"], "game-data"),
              ("tools/publish/assets/help/photo-credits.json", "site.photo_credits", SITE, "Help & User Guide: a photo's title in the credits", ["*.title"], "interface"),
              ("tools/publish/assets/home-music/music.json", "site.music", "Classic Cart Studio (website, Windows app and CCS HOME)", "HOME Music: the song's title and its origin", ["title", "provenance"], "interface"),
              ("tools/publish/assets/startup/startup-images.json", "site.startup_images", "Classic Cart Studio (website and Windows app)", "a console startup picture's name", ["images.*.name"], "interface"),
              ("tools/publish/site-static/store/store.json", "store.store", STORE, "the Store page: its introduction and category names", ["intro", "categories.*.name"], "interface")]
JS_FILLS = {"seller": "the seller's name from the store data, or the platform's or link's name", "platform": "the platform's name (eBay, Amazon)", "host": "the link's host name (www. left out)", "date": "the store data's update date, as written"}
# texts of a page that stay word for word in English in every language (the contract's english_only, with its reason): never offered
# for translation, never missing from a language, and composition keeps the English even when a catalog row or a caller supplies other text
ENGLISH_ONLY = {("tools/publish/site-static/store/index.html", "As an Amazon Associate I earn from qualifying purchases."):
                "the Amazon Associates statement, kept in its exact English wording on every language's Store page"}
PROTECTED = set(L.RULES.get("protected_names", []))
SKIP_SINGLE = re.compile(r"^[A-Z]$")   # a button letter drawn on a controller (A, B) stays as drawn

def _read(rel): return open(os.path.join(L.REPO, *rel.split("/")), encoding="utf-8", newline="").read()
def _slug(s: str, n: int = 6) -> str:
    w = re.findall(r"[a-z]+", re.sub(r"<[^>]+>", " ", s.lower()))   # words only: a version number in the text never changes its key
    return "_".join(w[:n]) or "text"

# ---- HTML: runs of inline content between block tags ----------------------------------------------------------------------------
BLOCKISH = D.BLOCK | {"html", "head", "body", "main", "header", "footer", "title", "meta", "link", "style", "script", "noscript", "aside", "svg", "template"}
def html_segments(text: str):
    """[(start, end, english, originals, kind)] for each run of words between block tags in <body>, the <title>, the description and every
    alt / title / aria-label attribute; script and style contents are left out (the Store page's script messages: js_segments)"""
    out = []
    t = re.search(r"<title>(.*?)</title>", text, re.S)
    if t and re.search(r"[A-Za-z]", t.group(1)): out.append((t.start(1), t.end(1), html.unescape(t.group(1)).strip(), [], "title"))
    m = re.search(r'<meta name="description" content="([^"]*)"', text)
    if m: out.append((m.start(1), m.end(1), html.unescape(m.group(1)), [], "description"))
    body = text.find("<body"); body = text.find(">", body) + 1 if body >= 0 else 0
    pos = body; skip_until = None
    for tm in re.finditer(r"<!--.*?-->|<(script|style)\b.*?</\1>|<(/?)([a-zA-Z][a-zA-Z0-9]*)\b[^>]*>", text[body:], re.S):
        a, b = tm.start() + body, tm.end() + body
        name = (tm.group(3) or "").lower()
        if tm.group(1) or tm.group(0).startswith("<!--") or name in BLOCKISH:
            _run(text, pos, a, out); pos = b
    for am in re.finditer(r'\s(alt|title|aria-label)="([^"]*[A-Za-z][^"]*)"', text[body:]):
        out.append((am.start(2) + body, am.end(2) + body, html.unescape(am.group(2)), [], am.group(1)))
    return sorted(out)
def _run(text, a, b, out):
    seg = text[a:b]
    if not re.search(r"[A-Za-z]{2}", re.sub(r"<[^>]+>|&[a-z]+;", "", seg)): return
    if not re.search(r"[A-Za-z]{2}", re.sub(r"<[^>]+>|&[a-z]+;", "", re.sub(r"<a\b[^>]*>.*?</a>", "", seg, flags=re.S))):
        for m in re.finditer(r"<a\b[^>]*>(.*?)</a>", seg, re.S):   # links side by side (buttons, a footer's links): each link's words are their own text
            _run(text, a + m.start(1), a + m.end(1), out)
        return
    lead = len(seg) - len(seg.lstrip()); trail = len(seg) - len(seg.rstrip())
    inner = seg[lead:len(seg) - trail]; eng, originals = D._html_inline(inner)
    if re.sub(r"</?[a-z]+\d+>", "", eng).strip() in PROTECTED: return   # a product's name alone stays as written in every language
    out.append((a + lead, b - trail, eng, originals, "text"))

# ---- the Store page's script messages: one table the script reads (var MSG = {...};) ------------------------------------------
MSG_RE = re.compile(r"var MSG = (\{.*?\});")
def js_segments(text: str):
    m = MSG_RE.search(text)
    return (m, json.loads(m.group(1))) if m else (None, {})

# ---- SVG: <title> and <text> contents ------------------------------------------------------------------------------------------
def svg_segments(text: str):
    out = []
    for m in re.finditer(r"<(title|text)\b[^>]*>([^<]*)</\1>", text):
        s = html.unescape(m.group(2)).strip()
        if s and re.search(r"[A-Za-z]", s) and not SKIP_SINGLE.match(s): out.append((m.start(2), m.end(2), s, m.group(1)))
    return out

# ---- JSON: named fields ----------------------------------------------------------------------------------------------------------
def json_fields(obj, pattern: str):
    """[(path tuple, value)] for a dotted pattern with * for every list item"""
    parts = pattern.split("."); out = []
    def walk(o, i, path):
        if i == len(parts):
            if isinstance(o, str) and o.strip(): out.append((tuple(path), o))
            return
        p = parts[i]
        if p == "*":
            for k, v in (enumerate(o) if isinstance(o, list) else []): walk(v, i + 1, path + [k])
        elif isinstance(o, dict) and p in o: walk(o[p], i + 1, path + [p])
    walk(obj, 0, []); return out

def _put(entries, key, en, product, screen, when, source, use="interface", markup=None):
    base = key; n = 2
    while key in entries and entries[key]["en"] != en: key = f"{base}_{n}"; n += 1
    e = entries.setdefault(key, {"en": en, "use": use, "renderers": ["web"], "consumers": []})
    c = {"product": product, "screen": screen, "when": when, "source": source}
    if c not in e["consumers"]: e["consumers"].append(c)
    if markup: e["markup"] = markup
    return key

def entries_by_namespace() -> dict:
    """{namespace: {key: entry}} for every keyed segment, and the key of each segment in document order (keys_of)"""
    ents = {}; KEYS.clear()
    for path, pre, prod, scr in HTML:
        t = _read(path); keys = []
        for (s, e, eng, originals, kind) in html_segments(t):
            ns = pre.split(".")[0]; d = ents.setdefault(ns, {})
            mk = sorted({o[0] for o in originals}) or None
            keys.append(_put(d, f"{pre}.{_slug(eng)}", eng, prod, scr + ("" if kind == "text" else f", its {kind}"), "the page is open", path, markup=mk))
            if (path, eng) in ENGLISH_ONLY: d[keys[-1]]["english_only"] = ENGLISH_ONLY[(path, eng)]
        m, msg = js_segments(t)
        for k, v in msg.items():
            ns = pre.split(".")[0]; d = ents.setdefault(ns, {})
            kk = _put(d, f"{pre}.js_{k}", v, prod, scr + ", its script's messages", "a listed product's card", path)
            ph = {n: {"type": "text", "fills": JS_FILLS.get(n, n)} for n in L.PH_RE.findall(v)}
            if ph: d[kk]["placeholders"] = ph
            keys.append(kk)
        KEYS[path] = keys
    for path, pre, prod, scr in SVG:
        t = _read(path); keys = []
        for (s, e, eng, kind) in svg_segments(t):
            d = ents.setdefault("site", {})
            keys.append(_put(d, f"{pre}.{'title' if kind == 'title' else _slug(eng)}", eng, prod, scr, "the drawing's accessible title" if kind == "title" else "a label drawn in the picture", path))
        KEYS[path] = keys
    for path, pre, prod, scr, fields, use in JSON_FILES:
        obj = json.loads(_read(path)); keys = []
        for f in fields:
            for p, v in json_fields(obj, f):
                ns = pre.split(".")[0]; d = ents.setdefault(ns, {})
                ident = obj
                for k in p[:-1]: ident = ident[k]
                tag = ident.get("id") if isinstance(ident, dict) and isinstance(ident.get("id"), str) else None
                k = f"{pre}.{re.sub(r'[^a-z0-9]+', '_', (tag or _slug(v, 4)).lower()).strip('_')}_{p[-1]}" if len(p) > 1 else f"{pre}.{p[-1]}"
                keys.append((p, _put(d, k, v, prod, scr, "the file's text is shown", path, use=use)))
        KEYS[path] = keys
    return ents
KEYS: dict = {}

def write(check: bool = False) -> list[str]:
    diffs = []
    for ns, msgs in sorted(entries_by_namespace().items()):
        p = os.path.join(L.CONTRACT_DIR, f"{ns}.python-docs.json")
        body = json.dumps({"schema": "ccs-messages-contract/1", "namespace": ns, "part": "python-docs", "generated_from": "tools/l10n/compose_python.py",
                           "messages": msgs}, ensure_ascii=False, indent=1, sort_keys=True) + "\n"
        cur = open(p, encoding="utf-8", newline="").read() if os.path.exists(p) else None
        if cur != body:
            diffs.append(os.path.relpath(p, L.REPO))
            if not check: open(p, "w", encoding="utf-8", newline="\n").write(body)
    return diffs

def compose(path: str, catalog: dict) -> str:
    """the file in another language: each keyed segment replaced by its approved text (a missing one keeps its English)"""
    ents = {k: e for ns in entries_by_namespace().values() for k, e in ns.items()}; text = _read(path); keys = KEYS[path]
    def tr(k):
        if ents[k].get("english_only"): return None   # stays its English, whatever text a catalog or caller supplies
        c = catalog.get(k); return c.get("text") if c else None
    if path.endswith(".html"):
        segs = html_segments(text); m, msg = js_segments(text); nseg = len(segs)
        if m is not None:
            new = {kk: (tr(k) or v) for (kk, v), k in zip(msg.items(), keys[nseg:])}
            text = text[:m.start(1)] + json.dumps(new, ensure_ascii=False) + text[m.end(1):]
        for k, (s, e, eng, originals, kind) in reversed(list(zip(keys, segs))):
            t = tr(k)
            if t is None: continue
            text = text[:s] + (D._html_back(t, originals) if kind == "text" else html.escape(t, quote=True)) + text[e:]
        return text
    if path.endswith(".svg"):
        for k, (s, e, eng, kind) in reversed(list(zip(keys, svg_segments(text)))):
            t = tr(k)
            if t is not None: text = text[:s] + html.escape(t, quote=False) + text[e:]
        return text
    obj = json.loads(text)
    for p, k in keys:
        t = tr(k)
        if t is None: continue
        o = obj
        for x in p[:-1]: o = o[x]
        o[p[-1]] = t
    return json.dumps(obj, ensure_ascii=False, indent=1) + "\n"

def outputs(entries: dict, locale: str, catalog: dict) -> dict:
    out = {}
    for path in [h[0] for h in HTML] + [s[0] for s in SVG] + [j[0] for j in JSON_FILES]:
        stem, ext = os.path.splitext(path); out[f"{stem}.{locale}{ext}"] = compose(path, catalog)
    return out

if __name__ == "__main__":
    chk = "--check" in sys.argv; d = write(chk)
    for path in [h[0] for h in HTML] + [s[0] for s in SVG] + [j[0] for j in JSON_FILES]:   # composing with every segment's English gives its texts back
        ents = {k: e for ns in entries_by_namespace().values() for k, e in ns.items()}
        en = {k: {"text": e["en"]} for k, e in ents.items()}
        got = compose(path, en); orig = _read(path)
        same = (got == orig) if not path.endswith(".json") else json.loads(got) == json.loads(orig)
        if path.endswith(".html"): same = [x[2] for x in html_segments(got)] == [x[2] for x in html_segments(orig)]
        if not same: print(f"{path}: composing English does not give the file back"); sys.exit(1)
    marked = {(c["source"], e["en"]) for ns in entries_by_namespace().values() for e in ns.values() if e.get("english_only") for c in e["consumers"]}
    if set(ENGLISH_ONLY) - marked: print("an English-only text is no longer on its page: " + "; ".join(f"{p}: {t}" for p, t in sorted(set(ENGLISH_ONLY) - marked))); sys.exit(1)
    if chk and d: print("data and page contract parts differ from their files: " + ", ".join(d)); sys.exit(1)
    print(("checked" if chk else "wrote") + f": {len(d)} part(s) {'differ' if chk else 'changed'}; " + ", ".join(f"{ns} {len(m)}" for ns, m in sorted(entries_by_namespace().items())))
