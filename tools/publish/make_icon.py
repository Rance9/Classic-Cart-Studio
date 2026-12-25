"""Classic Cart Studio and CCS Console Workbench application icons, drawn by this code from no input file.

  Classic Cart Studio: an upright gray cartridge, slightly taller than wide, with notches at both bottom corners, a column of ridges at the
  left, a red label over about two thirds of the width with a near-white stripe near its top (and two short pale lines at detailed sizes),
  and a shallow recessed strip below the label with a small downward triangle at its left.
  CCS Console Workbench: one open-end wrench at 45 degrees, jaw at the upper right, handle at the lower left, the lower part of the handle
  in a red grip.
  Neither contains lettering, a controller or a wordmark.

Each size is drawn for itself, not scaled from another: 16, 20 and 24 px in flat colors on whole pixels (the cartridge with four or five
thick ridges and no small lines, a one-pixel darker edge so the gray holds on a light bar); 32 to 64 px with soft shading and medium detail;
256 px and the web sizes in full detail. Drawing is done on a grid 8 times finer and reduced by area, so the same Pillow version
(tools/publish/requirements-build.txt) writes the same bytes; nothing depends on the time, randomness or a path.

The two Windows icon files hold the marks drawn as large as each square allows (the Windows icon frames, below): Windows shows them
beside other programs' icons, which fill their squares. They hold a frame for every size Windows draws on a title bar or the taskbar
from 100 to 200 % (WIN_SIZES; up to 24 px flat, above that shaded). Everything else keeps the marks at the size the drawing has in
its 64 units.

The two taskbar icon files hold the window's big icon, the taskbar button's picture, at every size the taskbar draws it from 100 to
200 % (TASKBAR_SIZES: 24 px times the scale) and 64 px above that. Each is shaded, as large as its square allows: 24 px drawn for itself
from the same drawing (the flat 24 px frame of the Windows icon files stays the title-bar picture at 150 %), the larger sizes the Windows
icon files' own frames. The programs give Windows the frame for this scale from these bytes (Native.cs, WindowIcon.cs), not the
executable's icon.

  python tools/publish/make_icon.py          writes into tools/publish/assets: app.ico (Classic Cart Studio, Windows), workbench.ico
      (CCS Console Workbench, Windows; both hold the Windows icon frames), app-16.png, app-32.png, app-256.png, favicon.ico, icon-192.png, icon-512.png,
      icon-maskable-512.png, apple-touch-icon.png (180), apple-touch-icon-167.png, apple-touch-icon-152.png, app-icon-sheet.png and
      app-icon-sheet-light.png (the two Windows icons' frames at their sizes), app-taskbar.ico and workbench-taskbar.ico (the taskbar
      frames, below; embedded in the two programs), workbench-20.png and workbench-40.png (the wrench the Studio page shows on
      its Console Workbench button and menu entry, at 20 px and for 2x displays); the icon pictures in
      tools/desktop/ClassicCartStudio/Loading.html and Recovery.html; and CCS Mod's CCS Home tile for the console's own menu
      (tools/console-nucleus/console/assets/ccs-mod-entry.png, 204 x 204: the cartridge drawn at its size with "CCS Home" under it in the
      wordmark's pixel font, and ccs-mod-entry-small.png, the menu's 40 x 40 thumbnail: the cartridge alone)
  python tools/publish/make_icon.py --check  exit 1 when any of those differs from what this code draws"""
