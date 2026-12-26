# Aracın alanı

26.12.2026

## Bugün

- Araç belgesi (`AssemblyDocument.World`) aracın kendi alanını tutar: boyut, duvar, zemin gereci, yerçekimi, hava, rüzgâr, eğim, başka gereçten yamalar, rampa ve itilebilir cisimler. Koşu hepsini benzetir, montaj da oradan kurulur.
- API yalnız beş hazır alandan birini seçtirir (`arena: oval | eight | obstacles | empty | ramps`). Kendi alanı yalnız dosyası elle yazılmış bir projede bulunur.
- `world.load`'un `environment`'ı araca verilince "kullanılmadı" denir. Dünyada aynı ayarların hepsi vardır.
- Kendi alanına bant çekilmiş bir araçta çizgi modülü bandı görür, resim görmez: resmin zemini yalnız hazır pistin çizgilerini bilir.
- Dünyanın zemin yamaları (buz, halı) belgesinde ve fiziğinde vardır, API'de yoktur; `world.describe` da söylemez. Rüzgâr, hava yoğunluğu ve duvar boyu verilebilir ama geri okunmaz.

## Karar

1. **`circuit.edit`'in yeni işlemi `environment`.** `world.edit`'in aynı adlı işlemiyle aynı ayarları alır; verilmeyen kaldığı gibi kalır. Dünya ile araç aynı belgeyi (`WorldSpec`) kullandığı için okuma, sınır ve hata da tek yerdedir (`SetEnvironment`).
2. **İlk ayar, seçili hazır alanı aracın kendi alanı yapar**: oval pistteyken `gravity: 1.62` verilirse pist Ay'dadır. `arena` o andan sonra `custom` okunur; `vehicle {arena: "oval"}` hazır olana döner, kendi alanı saklanır, `arena: "custom"` ona geri döner.
3. **`world.load`'un `environment`'ı araçta da aynı işi yapar.** Önce `arena`, sonra `environment` uygulanır.
4. **Aracın alanındaki engeller biçim alır**: `shape` (`box`, `ramp`, `cylinder`, `sphere`), `yaw_deg`, `elevation`, `movable`, `mass_g`, `material`, `name`. Dünyada bunlar cisimdir (`add_body`, `add_prop`), orada engel kutu olarak kalır.
5. **`patches` her ikisinde de vardır**: zeminin başka gereçten yamaları, `tapes` gibi listenin tümü verilir.
6. **`terrain` araçta** `flat`, `slope`, `hills` ya da `heightmap`'tir. Dünyanın arazisi `terrain.*` yöntemleriyle kurulur.
7. **`circuit.vehicle` alanı `environment`'ta söyler**, hazır alanda da: engelin nerede olduğu koşmadan bilinir. Yazılan her ayar aynı adla geri okunur; `world.describe` da artık rüzgârı, havayı, duvar boyunu ve yamaları söyler.
8. **Araçta karşılığı olmayan ayar adıyla geri çevrilir**: `humidity`, `step_mode`, `step_tolerance`, `fracture`, `light.room_light`, `light.exposure_ev100`.
9. **Resim ve kamera bandı görür**: zemin, dünyadaki gibi algılayıcının okuduğu bantlardan çizilir.
10. **Eksi yerçekimi araçta da yukarı çeker**, dünyadaki gibi. Koşu işaretini atıyordu.

## Sınırlar

- Modelden engel (`MeshObstacles`) API'den eklenmez; varsa `models` adını ve yerini söyler.
- Yamalar dikdörtgendir ve eksenlere paraleldir.
- Resmin ışığı araçta sabittir; `light` ve `site` algılayıcılara işler.

## Doğrulama

- Yazılan her ayar geri okununca aynıdır; adı, sınırı ve türü yanlış olan adıyla söylenir.
- Bir hazır alanın kendi alanı yapılmış hali aynı zemini, engelleri, çizgileri ve başlangıcı verir.
- Buzda dönen teker kayar, eğimde boştaki araç g·sin θ ile iner, Ay'da tekerler ağırlığın altıda birini taşır.
- İtilebilir kutu çarpınca yer değiştirir, sabit olan değiştirmez.
- API'den çekilen bandı hem çizgi modülü hem resim görür.
- Montaj aynı alanı alır.
