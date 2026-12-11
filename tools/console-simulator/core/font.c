/* Baked font atlases (font/<name>.ccsf, written by adapter/native_home_pack.py): per-glyph 8-bit coverage, bearings and
 * advances in 1/64 px at one exact pixel size, plus the line metrics the browser uses for line-height: normal. Text is UTF-8. A
 * codepoint the atlas lacks comes from the shared fallback pages when the font uses a page set (font_use_pages), else it draws as an
 * outlined box (where the atlas has a '?', which it used to draw). Letter spacing and the synthetic italic follow the CSS the browser
 * HOME uses. */
#include "home.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static uint32_t rd32(const uint8_t *p) { return (uint32_t)p[0] | ((uint32_t)p[1] << 8) | ((uint32_t)p[2] << 16) | ((uint32_t)p[3] << 24); }
static uint16_t rd16(const uint8_t *p) { return (uint16_t)(p[0] | (p[1] << 8)); }

/* read_max: the ccs_read_file limit; *size: the file's size */
static int font_read(font *f, const char *path, size_t read_max, size_t *size, char *err, size_t errlen) {
    memset(f, 0, sizeof *f); uint8_t *b; size_t n;
    if (ccs_read_file(path, &b, &n, read_max)) { snprintf(err, errlen, "cannot read font %s", path); return -1; }
    if (size) *size = n;
    if (n < 34 || memcmp(b, "CCSF2\0", 6)) { free(b); snprintf(err, errlen, "not a CCSF2 font: %s", path); return -2; }
    const uint8_t *p = b + 6; f->px = (int)rd32(p); f->ascent = (int)rd32(p + 4); f->descent = (int)rd32(p + 8); f->gap = (int)rd32(p + 12); uint32_t ng = rd32(p + 16), nk = rd32(p + 20); p += 24;
    if ((size_t)(p - b) + (size_t)ng * 20 + (size_t)nk * 12 + 4 > n) { free(b); snprintf(err, errlen, "truncated font %s", path); return -3; }
    f->g = calloc(ng ? ng : 1, sizeof *f->g); f->n = ng;
    for (uint32_t i = 0; i < ng; i++, p += 20) { glyph *g = &f->g[i]; g->cp = rd32(p); g->adv = (int32_t)rd32(p + 4); g->x0 = (int16_t)rd16(p + 8); g->y0 = (int16_t)rd16(p + 10); g->w = rd16(p + 12); g->h = rd16(p + 14); g->off = rd32(p + 16); }
    p += (size_t)nk * 12;   /* kerning pairs: none baked yet */
    f->nbits = rd32(p); p += 4;
    if ((size_t)(p - b) + f->nbits > n) { free(b); free(f->g); f->g = NULL; snprintf(err, errlen, "truncated glyph data in %s", path); return -3; }
    f->bits = malloc(f->nbits ? f->nbits : 1); memcpy(f->bits, p, f->nbits); free(b);
    for (uint32_t i = 0; i < ng; i++) if ((size_t)f->g[i].off + (size_t)f->g[i].w * f->g[i].h > f->nbits) { snprintf(err, errlen, "glyph outside the atlas in %s", path); font_free(f); return -4; }
    return 0;
}
int font_load(font *f, const char *path, char *err, size_t errlen) { return font_read(f, path, 16u << 20, NULL, err, errlen); }
void font_free(font *f) { free(f->g); free(f->bits); f->g = NULL; f->bits = NULL; if (f->hi) { font_free(f->hi); free(f->hi); f->hi = NULL; } }   /* f->pages belongs to the caller */

uint32_t utf8_next(const char **s) {
    const uint8_t *p = (const uint8_t *)*s; uint32_t c = *p;
    if (c < 0x80) { *s += 1; return c; }
    int n = c >= 0xF0 ? 3 : c >= 0xE0 ? 2 : c >= 0xC0 ? 1 : 0; if (!n) { *s += 1; return 0xFFFD; }
    c &= 0x3F >> n; for (int i = 1; i <= n; i++) { if ((p[i] & 0xC0) != 0x80) { *s += i; return 0xFFFD; } c = (c << 6) | (p[i] & 0x3F); }
    *s += n + 1; return c;
}
/* the render check (design_check.c) only: text left out of the picture, each drawn text measured against the picture without text,
   characters a face has no glyph for reported. NULL / 0 everywhere else: nothing here changes a frame */
