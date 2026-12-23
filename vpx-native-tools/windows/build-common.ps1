# =============================================================================================
# build-common.ps1 - shared machinery for the Windows codebrix_vpx builds (win-x64, win-arm64)
# =============================================================================================
#
#   Adapted from CodeBrix.VideoEncoding.Av1's av1-native-tools\windows\build-common.ps1, which has built
#   and shipped both Windows slices of that package. The differences: the sources are compiled with the
#   configuration committed in ..\generated (no Perl, no configure, no MSYS2), the licence file is
#   LICENSE-Vpx.txt, and the exports are those of codebrix_vpx.h. Every run is recorded in
#   ..\BUILD-PROVENANCE.txt; if something breaks, fix it IN THE SCRIPT and record it there too.
#
#   CBV_TARGET_CPU is passed explicitly (x86_64 / arm64), because with the Visual Studio generator
#   CMAKE_SYSTEM_PROCESSOR describes the HOST, not the -A platform.
#
#   win-x64 needs NASM on PATH (libvpx's x86-64 assembly); win-arm64 assembles nothing. If MSVC cannot
#   compile libvpx's ARM64 code, the fallback is clang-cl: add '-T','ClangCL' to the cmake arguments in
#   Invoke-VpxBuild (needs the "C++ Clang Compiler for Windows" component) and record it.
#
# Dot-source this from an architecture script; do not run it directly.
#
#     . "$PSScriptRoot\build-common.ps1"
#
# Everything it needs is in this repository: ..\libvpx (the unmodified libvpx 1.17.0 release tree),
# ..\generated (its configuration), ..\shim (the codebrix_vpx shim, its CMakeLists.txt and smoke-test.c), ..\patches (empty), and
# ..\linux\pins.env (the version pins shared by every platform; only its platform-neutral keys are
# used here). Nothing is downloaded. (..\nasm is NOT built here: the Windows machine's own nasm
# is used.)
# =============================================================================================

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------------------------
# Pins: ..\linux\pins.env. Keys used: VPX_DIR, VPX_VERSION, REQUIRED_SYMBOLS, LICENSE_VPX_NAME.
# ---------------------------------------------------------------------------------------------
function Read-Pins {
    param([Parameter(Mandatory)][string] $Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        throw "pins.env was not found at $Path. It is part of the repository - if it is missing after a clone, check the root .gitignore's blanket '*.env' rule (see ..\.gitignore)."
    }
    $pins = @{}
    foreach ($line in Get-Content -LiteralPath $Path) {
        $trimmed = $line.Trim()
        if ($trimmed -eq '' -or $trimmed.StartsWith('#')) { continue }
        $eq = $trimmed.IndexOf('=')
        if ($eq -lt 1) { continue }
        $key = $trimmed.Substring(0, $eq).Trim()
        $value = $trimmed.Substring($eq + 1).Trim()
        if ($value.Length -ge 2 -and $value.StartsWith('"') -and $value.EndsWith('"')) {
            $value = $value.Substring(1, $value.Length - 2)
        }
        $pins[$key] = $value
    }
    foreach ($required in @('VPX_DIR', 'VPX_VERSION', 'REQUIRED_SYMBOLS', 'LICENSE_VPX_NAME')) {
        if (-not $pins.ContainsKey($required)) { throw "pins.env has no $required. The Windows scripts read it from ..\linux\pins.env." }
    }
    return $pins
}

# ---------------------------------------------------------------------------------------------
# The CMake options for Windows (MSVC through CMake's Visual Studio generator, -A x64 / -A ARM64):
#   CMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded   STATIC CRT: the DLL imports KERNEL32.dll only and
#                                              no user ever needs a Visual C++ Redistributable
#   /Z7 + /DEBUG ... /PDBALTPATH:codebrix_vpx.pdb
#                                              a .pdb for crash triage (Sdl3's recipe: /Z7 keeps
#                                              debug info in the objects, /DEBUG writes the pdb but
#                                              would switch /OPT:REF and /OPT:ICF off, so both are
#                                              restored; /PDBALTPATH records only the file name, so
#                                              no build-machine path ends up in the DLL).
#                                              Code generation is unchanged.
# The pdb name is spelled out rather than written as the linker's %_PDB% token: CMake's Visual Studio
# generator doubles the percent signs, and the DLL would then name a pdb that does not exist.
# The file name is fixed (the target is called codebrix_vpx).
# CMAKE_C_FLAGS_RELEASE is CMake's MSVC default ("/O2 /Ob2 /DNDEBUG")
# plus /Z7 (the shim's CMakeLists adds the per-file SIMD flags, e.g. /arch:AVX2 for libvpx's
# AVX2 files - runtime-dispatched). The shim's CMakeLists adds /W4 for the shim. Exports come ONLY
# from the __declspec(dllexport) in codebrix_vpx.h; libvpx is a static library whose functions
# carry no dllexport, and no .def file is used, so libvpx exports nothing.
# CMAKE_MSVC_RUNTIME_LIBRARY applies to every target, libvpx and the smoke test too.
# Hardening (/GS /guard:cf, compile and link) is NOT set here: ..\shim\CMakeLists.txt sets it for every
# platform ("Hardening"), and the gate checks the GUARD_CF bit. /OPT:REF /OPT:ICF stay as they are.
# CBV_BUILD_SMOKE_TEST=ON builds codebrix_vpx_smoke.exe for the gate in the same run.
# CBV_TARGET_CPU: see the file header.
# ---------------------------------------------------------------------------------------------
function Get-VpxWindowsCmakeOptions {
    param([Parameter(Mandatory)][string] $TargetCpu)    # x86_64 | arm64
    return @(
        '-DCBV_BUILD_SMOKE_TEST=ON',
        "-DCBV_TARGET_CPU=$TargetCpu",
        '-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded',
        '-DCMAKE_C_FLAGS_RELEASE=/O2 /Ob2 /DNDEBUG /Z7',
        '-DCMAKE_SHARED_LINKER_FLAGS_RELEASE=/INCREMENTAL:NO /DEBUG /OPT:REF /OPT:ICF /PDBALTPATH:codebrix_vpx.pdb'
    )
}

# Every DLL the shipped codebrix_vpx.dll may import. With the static CRT, libvpx (Win32 threads,
# no pthreads on MSVC) + the shim need nothing but KERNEL32. VCRUNTIME140.dll / ucrtbase.dll / api-ms-win-crt-*.dll
# would mean the static CRT did not take. (Case-insensitive comparison: PE import names are.)
$script:AllowedDependents = @('KERNEL32.dll')