from __future__ import annotations
import base64, hashlib, io, math, os, re, struct, sys
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__)); ASSETS = os.path.join(HERE, "assets")
DESKTOP = os.path.normpath(os.path.join(HERE, "..", "desktop", "ClassicCartStudio"))
MOD_ASSETS = os.path.normpath(os.path.join(HERE, "..", "console-nucleus", "console", "assets"))
TILE_FONT = os.path.normpath(os.path.join(HERE, "..", "..", "site-data", "brand", "fonts", "PressStart2P-Regular.ttf"))   # the wordmark's font
K = 8                                        # drawing grid: 8 x the output size, reduced by area
ICO_SIZES = (16, 20, 24, 32, 40, 48, 64, 256)
# the Windows icon files' frames: the title-bar picture (16 px at 100 %) and the taskbar picture (24 px at 100 %) each at 100, 125, 150, 175
# and 200 % (16, 20, 24, 28, 32 and 24, 30, 36, 42, 48), so Windows finds a frame drawn for the size and scales none; then 40, 64 and 256
WIN_SIZES = (16, 20, 24, 28, 30, 32, 36, 40, 42, 48, 64, 256)
TASKBAR_SIZES = (24, 30, 36, 42, 48, 64)   # the taskbar icon files' frames: the taskbar's picture at 100 to 200 %, then 64 px
WEB_BG = (16, 16, 20, 255)                   # #101014: the website's and installed web app's own background (manifest background_color)

GRAY0, GRAY1 = (0xb0, 0xb3, 0xba), (0x8a, 0x8d, 0x95)   # body / metal, top to bottom
RED0, RED1 = (0xe6, 0x48, 0x3c), (0xc1, 0x2d, 0x23)     # label / grip, top to bottom
INK = (0x3f, 0x42, 0x4a)                                 # ridges, recess and triangle (at partial strength)
WHITE = (255, 255, 255)

# ------------------------------------------------------------------ drawing helpers (big canvas, then reduce)
def blank(s: int) -> Image.Image: return Image.new("RGBA", (s, s), (0, 0, 0, 0))
def mask(s: int) -> Image.Image: return Image.new("L", (s, s), 0)

def vgrad(s: int, y0: float, y1: float, c0, c1) -> Image.Image:
    """an s x s picture whose rows go from c0 at y0 to c1 at y1 (clamped)"""
    col = Image.new("RGBA", (1, s)); span = max(1e-6, y1 - y0)
    col.putdata([tuple(int(round(a + (b - a) * min(1.0, max(0.0, (y + 0.5 - y0) / span)))) for a, b in zip(c0, c1)) + (255,) for y in range(s)])
    return col.resize((s, s), Image.NEAREST)

def fill(canvas: Image.Image, m: Image.Image, paint, opacity: float = 1.0) -> None:
    """paint (a color or a picture) through the mask m at the given strength, over what is already there"""
    s = canvas.size[0]
    src = Image.new("RGBA", (s, s), tuple(paint) + (255,)) if isinstance(paint, tuple) else paint.copy()
    a = m if opacity >= 1.0 else m.point(lambda v: int(v * opacity + 0.5))
    src.putalpha(a); canvas.alpha_composite(src)

def rrect(m: Image.Image, box, r: float, val: int = 255) -> None:
    x0, y0, x1, y1 = (int(round(v)) for v in box); ImageDraw.Draw(m).rounded_rectangle([x0, y0, x1 - 1, y1 - 1], radius=max(0, int(round(r))), fill=val)

def rect(m: Image.Image, box, val: int = 255) -> None:
    x0, y0, x1, y1 = (int(round(v)) for v in box); ImageDraw.Draw(m).rectangle([x0, y0, x1 - 1, y1 - 1], fill=val)

def poly(m: Image.Image, pts, val: int = 255) -> None: ImageDraw.Draw(m).polygon([(round(x, 3), round(y, 3)) for x, y in pts], fill=val)

def reduce(big: Image.Image, k: int = K) -> Image.Image:
    return big.convert("RGBa").reduce(k).convert("RGBA")   # area average of premultiplied color: no dark fringes at the edges

