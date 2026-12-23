/*
 * codebrix_vpx_decoder.c - the decoder half of codebrix_vpx.h, over libvpx's VP8 and VP9 decoders.
 *
 * THE INPUT IS HOSTILE. A decoder is handed bytes from files and networks, so nothing a packet says is
 * believed before it has been checked:
 *
 *   1. scan_packet() reads every frame header before libvpx sees the packet. VP8: the key-frame
 *      header. VP9: each frame of a superframe (its index is parsed exactly as libvpx's
 *      vp9_parse_superframe_index does), and of each frame the profile, the chroma format and the
 *      size - also the size an INTER frame may carry, which vpx_codec_peek_stream_info() does not
 *      report. Oversized pictures, profiles 2 and 3 and 4:4:0 are refused here with a clear
 *      message, before anything is allocated.
 *   2. VP9 frames packed back to back WITHOUT an index cannot be found by a scan (where the second one
 *      starts is known only after decoding the first). For them get_frame_buffer(), the callback
 *      libvpx asks for picture memory, compares the size libvpx has just read with the limit
 *      (vp9_current_size.c) and refuses. libvpx has by then allocated its per-block tables for
 *      that size; the whole libvpx context is thrown away to give that memory back.
 *   3. libvpx itself is configured with --size-limit=16384x16384, which bounds step 2's tables.
 *   4. The decoded picture's size and format are checked once more before it is reported.
 *
 * SYNCHRONISATION. After any failure the reference pictures cannot be trusted, so the shim waits for a
 * key frame (VP9: or an intra-only frame, which libvpx also accepts) and answers
 * CBV_E_NEEDS_KEY_FRAME meanwhile. libvpx would otherwise go on and conceal, handing out damaged
 * pictures as if they were good. When libvpx itself reported the failure its context is destroyed, and a
 * new one made at the next key frame, so no state left behind by damaged data is ever used again.
 *
 * Pictures leave by copy, into memory whose stride and capacity the caller states: no libvpx pointer
 * ever crosses the boundary.
 */

#include "codebrix_vpx.h"

#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "vpx/vpx_decoder.h"
#include "vpx/vpx_frame_buffer.h"
#include "vpx/vp8dx.h"
#include "vp9_current_size.h"

#define CBV_ERROR_CAPACITY 1024

/* libvpx has 12 picture slots per decoder (FRAME_BUFFERS in vp9/common/vp9_onyxc_int.h: 8 references, 3 in
 * use by the current frame, 1 being decoded), so it never holds more than 12 of these at a time. */
#define CBV_BUFFER_POOL_SIZE (VP9_MAXIMUM_REF_BUFFERS + VPX_MAXIMUM_WORK_BUFFERS)

typedef struct cbv_buffer {
    uint8_t* data;
    size_t   size;
    int      in_use;
} cbv_buffer;

struct codebrix_vpx_decoder {
    int32_t codec_id, threads;
    int64_t frame_size_limit;

    int codec_initialised;
    vpx_codec_ctx_t codec;
    cbv_buffer buffers[CBV_BUFFER_POOL_SIZE];
    int limit_hit;                       /* get_frame_buffer refused a picture */
    int limit_width, limit_height;       /* ... of this size */

    int synchronised;                    /* a key frame has been decoded and nothing has failed since */
    const vpx_image_t* image;            /* the picture of the last decode; owned by libvpx */

    char last_error[CBV_ERROR_CAPACITY];
};

/* ---- small helpers -------------------------------------------------------------------------- */

static void clear_error(codebrix_vpx_decoder* d) { d->last_error[0] = '\0'; }

static int32_t fail(codebrix_vpx_decoder* d, int32_t code, const char* message)
{
    snprintf(d->last_error, sizeof d->last_error, "%s", message);
    return code;
}

static int32_t fail_size(codebrix_vpx_decoder* d, int width, int height)
{
    snprintf(d->last_error, sizeof d->last_error,
             "a %dx%d picture is above the frame-size limit (%lld luma samples, and at most %d samples per side)",
             width, height, (long long)d->frame_size_limit,
             d->codec_id == CBV_CODEC_VP8 ? CBV_MAX_DIMENSION_VP8 : CBV_MAX_DIMENSION_VP9);
    return CBV_E_FRAME_TOO_LARGE;
}

