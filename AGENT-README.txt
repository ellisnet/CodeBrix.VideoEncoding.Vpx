================================================================================
AGENT-README: CodeBrix.VideoEncoding.Vpx
A Guide for AI Coding Agents - CONSUMING the CodeBrix.VideoEncoding.Vpx.BsdLicenseForever NuGet package
================================================================================

OVERVIEW
========
CodeBrix.VideoEncoding.Vpx encodes and decodes VP8 and VP9 video in .NET.
  - Vp8Encoder and Vp9Encoder implement the encoder contract of
    CodeBrix.VideoProcessing.Core (namespace
    CodeBrix.VideoProcessing.Core.Encoding): planar frames (VideoFrameData) go
    in, packets (EncodedVideoPacket) come out, one per frame.
  - VpxDecoder turns the packets of a VP8 or VP9 stream back into frames.

It is built over libvpx - The WebM Project's VP8 and VP9 library - as a native
library shipped INSIDE the package for Windows x64 / ARM64, macOS x64 / ARM64,
Linux x64 / ARM64 / RISC-V 64 and Android 13+ (API 33) ARM64 / x64.

What it handles:
  - VP8: layout I420 (4:2:0);
  - VP9: layouts I420 (profile 0), I422 (4:2:2) and I444 (4:4:4) (profile 1);
  - 8 bits per sample only, any size, odd sizes included;
  - NOT Nv12, Rgba, Bgra or Gray frames (convert first);
  - constant quality, constrained quality, variable or constant bitrate; VP9
    also mathematically lossless;
  - files (look-ahead, best quality) and real time (each frame's packet comes
    out of the call that encodes it).

Target framework: .NET 10 or later.

INSTALLATION
============
    dotnet add package CodeBrix.VideoEncoding.Vpx.BsdLicenseForever

PackageId:  CodeBrix.VideoEncoding.Vpx.BsdLicenseForever
Assembly:   CodeBrix.VideoEncoding.Vpx
License:    BSD-3-Clause (the native codec library: BSD-3-Clause plus an
            additional patent grant; the full texts travel beside every native
            binary as LICENSE-Vpx.txt and in THIRD-PARTY-NOTICES.txt)

Dependency (arrives automatically): CodeBrix.VideoProcessing.Core.MitLicenseForever
- the contract (VideoEncoderRequest, VideoFrameData, EncodedVideoPacket,
VideoEncoders ...). The package pins the version it was built against.

Nothing else is needed: the natives are in the package under
runtimes/<rid>/native/, and NuGet / the .NET runtime / the Android build pick
the right one. On Android set SupportedOSPlatformVersion 33 and the
RuntimeIdentifiers you ship (android-arm64, android-x64).

KEY NAMESPACES / USINGS
=======================
    using CodeBrix.VideoEncoding.Vpx;                 // this package
    using CodeBrix.VideoProcessing.Core.Encoding;     // VideoEncoders,
                                                      // IVideoEncoder,
                                                      // VideoEncoderRequest,
                                                      // EncodedVideoPacket,
                                                      // VideoCodecIds
    using CodeBrix.VideoProcessing.Core.Frames;       // VideoFrameData,
                                                      // VideoPlane,
                                                      // VideoPixelLayout
    using CodeBrix.VideoProcessing.Core.Media;        // FrameRate, colour enums
    using CodeBrix.VideoProcessing.Core.Output;       // VideoQuality

Everything public in this package is in the one namespace
CodeBrix.VideoEncoding.Vpx.

CORE API REFERENCE
==================

CodeBrixVideoEncodingVpx  (static)
----------------------------------
    static void Register()
        Loads and checks the native library for this platform, then registers
        Vp8Factory and Vp9Factory with VideoEncoders under "vp8" and "vp9".
        Safe from any thread; a second call does nothing. Throws VpxException
        (the message lists the runtime identifier and every path tried) when the
        native library cannot be loaded.
    static bool IsRegistered
    static Vp8EncoderFactory Vp8Factory       the shared factories
    static Vp9EncoderFactory Vp9Factory
    static void EnsureLoaded()                load + check without registering
    static bool IsNativeAvailable             never throws
    static string NativeLoadError             null when loadable; never throws
    static string NativeLibraryVersion        loads; throws when it cannot
    static string NativeLibraryPath           where it was loaded from, or null
    There is NO module initializer - call Register() yourself. The encoder and
    decoder classes work without it when constructed directly.