# ------------------------------------------------------------------ the cartridge (Classic Cart Studio)
def cartridge_detailed(n: int, ridges: int, pale_lines: bool, fit: int | None = None) -> Image.Image:
    """32 px and up: shaded body, ridges, label, stripe, recess and triangle (64-unit drawing, as the approved sketch). fit (a margin in
    pixels; the Windows icon frames): the same drawing placed so the cartridge's own 46 x 52 units fill the square less that margin,
    centered, its outer edges on whole pixels"""
    s = n * K
    if fit is None: u = ux = uy = s / 64.0; ox = oy = 0.0
    else:
        fh = n - 2 * fit; fw = 2 * int(math.floor(fh * 46.0 / 52.0 / 2.0 + 0.5))   # the nearest width that centers on whole pixels
        ux, uy = fw * K / 46.0, fh * K / 52.0; u = min(ux, uy); ox, oy = s / 2.0 - 32.0 * ux, s / 2.0 - 32.0 * uy
    def U(x0, y0, x1, y1): return [ox + x0 * ux, oy + y0 * uy, ox + x1 * ux, oy + y1 * uy]
    im = blank(s)
    body = mask(s); rrect(body, U(9, 6, 55, 54), 2 * u); rect(body, U(9, 50, 55, 54)); rect(body, U(11, 53.9, 53, 58))
    fill(im, body, vgrad(s, oy + 6 * uy, oy + 58 * uy, GRAY0, GRAY1))
    top = mask(s); rrect(top, U(9, 6, 55, 9.5), 2 * u); rect(top, U(9, 7.5, 55, 9.5), 0); top = Image.composite(top, mask(s), body)
    fill(im, top, WHITE, 0.28)
    y0, y1 = 12.0, 41.28                       # the ridges fill the label's height, as in the sketches (9 thin, or fewer and thicker)
    h = 1.72 if ridges >= 9 else (y1 - y0) / (ridges * 2 - 1) * 1.1
    step = (y1 - y0 - h) / (ridges - 1)
    rid = mask(s)
    for i in range(ridges): rrect(rid, U(12.5, y0 + i * step, 23, y0 + i * step + h), 0.6 * u)
    fill(im, rid, INK, 0.5)
    lab = mask(s); rrect(lab, U(26, 10, 52.5, 44), 1.5 * u); fill(im, lab, vgrad(s, oy + 10 * uy, oy + 44 * uy, RED0, RED1))
    stripe = mask(s); rect(stripe, U(26, 16, 52.5, 23)); fill(im, stripe, WHITE, 0.88)
    if pale_lines:
        pl = mask(s); rrect(pl, U(29, 36, 43, 38), u); rrect(pl, U(29, 39.5, 38, 41.5), u); fill(im, pl, WHITE, 0.75)
    rec = mask(s); rrect(rec, U(12.5, 47, 52.5, 54.5), u); fill(im, rec, INK, 0.28)
    tri = mask(s); poly(tri, [(ox + 14.5 * ux, oy + 48.5 * uy), (ox + 22.5 * ux, oy + 48.5 * uy), (ox + 18.5 * ux, oy + 53.3 * uy)]); fill(im, tri, INK, 0.7)
    return reduce(im)

