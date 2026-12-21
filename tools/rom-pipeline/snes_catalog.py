"""Build the SNES game catalog data: the reference library, the curated catalog and the game covers.

  python snes_catalog.py --no-intro DAT --tosec DAT --libretro-dats DAT [--metadat DIR] [--libretro-commit SHA]
                         [--art-zip ZIP] [--art-report JSON] --out SITE_DATA [--generated TEXT] [--check]

Inputs (every path is an argument; nothing here names a private folder):
  --no-intro, --tosec, --libretro-dats   the three SNES reference DATs of libretro-database (metadat/no-intro, metadat/tosec and
                     metadat/libretro-dats, "Nintendo - Super Nintendo Entertainment System.dat"): names, regions and the CRC-32, MD5
                     and SHA-1 of each headerless cartridge image. Metadata only.
  --metadat DIR      optional: a folder with libretro-database's metadat files for the same system, one subfolder per kind
                     (genre, developer, publisher, releaseyear, maxusers, enhancement_hw), each holding
                     "Nintendo - Super Nintendo Entertainment System.dat"
  --libretro-commit  the libretro-database commit the DATs and metadat files were taken from; written into each source record with
                     its address, together with each file's own git blob hash (computed here) so the copy can be checked
  --art-zip ZIP      optional: an archive of SNES game files with associated composite images (ARTWORK-MANIFEST.csv lists each image
                     and the game files it belongs to). Used for the covers only: each listed game file is read as a stream and
                     hashed; its bytes are never written anywhere. An image becomes a version's cover only when the game file it
                     belongs to is that version by content (its SHA-1, or the SHA-1 after a 512-byte copier prefix when its length
                     is 512 bytes past a multiple of 1,024). File names and labels never decide which game an image shows.
  --art-report JSON  optional, outside --out: every image's decision (used, or why not), for a private coverage report
  --generated TEXT   the "generated" value written into both files (default: the No-Intro DAT's version date), so a rebuild from
                     the same inputs gives the same bytes
  --check            build everything in memory and compare it with what is in --out; nothing is written

Outputs, in --out (the repository's site-data folder):
  snes/library.json      {generated, source, counts, titles, versions}: every SNES reference version (one per distinct SHA-1)
  snes/catalog.json      {generated, source, games}: the curated set, one row per curated title
  snes/art-index.json    each SNES cover file: the versions that use it, its size and its SHA-256
  art/<id>.jpg           a cover for each version whose own game file has an image (480 pixels wide, the whole picture)

Rules:
  identity   a version is a reference record; its id is the first 16 hex digits of its SHA-1 (the headerless image). A SHA-1 in more
             than one DAT is one version, described by the first of No-Intro, TOSEC, libretro-dats. Records that are not cartridge
             game images are left out: No-Intro's enhancement-chip program dumps and other .bin files, and libretro-dats records
             that are not .sfc images (Satellaview .bs files that need the BS-X BIOS, manuals, XML).
  regions    as the DAT's region field gives them; region_group() of regions.py sorts them into one group
  kind       from the reference name only: retail, unlicensed, pirate, aftermarket, homebrew, translation, hack, beta, proto, demo,
             sample, other (see KINDS). licensed is "unlicensed" for (Unl), (Pirate), TOSEC [p] and (PD); else "licensed".
  titles     versions are grouped by their title with case, punctuation and spacing ignored, and by licensed status; a TOSEC or
             libretro-dats version joins the No-Intro title of the same name (TOSEC writes "Act Raiser", No-Intro "ActRaiser")
             and takes its licensed status, as those DATs record none. A title's recommended version is chosen by reference
             (No-Intro first: its names mark prototypes, competition carts and pirate copies that TOSEC's names often do not),
             then kind (retail first), then original release before re-release, then region (USA, World, several, Europe, Japan,
             other; within a group USA before Canada and Europe before a single country), then the latest revision.
  curated    a title is curated when its recommended version is a No-Intro version of kind retail, unlicensed, aftermarket or
             homebrew: every documented licensed title in every region, and the documented unlicensed, aftermarket and homebrew
             ones. Translations, hacks, betas, prototypes, demos, samples, pirate copies, defective dumps and versions known only to
             TOSEC or libretro-dats stay in the library.
  facts      year, genre, developer, publisher, players and chip come from libretro-database's metadat files, by the version's
             CRC-32 when only one version has it, else by its exact No-Intro name; a TOSEC version also keeps the year and publisher
             its own record gives. Genres use the NES catalog's genre mapping (catalog.GENRE_MAP). A title and its curated row take
             the year and publisher of the recommended version only (they differ by region); genre, developer and players, facts of
             the game itself, may come from another version of the title. Absent facts stay empty.
  rows       a curated row's alternates are the title's other No-Intro versions in preference order (group_size counts them with
             the row's own version); the library's title lists every version, TOSEC and libretro-dats ones included.
  covers     a version gets a cover only from an image of its own game file. A title, and its curated row, may show the cover of
             another version of the same title only when that version has the same region group and the same kind as the
             recommended one (art_source "composite-equivalent"); a version's own cover is "composite". Images are flattened onto
             black, scaled to 480 pixels wide with their proportions kept and nothing cut off, and written as JPEG at quality 82
             (the NES covers' settings, Pillow as pinned in tools/publish/requirements-build.txt); byte-identical covers are kept once.
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import argparse, csv, hashlib, io, json, os, re, sys, unicodedata, urllib.parse, zipfile
from collections import Counter, defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path: sys.path.insert(0, HERE)
from regions import region_group, split_regions   # noqa: E402

SYSTEM = "snes"
SYSTEM_DAT = "Nintendo - Super Nintendo Entertainment System.dat"
REPO = "https://github.com/libretro/libretro-database"
DAT_PATHS = {"No-Intro": "metadat/no-intro/", "TOSEC": "metadat/tosec/", "libretro": "metadat/libretro-dats/"}
REF_RANK = {"No-Intro": 2, "TOSEC": 1, "libretro": 0}
KINDS = ("retail", "unlicensed", "pirate", "aftermarket", "homebrew", "translation", "hack", "beta", "proto", "demo", "sample", "other")
CURATED_KINDS = ("retail", "unlicensed", "aftermarket", "homebrew")
KIND_RANK = {"retail": 9, "aftermarket": 8, "homebrew": 8, "unlicensed": 7, "demo": 5, "sample": 5, "beta": 4, "proto": 3, "pirate": 2,
             "other": 1, "translation": 0, "hack": 0}
MAIN_REGIONS = ("USA", "World", "Europe", "Japan")
REGION_RANK = {"usa": 6, "world": 5, "multiple": 4, "europe": 3, "japan": 2, "other": 1, "unknown": 0}
METADAT = {"genre": "genre", "developer": "developer", "publisher": "publisher", "releaseyear": "releaseyear", "maxusers": "users",
           "enhancement_hw": "enhancement_hw"}
ART_WIDTH, ART_QUALITY = 480, 82
INPUT_PRIMARY = "snes-controller"

TAG = re.compile(r"\s*\(([^()]*)\)")
BRACKET = re.compile(r"\s*\[([^\[\]]*)\]")
REV = re.compile(r"^(Rev|v)\s*[0-9A-Za-z.]+$")   # as the NES pipeline reads revisions (common.parse_nointro)
TOSEC_REGION_CODES = {"US", "JP", "EU", "DE", "FR", "ES", "IT", "KR", "AU", "GB", "NL", "SE", "BR", "CN", "TW", "HK", "AS", "CA", "FI", "NO",
                      "DK", "PT", "PL", "RU", "GR", "CH", "AT", "BE", "IE"}
TOSEC_LANG = re.compile(r"^(M\d+|[a-z]{2}(-[a-z]{2})*)$")
NOINTRO_LANG = re.compile(r"^[A-Z][a-z](-[A-Z][a-z]+)?(,[A-Z][a-z](-[A-Z][a-z]+)?)*$")
RERELEASE = ("Virtual Console", "Switch", "Switch Online", "Classic Mini", "Wii U", "Wii VC", "GameCube", "Evercade", "Steam", "GOG",
             "Itch.io", "Digital", "Piko Interactive", "Limited Run Games", "Retro-Bit", "Columbus Circle", "Super Fighter Team",
             "Second Dimension", "The Retro Room", "Strictly Limited Games", "Ratalaika Games", "QUByte Classics", "Capcom Town",
             "Renkaban", "Nintendo Power", "NP")


# ------------------------------------------------------------------ reading the references
def git_blob_sha(data: bytes) -> str:
    """the git blob hash of a file's bytes: how libretro-database's repository names that exact file"""
    return hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest()


ROM = re.compile(r'rom \( name "([^"]*)" size (\d+) crc ([0-9A-Fa-f]{8}) md5 ([0-9A-Fa-f]{32}) sha1 ([0-9A-Fa-f]{40})')
def parse_dat(data: bytes) -> tuple[dict, list[dict]]:
    """a clrmamepro DAT: its header fields and one record per game block with exactly one ROM line"""
    txt = data.decode("utf-8")
    head = dict(re.findall(r'^\t(\w+) "([^"]*)"', (re.search(r"^clrmamepro \((.*?)^\)", txt, re.S | re.M) or [None, ""])[1], re.M)) \
        if re.search(r"^clrmamepro \(", txt, re.M) else {}
    out = []
    for blk in re.findall(r"^game \((.*?)^\)", txt, re.S | re.M):
        roms = ROM.findall(blk)
        if len(roms) != 1: raise SystemExit(f"a DAT game block does not hold exactly one ROM: {blk[:120]!r}")
        fields = dict(re.findall(r'^\t(\w+) "([^"]*)"', blk, re.M))
        n, size, crc, md5, sha1 = roms[0]
        out.append({"game": fields.get("name", ""), "fields": fields, "rom": n, "size": int(size), "crc32": crc.upper(), "md5": md5.lower(),
                    "sha1": sha1.lower()})
    return head, out


def parse_metadat(data: bytes, key: str) -> list[tuple[str, str, str]]:
    """a libretro metadat file: (name, value, CRC-32) for each game block that has the value"""
    out = []
    for blk in re.findall(r"^game \((.*?)^\)", data.decode("utf-8"), re.S | re.M):
        n = re.search(r'(?:comment|name) "([^"]*)"', blk)
        v = re.search(r"\b" + key + r' (?:"([^"]*)"|(\d+))', blk)
        c = re.search(r"crc ([0-9A-Fa-f]{8})", blk)
        if n and v: out.append((n.group(1), (v.group(1) or v.group(2) or "").strip(), c.group(1).upper() if c else ""))
    return out


def stem(rom_name: str) -> str:
    return re.sub(r"\.(sfc|smc|bin|bs|swc|fig)$", "", rom_name, flags=re.I)


def flag_is(flags: list[str], *names: str) -> bool:
    """a flag equal to one of the names, or starting with it followed by a space or a comma ("Proto 2", "Competition Cart, 10k points")"""
    for f in flags:
        fl = f.lower()
        for n in names:
            n = n.lower()
            if fl == n or fl.startswith(n + " ") or fl.startswith(n + ","): return True
    return False


def nointro_kind(flags: list[str], brackets: list[str]) -> str:
    """a No-Intro-style name's kind (No-Intro and libretro-dats). libretro-dats names its fan translations [T-En by …] and its other
    fan editions and hacks in other brackets."""
    if any(b.startswith("T-") or b.startswith("T+") for b in brackets): return "translation"
    if any(b for b in brackets if b not in ("n", "i", "!")): return "hack"
    if flag_is(flags, "Hack"): return "hack"
    if flag_is(flags, "Proto", "Possible Proto"): return "proto"
    if flag_is(flags, "Beta"): return "beta"
    if flag_is(flags, "Demo", "Auto Demo", "Tech Demo", "Kiosk"): return "demo"
    if flag_is(flags, "Sample"): return "sample"
    if flag_is(flags, "Pirate"): return "pirate"
    if flag_is(flags, "Arcade", "Competition Cart", "Test Program", "Enhancement Chip"): return "other"
    if flag_is(flags, "Aftermarket"): return "aftermarket"
    if flag_is(flags, "Homebrew"): return "homebrew"
    if flag_is(flags, "Unl", "Unlicensed"): return "unlicensed"
    return "retail"


def tosec_kind(parens: list[str], brackets: list[str]) -> str:
    """a TOSEC name's kind: [b] bad, [o] over- and [u] underdumps are "other"; [tr] translation; [h] hack, [t] trainer, [f] fixed,
    [m] modified and [cr] cracked are hacks; [p] pirate; (proto), (beta), (demo) and (PD) (public domain: homebrew) as named"""
    bl = [b.lower() for b in brackets]
    if any(re.match(r"^(b|o|u)\d*( |$)", b) for b in bl): return "other"
    if any(re.match(r"^tr( |$)", b) for b in bl): return "translation"
    if any(re.match(r"^(h|t|f|m|cr)\d*( |\+|$)", b) for b in bl) or any(b.startswith("pad ") for b in bl): return "hack"
    pl = [p.lower() for p in parens] + bl
    if any(p == "proto" or p.startswith("proto ") for p in pl): return "proto"
    if any(p == "beta" or p.startswith("beta ") for p in pl): return "beta"
    if any(p == "demo" or p.startswith("demo") for p in pl): return "demo"
    if any(re.match(r"^p\d*( |$)", b) for b in bl): return "pirate"
    if any(p == "pd" for p in pl): return "homebrew"
    return "retail"


def from_nointro_style(rec: dict, reference: str) -> dict:
    """a No-Intro or libretro-dats record as a version (before metadata)"""
    s = stem(rec["rom"]); tags = [t.strip() for t in TAG.findall(s)]; brackets = [b.strip() for b in BRACKET.findall(s)]
    title = BRACKET.sub("", TAG.sub("", s)).strip()
    regions = split_regions(rec["fields"].get("region", "").replace(" / ", ","))
    region_tag = next((t for t in tags if t and set(split_regions(t)) <= set(regions) and set(split_regions(t))), None) if regions else None
    if not regions and tags:   # no region field: the first tag, as the name gives it
        region_tag = tags[0]; regions = split_regions(tags[0])
    rev = next((t for t in tags if REV.match(t)), "")
    named = [t for t in tags if t != region_tag and t != rev and not NOINTRO_LANG.match(t)]   # language lists are not flags
    flags = named + [f"[{b}]" for b in brackets]
    kind = nointro_kind(named, brackets)
    unl = flag_is(flags, "Unl", "Unlicensed") or kind == "pirate"
    return {"reference": reference, "sha1": rec["sha1"], "crc32": rec["crc32"], "md5": rec["md5"], "size": rec["size"], "name": s,
            "dat_game": rec["game"], "title": title, "regions": regions, "rev": rev, "flags": flags, "kind": kind,
            "licensed": "unlicensed" if unl else "licensed", "licensed_known": reference == "No-Intro",
            "dat_year": rec["fields"].get("releaseyear", ""), "dat_publisher": rec["fields"].get("publisher", "")}


def from_tosec(rec: dict) -> dict:
    """a TOSEC record as a version: "Title[ Rev N| vN.N] (year)(publisher)(region)(more)…[flags]" """
    s = stem(rec["rom"]); i = s.find(" ("); j = s.find("[")
    cut = min(x for x in (i, j, len(s)) if x >= 0)
    title, rest = s[:cut].strip(), s[cut:]
    rev = ""
    m = re.search(r"\s+(Rev\s+[0-9A-Z]+|v\d[\w.]*)$", title)
    if m: rev, title = m.group(1), title[:m.start()].strip()
    parens = [t.strip() for t in TAG.findall(rest)]; brackets = [b.strip() for b in BRACKET.findall(rest)]
    year = parens[0][:4] if parens and re.match(r"^\d{4}", parens[0]) else ""
    extra = parens[2:] if len(parens) >= 2 else []
    if extra and all(p in TOSEC_REGION_CODES for p in extra[0].split("-")): extra = extra[1:]
    regions = split_regions((rec["fields"].get("region") or "").replace(" / ", ","))
    flags = [p for p in extra if not TOSEC_LANG.match(p)] + [f"[{b}]" for b in brackets]
    kind = tosec_kind(extra, brackets)
    unl = kind in ("pirate", "homebrew")
    return {"reference": "TOSEC", "sha1": rec["sha1"], "crc32": rec["crc32"], "md5": rec["md5"], "size": rec["size"], "name": s,
            "dat_game": rec["game"], "title": title, "regions": regions, "rev": rev, "flags": flags, "kind": kind,
            "licensed": "unlicensed" if unl else "licensed", "licensed_known": unl,
            "dat_year": rec["fields"].get("releaseyear", "") or year, "dat_publisher": rec["fields"].get("publisher", "")}


def excluded(rec: dict, reference: str) -> str:
    """why a reference record is not a version ('' = it is one)"""
    ext = rec["rom"].rsplit(".", 1)[-1].lower()
    if "(Enhancement Chip)" in rec["rom"]: return "enhancement chip program dump"
    if reference in ("No-Intro", "libretro") and ext != "sfc": return f"not a cartridge game image (.{ext})"
    return ""


# ------------------------------------------------------------------ titles, recommendations, the curated set
def title_key(t: str) -> str:
    """a title compared without case, accents, punctuation or spacing ("Act Raiser" and "ActRaiser" are one title)"""
    t = unicodedata.normalize("NFKD", t).encode("ascii", "ignore").decode("ascii").lower().replace("&", "and")
    return re.sub(r"[^a-z0-9]+", "", t)


def rev_key(rev: str) -> float:
    from catalog import rev_key as nes_rev_key   # the NES pipeline's revision order
    return nes_rev_key(rev)


def is_rerelease(v: dict) -> bool:
    return any(f.startswith(p) or "Collection" in f or "Anniversary" in f for f in v["flags"] for p in RERELEASE)


def is_alternate(v: dict) -> bool:
    return any(re.match(r"^\[a\d*\]$", f) for f in v["flags"]) or "Alt" in v["flags"]


def preference(v: dict) -> tuple:
    """the order a title's versions are recommended in (the first is recommended)"""
    return (-REF_RANK[v["reference"]], -KIND_RANK[v["kind"]], is_rerelease(v), is_alternate(v), -REGION_RANK[v["region_group"]],
            not any(r in MAIN_REGIONS for r in v["regions"]),   # a USA release before a Canada-only one, Europe before one country
            -rev_key(v["rev"]), len(v["flags"]), v["name"], v["id"])


