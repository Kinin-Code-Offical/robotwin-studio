# Kurulum programını derlemek ve sürüm yayımlamak

RobotWin Studio **tek bir kurulum programıyla** dağıtılır: `RobotWinStudio-Setup-<sürüm>.exe`, yanında da kurduğu bileşenler. Kurulum programı küçüktür (yarım megabayt kadar): sürümünün bileşen listesini boyutları ve SHA-256 özetleriyle taşır, seçilenleri GitHub'daki `packs` girdisinden (her sürümün bileşenleri yan yana), kendi klasöründen (internetsiz) ya da başka bir kaynaktan alır. Hepsini `tools/build-installer.ps1`, WPF uygulamasından ve `Installer/` içindeki yerel kurulum programından üretir.

```mermaid
flowchart LR
    A["Studio uygulaması"] -- "dotnet publish (çerçeveye bağımlı)" --> C["builds\installer\components"]
    N[".NET 10 çalışma zamanı"] --> C
    R["Arduino derleyicisi"] --> C
    O["Open CASCADE köprüsü"] --> C
    C -- "setup.exe --pack (LZMS)" --> K["*.rwpack"]
    K -- "boyut + SHA-256" --> H["components.h"]
    I["Installer/setup.cpp"] -- "MSVC" --> X["RobotWinStudio-Setup-sürüm.exe"]
    H --> X
```

| Bileşen | Dosya | Kurulduğu yer |
| --- | --- | --- |
| RobotWin Studio (her zaman) | `RobotWinStudio-<sürüm>-app.rwpack` | uygulama, çerçeveye bağımlı |
| .NET 10 çalışma zamanı | `RobotWinStudio-<sürüm>-dotnet.rwpack` | uygulamanın yanındaki `dotnet\`: Microsoft.NETCore.App ve Microsoft.WindowsDesktop.App çalışma zamanları ve konakları |
| Arduino derleyicisi | `RobotWinStudio-<sürüm>-arduino.rwpack` | `tools\arduino`: arduino-cli, AVR çekirdeği ve kütüphane listesi |
| STEP / IGES desteği | `RobotWinStudio-<sürüm>-occt.rwpack` | `occt\`: Open CASCADE köprüsü ve lisansı |

Uygulamanın tek derlemesi her kurulum türüne yeter: exe'si .NET'i önce kendi `dotnet\` klasöründe, sonra `DOTNET_ROOT`'ta, sonra bilgisayarda kurulu .NET'te arar (`RobotWin.Studio.csproj` içinde `AppHostDotNetSearch` / `AppHostRelativeDotNet`).

## Kurulum programını yerelde derlemek

Gerekenler: .NET 10 SDK (Windows SDK'sının içindeki .NET 10 Masaüstü Çalışma Zamanı'yla) ve C++ iş yüklü Visual Studio 2022 / Build Tools (betik onu `vswhere` ile bulur).

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1 -Version 0.14.1
# daha hızlı, Arduino derleyicisi olmadan (ilk derlemede arduino.cc'den indirilir):
powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1 -Version 0.14.1 -NoArduino
```

`-Version` verilmeden yapılan bir derleme (uygulama, başsız araç ve çekirdek aynı) sürümünü `Directory.Build.props` içindeki `RobotWinVersion`'dan alır; bir sürüm onu orada değiştirir. .NET SDK commit'i bir "+" ile ardına ekler; API'nin `hello`'su ve her deneyin raporu ikisini de verir.

