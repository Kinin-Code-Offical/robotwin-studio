# Başsız ve masaüstü eşitliği

Yol haritasında: `basliksiz-esitlik`. Masaüstünde yapılabilen her iş başsızda da (API, Python, MCP) yapılabilmeli. Bu sayfa
aradaki farkları tutar; her sürümde kısalır. Linux ve Windows başsız paketleri arasındaki farklar da burada.

Her satırın son sütunu farkı kapatacak yol haritası maddesidir; `ParityListTests` bu maddelerin yol haritasında var olduğunu
sınar. Bir fark kapanınca satırı "Kapananlar" bölümüne taşıyın.

## Açık farklar

| Alan | Masaüstünde | Başsızda | Madde |
|---|---|---|---|
| Montaj bağı | Bağ aracı menteşenin ve kızağın eksenini ve noktasını parçanın kendisinden bulur (yuvarlak ekseni ya da en ince kenarı, küçük bir tutucunun ortası). | `world.edit` `join` `kind: hinge \| slider` ile eksen ve nokta açıkça verilir; kendiliğinden bulunmaz. | `basliksiz-uretim` |
| Kamera | Kamera parçası GPU ile, ışıklı ve dokulu çizilir. | Işın kamerası düz renkli çizer (sensör 640 × 480'e, `render.frame` 4096 piksele kadar). | `d11-1` |
| Belgeler | Şema, PCB (3B dahil), teknik resim, PLC merdiven ve FBD, osiloskop ve malzeme eğrisi ekranda. | `doc.render`: şema SVG, PCB SVG ve PDF, parça PNG. Şemanın PNG ve PDF'i, kütüphane sembolleri, PCB'nin PNG ve 3B'si, teknik resim, PLC, osiloskop ve malzeme eğrisi yok. | `belge-goruntu-kalan` |
| Analiz katmanları | — | `analysis.frame`'de birim şekil değiştirme, ısı akısı, basınç, asal gerilmeler, akım yoğunluğu, gerilim düşümü, titreşim biçimleri ve kaldırma merkezi katmanları yok. | `analiz-katmanlari-kalan` |
| Fizik | Uygulama dünyayı kendi oturumunda kurar. | Başsız koşucu alt sistemleri ayrı kurar: iki yol aynı sonucu vermeli; bir alt sistem birinde unutulursa sonuçlar ayrılır. | `per-surec` |
| Uygulama tarafı | — (tersi yön) | Görev dosyası (`robotwin.task`) başsızda var; uygulamada görev seçilip izlenemiyor. | `ai-gorev-kalan` |
| Eğitim | — | Pekiştirmeli öğrenmenin raporunda bölümlerin videoları yok. | `ai-rl-paralel-kalan` |

## Linux ve Windows başsız paketleri

| Alan | Windows | Linux | Madde |
|---|---|---|---|
| ESP32, Pico ve STM32 hızlı modu | Çizim MSVC ile derlenip yüklenir. | Derleyici yolu yok: kart yazılımsız çalışır, olaylar nedenini söyler. | `esp32-linux` |
| Kaotik sonuçlar | — | Aynı tohumla küçük sayısal farklar kaotik bir dünyada büyüyebilir. Altın izler ve küçük dürtülerle (`1e-9 K`, `1e-7 m`) Windows'ta yeniden üretilir. | `per-surec` |

## Kapananlar

| Alan | Kapanış |
|---|---|
| Menteşe ve kızak bağı | 6 Aralık: `world.edit` `join` `kind`, `axis`, `anchor` (`ApiJoinKindTests`: yeniden kurulan sarkaç menteşesi şablonun periyodunu %0,2 içinde verir). |
| ESP32, Pico ve STM32 derleme iletileri | 6 Aralık: `firmware.build` iletileri dosya, satır ve sütunla verir (`Esp32BuildMessagesTests`). |
| Ölçü ve çakışma | Montajın ölçü aracı ve çakışma denetimi: `geometry.distance`, `geometry.overlap`. |
| Kayıt hızı, bellek sınırı, nokta nokta sıcaklık | 6 Aralık: `analysis.run` `record` `liquid_hz`, `heat_hz`, `cable_hz`, `memory_mb`; `analysis.frame` `temperature` alanın hücrelerinden (`RecordHistoryTests`). |
| Patlatılmış ve çok çekirdekte resim | 6 Aralık: `render.frame` `exploded`; ışın kamerası satırları bütün çekirdeklerde, tek çekirdekle bit bit aynı (`RenderCoresExplodedTests`). |
| Saydam, kesit ve kırpılmış resim | 6 Aralık: `render.frame` `ghost`, `section`, `background: transparent`, `crop`. |
