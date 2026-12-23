================================================================================
MAINTAINER-README: CodeBrix.VideoEncoding.Vpx
Notes for people and agents MAINTAINING this repository - not for package
consumers
================================================================================

If you are CONSUMING the NuGet package, stop reading and open AGENT-README.txt
instead. Everything below is about the repository itself: how it is laid out,
how it builds, how it is tested, how it is packaged, how the native libraries
are produced, how the Core contract is mapped onto the encoder, and the
conventions the source follows.


PURPOSE AND SCOPE
=================
PackageId:      CodeBrix.VideoEncoding.Vpx.BsdLicenseForever
Assembly:       CodeBrix.VideoEncoding.Vpx (net10.0)
Project:        src/CodeBrix.VideoEncoding.Vpx/CodeBrix.VideoEncoding.Vpx.csproj
License:        BSD-3-Clause (LICENSE); the compiled libvpx code is BSD-3-Clause
                plus The WebM Project's additional patent grant
Consumer doc:   AGENT-README.txt

VP8 and VP9 ENCODERS and DECODERS: one managed assembly that P/Invokes one
native library per runtime identifier, named codebrix_vpx (libcodebrix_vpx.so,
libcodebrix_vpx.dylib, codebrix_vpx.dll), which statically links libvpx, 8 bits
per sample only.

THE CORE SEAM. The encoders implement CodeBrix.VideoProcessing.Core's encoder
contract (namespace CodeBrix.VideoProcessing.Core.Encoding):
  - CodeBrixVideoEncodingVpx.Register() puts one shared Vp8EncoderFactory and
    one shared Vp9EncoderFactory into VideoEncoders, under VideoCodecIds.Vp8
    and VideoCodecIds.Vp9.
  - The factories' Create() maps the request (refusing before any native call),
    then STARTS the encoder.
  - VpxEncoder : IVideoEncoder has all the behaviour; Vp8Encoder and Vp9Encoder
    add only their options type.
  - VpxException : VideoEncodingException, for the encoders, the decoder and
    native loading.
Core has no decoder contract; VpxDecoder is this package's own class.
Core is a nuget.org package reference, never a project reference.

THE NATIVE CONTRACT is vpx-native-tools/shim/codebrix_vpx.h: the single source
of truth for the managed/native boundary - fixed ABI (opaque handles, int32 /
int64 / byte pointers only, no C long, no libvpx structs, no callbacks),
versioned by CODEBRIX_VPX_API_VERSION. Interop/VpxLibrary.cs
(ExpectedApiVersion) refuses a library reporting any other version. Change the
header only together with the shim, every native build, Interop/VpxNative.cs,
Interop/VpxResult.cs, Internal/VpxConstants.cs and the version constant on both
sides.


REPOSITORY LAYOUT
=================
src/CodeBrix.VideoEncoding.Vpx/
    CodeBrixVideoEncodingVpx.cs      Register / EnsureLoaded / diagnostics
    VpxEncoder.cs                    the IVideoEncoder (lifecycle, pinning,
                                     packet queue)
    Vp8Encoder.cs / Vp9Encoder.cs    the two public encoders
    Vp8EncoderFactory.cs / Vp9EncoderFactory.cs   the registry's factories
    VpxEncoderOptions.cs             shared settings; Vp8EncoderOptions.cs and
                                     Vp9EncoderOptions.cs add the codec's own
    VpxDecoder.cs / VpxDecoderOptions.cs
    VpxException.cs / VpxError.cs
    VpxCodec.cs / VpxDeadline.cs / VpxRateMode.cs / Vp9AdaptiveQuantization.cs
    Internal/VpxRequestMapper.cs     request + options -> native settings
                                     (ALL refusals before any native call)
    Internal/VpxCodecOptions.cs      the request's CodecOptions, by name
    Internal/VpxNativeSettings.cs    the mapped settings
    Internal/VpxColorMapping.cs      Core colour enums <-> VP9 / H.273 numbers
    Internal/VpxConfigurationRecord.cs   the vpcC content and the level table
    Internal/VpxNativeOutput.cs      the boundary checks (see NOTES)
    Internal/VpxConstants.cs         the header's constants
    Interop/VpxLibrary.cs            native loader + DllImportResolver
    Interop/VpxNative.cs             LibraryImport declarations (the header)
    Interop/VpxEncoderHandle.cs / VpxDecoderHandle.cs   SafeHandles
    Interop/VpxResult.cs             CBV_* codes, messages, last_error
    InternalsVisibleTo.cs            -> CodeBrix.VideoEncoding.Vpx.Tests
    runtimes/<rid>/native/           COMMITTED native binaries, each beside
                                     LICENSE-Vpx.txt
