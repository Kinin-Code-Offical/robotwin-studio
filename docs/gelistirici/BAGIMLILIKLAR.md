# Bağımlılıklar

RobotWin Studio'nun dağıttığı ve derlemede kullandığı bileşenler, her birinin lisansıyla. `tools/scripts/dependency_inventory.py` projelerin çözdüğü paketlerden (`dotnet list package --include-transitive`) ve paketlerin kendi `.nuspec`'lerinden üretir; sayfa eskiyse ya da bir lisans izin verilenler listesinde değilse CI başarısız olur (0BSD, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, MIT, MS-PL, Unlicense, Zlib, blessing). Birlikte dağıtılan bileşenlerin lisans metinleri `THIRD_PARTY_NOTICES.md`'dedir.

## NuGet paketleri: dağıtılanlar

| Paket | Sürüm | Lisans | Kullanan |
| --- | --- | --- | --- |
| K4os.Compression.LZ4 | 1.3.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| K4os.Compression.LZ4.Streams | 1.3.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| K4os.Hash.xxHash | 1.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| Microsoft.Bcl.AsyncInterfaces | 10.0.16 | MIT | RobotTwin.CoreSim |
| Microsoft.Data.Sqlite.Core | 10.0.0 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| SQLite | 3.53.4 | blessing | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| SQLitePCLRaw.bundle_e_sqlite3 | 3.0.5 | Apache-2.0 | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| SQLitePCLRaw.config.e_sqlite3 | 3.0.5 | Apache-2.0 | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| SQLitePCLRaw.core | 3.0.5 | Apache-2.0 | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| SQLitePCLRaw.provider.e_sqlite3 | 3.0.5 | Apache-2.0 | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| SharpGen.Runtime | 2.4.2-beta | MIT | RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| SharpGen.Runtime.COM | 2.4.2-beta | MIT | RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| System.IO.Pipelines | 10.0.16 | MIT | RobotTwin.CoreSim |
| System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| System.Runtime.CompilerServices.Unsafe | 6.1.2 | MIT | RobotTwin.CoreSim |
| System.Text.Encodings.Web | 10.0.16 | MIT | RobotTwin.CoreSim |
| System.Text.Json | 10.0.16 | MIT | RobotTwin.CoreSim |
| Vortice.D3DCompiler | 3.8.3 | MIT | RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| Vortice.DXGI | 3.8.3 | MIT | RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| Vortice.Direct3D11 | 3.8.3 | MIT | RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| Vortice.Direct3D9 | 3.8.3 | MIT | RobotWin.Studio |
| Vortice.DirectX | 3.8.3 | MIT | RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| Vortice.Mathematics | 2.1.0 | MIT | RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| ZstdSharp.Port | 0.8.6 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.android-arm.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.android-arm64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.android-x64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.android-x86.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.linux-arm.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.linux-arm64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.linux-bionic-arm64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.linux-bionic-x64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.linux-musl-arm.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.linux-musl-arm64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.linux-musl-x64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.linux-x64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.maccatalyst-arm64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.maccatalyst-x64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.osx-arm64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |
| runtime.osx-x64.runtime.native.System.IO.Ports | 10.0.8 | MIT | RobotTwin.CoreSim, RobotTwin.CoreSim.Tests, RobotWin.Headless, RobotWin.Studio, RobotWin.Studio.Tests |

## NuGet paketleri: yalnız derleme ve test

| Paket | Sürüm | Lisans | Kullanan |
| --- | --- | --- | --- |
| Microsoft.CodeCoverage | 18.5.1 | MIT | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| Microsoft.NET.Test.Sdk | 18.5.1 | MIT | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| Microsoft.TestPlatform.ObjectModel | 18.5.1 | MIT | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| Microsoft.TestPlatform.TestHost | 18.5.1 | MIT | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| Newtonsoft.Json | 13.0.3 | MIT | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| coverlet.collector | 10.0.1 | MIT | RobotTwin.CoreSim.Tests |
| xunit | 2.9.3 | Apache-2.0 | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| xunit.abstractions | 2.0.3 | Apache-2.0 | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| xunit.analyzers | 1.18.0 | Apache-2.0 | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| xunit.assert | 2.9.3 | Apache-2.0 | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| xunit.core | 2.9.3 | Apache-2.0 | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| xunit.extensibility.core | 2.9.3 | Apache-2.0 | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| xunit.extensibility.execution | 2.9.3 | Apache-2.0 | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |
| xunit.runner.visualstudio | 3.1.5 | Apache-2.0 | RobotTwin.CoreSim.Tests, RobotWin.Studio.Tests |

## Birlikte dağıtılan bileşenler ve çalışma zamanları

| Bileşen | Sürüm | Lisans | Yeri |
| --- | --- | --- | --- |
| .NET Desktop Runtime 10.0 (Microsoft.NETCore.App, Microsoft.WindowsDesktop.App, hostfxr) | derleme makinesinin 10.0.x'i | MIT | kurulum bileşeni `dotnet` |
| Open CASCADE Technology | 8.0.2 | Open CASCADE istisnalı LGPL-2.1 | kurulum bileşeni `occt` (`occt\`) |
| Microsoft Visual C++ çalışma zamanı (msvcp140, vcruntime140 …) | derleme makinesininki | Visual Studio yeniden dağıtım koşulları | `occt\`, köprünün yanında |
| arduino-cli | derleme anındaki son sürüm | GPL-3.0 (ayrı bir program, bağlanmaz) | kurulum bileşeni `arduino` |
| Arduino AVR core, avr-gcc, Binutils, AVR Libc, AVRDUDE | AVR core 1.8.6 | LGPL-2.1 / GCC çalışma zamanı istisnalı GPL-3.0 / BSD / GPL-2.0 | kurulum bileşeni `arduino` |
| Adafruit CAD Parts (3B modeller) | dönüştürülmüş STEP dosyaları | MIT | uygulamanın içinde |
