"""One shared rule that sorts a game version's regions into a region group, for every game system (NES and SNES).

A version's regions are the region names its reference record gives (No-Intro, TOSEC or libretro-database), for example ["USA"],
["USA", "Europe"] or ["Japan"]; they are never guessed from anything else. region_group(regions) sorts that list into one of
REGION_GROUPS:

  "usa"       North American releases: USA and Canada
  "europe"    Europe and the European countries a reference names on their own (Germany, France, Spain, Italy, the Netherlands,
              Sweden, Scandinavia, the United Kingdom and the other countries in EUROPE)
  "japan"     Japan
  "world"     a version the reference marks World (one release for every region); World decides the group whatever else is listed
  "other"     every other region (Asia, Korea, China, Taiwan, Hong Kong, Brazil, Australia, Russia, Peru and any name not listed here)
  "multiple"  regions from more than one of the groups above, for example ["USA", "Europe"] or ["Japan", "Korea"]
  "unknown"   no region at all, or only "Unknown"

"Unknown" next to a known region is ignored (["Asia", "Unknown"] is "other"). Region names are compared exactly as the references
write them; a list may also be given as one comma- or slash-separated string ("USA, Europe", "Japan / USA").
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations

REGION_GROUPS = ("usa", "europe", "japan", "world", "multiple", "other", "unknown")
USA = frozenset({"USA", "Canada"})
EUROPE = frozenset({"Europe", "Germany", "France", "Spain", "Italy", "Netherlands", "Sweden", "Scandinavia", "United Kingdom", "Denmark",
                    "Finland", "Norway", "Poland", "Portugal", "Greece", "Austria", "Switzerland", "Belgium", "Ireland"})
JAPAN = frozenset({"Japan"})


def split_regions(regions) -> list[str]:
    """a region list as a list of names: a list or tuple is kept in order; a string is split on commas and slashes"""
    if regions is None: return []
    if isinstance(regions, str):
        return [p.strip() for p in regions.replace("/", ",").split(",") if p.strip()]
    return [str(r).strip() for r in regions if str(r).strip()]


def bucket(region: str) -> str:
    """the group of one region name ("unknown" for "Unknown")"""
    if region == "Unknown": return "unknown"
    if region == "World": return "world"
    if region in USA: return "usa"
    if region in EUROPE: return "europe"
    if region in JAPAN: return "japan"
    return "other"


def region_group(regions) -> str:
    """the region group of a version's regions (see the module description): one of REGION_GROUPS"""
    names = split_regions(regions)
    groups = {bucket(r) for r in names} - {"unknown"}
    if not groups: return "unknown"
    if "world" in groups: return "world"
    if len(groups) == 1: return next(iter(groups))
    return "multiple"
