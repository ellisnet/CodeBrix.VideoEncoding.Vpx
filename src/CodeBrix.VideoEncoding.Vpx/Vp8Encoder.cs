using System;
using CodeBrix.VideoProcessing.Core.Encoding;

namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>A VP8 encoder for one elementary stream: I420 frames in, VP8 packets out. See <see cref="VpxEncoder" /> for how to use it.</summary>
/// <remarks>
/// Get one from the registry (<c>VideoEncoders.Get(VideoCodecIds.Vp8).Create(request)</c>, after
/// <see cref="CodeBrixVideoEncodingVpx.Register" />), or construct one directly when <see cref="Vp8EncoderOptions" /> are
/// wanted. A VP8 stream carries no colour description: the request's colour tags only reach
/// <see cref="VpxEncoder.CodecConfigurationRecord" />, and a player must otherwise learn them from the container.
/// </remarks>
public sealed class Vp8Encoder : VpxEncoder
{
    private readonly Vp8EncoderOptions options;

    /// <summary>Creates an encoder for one stream. Nothing native happens until <see cref="VpxEncoder.Start" /> or the first <see cref="VpxEncoder.Encode" />.</summary>
    /// <param name="request">The stream's settings; the encoder keeps its own copy.</param>
    /// <param name="options">VP8-specific settings, or null for the defaults; the encoder keeps its own copy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="request" /> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The request or the options fail validation, a codec option is unknown, or the request and the options contradict
    /// each other; the message names the value.
    /// </exception>
    /// <exception cref="NotSupportedException">The encoder does not accept the request's layout, bit depth or lossless setting.</exception>
    public Vp8Encoder(VideoEncoderRequest request, Vp8EncoderOptions options = null)
        : this(request, options?.Clone() ?? new Vp8EncoderOptions(), copied: true)
    {
    }

    private Vp8Encoder(VideoEncoderRequest request, Vp8EncoderOptions options, bool copied)
        : base(request, options)
    {
        this.options = options;
    }

    /// <summary>A copy of the options this encoder was created with.</summary>
    public Vp8EncoderOptions Options => options.Clone();
}
