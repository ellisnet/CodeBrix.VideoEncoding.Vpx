/*
 * smoke-test.c - the load-and-run verification program for the codebrix_vpx native library
 *
 * Every platform's gate builds it through shim/CMakeLists.txt (-DCBV_BUILD_SMOKE_TEST=ON -> target
 * codebrix_vpx_smoke) and runs it against the STAGED (stripped, about-to-be-shipped) library, so the bytes
 * that are tested are the bytes that ship:
 *
 *     ./codebrix_vpx_smoke <path-to-library> [ivf-output-prefix]
 *
 * It loads the library the way .NET's DllImport does (dlopen / LoadLibrary, by path), resolves every entry
 * point of codebrix_vpx.h by name, and links no libvpx. Checked:
 *
 *   1. api_version and library_version.
 *   2. Round trips - VP8, VP9 4:2:0, 4:2:2, 4:4:4, odd sizes, real time, constant bitrate, threads and tiles:
 *      packets == frames; pts in order; the forced key frame is one and the flags are right; every
 *      packet decodes to one picture of the right size, layout and colour tags, close to the source (PSNR).
 *   3. VP9 lossless: every sample identical.
 *   4. Key-frame distance 1; automatic key frames off.
 *   5. U and V with different strides give the same packets as equal strides.
 *   6. The size limit: a key frame, a superframe whose second frame is too large, an inter frame that carries a
 *      new size, and frames packed BACK TO BACK without an index (which only the frame-buffer callback can stop -
 *      see vp9_current_size.c). The decoder works again at the next key frame.
 *   7. Refusals: VP9 profiles 2 and 3, 4:4:0, garbage, starting on an inter frame.
 *   8. Damaged input: every packet of a stream truncated and corrupted in many (reproducible) ways. Any
 *      result code is fine; a crash is not.
 *   9. The contract's error paths, for both handles.
 *  10. With a prefix argument, each round trip's packets are also written as <prefix>-<name>.ivf.
 * Exit code 0 means every check passed ("SMOKE TEST PASSED"); anything else names what failed.
 */

#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#if defined(_WIN32)
#  define WIN32_LEAN_AND_MEAN
#  include <windows.h>
typedef HMODULE lib_handle;
static lib_handle lib_open(const char* path) { return LoadLibraryA(path); }
static void* lib_sym(lib_handle h, const char* name) { return (void*)GetProcAddress(h, name); }
#else
#  include <dlfcn.h>
typedef void* lib_handle;
static lib_handle lib_open(const char* path) { return dlopen(path, RTLD_NOW | RTLD_LOCAL); }
static void* lib_sym(lib_handle h, const char* name) { return dlsym(h, name); }
#endif

/* The constants only; every function is called through a pointer resolved by name. */
#include "codebrix_vpx.h"

typedef codebrix_vpx_encoder enc;
typedef codebrix_vpx_decoder dec;

static int32_t     (*p_api_version)(void);
static const char* (*p_library_version)(void);
static int32_t     (*p_ecreate)(int32_t, int32_t, int32_t, int32_t, int32_t, int32_t, int32_t, enc**);
static int32_t     (*p_eset)(enc*, int32_t, int32_t);
static int32_t     (*p_estart)(enc*);
static int32_t     (*p_eencode)(enc*, const uint8_t*, int32_t, const uint8_t*, int32_t, const uint8_t*, int32_t, int64_t, int32_t);
static int32_t     (*p_eflush)(enc*);
static int32_t     (*p_epending)(enc*);
static int32_t     (*p_einfo)(enc*, int32_t*, int64_t*, int32_t*);
static int32_t     (*p_eread)(enc*, uint8_t*, int32_t);
static int64_t     (*p_eframes)(enc*);
static int64_t     (*p_epackets)(enc*);
static const char* (*p_eerror)(enc*);
static void        (*p_edestroy)(enc*);
static int32_t     (*p_dcreate)(int32_t, int32_t, int64_t, dec**);
static int32_t     (*p_ddecode)(dec*, const uint8_t*, int32_t, int32_t*);
static int32_t     (*p_dinfo)(dec*, int32_t*, int32_t*, int32_t*, int32_t*, int32_t*);
static int32_t     (*p_dread)(dec*, uint8_t*, int32_t, int64_t, uint8_t*, int32_t, int64_t, uint8_t*, int32_t, int64_t);
static const char* (*p_derror)(dec*);
static void        (*p_ddestroy)(dec*);

static int failures = 0, checks = 0;

#define CHECK(cond, ...) do { checks++; if (!(cond)) { fprintf(stderr, "FAIL: "); fprintf(stderr, __VA_ARGS__); fprintf(stderr, "\n"); failures++; } \
                              else { printf("ok:   "); printf(__VA_ARGS__); printf("\n"); } } while (0)
/* Counted, but printed only when it fails (per-packet loops). */
#define QUIET_CHECK(cond, ...) do { checks++; if (!(cond)) { fprintf(stderr, "FAIL: "); fprintf(stderr, __VA_ARGS__); fprintf(stderr, "\n"); failures++; } } while (0)

static void* xmalloc(size_t n)
{
    void* p = malloc(n ? n : 1);
    if (p == NULL) { fprintf(stderr, "FAIL: out of memory in the test itself\n"); exit(1); }
    return p;
}

/* ---- pictures ------------------------------------------------------------------------------- */

typedef struct picture { int w, h, layout, cw, ch; uint8_t *y, *u, *v; } picture;

static picture new_picture(int w, int h, int layout)
{
    picture p;
    p.w = w; p.h = h; p.layout = layout;
    p.cw = layout == CBV_LAYOUT_I444 ? w : (w + 1) / 2;
    p.ch = layout == CBV_LAYOUT_I420 ? (h + 1) / 2 : h;
    p.y = (uint8_t*)xmalloc((size_t)w * h);
    p.u = (uint8_t*)xmalloc((size_t)p.cw * p.ch);
    p.v = (uint8_t*)xmalloc((size_t)p.cw * p.ch);
    return p;
}

