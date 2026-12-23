#!/usr/bin/env bash
# ==============================================================================================
# generate-config.sh - writes generated/: libvpx's configuration, one folder per FLAVOUR
# ==============================================================================================
#
#   ./generate-config.sh            (re)write generated/<flavour>/ for all six flavours
#   ./generate-config.sh --check    regenerate into a scratch folder and compare; exit 1 on ANY
#                                   difference. linux/build.sh and build-host.sh run this first.
#
# WHY THIS EXISTS. libvpx has no CMake build: its own build is a bash `configure` plus GNU make,
# which on Windows would mean installing MSYS2, and on macOS would build with whatever is found
# there. Instead libvpx's OWN configure and rtcd.pl run HERE, on Linux, once per flavour; what they
# generate is COMMITTED; and shim/CMakeLists.txt compiles exactly the listed sources with exactly these
# files on all nine RIDs. No platform build runs configure, perl or make.
#
# A flavour is one combination of CPU family, SIMD set and compiler family:
#
#   flavour          used by                       SIMD (all chosen at run time)
#   x86_64-gcc       linux-x64, android-x64,       MMX ... AVX2, AVX-512
#                    osx-x64
#   x86_64-msvc      win-x64                       MMX ... AVX2, AVX-512
#   arm64-gcc-sve    linux-arm64, android-arm64    NEON, dot product, i8mm, SVE, SVE2
#   arm64-gcc        osx-arm64                     NEON, dot product, i8mm (Apple CPUs have no SVE)
#   arm64-msvc       win-arm64                     NEON, dot product, i8mm
#   generic-gcc      linux-riscv64                 none - plain C (libvpx has no RISC-V code)
#
# The RIDs that share a flavour are configured SEPARATELY and compared, every time: libvpx generates
# identical files for them except the recorded configure line in vpx_config.c (the committed copy is the
# first RID's).
#
# Files per flavour: vpx_config.h, vpx_config.c, vpx_config.asm, vpx_version.h, vp8_rtcd.h, vp9_rtcd.h,
# vpx_dsp_rtcd.h, vpx_scale_rtcd.h, and sources.txt (every .c and .asm file to compile, relative to
# libvpx/; made from libvpx's own libvpx_srcs.txt).
#
# DETERMINISM. --enable-external-build makes configure skip every compiler probe: the output depends on
# the vendored tree and the flags below only. (Verified by generating with CC=false.) Two exceptions
# are covered: libvpx's configure wants an assembler on PATH for x86 targets (the vendored nasm is built
# first, build-nasm.sh), and version.sh would ask git for a revision (GIT_DIR is pointed at nothing, so the
# version comes from libvpx/CHANGELOG).
#
# Needs bash, make, perl, cc (for nasm). Reads only this repository; installs nothing; no network.
# RUN IT AGAIN after every libvpx upgrade, and review the diff of generated/.
# ==============================================================================================
set -euo pipefail

TOOLS_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
VPX_DIR="$TOOLS_DIR/libvpx"
SCRATCH="$(mktemp -d)"          # its own folder, so that builds may run side by side
trap 'rm -rf -- "$SCRATCH"' EXIT
FILES="vpx_config.h vpx_config.c vpx_config.asm vpx_version.h vp8_rtcd.h vp9_rtcd.h vpx_dsp_rtcd.h vpx_scale_rtcd.h sources.txt"

MODE="${1:---write}"
case "$MODE" in --write|--check) ;; *) echo "usage: $0 [--check]" >&2; exit 2 ;; esac

for t in make perl; do
    command -v "$t" > /dev/null 2>&1 || { echo "ERROR: $t is not installed (this script installs nothing)." >&2; exit 1; }
done
bash "$TOOLS_DIR/build-nasm.sh" "$TOOLS_DIR/output/host-tools/bin"
export PATH="$TOOLS_DIR/output/host-tools/bin:$PATH"

# What every flavour is built with. In words: the VP8 and VP9 encoders and decoders, 8 bits per sample only;
# no command-line tools, tests, libwebm or libyuv; no post-processing filters (a decoder must return the
# pictures the bitstream defines); all quality modes, not only real time; position-independent code; SIMD
# chosen at run time; and no picture above 16384 x 16384, which bounds what a hostile stream can make the
# decoder allocate (shim/codebrix_vpx_decoder.c has the tighter, per-decoder limit).
COMMON=(--enable-external-build --enable-vp8 --enable-vp9 --disable-vp9-highbitdepth
        --disable-examples --disable-tools --disable-docs --disable-unit-tests --disable-webm-io --disable-libyuv
        --disable-postproc --disable-vp9-postproc --disable-realtime-only
        --enable-static --disable-shared --enable-pic --enable-runtime-cpu-detect
        --disable-dependency-tracking --size-limit=16384x16384)
NEON=(--enable-neon --enable-neon-dotprod --enable-neon-i8mm)

