/* The Steamworks backend: the only code in Classic Cart Studio that uses the Steamworks SDK. It is compiled only when the person building
 * supplies the SDK (build.sh, STEAMWORKS_SDK); no SDK file is part of this repository. It uses the SDK's flat (C) interface, whose
 * functions have plain C signatures, so the helper can be built with the project's own toolchain.
 *   - Identity: the account Steam is running this game for now (ISteamUser GetSteamID), never the app owner (ISteamApps GetAppOwner,
 *     reported only so the host can tell them apart). Offline mode keeps the account: not being logged on (BLoggedOn false) is reported
 *     separately and never makes the account unconfirmed.
 *   - The App ID: Steam must be running this game as the package's own App ID; any other app is refused.
 *   - Controllers: Steam Input with the game's own configuration, which Steam supplies: when the game's Steam Input setting is "Custom
 *     Configuration (Bundled with game)", Steam loads the Action Manifest from the game's depot by itself (the app's build writes one only
 *     from configurations exported for this game). This backend loads no file. It looks up the action set "ccs_play" and every action each
 *     frame until all resolve: only then is Steam Input "ready" and are controllers reported (each one's type, the controls each action is
 *     bound to now, GetDigitalActionOrigins, so a remap changes them, and the actions held, GetDigitalActionData). Until then it is
 *     "starting" and, after a few seconds without them, "unconfigured" (still looked up, once a second): the player then reads controllers
 *     itself. No configuration of another game is used or assumed.
 * No save file is read, written or named here.
 * Copyright (c) 2026 Rance9. MIT License (LICENSE). */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <string.h>
#include <stdio.h>
#include "steam/steam_api_flat.h"
extern "C" {
#include "backend.h"
}

static ISteamInput *input; static InputActionSetHandle_t set;
static InputDigitalActionHandle_t act[BE_MAX_ACTIONS]; static int nact; static bool up;
static const char *action_name[BE_MAX_ACTIONS];
static bool resolved; static ULONGLONG input_t0, next_lookup;
#define INPUT_WAIT_MS 5000   /* how long "starting" lasts before the action set counts as not configured */
static InputHandle_t handles[STEAM_INPUT_MAX_COUNT];

