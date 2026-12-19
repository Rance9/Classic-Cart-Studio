/* Featured Shelf (N3): the master's left sidebar, the featured game (the selected game's whole cover with the two-tone Silkscreen
 * lettering), the right information column and the cover shelf. home-themes.js hmShelf / hmHero / hmHeroFit / hmHeroTag + home.css
 * .hm-featured-shelf, geometry measured on the master (home-art.json featured-shelf).
 *
 * The featured game (no genre scene on the main HOME of any theme): behind it, the game's own gameplay screen (the
 * package's snap/, the catalog's game screen) fills the panel, scaled nearest-neighbor so the pixel art stays crisp, and shaded so the
 * lettering reads; a game without one keeps the theme's own panel (or a HOME design's own background, under a darker glass) under a light
 * veil. In front, the selected game's whole cover stands at the left with a soft shadow; the lettering beside
 * it, fitted from 46 px down in 2 px steps (two lines without a widow, else up to three at 30 px or less), the last line red, with the red
 * rule and the year / genre / publisher line under it. Game Details keeps its own backdrop. Shelf covers are shown whole (N1.1: no cropped
 * box art). Navigation: Left / Right along the shelf; Up, or Left from the first game, into the sidebar (Up / Down there, Right or B back). */
#include "home_int.h"
#include "l10n_table.h"   /* the theme's words, from the one message source (locales/contract) */

static const char *SIDE_LABEL_KEY[6] = { "home.theme_shelf.side_all_games", "home.theme_shelf.side_browse", "home.theme_shelf.side_search", "home.theme_shelf.side_favorites", "home.theme_shelf.side_recent", "home.theme_shelf.side_settings" };
#define SIDE_LABEL(i) ccs_l10n(SIDE_LABEL_KEY[i])
static const char *SIDE_NAME_KEY[6] = { "home.native_shared.item_all_games", "home.native_shared.item_browse", "home.native_shared.item_search", "home.native_shared.item_favorites", "home.native_shared.item_recently_played", "home.native_shared.item_settings" };   /* the item as notices name it */
static const char *SIDE_ICON[6] = { "icon-home", "icon-folder", NULL, "icon-star", NULL, "icon-gear" };
typedef struct {
    box4 plate, hero, label, title, rows[3], text, cells[12], legend; int ncells, pitch, icon_x, text_x, first_y;
    framebuffer frame; long key; image snap; int snap_game;   /* the selected game's screen at the panel's size (snap_game: whose; -1 none) */
} shelf;
#define SH(h) ((shelf *)(h)->tstate)
static const int HERO_FONTS[14] = { F_SILKH46, F_SILKH44, F_SILKH42, F_SILKH40, F_SILKH38, F_SILKH36, F_SILKH34, F_SILKH32, F_SILKH30, F_SILKH28, F_SILKH26, F_SILKH24, F_SILKH22, F_SILKH20 };

static int sh_init(home *h, char *err, size_t errlen) {
    shelf *a = calloc(1, sizeof *a); if (!a) { snprintf(err, errlen, "out of memory"); return -1; } h->tstate = a; a->key = -1; a->snap_game = -1;
    const jval *g = h->geo, *sd = json_get(g, "side"), *hero = json_get(g, "hero"), *info = json_get(g, "info"), *sf = json_get(g, "shelf");
    if (!sd || !hero || !info || !sf || gbox(sd, "plate", &a->plate) || gbox(hero, "inner", &a->hero) || gbox(info, "label", &a->label) || gbox(info, "title", &a->title) || gbox(info, "text", &a->text) || gbox(g, "legend", &a->legend)) { snprintf(err, errlen, "featured-shelf geometry incomplete"); return -1; }
    a->pitch = gnum(sd, "pitch", 52); a->icon_x = gnum(sd, "icon_x", 44); a->text_x = gnum(sd, "text_x", 100); a->first_y = gnum(sd, "first_y", 112);
    const jval *rows = json_get(info, "rows"); for (int i = 0; i < 3; i++) if (jbox_at(rows, (size_t)i, &a->rows[i])) { snprintf(err, errlen, "featured-shelf rows missing"); return -1; }
    const jval *cells = json_get(sf, "cells"); for (size_t i = 0; cells && i < cells->n && a->ncells < 12; i++) if (!jbox_at(cells, i, &a->cells[a->ncells])) a->ncells++;
    if (a->ncells < 1) { snprintf(err, errlen, "featured-shelf cells missing"); return -1; }
    /* a design's control regions: the shelf (its focus frame and arrows follow its cells); the label and title; the facts and text; the hints */
    for (int i = 0; i < a->ncells; i++) region_move(h, UI_GAMES, &a->cells[i]);
    region_move(h, UI_TITLE, &a->label); region_move(h, UI_TITLE, &a->title); for (int i = 0; i < 3; i++) region_move(h, UI_DETAILS, &a->rows[i]); region_move(h, UI_DETAILS, &a->text); region_move(h, UI_HINTS, &a->legend);
    if (fb_init(&a->frame, CCS_FB_W * ccs_scale, CCS_FB_H * ccs_scale)) { snprintf(err, errlen, "out of memory"); return -1; }
    return 0;
}
static void sh_fini(home *h) { shelf *a = SH(h); if (!a) return; if (a->frame.rgb) fb_free(&a->frame); img_free(&a->snap); free(a); h->tstate = NULL; }