Vp8EncoderFactory, Vp9EncoderFactory : IVideoEncoderFactory
-----------------------------------------------------------
    Vp8EncoderFactory(Vp8EncoderOptions defaultOptions = null)
    Vp9EncoderFactory(Vp9EncoderOptions defaultOptions = null)
    string CodecId          "vp8" / "vp9"
    string DisplayName
    VideoEncoderCapabilities Capabilities
        VP8: I420; 8 bits; no lossless; forced key frames
        VP9: I420 | I422 | I444; 8 bits; lossless; forced key frames
    Vp8EncoderOptions / Vp9EncoderOptions DefaultOptions      a copy
    IVideoEncoder Create(VideoEncoderRequest request)
        Validates the request and STARTS the encoder, so a refused setting
        surfaces here. ArgumentNullException / ArgumentException (bad request or
        codec option) / NotSupportedException (layout, bit depth, lossless VP8)
        / VpxException.

VpxEncoder : IVideoEncoder  (abstract)
    Vp8Encoder(VideoEncoderRequest request, Vp8EncoderOptions options = null)
    Vp9Encoder(VideoEncoderRequest request, Vp9EncoderOptions options = null)
------------------------------------------------------------------------------
        Everything is checked BEFORE any native call; the encoder keeps its own
        copies of the request and options. Starts at the first Encode, or via
        Start().
    VpxCodec Codec
    VideoEncoderRequest Request
    Vp8EncoderOptions / Vp9EncoderOptions Options             a copy
    void Start()                    create + configure the native encoder now;
                                    a second call does nothing
    void Encode(in VideoFrameData frame, bool forceKeyFrame)
    void Flush()                    end of stream; a second call does nothing
    bool TryReadPacket(out EncodedVideoPacket packet)
    ReadOnlyMemory<byte> CodecConfigurationRecord    known from construction on
    long FramesSubmitted; long PacketsProduced
    bool IsStarted; bool IsFlushed; bool IsDisposed
    void Dispose()                  any number of times

    State rules:
      Encode after Flush           -> InvalidOperationException
      Start/Encode/Flush/TryReadPacket after Dispose
                                   -> ObjectDisposedException (the properties
                                      keep their last values)
      Flush on an encoder that never started -> no packets
      frame of another size / layout / bit depth, or empty -> ArgumentException
      native failure               -> VpxException

    Frames: the Nth Encode call is frame N; its packet has FrameIndex N and
    Timestamp = Request.FrameRate.TimestampOf(N). The frame's own Timestamp /
    FrameIndex are ignored, and so is its A (alpha) plane. Planes are read in
    place during the call (strides in bytes, any padding allowed); reuse them as
    soon as Encode returns.

    Packets: one per frame, in presentation order, each exactly what WebM or MP4
    stores as one video packet, in a FRESH array you own. IsKeyFrame marks
    random-access points. VP9 with the default options looks ahead, so the first
    packets arrive some frames after the first Encode; Flush brings out the
    rest. Drain TryReadPacket after EVERY Encode and after Flush.

