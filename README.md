# CodeBrix.VideoEncoding.Vpx

VP8 and VP9 video encoding and decoding for [CodeBrix.VideoProcessing](https://github.com/ellisnet/CodeBrix.VideoProcessing): planar YUV frames in, packets for WebM, MP4 or live streaming out - and back again - over a native codec library that ships inside the package for every supported platform, including Android.
CodeBrix.VideoEncoding.Vpx is provided as a .NET 10 library and associated `CodeBrix.VideoEncoding.Vpx.BsdLicenseForever` NuGet package.

CodeBrix.VideoEncoding.Vpx supports applications and assemblies that target Microsoft .NET version 10.0 and later.
Microsoft .NET version 10.0 is a Long-Term Supported (LTS) version of .NET, and was released on Nov 11, 2025; and will be actively supported by Microsoft until Nov 14, 2028.
Please update your C#/.NET code and projects to the latest LTS version of Microsoft .NET.

## Installation

```
dotnet add package CodeBrix.VideoEncoding.Vpx.BsdLicenseForever
```

Note that the NuGet package ID and the namespace are different - there is no package named plain `CodeBrix.VideoEncoding.Vpx`:

* NuGet package ID: `CodeBrix.VideoEncoding.Vpx.BsdLicenseForever`
* Assembly and primary namespace: `CodeBrix.VideoEncoding.Vpx` - i.e. `using CodeBrix.VideoEncoding.Vpx;`

XML documentation (IntelliSense) ships alongside the assembly.

The package pulls in the following automatically; no version pinning is needed in the consuming project:

* `CodeBrix.VideoProcessing.Core.MitLicenseForever` - the shared video contracts (frames, frame rates, colour tags) and the encoder registry this package registers its encoders with.

## CodeBrix.VideoEncoding.Vpx supports:

* Encoding VP8 from planar I420 (4:2:0) frames, and VP9 from planar I420, I422 (4:2:2) or I444 (4:4:4) frames, at 8 bits per sample and any size, odd sizes included - one packet per frame, in presentation order, each in a fresh buffer
* Constant quality on the familiar 0..51 scale, constrained quality, variable or constant bitrate, and mathematically lossless VP9
* Real-time encoding for live capture and calls, where every frame's packet comes out of the call that encodes it, with the buffer, error-resilience, noise and screen-content settings live streaming needs
* Key frames where you ask for them, an optional maximum key-frame interval, or no automatic key frames at all
* Decoding VP8, and VP9 with 8 bits per sample (profiles 0 and 1), into planar frames in fresh buffers, with a limit on the picture size as a guard against hostile streams
* The VP9 colour matrix and range, written by the encoder and reported by the decoder
* The codec configuration record an MP4 file stores
* `CodeBrixVideoEncodingVpx.Register()`, which makes the encoders available to any code that asks the CodeBrix.VideoProcessing encoder registry for "vp8" or "vp9"
* Native libraries in the package for Windows x64 and ARM64, macOS Intel and Apple Silicon, Linux x64, ARM64 and RISC-V 64, and Android 13+ ARM64 and x64 - the application chooses nothing

## Native assets

The package carries one native library per platform in the standard NuGet `runtimes/<rid>/native/` layout, each beside the licence text of the code it was built from. NuGet and the .NET runtime pick the right one; on Android it is packed into the APK. If the native cannot be found at run time, the exception names the runtime identifier and every path that was tried.

The codecs use the processor's vector instructions on x64 and ARM64. On Linux RISC-V 64 they run as plain C code, which is much slower: expect to encode and decode small pictures only.

## What is not supported

* VP9 with 10 or 12 bits per sample (profiles 2 and 3) and VP9 with 4:4:0 chroma: the decoder refuses such a stream with an exception that says so
* Containers: reading and writing WebM or MP4 files is left to the application

## Decoding untrusted video

A decoder reads whatever a file or a network peer sends. This one checks every packet's headers first, refuses pictures above `VpxDecoderOptions.FrameSizeLimit` before reserving memory for them, and answers damaged data with an exception. Still, it is native code. An application that accepts video from strangers - a server that takes uploads, for example - should decode it in a separate worker process with few rights, set `FrameSizeLimit` to the largest picture it really expects, and keep this package up to date.

## Sample Code

### Encode frames through the registry

```csharp
using CodeBrix.VideoEncoding.Vpx;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;
using CodeBrix.VideoProcessing.Core.Output;

CodeBrixVideoEncodingVpx.Register();   // once, at application start-up

var request = new VideoEncoderRequest
{
    Width = 1280,
    Height = 720,
    PixelLayout = VideoPixelLayout.I420,
    FrameRate = new FrameRate(30, 1),
    Quality = VideoQuality.ConstantQuality(24),
};

using IVideoEncoder encoder = VideoEncoders.Get(VideoCodecIds.Vp9).Create(request);
foreach (VideoFrameData frame in frames)
{
    encoder.Encode(frame, forceKeyFrame: false);
    while (encoder.TryReadPacket(out EncodedVideoPacket packet)) Store(packet);
}

encoder.Flush();
while (encoder.TryReadPacket(out EncodedVideoPacket packet)) Store(packet);
```

### Encode live video

```csharp
var options = new Vp8EncoderOptions
{
    Deadline = VpxDeadline.Realtime,
    RateMode = VpxRateMode.ConstantBitrate,
    TargetBitrateKbps = 1500,
    ErrorResilient = true,
    BufferSizeMs = 1000,
    BufferInitialMs = 500,
    BufferOptimalMs = 600,
};

using var encoder = new Vp8Encoder(
    new VideoEncoderRequest { Width = 640, Height = 480, FrameRate = new FrameRate(30, 1) },
    options);

encoder.Encode(frame, forceKeyFrame: aViewerJustJoined);
while (encoder.TryReadPacket(out EncodedVideoPacket packet)) Send(packet);
```

### Decode

```csharp
using var decoder = new VpxDecoder(VpxCodec.Vp9, new VpxDecoderOptions { FrameSizeLimit = 1920 * 1080 });
foreach (EncodedVideoPacket packet in packets)
{
    if (decoder.Decode(packet, out VideoFrameData frame)) Show(frame);
}
```

## Documentation

The NuGet package includes `AGENT-README.txt`, a complete API reference and usage guide written for AI coding agents - point your agent at that file when it is writing code against this library.

Additional sample code and usage examples are available in the `CodeBrix.VideoEncoding.Vpx.Tests` project:
https://github.com/ellisnet/CodeBrix.VideoEncoding.Vpx/tree/main/tests/CodeBrix.VideoEncoding.Vpx.Tests

## License

CodeBrix.VideoEncoding.Vpx is licensed under the BSD 3-Clause License - see the
[LICENSE](https://github.com/ellisnet/CodeBrix.VideoEncoding.Vpx/blob/main/LICENSE) file.

For licensing and provenance information about the open source code included in
this package, see [THIRD-PARTY-NOTICES.txt](https://github.com/ellisnet/CodeBrix.VideoEncoding.Vpx/blob/main/THIRD-PARTY-NOTICES.txt).
