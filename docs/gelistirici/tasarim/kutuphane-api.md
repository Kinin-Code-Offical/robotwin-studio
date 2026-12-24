# Dış kütüphaneler API'den

24 Aralık 2026. KiCad, SPICE, Fritzing ve RobotWin parça dosyalarının pencere açmadan alınması için koddan önceki tasarım.

Çekirdek: `Libraries/PartImport.cs` (dosyaları tek listede okur), `Automation/ApiSession.Parts.cs` (`parts.import`).

## Bugün

- İçe aktarma yalnız uygulamanın penceresinde var. API ile çalışan biri üreticinin SPICE modelini ya da KiCad kılıfını
  devresine koyamıyor; `parts.list` yalnız hazır kataloğu gösteriyor.
- Kütüphaneden gelen bir parçayı kullanan proje `circuit.save` ile yazıldığında parça dosyaya girmiyor. Dosya, kütüphanesi
  olmayan bir bilgisayarda o parçasız açılıyor. Dünyaya konan parçalarda da aynısı oluyor.
- Aynı KiCad kütüphanesi ikinci kez alınınca otomatik eşlenen parçalar `-2`, `-3` diye çoğalıyor.

## Karar

1. **Tek yöntem.** `parts.import {paths, names?, options?, dry_run?, out?}`. `paths` dosya ya da klasördür; klasörün altındaki
   bütün parça dosyaları bulunur. Tür uzantıdan ve içerikten anlaşılır: `.kicad_sym`, `.kicad_mod`, `.pretty`; `.lib`, `.mod`,
   `.sub`, `.cir`, `.sp`, `.spi`; `.fzpz`, `.fzp`; `.rwpart`, `.rwlib`, `.rwfp`; adı verilen `.fmu`.
2. **Alınanlar oturumun kataloğuna girer**: `parts.list`, `circuit.edit` ve `world.edit` onları hemen görür. Kullanıcının
   kütüphane klasörüne bir şey yazılmaz. Kalıcı istenirse `out` hepsini bir `.rwlib` dosyasına yazar; o da `paths` ile geri okunur.
3. **Aynı dosya aynı kimliği verir.** İçe aktarıcı kimlikleri hazır kataloğa göre verir, daha önce alınanlara göre değil.
   Yanıt her parça için `added`, `same`, `replaced` ya da `refused` der. Hazır kataloğun kendi parçası değiştirilmez.
   Bir ayak izi adının anlamı hiç değişmez: aynı adla başka bir ayak izi gelirse kendi adını alır (`AD@işaret`). Yoksa
   ikinci kütüphane, birincinin kartlardaki pedlerini değiştirirdi.
4. **Penceredeki seçimler `options` ile**: kılıf (`footprint`), KiCad bacağının pedi (`pads`), SPICE düğümünün adı (`pin_names`),
   KiCad'in kendi bacakları (`own_pins`). Bir türde anlamı olmayan seçenek geri çevrilir.
5. **Belge parçasını taşır.** Katalog, dosyadan gelen her parçanın aslını tutar; `circuit.save` ve `world.save` kullanılanları
   dosyaya koyar. Belgeyi açan her yol (devre, dünya, Montaj, doğrulama) parçaları önce kataloğa alır.
6. **Dosya sınırı.** Sunucunun çalışma klasörü dışındaki dosyalar okunmaz. Bu, dosyaların içinden adı geçenler için de geçerlidir:
   SPICE `.include`, KiCad 3B modeli, Fritzing resmi. KiCad'in kurulu 3B model klasörü okunabilir.
7. **Bulgular** İngilizce ve satır numarasıyla gelir. Alınamayan her parça nedeniyle `left_out` listesindedir.

8. **Katalog büyüklükle doğru orantılı büyür.** Her ekleme bütün listeleri yeniden kopyalıyordu: 20.000 parça 13 saniye.
   Aramalar kilitsiz sözlükten, listeler değişiklikten sonra ilk okunuşta çıkarılan bir kopyadan verilir.

## Sınırlar

- Katalog sunucunun bütün oturumlarında ortaktır; alınan parçayı hepsi görür.
- Sunucu kapanınca alınanlar gider; `out` ile yazılan dosya kalır.
- KiCad 5'in eski `.lib` sembolleri okunmaz, söylenir.

## Doğrulama

- Dirençlerden kurulu bir `.subckt` alınıp devreye konur; gerilimleri kapalı formülle aynıdır.
- Kaydedilen proje, parçası silinmiş bir katalogda açılır ve aynı gerilimi verir.
- Aynı dosya iki kez alınınca katalog büyümez; değişen dosya parçayı değiştirir.
- Çalışma klasörünün dışını gösteren `.include` okunmaz.
- Fritzing'in kendi kitaplığının tamamı alınır; süre ve kimlikler ölçülür.
