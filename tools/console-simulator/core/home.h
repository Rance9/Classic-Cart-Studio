/* Native HOME: images, baked fonts, drawing primitives and the HOME screen (Arcade Grid + Game Details).
 *
 * Everything here is portable C11 on top of the core's software framebuffer (ccs_sim.h): the same code builds for the
 * Windows simulator, x86-64 Linux and 32-bit ARM. Rendering is integer or plain IEEE arithmetic only (no libm, built with
 * -ffp-contract=off) so a frame is bit-identical on every platform. The display hand-off (framebuffer -> screen) and the
 * controller event source are the platform adapter's job and stay outside this module.
 */
#ifndef CCS_HOME_H
#define CCS_HOME_H
#include "ccs_sim.h"

/* ---------- images (decoded with the vendored stb_image: baseline JPEG and PNG) ---------- */
typedef struct { int w, h, ch; uint8_t *px; uint8_t *hpx; int hs; } image;   /* ch 3 = RGB, 4 = RGBA (straight alpha); hpx: optional
                                                                     the same picture at hs x the size, drawn when ccs_scale == hs */
typedef struct { int x0, y0, x1, y1; } rect;                   /* half-open clip rectangle */
int ccs_read_file(const char *path, uint8_t **buf, size_t *len, size_t max_len);
int img_load(const char *path, image *im, int want_alpha, char *err, size_t errlen);
int img_decode(const uint8_t *buf, size_t len, image *im, int want_alpha, char *err, size_t errlen);
void img_free(image *im);
int img_alloc(image *im, int w, int h, int ch);
int img_scale(const image *src, image *dst, int dw, int dh);                  /* area average down, bilinear up; premultiplied alpha */
int img_scale_nearest(const image *src, image *dst, int dw, int dh);
int img_cover(const image *src, image *dst, int dw, int dh);                  /* CSS object-fit: cover (centered crop) */
int img_contain(const image *src, image *dst, int dw, int dh, int *ox, int *oy);   /* CSS object-fit: contain: the fitted image + offset */
void img_hi(const image *src, image *dst, int cover);   /* with ccs_scale > 1: dst->hpx from src at dst's size times the scale (cover: crop) */

/* ---------- drawing on the framebuffer (RGB); colors are 0xRRGGBB plus an alpha 0..255 ---------- */
typedef struct { uint32_t rgb; uint8_t a; } color;
#define RGBA(hex, alpha) ((color){ (uint32_t)(hex), (uint8_t)(alpha) })
rect rect_make(int x, int y, int w, int h);
rect rect_isect(rect a, rect b);
void gfx_fill(framebuffer *fb, rect clip, int x, int y, int w, int h, color c);
void gfx_image(framebuffer *fb, rect clip, const image *im, int x, int y, int opacity);
void gfx_rrect(framebuffer *fb, rect clip, int x, int y, int w, int h, int radius, color c);
void gfx_rrect_ring(framebuffer *fb, rect clip, int x, int y, int w, int h, int radius, int thickness, color c);
void gfx_rrect_image(framebuffer *fb, rect clip, const image *im, int x, int y, int radius);
void gfx_shadow(framebuffer *fb, rect clip, int x, int y, int w, int h, double sigma, color c);   /* blurred rectangle (CSS box-shadow) */
typedef struct { double pos; uint32_t rgb; double a; } stop;
void gfx_gradient(framebuffer *fb, rect clip, int x, int y, int w, int h, int vertical, const stop *s, int n);
typedef struct { int x, y, w, h; uint8_t *a; } mask;          /* 8-bit coverage in device coordinates (stage x ccs_scale) */
int mask_alloc(mask *m, int x, int y, int w, int h);
void mask_free(mask *m);
void mask_blur(mask *m, double sigma);
void gfx_mask(framebuffer *fb, rect clip, const mask *m, color c);

/* ---------- baked fonts (font/<name>.ccsf from the pack exporter) ---------- */
typedef struct { uint32_t cp; int32_t adv; int16_t x0, y0; uint16_t w, h; uint32_t off; } glyph;
typedef struct font { int px, ascent, descent, gap; glyph *g; uint32_t n; uint8_t *bits; uint32_t nbits; struct font *hi; struct font_pages *pages; } font;   /* the browser's normal line
     metrics; hi: the same face baked at ccs_scale x the size (its glyphs are drawn, this font's advances and metrics lay out);
     pages: the shared fallback pages it draws the characters it lacks from (NULL: none) */
