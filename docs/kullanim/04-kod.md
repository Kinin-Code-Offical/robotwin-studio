# 4. Kod

**Kod** sayfası (araç çubuğunun başındaki **Kod** düğmesi, Alt+3), kartların yazılımını yazdığınız yerdir. Sayfa bir kod editörü gibi çalışır:

- solda klasörler ve dosyalar;
- ortada tamamlama ve imza yardımı olan editör;
- altta derleyici, seri monitör ve Arduino kütüphaneleri.

Yazdığınız kodu projedeki ya da açık dünyadaki **herhangi bir karta** (Arduino Uno, Arduino Nano, ESP32) yükleyip çalıştırabilirsiniz.

![Kod sayfası: solda kartlar ve diskteki çok dosyalı bir çizim klasörü (src/Eklem.cpp açık)](../images/code-explorer.png)

## Başlamadan önce

- Arduino kodu derlemek için `arduino-cli` kurulu olmalıdır:

  ```text
  winget install ArduinoSA.CLI
  arduino-cli core install arduino:avr
  ```

- ESP32 kodu derlemek için Visual Studio C++ araçları (MSVC) kurulu olmalıdır; Linux'taki başsız pakette `g++-multilib`.

Ayrıntılar: [1. Başlarken](01-baslarken.md#kendi-kodunuzu-derlemek-için-isteğe-bağlı).

## Gezgin: kartlar ve kod klasörleri

Sol taraftaki gezginde iki bölüm vardır:

- **KARTLAR:** projedeki ve açık dünyadaki her programlanabilir kart. Her kartın kodu kendi klasöründe, projenin (ya da dünyanın) içinde saklanır.
- **KOD KLASÖRLERİM:** diskteki klasörler. Yeni klasörler `Belgeler\RobotWin\Kod` içinde açılır. Diskten açtığınız her klasör de burada listelenir (ör. Arduino IDE'nin bir çizim klasörü).

Gezginin üstündeki düğmeler:

| Düğme | Ne yapar |
| --- | --- |
| Yeni dosya | Seçili klasöre `.ino`, `.h`, `.cpp` … ekler |
| Yeni kod klasörü | Diskte yeni bir çizim klasörü açar |
| Klasör aç | Diskteki herhangi bir kod klasörünü listeye ekler |
| ⋯ | İçe aktar, diske kaydet, zip, yeniden adlandır, sil |

Bir klasöre ya da dosyaya sağ tıklayınca şunlar gelir:

- **Yeni dosya…**, **Yeni klasör…**: dosya ya da alt klasör ekler, ör. `src/`.
- **Dosya içe aktar…**, **Klasör içe aktar…**: başka yerden dosya ya da klasör kopyalar. Dosyaları Explorer'dan gezgine sürükleyip bırakmak da olur.
- **Karta yükle:** klasörü seçtiğiniz karta yükler.
- **Diske kaydet (Arduino çizim klasörü olarak)…**: istediğiniz yere kaydeder.
- **Zip olarak dışa aktar…**
- **Klasörü Explorer'da göster**, **Yeniden adlandır**, **Sil**.
- **Listeden kaldır (diskte kalır):** klasörü yalnızca listeden çıkarır.

Diskteki bir dosya **Ctrl+S** ile ve derlemeden önce kaydedilir; o zamana kadar adının yanında bir nokta durur. Kapatırken kaydedilmemiş dosyalar sorulur, çökmeden sonra geri gelir. **Ayarlar → Kaydetme ve yedekleme**'de **Kod dosyalarını yazarken kaydet** açılırsa dosya yazma durunca kaydedilir.

Dosyayı başka bir program (bir düzenleyici, `git pull`) değiştirirse:

- burada bir şey yazmadıysanız sayfa yeni hâlini gösterir,
- yazdıysanız başlıkta **diskte değişti** yazar ve kaydederken iki metin yan yana gelir: **Diskteki kalsın** ya da **Benimki kalsın**. İkincisinde diskteki metnin bir kopyası yedek klasöründe kalır.

Dosya kendi kodlamasını ve satır sonlarını korur. Silinen dosya ve klasör Geri Dönüşüm Kutusu'na gider.

### Çok dosyalı çizimler

Bir çizim birden çok dosyadan oluşabilir: ana `.ino`, yanında `.h` / `.cpp` dosyaları ve `src/` altındaki alt klasörler. Hepsi tek bir çizim olarak birlikte derlenir. Bu hem Uno / Nano'da hem ESP32'de geçerlidir. Bir kartın klasörüne eklediğiniz dosyalar proje dosyasında saklanır.

## Adım adım: ilk kodunuz

1. Gezginde bir kart ya da kod klasörü seçin.
2. Klasör boşsa **Örnek** listesinden bir şablon seçin, örneğin **Blink (D13 LED)**.
3. **Kart** listesinden kodun yükleneceği kartı seçin. Listede projedeki ve açık dünyadaki her Uno, Nano ve ESP32 vardır.
4. **Derle** düğmesine veya **F7**'ye basın. Alttaki **Derleyici** sekmesinde çıktı görünür. Hatalar Türkçe açıklanır; hatanın olduğu dosya açılır ve satır işaretlenir.
5. **Karta yükle ve çalıştır** düğmesine veya **F5**'e basın. Klasördeki kod karta kopyalanır, derlenir ve simülasyon başlar. Kart dünyadaysa dünya çalışmaya başlar. Kartta başka bir kod varsa soru sorulmaz: yeni kod hemen yüklenir, köşedeki bildirimin **Geri al**'ı kartın önceki kodunu derlenmiş hâliyle geri getirip yeniden çalıştırır (kartın kodu o arada değişmediyse).
6. **Seri monitör** sekmesinde `Serial.print` çıktısını görün. Alttaki kutuya yazıp **Gönder** ile karta veri yollayın.

Gezgin ve alttaki sekmeler (Derleyici, Seri monitör, Değişkenler, Yazmaçlar, Zaman çizelgesi, Kütüphaneler) öbür sayfalardaki paneller gibidir: başlığından ya da sekmesinden sürüklenip öbür yana, alta ya da ayrı pencereye (ikinci ekrana da) alınır, şeride küçültülür ya da gizlenir; yerleşim saklanır ve çalışma alanlarına girer. Alt bölme açılışta kapalıdır; bir sekmeye tıklamak ya da derlemek onu açar.

Araç çubuğundaki diğer düğmeler simülasyonu durdurur ve kartı resetler.

Her derleme, kartın kodunda neyle derlendiğini projeye yazar: derleyici ve kart çekirdeğinin sürümü, örneğin `arduino-cli 1.6.0 · arduino:avr 1.8.8` (derleme durumunun üstüne gelince görünür). Proje başka bir bilgisayarda ya da güncellenmiş bir derleyiciyle derlenirse **Derleyici** sekmesi önce bunu söyler: aynı kod başka bir avr-gcc ile farklı bir ikili verebilir.

## Bul ve değiştir

**Ctrl+F** editörün sağ üstünde bir bulma çubuğu açar (tek satırlık bir seçim aranacak metin olur), **Ctrl+H** değiştirme satırını ekler. **F3** ve **Shift+F3** eşleşmeler arasında gezer, **Esc** çubuğu kapatır. Büyük-küçük harf, tam sözcük ve düzenli ifade seçilebilir (değiştirmede `$1` grupları). Her eşleşme kodun altında boyanır ve sağ kenarda işaretlenir; sayaç 3 / 12 gibi okunur. **Tümünü değiştir** tek geri alma adımıdır. Tuşlar Ayarlar › Kısayollar'dan değiştirilebilir.

## Kod tamamlama ve imza yardımı

Editör, kartın gerçek başlık dosyalarını okur:

- Uno / Nano için Arduino AVR çekirdeğini, kurulu kütüphaneleri ve çizim klasörünü;
- ESP32 için simülasyon katmanını.

![Kod tamamlama: Serial.pr yazınca print ve println, sağda imzalar ve açıklama](../images/code-complete.png)

Tamamlama listesi şu durumlarda açılır:

- `.`, `->` ve `::` yazınca (ör. `Serial.` → `print`, `println`, `begin` …);
- `#include <` yazınca (kullanılabilir başlıklar);
- **Ctrl+Space** ile her yerde.

Liste sizin fonksiyonlarınızı, değişkenlerinizi ve `#define`'larınızı da bilir. Bir değişkenin türünü bildiği için `kol.` yazınca `Servo` sınıfının üyelerini gösterir.

Kullanım:

- **↑ ↓** ile seçin; **Enter** ya da **Tab** ile ekleyin; **Esc** kapatır.
- Sağdaki panel seçilen öğenin imzasını ve kısa açıklamasını gösterir.
- Parantez açınca fonksiyonun parametreleri satırın üstünde görünür ve yazdığınız parametre kalın olur. Kaybolursa **Ctrl+Shift+Space** geri getirir.

**Pinden parçaya:** imleç bir pinin üstündeyken (`digitalWrite(9, …)` gibi bir pin çağrısına verilen sayı ya da `#define LED 13`, `const int TRIG = 9;` gibi bir pin çağrısında kullanılan ad, tanımında da kullanıldığı yerde de) alttaki satır kartın pinini ve neye bağlı olduğunu yazar: "IO25 → R1". O parça devrede, PCB'de ve Montajda da seçilir (görünümler yerinde kalır; Ayarlar → Dünya ve düzenleme → Ortak seçim). Pin çağrısına hiç verilmeyen bir değişken (`int hiz = 9;`) pin sayılmaz.

## Arduino kütüphaneleri

Alttaki **Kütüphaneler** sekmesi Arduino kütüphane listesinde arama yapar. Liste yaklaşık 10 000 kütüphane içerir ve bilgisayardaki `arduino-cli` listesinden okunur.

- Arama kutusuna ad ya da başlık yazın, ör. `servo`, `lcd i2c`, `dht`, `Servo.h`.
- **Kur ve ekle** düğmesi kütüphaneyi `arduino-cli lib install` ile indirir, kurar ve koda `#include` satırını ekler.
- Kurulu bir kütüphanenin başlık düğmeleri (ör. `Servo.h`) `#include` satırını ekler; **Kütüphaneyi kaldır** kütüphaneyi siler.
- Liste hiç indirilmemişse **Kütüphane listesini indir** düğmesi `arduino-cli lib update-index` çalıştırır.
- Kodda kurulu olmayan bir başlık varsa (ör. `#include <Servo.h>`) uyarı çıkar. Sekme o başlığı sağlayan kütüphaneyi gösterir.

ESP32 kartlarında da kurulu Arduino kütüphaneleri kullanılır:
- Çizim bir kütüphanenin başlığını içerince (`#include <AccelStepper.h>`) o kütüphane bulunur ve çizimle birlikte simülasyon katmanına derlenir. Kütüphanenin kendi bağımlılıkları da bulunur.
- Simülasyon katmanının kendi başlıkları (`Wire.h`, `Servo.h`, `WiFi.h` …) önceliklidir.
- Kütüphane değişince ya da güncellenince çizim yeniden derlenir.
- Adreslenebilir LED şeritleri (WS2812B / NeoPixel) iki modda da çalışır: `rgbLedWrite`, RMT işlevleri (`rmtInit`, `rmtWrite`) ve `Adafruit_NeoPixel` sınıfı. `Adafruit_NeoPixel.h`, RobotWin'in RMT üzerine yazılmış kendi sürümüdür; gerçek kart derlemesi de onu kullanır, kurulu Adafruit kütüphanesi varsa o tercih edilir. Kartın GPIO'suna DIN'i bağlı şeritteki LED'ler gönderilen renkleri alır ve renklerine göre akım çeker.
  - Veri seviyesi denetlenir. 5 V'luk şerit veri sayfasında VIH = 0,7·VDD (3,5 V) ister; ESP32'nin 3,3 V'u bunun altındadır. Çoğu şeritte çalıştığı için şerit yine yanar, ama olay günlüğü bir kez uyarır (seviye dönüştürücü 74AHCT125 ya da ilk LED'i bir diyotla ~4,3 V'tan besleme önerilir). Şeridin beslemesinin yarısının altındaki veriyi şerit hiç okumaz. Zincirdeki sonraki şeritler veriyi bir önceki şeridin kendi beslemesinden alır.
  - Uno / Nano'da da çalışır: Adafruit_NeoPixel'in (ya da kendi yazdığınız) çevrim sayımlı bit-bang döngüsünün pindeki her kenarı emülatörde tam çevriminde oluşur. Şerit bu kenarları gerçek WS2812B gibi okur: 0,5 µs'den kısa yüksek darbe 0, uzunu 1; 50 µs'den uzun düşük seviye kareyi mandallar. Zamanlaması bozuk darbede kare düşer.
- Döner enkoderler ESP32'nin darbe sayıcısıyla (PCNT) iki modda da sayılır: ESP-IDF'nin `driver/pulse_cnt.h`'i (birim, kanal, kenar ve seviye eylemleri, sınırlar, izleme noktaları). Enkoderli motorun C1/C2 çıkışlarını iki GPIO'ya bağlayın; ×4 çözümle sayım devredeki enkoderle kenarı kenarına aynıdır. `ESP_ERROR_CHECK` başarısız bir çağrıda yongadaki gibi hatayı yazar ve kartı yeniden başlatır.
  - Aksaklık süzgeci (`pcnt_unit_set_glitch_filter`, en çok 12,8 µs) hızlı modda donanımdaki gibi çalışır. Yeni seviye ancak süzgecin genişliği kadar sürdüyse sayılır, ondan kısa darbe hiç sayılmaz.
  - Kartın kendi sürdüğü bir pindeki PWM (LEDC ya da MCPWM) aynı pindeki darbe sayıcıyla sayılır, gerçek yongada GPIO matrisinin yaptığı gibi. Frekans ya da görev oranı değişince sayım yeni zamanlamayla sürer.
  - Dışarıdan gelen hızlı darbeler de (sinyal jeneratörü, akış sensörü, hızlı dönen enkoder) kaybolmaz: devre kartın okuduğu her pinde eşiğin geçildiği anı kaydeder, kart bu kenarları zaman sırasıyla işler. Pin kesmeleri, darbe sayıcı ve MCPWM yakalaması her kenarı görür; yakalama kenarın kendi anını yazar. İki modda da 10 kHz kare dalga yarım saniyede 5000 kez sayılır.
- Motor sürmek için ESP32'nin MCPWM'i iki modda da çalışır: ESP-IDF'nin `driver/mcpwm_prelude.h`'i (zamanlayıcı, operatör, karşılaştırıcı, üreteç, ölü zaman). Yarım köprünün iki pini tümleyen PWM'i ölü zamanıyla alır.
- `ledcWrite` (servo ve ESC yazımları dahil) yongadaki gibi, kanalın önceki görev güncellemesi PWM periyodunun sonunda oturana dek bekler. 50 Hz bir servoyu 20 ms'den sık yazan döngü 50 Hz'e düşer; hızlı bir kontrol döngüsünde servoyu yalnızca 20 ms'de bir yazın.
- Uyku modları iki modda da çalışır. `esp_deep_sleep_start()` kartı kapatır; zamanlayıcı, EXT0, EXT1 (birden çok bacak) ya da dokunma uyandırınca yeniden açılır, `RTC_DATA_ATTR` değişkenleri ve yonganın saati korunur. `RTC_NOINIT_ATTR` değişkenleri `ESP.restart()`'tan sonra da yerindedir. `esp_light_sleep_start()` zamanlayıcı, EXT0, EXT1, dokunma ya da `gpio_wakeup_enable` ile seçilen pin seviyesi gelene dek uyur, sonra kaldığı yerden sürer: `esp_sleep_get_wakeup_cause()` nedeni verir, `millis()` uyunan süre kadar ilerler. Uykuda kart az akım çeker (derin uykuda 10 µA, hafif uykuda 0,8 mA), pil ömrü hesabı gerçekçi olur.
- ESP32'nin yazmaçlarına doğrudan erişen başka kütüphaneler simülasyon katmanında bulunmayabilir. O zaman hata hangi kütüphanenin derlenemediğini söyler.

![ESP32 çizimi kurulu bir kütüphaneyle derlendi](../images/code-esp32-libraries.png)

## Arduino şablonları

| Şablon | Ne yapar |
| --- | --- |
| Blink (D13 LED) | D13'teki LED'i saniyede bir yakıp söndürür |
| PWM ile parlaklık (D9) | D9'daki LED veya motorun gücünü yavaşça artırıp azaltır |
| Buton ile LED | D2'deki buton basılıyken D13'teki LED yanar |
| Analog okuma + seri | A0'daki gerilimi okuyup seri monitöre yazar |
| HC-SR04 mesafe | Ultrasonik sensörle mesafeyi cm olarak yazar |
| Engelden kaçan araç | HC-SR04 ve iki motorla engelden kaçar |
| Çizgi izleyen (2 sensör) | İki TCRT5000 ile çizgi izler |
| I²C tarayıcı | I²C veri yolundaki cihazların adreslerini bulur |
| MPU-6050 ivme | İvme ve jiroskop değerlerini okur |

ESP32 kartları için yeni kod, GPIO2'deki LED'i yakıp söndüren bir ESP32 Blink ile başlar.

## Arduino nasıl çalışır?

Kodunuz gerçek `avr-gcc` ile (`arduino-cli` üzerinden) derlenir. Ortaya çıkan HEX dosyası, çevrim doğruluğunda çalışan bir **ATmega328P emülatöründe** devreyle birlikte adım adım çalışır. Desteklenenler:

- Tüm komut seti ve kesmeler
- Dijital pinler, harici kesmeler ve pin değişim kesmeleri
- Timer0/1/2 ve PWM (`analogWrite`)
- Seri port (USART), ADC (`analogRead` devredeki gerçek gerilimi okur), EEPROM, watchdog
- I²C (TWI); SSD1306 OLED, PCF8574 + HD44780 LCD ve MPU-6050 modülleri gerçekten cevap verir
- Modüllerin kesme uçları: GY-521'in INT'i, GY-271'in DRDY'si ve ADXL375'in INT1'i her ölçümde, MCP2515'in INT'i her mesajda kartın pinini sürer
- SPI (ana kip): `SPI.transfer` baytı ayarlanan hız ve kipte D13 (SCK) ve D11'den (MOSI) bit bit çıkarır, D12'den (MISO) okur; CS'i herhangi bir pine bağlı MCP3008 ve BMP280 devrede cevap verir

> İpucu: Arduino IDE'de derlediğiniz bir `.hex` dosyanız varsa, **Devre** sayfasındaki **Kart pinleri** sekmesinde **HEX yükle…** ile doğrudan yükleyebilirsiniz.

Program ile devre tek bir saatle ilerler. Uno, her zaman diliminin sonuna ait çevrime kadar çalışır; bir önceki dilimden taşan komut bir sonrakinden düşülür. Bu yüzden `millis()` ile devrenin zamanı arasında kayma birikmez: bir saniyenin sonunda program tam 16 000 000 çevrimdedir. Girişlerde her kenar kendi çevriminde gelir: devre programdan sonra ilerlediği için bir telin ne yaptığı bir dilim (50 µs) sonra bilinir, ve her seviye değişimi tam o kadar sonra, kendi çevriminde çekirdeğe verilir. Böylece kenarlar arasındaki süreler (bir `SoftwareSerial` çerçevesinin bitleri, bir darbenin genişliği, bir enkoderin iki kanalı) telinkiyle çevrimine kadar aynıdır; pin değişimi ve dış kesmeler kenarın kendi çevriminde düşer.

### Arduino uyumluluğu

Arduino işlevleri ve AVR çekirdeğiyle gelen kütüphaneler gerçek bir çizimle denenir (`CoreSim/tests/RobotTwin.CoreSim.Tests/Fixtures/arduino-compat.ino`, `avr-gcc` ile derlenmiş). Çizime seri porttan bir harf gönderilir, girişleri belli anlarda sürülür; sonuç çizimin yazdığından ve yonganın kendi pin kaydından (zaman çizelgesinin gördüğü) okunur. Tablo bu testlerin sonucudur (`ArduinoCompatTests`).

| İşlev / kütüphane | Ne denendi | Sonuç |
| --- | --- | --- |
| `tone(8, 1000)` | D8'deki frekans, 60 ms boyunca | 1000,1 Hz, 61 periyot |
| `SoftwareSerial` (9600) | D11'den "Merhaba" gönderir, D10'a verilen "Selam"ı okur | D11'den çözülen "Merhaba", okunan "Selam" |
| `SoftwareSerial` (38400), bir dünyada | HC-05'i AT kipinde kurar (D11 → RXD, TXD → D10, EN 3V3'te) | dört yanıtın dördü doğru (`Hc05Tests`) |
| `pulseIn(7, HIGH)` | D7'ye 1234 µs'lik darbe | 1229 µs (kütüphane süreyi döngü sayısından hesaplar) |
| `attachInterrupt(…, FALLING)` | D2'ye 25 düşen kenar | 25 |
| `analogWrite` | D3, D5, D6, D9, D10, D11 | D5 ve D6 976,6 Hz, diğerleri 490,2 Hz; görev oranı değere göre |
| `micros()`, `delay(10)` | gecikmenin süresi | 10 012 µs |
| `delayMicroseconds(250)` | D12'de iki gecikmeli kare dalga | 509,7 µs periyot (`digitalWrite`'ın süresi dahil) |
| `EEPROM.put` / `get` | `float`, `long`, `char[8]` yapısı | aynen geri okunur |
| `Wire` | 1–126 adres taraması | boş veriyolunda 0; MPU-6050 ve BMP280 ile 2 |
| `SPI` | MCP3008'in CH0'ı (CS D10, 1 MHz, kip 0) | 1,25 V'ta 256; 24 saat darbesi, MOSI'de 01 80 00; devredeki Uno'nun 3,3 V'u 676 |
| `Serial.parseInt`, `readStringUntil` | "123 abc" ve satır sonu | 246 ve " abc" |
| `INPUT_PULLUP`, `analogRead(A0)` | A0'da 2,5 V | 512 |