Çıktı `builds\installer\release\` içindedir: kurulum programı ve `.rwpack` dosyaları. Betiğin yaptıkları:

1. Uygulamayı `win-x64` için çerçeveye bağımlı, ReadyToRun olarak `dotnet publish` eder (`-p:Version=<sürüm>`); aynısını `win-arm64` için de (Windows on ARM; `-NoArm64` bırakır).
2. Her bileşenin klasörünü `builds\installer\components\<id>` içinde dizer: `occt\` olmadan uygulama; LGPL lisansıyla Open CASCADE köprüsü; bu makinenin .NET 10 çalışma zamanı (host\fxr ve aynı sürümden iki paylaşılan çatı, Microsoft'un lisans notlarıyla); bir kez `builds\installer\arduino-ready` içine indirilip bir blink çizimi derlenerek denenen Arduino derleyicisi. ARM64 için `app-arm64`, `occt-arm64` ve `dotnet-arm64` (aynı sürümün Microsoft'tan indirilen `dotnet-runtime-<sürüm>-win-arm64.zip` ve `windowsdesktop-runtime-<sürüm>-win-arm64.zip`'i); Arduino derleyicisi ARM64'te de x64'tür, öykünmeyle çalışır.
3. `Installer\setup.cpp`'yi MSVC ile derler (`cl /std:c++20 /O2 /MT`) ve her bileşeni onunla paketler (`setup.exe --pack <klasör> <dosya.rwpack>`: her dosya Windows Sıkıştırma API'sinin LZMS'iyle sıkıştırılır, işe yaramazsa olduğu gibi kalır). Bileşenlerin boyutlarını ve SHA-256 özetlerini `components.h`'ye yazar ve kurulum programını onlarla yeniden derler: bir kurulum programı yalnız kendi sürümünün dosyalarını kurar. Her bileşenin dosya listesini (`setup.exe --manifest`) yanına yazar; `-Previous <sürüm>` (ya da `latest`) ile o sürümün listesine göre yalnız değişen dosyaları bir fark paketine koyar (`setup.exe --delta`; önceki sürümün listesi yoksa paketi indirilip listelenir, fark paketi tam paketin %70'inden büyükse yapılmaz). `-CheckUpdate` önceki sürümü kendi kurulum programıyla taşınabilir bir klasöre kurar, bu kurulum programıyla günceller ve her dosyanın bu sürümün olduğunu, her bileşenin ya olduğu gibi kaldığını ya da fark paketiyle geldiğini denetler. Sürüm ve kurulum denetimi iş akışları ikisini de `-Previous latest` ile çalıştırır.
4. Sonucu kanıtlar: kurulum programı her bileşeni sürüm klasöründen taşınabilir bir klasöre kurar (`/S /PORTABLE /TYPE=full /SOURCE=<sürüm klasörü>`) ve her dosya boyutuyla gelmelidir; bir kez bu makine gibi, bir kez `/ARCH=arm64` ile Windows on ARM gibi: ARM64 kurulumunda `RobotWinStudio.exe` ARM64 programı olmalıdır. `-NoCheck` bunu atlar.

`-Repo sahip/ad`, kurulum programının indirdiği GitHub deposunu belirler (sürüm iş akışı kendi deposunu verir).

## Kurulum programı ne yapar

`Installer/setup.cpp`, çalışma zamanı bağımlılığı olmayan yerel bir Win32 programıdır. Sihirbazın üç sorusu vardır:

1. **Dil ve kurulum türü.** Dil hem sihirbazın hem uygulamanın dilidir (bu kullanıcının uygulama dilinden başlar). **Tam** her bileşeni kurar (her şey hemen internetsiz çalışır), **Hafif** yalnız uygulamayı bilgisayardaki .NET 10 Masaüstü Çalışma Zamanı'yla kurar (kendi .NET kopyasını yalnız bilgisayarda yoksa ekler), **Özel** sonraki sayfada işaretlenen bileşenleri.
2. **Bileşenler** (yalnız Özel'de), her biri indirme boyutuyla.
3. **Nereye ve nasıl:** bu kullanıcı için, tüm kullanıcılar için (kurulum programı kendini yönetici olarak yeniden başlatır ve kendi ilerlemesini gösterir) ya da **taşınabilir** (yalnız bir klasör: kısayol, kayıt defteri girdisi ve dosya türü yok); klasör; masaüstü kısayolu, dosya türleri, sonra başlat. Kaynak satırı dosyaların nereden geleceğini söyler.

Sonra gerekeni indirir (WinHTTP: sistemin vekil sunucusu, yönlendirmeler, kopan indirme kaldığı yerden sürer, altı deneme), kurulumda bir şey değişmeden önce her dosyanın SHA-256'sını denetler, açar, önceki kurulumda olup bunda olmayanı (onun `install.log`'u) kaldırır ve aşağıdaki kayıtları yazar. Önceki bir kurulumun üstüne kurarken değiştirdiği ya da kaldırdığı her dosyayı önce yanındaki gizli `.rollback` klasörüne taşır; sonra yeni uygulamanın `RobotWinStudio.exe --startup-check`'ten geçmesi gerekir (çalışma zamanı açılır; derlemeler, kaynaklar, parça kataloğu ve dil paketleri yüklenir; pencere açılmaz, hiçbir şey yazılmaz; en çok iki dakika). Geçemezse ya da açma yarıda kalırsa yeni dosyalar gider ve önceki sürüm olduğu gibi geri gelir (kısayollar, kayıt defteri ve dosya türlerine daha dokunulmamıştır); geçerse geri dönüş klasörü silinir. `RW_SETUP_FAIL_CHECK=1` denetimi başarısız sayar (geri dönüşü sınamak için). Kayıtlar:

| Dosya | Amaç |
| --- | --- |
| `Uninstall.exe` | kurulum programının kendisi: kurulumu kaldırır ya da `/MODIFY` ile sihirbazı onun üzerinde açar (bileşen ekle ya da kaldır; kalanlar yeniden indirilmez) |
| `install.json` | sürüm, tür, bileşenler, dil ve nereye kurulduğu; uygulama onu okur (dil, uygulamayı ilk kez açan kullanıcıların varsayılanıdır) |
| `install.log` | kurulan her dosya, bileşeninin altında |

Windows *Uygulamalar* listesine kaydedilmiş bir kurulum yeniden bulunur: yeni bir kurulum programı onu aynı tür ve bileşenlerle yerinde günceller (tam kurulum yeni sürümün bütün bileşenlerini alır), *Uygulamalar → Değiştir* de `Uninstall.exe /MODIFY`'ı açar. Uygulamadaki **Ayarlar → Güncellemeler → Bileşenleri değiştir…** de öyle. Güncelleme yalnız gerekeni indirir: paketi kurulu olanla aynı bileşen (çoğu zaman .NET, Arduino derleyicisi ve STEP / IGES desteği) olduğu gibi kalır; önceki sürümden yapılmış fark paketi olan bileşen yalnız değişen dosyalarını alır. Fark paketi uygulanmadan önce, taşımadığı her kurulu dosya paketin listesiyle (boyut, SHA-256) karşılaştırılır; biri tutmazsa bileşenin tamamı alınır. Hepsi kurulum değişmeden önce olur. 0.13.0'dan güncelleme 320 MB yerine 40 MB indirir (uygulama 34 MB, Arduino derleyicisi 6 MB, .NET ve STEP / IGES yalnız listeleri). Kurulum, `install.log`'un yanına kurduğu her dosyanın SHA-256'sını ve boyutunu `install.files`'a yazar; uygulamadaki **Ayarlar → Güncellemeler → Denetle** kopyayı ona göre denetler, **Onar** `Uninstall.exe /REPAIR`'ı çalıştırır, **Günlüğü kaydet…** `install.json`, `install.log`, `install.files` ve son kurulumun günlüğünü bir ZIP'e yazar. İndirilenler kurulum başarıyla bitene kadar `%TEMP%\RobotWinStudio-Setup-<sürüm>` içinde tutulur; son çalışmanın günlüğü `%TEMP%\RobotWinStudio-Setup.log`'dur.

| Komut satırı | |
| --- | --- |
| `RobotWinStudio-Setup-1.7.0.exe` | sihirbaz |
| `... /S` | sessiz; `/PASSIVE`: soru yok, yalnız ilerleme penceresi (uygulama içi güncelleyici bunu kullanır) |
| `/TYPE=full`, `/TYPE=lite`, `/COMPONENTS=app,arduino,occt` | tür ya da tam olarak bu bileşenler (`app` her zaman, bilgisayarda .NET 10 yoksa `dotnet` de kurulur) |
| `/LANG=en`, `/LANG=tr` | uygulamanın dili |
| `/D=<klasör>`, `/ALLUSERS`, `/PORTABLE` | nereye |
| `/NODESKTOP`, `/NOTYPES`, `/LAUNCH` | masaüstü kısayolu yok, dosya türü yok, sonra uygulamayı başlat |
| `/SOURCE=<klasör ya da adres>` | bileşenleri GitHub yerine bir klasörden (internetsiz, ağ paylaşımı) ya da bir yansıdan al |
| `/KEEP` | indirilen bileşenleri sakla |
| `/SIDEBYSIDE` | ana kurulumun yanına kur (0.14'ten): kendi klasörü (`RobotWin Studio <sürüm>`), *Uygulamalar*'daki kendi kaydı (`RobotWinStudio-<sürüm>`) ve Başlat menüsündeki sürümlü adı; dosya türleri ana kurulumda kalır, ayarlar, kütüphane ve projeler ortaktır. Bu kopya kendiliğinden güncellenmez; kaldırılınca ana kuruluma dokunmaz |
| `/LIMIT=<KB/s>` | indirmeleri bu hızın altında tut (uygulamanın **İndirme hızı sınırı** ayarı güncellemede bunu geçirir) |
| `Uninstall.exe /REPAIR [/S \| /PASSIVE] [/LAUNCH]` | kurulu kopyayı onar: her bileşenin dosyaları `install.files`'la (boyut, SHA-256) karşılaştırılır, eksik ya da bozuk dosyası olan bileşen aynı sürümden yeniden kurulur, kalanlar olduğu gibi kalır; `install.files`'ı olmayan eski bir kurulumda her bileşen yeniden kurulur |
| `/REPORT=<dosya.json>` | çalışmanın ne yaptığını yaz: sürüm, tür, yer, dil, her bileşen (dosyası, boyutu, SHA-256'sı ve tutup tutmadığı, nereden geldiği, kaç dosya kurduğu), ne kadar sürdüğü ve varsa hata |
| `/VERSION=<x.y.z>` | başka bir sürümü kur: o sürümün kurulum programı kendi sürümünden alınır, GitHub'ın onun için kaydettiği SHA-256 ile denetlenir ve öbür anahtarlarla çalıştırılır; `/DRYRUN` yalnız alır ve denetler |
| `--help`, `/?` | bu anahtarlar ve bu sürümün bileşenleri (`app`, `dotnet`, `arduino`, `occt`) boyutlarıyla |
| `/SNAPSHOT=<dosya.bmp> [/PAGE=type\|parts\|where\|work\|done] [/THEME=dark\|light]` | görünümü denetlemek için: pencere ekran dışında açılır (odak almaz), sayfa bir BMP'ye çizilir (kurulum sayfası örnek ilerlemeyle) ve kapanır; hiçbir şey kurulmaz |

Pencere Windows'un uygulamalar için açık ya da koyu ayarını (başlık çubuğu da) uygulamanın tonları ve yazı tipiyle (Windows 11'de Segoe UI Variable Text) izler: adımları gösteren ince bir bant, düz düğmeler, yan yana Tam, Hafif ve Özel.

İnternetsiz kurulum: sürümün `.rwpack` dosyalarını (`packs` girdisinden) kurulum programının yanına koyun (ya da herhangi bir yere, `/SOURCE=` ile); doğru boyutta bulunan her biri denetlenip kullanılır, kalanlar indirilir. Varsayılan klasörler: `%LOCALAPPDATA%\Programs\RobotWin Studio` (bu kullanıcı), `%ProgramFiles%\RobotWin Studio` (tüm kullanıcılar), kurulum programının yanında `RobotWin Studio` (taşınabilir). Dosya ilişkilendirmeleri `RobotWinStudio.exe --register-file-types` ile kaydedilir (`--unregister-file-types` ile kaldırılır).

## Sürüm iş akışı

`.github/workflows/release.yml`, `v*` ile eşleşen her gönderilen etikette (ve var olan bir etiketle elle, *workflow_dispatch*) çalışır:

1. **windows** (`windows-latest`): `tools/build-installer.ps1 -Version <v'siz etiket> -Repo <bu depo>`'yu çalıştırır (kurulum denetimiyle biter); bütün bileşenleri kurulum programının kendisiyle taşınabilir bir kopyaya kurup `RobotWinStudio-<sürüm>-win-x64-portable.zip` olarak sıkıştırır; o kopyayı `--selftest` ile başlatır ve .NET konağının izinden kendi `dotnet\` klasörüyle çalıştığını denetler; `tools/RobotWin.Headless`'ı `win-x64` için yayınlar, araba örneğiyle 1 s'lik toplu koşu yapıp `RobotWin-Headless-<sürüm>-win-x64.zip` olarak paketler.
2. **linux** (`ubuntu-latest`): ekransız simülatörü `linux-x64` için (.NET içinde) yayınlar, aynı toplu koşuyu Linux'ta çalıştırır ve `RobotWin-Headless-<sürüm>-linux-x64.tar.gz` yapar; etiketteki kaynağı `RobotWinStudio-<sürüm>-source.zip` ve `.tar.gz` olarak yazar (`git archive`).
3. **packs**: kurulum programının bileşenlerini (`.rwpack` ve `.files` dosyaları, fark paketleri dahil) kalıcı `packs` girdisine yükler (ön sürüm, hiçbir zaman "latest" değil); girdi GitHub'ın 1000 dosya sınırına yaklaşınca uyarır.
4. **online** (`windows-latest`): klasöründe yalnız kendisi olan kurulum programı internetten taşınabilir tam bir kopya kurar, her bileşeni `packs` girdisinden; kopya `--selftest` ile çalışır.
5. **publish**: dosyaları toplar, `SHA256SUMS.txt` yazar (`sha256sum`, `packs`'teki bileşenler dahil), onu `RELEASE_SIGNING_KEY` sırrındaki anahtarla imzalar (`SHA256SUMS.txt.sig`, ECDSA P-256; imza depodaki `tools/release-signing-public.pem` ile hemen doğrulanır, sır yoksa iş durur) ve bileşenler dışındaki her şeyi o etiketin GitHub sürümüne ekler (`softprops/action-gh-release`). Uygulama bir güncellemenin kurulum programını yalnız bu imza ve listedeki özet tutarsa çalıştırır.

| Dosya | İçerik |
| --- | --- |
| `RobotWinStudio-Setup-<sürüm>.exe` | Windows x64 kurulum programı: tam, hafif ya da özel; bu kullanıcı, tüm kullanıcılar ya da taşınabilir |
| `RobotWinStudio-<sürüm>-app.rwpack`, `-dotnet.rwpack`, `-arduino.rwpack`, `-occt.rwpack` (ve `-arm64` yapıları) | `packs` girdisinde: kurulum programının indirdiği (ya da klasöründen aldığı) bileşenler |
| `RobotWinStudio-<sürüm>-<bileşen>-from-<önceki>.rwpack` | `packs` girdisinde: önceki sürümden bu yana değişen dosyalar ve bileşenin tam listesi: o sürümü güncelleyen kurulum bunu alır |
| `RobotWinStudio-<sürüm>-<bileşen>.files` | `packs` girdisinde: bileşenin dosyaları, her biri `sha256<TAB>boyut<TAB>yol`; sonraki sürümün fark paketi buna göre yapılır |
| `RobotWinStudio-<sürüm>-win-x64-portable.zip` | Kurulumsuz tam uygulama klasörü: açın ve çalıştırın |
| `RobotWin-Headless-<sürüm>-win-x64.zip` | Ekransız simülatör ve otomasyon sunucusu, Windows |
| `RobotWin-Headless-<sürüm>-linux-x64.tar.gz` | Ekransız simülatör ve otomasyon sunucusu, Linux (ESP32 kartları orada yazılımsız çalışır: çizimler Windows DLL'ine derlenir) |
| `RobotWinStudio-<sürüm>-source.zip`, `.tar.gz` | Etiketteki kaynak kodu |
| `SHA256SUMS.txt` | Her dosyanın SHA-256 özeti |
| `SHA256SUMS.txt.sig` | Özet listesinin imzası (güncelleyici bununla doğrular) |

Uygulama içi güncelleyici kurulum programını indirip kurulu kopyanın üzerinde çalıştırır (`/S /PASSIVE`, aynı klasör, tür ve seçimler); kurulum programı da o kopyanın sahip olduğu bileşenleri indirir. Bileşenli bir sürümde güncellemenin boyutu olarak kurulum programıyla o bileşenlerin toplamı gösterilir. 1.6'ya kadarki sürümlerde iki kurulum programı vardı (tam olan, yalın adla ya da `-tam.exe`, ve `-lite.exe`); güncelleyici onları da tanır.

## Sürüm denetim listesi

1. `main` CI'da yeşil (`.github/workflows/ci.yml`: derleme, `dotnet test`, `--selftest`).
2. [CHANGELOG.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/CHANGELOG.md)'ye `## [x.y.z] - YYYY-AA-GG` bölümü ekleyin.
3. İsterseniz kurulum programını yerelde derleyip deneyin (kur, bir örnek aç, bir dünya çalıştır, bileşenleri değiştir, kaldır).
4. Etiketleyip gönderin:

   ```powershell
   git tag v1.7.0
   git push origin v1.7.0
   ```

5. İş akışı bitince GitHub'daki sürüm notlarını düzenleyin (değişiklik günlüğü bölümünü kopyalayın): indirilecek tek dosya `RobotWinStudio-Setup-<sürüm>.exe`'dir; `packs` girdisindeki `.rwpack` dosyaları onun indirdikleridir ve yanına konunca kurulum internetsiz yapılır.
