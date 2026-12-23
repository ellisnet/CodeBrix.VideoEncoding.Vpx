using System;
using CodeBrix.VideoEncoding.Vpx.Internal;
using CodeBrix.VideoProcessing.Core.Encoding;

namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>
/// The VP9 <see cref="IVideoEncoderFactory" /> - what <see cref="CodeBrixVideoEncodingVpx.Register" /> puts into the
/// CodeBrix.VideoProcessing.Core encoder registry under <see cref="VideoCodecIds.Vp9" />.
/// </summary>
/// <remarks>
/// Encoders made here use <see cref="DefaultOptions" />; settings for one stream go through the request's
/// <c>CodecOptions</c>, or through a <see cref="Vp9Encoder" /> constructed directly. Safe to use from several threads at
/// once; the encoders it creates are not.
/// </remarks>
public sealed class Vp9EncoderFactory : IVideoEncoderFactory
{
    private readonly Vp9EncoderOptions defaultOptions;

    /// <summary>Creates a factory.</summary>
    /// <param name="defaultOptions">The options every encoder starts from (copied now), or null for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    public Vp9EncoderFactory(Vp9EncoderOptions defaultOptions = null)
    {
        this.defaultOptions = defaultOptions?.Clone() ?? new Vp9EncoderOptions();
        this.defaultOptions.Validate();
    }

    /// <summary>"vp9" (<see cref="VideoCodecIds.Vp9" />).</summary>
    public string CodecId => VideoCodecIds.Vp9;

    /// <summary>"VP9 (libvpx)".</summary>
    public string DisplayName => "VP9 (libvpx)";

    /// <summary>I420, I422 or I444 frames at 8 bits; forced key frames and lossless coding.</summary>
    public VideoEncoderCapabilities Capabilities => VpxRequestMapper.Vp9Capabilities;

    /// <summary>A copy of the options the encoders this factory creates start from.</summary>
    public Vp9EncoderOptions DefaultOptions => defaultOptions.Clone();

    /// <inheritdoc />
    /// <returns>A started <see cref="Vp9Encoder" />.</returns>
    /// <exception cref="VpxException">The native library could not be loaded, or the encoder refused the settings.</exception>
    public IVideoEncoder Create(VideoEncoderRequest request)
    {
        Vp9Encoder encoder = new Vp9Encoder(request, defaultOptions);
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
