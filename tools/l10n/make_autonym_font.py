"""The small font that draws 日本語 in every language selector, so a page in another language never loads the whole Japanese face for
three characters. It is Noto Sans CJK JP Regular (tools/l10n/fonts) cut down to the Japanese language name's characters with fontTools'
subsetter; the result keeps the font's copyright and its SIL Open Font License (OFL-NotoSansCJK.txt), and FONTS.json records how it was
made. The other seven language names are drawn by the Latin/Cyrillic faces.
  python tools/l10n/make_autonym_font.py [--check]      (needs fontTools 4.68.0; --check rebuilds in memory and compares)
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import hashlib, io, json, os, sys
HERE = os.path.dirname(os.path.abspath(__file__)); FONTS = os.path.join(HERE, "fonts")
SRC, OUT = os.path.join(FONTS, "NotoSansCJKjp-Regular.otf"), os.path.join(FONTS, "NotoSansCJKjp-Autonyms.otf")
TEXT = json.load(open(os.path.join(HERE, "rules.json"), encoding="utf-8"))["autonyms"]["ja"]
FONTTOOLS = "4.68.0"

def build() -> bytes:
    import fontTools
    from fontTools import subset
    if fontTools.version != FONTTOOLS: raise SystemExit(f"fontTools {FONTTOOLS} is needed (found {fontTools.version})")
    opts = subset.Options(); opts.name_IDs = ["*"]; opts.name_languages = ["*"]; opts.notdef_outline = True; opts.recalc_timestamp = False
    opts.layout_features = []; opts.hinting = False; opts.drop_tables += ["DSIG"]
    font = subset.load_font(SRC, opts); s = subset.Subsetter(opts); s.populate(text=TEXT); s.subset(font)
    buf = io.BytesIO(); subset.save_font(font, buf, opts); return buf.getvalue()

if __name__ == "__main__":
    b = build()
    if "--check" in sys.argv:
        same = os.path.exists(OUT) and open(OUT, "rb").read() == b
        print("autonym font " + ("matches" if same else "DIFFERS")); sys.exit(0 if same else 1)
    open(OUT, "wb").write(b)
    p = os.path.join(FONTS, "FONTS.json"); rec = json.load(open(p, encoding="utf-8"))
    rec["fonts"] = [f for f in rec["fonts"] if f["file"] != os.path.basename(OUT)] + [{
        "file": os.path.basename(OUT), "bytes": len(b), "sha256": hashlib.sha256(b).hexdigest(), "family": "Noto Sans CJK JP", "style": "Regular",
        "made_from": "NotoSansCJKjp-Regular.otf", "made_from_sha256": hashlib.sha256(open(SRC, "rb").read()).hexdigest(), "characters": TEXT,
        "made_with": f"fontTools {FONTTOOLS} subsetter (tools/l10n/make_autonym_font.py)", "use": "the Japanese language name in language selectors",
        "license": "SIL Open Font License 1.1", "license_file": "OFL-NotoSansCJK.txt", "copyright_file": "COPYRIGHT-NotoSansCJK.txt", "copyright": "© 2014-2021 Adobe (http://www.adobe.com/)."}]
    open(p, "w", encoding="utf-8", newline="\n").write(json.dumps(rec, ensure_ascii=False, indent=1) + "\n")
    print(f"wrote {OUT} ({len(b):,} bytes)")
