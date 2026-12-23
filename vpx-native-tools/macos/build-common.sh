#!/usr/bin/env bash
# ==============================================================================================
# build-common.sh - shared machinery for the macOS codebrix_vpx builds (osx-arm64, osx-x64)
# ==============================================================================================
#
# Sourced by build-osx-arm64.sh and build-osx-x64.sh; not meant to be run directly.
#
#   Adapted from CodeBrix.VideoEncoding.Av1's av1-native-tools/macos/build-common.sh, which has built and
#   shipped both macOS slices of that package. The differences: the sources are compiled with the
#   configuration committed in ../generated (no Perl, no configure, no C++), the licence file is
#   LICENSE-Vpx.txt, and the exports are those of codebrix_vpx.h. Every run on a Mac is recorded in
#   ../BUILD-PROVENANCE.txt; if something breaks there, fix it IN THE SCRIPT and record it.
#
#   CBV_TARGET_CPU is passed explicitly (arm64 / x86_64): when cross-building with CMAKE_OSX_ARCHITECTURES,
#   CMAKE_SYSTEM_PROCESSOR is the HOST's, and the wrong configuration would be picked.
#
# Everything it needs is in this repository: ../libvpx (the unmodified libvpx 1.17.0 release tree),
# ../generated (its configuration), ../shim (the codebrix_vpx shim, its CMakeLists.txt and smoke-test.c),
# ../patches (empty), and ../linux/pins.env (the version pins shared by every platform; only its
# platform-neutral keys are used here). Nothing is downloaded. (../nasm is not built here: the Mac's own
# nasm is used.)
#
# Tools: the Xcode Command Line Tools (cc, make, otool, nm, lipo, file, dsymutil, dwarfdump, strip,
# codesign, shasum, xcrun), cmake >= 3.16 and, for osx-x64 only, nasm. No ninja needed (Unix Makefiles).
# ==============================================================================================

set -euo pipefail

trap 'rc=$?; echo "ERROR: the macOS codebrix_vpx build failed (exit $rc) at line $LINENO: $BASH_COMMAND" >&2' ERR

first_line() { sed -n '1p'; }

TOOLS_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"     # vpx-native-tools/
REPO_DIR="$(cd "$TOOLS_DIR/.." && pwd)"
PINS_FILE="$TOOLS_DIR/linux/pins.env"

[ -f "$PINS_FILE" ] || {
    echo "ERROR: $PINS_FILE is missing. It is part of the repository; if it vanished after a" >&2
    echo "       clone, check the root .gitignore's blanket '*.env' rule (see ../.gitignore)." >&2
    exit 1; }
# Platform-neutral keys used: VPX_DIR, VPX_VERSION, NASM_VERSION, REQUIRED_SYMBOLS, LICENSE_VPX_NAME.
# shellcheck source=../linux/pins.env
. "$PINS_FILE"

PATCH_DIR="$TOOLS_DIR/patches"
SMOKE_SRC="$TOOLS_DIR/shim/smoke-test.c"
LIB_NAME="libcodebrix_vpx.dylib"     # the name DllImport("codebrix_vpx") probes on macOS
# shim/CMakeLists.txt sets INSTALL_NAME_DIR @rpath and no VERSION/SOVERSION, so the build gives
# exactly one regular file with this install name. .NET loads the file by path; the id is not
# consulted, but it is checked so a CMake change cannot slip through unnoticed.
EXPECTED_INSTALL_NAME="@rpath/libcodebrix_vpx.dylib"
RUNTIMES_DIR="$REPO_DIR/src/CodeBrix.VideoEncoding.Vpx/runtimes"
UNSTRIPPED_DIR="$TOOLS_DIR/unstripped"

# ----------------------------------------------------------------------------------------------
# Deployment targets - the oldest macOS each slice loads on. The same floors as CodeBrix.Sdl3's
# macOS slices, so every CodeBrix native in an app shares one floor per architecture:
#   osx-arm64 11.0   the first macOS that exists on Apple Silicon
#   osx-x64   10.14
# libvpx uses only libc/libm/pthreads (and sysctl for the CPU count), so there is nothing newer to
# guard; the gate still checks the stamp AND that no -Wunguarded-availability warning appeared.
# ----------------------------------------------------------------------------------------------
MACOS_MIN_ARM64="11.0"
MACOS_MIN_X64="10.14"

