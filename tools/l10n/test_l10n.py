"""The message contract and its adapters: the contract is valid and the generated files are current; the checks refuse what a locale
file must never carry (a missing or extra key, changed placeholders or markup, script or attributes, the wrong plural forms, stale
English, text that is not NFC, control characters, more bytes than a native buffer); every renderer chooses the same plural form and
writes the same numbers (Python, the generated JavaScript, the generated C header compiled with gcc when present); native text is cut on
a UTF-8 boundary; the bounded native table round-trips. Made-up messages only.
  python tools/l10n/test_l10n.py      Exit 0 = PASS (a renderer whose compiler is absent is reported SKIPPED). GNU GPL v3 or later."""
from __future__ import annotations
import json, os, re, shutil, struct, subprocess, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import l10n as L, generate as G

passed = failed = 0; skipped = []
def check(ok, what):
    global passed, failed
    print(("ok   " if ok else "FAIL ") + what); passed += bool(ok); failed += (not ok)

def run_js(node, prog, **kw):   # a file, not -e: the runtime with every message is longer than a command line may be
    f = tempfile.NamedTemporaryFile("w", suffix=".js", delete=False, encoding="utf-8"); f.write(prog); f.close()
    try: return subprocess.run([node, f.name], **kw)
    finally: os.unlink(f.name)
ENTRIES = L.load()
check(not L.validate_contract(ENTRIES), f"the contract is valid ({len(ENTRIES)} messages)")
check(not G.apply(check=True), "every generated adapter equals what the contract generates now")
ru = {1: "one", 2: "few", 4: "few", 5: "many", 11: "many", 12: "many", 14: "many", 21: "one", 22: "few", 25: "many", 101: "one", 111: "many", 0: "many"}
check(all(L.plural_category("ru", n) == c for n, c in ru.items()), "Russian: 1/21/101 one, 2/4/22 few, 0/5/11/12/14/25/111 many")
check([L.plural_category("fr", n) for n in (0, 1, 2, 1000000)] == ["one", "one", "other", "many"] and L.plural_category("pt-BR", 0) == "one" and L.plural_category("es", 0) == "other",
      "French and Portuguese count 0 as one, Spanish does not; a million is many")
check(L.plural_category("ja", 1) == "other" and L.plural_category("de", 1) == "one", "Japanese has one form; German one/other")
check([L.format_number(l, 1234567) for l in ("en", "es", "fr", "de", "ru", "ja")] == ["1,234,567", "1.234.567", "1 234 567", "1.234.567", "1 234 567", "1,234,567"]
      and L.format_number("es", 1234) == "1234" and L.format_number("de", 1234) == "1.234", "numbers: each locale's separators; Spanish groups only from five digits")
check(L.format_size("en", 1500000) == "1.5 MB" and L.format_size("fr", 1500000) == "1,5 Mo" and L.format_size("ru", 999) == "999 Б" and L.format_size("en", 4697642234) == "4.7 GB",
      "sizes are decimal units with each locale's symbols")

# ---- what a locale file is refused for ----
E = {"x.demo.count": {"en": {"plural": "n", "one": "{n} game moves to {where}.", "other": "{n} games move to {where}."}, "use": "interface", "_namespace": "x",
                      "consumers": [{"product": "p", "screen": "s", "when": "w", "source": None}], "renderers": ["native"],
                      "placeholders": {"n": {"type": "count", "fills": "games"}, "where": {"type": "text", "fills": "a place", "max_utf8_bytes": 20}}, "max_utf8_bytes": 60},
     "x.demo.bold": {"en": "Press <b>START</b>.", "use": "interface", "_namespace": "x", "consumers": [{"product": "p", "screen": "s", "when": "w", "source": None}],
                     "renderers": ["web"], "markup": ["b"]}}
check(not L.validate_contract(E), "made-up contract is valid")
h = {k: L.english_id(e) for k, e in E.items()}
good_ru = {"x.demo.count": {"one": "{n} игра → {where}.", "few": "{n} игры → {where}.", "many": "{n} игр → {where}.", "other": "{n} игры → {where}.", "en_sha256": h["x.demo.count"]},
           "x.demo.bold": {"text": "Нажмите <b>START</b>.", "en_sha256": h["x.demo.bold"]}}
check(not L.validate_locale(E, "ru", good_ru), "a complete Russian file passes")
def bad(mut, what, loc="ru"):
    c = json.loads(json.dumps(good_ru)); mut(c); errs = L.validate_locale(E, loc, c)
    check(bool(errs), f"refused: {what} ({errs[0] if errs else 'accepted!'})")
bad(lambda c: c.pop("x.demo.bold"), "a missing key")
bad(lambda c: c.update({"x.demo.extra": {"text": "?", "en_sha256": "0"}}), "a key the contract does not have")
bad(lambda c: c["x.demo.count"].pop("few"), "a missing Russian plural form")
bad(lambda c: c["x.demo.bold"].update(text="Нажмите START."), "markup removed")
bad(lambda c: c["x.demo.bold"].update(text="Нажмите <b onclick=x>START</b>."), "a markup attribute")
bad(lambda c: c["x.demo.bold"].update(text="Нажмите <script>START</script>."), "a tag the key does not allow")
bad(lambda c: c["x.demo.count"].update(many="{count} игр → {where}."), "a renamed placeholder")
bad(lambda c: c["x.demo.bold"].update(en_sha256="0" * 64), "a translation of other (stale) English")
bad(lambda c: c["x.demo.bold"].update(text="Нажмйте <b>START</b>."), "text that is not NFC")
bad(lambda c: c["x.demo.bold"].update(text="Нажмите​ <b>START</b>."), "an invisible character")
bad(lambda c: c["x.demo.count"].update(many="{n} игр → {where}. " + "очень длинный текст " * 3), "more bytes than the native buffer (with placeholder budgets)")
check(bool(L.validate_locale(E, "zh", {})), "refused: a locale the products do not offer")
check(bool(L.validate_locale(E, "ru", good_ru, glyphs={ord(c) for c in "{}<>/b START.0123456789 игры"})), "refused: a character no bundled font draws")

# ---- every form of a message keeps its placeholders, markup and protected names ----
cd = ENTRIES["nucleus.chooser.countdown"]; base = {"en_sha256": L.english_id(cd)}
de_ok = dict(base, one="{label} startet in {seconds} Sekunde. Eine Taste drücken, um hier zu bleiben.", other="{label} startet in {seconds} Sekunden. Eine Taste drücken, um hier zu bleiben.")
check(not L.validate_locale({"nucleus.chooser.countdown": cd}, "de", {"nucleus.chooser.countdown": de_ok}), "a German countdown with both placeholders in each form passes")
check(bool(L.validate_locale({"nucleus.chooser.countdown": cd}, "de", {"nucleus.chooser.countdown": dict(base, one="Text ohne Argumente.", other="Text ohne Argumente.")})),
      "refused: plural forms that drop every placeholder")
