using System;
using CodeBrix.VideoEncoding.Vpx.Internal;
using CodeBrix.VideoProcessing.Core.Encoding;

namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>
/// The VP8 <see cref="IVideoEncoderFactory" /> - what <see cref="CodeBrixVideoEncodingVpx.Register" /> puts into the
/// CodeBrix.VideoProcessing.Core encoder registry under <see cref="VideoCodecIds.Vp8" />.
/// </summary>
/// <remarks>
/// Encoders made here use <see cref="DefaultOptions" />; settings for one stream go through the request's
/// <c>CodecOptions</c>, or through a <see cref="Vp8Encoder" /> constructed directly. Safe to use from several threads at
/// once; the encoders it creates are not.
/// </remarks>
public sealed class Vp8EncoderFactory : IVideoEncoderFactory
{
    private readonly Vp8EncoderOptions defaultOptions;

    /// <summary>Creates a factory.</summary>
    /// <param name="defaultOptions">The options every encoder starts from (copied now), or null for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    public Vp8EncoderFactory(Vp8EncoderOptions defaultOptions = null)
    {
        this.defaultOptions = defaultOptions?.Clone() ?? new Vp8EncoderOptions();
        this.defaultOptions.Validate();
    }

    /// <summary>"vp8" (<see cref="VideoCodecIds.Vp8" />).</summary>
    public string CodecId => VideoCodecIds.Vp8;

    /// <summary>"VP8 (libvpx)".</summary>
    public string DisplayName => "VP8 (libvpx)";

    /// <summary>I420 frames at 8 bits; forced key frames.</summary>
    public VideoEncoderCapabilities Capabilities => VpxRequestMapper.Vp8Capabilities;

    /// <summary>A copy of the options the encoders this factory creates start from.</summary>
    public Vp8EncoderOptions DefaultOptions => defaultOptions.Clone();

    /// <inheritdoc />
    /// <returns>A started <see cref="Vp8Encoder" />.</returns>
    /// <exception cref="VpxException">The native library could not be loaded, or the encoder refused the settings.</exception>
    public IVideoEncoder Create(VideoEncoderRequest request)
    {
        Vp8Encoder encoder = new Vp8Encoder(request, defaultOptions);
        try
        {
            encoder.Start();
        }
        catch
        {
            encoder.Dispose();
            throw;
        }

        return encoder;
    }

    /// <inheritdoc />
    public override string ToString() => $"{DisplayName} [{CodecId}]: {Capabilities}";
}
