/* Adventure Map (N3): the illustrated overworld untouched, live labels in the authored sign plates, the marker and the walker at
 * the focused landmark, the landmark card, the information panel and the cover shelf. home-themes.js hmMap + home.css
 * .hm-adventure-map, geometry measured on the master (home-art.json adventure-map: landmarks, card, panel, shelf).
 *
 * Two zones: the shelf (Left / Right through the games, Up onto the map) and the map (Left / Right along the path between the
 * stops, Down back to the shelf, A enters a landmark, SELECT lists the destinations). The game card on the path is a stop of its own,
 * between Browse and Favorites where it stands (MAP_CARD): A there starts that game as the shelf does, SELECT opens its Game Details.
 * Without a game to show (Browse, an empty listing) the path goes past it. Covers are shown whole (N1.1); the Windows map shortcuts
 * (two folders) label their signs. */
#include "home_int.h"
#include "l10n_table.h"   /* the theme's words, from the one message source (locales/contract) */

#define NLM 6
static const char *LM_ID[NLM] = { "allgames", "browse", "favorites", "folder1", "folder2", "settings" };
#define NPATH (NLM + 1)
static const int PATH[NPATH] = { 0, 1, MAP_CARD, 2, 3, 4, 5 };   /* home-themes.js HOME_MAP_PATH: left to right as drawn */
static int path_pos(int lm) { for (int i = 0; i < NPATH; i++) if (PATH[i] == lm) return i; return 0; }
static int map_focus(const home *h) {   /* the stop that has the focus (the card only while it shows a game) */
    int k = h->nav.landmark; if (k == MAP_CARD && !home_map_card_ok(h)) return 1; return k >= 0 && k < NLM ? k : k == MAP_CARD ? k : 0; }
typedef struct { box4 sign; int cx, cy, sx, sy; } landmark;
typedef struct {
    landmark lm[NLM]; box4 card_cover, pframe, pcover, ptitle, ptags, ptext, prule, cells[12], legend; int ncells;
    char shortcut[2][80]; framebuffer frame; long key;
} map;
#define MP(h) ((map *)(h)->tstate)

static int mp_init(home *h, char *err, size_t errlen) {
    map *a = calloc(1, sizeof *a); if (!a) { snprintf(err, errlen, "out of memory"); return -1; } h->tstate = a; a->key = -1;
    const jval *g = h->geo, *lms = json_get(g, "landmarks"), *card = json_get(g, "card"), *p = json_get(g, "panel"), *sf = json_get(g, "shelf");
    if (!lms || lms->t != J_ARR || !card || !p || !sf || gbox(card, "cover", &a->card_cover) || gbox(p, "frame", &a->pframe) || gbox(p, "cover", &a->pcover) || gbox(p, "title", &a->ptitle)
        || gbox(p, "tags", &a->ptags) || gbox(p, "text", &a->ptext) || gbox(p, "rule", &a->prule) || gbox(g, "legend", &a->legend)) { snprintf(err, errlen, "adventure-map geometry incomplete"); return -1; }
    for (int k = 0; k < NLM; k++) {
        const jval *l = NULL; for (size_t i = 0; i < lms->n; i++) { const jval *id = json_get(lms->items[i], "id"); if (id && id->t == J_STR && !strcmp(id->s, LM_ID[k])) l = lms->items[i]; }
        box4 c; if (!l || gbox(l, "sign", &a->lm[k].sign)) { snprintf(err, errlen, "landmark %s missing", LM_ID[k]); return -1; }
        const jval *ce = json_get(l, "center"); a->lm[k].cx = ce && ce->n == 2 ? (int)ce->items[0]->num : (a->lm[k].sign.x0 + a->lm[k].sign.x1) / 2; a->lm[k].cy = ce && ce->n == 2 ? (int)ce->items[1]->num : a->lm[k].sign.y1 + 8;
        const jval *st = json_get(l, "stand");   /* hmStand: on the path left of the marker, below the sign (or the master's own spot) */
        if (st && st->t == J_ARR && st->n == 2) { a->lm[k].sx = (int)st->items[0]->num; a->lm[k].sy = (int)st->items[1]->num; } else { a->lm[k].sx = a->lm[k].cx - 104; a->lm[k].sy = a->lm[k].sign.y1 - 6; }
        (void)c;
    }
    const jval *cells = json_get(sf, "cells"); for (size_t i = 0; cells && i < cells->n && a->ncells < 12; i++) if (!jbox_at(cells, i, &a->cells[a->ncells])) a->ncells++;
    /* a design's control regions: the cover shelf (its frames follow its cells, its arrows are sprites); the information panel; the hints */
    for (int i = 0; i < a->ncells; i++) region_move(h, UI_GAMES, &a->cells[i]);
    box4 *pb[6] = { &a->pframe, &a->pcover, &a->ptitle, &a->ptags, &a->ptext, &a->prule }; for (int i = 0; i < 6; i++) region_move(h, UI_DETAILS, pb[i]); region_move(h, UI_HINTS, &a->legend);
    const jval *ms = json_get(h->pk, "map_shortcuts"); for (int i = 0; i < 2; i++) { const jval *v = ms && ms->t == J_ARR && (size_t)i < ms->n ? ms->items[i] : NULL; snprintf(a->shortcut[i], sizeof a->shortcut[i], "%s", v && v->t == J_STR ? v->s : ""); }
    if (h->design && h->design->has_folders) for (int i = 0; i < 2; i++) snprintf(a->shortcut[i], sizeof a->shortcut[i], "%s", h->map_folder[i] >= 0 ? h->fold[h->map_folder[i]].name : "");
    if (fb_init(&a->frame, CCS_FB_W * ccs_scale, CCS_FB_H * ccs_scale)) { snprintf(err, errlen, "out of memory"); return -1; }
    return 0;
}
static void mp_fini(home *h) { map *a = MP(h); if (!a) return; if (a->frame.rgb) fb_free(&a->frame); free(a); h->tstate = NULL; }