def cartridge_small(n: int, fit: bool = False) -> Image.Image:
    """16, 20 and 24 px: flat colors on whole pixels, the simplified cartridge (four or five thick ridges, red block, pale stripe, no small
    lines), a one-pixel darker edge so the gray holds on a light bar. fit (the Windows icon frames): the cartridge's 52 units of height
    over all the square's rows, its width in proportion on whole pixels, centered (an odd pixel left over stays at the right, beside
    the label, the heavier side)"""
    if not fit: u = n / 64.0; PX = PY = lambda v: int(math.floor(v * u + 0.5))
    else:
        u = n / 52.0; left = (n - int(math.floor(46 * u + 0.5))) // 2
        PX = lambda v: left + int(math.floor((v - 9) * u + 0.5)); PY = lambda v: int(math.floor((v - 6) * u + 0.5))
    EDGE, BODY, HI, RIDGE, REC, ARROW = (0x6c, 0x6f, 0x77), (0xa2, 0xa5, 0xac), (0xc2, 0xc4, 0xca), (0x6a, 0x6d, 0x75), (0x86, 0x89, 0x91), (0x55, 0x58, 0x60)
    LAB, LAB_LO, STRIPE = (0xd6, 0x3d, 0x32), (0xbd, 0x2c, 0x22), (0xf7, 0xe9, 0xe7)
    im = blank(n); px = im.load()
    def put(x, y, c): px[x, y] = tuple(c) + (255,)
    x0, x1, y0, y1 = PX(9), PX(55) - 1, PY(6), PY(58) - 1; notch = PY(54)
    body = {(x, y) for y in range(y0, y1 + 1) for x in (range(x0 + 1, x1) if y >= notch else range(x0, x1 + 1))} - {(x0, y0), (x1, y0)}   # notches, rounded top corners
    for x, y in body:
        edge = any((x + dx, y + dy) not in body for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)))
        put(x, y, EDGE if edge else (HI if y == y0 + 1 else BODY))
    lx0, lx1, ly0, ly1 = PX(26), x1 - 1, PY(10), PY(44) - 1             # the label reaches the right edge's inner column
    for y in range(ly0, ly1 + 1):
        for x in range(lx0, lx1 + 1): put(x, y, LAB_LO if y == ly1 else LAB)
    for y in range(PY(16), max(PY(16) + 1, PY(23))):
        for x in range(lx0, lx1 + 1): put(x, y, STRIPE)
    rx0, rx1 = x0 + 1, lx0 - 2                                            # the ridges: whole rows of one pixel, evenly over the label's height
    count = 4 if n < 20 else 5; pitch = (ly1 - ly0) // (count - 1)
    for i in range(count):
        for x in range(rx0, rx1 + 1): put(x, ly0 + i * pitch, RIDGE)
    ry0, ry1 = PY(47), y1 - 1
    for y in range(ry0, ry1 + 1):
        for x in range(x0 + 1, x1): put(x, y, REC)
    ax = x0 + 1                                                           # the small down arrow at the recess's left: 3 over 1 pixels
    for x in range(ax, ax + 3): put(x, ry0, ARROW)
    put(ax + 1, ry0 + 1, ARROW)
    return im

def cartridge(n: int) -> Image.Image:
    if n <= 24: return cartridge_small(n)
    if n <= 40: return cartridge_detailed(n, 5, False)
    if n <= 64: return cartridge_detailed(n, 7, n >= 48)
    return cartridge_detailed(n, 9, True)

# ------------------------------------------------------------------ the wrench (CCS Console Workbench)
def _rot(pts, ang_deg, cx, cy):
    a = math.radians(ang_deg); c, s_ = math.cos(a), math.sin(a)
    return [(cx + (x - cx) * c - (y - cy) * s_, cy + (x - cx) * s_ + (y - cy) * c) for x, y in pts]

def _arc(cx, cy, r, a0, a1, steps=48):
    return [(cx + r * math.cos(math.radians(a0 + (a1 - a0) * i / steps)), cy + r * math.sin(math.radians(a0 + (a1 - a0) * i / steps))) for i in range(steps + 1)]

# the wrench as the approved sketch draws it (64 units): head radius, jaw width and depth, handle width at the head and at the end
FULL = dict(head_r=12.5, jaw=10.0, floor=18.5, dip=3.5, w0=8.0, w1=10.0, zoom=1.0)
# 16, 20 and 24 px (drawn for themselves): a little larger in the frame, a thicker head, a narrower and shallower jaw and a wider handle,
# so the jaw stays open and the head and handle stay at least two pixels wide
SMALL = dict(head_r=14.0, jaw=7.0, floor=14.5, dip=2.0, w0=10.0, w1=12.0, zoom=1.18)

