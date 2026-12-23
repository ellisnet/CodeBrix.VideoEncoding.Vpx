/* vp9_current_size.h - see vp9_current_size.c. Internal to the shim; not part of the exported contract. */
#ifndef CODEBRIX_VPX_VP9_CURRENT_SIZE_H
#define CODEBRIX_VPX_VP9_CURRENT_SIZE_H

struct vpx_codec_ctx;

/* The width and height of the VP9 frame a decoder context is working on; 0 x 0 before the first one. */
void cbv_vp9_current_size(const struct vpx_codec_ctx* codec, int* width, int* height);

#endif
