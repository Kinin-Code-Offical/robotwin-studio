# Modüllerin en yüksek beslemesi

26.12.2026

## Bugün

- Kartların çipi, regülatörler ve motor sürücüleri fazla gerilimde yanar. Öteki yongalar yanmaz: 74HC00'a, MCP6002'ye, MCP3008'e 80 V verildiğinde de çalışırlar.
- Çalışma aralığı bilinen modüllerde `SUPPLY_HIGH` bulgusu çıkar; op-amp, kapı, ADC ve CAN modülünde hiçbir şey söylenmez.

## Veri sayfaları

Besleme ile toprak arasındaki mutlak en yüksek gerilim:

| Yonga | Sınır |
|---|---|
| LM358, LM324 | 32 V |
| LM741, NE5532 | ±22 V (44 V) |
| TL072 | 36 V |
| MCP6002, MCP3008, 74HC, TMP36, PCF8574 | 7 V |
| L298'in mantık beslemesi (VSS) | 7 V |
| TJA1050, SN65HVD230, TSOP382xx, TB6612FNG'nin VCC'si | 6 V |
| A4988'in VDD'si | 5,5 V |
| WS2812B | 5,3 V |
| LM35 | 35 V |

## Karar

1. **Sınırı alt katman diyodu bilir** (`SubstrateDiode.MaxSupply`): beslemesinde yonga olan her parçada zaten vardır.
2. **Kural kartların çipiyle aynıdır**: sınırın 1,15 katı 1 ms sürerse yonga delinir, beslemesi arasında 10 Ω kalır (`chip_overvoltage`).
3. **Yanan parça ölüdür**, ters beslemede olduğu gibi: çıkışı yoktur, algılayıcısı okunmaz, onarılana kadar çalışmaz.
4. **Sınır aşılınca arıza tespiti söyler** (`OVER_RATING`). Çalışma aralığı ayrıca izlenen parçada bunu `SUPPLY_HIGH` söyler, ikincisi verilmez.
5. **Beslemesi regülatörden geçen modül yargılanmaz**: GY-521, OLED, GPS, GY-63 gibi kartlarda hangi regülatörün takılı olduğu hiçbir sayfada yazmaz.

## Sınırlar

- 1,15 kat, 1 ms ve kalan 10 Ω kabuldür.
- Sınırın az üstünde kalan yonga yıpranmaz.
- Servo, HC-SR04 ve LiDAR'larda mutlak sınır veren bir sayfa bulunamadı; onlar yanmaz, `SUPPLY_HIGH` ile söylenir.

## Doğrulama

`ChipSupplyTests`: sınırı bilinen her yonga sınırında çalışır, 1,3 katında yanar, onarılınca çalışır; kısa darbe; bulgular.
