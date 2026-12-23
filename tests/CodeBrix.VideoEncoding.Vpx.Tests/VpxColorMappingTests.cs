using CodeBrix.VideoEncoding.Vpx.Internal;
using CodeBrix.VideoProcessing.Core.Media;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class VpxColorMappingTests
{
    [Theory]
    [InlineData(VideoColorMatrix.Unspecified, 0, 2)]
    [InlineData(VideoColorMatrix.Bt601, 1, 6)]
    [InlineData(VideoColorMatrix.Bt709, 2, 1)]
    [InlineData(VideoColorMatrix.Bt2020NonConstant, 5, 9)]
    [InlineData(VideoColorMatrix.Bt2020Constant, 0, 10)]
    [InlineData(VideoColorMatrix.Rgb, 7, 0)]
    [InlineData(VideoColorMatrix.Other, 0, 2)]
    public void a_matrix_maps_to_the_vp9_colour_space_and_the_code_point(VideoColorMatrix matrix, int colorSpace, int codePoint)
    {
        //Assert
        VpxColorMapping.ToColorSpace(matrix).Should().Be(colorSpace);
        VpxColorMapping.ToCodePoint(matrix).Should().Be(codePoint);
    }

    [Theory]
    [InlineData(0, VideoColorMatrix.Unspecified)]
    [InlineData(1, VideoColorMatrix.Bt601)]
    [InlineData(2, VideoColorMatrix.Bt709)]
    [InlineData(3, VideoColorMatrix.Bt601)]
    [InlineData(4, VideoColorMatrix.Other)]
    [InlineData(5, VideoColorMatrix.Bt2020NonConstant)]
    [InlineData(6, VideoColorMatrix.Other)]
    [InlineData(7, VideoColorMatrix.Rgb)]
    public void ToMatrix_reads_the_vp9_colour_space(int colorSpace, VideoColorMatrix expected)
        => VpxColorMapping.ToMatrix(colorSpace).Should().Be(expected);

    [Theory]
    [InlineData(VideoColorRange.Unspecified, VideoColorMatrix.Bt709, false)]
    [InlineData(VideoColorRange.Limited, VideoColorMatrix.Bt709, false)]
    [InlineData(VideoColorRange.Full, VideoColorMatrix.Bt709, true)]
    [InlineData(VideoColorRange.Limited, VideoColorMatrix.Rgb, true)]
    public void IsFullRange_is_always_true_for_rgb(VideoColorRange range, VideoColorMatrix matrix, bool expected)
        => VpxColorMapping.IsFullRange(range, matrix).Should().Be(expected);
}
