using System;
using System.Buffers;
using System.Collections.Generic;
using CodeBrix.VideoEncoding.Vpx.Internal;
using CodeBrix.VideoEncoding.Vpx.Interop;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;

namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>
/// What <see cref="Vp8Encoder" /> and <see cref="Vp9Encoder" /> share: an encoder for ONE elementary stream, planar frames
/// in, compressed packets out, through the pull model of the CodeBrix.VideoProcessing.Core <see cref="IVideoEncoder" />
/// contract.
/// </summary>
/// <remarks>
/// <para>
/// LIFECYCLE. The native encoder starts on the first <see cref="Encode" />, or earlier through <see cref="Start" /> (the
/// registry's factories start it at once). Drain <see cref="TryReadPacket" /> after every <see cref="Encode" /> and after
/// <see cref="Flush" />.
/// </para>
/// <para>
/// FRAMES. Each frame must have the request's width, height and layout, and 8 bits per sample; odd sizes are fine. Its
/// planes are read only during the call, so the caller may reuse them as soon as <see cref="Encode" /> returns. An alpha
/// plane is ignored. The encoder numbers frames itself: the Nth call is frame N, at
/// <c>Request.FrameRate.TimestampOf(N)</c>.
/// </para>
/// <para>
/// PACKETS. One per frame, in presentation order, each exactly what WebM or MP4 stores as one video packet, in a fresh
/// array the caller owns. With look-ahead the first packets arrive a number of frames late; <see cref="Flush" /> brings out
/// the rest.
/// </para>
/// <para>
/// ERRORS AND STATE. <see cref="Encode" /> after <see cref="Flush" /> throws <see cref="InvalidOperationException" />; a second
/// <see cref="Flush" /> does nothing; <see cref="Dispose" /> may be called any number of times. After <see cref="Dispose" />
/// the methods throw <see cref="ObjectDisposedException" />; the properties keep their last values. Native failures throw
/// <see cref="VpxException" /> (a <see cref="VideoEncodingException" />).
/// </para>
/// <para>THREADING: one thread at a time per encoder; separate encoders are independent.</para>
/// </remarks>
public abstract class VpxEncoder : IVideoEncoder
{
    private readonly VpxNativeSettings settings;
    private readonly Queue<EncodedVideoPacket> packets = new Queue<EncodedVideoPacket>();
    private readonly byte[] configurationRecord;
    private VpxEncoderHandle handle;
    private bool flushed;
    private bool disposed;

