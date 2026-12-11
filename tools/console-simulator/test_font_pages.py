"""Tests of the shared fallback glyph pages: the page builder (tools/companion/native_home/pages.py) and the native runtime that
reads them (core/font.c font_pages_*), through a small driver (tests/font_pages_check.c, built here with gcc in WSL) and, with
--build, the start chooser's own page set (ccs-sim-core --choose --script). Tests only: no console, no window.
Copyright (C) 2026 Rance9, GPL-3.0-or-later.

  python test_font_pages.py [--build DIR] [--work DIR]

DIR: a build of the core in scripts/wsl_build.sh's layout (linux-x86_64/ccs-sim-core is used for the chooser checks; without it they
are skipped). WORK: where the pages, atlases and the driver are made (default: a new temporary folder)."""
from __future__ import annotations
import argparse, hashlib, json, os, shutil, struct, subprocess, sys, tempfile, time

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(REPO, "tools", "companion"))
from native_home import derive as DV, pages as PG   # noqa: E402

passed = failed = 0; failures = []; skipped = []
def check(ok: bool, what: str):
    global passed, failed
    if ok: passed += 1
    else: failed += 1; failures.append(what)
    print(("ok   " if ok else "FAIL ") + what, flush=True)

def wpath(p: str) -> str:
    p = os.path.abspath(p); return "/mnt/" + p[0].lower() + p[2:].replace("\\", "/") if os.name == "nt" else p
def wsl(script: str, work: str, stdin: str | None = None, timeout: int = 900) -> subprocess.CompletedProcess:
    """a bash script in WSL (written to a file); stdin text is given to it as UTF-8"""
    f = os.path.join(work, f"run-{time.time_ns()}.sh"); open(f, "w", newline="\n").write(script)
    cmd = ["wsl.exe", "-d", "Ubuntu", "--", "bash", wpath(f)] if os.name == "nt" else ["bash", f]
    return subprocess.run(cmd, input=(stdin or "").encode("utf-8"), capture_output=True, timeout=timeout)

TROOT = os.path.join(REPO, "tools", "publish", "assets", "home")
ASCII = [chr(c) for c in range(0x20, 0x7F)]
JA = "ゼルダの伝説 スーパーマリオブラザーズ 日本語 光神話"
KANJI_OUTSIDE = "鬱"   # a kanji the test sets do not hold
def box_adv(px: int) -> int:
    """font.c box_glyph's advance in 1/64 px"""
    px = min(max(px, 4), 256); w = (px * 5 + 5) // 10; side = max(1, (px * 8 + 50) // 100); return (w + 2 * side) * 64
def files_hash(d: str) -> str:
    h = hashlib.sha256()
    for n in sorted(os.listdir(d)): h.update(n.encode() + b"\0" + open(os.path.join(d, n), "rb").read() + b"\0")
    return h.hexdigest()

class Driver:
    """the C driver, one process per session (commands -> JSON lines)"""
    def __init__(self, exe: str, work: str): self.exe, self.work = exe, work
    def run(self, cmds: list[str]) -> list[dict]:
        r = wsl(f"exec {wpath(self.exe)}\n", self.work, "\n".join(cmds + ["quit"]) + "\n")
        out = r.stdout.decode("utf-8", "replace")
        ev = [json.loads(l) for l in out.splitlines() if l.startswith("{")]
        if r.returncode: ev.append({"ev": "exit", "rc": r.returncode, "stderr": r.stderr.decode("utf-8", "replace")[-400:]})
        return ev
def by(ev: list[dict], kind: str) -> list[dict]: return [e for e in ev if e.get("ev") == kind]

