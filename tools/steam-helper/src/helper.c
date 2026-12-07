/* ccs-steam-helper: the small helper a Steam edition of a Classic Cart Studio game app starts beside its player. Only this program talks
 * to Steam; the game player, its core, the ROM and the page never contain or load Steamworks. It tells the host who is playing (the
 * current Steam account, never the app owner), whether Steam's servers are reachable, and the controllers Steam Input sees: their type,
 * the controls each action is bound to now (remaps included) and the actions held. It reads, writes, moves and names no save file and
 * hands the host no path.
 *
 * Protocol ccs-steam-helper/1 (PROTOCOL.md): one JSON object per line over this program's standard input and output, which are pipes
 * only its parent holds (no named pipe, port or file another program could open). The parent's hello comes first: protocol version,
 * a fresh instance nonce, the package's Steam App ID, the parent's process ID and the action names. The helper checks that the named
 * process really is its parent, then answers; every line it writes carries the nonce and a sequence number. It ends when its input
 * closes, when the parent says bye, when the parent process ends, or at the first line it does not accept, so it never outlives the game.
 * Built as a Windows (GUI-subsystem) program: no console window appears.
 * Copyright (c) 2026 Rance9. MIT License (LICENSE). */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <tlhelp32.h>
#include <mmsystem.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#include "backend.h"

#define PROTO 1
#define LINE_MAX_IN 4096          /* the longest line the host may send */
#define HELLO_WAIT_MS 5000        /* the host's hello must arrive this soon */
#define LOOP_MS 2                 /* input is read this often */
#define IDENT_MS 100              /* identity and connectivity are checked this often */

static HANDLE hin, hout, parent;
static char nonce[33];
static uint64_t seq;

/* ---- the host's lines: read by one thread, handed to the loop one at a time ---- */
static CRITICAL_SECTION qlock;
static char *queue[64]; static int qhead, qcount;
static volatile LONG in_closed, in_bad;

static DWORD WINAPI reader(LPVOID unused) {
  (void)unused; static char buf[LINE_MAX_IN + 2]; int len = 0; char chunk[1024]; DWORD got;
  for (;;) {
    if (!ReadFile(hin, chunk, sizeof chunk, &got, NULL) || got == 0) { InterlockedExchange(&in_closed, 1); return 0; }
    for (DWORD i = 0; i < got; i++) {
      char c = chunk[i];
      if (c == '\n') {
        if (len && buf[len - 1] == '\r') len--;
        buf[len] = 0; char *line = (char *)malloc((size_t)len + 1); if (!line) { InterlockedExchange(&in_bad, 1); return 0; }
        memcpy(line, buf, (size_t)len + 1); len = 0;
        EnterCriticalSection(&qlock);
        if (qcount == 64) { LeaveCriticalSection(&qlock); free(line); InterlockedExchange(&in_bad, 1); return 0; }   /* the host floods: refused */
        queue[(qhead + qcount++) % 64] = line; LeaveCriticalSection(&qlock);
      } else {
        if (len >= LINE_MAX_IN) { InterlockedExchange(&in_bad, 1); return 0; }   /* a line longer than the protocol allows */
        buf[len++] = c;
      }
    }
  }
}
static char *next_line(void) {
  char *l = NULL; EnterCriticalSection(&qlock); if (qcount) { l = queue[qhead]; qhead = (qhead + 1) % 64; qcount--; } LeaveCriticalSection(&qlock); return l;
}

/* ---- writing: one line at a time; a parent that stopped reading ends the helper ---- */
static void put(const char *s) {
  size_t n = strlen(s); DWORD w;
  while (n) { if (!WriteFile(hout, s, (DWORD)n, &w, NULL) || !w) ExitProcess(0); s += w; n -= w; }
}
/* a JSON string: quotes, backslashes and control characters escaped; bytes from 0x80 are kept (UTF-8) */
static void jstr(char *out, size_t cap, const char *s) {
  size_t o = 0; if (cap < 3) { if (cap) out[0] = 0; return; }
  out[o++] = '"';
  for (; *s && o + 8 < cap; s++) {
    unsigned char c = (unsigned char)*s;
    if (c == '"' || c == '\\') { out[o++] = '\\'; out[o++] = (char)c; }
    else if (c < 0x20 || c == 0x7f) { o += (size_t)snprintf(out + o, cap - o, "\\u%04x", c); }
    else out[o++] = (char)c;
  }
  out[o++] = '"'; out[o] = 0;
}
static void send_msg(const char *type, const char *body) {   /* body: further members, already JSON, or "" */
  char line[8192];
  snprintf(line, sizeof line, "{\"t\":\"%s\",\"n\":\"%s\",\"q\":%llu%s%s}\n", type, nonce, (unsigned long long)seq++, body[0] ? "," : "", body);
  put(line);
}

