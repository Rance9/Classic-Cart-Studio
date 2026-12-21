/* gp_emu.c: the emulator cores through their libretro API (statically linked; one game at a time, as each core keeps global state).
 * NES games run on FCEUmm (third_party/fceumm), SNES games on Beetle Supafaust (third_party/supafaust, reached through gp_snes.cpp,
 * whose libretro functions are renamed gp_snes_retro_*). The player owns timing, video, sound and input: this file only runs frames
 * and moves bytes. FCEUmm keeps its own defaults; Supafaust gets the options below (opts_snes). */
#include "gp_emu.h"
#include "libretro.h"
#include "gp_snes.h"
#include "l10n_table.h"   /* the player's messages, from the one message source (locales/contract) */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdarg.h>

static struct {
    int inited[GP_SYS_COUNT], loaded, sys; struct retro_system_av_info av; uint16_t frame[256 * 240]; int fw, fh;
    int16_t audio[2 * 4096]; size_t an; uint8_t in[GP_PLAYERS][GA_COUNT]; uint64_t frames; char log[256], failed[200];
} E;
static const unsigned RID[GA_COUNT] = { RETRO_DEVICE_ID_JOYPAD_UP, RETRO_DEVICE_ID_JOYPAD_DOWN, RETRO_DEVICE_ID_JOYPAD_LEFT, RETRO_DEVICE_ID_JOYPAD_RIGHT,
                                        RETRO_DEVICE_ID_JOYPAD_A, RETRO_DEVICE_ID_JOYPAD_B, RETRO_DEVICE_ID_JOYPAD_SELECT, RETRO_DEVICE_ID_JOYPAD_START,
                                        RETRO_DEVICE_ID_JOYPAD_X, RETRO_DEVICE_ID_JOYPAD_Y, RETRO_DEVICE_ID_JOYPAD_L, RETRO_DEVICE_ID_JOYPAD_R };

/* a frame is kept as RGB565 with a row stride of 256 pixels, at most 256 x 240 (the hosts' picture). The SNES draws 224 or 239 lines of
   256 pixels (its high-resolution modes are blended down to 256 by the core, opts_snes); an interlaced frame (448 or 478 lines) keeps
   every other line, and anything wider than 256 keeps every other pixel */
static void video_cb(const void *data, unsigned w, unsigned h, size_t pitch) {
    if (!data) return;   /* a duplicated frame: keep the last one */
    unsigned ys = h > 240 ? 2 : 1, xs = w > 256 ? 2 : 1; w /= xs; h /= ys; if (w > 256) w = 256; if (h > 240) h = 240; E.fw = (int)w; E.fh = (int)h;
    for (unsigned y = 0; y < h; y++) { const uint16_t *src = (const uint16_t *)((const uint8_t *)data + (size_t)y * ys * pitch);
        if (xs == 1) memcpy(E.frame + y * 256, src, w * 2); else for (unsigned x = 0; x < w; x++) E.frame[y * 256 + x] = src[x * 2]; } }
static size_t audio_batch_cb(const int16_t *d, size_t n) { size_t room = (sizeof E.audio / sizeof E.audio[0] - E.an) / 2; if (n > room) n = room; memcpy(E.audio + E.an, d, n * 4); E.an += n * 2; return n; }
static void audio_cb(int16_t l, int16_t r) { int16_t s[2] = { l, r }; audio_batch_cb(s, 1); }
static void poll_cb(void) {}
static int16_t state_cb(unsigned port, unsigned dev, unsigned idx, unsigned id) {
    if (dev != RETRO_DEVICE_JOYPAD || idx || port >= GP_PLAYERS) return 0;
    int n = E.sys == GP_SYS_SNES ? GA_COUNT : GA_NES_COUNT;   /* an NES game is never given X, Y, L or R */
    for (int a = 0; a < n; a++) if (RID[a] == id) return E.in[port][a];
    return 0; }
static void log_cb(enum retro_log_level l, const char *fmt, ...) { if (l < RETRO_LOG_WARN) return; va_list a; va_start(a, fmt); vsnprintf(E.log, sizeof E.log, fmt, a); va_end(a); }
static const char *g_dir = ".";
/* the verified bytes go to the core from memory (it never opens a file); the name carries the exact version's No-Intro name, which
   FCEUmm reads for the region of an iNES 1.0 file ("(Europe)" = PAL). Supafaust is given no path at all (it reads the region from the
   cartridge's own header, and with no folder it looks for no companion file) */
static struct retro_game_info_ext g_ext; static char g_name[256], g_full[300];
/* Supafaust's options (its libretro.cpp list): 16-bit pixels; high-resolution lines blended to 256 pixels; the console's own aspect left
   to the player; sound resampled to 48,000 Hz; no thread pinned to a processor; the PPU drawn on its own thread where threads exist
   (patch 0001 makes this option count) and on the emulation thread in the browser */
