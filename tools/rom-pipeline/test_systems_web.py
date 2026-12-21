r"""The Super NES catalog and the region choices on the built website: the built files first, then the page in headless Edge (one fresh
profile). Reads only the built site and committed data; no game files.
  build     the Super NES data in the page stays within its size budget, and the whole page within its own; the NES catalog in the page is
            the site's catalog.json, game for game; snes/library.json, catalog.json and art-index.json are in the built site unchanged
  regions   the page's region groups (systems.js sysRegionGroup) are regions.py's, for every NES and Super NES version; a region comes only
            from a reference match, never from a file name
  filters   System and Region in Filter & Sort, the system choice beside it, Sort by Region; a title shown under a Region filter is a
            version from that region
  details   a Super NES game's system, region and chip; a game whose chip the player cannot run says so; accessory cartridges are marked
            and stay out of the curated catalog
  home      a collection with NES and Super NES games; HOME's folders grouped by region after a preview; a second preview changes nothing;
            a folder the person made stays as it was
  python test_systems_web.py <built site folder> [--out results.json]      Exit 0 = PASS."""
from __future__ import annotations
import argparse, json, os, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
ROOT = os.path.dirname(os.path.dirname(HERE))
import regions as R

SNES_BUDGET = 1_200_000    # bytes of the page's Super NES catalog (const SNESC); about 1.03 MB when it was added
PAGE_BUDGET = 10_500_000   # bytes of the whole page; 8.45 MB before the Super NES catalog, about 9.5 MB with it
VECTORS = ["USA", "Canada", "Germany", "Europe", "Japan", "World", "USA, Europe", "Japan / USA", "World, Japan", "Asia, Unknown", "Unknown", "",
           "Brazil", "Korea, Japan", "USA,Europe", "Australia", "United Kingdom, France"]


def between(s: str, start: str, end: str) -> str:
    i = s.index(start) + len(start); return s[i:s.index(end, i)]


