# Parçanın paketinin ısısı

27.12.2026

## Bugün

- Devre sayfasında bir parçanın tek ısı sığası vardır ve çoğu tahmindir: bir diyotta 1 mJ/K, bir dirençte 4 s ÷ ısıl direnç. Parça dünyada kendi gövdesinin sığasıyla ısınır. Aynı parça iki yerde başka hızla ısınır:

| Parça (30 s) | Devrede | Dünyada |
|---|---|---|
| Isıtıcı kartuş 24 V 40 W | 2 s içinde yanar | 435 °C |
| Elektromıknatıs, selenoid valf 12 V | 72,7 °C | 27–28 °C |
| ¼ W 100 Ω, 5 V | 109 °C | 54 °C |
| 1 W 1 Ω, 5 V | 1,5 s içinde yanar | 20 s sonra yanar |

- Dünyada da jonksiyon ile gövde arasında yalnız bir direnç vardır: gövde ısınırken jonksiyon ona gecikmesiz uyar, kısa bir darbe jonksiyonu ısıtmaz.
- Dünyada bir sargı, gövdesinin yüzeyi veri değerinden fazla ısı atınca gövdesinden 22 K sıcak görünür. Oysa sargı gövdenin kendisidir. LED şeridin LED'leri aynı kuralla iki kez ısınır: devrede 63 °C, dünyada 103 °C.
- Zener diyotların ısıl direnci 120 K/W (0,5 W) ve 60 K/W (1 W). Sayfalar 300 ve 110 der.

## Veri sayfaları

Jonksiyonun geçici ısıl empedansı (tek darbe, 1 W için K):

| Süre | DO-41 (1N4001) | DO-35 (BZX55, 4 mm bacak) | TO-92 (2N7000) | SOT-23 (2N7002) | TO-220 (IRFZ44N, tabına) | TO-220 (TIP31, tabına) |
|---|---|---|---|---|---|---|
| 0,1 ms | | 8,5 | 3,9 | 0,58 | 0,13 | 0,097 |
| 1 ms | | 30 | 11,3 | 3,75 | 0,5 | 0,31 |
| 10 ms | 1,0 | 63 | 26,6 | 25 | 1,3 | 0,97 |
| 0,1 s | 4,7 | 83 | 47 | 92 | 1,5 | 2,1 |
| 1 s | 20 | 130 | 87,5 | 217 | | 2,85 |
| 10 s | 42,5 | 225 | 175 | 313 | | |
| 100 s | 54 | | 312 | 405 | | |

