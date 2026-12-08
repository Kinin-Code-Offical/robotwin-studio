# 0.14 kurulum tasarımları

Yol haritasının 0.14 kurulum maddelerinin tasarımları, 0.13'teki usulle: her madde burada kısa bir başlıkla yazılır ve hemen koda geçer. Başlıktaki kimlik yol haritasındaki kimliktir.

Sahibi: Ana oturum. Kurulum programı `Installer/setup.cpp`, yapımı `tools/build-installer.ps1`, uygulamadaki güncelleyici `Studio/RobotWin.Studio/Updates/`.

## Artımlı güncelleme {#kurulum-delta}

Bitti (6 Aralık 2026). Paketi kurulu olanla aynı bileşen olduğu gibi kalır (`install.json` → `packs`). Her sürüm, bileşen başına önceki sürümden bu yana değişen dosyaları bir fark paketinde taşır (`RobotWinStudio-<sürüm>-<bileşen>-from-<önceki>.rwpack`); paketin ilk girdisi bileşenin tam listesidir (`sha256<TAB>boyut<TAB>yol`). Kurulum, fark paketinin taşımadığı her kurulu dosyayı listeyle karşılaştırmadan hiçbir şeyi değiştirmez; biri tutmazsa bileşenin tamamını alır. Ayrıntı: [DERLEME.md](../DERLEME.md).

## Uygulama içinde güncelleme ve bileşen yöneticisi {#kurulum-yonetici}

Ayarlar → Güncellemeler bugün: açılışta denetim, ön sürüm kanalı, yüklü sürüm, türü ve bileşenleri, **Güncellemeleri denetle**, **Eski sürümler**, **Bileşenleri değiştir…** (kurulum sihirbazı). Eklenenler:

**Kurulumun dosya listesi.** Kurulum programı `install.log`'un yanına `install.files`'ı yazar: kurulan her dosyanın SHA-256'sı, boyutu ve yolu. Tam paketten kurulan bileşeninki paket açılırken hesaplanır, fark paketiyle gelenin listesi paketin kendisinde, olduğu gibi kalan bileşeninki önceki `install.files`'tan taşınır.

**Denetle ve onar.**

- Uygulama **Denetle** ile `install.files`'taki her dosyayı (boyut, SHA-256) okur, kapanmadan. Sonuç tek satır: "Kurulum sağlam · 1 482 dosya" ya da "Arduino derleyicisi: 3 dosya eksik ya da bozuk".
- **Onar**, kurulu sürümün kendi kurulum programını çalıştırır: `Uninstall.exe /REPAIR /PASSIVE /LAUNCH`. Uygulama, güncellemede olduğu gibi açık işi kaydedip kapanır.
- Kurulum programı her bileşenin dosyalarını listeyle karşılaştırır. Eksik ya da bozuk dosyası olan bileşenin paketini aynı sürümden alıp yeniden kurar, kalanlar olduğu gibi kalır. Önce yedek alınır; yeni kopya açılmazsa önceki geri gelir.
- `install.files`'ı olmayan eski bir kurulumda Onar bugünkü yeniden kurulumdur (aynı sürüm, her bileşen).

**Kurulum günlüğü.** **Günlüğü kaydet…** bir ZIP yazar: `install.json`, `install.log`, `install.files`, son kurulumun günlüğü (`%TEMP%\RobotWinStudio-Setup.log`) ve raporu. Bir sorun bildirirken eklenir.

**İndirme hızı sınırı.**

- Ayar: KB/s; 0 sınırsızdır, kaydırıcı yazılı değer de alır.
- Güncelleyici kurulum programına `/LIMIT=<KB/s>` olarak geçirir. Kurulum programı her indirmenin ortalama hızını bunun altında tutar; uygulamanın kendi indirmesi (kurulum programının kendisi) de öyle.

