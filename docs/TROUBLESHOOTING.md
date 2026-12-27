# Troubleshooting

Problems with the installed app first, then problems when building from source. The user guide has a user-facing FAQ: [10. FAQ](en/guide/10-faq.md).

Where to look first: the status bar at the bottom of the window, the **Events** (events) tab, and the crash log `%APPDATA%\RobotWinStudio\crash.log` (Settings → *About* → *Open settings and log folder*).

## Installing and starting

| Symptom | Fix |
| --- | --- |
| The app does not start, or asks for .NET | A lite installation uses the PC's .NET 10 Desktop Runtime. Run the setup again and choose **Full** (or add the **.NET 10 runtime** component): the app then carries its own copy. Or install the **.NET 10 Desktop Runtime** (x64) from Microsoft. The setup's log is `%TEMP%\RobotWinStudio-Setup.log`. |
| Windows SmartScreen warns about the setup | Check that the file came from the project's GitHub Releases page; then *More info → Run anyway*. |
| All-users install fails | `/ALLUSERS` writes to `Program Files` and needs administrator rights; use the default per-user install otherwise. |
| Double-clicking a `.rwproj`/`.rwworld` file does not open the app | Settings → *File types* → *Open with this app in Windows* (or File → *Associate file types with this app*). |
| Text or controls are too small / too large | View → *Interface scale* (75–150 %), or Settings → *View*. |

## Compiling firmware

| Symptom | Fix |
| --- | --- |
| "arduino-cli not found" when pressing **Compile** (F7) | `winget install ArduinoSA.CLI`, open a new terminal, `arduino-cli core install arduino:avr`. If it is installed somewhere unusual, set Settings → *Compilers* → *arduino-cli path*. Restart the app after installing so it sees the new `PATH`. |
| Build fails with "platform not installed" / missing `arduino:avr` | Run `arduino-cli core install arduino:avr`. |
| A library (`#include <...>`) is not found | Install it with arduino-cli, e.g. `arduino-cli lib install "Adafruit SSD1306"`. |
| ESP32: "MSVC (vcvars64.bat) not found" | Install Visual Studio 2022 or Build Tools with **Desktop development with C++**, or set Settings → *vcvars64.bat path*. |
| ESP32: the first run takes long | The HAL library and the sketch are compiled with MSVC on first use, then cached in `%LOCALAPPDATA%\RobotWin\esp32hal-cache`. Later runs start quickly. Deleting that folder forces a rebuild. |
| ESP32: SPI device does not respond | SPI is only a stub in the ESP32 HAL (transfers return `0xFF`). Use I²C devices. |
| ESP32: `WiFi` cannot reach the Internet | Wi-Fi is simulated inside the world only (UDP and stream sockets between boards); there is no Internet or DNS. |

## Simulation

| Symptom | Fix |
| --- | --- |
| The world's 3D view is black, flickering or drawn wrongly | Our own GPU renderer may not get on with the graphics driver. Go back to the old drawing with Settings → *3D renderer* → *WPF*; `--render-test file` says whether the renderer draws right on this machine. When Direct3D 11 cannot start at all, the app goes back to WPF by itself. `--render-compat report.md` tries each graphics card and level separately. |
| Status shows "gerçek zamanın %…'i" | The PC cannot keep up with real time. Pick a slower speed, close other heavy pages, lower Settings → *3D quality*, or increase *Maximum time step*. |
| A part burned / a fuse blew and nothing works | That is simulated damage. Fix the cause (see **Fault finding** → *Why?*), then *Repair damaged parts* (circuit) or *Tümünü onar* (Montaj). To ignore damage, switch off Simulation → *Parça hasarı*. |
| A board in the world does nothing; log says "Yüklü yazılım yok (kart boşta)" | The board has no program. Select it and open its code with the *Code* button at the top, build and run. Also check it is powered (battery cable or a PC + USB cable plugged in). |
| Two boards do not see each other's signals | Boards are electrically isolated until a cable connects them; also connect GND between them. |
| A cable shows **BURNT** (burned) | The current exceeded its rating. Use a thicker gauge (lower AWG) or limit the current. |
| Objects cannot be dragged | Objects can only be moved while the world simulation is stopped (Shift+F5). |
| Gamepad not found | Select the controller → *Rescan gamepads*; or use *Open the virtual gamepad (mouse / keyboard)*. Pair it first with *Eşleştirme modu*. |
| A part collides oddly or does not roll | View → *Collision shapes (world)* shows the bodies the physics really uses. |
| No sound | Simulation → *Simulation sounds*, and Settings → *Volume*. |

## Building from source

| Symptom | Fix |
| --- | --- |
| `A compatible .NET SDK was not found` | Install the .NET 10 SDK (10.0.100 or later; `global.json` also accepts a newer major version). |
| Build fails because `RobotWinStudio.exe` is in use | Close the running app (and any `--snapshot`/`--selftest` process) before rebuilding. |
| Many `RobotWin.Studio_*_wpftmp` folders in `builds\` | WPF temporary projects; safe to delete with the whole `builds\` folder. |
| `build-installer.ps1`: "Visual Studio C++ araçları bulunamadı" | Install the C++ workload; the script finds it with `vswhere`. |
| PowerShell blocks the script | Run it as `powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1 ...`. |
| Turkish characters become garbage after editing a file from PowerShell | Windows PowerShell 5.1 `Get-Content`/`Set-Content` use the ANSI code page. Edit files in an editor, or pass `-Encoding utf8`. |
