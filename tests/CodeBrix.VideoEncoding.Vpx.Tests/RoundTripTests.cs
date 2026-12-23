using System;
using System.Collections.Generic;
using System.Linq;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;
using CodeBrix.VideoProcessing.Core.Output;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class RoundTripTests
{
    [Theory]
    [InlineData(VpxCodec.Vp8, VideoPixelLayout.I420, 320, 180)]
    [InlineData(VpxCodec.Vp8, VideoPixelLayout.I420, 161, 91)]
    [InlineData(VpxCodec.Vp9, VideoPixelLayout.I420, 320, 180)]
    [InlineData(VpxCodec.Vp9, VideoPixelLayout.I420, 161, 91)]
    [InlineData(VpxCodec.Vp9, VideoPixelLayout.I422, 320, 180)]
    [InlineData(VpxCodec.Vp9, VideoPixelLayout.I422, 161, 91)]
    [InlineData(VpxCodec.Vp9, VideoPixelLayout.I444, 320, 180)]
    [InlineData(VpxCodec.Vp9, VideoPixelLayout.I444, 161, 91)]
    public void decoded_pictures_match_the_encoded_ones(VpxCodec codec, VideoPixelLayout layout, int width, int height)
    {
        //Arrange
        List<TestPicture> pictures = TestPicture.Sequence(layout, width, height, 12);
        using VpxEncoder encoder = CodecRun.Encoder(codec, CodecRun.Request(layout, width, height));
        using VpxDecoder decoder = new VpxDecoder(codec);

        //Act
        List<EncodedVideoPacket> packets = CodecRun.EncodeAll(encoder, pictures);
        List<VideoFrameData> decoded = CodecRun.DecodeAll(decoder, packets);

        //Assert
        packets.Count.Should().Be(12);
        decoded.Should().OnlyContain(f => f.Width == width && f.Height == height && f.Layout == layout && f.BitDepth == 8);
        double worst = Enumerable.Range(0, 12).Min(i => CodecRun.Psnr(pictures[i], decoded[i]));
        worst.Should().BeGreaterThan(33);
    }

    [Theory]
    [InlineData(VideoPixelLayout.I420)]
    [InlineData(VideoPixelLayout.I422)]
    [InlineData(VideoPixelLayout.I444)]
    public void vp9_lossless_is_bit_exact(VideoPixelLayout layout)
    {
        //Arrange
        List<TestPicture> pictures = TestPicture.Sequence(layout, 161, 91, 6);
        VideoEncoderRequest request = CodecRun.Request(layout, 161, 91);
        request.Quality = default;
        request.Lossless = true;
        using Vp9Encoder encoder = new Vp9Encoder(request);
        using VpxDecoder decoder = new VpxDecoder(VpxCodec.Vp9);

        //Act
        List<VideoFrameData> decoded = CodecRun.DecodeAll(decoder, CodecRun.EncodeAll(encoder, pictures));

        //Assert
        for (int i = 0; i < pictures.Count; i++) double.IsPositiveInfinity(CodecRun.Psnr(pictures[i], decoded[i])).Should().BeTrue();
    }

    [Theory]
    [InlineData(VpxCodec.Vp8, VideoPixelLayout.I420)]
    [InlineData(VpxCodec.Vp9, VideoPixelLayout.I420)]
    [InlineData(VpxCodec.Vp9, VideoPixelLayout.I444)]
    public void row_padding_and_unequal_chroma_strides_do_not_change_the_output(VpxCodec codec, VideoPixelLayout layout)
    {
        //Arrange
        using VpxEncoder tight = CodecRun.Encoder(codec, CodecRun.Request(layout));
        using VpxEncoder padded = CodecRun.Encoder(codec, CodecRun.Request(layout));

        //Act
        List<EncodedVideoPacket> expected = CodecRun.EncodeAll(tight, new[] { TestPicture.Create(layout, 320, 180) });
        List<EncodedVideoPacket> actual = CodecRun.EncodeAll(padded, new[] { TestPicture.Create(layout, 320, 180, stridePadding: 13) });

        //Assert
        actual.Single().Data.ToArray().Should().Equal(expected.Single().Data.ToArray());
    }

    [Theory]
    [InlineData(VpxCodec.Vp8, VpxDeadline.GoodQuality)]
    [InlineData(VpxCodec.Vp8, VpxDeadline.Realtime)]
    [InlineData(VpxCodec.Vp9, VpxDeadline.GoodQuality)]
    [InlineData(VpxCodec.Vp9, VpxDeadline.Realtime)]
    public void a_forced_key_frame_is_a_key_frame_where_decoding_can_start(VpxCodec codec, VpxDeadline deadline)
    {
        //Arrange
        List<TestPicture> pictures = TestPicture.Sequence(VideoPixelLayout.I420, 320, 180, 14);
        using VpxEncoder encoder = CodecRun.Encoder(codec, CodecRun.Request(), deadline);
        using VpxDecoder decoder = new VpxDecoder(codec);

        //Act
        List<EncodedVideoPacket> packets = CodecRun.EncodeAll(encoder, pictures, 7);
        List<VideoFrameData> tail = CodecRun.DecodeAll(decoder, packets.Skip(7));

        //Assert
        CodecRun.KeyFrames(packets).Should().Equal(0, 7);
        CodecRun.Psnr(pictures[7], tail[0]).Should().BeGreaterThan(30);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8, 5)]
    [InlineData(VpxCodec.Vp9, 5)]
    [InlineData(VpxCodec.Vp8, 1)]
    [InlineData(VpxCodec.Vp9, 1)]
    public void MaxKeyFrameInterval_bounds_the_distance_between_key_frames(VpxCodec codec, int interval)
    {
        //Arrange
        VideoEncoderRequest request = CodecRun.Request();
        request.MaxKeyFrameInterval = interval;
        using VpxEncoder encoder = CodecRun.Encoder(codec, request, VpxDeadline.Realtime);

        //Act
        int[] keys = CodecRun.KeyFrames(CodecRun.EncodeAll(encoder, TestPicture.Sequence(VideoPixelLayout.I420, 320, 180, 16)));

        //Assert
        keys[0].Should().Be(0);
        keys.Append(16).Zip(keys.Skip(1).Append(16), (a, b) => b - a).Max().Should().BeLessThanOrEqualTo(interval);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8)]
    [InlineData(VpxCodec.Vp9)]
    public void without_automatic_key_frames_a_scene_cut_is_not_a_key_frame(VpxCodec codec)
    {
        //Arrange
        VideoEncoderRequest request = CodecRun.Request();
        using VpxEncoder encoder = codec == VpxCodec.Vp8
            ? new Vp8Encoder(request, new Vp8EncoderOptions { AutomaticKeyFrames = false })
            : new Vp9Encoder(request, new Vp9EncoderOptions { AutomaticKeyFrames = false });

        //Act
        List<EncodedVideoPacket> packets = CodecRun.EncodeAll(
            encoder,
            Enumerable.Range(0, 12).Select(i => TestPicture.Create(VideoPixelLayout.I420, 320, 180, i, scene: i < 6 ? 0 : 1)));

        //Assert
        CodecRun.KeyFrames(packets).Should().Equal(0);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8)]
    [InlineData(VpxCodec.Vp9)]
    public void constant_bitrate_stays_near_the_target(VpxCodec codec)
    {
        //Arrange
        const int frames = 150;
        const int target = 300;
        VideoEncoderRequest request = CodecRun.Request();
        request.Quality = VideoQuality.TargetBitrate(target);
        request.Speed = 0;
        request.CodecOptions["deadline"] = "rt";
        request.CodecOptions["end-usage"] = "cbr";
        request.CodecOptions["buf-sz"] = "1000";
        request.CodecOptions["buf-initial-sz"] = "500";
        request.CodecOptions["buf-optimal-sz"] = "600";
        using VpxEncoder encoder = CodecRun.Encoder(codec, request);

        //Act
        List<EncodedVideoPacket> packets = CodecRun.EncodeAll(encoder, Enumerable.Range(0, frames).Select(i => Noisy(i)));

        //Assert
        double kbps = packets.Sum(p => (long)p.Data.Length) * 8.0 / 1000 / (frames / 30.0);
        kbps.Should().BeInRange(target * 0.8, target * 1.2);
    }

    [Theory]
    [InlineData(VideoColorMatrix.Bt601, VideoColorRange.Limited, VideoPixelLayout.I420)]
    [InlineData(VideoColorMatrix.Bt709, VideoColorRange.Full, VideoPixelLayout.I420)]
    [InlineData(VideoColorMatrix.Bt2020NonConstant, VideoColorRange.Limited, VideoPixelLayout.I422)]
    [InlineData(VideoColorMatrix.Unspecified, VideoColorRange.Limited, VideoPixelLayout.I420)]
    [InlineData(VideoColorMatrix.Rgb, VideoColorRange.Full, VideoPixelLayout.I444)]
    public void vp9_carries_the_colour_matrix_and_range(VideoColorMatrix matrix, VideoColorRange range, VideoPixelLayout layout)
    {
        //Arrange
        VideoEncoderRequest request = CodecRun.Request(layout);
        request.ColorMatrix = matrix;
        request.ColorRange = range;
        using Vp9Encoder encoder = new Vp9Encoder(request);
        using VpxDecoder decoder = new VpxDecoder(VpxCodec.Vp9);

        //Act
        CodecRun.DecodeAll(decoder, CodecRun.EncodeAll(encoder, TestPicture.Sequence(layout, 320, 180, 2)));

        //Assert
        decoder.ColorMatrix.Should().Be(matrix);
        decoder.ColorRange.Should().Be(range);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8, VpxRateMode.ConstantQuality, VpxDeadline.BestQuality, 0)]
    [InlineData(VpxCodec.Vp8, VpxRateMode.ConstrainedQuality, VpxDeadline.GoodQuality, 10)]
    [InlineData(VpxCodec.Vp8, VpxRateMode.VariableBitrate, VpxDeadline.GoodQuality, 25)]
    [InlineData(VpxCodec.Vp9, VpxRateMode.ConstantQuality, VpxDeadline.BestQuality, 5)]
    [InlineData(VpxCodec.Vp9, VpxRateMode.ConstrainedQuality, VpxDeadline.GoodQuality, 0)]
    [InlineData(VpxCodec.Vp9, VpxRateMode.VariableBitrate, VpxDeadline.GoodQuality, 25)]
    public void every_rate_mode_and_look_ahead_gives_one_packet_per_frame(VpxCodec codec, VpxRateMode mode, VpxDeadline deadline, int lag)
    {
        //Arrange
        List<TestPicture> pictures = TestPicture.Sequence(VideoPixelLayout.I420, 176, 144, 30);
        VpxEncoderOptions options = codec == VpxCodec.Vp8 ? new Vp8EncoderOptions() : new Vp9EncoderOptions();
        options.RateMode = mode;
        options.Deadline = deadline;
        options.LagInFrames = lag;
        if (mode != VpxRateMode.ConstantQuality) options.TargetBitrateKbps = 1000;
        VideoEncoderRequest request = CodecRun.Request(width: 176, height: 144);
        request.Quality = default;
        using VpxEncoder encoder = codec == VpxCodec.Vp8
            ? new Vp8Encoder(request, (Vp8EncoderOptions)options)
            : new Vp9Encoder(request, (Vp9EncoderOptions)options);
        using VpxDecoder decoder = new VpxDecoder(codec);

        //Act
        List<EncodedVideoPacket> packets = CodecRun.EncodeAll(encoder, pictures, 12);
        List<VideoFrameData> decoded = CodecRun.DecodeAll(decoder, packets);

        //Assert
        packets.Select(p => p.FrameIndex).Should().Equal(Enumerable.Range(0, 30).Select(i => (long)i));
        packets[12].IsKeyFrame.Should().BeTrue();
        Enumerable.Range(0, 30).Min(i => CodecRun.Psnr(pictures[i], decoded[i])).Should().BeGreaterThan(28);
    }

    [Fact]
    public void vp8_leaves_the_colour_unspecified()
    {
        //Arrange
        using VpxDecoder decoder = new VpxDecoder(VpxCodec.Vp8);

        //Act
        CodecRun.DecodeAll(decoder, CodecRun.Packets(VpxCodec.Vp8, 1));

        //Assert
        decoder.ColorMatrix.Should().Be(VideoColorMatrix.Unspecified);
        decoder.ColorRange.Should().Be(VideoColorRange.Unspecified);
    }

    // A sequence whose noise changes in every frame, so the encoder always has bits to spend.
    private static TestPicture Noisy(int index)
    {
        TestPicture picture = TestPicture.Create(VideoPixelLayout.I420, 320, 180, index);
        Random random = new Random(index);
        for (int i = 0; i < picture.Y.Length; i++) picture.Y[i] = (byte)Math.Clamp(picture.Y[i] + random.Next(-10, 11), 0, 255);
        return picture;
    }
}
