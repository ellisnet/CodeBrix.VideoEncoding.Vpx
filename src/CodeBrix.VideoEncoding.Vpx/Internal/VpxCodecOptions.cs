using System;
using System.Collections.Generic;
using System.Globalization;

namespace CodeBrix.VideoEncoding.Vpx.Internal;

/// <summary>
/// Reads the request's <c>CodecOptions</c>: settings by name, for callers that only know the codec-neutral request. Each
/// name sets one property of an options object; the names are the ones the codec's command-line encoder uses, without
/// the leading dashes.
/// </summary>
internal static class VpxCodecOptions
{
    /// <summary>Applies the named settings to an options object, in the dictionary's order, checking each one.</summary>
    /// <param name="codecOptions">The names and values.</param>
    /// <param name="options">The options to change.</param>
    /// <exception cref="ArgumentException">A name is unknown for this codec, or a value is not valid; the message names it.</exception>
    public static void Apply(IDictionary<string, string> codecOptions, VpxEncoderOptions options)
    {
        foreach (KeyValuePair<string, string> option in codecOptions)
        {
            bool known = ApplyShared(option.Key, option.Value, options)
                || (options is Vp8EncoderOptions vp8 && ApplyVp8(option.Key, option.Value, vp8))
                || (options is Vp9EncoderOptions vp9 && ApplyVp9(option.Key, option.Value, vp9));
            if (!known)
            {
                throw new ArgumentException(
                    $"'{option.Key}' is not a codec option of the {options.Codec} encoder.",
                    nameof(codecOptions));
            }

            try
            {
                options.Validate();
            }
            catch (ArgumentOutOfRangeException range)
            {
                throw new ArgumentException($"Codec option '{option.Key}' does not accept '{option.Value}': {range.Message}", nameof(codecOptions), range);
            }
        }
    }

    private static bool ApplyShared(string name, string value, VpxEncoderOptions options)
    {
        switch (name)
        {
            case "deadline":
                options.Deadline = value switch
                {
                    "good" => VpxDeadline.GoodQuality,
                    "rt" => VpxDeadline.Realtime,
                    "best" => VpxDeadline.BestQuality,
                    _ => throw BadValue(name, value, "good, rt or best"),
                };
                return true;
            case "end-usage":
                options.RateMode = value switch
                {
                    "q" => VpxRateMode.ConstantQuality,
                    "cq" => VpxRateMode.ConstrainedQuality,
                    "vbr" => VpxRateMode.VariableBitrate,
                    "cbr" => VpxRateMode.ConstantBitrate,
                    _ => throw BadValue(name, value, "q, cq, vbr or cbr"),
                };
                return true;
            case "tune-content":
                options.ScreenContent = value switch
                {
                    "default" => false,
                    "screen" => true,
                    _ => throw BadValue(name, value, "default or screen"),
                };
                return true;
            case "cpu-used": options.CpuUsed = Integer(name, value); return true;
            case "target-bitrate": options.TargetBitrateKbps = Integer(name, value); return true;
            case "cq-level": options.QualityLevel = Integer(name, value); return true;
            case "lag-in-frames": options.LagInFrames = Integer(name, value); return true;
            case "error-resilient": options.ErrorResilient = Flag(name, value); return true;
            case "min-q": options.MinQuantizer = Integer(name, value); return true;
            case "max-q": options.MaxQuantizer = Integer(name, value); return true;
            case "buf-sz": options.BufferSizeMs = Integer(name, value); return true;
            case "buf-initial-sz": options.BufferInitialMs = Integer(name, value); return true;
            case "buf-optimal-sz": options.BufferOptimalMs = Integer(name, value); return true;
            case "undershoot-pct": options.UndershootPercent = Integer(name, value); return true;
            case "overshoot-pct": options.OvershootPercent = Integer(name, value); return true;
            case "max-intra-rate": options.MaxIntraBitratePercent = Integer(name, value); return true;
            case "noise-sensitivity": options.NoiseSensitivity = Integer(name, value); return true;
            case "sharpness": options.Sharpness = Integer(name, value); return true;
            case "static-thresh": options.StaticThreshold = Integer(name, value); return true;
            default: return false;
        }
    }

    private static bool ApplyVp8(string name, string value, Vp8EncoderOptions options)
    {
        if (name != "token-parts") return false;
        options.TokenPartitionsLog2 = Integer(name, value);
        return true;
    }

    private static bool ApplyVp9(string name, string value, Vp9EncoderOptions options)
    {
        switch (name)
        {
            case "row-mt": options.RowMultithreading = Flag(name, value); return true;
            case "tile-columns": options.TileColumnsLog2 = Integer(name, value); return true;
            case "tile-rows": options.TileRowsLog2 = Integer(name, value); return true;
            case "aq-mode": options.AdaptiveQuantization = (Vp9AdaptiveQuantization)Integer(name, value); return true;
            case "frame-parallel": options.FrameParallel = Flag(name, value); return true;
            case "auto-alt-ref": options.AutoAltRef = Flag(name, value); return true;
            default: return false;
        }
    }

    private static int Integer(string name, string value) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number)
            ? number
            : throw BadValue(name, value, "a whole number");

    private static bool Flag(string name, string value) => value switch
    {
        "0" => false,
        "1" => true,
        _ => throw BadValue(name, value, "0 or 1"),
    };

    private static ArgumentException BadValue(string name, string value, string expected) =>
        new ArgumentException($"Codec option '{name}' does not accept '{value}'; it takes {expected}.", "codecOptions");
}