tests/CodeBrix.VideoEncoding.Vpx.Tests/   xUnit v3 test project
vpx-native-tools/                    native build tooling (EXTRAS-README.txt)

Every public type is in the root namespace, so consumers need one using. There
is deliberately no Encoding/ folder or namespace: it would shadow
System.Text.Encoding inside this assembly.

Root files: .gitignore (family canonical), .gitattributes (eol=lf, binaries,
-text on runtimes/), LICENSE, README.md, AGENT-README.txt,
MAINTAINER-README.txt, EXTRAS-README.txt, README-INDEX.txt,
THIRD-PARTY-NOTICES.txt, icon-codebrix-128.png, global.json,
CodeBrix.VideoEncoding.Vpx.slnx and the 8 AI-pointer stubs (byte-identical to
CodeBrix.SkiaSvg's). The .slnx Solution Items are the canonical ten files:
.gitignore, AGENT-README.txt, EXTRAS-README.txt, global.json,
icon-codebrix-128.png, LICENSE, MAINTAINER-README.txt, README-INDEX.txt,
README.md, THIRD-PARTY-NOTICES.txt; the Tests folder holds the test project.
global.json selects the Microsoft.Testing.Platform test runner. Unlike most
CodeBrix repositories it also names a minimum .NET 10 SDK ("rollForward":
"latestFeature", no previews): a machine without a .NET 10 SDK at least that new
gets an error from every dotnet command here.


BUILDING
========
    dotnet build --configuration Release CodeBrix.VideoEncoding.Vpx.slnx

Expect 0 warnings and 0 errors (Debug and Release). GenerateDocumentationFile is
on, so CS1591 is fixed by writing the doc comment, never with NoWarn.
AllowUnsafeBlocks is on for the source-generated LibraryImport interop and the
pinned-plane calls.

The managed build does NOT build natives; it packs and copies whatever is
committed under src/CodeBrix.VideoEncoding.Vpx/runtimes/.


TESTING
=======
xUnit v3 + SilverAssertions. The test runner IS Microsoft.Testing.Platform,
selected by the root global.json - do not delete it; without it `dotnet test`
falls back to the VSTest bridge, which fails on the .NET 10 SDK.

    dotnet test --solution CodeBrix.VideoEncoding.Vpx.slnx
    dotnet test --solution CodeBrix.VideoEncoding.Vpx.slnx -c Release

If `dotnet test --solution` reports zero tests, run the test assembly directly:

    dotnet tests/CodeBrix.VideoEncoding.Vpx.Tests/bin/Debug/net10.0/CodeBrix.VideoEncoding.Vpx.Tests.dll

The test csproj copies src/CodeBrix.VideoEncoding.Vpx/runtimes/** into its
output, so the tests load exactly the committed binary through the library's own
resolver. While no linux-x64 native is committed, a conditional item copies the
local host build (vpx-native-tools/build-host.sh) into the same place instead.
The loader probes the output folder itself BEFORE runtimes/<rid>/native/, so a
stray libcodebrix_vpx.so in bin/ shadows the committed one - delete it before
trusting a run.

There are no media files. Pictures are generated (TestPicture.cs), encoded,
decoded and compared (PSNR floor, or bit-exact for lossless); streams the
encoder cannot make (VP9 profiles 2 and 3, 4:4:0) are key-frame headers written
bit by bit (Vp9HeaderBuilder.cs). The native smoke test
(vpx-native-tools/README.txt) goes further into hostile input; run it, and not
only the managed tests, after any change to the shim or to libvpx. It can write
its streams as IVF files, to be checked with an independent decoder.

No coverage collector is referenced.


PACKAGING / PUBLISHING
======================
The csproj carries the family's canonical date-stamped version block
(1.<years since 2026>.<day of year>.<minute of day>, UTC); never hardcode a
<Version>. GeneratePackageOnBuild is on, so every build drops a fresh .nupkg in
src/CodeBrix.VideoEncoding.Vpx/bin/<Configuration>/.

The nupkg contains: lib/net10.0/CodeBrix.VideoEncoding.Vpx.dll + .xml,
README.md, AGENT-README.txt, THIRD-PARTY-NOTICES.txt, icon-codebrix-128.png, and
runtimes/<rid>/native/{binary, LICENSE-Vpx.txt} for every RID committed. The
LICENSE file is NOT packed (the family convention is the licence expression,
BSD-3-Clause). Exactly one dependency:
CodeBrix.VideoProcessing.Core.MitLicenseForever. The runtimes are packed with
PackagePath="runtimes\" (BARE - NuGet appends the recursive directory itself).
After any csproj change, unzip -l the Release nupkg and check that every
runtimes/<rid>/native/ path appears once and correctly.

BEFORE EVERY PUBLISH:
  1. All nine RIDs are committed (the matrix below) - a package missing a RID
     fails at run time on that platform - and all come from the same libvpx
     version and the same shim (vpx-native-tools/BUILD-PROVENANCE.txt).
  2. The SECURITY RE-VENDOR CHECKLIST below: has libvpx released a fix?
Jeremy publishes.


NATIVE LIBRARIES
================
All native build tooling lives in vpx-native-tools/ - read
vpx-native-tools/README.txt before touching it. Per-RID build records are in
vpx-native-tools/BUILD-PROVENANCE.txt; upstream identity and tarball hashes in
vpx-native-tools/UPSTREAM.txt.

Recipe in one paragraph: libvpx is vendored unmodified in
vpx-native-tools/libvpx/. Its own configure script runs only on Linux
(generate-config.sh); the headers, function tables and source lists it writes
are committed in vpx-native-tools/generated/. shim/CMakeLists.txt compiles
exactly those sources as a STATIC library with hidden visibility and links it
into the shared codebrix_vpx shim, which exports only the functions of
codebrix_vpx.h. The x86-64 assembly is assembled with nasm, built from the
vendored vpx-native-tools/nasm/ on Linux (a build-time tool, never shipped).
Exploit-mitigation flags are set once, for every platform, in
shim/CMakeLists.txt, and every gate checks they took.

Build matrix - which machine builds which RID:

    RID              Built where                     How
    ---------------  ------------------------------  ---------------------------
    linux-x64        this Linux dev machine          manylinux container
    linux-arm64      this Linux dev machine          manylinux container (qemu)
    linux-riscv64    this Linux dev machine          manylinux container (qemu)
    android-arm64    this Linux dev machine          Android NDK (API 33,
                                                     16 KB page alignment)
    android-x64      this Linux dev machine          Android NDK (API 33)
    win-x64          Jeremy, on Windows              PowerShell script
    win-arm64        Jeremy, on Windows              PowerShell script
    osx-arm64        Jeremy, on a Mac                bash script
    osx-x64          Jeremy, on a Mac                bash script

Each build writes the binary plus LICENSE-Vpx.txt into
src/CodeBrix.VideoEncoding.Vpx/runtimes/<rid>/native/ once its gate has passed.
A host build made for local testing (vpx-native-tools/output/host/) is never
committed into runtimes/.

THE NEVER-REACH-OUTSIDE RULE. Every build script reads only from this
repository. No downloads, no git clones, no package installs at build time;
containers run with networking disabled. libvpx/ and nasm/ are never modified.


SECURITY RE-VENDOR CHECKLIST ============================ THIS PACKAGE DECODES
UNTRUSTED DATA, and libvpx is VENDORED and statically linked into every native:
no operating system update ever patches it. A libvpx security fix reaches users
only when this repository re-vendors, rebuilds and republishes. libvpx's
decoders and encoders have had serious memory-safety bugs, some of them
exploited. Treat a decoder fix as urgent.

BEFORE EVERY PUBLISH, and whenever a browser announces an urgent codec fix,
check whether libvpx has released anything newer than the vendored version
(vpx-native-tools/UPSTREAM.txt names it), and read what it fixed:
  * libvpx/CHANGELOG of the newer release ("Bug fixes")
  * the release tags:  https://github.com/webmproject/libvpx/releases
                       https://chromium.googlesource.com/webm/libvpx/+refs
  * commits not released yet:
                       https://chromium.googlesource.com/webm/libvpx/+log
  * the issue tracker: https://issues.webmproject.org/
  * CVE databases, searched for "libvpx":
                       https://osv.dev/  and  https://nvd.nist.gov/
  * the Chrome release notes (https://chromereleases.googleblog.com/) and
    Mozilla's advisories (https://www.mozilla.org/security/advisories/): both
    browsers ship libvpx, so a fix often appears there first, as an entry naming
    libvpx, VP8 or VP9.
nasm is a BUILD TOOL only; no security re-vendor is needed for it.

WHEN A NEWER RELEASE FIXES A SECURITY ISSUE in code this build compiles
(vpx-native-tools/generated/*/sources.txt lists it):
  1. Re-vendor: download the new release tarball into
     vpx-native-tools/upstream-downloads/, verify it the way UPSTREAM.txt
     describes (two sources), replace libvpx/ with the unmodified unpacked tree,
     and update UPSTREAM.txt, the version and sha256 pins in
     vpx-native-tools/linux/pins.env (search the scripts for the old version),
     vpx-native-tools/README.txt and THIRD-PARTY-NOTICES.txt.
  2. Run vpx-native-tools/generate-config.sh and review the diff of generated/:
     new source files, new CONFIG_ or HAVE_ switches.
  3. Run licenses/compose-license-vpx.sh --write and review the diff (a new
     third_party directory or copyright line must be handled, never ignored);
     put the new text into THIRD-PARTY-NOTICES.txt.
  4. Read the header of vpx-native-tools/shim/vp9_current_size.c and check that
     the two libvpx functions it names still behave as described.
  5. Rebuild EVERY RID in the matrix above, not only the convenient ones - a
     package that mixes old and new libvpx is not fixed. Every gate must pass in
     full; record each build in BUILD-PROVENANCE.txt.
  6. Run the full test suite, Debug and Release, against the new natives.
  7. Republish, and say in the release notes which fix the package carries.