**İndirilenler.** Uygulamanın kendi yerel klasöründe indirdiği ya da biriktirdiği her şey boyutuyla bir satırda: ilk kullanımda inen ESP32 araç zinciri ve Bluepad32 çekirdeği (şimdi indirilir ya da kaldırılır; gerekince yeniden iner), derleme önbelleği, indirilen kurulumlar ve arduino-cli'nin arşivleri (temizlenir). Kullanıcının kendi verisi (sertifikalar, betikler) listede yoktur.

**Sınırlar.** Maddenin saydığı STM32, RP2040, ROS 2 köprüsü, başsız araç ve Python SDK, MCP sunucusu ve örnekler ayrı bir indirme değildir, uygulamanın içindedir; kaldırılacak bir şeyleri yoktur. İndirilen tek bileşen ESP32 araç zinciridir (Bluepad32 çekirdeğiyle), o da İndirilenler'dedir.

**Test planı.**

- Yerel, korumalı: iki yapay sürümle `install.files` doğru yazılır (tam, fark ve kalan bileşen).
- Bozulan ya da silinen bir dosyayı Onar yalnız onun bileşeniyle yeniler; sağlam kurulumda hiçbir şey indirilmez.
- `/LIMIT` ile indirme süresi beklenene uyar.
- Uygulama tarafı: `install.files` okuyucusu birim testleri.

## İlk açılışta sistem denetimi {#ilk-acilis-kontrol}

İlk açılışta Giriş'in üstünde bir satır, her biri bir durum yongası: **.NET** (sürümü; kendi kopyasıysa "kendi"), **GPU** (çizicinin kartı ya da WPF), **Arduino** (derleyici bulundu mu), **ESP32** (araç zinciri hazır mı, yoksa ilk derlemede iner), **CAD** (STEP / IGES köprüsü), **Klasörler** (proje klasörü yazılabilir mi). Fizik ve API yongası yok: fizik uygulamanın kendi kodudur, her zaman yüklenir; uygulamada sürekli açık bir API sunucusu yoktur (başsız araç ayrı programdır).

- Hazırsa yeşil, eksikse sarı. Eksik bir kurulum bileşeninin yongası **Bileşenleri değiştir…**'i açar.
- Satır kapatılınca bir daha çıkmaz.
- Aynı denetim Ayarlar → Güncellemeler'de **Sistem** satırı olarak her zaman durur.
- Açıklama metni yok: yonga adı ve değeri; ayrıntı ipucunda.
- Denetim arka planda yapılır (GPU çizicisinin açılması shader derler). Otomatik koşular Giriş'te satırı göstermez (belge resimleri değişmesin), `--fault system-check` gösterir.

## Birden çok sürüm yan yana {#kurulum-yan-yana}

Eski bir çözücü sürümüyle sonuçları karşılaştırmak için ikinci bir sürüm kendi klasörüne kurulur:

- Kurulum programında `/SIDEBYSIDE` (sihirbazda "Yanına kur"). Varsayılan klasör `RobotWin Studio <sürüm>` olur. Uygulamalar listesinde kendi anahtarıyla (`RobotWinStudio-<sürüm>`) ve sürümlü adla yer alır; Başlat menüsünde de "RobotWin Studio <sürüm>" adıyla.
- Ayarlar, kullanıcı kütüphanesi ve projeler ortaktır (`%APPDATA%\RobotWinStudio`).
- Yan yana kurulan kopya güncelleyiciye kendini "yan yana" olarak bildirir ve kendiliğinden güncellenmez.
- Ana kurulum bugünkü gibi güncellenir.
- Ayarlar → Güncellemeler bu bilgisayardaki kurulu sürümleri listeler.
- Uygulamada **Ayarlar → Güncellemeler → Eski sürümler**'de 0.14 ve sonraki her sürüm için **Yanına kur**: o sürümün kurulum programı `/SIDEBYSIDE` ile, bu kopyanın bileşenleri ve kullanıcılarıyla çalışır; açık kopya kapanmaz. 0.13 ve öncesinin kurulum programları `/SIDEBYSIDE`'ı tanımadığından ana kurulumun üstüne kurardı, bu yüzden düğme onlarda yoktur.
- Ayarlar dosyası ortaktır: bir sürümün bilmediği ayarlar (`JsonExtensionData`) kaydedilirken olduğu gibi yazılır; eski bir kopya yeni bir kopyanın ayarlarını silmez.
- Denetim: yerelde taşınabilir yan yana kurulum ve onarımı; CI'da kurulum denetimi temiz bir makinede ana kurulumun yanına aynı sürümü kurar, iki kaydı ve kısayolu denetler, yan kopyayı kaldırınca ana kurulumun kaydının, kısayolunun ve dosya türlerinin yerinde kaldığını denetler.