static void free_picture(picture* p) { free(p->y); free(p->u); free(p->v); }

/* A moving gradient with a box moving across it. */
static void draw(picture* p, int t)
{
    int x, y;
    const int bx = (t * 5) % (p->w > 40 ? p->w - 32 : 1), by = p->h / 3;
    for (y = 0; y < p->h; y++)
        for (x = 0; x < p->w; x++)
            p->y[y * p->w + x] = x >= bx && x < bx + 32 && y >= by && y < by + 32 ? 220 : (uint8_t)(32 + ((x + y + 2 * t) % 160));
    for (y = 0; y < p->ch; y++)
        for (x = 0; x < p->cw; x++) {
            p->u[y * p->cw + x] = (uint8_t)(64 + (x * 128) / p->cw);
            p->v[y * p->cw + x] = (uint8_t)(64 + (y * 128) / p->ch);
        }
}

static double plane_psnr(const uint8_t* a, const uint8_t* b, size_t n)
{
    double sum = 0;
    size_t i;
    for (i = 0; i < n; i++) { const double d = (double)a[i] - b[i]; sum += d * d; }
    return sum == 0 ? 100.0 : 10.0 * log10(255.0 * 255.0 * (double)n / sum);
}

static double psnr(const picture* a, const picture* b)
{
    const double y = plane_psnr(a->y, b->y, (size_t)a->w * a->h);
    const double u = plane_psnr(a->u, b->u, (size_t)a->cw * a->ch), v = plane_psnr(a->v, b->v, (size_t)a->cw * a->ch);
    const double c = u < v ? u : v;
    return y < c ? y : c;
}

/* ---- streams -------------------------------------------------------------------------------- */

typedef struct packet { uint8_t* data; int length; int64_t pts; int key; } packet;
typedef struct stream { packet* p; int count, capacity; } stream;

static void add_packet(stream* s, uint8_t* data, int length, int64_t pts, int key)
{
    if (s->count == s->capacity) {
        packet* grown;
        s->capacity = s->capacity ? s->capacity * 2 : 64;
        grown = (packet*)xmalloc((size_t)s->capacity * sizeof(packet));
        if (s->count) memcpy(grown, s->p, (size_t)s->count * sizeof(packet));
        free(s->p);
        s->p = grown;
    }
    s->p[s->count].data = data; s->p[s->count].length = length;
    s->p[s->count].pts = pts; s->p[s->count].key = key;
    s->count++;
}

static void free_stream(stream* s)
{
    int i;
    for (i = 0; i < s->count; i++) free(s->p[i].data);
    free(s->p);
    memset(s, 0, sizeof *s);
}

static void drain(enc* e, stream* s)
{
    while (p_epending(e) > 0) {
        int32_t length = 0, key = -1;
        int64_t pts = -1;
        uint8_t* data;
        const int32_t rc = p_einfo(e, &length, &pts, &key);
        QUIET_CHECK(rc == CBV_OK && length > 0, "packet_info: %d, length %d", rc, length);
        if (rc != CBV_OK || length <= 0) return;
        data = (uint8_t*)xmalloc((size_t)length);
        QUIET_CHECK(p_eread(e, data, length) == length, "read_packet copies the whole packet");
        add_packet(s, data, length, pts, key);
    }
}

typedef struct config {
    const char* name;
    int codec, w, h, layout, deadline, frames, forced_key;
    int options[12][2];        /* ends with option 0 */
    double min_psnr;
} config;

/* Encodes c->frames drawn pictures. extra_v_stride != 0 gives V its own stride. */
static stream encode_stream(const config* c, int extra_v_stride)
{
    stream s;
    enc* e = NULL;
    picture p = new_picture(c->w, c->h, c->layout);
    uint8_t* v = (uint8_t*)xmalloc((size_t)(p.cw + extra_v_stride) * p.ch);
    int32_t rc;
    int i, r;
    memset(&s, 0, sizeof s);
    rc = p_ecreate(c->codec, c->w, c->h, c->layout, 1, 30, c->deadline, &e);
    CHECK(rc == CBV_OK && e != NULL, "%s: create", c->name);
    if (e == NULL) { free_picture(&p); free(v); return s; }
    for (i = 0; c->options[i][0] != 0; i++) {
        rc = p_eset(e, c->options[i][0], c->options[i][1]);
        QUIET_CHECK(rc == CBV_OK, "%s: option %d = %d: %d (%s)", c->name, c->options[i][0], c->options[i][1], rc, p_eerror(e));
    }
    rc = p_estart(e);
    CHECK(rc == CBV_OK, "%s: start %s", c->name, p_eerror(e));
    for (i = 0; rc == CBV_OK && i < c->frames; i++) {
        draw(&p, i);
        for (r = 0; r < p.ch; r++) memcpy(v + (size_t)r * (p.cw + extra_v_stride), p.v + (size_t)r * p.cw, (size_t)p.cw);
        rc = p_eencode(e, p.y, p.w, p.u, p.cw, v, p.cw + extra_v_stride, i, i == c->forced_key);
        QUIET_CHECK(rc == CBV_OK, "%s: encode frame %d: %d (%s)", c->name, i, rc, p_eerror(e));
        if (c->deadline == CBV_DEADLINE_REALTIME)
            QUIET_CHECK(p_epending(e) == 1, "%s: real time gives one packet per frame at once", c->name);
        drain(e, &s);
    }
    rc = p_eflush(e);
    QUIET_CHECK(rc == CBV_OK, "%s: flush: %d (%s)", c->name, rc, p_eerror(e));
    drain(e, &s);
    CHECK(s.count == c->frames && p_eframes(e) == c->frames && p_epackets(e) == c->frames,
          "%s: %d packets for %d frames", c->name, s.count, c->frames);
    p_edestroy(e);
    free_picture(&p);
    free(v);
    return s;
}