int ccs_text_off, ccs_text_label; const uint8_t *ccs_text_bg; ccs_text_rec_fn ccs_text_rec; ccs_missing_glyph_fn ccs_missing_glyph; void (*ccs_overlay_begin)(void);
static const uint16_t LIN[256] = {0,20,40,60,80,99,119,139,159,179,199,219,241,264,288,313,340,367,396,427,458,491,526,562,599,637,677,718,761,805,851,898,947,997,1048,1101,1156,1212,1270,1330,1391,1453,1517,1583,1651,1720,1790,1863,1937,2013,2090,2170,2250,2333,2418,2504,2592,2681,2773,2866,2961,3058,3157,3258,3360,3464,3570,3678,3788,3900,4014,4129,4247,4366,4488,4611,4736,4864,4993,5124,5257,5392,5530,5669,5810,5953,6099,6246,6395,6547,6700,6856,7014,7174,7335,7500,7666,7834,8004,8177,8352,8528,8708,8889,9072,9258,9445,9635,9828,10022,10219,10417,10619,10822,11028,11235,11446,11658,11873,12090,12309,12530,12754,12980,13209,13440,13673,13909,14146,14387,14629,14874,15122,15371,15623,15878,16135,16394,16656,16920,17187,17456,17727,18001,18277,18556,18837,19121,19407,19696,19987,20281,20577,20876,21177,21481,21787,22096,22407,22721,23038,23357,23678,24002,24329,24658,24990,25325,25662,26001,26344,26688,27036,27386,27739,28094,28452,28813,29176,29542,29911,30282,30656,31033,31412,31794,32179,32567,32957,33350,33745,34143,34544,34948,35355,35764,36176,36591,37008,37429,37852,38278,38706,39138,39572,40009,40449,40891,41337,41785,42236,42690,43147,43606,44069,44534,45002,45473,45947,46423,46903,47385,47871,48359,48850,49344,49841,50341,50844,51349,51858,52369,52884,53401,53921,54445,54971,55500,56032,56567,57105,57646,58190,58737,59287,59840,60396,60955,61517,62082,62650,63221,63795,64372,64952,65535};
uint32_t ccs_luminance(uint32_t rgb) { return (13933u * LIN[(rgb >> 16) & 255] + 46871u * LIN[(rgb >> 8) & 255] + 4732u * LIN[rgb & 255]) >> 16; }   /* 0.2126, 0.7152, 0.0722 of 65536 */
int ccs_contrast10(uint32_t a, uint32_t b) { uint32_t x = ccs_luminance(a), y = ccs_luminance(b), hi = x > y ? x : y, lo = x > y ? y : x; return (int)(((uint64_t)hi + 3277u) * 10u / ((uint64_t)lo + 3277u)); }   /* (L1 + 0.05) / (L2 + 0.05), times ten */
static const glyph *own(const font *f, uint32_t cp) {
    size_t lo = 0, hi = f->n; while (lo < hi) { size_t m = (lo + hi) / 2; if (f->g[m].cp < cp) lo = m + 1; else hi = m; }
    return lo < f->n && f->g[lo].cp == cp ? &f->g[lo] : NULL;
}
int font_has(const font *f, uint32_t cp) { return own(f, cp) != NULL; }

/* ---------- shared fallback pages (tools/companion/native_home/pages.py writes them) ----------
 * <dir>/pages.idx (little-endian): "CCSPAGE1", u32 ncp, u32 ntiers, u32 cp[ncp] strictly ascending (the set's characters, the same
 * in every tier), then per tier u32 px, u32 base_px (the 1x tier it draws for; px itself for a 1x tier), u32 scale (1 or 2),
 * u32 npages, and per page u32 first, u32 count (cp[first .. first + count - 1], pages in order without gaps), u32 bytes (the file's
 * size), char name[24] (NUL-padded file name in <dir>). Each page is a CCSF2 atlas of exactly its characters, at most
 * FONT_PAGE_MAX_BYTES. Only the index is read when a set opens; a page is read the first time one of its characters is measured or
 * drawn, and memory for pages stays within the set's cap: before a page is read, the pages used least recently are let go. */
