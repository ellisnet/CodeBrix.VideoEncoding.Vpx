/*
 * layout-check.c - compile-time checks of the codebrix_vpx.h ABI the managed binding assumes.
 *
 * Cross-compiled (never executed) for EVERY Android ABI by build.sh, so the checks run on the
 * target's data model, not the build host's. codebrix_vpx.h deliberately has no struct, no
 * callback and no C `long`; what the managed LibraryImport declarations rely on is the width of
 * the scalar types, pointers, and the numeric values of the constants. Any drift fails the build
 * here instead of corrupting a call on a device.
 */
#include <stddef.h>
#include <stdint.h>
#include "codebrix_vpx.h"

#define SIZE(type, size) _Static_assert(sizeof(type) == (size), #type " size")
#define VALUE(name, value) _Static_assert((name) == (value), #name " value")

SIZE(int32_t, 4);
SIZE(int64_t, 8);
SIZE(uint8_t, 1);
SIZE(void*, 8);                       /* both shipped Android ABIs are 64-bit */
SIZE(codebrix_vpx_encoder*, 8);
SIZE(codebrix_vpx_decoder*, 8);
SIZE(const char*, 8);

VALUE(CODEBRIX_VPX_API_VERSION, 1);
VALUE(CBV_OK, 0);
VALUE(CBV_E_INVALID_ARGUMENT, -1);
VALUE(CBV_E_OUT_OF_MEMORY, -2);
VALUE(CBV_E_INVALID_STATE, -3);
VALUE(CBV_E_UNSUPPORTED, -4);
VALUE(CBV_E_BUFFER_TOO_SMALL, -5);
VALUE(CBV_E_VPX_FAULT, -6);
VALUE(CBV_E_CORRUPT_DATA, -7);
VALUE(CBV_E_FRAME_TOO_LARGE, -8);
VALUE(CBV_E_UNSUPPORTED_BITSTREAM, -9);
VALUE(CBV_E_NEEDS_KEY_FRAME, -10);
VALUE(CBV_CODEC_VP8, 1);
VALUE(CBV_CODEC_VP9, 2);
VALUE(CBV_LAYOUT_I420, 0);
VALUE(CBV_LAYOUT_I422, 1);
VALUE(CBV_LAYOUT_I444, 2);
VALUE(CBV_DEADLINE_GOOD_QUALITY, 0);
VALUE(CBV_DEADLINE_REALTIME, 1);
VALUE(CBV_DEADLINE_BEST_QUALITY, 2);
VALUE(CBV_RATE_CONSTANT_QUALITY, 0);
VALUE(CBV_RATE_CONSTRAINED_QUALITY, 1);
VALUE(CBV_RATE_VARIABLE_BITRATE, 2);
VALUE(CBV_RATE_CONSTANT_BITRATE, 3);
VALUE(CBV_COLOR_SPACE_UNKNOWN, 0);
VALUE(CBV_COLOR_SPACE_BT601, 1);
VALUE(CBV_COLOR_SPACE_BT709, 2);
VALUE(CBV_COLOR_SPACE_SMPTE170, 3);
VALUE(CBV_COLOR_SPACE_SMPTE240, 4);
VALUE(CBV_COLOR_SPACE_BT2020, 5);
VALUE(CBV_COLOR_SPACE_SRGB, 7);
VALUE(CBV_RANGE_LIMITED, 0);
VALUE(CBV_RANGE_FULL, 1);
VALUE(CBV_MAX_DIMENSION_VP8, 16383);
VALUE(CBV_MAX_DIMENSION_VP9, 16384);
VALUE(CBV_MAX_ENCODER_SAMPLES_CHROMA_HEAVY, 134217728);
VALUE(CBV_DEFAULT_FRAME_SIZE_LIMIT, 67108864);
VALUE(CBV_OPT_CPU_USED, 1);
VALUE(CBV_OPT_RATE_MODE, 2);
VALUE(CBV_OPT_QUALITY, 3);
VALUE(CBV_OPT_TARGET_BITRATE_KBPS, 4);
VALUE(CBV_OPT_LOSSLESS, 5);
VALUE(CBV_OPT_THREADS, 6);
VALUE(CBV_OPT_ROW_MULTITHREADING, 7);
VALUE(CBV_OPT_TILE_COLUMNS_LOG2, 8);
VALUE(CBV_OPT_TILE_ROWS_LOG2, 9);
VALUE(CBV_OPT_LAG_IN_FRAMES, 10);
VALUE(CBV_OPT_KEY_FRAME_MAX_DISTANCE, 11);
VALUE(CBV_OPT_AUTOMATIC_KEY_FRAMES, 12);
VALUE(CBV_OPT_COLOR_SPACE, 13);
VALUE(CBV_OPT_COLOR_RANGE, 14);
VALUE(CBV_OPT_ERROR_RESILIENT, 15);
VALUE(CBV_OPT_MIN_QUANTIZER, 16);
VALUE(CBV_OPT_MAX_QUANTIZER, 17);
VALUE(CBV_OPT_BUFFER_SIZE_MS, 18);
VALUE(CBV_OPT_BUFFER_INITIAL_MS, 19);
VALUE(CBV_OPT_BUFFER_OPTIMAL_MS, 20);
VALUE(CBV_OPT_UNDERSHOOT_PCT, 21);
VALUE(CBV_OPT_OVERSHOOT_PCT, 22);
VALUE(CBV_OPT_MAX_INTRA_BITRATE_PCT, 23);
VALUE(CBV_OPT_NOISE_SENSITIVITY, 24);
VALUE(CBV_OPT_SHARPNESS, 25);
VALUE(CBV_OPT_STATIC_THRESHOLD, 26);
VALUE(CBV_OPT_SCREEN_CONTENT, 27);
VALUE(CBV_OPT_AQ_MODE, 28);
VALUE(CBV_OPT_FRAME_PARALLEL, 29);
VALUE(CBV_OPT_AUTO_ALT_REF, 30);
VALUE(CBV_OPT_TOKEN_PARTITIONS_LOG2, 31);