/* ---- the host's hello: one flat object, strictly the protocol's shape ---- */
typedef struct { char key[16]; int kind; char str[64]; uint64_t num; int nitems; char items[BE_MAX_ACTIONS][16]; } member_t;   /* kind 1 string, 2 number, 3 array */
static int parse(const char *s, member_t *m, int max) {   /* no spaces, no escapes, printable ASCII only: what the host writes */
  int n = 0; if (*s++ != '{') return -1;
  if (*s == '}') return s[1] ? -1 : 0;
  for (;;) {
    if (n == max || *s++ != '"') return -1;
    int k = 0; while (*s && *s != '"') { if (k == 15 || !((*s >= 'a' && *s <= 'z') || *s == '_')) return -1; m[n].key[k++] = *s++; }
    if (*s++ != '"' || *s++ != ':') return -1; m[n].key[k] = 0;
    if (*s == '"') {
      s++; int j = 0; while (*s && *s != '"') { if (j == 63 || *s < 0x20 || *s > 0x7e || *s == '\\') return -1; m[n].str[j++] = *s++; }
      if (*s++ != '"') return -1; m[n].str[j] = 0; m[n].kind = 1;
    } else if (*s >= '0' && *s <= '9') {
      uint64_t v = 0; int d = 0; while (*s >= '0' && *s <= '9') { if (++d > 15) return -1; v = v * 10 + (uint64_t)(*s++ - '0'); }
      m[n].num = v; m[n].kind = 2;
    } else if (*s == '[') {
      s++; m[n].nitems = 0; m[n].kind = 3;
      if (*s == ']') s++;
      else for (;;) {
        if (m[n].nitems == BE_MAX_ACTIONS || *s++ != '"') return -1;
        int j = 0; char *it = m[n].items[m[n].nitems]; while (*s && *s != '"') { if (j == 15 || *s < 'a' || *s > 'z') return -1; it[j++] = *s++; }
        if (*s++ != '"' || j == 0) return -1; it[j] = 0; m[n].nitems++;
        if (*s == ',') { s++; continue; } if (*s++ != ']') return -1; break;
      }
    } else return -1;
    n++;
    if (*s == ',') { s++; continue; }
    if (*s++ != '}' || *s) return -1;
    return n;
  }
}
static const member_t *field(const member_t *m, int n, const char *key, int kind) {
  for (int i = 0; i < n; i++) if (!strcmp(m[i].key, key)) return m[i].kind == kind ? &m[i] : NULL; return NULL;
}

/* the process that started this one: its ID, and that it was created before this process (a reused ID is not the parent) */
static int is_parent(DWORD pid) {
  DWORD me = GetCurrentProcessId(), mine = 0; HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0); PROCESSENTRY32 pe; pe.dwSize = sizeof pe;
  if (snap == INVALID_HANDLE_VALUE) return 0;
  for (BOOL ok = Process32First(snap, &pe); ok; ok = Process32Next(snap, &pe)) if (pe.th32ProcessID == me) { mine = pe.th32ParentProcessID; break; }
  CloseHandle(snap); if (!mine || mine != pid) return 0;
  parent = OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid); if (!parent) return 0;
  FILETIME pc, me_c, x1, x2, x3; if (!GetProcessTimes(parent, &pc, &x1, &x2, &x3) || !GetProcessTimes(GetCurrentProcess(), &me_c, &x1, &x2, &x3)) return 0;
  return CompareFileTime(&pc, &me_c) <= 0;
}

static void fail(const char *why, int code) {
  char b[128], w[64]; jstr(w, sizeof w, why); snprintf(b, sizeof b, "\"state\":\"error\",\"why\":%s", w);
  if (nonce[0]) send_msg("health", b); be_shutdown(); ExitProcess((UINT)code);
}

/* ---- what was last reported, so only changes are sent ---- */
static be_identity_t last_id; static int id_sent, last_logged = -1;
static be_pad_t last_pads[BE_MAX_PADS]; static int last_npads = -1; static uint64_t active;
static int nact; static char actions[BE_MAX_ACTIONS][16];

