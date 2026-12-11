"""A game record's recorded explanations reach people through message keys: every fixed English explanation the catalog pipeline and
the personal-game path write into a record (header evidence and status, where the compatibility information comes from, compatibility
notes) is a relayed message (locales/contract/studio.record.json) that the Studio page finds by its English and shows in the person's
language, with names, numbers and quotations kept as recorded; an unknown value is shown exactly as recorded; records are not rewritten.
Checked against every value in the shipped catalog and library and every branch of catalog.compat(), and through the page's own
presenter code (build_html.py recText/recNotes/recNoteText/recHeader) in node with the generated runtime and a made-up French catalog.
  python tools/rom-pipeline/test_record_text.py      Exit 0 = PASS. GNU GPL v3 or later."""
from __future__ import annotations
import json, os, re, shutil, subprocess, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); sys.path.insert(0, HERE)
import l10n as L, generate as G
from catalog import compat, PROBLEMS

passed = failed = 0
def check(ok, what):
    global passed, failed
    print(("ok   " if ok else "FAIL ") + what); passed += bool(ok); failed += (not ok)
E = L.load()
REC = {k: e for k, e in E.items() if k.startswith("studio.record.") or k == "studio.personal.no_header_game_file_s_mapper"}
check(len(REC) > 40 and all(e.get("relayed") for e in REC.values()), f"the record explanations are relayed messages ({len(REC)})")
check(all(e["use"] == "interface" for e in REC.values()), "every recorded explanation is interface text (path R), notes about single titles included: they are shown in the interface")

def pieces(v): return [x.strip() for x in str(v).split(";") if x.strip()]
def recorded(k): return dict(E[k], en=L.relayed_text(E[k]))   # the English the record holds (relayed_en when the English shown differs)
def known(text):
    r = L.reason(text, E)
    return r is not None and r[0] in REC and L.render(recorded(r[0]), None, r[1], "en") == text
SHOWN = {k: e for k, e in REC.items() if L.relayed_text(e) != e["en"]}   # records whose recorded phrase is shown in other English words
def en_text(v, nested=False):
    """the English the page shows for one recorded value (recText): a known explanation in its key's English, its values passed once more"""
    r = L.reason(v, REC)
    if r is None: return v
    return L.render(E[r[0]], None, {n: (x if nested else en_text(x, True)) for n, x in r[1].items()}, "en")
def en_note_text(v):
    """recNoteText: note by note, joined with "; " when any note is known; the value as recorded otherwise"""
    p = [x.strip() for x in v.split(";") if x.strip()]; r = [en_text(x) for x in p]
    return "; ".join(r) if any(a != b for a, b in zip(r, p)) else v
def en_header(v):
    m = re.match(r"^CONFLICT: ([\s\S]*)$", v)
    return L.render(E["studio.record.header_conflict"], None, {"details": en_note_text(m.group(1))}, "en") if m else en_text(v)
values = {"header_validation": set(), "header_status": set(), "compat_evidence": set(), "compat_notes": set()}
cat = json.load(open(os.path.join(REPO, "site-data", "catalog.json"), encoding="utf-8"))["games"]
lib = json.load(open(os.path.join(REPO, "site-data", "library.json"), encoding="utf-8"))
for g in cat:
    for f in values: values[f].add(g.get(f) or "")
for v in lib["versions"]: values["compat_notes"].add(v.get("compat_notes") or "")
for p in lib["payloads"].values():
    h = p.get("header") or {}
    values["header_validation"].add(h.get("validation") or ""); values["header_status"].add(h.get("status") or "")
# every branch of the pipeline's compatibility rules (catalog.compat), the personal path uses the same function
rows = [{"mapper": None}, {"mapper": 4, "cart_system": "VsSystem"}, {"mapper": 0}, {"mapper": 9}, {"mapper": 5, "title": "Gradius II"}, {"mapper": 5, "title": "Castlevania III"},
        {"mapper": 1, "licensed": "unlicensed"}, {"mapper": 4, "mesen_mapper": 118}, {"mapper": 4, "cart_board": "NES-TKSROM"}, {"mapper": 71}, {"mapper": 30}, {"mapper": 1, "four_screen": True},
        {"mapper": 11, "licensed": "unlicensed"}, {"mapper": 206}] + [{"mapper": 1, "title": t} for t in PROBLEMS]
