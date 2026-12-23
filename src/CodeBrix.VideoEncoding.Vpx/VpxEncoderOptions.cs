using System;

namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>
/// The encoder settings VP8 and VP9 share, on top of the codec-neutral <c>VideoEncoderRequest</c>. Use
/// <see cref="Vp8EncoderOptions" /> or <see cref="Vp9EncoderOptions" />.
/// </summary>
/// <remarks>
/// <para>
/// A property that is null leaves the choice to the encoder, so <c>new Vp9EncoderOptions()</c> is a good starting
/// point for files, and <c>new Vp9EncoderOptions { Deadline = VpxDeadline.Realtime }</c> for live video.
/// </para>
/// <para>
/// The encoder takes its own copy when it is created, so an options object may be changed and reused afterwards.
/// Every setting can also be given by name through the request's <c>CodecOptions</c>, which wins over the property;
/// the names are listed in the package's AGENT-README.txt.
/// </para>
/// </remarks>
public abstract class VpxEncoderOptions
{
    /// <summary>The largest <see cref="TargetBitrateKbps" />.</summary>
    public const int MaxTargetBitrateKbps = 2000000;

    /// <summary>The largest <see cref="LagInFrames" />.</summary>
    public const int MaxLagInFrames = 25;

    /// <summary>The largest value on the codec's own quantizer scale (<see cref="QualityLevel" />, <see cref="MinQuantizer" />, <see cref="MaxQuantizer" />).</summary>
    public const int MaxQuantizerLevel = 63;

    private protected VpxEncoderOptions()
    {
    }

    /// <summary>How much time the encoder may take. Default <see cref="VpxDeadline.GoodQuality" />.</summary>
    public VpxDeadline Deadline { get; set; } = VpxDeadline.GoodQuality;

    /// <summary>
    /// The codec's own speed setting ("cpu-used"): higher is faster, with a lower quality. Null (the default) takes the
    /// request's <c>Speed</c>. The range is documented on <see cref="Vp8EncoderOptions" /> and
    /// <see cref="Vp9EncoderOptions" />. When both are set, this one wins.
    /// </summary>
    public int? CpuUsed { get; set; }

    /// <summary>
    /// How bits are spent. Default <see cref="VpxRateMode.Automatic" />, which follows the request's <c>Quality</c>. Every
    /// mode except constant quality needs a bitrate: <see cref="TargetBitrateKbps" />, or a request whose <c>Quality</c>
    /// is a target bitrate.
    /// </summary>
    public VpxRateMode RateMode { get; set; } = VpxRateMode.Automatic;

    /// <summary>The bitrate in kilobits per second; null (the default) takes it from a target-bitrate <c>Quality</c> in the request.</summary>
    public int? TargetBitrateKbps { get; set; }

    /// <summary>
    /// The quality level on the codec's own scale, 0 (best) to 63, for the two quality modes. Null (the default) takes
    /// it from the request's <c>Quality</c>, whose 0..51 scale is stretched to 0..63; when the request names none
    /// either, 31 is used.
    /// </summary>
    public int? QualityLevel { get; set; }

    /// <summary>
    /// How many frames the encoder may look ahead (0 to 25); packets then come out that many frames late. Null (the
    /// default) means 25 for VP9 and 0 for VP8. Always 0 with <see cref="VpxDeadline.Realtime" />.
    /// </summary>
    public int? LagInFrames { get; set; }

    /// <summary>
    /// Whether the encoder may place key frames of its own (at scene cuts, and at the request's
    /// <c>MaxKeyFrameInterval</c>). Default true. False makes frame 0 and the frames encoded with
    /// <c>forceKeyFrame: true</c> the only key frames; a request with a <c>MaxKeyFrameInterval</c> is then refused.
    /// </summary>
    public bool AutomaticKeyFrames { get; set; } = true;

    /// <summary>
    /// True makes later frames decodable in a useful way after a packet was lost on the way, at some cost in size.
    /// For live streaming over a network that loses packets. Default false.
    /// </summary>
    public bool ErrorResilient { get; set; }

    /// <summary>The best quality the bitrate modes may use, 0 to 63; null (the default) means 0. Not with constant quality.</summary>
    public int? MinQuantizer { get; set; }