check(bool(L.validate_locale({"nucleus.chooser.countdown": cd}, "de", {"nucleus.chooser.countdown": dict(de_ok, other="Startet in {seconds} Sekunden.")})), "refused: one plural form drops a placeholder")
br = {"x.a.b": {"_namespace": "x", "en": "First<br>second.", "use": "interface", "consumers": [{"product": "x", "screen": "x", "when": "x", "source": None}], "renderers": ["web"], "markup": ["br"]}}
check(bool(L.validate_locale(br, "de", {"x.a.b": {"text": 'First<br onclick="test()">second.', "en_sha256": L.english_id(br["x.a.b"])}})), "refused: an attribute on an allowed <br>")
nest = {"x.a.c": {"_namespace": "x", "en": "Press <b><i>START</i></b>.", "use": "interface", "consumers": [{"product": "x", "screen": "x", "when": "x", "source": None}], "renderers": ["web"], "markup": ["b", "i"]}}
check(bool(L.validate_locale(nest, "de", {"x.a.c": {"text": "Drücke <b><i>START</b></i>.", "en_sha256": L.english_id(nest["x.a.c"])}})), "refused: markup closed out of order")
hint = ENTRIES["home.settings.language_hint"]
check(bool(L.validate_locale({"home.settings.language_hint": hint}, "de", {"home.settings.language_hint": {"text": hint["en"].replace("CCS HOME", "Different Brand"), "en_sha256": L.english_id(hint)}})),
      "refused: a protected name (CCS HOME) replaced in the translation")
check(not L.validate_locale({"home.settings.language_hint": hint}, "de", {"home.settings.language_hint": {"text": "Ändert die Sprache von CCS HOME. Das eigene Menü der Konsole behält seine Sprache.", "en_sha256": L.english_id(hint)}}),
      "a translation that keeps CCS HOME passes")
# ---- the real catalog: an unchanged copy in every language's own forms passes, and each refusal below has a passing control ----
def row_of(e, loc="en"):
    """a catalog row with the contract's English words in loc's forms: one text as "text", a select's own cases, a plural's categories
    of loc (its one from the English one, every other category from the English other)"""
    v = e["en"]; r = {"en_sha256": L.english_id(e)}
    if isinstance(v, str): r["text"] = v
    elif "plural" in v: r.update({c: v["one"] if c == "one" else v["other"] for c in L.form_names(e, loc)})
    else: r.update(L.branches(v))
    return r
for loc in L.LOCALES:
    errs = L.validate_locale(ENTRIES, loc, {k: row_of(e, loc) for k, e in ENTRIES.items() if loc == "en" or not e.get("english_only")})
    check(not errs, f"{loc}: every contract message, unchanged in this language's forms, passes ({len(ENTRIES)} messages)" + (f": {len(errs)} refused, first {errs[0]}" if errs else ""))
AMAZON = "store.index.as_an_amazon_associate_i_earn"
eo = sorted(k for k, e in ENTRIES.items() if e.get("english_only")); rk = eo[0] if eo else None
check(bool(eo) and all(k.startswith("release.") or k == AMAZON for k in eo) and any("English-only" in x for x in L.validate_locale({rk: ENTRIES[rk]}, "de", {rk: row_of(ENTRIES[rk], "de")})) and not L.validate_locale({rk: ENTRIES[rk]}, "en", {rk: row_of(ENTRIES[rk])})
      and not L.validate_locale({rk: ENTRIES[rk]}, "de", {}) and L.catalog_value(ENTRIES[rk], row_of(ENTRIES[rk], "de"), "de") is None,
      f"the GitHub release page's notes stay English ({len(eo)} messages): a translated row is refused, none is missing, an English row passes and a catalog row is never read")
am = ENTRIES[AMAZON]; am_row = {"text": "Made-up replacement text.", "en_sha256": L.english_id(am)}
check(am["en"] == "As an Amazon Associate I earn from qualifying purchases." and bool(am.get("english_only"))
      and all(any("English-only" in x for x in L.validate_locale({AMAZON: am}, loc, {AMAZON: am_row})) for loc in L.LOCALES if loc != "en")
      and all(not L.validate_locale({AMAZON: am}, loc, {}) for loc in L.LOCALES if loc != "en") and L.catalog_value(am, am_row, "de") is None,
      "the Store's Amazon Associates statement stays English: a replacement under its current English is refused in every other language, and no language is missing it")
def one(k, loc, mut=None):
    r = row_of(ENTRIES[k], loc)
    if mut: mut(r)
    return L.validate_locale({k: ENTRIES[k]}, loc, {k: r})
check(not one("setup.installer.wrong_pc", "de") and not one("studio.install.afterwards_console_has", "fr"),
      "a select case needs the protected names of its own English case only (Setup's two editions do not name Classic Cart Studio; CCS Mod and CCS Nucleus each in their own add-on cases)")
check(bool(one("studio.install.afterwards_console_has", "fr", lambda r: r.update(mod="Ensuite cette console a le Mod."))),
      "refused: a case that drops the protected name its own English case has (CCS Mod)")
check(bool(one("setup.installer.wrong_pc", "de", lambda r: r.update(offline=r["offline"].replace("Classic Cart Studio", "Die App")))),
      "refused: Setup's offline edition drops Classic Cart Studio from its own case")
check(not one("studio.connect.download.unavailable", "de", lambda r: r.update(no_installer="Für diese Version gibt es noch kein Windows-Installationsprogramm. Die <a1>Downloadseite</a1> hat mehr.")),
      "a link may move within a select case's words and keep its index")
for what, mut in (("the link removed from every case", lambda r: r.update({c: r[c].replace("<a1>", "").replace("</a1>", "") for c in ("no_installer", "not_loaded")})),
                  ("the link removed from one case", lambda r: r.update(not_loaded=r["not_loaded"].replace("<a1>", "").replace("</a1>", ""))),
                  ("the link given twice", lambda r: r.update(not_loaded=r["not_loaded"] + " <a1>download page</a1>")),
                  ("the link given another index", lambda r: r.update(not_loaded=r["not_loaded"].replace("a1>", "a2>")))):
    errs = one("studio.connect.download.unavailable", "de", mut)
    check(bool(errs), f"refused in a select: {what} ({errs[0] if errs else 'accepted!'})")
