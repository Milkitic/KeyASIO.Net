#ifndef KEYASIO_SHM_H
#define KEYASIO_SHM_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define KEYASIO_SHM_MAGIC        0x4F49534Bu /* 'K','S','I','O' (little-endian) */
#define KEYASIO_SHM_VERSION      1u
#define KEYASIO_SHM_HEADER_BYTES 256u
#define KEYASIO_SHM_DATA_FLOATS  262144u     /* 1 MiB of interleaved float32 PCM */
#define KEYASIO_SHM_TOTAL_BYTES  (KEYASIO_SHM_HEADER_BYTES + (KEYASIO_SHM_DATA_FLOATS * (uint32_t)sizeof(float)))
#define KEYASIO_SHM_FLAG_ACTIVE  1u

#define KEYASIO_SHM_NAME_MASTER  L"Local\\KeyASIO_AudioTap_v1_Master"
#define KEYASIO_SHM_NAME_EFFECTS L"Local\\KeyASIO_AudioTap_v1_Effects"
#define KEYASIO_SHM_NAME_MUSIC   L"Local\\KeyASIO_AudioTap_v1_Music"

typedef struct KeyAsioShmHeader {
	uint32_t magic;             /*   0 */
	uint32_t version;           /*   4 */
	uint32_t format_seq;        /*   8 (odd while updating, even when stable) */
	uint32_t sample_rate;       /*  12 */
	uint32_t channels;          /*  16 */
	uint32_t capacity_frames;   /*  20 (power of 2) */
	uint32_t writer_pid;        /*  24 */
	uint32_t flags;             /*  28 (bit 0 = active) */
	uint64_t reserved0[4];      /*  32..63 */
	uint64_t write_frame_index; /*  64 */
	uint64_t last_write_qpc;    /*  72 */
	uint64_t qpc_frequency;     /*  80 */
	uint64_t session_id;        /*  88 */
	uint64_t reserved1[20];     /*  96..255 */
} KeyAsioShmHeader;

_Static_assert(sizeof(KeyAsioShmHeader) == 256, "KeyAsioShmHeader must be exactly 256 bytes");
_Static_assert(offsetof(KeyAsioShmHeader, format_seq) == 8, "format_seq offset mismatch");
_Static_assert(offsetof(KeyAsioShmHeader, sample_rate) == 12, "sample_rate offset mismatch");
_Static_assert(offsetof(KeyAsioShmHeader, channels) == 16, "channels offset mismatch");
_Static_assert(offsetof(KeyAsioShmHeader, capacity_frames) == 20, "capacity_frames offset mismatch");
_Static_assert(offsetof(KeyAsioShmHeader, writer_pid) == 24, "writer_pid offset mismatch");
_Static_assert(offsetof(KeyAsioShmHeader, flags) == 28, "flags offset mismatch");
_Static_assert(offsetof(KeyAsioShmHeader, write_frame_index) == 64, "write_frame_index offset mismatch");
_Static_assert(offsetof(KeyAsioShmHeader, last_write_qpc) == 72, "last_write_qpc offset mismatch");
_Static_assert(offsetof(KeyAsioShmHeader, qpc_frequency) == 80, "qpc_frequency offset mismatch");
_Static_assert(offsetof(KeyAsioShmHeader, session_id) == 88, "session_id offset mismatch");

#ifdef __cplusplus
}
#endif

#endif /* KEYASIO_SHM_H */