static int read_picture(dec* d, picture* out)
{
    int32_t w = 0, h = 0, layout = -1, cs = -1, range = -1;
    if (p_dinfo(d, &w, &h, &layout, &cs, &range) != CBV_OK) return 0;
    *out = new_picture(w, h, layout);
    if (p_dread(d, out->y, w, (int64_t)w * h, out->u, out->cw, (int64_t)out->cw * out->ch,
                out->v, out->cw, (int64_t)out->cw * out->ch) != CBV_OK) { free_picture(out); return 0; }
    return 1;
}

static void put32(FILE* f, uint32_t v) { fputc(v & 255, f); fputc((v >> 8) & 255, f); fputc((v >> 16) & 255, f); fputc((v >> 24) & 255, f); }

static void write_ivf(const char* prefix, const config* c, const stream* s)
{
    char path[1024];
    FILE* f;
    int i;
    snprintf(path, sizeof path, "%s-%s.ivf", prefix, c->name);
    f = fopen(path, "wb");
    if (f == NULL) return;
    fwrite("DKIF\0\0\40\0", 1, 8, f);
    fwrite(c->codec == CBV_CODEC_VP8 ? "VP80" : "VP90", 1, 4, f);
    fputc(c->w & 255, f); fputc(c->w >> 8, f); fputc(c->h & 255, f); fputc(c->h >> 8, f);
    put32(f, 30); put32(f, 1); put32(f, (uint32_t)s->count); put32(f, 0);
    for (i = 0; i < s->count; i++) {
        put32(f, (uint32_t)s->p[i].length); put32(f, (uint32_t)s->p[i].pts); put32(f, 0);
        fwrite(s->p[i].data, 1, (size_t)s->p[i].length, f);
    }
    fclose(f);
}

static int option_of(const config* c, int option, int fallback)
{
    int i;
    for (i = 0; c->options[i][0] != 0; i++) if (c->options[i][0] == option) return c->options[i][1];
    return fallback;
}

static void round_trip(const config* c, const char* prefix)
{
    stream s = encode_stream(c, 0);
    dec* d = NULL;
    picture source = new_picture(c->w, c->h, c->layout);
    double worst = 1000;
    int i, bytes = 0, good = 0;
    int32_t rc = p_dcreate(c->codec, option_of(c, CBV_OPT_THREADS, 1), CBV_DEFAULT_FRAME_SIZE_LIMIT, &d);
    CHECK(rc == CBV_OK, "%s: decoder create", c->name);
    for (i = 0; rc == CBV_OK && i < s.count; i++) {
        int32_t has = 0, w = 0, h = 0, layout = -1, cs = -1, range = -1;
        picture out;
        double q;
        bytes += s.p[i].length;
        QUIET_CHECK(s.p[i].pts == i, "%s: packet %d has pts %d", c->name, i, (int)s.p[i].pts);
        if (i == 0 || i == c->forced_key) QUIET_CHECK(s.p[i].key == 1, "%s: packet %d is a key frame", c->name, i);
        rc = p_ddecode(d, s.p[i].data, s.p[i].length, &has);
        QUIET_CHECK(rc == CBV_OK && has == 1, "%s: decode packet %d: %d, picture %d (%s)", c->name, i, rc, has, p_derror(d));
        if (rc != CBV_OK || !has) break;
        p_dinfo(d, &w, &h, &layout, &cs, &range);
        QUIET_CHECK(w == c->w && h == c->h && layout == c->layout, "%s: picture %d is %dx%d layout %d", c->name, i, w, h, layout);
        QUIET_CHECK(cs == option_of(c, CBV_OPT_COLOR_SPACE, 0) && range == option_of(c, CBV_OPT_COLOR_RANGE, 0),
                    "%s: picture %d has colour space %d range %d", c->name, i, cs, range);
        if (w != c->w || h != c->h || layout != c->layout || !read_picture(d, &out)) break;
        draw(&source, i);
        q = psnr(&source, &out);
        if (q < worst) worst = q;
        free_picture(&out);
        good++;
    }
    CHECK(good == c->frames && worst >= c->min_psnr, "%s: %d pictures, %d bytes, worst plane %.1f dB (at least %.0f)",
          c->name, good, bytes, worst, c->min_psnr);
    if (prefix != NULL) write_ivf(prefix, c, &s);
    p_ddestroy(d);
    free_picture(&source);
    free_stream(&s);
}

/* ---- hand-made VP9 headers ------------------------------------------------------------------ */

typedef struct writer { uint8_t b[64]; int bit; } writer;
static void put(writer* w, int count, unsigned value)
{
    while (count-- > 0) {
        if ((value >> count) & 1) w->b[w->bit >> 3] |= (uint8_t)(128 >> (w->bit & 7));
        w->bit++;
    }
}

static int32_t decode_header(const writer* w, char* text, size_t capacity)
{
    dec* d = NULL;
    int32_t has = 0, rc;
    p_dcreate(CBV_CODEC_VP9, 1, 1280 * 720, &d);
    rc = p_ddecode(d, w->b, (int32_t)sizeof w->b, &has);
    snprintf(text, capacity, "%s", p_derror(d));
    p_ddestroy(d);
    return rc;
}

static uint32_t random_state = 2463534242u;
static uint32_t next_random(void)
{
    random_state ^= random_state << 13; random_state ^= random_state >> 17; random_state ^= random_state << 5;
    return random_state;
}

/* Rounds of damage; a sanitizer build can ask for more (-DCBV_DAMAGE_ROUNDS=...). */
#ifndef CBV_DAMAGE_ROUNDS
#  define CBV_DAMAGE_ROUNDS 40
#endif

