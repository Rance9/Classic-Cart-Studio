/* gp_snes.cpp: the SNES core for the player (see gp_snes.h). Compiled with Supafaust's include folders and gp_snes_rename.h, so the
 * libretro names below are Supafaust's renamed functions. The core reports failures as C++ exceptions (Mednafen's MDFN_Error): each call
 * that can raise one is made inside try, and a failure becomes the refusal's words. (In the browser the core is built without exception
 * support, and what could raise one is refused before the call: gp_snes_chip_unsupported and the size and state checks below.) */
#include "gp_snes_rename.h"
#include "libretro.h"
#include "gp_snes.h"
#include <exception>
#include <cstdio>
#include <cstdlib>
#include <cstring>

static bool g_inited, g_loaded;
static size_t g_state;
static void say(char *why, size_t n, const char *s) { if (why && n) std::snprintf(why, n, "%s", s ? s : ""); }

extern "C" int gp_snes_init(retro_environment_t env, retro_video_refresh_t video, retro_audio_sample_t sample, retro_audio_sample_batch_t batch,
                            retro_input_poll_t poll, retro_input_state_t state) {
    if (g_inited) return 0;
    try { retro_set_environment(env); retro_set_video_refresh(video); retro_set_audio_sample(sample); retro_set_audio_sample_batch(batch);
          retro_set_input_poll(poll); retro_set_input_state(state); retro_init(); g_inited = true; return 0; }
    catch (...) { return -1; } }
extern "C" int gp_snes_load(const void *data, size_t len, char *why, size_t n) {
    say(why, n, ""); if (!g_inited || !data || len < 0x8000 || len > 0x800000) return -1;
    retro_game_info gi; gi.path = nullptr; gi.data = data; gi.size = len; gi.meta = nullptr;
    try { if (!retro_load_game(&gi)) return -1; g_loaded = true; g_state = retro_serialize_size(); return 0; }
    catch (const std::exception &e) { say(why, n, e.what()); }
    catch (...) {}
    return -1; }
extern "C" void gp_snes_ports(void) { retro_set_controller_port_device(0, RETRO_DEVICE_JOYPAD); retro_set_controller_port_device(1, RETRO_DEVICE_JOYPAD); }
extern "C" void gp_snes_av(struct retro_system_av_info *av) { std::memset(av, 0, sizeof *av); retro_get_system_av_info(av); }
extern "C" void gp_snes_unload(void) { if (!g_loaded) return; g_loaded = false; try { retro_unload_game(); } catch (...) {} }
extern "C" int gp_snes_run(char *why, size_t n) {
    if (!g_loaded) return -1;
    try { retro_run(); return 0; }
    catch (const std::exception &e) { say(why, n, e.what()); }
    catch (...) {}
    return -1; }
extern "C" size_t gp_snes_state_size(void) { return g_loaded ? g_state : 0; }
extern "C" int gp_snes_save_state(void *buf, size_t n) {
    if (!g_loaded || n != g_state) return -1;
    try { return retro_serialize(buf, n) ? 0 : -1; } catch (...) { return -1; } }
extern "C" int gp_snes_load_state(const void *buf, size_t n) {   /* only a state of this exact size: the player's own, for this game and core (gp_save.c) */
    if (!g_loaded || n != g_state) return -1;
    try { return retro_unserialize(buf, n) ? 0 : -1; } catch (...) { return -1; } }
extern "C" uint8_t *gp_snes_sram(size_t *len) {
    *len = 0; if (!g_loaded) return nullptr;
    size_t n = retro_get_memory_size(RETRO_MEMORY_SAVE_RAM); void *p = n ? retro_get_memory_data(RETRO_MEMORY_SAVE_RAM) : nullptr;
    if (!p) return nullptr; *len = n; return static_cast<uint8_t *>(p); }
extern "C" void gp_snes_reset(void) { if (g_loaded) try { retro_reset(); } catch (...) {} }
extern "C" const char *gp_snes_name(void) { static retro_system_info si; retro_get_system_info(&si); return si.library_name; }

/* the cartridge chip the core would detect: the same steps as Supafaust's CART_Init (mednafen/snes_faust/cart.cpp), on a copy of the image
   padded to 8 MiB the way the core pads it (each smaller power of two of the size repeated after it). The core starts every chip it detects
   except these, which it names in its detection but does not run (a game needing one would start without it) */
