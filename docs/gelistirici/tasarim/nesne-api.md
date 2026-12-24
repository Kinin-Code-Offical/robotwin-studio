# Kurulu nesne, kablo ve çarpışma katmanı API'den

24 Aralık 2026. Dünyada duran bir cismin boyunun, doluluğunun, renginin ve çarpışma katmanının, takılı bir kablonun ve
katmanların birbirine değip değmediğinin pencere açmadan değiştirilmesi için koddan önceki tasarım.

Çekirdek: `Automation/ApiSession.Edit.cs` (`set`, `connect`), `Sandbox/WorldLayers.cs` (katmanlar), `Sandbox/WorldDocument.cs`
(`WorldObject`, `WorldCable`).

## Bugün

- `set` bir cismin adını, malzemesini, kütlesini, yerini ve parametrelerini alır; boyunu, doluluğunu ve rengini almaz. Boyu
  değişecek cisim silinip yeniden eklenir, ona bağlı eklemler ve kablolar da birlikte gider.
- Çarpışma katmanı `params` içinde yalnız numarasıyla verilebilir; katmanın adı ve hangi katmanların birbirinden geçtiği
  verilemez.
- Takılı kablonun kesiti, boyu ve rengi değiştirilemez; lehimli uç hiç verilemez.
- `world.describe` nesnenin parametrelerini, katmanını ve doluluğunu, kablonun boyunu ve lehimini söylemez.
- `unjoin`, çözdüğü ekleme verilmiş zamanlı yükü dünyada bırakır; nesne silinince o da gider.

## Karar

1. **`set` dört ayar daha alır**: `size` [x, y, z] m (yalnız kutu, silindir, küre, plaka ve tekerlek), `infill` 0 … 1,
   `color` `#RRGGBB`, `layer` ad ya da numara. `add_body`, `add_model` ve `add_part` da alır; `size` yalnız cisimde.
2. **Boy değişince yer ve eklem noktaları kalır.** Yer cismin tabanının ortasıdır; uygulamanın yaptığı da budur.
3. **`layer` bilinmeyen bir adı yeni katman yapar** ve yanıtın `warnings`'inde bunu söyler: bir yazım hatası yeni bir katman
   olarak görünür. `null` ya da `0` herkesin katmanına döndürür.
4. **Yeni düzenleme `layers`**: `a`, `b` (ad ya da numara) ve `collide`; iki katmanın parçaları birbirine değer ya da
   birbirinden geçer. Burada bilinmeyen ad reddedilir.
5. **Yeni düzenleme `cable`**: `cable` ve değişenler: `awg`, `length` (`null`: kendiliğinden), `color`, `tied`,
   `electrical_only`, `name`, `soldered_a`, `soldered_b`. `connect` aynı alanları alır. Bükülmeyen bir uzunluk, yani iki uç
   arasından kısa bir kablo, `connect`'te nasılsa öyledir.
6. **`world.describe` geri verir**: nesnede `params`, `layer`, `infill`; kabloda `length`, `color`, `tied`, lehimli uçlar;
   dünyada `layers` (numara, ad, içinden geçtikleri). Okunan yazılabilir.
7. **Eklemi giden yük de gider.** `unjoin` ekleme verilmiş zamanlı yükleri kaldırır.

## Sınırlar

- Bir modelin (3B dosyadan gelen cismin) boyu dosyasındadır; `size` orada reddedilir.
- Robot projesinden gelen nesne ve kablo değiştirilebilir; proje yenilenince projedeki haline döner.

## Doğrulama

- Boyu değişen kutunun kütlesi yoğunluk × hacim × doluluk formülünü, düşüşü ve durduğu yer yeni boyu verir.
- Silinip yeniden eklenmiş cisimle boyu değiştirilmiş cisim bit bit aynı hareketi verir; ekleme ve kabloya dokunulmaz.
- Birbirinden geçen iki katmanın kutuları içinden geçer, ikisi de yere değer; matris geri alınınca üst üste durur.
- Kablonun direnci kesitinin ve boyunun formülünü (ρL/A) izler; lehimli uç fiş direncini düşürür.
- `world.describe`'ın verdiği her nesne ve kablo ayarı hazır dünyaların hepsinde geri yazılınca dünya değişmez.
