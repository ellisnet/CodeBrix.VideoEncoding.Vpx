namespace CodeBrix.VideoEncoding.Vpx.Internal;

/// <summary>The numbers of the native contract, with the names <c>codebrix_vpx.h</c> gives them (<c>CBV_*</c>).</summary>
internal static class VpxConstants
{
    public const int LayoutI420 = 0;
    public const int LayoutI422 = 1;
    public const int LayoutI444 = 2;

    public const int RateConstantQuality = 0;
    public const int RateConstrainedQuality = 1;
    public const int RateVariableBitrate = 2;
    public const int RateConstantBitrate = 3;

    public const int ColorSpaceUnknown = 0;
    public const int ColorSpaceBt601 = 1;
    public const int ColorSpaceBt709 = 2;
    public const int ColorSpaceSmpte170 = 3;
    public const int ColorSpaceSmpte240 = 4;
    public const int ColorSpaceBt2020 = 5;
    public const int ColorSpaceSrgb = 7;

    public const int RangeLimited = 0;
    public const int RangeFull = 1;

    public const int MaxDimensionVp8 = 16383;
    public const int MaxDimensionVp9 = 16384;
    public const long MaxEncoderSamplesChromaHeavy = 134217728;
    public const int MaxTimebase = 1000000000;
    public const int MaxThreads = 64;
    public const int MaxKeyFrameDistance = 65535;

    /// <summary>The most threads chosen when the caller does not choose.</summary>
    public const int DefaultThreadCap = 16;

    public const int OptCpuUsed = 1;
    public const int OptRateMode = 2;
    public const int OptQuality = 3;
    public const int OptTargetBitrateKbps = 4;
    public const int OptLossless = 5;
    public const int OptThreads = 6;
    public const int OptRowMultithreading = 7;
    public const int OptTileColumnsLog2 = 8;
    public const int OptTileRowsLog2 = 9;
    public const int OptLagInFrames = 10;
    public const int OptKeyFrameMaxDistance = 11;
    public const int OptAutomaticKeyFrames = 12;
    public const int OptColorSpace = 13;
    public const int OptColorRange = 14;
    public const int OptErrorResilient = 15;
    public const int OptMinQuantizer = 16;
    public const int OptMaxQuantizer = 17;
    public const int OptBufferSizeMs = 18;
    public const int OptBufferInitialMs = 19;
    public const int OptBufferOptimalMs = 20;
    public const int OptUndershootPct = 21;
    public const int OptOvershootPct = 22;
    public const int OptMaxIntraBitratePct = 23;
    public const int OptNoiseSensitivity = 24;
    public const int OptSharpness = 25;
    public const int OptStaticThreshold = 26;
    public const int OptScreenContent = 27;
    public const int OptAqMode = 28;
    public const int OptFrameParallel = 29;
    public const int OptAutoAltRef = 30;
    public const int OptTokenPartitionsLog2 = 31;
}
