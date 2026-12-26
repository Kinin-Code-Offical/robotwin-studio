# Pin koruması

26.12.2026

## Bugün

- Kartın pini her gerilimi alır. ESP32'nin girişine verilen 12 V temiz bir “yüksek” olarak okunur; arıza tespiti bir şey demez.
- Kapalı bir karta giden sinyal kartı beslemez. Gerçekte Arduino, açık kalan sinyal hattından yarı yarıya çalışır.

## Veri sayfaları

- ATmega328P: pinden VCC'ye ve toprağa koruma diyodu vardır. Sınır −0,5 V ile VCC + 0,5 V arasıdır. Yeni AVR'lerin sayfaları 5 V'ta 1 mA'e izin verir.
- RP2040: sınır IOVDD + 0,5 V. GP26–29'da IOVDD'ye giden diyot vardır; ötekiler “fault tolerant” ayaktır, çip kapalıyken akım çekmez.
- STM32F103: “FT” yazan ayaklar 5,5 V'a kadar çalışır, mutlak sınırları VDD + 4 V'tur. PA0–PA7, PB0, PB1, PB5 ve PC13–PC15 FT değildir: VDD'yi aşan gerilim içlerinden VDD'ye akım geçirir, sınır 5 mA.
- ESP32: sınır VDD + 0,3 V. VDD'ye giden bir diyottan söz edilmez.
- BC417 (HC-05'in çipi): sınır VDD + 0,4 V, yani 3,7 V.

## Karar

1. **Koruma pinin kendi parçasıdır** (`PinProtection`, `DigitalPin.Protection`); kartın tanımı hangi pinin nasıl olduğunu söyler.
2. **Her pin toprağın 0,6 V altında iletir.** Beslemeye diyodu olan pin beslemesinin 0,6 V üstünde de iletir; akım beslemeye gider ve kapalı kartı besler.
3. **Diyodu olmayan pin** akım geçirmez, 6 V'ta (FT ayakta 7,3 V'ta) toprağa doğru iletmeye başlar.
4. **İletim bir anahtar gibi açılır**: çözücü yalnız o anda bir kez yeniden başlar, sınırların içindeki pin bir şeye mal olmaz.
5. **Pini ısı yakar**, sürücüsünü yakan kural: anma akımının 2,5 katının ısısı 10 ms sürerse. 12 V doğrudan verilen pin yanar, 10 kΩ üzerinden verilen yanmaz.
6. **Arıza tespiti** toplam 20 ms'yi aşan aşmayı söyler: diyotlu pinde akıma, diyotsuz pinde gerilime bakar. Yükselen besleme sayılmaz; 1 MΩ üzerinden şebekeyi izleyen devre uyarı almaz.

## Sınırlar

- Diyodun direnci (20 Ω) ve ESP32 ile RP2040'ın, BC417'nin 6 V'u veri sayfalarında yoktur; bu boydaki korumaların alışılmış değerleridir.
- Kartların dışındaki parçalardan yalnız HC-05 ve HC-06'nın pinleri denetlenir; öteki modüllerin ve 74HC kapıların girişleri korumasızdır.
- FT ayak analog girişken 5 V'a dayanıklı değildir; bu ayrım yapılmaz.
- Çipin kendini kilitlemesi (latch-up) yoktur.

## Doğrulama

`PinProtectionTests`: on dört durum elle hesapla (akım, gerilim, ısı, beslemeye giden pay), kapalı kartın beslenmesi, yanma ve kesilen sinüs. `DiagnosticsTests`: ESP32'ye verilen 5 V.
