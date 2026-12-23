using System;
using System.Runtime.InteropServices;

namespace CodeBrix.VideoEncoding.Vpx.Interop;

/// <summary>The result codes of the native contract (<c>CBV_*</c> in <c>codebrix_vpx.h</c>) and what the managed side makes of them.</summary>
internal static class VpxResult
{
    /// <summary><c>CBV_OK</c>.</summary>
    public const int Ok = 0;

    /// <summary><c>CBV_E_INVALID_ARGUMENT</c>.</summary>
    public const int InvalidArgument = -1;

    /// <summary><c>CBV_E_OUT_OF_MEMORY</c>.</summary>
    public const int OutOfMemory = -2;

    /// <summary><c>CBV_E_INVALID_STATE</c>.</summary>
    public const int InvalidState = -3;

    /// <summary><c>CBV_E_UNSUPPORTED</c>.</summary>
    public const int Unsupported = -4;

    /// <summary><c>CBV_E_BUFFER_TOO_SMALL</c>.</summary>
    public const int BufferTooSmall = -5;

    /// <summary><c>CBV_E_VPX_FAULT</c>.</summary>
    public const int VpxFault = -6;

    /// <summary><c>CBV_E_CORRUPT_DATA</c>.</summary>
    public const int CorruptData = -7;

    /// <summary><c>CBV_E_FRAME_TOO_LARGE</c>.</summary>
    public const int FrameTooLarge = -8;

    /// <summary><c>CBV_E_UNSUPPORTED_BITSTREAM</c>.</summary>
    public const int UnsupportedBitstream = -9;

    /// <summary><c>CBV_E_NEEDS_KEY_FRAME</c>.</summary>
    public const int NeedsKeyFrame = -10;

    /// <summary>The public error kind for a result code.</summary>
    /// <param name="code">The code.</param>
    /// <returns>The kind; <see cref="VpxError.Unknown" /> for a code this binding does not know.</returns>
    public static VpxError ToError(int code) => code switch
    {
        InvalidArgument => VpxError.InvalidArgument,
        OutOfMemory => VpxError.OutOfMemory,
        InvalidState => VpxError.InvalidState,
        Unsupported => VpxError.UnsupportedSettings,
        BufferTooSmall => VpxError.BufferTooSmall,
        VpxFault => VpxError.CodecFault,
        CorruptData => VpxError.CorruptData,
        FrameTooLarge => VpxError.FrameTooLarge,
        UnsupportedBitstream => VpxError.UnsupportedBitstream,
        NeedsKeyFrame => VpxError.NeedsKeyFrame,
        _ => VpxError.Unknown,
    };

    /// <summary>Describes a result code in words.</summary>
    /// <param name="code">The code.</param>
    /// <returns>A short description.</returns>
    public static string Describe(int code) => code switch
    {
        Ok => "success",
        InvalidArgument => "an argument was out of range",
        OutOfMemory => "the codec ran out of memory",
        InvalidState => "the call is not valid in the current state",
        Unsupported => "the encoder refused this combination of settings",
        BufferTooSmall => "the destination buffer was too small",
        VpxFault => "the codec failed",
        CorruptData => "the packet is damaged, truncated, or of another codec",
        FrameTooLarge => "the picture is larger than the frame-size limit",
        UnsupportedBitstream => "the stream uses a format this decoder does not support (more than 8 bits per sample, or 4:4:0 chroma)",
        NeedsKeyFrame => "decoding can only start, or start again after an error, at a key frame",
        _ => $"unknown native result code {code}",
    };

    /// <summary>Builds the exception for a failed native call.</summary>
    /// <param name="code">The code the call returned.</param>
    /// <param name="operation">What was being done, for the message ("encoding frame 3").</param>
    /// <param name="nativeMessage">The native explanation, or an empty string.</param>
    /// <returns>The exception.</returns>
    public static VpxException Failure(int code, string operation, string nativeMessage)
    {
        string message = $"{operation} failed: {Describe(code)}.";
        if (!string.IsNullOrEmpty(nativeMessage)) message += $" Details: {nativeMessage}.";
        return new VpxException(message, ToError(code), code, nativeMessage);
    }

    /// <summary>Throws when <paramref name="code" /> is negative.</summary>
    /// <param name="code">The code a native call returned.</param>
    /// <param name="operation">What was being done, for the message.</param>
    /// <param name="encoder">The encoder the call was made on, or null.</param>
    public static void ThrowIfFailed(int code, string operation, VpxEncoderHandle encoder)
    {
        if (code >= Ok) return;
        throw Failure(code, operation, encoder == null ? string.Empty : ToText(VpxNative.EncoderLastError(encoder)));
    }

    /// <summary>Throws when <paramref name="code" /> is negative.</summary>
    /// <param name="code">The code a native call returned.</param>
    /// <param name="operation">What was being done, for the message.</param>
    /// <param name="decoder">The decoder the call was made on, or null.</param>
    public static void ThrowIfFailed(int code, string operation, VpxDecoderHandle decoder)
    {
        if (code >= Ok) return;
        throw Failure(code, operation, decoder == null ? string.Empty : ToText(VpxNative.DecoderLastError(decoder)));
    }

    private static string ToText(IntPtr text) =>
        text == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUTF8(text) ?? string.Empty;
}
