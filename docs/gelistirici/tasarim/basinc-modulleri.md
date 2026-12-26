# Basınç modülleri

26.12.2026

## Bugün

- BMP280 ölçümü anında bitirir. Gerçeği 5,5 … 43 ms sürer: beklemeden okuyan bir program burada çalışır, kartta bir önceki değeri okur.
- Süzgeci, bekleme süreleri ve durum biti yoktur; gürültü tablosu veri sayfasının çözünürlük sütunudur.
- Aynı yonganın ikinci, süreli bir modeli kütüphanede durur; hiçbir yere bağlı değildir.
- Su altında havayı okur: MS5611 ve MS5837 suyu da okur.
- BMP280, MS5611, MS5837 ve ADXL375 `sensor.list`'te, kayıtta ve ROS'ta yoktur.

## Veri sayfası

Bosch BST-BMP280-DS001, 1.14:

| Örnekleme (basınç / sıcaklık) | Ölçüm (ms, tipik) | Gürültü, süzgeçsiz (Pa) |
|---|---|---|
| ×1 / ×1 | 5,5 | 3,3 |
| ×2 / ×1 | 7,5 | 2,6 |
| ×4 / ×1 | 11,5 | 2,1 |
| ×8 / ×1 | 19,5 | 1,6 |
| ×16 / ×2 | 37,5 | 1,3 |

Süzgecin bir basamağın dörtte üçüne ulaşması: kapalıyken 1, 2'de 2, 4'te 5, 8'de 11, 16'da 22 ölçüm.

## Karar

1. **Tek BMP280 modeli.** Ölçüm koşunun saatiyle sürer. Zorla kipi bir kez ölçer ve uyur; olağan kip bekleme süresinden sonra yeniden ölçer.
2. **Üç basınç yongası tek yoldan sürülür** (`IPressureChip`): çevresindeki basınç ve sıcaklık, dönüşüm biterken bakılır. Hava, su altı ve nesnenin sıcaklığı üçünde aynıdır.
3. **Gürültü Tablo 8'in ilk sütunudur**, çözünürlük basamağının payı düşülerek. Öteki sütunlar süzgecin denkleminden çıkar.
4. **Bir okuma tek ölçümündür**: okuma sürerken biten ölçüm, STOP'ta ya da CSB kalkınca yazmaçlara geçer.
5. **Ölçüm sürerken gelen kip komutu** ölçüm bitince uygulanır. Ölçülmeyen değer 0x80000 okunur. Besleme kesilince her şey silinir.
6. **`sensor.list`'e girerler**: `pressure` (`pressure_pa`, `temperature_c`) ve `accelerometer` (`linear_acceleration`). Değer, yonganın son bitmiş ölçümünden bir programın hesaplayacağıdır; okumak hiçbir şeyi değiştirmez.
7. **Kayıtta** `sense/<nesne>/pressure` ve `temp` kanalları, **ROS'ta** `sensor_msgs/FluidPressure` ve `sensor_msgs/Imu`.

## Sınırlar

- BMP280'in ±1 hPa'lık sabit sapması, yıllık kayması ve üç telli SPI'ı modellenmez. Süreler tipik değerlerdir.
- Kartın programı ölçüm istemedikçe modülün değeri yoktur (`valid: false`).
- Özel bir kartın üstündeki yonga, dünyada `sensor.list`'e girmez; kartın programı onu okur.

## Doğrulama

`BarometerTests`: Tablo 6, 8, 13 ve 14; yarıda okuma; geciken komut; üç koşucuda bir çizimin hesapladığı ile `sensor.read`; su altı; geri alınan koşu; besleme kesilmesi; kayıt.