## Windows ARM64 {#kurulum-arm64}

Uygulama, başsız araç ve kurulum programı `win-arm64` için de derlenir.

- Yerel motorlar (`NativeEngine`, FMU çalışma ortamı) ARM64 yapısıyla derlenir.
- Kurulum programı makinenin mimarisine göre `-arm64` bileşenlerini alır.
- CI'da ARM64 yapısı derlenir. GitHub'ın ARM64 Windows koşucusunda selftest çalışır.

**İlk ölçüm (6 Aralık 2026, `arm64-check.yml`, windows-11-arm).**

- Uygulama yerel ARM64 olarak derlenir (exe'nin PE başlığı 0xAA64). Studio testlerinin hepsi geçer.
- Çizim testinde 15 denetimin 14'ü geçti. Kalan OIT denetimi testin hatasıydı: doku iki pikselin tam kenarından örnekleniyordu, ARM64'ün WARP'ı orada iki pikseli karıştırıyor. Düzeldi.
- Öz denetimde pin tablosu eskimiş göründü. Neden: x64 eksi sıfır ("-0") hesaplıyor, ARM64 sıfır; tablo metin olarak karşılaştırılıyor. Tablo artık eksi sıfır yazmaz.
- Çekirdek testlerinden 328'in 14'ü kaldı, hepsi x64 için derlenmiş yerel bir DLL'in ARM64 süreçte yüklenememesinden (Windows hatası 193):
  - STEP / IGES köprüsü (OCCT): ARM64 yapısı gerekir.
  - FMU'lar: üçüncü tarafın `win64` ikilileri. FMI 3'ün `aarch64-windows`'u yoksa ancak ayrı bir x64 süreçte çalışabilirler (`e-ayri-surec`).
  - ESP32 hızlı kipi: çizim x64'e derleniyor; süreç ARM64 ise ARM64'e (MSVC'nin ARM64 araçlarıyla) derlenmeli.
- Kalan: bu üçü ve kurulumun ARM64 bileşenleri.

**Kurulumun ARM64 bileşenleri (7 Aralık 2026).**

- Sürüm her mimarinin yapısını kendi kimliğiyle taşır: `app` ve `app-arm64`, `dotnet` ve `dotnet-arm64`, `occt` ve `occt-arm64`. Arduino derleyicisinin ARM64 yapısı yok; x64 olanı ARM64'te öykünmeyle çalışır.
- Kurulum programı (x64; ARM64'te öykünmeyle) bileşenleri düz kimlikleriyle sunar. `IsWow64Process2` makinenin ARM64 olduğunu söylerse `-arm64` yapısını alır. `install.json`, onarım, fark paketleri ve uygulamadaki bileşen listesi düz kimliği görür.
- `/ARCH=x64|arm64` başka bir mimarinin bileşenlerini kurar. Yapım betiği bununla iki kez denetler: ARM64 kurulumunda her dosya ARM64 yapısından gelir, `RobotWinStudio.exe` ARM64 programıdır.
- ARM64 .NET'i, x64'teki gibi makinenin değil, aynı sürümün Microsoft'tan indirilen iki zip'idir: çalışma zamanı (host ve NETCore.App) ve Windows Desktop çatısı.

**Son farklar (7 Aralık 2026).**

- ESP32'nin eski MCPWM yakalaması ARM64'te kenar görmüyordu. Neden MSVC'nin ARM64 eniyileyicisi (19.44 ve 19.52, /O2): `x = T{};`
  sıfırlamasından sonraki alan yazmalarını sıfırlamanın 32 baytlık `stp q, q` yazmasının önüne alıyordu, sıfırlama onları
  siliyordu. HAL'daki 23 kayıt sıfırlaması satır içine alınmayan `rw::renew`'dan geçiyor; bütün HAL ARM64 için derlenip
  makine kodu bu kalıp için tarandı.
- ARM64 denetiminin tamamı geçiyor: Studio testleri 293/293, çekirdek testleri 306 (38'i atlanır), çizim testi, öz denetim.
- **x64 FMU'lar.** ARM64 bir süreç x64 DLL yükleyemez. FMU'nun ikilisi artık PE başlığındaki makine koduna göre seçilir:
  FMI 3.0'ın `aarch64-windows`'u ya da `x86_64-windows`'u, FMI 2.0'ın `win64`'ü. ARM64'te yalnız x64 ikilisi olan bir FMU
  x64 FMU sunucusunda çalışır (`RobotWin.Headless --fmu-sandbox`, win-x64 için kendi .NET'iyle yayımlanmış, Windows
  öykünmeyle çalıştırır). ARM64 kurulumu onu `x64host\` klasöründe taşır; yapım betiği programın x64 olduğunu denetler.
  ARM64 denetimi sunucuyu yayımlayıp x64'e derlenmiş bir FMU'yu çalıştırır, aynı FMU'nun ARM64 yapısıyla adım adım
  karşılaştırır (`FmuSandboxTests.AnX64FmuRunsInTheX64HostOnArm64`).

## Bileşen paketleri ayrı bir girdide {#kurulum-paketler}

8 Aralık 2026. 0.14.1'in sürüm sayfasında 32 dosya vardı; insanın indirdiği yalnız kurulum programı, taşınabilir ZIP,
headless paketleri, kaynak arşivleri ve sağlama listesiydi. Geri kalan 22'si kurulum programının indirdiği parçalardı
(`.rwpack`, `.files`, `-from-<önceki>.rwpack`, x64 ve ARM64).

- Parçalar `packs` etiketli tek, kalıcı bir girdide birikir (ön sürüm, hiçbir zaman "Latest" değil; etiketi deponun ilk
  commit'inde, girdi listenin en altında kalır). Her dosyanın adında sürümü var; her sürümünkiler yan yana durur.
- Sürümün kendi sayfasında: kurulum programı, taşınabilir ZIP, headless paketleri, kaynak arşivleri, `SHA256SUMS.txt`
  ve imzası. Sağlama listesi parçaları da kapsar.
- Kurulum programı parçayı önce `releases/download/packs/`'tan, bulamazsa `releases/download/v<sürüm>/`'den indirir
  (`/SOURCE=` verilmişse yalnız oradan).
- Yapım betiği fark paketi için önceki sürümün listesini aynı sırayla arar.
- Uygulamanın güncelleyicisi `packs` girdisini sürüm listesinde göstermez; bir sürümün indirme boyutunu o girdideki
  aynı sürümlü parçalardan hesaplar. 0.14.x'in güncelleyicisi sürümden yalnız kurulum programını aldığı için
  güncellenmeye devam eder; sürüm listesinin en altında bir `packs` kartı görür ve indirme boyutunu eksik gösterir.
- Sürüm iş akışı sırası: parçalar `packs`'e yüklenir, yeni kurulum programı `/SOURCE` olmadan (internetten) taşınabilir
  kurulur ve kendini sınar, sürüm ancak bundan sonra yayımlanır.
- Bağlayıcının yan ürünü `RobotWinStudio-Setup-<sürüm>.exe.manifest` artık yazılmaz (`/MANIFEST:NO`); hiçbir şey onu
  okumuyordu.

Testler: güncelleyicinin `packs` girdisini ayırması ve boyutu ondan hesaplaması birim testi; internetten kurulum sürüm
iş akışında.
