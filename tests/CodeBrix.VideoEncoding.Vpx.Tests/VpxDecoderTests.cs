using System;
using System.Collections.Generic;
using System.Linq;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class VpxDecoderTests
{
    [Fact]
    public void constructor_refuses_an_unknown_codec()
    {
        //Act
        Action act = () => new VpxDecoder((VpxCodec)3);

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void constructor_keeps_its_own_copy_of_the_options()
    {
        //Arrange
        VpxDecoderOptions options = new VpxDecoderOptions { Threads = 3, FrameSizeLimit = 1000 };

        //Act
        using VpxDecoder decoder = new VpxDecoder(VpxCodec.Vp9, options);
        options.Threads = 5;

        //Assert
        decoder.Options.Threads.Should().Be(3);
        decoder.Options.FrameSizeLimit.Should().Be(1000);
        decoder.Codec.Should().Be(VpxCodec.Vp9);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8)]
    [InlineData(VpxCodec.Vp9)]
    public void Decode_numbers_and_stamps_pictures(VpxCodec codec)
    {
        //Arrange
        List<EncodedVideoPacket> packets = CodecRun.Packets(codec, 4);
        using VpxDecoder fromPackets = new VpxDecoder(codec);
        using VpxDecoder fromBytes = new VpxDecoder(codec);

        //Act
        List<VideoFrameData> frames = CodecRun.DecodeAll(fromPackets, packets);
        bool shown = fromBytes.Decode(packets[0].Data.Span, TimeSpan.FromSeconds(9), out VideoFrameData first);

        //Assert
        frames.Select(f => f.FrameIndex).Should().Equal(0L, 1L, 2L, 3L);
        frames.Select(f => f.Timestamp).Should().Equal(packets.Select(p => p.Timestamp));
        fromPackets.FramesDecoded.Should().Be(4);
        shown.Should().BeTrue();
        first.Timestamp.Should().Be(TimeSpan.FromSeconds(9));
        first.FrameIndex.Should().Be(0);
    }

    [Fact]
    public void Decode_returns_pictures_that_stay_valid()
    {
        //Arrange
        List<EncodedVideoPacket> packets = CodecRun.Packets(VpxCodec.Vp9, 3);
        VpxDecoder decoder = new VpxDecoder(VpxCodec.Vp9);
        decoder.Decode(packets[0], out VideoFrameData first);
        byte[] before = first.Y.ToArray();

        //Act
        decoder.Decode(packets[1], out VideoFrameData _);
        decoder.Dispose();

        //Assert
        first.Y.ToArray().Should().Equal(before);
    }

    [Fact]
    public void Decode_refuses_an_empty_packet()
    {
        //Arrange
        using VpxDecoder decoder = new VpxDecoder(VpxCodec.Vp8);

        //Act
        Action act = () => decoder.Decode(ReadOnlySpan<byte>.Empty, TimeSpan.Zero, out VideoFrameData _);

        //Assert
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(VpxCodec.Vp8)]
    [InlineData(VpxCodec.Vp9)]
    public void Decode_needs_a_key_frame_to_start(VpxCodec codec)
    {
        //Arrange
        List<EncodedVideoPacket> packets = CodecRun.Packets(codec, 3);
        using VpxDecoder decoder = new VpxDecoder(codec);

        //Act
        VpxException refused = Fails(decoder, packets[1].Data.ToArray());
        bool shown = decoder.Decode(packets[0], out VideoFrameData frame);

        //Assert
        refused.Error.Should().Be(VpxError.NeedsKeyFrame);
        shown.Should().BeTrue();
        frame.Width.Should().Be(CodecRun.Width);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8)]
    [InlineData(VpxCodec.Vp9)]
    public void Decode_refuses_a_picture_above_the_frame_size_limit(VpxCodec codec)
    {
        //Arrange
        EncodedVideoPacket packet = CodecRun.Packets(codec, 1)[0];
        using VpxDecoder tooSmall = new VpxDecoder(codec, new VpxDecoderOptions { FrameSizeLimit = (CodecRun.Width * CodecRun.Height) - 1 });
        using VpxDecoder exact = new VpxDecoder(codec, new VpxDecoderOptions { FrameSizeLimit = CodecRun.Width * CodecRun.Height });

        //Act
        VpxException refused = Fails(tooSmall, packet.Data.ToArray());
        bool shown = exact.Decode(packet, out VideoFrameData _);

        //Assert
        refused.Error.Should().Be(VpxError.FrameTooLarge);
        refused.NativeCode.Should().BeLessThan(0);
        refused.NativeMessage.Should().NotBeEmpty();
        shown.Should().BeTrue();
    }

    [Fact]
    public void Decode_refuses_a_header_that_announces_an_enormous_picture()
    {
        //Arrange
        byte[] packet = CodecRun.Packets(VpxCodec.Vp8, 1)[0].Data.ToArray();
        packet[6] = 0xFF;
        packet[7] = 0x3F;
        packet[8] = 0xFF;
        packet[9] = 0x3F;
        using VpxDecoder decoder = new VpxDecoder(VpxCodec.Vp8);

        //Act
        VpxException refused = Fails(decoder, packet);

        //Assert
        refused.Error.Should().Be(VpxError.FrameTooLarge);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public void Decode_refuses_vp9_with_more_than_8_bits(int profile, bool twelveBit)
    {
        //Arrange
        using VpxDecoder decoder = new VpxDecoder(VpxCodec.Vp9);

        //Act
        VpxException refused = Fails(decoder, Vp9HeaderBuilder.KeyFrame(profile, 64, 64, twelveBit, subsamplingX: profile == 2, subsamplingY: profile == 2));

        //Assert
        refused.Error.Should().Be(VpxError.UnsupportedBitstream);
    }

    [Fact]
    public void Decode_refuses_vp9_with_440_chroma()
    {
        //Arrange
        using VpxDecoder decoder = new VpxDecoder(VpxCodec.Vp9);

        //Act
        VpxException refused = Fails(decoder, Vp9HeaderBuilder.KeyFrame(1, 64, 64, twelveBit: false, subsamplingX: false, subsamplingY: true));

        //Assert
        refused.Error.Should().Be(VpxError.UnsupportedBitstream);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8)]
    [InlineData(VpxCodec.Vp9)]
    public void Decode_answers_every_truncation_of_a_key_frame_with_an_exception_or_a_picture(VpxCodec codec)
    {
        //Arrange
        byte[] packet = CodecRun.Packets(codec, 1)[0].Data.ToArray();
        using VpxDecoder decoder = new VpxDecoder(codec);
        int refused = 0;

        //Act
        for (int length = 1; length < packet.Length; length += length < 64 ? 1 : 37)
        {
            if (!Survives(decoder, packet.AsSpan(0, length).ToArray())) refused++;
        }

        bool recovered = decoder.Decode(packet, TimeSpan.Zero, out VideoFrameData _);

        //Assert
        refused.Should().BeGreaterThan(20);
        recovered.Should().BeTrue();
    }

    [Theory]
    [InlineData(VpxCodec.Vp8, 1)]
    [InlineData(VpxCodec.Vp9, 1)]
    [InlineData(VpxCodec.Vp8, 4)]
    [InlineData(VpxCodec.Vp9, 4)]
    public void Decode_survives_damaged_packets_and_recovers_at_the_next_key_frame(VpxCodec codec, int threads)
    {
        //Arrange
        List<byte[]> packets = CodecRun.Packets(codec, 4).Select(p => p.Data.ToArray()).ToList();
        using VpxDecoder decoder = new VpxDecoder(codec, new VpxDecoderOptions { Threads = threads, FrameSizeLimit = 1024 * 1024 });
        Random random = new Random(20261222);
        int refused = 0;

        //Act
        for (int round = 0; round < 400; round++)
        {
            int victim = round % packets.Count;
            for (int i = 0; i < victim; i++) Survives(decoder, packets[i]);
            byte[] damaged = (byte[])packets[victim].Clone();
            int changes = 1 + random.Next(8);
            for (int i = 0; i < changes; i++) damaged[random.Next(round % 2 == 0 ? Math.Min(40, damaged.Length) : damaged.Length)] = (byte)random.Next(256);
            if (!Survives(decoder, damaged)) refused++;
        }

        bool recovered = decoder.Decode(packets[0], TimeSpan.Zero, out VideoFrameData frame);

        //Assert
        refused.Should().BeGreaterThan(0);
        recovered.Should().BeTrue();
        frame.Width.Should().Be(CodecRun.Width);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8, VpxCodec.Vp9)]
    [InlineData(VpxCodec.Vp9, VpxCodec.Vp8)]
    public void Decode_refuses_packets_of_the_other_codec(VpxCodec encoded, VpxCodec decoderCodec)
    {
        //Arrange
        byte[] packet = CodecRun.Packets(encoded, 1)[0].Data.ToArray();
        using VpxDecoder decoder = new VpxDecoder(decoderCodec);

        //Act
        VpxException refused = Fails(decoder, packet);

        //Assert
        refused.Error.Should().BeOneOf(VpxError.CorruptData, VpxError.NeedsKeyFrame, VpxError.UnsupportedBitstream, VpxError.FrameTooLarge);
    }

    [Theory]
    [InlineData(VpxCodec.Vp8)]
    [InlineData(VpxCodec.Vp9)]
    public void Decode_follows_a_change_of_size_at_a_key_frame(VpxCodec codec)
    {
        //Arrange
        using VpxDecoder decoder = new VpxDecoder(codec);

        //Act
        VideoFrameData small = CodecRun.DecodeAll(decoder, CodecRun.Packets(codec, 2, width: 64, height: 48))[1];
        VideoFrameData large = CodecRun.DecodeAll(decoder, CodecRun.Packets(codec, 2, width: 176, height: 144))[1];

        //Assert
        small.Width.Should().Be(64);
        large.Width.Should().Be(176);
        large.Height.Should().Be(144);
    }

    [Fact]
    public void Dispose_twice_is_safe_and_Decode_afterwards_throws()
    {
        //Arrange
        VpxDecoder decoder = new VpxDecoder(VpxCodec.Vp9);
        decoder.Dispose();
        decoder.Dispose();

        //Act
        Action act = () => decoder.Decode(new byte[] { 1 }, TimeSpan.Zero, out VideoFrameData _);

        //Assert
        decoder.IsDisposed.Should().BeTrue();
        act.Should().Throw<ObjectDisposedException>();
    }

    private static VpxException Fails(VpxDecoder decoder, byte[] packet) =>
        Assert.Throws<VpxException>(() => decoder.Decode(packet, TimeSpan.Zero, out VideoFrameData _));

    // True when the packet was decoded, false when it was refused with the package's own exception; anything else fails the test.
    private static bool Survives(VpxDecoder decoder, byte[] packet)
    {
        try
        {
            decoder.Decode(packet, TimeSpan.Zero, out VideoFrameData _);
            return true;
        }
        catch (VpxException)
        {
            return false;
        }
    }
}