# ---------------------------------------------------------------------------------------------
# Native commands. Windows PowerShell 5.1 turns every STDERR line of a native command into an
# ErrorRecord when redirected with 2>&1, and with $ErrorActionPreference = 'Stop' the first one
# would abort the script. So native tools always run through this helper.
# ---------------------------------------------------------------------------------------------
function Invoke-Native {
    param(
        [Parameter(Mandatory)][string] $Command,
        [string[]] $Arguments = @()
    )
    $saved = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $Command @Arguments 2>&1 | ForEach-Object { "$_" }
    }
    finally { $ErrorActionPreference = $saved }
    return $output
}

# ---------------------------------------------------------------------------------------------
# Visual Studio discovery. Component checks read the filesystem of the SELECTED installation,
# never `vswhere -requires` (which searches ALL instances). The selected instance is also handed
# to CMake (CMAKE_GENERATOR_INSTANCE), so the compiler CMake drives and the dumpbin/cl the gate
# uses come from the same installation.
# ---------------------------------------------------------------------------------------------
function Find-VisualStudio {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere)) {
        throw @"
vswhere.exe was not found at
    $vswhere
which means no Visual Studio 2017-or-newer installer is present. Install Visual Studio 2022 or
newer (or the Build Tools) with the "Desktop development with C++" workload - see ..\README.txt.
"@
    }
    $installPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1
    if (-not $installPath) {
        throw 'No Visual Studio installation with the C++ toolset was found. Install the "Desktop development with C++" workload.'
    }
    $version = & $vswhere -path $installPath -property installationVersion | Select-Object -First 1
    $display = & $vswhere -path $installPath -property catalog_productDisplayVersion | Select-Object -First 1
    $name    = & $vswhere -path $installPath -property displayName | Select-Object -First 1
    return [pscustomobject]@{
        Path           = $installPath
        Version        = $version
        Major          = [int](($version -split '\.')[0])
        DisplayVersion = $display
        DisplayName    = $name
    }
}

function Get-VcVarsAllPath {
    param([Parameter(Mandatory)][string] $VsInstallPath)
    $vcvarsall = Join-Path $VsInstallPath 'VC\Auxiliary\Build\vcvarsall.bat'
    if (-not (Test-Path -LiteralPath $vcvarsall)) {
        throw "vcvarsall.bat was not found in $VsInstallPath. The C++ workload is not installed in THIS instance."
    }
    return $vcvarsall
}

# Does the SELECTED installation actually have an ARM64-targeting cl.exe? Checked on disk.
function Test-Arm64ToolsPresent {
    param([Parameter(Mandatory)][string] $VsInstallPath)
    $msvcRoot = Join-Path $VsInstallPath 'VC\Tools\MSVC'
    if (-not (Test-Path -LiteralPath $msvcRoot)) { return $false }
    foreach ($toolset in Get-ChildItem -LiteralPath $msvcRoot -Directory) {
        foreach ($hostDir in @('Hostx64', 'Hostarm64')) {
            if (Test-Path -LiteralPath (Join-Path $toolset.FullName "bin\$hostDir\arm64\cl.exe")) { return $true }
        }
    }
    return $false
}

# The CMake "Visual Studio NN YYYY" generator for the selected instance, found by asking CMake
# which generators it offers (no name table to go stale). Visual Studio 2026 (major 18) needs a
# CMake new enough to know it.
function Get-VsGenerator {
    param([Parameter(Mandatory)][int] $VsMajor)
    $help = Invoke-Native 'cmake' @('--help')
    $generators = foreach ($line in $help) {
        if ($line -match '^\s*\*?\s*(Visual Studio (\d+) \d{4})(\s|=|$)') {
            [pscustomobject]@{ Name = $Matches[1].Trim(); Major = [int]$Matches[2] }
        }
    }
    $match = @($generators | Where-Object { $_.Major -eq $VsMajor } | Select-Object -First 1)
    if ($match.Count -eq 0) {
        $known = ($generators | ForEach-Object { $_.Name }) -join ', '
        throw "This cmake offers no generator for Visual Studio major version $VsMajor (it offers: $known). Install a newer cmake (winget install Kitware.CMake)."
    }
    return $match[0].Name
}