## Hata ayıklama: kesme noktası, adım, değişkenler

Arduino Uno ve Nano kodunu, hızlı modda çalışan ESP32, Raspberry Pi Pico ve STM32 çizimlerini satır satır izleyebilirsiniz. Kart bir kesme noktasına geldiğinde çalıştığı yer de aynı anda durur: **Devre** sayfasındaki simülasyon ya da **Dünya**. Böylece kodu, devredeki gerilimleri ve akımları, kabloları ve dünyadaki parçaları aynı anda, aynı simüle edilmiş zamanda görürsünüz.

1. Kartın kodunu açın ve durmak istediğiniz satırın numarasına tıklayın. Satırda kırmızı bir nokta belirir. Kodu olmayan bir satıra (yorum, boş satır, değişken bildirimi) konan nokta, kodu olan bir sonraki satırda durur. Hiç durulamayacak bir satırdaki nokta içi boş bir halka olarak görünür.
2. **Karta yükle ve çalıştır** (F5) ile kodu derleyip yükleyin. Satır bilgisi derlemeyle birlikte gelir: kesme noktaları yalnız burada derlenmiş yazılımda çalışır.
3. Kart o satıra gelince durur:
   - satırda sarı bir ok ve bant belirir;
   - üstteki çubukta yer, fonksiyon ve simüle edilmiş zaman yazar;
   - **Değişkenler** sekmesi kodunuzdaki global ve `static` değişkenleri o anki değerleriyle gösterir;
     - üstünde **Çağrı yığını**: durulan işlev en üstte, onu çağıranlar altında, her biri dosyası ve satırıyla. Derleyicinin çağıranın içine gömdüğü (satır içi) işlevler de ayrı satırdır (`loop()` ve yardımcı işlevleriniz çoğu zaman `main()`'in içindedir); gerçek bir çağrı, çağıranın yığına bıraktığı dönüş adresinden ve sakladığı yazmaçlardan çözülür. Bir kesme işleyicisinde durunca en üstte kesmenin adı yazar (`TIMER0_OVF kesmesi`), altında kesmenin böldüğü kod, döneceği komutta;
     - bir satıra tıklamak o çerçeveyi seçer: editör o satıra gider, listenin başında o işlevin parametreleri ve yerel değişkenleri değerleriyle durur. Adres sütunu değerin nerede olduğunu yazar (`r24`, `r16–r17`, yığında `0x08F2`, ya da derleyicinin başka değerlerden hesapladığı "değer"); derleyicinin o noktada tutmadığı bir değer "— (iyileştirildi)" yazılır;
   - **Yazmaçlar** sekmesi ATmega328P'nin kendisini gösterir:
     - solda çekirdek: PC, SP, SREG'in bayrakları (`I-----Z-`), X/Y/Z işaretçileri, R0–R31, çevrim sayısı;
     - sağda çevre birimlerinin yazmaçları adlarıyla, gruplarına göre (portlar, zamanlayıcılar, kesmeler, ADC, USART, SPI, TWI, EEPROM): değer, ikili hali, adres ve açık olan bitlerin adları (`UCSR0A`'da `RXC0 UDRE0` gibi). 16 bitlik çiftlerin (TCNT1, OCR1A, UBRR0, ADC, SP) değeri tek sayı olarak yazılır;
     - son bakıştan beri değişen değerler turuncudur: bir adımın donanıma ne yaptığı bir bakışta görünür;
     - bakmak donanımı etkilemez: gerçek okuma UDR0'daki baytı alır, TCNT1'in yüksek baytını kilitler, SPIF'i siler; buradaki okuma hiçbirini yapmaz;
   - **Bellek** sekmesi yonganın üç belleğini satırda on altı bayt, onaltılık ve metin olarak gösterir:
     - **SRAM**: veri alanının tamamı; 0x0000–0x00FF yazmaçlar ve G/Ç (soluk), 0x0100'den yukarı programın değişkenleri ve dizgileri, RAMEND'den (0x08FF) aşağı yığın (vurgu renginde); üstte yığının o anki boyu ve SP;
     - **Flash**: programın kendisi, komut kelimeleri düşük baytı önce; üstte programın kapladığı yer (32 KB'nin ne kadarı);
     - **EEPROM**: 1 KB, silinmiş baytlar 0xFF; üstte yazılmış bayt sayısı;
     - adres kutusuna onaltılık bir adres yazıp Enter'a basmak oraya gider, ▲ ▼ 2 KB'lik sayfalar arasında gezer; son bakıştan beri değişen baytlar turuncudur. Okuma Yazmaçlar sekmesindeki gibi donanıma dokunmaz;
   - donanım uyumlu modda çalışan bir ESP32'de bu iki sekme Xtensa yongasını gösterir: **Yazmaçlar**'da iki çekirdeğin (PRO, APP) PC'si, PS'i, SAR'ı, pencere tabanı ve görünen penceredeki a0–a15; **Bellek**'te veri RAM'inden (0x3FFAE000) başlayan adres alanı, `--` okunması donanıma dokunacak yerler (çevre birimleri, önbellekten geçen flash). Yonga okunurken durmaz;
   - **Zaman çizelgesi** sekmesi yongaya takılmış bir mantık analizörüdür:
     - program ilk komutundan beri her pinin seviye değişimini (çıkışları programın yazdığı, girişleri devrenin sürdüğü anda) ve her kesmenin girişini ve `RETI`'sini çevrim çevrim kaydeder;
     - değişen ya da çıkış olan her pin bir iz, servis edilen her kesme (`TIMER0_OVF`, `USART_UDRE`, `INT0`…) bir satır: işleyicinin çalıştığı süre bir çubuk;
     - sağ sütun ölçer: pinin son tam periyodu ve yüksek kaldığı süre (`56.6 Hz · yüksek 1.03 ms`), kesmenin sayısı ve en uzun çalışması (`19× · en uzun 5.9 µs`);
     - tekerlek imlecin altındaki anı sabit tutarak yakınlaştırır, sürükleme geri kaydırır, çift tık şimdiye döner; imlecin zamanı üstte yazar;
     - osiloskopla tek zaman ekseni: **Osiloskopla eşle** zaman çizelgesini devredeki osiloskobun gösterdiği saniyelere getirir; birinde gezdiğiniz an öbüründe kesikli vurgu çizgisiyle işaretlenir (zaman çizelgesinde pencerenin dışındaysa kenarda bir ok o yönü gösterir);
     - zamanlayıcının kendisinin sürdüğü PWM pinleri kenar olarak görünmez (donanım onları program yazmadan çevirir): satırları o anki frekans ve doluluğu yazar. TWI açıkken A4/A5 bayt bayt izlenmez.
4. Buradan devam edin:

| Düğme | Kısayol | Ne yapar |
| --- | --- | --- |
| **Devam** | F5 | Programı, devreyi ve dünyayı bir sonraki kesme noktasına kadar sürdürür |
| **Adım** | F10 | Bir sonraki satıra geçer; çağrılan fonksiyonlar (örneğin `delay`) durmadan çalışır |
| **İçine** | F11 | Çağrılan fonksiyonun içine, kodunuzdaki ilk satırına girer |
| **Dışına** | Shift+F11 | İçinde bulunulan fonksiyon dönene kadar çalışır |
| **Satırda dur** | — | Çalışan programı kodunuzun bir sonraki satırında durdurur |
| **Birleşik görünüm** | — | Kodu, değişkenleri, yazmaçları, zaman çizelgesini ve seri monitörü aynı anda gösterir: değişkenler ve yazmaçlar sağda üst üste, zaman çizelgesi ve seri monitör altta. Yeniden basınca önceki düzen geri gelir |

Değerler kart çalışırken de yenilenir. Son bakıştan beri değişen değer turuncu görünür. Duran bir dünyayı **Dünya** sayfasındaki **Devam** düğmesiyle de sürdürebilirsiniz.

![Kesme noktasında duran servo kol: 29. satır, değişkenler ve durum çubuğu](../images/code-debugger.png)

![Birleşik görünüm: kod ortada, değişkenler ve yazmaçlar sağda, zaman çizelgesi altta](../images/code-debug-unified.png)

> `-Os` ile derlenen kodda derleyici bazı satırları birleştirir ya da başka satırların içine gömer. Bu yüzden adımlar bazen beklediğinizden farklı bir sırayla ilerler.

### ESP32, Pico ve STM32 (hızlı mod)

Bu kartların çizimleri bilgisayarın işlemcisinde yerel olarak çalışır. Derleme her satırın başına, çalışan görevin o satıra geldiğini çalışma zamanına bildiren küçük bir çağrı ekler. Kesme noktası, Devam ve Adım aynı düğmelerle çalışır:

- Bir görev (`loop()`, `xTaskCreate` ile açılan görevler) kesme noktasının satırına geldiğinde o satır çalışmadan durur. Devre, dünya ve öteki kartlar da aynı simüle edilmiş anda durur.
- Kart beklerken zamanı da durur: devam edince çizim, kaldığı andan sürer.
- **Adım**, herhangi bir görevin vardığı bir sonraki satırda durur. Satır bilgisinde çağrı ve dönüş olmadığından üç adım düğmesi aynı işi yapar.
- Kesme işleyicileri (`attachInterrupt`, zamanlayıcılar) durmaz.
- Değişkenler, yazmaçlar, bellek ve çağrı yığını Uno / Nano'nunki gibi gösterilmez.
- Satır çağrıları gelmeden önce derlenen bir çizim durmaz: **Karta yükle ve çalıştır** ile yeniden derleyin.

ESP32'nin donanım uyumlu modunda kesme noktası yoktur.

API'de `debug.breakpoints`, `debug.state`, `debug.continue` ve `debug.step` aynı işi görür. `sim.step` bir kesme noktasında biter ve durduğu yeri `break` alanında söyler.

## ESP32 nasıl çalışır?

ESP32 kodu (çizim) bilgisayarınızda MSVC ile (Linux'ta g++ ile) yerel olarak derlenir ve devreyle eş zamanlı çalışır. İlk derleme biraz uzun sürer, çünkü ESP32 donanım katmanı da kurulur; sonraki derlemeler önbellekten hızlı gelir.

Desteklenenler:

- `pinMode`, `digitalRead/Write`, `attachInterrupt`
- `analogRead` (zayıflatma ve çözünürlük ayarlarıyla), `analogWrite`, `ledc*` PWM (`ledcFade…` ve `ledcOutputInvert` dahil), `dacWrite`, `touchRead`, `touchAttachInterrupt`, `sigmaDeltaAttach`, `tone`, `pulseIn`
- IDF sürücüleri: `driver/ledc.h`, `driver/adc.h`, `esp_adc_cal.h`
- `WiFiMulti`, `AsyncUDP`, `ArduinoOTA`; `WebServer`'da yol kalıpları (`UriBraces`, `UriGlob`, `UriRegex`), parola ve parçalı yanıt; `MD5Builder`, `SHA1Builder`, `SHA2Builder`, `SHA3Builder`, `HMACBuilder`, `PBKDF2_HMACBuilder`, `base64`
- Donanım zamanlayıcıları, `millis`, `micros`, gecikmeler
- FreeRTOS görevleri, kuyruklar, semaforlar, yazılım zamanlayıcıları (`xTimer…`), olay grupları, akış ve ileti tamponları; `esp_timer` ve `Ticker`
- `Serial`, `Wire` (I²C), `EEPROM`, `Servo` / `ESP32Servo`
- `WiFi` (dünya içinde sanal ağ; İnternet yok), BLE (temel özellikler), Bluetooth seri (`BluetoothSerial`), **Bluepad32** (PS5, PS4, Xbox kumandaları)
- **ESP-NOW** (`esp_now.h`): kartlar arasında yönlendiricisiz kısa mesajlar (en çok 250 bayt). Gerçek sürücüdeki gibi önce `WiFi.mode(WIFI_STA)`, sonra `esp_now_init()`; tek adrese gönderim yalnız `esp_now_add_peer` ile eklenen eşe yapılır (yayın adresi FF:FF:FF:FF:FF:FF de eş olarak eklenir). Çerçeveler dünyanın radyo ortamında mesafe, duvar ve sönümlenmeyle iletilir. Tek adrese gönderim alındı onayı beklenip 7 kez yeniden denenir, gönderme geri çağrısı başarıyı ya da başarısızlığı bildirir. Yayın her zaman başarılı sayılır. ESP-IDF 4 ve 5 geri çağrı biçimlerinin ikisi de olur.
- **Yalıtım:** hızlı modda her çizim kendi korumalı sürecinde çalışır. Ağa ve dosyalarınıza erişemez. Çizim çökse ya da sürecini kapatsa bile uygulama açık kalır, yalnızca o kart yeniden başlar ve olay günlüğü nedenini yazar. Başkasından aldığınız bir projenin ESP32 kodu da böylece bilgisayarınıza dokunamaz. Korumalı süreç kurulamazsa (çizimin süreç sunucusu yoksa ya da Windows korumalı alanı vermezse) olay günlüğü bunu ve çizimin nerede çalıştığını yazar; internetten ya da başka bir bilgisayardan gelmiş ve güvenmediğiniz bir dosyanın çizimi o zaman hiç çalışmaz, kart kapalı kalır. Dünya çalışırken kartı seçin: denetçisi her çiziminin nerede çalıştığını söyler (korumalı alanda, kendi sürecinde, öykünücüde ya da uygulamanın içinde; sonuncusu uyarı rengiyle).
- **Bellek bütçesi:** hızlı mod bilgisayarın belleğinde çalışır; çizimin `malloc`/`new` ayırmaları ve görev yığınları gerçek kartın yığınından sayılır (`ESP.getFreeHeap()` de buna göre düşer). Çizim gerçek bir ESP32'nin ~289 KB'lık boş yığınına yaklaşınca ve aşınca olay günlüğü uyarır: kartta orada bellek biterdi.

- `SPI`: SPI cihazları (MCP3008 ADC, SPI'lı BMP280 …) devredeki SPI veri yoluna bağlanır.

## Gerçek ESP32 kartı: iki çalışma modu

ESP32 kartının denetçisinde **Çalışma modu** iki seçeneklidir. Kod sayfasında kart seçicinin yanındaki rozet hedef kartın modunu her zaman gösterir (**Hızlı simülasyon**, **Donanım uyumlu**; Arduino kartlarında **AVR emülasyonu**); projedeki ya da dünyadaki ESP32'de rozete tıklamak öbür moda geçirir (geri alınabilir, simülasyon çalışıyorsa sonraki başlatmada geçerli olur):

- **hızlı simülasyon** (varsayılan): yukarıda anlatılan yol. Çok sayıda ESP32'li sahneler ve hızlı deneme için.
- **donanım uyumlu**: çizim, Espressif'in gerçek ESP32 araç zinciriyle (Arduino-ESP32 3.3.13, `xtensa-esp32-elf-gcc`) derlenir; çıktı gerçek karta yüklenebilir. Devre simülasyonunda bu yazılım, yongaya gidecek hâliyle, RobotWin'in kendi Xtensa emülatöründe çalışır: iki çekirdek, FreeRTOS, ROM ve yazmaç düzeyinde GPIO, LEDC (PWM), ADC, DAC, dokunma pinleri, zamanlayıcılar, bekçiler, Serial, Serial1 ve Serial2 (iki yönde), I2C (Wire) ve SPI, karta bağlı modüllerle; böylece `analogRead` gerçek yonganın verdiği kodları verir (0 V yakınındaki ölü bölgesi, 3,1 V yakınındaki bükülmesiyle) ve seri monitör gerçek UART'ın tuttuğu hızı gösterir (115200 için 115942). Değişiklikten sonraki ilk çalıştırma çizimi arka planda gerçek yonga için derler ve bu arada hızlı modda çalışır; sonraki çalıştırma emülatördedir. Olay günlüğü hangi motorun çalıştığını yazar. Dünya simülasyonunda da aynısı geçerli. Henüz modellenmeyenler: Wi-Fi/BLE ve kamera; bunları kullanan bir çizim (WiFi.h, esp_now.h, BLEDevice.h, esp_camera.h …) hızlı modda çalışır ve olay günlüğü nedenini yazar.

Hangi modda olursanız olun, Kod sayfasında ESP32 seçiliyken **Gerçek kart** menüsü şunları yapar:

1. **ESP32 araç zincirini kur**: yalnız ilk seferde. Yaklaşık 1,3 GB indirilir, kurulu hali 4 GB'dir. RobotWin'in kendi klasörüne kurulur, Arduino IDE'nize dokunmaz.
2. **Gerçek kart için derle**: hatalar çizimin satırlarında gösterilir; durum satırı flaş ve RAM kullanımını yazar.
3. **Gerçek karta yükle → COMx**: USB kablosuyla bağlı kart listelenir; seçince çizim derlenip `esptool` ile yazılır. Kart yükleme kipine kendiliğinden geçer; geçmezse yükleme sırasında kartın BOOT düğmesine basılı tutun.
4. **Birleşik imajı (.bin) dışa aktar**: önyükleyici, bölüm tablosu ve uygulama tek dosyada; web tabanlı yükleyiciler ya da `esptool` ile 0x0 adresine yazılır.

**Kumandalı çizimler (Bluepad32):** `#include <Bluepad32.h>` içeren bir çizim gerçek kart için Bluepad32'nin kendi Arduino-ESP32 çekirdeğiyle derlenir (Bluepad32 4.1.0, Ricardo Quesada; içinde BTstack). Menüdeki **Bluepad32 çekirdeğini kur** onu bir kez indirir (yaklaşık 800 MB, kurulu hali 2,7 GB; ayrı ve kısa bir klasöre, çünkü bu çekirdek derleyiciye 180 kadar başlık yolu verir ve uzun bir klasörde Windows'un komut satırı sınırını aşar). Sonra **Gerçek kart için derle** ve **Gerçek karta yükle** bu çekirdeği kendiliğinden seçer. Bu çekirdek Arduino-ESP32'nin 2.x sürümüne dayandığı için RobotWin derlerken çizimin dosyasının başına küçük bir uyum başlığı ekler: `ledcAttach(pin, …)` ve `ledcWrite(pin, …)` gibi 3.x çağrıları pin başına bir kanalla 2.x çağrılarına gider. Çiziminizi değiştirmeniz gerekmez ve hata iletileri yine kendi satır numaralarınızı gösterir. Birleşik imaj bu çekirdekte üretilmez; yükleme menüsü dört dosyayı ayrı ayrı yazar, emülatör için RobotWin onları kendi adreslerine dizip tek imaj yapar. Donanım uyumlu modda Bluepad32'li kart yazılımın kendi Bluepad32'si ve BTstack'iyle emülatörde çalışır: DualShock 4, DualSense ve Xbox kumandaları gerçek gibi bulunur, eşleşir ve raporlarını gönderir.

**Hızlı modda derlenmeyen çizimler:** hızlı mod bir kütüphaneyi derleyemezse (FastLED 3.10'un yalnız GCC'ye yazılmış kodu, hızlı modda olmayan bir IDF başlığı), kart kendiliğinden donanım uyumlu modda çalışır: gerçek yonga derlemesi önbellekteyse hemen, değilse arka planda derlenir ve bir sonraki çalıştırmada kullanılır. Olaylar nedenini yazar ("Hızlı mod bu çizimi derleyemiyor (…)"). Hızlı modun başarısızlığı aynı çizim, HAL ve kütüphaneler için hatırlanır; çizim değişmedikçe yeniden denenmez. Bunun için ESP32 araç zinciri kurulu olmalı ve çizim emülatörün desteklediği çevre birimlerini kullanmalıdır.

İki modun ayrıntılı planı ve emülatörün aşamaları: [ESP32'nin iki çalışma modu](../gelistirici/ESP32_MODLARI.md).

### ESP32 uyumluluğu

**CAN veriyolu:** iki yol var. **MCP2515 CAN Modülü** (denetleyici, 8 ya da 16 MHz kristal, TJA1050 alıcı-verici) SPI'dan sürülür; Uno, Nano, ESP32, Pico ve STM32 kartlarında aynı. ESP32'nin kendi CAN denetleyicisi (TWAI) ESP-IDF'in `driver/twai.h` API'siyle kullanılır: `twai_driver_install`, `twai_start`, `twai_transmit`, `twai_receive`, `twai_get_status_info`, `twai_read_alerts`; kartın TX ve RX pinleri bir **SN65HVD230 CAN Alıcı-Verici Modülü**'nün CTX ve CRX pinlerine bağlanır. CANH'leri ve CANL'leri birbirine bağlı modüller aynı hattadır:

- çerçeve, bit doldurmasıyla birlikte bitlerinin göndericinin hızında sürdüğü kadar sürer (500 kbit/s'de 3 baytlık bir çerçeve ≈ 140 µs);
- aynı anda gönderenlerden en düşük kimlikli olan kazanır (tahkim), öbürü arkasından gider;
- çerçeveyi aynı hızdaki öbür düğümler alır; hiçbiri onaylamazsa (yalnız düğüm, farklı hız, hepsi yalnız dinlemede) gönderen ACK hatası görür, hata sayacı 8 artar (128'de durur) ve yeniden dener (MCP2515'in tek atış modu ve TWAI'nin onaysız modu hariç);
- MCP2515'in modları (yapılandırma, normal, uyku, geri döngü, yalnız dinleme), CNF1–3'ten bit zamanlaması, maskeler, altı süzgeç ve taşmada RXB1'e geçiş; TWAI'nin kabul süzgeci, gönderme ve alma kuyrukları;
- MCP2515'in INT pini, etkin bir kesme bekledikçe (`CANINTE`, `CANINTF`) alçaktır; `attachInterrupt` ile ya da `digitalRead` ile izlenir.

Doğrulama (`CanBusTests`): çerçevenin doldurulmuş bit sayısı ve süresi; tahkim; yalnız düğümde ACK hatası ve hata sayacı; hız ve süzgeç uyuşmazlığı; iki ESP32 iki MCP2515 üzerinden sırayla 14 çerçeve; ESP32'nin TWAI'si ile öbür karttaki MCP2515 karşılıklı.

**ESP-IDF projeleri:** Arduino'suz, ESP-IDF'in kendi API'siyle (`app_main`, `gpio_set_level`, FreeRTOS) yazılıp `idf.py build` ile derlenmiş bir program da çalışır. ESP32 kartının `firmware` parametresine projenin klasörünü, build klasöründeki project_description.json dosyasını ya da `.elf`'in kendisini yazın; RobotWin programın ELF'ini (ve yanında `flash_image.bin` ya da `<ad>.merged.bin` varsa birleşik flash görüntüsünü) Xtensa emülatöründe gerçek yonganın çalıştıracağı gibi çalıştırır. API'de `firmware.set {board, path}` aynı yolları alır. CI, `tools/espidf/hello` projesini Espressif'in resmi kalıbında derleyip emülatörde koşturur (`RealIdfTests`): `app_main` çalışır, `printf` satırları UART0'dan çıkar, GPIO2 100 ms'de bir yanıp söner. ESP-IDF'in varsayılan ayarlarıyla derlenen programlar newlib'in stdio'sunu yonganın ROM'undan kullanır; emülatör bunları ESP-IDF'in kurduğu ROM ELF'inden (`esp-rom-elfs`'teki `esp32_rev300_rom.elf`) yonganın kendi kodu olarak çalıştırır. Dosya `~/.espressif/tools/esp-rom-elfs` altında (ya da `IDF_TOOLS_PATH`'te) kendiliğinden bulunur; başka bir yerdeyse `RW_ESP32_ROM_ELF` ortam değişkenine yazın.

Arduino'daki tablo gibi: her özelliğin iki modda çalışıp çalışmadığı, neyle denendiği ve bilinen sınırı. Hızlı mod çizimi MSVC ile bilgisayar için derler (Visual Studio C++ araçları gerekir); donanım uyumlu mod Espressif'in araç zinciriyle (Arduino-ESP32 3.3.13) gerçek yonga için derler ve kendi Xtensa emülatörümüzde çalıştırır. "Test" sütunundaki sınıflar `CoreSim/tests/RobotTwin.CoreSim.Tests` içindedir; donanım uyumlu satırların çoğu gerçek bir yazılımla (`RW_ESP32_…_ELF`) koşar ve araç zinciri yoksa **atlandı** olarak raporlanır (bkz. [Testler](../gelistirici/TESTLER.md)). İki modun aynı şablonda verdiği sonuçlar `--esp32-compare rapor.md` ile karşılaştırılır.

| Özellik | Hızlı mod | Donanım uyumlu | Nasıl denendi | Bilinen sınır |
| --- | --- | --- | --- | --- |
| GPIO, `attachInterrupt` | ✓ | ✓ (GPIO matrisi, Schmitt girişi, IDF'nin GPIO ISR hizmeti; RTC pedlerinin çekme dirençleri RTC_IO yazmaçlarından) | `Esp32EmulatedBoardTests`: GPIO4'teki on yükselen kenar tam sayılır; `Esp32SocPeripheralTests`: GPIO4'ün çekmesi | |
| GPIO yazmaçları (`GPIO.out_w1ts` …), port yazmacı işaretçileri | ✓ | ✓ | `Esp32Tests`: OneWire'ın ve BusIO'nun yolu | hızlı modda işaretçiyle yazılan, çizimin sonraki HAL çağrısında pine geçer |
| `analogRead` (ADC) | ✓ (ideal doğru) | ✓ (Espressif'in karakterizasyonu) | dimmer 10k/4,7k bölücüyü 5 mV içinde okur | iki mod aynı gerilimde farklı ham kod verir (hızlı mod 1,0 V → 1241); kalibre gerilim aynıdır |
| `ledc*`, `analogWrite`, `Servo` | ✓ | ✓ (LEDC yazmaçları, donanım geçişi) | dimmer 5 kHz PWM; servo darbeleri kütüphanenin tikleriyle; `SketchDriverTests`: solma süresi, ters çıkış | solmayı donanım yürütür: çizim beklemez, bitince kesme gelir |
| `dacWrite`, `touchRead`, `touchAttachInterrupt` | ✓ | ✓ | dokunmadan 75, parmakla 13; kesme dokununca ve bırakınca gelir | değerler IDF'nin 10 ms'lik yazılım süzgecinden geçer; ilk `touchRead` ölçümü bekler |
| `Serial` (UART0–2) | ✓ (pinlerde bit bit) | ✓ (FIFO, baud hızı; pinlerde bit bit: GPIO matrisi ya da IO_MUX'un UART işlevi) | yankı yazılımı FIFO'dan uzun satır basar; UART2 9600 baud; `UartPinTests`: IO17'den IO16'ya tel 8 karakteri 8,3 ms'de geri getirir, ESP32 ile Pico çapraz tellerle konuşur, GPS'in NMEA'sı telden okunur | hızlı modda `begin()`'in pinleri ve çerçevesi (`SERIAL_8N1` …) kullanılır; TX pini UART'ındır |
| `Wire` (I²C) | ✓ | ✓ | tarama, yinelenen START, 32 baytlık FIFO'yu aşan 40 bayt, olmayan modülden NACK | |
| `SPI` | ✓ | ✓ | bayt, 16 bitlik sözcük, 40 baytlık tampon; seçili değilken 0xFF | |
| RMT (NeoPixel) | ✓ | ✓ | `rgbLedWrite`, `rmtWrite`, Adafruit_NeoPixel baytları | |
| PCNT (enkoder) | ✓ | ✓ | JGA25 enkoderin ×4 dördün çözümü kenarı kenarına; 100'deki izleme noktası | |
| MCPWM | ✓ | ✓ | 20 kHz tümleyen çift, 2 µs ölü zaman (%26 / %66); olay geri çağrıları (`on_empty`, `on_full`, `on_stop`, `on_reach`) kendi tiklerinde: 100 ms'de 10 kHz'lik zamanlayıcının 1000 sıfırı, aşağı-yukarı sayanın iki kez geçilen karşılaştırması | eşitleme ve taşıyıcı yok |
| MCPWM arıza ve fren (`driver/mcpwm_fault.h`) | ✓ | ✓ (FAULT_DETECT, FH_CFG0/1, FH_STATUS, kesmeler) | `Esp32Tests`: GPIO4'teki etkin-düşük arıza iki operatörü tek seferlik frenler, biri arıza gidince kurtarılır; yazılım arızasıyla gerçek yonga derlemesi aynı sonucu verir | döngü-döngü fren arıza bitince hemen bırakır (yongada bir sonraki sıfırda/tepede) |
| Eski MCPWM sürücüsü (`driver/mcpwm.h`: `mcpwm_init`, `mcpwm_set_duty`, ölü zaman, yakalama) | ✓ | ✓ (IDF'nin eski sürücüsü) | `Esp32Tests`: üç zamanlayıcının beş çıkışı ve yakalama; gerçek yonga derlemesiyle iki modda aynı frekans ve görev oranları (aşağı-yukarı sayımda 2 kHz istek 1002 Hz verir: sürücü tepeyi `res/f − 1` yazar) | taşıyıcı, arıza, eşitleme yok; yenisiyle birlikte kullanılamaz (yongada da) |
| MCPWM yakalama (`driver/mcpwm_cap.h`) | ✓ (devrenin kenarları kendi zamanlarında) | ✓ (yakalama zamanlayıcısı, kanallar, kesme) | `Esp32Tests`: 2 kHz %30 dış sinyal ve çipin kendi 1 kHz %25 LEDC'si; gerçek yonga derlemesiyle iki modda aynı: 80 MHz, periyot 80000, yüksek 20000 tik | donanım uyumlu modda dış kenarlar kartın devre örneklemesi kadar kesin |
| MCPWM eşitleme ve taşıyıcı (`driver/mcpwm_sync.h`, `mcpwm_operator_apply_carrier`) | ✓ | ✓ (TIMERn_SYNC, TIMER_SYNCI_CFG, CARRIERn_CFG) | `Esp32PcntTests`, `Esp32SocPeripheralTests`: B zamanlayıcısı A'nın sıfırıyla 250 fazına yüklenir, B'nin sıfırı A'nınkinden 750 µs sonra; yazılımla ve GPIO'dan eşitleme, yakalama zamanlayıcısı da; 1 MHz taşıyıcı %50'lik PWM'i %25,1'e kıyar. Gerçek yonga derlemesiyle iki mod aynı sayıları verir; IDF 5.5 grup saatini 80 MHz seçtiği için 625 kHz'in altındaki taşıyıcıyı gerçek sürücü gibi reddeder. Devre çıkışı frekans ve görev oranı olarak gördüğünden eşitleme olayların ve yakalamanın zamanını, aynı periyottaki zamanlayıcıların fazını belirler; taşıyıcılı çıkış taşıyıcının frekansında, PWM periyodu boyunca ortalama görev oranıyla gelir. |
| FreeRTOS (görev, kuyruk, semafor) | ✓ | ✓ (iki çekirdek, çekirdekler arası kesme) | dimmer ve bütün donanım yazılımları | |
| Yazılım zamanlayıcıları (`esp_timer`, `Ticker`, `xTimer`), olay grubu, akış ve ileti tamponu | ✓ (kendi mikrosaniyesinde, beklemeyen bir `loop()`'un yanında da) | ✓ (yazılımın kendi çekirdeği) | `SketchTimerTests`; gerçek yonga derlemesiyle iki modda aynı satır | `ESP_TIMER_ISR` yok (Arduino-ESP32'nin derlemesinde de yok) |
| Bekçi köpekleri, panik | ✓ (görev bekçisi, `enableLoopWDT`; simüle zamanda, IDF'nin iletileriyle; `abort()`, tutmayan `assert` ve `configASSERT` da) | ✓ (kesme ve görev bekçisi) | kesmeler kapalı sonsuz döngü: kesme bekçisi, panik raporu, `SW_CPU_RESET`, çizim yeniden başlar | hızlı modda kesme bekçisi yok (kesmeler bilgisayarda kapatılamaz) |
| Derin / hafif uyku | ✓ | ✓ | iki kez 200 ms derin uyku, `RTC_DATA_ATTR` korunur; hafif uykuda 0,5 s, GPIO4 ile hemen uyanış; `SketchDriverTests`: zamanlayıcı, EXT0, EXT1 (biri 1, hepsi 0) ve dokunma, uyandıran bacağın numarasıyla | EXT0 ve EXT1 yalnız RTC bacaklarında; bacağın çekme direnci uykuda da tutar |
| RTC belleği (`RTC_DATA_ATTR`, `RTC_NOINIT_ATTR`) ve yonganın saati (`time`, `gettimeofday`, `settimeofday`, `localtime`, `setenv("TZ")`, SNTP) | ✓ (simüle zamanda; enerji gelince 1970'ten başlar) | ✓ (yazılımın kendi newlib'i) | `SketchClockTests`: derin uykular ve `ESP.restart()` boyunca sayaç ile saat; gerçek yonga derlemesiyle iki modda aynı satırlar | |
| Besleme akımı radyolarla | ✓ | ✓ | `Esp32RadioCurrentTests`: radyosuz 80 mA, Wi-Fi açıkken +50, Bluetooth denetleyicisi (BLE ya da Classic) açıkken +50, ikisi birden +100 mA; kapanınca geri iner (donanım uyumlu modda sürücülerin kendi durumundan) | ortalama akım: TX patlamalarının anlık tepesi (≈240 mA) değil |
| Preferences (NVS), EEPROM, kayıtlı Wi-Fi ağı | ✓ (kartın flash'ında: `ESP.restart()`, bekçi sıfırlaması ve derin uykudan sonra yerinde; NVS'nin 15 karakterlik ad ve tür kuralları) | ✓ | `Esp32SpiWdtTests`: açılış sayacı, EEPROM'a işlenen bayt ve `WiFi.begin`'in kaydettiği ağ üç yeniden başlatmada; `Esp32FlashKeepingTests`: dünya durdurulup kaydedilip yeniden açılınca sayaç ve dosya kaldığı yerden sürer, yeni yükleme veri bölümlerini silmez | flash dünyayla saklanır (kart kapatılıp açılmış gibi); denetçideki **Flash'ı sil** kartı ilk günkü haline getirir |
| LittleFS, SPIFFS | ✓ (kartın flash'ındaki veri bölümünde: biçimlendirilmemiş bölüm `begin(true)` olmadan bağlanmaz, LittleFS'te klasörler ve 63 karakterlik adlar, SPIFFS düz ve 31 karakter; `WebServer::streamFile` ve `serveStatic`) | ✓ | `Esp32SpiWdtTests`: klasör kuralı, ekleme, dizin, yeniden başlatmada dosya sayacı; `Esp32RadioTests`: LittleFS'ten `serveStatic` | `readString()` dosya sonunda akış zaman aşımını (1 s) bekler, çekirdekteki gibi |
| Wi-Fi istasyon ve softAP, UDP, TCP | ✓ (dünyanın sanal ağı) | ✓ (yazılımın kendi lwIP'si) | DHCP, iki yönde UDP, TCP istemci ve sunucu; softAP'ye katılan istasyon | internet, dünyanın **İnternet Sunucusu**dur (MQTT, HTTP, NTP, DNS) |
| `WebServer`, `DNSServer` | ✓ (dünyanın TCP ve UDP'si üzerinde) | ✓ (çekirdeğin kütüphaneleri) | `Esp32RadioTests`: softAP'deki sunucuya bir istasyon GET, form POST, 404, Basic kimlik doğrulama (ve 401), parçalı yanıt gönderir; DNS sorusuna adres döner | hızlı modda Digest kimlik doğrulama yok |
| ESP-NOW | ✓ | ✓ (kapalı libespnow'un API'si, dünyanın radyo ortamı) | `Esp32RadioTests`; *esp32-espnow* şablonu iki modda 29 seri satırda birebir aynı | |
| mDNS (`ESPmDNS`) | ✓ (ad ve servis kaydı ortamda) | ✓ (yazılımın kendi yanıtlayıcısı, ortamın çoklu yayını) | `Esp32RadioTests`; *esp32-mdns* şablonu iki modda ve kartlar ayrı modlardayken aynı | |
| BLE (`BLEDevice`) | ✓ | ✓ (yazılımın kendi Bluedroid'i, emülatörün HCI denetleyicisi üzerinde: tarama, yayın, GATT sunucusu ve istemcisi, bildirimler) | `Esp32RadioTests`, `Esp32BleEmulatorTests`: gerçek yonga yazılımının tarayıcısı işaretçiyi bulur; sunucu ve istemci iki modun her eşleşmesinde bağlanır, okur, yazar, bildirim alır | Bluepad32 donanım uyumlu modda henüz yok (hızlı modda çalışır) |
| Bluetooth seri (`BluetoothSerial`, SPP) | ✓ (dünyanın radyosunda: köle adıyla görünür; ana cihaz onu adıyla Bluedroid'in sorgusunda bulur (EIR'lı bir ESP32'yi ilk sorgu treninde, 1,28 s; EIR'sız bir modülü 20,48 s'lik sorgu bitip adı sorulunca, yaklaşık 21 s) ya da adresiyle; kimse yoksa `connect()` 32 s'de vazgeçer; baytlar sırayla, bir bağlantı olayı ve hava süreleri kadar sonra varır; menzil dışında denetim süresi dolunca bağlantı kopar; `setPin()` PIN isteyen bir modülle eski usul eşleşmenin PIN'idir (verilmezse eşleşme olmaz); `register_callback` olayları, `onData`) | ✓ (yazılımın kendi Bluedroid'i emülatörün BR/EDR denetleyicisinde: sorgu (EIR), sayfalama, Güvenli Basit Eşleştirme (Just Works) ya da PIN, şifreleme; karşı tarafın L2CAP'ı, SDP'si ve RFCOMM'u (PN, MSC, krediler) dünyanın seri bağlantısına bağlı: hızlı moddaki kartlar, HC-05 modülleri, öbür emüle kartlar) | `Esp32RadioTests`: ana cihaz köleyi adıyla 1,28 s'de bulur, bir satır gider, yankısı birkaç bağlantı olayında döner; olmayan bir ad 32 s'de başarısız olur. `BtClassicControllerTests`: sorgu, sayfalama, SSP, SDP kaydı ve RFCOMM çerçeveleri (FCS'leriyle) TS 07.10'daki gibi; PIN'li modül; yanıtsız PIN'de 30 s'lik LMP zaman aşımı. `Esp32BtClassicEmulatorTests` (gerçek yonga derlemesiyle): gerçek yazılımlı köle ve ana cihaz hızlı moddaki eşleriyle ve birbirleriyle; gerçek yazılımlı ana cihaz bir HC-05'e PIN'iyle bağlanır, yanlış PIN'de bağlanamaz | `discover()` yok (hızlı mod); Güvenli Basit Eşleştirmede karşı taraf hep girişsiz ve çıkışsızdır (Just Works) |
| NimBLE-Arduino (`NimBLEDevice`) | ✓ (2.6.0'ın API'si ve varsayılanları: yayın yalnız bayraklarla başlar, tarama pasif ve kopya süzgeçli, okuma `onRead()`'e sorulur, yazma `onWrite()`'a, CCCD `onSubscribe()`'a gider; istemci bağlanma, MTU değişimi ve keşif için gerçek gibi bekler; güvenlik ve genişletilmiş yayın yok) | ✓ (NimBLE'ın kendi ana makine yığını, emülatörün HCI denetleyicisi üzerinde: tarama, yayın, GATT sunucusu; sunucunun tablosunu emülatör bir istemci bağlanınca ATT ile bulur, istemci bu sırada bir gerçek istemcinin keşfi gibi bekler) | kütüphane matrisi: NimBLE taraması işaretçiyi bulur; NimBLE sunucusuna yanındaki hızlı moddaki `BLEClient` bağlanır, okur, yazar, bildirim alır; `BleAttDiscoveryTests`: denetleyicinin ATT keşfi; `Esp32NimbleTests`: hızlı modda iki NimBLE kartı (bulma, okuma, yazma, abonelik, bildirim) ve pasif/etkin tarama | |
| Bluepad32 (PS4 / PS5 / Xbox kumandası) | ✓ | ✓ (yazılımın kendi Bluepad32'si ve BTstack'i emülatörün BR/EDR denetleyicisinde: dönemli sorgu ve sınıf süzgeci, PnP kaydı (Sony / Microsoft, ürün kimliği), HID kanalları, Güvenli Basit Eşleştirme, DualShock 4'ün 0x01/0x11, DualSense'in 0x01/0x31 raporları, kalibrasyon ve donanım yazılımı özellik raporları, çıkış raporundan ışık çubuğu, titreşim ve oyuncu LED'leri; Xbox kumandasının SDP'den okunan HID betimleyicisi (yazılım 4.8), 16 bit çubuklu 0x01 raporu, 0x03 titreşimi; eşli kumanda açılınca ana makineyi kendisi arar, önce kimlik doğrulayıp şifreler) | `GamepadCarTests`; *ps5-car* ve *ps5-plane* şablonlarının çizimleri Bluepad32 4.1.0 ile derlendi (718 / 749 KB); `Esp32Bluepad32EmulatorTests` (gerçek yonga derlemesiyle): üç modelle eşleşme, model ve PnP kimlikleri, çubuk/tetik/düğme değerleri Bluepad32'nin birimlerinde, ışık ve titreşim, kapatınca ayrılma, açınca eşli yeniden bağlanma | gerçek kartta denenmedi (elde kart yok); emülatörde BLE kumandaları yok |
| SHA ve AES hızlandırıcıları (mbedTLS) | — (mbedTLS yok) | ✓ (SHA-1/256/384/512, AES-128/192/256) | `Esp32SocPeripheralTests`; gerçek yonga derlemesiyle FIPS test vektörleri (çok bloklu SHA, AES şifreleme ve çözme) | |
| RSA (MPI) hızlandırıcısı (mbedTLS büyük sayıları) | — (mbedTLS yok) | ✓ (Montgomery çarpımı, düz çarpım, modüler üs; 4096 bite kadar) | `Esp32SocPeripheralTests`; gerçek yonga derlemesiyle 300/1024/2048 bitlik `exp_mod`, büyük çarpım ve ters | |
| TLS | — | — | | henüz yok (dünyada TLS konuşan bir sunucu yok) |
| Kayan nokta (FPU) | ✓ | ✓ (tek duyarlıklı FPU; bölme, karekök, 1/x ve 1/√x de) | `XtensaCoreTests`; gerçek yonga derlemesiyle `a / b`, `sqrtf`, `sinf`, `cosf`, `powf`, `atan2f`, `expf`, `logf`, `double` bölme, `printf("%f")`, `String(float)` | |
| MAC16 (16 bitlik çarp-topla) | ✓ | ✓ (40 bitlik birikeç, M0–M3 ve otomatik artan yüklemeleri) | `XtensaCoreTests`: GCC'nin `mula.aa.ll`'si ve esp-dsp'nin `mula.dd.ll.ldinc` biçimi | |
| Kesme noktası, adım adım | ✓ (satır başında durur; devre ve dünya aynı anda durur; adım: bir sonraki satır; değişken ve yazmaç yok) | — | `Esp32BreakpointTests` (yalıtılmış süreçte ve aynı süreçte; API ile); uygulamada `--fault debug-e2e-fast` | donanım uyumlu modda yok |
| Gerçek karta yükleme | ✓ | ✓ | **Gerçek karta yükle → COMx** | |

#### Üçüncü taraf kütüphaneler

Popüler Arduino kütüphanelerinin her biri kendi küçük çizimiyle iki modda derlendi ve boş bir ESP32 DevKitC üzerinde (başka parça bağlı değilken) birkaç saniye çalıştırıldı: tabloda denenen sürüm, iki modda derlenip beklenen satırı basıp basmadığı ve bastığı var. Duyarga, ekran ya da okuyucu kütüphaneleri parça takılı olmadığında söylemeleri gerekeni söyler (bulunamadı, NaN, 0 aygıt); ağ kütüphaneleri dünyanın sanal ağına katılır, ama dünyada aracı ya da saat sunucusu yoktur. Tablo `--esp32-libs rapor.md --esp32-libroot klasör` ile yeniden üretilir (bkz. [Araçlar](../gelistirici/ARACLAR.md)); kütüphaneler klasöre arduino-cli ile kurulur.

| Kütüphane | Sürüm | Hızlı mod | Donanım uyumlu | Bastığı | Not |
| --- | --- | --- | --- | --- | --- |
| Arduino-ESP32 2.x çağrıları | — | ✓ | ✓ | `duty=512 freq=5000 ticks=10` | çekirdek 2.x için yazılmış çizim (bkz. Çekirdek sürümleri) |
| `esp_timer` ve `Ticker` (çekirdek) | — | ✓ | ✓ | `geciken=10,6 ticker=45,1,4 tik=95` | 1 ms'lik zamanlayıcı beklemeyen bir döngünün yanında; 4,5 ms süren bir çağrıdan sonra kaçanlar ardı ardına gelir ya da atlanır |
| FreeRTOS zamanlayıcı, olay grubu, tampon (çekirdek) | — | ✓ | ✓ | `sayi=5,0,7,4 bulusma=15:14 akis=8/abcdefgh+2` | `xTimer`, `xEventGroupSync`, akış ve ileti tamponları |
| ArduinoJson | 7.4.3 | ✓ | ✓ | `{"a":1,"b":[2,3],"c":4.5}` |  |
| PubSubClient | 2.8 | ✓ | ✓ | `wifi=1 connect=1 state=0 got=rw/test=merhaba` | dünyanın internet sunucusundaki MQTT aracısı: ad DNS ile çözülür, ileti aracıdan geri gelir |
| HTTPClient (çekirdek) | — | ✓ | ✓ | `get=200 unix=1 post=200 read=200 back=sicak=1` | dünyanın internet sunucusu; hızlı modda http:// (https:// donanım uyumlu modda) |
| PubSubClient (TLS, 8883) | 2.8 | ✓ | ✓ | `tls=1 connect=1 got=rw/tls=gizli` | `WiFiClientSecure` + `setInsecure()`: gerçek yongada mbedTLS el sıkışması; hızlı modda şifreleme atlanır |
| HTTPS (HTTPClient + `WiFiClientSecure`) | — | ✓ | ✓ | `https=200 unix=1` | 443'te TLS; gerçek yongada mbedTLS |
| BLE (`BLEDevice`, tarama) | — | ✓ | ✓ | `isaretci=1` | Bluedroid'in tarayıcısı; donanım uyumlu modda emülatörün HCI denetleyicisi üzerinden |
| NTP saati (çekirdek: `configTime`) | — | ✓ | ✓ | `ntp=1 year=2026` | pool.ntp.org dünyanın sunucusuna çözülür; iki modda da gerçek SNTP |
| RTC belleği, derin uyku (çekirdek) | — | ✓ | ✓ | `uyku=43 acilis=41 sifirlama=4 saat=1` | `RTC_DATA_ATTR` uykudan, `RTC_NOINIT_ATTR` yeniden başlatmadan da sağ çıkar |
| C saati ve takvimi (çekirdek) | — | ✓ | ✓ | `2024-03-31 01:59:59 CET` | yaz saati kuralı, `strftime`, `mktime`, `rand` |
| SNTP (çekirdek: `esp_sntp.h`) | — | ✓ | ✓ | `saat=1 bildirim=1` | ağdan önce başlatılan istemci saati arkada ayarlar |
| Uykudan uyanma: EXT0, EXT1, dokunma (çekirdek) | — | ✓ | ✓ | `0:000000000 4:000000000 3:200000000 3:102000000 5:000000000` | neden ve uyandıran bacaklar |
| Dokunma kesmesi (çekirdek) | — | ✓ | ✓ | `okuma=75,75 birakma=1,0 dokunma=2,1` | süzülmüş değer eşiği geçince |
| LEDC solma (çekirdek ve IDF sürücüsü) | — | ✓ | ✓ | `cekirdek=1,1,256,462` | 500 ms istenen solma tam adımlarla 461 ms sürer |
| Özet, HMAC, PBKDF2, base64 (çekirdek) | — | ✓ | ✓ | `90015098 a9993e36 f7bc83f430538424` | RFC 1321, 2104, 8018 ve FIPS 180 değerleri |
| WiFiMulti ve arka planda tarama (çekirdek) | — | ✓ | ✓ | `basla=-1 bulunan=1 durum=3 ag=RoboTwin-Lab` | |
| WebServer: yol kalıbı, parola, parçalı yanıt (çekirdek) | — | ✓ | ✓ | `200:5=ac 401 200:girdi` | iki kart arasında |
| Adafruit SSD1306 (+ GFX, BusIO) | 2.5.18 | ✓ | ✓ | `begin=1 w=128` | ekran takılı değil: çizim çalışır, I²C yanıtsız |
| DHT sensor library | 1.4.7 | ✓ | ✓ | NaN | duyarga takılı değil |
| DallasTemperature (+ OneWire) | 4.0.6 | ✓ | ✓ | 0 aygıt | duyarga takılı değil |
| AccelStepper | 1.64 | ✓ | ✓ | `pos=400` | 400 adım: hızlı 595 ms, donanım 598 ms |
| mbedTLS (SHA, AES) | — | — | ✓ | `s1=a9993e36 s256=c2a908d9 … aes=69c4e0d8` | FIPS test vektörleri; hızlı modda mbedTLS yok |
| mbedTLS (RSA, büyük sayılar) | — | — | ✓ | `e2048=26347 e1024=35466 inv=45654 … mul=17761` | Python'un `pow()` sonuçları; hızlı modda mbedTLS yok |
| FastLED | 3.10.10 | — | ✓ | `r0=255 g0=1` | 3.9.x hızlı modda da derlenir (3.9.13 denendi): FastLED kendi bilgisayar platformuyla, renkler simülasyonun RMT'siyle şeride gider. 3.10 ve sonrası GCC'ye yazılmış kendi standart kütüphanesiyle hızlı modda derlenmez; çizim kendiliğinden donanım uyumlu modda çalışır |
| TinyGPSPlus | 1.0.3 | ✓ | ✓ | `lat=48.1173 lng=11.5167 sats=8` | NMEA cümlelerinden konum |
| Bounce2 | 2.71 | ✓ | ✓ | `read=1` | çekme dirençli boştaki giriş |
| Adafruit MPU6050 | 2.2.9 | ✓ | ✓ | `begin=0` | duyarga takılı değil: bulunamaz |
| Adafruit BME280 | 2.3.0 | ✓ | ✓ | `begin=0` | duyarga takılı değil: bulunamaz |
| MFRC522 | 1.4.12 | ✓ | ✓ | `ver=FF` | okuyucu takılı değil |
| LiquidCrystal I2C | 1.1.2 | ✓ | ✓ | `ok=1` | kütüphane yalnız AVR'yi bildirir; ekran takılı değil |
| NewPing | 1.9.7 | ✓ | ✓ | `cm=0` | duyarga takılı değil: yankı yok |
| IRremote | 4.7.1 | ✓ | ✓ | `sent=1` | NEC gönderimi |
| PID | 1.2.0 | ✓ | ✓ | `out=10.03` | bir adım |
| NTPClient | 3.2.1 | ✓ | ✓ | `wifi=1 update=1` | dünyanın internet sunucusundaki NTP (10.0.0.1) |
| Keypad | 3.1.1 | ✓ | ✓ | `key=0` | tuş takımı takılı değil |
| RTClib | 2.1.4 | ✓ | ✓ | `begin=0 unix=1709209800 dow=4` | saat modülü takılı değil; tarih hesabı çalışır |
| HX711 | 0.7.5 | ✓ | ✓ | `ready=1 raw=0` | çevirici takılı değil, veri ucu aşağı çekili |
| U8g2 | 2.36.19 | ✓ | ✓ | `w=128` | ekran takılı değil: çizim çalışır |
| WiFiManager | 2.0.17 | ✓ | ✓ | `ok=1` | hızlı modda da: `esp_wifi.h` (kayıtlı ağ, ülke, bant genişliği), Wi-Fi olayları kendi görevlerinden (`WiFi.onEvent`), formla gönderilen dosya (güncelleme sayfası) ve `Update`; kayıtlı ağla `autoConnect` portal açmadan bağlanır. Güncelleme görüntüsü denetlenir (boyut, 0xE9 imzası) ama yazılmaz: yeniden başlatınca simülasyondaki çizim çalışır. Kayıtlı ağ yeniden başlatmada korunur |

- **Değişken boyutlu diziler:** `unsigned int uS[it];` gibi bildirimleri (NewPing, MFRC522, IRremote ve çizimin kendi kodu) ESP32'nin GCC'si alır, hızlı modun MSVC'si almaz. Hızlı mod derleyicinin gösterdiği bildirimi kapsamı bitince kendini bırakan bir diziyle yeniden yazar ve yeniden derler; kütüphane kendi klasöründen değil derleme klasöründeki kopyasından derlenir, kendisine dokunulmaz. Dizinin `sizeof`'unu alan dosya olduğu gibi kalır.
- **Ağ:** soketi Wi-Fi başlamadan açan çizim (`WiFi.begin` ya da `WiFi.mode` yokken `WiFiClient.connect`, `WiFiUDP.begin` …) gerçek yongada `assert failed: xQueueSemaphoreTake queue.c:1709` ile yeniden başlar (lwIP'nin çekirdek kilidi henüz yoktur); iki mod da öyle yapar. Önce Wi-Fi'yi başlatın.

#### Çekirdek sürümleri

Gerçek kart derlemesi Arduino-ESP32 3.3.13 ile yapılır; Bluepad32 kullanan çizim Bluepad32'nin 2.x tabanlı çekirdeğiyle. Hızlı mod iki kuşağın çağrılarını da alır. Çekirdek 2.x için yazılmış çizimler (örneklerin ve anlatımların çoğu) 3.x'te olmayan çağrılar yapar: LEDC kanalla (`ledcSetup`, `ledcAttachPin`, `ledcWrite(kanal, …)`), 2.x zamanlayıcıları (`timerBegin(0, 80, true)`, `timerAttachInterrupt(t, f, true)`, `timerAlarmWrite`, `timerAlarmEnable` / `Disable`) ve IDF 4.4'ün `esp_task_wdt_init(saniye, panik)`'i. Böyle bir çizim gerçek kart için derlenirken kendi dosyasına `rw_esp32_v2.h` eklenir; çağrılar 3.x çekirdeğinde hızlı moddaki gibi karşılanır: `ledcWrite` ve benzerleri, 3.x biçimiyle bağlanmış bir pin için pini, yoksa `ledcSetup` ile kurulan kanalı alır. Tabloda ilk satırdaki gibi iki mod aynı sonucu verir (`duty=512 freq=5000`, 10 ms'lik alarmla 105 ms'de 10 kesme). Tersi de vardır: Bluepad32'nin 2.x çekirdeğinde 3.x LEDC çağrıları `rw_esp32_v3.h` ile çalışır.

| Çağrı | Hızlı mod | Donanım uyumlu (3.3.13) | Not |
| --- | --- | --- | --- |
| 2.x LEDC (`ledcSetup`, `ledcAttachPin`, kanalla `ledcWrite` / `ledcRead` / `ledcWriteTone`) | ✓ | ✓ (`rw_esp32_v2.h`) | |
| 2.x zamanlayıcıları (`timerBegin(num, bölen, ileri)`, `timerAlarmWrite`, `timerAlarmEnable` / `Disable`) | ✓ | ✓ (`rw_esp32_v2.h`) | geri sayma (`countUp = false`) 3.x'te yok: ileri sayar |
| `esp_task_wdt_init(saniye, panik)` | ✓ | ✓ (`rw_esp32_v2.h`) | çalışan bekçiyi yeniden kurar, izlenen boşta görevleri kalır |
| `hallRead` | ✓ | — | 3.x çekirdeği hall duyargasını kaldırdı |
| `SYSTEM_EVENT_*` Wi-Fi olay adları | — | — | iki modda da 3.x adları: `ARDUINO_EVENT_*` |

## Raspberry Pi Pico (RP2040)

**Raspberry Pi Pico** kartı **Kartlar** altındadır. Çizimi ESP32'nin hızlı modundaki Arduino modeliyle, ama RP2040 olarak derlenir: çizim ve kütüphaneler Arduino-Pico'nun adlarını görür (`ARDUINO_ARCH_RP2040`, `LED_BUILTIN` = 25, `A0`–`A3` = GP26–29, `SDA`/`SCL` = 4/5, SPI 16–19). Pico'ya özgü olanlar gerçekteki gibidir:

- `analogRead()` varsayılan 10 bittir (`analogReadResolution(12)` ile 12), ADC doğrusaldır ve ADC_VREF'e (3,3 V) göre ölçer; ESP32'nin zayıflatma eğrisi yoktur.
- `delay(ms)` tam o kadar sürer (Pico'da FreeRTOS tiki yoktur), işlemci 133 MHz'dir, `setup()` açılıştan yaklaşık 20 ms sonra başlar.
- Zamanlayıcılar SDK'nındır: `add_alarm_in_us()`, `add_repeating_timer_ms()` ve alarm havuzları (16 alarm) kendi mikrosaniyelerinde kesme olarak çağırır; `Ticker` da vardır.
- İkinci çekirdek: çizimde `setup1()` ve `loop1()` varsa ikinci Cortex-M0+ çekirdeğinde ayrı çalışırlar.
- `analogWriteRange()` ve `analogWriteFreq()`: aralık PWM sayacının tepe değeridir (varsayılan 255, 1 kHz).
- Kartın kendisi: VBUS (USB) Schottky ile VSYS'e, RT6150 buck-boost VSYS'ten 3V3'e; 3V3_EN regülatörü kapatır, RUN sıfırlamadır; yerleşik yeşil LED GP25'te 470 Ω ile.

Doğruluğu `Rp2040Tests`: LED 2,7 mA çeker, 3V3'ün dörtte üçündeki potansiyometre A0'da 767 okunur, `delay(7)` 7 ms sürer, `loop1()` `loop()` ile yan yana 50 ms'de bir döner, 1000 aralıkta `analogWrite(250)` 20 kHz'de %25'tir. UART'lar pinlerdedir: `Serial1` GP0 (TX) / GP1 (RX), `Serial2` GP8 / GP9, `setTX()`/`setRX()` ile başka pinler; `Serial` USB'dir. Başlangıç sayfasındaki **Pico: İki Çekirdek** örneğinde çekirdek 0 GP26'daki potansiyometreyle GP15'teki LED'in parlaklığını ayarlar, çekirdek 1 yerleşik LED'i kendi başına yakıp söndürür; testte LED açıkken 4,9 mA, ortalaması %60 görev oranında 3,0 mA'dır. `analogWrite()` pini PWM'e kendisi bağlar, `pinMode()` gerekmez (kartta da öyle). **Raspberry Pi Pico W** de Kartlar altındadır: aynı kart ve pinler, yanında CYW43439 (2,4 GHz Wi-Fi). Çizimi Arduino-Pico'nun Pico W adlarını görür (`ARDUINO_RASPBERRY_PI_PICO_W`, `LED_BUILTIN` = 64: LED CYW43439'un GPIO0'ındadır), `WiFi.h` ESP32'dekiyle aynı biçimde dünyanın radyosuna bağlanır (modem, UDP/TCP, internet sunucusu) ve adresi Raspberry Pi'nin bloğundandır (28:CD:C1). Radyo açıkken kart yaklaşık 40 mA fazla çeker. Düz bir Pico'da kablosuz yoktur: aynı çizim ağ bulamaz. I²C (`Wire`, GP4/GP5) ve SPI (`SPI`, GP18 SCK, GP16 RX, GP19 TX, GP17 CS; `setSCK()` ve benzerleriyle başka pinler) modüllere varsayılan pinlerinden bağlanır.

### PIO

RP2040'ın PIO'su da vardır: iki blok, her birinde dört durum makinesi ve 32 komutluk bellek; komutlar veri sayfasındaki gibi çevrim çevrim, clk_sys'in (133 MHz) bölücüye bölünmüş hızında çalışır (JMP, WAIT, IN, OUT, PUSH, PULL, MOV, IRQ, SET; gecikme ve yan ayarlama (side-set), otomatik push/pull, FIFO birleştirme, sarma, kesmeler). pico-sdk'nın `hardware/pio.h` API'si ve kayıtları (`pio0->txf[sm]` gibi) vardır; pioasm'ın ürettiği `.pio.h` dosyası çizimin bir dosyası olarak eklenir ve olduğu gibi derlenir. Pinlerdeki kenarlar devreye kendi zamanlarında gider. Pin süren bir durum makinesi çizimle aynı anda çalışır: kenarları ve FIFO'ları tam zamanındadır, girişleri ise son bilinen seviyeleriyle görür (çizimin `digitalRead()`'i gibi). Yalnız pin okuyan bir durum makinesi (UART alıcısı, kodlayıcı) devrenin bir dilim gerisinden gelir ve her giriş kenarını kendi zamanında görür; çizime bıraktığı veri bir sonraki dilimde oradadır. Hem pin süren hem okuyan bir el sıkışma, bir dilimden kısa sürede yanıt bekliyorsa (MHz'te MISO okuyan bir SPI ana birimi gibi), girişleri bir dilim geç görür.

Doğruluğu `PioTests`: pico-examples'ın ws2812 programı GP2'de 800 kHz'de, bellekte 28. adreste (SDK yukarıdan doldurur), bölücü 16,625 (16.160), şerit dört rengi birebir yakar. uart_tx GP4'ten 115200 baud'da yollar, ESP32'nin UART'ı bit bit doğru çözer; ESP32'nin yanıtını uart_rx GP5'ten doğru okur, çerçeve hatası olmaz. İki komutluk bir sayaç PIO1'de 2078,125 bölücüyle IRQ 0'ı 1 kHz'de kaldırır, kesme işleyicisi 500 ms'de 501 kez çalışır. 1 ms'de bir FIFO'ya bakan bir çizim 115200 baud'da 8 derinlikli FIFO'yu taşırır ve karakter kaybeder, kartta da öyledir.

Pico W'nin Bluetooth'u da vardır: Arduino-Pico'nun `SerialBT`'si (Bluetooth Classic SPP), ESP32'nin `BluetoothSerial`'ıyla aynı radyo modelinde çalışır. `setName()` adı verir, adı verilmezse BTstack'teki gibi "PicoW Serial" ve kartın adresidir. `while (SerialBT)` bir istemci bağlıyken sürer. Testte bir ESP32 ana birim Pico W'yi adından bulur, bağlanır ve yolladığı metin büyük harfle geri döner (`Rp2040Tests`).

Pico W'nin BLE'si de vardır: Arduino-Pico'nun `BTstackLib`'i (`#include <BTstackLib.h>`; bildirim için `ble/att_server.h`'deki `att_server_notify()`). Sınıflar, geri çağrılar ve sıraları kütüphanenin kendisindeki gibidir, altlarındaki davranış BTstack'inkidir:

- `setup(name)` bayrakları ve adı 30 ms'de bir, bağlanılabilir olarak yayınlar. Bir bağlantı yayını durdurur, bağlantı kopunca yayın yeniden başlar.
- `bleStartScanning()` BTstack'in varsayılanıyla etkin tarar: 300 ms'de bir 30 ms'lik pencere. Duyulan her yayın ve tarama yanıtı ayrı ayrı bildirilir.
- GATT istemcisi aynı anda tek iş yapar: biri sürerken gelen istek GATT_CLIENT_IN_WRONG_STATE (149) döner. Bağlantının ilk isteğinden önce MTU değişimi yapılır ve MTU 23 kalır: okuma en çok 22, yazma en çok 20 bayt.
- Her ATT isteği ve yanıtı bir bağlantı aralığı (15 ms) sürer. Keşifte her yanıt bir 128 bitlik ya da üç 16 bitlik girdi taşır, sonda bir istek daha yapılır.
- Bir değer, istemci hâlâ meşgulken bildirilir. Bu yüzden okuma geri çağrısından yapılan yazma reddedilir ve okumanın bitişi yazıldı geri çağrısına düşer; kütüphanenin kendi örneği de böyle çalışır.
- Yanıtsız yazma, denetleyicinin 8 ACL tamponundan birini alır; tamponlar her bağlantı olayında boşalır. Boş tampon yoksa GATT_CLIENT_BUSY döner.
- Sunucu tarafında `addGATTCharacteristicDynamic()`'in değeri okuma geri çağrısına sorulur: önce tamponsuz (uzunluk için), sonra 22 baytlık tamponla. Yazmalar yazma geri çağrısına gider. Bir istemcinin CCCD'ye yazması da oraya gider: değer tutamacı + 1, bildirim için {1, 0}.

Testte (`Rp2040Tests`) bir ESP32 merkez Pico W'yi adından bulur, sabit ve dinamik değerini okur, yazar ve bildirimlerine abone olur. Bir Pico W merkez de ESP32 sunucuyu yayındaki servisinden bulur. Servis keşfi 48 ms'de biter (MTU değişimi, bir yanıt ve son istek: 3 × 15 ms), özellikler 34 ms'de, abonelik 34 ms'de.

Henüz yok: gerçek yonga emülatörü.

## STM32 Blue Pill (STM32F103C8)

**STM32 Blue Pill** kartı **Kartlar · STM32** altındadır. Çizimi aynı Arduino modeliyle, STM32 olarak derlenir: çizim ve kütüphaneler STM32duino'nun adlarını görür (`ARDUINO_ARCH_STM32`, `STM32F1xx`, `PA0`–`PA15`, `PB0`–`PB15`, `PC13`–`PC15`, `LED_BUILTIN` = PC13).

Pin numaraları STM32duino'nun kart dosyasındaki (variant) gibidir. Bir pinin numarası o dosyadaki dijital pindir: Blue Pill'de D0 PB9'dur, sol sıra boyunca D16'ya (PB12) iner, PC13 D17'dir. Analog girişi olan bir pinin adı `PIN_Ax`'tir (0xC0 + x): `PA0` 192'dir ve A0'ı gösterir. `analogRead(0)` A0'ı okur. Bir pinin dijital numarasıyla (`analogRead(20)`) okuma, STM32duino'daki gibi 0 döner. `digitalWrite(17, LOW)` PC13'ün LED'ini yakar.

F103'e özgü olanlar gerçekteki gibidir:

- Yerleşik LED PC13'tedir ve pin **düşükken** yanar (LED 3V3'ten 510 Ω ile pine bağlı). PC13–PC15 yalnız 3 mA çekebilir.
- `analogRead()` varsayılan 10 bittir (`analogReadResolution(12)` ile 12). ADC VDDA'ya (3,3 V) göre doğrusaldır ve PA0–PA7, PB0, PB1'dedir.
- `analogWrite()` zamanlayıcı kanalı olan pinlerde (PA0–PA3, PA6–PA11, PA15, PB0, PB1, PB3–PB11, PB13–PB15) 1 kHz, 8 bitlik PWM'dir. Kanalı olmayan bir pinde (PA4, PA5, PB12 gibi) aralığın yarısından itibaren yüksek bir seviyedir.
- `Serial` USART1'dir (PA9 TX, PA10 RX). USART2 ve USART3'ü çizim kendisi tanımlar: `HardwareSerial Serial2(PA3, PA2);`. Hepsi pinlerde bit bit çalışır.
- `Wire` PB7 (SDA) / PB6 (SCL), `SPI` PA5 (SCK), PA6 (MISO), PA7 (MOSI), PA4 (SS) pinlerindedir.
- `HardwareTimer`: TIM1–TIM4, 72 MHz'i bölücüden sayar. `setOverflow()` µs ya da Hz verilince STM32duino'nun seçtiği bölücüyü kullanır. Güncelleme kesmesi kendi zamanında gelir. PWM kipindeki bir kanal pinini sürer (`setPWM()`, `setMode()` + `setCaptureCompare()`).
- `EEPROM` `begin()` gerektirmez (1 KB, flaşa yazılır). `delay(ms)` kendi milisaniyesinde biter; `HAL_Delay()` bir tik fazladır.
- Kartın kendisi: 5V pini USB'nin VBUS'udur, 662K LDO 3V3'ü verir. NRST'de 10 kΩ çekme direnci, PA12'de (USB D+) kartın 10 kΩ'luk çekme direnci, güç LED'i vardır. Kart Wi-Fi'siz ve Bluetooth'suzdur.

Doğruluğu `Stm32Tests`:

- PA0'da 0,825 V 10 bitte 256 okunur.
- PA2 → PA3 teliyle tanımlanan `Serial2` 9600 baud'da kendine döner.
- 100 Hz'lik TIM2 (72 MHz / 11 / 65454) yaklaşık 517 ms'de 52 kez keser.
- `delay(7)` 7 ms sürer.
- PA8'de 64/255 ile 1 kHz PWM çıkar, PA4'te seviye olur.
- PB7/PB6'daki MPU-6050 yanıt verir.

Başlangıç sayfasındaki **STM32: Zamanlayıcı ve Servo** örneğinde TIM1, PA8'deki SG90'ı 50 Hz'de PA0'daki potansiyometreye göre sürer, TIM2'nin kesmesi PC13'teki LED'i yakıp söndürür. Testte potansiyometre 0,25'teyken darbe 1749 µs'dir, servo o açıya döner. PCB 9/9 yol, DRC temizdir.

## STM32 Nucleo-F401RE

ST'nin **STM32 Nucleo-F401RE** kartı (MB1136) da **Kartlar · STM32** altındadır. Çizimi STM32duino'nun NUCLEO_F401RE adlarıyla derlenir (`ARDUINO_NUCLEO_F401RE`, `STM32F4xx`, 84 MHz). Kart ST'nin kullanım kılavuzundaki (UM1724) ve şemasındaki gibidir:

- Pinler ST morpho başlıkları CN7 ve CN10'dadır (2 × 19). Arduino başlıkları (CN5, CN6, CN8, CN9) aynı hatlara bağlıdır. D0–D15 Arduino başlıklarıdır, D16–D51 morpho'nun diğer pinleri.
- LD2 D13'tedir (PA5), 510 Ω ile; pin **yüksekken** yanar. `LED_BUILTIN` STM32duino'daki gibi 207'dir: PA5'in adı `PIN_A15`'tir ve D13'ü gösterir.
- B1 (mavi buton) PC13'tedir: 4,7 kΩ ile yukarı çekili, 100 Ω ve 100 nF ile; basılınca düşük (`USER_BTN`).
- `analogRead()` 16 girişlidir: A0–A5 (PA0, PA1, PA4, PB0, PC1, PC0) ve diğerleri; PC0–PC5 F401'in ADC'sindedir.
- `analogWrite()` zamanlayıcı kanalı olan pinlerde PWM'dir (PA0–PA3, PA5–PA11, PA15, PB0, PB1, PB3–PB10, PB13–PB15, PC6–PC9), diğerlerinde seviye.
- `Serial` USART2'dir (PA2/PA3), ST-LINK'in sanal COM portu. ST-LINK USB'den beslenirken TX'i PA3'ü yukarıda tutar (SB13/SB14 kapalı); D0/D1'i başka bir cihaz için kullanmak gerçekteki gibi çatışır ("ST-LINK sanal COM" parametresi kapatılabilir).
- `Wire` D14/D15'tedir (PB9/PB8), `SPI` D13/D12/D11/D10'dadır.
- `HardwareTimer`: TIM1–TIM5 ve TIM9–TIM11 84 MHz'i sayar. `EEPROM` 8 KB'tır.
- Güç: USB'nin 5 V'u (U5V) ST-LINK'in anahtarıyla (T2) 5V'a gider; LD39050 3V3'ü verir. VIN 7–12 V'tur, LD1117 ve D4 ile E5V'ye ulaşır; 5V'a geçmesi için JP5 E5V konumunda olmalıdır. LD3 (kırmızı, 1 kΩ) 5V'u gösterir.
- Varsayılan lehim köprüleriyle PC14/PC15 ve PH0/PH1 morpho'ya bağlı değildir. F401RE'de PB11 yoktur.

Doğruluğu `Stm32Tests`:

- A0'da 0,825 V hem `A0` hem `analogRead(0)` ile 256 okunur, `analogRead(46)` 0 döner.
- PC1 (A4) 3,3 V'ta 1023 okunur.
- 100 Hz'lik TIM2 84 MHz'ten STM32duino'nun bölücüsünü (13) seçer.
- D9'da (PC7) PWM, A2'de (PA4) seviye çıkar.
- D14/D15'teki MPU-6050 yanıt verir.
- LD2 ve LD3 akımları dirençlerine göredir.
- Ayak izinin morpho sıraları kılavuzdaki gibi 63,50 mm aralıklıdır.

Başlangıç sayfasındaki **STM32 Nucleo: Potansiyometre, LED ve IMU** örneğinde A0'daki potansiyometre LD2'nin parlaklığını ayarlar (D13, TIM2'nin PWM'i), D14/D15'teki MPU-6050'nin ivmesinden kartın eğimi seri porta yazılır.

## Dünyadaki kartların kodu

Açık dünyadaki her kart gezginin **KARTLAR** bölümünde kendi klasörüyle durur. Kodunu orada yazıp **Karta yükle ve çalıştır** ile yükleyebilirsiniz. Dünyada kartı seçip denetçideki **Kod** düğmesine basmak da aynı klasörü açar. Bir kod klasörünü dünyadaki bir karta yüklemek için klasöre sağ tıklayıp **Karta yükle** altından kartı seçin. Ayrıntılar: [7. Dünya](07-dunya.md).

---

[← Önceki: 3. PCB](03-pcb.md) · [İçindekiler](README.md) · [Sonraki: 5. Parça →](05-modelle.md)
