using System;

namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>VP9-specific settings for a <see cref="Vp9Encoder" />.</summary>
/// <remarks>
/// For VP9, <see cref="VpxEncoderOptions.CpuUsed" /> and the request's <c>Speed</c> are 0 (slowest, best) to 9 (fastest); a
/// request <c>Speed</c> of 0 means the default, which is 7 for <see cref="VpxDeadline.Realtime" /> and 2 otherwise. Values
/// above 5 are meant for the real-time deadline.
/// </remarks>
public sealed class Vp9EncoderOptions : VpxEncoderOptions
{
    /// <summary>The largest <see cref="VpxEncoderOptions.CpuUsed" /> and request <c>Speed</c>.</summary>
    public const int MaxCpuUsed = 9;

    /// <summary>The largest <see cref="TileColumnsLog2" />.</summary>
    public const int MaxTileColumnsLog2 = 6;

    /// <summary>The largest <see cref="TileRowsLog2" />.</summary>
    public const int MaxTileRowsLog2 = 2;

    /// <summary>
    /// Whether several threads may work on the rows of one tile. Default true. It makes better use of many threads,
    /// above all for small pictures, which have few tiles.
    /// </summary>
    public bool RowMultithreading { get; set; } = true;

    /// <summary>
    /// The largest number of tile columns, as a power of two (0 to 6); null (the default) allows as many as the width
    /// does. A tile is at least 256 pixels wide, so a narrow picture has fewer. More tiles let encoder and decoder use
    /// more threads, at a small cost in size.
    /// </summary>
    public int? TileColumnsLog2 { get; set; }

    /// <summary>The number of tile rows, as a power of two (0 to 2); null (the default) means one.</summary>
    public int? TileRowsLog2 { get; set; }

    /// <summary>How the quality varies inside a picture; null (the default) lets the encoder choose.</summary>
    public Vp9AdaptiveQuantization? AdaptiveQuantization { get; set; }

    /// <summary>Whether frames can be decoded in parallel, at a small cost in size; null (the default) means true.</summary>
    public bool? FrameParallel { get; set; }

    /// <summary>
    /// Whether the encoder may code hidden reference frames built from several future frames, which improves the quality
    /// of files; null (the default) means true. It needs look-ahead, so it has no effect in real time.
    /// </summary>
    public bool? AutoAltRef { get; set; }

    /// <summary><see cref="VpxCodec.Vp9" />.</summary>
    public override VpxCodec Codec => VpxCodec.Vp9;

    /// <inheritdoc />
    public override void Validate()
    {
        base.Validate();
        CheckRange(CpuUsed, 0, MaxCpuUsed, nameof(CpuUsed));
        CheckRange(TileColumnsLog2, 0, MaxTileColumnsLog2, nameof(TileColumnsLog2));
        CheckRange(TileRowsLog2, 0, MaxTileRowsLog2, nameof(TileRowsLog2));
        if (AdaptiveQuantization.HasValue && !Enum.IsDefined(AdaptiveQuantization.Value))
            throw new ArgumentOutOfRangeException(nameof(AdaptiveQuantization), AdaptiveQuantization, "Unknown adaptive quantization mode.");
    }

    /// <summary>Makes an independent copy.</summary>
    /// <returns>The copy.</returns>
    public Vp9EncoderOptions Clone() => (Vp9EncoderOptions)CloneOptions();
}
