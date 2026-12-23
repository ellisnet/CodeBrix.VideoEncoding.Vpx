using System;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class VpxEncoderOptionsTests
{
    public static TheoryData<string, Action<Vp9EncoderOptions>> OutOfRange() => new TheoryData<string, Action<Vp9EncoderOptions>>
    {
        { "Deadline", o => o.Deadline = (VpxDeadline)9 },
        { "RateMode", o => o.RateMode = (VpxRateMode)9 },
        { "CpuUsed", o => o.CpuUsed = 10 },
        { "TargetBitrateKbps", o => o.TargetBitrateKbps = 0 },
        { "QualityLevel", o => o.QualityLevel = 64 },
        { "LagInFrames", o => o.LagInFrames = 26 },
        { "MinQuantizer", o => o.MinQuantizer = -1 },
        { "MaxQuantizer", o => o.MaxQuantizer = 64 },
        { "BufferSizeMs", o => o.BufferSizeMs = 0 },
        { "UndershootPercent", o => o.UndershootPercent = 101 },
        { "NoiseSensitivity", o => o.NoiseSensitivity = 7 },
        { "Sharpness", o => o.Sharpness = 8 },
        { "TileColumnsLog2", o => o.TileColumnsLog2 = 7 },
        { "TileRowsLog2", o => o.TileRowsLog2 = 3 },
        { "AdaptiveQuantization", o => o.AdaptiveQuantization = (Vp9AdaptiveQuantization)5 },
    };

    [Theory]
    [MemberData(nameof(OutOfRange), DisableDiscoveryEnumeration = true)]
    public void Validate_names_the_value_that_is_out_of_range(string name, Action<Vp9EncoderOptions> change)
    {
        //Arrange
        Vp9EncoderOptions options = new Vp9EncoderOptions();
        change(options);

        //Act
        Action act = () => options.Validate();

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>().Which.ParamName.Should().Be(name);
    }

    [Theory]
    [InlineData(-16)]
    [InlineData(16)]
    public void Validate_accepts_the_vp8_speed_range(int cpuUsed)
        => ((Action)(() => new Vp8EncoderOptions { CpuUsed = cpuUsed }.Validate())).Should().NotThrow();

    [Fact]
    public void Clone_is_independent()
    {
        //Arrange
        Vp8EncoderOptions options = new Vp8EncoderOptions { TokenPartitionsLog2 = 1 };

        //Act
        Vp8EncoderOptions copy = options.Clone();
        options.TokenPartitionsLog2 = 3;

        //Assert
        copy.TokenPartitionsLog2.Should().Be(1);
        copy.Codec.Should().Be(VpxCodec.Vp8);
    }
}
