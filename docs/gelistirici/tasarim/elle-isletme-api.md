# Elle işletme (API)

26.12.2026

## Bugün

- Devre sayfasında koşarken düğmeye basılır, potansiyometre çevrilir, LDR'nin ışığı, NTC'nin sıcaklığı, bir algılayıcı modülün çıkışı ve motorun yükü değiştirilir. API'de çıplak devrede ve araçta bunların hiçbiri yoktur: başlat düğmeli bir kod API'den sınanamaz.
- `switch.set` yalnız dünyada çalışır ve yalnız tek başına duran parçaya basar; bir kartın üstündeki düğmeye basamaz.
- `switch.set` makaralı anahtara ve güvenlik rölesine de “oldu” der, ama kontaklarını koşu çevirir: 10 ms sonra eski yerindedir.
- Devre sayfası iki kontaklı parçanın yalnız ilk kontağını çevirir: basılan acil durdurmanın bir kanalı kapalı kalır.
- `sim.step` işlemlerinden `joint.target`, öbür işlemlerden biri geri çevrilse de uygulanır.

## Karar

1. **İki yöntem: `control.list` ve `control.set {id, value}`.** Koşan devrede, araçta ve dünyada elin işletebildiği her parça bir satırdır: `id`, `part`, `kind`, `value`, ölçülebilenlerde `unit`, `min`, `max`.
2. **`kind` neyin değiştiğini söyler.** `button` (basılı mı), `switch` (kapalı mı), `knob` (0–1), `temperature` (°C), `light` (lx), `distance` (m), `level` (beslemenin payı ya da V), `load` (N·m).
3. **Değer parçanın diliyle verilir, kontağın diliyle değil.** Basılan acil durdurma `true`'dur ve iki NC kontağı açılır; basılan makaralı anahtarın NO'su kapanır, NC'si açılır. LM35 ve TMP36 °C alır.
4. **Koşunun kendisinin değiştirdiği şey listede yoktur.** Dünyada ışık, sıcaklık, uzaklık ve makaralı anahtar oradaki cisimlerden gelir; araçta takılı algılayıcı alanı görür, tekerleğe bağlı motorun yükü yerdendir. Bunlar sorulunca neden olmadığı söylenir.
5. **`switch.set` ve `switch.get` her koşuda çalışır**, bir kartın üstündeki düğmede de; yalnız elle işletilen parçayı çevirir.
6. **`sim.step`'in işlemlerinden biridir**: düğmeye basmak ile adım aynı çağrıda olur. `joint.target` da artık önce denenir.
7. **Dünyada kaydedilir**: oturumun yeniden oynatılışı aynı anda aynı düğmeye basar.
8. Hangi parçanın nasıl işletildiği tek yerdedir (`Design/HandWorked.cs`); uygulama da oradan okuyabilir.
9. **USB kablosunun fişi de elle işletilir** (`kind: plug`, 27.12.2026): dünyada bilgisayar nesnesinin satırıdır, kablonun gittiği kartın ya da USB-C'li paketin girişindeki kontağı çevirir. Kart kendi satırıyla değil, kablonun bilgisayarıyla işletilir. Çıkık kabloda kartın seri portu da kesilir: yazdığı okunmaz, ona yazılan `usb_unplugged` ile geri çevrilir. Fişin durumu koşunundur; dünyanın dosyasını değiştirmez, dünya sıfırlanınca başlangıçtaki yerine döner.

## Sınırlar

- Kontakların sıçraması ayrı bir iştir: [Kontak sıçraması](kontak-sicramasi.md).
- I²C ve tek telli modüller ortamı koşunun ortam sıcaklığından okur; çizgi modülünün gözleri çıplak devrede ayarlanmaz.

## Doğrulama

- Kitaplıktaki elle işletilen her parça üç konakta denenir: verilen değer geri okunur, devrede karşılığı ölçülür.
- Basılan düğme düğümü besler, bırakılan keser; potansiyometrenin orta ucu konumuyla orantılıdır; LM35 °C başına 10 mV verir.
- Acil durdurmanın iki kanalı ve kaçak akım rölesinin iki kutbu birlikte açılır; rölenin, güvenlik rölesinin ve pilin kontakları geri çevrilir.
- Bir kartın üstündeki düğme dünyada basılır.
- Geri çevrilen `sim.step` hiçbir düğmeye basmaz.
