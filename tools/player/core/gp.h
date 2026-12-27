/* Classic Cart Studio gameplay: the shared part of the player (Windows today, the console later).
 *
 * Shared, portable C11 with no operating-system calls outside gp_util.c's small file layer:
 *   identity   a game is its exact ROM content (SHA-256 of the bytes after any iNES header and trainer, the Studio's identity);
 *              a ROM is verified against that hash before it runs, and every save belongs to it
 *   saves      per game: the cartridge's own battery save and four manual slots (no automatic continuation: a slot is written only when the
 *              person saves to it), plus which slot was last used, in a per-user folder independent of the installation, collections,
 *              loadouts and HOME; each state is one file written by atomic replacement
 *   session    the game lifecycle (start choices, play, the held SELECT+START menu, saving to a slot, return to HOME) as a state machine
 *              driven by NES actions; the platform host only supplies a window, sound and controllers (host.h)
 * The emulator is FCEUmm (third_party/fceumm, libretro API), one game at a time. */
#ifndef CCS_GP_H
#define CCS_GP_H
#include <stdint.h>
#include <stddef.h>

#define GP_CORE_ID "fceumm"
#define GP_CORE_VERSION "ac0d00a7"          /* the save-state identity: the upstream base commit; a state from another core version is never loaded */
#define GP_CORE_BUILD "ac0d00a7+patches.6dcff395"   /* the built core: the base commit with the recorded patch series (third_party/fceumm/VENDORED.md);
                                                       the patches change no save-state data, so states keep GP_CORE_VERSION */
#if defined(_WIN32)
#define GP_PLATFORM "windows-x86_64"
#elif defined(__wasm__)
#define GP_PLATFORM "web-wasm32"
#elif defined(__arm__)
#define GP_PLATFORM "linux-armv7"
#else
#define GP_PLATFORM "linux-x86_64"
#endif

/* ---- the game systems and their cores: a game runs on its own system's core, and its saves belong to that core ---- */
enum { GP_SYS_NES, GP_SYS_SNES, GP_SYS_COUNT };
#define GP_SNES_CORE_ID "supafaust"
#define GP_SNES_CORE_VERSION "642d1d1b"       /* Beetle Supafaust's upstream commit (third_party/supafaust/VENDORED.md): the SNES save-state identity */
#define GP_SNES_CORE_BUILD "642d1d1b+patches.8eee8d29"   /* the built core: the base commit with the recorded patch series (no save-state change) */
typedef struct { const char *system, *core, *version, *build; } gp_core_ident;
const gp_core_ident *gp_core_for(int system);   /* NULL for an unknown system */
int gp_system_of(const char *name);              /* "nes" (or "") and "snes"; -1 for any other name */

/* ---- the controller's actions, per player: the NES pad's eight, then the SNES pad's X, Y, L and R (an NES game never sees those) ---- */
enum { GA_UP, GA_DOWN, GA_LEFT, GA_RIGHT, GA_A, GA_B, GA_SELECT, GA_START, GA_X, GA_Y, GA_L, GA_R, GA_COUNT };
#define GA_NES_COUNT 8
extern int gp_snes_pad;   /* set while an SNES game plays: the hosts read X and Y apart from A and B (an NES game may take them as alternates) */
#define GP_PLAYERS 2
#define GP_PADQ 32
typedef struct { uint8_t down[GP_PLAYERS][GA_COUNT]; uint8_t nq, q[GP_PADQ]; } gp_pad;   /* what the controllers and keys hold right now; q: every press since the last poll in order, player << 4 | action, from a host that keeps them (the console's; nq 0 elsewhere) */
const char *gp_action_name(int a);

/* ---- utilities (gp_util.c): UTF-8 paths on every platform ---- */
void gp_sha256(const void *data, size_t len, char hex[65]);
uint32_t gp_crc32(const void *data, size_t len);
int gp_read_file(const char *path, uint8_t **buf, size_t *len, size_t max_len);   /* 0 ok */
int gp_write_atomic(const char *path, const void *data, size_t len);              /* 0 ok; on failure the old file is untouched */
int gp_mkdirs(const char *dir);
int gp_exists(const char *path);
int gp_remove(const char *path);
int gp_rename_new(const char *from, const char *to);                             /* 0 ok; never replaces an existing file */
/* asked before every write, new folder, rename and removal (kind 0 a file, 1 a folder, 2 a rename's target, 3 a removal); nonzero refuses it.
   NULL everywhere except the console's RAM test (host_dev.c --ram-only: every write must stay in the session's RAM folders) */