def region_label(regions: list[str]) -> str:
    return "/".join(regions) if regions else "unknown-region"


def recommended_reason(rec: dict, group: list[dict]) -> str:
    if len(group) == 1: return "only version"
    lab = region_label(rec["regions"])
    if rec["rev"] and any(v is not rec and v["regions"] == rec["regions"] and rev_key(v["rev"]) < rev_key(rec["rev"]) for v in group):
        return f"latest verified {lab} revision"
    return f"verified {lab} version preferred over alternates"


IDENTITY_TEXT = {"No-Intro": "No-Intro verified (payload SHA-1 in No-Intro DB)",
                 "TOSEC": "TOSEC verified (payload SHA-1 in TOSEC DB)",
                 "libretro": "libretro-database verified (payload SHA-1 in libretro-dats DB)"}


# ------------------------------------------------------------------ covers
def flatten_cover(png: bytes) -> tuple[bytes, tuple[int, int], tuple[int, int]]:
    """an image as the cover JPEG: flattened onto black, ART_WIDTH wide (never enlarged), proportions kept, nothing cut off"""
    from PIL import Image
    im = Image.open(io.BytesIO(png)); im.load(); size0 = im.size
    if im.mode in ("RGBA", "LA", "P", "PA"):
        im = im.convert("RGBA"); bg = Image.new("RGB", im.size, (0, 0, 0)); bg.paste(im, mask=im.getchannel("A")); im = bg
    else: im = im.convert("RGB")
    w, h = im.size
    if w > ART_WIDTH: im = im.resize((ART_WIDTH, max(1, int(h * ART_WIDTH / w))), Image.LANCZOS)
    buf = io.BytesIO(); im.save(buf, "JPEG", quality=ART_QUALITY, optimize=True)
    return buf.getvalue(), size0, im.size


