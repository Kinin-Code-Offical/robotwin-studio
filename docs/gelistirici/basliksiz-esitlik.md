# Başsız ve masaüstü eşitliği

Yol haritasında: `basliksiz-esitlik`. Masaüstünde yapılabilen her iş başsızda da (API, Python, MCP) yapılabilmeli. Bu sayfa
aradaki farkları tutar; her sürümde kısalır. Linux ve Windows başsız paketleri arasındaki farklar da burada.

Her satırın son sütunu farkı kapatacak yol haritası maddesidir; `ParityListTests` bu maddelerin yol haritasında var olduğunu
sınar. Bir fark kapanınca satırı "Kapananlar" bölümüne taşıyın.

## Açık farklar

| Alan | Masaüstünde | Başsızda | Madde |
|---|---|---|---|
| Kamera | Kamera parçası GPU ile, ışıklı ve dokulu çizilir. | `render.frame`, `analysis.frame` ve `analysis.video` kendiliğinden, `render.record` `style: real` ile gerçek malzeme, güneş, gökyüzü, lamba, gölge ve yansımayla çiziyor (4096 piksele kadar); devre parçaları, kartlar, kablolar, robot hücresinin makineleri, kanatlar ve esneyen parçalar uygulamanın kendi modelleriyle, kamera parçasının kendi resimleri (sensörün, ESP32 çiziminin) düz renk ve gölgeyle çiziliyor. | `basliksiz-render-kumas-kalan` |

## Linux ve Windows başsız paketleri

| Alan | Windows | Linux | Madde |
|---|---|---|---|
| Kaotik sonuçlar | — | Aynı tohumla küçük sayısal farklar kaotik bir dünyada büyüyebilir. Altın izler ve küçük dürtülerle (`1e-9 K`, `1e-7 m`) Windows'ta yeniden üretilir. | `per-surec` |

## Kapananlar