check(not one("studio.build_html.footer.catalog", "ru"), "a plural with markup passes in Russian's four forms when each keeps it")
errs = one("studio.build_html.footer.catalog", "ru", lambda r: r.update(few=r["few"].replace("<span1>", "").replace("</span1>", "")))
check(bool(errs), f"refused in a plural: one of the language's forms drops the markup ({errs[0] if errs else 'accepted!'})")
check(bool(L.validate_locale(nest, "de", {"x.a.c": {"text": "Drücke <i><b>START</b></i>.", "en_sha256": L.english_id(nest["x.a.c"])}})), "refused: markup moved into another tag")
check(not L.validate_locale(nest, "de", {"x.a.c": {"text": "<b><i>START</i></b> drücken.", "en_sha256": L.english_id(nest["x.a.c"])}}), "words may move around unchanged markup")
mixed = dict(E["x.demo.bold"], en={"select": "k", "a": "Press <b>START</b>.", "b": "Press START."}, placeholders={"k": {"type": "key", "fills": "a case"}})
mh = L.english_id(mixed)
check(not L.validate_locale({"x.demo.sel": mixed}, "de", {"x.demo.sel": {"a": "<b>START</b> drücken.", "b": "START drücken.", "en_sha256": mh}}),
      "select cases with different markup each keep their own (no case is made to carry another's tags)")
check(bool(L.validate_locale({"x.demo.sel": mixed}, "de", {"x.demo.sel": {"a": "<b>START</b> drücken.", "b": "<b>START</b> drücken.", "en_sha256": mh}})), "refused: a select case given another case's markup")
# a select case may be called "text": it is read as a case, never as one text's field, by the checks and the adapters
wt = "player.game_package.wrong_type"; wt_de = row_of(ENTRIES[wt], "de"); wt_de.update(image='Die Datei "{name}" im Spielpaket hat nicht den Dateityp eines Bildes.', text='Die Datei "{name}" im Spielpaket hat nicht den Dateityp einer Textdatei.')
check(not L.validate_locale({wt: ENTRIES[wt]}, "de", {wt: wt_de}), "a select with a case called text passes with its six cases")
check(bool(one(wt, "de", lambda r: r.pop("text"))), "refused: that select without its text case")
check(L.T(wt, "de", {wt: wt_de}, kind="image", name="a.png") == 'Die Datei "a.png" im Spielpaket hat nicht den Dateityp eines Bildes.'
      and L.T(wt, "de", {wt: wt_de}, kind="text", name="a.txt") == 'Die Datei "a.txt" im Spielpaket hat nicht den Dateityp einer Textdatei.',
      "the Python adapter chooses the image case for kind=image and the text case for kind=text")
pn = "player.play_ui.pictures.now"; pn_de = row_of(ENTRIES[pn], "de"); pn_de.update(automatic="Jetzt: {profile} ({input})", chosen="Jetzt: {profile}")
check(L.T(pn, "de", {pn: pn_de}, mode="unknown", profile="P", input="I") == "Jetzt: P" and "en_sha256" not in L.catalog_value(ENTRIES[pn], pn_de, "de"),
      "a select value with no case of its own shows the language's default case, never the row's metadata (its English hash)")
check(any("metadata" in x for x in L.validate_contract({"x.demo.meta": dict(mixed, en={"select": "k", "a": "A", "en_sha256": "B"})})), "refused in the contract: a select case named like catalog metadata")
check(bool(one(pn, "de", lambda r: r.update(other="Jetzt."))), "refused: a form the message does not have")
cd_fr = row_of(cd, "fr"); cd_fr.update(one="{label} démarre dans {seconds} seconde. Appuyez sur un bouton pour rester ici.", other="{label} démarre dans {seconds} secondes. Appuyez sur un bouton pour rester ici.", many="{label} démarre dans {seconds} de secondes. Appuyez sur un bouton pour rester ici.")
check(L.T("nucleus.chooser.countdown", "fr", {}, label="MENU", seconds=0) == "MENU starts in 0 seconds. Press any button to stay here."
      and L.T("nucleus.chooser.countdown", "fr", {"nucleus.chooser.countdown": cd_fr}, label="MENU", seconds=0) == "MENU démarre dans 0 seconde. Appuyez sur un bouton pour rester ici.",
      "English words with no approved French row choose their plural by English rules (0 seconds); French words by French rules (0 seconde)")

glyphs = L.renderer_glyphs("native")
check(0x65E5 in glyphs and 0x0416 in glyphs and 0x1E9E in glyphs, "the bundled fonts draw Japanese (日), Russian (Ж) and the capital sharp S (ẞ)")
check(bool(L.validate_locale({"home.settings.language_hint": hint}, "de", {"home.settings.language_hint": {"text": "CCS HOME \U0001F600", "en_sha256": L.english_id(hint)}}, glyphs=glyphs)),
      "refused: a character no bundled font draws")
check(L.render({"en": "ID {id}, {n} games", "placeholders": {"id": {"type": "key", "fills": "x"}, "n": {"type": "count", "fills": "x"}}}, None, {"id": 1234567, "n": 1234567}) == "ID 1234567, 1,234,567 games",
      "a numeric ID in a text/key placeholder is never grouped; a count is")

