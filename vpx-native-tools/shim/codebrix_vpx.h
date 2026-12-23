/*
 * codebrix_vpx.h - the fixed-ABI C surface of the codebrix_vpx native library.
 *
 * This is the ONLY contract between the managed CodeBrix.VideoEncoding.Vpx assembly and the native
 * library. It deliberately exposes no libvpx type, no C `long`, no struct and NO CALLBACK: every
 * parameter is an opaque handle, an int32_t, an int64_t, or a pointer to bytes, so one managed
 * DllImport set works on every RID (C `long` is 32-bit on Windows and 64-bit elsewhere).
 *
 * The library statically links libvpx (The WebM Project, BSD-3-Clause + the WebM additional patent
 * grant): the VP8 and VP9 ENCODERS and DECODERS, 8 bits per sample only (libvpx is built without
 * --enable-vp9-highbitdepth), and exports only the functions below.
 *
 * ENCODER. Frames go in as planar 8-bit samples; what comes out is one compressed packet per input
 * frame, in presentation order - exactly the bytes a container (WebM, MP4) stores as one video
 * packet. (VP9 folds a hidden alt-ref frame into the next shown frame's packet as a "superframe".)
 *   Lifecycle: create -> set_int32 (any number, any order) -> start -> encode ... -> flush -> destroy.
 *   After every encode and after flush, drain packets with pending_packets / packet_info / read_packet.
 *
 * DECODER. One packet goes in; at most one picture comes out, copied into memory the caller owns.
 *   Lifecycle: create -> decode -> (frame_info -> read_frame) ... -> destroy.
 *   Written for UNTRUSTED input: every frame header in a packet is read before libvpx sees the packet,
 *   and a picture above the frame-size limit is refused.
 *
 * Plane memory given to encode is only read during the call. Strides are in bytes.
 *
 * Threading: a handle may be used from one thread at a time. Different handles are independent.
 * libvpx's own worker threads are internal to a handle.
 */
#ifndef CODEBRIX_VPX_H
#define CODEBRIX_VPX_H

#include <stdint.h>

#if defined(_WIN32)
#  define CBV_EXPORT __declspec(dllexport)
#else
#  define CBV_EXPORT __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

/* ---- Versions ---------------------------------------------------------------------------- */

/* The version of THIS contract. The managed side refuses a library whose value differs. Bump it
 * whenever a function or constant below changes shape or meaning. */
#define CODEBRIX_VPX_API_VERSION 1

/* Returns CODEBRIX_VPX_API_VERSION of the loaded library. */
CBV_EXPORT int32_t codebrix_vpx_api_version(void);

/* Returns libvpx's own version string (vpx_codec_version_str(), e.g. "v1.17.0"). Static; never free. */
CBV_EXPORT const char* codebrix_vpx_library_version(void);

/* ---- Result codes ------------------------------------------------------------------------ */

/* Every int32_t-returning function returns 0 (CBV_OK), a non-negative count where documented, or one
 * of these negatives. Keep the numbers stable (bump the API version if one must change). */
#define CBV_OK                       0
#define CBV_E_INVALID_ARGUMENT      -1   /* null handle/pointer, or a value out of the documented range */
#define CBV_E_OUT_OF_MEMORY         -2
#define CBV_E_INVALID_STATE         -3   /* e.g. set_int32 after start, encode after flush, read with nothing pending */
#define CBV_E_UNSUPPORTED           -4   /* the encoder settings do not go together (see last_error) */
#define CBV_E_BUFFER_TOO_SMALL      -5   /* a destination capacity or stride is too small for the data */
#define CBV_E_VPX_FAULT             -6   /* any other libvpx failure (the text is in last_error) */
#define CBV_E_CORRUPT_DATA          -7   /* decoder: the packet is damaged, truncated or not this codec */
#define CBV_E_FRAME_TOO_LARGE       -8   /* decoder: a picture above the frame-size limit */
#define CBV_E_UNSUPPORTED_BITSTREAM -9   /* decoder: valid, but not decodable here: VP9 profile 2 or 3 (10/12-bit), or 4:4:0 */
#define CBV_E_NEEDS_KEY_FRAME      -10   /* decoder: decoding can only start (or restart, after an error) at a key frame */

