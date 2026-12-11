/* CCS Console Workbench native host: its messages as Windows' wide text. The messages come from the one message source
 * (locales/contract) through the generated table l10n_table.h, which holds UTF-8; the host's windows and output take UTF-16.
 * Copyright (C) 2026 Rance9. GPL-3.0-or-later.
 *   W(key)                                  the message, in one of 16 buffers used in turn (each caller copies it at once)
 *   WF(out, cap, key, n, name, value, ...)  the message with its {name} values filled (values are wide text; a number is written
 *                                           as text first, exactly as before) */
#ifndef CCS_HOST_L10N_H
#define CCS_HOST_L10N_H
#include <windows.h>
#include <stdarg.h>
#include "l10n_table.h"

static __attribute__((unused)) const wchar_t *W(const char *key)
{
    static wchar_t buf[16][2048]; static int next;
    wchar_t *o = buf[next]; next = (next + 1) & 15;
    const char *t = ccs_l10n(key); o[0] = 0;
    if (t && !MultiByteToWideChar(CP_UTF8, 0, t, -1, o, 2048)) o[0] = 0;
    return o;
}

static __attribute__((unused)) void WF(wchar_t *out, size_t cap, const char *key, int n, ...)
{
    static char vals[24][6144]; const char *nm[24], *vl[24]; static char filled[24576]; va_list ap; va_start(ap, n);
    if (n > 24) n = 24;
    for (int i = 0; i < n; i++)
    {
        nm[i] = va_arg(ap, const char *); const wchar_t *v = va_arg(ap, const wchar_t *);
        vals[i][0] = 0; if (v && !WideCharToMultiByte(CP_UTF8, 0, v, -1, vals[i], (int)sizeof vals[i], NULL, NULL)) vals[i][0] = 0;
        vl[i] = vals[i];
    }
    va_end(ap);
    const char *t = ccs_l10n(key); ccs_l10n_fill(filled, sizeof filled, t ? t : "", nm, vl, n);
    if (!cap) return;
    out[0] = 0; if (!MultiByteToWideChar(CP_UTF8, 0, filled, -1, out, (int)cap)) { out[cap - 1] = 0; MultiByteToWideChar(CP_UTF8, 0, filled, (int)cap - 1 > 0 ? (int)cap - 1 : 0, out, (int)cap); out[cap - 1] = 0; }
}
#endif