If a fix is needed before upstream releases it, it goes into
vpx-native-tools/patches/ (applied to the scratch copy by every script - see
patches/README.txt), never into libvpx/ itself; steps 5 to 7 apply unchanged.


MAPPING (Core -> native) ======================== Implemented in
Internal/VpxRequestMapper.cs, Internal/VpxCodecOptions.cs and
Internal/VpxColorMapping.cs; every refusal happens there, before any native
call. CodecOptions are applied to a copy of the options object first, so they
win.

    Core request / options            native (codebrix_vpx.h)
    --------------------------------  -----------------------------------------
    PixelLayout I420 / I422 / I444    CBV_LAYOUT_* (VP8: I420 only)
    any other layout                  NotSupportedException
    BitDepth other than 8             NotSupportedException
    FrameRate num/den                 timebase num = den, den = num; pts = index
    Quality EngineDefault             CONSTANT_QUALITY, QUALITY unset (31)
    Quality ConstantQuality(q)        QUALITY = (q * 63 + 25) / 51
    Quality TargetBitrate(k)          VARIABLE_BITRATE, TARGET_BITRATE_KBPS = k
    options.RateMode explicit         that mode; contradictions refused
    options.QualityLevel              QUALITY, as given (0..63)
    Lossless (VP9)                    LOSSLESS = 1, no rate options
    Speed 0, CpuUsed unset            CPU_USED 2; real time: VP8 -6, VP9 7
    Speed n                           CPU_USED n; VP8 real time: -n
    options.CpuUsed                   CPU_USED, as given (wins over Speed)
    Threads 0 / n                     min(processor count, 16) / n
    MaxKeyFrameInterval 0 / n         unset / KEY_FRAME_MAX_DISTANCE n
    options.AutomaticKeyFrames false  AUTOMATIC_KEY_FRAMES 0 (refused together
                                      with a MaxKeyFrameInterval)
    ColorMatrix (VP9)                 Bt601 1, Bt709 2, Bt2020NonConstant 5,
                                      Rgb 7 (I444 only), others 0
    ColorRange (VP9)                  Full 1, others 0; Rgb always 1
    other options                     the CBV_OPT_* of the same name, when set

