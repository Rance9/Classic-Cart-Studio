/* Test driver for the shared fallback pages (core/font.c font_pages_*): built with font.c, fb.c and gfx.c only, driven by
 * test_font_pages.py and by the page measurements. Commands on stdin, one per line (text arguments are raw UTF-8 to the end of the
 * line); one JSON line per answer on stdout. Copyright (C) 2026 Rance9, GPL-3.0-or-later.
 *   role NAME FILE [HIFILE]   a baked atlas (and its high-resolution atlas, drawn at scale 2)
 *   synth NAME PX             a role of PX pixels holding only the space and '?' (measurements: every other character is looked up)
 *   open ID DIR CAP           page set ID (0-7) from DIR, page memory at most CAP bytes (0: the default)
 *   close ID | use NAME ID|-  the role looks up what it lacks in set ID (-: none)
 *   scale S                   ccs_scale (1 or 2)
 *   draw NAME TEXT            TEXT on a cleared picture at (20, 80): its width (text_w), the pen's end, the boxes drawn (characters
 *                             nothing has), the coverage drawn and a hash of the picture
 *   touch NAME TEXT           every character of TEXT measured and drawn one at a time (the worst case for page memory)
 *   state ID                  font_pages_describe
 *   quit
 * Built with -DCCS_NO_PAGES it uses only font_load, text_w and text_draw (the page set commands are left out), so the same drawing
 * can be compared with a font.c from before the pages. */
#include "../core/home.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define MAXR 64
typedef struct { char name[40]; font f; } role;
static role R[MAXR]; static int nr;
#ifndef CCS_NO_PAGES
static font_pages *S[8];
#endif
static int boxes; static char missing[512]; static size_t mlen;
static void on_missing(const font *f, uint32_t cp) { (void)f; boxes++; if (mlen + 12 < sizeof missing) mlen += (size_t)snprintf(missing + mlen, sizeof missing - mlen, "%s%u", mlen ? "," : "", cp); }
static role *find_role(const char *n) { for (int i = 0; i < nr; i++) if (!strcmp(R[i].name, n)) return &R[i]; return NULL; }
static role *new_role(const char *n) { role *r = find_role(n); if (r) { font_free(&r->f); memset(r, 0, sizeof *r); } else if (nr < MAXR) r = &R[nr++]; else return NULL; snprintf(r->name, sizeof r->name, "%s", n); return r; }
static uint64_t fnv(const uint8_t *p, size_t n) { uint64_t h = 1469598103934665603ull; for (size_t i = 0; i < n; i++) { h ^= p[i]; h *= 1099511628211ull; } return h; }
static char *word(char **s) { char *p = *s; while (*p == ' ') p++; if (!*p) return NULL; char *w = p; while (*p && *p != ' ') p++; if (*p) *p++ = 0; *s = p; return w; }