/* ---------- the hero lettering (hmHeroLines / hmHeroFit / hmHeroText / hmHeroTag) ---------- */
typedef struct { span ln[8]; size_t n; int over; } lines;
static void hero_lines(const font *f, const char *s, int maxw, lines *L) {   /* greedy word wrap measured without letter spacing (canvas) */
    L->n = 0; L->over = 0; size_t len = strlen(s), i = 0, cs = 0, ce = 0; int have = 0;
    while (i <= len) {
        size_t ws = i; while (i < len && s[i] != ' ') i++; size_t we = i;
        if (!have) { cs = ws; ce = we; have = 1; }
        else { if (text_w(f, s + cs, we - cs, 0) <= maxw) ce = we; else { if (L->n < 8) { L->ln[L->n].start = cs; L->ln[L->n].len = ce - cs; L->n++; } cs = ws; ce = we; } }
        i++;
    }
    if (have && L->n < 8) { L->ln[L->n].start = cs; L->ln[L->n].len = ce - cs; L->n++; }
    for (size_t k = 0; k < L->n; k++) if (text_w(f, s + L->ln[k].start, L->ln[k].len, 0) > maxw) L->over = 1;
}
static int hero_fit(const home *h, const char *t, int maxw, lines *best) {
    int found = -1; lines L, keep; int keep_fi = -1;
    for (int k = 0; k < 14; k++) {
        int fs = 46 - 2 * k; hero_lines(&h->f[HERO_FONTS[k]], t, maxw, &L);
        int widow = L.n > 1 && L.ln[L.n - 1].len <= 2; if (L.over) continue;
        if (L.n <= 2 && !widow) { *best = L; found = k; break; }
        if (keep_fi < 0 && L.n <= 3 && fs <= 30) { keep = L; keep_fi = k; }
    }
    if (found >= 0) return HERO_FONTS[found];
    if (keep_fi >= 0) { *best = keep; return HERO_FONTS[keep_fi]; }
    hero_lines(&h->f[F_SILKH20], t, maxw, best); return F_SILKH20;
}
static double dsqrt(double x) { if (x <= 0) return 0; double r = x > 1 ? x : 1; for (int i = 0; i < 40; i++) r = 0.5 * (r + x / r); return r; }
static void radial_box(framebuffer *fb, rect clip, int x, int y, int w, int hh, int radius) {   /* .lbg: radial-gradient(ellipse at 50% 50%, .62, .42 45%, 0 72%) */
    if (ccs_scale > 1) { int S = ccs_scale; x *= S; y *= S; w *= S; hh *= S; clip.x0 *= S; clip.y0 *= S; clip.x1 *= S; clip.y1 *= S; }   /* device pixels */
    double cx = x + w / 2.0, cy = y + hh / 2.0, rx = w / 2.0 * 1.41421356, ry = hh / 2.0 * 1.41421356; (void)radius;
    for (int yy = y < clip.y0 ? clip.y0 : y; yy < y + hh && yy < clip.y1; yy++) for (int xx = x < clip.x0 ? clip.x0 : x; xx < x + w && xx < clip.x1; xx++) {
        if (xx < 0 || yy < 0 || xx >= fb->w || yy >= fb->h) continue;
        double dx = (xx + 0.5 - cx) / rx, dy = (yy + 0.5 - cy) / ry, t = dsqrt(dx * dx + dy * dy), a; if (t >= .72) continue;
        a = t < .45 ? .62 - (.62 - .42) * t / .45 : .42 - .42 * (t - .45) / .27;
        uint8_t *q = fb->rgb + ((size_t)yy * fb->w + xx) * 3; const uint8_t c[3] = { 4, 5, 12 }; for (int k = 0; k < 3; k++) q[k] = (uint8_t)(q[k] + (c[k] - q[k]) * a + 0.5);
    }
}
static void hero_letter(framebuffer *fb, home *h, rect clip, int fid, double x, int base, const char *s, size_t len, uint32_t rgb) {
    const font *f = &h->f[fid]; int w = text_w(f, s, len, 1), m = 36; mask mk;   /* text-shadow: 3px 4px 0 #000, 1 px outline, 0 0 22px rgba(0,0,0,.95) */
    if (!mask_alloc(&mk, (int)x - m, base - f->ascent - m, w + 2 * m, f->ascent + f->descent + 2 * m)) { text_draw(NULL, &mk, FULL, f, x, base, s, len, RGBA(0, 255), 1, 0); mask_blur(&mk, 11); gfx_mask(fb, clip, &mk, RGBA(0, 242)); mask_free(&mk); }
    static const int OFF[4][2] = { { 3, 4 }, { -1, -1 }, { 1, -1 }, { -1, 1 } };
    for (int i = 0; i < 4; i++) text_draw(fb, NULL, clip, f, x + OFF[i][0], base + OFF[i][1], s, len, RGBA(0, 255), 1, 0);
    text_draw(fb, NULL, clip, f, x, base, s, len, RGBA(rgb, 255), 1, 0);
}
#define HERO_COVER_H .85   /* the cover's box: 85% of the panel's height, NES box proportions (home-themes.js HM_HERO) */
#define HERO_COVER_AR .72
#define HERO_LEFT .045
#define HERO_GAP 30
/* the game screen over the whole panel, CSS object-fit: cover with image-rendering: pixelated (each panel pixel takes the screen pixel under
 * its center; the crop is centered) */
