# ESP32'nin iki çalışma modu

Aynı ESP32 çizimi iki yolla çalışır: bugünkü **hızlı simülasyon** ve gerçek karta yüklenebilen **donanım uyumlu derleme**. İkincisinin simülasyonda da çalışması için gerçek Xtensa komutlarını yürüten kendi emülatörümüz gerekir; araç zincirini değiştirmek tek başına donanım emülasyonu getirmez. Bu sayfa planı, bugünkü altyapıyla bağlantısını ve aşamaları anlatır. İşin takibi [yol haritasında](YOL_HARITASI.md).

## Bugün nasıl çalışıyor

| Konu | Bugünkü durum |
| --- | --- |
| Derleme | `.ino`, `ArduinoSketchPreprocessor` ile C++'a çevrilir; MSVC (`cl.exe /LD`) onu `rw_esp32hal.lib`'e karşı bir Windows x64 DLL'i yapar (`CoreSim/.../Firmware/Esp32/Esp32SketchCompiler.cs`); Linux'ta g++ (`g++-multilib`) çizimi, HAL'i ve süreci tek bir 32 bit statik programa bağlar (`Esp32SketchCompiler.Gcc.cs`, [tasarım](tasarim/esp32-linux.md)). HAL kaynakları `CoreSim/native/esp32hal/` içindedir, kütüphane karma ile önbelleğe alınır. |
| Yükleme | DLL kendi sürecinde, `rw_sketch_host.exe` içinde çalışır (`CoreSim/native/esp32hal/host/`, HAL ile birlikte derlenip önbelleğe alınır); bu süreç bir iş nesnesinin içinde AppContainer'dadır: ağ yok, kullanıcının dosyaları yok, 1 GB bellek sınırı, alt süreç yok, uygulamayla birlikte kapanır. Host ile uygulama tek bir paylaşılan bölümü kullanır: çizimin yazmaları zamanıyla sıraya girer, pin okumaları her dilimden önce alınan anlık görüntüden gelir, I2C baytları ve radyo / SPI istekleri uygulamanın yanıtını bekler (`Esp32SketchProcess.cs`); host'un yazdığı her şey kullanılmadan önce denetlenir. Sürecini sonlandıran çizim yalnızca kendi kartını yeniden başlatır. Host yoksa (eski bir derleme) DLL aynı süreçte `LoadLibraryW` ile açılır (`Esp32Native.cs`). Windows'ta çizimin görevleri orada tek iş parçacığının lifleridir ve hepsinin beklediği dilimler çalıştırılmaz ([tasarım](tasarim/cizim-seridi.md)). Sözleşme: `rw_init`, `rw_run_until`, `rw_pin_changed`, `rw_serial_rx` …, ABI sürüm 2 (`rw_host_api.h`). |
| Kapsam | GPIO, kesmeler, ADC/DAC/dokunma, LEDC/analogWrite/tone, zamanlayıcılar, Serial 0–2, Wire 0–1, SPI, Wi-Fi (TCP/UDP/sunucu), BLE, Bluepad32, FreeRTOS (görev, kuyruk, semafor, bildirim, yazılım zamanlayıcısı, olay grubu, akış ve ileti tamponu), esp_timer, Ticker, görev bekçisi, kamera, EEPROM, derin ve hafif uyku (zamanlayıcı, EXT0, EXT1, dokunma), ESP-NOW, PCNT, MCPWM, RMT (NeoPixel). |
| Bağlantı | Her GPIO kartın `DigitalPin`'ine bağlı (`Esp32CoSimulation.cs`); I2C `I2cBus`, SPI `SpiBus`, radyo `Esp32RadioBridge` üzerinden. |
| Zaman | Simülasyon zamanıyla kilitli adım: dünya 100 µs'lik dilimlerle `rw_run_until` çağırır. Komut sayımı yok; her HAL çağrısı sabit bir süre "harcar". `getCycleCount` = çalışma süresi × MHz. |
| Sınırlar | Komut düzeyinde zamanlama yok; Windows'ta 64 bit bellek modeli (işaretçi 8 bayt; Linux'ta yongadaki gibi 4 bayt), 520 KB SRAM sınırı yok; ESP-IDF'in kendi davranışı (önbellek, flaş, bölümler, kesme önceliği) yok. |

