using System;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;
using CodeBrix.VideoProcessing.Core.Output;

namespace CodeBrix.VideoEncoding.Vpx.Internal;

/// <summary>
/// Turns a Core <see cref="VideoEncoderRequest" /> plus options into the native encoder's settings, refusing everything
/// the native side would refuse BEFORE any native call is made.
/// </summary>
/// <remarks>
/// The mapping rules (also in MAINTAINER-README.txt):
/// <list type="bullet">
/// <item>The request's CodecOptions are applied to a copy of the options first; they win over the properties.</item>
/// <item>Layout I420 for VP8; I420 (profile 0), I422 or I444 (profile 1) for VP9. 8 bits only.</item>
/// <item>Timebase = 1 / frame rate; the frame index is the pts.</item>
/// <item>Quality: a constant-quality level 0..51 -> round(level * 63 / 51); a target bitrate -> variable bitrate at that
/// rate unless the options choose another bitrate mode. Lossless (VP9) -> CBV_OPT_LOSSLESS and no quality.</item>
/// <item>cpu-used: the options' CpuUsed when set; else the request's Speed - negated for VP8 in real time, which fixes the
/// speed instead of letting it follow the clock; else the defaults below.</item>
/// <item>Threads 0 -> min(processor count, 16); 1..64 as given.</item>
/// <item>MaxKeyFrameInterval 0 -> the encoder's default; 1..65535 as given.</item>
/// <item>Colour: VP9 carries the matrix and the range; VP8 carries nothing.</item>
/// </list>
/// </remarks>
internal static class VpxRequestMapper
{
    /// <summary>The quality level the native encoder uses when none is set.</summary>
    public const int DefaultQualityLevel = 31;

    public const int DefaultCpuUsedFiles = 2;
    public const int DefaultCpuUsedRealtimeVp8 = -6;
    public const int DefaultCpuUsedRealtimeVp9 = 7;

    /// <summary>What the VP8 encoder accepts.</summary>
    public static readonly VideoEncoderCapabilities Vp8Capabilities = new VideoEncoderCapabilities
    {
        PixelLayouts = VideoEncoderPixelLayouts.I420,
        BitDepths = VideoEncoderBitDepths.Depth8,
        SupportsLossless = false,
        SupportsForcedKeyFrames = true,
    };

    /// <summary>What the VP9 encoder accepts.</summary>
    public static readonly VideoEncoderCapabilities Vp9Capabilities = new VideoEncoderCapabilities
    {
        PixelLayouts = VideoEncoderPixelLayouts.I420 | VideoEncoderPixelLayouts.I422 | VideoEncoderPixelLayouts.I444,
        BitDepths = VideoEncoderBitDepths.Depth8,
        SupportsLossless = true,
        SupportsForcedKeyFrames = true,
    };

    /// <summary>The capabilities of a codec's encoder.</summary>
    /// <param name="codec">The codec.</param>
    /// <returns>Its capabilities.</returns>
    public static VideoEncoderCapabilities CapabilitiesOf(VpxCodec codec) => codec == VpxCodec.Vp8 ? Vp8Capabilities : Vp9Capabilities;

    /// <summary>Checks a request and options and works out the native settings.</summary>
    /// <param name="request">The request; not changed.</param>
    /// <param name="options">The options, which also name the codec; not changed.</param>
    /// <param name="processorCount">The processor count to derive the default thread count from.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="ArgumentException">A value is out of range or a combination is invalid; the message names it.</exception>
    /// <exception cref="NotSupportedException">The encoder does not take the layout, the bit depth, or lossless coding.</exception>
    public static VpxNativeSettings Map(VideoEncoderRequest request, VpxEncoderOptions options, int processorCount)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (options == null) throw new ArgumentNullException(nameof(options));

        request.Validate();
        CheckFormat(request, options.Codec);
        options.Validate();
        VpxEncoderOptions effective = options.CloneOptions();
        VpxCodecOptions.Apply(request.CodecOptions, effective);

        VpxNativeSettings settings = new VpxNativeSettings
        {
            Codec = options.Codec,
            Width = request.Width,
            Height = request.Height,
            Layout = ToLayout(request.PixelLayout),
            TimebaseNumerator = request.FrameRate.Denominator,
            TimebaseDenominator = request.FrameRate.Numerator,
            Deadline = (int)effective.Deadline,
        };