static int snap_cover(const image *src, image *dst, int W, int H) {
    if (img_alloc(dst, W, H, 3)) return -1;
    double s = (double)W / src->w > (double)H / src->h ? (double)W / src->w : (double)H / src->h, ox = (src->w * s - W) / 2, oy = (src->h * s - H) / 2;
    for (int y = 0; y < H; y++) { int sy = (int)((y + .5 + oy) / s); if (sy >= src->h) sy = src->h - 1;
        for (int x = 0; x < W; x++) { int sx = (int)((x + .5 + ox) / s); if (sx >= src->w) sx = src->w - 1; const uint8_t *q = src->px + ((size_t)sy * src->w + sx) * src->ch; uint8_t *d = dst->px + ((size_t)y * W + x) * 3; d[0] = q[0]; d[1] = q[1]; d[2] = q[2]; } }
    return 0;
}
static void draw_hero(home *h, framebuffer *fb, int gi) {
    shelf *a = SH(h); hgame *g = &h->g[gi]; box4 B = a->hero; int W = B.x1 - B.x0, H = B.y1 - B.y0; rect clip = { B.x0, B.y0, B.x1, B.y1 };
    if (a->snap_game != gi) {   /* the selected game's screen, made once per selection */
        img_free(&a->snap); a->snap_game = gi; char p[1200], err[200]; image raw;
        if (g->snap) { snprintf(p, sizeof p, "%s/%s", h->dir, g->snap); if (!img_load(p, &raw, 0, err, sizeof err)) { if (snap_cover(&raw, &a->snap, W, H)) a->snap.px = NULL; img_free(&raw); } }   /* an unreadable screen: the panel, as for a game without one */
    }
    if (a->snap.px) {   /* .snapshade: the lettering's side darker, the top and bottom edges darker */
        static const stop SNAP_VT[4] = { { 0, 0, .25 }, { .25, 0, 0 }, { .70, 0, 0 }, { 1, 0, .45 } }, SNAP_HZ[4] = { { 0, 0x04050C, .40 }, { .34, 0x04050C, .40 }, { .56, 0x04050C, .72 }, { 1, 0x04050C, .80 } };
        gfx_image(fb, clip, &a->snap, B.x0, B.y0, 255); gfx_gradient(fb, clip, B.x0, B.y0, W, H, 1, SNAP_VT, 4); gfx_gradient(fb, clip, B.x0, B.y0, W, H, 0, SNAP_HZ, 4);
        LR(h, "hero-screen", B.x0, B.y0, B.x1, B.y1);
    } else {
        /* .veil: the theme's own panel shows through; over a HOME design's own background a darker glass, so the lettering stays as readable
         * as on the theme's panel over any picture (the design check holds a design's text to the theme's own contrast) */
        int over = h->own_sprites; stop veil[2] = { { 0, 0x04050C, over ? .85 : .18 }, { 1, 0x04050C, over ? .92 : .42 } };
        gfx_gradient(fb, clip, B.x0, B.y0, W, H, 1, veil, 2);
    }
    int ch = iround(H * HERO_COVER_H), cw = iround(ch * HERO_COVER_AR), cx = B.x0 + iround(W * HERO_LEFT), cy = B.y0 + iround((H - ch) / 2.0);
    {   /* the whole cover, centered in its box, with a soft shadow under it (.hcov img drop-shadow) */
        int ox, oy; const image *im = cover(h, gi, cw, ch, 1, &ox, &oy); int ax = cx + ox, ay = cy + oy;
        gfx_shadow(fb, clip, ax, ay + 16, im->w, im->h, 14, RGBA(0, 204)); gfx_image(fb, clip, im, ax, ay, 255);
        LR(h, "hero-cover", ax, ay, ax + im->w, ay + im->h);
    }
    /* the lettering beside the cover, centered in the panel's height (hmHeroText) */
    int lx = cx + cw + HERO_GAP - B.x0, lw = W - lx - iround(W * 0.035);
    char title[400]; upper(g->title, title, sizeof title); lines L; int fid = hero_fit(h, title, lw, &L); const font *f = &h->f[fid]; int fs = f->px, lh = iround(fs * 1.18), y0 = iround((H - lh * (double)L.n) / 2 - H * 0.06);
    int X0 = B.x0 + lx, Y0 = B.y0;
    radial_box(fb, clip, X0 - 34, Y0 + y0 - 26, lw + 34 + 30, (int)L.n * lh + 78, 18);
    for (size_t i = 0; i < L.n; i++) {
        int w = text_w(f, title + L.ln[i].start, L.ln[i].len, 1); double x = X0; int base = baseline_normal(f, Y0 + y0 + (int)i * lh);
        hero_letter(fb, h, clip, fid, x, base, title + L.ln[i].start, L.ln[i].len, i == L.n - 1 && L.n > 1 ? RED2 : 0xF5F3EE);
        LR(h, "hero-title", iround(x), base - f->ascent, iround(x) + w, base + f->descent);
    }
    int rule_y = Y0 + y0 + (int)L.n * lh + 4, tag_y = Y0 + y0 + (int)L.n * lh + 14;
    gfx_fill(fb, clip, X0, rule_y, 64, 3, RGBA(RED, 255));
    /* hmHeroTag: as many of year / genre / publisher as fit, 13 down to 10 px */
    const char *parts[3]; int np = 0; if (g->year) parts[np++] = g->year; if (g->genre) parts[np++] = g->genre; if (g->publisher) parts[np++] = g->publisher;
    static const int TAGF[4] = { F_SILK13, F_SILK12, F_SILK11, F_SILK10 }; char tag[300] = ""; int tf = F_SILK10;
    for (int k = 0; k < 4 && !tag[0]; k++) for (int n = np; n >= 1; n--) { char t[300]; size_t o = 0; t[0] = 0; for (int i = 0; i < n; i++) o += (size_t)snprintf(t + o, sizeof t - o, "%s%s", i ? " \xC2\xB7 " : "", parts[i]);
        if (text_w(&h->f[TAGF[k]], t, strlen(t), 0) <= lw) { snprintf(tag, sizeof tag, "%s", t); tf = TAGF[k]; break; } }
    if (!tag[0] && np) snprintf(tag, sizeof tag, "%s", parts[0]);
    if (tag[0]) { const font *ft = &h->f[tf]; int w = text_w(ft, tag, strlen(tag), 1); double x = X0; int base = baseline_normal(ft, tag_y);
        gfx_fill(fb, clip, iround(x) - 4, base - ft->ascent - 2, w + 8, ft->ascent + ft->descent + 4, RGBA(0, 140));   /* a small dark plate: legible over a bright sky (home.css .tag) */
        text_draw(fb, NULL, clip, ft, x + 1, base + 1, tag, strlen(tag), RGBA(0, 255), 1, 0); text_draw(fb, NULL, clip, ft, x, base, tag, strlen(tag), RGBA(0xC8C4BC, 255), 1, 0); }
    LR(h, "hero", B.x0, B.y0, B.x1, B.y1); LT(h, HT_GAME, gi, B.x0, B.y0, B.x1, B.y1);
}

