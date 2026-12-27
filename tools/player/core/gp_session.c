/* gp_session.c: the player's game lifecycle, the same for both entry modes (Direct Game Mode and HOME Mode).
 *
 *   HOME      (HOME mode) the configured HOME, drawn by the native HOME core; A on a game asks gp_launch()
 *   START     every launch, before the game runs: Load Last Used Save (the slot and its time) / Load a Save Slot / Start New Game /
 *             back (and, when an earlier test version left one, Recover an Earlier Automatic Save). Starting a new game writes nothing.
 *             A cartridge save synced from another device and not started from yet is said, with Start New Game highlighted (cs_begin)
 *   PLAY      the game runs; holding SELECT+START for 3 seconds (any player) opens the menu, so does Esc or closing the window. The
 *             game gets SELECT and START at once, like every other button, also while they are held for the menu: it keeps running
 *             (a note over it says so) until the 3 seconds are reached
 *   MENU      paused: Keep Playing / Save to a Slot (then keep playing or leave) / Load a Save Slot / Exit Without Saving (HOME mode:
 *             Return to HOME Without Saving), then Controllers, Full Screen. Nothing saves by itself: the four slots are the only
 *             emulator saves, each written only when the person chooses it (the game's own cartridge save works as on the console)
 *   SLOTS     the four manual slots (save, load, or copying the earlier automatic save into one), with an overwrite confirmation
 *   GSET      Game Settings for one exact game (from the game menu, the HOME's Game Details, or HOME Settings > Selected Game Settings):
 *             Rapid Fire (Turbo), Controls (swap A and B), Picture; Use Default follows the Gameplay Defaults / Play on PC Settings.
 *             HOME Settings also holds Controllers & Keyboard and the Gameplay Defaults (rapid fire for every game without its own choice)
 *   MESSAGE   a result or a failure, with the choices that keep the person safe (a failed save never exits)
 * Inputs settle at every transition: a button held while a screen changes counts only after it is released, so a confirmation never
 * reaches the game and a launch from HOME never presses anything in it (the H1 lesson: ignore what is held when input starts). */
#ifndef _WIN32
#define _DEFAULT_SOURCE   /* timegm, localtime_r */
#endif
#include "gp.h"
#include <errno.h>
#include "gp_emu.h"
#ifdef GP_HOME_MP3
#include "gp_mp3.h"
#endif
#include "host.h"
#include "../../console-simulator/core/ccs_sim.h"
#include "../../console-simulator/core/home.h"
#include "l10n_table.h"   /* the player's messages, from the one message source (locales/contract) */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdarg.h>
#include <time.h>

#define HOLD_MS 3000
#define HOLD_SHOW_MS 300
#define SETUP_HOLD_MS 3000   /* a button that does nothing on a controller not set up yet, held this long: its setup opens */
#define NOTE_MS 9000         /* how long the note about it stays */
#define COMBO_GRACE_MS 100   /* the HOME only (never a game): SELECT or START alone reaches the HOME this late, time for the other to join */
#define BAR_EVERY_MS 50      /* the hold note over a running game is drawn again at most this often (a host's overlay) */
typedef struct { int down, sent; uint64_t at, until; } ss_gate;   /* one player's SELECT or START on its way to the HOME */
typedef struct { char id[200], title[200], version[200], rom[1024], header[40], sha[65], why[400]; int available, system; } gp_game;   /* system: GP_SYS_* (the session's "system"; absent: NES) */
typedef struct { char mode[8], saves[1024], fonts[1024], scratch[1024], result[1024], settings[1024], display[1024], pack[1024], state[1024], design_root[1024], direct[200], gset[1024], music[1100], music_pref[1100], embed[300], select[200];
                 char leave_label[96], leave_sub[200], leave_title[96], leave_text[400]; int studio_pid, saves_remote, snes, cart_sync; gp_game *g; int ng; } gp_cfg;   /* leave_*: home.leave (a console session); saves_remote: the app's shared saved-games model (gp_remote_*); cart_sync: CS_* */
enum { ST_HOME, ST_START, ST_PLAY, ST_MENU, ST_SLOTS, ST_CONFIRM, ST_MESSAGE, ST_PADS, ST_LEARN, ST_HOMEMENU, ST_QUIT, ST_PICK, ST_GSET, ST_HSET, ST_GDEF, ST_WAIT, ST_NAME, ST_PREP, ST_MORE };
enum { A_NONE, A_LAST, A_TITLE, A_LOADSLOTS, A_BACK, A_KEEP, A_EXIT_SAVED, A_EXIT_NOSAVE, A_SAVESLOTS, A_PADS, A_FULLSCREEN, A_SLOT1, A_SLOT4 = A_SLOT1 + 3,
       A_YES, A_NO, A_RETRY, A_OK, A_SWAP, A_LEARN, A_CLOSE_HOME, A_KEEP_BROWSING,
       A_CART_PLAY, A_CART_ASIDE, A_CART_CLOSE, A_CART_PROMPT, A_CART_RETRY, A_EXIT_ANYWAY, A_START_CHOICE, A_GAME_MENU, A_PICK1, A_PICK2, A_PICK_NONE, A_PICK_AUTO, A_PICK_DEV /* + the controller (0..4) */, A_PICK_END = A_PICK_DEV + 5,
       A_LEGACY, A_RETRY_SLOT, A_GSET, A_GSET_SAVE, A_GSET_RESET, A_GSET_RESET_YES, A_GSET_CANCEL, A_GSET_PAGE, A_GSET_FIELD /* + the field (0..15) */,
       A_GSET_FIELD_END = A_GSET_FIELD + 16, A_HSET, A_HSET_PADS, A_HSET_DEFAULTS, A_HSET_GAME, A_GDEF_SAVE, A_GDEF_BUILTIN, A_GDEF_CANCEL, A_HSET_MUSIC,
       A_NAMESLOTS, A_NAME_SAVED, A_LEAVE_YES, A_PANEL_INFO, A_PANEL_PICTURES, A_PANEL_SAVES, A_PANEL_LICENSES,
       A_PROG_USE, A_PROG_FRESH, A_PROG_BACK, A_MORE, A_MORE_BACK, A_PANEL_HOST, A_HSET_THEME, A_HSET_MENU };   /* numbered as before: tests read the chosen action numbers */
enum { CS_OFF, CS_STORE, CS_CONSOLE };   /* the session's "cart_sync": who keeps a synced cartridge save safe (the app's saved-games model, or this player on the console) */
/* the words for where a session runs and how it is left: the computer (the Studio's player) and the browser share them; the NES Classic
   (CCS_CONSOLE, host_dev.c) has no keyboard, no window and no Studio, and what leaving its HOME does (the RAM test ends; an installed HOME
   switches to Nintendo's) is named by its session file (home.leave) */
#define TT(k) ccs_l10n("player.gp_session." k)
#if defined(CCS_CONSOLE)
#define TXK(k) TT(k "_console")   /* the console's own words for this message */
#define TXKEY(k) "player.gp_session." k "_console"   /* its key (a select message: tsel) */
#define TX_WINDOW 0              /* no Full Screen / Window item */
#define TX_PAD_SETUP 0           /* the console's controllers are known controllers: no setup */
#define TX_LEAVE_SET_SUB ""
#else
#define TXK(k) TT(k "_pc")        /* the computer's (and the browser's) words for this message */
#define TXKEY(k) "player.gp_session." k "_pc"
#define TX_WINDOW 1
#define TX_PAD_SETUP 1
#define TX_LEAVE_SET_SUB TT("leave_settings_sub_pc")
#endif
#define TX_NO_PAD TXK("pads_now_none")
#define TX_PICK_NONE TXK("pick_none")
#define TX_HOME_MENU TXK("home_menu_text")
#define TX_SETTINGS_PADS TXK("hset_pads")
#define TX_SETTINGS_PADS_SUB TXK("hset_pads_sub")
#define TX_LEAVE TXK("leave")
#define TX_LEAVE_SUB ""
/* a message with named values: tfill(out, size, text, n, name, value, ...) (every value is text: numbers are written as digits first, dig) */
static void tfill(char *out, size_t size, const char *t, int n, ...) {
    const char *nm[8], *vl[8]; va_list a; va_start(a, n); for (int i = 0; i < n && i < 8; i++) { nm[i] = va_arg(a, const char *); vl[i] = va_arg(a, const char *); } va_end(a);
    ccs_l10n_fill(out, size, t ? t : "", nm, vl, n < 8 ? n : 8); }
static const char *dig(long v) { static char b[8][24]; static int i; i = (i + 1) & 7; snprintf(b[i], sizeof b[i], "%ld", v); return b[i]; }   /* a number as digits, without grouping */
static const char *tsel(const char *key, const char *c) {   /* a select message's form for c (its other form when it has none) */
    char k[160]; snprintf(k, sizeof k, "%s#%s", key, c); const char *t = ccs_l10n(k); if (!t) { snprintf(k, sizeof k, "%s#other", key); t = ccs_l10n(k); } return t ? t : ""; }
/* two sentences one after the other (the second may be empty: then the first alone) */
static void tjoin(char *out, size_t size, const char *first, const char *second) {
    if (!second || !second[0]) { if (out != first) snprintf(out, size, "%s", first); return; }
    char a[1200]; snprintf(a, sizeof a, "%s", first); tfill(out, size, TT("join_sentences"), 2, "first", a, "second", second); }
/* the button prompts a host draws as pictures (gp_host_prompts): "dpad=<label>;a=<label>[;b=<label>]" with this screen's words */
static void prompts(char *out, size_t n, const char *a, const char *b) {
    if (b) snprintf(out, n, "dpad=%s;a=%s;b=%s", TT("prompt_choose"), a, b); else snprintf(out, n, "dpad=%s;a=%s", TT("prompt_choose"), a); }
typedef struct { char label[96], sub[160]; int act, enabled; } item;
typedef struct { char title[96], text[600], hint[160], prompt[160]; item it[12]; int n, focus; } menu;   /* prompt: the button prompts a host draws (gp_host_prompts) */

static struct {
    gp_cfg c; gp_settings s; host *H; framebuffer fb; font f_lab, f_title, f_item, f_sub; int fonts_ok; font_pages *pages; home *hm;   /* pages: <fonts>/pages, when present */
    int st, prev_st, slot_mode; menu m; gp_game *cur; gp_library L; int lib_open; gp_rom rom; int game_on;
    gp_pad pad, prevpad; uint8_t mask[GP_PLAYERS][GA_COUNT]; input_state hin;
    uint8_t gin[GP_PLAYERS][GA_COUNT], gprev[GP_PLAYERS][GA_COUNT]; ss_gate ssg[GP_PLAYERS][2];   /* what the HOME and the menus get */
    uint8_t gmask[GP_PLAYERS][GA_COUNT], ggame[GP_PLAYERS][GA_COUNT], gsent[GP_PLAYERS][GA_COUNT];   /* what the game gets: everything held, at once,
                                                                         except what was already held when a screen changed (until its release); gsent: what the game was last given */
    uint64_t bar_at; int bar_on;                                          /* the hold note in a host's overlay: last drawn, shown */
    uint64_t hold_t0; int holding; uint64_t last_sram; uint32_t sram_crc; int focus_modal; uint64_t au_frames; int au_peak, au_n;
    int cart_wpending;                                                    /* a host whose saves are stored later (the browser): a cartridge save handed over, its answer not seen yet */
    char result_games[8192]; size_t rg; int pending_slot, pending_load; char msg_ret; int confirm_act; int msg_back_st;
    int learn_action, learn_uid, learn_map[GA_COUNT], learn_uids[8], learn_n; gp_learn learn[8]; char learn_hint[160]; int audio_ok, audio_rate; double rate; uint64_t t_next; char err[400];
    int cart_refused, cart_failed, cart_fail_shown, exit_pending; char cart_why[300], cart_fail_why[300];   /* the cartridge save: see sram_flush */
    int mrx, mrw, mrh, mry[12], mpx, mpy, mpw, mph;   /* the menu as last drawn (stage pixels): its items and its panel, for the mouse */
    int pick_player, pads_from_settings, settle_next;   /* the chooser's player; the HOME's Settings opened Controllers; who plays changed: settle */
    int slots_from_start, saved_slot;   /* the slot list was opened from the start choices; the slot this session last saved to (0 none) */
    int su_uid, su_code, pads_from_start, noted[8], n_noted; uint64_t su_t0, note_until;   /* the setup hold (su_uid -1: none) and its note */
    gp_defaults gdef; gp_prefs gpref; gp_effective eff; int prefs_bad;   /* the running game's preferences, resolved at its start */
    struct { int held, n; } rf[GP_PLAYERS][2];                            /* rapid fire: A/B held since n frames (0: released) */
    gp_game *gs_game; int gs_from, gs_page; gp_prefs gs_draft; gp_defaults gd_draft;   /* Game Settings: its game, where it opened, the page, the edits */
} P;
/* ws12: waiting for storage (the browser), naming a slot, who owns a menu's highlight (F3) */
enum { W_NONE, W_SLOT, W_GSET, W_GDEF, W_EXIT, W_NAME, W_PAD, W_CART };
static struct {
    int wait, warg; char wwhy[300];                                       /* ST_WAIT: what is being written (W_*), and for which slot/action */
    int name_slot, name_ret, name_ret_mode, name_caps, name_focus, name_len; char name_buf[GP_NAME_MAX + 1];   /* ST_NAME */
    int kx[64], ky[64], kw[64], kh[64], nk;                                /* the naming keyboard's keys as last drawn (stage pixels) */
    int kb_owner, pt_seen, pt_x, pt_y, ref_x, ref_y;                       /* F3: the controller/keyboard owns the highlight until the mouse really moves */
    int declined[8], ndeclined;                                            /* controllers whose setup was canceled: back to the 3-second hold */
    gp_prefs gs_orig; gp_defaults gd_orig;                                 /* Game Settings / Gameplay Defaults as they were saved: unsaved changes show */
} X;
static struct { int popin, quit, studio, reload; } XA;   /* what waits for the running game to end (embedded): back into the Studio, close, the Studio closing, a new HOME */
/* the running game's synced cartridge save (cart_sync; see cs_begin): mode CS_OFF when the session has none or the game has no cartridge save */
#define CS_KEPT 32
static struct {
    int mode, pending, before[GP_SLOTS + 1], full, sess;   /* a synced save not started from yet; the slots saved before it came; store: no copy of it could be kept;
                                                             console: this session began with a synced save (its cartridge memory is kept before a slot load) */
    char path[1200];                                 /* cart-sync.json beside cart.sav */
    int committed; size_t csize; char csha[65], cfile[48], cing[65], psha[65], guard[65];   /* console: cart.sav as this player last wrote or read it, the bytes it is
                                                                                              writing, the synced save, the synced bytes not copied yet ("" none) */
    char known[8][120], cur[GP_SLOTS][120]; int nknown;                 /* console: the slots the record named; the slots as they are now ("" none) */
    char older[GP_SLOTS][120]; int nolder;                            /* console: the slots there were when the latest sent save came (one loaded: the cartridge memory is kept first, once) */
    int gens, unsure, gunsure;                                       /* console: this storage gave a generation number here before; this start's cart.sav's could not be read
                                                                        (where the storage keeps them); the bytes not copied yet are such a cart.sav's, not a known sent save */
    char mfile[48], msha[65]; uint32_t mark; size_t mlen;            /* console: the sent file this session opened with its mark (taken off once it is started from) */
    struct { char name[64], sha[65]; } kept[CS_KEPT]; int nkept;     /* console: the copies kept */
    uint8_t *keep; size_t keepn;                                     /* console: the synced bytes while their copy is not kept */
    char disk[12000]; int diskn;                                     /* console: the record as last read or written (-1 unknown): unchanged, it is not written again */
} CS;
typedef char pt_matches_hp[(PT_MOVE == HP_MOVE && PT_CLICK == HP_CLICK && PT_DOUBLE == HP_DOUBLE && PT_BACK == HP_BACK && PT_WHEEL == HP_WHEEL) ? 1 : -1];

/* ---------------- config ---------------- */
static const char *js(const jval *o, const char *k) { const jval *v = json_get(o, k); return v && v->t == J_STR ? v->s : ""; }
static int load_cfg(const char *path, char *why, size_t n) {
    uint8_t *b; size_t len; if (gp_read_file(path, &b, &len, 32u << 20)) { snprintf(why, n, "the session file cannot be read"); return -1; }
    char err[160]; jval *j = json_parse((const char *)b, len, err, sizeof err); free(b);
    if (!j || j->t != J_OBJ || strcmp(js(j, "schema"), "ccs-play-session/1")) { json_free(j); snprintf(why, n, "the session file is not valid (%s)", err); return -1; }
    snprintf(P.c.mode, sizeof P.c.mode, "%s", js(j, "mode")); snprintf(P.c.saves, sizeof P.c.saves, "%s", js(j, "saves_root")); snprintf(P.c.fonts, sizeof P.c.fonts, "%s", js(j, "fonts_dir"));
    snprintf(P.c.scratch, sizeof P.c.scratch, "%s", js(j, "scratch_dir")); snprintf(P.c.result, sizeof P.c.result, "%s", js(j, "result_path"));
    snprintf(P.c.settings, sizeof P.c.settings, "%s", js(j, "settings_path")); snprintf(P.c.display, sizeof P.c.display, "%s", js(j, "display_path"));
    snprintf(P.c.direct, sizeof P.c.direct, "%s", js(j, "direct_id")); const jval *sp = json_get(j, "studio_pid"); P.c.studio_pid = sp && sp->t == J_NUM ? (int)sp->num : 0;
    snprintf(P.c.gset, sizeof P.c.gset, "%s", js(j, "game_settings_dir"));
    { const jval *sr = json_get(j, "saves_remote"); P.c.saves_remote = sr && sr->t == J_BOOL && sr->b; }   /* the app's own store, through the page's saved-games model */
    { const char *cs = js(j, "cart_sync"); P.c.cart_sync = !strcmp(cs, "store") ? CS_STORE : !strcmp(cs, "console") ? CS_CONSOLE : CS_OFF;   /* anything else: off */
#ifndef GP_CART_SYNC
      if (P.c.cart_sync == CS_CONSOLE) P.c.cart_sync = CS_OFF;   /* the console's own record needs its file layer (gp_read_file_id) */
#endif
    }
    { const jval *em = json_get(j, "embed"); if (em && em->t == J_OBJ) snprintf(P.c.embed, sizeof P.c.embed, "%s", js(em, "pipe")); }   /* the Studio's Preview */
    const jval *h = json_get(j, "home"); if (h && h->t == J_OBJ) { snprintf(P.c.pack, sizeof P.c.pack, "%s", js(h, "pack")); snprintf(P.c.state, sizeof P.c.state, "%s", js(h, "state_dir"));
        snprintf(P.c.design_root, sizeof P.c.design_root, "%s", js(h, "design_root"));   /* the console's HOME designs; "" none */
        snprintf(P.c.select, sizeof P.c.select, "%s", js(h, "select"));   /* the game highlighted in the Studio's Preview, kept when the HOME opens */
        const jval *mu = json_get(h, "music"); if (mu && mu->t == J_OBJ) { snprintf(P.c.music, sizeof P.c.music, "%s", js(mu, "asset")); snprintf(P.c.music_pref, sizeof P.c.music_pref, "%s", js(mu, "pref")); }
        const jval *lv = json_get(h, "leave"); if (lv && lv->t == J_OBJ) { snprintf(P.c.leave_label, sizeof P.c.leave_label, "%s", js(lv, "label")); snprintf(P.c.leave_sub, sizeof P.c.leave_sub, "%s", js(lv, "sub"));
            snprintf(P.c.leave_title, sizeof P.c.leave_title, "%s", js(lv, "title")); snprintf(P.c.leave_text, sizeof P.c.leave_text, "%s", js(lv, "text")); } }   /* what leaving this HOME does, in its own words (a console session) */
    const jval *g = json_get(j, "games");
    if (!g || g->t != J_ARR || !g->n || g->n > 20000) { json_free(j); snprintf(why, n, "the session lists no games"); return -1; }
    P.c.g = calloc(g->n, sizeof *P.c.g); P.c.ng = (int)g->n;
    for (size_t i = 0; i < g->n; i++) { const jval *x = g->items[i]; gp_game *e = &P.c.g[i]; if (x->t != J_OBJ) continue;
        snprintf(e->id, sizeof e->id, "%s", js(x, "id")); snprintf(e->title, sizeof e->title, "%s", js(x, "title")); snprintf(e->version, sizeof e->version, "%s", js(x, "version_label"));
        snprintf(e->rom, sizeof e->rom, "%s", js(x, "rom")); snprintf(e->header, sizeof e->header, "%s", js(x, "header_hex")); snprintf(e->sha, sizeof e->sha, "%s", js(x, "content_sha256"));
        snprintf(e->why, sizeof e->why, "%s", js(x, "unavailable")); e->available = !e->why[0] && e->rom[0] && strlen(e->sha) == 64;
        e->system = gp_system_of(js(x, "system"));   /* a system this player does not have: listed, never started */
        if (e->system < 0) { e->system = GP_SYS_NES; e->available = 0; ccs_l10n_copy(e->why, sizeof e->why, TT("system_not_supported")); }
        if (e->system == GP_SYS_SNES) P.c.snes = 1; }
    json_free(j);
    if (!P.c.saves[0]) { snprintf(why, n, "the session names no folder for saved games"); return -1; }
    if (strcmp(P.c.mode, "direct") && strcmp(P.c.mode, "home")) { snprintf(why, n, "unknown mode"); return -1; }
    return 0; }
static gp_game *game_by_id(const char *id) { for (int i = 0; i < P.c.ng; i++) if (!strcmp(P.c.g[i].id, id)) return &P.c.g[i]; return NULL; }

/* ---------------- result (what the Studio reads after the player closes) ---------------- */
static void result_add(const char *fmt, ...) { va_list a; va_start(a, fmt); if (P.rg < sizeof P.result_games - 2) { int k = vsnprintf(P.result_games + P.rg, sizeof P.result_games - P.rg, fmt, a); if (k > 0) P.rg += (size_t)k; } va_end(a); }
static void write_result(const char *exit_kind) {
    if (!P.c.result[0]) return; char buf[9000], e[500]; json_escape(P.err, e, sizeof e);
    int n = snprintf(buf, sizeof buf, "{\"schema\":\"ccs-play-result/1\",\"mode\":\"%s\",\"exit\":\"%s\",\"error\":%s,\"events\":[%s]}\n", P.c.mode, exit_kind, e, P.result_games);
    int f = gp_fail_writes; gp_fail_writes = 0; gp_write_atomic(P.c.result, buf, (size_t)(n > 0 ? n : 0)); gp_fail_writes = f; }   /* the test switch fails saves, not this report */

/* ---------------- drawing ---------------- */
static int fonts_load(void) {
    char p[1200], err[160]; int ok = 1;
    const char *n[4] = { "silk17.ccsf", "sans700_30.ccsf", "sans600_22.ccsf", "sans400_17.ccsf" }; font *f[4] = { &P.f_lab, &P.f_title, &P.f_item, &P.f_sub };
    for (int i = 0; i < 4; i++) { gp_path(p, sizeof p, P.c.fonts, n[i]); if (font_load(f[i], p, err, sizeof err)) ok = 0;
        if (ccs_scale == 2) { char n2[64]; snprintf(n2, sizeof n2, "%.*s-2x.ccsf", (int)(strlen(n[i]) - 5), n[i]); gp_path(p, sizeof p, P.c.fonts, n2);   /* the same face at twice the size */
            font *hf = calloc(1, sizeof *hf); if (hf && !font_load(hf, p, err, sizeof err)) f[i]->hi = hf; else free(hf); } }
    /* the shared fallback pages beside the menu fonts (Japanese): only their index is read here, a page when one of its characters is
       first drawn. Without a pages folder nothing changes. */
    font_pages_close(P.pages); P.pages = NULL; gp_path(p, sizeof p, P.c.fonts, "pages");
    if (ok && (P.pages = font_pages_open(p, 0, err, sizeof err)) != NULL) for (int i = 0; i < 4; i++) font_use_pages(f[i], P.pages);
    return ok; }
static void txt(const font *f, int x, int y, const char *s, uint32_t rgb, int a) {
    rect clip = { 0, 0, CCS_FB_W, CCS_FB_H };   /* stage pixels: the primitives scale to the canvas */
    if (P.fonts_ok) text_draw(&P.fb, NULL, clip, f, x, y, s, strlen(s), RGBA(rgb, a), 0, 0);
    else fb_text(&P.fb, x * ccs_scale, (y - 14) * ccs_scale, 2 * ccs_scale, s, (uint8_t)(rgb >> 16), (uint8_t)(rgb >> 8), (uint8_t)rgb); }
static void txt_fit(const font *f, int x, int y, int maxw, const char *s, uint32_t rgb, int a) {
    char o[300]; if (P.fonts_ok) { text_fit(f, s, maxw, 0, o, sizeof o); txt(f, x, y, o, rgb, a); } else txt(f, x, y, s, rgb, a); }
/* the game paused behind a menu: its last frame, aspect-correct and nearest-scaled into the canvas, dimmed */
static void draw_game_frame(int dim) {
    int w, h; const uint16_t *px = emu_frame(&w, &h); double par = P.eff.tv_aspect ? 8.0 / 7.0 : 1.0;
    int dh = P.fb.h, dw = (int)(w * par * dh / h + 0.5); if (dw > P.fb.w) { dw = P.fb.w; dh = (int)(h * dw / (w * par) + 0.5); }
    int ox = (P.fb.w - dw) / 2, oy = (P.fb.h - dh) / 2; memset(P.fb.rgb, 0, (size_t)P.fb.w * P.fb.h * 3);
    for (int y = 0; y < dh; y++) { const uint16_t *row = px + (y * h / dh) * 256; uint8_t *o = P.fb.rgb + ((size_t)(oy + y) * P.fb.w + ox) * 3;
        for (int x = 0; x < dw; x++, o += 3) { uint16_t v = row[x * w / dw]; int r = (v >> 11) << 3, g = ((v >> 5) & 63) << 2, b = (v & 31) << 3;
            o[0] = (uint8_t)(r * (256 - dim) >> 8); o[1] = (uint8_t)(g * (256 - dim) >> 8); o[2] = (uint8_t)(b * (256 - dim) >> 8); } } }
/* a popup stands out from the picture behind it: that picture is dimmed and blurred (a box blur, horizontal then
   vertical, edges repeated; integer only, so every host draws the same pixels) and kept while the same screen stays open: the blur is
   made once per screen (go() starts a new one), not every frame */
static uint8_t *g_back; static int g_back_st = -1, g_back_w, g_back_h;
static void blur_rgb(uint8_t *p, int w, int h, int r) {
    size_t rs = (size_t)w * 3; int n = 2 * r + 1; uint8_t *t = malloc(rs * (size_t)h); int *acc = malloc(rs * sizeof *acc);
    if (!t || !acc) { free(t); free(acc); return; }
    for (int y = 0; y < h; y++) { const uint8_t *s = p + rs * y; uint8_t *d = t + rs * y;
        for (int c = 0; c < 3; c++) { int a = 0; for (int i = -r; i <= r; i++) a += s[(i < 0 ? 0 : i >= w ? w - 1 : i) * 3 + c];
            for (int x = 0; x < w; x++) { d[x * 3 + c] = (uint8_t)(a / n); int xa = x + r + 1 > w - 1 ? w - 1 : x + r + 1, xs = x - r < 0 ? 0 : x - r; a += s[xa * 3 + c] - s[xs * 3 + c]; } } }
    for (size_t i = 0; i < rs; i++) { int a = 0; for (int k = -r; k <= r; k++) a += t[rs * (size_t)(k < 0 ? 0 : k >= h ? h - 1 : k) + i]; acc[i] = a; }
    for (int y = 0; y < h; y++) { uint8_t *d = p + rs * y; const uint8_t *add = t + rs * (size_t)(y + r + 1 > h - 1 ? h - 1 : y + r + 1), *sub = t + rs * (size_t)(y - r < 0 ? 0 : y - r);
        for (size_t i = 0; i < rs; i++) { d[i] = (uint8_t)(acc[i] / n); acc[i] += add[i] - sub[i]; } }
    free(t); free(acc); }
