r"""Shared fallback glyph pages for the native text runtime (tools/console-simulator/core/font.c, font_pages_open).

A role atlas (derive.bake_font) carries the letters its role draws: Latin, Cyrillic and the eight language names. Japanese is not
baked into each role: it lives in pages shared by every role, one group of pages per size tier (TIERS: 12, 16, 22 and 32 px; a PC
preview set also carries each tier at twice the size, drawn when the stage is shown at twice the resolution). A role draws a
character its atlas lacks from the 1x tier nearest its own size (a tie: the smaller), and the runtime reads a page the first time
one of its characters is measured or drawn. The glyphs are made exactly as bake_font makes another language's letter: the first
fallback face that has the character (Noto Sans, the 日本語 subset, Noto Sans CJK JP; derive.FALLBACK_FACES) at the tier's size,
with the same coverage curve.

A page set (one folder):
  pages.idx           the index the runtime reads (below)
  p<px>-<k>.ccsf      page k of the <px> tier: a CCSF2 atlas (the role atlas format) of its characters, code points ascending
  p<px>-2x-<k>.ccsf   the same characters at twice the size (PC preview sets only; never a console package's)
  pages.json          what was built: per tier and page its characters, bytes and SHA-256 (not read by the runtime)
  OFL-*.txt, COPYRIGHT-*.txt   the license and copyright files of the faces the glyphs come from

pages.idx (little-endian):
  "CCSPAGE1", u32 ncp, u32 ntiers, u32 cp[ncp] (strictly ascending: every character of the set, the same in every tier),
  then per tier: u32 px, u32 base_px (the 1x tier it draws for; px itself for a 1x tier), u32 scale (1 or 2), u32 npages,
  and per page: u32 first, u32 count (its characters are cp[first .. first + count - 1]; pages follow one another without gaps),
  u32 bytes (the page file's size), char name[24] (the file name, NUL-padded)
Every page is at most PAGE_LIMIT bytes (the runtime refuses a larger one); a tier larger than that is split at character
boundaries in code point order. The output is deterministic: the same characters, faces and options always give the same bytes.

The subset a package carries: the approved interface text of its locale, every character of its collection's names and
descriptions, and the eight language names (always). page_chars() keeps the characters the role atlases do not carry.

  python pages.py OUT (--chars-file FILE | --set NAME) [--tiers 12,16,22,32] [--hd] [--page-limit BYTES]
  NAME (measurement sets, built from the bundled Noto Sans CJK JP's own coverage): kana | names | kanji500 | kanji1000 | kanji2000 | kanji3000
"""
from __future__ import annotations
import hashlib, json, os, shutil, struct, sys
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
if os.path.dirname(HERE) not in sys.path: sys.path.insert(0, os.path.dirname(HERE))   # tools/companion: the native_home package
from native_home import derive as DV   # noqa: E402

TIERS = (12, 16, 22, 32)
PAGE_LIMIT = 4 << 20            # bytes per page file (font.c FONT_PAGE_MAX_BYTES)
CJK_FACE = "NotoSansCJKjp-Regular.otf"   # a character a role would draw from this face goes into the pages instead (package.py)
# the package limits a page set stays within (tools/game-app/package/SPEC.md LIMITS): per file, in all, files
SET_FILE_MAX = 16 << 20; SET_BYTES_MAX = 128 << 20; SET_FILES_MAX = 256
INDEX_MAGIC = b"CCSPAGE1"
NAME_LEN = 24                   # font.c PAGE_NAME
SCHEMA = "ccs-font-pages/1"
CURVE = bytes(int(255 * (v / 255) ** DV.COVERAGE_EXP + 0.5) for v in range(256))   # bake_font's coverage curve
FIRST_PAGE_CP = 0x2E80          # page_chars: CJK radicals and everything after (CJK, kana, the fullwidth forms)

def _l10n():
    p = os.path.normpath(os.path.join(HERE, "..", "..", "l10n"))
    if p not in sys.path: sys.path.insert(0, p)
    import l10n
    return l10n

_CMAP: dict = {}
def face_codepoints(name: str) -> set:
    """the code points a fallback face (derive.FALLBACK_FACES file name) maps; empty when the face is not present"""
    if name not in _CMAP:
        p = DV.fallback_path(name); _CMAP[name] = _l10n().font_codepoints(p) if p else set()
    return _CMAP[name]

