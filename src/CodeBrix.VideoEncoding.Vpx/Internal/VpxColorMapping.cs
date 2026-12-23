using CodeBrix.VideoProcessing.Core.Media;

namespace CodeBrix.VideoEncoding.Vpx.Internal;

/// <summary>
/// The one place the CodeBrix.VideoProcessing.Core colour tags turn into what a VP9 frame header carries (one
/// "colour space" number and a range bit) and into the code points of the container's configuration record
/// (ISO/IEC 23091-2 / ITU-T H.273) - and back.
/// </summary>
internal static class VpxColorMapping
{
    /// <summary>H.273 "unspecified" for primaries, transfer and matrix.</summary>
    public const int Unspecified = 2;

    /// <summary>The VP9 colour space for a Core matrix tag. VP9 has no number for constant-luminance BT.2020; it becomes "unknown".</summary>
    /// <param name="matrix">The tag.</param>
    /// <returns>A <c>CBV_COLOR_SPACE_*</c> value.</returns>
    public static int ToColorSpace(VideoColorMatrix matrix) => matrix switch
    {
        VideoColorMatrix.Bt601 => VpxConstants.ColorSpaceBt601,
        VideoColorMatrix.Bt709 => VpxConstants.ColorSpaceBt709,
        VideoColorMatrix.Bt2020NonConstant => VpxConstants.ColorSpaceBt2020,
        VideoColorMatrix.Rgb => VpxConstants.ColorSpaceSrgb,
        _ => VpxConstants.ColorSpaceUnknown,
    };

    /// <summary>The Core matrix tag for a VP9 colour space.</summary>
    /// <param name="colorSpace">A <c>CBV_COLOR_SPACE_*</c> value.</param>
    /// <returns>The tag.</returns>
    public static VideoColorMatrix ToMatrix(int colorSpace) => colorSpace switch
    {
        VpxConstants.ColorSpaceUnknown => VideoColorMatrix.Unspecified,
        VpxConstants.ColorSpaceBt601 => VideoColorMatrix.Bt601,
        VpxConstants.ColorSpaceSmpte170 => VideoColorMatrix.Bt601,
        VpxConstants.ColorSpaceBt709 => VideoColorMatrix.Bt709,
        VpxConstants.ColorSpaceBt2020 => VideoColorMatrix.Bt2020NonConstant,
        VpxConstants.ColorSpaceSrgb => VideoColorMatrix.Rgb,
        _ => VideoColorMatrix.Other,
    };

    /// <summary>The H.273 colour primaries for a Core tag.</summary>
    /// <param name="primaries">The tag.</param>
    /// <returns>The code point.</returns>
    public static int ToCodePoint(VideoColorPrimaries primaries) => primaries switch
    {
        VideoColorPrimaries.Bt709 => 1,
        VideoColorPrimaries.Bt601Pal => 5,
        VideoColorPrimaries.Bt601Ntsc => 6,
        VideoColorPrimaries.Bt2020 => 9,
        VideoColorPrimaries.DciP3 => 11,
        VideoColorPrimaries.DisplayP3 => 12,
        _ => Unspecified,
    };

    /// <summary>The H.273 transfer characteristics for a Core tag.</summary>
    /// <param name="transfer">The tag.</param>
    /// <returns>The code point.</returns>
    public static int ToCodePoint(VideoColorTransfer transfer) => transfer switch
    {
        VideoColorTransfer.Bt709 => 1,
        VideoColorTransfer.Linear => 8,
        VideoColorTransfer.Srgb => 13,
        VideoColorTransfer.Pq => 16,
        VideoColorTransfer.Hlg => 18,
        _ => Unspecified,
    };

    /// <summary>The H.273 matrix coefficients for a Core tag.</summary>
    /// <param name="matrix">The tag.</param>
    /// <returns>The code point.</returns>
    public static int ToCodePoint(VideoColorMatrix matrix) => matrix switch
    {
        VideoColorMatrix.Rgb => 0,
        VideoColorMatrix.Bt709 => 1,
        VideoColorMatrix.Bt601 => 6,
        VideoColorMatrix.Bt2020NonConstant => 9,
        VideoColorMatrix.Bt2020Constant => 10,
        _ => Unspecified,
    };

    /// <summary>Whether a stream with these tags is full range. RGB always is: VP9 has no range bit for it.</summary>
    /// <param name="range">The range tag; unspecified counts as limited.</param>
    /// <param name="matrix">The matrix tag.</param>
    /// <returns>True for full range.</returns>
    public static bool IsFullRange(VideoColorRange range, VideoColorMatrix matrix) =>
        range == VideoColorRange.Full || matrix == VideoColorMatrix.Rgb;
}
