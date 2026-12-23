using System;
using System.Collections.Generic;
using System.Linq;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class VpxEncoderTests
{
    [Fact]
    public void constructor_refuses_a_null_request()
    {
        //Act
        Action vp8 = () => new Vp8Encoder(null);
        Action vp9 = () => new Vp9Encoder(null);

        //Assert
        vp8.Should().Throw<ArgumentNullException>();
        vp9.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void constructor_keeps_its_own_copies_and_starts_nothing()
    {
        //Arrange
        VideoEncoderRequest request = CodecRun.Request();
        Vp9EncoderOptions options = new Vp9EncoderOptions { CpuUsed = 5 };

        //Act
        using Vp9Encoder encoder = new Vp9Encoder(request, options);
        request.Width = 64;
        options.CpuUsed = 1;
        encoder.Options.CpuUsed = 2;

        //Assert
        encoder.Request.Width.Should().Be(CodecRun.Width);
        encoder.Options.CpuUsed.Should().Be(5);
        encoder.IsStarted.Should().BeFalse();
        encoder.Codec.Should().Be(VpxCodec.Vp9);
    }

    public static TheoryData<string> WrongFrames() => new TheoryData<string> { "empty", "size", "layout", "depth" };

    [Theory]
    [MemberData(nameof(WrongFrames))]
    public void Encode_refuses_a_frame_that_does_not_match_the_request(string kind)
    {
        //Arrange
        using Vp9Encoder encoder = new Vp9Encoder(CodecRun.Request());
        VideoFrameData frame = kind switch
        {
            "size" => TestPicture.Create(VideoPixelLayout.I420, 160, 90).Frame,
            "layout" => TestPicture.Create(VideoPixelLayout.I444, 320, 180).Frame,
            "depth" => VideoFrameData.CreateI420(
                320,
                180,
                VideoPlane.FromArray(new byte[640 * 180], 640, 180),
                VideoPlane.FromArray(new byte[320 * 90], 320, 90),
                VideoPlane.FromArray(new byte[320 * 90], 320, 90),
                TimeSpan.Zero,
                0,
                default,
                10),
            _ => default,
        };

        //Act
        Action act = () => encoder.Encode(frame, false);

        //Assert
        act.Should().Throw<ArgumentException>();
        encoder.IsStarted.Should().BeFalse();
    }

    [Theory]
    [InlineData(VpxCodec.Vp8)]
    [InlineData(VpxCodec.Vp9)]
    public void packets_are_numbered_by_the_encoder_and_stamped_from_the_frame_rate(VpxCodec codec)
    {
        //Arrange
        VideoEncoderRequest request = CodecRun.Request();
        request.FrameRate = new FrameRate(30000, 1001);
        using VpxEncoder encoder = CodecRun.Encoder(codec, request);

        //Act
        List<EncodedVideoPacket> packets = CodecRun.EncodeAll(encoder, TestPicture.Sequence(VideoPixelLayout.I420, 320, 180, 30));

        //Assert
        packets.Select(p => p.FrameIndex).Should().Equal(Enumerable.Range(0, 30).Select(i => (long)i));
        packets.Select(p => p.Timestamp).Should().Equal(Enumerable.Range(0, 30).Select(i => request.FrameRate.TimestampOf(i)));
        packets[0].IsKeyFrame.Should().BeTrue();
        encoder.FramesSubmitted.Should().Be(30);
        encoder.PacketsProduced.Should().Be(30);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8)]
    [InlineData(VpxCodec.Vp9)]
    public void real_time_returns_each_packet_from_its_own_Encode_call(VpxCodec codec)
    {
        //Arrange
        using VpxEncoder encoder = CodecRun.Encoder(codec, CodecRun.Request(), VpxDeadline.Realtime);
        List<int> perCall = new List<int>();

        //Act
        foreach (TestPicture picture in TestPicture.Sequence(VideoPixelLayout.I420, 320, 180, 8))
        {
            encoder.Encode(picture.Frame, false);
            int count = 0;
            while (encoder.TryReadPacket(out EncodedVideoPacket _)) count++;
            perCall.Add(count);
        }

        //Assert
        perCall.Should().OnlyContain(c => c == 1);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8)]
    [InlineData(VpxCodec.Vp9)]
    public void live_streaming_settings_are_accepted(VpxCodec codec)
    {
        //Arrange
        VpxEncoderOptions options = codec == VpxCodec.Vp8
            ? new Vp8EncoderOptions { TokenPartitionsLog2 = 1 }
            : new Vp9EncoderOptions { AdaptiveQuantization = Vp9AdaptiveQuantization.CyclicRefresh, TileColumnsLog2 = 1, TileRowsLog2 = 0, FrameParallel = true, AutoAltRef = false };
        options.Deadline = VpxDeadline.Realtime;
        options.RateMode = VpxRateMode.ConstantBitrate;
        options.TargetBitrateKbps = 400;
        options.ErrorResilient = true;
        options.LagInFrames = 0;
        options.MinQuantizer = 2;
        options.MaxQuantizer = 56;
        options.BufferSizeMs = 1000;
        options.BufferInitialMs = 500;
        options.BufferOptimalMs = 600;
        options.UndershootPercent = 95;
        options.OvershootPercent = 15;
        options.MaxIntraBitratePercent = 300;
        options.NoiseSensitivity = 1;
        options.Sharpness = 1;
        options.StaticThreshold = 1;
        options.ScreenContent = true;
        VideoEncoderRequest request = CodecRun.Request();
        request.Quality = default;
        using VpxEncoder encoder = codec == VpxCodec.Vp8
            ? new Vp8Encoder(request, (Vp8EncoderOptions)options)
            : new Vp9Encoder(request, (Vp9EncoderOptions)options);

        //Act
        List<EncodedVideoPacket> packets = CodecRun.EncodeAll(encoder, TestPicture.Sequence(VideoPixelLayout.I420, 320, 180, 10));

        //Assert
        packets.Count.Should().Be(10);
    }

    [Fact]
    public void vp9_files_hold_frames_back_until_Flush()
    {
        //Arrange
        using Vp9Encoder encoder = new Vp9Encoder(CodecRun.Request());
        foreach (TestPicture picture in TestPicture.Sequence(VideoPixelLayout.I420, 320, 180, 8)) encoder.Encode(picture.Frame, false);
        bool early = encoder.TryReadPacket(out EncodedVideoPacket _);

        //Act
        encoder.Flush();
        encoder.Flush();
        int count = 0;
        while (encoder.TryReadPacket(out EncodedVideoPacket _)) count++;

        //Assert
        early.Should().BeFalse();
        count.Should().Be(8);
    }

    [Fact]
    public void Flush_of_a_never_started_encoder_produces_nothing()
    {
        //Arrange
        using Vp8Encoder encoder = new Vp8Encoder(CodecRun.Request());

        //Act
        encoder.Flush();
        bool any = encoder.TryReadPacket(out EncodedVideoPacket packet);

        //Assert
        any.Should().BeFalse();
        packet.IsEmpty.Should().BeTrue();
        encoder.IsFlushed.Should().BeTrue();
        encoder.IsStarted.Should().BeFalse();
    }

    [Fact]
    public void Encode_after_Flush_throws()
    {
        //Arrange
        using Vp8Encoder encoder = new Vp8Encoder(CodecRun.Request());
        VideoFrameData frame = TestPicture.Create(VideoPixelLayout.I420, 320, 180).Frame;
        encoder.Encode(frame, false);
        encoder.Flush();

        //Act
        Action act = () => encoder.Encode(frame, false);

        //Assert
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void every_method_after_Dispose_throws_and_the_properties_stay()
    {
        //Arrange
        Vp9Encoder encoder = new Vp9Encoder(CodecRun.Request());
        VideoFrameData frame = TestPicture.Create(VideoPixelLayout.I420, 320, 180).Frame;
        encoder.Encode(frame, false);
        encoder.Dispose();
        encoder.Dispose();

        //Act
        Action[] calls =
        {
            () => encoder.Start(),
            () => encoder.Encode(frame, false),
            () => encoder.Flush(),
            () => encoder.TryReadPacket(out EncodedVideoPacket _),
        };

        //Assert
        foreach (Action call in calls) call.Should().Throw<ObjectDisposedException>();
        encoder.IsDisposed.Should().BeTrue();
        encoder.FramesSubmitted.Should().Be(1);
    }
}
