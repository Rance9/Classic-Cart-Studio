r"""The Rance9 logo at the lower left of every page of the Windows setup: drawn here, in code, from the logo file rance9.com itself serves
(https://rance9.com/assets/icons/favicon.svg, kept unchanged beside the pictures as assets/installer/rance9-mark.svg): the cream rounded
square, the dark serif R and the teal rule under it, in the file's own colors and proportions. Nothing is redrawn by hand or loaded from the
network when the setup runs. Written at every display scale the setup chooses from, so it is sharp at 100 % to 250 %:
  rance9-logo-<pct>.png   SIZE x SIZE at 100 % (scaled with the display), transparent outside the logo's rounded corners
The SVG holds only what this reads: one rounded rectangle, one path of straight lines and quadratic curves (M, L, Q, Z; its two parts filled
even-odd, so the R's counter stays open) and one plain rectangle. Any other content stops the drawing, so a changed logo file is never
drawn wrong without notice.
  python tools/publish/make_setup_logo.py       (needs Pillow; writes tools/publish/assets/installer/rance9-logo-*.png)
The Rance9 logo is Rance9 LLC's (see THIRD_PARTY_NOTICES.md); this script is part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import os, re, xml.etree.ElementTree as ET
from PIL import Image, ImageChops, ImageDraw
HERE = os.path.dirname(os.path.abspath(__file__)); OUT = os.path.join(HERE, "assets", "installer"); SVG = os.path.join(OUT, "rance9-mark.svg")
SCALES = (100, 125, 150, 175, 200, 250)
SIZE = 24   # the logo's side at 100 % (installer.iss LOGO_SIZE: keep the two equal)
SS = 16     # drawn this many times larger and reduced, so its curves and edges are smooth at every size
NS = "{http://www.w3.org/2000/svg}"

def color(s: str):
    if not re.fullmatch(r"#[0-9A-Fa-f]{6}", s): raise SystemExit(f"rance9-mark.svg: unexpected color {s!r}")
    return tuple(int(s[i:i + 2], 16) for i in (1, 3, 5)) + (255,)

def subpaths(d: str, k: float):   # the path's parts as point lists (k: pixels per SVG unit); curves flattened finely
    toks = re.findall(r"[MLQZ]|-?\d+(?:\.\d+)?", d); rest = re.sub(r"[MLQZ]|-?\d+(?:\.\d+)?|[\s,]", "", d)
    if rest: raise SystemExit(f"rance9-mark.svg: the path holds something this does not draw: {rest[:20]!r}")
    parts, cur, pos, i = [], [], (0.0, 0.0), 0
    def num(j): return float(toks[j]) * k
    while i < len(toks):
        c = toks[i]
        if c == "M":
            if cur: parts.append(cur)
            pos = (num(i + 1), num(i + 2)); cur = [pos]; i += 3
        elif c == "L": pos = (num(i + 1), num(i + 2)); cur.append(pos); i += 3
        elif c == "Q":
            (x0, y0), (cx, cy), (x1, y1) = pos, (num(i + 1), num(i + 2)), (num(i + 3), num(i + 4))
            for n in range(1, 25):
                t = n / 24; u = 1 - t
                cur.append((u * u * x0 + 2 * u * t * cx + t * t * x1, u * u * y0 + 2 * u * t * cy + t * t * y1))
            pos = (x1, y1); i += 5
        elif c == "Z":
            if cur: parts.append(cur)
            cur = []; i += 1
        else: raise SystemExit(f"rance9-mark.svg: unexpected path data {c!r}")
    if cur: parts.append(cur)
    return parts

def logo(px: int) -> Image.Image:
    root = ET.parse(SVG).getroot()
    if root.tag != NS + "svg" or root.get("viewBox") != "0 0 64 64": raise SystemExit("rance9-mark.svg: not the expected 64 x 64 logo")
    kids = list(root)
    if [c.tag for c in kids] != [NS + "rect", NS + "path", NS + "rect"]: raise SystemExit("rance9-mark.svg: not the expected three shapes")
    big = px * SS; k = big / 64; img = Image.new("RGBA", (big, big), (0, 0, 0, 0)); d = ImageDraw.Draw(img)
    back, path, rule = kids
    if any(back.get(a, "0") not in ("0",) for a in ("x", "y")) or back.get("width") != "64" or back.get("height") != "64": raise SystemExit("rance9-mark.svg: the background is not the whole square")
    d.rounded_rectangle((0, 0, big - 1, big - 1), radius=float(back.get("rx", "0")) * k, fill=color(back.get("fill")))
    mask = Image.new("1", (big, big), 0)
    for part in subpaths(path.get("d"), k):   # even-odd: each part flips what it covers
        m = Image.new("1", (big, big), 0); ImageDraw.Draw(m).polygon(part, fill=1); mask = ImageChops.logical_xor(mask, m)
    img.paste(Image.new("RGBA", (big, big), color(path.get("fill"))), (0, 0), mask)
    x, y, w, h = (float(rule.get(a)) * k for a in ("x", "y", "width", "height"))
    d.rectangle((x, y, x + w - 1, y + h - 1), fill=color(rule.get("fill")))
    # reduced with the color weighted by its coverage, so the transparent corners leave no dark fringe on the setup's dark background
    r, g, b, a = img.split(); pre = Image.merge("RGBA", (ImageChops.multiply(r, a), ImageChops.multiply(g, a), ImageChops.multiply(b, a), a))
    small = pre.resize((px, px), Image.BOX); out = Image.new("RGBA", (px, px))
    for yy in range(px):
        for xx in range(px):
            R, G, B, A = small.getpixel((xx, yy))
            out.putpixel((xx, yy), (0, 0, 0, 0) if A == 0 else (min(255, round(R * 255 / A)), min(255, round(G * 255 / A)), min(255, round(B * 255 / A)), A))
    return out

if __name__ == "__main__":
    for pct in SCALES:
        px = (SIZE * pct + 50) // 100; p = os.path.join(OUT, f"rance9-logo-{pct}.png"); logo(px).save(p, optimize=True)
        print(f"{os.path.basename(p)}: {px} x {px}, {os.path.getsize(p)} bytes")
