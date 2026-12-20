# Builds the one installer and the components it installs (into builds\installer\release):
#   RobotWinStudio-Setup-<version>.exe        the setup, small: it takes the chosen components from the GitHub release
#                                             (or from its own folder / /SOURCE=), checks each with SHA-256 and installs
#                                             them: full, lite or custom; for this user, all users or portable
#   RobotWinStudio-<version>-app.rwpack       the app (framework-dependent: it finds .NET in its dotnet\ folder first,
#                                             then the PC's)
#   RobotWinStudio-<version>-dotnet.rwpack    the .NET 10 Desktop Runtime, laid out for the app's dotnet\ folder
#   RobotWinStudio-<version>-arduino.rwpack   arduino-cli + the AVR core + the library list (tools\arduino)
#   RobotWinStudio-<version>-occt.rwpack      the Open CASCADE bridge for STEP / IGES (occt\)
#   RobotWinStudio-<version>-app-arm64.rwpack, -dotnet-arm64.rwpack, -occt-arm64.rwpack
#                                             [kurulum-arm64] the same for Windows on ARM: the setup takes them on an
#                                             ARM64 PC (the Arduino compiler is x64 there too, emulated); -NoArm64 leaves
#                                             them out
# Steps:
#   1. publishes the app (win-x64, framework-dependent, ReadyToRun)
#   2. lays out each component's folder (builds\installer\components\<id>); the Arduino compiler is downloaded once
#      from arduino.cc into builds\installer\arduino-ready and proven by compiling a sketch (-NoArduino leaves it out,
#      for quick local builds); the runtime is this machine's .NET 10 (the SDK's own)
#   3. compiles the native setup (Installer/setup.cpp) with MSVC, packs every component with it (LZMS, Windows
#      Compression API), writes their sizes and SHA-256 into components.h and compiles the setup again with them
#   4. proves the result: the setup installs every component from the release folder into a portable folder, and each
#      file must arrive as it was (-NoCheck skips it)
# [kurulum-delta] Every component's list of files is published beside its pack (RobotWinStudio-<version>-<id>.files:
# "sha256<TAB>size<TAB>path" lines). With -Previous <version> (or "latest", the newest published release) each component
# also gets a pack of the files that changed since that release (RobotWinStudio-<version>-<id>-from-<previous>.rwpack):
# an update from it takes that instead of the whole component. -CheckUpdate proves it: the previous release's setup
# installs it into a portable folder, this setup updates it from the release folder, and every file must be this one's.
# Usage:  powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1 [-Version 0.15.10] [-Repo owner/name] [-NoArduino]
#                     [-Previous 0.13.0|latest [-CheckUpdate]]
param(
    [string]$Version = "0.15.10",
    [string]$Repo = "Kinin-Code-Offical/robotwin-studio",
    [switch]$NoArduino,
    [switch]$NoArm64,
    [switch]$NoCheck,
    [string]$Previous = "",
    [switch]$CheckUpdate,
    [string]$ArduinoCliUrl = "https://downloads.arduino.cc/arduino-cli/arduino-cli_latest_Windows_64bit.zip",
    [string]$AvrCore = "1.8.6"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "builds\installer"
$publish = Join-Path $out "publish"
$obj = Join-Path $out "obj"
$parts = Join-Path $out "components"
$release = Join-Path $out "release"
New-Item -ItemType Directory -Force $out, $obj | Out-Null
foreach ($d in $publish, $parts, $release) { if (Test-Path $d) { Remove-Item -Recurse -Force $d } }
New-Item -ItemType Directory -Force $parts, $release | Out-Null

Write-Host "1/4 Uygulama yayınlanıyor…"
# [fmu-export] the solver every exported circuit FMU carries (NativeAOT); the app's publish copies it to FmuRuntime\
& (Join-Path $PSScriptRoot "scripts\build_fmu_runtime.ps1")
# ReadyToRun: the app's code compiled ahead of time (crossgen2), so the first start and the first opening of each page
# do not wait for the JIT (first window 1174 -> 712 ms on a cold start, World page opened 3.5-4.1 -> 2.9 s).
dotnet publish "$root\Studio\RobotWin.Studio\RobotWin.Studio.csproj" -c Release -r win-x64 --self-contained false `
    -p:Version=$Version -p:DebugType=None -p:PublishReadyToRun=true -o $publish | Out-Host
if ($LASTEXITCODE -ne 0) { throw "dotnet publish başarısız" }

Write-Host "2/4 Bileşenler hazırlanıyor…"
# app: the published app; the Open CASCADE bridge is a component of its own
$app = Join-Path $parts "app"
Move-Item $publish $app
$occtIn = Join-Path $app "occt"
if (Test-Path $occtIn) {
    $occt = Join-Path $parts "occt"
    New-Item -ItemType Directory -Force $occt | Out-Null
    Move-Item $occtIn (Join-Path $occt "occt")
    Copy-Item (Join-Path $root "third_party\occt\LICENSE_LGPL_21.txt"), (Join-Path $root "third_party\occt\OCCT_LGPL_EXCEPTION.txt") (Join-Path $occt "occt")
}

# [kurulum-arm64] the app for Windows on ARM: the same publish for win-arm64 (its Open CASCADE bridge the ARM64 build)
if (-not $NoArm64) {
    $publishArm = Join-Path $out "publish-arm64"
    if (Test-Path $publishArm) { Remove-Item -Recurse -Force $publishArm }
    dotnet publish "$root\Studio\RobotWin.Studio\RobotWin.Studio.csproj" -c Release -r win-arm64 --self-contained false `
        -p:Version=$Version -p:DebugType=None -p:PublishReadyToRun=true -o $publishArm | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish (win-arm64) başarısız" }
    $appArm = Join-Path $parts "app-arm64"
    Move-Item $publishArm $appArm
    # [kurulum-arm64] an FMU whose only binary is x64 cannot be loaded by the ARM64 app: it runs in this x64 host, which
    # Windows runs emulated (Fmi/FmuSandbox.cs FindHost(X64)); self-contained, as the install's .NET is ARM64's
    dotnet publish "$root\tools\RobotWin.Headless\RobotWin.Headless.csproj" -c Release -r win-x64 --self-contained true `
        -p:Version=$Version -p:DebugType=None -o (Join-Path $appArm "x64host") | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish (x64 FMU sunucusu) başarısız" }
    $occtArmIn = Join-Path $appArm "occt"
    if (Test-Path $occtArmIn) {
        $occtArm = Join-Path $parts "occt-arm64"
        New-Item -ItemType Directory -Force $occtArm | Out-Null
        Move-Item $occtArmIn (Join-Path $occtArm "occt")
        Copy-Item (Join-Path $root "third_party\occt\LICENSE_LGPL_21.txt"), (Join-Path $root "third_party\occt\OCCT_LGPL_EXCEPTION.txt") (Join-Path $occtArm "occt")
    }
}

# dotnet: this machine's .NET 10 Desktop Runtime (host\fxr and the two shared frameworks of one version) laid out as a
# .NET installation; RobotWinStudio.exe looks for it in its dotnet\ folder before the PC's (AppHostDotNetSearch).
$dotnetRoot = if ($env:DOTNET_ROOT -and (Test-Path (Join-Path $env:DOTNET_ROOT "shared"))) { $env:DOTNET_ROOT } else { Split-Path -Parent (Get-Command dotnet).Source }
function Get-Versions($dir, $pattern = '^10\.0\.\d+$') { @(Get-ChildItem $dir -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -match $pattern } | ForEach-Object { $_.Name }) }
$desktop = Get-Versions (Join-Path $dotnetRoot "shared\Microsoft.WindowsDesktop.App")
$runtime = @(Get-Versions (Join-Path $dotnetRoot "shared\Microsoft.NETCore.App") | Where-Object { $desktop -contains $_ } | Sort-Object { [version]$_ } -Descending)
if ($runtime.Count -eq 0) { throw ".NET 10 Masaüstü Çalışma Zamanı bulunamadı: $dotnetRoot" }
$rt = $runtime[0]
$fxr = Join-Path $dotnetRoot "host\fxr\$rt"
if (-not (Test-Path $fxr)) {
    # hostfxr starts any older runtime: without the runtime's own, the newest 10.0 or later one
    $f = @(Get-Versions (Join-Path $dotnetRoot "host\fxr") '^\d+\.\d+\.\d+$' | Where-Object { ([version]$_).Major -ge 10 } | Sort-Object { [version]$_ } -Descending)
    if ($f.Count -eq 0) { throw "hostfxr 10.0 ya da sonrası bulunamadı: $dotnetRoot" }
    $fxr = Join-Path $dotnetRoot "host\fxr\$($f[0])"
}
$dn = Join-Path $parts "dotnet\dotnet"
foreach ($d in "host\fxr", "shared\Microsoft.NETCore.App", "shared\Microsoft.WindowsDesktop.App") { New-Item -ItemType Directory -Force (Join-Path $dn $d) | Out-Null }
Copy-Item -Recurse $fxr (Join-Path $dn "host\fxr\")
Copy-Item -Recurse (Join-Path $dotnetRoot "shared\Microsoft.NETCore.App\$rt") (Join-Path $dn "shared\Microsoft.NETCore.App\")
Copy-Item -Recurse (Join-Path $dotnetRoot "shared\Microsoft.WindowsDesktop.App\$rt") (Join-Path $dn "shared\Microsoft.WindowsDesktop.App\")
foreach ($f in "LICENSE.txt", "ThirdPartyNotices.txt") { if (Test-Path (Join-Path $dotnetRoot $f)) { Copy-Item (Join-Path $dotnetRoot $f) $dn } }
"  .NET $rt (hostfxr $(Split-Path -Leaf $fxr)) <- $dotnetRoot" | Write-Host

# [kurulum-arm64] the same .NET for ARM64: Microsoft's zips of this version (the runtime with its host, and the Windows
# Desktop framework), laid out the same way
if (-not $NoArm64) {
    $rtArm = Join-Path $obj "dotnet-arm64"
    if (Test-Path $rtArm) { Remove-Item -Recurse -Force $rtArm }
    foreach ($z in @(("Runtime", "dotnet-runtime-$rt-win-arm64.zip"), ("WindowsDesktop", "windowsdesktop-runtime-$rt-win-arm64.zip"))) {
        $zipArm = Join-Path $out $z[1]
        if (-not (Test-Path $zipArm)) {
            [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
            $ProgressPreference = "SilentlyContinue"
            Invoke-WebRequest -UseBasicParsing -Uri "https://builds.dotnet.microsoft.com/dotnet/$($z[0])/$rt/$($z[1])" -OutFile $zipArm
        }
        Expand-Archive -Force $zipArm -DestinationPath $rtArm
    }
    $dnArm = Join-Path $parts "dotnet-arm64\dotnet"
    foreach ($d in "host\fxr", "shared\Microsoft.NETCore.App", "shared\Microsoft.WindowsDesktop.App") {
        if (-not (Test-Path (Join-Path $rtArm $d))) { throw "ARM64 çalışma zamanında $d yok" }
        New-Item -ItemType Directory -Force (Split-Path -Parent (Join-Path $dnArm $d)) | Out-Null
        Copy-Item -Recurse (Join-Path $rtArm $d) (Join-Path $dnArm $d)
    }
    foreach ($f in "LICENSE.txt", "ThirdPartyNotices.txt") { if (Test-Path (Join-Path $rtArm $f)) { Copy-Item (Join-Path $rtArm $f) $dnArm } }
    "  .NET $rt ARM64 <- dotnet-runtime-$rt-win-arm64.zip, windowsdesktop-runtime-$rt-win-arm64.zip" | Write-Host
}

if (-not $NoArduino) {
    Write-Host "  Arduino derleyicisi (arduino-cli + AVR çekirdeği $AvrCore)…"
    $ready = Join-Path $out "arduino-ready"
    $avrDir = Join-Path $ready "data\packages\arduino\hardware\avr"
    if (-not (Test-Path $avrDir)) {
        if (Test-Path $ready) { Remove-Item -Recurse -Force $ready }
        New-Item -ItemType Directory -Force $ready | Out-Null
        $zip = Join-Path $obj "arduino-cli.zip"
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $ProgressPreference = "SilentlyContinue"   # Windows PowerShell's progress bar slows downloads and unzips many times over
        Invoke-WebRequest -UseBasicParsing -Uri $ArduinoCliUrl -OutFile $zip
        Expand-Archive -Force $zip -DestinationPath $ready
        $cli = Join-Path $ready "arduino-cli.exe"
        if (-not (Test-Path $cli)) { throw "arduino-cli.exe zip içinde yok" }
        $env:ARDUINO_DIRECTORIES_DATA = Join-Path $ready "data"
        $env:ARDUINO_DIRECTORIES_DOWNLOADS = Join-Path $obj "arduino-downloads"
        $env:ARDUINO_DIRECTORIES_USER = Join-Path $obj "arduino-user"
        # arduino-cli reports progress and warnings on stderr; under "Stop" Windows PowerShell would turn a line there
        # into a terminating error. Each step's exit code is checked instead.
        $eap = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        try {
            & $cli core update-index | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "arduino-cli core update-index başarısız" }
            & $cli core install "arduino:avr@$AvrCore" | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "arduino-cli core install arduino:avr@$AvrCore başarısız" }
            & $cli lib update-index | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "arduino-cli lib update-index başarısız" }
            # Proof that the toolchain builds before it is packed: a blink sketch for the Uno.
            $sketch = Join-Path $obj "arduino-check\blink"
            New-Item -ItemType Directory -Force $sketch | Out-Null
            "void setup() { pinMode(13, OUTPUT); }`nvoid loop() { digitalWrite(13, !digitalRead(13)); delay(500); }`n" |
                Set-Content -Encoding ascii (Join-Path $sketch "blink.ino")
            & $cli compile --fqbn arduino:avr:uno --output-dir (Join-Path $obj "arduino-check\out") $sketch | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "Arduino derleyicisi örnek çizimi derleyemedi" }
        }
        finally {
            $ErrorActionPreference = $eap
            Remove-Item Env:ARDUINO_DIRECTORIES_DATA, Env:ARDUINO_DIRECTORIES_DOWNLOADS, Env:ARDUINO_DIRECTORIES_USER -ErrorAction SilentlyContinue
        }
    }

    $dest = Join-Path $parts "arduino\tools\arduino"
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item -Recurse -Force (Join-Path $ready "*") $dest
    # [uzun-yol] The AVR core's firmwares\ (the WiFi shield's and the USB chip's firmware sources) is used by neither the
    # build nor the upload; its paths were the component's longest (175 characters under the install folder).
    Get-ChildItem -Directory (Join-Path $dest "data\packages\arduino\hardware\avr\*\firmwares") -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
    Copy-Item -Force (Join-Path $root "tools\arduino-OKUBENI.txt") (Join-Path $dest "OKUBENI.txt")
}

Write-Host "3/4 Kurulum programı derleniyor, bileşenler paketleniyor…"
$num = ((($Version -replace '[^0-9.].*$', '').Split('.') | Where-Object { $_ -ne '' }) + @('0','0','0','0'))[0..3] -join ','
@(
    '#pragma once',
    "#define RW_VERSION_W L`"$Version`"",
    "#define RW_VERSION_STR `"$Version`"",
    "#define RW_VERSION_NUM $num"
) | Set-Content -Encoding ascii (Join-Path $obj "version.h")

# The languages the app has: English (its main one), Turkish (the interface's own), then the other built-in packs.
$languages = @()
foreach ($f in Get-ChildItem "$root\Studio\RobotWin.Studio\Lang\*.json" | Sort-Object @{ Expression = { if ($_.BaseName -eq 'en') { 0 } else { 1 } } }, Name) {
    $head = [IO.File]::ReadAllText($f.FullName, [Text.Encoding]::UTF8)
    $name = if ($head -match '"language"\s*:\s*"([^"]+)"') { $Matches[1] } else { $f.BaseName }
    $languages += [pscustomobject]@{ Id = $f.BaseName; Name = $name }
    if ($f.BaseName -eq 'en') { $languages += [pscustomobject]@{ Id = 'tr'; Name = 'Türkçe' } }
}
if (-not ($languages | Where-Object { $_.Id -eq 'tr' })) { $languages += [pscustomobject]@{ Id = 'tr'; Name = 'Türkçe' } }

function Write-Components($entries) {
    $lines = @('#pragma once', "#define RW_REPO L`"$Repo`"", 'static const ComponentInfo ReleaseComponents[] =', '{')
    foreach ($e in $entries) {
        # [kurulum-delta] the delta pack against the previous release, when there is one
        $d = if ($e.PSObject.Properties['Delta']) { "L`"$($e.Delta)`", L`"$($e.DeltaFrom)`", $($e.DeltaSize)ULL, `"$($e.DeltaSha256)`"" } else { "nullptr, nullptr, 0, nullptr" }
        $lines += "    { L`"$($e.Id)`", L`"$($e.File)`", $($e.Size)ULL, $($e.Installed)ULL, $($e.Files)u, $($e.Longest)u, `"$($e.Sha256)`", $d },"
    }
    $lines += '    { nullptr, nullptr, 0, 0, 0, 0, nullptr, nullptr, nullptr, 0, nullptr }', '};', 'static const LanguageInfo Languages[] =', '{'
    foreach ($l in $languages) { $lines += "    { L`"$($l.Id)`", L`"$($l.Name)`" }," }
    $lines += '    { nullptr, nullptr }', '};'
    [IO.File]::WriteAllLines((Join-Path $obj "components.h"), [string[]]$lines, (New-Object Text.UTF8Encoding $false))
}

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw "Visual Studio C++ araçları bulunamadı" }
$vcvars = Join-Path $vs "VC\Auxiliary\Build\vcvars64.bat"
function Build-Setup($exe) {
    $cmd = "`"$vcvars`" >nul && cd /d `"$root\Installer`" && rc /nologo /i `"$obj`" /fo `"$obj\setup.res`" setup.rc && " +
           "cl /nologo /I`"$obj`" /std:c++20 /O2 /EHsc /MT /utf-8 /W3 /Fo`"$obj\\`" setup.cpp `"$obj\setup.res`" /link /SUBSYSTEM:WINDOWS /MANIFEST:NO /OUT:`"$exe`""
    if (Test-Path $exe) { Remove-Item -Force $exe }
    cmd /c $cmd | Out-Host
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $exe)) { throw "setup.cpp derlenemedi" }
}