static int size_allowed(const codebrix_vpx_decoder* d, int width, int height)
{
    const int max = d->codec_id == CBV_CODEC_VP8 ? CBV_MAX_DIMENSION_VP8 : CBV_MAX_DIMENSION_VP9;
    return width <= max && height <= max && (int64_t)width * height <= d->frame_size_limit;
}

/* ---- the header scan ------------------------------------------------------------------------- */

typedef struct bit_reader {
    const uint8_t* data;
    size_t bit, bits;
    int overrun;
} bit_reader;

static int read_bits(bit_reader* r, int count)
{
    int value = 0;
    while (count-- > 0) {
        if (r->bit >= r->bits) { r->overrun = 1; return 0; }
        value = (value << 1) | ((r->data[r->bit >> 3] >> (7 - (r->bit & 7))) & 1);
        r->bit++;
    }
    return value;
}

/* VP9 bitstream specification, 6.2: uncompressed_header(), as far as the frame size. *starts = the
 * frame can start a stream (a key frame or an intra-only frame). */
static int32_t scan_vp9_frame(codebrix_vpx_decoder* d, const uint8_t* data, size_t length, int* starts)
{
    bit_reader r;
    int profile, key, show, error_resilient, intra_only = 0, width = 0, height = 0, has_size = 0;
    r.data = data;
    r.bit = 0;
    r.bits = length > (1u << 20) ? (size_t)8 << 20 : length * 8;
    r.overrun = 0;
    *starts = 0;

    if (read_bits(&r, 2) != 2) return fail(d, CBV_E_CORRUPT_DATA, "not a VP9 frame (no frame marker)");
    profile = read_bits(&r, 1);
    profile |= read_bits(&r, 1) << 1;
    if (profile > 2) profile += read_bits(&r, 1);
    if (profile > 1 && !r.overrun) {
        snprintf(d->last_error, sizeof d->last_error,
                 "VP9 profile %d (10- or 12-bit video) is not supported; profiles 0 and 1 are", profile);
        return CBV_E_UNSUPPORTED_BITSTREAM;
    }
    if (read_bits(&r, 1)) {              /* show_existing_frame: repeats a picture that passed already */
        read_bits(&r, 3);
        return r.overrun ? fail(d, CBV_E_CORRUPT_DATA, "truncated VP9 frame header") : CBV_OK;
    }
    key = !read_bits(&r, 1);
    show = read_bits(&r, 1);
    error_resilient = read_bits(&r, 1);
    if (!key) {
        intra_only = show ? 0 : read_bits(&r, 1);
        if (!error_resilient) read_bits(&r, 2);
    }
    if (key || intra_only) {
        if (read_bits(&r, 24) != 0x498342)
            return fail(d, CBV_E_CORRUPT_DATA, r.overrun ? "truncated VP9 frame header" : "invalid VP9 frame sync code");
        if (key || profile > 0) {
            const int color_space = read_bits(&r, 3);
            if (color_space != CBV_COLOR_SPACE_SRGB) {
                read_bits(&r, 1);
                if (profile == 1) {
                    const int subsampling_x = read_bits(&r, 1), subsampling_y = read_bits(&r, 1);
                    read_bits(&r, 1);
                    if (!r.overrun && subsampling_x == 0 && subsampling_y == 1)
                        return fail(d, CBV_E_UNSUPPORTED_BITSTREAM, "VP9 4:4:0 video is not supported; 4:2:0, 4:2:2 and 4:4:4 are");
                }
            } else if (profile == 1) {
                read_bits(&r, 1);
            }
        }
        if (intra_only) read_bits(&r, 8);
        has_size = 1;
        *starts = 1;
    } else {
        int i;
        read_bits(&r, 8 + 3 * 4);        /* refresh_frame_flags; three references with their sign bias */
        for (i = 0; i < 3 && !read_bits(&r, 1); i++) { }
        has_size = i == 3;               /* no reference supplies the size: it follows */
    }
    if (has_size) {
        width = read_bits(&r, 16) + 1;
        height = read_bits(&r, 16) + 1;
    }
    if (r.overrun) return fail(d, CBV_E_CORRUPT_DATA, "truncated VP9 frame header");
    if (has_size && !size_allowed(d, width, height)) return fail_size(d, width, height);
    return CBV_OK;
}