# Import a developer environment into THIS PowerShell process, for the gate's cl and dumpbin.
# $ArchArgument is what vcvarsall takes: x64, arm64, or x64_arm64 (cross from an x64 host).
function Import-DeveloperEnvironment {
    param(
        [Parameter(Mandatory)][string] $VcVarsAll,
        [Parameter(Mandatory)][string] $ArchArgument
    )
    Write-Host "  developer environment: vcvarsall.bat $ArchArgument"
    # This exact invocation is llama-native-tools' (run for real 2026-09-15); keep it.
    $output = & "$env:COMSPEC" /s /c "`"$VcVarsAll`" $ArchArgument >nul 2>&1 && set"
    if ($LASTEXITCODE -ne 0) {
        throw "vcvarsall.bat $ArchArgument failed (exit $LASTEXITCODE). The toolset for that target is probably not installed in this Visual Studio instance."
    }
    foreach ($line in $output) {
        $eq = $line.IndexOf('=')
        if ($eq -lt 1) { continue }
        Set-Item -Path "Env:$($line.Substring(0, $eq))" -Value $line.Substring($eq + 1)
    }
}

# cl.exe with no arguments prints its banner on STDERR and the usage line on STDOUT; pick the
# banner by content.
function Get-ClVersionLine {
    $line = Invoke-Native 'cl' | Where-Object { $_ -match 'Compiler Version' } | Select-Object -First 1
    if (-not $line) { return 'cl (version banner not recognised)' }
    return $line.Trim()
}

function Assert-OnPath {
    param(
        [Parameter(Mandatory)][string] $Tool,
        [Parameter(Mandatory)][string] $InstallHint
    )
    $found = Get-Command $Tool -ErrorAction SilentlyContinue
    if (-not $found) {
        throw @"
$Tool is not on PATH.

$InstallHint

This script does not install anything for you. See ..\README.txt.
"@
    }
    return $found.Source
}

# ---------------------------------------------------------------------------------------------
# Source: libvpx\ generated\ shim\ copied to scratch and built there, so the vendored tree stays
# unmodified. Patches (none today - ..\patches\README.txt) apply to the copy, in name order.
# ---------------------------------------------------------------------------------------------
function Copy-SourceToScratch {
    param(
        [Parameter(Mandatory)][string]    $ToolsDir,
        [Parameter(Mandatory)][string]    $ScratchDir,
        [Parameter(Mandatory)][hashtable] $Pins
    )
    if (Test-Path -LiteralPath $ScratchDir) { Remove-Item -LiteralPath $ScratchDir -Recurse -Force }
    New-Item -ItemType Directory -Path $ScratchDir -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $ToolsDir $Pins['VPX_DIR'])    -Destination (Join-Path $ScratchDir 'libvpx') -Recurse
    Copy-Item -LiteralPath (Join-Path $ToolsDir 'generated')         -Destination (Join-Path $ScratchDir 'generated') -Recurse
    Copy-Item -LiteralPath (Join-Path $ToolsDir 'shim')              -Destination (Join-Path $ScratchDir 'shim') -Recurse
    Write-Host "  copied libvpx\ generated\ shim\ -> $ScratchDir"

    $applied = @()
    $patchDir = Join-Path $ToolsDir 'patches'
    if (Test-Path -LiteralPath $patchDir) {
        foreach ($patch in Get-ChildItem -LiteralPath $patchDir -Filter '*.patch' | Sort-Object Name) {
            $git = Get-Command git -ErrorAction SilentlyContinue
            if (-not $git) {
                throw "patches\$($patch.Name) needs applying and git is not available. Install Git for Windows (winget install Git.Git)."
            }
            Write-Host "  applying $($patch.Name)"
            Invoke-Native 'git' @('-C', $ScratchDir, 'apply', '-p1', $patch.FullName) | ForEach-Object { Write-Host "    $_" }
            if ($LASTEXITCODE -ne 0) {
                throw "patch $($patch.Name) did not apply. Fix it; patches are never applied best-effort."
            }
            $applied += $patch.Name
        }
    }
    if ($applied.Count -eq 0) { return 'none' }
    return ($applied -join ' ')
}

# ---------------------------------------------------------------------------------------------
# Configure + build with CMake's Visual Studio generator. Returns the built DLL's full path.
# ---------------------------------------------------------------------------------------------
function Invoke-VpxBuild {
    param(
        [Parameter(Mandatory)][string]   $ScratchDir,
        [Parameter(Mandatory)][string]   $BuildDir,
        [Parameter(Mandatory)][string]   $Generator,
        [Parameter(Mandatory)][string]   $Platform,           # x64 | ARM64  (the -A value)
        [Parameter(Mandatory)][string]   $VsInstallPath,
        [Parameter(Mandatory)][string[]] $CmakeOptions
    )
    if (Test-Path -LiteralPath $BuildDir) { Remove-Item -LiteralPath $BuildDir -Recurse -Force }
    New-Item -ItemType Directory -Path $BuildDir -Force | Out-Null

    $arguments = @('-S', (Join-Path $ScratchDir 'shim'), '-B', $BuildDir, '-G', $Generator, '-A', $Platform,
                   "-DCMAKE_GENERATOR_INSTANCE=$VsInstallPath") + $CmakeOptions
    Write-Host "  cmake $($arguments -join ' ')"
    $configure = Invoke-Native 'cmake' $arguments
    $configureExit = $LASTEXITCODE
    $configure | Set-Content -LiteralPath (Join-Path $BuildDir 'configure.log') -Encoding UTF8
    if ($configureExit -ne 0) {
        $configure | Select-Object -Last 30 | ForEach-Object { Write-Host "    $_" }
        throw "cmake configure failed (exit $configureExit) - see $BuildDir\configure.log"
    }
    $configure | Where-Object { $_ -match 'CMake Warning|CMake Error' } | ForEach-Object { Write-Host "  $_" }

    Write-Host "  building Release (log: $BuildDir\build.log) ..."
    $build = Invoke-Native 'cmake' @('--build', $BuildDir, '--config', 'Release', '--parallel', '--target', 'codebrix_vpx', 'codebrix_vpx_smoke')
    $buildExit = $LASTEXITCODE
    $build | Set-Content -LiteralPath (Join-Path $BuildDir 'build.log') -Encoding UTF8
    if ($buildExit -ne 0) {
        $build | Select-String -Pattern 'error|FAILED' -Context 2, 8 | Select-Object -First 5 | ForEach-Object { Write-Host $_ }
        throw "build failed (exit $buildExit) - see $BuildDir\build.log"
    }
    $script:BuildWarnings = @($build | Where-Object { $_ -match ': warning [A-Z]+\d+' }).Count
    $script:ShimWarnings  = @($build | Where-Object { $_ -match ': warning [A-Z]+\d+' -and $_ -match 'codebrix_vpx_(encoder|decoder)\.c|vp9_current_size\.c|smoke-test\.c' }).Count
    Write-Host "  built ($($script:ShimWarnings) shim/smoke-test warning lines; $($script:BuildWarnings) in total incl. libvpx and the linker)"
    # What libvpx was configured with (the flavour shim\CMakeLists.txt picked), and the assembler CMake recorded.
    $flavour = ($configure | Where-Object { $_ -match 'libvpx configuration: generated/(\S+)' } | ForEach-Object { $Matches[1] } | Select-Object -First 1)
    $configH = Join-Path $ScratchDir "generated\$flavour\vpx_config.h"
    $script:VpxConfig = if ($flavour -and (Test-Path -LiteralPath $configH)) {
        "generated/${flavour}: " + ((Get-Content -LiteralPath $configH | Where-Object { $_ -match '^#define (VPX_ARCH_\w+|HAVE_\w+|CONFIG_(RUNTIME_CPU_DETECT|MULTITHREAD|VP9_HIGHBITDEPTH|VP[89]_ENCODER|VP[89]_DECODER|LIBYUV|WEBM_IO|PIC|SIZE_LIMIT)|DECODE_(WIDTH|HEIGHT)_LIMIT) ' } |
          ForEach-Object { $p = $_ -split '\s+'; if ($p[2] -ne '0' -or $p[1] -like 'CONFIG_*') { "$($p[1])=$($p[2])" } }) -join ' ')
    } else { 'unknown (configure.log names no generated/<flavour>)' }
    Write-Host "  libvpx configuration: $($script:VpxConfig)"
    $asmFile = Get-ChildItem -LiteralPath $BuildDir -Filter 'CMakeASM_NASMCompiler.cmake' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
    $script:AsmUsed = if ($asmFile) {
        $m = Select-String -LiteralPath $asmFile.FullName -Pattern '^set\(CMAKE_ASM_NASM_COMPILER "(.*)"\)' | Select-Object -First 1
        if ($m) { $m.Matches[0].Groups[1].Value } else { 'unknown' }
    } else { 'none (no x86 assembly)' }
    Write-Host "  assembler for libvpx: $($script:AsmUsed)"
    # Which third_party code was compiled - must be none (..\licenses\compose-license-vpx.sh).
    # (The Visual Studio generator flattens object paths, so this reads the ClCompile items of the
    # generated projects instead of the .obj names.)
    $script:ThirdParty = ((Get-ChildItem -LiteralPath $BuildDir -Filter '*.vcxproj' -Recurse -ErrorAction SilentlyContinue |
        Select-String -Pattern '<ClCompile Include="[^"]*[\\/]third_party[\\/]([^\\/"]+)[\\/]' -AllMatches |
        ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique) -join ' ')
    Write-Host "  third_party compiled: $(if ($script:ThirdParty) { $script:ThirdParty } else { 'none' })"
    $smoke = Join-Path $BuildDir 'Release\codebrix_vpx_smoke.exe'
    if (-not (Test-Path -LiteralPath $smoke)) {
        $foundSmoke = Get-ChildItem -LiteralPath $BuildDir -Filter 'codebrix_vpx_smoke.exe' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $foundSmoke) { throw "The build reported success but no codebrix_vpx_smoke.exe exists under $BuildDir." }
        $smoke = $foundSmoke.FullName
    }
    $script:BuiltSmokeExe = $smoke

    $dll = Join-Path $BuildDir 'Release\codebrix_vpx.dll'
    if (-not (Test-Path -LiteralPath $dll)) {
        $found = Get-ChildItem -LiteralPath $BuildDir -Filter 'codebrix_vpx.dll' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $found) { throw "The build reported success but no codebrix_vpx.dll exists under $BuildDir." }
        $dll = $found.FullName
        Write-Host "  [note] codebrix_vpx.dll found at a non-default location: $dll"
    }
    return $dll
}

# ---------------------------------------------------------------------------------------------
# Helpers for the gate.
# ---------------------------------------------------------------------------------------------

# PE machine type, read straight from the header: 0x8664 x64, 0xAA64 ARM64.
function Get-PeMachine {
    param([Parameter(Mandatory)][string] $Path)
    $fs = [System.IO.File]::OpenRead($Path)
    try {
        $br = New-Object System.IO.BinaryReader($fs)
        $fs.Position = 0x3C
        $fs.Position = $br.ReadInt32()
        if ($br.ReadUInt32() -ne 0x00004550) { throw "$Path is not a PE image." }
        return [int]$br.ReadUInt16()
    }
    finally { $fs.Dispose() }
}

# DllCharacteristics, read straight from the optional header (offset 70 in PE32 and PE32+ alike):
# 0x4000 GUARD_CF (Control Flow Guard), 0x0100 NX_COMPAT, 0x0040 DYNAMIC_BASE, 0x0020 HIGH_ENTROPY_VA.
function Get-PeDllCharacteristics {
    param([Parameter(Mandatory)][string] $Path)
    $fs = [System.IO.File]::OpenRead($Path)
    try {
        $br = New-Object System.IO.BinaryReader($fs)
        $fs.Position = 0x3C
        $peOffset = $br.ReadInt32()
        $fs.Position = $peOffset
        if ($br.ReadUInt32() -ne 0x00004550) { throw "$Path is not a PE image." }
        $fs.Position = $peOffset + 4 + 20 + 70     # 'PE\0\0', the 20-byte COFF header, then the optional header
        return [int]$br.ReadUInt16()
    }
    finally { $fs.Dispose() }
}

$script:HardeningRecord = 'not checked'
$script:GateFailures = New-Object System.Collections.Generic.List[string]
function Add-GatePass { param([string] $Message) Write-Host "  [ok] $Message" }
function Add-GateFail { param([string] $Message) Write-Host "  [FAIL] $Message"; $script:GateFailures.Add($Message) }

function Invoke-Dumpbin {
    param([Parameter(Mandatory)][string[]] $Arguments)
    $output = Invoke-Native 'dumpbin' $Arguments
    if ($LASTEXITCODE -ne 0) { throw "dumpbin $($Arguments -join ' ') failed (exit $LASTEXITCODE)." }
    return $output
}

# The smoke test was built by the same CMake run (codebrix_vpx_smoke.exe: ..\shim\smoke-test.c, no
# libvpx in it) for the target architecture with the static CRT, so the .exe also runs on a clean
# machine. It is staged into the gate folder.
function Build-SmokeTest {
    param(
        [Parameter(Mandatory)][string] $BuiltExe,
        [Parameter(Mandatory)][string] $GateDir
    )
    if (Test-Path -LiteralPath $GateDir) { Remove-Item -LiteralPath $GateDir -Recurse -Force }
    New-Item -ItemType Directory -Path $GateDir -Force | Out-Null
    Copy-Item -LiteralPath $BuiltExe -Destination (Join-Path $GateDir 'smoke-test.exe')
    return (Join-Path $GateDir 'smoke-test.exe')
}

# ---------------------------------------------------------------------------------------------
# THE GATE. The same checks as the Linux build, expressed with the tools Windows has.
# Returns the smoke test's output lines (for BUILD-INFO.txt).
# ---------------------------------------------------------------------------------------------
function Test-CodebrixVpxDll {
    param(
        [Parameter(Mandatory)][string]    $DllPath,             # the STAGED dll (the file that ships)
        [Parameter(Mandatory)][int]       $ExpectedMachine,     # 0x8664 | 0xAA64
        [Parameter(Mandatory)][string]    $ExpectedMachineName, # x64 | ARM64 (as dumpbin prints it)
        [Parameter(Mandatory)][hashtable] $Pins,
        [Parameter(Mandatory)][string]    $ToolsDir,
        [Parameter(Mandatory)][string]    $GateDir,             # holds smoke-test.exe
        [bool] $CanRunTargetBinaries = $true
    )

    # --- 1. machine type, two ways ---------------------------------------------------------------
    $machine = Get-PeMachine $DllPath
    if ($machine -eq $ExpectedMachine) { Add-GatePass ('PE machine type 0x{0:X4} ({1})' -f $machine, $ExpectedMachineName) }
    else { Add-GateFail ('PE machine type is 0x{0:X4}, expected 0x{1:X4} ({2}) - the -A platform did not take effect' -f $machine, $ExpectedMachine, $ExpectedMachineName) }
    $machineLine = Invoke-Dumpbin @('/nologo', '/headers', $DllPath) | Where-Object { $_ -match 'machine \(' } | Select-Object -First 1
    if ($machineLine -and $machineLine -match [regex]::Escape($ExpectedMachineName)) { Add-GatePass "dumpbin agrees: $($machineLine.Trim())" }
    else { Add-GateFail "dumpbin /headers machine line is '$machineLine', expected $ExpectedMachineName" }

    # --- 1b. hardening (..\shim\CMakeLists.txt, "Hardening") -------------------------------------
    # /guard:cf at compile AND link sets GUARD_CF; the CRT objects alone only give "CF Instrumented" in
    # the load config, which does NOT enable Control Flow Guard. /GS is the compiler default (stack
    # cookies); dumpbin /loadconfig's Guard Flags and Security Cookie lines are recorded for BUILD-INFO.
    $dllCharacteristics = Get-PeDllCharacteristics $DllPath
    $characteristicsText = '0x{0:X4}' -f $dllCharacteristics
    if (($dllCharacteristics -band 0x4000) -ne 0) { Add-GatePass "GUARD_CF set (Control Flow Guard; DllCharacteristics $characteristicsText)" }
    else { Add-GateFail "GUARD_CF is NOT set (DllCharacteristics $characteristicsText) - /guard:cf did not reach the linker" }
    if (($dllCharacteristics -band 0x0140) -eq 0x0140) { Add-GatePass 'DYNAMIC_BASE + NX_COMPAT set' }
    else { Add-GateFail "DYNAMIC_BASE / NX_COMPAT missing (DllCharacteristics $characteristicsText)" }
    $loadConfig = @(Invoke-Dumpbin @('/nologo', '/loadconfig', $DllPath) | Where-Object { $_ -match 'Guard Flags|Security Cookie' } | ForEach-Object { $_.Trim() })
    $script:HardeningRecord = "DllCharacteristics $characteristicsText; $($loadConfig -join '; ')"
    Write-Host "  [info] load config: $($loadConfig -join '; ')"

    # --- 2. exports: EXACTLY the 20 functions of codebrix_vpx.h ----------------------------------
    # dumpbin prints "ordinal hint RVA name"; with the .pdb beside the DLL it appends
    # " = name (undecorated)", so the name is the FIRST token after the RVA.
    $exports = @()
    foreach ($line in Invoke-Dumpbin @('/nologo', '/exports', $DllPath)) {
        if ($line -match '^\s*\d+\s+[0-9A-Fa-f]+\s+[0-9A-Fa-f]+\s+(\S+)') { $exports += $Matches[1] }
    }
    if ($exports.Count -eq 0) { Add-GateFail 'no exports could be parsed from dumpbin /exports - run it by hand and compare the line format with the parser in Test-CodebrixVpxDll' }
    $expected = @($Pins['REQUIRED_SYMBOLS'] -split '\s+' | Where-Object { $_ -ne '' } | Sort-Object -Unique -CaseSensitive)
    $missing = @($expected | Where-Object { $exports -cnotcontains $_ })
    $extra   = @($exports  | Where-Object { $expected -cnotcontains $_ })
    if ($missing.Count -gt 0) { Add-GateFail "missing exports ($($missing.Count)): $($missing -join ' ')" }
    if ($extra.Count -gt 0)   { Add-GateFail "unexpected exports ($($extra.Count)) - libvpx must stay hidden: $(($extra | Select-Object -First 10) -join ' ')" }
    if ($missing.Count -eq 0 -and $extra.Count -eq 0 -and $exports.Count -gt 0) {
        Add-GatePass "exports are exactly the $($expected.Count) codebrix_vpx_* functions"
    }

    # --- 3. dependents: KERNEL32 only, no VC runtime ---------------------------------------------
    $dependents = @()
    $inList = $false
    foreach ($line in Invoke-Dumpbin @('/nologo', '/dependents', $DllPath)) {
        $text = $line.Trim()
        if ($text -like 'Image has the following dependencies*') { $inList = $true; continue }
        if ($text -like 'Image has the following delay load dependencies*') { $inList = $true; continue }
        if ($inList) {
            if ($text -eq '') { continue }
            if ($text -like 'Summary*') { break }
            $dependents += $text
        }
    }
    $crt = @($dependents | Where-Object { $_ -match '^(vcruntime|msvcp|msvcr|ucrtbase|api-ms-win-crt)' })
    $unexpected = @($dependents | Where-Object { $script:AllowedDependents -notcontains $_ })
    if ($crt.Count -gt 0) { Add-GateFail "the DLL imports the Visual C++ runtime ($($crt -join ' ')) - CMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded did not take" }
    if ($unexpected.Count -gt 0) { Add-GateFail "unexpected dependencies: $($unexpected -join ' ') (allowed: $($script:AllowedDependents -join ' '))" }
    if ($dependents.Count -eq 0) { Add-GateFail 'no dependents parsed from dumpbin /dependents - check the parser' }
    elseif ($crt.Count -eq 0 -and $unexpected.Count -eq 0) { Add-GatePass "dependencies: $($dependents -join ' ') (static CRT, no redistributable needed)" }

    # --- 4. third_party + assembler ---------------------------------------------------------------
    if (-not $script:ThirdParty) { Add-GatePass 'no third_party source compiled (LICENSE-Vpx.txt covers everything else)' }
    else { Add-GateFail "third_party compiled: '$($script:ThirdParty)' (expected none) - review ..\licenses\compose-license-vpx.sh" }
    if ($ExpectedMachine -eq 0x8664) {
        if ($script:AsmUsed -match 'nasm(\.exe)?$') { Add-GatePass "assembler for libvpx's x86-64 assembly: $($script:AsmUsed)" }
        else { Add-GateFail "libvpx's assembler is '$($script:AsmUsed)', not nasm" }
    }

    # --- 5. licence file -----------------------------------------------------------------------
    # LICENSE-Vpx.txt must be the committed licenses\LICENSE-Vpx.txt AND equal what
    # ..\licenses\compose-license-vpx.sh composes from libvpx\ (re-composed here byte for byte; the bash
    # --check is the full regeneration + compiled-source survey).
    $outDir = Split-Path -Parent $DllPath
    $outHash       = (Get-FileHash -LiteralPath (Join-Path $outDir $Pins['LICENSE_VPX_NAME'])).Hash
    $committedHash = (Get-FileHash -LiteralPath (Join-Path $ToolsDir "licenses\$($Pins['LICENSE_VPX_NAME'])")).Hash
    $composedPath  = Join-Path $GateDir 'LICENSE-Vpx.composed.txt'
    [System.IO.File]::WriteAllBytes($composedPath, (Get-ComposedVpxLicense -VpxDir (Join-Path $ToolsDir $Pins['VPX_DIR'])))
    $composedHash  = (Get-FileHash -LiteralPath $composedPath).Hash
    if ($outHash -eq $committedHash -and $outHash -eq $composedHash) { Add-GatePass "$($Pins['LICENSE_VPX_NAME']) is exact (re-composed from libvpx\)" }
    else { Add-GateFail "$($Pins['LICENSE_VPX_NAME']) differs from licenses\$($Pins['LICENSE_VPX_NAME']) / the composition from libvpx\ (a CRLF checkout? see ..\.gitattributes)" }

    if (-not $CanRunTargetBinaries) {
        Add-GateFail 'smoke test NOT RUN - this machine cannot execute the target architecture. (Reported as a failure on purpose: an unrun check is not a passed check.)'
        return @('  not run: this machine cannot execute the target architecture')
    }

    # --- 6. LoadLibrary smoke test ---------------------------------------------------------------
    # THE PATH TRAP: the staged DLL is copied beside smoke-test.exe and passed by FULL path, so the
    # exact bytes that ship are what loads - never a codebrix_vpx.dll found elsewhere on PATH.
    $gateDll = Join-Path $GateDir 'codebrix_vpx.dll'
    Copy-Item -LiteralPath $DllPath -Destination $gateDll -Force
    Write-Host '  --- LoadLibrary smoke test ---'
    Push-Location $GateDir
    try {
        $smoke = Invoke-Native (Join-Path $GateDir 'smoke-test.exe') @($gateDll)
        $smokeExit = $LASTEXITCODE
    }
    finally { Pop-Location }
    # The "ok:" lines are left out: only FAIL lines and the summary are shown.
    $smoke = @($smoke | Where-Object { $_ -notmatch '^ok:' })
    $smoke | ForEach-Object { Write-Host "    $_" }
    if ($smokeExit -eq 0) { Add-GatePass "smoke test ($(($smoke | Where-Object { $_ -match '^SMOKE TEST' } | Select-Object -First 1)))" }
    else { Add-GateFail "smoke test exited $smokeExit" }
    return $smoke
}

# The bytes of LICENSE-Vpx.txt exactly as ..\licenses\compose-license-vpx.sh composes them (LF line
# ends; the vendored files are read as bytes - libvpx/** is -text in ..\.gitattributes).
function Get-ComposedVpxLicense {
    param([Parameter(Mandatory)][string] $VpxDir)
    $rule = '----------------------------------------------------------------------------------------------'
    $parts = New-Object System.Collections.Generic.List[byte[]]
    $text = { param([string] $t) [System.Text.Encoding]::ASCII.GetBytes($t) }
    $file = { param([string] $rel) [System.IO.File]::ReadAllBytes((Join-Path $VpxDir $rel)) }
    $parts.Add((& $file 'LICENSE'))
    $parts.Add((& $text ("`n" + $rule + "`n" + 'Additional IP Rights Grant (Patents) - libvpx/PATENTS, verbatim:' + "`n" + $rule + "`n`n")))
    $parts.Add((& $file 'PATENTS'))
    $parts.Add((& $text ("`n" + $rule + "`n" + 'The WebM Project authors - libvpx/AUTHORS, verbatim:' + "`n" + $rule + "`n`n")))
    $parts.Add((& $file 'AUTHORS'))
    $parts.Add((& $text ("`n" + $rule + "`n" + "Third-party code compiled into this library, with its licence (verbatim from libvpx's" + "`n" +
                         'third_party/ folder):' + "`n" + $rule + "`n`n" + '=== x86inc.asm - third_party/x86inc (ISC; x86-64 builds only) ===' + "`n`n")))
    $parts.Add((& $file 'third_party\x86inc\LICENSE'))
    $all = New-Object System.Collections.Generic.List[byte]
    foreach ($p in $parts) { $all.AddRange($p) }
    return $all.ToArray()
}

