/* THE TEST STAND-IN for Steam. It is not Steam and proves nothing about Steam: it plays back a script so the helper's protocol, the
 * host's account rules and the player's input path can be tested on a computer without the Steamworks SDK, a Steam client or an account.
 * It is built only as ccs-steam-helper-standin.exe, says "standin" in its hello, and a release host refuses it (only a test build accepts
 * it). It never ships.
 *
 * The script is the environment variable CCS_STEAM_STANDIN: entries separated by ';', each "<milliseconds after start> <what> ...":
 *   ident <steam id> <owner steam id> <name>   Steam reports this account playing (the name is the rest of the entry)
 *   noident <why>                              no account can be confirmed (why: one of PROTOCOL.md's words)
 *   logged 0|1                                 Steam's servers reachable or not
 *   pad <handle hex> <profile> [<action>=<control>[,<control>]]...   a controller connected, or its bindings changed
 *   unpad <handle hex>                         that controller disconnected
 *   press|release <handle hex> <action>        an action held or let go
 *   input <state>                              Steam Input's state: starting, ready (the default), unconfigured, unavailable; only
 *                                              ready reports controllers
 *   initfail <why>                             Steam does not start (time ignored)
 *   appid <number>                             the app Steam says is running (else the one asked for)
 *   crash | garbage | hang                     the helper ends at once / writes a malformed line / stops answering
 * Copyright (c) 2026 Rance9. MIT License (LICENSE). */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "backend.h"

#define MAXEV 256
typedef struct { DWORD at; char what[12]; char rest[400]; } ev_t;
static ev_t ev[MAXEV]; static int nev, next_ev;
static ULONGLONG t0;
static be_identity_t id; static int logged = 1, fault;
static be_pad_t pads[BE_MAX_PADS]; static int npads;
static char store[BE_MAX_PADS][BE_MAX_ACTIONS][BE_MAX_ORIGINS][24];   /* the bound control names, owned here */
static int nact; static const char *act[BE_MAX_ACTIONS];
static char why_buf[32]; static char input_state[16] = "ready";

static int action_index(const char *a) { for (int i = 0; i < nact; i++) if (!strcmp(act[i], a)) return i; return -1; }
static be_pad_t *pad_of(uint64_t h) { for (int i = 0; i < npads; i++) if (pads[i].handle == h) return &pads[i]; return NULL; }
static const char *keep_profile(const char *p) {
  static const char *known[] = {"steam-deck", "xbox", "playstation", "switch-pro", "generic", "not-a-profile"};
  for (unsigned i = 0; i < sizeof known / sizeof *known; i++) if (!strcmp(known[i], p)) return known[i]; return "generic";
}

static void load(void) {
  static wchar_t w[32768]; static char s[98304];
  DWORD n = GetEnvironmentVariableW(L"CCS_STEAM_STANDIN", w, 32768); if (!n || n >= 32768) return;
  if (!WideCharToMultiByte(CP_UTF8, 0, w, -1, s, sizeof s, NULL, NULL)) return;
  for (char *e = strtok(s, ";"); e && nev < MAXEV; e = strtok(NULL, ";")) {
    while (*e == ' ') e++; if (!*e) continue;
    ev_t *v = &ev[nev]; unsigned long at = strtoul(e, &e, 10); while (*e == ' ') e++;
    int k = 0; while (*e && *e != ' ' && k < 11) v->what[k++] = *e++; v->what[k] = 0; while (*e == ' ') e++;
    snprintf(v->rest, sizeof v->rest, "%s", e); v->at = (DWORD)at; nev++;
  }
}
static const char *first_of(const char *what) { for (int i = 0; i < nev; i++) if (!strcmp(ev[i].what, what)) return ev[i].rest; return NULL; }