static int32_t scan_vp9_packet(codebrix_vpx_decoder* d, const uint8_t* data, size_t length, int* starts)
{
    const uint8_t marker = data[length - 1];
    if ((marker & 0xE0) == 0xC0) {
        const size_t frames = (size_t)(marker & 7) + 1, bytes = (size_t)((marker >> 3) & 3) + 1;
        const size_t index_length = 2 + bytes * frames;
        size_t position = 0, i, b;
        const uint8_t* p;
        if (length < index_length || data[length - index_length] != marker)
            return fail(d, CBV_E_CORRUPT_DATA, "damaged VP9 superframe index");
        p = data + length - index_length + 1;
        for (i = 0; i < frames; i++) {
            size_t size = 0;
            int frame_starts = 0;
            int32_t rc;
            for (b = 0; b < bytes; b++) size |= (size_t)*p++ << (8 * b);
            if (size == 0 || size > length - position) return fail(d, CBV_E_CORRUPT_DATA, "damaged VP9 superframe index");
            rc = scan_vp9_frame(d, data + position, size, &frame_starts);
            if (rc != CBV_OK) return rc;
            if (i == 0) *starts = frame_starts;
            position += size;
        }
        return CBV_OK;
    }
    return scan_vp9_frame(d, data, length, starts);
}

/* RFC 6386, 9.1: the frame tag, and for a key frame the start code and the 14-bit dimensions. */
static int32_t scan_vp8_packet(codebrix_vpx_decoder* d, const uint8_t* data, size_t length, int* starts)
{
    int width, height;
    *starts = 0;
    if (length < 3) return fail(d, CBV_E_CORRUPT_DATA, "truncated VP8 frame header");
    if (data[0] & 1) return CBV_OK;      /* an inter frame has no size of its own */
    if (length < 10) return fail(d, CBV_E_CORRUPT_DATA, "truncated VP8 key-frame header");
    if (data[3] != 0x9D || data[4] != 0x01 || data[5] != 0x2A) return fail(d, CBV_E_CORRUPT_DATA, "invalid VP8 key-frame start code");
    width = (data[6] | (data[7] << 8)) & 0x3FFF;
    height = (data[8] | (data[9] << 8)) & 0x3FFF;
    if (width == 0 || height == 0) return fail(d, CBV_E_CORRUPT_DATA, "a VP8 key frame without a size");
    if (!size_allowed(d, width, height)) return fail_size(d, width, height);
    *starts = 1;
    return CBV_OK;
}

/* ---- picture memory for VP9 ------------------------------------------------------------------ */

static int get_frame_buffer(void* priv, size_t min_size, vpx_codec_frame_buffer_t* fb)
{
    codebrix_vpx_decoder* d = (codebrix_vpx_decoder*)priv;
    int width = 0, height = 0, i;
    cbv_buffer* chosen = NULL;

    cbv_vp9_current_size(&d->codec, &width, &height);
    if (width < 1 || height < 1 || !size_allowed(d, width, height)) {
        d->limit_hit = 1;
        d->limit_width = width;
        d->limit_height = height;
        return -1;
    }
    for (i = 0; i < CBV_BUFFER_POOL_SIZE; i++) {
        cbv_buffer* b = &d->buffers[i];
        if (b->in_use) continue;
        if (chosen == NULL || (chosen->size < min_size && b->size > chosen->size)) chosen = b;
        if (chosen->size >= min_size) break;
    }
    if (chosen == NULL) return -1;
    if (chosen->size < min_size) {
        free(chosen->data);
        chosen->size = 0;
        chosen->data = (uint8_t*)calloc(1, min_size);
        if (chosen->data == NULL) return -1;
        chosen->size = min_size;
    }
    chosen->in_use = 1;
    fb->data = chosen->data;
    fb->size = chosen->size;
    fb->priv = chosen;
    return 0;
}

