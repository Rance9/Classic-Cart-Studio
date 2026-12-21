"""Checks of the SNES game catalog data (site-data/snes and its covers in site-data/art), of the region groups (regions.py) and of
the catalog builder (snes_catalog.py) on small made-up inputs. Offline: reads only committed files and bytes made up here.
  python test_snes_catalog.py      Exit 0 = PASS."""
from __future__ import annotations
import csv, hashlib, io, json, os, re, sys, tempfile, unittest, zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
SITE = os.path.join(ROOT, "site-data")
SNES = os.path.join(SITE, "snes")
sys.path.insert(0, HERE)
import regions   # noqa: E402
import snes_catalog   # noqa: E402

HEX16 = re.compile(r"^[0-9a-f]{16}$")
KINDS = set(snes_catalog.KINDS)
REFERENCES = {"No-Intro", "TOSEC", "libretro"}


def load(*parts):
    with open(os.path.join(*parts), encoding="utf-8") as f: return json.load(f)


def save(path, data):
    with open(path, "wb") as f: f.write(data.encode("utf-8") if isinstance(data, str) else data)


class Data(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lib = load(SNES, "library.json"); cls.cat = load(SNES, "catalog.json"); cls.art = load(SNES, "art-index.json")
        cls.versions = {v["id"]: v for v in cls.lib["versions"]}; cls.titles = {t["id"]: t for t in cls.lib["titles"]}

    def test_files_are_sorted_compact_json(self):
        for name in ("library.json", "catalog.json", "art-index.json"):
            with open(os.path.join(SNES, name), "rb") as f: raw = f.read()
            again = (json.dumps(json.loads(raw), ensure_ascii=False, sort_keys=True, separators=(",", ":")) + "\n").encode("utf-8")
            self.assertEqual(raw, again, f"{name} is not written as sorted compact JSON")

    def test_version_ids(self):
        ids = [v["id"] for v in self.lib["versions"]]
        self.assertEqual(len(ids), len(set(ids)), "version ids repeat")
        for v in self.lib["versions"]:
            self.assertRegex(v["id"], HEX16)
            self.assertRegex(v["sha1"], r"^[0-9a-f]{40}$")
            self.assertEqual(v["id"], v["sha1"][:16], v["name"])
            self.assertRegex(v["crc32"], r"^[0-9A-F]{8}$")
            self.assertRegex(v["md5"], r"^[0-9a-f]{32}$")
        self.assertEqual(len({v["sha1"] for v in self.lib["versions"]}), len(ids), "one SHA-1 is two versions")

    def test_version_fields(self):
        need = {"id": str, "sha1": str, "crc32": str, "md5": str, "size": int, "name": str, "title_id": str, "title": str, "regions": list,
                "region_group": str, "rev": str, "flags": list, "kind": str, "licensed": str, "identity": str, "reference": str, "year": str,
                "genre": str, "publisher": str, "developer": str, "players": str, "art": str, "curated": bool, "system": str}
        for v in self.lib["versions"]:
            for k, t in need.items(): self.assertIsInstance(v.get(k), t, f"{v['name']}: {k}")
            self.assertEqual(v["system"], "snes"); self.assertEqual(v["identity"], "verified")
            self.assertIn(v["kind"], KINDS); self.assertIn(v["reference"], REFERENCES)
            self.assertIn(v["licensed"], ("licensed", "unlicensed"))
            self.assertGreater(v["size"], 0); self.assertTrue(v["name"] and v["title"])
            if v["year"]: self.assertRegex(v["year"], r"^\d{4}$")
            if v["players"]: self.assertRegex(v["players"], r"^\d+$")
            if "chip" in v: self.assertTrue(v["chip"])

    def test_region_groups(self):
        for v in self.lib["versions"]:
            self.assertIn(v["region_group"], regions.REGION_GROUPS)
            self.assertEqual(v["region_group"], regions.region_group(v["regions"]), v["name"])
        for r in self.cat["games"]:
            self.assertIn(r["region_group"], regions.REGION_GROUPS)
            self.assertEqual(r["region_group"], regions.region_group(r["regions"]), r["nointro_name"])

    def test_titles(self):
        ids = [t["id"] for t in self.lib["titles"]]
        self.assertEqual(len(ids), len(set(ids)), "title ids repeat")
        seen = set()
        for t in self.lib["titles"]:
            self.assertRegex(t["id"], r"^ts_[0-9a-f]{12}$"); self.assertEqual(t["system"], "snes")
            self.assertIn(t["recommended"], t["versions"])
            for vid in t["versions"]:
                self.assertIn(vid, self.versions); self.assertEqual(self.versions[vid]["title_id"], t["id"]); seen.add(vid)
            self.assertEqual(sum(1 for vid in t["versions"] if self.versions[vid]["recommended"]), 1, t["title"])
            self.assertEqual(t["curated"], any(self.versions[vid]["curated"] for vid in t["versions"]))
        self.assertEqual(seen, set(self.versions), "a version belongs to no title, or to two")
        self.assertEqual(sum(len(t["versions"]) for t in self.lib["titles"]), len(self.versions))

    def test_counts(self):
        c = self.lib["counts"]
        self.assertEqual(c["versions"], len(self.versions)); self.assertEqual(c["titles"], len(self.titles))
        self.assertEqual(c["curated_titles"], len(self.cat["games"])); self.assertEqual(c["curated_titles"] + c["extended_titles"], c["titles"])
        self.assertEqual(sum(c["versions_by_kind"].values()), len(self.versions))
        self.assertEqual(sum(c["versions_by_region_group"].values()), len(self.versions))

    def test_no_nes_collision(self):
        nes = {g["game_id"] for g in load(SITE, "catalog.json")["games"]}
        nlib = load(SITE, "library.json")
        nes |= {v["id"] for v in nlib["versions"]}
        self.assertFalse(nes & set(self.versions), "an SNES version id equals an NES id")
        self.assertFalse({t["id"] for t in nlib["titles"]} & set(self.titles), "an SNES title id equals an NES title id")

    def test_catalog_rows(self):
        need = ("game_id", "system", "display_title", "nointro_name", "regions", "region_group", "rev", "publisher", "developer", "year",
                "genre", "players", "licensed", "kind", "identity_verification", "reference", "payload_sha1", "payload_crc32",
                "payload_size", "recommended_reason", "group_id", "group_size", "alternates", "art", "art_source", "input_primary")
        rows = self.cat["games"]
        self.assertEqual(len({r["game_id"] for r in rows}), len(rows), "a curated version is two rows")
        self.assertEqual(len({r["group_id"] for r in rows}), len(rows), "a title is two rows")
        for r in rows:
            for k in need: self.assertIn(k, r, f"{r.get('nointro_name')}: {k}")
            v = self.versions.get(r["game_id"]); self.assertIsNotNone(v, r["nointro_name"])
            self.assertEqual(r["system"], "snes"); self.assertEqual(r["input_primary"], "snes-controller")
            self.assertTrue(v["curated"] and v["recommended"])
            self.assertEqual((r["payload_sha1"], r["payload_crc32"], r["payload_size"]), (v["sha1"], v["crc32"], v["size"]))
            self.assertEqual((r["nointro_name"], r["kind"], r["reference"], r["licensed"]), (v["name"], v["kind"], v["reference"], v["licensed"]))
            self.assertEqual(r["regions"], ",".join(v["regions"]))
            self.assertEqual(r["reference"], "No-Intro"); self.assertIn(r["kind"], snes_catalog.CURATED_KINDS)
            self.assertEqual(r["group_size"], 1 + (len(r["alternates"].split(" | ")) if r["alternates"] else 0))
            self.assertIn(r["art_source"], ("", "composite", "composite-equivalent"))
            self.assertEqual(bool(r["art"]), bool(r["art_source"]))
        self.assertEqual({r["game_id"] for r in rows}, {v["id"] for v in self.versions.values() if v["curated"]})

    def test_covers(self):
        """every cover path exists and is the file the index describes; a version shows only its own image (or a byte-identical one);
        a borrowed cover is another version of the same title with the same region group and kind"""
        owner = {}
        for key, img in self.art["images"].items():
            p = os.path.join(SITE, *img["file"].split("/"))
            with open(p, "rb") as f: b = f.read()
            self.assertEqual(b[:3], b"\xff\xd8\xff", img["file"]); self.assertEqual(len(b), img["bytes"])
            self.assertEqual(hashlib.sha256(b).hexdigest(), img["sha256"])
            self.assertLessEqual(img["width"], snes_catalog.ART_WIDTH)
            for vid in img["versions"]: owner[vid] = img["file"]
        for v in self.versions.values():
            if v["art"]: self.assertEqual(v["art"], owner.get(v["id"]), v["name"])
            else: self.assertNotIn(v["id"], owner)
        for t in self.lib["titles"]:
            if not t["art"]: continue
            rec = self.versions[t["recommended"]]
            if rec["art"]: self.assertEqual(t["art"], rec["art"]); continue
            donors = [self.versions[vid] for vid in t["versions"] if self.versions[vid]["art"] == t["art"]]
            self.assertTrue(any(d["region_group"] == rec["region_group"] and d["kind"] == rec["kind"] for d in donors), t["title"])
        for r in self.cat["games"]:
            t = self.titles[self.versions[r["game_id"]]["title_id"]]
            self.assertEqual(r["art"], t["art"])
            self.assertEqual(r["art_source"], "" if not r["art"] else ("composite" if self.versions[r["game_id"]]["art"] else "composite-equivalent"))

    def test_no_rom_sized_or_binary_files(self):
        for base, _dirs, files in os.walk(SNES):
            for n in files:
                p = os.path.join(base, n)
                self.assertTrue(n.endswith(".json"), f"{p} is not a data file")
                with open(p, "rb") as f: json.loads(f.read().decode("utf-8"))
        names = {os.path.basename(i["file"]) for i in self.art["images"].values()}
        for n in names: self.assertTrue(n.endswith(".jpg"))

    def test_no_private_paths(self):
        bad = re.compile(r"(?<![A-Za-z0-9])[A-Za-z]:[\\/]|\\\\[A-Za-z0-9]|/Users/|/home/")
        for n in ("library.json", "catalog.json", "art-index.json"):
            with open(os.path.join(SNES, n), encoding="utf-8") as f: txt = f.read()
            self.assertIsNone(bad.search(txt), f"{n} names a local path: {bad.search(txt) and bad.search(txt).group(0)}")
        with open(os.path.join(SNES, "art-index.json"), encoding="utf-8") as f: txt = f.read()
        self.assertNotIn("Artwork/", txt); self.assertNotIn(".png", txt)

    def test_sources(self):
        ids = {s["id"] for s in self.lib["source"]}
        self.assertTrue({"no-intro", "tosec", "libretro-dats"} <= ids)
        for s in self.lib["source"]:
            if "repo" in s:
                self.assertEqual(s["repo"], "https://github.com/libretro/libretro-database"); self.assertRegex(s["git_blob"], r"^[0-9a-f]{40}$")
                if "commit" in s:
                    self.assertRegex(s["commit"], r"^[0-9a-f]{40}$"); self.assertIn(s["commit"], s["url"])
        self.assertEqual(self.lib["source"], self.cat["source"])


class RegionGroups(unittest.TestCase):
    def test_nes_samples(self):
        cases = {("USA",): "usa", ("USA", "Europe"): "multiple", ("Japan", "USA"): "multiple", ("Europe",): "europe", ("Japan",): "japan",
                 ("World",): "world", ("USA", "World"): "world", ("Asia", "Unknown"): "other", ("Unknown",): "unknown", (): "unknown",
                 ("Germany",): "europe", ("Canada",): "usa", ("Korea",): "other", ("USA", "Canada"): "usa", ("Japan", "Korea"): "multiple",
                 ("Russia",): "other", ("Germany", "France"): "europe"}
        for k, want in cases.items(): self.assertEqual(regions.region_group(list(k)), want, k)

    def test_snes_samples(self):
        for k, want in {"USA, Europe": "multiple", "Japan / USA": "multiple", "Peru": "other", "Brazil": "other", "World": "world",
                        "": "unknown", "Australia": "other", "Hong Kong": "other"}.items():
            self.assertEqual(regions.region_group(k), want, k)
        self.assertEqual(regions.region_group(None), "unknown")

    def test_every_nes_version(self):
        lib = load(SITE, "library.json")
        for v in lib["versions"]: self.assertIn(regions.region_group(v["regions"]), regions.REGION_GROUPS)
        self.assertEqual(regions.region_group(["USA"]), "usa")


# ------------------------------------------------------------------ the builder on made-up inputs
def fake_rom(seed: str, size: int) -> bytes:
    """bytes made up for the test (no game): a repeating hash of the seed"""
    out = b""; h = seed.encode()
    while len(out) < size: h = hashlib.sha256(h).digest(); out += h
    return out[:size]


def dat_record(name: str, rom: str, data: bytes, **fields) -> str:
    import zlib
    extra = "".join(f'\t{k} "{v}"\n' for k, v in fields.items())
    return (f'game (\n\tname "{name}"\n{extra}\trom ( name "{rom}" size {len(data)} crc {zlib.crc32(data) & 0xffffffff:08X} '
            f'md5 {hashlib.md5(data).hexdigest().upper()} sha1 {hashlib.sha1(data).hexdigest().upper()} )\n)\n')


HEAD = 'clrmamepro (\n\tname "Nintendo - Super Nintendo Entertainment System"\n\tversion "2026.01.02"\n)\n\n'


class Builder(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(); d = self.tmp.name
        self.roms = {k: fake_rom(k, 4096) for k in ("alpha-us", "alpha-eu", "alpha-jp", "beta-proto", "gamma-unl", "alpha-us-rev1", "delta",
                                                    "eps-ca", "eps-us")}
        r = self.roms
        ni = HEAD + "".join([
            dat_record("Alpha Quest (USA)", "Alpha Quest (USA).sfc", r["alpha-us"], region="USA"),
            dat_record("Alpha Quest (USA) (Rev 1)", "Alpha Quest (USA) (Rev 1).sfc", r["alpha-us-rev1"], region="USA"),
            dat_record("Alpha Quest (Europe)", "Alpha Quest (Europe).sfc", r["alpha-eu"], region="Europe"),
            dat_record("Alpha Quest (Japan)", "Alpha Quest (Japan).sfc", r["alpha-jp"], region="Japan"),
            dat_record("Beta Racer (USA) (Proto)", "Beta Racer (USA) (Proto).sfc", r["beta-proto"], region="USA"),
            dat_record("Gamma Puzzle (World) (Aftermarket) (Unl)", "Gamma Puzzle (World) (Aftermarket) (Unl).sfc", r["gamma-unl"], region="World"),
            dat_record("Epsilon Golf (Canada) (Fr)", "Epsilon Golf (Canada) (Fr).sfc", r["eps-ca"], region="Canada"),
            dat_record("Epsilon Golf (USA)", "Epsilon Golf (USA).sfc", r["eps-us"], region="USA"),
            dat_record("DSP1 (World) (Enhancement Chip)", "DSP1 (World) (Enhancement Chip).bin", fake_rom("chip", 64), region="World")])
        tosec = HEAD + "".join([
            dat_record("Alpha Quest (USA)", "Alpha Quest (1993)(Maker)(US).bin", r["alpha-us"], region="USA"),
            dat_record("Alpha Quest (USA)", "Alpha Quest (1993)(Maker)(US)[h Someone].bin", fake_rom("hack", 4096), region="USA"),
            dat_record("Delta (Japan)", "Delta Force (1994)(Maker)(JP)[tr en].bin", r["delta"], region="Japan")])
        lr = HEAD + dat_record("Alpha Quest (Japan) [T-En by Someone v1.0]", "Alpha Quest (Japan) [T-En by Someone v1.0].sfc", fake_rom("tr", 4096),
                               region="Japan")
        self.paths = {}
        for k, t in (("ni", ni), ("tosec", tosec), ("lr", lr)):
            p = os.path.join(d, k + ".dat"); save(p, t); self.paths[k] = p
        meta = os.path.join(d, "metadat"); os.makedirs(os.path.join(meta, "genre")); os.makedirs(os.path.join(meta, "releaseyear"))
        import zlib
        crc = f"{zlib.crc32(r['alpha-us']) & 0xffffffff:08X}"
        save(os.path.join(meta, "genre", snes_catalog.SYSTEM_DAT),
            f'game (\n\tcomment "Alpha Quest (USA)"\n\tgenre "Action / Shooter"\n\trom ( crc {crc} )\n)\n')
        save(os.path.join(meta, "releaseyear", snes_catalog.SYSTEM_DAT),
            f'game (\n\tcomment "Alpha Quest (USA)"\n\treleaseyear 1993\n\trom ( crc {crc} )\n)\n')
        self.meta = meta
        # an archive with images; the file names and labels say nothing true about the games (the content decides)
        from PIL import Image
        def png(color, size=(800, 600)):
            b = io.BytesIO(); Image.new("RGBA", size, color).save(b, "PNG"); return b.getvalue()
        z = os.path.join(d, "art.zip")
        with zipfile.ZipFile(z, "w") as zf:
            zf.writestr("ROMs/a/Something Else (USA).sfc", r["alpha-eu"])                       # really Alpha Quest (Europe)
            zf.writestr("ROMs/a/Delta (copier).smc", b"\0" * 512 + r["delta"])                   # a 512-byte copier prefix
            zf.writestr("ROMs/a/Unknown (USA).sfc", fake_rom("nobody", 4096))                    # matches no reference
            zf.writestr("Artwork/one.png", png((200, 0, 0, 255))); zf.writestr("Artwork/two.png", png((0, 200, 0, 128), (640, 640)))
            zf.writestr("Artwork/three.png", png((0, 0, 200, 255)))
            rows = [{"output": "Artwork/one.png", "associated_roms": "ROMs/a/Something Else (USA).sfc", "association_types": "image",
                     "width": "800", "height": "600", "sha256": "1"},
                    {"output": "Artwork/two.png", "associated_roms": "ROMs/a/Delta (copier).smc", "association_types": "image",
                     "width": "640", "height": "640", "sha256": "2"},
                    {"output": "Artwork/three.png", "associated_roms": "ROMs/a/Unknown (USA).sfc", "association_types": "image",
                     "width": "800", "height": "600", "sha256": "3"}]
            s = io.StringIO(); w = csv.DictWriter(s, fieldnames=list(rows[0])); w.writeheader(); w.writerows(rows)
            zf.writestr("ARTWORK-MANIFEST.csv", s.getvalue())
        self.zip = z; self.out = os.path.join(d, "out"); os.makedirs(self.out)

    def tearDown(self): self.tmp.cleanup()

    def run_build(self, *extra):
        argv = ["--no-intro", self.paths["ni"], "--tosec", self.paths["tosec"], "--libretro-dats", self.paths["lr"], "--metadat", self.meta,
                "--libretro-commit", "0" * 40, "--art-zip", self.zip, "--out", self.out, *extra]
        import contextlib
        with contextlib.redirect_stdout(io.StringIO()): return snes_catalog.main(argv)

    def test_build(self):
        self.assertEqual(self.run_build(), 0)
        lib = load(self.out, "snes", "library.json"); cat = load(self.out, "snes", "catalog.json")
        V = {v["name"]: v for v in lib["versions"]}
        self.assertNotIn("DSP1 (World) (Enhancement Chip)", V)                                  # not a game
        self.assertEqual(V["Alpha Quest (USA)"]["reference"], "No-Intro")                         # the TOSEC copy is the same version
        self.assertEqual(lib["counts"]["versions"], 11)
        self.assertEqual(V["Alpha Quest (1993)(Maker)(US)[h Someone]"]["kind"], "hack")
        self.assertEqual(V["Delta Force (1994)(Maker)(JP)[tr en]"]["kind"], "translation")
        self.assertEqual(V["Alpha Quest (Japan) [T-En by Someone v1.0]"]["kind"], "translation")
        self.assertEqual(V["Beta Racer (USA) (Proto)"]["kind"], "proto")
        self.assertEqual((V["Gamma Puzzle (World) (Aftermarket) (Unl)"]["kind"], V["Gamma Puzzle (World) (Aftermarket) (Unl)"]["licensed"]),
                         ("aftermarket", "unlicensed"))
        alpha = {V[n]["title_id"] for n in V if n.startswith("Alpha Quest")}
        self.assertEqual(len(alpha), 1, "a TOSEC or libretro version of the title is in its title")
        rows = {r["display_title"]: r for r in cat["games"]}
        self.assertEqual(sorted(rows), ["Alpha Quest", "Epsilon Golf", "Gamma Puzzle"])          # protos and TOSEC-only titles stay out
        self.assertEqual(rows["Epsilon Golf"]["nointro_name"], "Epsilon Golf (USA)", "a USA release comes before a Canada-only one")
        self.assertEqual(rows["Epsilon Golf"]["alternates"], "Epsilon Golf (Canada) (Fr)")
        self.assertEqual(V["Epsilon Golf (Canada) (Fr)"]["region_group"], "usa"); self.assertEqual(V["Epsilon Golf (Canada) (Fr)"]["flags"], [])
        a = rows["Alpha Quest"]
        self.assertEqual(a["nointro_name"], "Alpha Quest (USA) (Rev 1)"); self.assertEqual(a["recommended_reason"], "latest verified USA revision")
        self.assertEqual(a["group_size"], 4)
        self.assertEqual(V["Alpha Quest (USA)"]["genre"], "Action, Shooter"); self.assertEqual(V["Alpha Quest (USA)"]["year"], "1993")
        self.assertEqual(V["Alpha Quest (USA) (Rev 1)"]["year"], "", "a fact is not given to a version the metadata does not name")
        # covers: by content; the European version's image is not lent to the USA row, the unknown file's image is not used
        self.assertTrue(V["Alpha Quest (Europe)"]["art"]); self.assertEqual(a["art"], ""); self.assertEqual(a["art_source"], "")
        self.assertTrue(V["Delta Force (1994)(Maker)(JP)[tr en]"]["art"])
        idx = load(self.out, "snes", "art-index.json")["images"]
        self.assertEqual(len(idx), 2)
        self.assertEqual(sorted((i["width"], i["height"]) for i in idx.values()), [(480, 360), (480, 480)])
        for i in idx.values(): self.assertTrue(os.path.isfile(os.path.join(self.out, *i["file"].split("/"))))
        self.assertEqual(self.run_build("--check"), 0, "a second build gives the same bytes")

    def test_curated_row_borrows_same_region_cover(self):
        # the Rev 1 USA version is recommended; an image of the first USA version may stand for it (same region group and kind)
        with zipfile.ZipFile(self.zip, "a") as zf:
            zf.writestr("ROMs/b/x.sfc", self.roms["alpha-us"])
            from PIL import Image
            b = io.BytesIO(); Image.new("RGB", (800, 600), (9, 9, 9)).save(b, "PNG"); zf.writestr("Artwork/four.png", b.getvalue())
            man = zf.read("ARTWORK-MANIFEST.csv").decode() + "Artwork/four.png,ROMs/b/x.sfc,image,800,600,4\r\n"
        # rewrite the archive with the longer list (a zip member cannot be replaced in place)
        with zipfile.ZipFile(self.zip) as zf: items = {n: zf.read(n) for n in zf.namelist() if n != "ARTWORK-MANIFEST.csv"}
        with zipfile.ZipFile(self.zip, "w") as zf:
            for n, b in items.items(): zf.writestr(n, b)
            zf.writestr("ARTWORK-MANIFEST.csv", man)
        self.assertEqual(self.run_build(), 0)
        row = {r["display_title"]: r for r in load(self.out, "snes", "catalog.json")["games"]}["Alpha Quest"]
        self.assertEqual(row["art_source"], "composite-equivalent"); self.assertTrue(row["art"])

    def test_refuses_to_replace_other_files(self):
        os.makedirs(os.path.join(self.out, "art"))
        eu = hashlib.sha1(self.roms["alpha-eu"]).hexdigest()[:16]
        save(os.path.join(self.out, "art", eu + ".jpg"), b"not ours")
        with self.assertRaises(SystemExit): self.run_build()


if __name__ == "__main__":
    unittest.main(verbosity=1)