GATE_FAILED=0
UNRUN_ONLY=1        # stays 1 while every failure so far is an "unrun" one (see gate_unrun)
gate_pass()  { echo "  [ok] $1"; }
gate_fail()  { echo "  [FAIL] $1"; GATE_FAILED=1; UNRUN_ONLY=0; }
gate_unrun() { echo "  [FAIL] $1"; GATE_FAILED=1; }

require_tool() {
    local tool="$1" hint="$2"
    command -v "$tool" > /dev/null 2>&1 || {
        echo "ERROR: $tool is not on PATH." >&2
        echo >&2
        echo "$hint" >&2
        echo >&2
        echo "This script installs nothing. See ../README.txt." >&2
        exit 1; }
}

check_common_prerequisites() {
    require_tool cc      'Install the Xcode Command Line Tools:   xcode-select --install'
    require_tool make    'Install the Xcode Command Line Tools:   xcode-select --install'
    require_tool cmake   'Install it with Homebrew:   brew install cmake   (>= 3.16)'
    for t in otool nm lipo file dsymutil dwarfdump strip codesign shasum xcrun; do
        require_tool "$t" 'Part of the Xcode Command Line Tools:   xcode-select --install'
    done
    for f in "$TOOLS_DIR/$VPX_DIR/vp9/vp9_cx_iface.c" "$TOOLS_DIR/$VPX_DIR/vpx/vpx_codec.h" \
             "$TOOLS_DIR/$VPX_DIR/LICENSE" "$TOOLS_DIR/$VPX_DIR/PATENTS" \
             "$TOOLS_DIR/generated/x86_64-gcc/sources.txt" "$TOOLS_DIR/generated/arm64-gcc/sources.txt" \
             "$TOOLS_DIR/shim/CMakeLists.txt" "$TOOLS_DIR/shim/codebrix_vpx_encoder.c" "$TOOLS_DIR/shim/codebrix_vpx_decoder.c" "$TOOLS_DIR/shim/vp9_current_size.c" "$TOOLS_DIR/shim/codebrix_vpx.exports" "$SMOKE_SRC" \
             "$TOOLS_DIR/licenses/LICENSE-Vpx.txt" "$TOOLS_DIR/licenses/compose-license-vpx.sh"; do
        [ -f "$f" ] || {
            echo "ERROR: $f is missing. It is part of the repository and is not downloaded -" >&2
            echo "       restore it from git." >&2
            exit 1; }
    done
}