def main() -> int:
    ap = argparse.ArgumentParser(); ap.add_argument("site"); ap.add_argument("--out", default=""); a = ap.parse_args()
    res = []
    def ok(n, c, d=""):
        res.append((n, bool(c))); print(("PASS " if c else "FAIL ") + n + (f"  ({str(d)[:400]})" if d and not c else ""), flush=True)
    # ---- the built files
    pp = os.path.join(a.site, "nes-catalog.html"); page = open(pp, encoding="utf-8").read(); size = os.path.getsize(pp)
    snes_raw = between(page, "const SNESC = ", "; sysExpand(DATA, SNESC);"); snes = json.loads(snes_raw)
    ok(f"the page's Super NES catalog is {len(snes_raw.encode('utf-8')):,} bytes, within {SNES_BUDGET:,}", len(snes_raw.encode("utf-8")) <= SNES_BUDGET)
    ok(f"the whole page is {size:,} bytes, within {PAGE_BUDGET:,}", size <= PAGE_BUDGET)
    lib = json.load(open(os.path.join(a.site, "snes", "library.json"), encoding="utf-8"))
    ok("the page names every Super NES title of the library", snes.get("schema") == "ccs-snes-page/1" and sorted("ts_" + t["i"] for t in snes["titles"]) == sorted(t["id"] for t in lib["titles"]),
       (snes.get("schema"), len(snes.get("titles", [])), len(lib["titles"])))
    ok("the page's region lists are regions.py's", snes.get("regions") == {"usa": sorted(R.USA), "europe": sorted(R.EUROPE), "japan": sorted(R.JAPAN)}, snes.get("regions"))
    data = json.loads(between(page, "const DATA = ", ";\nconst SNESC = ")); cat = json.load(open(os.path.join(a.site, "catalog.json"), encoding="utf-8"))
    al = data.get("art_aliases") or {}; bad = []
    GEN = ("art_generated", "art_generated_provenance")   # the build's generated-cover step fills these in the page's copy
    for g, c in zip(data["games"], cat["games"]):
        want = {k: (al.get(v, v) if k == "art" else v) for k, v in c.items() if k not in GEN}
        if {k: v for k, v in g.items() if k not in GEN} != want: bad.append(c.get("game_id"))
    ok(f"the NES catalog in the page is the site's catalog.json, game for game ({len(cat['games'])} games)", len(data["games"]) == len(cat["games"]) and not bad
       and not any(g.get("system") == "snes" for g in data["games"]), (len(data["games"]), len(cat["games"]), bad[:5]))
    for n in ("library.json", "catalog.json", "art-index.json"):
        built = os.path.join(a.site, "snes", n)
        ok(f"snes/{n} is in the built site unchanged", os.path.isfile(built) and open(built, "rb").read() == open(os.path.join(ROOT, "site-data", "snes", n), "rb").read())
    # ---- the page
    from studio_harness import EdgeSession, READY, SETTLED, NEW_COLL, CALM, serve
    srv = serve(a.site); url = f"http://127.0.0.1:{srv.server_address[1]}/index.html"
    with EdgeSession(profile=tempfile.mkdtemp(prefix="ccs-sysweb-"), width=1280, height=800) as ed:
        ed.navigate(url); ed.wait_for(READY, timeout=300); ed.wait_for(SETTLED, timeout=300); ed.js(CALM)
        J = lambda expr: json.loads(ed.js(f"JSON.stringify({expr})"))
        # regions: every version the page knows, then made-up region lists
        rows = J("DATA.games.concat(EXT_ROWS).map(g=>[g.game_id, g.regions||'', g.identity||'', g.source||'', sysOf(g), sysRegionGroup(g)])")
        want = lambda r: "unknown" if r[3] == "personal" or r[2] != "verified" else R.region_group(r[1])
        bad = [r for r in rows if r[5] != want(r)]
        ok(f"region groups: {len(rows) - len(bad)}/{len(rows)} versions grouped in the page as regions.py groups them", rows and not bad, bad[:5])
        ok("both systems have versions in every named region group", all(any(r[4] == s and r[5] == k for r in rows) for s in ("nes", "snes") for k in ("usa", "europe", "japan")))
        got = J(f"{json.dumps(VECTORS)}.map(x=>sysRegionGroup({{identity:'verified', source:'catalog', regions:x}}))")
        ok("made-up region lists are grouped as regions.py groups them", got == [R.region_group(v) for v in VECTORS], list(zip(VECTORS, got)))
        ok("a region is never taken from a file name: a personal game, and a version matched by anything but its reference, are Unknown",
           J("[sysRegionGroup({identity:'verified', source:'personal', regions:'USA'}), sysRegionGroup({identity:'cartridge-db', source:'catalog', regions:'Japan'}), sysRegionGroup({identity:'filename', regions:'Europe'})]") == ["unknown"] * 3)
        ok("a game's system is read from a catalog row or a person's own record, whether it is named system or game_system",
           J("[sysOf({system:'snes'}), sysOf({game_system:'snes'}), sysOf({source:'personal', personal:{game_system:'snes'}}), sysOf({personal:{detected:{game_system:'snes'}}}), sysOf({personal:{detected:{system:'snes'}}}), sysOf({personal:{}}), sysOf(null)]")
           == ["snes"] * 5 + ["nes", "nes"])
        # filters
        ok("Filter & Sort offers NES and Super NES, the system choice beside it the same, and the seven region groups",
           J("[[...$('fSys').options].map(o=>o.value), [...$('sysSel').options].map(o=>o.value), [...$('fRegion').options].map(o=>o.value), [...$('sortSel').options].some(o=>o.value==='region_sort')]")
           == [["", "nes", "snes"], ["", "nes", "snes"], [""] + list(R.REGION_GROUPS), True])
        ed.js("cvCatalog(true); setExt(false); $('fSys').value='snes'; render(); 1")
        s = J("(()=>{ const v=visible(); return {n:v.length, other:v.filter(g=>sysOf(g)!=='snes').length, acc:v.filter(g=>g.accessory).length}; })()")
        ok(f"System Super NES lists only Super NES games ({s['n']}), no accessory cartridge among the curated ones", s["n"] > 1000 and s["other"] == 0 and s["acc"] == 0, s)
        ed.js("$('fSys').value='nes'; render(); 1")
        s = J("(()=>{ const v=visible(); return {n:v.length, other:v.filter(g=>sysOf(g)!=='nes').length}; })()")
        ok(f"System NES lists only NES games ({s['n']})", s["n"] > 500 and s["other"] == 0, s)
        ed.js("$('fSys').value=''; render(); 1")
        s = J("(()=>{ const v=visible(); return {nes:v.filter(g=>sysOf(g)==='nes').length, snes:v.filter(g=>sysOf(g)==='snes').length, tb:$('sysSel').value}; })()")
        ok("NES and Super NES together lists both", s["nes"] > 500 and s["snes"] > 1000 and s["tb"] == "", s)
        ed.js("$('sysSel').value='snes'; $('sysSel').dispatchEvent(new Event('change')); 1")
        s = J("(()=>{ const v=visible(); return {f:$('fSys').value, n:v.length, other:v.filter(g=>sysOf(g)!=='snes').length, chips:$('chips').innerText}; })()")
        ok("the system choice beside Filter & Sort is the same filter, applied at once and shown as a chip", s["f"] == "snes" and s["n"] > 1000 and s["other"] == 0 and s["chips"].strip() != "", s)
        ed.js("$('sysSel').value=''; $('sysSel').dispatchEvent(new Event('change')); $('fRegion').value='japan'; render(); 1")
        s = J("(()=>{ const v=visible(); return {n:v.length, groups:[...new Set(v.map(sysRegionGroup))], sys:[...new Set(v.map(sysOf))].sort()}; })()")
        ok(f"Region Japan lists only versions from Japan, of both systems ({s['n']})", s["n"] > 500 and s["groups"] == ["japan"] and s["sys"] == ["nes", "snes"], s)
        ed.js("$('fRegion').value='europe'; render(); 1")
        s = J("(()=>{ const v=visible().filter(g=>g.display_title==='Super Mario World'&&sysOf(g)==='snes'); return v.map(g=>[g.game_id, sysRegionGroup(g), g.source]); })()")
        ok("under Region Europe a title is shown by its European version", len(s) == 1 and s[0][1] == "europe", s)
        ed.js("$('fRegion').value=''; sortK='region_sort'; sortDir=1; render(); 1")
        s = J("VL.items.map(g=>SYS_REGION_GROUPS.indexOf(sysRegionGroup(g)))")
        ok("Sort by Region orders the list by region group", len(s) > 1000 and s == sorted(s) and len(set(s)) >= 5, s[:5])
        ed.js("sortK='display_title'; render(); 1")
        # details
        ids = J("(()=>{ const f=(n,s)=>(DATA.games.find(g=>g.display_title===n&&sysOf(g)===s)||{}).game_id; return {smw:f('Super Mario World','snes'), tg:f('Top Gear 3000','snes'), sf:f('Star Fox','snes'), smb3:f('Super Mario Bros. 3','nes'),"
                " gg:(EXT_ROWS.find(g=>g.system==='snes'&&g.accessory)||{}).game_id, jp:(DATA.games.concat(EXT_ROWS).find(g=>sysOf(g)==='snes'&&sysRegionGroup(g)==='japan'&&g.kind==='retail'&&!g.refused_chip)||{}).game_id,"
                " nesjp:(DATA.games.concat(EXT_ROWS).find(g=>sysOf(g)==='nes'&&sysRegionGroup(g)==='japan'&&g.kind==='retail')||{}).game_id}; })()")
        ok("the test's games are in the page", all(ids.get(k) for k in ("smw", "tg", "sf", "smb3", "gg", "jp", "nesjp")), ids)
        s = J("(()=>{ const n=DATA.games.filter(g=>sysOf(g)==='nes'); return {ids:n.map(g=>g.game_id), marked:n.filter(g=>'system' in g).length}; })()")
        ok("the page's NES games are the catalog's, in its order, unmarked", s["ids"] == [g["game_id"] for g in cat["games"]] and s["marked"] == 0, (len(s["ids"]), s["marked"]))
        T = J("{snes:sysName('snes'), nes:sysName('nes'), cannot:CCSL10N.t('studio.systems.compat.refused_title'), line:CCSL10N.t('studio.systems.compat.refused_line', {chip:'DSP-4'}), acc:CCSL10N.t('studio.systems.badge.accessory'), sysdt:CCSL10N.t('studio.systems.facts.system'), regdt:CCSL10N.t('studio.systems.facts.region')}")
        def details(gid):
            ed.js(f"openDetails({json.dumps(gid)}); 1"); ed.wait_for("$('details').classList.contains('open')", timeout=30)
            t = ed.js("$('detailsBox').innerText"); ed.js("$('details').classList.remove('open'); 1"); return t
        t = details(ids["smw"])
        ok("a Super NES game's Details name its system and region and say nothing about a chip it does not use", T["sysdt"] in t and T["snes"] in t and T["regdt"] in t and "USA" in t and T["cannot"] not in t, t[:600])
        t = details(ids["tg"])
        ok("a game whose chip the player cannot run says it cannot be played here, and why", T["cannot"] in t and T["line"] in t and "DSP-4" in t, t[:900])
        t = details(ids["sf"])
        ok("a game with a chip the player runs names the chip and can be played", "Super FX" in t and T["cannot"] not in t, t[:600])
        t = details(ids["smb3"])
        ok("an NES game's Details name the NES", T["sysdt"] in t and T["nes"] in t and T["cannot"] not in t, t[:600])
        s = J(f"(()=>{{ const g=byId[{json.dumps(ids['gg'])}]; return {{badge:sysBadge(g), level:compatInfo(g).level, curated:DATA.games.filter(x=>x.accessory).length}}; }})()")
        ok("an accessory cartridge is marked as one, is not called unplayable, and none is in the curated catalog", T["acc"] in s["badge"] and s["level"] == "info" and s["curated"] == 0, s)
        # home: a new collection with games of both systems from several regions
        ed.js("cvCatalog(false); 1"); ed.js(NEW_COLL)
        mine = [ids[k] for k in ("smw", "tg", "sf", "smb3", "jp", "nesjp")]
        ed.js(f"{json.dumps(mine)}.forEach(id=>toggleSel(id,true)); render(); 1")
        s = J("{sys:[...new Set(VL.items.map(sysOf))].sort(), n:VL.items.length, badges:document.querySelectorAll('#gridView .sysb, #listView .sysb').length}")
        ok("a collection holds NES and Super NES games side by side, the Super NES ones marked", s["sys"] == ["nes", "snes"] and s["n"] == len(mine) and s["badges"] >= 1, s)
        s = J("buildManifest().selections.map(x=>[x.version_id, x.game_system||'nes'])")
        ok("the collection's selections name each Super NES game's system, as packages and Install on Console read it", sorted(s) == sorted([[i, "snes"] for i in mine[:3]] + [[mine[3], "nes"], [mine[4], "snes"], [mine[5], "nes"]]), s)
        ed.js("openFolders(); 1")
        s = J("TV.model.games.map(g=>[g.id, g.system])")
        ok("HOME's preview knows each game's system", sorted(s) == sorted([[i, "snes"] for i in mine[:3]] + [[mine[3], "nes"], [mine[4], "snes"], [mine[5], "nes"]]), s)
        ed.js(f"(()=>{{ const f=homeFolderCreate(TV.model, 'My Picks', null); f.order=[{json.dumps(ids['smb3'])}, {json.dumps(ids['sf'])}]; hfSave(); return 1; }})()")
        before = J("TV.model.folders.map(f=>({id:f.id, name:f.name, order:f.order}))")
        ed.js("$('hfRegions').click(); 1")
        s = J("[...document.querySelectorAll('.hf-rlist li')].map(li=>[li.dataset.region, li.querySelector('.tag').textContent])")
        groups = sorted({"usa", "japan"})
        ok("Group by Region first shows the folders it would make, one per region with games", sorted(x[0] for x in s) == groups and len(s) == 2
           and J("TV.model.folders.length") == len(before), s)
        ed.js("$('hfRegGo').click(); 1")
        s = J("homeTopFolders(TV.model).map(f=>({name:f.name, region:f.region||'', order:f.order.slice()}))")
        usa = next((f for f in s if f["region"] == "usa"), None); jp = next((f for f in s if f["region"] == "japan"), None)
        ok("after the choice, the USA and Japan folders hold their games", usa and jp and sorted(usa["order"]) == sorted([ids["smw"], ids["tg"], ids["sf"], ids["smb3"]])
           and sorted(jp["order"]) == sorted([ids["jp"], ids["nesjp"]]), s)
        mine_f = next((f for f in s if f["name"] == "My Picks"), None)
        ok("the folder the person made stays as it was", mine_f and mine_f["region"] == "" and mine_f["order"] == [ids["smb3"], ids["sf"]], s)
        ed.js("$('hfRegions').click(); 1")
        s = J("{states:[...document.querySelectorAll('.hf-rlist li .tag')].map(t=>t.textContent), go:$('hfRegGo').disabled}")
        keep = J("CCSL10N.t('studio.systems.group.state', {state:'keep'})")
        ok("a second preview changes nothing and offers nothing to apply", s["states"] and all(x == keep for x in s["states"]) and s["go"], s)
        ed.js("$('hfRegBack').click(); closeColl(); 1")
        ed.js(f"toggleSel({json.dumps(ids['jp'])}, false); toggleSel({json.dumps(ids['nesjp'])}, false); render(); openFolders(); $('hfRegions').click(); 1")
        s = J("[...document.querySelectorAll('.hf-rlist li')].map(li=>[li.dataset.region, li.querySelector('.tag').textContent])")
        rm = J("CCSL10N.t('studio.systems.group.state', {state:'remove'})")
        ok("a region left without games would lose its folder, shown in the preview first", ["japan", rm] in s, s)
        ed.js("$('hfRegGo').click(); 1")
        s = J("homeTopFolders(TV.model).map(f=>[f.name, f.region||''])")
        ok("after the choice the Japan folder is gone and the others stay", not any(r == "japan" for _, r in s) and any(r == "usa" for _, r in s) and any(n == "My Picks" for n, _ in s), s)
        ok("no page errors", not ed.exceptions, ed.exceptions[:5])
    if a.out: json.dump([{"name": n, "ok": c} for n, c in res], open(a.out, "w", encoding="utf-8"), indent=1)
    failed = [n for n, c in res if not c]; print(f"{len(res) - len(failed)}/{len(res)} passed"); return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