static int release_frame_buffer(void* priv, vpx_codec_frame_buffer_t* fb)
{
    (void)priv;
    if (fb->priv != NULL) ((cbv_buffer*)fb->priv)->in_use = 0;
    return 0;
}

/* ---- the libvpx context ---------------------------------------------------------------------- */

static void close_codec(codebrix_vpx_decoder* d)
{
    int i;
    d->image = NULL;
    d->synchronised = 0;
    if (d->codec_initialised) {
        vpx_codec_destroy(&d->codec);
        d->codec_initialised = 0;
    }
    memset(&d->codec, 0, sizeof d->codec);
    for (i = 0; i < CBV_BUFFER_POOL_SIZE; i++) free(d->buffers[i].data);
    memset(d->buffers, 0, sizeof d->buffers);
}

static int32_t open_codec(codebrix_vpx_decoder* d)
{
    vpx_codec_dec_cfg_t cfg;
    vpx_codec_err_t err;
    memset(&cfg, 0, sizeof cfg);
    cfg.threads = (unsigned int)d->threads;
    memset(&d->codec, 0, sizeof d->codec);
    err = vpx_codec_dec_init(&d->codec, d->codec_id == CBV_CODEC_VP9 ? vpx_codec_vp9_dx() : vpx_codec_vp8_dx(), &cfg, 0);
    if (err == VPX_CODEC_OK) {
        d->codec_initialised = 1;
        if (d->codec_id == CBV_CODEC_VP9)
            err = vpx_codec_set_frame_buffer_functions(&d->codec, get_frame_buffer, release_frame_buffer, d);
    }
    if (err != VPX_CODEC_OK) {
        close_codec(d);
        snprintf(d->last_error, sizeof d->last_error, "vpx_codec_dec_init: %s", vpx_codec_err_to_string(err));
        return err == VPX_CODEC_MEM_ERROR ? CBV_E_OUT_OF_MEMORY : CBV_E_VPX_FAULT;
    }
    return CBV_OK;
}

static int32_t fail_vpx(codebrix_vpx_decoder* d, vpx_codec_err_t err)
{
    const char* error = vpx_codec_err_to_string(err);
    const char* detail = vpx_codec_error_detail(&d->codec);
    if (detail != NULL && detail[0] != '\0') snprintf(d->last_error, sizeof d->last_error, "%s: %s", error, detail);
    else snprintf(d->last_error, sizeof d->last_error, "%s", error);
    /* vpx_reader_init() failing means a damaged first byte, but libvpx reports it as VPX_CODEC_MEM_ERROR,
     * "Failed to allocate bool decoder" (vp8/decoder/decodeframe.c, vp9/decoder/vp9_decodeframe.c). */
    if (err == VPX_CODEC_MEM_ERROR && detail != NULL && strstr(detail, "bool decoder") != NULL)
        return fail(d, CBV_E_CORRUPT_DATA, "damaged data (invalid start of an entropy-coded partition)");
    switch (err) {
        case VPX_CODEC_MEM_ERROR: return CBV_E_OUT_OF_MEMORY;
        case VPX_CODEC_UNSUP_FEATURE: return CBV_E_UNSUPPORTED_BITSTREAM;
        default: return CBV_E_CORRUPT_DATA;
    }
}

/* ---- the exported functions ------------------------------------------------------------------- */