        MapSpeed(request, effective, settings);
        MapRate(request, effective, settings);
        MapThreads(request, processorCount, settings);
        MapKeyFrames(request, effective, settings);
        MapShared(effective, settings);
        if (effective is Vp8EncoderOptions vp8) settings.AddIfSet(VpxConstants.OptTokenPartitionsLog2, vp8.TokenPartitionsLog2);
        if (effective is Vp9EncoderOptions vp9) MapVp9(request, vp9, settings);
        return settings;
    }

    /// <summary>Maps a Core constant-quality level (0..51) onto the codec's scale (0..63), linearly, rounding to nearest.</summary>
    /// <param name="qualityLevel">0..51.</param>
    /// <returns>0..63.</returns>
    public static int ToNativeQuality(int qualityLevel)
    {
        if (qualityLevel < VideoQuality.BestQualityLevel || qualityLevel > VideoQuality.WorstQualityLevel)
            throw new ArgumentOutOfRangeException(nameof(qualityLevel), qualityLevel, "The quality level must be between 0 and 51.");

        return ((qualityLevel * VpxEncoderOptions.MaxQuantizerLevel) + (VideoQuality.WorstQualityLevel / 2)) / VideoQuality.WorstQualityLevel;
    }

    /// <summary>The <c>CBV_LAYOUT_*</c> value for a Core layout.</summary>
    /// <param name="layout">I420, I422 or I444.</param>
    /// <returns>The native layout.</returns>
    /// <exception cref="NotSupportedException">Any other layout.</exception>
    public static int ToLayout(VideoPixelLayout layout) => layout switch
    {
        VideoPixelLayout.I420 => VpxConstants.LayoutI420,
        VideoPixelLayout.I422 => VpxConstants.LayoutI422,
        VideoPixelLayout.I444 => VpxConstants.LayoutI444,
        _ => throw new NotSupportedException($"{layout} frames cannot be encoded as VP8 or VP9."),
    };

    private static void CheckFormat(VideoEncoderRequest request, VpxCodec codec)
    {
        VideoEncoderCapabilities capabilities = CapabilitiesOf(codec);
        if (!capabilities.SupportsLayout(request.PixelLayout))
        {
            throw new NotSupportedException(
                $"The {codec} encoder does not accept {request.PixelLayout} frames; it takes "
                + (codec == VpxCodec.Vp8 ? "planar I420 frames." : "planar I420, I422 or I444 frames.")
                + " Convert the frames before encoding.");
        }

        capabilities.ThrowIfUnsupported(request);

        int max = codec == VpxCodec.Vp8 ? VpxConstants.MaxDimensionVp8 : VpxConstants.MaxDimensionVp9;
        if (request.Width > max)
            throw new ArgumentOutOfRangeException(nameof(request.Width), request.Width, $"The {codec} encoder allows widths up to {max}.");
        if (request.Height > max)
            throw new ArgumentOutOfRangeException(nameof(request.Height), request.Height, $"The {codec} encoder allows heights up to {max}.");
        if (request.PixelLayout != VideoPixelLayout.I420 && (long)request.Width * request.Height > VpxConstants.MaxEncoderSamplesChromaHeavy)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request.Width),
                request.Width,
                $"The {codec} encoder allows {request.PixelLayout} pictures of up to {VpxConstants.MaxEncoderSamplesChromaHeavy} pixels; this one is {request.Width}x{request.Height}.");
        }

        if (request.FrameRate.Numerator > VpxConstants.MaxTimebase || request.FrameRate.Denominator > VpxConstants.MaxTimebase)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request.FrameRate),
                request.FrameRate,
                $"The numerator and denominator of the frame rate must not be above {VpxConstants.MaxTimebase}.");
        }

        if (request.MaxKeyFrameInterval > VpxConstants.MaxKeyFrameDistance)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request.MaxKeyFrameInterval),
                request.MaxKeyFrameInterval,
                $"The {codec} encoder allows key-frame intervals up to {VpxConstants.MaxKeyFrameDistance} frames (0 = the encoder's default).");
        }

        if (request.Threads > VpxConstants.MaxThreads)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request.Threads),
                request.Threads,
                $"The {codec} encoder allows up to {VpxConstants.MaxThreads} threads (0 = the processor count, up to {VpxConstants.DefaultThreadCap}).");
        }
    }

    private static void MapSpeed(VideoEncoderRequest request, VpxEncoderOptions options, VpxNativeSettings settings)
    {
        bool vp8 = options.Codec == VpxCodec.Vp8;
        bool realtime = options.Deadline == VpxDeadline.Realtime;
        int max = vp8 ? Vp8EncoderOptions.MaxCpuUsed : Vp9EncoderOptions.MaxCpuUsed;
        if (request.Speed > max)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request.Speed),
                request.Speed,
                $"For {options.Codec}, Speed is 1 (slowest, best) to {max} (fastest), or 0 for the encoder's default.");
        }

        int cpuUsed;
        if (options.CpuUsed.HasValue) cpuUsed = options.CpuUsed.Value;
        else if (request.Speed > 0) cpuUsed = vp8 && realtime ? -request.Speed : request.Speed;
        else if (realtime) cpuUsed = vp8 ? DefaultCpuUsedRealtimeVp8 : DefaultCpuUsedRealtimeVp9;
        else cpuUsed = DefaultCpuUsedFiles;

        settings.Add(VpxConstants.OptCpuUsed, cpuUsed);
    }

    private static void MapRate(VideoEncoderRequest request, VpxEncoderOptions options, VpxNativeSettings settings)
    {
        VideoQuality quality = request.Quality;
        bool hasQuantizerBounds = options.MinQuantizer.HasValue || options.MaxQuantizer.HasValue;

        if (request.Lossless)
        {
            if (options.RateMode > VpxRateMode.ConstantQuality || options.TargetBitrateKbps.HasValue || options.QualityLevel.HasValue || hasQuantizerBounds)
                throw new ArgumentException("A lossless request takes no rate mode, bitrate, quality level or quantizer bounds.", nameof(options));

            settings.Add(VpxConstants.OptLossless, 1);
            return;
        }

        bool bitrateRequested = quality.Mode == VideoQualityMode.TargetBitrate;
        VpxRateMode mode = options.RateMode;
        if (mode == VpxRateMode.Automatic)
            mode = bitrateRequested || options.TargetBitrateKbps.HasValue ? VpxRateMode.VariableBitrate : VpxRateMode.ConstantQuality;

        int bitrate = options.TargetBitrateKbps ?? (bitrateRequested ? quality.BitrateKilobitsPerSecond : 0);
        if (bitrate > VpxEncoderOptions.MaxTargetBitrateKbps)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request.Quality),
                bitrate,
                $"The bitrate must not be above {VpxEncoderOptions.MaxTargetBitrateKbps} kbit/s.");
        }

        if (mode == VpxRateMode.ConstantQuality)
        {
            if (bitrate > 0) throw new ArgumentException("Constant quality takes no bitrate; use ConstrainedQuality for a quality level with a bitrate limit.", nameof(options));
            if (hasQuantizerBounds) throw new ArgumentException("Constant quality takes no quantizer bounds (MinQuantizer, MaxQuantizer).", nameof(options));

            settings.Add(VpxConstants.OptRateMode, VpxConstants.RateConstantQuality);
            settings.AddIfSet(VpxConstants.OptQuality, NativeQuality(quality, options));
            return;
        }

        if (bitrate == 0)
        {
            throw new ArgumentException(
                $"The rate mode {mode} needs a bitrate: set TargetBitrateKbps, or give the request a VideoQuality.TargetBitrate.",
                nameof(options));
        }

        int min = options.MinQuantizer ?? 0;
        int max = options.MaxQuantizer ?? VpxEncoderOptions.MaxQuantizerLevel;
        if (min > max) throw new ArgumentException($"MinQuantizer ({min}) is above MaxQuantizer ({max}).", nameof(options));

        int? level = NativeQuality(quality, options);
        if (mode == VpxRateMode.ConstrainedQuality)
        {
            int effective = level ?? DefaultQualityLevel;
            if (effective < min || effective > max)
                throw new ArgumentException($"The quality level {effective} is outside MinQuantizer..MaxQuantizer ({min}..{max}).", nameof(options));

            settings.Add(VpxConstants.OptRateMode, VpxConstants.RateConstrainedQuality);
            settings.Add(VpxConstants.OptQuality, effective);
        }
        else
        {
            if (level.HasValue)
                throw new ArgumentException($"The rate mode {mode} takes no quality level; use ConstrainedQuality for a quality level with a bitrate limit.", nameof(options));

            settings.Add(VpxConstants.OptRateMode, mode == VpxRateMode.VariableBitrate ? VpxConstants.RateVariableBitrate : VpxConstants.RateConstantBitrate);
        }

        settings.Add(VpxConstants.OptTargetBitrateKbps, bitrate);
        settings.AddIfSet(VpxConstants.OptMinQuantizer, options.MinQuantizer);
        settings.AddIfSet(VpxConstants.OptMaxQuantizer, options.MaxQuantizer);
    }

    private static int? NativeQuality(VideoQuality quality, VpxEncoderOptions options)
    {
        if (options.QualityLevel.HasValue) return options.QualityLevel;
        if (quality.Mode == VideoQualityMode.ConstantQuality) return ToNativeQuality(quality.QualityLevel);
        return null;
    }

    private static void MapThreads(VideoEncoderRequest request, int processorCount, VpxNativeSettings settings) =>
        settings.Add(VpxConstants.OptThreads, request.Threads > 0 ? request.Threads : DefaultThreads(processorCount));

    /// <summary>The thread count used when the caller does not choose one.</summary>
    /// <param name="processorCount">The processor count.</param>
    /// <returns>1 to 16.</returns>
    public static int DefaultThreads(int processorCount) => Math.Clamp(processorCount, 1, VpxConstants.DefaultThreadCap);

    private static void MapKeyFrames(VideoEncoderRequest request, VpxEncoderOptions options, VpxNativeSettings settings)
    {
        if (!options.AutomaticKeyFrames)
        {
            if (request.MaxKeyFrameInterval > 0)
            {
                throw new ArgumentException(
                    "MaxKeyFrameInterval cannot be combined with AutomaticKeyFrames = false (then only frame 0 and forced "
                    + "frames are key frames); force the key frames you want instead.",
                    nameof(request.MaxKeyFrameInterval));
            }

            settings.Add(VpxConstants.OptAutomaticKeyFrames, 0);
        }
        else if (request.MaxKeyFrameInterval > 0)
        {
            settings.Add(VpxConstants.OptKeyFrameMaxDistance, request.MaxKeyFrameInterval);
        }
    }

    private static void MapShared(VpxEncoderOptions options, VpxNativeSettings settings)
    {
        if (options.Deadline == VpxDeadline.Realtime && options.LagInFrames > 0)
            throw new ArgumentException("The real-time deadline allows no look-ahead; leave LagInFrames unset or 0.", nameof(options));

        settings.AddIfSet(VpxConstants.OptLagInFrames, options.LagInFrames);
        if (options.ErrorResilient) settings.Add(VpxConstants.OptErrorResilient, 1);
        settings.AddIfSet(VpxConstants.OptBufferSizeMs, options.BufferSizeMs);
        settings.AddIfSet(VpxConstants.OptBufferInitialMs, options.BufferInitialMs);
        settings.AddIfSet(VpxConstants.OptBufferOptimalMs, options.BufferOptimalMs);
        settings.AddIfSet(VpxConstants.OptUndershootPct, options.UndershootPercent);
        settings.AddIfSet(VpxConstants.OptOvershootPct, options.OvershootPercent);
        settings.AddIfSet(VpxConstants.OptMaxIntraBitratePct, options.MaxIntraBitratePercent);
        settings.AddIfSet(VpxConstants.OptNoiseSensitivity, options.NoiseSensitivity);
        settings.AddIfSet(VpxConstants.OptSharpness, options.Sharpness);
        settings.AddIfSet(VpxConstants.OptStaticThreshold, options.StaticThreshold);
        if (options.ScreenContent) settings.Add(VpxConstants.OptScreenContent, 1);
    }

    private static void MapVp9(VideoEncoderRequest request, Vp9EncoderOptions options, VpxNativeSettings settings)
    {
        if (request.ColorMatrix == VideoColorMatrix.Rgb && request.PixelLayout != VideoPixelLayout.I444)
        {
            throw new ArgumentException(
                $"The RGB matrix needs I444 frames (planes G, B, R): chroma cannot be subsampled then. The request is {request.PixelLayout}.",
                nameof(request.ColorMatrix));
        }

        settings.Add(VpxConstants.OptColorSpace, VpxColorMapping.ToColorSpace(request.ColorMatrix));
        settings.Add(
            VpxConstants.OptColorRange,
            VpxColorMapping.IsFullRange(request.ColorRange, request.ColorMatrix) ? VpxConstants.RangeFull : VpxConstants.RangeLimited);
        settings.Add(VpxConstants.OptRowMultithreading, options.RowMultithreading ? 1 : 0);
        settings.AddIfSet(VpxConstants.OptTileColumnsLog2, options.TileColumnsLog2);
        settings.AddIfSet(VpxConstants.OptTileRowsLog2, options.TileRowsLog2);
        settings.AddIfSet(VpxConstants.OptAqMode, (int?)options.AdaptiveQuantization);
        if (options.FrameParallel.HasValue) settings.Add(VpxConstants.OptFrameParallel, options.FrameParallel.Value ? 1 : 0);
        if (options.AutoAltRef.HasValue) settings.Add(VpxConstants.OptAutoAltRef, options.AutoAltRef.Value ? 1 : 0);
    }
}