/* ---- Constants ---------------------------------------------------------------------------- */

/* Codecs (codebrix_vpx_encoder_create, codebrix_vpx_decoder_create). */
#define CBV_CODEC_VP8                1
#define CBV_CODEC_VP9                2

/* Pixel layouts, always 8 bits per sample. */
#define CBV_LAYOUT_I420              0   /* planar 4:2:0 - U and V ((w+1)/2) x ((h+1)/2); VP8, and VP9 profile 0 */
#define CBV_LAYOUT_I422              1   /* planar 4:2:2 - U and V ((w+1)/2) x h;         VP9 profile 1 only     */
#define CBV_LAYOUT_I444              2   /* planar 4:4:4 - U and V full size;             VP9 profile 1 only     */

/* How much time the encoder may take (codebrix_vpx_encoder_create). libvpx's "deadline". */
#define CBV_DEADLINE_GOOD_QUALITY    0   /* VPX_DL_GOOD_QUALITY - files                                        */
#define CBV_DEADLINE_REALTIME        1   /* VPX_DL_REALTIME - live capture; lag-in-frames is forced to 0      */
#define CBV_DEADLINE_BEST_QUALITY    2   /* VPX_DL_BEST_QUALITY - very slow                                    */

/* Rate-control modes (CBV_OPT_RATE_MODE). */
#define CBV_RATE_CONSTANT_QUALITY    0   /* CBV_OPT_QUALITY only (the default). VP9: VPX_Q. VP8 has no such mode in one
                                            pass (libvpx accepts VPX_Q and then ignores the level), so the shim fixes the
                                            quantizer instead: min = max = CBV_OPT_QUALITY                              */
#define CBV_RATE_CONSTRAINED_QUALITY 1   /* VPX_CQ:  CBV_OPT_QUALITY + a CBV_OPT_TARGET_BITRATE_KBPS cap               */
#define CBV_RATE_VARIABLE_BITRATE    2   /* VPX_VBR: CBV_OPT_TARGET_BITRATE_KBPS                                      */
#define CBV_RATE_CONSTANT_BITRATE    3   /* VPX_CBR: CBV_OPT_TARGET_BITRATE_KBPS                                      */

/* VP9 colour spaces (CBV_OPT_COLOR_SPACE, and codebrix_vpx_decoder_frame_info): the bitstream's own numbers. */
#define CBV_COLOR_SPACE_UNKNOWN      0
#define CBV_COLOR_SPACE_BT601        1
#define CBV_COLOR_SPACE_BT709        2
#define CBV_COLOR_SPACE_SMPTE170     3
#define CBV_COLOR_SPACE_SMPTE240     4
#define CBV_COLOR_SPACE_BT2020       5
#define CBV_COLOR_SPACE_SRGB         7   /* the planes are G, B, R; I444 only */

/* Colour range (CBV_OPT_COLOR_RANGE, and codebrix_vpx_decoder_frame_info). */
#define CBV_RANGE_LIMITED            0
#define CBV_RANGE_FULL               1

/* Sizes. */
#define CBV_MAX_DIMENSION_VP8        16383   /* the bitstream's 14 bits */
#define CBV_MAX_DIMENSION_VP9        16384   /* the size limit libvpx is configured with (../generate-config.sh, --size-limit) */
#define CBV_MAX_ENCODER_SAMPLES_CHROMA_HEAVY 134217728   /* encoder, I422 and I444: width x height. libvpx computes its output
                                            buffer size in 32 bits, and a larger picture would overflow it              */
#define CBV_DEFAULT_FRAME_SIZE_LIMIT 67108864            /* decoder: 8192 x 8192 luma samples */

/*
 * Integer options for codebrix_vpx_encoder_set_int32. All are optional; unless a default is given
 * here, an unset option keeps libvpx's own value. Set before start only (CBV_E_INVALID_STATE
 * afterwards). An out-of-range value, or an option the codec does not have, is
 * CBV_E_INVALID_ARGUMENT at set time; a combination that does not work is CBV_E_UNSUPPORTED at
 * start time, with the explanation in last_error.
 */