# generate <rid> <libvpx target> [extra configure flags]  ->  $SCRATCH/<rid>/
generate() {
    local rid="$1" target="$2" dir="$SCRATCH/$1"; shift 2
    mkdir -p "$dir"
    (
        cd "$dir"
        export GIT_DIR=/nonexistent GIT_CEILING_DIRECTORIES=/
        env -u CC -u CXX -u LD -u AR -u AS -u CFLAGS -u CXXFLAGS -u LDFLAGS \
            bash "$VPX_DIR/configure" --target="$target" "${COMMON[@]}" "$@" > configure.txt 2>&1 \
            || { echo "ERROR: libvpx configure failed for $rid:" >&2; tail -20 configure.txt >&2; exit 1; }
        { make -s libvpx_srcs.txt target=libs
          make -s vpx_config.asm vp8_rtcd.h vp9_rtcd.h vpx_dsp_rtcd.h vpx_scale_rtcd.h vpx_version.h target=libs
        } > make.txt 2>&1 || { echo "ERROR: generating the headers failed for $rid:" >&2; tail -20 make.txt >&2; exit 1; }
        # Only what is compiled; vpx_config.c lives in generated/, not in libvpx/. ("LC_ALL=C": one order.)
        grep -E '\.(c|asm)$' libvpx_srcs.txt | grep -v '^vpx_config\.c$' | LC_ALL=C sort -u > sources.txt
        while read -r f; do
            [ -f "$VPX_DIR/$f" ] || { echo "ERROR: $rid lists $f, which is not in libvpx/" >&2; exit 1; }
        done < sources.txt
        if grep -q '\.S$\|\.s$' libvpx_srcs.txt; then
            echo "ERROR: $rid needs GNU assembler sources, which shim/CMakeLists.txt does not build" >&2; exit 1
        fi
        for f in $FILES; do [ -s "$f" ] || { echo "ERROR: $rid: $f was not generated" >&2; exit 1; }; done
    )
}

# same <rid> <rid>: the two must agree in everything but the configure line in vpx_config.c
same() {
    local f
    for f in $FILES; do
        [ "$f" = vpx_config.c ] && continue
        cmp -s "$SCRATCH/$1/$f" "$SCRATCH/$2/$f" \
            || { echo "ERROR: $1 and $2 no longer generate the same $f - they need separate flavours" >&2; exit 1; }
    done
}

# Nine independent runs, side by side (a few seconds each, mostly configure).
PIDS=()
generate linux-x64     x86_64-linux-gcc    --enable-avx512                               & PIDS+=($!)
generate android-x64   x86_64-android-gcc  --enable-avx512                               & PIDS+=($!)
generate osx-x64       x86_64-darwin20-gcc --enable-avx512                               & PIDS+=($!)
generate win-x64       x86_64-win64-vs18   --enable-avx512                               & PIDS+=($!)
generate linux-arm64   arm64-linux-gcc     "${NEON[@]}" --enable-sve --enable-sve2       & PIDS+=($!)
generate android-arm64 arm64-android-gcc   "${NEON[@]}" --enable-sve --enable-sve2       & PIDS+=($!)
generate osx-arm64     arm64-darwin20-gcc  "${NEON[@]}" --disable-sve --disable-sve2     & PIDS+=($!)
generate win-arm64     arm64-win64-vs18    "${NEON[@]}" --disable-sve --disable-sve2     & PIDS+=($!)
generate linux-riscv64 generic-gnu         --disable-runtime-cpu-detect                  & PIDS+=($!)
for pid in "${PIDS[@]}"; do wait "$pid" || exit 1; done
same linux-x64 android-x64
same linux-x64 osx-x64
same linux-arm64 android-arm64

STATUS=0
publish() {
    local rid="$1" flavour="$2" f
    for f in $FILES; do
        if [ "$MODE" = --check ]; then
            cmp -s "$SCRATCH/$rid/$f" "$TOOLS_DIR/generated/$flavour/$f" \
                || { echo "ERROR: generated/$flavour/$f is not what libvpx/ generates" >&2; STATUS=1; }
        else
            mkdir -p "$TOOLS_DIR/generated/$flavour"
            cp "$SCRATCH/$rid/$f" "$TOOLS_DIR/generated/$flavour/$f"
        fi
    done
    echo "  $flavour: $(grep -c '\.c$' "$SCRATCH/$rid/sources.txt") C and $(grep -c '\.asm$' "$SCRATCH/$rid/sources.txt" || true) assembly files"
}
publish linux-x64     x86_64-gcc
publish win-x64       x86_64-msvc
publish linux-arm64   arm64-gcc-sve
publish osx-arm64     arm64-gcc
publish win-arm64     arm64-msvc
publish linux-riscv64 generic-gcc
if [ "$MODE" = --check ]; then
    [ "$STATUS" = 0 ] || { echo "Run ./generate-config.sh and review the difference." >&2; exit 1; }
    echo "generated/ is current"
else
    echo "wrote generated/"
fi