extern int (*gp_write_check)(const char *path, int kind);
#if !defined(_WIN32) && !defined(CCS_WEB)
/* the confined file layer (gp_util.c, P3-F1): no write follows a link. A RAM-only session registers its checked folders (every write is
   then reached from their handles one name at a time) and a check of each opened folder and file (nonzero refuses: kind 1 a folder,
   0 a file); refusals and a temporary name found taken (kind 4) are reported through gp_refused */
int gp_open_file(const char *path, int truncate);   /* a file written as it goes: the descriptor, or -1 */
int gp_confine_add(const char *dir);
void gp_confine_end(void);
extern int (*gp_object_check)(int fd, int kind);
extern void (*gp_refused)(const char *path, int kind, const char *why);
#endif
#if !defined(_WIN32) && !defined(CCS_WEB) && !defined(__wasi__)
/* the console's synced cartridge save (cart_sync "console", gp_session.c): a file is known by its device and inode ("<dev>:<ino>"), taken
   from the very file that was opened, never from a separate look at its name */
#define GP_CART_SYNC 1
/* gp_read_file with that identity: 0 read, -1 nothing there, -2 larger than max_len, -3 not read (or not a plain file; nofollow: a link
   at the name is not followed and counts as not read) */
int gp_read_file_id(const char *path, uint8_t **buf, size_t *len, size_t max_len, int nofollow, char *id, size_t idn);
/* the same, with the file's generation number (FS_IOC_GETVERSION on the opened file; gen: -1 where the storage keeps none, -2 when it
   could not be read) */
int gp_read_file_idg(const char *path, uint8_t **buf, size_t *len, size_t max_len, int nofollow, char *id, size_t idn, long long *gen);
int gp_write_atomic_id(const char *path, const void *data, size_t len, char *id, size_t idn);   /* gp_write_atomic, and the identity of the file written */
extern int (*gp_file_generation)(int fd, uint32_t *gen);   /* 0 and the opened file's generation number (the storage's own: ioctl); 1 the
                                                               storage keeps none; -1 not read; a test host may stand in */
extern int (*gp_file_set_generation)(int fd, uint32_t gen);   /* 0: the opened file's generation number set (FS_IOC_SETVERSION); a test host may stand in */
int gp_dir_generation(const char *dir);   /* 1: the storage of this folder keeps generation numbers (the opened folder's own can be read);
                                             0: it keeps none (gp_file_generation's 1); -1: not known (the folder or its number could not be read) */
/* a sent save's mark taken off once the save was started from: only from exactly that file (identity id, len bytes whose SHA-256 is sha,
   generation number mark), then read back as 0. 0 done; -1 not done (why: "open", "file", "mark", "bytes", "set" or "readback") */
int gp_unmark_file(const char *path, const char *id, size_t len, const char *sha, uint32_t mark, const char **why);
#endif
void gp_now_iso(char out[32]);
int gp_local_time(const char *iso, char *out, size_t n);   /* a stored UTC time as people read it, with the year, seconds and time zone; 0 ok */
void gp_path(char *out, size_t n, const char *dir, const char *name);
uint64_t gp_ms(void);
void gp_sleep_ms(int ms);
int gp_io_pending(void);                   /* writes not yet confirmed by the storage (the browser; 0 elsewhere: a write is done when it returns) */
int gp_io_failed(char *why, size_t n);     /* 1 when a write since the last call failed after all (its file is as it was before) */
/* remote saves (Classic Cart Studio for Windows' own player): the session's saved games are the app's shared model's, through standard
   input and output (gp_util.c). gp_remote_on: 0 when this session's files under prefix are remote; gp_remote_prepare asks for a game's
   files; gp_remote_reply: 0 waiting, 1 ready, 2 the person's choice is needed (the approved question), 3 refused (why; empty: the person
   went back); gp_remote_choice answers the question ("use", "fresh", "back") */
