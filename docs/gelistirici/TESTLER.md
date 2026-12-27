# Testler

Hepsi geliştirici makinesinde ve CI'da çalıştırılabilen üç denetim katmanı:

| Katman | Komut | Neyi kanıtlar |
| --- | --- | --- |
| Birim testleri | `dotnet test RobotWinStudio.sln` | CoreSim doğru davranır (çözücü, yazılım, PCB, fizik, dünya, biçimler). |
| Öz test | `RobotWinStudio.exe --selftest` | Her hazır örnek baştan sona derlenir, simüle edilir, yerleşir, yollanır ve DRC'den geçer. API ile kurulan bir proje (devre, model, dünya) `project.validate`'ten temiz geçer, uygulamanın yükleyicileriyle açılır ve kullanılır. |
| Ekran görüntüsü | `RobotWinStudio.exe --snapshot …` | Bir sayfa olması gerektiği gibi çizilir (görsel denetim, belge ekran görüntüleri). |
| Çizim testi | `RobotWinStudio.exe --render-test dosya` | Kendi 3B çizicimiz WPF sahnelerini doğru okur ve ekran kartında doğru çizer (piksel piksel geri okunur). |

## Birim testleri

```powershell
dotnet test RobotWinStudio.sln
# yalnız bir alan:
dotnet test RobotWinStudio.sln --filter "FullyQualifiedName~WorldPhysicsTests"
```

xUnit projesi `CoreSim/tests/RobotTwin.CoreSim.Tests`'tir. Arayüz ve dış araç gerektirmez. Başlıca test dosyaları:

| Alan | Testler |
| --- | --- |
| Analog çözücü | `AnalogSimulatorTests`, `AnalogActiveDeviceTests`, `SparseSolverTests`, `ThermalModelTests`, `ComponentVariationTests`, `ToleranceAndSourceTests`, `DeterministicNoiseTests` |
| Ölçü aletleri, tanılama | `OscilloscopeTests`, `MultimeterTests`, `DiagnosticsTests` |
| Şema, PCB, KiCad | `SchematicEditorTests`, `DesignAndPcbTests`, `PcbEditorTests`, `PcbPolygonTests`, `KiCadExportTests`, `KiCadImportTests`, `ImpedanceTests` (Pozar'ın mikroşerit ve şerit hat örnekleri), `FabRulesTests` (üreticilerin yayımladığı sınırlar), `GerberCheckTests`; `GerbvCrossCheckTests` `RW_GERBV` gerbv.exe'yi gösterince Gerber dosyalarını gerbv'ye çizdirip kartla karşılaştırır (gerbv 2.13, tek resimde en çok 2000 piksel: kart sığan en ince tam dpi ile) |
| Yazılım | `FirmwareCoSimTests`, `I2cDeviceTests`, `Esp32Tests`, `Esp32RadioTests`, `FirmwareProtocolTests`, `ProtocolFramingTests` |
| Mekanik, modelleme | `PhysicsSceneTests`, `VehicleDynamicsTests`, `MechatronicsTests`, `MeshTests`, `ModelingTests`, `PartModel3DTests`, `ModelHullTests` (model biçimli gövdeler gerçek şekil gibi yuvarlanır), `AssemblyDragTests` (örtülen yüzler, taban sürüklemesi, eğik akış), `LiquidTests` (hidrostatik, serbest tank ve uykusu, Martin & Moyce'a karşı baraj yıkılması, gerçek dökme), `ConservationTests` (çarpışmalarda momentum ve açısal momentum, Newton'un çarpışma yasası, serbest cismin ara ekseninde devrilmesi, boşlukta enerji, sekmelerde enerji artışı olmaması), `WorkTeamTests` (çözücü iş parçacıkları: her geçişte her indis bir kez, hatalar çağırana döner, aynı anda tek çağıran) |
| ESP32 emülatörü | `XtensaPipelineTests`: çekirdeğin çevrimleri yonganın yayımlanmış çevrimlerine karşı; `XtensaCoreTests`: kendi Xtensa LX6 çekirdeğimiz; programlar Espressif'in gerçek `xtensa-esp32-elf-as`'ıyla derlenip çekirdekte çalıştırılır (aritmetik, kaydırmalar, yükleme/saklama ve sabit havuzu, S32C1I, dallar, sıfır ek yüklü döngü, gerçek pencere işleyicileriyle özyinelemeli fibonacci, CCOMPARE kesmesi ve WAITI, sıfıra bölme ve kapalı FPU istisnaları, FPU). ESP32 araç zinciri kurulu değilse atlanır; elle kodlanmış bir test her yerde çalışır. `Esp32SocPeripheralTests`: yonganın çevre birimleri yazmaçlarından, IDF'nin sürdüğü gibi (saat, LAC sayacı, zamanlayıcı alarmı ve kesmesi, çekirdekler arası kesme, LEDC görev oranı ve donanım geçişi, GPIO çıkışı/açık akaç, matristen pine LEDC, Schmitt girişi ve pin kesmesi, eFuse, Espressif'in ADC karakterizasyonu, SAR ADC dönüşümü); firmware gerekmez. `Esp32SocBringUpTests`: `RW_ESP32_ELF` verilince gerçek firmware'i çalıştırır (`RW_ESP32_PAD=34=1.0` pad gerilimleri, `RW_ESP32_PROFILE=1` çağıranlarıyla çağrı grafiği, `RW_ESP32_PEEK=ad,ad` firmware değişkenleri) ve raporunu ELF'in yanına yazar (`RW_ESP32_SEND=metin`, `RW_ESP32_SEND_AT=döngü`: UART0'ın alma hattına metin). `Esp32EmulatedBoardTests`: donanım uyumlu kart bir devrede: `float` bölme ve `sqrtf` (`RW_ESP32_FLOAT_ELF`) çipin bitlerini, `sinf`, `cosf`, `powf`, `atan2f`, `expf`, `logf`, `double` bölme, `printf("%f")` ve `String(float)` (`RW_ESP32_MATH_ELF`) altı basamağıyla doğru basar (çizimleri `Fixtures/Esp32Sketches`, `--esp32-build` ile derlenir); dimmer yazılımı (`RW_ESP32_ELF`) 10k/4,7k bölücüyü 5 mV içinde okur ve LED'in PWM'ini sürer; bir yankı yazılımı (`RW_ESP32_ECHO_ELF`) UART FIFO'sundan uzun bir satır basar ve seri monitörün gönderdiğini büyük harfle geri yollar; bir I2C yazılımı (`RW_ESP32_I2C_ELF`) veriyolunu tarar, bir modülün yazmaçlarını yazıp yinelenen START ile geri okur, 32 baytlık FIFO'yu aşan 40 bayt yazar ve olmayan bir modülden NACK alır; bir SPI yazılımı (`RW_ESP32_SPI_ELF`) GPIO'suyla seçilen bir cihazla bayt, 16 bitlik sözcük ve 40 baytlık tampon alışverişi yapar, seçili değilken 0xFF okur; takılan bir yazılım (`RW_ESP32_WDT_ELF`: kesmeler kapalı, sonsuz döngü) kesme bekçisini tetikler, bir çekirdek paniği raporlar, kart yeniden başlar (`SW_CPU_RESET`) ve çizim yeniden çalışır; bir derin uyku yazılımı (`RW_ESP32_SLEEP_ELF`) iki kez 200 ms uyur, `RTC_DATA_ATTR` sayacı korunarak zamanlayıcıyla uyanır; bir kenar sayacı (`RW_ESP32_EDGES_ELF`) `attachInterrupt` ile GPIO4'teki on yükselen kenarı tam sayar; bir `touchRead` yazılımı (`RW_ESP32_TOUCH_ELF`) dokunulmadan 75, parmakla IDF'nin yazılım süzgeci üzerinden 13 okur; bir NeoPixel yazılımı (`RW_ESP32_NEOPIXEL_ELF`) IDF'nin RMT sürücüsüyle `rgbLedWrite`'ın GRB baytlarını GPIO5'e, `rmtWrite`'ın dokuz baytını GPIO18'e, Adafruit_NeoPixel'in üç pikselini GPIO19'a gönderir; hızlı modda `Esp32PcntTests` JGA25 enkoderli motorun dördün sinyalini `pulse_cnt` ile ×4 kenarı kenarına çözer ve `ESP_ERROR_CHECK`'in PANIC ile yeniden başlattığını gösterir; bir darbe sayıcı yazılımı (`RW_ESP32_PCNT_ELF`) IDF'nin `pulse_cnt` sürücüsüyle LEDC'nin 1 kHz PWM'ini milisaniyede bir kenar sayar, 100'deki izleme noktası her seferinde tetiklenir; aynı çizimin ×4 çözümü (`RW_ESP32_QUAD_ELF`) emülatörde devredeki JGA25 enkoderli motoru kenarı kenarına sayar; bir MCPWM yazılımı (`RW_ESP32_MCPWM_ELF`) 2 µs ölü zamanlı 20 kHz tümleyen çifti sürer (%26 / %66), hızlı modda `Esp32PcntTests` aynısını gösterir, `Esp32SocPeripheralTests` MCPWM yazmaçlarını sınar (yukarı, yukarı-aşağı, toggle, durdurma, zorlama, ölü zaman); `--esp32-compare rapor.md` her ESP32 dünya şablonunu iki modda çalıştırıp farkları listeler (ARACLAR.md); `WorldRunnerRunsTheHardwareModeOnTheEmulator` başsız koşucunun donanım modunu sürer, `ServoPulsesComeInTheLibrarysTimerTicks` hızlı moddaki servo darbelerini kütüphanenin tikleriyle karşılaştırır; bir Wi-Fi çizimi (`RW_ESP32_WIFI_ELF`: ortamın ağına DHCP ile katılır, iki yönde UDP, TCP istemci ve kendi TCP sunucusu, çıplak yongada ve kart üzerinden; ağ yoksa WL_NO_SSID_AVAIL; `RW_ESP32_WIFIAP_ELF`: yonganın kendi softAP'sine katılan istasyon TCP ve UDP konuşur; `TheStackAnswersArpAndDhcpAsTheAccessPoint` ELF istemez), bir hafif uyku yazılımı (`RW_ESP32_LSLEEP_ELF`) zamanlayıcıyla her seferinde 0,5 s uyur (`millis()` o kadar ilerler, neden 4), GPIO4 düşük olunca hemen uyanır (neden 7); hızlı modda `Esp32PcntTests` aynısını butonla gösterir; bir flaş yazılımı (`RW_ESP32_FLASH_ELF`) Preferences'ta (NVS) açılış sayacı tutar, LittleFS'te dosya yazıp okur, açılışta çekirdek dökümü hatası çıkmaz (Schmitt girişi, pin kesmesi, matris ve IDF'nin GPIO ISR hizmeti). `Esp32SocPeripheralTests` UART2'yi de ayrıca sınar: metni, baud hızı, 9600 baud'da gelen baytlar. |
| Dünya, radyo | `WorldTests`, `WorldPhysicsTests`, `RadioTests`, `GamepadCarTests` (tasarlanmış kart, tek aks, düz gider ve kumandayla döner) |
| Uçuş, gaz, ısı, piller | `AeroWingTests`, `MotorGliderTests`, `QuadFlightTests`, `GasPhysicsTests` (boşalma, KNSB motor, su roketi, patlama), `ThermalWorldTests`, `UsbcBatteryTests` (CC/CV şarj, koruma kartı, sabit çıkışlı AA) |
| SDK | `SdkTests` (limit hız, rüzgâr, türbülans, ifadeler, eklentiler) |
| Dosyalar, depo düzeni | `FileFormatTests`, `RtwinRoundTripTests`, `LegacyFilesTests` (0.8.0 ve 1.7.0'ın kaydettiği dünyalar ve projeler, `Fixtures/legacy` içinde: her biri açılır, koşar ve yeniden kaydedilir), `TemplateTests`, `GoldenTraceHarnessTests`, `WorkflowReferenceTests` |
| Kıyas ve rastgele laboratuvar | `BenchmarkWorldTests` (`benchmarks/` dünyaları API üzerinden, analitik sonuçlarıyla; ölçtükleri doğrulama sayfasına yazılır), `RandomLabTests` (tohumlu rastgele dünyalar: 3–150 mm'lik kutu, küre ve silindirler 1,5 m'ye kadar yükseklikten zemine ve sabit rampalara; her adımda sonlu durum, zeminin altına ve sabit bir levhanın içinden geçmeme ve sakin dünyada enerjinin artmaması denetlenir, bozulan dünya en küçük hâline sadeleştirilip tohumu ve JSON'uyla yazılır) |

Studio'nun kendi testleri `Studio/RobotWin.Studio.Tests` içindedir (WPF'siz parçalar bağlanır). `SolverCostsTests` performans göstergesinin çözücü tablosunu (simülasyon saniyesi başına maliyet, paylar, çalışma hızı) ve her çözücü adının İngilizcesinin olmasını denetler. `LangTests` dil paketlerini denetler: tam metinler, kalıplar, birleşik metinler, sütun hizalı ölçümler, eskiz satırları, iki dilli arama ve Studio'nun XAML'ındaki her Türkçe etiketin İngilizcesinin olması (`EveryXamlLabelHasItsEnglish`). Böylece İngilizcesi olmadan eklenen bir etiket testlerde yakalanır.

ESP32 testleri gerçek çizimleri MSVC ile, Linux'ta g++ ile derler. Visual Studio C++ araçları olmayan bir makinede (`vcvars64.bat` bulunamazsa) ya da `g++-multilib` olmayan bir Linux'ta başarısız değil **atlandı** olarak raporlanır. `Esp32GoldenTests` bir koşuyu Windows'ta yapılmış kayıtla karşılaştırır (`Fixtures/esp32-golden.json`; `RW_ESP32_GOLDEN=record` yeniden yazar).

## Test şablonları

CoreSim testi (`CoreSim/tests/RobotTwin.CoreSim.Tests`, xUnit): davranışı gösteren en küçük durumu kurun, çalıştırın, gerekçesini söyleyebildiğiniz bir sayıyla karşılaştırın (veri sayfası, formül, elle hesap) ve sayının nereden geldiğini yazın.

```csharp
using RobotTwin.CoreSim.Design;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[etiket] Bu testlerin gösterdiği, bir cümleyle.</summary>
    public class MyFeatureTests
    {
        [Fact]
        public void TheBehaviourInPlainWords()
        {
            // kur: onu gösteren en küçük devre, dünya ya da kart
            var sch = new Schematic();
            // çalıştır
            // karşılaştır: kaynağı yorumda yazılı bir değerle (formül, veri sayfası, ölçüm)
            Assert.InRange(actual, expected - tolerance, expected + tolerance);
        }
    }
}
```

Studio testi (`Studio/RobotWin.Studio.Tests`) WPF'siz mantığı sınar: mantığı kendi dosyasına koyun (`Shell/ProjectSettings.cs`, `Firmware/PinProbe.cs` gibi), o dosyayı test projesine bağlayın ve orada test edin:

```xml
<Compile Include="..\RobotWin.Studio\Firmware\PinProbe.cs" Link="Linked\PinProbe.cs" />
```

Yalnız ekranda görünen şey ekran görüntüsüyle (`--snapshot cikti.png --page … --fault …`, aşağıda) ve CONTRIBUTING.md'deki arayüz denetimleriyle denetlenir.

## Öz test

```powershell
dotnet build RobotWinStudio.sln -c Debug
builds\RobotWin.Studio\Debug\net10.0-windows\RobotWinStudio.exe --selftest --selftest-out selftest.txt
Get-Content selftest.txt
```

`Studio/RobotWin.Studio/Examples/ExampleProjects.cs` içindeki her örnek için:

1. şemayı derler ve analog simülatörü çalıştırır (2 ms'lik 100 adım; örnekte araç ya da dron varsa 1500 adım, kurulur ve gaz verilir);
2. 90 × 70 mm'lik bir PCB eşler, otomatik yerleştirir, otomatik yollar ve DRC çalıştırır.

Her örnek bir satır yazar (`parts`, `nets`, `warn`, `sim=OK`, `routed=x/y`, `vias`, `drcErrors`, ayrıca aracın kütlesi/mesafesi/irtifası). Bir istisna, tamamlanmamış yollama ya da herhangi bir DRC hatası örneği başarısız sayar. Son satır `SELFTEST PASS` ya da `SELFTEST FAIL (n)`'dir; çıkış kodu başarıda 0, başarısızlıkta 1'dir.

## Çizim testi

```powershell
builds\RobotWin.Studio\Debug\net10.0-windows\RobotWinStudio.exe --render-test render-test.txt
Get-Content render-test.txt
```

Önce sahne aynası (`Render/SceneMirror.cs`) denetlenir: katmanlı gövde malzemesi (boş kömürleşme katmanı gövdeyi saydam yapmaz, yarı kömürleşmiş katman örtüsünü taşır), yalnız ışıyan malzeme (seçilen renk, arkasına eklenir), tam saydam seçim hedefi (çizilmez), donmuş geçişli fırça (resme çevrilir) ve değişen geçiş (ortalama renk), iç içe dönüşümler, güneş, lamba ve spot ışığı. Sonra küçük sahneler GPU çizicisiyle (`Render/GpuRenderer.cs`) ekran dışında çizilip piksel piksel geri okunur: güneşle aydınlanan kırmızı kutu ve zemin rengi, eğik güneşin kutu gölgesi (gölgedeki zemin ışıktakinin %60'ından karanlık), siyah üzerine kendi ışığı (tam seçilen renk), beyaz zemin üstünde yarı saydam mavi katman, resmin yönü (solda kırmızı, sağda yeşil), WPF'nin sonsuz uzak düzlemiyle dik (ortografik) kamera ve saydam zemin (kare dışında alfa 0), sonsuz uzak düzlemli perspektif, kademeli gölge (6 m yükseklikten bakarken 12 m'deki küçük kutunun da 40 m'deki büyük kutunun da gölgesi). `RW_RENDER_TEST_PNG=klasör` çizilen her sahneyi PNG olarak yazar; bir denetim düştüğünde bakmak için. Ekran kartı olmayan makinede (CI) çizim Windows'un yazılım çizicisi WARP'ta yapılır; `RW_RENDER_WARP=1` WARP'ı ekran kartı olan makinede de zorlar. Son olarak pencereli bir çizici aynı sahneyi çizim iş parçacığında ve satır içinde çizer; iki resim bayt bayt aynı olmalıdır (per-render). Çıkış kodu başarıda 0'dır.


## Ekran kartı uyumluluğu

```powershell
builds\RobotWin.Studio\Release\net10.0-windows\RobotWinStudio.exe --render-compat uyumluluk\rapor.md
```

Çizici (`Render/GpuRenderer.cs`) bilgisayarın her ekran kartında ve Windows'un yazılım çizicisi WARP'ta, Direct3D'nin 11.1, 11.0, 10.1 ve 10.0 özellik düzeylerinin her birinde ayrı açılır (`Render/RenderCompat.cs`). Her biri için: aygıt açıldı mı, çizim testinin piksel denetimleri, servo kol şablonunun kapağı (raporun yanına `kapak-<kart>-<düzey>.png`) ve çizim süresi, ilk kartın kapağına göre piksel başına ortalama renk farkı. Her kart için bir de resmin, uygulamanın görünümlerinde olduğu gibi, WPF'nin Direct3D 9 aygıtıyla paylaşılıp paylaşılamadığı. Son satır uygulamanın görünümler için seçtiği kartı yazar.

Çizici WPF'nin resmi gösterdiği kartta çizer: Direct3D 9'un ilk kartıyla aynı LUID'yi taşıyan DXGI kartı seçilir. İki ekran kartlı bir bilgisayarda Windows Direct3D 11'e öbür kartı verebilir; orada çizilen resim paylaşılamaz (aşağıdaki Intel satırı) ve görünümler WPF'nin yavaş çizimine düşerdi. Shader'lar kartın düzeyine göre derlenir (11.0 ve üstü SM 5.0, 10.1 SM 4.1); 10.0 desteklenmez (gölge haritası dizisinden karşılaştırmalı örnekleme SM 4.0'da yok), orada görünümleri WPF çizer.

6 Aralık 2026'da Intel ve NVIDIA kartlı bir dizüstünde:

| Kart | Sürücü | 11.1 · 11.0 · 10.1 | 10.0 | Kapak (11.1) | Kapak farkı | WPF ile paylaşım |
| --- | --- | --- | --- | --- | --- | --- |
| NVIDIA GeForce RTX 5070 Laptop GPU | 32.0.16.2124 | 15 denetimin hepsi | açılmaz | 7 ms | — (ilk kart) | paylaşılır, WPF'nin kartı |
| Intel(R) Graphics | 32.0.101.8860 | 15 denetimin hepsi | açılmaz | 10 ms | 0,03 · %0 | paylaşılamaz: WPF NVIDIA'da |
| Microsoft Basic Render Driver | 10.0.26100.9818 | 15 denetimin hepsi | açılmaz | 48 ms | 0,10 · %0,07 | paylaşılamaz |
| WARP | Windows | 15 denetimin hepsi | açılmaz | 47 ms | 0,10 · %0,07 | — |

## Ekran görüntüsü testi

`--snapshot` bir sayfayı ekran dışında, kullanıcı etkileşimi olmadan PNG'ye çizer ve kapanır. `docs/images/` içindeki ekran görüntüleri böyle yapılır, arayüz değişiklikleri böyle denetlenir.

```powershell
$exe = "builds\RobotWin.Studio\Debug\net10.0-windows\RobotWinStudio.exe"
& $exe --snapshot out\home.png --page home
& $exe --snapshot out\schematic.png --page schematic --example arduino-displays --simulate 1.5
& $exe --snapshot out\pcb.png --page pcb --example motor-driver
& $exe --snapshot out\world.png --page world --fault ps5-car --simulate 2
& $exe --snapshot out\model.png --page model --size 1600x960
```

| Seçenek | Anlamı |
| --- | --- |
| `--page` | `home`, `schematic`, `pcb`, `code`, `model`, `assembly`, `world`, `library`, `settings` |
| `--example <id>` | Önce bir devre örneği yükler (`led-button`, `arduino-blink`, `arduino-displays`, `esp32-dimmer`, `motor-driver`, `opamp-amp`, `power-7805`, `rc-filter`, `relay-lamp`, `nand-logic`, `front-panel`, `timer-555`, `line-follower`, `obstacle-avoider`, `quadcopter`) |
| `--simulate <s>` | Görüntüyü almadan önce simülasyonu bu kadar simüle saniye çalıştırır |
| `--fault <ad>` | Sayfaya özel senaryo. Dünya sayfası: dünya şablonunun kimliği (`empty`, `two-boards`, `servo-arm`, `displays`, `car`, `sonar`, `motor-wheel`, `ps5-car`, `esp32-quad`, `shell-box`, `motor-glider`, `glider`, `water-rocket`, `sugar-motor`, …). Devre: ör. `scope`, `dmm`, `burn`, `diag`, `montecarlo`, `tolerance`, `erc`, `find`, `help`. PCB: `3d`, `fpeditor`, `module`. Her sayfa: `split` (bölünmüş görünüm). |
| `--collision` | Dünya sayfası: çarpışma şekilleri gösterilirken alır |
| `--size GxY` | Pencere boyutu (varsayılan 1600x960); dar boyutlar bölünmüş görünümü / ayrılmış pencereleri taklit eder |
| `--wait <s>` | Görüntüden önce ek bekleme (saniye) |
| `--nav-expanded` | Gezinme şeridi açıkken alır |

PNG'leri gözle ya da bir görüntü karşılaştırma aracıyla karşılaştırın; CI'da otomatik piksel karşılaştırması yoktur.

İlgili: `--overlap-report <dosya>` her dünya şablonunu kurar ve iç içe geçen ya da kabuğuna sığmayan parçaları listeler; `--gallery <klasör>` kodla üretilen her 3B bileşen modelinin toplu görüntüsünü yazar (`--gallery-filter`, `--gallery-columns`, `--gallery-tile GxY`), `Models3D/` değişikliklerinden sonra işe yarar.

## Sürekli tümleştirme

`.github/workflows/ci.yml` iki biçimde çalışır.

**Hızlı**, `main`'e yapılan her gönderimde: derleme, Studio'nun testleri, altın izler ve karşılaştırma dünyaları, Python istemcisi, belge denetimleri, `RobotWinStudio.exe --selftest`, render denemesi, arayüz denetimleri (klavyeyle erişim, yerleşim, kontrast) ve Docker görüntüsü.

**Tam**, her gece, çekme isteklerinde ve elle: bunlara ek olarak çekirdeğin bütün testleri (hızlıları dört, yavaşları dört parça hâlinde yan yana), Windows'ta bütün çözüm, doğrulama sayfasının sayıları, ROS 2, MoveIt, Nav2 ve ESP-IDF. Sürümden önce elle başlatılır:

```powershell
gh workflow run CI --ref main
```

## Eski test takımları

`tests/native` (`NativeEngine` için C++ fizik/sensör doğrulaması) ve `tests/python` 1.x Unity tabanlı tasarıma aittir. Çözüm ya da CI tarafından derlenmezler. (O tasarımın Node/Jest arayüz testleri, `tests/integration`, Unity uygulamasını sürüyordu ve onunla birlikte kaldırıldı.)