static const char *opts_snes(const char *key) {
    static const struct { const char *k, *v; } O[] = {
        { "supafaust_pixel_format", "rgb565" }, { "supafaust_correct_aspect", "disabled" }, { "supafaust_h_filter", "phr256blend" },
        { "supafaust_deinterlacer", "bob_offset" }, { "supafaust_slstart", "0" }, { "supafaust_slend", "223" }, { "supafaust_slstartp", "0" },
        { "supafaust_slendp", "238" }, { "supafaust_region", "auto" }, { "supafaust_frame_begin_vblank", "enabled" }, { "supafaust_run_ahead", "disabled" },
        { "supafaust_multitap", "disabled" }, { "supafaust_cx4_clock_rate", "100" }, { "supafaust_superfx_clock_rate", "100" }, { "supafaust_superfx_icache", "disabled" },
        { "supafaust_audio_rate", "48000" }, { "supafaust_thread_affinity_emu", "0x0" }, { "supafaust_thread_affinity_ppu", "0x0" },
#if defined(__wasm__)
        { "supafaust_renderer", "st" },
#else
        { "supafaust_renderer", "mt" },
#endif
    };
    for (size_t i = 0; i < sizeof O / sizeof O[0]; i++) if (!strcmp(O[i].k, key)) return O[i].v;
    return NULL; }
static bool env_common(unsigned cmd, void *data) {
    switch (cmd) {
    case RETRO_ENVIRONMENT_GET_LOG_INTERFACE: ((struct retro_log_callback *)data)->log = log_cb; return true;
    case RETRO_ENVIRONMENT_SET_PIXEL_FORMAT: return *(enum retro_pixel_format *)data == RETRO_PIXEL_FORMAT_RGB565;
    case RETRO_ENVIRONMENT_GET_SYSTEM_DIRECTORY: case RETRO_ENVIRONMENT_GET_SAVE_DIRECTORY: *(const char **)data = g_dir; return true;
    case RETRO_ENVIRONMENT_GET_CAN_DUPE: *(bool *)data = true; return true;
    default: return false; } }
static bool env_nes(unsigned cmd, void *data) {
    if (cmd == RETRO_ENVIRONMENT_GET_GAME_INFO_EXT) { if (!g_ext.data) return false; *(const struct retro_game_info_ext **)data = &g_ext; return true; }
    return env_common(cmd, data); }
static bool env_snes(unsigned cmd, void *data) {
    if (cmd == RETRO_ENVIRONMENT_GET_VARIABLE) { struct retro_variable *v = data; v->value = v->key ? opts_snes(v->key) : NULL; return v->value != NULL; }
    if (cmd == RETRO_ENVIRONMENT_GET_VARIABLE_UPDATE) { *(bool *)data = false; return true; }
    return env_common(cmd, data); }

int emu_init(const char *scratch_dir) { if (scratch_dir) g_dir = scratch_dir; return 0; }   /* each core starts when its first game does */
static int core_start(int sys) {
    if (E.inited[sys]) return 0;
    if (sys == GP_SYS_NES) { retro_set_environment(env_nes); retro_set_video_refresh(video_cb); retro_set_audio_sample(audio_cb); retro_set_audio_sample_batch(audio_batch_cb);
        retro_set_input_poll(poll_cb); retro_set_input_state(state_cb); retro_init(); }
    else if (gp_snes_init(env_snes, video_cb, audio_cb, audio_batch_cb, poll_cb, state_cb)) return -1;
    E.inited[sys] = 1; return 0; }

/* the SNES cartridge chips: Supafaust runs the DSP-1 and DSP-2, the Super FX, the SA-1, the S-DD1 and the CX4. A game needing another
   chip would start without it and not work, so it is refused before it starts, with the chip named (gp_snes_chip follows the core's
   own detection, cart.cpp) */