for r in rows:
    out = compat(dict({"title": "", "cart_system": "", "mesen_system": "", "mesen_mapper": None, "cart_board": "", "licensed": "licensed", "four_screen": False}, **r))
    values["compat_notes"].add(out["compat_notes"]); values["compat_evidence"].add(out["compat_evidence"])
# the page's own record values (studio.js: the extended library's rows and personal games) and the personal path's own note
sj = open(os.path.join(HERE, "studio", "studio.js"), encoding="utf-8").read()
PAGE = {"header_validation": ["evidence-based header available", "header read from the file itself", "none"],
        "header_status": ["no header evidence: cannot be prepared", "headerless file without header evidence: cannot be prepared"],
        "compat_evidence": ["documentation and community reports", "rule-based from the file header"], "compat_notes": ["header/mapper not established"]}
check(all("'" + v + "'" in sj for vs in PAGE.values() for v in vs), "the page's own rows write these explanations (studio.js extRow and perRow)")
for f, vs in PAGE.items(): values[f].update(vs)
values["compat_notes"].add(L.render(E["studio.personal.no_header_game_file_s_mapper"], None, {}, "en"))
unknown = []
for f, vs in values.items():
    for v in sorted(vs):
        if not v: continue
        parts = pieces(v[len("CONFLICT: "):]) if f == "header_validation" and v.startswith("CONFLICT: ") else pieces(v) if f == "compat_notes" else [v]
        unknown += [(f, x) for x in parts if not known(x)]
n = sum(len(v) for v in values.values())
check(not unknown, f"every recorded explanation in the shipped catalog and library, the page's own rows and every compatibility rule has its message, and its English is the record's ({n} values)"
      + (f": not known {unknown[:6]}" if unknown else ""))
check(all(known(x) for x in ("CONFLICT: mapper 79 vs Mesen 0", "mapper 79 vs Mesen 0", "mirroring H vs Mesen V (hard-wired board)", "sizes 128/0 vs Mesen 256/0",
                             "single source (NesCartDB; no Mesen entry)", "single source (NesCartDB; Mesen unusable: board unknown)")),
      "the header identification step's other forms (sizes, mirroring, NesCartDB alone, Mesen unusable) have their messages")
check(L.reason("Arbitrary text a collection file carried", E) is None and L.reason("mapper 11 not supported by kachikachi, really", E) is None,
      "a value that is not a known explanation is not matched (it is shown as recorded)")
r9 = L.reason(compat(dict({"title": "", "cart_system": "", "mesen_system": "", "mesen_mapper": None, "cart_board": "", "licensed": "licensed", "four_screen": False}, mapper=9))["compat_notes"], E)
check(r9 == ("studio.record.note_mapper_rarely_exercised", {"mapper": "9"}) and L.render(E[r9[0]], None, r9[1], "en") == "mapper 9 is on hakchi's kachikachi list",
      "a recorded mapper support-list note is found by the phrase the record holds and shown with its approved English (the record is unchanged)")

# the page's presenter, run as the page runs it
bh = open(os.path.join(HERE, "build_html.py"), encoding="utf-8").read()
fns = [ln for ln in bh.splitlines() if re.match(r"function rec(Text|Notes|NoteText|Header)\(", ln)]
check(len(fns) == 4, "the page has its four record presenters (recText, recNotes, recNoteText, recHeader)")
uses = {"studio.js": [m.group(0) for m in re.finditer(r"rec(?:Text|NoteText|Header)\(g\.(?:header_validation|header_status|compat_evidence|compat_notes)", sj)],
        "build_html.py": [m.group(0) for m in re.finditer(r"rec(?:Text|Notes|NoteText)\(g\.(?:compat_evidence|compat_notes)", bh)]}