static void draw_back(void) {
    size_t sz = (size_t)P.fb.w * P.fb.h * 3;
    if (g_back && g_back_st == P.st && g_back_w == P.fb.w && g_back_h == P.fb.h) { memcpy(P.fb.rgb, g_back, sz); return; }
    if (P.game_on) draw_game_frame(150);
    else if (P.hm) { home_render(P.hm, &P.fb, host_now(P.H)); uint8_t *o = P.fb.rgb; for (size_t i = 0; i < sz; i++) o[i] = (uint8_t)(o[i] * 106 >> 8); }
    else { memset(P.fb.rgb, 0, sz); return; }
    blur_rgb(P.fb.rgb, P.fb.w, P.fb.h, P.fb.w >= 2000 ? 12 : 6);
    if (!g_back || g_back_w != P.fb.w || g_back_h != P.fb.h) { free(g_back); g_back = malloc(sz); }
    if (g_back) { memcpy(g_back, P.fb.rgb, sz); g_back_st = P.st; g_back_w = P.fb.w; g_back_h = P.fb.h; } }
static int b_acts(void) { return P.st == ST_MENU || P.st == ST_START || P.st == ST_SLOTS || P.st == ST_PADS || P.st == ST_PICK || P.st == ST_CONFIRM || (P.st == ST_MESSAGE && P.m.n == 1) || P.st == ST_HOMEMENU || P.st == ST_GSET || P.st == ST_HSET || P.st == ST_GDEF; }   /* as menu_input */
static int setup_drawn(uint64_t now);
static void draw_menu(void) {
    menu *m = &P.m; draw_back(); rect clip = { 0, 0, CCS_FB_W, CCS_FB_H };
    int W = 660, ih = 58, th = 0; char lines[8][200]; int nl = 0;
    if (m->text[0] && P.fonts_ok) { span sp[8]; size_t k = text_wrap(&P.f_sub, m->text, W - 72, 0, sp, 8); for (size_t i = 0; i < k && nl < 8; i++) { size_t L = sp[i].len < 199 ? sp[i].len : 199; memcpy(lines[nl], m->text + sp[i].start, L); lines[nl][L] = 0; nl++; } th = nl * 26 + 12; }
    else if (m->text[0]) { snprintf(lines[0], sizeof lines[0], "%.199s", m->text); nl = 1; th = 38; }
    if (112 + th + m->n * ih + 64 > CCS_FB_H - 16) { ih = (CCS_FB_H - 16 - 112 - th - 64) / (m->n ? m->n : 1); if (ih < 46) ih = 46; }
    int H = 112 + th + m->n * ih + 64, x = (CCS_FB_W - W) / 2, y = (CCS_FB_H - H) / 2; P.mpx = x; P.mpy = y; P.mpw = W; P.mph = H; P.mrx = x + 22; P.mrw = W - 44; P.mrh = ih - 8;
    gfx_shadow(&P.fb, clip, x, y + 8, W, H, 18, RGBA(0x000000, 170));
    gfx_rrect(&P.fb, clip, x, y, W, H, 18, RGBA(0x15131F, 246)); gfx_rrect_ring(&P.fb, clip, x, y, W, H, 18, 3, RGBA(0xE4000F, 255));   /* a popup's red border */
    gfx_fill(&P.fb, clip, x + 32, y + 30, 40, 4, RGBA(0xE4000F, 255));
    txt(&P.f_lab, x + 32, y + 62, m->title, 0xFFFFFF, 255);
    int cy = y + 92; for (int i = 0; i < nl; i++) { txt(&P.f_sub, x + 36, cy + 20, lines[i], 0xC9C5D8, 255); cy += 26; } if (nl) cy += 12;
    for (int i = 0; i < m->n; i++) { item *it = &m->it[i]; int fy = cy + i * ih, foc = i == m->focus; P.mry[i] = fy;
        if (foc) { gfx_rrect(&P.fb, clip, x + 22, fy, W - 44, ih - 8, 12, RGBA(0x2A2340, 255)); gfx_rrect_ring(&P.fb, clip, x + 22, fy, W - 44, ih - 8, 12, 3, RGBA(0xE4000F, 255)); }
        uint32_t col = it->enabled ? 0xFFFFFF : 0x7D788F;
        int cmp = ih < 58 ? (58 - ih) / 2 : 0; txt_fit(&P.f_item, x + 44, fy + (it->sub[0] ? 25 - cmp / 2 : 33 - cmp), W - 100, it->label, col, 255);
        if (it->sub[0]) txt_fit(&P.f_sub, x + 44, fy + 44 - cmp, W - 100, it->sub, it->enabled ? 0xB9B6C8 : 0x6E6A80, 255); }
    { uint64_t now = host_now(P.H); int su = setup_drawn(now) && P.st != ST_LEARN && P.st != ST_MESSAGE && (P.su_uid >= 0 || P.st != ST_START);   /* a controller not set up: the note (the start choices say it in their text), or the hold's progress */
      /* the button prompts: a host that draws them as pictures of the actual controls gets them (with this screen's words), else they are text */
      int pr = gp_host_prompts && !su && P.st != ST_LEARN && P.st != ST_WAIT && (!m->hint[0] || m->prompt[0]);
      if (pr) { char dp[160]; prompts(dp, sizeof dp, TT("prompt_select"), b_acts() ? TT("prompt_back") : NULL); gp_host_prompts(P.H, m->prompt[0] ? m->prompt : dp, x + 30, y + H - 50, W - 60, 40); }
      else { if (gp_host_prompts) gp_host_prompts(P.H, "", 0, 0, 0, 0);
        txt_fit(&P.f_sub, x + 36, y + H - 26, W - 72, su ? (P.su_uid >= 0 ? TT("setup_keep_holding") : TT("setup_not_set_up_hint"))
              : m->hint[0] ? m->hint : b_acts() ? TT("hint_select_back") : TT("hint_select"), su ? 0xFFFFFF : 0x9A96AC, 255); } }
    host_present_canvas(P.H, &P.fb); }
static void present_play(void);
/* holding SELECT+START: a note shows how long is left. Over a game (game 1) it also says that the game gets those buttons too: the game
   keeps running and reacts to them as it would to any press. Over the HOME (game 0) only the first line */
#define BAR_W 640
#define BAR_KEY 0x010203   /* a host's overlay: pixels of exactly this color around the note are not drawn */
static void bar_rect(int game, int *x, int *y, int *w, int *h) { *w = game ? BAR_W : 520; *h = game ? 118 : 92; *x = (CCS_FB_W - *w) / 2; *y = CCS_FB_H - 38 - *h; }
static void hold_bar(int ms, int game) {
    rect clip = { 0, 0, CCS_FB_W, CCS_FB_H }; int W, H, x, y; bar_rect(game, &x, &y, &W, &H); int by = y + H - 36;
    gfx_rrect(&P.fb, clip, x, y, W, H, 14, RGBA(0x15131F, 236)); txt(&P.f_item, x + 24, y + 36, TT("hold_menu"), 0xFFFFFF, 255);
    if (game) txt_fit(&P.f_sub, x + 24, y + 66, W - 48, TT("hold_game_gets_buttons"), 0xC9C5D8, 255);
    gfx_rrect(&P.fb, clip, x + 24, by, W - 48, 12, 6, RGBA(0x3A3550, 255)); int fw = (W - 48) * (ms > HOLD_MS ? HOLD_MS : ms) / HOLD_MS; if (fw > 12) gfx_rrect(&P.fb, clip, x + 24, by, fw, 12, 6, RGBA(0xE4000F, 255)); }
static void bar_off(void) { if (P.bar_on && gp_host_overlay) gp_host_overlay(P.H, NULL, 0, 0, 0, 0); if (P.bar_on) host_trace(P.H, "{\"ev\":\"hold_note\",\"on\":0}"); P.bar_on = 0; }
/* the note over the running game: a host with an overlay (the browser) shows the game's own picture and the note above it, drawn again at
   most every BAR_EVERY_MS; any other host gets the game's frame and the note as one picture */
static void bar_show(uint64_t now) {
    int ms = (int)(now - P.hold_t0); if (!P.bar_on) host_trace(P.H, "{\"ev\":\"hold_note\",\"on\":1,\"ms\":%d,\"overlay\":%d}", ms, gp_host_overlay != NULL);
    if (!gp_host_overlay) { draw_game_frame(0); hold_bar(ms, 1); host_present_canvas(P.H, &P.fb); P.bar_on = 1; return; }
    present_play();
    if (P.bar_on && now - P.bar_at < BAR_EVERY_MS) return;
    rect clip = { 0, 0, CCS_FB_W, CCS_FB_H }; int x, y, w, h; bar_rect(1, &x, &y, &w, &h);
    gfx_fill(&P.fb, clip, x, y, w, h, RGBA(BAR_KEY, 255)); hold_bar(ms, 1); gp_host_overlay(P.H, &P.fb, x, y, w, h); P.bar_on = 1; P.bar_at = now; }
static int setup_drawn(uint64_t now) { return P.su_uid >= 0 ? now - P.su_t0 >= HOLD_SHOW_MS : now < P.note_until; }
static void setup_bar(uint64_t now) {   /* a controller that is not set up: how to set it up, or how long to keep holding */
    if (!setup_drawn(now) || !P.fonts_ok) return; rect clip = { 0, 0, CCS_FB_W, CCS_FB_H }; int W = 860, x = (CCS_FB_W - W) / 2, y = 28, holding = P.su_uid >= 0;
    gfx_rrect(&P.fb, clip, x, y, W, holding ? 92 : 64, 14, RGBA(0x15131F, 232)); gfx_rrect_ring(&P.fb, clip, x, y, W, holding ? 92 : 64, 14, 2, RGBA(0x3A3550, 255));
    txt_fit(&P.f_sub, x + 24, y + 38, W - 48, holding ? TT("setup_keep_holding") : TT("setup_not_set_up_note"), 0xFFFFFF, 255);
    if (holding) { int ms = (int)(now - P.su_t0); gfx_rrect(&P.fb, clip, x + 24, y + 58, W - 48, 12, 6, RGBA(0x3A3550, 255)); int fw = (W - 48) * (ms > SETUP_HOLD_MS ? SETUP_HOLD_MS : ms) / SETUP_HOLD_MS;
        if (fw > 12) gfx_rrect(&P.fb, clip, x + 24, y + 58, fw, 12, 6, RGBA(0xE4000F, 255)); } }

/* ---------------- menus ---------------- */
static int g_dirty = 1;
static void kb_take(void) { X.kb_owner = 1; X.ref_x = X.pt_x; X.ref_y = X.pt_y; }   /* the highlight is the controller's/keyboard's from here (F3) */
static void m_begin(const char *title, const char *text) { g_dirty = 1; kb_take(); memset(&P.m, 0, sizeof P.m); snprintf(P.m.title, sizeof P.m.title, "%s", title); snprintf(P.m.text, sizeof P.m.text, "%s", text ? text : "");
    if (P.H) { char a[200], b[1300]; json_escape(P.m.title, a, sizeof a); json_escape(P.m.text, b, sizeof b); host_trace(P.H, "{\"ev\":\"menu\",\"title\":%s,\"text\":%s}", a, b); } }   /* tests read what each screen says */
static void m_add(const char *label, const char *sub, int act, int enabled) { if (P.m.n >= 12) return; item *i = &P.m.it[P.m.n++]; snprintf(i->label, sizeof i->label, "%s", label); snprintf(i->sub, sizeof i->sub, "%s", sub ? sub : ""); i->act = act; i->enabled = enabled; }
/* the highlight moved to an item (tests read it: a menu that opened first and then moved its highlight reports where it is now) */
static void m_focus(int act) { for (int i = 0; i < P.m.n; i++) if (P.m.it[i].act == act) { P.m.focus = i; if (P.H) host_trace(P.H, "{\"ev\":\"menu_focus\",\"state\":%d,\"focus\":%d}", P.st, i); return; } }
static void settle(void) { memcpy(P.mask, P.pad.down, sizeof P.mask); memcpy(P.gmask, P.pad.down, sizeof P.gmask); memset(P.ssg, 0, sizeof P.ssg); memset(P.rf, 0, sizeof P.rf); }   /* everything held now counts only after release (rapid fire starts over) */
static void home_cb(void *ctx, button b, in_kind k, uint64_t clock);
static void go(int st) { g_dirty = 1; g_back_st = -1;   /* a new screen: its own blurred picture behind */
    if (P.st == ST_HOME && st != ST_HOME && P.hm) { input_focus(&P.hin, 0, home_cb, NULL); input_focus(&P.hin, 1, home_cb, NULL); }   /* the HOME stops listening: a button pressed there (the A that opened Settings) is released there, or the HOME would take its next press for the same one */
    P.prev_st = P.st; P.st = st; settle(); P.holding = P.focus_modal = 0; bar_off();
    if (P.H && P.m.n && st != ST_PLAY && st != ST_HOME && st != ST_QUIT) {   /* tests read which choices a screen has, in order, and which is highlighted */
        char b[1600]; size_t k = (size_t)snprintf(b, sizeof b, "{\"ev\":\"menu_items\",\"state\":%d,\"focus\":%d,\"items\":[", st, P.m.focus);
        for (int i = 0; i < P.m.n && k < sizeof b - 160; i++) { char e[200]; json_escape(P.m.it[i].label, e, sizeof e); k += (size_t)snprintf(b + k, sizeof b - k, "%s[%s,%d,%d]", i ? "," : "", e, P.m.it[i].act, P.m.it[i].enabled); }
        snprintf(b + k, sizeof b - k, "]}"); host_trace(P.H, "%s", b); } if (gp_host_prompts && (st == ST_PLAY || st == ST_HOME || st == ST_QUIT || st == ST_NAME || st == ST_LEARN)) gp_host_prompts(P.H, "", 0, 0, 0, 0); host_trace(P.H, "{\"ev\":\"state\",\"to\":%d}", st);
    if (P.H && host_embedded(P.H)) { char l[64]; snprintf(l, sizeof l, "state %d %d", st, P.game_on); host_send(P.H, l); } }   /* the Preview's toolbar knows whether a game is open */
/* a save's time as people read it (F4): the date with its year, the time with seconds and the time zone as an offset from UTC, in
   this device's local time ("Nov 6, 2026, 4:38:16 AM UTC-6"); stored in UTC as the moment the save was written. gp_local_time (gp_util.c)
   does the conversion: the browser's own time zone in the browser build */
static void when(const char *iso, char *out, size_t n) { if (gp_local_time(iso, out, n)) ccs_l10n_copy(out, n, TT("time_unknown")); }
static int home_mode(void) { return !strcmp(P.c.mode, "home"); }

/* Slot 2 or Slot 2 · Before the castle; and Saved Nov 6, 2026, 4:38:16 AM UTC-6 (a save without a recorded time says so: F4) */
static void slot_label(int s, char *out, size_t n) { char nm[GP_NAME_MAX * 4 + 1]; gp_slot_name(&P.L, s, nm, sizeof nm); if (nm[0]) tfill(out, n, TT("slot_with_name"), 2, "slot", dig(s), "name", nm); else tfill(out, n, TT("slot"), 1, "slot", dig(s)); }
static void slot_named(int s, char *out, size_t n) { char nm[GP_NAME_MAX * 4 + 1]; gp_slot_name(&P.L, s, nm, sizeof nm); if (nm[0]) tfill(out, n, TT("slot_with_quoted_name"), 2, "slot", dig(s), "name", nm); else tfill(out, n, TT("slot"), 1, "slot", dig(s)); }
static void saved_at_as(const gp_state_info *i, char *out, size_t n, int cap) {   /* cap: the words that begin a line ("Saved ...") */
    char w[64]; if (gp_local_time(i->created, w, sizeof w)) ccs_l10n_copy(out, n, cap ? TT("saved_unknown_line") : TT("saved_unknown")); else tfill(out, n, cap ? TT("saved_time_line") : TT("saved_time"), 1, "time", w); }
static void saved_at(const gp_state_info *i, char *out, size_t n) { saved_at_as(i, out, n, 0); }
static void show_message(const char *title, const char *text, int back_st) { m_begin(title, text); m_add(TT("ok"), "", A_OK, 1); P.msg_back_st = back_st; go(ST_MESSAGE); }
static const char *slot_n(int k) { static char n[GP_SLOTS][8]; snprintf(n[k - 1], 8, "slot%d", k); return n[k - 1]; }
static int slots_valid(void) { int v = 0; for (int k = 1; k <= GP_SLOTS; k++) { gp_state_info i; gp_state_info_read(&P.L, slot_n(k), &i); v += i.st == GS_OK; } return v; }
/* every launch, before any game frame: the person chooses. Nothing here writes a save; Start New Game boots the game as switched on */
/* the host's own screens (the browser's shared screens: gp_host_panels), listed only where the host has them */
/* the host's own screens (gp_host_panels): Saved Progress directly; Button Pictures, About and Licenses & Source under More */
static int more_from = ST_MENU;   /* the menu More was opened from (the start choices or the Game Menu): its Back returns there */
static void panel_items(void) {
    int has = gp_host_panels ? gp_host_panels(P.H) : 0;
    if (has & GP_PANEL_SAVES) m_add(TT("saved_progress"), TT("saved_progress_sub"), A_PANEL_SAVES, 1);
    if ((has & GP_PANEL_HOST) && gp_host_panel_label) { char l[96]; if (gp_host_panel_label(P.H, GP_PANEL_HOST, l, sizeof l) && l[0]) m_add(l, "", A_PANEL_HOST, 1); }   /* the host's own command, in its words */
    if (has & (GP_PANEL_PICTURES | GP_PANEL_INFO | GP_PANEL_LICENSES)) m_add(TT("more_item"), TT("more_sub"), A_MORE, 1); }
static void open_more(int from) {
    int has = gp_host_panels ? gp_host_panels(P.H) : 0; more_from = from; m_begin(TT("more_title"), "");
    if (has & GP_PANEL_PICTURES) m_add(TT("button_pictures"), TT("button_pictures_sub"), A_PANEL_PICTURES, 1);
    if (has & GP_PANEL_INFO) m_add(TT("about"), TT("about_sub"), A_PANEL_INFO, 1);
    if (has & GP_PANEL_LICENSES) m_add(TT("licenses"), TT("licenses_sub"), A_PANEL_LICENSES, 1);
    m_add(TT("back"), "", A_MORE_BACK, 1); go(ST_MORE); }
static void open_panel(int which) { host_trace(P.H, "{\"ev\":\"panel_open\",\"which\":%d,\"state\":%d}", which, P.st); if (gp_host_panel_open) gp_host_panel_open(P.H, which, 0); }
static void open_start(void) {
    gp_last lu; gp_last_read(&P.L, &lu); int valid = slots_valid(), any = gp_any_slot(&P.L); gp_state_info li; gp_state_info_read(&P.L, GP_LEGACY, &li);
    char sub[200], w[48];
    int syn = CS.mode != CS_OFF && CS.pending, bef = syn && lu.st == LU_OK && lu.slot >= 1 && lu.slot <= GP_SLOTS && CS.before[lu.slot];   /* a synced save not started from yet (cs_begin) */
    { int ids[8], n = host_pad_list(P.H, ids, 8), un = 0; for (int i = 0; i < n; i++) un |= !host_pad_configured(P.H, ids[i]);
      char lt[300] = ""; if (lu.st == LU_OK) { char nm[120], at[96]; slot_named(lu.slot, nm, sizeof nm); saved_at(&lu.info, at, sizeof at); tfill(lt, sizeof lt, TT("start_last_used"), 2, "slot", nm, "time", at); }
      char tx[600], t2[600]; tjoin(t2, sizeof t2, syn ? TT("start_intro_synced") : TT("start_intro"), lt); tjoin(tx, sizeof tx, t2, un ? TT("start_setup_note") : "");
      m_begin(P.cur->title, tx); }
    if (lu.st == LU_OK) { char lb[120], at[96]; slot_label(lu.slot, lb, sizeof lb); saved_at(&lu.info, at, sizeof at); tfill(sub, sizeof sub, bef ? TT("last_used_sub_before_sync") : TT("last_used_sub"), 2, "slot", lb, "time", at); }
    else if (lu.st == LU_NONE) ccs_l10n_copy(sub, sizeof sub, valid ? TT("last_used_not_known") : TT("last_used_none"));
    else if (lu.st == LU_DAMAGED) tfill(sub, sizeof sub, TT("last_used_damaged"), 1, "reason", lu.why);
    else tfill(sub, sizeof sub, TT("last_used_unusable"), 2, "slot", dig(lu.slot), "reason", lu.why);
    m_add(TT("load_last_used"), sub, A_LAST, lu.st == LU_OK);
    if (valid) tfill(sub, sizeof sub, TT("slots_saved"), 2, "saved", dig(valid), "slots", dig(GP_SLOTS)); else ccs_l10n_copy(sub, sizeof sub, any ? TXK("no_slot_loadable") : TT("no_slot_saved"));
    m_add(TT("load_slot_item"), sub, A_LOADSLOTS, valid > 0);
    m_add(TT("start_new_game"), syn ? TT("start_new_game_sub_synced") : TT("start_new_game_sub"), A_TITLE, 1);
    if (li.st != GS_EMPTY) { when(li.created, w, sizeof w); if (li.st == GS_OK) tfill(sub, sizeof sub, TT("legacy_sub"), 1, "time", w); else tfill(sub, sizeof sub, TT("legacy_unusable"), 1, "reason", li.why);
        m_add(TT("legacy_item"), sub, A_LEGACY, li.st == GS_OK); }
    m_add(TT("game_settings_item"), TT("game_settings_start_sub"), A_GSET, 1);   /* F8: the same record and screens as in the game menu */
    panel_items();
    m_add(home_mode() ? TT("back_to_home") : TT("close_game"), TT("nothing_changes"), A_BACK, 1);
    m_focus(lu.st == LU_OK && !syn && !CS.unsure ? A_LAST : A_TITLE); go(ST_START);   /* a synced save (or a cart.sav whose generation number could not be read): Start New Game
                                                                                         continues from it (Load Last Used stays offered) */
    if (P.c.cart_sync == CS_OFF) host_trace(P.H, "{\"ev\":\"start_menu\",\"last\":%d,\"last_slot\":%d,\"valid\":%d,\"legacy\":%d}", (int)lu.st, lu.slot, valid, (int)li.st);
    else host_trace(P.H, "{\"ev\":\"start_menu\",\"last\":%d,\"last_slot\":%d,\"valid\":%d,\"legacy\":%d,\"synced\":%d,\"before\":%d,\"unsure\":%d}", (int)lu.st, lu.slot, valid, (int)li.st, syn, bef, CS.unsure); }
static void open_menu(void) {
    host_audio_pause(P.H, 1); int valid = slots_valid();
    m_begin(TT("game_menu_title"), TT("game_menu_text"));
    m_add(TT("keep_playing"), "", A_KEEP, 1);
    m_add(TT("save_slot_item"), TT("save_slot_sub"), A_SAVESLOTS, 1);
    m_add(TT("load_slot_item"), valid ? "" : TT("no_slot_saved"), A_LOADSLOTS, valid > 0);
    m_add(home_mode() ? TT("return_home_without_saving") : TT("exit_without_saving"), TT("no_slot_written_own_kept"), A_EXIT_NOSAVE, 1);
    m_add(TT("game_settings_item"), TT("game_settings_sub"), A_GSET, 1);
    m_add(TT("controllers_item"), TT("controllers_sub"), A_PADS, 1);
    if (TX_WINDOW) m_add(host_fullscreen(P.H) ? TT("window") : TT("full_screen"), TT("fullscreen_sub"), A_FULLSCREEN, 1);
    panel_items();
    m_focus(A_KEEP); go(ST_MENU); host_trace(P.H, "{\"ev\":\"menu_open\",\"frames\":%llu}", (unsigned long long)emu_frames()); }
/* mode 0 load, 1 save, 2 copy the earlier automatic save into a slot */
static void open_slots(int mode) {
    if (P.st == ST_START) P.slots_from_start = 1; else if (P.st == ST_MENU) P.slots_from_start = 0;
    gp_last lu; gp_last_read(&P.L, &lu); gp_state_info li; char lw[48] = ""; if (mode == 2) { gp_state_info_read(&P.L, GP_LEGACY, &li); when(li.created, lw, sizeof lw); }
    P.slot_mode = mode; char t[300];
    if (mode == 3) ccs_l10n_copy(t, sizeof t, TT("slots_name_text"));
    else if (mode == 1) ccs_l10n_copy(t, sizeof t, TT("slots_save_text"));
    else if (mode == 2) tfill(t, sizeof t, TT("slots_copy_text"), 1, "time", lw);
    else ccs_l10n_copy(t, sizeof t, P.slots_from_start ? TT("slots_load_text_start") : TT("slots_load_text_game"));
    m_begin(mode == 1 ? TT("slots_save_title") : mode == 2 ? TT("slots_copy_title") : mode == 3 ? TT("slots_name_title") : TT("slots_load_title"), t);
    for (int s = 1; s <= GP_SLOTS; s++) { gp_state_info i; char lab[120], sub[160], at[96]; gp_state_info_read(&P.L, slot_n(s), &i); saved_at_as(&i, at, sizeof at, 1); slot_label(s, lab, sizeof lab);
        if (i.st == GS_EMPTY) ccs_l10n_copy(sub, sizeof sub, TT("slot_empty")); else if (i.st == GS_OK) { if (lu.st == LU_OK && lu.slot == s) tfill(sub, sizeof sub, TT("slot_last_used"), 1, "time", at); else snprintf(sub, sizeof sub, "%s", at); }
        else tfill(sub, sizeof sub, i.st == GS_INCOMPATIBLE ? TT("slot_cannot_be_used") : TT("slot_damaged"), 1, "reason", i.why);
        m_add(lab, sub, A_SLOT1 + s - 1, mode ? 1 : i.st == GS_OK); }
    if (mode == 0 || mode == 1) m_add(TT("name_slot_item"), TT("name_slot_sub"), A_NAMESLOTS, 1);
    m_add(TT("back"), "", A_BACK, 1); m_focus(A_SLOT1); if (!mode) for (int s = 1; s <= GP_SLOTS; s++) if (P.m.it[s - 1].enabled) { m_focus(A_SLOT1 + s - 1); break; }
    go(ST_SLOTS);
    { gp_state_info i[GP_SLOTS]; for (int s = 0; s < GP_SLOTS; s++) gp_state_info_read(&P.L, slot_n(s + 1), &i[s]);
      host_trace(P.H, "{\"ev\":\"slots\",\"mode\":\"%s\",\"status\":[%d,%d,%d,%d]}", mode == 1 ? "save" : mode == 2 ? "legacy" : mode == 3 ? "name" : "load", i[0].st, i[1].st, i[2].st, i[3].st); } }
static int sram_flush(int force);
static void open_focus_paused(void) {   /* the game window lost focus while the game ran: it waits until the person chooses. Its cartridge save is
                                           written now (a phone app sent to the background may not run again before it is closed); a refusal is
                                           taken at the next check, as any other */
    sram_flush(1);
    host_audio_pause(P.H, 1); host_trace(P.H, "{\"ev\":\"focus_pause\",\"frames\":%llu}", (unsigned long long)emu_frames());
    m_begin(TT("paused_title"), TT("paused_text"));
    m_add(TT("keep_playing"), "", A_KEEP, 1); m_add(TT("game_menu_item"), TT("game_menu_sub"), A_GAME_MENU, 1); m_focus(A_KEEP); go(ST_MESSAGE); P.msg_back_st = -1; P.focus_modal = 1; }
