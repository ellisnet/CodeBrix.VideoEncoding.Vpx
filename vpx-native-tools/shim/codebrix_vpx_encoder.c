/*
 * codebrix_vpx_encoder.c - the encoder half of codebrix_vpx.h, over libvpx's VP8 and VP9 encoders.
 *
 * How it works (the header's comments, in implementation terms):
 *   - create and set_int32 only record values; libvpx is untouched until start.
 *   - start: vpx_codec_enc_config_default -> our cfg fields -> vpx_codec_enc_init -> the codec
 *     controls. Options the caller never set keep libvpx's value, except where the header states a
 *     default. On any failure the libvpx context is destroyed again and start may be retried.
 *   - One pass only (g_pass = VPX_RC_ONE_PASS); two-pass needs the whole stream twice, which the pull
 *     model cannot offer.
 *   - VP8 CONSTANT QUALITY. libvpx's VP8 encoder accepts rc_end_usage VPX_Q, but no one-pass code path
 *     looks at it (nothing in vp8/encoder tests USAGE_CONSTANT_QUALITY), so the level would be ignored
 *     and the default 256 kbit/s would rule. The shim fixes the quantizer instead (min = max =
 *     level) and lifts the bitrate out of the way.
 *   - PICTURE SIZE. encoder_encode() in vp9/vp9_cx_iface.c sizes its output buffer as
 *     g_w * g_h * bits-per-pixel in unsigned 32-bit arithmetic: 12 bits (I420) stays below 2^32 up to the
 *     dimension limit, 16 (I422) and 24 (I444) do not. create refuses those sizes.
 *   - encode wraps the caller's planes in a vpx_image_t without copying. libvpx requires equal U and
 *     V strides; when they differ, V is copied into a shim buffer with U's stride.
 *   - Every frame's duration is pts - previous pts (1 for the first); libvpx derives the frame rate
 *     from it.
 *   - After each vpx_codec_encode, and in flush until a call yields nothing, every
 *     VPX_CODEC_CX_FRAME_PKT is copied into the packet queue.
 *   - last_error is cleared at the start of every call on a handle and set on failure.
 */

#include "codebrix_vpx.h"

#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "vpx/vpx_encoder.h"
#include "vpx/vp8cx.h"

enum cbv_phase { CBV_PHASE_CREATED = 0, CBV_PHASE_STARTED = 1, CBV_PHASE_FLUSHED = 2 };

#define CBV_OPT_LAST          31
#define CBV_ERROR_CAPACITY    1024
#define CBV_DEFAULT_QUALITY   31
#define CBV_UNBOUNDED_KBPS    2000000

typedef struct cbv_packet {
    uint8_t* data;
    int32_t  length;
    int64_t  pts;
    int32_t  is_key_frame;
} cbv_packet;

struct codebrix_vpx_encoder {
    int32_t codec_id, width, height, layout, timebase_num, timebase_den, deadline;

    int32_t option_set[CBV_OPT_LAST + 1];
    int32_t option_value[CBV_OPT_LAST + 1];

    int phase;
    int codec_initialised;
    vpx_codec_ctx_t codec;

    uint8_t* v_copy;           /* V with U's stride, when the caller's strides differ */
    size_t   v_copy_size;

    cbv_packet* packets;       /* packets[head .. count) are pending */
    int32_t packet_head, packet_count, packet_capacity;

    int64_t frames_submitted;
    int64_t packets_produced;
    int64_t last_pts;

    char last_error[CBV_ERROR_CAPACITY];
};

/* ---- small helpers -------------------------------------------------------------------------- */

static void clear_error(codebrix_vpx_encoder* e) { e->last_error[0] = '\0'; }

static int32_t fail(codebrix_vpx_encoder* e, int32_t code, const char* message)
{
    snprintf(e->last_error, sizeof e->last_error, "%s", message);
    return code;
}

static void set_vpx_error(codebrix_vpx_encoder* e, const char* context)
{
    const char* error = vpx_codec_error(&e->codec);
    const char* detail = vpx_codec_error_detail(&e->codec);
    if (error == NULL) error = "libvpx error";
    if (detail != NULL && detail[0] != '\0') snprintf(e->last_error, sizeof e->last_error, "%s: %s: %s", context, error, detail);
    else snprintf(e->last_error, sizeof e->last_error, "%s: %s", context, error);
}

