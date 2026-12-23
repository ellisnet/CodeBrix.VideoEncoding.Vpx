using System;
using CodeBrix.VideoProcessing.Core.Encoding;

namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>
/// The native VP8 / VP9 encoder or decoder failed, or the native library could not be loaded. A
/// <see cref="VideoEncodingException" />, so code written against the CodeBrix.VideoProcessing.Core encoder contract
/// catches it without naming this package.
/// </summary>
/// <remarks>
/// <see cref="Error" /> says what kind of failure it was, <see cref="NativeCode" /> is the native library's result
/// code, and <see cref="NativeMessage" /> the native library's own explanation, when it gave one.
/// </remarks>
public class VpxException : VideoEncodingException
{
    /// <summary>Creates the exception with a default message.</summary>
    public VpxException()
        : this("The VP8 / VP9 codec failed.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">What went wrong.</param>
    public VpxException(string message)
        : this(message, VpxError.Unknown)
    {
    }

    /// <summary>Creates the exception with a message and the failure that caused it.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The cause.</param>
    public VpxException(string message, Exception innerException)
        : base(message, innerException)
    {
        NativeMessage = string.Empty;
    }

    /// <summary>Creates the exception for a failure of a known kind.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="error">The kind of failure.</param>
    public VpxException(string message, VpxError error)
        : this(message, error, 0, string.Empty)
    {
    }

    /// <summary>Creates the exception for a failed native call.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="error">The kind of failure.</param>
    /// <param name="nativeCode">The native result code (negative).</param>
    /// <param name="nativeMessage">The native library's explanation; null is stored as an empty string.</param>
    public VpxException(string message, VpxError error, int nativeCode, string nativeMessage)
        : base(message)
    {
        Error = error;
        NativeCode = nativeCode;
        NativeMessage = nativeMessage ?? string.Empty;
    }

    /// <summary>The kind of failure.</summary>
    public VpxError Error { get; }

    /// <summary>The native library's result code (negative), or 0 when the failure did not come from a native call.</summary>
    public int NativeCode { get; }

    /// <summary>The native library's own explanation of the failure, or an empty string when it gave none. Never null.</summary>
    public string NativeMessage { get; }
}
