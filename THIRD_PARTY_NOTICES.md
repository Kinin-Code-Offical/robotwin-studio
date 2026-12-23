# Third-Party Notices

RobotWin Studio may bundle or integrate third-party software. If you redistribute binaries that include third-party components, you are responsible for complying with their licenses.

## QEMU

- Project: QEMU (Quick EMUlator)
- Homepage: https://www.qemu.org/
- Source: https://gitlab.com/qemu-project/qemu
- License: QEMU is open source. Major portions are GPL-2.0-or-later, with some components under LGPL and other compatible licenses.

If RobotWin Studio distributes QEMU binaries:

- Include the relevant license texts.
- Provide the corresponding source code for the exact version shipped (including modifications).
- Keep a clear version identifier (commit or tag) for the shipped build.

## Arduino compiler (bundled with the installers)

The installers and the portable app carry, unmodified, under `tools\arduino\`:

| Component | License | Source |
| --- | --- | --- |
| arduino-cli | GPL-3.0 | https://github.com/arduino/arduino-cli |
| Arduino AVR core (`arduino:avr`, the version is in `tools\arduino\data\packages\arduino\hardware\avr`) | LGPL-2.1 | https://github.com/arduino/ArduinoCore-avr |
| avr-gcc, GNU Binutils | GPL-3.0 (with the GCC runtime library exception) | https://github.com/arduino/toolchain-avr |
| AVR Libc | Modified BSD | https://github.com/avrdudes/avr-libc |
| AVRDUDE | GPL-2.0 | https://github.com/avrdudes/avrdude |
| Arduino library index (`library_index.json`) | data published by Arduino | https://downloads.arduino.cc/libraries/library_index.json |

They are downloaded at build time from arduino.cc by `tools/build-installer.ps1` exactly as Arduino publishes them; each package keeps its own license file. RobotWin Studio starts `arduino-cli.exe` as a separate program and does not link to it. The source of each component, for the exact version shipped, is at the links above (tags matching the versions in `tools\arduino\data`); on request we provide a copy of it.

## Adafruit CAD Parts (3D part models)

- Project: Adafruit_CAD_Parts
- Source: https://github.com/adafruit/Adafruit_CAD_Parts
- License: MIT, Copyright (c) 2016 Adafruit Industries
- Used in: `CoreSim/src/RobotTwin.CoreSim/Models3D/Bundled/*.obj`, converted from these STEP files
  (tessellated, coloured, moved into each part's model frame; geometry otherwise unchanged):
  - `3777 TT Motor/3777 TT Motor.step` → `tt-motor.obj`, `tt-motor-shaft.obj`
  - `711 DC Toy Motor/711 DC Toy Motor.step` → `motor-130.obj`
  - `1143 Micro Servo - High Torque Metal Gear/1143 Micro Servo High Torque Metal Gear.step` → `servo-micro.obj`, `servo-micro-spline.obj`

```
MIT License

Copyright (c) 2016 Adafruit Industries

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

The conversion was done offline with cascadio (MIT; uses Open CASCADE Technology, LGPL-2.1 with exception)
and trimesh (MIT). Neither tool ships with RobotWin Studio.

## Open CASCADE Technology (STEP / IGES exchange)

RobotWin Studio reads STEP, IGES and BREP files and writes STEP files through a thin bridge
(`occt/RobotWin.Occt.dll`, source in `CoreSim/native/occt/rw_occt.cpp`) to **Open CASCADE Technology 8.0.2**,
built from the official sources (https://github.com/Open-Cascade-SAS/OCCT, tag V8_0_2) by
`tools/scripts/build_occt.bat` with only the toolkits the bridge needs and no third-party libraries.
This product makes use of facilities provided by the Open CASCADE Technology software.

Open CASCADE Technology is licensed under the GNU Lesser General Public License version 2.1 with the
Open CASCADE exception (`third_party/occt/LICENSE_LGPL_21.txt`, `third_party/occt/OCCT_LGPL_EXCEPTION.txt`).
Its libraries ship as separate DLLs in the app's `occt` folder; you may replace them with your own build of the
same version (the bridge's source and build script are in this repository). Modelling, physics and drawing in
RobotWin do not use Open CASCADE. On Linux the headless package carries the same bridge and libraries as shared objects
(`occt/libRobotWin.Occt.so`, `libTK*.so.8.0`), built by the `occt-linux` workflow with the same options, with the
licence and its exception beside them.

The `occt` folder also carries the Microsoft Visual C++ runtime DLLs the bridge needs (msvcp140, msvcp140_2,
vcruntime140, vcruntime140_1), redistributed app-locally under the Visual Studio redistribution terms.

## .NET runtime (bundled with the installers)

The installer's `dotnet` component and the portable app carry, unmodified, Microsoft's .NET 10 runtime
(Microsoft.NETCore.App, Microsoft.WindowsDesktop.App and hostfxr) in the app's `dotnet\` folder, with its own
`LICENSE.txt` (MIT) and `ThirdPartyNotices.txt`. Source: https://github.com/dotnet/runtime, https://github.com/dotnet/wpf,
https://github.com/dotnet/winforms.

## NuGet packages

Every package the app, the simulation core and the headless server use, with its version and licence, is listed in
`docs/DEPENDENCIES.md`, generated from what the projects resolve; CI fails when it is out of date or a licence is not
on the allowed list. The shipped ones are under MIT (Vortice, SharpGen.Runtime, System.Text.Json and its dependencies
for the netstandard build, System.IO.Ports, ZstdSharp.Port, K4os.Compression.LZ4 and K4os.Hash.xxHash,
Microsoft.Data.Sqlite.Core), under Apache-2.0 (SQLitePCLRaw), and SQLite itself is in the public domain.

## Splash photo

The start-up splash shows "A factory filled with lots of orange machines" by Simon Kadula
(https://unsplash.com/photos/8gr6bObQLOI), used under the Unsplash License (https://unsplash.com/license),
cropped to 16:9 and re-encoded (`Studio/RobotWin.Studio/Branding/splash-photo.jpg`). It stands in until RobotWin's own
artwork; the splash credits it on its bottom line.

## Lucide icons (file-type symbols)

The symbols on the file-type icons (`Studio/RobotWin.Studio/Shell/FileAssociations.cs`, `FileIcons`) are the Lucide icons folder-open, earth, cpu, library-big, activity, circuit-board and box (lucide-static 0.460.0, https://lucide.dev), converted to path data:

```
ISC License

Copyright (c) for portions of Lucide are held by Cole Bemis 2013-2022 as part of Feather (MIT). All other copyright (c) for Lucide are held by Lucide Contributors 2022.

Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.
```

## VP8 tables (RFC 6386)

The WebM films' VP8 encoder (`CoreSim/src/RobotTwin.CoreSim/Formats/Vp8Encoder.cs`, `Vp8Tables.cs`) carries the coefficient
probabilities, their update probabilities, the quantizer steps and the mode and motion-vector probabilities of RFC 6386
("VP8 Data Format and Decoding Guide", https://www.rfc-editor.org/rfc/rfc6386), Code Components of that document:

```
Copyright (c) 2011 IETF Trust and the persons identified as the document authors. All rights reserved.

Redistribution and use in source and binary forms, with or without modification, are permitted provided
that the following conditions are met:

- Redistributions of source code must retain the above copyright notice, this list of conditions and the
  following disclaimer.
- Redistributions in binary form must reproduce the above copyright notice, this list of conditions and
  the following disclaimer in the documentation and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED
WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A
PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY
DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO,
PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE
OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH
DAMAGE.
```

## Other components

Add additional third-party notices here as dependencies are introduced.
