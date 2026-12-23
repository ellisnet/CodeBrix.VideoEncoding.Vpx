using System;
using System.Runtime.InteropServices;

namespace CodeBrix.VideoEncoding.Vpx.Interop;

/// <summary>
/// Owns one native <c>codebrix_vpx_decoder</c>, so one that is never disposed still releases its native memory and
/// libvpx's worker threads when it is collected.
/// </summary>
internal sealed class VpxDecoderHandle : SafeHandle
{
    /// <summary>Wraps a handle returned by <c>codebrix_vpx_decoder_create</c>.</summary>
    /// <param name="existing">The native handle.</param>
    public VpxDecoderHandle(IntPtr existing)
        : base(IntPtr.Zero, ownsHandle: true)
    {
        SetHandle(existing);
    }

    /// <inheritdoc />
    public override bool IsInvalid => handle == IntPtr.Zero;

    /// <inheritdoc />
    protected override bool ReleaseHandle()
    {
        VpxNative.DecoderDestroy(handle);
        return true;
    }
}
