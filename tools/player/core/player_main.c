/* ccs-player: Classic Cart Studio's game player (one window, Direct Game Mode and HOME Mode). The Studio's Background Helper writes a
 * session file (validated games, exact ROM identities, the folders to use) and starts this program with it; nothing else is accepted
 * from the command line, and nothing is ever run from it.
 *   ccs-player --session <session.json> [--trace <file>] [--script <file> --shots <dir>]   (--script/--shots: tests, headless build)
 *   ccs-player --save-size <rom file> [--system nes|snes] [--header <32 hex digits>]   (the size of the game's cartridge save, as one JSON
 *              line; the computer's builds, not the console's) */
#include "host.h"
#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#ifdef _WIN32
#include <windows.h>
#include <shellapi.h>
#endif
int gp_run(const char *session_path, const host_config *hc);
#if defined(CCS_CONSOLE)
int host_dev_card(int argc, char **argv);
#endif
#if !defined(CCS_CONSOLE)
#include "gp_emu.h"
/* --save-size: how large this game's cartridge save is in this player (0: it keeps none). The ROM is read as for play (gp_rom_load) and
   its core started as far as loading the game: no window, no settings, no file but the ROM (the core's own folder is the ROM file
   itself, so nothing beside it is found), no frame. One JSON line; exit 0 when the size is known */
static int save_size(int argc, char **argv) {
    const char *sys = "nes", *hdr = ""; char why[300] = "", e[400]; gp_rom r; memset(&r, 0, sizeof r); size_t n = 0; int ok = 0, system = GP_SYS_NES;
    for (int i = 3; i < argc && !why[0]; i += 2) {
        if (i + 1 >= argc) snprintf(why, sizeof why, "%s has no value", argv[i]);
        else if (!strcmp(argv[i], "--system")) sys = argv[i + 1]; else if (!strcmp(argv[i], "--header")) hdr = argv[i + 1];
        else snprintf(why, sizeof why, "unknown option %s", argv[i]); }
    if (!why[0] && (system = gp_system_of(sys)) < 0) snprintf(why, sizeof why, "unknown system %s", sys);
    if (!why[0] && !gp_rom_load(argv[2], system, hdr, "", &r, why, sizeof why)) {
        emu_init(argv[2]);
        if (!emu_load(&r, "game", why, sizeof why)) { emu_sram(&n); ok = 1; emu_unload(); } }
    gp_rom_free(&r);
    if (ok) { const gp_core_ident *c = gp_core_for(system); printf("{\"schema\":\"ccs-save-size/1\",\"ok\":true,\"system\":\"%s\",\"cart_bytes\":%zu,\"core\":\"%s\",\"core_build\":\"%s\"}\n", c->system, n, c->core, c->build); }
    else { json_escape(why, e, sizeof e); printf("{\"schema\":\"ccs-save-size/1\",\"ok\":false,\"why\":%s}\n", e); }
    fflush(stdout); return ok ? 0 : 1; }
#endif
static int run(int argc, char **argv) {
    const char *session = NULL; host_config hc; memset(&hc, 0, sizeof hc);
#if defined(CCS_CONSOLE)   /* the console player: its own options go to its host (host_dev.c), which refuses any it does not know; --card shows a text file */
    for (int i = 1; i < argc; i++) if (!strcmp(argv[i], "--card")) return host_dev_card(argc, argv);
    char **dev = calloc((size_t)argc + 1, sizeof *dev); int nd = 0;
    for (int i = 1; i < argc; i++) { if (!strcmp(argv[i], "--session") || !strcmp(argv[i], "--trace")) { if (i + 1 < argc) { if (!strcmp(argv[i], "--session")) session = argv[i + 1]; else hc.trace_path = argv[i + 1]; } i++; } else if (dev) dev[nd++] = argv[i]; }
    hc.args = dev; hc.nargs = nd;
    if (!session) { fprintf(stderr, "usage: ccs-player-armv7 --session <session.json> [--trace <file>] [console options]\n"); return 2; }
    return gp_run(session, &hc);
#endif
#if !defined(CCS_CONSOLE)
    if (argc >= 3 && !strcmp(argv[1], "--save-size")) return save_size(argc, argv);
#endif
    for (int i = 1; i < argc; i++) if (!strcmp(argv[i], "--test-posted-input")) { hc.posted_input = 1; for (int k = i; k + 1 < argc; k++) argv[k] = argv[k + 1]; argc--; break; }   /* tests: keyboard messages posted to the window count without focus (labeled in the trace) */
    if (argc == 3 && !strcmp(argv[1], "--carry-pads")) return host_carry_pads(argv[2]);   /* the controller setups made here, also by model (host.h) */
    for (int i = 1; i + 1 < argc; i += 2) {
        if (!strcmp(argv[i], "--session")) session = argv[i + 1]; else if (!strcmp(argv[i], "--trace")) hc.trace_path = argv[i + 1];
        else if (!strcmp(argv[i], "--script")) hc.script_path = argv[i + 1]; else if (!strcmp(argv[i], "--shots")) hc.shot_dir = argv[i + 1];
        else { fprintf(stderr, "ccs-player: unknown option %s\n", argv[i]); return 2; } }
    if (!session) { fprintf(stderr, "usage: ccs-player --session <session.json>\n"); return 2; }
    return gp_run(session, &hc); }
#ifdef _WIN32
int main(void) {   /* UTF-8 arguments from the wide command line (user names and folders need not be ASCII) */
    int n; LPWSTR *w = CommandLineToArgvW(GetCommandLineW(), &n); char **a = calloc((size_t)n + 1, sizeof *a);
    for (int i = 0; i < n; i++) { int k = WideCharToMultiByte(CP_UTF8, 0, w[i], -1, NULL, 0, NULL, NULL); a[i] = malloc((size_t)k); WideCharToMultiByte(CP_UTF8, 0, w[i], -1, a[i], k, NULL, NULL); }
    LocalFree(w); return run(n, a); }
#else
int main(int argc, char **argv) { return run(argc, argv); }
#endif
