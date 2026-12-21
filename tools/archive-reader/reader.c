/* ccs-archive-reader: the entries of one 7-Zip or RAR archive (RAR 1.5 to 4.x and RAR 5), read only, for Classic Cart Studio's ROM
 * discovery (tools/companion/discovery.py). It opens the one archive named on its command line, never writes a file, never runs or
 * extracts anything and never asks for a password: an encrypted entry or archive is reported as encrypted. libarchive (vendored in
 * third_party/libarchive, with zlib, bzip2 and liblzma for 7-Zip's decompressors) does the reading.
 *
 * Protocol (binary, little-endian). Every message on standard output is a frame: one type byte, a 32-bit length, then that many bytes.
 *   V  {"reader":"ccs-archive-reader","protocol":1,"libarchive":"..."}   first, always
 *   H  {"i":N,"name":"...","type":"file|dir|link|other","size":N|null,"enc":bool,"raw":N,"fmt":"..."}   an entry's header; the reader
 *      then waits for a command
 *   D  data bytes of the current entry (any number of frames)
 *   K  {"bytes":N,"eof":bool}   a peek (command P) is complete: the reader waits for the next command for the same entry
 *   E  {"i":N,"bytes":N,"eof":bool,"skipped":bool,"error":"...","fatal":bool,"raw":N}   the entry is finished
 *   X  {"error":"...","enc":bool,"open":bool,"raw":N}   the archive cannot be read further (the reader then ends)
 *   Z  {"entries":N,"raw":N}   the end of the archive
 * Commands on standard input, nine bytes each: one code byte and a 64-bit argument.
 *   S  skip the entry      P n  send the entry's next bytes until n bytes in all were sent, then K
 *   R n  send the rest of the entry (n > 0: stop once n bytes in all were sent)      Q  stop now
 * "raw" is how many bytes of the archive file libarchive has read so far (the caller's decompression ratio guard).
 * Exit status: 0 the whole archive was listed or Q was given, 1 a read error ended it, 2 it could not be opened, 3 a usage error.
 * Copyright (C) 2026 Rance9. GPL-3.0-or-later. */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdint.h>
#include <io.h>
#include <fcntl.h>
#include "archive.h"
#include "archive_entry.h"

#define PROTOCOL 1
#define CHUNK (256 * 1024)
#define JSON_MAX (64 * 1024)

static unsigned char data[CHUNK];
static char json[JSON_MAX];
static size_t jn;

static void frame(char type, const void *p, uint32_t len)
{
	unsigned char h[5] = { (unsigned char)type, (unsigned char)len, (unsigned char)(len >> 8), (unsigned char)(len >> 16), (unsigned char)(len >> 24) };
	fwrite(h, 1, 5, stdout);
	if (len) fwrite(p, 1, len, stdout);
}

static void jraw(const char *s)
{
	size_t n = strlen(s);
	if (jn + n < JSON_MAX) { memcpy(json + jn, s, n); jn += n; }
}

static void jstr(const char *s)   /* a JSON string from UTF-8 text */
{
	jraw("\"");
	for (; s && *s && jn + 8 < JSON_MAX; s++) {
		unsigned char c = (unsigned char)*s;
		if (c == '"' || c == '\\') { json[jn++] = '\\'; json[jn++] = (char)c; }
		else if (c < 0x20) { jn += (size_t)snprintf(json + jn, JSON_MAX - jn, "\\u%04x", c); }
		else json[jn++] = (char)c;
	}
	jraw("\"");
}

static void jkey(const char *k) { if (jn > 1) jraw(","); jstr(k); jraw(":"); }
static void jnum(const char *k, long long v) { char t[32]; jkey(k); snprintf(t, sizeof t, "%lld", v); jraw(t); }
static void jbool(const char *k, int v) { jkey(k); jraw(v ? "true" : "false"); }
static void jtext(const char *k, const char *v) { jkey(k); jstr(v); }
static void jbegin(void) { jn = 0; jraw("{"); }
static void jend(char type) { jraw("}"); frame(type, json, (uint32_t)jn); }

static char *utf8(const wchar_t *w)   /* a wide string as UTF-8 (unpaired surrogates become U+FFFD) */
{
	int n; char *s;
	if (!w) return NULL;
	n = WideCharToMultiByte(CP_UTF8, 0, w, -1, NULL, 0, NULL, NULL);
	if (n <= 0) return NULL;
	s = (char *)malloc((size_t)n);
	if (s && WideCharToMultiByte(CP_UTF8, 0, w, -1, s, n, NULL, NULL) <= 0) { free(s); s = NULL; }
	return s;
}

static int command(unsigned char *code, uint64_t *arg)
{
	unsigned char c[9]; size_t got = 0;
	fflush(stdout);
	while (got < 9) {
		size_t r = fread(c + got, 1, 9 - got, stdin);
		if (r == 0) return 0;
		got += r;
	}
	*code = c[0]; *arg = 0;
	for (int k = 8; k >= 1; k--) *arg = (*arg << 8) | c[k];
	return 1;
}

static long long raw_bytes(struct archive *a) { return (long long)archive_filter_bytes(a, -1); }

static const char *message(struct archive *a)
{
	const char *m = archive_error_string(a);
	return m ? m : "unknown error";
}