int font_load(font *f, const char *path, char *err, size_t errlen);
void font_free(font *f);
/* Shared fallback pages (tools/companion/native_home/pages.py): the characters a role's atlas lacks (Japanese) come from pages
   shared by every role, one group of pages per size tier. A role uses the 1x tier nearest its size (a tie: the smaller) and, at
   ccs_scale 2, that tier's twice-size pages when the set has them (PC previews). A glyph the atlas has never comes from a page.
   Opening reads only <dir>/pages.idx; a page (at most FONT_PAGE_MAX_BYTES) is read the first time one of its characters is
   measured or drawn. Page memory stays within cap bytes (0, or more than FONT_PAGES_CAP: FONT_PAGES_CAP, the largest atlas
   font_load reads); the page used least recently is let go first and read again when needed. A character neither the atlas nor
   its pages draw appears as an outlined box where the atlas has a '?' (the text itself is never changed). Not thread-safe: one
   set is used by the thread that draws. Callers that never open a set (a direct start without the chooser) read no page. */
#define FONT_PAGE_MAX_BYTES (4u << 20)
#define FONT_PAGES_CAP (16u << 20)
typedef struct font_pages font_pages;
font_pages *font_pages_open(const char *dir, size_t cap, char *err, size_t errlen);   /* NULL with why (no index, or an index that does not check out) */
void font_pages_close(font_pages *p);   /* after the fonts that use it are freed or no longer draw */
void font_use_pages(font *f, font_pages *p);   /* f looks up what it lacks in p (NULL: no pages); call after font_load */
size_t font_pages_resident(const font_pages *p);   /* bytes held: the index plus the pages read now */
size_t font_pages_describe(const font_pages *p, char *out, size_t n);   /* JSON: tiers, the pages read now, reads, pages let go, resident and peak bytes */
uint32_t utf8_next(const char **s);
int text_w(const font *f, const char *s, size_t len, double spacing);   /* advance width in px (rounded), CSS letter-spacing included */
/* draws len bytes of s with the pen at x, baseline y; shear > 0 slants (synthetic italic); target is the framebuffer or a mask */
int text_draw(framebuffer *fb, mask *m, rect clip, const font *f, double x, int y, const char *s, size_t len, color c, double spacing, double shear);
size_t text_fit(const font *f, const char *s, int maxw, double spacing, char *out, size_t outlen);   /* ellipsis */
typedef struct { size_t start, len; } span;
size_t text_wrap(const font *f, const char *s, int maxw, double spacing, span *out, size_t max);
int font_has(const font *f, uint32_t cp);   /* the face has its own glyph for cp */
/* the render check's probes (design_check.c; NULL / 0 in every ordinary run): ccs_text_off leaves text out of the picture; with
   ccs_text_bg (the same picture without text) each drawn text reports its contrast histogram (tenths of a ratio, 0..63) */
typedef void (*ccs_text_rec_fn)(const char *s, size_t len, const font *f, color c, const int box[4], const uint16_t *hist, int npx);
typedef void (*ccs_missing_glyph_fn)(const font *f, uint32_t cp);
extern int ccs_text_off, ccs_text_label; extern const uint8_t *ccs_text_bg; extern ccs_text_rec_fn ccs_text_rec; extern ccs_missing_glyph_fn ccs_missing_glyph;
extern void (*ccs_overlay_begin)(void);   /* the render check: a shared panel (menu, notice, theme picker) starts drawing now */
uint32_t ccs_luminance(uint32_t rgb); int ccs_contrast10(uint32_t a, uint32_t b);

/* ---------- the HOME (four themes: arcade-grid, box-art-showcase, featured-shelf, adventure-map) ---------- */
typedef struct home home;
typedef void (*home_emit_fn)(const char *json_line);
home *home_load(const char *pack_dir, home_emit_fn emit, char *err, size_t errlen);
/* state_dir: the writable folder where the console keeps its HOME theme choice (home-prefs.json), separate from the package */
home *home_load2(const char *pack_dir, const char *state_dir, home_emit_fn emit, char *err, size_t errlen);
/* a HOME design (design.h): design_root is the console's design folder (read order current ->
   known-good -> the theme defaults); design_dir a compiled design used directly (the PC's render check). Both NULL: the theme defaults.
   A design that does not check out completely is set aside (never partly shown); the HOME then starts as without it. */