VpxEncoderOptions  (abstract; the settings both codecs share)
-----------------
    A nullable property that is null leaves the choice to the encoder.
    VpxDeadline Deadline = GoodQuality    GoodQuality | Realtime | BestQuality
    int? CpuUsed                          the codec's speed setting, higher is
                                          faster; wins over the request's Speed.
                                          VP9 0..9; VP8 -16..16 (see below)
    VpxRateMode RateMode = Automatic      Automatic | ConstantQuality |
                                          ConstrainedQuality | VariableBitrate |
                                          ConstantBitrate
    int? TargetBitrateKbps                1..2000000; null = from a
                                          TargetBitrate request
    int? QualityLevel                     0 (best)..63, the codec's own scale,
                                          for the two quality modes; null = from
                                          the request's Quality, else 31
    int? LagInFrames                      0..25 look-ahead; null = 25 for VP9, 0
                                          for VP8; always 0 with Realtime
    bool AutomaticKeyFrames = true        false: frame 0 and forced frames are
                                          the ONLY key frames; then
                                          MaxKeyFrameInterval must be 0
    bool ErrorResilient = false           for networks that lose packets
    int? MinQuantizer; int? MaxQuantizer  0..63, bitrate modes and constrained
                                          quality only
    int? BufferSizeMs                     1..60000 (6000)
    int? BufferInitialMs                  0..60000 (4000)
    int? BufferOptimalMs                  0..60000 (5000)
    int? UndershootPercent; int? OvershootPercent             0..100
    int? MaxIntraBitratePercent           0..10000: largest key frame in percent
                                          of the average frame; 0 = no limit
    int? NoiseSensitivity                 0..6 (0)
    int? Sharpness                        0..7 (0)
    int? StaticThreshold                  0..100000 (0)
    bool ScreenContent = false            tuned for screen capture
    VpxCodec Codec
    void Validate()                       ArgumentOutOfRangeException
    const int MaxTargetBitrateKbps = 2000000, MaxLagInFrames = 25,
              MaxQuantizerLevel = 63

Vp8EncoderOptions : VpxEncoderOptions
    int? TokenPartitionsLog2              0..3 (0): more decoder threads
    Vp8EncoderOptions Clone();  const int MaxCpuUsed = 16
    CpuUsed with Realtime: 0..16 lets the encoder change its speed while it
    runs, according to the clock (output depends on the machine); a negative
    value fixes the speed at its magnitude. Without Realtime, values above 5
    count as 5.

Vp9EncoderOptions : VpxEncoderOptions
    bool RowMultithreading = true
    int? TileColumnsLog2                  0..6, an upper limit; null = as many
                                          as the width allows
    int? TileRowsLog2                     0..2 (0)
    Vp9AdaptiveQuantization? AdaptiveQuantization
                                          Off | Variance | Complexity |
                                          CyclicRefresh | Equator360
    bool? FrameParallel                   (true)
    bool? AutoAltRef                      (true) needs look-ahead
    Vp9EncoderOptions Clone();  const int MaxCpuUsed = 9,
              MaxTileColumnsLog2 = 6, MaxTileRowsLog2 = 2

VpxDecoder : IDisposable
------------------------
    VpxDecoder(VpxCodec codec, VpxDecoderOptions options = null)
    bool Decode(in EncodedVideoPacket packet, out VideoFrameData frame)
        The picture gets the packet's Timestamp and FrameIndex.
    bool Decode(ReadOnlySpan<byte> packet, TimeSpan timestamp,
                out VideoFrameData frame)
        Pictures are numbered from 0 in the order they are returned.
        Both return false (and an empty frame) when the packet shows no picture.
        ArgumentException (empty packet) / ObjectDisposedException /
        VpxException.
    VpxCodec Codec; VpxDecoderOptions Options (a copy); long FramesDecoded
    VideoColorMatrix ColorMatrix; VideoColorRange ColorRange
        of the last picture returned, as the VP9 stream states them;
        Unspecified for VP8, whose stream does not say
    bool IsDisposed; void Dispose()

    Pictures are I420, I422 or I444, 8 bits, with tightly packed planes in fresh
    arrays you own; they stay valid after the next Decode and after Dispose. The
    picture size may change in the middle of a stream.

VpxDecoderOptions
    int Threads = 0                       0 = processor count, up to 16; 1..64
    long FrameSizeLimit = 8192 * 8192     largest width x height accepted, in
                                          luma samples; checked before memory is
                                          reserved
    void Validate(); VpxDecoderOptions Clone()
    const long DefaultFrameSizeLimit; const int MaxThreads = 64