# ---- the same plural forms and numbers in every renderer ----
NS = [0, 1, 2, 3, 4, 5, 11, 12, 14, 21, 22, 25, 101, 111, 1000, 1000000, 2000001]
expect = {loc: [L.plural_category(loc, n) for n in NS] for loc in L.LOCALES}
nums = {loc: [L.format_number(loc, n) for n in (5, 1234, 12345, 1234567, -9876543)] for loc in L.LOCALES}
js = G.js_runtime(ENTRIES, L.digest(ENTRIES))
node = shutil.which("node")
if node:
    prog = js + "\nconst out={};for(const l of %s){out[l]={c:%s.map(n=>CCSL10N.cat(l,n)),n:[5,1234,12345,1234567,-9876543].map(n=>CCSL10N.num(l,n))};}console.log(JSON.stringify(out));" % (json.dumps(L.LOCALES), json.dumps(NS))
    r = json.loads(run_js(node, prog, capture_output=True, text=True, encoding="utf-8").stdout)
    check(all(r[l]["c"] == expect[l] for l in L.LOCALES), "JavaScript chooses the same plural forms as the contract rules (8 languages, 17 counts)")
    check(all(r[l]["n"] == nums[l] for l in L.LOCALES), "JavaScript writes the same numbers")
    V = json.loads(G.format_vectors())
    prog2 = js + "\nconst V=" + json.dumps(V) + ";const out={};for(const l of Object.keys(V.locales)){out[l]={d0:V.numbers.map(x=>CCSL10N.num(l,x,0)),d1:V.numbers.map(x=>CCSL10N.num(l,x,1)),d2:V.numbers.map(x=>CCSL10N.num(l,x,2)),size:V.sizes.map(b=>CCSL10N.size(l,b)),plural:V.counts.map(n=>CCSL10N.cat(l,n))};}console.log(JSON.stringify(out));"
    r2 = json.loads(run_js(node, prog2, capture_output=True, text=True, encoding="utf-8").stdout)
    check(all(r2[l][k] == V["locales"][l][k] for l in L.LOCALES for k in ("d0", "d1", "d2", "size", "plural")),
          "JavaScript matches every format vector: fractions with carry, ties, negatives, grouping, sizes and plural forms in the eight languages")
    sd = {"studio.t.kind": {"en": {"select": "kind", "file": "File {name}", "folder": "Folder {name}"}, "placeholders": {"kind": {"type": "text", "fills": "k"}, "name": {"type": "text", "fills": "n"}}}}
    prog3 = G.js_runtime(sd, "0" * 64) + "\nconsole.log(JSON.stringify(['link','file','select','constructor','toString'].map(k=>CCSL10N.t('studio.t.kind',{kind:k,name:'a'}))));"
    check(json.loads(run_js(node, prog3, capture_output=True, text=True, encoding="utf-8").stdout) == ["Folder a", "File a", "Folder a", "Folder a", "Folder a"],
          "JavaScript shows the same default form for a select value with no form of its own (select, plural and inherited names included)")
    sub = {k: ENTRIES[k] for k in (wt, pn, "nucleus.chooser.countdown", "home.settings.language_hint")}
    hint_de = {"text": "Ändert die Sprache von CCS HOME. Das eigene Menü der Konsole behält seine Sprache.", "en_sha256": L.english_id(hint)}
    calls = [("de", {wt: wt_de}, wt, {"kind": "image", "name": "a.png"}), ("de", {wt: wt_de}, wt, {"kind": "text", "name": "a.txt"}),
             ("de", {pn: pn_de}, pn, {"mode": "unknown", "profile": "P", "input": "I"}), ("de", {"home.settings.language_hint": hint_de}, "home.settings.language_hint", {}),
             ("fr", {}, "nucleus.chooser.countdown", {"label": "MENU", "seconds": 0}), ("fr", {"nucleus.chooser.countdown": cd_fr}, "nucleus.chooser.countdown", {"label": "MENU", "seconds": 0}),
             ("fr", {}, "nucleus.chooser.countdown", {"label": "MENU", "seconds": 1})]
    prog4 = G.js_runtime(sub, "0" * 64) + "\nconst C=" + json.dumps(calls, ensure_ascii=False) + ";console.log(JSON.stringify(C.map(([l,c,k,a])=>{CCSL10N.use(l,c);return CCSL10N.t(k,a);})));"
    got = json.loads(run_js(node, prog4, capture_output=True, text=True, encoding="utf-8").stdout)
    want = [L.T(k, l, c, **a) for l, c, k, a in calls]
    check(got == want and got[2] == "Jetzt: P" and got[4] == "MENU starts in 0 seconds. Press any button to stay here." and got[5].startswith("MENU démarre dans 0 seconde."),
          "JavaScript reads a catalog row by the message's kind like Python: the text case, a default that is never the row's English hash, one text, and English words choosing by English rules")