def autonym_chars() -> list[str]:
    return sorted(set(DV.AUTONYM_TEXT) - {" "})

def page_chars(text) -> list[str]:
    """the characters of text that belong in the pages: those the role atlases do not carry (U+2E80 and up), plus the eight
    language names, which every page set holds"""
    return sorted({c for c in text if ord(c) >= FIRST_PAGE_CP} | set(autonym_chars()))

# ---- measurement character sets (synthetic: the real sets come from approved text) --------------------------------------------
def kana_punct() -> list[str]:
    """every kana and the Japanese punctuation and fullwidth forms the bundled CJK face maps: CJK symbols and punctuation
    U+3000-303F, hiragana U+3041-309F, katakana U+30A0-30FF, fullwidth ASCII U+FF01-FF5E"""
    have = face_codepoints("NotoSansCJKjp-Regular.otf")
    cps = list(range(0x3000, 0x3040)) + list(range(0x3041, 0x30A0)) + list(range(0x30A0, 0x3100)) + list(range(0xFF01, 0xFF5F))
    return [chr(c) for c in cps if c in have]

def jis_kanji(n: int) -> list[str]:
    """the first n kanji of JIS X 0208 in its own order (level 1, rows 16-47, then level 2), as the bundled CJK face maps them"""
    have = face_codepoints("NotoSansCJKjp-Regular.otf"); out = []
    for row in range(16, 85):
        for cell in range(1, 95):
            try: ch = bytes((0xA0 + row, 0xA0 + cell)).decode("euc_jp")
            except UnicodeDecodeError: continue
            if len(ch) == 1 and ord(ch) in have and ch not in out: out.append(ch)
            if len(out) >= n: return out
    return out

# a synthetic collection: Famicom-era Japanese game names (title text only, for measurement)
SAMPLE_NAMES = ("ドンキーコング", "マリオブラザーズ", "スーパーマリオブラザーズ", "スーパーマリオブラザーズ3", "スーパーマリオUSA", "ゼルダの伝説",
                "リンクの冒険", "メトロイド", "光神話 パルテナの鏡", "星のカービィ 夢の泉の物語", "ドクターマリオ", "アイスクライマー", "バルーンファイト",
                "エキサイトバイク", "ドンキーコングJR.", "パックマン", "ゼビウス", "マッピー", "ギャラガ", "グラディウス", "悪魔城ドラキュラ", "魔界村",
                "ロックマン2 Dr.ワイリーの謎", "ファイナルファンタジーIII", "ドラゴンクエストIII そして伝説へ…", "ダウンタウン熱血物語",
                "熱血高校ドッジボール部", "スーパー魂斗羅", "忍者龍剣伝", "ファイアーエムブレム 暗黒竜と光の剣", "つっぱり大相撲", "マリオオープンゴルフ",
                "ダブルドラゴンII", "ソロモンの鍵", "天地を喰らうII 諸葛孔明伝", "新・鬼ヶ島", "謎の村雨城", "ワイワイワールド")

def measurement_set(name: str) -> list[str]:
    """kana: kana_punct + the language names; names: that + every character of SAMPLE_NAMES; kanjiN: kana + the first N JIS kanji"""
    base = set(kana_punct()) | set(page_chars(""))
    if name == "kana": return sorted(base)
    if name == "names": return sorted(base | set(page_chars("".join(SAMPLE_NAMES))))
    if name.startswith("kanji") and name[5:].isdigit(): return sorted(base | set(jis_kanji(int(name[5:]))))
    raise ValueError(f"unknown set {name}")

