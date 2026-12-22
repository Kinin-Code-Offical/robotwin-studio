# Diş ve dişli yanağının STEP'te eğri yüzeyle yazılması (`step-dis`)

Yol haritasındaki adı `step-dis` (0.16, P3).

Durum: bitti (23 Aralık 2026). Sonuçlar sonda.

## Önceki durum

STEP yazıcısı (`StepWriter`, `StepSurfaces`) ağın altındaki düzlem, silindir, koni, küre ve torusu bulup kendileri olarak
yazıyordu. Vida dişi, evolvent yanak ve eğriden çekilmiş yüzey bulunmuyor, düz parçalarıyla yazılıyordu:

| Parça | Yüz | Dosya | Hacmin gerçek katıdan sapması |
|---|---|---|---|
| Sekiz M6 dişli delikli levha (80 × 40 × 10 mm) | 15 750 | 16,6 MB | +4,2·10⁻⁴ |
| M6 kılavuz, 10 mm | 1 970 | 2,0 MB | −6,8·10⁻³ |
| Düz dişli, m = 1, z = 20 | 624 | 0,9 MB | +3,4·10⁻⁴ |
| Helis dişli, 30°, 20 mm | 24 802 | 24,8 MB | −6,5·10⁻⁴ |

Dişin yanında duran diş üstü ve diş dibi silindirleri de düz yazılıyordu: yanındaki düz parçalarla aynı kenarı paylaşamazlar.

## Karar: yüzey ağdan bulunur

Dişin nereden geldiği (delik sihirbazı, kütüphane, kılavuz) yazıcıya taşınmaz. Taşınsa döndürülen, aynalanan, desenlenen ve
kesilen her adımda da taşınması gerekirdi; başka programdan gelen ağda ise hiç olmazdı. Yazıcı bugünkü gibi yalnız ağa bakar.

1. **Vida hareketi.** Yanağın komşu üçgenleri birbirinin aynısıdır ve biri ötekine bir vida adımıyla gelir. Eş iki üçgenden
   dönme ekseni ve hatve çıkar; adım bir kez daha uygulandığında yine ağın köşelerine düşmüyorsa aday atılır.
2. **Kesit.** Ağın köşeleri eksen çevresinde geri sarılınca bir helisin bütün köşeleri tek noktada toplanır.
   - Dik hatvede (vida): sütunların kenarları eksenden geçen düzlemde kesitin doğrularını verir.
   - Yatık hatvede (helis dişli): noktalar dişlinin enine kesitini verir. Aralarındaki dönüş küçük olan parçalar tek eğride
     birleşir; eğri noktalardan geçen üçüncü derece parçalardır.
3. **Çekilmiş eğri.** Düz dişli, elips, kam: normalleri tek doğrultuya dik düz parçalar aynı işlemden geçer; sarma yerine
   izdüşüm alınır. Sıfır eğrilikli düz duvar ve gerçek köşe eğriye katılmaz.
4. **Kesilmiş parçalar.** Bir yüzeyin parçaları komşudan komşuya toplanır; başka bir işlemin kestiği parça da yüzeye
   uzaklığı ve normaliyle tanınır. Pahın diş üstünü kestiği yerde kalan ince parçalar yanağa verilir; köşe, üç yüzeyin
   gerçekten buluştuğu yere taşınır.
5. **Yazma.** Vida yüzeyi `B_SPLINE_SURFACE_WITH_KNOTS`, çekilmiş eğri `SURFACE_OF_LINEAR_EXTRUSION`, helis kenar
   `B_SPLINE_CURVE_WITH_KNOTS`; diş üstü ve diş dibi silindir kalır. Yarım turdan uzun dolanan yüzey yarım turlara
   bölünür: her yüz tek bir turun içinde kalır ve her okuyucu açabilir. B-spline'ın yüzeyden sapması en çok 5·10⁻⁶ mm.
6. **Geri çekilme.** Kenarı iki yüzeye birden oturmayan yüz, bugünkü gibi düz parçalarıyla yazılır; dosya her durumda kapalı
   bir katı olur.

## Ölçütler

- Levha, kılavuz ve saplamanın hacmi bağımsız çekirdekte (gmsh) kendi formülüyle 10⁻⁵, düz, helis ve iç dişlininki 4·10⁻⁵
  içinde; köprüyle geri okununca kapalı.
- Sekiz M6 dişli delikli levha 800 yüzün ve 4 MB'ın altında.
- `StepWriterTests`'teki on altı parça aynı yüzlerle, aynı hacimle.
- Standart parçaların hiçbirinde (cıvata, somun, saplama, setuskur) düz yanak kalmaz.

## Sonuç

| Parça | Önce | Şimdi | Hacmin formülden sapması |
|---|---|---|---|
| Sekiz M6 dişli delikli levha | 15 750 yüz, 16,6 MB | 694 yüz, 3,6 MB | +4·10⁻⁸ |
| M6 kılavuz, 10 mm | 1 970 yüz, 2,0 MB | 88 yüz, 0,4 MB | −6·10⁻⁷ |
| M20 saplama, 31 mm | | 112 yüz, 0,7 MB | −1·10⁻⁷ |
| Düz dişli, m = 1, z = 20 | 624 yüz, 0,9 MB | 124 yüz, 0,5 MB | +2·10⁻⁶ |
| Helis dişli, 30°, 20 mm | 24 802 yüz, 24,8 MB | 122 yüz, 1,8 MB | −2·10⁻⁶ |
| İç dişli, 48 diş, 15° | 3 844 yüz | 196 yüz, 1,3 MB | −1·10⁻⁷ |

Sapmaları Open CASCADE dosyadaki yüzeylerin kendisinden ölçtü.

Rastgele ölçülü ve rastgele yönde duran 1200 parça (saplama, burç, delik, pafta çekilmiş çubuk, kör delik, dişli) ve
rastgele aralıklı 120 delikli levha yazıldı: hepsi geçerli ve kapalı tek katı, dişli yüzeyi düz kalan yok. Vida dişlerinde en
büyük sapma 2,2·10⁻⁶, on altı ve daha çok dişli dişlilerde 4·10⁻⁵. Bu tarama tek tek parçaların göstermediği kusurları çıkardı: düzenli dizilmiş başka deliklerin kenarlarından
kurulan sahte vida, tek köşesi 0,8 µm dışarıda kalan pahın bütünüyle reddi, eni sıfıra inen yamalar.

Açık kalanlar:

- On altıdan az dişli, dibi oyulan dişlide sapma 3·10⁻⁴'e çıkar: dip eğrisi ağda dört beş noktadır, yüzey o noktalardan
  geçer. Daha sık ağ üretmek `GearGeometry`'nin işidir.
- 1200 dosyanın 7'sinde köprünün ağ örücüsü, eni 10⁻³ mm'nin altındaki bir yüzün kenarında alanı sıfır bir yarık bırakır. Dosyadaki katı
  geçerlidir ve hacmi tamdır; yalnız köprüyle geri okunan ağ kapalı sayılmaz.
