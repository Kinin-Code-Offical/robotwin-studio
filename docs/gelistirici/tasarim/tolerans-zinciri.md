# Tolerans zinciri: montajda iki yüzün arası ne kadar oynar

27 Aralık 2026. Yol haritası: `d10-12`.

Çekirdek: `Sandbox/ToleranceLoop.cs` (yeni), `Mechanics/ToleranceStack.cs`. API: `assembly.tolerance`.
Uygulama: Montaj sayfasının ölçme kartı ve Tolerans zinciri penceresi.

## Bugün

- En kötü durum, karelerin toplamı ve rasgele çekiliş hesabı var (`ToleranceStack`), ama yalnız API'den ve ölçüler elle verilerek.
- Uygulamada iki yüzün arası ölçülür; bu aralığın üretimde ne kadar oynayacağı görülmez.

## Olacak

1. **Zincir bağlardan bulunur** (`ToleranceLoop.Between`). İki paralel yüz seçilir. Montajın yüzleri bu yöndeki yerleriyle düğümdür; aynı
   parçanın iki yüzünün arası o parçanın bir ölçüsüdür, bir bağ iki parçanın yüzünü birbirine bağlar. En az ölçüden geçen yol zincirdir:
   aynı aralığı daha çok ölçüyle anlatan her yol daha geniş oynar. Bağla bağlı olmayan iki parça için zincir yoktur, bu söylenir.
   Aralıklı bağın aralığı da bir ölçüdür. Eş eksenli bağda, yön eksene dikse iki eksenin yeri bağlanır; milin deliğindeki boşluğu ayrı bir
   ölçüdür (0 ± boşluğun yarısı).
2. **Her ölçünün toleransı.** Başlangıçta ISO 2768-1 orta (m); f, m, c, v, ISO 286'dan bir sınıf ya da ± değer seçilir. Tek satırda ya da bütün
   zincirde değişir.
3. **Sonuç.** Aralığın anma değeri, en kötü durumu, ±3σ'sı; verilen sınırların dışında kalacak montajların payı; her ölçünün değişintideki
   payı (hangi ölçüyü sıkılaştırmak işe yarar). Sıcaklık verilirse parçalar malzemelerine göre uzar.
4. **Pencere.** Ölçme kartında iki paralel yüz seçiliyken "Tolerans zinciri" düğmesi. Satıra gelince ölçü görünüşte iki yüzü arasında çizilir.
   Tablo CSV, rapor PDF olarak alınır. Toleranslar montajla saklanır.
5. **API.** `assembly.tolerance` iki yüz (`from`, `to`) alınca ölçüleri kendi bulur ve `dims`'te geri verir.

## Ölçü

- Plaka, blok ve kapaktan bir yığın: zincir elle yazılanla aynı ölçüler ve yönler; toplamı ölçülen aralıkla binde bir mikrona kadar aynı.
- Rasgele 500 yığın (bağları rasgele sırada, fazladan bağlarla): toplam ölçülen aralığa eşit, ölçü sayısı bütün yolların en azı (küçük
  yığınlarda bütün yollar sayılarak).
- Hiçbir ölçünün iki kez geçmediği; bağsız parçada zincir olmadığı.
- Sonuçlar elle verilen aynı ölçülerin `assembly.tolerance` sonucuyla aynı.

## Sonra

Dönme hataları (yüzlerin dikliği, bir boşluğun kolla büyümesi), geometrik toleranslar, kesit görünüşü.
