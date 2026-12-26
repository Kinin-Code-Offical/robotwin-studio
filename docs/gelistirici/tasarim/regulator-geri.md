# Regülatörün geri yolu

26.12.2026

## Bugün

- Bir regülatörün çıkışı girişinden yüksekse modelde hiç akım geçmez.
- USB'den beslenen Uno'nun VIN pini bu yüzden 0 V görünür. Gerçek kartta 4 V'un üstündedir ve oraya bağlı bir yük USB'den beslenir.
- 5V pinine 12 V verilen Uno'da VIN boş kalır, seçici USB'yi ayırmaz ve USB portuna amperler akar.

## Veri sayfaları

- NCP1117 (Uno'nun 5 V regülatörü): çıkıştan girişe düşük dirençli bir iç diyot yolu vardır, 15 A darbeye dayanır.
- LM1117 (Nano'nunki): çıkışla giriş arasındaki iç diyot mikrosaniyelerle 10–20 A taşır.
- LP2985 (Uno'nun 3,3 V regülatörü): çıkış girişten yüksekse akım geçiş transistörünün gövde diyodundan geri akar.
- 78xx ailesinin sayfasında böyle bir yol yoktur; bu durum için dışarıdan diyot önerilir.

## Karar

1. **`LinearRegulator.PassesBack`** açıksa çıkıştan girişe bir diyot vardır: 0,7 V, 0,1 Ω (`BodyDiode`).
2. **Diyot her çözüm turunda yeniden değerlendirilir.** Bir adım geç kalsaydı VIN'e pil takıldığı anda onlarca amper ters yönde akardı.
3. **Regülatör aşırı ısınıp kapandığında** diyot yerindedir; bozuk regülatörde yoktur.
4. **Diyotta kalan güç** regülatörü ısıtır. Isıl koruma bu akımı kesemez: 250 °C'de yanar (`regulator_burnt`).
5. **Açık olduğu yerler**: Uno, Nano (5 V), ESP32, Nucleo ve Blue Pill kartlarının regülatörleri; kitaplıkta AMS1117, LD1117 ve MCP1700. 78xx'lerde kapalıdır.
6. **Kitaplık**: regülatörün `backdiode` parametresi.
7. **SPICE dışa aktarımı** aynı yolu yazar.

## Sınırlar

- 0,7 V ve 0,1 Ω hiçbir regülatörün sayfasında yoktur; bir silisyum jonksiyonunun onda birkaç amperdeki değeridir.
- Sayfalardaki 10–20 A'lik darbe sınırı ayrıca izlenmez; yalnız ısı yakar. 250 °C kabuldür.
- L298 modülünün 78M05'i, hız kontrol cihazlarının beslemesi ve Nano'nun 3V3 kaynağı geri iletmez sayılır.

## Doğrulama

- `RegulatorBackPathTests`: USB'deki Uno'nun VIN'i boşta ve 100 Ω yükle; üç regülatör arkadan beslenince; VIN'e 12 V verildiği anda 5 V hattı, 1 ms ve 10 µs adımla; ters bağlanan regülatörün yanması.
- `UsbSupplyPathTests`: 5V pinine 12 V verilince USB'ye akım gitmez.
- `ToldPowerTests`: diyodun aldığı güç ısıya eşittir.
