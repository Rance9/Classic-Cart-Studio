"""Classic Cart Studio's one message source: the English message contract (locales/contract/<namespace>.json), the locale rules
(tools/l10n/rules.json) and the checks and formatting every renderer's generated adapter must agree with.

A message is a whole sentence (or label) with named placeholders {name}; a count chooses among plural forms and a fixed condition among
select forms, so no renderer assembles grammar from pieces. Contract entry:
  "<namespace>.<area>.<meaning>": {
     "en": "text with {name}" | {"plural": "<count placeholder>", "one": "...", "other": "..."} | {"select": "<placeholder>", "<case>": "...", ...},
           (a select value with no case of its own shows the "other" form, or without one the alphabetically last case: select_default)
     "placeholders": {"name": {"type": "text|number|count|path|date|autonym|product|key", "fills": "what the program puts there", "max_utf8_bytes": n}},
     "use": "interface" | "help" | "game-data",
     "consumers": [{"product": "...", "screen": "...", "when": "...", "source": "path/in/repo", "adapter": "optional: the generated adapter
                    the source reads (tools/l10n/generate.py adapter(): defaults by the source's type and folder)",
                    "reads": "optional: prefix, when the source reads every message under a prefix (a font's glyph coverage)"}],
     "renderers": ["web" | "python" | "wpf" | "native" | "inno" | "android" | "ios"],
     "max_utf8_bytes": n or null,          (native buffers: the payload bytes available, the terminator excluded)
     "markup": ["b", "a", ...],             (inline tags the text may carry; translations keep exactly these)
     "english_only": "why",                 (optional: text that stays canonical English in every language, such as the GitHub release
                                             page's administrative notes: never translated, never missing from a language)
     "relayed": true }                      (optional: another program, e.g. a console program, or the catalog pipeline in a game record,
                                             writes this English and the program that shows it finds the key by matching the English:
                                             reason(text); an unknown text is shown as is)
     "relayed_en": "..."                   (optional, with relayed: the English the other program writes, when the English shown for it
                                             differs: matching uses this text, people see "en"; the same placeholders; not for a native
                                             table, which matches by its English)
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import hashlib, json, os, re, unicodedata

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
CONTRACT_DIR = os.path.join(REPO, "locales", "contract")
RULES = json.load(open(os.path.join(HERE, "rules.json"), encoding="utf-8"))
LOCALES = RULES["locales"]
USES = ("interface", "help", "game-data")
PH_TYPES = ("text", "number", "count", "path", "date", "autonym", "product", "key")
MARKUP_OK = ("b", "i", "kbd", "br", "a", "code", "em", "strong", "span", "small", "sup", "sub", "u", "q", "mark", "abbr", "time", "img", "wbr")
VOID = ("br", "img", "wbr")   # inline tags that are never closed; a tag may carry an index (<a1>…</a1>) that pairs it with its original
KEY_RE = re.compile(r"^[a-z][a-z0-9_]*(\.[a-z0-9_]+){2,}$")
PH_RE = re.compile(r"\{([A-Za-z_][A-Za-z0-9_]*)\}")
TAG_RE = re.compile(r"</?([a-zA-Z]+)(\s[^>]*)?/?>")

def canon(v) -> bytes: return json.dumps(v, ensure_ascii=False, sort_keys=True, separators=(",", ":")).encode("utf-8")
def sha(v) -> str: return hashlib.sha256(canon(v)).hexdigest()

def load(contract_dir: str = CONTRACT_DIR) -> dict:
    """every namespace file, merged; a key may live in one file only and must start with that file's namespace"""
    out = {}
    for f in sorted(os.listdir(contract_dir)) if os.path.isdir(contract_dir) else []:
        if not f.endswith(".json"): continue
        d = json.load(open(os.path.join(contract_dir, f), encoding="utf-8"))
        ok_name = f == d.get("namespace", "") + ".json" or (d.get("part") and f == f"{d.get('namespace')}.{d['part']}.json")
        if d.get("schema") != "ccs-messages-contract/1" or not ok_name: raise ValueError(f"{f}: not a ccs-messages-contract/1 file for its namespace")
        for k, e in d["messages"].items():
            if k in out: raise ValueError(f"{k}: defined twice")
            out[k] = dict(e, _namespace=d["namespace"], _part=d.get("part") or "", _composed=bool(d.get("generated_from")))
    return out

_LOADED: dict | None = None
def T(key: str, locale: str = "en", catalog: dict | None = None, **args) -> str:
    """a message for programs that run from the repository (site and package builders): the contract's English, or the locale's
    approved catalog entry (read by the message's kind: catalog_value) when one is given; placeholders filled from args"""
    global _LOADED
    if _LOADED is None: _LOADED = load()
    e = _LOADED[key]
    return render(e, catalog_value(e, (catalog or {}).get(key), locale), args, locale)

META = ("en_sha256",)   # what a locale catalog row carries beside its text: never a form, whatever a select's cases are called

def form_names(entry: dict, locale: str = "en") -> list[str]:
    """the forms a message has in a locale, by the contract's kind of message: [""] for one text (a catalog row's "text"), the
    locale's plural categories for a plural, the English cases for a select (a case may be called "text": it is still a case)"""
    v = entry["en"]
    if isinstance(v, str): return [""]
    if "plural" in v: return list(RULES["plural"][locale]["categories"])
    return [c for c in v if c not in ("plural", "select")]

