# Motorun ısısı devrede de dünyadaki gibi

27.12.2026

## Bugün

Dünya bir motoru sargı, kutu ve (sarı motorda) plastik dişli kutusu olarak ayırır; ağırlıkları ve yüzeyi modelinden gelir. Devre sayfasında ve araçta ise verisi olmayan her motor aynıdır: 20 J/K ve 15 K/W, 3 g'lık motorda da 93 g'lıkta da. Mili tutulmuş motorlar anma geriliminde, 25 °C odada:

| Motor | Devrede, bugün | Devrede, yeni | Dünyada (kalın kablo) |
|---|---|---|---|
| Sarı TT, 6 V | 100 s sonra 80 °C, yanmaz | 81 s'de yanar | 82 s'de yanar |
| N20, 6 V, 100 s | 40 °C | 98 °C | 99 °C |
| 25GA-370, 6 V, 100 s | 94 °C | 73 °C | 73 °C |
| JGA25-370, 12 V, 100 s | 128 °C | 97 °C | 98 °C |
| 130, 3 V, 100 s | 65 °C | 107 °C | 110 °C |
| 8520 çekirdeksiz, 3,7 V | 5,8 s'de yanar | 10,5 s'de yanar | 9,4 s'de yanar |
| 0720 çekirdeksiz, 3,7 V | 12,4 s'de yanar | 23,1 s'de yanar | 23,0 s'de yanar |

- Tezgâhın 15 K/W'ı dünyaya da sızar: dünya, verisi olmayan motorun en az o kadar soğuduğunu varsayar. N20'nin kutusu 100 s sonra 52 °C yerine 43 °C'dir.
- Dişlisiz 130 motor dünyada, ağırlığının yarısı plastik dişli kutusuymuş gibi ısınır.
- Motorun `cth` parametresini (J/K) yalnız devre okur.

## Karar

1. **Motorun yapısı tek yerdedir** (`Design/MotorHeat.cs`): sargının payı, sargıdan kutuya geçen ısı, dişli kutusunun payı. Dünya da devre de oradan okur.
2. **Devredeki motor dünyadaki ağırlığını ve yüzeyini alır.** Yüzeyi, oda üstü 50 K'de durgun havanın ve ışınımın götürdüğü kadar atar; dünyanın aynı bağıntısı.
3. **Plastik dişli kutusu üçüncü düğümdür.** Isısı kutudan yalnız mandallarından geçer. Dişli kaybı orada doğar.
4. **Dişlisi olmayan, çekirdekli motor çıplak bir çelik kutudur.** Sarı motorun içindeki 130 ile aynı bakırı taşır.
5. **Pervaneli motorun dönen çanı kendini üfler**, devrede de. Hız arttıkça soğuma hızın 0,6. kuvvetiyle artar.
6. **`rth` ve `cth` verilirse ikisi de iki yerde geçerlidir.** Kaynağı olmayan dört hazır `cth` değeri kalkar; ağırlık onların yerini tutar.

## Sınırlar

- Devrede motorun çevresindeki hava durgundur, motor hiçbir yere vidalı değildir. Dünyada bağlandığı parça ve rüzgâr da sayılır.
- Yüzeyin attığı ısı 50 K'lik fark için bir kez hesaplanır, sıcaklıkla değişmez.
- Sargı payları yapı türüne göre tahmindir; belirli bir motorun ölçümü değildir.
- İnce kablodaki gerilim düşümü yalnız dünyada vardır.

## Doğrulama

`MotorHeatTests`: 13 durumda (tutulu ve serbest, enkoderli ve pervaneli motorlar dahil) sargının ısınması devrede ve dünyada %8, kutununki %12 içinde aynıdır. Yanan üç motorun süreleri %15 içinde tutar. `rth` ve `cth` iki yerde de sonucu değiştirir. Uzun süre tutulan motor, dirençlerinin elle verdiği sıcaklıkta durur (%0,5).
