# Building the installer and releasing

RobotWin Studio ships as **one setup program**, `RobotWinStudio-Setup-<version>.exe`, and the components it installs. The setup is small (about half a megabyte): it carries the list of its release's components with their sizes and SHA-256, and takes the chosen ones from the `packs` release on GitHub (every version's components side by side), from its own folder (offline) or from another source. `tools/build-installer.ps1` produces all of it from the WPF app and the native installer in `Installer/`.

| Component | File | Installed as |
| --- | --- | --- |
| RobotWin Studio (always) | `RobotWinStudio-<version>-app.rwpack` | the app, framework-dependent |
| .NET 10 runtime | `RobotWinStudio-<version>-dotnet.rwpack` | `dotnet\` beside the app: the Microsoft.NETCore.App and Microsoft.WindowsDesktop.App runtimes and their host |
| Arduino compiler | `RobotWinStudio-<version>-arduino.rwpack` | `tools\arduino`: arduino-cli, the AVR core and the library list |
| STEP / IGES support | `RobotWinStudio-<version>-occt.rwpack` | `occt\`: the Open CASCADE bridge and its licence |

One build of the app serves every kind of installation: its exe looks for .NET in its own `dotnet\` folder first, then `DOTNET_ROOT`, then the PC's installed .NET (`AppHostDotNetSearch` / `AppHostRelativeDotNet` in `RobotWin.Studio.csproj`).

## Build the installer locally

Requirements: .NET 10 SDK (with the .NET 10 Desktop Runtime, which the Windows SDK has) and Visual Studio 2022 / Build Tools with the C++ workload (the script locates it with `vswhere`).

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1 -Version 0.14.1
# quicker, without the Arduino compiler (downloaded from arduino.cc on the first build):
powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1 -Version 0.14.1 -NoArduino
```

A build made without `-Version` (the app, the headless tool and the core alike) takes `RobotWinVersion` from
`Directory.Build.props`; a release changes it there. The .NET SDK adds the commit after a "+", and the API's `hello`
and every experiment's report give both.