| Alan | Kapanış |
|---|---|
| Koşunun kurulması | 23 Aralık: Dünya sayfasının koşusu artık başsız koşucunun kendisi, uygulamanın penceresinde; hiçbir şey iki kez kurulmuyor. 49 hazır dünyanın hepsi iki yoldan 5 s boyunca son bitine kadar aynı, kartların yazdıkları da. 25 Aralık: Devre ve Montaj sayfalarının koşusu da başsız koşucunun kendisi; 15 hazır devre ve üç araç iki yoldan 2 s boyunca son bitine kadar aynı. `--run-parity` karşılaştırır, tam denetim onu koşar. |
| ESP32'nin kamerası | 22 Aralık: `esp_camera.h` ile kamera okuyan çizim başsız koşumda da karelerini alıyor (ham biçimler ve JPEG); her kare vakti gelince, uygulamadaki poz, gürültü, bulanıklık ve mercekle (`Esp32HeadlessCameraTests`). |
| Yerdeki bantlar | 22 Aralık: dünyanın çizgi algılayıcılarının izlediği bantlar başsız resimlerde ve API'nin çizgi algılayıcısında da var. |
| Parça gövdeleri | 22 Aralık: kitaplık parçası, pişirilmiş geometri olmadan da uygulamadaki modelinin boyutunda, yerinde ve ağırlığında; HC-SR04 aynı yöne bakar (`HeadlessBodyTests`). Bacakları ve küçük çıkıntıları dışarıda kalır. 23 Aralık: kanadın iki paneli, tasarımın kartı parçalarıyla (`WingBodyTests`, `BoardWeightTests`), bobinin deliği ve potansiyometrenin düğmesi (`KnobShaftTests`) de öyle. |
| Radyo ve kızılötesi | 22 Aralık: havada olanlar olay; `radio.list` ağları, bağlantıları ve oyun kollarını verir, `ir.list` ve `ir.send` kızılötesi kumandanın tuşlarına basar (`ApiRadioTests`, `ApiIrTests`). |
| Kartın hattındaki algılayıcı modülleri | 22 Aralık: pusula ve IMU modülleri başsız koşumda yanıt veriyor; dünyasız devrenin kartları SPI aygıtlarına ve CAN hattına ulaşıyor. |
| Başlangıç uyarıları | 22 Aralık: iç içe başlayan parçalar, yolundan kısa kablo ve bir parçanın içinden geçen kablo, uygulamanın günlüğündeki gibi başlangıçta olay. |
| Resimde lambalar | 18 Aralık: dünyanın lambaları `style: real` resimlerini aydınlatıyor. |
| ESP32, Pico ve STM32'nin Linux'ta hızlı modu | 17 Aralık: çizim g++ ile (`g++-multilib`) kendi 32 bit programına derlenir ve Windows'taki gibi korumalı alanında çalışır; altın kayıt ikisinde de aynı seri metni ve bacak zamanlarını verir (`Esp32GoldenTests`). Dışa aktarılan dünya FMU'ları Linux ikilisi taşır, içe alınanlar orada yüklenir, kendi sürecindeki betikler 1 GB bellek sınırını korur. |
| Resmin üstünde fizik | 14 Aralık: `render.frame` ve `render.record` `layers` (çarpışma biçimleri, temaslar, kuvvetler, kütle merkezleri, asal eksenler, bağlar), çizim ve sayı olarak (`PhysicsLayersTests`). |
| Belgeler | 7 Aralık: `doc.render` kartın 3B görünümünü, teknik resmi ve montaj resmini, PLC'nin merdivenini ve fonksiyon bloklarını da çiziyor (`BoardMeshTests`, `HiddenLinesTests`, `PlcPlotTests`). |
| Analiz katmanları | 7 Aralık: `analysis.frame`'de akım yoğunluğu, gerilim düşümü ve kaldırma merkezi katmanları (`AnalysisLayersRemainingTests`). |
| Uygulamada görev | 6 Aralık: görev dosyası dünya sayfasında açılıp izleniyor; programlar için `task.open` ve `task.status` (`TaskTests`). |
| Montaj bağı | 6 Aralık: `join` ekseni ve noktası verilmezse uygulamanın bağ aracının kuralıyla parçalardan bulur (`JointFrames`, çekirdekte; `ApiJoinKindTests`: sarkacın menteşesi şablonunkiyle aynı çıkar). |
| Eğitim | 6 Aralık: `TrainingLog(videos=…)` seçilen bölümleri `render.record` ile filme alır, rapora bağlar. |
| Menteşe ve kızak bağı | 6 Aralık: `world.edit` `join` `kind`, `axis`, `anchor` (`ApiJoinKindTests`: yeniden kurulan sarkaç menteşesi şablonun periyodunu %0,2 içinde verir). |
| ESP32, Pico ve STM32 derleme iletileri | 6 Aralık: `firmware.build` iletileri dosya, satır ve sütunla verir (`Esp32BuildMessagesTests`). |
| Ölçü ve çakışma | Montajın ölçü aracı ile çakışma, boşluk ve delik hizası denetimleri: `geometry.distance`, `geometry.overlap`, `geometry.clashes`, `geometry.clearance`, `geometry.hole_alignment`. |
| Kayıt hızı, bellek sınırı, nokta nokta sıcaklık | 6 Aralık: `analysis.run` `record` `liquid_hz`, `heat_hz`, `cable_hz`, `memory_mb`; `analysis.frame` `temperature` alanın hücrelerinden (`RecordHistoryTests`). |
| Patlatılmış ve çok çekirdekte resim | 6 Aralık: `render.frame` `exploded`; ışın kamerası satırları bütün çekirdeklerde, tek çekirdekle bit bit aynı (`RenderCoresExplodedTests`). |
| Resmin üstünde fizik | 14 Aralık: `render.frame` ve `render.record` `layers` (çarpışma biçimleri, temaslar, kuvvetler, kütle merkezleri, asal eksenler, eklemler), çizili ve sayı olarak (`PhysicsLayersTests`). |
| Saydam, kesit ve kırpılmış resim | 6 Aralık: `render.frame` `ghost`, `section`, `background: transparent`, `crop`. |