int gp_remote_on(const char *prefix);
int gp_remote_active(void);
int gp_remote_prepare(const char *id, const char *sha, const char *title);
int gp_remote_choice(const char *choice);
int gp_remote_reply(char *why, size_t n);
void gp_remote_poll(void);
uint64_t gp_remote_clock(void);   /* the computer's real milliseconds (waiting for the app's answers; a test's virtual time stands still meanwhile) */
void gp_remote_wait(void);        /* a short real wait */
extern int gp_fail_writes;                 /* tests: every save write fails (the controlled failed-write path) */
extern int gp_virtual;                     /* tests: virtual time (host_headless.c) */
extern int gp_home_on_change;              /* set by a host: the HOME is drawn only when its picture can differ (the console: an idle pass costs almost nothing) */
extern int gp_home_pass_delay_ms;          /* tests only (--home-pass-delay-ms): each pass of the HOME's loop takes this much longer, as on a slow console */
typedef struct { uint64_t passes, renders, extra_taps, responses, left_at_transition, titles, title_mismatch; double render_ms_sum, render_ms_max, pass_ms_max, resp_ms_sum, resp_ms_max, title_ms_sum, title_ms_max; } gp_home_stats;
extern int gp_home_check_titles;           /* tests only (--home-check-titles): every title-only picture is compared with a full picture of the same moment */
extern gp_home_stats gp_hs;                /* the HOME's loop, measured (the console's report) */

/* ---- ROM: the exact bytes, verified ---- */
typedef struct { uint8_t *data; size_t len; char content_sha256[65]; int system; } gp_rom;
/* NES: header_hex is the catalog's 16-byte iNES header for a headerless file ("" when the file has its own); the content is what follows
   the iNES header and trainer. SNES: the content is the cartridge image without a 512-byte copier header (a file whose size is 512 more
   than a multiple of 1,024), and only that content goes to the core. want: the content SHA-256 */
int gp_rom_load(const char *path, int system, const char *header_hex, const char *want_sha256, gp_rom *out, char *why, size_t whylen);
void gp_rom_free(gp_rom *r);

/* ---- the save library of one game ---- */
#define GP_SLOTS 4
typedef enum { GS_EMPTY, GS_OK, GS_INCOMPATIBLE, GS_INVALID } gp_state_status;
typedef struct { gp_state_status st; char created[32], platform[32], core_version[24], title[160], why[120], crc32[12]; uint64_t frames; size_t size; } gp_state_info;
typedef struct { char dir[1024], rom_sha[65], title[160], lock_path[1100]; void *lock, *dlock; int system; } gp_library;   /* system: set by the caller after gp_lib_open (GP_SYS_NES by default); dlock: the game folder's own lock (Linux) */
int gp_lib_open(gp_library *L, const char *saves_root, const char *rom_sha, const char *title, char *why, size_t whylen);   /* takes the game's locks (Linux: the game folder itself, then session.lock) */
void gp_lib_close(gp_library *L);
void gp_state_info_read(gp_library *L, const char *name, gp_state_info *out);   /* "slot1".."slot4", or GP_LEGACY */
int gp_state_write(gp_library *L, const char *name, const void *data, size_t len, uint64_t frames, char *why, size_t whylen);
int gp_state_read(gp_library *L, const char *name, uint8_t **data, size_t *len, char *why, size_t whylen);
int gp_platform_ok(const char *platform, int system);   /* a state written on that platform loads here (the same platform, or one proven identical for that system's core) */
int gp_sram_load(gp_library *L, uint8_t *dst, size_t len, char *why, size_t whylen);   /* 1 loaded, 0 none, -1 refused */
int gp_sram_save(gp_library *L, const void *src, size_t len, char *why, size_t whylen);
int gp_sram_set_aside(gp_library *L, char *name, size_t nlen, char *why, size_t whylen);   /* an unusable cart.sav, renamed and kept beside it */
#ifdef GP_CART_SYNC
/* the console's synced cartridge save (gp_session.c): cart.sav read and written as above, with the identity of the file read or written */
int gp_sram_load_id(gp_library *L, uint8_t *dst, size_t len, char *id, size_t idn, long long *gen, char *why, size_t whylen);   /* gen: the file's generation number, -1 the storage keeps none, -2 not read */
int gp_sram_save_id(gp_library *L, const void *src, size_t len, char *id, size_t idn, char *why, size_t whylen);
int gp_state_ident(gp_library *L, int slot, char *out, size_t n);   /* "slotN:<crc32>:<created>" from the slot's header alone (a bounded read); -1 none */
/* the protective copy of a synced cartridge save, beside cart.sav: cart-kept-<first 16 hex of its SHA-256>.sav (then -2 .. -99 where a
   name holds other bytes). A copy already holding exactly these bytes (a known name first) is used as it is; otherwise one is written
   under the player's own temporary name (cart-kept.tmp; a leftover of it is removed first), flushed, renamed without replacing anything
   and read back. cart.sav itself is never touched. 0 written, 1 already there (name: the copy), -1 not kept (why: write, size, readback
   or names) */