Output in `builds\installer\release\`: the setup and the `.rwpack` files. What the script does:

1. `dotnet publish` of the app for `win-x64`, framework-dependent, ReadyToRun, `-p:Version=<version>`; the same for `win-arm64` (Windows on ARM; `-NoArm64` leaves it out).
2. Lays out each component's folder in `builds\installer\components\<id>`: the app without `occt\`; the Open CASCADE bridge with its LGPL licence; this machine's .NET 10 runtime (host\fxr and the two shared frameworks of one version, with Microsoft's licence notes); the Arduino compiler, downloaded once into `builds\installer\arduino-ready` and proven by compiling a blink sketch. For ARM64: `app-arm64`, `occt-arm64` and `dotnet-arm64` (Microsoft's `dotnet-runtime-<version>-win-arm64.zip` and `windowsdesktop-runtime-<version>-win-arm64.zip` of the same version); the Arduino compiler stays x64 on ARM64 too, emulated.
3. Compiles `Installer\setup.cpp` with MSVC (`cl /std:c++20 /O2 /MT`) and packs every component with it (`setup.exe --pack <folder> <file.rwpack>`: each file compressed with the Windows Compression API's LZMS, kept as is when that does not help). It writes the components' sizes and SHA-256 into `components.h` and compiles the setup again with them: a setup only installs its own release's files. It writes each component's list of files beside it (`setup.exe --manifest`); with `-Previous <version>` (or `latest`) it puts only the files changed since that release's list into a delta pack (`setup.exe --delta`; a release without lists has its pack downloaded and listed, and a delta pack larger than 70% of the whole one is not made). `-CheckUpdate` installs the previous release with its own setup into a portable folder, updates it with this setup and checks that every file is this release's and each component either stayed as it was or came by its delta pack. The release and installer-check workflows run both with `-Previous latest`.
4. Proves the result: the setup installs every component from the release folder into a portable folder (`/S /PORTABLE /TYPE=full /SOURCE=<release>`), and every file must arrive with its size; once as this PC, once as a Windows on ARM PC (`/ARCH=arm64`), where every file must come from the ARM64 builds and `RobotWinStudio.exe` must be an ARM64 program. `-NoCheck` skips it.

`-Repo owner/name` sets the GitHub repository the setup downloads from (the release workflow passes its own).

## What the setup program does

`Installer/setup.cpp` is a native Win32 program with no runtime dependencies. Its wizard has three questions:

1. **Language and kind of installation.** The language is the wizard's and the app's (it starts at this user's app language). **Full** installs every component (everything works offline at once), **Lite** the app alone on the PC's .NET 10 Desktop Runtime (its own copy of .NET only when the PC has none), **Custom** the components ticked on the next page.
2. **Components** (Custom only), each with its download size. On a Windows on ARM PC each component is its ARM64 build where the release has one (`/ARCH=x64|arm64` picks another).
3. **Where and how:** for this user, for all users (the setup restarts itself as administrator and shows its own progress) or **portable** (a folder only: no shortcuts, registry entries or file types); the folder; desktop shortcut, file types, start afterwards. The source line says where the files come from.

Then it downloads what it needs (WinHTTP: the system's proxy, redirects, a broken download goes on where it stopped, six attempts), checks each file's SHA-256 before anything in the installation changes, unpacks, removes what the previous installation had and this one does not (its `install.log`), and writes the records below. Over a previous installation every file it replaces or removes is first moved into a hidden `.rollback` folder beside it; then the new app must pass `RobotWinStudio.exe --startup-check` (the runtime starts, the assemblies, resources, part catalogue and language packs load; no window, nothing written; two minutes at most). If it fails, or unpacking stops half way, the new files go and the previous version comes back as it was (shortcuts, registry and file types are not touched yet); if it passes, the rollback folder is deleted. `RW_SETUP_FAIL_CHECK=1` makes the check fail, for testing the rollback. The records:

| File | Purpose |
| --- | --- |
| `Uninstall.exe` | the setup itself: removes the installation, or with `/MODIFY` opens the wizard on it (add or remove components; the ones that stay are not downloaded again) |
| `install.json` | the version, kind, components, language and where it went; the app reads it (the language is the default of users who start it for the first time) |
| `install.log` | every installed file, under its component |

An installation recorded in *Apps* (Windows) is found again: a newer setup updates it in place with the same kind and components (a full one gets every component of the new release), and *Apps → Modify* opens `Uninstall.exe /MODIFY`. So does **Settings → Updates → Change components…** in the app. An update downloads only what it needs: a component whose pack is the one installed (most often .NET, the Arduino compiler and STEP / IGES support) stays as it is; a component with a delta pack from the installed release takes only its changed files. Before a delta pack is applied, every installed file it does not carry is compared with the pack's list (size, SHA-256); if one differs, the whole component is taken. All of it happens before the installation changes. Updating 0.13.0 downloads 40 MB instead of 320 MB (the app 34 MB, the Arduino compiler 6 MB, .NET and STEP / IGES only their lists). Beside `install.log` the setup writes `install.files`, every installed file's SHA-256 and size; in the app **Settings → Updates → Check** checks the copy against it, **Repair** runs `Uninstall.exe /REPAIR`, and **Save the log…** writes `install.json`, `install.log`, `install.files` and the last setup's log into a ZIP. The downloads are kept in `%TEMP%\RobotWinStudio-Setup-<version>` until the installation succeeds; the log of the last run is `%TEMP%\RobotWinStudio-Setup.log`.

| Command line | |
| --- | --- |
| `RobotWinStudio-Setup-1.7.0.exe` | wizard |
| `... /S` | silent; `/PASSIVE`: no questions, progress window only (the in-app updater uses it) |
| `/TYPE=full`, `/TYPE=lite`, `/COMPONENTS=app,arduino,occt` | the kind, or exactly these components (`app` is always installed, `dotnet` too when the PC has no .NET 10) |
| `/LANG=en`, `/LANG=tr` | the app's language |
| `/D=<folder>`, `/ALLUSERS`, `/PORTABLE` | where |
| `/NODESKTOP`, `/NOTYPES`, `/LAUNCH` | no desktop shortcut, no file types, start the app afterwards |
| `/SOURCE=<folder or URL>` | take the components from a folder (offline, a network share) or a mirror instead of GitHub |
| `/KEEP` | keep the downloaded components |
| `/SIDEBYSIDE` | install beside the main installation (from 0.14): its own folder (`RobotWin Studio <version>`), its own *Apps* entry (`RobotWinStudio-<version>`) and a Start menu name with its version; the file types stay the main installation's, settings, library and projects are shared. This copy is not updated by itself; removing it leaves the main installation as it is |
| `/LIMIT=<KB/s>` | keep the downloads under this rate (the app's **Download speed limit** setting passes it on an update) |
| `Uninstall.exe /REPAIR [/S \| /PASSIVE] [/LAUNCH]` | repair the installed copy: each component's files are compared with `install.files` (size, SHA-256), a component with a missing or damaged file is installed again from the same release and the rest stay as they are; an older installation without `install.files` gets every component again |
| `/REPORT=<file.json>` | write what the run did: the version, the kind, where, the language, each component (its file, size, SHA-256, whether it matched, where it came from, how many files it installed), how long it took and the error, if any |
| `/VERSION=<x.y.z>` | install another release: its setup is fetched from that release, checked against the SHA-256 GitHub records for it and run with the other switches; `/DRYRUN` fetches and checks it only |
| `--help`, `/?` | these switches and this release's components (`app`, `dotnet`, `arduino`, `occt`) with their sizes |
| `/SNAPSHOT=<file.bmp> [/PAGE=type\|parts\|where\|work\|done] [/THEME=dark\|light]` | for checking the look: the window opened off screen (no focus taken), the page drawn into a BMP (the work page with sample progress) and closed; nothing is installed |

The window follows Windows' light or dark apps setting (its title bar too) with the app's tones and font (Segoe UI Variable Text on Windows 11), a thin band with the steps, flat buttons, and Full, Lite and Custom side by side.

Offline installation: put the version's `.rwpack` files (from the `packs` release) next to the setup (or anywhere, with `/SOURCE=`); each one found with the right size is checked and used, the rest are downloaded. Default folders: `%LOCALAPPDATA%\Programs\RobotWin Studio` (this user), `%ProgramFiles%\RobotWin Studio` (all users), `RobotWin Studio` beside the setup (portable). File associations are registered by running `RobotWinStudio.exe --register-file-types` (and removed with `--unregister-file-types`).

## Release workflow

`.github/workflows/release.yml` runs on every pushed tag matching `v*` (and manually via *workflow_dispatch* with an existing tag):

1. **windows** (`windows-latest`): runs `tools/build-installer.ps1 -Version <tag without v> -Repo <this repository>` (which ends with the install check), installs the full set as a portable copy with the setup itself and zips it as `RobotWinStudio-<version>-win-x64-portable.zip`, starts that copy with `--selftest` and checks from the .NET host's trace that it ran on its own `dotnet\` folder, and publishes `tools/RobotWin.Headless` for `win-x64` as `RobotWin-Headless-<version>-win-x64.zip` after a one-second batch run of the car example.
2. **linux** (`ubuntu-latest`): publishes the headless simulator for `linux-x64` (self-contained), runs the same batch run on Linux and packs `RobotWin-Headless-<version>-linux-x64.tar.gz`; writes the source at the tag as `RobotWinStudio-<version>-source.zip` and `.tar.gz` (`git archive`).
3. **packs**: uploads the setup's components (the `.rwpack` and `.files` files, delta packs included) to the standing `packs` release (a prerelease, never "latest"); it warns when that release nears GitHub's 1000 files.
4. **online** (`windows-latest`): the setup alone in a folder installs a portable full copy over the internet, every component from the `packs` release, and the copy runs `--selftest`.
5. **publish**: collects the files, writes `SHA256SUMS.txt` (`sha256sum`, the components in `packs` included) and attaches everything but the components to the GitHub release for that tag (`softprops/action-gh-release`).

| File | Contents |
| --- | --- |
| `RobotWinStudio-Setup-<version>.exe` | The Windows x64 installer: full, lite or custom; this user, all users or portable |
| `RobotWinStudio-<version>-app.rwpack`, `-dotnet.rwpack`, `-arduino.rwpack`, `-occt.rwpack` (and `-arm64` builds) | In the `packs` release: the components the setup downloads (or takes from its folder) |
| `RobotWinStudio-<version>-<component>-from-<previous>.rwpack` | In the `packs` release: the files changed since the previous release and the component's whole list: the setup takes it when it updates that release |
| `RobotWinStudio-<version>-<component>.files` | In the `packs` release: the component's files, each `sha256<TAB>size<TAB>path`; the next release's delta packs are made against it |
| `RobotWinStudio-<version>-win-x64-portable.zip` | The full app as a folder: unzip and run |
| `RobotWin-Headless-<version>-win-x64.zip` | Headless simulator and automation server, Windows |
| `RobotWin-Headless-<version>-linux-x64.tar.gz` | Headless simulator and automation server, Linux (ESP32 boards run without firmware there: sketches compile to Windows DLLs) |
| `RobotWinStudio-<version>-source.zip`, `.tar.gz` | The source at the tag |
| `SHA256SUMS.txt` | SHA-256 of every file |

The in-app updater downloads the setup and runs it on the installed copy (`/S /PASSIVE`, the same folder, kind and choices); the setup then downloads the components that copy has. For a release with components it shows the setup plus those components as the update's size, a component with a delta pack from the installed version at that pack's size. Releases up to 1.6 had two installers (the full one, plain or `-tam.exe`, and `-lite.exe`); the updater still recognises them.

## Release checklist

1. `main` is green in CI (`.github/workflows/ci.yml`: build, `dotnet test`, `--selftest`).
2. Add a `## [x.y.z] - YYYY-MM-DD` section to [CHANGELOG.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/CHANGELOG.md).
3. Optionally build the installer locally and smoke-test it (install, open an example, run a world, change the components, uninstall).
4. Tag and push:

   ```powershell
   git tag v1.7.0
   git push origin v1.7.0
   ```

5. When the workflow finishes, edit the release notes on GitHub (copy the changelog section): one file to download, `RobotWinStudio-Setup-<version>.exe`; the `.rwpack` files in the `packs` release are what it downloads, and with them beside it the setup installs offline.
