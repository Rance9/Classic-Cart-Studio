r"""Release layout (N3.1): the frozen Windows application folder carries the console's native HOME runtime (32-bit ARM Linux,
static) and the Windows build of the same renderer for Preview on TV, and a native HOME package can be prepared from the
release layout alone: the bundled site data, the bundled runtime, no development checkout, compiler or build output.

  python test_release_layout.py <dist folder: ...\ClassicCartStudioBackend>      Exit 0 = PASS.

Checks: everything the installed application needs is inside the release folder (nothing is downloaded at run time): the Hakchi2
CE 3.9.3 package with its console tools and USB driver (recorded size and SHA-256, required components inside), both native binaries
in _internal\native (ELF 32-bit ARM, statically linked; a Windows PE executable), the bundled site, fonts, helper scripts and
notices, the website's Store left out (no site\store folder, no Amazon link in any bundled .html/.json/.js file), and the installation's file list (bundle-manifest.json: every listed file present and matching its SHA-256);
then, in a child process whose only inputs are the release folder (CCS_STUDIO_SITE and CCS_NATIVE_HOME_RUNTIME point into it, the
development build folder is pointed at an empty place), a deployment package of all 30 factory games and four added ones with all four themes is built (every factory cover
authentic, from the catalog art in the release site, Excitebike by name): ready, no
blockers, the packaged runtime byte-identical to the release's; finally the release's Windows renderer loads that package."""
from __future__ import annotations
import hashlib, json, os, re, subprocess, sys, tempfile, shutil, zipfile
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [HERE, os.path.join(HERE, "..", "rom-pipeline")]
import bundle_integrity as BI   # noqa: E402

# an Amazon host name (amazon.<tld>, amzn.<x>, any subdomain), not the word "Amazon." ending a sentence (game descriptions use it)
AMAZON_HOST = re.compile(r"(?<![a-z0-9])(?:amazon|amzn)\.[a-z]{2,}", re.I)

def elf(p):
    b = open(p, "rb").read(4096)
    if b[:4] != b"\x7fELF": return None
    cls = b[4]; mach = int.from_bytes(b[18:20], "little"); phoff = int.from_bytes(b[28:32], "little"); phnum = int.from_bytes(b[44:46], "little"); phsz = int.from_bytes(b[42:44], "little")
    interp = any(int.from_bytes(b[phoff + i * phsz: phoff + i * phsz + 4], "little") == 3 for i in range(phnum)) if cls == 1 else None
    return {"class": cls, "machine": mach, "interp": interp}

CHILD = r'''
import json, os, sys, tempfile
sys.path[:0] = [os.environ["CCS_T_HERE"], os.path.join(os.environ["CCS_T_HERE"], "..", "rom-pipeline")]
from native_home import package as P
import test_native_home_package as T
ids = T.factory_ids() + T.added_ids(4)   # all 30 factory games (each by the catalog row that stands for it) and four added ones
man, home = T.studio_config(ids, theme="featured-shelf", folders=[{"id": "f:a", "name": "Favorites Shelf", "parent": None, "order": ids[:3]}])
root = os.path.join(os.environ["CCS_T_TMP"], "pkgroot"); r = P.build(man, home, root=root)
m = json.load(open(os.path.join(root, "current", "manifest.json"), encoding="utf-8")) if r.get("ok") else {}
import library_lookup as LL
fac = {LL.factory_row(c)["game_id"]: c for c in [b["code"] for b in json.load(open(LL.site_path("builtin.json"), encoding="utf-8"))["games"]]}
gj = json.load(open(os.path.join(root, "current", "games.json"), encoding="utf-8"))["games"] if r.get("ok") else []
covers = {g["id"]: [fac.get(g["id"]), g.get("cover_kind"), g.get("cover_source"), (LL._catalog().get(g["id"]) or {}).get("art")] for g in gj if g["id"] in fac}
print(json.dumps({"ok": r.get("ok"), "error": r.get("error"), "problems": r.get("problems"), "blockers": m.get("blockers"), "status": r.get("status"), "runtime": P.runtime_binary(), "covers": covers,
                  "themes": sorted((json.load(open(os.path.join(root, "current", "pack.json"), encoding="utf-8")).get("themes") or {}).keys()) if r.get("ok") else [], "package": os.path.join(root, "current")}))
'''