/* the controls each Steam Input origin is, in the player's own control names (by position: face-south is the bottom face button) */
struct origin_name { EInputActionOrigin o; const char *name; };
#define O(x, n) {k_EInputActionOrigin_##x, n}
static const origin_name ORIGINS[] = {
  O(SteamDeck_A, "face-south"), O(SteamDeck_B, "face-east"), O(SteamDeck_X, "face-west"), O(SteamDeck_Y, "face-north"),
  O(SteamDeck_L1, "l1"), O(SteamDeck_R1, "r1"), O(SteamDeck_L2, "l2"), O(SteamDeck_R2, "r2"), O(SteamDeck_L2_SoftPull, "l2"), O(SteamDeck_R2_SoftPull, "r2"),
  O(SteamDeck_L3, "l3"), O(SteamDeck_R3, "r3"), O(SteamDeck_L4, "l4"), O(SteamDeck_R4, "r4"), O(SteamDeck_L5, "l5"), O(SteamDeck_R5, "r5"),
  O(SteamDeck_Menu, "menu"), O(SteamDeck_View, "view"),
  O(SteamDeck_DPad_North, "dpad-up"), O(SteamDeck_DPad_South, "dpad-down"), O(SteamDeck_DPad_West, "dpad-left"), O(SteamDeck_DPad_East, "dpad-right"), O(SteamDeck_DPad_Move, "dpad"),
  O(SteamDeck_LeftStick_Move, "lstick"), O(SteamDeck_LeftStick_Touch, "lstick"),
  O(SteamDeck_LeftStick_DPadNorth, "lstick-up"), O(SteamDeck_LeftStick_DPadSouth, "lstick-down"), O(SteamDeck_LeftStick_DPadWest, "lstick-left"), O(SteamDeck_LeftStick_DPadEast, "lstick-right"),
  O(SteamDeck_RightStick_Move, "rstick"), O(SteamDeck_RightStick_Touch, "rstick"),
  O(SteamDeck_RightStick_DPadNorth, "rstick-up"), O(SteamDeck_RightStick_DPadSouth, "rstick-down"), O(SteamDeck_RightStick_DPadWest, "rstick-left"), O(SteamDeck_RightStick_DPadEast, "rstick-right"),
  O(SteamDeck_LeftPad_Touch, "ltrack"), O(SteamDeck_LeftPad_Swipe, "ltrack"), O(SteamDeck_LeftPad_Click, "ltrack"),
  O(SteamDeck_LeftPad_DPadNorth, "ltrack"), O(SteamDeck_LeftPad_DPadSouth, "ltrack"), O(SteamDeck_LeftPad_DPadWest, "ltrack"), O(SteamDeck_LeftPad_DPadEast, "ltrack"),
  O(SteamDeck_RightPad_Touch, "rtrack"), O(SteamDeck_RightPad_Swipe, "rtrack"), O(SteamDeck_RightPad_Click, "rtrack"),
  O(SteamDeck_RightPad_DPadNorth, "rtrack"), O(SteamDeck_RightPad_DPadSouth, "rtrack"), O(SteamDeck_RightPad_DPadWest, "rtrack"), O(SteamDeck_RightPad_DPadEast, "rtrack"),

  O(XBoxOne_A, "face-south"), O(XBoxOne_B, "face-east"), O(XBoxOne_X, "face-west"), O(XBoxOne_Y, "face-north"),
  O(XBoxOne_LeftBumper, "l1"), O(XBoxOne_RightBumper, "r1"), O(XBoxOne_LeftTrigger_Pull, "l2"), O(XBoxOne_LeftTrigger_Click, "l2"),
  O(XBoxOne_RightTrigger_Pull, "r2"), O(XBoxOne_RightTrigger_Click, "r2"), O(XBoxOne_LeftStick_Click, "l3"), O(XBoxOne_RightStick_Click, "r3"),
  O(XBoxOne_Menu, "menu"), O(XBoxOne_View, "view"),
  O(XBoxOne_DPad_North, "dpad-up"), O(XBoxOne_DPad_South, "dpad-down"), O(XBoxOne_DPad_West, "dpad-left"), O(XBoxOne_DPad_East, "dpad-right"), O(XBoxOne_DPad_Move, "dpad"),
  O(XBoxOne_LeftStick_Move, "lstick"), O(XBoxOne_LeftStick_DPadNorth, "lstick-up"), O(XBoxOne_LeftStick_DPadSouth, "lstick-down"), O(XBoxOne_LeftStick_DPadWest, "lstick-left"), O(XBoxOne_LeftStick_DPadEast, "lstick-right"),
  O(XBoxOne_RightStick_Move, "rstick"), O(XBoxOne_RightStick_DPadNorth, "rstick-up"), O(XBoxOne_RightStick_DPadSouth, "rstick-down"), O(XBoxOne_RightStick_DPadWest, "rstick-left"), O(XBoxOne_RightStick_DPadEast, "rstick-right"),
  O(XBoxOne_LeftGrip_Upper, "l4"), O(XBoxOne_RightGrip_Upper, "r4"), O(XBoxOne_LeftGrip_Lower, "l5"), O(XBoxOne_RightGrip_Lower, "r5"),

  O(XBox360_A, "face-south"), O(XBox360_B, "face-east"), O(XBox360_X, "face-west"), O(XBox360_Y, "face-north"),
  O(XBox360_LeftBumper, "l1"), O(XBox360_RightBumper, "r1"), O(XBox360_LeftTrigger_Pull, "l2"), O(XBox360_LeftTrigger_Click, "l2"),
  O(XBox360_RightTrigger_Pull, "r2"), O(XBox360_RightTrigger_Click, "r2"), O(XBox360_LeftStick_Click, "l3"), O(XBox360_RightStick_Click, "r3"),
  O(XBox360_Start, "menu"), O(XBox360_Back, "view"),
  O(XBox360_DPad_North, "dpad-up"), O(XBox360_DPad_South, "dpad-down"), O(XBox360_DPad_West, "dpad-left"), O(XBox360_DPad_East, "dpad-right"), O(XBox360_DPad_Move, "dpad"),
  O(XBox360_LeftStick_Move, "lstick"), O(XBox360_LeftStick_DPadNorth, "lstick-up"), O(XBox360_LeftStick_DPadSouth, "lstick-down"), O(XBox360_LeftStick_DPadWest, "lstick-left"), O(XBox360_LeftStick_DPadEast, "lstick-right"),
  O(XBox360_RightStick_Move, "rstick"),

  O(PS4_X, "face-south"), O(PS4_Circle, "face-east"), O(PS4_Square, "face-west"), O(PS4_Triangle, "face-north"),
  O(PS4_LeftBumper, "l1"), O(PS4_RightBumper, "r1"), O(PS4_LeftTrigger_Pull, "l2"), O(PS4_LeftTrigger_Click, "l2"),
  O(PS4_RightTrigger_Pull, "r2"), O(PS4_RightTrigger_Click, "r2"), O(PS4_LeftStick_Click, "l3"), O(PS4_RightStick_Click, "r3"),
  O(PS4_Options, "menu"), O(PS4_Share, "view"), O(PS4_CenterPad_Touch, "touchpad"), O(PS4_CenterPad_Click, "touchpad"), O(PS4_CenterPad_Swipe, "touchpad"),
  O(PS4_DPad_North, "dpad-up"), O(PS4_DPad_South, "dpad-down"), O(PS4_DPad_West, "dpad-left"), O(PS4_DPad_East, "dpad-right"), O(PS4_DPad_Move, "dpad"),
  O(PS4_LeftStick_Move, "lstick"), O(PS4_LeftStick_DPadNorth, "lstick-up"), O(PS4_LeftStick_DPadSouth, "lstick-down"), O(PS4_LeftStick_DPadWest, "lstick-left"), O(PS4_LeftStick_DPadEast, "lstick-right"),
  O(PS4_RightStick_Move, "rstick"),

  O(PS5_X, "face-south"), O(PS5_Circle, "face-east"), O(PS5_Square, "face-west"), O(PS5_Triangle, "face-north"),
  O(PS5_LeftBumper, "l1"), O(PS5_RightBumper, "r1"), O(PS5_LeftTrigger_Pull, "l2"), O(PS5_LeftTrigger_Click, "l2"),
  O(PS5_RightTrigger_Pull, "r2"), O(PS5_RightTrigger_Click, "r2"), O(PS5_LeftStick_Click, "l3"), O(PS5_RightStick_Click, "r3"),
  O(PS5_Option, "menu"), O(PS5_Create, "view"), O(PS5_CenterPad_Touch, "touchpad"), O(PS5_CenterPad_Click, "touchpad"), O(PS5_CenterPad_Swipe, "touchpad"),
  O(PS5_DPad_North, "dpad-up"), O(PS5_DPad_South, "dpad-down"), O(PS5_DPad_West, "dpad-left"), O(PS5_DPad_East, "dpad-right"), O(PS5_DPad_Move, "dpad"),
  O(PS5_LeftStick_Move, "lstick"), O(PS5_LeftStick_DPadNorth, "lstick-up"), O(PS5_LeftStick_DPadSouth, "lstick-down"), O(PS5_LeftStick_DPadWest, "lstick-left"), O(PS5_LeftStick_DPadEast, "lstick-right"),
  O(PS5_RightStick_Move, "rstick"), O(PS5_LeftGrip, "l4"), O(PS5_RightGrip, "r4"),

  O(Switch_A, "face-east"), O(Switch_B, "face-south"), O(Switch_X, "face-north"), O(Switch_Y, "face-west"),
  O(Switch_LeftBumper, "l1"), O(Switch_RightBumper, "r1"), O(Switch_LeftTrigger_Pull, "l2"), O(Switch_LeftTrigger_Click, "l2"),
  O(Switch_RightTrigger_Pull, "r2"), O(Switch_RightTrigger_Click, "r2"), O(Switch_LeftStick_Click, "l3"), O(Switch_RightStick_Click, "r3"),
  O(Switch_Plus, "menu"), O(Switch_Minus, "view"),
  O(Switch_DPad_North, "dpad-up"), O(Switch_DPad_South, "dpad-down"), O(Switch_DPad_West, "dpad-left"), O(Switch_DPad_East, "dpad-right"), O(Switch_DPad_Move, "dpad"),
  O(Switch_LeftStick_Move, "lstick"), O(Switch_LeftStick_DPadNorth, "lstick-up"), O(Switch_LeftStick_DPadSouth, "lstick-down"), O(Switch_LeftStick_DPadWest, "lstick-left"), O(Switch_LeftStick_DPadEast, "lstick-right"),
  O(Switch_RightStick_Move, "rstick"), O(Switch_LeftGrip_Upper, "l4"), O(Switch_RightGrip_Upper, "r4"), O(Switch_LeftGrip_Lower, "l5"), O(Switch_RightGrip_Lower, "r5"),

  O(SteamController_A, "face-south"), O(SteamController_B, "face-east"), O(SteamController_X, "face-west"), O(SteamController_Y, "face-north"),
  O(SteamController_LeftBumper, "l1"), O(SteamController_RightBumper, "r1"), O(SteamController_LeftTrigger_Pull, "l2"), O(SteamController_LeftTrigger_Click, "l2"),
  O(SteamController_RightTrigger_Pull, "r2"), O(SteamController_RightTrigger_Click, "r2"), O(SteamController_LeftStick_Click, "l3"),
  O(SteamController_Start, "menu"), O(SteamController_Back, "view"), O(SteamController_LeftGrip, "l4"), O(SteamController_RightGrip, "r4"),
  O(SteamController_LeftStick_Move, "lstick"), O(SteamController_LeftStick_DPadNorth, "lstick-up"), O(SteamController_LeftStick_DPadSouth, "lstick-down"),
  O(SteamController_LeftStick_DPadWest, "lstick-left"), O(SteamController_LeftStick_DPadEast, "lstick-right"),
  O(SteamController_LeftPad_Touch, "ltrack"), O(SteamController_LeftPad_Click, "ltrack"), O(SteamController_LeftPad_DPadNorth, "ltrack"), O(SteamController_LeftPad_DPadSouth, "ltrack"),
  O(SteamController_LeftPad_DPadWest, "ltrack"), O(SteamController_LeftPad_DPadEast, "ltrack"),
  O(SteamController_RightPad_Touch, "rtrack"), O(SteamController_RightPad_Click, "rtrack"),
};
static const char *origin_name_of(EInputActionOrigin o) {
  for (const origin_name &x : ORIGINS) if (x.o == o) return x.name; return "unknown";   /* a control without a name here: drawn as unknown, input still works */
}
static const char *profile_of(ESteamInputType t) {
  switch (t) {
    case k_ESteamInputType_SteamDeckController: return "steam-deck";
    case k_ESteamInputType_XBox360Controller: case k_ESteamInputType_XBoxOneController: return "xbox";
    case k_ESteamInputType_PS3Controller: case k_ESteamInputType_PS4Controller: case k_ESteamInputType_PS5Controller: return "playstation";
    case k_ESteamInputType_SwitchProController: case k_ESteamInputType_SwitchJoyConPair: case k_ESteamInputType_SwitchJoyConSingle: return "switch-pro";
    default: return "generic";
  }
}
extern "C" int be_init(uint32_t app_id, const char *const *actions, int nactions, const char **why) {
  SteamErrMsg err; ESteamAPIInitResult r = SteamAPI_InitFlat(&err);
  if (r != k_ESteamAPIInitResult_OK) { *why = r == k_ESteamAPIInitResult_NoSteamClient ? "no-steam" : r == k_ESteamAPIInitResult_VersionMismatch ? "steam-version" : "not-from-steam"; return 1; }
  up = true;
  if (SteamAPI_ISteamUtils_GetAppID(SteamAPI_SteamUtils()) != app_id) { *why = "wrong-app"; return 1; }   /* another app's account and Cloud are never used */
  input = SteamAPI_SteamInput();
  if (input && SteamAPI_ISteamInput_Init(input, true)) { nact = nactions; for (int i = 0; i < nact; i++) action_name[i] = actions[i]; input_t0 = GetTickCount64(); }
  else input = NULL;   /* no Steam Input: "unavailable", the player reads controllers itself */
  return 0;
}
/* the action set and every action, looked up until all resolve (a handle of 0 is one Steam does not know for this game): every frame while
 * "starting", then once a second. Nothing is reported as Steam Input before they all resolve. */
