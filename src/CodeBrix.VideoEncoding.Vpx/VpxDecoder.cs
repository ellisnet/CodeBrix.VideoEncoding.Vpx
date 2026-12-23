using System;
using CodeBrix.VideoEncoding.Vpx.Internal;
using CodeBrix.VideoEncoding.Vpx.Interop;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;

namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>Decodes one VP8 or VP9 elementary stream: one packet in, at most one picture out.</summary>
/// <remarks>
/// <para>
/// INPUT. Give <see cref="Decode(ReadOnlySpan{byte}, TimeSpan, out VideoFrameData)" /> the packets of one stream in order,
/// each exactly as WebM, MP4 or IVF stores it. Decoding starts at a key frame. The picture size may change in the
/// middle of a stream.
/// </para>
/// <para>
/// OUTPUT. A picture is an I420 frame (VP8, VP9 profile 0) or an I422 or I444 frame (VP9 profile 1), always 8-bit, with
/// tightly packed planes in fresh arrays the caller owns. <see cref="ColorMatrix" /> and <see cref="ColorRange" /> describe
/// the last picture.
/// </para>
/// <para>
/// ERRORS. A damaged packet, a picture above <see cref="VpxDecoderOptions.FrameSizeLimit" />, and a VP9 stream with more
/// than 8 bits per sample or 4:4:0 chroma throw <see cref="VpxException" />; <see cref="VpxException.Error" /> says which it was.
/// The decoder stays usable: it answers <see cref="VpxError.NeedsKeyFrame" /> until the next key frame, and goes on from
/// there. A picture built on damaged data is never returned.
/// </para>
/// <para>
/// UNTRUSTED VIDEO. The size limit and the checks around the native decoder reduce what a hostile stream can do, but the
/// decoder is native code. An application that decodes files from strangers should do so in a separate process with few
/// rights.
/// </para>
/// <para>THREADING: one thread at a time per decoder; separate decoders are independent.</para>
/// </remarks>
public sealed class VpxDecoder : IDisposable
{
    private readonly VpxDecoderOptions options;
    private readonly VpxDecoderHandle handle;
    private bool disposed;

    /// <summary>Creates a decoder, loading the native library if necessary.</summary>
    /// <param name="codec">The codec of the stream.</param>
    /// <param name="options">The settings, or null for the defaults; the decoder keeps its own copy.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="codec" /> is unknown, or an option is out of range.</exception>
    /// <exception cref="VpxException">The native library could not be loaded, or the decoder could not be created.</exception>
    public VpxDecoder(VpxCodec codec, VpxDecoderOptions options = null)
    {
        if (!Enum.IsDefined(codec)) throw new ArgumentOutOfRangeException(nameof(codec), codec, "Unknown codec.");
        this.options = options?.Clone() ?? new VpxDecoderOptions();
        this.options.Validate();
        Codec = codec;

        VpxLibrary.EnsureLoaded();
        int threads = this.options.Threads > 0 ? this.options.Threads : VpxRequestMapper.DefaultThreads(Environment.ProcessorCount);
        IntPtr created = IntPtr.Zero;
        int code;
        unsafe
        {
            code = VpxNative.DecoderCreate((int)codec, threads, this.options.FrameSizeLimit, &created);
        }

        VpxResult.ThrowIfFailed(code, $"Creating the {codec} decoder", (VpxDecoderHandle)null);
        if (created == IntPtr.Zero) throw new VpxException("The native library returned no decoder.", VpxError.CodecFault);
        handle = new VpxDecoderHandle(created);
    }

    /// <summary>The codec this decoder reads.</summary>
    public VpxCodec Codec { get; }

    /// <summary>A copy of the options this decoder was created with.</summary>
    public VpxDecoderOptions Options => options.Clone();

    /// <summary>The number of pictures returned so far.</summary>
    public long FramesDecoded { get; private set; }

    /// <summary>
    /// The colour matrix of the last picture returned, as the VP9 stream states it.
    /// <see cref="VideoColorMatrix.Unspecified" /> before the first picture, for VP8 (whose stream does not say), and when
    /// the stream leaves it open. With <see cref="VideoColorMatrix.Rgb" /> the planes Y, U, V hold G, B, R.
    /// </summary>
    public VideoColorMatrix ColorMatrix { get; private set; }

    /// <summary>
    /// The sample range of the last picture returned, as the VP9 stream states it. <see cref="VideoColorRange.Unspecified" />
    /// before the first picture, and for VP8.
    /// </summary>
    public VideoColorRange ColorRange { get; private set; }

    /// <summary>True once <see cref="Dispose" /> has been called.</summary>
    public bool IsDisposed => disposed;

