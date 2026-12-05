# 0.13 API ve başsız tasarımları

Yol haritasının 0.13 maddelerinin tasarımları. Bir madde koda geçmeden önce burada tasarlanır ve proje sahibi onaylar. Her başlık bir madde; başlıktaki kimlik yol haritasındaki kimliktir. Bir tasarım şunları söyler: yöntem adları, parametrelerin ve yanıtın JSON şeması, hata yanıtları, davranış ve sınırlar, uygulamadaki karşılığı, testler.

Sahibi: Test ve API oturumu. Arayüz tasarımları [Arayüz yönü](../../yol-haritasi/arayuz/#tasarim-013) sayfasında.

## Başsız render: kumaş, esnek gövde, açık su ve karmaşık geometri {#basliksiz-render-kumas}

Yol haritasında: `basliksiz-render-kumas` (0.13, P1). render.frame ve render videosu kumaşı parçacıklarıyla, esnek gövdeyi eğilmiş hâliyle, açık suyu dalgalarıyla, sıvıyı ve karmaşık CAD geometrisini uygulamadaki gibi çizer. Belirleyicilik: aynı dünya, tohum ve kamera her platformda aynı resmi verir (görüntü özeti testte tutulur); kumaşın, esnek gövdenin ve üretilen geometrinin (boolean, dolgu, delik, yuvarlatma) sonucu çalıştırmadan çalıştırmaya bit bit aynı. Bitti: her biri için bir test, başsız resim uygulamanın kaydıyla eşdeğer.

Tasarım: yazılacak.

## Gerçek fiziksel checkpoint {#gercek-checkpoint}

Yol haritasında: `gercek-checkpoint` (0.13, P1). Anlık görüntü komutları baştan oynatmak yerine durumun kendisini tutar: gövdeler ve hızlar, eklemler, kondansatör gerilimleri ve bobin akımları, mikrodenetleyici belleği, sıcaklık alanları, sıvı parçacıkları, plastik şekil değiştirme, kablolar, rastgele sayı üreteçleri, bekleyen komutlar. Durum özeti (hash) ve iki durumun sayısal karşılaştırması; aynı andan dallanan deneyler. Bitti: geri yüklenen durumdan devam, baştan oynatmayla bit bit aynı.

Tasarım: yazılacak.

## Olay anında ve istenen anda render {#render-olay}

Yol haritasında: `render-olay` (0.13, P1). render.frame ve video bir olayın (kopma, çarpışma, en yüksek akım, en yüksek sıcaklık) öncesi ve sonrasında, istenen anda; sıcaklık, sıvı, kablo, kumaş ve şekil değiştirme geçmişi kayıtlı; ara değerlenmiş kare öyle işaretlenir. Sabit renk ölçeği (en küçük, en büyük, palet, logaritmik), şekil değiştirme büyütmesi, katmanların üst üste bindirilmesi; derinlik, nesne kimliği ve segmentasyon haritaları, pikselden nesne sorgusu.

Tasarım: yazılacak.

## Sonuç sorguları ve otomatik olay tespiti {#sonuc-sorgu}

Yol haritasında: `sonuc-sorgu` (0.13, P1). Kanallar üzerinde en küçük/en büyük ve zamanı, ortalama, RMS, integral, türev, yüzdelik, eşik geçişi ve üstünde kalma süresi, yerleşme ve aşım, FFT, korelasyon, faz farkı; birimleri ve örneklemesiyle. Noktada, çizgi boyunca, yüzeyde ve kesitte alan sorguları. Bir deneyin önemli olayları (aşırı akım, sıkışma, aşırı ısınma, akma, salınım, kablo kopması, yakınsamama) zamanı, nesneleri ve önem derecesiyle kendiliğinden listelenir.

Tasarım: yazılacak.

## Sayısal güvenilirlik raporu {#guvenilirlik-raporu}

Yol haritasında: `guvenilirlik-raporu` (0.13, P1). Her koşunun sonunda: enerji (var), momentum ve kütle korunumu, eklem kısıt hatası, en derin iç içe geçme, Kirchhoff artıkları, ısı bilançosu, FEM ağ ve zaman adımı duyarlılığı, CFD artıkları; modellerin geçerlilik sınırı aşımı. Aynı deneyi birkaç zaman adımı ve ağ çözünürlüğünde koşturan otomatik yakınsama çalışması.

Tasarım: yazılacak.

## Yapay zekâ için açık hata yanıtları {#h-hata-bicimi}

Yol haritasında: `h-hata-bicimi` (0.13, P1). Hata yanıtı alanı, gelen değeri, önerileri, beklenen aralığı, dünyanın değişip değişmediğini (world_modified) ve yeniden denenebilirliğini (recoverable) verir.

Tasarım: yazılacak.

## Kumaşın fiziksel durumu APIden okunur {#h-kumas-durum}

Yol haritasında: `h-kumas-durum` (0.13, P1). Kumaşın parçacık konumları, gerilmesi, bükülmesi ve katlanmaları APIden okunabilir.

Tasarım: yazılacak.

## Temas kuvvetleri ve darbe süresi raporlanır {#h-temas-kuvvet}

Yol haritasında: `h-temas-kuvvet` (0.13, P1). Her temasın normal ve sürtünme kuvveti, temas noktası ve darbenin süresi raporlanır.

Tasarım: yazılacak.

## Isıl en büyük, ortalama ve iç sıcaklık ayrı {#h-isil-ayrim}

Yol haritasında: `h-isil-ayrim` (0.13, P2). Bir parçanın yüzey ve iç sıcaklığı, en büyüğü ve ortalaması ayrı ayrı okunur.

Tasarım: yazılacak.

## Atomik ve geri alınabilir API işlemleri {#api-atomik}

Yol haritasında: `api-atomik` (0.13, P0). Bir yazma çağrısı ya bütünüyle olur ya hiç olmaz; her yazma geri alınabilir (api.undo) ve dünyadaki değişikliği fark olarak verir.

Tasarım: yazılacak.

## Tam tipli, kendini açıklayan API {#api-tam-sema}

Yol haritasında: `api-tam-sema` (0.13, P0). Her yöntemin parametreleri tipi, birimi, varsayılanı, sınırları, yan etkileri ve örneğiyle şemada; parçalar, malzemeler, sensörler, çözücüler, render katmanları ve dosya biçimleri çalışırken keşfedilir.

Tasarım: yazılacak.

## Koşul ya da olay gerçekleşince duran koşu {#kosul-durdur}

Yol haritasında: `kosul-durdur` (0.13, P1). Bir koşu bir koşul (motor sıcaklığı 80 °Cyi geçince), bir olay (kablo koptuğunda), denge ya da doğruluk sınırı aşılınca durur; o anda anlık görüntü, render ve ölçüm alınır, isteğe bağlı başka bir deney başlar.

Tasarım: yazılacak.

## Geometri ve bağlantı sorguları {#geometri-sorgu}

Yol haritasında: `geometri-sorgu` (0.13, P1). Her nesnenin yüzleri, kenarları, bağlantı noktaları, kütle merkezi ve atalet tensörü, ağı ve çarpışma geometrisi; ışın, hacim içi, en yakın nokta, çarpışma öngörüsü, açıklık, montaj denetimi, elektrik ve mekanik bağlantı çizgesi, serbestlik derecesi. Sonuçlar dünya, nesne ve CAD koordinatları arasında dönüştürülür.

Tasarım: yazılacak.

## Başsız render: çözünürlük ve kamera {#render-kamera}

Yol haritasında: `render-kamera` (0.13, P1). 720p–4K ve üstü; perspektif ve ortografik; ön, arka, yan, üst ve izometrik görünüm; nesneye yakınlaşma, nesneyi izleyen kamera, kesit, nesne gizleme ve saydamlaştırma, patlatılmış görünüm, saydam arka planlı PNG, kırpılmış bölge.

Tasarım: yazılacak.

## Bilimsel analiz katmanları renderda {#analiz-katmanlari}

Yol haritasında: `analiz-katmanlari` (0.13, P1). Gerilme (von Mises, asal), sıcaklık ve ısı akısı, hız, basınç, girdap ve akış çizgisi, gerçek ve büyütülmüş şekil değiştirme, temas ve eklem kuvvetleri, titreşim biçimleri, akım yoğunluğu ve gerilim düşümü, kaldırma merkezi; birden çok katman üst üste; renk ölçeği, birim ve büyütme elle.

Tasarım: yazılacak.

## Mühendislik belgelerinin başsız görüntüsü {#belge-goruntu}

Yol haritasında: `belge-goruntu` (0.13, P1). Şema (bütünü, seçili parça, vurgulanmış hat), PCB (üst, alt, katmanlar, 3B), CAD (teknik resim, kesit, ölçü, ağ), montaj (patlatılmış, eklemler), yazılımın pin eşleşmesi, PLC (merdiven, FBD), osiloskop ve mantık analizörü, FEM ve CFD, malzeme eğrisi başsızda resim olarak alınır.

Tasarım: yazılacak.

## Sensörlerin ortak zamanla kaydı ve gerçek değer {#sensor-zaman-esit}

Yol haritasında: `sensor-zaman-esit` (0.13, P1). Kamera, LiDAR, IMU ve diğer sensörler aynı simülasyon anında ölçer; görüntü, konum, eklem açısı, akım ve komut ortak zaman damgasıyla kaydedilir; sensörün okuduğu ile gerçek değer (ground truth) ayrı verilir.

Tasarım: yazılacak.

## MCP araçlarının alanlara göre yeniden düzeni {#mcp-yuksek-seviye}

Yol haritasında: `mcp-yuksek-seviye` (0.13, P1). MCP araçları proje, devre, PCB, CAD, montaj, dünya, yazılım, simülasyon, checkpoint, sensör, analiz, render, doğrulama, optimizasyon, teşhis, rapor ve kaynaklar altında; görüntü, JSON, dosya ve büyük sonuçlara başvuru döner; karmaşık işler tek komutla başlar.

Tasarım: yazılacak.

## Deney kimliği ve izlenebilirlik {#bilimsel-iz}

Yol haritasında: `bilimsel-iz` (0.13, P1). Her deneyin benzersiz kimliği; proje, yazılım ve malzeme verisinin özeti (hash) ve sürümü; uygulama ve çekirdek sürümü, commit ve platform kaydedilir; sonuçlar bu kimlikle saklanır.

Tasarım: yazılacak.

## Başarısız deneyin otomatik teşhisi {#deney-teshis}

Yol haritasında: `deney-teshis` (0.13, P1). Bir deney başarısız olunca olaylar, sınır aşımları ve doğrulama sonuçlarından olası nedenler sıralanır; kesin bilinen neden ile ilişkiye dayanan tahmin ayrılır.

Tasarım: yazılacak.