# ----------------------------------------------------------------------------------------------
# libvpx/ generated/ shim/ are copied to scratch and built there; the vendored tree is never written.
# ----------------------------------------------------------------------------------------------
copy_source_to_scratch() {
    local scratch="$1"
    rm -rf "$scratch"
    mkdir -p "$scratch"
    cp -a "$TOOLS_DIR/$VPX_DIR" "$scratch/libvpx"
    cp -a "$TOOLS_DIR/generated" "$scratch/generated"
    cp -a "$TOOLS_DIR/shim" "$scratch/shim"
    echo "  copied libvpx/ generated/ shim/ -> $scratch"

    PATCHES_APPLIED="none"
    if [ -d "$PATCH_DIR" ] && ls "$PATCH_DIR"/*.patch > /dev/null 2>&1; then
        PATCHES_APPLIED=""
        for p in "$PATCH_DIR"/*.patch; do
            echo "  applying $(basename "$p")"
            ( cd "$scratch" && patch -p1 --forward --batch < "$p" ) \
                || { echo "ERROR: patch $(basename "$p") did not apply. Patches are never applied best-effort." >&2; exit 1; }
            PATCHES_APPLIED="$PATCHES_APPLIED $(basename "$p")"
        done
        PATCHES_APPLIED="${PATCHES_APPLIED# }"
    fi
    echo "  patches applied: $PATCHES_APPLIED"
}

# ----------------------------------------------------------------------------------------------
# Configure + build.   $1 scratch   $2 build dir   $3 arch (arm64 | x86_64)   $4 deployment target
# -g so dsymutil has DWARF to collect (the shipped file is stripped afterwards); the prefix map
# keeps the scratch path out of the debug info. CBV_BUILD_SMOKE_TEST=ON: the same CMake also
# builds codebrix_vpx_smoke (the gate's program) for the same architecture and deployment target.
# CBV_TARGET_CPU = the slice's architecture (see the header). For x86_64 the shim's CMakeLists
# requires nasm on PATH and pins it as libvpx's assembler (Mach-O macho64 objects).
# ----------------------------------------------------------------------------------------------
build_lib() {
    local scratch="$1" build="$2" arch="$3" minos="$4"
    rm -rf "$build"
    mkdir -p "$build"
    export MACOSX_DEPLOYMENT_TARGET="$minos"
    local cflags="-g -ffile-prefix-map=$scratch=vpx-native-tools -ffile-prefix-map=$build=build"

    CMAKE_COMMAND_LINE="cmake -S <scratch>/shim -B <build> -G \"Unix Makefiles\" -DCMAKE_BUILD_TYPE=Release -DCBV_BUILD_SMOKE_TEST=ON -DCBV_TARGET_CPU=$arch -DCMAKE_OSX_ARCHITECTURES=$arch -DCMAKE_OSX_DEPLOYMENT_TARGET=$minos -DCMAKE_C_FLAGS=\"-g -ffile-prefix-map=...\""
    echo "  $CMAKE_COMMAND_LINE"
    cmake -S "$scratch/shim" -B "$build" -G "Unix Makefiles" \
        -DCMAKE_BUILD_TYPE=Release \
        -DCBV_BUILD_SMOKE_TEST=ON \
        -DCBV_TARGET_CPU="$arch" \
        -DCMAKE_OSX_ARCHITECTURES="$arch" \
        -DCMAKE_OSX_DEPLOYMENT_TARGET="$minos" \
        -DCMAKE_C_FLAGS="$cflags" \
        > "$build/configure.log" 2>&1 \
        || { echo "ERROR: cmake configure failed - see $build/configure.log" >&2; tail -30 "$build/configure.log" >&2; exit 1; }
    grep -E 'CMake Warning|CMake Error' "$build/configure.log" | sed 's/^/  /' || true

    echo "  building (log: $build/build.log) ..."
    cmake --build "$build" -j "$(sysctl -n hw.ncpu)" --target codebrix_vpx codebrix_vpx_smoke -- VERBOSE=1 > "$build/build.log" 2>&1 \
        || { echo "ERROR: build failed - see $build/build.log" >&2; grep -E -B2 -A8 'error:' "$build/build.log" | sed -n '1,60p' >&2; exit 1; }
    SHIM_WARNINGS="$(grep 'warning:' "$build/build.log" | grep -c -E 'codebrix_vpx_(encoder|decoder)\.c|vp9_current_size\.c|smoke-test\.c' || true)"
    ALL_WARNINGS="$(grep -c 'warning:' "$build/build.log" || true)"
    FLAVOUR="$(sed -n 's|.*libvpx configuration: generated/||p' "$build/configure.log" | first_line)"
    VPX_CONFIG_LINE="$(grep -E '^#define (VPX_ARCH_[A-Z0-9_]+|HAVE_[A-Z0-9_]+|CONFIG_(RUNTIME_CPU_DETECT|MULTITHREAD|VP9_HIGHBITDEPTH|VP[89]_ENCODER|VP[89]_DECODER|LIBYUV|WEBM_IO|PIC|SIZE_LIMIT)|DECODE_(WIDTH|HEIGHT)_LIMIT) ' "$scratch/generated/$FLAVOUR/vpx_config.h" \
        | awk '$3 != "0" || $2 ~ /^CONFIG_/ {print $2"="$3}' | tr '\n' ' ' | sed 's/ *$//' || true)"
    # What was compiled must be exactly generated/<flavour>/sources.txt (+ vpx_config.c); none of it is third_party.
    OBJECTS="$(find "$build/CMakeFiles/vpx.dir" -name '*.o' | grep -c . || true)"
    LISTED="$(grep -c . "$scratch/generated/$FLAVOUR/sources.txt")"
    ASM_USED="$(cat "$build"/CMakeFiles/*/CMakeASM_NASMCompiler.cmake 2>/dev/null | sed -n 's/^set(CMAKE_ASM_NASM_COMPILER "\(.*\)")$/\1/p' | sed -n '1p' || true)"
    THIRD_PARTY="$(find "$build" -name '*.o' -path '*third_party*' | grep -c . || true)"
    echo "  built; warnings: shim + smoke test $SHIM_WARNINGS, total incl. libvpx $ALL_WARNINGS"
    echo "  libvpx configuration: generated/$FLAVOUR: $VPX_CONFIG_LINE"
    echo "  libvpx objects: $OBJECTS (listed: $LISTED + vpx_config.c); from third_party: $THIRD_PARTY"
    echo "  assembler: ${ASM_USED:-none}"

    UNGUARDED_AVAILABILITY_WARNINGS="$(grep -c -E 'Wunguarded-availability' "$build/build.log" || true)"
    echo "  -Wunguarded-availability warnings in the build log: $UNGUARDED_AVAILABILITY_WARNINGS"
}