# The setup packs its own components: built once without a list, then again with the list it will install.
Write-Components @()
$packer = Join-Path $obj "setup-packer.exe"
Build-Setup $packer
$entries = @()
foreach ($id in "app", "dotnet", "arduino", "occt", "app-arm64", "dotnet-arm64", "occt-arm64") {
    $dir = Join-Path $parts $id
    if (-not (Test-Path $dir)) { continue }
    $file = "RobotWinStudio-$Version-$id.rwpack"
    $target = Join-Path $release $file
    $p = Start-Process -FilePath $packer -ArgumentList "--pack", "`"$dir`"", "`"$target`"" -Wait -PassThru -NoNewWindow
    if ($p.ExitCode -ne 0 -or -not (Test-Path $target)) { throw "$id paketlenemedi ($($p.ExitCode))" }
    $files = @(Get-ChildItem $dir -Recurse -File)
    # [uzun-yol] the longest path the component needs under the install folder: its own files', and avr-gcc's reach to
    # its headers and libraries ("bin\..\lib\gcc\avr\<version>\..\..\..\..\avr\…"); the setup refuses a folder too deep
    $base = (Get-Item $dir).FullName.TrimEnd('\').Length + 1
    $longest = [int]($files | ForEach-Object { $_.FullName.Length - $base } | Measure-Object -Maximum).Maximum
    foreach ($gcc in @(Get-ChildItem -Directory -ErrorAction SilentlyContinue (Join-Path $dir "tools\arduino\data\packages\arduino\tools\avr-gcc"))) {
        $ver = @(Get-ChildItem -Directory -ErrorAction SilentlyContinue (Join-Path $gcc.FullName "lib\gcc\avr"))
        if ($ver.Count -eq 0 -or -not (Test-Path (Join-Path $gcc.FullName "avr"))) { continue }
        $extra = ("\bin\..\lib\gcc\avr\" + $ver[0].Name + "\..\..\..\..").Length
        $reach = [int](Get-ChildItem -Recurse -File (Join-Path $gcc.FullName "avr") | ForEach-Object { $_.FullName.Length - $base + $extra } | Measure-Object -Maximum).Maximum
        if ($reach -gt $longest) { $longest = $reach }
    }
    $entries += [pscustomobject]@{
        Id = $id; File = $file; Size = (Get-Item $target).Length; Files = $files.Count; Longest = $longest
        Installed = [long]($files | Measure-Object -Property Length -Sum).Sum
        Sha256 = (Get-FileHash -Algorithm SHA256 $target).Hash.ToLowerInvariant()
    }
}
# [kurulum-delta] Each component's list, and against the previous release a pack of only what changed since it.
foreach ($e in $entries) {
    $p = Start-Process -FilePath $packer -ArgumentList "--manifest", "`"$(Join-Path $release $e.File)`"", "`"$(Join-Path $release "RobotWinStudio-$Version-$($e.Id).files")`"" -Wait -PassThru -NoNewWindow
    if ($p.ExitCode -ne 0) { throw "$($e.Id) listesi yazılamadı ($($p.ExitCode))" }
}
$prev = ""
if ($Previous -eq "latest") {
    # the newest published release other than this one (a release run again for its own tag finds the one before)
    try {
        $headers = if ($env:GH_TOKEN) { @{ Authorization = "Bearer $env:GH_TOKEN" } } else { @{} }
        $rels = Invoke-RestMethod -UseBasicParsing -Headers $headers "https://api.github.com/repos/$Repo/releases?per_page=20"
        $found = @($rels | Where-Object { -not $_.draft -and -not $_.prerelease -and $_.tag_name.TrimStart('v') -ne $Version })
        if ($found.Count -gt 0) { $prev = $found[0].tag_name.TrimStart('v') }
    }
    catch { Write-Host "  son sürüm bulunamadı: fark paketi yok ($($_.Exception.Message))" }
}
elseif ($Previous) { $prev = $Previous.TrimStart('v') }
if ($prev -eq $Version) { $prev = "" }
if ($prev) {
    $prevDir = Join-Path $obj "previous-$prev"
    New-Item -ItemType Directory -Force $prevDir | Out-Null
    # [kurulum-paketler] the packs release first, then the version's own (a release up to 0.14.1 carried its components)
    $froms = @("https://github.com/$Repo/releases/download/packs", "https://github.com/$Repo/releases/download/v$prev")
    function Get-Previous($name, $out) {
        foreach ($f in $froms) { try { Invoke-WebRequest -UseBasicParsing "$f/$name" -OutFile $out; return $true } catch { } }
        return $false
    }
    foreach ($e in $entries) {
        $list = Join-Path $prevDir "RobotWinStudio-$prev-$($e.Id).files"
        if (-not (Test-Path $list)) {
            if (-not (Get-Previous "RobotWinStudio-$prev-$($e.Id).files" $list)) {
                # a release before the lists: its pack, listed here
                $pack = Join-Path $prevDir "RobotWinStudio-$prev-$($e.Id).rwpack"
                if (-not (Get-Previous "RobotWinStudio-$prev-$($e.Id).rwpack" $pack)) { Write-Host "  $($e.Id): $prev sürümünde yok, fark paketi yok"; continue }
                $p = Start-Process -FilePath $packer -ArgumentList "--manifest", "`"$pack`"", "`"$list`"" -Wait -PassThru -NoNewWindow
                Remove-Item -Force $pack
                if ($p.ExitCode -ne 0) { throw "$prev $($e.Id) listesi yazılamadı ($($p.ExitCode))" }
            }
        }
        $delta = "RobotWinStudio-$Version-$($e.Id)-from-$prev.rwpack"
        $target = Join-Path $release $delta
        $p = Start-Process -FilePath $packer -ArgumentList "--delta", "`"$(Join-Path $parts $e.Id)`"", "`"$list`"", "`"$target`"" -Wait -PassThru -NoNewWindow
        if ($p.ExitCode -ne 0) { throw "$($e.Id) fark paketi yapılamadı ($($p.ExitCode))" }
        $size = (Get-Item $target).Length
        if ($size -gt 0.7 * $e.Size) {
            # most of it changed: the whole pack is the update
            Remove-Item -Force $target
            Write-Host "  $($e.Id): $prev sürümünden bu yana çoğu değişmiş, fark paketi yok"
            continue
        }
        $e | Add-Member -NotePropertyName Delta -NotePropertyValue $delta
        $e | Add-Member -NotePropertyName DeltaFrom -NotePropertyValue $prev
        $e | Add-Member -NotePropertyName DeltaSize -NotePropertyValue $size
        $e | Add-Member -NotePropertyName DeltaSha256 -NotePropertyValue (Get-FileHash -Algorithm SHA256 $target).Hash.ToLowerInvariant()
    }
}
Write-Components $entries
$setup = Join-Path $release "RobotWinStudio-Setup-$Version.exe"
Build-Setup $setup
foreach ($e in $entries) {
    "  {0,-44} {1,8:N1} MB  ({2} dosya, kurulunca {3:N0} MB)" -f $e.File, ($e.Size / 1MB), $e.Files, ($e.Installed / 1MB) | Write-Host
    if ($e.PSObject.Properties['Delta']) { "  {0,-44} {1,8:N1} MB  ({2} sürümünden güncelleme)" -f $e.Delta, ($e.DeltaSize / 1MB), $e.DeltaFrom | Write-Host }
}
"  {0,-44} {1,8:N2} MB" -f (Split-Path -Leaf $setup), ((Get-Item $setup).Length / 1MB) | Write-Host

if (-not $NoCheck) {
    Write-Host "4/4 Denetim: kurulum programı her bileşeni bu klasörden taşınabilir bir klasöre kuruyor…"
    # [kurulum-arm64] once as this PC (x64), once as a Windows on ARM PC (/ARCH=arm64): each must get its own builds
    foreach ($arch in @("x64") + $(if (-not $NoArm64) { @("arm64") } else { @() })) {
        $check = Join-Path $obj "install-check-$arch"
        if (Test-Path $check) { Remove-Item -Recurse -Force $check }
        $p = Start-Process -FilePath $setup -ArgumentList "/S", "/PORTABLE", "/TYPE=full", "/NOUSERLANG", "/ARCH=$arch", "`"/SOURCE=$release`"", "`"/D=$check`"" -Wait -PassThru
        if ($p.ExitCode -ne 0) { throw "Kurulum denetimi ($arch) başarısız ($($p.ExitCode)); günlük: $env:TEMP\RobotWinStudio-Setup.log" }
        $count = 0
        foreach ($e in $entries) {
            if ($e.Id -like "*-arm64") { continue }
            $id = if ($arch -eq "arm64" -and ($entries | Where-Object { $_.Id -eq "$($e.Id)-arm64" })) { "$($e.Id)-arm64" } else { $e.Id }
            $src = Join-Path $parts $id
            foreach ($f in Get-ChildItem $src -Recurse -File) {
                $rel = $f.FullName.Substring($src.Length + 1)
                $t = Get-Item -LiteralPath (Join-Path $check $rel) -ErrorAction SilentlyContinue
                if (-not $t -or $t.Length -ne $f.Length) { throw "Denetim ($arch): $rel kurulmadı" }
                $count++
            }
        }

        foreach ($f in "Uninstall.exe", "install.json", "install.log") { if (-not (Test-Path (Join-Path $check $f))) { throw "Denetim ($arch): $f yazılmadı" } }
        # the program the user starts is the architecture's own
        $exeBytes = [IO.File]::ReadAllBytes((Join-Path $check "RobotWinStudio.exe"))
        $machine = [BitConverter]::ToUInt16($exeBytes, [BitConverter]::ToInt32($exeBytes, 0x3C) + 4)
        if (($arch -eq "arm64") -ne ($machine -eq 0xAA64)) { throw ("Denetim ({0}): RobotWinStudio.exe 0x{1:X4}" -f $arch, $machine) }
        if ($arch -eq "arm64") {
            # [kurulum-arm64] the x64 FMU host beside it, an x64 program
            $hostExe = Join-Path $check "x64host\RobotWin.Headless.exe"
            if (-not (Test-Path $hostExe)) { throw "Denetim (arm64): x64host\RobotWin.Headless.exe kurulmadı" }
            $hb = [IO.File]::ReadAllBytes($hostExe)
            $hm = [BitConverter]::ToUInt16($hb, [BitConverter]::ToInt32($hb, 0x3C) + 4)
            if ($hm -ne 0x8664) { throw ("Denetim (arm64): x64host\RobotWin.Headless.exe 0x{0:X4}" -f $hm) }
        }
        "  {0}: {1} dosya doğru kuruldu ({2:N0} MB)" -f $arch, $count, (((Get-ChildItem $check -Recurse -File | Measure-Object -Property Length -Sum).Sum) / 1MB) | Write-Host
        Remove-Item -Recurse -Force $check
    }
}

if ($CheckUpdate -and $prev) {
    # [kurulum-delta] The previous release as a user has it (its own setup, from GitHub), updated by this setup from the
    # release folder: every file must be this release's, each component kept or brought by its delta pack.
    Write-Host "Denetim: $prev sürümü kuruluyor, bu sürüme güncelleniyor…"
    $upd = Join-Path $obj "update-check"
    if (Test-Path $upd) { Remove-Item -Recurse -Force $upd }
    $old = Join-Path $obj "RobotWinStudio-Setup-$prev.exe"
    Invoke-WebRequest -UseBasicParsing "https://github.com/$Repo/releases/download/v$prev/RobotWinStudio-Setup-$prev.exe" -OutFile $old
    $p = Start-Process -FilePath $old -ArgumentList "/S", "/PORTABLE", "/TYPE=full", "/NOUSERLANG", "`"/D=$upd`"" -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "$prev kurulamadı ($($p.ExitCode)); günlük: $env:TEMP\RobotWinStudio-Setup.log" }
    $report = Join-Path $obj "update-report.json"
    $p = Start-Process -FilePath $setup -ArgumentList "/S", "/PORTABLE", "/TYPE=full", "/NOUSERLANG", "`"/SOURCE=$release`"", "`"/D=$upd`"", "`"/REPORT=$report`"" -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "Güncelleme denetimi başarısız ($($p.ExitCode)); günlük: $env:TEMP\RobotWinStudio-Setup.log" }
    $count = 0
    foreach ($e in $entries) {
        if ($e.Id -like "*-arm64") { continue }   # [kurulum-arm64] this PC's builds
        $src = Join-Path $parts $e.Id
        foreach ($f in Get-ChildItem $src -Recurse -File) {
            $rel = $f.FullName.Substring($src.Length + 1)
            $t = Join-Path $upd $rel
            if (-not (Test-Path -LiteralPath $t) -or (Get-FileHash -LiteralPath $t).Hash -ne (Get-FileHash -LiteralPath $f.FullName).Hash) { throw "Güncelleme denetimi: $rel bu sürümün değil" }
            $count++
        }
    }
    $parts2 = (Get-Content -Raw $report | ConvertFrom-Json).components
    foreach ($e in $entries) {
        if ($e.Id -like "*-arm64") { continue }
        $r = $parts2 | Where-Object { $_.id -eq $e.Id }
        $how = if ($r.source -eq "kept") { "olduğu gibi kaldı" } elseif ($r.delta) { "fark paketiyle" } else { "tam paketle" }
        "  {0,-8} {1}" -f $e.Id, $how | Write-Host
        if ($e.PSObject.Properties['Delta'] -and $r.source -ne "kept" -and -not $r.delta) { throw "Güncelleme denetimi: $($e.Id) fark paketini kullanmadı" }
    }
    "  $count dosya bu sürümün" | Write-Host
    Remove-Item -Recurse -Force $upd
    Remove-Item -Force $old
}
