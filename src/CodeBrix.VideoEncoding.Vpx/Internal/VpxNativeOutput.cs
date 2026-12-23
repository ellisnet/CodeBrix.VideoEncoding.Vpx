using System;
using CodeBrix.VideoEncoding.Vpx.Interop;
using CodeBrix.VideoProcessing.Core.Frames;

namespace CodeBrix.VideoEncoding.Vpx.Internal;

/// <summary>
/// The checks applied at the boundary with the native library: every length and size the library reports is checked
/// BEFORE an array is sized from it, and every plane is checked against the size the native encoder will read before
/// its address is handed over. A defect in the native library therefore surfaces as an exception - never as a managed
/// buffer of the wrong size or a native read outside the caller's memory.
/// </summary>
internal static class VpxNativeOutput
{
    /// <summary>Checks the length the native library reports for a packet before an array of that size is created.</summary>
    /// <param name="length">The reported length.</param>
    /// <exception cref="VpxException">The length is zero or negative (a packet is never empty).</exception>
    public static void CheckPacketLength(int length)
    {
        if (length > 0) return;
        throw Fault($"The native encoder described a packet of {length} bytes; a packet is never empty.");
    }

    /// <summary>Checks that a native copy filled exactly the number of bytes the library described beforehand.</summary>
    /// <param name="copied">The byte count the copy returned.</param>
    /// <param name="described">The length the library reported before the copy (the destination's size).</param>
    /// <exception cref="VpxException"><paramref name="copied" /> differs from <paramref name="described" />.</exception>
    public static void CheckCopied(int copied, int described)
    {
        if (copied == described) return;
        throw Fault($"The native encoder described a {described}-byte packet but copied {copied} bytes.");
    }

    /// <summary>Checks the position the native library reports for a packet: one of the frames submitted so far.</summary>
    /// <param name="pts">The reported frame index.</param>
    /// <param name="framesSubmitted">The number of frames submitted.</param>
    /// <exception cref="VpxException">No such frame was submitted.</exception>
    public static void CheckPacketPosition(long pts, long framesSubmitted)
    {
        if (pts >= 0 && pts < framesSubmitted) return;
        throw Fault($"The native encoder returned a packet for frame {pts}, but {framesSubmitted} frames were submitted.");
    }

    /// <summary>Checks what the native decoder says about a picture before memory for it is reserved.</summary>
    /// <param name="width">The reported width.</param>
    /// <param name="height">The reported height.</param>
    /// <param name="layout">The reported <c>CBV_LAYOUT_*</c> value.</param>
    /// <param name="frameSizeLimit">The decoder's limit in luma samples.</param>
    /// <exception cref="VpxException">The size or layout is impossible, or the size is above the limit.</exception>
    public static void CheckPicture(int width, int height, int layout, long frameSizeLimit)
    {
        if (width < 1 || width > VpxConstants.MaxDimensionVp9 || height < 1 || height > VpxConstants.MaxDimensionVp9)
            throw Fault($"The native decoder described a {width}x{height} picture.");
        if ((long)width * height > frameSizeLimit)
            throw Fault($"The native decoder returned a {width}x{height} picture, above the limit of {frameSizeLimit} luma samples.");
        if (layout < VpxConstants.LayoutI420 || layout > VpxConstants.LayoutI444)
            throw Fault($"The native decoder described a picture with the unknown layout {layout}.");
    }

    /// <summary>
    /// Checks one plane of a frame against what the native encoder reads from it: <paramref name="rows" /> rows of
    /// <paramref name="rowBytes" /> bytes, <see cref="VideoPlane.Stride" /> bytes apart.
    /// </summary>
    /// <param name="plane">The plane.</param>
    /// <param name="rowBytes">The bytes the encoder reads from each row.</param>
    /// <param name="rows">The rows the encoder reads.</param>
    /// <param name="name">The plane's name ("Y", "U", "V"), for the message.</param>
    /// <exception cref="ArgumentException">The plane is empty, narrower, shorter or smaller than that.</exception>
    public static void CheckPlane(VideoPlane plane, int rowBytes, int rows, string name)
    {
        if (plane.IsEmpty) throw new ArgumentException($"The frame has no {name} plane.", "frame");
        if (plane.RowLength < rowBytes || plane.Stride < rowBytes || plane.Rows < rows)
        {
            throw new ArgumentException(
                $"The frame's {name} plane is {plane.RowLength} bytes x {plane.Rows} rows (stride {plane.Stride}); the encoder "
                + $"reads {rowBytes} bytes x {rows} rows.",
                "frame");
        }

        long needed = ((long)plane.Stride * (rows - 1)) + rowBytes;
        if (plane.Data.Length < needed)
        {
            throw new ArgumentException(
                $"The frame's {name} plane holds {plane.Data.Length} bytes; {rows} rows of {rowBytes} bytes at stride "
                + $"{plane.Stride} need {needed}.",
                "frame");
        }
    }

    private static VpxException Fault(string message) =>
        new VpxException(message, VpxError.CodecFault, VpxResult.VpxFault, string.Empty);
}