#define PAGES_MAGIC "CCSPAGE1"
#define PAGES_INDEX_MAX (1u << 20)
#define PAGES_MAX_TIERS 16
#define PAGES_MAX_PER_TIER 64
#define PAGE_NAME 24
typedef struct { uint32_t first, count, bytes; char name[PAGE_NAME + 1]; int state; uint64_t used; size_t mem; font f; } fp_page;   /* state: 0 not read, 1 read, -1 unusable */
typedef struct { int px, base, scale, n; fp_page *pg; } fp_tier;
struct font_pages {
    char dir[1024]; uint32_t *cp, ncp; fp_tier t[PAGES_MAX_TIERS]; int nt;
    size_t cap, index_bytes, page_bytes, peak; uint64_t clock; unsigned loads, evictions, failures;
};

static void pages_err(char *err, size_t errlen, const char *dir, const char *why) { if (err && errlen) snprintf(err, errlen, "font pages %s: %s", dir, why); }
static int name_ok(const char *s) {
    size_t n = strlen(s); if (n < 6 || n > PAGE_NAME - 1 || s[0] == '.' || strcmp(s + n - 5, ".ccsf")) return 0;
    for (; *s; s++) if (!((*s >= 'a' && *s <= 'z') || (*s >= 'A' && *s <= 'Z') || (*s >= '0' && *s <= '9') || *s == '-' || *s == '_' || *s == '.')) return 0;
    return 1;
}
font_pages *font_pages_open(const char *dir, size_t cap, char *err, size_t errlen) {
    char path[1100]; uint8_t *b; size_t n;
    if (!dir || !*dir || strlen(dir) >= sizeof ((font_pages *)0)->dir) { pages_err(err, errlen, dir ? dir : "", "no folder"); return NULL; }
    snprintf(path, sizeof path, "%s/pages.idx", dir);
    if (ccs_read_file(path, &b, &n, PAGES_INDEX_MAX)) { pages_err(err, errlen, dir, "cannot read pages.idx"); return NULL; }
    font_pages *P = calloc(1, sizeof *P); const char *why = NULL;
    if (!P) { free(b); pages_err(err, errlen, dir, "out of memory"); return NULL; }
    snprintf(P->dir, sizeof P->dir, "%s", dir); P->cap = cap && cap < FONT_PAGES_CAP ? cap : FONT_PAGES_CAP;
    const uint8_t *p = b, *e = b + n;
    if (n < 16 || memcmp(p, PAGES_MAGIC, 8)) { why = "not a CCSPAGE1 index"; goto bad; }
    uint32_t nt = rd32(p + 12); P->ncp = rd32(p + 8); p += 16;
    if (!P->ncp || P->ncp > (n - 16) / 4 || nt < 1 || nt > PAGES_MAX_TIERS) { why = "bad counts"; goto bad; }
    P->nt = (int)nt;
    P->cp = malloc((size_t)P->ncp * 4); if (!P->cp) { why = "out of memory"; goto bad; }
    for (uint32_t i = 0; i < P->ncp; i++, p += 4) { P->cp[i] = rd32(p); if (P->cp[i] > 0x10FFFF || (i && P->cp[i] <= P->cp[i - 1])) { why = "code points not ascending"; goto bad; } }
    for (int k = 0; k < P->nt; k++) {
        fp_tier *t = &P->t[k]; if (e - p < 16) { why = "truncated"; goto bad; }
        t->px = (int)rd32(p); t->base = (int)rd32(p + 4); t->scale = (int)rd32(p + 8); t->n = (int)rd32(p + 12); p += 16;
        if (t->px < 4 || t->px > 512 || (t->scale != 1 && t->scale != 2) || t->base * t->scale != t->px || t->n < 1 || t->n > PAGES_MAX_PER_TIER) { why = "bad tier"; goto bad; }
        for (int j = 0; j < k; j++) if (P->t[j].px == t->px && P->t[j].scale == t->scale) { why = "tier listed twice"; goto bad; }
        t->pg = calloc((size_t)t->n, sizeof *t->pg); if (!t->pg) { why = "out of memory"; goto bad; }
        uint32_t next = 0;
        for (int i = 0; i < t->n; i++, p += 12 + PAGE_NAME) {
            fp_page *pg = &t->pg[i]; if (e - p < 12 + PAGE_NAME) { why = "truncated"; goto bad; }
            pg->first = rd32(p); pg->count = rd32(p + 4); pg->bytes = rd32(p + 8); memcpy(pg->name, p + 12, PAGE_NAME); pg->name[PAGE_NAME] = 0;
            if (pg->first != next || !pg->count || pg->count > P->ncp - next || pg->bytes < 34 || pg->bytes > FONT_PAGE_MAX_BYTES || !name_ok(pg->name)) { why = "bad page"; goto bad; }
            next += pg->count;
        }
        if (next != P->ncp) { why = "a tier does not hold every character"; goto bad; }
    }
    if (p != e) { why = "trailing bytes"; goto bad; }
    for (int k = 0; k < P->nt; k++) { int found = P->t[k].scale == 1; for (int j = 0; j < P->nt && !found; j++) found = P->t[j].scale == 1 && P->t[j].px == P->t[k].base; if (!found) { why = "a scaled tier without its 1x tier"; goto bad; } }
    free(b);
    P->index_bytes = sizeof *P + (size_t)P->ncp * 4; for (int k = 0; k < P->nt; k++) P->index_bytes += (size_t)P->t[k].n * sizeof(fp_page);
    return P;
bad:
    free(b); pages_err(err, errlen, dir, why); font_pages_close(P); return NULL;
}
void font_pages_close(font_pages *P) {
    if (!P) return;
    for (int k = 0; k < P->nt; k++) { if (P->t[k].pg) for (int i = 0; i < P->t[k].n; i++) font_free(&P->t[k].pg[i].f); free(P->t[k].pg); }
    free(P->cp); free(P);
}
void font_use_pages(font *f, font_pages *P) { f->pages = P; }
size_t font_pages_resident(const font_pages *P) { return P ? P->index_bytes + P->page_bytes : 0; }
size_t font_pages_describe(const font_pages *P, char *out, size_t n) {
    size_t k = 0; if (!out || !n) return 0; out[0] = 0;
#define PUT(...) do { if (k < n) { int r = snprintf(out + k, n - k, __VA_ARGS__); if (r > 0) k += (size_t)r; } } while (0)
    if (!P) { PUT("{\"open\":false}"); return k < n ? k : n - 1; }
    PUT("{\"open\":true,\"chars\":%u,\"cap\":%zu,\"index_bytes\":%zu,\"page_bytes\":%zu,\"resident\":%zu,\"peak\":%zu,\"loads\":%u,\"evictions\":%u,\"failures\":%u,\"tiers\":[",
        P->ncp, P->cap, P->index_bytes, P->page_bytes, font_pages_resident(P), P->peak, P->loads, P->evictions, P->failures);
    for (int t = 0; t < P->nt; t++) {
        PUT("%s{\"px\":%d,\"base\":%d,\"scale\":%d,\"pages\":%d,\"read\":[", t ? "," : "", P->t[t].px, P->t[t].base, P->t[t].scale, P->t[t].n);
        int first = 1; for (int i = 0; i < P->t[t].n; i++) if (P->t[t].pg[i].state == 1) { PUT("%s%d", first ? "" : ",", i); first = 0; }
        PUT("]}");
    }
    PUT("]}");
#undef PUT
    return k < n ? k : n - 1;
}
/* the 1x tier nearest to px (a tie: the smaller); with scale 2 that tier's twice-size tier (NULL when the set has none) */
static fp_tier *tier_for(font_pages *P, int px, int scale) {
    fp_tier *best = NULL;
    for (int k = 0; k < P->nt; k++) { fp_tier *t = &P->t[k]; if (t->scale != 1) continue;
        int d = t->px > px ? t->px - px : px - t->px, bd = best ? (best->px > px ? best->px - px : px - best->px) : 0;
        if (!best || d < bd || (d == bd && t->px < best->px)) best = t; }
    if (!best || scale == 1) return best;
    for (int k = 0; k < P->nt; k++) if (P->t[k].scale == scale && P->t[k].base == best->px) return &P->t[k];
    return NULL;
}
static void page_drop(font_pages *P, fp_page *pg) { font_free(&pg->f); memset(&pg->f, 0, sizeof pg->f); P->page_bytes -= pg->mem; pg->mem = 0; pg->state = 0; }
static int page_read(font_pages *P, const fp_tier *t, fp_page *pg) {
    if (pg->bytes > P->cap) { pg->state = -1; P->failures++; return -1; }
    while (P->page_bytes + pg->bytes > P->cap) {   /* room first: the page used least recently goes */
        fp_page *lru = NULL;
        for (int k = 0; k < P->nt; k++) for (int i = 0; i < P->t[k].n; i++) { fp_page *q = &P->t[k].pg[i]; if (q->state == 1 && (!lru || q->used < lru->used)) lru = q; }
        if (!lru) break;
        page_drop(P, lru); P->evictions++;
    }
    char path[1100], e[200]; size_t size = 0; snprintf(path, sizeof path, "%s/%s", P->dir, pg->name);
    int bad = font_read(&pg->f, path, (size_t)FONT_PAGE_MAX_BYTES + 1, &size, e, sizeof e) != 0;
    if (!bad) bad = size != pg->bytes || pg->f.px != t->px || pg->f.n != pg->count;
    for (uint32_t i = 0; !bad && i < pg->count; i++) bad = pg->f.g[i].cp != P->cp[pg->first + i];   /* exactly the characters the index lists */
    if (bad) { font_free(&pg->f); memset(&pg->f, 0, sizeof pg->f); pg->state = -1; P->failures++; return -1; }
    pg->state = 1; pg->mem = (size_t)pg->f.nbits + (size_t)pg->f.n * sizeof(glyph); P->page_bytes += pg->mem; P->loads++;
    if (P->index_bytes + P->page_bytes > P->peak) P->peak = P->index_bytes + P->page_bytes;
    return 0;
}
/* cp at the tier for a face of px pixels at the given scale: a copy of its record and its coverage (valid until the next lookup in
   this set, which may let the page go). A character outside the set reads nothing. */
