using System;
using CodeBrix.VideoEncoding.Vpx.Interop;
using CodeBrix.VideoProcessing.Core.Encoding;

namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>
/// The one call that makes VP8 and VP9 encoding available: <c>CodeBrixVideoEncodingVpx.Register();</c>
/// </summary>
/// <remarks>
/// <para>
/// Call it once, early. It loads and checks the native library for the current platform - so a packaging problem
/// surfaces at start-up rather than at the first encode - and registers <see cref="Vp8Factory" /> and
/// <see cref="Vp9Factory" /> with the CodeBrix.VideoProcessing.Core encoder registry, so
/// <c>VideoEncoders.Get(VideoCodecIds.Vp9)</c> finds them.
/// </para>
/// <para>
/// <see cref="Vp8Encoder" />, <see cref="Vp9Encoder" /> and <see cref="VpxDecoder" /> work without this call; they load the
/// native library on first use. There is deliberately no module initializer: when one runs is unreliable under trimming
/// and lazy assembly loading, so an explicit call is the contract.
/// </para>
/// </remarks>
public static class CodeBrixVideoEncodingVpx
{
    private static readonly object Gate = new object();

    private static bool registered;

    /// <summary>Loads the native library and registers the two factories, under "vp8" and "vp9", with <see cref="VideoEncoders" />.</summary>
    /// <remarks>
    /// Safe to call from any thread; calling it more than once does nothing. To encode with other default options,
    /// register a <see cref="Vp8EncoderFactory" /> or <see cref="Vp9EncoderFactory" /> of your own AFTERWARDS - the registry
    /// returns the most recently registered factory for a codec.
    /// </remarks>
    /// <exception cref="VpxException">
    /// The native library for this platform could not be loaded; the message names the runtime identifier and every
    /// path that was tried.
    /// </exception>
    public static void Register()
    {
        lock (Gate)
        {
            if (registered) return;

            VpxLibrary.EnsureLoaded();
            VideoEncoders.Register(Vp8Factory);
            VideoEncoders.Register(Vp9Factory);

            registered = true;
        }
    }

    /// <summary>Whether <see cref="Register" /> has run.</summary>
    public static bool IsRegistered
    {
        get { lock (Gate) { return registered; } }
    }

    /// <summary>The VP8 factory <see cref="Register" /> registers.</summary>
    public static Vp8EncoderFactory Vp8Factory { get; } = new Vp8EncoderFactory();

    /// <summary>The VP9 factory <see cref="Register" /> registers.</summary>
    public static Vp9EncoderFactory Vp9Factory { get; } = new Vp9EncoderFactory();

    /// <summary>
    /// Loads the native library for the current platform if it is not loaded already, and checks that it is the one this
    /// package was built with.
    /// </summary>
    /// <exception cref="VpxException">
    /// The native library could not be loaded - the message names the runtime identifier and lists every path that was
    /// tried - or it reports a different contract version.
    /// </exception>
    public static void EnsureLoaded() => VpxLibrary.EnsureLoaded();

    /// <summary>
    /// True when the native library can be loaded on this platform (loading it if necessary). Never throws; when it is
    /// false, <see cref="NativeLoadError" /> says why.
    /// </summary>
    public static bool IsNativeAvailable => NativeLoadError == null;

    /// <summary>Why the native library cannot be loaded, or null when it can (loading it if necessary). Never throws.</summary>
    public static string NativeLoadError
    {
        get
        {
            try
            {
                VpxLibrary.EnsureLoaded();
                return null;
            }
            catch (Exception failure) when (failure is VpxException or DllNotFoundException or EntryPointNotFoundException)
            {
                return failure.Message;
            }
        }
    }

    /// <summary>The version string of the codec library inside the loaded native, for diagnostics. Loads the native library if necessary.</summary>
    /// <exception cref="VpxException">The native library could not be loaded.</exception>
    public static string NativeLibraryVersion => VpxLibrary.Version;

    /// <summary>Where the native library was loaded from, for diagnostics, or null when it has not been loaded yet.</summary>
    public static string NativeLibraryPath => VpxLibrary.LoadedPath;
}