def main(dist: str) -> int:
    checks = []; ok = lambda k, v, n="": checks.append((k, bool(v), n))
    internal = os.path.join(dist, "_internal") if os.path.isdir(os.path.join(dist, "_internal")) else dist
    rt = os.path.join(internal, "native", "ccs-home-armv7"); core = os.path.join(internal, "native", "ccs-sim-core.exe"); site = os.path.join(internal, "site")
    e = elf(rt) if os.path.isfile(rt) else None
    ok("arm_runtime_bundled", e is not None, rt); ok("arm_runtime_is_32bit_arm_static", e and e["class"] == 1 and e["machine"] == 40 and e["interp"] is False, e)
    ok("preview_core_bundled", os.path.isfile(core) and open(core, "rb").read(2) == b"MZ", core)
    ok("site_bundled", os.path.isfile(os.path.join(site, "index.html")) and os.path.isfile(os.path.join(site, "catalog.json")), site)
    pl = os.path.join(internal, "player", "ccs-player.exe"); pf = os.path.join(internal, "player", "fonts")   # M3: the game player and its menu fonts
    ok("game_player_bundled", os.path.isfile(pl) and open(pl, "rb").read(2) == b"MZ", pl)
    ok("game_player_fonts_bundled", all(os.path.isfile(os.path.join(pf, f + ".ccsf")) for f in ("silk17", "sans700_30", "sans600_22", "sans400_17")), pf)
    ar = os.path.join(internal, "archive-reader")   # Find Games on This Computer's 7-Zip and RAR reader, with its license texts
    ok("archive_reader_bundled", os.path.isfile(os.path.join(ar, "ccs-archive-reader.exe")) and open(os.path.join(ar, "ccs-archive-reader.exe"), "rb").read(2) == b"MZ"
       and all(os.path.isfile(os.path.join(ar, "licenses", f)) for f in ("libarchive/COPYING", "libarchive/LICENSE.libarchive-adapted.txt", "zlib/LICENSE", "bzip2/LICENSE", "xz/COPYING.0BSD")), ar)
    pw = os.path.join(internal, "player", "web")   # the shared game player's page for ClassicCartStudio.exe --play and Play on PC
    ok("shared_player_page_bundled", all(os.path.isfile(os.path.join(pw, f)) for f in ("play-file.html", "play-file.js", "ccs-play.js", "ccs-play-ui.js", "ccs-saves.js", "ccs-player.wasm", "engine.json"))
       and open(os.path.join(pw, "ccs-player.wasm"), "rb").read(4) == b"\0asm", pw)
    ok("site_ships_extended_descriptions", os.path.isfile(os.path.join(site, "descriptions-library.json")), site)   # M2-2
    # the Super NES data: game-file identification reads snes/library.json (rom_identity.snes_library); the curated set and the cover index beside it
    ok("site_ships_snes_data", all(os.path.isfile(os.path.join(site, "snes", n)) for n in ("library.json", "catalog.json", "art-index.json")), site)
    from hakchi_bridge import HAKCHI_PACKAGE, HAKCHI_REQUIRED
    hk = os.path.join(internal, "packages", HAKCHI_PACKAGE["name"])
    ok("hakchi_package_bundled_and_verified", os.path.isfile(hk) and os.path.getsize(hk) == HAKCHI_PACKAGE["size"] and BI.sha256(hk) == HAKCHI_PACKAGE["sha256"], hk)
    if os.path.isfile(hk):
        names = set(zipfile.ZipFile(hk).namelist()); ok("hakchi_required_components_in_package", all(r in names for r in HAKCHI_REQUIRED), [r for r in HAKCHI_REQUIRED if r not in names])
    man = BI.manifest(internal)
    ok("installation_file_list_present", man is not None and not man.get("required_missing") and all(r in man["files"] for r in BI.REQUIRED_FILES),
       (man or {}).get("required_missing") if man else "bundle-manifest.json missing")
    full = BI.check(full=True, bundle=internal)
    ok("installation_file_list_verified", full["ok"] and full["checked"] >= 1000, full["message"])
    # the website's Store (Amazon Associates links) is never part of the installable application (companion.spec bundles the site without store/)
    ok("store_not_bundled", os.path.isdir(site) and not any(n.lower() == "store" for n in os.listdir(site)), site)
    amz = []
    for d, _, names in os.walk(site):
        for n in names:
            if os.path.splitext(n)[1].lower() in (".html", ".json", ".js"):
                with open(os.path.join(d, n), encoding="utf-8", errors="replace") as f:
                    if AMAZON_HOST.search(f.read()): amz.append(os.path.relpath(os.path.join(d, n), site))
    ok("no_amazon_links_bundled", os.path.isdir(site) and not amz, amz[:5])
    ok("fonts_and_scripts_bundled", os.path.isdir(os.path.join(internal, "native_home", "fonts")) and all(os.path.isfile(os.path.join(internal, n)) for n in ("Read-HakchiSelection.ps1", "Get-ProcessWindows.ps1", "Close-Hakchi.ps1", "THIRD_PARTY_NOTICES.md")))
    from native_home import notices as NT   # the records every console package's notices are made from, byte for byte as in the source
    nmiss = [r for r in NT.RECORDS.values() if not os.path.isfile(os.path.join(internal, "notices", *r.split("/"))) or
             open(os.path.join(internal, "notices", *r.split("/")), "rb").read() != open(os.path.join(NT.PROJECT, *r.split("/")), "rb").read()]
    ok("console_package_notice_records_bundled", not nmiss, nmiss[:5])
    ok("method_package_sources_bundled", os.path.isfile(os.path.join(internal, "console-nucleus", "build_packages.py")) and os.path.isfile(os.path.join(internal, "console-nucleus", "console", "lib.sh")))   # ccs_install builds CCS Mod / CCS Nucleus from them
    if all(c[1] for c in checks):
        tmp = tempfile.mkdtemp(prefix="ccs-release-layout-")
        env = dict(os.environ, CCS_STUDIO_SITE=site, CCS_NATIVE_HOME_RUNTIME=rt, CCS_SIM_BUILD_WIN=os.path.join(tmp, "no-dev-build"), CCS_STUDIO_DATA=os.path.join(tmp, "data"),
                   CCS_PERSONAL_DIR=os.path.join(tmp, "data", "personal"), CCS_T_HERE=HERE, CCS_T_TMP=tmp, PYTHONIOENCODING="utf-8")
        r = subprocess.run([sys.executable, "-W", "ignore", "-c", CHILD], env=env, capture_output=True, text=True, timeout=1800)
        try: res = json.loads(r.stdout.strip().splitlines()[-1])
        except Exception: res = {"ok": False, "error": (r.stdout + r.stderr)[-800:]}
        ok("package_prepared_from_release_layout", res.get("ok") and not res.get("blockers"), {k: res.get(k) for k in ("error", "problems", "blockers", "status")})
        ok("runtime_comes_from_the_release", res.get("runtime") and os.path.normcase(os.path.abspath(res["runtime"])) == os.path.normcase(os.path.abspath(rt)), res.get("runtime"))
        ok("all_four_themes", res.get("themes") == sorted(["arcade-grid", "box-art-showcase", "featured-shelf", "adventure-map"]), res.get("themes"))
        cov = res.get("covers") or {}; badc = {k: v for k, v in cov.items() if v[1] != "authentic" or not v[3] or v[2] != v[3]}
        ok("factory_30_covers_authentic_from_the_release_site", len(cov) == 30 and not badc, badc or len(cov))
        ok("excitebike_cover_authentic_from_the_release_site", any(v[0] == "CLV-P-NAAHE" and v[1] == "authentic" and v[2] == v[3] for v in cov.values()), [v for v in cov.values() if v[0] == "CLV-P-NAAHE"])
        if res.get("ok"):
            pr = os.path.join(res["package"], "bin", "ccs-home-armv7")
            ok("packaged_runtime_identical", os.path.isfile(pr) and hashlib.sha256(open(pr, "rb").read()).digest() == hashlib.sha256(open(rt, "rb").read()).digest(), pr)
            p = subprocess.Popen([core, f"--state-dir={os.path.join(tmp, 'state')}"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True)
            out, _ = p.communicate(f"home {res['package']}\nshutdown\n", timeout=120)
            evs = [json.loads(l) for l in out.splitlines() if l.startswith("{")]
            ok("release_renderer_loads_the_package", any(x.get("ev") == "home_loaded" for x in evs), [x.get("ev") for x in evs][:6])
        shutil.rmtree(tmp, ignore_errors=True)
    for k, v, n in checks: print(f"{k}={'true' if v else 'false'}" + (f" ({str(n)[:400]})" if not v and n else ""))
    bad = [k for k, v, _ in checks if not v]; print("RESULT:", "PASS" if not bad else "FAIL " + json.dumps(bad), f"({len(checks)} checks)"); return 0 if not bad else 1

if __name__ == "__main__": sys.exit(main(sys.argv[1]))