static const char *leave_label(void) { return P.c.leave_label[0] ? P.c.leave_label : TX_LEAVE; }
static void open_home_menu(void) {   /* the 3-second SELECT + START or Esc on a HOME: everything a controller needs there, closing included */
    m_begin(TT("home_menu_title"), TX_HOME_MENU); m_add(TT("keep_browsing"), "", A_KEEP_BROWSING, 1); m_add(TT("controllers_item"), TT("controllers_sub"), A_PADS, 1);
    if (TX_WINDOW) m_add(host_fullscreen(P.H) ? TT("window") : TT("full_screen"), TT("fullscreen_sub"), A_FULLSCREEN, 1); m_add(leave_label(), P.c.leave_label[0] ? P.c.leave_sub : TX_LEAVE_SUB, A_CLOSE_HOME, 1); go(ST_HOMEMENU); }
#ifdef __wasm__   /* the browser host sets up only controllers without the standard layout (host_web.c), as Windows sets up only the ones that are not Xbox-compatible */
#define PADK(k) TT(k "_browser")
#else
#define PADK(k) TT(k "_windows")
#endif
#define PAD_SETUP_FOR PADK("pad_setup_for")
static void open_pads(void) {
    char t[600]; host_pads(P.H, t, sizeof t); m_begin(TT("pads_title"), t); int n = host_pad_count(P.H);
    if (n) for (int p = 0; p < GP_PLAYERS; p++) {   /* who plays each player, and the way to choose (every connected controller) */
        char sub[160], l[128]; ccs_l10n_copy(sub, sizeof sub, TX_NO_PAD); for (int i = 0; i < n; i++) { int who; host_pad_info(P.H, i, l, sizeof l, &who); if (who == p) { tfill(sub, sizeof sub, TT("pads_now"), 1, "controller", l); break; } }
        m_add(p ? TT("pick_player2") : TT("pick_player1"), sub, p ? A_PICK2 : A_PICK1, 1); }
    m_add(TT("swap_players"), TT("swap_players_sub"), A_SWAP, 1);
    if (TX_PAD_SETUP) m_add(TT("set_up_pad_item"), PAD_SETUP_FOR, A_LEARN, 1);
    m_add(TT("back"), "", A_BACK, 1); m_focus(A_BACK); go(ST_PADS); }

static void home_cb(void *ctx, button b, in_kind k, uint64_t clock);
#define PICK_MAX 5   /* controllers listed in the chooser (the menu fits the screen) */
static void act(int a);
static void wait_begin(int kind, int arg, const char *title);
static int io_async(void);
static void open_pick(int p) {   /* every connected controller; a button on one highlights it here and its A chooses it */
    char ti[64], t[300]; P.pick_player = p; tfill(ti, sizeof ti, TT("pick_title"), 1, "player", dig(p + 1));
    tfill(t, sizeof t, TT("pick_text"), 1, "player", dig(p + 1));
    m_begin(ti, t); int n = host_pad_count(P.H), cur = -1;
    for (int i = 0; i < n && i < PICK_MAX; i++) { char l[128]; int who; host_pad_info(P.H, i, l, sizeof l, &who);
        m_add(l, who == 0 ? TT("plays_player1") : who == 1 ? TT("plays_player2") : TT("not_playing"), A_PICK_DEV + i, 1); if (who == p) cur = i; }
    m_add(TX_PICK_NONE, TT("pick_none_sub"), A_PICK_NONE, 1);
    m_add(TT("connection_order"), TT("connection_order_sub"), A_PICK_AUTO, 1);
    m_add(TT("back"), "", A_BACK, 1); if (cur >= 0) m_focus(A_PICK_DEV + cur); else m_focus(A_BACK); go(ST_PICK); }
static void pick_by_controller(void) {   /* in the chooser: the controller whose button went down is highlighted; its A chooses it */
    int a, d = host_pad_pressed(P.H, &a); if (d < 0 || d >= PICK_MAX) return;
    host_trace(P.H, "{\"ev\":\"pick_press\",\"device\":%d,\"action\":%d}", d, a);
    if (a == GA_A) act(A_PICK_DEV + d); else { m_focus(A_PICK_DEV + d); g_dirty = 1; } }
/* ---------------- Game Settings, HOME Settings, Gameplay Defaults ----------------
   One model (gp.h): a record per exact game and the defaults. Every way in edits the same record: the game menu (the running game), the
   HOME's Game Details (that game), HOME Settings > Selected Game Settings (the game highlighted when Settings opened). Edits are a draft
   until Save Settings; Cancel or B drops them. A running game uses them when Keep Playing resumes it; a game started later reads them. */
enum { GS_FROM_GAME, GS_FROM_DETAILS, GS_FROM_HSET, GS_FROM_START };
enum { GP_TOP, GP_RAPID, GP_CTRL, GP_PIC };
static const char *onoff(int v) { return v ? TT("on") : TT("off"); }
static const char *SPEED_KEY[3] = { "player.gp_session.speed_slow", "player.gp_session.speed_medium", "player.gp_session.speed_fast" };
#define SPEED_LABEL(i) ccs_l10n(SPEED_KEY[i])
static void gs_current(gp_defaults *d, gp_effective *e) {   /* the defaults on disk and what the draft resolves to */
    gp_defaults_load(P.c.gset, d); gp_resolve(d, &P.gs_draft, &P.s, e); }
static int gs_changed(void) { return memcmp(&P.gs_draft, &X.gs_orig, sizeof P.gs_draft) != 0; }
static void field_sub(char *out, size_t n, int v, const char *on, const char *off, int eff) {
    if (v == GP_UNSET) tfill(out, n, TT("use_default"), 1, "value", eff ? on : off); else snprintf(out, n, "%s", v ? on : off); }
static void open_gset(void);
static void open_hset(void);
static void open_start(void);
static void gs_back_to_caller(void) {   /* where Game Settings was opened from */
    if (P.gs_from == GS_FROM_START && P.game_on) { open_start(); m_focus(A_GSET); }   /* F8: back to the start choices; nothing starts by itself */
    else if (P.gs_from == GS_FROM_GAME && P.game_on) open_menu(); else if (P.gs_from == GS_FROM_HSET) open_hset(); else go(ST_HOME); }
static void open_gset(void) {
    gp_game *g = P.gs_game; if (!g) { gs_back_to_caller(); return; }
    int keep = P.st == ST_GSET ? P.m.focus : 0; gp_defaults d; gp_effective e; gs_current(&d, &e); char t[600], sub[200];
    if (P.gs_page == GP_TOP) {
        char gt[420]; if (g->version[0]) tfill(gt, sizeof gt, TT("game_with_version"), 2, "title", g->title, "version", g->version); else snprintf(gt, sizeof gt, "%s", g->title);
        tfill(t, sizeof t, tsel(TXKEY("gset_intro"), gs_changed() ? "unsaved" : "other"), 1, "game", gt);
        m_begin(TT("game_settings_title"), t);
        tfill(sub, sizeof sub, TT("rapid_summary"), 5, "p1a", onoff(e.rapid[0][0]), "p1b", onoff(e.rapid[0][1]), "p2a", onoff(e.rapid[1][0]), "p2b", onoff(e.rapid[1][1]), "speed", SPEED_LABEL(e.speed));
        m_add(TT("rapid_item"), sub, A_GSET_FIELD + 0, 1);
        field_sub(sub, sizeof sub, P.gs_draft.swap_ab, TT("on"), TT("off"), e.swap_ab); { char s2[200]; tfill(s2, sizeof s2, TT("swap_summary"), 1, "value", sub); m_add(TT("controls_item"), s2, A_GSET_FIELD + 1, 1); }
        tfill(sub, sizeof sub, TT("picture_summary"), 2, "shape", e.tv_aspect ? TT("tv_proportions") : TT("square_pixels"), "scaling", e.integer_scale ? TT("scaling_on") : TT("scaling_off")); m_add(TT("picture_item"), sub, A_GSET_FIELD + 2, 1);
        m_add(TT("save_settings"), P.gs_from == GS_FROM_GAME ? TT("save_settings_sub_game") : TT("save_settings_sub_start"), A_GSET_SAVE, 1);
        m_add(TT("reset_settings_item"), TT("reset_settings_sub"), A_GSET_RESET, 1);
        m_add(gs_changed() ? TT("discard_changes") : TT("back"), gs_changed() ? TT("discard_settings_sub") : TT("nothing_was_changed_sub"), A_GSET_CANCEL, 1);
    } else if (P.gs_page == GP_RAPID) {
        m_begin(TT("rapid_title"), TXK("rapid_text"));
        static const char *LAB[4] = { "player.gp_session.rapid_p1a", "player.gp_session.rapid_p1b", "player.gp_session.rapid_p2a", "player.gp_session.rapid_p2b" };
        for (int i = 0; i < 4; i++) { field_sub(sub, sizeof sub, P.gs_draft.rapid[i / 2][i % 2], TT("on"), TT("off"), e.rapid[i / 2][i % 2]); m_add(ccs_l10n(LAB[i]), sub, A_GSET_FIELD + 3 + i, 1); }
        if (P.gs_draft.speed == GP_UNSET) tfill(sub, sizeof sub, TT("use_default"), 1, "value", SPEED_LABEL(e.speed)); else snprintf(sub, sizeof sub, "%s", SPEED_LABEL(P.gs_draft.speed));
        m_add(TT("speed"), sub, A_GSET_FIELD + 7, 1); m_add(TT("back_to_game_settings"), TT("changes_wait"), A_GSET_FIELD + 15, 1);
    } else if (P.gs_page == GP_CTRL) {
        m_begin(TT("controls_title"), TXK("controls_text"));
        field_sub(sub, sizeof sub, P.gs_draft.swap_ab, TT("on"), TT("off"), e.swap_ab); m_add(TT("swap_ab"), sub, A_GSET_FIELD + 8, 1);
        m_add(TT("back_to_game_settings"), TT("change_waits"), A_GSET_FIELD + 15, 1);
    } else {
        m_begin(TT("picture_title"), TXK("picture_text"));
        field_sub(sub, sizeof sub, P.gs_draft.tv_aspect, TT("tv_proportions"), TT("square_pixels"), e.tv_aspect); m_add(TT("proportions"), sub, A_GSET_FIELD + 9, 1);
        field_sub(sub, sizeof sub, P.gs_draft.integer_scale, TT("on"), TT("off"), e.integer_scale); m_add(TT("whole_number_scaling"), sub, A_GSET_FIELD + 10, 1);
        m_add(TT("back_to_game_settings"), TT("changes_wait"), A_GSET_FIELD + 15, 1);
    }
    if (keep < P.m.n) P.m.focus = keep; ccs_l10n_copy(P.m.hint, sizeof P.m.hint, P.gs_page != GP_TOP ? TT("hint_change_back_not_saved") : gs_changed() ? TT("hint_change_discard") : TT("hint_change_back"));
    prompts(P.m.prompt, sizeof P.m.prompt, TT("prompt_select_or_change"), P.gs_page != GP_TOP ? TT("prompt_back_not_saved") : gs_changed() ? TT("prompt_discard") : TT("prompt_back"));
    if (P.st != ST_GSET) go(ST_GSET); else g_dirty = 1;
    char id[400]; json_escape(g->id, id, sizeof id); host_trace(P.H, "{\"ev\":\"game_settings\",\"id\":%s,\"page\":%d,\"from\":%d}", id, P.gs_page, P.gs_from); }
static void gset_begin(gp_game *g, int from) {   /* a fresh draft from the game's record on disk */
    P.gs_game = g; P.gs_from = from; P.gs_page = GP_TOP; gp_prefs_none(&P.gs_draft);
    if (g && gp_prefs_load(P.c.gset, g->sha, &P.gs_draft)) { gp_prefs_none(&P.gs_draft); host_trace(P.H, "{\"ev\":\"game_prefs_unreadable\"}"); }
    X.gs_orig = P.gs_draft;
    if (P.st == ST_GSET) P.st = ST_MENU;   /* (re)entered: the focus starts at the top */
    open_gset(); }
static int cyc3(int v, int dir) { int o[3] = { GP_UNSET, 1, 0 }, k = v == GP_UNSET ? 0 : v ? 1 : 2; k = (k + (dir < 0 ? 2 : 1)) % 3; return o[k]; }   /* Use Default -> On -> Off */
static int cyc_speed(int v, int dir) { int o[4] = { GP_UNSET, GP_SPEED_SLOW, GP_SPEED_MEDIUM, GP_SPEED_FAST }, k = v == GP_UNSET ? 0 : v + 1; k = (k + (dir < 0 ? 3 : 1)) % 4; return o[k]; }
static void gset_field(int f, int dir) {   /* A or Left/Right on a field */
    int keep = P.m.focus;
    if (f >= 0 && f <= 2) { P.gs_page = f == 0 ? GP_RAPID : f == 1 ? GP_CTRL : GP_PIC; P.m.focus = 0; P.st = ST_MENU; open_gset(); return; }
    if (f == 15) { int back = P.gs_page == GP_RAPID ? 0 : P.gs_page == GP_CTRL ? 1 : 2; P.gs_page = GP_TOP; P.st = ST_MENU; open_gset(); P.m.focus = back; return; }
    if (f >= 3 && f <= 6) P.gs_draft.rapid[(f - 3) / 2][(f - 3) % 2] = cyc3(P.gs_draft.rapid[(f - 3) / 2][(f - 3) % 2], dir);
    else if (f == 7) P.gs_draft.speed = cyc_speed(P.gs_draft.speed, dir);
    else if (f == 8) P.gs_draft.swap_ab = cyc3(P.gs_draft.swap_ab, dir);
    else if (f == 9) P.gs_draft.tv_aspect = cyc3(P.gs_draft.tv_aspect, dir);
    else if (f == 10) P.gs_draft.integer_scale = cyc3(P.gs_draft.integer_scale, dir);
    open_gset(); P.m.focus = keep; host_trace(P.H, "{\"ev\":\"game_setting_changed\",\"field\":%d}", f); }
static void apply_prefs(void) {   /* the running game: resolve again and show the picture as chosen */
    if (!P.cur) return; if (gp_defaults_load(P.c.gset, &P.gdef)) gp_defaults_builtin(&P.gdef);
    P.prefs_bad = gp_prefs_load(P.c.gset, P.cur->sha, &P.gpref) != 0; if (P.prefs_bad) gp_prefs_none(&P.gpref);
    gp_resolve(&P.gdef, &P.gpref, &P.s, &P.eff); host_set_picture(P.H, P.eff.tv_aspect, P.eff.integer_scale); memset(P.rf, 0, sizeof P.rf);
    host_trace(P.H, "{\"ev\":\"game_prefs\",\"rapid\":[[%d,%d],[%d,%d]],\"speed\":%d,\"swap_ab\":%d,\"tv_aspect\":%d,\"integer\":%d,\"unreadable\":%d}",
               P.eff.rapid[0][0], P.eff.rapid[0][1], P.eff.rapid[1][0], P.eff.rapid[1][1], P.eff.speed, P.eff.swap_ab, P.eff.tv_aspect, P.eff.integer_scale, P.prefs_bad); }
/* ---------------- HOME Music ----------------
 * The selected song plays while the HOME is in front: the whole song, then again from its beginning. It pauses at once while
 * a game starts or runs (the start choices included), while the window is not in front and when the HOME closes, and goes on from
 * where it was. The choice is this computer's (home-music.json beside the Studio's data; absent: On; unreadable: Off until chosen
 * again). The file is PCM, 16-bit stereo at 48,000 Hz, read in pieces into the same sound device the games use, never both at once.
 * A build made with GP_HOME_MP3 also plays the song as MP3 (gp_mp3.c): held in memory and decoded a piece at a time by the same reader
 * (the host's sound thread on the console), from its first real sample to its last, then from its beginning again with nothing added
 * or left out at the join; going on from where it paused is a seek to that frame. */
static struct { FILE *f; long off; uint32_t frames, pos, loops; int avail, on, playing, focused, source, session, seq, noout, threaded;
#ifdef GP_HOME_MP3
    struct gp_mp3 *mp3; uint8_t *mp3buf;
#endif
} MU = { .focused = 1 };   /* threaded: the host's thread reads the song (K3D1-F2) */   /* noout: no sound output opened (said once) */
static const char *MU_SRC[3] = { "default", "saved", "unreadable" };
static void mu_trace(const char *ev) { host_trace(P.H, "{\"ev\":\"%s\",\"on\":%s,\"pos\":%u,\"frames\":%u,\"loops\":%u,\"source\":\"%s\"}", ev, MU.on ? "true" : "false", MU.pos, MU.frames, MU.loops, MU_SRC[MU.source]);
    if (P.H && host_embedded(P.H)) { char l[96]; snprintf(l, sizeof l, "music %s %s %s %s", ev, MU.on ? "on" : "off", MU_SRC[MU.source], MU.focused ? "front" : "away"); host_send(P.H, l); } }   /* the Preview says what really plays (F12) */
static void mu_pref_load(void) {
    MU.on = 1; MU.source = 0; if (!P.c.music_pref[0]) return; uint8_t *b; size_t len; FILE *t = fopen(P.c.music_pref, "rb"); if (!t) { MU.source = errno == ENOENT ? 0 : 2; MU.on = MU.source == 0; return; } fclose(t);
    if (gp_read_file(P.c.music_pref, &b, &len, 4096)) { MU.on = 0; MU.source = 2; return; }
    char err[80]; jval *j = json_parse((const char *)b, len, err, sizeof err); free(b); const char *v = j && j->t == J_OBJ && !strcmp(js(j, "schema"), "ccs-home-music/1") ? js(j, "music") : "";
    if (!strcmp(v, "on") || !strcmp(v, "off")) { MU.on = !strcmp(v, "on"); MU.source = 1; } else { MU.on = 0; MU.source = 2; } json_free(j); }
static int mu_pref_save(void) { char b[80]; int n = snprintf(b, sizeof b, "{\"schema\":\"ccs-home-music/1\",\"music\":\"%s\"}", MU.on ? "on" : "off"); return P.c.music_pref[0] ? gp_write_atomic(P.c.music_pref, b, (size_t)n) : -1; }
#ifdef GP_HOME_MP3
static void mu_open_mp3(void) {   /* the whole MP3 file into memory (at most 16 MB), then its decoder (gp_mp3_open refuses a file whose length it cannot trust) */
    size_t len = 0; char why[200];
    if (gp_read_file(P.c.music, &MU.mp3buf, &len, 16u * 1000u * 1000u)) { MU.mp3buf = NULL; host_trace(P.H, "{\"ev\":\"music_unavailable\",\"why\":\"the HOME Music file cannot be read\"}"); return; }
    MU.mp3 = gp_mp3_open(MU.mp3buf, len, &MU.frames, why, sizeof why);
    if (!MU.mp3) { char e[400]; json_escape(why, e, sizeof e); free(MU.mp3buf); MU.mp3buf = NULL; host_trace(P.H, "{\"ev\":\"music_unavailable\",\"why\":%s}", e); return; }
    MU.avail = 1; host_trace(P.H, "{\"ev\":\"music_format\",\"format\":\"mp3\",\"frames\":%u,\"file_bytes\":%llu,\"decoder_heap\":%llu}", MU.frames, (unsigned long long)len, (unsigned long long)gp_mp3_heap(MU.mp3));
    mu_trace("music_ready"); }
#endif
static void mu_open(void) {   /* the WAV header: PCM, 2 channels, 48,000 Hz, 16 bits; then where its samples start */
    if (!home_mode() || !P.c.music[0]) return; mu_pref_load(); FILE *f = fopen(P.c.music, "rb"); uint8_t h[12], c[8], fm[16]; int fmt = 0;
#ifdef GP_HOME_MP3
    if (f && fread(h, 1, 12, f) == 12 && (!memcmp(h, "ID3", 3) || (h[0] == 0xff && (h[1] & 0xe0) == 0xe0))) { fclose(f); mu_open_mp3(); return; }   /* an MP3 file */
    if (f) fseek(f, 0, SEEK_SET);
#endif
    if (!f || fread(h, 1, 12, f) != 12 || memcmp(h, "RIFF", 4) || memcmp(h + 8, "WAVE", 4)) { if (f) fclose(f); host_trace(P.H, "{\"ev\":\"music_unavailable\",\"why\":\"the HOME Music file cannot be read\"}"); return; }
    for (;;) { if (fread(c, 1, 8, f) != 8) break; uint32_t sz = (uint32_t)c[4] | (uint32_t)c[5] << 8 | (uint32_t)c[6] << 16 | (uint32_t)c[7] << 24;
        if (!memcmp(c, "fmt ", 4) && sz >= 16 && fread(fm, 1, 16, f) == 16) { fmt = (fm[0] | fm[1] << 8) == 1 && (fm[2] | fm[3] << 8) == 2 && ((uint32_t)fm[4] | (uint32_t)fm[5] << 8 | (uint32_t)fm[6] << 16) == 48000 && (fm[14] | fm[15] << 8) == 16; if (sz > 16) fseek(f, (long)(sz - 16 + (sz & 1)), SEEK_CUR); }
        else if (!memcmp(c, "data", 4)) { if (fmt && sz >= 4) { MU.f = f; MU.off = ftell(f); MU.frames = sz / 4; MU.avail = 1; } break; }
        else fseek(f, (long)(sz + (sz & 1)), SEEK_CUR); }
    if (!MU.avail) { fclose(f); host_trace(P.H, "{\"ev\":\"music_unavailable\",\"why\":\"the HOME Music file is not 16-bit stereo PCM at 48000 Hz\"}"); return; }
    mu_trace("music_ready"); }
static int audio_at(int rate) {   /* the sound device at this rate (the HOME Music and a game use the same device, one after the other) */
    if (P.audio_ok == 1 && P.audio_rate != rate) { host_audio_close(P.H); P.audio_ok = 0; }
    if (P.audio_ok == 0) { P.audio_ok = host_audio_open(P.H, rate) == 0 ? 1 : -1; P.audio_rate = rate; } return P.audio_ok == 1; }
static void mu_offer(void) { if (P.hm && MU.avail) { int was = home_music(P.hm, NULL, 0); home_music_offer(P.hm, MU.on); MU.seq = home_music_seq(P.hm); if (was >= 0 && was != MU.on) home_emit_state(P.hm); } }   /* the HOME's badge shows this window's choice; a changed one is reported (the Preview reads the HOME's state from it) */
static int mu_wanted(void) { return MU.avail && MU.on && MU.focused && home_mode() && !P.game_on && P.st != ST_START && P.st != ST_PLAY && P.st != ST_QUIT; }
static int home_covers(void) { int cb, ahead; host_home_pace(&cb, &ahead); return cb; }   /* covers decoded per pass of the HOME's loop, by host */
/* the song's next frames from where it is, from its beginning again after its end (whole song, then loop); 0 when the file cannot be read.
   Run by the session's thread, or, handed over (MU.threaded), by the host's sound thread under its lock: the session touches the file and the
   position again only after taking it back (gp_host_audio_source(NULL) returns once no fill runs) */
/* the console plays HOME Music at half its recorded level (about -6 dB): the song is mastered much louder than the console's games. Only
   here, where the song's samples leave for the sound device, and once: the package's file, games' sound and the console's volume are
   unchanged. The computer and the browser play it as recorded (their own volume controls are at hand) */
static void mu_level(int16_t *b, uint32_t frames) {
#if defined(CCS_CONSOLE)
    for (uint32_t i = 0; i < frames * 2; i++) b[i] = (int16_t)(b[i] / 2);
#else
    (void)b; (void)frames;
#endif
}
static uint32_t mu_fill(void *ctx, int16_t *b, uint32_t frames) { (void)ctx;
    uint32_t k = MU.frames - MU.pos; if (k > frames) k = frames;
#ifdef GP_HOME_MP3
    if (MU.mp3) {   /* decoded here, a piece at a time; at its last frame the decoder goes back to its first (gp_mp3_seek: its state rebuilt) */
        if (!MU.avail || gp_mp3_read(MU.mp3, b, k) != k) { MU.avail = 0; host_trace(P.H, "{\"ev\":\"music_unavailable\",\"why\":\"the HOME Music file could not be decoded\"}"); return 0; }
        MU.pos += k; if (MU.pos >= MU.frames) { MU.pos = 0; MU.loops++; if (gp_mp3_seek(MU.mp3, 0)) MU.avail = 0; mu_trace("music_loop"); }
        mu_level(b, k); return k; }
#endif
    if (!MU.avail || fread(b, 4, k, MU.f) != k) { MU.avail = 0; host_trace(P.H, "{\"ev\":\"music_unavailable\",\"why\":\"the HOME Music file could not be read\"}"); return 0; }
    MU.pos += k; if (MU.pos >= MU.frames) { MU.pos = 0; MU.loops++; fseek(MU.f, MU.off, SEEK_SET); mu_trace("music_loop"); }   /* the whole song played: from its beginning */
    mu_level(b, k); return k; }
#ifdef GP_HOME_MP3
static void mu_seek(void) { if (gp_mp3_seek(MU.mp3, MU.pos)) MU.avail = 0; }   /* the MP3 reader to MU.pos (going on from where it paused) */
#endif
static void mu_take_back(void) { if (MU.threaded) { gp_host_audio_source(P.H, NULL, NULL, 0); MU.threaded = 0; } }
static void mu_tick(void) {
    if (!mu_wanted()) { if (MU.playing) { mu_take_back(); size_t q = host_audio_queued(P.H); host_audio_pause(P.H, 1); MU.pos = (uint32_t)((MU.pos + MU.frames - q % MU.frames) % MU.frames); MU.playing = 0; mu_trace("music_pause"); } return; }   /* silent at once; it goes on from what was heard */
    int cb, ahead; host_home_pace(&cb, &ahead); (void)cb;
    if (!MU.playing) { if (!audio_at(48000)) { if (!MU.noout) { MU.noout = 1; mu_trace("music_no_output"); } return; } MU.noout = 0;
#ifdef GP_HOME_MP3
        if (MU.mp3) mu_seek(); else
#endif
        fseek(MU.f, MU.off + (long)MU.pos * 4, SEEK_SET); host_audio_pause(P.H, 0); MU.playing = 1; mu_trace("music_play");
        if (gp_host_audio_source && !gp_host_audio_source(P.H, mu_fill, NULL, (size_t)ahead)) MU.threaded = 1; }   /* K3D1-F2: the host's thread reads the song from here on */
    if (MU.threaded) { if (!MU.avail) { mu_take_back(); host_audio_pause(P.H, 1); MU.playing = 0; } return; }   /* (a read failure there: silent, as below) */
    for (int guard = 0; guard < 32 && host_audio_queued(P.H) < (size_t)ahead; guard++) {   /* the host's lead: about 130 ms on the PC, 600 ms on the console */
        int16_t b[1024 * 2]; uint32_t k = mu_fill(NULL, b, 1024);
        if (!k) { host_audio_pause(P.H, 1); MU.playing = 0; return; }
        host_audio_push(P.H, b, k); } }

