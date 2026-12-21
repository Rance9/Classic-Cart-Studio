/* gp_snes_rename.h: included first in every Supafaust source and in gp_snes.cpp (build_player.sh, -include). The player links FCEUmm
 * and Supafaust into one program; both export the libretro functions under the same names, so Supafaust's are renamed gp_snes_retro_*.
 * Nothing else changes: the vendored sources stay as published. */
#ifndef CCS_GP_SNES_RENAME_H
#define CCS_GP_SNES_RENAME_H
#define retro_set_environment gp_snes_retro_set_environment
#define retro_set_video_refresh gp_snes_retro_set_video_refresh
#define retro_set_audio_sample gp_snes_retro_set_audio_sample
#define retro_set_audio_sample_batch gp_snes_retro_set_audio_sample_batch
#define retro_set_input_poll gp_snes_retro_set_input_poll
#define retro_set_input_state gp_snes_retro_set_input_state
#define retro_init gp_snes_retro_init
#define retro_deinit gp_snes_retro_deinit
#define retro_api_version gp_snes_retro_api_version
#define retro_get_system_info gp_snes_retro_get_system_info
#define retro_get_system_av_info gp_snes_retro_get_system_av_info
#define retro_set_controller_port_device gp_snes_retro_set_controller_port_device
#define retro_reset gp_snes_retro_reset
#define retro_run gp_snes_retro_run
#define retro_serialize_size gp_snes_retro_serialize_size
#define retro_serialize gp_snes_retro_serialize
#define retro_unserialize gp_snes_retro_unserialize
#define retro_cheat_reset gp_snes_retro_cheat_reset
#define retro_cheat_set gp_snes_retro_cheat_set
#define retro_load_game gp_snes_retro_load_game
#define retro_load_game_special gp_snes_retro_load_game_special
#define retro_unload_game gp_snes_retro_unload_game
#define retro_get_region gp_snes_retro_get_region
#define retro_get_memory_data gp_snes_retro_get_memory_data
#define retro_get_memory_size gp_snes_retro_get_memory_size
#ifndef GIT_VERSION
#define GIT_VERSION ""   /* libretro.cpp appends it to the core's version name; upstream's build passes the git description */
#endif
#endif