int emu_load(const gp_rom *r, const char *name, char *why, size_t whylen) {
    if (E.loaded) emu_unload();
    E.sys = r->system == GP_SYS_SNES ? GP_SYS_SNES : GP_SYS_NES;
    E.log[0] = 0; E.failed[0] = 0; E.an = 0; E.frames = 0; memset(E.in, 0, sizeof E.in); memset(E.frame, 0, sizeof E.frame); E.fw = 256; E.fh = E.sys == GP_SYS_SNES ? 224 : 240;
    if (E.sys == GP_SYS_SNES) {
        const char *chip = gp_snes_chip_unsupported(r->data, r->len);
        if (chip) { const char *nm[1] = { "chip" }, *vl[1] = { chip }; ccs_l10n_fill(why, whylen, ccs_l10n("player.gp_emu.snes_chip_unsupported"), nm, vl, 1); return -1; }
        if (core_start(GP_SYS_SNES)) { ccs_l10n_copy(why, whylen, ccs_l10n("player.gp_emu.cannot_start")); return -1; }
        char detail[200] = "";
        if (gp_snes_load(r->data, r->len, detail, sizeof detail)) { const char *d = detail[0] ? detail : E.log, *nm[1] = { "detail" }, *vl[1] = { d };
            ccs_l10n_fill(why, whylen, ccs_l10n(d[0] ? "player.gp_emu.cannot_start_detail" : "player.gp_emu.cannot_start"), nm, vl, 1); return -1; }
        gp_snes_ports(); gp_snes_av(&E.av); E.loaded = 1; gp_snes_pad = 1; return 0; }
    core_start(GP_SYS_NES);
    snprintf(g_name, sizeof g_name, "%s", name && *name ? name : "game"); for (char *c = g_name; *c; c++) if (*c == '/' || *c == '\\' || *c == ':') *c = '_';
    snprintf(g_full, sizeof g_full, "%s.nes", g_name); memset(&g_ext, 0, sizeof g_ext); g_ext.full_path = g_full; g_ext.dir = "."; g_ext.name = g_name; g_ext.ext = "nes";
    g_ext.data = r->data; g_ext.size = r->len; g_ext.file_in_archive = false; g_ext.persistent_data = false;
    struct retro_game_info gi = { g_full, r->data, r->len, NULL };
    if (!retro_load_game(&gi)) { const char *nm[1] = { "detail" }, *vl[1] = { E.log }; ccs_l10n_fill(why, whylen, ccs_l10n(E.log[0] ? "player.gp_emu.cannot_start_detail" : "player.gp_emu.cannot_start"), nm, vl, 1); return -1; }
    retro_set_controller_port_device(0, RETRO_DEVICE_JOYPAD); retro_set_controller_port_device(1, RETRO_DEVICE_JOYPAD);
    retro_get_system_av_info(&E.av); E.loaded = 1; gp_snes_pad = 0; return 0; }
void emu_unload(void) {
    if (E.loaded) { if (E.sys == GP_SYS_SNES) gp_snes_unload(); else retro_unload_game(); }
    E.loaded = 0; gp_snes_pad = 0; memset(&g_ext, 0, sizeof g_ext); }
void emu_run(const uint8_t in[GP_PLAYERS][GA_COUNT]) {
    memcpy(E.in, in, sizeof E.in); E.an = 0;
    if (E.sys == GP_SYS_SNES) { if (!E.loaded || E.failed[0]) return; if (gp_snes_run(E.failed, sizeof E.failed)) { if (!E.failed[0]) snprintf(E.failed, sizeof E.failed, "-"); return; } } else retro_run();   /* a core that failed mid-frame runs no further frame (emu_failed) */
    E.frames++; }
const uint16_t *emu_frame(int *w, int *h) { *w = E.fw; *h = E.fh; return E.frame; }
const int16_t *emu_audio(size_t *frames) { *frames = E.an / 2; return E.audio; }
double emu_fps(void) { return E.loaded ? E.av.timing.fps : 60.0988; }
double emu_rate(void) { return E.loaded && E.av.timing.sample_rate > 0 ? E.av.timing.sample_rate : 48000.0; }
uint64_t emu_frames(void) { return E.frames; }
int emu_system(void) { return E.sys; }
const char *emu_failed(void) { return E.loaded && E.failed[0] ? E.failed : NULL; }
size_t emu_state_size(void) { return !E.loaded ? 0 : E.sys == GP_SYS_SNES ? gp_snes_state_size() : retro_serialize_size(); }
int emu_save_state(void *buf, size_t n) {
    if (!E.loaded) return -1; if (E.sys == GP_SYS_SNES) return gp_snes_save_state(buf, n);
    return retro_serialize(buf, n) ? 0 : -1; }
int emu_load_state(const void *buf, size_t n) {
    if (!E.loaded) return -1; if (E.sys == GP_SYS_SNES) return gp_snes_load_state(buf, n);
    return n == retro_serialize_size() && retro_unserialize(buf, n) ? 0 : -1; }
uint8_t *emu_sram(size_t *len) {
    if (!E.loaded) { *len = 0; return NULL; }
    if (E.sys == GP_SYS_SNES) return gp_snes_sram(len);
    *len = retro_get_memory_size(RETRO_MEMORY_SAVE_RAM); return *len ? retro_get_memory_data(RETRO_MEMORY_SAVE_RAM) : NULL; }
void emu_reset(void) { if (!E.loaded) return; if (E.sys == GP_SYS_SNES) gp_snes_reset(); else retro_reset(); }
const char *emu_core_name(void) {
    if (E.sys == GP_SYS_SNES) return gp_snes_name();
    static struct retro_system_info si; retro_get_system_info(&si); return si.library_name; }