static void open_hset(void) {   /* the HOME's Settings (the computer and the console): how the HOME looks and sounds first, then controllers and games */
    char sub[260], th[200]; m_begin(TT("hset_title"), TT("hset_text"));
    tfill(th, sizeof th, TT("theme_item"), 1, "theme", P.hm ? home_theme_name(P.hm) : "");   /* each with its current value */
    m_add(th, TT("theme_sub"), A_HSET_THEME, P.hm != NULL);
    m_add(MU.on ? TT("music_on") : TT("music_off"), !MU.avail ? TT("music_not_installed") : MU.source == 2 ? TT("music_unreadable") : TT("music_sub"), A_HSET_MUSIC, MU.avail);
    m_add(TX_SETTINGS_PADS, TX_SETTINGS_PADS_SUB, A_HSET_PADS, 1);
    m_add(TT("defaults_item"), TT("defaults_sub"), A_HSET_DEFAULTS, 1);
    if (P.gs_game) snprintf(sub, sizeof sub, "%s", P.gs_game->title); else ccs_l10n_copy(sub, sizeof sub, TT("selected_game_none"));
    m_add(TT("selected_game_item"), sub, A_HSET_GAME, P.gs_game != NULL);
    m_add(P.hm ? TT("back_to_home_menu") : TT("back_to_home"), "", P.hm ? A_HSET_MENU : A_KEEP_BROWSING, 1);   /* its parent: the HOME Menu (START) */
    m_add(leave_label(), P.c.leave_label[0] ? P.c.leave_sub : TX_LEAVE_SET_SUB, A_CLOSE_HOME, 1); m_focus(P.hm ? A_HSET_THEME : A_HSET_PADS);
    if (P.hm) { ccs_l10n_copy(P.m.hint, sizeof P.m.hint, TT("hint_settings")); prompts(P.m.prompt, sizeof P.m.prompt, TT("prompt_select"), TT("prompt_home_menu")); }   /* B and START: the HOME Menu */
    go(ST_HSET); }
static void mu_pref_reload(void) {   /* in front again: the saved choice may have changed meanwhile (the Preview's toggle saves the same file) */
    if (!MU.avail || MU.session) return; int on = MU.on, src = MU.source; mu_pref_load(); if (MU.on == on && MU.source == src) return;
    mu_trace("music_pref_changed"); mu_offer(); if (P.st == ST_HSET) { int fa = P.m.it[P.m.focus].act; open_hset(); m_focus(fa); } }   /* its Settings and the badge show it at once */
static void mu_badge(void) {   /* a click on the HOME's music badge: the HOME toggled it; saved here, as the Settings item saves it */
    if (!P.hm || !MU.avail) return; int sq = home_music_seq(P.hm); if (sq == MU.seq) return; MU.seq = sq; int on = home_music(P.hm, NULL, 0) == 1; if (on == MU.on) return;
    MU.on = on; MU.source = 1; int r = mu_pref_save(); MU.session = r != 0; host_trace(P.H, "{\"ev\":\"home_music\",\"on\":%s,\"saved\":%s,\"via\":\"badge\"}", MU.on ? "true" : "false", r ? "false" : "true");
    if (P.st == ST_HSET) { int fa = P.m.it[P.m.focus].act; open_hset(); m_focus(fa); } }
static void open_gdef(void) {
    char sub[80]; int keep = P.st == ST_GDEF ? P.m.focus : 0;
    m_begin(TT("defaults_title"), TT("defaults_text"));
    static const char *LAB[4] = { "player.gp_session.rapid_p1a", "player.gp_session.rapid_p1b", "player.gp_session.rapid_p2a", "player.gp_session.rapid_p2b" };
    for (int i = 0; i < 4; i++) m_add(ccs_l10n(LAB[i]), onoff(P.gd_draft.rapid[i / 2][i % 2]), A_GSET_FIELD + 3 + i, 1);
    snprintf(sub, sizeof sub, "%s", SPEED_LABEL(P.gd_draft.speed)); m_add(TT("rapid_speed"), sub, A_GSET_FIELD + 7, 1);
    int ch = memcmp(&P.gd_draft, &X.gd_orig, sizeof P.gd_draft) != 0;
    m_add(TT("save_defaults"), TT("save_defaults_sub"), A_GDEF_SAVE, 1);
    m_add(TT("restore_defaults"), TT("restore_defaults_sub"), A_GDEF_BUILTIN, 1);
    m_add(ch ? TT("discard_changes") : TT("back"), ch ? TT("discard_defaults_sub") : TT("nothing_was_changed_sub"), A_GDEF_CANCEL, 1);
    if (keep < P.m.n) P.m.focus = keep; ccs_l10n_copy(P.m.hint, sizeof P.m.hint, ch ? TT("hint_change_discard") : TT("hint_change_back"));
    prompts(P.m.prompt, sizeof P.m.prompt, TT("prompt_select_or_change"), ch ? TT("prompt_discard") : TT("prompt_back"));
    if (P.st != ST_GDEF) go(ST_GDEF); else g_dirty = 1; host_trace(P.H, "{\"ev\":\"gameplay_defaults\"}"); }
static void gdef_field(int f, int dir) {
    if (f >= 3 && f <= 6) P.gd_draft.rapid[(f - 3) / 2][(f - 3) % 2] = !P.gd_draft.rapid[(f - 3) / 2][(f - 3) % 2];
    else if (f == 7) P.gd_draft.speed = (P.gd_draft.speed + (dir < 0 ? 2 : 1)) % 3;
    open_gdef(); }
/* a new HOME package for the same session (the Studio's collection, loadout or HOME settings changed): the game list stays the session's */
static void on_settings(void *ctx); static void on_game_settings(void *ctx, const char *id); static void home_trace(const char *j);
static int on_launch(void *ctx, const char *id, const char *title, char *why, size_t whylen);
static void reload_home(void) { g_back_st = -1;   /* the HOME behind a popup changed */
    XA.reload = 0; if (!P.hm) return; char err[300]; const char *keep = home_focus_id(P.hm); char kid[200]; snprintf(kid, sizeof kid, "%s", keep ? keep : "");
    home *n = home_load3(P.c.pack, P.c.state[0] ? P.c.state : NULL, P.c.design_root[0] ? P.c.design_root : NULL, NULL, home_trace, err, sizeof err);
    if (!n) { char l[400], e2[340]; json_escape(err, e2, sizeof e2); snprintf(l, sizeof l, "reload-failed %s", e2); host_send(P.H, l); return; }
    home_free(P.hm); P.hm = n; home_set_launch(P.hm, on_launch, NULL); home_set_settings(P.hm, on_settings, NULL); home_set_game_settings(P.hm, on_game_settings, NULL); home_set_cover_budget(P.hm, home_covers()); mu_offer();
    for (int i = 0; i < P.c.ng && kid[0]; i++) if (!strcmp(P.c.g[i].id, kid)) { home_select(P.hm, i); break; }
    home_emit_state(P.hm); g_dirty = 1; host_send(P.H, "reloaded"); }
static void on_settings(void *ctx) {   /* the HOME's own Settings: the game highlighted now is the one Selected Game Settings edits */
    (void)ctx; const char *id = P.hm ? home_focus_id(P.hm) : ""; P.gs_game = id && id[0] ? game_by_id(id) : NULL; P.pads_from_settings = 0; open_hset(); }
static void on_game_settings(void *ctx, const char *id) { (void)ctx; gp_game *g = game_by_id(id); if (g) gset_begin(g, GS_FROM_DETAILS); }   /* Game Details > Game Settings */
/* ---------------- game start / stop ---------------- */
/* ---- the synced cartridge save (the session's "cart_sync"; off: nothing here runs). A cartridge save that came from another device and
   was not started from yet is pending: the start choices say so, Start New Game (which continues from it) is highlighted, Load Last Used
   stays offered, and nothing starts by itself. A slot loaded over it would replace it, in the game's memory and then in cart.sav, so a
   load happens only once a copy of it is kept. Its record is cart-sync.json beside cart.sav:
     store    the app's saved-games model keeps the copy and writes the record (pending, the slots saved before it, guard: "full" when
              no copy could be kept); this player reads it once and writes only {"consumed":"start"|"slot"} when the person starts from
              the synced save or loads a slot
     console  this player keeps both: cart.sav as it last wrote or read it (bytes, size, the file's own identity), the bytes it is about
              to write, the slots it knew, the synced save and the copy not kept yet (guard), the copies kept (gp_cart_keep). A cart.sav
              is a synced save only when it carries the sync's mark: Classic Cart Studio's Sync Saves gives the very file it sends, before
              that file takes the name cart.sav, a generation number made from this game and exactly these bytes (cs_mark), which the
              storage keeps with the file. The mark is looked at first: a marked file is a sent save also when its bytes are the ones this
              player wrote or was writing last (the same progress sent again); once the person starts from it or loads a slot over it, the
              player takes the mark off that very file, so reading it again later is an ordinary start (where that fails, it is a sent save
              again: kept safe, never lost). A cart.sav whose generation number cannot be read, on a storage that keeps them, is kept safe
              the same way without being called synced (Start New Game highlighted, the usual words). Any other cart.sav this player did
              not write (one put there by hand, one rewritten where it is, one found in a folder from before this record) is not a synced
              save, also the first one in a new game folder. A synced save's bytes are copied apart at once; while no copy is there, no slot
              is loaded over them and cart.sav is not written over them (what the game saves meanwhile stays in its memory, said with Try
              Again); in the session that began with it, the cartridge memory is copied apart too before a slot replaces it, and in later
              sessions before a slot from before it replaces it (once: the record keeps those slots until one is loaded, the player's own
              cart.sav follows) ---- */
static int cs_slot_of(const char *s) { return s && !strncmp(s, "slot", 4) && s[4] >= '1' && s[4] < '1' + GP_SLOTS && !s[5] ? s[4] - '0' : 0; }   /* "slot1".."slot4"; 0 anything else */
static void cs_store_open(int have) {   /* store: the model's record, read once (none, unreadable or consumed: nothing waits) */
    uint8_t *b; size_t n; if (gp_read_file(CS.path, &b, &n, 65536)) return;
    char err[80]; jval *j = json_parse((const char *)b, n, err, sizeof err); free(b);
    if (have && j && j->t == J_OBJ && !strcmp(js(j, "schema"), "ccs-player-sync/1") && !strcmp(js(j, "mode"), "store") && !json_get(j, "consumed")) {
        const jval *p = json_get(j, "pending"), *bf = json_get(j, "before"); CS.pending = p && p->t == J_BOOL && p->b; CS.full = !strcmp(js(j, "guard"), "full");
        if (CS.pending && bf && bf->t == J_ARR) for (size_t i = 0; i < bf->n; i++) if (bf->items[i]->t == J_STR) CS.before[cs_slot_of(bf->items[i]->s)] = 1; }
    json_free(j); CS.before[0] = 0; }
#ifdef GP_CART_SYNC
static int cs_hex(const char *s, int n) { for (int i = 0; i < n; i++) if (!((s[i] >= '0' && s[i] <= '9') || (s[i] >= 'a' && s[i] <= 'f'))) return 0; return 1; }   /* n lowercase hex digits */
static int cs_sha(const char *s) { return strlen(s) == 64 && cs_hex(s, 64); }
static int cs_kept_name(const char *s) {   /* a name this player gives its copies: cart-kept-<16 hex>.sav, or -2 .. -99 before .sav */
    if (strlen(s) < 30 || strncmp(s, "cart-kept-", 10) || !cs_hex(s + 10, 16)) return 0; const char *t = s + 26;
    if (!strcmp(t, ".sav")) return 1; if (t[0] != '-' || t[1] < '1' || t[1] > '9') return 0;
    int k = t[1] - '0'; t += 2; if (*t >= '0' && *t <= '9') k = k * 10 + (*t++ - '0');
    return k >= 2 && !strcmp(t, ".sav"); }
static void cs_clear(void) { CS.committed = 0; CS.csize = 0; CS.csha[0] = CS.cfile[0] = CS.cing[0] = CS.psha[0] = CS.guard[0] = 0; CS.nknown = CS.nkept = CS.nolder = 0; CS.gens = CS.gunsure = 0; }
/* console: the record, when it is this player's own for this game (1; pb: the synced save's slots from before, as recorded); anything
   else counts as none (0) and is written anew */
static int cs_read(int *pb) {
    cs_clear(); CS.diskn = -1;
    uint8_t *b; size_t n; if (gp_read_file(CS.path, &b, &n, 65536)) return 0;
    if (n <= sizeof CS.disk) { memcpy(CS.disk, b, n); CS.diskn = (int)n; }
    char err[80]; jval *j = json_parse((const char *)b, n, err, sizeof err); free(b);
    int ok = j && j->t == J_OBJ && !strcmp(js(j, "schema"), "ccs-player-sync/1") && !strcmp(js(j, "mode"), "console") && !strcmp(js(j, "game"), P.L.rom_sha); const jval *v;
    if (ok && (v = json_get(j, "committed")) && v->t != J_NULL) { const jval *z = json_get(v, "size"); const char *f = js(v, "file");
        if (v->t == J_OBJ && cs_sha(js(v, "sha256")) && z && z->t == J_NUM && z->num >= 0 && z->num <= (double)(1u << 20) && z->num == (double)(size_t)z->num && strlen(f) < sizeof CS.cfile) {
            CS.committed = 1; CS.csize = (size_t)z->num; snprintf(CS.csha, sizeof CS.csha, "%s", js(v, "sha256")); snprintf(CS.cfile, sizeof CS.cfile, "%s", f); }
        else ok = 0; }
    if (ok && (v = json_get(j, "committing")) && v->t != J_NULL) { if (v->t == J_STR && cs_sha(v->s)) snprintf(CS.cing, sizeof CS.cing, "%s", v->s); else ok = 0; }
    if (ok && (v = json_get(j, "guard")) && v->t != J_NULL) { if (v->t == J_STR && cs_sha(v->s)) snprintf(CS.guard, sizeof CS.guard, "%s", v->s); else ok = 0; }
    if (ok && (v = json_get(j, "pending")) && v->t != J_NULL) { const jval *bf = json_get(v, "before");
        if (v->t == J_OBJ && cs_sha(js(v, "sha256"))) { snprintf(CS.psha, sizeof CS.psha, "%s", js(v, "sha256")); if (bf && bf->t == J_ARR) for (size_t i = 0; i < bf->n; i++) if (bf->items[i]->t == J_STR) pb[cs_slot_of(bf->items[i]->s)] = 1; }
        else ok = 0; }
    if (ok && (v = json_get(j, "slots")) && v->t == J_ARR) for (size_t i = 0; i < v->n && CS.nknown < 8; i++) if (v->items[i]->t == J_STR && strlen(v->items[i]->s) < sizeof CS.known[0]) snprintf(CS.known[CS.nknown++], sizeof CS.known[0], "%s", v->items[i]->s);
    if (ok && (v = json_get(j, "kept")) && v->t == J_ARR) for (size_t i = 0; i < v->n && CS.nkept < CS_KEPT; i++) { const jval *k = v->items[i];
        if (k->t == J_OBJ && cs_kept_name(js(k, "name")) && cs_sha(js(k, "sha256"))) { snprintf(CS.kept[CS.nkept].name, sizeof CS.kept[0].name, "%s", js(k, "name")); snprintf(CS.kept[CS.nkept++].sha, sizeof CS.kept[0].sha, "%s", js(k, "sha256")); } }
    if (ok && (v = json_get(j, "older")) && v->t == J_ARR) for (size_t i = 0; i < v->n && CS.nolder < GP_SLOTS; i++) if (v->items[i]->t == J_STR && strlen(v->items[i]->s) < sizeof CS.older[0]) snprintf(CS.older[CS.nolder++], sizeof CS.older[0], "%s", v->items[i]->s);
    if (ok && (v = json_get(j, "generations")) && v->t == J_BOOL) CS.gens = v->b;
    if (ok && (v = json_get(j, "unsure")) && v->t == J_BOOL) CS.gunsure = v->b && CS.guard[0];
    json_free(j); pb[0] = 0;
    if (!ok) { cs_clear(); memset(pb, 0, (GP_SLOTS + 1) * sizeof *pb); }
    return ok; }
static int cs_text(char *o, size_t on) {   /* console: the record as written (one line; 0 when it does not fit) */
    size_t k = 0; int r; char e[300];
#define CS_PUT(...) do { r = snprintf(o + k, on - k, __VA_ARGS__); if (r < 0 || (size_t)r >= on - k) return 0; k += (size_t)r; } while (0)
    CS_PUT("{\"schema\":\"ccs-player-sync/1\",\"mode\":\"console\",\"game\":\"%s\",\"committed\":", P.L.rom_sha);
    if (CS.committed) { json_escape(CS.cfile, e, sizeof e); CS_PUT("{\"sha256\":\"%s\",\"size\":%zu,\"file\":%s}", CS.csha, CS.csize, e); } else CS_PUT("null");
    if (CS.cing[0]) CS_PUT(",\"committing\":\"%s\"", CS.cing); else CS_PUT(",\"committing\":null");
    CS_PUT(",\"slots\":["); for (int s = 0, f = 0; s < GP_SLOTS; s++) if (CS.cur[s][0]) { json_escape(CS.cur[s], e, sizeof e); CS_PUT("%s%s", f++ ? "," : "", e); }
    CS_PUT("],\"older\":["); for (int i = 0; i < CS.nolder; i++) { json_escape(CS.older[i], e, sizeof e); CS_PUT("%s%s", i ? "," : "", e); }
    CS_PUT("],\"pending\":");
    if (CS.psha[0]) { CS_PUT("{\"sha256\":\"%s\",\"before\":[", CS.psha); for (int s = 1, f = 0; s <= GP_SLOTS; s++) if (CS.before[s]) CS_PUT("%s\"slot%d\"", f++ ? "," : "", s); CS_PUT("]}"); } else CS_PUT("null");
    if (CS.guard[0]) CS_PUT(",\"guard\":\"%s\"%s", CS.guard, CS.gunsure ? ",\"unsure\":true" : ""); else CS_PUT(",\"guard\":null");
    CS_PUT(",\"kept\":["); for (int i = 0; i < CS.nkept; i++) CS_PUT("%s{\"name\":\"%s\",\"sha256\":\"%s\"}", i ? "," : "", CS.kept[i].name, CS.kept[i].sha);
    CS_PUT("],\"generations\":%s}\n", CS.gens ? "true" : "false");
#undef CS_PUT
    return (int)k; }
static int cs_save(const char *at) {   /* console: the record, written when it changed (0: it is as written); a failure is traced and the game goes on */
    char t[sizeof CS.disk]; int n = cs_text(t, sizeof t);
    if (n && n == CS.diskn && !memcmp(t, CS.disk, (size_t)n)) return 0;
    if (!n || gp_write_atomic(CS.path, t, (size_t)n)) { host_trace(P.H, "{\"ev\":\"cart_sync_not_written\",\"at\":\"%s\"}", at); return -1; }
    memcpy(CS.disk, t, (size_t)n); CS.diskn = n; host_trace(P.H, "{\"ev\":\"cart_sync_written\",\"at\":\"%s\"}", at); return 0; }   /* each write traced with where it happened */
/* console: the synced save's protective copy (gp_cart_keep), from the bytes kept in memory; once it is there the guard is gone.
   "made", "reused" or "failed" (then the guard stays and nothing else changes) */
static const char *cs_copy(const char *at) {
    const char *known[CS_KEPT]; int nk = 0; for (int i = 0; i < CS.nkept; i++) if (!strcmp(CS.kept[i].sha, CS.guard)) known[nk++] = CS.kept[i].name;
    char nm[64] = "", why[24] = "bytes"; int r = CS.keep ? gp_cart_keep(&P.L, CS.keep, CS.keepn, CS.guard, known, nk, nm, sizeof nm, why, sizeof why) : -1;
    if (r < 0) { host_trace(P.H, "{\"ev\":\"cart_sync_copy\",\"at\":\"%s\",\"result\":\"failed\",\"why\":\"%s\"}", at, why); return "failed"; }
    host_trace(P.H, "{\"ev\":\"cart_sync_copy\",\"at\":\"%s\",\"result\":\"%s\"}", at, r ? "reused" : "made");
    int i = 0; while (i < CS.nkept && strcmp(CS.kept[i].name, nm)) i++;
    if (i == CS.nkept) { if (CS.nkept == CS_KEPT) { memmove(CS.kept, CS.kept + 1, (CS_KEPT - 1) * sizeof CS.kept[0]); CS.nkept--; i--; } snprintf(CS.kept[i].name, sizeof CS.kept[0].name, "%s", nm); CS.nkept++; }   /* the oldest entry goes (its file stays) */
    snprintf(CS.kept[i].sha, sizeof CS.kept[0].sha, "%s", CS.guard);
    CS.guard[0] = 0; CS.gunsure = 0; free(CS.keep); CS.keep = NULL; CS.keepn = 0; return r ? "reused" : "made"; }
static int cs_known(const char *id) { for (int i = 0; i < CS.nknown; i++) if (!strcmp(CS.known[i], id)) return 1; return 0; }
static int cs_older(int s) {   /* slot s is still one there was when the latest sent save came */
    if (s < 1 || s > GP_SLOTS || !CS.cur[s - 1][0]) return 0; for (int i = 0; i < CS.nolder; i++) if (!strcmp(CS.older[i], CS.cur[s - 1])) return 1; return 0; }
/* the sync's mark for this game's cartridge save of these bytes (d: their SHA-256): the first 32 bits of the SHA-256 of
   "ccs-cart-sync/1\n" KEY "\n" d "\n" (KEY: the game's content SHA-256, its folder's name), never 0. Sync Saves sets it as the generation
   number of the file it sends (the worker's save-write); it names no device, console or time */
static uint32_t cs_mark(const char *d) {
    char t[200], h[65]; int k = snprintf(t, sizeof t, "ccs-cart-sync/1\n%s\n%s\n", P.L.rom_sha, d); gp_sha256((const uint8_t *)t, (size_t)k, h);
    uint32_t m = 0; for (int i = 0; i < 8; i++) m = m << 4 | (uint32_t)(h[i] <= '9' ? h[i] - '0' : h[i] - 'a' + 10);
    return m ? m : 1; }
/* console: at the game's start, after cart.sav was read (have: there was one; s/n its bytes, fid its file's identity, gen its generation
   number, -1 where the storage keeps none, -2 when it could not be read) */
static void cs_console_open(const uint8_t *s, size_t n, int have, const char *fid, long long gen) {
    int pb[GP_SLOTS + 1] = { 0 }; int ok = cs_read(pb), label = 0, marked = 0, fresh = 0, dg = -1; char d[65] = ""; const char *dec;
    CS.unsure = 0; CS.mfile[0] = CS.msha[0] = 0; CS.mark = 0; CS.mlen = 0;
    for (int k = 1; k <= GP_SLOTS; k++) gp_state_ident(&P.L, k, CS.cur[k - 1], sizeof CS.cur[0]);
    if (!CS.gens && (!have || gen < 0) && (dg = gp_dir_generation(P.L.dir)) > 0) CS.gens = 1;   /* the storage keeps generation numbers: the folder's own
                                                                        can be read (also at a start without a cart.sav, so that a later start knows it); dg 0: it keeps none; -1: not known */
    if (!have) dec = "absent";
    else { gp_sha256(s, n, d); marked = gen >= 0 && (uint32_t)gen == cs_mark(d);
        int same = ok && !strcmp(CS.psha, d);                                                         /* the sent save this player knows and was not started from yet */
        int none = gen == -1 && dg == 0;                                                               /* the file and its folder both say the storage keeps no generation numbers
                                                                                                        (where Sync Saves cannot mark a file, and sends none) */
        if (marked) { dec = "synced"; label = 1; fresh = !same; }                                    /* the file Sync Saves sent, with these exact bytes: a new one unless it is the one
                                                                                                        waiting (also with the bytes this player wrote or was writing last: it never marks a file) */
        else if (gen < 0 && !none) { if (same) { dec = "synced"; label = 1; } else dec = "uncertain"; }   /* its generation number not read where the storage keeps
                                                                                                        them (now or at a start before) or where that is not known: perhaps a file Sync Saves sent */
        else if (ok && !strcmp(CS.cing, d)) dec = "own";                                              /* this player's own write, ended before its record was */
        else if (ok && CS.committed && !strcmp(CS.csha, d)) dec = "unchanged";                     /* as this player left it (perhaps a new copy of the same bytes) */
        else if (ok && (!CS.committed || strcmp(CS.cfile, fid))) dec = "replaced";                 /* a whole new file without the sync's mark (put there by hand) */
        else if (ok) dec = "in-place";                                                              /* the same file, rewritten where it is */
        else dec = "baseline"; }                                                                     /* no record of this player: what is there is where it starts */
    if (gen >= 0) CS.gens = 1;
    CS.cing[0] = 0; CS.committed = have; CS.csize = n; snprintf(CS.csha, sizeof CS.csha, "%s", d); snprintf(CS.cfile, sizeof CS.cfile, "%s", have ? fid : "");
    int unc = !strcmp(dec, "uncertain");
    if ((label && fresh) || unc) {   /* a new sent save (or perhaps one): its bytes copied apart; the slots there are now are from before it */
        CS.nolder = 0; for (int k = 1; k <= GP_SLOTS; k++) if (CS.cur[k - 1][0]) snprintf(CS.older[CS.nolder++], sizeof CS.older[0], "%s", CS.cur[k - 1]);
        snprintf(CS.guard, sizeof CS.guard, "%s", d); CS.gunsure = unc;
        if (label) { snprintf(CS.psha, sizeof CS.psha, "%s", d); for (int k = 1; k <= GP_SLOTS; k++) CS.before[k] = CS.cur[k - 1][0] && cs_known(CS.cur[k - 1]); }
        else { CS.psha[0] = 0; CS.unsure = 1; memset(CS.before, 0, sizeof CS.before); } }
    else if (label) {   /* the one waiting, as recorded: its copy, if still to be made, and the slots from before it */
        if (strcmp(CS.guard, d)) { CS.guard[0] = 0; CS.gunsure = 0; }
        for (int k = 1; k <= GP_SLOTS; k++) CS.before[k] = pb[k] && CS.cur[k - 1][0] && cs_known(CS.cur[k - 1]); }   /* still the slot it was */
    else { int ip = !strcmp(dec, "in-place");   /* a synced save or its guard stays only while cart.sav still holds exactly those bytes */
        if (ip || strcmp(CS.psha, d)) CS.psha[0] = 0; if (ip || strcmp(CS.guard, d)) CS.guard[0] = 0; if (!CS.guard[0]) CS.gunsure = 0;
        if (strcmp(dec, "own") && strcmp(dec, "unchanged")) CS.nolder = 0;   /* not this player's own cart.sav (or none): a sent save before it is followed no further */
        for (int k = 1; k <= GP_SLOTS; k++) CS.before[k] = CS.psha[0] && pb[k] && CS.cur[k - 1][0] && cs_known(CS.cur[k - 1]); }   /* still the slot it was */
    if (marked) { snprintf(CS.mfile, sizeof CS.mfile, "%s", fid); snprintf(CS.msha, sizeof CS.msha, "%s", d); CS.mark = (uint32_t)gen; CS.mlen = n; }
    CS.pending = CS.psha[0] != 0; CS.sess = CS.pending || CS.unsure; CS.before[0] = 0; const char *cp = "none";
    if (CS.guard[0]) { if ((CS.keep = malloc(n))) { memcpy(CS.keep, s, n); CS.keepn = n; } cp = cs_copy("open"); }
    cs_save("open");
    host_trace(P.H, "{\"ev\":\"cart_sync\",\"mode\":\"console\",\"decision\":\"%s\",\"marked\":%d,\"copy\":\"%s\",\"pending\":%d,\"guard\":%d,\"before\":[%d,%d,%d,%d],\"unsure\":%d,\"older\":%d}", dec, marked, cp, CS.pending, CS.guard[0] != 0, CS.before[1], CS.before[2], CS.before[3], CS.before[4], CS.unsure, CS.nolder); }
/* console: the mark taken off the sent file the person started from (or loaded a slot over): read again later, it is this player's own
   cart.sav. Not done (traced): it stays a sent save, kept safe again at the next start */