int gp_cart_keep(gp_library *L, const uint8_t *data, size_t len, const char *sha, const char *const *known, int nknown, char *name, size_t nn, char *why, size_t whyn);
extern int gp_fail_copy;   /* tests: 1 the copy's write fails, 2 the copy is one byte short, 3 the copy reads back other bytes */
#endif
int gp_any_slot(gp_library *L);   /* any manual slot file exists (usable or not) */
/* the earlier automatic continuation (continue.ccsstate, written by test versions before the four-slot model): never written, never
   loaded on its own, never deleted; the person may copy it into a slot they choose (the file itself stays) */
#define GP_LEGACY "continue"
int gp_legacy_copy(gp_library *L, int slot, char *why, size_t whylen);   /* 0 copied (the slot keeps the earlier save's time) */
/* which slot was last used (last-used.json): metadata naming a slot, never a save of its own. Written only after a successful load of a
   slot or a successful save to one; a failed or canceled action leaves it as it was */
typedef enum { LU_NONE, LU_OK, LU_CHANGED, LU_UNUSABLE, LU_DAMAGED } gp_last_status;
typedef struct { gp_last_status st; int slot; char at[32], how[8], why[160]; gp_state_info info; } gp_last;
void gp_last_read(gp_library *L, gp_last *out);   /* LU_OK only when the named slot loads and is still the state that was used */
int gp_last_write(gp_library *L, int slot, const char *how);   /* how: "load" or "save"; 0 ok */
/* the person's optional slot names (slot-names.json): a label of the slot, kept when the slot is saved over; never a part of a save */
#define GP_NAME_MAX 24   /* characters */
void gp_slot_name(gp_library *L, int slot, char *out, size_t n);   /* "" when the slot has no name */
int gp_slot_name_set(gp_library *L, int slot, const char *name);   /* "" removes it; 0 written */

/* ---- generic controllers (gp_pads.c): a DirectInput-style controller's raw state, the same on every host ---- */
#define GP_AXES 6
typedef struct { uint8_t btn[32]; int pov; int axis[GP_AXES]; } gp_raw;   /* pov: hundredths of a degree, -1 centered; axes X Y Z Rx Ry Rz, -1000..1000 */
/* an input code: 0..31 a button; 100..103 the D-pad hat (POV) up/right/down/left; 200 + 2 * axis + (0 negative, 1 positive) an axis direction */
#define GP_IN_POV 100
#define GP_IN_AXIS 200
#define GP_IN_ELEMS (32 + 4 + 2 * GP_AXES)
int gp_input_active(const gp_raw *r, int code);
void gp_raw_actions(const gp_raw *r, const int map[GA_COUNT], uint8_t act[GA_COUNT]);   /* the mapping; directions also from the hat and X/Y */
void gp_input_name(int code, char *out, size_t n);   /* "button 3", "D-pad up", "stick up", "axis Z+" */
void gp_map_default(int map[GA_COUNT]);
int gp_known_map(int vid, int pid, int map[GA_COUNT], const char **source);   /* 1: a controller that plays without setup (F17); source "verified" or "sdl-gamecontrollerdb" */
typedef struct { uint8_t armed[GP_IN_ELEMS]; } gp_learn;
void gp_learn_begin(gp_learn *l, const gp_raw *r);   /* what is held now is not armed: it counts only after a release */
int gp_learn_poll(gp_learn *l, const gp_raw *r);     /* the input newly pressed, else -1 */
int gp_pads_load(const char *path, const char *key, int map[GA_COUNT]);          /* 1 found (an entry saved before X, Y, L and R existed keeps map's own values for them) */
int gp_pads_save(const char *path, const char *key, const int map[GA_COUNT]);    /* 0 ok; other controllers' entries are kept */
void gp_keyboard_players(const int has[GP_PLAYERS], int *main_p, int *second_p);    /* has: a controller plays that player; second -1: off */
void gp_players_text(const char *ctl[GP_PLAYERS], char *out, size_t n);
/* who plays: n connected controllers in connection order; pick[p]: the controller chosen for player p (an index), GP_PICK_AUTO or
   GP_PICK_NONE (the keyboard only); with no choice, the first two in order (swapped on request), as before; who[i]: 0, 1 or -1 */
