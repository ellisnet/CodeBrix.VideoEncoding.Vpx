# shim/CMakeLists.txt - builds the ONE native library `codebrix_vpx` for CodeBrix.VideoEncoding.Vpx.
#
# libvpx has no CMake build of its own (it has a bash configure + GNU make). This file compiles libvpx's
# sources itself: the UNMODIFIED tree in ../libvpx, exactly the files listed in
# ../generated/<flavour>/sources.txt, with the vpx_config.h and *_rtcd.h beside that list. Both came out of
# libvpx's own configure and rtcd.pl on Linux (../generate-config.sh, which also explains the flavours) and are
# committed, so this file is the whole native build on all nine RIDs: no bash, perl or make needed.
#
# libvpx is built as a STATIC library (target vpx) and linked into one shared library together with
# the shim's sources. Only the functions declared in codebrix_vpx.h are exported.
#
# Per-file SIMD flags follow libvpx's build/make/Makefile (by file-name suffix: _sse2.c, _avx2.c,
# _neon_dotprod.c ...). Which version of a function runs is decided at run time from the CPU, so one
# binary runs on every CPU of its architecture.
#
# x86-64 needs nasm: the one on PATH is REQUIRED and used (the Linux and Android scripts put the vendored
# ../nasm build there). yasm is never used.
#
# Options:
#   CBV_TARGET_CPU=x86_64|arm64|riscv64   the target CPU; default CMAKE_SYSTEM_PROCESSOR. The macOS and Windows
#                             scripts pass it, because CMAKE_SYSTEM_PROCESSOR is the HOST's there when
#                             cross-building with CMAKE_OSX_ARCHITECTURES or -A ARM64.
#   CBV_BUILD_SMOKE_TEST=ON   also build smoke-test.c as `codebrix_vpx_smoke`. The smoke test loads
#                             codebrix_vpx BY PATH at run time (dlopen / LoadLibrary) and links no libvpx.
cmake_minimum_required(VERSION 3.16)

project(codebrix_vpx LANGUAGES C)

option(CBV_BUILD_SMOKE_TEST "Build the smoke-test executable" OFF)

get_filename_component(CBV_TOOLS_DIR "${CMAKE_CURRENT_SOURCE_DIR}/.." ABSOLUTE)
set(CBV_VPX_DIR "${CBV_TOOLS_DIR}/libvpx" CACHE PATH "The libvpx source tree (a patched scratch copy when patches/ has patches)")
if(NOT EXISTS "${CBV_VPX_DIR}/vpx/vpx_codec.h")
    message(FATAL_ERROR "Upstream libvpx tree not found at ${CBV_VPX_DIR}.")
endif()

if(NOT CMAKE_BUILD_TYPE AND NOT CMAKE_CONFIGURATION_TYPES)
    set(CMAKE_BUILD_TYPE Release CACHE STRING "Build type" FORCE)
endif()

# ---- which flavour ------------------------------------------------------------------------------
if(NOT CBV_TARGET_CPU)
    set(CBV_TARGET_CPU "${CMAKE_SYSTEM_PROCESSOR}")
endif()
string(TOLOWER "${CBV_TARGET_CPU}" cbv_cpu)
if(cbv_cpu MATCHES "^(x86_64|amd64|x64)$")
    set(cbv_cpu x86_64)
    if(MSVC)
        set(cbv_flavour x86_64-msvc)
    else()
        set(cbv_flavour x86_64-gcc)
    endif()
elseif(cbv_cpu MATCHES "^(aarch64|arm64)$")
    set(cbv_cpu arm64)
    if(MSVC)
        set(cbv_flavour arm64-msvc)
    elseif(APPLE)
        set(cbv_flavour arm64-gcc)
    else()
        set(cbv_flavour arm64-gcc-sve)
    endif()
elseif(cbv_cpu STREQUAL "riscv64")
    set(cbv_flavour generic-gcc)
else()
    message(FATAL_ERROR "codebrix_vpx: no libvpx configuration for the CPU '${CBV_TARGET_CPU}' (see ../generate-config.sh).")
endif()
set(CBV_CONFIG_DIR "${CBV_TOOLS_DIR}/generated/${cbv_flavour}")
message(STATUS "codebrix_vpx: libvpx configuration: generated/${cbv_flavour}")

# ---- everything: visibility, PIC ----------------------------------------------------------------
# Every object - libvpx's included - is compiled with hidden visibility; codebrix_vpx.h marks its own
# functions CBV_EXPORT. libvpx's x86inc.asm marks every assembly function hidden as well.
set(CMAKE_C_VISIBILITY_PRESET hidden)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
if(NOT MSVC)    # MSVC: its default C mode, as in libvpx's own Visual Studio projects (/std:c11 changes the preprocessor)
    set(CMAKE_C_STANDARD 11)
    set(CMAKE_C_STANDARD_REQUIRED ON)
    set(CMAKE_C_EXTENSIONS ON)
endif()