#define CBV_OPT_CPU_USED                 1   /* VP8 -16..16, VP9 -9..9: higher = faster, lower quality. VP8 in REALTIME: 0..16 lets
                                                libvpx change the speed while it runs, according to the measured time; a negative
                                                value fixes it at its magnitude                                                   */
#define CBV_OPT_RATE_MODE                2   /* CBV_RATE_*; default CBV_RATE_CONSTANT_QUALITY                                     */
#define CBV_OPT_QUALITY                  3   /* 0..63 for the two quality modes (lower = better); default 31                      */
#define CBV_OPT_TARGET_BITRATE_KBPS      4   /* 1..2000000; required by CONSTRAINED_QUALITY, VARIABLE and CONSTANT_BITRATE       */
#define CBV_OPT_LOSSLESS                 5   /* VP9 only. 0/1; 1 = mathematically lossless; quality and bitrate are then ignored */
#define CBV_OPT_THREADS                  6   /* 1..64 worker threads; default 1                                                   */
#define CBV_OPT_ROW_MULTITHREADING       7   /* VP9 only. 0/1; default 0                                                          */
#define CBV_OPT_TILE_COLUMNS_LOG2        8   /* VP9 only. 0..6; an upper bound: a tile is at least 256 samples wide; default 6    */
#define CBV_OPT_TILE_ROWS_LOG2           9   /* VP9 only. 0..2; default 0                                                         */
#define CBV_OPT_LAG_IN_FRAMES           10   /* 0..25 look-ahead frames; default 25 for VP9, 0 for VP8; forced to 0 by REALTIME  */
#define CBV_OPT_KEY_FRAME_MAX_DISTANCE  11   /* 0..65535: the largest gap between automatic key frames; 0 and 1 = every frame a key
                                                frame; default 128                                                                */
#define CBV_OPT_AUTOMATIC_KEY_FRAMES    12   /* 0/1; default 1. 0 = only frame 0 and forced frames are key frames, and
                                                CBV_OPT_KEY_FRAME_MAX_DISTANCE is ignored                                         */
#define CBV_OPT_COLOR_SPACE             13   /* VP9 only. CBV_COLOR_SPACE_*; default UNKNOWN. SRGB needs I444                    */
#define CBV_OPT_COLOR_RANGE             14   /* VP9 only. CBV_RANGE_*; default LIMITED                                            */
#define CBV_OPT_ERROR_RESILIENT         15   /* 0/1; default 0. 1 = a lost packet does not damage the entropy state of later ones */
#define CBV_OPT_MIN_QUANTIZER           16   /* 0..63; default 0. Not with CONSTANT_QUALITY or lossless                          */
#define CBV_OPT_MAX_QUANTIZER           17   /* 0..63; default 63. Not with CONSTANT_QUALITY or lossless                         */
#define CBV_OPT_BUFFER_SIZE_MS          18   /* 1..60000: the decoder buffer the rate control models, in ms of the bitrate; 6000 */
#define CBV_OPT_BUFFER_INITIAL_MS       19   /* 0..60000; default 4000                                                            */
#define CBV_OPT_BUFFER_OPTIMAL_MS       20   /* 0..60000; default 5000                                                            */
#define CBV_OPT_UNDERSHOOT_PCT          21   /* 0..100                                                                            */
#define CBV_OPT_OVERSHOOT_PCT           22   /* 0..100                                                                            */
#define CBV_OPT_MAX_INTRA_BITRATE_PCT   23   /* 0..10000: largest key frame, in percent of the per-frame bitrate; 0 = no cap      */
#define CBV_OPT_NOISE_SENSITIVITY       24   /* 0..6 temporal denoising; default 0                                                */
#define CBV_OPT_SHARPNESS               25   /* 0..7; default 0                                                                   */
#define CBV_OPT_STATIC_THRESHOLD        26   /* 0..100000: blocks changing less than this are skipped; default 0                  */
#define CBV_OPT_SCREEN_CONTENT          27   /* 0/1; default 0. 1 = tuned for screen capture                                      */
#define CBV_OPT_AQ_MODE                 28   /* VP9 only. 0..4 adaptive quantization (3 = cyclic refresh, for real time)          */
#define CBV_OPT_FRAME_PARALLEL          29   /* VP9 only. 0/1; default 1                                                          */
#define CBV_OPT_AUTO_ALT_REF            30   /* VP9 only. 0/1; default 1; needs look-ahead. (VP8's alt-ref frames would come out as
                                                extra hidden packets, so they are never switched on)                              */