CBV_EXPORT int32_t codebrix_vpx_decoder_create(
    int32_t codec, int32_t threads, int64_t frame_size_limit, codebrix_vpx_decoder** out_decoder)
{
    codebrix_vpx_decoder* d;
    int32_t rc;
    if (out_decoder == NULL) return CBV_E_INVALID_ARGUMENT;
    *out_decoder = NULL;
    if (codec != CBV_CODEC_VP8 && codec != CBV_CODEC_VP9) return CBV_E_INVALID_ARGUMENT;
    if (threads < 1 || threads > 64 || frame_size_limit < 1) return CBV_E_INVALID_ARGUMENT;
    d = (codebrix_vpx_decoder*)calloc(1, sizeof *d);
    if (d == NULL) return CBV_E_OUT_OF_MEMORY;
    d->codec_id = codec;
    d->threads = threads;
    d->frame_size_limit = frame_size_limit;
    rc = open_codec(d);
    if (rc != CBV_OK) { free(d); return rc; }
    *out_decoder = d;
    return CBV_OK;
}

static int32_t decode_checked(codebrix_vpx_decoder* d, const uint8_t* data, int32_t length, int starts)
{
    vpx_codec_iter_t iter = NULL;
    vpx_image_t* image;
    vpx_codec_err_t err;
    int corrupted = 0;

    if (!d->synchronised && !starts)
        return fail(d, CBV_E_NEEDS_KEY_FRAME, "decoding can only start, or go on after an error, at a key frame");
    if (!d->codec_initialised) {
        const int32_t rc = open_codec(d);
        if (rc != CBV_OK) return rc;
    }

    d->limit_hit = 0;
    err = vpx_codec_decode(&d->codec, data, (unsigned int)length, NULL, 0);
    if (d->limit_hit) {
        const int32_t rc = fail_size(d, d->limit_width, d->limit_height);
        close_codec(d);                  /* gives back the tables libvpx made for the refused size */
        return rc;
    }
    if (err != VPX_CODEC_OK) {
        const int32_t rc = fail_vpx(d, err);
        close_codec(d);
        return rc;
    }

    image = vpx_codec_get_frame(&d->codec, &iter);
    if (image == NULL) return CBV_OK;    /* only hidden frames */
    if (vpx_codec_control(&d->codec, VP8D_GET_FRAME_CORRUPTED, &corrupted) == VPX_CODEC_OK && corrupted) {
        close_codec(d);
        return fail(d, CBV_E_CORRUPT_DATA, "the picture is built on damaged data");
    }
    if (image->d_w < 1 || image->d_h < 1 || image->d_w > CBV_MAX_DIMENSION_VP9 || image->d_h > CBV_MAX_DIMENSION_VP9
        || !size_allowed(d, (int)image->d_w, (int)image->d_h))
        return fail_size(d, (int)image->d_w, (int)image->d_h);
    if (image->fmt != VPX_IMG_FMT_I420 && image->fmt != VPX_IMG_FMT_I422 && image->fmt != VPX_IMG_FMT_I444)
        return fail(d, CBV_E_UNSUPPORTED_BITSTREAM, "this chroma format is not supported; 4:2:0, 4:2:2 and 4:4:4 are");
    d->image = image;
    return CBV_OK;
}