WHY VP8's REAL-TIME SPEED IS NEGATED: with a positive cpu-used in real time,
libvpx's VP8 encoder changes its speed according to the clock, so the output
depends on how busy the machine is. A negative value fixes it.

THE CONFIGURATION RECORD (Internal/VpxConfigurationRecord.cs) is built from the
request alone. Its level table is libvpx's own (vp9_level_defs in
vp9/encoder/vp9_encoder.c).


CODING CONVENTIONS
==================
- File layout: usings at the top (System.* first, alphabetical), one blank line,
  file-scoped namespace, one blank line, the type. No global usings, no
  ImplicitUsings, no #nullable.
- Folder = namespace (Interop/, Internal/). The public types live at the root
  namespace.
- NRT is off: no `?` on reference types, no `!`. Value-type nullables are fine;
  the options use them for "the encoder decides".
- XML doc comments on every public and protected member; no NoWarn.
- Native signatures stay blittable (pointers, integers) apart from the
  SafeHandle parameters.
- Tests: <Class>Tests.cs (RoundTripTests.cs is a scenario file), snake_case
  method names, //Arrange //Act //Assert in multi-statement bodies,
  expression-bodied single-statement tests, SilverAssertions fluent style.


PROVENANCE / VENDORED SOURCES
=============================
vpx-native-tools/libvpx/ is the unmodified libvpx release;
vpx-native-tools/nasm/ the unmodified nasm release (build tool only). Tarballs
are in vpx-native-tools/upstream-downloads/. vpx-native-tools/generated/ is
written by libvpx's own scripts. Details and the full licence texts:
THIRD-PARTY-NOTICES.txt and vpx-native-tools/UPSTREAM.txt. The managed code and
the shim are original to this repository.

