"""Bake the player's menu fonts (CCSF2 atlases, the native HOME's own format and baker): the HOME's Silkscreen for headings and Barlow
for text, at the sizes the player's 1280 x 720 menus use and at twice those sizes (<name>-2x.ccsf: the game window's full-resolution canvas),
covering printable ASCII, Latin-1, the other Latin letters and punctuation the eight languages use, Cyrillic, the eight language names
and the punctuation the menus and game titles use. A letter the face lacks comes from the localization fallback faces (Noto Sans, the
日本語 subset: derive.py FALLBACK_FACES), whose license files are copied beside the atlases; a character outside the set is drawn as a box.
With --pages-chars, the characters of that UTF-8 text file the atlases do not hold (Japanese) also become the shared fallback pages in
<out dir>/pages (tools/companion/native_home/pages.py: the tiers of the menu sizes, at 1x and twice the size, with their license files),
which the player and the start chooser open beside these fonts. Without it nothing else is written: the output is as it always was.
  python bake_fonts.py <theme root: the site's brand/home folder> <out dir> [--pages-chars FILE]"""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(HERE, "..", "companion", "native_home")); sys.path.insert(0, os.path.join(HERE, "..", "companion"))
import derive as DV   # noqa: E402
FONTS = [("silk17", "silk", 400, 17), ("sans700_30", "sans", 700, 30), ("sans600_22", "sans", 600, 22), ("sans400_17", "sans", 400, 17)]
CHARS = ([chr(c) for c in range(0x20, 0x7F)] + [chr(c) for c in range(0xA0, 0x100)] + list("‘’“”–—…·•×←→↑↓™®©")
         + list("ŒœŸẞ„‚‹›€\u202f") + [chr(c) for c in range(0x400, 0x460)] + ["№"]   # French, German, Portuguese and Russian letters and marks
         + sorted(set(DV.AUTONYM_TEXT) - {" "}))                                     # ENGLISH … 日本語
CHARS = sorted(set(CHARS), key=CHARS.index)
PAGE_TIERS = (16, 22, 32)   # the menu sizes' nearest tiers: 17 px -> 16, 22 -> 22, 30 -> 32
def main(theme_root: str, out: str, pages_chars: str | None = None) -> None:
    os.makedirs(out, exist_ok=True)
    import shutil   # the atlases are made from these fonts: their licenses travel with them
    shutil.copy2(os.path.join(DV.FONTS_DIR, "OFL-Barlow.txt"), out); shutil.copy2(os.path.join(theme_root, "fonts", "OFL-Silkscreen.txt"), out)
    used = set()
    for name, fam, w, px in FONTS:   # the computer's game window: no pixel typeface (the headings' Silkscreen becomes its smooth stand-in)
        hd = DV.HD_FACES.get(fam); gf = (hd[0], hd[1], max(1, round(px * hd[2])), hd[3]) if hd else None; gf2 = (hd[0], hd[1], max(1, round(px * 2 * hd[2])), hd[3]) if hd else None
        info = DV.bake_font(name, fam, w, px, CHARS, theme_root, os.path.join(out, name + ".ccsf"), glyphs_from=gf); used |= set(info.get("fallback") or {})
        print(name, os.path.getsize(os.path.join(out, name + ".ccsf")), "bytes", ("missing: " + ascii("".join(info.get("missing") or []))) if isinstance(info, dict) and info.get("missing") else "")
        info2 = DV.bake_font(name, fam, w, px * 2, CHARS, theme_root, os.path.join(out, name + "-2x.ccsf"), glyphs_from=gf2); used |= set(info2.get("fallback") or {})
        print(name + "-2x", os.path.getsize(os.path.join(out, name + "-2x.ccsf")), "bytes")
    for lic, src in DV.fallback_licenses(used).items(): shutil.copy2(src, os.path.join(out, lic))
    if pages_chars:   # the characters the atlases do not hold, and the eight language names, in the shared tier pages
        from native_home import pages as PG
        text = open(pages_chars, encoding="utf-8").read(); have = set(CHARS)
        rep = PG.build_pages(sorted({c for c in text if c not in have and c.isprintable()} | set(PG.autonym_chars())), os.path.join(out, "pages"), PAGE_TIERS, hd=True)
        print("pages", rep["characters"], "characters,", rep["pages"], "pages,", rep["total_bytes"], "bytes", ("missing: " + ascii(rep["missing"])) if rep["missing"] else "")
if __name__ == "__main__":
    import argparse
    ap = argparse.ArgumentParser(description="bake the player's menu fonts"); ap.add_argument("theme_root"); ap.add_argument("out"); ap.add_argument("--pages-chars", help="UTF-8 text whose other characters become <out>/pages")
    a = ap.parse_args(); main(a.theme_root, a.out, a.pages_chars)
