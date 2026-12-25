# Araçlar

Günlük geliştirme için yalnız .NET CLI, uygulamanın kendi komut satırı kipleri ve bir PowerShell betiği gerekir.

## .NET CLI

| İş | Komut |
| --- | --- |
| Derleme (hata ayıklama) | `dotnet build RobotWinStudio.sln -c Debug` |
| Derleme (sürüm) | `dotnet build RobotWinStudio.sln -c Release` |
| Birim testleri | `dotnet test RobotWinStudio.sln` |
| Uygulamayı çalıştırma | `builds\RobotWin.Studio\Debug\net10.0-windows\RobotWinStudio.exe` |
| Temizleme | `dotnet clean RobotWinStudio.sln` (ya da `builds\`'i silin) |
| Güvenlik açığı olan paketler | `dotnet list RobotWinStudio.sln package --vulnerable` |

## Uygulamanın komut satırı kipleri

`RobotWinStudio.exe` aynı zamanda bir araçtır. Bütün kipler işini bitirince kapanır. Ekran görüntüsü, ölçüm, öz test, galeri ve çakışma çalıştırmaları varsayılan ayarlar, varsayılan panel düzeni ve boş bir son dosyalar listesiyle başlar ve bunların hiçbirini kaydetmez: kullanıcının kendi ayarları olduğu gibi kalır.

| Kip | Kullanım |
| --- | --- |
| `--selftest [--selftest-out dosya]` | Her örneğin arayüzsüz uçtan uca denetimi (bkz. [Testler](TESTLER.md)). |
| `--snapshot cikti.png --page <sayfa> [...]` | Belgeler ve görsel denetim için bir sayfayı PNG'ye çizer (bkz. [Testler](TESTLER.md)). |
| `--overlap-report <dosya>` | Her dünya şablonunu kurar ve iç içe geçen ya da kabuğuna sığmayan parçaları listeler. |
| `--bench <dosya> [--bench-seconds 4] [--bench-filter id,id] [--bench-copies N] [--bench-warmup 0,5]` | Kare hızı ölçümü: her dünya şablonunu (ya da adı verilenleri) açar, dururken ve çalışırken ölçer (çalışırken ölçüm `--bench-warmup` simülasyon saniyesi ısındıktan sonra başlar, varsayılan 0,5: koşunun başlangıcı sayılmaz). `--bench-copies N` her şablonu aynı dünyada N kez (nesneleri, bağlantıları ve kablolarıyla, ızgarada) kurar: büyük sahne ölçümü. Satırlar p95, p99, en kötü kare ve işlemin belleğini de yazar; çalışırken ölçümün ardından her çözücünün simülasyon saniyesi başına harcadığı süre ve payı gelir (hangisinin dünyayı yavaşlattığı), sonunda devrenin kaç bağımsız parçada çözüldüğü (ve sonradan kaç kez birleştiği). Kare hızını, kare sürelerini, karenin her bölümünün maliyetini ve şablonun açılışının nereye gittiğini yazar; "düzenleme" satırı bir düzenlemenin bedelini (sayfanın yenilenmesi: sahne, çarpışma görünümü, palet, denetçi) verir. Çalışırken `durmalar` satırı koşunun bir kare ve üstü duruşlarını alan çözücüye göre, `takılmalar` satırı geç gelen kareleri geciktirene göre sayar (simülasyonu bekleme, okuma, kurma, çizim, çöp toplayıcı, pencerenin öteki işleri ya da pencerenin boşta kalması). Günlük ölçüm sürerken yazılır; son satırı o anda yapılan adımı söyler. Çalışırken ayrıca akıcılığı ölçer: en yavaş yüzde bir ve binde bir kareler, hareketin düzensizliği ve en büyük sıçraması, resmin koşunun ne kadar gerisinde kaldığı, kumandadan onu gösteren kareye geçen süre, arayüzün kilidi en uzun bekleyişi, çöp toplamanın en uzun durdurması. Aynı sayılar `<dosya>.json` içindedir; `tools/scripts/smooth_check.py` onları sınırlarla karşılaştırır. `--bench-cold`: motorun ısınmasını beklemez. `ROBOTWIN_BENCH_TRACE=<csv>`: her karenin anı, çizdiği ve koşunun vardığı benzetim zamanı. |
| `--startup-report <dosya>` | Normal bir açılış (açılış ekranı dahil); her adımın işlem başından itibaren zamanını yazar ve kapanır. |
| `--snapshot cikti.png --page splash` | Açılış ekranını açılışın ortasındaki hâliyle çizer. |
| `--snapshot cikti.png --page world --fault <şablon> --renderer wpf` | 3B görünümü bu çalıştırma için WPF'ye (ya da `gpu` ile kendi çizicimize) çizdirir; hiçbir şey kaydedilmez. `--bench` ile de çalışır, iki çiziciyi karşılaştırmak için. |
| `--snapshot cikti.png --page world --fault <şablon> --quality low` | Bu çalıştırma için 3B kalite profili (`low`, `medium`, `high`): GPU çizicisinin kenar yumuşatması, gölge katmanları ve doku süzgeci; hiçbir şey kaydedilmez. `--bench` ile de çalışır. |
| `--sim-thread on\|off` | `--bench` ya da `--snapshot` ile: canlı simülasyonları kendi iş parçacığında (varsayılan) ya da arayüzün karelerinin içinde yürütür, yalnız bu çalıştırma için, ikisini karşılaştırmak üzere. |
| `--snapshot cikti.png --page world --fault robot.urdf[#uzuv]` | Bir robot tanımını (URDF ya da xacro) kendi dünyasına alır ve çizer, adı verilen uzuv seçili (motoru denetçide görünür). |
| `--snapshot cikti.png --page world --fault sugar-motor:set.nozzle=1.5 --simulate 0.25 --dock-log` | `…:set.<parametre>=<değer>`, koşudan önce o parametreyi şablonun onu taşıyan her nesnesinde değiştirir (burada daha dar bir boğaz: motor patlar, **Olaylar**'da ve nesnesinde gerçek bir arıza). |
| `--esp32-build cizim.ino [--esp32-out klasör] [--esp32-install]` | Çizimi gerçek ESP32 için Espressif'in araç zinciriyle derler (donanım uyumlu mod); `.bin`, `.bootloader.bin`, `.partitions.bin`, `.merged.bin` ve `.elf` klasöre kopyalanır, günlük `cizim.esp32build.txt`'ye yazılır. `--esp32-install` araç zinciri yoksa önce kurar. |
| `--snapshot cikti.png --page schematic --example esp32-dimmer --esp32-mode hardware --simulate 1.5 --fault serial` | Bu çalıştırmanın devre ve dünyadaki bütün ESP32'lerini donanım uyumlu modda çalıştırır (Xtensa emülatöründe, hiçbir şey kaydedilmez; `fast` tersi) ve seri monitörü gösterir (`--fault log`: olaylar). |
| `--esp32-compare rapor.md [--esp32-seconds 8] [--esp32-compare-filter id,id]` | İki mod yan yana (6. aşama): her ESP32 dünya şablonu aynı simülasyon süresince hızlı modda ve Xtensa emülatöründe çalışır; rapor her şablon için seri satırları (birebir ve sayılar maskelenerek, açılış günlükleri hariç), her ESP32 çıkış pininin son seviyesini ya da PWM'ini ve iki modun hızını yazar; emülatörde olmayanı kullanan şablonlar nedeniyle listelenir. `--esp32-compare-filter` yalnız adı verilen şablonlar. |
| `--esp32-libs rapor.md --esp32-libroot klasör [--esp32-seconds 6]` | Üçüncü taraf kütüphaneler: her kütüphanenin kendi küçük çizimi hızlı mod ve gerçek yonga için derlenir, ikisi de boş bir ESP32 DevKitC üzerinde birkaç saniye çalışır; rapor her kütüphanenin sürümünü, iki modda derlenip çalıştığını ve bastığı sonuç satırını yazar (kılavuzdaki tablo). Kütüphaneler klasöre arduino-cli ile kurulur. |
| `--esp32-compat rapor.txt` | İki modun uyumu: dünya şablonlarındaki ve örneklerdeki her ESP32 çizimi gerçek araç zinciriyle derlenir; her biri için flaş, RAM, süre ya da ilk hata. Hepsi derlenirse çıkış kodu 0. |
| `--render-test dosya` | Çizim testi: sahne aynası ve GPU çizicisi, küçük sahneler çizilip geri okunarak denetlenir (bkz. [Testler](TESTLER.md)). |
| `--render-compat rapor.md` | Ekran kartı uyumluluğu: çizici bu bilgisayarın her ekran kartında (yazılım kartı ve WARP dahil) 11.1'den 10.0'a her özellik düzeyinde açılır; çizim denetimleri, bir şablon kapağı (raporun yanına PNG, ilk kartınkiyle farkı) ve süresi, resmin WPF ile paylaşılıp paylaşılamadığı ve uygulamanın hangi kartı seçtiği yazılır (bkz. [Testler](TESTLER.md#ekran-kartı-uyumluluğu)). |
| `--snapshot cikti.png --page <sayfa> --theme pembe:gul` | Sayfayı bir tema ve vurgu rengiyle çizer; yalnız bu çalıştırma için, hiçbir şey kaydedilmez. |
| `--snapshot cikti.png --page world --fault <şablon> --simulate <s> --wait <s> --perf` | Performans göstergesini yalnız bu çalıştırma için açar (hiçbir şey kaydedilmez). Dünya `--simulate` saniye adımlanır, sonra `--wait` saniye canlı çalışır; gösterge her çözücünün simülasyon saniyesi başına maliyetini gösterir. |
| `--snapshot cikti.png --page world --fault <şablon> --simulate 1 --wait 300 --memory-log dosya.tsv` | Uzun canlı koşu: dünya `--wait` saniye çalışırken tam çöp toplamadan sonraki yönetilen bellek ve çalışma kümesi iki saniyede bir yazılır. Sızıntı, sürekli yükselen bir çizgi olarak görünür. |
| `--snapshot cikti.gif --page world --fault <şablon> --simulate 1 --wait 2 [--frames 40] [--frame-interval 100] [--frame-step s] [--frame-crop x,y,g,y] [--frame-scale 0.5]` | Hareketli görüntü: beklemeden sonra sayfa `--frames` kez, `--frame-interval` ms arayla yakalanır; dünya kareler arasında `--frame-step` simülasyon saniyesi ilerler (varsayılan aralık kadar, yani kendi hızında oynar), kesilir, küçültülür ve döngülü tek GIF olarak yazılır. Her karenin kendi 256 renklik paleti vardır. `<şablon>:clean` hiçbir şeyi seçili bırakmaz (robotun üstünde tutamaç ya da etiket olmaz). `<şablon>:vapour` buhar yoğunluğu görünümünü yalnız o resim için açar: Dünya görünümünde, `--analysis` ile render penceresinde (sıvıların görünmez buharı sıvısının renginde; ayar kaydedilmez). `docs/images/shots.json` içinde `"gif": true` olan görüntüyü `doc_images.py` böyle üretir. |
| `--snapshot cikti.frames --page world --fault <şablon> [hareketli görüntünün seçenekleri]` | Hareketli görüntünün kareleri, yakalandıkça o klasöre birer PNG olarak yazılır (`frame0000.png` …): bir videonun yüzlerce tam karesi belleğe sığmak zorunda kalmaz. |
| `--soak rapor.md [--soak-seconds 20] [--soak-rounds 2] [--soak-filter id,id]` | Dayanıklılık turu: her dünya şablonu açılır, canlı çalıştırılır, durdurulur ve kapatılır, tur tur. Her kapanıştan sonra bellek tam toplamadan sonra ölçülür, zayıf bir başvuru kapanan dünyanın bırakılıp bırakılmadığını söyler; rapor turdan tura büyümeyi ve hâlâ tutulan dünyaları yazar. Rapor bir saniyelik yerleşimle biter: boyutu en sık değişen öğeler, her LayoutUpdated işleyicisinin kaç kez çalıştığı ve kaçında yerleşimi kirlettiği, dağıtıcı kuyruğunda bekleyen işlemler (kendini kirleten bir yerleşim saniyede yüz binlerce çalışma olarak görünür). |
| `--longrun rapor.md [--longrun-seconds 120] [--longrun-filter id,id]` | Uzun koşu denetimi: her dünya şablonu başsız, dakikalarca simülasyon süresi boyunca saniyelik parçalarla koşar. Çözücünün durması, istisna, NaN olan ya da uçup giden konum, çalışırken büyüyen ya da koşudan sonra kalan bellek aranır; arızalar ve uyarılar sayılır, ilk birkaçı yazılır. Bir şablonda sorun varsa çıkış kodu 1. |
| `--perf-check rapor.txt [--perf-baseline tools/perf/baseline.json] [--perf-tolerance 25] [--perf-seconds 1] [--perf-filter id,id] [--perf-update] [--perf-json kosu.json]` | Performans gerileme denetimi: her dünya şablonu başsız çalışır (ısınma, sonra ölçülen benzetim saniyeleri, üçünün en iyisi; her şablon kendi sürecinde) ve benzetim saniyesinin maliyeti tabanla karşılaştırılır. Her maliyet aynı koşuda ölçülen, motorun kodu içinde olmayan sabit bir kayan nokta yüküne de bölünür (`cpu-1`), böylece başka bilgisayardaki bir taban da karşılaştırılır; aynı bilgisayarda ham süreler karşılaştırılır. Toleranstan (%) yavaş olan gerilemedir: listelenir, çıkış kodu 1. Taban yoksa ya da `--perf-update` ile koşu taban olur; `--perf-json` koşuyu tabanın biçiminde, derlemenin sürümü ve commit'iyle yazar ([Sürümden sürüme performans](PERFORMANS.md)). |
| `--run-parity rapor.txt [--parity-only id,id] [--parity-seconds 5] [--parity-share klasör]` | Her hazır dünyayı iki kez koşturur, bir Dünya sayfasının oturumuyla, bir de API'nin koşucusuyla, ve bit bit karşılaştırır: gövdeler, devre sinyalleri, kartların çevrimleri ve yazdıkları. Hazır devreler ve araçlar da (`proje-` ile başlayanlar, en çok 2 s) Devre sayfasının oturumuyla ve API'nin koşucusuyla aynı sınamadan geçer. Ayrılanı listeler; biri ayrılırsa çıkış kodu 1. Aynı anda birkaç tanesi boş bir klasörü `--parity-share` ile paylaşırsa dünyaları aralarında bölüşür. |
| `--snapshot cikti.png --page <sayfa> --theme <tema> --contrast-report dosya` | Sayfada (açık pencereleri ve açılır menüleriyle) o temada okunamayan her yazıyı dosyaya ekler: arkasındaki düz zeminlere (yarı saydamlar karıştırılarak) karşı WCAG AA karşıtlığının altında kalanlar: küçük yazıda 4,5:1, 24 pikselden (kalın yazıda 18,66 pikselden) büyükte 3:1. Öğelerin kendi çizdiği yazı da (3B görünüm üstü etiketler, şema ve PCB tuvalinin yazıları, grafikler): çiziminden her yazı parçası, altına çizdiği dolguların gerçekten kapladığı yere ve atalarının zeminine karşı; yerinde `(çizim)` yazar. 3B görünüm üstündeki yazı sahnenin kendisine karşı yargılanır: sayfanın resminden yazının çevresindeki on iki nokta, yazının kendi zemini üstlerine bindirilerek, en kötüsü sayılır (yerinde `3B sahne üstünde` yazar). `contrast_check.py` Dünya sayfasını da (servo kol ve fabrika hücresi çalışırken) denetler. `--contrast-min <oran>` bütün yazılara tek bir sınır koyar. Yazı başına bir satır: sayfa, tema, oran, renkler, yeri, metin. |
| `python tools/scripts/contrast_check.py <RobotWinStudio.exe> [--quick]` | `--contrast-report`'u her sayfada 16 temanın hepsiyle, rehberin görüntü durumlarında (diyaloglar, açılır menüler, ayarlayıcılar) ve her Yardım bölümünde dördüyle çalıştırır (`--quick`: sayfalar boş ve bir tasarım açıkken şema ve PCB, dört temada); okunamayan yazıları ve temada stili olmayan (Windows'un çizdiği) denetimleri gruplayıp yazar; bulgu varsa ya da bir durum hatayla bittiyse veya hiç bitmediyse 1 ile çıkar. Birkaç durum yan yana koşar (`tools/scripts/ui_runs.py`; aşağıdaki iki denetimde de). |
| `--snapshot cikti.png --page <sayfa> --keyboard-report dosya` | Pencerenin Tab sırasında hiç durulmayan, fareyle kullanılabilen her kontrolü (düğme, anahtar, kutu, liste, kaydırıcı, sekme) dosyaya ekler, nedeni belliyse yanında (Tab sırası dışında, odak alamaz). Tab sırası WPF'in kendi kuralıyla, odağı hiç değiştirmeden, penceredeki ilk duraktan hesaplanır; liste içindeki öğesine ulaşılınca ulaşılmış sayılır. Son satır dolaşımın nerede bittiğini yazar (tuzak orada görünür). |
| `python tools/scripts/keyboard_check.py <RobotWinStudio.exe>` | `--keyboard-report`'u her sayfada (boş ve bir tasarım açıkken şema ve PCB) ve ana pencerenin yanında açılan pencerelerde (`ui_runs.py`, `WINDOWS`) çalıştırır; bulguları sayfaya göre yazar, varsa 1 ile çıkar. |
| `python tools/scripts/token_scan.py [--list \| --check \| --update]` | Arayüzün kendi dosyalarında tasarım tokenlarını atlayan yerleri sayar: XAML'de renk değeri, C#'ta `Color.FromRgb` / `Brushes.*` ve yazı ölçeğinin (12, 13, 14, 20, 30) dışındaki boyutlar. Çizim kodu (tuvaller, 3B, semboller, ölçü aletleri) teknik renkleri bilerek çizer, sayılmaz. `--check` bir dosyanın sayısı `tools/tokens/baseline.json`'dakinden çok olursa 1 ile çıkar; `--update` bugünkünü taban yapar. |
| `--snapshot cikti.png --page <sayfa> [--fault …] --press <ad>` | Adı (`x:Name`) verilen düğmeye görüntüden önce basılır; açtığı menü ya da pencere de görüntüde olur, ör. `--page world --press ViewButton`. |
| `python tools/scripts/layout_check.py <RobotWinStudio.exe> [--sizes 1280x720,960x540]` | `--layout-report`'u her sayfada 1920 × 1080'lik ekranın %100, %125, %150 ve %200 ölçekte verdiği boyutlarda (1920 × 1080, 1536 × 864, 1280 × 720, 960 × 540) çalıştırır: pencerenin ya da kaydırmayan bir panelin kestiği, ya da bir başkasının üstüne binen düğme, kutu, liste (`Shell/LayoutAudit.cs`); kaydırılan alanda görünüm dışında kalan sayılmaz. Ana pencerenin yanında açılan pencereler (malzeme, deney, HMI, render…; `ui_runs.py` içinde `WINDOWS`) %150 ölçekli 1080p ekranda (`--screen 1280x680`) açılıp aynı biçimde denetlenir; ekrana sığmayan pencere de bulgudur. Yeni bir pencere bu listeye eklenir. Her sayfanın simge düğmelerini de sayar (`Shell/ButtonCount.cs`; paneller ve seçim çubuğu dışında) ve sınırla karşılaştırır. Bulgu varsa 1 ile çıkar. |
| `--lang en` | Bu çalıştırmayı bir dil paketinin diliyle açar (`--snapshot` ile sayfayı o dilde çizer). |
| `--lang-missing <dosya>` | `--snapshot` ile: sayfada paketin çevirmediği metinleri dosyaya, her biri bir JSON satırı olarak ekler (`--page library` bütün parça kataloğunu ve örnekleri de ekler). Dünyanın ve devrenin olay günlüğündeki her kayıt da, görünsün görünmesin, denetlenir. |
| `--api <port> [--world f.rwworld]` | Uygulama, pencere açmadan otomasyon sunucusu olarak (bkz. [Otomasyon API'si](API.md)). |
| `--bake-geometry f.rwworld [--out g.json]` | Uygulamanın gövde geometrisini (model zarfları dahil) başsız araç için dünyanın yanına yazar. |
| `--gallery <klasör> [--gallery-filter metin] [--gallery-columns 4] [--gallery-tile 460x340]` | Kodla üretilen her 3B bileşen modelinin toplu görüntüsü. |
| `--export-logo <klasör>` | Logoyu PNG boyutları + ICO olarak dışa aktarır (ayrıca Ayarlar → *Hakkında*). |
| `--register-file-types`, `--unregister-file-types` | `.rwproj`, `.rwworld`, `.rwsim`, `.rwpart`, `.rwlib`, `.rwfp`, `.rwmodel` türlerini geçerli kullanıcı için kaydeder / kaldırır (HKCU). Kurulum programı kullanır. |
| `<dosya>` | Bir RobotWin dosyasını açar. |

### Kılavuz görüntülerini yenilemek

Kılavuzdaki her görüntü, onu üreten argümanlarla (pencereden kesiliyorsa kırpma kutusuyla) `docs/images/shots.json` içinde kayıtlıdır. `tools/scripts/doc_images.py` hepsini üretir:

```powershell
$exe = "builds\RobotWin.Studio\Release\net10.0-windows\RobotWinStudio.exe"
python tools\scripts\doc_images.py $exe                         # Türkçe: docs\images\
python tools\scripts\doc_images.py $exe --lang en               # İngilizce: docs\images\en\
python tools\scripts\doc_images.py $exe --lang en home modeler  # yalnız bunlar
python tools\scripts\doc_images.py $exe --jobs 3                # üçü birden
```

Uygulama her koşuda boş bir profille ve `subst` ile eşlenmiş bir sürücü harfiyle çalışır: klasör gösteren görüntüde bilgisayarın kendi yolu değil `R:\Documents\…` görünür. Dünyanın render'ı görüntüden önce biter (`--wait` ondan sonra başlar). Görüntüler, farkı göze çarpmıyorsa 256 renkle yazılır.

Öncekiyle aynı görünen görüntü yeniden yazılmaz; `--all` hepsini yazar. `docs/images/made.json` her birine en son hangi sürümle bakıldığını tutar, `doc_check.py` sürüm değiştikten sonra bakılmayanları uyarır: her sürümden önce iki dil de koşulur.

İngilizce kılavuz `docs/images/en/` klasörünü kullanır; İngilizcesi olmayan görüntüde Türkçesine düşer. `--frame`, `--arm`, `--pid` gibi seçiciler nesnenin Türkçe adını alır; İngilizcede örneğin verdiği İngilizce adı da bulur.

## tools/build-installer.ps1

Uygulamayı yayımlar, bileşenleri dizer (uygulama, kendi .NET 10 çalışma zamanı, Arduino derleyicisi, Open CASCADE köprüsü), her birini yerel kurulum programıyla bir `.rwpack`'e paketler, tek kurulum programı `RobotWinStudio-Setup-<sürüm>.exe`'yi onların boyutları ve SHA-256 özetleriyle derler ve hepsini taşınabilir bir klasöre kurarak kanıtlar; çıktı `builds\installer\release` içindedir. `-NoArduino` Arduino derleyicisini atlar, `-Repo sahip/ad` kurulumun indireceği yeri belirler. Bkz. [Derleme ve sürüm](DERLEME.md).

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1 -Version 1.7.0
```

## tools/scripts/build_fmu_runtime.ps1

Dışa aktarılan her devre FMU'sunun taşıdığı ikiliyi derler: çözücü NativeAOT ile FMI 2.0 ortak benzetim işlevleri olan tek bir DLL'e derlenir (`tools/RobotWin.FmuRuntime`, yaklaşık 35 MB, FMU'yu açan tarafta hiçbir şey kurulmaz). Uygulamanın derlemesi onu uygulamanın yanındaki `FmuRuntime\` klasörüne kopyalar; `tools/build-installer.ps1` önce bunu çalıştırır. Visual Studio'nun C++ araçları (yerel bağlayıcı) gerekir.

```powershell
powershell -ExecutionPolicy Bypass -File tools\scripts\build_fmu_runtime.ps1
```

## Uygulamanın çağırdığı dış araçlar

| Araç | Çağıran | Ne için |
| --- | --- | --- |
| `arduino-cli` | `Studio/RobotWin.Studio/Firmware/ArduinoCompiler.cs` | `arduino-cli compile --fqbn arduino:avr:uno` (ya da `arduino:avr:nano`) → `%LOCALAPPDATA%\RobotWinStudio\Build` içinde `sketch.ino.hex` |
| MSVC `cl.exe`, `lib.exe` (`vcvars64.bat` üzerinden) | `CoreSim/.../Firmware/Esp32/Esp32SketchCompiler.cs` | ESP32 çizim DLL'leri ve `rw_esp32hal.lib` HAL kütüphanesi, `%LOCALAPPDATA%\RobotWin\esp32hal-cache` içinde önbellekte |
| `dotnet build` | `CoreSim/.../Sdk` | Dünyalardaki C# betikleri (bkz. [Fizik betikleri](SDK.md)) |

## Eski araçlar

`tools/`'un geri kalanı 1.x Unity tabanlı tasarıma aittir ve bugünkü uygulama için gerekmez: `rt_tool.py` (Unity ve C++ motorları için kurulum/derleme yönetimi), `scripts/` (yerel/yazılım derleme betikleri, Blender/FBX/GLB dönüştürme, kalite yardımcıları), `debug_console/`, `RobotWinFirmwareMonitor/`, `GoldenTraceRecorder/`, `RpiSmokeTest/`, `rpi/`, `fixtures/`, `issue_bodies/`. Belgeleri [arşivde](https://github.com/Kinin-Code-Offical/robotwin-studio/tree/main/docs/archive).