static int pages_find(font_pages *P, int px, int scale, uint32_t cp, glyph *out, const uint8_t **bits) {
    size_t lo = 0, hi = P->ncp; while (lo < hi) { size_t m = (lo + hi) / 2; if (P->cp[m] < cp) lo = m + 1; else hi = m; }
    if (lo >= P->ncp || P->cp[lo] != cp) return 0;
    fp_tier *t = tier_for(P, px, scale); if (!t) return 0;
    int a = 0, z = t->n - 1; while (a < z) { int m = (a + z + 1) / 2; if (t->pg[m].first <= lo) a = m; else z = m - 1; }
    fp_page *pg = &t->pg[a];
    if (pg->state == 0) page_read(P, t, pg);
    if (pg->state != 1) return 0;
    const glyph *g = &pg->f.g[lo - pg->first]; pg->used = ++P->clock;
    *out = *g; *bits = pg->f.bits + g->off; return 1;
}

/* the replacement for a character neither the atlas nor its pages draw: an outlined box standing on the baseline, 0.5 em wide and
   0.7 em (the capital height) high, a stroke of px / 16 (at least 1 px), about 0.08 em of space on each side. slot 0: the face's
   own size, slot 1: the size drawn at ccs_scale */
#define BOX_MAX_PX 256
static uint8_t box_bits[2][(BOX_MAX_PX * 5 + 5) / 10 * ((BOX_MAX_PX * 7 + 5) / 10)];
static void box_glyph(int px, int slot, glyph *out, const uint8_t **bits) {
    if (px < 4) px = 4; if (px > BOX_MAX_PX) px = BOX_MAX_PX;
    int w = (px * 5 + 5) / 10, h = (px * 7 + 5) / 10, t = (px + 8) / 16, side = (px * 8 + 50) / 100; if (t < 1) t = 1; if (side < 1) side = 1;
    uint8_t *b = box_bits[slot];
    for (int r = 0; r < h; r++) for (int q = 0; q < w; q++) b[r * w + q] = (r < t || r >= h - t || q < t || q >= w - t) ? 255 : 0;
    out->cp = 0x25A1; out->adv = (int32_t)(w + 2 * side) * 64; out->x0 = (int16_t)side; out->y0 = (int16_t)-h; out->w = (uint16_t)w; out->h = (uint16_t)h; out->off = 0; *bits = b;
}

