================================================================================
EXTRAS-README: CodeBrix.VideoEncoding.Vpx
Samples, tools and other content in this repository that is not part of a NuGet
package
================================================================================

This repository ships no sample applications. Exactly one project is packable -
src/CodeBrix.VideoEncoding.Vpx - and everything else listed below exists only to
build, test or document it. None of it is included in the
CodeBrix.VideoEncoding.Vpx.BsdLicenseForever package (the package carries only
the native BINARIES that vpx-native-tools produces, under
runtimes/<rid>/native/).

For runnable, compilable usage of the library, read the test project: the
"WORKING EXAMPLES ON GITHUB" section of AGENT-README.txt maps each feature area
to the test file that exercises it.


VPX-NATIVE-TOOLS
================
    vpx-native-tools/

Everything needed to build the native codebrix_vpx library for every runtime
identifier, from this repository alone:
  - libvpx/: the vendored, unmodified libvpx release source tree
    (upstream-downloads/ holds the release tarball; UPSTREAM.txt records its
    identity and hash);
  - nasm/: the vendored assembler source, built and used at BUILD TIME only for
    the x86-64 assembly; nothing from it is shipped;
  - generated/: libvpx's configuration for each kind of platform, written by
    generate-config.sh, so that no platform build has to run libvpx's own
    configure script;
  - shim/: codebrix_vpx.h (the fixed-ABI contract with the managed assembly),
    the C shim, the CMake build that links it with libvpx into one shared
    library, and the smoke test;
  - licenses/: the generator that composes LICENSE-Vpx.txt (identical for every
    RID);
  - the per-platform build scripts (Linux manylinux containers, Android NDK,
    Windows, macOS);
  - BUILD-PROVENANCE.txt: one record per RID.

Start with vpx-native-tools/README.txt. MAINTAINER-README.txt (NATIVE LIBRARIES)
has the build matrix: which machine builds which RID.


TEST PROJECT
============
    tests/CodeBrix.VideoEncoding.Vpx.Tests/

The only non-package project in the solution. xUnit v3; run it as described in
MAINTAINER-README.txt (TESTING). It has no media files: every picture is
generated (TestPicture.cs), encoded, decoded and compared with the original, and
the VP9 streams this package's encoder cannot make are written bit by bit
(Vp9HeaderBuilder.cs).
