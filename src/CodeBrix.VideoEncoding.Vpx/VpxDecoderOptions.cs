using System;

namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>The settings of a <see cref="VpxDecoder" />. The decoder takes its own copy when it is created.</summary>
public sealed class VpxDecoderOptions
{
    /// <summary>The default <see cref="FrameSizeLimit" />: 8192 by 8192 luma samples.</summary>
    public const long DefaultFrameSizeLimit = 8192L * 8192L;

    /// <summary>The largest <see cref="Threads" />.</summary>
    public const int MaxThreads = 64;

    /// <summary>The number of threads the decoder may use, 1 to 64; 0 (the default) takes the processor count, up to 16.</summary>
    public int Threads { get; set; }

    /// <summary>
    /// The largest picture the decoder accepts, as width times height in luma samples. Default
    /// <see cref="DefaultFrameSizeLimit" />. This is the guard against a hostile stream that announces an enormous
    /// picture: it is checked before memory for the picture is reserved. Set it to the largest size the application
    /// really expects.
    /// </summary>
    public long FrameSizeLimit { get; set; } = DefaultFrameSizeLimit;

    /// <summary>Checks every value against its range.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range; the exception names it.</exception>
    public void Validate()
    {
        if (Threads < 0 || Threads > MaxThreads)
            throw new ArgumentOutOfRangeException(nameof(Threads), Threads, $"Threads must be 0 (automatic) to {MaxThreads}.");
        if (FrameSizeLimit < 1)
            throw new ArgumentOutOfRangeException(nameof(FrameSizeLimit), FrameSizeLimit, "FrameSizeLimit must be at least 1 luma sample.");
    }

    /// <summary>Makes an independent copy.</summary>
    /// <returns>The copy.</returns>
    public VpxDecoderOptions Clone() => (VpxDecoderOptions)MemberwiseClone();
}