VpxException : VideoEncodingException
-------------------------------------
    VpxError Error       what kind of failure:
        NativeLibrary         the native library could not be loaded
        InvalidArgument, OutOfMemory, InvalidState, BufferTooSmall
        UnsupportedSettings   the encoder refused a combination of settings
        CodecFault            another failure inside the codec
        CorruptData           decoder: damaged, truncated, or another codec
        FrameTooLarge         decoder: above FrameSizeLimit
        UnsupportedBitstream  decoder: more than 8 bits per sample, or 4:4:0
        NeedsKeyFrame         decoder: must start, or start again, at a key frame
        Unknown
    int NativeCode       0 when not from a native call
    string NativeMessage the codec's own explanation; never null
    Used by the encoders, the decoder and native loading alike.

HOW THE REQUEST IS INTERPRETED
==============================
    Width, Height        1..16383 (VP8), 1..16384 (VP9); odd sizes are fine.
                         I422 and I444 also: width x height at most 134217728
    PixelLayout          VP8 I420; VP9 I420 / I422 / I444; anything else ->
                         NotSupportedException
    BitDepth             8; anything else -> NotSupportedException
    FrameRate            required; the stream's time base is 1/FrameRate
    Quality              EngineDefault -> quality level 31;
                         ConstantQuality(q), q 0..51 -> the codec's 0..63 scale
                         as round(q * 63 / 51) (16 -> 20, 23 -> 28);
                         TargetBitrate(k) -> variable bitrate at k kbit/s,
                         unless RateMode chooses another bitrate mode
    Lossless             VP9 only; takes no Quality, bitrate, quality level or
                         quantizer bounds
    Threads              0 -> processor count, up to 16; 1..64
    MaxKeyFrameInterval  0 -> the encoder's default; 1..65535 -> at most that
                         many frames apart; not with AutomaticKeyFrames = false
    Speed                0 -> the default; VP8 1..16, VP9 1..9 (higher is
                         faster). Defaults: 2 for files; real time 6 (VP8) and
                         7 (VP9). For VP8 in real time Speed is a FIXED speed.
    Colour tags          VP9 streams carry the matrix (Bt601, Bt709,
                         Bt2020NonConstant, Rgb; others -> unknown) and the
                         range. Matrix Rgb needs I444 with the planes in the
                         order G, B, R, and is always full range. VP8 streams
                         carry no colour. All tags go into
                         CodecConfigurationRecord.
    CodecOptions         settings by name; they win over the options object. An
                         unknown name or a bad value -> ArgumentException that
                         names it.
        both codecs:  deadline (good | rt | best), end-usage (q | cq | vbr |
                      cbr), tune-content (default | screen), cpu-used,
                      target-bitrate, cq-level, lag-in-frames, error-resilient
                      (0 | 1), min-q, max-q, buf-sz, buf-initial-sz,
                      buf-optimal-sz, undershoot-pct, overshoot-pct,
                      max-intra-rate, noise-sensitivity, sharpness,
                      static-thresh
        VP8:          token-parts
        VP9:          row-mt (0 | 1), tile-columns, tile-rows, aq-mode (0..4),
                      frame-parallel (0 | 1), auto-alt-ref (0 | 1)

THE CONFIGURATION RECORD
========================
CodecConfigurationRecord is the eight-byte VPCodecConfigurationRecord of the VP
codec ISO media file format binding:
    byte 0  profile: 0 (I420) or 1 (I422, I444)
    byte 1  level times ten (31 = level 3.1), from size, frame rate and target
            bitrate; 0 when no level fits
    byte 2  bit depth (4 bits), chroma layout (3 bits: 1 = 4:2:0, 2 = 4:2:2,
            3 = 4:4:4), full range (1 bit)
    byte 3  colour primaries, byte 4 transfer characteristics,
    byte 5  matrix coefficients (ISO/IEC 23091-2 code points)
    byte 6, 7  zero (no initialization data)
An MP4 "vpcC" box holds FOUR more bytes in front of it: version 1 and flags 0
(01 00 00 00). WebM needs no record: write codec ID V_VP8 or V_VP9 and leave
CodecPrivate out.

COMPLETE EXAMPLES
=================