def hash_member(z: zipfile.ZipFile, name: str) -> dict:
    """a game file inside the archive, read as a stream: its length, SHA-1, and the SHA-1 after a 512-byte copier prefix when its
    length is 512 bytes past a multiple of 1,024 (the bytes themselves are not kept)"""
    info = z.getinfo(name); whole = hashlib.sha1(); after = hashlib.sha1(); n = 0
    with z.open(info) as f:
        while True:
            b = f.read(1 << 20)
            if not b: break
            whole.update(b)
            if n + len(b) > 512: after.update(b[max(0, 512 - n):])
            n += len(b)
    return {"size": n, "sha1": whole.hexdigest(), "copier_sha1": after.hexdigest() if n % 1024 == 512 and n > 512 else ""}


def art_pass(zip_path: str, by_sha1: dict) -> tuple[dict, dict, list]:
    """{version id: (jpeg bytes, original size, output size)}, {member: match facts}, [image decisions]"""
    with zipfile.ZipFile(zip_path) as z: return art_from(z, by_sha1)


def art_from(z: zipfile.ZipFile, by_sha1: dict) -> tuple[dict, dict, list]:
    rows = list(csv.DictReader(io.TextIOWrapper(z.open("ARTWORK-MANIFEST.csv"), encoding="utf-8-sig")))
    members = set(z.namelist()); roms = {}
    for r in rows:
        for m in [x.strip() for x in r["associated_roms"].split(" | ") if x.strip()]:
            if m in roms: continue
            if m not in members: roms[m] = {"version": "", "match": "", "missing": True}; continue
            h = hash_member(z, m); v = by_sha1.get(h["sha1"]); match = "file" if v else ""
            if not v and h["copier_sha1"]: v = by_sha1.get(h["copier_sha1"]); match = "copier-prefixed payload" if v else ""
            roms[m] = {"version": v["id"] if v else "", "match": match, "reference": v["reference"] if v else ""}
    cands = defaultdict(list); decisions = []
    for r in rows:
        kind = r["association_types"].split(":")[0].strip()
        listed = [m.strip() for m in r["associated_roms"].split(" | ") if m.strip()]
        vs = sorted({roms[m]["version"] for m in listed if roms[m]["version"]})
        d = {"image": r["output"], "kind": kind, "size": [int(r["width"]), int(r["height"])], "versions": vs, "roms": r["associated_roms"]}
        if not vs: d["decision"] = "unused: its game file matches no reference version"
        for vid in vs: cands[vid].append((0 if kind == "image" else 1, -int(r["width"]) * int(r["height"]), r["sha256"], r["output"], d))
        decisions.append(d)
    covers = {}
    for vid, cs in sorted(cands.items()):
        cs.sort(key=lambda c: c[:3]); best = cs[0]
        jpg, s0, s1 = flatten_cover(z.read(best[3]))
        covers[vid] = (jpg, s0, s1)
        best[4].setdefault("used_by", []).append(vid)
        for c in cs[1:]: c[4].setdefault("not_used_for", []).append({"version": vid, "why": "the version's composite image is used" if c[0] else "another image of the same version is chosen (larger, or first by checksum)"})
    for d in decisions:
        if "decision" in d: continue
        d["decision"] = "used" if d.get("used_by") else "unused: " + "; ".join(sorted({x["why"] for x in d.get("not_used_for", [])}))
    return covers, roms, decisions


