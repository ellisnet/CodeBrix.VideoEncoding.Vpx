vpx-native-tools/patches/
================================================================================
EMPTY ON PURPOSE. libvpx is built exactly as released.

If a change to the libvpx source is ever unavoidable - for example a security
fix that upstream has committed but not released - it goes here as a unified
diff named NNNN-libvpx-<what>.patch, made relative to vpx-native-tools/ (so
paths start with libvpx/). Every build script copies libvpx/, generated/ and
shim/ into a scratch folder and applies every *.patch here with
`patch -p1 --forward --batch` (in name order; `git apply -p1` on Windows) to
THAT copy; a patch that does not apply fails the build. libvpx/ itself is never
edited. Record any patch in UPSTREAM.txt and BUILD-PROVENANCE.txt.