A file, through the registry
----------------------------
    using CodeBrix.VideoEncoding.Vpx;
    using CodeBrix.VideoProcessing.Core.Encoding;
    using CodeBrix.VideoProcessing.Core.Frames;
    using CodeBrix.VideoProcessing.Core.Media;
    using CodeBrix.VideoProcessing.Core.Output;

    CodeBrixVideoEncodingVpx.Register();

    var request = new VideoEncoderRequest
    {
        Width = 1920, Height = 1080,
        PixelLayout = VideoPixelLayout.I420,
        FrameRate = new FrameRate(30, 1),
        Quality = VideoQuality.ConstantQuality(24),
        MaxKeyFrameInterval = 120,
    };

    using (IVideoEncoder encoder = VideoEncoders.Get(VideoCodecIds.Vp9).Create(request))
    {
        foreach (VideoFrameData frame in frames)
        {
            encoder.Encode(frame, forceKeyFrame: false);
            while (encoder.TryReadPacket(out EncodedVideoPacket packet)) Store(packet);
        }

        encoder.Flush();
        while (encoder.TryReadPacket(out EncodedVideoPacket packet)) Store(packet);
    }

Live video at a constant bitrate
--------------------------------
    var request = new VideoEncoderRequest
    {
        Width = 1280, Height = 720, FrameRate = new FrameRate(30, 1),
    };
    var options = new Vp9EncoderOptions
    {
        Deadline = VpxDeadline.Realtime,
        RateMode = VpxRateMode.ConstantBitrate,
        TargetBitrateKbps = 1800,
        AdaptiveQuantization = Vp9AdaptiveQuantization.CyclicRefresh,
        ErrorResilient = true,
        BufferSizeMs = 1000, BufferInitialMs = 500, BufferOptimalMs = 600,
    };
    using var encoder = new Vp9Encoder(request, options);
    // for each captured frame:
    encoder.Encode(frame, forceKeyFrame: keyFrameRequested);
    while (encoder.TryReadPacket(out EncodedVideoPacket packet)) Send(packet);

The same through the registry, with settings by name
----------------------------------------------------
    request.Quality = VideoQuality.TargetBitrate(1800);
    request.CodecOptions["deadline"] = "rt";
    request.CodecOptions["end-usage"] = "cbr";
    using IVideoEncoder encoder = VideoEncoders.Get("vp9").Create(request);

Lossless
--------
    var request = new VideoEncoderRequest
    {
        Width = 640, Height = 360, PixelLayout = VideoPixelLayout.I444,
        FrameRate = new FrameRate(30, 1), Lossless = true,
    };
    using var encoder = new Vp9Encoder(request);

Decoding, with recovery after damaged data
------------------------------------------
    using var decoder = new VpxDecoder(
        VpxCodec.Vp8,
        new VpxDecoderOptions { FrameSizeLimit = 1920 * 1080 });
    foreach (EncodedVideoPacket packet in packets)
    {
        try
        {
            if (decoder.Decode(packet, out VideoFrameData frame)) Show(frame);
        }
        catch (VpxException failure) when (failure.Error is VpxError.CorruptData
                                           or VpxError.NeedsKeyFrame)
        {
            AskTheSenderForAKeyFrame();   // Decode goes on from the next one
        }
    }

MINIMUM VIABLE PROJECT TEMPLATE
===============================
    <Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup>
        <OutputType>Exe</OutputType>
        <TargetFramework>net10.0</TargetFramework>
      </PropertyGroup>
      <ItemGroup>
        <PackageReference Include="CodeBrix.VideoEncoding.Vpx.BsdLicenseForever" Version="*" />
      </ItemGroup>
    </Project>

    using System;
    using CodeBrix.VideoEncoding.Vpx;

    CodeBrixVideoEncodingVpx.Register();
    Console.WriteLine($"Codec library {CodeBrixVideoEncodingVpx.NativeLibraryVersion}");

PERFORMANCE TIPS
================
* Speed is the big lever: raise the request's Speed (VP9 5 and up is meant for
  Realtime) before lowering the resolution.
* Leave Threads at 0 unless several encoders run at once - then divide the cores
  between them. VP9 threads work on tiles and rows; a small picture has little
  to divide.
* For live video use Deadline = Realtime. The file settings look ahead: they are
  slower, and the packets come out late.