# ---- glyphs ------------------------------------------------------------------------------------------------------------------
_GLYPHS: dict = {}
def glyph(ch: str, px: int):
    """(face file name, advance in 1/64 px, x0, y0, w, h, coverage bytes) of ch at px, as bake_font makes another language's
    letter (the first fallback face that has it), or None when no face has it. Whitespace: the advance only."""
    key = (px, ch)
    if key in _GLYPHS: return _GLYPHS[key]
    r = None
    for n, f in DV.fallback_faces(px):
        if ord(ch) not in face_codepoints(n): continue
        if not ch.strip(): r = (n, int(round(f.getlength(ch) * 64)), 0, 0, 0, 0, b""); break
        if DV._missing(f, ch): continue
        adv = f.getlength(ch); x0, y0, x1, y1 = f.getbbox(ch, anchor="ls"); w, h = max(0, x1 - x0), max(0, y1 - y0); bits = b""
        if w and h:
            im = Image.new("L", (w, h), 0); ImageDraw.Draw(im).text((-x0, -y0), ch, font=f, fill=255, anchor="ls"); bits = im.tobytes().translate(CURVE)
        r = (n, int(round(adv * 64)), x0, y0, w, h, bits); break
    _GLYPHS[key] = r
    return r

def _metrics(px: int) -> tuple[int, int, int]:
    p = DV.fallback_path("NotoSansCJKjp-Regular.otf") or DV.fallback_path("NotoSans-Regular.ttf")
    return DV._typo_metrics(p, px) if p else (px, 0, 0)

def page_file(px: int, glyphs) -> bytes:
    """a CCSF2 atlas (derive.bake_font's layout) of glyphs: [(cp, adv, x0, y0, w, h, bits)], code points ascending"""
    asc, desc, gap = _metrics(px); blob = bytearray(); recs = []
    for cp, adv, x0, y0, w, h, bits in glyphs: recs.append(struct.pack("<IihhHHI", cp, adv, x0, y0, w, h, len(blob))); blob += bits
    return DV.FONT_MAGIC + struct.pack("<iiiiII", px, asc, desc, gap, len(recs), 0) + b"".join(recs) + struct.pack("<I", len(blob)) + bytes(blob)

def page_size(glyphs) -> int: return 6 + 24 + 20 * len(glyphs) + 4 + sum(len(g[6]) for g in glyphs)

def split(glyphs, limit: int) -> list[list]:
    """consecutive runs of glyphs (code point order), each page file at most limit bytes"""
    pages, cur, size = [], [], 34
    for g in glyphs:
        add = 20 + len(g[6])
        if 34 + add > limit: raise ValueError(f"U+{g[0]:04X} alone is larger than a page ({34 + add} > {limit} bytes)")
        if cur and size + add > limit: pages.append(cur); cur, size = [], 34
        cur.append(g); size += add
    if cur: pages.append(cur)
    return pages

def page_name(base: int, scale: int, k: int) -> str:
    return f"p{base}-{k}.ccsf" if scale == 1 else f"p{base}-{scale}x-{k}.ccsf"

def index_bytes(cps: list[int], tiers: list[dict]) -> bytes:
    out = bytearray(INDEX_MAGIC + struct.pack("<II", len(cps), len(tiers)) + struct.pack(f"<{len(cps)}I", *cps))
    for t in tiers:
        out += struct.pack("<IIII", t["px"], t["base_px"], t["scale"], len(t["pages"]))
        for p in t["pages"]:
            nm = p["file"].encode("ascii"); assert len(nm) < NAME_LEN
            out += struct.pack("<III", p["first"], p["count"], p["bytes"]) + nm.ljust(NAME_LEN, b"\0")
    return bytes(out)

def _bytes(path: str) -> bytes:
    with open(path, "rb") as f: return f.read()

def read_index(path: str) -> dict:
    """pages.idx as {"cps": [...], "tiers": [{"px", "base_px", "scale", "pages": [{"first", "count", "bytes", "file"}]}]}"""
    b = _bytes(path)
    if b[:8] != INDEX_MAGIC: raise ValueError("not a CCSPAGE1 index")
    ncp, nt = struct.unpack_from("<II", b, 8); cps = list(struct.unpack_from(f"<{ncp}I", b, 16)); o = 16 + 4 * ncp; tiers = []
    for _ in range(nt):
        px, base, scale, npg = struct.unpack_from("<IIII", b, o); o += 16; pages = []
        for _ in range(npg):
            first, count, size = struct.unpack_from("<III", b, o); name = b[o + 12:o + 12 + NAME_LEN].rstrip(b"\0").decode("ascii"); o += 12 + NAME_LEN
            pages.append({"first": first, "count": count, "bytes": size, "file": name})
        tiers.append({"px": px, "base_px": base, "scale": scale, "pages": pages})
    if o != len(b): raise ValueError("trailing bytes in the index")
    return {"cps": cps, "tiers": tiers}