A git trap around the vendored trees: vpx-native-tools/.gitignore starts with
"!*", which re-includes everything the root Visual Studio .gitignore would
otherwise drop from them (folders named x86/, build/ ...). Never delete that
line. After any upstream bump
    git ls-files --others --ignored --exclude-standard vpx-native-tools/libvpx vpx-native-tools/nasm
must print nothing.


NOTES
=====
- THE MANAGED SIDE NEVER TRUSTS A NATIVE SIZE (Internal/VpxNativeOutput.cs): a
  packet length must be positive before an array is sized from it, and a copy
  must return exactly the length described; a decoded picture's width, height
  and layout must be possible, and within the decoder's limit, before its
  arrays are made. Each failure is a VpxException (CodecFault). In the other
  direction, every plane's memory is checked against the rows and row bytes the
  native encoder reads before its address is handed over.
- THE DECODER'S DEFENCES are in the shim and described at the top of
  shim/codebrix_vpx_decoder.c. In short: every frame header in a packet is read
  before libvpx sees the packet; the size limit also holds for sizes carried by
  inter frames and by frames packed without an index; after a failure nothing is
  decoded until the next key frame.
- VP9 4:4:0 is refused because Core has no such pixel layout, and 10/12-bit VP9
  because libvpx is built without high bit depth.
- VP8 has no one-pass constant-quality mode (libvpx accepts the setting and
  ignores the level); the shim fixes the quantizer instead.
- VP8 alt-ref frames would come out as separate hidden packets, which breaks
  "one packet per frame"; the shim never switches them on.
- PacketsProduced counts packets HANDED OUT by TryReadPacket (Core's
  definition), not the native packets_produced.


================================================================================
END OF MAINTAINER-README
================================================================================
