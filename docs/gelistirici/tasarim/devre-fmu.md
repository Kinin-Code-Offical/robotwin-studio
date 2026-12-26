# Devrenin FMU'su

27.12.2026

## Bugün

- Kullanıcının kendi parçası FMU'da öntanımlı değerine döner: kendi yaptığı 47 kΩ, altındaki kitaplık 47 kΩ'uyla 10 V'u 5 V yerine 9,79 V'a böler, hiçbir şey söylenmez.
- Biçimi verilmemiş her etiket "giriş" sayılır. On beş hazır devrenin hiçbirinde çıkış yoktur, altısında `GND` bir kaynakla sürülür ve devre çözülemez.
- Global etiketin biçimi uygulamada değiştirilemez; belge değiştirilebildiğini yazar.
- Aktarma yalnız uygulamanın menüsündedir.

## Karar

1. **Devrenin kendi parçaları FMU'yla gider** (kaynaklarındaki `parts.json`): çözülmesi için gerekenler; 3B modeli ve ayak izi gitmez.
2. **Kitaplıkta olmayan parça aktarmayı durdurur** ve adıyla söylenir.
3. **Uçlar seçilen etiketlerdir**: kök sayfanın yönü Giriş ya da Çıkış olan global ve hiyerarşik etiketleri. Hat etiketi uç olmaz, toprak hiç olmaz.
4. **Yeni global etiket çift yönlüdür**; yönü sağ tık menüsünden seçilir ve etiketin ucunda görünür.
5. **API'de her hat ya da pin uç olabilir** (`circuit.export_fmu`, `inputs`, `outputs`). Verilmezse 3. madde geçerlidir.
6. **Yazılmadan önce devre bir kez çözülür**: çözülemeyen uçlar dosyada değil çağrıda söylenir.

## Sınırlar

- Kartların yazılımı FMU'da çalışmaz (`left_out`).
- Eski dosyalarda biçimi yazılmamış global etiket giriş sayılmayı sürdürür.

## Doğrulama

`CircuitFmuTests`: kendi direnci ve kendi modülüyle kurulan bölücü 10 · 50/97 V verir (yönetilen model ve yerel ikili, FMI 2.0 ve 3.0); hazır devrelerin hiçbirinde kendiliğinden uç yoktur; API'nin yanıtı dosyadaki GUID ve uçlarla aynıdır.