static int32_t map_start_error(vpx_codec_err_t err)
{
    switch (err) {
        case VPX_CODEC_MEM_ERROR: return CBV_E_OUT_OF_MEMORY;
        case VPX_CODEC_ABI_MISMATCH: return CBV_E_VPX_FAULT;
        default: return CBV_E_UNSUPPORTED;
    }
}

static int32_t map_run_error(vpx_codec_err_t err)
{
    return err == VPX_CODEC_MEM_ERROR ? CBV_E_OUT_OF_MEMORY : CBV_E_VPX_FAULT;
}

static int32_t chroma_width(const codebrix_vpx_encoder* e)
{
    return e->layout == CBV_LAYOUT_I444 ? e->width : (e->width + 1) / 2;
}

static int32_t chroma_height(const codebrix_vpx_encoder* e)
{
    return e->layout == CBV_LAYOUT_I420 ? (e->height + 1) / 2 : e->height;
}

static int is_set(const codebrix_vpx_encoder* e, int32_t option) { return e->option_set[option] != 0; }

static int32_t option_or(const codebrix_vpx_encoder* e, int32_t option, int32_t fallback)
{
    return e->option_set[option] ? e->option_value[option] : fallback;
}

/* ---- packet queue ------------------------------------------------------------------------- */

static int32_t queue_push(codebrix_vpx_encoder* e, const uint8_t* data, size_t length, int64_t pts, int is_key)
{
    cbv_packet* p;
    if (length == 0 || length > (size_t)INT32_MAX) return fail(e, CBV_E_VPX_FAULT, "a packet with an impossible length");
    if (e->packet_count == e->packet_capacity) {
        if (e->packet_head > 0) {
            memmove(e->packets, e->packets + e->packet_head,
                    (size_t)(e->packet_count - e->packet_head) * sizeof(cbv_packet));
            e->packet_count -= e->packet_head;
            e->packet_head = 0;
        } else {
            const int32_t capacity = e->packet_capacity ? e->packet_capacity * 2 : 16;
            cbv_packet* grown = (cbv_packet*)realloc(e->packets, (size_t)capacity * sizeof(cbv_packet));
            if (grown == NULL) return fail(e, CBV_E_OUT_OF_MEMORY, "out of memory (packet queue)");
            e->packets = grown;
            e->packet_capacity = capacity;
        }
    }
    p = &e->packets[e->packet_count];
    p->data = (uint8_t*)malloc(length);
    if (p->data == NULL) return fail(e, CBV_E_OUT_OF_MEMORY, "out of memory (packet)");
    memcpy(p->data, data, length);
    p->length = (int32_t)length;
    p->pts = pts;
    p->is_key_frame = is_key ? 1 : 0;
    e->packet_count++;
    e->packets_produced++;
    return CBV_OK;
}

/* Moves every packet libvpx has ready into the queue. *got = number of frame packets. */
static int32_t drain_codec(codebrix_vpx_encoder* e, int* got)
{
    vpx_codec_iter_t iter = NULL;
    const vpx_codec_cx_pkt_t* pkt;
    *got = 0;
    while ((pkt = vpx_codec_get_cx_data(&e->codec, &iter)) != NULL) {
        int32_t rc;
        if (pkt->kind != VPX_CODEC_CX_FRAME_PKT) continue;
        rc = queue_push(e, (const uint8_t*)pkt->data.frame.buf, pkt->data.frame.sz,
                        (int64_t)pkt->data.frame.pts, (pkt->data.frame.flags & VPX_FRAME_IS_KEY) != 0);
        if (rc != CBV_OK) return rc;
        (*got)++;
    }
    return CBV_OK;
}

/* ---- versions ------------------------------------------------------------------------------- */

CBV_EXPORT int32_t codebrix_vpx_api_version(void) { return CODEBRIX_VPX_API_VERSION; }

CBV_EXPORT const char* codebrix_vpx_library_version(void) { return vpx_codec_version_str(); }

/* ---- lifecycle ------------------------------------------------------------------------------ */

