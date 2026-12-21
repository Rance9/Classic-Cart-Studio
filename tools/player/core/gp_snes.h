/* gp_snes.h: the SNES core (Beetle Supafaust, third_party/supafaust) as gp_emu.c uses it, from C. gp_snes.cpp calls the core's libretro
 * functions (renamed gp_snes_retro_*: gp_snes_rename.h) and turns any C++ exception the core raises into a refusal with its words, so a
 * game the core cannot take never ends the player. Include libretro.h first. */
#ifndef CCS_GP_SNES_H
#define CCS_GP_SNES_H
#include <stddef.h>
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
int gp_snes_init(retro_environment_t env, retro_video_refresh_t video, retro_audio_sample_t sample, retro_audio_sample_batch_t batch,
                 retro_input_poll_t poll, retro_input_state_t state);                /* 0 ok (once; the core stays ready) */
int gp_snes_load(const void *data, size_t len, char *why, size_t n);                /* the cartridge image without a copier header; 0 ok */
void gp_snes_ports(void);                                                            /* both ports: the standard controller */
void gp_snes_av(struct retro_system_av_info *av);
void gp_snes_unload(void);
int gp_snes_run(char *why, size_t n);                                               /* one frame; nonzero: the core stopped (why) */
size_t gp_snes_state_size(void);
int gp_snes_save_state(void *buf, size_t n);                                        /* 0 ok */
int gp_snes_load_state(const void *buf, size_t n);                                  /* 0 ok */
uint8_t *gp_snes_sram(size_t *len);
void gp_snes_reset(void);
const char *gp_snes_name(void);
/* the cartridge chip a game needs that the core does not run ("SPC7110", "ST010/ST011", "ST018", "DSP-3", "DSP-4", "OBC1",
   "Super Game Boy / BS-X"); NULL when the core runs everything the cartridge's header names */
const char *gp_snes_chip_unsupported(const uint8_t *rom, size_t len);
#ifdef __cplusplus
}
#endif
#endif