def catalog_value(entry: dict, row, locale: str):
    """a locale catalog row ({"text"} or its forms, with its en_sha256) as render() takes it, read by the contract's kind of message
    and never by which fields happen to be there: a text for one text, {form: text} for a plural (the locale's categories) or a select
    (the English cases); metadata is never a form. None (show the English) when there is no row or it has no usable text."""
    if not isinstance(row, dict) or entry.get("english_only"): return None   # English-only text is never read from a catalog
    if isinstance(entry["en"], str):
        t = row.get("text"); return t if isinstance(t, str) else None
    forms = {c: row[c] for c in form_names(entry, locale) if isinstance(row.get(c), str)}
    return forms or None

def relayed_pattern(en: str) -> tuple[str, list[str]]:
    """the anchored pattern that recognizes a relayed English message (each {placeholder} a lazy group) and the placeholder names in order;
    written with escapes every adapter's regular expressions read the same way"""
    parts, names, pos = [], [], 0
    for m in PH_RE.finditer(en):
        parts.append(re.escape(en[pos:m.start()])); parts.append("(.*?)"); names.append(m.group(1)); pos = m.end()
    parts.append(re.escape(en[pos:]))
    return "^" + "".join(parts) + "$", names

def relayed_literal(en: str) -> int:
    """how specific a relayed message is: the length of its English outside the placeholders"""
    return len(PH_RE.sub("", en))

def relayed_text(e: dict) -> str:
    """the English another program writes for a relayed message: its relayed_en when the English shown differs, otherwise its English"""
    return e.get("relayed_en") or e["en"]

def relayed_order(entries: dict) -> list[str]:
    """the relayed messages in the order every adapter tries them: the most specific first ("CCS HOME ended with a problem." before
    "{label} ended with a problem."), then by key"""
    return sorted((k for k, e in entries.items() if e.get("relayed") and isinstance(e["en"], str)), key=lambda k: (-relayed_literal(relayed_text(entries[k])), k))

def reason(text: str, entries: dict | None = None):
    """(key, args) for a relayed English message, or None when no relayed message matches (the text is then shown as written). The
    adapters that show it pass each value through once more (a label or a reason inside a notice is itself a relayed message)."""
    E = entries if entries is not None else load()
    for k in relayed_order(E):
        pat, names = relayed_pattern(relayed_text(E[k])); m = re.match(pat, text, re.S)
        if m: return k, dict(zip(names, m.groups()))
    return None

CALLS = [   # how each kind of source asks for a message by key (the key is group 1; a form of it for Setup/Android/XAML)
    (r"\.cs$", r"Msg\.T\(\s*(?:[^\"()]*\?\s*)?\"([a-z][a-z0-9_]*(?:\.[a-z0-9_]+){2,})\""),
    (r"\.(js|mjs|html|py)$", r"CCSL10N\.t\(\s*['\"]([a-z][a-z0-9_]*(?:\.[a-z0-9_]+){2,})['\"]"),
    (r"\.py$", r"\bT\(\s*['\"]([a-z][a-z0-9_]*(?:\.[a-z0-9_]+){2,})['\"]"),
    (r"\.(c|h|cpp)$", r"ccs_l10n(?:_count)?\(\s*\"([a-z][a-z0-9_]*(?:\.[a-z0-9_]+){2,})\"(?!\s*[A-Za-z_\"])"),   # not a prefix joined to a macro's argument
    (r"(^|/)[^./]+$|\.sh$", r"ccs_msg(?:_count)?\s+['\"]?([a-z][a-z0-9_]*(?:\.[a-z0-9_]+){2,})"),
]
def key_forms(key: str, source: str) -> list[str]:
    """the spellings of a key a source uses: as written, or with dots as underscores (XAML X.*, Setup {cm:…}, Android R.string.…)"""
    u = key.replace(".", "_")
    if source.endswith(".xaml"): return ["X." + u]
    if source.endswith(".iss"): return ["cm:" + u, "CustomMessage('" + u + "')", "'" + u + "'", 'Msg("' + u + '")', 'Msg("' + u + '_" + ']   # the last: a select per edition
    if source.endswith(".java"): return ["R.string." + u, '"' + key + '"']   # a plain class names the key; the activity maps it to R.string
    return [key]

def _literals(t: str, py: bool) -> set:
    """the string literals of a source (comments skipped, so an apostrophe in a comment does not pair with a quote)"""
    out, j, n = set(), 0, len(t)
    while j < n:
        ch = t[j]
        if ch in "\"'" or (ch == "`" and not py):
            e = _skip_str(t, j, py); w = 3 if py and t.startswith(ch * 3, j) else 1; body = t[j + w:max(j + w, e - w)]
            out.add(body); pre = t[max(0, j - 2):j]
            if ch == "`" or (not py and "$" in pre) or (py and re.search(r"(^|[^\w])[rR]?[fF][rR]?$", " " + pre)):   # its {code} holds strings too
                d = 0; s0 = 0
                for i, x in enumerate(body):
                    if x == "{": d += 1; s0 = i + 1 if d == 1 else s0
                    elif x == "}" and d:
                        d -= 1
                        if d == 0: out |= _literals(body[s0:i], py)
            j = max(e, j + 1); continue
        if not py and t.startswith("//", j): k = t.find("\n", j); j = n if k < 0 else k; continue
        if not py and t.startswith("/*", j): k = t.find("*/", j + 2); j = n if k < 0 else k + 2; continue
        if py and ch == "#": k = t.find("\n", j); j = n if k < 0 else k; continue
        k = j - 1
        while not py and ch == "/" and k >= 0 and t[k] in " \t\r\n": k -= 1
        if not py and ch == "/" and (t[k] if k >= 0 else "(") in "(,=:[!&|?{};":   # a regular expression literal: its quotes are not strings
            k, cls = j + 1, False
            while k < n and t[k] != "\n":
                if t[k] == "\\": k += 2; continue
                if t[k] == "[": cls = True
                elif t[k] == "]": cls = False
                elif t[k] == "/" and not cls: break
                k += 1
            j = k + 1; continue
        j += 1
    return out