CBV_EXPORT int32_t codebrix_vpx_encoder_create(
    int32_t codec, int32_t width, int32_t height, int32_t layout,
    int32_t timebase_num, int32_t timebase_den, int32_t deadline,
    codebrix_vpx_encoder** out_encoder)
{
    int32_t max;
    codebrix_vpx_encoder* e;
    if (out_encoder == NULL) return CBV_E_INVALID_ARGUMENT;
    *out_encoder = NULL;
    if (codec != CBV_CODEC_VP8 && codec != CBV_CODEC_VP9) return CBV_E_INVALID_ARGUMENT;
    max = codec == CBV_CODEC_VP8 ? CBV_MAX_DIMENSION_VP8 : CBV_MAX_DIMENSION_VP9;
    if (width < 1 || width > max || height < 1 || height > max) return CBV_E_INVALID_ARGUMENT;
    if (layout != CBV_LAYOUT_I420 && layout != CBV_LAYOUT_I422 && layout != CBV_LAYOUT_I444) return CBV_E_INVALID_ARGUMENT;
    if (codec == CBV_CODEC_VP8 && layout != CBV_LAYOUT_I420) return CBV_E_INVALID_ARGUMENT;
    if (layout != CBV_LAYOUT_I420 && (int64_t)width * height > CBV_MAX_ENCODER_SAMPLES_CHROMA_HEAVY) return CBV_E_INVALID_ARGUMENT;
    if (timebase_num < 1 || timebase_num > 1000000000 || timebase_den < 1 || timebase_den > 1000000000) return CBV_E_INVALID_ARGUMENT;
    if (deadline < CBV_DEADLINE_GOOD_QUALITY || deadline > CBV_DEADLINE_BEST_QUALITY) return CBV_E_INVALID_ARGUMENT;

    e = (codebrix_vpx_encoder*)calloc(1, sizeof *e);
    if (e == NULL) return CBV_E_OUT_OF_MEMORY;
    e->codec_id = codec;
    e->width = width;
    e->height = height;
    e->layout = layout;
    e->timebase_num = timebase_num;
    e->timebase_den = timebase_den;
    e->deadline = deadline;
    e->phase = CBV_PHASE_CREATED;
    *out_encoder = e;
    return CBV_OK;
}