static void lookup(void) {
  if (!input || resolved) return;
  ULONGLONG now = GetTickCount64(); if (now < next_lookup) return;
  next_lookup = now - input_t0 < INPUT_WAIT_MS ? now : now + 1000;
  InputActionSetHandle_t s = SteamAPI_ISteamInput_GetActionSetHandle(input, "ccs_play"); if (!s) return;
  InputDigitalActionHandle_t h[BE_MAX_ACTIONS];
  for (int i = 0; i < nact; i++) { h[i] = SteamAPI_ISteamInput_GetDigitalActionHandle(input, action_name[i]); if (!h[i]) return; }
  set = s; for (int i = 0; i < nact; i++) act[i] = h[i]; resolved = true;
}
extern "C" void be_frame(void) { if (!up) return; SteamAPI_RunCallbacks(); if (input) { SteamAPI_ISteamInput_RunFrame(input, false); lookup(); } }
extern "C" const char *be_input_state(void) {
  if (!input) return "unavailable";
  if (resolved) return "ready";
  return GetTickCount64() - input_t0 < INPUT_WAIT_MS ? "starting" : "unconfigured";
}
extern "C" void be_identity(be_identity_t *out) {
  memset(out, 0, sizeof *out);
  if (!up || !SteamAPI_IsSteamRunning()) { out->why = "steam-closed"; return; }
  ISteamUser *u = SteamAPI_SteamUser(); uint64_steamid id = u ? SteamAPI_ISteamUser_GetSteamID(u) : 0;
  /* an individual account in the public universe (SteamID64 universe 1, type 1) with an account number */
  if (!id || (id >> 56) != 1 || ((id >> 52) & 0xF) != 1 || (id & 0xFFFFFFFFull) == 0) { out->why = "no-account"; return; }
  out->confirmed = 1; out->steam_id = id;
  ISteamApps *a = SteamAPI_SteamApps(); out->owner_id = a ? SteamAPI_ISteamApps_GetAppOwner(a) : 0;
  ISteamFriends *f = SteamAPI_SteamFriends(); const char *n = f ? SteamAPI_ISteamFriends_GetPersonaName(f) : "";
  size_t k = 0; if (n) { size_t len = strlen(n); if (len > BE_NAME_MAX) { len = BE_NAME_MAX; while (len && ((unsigned char)n[len] & 0xC0) == 0x80) len--; } memcpy(out->name, n, len); k = len; }
  out->name[k] = 0;
}
extern "C" int be_logged_on(void) { ISteamUser *u = up ? SteamAPI_SteamUser() : NULL; return u && SteamAPI_ISteamUser_BLoggedOn(u) ? 1 : 0; }
extern "C" int be_pads(be_pad_t *out, int max) {   /* only once Steam Input is ready for this game's actions */
  if (!input || !resolved) return 0;
  int n = SteamAPI_ISteamInput_GetConnectedControllers(input, handles); if (n > max) n = max;
  for (int i = 0; i < n; i++) {
    be_pad_t *p = &out[i]; memset(p, 0, sizeof *p); p->handle = handles[i];
    p->profile = profile_of(SteamAPI_ISteamInput_GetInputTypeForHandle(input, handles[i]));
    SteamAPI_ISteamInput_ActivateActionSet(input, handles[i], set);
    for (int a = 0; a < nact && a < BE_MAX_ACTIONS; a++) {
      InputDigitalActionData_t d = SteamAPI_ISteamInput_GetDigitalActionData(input, handles[i], act[a]);
      if (d.bActive && d.bState) p->bits |= 1u << a;
      EInputActionOrigin o[STEAM_INPUT_MAX_ORIGINS]; int k = SteamAPI_ISteamInput_GetDigitalActionOrigins(input, handles[i], set, act[a], o);
      for (int j = 0; j < k && p->norigins[a] < BE_MAX_ORIGINS; j++) p->origins[a][p->norigins[a]++] = origin_name_of(o[j]);
    }
  }
  return n;
}
extern "C" void be_shutdown(void) { if (!up) return; if (input) SteamAPI_ISteamInput_Shutdown(input); SteamAPI_Shutdown(); up = false; input = NULL; }
extern "C" const char *be_kind(void) { return "steam"; }
extern "C" int be_fault(void) { return 0; }