def main() -> int:
    ap = argparse.ArgumentParser(); ap.add_argument("--build"); ap.add_argument("--work"); a = ap.parse_args()
    work = os.path.abspath(a.work or tempfile.mkdtemp(prefix="ccs-pages-")); os.makedirs(work, exist_ok=True)
    W = lambda *p: os.path.join(work, *p)
    for d in ("set", "set-again", "split", "kana", "kanji", "corrupt", "atlas", "chooser"): shutil.rmtree(W(d), ignore_errors=True)
    os.makedirs(W("atlas"))

    # ---------------------------------------------------------------- 1. the builder
    names = PG.measurement_set("names"); kanji = sorted(set(PG.jis_kanji(60)) | set(PG.page_chars("")))
    rep = PG.build_pages(names, W("set"), hd=True)
    idx = PG.read_index(W("set", "pages.idx"))
    check(all(p["bytes"] <= PG.PAGE_LIMIT and os.path.getsize(W("set", p["file"])) == p["bytes"] for t in idx["tiers"] for p in t["pages"]),
          f"every page is at most 4,194,304 bytes (the page limit) and the size the index lists ({rep['pages']} pages, largest {rep['largest_page']:,} bytes)")
    check([(t["px"], t["base_px"], t["scale"]) for t in idx["tiers"]] == [(12, 12, 1), (16, 16, 1), (22, 22, 1), (32, 32, 1), (24, 12, 2), (32, 16, 2), (44, 22, 2), (64, 32, 2)],
          "the tiers: 12, 16, 22 and 32 px, and with --hd each at twice the size (24, 32, 44, 64 px) for the PC preview")
    ok = idx["cps"] == sorted(set(idx["cps"])) and idx["cps"] == [ord(c) for c in names if PG.glyph(c, 12)]
    for t in idx["tiers"]:
        nxt = 0
        for p in t["pages"]:
            pg = PG.read_page(W("set", p["file"])); ok &= p["first"] == nxt and pg["order"] == idx["cps"][nxt:nxt + p["count"]] and pg["px"] == t["px"]; nxt += p["count"]
        ok &= nxt == len(idx["cps"])
    check(ok, f"the index lists every character once, ascending, and each page holds exactly its run of them ({len(idx['cps'])} characters)")
    check(set(PG.page_chars("")) <= {chr(c) for c in idx["cps"]} and all(ord(c) >= PG.FIRST_PAGE_CP or c in PG.autonym_chars() for c in map(chr, idx["cps"])),
          "every page set holds the eight language names; otherwise only characters the role atlases do not carry")
    j = json.load(open(W("set", "pages.json"), encoding="utf-8"))
    check(j["index"]["sha256"] == hashlib.sha256(open(W("set", "pages.idx"), "rb").read()).hexdigest() and j["total_bytes"] == sum(os.path.getsize(W("set", f)) for f in os.listdir(W("set")) if f != "pages.json")
          and set(j["licenses"]) == {"OFL-NotoSans.txt", "COPYRIGHT-NotoSans.txt", "OFL-NotoSansCJK.txt", "COPYRIGHT-NotoSansCJK.txt"} and all(os.path.isfile(W("set", n)) for n in j["licenses"]),
          "pages.json agrees with the files; the license and copyright files of the faces travel with the pages")
    PG.build_pages(names, W("set-again"), hd=True)
    check(files_hash(W("set")) == files_hash(W("set-again")), "deterministic: the same characters give the same bytes")
    rs = PG.build_pages(names, W("split"), hd=False, page_limit=16 << 10); isp = PG.read_index(W("split", "pages.idx"))
    same = True
    for t, t1 in zip(isp["tiers"], idx["tiers"]):   # the 1x tiers: each split page's glyphs are the unsplit page's glyphs for its characters
        whole = PG.read_page(W("set", t1["pages"][0]["file"]))["glyphs"]
        for p in t["pages"]: part = PG.read_page(W("split", p["file"]))["glyphs"]; same &= part == {k: whole[k] for k in part}
    check(all(p["bytes"] <= 16 << 10 for t in isp["tiers"] for p in t["pages"]) and all(len(t["pages"]) > 1 for t in isp["tiers"]) and same,
          f"a tier larger than the page limit is split at character boundaries, the glyphs unchanged ({rs['pages']} pages of at most 16,384 bytes)")
    try: PG.build_pages(names, W("x"), page_limit=PG.PAGE_LIMIT + 1); big = False
    except ValueError: big = True
    check(big, "the builder refuses a page limit above 4,194,304 bytes")
    shutil.rmtree(W("x"), ignore_errors=True)
    # a page glyph is the glyph bake_font makes for the same character at the tier's size
    jchars = [c for c in JA if c.strip()]
    DV.bake_font("ref16", "sans", 400, 16, ASCII + jchars, TROOT, W("atlas", "ref16.ccsf"))
    ref = PG.read_page(W("atlas", "ref16.ccsf"))["glyphs"]; t16 = {}
    for p in idx["tiers"][1]["pages"]: t16.update(PG.read_page(W("set", p["file"]))["glyphs"])
    check(all(ref[ord(c)] == t16[ord(c)] for c in jchars), "a page's glyph is exactly the glyph the role baker makes from the same face at that size")
    check(len(PG.jis_kanji(3000)) == 3000 and len(set(PG.jis_kanji(3000))) == 3000 and PG.jis_kanji(2)[0] == "亜" and len(PG.kana_punct()) > 300,
          "the measurement sets: 3,000 JIS X 0208 kanji (level 1 first) and the kana and punctuation, all in the bundled face")

    # ---------------------------------------------------------------- 2. the runtime (font.c through the driver)
    exe = W("font_pages_check")
    src = os.path.join(HERE, "tests", "font_pages_check.c"); core = os.path.join(HERE, "core")
    r = wsl(f"set -e\ncd {wpath(core)}\ngcc -std=c11 -O1 -Wall -Wextra -Wno-unused-parameter -Wno-misleading-indentation -ffp-contract=off -o {wpath(exe)} {wpath(src)} font.c fb.c gfx.c -lm 2>&1\n", work)
    warn = [l for l in r.stdout.decode("utf-8", "replace").splitlines() if "font.c" in l and ("warning" in l or "error" in l)]
    check(r.returncode == 0 and os.path.isfile(exe) and not warn, "the driver builds with font.c, fb.c and gfx.c (gcc, no warning in font.c)" + (f": {warn[:3]}" if warn else ""))
    if r.returncode or not os.path.isfile(exe):
        print(r.stdout.decode("utf-8", "replace")[-2000:]); return finish()
    D = Driver(exe, work)
    for n, px in (("sans400_16", 16), ("sans400_17", 17), ("sans700_30", 30), ("sans400_10", 10)):
        DV.bake_font(n, "sans", 400 if "400" in n else 700, px, ASCII, TROOT, W("atlas", n + ".ccsf"))
    DV.bake_font("sans400_16", "sans", 400, 32, ASCII, TROOT, W("atlas", "sans400_16-2x.ccsf"))
    DV.bake_font("ref16", "sans", 400, 32, ASCII + jchars, TROOT, W("atlas", "ref16-2x.ccsf"))
    A = lambda n: wpath(W("atlas", n))
    roles = [f"role s16 {A('sans400_16.ccsf')} {A('sans400_16-2x.ccsf')}", f"role s17 {A('sans400_17.ccsf')}", f"role s30 {A('sans700_30.ccsf')}",
             f"role s10 {A('sans400_10.ccsf')}", f"role ref16 {A('ref16.ccsf')} {A('ref16-2x.ccsf')}", f"role plain16 {A('sans400_16.ccsf')}",
             f"role plain16hd {A('sans400_16.ccsf')} {A('sans400_16-2x.ccsf')}"]
    eng = "Return to Games - Add Favorite (2 players) 1987"
    ev = D.run(roles + [f"open 0 {wpath(W('set'))} 0", "state 0", f"draw plain16 {eng}", "use s16 0", "use s17 0", f"draw s16 {eng}", "state 0",
                        f"draw s16 {JA}", f"draw ref16 {JA}", "state 0", f"draw s17 {JA}", "state 0",
                        f"draw s16 A{KANJI_OUTSIDE}B", "draw s16 A?B", f"draw plain16 A{KANJI_OUTSIDE}B", "scale 2", f"draw s16 {JA}", f"draw ref16 {JA}", f"draw s16 {eng}", f"draw plain16hd {eng}", "state 0"])
    dr = by(ev, "draw"); st = by(ev, "state")
    if len(dr) != 12 or len(st) != 5: check(False, f"the driver answered every command ({ev[-3:]})"); return finish()
    check(st[0]["pages"]["open"] and st[0]["pages"]["loads"] == 0 and st[0]["pages"]["resident"] == st[0]["pages"]["index_bytes"], "opening a set reads only its index (no page)")
    check(dr[0]["hash"] == dr[1]["hash"] and dr[0]["w"] == dr[1]["w"] and dr[1]["boxes"] == 0 and st[1]["pages"]["loads"] == 0,
          "English draws byte for byte the same with and without pages, and reads no page")
    t16w = sum(t16[ord(c)][0] for c in jchars) + sum(PG.read_page(W("atlas", "sans400_16.ccsf"))["glyphs"][32][0] for c in JA if c == " ")
    check(dr[2]["boxes"] == 0 and dr[2]["hash"] == dr[3]["hash"] and dr[2]["w"] == (t16w + 32) >> 6,
          f"a Japanese string draws through the pages: no box, no '?', the same picture as an atlas that has it baked ({JA})")
    reads = {t["px"]: t["read"] for t in st[2]["pages"]["tiers"] if t["scale"] == 1}
    check(reads[16] == [0] and not reads[12] and not reads[22] and not reads[32] and not any(t["read"] for t in st[2]["pages"]["tiers"] if t["scale"] == 2),
          "lazy: drawing with a 16 px role read only the 16 px tier's page")
    check(dr[4]["boxes"] == 0 and {t["px"]: t["read"] for t in st[3]["pages"]["tiers"] if t["scale"] == 1}[16] == [0] and st[3]["pages"]["loads"] == 1,
          "a 17 px role uses the nearest tier (16 px), already read")
    g16 = PG.read_page(W("atlas", "sans400_16.ccsf"))["glyphs"]
    check(dr[5]["boxes"] == 1 and dr[5]["w"] == (g16[65][0] + box_adv(16) + g16[66][0] + 32) >> 6 and dr[5]["hash"] != dr[6]["hash"],
          "a character neither the atlas nor the pages have draws the box (its own advance), not '?'")
    check(dr[7]["boxes"] == 1 and dr[7]["hash"] == dr[5]["hash"], "without pages, a missing character draws the same box where '?' used to be drawn")
    check(dr[8]["boxes"] == 0 and dr[8]["hash"] == dr[9]["hash"] and dr[8]["ink"] > 0,
          "at twice the resolution (PC preview) a page glyph comes from the twice-size tier: the same picture as a baked high-resolution atlas")
    check(dr[10]["hash"] == dr[11]["hash"] and dr[10]["boxes"] == 0, "at twice the resolution English draws byte for byte the same with and without pages")
    hd = {(t["px"], t["scale"]): t["read"] for t in st[4]["pages"]["tiers"]}
    check(hd[(32, 2)] == [0] and not hd[(24, 2)] and not hd[(44, 2)] and not hd[(64, 2)], "at twice the resolution only the twice-size tier of the role's tier is read")

    # lazy and capped: the split set (pages of at most 16,384 bytes)
    one = "ゼ"; k = next(i for i, p in enumerate(isp["tiers"][1]["pages"]) if p["first"] <= isp["cps"].index(ord(one)) < p["first"] + p["count"])
    ev = D.run(roles + [f"synth r12 12", f"synth r16 16", f"synth r22 22", f"synth r32 32", f"open 1 {wpath(W('split'))} 0", "use s16 1", f"draw s16 {one}", "state 1",
                        "use s30 1", f"draw s30 {one}", "state 1", f"draw s16 {JA}", "close 1",
                        f"open 2 {wpath(W('split'))} 40000", "use s16 2", "use r12 2", "use r16 2", "use r22 2", "use r32 2",
                        "touch r12 " + "".join(names), "touch r16 " + "".join(names), "touch r22 " + "".join(names), "touch r32 " + "".join(names), "state 2", f"draw s16 {JA}"])
    st = by(ev, "state"); dr = by(ev, "draw"); to = by(ev, "touched")
    if len(st) != 3 or len(dr) != 4: check(False, f"the driver answered every command ({ev[-3:]})"); return finish()
    rd = {t["px"]: t["read"] for t in st[0]["pages"]["tiers"]}
    check(rd[16] == [k] and all(not v for p, v in rd.items() if p != 16) and st[0]["pages"]["loads"] == 1, f"lazy: one character reads exactly the one page that holds it (page {k} of {len(isp['tiers'][1]['pages'])})")
    rd = {t["px"]: t["read"] for t in st[1]["pages"]["tiers"]}
    check(rd[32] and rd[16] == [k] and not rd[12] and not rd[22] and st[1]["pages"]["loads"] == 2, "a 30 px role reads from the 32 px tier only")
    s2 = st[2]["pages"]
    check(s2["cap"] == 40000 and s2["peak"] - s2["index_bytes"] <= 40000 and s2["evictions"] > 0 and s2["failures"] == 0 and all(t["boxes"] == 0 for t in to) and dr[2]["hash"] == dr[3]["hash"],
          f"page memory stays within the cap (peak {s2['peak'] - s2['index_bytes']:,} of 40,000 bytes, {s2['evictions']} pages let go and read again), the picture unchanged")

    # damaged sets, and two sets kept apart
    shutil.copytree(W("split"), W("corrupt")); bad = isp["tiers"][1]["pages"][k]["file"]
    with open(W("corrupt", bad), "r+b") as f: f.truncate(100)
    os.makedirs(W("badidx"), exist_ok=True); open(W("badidx", "pages.idx"), "wb").write(b"CCSPAGE1" + struct.pack("<II", 1, 1) + struct.pack("<I", 0x3042) + struct.pack("<IIII", 16, 16, 1, 1) + struct.pack("<III", 0, 1, 100) + b"../evil.ccsf".ljust(24, b"\0"))
    PG.build_pages(PG.kana_punct(), W("kana"), tiers=(16,), licenses=False); PG.build_pages(kanji, W("kanji"), tiers=(16,), licenses=False)
    ev = D.run(roles + [f"open 3 {wpath(W('corrupt'))} 0", "use s16 3", f"draw s16 {one}", "state 3", f"open 4 {wpath(W('badidx'))} 0", f"open 5 {wpath(W('nothing-here'))} 0",
                        f"open 6 {wpath(W('kana'))} 0", f"open 7 {wpath(W('kanji'))} 0", "use s16 6", "use s17 7", "draw s16 亜", "draw s17 亜", "draw s16 あ", "draw s17 あ", "state 6", "state 7"])
    op = by(ev, "open"); dr = by(ev, "draw"); st = by(ev, "state")
    check(len(dr) == 5 and dr[0]["boxes"] == 1 and st[0]["pages"]["failures"] == 1, "a damaged page is refused (the box is drawn, nothing else happens)")
    check([o["ok"] for o in op] == [True, False, False, True, True], "an index naming a file outside its folder, or no index at all, opens no set")
    check(len(dr) == 5 and dr[1]["boxes"] == 1 and dr[2]["boxes"] == 0 and dr[3]["boxes"] == 0 and dr[4]["boxes"] == 1
          and st[1]["pages"]["loads"] == 1 and st[2]["pages"]["loads"] == 1, "two page sets stay apart: each font draws only from its own set")

    # ---------------------------------------------------------------- 3. the start chooser's own page set
    core_exe = os.path.join(a.build, "linux-x86_64", "ccs-sim-core") if a.build else ""
    if not core_exe or not os.path.isfile(core_exe): skipped.append("the chooser's pages (no --build with linux-x86_64/ccs-sim-core)")
    else:
        fd = W("chooser", "fonts"); os.makedirs(fd)
        for n, w, px in (("silk17", 600, 17), ("sans600_22", 600, 22), ("sans400_17", 400, 17)): DV.bake_font(n, "sans", w, px, ASCII + ["…", "·"], TROOT, os.path.join(fd, n + ".ccsf"))
        ja = "choice=native|native|same|ok|本体のメニュー|"; en = "choice=native|native|same|ok|Your Console's Own Menu|"
        def chooser(label: str, fonts: str, name: str) -> list[dict]:
            cf = W("chooser", name + ".txt"); open(cf, "w", encoding="utf-8", newline="\n").write(f"schema=ccs-choices/1\nmode=boot\ntitle=Choose a System\n{label}\n")
            r = wsl(f"exec {wpath(core_exe)} --choose {wpath(cf)} --script --fonts {wpath(fonts)}\n", work, f"pages\nframe {wpath(W('chooser', name + '.ppm'))}\npages\nquit\n")
            return [json.loads(l) for l in r.stdout.decode("utf-8", "replace").splitlines() if l.startswith("{")]
        e_no = chooser(en, fd, "en-nopages"); j_no = chooser(ja, fd, "ja-nopages")
        PG.build_pages(PG.page_chars("本体のメニュー"), os.path.join(fd, "pages"), tiers=(16, 22))
        e_pg = chooser(en, fd, "en-pages"); j_pg = chooser(ja, fd, "ja-pages")
        P = lambda ev: by(ev, "chooser_pages"); F = lambda ev: (by(ev, "frame_written") or [{}])[0].get("crc32")
        check(P(e_no) and not P(e_no)[0]["pages"]["open"] and not P(j_no)[1]["pages"]["open"], "without a pages folder beside its fonts the chooser opens no page set")
        check(P(e_pg)[0]["pages"]["open"] and P(e_pg)[1]["pages"]["loads"] == 0 and F(e_pg) == F(e_no) and F(e_pg),
              "with its own pages the chooser's English picture is the same and reads no page")
        t = {x["px"]: x["read"] for x in P(j_pg)[1]["pages"]["tiers"]}
        check(P(j_pg)[0]["pages"]["loads"] == 0 and P(j_pg)[1]["pages"]["loads"] >= 1 and set(t) == {16, 22} and F(j_pg) != F(j_no),
              "a Japanese label draws from the chooser's own pages (<fonts>/pages, read when first drawn), not as boxes")

    # ---------------------------------------------------------------- 4. the page sets packages carry
    # the player's fonts (tools/player/bake_fonts.py): pages only when asked for, the atlases the same either way
    sys.path.insert(0, os.path.join(REPO, "tools", "player")); import bake_fonts as BF   # noqa: E402
    for d in ("pf-plain", "pf-pages", "chooser-pages"): shutil.rmtree(W(d), ignore_errors=True)
    open(W("menu-ja.txt"), "w", encoding="utf-8").write("ゲームメニュー セーブ ロード 本体のメニュー Input Test")
    BF.main(TROOT, W("pf-plain")); BF.main(TROOT, W("pf-pages"), W("menu-ja.txt"))
    plain = {n: open(W("pf-plain", n), "rb").read() for n in os.listdir(W("pf-plain"))}
    paged = {n: open(W("pf-pages", n), "rb").read() for n in os.listdir(W("pf-pages")) if n != "pages"}
    pidx = PG.read_index(W("pf-pages", "pages", "pages.idx"))
    check("pages" not in plain and plain == paged, "the player's font baker writes pages only with --pages-chars; its atlases are the same bytes either way")
    check([(t["px"], t["scale"]) for t in pidx["tiers"]] == [(16, 1), (22, 1), (32, 1), (32, 2), (44, 2), (64, 2)] and {chr(c) for c in pidx["cps"]} >= set("ゲームメニューセーブロード本体")
          and not ({chr(c) for c in pidx["cps"]} & (set("Input Test") - set(PG.autonym_chars()))),
          "its pages: the menu sizes' tiers (16, 22, 32 px, and twice the size for the computer), only characters its atlases lack")
    # the start chooser's package (tools/console-nucleus/build_packages.py): its own set at 1x, when present
    import importlib.util
    spec = importlib.util.spec_from_file_location("ccs_build_packages", os.path.join(REPO, "tools", "console-nucleus", "build_packages.py")); BP = importlib.util.module_from_spec(spec); spec.loader.exec_module(BP)
    prog = W("standin-ccs-home-armv7"); open(prog, "wb").write(b"\x7fELF stand-in")
    BP.CHOOSER_INPUTS = {"program": prog, "fonts": W("pf-plain")}; m0 = BP.chooser_members()
    BP.CHOOSER_INPUTS = {"program": prog, "fonts": W("pf-pages")}; m1 = BP.chooser_members()
    cd = BP.CHOOSER_DIR + "/fonts/pages/"; carried = {n[len(cd):]: b for n, (b, _) in m1.items() if n.startswith(cd)}
    ci = PG.read_index(W("pf-pages", "pages", "pages.idx")); open(W("carried.idx"), "wb").write(carried.get("pages.idx", b"")); cidx = PG.read_index(W("carried.idx"))
    check(not any(n.startswith(cd) for n in m0) and {k: v for k, v in m1.items() if not k.startswith(cd)} == m0,
          "a chooser package without pages beside its fonts is what it was")
    check([(t["px"], t["scale"]) for t in cidx["tiers"]] == [(16, 1), (22, 1), (32, 1)] and cidx["cps"] == ci["cps"]
          and set(carried) == {"pages.idx"} | {p["file"] for t in cidx["tiers"] for p in t["pages"]} | {n for n in os.listdir(W("pf-pages", "pages")) if n.startswith(("OFL-", "COPYRIGHT-"))}
          and all(carried[p["file"]] == open(W("pf-pages", "pages", p["file"]), "rb").read() for t in cidx["tiers"] for p in t["pages"]),
          "the chooser package carries its fonts' pages at 1x (fonts/pages: the 1x tiers' pages, an index of only those, the license files)")
    PG.build_pages(PG.page_chars("本体のメニュー"), W("chooser-pages"), tiers=(16, 22)); os.environ["CCS_CHOOSER_PAGES"] = W("chooser-pages")
    try: m2 = BP.chooser_members()
    finally: del os.environ["CCS_CHOOSER_PAGES"]
    own = PG.read_index(W("chooser-pages", "pages.idx"))
    check(m2.get(cd + "pages.idx", (b"",))[0] == open(W("chooser-pages", "pages.idx"), "rb").read() and [t["px"] for t in own["tiers"]] == [16, 22],
          "the chooser's own page set (CCS_CHOOSER_PAGES or CHOOSER_INPUTS pages) is the one carried, independent of the player's and CCS HOME's")
    return finish()

def finish() -> int:
    for s in skipped: print("skipped:", s)
    for f in failures: print("FAILED:", f)
    print(f"RESULT {passed}/{passed + failed}" + (f" ({len(skipped)} skipped)" if skipped else ""))
    return 1 if failed else 0

if __name__ == "__main__":
    sys.exit(main())
