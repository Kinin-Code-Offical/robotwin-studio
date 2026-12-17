#!/usr/bin/env bash
# [esp32-linux] Builds the binary every exported FMU carries on Linux: RobotWin's solver compiled with NativeAOT into
# builds/RobotWin.FmuRuntime/Release/net10.0/linux-x64/publish/robotwin_fmu.so (the FMI 2.0 and 3.0 functions, nothing to
# install on the importer's side). Needs the .NET SDK, clang and zlib's headers (Debian, Ubuntu: clang zlib1g-dev).
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
dotnet publish "$root/tools/RobotWin.FmuRuntime" -c Release -r linux-x64 -nologo -p:SuppressTrimAnalysisWarnings=true
so="$root/builds/RobotWin.FmuRuntime/Release/net10.0/linux-x64/publish/robotwin_fmu.so"
echo "FMU runtime: $so ($(du -h "$so" | cut -f1))"
