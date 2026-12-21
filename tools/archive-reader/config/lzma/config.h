/* liblzma configuration for Classic Cart Studio's archive reader (tools/archive-reader), written by hand: the decoders libarchive's
 * 7-Zip reader asks for (raw LZMA1/LZMA2 with the delta and branch-call filters), no encoders, no threads, no integrity checks of its
 * own (7-Zip records CRC-32 values that libarchive checks). xz's own build makes this file with CMake or configure. Included as
 * config.h through HAVE_CONFIG_H (sysdefs.h). Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
#ifndef CCS_LIBLZMA_CONFIG_H
#define CCS_LIBLZMA_CONFIG_H

#define HAVE_STDBOOL_H 1
#define HAVE__BOOL 1
#define HAVE_STDINT_H 1
#define HAVE_INTTYPES_H 1
#define SIZEOF_SIZE_T 8
#define HAVE_VISIBILITY 0
#define HAVE___BUILTIN_BSWAPXX 1
#define HAVE___BUILTIN_ASSUME_ALIGNED 1
#define TUKLIB_SYMBOL_PREFIX lzma_
#define ASSUME_RAM 128

#define HAVE_DECODER_LZMA1 1
#define HAVE_DECODER_LZMA2 1
#define HAVE_DECODER_DELTA 1
#define HAVE_DECODER_X86 1
#define HAVE_DECODER_POWERPC 1
#define HAVE_DECODER_IA64 1
#define HAVE_DECODER_ARM 1
#define HAVE_DECODER_ARMTHUMB 1
#define HAVE_DECODER_ARM64 1
#define HAVE_DECODER_SPARC 1
#define HAVE_DECODER_RISCV 1

#define HAVE_CHECK_CRC32 1
#define HAVE_CHECK_CRC64 1
#define HAVE_CHECK_SHA256 1

#define LZMA_API_STATIC 1

#endif