int main(void) {
    char line[65536]; ccs_missing_glyph = on_missing;
    while (fgets(line, sizeof line, stdin)) {
        size_t n = strlen(line); while (n && (line[n - 1] == '\n' || line[n - 1] == '\r')) line[--n] = 0;
        char *rest = line, *cmd = word(&rest); if (!cmd) continue;
        if (!strcmp(cmd, "quit")) break;
        if (!strcmp(cmd, "role")) { char *nm = word(&rest), *p = word(&rest), *hp = word(&rest), e[300]; role *r = nm && p ? new_role(nm) : NULL;
            if (!r || font_load(&r->f, p, e, sizeof e)) { printf("{\"ev\":\"error\",\"what\":\"role\"}\n"); continue; }
            if (hp) { font *h = calloc(1, sizeof *h); if (h && !font_load(h, hp, e, sizeof e)) r->f.hi = h; else { free(h); printf("{\"ev\":\"error\",\"what\":\"hi\"}\n"); continue; } }
            printf("{\"ev\":\"role\",\"name\":\"%s\",\"px\":%d,\"glyphs\":%u}\n", r->name, r->f.px, r->f.n); }
        else if (!strcmp(cmd, "synth")) { char *nm = word(&rest), *p = word(&rest); role *r = nm && p ? new_role(nm) : NULL; if (!r) continue;
            int px = atoi(p); r->f.px = px; r->f.n = 2; r->f.g = calloc(2, sizeof(glyph)); int w = px / 2 > 0 ? px / 2 : 1, h = px * 7 / 10 > 0 ? px * 7 / 10 : 1;
            r->f.nbits = (uint32_t)(w * h); r->f.bits = malloc(r->f.nbits); memset(r->f.bits, 255, r->f.nbits);
            r->f.g[0] = (glyph){ ' ', px * 16, 0, 0, 0, 0, 0 }; r->f.g[1] = (glyph){ '?', (w + 2) * 64, 1, (int16_t)-h, (uint16_t)w, (uint16_t)h, 0 };
            printf("{\"ev\":\"role\",\"name\":\"%s\",\"px\":%d,\"glyphs\":2}\n", r->name, px); }
#ifndef CCS_NO_PAGES
        else if (!strcmp(cmd, "open")) { char *id = word(&rest), *d = word(&rest), *c = word(&rest), e[1200]; int k = id ? atoi(id) : -1; if (k < 0 || k > 7 || !d) continue;
            font_pages_close(S[k]); S[k] = font_pages_open(d, c ? (size_t)strtoull(c, NULL, 10) : 0, e, sizeof e);
            if (S[k]) printf("{\"ev\":\"open\",\"id\":%d,\"ok\":true,\"resident\":%zu}\n", k, font_pages_resident(S[k])); else printf("{\"ev\":\"open\",\"id\":%d,\"ok\":false}\n", k); }
        else if (!strcmp(cmd, "close")) { char *id = word(&rest); int k = id ? atoi(id) : -1; if (k < 0 || k > 7) continue;
            for (int i = 0; i < nr; i++) if (R[i].f.pages == S[k]) R[i].f.pages = NULL; font_pages_close(S[k]); S[k] = NULL; printf("{\"ev\":\"closed\",\"id\":%d}\n", k); }
        else if (!strcmp(cmd, "use")) { char *nm = word(&rest), *id = word(&rest); role *r = nm ? find_role(nm) : NULL; if (!r || !id) continue;
            font_use_pages(&r->f, strcmp(id, "-") ? S[atoi(id) & 7] : NULL); printf("{\"ev\":\"use\",\"name\":\"%s\"}\n", nm); }
#endif
        else if (!strcmp(cmd, "scale")) { char *v = word(&rest); ccs_scale = v && atoi(v) == 2 ? 2 : 1; printf("{\"ev\":\"scale\",\"scale\":%d}\n", ccs_scale); }
        else if (!strcmp(cmd, "draw") || !strcmp(cmd, "touch")) {
            char *nm = word(&rest); role *r = nm ? find_role(nm) : NULL; if (!r) { printf("{\"ev\":\"error\",\"what\":\"no role\"}\n"); continue; }
            while (*rest == ' ') rest++;
            framebuffer fb; if (fb_init(&fb, CCS_FB_W * ccs_scale, CCS_FB_H * ccs_scale)) return 3;
            rect clip = { 0, 0, CCS_FB_W, CCS_FB_H }; boxes = 0; mlen = 0; missing[0] = 0;
            if (!strcmp(cmd, "touch")) {
                for (const char *p = rest; *p; ) { const char *q = p; utf8_next(&q); text_w(&r->f, p, (size_t)(q - p), 0); text_draw(&fb, NULL, clip, &r->f, 20, 80, p, (size_t)(q - p), RGBA(0xFFFFFF, 255), 0, 0); p = q; }
                printf("{\"ev\":\"touched\",\"name\":\"%s\",\"boxes\":%d}\n", r->name, boxes);
            } else {
                int w = text_w(&r->f, rest, strlen(rest), 0); int end = text_draw(&fb, NULL, clip, &r->f, 20, 80, rest, strlen(rest), RGBA(0xFFFFFF, 255), 0, 0);
                uint64_t ink = 0; for (size_t i = 0, m = (size_t)fb.w * fb.h * 3; i < m; i++) ink += fb.rgb[i];
                printf("{\"ev\":\"draw\",\"name\":\"%s\",\"w\":%d,\"end\":%d,\"boxes\":%d,\"missing\":[%s],\"ink\":%llu,\"hash\":\"%016llx\"}\n", r->name, w, end, boxes / 2, missing,
                       (unsigned long long)ink, (unsigned long long)fnv(fb.rgb, (size_t)fb.w * fb.h * 3));
            }
            fb_free(&fb); }
#ifndef CCS_NO_PAGES
        else if (!strcmp(cmd, "state")) { char *id = word(&rest); int k = id ? atoi(id) & 7 : 0; static char d[16384]; font_pages_describe(S[k], d, sizeof d); printf("{\"ev\":\"state\",\"id\":%d,\"pages\":%s}\n", k, d); }
#endif
        else printf("{\"ev\":\"error\",\"what\":\"unknown command\"}\n");
        fflush(stdout);
    }
    for (int i = 0; i < nr; i++) font_free(&R[i].f);
#ifndef CCS_NO_PAGES
    for (int k = 0; k < 8; k++) font_pages_close(S[k]);
#endif
    return 0;
}