def wrench_shapes(f=FULL):
    """the wrench's parts in its own upright 64-unit frame (head up)"""
    h0, h1 = f["w0"] / 2, f["w1"] / 2; r_end = h1
    handle = [(32 - h0, 25.5), (32 + h0, 25.5), (32 + h1, 52.0)] + _arc(32.0, 52.0, r_end, 0, 180)[1:-1] + [(32 - h1, 52.0)]
    g0, g1 = h0 + (h1 - h0) * (38.73 - 25.5) / (52 - 25.5) + 0.72, h1 + 0.8
    grip = [(32 - g0, 38.73), (32 + g0, 38.73), (32 + g1, 52.0)] + _arc(32.0, 52.0, r_end + 0.8, 0, 180)[1:-1] + [(32 - g1, 52.0)]
    # the head: a circle around (32, 17) with an open jaw from its top down to a curved floor, turned 15 degrees
    circle = _arc(32.0, 17.0, f["head_r"], 0, 360, 96); j = f["jaw"] / 2; fl = f["floor"]; dp = f["dip"]
    q = lambda t: ((1 - t) ** 2 * (32 + j) + t * t * (32 - j) + 2 * (1 - t) * t * 32, (1 - t) ** 2 * fl + 2 * (1 - t) * t * (fl + dp) + t * t * fl)   # the jaw's floor
    slot = [(32 - j, -8.0), (32 + j, -8.0)] + [q(i / 16) for i in range(17)]
    head = (_rot(circle, 15, 32, 17), _rot(slot, 15, 32, 17))
    z = f["zoom"]; Z = lambda pts: [(32 + (x - 32) * z, 32 + (y - 32) * z) for x, y in pts]
    return Z(handle), Z(grip), (Z(head[0]), Z(head[1]))

def wrench_bounds(f=FULL):
    """the turned wrench's bounds in its 64 units: x0, y0, x1, y1"""
    handle, grip, (circle, _slot) = wrench_shapes(f)
    pts = _rot(handle + grip + circle, 45, 32, 32)
    return min(x for x, _ in pts), min(y for _, y in pts), max(x for x, _ in pts), max(y for _, y in pts)

def wrench_detailed(n: int, f=FULL, fit: float | None = None) -> Image.Image:
    """fit (pixels; the Windows icon frames): the same drawing placed so the larger side of the turned wrench's bounds is that long,
    its bounds centered in the square"""
    s = n * K; u = s / 64.0; turn = 45
    handle, grip, (circle, slot) = wrench_shapes(f)
    if fit is None:
        T = lambda pts: [(x * u, y * u) for x, y in _rot(pts, turn, 32, 32)]
        # shading along the wrench's own axis: lighter at the head, darker toward the end of the handle
        def axial(y0, y1, c0, c1):
            g = vgrad(s, y0 * u, y1 * u, c0, c1)
            return g.rotate(-turn, resample=Image.BICUBIC, center=(32 * u, 32 * u), fillcolor=tuple(c1) + (255,))
    else:
        bx0, by0, bx1, by1 = wrench_bounds(f); z = fit * K / max(bx1 - bx0, by1 - by0)
        ox, oy = s / 2.0 - (bx0 + bx1) / 2.0 * z, s / 2.0 - (by0 + by1) / 2.0 * z
        T = lambda pts: [(ox + x * z, oy + y * z) for x, y in _rot(pts, turn, 32, 32)]
        along = ((oy + 32 * z - s / 2.0) - (ox + 32 * z - s / 2.0)) * math.cos(math.radians(turn))   # how far the placement moves the wrench along its own axis
        q = s // 4
        def axial(y0, y1, c0, c1):
            # drawn half again as large and cut to the square after turning, so the shading reaches the square's corners too
            g = vgrad(s + 2 * q, q + s / 2.0 + (y0 - 32) * z + along, q + s / 2.0 + (y1 - 32) * z + along, c0, c1)
            g = g.rotate(-turn, resample=Image.BICUBIC, center=(q + s / 2.0, q + s / 2.0), fillcolor=tuple(c1) + (255,))
            return g.crop((q, q, q + s, q + s))
    im = blank(s)
    m = mask(s); poly(m, T(handle)); fill(im, m, axial(25.5, 57.0, GRAY0, GRAY1))
    m = mask(s); poly(m, T(grip)); fill(im, m, axial(38.73, 57.8, RED0, RED1))
    m = mask(s); poly(m, T(circle)); poly(m, T(slot), 0); fill(im, m, axial(4.5, 29.5, GRAY0, GRAY1))
    return reduce(im)

