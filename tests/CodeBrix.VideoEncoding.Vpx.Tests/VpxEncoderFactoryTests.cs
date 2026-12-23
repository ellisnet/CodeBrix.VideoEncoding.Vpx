using System;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class VpxEncoderFactoryTests
{
    [Fact]
    public void the_factories_describe_themselves()
    {
        //Arrange
        Vp8EncoderFactory vp8 = new Vp8EncoderFactory();
        Vp9EncoderFactory vp9 = new Vp9EncoderFactory();

        //Assert
        vp8.CodecId.Should().Be("vp8");
        vp9.CodecId.Should().Be("vp9");
        vp8.Capabilities.PixelLayouts.Should().Be(VideoEncoderPixelLayouts.I420);
        vp8.Capabilities.SupportsLossless.Should().BeFalse();
        vp9.Capabilities.PixelLayouts.Should().Be(VideoEncoderPixelLayouts.I420 | VideoEncoderPixelLayouts.I422 | VideoEncoderPixelLayouts.I444);
        vp9.Capabilities.BitDepths.Should().Be(VideoEncoderBitDepths.Depth8);
        vp9.Capabilities.SupportsLossless.Should().BeTrue();
        vp9.ToString().Should().Contain("vp9");
    }

    [Fact]
    public void Create_returns_a_started_encoder_with_the_factorys_options()
    {
        //Arrange
        Vp9EncoderOptions options = new Vp9EncoderOptions { Deadline = VpxDeadline.Realtime };
        Vp9EncoderFactory factory = new Vp9EncoderFactory(options);
        options.Deadline = VpxDeadline.BestQuality;

        //Act
        using IVideoEncoder encoder = factory.Create(CodecRun.Request());

        //Assert
        Vp9Encoder vp9 = encoder.Should().BeOfType<Vp9Encoder>().Which;
        vp9.IsStarted.Should().BeTrue();
        vp9.Options.Deadline.Should().Be(VpxDeadline.Realtime);
    }

    [Fact]
    public void Create_refuses_what_the_contract_says_it_refuses()
    {
        //Arrange
        Vp8EncoderFactory factory = new Vp8EncoderFactory();
        VideoEncoderRequest unknownOption = CodecRun.Request();
        unknownOption.CodecOptions["no-such-option"] = "1";

        //Act
        Action nothing = () => factory.Create(null);
        Action layout = () => factory.Create(CodecRun.Request(VideoPixelLayout.Nv12));
        Action option = () => factory.Create(unknownOption);

        //Assert
        nothing.Should().Throw<ArgumentNullException>();
        layout.Should().Throw<NotSupportedException>();
        option.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void constructor_checks_the_options()
        => ((Action)(() => new Vp8EncoderFactory(new Vp8EncoderOptions { Sharpness = 9 }))).Should().Throw<ArgumentOutOfRangeException>();
}