else: skipped.append("JavaScript (node not found)")
hdr = G.c_header(ENTRIES, L.digest(ENTRIES))
gcc = shutil.which("gcc"); wsl = shutil.which("wsl.exe") or shutil.which("wsl")
if gcc or wsl:
    tmp = tempfile.mkdtemp(); open(os.path.join(tmp, "l10n_table.h"), "w", encoding="utf-8", newline="\n").write(hdr)
    open(os.path.join(tmp, "t.c"), "w", encoding="utf-8", newline="\n").write(r'''#include "l10n_table.h"
int main(void){ const char *L[] = {%s}; long N[] = {%s}; char b[16]; int cut;
  for (unsigned l = 0; l < sizeof L / sizeof *L; l++) { printf("%%s", L[l]); for (unsigned i = 0; i < sizeof N / sizeof *N; i++) printf(" %%s", ccs_l10n_plural(L[l], N[i])); printf("\n"); }
  cut = ccs_l10n_copy(b, 8, "ab\xe6\x97\xa5\xe6\x9c\xac\xe8\xaa\x9e"); printf("copy %%d %%s\n", cut, b);
  { const char *nm[2] = {"label", "seconds"}, *vl[2] = {"CCS HOME", "1"}; char o[200]; ccs_l10n_fill(o, sizeof o, ccs_l10n_count("nucleus.chooser.countdown", "en", 1), nm, vl, 2); printf("fill %%s\n", o);
    vl[1] = "5"; ccs_l10n_fill(o, sizeof o, ccs_l10n_count("nucleus.chooser.countdown", "en", 5), nm, vl, 2); printf("fill %%s\n", o);
    vl[0] = "\xd0\x9a\xd0\x9e\xd0\x9d\xd0\xa1\xd0\x9e\xd0\x9b\xd0\xac"; cut = ccs_l10n_fill(o, 12, "{label}: {seconds}", nm, vl, 2); printf("fillcut %%d %%s\n", cut, o);
    vl[0] = "MENU"; vl[1] = "0"; ccs_l10n_fill(o, sizeof o, ccs_l10n_count("nucleus.chooser.countdown", "fr", 0), nm, vl, 2); printf("fillfr %%s\n", o); }
  { static char in2[800], o4[1200]; size_t k = 0; for (int i = 0; i < 170; i++) { in2[k++] = (char)0xd0; in2[k++] = (char)0x96; }
    strcpy(in2 + k, " cannot start now. It needs a driver this console does not have."); ccs_l10n_reason(in2, o4, sizeof o4);
    printf("reasonlong "); for (const unsigned char *q = (const unsigned char *)o4; *q; q++) printf("%%02x", *q); printf("\n"); }
  printf("missing %%s\n", ccs_l10n("no.such.key") ? "found" : "null");
  { static char in[4000], o2[4000]; size_t k = 0; for (unsigned cp = 0x20; cp < 0x500; cp++) { if (cp < 0x80) in[k++] = (char)cp; else { in[k++] = (char)(0xC0 | (cp >> 6)); in[k++] = (char)(0x80 | (cp & 0x3F)); } } in[k] = 0;
    ccs_l10n_upper(in, o2, sizeof o2); printf("upper "); for (const unsigned char *q = (const unsigned char *)o2; *q; q++) printf("%%02x", *q); printf("\n");
    ccs_l10n_upper("ab\xe6\x97\xa5", o2, 5); printf("uppercut %%s\n", o2); }
  { const char *nm[8], *vs[8]; size_t nml[8], vl[8]; int nv = 0; char o3[300];
    int ok = ccs_l10n_match("{label} cannot start now. {reason}", "Original Menu cannot start now. It needs a driver.", 0, nm, nml, vs, vl, &nv);
    printf("match %%d %%d %%.*s|%%.*s\n", ok, nv, (int)vl[0], vs[0], (int)vl[1], vs[1]);
    ok = ccs_l10n_match("Start With: {label}.", "Start With: Last Used", 0, nm, nml, vs, vl, &nv); printf("nomatch %%d\n", ok);
    ccs_l10n_reason("Something nobody wrote.", o3, sizeof o3); printf("reasonunknown %%s\n", o3);
    ccs_l10n_reason("Original Menu cannot start now. It needs a driver this console does not have.", o3, sizeof o3); printf("reasonknown %%s\n", o3); }
  return 0; }
''' % (", ".join('"' + l + '"' for l in L.LOCALES), ", ".join(map(str, NS))))
    if gcc: cmd = [gcc, "-std=c11", "-O0", "-o", os.path.join(tmp, "t"), os.path.join(tmp, "t.c")]; run = [os.path.join(tmp, "t")]
    else:
        wp = subprocess.run([wsl, "-e", "wslpath", "-a", tmp.replace("\\", "/")], capture_output=True, text=True).stdout.strip()
        cmd = [wsl, "-e", "gcc", "-std=gnu11", "-O0", "-o", wp + "/t", wp + "/t.c"]; run = [wsl, "-e", wp + "/t"]
    c = subprocess.run(cmd, capture_output=True)
    if c.returncode == 0:
        out = subprocess.run(run, capture_output=True).stdout.decode("utf-8", "replace").replace("\r", "").splitlines()
        rows = {ln.split()[0]: ln.split()[1:] for ln in out if ln.split() and ln.split()[0] in L.LOCALES}
        check(all(rows.get(l) == expect[l] for l in L.LOCALES), "the generated C header chooses the same plural forms (8 languages, 17 counts)")
        check("copy 1 ab日" in out, "native copy cuts before a character that does not fit, never inside its UTF-8 bytes")
        check("fill CCS HOME starts in 1 second. Press any button to stay here." in out and "fill CCS HOME starts in 5 seconds. Press any button to stay here." in out,
              "native plural message and named placeholders give the same English as before")
        check("fillfr MENU starts in 0 seconds. Press any button to stay here." in out, "the native table's English words choose their plural by English rules whatever the person's language (0 seconds)")
        rl = [x for x in out if x.startswith("reasonlong ")]
        try: rl_text = bytes.fromhex(rl[0][len("reasonlong "):]).decode("utf-8") if rl else ""
        except UnicodeDecodeError: rl_text = "(not UTF-8)"
        check(rl_text.endswith(" cannot start now. It needs a driver this console does not have.") and set(rl_text.split(" ")[0]) == {"Ж"},
              "a relayed value longer than its buffer is cut before a character, never inside one (the result stays UTF-8)")
        fc = [x for x in out if x.startswith("fillcut ")]
        check(bool(fc) and fc[0].startswith("fillcut 1 ") and fc[0][len("fillcut 1 "):] == "КОНСО", "a filled message is cut on a character boundary inside an inserted value")
        check("missing null" in out, "an unknown key gives no text (the caller keeps its own refusal), never a key name on screen")
        want_up = "".join(L.native_upper(chr(c)) for c in range(0x20, 0x500)).encode("utf-8").hex()
        check(("upper " + want_up) in out and "uppercut AB" in out and L.native_upper("é") == "É" and L.native_upper("ж") == "Ж" and L.native_upper("ß") == "ß" and L.native_upper("日") == "日",
              "the console's capitals are the package's (U+0020 to U+04FF: accented, Greek and Cyrillic letters; ß and Japanese as they are), never a cut character")
        check("match 1 2 Original Menu|It needs a driver." in out and "nomatch 0" in out and "reasonunknown Something nobody wrote." in out
              and "reasonknown Original Menu cannot start now. It needs a driver this console does not have." in out,
              "the chooser finds a relayed message by its English (names and nested reasons taken as written), and shows an unknown text as written")
    else: check(False, "the generated C header compiles: " + c.stderr.decode(errors="replace")[:300])
else: skipped.append("C (no gcc)")

# ---- the bounded native table ----
b = L.ccsl_bytes("ru", {"a.b.c": "Назад", "a.b.d": "Готово"})
check(b[:4] == b"CCSL" and b[4] == 1 and b[6:8] == b"ru" and struct.unpack_from("<H", b, 8)[0] == 2, "native table header: magic, version, locale, count")
recs = [struct.unpack_from("<IIH", b, 10 + 10 * i) for i in range(2)]; base = 10 + 10 * 2
check(sorted(b[base + o: base + o + n].decode("utf-8") for _, o, n in recs) == ["Готово", "Назад"] and all(b[base + o + n] == 0 for _, o, n in recs) and recs == sorted(recs),
      "native table records: sorted by key hash, each string NUL-terminated at its stated length")
try: L.ccsl_bytes("en", {"a.b.c": "x\0y"}); check(False, "a NUL inside a message is refused")
except ValueError: check(True, "a NUL inside a message is refused")

# Setup and the phone shells read their keyed messages: none still carries its own copy of a keyed sentence (a pinned literal is not integration)
wired = [(k, c["source"]) for k, e in ENTRIES.items() if isinstance(e["en"], str) and len(e["en"]) >= 16 and "{" not in e["en"] for c in e["consumers"] if c.get("source") and c["source"].endswith((".iss", ".java", ".swift"))]
def code_only(path):   # the source without its comments (/* */, // to the line's end, and Setup's ; lines)
    t = re.sub(r"/\*.*?\*/", "", open(os.path.join(L.REPO, *path.split("/")), encoding="utf-8").read(), flags=re.S)
    return "\n".join(re.sub(r"(?<!:)//.*$", "", x) for x in t.split("\n") if not x.lstrip().startswith(";"))
