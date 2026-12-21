/* libarchive configuration for Classic Cart Studio's archive reader (tools/archive-reader), written by hand for one target:
 * x86_64-windows-gnu (mingw-w64 headers and runtime as zig 0.17.0 carries them). libarchive's own build makes this file with CMake or
 * configure; the reader compiles only libarchive's reading side for 7-Zip and RAR (VENDORED.md lists the files), so only what those
 * files test is set here. Used as PLATFORM_CONFIG_H (archive_platform.h). Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
#ifndef CCS_LIBARCHIVE_CONFIG_H
#define CCS_LIBARCHIVE_CONFIG_H

#define HAVE_INT16_T 1
#define HAVE_INT32_T 1
#define HAVE_INT64_T 1
#define HAVE_INTMAX_T 1
#define HAVE_UINT8_T 1
#define HAVE_UINT16_T 1
#define HAVE_UINT32_T 1
#define HAVE_UINT64_T 1
#define HAVE_UINTMAX_T 1
#define SIZEOF_SHORT 2
#define SIZEOF_INT 4
#define SIZEOF_LONG 4
#define SIZEOF_LONG_LONG 8
#define SIZEOF_UNSIGNED_SHORT 2
#define SIZEOF_UNSIGNED 4
#define SIZEOF_UNSIGNED_LONG 4
#define SIZEOF_UNSIGNED_LONG_LONG 8
#define SIZEOF_WCHAR_T 2

/* types mingw-w64's <sys/types.h> does not define (libarchive's CMake build uses the same on Windows) */
#define gid_t short
#define uid_t short
#define id_t short

#define HAVE_DECL_INT32_MAX 1
#define HAVE_DECL_INT32_MIN 1
#define HAVE_DECL_INT64_MAX 1
#define HAVE_DECL_INT64_MIN 1
#define HAVE_DECL_INTMAX_MAX 1
#define HAVE_DECL_INTMAX_MIN 1
#define HAVE_DECL_SIZE_MAX 1
#define HAVE_DECL_UINT32_MAX 1
#define HAVE_DECL_UINT64_MAX 1
#define HAVE_DECL_UINTMAX_MAX 1

#define HAVE_EILSEQ 1
#define HAVE_ERRNO_H 1
#define HAVE_FCNTL_H 1
#define HAVE_INTTYPES_H 1
#define HAVE_IO_H 1
#define HAVE_LIMITS_H 1
#define HAVE_LOCALE_H 1
#define HAVE_SIGNAL_H 1
#define HAVE_STDARG_H 1
#define HAVE_STDINT_H 1
#define HAVE_STDLIB_H 1
#define HAVE_STRING_H 1
#define HAVE_SYS_STAT_H 1
#define HAVE_SYS_TYPES_H 1
#define HAVE_SYS_UTIME_H 1
#define HAVE_TIME_H 1
#define HAVE_WCHAR_H 1
#define HAVE_WINDOWS_H 1
#define HAVE_DIRECT_H 1

#define HAVE_LOCALTIME_S 1
#define HAVE_MBRTOWC 1
#define HAVE_WCRTOMB 1
#define HAVE_WCSCPY 1
#define HAVE_WCSLEN 1
#define HAVE_WCTOMB 1
#define HAVE_WMEMCMP 1
#define HAVE_WMEMCPY 1
#define HAVE_WMEMMOVE 1

/* the decompressors the 7-Zip reader uses (each vendored beside libarchive) */
#define HAVE_ZLIB_H 1
#define HAVE_LIBZ 1
#define HAVE_BZLIB_H 1
#define HAVE_LIBBZ2 1
#define HAVE_LZMA_H 1
#define HAVE_LIBLZMA 1

/* no cryptography library: an encrypted entry or archive is reported as encrypted and never opened */

#define ARCHIVE_VERSION_ONLY_STRING "3.8.11"

/* the library is linked into the reader, not used as a DLL */
#define LIBARCHIVE_STATIC 1
#define LZMA_API_STATIC 1
#define BZ_EXPORT 0

#endif
