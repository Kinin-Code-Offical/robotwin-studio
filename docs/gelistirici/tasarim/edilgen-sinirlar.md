# Edilgen parçaların sınırları

26.12.2026

## Bugün

- Potansiyometre hiç ısınmaz ve yanmaz. 5 V'u orta uçtan bir uca bağlayıp uca doğru çevirmek 2 A'e kadar akım verir, parça sağlam kalır.
- Bobinin anma akımı kütüphanede yazar, modelde okunmaz. Direnci her değerde 0,1 Ω'dur: 10 mH'lik bobin 1 A'i ısınmadan taşır.
- MOSFET'in en yüksek akaç akımı parçanın açıklamasında yazar, modele verilmez.
- Peltier modülünün `qmax` değeri okunmaz: değiştirmek hiçbir şeyi değiştirmez.

## Veri sayfaları

| Parça | Değerler |
|---|---|
| Bourns PTV09 (karbon yol) | 0,05 W; 50 °C'de tam, 70 °C'de üçte bir |
| Bourns 3296 (sermet yol) | 0,5 W; 70 °C'de tam, 125 °C'de sıfır |
| Bourns RLB0914, 10 µH | 48 mΩ, 2,7 A (40 K), doyma 6,7 A |
| Bourns RLB0914, 100 µH | 0,28 Ω, 1,1 A, doyma 2,1 A |
| Bourns RLB0914, 1 mH | 2,1 Ω, 0,42 A, doyma 0,65 A |
| Bourns RLB1314, 10 mH | 12 Ω, 0,1 A (20 K) |
| HB TEC1-12706, sıcak yüz 25 °C | 14,4 V, 6,4 A, 66 K, 50 W |

## Karar

1. **Potansiyometrenin direnç yolu, havaya ısı veren bir şerittir.** Isı, akımın geçtiği parçada ve orta ucun değdiği yerde çıkar, şerit boyunca yayılır. İki ucun ve orta ucun son sıcaklığı kapalı formülle bulunur; en sıcağı 250 °C'ye varınca orası yanar. Akımın çok geçtiği yarı ya da orta uç açık devre olur.
2. **Yayılma karbonda yolun beşte biri, sermette dört katıdır.** Karbon yol fenolik karton üstündedir, sermet yol seramik üstündedir: seramikte bütün yol aynı sıcaklıktadır.
3. **Bobin I²·R ile ısınır.** Isıl direnci veri sayfasındaki ısınmadan gelir, sargısı 250 °C'de yanar (`inductor_burnt`).
4. **Doyma akımı aşılınca arıza tespiti söyler.** Endüktansın akımla düşmesi sonradan eklendi: [bobin-doymasi.md](bobin-doymasi.md).
5. **MOSFET'in akaç akımı `idmax` değeridir.** Arıza tespiti ortalamasını ona karşı tutar; model sınırı uyarısı 10 ms süren aşımda verilir.
6. **Peltier'in dört değeri de kullanılır.** Üç değerden kurulan modül `qmax`'tan %12 fazla ısı taşır. Eksik olan, direncin sıcaklıkla artışıdır: öteki üç değer modül soğukken, `qmax` bütün modül sıcak yüzün sıcaklığındayken ölçülür. Artış `qmax`'tan bulunur ve veri sayfasının iki sütununda da aynı çıkar (25 °C'de %0,45/K, 50 °C'de %0,48/K). Dört değer tam tutar.

## Sınırlar

- 250 °C ve yayılma payları kabuldür. Yolun ısınma süresi tek noktayla izlenir.
- Bakırın sıcaklıkla artan direnci bobinde yoktur.
- Bobinin endüktansı doymada düşmez.
- Peltier'in veri sayfasındaki eğriler kendi anma değerleriyle tam örtüşmez: 6 A eğrisi modelin %13 üstünde gerilim gösterir. Model anma değerlerini tutar.

## Doğrulama

`PassiveLimitTests`: yolun sıcaklığı 400 parçaya bölünmüş şeritle, veri sayfası güçleriyle ve ısınma değerleriyle karşılaştırılır; yanan yarı, orta uç, onarım; bobinin ısınması ve yanması; her MOSFET'in akımı; Peltier'in dört değeri. `DeclaredValuesTests`: kütüphanedeki her değer bir şeyi değiştirir.
