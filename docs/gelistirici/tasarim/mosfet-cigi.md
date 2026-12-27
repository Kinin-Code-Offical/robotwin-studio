# MOSFET'in çığ kırılması

27.12.2026

## Bugün

- Drain-source gerilimi anma değerinin 1,2 katını geçen her MOSFET o anda kısa devre olur. 12 V 3 W'lık bir valfi diyotsuz anahtarlayan IRLZ44N bu yüzden ilk kapanışta yanar; bobinde yalnız 9 mJ vardır.
- Üreticiler bu enerjiye izin verir: veri sayfasında tek darbelik çığ enerjisi (E_AS) yazar.

## Veri sayfaları

| Parça | V(BR)DSS | E_AS | Deneyi | Kırılma geriliminin artışı |
| --- | --- | --- | --- | --- |
| IRLZ44N | 55 V | 210 mJ | 470 µH, 25 A | |
| IRFZ44N | 55 V | 150 mJ (tipik yanma 530 mJ) | 0,48 mH, 25 A | 0,058 V/K |
| IRF540N | 100 V | 185 mJ (tipik yanma 700 mJ) | 1,5 mH, 16 A | |
| IRF9540N | 100 V | 430 mJ | 7,1 mH, 11 A | 0,11 V/K |

Vishay AN-1005: E_AS, kristali 25 °C'den en yüksek sıcaklığına çıkaran enerjidir; kırılma gerilimi anma değerinin yaklaşık 1,3 katı alınır. Değeri yazılmayan parça çığa sokulmaz.

## Karar

1. **Çığ değeri olan MOSFET gerilimi tutar.** Gövde diyodu soğukken anma geriliminin 1,15 katında kırılır, kelvin başına %0,11 artar: 175 °C'de 1,34 katı.
2. **Enerji kristale gider.** Kristal E_AS'ta 150 K ısınır, ısısını 2 ms'lik zaman sabitiyle gövdeye verir. Gövdenin ısısı bugünkü ısı ağındadır.
3. **Yanma tipik değerdedir:** 25 °C'den başlayan bir darbede E_AS'ın 3,5 katı. Anma değerini geçen darbeyi arıza tespiti söyler.
4. **Değeri yazılmayan parça** (2N7000, BS170, AO3400, AO3401) bugünkü gibi 1,2 katında yanar.
5. Yeni ayar `eas` (J). SPICE çıktısında gövde diyodu `BV` ile yazılır.

## Sınırlar

- Çığ akımının üst sınırı (I_AR) ayrıca aranmaz.
- Uzun darbede ısı tabanın içine yayılır, gerçek parça daha çok enerjiye dayanır; model temkinlidir.
- İki kutuplu transistörde çığ yoktur.

## Doğrulama

`MosfetAvalancheTests`: veri sayfasının dört deneyi, iki katı akımda yanma, tutulan gerilim, diyotsuz valfi süren üç parça.