static void report_identity(void) {
  be_identity_t id; memset(&id, 0, sizeof id); be_identity(&id);
  if (id_sent && id.confirmed == last_id.confirmed && id.steam_id == last_id.steam_id && id.owner_id == last_id.owner_id && !strcmp(id.name, last_id.name)
      && (id.confirmed || (id.why && last_id.why && !strcmp(id.why, last_id.why)))) return;
  char b[512], nm[BE_NAME_MAX * 6 + 4];
  if (id.confirmed) { jstr(nm, sizeof nm, id.name); snprintf(b, sizeof b, "\"state\":\"confirmed\",\"steam_id\":\"%llu\",\"owner_steam_id\":\"%llu\",\"name\":%s", (unsigned long long)id.steam_id, (unsigned long long)id.owner_id, nm); }
  else { char w[64]; jstr(w, sizeof w, id.why ? id.why : "unknown"); snprintf(b, sizeof b, "\"state\":\"unavailable\",\"why\":%s", w); }
  send_msg("identity", b); last_id = id; id_sent = 1;
}
static void report_logged(void) {
  int l = be_logged_on() ? 1 : 0; if (l == last_logged) return; last_logged = l;
  send_msg("connectivity", l ? "\"logged_on\":true" : "\"logged_on\":false");
}
static void report_input_state(void) {   /* whether Steam Input serves this game's actions: only "ready" comes with controllers */
  static char last[16]; const char *s = be_input_state(); if (!s) s = "unavailable";   /* a copy: a backend may keep its state in one buffer */
  if (!strcmp(last, s)) return; snprintf(last, sizeof last, "%s", s);
  char b[64]; snprintf(b, sizeof b, "\"state\":\"%s\"", s); send_msg("steam_input", b);
}
static int same_binding(const be_pad_t *a, const be_pad_t *b) {
  if (a->handle != b->handle || strcmp(a->profile, b->profile)) return 0;
  for (int i = 0; i < nact; i++) { if (a->norigins[i] != b->norigins[i]) return 0; for (int k = 0; k < a->norigins[i]; k++) if (strcmp(a->origins[i][k], b->origins[i][k])) return 0; }
  return 1;
}
static void report_pads(void) {
  be_pad_t p[BE_MAX_PADS]; memset(p, 0, sizeof p); int n = be_pads(p, BE_MAX_PADS); if (n < 0) n = 0; if (n > BE_MAX_PADS) n = BE_MAX_PADS;
  /* the controller actually in use: the one with the latest new press (being connected alone never makes one active) */
  for (int i = 0; i < n; i++) { uint32_t was = 0; for (int j = 0; j < last_npads; j++) if (last_pads[j].handle == p[i].handle) was = last_pads[j].bits; if (p[i].bits & ~was) active = p[i].handle; }
  int still = 0; for (int i = 0; i < n; i++) if (p[i].handle == active) still = 1; if (!still) active = 0;
  int changed = n != last_npads;
  for (int i = 0; !changed && i < n; i++) if (!same_binding(&p[i], &last_pads[i])) changed = 1;
  static uint64_t last_active = (uint64_t)-1; if (active != last_active) changed = 1;
  if (changed) {
    static char b[7000]; size_t o = 0;
    o += (size_t)snprintf(b + o, sizeof b - o, "\"active\":\"%llx\",\"list\":[", (unsigned long long)active);
    for (int i = 0; i < n; i++) {
      o += (size_t)snprintf(b + o, sizeof b - o, "%s{\"h\":\"%llx\",\"profile\":\"%s\",\"bind\":{", i ? "," : "", (unsigned long long)p[i].handle, p[i].profile);
      for (int a = 0; a < nact; a++) {
        o += (size_t)snprintf(b + o, sizeof b - o, "%s\"%s\":[", a ? "," : "", actions[a]);
        for (int k = 0; k < p[i].norigins[a]; k++) o += (size_t)snprintf(b + o, sizeof b - o, "%s\"%s\"", k ? "," : "", p[i].origins[a][k]);
        o += (size_t)snprintf(b + o, sizeof b - o, "]");
      }
      o += (size_t)snprintf(b + o, sizeof b - o, "}}");
      if (o > sizeof b - 200) break;   /* never more than one line holds */
    }
    snprintf(b + o, sizeof b - o, "]"); send_msg("controllers", b); last_active = active;
  }
  /* held actions: sent whenever they change, and for every controller once after the list changed */
  for (int i = 0; i < n; i++) {
    uint32_t was = 0; int known = 0; for (int j = 0; j < last_npads; j++) if (last_pads[j].handle == p[i].handle) { was = last_pads[j].bits; known = 1; }
    if (changed || !known || was != p[i].bits) { char b[96]; snprintf(b, sizeof b, "\"h\":\"%llx\",\"bits\":%u", (unsigned long long)p[i].handle, p[i].bits); send_msg("input", b); }
  }
  memcpy(last_pads, p, sizeof p); last_npads = n;
}

