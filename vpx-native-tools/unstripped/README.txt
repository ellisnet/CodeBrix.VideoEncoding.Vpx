================================================================================
vpx-native-tools/unstripped - the durable home for pre-strip binaries
================================================================================

UNLIKE output/, THIS FOLDER IS COMMITTED. It keeps the unstripped mate of every
codebrix_vpx binary that is shipped in the package, so crash dumps of a stripped
release binary can be symbolised after the build machine is gone. Nothing here is
shipped, and nothing here is an input to any build or pack step.

One folder per runtime identifier, mirroring
../../src/CodeBrix.VideoEncoding.Vpx/runtimes/<rid>/native/:

  <rid>/libcodebrix_vpx.so      pre-strip ELF with DWARF, zlib-compressed (-gz)
                                (Linux, Android). gdb, lldb, addr2line, eu-stack
                                and llvm-symbolizer read it directly.
  <rid>/libcodebrix_vpx.dylib   pre-strip Mach-O (macOS; the .dSYM stays in output/)
  <rid>/codebrix_vpx.pdb        the PDB of the shipped DLL (Windows)

The build scripts copy the twin here when they adopt a binary. Refresh
SHA256SUMS after adding one by hand:

    sha256sum */libcodebrix_vpx.so */*.dylib */*.pdb > SHA256SUMS   # (whichever exist)

Verify a twin: its sha256 is the one in that RID's block of
../BUILD-PROVENANCE.txt, and its build-id equals the shipped file's:

    readelf -n <rid>/libcodebrix_vpx.so | grep 'Build ID'
    readelf -n ../../src/CodeBrix.VideoEncoding.Vpx/runtimes/<rid>/native/libcodebrix_vpx.so | grep 'Build ID'

For Windows the link is the PDB's GUID + age: the DLL's CodeView (RSDS) record
names "codebrix_vpx.pdb" with a GUID, and the .pdb carries the same GUID. From a
developer prompt:

    dumpbin /headers ../../src/CodeBrix.VideoEncoding.Vpx/runtimes/<rid>/native/codebrix_vpx.dll | findstr RSDS