#define CBV_OPT_TOKEN_PARTITIONS_LOG2   31   /* VP8 only. 0..3; default 0. Lets a decoder use more threads                        */

/* ---- Encoder ----------------------------------------------------------------------------- */

typedef struct codebrix_vpx_encoder codebrix_vpx_encoder;

/*
 * Creates an encoder; libvpx is not initialised until codebrix_vpx_encoder_start.
 *   codec              CBV_CODEC_*
 *   width, height      1..CBV_MAX_DIMENSION_* each; odd sizes are fine. I422 and I444 also have
 *                      CBV_MAX_ENCODER_SAMPLES_CHROMA_HEAVY.
 *   layout             CBV_LAYOUT_*; VP8 takes I420 only
 *   timebase_num,      the unit of every pts, in seconds, as a fraction: pts * num / den seconds. For a
 *   timebase_den       constant frame rate fps_num/fps_den pass num = fps_den, den = fps_num and use the
 *                      frame index as pts. 1..1000000000 each.
 *   deadline           CBV_DEADLINE_*
 *   out_encoder        receives the handle on success, NULL on failure.
 * Returns CBV_OK or a CBV_E_* code.
 */
CBV_EXPORT int32_t codebrix_vpx_encoder_create(
    int32_t codec,
    int32_t width,
    int32_t height,
    int32_t layout,
    int32_t timebase_num,
    int32_t timebase_den,
    int32_t deadline,
    codebrix_vpx_encoder** out_encoder);

/* Sets one CBV_OPT_* integer option. Before start only. */
CBV_EXPORT int32_t codebrix_vpx_encoder_set_int32(
    codebrix_vpx_encoder* encoder,
    int32_t option,
    int32_t value);

/* Initialises libvpx with everything set so far. Exactly once, before the first encode. After a
 * failure the options may be changed and start called again. */
CBV_EXPORT int32_t codebrix_vpx_encoder_start(codebrix_vpx_encoder* encoder);

/*
 * Encodes one frame.
 *   y, u, v and strides    the planes, in the layout given to create
 *   pts                    presentation time in timebase units; not negative, and greater than the previous pts
 *   force_key_frame        1 = this frame is coded as a key frame; 0 = libvpx decides
 * Finished packets join the packet queue (possibly none yet while the look-ahead fills; possibly
 * more than one later). After flush: CBV_E_INVALID_STATE.
 */
CBV_EXPORT int32_t codebrix_vpx_encoder_encode(
    codebrix_vpx_encoder* encoder,
    const uint8_t* y, int32_t y_stride_bytes,
    const uint8_t* u, int32_t u_stride_bytes,
    const uint8_t* v, int32_t v_stride_bytes,
    int64_t pts,
    int32_t force_key_frame);

/* Ends the stream: codes every look-ahead frame and queues the remaining packets. Encode returns
 * CBV_E_INVALID_STATE afterwards. Flushing a never-encoded encoder queues nothing; a second flush
 * does nothing. */
CBV_EXPORT int32_t codebrix_vpx_encoder_flush(codebrix_vpx_encoder* encoder);

/* Number of packets waiting. Negative only for a null handle. */
CBV_EXPORT int32_t codebrix_vpx_encoder_pending_packets(codebrix_vpx_encoder* encoder);

/* Describes the OLDEST pending packet without removing it: its length in bytes, the pts of its frame and
 * whether it is a key frame. CBV_E_INVALID_STATE when nothing is pending. */
CBV_EXPORT int32_t codebrix_vpx_encoder_packet_info(
    codebrix_vpx_encoder* encoder,
    int32_t* out_length,
    int64_t* out_pts,
    int32_t* out_is_key_frame);

/* Copies the oldest pending packet into `destination` and removes it from the queue. Returns the number
 * of bytes copied, or a CBV_E_* code (CBV_E_BUFFER_TOO_SMALL leaves the packet queued). */
CBV_EXPORT int32_t codebrix_vpx_encoder_read_packet(
    codebrix_vpx_encoder* encoder,
    uint8_t* destination,
    int32_t capacity);