/* For every packet: the undamaged packets before it (so that the decoder is in step), then a damaged copy. */
static void damaged_input(const char* name, int codec, const stream* s, int threads)
{
    dec* d = NULL;
    int round, i, j, k, decoded = 0, refused = 0, unexpected = 0;
    p_dcreate(codec, threads, 1280 * 720, &d);
    for (round = 0; round < CBV_DAMAGE_ROUNDS; round++)
        for (i = 0; i < s->count; i++) {
            const uint32_t kind = next_random() % 4;
            int32_t has = 0, rc;
            int length = s->p[i].length;
            uint8_t* copy;
            for (j = 0; j < i; j++) if (p_ddecode(d, s->p[j].data, s->p[j].length, &has) != CBV_OK || !has) unexpected++;
            if (kind == 0) length = 1 + (int)(next_random() % (uint32_t)length);
            copy = (uint8_t*)xmalloc((size_t)length);        /* exactly as long as the packet, for memory checkers */
            memcpy(copy, s->p[i].data, (size_t)length);
            if (kind == 1 || kind == 2) for (k = 0; k < (int)kind * 2; k++) copy[next_random() % (uint32_t)length] ^= (uint8_t)(1u << (next_random() & 7));
            if (kind == 3) for (k = 0; k < 4; k++) copy[next_random() % (uint32_t)(length < 24 ? length : 24)] = (uint8_t)next_random();
            rc = p_ddecode(d, copy, length, &has);
            free(copy);
            if (rc == CBV_OK) {
                picture out;
                decoded++;
                if (has) { if (read_picture(d, &out)) free_picture(&out); else unexpected++; }
            } else {
                refused++;
                if (rc != CBV_E_CORRUPT_DATA && rc != CBV_E_FRAME_TOO_LARGE && rc != CBV_E_UNSUPPORTED_BITSTREAM && rc != CBV_E_NEEDS_KEY_FRAME) unexpected++;
                if (p_derror(d)[0] == '\0') unexpected++;
            }
        }
    CHECK(refused > 0 && unexpected == 0, "%s: %d damaged packets decoded, %d refused, no crash, and decoding went on after each",
          name, decoded, refused);
    p_ddestroy(d);
}

/* ---- the size limit --------------------------------------------------------------------------- */

static void size_limit(void)
{
    static const config small_config = { "limit-small", CBV_CODEC_VP9, 64, 64, CBV_LAYOUT_I420, CBV_DEADLINE_REALTIME, 2, -1, { { CBV_OPT_CPU_USED, 8 } }, 0 };
    static const config large_config = { "limit-large", CBV_CODEC_VP9, 320, 240, CBV_LAYOUT_I420, CBV_DEADLINE_REALTIME, 1, -1, { { CBV_OPT_CPU_USED, 8 } }, 0 };
    static const config vp8_config = { "limit-vp8", CBV_CODEC_VP8, 320, 240, CBV_LAYOUT_I420, CBV_DEADLINE_REALTIME, 1, -1, { { CBV_OPT_CPU_USED, -8 } }, 0 };
    stream small_stream = encode_stream(&small_config, 0), large_stream = encode_stream(&large_config, 0), vp8 = encode_stream(&vp8_config, 0);
    dec* d = NULL;
    int32_t has = 0, w = 0, h = 0, layout, cs, range;
    uint8_t* both;
    int a, b, n, indexed;
    writer x;
    char text[256];

    if (small_stream.count < 2 || large_stream.count < 1 || vp8.count < 1) { CHECK(0, "size limit: no streams"); return; }
    a = small_stream.p[0].length; b = large_stream.p[0].length;

    p_dcreate(CBV_CODEC_VP8, 1, 320 * 240 - 1, &d);
    CHECK(p_ddecode(d, vp8.p[0].data, vp8.p[0].length, &has) == CBV_E_FRAME_TOO_LARGE && !has, "VP8 key frame above the limit is refused: %s", p_derror(d));
    p_ddestroy(d);
    p_dcreate(CBV_CODEC_VP8, 1, 320 * 240, &d);
    CHECK(p_ddecode(d, vp8.p[0].data, vp8.p[0].length, &has) == CBV_OK && has, "VP8 key frame exactly at the limit decodes");
    p_ddestroy(d);
    p_dcreate(CBV_CODEC_VP9, 1, 320 * 240 - 1, &d);
    CHECK(p_ddecode(d, large_stream.p[0].data, b, &has) == CBV_E_FRAME_TOO_LARGE && !has, "VP9 key frame above the limit is refused");
    p_ddestroy(d);

    both = (uint8_t*)xmalloc((size_t)a + b + 16);
    memcpy(both, small_stream.p[0].data, (size_t)a);
    memcpy(both + a, large_stream.p[0].data, (size_t)b);
    n = a + b;

    p_dcreate(CBV_CODEC_VP9, 1, 320 * 240, &d);
    CHECK(p_ddecode(d, both, n, &has) == CBV_OK && has && p_dinfo(d, &w, &h, &layout, &cs, &range) == CBV_OK && w == 320 && h == 240,
          "back-to-back frames within the limit decode (%dx%d)", (int)w, (int)h);
    p_ddestroy(d);
    p_dcreate(CBV_CODEC_VP9, 1, 320 * 240 - 1, &d);
    CHECK(p_ddecode(d, both, n, &has) == CBV_E_FRAME_TOO_LARGE && !has && strstr(p_derror(d), "320x240") != NULL,
          "back-to-back frames, the second above the limit: refused by the frame-buffer callback: %s", p_derror(d));
    CHECK(p_ddecode(d, small_stream.p[1].data, small_stream.p[1].length, &has) == CBV_E_NEEDS_KEY_FRAME, "after the refusal an inter frame is not decoded");
    CHECK(p_ddecode(d, small_stream.p[0].data, a, &has) == CBV_OK && has && p_ddecode(d, small_stream.p[1].data, small_stream.p[1].length, &has) == CBV_OK && has,
          "after the refusal decoding goes on at a key frame");
    p_ddestroy(d);

    indexed = n;                              /* the same two frames WITH a superframe index: 2 frames, 4-byte sizes */
    both[indexed++] = 0xC0 | (3 << 3) | 1;
    both[indexed++] = (uint8_t)a; both[indexed++] = (uint8_t)(a >> 8); both[indexed++] = (uint8_t)(a >> 16); both[indexed++] = 0;
    both[indexed++] = (uint8_t)b; both[indexed++] = (uint8_t)(b >> 8); both[indexed++] = (uint8_t)(b >> 16); both[indexed++] = 0;
    both[indexed++] = 0xC0 | (3 << 3) | 1;
    p_dcreate(CBV_CODEC_VP9, 1, 320 * 240 - 1, &d);
    CHECK(p_ddecode(d, both, indexed, &has) == CBV_E_FRAME_TOO_LARGE, "superframe whose second frame is above the limit is refused");
    p_ddestroy(d);
    p_dcreate(CBV_CODEC_VP9, 1, 320 * 240, &d);
    CHECK(p_ddecode(d, both, indexed, &has) == CBV_OK && has, "the same superframe within the limit decodes");
    p_ddestroy(d);
    free(both);

    memset(&x, 0, sizeof x);                  /* inter frame, shown, error resilient, own size 5000x5000 */
    put(&x, 2, 2); put(&x, 2, 0); put(&x, 1, 0); put(&x, 1, 1); put(&x, 1, 1); put(&x, 1, 1);
    put(&x, 8, 0); put(&x, 12, 0); put(&x, 3, 0); put(&x, 16, 4999); put(&x, 16, 4999);
    CHECK(decode_header(&x, text, sizeof text) == CBV_E_FRAME_TOO_LARGE, "inter frame carrying a new size above the limit is refused: %s", text);
    memset(&x, 0, sizeof x);                  /* intra-only frame, hidden, profile 0, 5000x5000 */
    put(&x, 2, 2); put(&x, 2, 0); put(&x, 1, 0); put(&x, 1, 1); put(&x, 1, 0); put(&x, 1, 1);
    put(&x, 1, 1); put(&x, 24, 0x498342); put(&x, 8, 1); put(&x, 16, 4999); put(&x, 16, 4999);
    CHECK(decode_header(&x, text, sizeof text) == CBV_E_FRAME_TOO_LARGE, "intra-only frame above the limit is refused");

    free_stream(&small_stream); free_stream(&large_stream); free_stream(&vp8);
}