Kartına lehimli küçük paketler, sayfanın kendi bakırı üstünde ([NDT014L](https://www.onsemi.com/pdf/datasheet/ndt014l-d.pdf), [FDD8447L](https://www.onsemi.com/pdf/datasheet/fdd8447l-d.pdf), [FDMC8878](https://www.onsemi.com/pdf/datasheet/fdmc8878-d.pdf), [FDC6330L](https://www.onsemi.com/pdf/datasheet/fdc6330l-d.pdf)):

| Süre | SOT-223 (110 K/W) | D-PAK (96 K/W) | DFN 3,3 × 3,3 (60 K/W) | SOT-23, 6 bacak (180 K/W) |
|---|---|---|---|---|
| 1 ms | 0,61 | 0,99 | 0,40 | 5,0 |
| 10 ms | 1,95 | 5,5 | 1,5 | 12,7 |
| 0,1 s | 6,2 | 19,2 | 4,9 | 43 |
| 1 s | 19,7 | 47 | 15 | 118 |
| 10 s | 50 | 70 | 32 | 170 |
| 100 s | 92 | 90 | 53 | 177 |

- Regülatörlerin ısıl kapanması: LM340 150 °C, NCP1117 175 °C, AMS1117 165 °C, LP2985 170 °C, LD39050 160 °C, MCP1700 140 °C. Verdikleri en çok akım: NCP1117 1,5 A (anması 1 A), AMS1117 1,1 A (0,8 A), LP2985 0,35 A (0,15 A), LD39050 0,8 A (0,5 A), LM340-5 2,1 A (1,5 A), LD1117 0,95 A (0,8 A), MCP1700 0,41 A (0,25 A).
- DO-201 (1N5408, 1N5822): iki sayfanın ilk 2,5 saniyesinin geometrik ortası. Ondan sonra sayfaların kartındaki bakır sayılır.
- LED lamba (Broadcom I-002): yongadan bacağına 260 K/W (5 mm), 290 K/W (3 mm). Geçici eğri verilmez.
- Direnç: IEC 60115-1 madde 4.13, anma gerilimin 2,5 katını 5 s taşımasını ister.
- Bobin: RLB0914 (10 µH–1 mH) Ø8,7 × 12 mm, bacak aralığı 5 mm; RLB1314 (10 mH) Ø11,7 × 12 mm, 7 mm ([Bourns RLB](https://www.bourns.com/docs/product-datasheets/rlb.pdf)).
- Zener: BZX55 300 K/W ve 175 °C; 1N4728A 110 K/W ve 175 °C.

## Karar

1. **Gövdenin tuttuğu ısı ağırlığından gelir**: paketin kütlesi × özgül ısısı, dünyadaki gövdenin aynı sayılarıyla. Bu tek sayı eğrilerin yavaş kısmını kendiliğinden verir.
2. **Jonksiyon ile gövde arası, birinci mertebeden birkaç ısınmanın toplamıdır** (Foster). Dirençleri ve süreleri yukarıdaki eğrilerden bulunur. Her biri adım boyunca tam çözülür, bu yüzden adımın boyu sonucu değiştirmez.
3. **Toplam ısıl direnç parçanın kendi değeridir.** İçerideki pay en çok bunun %90'ıdır. SOT-23'te bütün paylar toplama orantılıdır.
4. **Direnç, sargı ve ısıtıcı kendi gövdesidir.** Isı onların her yerinde doğar: tek sığaları gövdeninkidir, dünyada gövdeleriyle aynı sıcaklıktadırlar.
5. **Dünyada gövde, parçanın düğümüdür.** Parça yalnız iç payını taşır; kart üstündeki parça ise gövdesini de taşır, çünkü düğüm karttır.
6. **Bir şeritteki her LED, şeridin yüzeyinden yalnız kendi payını alır.**
7. **MOSFET'in çığ enerjisi yongayı kendi defterinden ısıtır** ([MOSFET çığı](mosfet-cigi.md)); iç paylara ikinci kez girmez.
8. **Hava çekirdekli sargı ile silikon ped, tezgâhta kendi yüzeyinden soğur**: 15 W/m²K, yani durgun hava ile ışınımın oda üstü 50 K'deki toplamı.
9. **Zenerlerin ısıl direnci ve en yüksek sıcaklığı sayfalarından alınır.**
10. **Bobin dik duran bir ferrit makaradır**, yatık bir direnç gövdesi değil: kartta kendi bacak aralığı, dünyada kendi boyu ve ağırlığı vardır. Isısını da o ağırlık tutar.
11. **Kendi kartı olan modül, kartının tuttuğu ve yüzeylerinin attığı ısıyla ısınır** (ağırlığı × 900 J/kgK, modelinin boyu). Dünya onu bugüne kadar şekli bilinmeyen bir kutu sayıyor, bütün ısısını en iyi direncinin yolundan atıyordu: 0,14 W çeken çizgi sensörü 75 °C okuyordu. Şimdi odasının 8 K üstünde durur.
12. **Tasarım kartına telle bağlı parça kendi gövdesini ısıtır**, kartı değil. Ayak izi `WIRE-` olanlar ile motor, servo, step motor, pil ve Peltier böyledir; dünyada tek başına duran aynı parçanın gövdesini ve yüzeylerini alırlar, hava kartın çevresindeki havadır. Bugüne kadar hepsi kartı ısıtıyordu. Birden çok motor, pil ya da Peltier varsa yalnız ilkinin ısısı sayılıyordu: iki Peltier'in 20 saniyede 148 J'ü hiçbir deftere girmiyordu.
13. **Kart üstündeki regülatör kendi paketini ısıtır**, ısısını da karta verir (`AnalogDevice.ChipPackage`). Paketin içi sayfanın direncidir, altındaki bakırın tuttuğu ısı da sayfadandır. Her regülatör kendi sayfasının akımında sınırlar ve kendi sıcaklığında kapanır; tanı, yükü sınıra değil anma akımına göre yargılar.

## Sınırlar

- Motorun ısısı ayrıdır ([motorun ısısı](motor-isisi.md)). Pil, step motor, Peltier, akkor tel, sigorta ve termistör kendi modellerinde kalır.
- Kart üstünde regülatörden başka çipler tek sığayla ısınır. XC6206'nın kısa devrede akımını düşürmesi, MCP1700'ün kısa devrede açılıp kapanması modellenmez; LD1117 ile 78M05'in sayfası kapanma sıcaklığını vermez, 150 °C alınır.
- Telle bağlı parçanın teli karta ısı taşımaz: 10 cm'lik iki AWG 24 bakır tel 2 mW/K iletir, parçanın yüzeyi 10–100 mW/K atar. Parçanın kartın hangi yanında durduğu bilinmez; kartla birbirlerine ışımazlar.
- Makaranın ağırlığı (Ø8,7 mm'de 3 g) biçiminden hesaplanmıştır; veri sayfası ağırlık vermez.
- LED şeridin parçaları dünyada ortak bir yüzeyi paylaşır; yalnız devrede her biri kendi yolundan soğur. Kırmızı şeridin dirençleri bu yüzden devrede 103 °C, dünyada 66 °C okur. Şeridin bakırı komşu parçalar arasında havadan beş kat kadar iyi iletir (70 µm, 5 mm genişlikte hesapla), gerçeğe yakın olan dünyadakidir.
- LED'in bacağı boyunca ısınması bir çubuk modelidir; ölçülmüş eğrisi yoktur.
- Isıl dirençler sıcaklıkla değişmez.
- Eğrilerden okuma payı yaklaşık %5'tir. Modelin sapması DO-41, TO-92 ve TO-220 FET'te en çok %5, DO-35'te %7, TIP31'de %13'tür; SOT-23'te 1 ms ve altında %21, 10 ms'den sonra %4'tür.

## Doğrulama

`RegulatorLimitTests`: yedi regülatör kısa devrede kendi akımında sınırlar ve kendi sıcaklığında, sayfasının eğrisinin verdiği sürede kapanır; dört paketin ısınması eğrilerine %13 içinde uyar; anma akımını aşan yük tanıda söylenir.

`HungPartsTests`: kartta iki motorun, pilin ve Peltier'in her biri tezgâhtaki kadar ısınır, defter kapanır; 12 V'a bağlanan CR2032 iki yerde de alev alır; ısıtıcı kartı ısıtmaz, lehimli direnç ısıtır.

`ModuleHeatTests`: dört modülün yüzeyinden attığı ısı 10,5–11,8 W/m²K, tuttuğu ısı ağırlığının verdiği kadardır.

`PackageHeatTests`: DO-41, DO-35, TO-92 ve iki TO-220'nin eğrileri; bir uzun adımın çok sayıda kısa adıma eşitliği; sonunda sayfanın toplam direnci; direncin 5 saniyelik aşırı yükü; on parçanın devrede ve dünyada aynı sıcaklığı.