/* Frames accepted by encode so far. Negative only for a null handle. */
CBV_EXPORT int64_t codebrix_vpx_encoder_frames_submitted(codebrix_vpx_encoder* encoder);

/* Packets produced so far, read or not. Negative only for a null handle. */
CBV_EXPORT int64_t codebrix_vpx_encoder_packets_produced(codebrix_vpx_encoder* encoder);

/* Why the last call on this handle failed, or "" when it succeeded. Valid until the next call on it. */
CBV_EXPORT const char* codebrix_vpx_encoder_last_error(codebrix_vpx_encoder* encoder);

/* Releases everything, including libvpx's threads. NULL is ignored. */
CBV_EXPORT void codebrix_vpx_encoder_destroy(codebrix_vpx_encoder* encoder);

/* ---- Decoder ----------------------------------------------------------------------------- */

typedef struct codebrix_vpx_decoder codebrix_vpx_decoder;

/*
 * Creates a decoder.
 *   codec              CBV_CODEC_*
 *   threads            1..64 worker threads
 *   frame_size_limit   the largest picture accepted, as width x height in luma samples; 1 or more
 *                      (CBV_DEFAULT_FRAME_SIZE_LIMIT is the usual value). CBV_MAX_DIMENSION_* applies as well.
 */
CBV_EXPORT int32_t codebrix_vpx_decoder_create(
    int32_t codec,
    int32_t threads,
    int64_t frame_size_limit,
    codebrix_vpx_decoder** out_decoder);

/*
 * Decodes one packet.
 *   data, length       the packet; at least one byte
 *   out_has_frame      1 when a picture is ready (frame_info / read_frame), 0 when the packet shows none
 *                      (a packet holding only hidden frames)
 *
 * The size limit is enforced twice: every frame header of the packet - all frames of a VP9
 * superframe, and a VP9 inter frame that carries a new size, included - is checked before libvpx
 * sees the packet; and libvpx's own request for picture memory is checked against the size it has just
 * read, which covers frames no header scan can find (several VP9 frames packed together without an
 * index).
 *
 * After any failure except CBV_E_INVALID_ARGUMENT the decoder needs a key frame to go on:
 * packets are answered with CBV_E_NEEDS_KEY_FRAME until one arrives. A picture libvpx marks as built
 * on damaged data is reported as CBV_E_CORRUPT_DATA, never handed out.
 */
CBV_EXPORT int32_t codebrix_vpx_decoder_decode(
    codebrix_vpx_decoder* decoder,
    const uint8_t* data,
    int32_t length,
    int32_t* out_has_frame);

/* Describes the picture of the last decode call: size, CBV_LAYOUT_*, CBV_COLOR_SPACE_* (UNKNOWN for VP8)
 * and CBV_RANGE_*. CBV_E_INVALID_STATE when there is none. */
CBV_EXPORT int32_t codebrix_vpx_decoder_frame_info(
    codebrix_vpx_decoder* decoder,
    int32_t* out_width,
    int32_t* out_height,
    int32_t* out_layout,
    int32_t* out_color_space,
    int32_t* out_color_range);

/* Copies the picture of the last decode call into the caller's planes. Each capacity is in bytes and must
 * be at least stride * (rows - 1) + row length; CBV_E_BUFFER_TOO_SMALL otherwise, and nothing is
 * written. Not consumed: valid until the next decode. */
CBV_EXPORT int32_t codebrix_vpx_decoder_read_frame(
    codebrix_vpx_decoder* decoder,
    uint8_t* y, int32_t y_stride_bytes, int64_t y_capacity,
    uint8_t* u, int32_t u_stride_bytes, int64_t u_capacity,
    uint8_t* v, int32_t v_stride_bytes, int64_t v_capacity);

/* Why the last call on this handle failed, or "" when it succeeded. Valid until the next call on it. */
CBV_EXPORT const char* codebrix_vpx_decoder_last_error(codebrix_vpx_decoder* decoder);

/* Releases everything, including libvpx's threads. NULL is ignored. */
CBV_EXPORT void codebrix_vpx_decoder_destroy(codebrix_vpx_decoder* decoder);

#ifdef __cplusplus
}
#endif

#endif /* CODEBRIX_VPX_H */