/* The function types, exactly as the managed side declares them. A changed signature in the
 * header makes one of these initialisations a constraint violation (an error with -Werror). */
typedef codebrix_vpx_encoder enc;
typedef codebrix_vpx_decoder dec;
static int32_t     (*const p_api)(void) = codebrix_vpx_api_version;
static const char* (*const p_libver)(void) = codebrix_vpx_library_version;
static int32_t     (*const p_create)(int32_t, int32_t, int32_t, int32_t, int32_t, int32_t, int32_t, enc**) = codebrix_vpx_encoder_create;
static int32_t     (*const p_set_int32)(enc*, int32_t, int32_t) = codebrix_vpx_encoder_set_int32;
static int32_t     (*const p_start)(enc*) = codebrix_vpx_encoder_start;
static int32_t     (*const p_encode)(enc*, const uint8_t*, int32_t, const uint8_t*, int32_t, const uint8_t*, int32_t,
                                     int64_t, int32_t) = codebrix_vpx_encoder_encode;
static int32_t     (*const p_flush)(enc*) = codebrix_vpx_encoder_flush;
static int32_t     (*const p_pending)(enc*) = codebrix_vpx_encoder_pending_packets;
static int32_t     (*const p_pkinfo)(enc*, int32_t*, int64_t*, int32_t*) = codebrix_vpx_encoder_packet_info;
static int32_t     (*const p_packet)(enc*, uint8_t*, int32_t) = codebrix_vpx_encoder_read_packet;
static int64_t     (*const p_frames)(enc*) = codebrix_vpx_encoder_frames_submitted;
static int64_t     (*const p_packets)(enc*) = codebrix_vpx_encoder_packets_produced;
static const char* (*const p_error)(enc*) = codebrix_vpx_encoder_last_error;
static void        (*const p_destroy)(enc*) = codebrix_vpx_encoder_destroy;
static int32_t     (*const p_dcreate)(int32_t, int32_t, int64_t, dec**) = codebrix_vpx_decoder_create;
static int32_t     (*const p_decode)(dec*, const uint8_t*, int32_t, int32_t*) = codebrix_vpx_decoder_decode;
static int32_t     (*const p_finfo)(dec*, int32_t*, int32_t*, int32_t*, int32_t*, int32_t*) = codebrix_vpx_decoder_frame_info;
static int32_t     (*const p_read)(dec*, uint8_t*, int32_t, int64_t, uint8_t*, int32_t, int64_t, uint8_t*, int32_t, int64_t) = codebrix_vpx_decoder_read_frame;
static const char* (*const p_derror)(dec*) = codebrix_vpx_decoder_last_error;
static void        (*const p_ddestroy)(dec*) = codebrix_vpx_decoder_destroy;

/* Referenced so -Wunused does not fire. */
const void* const codebrix_vpx_layout_check_refs[] = {
    (const void*)&p_api, (const void*)&p_libver, (const void*)&p_create, (const void*)&p_set_int32,
    (const void*)&p_start, (const void*)&p_encode, (const void*)&p_flush, (const void*)&p_pending,
    (const void*)&p_pkinfo, (const void*)&p_packet, (const void*)&p_frames, (const void*)&p_packets,
    (const void*)&p_error, (const void*)&p_destroy, (const void*)&p_dcreate, (const void*)&p_decode,
    (const void*)&p_finfo, (const void*)&p_read, (const void*)&p_derror, (const void*)&p_ddestroy,
};