static void refusals(void)
{
    writer x;
    char text[256];
    dec* d = NULL;
    int32_t has = 0;
    uint8_t zeros[16] = { 0 };
    uint8_t vp8_key_bad[16] = { 0x10, 0, 0, 1, 2, 3 };

    memset(&x, 0, sizeof x); put(&x, 2, 2); put(&x, 2, 1);                     /* profile 2: low bit 0, high bit 1 */
    CHECK(decode_header(&x, text, sizeof text) == CBV_E_UNSUPPORTED_BITSTREAM, "VP9 profile 2 is refused: %s", text);
    memset(&x, 0, sizeof x); put(&x, 2, 2); put(&x, 2, 3);
    CHECK(decode_header(&x, text, sizeof text) == CBV_E_UNSUPPORTED_BITSTREAM, "VP9 profile 3 is refused: %s", text);
    memset(&x, 0, sizeof x);                  /* key frame, profile 1, BT.601, 4:4:0 */
    put(&x, 2, 2); put(&x, 2, 2); put(&x, 1, 0); put(&x, 1, 0); put(&x, 1, 1); put(&x, 1, 0); put(&x, 24, 0x498342);
    put(&x, 3, 1); put(&x, 1, 0); put(&x, 2, 1); put(&x, 1, 0); put(&x, 16, 63); put(&x, 16, 63);
    CHECK(decode_header(&x, text, sizeof text) == CBV_E_UNSUPPORTED_BITSTREAM, "VP9 4:4:0 is refused: %s", text);

    p_dcreate(CBV_CODEC_VP9, 1, CBV_DEFAULT_FRAME_SIZE_LIMIT, &d);
    CHECK(p_ddecode(d, zeros, sizeof zeros, &has) == CBV_E_CORRUPT_DATA, "VP9: zeros are refused: %s", p_derror(d));
    p_ddestroy(d);
    p_dcreate(CBV_CODEC_VP8, 1, CBV_DEFAULT_FRAME_SIZE_LIMIT, &d);
    CHECK(p_ddecode(d, vp8_key_bad, sizeof vp8_key_bad, &has) == CBV_E_CORRUPT_DATA, "VP8: a bad start code is refused: %s", p_derror(d));
    CHECK(p_ddecode(d, zeros, 2, &has) == CBV_E_CORRUPT_DATA, "VP8: two bytes are refused");
    p_ddestroy(d);
}

