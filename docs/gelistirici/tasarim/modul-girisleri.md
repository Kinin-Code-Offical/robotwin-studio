# Modüllerin girişleri

27.12.2026

## Bugün

- Kartların pinleri veri sayfalarındaki sınırlarla korunur; modüllerin ve lojik kapıların bacakları korunmaz. 38 parçanın her bacağına 12 V verildiğinde kapılar, ADC, CAN modülü, LED şeridi ve motor sürücülerinin girişleri hiçbir şey olmamış gibi çalışır, arıza tespiti susar.
- 5 V ile beslenen bir GY-521, veri yolunu 5 V'a çeker. Onu ESP32'ye bağlayan, olmayan bir hatanın uyarısını alır: "IO22 pini 4,7 V oldu". Gerçek modülün çekme dirençleri kendi 3,3 V'una bağlıdır.
- GY-BMP280 "3–6 V, içinde regülatör var" sayılır. Altı bacaklı modülde regülatör yoktur: 5 V doğrudan sensöre gider.

## Veri sayfaları

| Yonga | Bacağın mutlak sınırı | Akım |
| --- | --- | --- |
| SN74HC | akımla verilir | 20 mA |
| PCF8574 (LCD arkalığı) | VDD + 0,5 V | 20 mA |
| MCP3008 | VDD + 0,6 V | – |
| MCP2515 | VDD + 1,0 V | – |
| SN65HVD230 (D, R) | VCC + 0,5 V | – |
| WS2812B | VDD + 0,5 V | – |
| MPU-6050 | VDD + 0,5 V | – |
| BMP280 | VDDIO + 0,3 V | – |
| TL072 | iki beslemeye diyot, 0,5 V | 10 mA |
| MCP6002 | VDD + 1,0 V | 2 mA |
| LM358, LM324 | 32 V, beslemesinden bağımsız | – |
| L298, DRV8833, DRV8825 | 7 V | – |
| TB6612 | 6 V | – |
| A4988 | 5,5 V | – |

BMP280'in beslemesi 1,71–3,6 V, mutlak sınırı 4,25 V'tur.

## Karar

1. **Koruma tek bir sınıftır** (`PinGuard`): kart pini (`DigitalPin`) de modül bacağı (`InputPad`) da onu taşır. İletim, süre sayımı ve ısı aynı koddur.
2. **Bacaklar bir tablodadır** (`InputJunctions`); derleyici, yalnız bir şeye bağlı olan bacağa koyar. Modülün o bacakta dijital pini varsa (INT) koruma onundur.
3. **Sayfa akım vermiyorsa 1 mA sayılır:** diyot o akımda bacağı zaten sayfanın gerilim sınırına getirir. Ortak veri yolunda başka bir modülün 4,7 kΩ ile 5 V'a çekmesi bunun altındadır ve uyarı almaz.
4. **Beslemeye diyodu olmayan bacak** sınırının 1 V üstünde toprağa iletir.
5. **Yanan bacak yongayı götürür:** modül veri yolunda susar, kapının çıkışı boşta kalır. Kartta yalnız o pin yanar.
6. **GY-521'in yongası ve çekme dirençleri kendi 3,3 V hattındadır** (`SignalLines.Regulated`); INT ucunun regülatörü de odur.

## Sınırlar

- Denetlenmeyen bacaklar: sayfası giriş sınırı vermeyen (HMC5883L, MS5611), okunamayan (TMC2209, NE5532) ya da kartının şeması bulunamayan (OLED, GPS, ADXL375) modüller ile LM741. GY-271'in kartında seviye dönüştürücü vardır, sınır onundur.
- Şemadan yapılmış bir modülün (blok) içindeki yongalar denetlenmez; besleme diyotları da orada yoktur.
- CANH ve CANL hatlarının sınırı (SN65HVD230'da −4…16 V) denetlenmez.
- "Sınırın 1 V üstünde iletir" veri sayfalarında yoktur.

## Doğrulama

`ModuleInputTests`: tablodaki her bacak beslemesinin içinde, seri dirençle sayfanın akımının yarısında ve iki katında, doğrudan sınırının 7 V üstünde; elle hesaplanan akımlar; ortak veri yolu; dünya ve çıplak devre aynı sonucu verir. `ModuleRailTests`: modüllerin veri yolu gerilimi.