static const char *lm_label(map *a, int k) {
    static const char *L[NLM] = { "home.theme_map.sign_all_games", "home.theme_map.sign_browse", "home.theme_map.sign_favorites", NULL, NULL, "home.theme_map.sign_settings" };
    if (k == 3 || k == 4) return a->shortcut[k - 3][0] ? a->shortcut[k - 3] : ccs_l10n("home.theme_map.no_folder_set"); return L[k] ? ccs_l10n(L[k]) : NULL;
}
static void sprite_box(home *h, framebuffer *fb, const char *name, box4 b, int opacity, int nearest) {
    image tmp; const image *im = sprite_scaled(h, name, b.x0, b.y0, b.x1 - b.x0, b.y1 - b.y0, nearest, &tmp); if (im) gfx_image(fb, FULL, im, b.x0, b.y0, opacity); img_free(&tmp);
}
static void mp_draw(home *h, framebuffer *fb) {
    map *a = MP(h); memcpy(fb->rgb, h->scene.px, (size_t)fb->w * fb->h * 3);
    for (int k = 0; k < NLM; k++) {   /* the signs: each plate where the picture has it and never wider (All Games: the signpost), the live label
                                         fitted inside the plate (a smaller size, then cut; the full name is in Browse and the panel) */
        const char *full = lm_label(a, k); char lab[64], up[64], fit[64]; size_t L = strlen(full);
        if (L > 18) { ccs_l10n_copy(lab, 18, full); size_t e = strlen(lab); while (e && lab[e - 1] == ' ') lab[--e] = 0; snprintf(lab + e, sizeof lab - e, "\xE2\x80\xA6"); } else snprintf(lab, sizeof lab, "%s", full);
        upper(lab, up, sizeof up);
        const tsprite *ss = tsp(h, k == 0 ? "sign-start" : "sign"); box4 bb = k == 0 && ss ? ss->box : a->lm[k].sign; int bw = bb.x1 - bb.x0, bh = bb.y1 - bb.y0;
        box4 pl = k == 0 ? (box4){ bb.x0 + 3 * bw / 59, bb.y0 + 2 * bh / 31, bb.x0 + 58 * bw / 59, bb.y0 + 17 * bh / 31 }   /* the board (own_sprites.py's shapes) */
                         : (box4){ bb.x0, bb.y0 + 2 * bh / 32, bb.x0 + 106 * bw / 115, bb.y0 + 28 * bh / 32 };
        box4 ring = k == 0 ? bb : pl;   /* the focus: the signpost, or the plate */
        int foc = h->nav.zone == Z_MAP && map_focus(h) == k, act = home_landmark_active(h, k);
        sprite_box(h, fb, k == 0 ? "sign-start" : "sign", bb, 255, 1);
        if (foc) { gfx_shadow(fb, FULL, ring.x0, ring.y0, ring.x1 - ring.x0, ring.y1 - ring.y0, 11, RGBA(RED, 230)); gfx_rrect_ring(fb, FULL, ring.x0 - 3, ring.y0 - 3, ring.x1 - ring.x0 + 6, ring.y1 - ring.y0 + 6, 9, 3, RGBA(RED2, 217)); }
        static const int FS[6] = { F_PX9, F_PX8, F_PX8, F_PX7, F_PX7, F_SILK9 }; static const double SP[6] = { .3, .3, .12, .12, 0, 0 };   /* the last: the narrower pixel face */
        int pad = k == 0 ? 3 : 6, w = pl.x1 - pl.x0 - 2 * pad, fid = F_SILK9; double sp = 0; snprintf(fit, sizeof fit, "%s", up);
        int c = 0; for (; c < 6; c++) if (text_w(&h->f[FS[c]], up, strlen(up), SP[c]) <= w) { fid = FS[c]; sp = SP[c]; break; }
        if (c == 6) text_fit(&h->f[fid], up, w, sp, fit, sizeof fit);
        const font *f = &h->f[fid]; int tw = text_w(f, fit, strlen(fit), sp), x0 = pl.x0 + pad; double x = x0 + (w - tw) / 2.0; int base = baseline_center(f, pl.y0, pl.y1 - pl.y0);
        rect clip = { x0, pl.y0, x0 + w, pl.y1 };
        draw_glow_text(fb, h, fid, x, base, fit, strlen(fit), 3, RGBA(0, 255), sp);
        if (foc) draw_glow_text(fb, h, fid, x, base, fit, strlen(fit), 5, RGBA(0xFFD166, 230), sp);
        text_draw(fb, NULL, clip, f, x, base + 1, fit, strlen(fit), RGBA(0, 255), sp, 0);
        text_draw(fb, NULL, clip, f, x, base, fit, strlen(fit), RGBA(act ? 0xFFB3B7 : foc ? 0xFFD166 : 0xF6EFE2, 255), sp, 0);
        LR(h, foc ? "sign-focus" : "sign", ring.x0, ring.y0, ring.x1, ring.y1); LT(h, HT_LANDMARK, k, ring.x0, ring.y0, ring.x1, ring.y1);
    }
    int fk = map_focus(h);
    if (fk == MAP_CARD) {   /* the card's own marker, where the picture has it, with the walker beside it on the path */
        const tsprite *m = tsp(h, "marker"); box4 mb = m ? m->box : (box4){ 423, 275, 464, 300 }; int cx = (mb.x0 + mb.x1) / 2, cy = (mb.y0 + mb.y1) / 2, sx = cx - 104, sy = cy - 14;
        sprite_box(h, fb, "marker", mb, 255, 1);
        const tsprite *w = tsp(h, "hero"); if (w) { gfx_image(fb, FULL, tsp_at(w, sx, sy), sx, sy, 255); LR(h, "walker", sx, sy, sx + w->im.w, sy + w->im.h); }
    } else {
        landmark *cur = &a->lm[fk];
        sprite_box(h, fb, "marker", (box4){ cur->cx - 21, cur->cy - 12, cur->cx + 21, cur->cy + 12 }, 255, 1);
        { const tsprite *w = tsp(h, "hero"); if (w) { gfx_image(fb, FULL, tsp_at(w, cur->sx, cur->sy), cur->sx, cur->sy, 255); LR(h, "walker", cur->sx, cur->sy, cur->sx + w->im.w, cur->sy + w->im.h); } }
    }
    if (!h->n) return;
    int sel = h->nav.sel; hgame *g = &h->g[sel];
    {   /* the card: the selected game. Its stop focused: the HOME's focus glow around its frame (A starts this game). Another stop
           focused on the path: a quieter preview, so it never looks like what A acts on */
        int cfoc = h->nav.zone == Z_MAP && fk == MAP_CARD, quiet = h->nav.zone == Z_MAP && !cfoc;
        const tsprite *fr = tsp(h, "card-frame"), *pt = tsp(h, "card-pointer"); box4 fb4 = fr ? fr->box : (box4){ a->card_cover.x0 - 13, a->card_cover.y0 - 14, a->card_cover.x1 + 13, a->card_cover.y1 + 13 };
        if (cfoc) { const int E = 1 << 20; rect band[4] = { { 0, 0, E, fb4.y0 }, { 0, fb4.y1, E, E }, { 0, fb4.y0, fb4.x0, fb4.y1 }, { fb4.x1, fb4.y0, E, fb4.y1 } };
            for (int k = 0; k < 4; k++) gfx_shadow(fb, band[k], fb4.x0, fb4.y0, fb4.x1 - fb4.x0, fb4.y1 - fb4.y0, 14, RGBA(RED, 230)); }   /* outside the frame only: beside the cover the scene shows, as unfocused */
        box4 art; draw_cover(h, fb, sel, a->card_cover, 1, &art);
        if (quiet) gfx_fill(fb, FULL, art.x0, art.y0, art.x1 - art.x0, art.y1 - art.y0, RGBA(0x0A0808, 120));
        LR(h, "card-art", art.x0, art.y0, art.x1, art.y1); LT(h, HT_CARD, sel, art.x0, art.y0, art.x1, art.y1);
        if (fr) gfx_image(fb, FULL, &fr->im, fr->box.x0, fr->box.y0, 255); if (pt) gfx_image(fb, FULL, &pt->im, pt->box.x0, pt->box.y0, quiet ? 110 : 255);
        if (cfoc) { gfx_rrect_ring(fb, FULL, fb4.x0 - 4, fb4.y0 - 4, fb4.x1 - fb4.x0 + 8, fb4.y1 - fb4.y0 + 8, 9, 3, RGBA(RED2, 230)); LR(h, "card-focus", fb4.x0 - 4, fb4.y0 - 4, fb4.x1 + 4, fb4.y1 + 4); }
        else if (quiet) LR(h, "card-quiet", fb4.x0, fb4.y0, fb4.x1, fb4.y1);
    }
    gfx_fill(fb, FULL, a->pframe.x0, a->pframe.y0, a->pframe.x1 - a->pframe.x0, a->pframe.y1 - a->pframe.y0, RGBA(0x0A0808, 230));
    { const tsprite *s = tsp(h, "panel-frame"); if (s) gfx_image(fb, FULL, &s->im, s->box.x0, s->box.y0, 255); }
    { box4 art; draw_cover(h, fb, sel, a->pcover, 1, &art); LR(h, "panel-art", art.x0, art.y0, art.x1, art.y1); LT(h, HT_GAME, sel, art.x0, art.y0, art.x1, art.y1); }
    { char t[400], fit[400]; upper(g->title, t, sizeof t); static const int TF[5] = { F_PX21, F_PX19, F_PX17, F_PX15, F_PX13 };   /* .mtitle + homeFitText */
      int fid = fit_font(h, TF, 5, t, a->ptitle.x1 - a->ptitle.x0, 1); const font *f = &h->f[fid]; text_fit(f, t, a->ptitle.x1 - a->ptitle.x0, 1, fit, sizeof fit);
      int base = baseline_center(f, a->ptitle.y0, a->ptitle.y1 - a->ptitle.y0); T(fb, FULL, f, a->ptitle.x0, base + 2, fit, 0, 255, 1); T(fb, FULL, f, a->ptitle.x0, base, fit, 0xF3E7D3, 255, 1); LRtext(h, "mtitle", f, a->ptitle.x0, base, fit, strlen(fit), 1); }
    { const char *tags[3]; char ply[40]; int n = 0; if (g->genre) tags[n++] = g->genre; if (g->players) { home_players(g->players, ply, sizeof ply); tags[n++] = ply; } if (g->year) tags[n++] = g->year;
      const font *f = &h->f[F_PX7]; double x = a->ptags.x0; int hh = iround(lh_normal(f)) + 8 + 2;
      for (int i = 0; i < n; i++) { char up[120]; upper(tags[i], up, sizeof up); int w = text_w(f, up, strlen(up), .3) + 16 + 2; if (x + w > a->ptags.x1 + 40) break;
          gfx_rrect_ring(fb, FULL, iround(x), a->ptags.y0, w, hh, 0, 1, RGBA(RED2, 255)); T(fb, FULL, f, x + 9, baseline_center(f, a->ptags.y0 + 1, hh - 2), up, 0xFFB3B7, 255, .3); LR(h, "mtag", iround(x), a->ptags.y0, iround(x) + w, a->ptags.y0 + hh); x += w + 10; } }
    if (g->mblurb) { const font *f = &h->f[F_MONO14]; span ln[2]; char last[600]; size_t n = overview_clamp(f, g->mblurb, a->ptext.x1 - a->ptext.x0, 2, 0, ln, last, sizeof last); double lh = 14 * 1.5;
      for (size_t i = 0; i < n; i++) { int base = baseline_in(f, a->ptext.y0 + i * lh, lh); if (i == n - 1 && last[0]) T(fb, FULL, f, a->ptext.x0, base, last, 0xEFE7DA, 255, 0); else text_draw(fb, NULL, FULL, f, a->ptext.x0, base, g->mblurb + ln[i].start, ln[i].len, RGBA(0xEFE7DA, 255), 0, 0); } }
    gfx_fill(fb, FULL, a->prule.x0, a->prule.y0, a->prule.x1 - a->prule.x0, 2, RGBA(RED, 255));
    { const font *s = &h->f[F_SYM13]; int sw = text_w(s, "\xE2\x98\x85", 3, 0); T(fb, FULL, s, (a->prule.x0 + a->prule.x1) / 2.0 - sw / 2.0, baseline_normal(s, a->prule.y0 - 9), "\xE2\x98\x85", RED2, 255, 0); }
    int start = sel - 3; if (start > (int)h->n - a->ncells) start = (int)h->n - a->ncells; if (start < 0) start = 0;
    const tsprite *al = tsp(h, "arrow-l"), *ar = tsp(h, "arrow-r");
    if (al) gfx_image(fb, FULL, &al->im, al->box.x0, al->box.y0, start == 0 ? 89 : 255); if (ar) gfx_image(fb, FULL, &ar->im, ar->box.x0, ar->box.y0, start + a->ncells >= (int)h->n ? 89 : 255);
    if (al) LT(h, HT_PREV, 0, al->box.x0, al->box.y0, al->box.x1, al->box.y1); if (ar) LT(h, HT_NEXT, 0, ar->box.x0, ar->box.y0, ar->box.x1, ar->box.y1);
    for (int k = 0; k < a->ncells; k++) {   /* the shelf: whole covers with the title band, the selected one in the authored focus frame */
        int i = start + k; if (i >= (int)h->n) break; box4 c = a->cells[k], art; draw_cover(h, fb, i, c, i == sel, &art);
        const font *f = &h->f[F_PX7]; char up[300], fit[300]; upper(h->g[i].title, up, sizeof up); text_fit(f, up, c.x1 - c.x0 - 14, 0, fit, sizeof fit); int bandh = 5 + iround(f->px * 1.5) + 5;
        stop band[2] = { { 0, 0, .78 }, { 1, 0, 0 } }; gfx_gradient(fb, FULL, c.x0, c.y0, c.x1 - c.x0, bandh, 1, band, 2);
        int base = baseline_in(f, c.y0 + 5, f->px * 1.5); T(fb, FULL, f, c.x0 + 7, base + 1, fit, 0, 255, 0); T(fb, FULL, f, c.x0 + 7, base, fit, 0xFFFFFF, 255, 0);
        box4 fr = { c.x0 - 10, c.y0 - 16, c.x1 + 10, c.y1 + 16 };
        if (i == sel) { sprite_box(h, fb, "shelf-focus", fr, h->nav.zone == Z_GAMES ? 255 : 153, 1); LRI(h, h->nav.zone == Z_GAMES ? "shelf-focus" : "shelf-selected", i, fr.x0, fr.y0, fr.x1, fr.y1); }
        else sprite_box(h, fb, "shelf-frame", fr, 255, 1);
        LRI(h, "shelf-art", i, art.x0, art.y0, art.x1, art.y1); LT(h, HT_GAME, i, c.x0, c.y0, c.x1, c.y1);
    }
}
static void mp_render(home *h, framebuffer *fb, uint64_t now) {
    map *a = MP(h); (void)now;
    long key = (long)h->gen;   /* every input and section change bumps it */
    if (key != a->key || h->rec || h->hitrec > 1) { mp_draw(h, &a->frame); legend_items(h, &a->frame, a->legend, 1, TH_MAP); a->key = h->rec ? -1 : key; }
    memcpy(fb->rgb, a->frame.rgb, (size_t)fb->w * fb->h * 3);
}
static void mp_input(home *h, button b) {
    if (h->nav.zone == Z_MAP) {   /* HOME_MAP_NEIGHBORS: the path runs left to right through the six signs and the game card */
        h->nav.landmark = map_focus(h);
        if (b == B_LEFT || b == B_RIGHT) { int d = b == B_LEFT ? -1 : 1, p = path_pos(h->nav.landmark) + d;
            if (p >= 0 && p < NPATH && PATH[p] == MAP_CARD && !home_map_card_ok(h)) p += d;   /* no game shown: past the card */
            if (p >= 0 && p < NPATH) h->nav.landmark = PATH[p]; }
        else if (b == B_DOWN || b == B_B) h->nav.zone = home_section_zone(h);
        else if (h->nav.landmark == MAP_CARD) {   /* the card: the selected game, exactly as on the shelf */
            if (b == B_A) launch_unavailable(h, h->nav.sel);
            else if (b == B_SELECT) { extern int home_open_details_sel(home *h); if (!home_open_details_sel(h)) h->nav.dzone = Z_MAP; } }
        else if (b == B_SELECT) { extern void home_open_mapdest(home *h); home_open_mapdest(h); }
        else if (b == B_A) { int k = h->nav.landmark;
            if (k == 0) home_go_all(h);
            else if (k == 1) home_go_browse(h, -1);
            else if (k == 3 || k == 4) { if (h->map_folder[k - 3] >= 0) home_go_folder(h, h->map_folder[k - 3]); else notice(h, ccs_l10n("home.theme_map.no_folder_title"), ccs_l10n("home.theme_map.no_folder_text")); }
            else not_yet(h, ccs_l10n(k == 2 ? "home.native_shared.item_favorites" : "home.native_shared.item_settings"));
            h->nav.landmark = k; }
        return;
    }
    if (b == B_LEFT) { if (h->nav.sel > 0) h->nav.sel--; } else if (b == B_RIGHT) { if (h->nav.sel < (int)h->n - 1) h->nav.sel++; }
    else if (b == B_UP) h->nav.zone = Z_MAP;
    else if (b == B_A) launch_unavailable(h, h->nav.sel);
    else if (b == B_SELECT) { extern int home_open_details_sel(home *h); home_open_details_sel(h); }
}
static const dstyle MAP_DETAILS = {
    .border = 4, .border_rgb = 0x6B4A2B, .inset = 2, .inset_rgb = RED2,
    .hz = { { 0, 0x100A08, .14 }, { .28, 0x100A08, .06 }, { .40, 0x100A08, .60 }, { 1, 0x100A08, .72 } }, .vt = { { 0, 0, .20 }, { .22, 0, 0 }, { .72, 0, 0 }, { 1, 0x100A08, .72 } }, .pixelated = 1,
    .title_font = F_PX22, .title_lh = 1.4, .title_rgb = 0xF4E9D6, .title_spacing = 0,
    .ver_bold = F_S700_15, .ver_font = F_S400_15, .meta_key = F_MONO700_16, .meta_val = F_MONO16, .meta_rowh = 23.2,
    .act_font = F_MONO20, .act_radius = 3, .act_bw = 3, .act_bg = 0x100A08, .act_bg_a = 230, .act_border = 0x6B4A2B, .act_border_a = 255,
    .desc_font = F_MONO19, .desc_lh = 1.55, .desc_radius = 3, .desc_bw = 3, .desc_bg = 0x100A08, .desc_bg_a = 204, .desc_border = 0x6B4A2B, .desc_border_a = 255,
    .dh_font = F_MONO700_13, .dh_lh = 1.4, .dh_spacing = 1.6, .dh_bold = 0,
    .cover_radius = 2, .cover_ring = 3, .cover_ring_rgb = 0x6B4A2B, .cover_ring_a = 255, .note_font = F_S400_14 };
const theme_ops THEME_MAP = { "adventure-map", "Adventure Map", mp_init, mp_fini, mp_render, mp_input, &MAP_DETAILS, 1, NULL };   /* no scrolling title: always a full picture (K3D1-F3) */
