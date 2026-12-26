# Dönüştürücünün güç tasarrufu kipi

26.12.2026

## Bugün

Senkron düşürücü, çıkışı ayarının üstünde tutulursa akımı çıkıştan girişe geri verir. Pico'nun 3V3 pinine 5 V verilince kartın dönüştürücüsü VSYS'yi 20 V'a kadar yükseltir ve kendi yanar.

## Veri sayfaları

- Pico'nun dönüştürücüsünün PS ucu GP23'e bağlıdır ve açılışta düşüktür: güç tasarrufu (PFM) kipi. Yüksekse sürekli PWM kipindedir.
- Güç tasarrufu kipinde alt anahtar, bobinin akımı sıfıra inince kapanır.

## Karar

1. **`SwitchingRegulator.PowerSave`**: senkron bir dönüştürücü bu kipte çıkıştan akım almaz. Kayıpları senkron olarak kalır.
2. **Pico'nun dönüştürücüsü bu kiptedir.**
3. Sürekli PWM kipi değişmez: akımı geri verir.

## Sınırlar

- GP23 modelde pin değildir, program kipi değiştiremez.
- PFM'nin az yükteki dalgalılığı ve verimi ayrıca modellenmez.

## Doğrulama

`SwitchingRegulatorTests`: çıkışı yüksek tutulan dönüştürücü iki kipte; 3V3 pininden 5 V verilen Pico.
