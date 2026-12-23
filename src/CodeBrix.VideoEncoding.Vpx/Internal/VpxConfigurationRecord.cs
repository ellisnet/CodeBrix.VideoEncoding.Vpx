using System;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;

namespace CodeBrix.VideoEncoding.Vpx.Internal;

/// <summary>
/// Builds the VPCodecConfigurationRecord of the "VP Codec ISO Media File Format Binding": what an MP4 "vpcC" box
/// holds after its version and flags.
/// </summary>
internal static class VpxConfigurationRecord
{
    /// <summary>The record's length: it carries no codec initialization data for VP8 and VP9.</summary>
    public const int Length = 8;

    /// <summary>The level written when the stream exceeds every defined level.</summary>
    public const int LevelUndefined = 0;

    // Level, luma samples per second, luma samples per picture, longest side, average kbit/s (the VP9 levels).
    private static readonly (int Level, long SampleRate, long PictureSize, int Breadth, int Bitrate)[] Levels =
    {
        (10, 829440, 36864, 512, 200),
        (11, 2764800, 73728, 768, 800),
        (20, 4608000, 122880, 960, 1800),
        (21, 9216000, 245760, 1344, 3600),
        (30, 20736000, 552960, 2048, 7200),
        (31, 36864000, 983040, 2752, 12000),
        (40, 83558400, 2228224, 4160, 18000),
        (41, 160432128, 2228224, 4160, 30000),
        (50, 311951360, 8912896, 8384, 60000),
        (51, 588251136, 8912896, 8384, 120000),
        (52, 1176502272, 8912896, 8384, 180000),
        (60, 1176502272, 35651584, 16832, 180000),
        (61, 2353004544, 35651584, 16832, 240000),
        (62, 4706009088, 35651584, 16832, 480000),
    };

    /// <summary>Builds the record.</summary>
    /// <param name="request">The (validated) request.</param>
    /// <param name="bitrateKbps">The target bitrate, or 0 when the stream has none.</param>
    /// <returns>The eight bytes.</returns>
    public static byte[] Build(VideoEncoderRequest request, int bitrateKbps)
    {
        int profile = request.PixelLayout == VideoPixelLayout.I420 ? 0 : 1;
        int chroma = request.PixelLayout switch
        {
            VideoPixelLayout.I422 => 2,
            VideoPixelLayout.I444 => 3,
            _ => 1,    // 4:2:0, chroma samples at the position of the top-left luma sample: the binding's default
        };
        int fullRange = VpxColorMapping.IsFullRange(request.ColorRange, request.ColorMatrix) ? 1 : 0;
        double framesPerSecond = (double)request.FrameRate.Numerator / request.FrameRate.Denominator;

        return new[]
        {
            (byte)profile,
            (byte)SelectLevel(request.Width, request.Height, framesPerSecond, bitrateKbps),
            (byte)((request.BitDepth << 4) | (chroma << 1) | fullRange),
            (byte)VpxColorMapping.ToCodePoint(request.ColorPrimaries),
            (byte)VpxColorMapping.ToCodePoint(request.ColorTransfer),
            (byte)VpxColorMapping.ToCodePoint(request.ColorMatrix),
            (byte)0,
            (byte)0,
        };
    }

    /// <summary>The lowest level whose limits the size, the frame rate and the bitrate respect.</summary>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="framesPerSecond">The frame rate.</param>
    /// <param name="bitrateKbps">The bitrate, or 0 when unknown.</param>
    /// <returns>Ten times the level number (41 for level 4.1), or <see cref="LevelUndefined" />.</returns>
    public static int SelectLevel(int width, int height, double framesPerSecond, int bitrateKbps)
    {
        long pictureSize = (long)width * height;
        double sampleRate = pictureSize * framesPerSecond;
        int breadth = Math.Max(width, height);

        foreach ((int level, long maxSampleRate, long maxPictureSize, int maxBreadth, int maxBitrate) in Levels)
        {
            if (sampleRate <= maxSampleRate && pictureSize <= maxPictureSize && breadth <= maxBreadth && bitrateKbps <= maxBitrate)
                return level;
        }

        return LevelUndefined;
    }
}
