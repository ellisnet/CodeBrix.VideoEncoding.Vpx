================================================================================
vpx-native-tools - how the codebrix_vpx native libraries are built
================================================================================

WHAT IS BUILT
--------------------------------------------------------------------------------
ONE native library per runtime identifier, `codebrix_vpx`
(libcodebrix_vpx.so / codebrix_vpx.dll / libcodebrix_vpx.dylib), which
CodeBrix.VideoEncoding.Vpx P/Invokes. It is the C shim in shim/ with libvpx
(1.17.0: the VP8 and VP9 encoders AND decoders, 8 bits per sample only)
statically linked in.

The shim implements shim/codebrix_vpx.h - THE fixed-ABI contract with the
managed side: opaque handles, int32_t / int64_t / byte pointers only, no libvpx
type, no callback and no C `long` (32-bit on Windows), so one managed import set
works on every RID. Do not change the header without bumping
CODEBRIX_VPX_API_VERSION and changing the managed side in the same change.
Only the header's 20 functions are exported (every object, libvpx's included, is
compiled with hidden visibility; Linux/Android also link with --exclude-libs,ALL
and the version script shim/codebrix_vpx.map, macOS with the export list
shim/codebrix_vpx.exports); every gate checks the exact export set.

How the shim drives libvpx is described at the top of each source file:
  shim/codebrix_vpx_encoder.c   configuration, VP8's missing constant-quality
                                mode, the picture-size limits, unequal U/V
                                strides, the packet queue
  shim/codebrix_vpx_decoder.c   the defences against hostile input: what is
                                checked before libvpx sees a packet, the size
                                limit, how decoding resumes after an error
  shim/vp9_current_size.c       the one place that looks inside libvpx, and
                                what to check there on a libvpx upgrade

THE CONFIGURATION IS COMMITTED (generated/)
--------------------------------------------------------------------------------
libvpx has no CMake build. Its own build is a bash `configure` plus GNU make,
which on Windows would need MSYS2. So libvpx's OWN configure and rtcd.pl run on
Linux (generate-config.sh), once per combination of CPU family, SIMD set and
compiler family; what they write is committed in generated/<flavour>/; and
shim/CMakeLists.txt compiles exactly the sources listed there, with exactly
those headers, on every RID. No platform build runs configure, perl or
libvpx's makefiles.

  flavour          used by                             SIMD (chosen at run time)
  x86_64-gcc       linux-x64, android-x64, osx-x64     up to AVX-512
  x86_64-msvc      win-x64                             up to AVX-512
  arm64-gcc-sve    linux-arm64, android-arm64          NEON .. SVE2
  arm64-gcc        osx-arm64                           NEON, dot product, i8mm
  arm64-msvc       win-arm64                           NEON, dot product, i8mm
  generic-gcc      linux-riscv64                       none: plain C, much slower

`generate-config.sh --check` regenerates everything and compares; the Linux and
host builds run it first. RUN generate-config.sh AFTER EVERY libvpx UPGRADE and
review the diff of generated/.