static void cs_unmark(void) {
    char p[1200]; gp_path(p, sizeof p, P.L.dir, "cart.sav"); const char *why = "";
    int r = gp_unmark_file(p, CS.mfile, CS.mlen, CS.msha, CS.mark, &why);
    host_trace(P.H, "{\"ev\":\"cart_sync_unmarked\",\"result\":\"%s\",\"why\":\"%s\"}", r ? "failed" : "done", why);
    CS.mfile[0] = 0; }
#endif
/* the running game's cartridge save was read (have: there was one): its synced-save state, for this game only */
static void cs_begin(const uint8_t *s, size_t n, int have, const char *fid, long long gen) {
    free(CS.keep); CS.keep = NULL; CS.keepn = 0; CS.mode = P.c.cart_sync; CS.pending = CS.full = CS.sess = CS.unsure = 0; CS.mfile[0] = 0; memset(CS.before, 0, sizeof CS.before); gp_path(CS.path, sizeof CS.path, P.L.dir, "cart-sync.json");
    if (CS.mode == CS_STORE) { cs_store_open(have); host_trace(P.H, "{\"ev\":\"cart_sync\",\"mode\":\"store\",\"pending\":%d,\"full\":%d,\"before\":[%d,%d,%d,%d]}", CS.pending, CS.full, CS.before[1], CS.before[2], CS.before[3], CS.before[4]); }
#ifdef GP_CART_SYNC
    else if (CS.mode == CS_CONSOLE) cs_console_open(s, n, have, fid, gen);
#endif
    (void)s; (void)n; (void)fid; (void)gen; }
static int cart_load(uint8_t *s, size_t n, char *fid, size_t fn, long long *gen, char *why, size_t wn) {   /* cart.sav into the game's memory (console: with the file's identity and generation number) */
    *gen = -1;
#ifdef GP_CART_SYNC
    if (P.c.cart_sync == CS_CONSOLE) return gp_sram_load_id(&P.L, s, n, fid, fn, gen, why, wn);
#endif
    (void)fid; (void)fn; return gp_sram_load(&P.L, s, n, why, wn); }
/* cart.sav written (sram_flush). On the console the record first names the bytes about to be written (a write that ends before the record
   does is then still known as this player's own). Other bytes than the synced save's are written over it only once its copy is kept (tried
   again first): while none is, cart.sav keeps the synced bytes and the write counts as failed (the game's memory keeps what it saved, and
   the person is told, with Try Again) */
static int cart_save(const uint8_t *s, size_t n, char *why, size_t wn) {
#ifdef GP_CART_SYNC
    if (CS.mode == CS_CONSOLE) {
        char d[65], fid[48]; gp_sha256(s, n, d);
        if (CS.guard[0] && strcmp(CS.guard, d)) { cs_copy("commit");
            if (CS.guard[0]) { host_trace(P.H, "{\"ev\":\"cart_sync_write_held\"}"); ccs_l10n_copy(why, wn, ccs_l10n("player.gp_save.cart_not_written")); return -1; } }
        snprintf(CS.cing, sizeof CS.cing, "%s", d); cs_save("commit");
        int r = gp_sram_save_id(&P.L, s, n, fid, sizeof fid, why, wn); CS.cing[0] = 0;
        if (!r) { CS.committed = 1; CS.csize = n; snprintf(CS.csha, sizeof CS.csha, "%s", d); snprintf(CS.cfile, sizeof CS.cfile, "%s", fid); CS.mfile[0] = 0; }
        return r; }
#endif
    return gp_sram_save(&P.L, s, n, why, wn); }
/* the person started from the synced save (Start New Game) or loaded a slot over it: from now on it is any cartridge save */
static void cs_consume(const char *how) {
    CS.unsure = 0; if (CS.mode == CS_OFF || !CS.pending) return; CS.pending = 0; memset(CS.before, 0, sizeof CS.before); int un = 0;
    if (CS.mode == CS_STORE) { char b[100]; int k = snprintf(b, sizeof b, "{\"schema\":\"ccs-player-sync/1\",\"mode\":\"store\",\"consumed\":\"%s\"}", how);
        if (gp_write_atomic(CS.path, b, (size_t)k)) host_trace(P.H, "{\"ev\":\"cart_sync_not_written\",\"at\":\"consumed\"}"); }
#ifdef GP_CART_SYNC
    else { CS.psha[0] = 0; un = !cs_save("consumed") && CS.mfile[0]; }   /* the mark comes off only once the record no longer names it waiting */
#endif
    host_trace(P.H, "{\"ev\":\"cart_sync_consumed\",\"how\":\"%s\"}", how);
#ifdef GP_CART_SYNC
    if (un) cs_unmark();
#endif
    (void)un; }
#ifdef GP_CART_SYNC
/* console, a session that began with a synced save: the game's cartridge memory as it is now, kept apart before a slot load replaces it
   (the same bytes kept already are used as they are). 0 kept (or nothing to keep), -1 not kept */
static int cs_keep_memory(void) {
    size_t n; uint8_t *m = emu_sram(&n); if (!m || !n) return 0;
    char d[65]; gp_sha256(m, n, d); const char *known[CS_KEPT]; int nk = 0; for (int i = 0; i < CS.nkept; i++) if (!strcmp(CS.kept[i].sha, d)) known[nk++] = CS.kept[i].name;
    char nm[64] = "", why[24] = "bytes"; int r = gp_cart_keep(&P.L, m, n, d, known, nk, nm, sizeof nm, why, sizeof why);
    if (r < 0) { host_trace(P.H, "{\"ev\":\"cart_sync_copy\",\"at\":\"memory\",\"result\":\"failed\",\"why\":\"%s\"}", why); return -1; }
    host_trace(P.H, "{\"ev\":\"cart_sync_copy\",\"at\":\"memory\",\"result\":\"%s\"}", r ? "reused" : "made");
    int i = 0; while (i < CS.nkept && strcmp(CS.kept[i].name, nm)) i++;
    if (i == CS.nkept) { if (CS.nkept == CS_KEPT) { memmove(CS.kept, CS.kept + 1, (CS_KEPT - 1) * sizeof CS.kept[0]); CS.nkept--; i--; } snprintf(CS.kept[i].name, sizeof CS.kept[0].name, "%s", nm); CS.nkept++; }
    snprintf(CS.kept[i].sha, sizeof CS.kept[0].sha, "%s", d); cs_save("memory"); return 0; }
#endif
/* a load of slot s: 0 it may go ahead; 1 refused, it would replace a synced save of which no copy is kept (console: after one more attempt
   to keep it); 2 refused (console), it would replace the game's cartridge save as it is now, which could not be kept first: a cart.sav
   whose generation number could not be read, or progress since a sent save (in the session that began with it, or a slot from before it) */
static int cs_load_refused(int s) {
    if (CS.mode == CS_STORE) return CS.full;
#ifdef GP_CART_SYNC
    if (CS.mode == CS_CONSOLE && CS.guard[0]) { cs_copy("load"); if (CS.guard[0]) return CS.gunsure ? 2 : 1; }
    if (CS.mode == CS_CONSOLE && (CS.sess || cs_older(s)) && cs_keep_memory()) return 2;
#endif
    (void)s; return 0; }
static void cs_loaded(int s) {   /* slot s was loaded: a synced save waiting is consumed (console: a copy kept just before goes into the record's next write, before
                                    any cart.sav write); one from before the latest sent save (its newer progress kept just before): that save is followed no further
                                    (the record's next write says so; until then a slot from before it is still treated so, which only keeps more) */
#ifdef GP_CART_SYNC
    if (CS.mode == CS_CONSOLE && cs_older(s)) CS.nolder = 0;
#endif
    if (CS.pending) cs_consume("slot");
    CS.unsure = 0; (void)s; }
static void cs_slot_written(int s) {   /* a slot this player just wrote: not from before the sync; the console's record names it as it is now */
    if (CS.mode == CS_OFF || s < 1 || s > GP_SLOTS) return; CS.before[s] = 0;
#ifdef GP_CART_SYNC
    if (CS.mode == CS_CONSOLE) { gp_state_ident(&P.L, s, CS.cur[s - 1], sizeof CS.cur[0]); cs_save("slot"); }
#endif
}
static void cs_aside(void) {   /* the unusable cart.sav was set aside: the console's record follows this game's cartridge save from here (none yet) */
#ifdef GP_CART_SYNC
    size_t n; if (P.c.cart_sync == CS_CONSOLE && emu_sram(&n) && n) cs_begin(NULL, 0, 0, "", -1);
#endif
}
static void cs_end(void) {   /* the running game ends: the console's record as this player leaves it; nothing is kept for the next game */
#ifdef GP_CART_SYNC
    if (CS.mode == CS_CONSOLE) cs_save("close");
#endif
    free(CS.keep); CS.keep = NULL; CS.keepn = 0; CS.mode = CS_OFF; CS.pending = CS.full = CS.sess = CS.unsure = 0; CS.mfile[0] = 0; memset(CS.before, 0, sizeof CS.before); }
/* the cartridge save (cart.sav, the game's own battery save) is written only when that is safe. A file that could not be used is never
   written over: the person plays without it, sets it aside (kept under a new name) to start a new one, or closes the game. A write that
   fails is said: the first failure while playing pauses the game once, and every exit that needs the save written offers Try Again,
   Keep Playing or leaving without it, and is never reported as saved */
/* a host whose saves are stored later (the browser and the apps built on it: gp_io_pending) answers a cartridge save after it was handed
   over. Its refusal is taken here, the next time the save is looked at (every few seconds while playing, at every exit): the save counts as
   not written, the game's memory still holds it, and the person is told with Try Again. Only the stored answer clears it. (The store gives
   its first refusal since the last check; one that came from another file written meanwhile is also taken as this one, and the cartridge
   save is simply written again.) */
static int cart_async_failed(void) {
    if (!P.cart_wpending || gp_io_pending()) return 0;
    P.cart_wpending = 0; char fw[300]; if (!gp_io_failed(fw, sizeof fw)) { P.cart_fail_shown = 0; host_trace(P.H, "{\"ev\":\"cart_saved\",\"stored\":1}"); return 0; }
    P.cart_failed = 1; snprintf(P.cart_fail_why, sizeof P.cart_fail_why, "%s", fw); char e[400]; json_escape(fw, e, sizeof e); host_trace(P.H, "{\"ev\":\"cart_save_failed\",\"stored\":1,\"why\":%s}", e); return 1; }
static int sram_flush(int force) {   /* 0 written or nothing to write; 1 not written over the unusable file; -1 failed (P.cart_fail_why) */
    size_t n; uint8_t *s = emu_sram(&n); if (!s || !n || !P.lib_open) return 0;
    if (cart_async_failed()) return -1;
    uint32_t c = gp_crc32(s, n); (void)force; if (c == P.sram_crc && !P.cart_failed) return 0;   /* the file already holds this (loaded or last written): nothing to write */
    if (P.cart_refused) { if (c != P.sram_crc) { P.sram_crc = c; host_trace(P.H, "{\"ev\":\"cart_kept\",\"bytes\":%zu}", n); } return 1; }
    char why[300]; if (cart_save(s, n, why, sizeof why) == 0) { P.sram_crc = c; P.cart_failed = 0;
        if (gp_io_pending() > 0) { P.cart_wpending = 1; host_trace(P.H, "{\"ev\":\"cart_handed\",\"bytes\":%zu}", n); } else { P.cart_fail_shown = 0; host_trace(P.H, "{\"ev\":\"cart_saved\",\"bytes\":%zu}", n); }
        return 0; }
    P.cart_failed = 1; snprintf(P.cart_fail_why, sizeof P.cart_fail_why, "%s", why); char e[400]; json_escape(why, e, sizeof e); host_trace(P.H, "{\"ev\":\"cart_save_failed\",\"why\":%s}", e); return -1; }
static const char *cart_status(void) { size_t n; uint8_t *s = emu_sram(&n); return !s || !n ? "none" : P.cart_refused ? "kept_unusable_file" : P.cart_failed ? "not_written" : "ok"; }
static void start_choice(void) { open_start(); }   /* every launch asks, saves or not (no remembered choice skips it) */
static void open_cart_refused(void) {
    char t[600]; tjoin(t, sizeof t, P.cart_why, TT("cart_kept_as_is")); host_audio_pause(P.H, 1);
    m_begin(TT("cart_refused_title"), t);
    m_add(TT("cart_play_without"), TT("cart_play_without_sub"), A_CART_PLAY, 1);
    m_add(TT("cart_set_aside"), TT("cart_set_aside_sub"), A_CART_ASIDE, 1);
    m_add(home_mode() ? TT("back_to_home") : TT("close_game"), TT("nothing_changes"), A_CART_CLOSE, 1);
    m_focus(A_CART_PLAY); P.msg_back_st = -1; go(ST_MESSAGE); host_trace(P.H, "{\"ev\":\"cart_refused_shown\"}"); }
static void open_cart_failed(int at_exit, int saved_slot) {
    char t[600], pre[120] = ""; host_audio_pause(P.H, 1); if (saved_slot) tfill(pre, sizeof pre, TT("cart_slot_saved_not_cart"), 1, "slot", dig(saved_slot));
    if (at_exit) { char t2[600]; if (pre[0]) tjoin(t2, sizeof t2, pre, P.cart_fail_why); else snprintf(t2, sizeof t2, "%s", P.cart_fail_why); tjoin(t, sizeof t, t2, TT("cart_before_unchanged")); }
    else tjoin(t, sizeof t, P.cart_fail_why, TT("cart_paused_in_memory"));
    m_begin(TT("cart_failed_title"), t);
    m_add(TT("try_again"), "", at_exit ? A_RETRY : A_CART_RETRY, 1);
    m_add(TT("keep_playing"), "", A_KEEP, 1);
    if (at_exit) m_add(home_mode() ? TT("return_without_it") : TT("exit_without_it"), TT("cart_not_kept_sub"), A_EXIT_ANYWAY, 1);
    m_focus(A_KEEP); P.msg_back_st = -1; go(ST_MESSAGE); host_trace(P.H, "{\"ev\":\"cart_failed_shown\",\"at_exit\":%d}", at_exit); }
static void stop_game(const char *how) {
    if (!P.game_on) return; char t[400]; json_escape(P.cur->id, t, sizeof t); const char *cs = cart_status();
    result_add("%s{\"id\":%s,\"ended\":\"%s\",\"cart\":\"%s\",\"slot\":%d,\"frames\":%llu}", P.rg ? "," : "", t, how, cs, P.saved_slot, (unsigned long long)emu_frames());
    host_trace(P.H, "{\"ev\":\"game_stop\",\"how\":\"%s\",\"cart\":\"%s\",\"frames\":%llu}", how, cs, (unsigned long long)emu_frames());
    cs_end(); emu_unload(); gp_rom_free(&P.rom); gp_lib_close(&P.L); P.lib_open = 0; P.game_on = 0; P.cur = NULL; host_audio_pause(P.H, 1); P.cart_refused = P.cart_failed = P.cart_fail_shown = 0;
    gp_prefs_none(&P.gpref); gp_resolve(&P.gdef, &P.gpref, &P.s, &P.eff); host_set_picture(P.H, P.s.tv_aspect, P.s.integer_scale);
    host_set_title(P.H, home_mode() ? TT("window_title_home") : "Classic Cart Studio"); }
/* back to HOME: its controller state starts clean (nothing it saw before the launch is still "held") and what is held now settles */
static void reload_home(void);
static void leave_game(void) {
    if (XA.studio || XA.quit) { go(ST_QUIT); return; }
    if (home_mode()) { input_focus(&P.hin, 0, home_cb, NULL); input_focus(&P.hin, 1, home_cb, NULL); go(ST_HOME); if (XA.popin) { XA.popin = 0; host_popout(P.H, 0); } if (XA.reload) reload_home(); } else go(ST_QUIT); }
/* the core stopped with an error while playing: nothing more is read from it (its cartridge memory and state may be wrong), the game
   ends, and what was saved before stays as it was */
static void game_failed(void) {
    host_trace(P.H, "{\"ev\":\"game_failed\",\"frames\":%llu}", (unsigned long long)emu_frames());
    int back = home_mode() ? ST_HOME : ST_QUIT; stop_game("failed"); ccs_l10n_copy(P.err, sizeof P.err, TT("game_stopped_text"));
    if (home_mode()) { input_focus(&P.hin, 0, home_cb, NULL); input_focus(&P.hin, 1, home_cb, NULL); }
    show_message(TT("game_stopped_title"), TT("game_stopped_text"), back); }
/* 1: started (START or PLAY); 0: refused (why) */
static int start_game(gp_game *g, char *why, size_t n) {
    memset(P.gsent, 0, sizeof P.gsent);   /* a new game has been given nothing yet */
    if (!g->available) { if (g->why[0]) snprintf(why, n, "%s", g->why); else ccs_l10n_copy(why, n, TXK("game_file_missing")); return 0; }
    if (gp_rom_load(g->rom, g->system, g->header, g->sha, &P.rom, why, n)) return 0;
    if (gp_lib_open(&P.L, P.c.saves, g->sha, g->title, why, n)) { gp_rom_free(&P.rom); return 0; }
    P.L.system = g->system; P.lib_open = 1;   /* its saves name this system's core */
    if (emu_load(&P.rom, g->version[0] ? g->version : g->title, why, n)) { gp_lib_close(&P.L); P.lib_open = 0; gp_rom_free(&P.rom); return 0; }
    P.cur = g; P.game_on = 1; size_t sn; uint8_t *s = emu_sram(&sn); char sw[300]; P.cart_refused = P.cart_failed = P.cart_fail_shown = P.cart_wpending = 0; P.saved_slot = 0; apply_prefs();
    if (s && sn) { char fid[48] = ""; long long gen; int r = cart_load(s, sn, fid, sizeof fid, &gen, sw, sizeof sw);
        if (r < 0) { P.cart_refused = 1; snprintf(P.cart_why, sizeof P.cart_why, "%s", sw); char e[400]; json_escape(sw, e, sizeof e); host_trace(P.H, "{\"ev\":\"cart_refused\",\"why\":%s}", e); }
        else if (P.c.cart_sync != CS_OFF) cs_begin(s, sn, r == 1, fid, gen);   /* a synced cartridge save, before anything runs */
        if (r == 1) emu_reset(); P.sram_crc = gp_crc32(s, sn); }
    P.last_sram = host_now(P.H); char t[260]; tfill(t, sizeof t, TT("window_title_game"), 1, "title", g->title); host_set_title(P.H, t);
    char tid[400]; json_escape(g->id, tid, sizeof tid); host_trace(P.H, "{\"ev\":\"game_start\",\"id\":%s,\"sram\":%zu,\"state_size\":%zu,\"slots\":%d}", tid, sn, emu_state_size(), gp_any_slot(&P.L));
    audio_at((int)emu_rate());   /* the game's rate (HOME Music may have opened the device at 48,000 Hz) */
    if (P.cart_refused) open_cart_refused(); else start_choice();
    return 1; }
static int save_state(const char *name, char *why, size_t n) {
    size_t sz = emu_state_size(); if (!sz) { ccs_l10n_copy(why, n, TT("emu_no_state")); return -1; }
    uint8_t *b = malloc(sz); if (!b) { ccs_l10n_copy(why, n, ccs_l10n("player.native_shared.out_of_memory")); return -1; }
    int r; if (emu_save_state(b, sz)) { ccs_l10n_copy(why, n, TT("emu_cannot_save")); r = -1; } else r = gp_state_write(&P.L, name, b, sz, emu_frames(), why, n);
    host_trace(P.H, "{\"ev\":\"%s\",\"name\":\"%s\",\"bytes\":%zu,\"crc\":\"%08x\",\"frames\":%llu}", r ? "save_failed" : "saved", name, sz, gp_crc32(b, sz), (unsigned long long)emu_frames()); free(b); return r; }
static int load_state(const char *name, char *why, size_t n) {
    uint8_t *b; size_t len; if (gp_state_read(&P.L, name, &b, &len, why, n)) return -1;
    int r = emu_load_state(b, len); uint32_t crc = gp_crc32(b, len); free(b); if (r) ccs_l10n_copy(why, n, TT("emu_cannot_load")); memset(P.rf, 0, sizeof P.rf);
    host_trace(P.H, "{\"ev\":\"%s\",\"name\":\"%s\",\"crc\":\"%08x\"}", r ? "load_failed" : "loaded", name, crc); return r; }

/* HOME mode: A on a game */
/* the HOME's own events (theme, launches, refusals, its state report without the per-tile detail) reach the trace when one is kept */
static int g_layout;   /* a test asked for the layout: its rectangles reach the trace */
static void home_trace(const char *j) {
    if (!g_layout && !strncmp(j, "{\"ev\":\"layout_rect\"", 19)) return;
    if (P.H && host_embedded(P.H) && !strncmp(j, "{\"ev\":\"home\"", 12) && strlen(j) < 3900) { char l[4000]; snprintf(l, sizeof l, "home %s", j); host_send(P.H, l); }   /* theme, highlight, music: the Preview's toolbar follows */
    if (strlen(j) < 1900) { host_trace(P.H, "{\"ev\":\"home_event\",\"e\":%s}", j); return; }
    const char *x = strstr(j, "\"notice\":");
    if (x) { x += 9; x += *x == 't' ? 4 : 5; host_trace(P.H, "{\"ev\":\"home_event\",\"e\":%.*s}}", (int)(x - j), j); } }
/* ---- remote saves (Classic Cart Studio for Windows' own player): before a game starts, the app's page opens its saved games in the
   shared saved-games model (an earlier player's files caught up, the approved question when this version may not be able to use the
   existing progress); the player waits meanwhile (ST_PREP) and starts the game with exactly the files the model presents ---- */
static struct { gp_game *g; uint64_t t0; int asked; } PR;
static void prep_wait(gp_game *g) { char t[300]; if (g->title[0]) tfill(t, sizeof t, TT("prep_text"), 1, "title", g->title); else ccs_l10n_copy(t, sizeof t, TT("prep_text_untitled"));
    m_begin(TT("prep_title"), t); ccs_l10n_copy(P.m.hint, sizeof P.m.hint, TT("one_moment")); PR.t0 = gp_remote_clock(); go(ST_PREP); }
static int launch_game(gp_game *g, char *why, size_t n) {
    if (!P.c.saves_remote) return start_game(g, why, n);
    if (!g->available) { if (g->why[0]) snprintf(why, n, "%s", g->why); else ccs_l10n_copy(why, n, TXK("game_file_missing")); return 0; }
    PR.g = g; PR.asked = 0; gp_remote_prepare(g->id, g->sha, g->title); char t[400]; json_escape(g->id, t, sizeof t);
    host_trace(P.H, "{\"ev\":\"saves_prepare\",\"id\":%s}", t); prep_wait(g); return 1; }
/* the game did not start: said, then back to the HOME (or the session ends: a direct game); the person's own Back says nothing */
static void prep_failed(const char *why) {
    int back = home_mode() ? ST_HOME : ST_QUIT; char e[500]; json_escape(why, e, sizeof e); host_trace(P.H, "{\"ev\":\"saves_refused\",\"why\":%s}", e); PR.g = NULL;
    if (!why[0]) { if (home_mode()) { input_focus(&P.hin, 0, home_cb, NULL); input_focus(&P.hin, 1, home_cb, NULL); } go(back); return; }
    if (!home_mode()) snprintf(P.err, sizeof P.err, "%s", why);
    show_message(TT("cannot_start_title"), why, back); }
/* the approved question: this version of the game may not be able to use the existing progress */
static void prep_ask(void) {
    char t[500]; if (PR.g && PR.g->title[0]) tfill(t, sizeof t, TT("progress_text"), 1, "title", PR.g->title); else ccs_l10n_copy(t, sizeof t, TT("progress_text_untitled"));
    m_begin(TT("progress_title"), t); m_add(TT("progress_use"), "", A_PROG_USE, 1); m_add(TT("progress_fresh"), "", A_PROG_FRESH, 1); m_add(TT("progress_back"), "", A_PROG_BACK, 1);
    m_focus(A_PROG_USE); P.msg_back_st = -1; PR.asked = 1; host_trace(P.H, "{\"ev\":\"saves_ask\"}"); go(ST_MESSAGE); }
static void prep_choice(const char *choice) { host_trace(P.H, "{\"ev\":\"saves_choice\",\"choice\":\"%s\"}", choice); PR.asked = 0;
    if (gp_remote_choice(choice)) { prep_failed(ccs_l10n("player.native_shared.saves_unreachable_start")); return; }
    if (PR.g) prep_wait(PR.g); }
static void prep_step(void) {
    char why[400]; int r = gp_remote_reply(why, sizeof why);
    if (r == 1 && PR.g) { gp_game *g = PR.g; PR.g = NULL; char w2[400]; host_trace(P.H, "{\"ev\":\"saves_ready\"}");
        if (home_mode()) { input_focus(&P.hin, 0, home_cb, NULL); input_focus(&P.hin, 1, home_cb, NULL); }
        if (!start_game(g, w2, sizeof w2)) prep_failed(w2); return; }
    if (r == 2) { prep_ask(); return; }
    if (r == 3) { prep_failed(why); return; }
    if (gp_remote_clock() - PR.t0 > 60000) prep_failed(TT("prep_timeout")); }
static int on_launch(void *ctx, const char *id, const char *title, char *why, size_t whylen) {
    (void)ctx; (void)title; gp_game *g = game_by_id(id); char t[400]; json_escape(id, t, sizeof t);
    if (!g) { ccs_l10n_copy(why, whylen, TT("not_in_home_list")); host_trace(P.H, "{\"ev\":\"launch_refused\",\"id\":%s}", t); return 0; }
    if (!launch_game(g, why, whylen)) { host_trace(P.H, "{\"ev\":\"launch_refused\",\"id\":%s}", t); return 0; }
    return 1; }

/* ---------------- generic controller setup ----------------
   A, B, SELECT, START and the four directions, on one controller; each may be a button, a D-pad (hat) direction or a stick/axis
   direction. An input counts only once it has been released (nothing held carries into the next step), an input is used once,
   nothing is saved before the last step, and only the keyboard's Esc or closing the window cancels: every controller input, B included,
   is something to learn. Xbox-compatible controllers need no setup (XInput). */