CBV_EXPORT int32_t codebrix_vpx_encoder_set_int32(codebrix_vpx_encoder* e, int32_t option, int32_t value)
{
    enum { BOTH = 0, VP8_ONLY = CBV_CODEC_VP8, VP9_ONLY = CBV_CODEC_VP9 };
    int32_t lo = 0, hi, only = BOTH;
    if (e == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(e);
    if (e->phase != CBV_PHASE_CREATED) return fail(e, CBV_E_INVALID_STATE, "options can only be set before start");

    switch (option) {
        case CBV_OPT_CPU_USED:               hi = e->codec_id == CBV_CODEC_VP8 ? 16 : 9; lo = -hi; break;
        case CBV_OPT_RATE_MODE:              hi = CBV_RATE_CONSTANT_BITRATE; break;
        case CBV_OPT_QUALITY:                hi = 63; break;
        case CBV_OPT_TARGET_BITRATE_KBPS:    lo = 1; hi = 2000000; break;
        case CBV_OPT_LOSSLESS:               hi = 1; only = VP9_ONLY; break;
        case CBV_OPT_THREADS:                lo = 1; hi = 64; break;
        case CBV_OPT_ROW_MULTITHREADING:     hi = 1; only = VP9_ONLY; break;
        case CBV_OPT_TILE_COLUMNS_LOG2:      hi = 6; only = VP9_ONLY; break;
        case CBV_OPT_TILE_ROWS_LOG2:         hi = 2; only = VP9_ONLY; break;
        case CBV_OPT_LAG_IN_FRAMES:          hi = 25; break;
        case CBV_OPT_KEY_FRAME_MAX_DISTANCE: hi = 65535; break;
        case CBV_OPT_AUTOMATIC_KEY_FRAMES:   hi = 1; break;
        case CBV_OPT_COLOR_SPACE:            hi = CBV_COLOR_SPACE_SRGB; only = VP9_ONLY; break;
        case CBV_OPT_COLOR_RANGE:            hi = CBV_RANGE_FULL; only = VP9_ONLY; break;
        case CBV_OPT_ERROR_RESILIENT:        hi = 1; break;
        case CBV_OPT_MIN_QUANTIZER:          hi = 63; break;
        case CBV_OPT_MAX_QUANTIZER:          hi = 63; break;
        case CBV_OPT_BUFFER_SIZE_MS:         lo = 1; hi = 60000; break;
        case CBV_OPT_BUFFER_INITIAL_MS:      hi = 60000; break;
        case CBV_OPT_BUFFER_OPTIMAL_MS:      hi = 60000; break;
        case CBV_OPT_UNDERSHOOT_PCT:         hi = 100; break;
        case CBV_OPT_OVERSHOOT_PCT:          hi = 100; break;
        case CBV_OPT_MAX_INTRA_BITRATE_PCT:  hi = 10000; break;
        case CBV_OPT_NOISE_SENSITIVITY:      hi = 6; break;
        case CBV_OPT_SHARPNESS:              hi = 7; break;
        case CBV_OPT_STATIC_THRESHOLD:       hi = 100000; break;
        case CBV_OPT_SCREEN_CONTENT:         hi = 1; break;
        case CBV_OPT_AQ_MODE:                hi = 4; only = VP9_ONLY; break;
        case CBV_OPT_FRAME_PARALLEL:         hi = 1; only = VP9_ONLY; break;
        case CBV_OPT_AUTO_ALT_REF:           hi = 1; only = VP9_ONLY; break;
        case CBV_OPT_TOKEN_PARTITIONS_LOG2:  hi = 3; only = VP8_ONLY; break;
        default: return fail(e, CBV_E_INVALID_ARGUMENT, "unknown option");
    }
    if (only != BOTH && only != e->codec_id)
        return fail(e, CBV_E_INVALID_ARGUMENT, only == VP9_ONLY ? "this option exists for VP9 only" : "this option exists for VP8 only");
    if (value < lo || value > hi || (option == CBV_OPT_COLOR_SPACE && value == 6 /* reserved */))
        return fail(e, CBV_E_INVALID_ARGUMENT, "option value out of range");
    e->option_set[option] = 1;
    e->option_value[option] = value;
    return CBV_OK;
}

/* Destroys a half-initialised libvpx context after a failed start; the encoder stays CREATED. */
static int32_t abandon_start(codebrix_vpx_encoder* e, int32_t code)
{
    if (e->codec_initialised) {
        vpx_codec_destroy(&e->codec);
        e->codec_initialised = 0;
    }
    memset(&e->codec, 0, sizeof e->codec);
    return code;
}

#define CBV_CONTROL(ctrl, val, what)                                                             \
    do {                                                                                         \
        const vpx_codec_err_t err_ = vpx_codec_control(&e->codec, ctrl, val);                    \
        if (err_ != VPX_CODEC_OK) { set_vpx_error(e, what); return abandon_start(e, map_start_error(err_)); } \
    } while (0)

CBV_EXPORT int32_t codebrix_vpx_encoder_start(codebrix_vpx_encoder* e)
{
    int vp9, lossless;
    int32_t rate_mode, quality, min_q, max_q;
    vpx_codec_iface_t* iface;
    vpx_codec_enc_cfg_t cfg;
    vpx_codec_err_t err;

    if (e == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(e);
    if (e->phase != CBV_PHASE_CREATED) return fail(e, CBV_E_INVALID_STATE, "start was already called");

    vp9 = e->codec_id == CBV_CODEC_VP9;
    lossless = option_or(e, CBV_OPT_LOSSLESS, 0);
    rate_mode = lossless ? CBV_RATE_CONSTANT_QUALITY : option_or(e, CBV_OPT_RATE_MODE, CBV_RATE_CONSTANT_QUALITY);
    quality = lossless ? 0 : option_or(e, CBV_OPT_QUALITY, CBV_DEFAULT_QUALITY);
    min_q = option_or(e, CBV_OPT_MIN_QUANTIZER, 0);
    max_q = option_or(e, CBV_OPT_MAX_QUANTIZER, 63);

    if (rate_mode != CBV_RATE_CONSTANT_QUALITY && !is_set(e, CBV_OPT_TARGET_BITRATE_KBPS))
        return fail(e, CBV_E_UNSUPPORTED, "this rate-control mode needs CBV_OPT_TARGET_BITRATE_KBPS");
    if (rate_mode == CBV_RATE_CONSTANT_QUALITY && (is_set(e, CBV_OPT_MIN_QUANTIZER) || is_set(e, CBV_OPT_MAX_QUANTIZER)))
        return fail(e, CBV_E_UNSUPPORTED, "constant quality and lossless take no quantizer bounds");
    if (min_q > max_q) return fail(e, CBV_E_UNSUPPORTED, "the minimum quantizer is above the maximum");
    if (rate_mode == CBV_RATE_CONSTRAINED_QUALITY && (quality < min_q || quality > max_q))
        return fail(e, CBV_E_UNSUPPORTED, "the quality level is outside the quantizer bounds");
    if (option_or(e, CBV_OPT_COLOR_SPACE, 0) == CBV_COLOR_SPACE_SRGB && e->layout != CBV_LAYOUT_I444)
        return fail(e, CBV_E_UNSUPPORTED, "the sRGB colour space needs 4:4:4 (CBV_LAYOUT_I444)");

    iface = vp9 ? vpx_codec_vp9_cx() : vpx_codec_vp8_cx();
    err = vpx_codec_enc_config_default(iface, &cfg, 0);
    if (err != VPX_CODEC_OK) {
        snprintf(e->last_error, sizeof e->last_error, "vpx_codec_enc_config_default: %s", vpx_codec_err_to_string(err));
        return map_start_error(err);
    }

    cfg.g_w = (unsigned int)e->width;
    cfg.g_h = (unsigned int)e->height;
    cfg.g_profile = vp9 && e->layout != CBV_LAYOUT_I420 ? 1u : 0u;
    cfg.g_bit_depth = VPX_BITS_8;
    cfg.g_input_bit_depth = 8;
    cfg.g_timebase.num = e->timebase_num;
    cfg.g_timebase.den = e->timebase_den;
    cfg.g_pass = VPX_RC_ONE_PASS;
    cfg.g_threads = (unsigned int)option_or(e, CBV_OPT_THREADS, 1);
    cfg.g_error_resilient = option_or(e, CBV_OPT_ERROR_RESILIENT, 0) ? VPX_ERROR_RESILIENT_DEFAULT : 0;
    cfg.g_lag_in_frames = e->deadline == CBV_DEADLINE_REALTIME ? 0u : (unsigned int)option_or(e, CBV_OPT_LAG_IN_FRAMES, vp9 ? 25 : 0);

    cfg.rc_dropframe_thresh = 0;   /* one packet per frame, always */
    cfg.rc_resize_allowed = 0;
    cfg.rc_min_quantizer = (unsigned int)min_q;
    cfg.rc_max_quantizer = (unsigned int)max_q;
    switch (rate_mode) {
        case CBV_RATE_CONSTRAINED_QUALITY: cfg.rc_end_usage = VPX_CQ; break;
        case CBV_RATE_VARIABLE_BITRATE:    cfg.rc_end_usage = VPX_VBR; break;
        case CBV_RATE_CONSTANT_BITRATE:    cfg.rc_end_usage = VPX_CBR; break;
        default:
            if (vp9) {
                cfg.rc_end_usage = VPX_Q;
            } else {
                cfg.rc_end_usage = VPX_VBR;
                cfg.rc_min_quantizer = cfg.rc_max_quantizer = (unsigned int)quality;
            }
            break;
    }
    cfg.rc_target_bitrate = rate_mode == CBV_RATE_CONSTANT_QUALITY
        ? (vp9 ? cfg.rc_target_bitrate : CBV_UNBOUNDED_KBPS)
        : (unsigned int)e->option_value[CBV_OPT_TARGET_BITRATE_KBPS];
    cfg.rc_buf_sz = (unsigned int)option_or(e, CBV_OPT_BUFFER_SIZE_MS, 6000);
    cfg.rc_buf_initial_sz = (unsigned int)option_or(e, CBV_OPT_BUFFER_INITIAL_MS, 4000);
    cfg.rc_buf_optimal_sz = (unsigned int)option_or(e, CBV_OPT_BUFFER_OPTIMAL_MS, 5000);
    if (is_set(e, CBV_OPT_UNDERSHOOT_PCT)) cfg.rc_undershoot_pct = (unsigned int)e->option_value[CBV_OPT_UNDERSHOOT_PCT];
    if (is_set(e, CBV_OPT_OVERSHOOT_PCT)) cfg.rc_overshoot_pct = (unsigned int)e->option_value[CBV_OPT_OVERSHOOT_PCT];

    cfg.kf_min_dist = 0;
    if (option_or(e, CBV_OPT_AUTOMATIC_KEY_FRAMES, 1)) {
        const int32_t distance = option_or(e, CBV_OPT_KEY_FRAME_MAX_DISTANCE, 128);
        cfg.kf_mode = VPX_KF_AUTO;
        cfg.kf_max_dist = (unsigned int)(distance <= 1 ? 0 : distance);
    } else {
        cfg.kf_mode = VPX_KF_DISABLED;
    }

    memset(&e->codec, 0, sizeof e->codec);
    err = vpx_codec_enc_init(&e->codec, iface, &cfg, 0);
    if (err != VPX_CODEC_OK) {
        set_vpx_error(e, "vpx_codec_enc_init");
        vpx_codec_destroy(&e->codec);
        memset(&e->codec, 0, sizeof e->codec);
        return map_start_error(err);
    }
    e->codec_initialised = 1;

    if (rate_mode == CBV_RATE_CONSTRAINED_QUALITY || (rate_mode == CBV_RATE_CONSTANT_QUALITY && vp9))
        CBV_CONTROL(VP8E_SET_CQ_LEVEL, (unsigned int)quality, "quality");
    if (is_set(e, CBV_OPT_CPU_USED))
        CBV_CONTROL(VP8E_SET_CPUUSED, (int)e->option_value[CBV_OPT_CPU_USED], "cpu-used");
    if (is_set(e, CBV_OPT_MAX_INTRA_BITRATE_PCT))
        CBV_CONTROL(VP8E_SET_MAX_INTRA_BITRATE_PCT, (unsigned int)e->option_value[CBV_OPT_MAX_INTRA_BITRATE_PCT], "max-intra-rate");
    if (is_set(e, CBV_OPT_SHARPNESS))
        CBV_CONTROL(VP8E_SET_SHARPNESS, (unsigned int)e->option_value[CBV_OPT_SHARPNESS], "sharpness");
    if (is_set(e, CBV_OPT_STATIC_THRESHOLD))
        CBV_CONTROL(VP8E_SET_STATIC_THRESHOLD, (unsigned int)e->option_value[CBV_OPT_STATIC_THRESHOLD], "static-thresh");

    if (vp9) {
        if (lossless)
            CBV_CONTROL(VP9E_SET_LOSSLESS, 1u, "lossless");
        if (is_set(e, CBV_OPT_ROW_MULTITHREADING))
            CBV_CONTROL(VP9E_SET_ROW_MT, (unsigned int)e->option_value[CBV_OPT_ROW_MULTITHREADING], "row-mt");
        if (is_set(e, CBV_OPT_TILE_COLUMNS_LOG2))
            CBV_CONTROL(VP9E_SET_TILE_COLUMNS, (int)e->option_value[CBV_OPT_TILE_COLUMNS_LOG2], "tile-columns");
        if (is_set(e, CBV_OPT_TILE_ROWS_LOG2))
            CBV_CONTROL(VP9E_SET_TILE_ROWS, (int)e->option_value[CBV_OPT_TILE_ROWS_LOG2], "tile-rows");
        if (is_set(e, CBV_OPT_NOISE_SENSITIVITY))
            CBV_CONTROL(VP9E_SET_NOISE_SENSITIVITY, (unsigned int)e->option_value[CBV_OPT_NOISE_SENSITIVITY], "noise-sensitivity");
        if (is_set(e, CBV_OPT_AQ_MODE))
            CBV_CONTROL(VP9E_SET_AQ_MODE, (unsigned int)e->option_value[CBV_OPT_AQ_MODE], "aq-mode");
        if (is_set(e, CBV_OPT_FRAME_PARALLEL))
            CBV_CONTROL(VP9E_SET_FRAME_PARALLEL_DECODING, (unsigned int)e->option_value[CBV_OPT_FRAME_PARALLEL], "frame-parallel");
        if (is_set(e, CBV_OPT_AUTO_ALT_REF))
            CBV_CONTROL(VP8E_SET_ENABLEAUTOALTREF, (unsigned int)e->option_value[CBV_OPT_AUTO_ALT_REF], "auto-alt-ref");
        if (option_or(e, CBV_OPT_SCREEN_CONTENT, 0))
            CBV_CONTROL(VP9E_SET_TUNE_CONTENT, (int)VP9E_CONTENT_SCREEN, "tune-content");
        CBV_CONTROL(VP9E_SET_COLOR_SPACE, (int)option_or(e, CBV_OPT_COLOR_SPACE, CBV_COLOR_SPACE_UNKNOWN), "color-space");
        CBV_CONTROL(VP9E_SET_COLOR_RANGE, (int)option_or(e, CBV_OPT_COLOR_RANGE, CBV_RANGE_LIMITED), "color-range");
    } else {
        if (is_set(e, CBV_OPT_NOISE_SENSITIVITY))
            CBV_CONTROL(VP8E_SET_NOISE_SENSITIVITY, (unsigned int)e->option_value[CBV_OPT_NOISE_SENSITIVITY], "noise-sensitivity");
        if (is_set(e, CBV_OPT_TOKEN_PARTITIONS_LOG2))
            CBV_CONTROL(VP8E_SET_TOKEN_PARTITIONS, (int)e->option_value[CBV_OPT_TOKEN_PARTITIONS_LOG2], "token-parts");
        if (option_or(e, CBV_OPT_SCREEN_CONTENT, 0))
            CBV_CONTROL(VP8E_SET_SCREEN_CONTENT_MODE, 1u, "screen-content-mode");
        CBV_CONTROL(VP8E_SET_ENABLEAUTOALTREF, 0u, "auto-alt-ref");
    }

    e->phase = CBV_PHASE_STARTED;
    return CBV_OK;
}

static unsigned long to_vpx_deadline(int32_t deadline)
{
    return deadline == CBV_DEADLINE_REALTIME ? VPX_DL_REALTIME
         : deadline == CBV_DEADLINE_BEST_QUALITY ? VPX_DL_BEST_QUALITY
         : VPX_DL_GOOD_QUALITY;
}

CBV_EXPORT int32_t codebrix_vpx_encoder_encode(
    codebrix_vpx_encoder* e,
    const uint8_t* y, int32_t y_stride_bytes,
    const uint8_t* u, int32_t u_stride_bytes,
    const uint8_t* v, int32_t v_stride_bytes,
    int64_t pts,
    int32_t force_key_frame)
{
    vpx_image_t img;
    vpx_img_fmt_t fmt;
    vpx_codec_err_t err;
    int64_t duration;
    int got;

    if (e == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(e);
    if (e->phase == CBV_PHASE_CREATED) return fail(e, CBV_E_INVALID_STATE, "encode before start");
    if (e->phase == CBV_PHASE_FLUSHED) return fail(e, CBV_E_INVALID_STATE, "encode after flush");
    if (y == NULL || u == NULL || v == NULL) return fail(e, CBV_E_INVALID_ARGUMENT, "null plane");
    if (y_stride_bytes < e->width) return fail(e, CBV_E_INVALID_ARGUMENT, "luma stride smaller than a row");
    if (u_stride_bytes < chroma_width(e) || v_stride_bytes < chroma_width(e))
        return fail(e, CBV_E_INVALID_ARGUMENT, "chroma stride smaller than a row");
    if (force_key_frame != 0 && force_key_frame != 1) return fail(e, CBV_E_INVALID_ARGUMENT, "force_key_frame must be 0 or 1");
    if (pts < 0) return fail(e, CBV_E_INVALID_ARGUMENT, "pts must not be negative");
    if (e->frames_submitted > 0 && pts <= e->last_pts)
        return fail(e, CBV_E_INVALID_ARGUMENT, "pts must be greater than the previous frame's pts");

    fmt = e->layout == CBV_LAYOUT_I444 ? VPX_IMG_FMT_I444 : e->layout == CBV_LAYOUT_I422 ? VPX_IMG_FMT_I422 : VPX_IMG_FMT_I420;
    if (vpx_img_wrap(&img, fmt, (unsigned int)e->width, (unsigned int)e->height, 1, (unsigned char*)y) == NULL)
        return fail(e, CBV_E_VPX_FAULT, "vpx_img_wrap failed");
    img.planes[VPX_PLANE_Y] = (unsigned char*)y;
    img.planes[VPX_PLANE_U] = (unsigned char*)u;
    img.planes[VPX_PLANE_V] = (unsigned char*)v;
    img.stride[VPX_PLANE_Y] = y_stride_bytes;
    img.stride[VPX_PLANE_U] = u_stride_bytes;
    img.stride[VPX_PLANE_V] = u_stride_bytes;
    img.cs = (vpx_color_space_t)option_or(e, CBV_OPT_COLOR_SPACE, CBV_COLOR_SPACE_UNKNOWN);
    img.range = (vpx_color_range_t)option_or(e, CBV_OPT_COLOR_RANGE, CBV_RANGE_LIMITED);

    if (u_stride_bytes != v_stride_bytes) {
        const size_t rows = (size_t)chroma_height(e), row = (size_t)chroma_width(e);
        const size_t needed = (size_t)u_stride_bytes * rows;
        size_t r;
        if (e->v_copy_size < needed) {
            uint8_t* grown = (uint8_t*)realloc(e->v_copy, needed);
            if (grown == NULL) return fail(e, CBV_E_OUT_OF_MEMORY, "out of memory (V plane copy)");
            e->v_copy = grown;
            e->v_copy_size = needed;
        }
        for (r = 0; r < rows; r++)
            memcpy(e->v_copy + r * (size_t)u_stride_bytes, v + r * (size_t)v_stride_bytes, row);
        img.planes[VPX_PLANE_V] = e->v_copy;
    }

    duration = e->frames_submitted > 0 ? pts - e->last_pts : 1;
    if (duration > 0x7FFFFFFF) duration = 1;
    err = vpx_codec_encode(&e->codec, &img, (vpx_codec_pts_t)pts, (unsigned long)duration,
                           force_key_frame ? VPX_EFLAG_FORCE_KF : 0, to_vpx_deadline(e->deadline));
    if (err != VPX_CODEC_OK) {
        set_vpx_error(e, "encode");
        return map_run_error(err);
    }
    e->frames_submitted++;
    e->last_pts = pts;
    return drain_codec(e, &got);
}

CBV_EXPORT int32_t codebrix_vpx_encoder_flush(codebrix_vpx_encoder* e)
{
    if (e == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(e);
    if (e->phase == CBV_PHASE_CREATED) return fail(e, CBV_E_INVALID_STATE, "flush before start");
    if (e->phase == CBV_PHASE_FLUSHED) return CBV_OK;
    e->phase = CBV_PHASE_FLUSHED;
    if (e->frames_submitted == 0) return CBV_OK;
    for (;;) {
        int got = 0;
        int32_t rc;
        const vpx_codec_err_t err = vpx_codec_encode(&e->codec, NULL, 0, 0, 0, to_vpx_deadline(e->deadline));
        if (err != VPX_CODEC_OK) {
            set_vpx_error(e, "flush");
            return map_run_error(err);
        }
        rc = drain_codec(e, &got);
        if (rc != CBV_OK) return rc;
        if (got == 0) return CBV_OK;
    }
}

/* ---- packets -------------------------------------------------------------------------------- */

CBV_EXPORT int32_t codebrix_vpx_encoder_pending_packets(codebrix_vpx_encoder* e)
{
    if (e == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(e);
    return e->packet_count - e->packet_head;
}

CBV_EXPORT int32_t codebrix_vpx_encoder_packet_info(
    codebrix_vpx_encoder* e, int32_t* out_length, int64_t* out_pts, int32_t* out_is_key_frame)
{
    const cbv_packet* p;
    if (e == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(e);
    if (out_length == NULL || out_pts == NULL || out_is_key_frame == NULL)
        return fail(e, CBV_E_INVALID_ARGUMENT, "null output pointer");
    if (e->packet_head >= e->packet_count) return fail(e, CBV_E_INVALID_STATE, "no packet pending");
    p = &e->packets[e->packet_head];
    *out_length = p->length;
    *out_pts = p->pts;
    *out_is_key_frame = p->is_key_frame;
    return CBV_OK;
}

CBV_EXPORT int32_t codebrix_vpx_encoder_read_packet(codebrix_vpx_encoder* e, uint8_t* destination, int32_t capacity)
{
    cbv_packet* p;
    int32_t length;
    if (e == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(e);
    if (e->packet_head >= e->packet_count) return fail(e, CBV_E_INVALID_STATE, "no packet pending");
    if (destination == NULL || capacity < 0) return fail(e, CBV_E_INVALID_ARGUMENT, "null destination or negative capacity");
    p = &e->packets[e->packet_head];
    if (capacity < p->length) return fail(e, CBV_E_BUFFER_TOO_SMALL, "destination smaller than the packet");
    length = p->length;
    memcpy(destination, p->data, (size_t)length);
    free(p->data);
    p->data = NULL;
    e->packet_head++;
    if (e->packet_head == e->packet_count) e->packet_head = e->packet_count = 0;
    return length;
}

/* ---- progress / diagnostics ----------------------------------------------------------------- */

CBV_EXPORT int64_t codebrix_vpx_encoder_frames_submitted(codebrix_vpx_encoder* e)
{
    if (e == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(e);
    return e->frames_submitted;
}

CBV_EXPORT int64_t codebrix_vpx_encoder_packets_produced(codebrix_vpx_encoder* e)
{
    if (e == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(e);
    return e->packets_produced;
}

CBV_EXPORT const char* codebrix_vpx_encoder_last_error(codebrix_vpx_encoder* e)
{
    return e == NULL ? "" : e->last_error;
}

CBV_EXPORT void codebrix_vpx_encoder_destroy(codebrix_vpx_encoder* e)
{
    int32_t i;
    if (e == NULL) return;
    if (e->codec_initialised) vpx_codec_destroy(&e->codec);
    for (i = e->packet_head; i < e->packet_count; i++) free(e->packets[i].data);
    free(e->packets);
    free(e->v_copy);
    free(e);
}
