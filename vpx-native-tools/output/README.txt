vpx-native-tools/output/ - build results (NOT committed, except this README)
================================================================================
Every build script writes here, one folder per RID:

  output/<rid>/<library>          the stripped library, exactly as the package ships it
  output/<rid>/LICENSE-Vpx.txt    licenses/LICENSE-Vpx.txt
  output/<rid>/unstripped/        the pre-strip twin (Linux / Android / macOS)
  output/<rid>/BUILD-INFO.txt     toolchain, flags, libvpx configuration, sizes,
                                  sha256, gate results, the smoke test's output
  output/<rid>/smoke-test*        the gate's smoke-test program, built for the
                                  TARGET by the same CMake run; kept so a
                                  cross-built win-arm64 can finish its gate on a
                                  device

  output/host/libcodebrix_vpx.so  a plain build with this machine's own cmake + cc
                                  (../build-host.sh), for running the managed
                                  tests while no linux-x64 native is committed.
                                  NEVER shipped: its glibc floor is whatever the
                                  machine has.
  output/host-tools/bin/nasm      the vendored nasm built for this host
                                  (../build-nasm.sh); used by generate-config.sh,
                                  build-host.sh and android/build.sh (x64). Never
                                  shipped.

See ../README.txt.