def read_page(path: str) -> dict:
    """a CCSF2 file as {"px", "glyphs": {cp: (adv, x0, y0, w, h, bits)}}"""
    b = _bytes(path); assert b[:6] == DV.FONT_MAGIC
    px, _a, _d, _g, ng, nk = struct.unpack_from("<iiiiII", b, 6); o = 30; recs = []
    for _ in range(ng): recs.append(struct.unpack_from("<IihhHHI", b, o)); o += 20
    o += 12 * nk; nbits = struct.unpack_from("<I", b, o)[0]; o += 4; blob = b[o:o + nbits]
    return {"px": px, "glyphs": {r[0]: (r[1], r[2], r[3], r[4], r[5], blob[r[6]:r[6] + r[4] * r[5]]) for r in recs}, "order": [r[0] for r in recs]}

def set_files(src: str, hd: bool = False) -> dict[str, bytes]:
    """the files a package carries of the page set in src: {file name: bytes}. Without hd the twice-size tiers are left out and the
    index lists only the 1x tiers (a console draws at 1x); the license and copyright files travel with the pages; pages.json (the
    build report) stays behind. Every page is checked against the size its index lists."""
    idx = read_index(os.path.join(src, "pages.idx")); tiers = [t for t in idx["tiers"] if hd or t["scale"] == 1]
    out = {"pages.idx": index_bytes(idx["cps"], tiers)}
    for t in tiers:
        for p in t["pages"]:
            b = _bytes(os.path.join(src, p["file"]))
            if len(b) != p["bytes"] or len(b) > PAGE_LIMIT: raise ValueError(f"{p['file']} is not the page its index lists")
            out[p["file"]] = b
    for f in sorted(os.listdir(src)):
        if f.startswith(("OFL-", "COPYRIGHT-")): out[f] = _bytes(os.path.join(src, f))
    return out

def set_summary(files: dict[str, bytes]) -> dict:
    """what a package reports of its page set: characters, tiers, files and bytes, and whether the set is within the package limits"""
    idx = files.get("pages.idx", b""); ncp, nt = struct.unpack_from("<II", idx, 8) if len(idx) >= 16 else (0, 0); tiers = []; o = 16 + 4 * ncp
    for _ in range(nt):
        px, _base, scale, npg = struct.unpack_from("<IIII", idx, o); o += 16 + npg * (12 + NAME_LEN); tiers.append(f"{px}" + ("" if scale == 1 else f"@{scale}x"))
    pages = {n: len(b) for n, b in files.items() if n.endswith(".ccsf")}; total = sum(len(b) for b in files.values())
    problems = [f"{n} is larger than {SET_FILE_MAX:,} bytes" for n, b in files.items() if len(b) > SET_FILE_MAX]
    if total > SET_BYTES_MAX: problems.append(f"the page set is larger than {SET_BYTES_MAX:,} bytes")
    if len(files) > SET_FILES_MAX: problems.append(f"the page set has more than {SET_FILES_MAX} files")
    return {"characters": ncp, "tiers": tiers, "files": len(files), "pages": len(pages), "page_bytes": sum(pages.values()), "largest_page": max(pages.values(), default=0),
            "index_bytes": len(idx), "bytes": total, "problems": problems}

