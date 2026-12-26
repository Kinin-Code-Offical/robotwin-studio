# Modüllerin kesme uçları

26.12.2026

## Bugün

- MCP2515'in INT'i, GY-521'in INT'i, GY-271'in DRDY'si ve ADXL375'in INT1'i hiçbir şey sürmez. `attachInterrupt` ile mesaj ya da ölçüm bekleyen çizim sonsuza dek bekler.
- GY-521'in AD0'ı parçada yoktur; aynı I²C hattına ikinci GY-521 takılamaz.
- Pusula her okumada yeni bir ölçüm verir, ölçüm süresi ve hızı yoktur. ADXL375 seyrek bakılınca örnek hızını kaybeder: 800 Hz'te saniyede 500 örnek.

## Veri sayfaları

| Yonga | Ne zaman | Çıkış |
|---|---|---|
| MCP2515 (DS20001801J) | Etkin bir bayrak (`CANINTE` ve `CANINTF`) bekledikçe alçak | En çok 0,6 V, 1,6 mA'de |
| MPU-6050 (PS-MPU-6000A, RM-MPU-6000A) | Her örnekte: jiroskopun 8 kHz ya da 1 kHz'i / (1 + `SMPLRT_DIV`). 50 µs'lik darbe ya da okunana kadar | 0,1 V, 0,3 mA'de; etkin yüksek ya da alçak, itme-çekme ya da açık savak (`INT_PIN_CFG`) |
| HMC5883L | Ölçüm yazılınca 250 µs alçak. Tek ölçüm 6 ms; sürekli kipte ilki 2/f sonra | Verilmemiş |
| ADXL375 (ADXL345 ailesi) | `INT_SOURCE` ve `INT_ENABLE` ve değil `INT_MAP`; veri hazır biti veri okununca söner | Akımsız 0,15 ve 0,85 × besleme |

## Karar

1. **Çıkış devrede gerçek bir uçtur**: modülün beslemesinden yüksek, toprağından alçak sürer; direnci veri sayfasındaki gerilim bölü akımdır. Kaynağı olmayan ikisinde 330 Ω alınır.
2. **Uca bir şey bağlı değilse çıkış kurulmaz**: bugünkü devreler aynı hızda ve aynı sonuçla koşar.
3. **Kenar kendi anında gelir**: yonga dilimin sonuna kadar ne zaman değişeceğini söyler, devre orada adım bitirir. Bakma aralığı kenarların sayısını ve anını değiştirmez.
4. **Kart kendi yaptığını hemen duyar**: çizim mesajı okuyup CS'i kaldırınca INT yükselir ve bir sonraki `digitalRead` bunu görür. Yoksa `while (!digitalRead(INT)) oku();` her mesajdan sonra boşuna okur.
5. **Hızlı ESP32'de de öyledir**: çizim ayrı süreçte koşar; kesme ucuna bağlı bir pini okumadan önce kuyruğunu verir.
6. **AD0 bağlıysa adresin son bitini düzeyi verir**: 0x68 ya da 0x69. Bağlı değilse modülün 4,7 kΩ'u alçakta tutar.
7. **Beslemesiz modül ucu bırakır.**
8. **Üç yerde aynıdır**: masada, araçta ve dünyada.

## Sınırlar

- MPU-6050'nin hareket algılama, FIFO ve DMP kesmeleri, ADXL375'in darbe ve etkinlik kesmeleri yoktur.
- HMC5883L'nin LOCK biti yoktur.
- ESP32, Pico ve STM32'de kesme bir sonraki 1 ms'lik dilimde işler; 1 ms'de ikiden çok CAN mesajı gelirse MCP2515'in iki tamponu taşar.
- GY-521'in XDA, XCL ve MCP2515'in RX0BF, RX1BF, TXnRTS uçları yoktur.
- AD0'a 5 V verilince yonga zarar görmez.

## Doğrulama

`InterruptPinTests`: iki kart arasında 3 ms'de bir giden CAN mesajının her biri bir kez okunur (Uno, ESP32, Pico; kesmeyle ve yoklamayla); çerçevenin bittiği an ile INT'in düştüğü an aynı; bir saniyedeki kesme sayısı kurulan hız (100, 100, 75 Hz); açık savak ve okunana kadar tutma; AD0; beslemesiz modül; geri alınan koşu; dünya.
