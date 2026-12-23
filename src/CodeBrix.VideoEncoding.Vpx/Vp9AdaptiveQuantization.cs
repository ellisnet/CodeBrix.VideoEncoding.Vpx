namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>How VP9 varies the quality inside a picture (<see cref="Vp9EncoderOptions.AdaptiveQuantization" />).</summary>
public enum Vp9AdaptiveQuantization
{
    /// <summary>One quality for the whole picture.</summary>
    Off = 0,

    /// <summary>By how much detail a block has.</summary>
    Variance = 1,

    /// <summary>By how hard a block is to code.</summary>
    Complexity = 2,

    /// <summary>
    /// A small part of the picture is refreshed at a higher quality in each frame. For
    /// <see cref="VpxDeadline.Realtime" /> with <see cref="VpxRateMode.ConstantBitrate" />.
    /// </summary>
    CyclicRefresh = 3,

    /// <summary>For 360-degree (equirectangular) video.</summary>
    Equator360 = 4,
}