/* the setup's steps: the NES controller's eight; a session with an SNES game also asks for X, Y, L and R (after A and B, as on that pad) */
static const int LEARN_NES[GA_NES_COUNT] = { GA_A, GA_B, GA_SELECT, GA_START, GA_UP, GA_DOWN, GA_LEFT, GA_RIGHT };
static const int LEARN_SNES[GA_COUNT] = { GA_A, GA_B, GA_X, GA_Y, GA_L, GA_R, GA_SELECT, GA_START, GA_UP, GA_DOWN, GA_LEFT, GA_RIGHT };
static int learn_steps(void) { return P.c.snes ? GA_COUNT : GA_NES_COUNT; }
#define LEARN_ORDER (P.c.snes ? LEARN_SNES : LEARN_NES)
static const char *ACT_KEY[GA_COUNT] = { "player.gp_session.button_up", "player.gp_session.button_down", "player.gp_session.button_left", "player.gp_session.button_right", NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL };
static const char *act_label(int a) { static const char *PRINTED[GA_COUNT] = { "", "", "", "", "A", "B", "SELECT", "START", "X", "Y", "L", "R" }; return ACT_KEY[a] ? ccs_l10n(ACT_KEY[a]) : PRINTED[a]; }   /* A, B, X, Y, L, R, SELECT and START as printed on the controller */
static void learn_draw(void) {
    char t[600], name[160] = "", done[400] = ""; size_t o = 0;
    if (P.learn_uid >= 0) host_pad_name(P.H, P.learn_uid, name, sizeof name);   /* the controller's own name (a step names it) */
    for (int k = 0; k < P.learn_action && o < sizeof done - 60; k++) { char in[48], one[120]; gp_input_name(P.learn_map[LEARN_ORDER[k]], in, sizeof in); tfill(one, sizeof one, TT("learn_set_one"), 2, "button", act_label(LEARN_ORDER[k]), "input", in);
        if (k) { char prev[400]; snprintf(prev, sizeof prev, "%s", done); tfill(done, sizeof done, TT("learn_set_list"), 2, "list", prev, "next", one); } else snprintf(done, sizeof done, "%s", one); o = strlen(done); }
    if (P.learn_uid < 0) tjoin(t, sizeof t, TT("learn_press_a"), P.learn_hint);
    else { char st[300], t2[600], sf[500] = ""; if (name[0]) tfill(st, sizeof st, TT("learn_step_named"), 4, "step", dig(P.learn_action + 1), "steps", dig(learn_steps()), "controller", name, "button", act_label(LEARN_ORDER[P.learn_action]));
        else tfill(st, sizeof st, TT("learn_step_this"), 3, "step", dig(P.learn_action + 1), "steps", dig(learn_steps()), "button", act_label(LEARN_ORDER[P.learn_action]));
        tjoin(t2, sizeof t2, st, P.learn_hint); if (done[0]) tfill(sf, sizeof sf, TT("learn_set_so_far"), 1, "list", done); tjoin(t, sizeof t, t2, sf); }
    m_begin(TT("learn_title"), t); ccs_l10n_copy(P.m.hint, sizeof P.m.hint, TT("learn_hint")); }
static void learn_cancel(const char *why) { host_trace(P.H, "{\"ev\":\"pad_learn_cancel\",\"step\":%d}", P.learn_action);
    if (P.learn_uid >= 0 && X.ndeclined < 8) X.declined[X.ndeclined++] = P.learn_uid;   /* not offered again by a single press: the 3-second hold still opens it */
    show_message(TT("learn_canceled_title"), why, ST_PADS); }
static void learn_begin(void) {
    P.learn_action = 0; P.learn_uid = -1; P.learn_hint[0] = 0; for (int a = 0; a < GA_COUNT; a++) P.learn_map[a] = -1;
    P.learn_n = host_pad_list(P.H, P.learn_uids, 8);
    for (int i = 0; i < P.learn_n; i++) { gp_raw r; memset(&r, 0, sizeof r); r.pov = -1; host_pad_raw(P.H, P.learn_uids[i], &r); gp_learn_begin(&P.learn[i], &r); }
    if (!P.learn_n) { show_message(TT("no_pad_title"), PADK("no_pad_text"), ST_PADS); return; }
    host_trace(P.H, "{\"ev\":\"pad_learn_begin\",\"controllers\":%d}", P.learn_n); learn_draw(); go(ST_LEARN); }
static void learn_begin_for(int uid) {   /* the setup hold: this controller from the first step; the button still held counts only after release */
    learn_begin(); if (P.st != ST_LEARN) return;
    for (int i = 0; i < P.learn_n; i++) if (P.learn_uids[i] == uid) { P.learn_uid = uid; P.learn[0] = P.learn[i]; host_trace(P.H, "{\"ev\":\"pad_learn_target\",\"id\":%d}", uid); learn_draw(); return; } }
static void setup_watch(uint64_t now) {   /* controllers not set up: the note when one is first seen, and the 3-second hold of a button that does nothing */
    int ids[8], n = host_pad_list(P.H, ids, 8), map[GA_COUNT], seen = 0; gp_map_default(map);
    int watch = (P.st == ST_PLAY || P.st == ST_HOME || P.st == ST_START || P.st == ST_MENU || P.st == ST_HOMEMENU || P.st == ST_PADS) && !P.holding;
    for (int i = 0; i < n; i++) { if (host_pad_configured(P.H, ids[i])) continue;
        int k = 0; while (k < P.n_noted && P.noted[k] != ids[i]) k++;
        if (k == P.n_noted && P.n_noted < 8) { P.noted[P.n_noted++] = ids[i]; P.note_until = now + NOTE_MS; host_trace(P.H, "{\"ev\":\"pad_setup_note\",\"id\":%d}", ids[i]); }
        if (!watch || seen) continue; gp_raw r; memset(&r, 0, sizeof r); r.pov = -1; if (!host_pad_raw(P.H, ids[i], &r)) continue;
        { int dec = 0; for (int d = 0; d < X.ndeclined; d++) dec |= X.declined[d] == ids[i]; int any = -1; for (int b = 0; b < 32 && any < 0; b++) if (r.btn[b]) any = b;
          if (!dec && any >= 0) {   /* F17: one press of any button opens the setup for this controller (it counts only after its release) */
            int from = P.st; P.su_uid = -1; P.note_until = 0; host_trace(P.H, "{\"ev\":\"pad_setup_press\",\"id\":%d,\"code\":%d,\"state\":%d}", ids[i], any, from);
            if (from == ST_PLAY) open_menu(); P.pads_from_settings = 0; P.pads_from_start = from == ST_START; open_pads(); learn_begin_for(ids[i]); return; } }
        int held = -1; for (int b = 0; b < 32 && held < 0; b++) { int used = 0; for (int a = 0; a < GA_COUNT; a++) used |= map[a] == b; if (!used && r.btn[b]) held = b; }
        if (held < 0) { if (P.su_uid == ids[i]) P.su_uid = -1; continue; }
        seen = 1; if (P.su_uid != ids[i] || P.su_code != held) { P.su_uid = ids[i]; P.su_code = held; P.su_t0 = now; continue; }
        if (now - P.su_t0 < SETUP_HOLD_MS) continue;
        int from = P.st; P.su_uid = -1; P.note_until = 0; host_trace(P.H, "{\"ev\":\"pad_setup_hold\",\"id\":%d,\"code\":%d,\"state\":%d}", ids[i], held, from);
        if (from == ST_PLAY) open_menu();   /* the game waits; after the setup, Back returns to the game menu */
        P.pads_from_settings = 0; P.pads_from_start = from == ST_START; open_pads(); learn_begin_for(ids[i]); return; }
    if (!seen) P.su_uid = -1; }
static void learn_step(void) {
    int n = P.learn_uid < 0 ? P.learn_n : 1;
    for (int i = 0; i < n; i++) {
        int uid = P.learn_uid < 0 ? P.learn_uids[i] : P.learn_uid; gp_learn *l = P.learn_uid < 0 ? &P.learn[i] : &P.learn[0];
        gp_raw r; memset(&r, 0, sizeof r); r.pov = -1;
        if (!host_pad_raw(P.H, uid, &r)) { if (P.learn_uid >= 0) { learn_cancel(TT("learn_disconnected")); return; } continue; }
        int code = gp_learn_poll(l, &r); if (code < 0) continue;
        char in[48]; gp_input_name(code, in, sizeof in); int dup = -1;
        if (P.learn_uid >= 0 || uid == P.learn_uid) for (int k = 0; k < P.learn_action; k++) if (P.learn_map[LEARN_ORDER[k]] == code) dup = LEARN_ORDER[k];
        if (dup >= 0) { tfill(P.learn_hint, sizeof P.learn_hint, TT("learn_duplicate"), 2, "input", in, "button", act_label(dup)); host_trace(P.H, "{\"ev\":\"pad_learn_duplicate\",\"code\":%d}", code); learn_draw(); return; }
        if (P.learn_uid < 0) { P.learn_uid = uid; if (i) P.learn[0] = *l; }   /* this controller from now on; what it still holds stays unarmed */
        P.learn_map[LEARN_ORDER[P.learn_action]] = code; host_trace(P.H, "{\"ev\":\"pad_learned\",\"action\":\"%s\",\"code\":%d}", gp_action_name(LEARN_ORDER[P.learn_action]), code);
        P.learn_action++; P.learn_hint[0] = 0;
        if (P.learn_action >= learn_steps()) { int ok = host_pad_set_map(P.H, P.learn_uid, P.learn_map) == 0; host_trace(P.H, "{\"ev\":\"pad_learn_done\",\"saved\":%d}", ok);
            if (ok && io_async()) { wait_begin(W_PAD, 0, TT("saving_pad")); return; }
            show_message(ok ? TT("pad_set_up_title") : TT("pad_not_saved_title"), ok ? TT("pad_saved") : TT("pad_not_saved_computer"), ST_PADS); return; }
        learn_draw(); return; } }

/* ---------------- waiting for storage (the browser build: a write is complete only when the browser confirms it) ---------------- */
static void wait_begin(int kind, int arg, const char *title) {
    X.wait = kind; X.warg = arg; m_begin(title, TT("wait_text"));
    ccs_l10n_copy(P.m.hint, sizeof P.m.hint, TT("one_moment")); go(ST_WAIT); host_trace(P.H, "{\"ev\":\"io_wait\",\"kind\":%d,\"arg\":%d}", kind, arg); }
static int io_async(void) { return gp_io_pending() > 0; }
static void slot_saved(int s);
static void slot_save_failed(int s, const char *why) {
    char ti[64]; tfill(ti, sizeof ti, TT("slot_not_saved_title"), 1, "slot", dig(s)); m_begin(ti, why); m_add(TT("try_again"), "", A_RETRY_SLOT, 1); m_add(TT("choose_another_slot"), "", A_SAVESLOTS, 1);
    m_add(TT("keep_playing"), "", A_KEEP, 1); m_add(home_mode() ? TT("return_home_without_saving") : TT("exit_without_saving"), TT("no_slot_written"), A_EXIT_NOSAVE, 1); m_focus(A_KEEP); P.msg_back_st = -1; go(ST_MESSAGE); }
static void open_name(int s, int ret);
static void wait_done(void) {
    char why[300]; int failed = gp_io_failed(why, sizeof why); int k = X.wait, a = X.warg; X.wait = W_NONE;
    host_trace(P.H, "{\"ev\":\"io_done\",\"kind\":%d,\"failed\":%d}", k, failed);
    if (P.cart_wpending) { P.cart_wpending = 0; if (failed && k != W_CART && k != W_EXIT) P.cart_failed = 1; }   /* a cartridge save handed over meanwhile: a refusal seen here may be its own, so it is written again */
    if (k == W_CART) { if (failed) { P.cart_failed = 1; snprintf(P.cart_fail_why, sizeof P.cart_fail_why, "%s", why); host_trace(P.H, "{\"ev\":\"cart_save_failed\",\"stored\":1}"); open_cart_failed(0, 0); return; }
        P.cart_fail_shown = 0; host_trace(P.H, "{\"ev\":\"cart_saved\",\"stored\":1}"); show_message(TT("cart_written_title"), TT("cart_written"), ST_PLAY); return; }
    if (k == W_SLOT) { if (failed) { char t[400]; tjoin(t, sizeof t, why, TT("slot_previous_unchanged")); P.saved_slot = 0; slot_save_failed(a, t); } else slot_saved(a); return; }
    if (k == W_GSET) { if (failed) { m_begin(TT("gset_not_saved_title"), why); m_add(TT("try_again"), "", A_GSET_SAVE, 1); m_add(TT("back_to_game_settings"), TT("changes_kept_here"), A_GSET_FIELD + 14, 1); m_add(TT("discard_changes"), "", A_GSET_CANCEL, 1); m_focus(A_GSET_FIELD + 14); P.msg_back_st = -1; go(ST_MESSAGE); return; }
        gp_game *g = P.gs_game; host_trace(P.H, "{\"ev\":\"game_settings_saved\"}"); if (g && P.game_on && P.cur && !strcmp(P.cur->sha, g->sha)) apply_prefs(); gs_back_to_caller(); return; }
    if (k == W_GDEF) { if (failed) { show_message(TT("defaults_not_saved_title"), why, ST_HSET); return; } host_trace(P.H, "{\"ev\":\"defaults_saved\"}"); open_hset(); return; }
    if (k == W_NAME) { if (failed) { show_message(TT("name_not_saved_title"), why, -1); return; } if (X.name_ret == 1) slot_saved(a); else open_slots(X.name_ret_mode); return; }
    if (k == W_PAD) { show_message(failed ? TT("pad_not_saved_title") : TT("pad_set_up_title"), failed ? TT("pad_not_saved_browser") : TT("pad_saved"), ST_PADS); return; }
    if (k == W_EXIT) { if (failed) { P.cart_failed = 1; snprintf(P.cart_fail_why, sizeof P.cart_fail_why, "%s", why); open_cart_failed(1, P.saved_slot); return; }
        stop_game(a == A_EXIT_SAVED ? "saved_slot" : "not_saved"); leave_game(); return; } }
static void slot_saved(int s) {   /* F4: the slot, its name and the exact time it now holds */
    gp_state_info i; gp_state_info_read(&P.L, slot_n(s), &i); char t[500], ti[64], nm[120], at[96]; slot_named(s, nm, sizeof nm); saved_at(&i, at, sizeof at);
    tfill(ti, sizeof ti, TT("saved_slot_title"), 1, "slot", dig(s));
    { char t2[500]; tfill(t2, sizeof t2, TT("saved_slot_text"), 2, "slot", nm, "time", at); tjoin(t, sizeof t, t2, P.pending_load == 2 ? TT("saved_not_noted") : ""); }
    m_begin(ti, t); m_add(TT("keep_playing"), "", A_KEEP, 1); m_add(TT("name_this_slot"), TT("name_this_slot_sub"), A_NAME_SAVED, 1);
    m_add(home_mode() ? TT("return_to_home") : TT("exit_game"), TT("slot_saved_sub"), A_EXIT_SAVED, 1); m_focus(A_KEEP); P.msg_back_st = -1; go(ST_MESSAGE); }

/* ---------------- naming a slot (F4): an on-screen keyboard for the controller, the mouse and arrow keys; typing works too ---------------- */
static const char *NAME_ROWS[4] = { "ABCDEFGHIJ", "KLMNOPQRST", "UVWXYZ-'!?", "0123456789" };
#define NK_LETTERS 40
enum { NK_CASE = NK_LETTERS, NK_SPACE, NK_DEL, NK_DONE, NK_CANCEL, NK_COUNT };
static void open_name(int s, int ret) {
    X.name_slot = s; X.name_ret = ret; X.name_caps = 1; X.name_focus = 0; gp_slot_name(&P.L, s, X.name_buf, sizeof X.name_buf); X.name_len = (int)strlen(X.name_buf);
    char ti[64]; tfill(ti, sizeof ti, TT("name_title"), 1, "slot", dig(s)); m_begin(ti, ""); go(ST_NAME); host_text_input(P.H, 1); host_trace(P.H, "{\"ev\":\"name_open\",\"slot\":%d}", s); }
static void name_close(void) { host_text_input(P.H, 0); }
static void name_key(int k) {
    if (k < NK_LETTERS) { if (X.name_len < GP_NAME_MAX) { char c = NAME_ROWS[k / 10][k % 10]; if (!X.name_caps && c >= 'A' && c <= 'Z') c = (char)(c + 32); X.name_buf[X.name_len++] = c; X.name_buf[X.name_len] = 0; } }
    else if (k == NK_CASE) X.name_caps ^= 1;
    else if (k == NK_SPACE) { if (X.name_len < GP_NAME_MAX && X.name_len) { X.name_buf[X.name_len++] = ' '; X.name_buf[X.name_len] = 0; } }
    else if (k == NK_DEL) { if (X.name_len) X.name_buf[--X.name_len] = 0; }
    else if (k == NK_CANCEL) { name_close(); host_trace(P.H, "{\"ev\":\"name_cancel\"}"); if (X.name_ret == 1) slot_saved(X.name_slot); else open_slots(X.name_ret_mode); return; }
    else if (k == NK_DONE) { while (X.name_len && X.name_buf[X.name_len - 1] == ' ') X.name_buf[--X.name_len] = 0; name_close();
        int r = gp_slot_name_set(&P.L, X.name_slot, X.name_buf); char e2[120]; json_escape(X.name_buf, e2, sizeof e2); host_trace(P.H, "{\"ev\":\"slot_named\",\"slot\":%d,\"name\":%s,\"saved\":%d}", X.name_slot, e2, r == 0);
        if (r) { show_message(TT("name_not_saved_title"), TT("name_not_written"), -1); return; }
        if (io_async()) { wait_begin(W_NAME, X.name_slot, TT("saving_name")); return; }
        if (X.name_ret == 1) slot_saved(X.name_slot); else open_slots(X.name_ret_mode); return; }
    g_dirty = 1; }