int main(void)
{
	int argc = 0; wchar_t **argv = CommandLineToArgvW(GetCommandLineW(), &argc);
	struct archive *a; struct archive_entry *e; long long index = 0; int rc = 0;
	_setmode(_fileno(stdout), _O_BINARY); _setmode(_fileno(stdin), _O_BINARY);
	setvbuf(stdout, NULL, _IOFBF, 1 << 16);
	jbegin(); jtext("reader", "ccs-archive-reader"); jnum("protocol", PROTOCOL); jtext("libarchive", archive_version_details()); jend('V');
	if (!argv || argc != 2) {
		jbegin(); jtext("error", "usage: ccs-archive-reader <archive>"); jbool("open", 1); jend('X'); fflush(stdout); return 3;
	}
	if (wcscmp(argv[1], L"--version") == 0) { fflush(stdout); return 0; }
	a = archive_read_new();
	archive_read_support_filter_none(a);
	archive_read_support_format_7zip(a);
	archive_read_support_format_rar(a);
	archive_read_support_format_rar5(a);
	if (archive_read_open_filename_w(a, argv[1], 1 << 16) != ARCHIVE_OK) {
		jbegin(); jtext("error", message(a)); jbool("open", 1); jbool("enc", archive_read_has_encrypted_entries(a) > 0); jend('X');
		fflush(stdout); archive_read_free(a); return 2;
	}
	for (;;) {
		int r = archive_read_next_header(a, &e);
		long long sent = 0; int eof = 0, done = 0;
		const char *t; char *name;
		if (r == ARCHIVE_EOF) {
			jbegin(); jnum("entries", index); jnum("raw", raw_bytes(a)); jend('Z'); break;
		}
		if (r < ARCHIVE_WARN) {
			jbegin(); jtext("error", message(a)); jbool("enc", archive_read_has_encrypted_entries(a) > 0); jnum("raw", raw_bytes(a)); jend('X');
			rc = 1; break;
		}
		switch (archive_entry_filetype(e)) {
		case AE_IFREG: t = "file"; break;
		case AE_IFDIR: t = "dir"; break;
		case AE_IFLNK: t = "link"; break;
		default: t = "other";
		}
		if (archive_entry_hardlink_w(e) || archive_entry_hardlink(e)) t = "link";
		name = utf8(archive_entry_pathname_w(e));
		jbegin(); jnum("i", index);
		if (name) jtext("name", name); else { jkey("name"); jraw("null"); }
		jtext("type", t);
		jkey("size"); if (archive_entry_size_is_set(e)) { char s[32]; snprintf(s, sizeof s, "%lld", (long long)archive_entry_size(e)); jraw(s); } else jraw("null");
		jbool("enc", archive_entry_is_encrypted(e) != 0);
		jnum("raw", raw_bytes(a)); jtext("fmt", archive_format_name(a) ? archive_format_name(a) : "");
		if (r == ARCHIVE_WARN) jtext("warning", message(a));
		jend('H'); free(name);
		while (!done) {
			unsigned char code; uint64_t arg;
			if (!command(&code, &arg)) { archive_read_free(a); return 0; }   /* the caller went away */
			if (code == 'Q') { archive_read_free(a); fflush(stdout); return 0; }
			if (code == 'S') {
				int s = archive_read_data_skip(a);
				jbegin(); jnum("i", index); jnum("bytes", sent); jbool("eof", 0); jbool("skipped", 1); jnum("raw", raw_bytes(a));
				if (s < ARCHIVE_WARN) { jtext("error", message(a)); jbool("fatal", s == ARCHIVE_FATAL); }
				jend('E'); done = 1;
				if (s == ARCHIVE_FATAL) { rc = 1; goto end; }
				continue;
			}
			if (code != 'P' && code != 'R') { jbegin(); jtext("error", "unknown command"); jend('X'); rc = 3; goto end; }
			{
				long long limit = arg ? (long long)arg : -1; int err = 0;
				while (!eof && (limit < 0 || sent < limit)) {
					size_t want = CHUNK; la_ssize_t n;
					if (limit >= 0 && (long long)want > limit - sent) want = (size_t)(limit - sent);
					n = archive_read_data(a, data, want);
					if (n == 0) { eof = 1; break; }
					if (n < 0) { err = (int)n; break; }
					frame('D', data, (uint32_t)n); sent += n;
				}
				if (err) {
					jbegin(); jnum("i", index); jnum("bytes", sent); jbool("eof", 0); jbool("skipped", 0); jtext("error", message(a)); jbool("fatal", err == ARCHIVE_FATAL);
					jbool("enc", archive_entry_is_encrypted(e) != 0); jnum("raw", raw_bytes(a)); jend('E');
					done = 1; if (err == ARCHIVE_FATAL) { rc = 1; goto end; }
				} else if (code == 'P') {
					jbegin(); jnum("bytes", sent); jbool("eof", eof); jend('K');
				} else {
					jbegin(); jnum("i", index); jnum("bytes", sent); jbool("eof", eof); jbool("skipped", 0); jnum("raw", raw_bytes(a)); jend('E'); done = 1;
				}
			}
		}
		index++;
	}
end:
	fflush(stdout);
	archive_read_free(a);
	LocalFree(argv);
	return rc;
}
