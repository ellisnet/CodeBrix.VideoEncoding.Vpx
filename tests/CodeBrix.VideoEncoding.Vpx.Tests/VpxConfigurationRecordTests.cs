using System;
using CodeBrix.VideoEncoding.Vpx.Internal;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;
using CodeBrix.VideoProcessing.Core.Output;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class VpxConfigurationRecordTests
{
    [Theory]
    [InlineData(256, 144, 15, 0, 10)]
    [InlineData(320, 180, 30, 0, 11)]
    [InlineData(640, 360, 30, 0, 21)]
    [InlineData(1280, 720, 30, 0, 31)]
    [InlineData(1920, 1080, 30, 0, 40)]
    [InlineData(1920, 1080, 60, 0, 41)]
    [InlineData(3840, 2160, 30, 0, 50)]
    [InlineData(3840, 2160, 60, 0, 51)]
    [InlineData(1920, 1080, 30, 25000, 41)]
    [InlineData(2000, 16, 30, 0, 30)]
    [InlineData(16384, 16384, 30, 0, 0)]
    public void SelectLevel_picks_the_lowest_level_that_fits(int width, int height, double rate, int bitrate, int expected)
        => VpxConfigurationRecord.SelectLevel(width, height, rate, bitrate).Should().Be(expected);

    [Theory]
    [InlineData(VideoPixelLayout.I420, 0, 0x82)]
    [InlineData(VideoPixelLayout.I422, 1, 0x84)]
    [InlineData(VideoPixelLayout.I444, 1, 0x86)]
    public void Build_writes_profile_depth_and_chroma_layout(VideoPixelLayout layout, int profile, int packed)
    {
        //Arrange
        VideoEncoderRequest request = CodecRun.Request(layout);

        //Act
        byte[] record = VpxConfigurationRecord.Build(request, 0);

        //Assert
        record.Should().Equal((byte)profile, (byte)11, (byte)packed, (byte)1, (byte)1, (byte)1, (byte)0, (byte)0);
    }

    [Fact]
    public void Build_writes_the_colour_and_the_range()
    {
        //Arrange
        VideoEncoderRequest request = CodecRun.Request();
        request.ColorPrimaries = VideoColorPrimaries.Bt2020;
        request.ColorTransfer = VideoColorTransfer.Pq;
        request.ColorMatrix = VideoColorMatrix.Bt2020NonConstant;
        request.ColorRange = VideoColorRange.Full;

        //Act
        byte[] record = VpxConfigurationRecord.Build(request, 0);

        //Assert
        record[2].Should().Be((byte)0x83);
        record.AsSpan(3, 3).ToArray().Should().Equal((byte)9, (byte)16, (byte)9);
    }

    [Fact]
    public void the_encoder_knows_its_record_from_the_start()
    {
        //Arrange
        VideoEncoderRequest request = CodecRun.Request(width: 1920, height: 1080);
        request.Quality = VideoQuality.TargetBitrate(25000);

        //Act
        using Vp9Encoder encoder = new Vp9Encoder(request);

        //Assert
        encoder.IsStarted.Should().BeFalse();
        encoder.CodecConfigurationRecord.Length.Should().Be(VpxConfigurationRecord.Length);
        encoder.CodecConfigurationRecord.Span[1].Should().Be((byte)41);
    }
}
