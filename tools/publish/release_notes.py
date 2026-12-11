"""Release text (a product description, file hashes, build and license information; never a list of changes) and the website's
release information files.

  python release_notes.py --version 0.1.0 --build-info build/release/build-info.json --out NOTES.md
  python release_notes.py --write-streams-json build/site/release-streams.json [--write-release-json build/site/release.json]
                          [--write-workbench-json build/site/workbench-release.json] [--include-prereleases]
      reads this repository's GitHub releases through `gh` once and writes: release-streams.json, the four product/channel streams the
      update checks read (release_streams.py), and the two files earlier releases read, each naming one product's newest release of one
      channel (the preview channel with --include-prereleases, production without); an incomplete lookup writes files that list nothing
"""
from __future__ import annotations
import os, sys, json, argparse, subprocess
HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(REPO, "tools", "companion")); sys.path.insert(0, HERE)
from version import PROTOCOL, RELEASES_REPO
import release_streams as RS
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n   # the release text's words: the message contract (release.release_notes.*)
def T(key: str, **args) -> str: return l10n.T(key, **args)
import re
UTILITY_PREFIX = "CCS-Console-Backup-Restore-Utility-"   # earlier app releases carried the standalone Utility (CCS-Console-Backup-Restore-Utility-<version>.exe)

# Two products share this repository's GitHub releases, which are repository-wide: Classic Cart Studio (tags v<version>, installer
# ClassicCartStudio-Setup-<version>.exe) and CCS Console Workbench (tags workbench-v<version>, file CCS-Console-Workbench-<version>.exe,
# published with "latest" turned off). GitHub's "latest release" is never trusted to be the right product: each feed lists releases and
# takes the published, non-draft one (prereleases require explicit opt-in) with the highest version number whose tag AND installer file
# both belong to that product; a tag in release_streams.EXCLUDED is never taken.
PRODUCTS = {
    "app": {"tag": re.compile(r"^v(\d+\.\d+\.\d+)$"), "asset": re.compile(r"^ClassicCartStudio-Setup-(\d+\.\d+\.\d+)\.exe$", re.I)},
    "workbench": {"tag": re.compile(r"^workbench-v(\d+\.\d+\.\d+)$"), "asset": re.compile(r"^CCS-Console-Workbench-(\d+\.\d+\.\d+)\.exe$", re.I)},
}

def select_release(releases: list, product: str, include_prereleases: bool = False):
    """releases: [{tagName, isDraft, isPrerelease, publishedAt, assets:[{name,...}]}]. The release of this product with the highest version
    number, with its installer asset; (None, None) when there is none. A release whose tag or file names another product is never chosen,
    nor an excluded tag; never decided by publication date."""
    p = PRODUCTS[product]; best = None
    for r in releases or []:
        if r.get("isDraft") or (r.get("isPrerelease") and not include_prereleases): continue
        if (r.get("tagName") or "") in RS.EXCLUDED: continue
        m = p["tag"].match(r.get("tagName") or "")
        if not m: continue
        a = next((x for x in r.get("assets") or [] if (am := p["asset"].match(x.get("name") or "")) and am.group(1) == m.group(1)), None)
        if a is None: continue
        if any(PRODUCTS[o]["asset"].match(x.get("name") or "") for o in PRODUCTS if o != product for x in r.get("assets") or []): continue
        if best is None or RS.version(m.group(1)) > RS.version(p["tag"].match(best[0]["tagName"]).group(1)): best = (r, a)
    return best or (None, None)

def utility_row(bi: dict) -> str:
    u = bi.get("utility") or {}
    return f"| `{u.get('name','')}` | `{u.get('sha256','')}` | {T('release.release_notes.size_bytes', size=u.get('size', 0))} |\n" if u.get("name") else ""

def utility_note(bi: dict) -> str:
    if not (bi.get("utility") or {}).get("name"): return ""
    return T("release.release_notes.utility_note") + "\n\n"

SETUP_ORDER = ("x64", "arm64", "offline")   # the order of the download page: Intel or AMD, Windows 11 on Arm, then the complete offline installer

def setup_rows(bi: dict) -> str:
    """one row per Setup the build recorded (build-info "setups"); an earlier build that recorded only its one installer keeps that one row"""
    setups = bi.get("setups") or {}
    kinds = [k for k in SETUP_ORDER if k in setups] + sorted(k for k in setups if k not in SETUP_ORDER)
    rows = [setups[k] for k in kinds if (setups[k] or {}).get("name")]
    if not rows: rows = [{"name": bi.get("installer", ""), "sha256": bi.get("sha256", ""), "size": bi.get("size", 0)}]
    return "".join(f"| `{r.get('name','')}` | `{r.get('sha256','')}` | {T('release.release_notes.size_bytes', size=int(r.get('size') or 0))} |\n" for r in rows)

def signing_line(bi: dict) -> str:
    """what the build recorded from its own verified signatures (sign_report.py: every file Valid, the expected publisher and an RFC 3161
    timestamp), never assumed from a version or a setting; build-provenance attestations are a separate check and are said separately"""
    if bi.get("signed") is True:
        who = bi.get("publisher")
        return "- " + (T("release.release_notes.signing_signed_by", publisher=who) if who else T("release.release_notes.signing_signed"))
    return "- " + T("release.release_notes.signing_unsigned")

