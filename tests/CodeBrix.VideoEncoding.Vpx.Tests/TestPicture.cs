using System;
using System.Collections.Generic;
using CodeBrix.VideoProcessing.Core.Frames;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

/// <summary>
/// A synthetic 8-bit test picture, generated in code (no assets): a gradient with fine texture, coloured chroma, and a
/// bright square that moves a few pixels per frame. Its planes are kept tightly packed for comparisons.
/// </summary>
internal sealed class TestPicture
{
    private TestPicture(VideoFrameData frame, byte[] y, byte[] u, byte[] v)
    {
        Frame = frame;
        Y = y;
        U = u;
        V = v;
    }

    public VideoFrameData Frame { get; }

    public byte[] Y { get; }

    public byte[] U { get; }

    public byte[] V { get; }

    /// <summary>Makes picture <paramref name="index" /> of a moving sequence.</summary>
    /// <param name="layout">I420, I422 or I444.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <param name="index">The picture's position in the sequence.</param>
    /// <param name="stridePadding">Extra bytes after every row (V gets three more, so U and V strides differ).</param>
    /// <param name="scene">Changes the content completely, for scene cuts.</param>
    public static TestPicture Create(VideoPixelLayout layout, int width, int height, int index = 0, int stridePadding = 0, int scene = 0)
    {
        int chromaWidth = layout == VideoPixelLayout.I444 ? width : (width + 1) / 2;
        int chromaHeight = layout == VideoPixelLayout.I420 ? (height + 1) / 2 : height;
        int boxX = ((index * 3) + (scene * 37)) % Math.Max(1, width - 16);
        int boxY = ((index * 2) + (scene * 23)) % Math.Max(1, height - 16);

        byte[] y = Fill(width, height, (x, row) =>
        {
            if (x >= boxX && x < boxX + 16 && row >= boxY && row < boxY + 16) return 225;
            double gradient = scene % 2 == 0 ? 50 + (110.0 * x / width) : 200 - (110.0 * row / height);
            return gradient + (12 * Math.Sin((x + index) / 5.0) * Math.Cos((row + (scene * 9)) / 4.0));
        });
        byte[] u = Fill(chromaWidth, chromaHeight, (x, row) => 128 + (50 * Math.Sin(((3.0 * x / chromaWidth) + (index / 30.0) + scene))));
        byte[] v = Fill(chromaWidth, chromaHeight, (x, row) => 128 + (50 * Math.Cos((4.0 * row / chromaHeight) + scene)));

        VideoPlane yPlane = Plane(y, width, height, stridePadding);
        VideoPlane uPlane = Plane(u, chromaWidth, chromaHeight, stridePadding);
        VideoPlane vPlane = Plane(v, chromaWidth, chromaHeight, stridePadding == 0 ? 0 : stridePadding + 3);
        TimeSpan timestamp = TimeSpan.FromMilliseconds(index * 40);
        VideoFrameData frame = layout switch
        {
            VideoPixelLayout.I420 => VideoFrameData.CreateI420(width, height, yPlane, uPlane, vPlane, timestamp, index),
            VideoPixelLayout.I422 => VideoFrameData.CreateI422(width, height, yPlane, uPlane, vPlane, timestamp, index),
            VideoPixelLayout.I444 => VideoFrameData.CreateI444(width, height, yPlane, uPlane, vPlane, timestamp, index),
            _ => throw new ArgumentOutOfRangeException(nameof(layout)),
        };
        return new TestPicture(frame, y, u, v);
    }

    public static List<TestPicture> Sequence(VideoPixelLayout layout, int width, int height, int count)
    {
        List<TestPicture> pictures = new List<TestPicture>(count);
        for (int i = 0; i < count; i++) pictures.Add(Create(layout, width, height, i));
        return pictures;
    }

    private static byte[] Fill(int width, int height, Func<int, int, double> sample)
    {
        byte[] plane = new byte[width * height];
        for (int row = 0; row < height; row++)
        {
            for (int x = 0; x < width; x++) plane[(row * width) + x] = (byte)Math.Clamp(Math.Round(sample(x, row)), 0, 255);
        }

        return plane;
    }

    private static VideoPlane Plane(byte[] tight, int rowLength, int rows, int padding)
    {
        if (padding == 0) return VideoPlane.FromArray(tight, rowLength, rows);

        int stride = rowLength + padding;
        byte[] padded = new byte[stride * rows];
        Array.Fill(padded, (byte)0xEE);
        for (int row = 0; row < rows; row++) Array.Copy(tight, row * rowLength, padded, row * stride, rowLength);
        return new VideoPlane(padded, stride, rowLength, rows);
    }
}