def _asked_in_pieces(key: str, source: str, t: str, by_prefix: bool, cache: dict) -> bool:
    """a key the source builds from quoted pieces: a prefix of the key that names its namespace and area (ending in '.' or '_', as
    `#define TT(k) ccs_l10n("player.gp_session." k)` or `T(k + "_label")` write it), then the rest as at most three quoted pieces of the
    same source, each at least two characters. by_prefix: the consumer reads every message under a prefix (a font's glyph coverage),
    so the prefix alone is the ask."""
    if source not in cache: cache[source] = _literals(t, source.endswith(".py"))
    q = cache[source]
    for i in range(len(key) - 1, 0, -1):
        p, rest = key[:i + 1], key[i + 1:]
        if p[-1] not in "._" or "." not in p.rstrip("._") or p not in q: continue
        if by_prefix or not rest: return True
        reach = {0: 0}   # position in rest -> fewest pieces to get there
        for a in range(len(rest)):
            if a not in reach or reach[a] >= 3: continue
            for b in range(a + 2, len(rest) + 1):
                if rest[a:b] in q and reach.get(b, 9) > reach[a] + 1: reach[b] = reach[a] + 1
        if len(rest) in reach: return True
    return False

def wiring_errors(entries: dict, repo: str = REPO) -> list[str]:
    """every keyed message is asked for by the source each consumer names (relayed and composed messages excepted: their source writes
    the English, or the document is the source), and every key a source asks for exists"""
    errs, texts, lits = [], {}, {}
    def text(p):
        if p not in texts:
            f = os.path.join(repo, *p.split("/")); texts[p] = open(f, encoding="utf-8", errors="replace").read() if os.path.isfile(f) else None
            if texts[p] and "/* ccs-l10n:begin */" in texts[p]:   # a script's generated block lists every key it carries: that is not an ask
                texts[p] = re.sub(r"/\* ccs-l10n:begin \*/.*?/\* ccs-l10n:end \*/", "", texts[p], flags=re.S)
        return texts[p]
    for k, e in sorted(entries.items()):
        if e.get("relayed") or e.get("_composed"): continue
        for c in e.get("consumers") or []:
            s = c.get("source")
            if not s: continue
            if s.endswith(".css") and str(c.get("adapter", "")).endswith(".js"): s = c["adapter"]   # a stylesheet's word: the script that sets it asks
            t = text(s)
            if t is None: errs.append(f"{k}: its source {s} does not exist"); continue
            if not any(f in t for f in key_forms(k, s)) and not _asked_in_pieces(k, s, t, c.get("reads") == "prefix", lits):
                errs.append(f"{k}: not asked for in {s}")
    srcs = sorted({c["source"] for e in entries.values() for c in e.get("consumers") or [] if c.get("source")})
    for s in srcs:
        t = text(s) or ""
        for pat_file, pat in CALLS:
            if not re.search(pat_file, s): continue
            for m in re.finditer(pat, t):
                if m.group(1) not in entries: errs.append(f"{s}: asks for {m.group(1)}, which the contract does not have")
    return errs

# ---- the values a call passes: a missing or misnamed placeholder would show "{name}" on screen -----------------------------------
CALL_ARGS = [   # (source file pattern, the call up to its '(', how the values are named)
    (r"\.cs$", r"\bMsg\.T\(", "pairs"),             # Msg.T("key", "name", value, …)
    (r"\.(js|mjs|html)$", r"\bCCSL10N\.t\(", "object"),   # CCSL10N.t('key', {name: value, …})
    (r"\.py$", r"(?<![\w.])(?:l10n\.|L\.|ccs_l10n\.)?T\(", "kwargs"),   # T("key", name=value, …)
]

def _skip_str(t: str, j: int, py: bool) -> int:
    """the index just after the string literal that starts at t[j] (C# verbatim/interpolated, JS template and Python forms)"""
    q, n, pre = t[j], len(t), t[max(0, j - 2):j]
    if py and t.startswith(q * 3, j):
        k = j + 3
        while k < n and not t.startswith(q * 3, k): k += 2 if t[k] == "\\" else 1
        return min(n, k + 3)
    verb = not py and q == '"' and "@" in pre
    interp = q == "`" or (not py and q == '"' and "$" in pre) or (py and re.search(r"(^|[^\w])[rR]?[fF][rR]?$", " " + pre) is not None)
    j += 1
    while j < n:
        ch = t[j]
        if ch == "\\" and not verb: j += 2; continue
        if ch == q:
            if verb and t.startswith(q * 2, j): j += 2; continue
            return j + 1
        if interp and q == "`" and t.startswith("${", j):
            k = _scan_to(t, j + 2, py); j = n if k < 0 else k + 1; continue
        if interp and q != "`" and ch == "{":
            if t.startswith("{{", j): j += 2; continue
            k = _scan_to(t, j + 1, py); j = n if k < 0 else k + 1; continue
        if ch == "\n" and q != "`" and not verb: return j
        j += 1
    return n

def _scan_to(t: str, j: int, py: bool) -> int:
    """from just after an opening bracket, the index of its closing bracket (strings and comments skipped); -1 when it never closes"""
    depth, n = 1, len(t)
    while j < n:
        ch = t[j]
        if ch in "\"'`" and not (py and ch == "`"): j = _skip_str(t, j, py); continue
        if not py and t.startswith("//", j): k = t.find("\n", j); j = n if k < 0 else k; continue
        if not py and t.startswith("/*", j): k = t.find("*/", j + 2); j = n if k < 0 else k + 2; continue
        if py and ch == "#": k = t.find("\n", j); j = n if k < 0 else k; continue
        if ch in "([{": depth += 1
        elif ch in ")]}":
            depth -= 1
            if depth == 0: return j
        j += 1
    return -1