THE RULE: SCRIPTS NEVER REACH OUTSIDE THIS REPOSITORY
--------------------------------------------------------------------------------
Every build reads only what is committed here. Nothing is downloaded, cloned, or
installed at build time:
  * libvpx/ is the unmodified libvpx release tarball, unpacked; nasm/ the
    unmodified nasm release tarball (a BUILD TOOL only); both tarballs are in
    upstream-downloads/ (UPSTREAM.txt has their sha256s, how they were verified,
    what of libvpx/ is and is not compiled, and a check that needs no network).
    Never edit those trees; a needed change goes in patches/*.patch, applied to
    a scratch copy.
  * Linux builds run in podman with --network none (and --pull=never). The
    derived images (linux/Containerfile.<arch>) install NOTHING: the pinned
    manylinux base images already carry gcc, cmake, make and binutils. nasm is
    built from nasm/ INSIDE the x86_64 container on every build.
  * Tools on a build machine (podman, the NDK, Visual Studio, Xcode CLT, cmake,
    nasm on Windows and macOS x64) are prerequisites the scripts check for and
    NAME when missing; they never install them.

WHAT BUILDS WHERE
--------------------------------------------------------------------------------
  RID            script                          machine
  linux-x64      linux/build.sh x64              any Linux + podman
  linux-arm64    linux/build.sh arm64            ditto (+ qemu binfmt)
  linux-riscv64  linux/build.sh riscv64          ditto (+ qemu binfmt)
  android-arm64  android/build.sh arm64          Linux/macOS + the pinned NDK
  android-x64    android/build.sh x64            Linux/macOS + the pinned NDK
  win-x64        windows/build-win-x64.ps1       x64 Windows + VS C++ + nasm
  win-arm64      windows/build-win-arm64.ps1     ARM64 Windows, or x64 (cross)
  osx-arm64      macos/build-osx-arm64.sh        Apple Silicon Mac
  osx-x64        macos/build-osx-x64.sh          Intel Mac, or Apple Silicon +
                                                 Rosetta 2; + nasm
  (host)         build-host.sh                   a Linux dev box; NOT shipped

BUILD-PROVENANCE.txt records which RIDs have been built, when and with what.
If a script breaks on a machine, fix it in the script and record that there.

HARDENING (every RID, set in ONE place)
--------------------------------------------------------------------------------
It matters here: the decoder reads untrusted data. shim/CMakeLists.txt's
"Hardening" block - not the platform scripts - sets the flags, so every build
gets the same ones and a new platform script cannot forget them. They apply to
every C object (libvpx's included, never to its nasm assembly) and to the
library's link:
  Linux, Android  -fstack-protector-strong, -U_FORTIFY_SOURCE -D_FORTIFY_SOURCE=2
                  (not in Debug: fortify needs optimisation), -z relro -z now
                  (full RELRO + immediate binding)
  macOS           the same two compile flags; Mach-O has no RELRO / BIND_NOW, so
                  there is no link flag
  Windows         /GS (MSVC's default, restated) and /guard:cf at compile AND
                  link time (Control Flow Guard needs both)
The gates CHECK the result: Linux / Android - a GNU_RELRO segment, BIND_NOW,
__stack_chk_fail and at least one fortified __*_chk import; macOS -
___stack_chk_fail and a fortified ___*_chk import; Windows - the GUARD_CF DLL
characteristic (plus DYNAMIC_BASE + NX_COMPAT). Each BUILD-INFO.txt records what
was found.

HOW TO REBUILD
--------------------------------------------------------------------------------
  cd vpx-native-tools/linux   && ./build.sh            # all three Linux RIDs
  cd vpx-native-tools/android && ./build.sh            # both Android ABIs
       DEVICE_ARM64=<adb serial> DEVICE_X64=<adb serial> ./build.sh   # + on-device smoke test
  cd vpx-native-tools\windows ; .\build-win-x64.ps1 ; .\build-win-arm64.ps1
  cd vpx-native-tools/macos   && ./build-osx-arm64.sh && ./build-osx-x64.sh
  cd vpx-native-tools         && ./build-host.sh       # dev-box .so for the tests

linux-arm64 and linux-riscv64 run under qemu-user emulation on an x64 machine
and take several times longer than the rest. Never kill a build that is merely
slow.

Every script: copies libvpx/, generated/ and shim/ to scratch (patches applied
there), configures shim/CMakeLists.txt with -DCBV_BUILD_SMOKE_TEST=ON and builds
the two targets codebrix_vpx + codebrix_vpx_smoke, keeps an unstripped twin,
strips, writes LICENSE-Vpx.txt beside the binary, runs THE GATE (architecture,
hardening, exact exports, system-only dependencies, glibc floor / 16 KB
alignment / deployment target as the platform needs, no third_party object,
licence file, and the smoke test against the STAGED file), writes
output/<rid>/BUILD-INFO.txt, and - only when the gate passed - ADOPTS the
result: copies the binary + LICENSE-Vpx.txt into
../src/CodeBrix.VideoEncoding.Vpx/runtimes/<rid>/native/ and the unstripped twin
(or .pdb) into unstripped/<rid>/. ADOPT=0 (bash) / -NoAdopt (PowerShell) skips
that. Then update that RID's block in BUILD-PROVENANCE.txt from BUILD-INFO.txt.

A cross build whose smoke test cannot run (win-arm64 on an x64 machine) is
adopted only with -AdoptCrossBuild; build-win-arm64.ps1's header says how to
finish its gate on an ARM64 Windows device.

THE SMOKE TEST
--------------------------------------------------------------------------------
shim/smoke-test.c loads the library BY PATH (dlopen / LoadLibrary, as .NET does),
resolves all 20 entry points by name and links no libvpx. It encodes and decodes
VP8 and VP9 (4:2:0, 4:2:2, 4:4:4, odd sizes, real time, lossless), checks forced
key frames, the frame-size limit in every way a stream can carry a size, the
refusal of 10/12-bit and 4:4:0 streams, many damaged packets, and every error
path of the contract; the list is at the top of the file. "SMOKE TEST PASSED" +
exit 0. With a second argument it writes its streams as IVF files, for checking
with another decoder.

THE LICENCE FILE (identical on every RID)
--------------------------------------------------------------------------------
  LICENSE-Vpx.txt    licenses/LICENSE-Vpx.txt, written by
                     licenses/compose-license-vpx.sh --write:
                       libvpx/LICENSE (BSD-3-Clause, The WebM Project authors)
                       + libvpx/PATENTS (the additional patent grant)
                       + libvpx/AUTHORS
                       + third_party/x86inc/LICENSE (ISC; compiled into the
                         x86-64 RIDs only, listed everywhere so the file is
                         identical)
  NEVER DROP PATENTS: the patent grant must travel with the binaries.
  The bash scripts run `compose-license-vpx.sh --check` (re-composes, and
  surveys every copyright line in the compiled sources) before copying it; every
  gate compares the copy again. The Windows gate re-composes it in PowerShell.
  .gitattributes here marks libvpx/**, nasm/**, generated/** and the licence
  file -text; the repository-root .gitattributes does the same for the ADOPTED
  copies (src/CodeBrix.VideoEncoding.Vpx/runtimes/**).

FILES
--------------------------------------------------------------------------------
  libvpx/                 unmodified libvpx tree (UPSTREAM.txt)
  nasm/                   unmodified nasm tree - build tool only (UPSTREAM.txt)
  upstream-downloads/     the release tarballs they came from
  generate-config.sh      writes / checks generated/
  generated/<flavour>/    libvpx's configuration, function tables and source list
  shim/                   codebrix_vpx.h (contract), the C sources, CMakeLists.txt,
                          codebrix_vpx.map / .exports (export lists), smoke-test.c
  licenses/               LICENSE-Vpx.txt + its generator / survey
  linux/                  build.sh, container-build.sh, Containerfile.<arch>,
                          pins.env (also read by the Windows and macOS scripts)
  android/                build.sh, layout-check.c (ABI static asserts)
  windows/                build-common.ps1, build-win-x64.ps1, build-win-arm64.ps1
  macos/                  build-common.sh, build-osx-arm64.sh, build-osx-x64.sh
  build-host.sh           the not-shipped dev-box build
  build-nasm.sh           builds nasm/ for the machine it runs on (Linux x64 + host)
  patches/                empty (see its README)
  unstripped/             committed pre-strip twins for crash triage
  output/                 build results, git-ignored (except its README)
  UPSTREAM.txt            what is vendored, from where, how it was verified
  BUILD-PROVENANCE.txt    what was built, when, with what, and the result
