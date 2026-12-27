# Kartın parça tablosu: bütün parçalar tek tabloda, toplu düzenleme

27 Aralık 2026. PCB sayfasındaki "Ayak izi atama" penceresinin parça tablosuna dönüşmesi.

Çekirdek: `Pcb/PartsEdit.cs` (yeni), `Automation/ApiSession.Pcb.cs` (`pcb.edit` içindeki `place`).
Uygulama: `Pages/PcbPage.PartTable.cs` (`PcbPage.FootprintTable.cs` yerine), `Pcb/BoardCanvas.Editing.cs`.

## Bugün

- Kartta parçanın değeri görünür ama değiştirilemez; şemaya dönmek gerekir.
- Yer, açı, yüz ve kilit parça parça açılan bir pencerede düzenlenir. On direnci aynı hizaya koymak on pencere demektir.
- Şemanın alan tablosu değeri toplu değiştirir ama kartı bilmez.
- `pcb.edit` içindeki `place` bir çağrıda tek parçaya yazar ve x ile y'yi her seferinde ister.

## Karar

1. **Satır parçadır.** Sütunlar: ad, değer, ayak izi, X, Y, açı, yüz, kilit. Ada tıklanınca parça kartta seçilir.
2. **Hücreye yazılır.** Değer şemadaki parçaya yazılır ve iki sayfada birden değişir. Tutar olarak okunmayan değer nedeni
   söylenerek geri çevrilir (şemanın tablosuyla aynı kural).
3. **Toplu düzenleme seçimledir.** Satırlar işaretlenir; işaretli bir satırın hücresine yazılan, işaretli bütün satırlara
   geçer. Değer yalnız aynı birimle ölçülenlere geçer: seçimde direnç de kondansatör de varsa 10k yalnız dirençlere yazılır.
   Her değişiklik tek geri alma adımıdır.
4. **Yollar kopmaz.** Yeri ya da açısı değişen parçanın pedindeki yol uçları onunla gider. Yüzü değişen parçaya bağlı yol
   parçaları kalkar (artık yanlış yüzdedirler). Tuvaldeki döndürme ve çevirme de aynı çekirdek işlevini kullanır.
5. **Arama ve sıralama.** Arama ada, değere, ayak izine bakar. Sütun başlığı sıralar, ikinci tıklama tersine çevirir.
6. **API.** `place` bir ad yerine `refs` listesi alır; `x`, `y`, `rotation`, `side`, `locked` alanlarından yalnız verilenler
   değişir. `tracks: true` yol uçlarını taşır; verilmezse eskisi gibi yerlerinde kalırlar.

## Sınama

- Çekirdek: taşınan, döndürülen ve çevrilen parçanın yol uçları; `refs` ile toplu yazma; eksik alan ve bilinmeyen ad.
- Uygulama: `--selftest` içinde tablo açılır, iki direncin değeri toplu değişir, kondansatörünki değişmez, geri al tek adımda döner.
