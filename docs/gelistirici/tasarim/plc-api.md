# PLC programı API'de: okuma, yükleme, yeniden başlatma

25 Aralık 2026. Bir dünyanın PLC'sini penceresiz programlama: Yapısal Metin, merdiven ve blok diyagramı.

Çekirdek: `Industrial/StructuredText.cs`, `Industrial/Ladder.cs`, `Industrial/Fbd.cs`, `Industrial/StDeclarations.cs`,
`Sandbox/WorldPhysics.Plc.cs`. API: `Automation/ApiSession.Plc.cs`.

## Bugün

- PLC'nin programı dünya nesnesinin parametrelerinde durur: `language`, `program`, `ladder`, `fbd`. API bunları yalnız
  `world.edit` ile ham yazı olarak yazabilir. Merdivenin ve blok diyagramının dosya biçimi hiçbir yerde yazılı değildir.
- `world.edit` dünyayı baştan kurar. Uygulamadaki "Kaydet ve PLC'ye yükle" ise çalışan PLC'ye indirir, hat durmaz.
- Derlenmeyen bir program `world.edit`'ten sessizce geçer: PLC, STOP'ta başlar ve neden yalnız `plc.get`'te görünür.
- `plc.get`, reddedilen bir yüklemenin hatasını eski program çalışırken de `fault` olarak gösterir.

## Karar

1. **Dört yöntem.** `plc.program` programı okur, `plc.load` yükler, `plc.restart` STOP'tan RUN'a alır, `plc.blocks` blok
   diyagramının bloklarını bacaklarıyla, merdivenin hücrelerini alanlarıyla sayar.
2. **Yükleme çalışan PLC'ye yapılır.** Dünya baştan kurulmaz; program soğuk başlar, uygulamadaki gibi. Tasarımda da o kalır:
   `world.save` onu yazar, `world.reset` onunla başlar. `edit.undo` önceki programı getirir (dünya baştan başlar).
3. **Derlenmeyen program yüklenmez.** İstek, bütün sorunları yerleriyle söyleyerek reddedilir ve hiçbir şey değişmez.
   `dry_run` reddetmez, sorunları listeler.
4. **Verilmeyen kalır.** Yalnız `variables` verilirse program aynı kalır, tablo değişir; yalnız `rungs` verilirse bildirimler kalır.
   Dil verilmezse içerikten anlaşılır: `text` Yapısal Metin, `rungs` merdiven, `networks` blok diyagramı.
5. **Değişken tablosu her dilde aynıdır**: `variables` (ad, tür, bölüm, niteleyici, adres, ilk değer, açıklama). Tablo bütün
   olarak verilir; olmayan satır silinir. Tablonun tutamadığı satırlar (`A, B : BOOL;`) metinde kalır.
6. **Merdiven, düzenleyicinin kurallarıyla kurulur.** Bobin her zaman bobin sütununa gider ve satırındaki boşluk tel olur. Satır
   verilmezse 0, sütun verilmezse bir öncekinin sağıdır: seri bir basamak yalnız türler ve değişkenlerle yazılır.
7. **Blok diyagramında her bağ, düzenleyicinin denetiminden geçer** (olmayan bacak, uymayan tür, geri besleme). Yeri verilmeyen blok,
   kaynaklarının sağına ve boş yere konur; verilen yerler değişmez.
8. **Okunan, geri yazılabilir.** `plc.program`'ın verdiği alanlar `plc.load`'a olduğu gibi verilebilir ve aynı program çıkar.
9. **Hata yeri sayıyla verilir**: `line`, `rung` ya da `network` (1'den başlar) ve İngilizce ileti.

## Sınama

- Rastgele merdivenler ve diyagramlar okunur, geri yüklenir: dosya aynı, programın çalışması aynı.
- Aynı mantık üç dilde yüklenir, aynı girişlere aynı çıkışları verir.
- Derlenmeyen program: dünya, PLC ve tasarım bayt bayt aynı kalır.
- Çalışan hatta yükleme zamanı ve cisimleri değiştirmez; `sim.snapshot` ve `sim.checkpoint` yüklemeyi de geri getirir.
- Yeri verilmeyen bloklar üst üste binmez; verilenler yerinde kalır.