static void name_text(const char *t) {   /* typed characters (the host's text input): letters, digits, space and - ' ! ? . , & ( ); Backspace and Enter */
    for (; *t; t++) { unsigned char c = (unsigned char)*t;
        if (c == '\b') name_key(NK_DEL); else if (c == '\n') { name_key(NK_DONE); return; }
        else if (c >= 32 && c < 127 && (strchr(" -'!?.,&()", (int)c) || (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) && X.name_len < GP_NAME_MAX && !(c == ' ' && !X.name_len)) { X.name_buf[X.name_len++] = (char)c; X.name_buf[X.name_len] = 0; g_dirty = 1; } } }
static void name_move(int dx, int dy) {   /* the letter grid (rows 0..3) and the action row (row 4: five keys) */
    int k = X.name_focus, r = k < NK_LETTERS ? k / 10 : 4, c = k < NK_LETTERS ? k % 10 : (k - NK_LETTERS) * 2;
    r = (r + dy + 5) % 5; c = (c + dx + 10) % 10; X.name_focus = r < 4 ? r * 10 + c : NK_LETTERS + c / 2; g_dirty = 1; }
static void draw_name(void) {
    draw_back(); rect clip = { 0, 0, CCS_FB_W, CCS_FB_H }; int W = 940, H = 600, x = (CCS_FB_W - W) / 2, y = (CCS_FB_H - H) / 2;
    gfx_shadow(&P.fb, clip, x, y + 8, W, H, 18, RGBA(0x000000, 170)); gfx_rrect(&P.fb, clip, x, y, W, H, 18, RGBA(0x15131F, 246)); gfx_rrect_ring(&P.fb, clip, x, y, W, H, 18, 3, RGBA(0xE4000F, 255));   /* a popup's red border */
    gfx_fill(&P.fb, clip, x + 32, y + 30, 40, 4, RGBA(0xE4000F, 255)); txt(&P.f_lab, x + 32, y + 62, P.m.title, 0xFFFFFF, 255);
    txt_fit(&P.f_sub, x + 36, y + 92, W - 72, TT("name_text"), 0xC9C5D8, 255);
    gfx_rrect(&P.fb, clip, x + 32, y + 110, W - 64, 56, 10, RGBA(0x0B0A12, 255)); gfx_rrect_ring(&P.fb, clip, x + 32, y + 110, W - 64, 56, 10, 2, RGBA(0x4A4560, 255));
    char shown[GP_NAME_MAX + 4]; snprintf(shown, sizeof shown, "%s_", X.name_buf); txt(&P.f_item, x + 52, y + 147, shown, 0xFFFFFF, 255);
    char cnt[24]; snprintf(cnt, sizeof cnt, "%d / %d", X.name_len, GP_NAME_MAX); txt(&P.f_sub, x + W - 120, y + 146, cnt, 0x9A96AC, 255);
    X.nk = 0; int gx = x + 40, gy = y + 186, kw = 80, kh = 56, gap = 6;
    for (int k = 0; k < NK_COUNT; k++) { int kx, ky, w2; char lab[16];
        if (k < NK_LETTERS) { kx = gx + (k % 10) * (kw + gap); ky = gy + (k / 10) * (kh + gap); w2 = kw; char c = NAME_ROWS[k / 10][k % 10]; if (!X.name_caps && c >= 'A' && c <= 'Z') c = (char)(c + 32); snprintf(lab, sizeof lab, "%c", c); }
        else { int j = k - NK_LETTERS; w2 = kw * 2 + gap; kx = gx + j * (w2 + gap); ky = gy + 4 * (kh + gap) + 8; static const char *AL[5] = { NULL, "player.gp_session.key_space", "player.gp_session.key_delete", "player.gp_session.key_done", "player.gp_session.key_cancel" }; snprintf(lab, sizeof lab, "%s", j == 0 ? (X.name_caps ? "abc" : "ABC") : ccs_l10n(AL[j])); }
        int foc = k == X.name_focus; gfx_rrect(&P.fb, clip, kx, ky, w2, kh, 10, RGBA(foc ? 0x2A2340 : 0x221F2E, 255)); if (foc) gfx_rrect_ring(&P.fb, clip, kx, ky, w2, kh, 10, 3, RGBA(0xE4000F, 255));
        char fit[16]; if (P.fonts_ok) text_fit(&P.f_item, lab, w2 - 12, 0, fit, sizeof fit); else snprintf(fit, sizeof fit, "%s", lab);
        int tw = P.fonts_ok ? text_w(&P.f_item, fit, strlen(fit), 0) : 0; txt(&P.f_item, kx + (w2 - tw) / 2, ky + 37, fit, 0xFFFFFF, 255);
        X.kx[k] = kx; X.ky[k] = ky; X.kw[k] = w2; X.kh[k] = kh; X.nk = k + 1; }
    {   /* the controls line: one line when it fits (as always). A language whose line is longer reflows it upward, whole "button: action"
           parts (between the line's "  ·  " separators) per line, up to three lines between the keys (they end at y + 498) and the
           dialog's bottom edge; what three lines cannot hold stays on the third, fitted */
        static const char SEP[] = "  \xc2\xb7  "; const char *h = TXK("name_hint"); int hw = W - 72;
        if (!P.fonts_ok || text_w(&P.f_sub, h, strlen(h), 0) <= hw) txt_fit(&P.f_sub, x + 36, y + H - 26, hw, h, 0x9A96AC, 255);
        else { char ln[3][300] = { "" }; int n = 0; const char *p = h;
            while (*p) { const char *q = strstr(p, SEP); int pl = q ? (int)(q - p) : (int)strlen(p); char c[300];
                snprintf(c, sizeof c, "%s%s%.*s", ln[n], ln[n][0] ? SEP : "", pl, p);
                if (ln[n][0] && text_w(&P.f_sub, c, strlen(c), 0) > hw) {
                    if (n == 2) { snprintf(c, sizeof c, "%s%s%s", ln[n], SEP, p); snprintf(ln[n], sizeof ln[n], "%s", c); break; }   /* the rest, fitted */
                    snprintf(ln[++n], sizeof ln[0], "%.*s", pl, p); }
                else snprintf(ln[n], sizeof ln[n], "%s", c);
                p = q ? q + strlen(SEP) : p + pl; }
            for (int i = 0; i <= n; i++) txt_fit(&P.f_sub, x + 36, y + H - 26 - (n - i) * 26, hw, ln[i], 0x9A96AC, 255); } }
    host_present_canvas(P.H, &P.fb); }

/* ---------------- actions ---------------- */
static void act(int a) {
    char why[400];
    switch (a) {
    case A_LAST: { gp_last lu; gp_last_read(&P.L, &lu); if (lu.st != LU_OK) { show_message(TT("last_used_cannot_load_title"), lu.why[0] ? lu.why : TT("last_used_not_known_text"), ST_START); return; }
        P.pending_slot = lu.slot; P.pending_load = 1; P.slots_from_start = 1; act(A_YES); return; }
    case A_LEGACY: open_slots(2); return;
    case A_TITLE: cs_consume("start"); go(ST_PLAY); host_audio_pause(P.H, 0); return;   /* a synced save waiting: the game starts from it */
    case A_LOADSLOTS: open_slots(0); return;
    case A_SAVESLOTS: open_slots(1); return;
    case A_KEEP: if (XA.popin || XA.quit || XA.studio) { if (XA.studio) host_send(P.H, "exit-canceled"); XA.popin = XA.quit = XA.studio = 0; } go(ST_PLAY); host_audio_pause(P.H, 0); return;   /* a close that asked first was canceled */
    case A_PADS: P.pads_from_settings = 0; P.pads_from_start = 0; open_pads(); return;
    case A_PANEL_INFO: open_panel(GP_PANEL_INFO); return;
    case A_PANEL_PICTURES: open_panel(GP_PANEL_PICTURES); return;
    case A_PANEL_SAVES: open_panel(GP_PANEL_SAVES); return;
    case A_PANEL_LICENSES: open_panel(GP_PANEL_LICENSES); return;
    case A_PANEL_HOST: open_panel(GP_PANEL_HOST); return;
    case A_MORE: open_more(P.st == ST_START ? ST_START : ST_MENU); return;
    case A_MORE_BACK: if (more_from == ST_START && P.game_on) open_start(); else open_menu(); m_focus(A_MORE); return;
    case A_PICK1: open_pick(0); return;
    case A_PICK2: open_pick(1); return;
    case A_PICK_NONE: host_pad_choose(P.H, P.pick_player, GP_PICK_NONE); P.settle_next = 1; open_pads(); return;
    case A_PICK_AUTO: host_pad_choose(P.H, P.pick_player, GP_PICK_AUTO); P.settle_next = 1; open_pads(); return;
    case A_GAME_MENU: open_menu(); return;
    case A_FULLSCREEN: host_toggle_fullscreen(P.H); if (P.game_on) open_menu(); else open_home_menu(); return;
    case A_EXIT_SAVED:   /* leaving after a successful save to a slot: the game's own cartridge save is written as at every exit */
        P.exit_pending = A_EXIT_SAVED; if (sram_flush(1) < 0) { open_cart_failed(1, P.saved_slot); return; } if (io_async()) { wait_begin(W_EXIT, A_EXIT_SAVED, TT("saving_cart")); return; } stop_game("saved_slot"); leave_game(); return;
    case A_RETRY: act(P.exit_pending ? P.exit_pending : A_EXIT_NOSAVE); return;
    case A_RETRY_SLOT: P.pending_load = 0; P.slot_mode = 1; act(A_YES); return;
    case A_EXIT_NOSAVE: P.exit_pending = A_EXIT_NOSAVE; if (sram_flush(1) < 0) { open_cart_failed(1, 0); return; } if (io_async()) { wait_begin(W_EXIT, A_EXIT_NOSAVE, TT("saving_cart")); return; } stop_game("not_saved"); leave_game(); return;
    case A_EXIT_ANYWAY: stop_game(P.exit_pending == A_EXIT_SAVED ? "saved_slot_without_cartridge_save" : "not_saved_without_cartridge_save"); leave_game(); return;
    case A_CART_RETRY: if (sram_flush(1) < 0) { open_cart_failed(0, 0); return; }
        if (io_async()) { wait_begin(W_CART, 0, TT("saving_cart")); return; }   /* said written only once the store answered */
        show_message(TT("cart_written_title"), TT("cart_written"), ST_PLAY); return;
    case A_CART_PLAY: host_trace(P.H, "{\"ev\":\"cart_play_without\"}"); start_choice(); return;
    case A_CART_PROMPT: open_cart_refused(); return;
    case A_START_CHOICE: start_choice(); return;
    case A_CART_CLOSE: stop_game("closed_unusable_cartridge_save"); leave_game(); return;
    case A_CART_ASIDE: { char nm[160];
        if (gp_sram_set_aside(&P.L, nm, sizeof nm, why, sizeof why)) { m_begin(TT("cart_not_set_aside_title"), why); m_add(TT("ok"), "", A_CART_PROMPT, 1); P.msg_back_st = -1; go(ST_MESSAGE); return; }
        P.cart_refused = 0; char e[200]; json_escape(nm, e, sizeof e); host_trace(P.H, "{\"ev\":\"cart_set_aside\",\"name\":%s}", e); cs_aside();
        char t[400]; tfill(t, sizeof t, TT("cart_set_aside_text"), 1, "file", nm);
        m_begin(TT("cart_set_aside_title"), t); m_add(TT("ok"), "", A_START_CHOICE, 1); P.msg_back_st = -1; go(ST_MESSAGE); return; }
    case A_BACK:
        if (P.st == ST_PICK) { open_pads(); return; }
        if (P.st == ST_PADS && P.pads_from_settings && !P.game_on) { P.pads_from_settings = 0; open_hset(); return; }   /* opened from HOME Settings */
        if (P.st == ST_GSET) { if (P.gs_page != GP_TOP) gset_field(15, 1); else act(A_GSET_CANCEL); return; }
        if (P.st == ST_HSET) { act(P.hm ? A_HSET_MENU : A_KEEP_BROWSING); return; }   /* to its parent, the HOME Menu */
        if (P.st == ST_GDEF) { act(A_GDEF_CANCEL); return; }
        if (P.st == ST_START) { stop_game("closed_at_start"); leave_game(); return; }
        if (P.st == ST_SLOTS && P.slot_mode == 3) { open_slots(X.name_ret_mode); return; }   /* Name a Slot: back to the list it came from */
        if (P.st == ST_SLOTS && P.game_on && (P.slots_from_start || P.slot_mode == 2)) { open_start(); return; }
        if (P.st == ST_PADS && P.pads_from_start) { P.pads_from_start = 0; open_start(); return; }   /* the setup hold at the start choices */
        if (P.st == ST_PADS && !P.game_on && home_mode()) { open_home_menu(); return; }   /* Controllers… opened from the HOME menu */
        if (P.st == ST_SLOTS || P.st == ST_PADS) { open_menu(); return; }
        return;
    case A_SWAP: host_swap_pads(P.H); P.settle_next = 1; open_pads(); return;
    case A_LEARN: learn_begin(); return;
    case A_CLOSE_HOME:
#if defined(CCS_CONSOLE)
        {   /* the console: leaving its HOME ends the session there (the RAM test restarts the console): asked first */
            m_begin(P.c.leave_title[0] ? P.c.leave_title : TT("leave_title_console"), P.c.leave_text); m_add(leave_label(), "", A_LEAVE_YES, 1); m_add(TT("keep_browsing"), "", A_KEEP_BROWSING, 1); m_focus(A_KEEP_BROWSING); go(ST_HOMEMENU); return; }
    case A_LEAVE_YES: host_trace(P.H, "{\"ev\":\"leave_home\"}"); go(ST_QUIT); return;
#endif
        if (host_embedded(P.H)) host_send(P.H, "close-preview"); go(ST_QUIT); return;   /* embedded: the Preview closes with it */
    case A_PROG_USE: prep_choice("use"); return;
    case A_PROG_FRESH: prep_choice("fresh"); return;
    case A_PROG_BACK: prep_choice("back"); return;
    case A_KEEP_BROWSING: go(ST_HOME); return;
    case A_OK: if (P.msg_back_st == ST_START) open_start(); else if (P.msg_back_st == ST_MENU) open_menu(); else if (P.msg_back_st == ST_HOME) go(ST_HOME); else if (P.msg_back_st == ST_QUIT) go(ST_QUIT); else if (P.msg_back_st == ST_HSET) open_hset();
        else if (P.msg_back_st == ST_PLAY) { go(ST_PLAY); host_audio_pause(P.H, 0); } else if (P.msg_back_st == ST_PADS) open_pads(); else open_menu(); return;
    case A_YES: {
        int s = P.pending_slot; const char *n = slot_n(s); char t[400], ti[64], w[48];
        if (P.pending_load) {   /* an explicit load: only the running game's moment changes; no file is written but the last-used note */
            int rf = cs_load_refused(s);
            if (rf) {   /* it would replace a synced save, or the game's cartridge save as it is now, of which no copy is kept: nothing is loaded or written */
                host_trace(P.H, "{\"ev\":\"slot_load_refused\",\"slot\":%d,\"from_start\":%d,\"kept\":%d}", s, P.slots_from_start, rf == 2);
                show_message(TT("slot_not_loaded_title"), rf == 2 ? (P.slots_from_start ? TT("slot_not_loaded_kept") : TT("slot_not_loaded_kept_playing"))
                             : P.slots_from_start ? TT("slot_not_loaded_synced") : TT("slot_not_loaded_synced_playing"), P.slots_from_start ? ST_START : ST_MENU); return; }
            if (load_state(n, why, sizeof why)) { char w2[400]; tjoin(w2, sizeof w2, why, TT("nothing_was_changed")); show_message(TT("slot_not_loaded_title"), w2, P.slots_from_start ? ST_START : ST_MENU); return; }
            if (gp_last_write(&P.L, s, "load")) host_trace(P.H, "{\"ev\":\"last_used_not_noted\",\"slot\":%d}", s);
            cs_loaded(s); go(ST_PLAY); host_audio_pause(P.H, 0); return; }
        if (P.slot_mode == 2) {   /* the earlier automatic save, copied into the chosen slot; the earlier file stays */
            if (gp_legacy_copy(&P.L, s, why, sizeof why)) { host_trace(P.H, "{\"ev\":\"legacy_copy_failed\",\"slot\":%d}", s); show_message(TT("legacy_not_copied_title"), why, ST_START); return; }
            cs_slot_written(s); host_trace(P.H, "{\"ev\":\"legacy_copied\",\"slot\":%d}", s); tfill(ti, sizeof ti, TT("legacy_copied_title"), 1, "slot", dig(s));
            tfill(t, sizeof t, TT("legacy_copied_text"), 1, "slot", dig(s)); show_message(ti, t, ST_START); return; }
        if (save_state(n, why, sizeof why)) { slot_save_failed(s, why); return; }   /* failed: the slot is as it was; nothing leaves */
        P.saved_slot = s; cs_slot_written(s); int noted = gp_last_write(&P.L, s, "save") == 0; (void)t; (void)w;
        if (!noted) host_trace(P.H, "{\"ev\":\"last_used_not_noted\",\"slot\":%d}", s);
        P.pending_load = noted ? 0 : 2;   /* slot_saved says when the last-used note could not be written */
        if (io_async()) { tfill(ti, sizeof ti, TT("saving_slot"), 1, "slot", dig(s)); wait_begin(W_SLOT, s, ti); return; }
        slot_saved(s); return; }
    case A_NO: if (P.st == ST_CONFIRM && P.confirm_act == A_GSET_RESET_YES) { P.confirm_act = 0; P.st = ST_MENU; open_gset(); return; } open_slots(P.slot_mode); return;
    case A_GSET: if (P.cur) gset_begin(P.cur, P.st == ST_START ? GS_FROM_START : GS_FROM_GAME); return;
    case A_NAMESLOTS: X.name_ret_mode = P.slot_mode; open_slots(3); return;
    case A_NAME_SAVED: open_name(P.pending_slot, 1); return;
    case A_HSET: open_hset(); return;
    case A_HSET_THEME: if (!P.hm) return; go(ST_HOME); home_open_theme(P.hm, 1); return;   /* the HOME's theme picker; choosing a theme or B comes back here (on_settings) */
    case A_HSET_MENU: go(ST_HOME); if (P.hm) home_open_menu_settings(P.hm); return;   /* Back to HOME Menu: the HOME's START menu at its Settings row, over the place the person was */
    case A_HSET_PADS: P.pads_from_settings = 1; open_pads(); return;
    case A_HSET_DEFAULTS: if (gp_defaults_load(P.c.gset, &P.gd_draft)) gp_defaults_builtin(&P.gd_draft); X.gd_orig = P.gd_draft; open_gdef(); return;
    case A_HSET_GAME: if (P.gs_game) gset_begin(P.gs_game, GS_FROM_HSET); return;
    case A_GSET_CANCEL: host_trace(P.H, "{\"ev\":\"game_settings_canceled\"}"); gs_back_to_caller(); return;
    case A_GSET_SAVE: {
        gp_game *g = P.gs_game; if (!g) { gs_back_to_caller(); return; }
        if (gp_prefs_save(P.c.gset, g->sha, g->title, g->version, &P.gs_draft)) {
            host_trace(P.H, "{\"ev\":\"game_settings_save_failed\"}"); m_begin(TT("gset_not_saved_title"), TXK("gset_not_written"));
            m_add(TT("try_again"), "", A_GSET_SAVE, 1); m_add(TT("back_to_game_settings"), TT("changes_kept_here"), A_GSET_FIELD + 14, 1); m_add(TT("discard_changes"), "", A_GSET_CANCEL, 1); m_focus(A_GSET_FIELD + 14); P.msg_back_st = -1; go(ST_MESSAGE); return; }
        if (io_async()) { wait_begin(W_GSET, 0, TT("saving_gset")); return; }
        host_trace(P.H, "{\"ev\":\"game_settings_saved\"}"); if (P.game_on && P.cur && !strcmp(P.cur->sha, g->sha)) apply_prefs(); gs_back_to_caller(); return; }
    case A_GSET_RESET: { char t[400]; if (P.gs_game) tfill(t, sizeof t, TT("reset_text"), 1, "title", P.gs_game->title); else ccs_l10n_copy(t, sizeof t, TT("reset_text_untitled"));
        m_begin(TT("reset_title"), t); m_add(TT("reset_settings"), "", A_GSET_RESET_YES, 1); m_add(TT("cancel"), "", A_NO, 1); m_focus(A_NO); P.confirm_act = A_GSET_RESET_YES; go(ST_CONFIRM); return; }
    case A_GSET_RESET_YES: { P.confirm_act = 0; gp_prefs_none(&P.gs_draft); act(A_GSET_SAVE); return; }
    case A_GDEF_SAVE:
        if (gp_defaults_save(P.c.gset, &P.gd_draft)) { host_trace(P.H, "{\"ev\":\"defaults_save_failed\"}"); show_message(TT("defaults_not_saved_title"), TXK("defaults_not_written"), ST_HSET); return; }
        if (io_async()) { wait_begin(W_GDEF, 0, TT("saving_defaults")); return; }
        host_trace(P.H, "{\"ev\":\"defaults_saved\"}"); open_hset(); return;
    case A_GDEF_BUILTIN: gp_defaults_builtin(&P.gd_draft); open_gdef(); return;
    case A_GDEF_CANCEL: open_hset(); return;
    case A_HSET_MUSIC: { MU.on = !MU.on; MU.source = 1; int r = mu_pref_save(); MU.session = r != 0; mu_offer(); host_trace(P.H, "{\"ev\":\"home_music\",\"on\":%s,\"saved\":%s}", MU.on ? "true" : "false", r ? "false" : "true");
        mu_trace("music_choice"); mu_tick();   /* the Studio's Preview shows the choice made here (its music button and note) */
        if (r) { m_begin(TT("music_not_saved_title"), TXK("music_not_saved")); m_add(TT("ok"), "", A_HSET, 1); go(ST_MESSAGE); return; }
        open_hset(); m_focus(A_HSET_MUSIC); return; }
    default:
        if (a >= A_PICK_DEV && a < A_PICK_DEV + PICK_MAX) { host_pad_choose(P.H, P.pick_player, a - A_PICK_DEV); P.settle_next = 1; open_pads(); return; }
        if (a >= A_GSET_FIELD && a < A_GSET_FIELD_END) { int f = a - A_GSET_FIELD; if (f == 14) { P.st = ST_MENU; open_gset(); return; } if (P.st == ST_GDEF) gdef_field(f, 1); else gset_field(f, 1); return; }
        if (a >= A_SLOT1 && a <= A_SLOT4) {
            int s = a - A_SLOT1 + 1; gp_state_info i; gp_state_info_read(&P.L, slot_n(s), &i); P.pending_slot = s; char t[500], ti[64], yes[48], w[96], nm[120]; saved_at(&i, w, sizeof w); slot_named(s, nm, sizeof nm);
            if (P.slot_mode == 3) { open_name(s, 0); return; }   /* Name a Slot */
            if (P.slot_mode) { P.pending_load = 0; if (i.st == GS_EMPTY) { act(A_YES); return; }   /* saving over (or copying over) a slot asks first */
                if (P.slot_mode == 2) { tfill(ti, sizeof ti, TT("copy_over_title"), 1, "slot", dig(s)); tfill(t, sizeof t, TT("copy_over_text"), 2, "slot", nm, "time", w); tfill(yes, sizeof yes, TT("copy_over_yes"), 1, "slot", dig(s)); }
                else { tfill(ti, sizeof ti, TT("save_over_title"), 1, "slot", dig(s)); tfill(t, sizeof t, TT("save_over_text"), 2, "slot", nm, "time", w); tfill(yes, sizeof yes, TT("save_over_yes"), 1, "slot", dig(s)); }
                m_begin(ti, t); m_add(yes, "", A_YES, 1); m_add(TT("cancel"), TT("slot_unchanged"), A_NO, 1); m_focus(A_NO); go(ST_CONFIRM); return; }
            P.pending_load = 1;
            if (P.slots_from_start || !P.game_on) { act(A_YES); return; }   /* chosen from the start choices: nothing has been played yet */
            tfill(ti, sizeof ti, TT("load_slot_title"), 1, "slot", dig(s)); tfill(t, sizeof t, TT("load_slot_text"), 2, "slot", nm, "time", w); tfill(yes, sizeof yes, TT("load_slot_yes"), 1, "slot", dig(s));
            m_begin(ti, t); m_add(yes, "", A_YES, 1); m_add(TT("cancel"), "", A_NO, 1); m_focus(A_NO); go(ST_CONFIRM); return; }
    } }

/* ---------------- input ---------------- */
static int pressed(int p, int a) { return P.pad.down[p][a] && !P.prevpad.down[p][a] && !P.mask[p][a]; }
static int any_pressed(int a) { for (int p = 0; p < GP_PLAYERS; p++) if (pressed(p, a)) return 1; return 0; }
static void unmask(void) { for (int p = 0; p < GP_PLAYERS; p++) for (int a = 0; a < GA_COUNT; a++) if (!P.pad.down[p][a]) P.mask[p][a] = P.gmask[p][a] = 0; }
/* P.ggame: what a GAME gets. Every button as it is held now, at this step (the next time the game reads its controllers), SELECT and START
   too and also both together: no delay, no shortest press, nothing held back while SELECT + START is held for the menu. The one exception
   is a button that was already held when the screen changed (settle): it counts after its release, so the A that chose Start New Game
   never reaches the game.
   P.gin: what the HOME (not a game) and the menus get. SELECT + START is the menu combination there, so it never reaches the HOME: once one
   player holds both, neither counts there until each is released (the mask). To tell the combination from a single press in the HOME,
   SELECT or START alone arrives COMBO_GRACE_MS late and is released as late; a tap shorter than the grace still arrives, for its own
   length (at least 50 ms). When the other joins, the first one ends at once and neither counts. */
static void gate_input(uint64_t now) {
    for (int p = 0; p < GP_PLAYERS; p++) for (int a = 0; a < GA_COUNT; a++) P.ggame[p][a] = P.pad.down[p][a] && !P.gmask[p][a];
    static const int SS[2] = { GA_SELECT, GA_START }; memcpy(P.gprev, P.gin, sizeof P.gin);
    for (int p = 0; p < GP_PLAYERS; p++) {
        if (P.pad.down[p][GA_SELECT] && P.pad.down[p][GA_START]) {
            if (!P.mask[p][GA_SELECT] || !P.mask[p][GA_START]) host_trace(P.H, "{\"ev\":\"combo\",\"player\":%d}", p + 1);
            P.mask[p][GA_SELECT] = P.mask[p][GA_START] = 1; memset(P.ssg[p], 0, sizeof P.ssg[p]); }
        for (int a = 0; a < GA_COUNT; a++) P.gin[p][a] = P.pad.down[p][a] && !P.mask[p][a];
        for (int k = 0; k < 2; k++) { int a = SS[k]; ss_gate *g = &P.ssg[p][k];
            if (P.gin[p][a]) { if (!g->down) { g->down = 1; g->sent = 0; g->at = now; } if (now - g->at >= COMBO_GRACE_MS) g->sent = 1; P.gin[p][a] = g->sent; }
            else { if (g->down) { uint64_t len = now - g->at; g->until = now + (g->sent ? COMBO_GRACE_MS : len < 50 ? 50 : len); } g->down = 0; P.gin[p][a] = now < g->until; }
            if (P.gin[p][a] != P.gprev[p][a] && P.st == ST_HOME) host_trace(P.H, "{\"ev\":\"home_input\",\"player\":%d,\"button\":\"%s\",\"down\":%d}", p + 1, k ? "start" : "select", P.gin[p][a]); } } }
static void menu_step(int dir) { menu *m = &P.m; g_dirty = 1; for (int k = 0; k < m->n; k++) { m->focus = (m->focus + m->n + dir) % m->n; if (m->it[m->focus].enabled) break; } }
static void menu_choose(int i) { item *it = &P.m.it[i]; if (it->enabled) { host_trace(P.H, "{\"ev\":\"choose\",\"act\":%d}", it->act); act(it->act); } }
static void menu_back(void) { int st = P.st; host_trace(P.H, "{\"ev\":\"back\",\"state\":%d}", st);
    if (st == ST_MESSAGE && PR.asked) { act(A_PROG_BACK); return; }   /* the progress question: B is its BACK */
    if (st == ST_MORE) { act(A_MORE_BACK); return; }                  /* More: back to the menu it was opened from */
    if (st == ST_MENU) act(A_KEEP); else if (st == ST_START) act(A_BACK); else if (st == ST_SLOTS || st == ST_PADS || st == ST_PICK || st == ST_GSET || st == ST_HSET || st == ST_GDEF) act(A_BACK); else if (st == ST_CONFIRM) act(A_NO); else if (st == ST_MESSAGE && P.m.n == 1) act(P.m.it[0].act); else if (st == ST_HOMEMENU) act(A_KEEP_BROWSING); }
static void menu_input(void) {
    menu *m = &P.m; if (!m->n) return;
    for (int a = 0; a < GA_COUNT; a++) if (any_pressed(a)) { kb_take(); break; }   /* F3: the controller or keyboard chose: the parked mouse does not take it back */
    if (any_pressed(GA_UP)) menu_step(-1);
    if (any_pressed(GA_DOWN)) menu_step(1);
    if ((P.st == ST_GSET || P.st == ST_GDEF) && (any_pressed(GA_LEFT) || any_pressed(GA_RIGHT))) {   /* a choice changes in place */
        int a = m->it[m->focus].act, f = a - A_GSET_FIELD, dir = any_pressed(GA_LEFT) ? -1 : 1;
        if (a >= A_GSET_FIELD && a < A_GSET_FIELD_END && f >= 3 && f <= 10) { if (P.st == ST_GDEF) gdef_field(f, dir); else gset_field(f, dir); } return; }
    if (P.st == ST_HSET && P.hm && any_pressed(GA_START) && !any_pressed(GA_A)) { host_trace(P.H, "{\"ev\":\"back\",\"state\":%d,\"via\":\"start\"}", P.st); act(A_HSET_MENU); }   /* HOME Settings: START goes to the HOME Menu, as B does */
    else if (any_pressed(GA_A) || any_pressed(GA_START)) menu_choose(m->focus);
    else if (any_pressed(GA_B)) menu_back(); }
/* the mouse in the player's menus (the computer): an item highlights under the pointer and a click chooses it; a click outside the menu
   and the back button do what B does there; the wheel moves; a double-click is ignored (its first click already chose) */
static void menu_pointer(const host_pointer *e) {
    menu *m = &P.m; if (!m->n) return; int hit = -1;
    for (int i = 0; i < m->n; i++) if (e->x >= P.mrx && e->x < P.mrx + P.mrw && e->y >= P.mry[i] && e->y < P.mry[i] + P.mrh) hit = i;
    int inside = e->x >= P.mpx && e->x < P.mpx + P.mpw && e->y >= P.mpy && e->y < P.mpy + P.mph;
    if (e->kind == PT_MOVE) {
        if (X.kb_owner) { if (!X.pt_seen) { X.ref_x = e->x; X.ref_y = e->y; }
            int dx = e->x - X.ref_x, dy = e->y - X.ref_y; if (!X.pt_seen || dx * dx + dy * dy < 12 * 12) { X.pt_seen = 1; X.pt_x = e->x; X.pt_y = e->y; return; }   /* not yet a deliberate move */
            X.kb_owner = 0; host_trace(P.H, "{\"ev\":\"mouse_takes_highlight\",\"at\":[%d,%d]}", e->x, e->y); }
        X.pt_seen = 1; X.pt_x = e->x; X.pt_y = e->y;
        if (hit >= 0 && hit != m->focus && m->it[hit].enabled) { m->focus = hit; g_dirty = 1; } return; }
    X.pt_seen = 1; X.pt_x = e->x; X.pt_y = e->y; X.kb_owner = 0;
    host_trace(P.H, "{\"ev\":\"menu_mouse\",\"kind\":%d,\"at\":[%d,%d],\"item\":%d,\"inside\":%d,\"state\":%d}", e->kind, e->x, e->y, hit, inside, P.st);
    if (e->kind == PT_CLICK) { if (hit >= 0) { if (m->it[hit].enabled) { m->focus = hit; g_dirty = 1; menu_choose(hit); } } else if (!inside && b_acts()) menu_back(); }
    else if (e->kind == PT_BACK) { if (b_acts()) menu_back(); }
    else if (e->kind == PT_WHEEL) menu_step(e->delta > 0 ? -1 : 1); }
static const button HB[GA_NES_COUNT] = { B_UP, B_DOWN, B_LEFT, B_RIGHT, B_A, B_B, B_SELECT, B_START };   /* X, Y, L and R: a game's only (the HOME has the NES controller's buttons) */
static void home_cb(void *ctx, button b, in_kind k, uint64_t clock) { (void)ctx; if (P.hm && (k == IN_PRESS || k == IN_REPEAT || k == IN_RELEASE || k == IN_FORCED_RELEASE)) home_input(P.hm, b, k, clock); }
#define HOME_OPEN() (P.st == ST_HOME && !P.game_on)   /* the HOME still has the controllers (a press can open another screen or a game) */
static void home_feed(void) {   /* both players drive HOME (the console's two controllers do) */
    uint64_t now = host_now(P.H);
    if (now < P.hin.clock_ms || now - P.hin.clock_ms > 250) P.hin.clock_ms = now;   /* the HOME was not running: no repeats for that time */
    else input_tick(&P.hin, now - P.hin.clock_ms, home_cb, NULL);                 /* held directions repeat at 400 / 110 / 55 ms */
    /* K2 v3: the presses since the last pass, in the order they came (a host that keeps them: the console's). Read as states alone, two
       taps within one pass counted once and a tap right after one the HOME still held was lost. A press ends the one before it of the same
       button; every press but the last of its button ends at once. SELECT and START keep their own gate (gate_input) */
    int nq[GA_COUNT] = { 0 }, last[GA_COUNT], left = 0;
    for (int k = 0; k < P.pad.nq && k < GP_PADQ; k++) { int p = P.pad.q[k] >> 4, a = P.pad.q[k] & 15; if (p < GP_PLAYERS && a < GA_NES_COUNT && a != GA_SELECT && a != GA_START && P.gin[p][a]) { nq[a]++; last[a] = k; } }
    for (int k = 0; k < P.pad.nq && k < GP_PADQ; k++) { int p = P.pad.q[k] >> 4, a = P.pad.q[k] & 15; if (p >= GP_PLAYERS || a >= GA_NES_COUNT || a == GA_SELECT || a == GA_START || !P.gin[p][a]) continue;
        if (!HOME_OPEN()) { left++; continue; }   /* K3D1-F1: an earlier press of this pass left the HOME */
        if (P.hin.down[HB[a]]) input_release(&P.hin, HB[a], home_cb, NULL);
        input_press(&P.hin, HB[a], home_cb, NULL); if (k != last[a]) input_release(&P.hin, HB[a], home_cb, NULL); }
    if (left) { gp_hs.left_at_transition += (uint64_t)left; host_trace(P.H, "{\"ev\":\"presses_after_leaving_home\",\"count\":%d,\"state\":%d}", left, P.st); }
    for (int a = 0; a < GA_NES_COUNT && HOME_OPEN(); a++) { int d = 0, pd = 0; for (int p = 0; p < GP_PLAYERS; p++) { d |= P.gin[p][a]; pd |= P.gprev[p][a]; }
        if (nq[a]) gp_hs.extra_taps += (uint64_t)(nq[a] - (d && !pd ? 1 : 0));   /* the presses read as states alone would have lost */
        if (d && !pd && !nq[a]) input_press(&P.hin, HB[a], home_cb, NULL); else if (!d && pd) input_release(&P.hin, HB[a], home_cb, NULL); } }
static int hold_step(uint64_t now) {   /* SELECT + START held by any player: 1 when the 3 seconds are reached (the menu then opens) */
    int hold = 0; for (int p = 0; p < GP_PLAYERS; p++) hold |= P.pad.down[p][GA_SELECT] && P.pad.down[p][GA_START] && !P.gmask[p][GA_SELECT] && !P.gmask[p][GA_START];   /* a hold carried over from another screen counts after release */
    unsigned long long fr = (unsigned long long)(P.game_on ? emu_frames() : 0);
    if (hold) { if (!P.holding) { P.holding = 1; P.hold_t0 = now; host_trace(P.H, "{\"ev\":\"hold_start\",\"frames\":%llu}", fr); } } else if (P.holding) { P.holding = 0; host_trace(P.H, "{\"ev\":\"hold_cancel\",\"ms\":%llu,\"frames\":%llu}", (unsigned long long)(now - P.hold_t0), fr); }
    if (P.holding && now - P.hold_t0 >= HOLD_MS) { P.holding = 0; host_trace(P.H, "{\"ev\":\"hold_menu\",\"ms\":%llu,\"frames\":%llu}", (unsigned long long)(now - P.hold_t0), fr); return 1; }
    return 0; }

/* the game's own input, after the mapping and the SELECT + START gate: the A/B swap, then rapid fire. Rapid fire is counted in emulated
   frames (the game's own clock: 60 a second NTSC, 50 PAL): a held A or B is pressed for gp_rapid_half() frames, released as many, and
   so on; the first frame of a hold is a press, a release ends it at once, and every state change starts it over (settle). The core's
   own turbo inputs are not used (gp_emu.c answers 0 for them), so nothing is applied twice. */
static void game_policy(uint8_t in[GP_PLAYERS][GA_COUNT]) {
    static const char *BN[2] = { "a", "b" };
    for (int p = 0; p < GP_PLAYERS; p++) {
        if (P.eff.swap_ab) { uint8_t t = in[p][GA_A]; in[p][GA_A] = in[p][GA_B]; in[p][GA_B] = t; }
        for (int k = 0; k < 2; k++) { int a = k ? GA_B : GA_A; if (!P.eff.rapid[p][k]) { P.rf[p][k].held = 0; continue; }
            if (!in[p][a]) { if (P.rf[p][k].held) host_trace(P.H, "{\"ev\":\"rapid\",\"player\":%d,\"button\":\"%s\",\"down\":0,\"frame\":%llu,\"released\":1}", p + 1, BN[k], (unsigned long long)emu_frames()); P.rf[p][k].held = 0; P.rf[p][k].n = 0; continue; }
            int half = gp_rapid_half(P.eff.speed), on = (P.rf[p][k].n / half) % 2 == 0, was = P.rf[p][k].held ? ((P.rf[p][k].n - 1) / half) % 2 == 0 : -1;
            if (on != was) host_trace(P.H, "{\"ev\":\"rapid\",\"player\":%d,\"button\":\"%s\",\"down\":%d,\"frame\":%llu}", p + 1, BN[k], on, (unsigned long long)emu_frames());
            P.rf[p][k].held = 1; P.rf[p][k].n++; in[p][a] = (uint8_t)on; } } }

/* ---------------- the loop ---------------- */
static void present_play(void) { int w, h; const uint16_t *px = emu_frame(&w, &h); host_present_nes(P.H, px, w, h); }
/* the session as three calls (gp_run loops them): gp_open, gp_step until it returns 0, gp_close. A host that cannot block (the browser)
   calls gp_step itself, once per frame it wants; gp_coop tells the session never to wait inside a step */
int gp_coop = 0;
static uint64_t g_next;
int gp_home_on_change = 0, gp_home_pass_delay_ms = 0, gp_home_check_titles = 0; gp_home_stats gp_hs; void (*gp_host_present_region)(host *H, const framebuffer *fb, int x, int y, int w, int h) = NULL; void (*gp_host_overlay)(host *H, const framebuffer *fb, int x, int y, int w, int h) = NULL; int (*gp_host_panels)(host *H) = NULL; int (*gp_host_panel_label)(host *H, int which, char *out, int n) = NULL; void (*gp_host_panel_open)(host *H, int which, int from_play) = NULL; void (*gp_host_prompts)(host *H, const char *spec, int x, int y, int w, int h) = NULL; int (*gp_host_audio_source)(host *H, gp_audio_fill fill, void *ctx, size_t lead) = NULL;
#define HOME_REFRESH_MS 3000   /* a HOME drawn only on change is drawn again at least this often anyway */
static struct { int drawn, bars; unsigned gen; uint64_t at, resp_t0, last, rn, pn; double rsum, pmax, resp_max; } HL;   /* bars: the last full picture had the hold or setup bar */   /* the HOME's loop: the last picture and this second's measurements */
int gp_open(const char *session_path, const host_config *hc_in) {
    char why[400]; P.su_uid = -1;
    if (load_cfg(session_path, why, sizeof why)) { fprintf(stderr, "ccs-player: %s\n", why); return 2; }
    if (P.c.saves_remote && gp_remote_on(P.c.saves)) { fprintf(stderr, "ccs-player: this session's saved games are the app's own, and this program cannot reach them\n"); return 2; }
    gp_settings_default(&P.s); if (P.c.settings[0]) gp_settings_load(&P.s, P.c.settings); if (P.c.display[0]) gp_settings_load(&P.s, P.c.display);
    gp_defaults_builtin(&P.gdef); gp_prefs_none(&P.gpref); gp_resolve(&P.gdef, &P.gpref, &P.s, &P.eff);
    host_config hc = *hc_in; hc.session_path = session_path; hc.settings_path = P.c.settings; hc.display_path = P.c.display; hc.studio_pid = P.c.studio_pid; if (P.c.embed[0]) hc.embed_pipe = P.c.embed; if (!hc.title) hc.title = home_mode() ? TT("window_title_home") : "Classic Cart Studio";
    P.H = host_open(&hc, &P.s, why, sizeof why); if (!P.H) { snprintf(P.err, sizeof P.err, "%s", why); write_result("error"); fprintf(stderr, "ccs-player: %s\n", why); return 3; }
    ccs_scale = host_canvas_scale(); fb_init(&P.fb, CCS_FB_W * ccs_scale, CCS_FB_H * ccs_scale); host_trace(P.H, "{\"ev\":\"canvas\",\"w\":%d,\"h\":%d,\"scale\":%d}", P.fb.w, P.fb.h, ccs_scale);
    P.fonts_ok = fonts_load(); if (!P.fonts_ok) host_trace(P.H, "{\"ev\":\"fonts_missing\"}");
    gp_mkdirs(P.c.saves); emu_init(P.c.scratch[0] ? P.c.scratch : NULL); input_init(&P.hin); P.hin.repeat_delay_ms = 400; P.hin.repeat_rate_ms = 110; P.hin.repeat_fast_after = 6; P.hin.repeat_fast_rate = 55;
    host_poll(P.H, &P.pad, &(host_events){ 0 }); settle();   /* whatever is held when the player opens counts only after release */
    if (home_mode()) {
        char err[300]; P.hm = home_load3(P.c.pack, P.c.state[0] ? P.c.state : NULL, P.c.design_root[0] ? P.c.design_root : NULL, NULL, home_trace, err, sizeof err);
        if (!P.hm) { tfill(P.err, sizeof P.err, TT("home_not_loaded"), 1, "reason", err); write_result("error"); host_close(P.H); return 4; }
        home_set_launch(P.hm, on_launch, NULL); home_set_settings(P.hm, on_settings, NULL); home_set_game_settings(P.hm, on_game_settings, NULL); home_set_cover_budget(P.hm, home_covers()); P.st = ST_HOME; mu_open(); mu_offer();
        if (P.c.select[0]) for (int i = 0; i < P.c.ng; i++) if (!strcmp(P.c.g[i].id, P.c.select)) { home_select(P.hm, i); break; }
    } else {
        gp_game *g = game_by_id(P.c.direct);
        if (!g || !launch_game(g, why, sizeof why)) { if (g) snprintf(P.err, sizeof P.err, "%s", why); else ccs_l10n_copy(P.err, sizeof P.err, TT("game_not_in_session")); m_begin(TT("cannot_start_title"), P.err); m_add(TT("close"), "", A_OK, 1); P.msg_back_st = ST_QUIT; go(ST_MESSAGE); }
    }
    g_next = host_now(P.H); return 0; }
/* one pass: the window, input, the state; 1 while the session runs, 0 once it ended */
int gp_step(void) {
    P.prevpad = P.pad; host_events ev = { 0 }; host_poll(P.H, &P.pad, &ev); if (P.settle_next) { P.settle_next = 0; settle(); }   /* who plays changed: what is held counts after release */
    unmask(); gate_input(host_now(P.H)); { int was = P.st; uint64_t sw = host_now(P.H); int vis = setup_drawn(sw); setup_watch(sw); if (P.st != was || vis != setup_drawn(sw)) g_dirty = 1; }
    if (ev.focus_lost && P.st == ST_PLAY) open_focus_paused();   /* at once, with a message that stays until the person chooses */
    if (ev.focus_gained) settle();                                /* keys held while away count only after release */
    if (ev.panel_closed) {   /* the host's screen closed: its menu again (the button that closed it counts after release), or the game goes on */
        host_trace(P.H, "{\"ev\":\"panel_closed\",\"how\":%d,\"state\":%d,\"focus\":%d}", ev.panel_closed, P.st, P.m.focus);
        if (ev.panel_closed == 2 && P.st == ST_MENU) { act(A_KEEP); settle(); memset(P.ggame, 0, sizeof P.ggame); }   /* back to the game: the button that closed the screen (still held) reaches it only after release */
        else if (ev.panel_closed == 3) { if (P.game_on) act(A_EXIT_NOSAVE); else go(ST_QUIT); }   /* the screen closes the game (its own save written as at any exit), e.g. to start it again from another kept save */
        else { settle(); g_dirty = 1; } }
    if (ev.focus_lost) MU.focused = 0; if (ev.focus_gained) { MU.focused = 1; mu_pref_reload(); }   /* HOME Music pauses while the window is not in front */
    for (int i = 0; i < ev.npt; i++) {   /* the mouse: the HOME and the menus, never the game */
        if (P.st == ST_HOME && P.hm) home_pointer(P.hm, ev.pt[i].kind, ev.pt[i].x, ev.pt[i].y, ev.pt[i].delta, host_now(P.H));
        else if (P.st == ST_NAME) { const host_pointer *e = &ev.pt[i]; if (e->kind == PT_CLICK) for (int k = 0; k < X.nk; k++) if (e->x >= X.kx[k] && e->x < X.kx[k] + X.kw[k] && e->y >= X.ky[k] && e->y < X.ky[k] + X.kh[k]) { X.name_focus = k; name_key(k); break; } }
        else if (P.st != ST_PLAY && P.st != ST_LEARN && P.st != ST_QUIT && P.st != ST_WAIT) menu_pointer(&ev.pt[i]); }
    if (P.st == ST_NAME && ev.ntext) name_text(ev.text);
    host_cursor(P.H, P.st != ST_PLAY);
    if (ev.layout) {   /* tests: where things are */
        if (P.st == ST_HOME && P.hm) { g_layout = 1; home_layout(P.hm, &P.fb, host_now(P.H)); g_layout = 0; }
        else if (P.m.n) { char b[1400]; size_t k = (size_t)snprintf(b, sizeof b, "{\"ev\":\"menu_layout\",\"state\":%d,\"panel\":[%d,%d,%d,%d],\"items\":[", P.st, P.mpx, P.mpy, P.mpw, P.mph);
            for (int i = 0; i < P.m.n && k < sizeof b - 40; i++) k += (size_t)snprintf(b + k, sizeof b - k, "%s[%d,%d,%d,%d]", i ? "," : "", P.mrx, P.mry[i], P.mrw, P.mrh);
            snprintf(b + k, sizeof b - k, "]}"); host_trace(P.H, "%s", b); } }
    if (ev.studio_exit) {   /* F6: the Studio closes (1, 2 forced) or is gone (3): the game's own save is written; no slot is ever written */
        host_trace(P.H, "{\"ev\":\"studio_exit\",\"kind\":%d,\"state\":%d,\"game\":%d}", ev.studio_exit, P.st, P.game_on);
        if (P.game_on) { int cr = sram_flush(1);
            if (!cr && P.c.saves_remote) {   /* remote saves: the cartridge save counts as written only once the app's model stored it */
                uint64_t t0 = gp_remote_clock(); while (gp_io_pending() && gp_remote_clock() - t0 < 8000) gp_remote_wait();
                char fw[300]; if (gp_io_pending()) { cr = -1; ccs_l10n_copy(fw, sizeof fw, TT("studio_not_confirmed")); } else if (!gp_io_failed(fw, sizeof fw)) fw[0] = 0; else cr = -1;
                if (cr < 0) { P.cart_failed = 1; snprintf(P.cart_fail_why, sizeof P.cart_fail_why, "%s", fw); } }
            if (cr < 0 && ev.studio_exit == 1) { char e2[400], l[600]; json_escape(P.cart_fail_why, e2, sizeof e2); snprintf(l, sizeof l, "exit-failed %s", e2); host_send(P.H, l); XA.studio = 1; open_cart_failed(1, P.saved_slot); }
            else { stop_game(cr < 0 ? "studio_closed_without_cartridge_save" : "studio_closed"); go(ST_QUIT); } }
        else go(ST_QUIT);
        ev.close_requested = ev.preview_close = 0; }
    if (ev.theme[0] && P.hm) { g_back_st = -1; home_set_theme(P.hm, ev.theme, 0); host_trace(P.H, "{\"ev\":\"studio_theme\",\"theme\":\"%s\"}", home_theme(P.hm)); home_emit_state(P.hm); g_dirty = 1; }
    if (ev.music >= 0 && MU.avail) { MU.on = ev.music; MU.source = 1; MU.session = 0; mu_offer(); if (P.st == ST_HSET) { int fa = P.m.it[P.m.focus].act; open_hset(); m_focus(fa); } }   /* the Studio saved it; this window follows */
    if (ev.select[0] && P.hm && !P.game_on) for (int i = 0; i < P.c.ng; i++) if (!strcmp(P.c.g[i].id, ev.select)) { home_select(P.hm, i); home_emit_state(P.hm); break; }
    if (ev.reload[0]) { if (P.game_on) XA.reload = 1; else reload_home(); }   /* the package folder was rebuilt (the Studio's collection or HOME changed) */
    if ((ev.close_requested || ev.preview_close) && host_embedded(P.H)) {   /* embedded: the pop-out window's X returns the HOME to the Studio; the Preview's Close closes it, popped out or not */
        int pop = host_popped(P.H), back = pop && !ev.preview_close;
        host_trace(P.H, "{\"ev\":\"close_requested\",\"state\":%d,\"popped\":%d,\"preview\":%d}", P.st, pop, ev.preview_close);
        ev.close_requested = ev.preview_close = 0;
        if (!P.game_on) { if (back) { host_popout(P.H, 0); if (P.st == ST_HOMEMENU || P.st == ST_HSET) go(ST_HOME); } else { if (pop) host_popout(P.H, 0); go(ST_QUIT); } }
        else { if (back) XA.popin = 1; else { if (pop) host_popout(P.H, 0); XA.quit = 1; }   /* a game is open: its own choices first (Keep Playing cancels); the Preview's Close asks in the Preview */
            if (P.st == ST_PLAY) open_menu(); else if (P.st == ST_START) act(A_BACK); else if (P.st == ST_MESSAGE && P.focus_modal) open_menu(); else if (P.st == ST_LEARN) learn_cancel(TT("nothing_was_changed")); } }
    if (ev.close_requested) {
        host_trace(P.H, "{\"ev\":\"close_requested\",\"state\":%d}", P.st);
        if (P.st == ST_HOME) { m_begin(TT("close_home_title"), TT("close_home_text")); m_add(TT("leave_pc"), "", A_CLOSE_HOME, 1); m_add(TT("keep_browsing"), "", A_KEEP_BROWSING, 1); m_focus(A_KEEP_BROWSING); go(ST_HOMEMENU); }
        else if (P.st == ST_PLAY) open_menu();
        else if (!P.game_on && P.st == ST_MESSAGE) go(ST_QUIT);
        else if (P.st == ST_MESSAGE && P.focus_modal) open_menu();
        else if (P.st == ST_START) act(A_BACK);
        else if (P.st == ST_LEARN) learn_cancel(TT("nothing_was_changed"));
        else if (P.st == ST_PREP || (P.st == ST_MESSAGE && PR.asked)) go(ST_QUIT);   /* closed while the game's saved games were opening: no game started */
    }
    if (ev.menu_key && P.st == ST_NAME) { name_key(NK_CANCEL); ev.menu_key = 0; }
    if (ev.close_requested && P.st == ST_NAME) name_key(NK_CANCEL);
    if (ev.menu_key) { if (P.st == ST_PLAY) open_menu(); else if (P.st == ST_HOME) open_home_menu(); else if (P.st == ST_MENU) act(A_KEEP); else if (P.st == ST_MORE) act(A_MORE_BACK); else if (P.st == ST_GSET || P.st == ST_HSET || P.st == ST_GDEF) menu_back(); else if (P.st == ST_MESSAGE && P.focus_modal) open_menu(); else if (P.st == ST_LEARN) learn_cancel(TT("nothing_was_changed")); }
    mu_badge(); mu_tick();   /* HOME Music: the badge's choice, then plays, pauses or goes on, as the HOME's state says */
    if (P.st == ST_QUIT) return 0;
    switch (P.st) {
    case ST_HOME: {
        uint64_t p0 = host_now(P.H);
        if (hold_step(p0)) { HL.resp_t0 = 0; open_home_menu(); g_next = host_now(P.H); break; }   /* the same 3 seconds: close the HOME with a controller */
        unsigned g0 = home_frame_gen(P.hm); home_feed();
        if (P.game_on) { HL.resp_t0 = 0; input_focus(&P.hin, 0, home_cb, NULL); input_focus(&P.hin, 1, home_cb, NULL); g_next = host_now(P.H); break; }   /* launched: HOME's held buttons end here */
        if (P.st != ST_HOME) { HL.resp_t0 = 0; g_next = host_now(P.H); break; }   /* K3D1-F1: another screen opened; it draws its own first picture (g_dirty) at once */
        if (gp_home_pass_delay_ms > 0) gp_sleep_ms(gp_home_pass_delay_ms);   /* tests only: a pass as slow as a slow console's */
        if (home_frame_gen(P.hm) != g0 && !HL.resp_t0) HL.resp_t0 = p0 ? p0 : 1;   /* a press changed the HOME: its answer is the next picture */
        /* K2 v3 (V3-F1): on the console every pass drew the whole 1280 x 720 HOME again, about a second each at 600 MHz, so presses waited
           and merged. With gp_home_on_change (the console's host) a pass draws only when the picture can differ: a change since the last
           picture (gen), something still moving or decoding (live), the hold or setup bar, a new screen (g_dirty); and every few seconds anyway */
        int due = !gp_home_on_change || g_dirty || !HL.drawn || home_frame_gen(P.hm) != HL.gen || home_frame_live(P.hm) || P.holding || setup_drawn(p0) || p0 - HL.at >= HOME_REFRESH_MS;
        uint64_t r0 = host_now(P.H); int box[4];
        /* K3D1-F3: when only the Arcade Grid's scrolling title moves (the same frame gen, nothing over the last full picture, no refresh due), only
           the title is drawn into the last picture and only its rectangle is shown (the console's host); the result equals a full picture */
        if (due && gp_home_on_change && gp_host_present_region && HL.drawn && !HL.bars && !g_dirty && home_frame_gen(P.hm) == HL.gen && !P.holding && !setup_drawn(r0)
            && r0 - HL.at < HOME_REFRESH_MS && home_render_caption(P.hm, &P.fb, r0, box)) {
            gp_host_present_region(P.H, &P.fb, box[0], box[1], box[2], box[3]); double ms = (double)(host_now(P.H) - r0); gp_hs.titles++; gp_hs.title_ms_sum += ms; if (ms > gp_hs.title_ms_max) gp_hs.title_ms_max = ms;
            if (gp_home_check_titles) { framebuffer t; if (!fb_init(&t, P.fb.w, P.fb.h)) { home_render(P.hm, &t, r0); size_t nb = (size_t)t.w * t.h * 3; if (memcmp(t.rgb, P.fb.rgb, nb)) { gp_hs.title_mismatch++; host_trace(P.H, "{\"ev\":\"title_mismatch\",\"t\":%llu}", (unsigned long long)r0); } fb_free(&t); } }
            due = 0; }
        if (due) { home_render(P.hm, &P.fb, r0); int bar = P.holding && r0 - P.hold_t0 >= HOLD_SHOW_MS; if (bar) hold_bar((int)(r0 - P.hold_t0), 0); setup_bar(r0); host_present_canvas(P.H, &P.fb);
            uint64_t r1 = host_now(P.H); double ms = (double)(r1 - r0); if (P.st == ST_HOME) g_dirty = 0;   /* a screen the mouse opened while the HOME was drawn keeps its own redraw (K3D1-F1) */
            HL.drawn = 1; HL.bars = bar || setup_drawn(r0); HL.gen = home_frame_gen(P.hm); HL.at = r1; HL.rn++; HL.rsum += ms; gp_hs.renders++; gp_hs.render_ms_sum += ms; if (ms > gp_hs.render_ms_max) gp_hs.render_ms_max = ms;
            if (HL.resp_t0) { double rs = (double)(r1 - HL.resp_t0); gp_hs.responses++; gp_hs.resp_ms_sum += rs; if (rs > gp_hs.resp_ms_max) gp_hs.resp_ms_max = rs; if (rs > HL.resp_max) HL.resp_max = rs; HL.resp_t0 = 0; } }
        { uint64_t e = host_now(P.H); double pm = (double)(e - p0); gp_hs.passes++; HL.pn++; if (pm > gp_hs.pass_ms_max) gp_hs.pass_ms_max = pm; if (pm > HL.pmax) HL.pmax = pm;
          if (e - HL.last >= 1000) { host_trace(P.H, "{\"ev\":\"home_second\",\"frames\":%llu,\"avg_ms\":%llu,\"covers_pending\":%d,\"passes\":%llu,\"pass_max_ms\":%.0f,\"response_max_ms\":%.0f,\"titles\":%llu}", (unsigned long long)HL.rn, (unsigned long long)(HL.rn ? HL.rsum / (double)HL.rn : 0), home_covers_pending(P.hm), (unsigned long long)HL.pn, HL.pmax, HL.resp_max, (unsigned long long)gp_hs.titles);
            HL.rsum = 0; HL.rn = HL.pn = 0; HL.pmax = HL.resp_max = 0; HL.last = e; } }
        uint64_t now = host_now(P.H); g_next += 33; if (g_next > now) gp_sleep_ms((int)(g_next - now)); else g_next = now; break; }
    case ST_PLAY: {
        uint8_t in[GP_PLAYERS][GA_COUNT]; memcpy(in, P.ggame, sizeof in);   /* every button at once, SELECT and START too, also while held for the menu (gate_input) */
        uint64_t now = host_now(P.H);
        if (hold_step(now)) { open_menu(); break; }   /* 3 seconds of SELECT + START: the game pauses only now */
        if (!P.holding && P.bar_on) bar_off();      /* released sooner: the note goes; the game never stopped */
        game_policy(in);
        for (int p = 0; p < GP_PLAYERS; p++) for (int a = 0; a < GA_COUNT; a++) if (in[p][a] != P.gsent[p][a])   /* exactly what the game is given, from this frame on */
            host_trace(P.H, "{\"ev\":\"game_input\",\"player\":%d,\"button\":\"%s\",\"down\":%d,\"frame\":%llu,\"t\":%llu}", p + 1, gp_action_name(a), in[p][a], (unsigned long long)emu_frames(), (unsigned long long)now);
        memcpy(P.gsent, in, sizeof in); emu_run(in);
        if (emu_failed()) { game_failed(); break; }   /* the core stopped with an error: the game ends here, its saves as last written */
        size_t af; const int16_t *au = emu_audio(&af); if (P.audio_ok == 1) host_audio_push(P.H, au, af);
        P.au_frames += af; for (size_t i = 0; i < af * 2; i++) { int v = au[i] < 0 ? -au[i] : au[i]; if (v > P.au_peak) P.au_peak = v; }   /* what the core produced, per second */
        if (++P.au_n >= 60) { host_trace(P.H, "{\"ev\":\"second\",\"frames\":%llu,\"audio_frames\":%llu,\"peak\":%d,\"queued\":%zu}", (unsigned long long)emu_frames(), (unsigned long long)P.au_frames, P.au_peak, host_audio_queued(P.H)); P.au_n = 0; P.au_frames = 0; P.au_peak = 0; }
        if (P.holding && now - P.hold_t0 >= HOLD_SHOW_MS) bar_show(now);   /* SELECT + START held a moment: the note over the running game */
        else if (setup_drawn(now)) { draw_game_frame(0); setup_bar(now); host_present_canvas(P.H, &P.fb); } else present_play();   /* the note over the game */
        if (now - P.last_sram > 5000) { P.last_sram = now; if (sram_flush(0) < 0 && !P.cart_fail_shown) { P.cart_fail_shown = 1; open_cart_failed(0, 0); break; } }
        /* pacing: by the sound device's clock when it plays (no drift, no crackle), else by the frame clock */
        if (gp_coop) { }   /* the host paces the steps (the browser: by its sound clock) */
        else if (P.audio_ok == 1) { size_t lim = (size_t)(emu_rate() / emu_fps() * 3); uint64_t t0 = host_now(P.H); while (host_audio_queued(P.H) > lim && host_now(P.H) - t0 < 100) gp_sleep_ms(1); }
        else { double ft = 1000.0 / emu_fps(); static double acc; acc += ft; g_next += (uint64_t)acc; acc -= (uint64_t)acc; now = host_now(P.H); if (g_next > now) gp_sleep_ms((int)(g_next - now)); else g_next = now; }
        break; }
    case ST_LEARN: learn_step(); if (P.st == ST_LEARN && g_dirty) { draw_menu(); g_dirty = 0; } gp_sleep_ms(16); g_next = host_now(P.H); break;   /* Esc or closing cancels (above) */
    case ST_WAIT: if (!gp_io_pending()) wait_done(); if (P.st == ST_WAIT && g_dirty) { draw_menu(); g_dirty = 0; } else if (P.st != ST_WAIT && P.st != ST_QUIT && P.st != ST_PLAY && P.st != ST_HOME) { draw_menu(); g_dirty = 0; } if (P.c.saves_remote) gp_remote_wait(); else gp_sleep_ms(16); g_next = host_now(P.H); break;
    case ST_PREP: prep_step(); if (P.st != ST_QUIT && P.st != ST_PLAY && P.st != ST_HOME && g_dirty) { draw_menu(); g_dirty = 0; } gp_remote_wait(); g_next = host_now(P.H); break;   /* the app answers in real time */
    case ST_NAME: {
        if (any_pressed(GA_UP)) name_move(0, -1); if (any_pressed(GA_DOWN)) name_move(0, 1); if (any_pressed(GA_LEFT)) name_move(-1, 0); if (any_pressed(GA_RIGHT)) name_move(1, 0);
        if (any_pressed(GA_A)) name_key(X.name_focus); else if (any_pressed(GA_B)) name_key(NK_DEL); else if (any_pressed(GA_START)) name_key(NK_DONE); else if (any_pressed(GA_SELECT)) name_key(NK_CASE);
        if (P.st == ST_NAME && g_dirty) { draw_name(); g_dirty = 0; } else if (P.st != ST_NAME && P.st != ST_QUIT && P.st != ST_PLAY && P.st != ST_HOME && g_dirty) { draw_menu(); g_dirty = 0; }
        gp_sleep_ms(16); g_next = host_now(P.H); break; }
    default: if (P.st == ST_PICK) pick_by_controller(); menu_input(); if (P.st != ST_QUIT && P.st != ST_PLAY && P.st != ST_HOME && g_dirty) { draw_menu(); g_dirty = 0; } gp_sleep_ms(16); g_next = host_now(P.H); break;
    }
    return P.st != ST_QUIT; }
int gp_close(void) {
    int quit_kind = 0;
    if (P.game_on) { int cr = sram_flush(1); stop_game(cr < 0 ? "window_closed_without_cartridge_save" : "window_closed"); quit_kind = 1; }
    if (P.c.saves_remote) {   /* the last writes (the cartridge save at exit) reach the app's saved games before this program ends; a refusal is reported */
        uint64_t t0 = gp_remote_clock(); while (gp_io_pending() && gp_remote_clock() - t0 < 15000) gp_remote_wait();
        char why[400]; if (gp_io_pending()) host_trace(P.H, "{\"ev\":\"saves_unconfirmed\",\"pending\":%d}", gp_io_pending());
        if (gp_io_failed(why, sizeof why)) { char e[500]; json_escape(why, e, sizeof e); host_trace(P.H, "{\"ev\":\"saves_failed_at_close\",\"why\":%s}", e); if (!P.err[0]) snprintf(P.err, sizeof P.err, "%s", why); } }
    write_result(P.err[0] && !P.rg ? "error" : "normal");
    if (host_embedded(P.H)) { char l[600], e2[500]; json_escape(P.result_games, e2, sizeof e2); snprintf(l, sizeof l, "bye %s", e2); host_send(P.H, l); }
    if (MU.playing) { mu_take_back(); host_audio_pause(P.H, 1); MU.playing = 0; mu_trace("music_pause"); } if (MU.f) { fclose(MU.f); MU.f = NULL; }   /* HOME Music ends with the window */
#ifdef GP_HOME_MP3
    if (MU.mp3) { gp_mp3_close(MU.mp3); MU.mp3 = NULL; } free(MU.mp3buf); MU.mp3buf = NULL;
#endif
    host_return_focus(P.H); if (P.hm) home_free(P.hm); host_close(P.H); fb_free(&P.fb); (void)quit_kind;
    { font *f[4] = { &P.f_lab, &P.f_title, &P.f_item, &P.f_sub }; for (int i = 0; i < 4; i++) font_use_pages(f[i], NULL); font_pages_close(P.pages); P.pages = NULL; }   /* the menu fonts' pages end with the session */
    return 0; }
/* for a host that paces the steps itself: what the session shows now (GPV_*: a game playing, SELECT + START held, a menu or message, the HOME) */
int gp_view(void) { return P.st == ST_PLAY ? (P.holding ? GPV_HOLD : GPV_PLAY) : P.st == ST_HOME ? GPV_HOME : P.st == ST_QUIT ? GPV_ENDED : GPV_MENU; }
void gp_redraw(void) { g_dirty = 1; }
int gp_run(const char *session_path, const host_config *hc) { int r = gp_open(session_path, hc); if (r) return r; while (gp_step()) { } return gp_close(); }