def _split_args(s: str, py: bool) -> list[str]:
    """the top-level comma-separated parts of an argument list"""
    parts, depth, j, start, n = [], 0, 0, 0, len(s)
    while j < n:
        ch = s[j]
        if ch in "\"'`" and not (py and ch == "`"): j = _skip_str(s, j, py); continue
        if ch in "([{": depth += 1
        elif ch in ")]}": depth -= 1
        elif ch == "," and depth == 0: parts.append(s[start:j].strip()); start = j + 1
        j += 1
    if s[start:].strip(): parts.append(s[start:].strip())
    return parts

_LIT = r"""^(?:"([a-z][a-z0-9_]*(?:\.[a-z0-9_]+){2,})"|'([a-z][a-z0-9_]*(?:\.[a-z0-9_]+){2,})')$"""

def call_values(t: str, source: str) -> list[tuple]:
    """each message call in a source whose values can be read: (line, [keys], conditional key?, {name: the expression passed} or
    None when the values are built at run time)"""
    out, py = [], source.endswith(".py")
    for pat_file, pat, how in CALL_ARGS:
        if not re.search(pat_file, source): continue
        for m in re.finditer(pat, t):
            end = _scan_to(t, m.end(), py)
            if end < 0: continue
            args = _split_args(t[m.end():end], py)
            if not args: continue
            line = t.count("\n", 0, m.start()) + 1
            lit = re.match(_LIT, args[0])
            if lit: keys, cond = [lit.group(1) or lit.group(2)], False
            else:
                keys = [a or b for a, b in re.findall(r"""(?<![\w.])"([a-z][a-z0-9_]*(?:\.[a-z0-9_]+){2,})"|'([a-z][a-z0-9_]*(?:\.[a-z0-9_]+){2,})'""", args[0])]
                if not keys or "?" not in args[0]: continue   # a key chosen at run time: nothing to compare here
                cond = True
            names: dict | None = {}
            mode = "object" if how == "kwargs" and len(args) == 2 and args[1].startswith("{") else how   # a page script in a Python file (T = CCSL10N.t)
            if mode == "pairs":
                rest = args[1:]
                if len(rest) % 2: names = None   # an array or a computed list of values
                else:
                    for i in range(0, len(rest), 2):
                        nm = re.match(r'^"([A-Za-z_][A-Za-z0-9_]*)"$', rest[i])
                        if not nm: names = None; break
                        names[nm.group(1)] = rest[i + 1]
            elif mode == "object":
                if len(args) > 2: names = None
                elif len(args) == 2:
                    o = args[1]
                    if not (o.startswith("{") and o.endswith("}")): names = None
                    else:
                        for p in _split_args(o[1:-1], False):
                            nm = re.match(r"""^['"]?([A-Za-z_$][\w$]*)['"]?\s*(:|$)""", p)
                            if not nm or p.startswith("..."): names = None; break
                            names[nm.group(1)] = p.split(":", 1)[1].strip() if nm.group(2) == ":" else nm.group(1)
            else:
                positional = 0
                for p in args[1:]:
                    if p.startswith("**"): names = None; break
                    nm = re.match(r"^([A-Za-z_]\w*)\s*=(?!=)", p)
                    if nm: names[nm.group(1)] = p[nm.end():].strip()
                    else: positional += 1
                if names == {} and positional: names = None   # values in a variable (a page script's T('key', values)), or locale/catalog only
            out.append((line, keys, cond, names))
    return out

def call_errors(entries: dict, repo: str = REPO) -> tuple[list[str], dict]:
    """every call whose values can be read passes its message's placeholders (those in every form, and a plural or select argument)
    and no name the message does not have; a call that builds its values at run time is counted, not compared"""
    errs, stats = [], {"calls": 0, "compared": 0, "values_at_run_time": 0}
    srcs = sorted({c["source"] for e in entries.values() for c in e.get("consumers") or [] if c.get("source")})
    for s in srcs:
        f = os.path.join(repo, *s.split("/"))
        if not os.path.isfile(f): continue
        t = open(f, encoding="utf-8", errors="replace").read()
        for line, keys, cond, names in call_values(t, s):
            stats["calls"] += 1
            if names is None: stats["values_at_run_time"] += 1; continue
            stats["compared"] += 1
            for k in keys:
                e = entries.get(k)
                if not e: continue
                ph = set(e.get("placeholders") or {}); v = e["en"]
                need = set.intersection(*[set(PH_RE.findall(x)) for x in branches(v).values()]) & ph
                if isinstance(v, dict): need.add(v.get("plural") or v.get("select"))
                given = set(names)
                if need - given: errs.append(f"{s}:{line}: {k} is not given {sorted(need - given)}")
                if not cond and given - ph: errs.append(f"{s}:{line}: {k} is given {sorted(given - ph)}, which it does not have")
                if isinstance(v, dict) and "select" in v and v["select"] in names:
                    for lit in select_literals(names[v["select"]]):
                        if lit not in branches(v): errs.append(f"{s}:{line}: {k} is given {v['select']}={lit!r}, which is not one of its forms")
    return errs, stats

