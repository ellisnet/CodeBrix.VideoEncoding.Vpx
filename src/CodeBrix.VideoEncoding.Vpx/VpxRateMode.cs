namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>How the encoder spends bits (<see cref="VpxEncoderOptions.RateMode" />).</summary>
public enum VpxRateMode
{
    /// <summary>Follow the request: a target bitrate means <see cref="VariableBitrate" />, anything else <see cref="ConstantQuality" />.</summary>
    Automatic = 0,

    /// <summary>The same quality level throughout; the bitrate is whatever that needs.</summary>
    ConstantQuality = 1,

    /// <summary>A quality level, with a bitrate the encoder tries not to exceed.</summary>
    ConstrainedQuality = 2,

    /// <summary>An average bitrate; difficult parts may use more. For files.</summary>
    VariableBitrate = 3,

    /// <summary>A steady bitrate. For live streaming.</summary>
    ConstantBitrate = 4,
}