static unsigned rd16(const uint8_t *p) { return p[0] | p[1] << 8; }
extern "C" const char *gp_snes_chip_unsupported(const uint8_t *rom, size_t size) {
    const size_t MAX = 8192 * 1024; if (!rom || size < 0x8000 || size > MAX) return nullptr;
    uint8_t *R = static_cast<uint8_t *>(std::calloc(1, MAX)); if (!R) return nullptr;
    std::memcpy(R, rom, size);
    for (size_t s = size, i = 0; s < MAX; i++) if (s & (size_t(1) << i)) { std::memcpy(R + s, R + s - (size_t(1) << i), size_t(1) << i); s += size_t(1) << i; }
    enum { NONE, LOROM, HIROM, EXLOROM, EXHIROM };
    const bool maybe_exrom = size >= 4 * 1024 * 1024 + 32768;
    const unsigned rv[4] = { rd16(&R[0x7FFC]), rd16(&R[0xFFFC]), rd16(&R[0x407FFC]), rd16(&R[0x40FFFC]) };
    int layout = maybe_exrom && rv[3] >= 0x8000 ? EXHIROM : rv[0] < 0x8000 && rv[1] >= 0x8000 ? HIROM : LOROM;
    static const char OK[] = "";   /* a chip the core runs */
    int found = 0; const char *chip = nullptr;   /* as the core's special_chip: set when a header names one, kept otherwise */
    for (unsigned s = 0; s < 4 && found <= 0; s++) {
        const uint8_t *t = &R[(s & 1) * 0x8000 + ((s & 2) ? 0x400000 : 0)];
        if (rv[s] < 0x8000) continue;
        const uint8_t ram = t[0x7FD8], romsz = t[0x7FD7], country = t[0x7FD9], speed = t[0x7FD5], chipset = t[0x7FD6], dev = t[0x7FDA], sub = t[0x7FBF];
        if (romsz < 0x01 || romsz > 0x0D || ram > 0x09) continue;
        if (t[0x7FDC] != (t[0x7FDE] ^ 0xFF) || t[0x7FDD] != (t[0x7FDF] ^ 0xFF)) {
            if ((speed & 0xEE) != 0x20) continue;
            if (chipset != 0x02 && chipset != 0x00) continue;
            if (country > 0x14) continue;
            if (found) continue;
            found = -1; }
        else found = 1;
        switch (speed) {
        default: layout = maybe_exrom && (s & 2) ? ((s & 1) ? EXHIROM : EXLOROM) : ((s & 1) ? HIROM : LOROM); break;
        case 0x30: case 0x20: layout = LOROM; break;
        case 0x31: case 0x21: layout = HIROM; break;
        case 0x32: layout = EXLOROM; break;
        case 0x35: layout = EXHIROM; break; }
        if (layout == HIROM && rv[1] < 0x8000 && rv[0] >= 0x8000) layout = LOROM;
        else if (layout == LOROM && rv[0] < 0x8000 && rv[1] >= 0x8000) layout = HIROM;
        const unsigned ln = chipset & 0xF, hn = chipset >> 4;
        if (ln >= 0x3 && ln <= 0xA && ln != 0x7 && ln != 0x8) switch (hn) {
            case 0x0:
                if (layout == LOROM && ram == 0x05 && romsz == 0x0A) chip = OK;   /* DSP-2 */
                else if (layout == LOROM && ram == 0x03 && romsz == 0x0A && dev == 0xB2) chip = "DSP-3";
                else if (layout == LOROM && ram == 0x00 && romsz == 0x0A && dev == 0x33) chip = "DSP-4";
                else chip = OK;   /* DSP-1 */
                break;
            case 0x1: case 0x3: case 0x4: chip = OK; break;   /* Super FX, SA-1, S-DD1 */
            case 0x2: chip = "OBC1"; break;
            case 0xE: chip = "Super Game Boy / BS-X"; break;   /* the core has no part for either (it names neither: such a game would start without it) */
            case 0xF: if (sub == 0x00) chip = "SPC7110"; else if (sub == 0x01) chip = "ST010/ST011"; else if (sub == 0x02) chip = "ST018"; else if (sub == 0x10) chip = OK; break;   /* 0x10: CX4 */
            default: break; } }
    const char *bad = chip && chip != OK ? chip : nullptr;
    std::free(R); return bad; }