function Get-Sha256 {
    param([Parameter(Mandatory)][string] $Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

# ---------------------------------------------------------------------------------------------
# THE WHOLE BUILD, for one RID. The two architecture scripts decide the route and call this.
#   -VcVarsArch   x64 | arm64 | x64_arm64     (vcvarsall argument, for the gate's cl/dumpbin)
#   -Platform     x64 | ARM64                 (CMake -A value)
#   -CanRun       can this host execute the target's code (false only for the arm64 cross route)
#   -NoAdopt      build + gate only; do not copy into src\...\runtimes
#   -AdoptCrossBuild  adopt a cross-built win-arm64 whose static checks passed but whose smoke
#                 test could not run (recorded as such in BUILD-INFO.txt). Use only when no ARM64
#                 Windows machine is available; prefer finishing the gate on one.
# Exit code: 0 = every check ran and passed (or -AdoptCrossBuild was given and only the smoke test
#            was unrun). 1 = a check failed OR could not run.
# ---------------------------------------------------------------------------------------------
function Invoke-WindowsVpxBuild {
    param(
        [Parameter(Mandatory)][string] $Rid,
        [Parameter(Mandatory)][string] $Platform,
        [Parameter(Mandatory)][string] $TargetCpu,
        [Parameter(Mandatory)][int]    $ExpectedMachine,
        [Parameter(Mandatory)][string] $VcVarsArch,
        [Parameter(Mandatory)][string] $Route,
        [Parameter(Mandatory)][bool]   $CanRun,
        [Parameter(Mandatory)][string] $BuildRoot,
        [Parameter(Mandatory)][string] $ScriptName,
        [switch] $NoAdopt,
        [switch] $AdoptCrossBuild
    )

    $toolsDir   = Split-Path -Parent $PSScriptRoot          # vpx-native-tools\
    $repoDir    = Split-Path -Parent $toolsDir
    $pins       = Read-Pins (Join-Path $toolsDir 'linux\pins.env')
    $smokeSrc   = Join-Path $toolsDir 'shim\smoke-test.c'
    $scratchDir = Join-Path $BuildRoot 'src'
    $buildDir   = Join-Path $BuildRoot 'build'
    $gateDir    = Join-Path $BuildRoot 'gate'
    $outDir     = Join-Path $toolsDir "output\$Rid"
    $startedAt  = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss') + ' UTC'
    $stopwatch  = [System.Diagnostics.Stopwatch]::StartNew()
    $osCaption  = (Get-CimInstance Win32_OperatingSystem).Caption
    $osVersion  = [System.Environment]::OSVersion.Version.ToString()

    Write-Host '=============================================================================='
    Write-Host " codebrix_vpx (libvpx $($pins['VPX_VERSION'])) - $Rid"
    Write-Host '=============================================================================='
    Write-Host "  started  : $startedAt"
    Write-Host "  host     : $env:PROCESSOR_ARCHITECTURE, $osCaption $osVersion"
    Write-Host "  route    : $Route"
    Write-Host "  source   : $toolsDir\{libvpx,generated,shim}  (vendored - nothing is downloaded)"
    Write-Host ''

    # --- 1. prerequisites, all of them, before anything is compiled ------------------------------
    Write-Host '--- prerequisites ---'
    foreach ($required in @((Join-Path $toolsDir "$($pins['VPX_DIR'])\vp9\vp9_cx_iface.c"), (Join-Path $toolsDir 'generated\x86_64-msvc\sources.txt'), (Join-Path $toolsDir 'generated\arm64-msvc\sources.txt'),
                            (Join-Path $toolsDir "$($pins['VPX_DIR'])\LICENSE"), (Join-Path $toolsDir "$($pins['VPX_DIR'])\PATENTS"),
                            (Join-Path $toolsDir 'shim\CMakeLists.txt'), (Join-Path $toolsDir 'shim\codebrix_vpx_encoder.c'), (Join-Path $toolsDir 'shim\codebrix_vpx_decoder.c'), $smokeSrc,
                            (Join-Path $toolsDir "licenses\$($pins['LICENSE_VPX_NAME'])"))) {
        if (-not (Test-Path -LiteralPath $required)) { throw "$required is missing. It is part of the repository; restore it from git." }
    }
    $vs = Find-VisualStudio
    Write-Host "  Visual Studio: $($vs.DisplayName) $($vs.DisplayVersion) [$($vs.Version)] at $($vs.Path)"
    $vcvarsall = Get-VcVarsAllPath $vs.Path
    if ($Platform -eq 'ARM64' -and -not (Test-Arm64ToolsPresent $vs.Path)) {
        throw @"
The ARM64 C++ build tools are not installed in THIS Visual Studio instance ($($vs.Path)).
Add the component "MSVC v143 - VS 2022 C++ ARM64/ARM64EC build tools (Latest)" - or the
equivalent "MSVC Build Tools for ARM64/ARM64EC" in newer Visual Studio - to that instance.
(The check reads this instance's filesystem on purpose.)
"@
    }
    Import-DeveloperEnvironment -VcVarsAll $vcvarsall -ArchArgument $VcVarsArch

    $clPath    = Assert-OnPath 'cl'      'cl ships with the "Desktop development with C++" workload; it should be on PATH inside the developer environment.'
    $dumpbin   = Assert-OnPath 'dumpbin' 'dumpbin ships with the C++ toolset; it should be on PATH inside the developer environment.'
    $cmakePath = Assert-OnPath 'cmake'   'Install it: winget install Kitware.CMake   (>= 3.16; Visual Studio 2026 needs a cmake that knows the "Visual Studio 18 2026" generator)'
    $cmakeVersion = (Invoke-Native 'cmake' @('--version') | Select-Object -First 1)
    # win-x64 assembles libvpx's x86-64 SIMD with nasm (never yasm): on PATH, named if missing.
    $nasmPath = 'not needed (no x86 assembly for this RID)'; $nasmVersion = ''
    if ($TargetCpu -eq 'x86_64') {
        $nasmPath = Assert-OnPath 'nasm' 'libvpx''s x86-64 assembly needs nasm (2.16.03 is what the Linux/Android builds use; any 2.14+ works). Install it: winget install NASM.NASM   (then open a new prompt so PATH has it)'
        $nasmVersion = (Invoke-Native 'nasm' @('-v') | Select-Object -First 1)
    }
    $generator = Get-VsGenerator -VsMajor $vs.Major
    $clVersion = Get-ClVersionLine
    $sdkVersion = if ($env:WindowsSDKVersion) { $env:WindowsSDKVersion.TrimEnd('\') } else { 'unknown' }

    Write-Host "  cl       : $clVersion  [$clPath]"
    Write-Host "  dumpbin  : $dumpbin"
    Write-Host "  cmake    : $cmakeVersion  [$cmakePath]"
    Write-Host "  generator: $generator -A $Platform"
    Write-Host "  Win SDK  : $sdkVersion"
    Write-Host "  nasm     : $nasmVersion  [$nasmPath]"
    if ($CanRun) { Write-Host '  execute  : this host runs the target architecture - the full gate will be applied' }
    else { Write-Host '  execute  : this host CANNOT run the target architecture - the smoke test cannot run and will be reported as a failure' }
    Write-Host ''

    # --- 2. source + build -------------------------------------------------------------------------
    Write-Host '--- source ---'
    $patchesApplied = Copy-SourceToScratch -ToolsDir $toolsDir -ScratchDir $scratchDir -Pins $pins
    Write-Host "  patches applied: $patchesApplied"
    Write-Host ''

    Write-Host '--- building ---'
    $options = Get-VpxWindowsCmakeOptions -TargetCpu $TargetCpu
    $builtDll = Invoke-VpxBuild -ScratchDir $scratchDir -BuildDir $buildDir -Generator $generator -Platform $Platform `
                                   -VsInstallPath $vs.Path -CmakeOptions $options
    Write-Host ''

    Write-Host '--- smoke test program ---'
    $smokeExe = Build-SmokeTest -BuiltExe $script:BuiltSmokeExe -GateDir $gateDir
    $smokeMachine = Get-PeMachine $smokeExe
    if ($smokeMachine -ne $ExpectedMachine) {
        throw ('smoke-test.exe was compiled for machine 0x{0:X4}, not 0x{1:X4}: the -A platform ({2}) did not take for the smoke test.' -f $smokeMachine, $ExpectedMachine, $Platform)
    }
    Write-Host "  $smokeExe (machine 0x$('{0:X4}' -f $smokeMachine))"
    Write-Host ''

    # --- 3. collect ---------------------------------------------------------------------------------
    Write-Host '--- collecting ---'
    if (Test-Path -LiteralPath $outDir) { Remove-Item -LiteralPath $outDir -Recurse -Force }
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    $dllPath = Join-Path $outDir 'codebrix_vpx.dll'
    Copy-Item -LiteralPath $builtDll -Destination $dllPath
    $builtPdb = [System.IO.Path]::ChangeExtension($builtDll, '.pdb')
    $pdbPath = Join-Path $outDir 'codebrix_vpx.pdb'
    if (Test-Path -LiteralPath $builtPdb) {
        Copy-Item -LiteralPath $builtPdb -Destination $pdbPath
        Write-Host '  codebrix_vpx.pdb kept beside the DLL (crash triage; NOT shipped - goes to ..\unstripped\<rid>\ on adoption)'
    }
    else { Write-Host '  [warn] no codebrix_vpx.pdb was produced - the options ask for /Z7 and /DEBUG; check build.log.' }
    # LICENSE-Vpx.txt comes from the ONE committed file, written and checked by
    # ..\licenses\compose-license-vpx.sh (re-composed and compared by the gate below).
    Copy-Item -LiteralPath (Join-Path $toolsDir "licenses\$($pins['LICENSE_VPX_NAME'])") -Destination (Join-Path $outDir $pins['LICENSE_VPX_NAME'])
    Copy-Item -LiteralPath (Join-Path $buildDir 'build.log') -Destination (Join-Path $outDir 'build.log')
    # The gate's smoke-test.exe (compiled for the TARGET) is kept beside the output too, as
    # ..\output\README.txt says: $BuildRoot defaults to %TEMP% and may be cleaned, and for a
    # cross-built win-arm64 this is the program that finishes the gate on an ARM64 machine.
    Copy-Item -LiteralPath $smokeExe -Destination (Join-Path $outDir 'smoke-test.exe')
    Write-Host "  $($pins['LICENSE_VPX_NAME']) = licenses\LICENSE-Vpx.txt (libvpx LICENSE + PATENTS + AUTHORS + x86inc)"
    Write-Host "  smoke-test.exe (target architecture) kept in output\$Rid\"
    Write-Host ''

    # --- 4. the gate --------------------------------------------------------------------------------
    Write-Host '--- verifying ---'
    $machineName = if ($ExpectedMachine -eq 0xAA64) { 'ARM64' } else { 'x64' }
    $smokeOutput = Test-CodebrixVpxDll -DllPath $dllPath -ExpectedMachine $ExpectedMachine -ExpectedMachineName $machineName `
                                          -Pins $pins -ToolsDir $toolsDir -GateDir $gateDir -CanRunTargetBinaries $CanRun

    $complete = ($script:GateFailures.Count -eq 0)
    $staticFailures = @($script:GateFailures | Where-Object { $_ -notlike 'smoke test NOT RUN*' })
    if ($staticFailures.Count -gt 0) {
        Write-Host ''
        Write-Host "VERIFICATION FAILED for $Rid. $outDir is left for inspection, but this build must not be adopted."
        exit 1
    }
    $gateStatus = if ($complete) { 'COMPLETE - every check ran and passed' }
                  else { 'INCOMPLETE - cross-built; the static checks passed, the smoke test is UNRUN (this host cannot execute ARM64).' }

    # --- 5. record ----------------------------------------------------------------------------------
    $sha = Get-Sha256 $dllPath
    $size = (Get-Item -LiteralPath $dllPath).Length
    $pdbLine = if (Test-Path -LiteralPath $pdbPath) { "codebrix_vpx.pdb, $((Get-Item -LiteralPath $pdbPath).Length) bytes, sha256 $(Get-Sha256 $pdbPath) (not shipped)" } else { 'none produced' }
    $sumLines = foreach ($name in @('codebrix_vpx.dll', 'codebrix_vpx.pdb', $pins['LICENSE_VPX_NAME'], 'smoke-test.exe')) {
        $p = Join-Path $outDir $name
        if (Test-Path -LiteralPath $p) { "$(Get-Sha256 $p)  $name" }
    }
    # LF line endings and no BOM, so `sha256sum -c` on Linux or macOS can check the file as is.
    [System.IO.File]::WriteAllText((Join-Path $outDir 'SHA256SUMS.txt'), (($sumLines -join "`n") + "`n"))
    $stopwatch.Stop()

    $buildInfoText = @"
codebrix_vpx native library - build information
==============================================================================
RID              : $Rid
Gate status      : $gateStatus
Built            : $startedAt
Build duration   : $([int]$stopwatch.Elapsed.TotalSeconds)s
Built by         : vpx-native-tools\windows\$ScriptName  (route: $Route)

Build machine
------------------------------------------------------------------------------
OS               : $osCaption $osVersion ($env:PROCESSOR_ARCHITECTURE)
Visual Studio    : $($vs.DisplayName) $($vs.DisplayVersion) [$($vs.Version)]
                   $($vs.Path)
cl               : $clVersion
Windows SDK      : $sdkVersion
cmake            : $cmakeVersion
generator        : $generator -A $Platform (CMAKE_GENERATOR_INSTANCE = the instance above)
nasm             : $nasmVersion  [$nasmPath]

Source (vendored in-repo; nothing fetched at build time)
------------------------------------------------------------------------------
libvpx           : $($pins['VPX_VERSION']) (libvpx\)
Shim             : shim\codebrix_vpx.h + codebrix_vpx_encoder.c, codebrix_vpx_decoder.c, vp9_current_size.c (API version 1)
Patches applied  : $patchesApplied

Configuration
------------------------------------------------------------------------------
cmake options    : $($options -join "`n                   ")
CRT              : static (MultiThreaded) - no Visual C++ Redistributable needed
Hardening        : shim\CMakeLists.txt adds /GS /guard:cf (libvpx included) and links with /guard:cf;
                   gate: $($script:HardeningRecord)
libvpx config    : $($script:VpxConfig)
assembler        : $($script:AsmUsed)
third_party      : $(if ($script:ThirdParty) { $script:ThirdParty } else { 'none' })
Build warnings   : shim + smoke test $($script:ShimWarnings); total incl. libvpx and the linker $($script:BuildWarnings)

Result
------------------------------------------------------------------------------
File             : codebrix_vpx.dll  (DllImport("codebrix_vpx") probes this name)
Size             : $size bytes
SHA256           : $sha
Debug symbols    : $pdbLine
Licence beside   : $($pins['LICENSE_VPX_NAME']) (libvpx BSD-3-Clause + its patent grant + AUTHORS + x86inc ISC)

Smoke test ($(if ($CanRun) { 'ran on this machine' } else { 'NOT RUN - cross build' }))
------------------------------------------------------------------------------
$(($smokeOutput | ForEach-Object { "  $_" }) -join "`n")
"@
    Set-Content -LiteralPath (Join-Path $outDir 'BUILD-INFO.txt') -Value $buildInfoText -Encoding UTF8

    Write-Host ''
    Write-Host '--- done ---'
    Write-Host "  $dllPath"
    Write-Host "  sha256 $sha"
    Write-Host "  $([int]$stopwatch.Elapsed.TotalSeconds)s"
    Write-Host ''

    # --- 6. adopt -----------------------------------------------------------------------------------
    $adopt = (-not $NoAdopt) -and ($complete -or $AdoptCrossBuild)
    if ($adopt) {
        $dest = Join-Path $repoDir "src\CodeBrix.VideoEncoding.Vpx\runtimes\$Rid\native"
        New-Item -ItemType Directory -Path $dest -Force | Out-Null
        foreach ($name in @('codebrix_vpx.dll', $pins['LICENSE_VPX_NAME'])) {
            Copy-Item -LiteralPath (Join-Path $outDir $name) -Destination (Join-Path $dest $name) -Force
        }
        Write-Host "adopted -> src\CodeBrix.VideoEncoding.Vpx\runtimes\$Rid\native\ (codebrix_vpx.dll + $($pins['LICENSE_VPX_NAME']))"
        if (Test-Path -LiteralPath $pdbPath) {
            $unstripped = Join-Path $toolsDir "unstripped\$Rid"
            New-Item -ItemType Directory -Path $unstripped -Force | Out-Null
            Copy-Item -LiteralPath $pdbPath -Destination (Join-Path $unstripped 'codebrix_vpx.pdb') -Force
            Write-Host "        -> vpx-native-tools\unstripped\$Rid\codebrix_vpx.pdb"
        }
        if (-not $complete) { Write-Host '  [note] adopted with -AdoptCrossBuild: run output\win-arm64\smoke-test.exe on an ARM64 Windows machine to complete the gate.' }
        Write-Host "Record the build in ..\BUILD-PROVENANCE.txt (replace the NOT YET BUILT block for $Rid) from"
        Write-Host "output\$Rid\BUILD-INFO.txt, then commit the adopted files."
    }
    elseif ($NoAdopt) { Write-Host "-NoAdopt: not copied into the package. Result stays in output\$Rid." }

    if (-not $complete -and -not $AdoptCrossBuild) {
        Write-Host 'GATE INCOMPLETE: this DLL was cross-built and has NOT been executed, so it was NOT adopted.'
        Write-Host 'Run build-win-arm64.ps1 on an ARM64 Windows machine, or re-run here with -AdoptCrossBuild.'
        exit 1
    }
    exit 0
}
