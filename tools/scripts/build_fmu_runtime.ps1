# [fmu-export] Builds the binary every exported circuit FMU carries: RobotWin's solver compiled with NativeAOT into
# builds/RobotWin.FmuRuntime/Release/net10.0/win-x64/publish/robotwin_fmu.dll (one DLL with the FMI 2.0 co-simulation
# functions, nothing to install on the importer's side). The Studio's build copies it to FmuRuntime\ next to the app.
# Needs the .NET SDK and Visual Studio's C++ tools (the native linker).
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
# NativeAOT finds the linker through vswhere, which the Visual Studio installer keeps outside PATH
$installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if (Test-Path (Join-Path $installer 'vswhere.exe')) { $env:PATH = "$installer;$env:PATH" }
dotnet publish (Join-Path $root 'tools\RobotWin.FmuRuntime') -c Release -r win-x64 -nologo -p:SuppressTrimAnalysisWarnings=true
if ($LASTEXITCODE -ne 0) { throw "FMU runtime build failed ($LASTEXITCODE)" }
$dll = Join-Path $root 'builds\RobotWin.FmuRuntime\Release\net10.0\win-x64\publish\robotwin_fmu.dll'
Write-Host ("FMU runtime: {0} ({1:N1} MB)" -f $dll, ((Get-Item $dll).Length / 1MB))