CBV_EXPORT int32_t codebrix_vpx_decoder_decode(
    codebrix_vpx_decoder* d, const uint8_t* data, int32_t length, int32_t* out_has_frame)
{
    int32_t rc;
    int starts = 0;
    if (d == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(d);
    if (out_has_frame == NULL) return fail(d, CBV_E_INVALID_ARGUMENT, "null output pointer");
    *out_has_frame = 0;
    if (data == NULL || length < 1) return fail(d, CBV_E_INVALID_ARGUMENT, "an empty packet");
    d->image = NULL;

    rc = d->codec_id == CBV_CODEC_VP9 ? scan_vp9_packet(d, data, (size_t)length, &starts)
                                      : scan_vp8_packet(d, data, (size_t)length, &starts);
    if (rc == CBV_OK) rc = decode_checked(d, data, length, starts);
    d->synchronised = rc == CBV_OK;
    if (rc == CBV_OK) *out_has_frame = d->image != NULL;
    return rc;
}

static int32_t to_layout(const vpx_image_t* image)
{
    return image->fmt == VPX_IMG_FMT_I444 ? CBV_LAYOUT_I444 : image->fmt == VPX_IMG_FMT_I422 ? CBV_LAYOUT_I422 : CBV_LAYOUT_I420;
}

CBV_EXPORT int32_t codebrix_vpx_decoder_frame_info(
    codebrix_vpx_decoder* d, int32_t* out_width, int32_t* out_height, int32_t* out_layout,
    int32_t* out_color_space, int32_t* out_color_range)
{
    if (d == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(d);
    if (out_width == NULL || out_height == NULL || out_layout == NULL || out_color_space == NULL || out_color_range == NULL)
        return fail(d, CBV_E_INVALID_ARGUMENT, "null output pointer");
    if (d->image == NULL) return fail(d, CBV_E_INVALID_STATE, "no picture: the last packet showed none");
    *out_width = (int32_t)d->image->d_w;
    *out_height = (int32_t)d->image->d_h;
    *out_layout = to_layout(d->image);
    *out_color_space = d->codec_id == CBV_CODEC_VP9 ? (int32_t)d->image->cs : CBV_COLOR_SPACE_UNKNOWN;
    *out_color_range = d->codec_id == CBV_CODEC_VP9 && d->image->range == VPX_CR_FULL_RANGE ? CBV_RANGE_FULL : CBV_RANGE_LIMITED;
    return CBV_OK;
}

static int fits(const uint8_t* plane, int32_t stride, int64_t capacity, int32_t row, int32_t rows)
{
    return plane != NULL && stride >= row && capacity >= (int64_t)stride * (rows - 1) + row;
}

static void copy_plane(uint8_t* to, int32_t to_stride, const uint8_t* from, int from_stride, int32_t row, int32_t rows)
{
    int32_t r;
    for (r = 0; r < rows; r++)
        memcpy(to + (size_t)r * (size_t)to_stride, from + (ptrdiff_t)r * from_stride, (size_t)row);
}

CBV_EXPORT int32_t codebrix_vpx_decoder_read_frame(
    codebrix_vpx_decoder* d,
    uint8_t* y, int32_t y_stride_bytes, int64_t y_capacity,
    uint8_t* u, int32_t u_stride_bytes, int64_t u_capacity,
    uint8_t* v, int32_t v_stride_bytes, int64_t v_capacity)
{
    int32_t width, height, chroma_width, chroma_height, layout;
    if (d == NULL) return CBV_E_INVALID_ARGUMENT;
    clear_error(d);
    if (d->image == NULL) return fail(d, CBV_E_INVALID_STATE, "no picture: the last packet showed none");
    if (y == NULL || u == NULL || v == NULL) return fail(d, CBV_E_INVALID_ARGUMENT, "null plane");
    layout = to_layout(d->image);
    width = (int32_t)d->image->d_w;
    height = (int32_t)d->image->d_h;
    chroma_width = layout == CBV_LAYOUT_I444 ? width : (width + 1) / 2;
    chroma_height = layout == CBV_LAYOUT_I420 ? (height + 1) / 2 : height;
    if (!fits(y, y_stride_bytes, y_capacity, width, height)
        || !fits(u, u_stride_bytes, u_capacity, chroma_width, chroma_height)
        || !fits(v, v_stride_bytes, v_capacity, chroma_width, chroma_height))
        return fail(d, CBV_E_BUFFER_TOO_SMALL, "a destination plane is too small for the picture");
    copy_plane(y, y_stride_bytes, d->image->planes[VPX_PLANE_Y], d->image->stride[VPX_PLANE_Y], width, height);
    copy_plane(u, u_stride_bytes, d->image->planes[VPX_PLANE_U], d->image->stride[VPX_PLANE_U], chroma_width, chroma_height);
    copy_plane(v, v_stride_bytes, d->image->planes[VPX_PLANE_V], d->image->stride[VPX_PLANE_V], chroma_width, chroma_height);
    return CBV_OK;
}

CBV_EXPORT const char* codebrix_vpx_decoder_last_error(codebrix_vpx_decoder* d)
{
    return d == NULL ? "" : d->last_error;
}

CBV_EXPORT void codebrix_vpx_decoder_destroy(codebrix_vpx_decoder* d)
{
    if (d == NULL) return;
    close_codec(d);
    free(d);
}