def wrench_small_fit(n: int) -> Image.Image:
    """the small wrench as large as the square allows on whole pixels (the Windows icon frames): the largest drawing (the square's side,
    then an eighth of a pixel more at a time) whose pixels, each in when more than half of it is, all lie inside the square; their
    bounds centered (an odd pixel left over stays at the right and at the top, beside the head, the heavier end)"""
    pad = 2; best = None
    for step in range(0, 17):
        big = wrench_detailed(n + 2 * pad, SMALL, fit=n + step / 8.0)
        box = big.getchannel("A").point(lambda v: 255 if v >= 128 else 0).getbbox()
        if box is None: continue
        w, h = box[2] - box[0], box[3] - box[1]
        if w > n or h > n: continue
        x, y = box[0] - (n - w) // 2, box[1] - (n - h + 1) // 2
        best = big.crop((x, y, x + n, y + n))
    if best is None: raise SystemExit(f"the wrench does not fit {n} px")
    return best

def wrench_small(n: int, fit: bool = False) -> Image.Image:
    """16, 20 and 24 px: the drawing on whole pixels (a pixel is in when more than half of it is), flat gray and red, the gray's outer
    pixels on the lower and right side one shade darker so it holds on a light bar"""
    big = wrench_small_fit(n) if fit else wrench_detailed(n, SMALL)
    EDGE, METAL, HI, RED, RED_LO = (0x6c, 0x6f, 0x77), (0xa2, 0xa5, 0xac), (0xc2, 0xc4, 0xca), (0xd6, 0x3d, 0x32), (0xb4, 0x2a, 0x21)
    im = blank(n); src = big.load(); px = im.load()
    inside = lambda x, y: 0 <= x < n and 0 <= y < n and src[x, y][3] >= 128
    for y in range(n):
        for x in range(n):
            if not inside(x, y): continue
            r, g, b, _ = src[x, y]; red = r > g + 40
            lower_right = not inside(x + 1, y) or not inside(x, y + 1)
            upper_left = not inside(x - 1, y) or not inside(x, y - 1)
            if red: px[x, y] = (RED_LO if lower_right else RED) + (255,)
            else: px[x, y] = (EDGE if lower_right else (HI if upper_left else METAL)) + (255,)
    return im

def wrench(n: int) -> Image.Image:
    return wrench_small(n) if n <= 24 else wrench_detailed(n)