_code = {}
kept = [(k, src) for k, src in wired if ENTRIES[k]["en"] in _code.setdefault(src, code_only(src))]
check(wired and not kept, f"Setup and phone call sites read their messages instead of carrying the English ({len(wired)} uses)" + (f": {kept[:6]}" if kept else ""))
check(L.render(ENTRIES["site.manifest.description"], None, {}) == "Browse NES games, build collections for NES Classic or SNES Classic, and back them up.", "the web app description is the approved English")
check(L.render(ENTRIES["player.import.choose"], None, {"place": "other", "where": "the folder <x>"}).startswith("Choose an exported file from the folder <x>."), "an unknown place is quoted as the host names it")
check(set(L.RULES["autonyms"].values()) == {"ENGLISH", "ESPAÑOL", "FRANÇAIS", "DEUTSCH", "ITALIANO", "PORTUGUÊS", "РУССКИЙ", "日本語"}, "the eight language names are exactly the approved ones")
# ---- the Help documents: keyed segments, composed back ----
import docs as D
r = subprocess.run([sys.executable, os.path.join(HERE, "docs.py"), "--check"], capture_output=True, text=True, encoding="utf-8")
check(r.returncode == 0, "the Help contract parts equal the documents' segments, and composing their English gives the documents back")
for doc in D.DOCS:
    ents = D.entries_for(doc); pseudo = {k: {"text": "⟦" + e["en"] + "⟧"} for k, e in ents.items()}
    out = D.compose(doc, pseudo)
    segs = D.txt_segments(out) if doc == "workbench_help" else D.html_segments(out)
    texts = [x[4] for x in segs] if doc == "workbench_help" else [x[2] for x in segs]
    want = ["⟦" + e["en"] + "⟧" for e in ents.values()]
    bad = next((f" — first difference at segment {i + 1}: {g[:80]!r} instead of {w[:80]!r}" for i, (g, w) in enumerate(zip(texts, want)) if g != w), "" if len(texts) == len(want) else f" — {len(texts)} segments instead of {len(want)}")
    check(texts == want, f"{doc}: a composed language keeps every segment in place, links and formatting included ({len(ents)} segments){bad}")
g = D.entries_for("guide")
check(all(e["use"] == "interface" for k, e in g.items() if ".credits." in k or ".about." in k) and any(".credits." in k for k in g) and any(".about." in k for k in g)
      and all(e["use"] == "help" for k, e in g.items() if ".credits." not in k and ".about." not in k), "Credits and About the Developer are interface text (path R); the rest of the guide is Help (path D)")
gtext = open(os.path.join(L.REPO, "tools/rom-pipeline/studio/guide.html"), encoding="utf-8").read()
terms = gtext[gtext.find("<!-- installation-terms:begin -->"):gtext.find("<!-- installation-terms:end -->")]
check(not any(e["en"][:60] in terms for e in g.values() if len(e["en"]) > 40), "the Installation Terms copied into the guide are not segmented (they stay English)")
_lt = {k: {"text": "⟦" + e["en"] + "⟧"} for k, e in ENTRIES.items() if k.startswith("site.legal_terms.") and isinstance(e["en"], str)}
_gc = D.compose("guide", _lt, "fr"); _ta, _tb = _gc.find("<!-- installation-terms:begin -->"), _gc.find("<!-- installation-terms:end -->")
_doc = lambda s: re.search(r'<div class="terms-doc".*?\n</div>', s, re.S).group(0)
check(_lt and "⟦" in _gc[_ta:_tb] and _doc(_gc[_ta:_tb]) == _doc(terms) and _gc[:_ta] == gtext[:gtext.find("<!-- installation-terms:begin -->")],
      "a composed guide shows the Installation Terms chapter's own words in the language; the binding terms inside it stay the English, unchanged")

# ---- every keyed message has a real caller ----
werr = L.wiring_errors(ENTRIES)
check(not werr, "every keyed message is asked for by its source, and every key a source asks for exists" + (f" ({len(werr)} problems: " + "; ".join(werr[:6]) + ")" if werr else ""))
fake = {"studio.t.unwired": {"en": "x", "use": "interface", "renderers": ["web"], "consumers": [{"product": "p", "screen": "s", "when": "w", "source": "tools/l10n/l10n.py"}], "_namespace": "studio"}}
check(any("not asked for" in x for x in L.wiring_errors(fake)), "a message nothing asks for is reported (a pinned literal is not integration)")
csrc = '#define TT(k) ccs_l10n("player.gp_session." k)\n#define TXK(k) TT(k "_pc")\n/* the game\'s menu */ m_add(TT("cancel")); m_add(TXK("controllers"));\n'
jsrc = "// the game's folder\nconst ok = /^a[\"']$/.test(v); const why = w => CCSL10N.t('player.fs_boundary.' + w); why('bad_name');\n"
pk = lambda k, s, t, by=False: L._asked_in_pieces(k, s, t, by, {})
check(pk("player.gp_session.cancel", "a.c", csrc) and pk("player.gp_session.controllers_pc", "a.c", csrc) and not pk("player.gp_session.cancel_all", "a.c", csrc)
      and not pk("player.gp_session.anything", "a.c", 'TT("anything")') and pk("player.fs_boundary.bad_name", "a.js", jsrc) and not pk("player.fs_boundary.bad_path", "a.js", jsrc)
      and pk("home.home.tile_label", "d.py", 'PREFIXES = ("home.home.",)', True) and not pk("home.theme_map.sign", "d.py", 'PREFIXES = ("home.home.",)', True)
      and pk("site.kit.heading", "k.py", "T = lambda k: l10n.T(\"site.kit.\" + k)  # the page's words\nx = f'<h2>{T(\"heading\")}</h2>'\n") and not pk("site.kit.text", "k.py", "T = lambda k: l10n.T(\"site.kit.\" + k)\nx = f'<h2>{T(\"heading\")}</h2>'\n"),
      "a key built from quoted pieces counts as asked for only when its prefix and every remaining piece are in that source (comments and regular expressions skipped)")
cerr, cst = L.call_errors(ENTRIES)
check(not cerr and cst["compared"] > 0, f"every call passes exactly its message's values ({cst['compared']} calls compared, {cst['values_at_run_time']} build them at run time)" + (f" — {len(cerr)} problems: " + "; ".join(cerr[:6]) if cerr else ""))
CE = {"studio.t.copied": {"en": "Copied {count} files to {where}.", "placeholders": {"count": {"type": "count", "fills": "n"}, "where": {"type": "path", "fills": "p"}}},
      "studio.t.kind": {"en": {"select": "kind", "file": "File {name}", "other": "Folder {name}"}, "placeholders": {"kind": {"type": "text", "fills": "k"}, "name": {"type": "text", "fills": "n"}}}}
def call_probs(src, name):
    out = []
    for line, keys, cond, names in L.call_values(src, name):
        for k in keys:
            ph = set(CE[k]["placeholders"]); v = CE[k]["en"]
            need = set.intersection(*[set(L.PH_RE.findall(x)) for x in L.branches(v).values()]) & ph
            if isinstance(v, dict): need.add(v.get("select"))
            if isinstance(v, dict) and names is not None and any(x not in L.branches(v) for x in L.select_literals(names.get(v["select"], ""))): out.append(line)
            elif names is not None and (need - set(names) or (not cond and set(names) - ph)): out.append(line)
    return out
