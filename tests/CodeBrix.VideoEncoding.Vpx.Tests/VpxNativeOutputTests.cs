using System;
using CodeBrix.VideoEncoding.Vpx.Internal;
using CodeBrix.VideoProcessing.Core.Frames;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class VpxNativeOutputTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void CheckPacketLength_refuses_an_empty_or_negative_length(int length)
        => ((Action)(() => VpxNativeOutput.CheckPacketLength(length))).Should().Throw<VpxException>().Which.Error.Should().Be(VpxError.CodecFault);

    [Theory]
    [InlineData(99)]
    [InlineData(101)]
    public void CheckCopied_refuses_another_size_than_described(int copied)
        => ((Action)(() => VpxNativeOutput.CheckCopied(copied, 100))).Should().Throw<VpxException>();

    [Theory]
    [InlineData(-1, 5)]
    [InlineData(5, 5)]
    public void CheckPacketPosition_refuses_a_frame_that_was_not_submitted(long pts, long submitted)
        => ((Action)(() => VpxNativeOutput.CheckPacketPosition(pts, submitted))).Should().Throw<VpxException>();

    [Theory]
    [InlineData(0, 10, 0)]
    [InlineData(10, -1, 0)]
    [InlineData(16385, 1, 0)]
    [InlineData(int.MaxValue, int.MaxValue, 0)]
    [InlineData(101, 100, 0)]
    [InlineData(100, 100, 3)]
    [InlineData(100, 100, -1)]
    public void CheckPicture_refuses_impossible_or_too_large_pictures(int width, int height, int layout)
        => ((Action)(() => VpxNativeOutput.CheckPicture(width, height, layout, 10000))).Should().Throw<VpxException>();

    [Fact]
    public void CheckPicture_accepts_a_picture_at_the_limit()
        => ((Action)(() => VpxNativeOutput.CheckPicture(100, 100, 2, 10000))).Should().NotThrow();

    [Fact]
    public void CheckPlane_accepts_padding_and_an_unpadded_last_row()
    {
        //Arrange
        VideoPlane plane = new VideoPlane(new byte[(32 * 3) + 20], 32, 20, 4);

        //Act
        Action act = () => VpxNativeOutput.CheckPlane(plane, 20, 4, "Y");

        //Assert
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(21, 4)]
    [InlineData(20, 5)]
    public void CheckPlane_refuses_a_plane_smaller_than_the_encoder_reads(int rowBytes, int rows)
    {
        //Arrange
        VideoPlane plane = VideoPlane.FromArray(new byte[20 * 4], 20, 4);

        //Act
        Action act = () => VpxNativeOutput.CheckPlane(plane, rowBytes, rows, "V");

        //Assert
        act.Should().Throw<ArgumentException>().WithMessage("*V plane*");
    }

    [Fact]
    public void CheckPlane_refuses_the_empty_plane()
        => ((Action)(() => VpxNativeOutput.CheckPlane(default, 20, 4, "U"))).Should().Throw<ArgumentException>().WithMessage("*no U plane*");
}
