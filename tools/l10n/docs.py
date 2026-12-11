"""The two Help documents as keyed messages: Workbench's Help (tools/console-backup/CcsBackupUi/Help/help.txt) and Classic Cart Studio's guide
(tools/rom-pipeline/studio/guide.html). The English documents stay the source; this module cuts each into segments (a heading, a paragraph,
a list item, a table cell, a picture caption, an image description), gives each a stable key, writes them as the documents' part of the
message contract (locales/contract/<namespace>.help-<doc>.json) and composes a document in another language from its approved segments.
Inline formatting becomes indexed tags a translation keeps (<b>, <a1>…, the link target stays in the English document). The Installation
Terms copied into the guide stay English (they are skipped), and so does a code listing (<pre><code>). Text beside a nested block (a
list item that holds a list) is its own segment; preformatted text keeps its lines. Credits and About the Developer are interface text;
the rest is Help.
  python tools/l10n/docs.py [--check]      (--check: the contract parts equal the documents' segments, and composing English gives them back)
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import html, json, os, re, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import l10n as L
DOCS = {"workbench_help": ("workbench", "tools/console-backup/CcsBackupUi/Help/help.txt"), "guide": ("studio", "tools/rom-pipeline/studio/guide.html")}
INTERFACE_CHAPTERS = {"credits", "about"}   # guide chapters (data-ch) that are reviewed like the interface: Credits, About the Developer
TXT_MARKUP = ["a", "b"]
HTML_INLINE = ["a", "b", "i", "em", "strong", "code", "kbd", "span", "small", "sup", "sub", "u", "q", "mark", "abbr", "time", "br", "img", "wbr"]

def slug(s: str) -> str: return re.sub(r"[^a-z0-9]+", "_", s.lower()).strip("_") or "x"

# ---- Workbench Help (line format) ----------------------------------------------------------------------------------------------
def _txt_inline(core: str):
    """**x** -> <b>x</b>; [t](target) -> <aN>t</aN> (targets returned in order)"""
    targets = []
    def link(m): targets.append(m.group(2)); return f"<a{len(targets)}>{m.group(1)}</a{len(targets)}>"
    t = re.sub(r"\[([^\]]+)\]\(([^)]+)\)", link, core)
    t = re.sub(r"\*\*(.+?)\*\*", r"<b>\1</b>", t)
    return t, targets
def _txt_back(t: str, targets):
    t = re.sub(r"</?b>", "**", t)
    return re.sub(r"<a(\d+)>(.*?)</a\1>", lambda m: f"[{m.group(2)}]({targets[int(m.group(1)) - 1]})", t)

def txt_segments(text: str):
    """[(line index, prefix, core, suffix, english, targets, topic)] for every translatable part of every line"""
    out, topic = [], "start"
    for i, line in enumerate(text.split("\n")):
        parts = []
        m = re.match(r"^@topic (\S+)", line)
        if m: topic = slug(m.group(1)); continue
        if re.match(r"^@(section|title|summary) ", line): parts.append((line.index(" ") + 1, len(line)))
        elif line.startswith("@") or not line.strip(): continue
        elif re.match(r"^#{1,6} ", line): parts.append((line.index(" ") + 1, len(line)))
        elif re.match(r"^\s*(- |\d+\. )", line): m2 = re.match(r"^\s*(- |\d+\. )", line); parts.append((m2.end(), len(line)))
        elif line.startswith("[shot ") and line.endswith("]") and " | " in line: parts.append((line.index(" | ") + 3, len(line) - 1))
        elif line.startswith("|"):
            if re.fullmatch(r"[\s|:\-]+", line): continue
            pos = 1
            for cell in line[1:].split("|")[:-1]:
                a = pos + len(cell) - len(cell.lstrip()); b = pos + len(cell.rstrip())
                if b > a: parts.append((a, b))
                pos += len(cell) + 1
        else:
            a = len(line) - len(line.lstrip()); parts.append((a, len(line)))
        for a, b in parts:
            core = line[a:b]
            if not re.search(r"[A-Za-z]", core): continue
            eng, targets = _txt_inline(core)
            out.append((i, a, b, core, eng, targets, topic))
    return out

# ---- the guide (HTML) ----------------------------------------------------------------------------------------------------------
BLOCK = {"pre", "p", "li", "h1", "h2", "h3", "h4", "h5", "h6", "td", "th", "summary", "dt", "dd", "figcaption", "caption", "label", "button", "option", "div", "blockquote", "section", "ul", "ol", "table", "tr", "details", "article", "nav", "figure", "dl", "thead", "tbody"}
def _html_inline(inner: str, keep_space: bool = False):
    """inline tags -> indexed tags without attributes (originals returned in order); entities -> characters; whitespace collapsed"""
    originals = []; counts = {}
    def tag(m):
        raw, close, name = m.group(0), m.group(1), m.group(2).lower()
        if name not in HTML_INLINE: return raw
        if close:
            idx = [i for i, (n, o, c) in enumerate(originals) if n == name and c is None]
            if not idx: return raw
            j = idx[-1]; originals[j] = (name, originals[j][1], raw); return f"</{name}{j + 1}>"
        originals.append((name, raw, None if name not in ("br", "img", "wbr") else ""))
        return f"<{name}{len(originals)}>"
    t = re.sub(r"<(/?)([a-zA-Z][a-zA-Z0-9]*)\b[^>]*>", tag, inner)
    t = t.replace("&lt;", "\x01").replace("&gt;", "\x02")          # a written < or > stays written (&lt; &gt;), never becomes a tag
    t = html.unescape(t) if keep_space else re.sub(r"\s+", " ", html.unescape(t)).strip()   # preformatted text keeps its spaces and lines
    return t.replace("\x01", "&lt;").replace("\x02", "&gt;"), originals
def _html_back(t: str, originals):
    def tag(m):
        close, name, n = m.group(1), m.group(2), int(m.group(3)); o = originals[n - 1]
        return o[2] if close else o[1]
    esc = html.escape(t, quote=False).replace("&amp;lt;", "&lt;").replace("&amp;gt;", "&gt;")
    return re.sub(r"&lt;(/?)([a-z]+)(\d+)&gt;", tag, esc)

def html_segments(text: str):
    """[(start, end, english, originals, chapter, kind)] for the inner HTML of every leaf block with text and every alt/title attribute"""
    out = []; skip = []
    a, b = text.find("<!-- installation-terms:begin -->"), text.find("<!-- installation-terms:end -->")
    if a >= 0 and b > a: skip.append((a, b))
    chapters = [(m.start(), m.group(1)) for m in re.finditer(r'<section data-ch="([^"]+)"', text)]
    def chapter(pos):
        c = "top"
        for p, n in chapters:
            if p <= pos: c = n
        return slug(c)
    stack = []   # [name, inner start, holds a block, outer start, [(child outer start, child outer end)]]
    def run(a, b, kind="text"):
        """one segment for text[a:b] (surrounding whitespace left out) when it has words"""
        while a < b and text[a].isspace(): a += 1
        while b > a and text[b - 1].isspace(): b -= 1
        inner = text[a:b]
        if b <= a or any(x <= a < y for x, y in skip) or not re.search(r"[A-Za-z]", re.sub(r"<[^>]+>", "", inner)): return
        if re.fullmatch(r"__[A-Z0-9_]+__", inner): return    # a build placeholder the page builder replaces, not text
        eng, originals = _html_inline(inner, keep_space=(kind == "pre"))
        out.append((a, b, eng, originals, chapter(a), kind))
    for m in re.finditer(r"<!--.*?-->|<script\b.*?</script>|<style\b.*?</style>|<(/?)([a-zA-Z][a-zA-Z0-9]*)\b[^>]*?(/?)>", text, re.S):
        if m.group(2) is None: continue
        name = m.group(2).lower()
        if name not in BLOCK: continue
        if not m.group(1):
            for s in stack: s[2] = True          # an outer block holds another block: not a leaf
            stack.append([name, m.end(), False, m.start(), []])
        else:
            while stack and stack[-1][0] != name: stack.pop()
            if not stack: continue
            nm, start, has_block, ostart, children = stack.pop()
            if stack: stack[-1][4].append((ostart, m.end()))
            if nm == "pre":
                if re.fullmatch(r"\s*<code\b[^>]*>.*</code>\s*", text[start:m.start()], re.S): continue   # a code listing stays as written
                run(start, m.start(), "pre"); continue                                                 # preformatted text keeps its lines
            if not has_block: run(start, m.start()); continue
            pos = start                           # a block that holds blocks: its own text runs between them
            for cs, ce in children: run(pos, cs); pos = ce
            run(pos, m.start())
    for m in re.finditer(r'\s(alt|title|aria-label)="([^"]*[A-Za-z][^"]*)"', text):
        if any(x <= m.start() < y for x, y in skip): continue
        out.append((m.start(2), m.end(2), html.unescape(m.group(2)), [], chapter(m.start()), m.group(1)))
    return sorted(out)

# ---- the contract parts and composition ----------------------------------------------------------------------------------------
def entries_for(doc: str) -> dict:
    ns, path = DOCS[doc]; text = open(os.path.join(L.REPO, *path.split("/")), encoding="utf-8", newline="").read()
    out = {}; n = {}
    if doc == "workbench_help":
        for (i, a, b, core, eng, targets, topic) in txt_segments(text):
            n[topic] = n.get(topic, 0) + 1; k = f"{ns}.help.{topic}.p{n[topic]:03d}"
            out[k] = {"en": eng, "use": "help", "renderers": ["wpf"], "markup": TXT_MARKUP if re.search(r"<", eng) else [],
                      "consumers": [{"product": "CCS Console Workbench", "screen": f"Help, topic {topic}", "when": f"line {i + 1} of the Help", "source": path}]}
    else:
        for (s, e, eng, originals, ch, kind) in html_segments(text):
            n[ch] = n.get(ch, 0) + 1; k = f"{ns}.help.{doc}.{ch}.p{n[ch]:03d}"
            use = "interface" if ch in INTERFACE_CHAPTERS else "help"
            out[k] = {"en": eng, "use": use, "renderers": ["web", "wpf"], "markup": sorted({o[0] for o in originals}),
                      "consumers": [{"product": "Classic Cart Studio (website and Windows app); Credits also in Workbench", "screen": f"Help & User Guide, chapter {ch}" + ("" if kind == "text" else ", preformatted text" if kind == "pre" else f", picture {kind}"),
                                     "when": "the chapter is open", "source": path}]}
    return out

def _terms_chapter(text: str, catalog: dict, locale: str) -> str:
    """the guide's Installation Terms chapter in the language: its own words (heading, introduction, licenses line, buttons:
    site.legal_terms.*) from the catalog; the terms themselves stay the binding English (tools/publish/legal_terms.py writes both)"""
    if not any(k.startswith("site.legal_terms.") for k in catalog): return text
    import importlib.util
    spec = importlib.util.spec_from_file_location("ccs_legal_terms", os.path.join(L.REPO, "tools", "publish", "legal_terms.py"))
    LT = importlib.util.module_from_spec(spec); spec.loader.exec_module(LT)
    a, b = text.find(LT.BEGIN), text.find(LT.END)
    if a < 0 or b < a: return text
    new = LT.make_html(LT.rtext(LT.SRC), T=lambda key, **v: L.T("site.legal_terms." + key, locale, catalog, **v))
    return text[:a] + new + text[b + len(LT.END):]

def compose(doc: str, catalog: dict, locale: str = "en") -> str:
    """the document in another language: each segment replaced by its approved text (a missing segment keeps its English)"""
    ns, path = DOCS[doc]; text = open(os.path.join(L.REPO, *path.split("/")), encoding="utf-8", newline="").read()
    keys = list(entries_for(doc))
    if doc == "workbench_help":
        lines = text.split("\n"); segs = txt_segments(text)
        for k, (i, a, b, core, eng, targets, topic) in reversed(list(zip(keys, segs))):
            t = catalog.get(k, {}).get("text")
            if t is not None: lines[i] = lines[i][:a] + _txt_back(t, targets) + lines[i][b:]
        return "\n".join(lines)
    pairs = list(zip(keys, html_segments(text)))
    for k, (s, e, eng, originals, ch, kind) in reversed([p for p in pairs if p[1][5] not in ("text", "pre")]):   # picture descriptions first: they sit inside a block's tags
        t = catalog.get(k, {}).get("text")
        if t is not None: text = text[:s] + html.escape(t, quote=True) + text[e:]
    tkeys = [k for k, seg in pairs if seg[5] in ("text", "pre")]
    tsegs = [x for x in html_segments(text) if x[5] in ("text", "pre")]   # the blocks again, now holding the translated descriptions in their tags
    if len(tkeys) != len(tsegs): raise ValueError(f"{doc}: a translated picture description changed the document's blocks")
    for k, (s, e, eng, originals, ch, kind) in reversed(list(zip(tkeys, tsegs))):
        t = catalog.get(k, {}).get("text")
        if t is not None: text = text[:s] + _html_back(t, originals) + text[e:]
    return _terms_chapter(text, catalog, locale) if doc == "guide" else text

def contract_path(doc): ns, _ = DOCS[doc]; return os.path.join(L.CONTRACT_DIR, f"{ns}.help-{doc}.json")
def write(check: bool = False) -> list[str]:
    diffs = []
    for doc, (ns, _) in DOCS.items():
        body = json.dumps({"schema": "ccs-messages-contract/1", "namespace": ns, "part": f"help-{doc}", "generated_from": DOCS[doc][1], "messages": entries_for(doc)},
                          ensure_ascii=False, indent=1, sort_keys=True) + "\n"
        p = contract_path(doc); cur = open(p, encoding="utf-8", newline="").read() if os.path.exists(p) else None
        if cur != body:
            diffs.append(os.path.relpath(p, L.REPO))
            if not check: open(p, "w", encoding="utf-8", newline="\n").write(body)
    return diffs

if __name__ == "__main__":
    chk = "--check" in sys.argv; d = write(chk)
    for doc in DOCS:   # composing with the English of every segment gives the document back (Help: byte for byte)
        en = {k: {"text": e["en"]} for k, e in entries_for(doc).items()}
        orig = open(os.path.join(L.REPO, *DOCS[doc][1].split("/")), encoding="utf-8", newline="").read(); got = compose(doc, en)
        same = got == orig if doc == "workbench_help" else [x[2] for x in html_segments(got)] == [x[2] for x in html_segments(orig)]
        if not same: print(f"{doc}: composing English does not give the document back"); sys.exit(1)
    if chk and d: print("help contract parts differ from the documents: " + ", ".join(d)); sys.exit(1)
    print(("checked" if chk else "wrote") + f": {len(d)} part(s) {'differ' if chk else 'changed'}; " + ", ".join(f"{doc} {len(entries_for(doc))} segments" for doc in DOCS))