static void error_paths(void)
{
    enc* e = NULL;
    dec* d = NULL;
    picture p = new_picture(64, 64, CBV_LAYOUT_I420);
    uint8_t* buffer = (uint8_t*)xmalloc(1 << 20);
    int32_t length = 0, key = 0, has = 0, w, h, layout, cs, range;
    int64_t pts = 0;
    draw(&p, 0);

    CHECK(p_ecreate(CBV_CODEC_VP9, 64, 64, 0, 1, 30, 0, NULL) == CBV_E_INVALID_ARGUMENT
       && p_ecreate(3, 64, 64, 0, 1, 30, 0, &e) == CBV_E_INVALID_ARGUMENT && e == NULL
       && p_ecreate(CBV_CODEC_VP9, 0, 64, 0, 1, 30, 0, &e) == CBV_E_INVALID_ARGUMENT
       && p_ecreate(CBV_CODEC_VP9, 16385, 64, 0, 1, 30, 0, &e) == CBV_E_INVALID_ARGUMENT
       && p_ecreate(CBV_CODEC_VP8, 16384, 64, 0, 1, 30, 0, &e) == CBV_E_INVALID_ARGUMENT
       && p_ecreate(CBV_CODEC_VP9, 16384, 16384, CBV_LAYOUT_I444, 1, 30, 0, &e) == CBV_E_INVALID_ARGUMENT
       && p_ecreate(CBV_CODEC_VP8, 64, 64, CBV_LAYOUT_I444, 1, 30, 0, &e) == CBV_E_INVALID_ARGUMENT
       && p_ecreate(CBV_CODEC_VP9, 64, 64, 3, 1, 30, 0, &e) == CBV_E_INVALID_ARGUMENT
       && p_ecreate(CBV_CODEC_VP9, 64, 64, 0, 0, 30, 0, &e) == CBV_E_INVALID_ARGUMENT
       && p_ecreate(CBV_CODEC_VP9, 64, 64, 0, 1, 30, 3, &e) == CBV_E_INVALID_ARGUMENT, "encoder create: bad arguments");
    CHECK(p_eset(NULL, 1, 1) == CBV_E_INVALID_ARGUMENT && p_estart(NULL) == CBV_E_INVALID_ARGUMENT && p_eflush(NULL) == CBV_E_INVALID_ARGUMENT
       && p_epending(NULL) == CBV_E_INVALID_ARGUMENT && p_eframes(NULL) == CBV_E_INVALID_ARGUMENT && p_eerror(NULL)[0] == '\0', "encoder: null handles");
    p_edestroy(NULL);

    p_ecreate(CBV_CODEC_VP9, 64, 64, CBV_LAYOUT_I420, 1, 30, CBV_DEADLINE_REALTIME, &e);
    CHECK(p_eset(e, 0, 0) == CBV_E_INVALID_ARGUMENT && p_eset(e, 99, 0) == CBV_E_INVALID_ARGUMENT
       && p_eset(e, CBV_OPT_CPU_USED, 10) == CBV_E_INVALID_ARGUMENT && p_eset(e, CBV_OPT_TOKEN_PARTITIONS_LOG2, 1) == CBV_E_INVALID_ARGUMENT
       && p_eset(e, CBV_OPT_COLOR_SPACE, 6) == CBV_E_INVALID_ARGUMENT, "encoder: bad options");
    CHECK(p_eencode(e, p.y, 64, p.u, 32, p.v, 32, 0, 0) == CBV_E_INVALID_STATE && p_eflush(e) == CBV_E_INVALID_STATE, "encoder: encode and flush before start");
    p_eset(e, CBV_OPT_RATE_MODE, CBV_RATE_CONSTANT_BITRATE);
    CHECK(p_estart(e) == CBV_E_UNSUPPORTED && p_eerror(e)[0] != '\0', "encoder: a bitrate mode without a bitrate: %s", p_eerror(e));
    p_eset(e, CBV_OPT_RATE_MODE, CBV_RATE_CONSTANT_QUALITY);
    p_eset(e, CBV_OPT_COLOR_SPACE, CBV_COLOR_SPACE_SRGB);
    CHECK(p_estart(e) == CBV_E_UNSUPPORTED, "encoder: sRGB with 4:2:0: %s", p_eerror(e));
    p_eset(e, CBV_OPT_COLOR_SPACE, CBV_COLOR_SPACE_BT709);
    p_eset(e, CBV_OPT_CPU_USED, 8);
    CHECK(p_estart(e) == CBV_OK && p_estart(e) == CBV_E_INVALID_STATE && p_eset(e, CBV_OPT_CPU_USED, 8) == CBV_E_INVALID_STATE, "encoder: start after a failed start; then only once");
    CHECK(p_epending(e) == 0 && p_einfo(e, &length, &pts, &key) == CBV_E_INVALID_STATE && p_eread(e, buffer, 1 << 20) == CBV_E_INVALID_STATE, "encoder: nothing pending");
    CHECK(p_eencode(e, NULL, 64, p.u, 32, p.v, 32, 0, 0) == CBV_E_INVALID_ARGUMENT && p_eencode(e, p.y, 63, p.u, 32, p.v, 32, 0, 0) == CBV_E_INVALID_ARGUMENT
       && p_eencode(e, p.y, 64, p.u, 31, p.v, 32, 0, 0) == CBV_E_INVALID_ARGUMENT && p_eencode(e, p.y, 64, p.u, 32, p.v, 32, -1, 0) == CBV_E_INVALID_ARGUMENT
       && p_eencode(e, p.y, 64, p.u, 32, p.v, 32, 0, 2) == CBV_E_INVALID_ARGUMENT, "encoder: bad frames");
    CHECK(p_eencode(e, p.y, 64, p.u, 32, p.v, 32, 5, 0) == CBV_OK && p_eencode(e, p.y, 64, p.u, 32, p.v, 32, 5, 0) == CBV_E_INVALID_ARGUMENT, "encoder: pts must increase");
    CHECK(p_eread(e, buffer, 1) == CBV_E_BUFFER_TOO_SMALL && p_epending(e) == 1, "encoder: a small buffer leaves the packet queued");
    length = p_eread(e, buffer, 1 << 20);
    CHECK(length > 1 && p_eflush(e) == CBV_OK && p_eflush(e) == CBV_OK && p_eencode(e, p.y, 64, p.u, 32, p.v, 32, 9, 0) == CBV_E_INVALID_STATE, "encoder: flush twice, no encode afterwards");
    p_edestroy(e);

    CHECK(p_dcreate(CBV_CODEC_VP9, 1, 1, NULL) == CBV_E_INVALID_ARGUMENT && p_dcreate(0, 1, 1, &d) == CBV_E_INVALID_ARGUMENT && d == NULL
       && p_dcreate(CBV_CODEC_VP9, 0, 1, &d) == CBV_E_INVALID_ARGUMENT && p_dcreate(CBV_CODEC_VP9, 65, 1, &d) == CBV_E_INVALID_ARGUMENT
       && p_dcreate(CBV_CODEC_VP9, 1, 0, &d) == CBV_E_INVALID_ARGUMENT, "decoder create: bad arguments");
    CHECK(p_ddecode(NULL, buffer, 1, &has) == CBV_E_INVALID_ARGUMENT && p_derror(NULL)[0] == '\0', "decoder: null handles");
    p_ddestroy(NULL);
    p_dcreate(CBV_CODEC_VP9, 1, CBV_DEFAULT_FRAME_SIZE_LIMIT, &d);
    CHECK(p_ddecode(d, NULL, 1, &has) == CBV_E_INVALID_ARGUMENT && p_ddecode(d, buffer, 0, &has) == CBV_E_INVALID_ARGUMENT
       && p_ddecode(d, buffer, length, NULL) == CBV_E_INVALID_ARGUMENT, "decoder: bad arguments");
    CHECK(p_dinfo(d, &w, &h, &layout, &cs, &range) == CBV_E_INVALID_STATE
       && p_dread(d, p.y, 64, 4096, p.u, 32, 1024, p.v, 32, 1024) == CBV_E_INVALID_STATE, "decoder: no picture yet");
    CHECK(p_ddecode(d, buffer, length, &has) == CBV_OK && has == 1, "decoder: the packet decodes");
    CHECK(p_dread(d, p.y, 63, 4096, p.u, 32, 1024, p.v, 32, 1024) == CBV_E_BUFFER_TOO_SMALL
       && p_dread(d, p.y, 64, 4095, p.u, 32, 1024, p.v, 32, 1024) == CBV_E_BUFFER_TOO_SMALL
       && p_dread(d, p.y, 64, 4096, p.u, 32, 1024, p.v, 32, 1023) == CBV_E_BUFFER_TOO_SMALL
       && p_dread(d, p.y, 64, 4096, NULL, 32, 1024, p.v, 32, 1024) == CBV_E_INVALID_ARGUMENT
       && p_dread(d, p.y, 64, 4096, p.u, 32, 1024, p.v, 32, 1024) == CBV_OK, "decoder: planes that are too small are refused");
    p_ddestroy(d);
    free(buffer);
    free_picture(&p);
}