/* ---------- the page ---------- */
static void sh_draw(home *h, framebuffer *fb) {
    shelf *a = SH(h); memcpy(fb->rgb, h->scene.px, (size_t)fb->w * fb->h * 3);
    int ph = a->plate.y1 - a->plate.y0;
    for (int i = 0; i < 6; i++) {   /* the sidebar: All Games active (the authored plate), the focused entry glowing */
        int y = a->first_y + i * a->pitch, act = i == home_active_nav(h), foc = h->nav.zone == Z_NAV && h->nav.nav == i;
        if (act) { const tsprite *s = tsp(h, "side-active"); image tmp; const image *im = sprite_scaled(h, "side-active", a->plate.x0, y, a->plate.x1 - a->plate.x0, ph, 0, &tmp); if (s && im) gfx_image(fb, FULL, im, a->plate.x0, y, 255); img_free(&tmp); }
        if (SIDE_ICON[i]) { image tmp; const image *im = sprite_scaled(h, SIDE_ICON[i], a->icon_x, y + (ph - 35) / 2, 35, 35, 1, &tmp); if (im) gfx_image(fb, FULL, im, a->icon_x, y + (ph - 35) / 2, 255); img_free(&tmp); }
        else { const font *s = &h->f[F_SYM24]; const char *gl = i == 2 ? "\xE2\x8C\x95" : "\xE2\x97\xB7"; T(fb, FULL, s, a->icon_x + 4, baseline_center(s, y, ph), gl, 0xF1EFE9, 255, 0); }
        const font *f = &h->f[F_VT26]; int base = baseline_center(f, y, ph);
        if (foc) draw_glow_text(fb, h, F_VT26, a->text_x, base, SIDE_LABEL(i), strlen(SIDE_LABEL(i)), 5, RGBA(RED, 204), .5);
        T(fb, FULL, f, a->text_x, base, SIDE_LABEL(i), foc ? 0xFFFFFF : act ? 0xFF5B63 : 0xF1EFE9, 255, .5);
        LR(h, foc ? "side-focus" : "side", a->icon_x, y, a->plate.x1, y + ph); LT(h, HT_NAV, i, a->plate.x0, y, a->plate.x1, y + ph);
    }
    if (!h->n) return;
    int sel = h->nav.sel; hgame *g = &h->g[sel];
    draw_hero(h, fb, sel);
    { const tsprite *fr = tsp(h, "hero-frame"); if (fr) gfx_image(fb, FULL, &fr->im, fr->box.x0, fr->box.y0, 255); }
    { char lab[300], st[200]; upper(home_section_title(h), st, sizeof st); snprintf(lab, sizeof lab, "%s", st);   /* the section, without a position counter */ const font *f = &h->f[F_SILK10]; T(fb, FULL, f, a->label.x0, baseline_normal(f, a->label.y0), lab, 0xFF4A54, 255, 1); }
    { char t[400], fit[400]; upper(g->title, t, sizeof t); static const int TF[6] = { F_SILK25, F_SILKT23, F_SILKH22, F_SILKH20, F_SILKT19, F_SILKT16 };   /* .ftitle + homeFitText */
      int fid = fit_font(h, TF, 6, t, a->title.x1 - a->title.x0, .5); const font *f = &h->f[fid]; text_fit(f, t, a->title.x1 - a->title.x0, .5, fit, sizeof fit);
      int base = baseline_in(f, a->title.y0, f->px * 1.2); T(fb, FULL, f, a->title.x0, base + 2, fit, 0, 255, .5); T(fb, FULL, f, a->title.x0, base, fit, 0xFFFFFF, 255, .5); LRtext(h, "ftitle", f, a->title.x0, base, fit, strlen(fit), .5); }
    { const char *K[5] = { ccs_l10n("home.theme_shelf.fact_year"), ccs_l10n("home.theme_shelf.fact_players"), ccs_l10n("home.theme_shelf.fact_genre"), ccs_l10n("home.theme_shelf.fact_publisher"), ccs_l10n("home.theme_shelf.fact_developer") }, *IK[5] = { "year", "players", "genre", "publisher", "developer" }; const char *V[5] = { g->year, g->players, g->genre, g->publisher, g->developer };
      const font *f = &h->f[F_VT18]; int r = 0;
      for (int i = 0; i < 5 && r < 3; i++) { if (!V[i]) continue; box4 b = a->rows[r++]; int ch = b.y1 - b.y0 - 5, base = baseline_center(f, b.y0, ch);
          const image *ic = icon(h, IK[i], 24); if (ic) gfx_image(fb, FULL, ic, b.x0, b.y0, 255);
          T(fb, FULL, f, b.x0 + 46, base, K[i], 0xE6E4DE, 255, 1.5); char v[120]; text_fit(f, V[i], b.x1 - b.x0 - 46 - text_w(f, K[i], strlen(K[i]), 1.5) - 12, 1.5, v, sizeof v);
          int vw = text_w(f, v, strlen(v), 1.5); T(fb, FULL, f, b.x1 - vw, base, v, 0xFFFFFF, 255, 1.5); gfx_fill(fb, FULL, b.x0, b.y1 - 1, b.x1 - b.x0, 1, RGBA(0xFFFFFF, 56)); LR(h, "frow", b.x0, b.y0, b.x1, b.y1); } }
    if (g->ftext) { const font *f = &h->f[F_VT21]; span ln[16]; double lh = 21 * 1.4; rect clip = { a->text.x0, a->text.y0, a->text.x1, a->text.y1 }; size_t n = text_wrap(f, g->ftext, a->text.x1 - a->text.x0, 0, ln, 16);
      for (size_t i = 0; i < n; i++) text_draw(fb, NULL, clip, f, a->text.x0, baseline_in(f, a->text.y0 + i * lh, lh), g->ftext + ln[i].start, ln[i].len, RGBA(0xEFEDE7, 255), 0, 0); }
    int start = sel - 3; if (start > (int)h->n - a->ncells) start = (int)h->n - a->ncells; if (start < 0) start = 0;
    const tsprite *al = tsp(h, "arrow-l"), *ar = tsp(h, "arrow-r");
    if (al) gfx_image(fb, FULL, &al->im, al->box.x0, al->box.y0, start == 0 ? 89 : 255); if (ar) gfx_image(fb, FULL, &ar->im, ar->box.x0, ar->box.y0, start + a->ncells >= (int)h->n ? 89 : 255);
    if (al) LT(h, HT_PREV, 0, al->box.x0, al->box.y0, al->box.x1, al->box.y1); if (ar) LT(h, HT_NEXT, 0, ar->box.x0, ar->box.y0, ar->box.x1, ar->box.y1);
    for (int k = 0; k < a->ncells; k++) {   /* the shelf: whole covers, the selected one in the authored focus frame */
        int i = start + k; if (i >= (int)h->n) break; box4 c = a->cells[k], art; draw_cover(h, fb, i, c, i == sel, &art); LRI(h, "shelf-art", i, art.x0, art.y0, art.x1, art.y1); LT(h, HT_GAME, i, c.x0, c.y0, c.x1, c.y1);
        if (i == sel) { box4 f = { c.x0 - 10, c.y0 - 13, c.x1 + 10, c.y1 + 11 }; image tmp; const image *im = sprite_scaled(h, "shelf-focus", f.x0, f.y0, f.x1 - f.x0, f.y1 - f.y0, 0, &tmp);
            if (im) gfx_image(fb, FULL, im, f.x0, f.y0, h->nav.zone == Z_GAMES ? 255 : 140); img_free(&tmp); LRI(h, h->nav.zone == Z_GAMES ? "shelf-focus" : "shelf-selected", i, f.x0, f.y0, f.x1, f.y1); }
    }
}
static void sh_render(home *h, framebuffer *fb, uint64_t now) {
    shelf *a = SH(h); (void)now;
    long key = (long)h->gen;   /* every input and section change bumps it */
    if (key != a->key || h->rec || h->hitrec > 1) { sh_draw(h, &a->frame); legend_items(h, &a->frame, a->legend, 1, TH_SHELF); a->key = h->rec ? -1 : key; }
    memcpy(fb->rgb, a->frame.rgb, (size_t)fb->w * fb->h * 3);
}
static void sh_input(home *h, button b) {
    if (h->nav.zone == Z_NAV) {   /* the sidebar (vertical) */
        if (b == B_UP && h->nav.nav > 0) h->nav.nav--; else if (b == B_DOWN && h->nav.nav < 5) h->nav.nav++;
        else if (b == B_RIGHT || b == B_B) h->nav.zone = home_section_zone(h);
        else if (b == B_A) { if (h->nav.nav == 0) home_go_all(h); else if (h->nav.nav == 1) home_go_browse(h, -1); else not_yet(h, ccs_l10n(SIDE_NAME_KEY[h->nav.nav])); }
        return;
    }
    if (b == B_LEFT) { if (h->nav.sel > 0) h->nav.sel--; else { h->nav.zone = Z_NAV; h->nav.nav = home_active_nav(h); } }
    else if (b == B_RIGHT) { if (h->nav.sel < (int)h->n - 1) h->nav.sel++; }
    else if (b == B_UP) { h->nav.zone = Z_NAV; h->nav.nav = home_active_nav(h); }
    else if (b == B_A) launch_unavailable(h, h->nav.sel);
    else if (b == B_SELECT) { extern int home_open_details_sel(home *h); home_open_details_sel(h); }
}
static const dstyle SHELF_DETAILS = {
    .border = 3, .border_rgb = 0x5B1A21, .inset = 0,
    .hz = { { 0, 0x11080A, .14 }, { .28, 0x11080A, .06 }, { .40, 0x11080A, .58 }, { 1, 0x11080A, .70 } }, .vt = { { 0, 0, .20 }, { .22, 0, 0 }, { .72, 0, 0 }, { 1, 0x11080A, .72 } }, .pixelated = 0,
    .title_font = F_SILK30, .title_lh = 1.25, .title_rgb = 0xFFFFFF, .title_spacing = 0,
    .ver_bold = F_S700_15, .ver_font = F_S400_15, .meta_key = F_VT19, .meta_val = F_VT19, .meta_rowh = 27.6,
    .act_font = F_VT23, .act_radius = 6, .act_bw = 2, .act_bg = 0x1B0F12, .act_bg_a = 255, .act_border = 0x5B1A21, .act_border_a = 255,
    .desc_font = F_VT23, .desc_lh = 1.55, .desc_radius = 8, .desc_bw = 2, .desc_bg = 0x11080A, .desc_bg_a = 184, .desc_border = 0x5B1A21, .desc_border_a = 255,
    .dh_font = F_VT17, .dh_lh = 1.4, .dh_spacing = 1, .dh_bold = 1,
    .cover_radius = 6, .cover_ring = 1, .cover_ring_rgb = 0xFFFFFF, .cover_ring_a = 31, .note_font = F_S400_14 };
const theme_ops THEME_SHELF = { "featured-shelf", "Featured Shelf", sh_init, sh_fini, sh_render, sh_input, &SHELF_DETAILS, 0, NULL };   /* no scrolling title: always a full picture (K3D1-F3) */