check(len(uses["studio.js"]) == 4 and len(uses["build_html.py"]) == 3,
      "Technical Details shows header evidence, header status, evidence and known limitations through them; Game Details' notes and the tooltip's notes and evidence too")
check(not re.search(r"identity_verification", re.sub(r"identity_verification:", "", sj + bh)),
      "the record's identity_verification text is shown by no screen (its meaning is the keyed Identification row)")
node = shutil.which("node")
if node:
    fr = {"studio.record.note_mapper_unsupported": {"text": "mappeur {mapper} non pris en charge par kachikachi"}, "studio.record.note_unlicensed_board": {"text": "carte sans licence"},
          "studio.record.header_conflict": {"text": "CONFLIT : {details}"}, "studio.record.header_conflict_mapper": {"text": "mappeur {mapper} contre Mesen {mesen_mapper}"},
          "studio.record.evidence_documentation": {"text": "documentation et rapports de la communauté"}, "studio.record.title_faq_not_working": {"text": "FAQ : « {quote} » avec kachikachi — RetroArch conseillé"}}
    for k in fr: fr[k]["en_sha256"] = L.english_id(E[k])
    samples = sorted({v for f in ("header_validation", "header_status", "compat_evidence") for v in values[f] if v} | {v for v in values["compat_notes"] if v})
    prog = (G.js_runtime(REC, L.digest(E)) + "\n" + "\n".join(fns) + "\nconst S=" + json.dumps(samples, ensure_ascii=False) + ",FR=" + json.dumps(fr, ensure_ascii=False) + ";\n"
            "const en=S.map(s=>[recNoteText(s),recHeader(s),recText(s)]);CCSL10N.use('fr',FR);\n"
            "const f=[recNoteText('mapper 11 not supported by kachikachi; unlicensed board; verify on console'),recHeader('CONFLICT: mapper 79 vs Mesen 0; mirroring H vs Mesen V (hard-wired board)'),"
            "recText('documentation and community reports'),recNoteText(\"FAQ: 'should work but not working at all' on kachikachi (auto-patch listed but unreliable) — RetroArch recommended\"),"
            "recNoteText('Something; nobody;wrote'),recNotes('mapper 206 not supported by kachikachi; four-screen mirroring: kachikachi unsupported')];\n"
            "console.log(JSON.stringify({en,f}));")
    tf = tempfile.NamedTemporaryFile("w", suffix=".js", delete=False, encoding="utf-8"); tf.write(prog); tf.close()
    try: r = json.loads(subprocess.run([node, tf.name], capture_output=True, text=True, encoding="utf-8").stdout)
    finally: os.unlink(tf.name)
    shown = [(en_note_text(s), en_header(s), en_text(s)) for s in samples]
    changed = [i for i, s in enumerate(samples) if any(w != s for w in shown[i])]
    check(len(r["en"]) == len(samples) and all(tuple(a) == w for a, w in zip(r["en"], shown))
          and all(L.relayed_text(e).split("{")[0] in samples[i] for i in changed for e in SHOWN.values()),
          f"in English the page shows every recorded value as recorded, except a known note whose English shown differs ({len(samples)} values, {len(changed)} with such a note)")
    check(changed and all("rarely exercised" not in r["en"][i][0] for i in changed),
          "a recorded support-list note is shown note by note with its approved English, never its earlier words")
    want = ["mappeur 11 non pris en charge par kachikachi; carte sans licence; verify on console", "CONFLIT : mappeur 79 contre Mesen 0; mirroring H vs Mesen V (hard-wired board)",
            "documentation et rapports de la communauté", "FAQ : « should work but not working at all » avec kachikachi — RetroArch conseillé", "Something; nobody;wrote",
            ["mappeur 206 non pris en charge par kachikachi", "four-screen mirroring: kachikachi unsupported"]]
    check(r["f"] == want, "with a language's rows the page shows each known note in that language (numbers and quotations kept), keeps notes without a row in English, and an unknown value as recorded")
else: print("SKIPPED the page's presenter (node not found)")
print(f"RESULT {passed}/{passed + failed}")
sys.exit(1 if failed else 0)