def build_pages(chars, out: str, tiers=TIERS, hd: bool = False, page_limit: int = PAGE_LIMIT, licenses: bool = True) -> dict:
    """bakes the page set of chars into the folder out (created; page files it holds from an earlier build are replaced) and
    returns the report written to pages.json. hd: each tier also at twice the size (the PC preview's)."""
    if not 64 <= page_limit <= PAGE_LIMIT: raise ValueError(f"page limit {page_limit} outside 64..{PAGE_LIMIT}")
    tiers = sorted(set(int(t) for t in tiers))
    if not tiers or len(tiers) * (2 if hd else 1) > 16 or any(not 4 <= t <= 256 for t in tiers): raise ValueError("tiers: 1 to 8 sizes of 4 to 256 px")
    wanted = sorted({c for c in chars if ord(c) >= 0x20 and ord(c) != 0x7F})
    have = [c for c in wanted if glyph(c, tiers[0]) is not None]
    missing = "".join(c for c in wanted if glyph(c, tiers[0]) is None)
    if not have: raise ValueError("no character of the set is in a fallback face")
    cps = [ord(c) for c in have]
    os.makedirs(out, exist_ok=True)
    for f in os.listdir(out):
        if (f.startswith("p") and f.endswith(".ccsf")) or f in ("pages.idx", "pages.json"): os.remove(os.path.join(out, f))
    specs = [(t, t, 1) for t in tiers] + ([(2 * t, t, 2) for t in tiers] if hd else [])
    rep_tiers, faces, total = [], {}, 0
    for px, base, scale in specs:
        gl = []
        for c in have:
            g = glyph(c, px)
            if g is None: raise ValueError(f"U+{ord(c):04X} has a face at {tiers[0]} px but none at {px} px")
            gl.append((ord(c),) + g[1:])
            if scale == 1 and px == tiers[0]: faces[g[0]] = faces.get(g[0], 0) + 1
        pages, first, tbytes = [], 0, 0
        for k, run in enumerate(split(gl, page_limit)):
            data = page_file(px, run); name = page_name(base, scale, k)
            with open(os.path.join(out, name), "wb") as f: f.write(data)
            pages.append({"file": name, "first": first, "count": len(run), "first_cp": f"U+{run[0][0]:04X}", "last_cp": f"U+{run[-1][0]:04X}",
                          "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()})
            first += len(run); tbytes += len(data)
        rep_tiers.append({"px": px, "base_px": base, "scale": scale, "bytes": tbytes, "pages": pages}); total += tbytes
    idx = index_bytes(cps, rep_tiers)
    with open(os.path.join(out, "pages.idx"), "wb") as f: f.write(idx)
    lic = DV.fallback_licenses(set(faces)) if licenses else {}
    lic_bytes = 0
    for n, src in sorted(lic.items()): shutil.copyfile(src, os.path.join(out, n)); lic_bytes += os.path.getsize(src)
    rep = {"schema": SCHEMA, "characters": len(cps), "missing": missing, "page_limit": page_limit, "tiers": rep_tiers,
           "index": {"file": "pages.idx", "bytes": len(idx), "sha256": hashlib.sha256(idx).hexdigest()},
           "faces": dict(sorted(faces.items())), "licenses": sorted(lic), "license_bytes": lic_bytes,
           "page_bytes": total, "total_bytes": total + len(idx) + lic_bytes,
           "largest_page": max(p["bytes"] for t in rep_tiers for p in t["pages"]), "pages": sum(len(t["pages"]) for t in rep_tiers)}
    with open(os.path.join(out, "pages.json"), "w", encoding="utf-8", newline="\n") as f: json.dump(rep, f, indent=1, ensure_ascii=False); f.write("\n")
    return rep

def main(argv=None) -> int:
    import argparse
    ap = argparse.ArgumentParser(description="bake shared fallback glyph pages")
    ap.add_argument("out"); g = ap.add_mutually_exclusive_group(required=True)
    g.add_argument("--chars-file", help="UTF-8 text: its page characters (page_chars) are baked"); g.add_argument("--set", help="a measurement set")
    ap.add_argument("--tiers", default=",".join(map(str, TIERS))); ap.add_argument("--hd", action="store_true"); ap.add_argument("--page-limit", type=int, default=PAGE_LIMIT)
    a = ap.parse_args(argv)
    chars = measurement_set(a.set) if a.set else page_chars(_bytes(a.chars_file).decode("utf-8"))
    rep = build_pages(chars, a.out, [int(t) for t in a.tiers.split(",")], a.hd, a.page_limit)
    for t in rep["tiers"]: print(f"{t['px']:>3} px x{t['scale']} (tier {t['base_px']}): {t['bytes']:,} bytes in {len(t['pages'])} page(s)")
    print(f"{rep['characters']} characters, {rep['pages']} pages, largest {rep['largest_page']:,} bytes, total {rep['total_bytes']:,} bytes"
          + (f"; not in any face: {rep['missing']!r}" if rep["missing"] else ""))
    return 0

if __name__ == "__main__":
    sys.exit(main())
