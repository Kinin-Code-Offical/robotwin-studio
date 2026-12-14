# Başsız ve masaüstü eşitliği

Yol haritasında: `basliksiz-esitlik`. Masaüstünde yapılabilen her iş başsızda da (API, Python, MCP) yapılabilmeli. Bu sayfa
aradaki farkları tutar; her sürümde kısalır. Linux ve Windows başsız paketleri arasındaki farklar da burada.

Her satırın son sütunu farkı kapatacak yol haritası maddesidir; `ParityListTests` bu maddelerin yol haritasında var olduğunu
sınar. Bir fark kapanınca satırı "Kapananlar" bölümüne taşıyın.

## Açık farklar

| Alan | Masaüstünde | Başsızda | Madde |
|---|---|---|---|
| Kamera | Kamera parçası GPU ile, ışıklı ve dokulu çizilir. | `style: real` ile `render.frame`, `render.record`, `analysis.frame` ve `analysis.video` gerçek malzeme, güneş, gökyüzü, gölge ve yansımayla çiziyor (4096 piksele kadar); devre parçası 3B modeliyle değil kutusuyla, dünyanın lambaları resmi aydınlatmıyor, kamera parçasının kendi sensörü (640 × 480'e kadar) düz renk çiziyor. | `d11-1` |
| Belgeler | Şema, PCB (3B dahil), teknik resim, PLC merdiven ve FBD, osiloskop ve malzeme eğrisi ekranda. | `doc.render`: şema SVG, PCB SVG ve PDF, parça PNG, son analizin kanalları (`scope`) ve malzeme eğrisi (`material_curve`) SVG ve PNG. PCB'nin 3B'si, teknik resim, montaj resmi, PLC merdiven ve FBD yok. | `belge-goruntu-kalan` |
| Analiz katmanları | — | `analysis.frame`'de akım yoğunluğu, gerilim düşümü ve kaldırma merkezi katmanları yok. | `analiz-katmanlari-kalan` |
| Fizik | Uygulama dünyayı kendi oturumunda kurar. | Başsız koşucu alt sistemleri ayrı kurar: iki yol aynı sonucu vermeli; bir alt sistem birinde unutulursa sonuçlar ayrılır. | `per-surec` |
| Uygulama tarafı | — (tersi yön) | Görev dosyası (`robotwin.task`) başsızda var; uygulamada görev seçilip izlenemiyor. | `ai-gorev-kalan` |

## Linux ve Windows başsız paketleri

| Alan | Windows | Linux | Madde |
|---|---|---|---|
| ESP32, Pico ve STM32 hızlı modu | Çizim MSVC ile derlenip yüklenir. | Derleyici yolu yok: kart yazılımsız çalışır, olaylar nedenini söyler. | `esp32-linux` |
| Kaotik sonuçlar | — | Aynı tohumla küçük sayısal farklar kaotik bir dünyada büyüyebilir. Altın izler ve küçük dürtülerle (`1e-9 K`, `1e-7 m`) Windows'ta yeniden üretilir. | `per-surec` |

## Kapananlar

| Alan | Kapanış |
|---|---|
| Montaj bağı | 6 Aralık: `join` ekseni ve noktası verilmezse uygulamanın bağ aracının kuralıyla parçalardan bulur (`JointFrames`, çekirdekte; `ApiJoinKindTests`: sarkacın menteşesi şablonunkiyle aynı çıkar). |
| Eğitim | 6 Aralık: `TrainingLog(videos=…)` seçilen bölümleri `render.record` ile filme alır, rapora bağlar. |
| Menteşe ve kızak bağı | 6 Aralık: `world.edit` `join` `kind`, `axis`, `anchor` (`ApiJoinKindTests`: yeniden kurulan sarkaç menteşesi şablonun periyodunu %0,2 içinde verir). |
| ESP32, Pico ve STM32 derleme iletileri | 6 Aralık: `firmware.build` iletileri dosya, satır ve sütunla verir (`Esp32BuildMessagesTests`). |
| Ölçü ve çakışma | Montajın ölçü aracı ve çakışma denetimi: `geometry.distance`, `geometry.overlap`. |
| Kayıt hızı, bellek sınırı, nokta nokta sıcaklık | 6 Aralık: `analysis.run` `record` `liquid_hz`, `heat_hz`, `cable_hz`, `memory_mb`; `analysis.frame` `temperature` alanın hücrelerinden (`RecordHistoryTests`). |
| Patlatılmış ve çok çekirdekte resim | 6 Aralık: `render.frame` `exploded`; ışın kamerası satırları bütün çekirdeklerde, tek çekirdekle bit bit aynı (`RenderCoresExplodedTests`). |
| Saydam, kesit ve kırpılmış resim | 6 Aralık: `render.frame` `ghost`, `section`, `background: transparent`, `crop`. |
