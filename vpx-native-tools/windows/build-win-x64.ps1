# =============================================================================================
# build-win-x64.ps1 - build codebrix_vpx.dll for the win-x64 runtime identifier
# =============================================================================================
#
#   Adapted from CodeBrix.VideoEncoding.Av1's script of the same name. Every run is recorded in
#   ..\BUILD-PROVENANCE.txt; if something breaks, fix it IN THE SCRIPT (or build-common.ps1) and record it there.
#
# USAGE (from any PowerShell prompt - the script sets up the compiler environment itself):
#
#     cd vpx-native-tools\windows
#     .\build-win-x64.ps1              # build, gate, and (gate COMPLETE) adopt into src\
#     .\build-win-x64.ps1 -NoAdopt     # build + gate only
#
# MSVC (cl) through CMake's Visual Studio generator, -A x64, static CRT. Output:
# ..\output\win-x64\ ; adopted into ..\..\src\CodeBrix.VideoEncoding.Vpx\runtimes\win-x64\native\
# (codebrix_vpx.dll + LICENSE-Vpx.txt), the .pdb into ..\unstripped\win-x64\.
# It installs nothing. Anything missing is named, with the command that installs it.
# Prerequisites: Visual Studio 2022+ (or Build Tools) with "Desktop development with C++",
# cmake >= 3.16 and nasm on PATH (libvpx's x86-64 assembly).
# =============================================================================================

[CmdletBinding()]
param(
    # Where cmake builds and the gate runs. Kept out of the repository.
    [string] $BuildRoot = (Join-Path $env:TEMP 'codebrix-vpx-build-win-x64'),
    [switch] $NoAdopt
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. "$PSScriptRoot\build-common.ps1"

if ($env:PROCESSOR_ARCHITECTURE -ne 'AMD64') {
    throw "build-win-x64.ps1 runs on an x64 Windows machine; this host is $env:PROCESSOR_ARCHITECTURE."
}

Invoke-WindowsVpxBuild -Rid 'win-x64' -Platform 'x64' -TargetCpu 'x86_64' -ExpectedMachine 0x8664 -VcVarsArch 'x64' `
                          -Route 'native (x64 host)' -CanRun $true -BuildRoot $BuildRoot `
                          -ScriptName 'build-win-x64.ps1' -NoAdopt:$NoAdopt
