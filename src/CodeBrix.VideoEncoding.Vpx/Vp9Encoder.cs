using System;
using CodeBrix.VideoProcessing.Core.Encoding;

namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>A VP9 encoder for one elementary stream: I420, I422 or I444 frames in, VP9 packets out. See <see cref="VpxEncoder" /> for how to use it.</summary>
/// <remarks>
/// Get one from the registry (<c>VideoEncoders.Get(VideoCodecIds.Vp9).Create(request)</c>, after
/// <see cref="CodeBrixVideoEncodingVpx.Register" />), or construct one directly when <see cref="Vp9EncoderOptions" /> are
/// wanted. I420 becomes VP9 profile 0; I422 and I444 become profile 1, which many
/// hardware decoders and some browsers do not play. The stream carries the request's colour matrix and range.
/// </remarks>
public sealed class Vp9Encoder : VpxEncoder
{
    private readonly Vp9EncoderOptions options;

    /// <summary>Creates an encoder for one stream. Nothing native happens until <see cref="VpxEncoder.Start" /> or the first <see cref="VpxEncoder.Encode" />.</summary>
    /// <param name="request">The stream's settings; the encoder keeps its own copy.</param>
    /// <param name="options">VP9-specific settings, or null for the defaults; the encoder keeps its own copy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="request" /> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The request or the options fail validation, a codec option is unknown, or the request and the options contradict
    /// each other; the message names the value.
    /// </exception>
    /// <exception cref="NotSupportedException">The encoder does not accept the request's layout, bit depth or lossless setting.</exception>
    public Vp9Encoder(VideoEncoderRequest request, Vp9EncoderOptions options = null)
        : this(request, options?.Clone() ?? new Vp9EncoderOptions(), copied: true)
    {
    }

    private Vp9Encoder(VideoEncoderRequest request, Vp9EncoderOptions options, bool copied)
        : base(request, options)
    {
        this.options = options;
    }

    /// <summary>A copy of the options this encoder was created with.</summary>
    public Vp9EncoderOptions Options => options.Clone();
}