# ---- Hardening ----------------------------------------------------------------------------------
# Set HERE, once, for every platform's build script (linux/, android/, macos/, windows/, build-host.sh):
# none of them passes a hardening flag of its own. It matters more than usual in this library, whose decoder
# reads untrusted data. The COMPILE_LANGUAGE guard keeps the flags away from nasm.
#
#   gcc / clang (Linux, Android, macOS):
#     -fstack-protector-strong   stack canaries in every function with a local array or an address-taken local.
#                                manylinux's gcc has it off by default, Apple's clang has the plain variant.
#     -U_FORTIFY_SOURCE -D_FORTIFY_SOURCE=2
#                                fortified libc calls (__memcpy_chk ...) where the size is known at compile time.
#                                Needs optimisation, so it is left out of a Debug configuration. The -U avoids a
#                                redefinition warning where the toolchain defines it already.
#   Linux / Android linker: -z relro -z now (the GOT is read-only once loaded).
#   macOS: Mach-O has no RELRO / BIND_NOW; dyld maps __DATA_CONST read-only itself. No link flag is added.
#   MSVC (Windows): /GS (stack cookies, the default, restated) and /guard:cf at compile AND link (Control Flow
#                                Guard; libvpx's run-time CPU dispatch is all indirect calls).
# Every gate checks the result in the finished binary.
if(MSVC)
    add_compile_options("$<$<COMPILE_LANGUAGE:C>:/GS>" "$<$<COMPILE_LANGUAGE:C>:/guard:cf>")
else()
    add_compile_options("$<$<COMPILE_LANGUAGE:C>:-fstack-protector-strong>"
                        "$<$<AND:$<COMPILE_LANGUAGE:C>,$<NOT:$<CONFIG:Debug>>>:-U_FORTIFY_SOURCE>"
                        "$<$<AND:$<COMPILE_LANGUAGE:C>,$<NOT:$<CONFIG:Debug>>>:-D_FORTIFY_SOURCE=2>")
endif()

# ---- libvpx -------------------------------------------------------------------------------------
file(STRINGS "${CBV_CONFIG_DIR}/sources.txt" cbv_sources)
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${CBV_CONFIG_DIR}/sources.txt")

set(cbv_paths "${CBV_CONFIG_DIR}/vpx_config.c")
foreach(source IN LISTS cbv_sources)
    set(path "${CBV_VPX_DIR}/${source}")
    list(APPEND cbv_paths "${path}")
    set(flags "")
    if(MSVC)
        # The x64 compiler accepts SSE and AVX2 intrinsics without a switch. libvpx's own Visual Studio
        # projects give /arch:AVX to the AVX files (build/make/gen_msvs_vcxproj.sh), so that no legacy SSE
        # encoding is mixed into AVX code; the AVX2 and AVX-512 files get their own level here for the same reason.
        if(source MATCHES "_avx512\\.c$")
            set(flags "/arch:AVX512")
        elseif(source MATCHES "_avx2\\.c$")
            set(flags "/arch:AVX2")
        elseif(source MATCHES "_avx\\.c$")
            set(flags "/arch:AVX")
        endif()
    elseif(cbv_cpu STREQUAL "x86_64")
        if(source MATCHES "_mmx\\.c$")
            set(flags "-mmmx")
        elseif(source MATCHES "_sse2\\.c$")
            set(flags "-msse2")
        elseif(source MATCHES "_sse3\\.c$")
            set(flags "-msse3")
        elseif(source MATCHES "_ssse3\\.c$")
            set(flags "-mssse3")
        elseif(source MATCHES "_sse4\\.c$")
            set(flags "-msse4.1")
        elseif(source MATCHES "_avx\\.c$")
            set(flags "-mavx")
        elseif(source MATCHES "_avx2\\.c$")
            set(flags "-mavx2")
        elseif(source MATCHES "_avx512\\.c$")
            set(flags "-mavx512f;-mavx512cd;-mavx512bw;-mavx512dq;-mavx512vl")
        endif()
    elseif(cbv_cpu STREQUAL "arm64")
        if(source MATCHES "_neon_dotprod\\.c$")
            set(flags "-march=armv8.2-a+dotprod")
        elseif(source MATCHES "_neon_i8mm\\.c$")
            set(flags "-march=armv8.2-a+dotprod+i8mm")
        elseif(source MATCHES "_sve\\.c$")
            set(flags "-march=armv8.2-a+dotprod+i8mm+sve")
        elseif(source MATCHES "_sve2\\.c$")
            set(flags "-march=armv9-a+i8mm+sve2")
        endif()
    endif()
    if(flags)
        set_source_files_properties("${path}" PROPERTIES COMPILE_OPTIONS "${flags}")
    endif()
endforeach()