static void other_checks(void)
{
    config c = { "every-key", CBV_CODEC_VP9, 128, 96, CBV_LAYOUT_I420, CBV_DEADLINE_REALTIME, 6, -1,
                 { { CBV_OPT_CPU_USED, 8 }, { CBV_OPT_KEY_FRAME_MAX_DISTANCE, 1 } }, 0 };
    int codec, i, keys;
    for (codec = CBV_CODEC_VP8; codec <= CBV_CODEC_VP9; codec++) {
        stream s, t;
        c.codec = codec;
        c.name = codec == CBV_CODEC_VP8 ? "vp8-every-key" : "vp9-every-key";
        c.options[0][1] = codec == CBV_CODEC_VP8 ? -8 : 8;
        c.options[1][0] = CBV_OPT_KEY_FRAME_MAX_DISTANCE; c.options[1][1] = 1;
        s = encode_stream(&c, 0);
        for (keys = 0, i = 0; i < s.count; i++) keys += s.p[i].key;
        CHECK(keys == 6, "%s: every frame is a key frame", c.name);
        free_stream(&s);

        c.name = codec == CBV_CODEC_VP8 ? "vp8-no-automatic-key" : "vp9-no-automatic-key";
        c.options[1][0] = CBV_OPT_AUTOMATIC_KEY_FRAMES; c.options[1][1] = 0;
        s = encode_stream(&c, 0);
        for (keys = 0, i = 0; i < s.count; i++) keys += s.p[i].key;
        CHECK(keys == 1, "%s: only frame 0 is a key frame", c.name);

        t = encode_stream(&c, 13);
        for (i = 0; i < s.count && i < t.count; i++)
            if (s.p[i].length != t.p[i].length || memcmp(s.p[i].data, t.p[i].data, (size_t)s.p[i].length) != 0) break;
        CHECK(i == 6, "%s: U and V strides that differ give identical packets", c.name);

        damaged_input(codec == CBV_CODEC_VP8 ? "vp8" : "vp9", codec, &s, 1);
        damaged_input(codec == CBV_CODEC_VP8 ? "vp8, 4 threads" : "vp9, 4 threads", codec, &s, 4);
        free_stream(&s);
        free_stream(&t);
    }
}

