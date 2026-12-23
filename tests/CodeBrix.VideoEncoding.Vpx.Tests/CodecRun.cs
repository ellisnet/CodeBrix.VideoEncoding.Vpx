using System;
using System.Collections.Generic;
using System.Linq;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;
using CodeBrix.VideoProcessing.Core.Output;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

/// <summary>Shared requests, encode and decode loops for the native tests: small pictures, few frames.</summary>
internal static class CodecRun
{
    public const int Width = 320;
    public const int Height = 180;

    public static VideoEncoderRequest Request(VideoPixelLayout layout = VideoPixelLayout.I420, int width = Width, int height = Height) =>
        new VideoEncoderRequest
        {
            Width = width,
            Height = height,
            PixelLayout = layout,
            FrameRate = new FrameRate(30, 1),
            Quality = VideoQuality.ConstantQuality(16),
            Threads = 2,
            Speed = 5,
        };

    public static VpxEncoder Encoder(VpxCodec codec, VideoEncoderRequest request, VpxDeadline deadline = VpxDeadline.GoodQuality) =>
        codec == VpxCodec.Vp8
            ? new Vp8Encoder(request, new Vp8EncoderOptions { Deadline = deadline })
            : new Vp9Encoder(request, new Vp9EncoderOptions { Deadline = deadline });

    /// <summary>Encodes pictures in order, draining after every frame and after the flush.</summary>
    public static List<EncodedVideoPacket> EncodeAll(IVideoEncoder encoder, IEnumerable<TestPicture> pictures, params int[] forcedKeyFrames)
    {
        List<EncodedVideoPacket> packets = new List<EncodedVideoPacket>();
        int index = 0;
        foreach (TestPicture picture in pictures)
        {
            encoder.Encode(picture.Frame, forcedKeyFrames.Contains(index++));
            while (encoder.TryReadPacket(out EncodedVideoPacket packet)) packets.Add(packet);
        }

        encoder.Flush();
        while (encoder.TryReadPacket(out EncodedVideoPacket packet)) packets.Add(packet);
        return packets;
    }

    /// <summary>Encodes a short standard sequence.</summary>
    public static List<EncodedVideoPacket> Packets(VpxCodec codec, int count, VideoPixelLayout layout = VideoPixelLayout.I420, int width = Width, int height = Height)
    {
        using VpxEncoder encoder = Encoder(codec, Request(layout, width, height));
        return EncodeAll(encoder, TestPicture.Sequence(layout, width, height, count));
    }

    /// <summary>Decodes packets that each show one picture.</summary>
    public static List<VideoFrameData> DecodeAll(VpxDecoder decoder, IEnumerable<EncodedVideoPacket> packets)
    {
        List<VideoFrameData> frames = new List<VideoFrameData>();
        foreach (EncodedVideoPacket packet in packets)
        {
            if (!decoder.Decode(packet, out VideoFrameData frame)) throw new InvalidOperationException("A packet showed no picture.");
            frames.Add(frame);
        }

        return frames;
    }

    public static int[] KeyFrames(IEnumerable<EncodedVideoPacket> packets) =>
        packets.Where(p => p.IsKeyFrame).Select(p => (int)p.FrameIndex).ToArray();

    /// <summary>The PSNR in dB of the worst plane of a decoded picture.</summary>
    public static double Psnr(TestPicture expected, VideoFrameData actual) =>
        Math.Min(Psnr(expected.Y, actual.Y), Math.Min(Psnr(expected.U, actual.U), Psnr(expected.V, actual.V)));

    private static double Psnr(byte[] expected, VideoPlane plane)
    {
        byte[] actual = plane.ToArray();
        if (expected.Length != actual.Length) throw new ArgumentException("The planes differ in size.");
        double sum = 0;
        for (int i = 0; i < expected.Length; i++)
        {
            double difference = expected[i] - actual[i];
            sum += difference * difference;
        }

        return sum == 0 ? double.PositiveInfinity : 10 * Math.Log10(255.0 * 255.0 / (sum / expected.Length));
    }
}