int WINAPI WinMain(HINSTANCE inst, HINSTANCE prev, LPSTR cmd, int show) {
  (void)inst; (void)prev; (void)cmd; (void)show;
  hin = GetStdHandle(STD_INPUT_HANDLE); hout = GetStdHandle(STD_OUTPUT_HANDLE);
  if (!hin || hin == INVALID_HANDLE_VALUE || !hout || hout == INVALID_HANDLE_VALUE) return 2;   /* started without its parent's pipes */
  SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);   /* a failure never opens a dialog */
  InitializeCriticalSection(&qlock);
  HANDLE th = CreateThread(NULL, 0, reader, NULL, 0, NULL); if (!th) return 2;
  timeBeginPeriod(1);

  /* the hello */
  char *line = NULL; DWORD t0 = GetTickCount();
  while (!(line = next_line())) { if (in_closed || in_bad || GetTickCount() - t0 > HELLO_WAIT_MS) return 2; Sleep(5); }
  member_t m[8]; int n = parse(line, m, 8); free(line);
  const member_t *t = n > 0 ? field(m, n, "t", 1) : NULL, *pr = n > 0 ? field(m, n, "proto", 2) : NULL, *no = n > 0 ? field(m, n, "nonce", 1) : NULL,
                 *app = n > 0 ? field(m, n, "app_id", 2) : NULL, *pp = n > 0 ? field(m, n, "parent_pid", 2) : NULL, *ac = n > 0 ? field(m, n, "actions", 3) : NULL;
  if (!t || strcmp(t->str, "hello") || !no || strlen(no->str) != 32 || !app || !pp || !ac || ac->nitems < 1 || n != 6) return 2;
  for (int i = 0; i < 32; i++) { char c = no->str[i]; if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return 2; }
  memcpy(nonce, no->str, 33);
  if (!pr || pr->num != PROTO) fail("protocol", 2);              /* the nonce is known: the host hears why */
  if (app->num < 1 || app->num > 0xffffffffULL) fail("app-id", 2);
  if (pp->num > 0xffffffffULL || !is_parent((DWORD)pp->num)) fail("not-parent", 3);
  nact = ac->nitems; const char *names[BE_MAX_ACTIONS];
  for (int i = 0; i < nact; i++) { memcpy(actions[i], ac->items[i], 16); names[i] = actions[i]; }

  const char *why = NULL; int ok = be_init((uint32_t)app->num, names, nact, &why) == 0;
  { char b[160]; snprintf(b, sizeof b, "\"proto\":%d,\"pid\":%lu,\"backend\":\"%s\"", PROTO, (unsigned long)GetCurrentProcessId(), be_kind()); send_msg("hello", b); }
  if (!ok) { char b[96], w[64]; jstr(w, sizeof w, why ? why : "init-failed"); snprintf(b, sizeof b, "\"state\":\"unavailable\",\"why\":%s", w); send_msg("identity", b); }

  DWORD last_ident = 0;
  for (;;) {
    if (WaitForSingleObject(parent, 0) == WAIT_OBJECT_0) break;   /* the game ended: so does the helper */
    if (in_bad) fail("line", 2);
    while ((line = next_line())) {
      member_t q[4]; int k = parse(line, q, 4); free(line);
      const member_t *qt = k > 0 ? field(q, k, "t", 1) : NULL;
      if (!qt) fail("line", 2);
      if (!strcmp(qt->str, "bye") && k == 1) { be_shutdown(); ExitProcess(0); }
      const member_t *qk = field(q, k, "k", 2);
      if (!strcmp(qt->str, "ping") && qk && k == 2) { char b[48]; snprintf(b, sizeof b, "\"k\":%llu", (unsigned long long)qk->num); send_msg("pong", b); }
      else fail("line", 2);
    }
    if (in_closed) break;   /* the parent closed the pipe */
    if (ok) {
      be_frame();
      int f = be_fault();
      if (f == 'c') ExitProcess(9);                                       /* the stand-in's scripted crash */
      if (f == 'g') put("{\"t\":\"identity\",\"n\":\"not the nonce\"\n");  /* the stand-in's scripted malformed line */
      if (f == 'h') { for (;;) Sleep(1000); }                            /* the stand-in's scripted hang */
      DWORD now = GetTickCount(); if (now - last_ident >= IDENT_MS) { report_identity(); report_logged(); last_ident = now; }
      report_input_state();   /* always before the controllers it allows (or no longer allows) */
      report_pads();
    }
    Sleep(LOOP_MS);
  }
  be_shutdown(); return 0;
}
