/* What the helper asks of Steam, behind one small interface: the Steamworks backend (backend_steam.cpp, built only with the Steamworks
 * SDK) and the test stand-in (backend_standin.c, never shipped). The helper's core (helper.c) speaks the protocol; a backend only answers.
 * Nothing here reads, writes or names a file of the game's saves.
 * Copyright (c) 2026 Rance9. MIT License (LICENSE). */
#ifndef CCS_STEAM_BACKEND_H
#define CCS_STEAM_BACKEND_H
#include <stdint.h>

#define BE_MAX_ACTIONS 16    /* the actions the host names in its hello (the NES actions and the menu) */
#define BE_MAX_PADS 8        /* controllers reported at once */
#define BE_MAX_ORIGINS 4     /* controls reported for one action */
#define BE_NAME_MAX 128      /* bytes of a display name, UTF-8 (cut at a character boundary) */

typedef struct {
  int confirmed;                 /* 1: Steam reports the account playing now */
  uint64_t steam_id;             /* the CURRENT player's SteamID64 (never the app owner's) */
  uint64_t owner_id;             /* the app owner's SteamID64 (Family Sharing can make it differ); reported for the record, never used for saves */
  char name[BE_NAME_MAX + 1];    /* the current player's Steam display name, shown only, never used to choose saves */
  const char *why;               /* when not confirmed: a short reason word from the list in PROTOCOL.md */
} be_identity_t;

typedef struct {
  uint64_t handle;                                   /* the controller's handle while it stays connected */
  const char *profile;                               /* steam-deck, xbox, playstation, switch-pro, generic */
  uint32_t bits;                                     /* the actions held now, bit i = the host's action i */
  int norigins[BE_MAX_ACTIONS];                      /* how many controls each action is bound to */
  const char *origins[BE_MAX_ACTIONS][BE_MAX_ORIGINS];   /* the bound controls, in the player's own control names */
} be_pad_t;

/* Start Steam for this app. app_id is the package's approved Steam App ID; the backend checks that Steam runs this game as that app.
 * actions: the host's action names. Returns 0 when Steam answers (identity can still be unconfirmed), else nonzero with *why set. */
int be_init(uint32_t app_id, const char *const *actions, int nactions, const char **why);
void be_frame(void);                         /* Steam's callbacks and input, once per loop */
void be_identity(be_identity_t *out);        /* who is playing now */
int be_logged_on(void);                      /* 1: connected to Steam's servers (not having this is not losing the account) */
int be_pads(be_pad_t *out, int max);         /* the connected controllers with their bindings and held actions */
void be_shutdown(void);
const char *be_kind(void);                   /* "steam" or "standin" */
/* Steam Input for this game, honestly: "starting" (its action set is being looked up), "ready" (the action set and every action resolve:
 * be_pads reports controllers), "unconfigured" (Steam has no configuration with these actions for this game: no controllers are
 * reported, the player reads controllers itself) or "unavailable" (Steam Input could not start) */
const char *be_input_state(void);
/* the stand-in only: a scripted fault the core acts on ('c' crash, 'g' a malformed line, 'h' stop answering), else 0 */
int be_fault(void);

#endif