Ayrıca örnek alınacak bir emülatörümüz var: döngü sayımlı ATmega328P (`Firmware/Atmega328P*.cs`: çözücü, zamanlayıcılar, PWM, UART, ADC, TWI, kesmeler; `FirmwareCoSimulation` dilimi döngüye çevirir; `Debug/` ELF/DWARF okur ve hata ayıklar).

## Mod 1: Hızlı simülasyon (bugünkü, kalıyor)

- MSVC (Linux'ta g++) + RobotWin Arduino HAL, kendi korumalı sürecinde. Varsayılan mod.
- Güçlü yanı: çok sayıda ESP32'li robotik sahne (dron, araç filosu, radyo ağı), saniyeler içinde derleme, Wi-Fi/BLE/kumanda dahil tam API.
- Var: ESP-NOW ve bellek bütçesi (çizimin yığını ve görev yığınları gerçek yonganın ~289 KB boş yığınından sayılır; yaklaşınca ve aşınca uyarı). Eklenecek: işaretçi boyutu uyarıları (gerçek kartta taşacak dizileri yakalamak için çizimin statik bellek kullanımı Mod 2'nin derleyicisiyle ölçülüp gösterilir).

## Mod 2: Donanım uyumlu derleme

- Çizim, Espressif'in Arduino-ESP32 çekirdeğiyle (sabit bir sürüm; altında ESP-IDF 5.x) gerçek `xtensa-esp32-elf-gcc` ile derlenir. Çıktı: `bootloader.bin`, `partitions.bin`, uygulama `.bin`, birleşik `.bin` ve simgeli `.elf`.
- Araç zinciri, RobotWin ile gelen `arduino-cli` ile **RobotWin'in kendi veri klasörüne** kurulur (`tools/arduino/data` yanında, kullanıcının Arduino IDE'sine dokunmadan). İlk kullanımda indirilir (onaylı indirme), SHA-256 ile doğrulanır, sürüm projeyle saklanır (aynı proje yıllar sonra aynı derleyiciyle derlenir).
- **Karta yükle:** kartın COM bağlantı noktası seçilir; çekirdekle gelen `esptool` yazar. Web yükleyicileri için birleşik `.bin` dışa aktarılır.
- Derleme hataları Mod 1'deki gibi `.ino` satırlarına eşlenir (önişlemci ortak).
- Mod 2 seçili bir kart, derleyici kurulu değilse ya da emülatörün henüz desteklemediği bir şey varsa açıkça söyler; sessizce Mod 1'e düşmez.

## Mod 2 simülasyonda: RobotWin Xtensa emülatörü

Gerçek firmware'i simülasyonda çalıştırmak için ESP32'nin komutlarını yürüten kendi emülatörümüz yazılır (QEMU değil: motorlar bizim, dış araçlar yalnız derleyici ve yükleyici olarak kullanılır). AVR emülatörünün düzeni izlenir.

| Katman | İçerik |
| --- | --- |
| Çekirdek | Xtensa LX6, ESP32'nin seçenekleriyle: 64 kayıtlık pencereli kayıt dosyası (CALL4/8/12, ENTRY, RETW, pencere taşma/boşalma istisnaları), yoğun (16 bit) komutlar, MUL16/MUL32/MULH, DIV32, tek duyarlıklı FPU (bölme / karekök seçeneğinin adımları da: libgcc'nin `__divsf3`, `__ieee754_sqrtf`, `__recipsf2`, `__rsqrtsf2` dizileri Espressif'in QEMU'sundaki gibi sonuç düzeyinde: MKDADJ.S bölümü, MKSADJ.S karekökü tam yapar, ADDEXPM.S sonucu verir, Newton adımları onu değiştirmez; sonuç doğru yuvarlanmış IEEE değeridir), boolean kayıtlar, sıfır ek yüklü döngüler (LOOP), NSA, MIN/MAX/CLAMPS/SEXT, S32C1I (FreeRTOS'un atomik işlemleri), 1–5. düzey kesmeler + NMI, CCOUNT/CCOMPARE. Çevrimler yedi aşamalı boru hattının harcadığı gibi sayılır (ölçümü aşağıda). |
| Yonga (SoC) | İki çekirdek (PRO_CPU, APP_CPU) ortak bellekle; IRAM/DRAM (520 KB), flaş önbellek eşlemesi (IROM/DROM, MMU), RTC belleği, kesme matrisi, eFuse (MAC). Açılış: uygulama `.elf`'inin bölümleri doğrudan yüklenir, `call_start_cpu0` çalışır; maske ROM'un kullanılan işlevleri araç zinciriyle gelen ROM ELF'inden ya da yüksek düzeyde (HLE) karşılanır. |
| Çevre birimleri | Yazmaç düzeyinde: GPIO matrisi ve IO_MUX, UART0–2, LEDC, MCPWM, zamanlayıcı grupları ve bekçiler, I2C0–1, SPI2–3 (flaş SPI'ı yedek depo olarak), SAR ADC1–2, DAC, RMT, PCNT, dokunma. Her biri bugünkü CoreSim aygıtlarına bağlanır (`DigitalPin`, `I2cBus`/`II2cDevice`, `SpiBus`/`ISpiDevice`): devre ve dünya tarafında değişiklik gerekmez. |
| Radyo | Wi-Fi/BLE'nin PHY/MAC kapalı kodu anlamlı biçimde öykünülemez. `esp_wifi_*`, `esp_netif`/lwIP soket ve `esp_bt_*` giriş noktaları ELF simge tablosundan bulunup yakalanır ve Mod 1'in kullandığı `Esp32RadioBridge`'e bağlanır (yazmaç düzeyinde olmayan tek parça; belgelerde böyle yazılır). |
| Zaman | Mod 1 gibi 100 µs dilimlerle kilitli; dilim × 240 MHz döngü, çekirdek başına. FreeRTOS kendi zamanlayıcısını gerçek tick kesmesiyle sürer. `WAITI` (boşta bekleme) bir sonraki kesmeye atlar. |
| Hata ayıklama | Mevcut ELF/DWARF okuyucusu ve hata ayıklayıcı: kesme noktası, satır adımı, yazmaç ve bellek görünümü, iki çekirdek ayrı. |
| Hız | C# yorumlayıcısı + çözülmüş komut önbelleği. Yoğun döngülü yazılımda gerçek zamanın altında kalabilir; bu yüzden Mod 2 doğrulama ve tek kartın derinlemesine testi içindir, çok kartlı sahne Mod 1'de kalır. Bir dünyada kartlar ayrı ayrı mod seçebilir (on kart hızlı, test edilen bir kart emülasyonda). |

### Ölçüm: gerçek bir çizim ROM'dan ne kullanıyor

Arduino-ESP32 3.3.13 ile derlenen `esp32-dimmer` çiziminin ELF'i: 7 yüklenecek bölüm (DROM `0x3F400020`, RTC hızlı bellek, DRAM `0x3FFBDB60`, IRAM `0x40080000`, IROM `0x400D0020`, RTC yavaş bellek), giriş `0x40081B08` (`call_start_cpu0`). Kod, maske ROM'daki 347 simgeden yalnız 12'sine başvuruyor: libgcc'nin çift duyarlıklı yardımcıları (`__adddf3`, `__subdf3`, `__divdf3`, `__extendsfdf2`, `__fixdfsi`), RF kalibrasyonunun `esp_rom_regi2c_read_mask`/`write`'ı ve newlib'in `open/read/write/close` saplamaları. FPU'nun bölme yardımcı komutlarını (DIV0.S …) hiç kullanmıyor. Sonuç: ROM görüntüsü gerekmez; bu işlevler adresleri araç zincirinin `esp32.rom*.ld` dosyalarından okunup yakalanır ve C#'ta karşılanır.

### Ölçüm: yoğun hesaplı çizimler (d8-2)

`--esp32-compare … --esp32-compare-filter yuk-` gerçek projelerin yaptığı türden altı çizimi trafik ışığının ESP32'sinde iki modda koşturur (Arduino-ESP32 3.3.13). Her tur sonucunun sağlamasını ve çizimin kendi `micros()` ölçümüyle süresini yazar.

İki mod aynı sonucu hesaplar, kayan noktalı iş yükleri de. Hızlı mod önce hesaplamaya simülasyon zamanı harcatmıyordu (çizimin kendi saati bir turu 0 µs görüyordu); artık yonganın çevrimlerinin bir tahminini harcatır (h-esp32-hesap-zamani). Çizimin her satırı kendi deyiminin maliyetini, her döngü her turunun maliyetini söyler: işlem başına 0,45 çevrim, `float` aritmetiğinin ayrıca beklediği süre, `double`'ın kütüphane işlevi (yongada birimi yok: `sin` 2050 çevrim, `sinf` 185), çağrı başına 12, sık kullanılan kütüphane çağrılarının donanım uyumlu çekirdekte ölçülmüş maliyeti (`sinf`, `snprintf`, uzunluğuna göre `qsort` …); işlemcinin saatiyle (240 MHz ya da `setCpuFrequencyMhz`'in kurduğu; Pico'da 133 MHz, STM32'de 72 ya da 84 MHz). Tahmin koşudan koşuya aynıdır. Gerçek yonga derlemesine karşı ölçüm (her biri 3 simülasyon saniyesi, 16 Aralık 2026):

| İş yükü | Sağlama (iki modda) | Bir tur, yongada, donanım uyumlu (µs) | Hızlı modun tahmini (µs) | Tahmin ÷ yonga |
|---|---|---|---|---|
| crc32 (16 KB, bitwise) | 9bf86749 | 4110 | 8055 | 1.96 |
| fft-256 (float) | 000000c0 | 1532 | 1135 | 0.74 |
| matris-32 (int32) | 4a2d604a | 1944 | 2090 | 1.08 |
| siralama-2000 (qsort) | bae1f837 | 3987 | 3965 | 0.99 |
| metin (snprintf, String) | 1987e3a8 | 4343 | 4319 | 0.99 |
| pid-trig (sinf, cosf) | 0000c3fa | 9906 | 9366 | 0.95 |

Kütüphane ağırlıklı kod ve denetim döngüleri yonganın onda biri içindedir; sıkı bir tamsayı döngüsü onun iki katına kadar (derleyicisi birkaç işlemi tek komutta yapar), çok dizinli kayan noktalı bir döngü dörtte üçüne kadar okunur. Çizimin eklediği bir kütüphanedeki kod yalnız çağrısıyla sayılır. Yongaya mikrosaniyesine uyması gereken zamanlama donanım uyumlu modda koşar. Bekçi köpeğinin süresi boyunca (simülasyon zamanı) Arduino API'sinden hiçbir şey çağırmadan yalnız hesap yapan görev görev bekçi köpeğini tetikler ve kart yeniden başlar, yongadaki meşgul döngü gibi; önce böyle bir döngü simülasyonun saatini donduruyordu ve onu ana bilgisayarın bekçi köpeği yakalıyordu.

### Ölçüm: emülatörün çevrimleri yonganınkine karşı (d8-2-2)

Çekirdek, LX6'nın yedi aşamalı boru hattının çevrimlerini sayar (`XtensaCore.Pipeline.cs`): henüz yolda olan bir değeri okuyan komut onu bekler. Yüklenen sözcük 3 çevrim sonra, kayan nokta sonucu 4, çarpım 2 çevrim sonra kullanılabilir; alınan dal, çağrı ve dönüş 4 çevrim tutar; sıfır yüklü döngü ilk geri dönüşünde bir çevrim harcar. Önce neredeyse her komut bir çevrimdi ve yoğun hesaplı yazılım yongadakinin iki katına kadar hızlı okunuyordu.

Hakem, Espressif'in yongada ölçtüğü [esp-dsp kıyas tablosu](https://docs.espressif.com/projects/esp-dsp/en/latest/esp32/esp-dsp-benchmarks.html) (ikinci koşu, kesmeler kapalı). İşlevleri (84c1e1a sürümü) Espressif'in GCC 14.4'üyle çevrildi, C olanlar -O2 ile derlendi ve çekirdekte CCOUNT'un aynı iki okuması arasında koştu:

| İşlev | Yonga (çevrim) | Önce | Şimdi |
|---|---|---|---|
| dsps_dotprod_f32, 256 | 1.047 | −%0,4 | 1.047 (%0,0) |
| dsps_fir_f32, 1024 × 256 | 1.078.691 | −%24,9 | 1.075.227 (−%0,3) |
| dsps_fft2r_fc32, 1024 | 113.205 | −%1,4 | 113.204 (%0,0) |
| dsps_fft4r_fc32, 1024 | 75.068 | −%1,0 | 75.068 (%0,0) |
| dsps_fft2r_sc16, 1024 | 226.154 | −%14,4 | 225.851 (−%0,1) |
| dsps_biquad_f32, 1024 | 17.442 | −%47,0 | 17.438 (%0,0) |
| dspm_mult_f32, 16 × 16 | 24.659 | −%3,1 | 24.659 (%0,0) |
| dspm_mult_s16, 16 × 16 | 24.697 | −%25,9 | 23.415 (−%5,2) |
| dspm_mult_4x4x4_f32 | 395 | −%34,9 | 394 (−%0,3) |
| dsps_dotprod_s16, 256 | 437 | −%31,4 | 433 (−%0,9) |
| dspm_mult_f32_ansi (C), 16 × 16 | 56.915 | −%22,1 | 56.913 (%0,0) |
| dsps_biquad_f32_ansi (C), 1024 | 26.651 | −%30,8 | 26.650 (%0,0) |
| dspi_dotprod_s8_ansi (C), 64 × 64 | 37.962 | −%11,3 | 37.958 (%0,0) |
| dspm_mult_s16_ansi (C), 16 × 16 | 71.112 | −%7,1 | 73.751 (+%3,7) |

Elle yazılmış 21 işlevin hepsinde ortalama hata %0,4 (önce %15), C'den derlenen 15'inde %0,9 (%10). CoreMark sayıların seçiminde kullanılmadı: -O3 ile 240 MHz'te 523 veriyor (önce 673); veri sayfasının baskıları 505 ve 540 der.

Sayılmayanlar: flaş önbelleğinin ıskalaması (kod ve sabitler hep önbellekteymiş gibi koşar) ve çevre birimi veri yolunun yavaşlığı. `dspm_mult_s16`'nın yongada neden %5 fazla sürdüğü bilinmiyor. Bölme, işlenenleri ne olursa olsun 12 çevrim sayılır. Kayan nokta karşılaştırma ve çevirmelerinin gecikmesi aritmetiğinkiyle aynı alındı: bunlar için yayımlanmış bir sayı yok.

## Doğrulama

- **Komut testleri:** gerçek derleyiciyle derlenen, kendi sonucunu UART'a "PASS/FAIL" diye yazan test yazılımları; her komut grubu için.
- **Mod farkı raporu:** her ESP32 şablonu iki modda aynı süre çalıştırılır; seri çıktı ve pin izleri (`GoldenTraceHarness`) karşılaştırılır, farklar ve nedenleri raporlanır.
- **Gerçek kartla karşılaştırma (sonra):** aynı yazılım gerçek kartta çalışırken seri çıktısı ve seçili pinleri USB üzerinden kaydedilir, emülatörün iziyle karşılaştırılır.

## Donanım içeren test (HIL, P2)

Gerçek bir ESP32 simülasyonun parçası olur: RobotWin onun UART'ını ve seçili pinlerini (ikinci bir "RobotWin prob" kartı ya da bir G/Ç genişletici üzerinden) dünyaya bağlar; sensör değerleri simülasyondan karta, çıkışlar karttan simülasyona akar. Donanım gerektirdiği için emülatörden sonra gelir.

## Arayüz

- Kart denetçisinde **Çalışma modu:** *Hızlı simülasyon* / *Donanım uyumlu (ESP32 emülatörü)*. Projede ve dünya dosyasında kart başına saklanır.
- Kod sayfasında her iki modda **Kart için derle** (`.bin`) ve **Karta yükle** (bağlantı noktası seçimi).
- Durum çubuğu ve olay günlüğü hangi motorun çalıştığını söyler; Mod 2'de bellek kullanımı (IRAM/DRAM/flaş) gösterilir.

## Durum (3. aşama bitti, 4. aşama sürüyor)

Arduino-ESP32 3.3.13 ile gerçek yonga için derlenen `esp32-dimmer` firmware'i (değiştirilmeden, `.elf` ve birleşik `.bin`) kendi emülatörümüzde açılıyor: iki çekirdekte FreeRTOS, IPC görevleri, `setup()` Serial'e "ESP32 dimmer hazir" yazıyor, `loop()` potansiyometreyi ADC'den okuyup LEDC'yi 5 kHz'de sürüyor ve 200 ms'de bir `pot=1058  1000 mV  parlaklik= 25%` basıyor (IO34'te 1,0 V). Bu noktaya gelirken bulunanlar: FreeRTOS'un iki çekirdekli `yield`'i çekirdekler arası kesmeye (DPORT `FROM_CPU_INTR`) dayanıyor; UART FIFO'su AHB eşinden (`0x60000000` = `0x3FF40000`) yazılıyor; esp_timer zamanlayıcı grubunun LAC sayacını sayıyor ve bölücüsünü açılıştaki APB saatinden kuruyor (önyükleyicinin bıraktığı 80 MHz bu yüzden önemli); LEDC sürücüsü `DUTY_START`'ın donanımca silinmesini bekliyor; `analogReadMilliVolts` eFuse'taki fabrika Vref'ine dayanıyor.

ADC'nin dönüşümü Espressif'in karakterizasyonunu (IDF'nin kalibrasyonda kullandığı doğru ve 11 dB eğrisi) tersine çevirir: gerçek yonganın verdiği kodlar çıkar ve kalibre edilen gerilim pad gerilimine eşit olur. Hızlı modun HAL'i ideal doğruyu kullanır (1,0 V → 1241); iki mod arasındaki bu fark 6. aşamanın raporunda yer alacak.

### 4. aşama: çevre birimleri ve oturumlar

Donanım uyumlu kart artık devre sayfasında ve dünyada emülatörde çalışıyor (`IEsp32Board`, `Esp32EmulatedBoard`): gerçek yonga derlemesi kaynak özetiyle önbelleğe alınıyor, ilk çalıştırmada arka planda derleniyor. Yazmaç düzeyinde modellenenler: GPIO matrisi ve IO_MUX, LEDC, SAR ADC (Espressif'in karakterizasyonu), DAC, zamanlayıcı grupları ve bekçileri, UART0–2, I2C0/1, SPI2/3, eFuse, derin uyku, kesme matrisi ve çekirdekler arası kesmeler, çekirdek durdurma. Gerçek yazılımla sınananlar: dimmer (ADC, LEDC), yankı (UART iki yönde), I2C (tarama, yazmaç yazma/okuma, NACK), SPI (bayt, sözcük, tampon), bekçi (kesme bekçisi paniği ve yeniden başlama), derin uyku (zamanlayıcıyla uyanma, RTC belleği), DAC, `attachInterrupt` (on kenarın tamamı). Yedi ESP32 dünya şablonundan altısı emülatörde çalışıyor; kamera, Wi-Fi ya da Bluetooth kullanan çizimler nedeni yazılarak hızlı modda. RMT, WS2812 çerçevelerini karta bağlı şeritlere gönderiyor (`rgbLedWrite`, `rmtWrite`: bayt bayt doğrulandı); dokunma yastıkları kartın dokunma değerlerini okuyor. Darbe sayıcı (PCNT) kenarları sayıyor ve dördün (quadrature) enkoderleri çözüyor (IDF'nin `pulse_cnt` sürücüsüyle yonganın kendi PWM'inde doğrulandı). Hafif uyku iki çekirdeği ve APB saatini zamanlayıcı, EXT0 ya da GPIO seviyesi uyandırana dek durduruyor. MCPWM ölü zamanlı yarım köprüleri sürüyor (IDF'nin `mcpwm_prelude` sürücüsü, iki modda). Kalanlar: MCPWM yakalama, arıza ve eşitleme; 5. aşamada Wi-Fi/BLE.

## Aşamalar

1. Çalışma modu ayarı (veri modeli, dosya biçimi, denetçi) + araç zinciri yöneticisi + donanım derlemesi + karta yükleme.
2. Xtensa LX6 çekirdeği ve komut testleri.
3. Yonga: bellek haritası, ELF yükleme, ROM, iki çekirdek, kesme matrisi, FreeRTOS tick → Blink ve Serial.
4. Çevre birimleri → radyosuz bütün şablonlar.
5. Wi-Fi/BLE yakalama → radyolu şablonlar. Wi-Fi istasyonu ve softAP hazır: yazılımın kendi lwIP'si (DHCP, ARP, UDP, TCP) radyo ortamına bağlanıyor; kapalı sürücünün API'si ve çerçeve sınırı emülatörde karşılanıyor. BLE, ESP-NOW, TLS ve mDNS kullanan çizimler şimdilik hızlı modda.
6. Mod farkı raporu, performans (boşta atlama, çözülmüş blok önbelleği), belgeler.

**Hızlı modda çizimler için değişenler** (artık yonganın zamanlamasını izliyor): `setup()` açılıştan ~0,29 s sonra başlar, `millis()` uygulamanın başından sayar; `delay()` 1 ms'lik tikte biter; `ledcWrite` (servo ve ESC yazmaları da) önceki görev güncellemesinin zamanlayıcının bir sonraki periyodunda oturmasını bekler, yani 50 Hz servoyu 5 ms'de bir yazan döngü yongadaki gibi 50 Hz'de döner; `ESP_ERROR_CHECK` hata görünce kartı yeniden başlatır.

**Donanım uyumlu modda ilk çalıştırma**, araç zinciri çizimi derlerken (ilk seferde birkaç dakika) hızlı modda olur; olay günlüğü derleme hazır olunca haber verir (durdurup yeniden çalıştırın) ya da derleyicinin ilk hatasını gösterir. Rapor hazır: `--esp32-compare rapor.md`; altı karşılaştırılabilir şablon iki modda uyumlu (bulduğu farklar düzeltildi: RMT, önyükleme süresi, `millis()` başlangıcı, tik hizalı `delay()`, servo tikleri, LEDC güncelleme beklemesi). Hız: getirme penceresi ve veri RAM'i kısa yolu; sürüm derlemesinde donanım modu şablonları gerçek zamanın 1,2-8 katında koşuyor (hızlı mod 1,7-15 kat).
7. (P2) Donanım içeren test.