_STR = r"""(?:"([^"\\]*)"|'([^'\\]*)')"""
def select_literals(expr: str) -> list[str]:
    """the case names a select's value can take when the source writes them: a literal, or the two literal branches of a condition
    (c ? "a" : "b", or "a" if c else "b"); [] when the value is computed"""
    x = expr.strip()
    for pat in (rf"^{_STR}$", rf"\?\s*{_STR}\s*:\s*{_STR}$", rf"^{_STR}\s+if\s+.+\s+else\s+{_STR}$"):
        m = re.search(pat, x, re.S)
        if m: return [a if a is not None else b for a, b in zip(m.groups()[0::2], m.groups()[1::2]) if a is not None or b is not None]
    return []

def branches(v) -> dict:
    """the text forms of a message value: {"": text} or its plural/select forms"""
    if isinstance(v, str): return {"": v}
    return {k: t for k, t in v.items() if k not in ("plural", "select")}

def english_id(e) -> str: return sha(e["en"])
def context_id(e) -> str: return sha({k: e.get(k) for k in ("en", "placeholders", "use", "consumers", "max_utf8_bytes", "markup")})
def digest(entries: dict) -> str: return sha({k: {kk: vv for kk, vv in e.items() if not kk.startswith("_")} for k, e in sorted(entries.items())})

def _markup_errors(where, text, markup):
    """allowed inline tags only, no attribute on any tag (br included), properly nested and closed"""
    errs, stack = [], []
    for m in re.finditer(r"<(/?)([a-zA-Z][a-zA-Z0-9]*)([^>]*)>", text):
        close, tag, rest = m.group(1) == "/", m.group(2).lower(), m.group(3)
        base = re.sub(r"\d+$", "", tag)
        if base not in markup: errs.append(f"{where}: markup <{tag}> not allowed for this key"); continue
        if rest.strip() not in ("", "/"): errs.append(f"{where}: markup attributes are not allowed (<{tag}{rest}>)"); continue
        if base in VOID: continue
        if close:
            if not stack or stack[-1] != tag: errs.append(f"{where}: </{tag}> does not close the innermost open tag"); continue
            stack.pop()
        else: stack.append(tag)
    if stack: errs.append(f"{where}: unclosed markup {stack}")
    if re.search(r"<(?![/a-zA-Z])|<[^>]*$", text): errs.append(f"{where}: a stray '<'")
    return errs

def markup_signature(text: str) -> dict:
    """the markup a text carries as every translation of it keeps it: each tag (with its index: <a1> is its own link, not <a2>) with
    the tag it sits in, counted. Words and tags may change order; a tag may not vanish, appear twice, change index or move into another
    tag. (Pairs, nesting and attributes are _markup_errors' checks.)"""
    out, stack = {}, []
    for m in re.finditer(r"<(/?)([a-zA-Z][a-zA-Z0-9]*)([^>]*)>", text):
        close, tag = m.group(1) == "/", m.group(2).lower()
        if close:
            if stack and stack[-1] == tag: stack.pop()
            continue
        s = (tag, stack[-1] if stack else ""); out[s] = out.get(s, 0) + 1
        if re.sub(r"\d+$", "", tag) not in VOID: stack.append(tag)
    return out

def _signature_text(sig: dict) -> str:
    return ", ".join(f"<{t}>" + (f" in <{p}>" if p else "") + (f" x{n}" if n > 1 else "") for (t, p), n in sorted(sig.items())) or "none"

def protected_spans(text: str) -> list[str]:
    """the protected names in a text, longest first and not overlapping (rules.json protected_names): kept exactly in every language"""
    names = sorted(RULES.get("protected_names", []), key=len, reverse=True); found = []; taken = [False] * len(text)
    for n in names:
        for m in re.finditer(r"(?<![A-Za-z0-9])" + re.escape(n) + r"(?![A-Za-z0-9])", text):
            if not any(taken[m.start():m.end()]): found.append(n); taken[m.start():m.end()] = [True] * (m.end() - m.start())
    return sorted(found)

def _text_errors(where, text, declared, markup, limit, ph_spec):
    errs = []
    if unicodedata.normalize("NFC", text) != text: errs.append(f"{where}: not NFC")
    if re.search(r"[\x00-\x09\x0b-\x1f\x7f​-‍⁠﻿]", text): errs.append(f"{where}: control or invisible character")
    used = PH_RE.findall(text)
    for u in used:
        if u not in declared: errs.append(f"{where}: undeclared placeholder {{{u}}}")
    stripped = PH_RE.sub("", text)
    if "{" in stripped or "}" in stripped: errs.append(f"{where}: a brace that is not a placeholder")
    errs += _markup_errors(where, text, markup)
    opened = sorted(t.lower() for t in re.findall(r"<([a-zA-Z]+)", text) if t.lower() != "br")
    if limit is not None:
        budget = sum(int(ph_spec.get(u, {}).get("max_utf8_bytes", 0)) for u in used)
        n = len(PH_RE.sub("", text).encode("utf-8")) + budget
        if n > limit: errs.append(f"{where}: {n} UTF-8 bytes with placeholder budgets, over the {limit}-byte buffer")
    return errs, set(used), sorted(opened)

