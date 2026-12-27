# Teknik resim: kesit ve ayrıntı görünüşleri, pafta penceresi

27 Aralık 2026. Yol haritası: `d10-12`. Öncesi: [teknik-resim.md](teknik-resim.md).

Çekirdek: `Modeling/SheetSetup.cs` (ayar), `Automation/WorldDrawing.Sheet.cs` (kesit, ayrıntı ve yerleşim), `Automation/SheetDrawer.cs` (iki belgenin ortak çizimi).
API: `doc.render` (`drawing`), `model.export`, `world.edit` ve `model.edit` (`drawing`).
Uygulama: `Shell/DrawingWindow.cs` (pencere), `Shell/SheetCanvas.cs` (pafta), `Shell/PartDrawings.cs`; Parça ve Dünya sayfası açar.

## Önce

- Paftada üç görünüş ve izometrik görünüş var. Bir parçanın içi (kör delik, cep, boşluk) yalnız kesikli çizgilerden okunur; üst üste binince okunmaz.
- Küçük bir yer büyük bir parçanın paftasında birkaç nokta kadardır.
- Pafta dışa aktarma kutusundan doğrudan dosyaya yazılır: ne çıkacağı görülmez, ayarı yoktur.

## Olacak

1. **Kesit.** Parça bir eksenine dik düzlemle kesilir; bakan taraftaki yarısı kalkar, kesilen yüz 45° taranır. Yeri paftanın kendi ölçüsüyle
   verilir: parçanın o eksendeki alt ucundan milimetre (delik tablosunun X ve Y'si gibi). x kesiti soldan görünüşe, y önden, z üstten görünüşe
   benzer; `flip` öbür yandan bakar. Kesit yeri, kesitin dik göründüğü görünüşte uçları kalın, noktalı kesik çizgi, bakış okları ve harfle durur;
   kesitin üstünde `A–A` yazar. Kesitte gizli çizgi çizilmez.
2. **Ayrıntı.** Bir görünüşün ya da kesitin bir dairesi, içindeki çizgilerle daha büyük ölçekte ayrı çizilir. Ölçek verilmezse daireyi pafta
   üstünde 60 mm'ye sığdıran en büyük standart ölçektir (ISO 5455). Daire yerinde ince çizilir ve harfini taşır; ayrıntının üstünde `B (5:1)`
   yazar. İçine düşen deliklerin adları da büyük ölçekte yazılır.
3. **Pafta.** Kesit ve ayrıntı parçanın ölçeğini küçültmez: A4'e sığmayan A3'e, o da yetmezse A2, A1, A0'a geçer. Kesit önce benzediği görünüşün sırasına
   konur, yer yoksa boş ilk yere; ayrıntılar ve izometrik görünüş kalan yere. Hiçbir çizim öbürüne, tabloya ya da antete binmez. Sayı sınırı yoktur.
4. **Pafta penceresi.** Dışa aktarmadan önce pafta görülür. Kesit düğmesiyle bir görünüşe tıklanan yerden kesilir (delik eksenine ve ortaya yapışır),
   ayrıntı düğmesiyle daire sürüklenir; yerleri ve ölçekleri sayıyla da yazılır, seçilen silinir. Gizli çizgiler açılıp kapanır. Buradan PDF, SVG ve DXF
   kaydedilir. Ayar parçayla birlikte saklanır.
5. **API.** `doc.render`'ın `sections` ve `details`'i; verilmezse parçanın kendi ayarı. Yanıtta paftanın boyu ve her görünüşün yeri vardır.

## Ölçü

- Kesit alanı: taranan yüzün alanı kapalı formülle (delikli blok, boru, küre, eğik delik) binde bire kadar.
- Tarama çizgilerinin toplam boyu × aralığı = kesit alanı (çizgi aralığının payı kadar); hiçbir tarama çizgisi boşluğa taşmaz.
- Ayrıntının her çizgisi kendi görünüşünün çizgisidir: geri küçültülünce üstüne düşer ve dairesinin dışına çıkmaz.
- Rasgele kesit ve ayrıntılarla 200 pafta: hiçbir görünüş, tablo ve antet üst üste binmez, hiçbir şey çerçeveden taşmaz.
- Ayar verilmeyen parçanın paftası bugünküyle aynıdır.

## Sonra

Geometrik tolerans çerçeveleri (datum harfi, konum, diklik, düzlemsellik), kademeli ve yarım kesit, kopuk görünüş.