/* the glyph f draws for cp, in this order: its own; the space for a no-break space; the shared page's at f's tier; the box where f
   has a '?' (G_NONE: nothing drawn, as for a face without '?', such as the geometric symbols). Never a page for a glyph f has. */
enum { G_NONE, G_OWN, G_PAGE, G_BOX };
static int find(const font *f, uint32_t cp, glyph *out, const uint8_t **bits) {
    const glyph *g = own(f, cp); if (!g && cp == 0xA0) g = own(f, ' ');
    if (g) { *out = *g; *bits = f->bits + g->off; return G_OWN; }
    if (f->pages && pages_find(f->pages, f->px, 1, cp, out, bits)) return G_PAGE;
    if (ccs_missing_glyph && cp != '?' && cp >= 0x20) ccs_missing_glyph(f, cp);
    if (cp == '?' || !own(f, '?')) return G_NONE;
    box_glyph(f->px, 0, out, bits); return G_BOX;
}
int text_w(const font *f, const char *s, size_t len, double spacing) {
    const char *e = s + len; int64_t pen = 0; int ls = (int)(spacing * 64 + 0.5); glyph g; const uint8_t *b;
    while (s < e && *s) { if (find(f, utf8_next(&s), &g, &b)) pen += g.adv; pen += ls; }
    return (int)((pen + 32) >> 6);
}
static void put(framebuffer *fb, mask *m, int xx, int yy, int v, color c) {
    if (m) { if (xx >= m->x && xx < m->x + m->w && yy >= m->y && yy < m->y + m->h) { uint8_t *d = m->a + (size_t)(yy - m->y) * m->w + (xx - m->x); int nv = *d + v * (255 - *d) / 255; *d = (uint8_t)(nv > 255 ? 255 : nv); } }
    else if (xx >= 0 && yy >= 0 && xx < fb->w && yy < fb->h) {
        uint8_t *d = fb->rgb + ((size_t)yy * fb->w + xx) * 3; int a = c.a * v / 255;
        d[0] = (uint8_t)((d[0] * (255 - a) + ((c.rgb >> 16) & 255) * a + 127) / 255); d[1] = (uint8_t)((d[1] * (255 - a) + ((c.rgb >> 8) & 255) * a + 127) / 255); d[2] = (uint8_t)((d[2] * (255 - a) + (c.rgb & 255) * a + 127) / 255);
    } }