# ------------------------------------------------------------------ the Windows icon frames (app.ico and workbench.ico)
# Windows shows these frames beside other programs' icons (taskbar, title bar, Alt+Tab, desktop, Start menu), and those fill their
# squares. Each mark is therefore drawn here as large as its square allows: the same drawing in the same proportions on a transparent
# square, centered, each size still drawn for itself. 16, 20 and 24 px use every row of the square (whole pixels need no margin); the
# shaded sizes keep one pixel free on each side (four at 256 px) for their soft edge.
def win_margin(n: int) -> int: return 0 if n <= 24 else max(1, n // 64)

def cartridge_win(n: int) -> Image.Image:
    if n <= 24: return cartridge_small(n, True)
    if n <= 40: return cartridge_detailed(n, 5, False, win_margin(n))
    if n <= 64: return cartridge_detailed(n, 7, n >= 48, win_margin(n))
    return cartridge_detailed(n, 9, True, win_margin(n))

def wrench_win(n: int) -> Image.Image:
    return wrench_small(n, True) if n <= 24 else wrench_detailed(n, FULL, n - 2 * win_margin(n))

# the taskbar icon files (app-taskbar.ico, workbench-taskbar.ico): the window's big icon. 24 px (the taskbar's picture at 100 %) shaded and
# drawn for itself over the whole square, as the flat frame is; from 30 px the Windows icon files' own frames
def cartridge_taskbar(n: int) -> Image.Image:
    return cartridge_detailed(n, 5, False, 0) if n <= 24 else cartridge_win(n)

def wrench_taskbar(n: int) -> Image.Image:
    return wrench_detailed(n, FULL, n) if n <= 24 else wrench_win(n)

# ------------------------------------------------------------------ files
def png_bytes(im: Image.Image) -> bytes:
    buf = io.BytesIO(); im.save(buf, format="PNG", optimize=True); return buf.getvalue()

def ico_bytes(frames) -> bytes:
    """an .ico holding one PNG frame per size (as Windows reads them since Vista; the previous icon file was built the same way)"""
    data = [png_bytes(f) for f in frames]; out = struct.pack("<HHH", 0, 1, len(frames)); off = 6 + 16 * len(frames)
    for f, d in zip(frames, data):
        w = f.width if f.width < 256 else 0; out += struct.pack("<BBBBHHII", w, w, 0, 0, 1, 32, len(d), off); off += len(d)
    return out + b"".join(data)

def on_background(mark_at, n: int, fit: float) -> Image.Image:
    """an opaque square in the website's background color with the mark drawn for the size that fits, centered"""
    im = Image.new("RGBA", (n, n), WEB_BG); m = mark_at(int(round(n * fit)))
    im.alpha_composite(m, ((n - m.width) // 2, (n - m.height) // 2)); return im

def maskable(n: int = 512) -> Image.Image:
    """the whole cartridge inside the centered safe circle (radius 40 % of the width) that every launcher's mask keeps"""
    half_diag_units = math.hypot(23.0, 26.0)        # the cartridge spans 46 x 52 of its 64 units, centered on (32, 32): half its diagonal
    size = int(math.floor(64 * (0.40 * n) / half_diag_units * 0.98))   # its 64-unit square in pixels, a hair inside the circle
    big = cartridge(size); im = Image.new("RGBA", (n, n), WEB_BG)
    im.alpha_composite(big, ((n - size) // 2, (n - size) // 2)); return im

def sheet(bg, fg) -> Image.Image:
    """the two Windows icons' frames side by side, each at its own size (256 px shown at 128)"""
    sizes = WIN_SIZES[:-1]; W = 24 + sum(s + 18 for s in sizes) + 136; im = Image.new("RGBA", (W, 2 * 150), bg + (255,))
    for row, mark in enumerate((cartridge_win, wrench_win)):
        x = 16; y = row * 150 + 16
        for s_ in sizes: im.alpha_composite(mark(s_), (x, y + (128 - s_) // 2)); x += s_ + 18
        big = mark(256).resize((128, 128), Image.LANCZOS); im.alpha_composite(big, (x, y))
    return im

def menu_tile() -> Image.Image:
    """CCS Mod's tile in the console's own menu (204 x 204, as the menu shows a game's cover): the cartridge drawn for 128 px on the
    website's dark background, "CCS Home" under it in the wordmark's pixel font at 16 px (its own 8-pixel grid, so every letter is whole
    pixels), both centered"""
    from PIL import ImageFont
    n = 204; im = Image.new("RGBA", (n, n), WEB_BG); c = cartridge(128); im.alpha_composite(c, ((n - 128) // 2, 14))
    f = ImageFont.truetype(TILE_FONT, 16); d = ImageDraw.Draw(im); t = "CCS Home"
    l, _, r, _ = d.textbbox((0, 0), t, font=f); d.text(((n - (r - l)) // 2 - l, 166), t, font=f, fill=WHITE + (255,))
    return im.convert("RGB")

def menu_tile_small() -> Image.Image:
    """the menu's 40 x 40 thumbnail of the tile: the cartridge drawn for 36 px on the same background (no lettering at this size)"""
    im = Image.new("RGBA", (40, 40), WEB_BG); im.alpha_composite(cartridge(36), (2, 2)); return im.convert("RGB")

def outputs() -> dict:
    studio = {n: cartridge(n) for n in ICO_SIZES}; bench = {n: wrench(n) for n in ICO_SIZES}
    files = {
        "app.ico": ico_bytes([cartridge_win(n) for n in WIN_SIZES]),
        "workbench.ico": ico_bytes([wrench_win(n) for n in WIN_SIZES]),
        "app-taskbar.ico": ico_bytes([cartridge_taskbar(n) for n in TASKBAR_SIZES]),
        "workbench-taskbar.ico": ico_bytes([wrench_taskbar(n) for n in TASKBAR_SIZES]),
        "app-16.png": png_bytes(studio[16]), "app-32.png": png_bytes(studio[32]), "app-256.png": png_bytes(studio[256]),
        "workbench-20.png": png_bytes(bench[20]), "workbench-40.png": png_bytes(bench[40]),
        "favicon.ico": ico_bytes([studio[16], studio[32], studio[48]]),
        "icon-192.png": png_bytes(cartridge(192)), "icon-512.png": png_bytes(cartridge(512)),
        "icon-maskable-512.png": png_bytes(maskable(512)),
        "apple-touch-icon.png": png_bytes(on_background(cartridge, 180, 0.86)),
        "apple-touch-icon-167.png": png_bytes(on_background(cartridge, 167, 0.86)),
        "apple-touch-icon-152.png": png_bytes(on_background(cartridge, 152, 0.86)),
        "app-icon-sheet.png": png_bytes(sheet((0x20, 0x20, 0x26), None)),
        "app-icon-sheet-light.png": png_bytes(sheet((0xf3, 0xf3, 0xf3), None)),
    }
    return ({os.path.join(ASSETS, k): v for k, v in files.items()} | pages(studio)
            | {os.path.join(MOD_ASSETS, "ccs-mod-entry.png"): png_bytes(menu_tile()), os.path.join(MOD_ASSETS, "ccs-mod-entry-small.png"): png_bytes(menu_tile_small())})

def pages(studio) -> dict:
    """the two pages Classic Cart Studio for Windows shows before its interface (embedded resources): Loading.html's icon (256 px) and
    Recovery.html's mark beside the name (56 px, shown at 28)"""
    out = {}
    p = os.path.join(DESKTOP, "Loading.html"); t = open(p, encoding="utf-8", newline="").read()
    b64 = base64.b64encode(png_bytes(studio[256])).decode()
    t2, k = re.subn(r'(<img class="i" alt="" src="data:image/png;base64,)[A-Za-z0-9+/=]+(")', lambda m: m.group(1) + b64 + m.group(2), t)
    if k != 1: raise SystemExit("Loading.html: the icon picture was not found exactly once")
    out[p] = t2.encode("utf-8")
    p = os.path.join(DESKTOP, "Recovery.html"); t = open(p, encoding="utf-8", newline="").read()
    b64 = base64.b64encode(png_bytes(cartridge(56))).decode()
    pat = r'(<div class="brand">)(?:<svg viewBox="0 0 28 28" aria-hidden="true">.*?</svg>|<img class="mark" alt="" width="28" height="28" src="data:image/png;base64,[A-Za-z0-9+/=]+">)'
    t2, k = re.subn(pat, lambda m: m.group(1) + f'<img class="mark" alt="" width="28" height="28" src="data:image/png;base64,{b64}">', t, flags=re.S)
    if k != 1: raise SystemExit("Recovery.html: the mark beside the name was not found exactly once")
    out[p] = t2.encode("utf-8")
    return out

def main() -> int:
    check = "--check" in sys.argv[1:]; bad = []
    for path, data in outputs().items():
        old = open(path, "rb").read() if os.path.exists(path) else None
        if check:
            if old != data: bad.append(os.path.relpath(path, os.path.dirname(HERE)))
        elif old != data:
            with open(path, "wb") as f: f.write(data)
        print(f"{hashlib.sha256(data).hexdigest()}  {len(data):>8}  {os.path.relpath(path, os.path.normpath(os.path.join(HERE, '..', '..')))}")
    if bad: print("differs from what make_icon.py draws: " + ", ".join(bad)); return 1
    return 0

if __name__ == "__main__": sys.exit(main())