# ------------------------------------------------------------------ the build
def build(a) -> tuple[dict[str, bytes], dict]:
    files = {}
    def read(p):
        with open(p, "rb") as f: return f.read()
    sources = []; recs = []; excl = Counter(); dat_versions = {}
    for ref, path in (("No-Intro", a.no_intro), ("TOSEC", a.tosec), ("libretro", a.libretro_dats)):
        data = read(path); head, rows = parse_dat(data); dat_versions[ref] = head.get("version", "")
        used = 0
        for r in rows:
            why = excluded(r, ref)
            if why: excl[f"{ref}: {why}"] += 1; continue
            recs.append(from_tosec(r) if ref == "TOSEC" else from_nointro_style(r, ref)); used += 1
        src = {"id": {"No-Intro": "no-intro", "TOSEC": "tosec", "libretro": "libretro-dats"}[ref], "reference": ref,
               "name": head.get("name", ""), "version": head.get("version", ""), "records": len(rows), "versions_read": used,
               "repo": REPO, "path": DAT_PATHS[ref] + SYSTEM_DAT, "git_blob": git_blob_sha(data)}
        if a.libretro_commit:
            src["commit"] = a.libretro_commit
            src["url"] = f"https://raw.githubusercontent.com/libretro/libretro-database/{a.libretro_commit}/" + urllib.parse.quote(src["path"])
        sources.append(src)
    # one version per SHA-1, described by the first reference that lists it
    by_sha1 = {}; merged = Counter()
    for v in sorted(recs, key=lambda v: -REF_RANK[v["reference"]]):
        if v["sha1"] in by_sha1: merged[f"{v['reference']} record also in {by_sha1[v['sha1']]['reference']}"] += 1; continue
        by_sha1[v["sha1"]] = v
    versions = list(by_sha1.values())
    for v in versions:
        v["id"] = v["sha1"][:16]; v["region_group"] = region_group(v["regions"])
    ids = Counter(v["id"] for v in versions)
    if any(n > 1 for n in ids.values()): raise SystemExit("two SNES versions share the first 16 hex digits of their SHA-1")
    # ---- facts from libretro-database's metadat files ----
    meta = {}
    if a.metadat:
        for kind, key in METADAT.items():
            p = os.path.join(a.metadat, kind, SYSTEM_DAT)
            if not os.path.isfile(p): continue
            data = read(p); rows = parse_metadat(data, key)
            by_crc = defaultdict(set); by_name = {}
            for n, val, c in rows:
                if c: by_crc[c].add(val)
                by_name.setdefault(n, val)
            meta[kind] = (by_crc, by_name)
            src = {"id": f"metadat/{kind}", "reference": "libretro-database metadat", "records": len(rows), "repo": REPO,
                   "path": f"metadat/{kind}/{SYSTEM_DAT}", "git_blob": git_blob_sha(data)}
            if a.libretro_commit:
                src["commit"] = a.libretro_commit
                src["url"] = f"https://raw.githubusercontent.com/libretro/libretro-database/{a.libretro_commit}/" + urllib.parse.quote(src["path"])
            sources.append(src)
    crc_count = Counter(v["crc32"] for v in versions)
    from catalog import GENRE_MAP   # the NES catalog's genre mapping
    def fact(v, kind):
        if kind not in meta: return ""
        by_crc, by_name = meta[kind]
        if crc_count[v["crc32"]] == 1 and len(by_crc.get(v["crc32"], ())) == 1: return next(iter(by_crc[v["crc32"]]))
        if v["reference"] == "No-Intro":
            for n in (v["dat_game"], v["name"]):
                if n in by_name: return by_name[n]
        return ""
    def genre(raw):
        if not raw: return ""
        if raw in GENRE_MAP: return GENRE_MAP[raw]
        return ", ".join(sorted({GENRE_MAP.get(x.strip(), x.strip()) for x in raw.split("/") if x.strip()}))
    for v in versions:
        g = genre(fact(v, "genre")); y = fact(v, "releaseyear")
        v["genre"] = g; v["genre_source"] = "libretro-database (metadat/genre)" if g else ""
        if y: v["year"], v["year_source"] = y[:4], "libretro-database (metadat/releaseyear)"
        elif re.match(r"^\d{4}$", v["dat_year"] or ""): v["year"], v["year_source"] = v["dat_year"], v["reference"]
        else: v["year"], v["year_source"] = "", ""
        v["developer"] = fact(v, "developer"); v["publisher"] = fact(v, "publisher") or v["dat_publisher"]
        u = fact(v, "maxusers"); v["players"] = u if re.match(r"^\d+$", u or "") else ""
        chip = fact(v, "enhancement_hw")
        if chip: v["chip"] = chip
    # ---- titles ----
    ni_groups = defaultdict(set)
    for v in versions:
        if v["reference"] == "No-Intro": ni_groups[title_key(v["title"])].add(v["licensed"])
    groups = defaultdict(list)
    for v in versions:
        k = title_key(v["title"])
        if not v["licensed_known"] and k in ni_groups:
            lic = ni_groups[k]
            v["licensed"] = "licensed" if "licensed" in lic else next(iter(lic))
        groups[f"{k}|{v['licensed']}"].append(v)
    titles = []; catalog = []
    for gid, vs in groups.items():
        vs.sort(key=preference); rec = vs[0]
        tid = "ts_" + hashlib.sha1(("snes|" + gid).encode("utf-8")).hexdigest()[:12]
        curated = rec["reference"] == "No-Intro" and rec["kind"] in CURATED_KINDS
        for v in vs: v["title_id"] = tid; v["recommended"] = v is rec; v["curated"] = curated and v is rec
        first = lambda k: rec.get(k) or next((v.get(k) for v in vs if v.get(k)), "")   # facts of the game itself, from any of its versions
        titles.append({"id": tid, "group": gid, "title": rec["title"], "names": sorted({v["title"] for v in vs}), "system": SYSTEM,
                       "publisher": rec["publisher"], "developer": first("developer"), "licensed": rec["licensed"],
                       "kinds": sorted({v["kind"] for v in vs}), "regions": sorted({r for v in vs for r in v["regions"]}),
                       "region_groups": sorted({v["region_group"] for v in vs}), "versions": [v["id"] for v in vs], "recommended": rec["id"],
                       "identity": "verified", "year": rec["year"], "genre": first("genre"), "players": first("players"), "curated": curated,
                       "_vs": vs, "_rec": rec})
    # ---- covers ----
    art_files = {}; art_index = {}; decisions = []; rom_matches = {}; by_id = {v["id"]: v for v in versions}
    if a.art_zip:
        covers, rom_matches, decisions = art_pass(a.art_zip, by_sha1)
        by_digest = {}
        for vid in sorted(covers):
            jpg, s0, s1 = covers[vid]; dg = hashlib.sha256(jpg).hexdigest()
            if dg in by_digest:
                keep = by_digest[dg]; art_index[keep]["versions"].append(vid)
            else:
                by_digest[dg] = vid; art_files[f"art/{vid}.jpg"] = jpg
                art_index[vid] = {"file": f"art/{vid}.jpg", "versions": [vid], "width": s1[0], "height": s1[1], "from_size": list(s0),
                                  "bytes": len(jpg), "sha256": dg, "kind": "composite"}
            by_id[vid]["art"] = f"art/{by_digest[dg]}.jpg"; by_id[vid]["art_size"] = list(s1)
        sources.append({"id": "art", "reference": "composite game images",
                        "description": "composite pictures of each game (game screens, cartridge, box and title logo; the publishers' "
                                       "works), from a supplied SNES collection's frontend images, matched to versions by the content of "
                                       "the game file each image belongs to", "images_used": len(art_files)})
    for v in versions: v.setdefault("art", "")
    for t in titles:
        rec, vs = t["_rec"], t["_vs"]
        donor = rec if rec["art"] else next((v for v in vs if v["art"] and v["region_group"] == rec["region_group"] and v["kind"] == rec["kind"]), None)
        t["art"] = donor["art"] if donor else ""
        t["_art_source"] = "" if not donor else ("composite" if donor is rec else "composite-equivalent")
        t["_art_size"] = donor.get("art_size") if donor else None
    # ---- the curated rows ----
    for t in titles:
        if not t["curated"]: continue
        rec, vs = t["_rec"], t["_vs"]
        alts = [v for v in vs if v is not rec and v["reference"] == "No-Intro"]
        row = {"game_id": rec["id"], "system": SYSTEM, "display_title": rec["title"], "nointro_name": rec["name"],
               "regions": ",".join(rec["regions"]), "region_group": rec["region_group"], "rev": rec["rev"], "publisher": t["publisher"],
               "developer": t["developer"], "year": rec["year"], "year_source": rec["year_source"],
               "genre": t["genre"], "genre_source": "libretro-database (metadat/genre)" if t["genre"] else "", "players": t["players"],
               "licensed": rec["licensed"], "kind": rec["kind"], "identity_verification": IDENTITY_TEXT[rec["reference"]], "reference": rec["reference"],
               "payload_sha1": rec["sha1"], "payload_crc32": rec["crc32"], "payload_size": rec["size"], "recommended_reason": recommended_reason(rec, [rec] + alts),
               "group_id": t["group"], "group_size": 1 + len(alts), "alternates": " | ".join(v["name"] for v in alts),
               "art": t["art"], "art_source": t["_art_source"], "input_primary": INPUT_PRIMARY}
        if t["_art_size"]: row["art_size"] = t["_art_size"]
        if rec.get("chip"): row["chip"] = rec["chip"]
        catalog.append(row)
    catalog.sort(key=lambda r: (title_key(r["display_title"]), r["display_title"], r["game_id"]))
    # ---- library records ----
    vkeep = ("id", "sha1", "crc32", "md5", "size", "name", "title_id", "title", "regions", "region_group", "rev", "flags", "kind", "licensed",
             "reference", "year", "genre", "publisher", "developer", "players", "art", "curated", "recommended")
    out_versions = []
    for v in sorted(versions, key=lambda v: (v["name"].lower(), v["id"])):
        o = {k: v[k] for k in vkeep}; o["identity"] = "verified"; o["system"] = SYSTEM
        if v.get("chip"): o["chip"] = v["chip"]
        out_versions.append(o)
    out_titles = [{k: x for k, x in t.items() if not k.startswith("_")} for t in sorted(titles, key=lambda t: (t["title"].lower(), t["id"]))]
    curated_n = sum(1 for t in titles if t["curated"])
    counts = {"valid_payloads": len(versions), "unique_contents": len(versions), "versions": len(versions), "titles": len(titles),
              "curated_titles": curated_n, "extended_titles": len(titles) - curated_n,
              "versions_by_reference": dict(sorted(Counter(v["reference"] for v in versions).items())),
              "versions_by_kind": dict(sorted(Counter(v["kind"] for v in versions).items())),
              "versions_by_region_group": dict(sorted(Counter(v["region_group"] for v in versions).items())),
              "curated_by_region_group": dict(sorted(Counter(r["region_group"] for r in catalog).items())),
              "curated_by_kind": dict(sorted(Counter(r["kind"] for r in catalog).items())),
              "versions_with_art": sum(1 for v in versions if v["art"]), "curated_with_art": sum(1 for r in catalog if r["art"]),
              "titles_with_art": sum(1 for t in titles if t["art"]), "art_files": len(art_files), "art_bytes": sum(len(b) for b in art_files.values()),
              "records_left_out": dict(sorted(excl.items())), "records_merged": dict(sorted(merged.items()))}
    m = re.match(r"^(\d{4})\.(\d{1,2})\.(\d{1,2})$", dat_versions["No-Intro"])
    generated = a.generated or (f"{m[1]}-{int(m[2]):02d}-{int(m[3]):02d}T00:00:00" if m else dat_versions["No-Intro"])
    sources.sort(key=lambda s: s["id"])
    dump = lambda o: (json.dumps(o, ensure_ascii=False, sort_keys=True, separators=(",", ":")) + "\n").encode("utf-8")
    files["snes/library.json"] = dump({"generated": generated, "source": sources, "counts": counts, "titles": out_titles, "versions": out_versions})
    files["snes/catalog.json"] = dump({"generated": generated, "source": sources, "games": catalog})
    files["snes/art-index.json"] = dump({"schema": "ccs-snes-art/1", "generated": generated,
                                         "note": "SNES covers: each file's own version and any version whose cover is byte-identical to it",
                                         "images": art_index})
    files.update(art_files)
    report = {"decisions": decisions, "roms": rom_matches, "counts": counts}
    return files, report


