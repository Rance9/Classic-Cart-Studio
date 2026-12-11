"""The shared glossary (tools/rom-pipeline/studio/glossary.json) as keyed messages. Classic Cart Studio's explained words (studio/glossary.js)
and CCS Console Workbench (WorkbenchGlossary.cs, Help's Glossary and its explained words) read the same file. The English file stays the
source: this module gives each text people read a stable key, studio.studio_glossary.<term>.<field>, writes them as the glossary's part of the
message contract (locales/contract/studio.studioa-glossary.json) and composes the file in another language from its approved texts.
  keyed     word, text, detail, tech (the technical name after "Technical name:") and each of forms (the words that get the dotted
            underline in a sentence: a translation writes them exactly as the translated sentences do), one message per form
  kept      a protected name alone (rules.json protected_names) or another project's name alone, a file extension alone (".zip"), and the
            fields programs read: schema, note, key, scope, filekind (the Workbench's name for a kind of file)
  python tools/l10n/compose_studioa.py [--check]      (--check: the contract part equals the glossary's texts, and composing English gives
                                                        the file back byte for byte)
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import json, os, re, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import l10n as L
SRC = "tools/rom-pipeline/studio/glossary.json"
NS, PART, PREFIX = "studio", "studioa-glossary", "studio.studio_glossary."
FIELDS = ("word", "text", "detail", "tech")               # a term's fields people read (forms are read too, one message each)
OTHER_PROJECTS = ("Hakchi2 CE", "Hakchi", "hakchi")      # another project's name alone stays as written in every language
WHERE = {
    "word": ("the word's heading in its explanation", "the word's heading (Help's Glossary and an explained word's explanation)"),
    "text": ("the explanation under the word", "the explanation under the word (Help's Glossary and an explained word's explanation)"),
    "detail": ("the line under the explanation about the consoles this version knows", "the line under the explanation about the consoles this version knows"),
    "tech": ("the word's technical name, after \"Technical name:\"", "the word's technical name, after \"Technical name:\""),
    "form": ("a word in a sentence that gets the dotted underline; written exactly as the translated sentences write it (a plural s is matched too)",
             "a word in a sentence that gets the dotted underline; written exactly as the translated sentences write it (a plural s is matched too)"),
}

def _source() -> str: return open(os.path.join(L.REPO, *SRC.split("/")), encoding="utf-8", newline="").read()

def strings(text: str):
    """[(path, start, end, value)] for every string value of a JSON text (object keys left out), with its exact span"""
    out, n = [], len(text)
    def ws(i):
        while i < n and text[i] in " \t\r\n": i += 1
        return i
    def string(i):
        j = i + 1
        while text[j] != '"': j += 2 if text[j] == "\\" else 1
        return j + 1
    def value(i, path):
        i = ws(i); c = text[i]
        if c in "{[":
            close, k = ("}" if c == "{" else "]"), 0
            i = ws(i + 1)
            if text[i] == close: return i + 1
            while True:
                if c == "{":
                    e = string(ws(i)); name = json.loads(text[ws(i):e]); i = ws(e)
                    if text[i] != ":": raise ValueError(f"{SRC}: ':' expected at {i}")
                    i = value(i + 1, path + (name,))
                else: i = value(i, path + (k,)); k += 1
                i = ws(i)
                if text[i] == ",": i += 1; continue
                if text[i] != close: raise ValueError(f"{SRC}: '{close}' expected at {i}")
                return i + 1
        if c == '"':
            e = string(i); out.append((path, i, e, json.loads(text[i:e]))); return e
        m = re.compile(r"-?\d+(\.\d+)?([eE][+-]?\d+)?|true|false|null").match(text, i)
        if not m: raise ValueError(f"{SRC}: a value expected at {i}")
        return m.end()
    value(0, ())
    return out

def kept(field: str, v: str) -> str | None:
    """why a text stays as written (None: it is keyed)"""
    if v in L.RULES["protected_names"]: return "protected-name"
    if v in OTHER_PROJECTS: return "third-party-name"
    if field == "tech" and re.fullmatch(r"\.[a-z0-9]+", v): return "not-text"
    return None

def segments(text: str):
    """[(key, start, end, english, term, field)] for every keyed text of the glossary, in file order"""
    d = json.loads(text); out = []
    for path, s, e, v in strings(text):
        if len(path) < 3 or path[0] != "terms": continue
        term = d["terms"][path[1]]; field = path[2]
        if field == "forms" and len(path) == 4: name, kind = f"form_{path[3] + 1}", "form"
        elif field in FIELDS and len(path) == 3: name, kind = field, field
        else: continue
        if kept(kind, v): continue
        out.append((PREFIX + re.sub(r"[^a-z0-9]+", "_", term["key"].lower()).strip("_") + "." + name, s, e, v, term["key"], kind))
    return out

def entries() -> dict:
    out = {}
    for k, s, e, v, term, kind in segments(_source()):
        web, wpf = WHERE[kind]
        cons = [] if term == "ccs" else [{"product": "Classic Cart Studio (website and Windows app)", "screen": "explained words (glossary.js): Help, Install on Console and dialogs",
                                          "when": web + f" (the glossary's \"{term}\" term)", "source": SRC}]
        cons.append({"product": "CCS Console Workbench (standalone and in Classic Cart Studio for Windows)", "screen": "Help > Glossary and explained words",
                     "when": wpf + f" (the glossary's \"{term}\" term)", "source": SRC})
        if k in out: raise ValueError(f"{k}: two texts with one key")
        out[k] = {"en": v, "use": "interface", "renderers": ["wpf"] if term == "ccs" else ["web", "wpf"], "consumers": cons}
    return out

def compose(catalog: dict) -> str:
    """the glossary in another language: each keyed text replaced by its approved text (a missing one keeps its English); the rest stays"""
    text = _source()
    for k, s, e, v, term, kind in reversed(segments(text)):
        t = (catalog.get(k) or {}).get("text")
        if t is not None: text = text[:s] + json.dumps(t, ensure_ascii=False) + text[e:]
    return text

def outputs(entries_, locale: str, catalog: dict) -> dict:
    stem, ext = os.path.splitext(SRC)
    return {f"{stem}.{locale}{ext}": compose(catalog)}

def contract_path() -> str: return os.path.join(L.CONTRACT_DIR, f"{NS}.{PART}.json")
def write(check: bool = False) -> list[str]:
    body = json.dumps({"schema": "ccs-messages-contract/1", "namespace": NS, "part": PART, "generated_from": SRC, "messages": entries()},
                      ensure_ascii=False, indent=1, sort_keys=True) + "\n"
    p = contract_path(); cur = open(p, encoding="utf-8", newline="").read() if os.path.exists(p) else None
    if cur == body: return []
    if not check: open(p, "w", encoding="utf-8", newline="\n").write(body)
    return [os.path.relpath(p, L.REPO).replace(os.sep, "/")]

if __name__ == "__main__":
    chk = "--check" in sys.argv; d = write(chk); ents = entries(); orig = _source()
    if compose({k: {"text": e["en"]} for k, e in ents.items()}) != orig: print("glossary: composing English does not give the file back"); sys.exit(1)
    pseudo = json.loads(compose({k: {"text": "⟦" + e["en"] + "⟧"} for k, e in ents.items()})); want = json.loads(orig)
    for k, s, e, v, term, kind in segments(orig):   # a composed language changes exactly the keyed texts, in place
        t = next(x for x in want["terms"] if x["key"] == term)
        if kind == "form": t["forms"][int(k.rsplit("_", 1)[1]) - 1] = "⟦" + v + "⟧"
        else: t[kind] = "⟦" + v + "⟧"
    if pseudo != want: print("glossary: a composed language does not keep the file's shape"); sys.exit(1)
    if chk and d: print("glossary contract part differs from the glossary: " + ", ".join(d)); sys.exit(1)
    print(("checked" if chk else "wrote") + f": {len(d)} part(s) {'differ' if chk else 'changed'}; glossary {len(ents)} texts")
