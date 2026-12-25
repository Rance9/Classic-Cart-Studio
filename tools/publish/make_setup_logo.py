r"""The Rance9 game publisher wordmark at the lower left of every page of the Windows setup, written at every display scale the setup chooses
from, so it is sharp at 100 % to 250 %:
  rance9-logo-<pct>.png   LOGO_W x LOGO_H at 100 % (scaled with the display): the whole wordmark at its own proportions, centered, with
                          transparent space around it
The source is Rance9 LLC's official wordmark, kept unchanged beside the pictures as assets/installer/rance9-wordmark.png. This checks that
file's SHA-256 and size first, so a changed file is never drawn without notice, then reduces only the part that holds the wordmark (its
visible pixels), with the color weighted by its coverage, so the transparent edges leave no dark or light fringe on the setup's dark
background. Nothing is redrawn by hand or loaded from the network when the setup runs.
  python tools/publish/make_setup_logo.py           (needs Pillow; writes tools/publish/assets/installer/rance9-logo-*.png)
  python tools/publish/make_setup_logo.py --check   (the pictures in the repository are the ones this writes)
The Rance9 wordmark is Rance9 LLC's (see THIRD_PARTY_NOTICES.md); this script is part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import hashlib, io, os, sys
from PIL import Image
HERE = os.path.dirname(os.path.abspath(__file__)); OUT = os.path.join(HERE, "assets", "installer")
SOURCE = os.path.join(OUT, "rance9-wordmark.png")
SOURCE_SHA256 = "35c3ae0b899816ff4f987e94ae390e79b6cfe60320275b6ace2b4632aefdf60c"
SOURCE_SIZE = (600, 335)
SCALES = (100, 125, 150, 175, 200, 250)
LOGO_W, LOGO_H = 60, 30   # the picture's size at 100 % (installer.iss LOGO_W and LOGO_H: keep them equal)

def source():   # the unchanged file, and the box that holds its visible pixels
    data = open(SOURCE, "rb").read()
    if hashlib.sha256(data).hexdigest() != SOURCE_SHA256: raise SystemExit("rance9-wordmark.png: not the expected file")
    img = Image.open(io.BytesIO(data))
    if img.size != SOURCE_SIZE or img.mode != "RGBA": raise SystemExit("rance9-wordmark.png: not the expected size or kind")
    box = img.getchannel("A").getbbox()
    if box is None: raise SystemExit("rance9-wordmark.png: nothing visible")
    return img, box

def logo(img: Image.Image, box, w: int, h: int, margin: int) -> Image.Image:
    # the wordmark as large as fits inside w x h less the margin on every side, at its own proportions and centered; the part of the source
    # around it (transparent there) is reduced with it, so its soft edges are kept whole, never cut at the picture's border
    l, t, r, b = box; aw, ah = r - l, b - t
    k = min((w - 2 * margin) / aw, (h - 2 * margin) / ah)   # output pixels per source pixel
    ox, oy = (w - aw * k) / 2, (h - ah * k) / 2
    area = (l - ox / k, t - oy / k, l + (w - ox) / k, t + (h - oy) / k)
    if area[0] < 0 or area[1] < 0 or area[2] > img.width or area[3] > img.height: raise SystemExit("rance9-wordmark.png: no room for the margin")
    return img.convert("RGBa").resize((w, h), Image.LANCZOS, box=area).convert("RGBA")   # reduced premultiplied: no fringe at the edges

def size(pct: int):   # the picture's size, and its transparent margin: 1 pixel at 100 %, scaled with the display
    return (LOGO_W * pct + 50) // 100, (LOGO_H * pct + 50) // 100, (pct + 50) // 100

def png(img: Image.Image) -> bytes:
    b = io.BytesIO(); img.save(b, "PNG", optimize=True); return b.getvalue()

if __name__ == "__main__":
    check = sys.argv[1:] == ["--check"]; img, box = source(); bad = 0
    for pct in SCALES:
        w, h, m = size(pct); p = os.path.join(OUT, f"rance9-logo-{pct}.png"); data = png(logo(img, box, w, h, m))
        if check:
            same = os.path.isfile(p) and open(p, "rb").read() == data; bad += not same
            print(f"{os.path.basename(p)}: {'same' if same else 'DIFFERS'}")
        else:
            open(p, "wb").write(data); print(f"{os.path.basename(p)}: {w} x {h}, {len(data)} bytes")
    if bad: raise SystemExit(f"{bad} picture(s) differ from what this script writes")