good_cs = 'a = Msg.T("studio.t.copied", "count", n, "where", $"{dir}\\\\{(x ? "a" : "b")}");\nb = L10n.Msg.T("studio.t.kind", "kind", k, "name", f(")"));\n'
bad_cs = 'a = Msg.T("studio.t.copied", "count", n);\nb = Msg.T("studio.t.kind", "kind", k, "nmae", v);\n'
good_js = "x = CCSL10N.t('studio.t.copied', {count: n, where: `${a}/${b('}')}`});\ny = CCSL10N.t(\"studio.t.kind\", {kind, name: q});\n"
bad_js = "x = CCSL10N.t('studio.t.copied', {count: n});\ny = CCSL10N.t('studio.t.kind', {name: q});\n"
good_py = 'a = T("studio.t.copied", count=n, where=f"{d}/{e[\'k\']}")\nb = l10n.T("studio.t.kind", "en", None, kind=k, name=v)\n'
bad_py = 'a = T("studio.t.copied", count=n, were=p)\n'
check(not call_probs(good_cs, "a.cs") and not call_probs(good_js, "a.js") and not call_probs(good_py, "a.py")
      and call_probs(bad_cs, "a.cs") == [1, 2] and call_probs(bad_js, "a.js") == [1, 2] and call_probs(bad_py, "a.py") == [1],
      "a call that leaves out or misnames a value is found in C#, JavaScript and Python (strings, interpolation and nested calls read right)")
check(call_probs('Msg.T("studio.t.kind", "kind", busy ? "file" : "fodler", "name", n);', "a.cs") == [1] and call_probs("CCSL10N.t('studio.t.kind', {kind: 'file', name: n});", "a.js") == []
      and call_probs('T("studio.t.kind", kind="other" if d else "file", name=n)', "a.py") == [] and call_probs('T("studio.t.kind", kind="folder" if d else "file", name=n)', "a.py") == [1] and L.select_literals("a ? 'x' : \"y\"") == ["x", "y"] and L.select_literals("f(x)") == [],
      "a select value the source writes (a literal or a condition's two branches) must be one of the message's forms")
SD = {"en": {"select": "kind", "file": "File {name}", "folder": "Folder {name}"}, "placeholders": {"kind": {"type": "text", "fills": "k"}, "name": {"type": "text", "fills": "n"}}}
check(L.select_default(SD["en"]) == "folder" and L.render(SD, None, {"kind": "link", "name": "a"}) == "Folder a" and L.render(SD, None, {"kind": "file", "name": "a"}) == "File a"
      and L.select_default({"select": "k", "other": "o", "zed": "z"}) == "other" and L.render(SD, None, {"kind": "select", "name": "a"}) == "Folder a" and L.render(SD, None, {"kind": "plural", "name": "a"}) == "Folder a",
      "a select value with no form of its own shows the other form, or without one the alphabetically last (never an error, never a key on screen)")

# ---- relayed messages (another program writes the English; the program that shows it finds the key) ----
RE = {"workbench.test.copy_failed": {"en": "Could not copy {name} to {where}. Nothing was changed.", "relayed": True, "use": "interface", "consumers": [{"product": "x", "screen": "x", "when": "x", "source": "x.sh"}], "renderers": ["wpf"],
                                    "placeholders": {"name": {"type": "text", "fills": "x"}, "where": {"type": "path", "fills": "x"}}},
      "workbench.test.plain": {"en": "The console (a.b) is busy [*]?", "relayed": True, "use": "interface", "consumers": [{"product": "x", "screen": "x", "when": "x", "source": "x.sh"}], "renderers": ["wpf"]}}
samples = ["Could not copy save 1.bin to /media/USB (2)/x+y. Nothing was changed.", "The console (a.b) is busy [*]?", "The console (aXb) is busy [*]?", "Unknown words from a newer console"]
want = [("workbench.test.copy_failed", {"name": "save 1.bin", "where": "/media/USB (2)/x+y"}), ("workbench.test.plain", {}), None, None]
check([L.reason(s, RE) for s in samples] == want, "a relayed English message is recognized with its values; a lookalike or unknown text is not")
pyr = {}; exec(compile(G.py_module(RE, "0" * 64), "r", "exec"), pyr)
check([pyr["reason"](s) for s in samples] == [samples[0], samples[1], samples[2], samples[3]], "the Python adapter gives a relayed message back in English, and an unknown one as written")
node = shutil.which("node")
if node:
    prog = G.js_runtime(RE, "0" * 64) + "\nconsole.log(JSON.stringify(" + json.dumps(samples) + ".map(s=>CCSL10N.reason(s))));"
    r = run_js(node, prog, capture_output=True, text=True, encoding="utf-8")
    check(json.loads(r.stdout) == samples, "the JavaScript adapter recognizes the same relayed messages")
bad = []
for k, e in RE.items():
    try: G.cs_source({k: e}, "0" * 64)
    except Exception as x: bad.append(str(x))
check(not bad and "Reason(string english)" in G.cs_source(RE, "0" * 64), "the C# adapter has Reason() for relayed messages")
check(any("relayed message is one interface sentence" in x for x in L.validate_contract({"workbench.test.bad": dict(RE["workbench.test.plain"], use="help", _namespace="workbench")})), "only an interface sentence can be relayed")

# ---- the Python and shell adapters ----
pyns = {}; exec(compile(G.py_module(ENTRIES, L.digest(ENTRIES)), "ccs_l10n", "exec"), pyns)
V = json.load(open(os.path.join(HERE, "format-vectors.json"), encoding="utf-8")); bad = []
for loc, w in V["locales"].items():
    bad += [f"{loc} {x} d{d}" for d in (0, 1, 2) for x, y in zip(V["numbers"], w[f"d{d}"]) if pyns["format_number"](loc, x, d) != y]
    bad += [f"{loc} size {x}" for x, y in zip(V["sizes"], w["size"]) if pyns["format_size"](loc, x) != y]
    bad += [f"{loc} plural {x}" for x, y in zip(V["counts"], w["plural"]) if pyns["plural_category"](loc, x) != y]