    private protected VpxEncoder(VideoEncoderRequest request, VpxEncoderOptions options)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));

        Request = request.Clone();
        settings = VpxRequestMapper.Map(Request, options, Environment.ProcessorCount);
        configurationRecord = VpxConfigurationRecord.Build(Request, settings.Find(VpxConstants.OptTargetBitrateKbps) ?? 0);
    }

    /// <summary>The codec this encoder writes.</summary>
    public VpxCodec Codec => settings.Codec;

    /// <inheritdoc />
    public VideoEncoderRequest Request { get; }

    /// <summary>
    /// The VPCodecConfigurationRecord: the eight bytes that follow the version (1) and flags (0) in an MP4 "vpcC" box -
    /// profile, level, bit depth, chroma layout, range and colour. Known as soon as the encoder is created. WebM needs
    /// no such record.
    /// </summary>
    /// <remarks>
    /// The level is the lowest one whose limits the size, the frame rate and the target bitrate respect; without a
    /// target bitrate, the bitrate is not considered. It is 0 when no level fits.
    /// </remarks>
    public ReadOnlyMemory<byte> CodecConfigurationRecord => configurationRecord;

    /// <inheritdoc />
    public long FramesSubmitted { get; private set; }

    /// <inheritdoc />
    public long PacketsProduced { get; private set; }

    /// <summary>True once the native encoder has been started.</summary>
    public bool IsStarted { get; private set; }

    /// <summary>True once <see cref="Flush" /> has been called.</summary>
    public bool IsFlushed => flushed;

    /// <summary>True once <see cref="Dispose" /> has been called.</summary>
    public bool IsDisposed => disposed;

    /// <summary>
    /// Creates and configures the native encoder now, so a problem surfaces here rather than at the first
    /// <see cref="Encode" />. Calling it again does nothing.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The encoder has been disposed.</exception>
    /// <exception cref="VpxException">The native library could not be loaded, or the encoder refused the settings.</exception>
    public void Start()
    {
        ThrowIfDisposed();
        if (IsStarted) return;

        VpxLibrary.EnsureLoaded();
        VpxEncoderHandle created = Create();
        try
        {
            foreach (KeyValuePair<int, int> option in settings.Options)
            {
                VpxResult.ThrowIfFailed(
                    VpxNative.EncoderSetInt32(created, option.Key, option.Value),
                    $"Setting {Codec} encoder option {option.Key} to {option.Value}",
                    created);
            }

            VpxResult.ThrowIfFailed(VpxNative.EncoderStart(created), $"Starting the {Codec} encoder", created);
        }
        catch
        {
            created.Dispose();
            throw;
        }

        handle = created;
        IsStarted = true;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException">
    /// The frame is empty, its size, layout or bit depth differs from the request, or one of its planes holds less than
    /// the encoder reads from it.
    /// </exception>
    /// <exception cref="InvalidOperationException"><see cref="Flush" /> has been called.</exception>
    /// <exception cref="ObjectDisposedException">The encoder has been disposed.</exception>
    /// <exception cref="VpxException">The native encoder failed.</exception>
    public void Encode(in VideoFrameData frame, bool forceKeyFrame)
    {
        ThrowIfDisposed();
        if (flushed) throw new InvalidOperationException("The encoder has been flushed; no more frames can be encoded.");
        CheckFrame(frame);
        Start();

        VideoPlane y = frame.Y;
        VideoPlane u = frame.U;
        VideoPlane v = frame.V;
        long pts = FramesSubmitted;

        using (MemoryHandle yPin = y.Data.Pin())
        using (MemoryHandle uPin = u.Data.Pin())
        using (MemoryHandle vPin = v.Data.Pin())
        {
            int code;
            unsafe
            {
                code = VpxNative.EncoderEncode(
                    handle,
                    (byte*)yPin.Pointer,
                    y.Stride,
                    (byte*)uPin.Pointer,
                    u.Stride,
                    (byte*)vPin.Pointer,
                    v.Stride,
                    pts,
                    forceKeyFrame ? 1 : 0);
            }

            VpxResult.ThrowIfFailed(code, $"Encoding {Codec} frame {pts}", handle);
        }

        FramesSubmitted++;
        Drain();
    }

    /// <inheritdoc />
    /// <remarks>Flushing an encoder that never started marks it flushed without starting it; it produces no packets.</remarks>
    /// <exception cref="ObjectDisposedException">The encoder has been disposed.</exception>
    /// <exception cref="VpxException">The native encoder failed.</exception>
    public void Flush()
    {
        ThrowIfDisposed();
        if (flushed) return;

        if (IsStarted) VpxResult.ThrowIfFailed(VpxNative.EncoderFlush(handle), $"Flushing the {Codec} encoder", handle);
        flushed = true;
        if (IsStarted) Drain();
    }

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">The encoder has been disposed.</exception>
    public bool TryReadPacket(out EncodedVideoPacket packet)
    {
        ThrowIfDisposed();
        if (!packets.TryDequeue(out packet)) return false;
        PacketsProduced++;
        return true;
    }

    /// <summary>Releases the native encoder and its threads. Packets not yet read are discarded. Safe to call more than once.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        packets.Clear();
        handle?.Dispose();
        handle = null;
        GC.SuppressFinalize(this);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

    private void CheckFrame(in VideoFrameData frame)
    {
        if (frame.IsEmpty) throw new ArgumentException("The frame is empty.", nameof(frame));
        if (frame.Width != Request.Width || frame.Height != Request.Height)
        {
            throw new ArgumentException(
                $"The frame is {frame.Width}x{frame.Height}; this encoder was created for {Request.Width}x{Request.Height}.",
                nameof(frame));
        }

        if (frame.Layout != Request.PixelLayout)
            throw new ArgumentException($"The frame is {frame.Layout}; this encoder was created for {Request.PixelLayout}.", nameof(frame));
        if (frame.BitDepth != Request.BitDepth)
            throw new ArgumentException($"The frame is {frame.BitDepth}-bit; this encoder was created for {Request.BitDepth}-bit.", nameof(frame));

        VpxNativeOutput.CheckPlane(frame.Y, settings.Width, settings.Height, "Y");
        VpxNativeOutput.CheckPlane(frame.U, settings.ChromaWidth, settings.ChromaHeight, "U");
        VpxNativeOutput.CheckPlane(frame.V, settings.ChromaWidth, settings.ChromaHeight, "V");
    }

    private VpxEncoderHandle Create()
    {
        IntPtr created = IntPtr.Zero;
        int code;
        unsafe
        {
            code = VpxNative.EncoderCreate(
                (int)settings.Codec,
                settings.Width,
                settings.Height,
                settings.Layout,
                settings.TimebaseNumerator,
                settings.TimebaseDenominator,
                settings.Deadline,
                &created);
        }

        VpxResult.ThrowIfFailed(code, $"Creating the {Codec} encoder", (VpxEncoderHandle)null);
        if (created == IntPtr.Zero) throw new VpxException("The native library returned no encoder.", VpxError.CodecFault);
        return new VpxEncoderHandle(created);
    }

    private void Drain()
    {
        while (true)
        {
            int pending = VpxNative.EncoderPendingPackets(handle);
            VpxResult.ThrowIfFailed(pending, "Counting packets", handle);
            if (pending == 0) return;

            int length;
            long pts;
            int key;
            int code;
            unsafe
            {
                code = VpxNative.EncoderPacketInfo(handle, &length, &pts, &key);
            }

            VpxResult.ThrowIfFailed(code, "Describing a packet", handle);
            VpxNativeOutput.CheckPacketLength(length);
            VpxNativeOutput.CheckPacketPosition(pts, FramesSubmitted);

            byte[] data = new byte[length];
            int copied;
            unsafe
            {
                fixed (byte* destination = data)
                {
                    copied = VpxNative.EncoderReadPacket(handle, destination, data.Length);
                }
            }

            VpxResult.ThrowIfFailed(copied, "Reading a packet", handle);
            VpxNativeOutput.CheckCopied(copied, length);
            packets.Enqueue(new EncodedVideoPacket(data, Request.FrameRate.TimestampOf(pts), pts, key != 0));
        }
    }
}
