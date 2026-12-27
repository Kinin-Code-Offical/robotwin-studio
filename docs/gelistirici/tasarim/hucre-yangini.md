# Alev alan hücrenin ısısı

*27.12.2026 · [hucre-yangini]*

## Bugün

- Bir lityum hücre 130 °C'yi geçince olay "termal kaçak, hücre alev aldı" der ve hücre açık devre olur. Isısı ise orada biter: alev alan hücre o andan sonra yalnız soğur, yanındaki hücre hiç ısınmaz.
- LiFePO4 hücre de 130 °C'de alev alır. Gerçekte almaz.
- Devre taslağındaki pil, dünyadaki aynı pilin yaklaşık iki katı ısı tutar (3 Ah'lik 18650'de 81 ve 47 J/K), bu yüzden daha yavaş ısınır.

## Kaynaklar

- NASA'nın paylı kalorimetresi (Walker ve ark., 2017–2019), dolu 18650'ler: verdikleri toplam ısı 49,7 kJ (HG2, 10,8 Wh), 59,7 kJ (30Q, 10,8 Wh), 63,4 kJ (3,35 Ah), 73,8 kJ (MJ1, 3,43 Ah); tuttukları elektrik enerjisinin 1,28–1,63 katı. Bunun %20–30'u hücrenin gövdesinden, kalanı gazla ve atılan parçalarla çıkar.
- Sandia (2020): kaçağın ısısı saklanan enerjiyle orantılıdır; hücrenin boyu ve doluluğu değişince de öyle kalır.
- Finegan ve ark. (2018): kaçak bir 18650'yi iki saniyeden kısa sürede baştan başa geçer.
- KIT (Batteries 2017, 3, 14): kalorimetrede NMC hücre 731 °C'ye, LMO 581 °C'ye, LiFePO4 yalnız 259 °C'ye çıkar; LiFePO4'ün hızı dakikada 3 °C'yi geçmez. Aynı yazının aktardığı başlangıç sıcaklıkları: LiFePO4 195 °C, NMC 170 °C, LCO/NMC 150 °C.

## Karar

1. Kaçağa giren lityum iyon hücre, o an tuttuğu elektrik enerjisinin 1,45 katını verir. Dörtte biri kendi gövdesini ısıtır (zaman sabiti 0,7 s: iki saniyede %94'ü), kalanı gazla ve alevle odaya gider.
2. Isı hücrenin gövdesindedir; komşusuna var olan yollardan geçer: birleşim, temas, ışınım, hava. Komşu 130 °C'yi geçerse o da alev alır.
3. LiFePO4 195 °C'de bozulur, alev almaz: tuttuğunun %15'i kadar ısıyı on dakikalık bir zaman sabitiyle verir. Olayı "aşırı ısındı ve sızdırdı"dır.
4. Enerji defterinde hücrenin kalan enerjisi odaya gider ("yanan hücre"), gövdesinde kalan ısı odadan gelir ("hücre yangını"): tepkimelerin ısısı pilin elektrik enerjisinden fazladır ve kimyasal hesapta tutulmaz.
5. Pilin ısı sığası, devre taslağında da dünyada da ağırlığından gelir (1 J/g·K). Ağırlığı verilmeyen pilde kimyasının amper saat başına ağırlığı kullanılır.

## Sınırlar

- Gazla ve alevle çıkan dörtte üç, önündeki parçaları ısıtmaz; hücrenin ağırlığı da azalmaz.
- Paket tek gövdedir: hücreleri birlikte alev alır.
- Ayırıcının eridiği 130 °C, NMC ve LCO hücrelerin ölçülen 150–170 °C'lik başlangıcından düşüktür: model erken bozulur.
- Lityum düğme pil için ölçüm bulunmadı; lityum iyon gibi davranır.

## Doğrulama

- 3 Ah'lik dolu hücrenin gövdesi 0,25 × 1,45 × E / C kadar ısınır (%3 içinde) ve 400 °C'yi geçer; yarı dolusu yarısı kadar.
- LiFePO4 170 °C'lik odada bozulmaz, 200 °C'likte bozulur ve 259 °C'nin altında kalır.
- Dört hazır pil, aynı akımda taslakta ve dünyada aynı kadar ısınır (%7 içinde).
- Dünyada kısa devre edilen hücre alev alır, ona yapıştırılmış hücreyi ısıtır, uzaktakini ısıtmaz; hesaplar kapanır.