if(cbv_cpu STREQUAL "x86_64")
    # Build tools are HOST programs: never look for them inside a cross-compiling sysroot (the Android NDK
    # toolchain file would hide the nasm on PATH, and offers its own yasm instead).
    set(CMAKE_FIND_ROOT_PATH_MODE_PROGRAM NEVER)
    find_program(CBV_NASM_EXECUTABLE nasm)
    if(NOT CBV_NASM_EXECUTABLE)
        message(FATAL_ERROR "nasm is required for libvpx's x86-64 assembly (yasm is never used). Build the "
                            "vendored one with vpx-native-tools/build-nasm.sh <dir> and put <dir> first on PATH.")
    endif()
    set(CMAKE_ASM_NASM_COMPILER "${CBV_NASM_EXECUTABLE}")
    message(STATUS "codebrix_vpx: nasm: ${CBV_NASM_EXECUTABLE}")
    if(APPLE)
        set(CMAKE_ASM_NASM_OBJECT_FORMAT macho64)
    elseif(WIN32)
        set(CMAKE_ASM_NASM_OBJECT_FORMAT win64)
    else()
        set(CMAKE_ASM_NASM_OBJECT_FORMAT elf64)
    endif()
    enable_language(ASM_NASM)
endif()

add_library(vpx STATIC ${cbv_paths})
# The generated headers come first; libvpx includes everything else relative to its root. The .asm files
# include "vpx_config.asm" and "third_party/x86inc/x86inc.asm" by the same two paths.
target_include_directories(vpx BEFORE PUBLIC "${CBV_CONFIG_DIR}" "${CBV_VPX_DIR}")
# NDEBUG in every configuration, as libvpx's own release build: its assert()s must not abort the host process.
target_compile_definitions(vpx PRIVATE "$<$<COMPILE_LANGUAGE:C>:NDEBUG>")
if(MSVC)
    target_compile_definitions(vpx PRIVATE "$<$<COMPILE_LANGUAGE:C>:_CRT_SECURE_NO_WARNINGS>"
                                           "$<$<COMPILE_LANGUAGE:C>:_CRT_SECURE_NO_DEPRECATE>")
endif()
if(CMAKE_SYSTEM_NAME STREQUAL "Linux" OR CMAKE_SYSTEM_NAME STREQUAL "Android")
    target_compile_definitions(vpx PRIVATE "$<$<COMPILE_LANGUAGE:C>:_LARGEFILE_SOURCE>" "$<$<COMPILE_LANGUAGE:C>:_FILE_OFFSET_BITS=64>")
endif()

# ---- the shared library -------------------------------------------------------------------------
add_library(codebrix_vpx SHARED codebrix_vpx_encoder.c codebrix_vpx_decoder.c vp9_current_size.c)
target_include_directories(codebrix_vpx PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}")
target_link_libraries(codebrix_vpx PRIVATE vpx)
if(MSVC)
    target_compile_definitions(codebrix_vpx PRIVATE _CRT_SECURE_NO_WARNINGS)
    target_compile_options(codebrix_vpx PRIVATE /W4)
    # Control Flow Guard needs the LINKER flag too (see "Hardening" above).
    target_link_options(codebrix_vpx PRIVATE /guard:cf)
else()
    target_compile_options(codebrix_vpx PRIVATE -Wall -Wextra)
endif()
# No SONAME version suffix: the managed loader probes the plain file name on every RID.
if(WIN32)
    set_target_properties(codebrix_vpx PROPERTIES PREFIX "")
endif()
if(CMAKE_SYSTEM_NAME STREQUAL "Linux" OR CMAKE_SYSTEM_NAME STREQUAL "Android")
    find_package(Threads REQUIRED)
    target_link_libraries(codebrix_vpx PRIVATE Threads::Threads m)
    target_link_options(codebrix_vpx PRIVATE
        "LINKER:--no-undefined"
        "LINKER:--exclude-libs,ALL"
        "LINKER:--version-script=${CMAKE_CURRENT_SOURCE_DIR}/codebrix_vpx.map"
        "LINKER:-z,noexecstack"
        "LINKER:-z,relro"
        "LINKER:-z,now"
        "LINKER:--build-id=sha1")
    set_property(TARGET codebrix_vpx APPEND PROPERTY LINK_DEPENDS "${CMAKE_CURRENT_SOURCE_DIR}/codebrix_vpx.map")
endif()
if(APPLE)
    set_target_properties(codebrix_vpx PROPERTIES INSTALL_NAME_DIR "@rpath")
    target_link_options(codebrix_vpx PRIVATE
        "LINKER:-exported_symbols_list,${CMAKE_CURRENT_SOURCE_DIR}/codebrix_vpx.exports")
endif()

# ---- smoke test ---------------------------------------------------------------------------------
if(CBV_BUILD_SMOKE_TEST)
    add_executable(codebrix_vpx_smoke smoke-test.c)
    # No libvpx here: the library under test is loaded by path.
    target_link_libraries(codebrix_vpx_smoke PRIVATE ${CMAKE_DL_LIBS})
    if(MSVC)
        target_compile_definitions(codebrix_vpx_smoke PRIVATE _CRT_SECURE_NO_WARNINGS)
    else()
        target_compile_options(codebrix_vpx_smoke PRIVATE -Wall -Wextra)
        target_link_libraries(codebrix_vpx_smoke PRIVATE m)
    endif()
endif()