/* ccs_scale > 1: the pen moves by this font's advances (the stage layout), each glyph is drawn from the high-resolution atlas at the
   pen times the scale (for a page glyph: the twice-size tier; for the box: the box at the scaled size), or this font's own glyph with
   every pixel doubled when there is none */
static int text_draw_scaled(framebuffer *fb, mask *m, rect clip, const font *f, double x, int y, const char *s, size_t len, color c, double spacing, double shear) {
    const int S = ccs_scale; const char *e = s + len; int64_t pen = (int64_t)(x * 64 + (x >= 0 ? 0.5 : -0.5)); int ls = (int)(spacing * 64 + 0.5), Y = y * S;
    rect cl = { clip.x0 * S, clip.y0 * S, clip.x1 * S, clip.y1 * S };
    while (s < e && *s) {
        uint32_t cp = utf8_next(&s); glyph g, hg; const uint8_t *gsrc, *hsrc; int kind = find(f, cp, &g, &gsrc); if (!kind) continue;
        int hi = kind == G_OWN ? f->hi && find(f->hi, cp, &hg, &hsrc) != G_NONE
               : kind == G_PAGE ? pages_find(f->pages, f->px, S, cp, &hg, &hsrc) : (box_glyph(f->px * S, 1, &hg, &hsrc), 1);
        if (hi) {
            int gx = (int)((pen * S + 32) >> 6) + hg.x0, gy = Y + hg.y0; const uint8_t *src = hsrc;
            for (int r = 0; r < hg.h; r++) { int yy = gy + r; if (yy < cl.y0 || yy >= cl.y1) continue; int sh = shear > 0 ? (int)(shear * (Y - yy) + (Y - yy >= 0 ? 0.5 : -0.5)) : 0;
                for (int q = 0; q < hg.w; q++) { int v = src[r * hg.w + q]; if (!v) continue; int xx = gx + q + sh; if (xx < cl.x0 || xx >= cl.x1) continue; put(fb, m, xx, yy, v, c); } }
        } else {
            if (kind == G_PAGE) find(f, cp, &g, &gsrc);   /* the scaled lookup may have let this glyph's page go: read it again */
            int gx = (int)((pen + 32) >> 6) + g.x0, gy = y + g.y0; const uint8_t *src = gsrc;
            for (int r = 0; r < g.h; r++) for (int q = 0; q < g.w; q++) { int v = src[r * g.w + q]; if (!v) continue;
                for (int j = 0; j < S; j++) { int yy = (gy + r) * S + j; if (yy < cl.y0 || yy >= cl.y1) continue; int sh = shear > 0 ? (int)(shear * (Y - yy) + (Y - yy >= 0 ? 0.5 : -0.5)) : 0;
                    for (int i = 0; i < S; i++) { int xx = (gx + q) * S + i + sh; if (xx < cl.x0 || xx >= cl.x1) continue; put(fb, m, xx, yy, v, c); } } }
        }
        pen += g.adv + ls;
    }
    return (int)((pen + 32) >> 6);
}
int text_draw(framebuffer *fb, mask *m, rect clip, const font *f, double x, int y, const char *s, size_t len, color c, double spacing, double shear) {
    if (ccs_scale > 1) return text_draw_scaled(fb, m, clip, f, x, y, s, len, c, spacing, shear);
    const char *s0 = s, *e = s + len; int64_t pen = (int64_t)(x * 64 + (x >= 0 ? 0.5 : -0.5)); int ls = (int)(spacing * 64 + 0.5);
    glyph gl; const glyph *g = &gl; const uint8_t *gsrc;
    if (ccs_text_off) { while (s < e && *s) { if (find(f, utf8_next(&s), &gl, &gsrc)) pen += g->adv + ls; } return (int)((pen + 32) >> 6); }
    int probe = ccs_text_bg && ccs_text_rec && !m && fb && fb->w == CCS_FB_W && fb->h == CCS_FB_H && c.a >= 128 && c.rgb != 0;
    uint16_t hist[64]; int npx = 0, bx0 = 1 << 20, by0 = 1 << 20, bx1 = -1, by1 = -1; if (probe) memset(hist, 0, sizeof hist);
    while (s < e && *s) {
        if (!find(f, utf8_next(&s), &gl, &gsrc)) continue;
        if (probe) { int gx = (int)((pen + 32) >> 6) + g->x0, gy = y + g->y0; const uint8_t *src = gsrc;
            for (int r = 0; r < g->h; r++) { int yy = gy + r; if (yy < clip.y0 || yy >= clip.y1 || yy < 0 || yy >= CCS_FB_H) continue;
                for (int q = 0; q < g->w; q++) { int xx = gx + q; if (src[r * g->w + q] < 128 || xx < clip.x0 || xx >= clip.x1 || xx < 0 || xx >= CCS_FB_W) continue;
                    const uint8_t *bg = ccs_text_bg + ((size_t)yy * CCS_FB_W + xx) * 3; int k = ccs_contrast10(c.rgb, (uint32_t)bg[0] << 16 | (uint32_t)bg[1] << 8 | bg[2]); hist[k > 63 ? 63 : k]++; npx++;
                    if (xx < bx0) bx0 = xx; if (yy < by0) by0 = yy; if (xx > bx1) bx1 = xx; if (yy > by1) by1 = yy; } } }
        int gx = (int)((pen + 32) >> 6) + g->x0, gy = y + g->y0; const uint8_t *src = gsrc;
        for (int r = 0; r < g->h; r++) {
            int yy = gy + r; if (yy < clip.y0 || yy >= clip.y1) continue;
            int sh = shear > 0 ? (int)(shear * (y - yy) + (y - yy >= 0 ? 0.5 : -0.5)) : 0;
            for (int q = 0; q < g->w; q++) {
                int v = src[r * g->w + q]; if (!v) continue; int xx = gx + q + sh; if (xx < clip.x0 || xx >= clip.x1) continue;
                if (m) { if (xx >= m->x && xx < m->x + m->w && yy >= m->y && yy < m->y + m->h) { uint8_t *d = m->a + (size_t)(yy - m->y) * m->w + (xx - m->x); int nv = *d + v * (255 - *d) / 255; *d = (uint8_t)(nv > 255 ? 255 : nv); } }
                else if (xx >= 0 && yy >= 0 && xx < fb->w && yy < fb->h) {
                    uint8_t *d = fb->rgb + ((size_t)yy * fb->w + xx) * 3; int a = c.a * v / 255;
                    d[0] = (uint8_t)((d[0] * (255 - a) + ((c.rgb >> 16) & 255) * a + 127) / 255); d[1] = (uint8_t)((d[1] * (255 - a) + ((c.rgb >> 8) & 255) * a + 127) / 255); d[2] = (uint8_t)((d[2] * (255 - a) + (c.rgb & 255) * a + 127) / 255);
                }
            }
        }
        pen += g->adv + ls;
    }
    if (probe && npx) { int box[4] = { bx0, by0, bx1 + 1, by1 + 1 }; ccs_text_rec(s0, (size_t)(e - s0), f, c, box, hist, npx); }
    return (int)((pen + 32) >> 6);
}
size_t text_fit(const font *f, const char *s, int maxw, double spacing, char *out, size_t outlen) {
    size_t n = strlen(s); if (text_w(f, s, n, spacing) <= maxw || outlen < 8) { snprintf(out, outlen, "%s", s); return strlen(out); }
    const char *ell = "\xE2\x80\xA6"; int ew = text_w(f, ell, 3, spacing); size_t keep = 0; const char *p = s;
    while (*p) { const char *q = p; utf8_next(&q); if (text_w(f, s, (size_t)(q - s), spacing) + ew > maxw) break; p = q; keep = (size_t)(p - s); }
    while (keep && s[keep - 1] == ' ') keep--;
    if (keep + 4 > outlen) keep = outlen - 4; memcpy(out, s, keep); memcpy(out + keep, ell, 3); out[keep + 3] = 0; return keep + 3;
}
/* greedy word wrap (CSS normal white-space: spaces collapse at line ends; a word wider than the line breaks by character) */
size_t text_wrap(const font *f, const char *s, int maxw, double spacing, span *out, size_t max) {
    size_t n = 0, len = strlen(s), i = 0;
    while (i < len && n < max) {
        while (i < len && s[i] == ' ') i++; if (i >= len) break;
        size_t start = i, best = 0, j = i;
        for (;;) {
            size_t k = j; while (k < len && s[k] != ' ') k++;           /* end of the next word */
            if (text_w(f, s + start, k - start, spacing) <= maxw) { best = k; j = k; if (k >= len) break; while (j < len && s[j] == ' ') j++; if (j >= len) break; continue; }
            if (!best) { const char *p = s + start; const char *q = p; while (q < s + k) { const char *r = q; utf8_next(&r); if (text_w(f, p, (size_t)(r - p), spacing) > maxw && q > p) break; q = r; } best = (size_t)(q - s); }
            break;
        }
        out[n].start = start; out[n].len = best - start; n++; i = best;
    }
    return n;
}
