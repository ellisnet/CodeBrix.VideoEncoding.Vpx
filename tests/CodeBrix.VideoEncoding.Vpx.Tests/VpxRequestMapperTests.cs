using System;
using CodeBrix.VideoEncoding.Vpx.Internal;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;
using CodeBrix.VideoProcessing.Core.Output;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class VpxRequestMapperTests
{
    private static VideoEncoderRequest Request(VideoPixelLayout layout = VideoPixelLayout.I420) => new VideoEncoderRequest
    {
        Width = 320,
        Height = 180,
        PixelLayout = layout,
        FrameRate = new FrameRate(30000, 1001),
    };

    private static VpxNativeSettings Map(VideoEncoderRequest request, VpxEncoderOptions options = null, int processors = 8) =>
        VpxRequestMapper.Map(request, options ?? new Vp9EncoderOptions(), processors);

    [Theory]
    [InlineData(VideoPixelLayout.Nv12)]
    [InlineData(VideoPixelLayout.Rgba)]
    [InlineData(VideoPixelLayout.Bgra)]
    [InlineData(VideoPixelLayout.Gray)]
    public void Map_refuses_layouts_neither_codec_takes(VideoPixelLayout layout)
    {
        //Act
        Action vp8 = () => Map(Request(layout), new Vp8EncoderOptions());
        Action vp9 = () => Map(Request(layout));

        //Assert
        vp8.Should().Throw<NotSupportedException>().WithMessage("*planar I420 frames*");
        vp9.Should().Throw<NotSupportedException>().WithMessage("*I420, I422 or I444*");
    }

    [Theory]
    [InlineData(VideoPixelLayout.I422)]
    [InlineData(VideoPixelLayout.I444)]
    public void Map_refuses_other_chroma_layouts_for_vp8(VideoPixelLayout layout)
        => ((Action)(() => Map(Request(layout), new Vp8EncoderOptions()))).Should().Throw<NotSupportedException>();

    [Theory]
    [InlineData(10)]
    [InlineData(12)]
    public void Map_refuses_high_bit_depth(int bitDepth)
    {
        //Arrange
        VideoEncoderRequest request = Request();
        request.BitDepth = bitDepth;

        //Act
        Action act = () => Map(request);

        //Assert
        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void Map_refuses_lossless_vp8()
    {
        //Arrange
        VideoEncoderRequest request = Request();
        request.Lossless = true;

        //Act
        Action act = () => Map(request, new Vp8EncoderOptions());

        //Assert
        act.Should().Throw<NotSupportedException>();
    }

    [Theory]
    [InlineData(VpxCodec.Vp8, 16383, true)]
    [InlineData(VpxCodec.Vp8, 16384, false)]
    [InlineData(VpxCodec.Vp9, 16384, true)]
    [InlineData(VpxCodec.Vp9, 16385, false)]
    public void Map_checks_the_largest_dimension(VpxCodec codec, int width, bool accepted)
    {
        //Arrange
        VideoEncoderRequest request = Request();
        request.Width = width;
        VpxEncoderOptions options = codec == VpxCodec.Vp8 ? new Vp8EncoderOptions() : new Vp9EncoderOptions();

        //Act
        Exception refused = Record.Exception(() => Map(request, options));

        //Assert
        (refused == null).Should().Be(accepted);
        if (!accepted) refused.Should().BeOfType<ArgumentOutOfRangeException>().Which.ParamName.Should().Be("Width");
    }

    [Fact]
    public void Map_refuses_444_pictures_the_encoder_cannot_buffer()
    {
        //Arrange
        VideoEncoderRequest request = Request(VideoPixelLayout.I444);
        request.Width = 16384;
        request.Height = 8193;

        //Act
        Action act = () => Map(request);

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Map_uses_the_inverse_frame_rate_as_timebase()
    {
        //Act
        VpxNativeSettings settings = Map(Request());

        //Assert
        settings.TimebaseNumerator.Should().Be(1001);
        settings.TimebaseDenominator.Should().Be(30000);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(16, 20)]
    [InlineData(23, 28)]
    [InlineData(51, 63)]
    public void ToNativeQuality_maps_linearly(int level, int expected) => VpxRequestMapper.ToNativeQuality(level).Should().Be(expected);

    [Fact]
    public void Map_uses_constant_quality_by_default()
    {
        //Act
        VpxNativeSettings settings = Map(Request());

        //Assert
        settings.Find(VpxConstants.OptRateMode).Should().Be(VpxConstants.RateConstantQuality);
        settings.Find(VpxConstants.OptQuality).Should().BeNull();
    }

    [Fact]
    public void Map_turns_a_target_bitrate_into_variable_bitrate()
    {
        //Arrange
        VideoEncoderRequest request = Request();
        request.Quality = VideoQuality.TargetBitrate(1500);

        //Act
        VpxNativeSettings settings = Map(request);

        //Assert
        settings.Find(VpxConstants.OptRateMode).Should().Be(VpxConstants.RateVariableBitrate);
        settings.Find(VpxConstants.OptTargetBitrateKbps).Should().Be(1500);
    }

    [Fact]
    public void Map_combines_a_quality_level_with_a_bitrate_limit()
    {
        //Arrange
        VideoEncoderRequest request = Request();
        request.Quality = VideoQuality.ConstantQuality(16);

        //Act
        VpxNativeSettings settings = Map(request, new Vp9EncoderOptions { RateMode = VpxRateMode.ConstrainedQuality, TargetBitrateKbps = 900 });

        //Assert
        settings.Find(VpxConstants.OptRateMode).Should().Be(VpxConstants.RateConstrainedQuality);
        settings.Find(VpxConstants.OptQuality).Should().Be(20);
        settings.Find(VpxConstants.OptTargetBitrateKbps).Should().Be(900);
    }

    public static TheoryData<string, Vp9EncoderOptions> Contradictions() => new TheoryData<string, Vp9EncoderOptions>
    {
        { "", new Vp9EncoderOptions { RateMode = VpxRateMode.ConstantBitrate } },
        { "", new Vp9EncoderOptions { RateMode = VpxRateMode.ConstantQuality, TargetBitrateKbps = 100 } },
        { "", new Vp9EncoderOptions { MinQuantizer = 5 } },
        { "", new Vp9EncoderOptions { TargetBitrateKbps = 100, MinQuantizer = 40, MaxQuantizer = 30 } },
        { "", new Vp9EncoderOptions { TargetBitrateKbps = 100, QualityLevel = 30 } },
        { "", new Vp9EncoderOptions { RateMode = VpxRateMode.ConstrainedQuality, TargetBitrateKbps = 100, QualityLevel = 50, MaxQuantizer = 40 } },
        { "", new Vp9EncoderOptions { Deadline = VpxDeadline.Realtime, LagInFrames = 5 } },
        { "lossless", new Vp9EncoderOptions { TargetBitrateKbps = 100 } },
        { "lossless", new Vp9EncoderOptions { MaxQuantizer = 10 } },
        { "interval", new Vp9EncoderOptions { AutomaticKeyFrames = false } },
        { "rgb", new Vp9EncoderOptions() },
    };

    [Theory]
    [MemberData(nameof(Contradictions), DisableDiscoveryEnumeration = true)]
    public void Map_refuses_settings_that_contradict_each_other(string requestKind, Vp9EncoderOptions options)
    {
        //Arrange
        VideoEncoderRequest request = Request();
        if (requestKind == "lossless") request.Lossless = true;
        if (requestKind == "interval") request.MaxKeyFrameInterval = 10;
        if (requestKind == "rgb") request.ColorMatrix = VideoColorMatrix.Rgb;

        //Act
        Action act = () => Map(request, options);

        //Assert
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(VpxCodec.Vp8, VpxDeadline.GoodQuality, 0, 2)]
    [InlineData(VpxCodec.Vp8, VpxDeadline.Realtime, 0, -6)]
    [InlineData(VpxCodec.Vp8, VpxDeadline.GoodQuality, 4, 4)]
    [InlineData(VpxCodec.Vp8, VpxDeadline.Realtime, 12, -12)]
    [InlineData(VpxCodec.Vp9, VpxDeadline.GoodQuality, 0, 2)]
    [InlineData(VpxCodec.Vp9, VpxDeadline.Realtime, 0, 7)]
    [InlineData(VpxCodec.Vp9, VpxDeadline.Realtime, 9, 9)]
    public void Map_turns_the_speed_into_cpu_used(VpxCodec codec, VpxDeadline deadline, int speed, int expected)
    {
        //Arrange
        VideoEncoderRequest request = Request();
        request.Speed = speed;
        VpxEncoderOptions options = codec == VpxCodec.Vp8 ? new Vp8EncoderOptions() : new Vp9EncoderOptions();
        options.Deadline = deadline;

        //Act
        VpxNativeSettings settings = Map(request, options);

        //Assert
        settings.Find(VpxConstants.OptCpuUsed).Should().Be(expected);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8, 17)]
    [InlineData(VpxCodec.Vp9, 10)]
    public void Map_refuses_a_speed_above_the_codecs_range(VpxCodec codec, int speed)
    {
        //Arrange
        VideoEncoderRequest request = Request();
        request.Speed = speed;

        //Act
        Action act = () => Map(request, codec == VpxCodec.Vp8 ? new Vp8EncoderOptions() : new Vp9EncoderOptions());

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>().Which.ParamName.Should().Be("Speed");
    }

    [Theory]
    [InlineData(0, 4, 4)]
    [InlineData(0, 128, 16)]
    [InlineData(33, 4, 33)]
    public void Map_chooses_the_threads(int requested, int processors, int expected)
    {
        //Arrange
        VideoEncoderRequest request = Request();
        request.Threads = requested;

        //Act
        VpxNativeSettings settings = Map(request, null, processors);

        //Assert
        settings.Find(VpxConstants.OptThreads).Should().Be(expected);
    }

    [Fact]
    public void Map_sets_no_vp9_option_for_vp8()
    {
        //Act
        VpxNativeSettings settings = Map(Request(), new Vp8EncoderOptions { TokenPartitionsLog2 = 2 });

        //Assert
        settings.Find(VpxConstants.OptColorSpace).Should().BeNull();
        settings.Find(VpxConstants.OptRowMultithreading).Should().BeNull();
        settings.Find(VpxConstants.OptTokenPartitionsLog2).Should().Be(2);
    }

    [Fact]
    public void Map_applies_codec_options_over_the_properties_without_changing_them()
    {
        //Arrange
        VideoEncoderRequest request = Request();
        request.CodecOptions["cpu-used"] = "3";
        Vp9EncoderOptions options = new Vp9EncoderOptions { CpuUsed = 1 };

        //Act
        VpxNativeSettings settings = Map(request, options);

        //Assert
        settings.Find(VpxConstants.OptCpuUsed).Should().Be(3);
        options.CpuUsed.Should().Be(1);
    }
}
