using System;
using System.Runtime.InteropServices;

namespace CodeBrix.VideoEncoding.Vpx.Interop;

/// <summary>
/// The codebrix_vpx entry points, as source-generated <c>LibraryImport</c> declarations mirroring
/// <c>vpx-native-tools/shim/codebrix_vpx.h</c> one for one.
/// </summary>
/// <remarks>
/// Every parameter is an opaque handle, a 32- or 64-bit integer or a byte / integer pointer - the header keeps
/// C <c>long</c>, callbacks and every libvpx structure out of the contract - so one declaration set is right on
/// every platform. Handles are passed as <see cref="SafeHandle" />, so a handle cannot be released while a call on it
/// is running. The static constructor installs the library resolver, so the first call through any of these finds the
/// native in the package's <c>runtimes/</c> layout.
/// </remarks>
internal static unsafe partial class VpxNative
{
    static VpxNative()
    {
        VpxLibrary.EnsureResolverInstalled();
    }

    /// <summary>Returns the contract version of the loaded library.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_api_version")]
    internal static partial int ApiVersion();

    /// <summary>Returns libvpx's own version string: a static NUL-terminated ASCII string owned by the library.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_library_version")]
    internal static partial IntPtr LibraryVersion();

    /// <summary>Creates an encoder; libvpx is not initialised until <see cref="EncoderStart" />.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_create")]
    internal static partial int EncoderCreate(
        int codec,
        int width,
        int height,
        int layout,
        int timebaseNumerator,
        int timebaseDenominator,
        int deadline,
        IntPtr* encoder);

    /// <summary>Sets one <c>CBV_OPT_*</c> option. Before start only.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_set_int32")]
    internal static partial int EncoderSetInt32(VpxEncoderHandle encoder, int option, int value);

    /// <summary>Initialises libvpx with everything set so far.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_start")]
    internal static partial int EncoderStart(VpxEncoderHandle encoder);

    /// <summary>Encodes one frame; the planes are only read during the call.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_encode")]
    internal static partial int EncoderEncode(
        VpxEncoderHandle encoder,
        byte* y,
        int yStrideBytes,
        byte* u,
        int uStrideBytes,
        byte* v,
        int vStrideBytes,
        long pts,
        int forceKeyFrame);

    /// <summary>Ends the stream, queueing every remaining packet.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_flush")]
    internal static partial int EncoderFlush(VpxEncoderHandle encoder);

    /// <summary>The number of packets waiting.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_pending_packets")]
    internal static partial int EncoderPendingPackets(VpxEncoderHandle encoder);

    /// <summary>Describes the oldest pending packet without removing it.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_packet_info")]
    internal static partial int EncoderPacketInfo(VpxEncoderHandle encoder, int* length, long* pts, int* isKeyFrame);

    /// <summary>Copies the oldest pending packet out and removes it; returns the bytes copied or a negative code.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_read_packet")]
    internal static partial int EncoderReadPacket(VpxEncoderHandle encoder, byte* destination, int capacity);

    /// <summary>Frames accepted by encode so far.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_frames_submitted")]
    internal static partial long EncoderFramesSubmitted(VpxEncoderHandle encoder);

    /// <summary>Packets produced so far, read or not.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_packets_produced")]
    internal static partial long EncoderPacketsProduced(VpxEncoderHandle encoder);

    /// <summary>Why the last call failed, or "": a NUL-terminated string owned by the handle.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_last_error")]
    internal static partial IntPtr EncoderLastError(VpxEncoderHandle encoder);

    /// <summary>Releases an encoder, including libvpx's threads.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_encoder_destroy")]
    internal static partial void EncoderDestroy(IntPtr encoder);

    /// <summary>Creates a decoder.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_decoder_create")]
    internal static partial int DecoderCreate(int codec, int threads, long frameSizeLimit, IntPtr* decoder);

    /// <summary>Decodes one packet.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_decoder_decode")]
    internal static partial int DecoderDecode(VpxDecoderHandle decoder, byte* data, int length, int* hasFrame);

    /// <summary>Describes the picture of the last decode call.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_decoder_frame_info")]
    internal static partial int DecoderFrameInfo(
        VpxDecoderHandle decoder,
        int* width,
        int* height,
        int* layout,
        int* colorSpace,
        int* colorRange);

    /// <summary>Copies the picture of the last decode call into the caller's planes.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_decoder_read_frame")]
    internal static partial int DecoderReadFrame(
        VpxDecoderHandle decoder,
        byte* y,
        int yStrideBytes,
        long yCapacity,
        byte* u,
        int uStrideBytes,
        long uCapacity,
        byte* v,
        int vStrideBytes,
        long vCapacity);

    /// <summary>Why the last call failed, or "": a NUL-terminated string owned by the handle.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_decoder_last_error")]
    internal static partial IntPtr DecoderLastError(VpxDecoderHandle decoder);

    /// <summary>Releases a decoder, including libvpx's threads.</summary>
    [LibraryImport(VpxLibrary.LibraryName, EntryPoint = "codebrix_vpx_decoder_destroy")]
    internal static partial void DecoderDestroy(IntPtr decoder);
}
