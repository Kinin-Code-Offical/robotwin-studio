# Selenoid valflerin bobini

27.12.2026

## Bugün

- Selenoid valfin, pnömatik ve hidrolik silindirin valf bobini düz bir dirençtir. Transistör diyotsuz anahtarladığında gerilim sıçraması olmaz.
- Valf, bobininin gerilimine bakar: %70'in üstünde çeker, %30'un (silindirlerde %40'ın) altında bırakır. Bobinin akımı gecikmediği için valf de gecikmez, ısınan bobin de zayıf çekmez.
- Silindirlerin valf bobini ısınmaz ve hiçbir gerilimde yanmaz.
- Yanan bir bobin direnç gibi anlatılır: "daha güçlü direnç kullanın".

## Kaynaklar

- **IEC 60947-5-1, DC-13 sınıfı** (doğru akımlı elektromıknatıslar): akım, son değerinin %95'ine 6·P ms'de varır (P watt; 50 W'a kadar). Standart bunu doğru akımlı mıknatısların çoğunu temsil eden deneysel bir bağıntı olarak verir.
- **Valf üreticilerinin güvencesi:** anma geriliminin ±%10'u, sürekli çalışmada.

## Karar

1. **Bobin bir sargıdır** (`ValveCoil`): %95 üç zaman sabitidir, yani τ = 2 ms/W ve L = τ·R. 12 V 3 W'lık valfte 6 ms ve 0,29 H, 24 V 1 W'lık silindir valfinde 2 ms ve 1,15 H. Valfin kendi değeri biliniyorsa `inductance` ile verilir.
2. **Valf akımla çeker ve bırakır.** Çekme anma akımının %65'indedir: bobini ısınmış valf, 50 °C odada geriliminin %90'ında anma akımının %67'sini çeker ve üretici orada açılmasını ister. Bırakma %30'dadır.
3. **Üç parça aynı sınıfı kullanır.** Silindirlerin bobini de ısınır, 180 °C'de yanar. 12 V'luk bobin 24 V'ta 170 °C'ye çıkar, 36 V'ta yanar.
4. **Arıza tespiti silindir valflerinin de diyodunu arar** (`NO_FLYBACK`).
5. **Gerilim için sarılmış bobin gerilimiyle yargılanır** (`RatedVoltage`; valfler ve tutucu elektromıknatıs): anma geriliminin %110'unu aşınca söylenir. Yanan bobin bobin diye anlatılır.

## Sınırlar

- Sürgünün ya da pistonun yolda geçen süresi yoktur; akımın gecikmesi vardır.
- Sürgü yerine oturunca endüktansın artması yoktur.
- %30'luk bırakma eşiğinin kaynağı yoktur.

## Doğrulama

`ValveCoilTests`: akımın standarttaki süresi beş bobinde; dünyada açılma ve kapanma süresi, diyotla ve diyotsuz; sıcak odada %90 gerilim; transistörün gördüğü gerilim; silindir valfinde diyot uyarısı.