def validate_contract(entries: dict) -> list[str]:
    errs = []
    for k, e in sorted(entries.items()):
        if not KEY_RE.match(k) or not k.startswith(e["_namespace"] + "."): errs.append(f"{k}: key name"); continue
        if e.get("use") not in USES: errs.append(f"{k}: use must be one of {USES}")
        if not e.get("consumers"): errs.append(f"{k}: no consumer (where and when it is shown)")
        for c in e.get("consumers") or []:
            a = c.get("adapter")
            if a and not a.endswith((".js", ".g.cs", ".h", ".py", ".sh", ".iss", ".xml", ".strings")): errs.append(f"{k}: adapter {a} is not a generated adapter type")
            if a and a.endswith(".sh") and not a.endswith("ccs-messages.sh"): errs.append(f"{k}: a console package's message table is named ccs-messages.sh")
        ph = e.get("placeholders") or {}
        for n, s in ph.items():
            if s.get("type") not in PH_TYPES or not s.get("fills"): errs.append(f"{k}: placeholder {n} needs a type and what fills it")
        if "english_only" in e and (not isinstance(e["english_only"], str) or not e["english_only"].strip()): errs.append(f"{k}: english_only names why the text stays English")
        if e.get("relayed") and (not isinstance(e.get("en"), str) or e.get("use") != "interface"): errs.append(f"{k}: a relayed message is one interface sentence (no plural/select)")
        if "relayed_en" in e and (not e.get("relayed") or not isinstance(e.get("en"), str) or not isinstance(e["relayed_en"], str) or not e["relayed_en"].strip()
                                   or set(PH_RE.findall(e["relayed_en"])) != set(PH_RE.findall(e["en"])) or "native" in (e.get("renderers") or [])):
            errs.append(f"{k}: relayed_en is the recorded English of a relayed sentence, with the same placeholders, outside a native table")
        markup = [m for m in e.get("markup") or []]
        if any(m not in MARKUP_OK for m in markup): errs.append(f"{k}: markup list")
        v = e.get("en"); bs = branches(v) if v is not None else {}
        if not bs: errs.append(f"{k}: no English"); continue
        if isinstance(v, dict):
            if "plural" in v:
                if v["plural"] not in ph or ph[v["plural"]]["type"] not in ("count", "number"): errs.append(f"{k}: plural argument must be a count placeholder")
                if set(bs) != set(RULES["plural"]["en"]["categories"]): errs.append(f"{k}: English plural forms must be exactly {RULES['plural']['en']['categories']}")
                fs = list(bs.values())   # the forms differ only by number: the same names and markup in each (each language's forms keep them)
                if any(protected_spans(x) != protected_spans(fs[0]) for x in fs): errs.append(f"{k}: a plural's forms must name the same protected names")
                if any(markup_signature(x) != markup_signature(fs[0]) for x in fs): errs.append(f"{k}: a plural's forms must carry the same markup")
            elif "select" in v:
                if v["select"] not in ph: errs.append(f"{k}: select argument must be a placeholder")
                if len(bs) < 2: errs.append(f"{k}: a select needs at least two cases")
                if any(c in META for c in bs): errs.append(f"{k}: a select case may not have a catalog metadata name ({', '.join(META)})")
            else: errs.append(f"{k}: a value object must be a plural or a select")
        used_all = set()
        for b, t in bs.items():
            te, used, _ = _text_errors(f"{k}[{b}]" if b else k, t, ph, markup, e.get("max_utf8_bytes"), ph)
            errs += te; used_all |= used
        sel = v.get("plural") or v.get("select") if isinstance(v, dict) else None
        for n in ph:
            if n not in used_all and n != sel: errs.append(f"{k}: placeholder {n} declared but never used")
    return errs

def validate_locale(entries: dict, locale: str, cat: dict, glyphs: set | None = None) -> list[str]:
    """a locale catalog {key: {"text"|plural/select forms, "en_sha256"}} against the contract: complete, the forms its kind of message
    has in this locale (nothing else but its metadata), each form's placeholders, protected names and markup as its own English form has
    them, NFC, byte limits, current English, and (when given) every character drawable"""
    errs = []
    if locale not in LOCALES: return [f"{locale}: not a supported locale"]
    eng = {k for k, e in entries.items() if e.get("english_only")}   # English in every language: never missing, never translated
    for k in sorted(set(entries) - set(cat) - eng): errs.append(f"{locale}:{k}: missing")
    for k in sorted(set(cat) - set(entries)): errs.append(f"{locale}:{k}: not in the contract")
    for k in sorted(set(entries) & set(cat)):
        e, t = entries[k], cat[k]
        if k in eng and locale != "en": errs.append(f"{locale}:{k}: English-only text ({e['english_only']}), never translated"); continue
        if not isinstance(t, dict): errs.append(f"{locale}:{k}: not a catalog row"); continue
        if t.get("en_sha256") != english_id(e): errs.append(f"{locale}:{k}: translated from other English (stale)")
        ev = e["en"]; ph = e.get("placeholders") or {}
        # the row's forms, read by the contract's kind of message (catalog_value): "text" is one text's field and also a select case
        # (player.game_package.wrong_type selects a text file); a plural has the locale's categories; metadata is never a form
        names = form_names(e, locale); field = {n: (n or "text") for n in names}
        kind = "plural" if isinstance(ev, dict) and "plural" in ev else "select" if isinstance(ev, dict) else None
        allowed = set(field.values()) | set(META) | ({kind} if kind and t.get(kind) == ev[kind] else set())
        got = {n: t[f] for n, f in field.items() if isinstance(t.get(f), str)}
        if set(t) - allowed or len(got) != len(names):
            errs.append(f"{locale}:{k}: forms {sorted(set(t) - set(META) - ({kind} if kind else set()))} but {sorted(field.values())} needed"); continue
        eb = branches(ev)
        optional = set(e.get("optional_placeholders") or [])   # a form may leave these out (declared in the contract)
        if kind == "plural": need_all = set.intersection(*(set(PH_RE.findall(x)) for x in eb.values())) - optional
        for b, s in got.items():
            # what this form must keep: one text's English; a select case's own English case (a name or a link one case has is not
            # required in another); any English plural form (they name the same names and carry the same markup: validate_contract)
            ref = ev if kind is None else eb[b] if kind == "select" else eb["other"]
            where = f"{locale}:{k}[{b}]" if b else f"{locale}:{k}"
            te, used, _ = _text_errors(where, s, ph, e.get("markup") or [], e.get("max_utf8_bytes"), ph)
            errs += te
            if kind is None: want_ph = set(PH_RE.findall(ev))
            elif kind == "plural": want_ph = need_all
            else: want_ph = set(PH_RE.findall(eb[b])) - optional
            if want_ph - used: errs.append(f"{where}: placeholder(s) {sorted(want_ph - used)} missing")
            if kind is None and used - want_ph: errs.append(f"{locale}:{k}: placeholders {sorted(used)} differ from English {sorted(want_ph)}")
            have = protected_spans(s)
            for p in protected_spans(ref):
                if p not in have: errs.append(f"{where}: the protected name {p!r} must stay exactly as written")
            want_sig, sig = markup_signature(ref), markup_signature(s)
            if sig != want_sig: errs.append(f"{where}: markup differs from the English (needs {_signature_text(want_sig)}; has {_signature_text(sig)})")
            if glyphs is not None:
                miss = sorted({c for c in PH_RE.sub("", s) if not c.isspace() and ord(c) not in glyphs})
                if miss: errs.append(f"{locale}:{k}: no glyph for {''.join(miss)}")
    return errs

