using System;
using System.Collections.Generic;
using CodeBrix.VideoEncoding.Vpx.Internal;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class VpxCodecOptionsTests
{
    [Fact]
    public void Apply_sets_every_shared_property()
    {
        //Arrange
        Vp8EncoderOptions options = new Vp8EncoderOptions();

        //Act
        VpxCodecOptions.Apply(
            new Dictionary<string, string>
            {
                ["deadline"] = "rt", ["end-usage"] = "cbr", ["tune-content"] = "screen", ["cpu-used"] = "-8", ["target-bitrate"] = "700",
                ["cq-level"] = "12", ["lag-in-frames"] = "3", ["error-resilient"] = "1", ["min-q"] = "4", ["max-q"] = "56", ["buf-sz"] = "1000",
                ["buf-initial-sz"] = "500", ["buf-optimal-sz"] = "600", ["undershoot-pct"] = "95", ["overshoot-pct"] = "15",
                ["max-intra-rate"] = "300", ["noise-sensitivity"] = "2", ["sharpness"] = "1", ["static-thresh"] = "100", ["token-parts"] = "2",
            },
            options);

        //Assert
        options.Should().BeEquivalentTo(new Vp8EncoderOptions
        {
            Deadline = VpxDeadline.Realtime, RateMode = VpxRateMode.ConstantBitrate, ScreenContent = true, CpuUsed = -8, TargetBitrateKbps = 700,
            QualityLevel = 12, LagInFrames = 3, ErrorResilient = true, MinQuantizer = 4, MaxQuantizer = 56, BufferSizeMs = 1000,
            BufferInitialMs = 500, BufferOptimalMs = 600, UndershootPercent = 95, OvershootPercent = 15,
            MaxIntraBitratePercent = 300, NoiseSensitivity = 2, Sharpness = 1, StaticThreshold = 100, TokenPartitionsLog2 = 2,
        });
    }

    [Fact]
    public void Apply_sets_every_vp9_property()
    {
        //Arrange
        Vp9EncoderOptions options = new Vp9EncoderOptions();

        //Act
        VpxCodecOptions.Apply(
            new Dictionary<string, string>
            {
                ["row-mt"] = "0", ["tile-columns"] = "2", ["tile-rows"] = "1", ["aq-mode"] = "3", ["frame-parallel"] = "0", ["auto-alt-ref"] = "0",
            },
            options);

        //Assert
        options.Should().BeEquivalentTo(new Vp9EncoderOptions
        {
            RowMultithreading = false, TileColumnsLog2 = 2, TileRowsLog2 = 1,
            AdaptiveQuantization = Vp9AdaptiveQuantization.CyclicRefresh, FrameParallel = false, AutoAltRef = false,
        });
    }

    [Theory]
    [InlineData("no-such-option", "1")]
    [InlineData("row-mt", "1")]
    [InlineData("cpu-used", "17")]
    [InlineData("cpu-used", "fast")]
    [InlineData("cpu-used", " 3")]
    [InlineData("error-resilient", "yes")]
    [InlineData("deadline", "soon")]
    [InlineData("end-usage", "abr")]
    [InlineData("tune-content", "film")]
    public void Apply_refuses_unknown_names_and_bad_values_for_vp8(string name, string value)
    {
        //Act
        Action act = () => VpxCodecOptions.Apply(new Dictionary<string, string> { [name] = value }, new Vp8EncoderOptions());

        //Assert
        act.Should().Throw<ArgumentException>().WithMessage($"*'{name}'*");
    }

    [Theory]
    [InlineData("token-parts", "1")]
    [InlineData("aq-mode", "5")]
    [InlineData("cpu-used", "-1")]
    public void Apply_refuses_what_vp9_does_not_have(string name, string value)
    {
        //Act
        Action act = () => VpxCodecOptions.Apply(new Dictionary<string, string> { [name] = value }, new Vp9EncoderOptions());

        //Assert
        act.Should().Throw<ArgumentException>().WithMessage($"*'{name}'*");
    }
}