int be_init(uint32_t app_id, const char *const *actions, int nactions, const char **why) {
  nact = nactions; for (int i = 0; i < nact; i++) act[i] = actions[i];
  load(); t0 = GetTickCount64();
  const char *f = first_of("initfail"); if (f) { snprintf(why_buf, sizeof why_buf, "%s", f); *why = why_buf; return 1; }
  const char *a = first_of("appid"); if (a && strtoul(a, NULL, 10) != app_id) { *why = "wrong-app"; return 1; }
  id.confirmed = 0; id.why = "starting"; return 0;
}
static void apply(ev_t *v) {
  char *r = v->rest;
  if (!strcmp(v->what, "ident")) {
    char *e; id.steam_id = _strtoui64(r, &e, 10); id.owner_id = _strtoui64(e, &e, 10); while (*e == ' ') e++;
    snprintf(id.name, sizeof id.name, "%s", e); id.confirmed = 1; id.why = NULL;
  } else if (!strcmp(v->what, "noident")) { snprintf(why_buf, sizeof why_buf, "%s", r); id.confirmed = 0; id.why = why_buf; id.steam_id = 0; }
  else if (!strcmp(v->what, "logged")) logged = atoi(r) != 0;
  else if (!strcmp(v->what, "input")) { if (!strcmp(r, "starting") || !strcmp(r, "ready") || !strcmp(r, "unconfigured") || !strcmp(r, "unavailable")) snprintf(input_state, sizeof input_state, "%s", r); }
  else if (!strcmp(v->what, "crash")) fault = 'c';
  else if (!strcmp(v->what, "garbage")) fault = 'g';
  else if (!strcmp(v->what, "hang")) fault = 'h';
  else if (!strcmp(v->what, "pad")) {
    char *e; uint64_t h = _strtoui64(r, &e, 16); while (*e == ' ') e++;
    char prof[24] = {0}; int k = 0; while (*e && *e != ' ' && k < 23) prof[k++] = *e++; while (*e == ' ') e++;
    be_pad_t *p = pad_of(h); if (!p) { if (npads == BE_MAX_PADS) return; p = &pads[npads++]; memset(p, 0, sizeof *p); p->handle = h; }
    int slot = (int)(p - pads); p->profile = keep_profile(prof);
    for (int i = 0; i < nact; i++) p->norigins[i] = 0;
    while (*e) {   /* action=control,control */
      char item[160]; k = 0; while (*e && *e != ' ' && k < 159) item[k++] = *e++; item[k] = 0; while (*e == ' ') e++;
      char *eq = strchr(item, '='); if (!eq) continue; *eq = 0; int ai = action_index(item); if (ai < 0) continue;
      for (char *c = strtok(eq + 1, ","); c && p->norigins[ai] < BE_MAX_ORIGINS; c = strtok(NULL, ",")) {
        char *dst = store[slot][ai][p->norigins[ai]]; snprintf(dst, 24, "%s", c); p->origins[ai][p->norigins[ai]++] = dst;
      }
    }
  } else if (!strcmp(v->what, "unpad")) {
    uint64_t h = _strtoui64(r, NULL, 16);
    for (int i = 0; i < npads; i++) if (pads[i].handle == h) {
      for (int j = i; j < npads - 1; j++) { pads[j] = pads[j + 1]; memcpy(store[j], store[j + 1], sizeof store[j]);
        for (int a = 0; a < nact; a++) for (int o = 0; o < pads[j].norigins[a]; o++) pads[j].origins[a][o] = store[j][a][o]; }
      npads--; break;
    }
  } else if (!strcmp(v->what, "press") || !strcmp(v->what, "release")) {
    char *e; uint64_t h = _strtoui64(r, &e, 16); while (*e == ' ') e++; be_pad_t *p = pad_of(h); int ai = action_index(e); if (!p || ai < 0) return;
    if (v->what[0] == 'p') p->bits |= 1u << ai; else p->bits &= ~(1u << ai);
  }
}
void be_frame(void) { DWORD now = (DWORD)(GetTickCount64() - t0); while (next_ev < nev && ev[next_ev].at <= now) apply(&ev[next_ev++]); }
void be_identity(be_identity_t *out) { *out = id; }
int be_logged_on(void) { return logged; }
const char *be_input_state(void) { return input_state; }
int be_pads(be_pad_t *out, int max) { if (strcmp(input_state, "ready")) return 0; int n = npads < max ? npads : max; memcpy(out, pads, sizeof(be_pad_t) * (size_t)n); return n; }
void be_shutdown(void) {}
const char *be_kind(void) { return "standin"; }
int be_fault(void) { int f = fault; fault = 0; return f; }