# ----------------------------------------------------------------------------------------------
# Collect: unstripped copy, dSYM, strip, sign, licences.   $1 build dir   $2 output dir
# Order matters: strip, THEN codesign (stripping invalidates a signature).
# ----------------------------------------------------------------------------------------------
collect_dylib() {
    local build="$1" out="$2"
    [ -f "$build/$LIB_NAME" ] && [ ! -L "$build/$LIB_NAME" ] || {
        echo "ERROR: $build/$LIB_NAME was not produced as a regular file." >&2; ls -l "$build"/*.dylib >&2 || true; exit 1; }

    rm -rf "$out"
    mkdir -p "$out/unstripped"
    cp "$build/$LIB_NAME" "$out/unstripped/$LIB_NAME"
    cp "$build/$LIB_NAME" "$out/$LIB_NAME"
    chmod 0755 "$out/$LIB_NAME" "$out/unstripped/$LIB_NAME"
    SIZE_UNSTRIPPED="$(stat -f %z "$out/unstripped/$LIB_NAME")"

    dsymutil "$out/unstripped/$LIB_NAME" -o "$out/$LIB_NAME.dSYM" || \
        echo "  [warn] dsymutil failed; crash reports from this build will be harder to read."

    strip -x "$out/$LIB_NAME"
    codesign --force --sign - "$out/$LIB_NAME"
    SIZE_STRIPPED="$(stat -f %z "$out/$LIB_NAME")"     # after signing: the shipped size

    bash "$TOOLS_DIR/licenses/compose-license-vpx.sh" --check
    cp "$TOOLS_DIR/licenses/$LICENSE_VPX_NAME" "$out/$LICENSE_VPX_NAME"
    echo "  unstripped: $SIZE_UNSTRIPPED bytes -> stripped + signed: $SIZE_STRIPPED bytes"
    echo "  $LICENSE_VPX_NAME = licenses/LICENSE-Vpx.txt (libvpx LICENSE + PATENTS + AUTHORS + x86inc)"
}

# The smoke test, built by the same CMake run for the TARGET architecture at the same deployment
# target (codebrix_vpx_smoke: shim/smoke-test.c; it links no libvpx).
build_smoke_test() {
    local gate="$1" build="$2"
    mkdir -p "$gate"
    [ -f "$build/codebrix_vpx_smoke" ] || { echo "ERROR: $build/codebrix_vpx_smoke was not built - see $build/build.log" >&2; exit 1; }
    cp "$build/codebrix_vpx_smoke" "$gate/smoke-test"
    echo "  $gate/smoke-test ($(lipo -archs "$gate/smoke-test" 2>/dev/null || echo "arch unknown"))"
}

# ----------------------------------------------------------------------------------------------
# THE GATE.   $1 staged dylib   $2 arch   $3 minimum macOS   $4 gate dir   $5 can run (yes|no)
# ----------------------------------------------------------------------------------------------
verify_dylib() {
    local dylib="$1" want_arch="$2" want_minos="$3" gate="$4" can_run="$5"
    SMOKE_OUTPUT="  not run"

    # 1. Architecture, two ways; must be THIN (one file per RID, never universal).
    local file_out lipo_out
    file_out="$(file -b "$dylib")"
    case "$file_out" in
        *"Mach-O 64-bit"*"$want_arch"*) gate_pass "file: $file_out" ;;
        *)                              gate_fail "architecture mismatch: expected a $want_arch Mach-O, file says: $file_out" ;;
    esac
    lipo_out="$(lipo -info "$dylib" 2>&1)"
    case "$lipo_out" in
        *"Non-fat file"*"is architecture: $want_arch"*) gate_pass "lipo: thin, $want_arch" ;;
        *)                                              gate_fail "lipo -info: '$lipo_out' (expected a non-fat $want_arch file)" ;;
    esac

    # 2. Exports: EXACTLY the 20 functions of codebrix_vpx.h; every libvpx symbol hidden.
    local expected actual missing extra
    expected="$(printf '%s\n' $REQUIRED_SYMBOLS | LC_ALL=C sort -u)"
    actual="$(nm -gU "$dylib" | awk '{print $NF}' | sed 's/^_//' | LC_ALL=C sort -u)"
    missing="$(LC_ALL=C comm -23 <(printf '%s\n' "$expected") <(printf '%s\n' "$actual") | tr '\n' ' ')"
    extra="$(LC_ALL=C comm -13 <(printf '%s\n' "$expected") <(printf '%s\n' "$actual") | tr '\n' ' ')"
    [ -z "${missing// /}" ] || gate_fail "missing exports: $missing"
    [ -z "${extra// /}" ]   || gate_fail "unexpected exports (libvpx must stay hidden): $(printf '%s' "$extra" | cut -c1-300)"
    if [ -z "${missing// /}" ] && [ -z "${extra// /}" ]; then
        gate_pass "exports are exactly the $(printf '%s\n' "$expected" | grep -c .) codebrix_vpx_* functions"
    fi

    # 3. Install name.
    local install_name
    install_name="$(otool -D "$dylib" | sed -n '2p')"
    if [ "$install_name" = "$EXPECTED_INSTALL_NAME" ]; then gate_pass "install name: $install_name"
    else gate_fail "install name is '$install_name', expected $EXPECTED_INSTALL_NAME"; fi

    # 4. Dependencies: system libraries only (libSystem). Nothing from /usr/local or /opt (Homebrew).
    local deps bad=""
    deps="$(otool -L "$dylib" | tail -n +2 | awk '{print $1}' | grep -v -x "$EXPECTED_INSTALL_NAME" || true)"
    for d in $deps; do
        case "$d" in
            /usr/lib/*|/System/Library/Frameworks/*) ;;
            *) bad="$bad $d" ;;
        esac
    done
    if [ -n "$bad" ]; then gate_fail "non-system dynamic dependencies:$bad"
    else gate_pass "dependencies are system-only: $(printf '%s ' $deps)"; fi

    # 5. No LC_RPATH.
    if otool -l "$dylib" | grep -q 'cmd LC_RPATH'; then gate_fail "the dylib carries an LC_RPATH"
    else gate_pass "no LC_RPATH"; fi

    # 5b. Hardening (../shim/CMakeLists.txt, "Hardening"): -fstack-protector-strong and
    #     -D_FORTIFY_SOURCE=2 on every C object - CHECKED through the imports they cause. Mach-O has no
    #     RELRO / BIND_NOW to check (see the CMakeLists).
    local undefined fortified
    undefined="$(nm -u "$dylib" | awk '{print $NF}' | LC_ALL=C sort -u)"
    if printf '%s\n' "$undefined" | grep -x '___stack_chk_fail' > /dev/null; then gate_pass "___stack_chk_fail imported (stack protector)"
    else gate_fail "___stack_chk_fail is not imported - -fstack-protector-strong did not take"; fi
    fortified="$(printf '%s\n' "$undefined" | grep -E '^___[a-z0-9_]+_chk$' | grep -vx '___stack_chk_fail' | tr '\n' ' ' | sed 's/ *$//' || true)"
    if [ -n "$fortified" ]; then gate_pass "fortified libc calls imported (_FORTIFY_SOURCE=2): $fortified"
    else gate_fail "no fortified ___*_chk import - -D_FORTIFY_SOURCE=2 did not take"; fi
    HARDENING_RECORD="___stack_chk_fail; fortified: $fortified (Mach-O: no RELRO / BIND_NOW)"

    # 6. Deployment target - CHECKED, not merely reported.
    local minos
    minos="$(otool -l "$dylib" | awk '/LC_BUILD_VERSION/{f=1} f && /minos/{print $2; exit}')"
    if [ -z "$minos" ]; then
        minos="$(otool -l "$dylib" | awk '/LC_VERSION_MIN_MACOSX/{f=1} f && /version/{print $2; exit}')"
    fi
    if [ "$minos" = "$want_minos" ]; then gate_pass "minimum macOS: $minos"
    else gate_fail "minimum macOS is '$minos', expected $want_minos - a build on a newer Mac must not silently raise the floor"; fi
    MINOS_FOUND="$minos"

    # 7. ...and the stamp is a real floor.
    if [ "${UNGUARDED_AVAILABILITY_WARNINGS:-0}" -eq 0 ]; then gate_pass "no -Wunguarded-availability warnings in the build log"
    else gate_fail "$UNGUARDED_AVAILABILITY_WARNINGS -Wunguarded-availability warning lines in build.log - the $want_minos floor is not real"; fi
    WEAK_IMPORTS="$(nm -m "$dylib" | grep -c 'weak external' || true)"
    echo "  [info] weak imports: $WEAK_IMPORTS"

    # 8. Code signature, valid after strip.
    if codesign -v "$dylib" > /dev/null 2>&1; then gate_pass "code signature valid (ad-hoc)"
    else gate_fail "codesign -v fails - Apple Silicon refuses an unsigned or broken-signature arm64 dylib"; fi

    # 9. Licence file exact, exactly the listed libvpx files compiled, x86_64 assembled by nasm.
    local outdir; outdir="$(dirname "$dylib")"
    if cmp -s "$outdir/$LICENSE_VPX_NAME" <(bash "$TOOLS_DIR/licenses/compose-license-vpx.sh"); then
        gate_pass "$LICENSE_VPX_NAME is exact (licenses/compose-license-vpx.sh)"
    else
        gate_fail "$LICENSE_VPX_NAME differs from licenses/compose-license-vpx.sh output"
    fi
    if [ "$OBJECTS" = "$((LISTED + 1))" ] && [ "$THIRD_PARTY" = 0 ]; then gate_pass "compiled exactly the $LISTED listed libvpx files, none from third_party"
    else gate_fail "libvpx objects: $OBJECTS, expected $((LISTED + 1)); from third_party: $THIRD_PARTY - review ../licenses/compose-license-vpx.sh"; fi
    if [ "$want_arch" = "x86_64" ]; then
        case "$ASM_USED" in
            */nasm) gate_pass "libvpx's x86-64 assembly built with nasm ($ASM_USED)" ;;
            *)      gate_fail "libvpx's assembler is '$ASM_USED', not nasm" ;;
        esac
    fi

    if [ "$can_run" != "yes" ]; then
        gate_unrun "smoke test NOT RUN - this machine cannot execute $want_arch code. Reported as a failure on purpose: an unrun check is not a passed check."
        return
    fi

    # 10. dlopen smoke test against the STAGED file, copied beside the program and passed by full
    #     path, so the shipped bytes are what loads.
    echo "  --- dlopen smoke test ---"
    cp "$dylib" "$gate/$LIB_NAME"
    local rc=0
    SMOKE_OUTPUT="$("$gate/smoke-test" "$gate/$LIB_NAME" 2>&1)" || rc=$?
    SMOKE_OUTPUT="$(printf '%s\n' "$SMOKE_OUTPUT" | grep -v '^ok:' || true)"     # the "ok:" lines
    printf '%s\n' "$SMOKE_OUTPUT" | sed 's/^/    /'
    if [ "$rc" -eq 0 ]; then gate_pass "smoke test ($(printf '%s\n' "$SMOKE_OUTPUT" | grep -E '^SMOKE TEST' | first_line))"
    else gate_fail "smoke test exited $rc"; fi
}

