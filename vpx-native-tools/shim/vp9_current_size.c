/*
 * vp9_current_size.c - reads the size of the frame a libvpx VP9 decoder is working on.
 *
 * The one place where the shim looks inside libvpx, in a file of its own because libvpx's internal
 * headers define names that would clash with ordinary code.
 *
 * WHY. libvpx's public API reports a frame's size only after the frame has been decoded, and
 * vpx_codec_peek_stream_info() sees only the first frame of a packet, and no size at all for an
 * inter frame. codebrix_vpx_decoder.c therefore reads the frame headers itself before decoding - but a packet
 * may hold several frames back to back WITHOUT an index (decoder_decode in vp9/vp9_dx_iface.c loops
 * over them), and where the second one starts is known only once the first has been decoded. For
 * those, the shim's frame-buffer callback asks here for the size libvpx has just read:
 * setup_frame_size() and setup_frame_size_with_refs() (vp9/decoder/vp9_decodeframe.c) store it in
 * cm->width / cm->height immediately before they request the picture's memory.
 *
 * ON A LIBVPX UPGRADE: check that both functions still do that. The smoke test's "back-to-back frames"
 * check fails if they do not.
 */

#include "vp9_current_size.h"

#include <stddef.h>

#include "vpx/vpx_codec.h"
#include "vpx/internal/vpx_codec_internal.h"
#include "vp9/vp9_dx_iface.h"

void cbv_vp9_current_size(const struct vpx_codec_ctx* codec, int* width, int* height)
{
    const struct vpx_codec_alg_priv* priv = (const struct vpx_codec_alg_priv*)codec->priv;
    *width = 0;
    *height = 0;
    if (priv == NULL || priv->pbi == NULL) return;
    *width = priv->pbi->common.width;
    *height = priv->pbi->common.height;
}