def font_codepoints(path: str) -> set:
    """the code points a TrueType/OpenType font maps (cmap format 4 and 12 subtables)"""
    import struct
    b = open(path, "rb").read(); n = struct.unpack_from(">H", b, 4)[0]; tables = {}
    for i in range(n):
        tag, _, off, ln = struct.unpack_from(">4sIII", b, 12 + 16 * i); tables[tag] = off
    c = tables[b"cmap"]; cps = set(); nsub = struct.unpack_from(">H", b, c + 2)[0]
    for i in range(nsub):
        _, _, off = struct.unpack_from(">HHI", b, c + 4 + 8 * i); o = c + off; fmt = struct.unpack_from(">H", b, o)[0]
        if fmt == 4:
            segx2 = struct.unpack_from(">H", b, o + 6)[0]; segs = segx2 // 2
            ends = struct.unpack_from(f">{segs}H", b, o + 14); starts = struct.unpack_from(f">{segs}H", b, o + 16 + segx2)
            deltas = struct.unpack_from(f">{segs}h", b, o + 16 + 2 * segx2); ro = o + 16 + 3 * segx2; ranges = struct.unpack_from(f">{segs}H", b, ro)
            for si in range(segs):
                for cp in range(starts[si], ends[si] + 1):
                    if cp == 0xFFFF: continue
                    if ranges[si] == 0: g = (cp + deltas[si]) & 0xFFFF
                    else:
                        ga = ro + 2 * si + ranges[si] + 2 * (cp - starts[si]); g = struct.unpack_from(">H", b, ga)[0]
                        if g: g = (g + deltas[si]) & 0xFFFF
                    if g: cps.add(cp)
        elif fmt == 12:
            ng = struct.unpack_from(">I", b, o + 12)[0]
            for gi in range(ng):
                a, z, g0 = struct.unpack_from(">III", b, o + 16 + 12 * gi)
                cps.update(range(a, z + 1))
    return cps

def renderer_glyphs(renderer: str) -> set:
    """what a renderer can draw with the bundled faces (the role faces plus Noto Sans and Noto Sans CJK JP as fallbacks)"""
    fonts = os.path.join(HERE, "fonts")
    paths = [os.path.join(fonts, "NotoSans-Regular.ttf"), os.path.join(fonts, "NotoSansCJKjp-Regular.otf")]
    if renderer in ("native", "web", "python"): paths.append(os.path.join(REPO, "tools", "companion", "native_home", "fonts", "Barlow-Regular.ttf"))
    out = set()
    for p in paths:
        if os.path.exists(p): out |= font_codepoints(p)
    return out | {0x20, 0x0A}

# ---- plural rules (CLDR integer operands) ---------------------------------------------------------------------------------------
def _cond(expr: str, i: int) -> bool:
    for alt in expr.split(" or "):
        ok = True
        for part in alt.split(" and "):
            m = re.match(r"^i(?: % (\d+))? (=|!=) ([\d.,]+)$", part.strip())
            if not m: raise ValueError("rule " + part)
            v = i % int(m.group(1)) if m.group(1) else i
            hit = any((lambda a, b: a <= v <= b)(*map(int, r.split(".."))) if ".." in r else v == int(r) for r in m.group(3).split(","))
            ok &= hit if m.group(2) == "=" else not hit
        if ok: return True
    return False
def plural_category(locale: str, n: int) -> str:
    r = RULES["plural"][locale]; i = abs(int(n))
    for c in r["categories"]:
        if c != "other" and _cond(r[c], i): return c
    return "other"

def round_decimal(digits: str, d: int) -> tuple[str, str]:
    """a non-negative decimal string rounded to d places, half away from zero, carrying into the whole part: (whole, fraction)"""
    w, _, f = digits.partition("."); f = f + "0" * (d + 1); keep = list(w + f[:d])
    if f[d] >= "5":
        i = len(keep) - 1
        while i >= 0 and keep[i] == "9": keep[i] = "0"; i -= 1
        if i < 0: keep.insert(0, "1")
        else: keep[i] = str(int(keep[i]) + 1)
    k = "".join(keep); whole, frac = (k[:len(k) - d] or "0"), (k[len(k) - d:] if d else "")
    return whole.lstrip("0") or "0", frac

def _shortest(n) -> str:
    """the shortest decimal form of a number (what people read), never exponent notation"""
    from decimal import Decimal
    return format(Decimal(repr(float(n))) if isinstance(n, float) else Decimal(int(n)), "f")