# ----------------------------------------------------------------------------------------------
# THE WHOLE BUILD, for one RID.
#   $1 RID   $2 arch (arm64 | x86_64)   $3 deployment target   $4 can run (yes | no)
#   $5 route text   $6 script name
# Exit code: 0 = every check ran and passed (and, unless ADOPT=0, the result was adopted);
#            1 = a check failed OR could not run (nothing adopted).
# ----------------------------------------------------------------------------------------------
run_macos_build() {
    RID="$1"; local arch="$2" minos="$3" can_run="$4" route="$5" script_name="$6"
    local out="$TOOLS_DIR/output/$RID"
    local scratch="/tmp/codebrix-vpx-src-$RID"
    local build="/tmp/codebrix-vpx-build-$RID"
    local gate="/tmp/codebrix-vpx-gate-$RID"
    local started_at start_seconds="$SECONDS"
    started_at="$(date -u '+%Y-%m-%d %H:%M:%S UTC')"

    echo "=============================================================================="
    echo " codebrix_vpx (libvpx $VPX_VERSION) - $RID"
    echo "=============================================================================="
    echo " started : $started_at"
    echo " host    : $(uname -m), macOS $(sw_vers -productVersion 2>/dev/null || echo unknown)"
    echo " route   : $route"
    echo " source  : $TOOLS_DIR/{libvpx,generated,shim}  (vendored - nothing is downloaded)"
    echo

    echo "--- prerequisites ---"
    check_common_prerequisites
    local cc_version sdk_version
    cc_version="$(cc --version | first_line)"
    sdk_version="$(xcrun --show-sdk-version 2>/dev/null || echo unknown)"
    echo "  cc       : $cc_version"
    echo "  SDK      : macOS $sdk_version"
    echo "  cmake    : $(cmake --version | first_line)"
    NASM_ACTUAL="not needed (no x86 assembly for $arch)"
    if [ "$arch" = "x86_64" ]; then
        require_tool nasm "libvpx's x86-64 assembly needs nasm (the Linux/Android builds use $NASM_VERSION; any 2.14+ works). Install it with Homebrew:   brew install nasm"
        NASM_ACTUAL="$(nasm -v | first_line)  [$(command -v nasm)]"
    fi
    echo "  nasm     : $NASM_ACTUAL"
    echo "  min macOS: $minos"
    if [ "$can_run" = "yes" ]; then
        echo "  execute  : $arch code runs on this machine - the full gate will be applied"
    else
        echo "  execute  : NOT AVAILABLE for $arch on this machine. The build and the static checks run;"
        echo "             the smoke test cannot, and is reported as a FAILURE."
    fi
    echo

    echo "--- source ---"
    copy_source_to_scratch "$scratch"
    echo

    echo "--- building ---"
    build_lib "$scratch" "$build" "$arch" "$minos"
    echo

    echo "--- smoke test program ---"
    rm -rf "$gate"
    build_smoke_test "$gate" "$build"
    echo

    echo "--- collecting ---"
    collect_dylib "$build" "$out"
    echo

    echo "--- verifying ---"
    verify_dylib "$out/$LIB_NAME" "$arch" "$minos" "$gate" "$can_run"

    if [ "$GATE_FAILED" -ne 0 ] && [ "$UNRUN_ONLY" -ne 1 ]; then
        echo
        echo "VERIFICATION FAILED for $RID - see above. $out is left for inspection, but this build"
        echo "must not be adopted into the package."
        exit 1
    fi
    local gate_status
    if [ "$GATE_FAILED" -eq 0 ]; then gate_status="COMPLETE - every check ran and passed"
    else gate_status="INCOMPLETE - every check that could run passed; the smoke test is UNRUN ($arch cannot execute here)."; fi
    echo

    # --- record ---------------------------------------------------------------------------------
    local sha sha_unstripped uuid uuid_unstripped elapsed
    sha="$(shasum -a 256 "$out/$LIB_NAME" | cut -d' ' -f1)"
    sha_unstripped="$(shasum -a 256 "$out/unstripped/$LIB_NAME" | cut -d' ' -f1)"
    uuid="$(dwarfdump --uuid "$out/$LIB_NAME" 2>/dev/null | awk '{print $2}' | first_line)"
    uuid_unstripped="$(dwarfdump --uuid "$out/unstripped/$LIB_NAME" 2>/dev/null | awk '{print $2}' | first_line)"
    if [ -z "$uuid" ] || [ "$uuid" != "$uuid_unstripped" ]; then
        echo "  [FAIL] LC_UUID '$uuid' (stripped) != '$uuid_unstripped' (unstripped)"
        exit 1
    fi
    ( cd "$out" && shasum -a 256 "$LIB_NAME" "unstripped/$LIB_NAME" "$LICENSE_VPX_NAME" > SHA256SUMS.txt )
    cp "$build/build.log" "$out/build.log" 2>/dev/null || true
    elapsed=$(( SECONDS - start_seconds ))

    cat > "$out/BUILD-INFO.txt" <<INFO
codebrix_vpx native library - build information
==============================================================================
RID              : $RID
Gate status      : $gate_status
Built            : $started_at
Build duration   : ${elapsed}s
Built by         : vpx-native-tools/macos/$script_name  ($route)

Build machine
------------------------------------------------------------------------------
macOS            : $(sw_vers -productVersion 2>/dev/null || echo unknown) ($(uname -m))
Compiler         : $cc_version
SDK              : macOS $sdk_version
cmake            : $(cmake --version | first_line)
make             : $(make --version 2>/dev/null | first_line)
$arch execution : $can_run
nasm             : $NASM_ACTUAL

Source (vendored in-repo; nothing fetched at build time)
------------------------------------------------------------------------------
libvpx           : $VPX_VERSION (libvpx/)
Shim             : shim/codebrix_vpx.h + codebrix_vpx_encoder.c, codebrix_vpx_decoder.c, vp9_current_size.c (API version 1)
Patches applied  : $PATCHES_APPLIED

Configuration
------------------------------------------------------------------------------
cmake            : $CMAKE_COMMAND_LINE
Deployment target: $minos (MACOSX_DEPLOYMENT_TARGET and CMAKE_OSX_DEPLOYMENT_TARGET; checked: $MINOS_FOUND)
Unguarded-availability warnings: $UNGUARDED_AVAILABILITY_WARNINGS
Weak imports     : $WEAK_IMPORTS
Hardening        : shim/CMakeLists.txt adds -fstack-protector-strong -U_FORTIFY_SOURCE -D_FORTIFY_SOURCE=2
                   (libvpx included); gate: ${HARDENING_RECORD:-not checked}
libvpx config    : generated/$FLAVOUR: $VPX_CONFIG_LINE
assembler        : ${ASM_USED:-none}
libvpx objects   : $OBJECTS (= sources.txt + vpx_config.c); third_party: $THIRD_PARTY
Build warnings   : shim + smoke test $SHIM_WARNINGS; total incl. libvpx (its own warning set) $ALL_WARNINGS

Result
------------------------------------------------------------------------------
File             : $LIB_NAME
Install name     : $(otool -D "$out/$LIB_NAME" | sed -n '2p')
Size (stripped)  : $SIZE_STRIPPED bytes (after signing - the shipped size)
Size (unstripped): $SIZE_UNSTRIPPED bytes -> unstripped/$LIB_NAME
SHA256           : $sha
SHA256 unstripped: $sha_unstripped
LC_UUID          : $uuid  (unstripped: $uuid_unstripped)
Debug symbols    : $LIB_NAME.dSYM (not shipped)
Signature        : ad-hoc (codesign --sign -), applied after strip
Dependencies     : $(otool -L "$out/$LIB_NAME" | tail -n +2 | awk '{print $1}' | grep -v -x "$EXPECTED_INSTALL_NAME" | tr '\n' ' ')
Licence beside   : $LICENSE_VPX_NAME (libvpx BSD-3-Clause + its patent grant + AUTHORS + x86inc ISC)

Smoke test ($([ "$can_run" = "yes" ] && echo 'ran on this machine' || echo 'NOT RUN'))
------------------------------------------------------------------------------
$(printf '%s\n' "$SMOKE_OUTPUT" | sed 's/^/  /')
INFO

    echo "--- done ---"
    echo "  $out/$LIB_NAME"
    echo "  sha256 $sha"
    echo "  LC_UUID $uuid"
    echo "  ${elapsed}s"
    echo
    if [ "$GATE_FAILED" -ne 0 ]; then
        echo "GATE INCOMPLETE: this dylib has NOT been executed and was NOT adopted. Re-run the script"
        echo "for $RID on a Mac that runs $arch code (native, or x86_64 under Rosetta 2)."
        exit 1
    fi

    # --- adopt -------------------------------------------------------------------------------------
    if [ "${ADOPT:-1}" = "0" ]; then
        echo "ADOPT=0: not copied into the package. Result stays in output/$RID."
    else
        local dest="$RUNTIMES_DIR/$RID/native"
        mkdir -p "$dest" "$UNSTRIPPED_DIR/$RID"
        cp "$out/$LIB_NAME" "$out/$LICENSE_VPX_NAME" "$dest/"
        cp "$out/unstripped/$LIB_NAME" "$UNSTRIPPED_DIR/$RID/$LIB_NAME"
        echo "adopted -> src/CodeBrix.VideoEncoding.Vpx/runtimes/$RID/native/ ($LIB_NAME + $LICENSE_VPX_NAME)"
        echo "        -> vpx-native-tools/unstripped/$RID/$LIB_NAME"
    fi
    echo "Record the build in ../BUILD-PROVENANCE.txt (replace the block for $RID) from"
    echo "output/$RID/BUILD-INFO.txt, then commit the adopted files."
}
