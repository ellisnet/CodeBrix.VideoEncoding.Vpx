#!/usr/bin/env bash
# ==============================================================================================
# compose-license-vpx.sh - THE generator of licenses/LICENSE-Vpx.txt (one source of truth)
# ==============================================================================================
#
#   ./compose-license-vpx.sh            print the composed text to stdout
#   ./compose-license-vpx.sh --write    (re)write licenses/LICENSE-Vpx.txt
#   ./compose-license-vpx.sh --check    exit 1 unless licenses/LICENSE-Vpx.txt is current AND the
#                                       compiled-source notice survey below still holds
#
# LICENSE-Vpx.txt is shipped beside every codebrix_vpx binary, byte-identical on all nine RIDs. It
# is, in this order:
#   1. libvpx/LICENSE  VERBATIM - libvpx's BSD-3-Clause licence (The WebM Project)
#   2. libvpx/PATENTS  VERBATIM - the WebM Project's additional patent grant. NEVER DROP IT: the BSD
#                      licence alone grants no patent rights.
#   3. libvpx/AUTHORS  VERBATIM - the licence says "The WebM Project authors"; this is who they are
#   4. libvpx/third_party/x86inc/LICENSE  ISC (x264 project) - the x86 assembly framework that
#                      libvpx's .asm files include; compiled into the x86-64 RIDs only (linux-x64,
#                      android-x64, win-x64, osx-x64), listed for all so the file is identical everywhere
#
# NOT included, because none of it is compiled (no generated/*/sources.txt lists a third_party file -
# checked below): third_party/libyuv, third_party/libwebm, third_party/googletest, third_party/nalloc.
#
# Survey: every "Copyright" line in the sources that are compiled (the union of generated/*/sources.txt)
# and in every header libvpx's codec folders contain names "The WebM project authors", Google Inc. (files
# under the same licence), Loongson (LoongArch code, compiled on no RID here) or the x264 project (x86inc).
# --check repeats that survey, so a libvpx upgrade that brings in a new holder fails loudly here
# instead of shipping an incomplete licence file.
#
# Every bash build script (linux, android, macos, build-host.sh) runs --check before copying
# licenses/LICENSE-Vpx.txt beside the binary; the Windows scripts copy the committed file and
# check it equals what this script composes from the vendored tree (re-implemented in PowerShell).
# Reads only this repository.
# ==============================================================================================
set -euo pipefail

TOOLS_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
VPX_DIR="$TOOLS_DIR/libvpx"
TARGET="$TOOLS_DIR/licenses/LICENSE-Vpx.txt"

rule() { printf '%s\n' '----------------------------------------------------------------------------------------------'; }

compose() {
    for f in LICENSE PATENTS AUTHORS third_party/x86inc/LICENSE; do
        [ -f "$VPX_DIR/$f" ] || { echo "ERROR: libvpx/$f missing" >&2; exit 1; }
    done
    cat "$VPX_DIR/LICENSE"
    printf '\n'
    rule
    printf '%s\n' 'Additional IP Rights Grant (Patents) - libvpx/PATENTS, verbatim:'
    rule
    printf '\n'
    cat "$VPX_DIR/PATENTS"
    printf '\n'
    rule
    printf '%s\n' 'The WebM Project authors - libvpx/AUTHORS, verbatim:'
    rule
    printf '\n'
    cat "$VPX_DIR/AUTHORS"
    printf '\n'
    rule
    printf '%s\n' 'Third-party code compiled into this library, with its licence (verbatim from libvpx'"'"'s'
    printf '%s\n' 'third_party/ folder):'
    rule
    printf '\n'
    printf '%s\n' '=== x86inc.asm - third_party/x86inc (ISC; x86-64 builds only) ==='
    printf '\n'
    cat "$VPX_DIR/third_party/x86inc/LICENSE"
}

survey() {
    local files unexpected third_party
    third_party=$(cat "$TOOLS_DIR"/generated/*/sources.txt | grep '^third_party/' || true)
    if [ -n "$third_party" ]; then
        echo "ERROR: third_party sources are compiled whose licences are not composed in here:" >&2
        echo "$third_party" >&2
        exit 1
    fi
    files=$(cd "$VPX_DIR" && { cat "$TOOLS_DIR"/generated/*/sources.txt
                               find vpx vpx_dsp vpx_mem vpx_ports vpx_scale vpx_util vp8 vp9 third_party/x86inc \
                                    -type f \( -name '*.h' -o -name '*.asm' -o -name '*.inc' \); } | LC_ALL=C sort -u)
    unexpected=$(cd "$VPX_DIR" && grep -H -i 'copyright' $files \
        | grep -v -E 'The WebM project authors|Google Inc\. All Rights Reserved|Loongson Technology|x264 project|copyright notice and this permission notice' || true)
    if [ -n "$unexpected" ]; then
        echo "ERROR: a compiled libvpx source names a copyright holder this licence file does not cover:" >&2
        echo "$unexpected" >&2
        echo "Review it and, if a notice must travel with the binary, compose it in here." >&2
        exit 1
    fi
}

case "${1:-}" in
    "")      compose ;;
    --write) compose > "$TARGET"; echo "wrote $TARGET" ;;
    --check)
        survey
        tmp="$(mktemp)"; compose > "$tmp"
        if cmp -s "$tmp" "$TARGET"; then rm -f "$tmp"; echo "licenses/LICENSE-Vpx.txt is current (compiled-source notice survey clean)"
        else rm -f "$tmp"; echo "ERROR: licenses/LICENSE-Vpx.txt is stale or missing - run licenses/compose-license-vpx.sh --write" >&2; exit 1; fi ;;
    *) echo "usage: $0 [--write|--check]" >&2; exit 2 ;;
esac
