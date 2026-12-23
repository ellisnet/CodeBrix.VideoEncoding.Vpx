namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>VP8-specific settings for a <see cref="Vp8Encoder" />.</summary>
/// <remarks>
/// For VP8, <see cref="VpxEncoderOptions.CpuUsed" /> is -16 to 16. With <see cref="VpxDeadline.Realtime" /> a value from
/// 0 to 16 lets the encoder change its speed while it runs, according to the time its frames take - so the output
/// depends on the machine; a negative value keeps the speed fixed at its magnitude. The request's <c>Speed</c>
/// (1 to 16) always means a fixed speed. The default is a fixed 6 for real time and 2 otherwise; without the real-time
/// deadline the encoder treats every value above 5 as 5.
/// </remarks>
public sealed class Vp8EncoderOptions : VpxEncoderOptions
{
    /// <summary>The largest magnitude of <see cref="VpxEncoderOptions.CpuUsed" />, and the largest request <c>Speed</c>.</summary>
    public const int MaxCpuUsed = 16;

    /// <summary>
    /// The number of token partitions as a power of two (0 to 3, for 1 to 8 partitions); null (the default) means one.
    /// More partitions let a decoder use more threads.
    /// </summary>
    public int? TokenPartitionsLog2 { get; set; }

    /// <summary><see cref="VpxCodec.Vp8" />.</summary>
    public override VpxCodec Codec => VpxCodec.Vp8;

    /// <inheritdoc />
    public override void Validate()
    {
        base.Validate();
        CheckRange(CpuUsed, -MaxCpuUsed, MaxCpuUsed, nameof(CpuUsed));
        CheckRange(TokenPartitionsLog2, 0, 3, nameof(TokenPartitionsLog2));
    }

    /// <summary>Makes an independent copy.</summary>
    /// <returns>The copy.</returns>
    public Vp8EncoderOptions Clone() => (Vp8EncoderOptions)CloneOptions();
}