#define GP_PICK_AUTO -1
#define GP_PICK_NONE -2
void gp_assign_players(int n, const int pick[GP_PLAYERS], int swap, int *who);            /* ctl: each player's controller label or NULL */

/* ---- settings (player-settings.json; written by the Studio, read here) ---- */
typedef struct { char key[GP_PLAYERS][GA_COUNT][24]; int fullscreen, integer_scale, tv_aspect, win_w, win_h, swap_pads; char pad_maps[2048]; } gp_settings;
void gp_settings_default(gp_settings *s);
int gp_settings_load(gp_settings *s, const char *path);
int gp_settings_save_window(const char *path, int fullscreen, int win_w, int win_h);   /* the remembered display preference */

/* ---- game preferences: one record per exact game (game-settings/<ROM content SHA-256>.json) and the gameplay defaults
   (game-settings/defaults.json). Written by the Studio (Game Settings, Gameplay Defaults) and by the player's own Game Settings and
   HOME Settings. A record holds only what the person chose for that game: a field it lacks follows the default (Use Default), and
   false/Off is a choice of its own. One file per game, each replaced atomically, so the Studio and a player never overwrite each other's
   games. Picture choices inherit the Play on PC Settings; A/B swap inherits Off; rapid fire inherits the Gameplay Defaults. ---- */
#define GP_UNSET -1
enum { GP_SPEED_SLOW, GP_SPEED_MEDIUM, GP_SPEED_FAST };
typedef struct { int rapid[GP_PLAYERS][2]; int speed; } gp_defaults;                    /* rapid[p][0] A, [1] B: 0/1 */
typedef struct { int rapid[GP_PLAYERS][2]; int speed, swap_ab, tv_aspect, integer_scale; } gp_prefs;   /* GP_UNSET: Use Default */
typedef gp_prefs gp_effective;                                                          /* the same fields, every one resolved */
void gp_defaults_builtin(gp_defaults *d);                                  /* rapid fire off for both players, Medium */
int gp_defaults_load(const char *dir, gp_defaults *d);                     /* 0 read (or none: built-in); -1 unreadable (built-in kept) */
int gp_defaults_save(const char *dir, const gp_defaults *d);               /* 0 ok */
void gp_prefs_none(gp_prefs *p);
int gp_prefs_load(const char *dir, const char *sha, gp_prefs *p);          /* 0 read or none; -1 unreadable (nothing applied) */
int gp_prefs_save(const char *dir, const char *sha, const char *title, const char *version, const gp_prefs *p);   /* all Use Default: the record is removed */
void gp_resolve(const gp_defaults *d, const gp_prefs *p, const gp_settings *s, gp_effective *e);
int gp_rapid_half(int speed);   /* rapid fire: frames pressed, then as many released (Slow 5, Medium 3, Fast 2) */

/* ---- the session (gp_session.c): gp_run(session, host) is gp_open, gp_step until it returns 0, then gp_close. A host that cannot
   block (the browser) sets gp_coop and calls gp_step itself: one game frame per step while a game plays ---- */
extern int gp_coop;
enum { GPV_MENU, GPV_PLAY, GPV_HOLD, GPV_HOME, GPV_ENDED };
int gp_step(void);
int gp_close(void);
int gp_view(void);
void gp_redraw(void);   /* the open menu or message is drawn again at the next step */
#endif