def format_number(locale: str, n, decimals: int = 0) -> str:
    """the locale's digits, grouping and decimal mark; exactly `decimals` places, rounded half away from zero (the placeholder's type
    says how many: count 0; number its own "decimals", 0 by default)"""
    s = RULES["numbers"][locale]; raw = _shortest(n); neg = raw.startswith("-")
    whole, frac = round_decimal(raw.lstrip("-"), decimals)
    if neg and set(whole + frac) <= {"0"}: neg = False
    if len(whole) >= 4 and (len(whole) >= 5 or s["min_grouping"] == 1):
        g = []
        while len(whole) > 3: g.insert(0, whole[-3:]); whole = whole[:-3]
        whole = s["group"].join([whole] + g)
    return ("-" if neg else "") + whole + (s["decimal"] + frac if frac else "")

def format_size(locale: str, nbytes: int) -> str:
    """decimal units from the exact byte count: under 1,000 the bytes, otherwise one decimal below 100 units and whole units above"""
    u = RULES["size_units"][locale]; nbytes = int(nbytes)
    if nbytes < 1000: return f"{format_number(locale, nbytes)} {u[0]}"
    digits = str(nbytes); k = min(4, (len(digits) - 1) // 3)
    while True:
        cut = len(digits) - 3 * k; exact = digits[:cut] + "." + digits[cut:]          # the exact value in that unit, as decimal digits
        d = 1 if len(exact.split(".")[0]) <= 2 else 0                               # one decimal below 100 units
        whole, frac = round_decimal(exact, d)
        if len(whole) >= 4 and k < 4: k += 1; continue                               # 999.96 KB rounds to 1,000 KB: say 1.0 MB
        if d and len(whole) >= 3: d = 0; whole, frac = round_decimal(exact, 0)        # 99.96 rounds to 100.0: whole units
        return f"{format_number(locale, int(whole)) if not frac else format_number(locale, float(whole + '.' + frac), 1)} {u[k]}"

def native_upper(c: str) -> str:
    """the capital CCS HOME draws for one character (its legends, map signs and shelf titles): the Unicode capital when the character is
    a Latin, Greek or Cyrillic letter (up to U+04FF) whose capital is one letter no longer in UTF-8; any other character as it is (ß stays
    ß: its capital is two letters). The package's fonts and the console's runtime (generate.py: ccs_l10n_upper) use this same rule."""
    if len(c) != 1 or ord(c) > 0x4FF: return c
    u = c.upper()
    return u if len(u) == 1 and u != c and ord(u) <= 0x4FF and len(u.encode("utf-8")) <= len(c.encode("utf-8")) else c

def select_default(v: dict) -> str:
    """the form a select shows for a value it has no case for: its "other" form, or else its alphabetically last case (the review
    export writes that form as ICU's other); the same in every adapter, never an error and never a key on screen. v is the contract's
    English select (its cases name the forms; a catalog row's metadata is never one)."""
    cases = [c for c in v if c not in ("plural", "select")]
    return "other" if "other" in cases else max(cases)

def render(entry: dict, value, args: dict, locale: str = "en") -> str:
    """one message with its arguments. value: the locale's own text for it (catalog_value), or None for the contract's English. A plural
    chooses its form by the rules of the language its words are in (English words by English rules, even when the person's language
    is another); a select chooses among the contract's cases only. Numbers and counts are written in the locale's format."""
    ev = entry["en"]; lang = locale if value is not None else "en"
    v = value if value is not None else ev
    if isinstance(ev, dict):
        forms = v if isinstance(v, dict) else {}
        if "plural" in ev: t = forms.get(plural_category(lang, int(args[ev["plural"]])))
        else:
            c = str(args[ev["select"]]); cases = [x for x in ev if x not in ("plural", "select")]
            t = forms.get(c if c in cases else select_default(ev))
        if not isinstance(t, str):
            if value is not None: return render(entry, None, args, locale)   # a row without this form: the English
            raise KeyError(f"the English has no form for {args}")
    else: t = v if isinstance(v, str) else ev
    ph = entry.get("placeholders") or {}
    def sub(m):
        n = m.group(1); a = args[n]
        t = ph.get(n, {}).get("type")
        if t in ("number", "count") and isinstance(a, (int, float)) and not isinstance(a, bool): return format_number(locale, a, 0 if t == "count" else int(ph[n].get("decimals", 0)))
        return str(a)   # text, keys, IDs and paths stay exactly as given, even when they are numbers
    return PH_RE.sub(sub, t)

# ---- bounded native table (ccs-l10n table 1): what a native program reads; generated, never hand-edited --------------------------
def ccsl_bytes(locale: str, items: dict) -> bytes:
    """'CCSL' | u8 version 1 | u8 len(locale) | locale | u16 count | count x (u32 fnv1a(key), u32 offset, u16 length) | UTF-8 strings each
    NUL-terminated; records sorted by hash (keys with equal hashes are refused at generation)"""
    import struct
    recs = []; blob = bytearray(); seen = {}
    for k in sorted(items):
        h = 2166136261
        for b in k.encode("utf-8"): h = ((h ^ b) * 16777619) & 0xFFFFFFFF
        if h in seen: raise ValueError(f"hash collision {k} {seen[h]}")
        seen[h] = k; t = items[k].encode("utf-8")
        if b"\0" in t: raise ValueError(k + ": NUL in text")
        recs.append((h, len(blob), len(t))); blob += t + b"\0"
    recs.sort()
    head = b"CCSL" + bytes([1, len(locale)]) + locale.encode("ascii") + struct.pack("<H", len(recs))
    return head + b"".join(struct.pack("<IIH", h, o, n) for h, o, n in recs) + bytes(blob)