home *home_load3(const char *pack_dir, const char *state_dir, const char *design_root, const char *design_dir, home_emit_fn emit, char *err, size_t errlen);
const char *home_design_id(const home *h);                     /* the design in use ("" none) */
const char *home_design_source(const home *h, const char **why);   /* current | known-good | explicit | defaults | chosen-defaults | none | rejected */
void home_invalidate(home *h);                                 /* the render check: every cached picture of the theme is drawn again */
int home_set_theme(home *h, const char *theme_id, int save);   /* the controller's theme picker does this; tooling may too */
const char *home_theme(const home *h);
void home_free(home *h);
void home_input(home *h, button b, in_kind k, uint64_t clock_ms);
void home_render(home *h, framebuffer *fb, uint64_t clock_ms);
void home_select(home *h, int index);   /* tooling: select a listing index directly (tests); not reachable from the controller */
void home_layout(home *h, framebuffer *fb, uint64_t clock_ms);   /* renders and emits layout_rect events (overlap checks) */
/* the computer's mouse (the console has none): x, y in stage pixels (-1, -1: outside the picture); delta: wheel notches (+1 away from the
   person). A click on a game opens its Details and a double-click plays it; menu items and the Details buttons highlight under the pointer
   and a click chooses; a click outside an open menu closes it; the bottom hints do what their buttons do; back (right click) is B; the
   wheel moves through the games. Each event is resolved against what the next home_render draws. */
enum { HP_MOVE, HP_CLICK, HP_DOUBLE, HP_BACK, HP_WHEEL };
void home_pointer(home *h, int kind, int x, int y, int delta, uint64_t clock_ms);
void home_emit_state(home *h);
void home_go(home *h, const char *kind, int arg);   /* tooling: all | browse [parent] | folder <i> | category <i> | back, as the controller would (tests) */
size_t home_bytes(const home *h);
void home_set_cover_budget(home *h, int per_frame);   /* interactive adapters: bound decoding per frame (0 = complete frames) */
int home_covers_pending(const home *h);
unsigned home_frame_gen(const home *h);              /* changes whenever the picture may change by input, a section, the theme or the music badge */
int home_frame_live(const home *h);                  /* 1 when the next picture can differ with nothing new: covers still decoding, the pointer, a title scrolling */
int home_render_caption(home *h, framebuffer *fb, uint64_t now, int box[4]);   /* fb still holding the last picture (same frame gen): only the scrolling title redrawn,
    box = its rectangle (x, y, w, h); 1 done, 0 when a full home_render is needed. The result equals a full home_render at `now` */
size_t home_games(const home *h);
const char *home_focus_id(const home *h);
/* the PC player (tools/player): A on a game calls fn; it returns 1 when the game started (the HOME then waits underneath, its
   selection kept), or 0 with a reason, which the HOME shows as a notice. Without fn the HOME says launching is not available. */
typedef int (*home_launch_fn)(void *ctx, const char *game_id, const char *title, char *why, size_t whylen);
void home_set_launch(home *h, home_launch_fn fn, void *ctx);
/* the player (the PC and the console): the HOME's Settings (START menu, tab, sidebar, map sign, destination) call fn, which shows the
   player's Settings; without fn the HOME shows its own (Theme, HOME Music). Both offer Theme, which opens the HOME's theme picker
   (home_open_theme with from_settings 1: choosing a theme or B returns to the same Settings, through fn when it is set) */
typedef void (*home_settings_fn)(void *ctx);
void home_set_settings(home *h, home_settings_fn fn, void *ctx);
void home_open_theme(home *h, int from_settings);
/* the HOME Menu (START) is the Settings page's parent: Settings' Back to HOME Menu (and its B and START) open it again with its
   Settings row focused, over the place the person was browsing; its Return to Games goes back there */
void home_open_menu_settings(home *h);
const char *home_theme_name(const home *h);   /* the theme in use, as the theme picker names it */
/* the PC player: Game Details gets a Game Settings button that calls fn with the game's id (without it, as on the console, no button) */
typedef void (*home_game_settings_fn)(void *ctx, const char *game_id);
void home_set_game_settings(home *h, home_game_settings_fn fn, void *ctx);
/* HOME Music. A package with a "music" entry offers Settings > HOME Music On / Off (when no player provides Settings);
   the choice is kept in <state_dir>/home-music.json (absent: the package default, On; unreadable: Off, so nothing plays unexpectedly).
   home_music: -1 when HOME Music is not offered, else 0 Off / 1 On; file: the package's PCM file, "" when it has none (a TV Preview).
   home_music_offer: tooling (the TV Preview) offers the setting with this computer's choice; it never plays sound. seq counts the
   changes the person made in Settings. Generating frames never plays sound: only the device adapter (device.c) does. */
int home_music(const home *h, char *file, size_t n);
int home_music_seq(const home *h);
void home_music_offer(home *h, int on);
#endif