static const config round_trips[] = {
    { "vp8-420", CBV_CODEC_VP8, 320, 180, CBV_LAYOUT_I420, CBV_DEADLINE_GOOD_QUALITY, 30, 20, { { CBV_OPT_CPU_USED, 4 }, { CBV_OPT_QUALITY, 20 } }, 32 },
    { "vp8-odd-size", CBV_CODEC_VP8, 177, 99, CBV_LAYOUT_I420, CBV_DEADLINE_GOOD_QUALITY, 10, -1, { { CBV_OPT_CPU_USED, 4 }, { CBV_OPT_QUALITY, 20 }, { CBV_OPT_LAG_IN_FRAMES, 5 } }, 30 },
    { "vp8-realtime-cbr", CBV_CODEC_VP8, 320, 180, CBV_LAYOUT_I420, CBV_DEADLINE_REALTIME, 30, 20,
      { { CBV_OPT_CPU_USED, -6 }, { CBV_OPT_RATE_MODE, CBV_RATE_CONSTANT_BITRATE }, { CBV_OPT_TARGET_BITRATE_KBPS, 1500 }, { CBV_OPT_THREADS, 4 }, { CBV_OPT_TOKEN_PARTITIONS_LOG2, 2 }, { CBV_OPT_ERROR_RESILIENT, 1 } }, 24 },
    { "vp9-420", CBV_CODEC_VP9, 320, 180, CBV_LAYOUT_I420, CBV_DEADLINE_GOOD_QUALITY, 30, 20,
      { { CBV_OPT_CPU_USED, 4 }, { CBV_OPT_QUALITY, 20 }, { CBV_OPT_COLOR_SPACE, CBV_COLOR_SPACE_BT709 } }, 32 },
    { "vp9-422", CBV_CODEC_VP9, 320, 180, CBV_LAYOUT_I422, CBV_DEADLINE_GOOD_QUALITY, 10, -1,
      { { CBV_OPT_CPU_USED, 5 }, { CBV_OPT_QUALITY, 20 }, { CBV_OPT_COLOR_SPACE, CBV_COLOR_SPACE_BT601 }, { CBV_OPT_COLOR_RANGE, CBV_RANGE_FULL } }, 32 },
    { "vp9-444-srgb", CBV_CODEC_VP9, 320, 180, CBV_LAYOUT_I444, CBV_DEADLINE_GOOD_QUALITY, 10, -1,
      { { CBV_OPT_CPU_USED, 5 }, { CBV_OPT_QUALITY, 20 }, { CBV_OPT_COLOR_SPACE, CBV_COLOR_SPACE_SRGB }, { CBV_OPT_COLOR_RANGE, CBV_RANGE_FULL } }, 32 },
    { "vp9-odd-size", CBV_CODEC_VP9, 177, 99, CBV_LAYOUT_I420, CBV_DEADLINE_GOOD_QUALITY, 10, -1, { { CBV_OPT_CPU_USED, 5 }, { CBV_OPT_QUALITY, 20 } }, 30 },
    { "vp9-realtime-cbr", CBV_CODEC_VP9, 640, 360, CBV_LAYOUT_I420, CBV_DEADLINE_REALTIME, 30, 20,
      { { CBV_OPT_CPU_USED, 8 }, { CBV_OPT_RATE_MODE, CBV_RATE_CONSTANT_BITRATE }, { CBV_OPT_TARGET_BITRATE_KBPS, 3000 }, { CBV_OPT_THREADS, 4 },
        { CBV_OPT_ROW_MULTITHREADING, 1 }, { CBV_OPT_TILE_COLUMNS_LOG2, 1 }, { CBV_OPT_AQ_MODE, 3 }, { CBV_OPT_ERROR_RESILIENT, 1 } }, 24 },
    { "vp9-constrained", CBV_CODEC_VP9, 320, 180, CBV_LAYOUT_I420, CBV_DEADLINE_GOOD_QUALITY, 12, -1,
      { { CBV_OPT_CPU_USED, 5 }, { CBV_OPT_RATE_MODE, CBV_RATE_CONSTRAINED_QUALITY }, { CBV_OPT_QUALITY, 20 }, { CBV_OPT_TARGET_BITRATE_KBPS, 4000 } }, 28 },
    { "vp9-lossless-420", CBV_CODEC_VP9, 176, 144, CBV_LAYOUT_I420, CBV_DEADLINE_GOOD_QUALITY, 8, -1, { { CBV_OPT_CPU_USED, 5 }, { CBV_OPT_LOSSLESS, 1 } }, 100 },
    { "vp9-lossless-444", CBV_CODEC_VP9, 176, 144, CBV_LAYOUT_I444, CBV_DEADLINE_GOOD_QUALITY, 8, -1, { { CBV_OPT_CPU_USED, 5 }, { CBV_OPT_LOSSLESS, 1 } }, 100 },
};

#define RESOLVE(var, name) do { *(void**)&var = lib_sym(lib, name); if (var == NULL) { fprintf(stderr, "FAIL: %s is not exported\n", name); return 1; } } while (0)

int main(int argc, char** argv)
{
    lib_handle lib;
    const char* prefix = argc > 2 ? argv[2] : NULL;
    size_t i;
    if (argc < 2) { fprintf(stderr, "usage: %s <path-to-codebrix_vpx> [ivf-output-prefix]\n", argv[0]); return 2; }
    lib = lib_open(argv[1]);
    if (lib == NULL) {
#if defined(_WIN32)
        fprintf(stderr, "FAIL: cannot load %s (error %lu)\n", argv[1], GetLastError());
#else
        fprintf(stderr, "FAIL: cannot load %s: %s\n", argv[1], dlerror());
#endif
        return 1;
    }
    RESOLVE(p_api_version, "codebrix_vpx_api_version");
    RESOLVE(p_library_version, "codebrix_vpx_library_version");
    RESOLVE(p_ecreate, "codebrix_vpx_encoder_create");
    RESOLVE(p_eset, "codebrix_vpx_encoder_set_int32");
    RESOLVE(p_estart, "codebrix_vpx_encoder_start");
    RESOLVE(p_eencode, "codebrix_vpx_encoder_encode");
    RESOLVE(p_eflush, "codebrix_vpx_encoder_flush");
    RESOLVE(p_epending, "codebrix_vpx_encoder_pending_packets");
    RESOLVE(p_einfo, "codebrix_vpx_encoder_packet_info");
    RESOLVE(p_eread, "codebrix_vpx_encoder_read_packet");
    RESOLVE(p_eframes, "codebrix_vpx_encoder_frames_submitted");
    RESOLVE(p_epackets, "codebrix_vpx_encoder_packets_produced");
    RESOLVE(p_eerror, "codebrix_vpx_encoder_last_error");
    RESOLVE(p_edestroy, "codebrix_vpx_encoder_destroy");
    RESOLVE(p_dcreate, "codebrix_vpx_decoder_create");
    RESOLVE(p_ddecode, "codebrix_vpx_decoder_decode");
    RESOLVE(p_dinfo, "codebrix_vpx_decoder_frame_info");
    RESOLVE(p_dread, "codebrix_vpx_decoder_read_frame");
    RESOLVE(p_derror, "codebrix_vpx_decoder_last_error");
    RESOLVE(p_ddestroy, "codebrix_vpx_decoder_destroy");

    CHECK(p_api_version() == CODEBRIX_VPX_API_VERSION, "api version %d", p_api_version());
    CHECK(strcmp(p_library_version(), "v1.17.0") == 0, "libvpx version %s", p_library_version());

    for (i = 0; i < sizeof round_trips / sizeof round_trips[0]; i++) round_trip(&round_trips[i], prefix);
    other_checks();
    size_limit();
    refusals();
    error_paths();

    if (failures != 0) { fprintf(stderr, "SMOKE TEST FAILED: %d of %d checks\n", failures, checks); return 1; }
    printf("SMOKE TEST PASSED (%d checks)\n", checks);
    return 0;
}