    /// <summary>Decodes one packet from an encoder; the picture gets the packet's timestamp and frame index.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="frame">The picture, or the empty frame when the packet shows none.</param>
    /// <returns>True when the packet shows a picture.</returns>
    /// <exception cref="ArgumentException">The packet is empty.</exception>
    /// <exception cref="ObjectDisposedException">The decoder has been disposed.</exception>
    /// <exception cref="VpxException">The packet could not be decoded; <see cref="VpxException.Error" /> says why.</exception>
    public bool Decode(in EncodedVideoPacket packet, out VideoFrameData frame) =>
        Decode(packet.Data.Span, packet.Timestamp, packet.FrameIndex, out frame);

    /// <summary>Decodes one packet; pictures are numbered from 0 in the order they are returned.</summary>
    /// <param name="packet">The packet's bytes; read only during the call.</param>
    /// <param name="timestamp">The packet's presentation time, which the picture gets.</param>
    /// <param name="frame">The picture, or the empty frame when the packet shows none (it only holds hidden frames).</param>
    /// <returns>True when the packet shows a picture.</returns>
    /// <exception cref="ArgumentException">The packet is empty.</exception>
    /// <exception cref="ObjectDisposedException">The decoder has been disposed.</exception>
    /// <exception cref="VpxException">The packet could not be decoded; <see cref="VpxException.Error" /> says why.</exception>
    public bool Decode(ReadOnlySpan<byte> packet, TimeSpan timestamp, out VideoFrameData frame) =>
        Decode(packet, timestamp, FramesDecoded, out frame);

    /// <summary>Releases the native decoder and its threads. Pictures already returned stay valid. Safe to call more than once.</summary>
    public void Dispose()
    {
        disposed = true;
        handle.Dispose();
    }

    private bool Decode(ReadOnlySpan<byte> packet, TimeSpan timestamp, long frameIndex, out VideoFrameData frame)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (packet.IsEmpty) throw new ArgumentException("The packet is empty.", nameof(packet));

        frame = default;
        int hasFrame;
        int code;
        unsafe
        {
            fixed (byte* data = packet)
            {
                code = VpxNative.DecoderDecode(handle, data, packet.Length, &hasFrame);
            }
        }

        VpxResult.ThrowIfFailed(code, $"Decoding a {Codec} packet", handle);
        if (hasFrame == 0) return false;

        frame = ReadFrame(timestamp, frameIndex);
        FramesDecoded++;
        return true;
    }

    private VideoFrameData ReadFrame(TimeSpan timestamp, long frameIndex)
    {
        int width;
        int height;
        int layout;
        int colorSpace;
        int colorRange;
        int code;
        unsafe
        {
            code = VpxNative.DecoderFrameInfo(handle, &width, &height, &layout, &colorSpace, &colorRange);
        }

        VpxResult.ThrowIfFailed(code, "Describing a decoded picture", handle);
        VpxNativeOutput.CheckPicture(width, height, layout, options.FrameSizeLimit);

        int chromaWidth = layout == VpxConstants.LayoutI444 ? width : (width + 1) / 2;
        int chromaHeight = layout == VpxConstants.LayoutI420 ? (height + 1) / 2 : height;
        byte[] y = new byte[width * height];
        byte[] u = new byte[chromaWidth * chromaHeight];
        byte[] v = new byte[chromaWidth * chromaHeight];
        unsafe
        {
            fixed (byte* yPointer = y)
            fixed (byte* uPointer = u)
            fixed (byte* vPointer = v)
            {
                code = VpxNative.DecoderReadFrame(
                    handle,
                    yPointer,
                    width,
                    y.Length,
                    uPointer,
                    chromaWidth,
                    u.Length,
                    vPointer,
                    chromaWidth,
                    v.Length);
            }
        }

        VpxResult.ThrowIfFailed(code, "Reading a decoded picture", handle);

        bool vp9 = Codec == VpxCodec.Vp9;
        ColorMatrix = vp9 ? VpxColorMapping.ToMatrix(colorSpace) : VideoColorMatrix.Unspecified;
        ColorRange = !vp9 ? VideoColorRange.Unspecified : colorRange == VpxConstants.RangeFull ? VideoColorRange.Full : VideoColorRange.Limited;

        VideoPlane yPlane = VideoPlane.FromArray(y, width, height);
        VideoPlane uPlane = VideoPlane.FromArray(u, chromaWidth, chromaHeight);
        VideoPlane vPlane = VideoPlane.FromArray(v, chromaWidth, chromaHeight);
        return layout switch
        {
            VpxConstants.LayoutI422 => VideoFrameData.CreateI422(width, height, yPlane, uPlane, vPlane, timestamp, frameIndex),
            VpxConstants.LayoutI444 => VideoFrameData.CreateI444(width, height, yPlane, uPlane, vPlane, timestamp, frameIndex),
            _ => VideoFrameData.CreateI420(width, height, yPlane, uPlane, vPlane, timestamp, frameIndex),
        };
    }
}