def notes(version: str, bi: dict, preview: bool = False) -> str:
    signed = bi.get("signed") is True   # what the build recorded from its own verified signatures (signing.py), never assumed
    warning = (T("release.release_notes.preview_warning", signed="signed" if signed else "unsigned") + "\n\n") if preview else ""
    return f"""# {T('release.release_notes.title', version=version)}

{warning}

{T('release.release_notes.description')}

## {T('release.release_notes.files_heading')}

| {T('release.release_notes.col_file')} | SHA-256 | {T('release.release_notes.col_size')} |
|---|---|---|
{setup_rows(bi)}{utility_row(bi)}
{utility_note(bi)}{T('release.release_notes.sums_line')}

```powershell
Get-FileHash -Algorithm SHA256 "$env:USERPROFILE\\Downloads\\{bi.get('installer','')}"
```

## {T('release.release_notes.build_heading')}

- {T('release.release_notes.source_revision', revision=bi.get('source_revision',''))}
- {T('release.release_notes.built_by', url=bi.get('workflow_run',''))}
- {T('release.release_notes.built_at', built=bi.get('built',''))}
- {T('release.release_notes.protocol', protocol=PROTOCOL)}
{signing_line(bi)}

## {T('release.release_notes.install_heading')}

{T('release.release_notes.install_text')}

## {T('release.release_notes.source_heading')}

{T('release.release_notes.source_text')}

{T('release.release_notes.source_gap')}
"""

def _gh(*args, timeout=60):
    return subprocess.run(["gh", *args], capture_output=True, text=True, encoding="utf-8", timeout=timeout)

def _releases(include_prereleases: bool = True) -> list:
    """every published release with its files (drafts are left out); raises when GitHub cannot be read"""
    out = _gh("release", "list", "--repo", RELEASES_REPO, "--limit", "100", "--json", "tagName,isDraft,isPrerelease,publishedAt")
    if out.returncode != 0: raise RuntimeError("gh release list failed")
    full = []
    for r in json.loads(out.stdout):
        if r.get("isDraft") or (r.get("isPrerelease") and not include_prereleases): continue
        v = _gh("release", "view", r["tagName"], "--repo", RELEASES_REPO, "--json", "tagName,publishedAt,url,assets,isDraft,isPrerelease")
        if v.returncode != 0: raise RuntimeError("gh release view failed for " + r["tagName"])
        full.append(json.loads(v.stdout))
    return full

def _download_text(r: dict, name: str) -> str:
    t = _gh("release", "download", r["tagName"], "--repo", RELEASES_REPO, "--pattern", name, "--output", "-")
    if t.returncode != 0: raise RuntimeError(f"{name} of {r['tagName']} could not be read")
    return t.stdout

def _meta(r: dict, name: str):
    return json.loads(_download_text(r, name).lstrip("\ufeff"))   # build-info.json: written by PowerShell (a byte-order mark, if any, is ignored)

def _sums(r: dict):
    return _download_text(r, "SHA256SUMS.txt") if any((a.get("name") or "").upper().startswith("SHA256SUMS") for a in r.get("assets") or []) else None

def streams_json() -> dict:
    import datetime
    now = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    try: rels = _releases(True)
    except Exception as e:
        return {"schema": RS.SCHEMA, "generated": now, "repository": RS.REPO, "download_page": RS.DOWNLOAD_PAGE, "complete": False, "note": f"release lookup unavailable ({type(e).__name__})", "excluded": [], "streams": []}
    return RS.build(rels, _meta, _sums, now)

def latest_release_json(product: str = "app", include_prereleases: bool = False, doc: dict | None = None) -> dict:
    """the earlier releases' feed (release.json, workbench-release.json): this product's newest release of the preview channel (with
    include_prereleases) or of the production channel, from the release streams"""
    try:
        return RS.legacy_json(doc if doc is not None else streams_json(), product, "preview" if include_prereleases else "production", PROTOCOL, UTILITY_PREFIX)
    except Exception as e:
        return {"version": None, "note": f"release lookup unavailable ({type(e).__name__})"}

def _write(path: str, j: dict, label: str):
    with open(path, "w", encoding="utf-8", newline="\n") as f: json.dump(j, f, indent=1)   # the same bytes on any build machine
    print(label + ":", json.dumps(j)[:200])

def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--version"); ap.add_argument("--build-info"); ap.add_argument("--out"); ap.add_argument("--write-release-json"); ap.add_argument("--write-workbench-json"); ap.add_argument("--write-streams-json"); ap.add_argument("--include-prereleases", action="store_true"); ap.add_argument("--preview", action="store_true"); a = ap.parse_args()
    if a.write_release_json or a.write_workbench_json or a.write_streams_json:
        doc = streams_json()   # GitHub is read once for all three files
        if a.write_streams_json: _write(a.write_streams_json, doc, "release-streams.json" + ("" if doc.get("complete") else " (INCOMPLETE: lists nothing)"))
        if a.write_release_json: _write(a.write_release_json, latest_release_json("app", a.include_prereleases, doc), "release.json")
        # CCS Console Workbench's own feed (workbench-release.json): never read by the app's update or download code
        if a.write_workbench_json: _write(a.write_workbench_json, latest_release_json("workbench", a.include_prereleases, doc), "workbench-release.json")
        return
    bi = json.load(open(a.build_info, encoding="utf-8-sig")) if a.build_info and os.path.exists(a.build_info) else {}
    txt = notes(a.version or bi.get("version", ""), bi, a.preview)
    if a.out: open(a.out, "w", encoding="utf-8").write(txt); print("wrote", a.out)
    else: print(txt)

if __name__ == "__main__":
    main()