    /// <summary>The worst quality the bitrate modes may use, 0 to 63; null (the default) means 63. Not with constant quality.</summary>
    public int? MaxQuantizer { get; set; }

    /// <summary>
    /// The size of the receiver's buffer the bitrate control assumes, in milliseconds of video (1 to 60000); null (the
    /// default) means 6000. Live streaming uses a smaller one, for example 1000.
    /// </summary>
    public int? BufferSizeMs { get; set; }

    /// <summary>How full that buffer is before playback starts, in milliseconds (0 to 60000); null (the default) means 4000.</summary>
    public int? BufferInitialMs { get; set; }

    /// <summary>How full the bitrate control tries to keep that buffer, in milliseconds (0 to 60000); null (the default) means 5000.</summary>
    public int? BufferOptimalMs { get; set; }

    /// <summary>How far below the target the bitrate may go, in percent (0 to 100); null (the default) lets the encoder choose.</summary>
    public int? UndershootPercent { get; set; }

    /// <summary>How far above the target the bitrate may go, in percent (0 to 100); null (the default) lets the encoder choose.</summary>
    public int? OvershootPercent { get; set; }

    /// <summary>
    /// The largest size of a key frame, in percent of the average frame size at the target bitrate (0 to 10000); 0 or
    /// null (the default) sets no limit. Live streaming uses it to avoid a burst at every key frame.
    /// </summary>
    public int? MaxIntraBitratePercent { get; set; }

    /// <summary>Removal of camera noise before encoding, 0 (off) to 6; null (the default) means off.</summary>
    public int? NoiseSensitivity { get; set; }

    /// <summary>Sharpness of the loop filter, 0 to 7; null (the default) means 0.</summary>
    public int? Sharpness { get; set; }

    /// <summary>Blocks that change less than this from one frame to the next are not coded again (0 to 100000); null (the default) means 0.</summary>
    public int? StaticThreshold { get; set; }

    /// <summary>True tunes the encoder for screen capture (text, windows, flat areas). Default false.</summary>
    public bool ScreenContent { get; set; }

    /// <summary>The codec these options are for.</summary>
    public abstract VpxCodec Codec { get; }

    /// <summary>Checks every value against its range.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range; the exception names it.</exception>
    public virtual void Validate()
    {
        if (!Enum.IsDefined(Deadline)) throw new ArgumentOutOfRangeException(nameof(Deadline), Deadline, "Unknown deadline.");
        if (!Enum.IsDefined(RateMode)) throw new ArgumentOutOfRangeException(nameof(RateMode), RateMode, "Unknown rate mode.");
        CheckRange(TargetBitrateKbps, 1, MaxTargetBitrateKbps, nameof(TargetBitrateKbps));
        CheckRange(QualityLevel, 0, MaxQuantizerLevel, nameof(QualityLevel));
        CheckRange(LagInFrames, 0, MaxLagInFrames, nameof(LagInFrames));
        CheckRange(MinQuantizer, 0, MaxQuantizerLevel, nameof(MinQuantizer));
        CheckRange(MaxQuantizer, 0, MaxQuantizerLevel, nameof(MaxQuantizer));
        CheckRange(BufferSizeMs, 1, 60000, nameof(BufferSizeMs));
        CheckRange(BufferInitialMs, 0, 60000, nameof(BufferInitialMs));
        CheckRange(BufferOptimalMs, 0, 60000, nameof(BufferOptimalMs));
        CheckRange(UndershootPercent, 0, 100, nameof(UndershootPercent));
        CheckRange(OvershootPercent, 0, 100, nameof(OvershootPercent));
        CheckRange(MaxIntraBitratePercent, 0, 10000, nameof(MaxIntraBitratePercent));
        CheckRange(NoiseSensitivity, 0, 6, nameof(NoiseSensitivity));
        CheckRange(Sharpness, 0, 7, nameof(Sharpness));
        CheckRange(StaticThreshold, 0, 100000, nameof(StaticThreshold));
    }

    private protected static void CheckRange(int? value, int min, int max, string name)
    {
        if (value.HasValue && (value.Value < min || value.Value > max))
            throw new ArgumentOutOfRangeException(name, value.Value, $"{name} must be {min} to {max}, or null for the encoder's default.");
    }

    internal VpxEncoderOptions CloneOptions() => (VpxEncoderOptions)MemberwiseClone();
}