def read_json(path: str):
    with open(path, encoding="utf-8") as f: return json.load(f)


def same_bytes(path: str, data: bytes) -> bool:
    if not os.path.isfile(path): return False
    with open(path, "rb") as f: return f.read() == data


def check_collisions(out: str, files: dict, previous: set):
    """SNES ids must not be NES ids, and an SNES cover must not replace a file that is not an earlier SNES cover"""
    nes = set()
    try: nes |= {g["game_id"] for g in read_json(os.path.join(out, "catalog.json"))["games"]}
    except (OSError, ValueError, KeyError): pass
    try:
        lib = read_json(os.path.join(out, "library.json")); nes |= {v["id"] for v in lib["versions"]}
    except (OSError, ValueError, KeyError): pass
    lib = json.loads(files["snes/library.json"]); snes = {v["id"] for v in lib["versions"]}
    clash = sorted(snes & nes)
    if clash: raise SystemExit(f"SNES version ids equal NES ids: {clash[:5]}")
    for rel in files:
        if rel.startswith("art/") and os.path.exists(os.path.join(out, *rel.split("/"))) and rel not in previous:
            raise SystemExit(f"{rel} is already in {out} and is not an SNES cover written earlier")


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--no-intro", required=True); ap.add_argument("--tosec", required=True); ap.add_argument("--libretro-dats", required=True)
    ap.add_argument("--metadat"); ap.add_argument("--libretro-commit"); ap.add_argument("--art-zip"); ap.add_argument("--art-report")
    ap.add_argument("--out", required=True); ap.add_argument("--generated"); ap.add_argument("--check", action="store_true")
    a = ap.parse_args(argv)
    out = os.path.abspath(a.out)
    if a.art_report and os.path.abspath(a.art_report).startswith(out + os.sep): raise SystemExit("--art-report must be outside --out")
    files, report = build(a)
    prev_index = os.path.join(out, "snes", "art-index.json")
    previous = set()
    if os.path.exists(prev_index):
        previous = {i["file"] for i in read_json(prev_index).get("images", {}).values()}
    check_collisions(out, files, previous)
    if a.check:
        diff = []
        for rel, b in sorted(files.items()):
            p = os.path.join(out, *rel.split("/"))
            if not same_bytes(p, b): diff.append(rel)
        stale = sorted(previous - set(files))
        print(f"check: {len(files)} files built; {len(diff)} differ from {out}; {len(stale)} earlier covers no longer made")
        for d in diff[:20] + stale[:20]: print("  ", d)
        return 1 if diff or stale else 0
    for rel, b in sorted(files.items()):
        p = os.path.join(out, *rel.split("/")); os.makedirs(os.path.dirname(p), exist_ok=True)
        with open(p, "wb") as f: f.write(b)
    for rel in sorted(previous - set(files)):   # earlier SNES covers this build no longer makes (only files the earlier index lists)
        p = os.path.join(out, *rel.split("/"))
        if os.path.isfile(p): os.remove(p)
    if a.art_report:
        os.makedirs(os.path.dirname(os.path.abspath(a.art_report)), exist_ok=True)
        with open(a.art_report, "w", encoding="utf-8") as f: json.dump(report, f, indent=1, ensure_ascii=False, sort_keys=True)
    c = report["counts"]
    print(f"SNES: {c['versions']} versions, {c['titles']} titles, {c['curated_titles']} curated; covers: {c['art_files']} files, "
          f"{c['art_bytes']:,} bytes; versions with a cover {c['versions_with_art']}, curated rows with a cover {c['curated_with_art']}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