* VP8 costs less time than VP9 for the same picture; VP9 needs fewer bits for the
  same quality.
* On Linux RISC-V 64 the codecs run without vector instructions and are much
  slower than elsewhere.

COMMON PITFALLS TO AVOID
========================
* Passing Nv12, Rgba, Bgra or Gray frames - convert to I420 first; the encoders
  refuse them (NotSupportedException).
* Draining only at the end, or skipping Flush - call TryReadPacket after EVERY
  Encode and after Flush; without Flush the frames held back by VP9's look-ahead
  are lost.
* Expecting the frame's own timestamps to be used - the encoder numbers frames
  itself (constant frame rate).
* RateMode = ConstantBitrate without a bitrate - set TargetBitrateKbps or give
  the request a VideoQuality.TargetBitrate (ArgumentException otherwise).
* A quality level together with VariableBitrate or ConstantBitrate - use
  ConstrainedQuality for a quality level with a bitrate limit.
* Choosing I444 or I422 for general delivery - VP9 profile 1 is not played by
  many hardware decoders and some browsers. Use I420.
* Writing CodecConfigurationRecord into an MP4 "vpcC" box without the four
  version-and-flags bytes in front.
* Treating NeedsKeyFrame as fatal - it only means the decoder waits for the next
  key frame.
* Decoding files from strangers inside a server process. The decoder checks
  headers and sizes, but it is native code: use a separate worker process with
  few rights, set FrameSizeLimit to what you really expect, and keep the package
  up to date.
* Calling Register() from a library - the application registers, once.

WHAT THIS PACKAGE DOES NOT DO
=============================
* No 10- or 12-bit video (VP9 profiles 2 and 3) and no VP9 4:4:0, neither
  encoding nor decoding.
* No containers: it reads and writes no WebM, MP4 or IVF files.
* No pixel conversion and no scaling - the caller prepares planar frames.
* No alpha: an A plane is ignored.
* No two-pass encoding, and no spatial or temporal layers.

WORKING EXAMPLES ON GITHUB
==========================
    https://github.com/ellisnet/CodeBrix.VideoEncoding.Vpx/tree/main/tests/CodeBrix.VideoEncoding.Vpx.Tests

    RoundTripTests.cs             encode + decode: layouts, odd sizes, lossless,
                                  key frames, constant bitrate, colour
    VpxEncoderTests.cs            lifecycle, refusals, packet numbering, real
                                  time, live-streaming settings
    VpxDecoderTests.cs            size limit, damaged and unsupported streams,
                                  recovery at a key frame, size changes
    VpxEncoderFactoryTests.cs / CodeBrixVideoEncodingVpxTests.cs
                                  the factories, Register and the registry
    VpxRequestMapperTests.cs      how each request field is interpreted
    VpxCodecOptionsTests.cs       every setting by name
    VpxConfigurationRecordTests.cs   the MP4 record
    CodecRun.cs                   the encode and decode loops

QUICK REFERENCE CARD
====================
    CodeBrixVideoEncodingVpx.Register()          once, at start-up
    VideoEncoders.Get(VideoCodecIds.Vp8).Create(request)   -> IVideoEncoder
    VideoEncoders.Get(VideoCodecIds.Vp9).Create(request)   -> IVideoEncoder
    new Vp8Encoder(request, new Vp8EncoderOptions { ... })
    new Vp9Encoder(request, new Vp9EncoderOptions { ... })
    encoder.Encode(frame, forceKeyFrame)         then drain TryReadPacket
    encoder.Flush()                              then drain TryReadPacket
    encoder.CodecConfigurationRecord             for an MP4 vpcC box
    options.Deadline = VpxDeadline.Realtime      live video
    options.RateMode / .TargetBitrateKbps        bitrate control
    request.CodecOptions["name"] = "value"       settings by name
    new VpxDecoder(VpxCodec.Vp9, new VpxDecoderOptions { FrameSizeLimit = n })
    decoder.Decode(packet, out frame)            false = no picture shown
    VpxException.Error / .NativeCode / .NativeMessage
================================================================================