check(not bad, "the generated Python module writes every format vector the same as the contract" + (": " + ", ".join(bad[:5]) if bad else ""))
en_ok = [k for k, e in ENTRIES.items() if isinstance(e["en"], str) and not e.get("placeholders")]
check(all(pyns["T"](k) == ENTRIES[k]["en"] for k in en_ok) and pyns["T"]("player.import.added") == ENTRIES["player.import.added"]["en"], "the generated Python module gives the contract's English")
pyns["use"]("ja", {"player.import.added": {"text": "追加しました。"}})
check(pyns["T"]("player.import.added") == "追加しました。" and pyns["T"](en_ok[0]) == ENTRIES[en_ok[0]]["en"], "a language's approved text is used, and a missing key keeps its English")
check(L.T("player.import.added") == ENTRIES["player.import.added"]["en"], "programs that run from the repository read the same English (l10n.T)")
sh = shutil.which("sh") or (shutil.which("bash") if os.name != "nt" else None)
if sh:
    t = {"nucleus.chooser.countdown": ENTRIES["nucleus.chooser.countdown"]} if "nucleus.chooser.countdown" in ENTRIES else {}
    sm = {"nucleus.test.files": {"en": {"plural": "n", "one": "{n} file", "other": "{n} files"}, "placeholders": {"n": {"type": "count", "fills": "x"}}}, "nucleus.test.text": {"en": "A {x} 'q' \\ & /", "placeholders": {"x": {"type": "text", "fills": "x"}}}}
    with tempfile.TemporaryDirectory() as td:
        open(os.path.join(td, "m.sh"), "w", newline="\n").write(G.sh_table(sm, "0" * 64))
        prog = ". ./m.sh; ccs_msg nucleus.test.text x '$HOME*'; echo; ccs_msg_count nucleus.test.files 1 n 1; echo; ccs_msg_count nucleus.test.files 21 n 21; echo; " + \
               " ".join(f"CCS_LOCALE={l}; printf '%s ' $(for i in {' '.join(map(str, V['counts']))}; do ccs_msg_plural $CCS_LOCALE $i; done); echo;" for l in V["locales"])
        r = subprocess.run([sh, "-c", prog], cwd=td, capture_output=True, text=True)
        lines = r.stdout.split("\n")
        want = ["A $HOME* 'q' \\ & /", "1 file", "21 files"] + [" ".join(V["locales"][l]["plural"]) + " " for l in V["locales"]]
        check(lines[:len(want)] == want, "the generated shell table fills values literally and chooses the same plural forms in every language")
else: skipped.append("shell table (no POSIX shell on this computer)")

# ---- the bundled fonts and the language selector's names ----
import hashlib
FD = os.path.join(HERE, "fonts"); rec = {f["file"]: f for f in json.load(open(os.path.join(FD, "FONTS.json"), encoding="utf-8"))["fonts"]}
check(all(os.path.getsize(os.path.join(FD, n)) == r["bytes"] and hashlib.sha256(open(os.path.join(FD, n), "rb").read()).hexdigest() == r["sha256"] and os.path.exists(os.path.join(FD, r["license_file"]))
          for n, r in rec.items()), f"every bundled font is the recorded file with its license ({', '.join(sorted(rec))})")
au = rec.get("NotoSansCJKjp-Autonyms.otf")
check(bool(au) and L.font_codepoints(os.path.join(FD, au["file"])) == {ord(c) for c in L.RULES["autonyms"]["ja"]} and au["made_from_sha256"] == rec["NotoSansCJKjp-Regular.otf"]["sha256"],
      "the selector's Japanese name font draws exactly 日本語 and was made from the bundled Noto Sans CJK JP")
latin = L.font_codepoints(os.path.join(FD, "NotoSans-Regular.ttf"))
check(all(ord(c) in latin for n in L.RULES["autonyms"].values() if n != L.RULES["autonyms"]["ja"] for c in n), "Noto Sans draws the other seven language names (accents and Cyrillic included)")
# the console's baker (HOME packages, the game player's menus, the start chooser): a letter its own face lacks comes from the fallback faces
for _p in (os.path.join(L.REPO, "tools", "companion"), os.path.join(L.REPO, "tools", "companion", "native_home")):
    if _p not in sys.path: sys.path.insert(0, _p)
try:
    import derive as DV   # the HOME baker (Pillow)
except ImportError as _e: DV = None; skipped.append(f"console font baker ({_e.name} not in this Python)")
if DV:
    _troot = os.path.join(L.REPO, "tools", "publish", "assets", "home"); _tmp = tempfile.mkdtemp()
    _want = list("Play ÉÑ ЖЁ№ ẞ «» " + DV.AUTONYM_TEXT)
    _infos = {n: DV.bake_font(n, f, w, px, _want, _troot, os.path.join(_tmp, n + ".ccsf")) for n, f, w, px in (("silk17", "silk", 400, 17), ("sans600_22", "sans", 600, 22), ("px13", "px", 400, 13))}
    check(all(not i["missing"] for i in _infos.values()) and "日本語" in _infos["silk17"]["fallback"].get("NotoSansCJKjp-Autonyms.otf", "") and "Ж" in _infos["sans600_22"]["fallback"].get("NotoSans-Regular.ttf", "")
          and "Ж" not in "".join(_infos["px13"]["fallback"].values()) and set(DV.fallback_licenses(set(_infos["silk17"]["fallback"]))) == {"OFL-NotoSans.txt", "COPYRIGHT-NotoSans.txt", "OFL-NotoSansCJK.txt", "COPYRIGHT-NotoSansCJK.txt"}
          and DV.fallback_used("silk", 400, 17, _want, _troot) == _infos["silk17"]["fallback"],
          "the console's fonts draw the eight language names and other languages' letters: the role's own face first (Press Start 2P has its Cyrillic), then Noto Sans and the 日本語 subset, with their license files")
try:
    import fontTools
    r = subprocess.run([sys.executable, os.path.join(HERE, "make_autonym_font.py"), "--check"], capture_output=True, text=True)
    check(r.returncode == 0, "the Japanese name font rebuilds byte for byte from its generator")
except ImportError: skipped.append("autonym font rebuild (fontTools 4.68.0 not in this Python)")
# ---- the website's composed pages: the Store keeps its Amazon Associates statement in English, its other texts compose ----
import compose_python as CP, html as _html
_store = "tools/publish/site-static/store/index.html"; _desc = "store.index.a_curated_list_of_links_to"
def _disc(t): m = re.search(r'id="disclosure"[^>]*>(.*?)</p>', t, re.S); return _html.unescape(m.group(1)) if m else None
def _mdesc(t): m = re.search(r'<meta name="description" content="([^"]*)"', t); return _html.unescape(m.group(1)) if m else None
_others = [l for l in L.LOCALES if l != "en"]
_absent = {l: CP.outputs(ENTRIES, l, {})[f"tools/publish/site-static/store/index.{l}.html"] for l in _others}
check(len(_absent) == 7 and all(_disc(t) == am["en"] for t in _absent.values()), "each of the seven other languages' Store pages, with no row for the statement, shows it in its exact English")
_given = CP.compose(_store, {AMAZON: {"text": "Made-up replacement text."}, _desc: {"text": "Made-up description."}})
check(_disc(_given) == am["en"] and _mdesc(_given) == "Made-up description." and not ENTRIES[_desc].get("english_only"),
      "the Store composer keeps the statement's English when a caller supplies other text for it, and composes a supplied text for the page's description")
for s in skipped: print("SKIPPED " + s)
print(f"{passed} passed, {failed} failed" + (f", {len(skipped)} skipped" if skipped else ""))
sys.exit(1 if failed else 0)
