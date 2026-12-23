using System;
using System.Runtime.InteropServices;

namespace CodeBrix.VideoEncoding.Vpx.Interop;

/// <summary>
/// Owns one native <c>codebrix_vpx_encoder</c>, so one that is never disposed still releases its native memory and
/// libvpx's worker threads when it is collected.
/// </summary>
internal sealed class VpxEncoderHandle : SafeHandle
{
    /// <summary>Wraps a handle returned by <c>codebrix_vpx_encoder_create</c>.</summary>
    /// <param name="existing">The native handle.</param>
    public VpxEncoderHandle(IntPtr existing)
        : base(IntPtr.Zero, ownsHandle: true)
    {
        SetHandle(existing);
    }

    /// <inheritdoc />
    public override bool IsInvalid => handle == IntPtr.Zero;

    /// <inheritdoc />
    protected override bool ReleaseHandle()
    {
        VpxNative.EncoderDestroy(handle);
        return true;
    }
}
