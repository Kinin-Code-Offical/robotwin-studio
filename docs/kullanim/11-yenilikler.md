# 11. Yenilikler

Her sürümde neyin geldiği, neyin değiştiği ve neyin düzeltildiği. Uygulama güncellendikten sonraki ilk açılışta başlangıç sayfası bu sürümün yeniliklerini gösterir; bu sayfaya her zaman **Yardım → 11. Yenilikler** ile ulaşabilirsiniz. Tüm teknik ayrıntılar (İngilizce): [CHANGELOG.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/CHANGELOG.md).

## 0.15.15 — 27 Aralık 2026 (Erken erişim)

**Montajda parçalar yüzünden, deliğinden, kenarından ya da köşesinden tutulup bağlanıyor. Arıza tespiti API'den de sorulabiliyor ve devrenin enerjisinin nereye gittiğini, hangi parçanın sınırını aştığını, step motorun kaç adım kaçırdığını söylüyor. Kartların ve modüllerin uçları gerçekteki gibi korunuyor, gerçekteki gibi yanıyor. Su altında duran, bardağa giren ve suya düşen parçalar doğru kalkıyor. Arayüzde kullanırken bulunan yirmiye yakın kusur düzeldi.**

### Yenilikler

- **Bağ paneli:** imlecin altındaki yüz, delik, mil, kenar ya da köşe aydınlanır; Tab aynı yerdeki sıradakine geçer, süzgeç yalnız istenen türü seçtirir. İki seçim listede durur, her biri tek başına değiştirilir. İki yüzün tam ortası ara referans olarak seçilebilir; parça, bağ onaylanmadan yeni yerinde gösterilir.
- **Cetvel** aynı seçimleri kullanır: yüzler, delik ve mil eksenleri, kenarlar, köşeler.
- **Kısıtın kaynağı** damlalıkla sahneden seçilir: imlecin altındaki parça çerçevelenir, tık onu kaynak yapar.
- **Arıza tespiti API'den** (`circuit.diagnose`, `circuit.part`): çizimde ya da çalışan devrede, araçta ve dünyada neyin yanlış olduğunu, neden önemli olduğunu ve ne yapılacağını söyler.
- **Devrenin enerjisi** (`circuit.energy`) ve **beslemeleri** (`circuit.supplies`) parça parça sorulur: ne verildi, ne ısı oldu, ne işe dönüştü; hangi parça ne kadar gerilim gördü, kaç kez düştü.
- **Arıza tespiti daha çok şey görür:** kontaktan geçen akım, step motorun kaçırdığı adımlar, sürücüye fazla gelen besleme, ters bağlanan besleme, bağlanmamış toprak, iki ucu birleşmiş parça, 74HC çıkışına bağlanan röle, ters takılan fan ve buzzer.
- **Uçlar gerçekteki gibi korunur ve yanar:** Arduino'nun ucu fazlasını beslemeye geçirir, ESP32'nin ucu yanar; besleme sınırını aşan on dokuz tür modül, fazla yüklenen potansiyometre ve bobin de yanar. Kendini toparlayan sigorta soğuyunca yeniden iletir.
- **Pilin deşarj oranı** (C) etiketindeki gibi yazılır; yaşı ve çevrim sayısı ayarlarındadır.
- **MS5611, MS5837 ve ADXL375** programa yanıt verir; MCP2515, GY-521, GY-271 ve ADXL375'in kesme uçları kartı uyarır. Aynı I²C adresindeki modüllerin hepsi yanıtlar.
- **Devreden FMU API'den** (`circuit.export_fmu`), oda sıcaklığı ve kendi parçalarınızla.
- **Dişli, kasnak, rulman, mil, vidalı mil ve kremayer API'den** eklenir ve durdukları yere göre birbirine bağlanır.
- **`parts.describe`** bir parçanın hangi ayarları aldığını, birimleriyle söyler; **`object.features`** bir parçanın yüzlerini, deliklerini ve kenarlarını listeler.
- **Gevrek malzemenin Weibull modülü** malzeme düzenleyicisinde yazılır.

### Değişenler

- **Step motor** yarı sürede hesaplanır: hazır Z ekseni saniyede 79 500 yerine 41 000 çözüm ister.
- **API'nin gerçekçi resmi** yaklaşık iki kat hızlı çizilir; ekran kartı kullanıldıktan sonra program 14 yerine 0,2 saniyede kapanır.
- **Gerilme hesabı** parçaları yan yana çözer: bir arabanın tamamı 177 yerine 110 saniyede.
- **Kumaş:** serili duran örtü baştan hesaplanmaz, ayrı duran örtüler yan yana çözülür (dört örtülü dünya 2,5–3 kat hızlı).
- **Mafsallı parça yığını** iki ile dört kat hızlı hesaplanır.
- **Isınan küçük parçalar** dünyayı uyanık tutmaz: hazır ışıklar dünyası üçte bir sürede koşar.
- **Step sürücüsü** RST ve SLP uçları bağlanınca çalışır, masadaki gibi. **Rölenin ortak kontağı** karşıya 1,4 milisaniyede geçer.
- **Cam, seramik, beton ve akrilik** kendilerini çeken gerilmeyle yorulur, basanla değil.
- **Bobin** doyunca endüktansını yitirir: 2,1 amperlik 100 µH bobin 12 voltta 60 mikrosaniyede 6 değil 20 ampere çıkar. **Bobinin ve rölenin sargısı** ısındıkça direnci artar; 5 voltluk röle 24 voltta yanar.
- **Hazır örnekler** İngilizcede ve API'de bütünüyle İngilizce açılır.
- **Paneller ve raporlar** kendini açıklayan cümleler taşımaz, yalnız değerleri gösterir.

### Düzeltmeler

- **Su altında:** tabana yaslanan ya da kenarıyla duran parça kaldırılır, aşağı bastırılmaz; derindeki ince levha taşırdığı su kadar kalkar; bardağın içi ile dışındaki su birbirine geçmez; suya düşen parçanın altındaki su sıkışık kalmaz.
- **Dalgada** yüzen parça suyla birlikte gider; tekne kendiliğinden yana yatmaz.
- **Hava akışında** cismin arkasındaki iz kendiliğinden salınır; sonuç cismin gözeneklerin neresinde durduğuna bağlı değildir.
- **Kum ve çamurda** teker zıplamadan yuvarlanır, bıraktığı iz hıza ve hesap adımına bağlı değildir.
- **Kablolar** kenarın üstünden sürtünmeyle durur, masada kendiliğinden kaymaz; ucundaki hafif parçayı titretmez. **Kumaş** durulur ve altından kayanı tutmaz.
- **Ağır yükün altındaki hafif yığın** durur; titremez, yükü fırlatmaz. **Gevşek bir levhadaki teker** kendi dingilinde yuvarlanır. **Mafsallarda hızla dönen parçalar** kendiliğinden enerji kazanmaz, uzaktaki bir cisim bir makinenin gidişini değiştirmez.
- **Vidalı parçalar** ısıyı değdikleri yüzden geçirir: soğutucusuna vidalanan transistör olduğundan çok sıcak görünüyordu. **Kontrplak** kendi düzleminde olduğundan beş kat sert sayılıyordu.
- **Hazır üretim hattında** kablolar kolilerin yolundan alındı; adımı kaçıran step motor bilgisayarın yüküne göre değil, gerçekte kaydığı kadar kayar.
- **Hazır çizgi izleyen araç** mat bantta çizgisini tutar, kaybettiğini arar; iki tekeri aynı hizadadır ve araç yerinde dönebilir.
- **0,1 gramdan hafif parçalar** kendi ağırlıklarıyla ısınır ve soğur. **Acil durdurma butonu, emniyet rölesi ve kapı anahtarı** gerçek ağırlığındadır (190, 200 ve 110 gram).
- **Toprak simgesi olmayan devre** gerilimleri beslemenin eksi ucundan ölçer.
- **Okunamayan değer** söylenir: dosyada "47 kohmm" yazan direnç sessizce 1 kΩ sayılıyordu. Kendi parçalarınız projeyle, dünyayla ve FMU ile birlikte gider.
- **Beslemesi ölen op-amp ya da servo,** zayıf beslemedeki motor sürücüsü simülasyonu durdurmaz.
- **Termometreler** masada ve araçta odanın sıcaklığını okur; BMP280 ölçümünü kendi süresinde yapar.
- **Uno** 5 V'ta kırmızı boyanmaz; yanmış çip "besleme düşük" değil, "Çip yanmış" der. Toprağı bağlanmamış Uno ve Nano çalışmaz.
- **Bağlar:** mil ile yüz arasındaki dik ve paralel bağ yüzün kendisine göre ölçülür; 0° ve 180° tam tutar.
- **Çizimde** çemberin ve dikdörtgenin ikinci tıklaması kaybolmaz. **Bir değer yazdıktan sonra düğmeye ilk tıklama** kaybolmaz.
- **Kamera takibi** parça bırakılınca sürer, simülasyon durunca parçayla başa döner. **Yeni proje penceresi** şablon seçince kaymaz, küçük ekrana sığar. Patlatılmış görünüm ve boşluk pencereleri parçanın üstüne değil yanına açılır. Şablondan açılan projenin giriş sayfasındaki kartı resmini hemen gösterir.
- **Sunucu kapanırken bağlanan istemci** (API, Modbus) programı düşürmez.

## 0.15.14 — 26 Aralık 2026 (Erken erişim)

**Parçalar yapıldıkları gibi kırılıyor: baskı katmanlarının arasından, ahşap ve kontrplak lifi boyunca ayrılıyor, cam ve beton çekilince basılınca taşıdığının küçük bir payında kopuyor, zayıf vuruş yarıda duran bir çatlak bırakıyor. Kart üstündeki parçalar lehiminden sökülüyor, yapıştırıcı kenarından açılıyor. Araç kendi modüllerini okuyor, istenen hızı tutuyor, geri gidiyor, dört tekerle ve kodlayıcılı motorla da yürüyor; kendisi, zemini ve kolları API'den kuruluyor. Büyük parçaların gerilme hesabı üçte bir bellek istiyor.**

### Yenilikler

- **Baskı katmanı ve ahşap lifi:** baskı katmanlarının arasında, boyunca taşıdığının yaklaşık yarısında ayrılır; ahşap lifi boyunca yarılır. Yön Özellikler'de **Katman yönü** ya da **Lif yönü**, API'de `grain`. Doluluk da sayılır: %30 dolu PLA parça dolunun 0,55'i kadar sağlam ve katıdır. Tasarım sayfasının dayanım analizi, render'ın güvenlik katsayısı, yorulma ve esneyen parçalar bunu bilir.
- **Yarıda duran çatlak:** kırmaya yetmeyen vuruş gevrek parçada bir çatlak bırakır; çizgi olarak görünür, sonraki vuruş oradan sürer. Analizin kaydında, oynatmada ve API'nin resimlerinde de vardır.
- **Karttan kopan elektronik parça:** her parçayı kendi lehimi ve bacakları tutar. Kablo çekince, vurunca ya da kart ansızın durunca sökülür, kendi modeliyle yerde durur, devreden çıkar.
- **Yapıştırıcı, bant ve lehim** çekildiği gibi bırakır: kolla açılan ek kenarından başlar, kısa vuruşun ayırmaya yetecek enerjiyi getirmesi gerekir.
- **Naylon, PTFE, köpük, beton ve seramik** kendi dayanımı, katılığı, ağırlığı ve rengiyle. Kendi malzemenize basınç dayanımı yazılabilir.
- **Araçta LiDAR ve kamera modülü,** kendi GPS'i, pusulası, IMU'su, ivmeölçeri ve kodlayıcısı: çizim gerçek karttaki gibi okur, API adıyla verir. Araç bunlarla odasının haritasını çıkarır.
- **Dört tekerlekli araç,** kodlayıcılı redüktörlü motor, iki köprülü L298N ve TB6612FNG kartları.
- **API'den araç:** devre araca çevrilir, parçaları yerleştirilir; kol, kıskaç ve çatal takılır; zemini, engebesi, bantları ve engelleri kurulur; montajı devresinden oluşturulur.
- **Elle çalıştırma API'den:** düğmeye basılır, anahtar kapatılır, potansiyometre çevrilir, sensörün gördüğü ışık ya da uzaklık verilir (`control.list`, `control.set`).
- **Düğmenin, anahtarın ve rölenin kontağı seker:** basışları kesmeyle sayan çizim gerçek karttaki gibi fazla sayar. Süresi parçada **Kontak sekmesi** değeridir; 0 temiz kontaktır.
- **Yanan parçaları yenilemek API'den:** `circuit.repair` devrede, araçta ve dünyada çalışır.
- **Çakışma listesi** iki parçanın ne kadar iç içe girdiğini de söyler.

### Değişenler

- **Gerilme hesabı:** büyük parça bir önceki sürümün üçte biri kadar bellek ister (13,5 yerine 4,3 GB), sonuç son basamağına kadar aynıdır. Ayrıntılı modeller yirmi kata kadar hızlı ağlanır: bir aracın 15 paneli 425 yerine 53 saniyede.
- **Uno'lu ve Nano'lu dünyalar** 1,7 kata kadar hızlıdır: servo kol 320 yerine 184, baskı makinesinin Z ekseni 402 yerine 256 milisaniyede bir simülasyon saniyesi koşar. Programın gördüğü ve yaptığı bit bit aynıdır.
- **Çok parçaya kıran vuruş** yarı sürede hesaplanır; sonuç aynıdır.
- **Adım motorlu devre** üçte bir daha kısa sürer ve bobin akımı tamdır. Sayısal hatların kenarları devreyi daha az böler.
- **Kontrplak ve MDF** kalınlığı boyunca yumuşaktır: MDF 37, kontrplak 7 kat. Ahşap ve karbon lifine dik yönde yumuşaktır; kısa, kalın raf ve sıkılan çıta buna göre eğilir.
- **Kırık parçanın kalanı** bütününden sağlamdır, kırıldığı kusur gitmiştir: vurulan cam şerit 48 yerine 20 parçaya ayrılır.
- **DC motorun sargısı** demirinin kaybını taşır; PWM kenarında çınlamaz.
- **Durgun su,** içinde yüzenlerle birlikte uykuya geçer.
- **Araçtaki sensörler** dünyadakilerle aynı modelden çalışır: ultrasonik modül duvarın üstünü, zemini ve eğik yüzeyi duyar, MPU-6050 kalibrasyon ister, çizgi modülü zemini 4 mm'den görür.
- **`drive.differential`** araçta istenen hızı tutar; eskiden tahmini en yüksek hızın payını veriyordu.
- **Araç API'nin resimlerinde** kendi parçalarıyla çizilir.

### Düzeltmeler

- **Elektrik kesilen parçalar:** basılan acil durdurma iki kontağını, kaçak akım rölesi iki kutbunu birden açar; şalterlerin Dünya sayfasında aç/kapat düğmesi var.
- **Montaj sayfasında** kopan teker aksında, sökülen modül güvertede çizili kalmaz; eğik takılan sensör eğik görünür.
- **Cam, seramik, beton ve akrilik** çekmede ve basmada ayrı dayanımla değerlendirilir; basılan cam, çekmede kırıldığı yükte kırılıyor görünüyordu.
- **Parçanın ortasından kaçık ekteki vuruş** büyüyüp gitmez. Aynı vuruş, vuran önce adlandırılınca üçte bir gerilme vermez.
- **Aralıklı üç dokunuş** süren tek yük sayılmaz.
- **Röle** veri sayfasının dediği yükü keser, daha güçlü doğru akımda arkı sürer; 24 V ve 2 A'i kesen anahtar bırakır. Onarılan röle ve anahtarın kontakları yenidir.
- **İç içe geçmiş, birbirine bağlı parçalar** patlayıp dağılmaz. Açık kusur: dar bir aralığa sıkışmış, menteşeyle bağlı parça çok seyrek yerinden fırlayabilir.
- **Yaylı parçanın üstünde seken** cisim, geri verilen hızla ayrılır; %7'ye varan fark %1'in altına indi.
- **100 m/s ve üstünde fırlatılan** parça önündeki bloğun içinden geçmez; fırlatılırken kırılan parça yoluna devam eder.
- **Kart** üstündeki parçaların ağırlığıyla dengelenir; kırılınca iki yarısı momentumunu ve parçalarını taşır.
- **Silindirler, ince örtüşmeler ve küçük kutular** değdikleri yerde bulunur; masada yuvarlanan para doğru durulur; mafsallı parçalar yere çarpınca enerji kazanmaz; üst üste duran yığın altındakiyle birlikte uyanır; döndürülmüş çubuğun yarısı hızla dönmez.
- **Kablolar** parçaların köşesinden dolanır, içinden geçmez; kurulan aracın kabloları yerine yetişir.
- **Karıştırılan su** yuvarlak bardakta dönmeyi sürdürür. Su yalnız kabının duvarlarından itilir; bardağın köşesinde taneler fırlamaz. Hassas render'da dibe çöken blok suyu savurmaz.
- **Meşgul bilgisayar** ESP32, Pico ve STM32 kartını yeniden başlatmaz; yığını taşan görev uygulamayı kapatmaz, kart yeniden başlar.
- **Motor sürücüleri** 3,3 V'luk kartın çıkışını doğru okur; DRV8833'lü araç geri gider, yerinde döner, frenler. Kodlayıcı hiçbir çizgiyi kaçırmaz.
- **Yanan parça** beslemesini bırakır; kısa devre olan transistör sonsuza dek akım çekmiyor.
- **Devre çözücüsü** ters LED'li beslemede, beslemesiz op-amp'ta, ters duran MOSFET'te, uçları birleşik ampermetrede ve bobin arkasındaki servoda durmaz.
- **İçi dışına dönük, kenardan değen ya da iç içe çizilmiş modeller** kendi yüzeyleriyle çözülür. Çelik parçanın asal gerilmesi kırk kat küçük gösterilmez. Eğik kenarının üstünde duran parça o kenarda gerçeğin çok üstünde gerilme göstermez.
- **Kesit (2B) hava akışı** Reynolds 400 ile 1000 arasında da sonuç verir; sürüklenme sayısız ya da ters yönde çıkabiliyordu.
- **Çalışan sıvıyı ya da bütün sahneyi kadraja almak** hata vermez.
- **İngilizce arayüzde** kapalı anahtar "Off", direnç "Resistor", pil kapasitesi "Capacitance" yazıyordu; düzeldi.

## 0.15.13 — 25 Aralık 2026 (Erken erişim)

**Sürüş gerçek zamana yetişiyor: aracın gövdeleri, kabloları ve devresi aynı anda, ayrı çekirdeklerde hesaplanıyor. Sıvılar içlerindeki parçalarla birlikte çözülüyor: konan bardak suyunu tutuyor, hafif parçalar sakin duruyor. Gergin kablolar, yığınlar ve sıkıştırılan parçalar durulur, dişliler havada da tutar, kumaş 1,3–2,7 kat hızlı. ESP32 çizimleri hızlı kipte çekirdeğin daha çoğunu kullanıyor. PLC sayfası dilin bütün işlevlerini tanıyor; devre, kart, arazi, montaj ve dünya baştan sona API'den de kuruluyor.**

### Yenilikler

- **API'den dünya düzenleme:** rüzgâr ve hava, kuvvet alanları, davranışlar, C# betikleri; eklemlerin bütün ayarları, nesnelerin ölçüsü, doluluğu, rengi ve çarpışma katmanı, kabloların kesiti ve boyu.
- **API'den tasarım:** devrenin seçenekleri, elektrik kuralları, parça listesi ve numaralaması; kartın dış hattı, 32 katmana kadar dizilişi, kuralları ve çizimleri; toleranslar ve Monte Carlo; montajda parçaların birbirine eşlenmesi, patlatılmış görünüm; arazi ve engebeli zemin.
- **İp tambura tam turlarla sarılır:** ipin kartında ve API'de. Duran tamburda bir tur fazlası altı kat yük tutar.
- **Pervane, fan, pompa ve mıknatıs** API'de, gözlemde, deneyde ve kayıtta okunur: hız, itme, debi, güç, çekme kuvveti.
- **Operatör paneli** API'den kurulur ve okunur; alarmları koşunun kendisi her PLC taramasından sonra izler, bir tarama süren alarm bile listeye girer.
- **PLC:** kaydırma, logaritma, trigonometri, dönüştürme ve metin işlevleri, her boyda adres (`%MD1`, `%QB0`), blok şemasında yeni bloklar. Kitaplık hepsini listeler; hataya basınca satırına, basamağına ya da bloğuna gidilir.
- **Davranış ve betik hataları** penceresiz koşuda da olay olarak gelir.
- **Osiloskop ve multimetre** çalışan devreye API'den de takılır: sondalar, tetik, kanal işlemleri, spektrum, protokol çözücü.
- **Hazır devreler API'den** adıyla açılır (`led-button`, `rc-filter`, `arduino-blink` …), başsız programda ve Python'da da.
- **Hızlı çalışma** Devre sayfasında da var: Çalıştır düğmesinin okunda. Hazır araçlar 1,3–1,5 kat hızlı koşar.
- **ESP32 çekirdeğinin daha çoğu hızlı kipte:** çekirdeğin 229 örneğinden 143'ü derlenir (51'di). Yazılım zamanlayıcıları (`esp_timer`, `Ticker`, FreeRTOS, Pico alarmları), LED solmaları, dokunma kesmeleri, `WiFiMulti`, `AsyncUDP`, özet ve HMAC sınıfları, WebServer'ın yol kalıpları, IDF'nin LED PWM ve ADC sürücüleri.
- **ESP32'nin uykusu ve saati:** `RTC_DATA_ATTR` değişkenleri derin uykudan sağ çıkar, `time()` yonganın saatini okur, kart birkaç bacakla ya da dokunuşla uyanır.
- **PLC programı API'den** okunur, çalışan PLC'ye yüklenir, yeniden başlatılır; dünyanın akış kutusu ile parçanın malzemesi, rengi ve geçmişi de API'den yazılır.
- **Çok sayfalı devre** API'den kurulur: alt sayfalar, bacakları, parçaların yeri.

### Değişenler

- **Sürüş:** 25 kablolu araç, uygulamada gerçek zamanın 0,86–0,92 katı yerine 0,99'unda gider, daha hızlısı istenirse 1,3 katına çıkar. Çalıştır düğmesinin okunda **Gövdeler kendi çekirdeğinde**; kendiliğinden açıktır. Kayıt, sanal IMU ve ROS açıkken de hız düşmez, sonuç değişmez.
- **Sürüşteki en uzun duraklama** üçte bire indi: 36 saniyelik sürüşte bir adım 54–163 ms sürüyordu, şimdi en uzunu yaklaşık 30 ms.
- **ESP32, Pico ve STM32 programları** meşgul bilgisayarda birbirini beklemez: PS5 kumandalı araçta bir saniye 0,50 yerine 0,22 saniyede, dört pervanelide 3,5 yerine 0,75 saniyede hesaplanır. Sonuç aynıdır.
- **Hızlı kip**, hiçbir şey değişmezken daha uzun adım atar: araç 344 yerine 233 ms'de bir saniye ilerler. Hassas kip aynıdır.
- **Kumaş ve ince levha** 1,3–2,7 kat hızlı ve kesin çözüme altı kat daha yakın.
- **Sensörlü dünyalar** da üç çekirdekten yararlanır; çizgi izleyen araç üçte bir daha az hesap ister.
- **Devre, Montaj ve Kod sayfaları** API ile aynı koşucuyla çalışır; aynı devre iki yerde de aynı sonucu verir. Derlenmemiş Uno ve Nano çizimi Çalıştır'a basınca derlenir, bu sırada pencere donmaz.
- **Kısmi gazda** devre üçte bir ile yarı arası daha az adım atar; kablolar dörtte bir daha az iş yapar.
- **Fare tekerleği ve kamera düğmesi** ağır dünyada da uzun adımı beklemez.
- **Durgun sulu dünyalar** hızlandı: kapağın altında kaynayan su yarı sürede hesaplanır.
- **DRV8833** gerçek kart gibi ısınır: iki motorda 1,5 A'yı yaklaşık bir dakika, 1,2–1,3 A'yı sürekli taşır.

### Düzeltmeler

- **HTTPS ve TLS'li MQTT**, donanım uyumlu ESP32'de yeniden çalışır. Aynı kipteki kart, ikinci bir kart ondan bir şey isteyince yeniden başlamaz; saati uykuda da ilerler.
- **Bir karttan öbürüne giden kısa yanıt**, gönderen bağlantıyı kapatınca kaybolmaz.
- **Yük, ayaklara doğru paylaşılır:** dört direğin üstündeki kirişte ve hafif bacaklı masada her ayağın yükü kapalı biçimle uyuşur ve yerinde durur.
- **Cam** kırılması gereken vuruşta kırılır, üstüne sakince konan ağırlıkta kırılmaz.
- **Takla atan gövdedeki dişli ve kremayer** ile duvara vuran pervane gövdenin momentumunu değiştirmez.
- **Zayıf beslemedeki servo** aldığı gerilim kadar döner; besleme düşünce devre durmaz.
- **Akış kutusu** durulur, giren kadar çıkar, hangi yöne çevrilirse çevrilsin aynı sonucu verir; yan yana iki basınç yüzü olabilir.
- **PLC değişken tablosu** yalnız değişen satırı yazar; okunamayan merdiven ya da blok şeması boş açılıp üstüne yazılmaz, nedeni söylenir.
- **Geri sarılmış parçaya eklenen** delik, desen ya da diş, çubuğun durduğu yere girer ve görünür.
- **Çakışma, boşluk ve delik denetimi** parçaların gerçek yüzeyini ölçer: içi boş bir kutunun içindeki kart artık çakışma sayılmaz, değen çiftin boşluğu 0 mm yazar. Üçü de API'den istenir.
- **Tel ucundaki hafif parça** masada yürümez: hazır ışık dünyasında dirençler bir buçuk saniyede 7 mm kayıyordu, şimdi 0,1 mm'de duruyor.
- **Islak zemindeki parça** ince su filminin direncini duyar: kayarken yavaşlar, düz inen disk filmi sıkarak yavaşlar.
- **Suda tutulan parçanın yükü** titremez: durgun suda ağırlığının üçte biri kadar oynuyordu.
- **Kaydetme**, dosyayı o anda okuyan başka bir program yüzünden yarıda kalmaz.
- **Sıkıştırılan parça** fırlamaz, girdiği kadar itilip durur; duran yığın kendiliğinden kıpırdamaz; dört ayaklı parça dört ayağına da basar.
- **Yanından geçen parça** aradaki havadan geri atılmaz; ince levha üstündeki kutuyu fırlatmaz.
- **Telde asılı parçayı** telin bakırı taşır: 100 g, 12 cm'lik telde 14 cm sarkıyordu, fişe kayan halka düşüyordu. Fazla çekilen fiş bir anda çıkmaz, milim milim kayar.
- **Makaralı ipler** çarpmada tutar; eğik makaralar yoktan enerji vermez, kolun ucundaki makara kolu o uçtan yükler.
- **Isınan çok köşeli parça** köşe kaybedip küçülmez; ısındıkça genleşir.
- **Seçili tasarım seçeneği** her yerde geçerlidir: analizler, SPICE ve üretim dosyaları, 3B kart, dünya, araç.
- **Pusula ve GPS** Devre ve Montaj sayfalarında da çalışır.
- **STM32 ve Pico W çizimi** kendi kartı için derlenir: donanım zamanlayıcısı kullanan Blue Pill çizimi derlenmiyordu, `LED_BUILTIN` başka bacaktı, çizimin öbür dosyaları derlemeye girmiyordu.
- **Telle çizilmiş devre** API'den düzenlenirken hatları kopmaz; yan çubuk elektrik hatalarını denetimin saydığı gibi sayar.
- **Dişli, kayış ve vida** havadaki ve çok parçalı makineyi savurmaz; iç içe konmuş eklemli parçalar dağılmaz; düzlemi hafif eğik mafsallı düzenek de düzgün çalışır.
- **İnce levha** masanın kenarında kalır; vurulan parça oturduğu yere gömülmez; kırılıp itilen parça yerde takırdamaz; takılan araç doğru yerde durur.
- **Yere konan ya da düşen bardak** suyunu tutar; bardağa düşen parça suyun içine düşer, dibe çöken blok suyu havaya savurmaz; hafif şamandıra ve ince bardak titremez; bal, gliserin ve yağ kendi koyuluğunda akar; birikintinin derinliği kuramla uyuşur.
- **Dipte yatan parçayı** su alttan da iter: taş blok tabana ağırlığının 1,5 katıyla basıyordu, şimdi suyun kaldırdığı kadar hafif; tahta dipten yüzeye çıkar.
- **Devrede anahtarlama anı** ilk mikrosaniyesinden doğrudur: 1 kHz'te kıyılan bobin akımı %2,2 kaçıyordu. Çok PWM'li makinelerde devre biraz daha çok adım atar.
- **Kendi beslemesini ters çeviren op-amp** yoktan güç vermez, durulur.
- **Hazır su altı aracı** havuzda daire çizer; köşede takla atıyordu.
- **Kumaşın yerdeki kenarı** yanındaki kutuyu kaldırmaz.
- **Aynı çizimi iki pencere birden** derlerken biri hata vermez.
- **`catch` ya da `while` satırı ayrı yazılmış** ESP32 çizimleri de derlenir.
- **Dönen top ve silindir** suda her duruşta aynı direnci görür; pervaneye yer etkisi yalnız yere üflerken gelir; her kuvvet parçanın yük listesinde yazar.
- **PLC sayıları** türlerinin genişliğinde hesaplanır; adresli değişken ilk değeriyle başlar; basamağın bobinleri aynı anda enerji alır; UA_READ ve UA_WRITE, BUSY'yi hep gösterir. REAL artık tek duyarlıklıdır; daha çok basamak gerekiyorsa LREAL kullanın.
- **Montaj sayfasındaki aracın** ivmeölçeri ve basınç ölçeri dünyanın yerçekimini, sıcaklığını ve yüksekliği okur.
- **Uygulama** kapanınca hemen kapanır; süreç arkada 15–20 saniye beklemez.
- **Kenara yaslanan gergin kablo** durulur; kablonun direnci panelde doğru yazar.
- **Sabit eklem** verilen torkta kopar; çıkarılan eklemin dişlisi, kayışı ve yükü dünyada kalmaz.
- **Rüzgârdaki parça** çevresinde yeterli havayla hesaplanır; kendi sürükleme katsayısı verilen parça rüzgâr yönünde itilir.
- **Isınan her parça** oturduğu yeri ısıtır; sensör çıkışı yük altında düşer; ters bağlanan regülatör ve kısa devre olan çevirici yoktan güç vermez.
- **PWM ile sürülen motorun** akımında gerçekte olmayan dalgalanma kalktı.
- **Adım motoru** gövdeler kendi çekirdeğindeyken de adım kaçırmaz; kayıt ve sanal sensörler bütün adımı görür.
- **ESP32** kendisine verilen programı çalıştırır; başka yonganın programı ya da bozuk dosya nedeniyle birlikte reddedilir.
- **Başkasından gelen dosyalar:** koşu dosyası ve betikler uygulamanın içinde kod çalıştıramaz; robot tanımı ağdaki başka bilgisayara bağlanmaz.
- **Hatalı FMU ve betik** koşuyu bitirmez; yalnız kendisi durur, nedeni olay olarak gelir.
- **Yanıt vermeyen Modbus aygıtı ve OPC UA sunucusu** için ne olduğu açıkça yazar.
- **Vantuzun vakumu** API'de bin kat küçük okunuyordu; eski sayıya göre yazılmış betiği güncelleyin.

## 0.15.12 — 24 Aralık 2026 (Erken erişim)

**Dünya hesaplanırken pencere çalışmayı sürdürüyor: Dünyayı başlatmak, uzun bir adım ve kaydetme onu bekletmiyor, sürüş meşgul bilgisayarda da hızını koruyor. Çalışan dünya artık kalıcı olarak durmuyor. Parçaların çoğunun yeni modeli var; uygulamada, tekrarda ve penceresiz çekilen resimde aynı. Birden çok kartlı proje bütün olarak düzenleniyor; sıvılar, kumaş ve eklemler dokundukları şeyle birlikte çözülüyor.**

### Yenilikler

- **Yeni parça modelleri:** sensörler, kameralar, lidarlar, kontrolcüler, LED şeritler, robot hücresinin makineleri, step motorlar ve sürücüleri, fanlar, pompalar, valfler, modül kartları, güç kaynakları ve koruma elemanları; gerçek ölçü ve ağırlıklarıyla.
- **Projede birden çok kart:** PCB sayfasında oluşturulur, adlandırılır, kaldırılır; parçalar kartlar arasında taşınır, proje dünyaya bütün kartları ve kablo demetiyle gelir.
- **Kendi kartınızdaki ekranlar** Dünya'da canlıdır; karttaki LED yanında duranı aydınlatır.
- **Motor sürücüler kendini korur:** DRV8833, sıkışan ya da kısa devre olan motorun akımını keser; o, TB6612 ve L298N fazla ısınınca durur; devre denetimi nedenini söyler.
- **Delik sihirbazı M20'ye kadar:** boşluk, silindirik ve konik havşa, kılavuz ve dişli delikler.
- **Temas sensörü:** parçaya neyin, nereden, hangi yönde ve kaç newtonla bastığı.
- **ROS 2:** Dünya sayfası robotun hangi komutu neden izlemediğini söyler.
- **Robot tanımları** kameraları ve öbür sensörleriyle gelir; dünyadaki robot URDF olarak yazılır.
- **API'de daha çoğu:** malzemeler, kartın üretime hazırlığı, projenin bütün kartları, iki yönlü KiCad projesi, SPICE netlist, başka programların parçaları, kaydedilen analizler, ekranda yazanlar.
- **Küçük düzenleyicilerde** (ladder, işlev bloğu, HMI, footprint, eskiz, ölçüm grafiği) sağ tık menüsü, kopyala ve yapıştır.

### Değişenler

- **Pencere beklemiyor:** dünya başlatılınca 0,4–2 saniye duruyordu, şimdi 0,1–0,4; su bardağı saniyede 120 yerine 212 kare çiziliyor.
- **Hız:** sürülen aracın devresi %40 daha az iş yapıyor, katılar çok daha kısa sürede birleşip kesiliyor (800 delikli parça 12,5 yerine 0,9 saniye), bakır alanlar sekiz kat hızlı doluyor, yüzlerce çizgilik eskiz beş kata kadar hızlı çözülüyor.
- **Fizik:** temas, dayanak ve motor, dokundukları parçaya bağlı her şeyi birlikte iter; her itiş enerji defterinde; birbirine değen sıvılar birbirini görür, damla üstünde durduğu yüzeye tutunur.
- **Penceresiz resimler** kendiliğinden gerçekçi ve dünyanın kendi zemininde; ilki 5 yerine 0,4 saniyede gelir.
- **Devrenin iki sürümü** çizim olarak, değişenler işaretli karşılaştırılır.
- **Dişler ve dişli çark dişleri** STEP dosyasında eğri yüzeydir.
- **Paneller** içindekiler kadar yer tutar; metin kutuları, seçili satır ve küçük yazılar her temada okunur, kod düzenleyicide de.

### Düzeltmeler

- **Çalışan dünya kalıcı olarak durmuyor:** 0.15.11'de kamera dönerken görüntü donup kalabiliyor, uygulamayı yeniden başlatmak gerekiyordu.
- **ESP32, Pico ve STM32 kodu** başka programlar çalışırken koşuyu bekletmiyor: hızının üçte birine düşen sürüş dörtte üçünün üstünde kalıyor.
- **Kaydetme**, dosya o an proje gezgininde, virüs tarayıcısında ya da eşitlenen bir klasörde açık diye başarısız olmuyor.
- **Bozuk ya da yarım inmiş dosya** bunu söylüyor; bazıları başka bir dünya ya da yarım bir parça olarak açılıyordu.
- **Mecanum tekerler** doğru köşelere göre adlandırıldı: hazır araç dönmek yerine kayıyordu.
- **Delikler, pahlar, yükler, kabul edilen uyarılar ve davranışlar** parça boyutlanınca, kopyalanınca, adı ya da numarası değişince onunla kalır.
- **Kod sayfası** diskteki dosyanın üstüne sormadan yazmıyor; kendi footprint'iniz projeyle birlikte gidiyor.
- **Kırılan cam** enerjisini korur, ince bardak suyuyla birlikte durur, bir şeyin içine konan kumaş ondan sakince çıkar.
- **Step sürücüleri ve regülatörler** gerçek kartların footprint'ini taşır; kayıtlı projede bunlara giden yolları yeniden çizin.
- **Farenin yaptığı her şey** klavyeden de yapılır; hatalar seçilen dilde ne olduğunu ve ne yapılacağını söyler.
- **PLC'nin OPC UA sunucusunu** bir istemci artık kapatamaz; oturumlar kendi istemcisine aittir.

## 0.15.11 — 22 Aralık 2026 (Erken erişim)

**Dünyanın zemini sonsuz olabiliyor ve ufka kadar çiziliyor, kamera bir parçayı üç biçimde izliyor, sayfalarda daha az düğme var ve araçlar seçilenin yanında duruyor. Başka programlar çalışırken sürüş takılmıyor; büyük kartlar, şemalar ve dünyalar beklemeden düzenleniyor. Deney duraklatılabiliyor, durdurulan deney koştuklarını saklıyor.**

### Yenilikler

- **Sonsuz zemin:** dünyanın zemini sınırlı ya da sonsuz olur; sağ tık menüsünden ya da ekleme aramasından eklenir, malzemesiyle birlikte sahne ağacının **Zemin** satırından ayarlanır, API'de `environment: {endless: true}`. Yeni dünyalar bununla açılır.
- **Ufka kadar zemin:** ızgara ve malzeme birkaç adım ötede bitmiyor, çizgiler her uzaklıkta bir piksel kalıyor.
- **Üç izleme biçimi:** yanından, arkasından ya da sabit bir yerden bakarak; izle düğmesine basılı tutunca seçilir, Shift+F açıp kapatır. Parça hızlandıkça kameranın önüne kaçmıyor.
- **Araçlar seçilenin yanında:** döndür, aynala, kilitle, çoğalt ve sil şemada ve kartta seçilenin üstünde durur; aynı türden araçlar tek düğmeyi paylaşır.
- **Deney duraklatılır:** duraklat ve sürdür ya da durdur ve biten koşuları sakla; API'de `experiment.cancel` de onları verir.
- **Daha çok pencerede geri al:** malzeme düzenleyici, HMI tasarlayıcı, ölçüm grafiği ve işlev bloğu diyagramı.
- **Her sayfada aynı tuşlar:** Home ve Ctrl+F dünyada, montajda ve parça sayfasında; parça ağacının artık arama kutusu var.
- **Analiz oturumu yineler:** `analysis.run`, `inputs` ile canlı dünyaya verilenleri aynı anlarda koşuya verir.

### Değişenler

- **Büyük işler:** 2000 nesne 7 yerine 0,03 saniyede eklenir, 800 parçanın kural denetimi 5,7 yerine 0,12, 384 parçanın yerleşimi 7,9 yerine 0,5 saniye sürer; sonuçlar aynıdır.
- **Sürüklerken beklemek yok:** 40 parçalık bağlı zincirde fare hareketi başına 2,9 saniye yerine 0,04; 320 çizgilik eskizde 0,44 yerine 0,007 saniye. Geri alma geçmişi altıda bir yer tutar, AC ve gürültü analizi büyük devrelerde yüz kat hızlı.
- **Fizik:** birbirine yaslanan parçalar ve birlikte tutulan eklemler daha hızlı çözülür; SCARA hücresi %28 daha hızlı.
- **Pencereler** ekrandan büyük açılmaz ve en son durdukları yerde açılır.
- **Kılavuzun resimleri** iki dilde de bugünkü arayüzü gösterir.

### Düzeltmeler

- **Başka programlarla birlikte sürüş:** uygulamanın yanında süren bir derleme ya da test görüntüyü takmıyor, kare Windows zamanlayıcısını beklemiyor, kumandanın ışığı ve titreşimi pencereyi bekletmeden yazılıyor.
- **Kesit görünümü:** her parçanın kesiti kendi renginde ve taramasında; iç içe geçen yerde taramalar çaprazlaşır.
- **Onay kutuları** koyu temalarda koyu, işareti açık renkli; seçenek düğmeleri ve açılır başlıklar da öyle.
- **Kopyalar kendi parçalarına bağlı:** kopyalanan kutunun kapağı kendi kutusunda, uçağın kanatları kendi servolarında, kumanda kendi aracında; ipler ve sensörler de kopyalanır, projeden yerleştirilen robot bağlarını korur.
- **Malzeme her yazılışıyla:** "Bakır", "pmma" ya da "concrete" verilen parça o malzeme gibi tartılır ve bükülür; PLA sayılıyordu.
- **Eklemler:** son dayanak esnemiyor, oynamayan parçaya bağlanan parça onunla duruyor, hızlı rotor milinde kalıyor, motorun gövdesi rotorunun tepkisini alıyor.
- **Sıvılar:** tanktaki su kendi frekansında çalkalanıyor, ayrı duvarlı tanktaki durgun su durgun kalıyor.
- **İletiler seçilen dilde:** PLC arızaları ile deney, eniyileme ve ölçüm grafiği hataları; API bunları İngilizce verir.
- **Sayılar:** grafik eksenleri, ısı haritası ve birimli değerler dilin ondalık ayırıcısını izler; -10/+50 diye yazılan tolerans korunur.
- **API** başka adla gelen parametreyi, türü yanlış ya da hiçbir şeyde olmayan değeri reddeder ve ne demek istendiğini söyler.
- **Gerilme render'ı** belleğini bırakır: düşen dronun sonucu 1,3 yerine 0,15 GB tutar.

## 0.15.10 — 20 Aralık 2026 (Erken erişim)

**Kablolu bir araç sürülürken koşu daha hızlı ve takılmadan ilerliyor: kabloların adımı devrenin yanında koşuyor, ısıl görüşler yalnız parçaların oynadığı yerde yeniden atılıyor, teller parçalarıyla aynı andan çiziliyor, kumanda taraması ve çöp toplayıcının tam geçişi koşuyu durdurmuyor; bir dakikalık sürüşün en uzun duruşu 97 ms yerine 30 ms. Devrenin adımı her bilinmeyeni kendi hatasına göre tutuyor. Ekran okuyucu her düğmenin adını söylüyor.**

### Yenilikler

- **Kablolar ayrı çekirdekte:** halat olarak benzetilen kabloların adımı devrenin sonraki dilimleriyle aynı anda koşar (gövdeler sırayla); açık gelir, çalıştır düğmesinin okundan kapatılır; API'de `sim.mode` `ropes_beside`. 25 kablolu araçta sürüş gerçek zamanın 0,81 yerine 0,93–0,95 katında, kare akıcılığı aynı.
- **Tel neden adımlanıyor:** `sim.accuracy` her adımlanan kabloyu, nedenini ve hangi parçanın ne kadar yakınında olduğunu söyler (`cables.stepped`).
- **Kumanda API'den:** `gamepad.list`, `gamepad.get` ve `gamepad.set` bir dünyanın kablosuz kumandasını elle tutmadan sürer.
- **Devrenin adımını kim tutuyor:** `sim.accuracy` `circuit.held_by` adımı reddeden ya da yavaşlatan bilinmeyenleri adıyla verir.
- **Python istemcisi** kullanılmayan bir parametreyi söyler.

### Değişenler

- **Devrenin adım hatası türüne göre:** bir aygıtın gerçekten integre ettiği bilinmeyenler toleransa, yalnız izleyen düğümler 5 mV'a tutulur; sürülen araçta devrenin alt adımı üçte bir azalır, sonuç aynı.
- **Isıl görüşler:** parçalar oynadığında yalnız oynayan gövdelere sorulur, atış yüz yüz bütün çekirdeklerde yapılır, yerinde dönen parça yeniden attırmaz; sürüşte 20 ms'yi geçen duruşlar koşu başına 7–8'den 2'ye iner.
- **Teller:** biçimi parçasında değişmeyen telin tüpü yeniden kurulmaz, parçasıyla taşınır; yeniden kurulan tüp elindeki tamponlara yazılır (çizen iş parçacığı sürüşte 49 yerine 30 MB/s ayırır); adımlanan tel yüzeye uzaklığından parça parça atlanır.

### Düzeltmeler

- **Sürüşte çöp toplayıcı duruşu yok:** sürüş, başında 85–97 ms, sonra dakikada bir 59–79 ms bütün iş parçacıkları durdurularak kesiliyordu; nedeni toplayıcının en yüksekte duran bellek koruma ayarıydı. Ayar uygulamada yumuşatıldı ve koşu bir tam geçişle başlıyor (50 ms): bir dakikalık sürüşte tam geçiş yok. Karşılığı bellek: sürülen araçta 731 yerine 835 MB; mini drone'un 20 saniyelik gerilme render'ında (Yapı önayarı, doğruluk hassasa çıkmış) tepe 16,0 yerine 17,9 GB. Başsız araçta ayar değişmedi.
- **Teller parçalarıyla aynı anda:** koşarken tel, uçları dışında, parçasının önünde çiziliyordu (4,4 m/s'de 25 mm).
- **Kumanda taraması:** gerçek kumandası olmayan dünyada iki saniyede bir yapılan tarama çizen iş parçacığını 11–63 ms tutuyordu; artık arka planda.
- **Ekran okuyucu adları:** bir dünya sayfasındaki 66 düğmenin 57'sinin, dört giriş kutusunun ve sekmelerin adı yoktu; adlar gösterilen dilde.
- **Nesne adları bütün gösterilir:** Türkçe dışındaki dillerde "Sol" ile başlayan bir ad sahne ağacında, bağlantılarda ve kablo satırlarında yarım çevriliyordu.
- **Adım sürücüsü:** sargılarını bırakan sürücüde akım sıfırda biter.
- **Açık kap:** su geçirmez olmayan modelde sıvı kapta kalır.
- **API ana makinesi** derlenmeyen çizimin nedenini söyler; olmayan dünya dosyasıyla istenen resim hata verip çıkar.

## 0.15.9 — 20 Aralık 2026 (Erken erişim)

**Kablolu bir araç sürülürken koşu iki kat hızlı: açık yüzeyli panellerin içindeki kablolar duruyor, tel yalnızca erişebileceği parçalara bakıyor, gövdelerin ve kabloların adımı devrenin yanında koşabiliyor. Motorun rotoru döndürdüğüyle tek atalet; lityum paketin koruması çipinin gecikmeleriyle çalışıyor. Laminat paneller kabuk elemanlarıyla, katmanlarının ayrılmasıyla birlikte çözülüyor; STEP, IGES ve BREP Linux'ta da okunuyor.**

### Yenilikler

- **Gövdeler ayrı çekirdekte:** çalıştır düğmesinin okundaki seçenekle katı gövdelerin, ardından kabloların adımı devrenin ve kartların sonraki milisaniyesiyle aynı anda koşar; API'de `sim.mode` `side_by_side`. 25 kablolu araç yarım gazda dönerken gerçek zamanın 0,87 yerine 1,4 katında.
- **Laminat panel:** `part.laminate` bir `panel` alır ve laminatı kabuk elemanlarıyla düz bir panel olarak çözer: sehim, her katmanın en kötü Tsai–Wu sayısı ve ilk kırılacak katman, yük katsayısıyla.
- **Katmanların ayrılması:** `panel.delamination` iki kabuk katmanını yapışkan bir ara yüzle bağlar; açılarak ve kayarak ayrılma, yük düştükten sonra da izlenir.
- **STEP, IGES ve BREP Linux'ta:** başsız paket bu dosyaları orada da okur (`model.import`).
- **WebM filmde gezinme:** dosya anahtar karelerinin dizinini taşır; oynatıcı uzun filmde istenen yere hemen gider.

### Değişenler

- **Tel yalnızca erişebileceği parçalara bakar:** bir montajda çoğu parça tele sınır küresiyle yakındır; uzakta kalanlar tel ile parça birbirine göre 4 mm oynayana dek sorulmaz. Sonuç bit bit aynı, adımlanan telin adımı üçte birine iner.
- **Parçalar arasındaki ısı görüşleri yalnızca odadan farklı sıcaklıktaki parçalardan atılır.**
- **Keskin iç köşeli basılmış parçalar çok daha az elemanla ağlanır.**

### Düzeltmeler

- **Açık yüzeyli panellerden kurulu gövdenin içindeki kablolar durur:** su geçirmez olmayan model dışbükey zarfıyla çarpışır ve zarflar gövdenin içini doldurur; 25 kablolu bir aracın bütün telleri zarfların içinde her adımda itiliyordu. Tel artık modelin kendi yüzeyiyle karşılaşır. Aynı araç dururken gerçek zamanın 0,5 yerine 3,5 katında, tam gazda 0,5 yerine 1,0–1,3 katında; uygulamada sürüş 0,39 yerine 0,76 katında.
- **Bir parçanın içinden serilen tel orada geçer;** fişi duvarın arkasında kalan tel koşu boyunca itilmez.
- **Taşınan tel ne kadar sallanacağına göre bırakılır:** tek adımlık bir sarsıntı onu bıraktırmaz, derin sarkan bir halka hafif frende de sallanır.
- **Motor ve döndürdüğü tek atalettir:** rotorun ataleti dişlisinden geçerek gövdelerin çözümüne katılır; koşu, milleri dönerek başlayan motorlarla başlar.
- **Açık anahtar açık kalır:** koşu başlarken açık olan kontak ilk mikrosaniyede kıvılcımla akım geçirmez.
- **Lityum paketin koruması çipinin beklediği kadar bekler,** dolu hücre yükünü beslemeyi sürdürür, sargılı bir şarj kaynağında kesik kalır.
- **Tutulmuş bir mekanizma bırakılınca yine zincirleriyle çözülür;** hiçbir döngüde olmayan hızlı bir mil bütün mekanizmayı yavaşlatmaz.
- **Hızlı dönen milin tur sayısı tutar:** alt adımda yarım turdan çok dönen mil turunu kaybetmez, dişlileri oranında kalır; her adımın sonunda ve daha ince adımlanan bir parçanın yanında da.
- **Servo dururken boşta akımını çeker,** kapatılan sürücü hemen bırakır; mikro dişli motor kendi süresinde hızlanır.
- **Sıcak parçanın ısı ışıması katısının olduğu yerden çıkar.**
- **Sıvının yüzeyi kendi başına kaymaya direnmez:** ince parçacıklı sıvıda damla doğru döneme yakın çınlar.
- **Menüden verilen komut simülasyonla aynı anda çalışmaz:** koşu sürerken çalıştır menüsünden bir seçeneği değiştirmek koşuyu bozabiliyordu.

## 0.15.8 — 18 Aralık 2026 (Erken erişim)

**Gerçek parçalardan kurulan araç gerçek zamanda sürülüyor: kapalı kapıları, duran tekerleri ve dişli takımları gövdesiyle birlikte taşınıyor, kabloları yalnızca akım taşıyabiliyor, duran motoru dişlileri üzerinden geri itilebiliyor. ESP32, Pico ve STM32 programları ile dışa aktarılan FMU'lar Linux'ta çalışıyor. Basılmış kutuların, kâselerin ve ince cidarların gerilme ağı var. Başsız resmi dünyanın kendi lambaları aydınlatıyor, filmler WebM olarak da yazılıyor.**

### Yenilikler

- **Yalnızca akım taşıyan kablo:** kablonun kartındaki **Yalnız elektrik** onun için halat kurmaz; kablo döşendiği yol boyunca çizilir ve iki ucundaki parçalarla taşınır.
- **Model nasıl çarpışır:** otomatik, yok, dış zarf, kutu ya da parçalı; parçanın **Fizik** bölümünde.
- **Montaj kendine çarpmasın:** tek anahtar, bir montaja bağlı parçaların birbiriyle çarpışmasını kapatır.
- **Bağ hangi yöne döndürür:** bağlı bir parça seçiliyken iki milin çevresinde birer ok dönüşü gösterir.
- **Servonun kablosunun boyu var:** servoda **Kablo boyu**; 0'da fiş kasanın dibindedir.
- **API'den dişli, kayış ve robot tanımı:** `world.edit` `couple`, `uncouple` ve `add_urdf` alır; `world.describe` bağları oranlarıyla listeler.
- **Linux'ta programlar ve FMU'lar:** başsız paket ESP32, Pico ve STM32 programlarını orada derler; dışa aktarılan dünya ya da devre Linux ikilisini taşır.
- **Koşunun kendisini tutan kayıt noktaları:** `sim.checkpoint` koşunun tuttuğu her şeyi kopyalar, `sim.checkpoint_restore` milisaniyeler içinde geri getirir; koşu oradan bit bit aynı sürer.
- **Eğri cepheli yüzey çatlağı,** parçanın çatlak çalışmasında.
- **WebM film:** `render.record` ve `analysis.video`, yol .webm ile bitiyorsa WebM yazar; motorun kendi kodlayıcısıyla, Windows'ta ve Linux'ta.
- **Başsız resimde dünyanın lambaları:** `style: real` ile sahnenin ışıkları ve devrenin LED'leri ile ampulleri dünyayı aydınlatır; akımları kadar parlak, aradakilerin gölgesiyle.

### Değişenler

- **Duranın maliyeti yok denecek kadar az:** kapalı tutulan kapılar, dişliyle bağlı tekerler ve kayışlı direksiyon dururken asılı oldukları gövdeyle taşınır. 53 parçalı duran araç gerçek zamanın 3,7 katında çalışır (önce 3,0).
- **Birbirine sabitlenmiş çok parçalı gövde adımdan adıma korunur,** kapalı model de çarpışma parçalarına bir kez kesilir: on bir kapalı panelli araç ikinci açılışta 4 s'de açılır (önce 40 s), uygulama güncellendikten sonra da.
- **Ilık parçalar arasındaki görüşler bütün çekirdeklerde atılır.**

### Düzeltmeler

- **Duran motor dişlileri üzerinden geri döndürülür:** duran motora dişliyle bağlı tekerler gövdeye kilitleniyordu.
- **Kayışla yönlendirilen araç dört tekeri üstünde gider;** kayış ve katı dişli, döndürdüğünü sürücüsünün olduğu yerde tutar.
- **Servo hızlı kipte darbelerini okur** ve her darbeyi kenarlarının düştüğü yerde ölçer.
- **Hareket eden gövdenin içindeki kablolar onunla taşınır:** kapalı kapıların yanından geçerken de; bağlı kablolar gövde ne yaparsa yapsın. LED'in kablosu ışığının arkasından çıkar.
- **URDF'ten gelen robot kendine çarpmaz,** tanımı istemedikçe.
- **Basılmış parçaların gerilme ağı var:** ince düz cidarlar, kenarları yuvarlatılmış kutular, üçgen olarak gelen kâseler ve kubbeler. Kutu kabuk cidarlarıyla çözülür ve verilen ağırlıkta gelir.
- **Programdaki `char` işaretsizdir,** karttaki gibi.

## 0.15.7 — 17 Aralık 2026 (Erken erişim)

**Kırılan parça malzemesine benziyor: metal eğilip eğik kalıyor, cam yıldız gibi çatlıyor, devre kartı devresiyle birlikte kopuyor; render kırılan parçaların gerilmesiyle sürüyor. Parça düzenleyicinin araçları elde bekliyor, basıp sürükleyince çalışıyor. Ağır parçalar saniyeler içinde açılıyor, render tek bir parçada takılıp kalmıyor.**

### Yenilikler

- **Metal eğilir ve eğik kalır:** **Parçalar kırılabilir** açıkken sünek parça kopmadan önce akar, aktığı boy boyunca kıvrılır. Gevrek parça en büyük çekmesine dik açılır; kenarından uzakta vurulan levha, vurulduğu yerin çevresinde yıldız gibi çatlar ([Kırılan parçalar](07-dunya.md#kırılan-parçalar)).
- **Gerilme kırılmadan sonra da sürer:** her parça kendi şekliyle, kendi yükleri altında çözülür; tekrar oynatmada renkler parçaları ve eğilmeyi izler.
- **Parçalar yorulur:** gidip gelen yük her kesitte sayılır ve malzemenin ömründen düşülür; ömrü dolan kesit kopar.
- **Devre kartı devresiyle kırılır:** çatlağın üstündeki bakır yollar ve bacaklar kopar, her yarı üstünde kalanla çalışmayı sürdürür.
- **Parça düzenleyicide araçlar basıp sürükleyerek çalışır:** çıkarma, içe alma, pah, yuvarlatma, kalınlık ve kabuk, parçaya bastığınız yerden başlar; halka kesimi, imleci bıraktığınız yere kayar. Araç çalışırken görünüm döndürülebilir.
- **İmlecin çevresinde menü:** **Z** görünümler ve gölgelendirme, **Q** bulunduğunuz kipin araçları. Tuşu basılı tutun, yöne gidin, bırakın.
- **Dayanım etüdü yüzü milimetreyle taşır:** **+ Yer değiştirme**; sonuç bunun istediği kuvveti söyler.
- **Nereye bakacağını bilen filmler:** `analysis.video` kırılmaları ve sert darbeleri bulur, yaklaşır ve orada yavaşlar; `analysis.trust` her sonucun neye karşı sınandığını söyler.

### Değişiklikler

- **Render'lar daha kısa sürüyor:** sıvılı render üçte bir, darbe alan parçaların gerilmesi yarıdan az, ekran kartındaki hava dokuzda bir ile on birde bir sürede.
- **Öykünülen ESP32 yonganın süresinde çalışır:** çekirdek, boru hattının beklemelerini de sayar; yongada ölçülmüş işlevlerden sapması %15'ten %0,4'e indi.

### Düzeltmeler

- **Render tek parçada takılmıyor:** koni, bilye, blok gibi parçalar dakikalarca yinelemeyle çözülüyor, kanadın ya da kuyruğun sivri kenarının ağı yok denecek kadar inceliyordu. Çarpılan kauçuk koni 157 yerine 16 saniye sürüyor; ilerleme parçanın içinde de yürüyor.
- **Ağır parçalar:** 194 bin üçgenli parça bir buçuk saniyede içe aktarılıyor, düzenleme kipinde de akıcı dönüyor.
- **Görünüm imleçle kalıyor:** tekerlek imlecin altındakine yaklaşır; döndürme ve kaydırma her karede fareyi izler.
- **Bardak, kâse ve borular render'da içi boş çözülüyor;** gerilmelerinin küçük bir bölümünü gösteriyorlardı.
- **Kaydedilen render, parçaları durduğu yerde açıyor.**
- **Darbenin ısısı, hareketin kaybettiği kadar;** çok hızlı dönen cisim açısal momentumunu koruyor.
- **Küçük parçalar gerçekteki kadar hızlı soğuyor,** su dar kapta sıkışıp kalmıyor, pistonun altında kalan hava kaçıran bir yay gibi davranıyor.
- **İngilizce pencerede** uygulamanın açtığı klasörler, kısayollar sayfası, render günlüğü ve 60 kadar ileti İngilizce.

## 0.15.6 — 16 Aralık 2026 (Erken erişim)

**Parçalar çalışan dünyada kırılıyor, fareyle tutulup çekiliyor; zaman çizelgesindeki yükler işlevle, ölçülmüş kayıtla ve olayla çalışıyor. Render adımını kendisi seçiyor. Darbe, gerilme, yorulma, ısı ve hava kuvveti kuramla yeniden sınandı ve düzeltildi. Cıvata, somun ve rulmanlar gerçek dişleriyle kütüphanede.**

### Yenilikler

- **Parçalar kırılıyor:** **Ortam** sekmesinde **Parçalar kırılabilir** açıkken katı bir parça, taşıyamadığı yükte en zorlanan kesitinden ayrılır. Parçaların her biri kendi kütlesi, ısısı ve hava direnciyle yoluna devam eder; bağlı parçalar da darbeyi alır ([Kırılan parçalar](07-dunya.md#kırılan-parçalar)).
- **Çalışan dünyada parçayı fareyle çekin:** basıp sürüklediğiniz nokta imleci izler, bırakınca parça savrulur; zaman çizelgesinin çubuğundaki el açıkken her çekiş bir klip olarak kalır ([Çalışan dünyada parçayı çekmek](07-dunya.md#çalışan-dünyada-parçayı-çekmek)).
- **Zaman çizelgesinin yükleri:** büyüklük ve yön zamanın bir işlevi olabilir ya da CSV kaydından okunur; klip bir temasla, bölgeye girişle, pin gerilimiyle ya da kırılmayla başlayabilir; menteşe ve kızaklara da yük verilir; **Ortam** izindeki klipler rüzgâr estirir, yerçekimini değiştirir.
- **Render adımını kendisi bulur:** **Doğruluk** artık **Otomatik**. Dünya, yollar ve en ağır yükler oturana dek daha ince adımlarla koşulur; çok çalışan parçanın ağı da zorlandığı yerde inceltilir. Oturmayan sonuç bunu söyler.
- **Cıvata, somun, rulman:** ISO ölçülerinde, gerçek dişleriyle parça kütüphanesinde. Delik dişiyle açılabilir. Dişlilerde diş dibi, profil kaydırma, boşluk ve helis açısı; iç dişli ve kremayer.
- **Parçada tekrar:** bir işlem sıra hâlinde, eksen çevresinde ya da aynalı çoğaltılır; kopyalar aslını izler.
- **STEP dosyaları gerçek yüzeylerle** yazılıyor: düzlem, silindir, koni, küre ve yuvarlatılmış kenar.
- **Buhar:** ısınan sıvının üstündeki hava çözülür; buhar yükselir, kapağın altından açık kenara akar, odaya karışıp seyrelir. Görünümde ışığı geçiren bir hacimdir.
- **API'den CAD:** ölçülü eskiz, unsurlar, desenler, formüller ve kütüphane (`model.sketch`, `model.feature`, `model.library`, `model.import`); çarpışma şeklinin modele uyumu (`geometry.collision`).

### Değişiklikler

- **Gerilmeli render yarı ile yedide bir sürede** bitiyor; sıvılı render'lar gereksiz ince adıma gitmiyor.
- **Esnek levhalar 3–17 kat, kumaşlar 2 kat hızlı.**

### Düzeltmeler

- **Darbe, sürdüğü kadar sayılıyor:** bir çarpmanın kuvveti, düştüğü adımın ortalaması değil kendi tepesidir; parça, bağlı olduklarıyla birlikte esneyerek karşılar. Render, kayıt ve `peak_force_n` aynı sayıyı verir.
- **Gerilme ağa bağlı değil:** temas kuvveti değdiği yüze yayılır; en ağır an artık atlanmaz. Yorulma ömrü koşunun bütün çevrimlerini sayar.
- **Render'ın ısısı dünyanınki:** motor, pil ve devre parçaları dünyadaki ısı modeliyle hesaplanır. Suyun altındaki parçayı su soğutur.
- **Render'ın hava kuvveti iki katı çıkmıyor:** hava kutusu genişledi, parçanın çevresinde iki kat ince; durgun havada giden parça, rüzgârda duran parça kadar itiliyor.
- **Hafif parçalar ağır yük taşıyor:** mengenedeki, kıskaçtaki ya da mıknatısın altındaki birkaç gramlık parça yüzeye batmıyor. Makaradan geçen zincir açılmıyor.
- **Delikler açık, temaslar yerinde:** pim deliğe giriyor, parça delikli levhanın üstünde takılmadan kayıyor, hiçbir şey değmeden sekmiyor.
- **Duran parça kendini zorlamıyor,** uyuyan parça dayanağı çekilince uyanıyor.
- **Hızlı ve güçlü mekanizmalar eklemlerini koruyor:** dört çubuk ve krank-biyeller ölü noktalarından enerjileriyle geçiyor.
- **Trafik konili dünyalar render alınabiliyor;** 0.15.3'ten beri bellek dolana dek sürüyordu.
- **Bileşen araması** görünen dildeki adları buluyor, **render kanalları** İngilizce pencerede İngilizce.

## 0.15.5 — 14 Aralık 2026 (Erken erişim)

**Dünyanın bir zaman çizelgesi var: kuvvet, tork, darbe, hız ve dönme parçalara zamanında klip olarak veriliyor, sürükleniyor, uzatılıyor, cisimlerin üstüne bırakılıyor. Çubuk mekanizmaları yüksek devirde artık durmuyor, eklemler tam tutuyor, ekransız görüntüler gerçek malzemeleri, filmleri ve parçadaki her kuvveti gösteriyor.**

### Yenilikler

- **Dünyaya zaman çizelgesi:** alt paneldeki **Zaman çizelgesi** sekmesinde her nesnenin bir izi, ona verilen her kuvvet, tork, darbe, hız ve ivmenin bir klibi var. Klibi izinde, başka bir ize ya da 3B görünümdeki bir cismin üstüne sürükleyin; ucundan uzatın, köşesinden yumuşatın, bölün, çoğaltın, tekrarlatın. Çalışan dünya her değişikliği hemen uygular, etkin yük parçanın üstünde değeriyle görünür ([Zaman çizelgesi](07-dunya.md#zaman-çizelgesi)).
- **Ekransız film ve gerçek görüntü:** başlıksız sunucu MP4 filmini kendisi yazıyor; ahşabı, fırçalanmış metali, baskıyı ve camı güneş altında gösteriyor; üstüne temasları, ağırlık merkezlerini ve her parçadaki kuvvetleri çiziyor.
- **Model kendi başlangıç noktasıyla durabiliyor:** milinden kaçık çizilen kam, API ile dünyaya konunca kaçık kalıyor (`origin: "own"`).
- **39 kısayol daha değiştirilebiliyor:** **Ayarlar → Klavye kısayolları**.

### Değişiklikler

- **Klavye projeyi izliyor:** Ctrl+1 … Ctrl+8 o sıradaki sekmeyi, Ctrl+9 son sekmeyi açar; açık devrenin şeması, PCB'si ve kodu Alt+1, Alt+2 ve Alt+3'te, kütüphane Ctrl+Shift+L'de, performans göstergesi Ctrl+Alt+P'dedir.

### Düzeltmeler

- **Çubuk mekanizması yüksek devirde durmuyor:** krank 50 rad/s dolayına her geldiğinde kendisi, biyeli ve pistonu bir milisaniyede duruyordu. Rastgele ölçülerde kırk mekanizma artık 200 rad/s'ye kadar her hızdan geçiyor, motorun bütün işi hareketlerinde.
- **Eklemler tam tutuyor:** asılı bir ağırlık eklemi birkaç mikrometre, güçlü bir motor hafif bir krankınkini 0,4 mm açıyordu; eklemi çeken ne varsa artık bütünüyle tutuluyor. Bir eklemde yuvarlanan iki parça ve eğri menteşedeki kapı dönüşünü koruyor.
- **Enerji defteri motorda kapanıyor:** bir parçayı bir anda döndüren sürücünün işi iki kat yazılıyordu.
- **Yalnız değen parçalar da ısı geçiriyor,** ne kadar bastıklarına ve nasıl değdiklerine göre.
- **Koşular daha akıcı:** ağır bir dünya pencereyi anlık dondurmuyor, ilk koşu saate yetişiyor, koşu başından görünüyor.
- **Pencerenin kısayolları her sayfada çalışıyor:** Dünya'da Ctrl+K palet yerine kablo aracını açıyor, Parça'da Ctrl+W sekmeyi kapatmıyordu.

## 0.15.4 — 14 Aralık 2026 (Erken erişim)

**Rastgele dünyaları her zaman tutması gereken kurallarla sınayan denemeler genişledi ve temasta, devrede ve ısıda kalan hataları buldu: duran bir cismi kimse itmiyor, ağır yük altındaki hafif plakayla birlikte duruyor, yüzü üstünde dönen parça sürtünmesinin dediği yerde duruyor, her devre çalışma noktasını buluyor.**

### Yenilikler

- **Yükler parçanın üstünde çizili:** kuvvet ok, tork ve dönme halka, basınç yüze yayılan oklar olarak görünüyor, her birinin değeri yanında. Ok boyunca sürükleyince büyüklük, noktasından sürükleyince yön değişiyor; değere tıklayıp yazılabiliyor.

### Düzeltmeler

- **Dayanım analizi parçanın duruşuna bağlı değil:** ağ artık parçanın kendi düz yüzlerine oturuyor. Önceden 35° döndürülmüş bir kutu, esnek bir yastıkta düz duranın iki katı iş yapıyordu. Döndürülen, taşınan ya da ölçeklenen parça aynı cevabı veriyor.
- **Yuvarlak parçaların ağı yuvarlak:** bir borunun ucu kenarındaki çentiklerle alanının onda birine kadarını yitiriyordu. Delik kenarındaki gerilme, denenen her ağda el kitabı değerinin %1,5'i içinde.
- **Sabitleme yalnız kendi yüzünü tutuyor** ve yüzeyinde boşluk olan içe aktarılmış bir parça, dış kabuğuyla değil kendisi olarak çözülüyor.
- **Duran bir silindiri kimse itmiyor:** duvara önce bir ucuyla değip sonra boyunca yaslanan silindir o ucun sürtünmesini taşımayı sürdürüyor, arkasında yük olmayan bu kuvvetle geri yuvarlanıyordu. Artık hiçbir temas, yükünün izin verdiğinden fazla sürtünme veremiyor; rastgele dünyaların her adımında denetleniyor.
- **Ağır yük, altında kayan hafif plakadan ayrılmıyor:** plakanın 20 katından ağır yüklerde zeminin freni yüke ulaşmıyordu, 70 katında yük kayıp plakayı bırakıyordu. Bin katına kadar ikisi birlikte, v²/2μg sonra duruyor.
- **Ağır bir cismin yanındaki hafif cisim duvara girmiyor:** kendisinden on kat ağır bir cismin yanındaki küçük bir kutu, karşılanmadan önce duvara 16 mm girebiliyordu.
- **Dik duran silindir yaslandığı duvar boyunca yuvarlanıyor:** duvar aynı zeminde duruyorsa silindirin alt kenarı duvarın altına takılıyor, itilince yerinden kıpırdamıyordu. Artık formülün dediği kadar yol alıyor.
- **İnce bir plakaya gömülü başlayan yuvarlak parça kendi tarafından çıkıyor:** 20 mm'lik rampaya 12 mm gömülü konan disk alttan itiliyor, rampanın altına asılı yuvarlanıyordu.
- **Yuvarlak tablaya kenardan konan cisim kıpırdamadan duruyor:** kutunun kenarlarının çemberi kestiği köşeler hesaba katılmıyordu; lastik bir kutu kendiliğinden dört saniyede 1,8 mm sürünüyordu, şimdi bunun binde biri.
- **Yüzü üstünde dönen parça doğru yerde duruyor:** yüz yalnız yükü taşıyan köşelerinde sürtünüyordu; dönmeye karşı sürtünme diskte bir buçuk kat, karede neredeyse iki kat fazlaydı. Artık yüzün tamamı sürtünüyor: ahşapta 10 rad/s ile dönen 60 mm'lik çelik blok 8,2° yerine 15,3°'de duruyor.
- **Devreler çalışma noktasını buluyor:** gövde diyotunun yanında ters yönde ileten bir MOSFET çözücüyü iki tahmin arasında bırakıyordu. Üç bin rastgele diyotlu ve transistörlü devrenin hepsinde çalışma noktası bulunuyor, sonuç parçaların yazılış sırasına bağlı değil.
- **PWM devreleri kenardan sonra sürünmüyor:** motor örneğinin açık kısmı yaklaşık 350 adımda çözülüyordu, şimdi 40'tan az.
- **Çınlayan devre sesini koruyor:** bir LC tankının periyodu %1,3 uzundu, şimdi %0,7 içinde.
- **Isı yolunda gösterilen, akan ısı:** denetçi, termal kamera ve API akışı parçaların ortalama sıcaklığından hesaplıyordu; artık yolun birleştirdiği yerlerden.
- **Kumanda menzil sınırında bağlanıyor:** bağlanırken gelen tek bir sönüm her şeyi baştan başlatıyordu.
- **Sayı kutuları dilin ondalık ayırıcısını kullanıyor:** Türkçede parça ve kart sayfalarının kutuları 0.5 yazıyordu, şimdi 0,5.

## 0.15.3 — 14 Aralık 2026 (Erken erişim)

**Temas ve korunum yasaları derinden denetlendi: üst üste biraz kaydırılarak konan parçalar artık devrilmiyor, çarpışan ve serbest dönen cisimler açısal momentumunu koruyor, mıknatıslar buluşunca birlikte kalıyor. Dayanım analizi tork, uzak yük, nokta yükü, yatak yükü, ivme ve dönme ile yük durumlarını da alıyor.**

### Yenilikler

- **Dayanım analizinde yeni yükler:** bir yüze bir eksen etrafında tork, parçanın dışındaki bir noktadan gelen uzak yük, bir yarıçapa yayılan nokta yükü, bir deliğe yatak yükü, g cinsinden ivme ve sabit dönme. Hepsi **+ Yük** menüsünde; yön bir eksen ya da üç sayı.
- **Yük durumları:** yükler adlı durumlara ayrılıyor ve katsayılı birleşimlerde toplanıyor; hepsi tek ağda çözülüyor, en kötüsü gösteriliyor. Geçici analizde her yükün kendi zaman tablosu olabiliyor (elle ya da CSV'den).
- **Parça ne kadar yük taşır:** statik analiz emniyet katsayısını 1 yapan yükü veriyor; hem bütün yükler birlikte hem her biri tek başına.
- **Dünyadan yük:** bir parçanın analizi, render alınmış bir koşuda taşıdığı temas, eklem ve ip kuvvetlerini yük olarak alabiliyor; en zorlandığı anlar, çarpmalar da içinde, çözülüyor.
- **Cıvata ön yükü:** yuvarlak bir delik, kuvvetiyle ya da sıkma torkuyla verilen bir cıvata alıyor; başının ve altındaki parçanın bastığı halkalar yükleniyor.
- **Sünme, viskoelastik ve çatlak analizlerinde bütün yük türleri:** üçü de statik analizin yük listesini alıyor.
- **API'den dayanım analizi:** `part.stress`, Parça sayfasının statik analizini istenen sayıda ve türde yükle koşuyor.
- **Bağlantı modeli her boyutta dünyada:** model altı parçadan büyük dünyaları motora bırakıyordu. Artık birbirine yakın parçaların grubu grubuna soruluyor; parça sınırı kalmadı. Cevabı elle hesaplanan 160 dünyalık sürtünme sınavı eklendi: düz zeminde 20 durumun 20'sini, sabit bir platform, rampa ya da duvarın yanında 80 durumun 27'sini buluyor; oralarda motorun kendi hesabı geçerli.

### Düzeltmeler

- **Biraz kaydırılarak konan parça devrilmiyor:** iki kutu yalnız birinin köşesi ötekinin yüzünün içindeyken temas ediyordu; iki yöne birkaç milimetre kaydırılmış bir blok bir köşegenin iki noktasına oturup devriliyordu. Artık yüzlerin örtüştüğü alanın köşeleri taşıyor: 5 mm'ye kadar kaydırılmış ve 5° döndürülmüş on blokluk yığın 0,16 mm oynayıp duruyor. İçe aktarılan parçalar da öyle.
- **Hiçbir parça ötekinin içine girmiyor:** yan yatan bir silindir kutunun içinden düşebiliyor, bir kutunun kenarı silindirin yanını çaprazlayınca temas oluşmayabiliyordu. Her şeklin her şeklin üstüne 1920 rastgele bırakılışında önceden on altısı içeri giriyordu, şimdi hiçbiri. İçe aktarılan parçaların sivri kenarlarının yanındaki cisimler de olmayan bir temasla itilmiyor.
- **Bilyeler duvar dibinde sürünmüyor:** her bilyenin temas lekesi yarıçapının %6'sı sayılıyordu. Artık yükünden, yarıçapından ve malzemesinden (Hertz) bulunuyor; yerinde dönen bir bilye tam bunun verdiği kadar yavaşlıyor.
- **İnce duvarlar dayanım ağında kalıyor:** eleman boyu kadar ya da daha ince bir duvar ağın hücreleri arasında kayboluyordu; 2 mm duvarlı bir halkanın onda biri çözülüyordu.
- **Açısal momentum korunuyor:** boşlukta serbestçe takla atan bir cismin açısal momentumu on saniyede %8'e kadar, çarpışan cisimlerinki %0,4'e kadar kayıyordu. İkisi de artık hesabın son basamaklarına kadar korunuyor.
- **Buluşan mıknatıslar birlikte kalıyor:** serbest iki mıknatıs kendi kendini döndürebiliyor, yapışan bir çift kendini gevşetebiliyordu. İtiş artık adımın başında veriliyor, iki cismin torku birlikte sınırlanıyor.
- **Kafa kafaya çarpışan eş cisimler eş ayrılıyor:** birbirine doğru yuvarlanan iki özdeş küre %4 farklı hızla ayrılıyordu.
- **Enerji defteri:** devrenin enerjisi çözücünün her adımında sayılıyor (adımın içinde atan bir sigortada akan enerjinin yarısına yakını deftere yazılmıyordu); bir eklem yalnız gerçekten durdurduğu hareketle yazılıyor.
- **Etkileşim grafiği:** açık suyun taşıdığı parça, bobine yaklaşan mıknatıs ve uyuyan cisimlerin temasları da görünüyor.
- **Çok parçalı dünyalar birkaç kat hızlı:** parçaların birbirine yaydığı ısı her adımda baştan kuruluyordu.
- **Dosyalar:** milimetre olarak kaydedilen OBJ ve PLY parçaları kendi boyutunda geri açılıyor; API'nin üç dosya parametresi çalışma alanının dışına çıkamıyor.

## 0.15.2 — 10 Aralık 2026 (Erken erişim)

**Bağlantı modelinin ikinci sürümü üst üste duran, sabit bir platformun ya da rampanın üstündeki ve duvara dayanan cisimleri de tanıyor; bağımsız sınavda F1 0,991. Dış testlerin bulduğu temas, enerji ve API hataları düzeldi: yüzleri çapraz kesişen kutular artık birbirinin içinden geçmiyor, kendi üstüne katlanan zincirler patlamıyor.**

### Yenilikler

- **Bağlantı modelinin ikinci sürümü:** ilk sürüm yalnız zemine konmuş tek katlı cisimlerle eğitilmişti; üst üste duran ve sabit bir platformdaki cisimlerde bağımsız bir denemede F1 0,71'e düşüyordu. İkinci sürüm 2–4 katlı yığınlar, sabit platformlar, rampalar ve duvarlarla da eğitildi; sabit cisimleri ayrı bir tür olarak tanıyor. Eğitimdekinden ayrı bir üreteçle kurulan sınavda (zemin, yığın, platform, rampa, duvar) her türde F1 0,95'in üstünde, toplamda 0,991. Kapsamı dışındaki bir dünyayı klasik ikizi cevaplıyor; `sim.plan` modelin sorularını kimin cevapladığını sayıyor.

### Düzeltmeler

- **Yüzleri çapraz kesişen kutular temas ediyor:** iki kutu yalnız birinin köşesi ötekinin içindeyken karşılaşıyordu; artı işareti gibi kesişen iki yüz hiç temas etmiyordu. Sürgülü bir kapının dar ve uzun ucu geniş ve kısa bir engelin içinden geçiyor (77,5 mm), Jenga blokları çaprazladıkları blokların içine gömülüyordu (3,1 mm). Artık kapı engelinde duruyor, blok 2 µm içinde oturuyor.
- **Kendi üstüne katlanan zincir patlamıyor:** menteşeli bir zincirin iki halkası birbirine değince zincirin tek sistem çözümü ile o temas birbirini büyütüyor, hızlar bir adımda sonsuza gidiyordu.
- **Bir itişin verdiği, cismin kazandığı:** enerji defteri bir kuvvetin işini alt adımların son hızıyla sayıyordu; durgun başlayan bir cisme verilen iş kazandığının 5/4'ü yazılıyordu (iki mıknatısta 81,0 mJ'ye karşı 64,8 mJ). Artık ortalama hızla sayılıyor, defter %0,01 içinde kapanıyor.
- **API cisimlerin durumunun zamanını veriyor:** fizik 1 ms'lik tam adımlarla ilerleyip artanı sonrakine bıraktığından 1 ms'den kısa bir adımdan sonra saat ilerlerken cisimler son tam adımdaki yerindeydi. `sim.step` ve `object.get_pose` artık durumun ait olduğu anı (`state_time`) veriyor.
- **Pin gerilimi parçanın adıyla:** `circuit.voltage` "nesne:pin"i yalnız nesnenin kimliğiyle okuyordu; "İkincil:1" bulunamıyor, açık bir ikincil sargının gerilimi okunamıyordu.

## 0.15.1 — 9 Aralık 2026 (Erken erişim)

**Genel fizik motorunun iskeleti kuruldu: her nesnenin tek fiziksel kaydı, kendini tanımlayan 48 operatör, motorun kendi etkileşim grafiği ve adımın sırasını operatörlerden kendisi kuran fizik derleyicisi. Analitik sonuçlu kıyas dünyaları ve rastgele fizik laboratuvarı her sürümü denetliyor; laboratuvar ilk turunda bir temas hatası buldu. İlk öğrenilmiş model de uygulamayla geliyor.**

### Yenilikler

- **Motorun adımı API'de görünüyor:** `sim.operators` dünyanın adımını 48 operatör olarak sıralar: her birinin okuduğu, yazdığı ve katkı verdiği durum, alışverişini yaptığı güç türleri, yüklü dünyadaki maliyeti ve enerji defterinde ona yazılan enerji. `sim.plan` derleyicinin kurduğu sırayı verir: kim kime hangi alanı veriyor, birbirini besleyen döngüler (akım, kayıp, sıcaklık ve direnç; bir sürücü ve mili). `world.graph` motorun etkileşim grafiğini verir: eklemler, kablolar, temaslar, ipler, ısı yolları, mıknatısların çekip itmesi, sıvının ve gazın itişi, iki sargının bağlaşımı, ışığın sensöre düşmesi; her kenar ölçüsüyle (temasın kuvveti, ipin gerilmesi, ısı yolunun iletkenliği, karşılıklı endüktans…).
- **İlk öğrenilmiş model uygulamayla geliyor:** rijit parçalar ve ısı için bağlantı modeli, bir dünyada parçalar arasında hangi bağlaşımların etkin olduğunu (temas, sürtünme, ısı iletimi, sürtünmeden ısı, sıcaklığa bağlı sürtünme) önceden söylüyor. Bu bilgisayarda 7478 rastgele düzenekle eğitildi; hiç görmediği 1121 düzenekte temasları F1 0,95, sürtünmeyi 0,94, ısı iletimini 0,91 bulur. Motor onu kendi kodumuzla 10 ms'de çalıştırır, her yarım saniyede bir önerisini kendi temaslarıyla karşılaştırır ve uyumu `world.couplings`'te verir; şimdilik hesaptan hiçbir şey atlamaz. Kapsamı dışındaki dünyalar (8 parçadan fazlası) ve denetimden geçmeyen bir model dosyası klasik hesapta kalır. Eğitim düzenekleri zemine konmuş tek katlı cisimlerdi: üst üste duran ve sabit bir platformun üstündeki cisimlerde bağımsız bir denemede F1 0,71'e düşüyor; bu düzenekler bir sonraki sürüme dek kapsam dışı sayılıp klasik ikizle cevaplanacak.
- **Boştaki hesaplar atlanıyor:** dünyada uygulanacağı nesne olmayan bir hesap (gaz kabı, esnek parça, rulman, fan ya da mıknatıs yoksa) adımda hiç koşmuyor.
- **Kıyas kataloğu:** analitik sonucu bilinen yedi yeni açık dünya her test turunda API üzerinden koşup teoriyle karşılaştırılıyor: sürtünmeye karşı itilen blok, sürtünmesiz ve sürtünmeli 30°'lik rampa, itilerek yuvarlanan bilye, menteşeli makaradan geçen ipte Atwood makinesi, 10 g'lık pulun üstünde 10 kg'lık blok, 20 W'la ısıtılan alüminyum blok ve zıt ya da aynı kutupları karşılıklı mıknatıslar. Hepsi teorinin %0,5'i içinde; değerler doğrulama sayfasında.
- **Deneylerde kütle merkezi:** `.cx`, `.cy` ve `.cz` bir nesnenin kütle merkezini okur.

### Düzeltmeler

- **Levhanın kenarını çaprazlayan çubuk üstünde duruyor:** iki kutu yalnız yüzleri ve köşeleriyle karşılaşıyordu; sabit bir levhanın yan kenarını çapraz kesen uzun ince bir çubuğun hiçbir köşesi levhanın içinde olmadığından temas oluşmuyor, çubuk 20 mm'lik levhadan 1 m/s'de geçiyordu. Artık kutular kenar kenara da karşılaşıyor. Rastgele fizik laboratuvarı buldu.
- **Yuvarlanan topun hızı kendi hızı:** deneyler bir nesnenin hızını ve yolunu, onunla dönen taban noktasından okuyordu; yuvarlanan bir topun hızı 0 ile kendi hızının iki katı arasında okunuyor, yolu uzun çıkıyordu. Artık hız ve yol kütle merkezinden.
- **Hızlı kip kapanınca esnek parçaların adımı geri geliyor:** hızlı kip kapanınca açıldığı andaki ince alt adımı geri yazıyordu; esnek parçalı bir dünyanın kalanı iki kat iş yaparak sürüyordu.
- **MDF parça MDF gibi temas ediyor:** MDF parça ahşabın sürtünmesini ve sekmesini alıyordu; 1 m/s'den 91 yerine 113 mm kayıyordu.

## 0.15.0 — 8 Aralık 2026 (Erken erişim)

**Genel fizik motorunun ilk sürümü: mekanizmalar özel kod olmadan temel fizikten çalışmaya başlıyor. Kendi çizdiğin dişliler diş dişe kavrıyor, ip makarayı döndürüyor, mıknatıslar kutuplarına göre çekip itiyor, bobinler birbirinde gerilim oluşturuyor; 0.14.1'in dış test raporunun doğrulanan hataları düzeldi.**

### Yenilikler

- **İp çek:** Bağla grubundaki yeni araçla mekanik bir ip kurulur. İlk tık bir ucu bağlar (bir parçaya ya da zemine), sonra tıklanan parçalar ipin etrafından geçtiği makaralardır, çift tık ya da zemine tık öbür ucu bağlar; çizerken ipin yolu görünür. İpler durdukları yerde, dünya çalışırken simülasyonun yoluyla çizilir; sahne ağacının İpler bölümünde bir ipin kartı uzunluğunu, çapını, malzemesini ve sarıldığı her parçadaki sürtünmeyi ayarlar. API'de `add_rope` ve `remove_rope`.

### Düzeltmeler

- **İp makarayı döndürüyor:** ip bir parçanın etrafından sabit noktalardan geçiyordu; makara yük taşımıyor, dönmüyordu. Artık ip parçalara sarılıyor, boyunu koruyor, makarayı sürtünmesiyle döndürüyor ve sürtünme sınırını aşınca kayıyor. Makara ataletli Atwood makinesi, sürtünmesiz makara, kapstan ve 2:1 palanga ders kitabı değerlerinin %0,2'si içinde; hiçbiri için ayrı bağıntı yazılmadı.
- **Kendi çizilen dişliler diş dişe kavrıyor:** bir dış hattan çekilen katı (dişli, zincir dişlisi, kam) çarpışma için kabaca parçalanıyor, dişlerin araları kapanıyordu; iki dişli diskler gibi birbirine giriyor, sıkışıyordu. Artık hat tam olarak parçalanıyor: 20 ve 30 dişli iki dişli, aralarında dişli bağıntısı olmadan yalnız temasla −0,6678 oranında dönüyor (dişlerin söylediği −0,6667).
- **Mıknatıslar kutuplarına göre:** iki mıknatıs mıknatıs–çelik gibi hep çekiyordu; artık aynı kutuplar itiyor, zıtlar çekiyor, birbirini alanına doğru döndürüyor.
- **Bobinler birbirinde gerilim oluşturuyor:** dünyaya konan bir bobinin alanı yoktu; yan yana iki bobin birbirini etkilemiyordu. Artık her bobin gövdesinde bir sargı; yakındaki sargılara konumlarından ve yönlerinden hesaplanan karşılıklı endüktansla bağlanıyor.
- **Ağır yük hafif parçanın üstünde duruyor:** 10 g'lık bir bloğun üstündeki 10 kg yük bloğun içine 1 mm batıyordu, çok daha ağırı 20 mm; artık 100 000:1 orana kadar yük birkaç mikrometre içinde duruyor.
- **Geçersiz durum koşuyu durduruyor:** bir adım bir gövdenin konumunu ya da hızını sayı olmayan bir değere (NaN, sonsuz) götürünce bu temaslara ve eklemlere yayılıyordu; artık her gövde son sağlam adıma dönüyor, koşu duruyor ve sorunlu gövde, en derin temas ve en çok açılan eklem söyleniyor.
- **Eriyen sigortanın enerjisi tamamen ısı:** iki ısı adımı arasında açılan bir sigortanın geçirdiği enerji hiçbir şeyi ısıtmıyordu (1 Ω'da %85'i açıklanamıyordu); artık kayıplar her fizik adımında toplanıyor, enerji defteri her yükte %0,04 içinde kapanıyor.
- **Sıfır sürtünme sürtünmesiz:** açıkça 0 girilen sürtünme malzeme tablosuna dönüyordu; sürtünmesiz 20° eğik düzlemde 3,35 yerine 0,59 m/s² çıkıyordu.
- **Tek başına tork parçayı döndürüyor:** sabit kuvveti olmayan bir parçaya verilen sabit tork uygulanmıyordu.
- **API sayıları bütün basamaklarıyla:** API her sayıyı 9 ondalığa yuvarlıyordu (0,04 µL/s 0 okunuyordu); artık tam hassasiyetle.

## 0.14.4 — 8 Aralık 2026 (Erken erişim)

**Kamera akıcı kayıyor: kaydırırken ve döndürürken görünüm artık durup sıçramıyor.**

### Düzeltmeler

- **Akıcı kaydırma ve döndürme:** dünya görünümü, parça editörü ve PCB'nin 3B görünümü kamerayı her fare hareketinde kaydırıyordu; meşgul bir karede hareketler birikiyor, sonraki kare iki karelik yolu birden alıyordu: kare hızı yüksekken görünüm durup sıçrıyordu. Kamera artık her karede bir kez, kare çizilirken imlecin bulunduğu yere gidiyor. Ölçümde (sabit hızla süpürülen imleç) kareden kareye hız sapması %42–62'den %11–16'ya, hiç kımıldamayan kareler %7–17'den sıfıra indi (ps5-plane, arazi-parkuru, mini-drone).
- **Takip kamerası kaydırmayı tutuyor:** çalışan bir parçayı takip ederken kaydırınca görünüm kaydırılan yerde kalıyor; her karede parçaya geri çekiliyordu.

## 0.14.3 — 8 Aralık 2026 (Erken erişim)

**Işıklar tamamlandı: seçili ışığın menzili ve konisi görünümde sürüklenerek ayarlanıyor, güneş ortamın kendi ışığı oldu (gökte sürükleniyor, kendi aydınlığı sensörlere giriyor) ve dünya tek bir kameranın pozlamasıyla çizilebiliyor.**

### Yenilikler

- **Işık tutamakları:** seçili ışığın menzili (nokta ışıkta çemberi, spotta havada biten ekseni), konisi ve tam şiddetli iç konisi görünümde küçük karelerle sürükleniyor; değer sürüklerken görünümün satırında yazıyor, bırakınca tek bir geri alınabilir düzenleme oluyor.
- **Güneş:** Ortam'daki ışık satırı artık **Güneş**. Seçilince güneşin durduğu yerde turuncu bir kare çıkıyor; sürüklemek güneşi gökte dolaştırıyor (yükseklik ve yön), görünüm de sürüklerken oradan aydınlanıyor. Güneşin kendi aydınlığı var (**Güneş (lx)**; varsayılanı 0, önceki gibi): ışık sensörleri onu, önünde bir şey yoksa geliş açısının kosinüsüyle ve aydınlattığı yüzeylerden yansıyarak alıyor (60°'den 50 000 lx, yukarı bakan sensörde 43 301 lx; üstüne bir tahta konunca 0). `world.describe` güneşi, oda ışığını ve pozlamayı veriyor (`environment.light`).
- **Pozlama (EV100):** dünya tek bir kameranın pozlamasıyla çizilebiliyor: oda ışığı, güneş, sahne ışıkları ve LED'ler lüksleriyle, 1,2·π·2^EV lx'te tam beyaz (EV 7 bir ofis, EV 15 güneş). Kapalıyken (varsayılan) her ışık önceki gibi kendi ölçeğinde. Yalnız görüntüyü değiştiriyor, fiziği değil.

### Düzeltmeler

- **Görünüm güneşin ayarlandığı yerden aydınlanıyor:** görünüm dünyanın ışık yönü ne olursa olsun 53° · 307°'den sabit bir ışıkla çiziliyordu, sensörler (yansıma sensörlerinin güneş ışığı) ise ayarı kullanıyordu. Artık görünüm de ayarı kullanıyor; ayarın varsayılanı o yön olduğu için ayarı hiç değiştirilmemiş bir dünya eskisi gibi görünüyor.
- **Arazi araçları kısa görünüme sığıyor:** 1080p ekranda %200 ölçekte Arazi modunun on dört aracı görünümün altından taşıyordu (Boya ve Yol'a ulaşılamıyordu); görünümün yüksekliğini aşınca ikinci sütuna akıyorlar.

## 0.14.2 — 8 Aralık 2026 (Erken erişim)

**Dünya düzenleme baştan: arazi görünümün araç çubuğunda bir mod, fırça nereye ne kadar etki ettiğini gösteriyor, dokular keskin, arazi bir kilometreye kadar büyüyor; sahneyi ayarlanabilir ışıklar aydınlatıyor. API ile düzenlenen dünya zeminini artık kaybetmiyor.**

### Yenilikler

- **Arazi modu:** görünümün araç çubuğu iki modla başlıyor: Nesne ve Arazi. Arazi'de çubuktaki araçlar zeminin araçları (yükselt, alçalt, yumuşat, düzleştir, yüksekliğe ayarla, pürüz, aşındır, teras, sıkıştır, sürükle, rampa, damga, boya, yol); sağdaki geniş panel seçili aracın: fırçası yazılabilir değerli kaydırıcılarla, aracın aldığı değerler, kendi dokularından karolarla yüzey katmanları, geçmiş ve zeminin boyutu. Paletin sekmeleri tek sıra simge; arazinin nesneleri (taşlar, ağaçlar, koniler) görselleriyle Ortam'da.
- **Fırça nerede çalıştığını gösteriyor:** fırçanın altındaki zeminin yükseklik noktaları küçük kareler, her biri fırçanın oradaki etkisi kadar büyük: zeminin şekli, ızgaranın sıklığı ve fırçanın yumuşaklığı okunuyor; yükseltirken mavi, alçaltırken turuncu, yumuşatırken beyaz, boyarken katmanın renginde. Düzleştir ve Yüksekliğe ayarla çektikleri yüksekliği bir disk olarak gösteriyor.
- **Fırça şekilleri:** daire, kare, düzensiz kaya ve gürültüyle bölünmüş leke; dönüşüyle (Q / E ya da yazarak). Fırçanın yarıçapı 100 m'ye kadar (25 m idi).
- **Teras, Sıkıştır, Sürükle:** Teras (U) yamacı ayarlanan yükseklikte düz basamaklara çeviriyor; Sıkıştır (I) zeminin şekillerini fırçanın merkezine çekiyor, Shift ile dışa itiyor; Sürükle (O) fırçanın altındaki zemini gidişiyle taşıyor.
- **Boyada damlalık:** boyarken Ctrl+tık işaretçinin altındaki yüzey katmanını alıyor.
- **Daha büyük arazi ve Genişlet:** arazi 2049 × 2049 yükseklik noktasına kadar (50 cm hücreyle bir kilometre kare, 2 cm hücreyle 40 m; 1025 × 1025 idi). **Genişlet** bir kenara metre ekliyor, işlenmiş ve boyanmış yerler yerinde kalıyor. Arazi varsa Ortam'daki zemin arazinin kendisi; yoksa düz zemin 2 km'ye kadar.
- **Sahne ışıkları:** nokta, spot, yönlü ve alan ışıkları kendi nesneleri olarak (Ortam → Işıklar) ya da bir parçaya bileşen olarak (Bileşen ekle → Işık): lümen (yönlü ışıkta lüks), kelvin cinsinden renk sıcaklığı, menzil, spotun konisi ve tam şiddetli iç payı. Işık nesnesinin −Z yönünde parlıyor, döndürme tutamağıyla yönleniyor. Işık sensörleri onu LED'lerle aynı modelle alıyor: bir metre yukarıdaki 800 lm ampul 65 lx (ters kare yasasıyla 64). Seçili ışığın menzili, konisi ya da yönü görünümde çizgilerle görünüyor. API: `world.edit` → `add_light`; `world.describe` ışıkları listeliyor.
- **Dünya paleti parçalarını gösteriyor:** parça, şekil, teker, pervane, dişli, kap ya da hücre parçası koyan her satırın küçük bir görseli var; üstünde beklenince büyük görseli ve ölçüleri.

### Değişiklikler

- **Arazili dünya açık havada:** arkasında güneşin yüksekliğine göre göğün rengi, altında arazinin kenarındaki zeminin tonunda bir düzlük (siyah boşluk yerine). Kamera büyük bir zeminin ötesine kadar görüyor (200 m'de kesiliyordu).
- **Daha keskin zemin dokuları:** yakında piksel başına yaklaşık 3 mm (her parça 1 cm idi); döşemenin tekrarı görünmüyor; iki katmanın sınırında taşlar ve çakıllar önce çıkıyor.
- **Sürüm sayfası sade:** kurulum programı, taşınabilir uygulama, ekransız paketler ve sağlama toplamları. Kurulumun bileşenleri (`.rwpack` dosyaları) ayrı bir `packs` sürümünde; kurulum onları oradan indiriyor. Bir sürüm, kurulumu internetten bir kopya kurup kopya kendini sınamadan yayımlanmıyor.

### Düzeltmeler

- **API ile düzenleme zemini kaybettirmiyor:** `world.edit` dünyayı arazisi ve gömülü tasarımları olmadan yeniden kuruyordu; `world.save` `terrain.bin` olmadan yazıyor, `edit.undo` geri getirmiyordu. Artık dünyanın her kopyası onları taşıyor: düzenleme ve geri alma, deney koşuları, render, kalibrasyon. `world.load` base64 dünya dosyası da alıyor (`world_data`).
- **Fare elden alınınca arazi fırçası duruyor:** bırakılan tuşu görmeyen bir fırça (öne gelen pencere, bir iletişim kutusu) her karede şekillendirmeye ve zemini yeniden örmeye devam ediyordu.
- **Aşındır her toprağın kendi açısıyla:** her yamaç 30°'ye çöküyordu; artık katmanın durma açısına: kum 34°, çakıl 38°, çim ve kuru kil 45°, çamur 20°.
- **Yol kenarında ışık basamakları yok:** zeminin ıslaklık gölgesi en yakın noktanın katmanını alıyordu; her katman kendi ıslaklığıyla gölgeleniyor.
- **Araç çubuğu üstte kalıyor:** seçili parçanın etiketi ve mini çubuğu görünümün araç şeritlerinin üstüne binmiyor.
- **Güncellemenin boyutu:** öbür mimarinin paketleri sayılmıyor; 0.14.0'dan güncellenen tam bir x64 kopya 190 MB yerine indirdiği 50 MB'ı gösteriyor.

## 0.14.1 — 8 Aralık 2026 (Erken erişim)

**Düzeltmeler: 0.14.0'ın ilk kullanımında görülen hatalar. Uçan bir uçak artık ileri geri sıçramıyor, Kayıt dünyanın bulunduğu andan başlıyor, gerilme render'ı işaretlenen her parçayı çözüyor ve belleği geri veriyor.**

### Düzeltmeler

- **Uçan uçak ileri geri sıçramıyor:** simülasyon konumları düzensiz aralıklarla yayımlıyor, her kare de en yenisini çiziyordu; bazı kareler duruyor, sonraki sıçrıyordu. Artık kare, yayımlanan son durumlar arasında koşunun hızını izleyen ve geri gitmeyen kendi saatiyle çiziliyor. Motorlu planörde çizilen hızın düzensizliği 1,18'den 0,33'e indi.
- **Seçili parçanın çerçevesi üstünde kalıyor:** görünüm kayarken mavi çerçeve parçadan bir kare önde gidiyordu. Kareler varsayılan olarak ayrı bir render iş parçacığında kaydedilmiyor.
- **Kayıt dünyanın bulunduğu yerden başlıyor:** çalışan bir dünyada Kayıt artık dünyayı durdurup baştan başlatmıyor; kayıt basılan andan başlıyor. Girdiler her çalıştırmanın başından günlüğe yazılıyor, render başlangıçtan o ana kadar onlarla kaydetmeden ilerliyor.
- **İşaretlenen her parça çözülüyor:** gerilme render'ı yalnız ilk 12 parçayı çözüyordu. Pervanenin gerilmesi artık kanatlarınınki: süpürdüğü disk yerine kanat boyunda ince bir çubuk.
- **Render belleği:** bir mini drone gerilme render'ı 5,5 GB'a çıkıyor ve sonra da bırakmıyordu. Artık aynı sürede en fazla 1,7 GB kullanıyor; dünyanın kare hızı değişmedi.
- **Render penceresi:** başlık çubuğu temaya uyuyor; sonuç bölmesinin yüksekliği sürüklenerek ayarlanıyor; Sonuçlar › Zaman çizelgesinde sol tuşla sürüklemek zamanda ileri geri gidiyor, orta tuş görünümü kaydırıyor.
- **Her pencerenin başlık çubuğu temaya uyuyor:** koyu temada açılan pencerelerin beyaz başlık çubuğu kalmadı.
- **Ekranı kaplayan pencerenin durum çubuğu:** Windows pencereyi her kenardan 7 piksel taşırıyordu, durum çubuğunun alt yarısı görev çubuğunun altında kalıyordu. İçerik artık görünür alanda.
- **Proje gezgininde sağ tık:** Şema, PCB ve Kod satırlarıyla kart satırı boş bir şerit açıyordu; artık kendi menüleri var.
- **Zeminin altı:** alttan bakınca parçalar arasındaki yeşil eteklerin ızgarası görünüyordu. Zemin artık toprak renginde kapalı bir gövde.
- **Açıklama yazıları kalktı:** Arazi, Hücre, Sürüş, Kablosuz, hazır parçalar ve bileşen kataloglarındaki satırlar ile yirmi kadar seçenek yalnız adını gösteriyor; on bir düğmenin cümle hâlindeki ipucu da kalktı.
- **Simülasyon › Sanal kumanda:** ekrandaki kumanda menüden de açılıyor. Kumandanın ESP32'ye uzaklığı dünya çalışırken de değiştirilebiliyor.
- **Motorlu planörün gövdesi kapalı:** açık gövdenin üstüne vidalı 2 mm balsa kapak geldi.
- **İngilizcede yüzdeler:** "%41" yerine "41%" yazılıyor; kurulumun indirme satırı da öyle.
- **Gevşek zeminde yavaşlama:** çim, kum gibi gevşek bir zeminde yuvarlanan tekerlek her adımda iz bastığında arazinin bütün köşeleri yeniden taranıyordu; ince hücreli bir arazide adım üç kat uzuyordu. Artık yalnız değişen hücrelere bakılıyor: 5 cm hücreli çimde adım 0,38 ms'den 0,11 ms'ye indi.
- **Kurulumun indirme sayfası:** inen bileşenin adı üç yerde yazıyordu, satırların altında boş bir günlük kutusu duruyordu. Başlık artık adımı ve sırasını gösteriyor (İndiriliyor 2/4); her bileşenin baytları ve kalan süresi kendi satırında; günlük son sayfada; çubuk iki temada da düz mavi.
- **Yoğun bir dünyada ayrı süreçteki betik ve FMU, PLC ve kart bağlantısı:** cevapları .NET'in iş parçacığı havuzunda bekleniyordu, dünyanın fiziği havuzu meşgul tutunca ayrı süreçteki bir betik cevabı gelmişken "adımını 5 saniyede bitirmedi" diye durduruluyor (FMU da öyle), aynı bilgisayardaki bir PLC ya da TCP üzerinden bir kart "1 saniyede cevap vermedi" sayılıyordu. Cevaplar artık kendi iş parçacıklarında okunuyor, bağlantılar kendi iş parçacıklarında kuruluyor.
- **Korumalı FMU'lar ve C# betikleri her profilde düşük bütünlükte çalışıyor:** düşük bütünlüklü geçici klasörü olmayan bir profilde de klasör oluşturuluyor.

## 0.14.0 — 7 Aralık 2026 (Erken erişim)

**Gerçek donanım, dijital ikiz ve yeni fizik. Gerçek bir kart, PLC ya da robot simülasyonla aynı döngüde çalışır ve ölçüm sonucu kalibre eder; dayanım analizi sünme, topoloji, rastgele titreşim, çatlak ve laminata genişler; dünyada akış kutusu, izini tutan kum ve ses var; fizik adımı her gövdeye uyar ve 3B görünümler kendi iş parçacığında çizer.**

### Yeni

- **Gerçek donanım döngüde:** gerçek bir kart seri hattan dünyayı sürer; gerçek bir PLC Modbus TCP ile simüle edilen makineyi sürer; gerçek bir robotun canlı gölgesi dünyada görünür; robotun ROS 2 kaydı ve kartın seri günlüğü simülasyonun yanında oynar; koşu duvar saatine bağlı tutulabilir.
- **Ölçümle kalibrasyon:** bir sonuç, ölçümü ve formülüyle aynı grafikte; parametreler ölçüme göre ayarlanır.
- **Dayanım analizinde yeni türler:** **Sünme** (Norton–Bailey, sıcaklıkla ve değişen yükle), **Topoloji** (hacim oranı, korunan yüzler, sonucun parça olarak eklenmesi), **Rastgele titreşim** (PSD tablosu, RMS gerilme, 3σ emniyet, saatle ömür), **Çatlak** (K_I, K_II, K_III, J, yük çevrimleriyle büyüme); ayrıca burkulma, yorulma haritası, büyük yer değiştirme, plastisite, parçalar arası temas, mod tablosu ve mod biçimleri, ağ kalite haritası.
- **Laminat:** parçanın Malzeme sekmesinde katmanlar, kuvvet ve momentler; klasik laminasyon kuramıyla ilk katman hasarı ve katman gerilmeleri.
- **Akış kutusu (CFD):** dünyanın Ortam sekmesinde; basınç, hız ve periyodik yüzler, katı ve gözenekli bölgeler, basınç kaybı ve debi, girdap kopması ve Strouhal sayısı; kutu görünümde çizilir.
- **Toprak:** Kum ve toprak şablonu; tekerlek iz bırakır ve batar, kazılan toprak taşınır ve dökülür, nem toprağı değiştirir.
- **Ses:** motorların, dişlilerin, pervanelerin ve çarpmaların sesi dünyada konumlu.
- **Uygulamasız belgeler:** teknik resim ve montaj resmi, kartın 3B resmi, PLC programlarının çizimi ve grafikler (doc.render).
- **Deneyler ve veri:** arka planda bütçeli deneyler, Monte Carlo, çok amaçlı ve kısıtlı tasarım optimizasyonu, iki deneyin aynı anda karşılaştırılması, sentetik eğitim verisi (poz, kavrama ve fizik etiketleri), sonuçlar Arrow, HDF5, Parquet, XDMF ve STEP olarak.
- **Algılama:** ısı kamerası, GPS ve IMU füzyonu, 2B SLAM, nesne algılayıcı sensör, kameranın alan derinliği.
- **Windows on ARM:** kurulum ARM64 bileşenleriyle gelir; ESP32 yakalama ve Open CASCADE köprüsü ARM64'te; x64 FMU'lar x64 yardımcısında çalışır.
- **Kurulum ve güncelleme:** güncellemeler yalnız değişeni indirir; kurulumu denetle ve onar; indirme hız sınırı; sürümler yan yana.
- **Kod editörü:** bul ve değiştir, temalı sağ tık menüsü.

### Değişenler

- **3B görünümler kendi iş parçacığında çizer:** pencere GPU'yu beklemez; çalışan dünya pencereyi daha az bekler.
- **Uyarlanabilir fizik adımı** sahne ağacının Ortam bölümünde (Fizik adımı: Sabit ya da Uyarlanabilir).
- **Belge sitesi iki dilde yeniden kuruldu;** yol haritası sitede canlı okunur.
- İnce bir parçanın gerilmesi ilk seferde iki kat hızlı çözülür; ışınım görünümleri dünya dururken uyur; radyo engelleri kendi biçimleri çevresinde kırınımla gölgeler.

### Düzeltmeler

- Boyut alanlarıyla ölçeklenen parça kendi boyunda analiz edilir; dayanım analizinin Durdur'u ilk tıklamada durur; yüzdeler dilin yazdığı gibi.
- Bir hata ya da sert iniş çalışan dünyayı 60 ms'ye dek durdurmaz; montajın içindeki tel montajı sallamaz.
- Kumdaki sürülen tekerlek düşük kaymada geri kaymaz; kumda duran tekerlek her başlangıçta aynı derinliğe batar.
- Kod editörünün sağ tık menüsü temalı; Dosya › Son dosyalar aynı adlı dünyaları ayırt eder; açılış ekranı stüdyonun üstünde kalmaz.
- Ayarlarda ve denetçide cümle açıklamaları yok.

### Fizik

<!-- [fizik-0.14] -->
- **Uyarlanabilir fizik adımı:** her cisim kendi hata tahmininin izin verdiği alt adımı alır; çarpmadan sonra incelir, serbest uçuşta uzar.
- **Topoloji optimizasyonu parçanın kendi ağında:** dayanım analizinin Topoloji türü, hacim oranıyla; sonuç yeni bir parça olarak eklenir.
- **Sürtünmeli temas sonlu elemanda (Coulomb),** teorinin blok kıyaslarıyla.
- **Kabloların momentum defteri:** fişler parçalarını teli ittikleri kadar iter, asılı telin ağırlığı parçalara biner.
- **Kablolar arasındaki manyetik alan çok daha ucuz:** birlikte hareket eden teller alanlarını her adımda yeniden kurmaz.
- **Sıvılar için deneme amaçlı diverjanssız çözücü (DFSPH) ve Akinci yüzey gerilimi.**

### API, analiz ve gömülü

- **Akış kutusu (cfd.solve):** basınç, hız ve periyodik yüzler, gözenekli bölgeler, basınç kaybı ve debi; zamanda izlenen akışta girdap kopma frekansı ve Strouhal sayısı; ıraksayan akış hemen durur.
- **Kırılma mekaniği:** parçada çatlak (part.crack) için K_I, K_II, K_III, J ve Paris'le çatlak büyümesi; kompozitte katman ayrılması ve laminat çözümü (part.laminate: ABD, Tsai–Wu, Hashin, ilk katman kırılması).
- **Rastgele titreşim (PSD) ve çok adımlı yük çalışmaları;** doğrusal rulman ömrü ve cıvatalı eklemde çekme ve kesme ayrımı (world.life).
- **FMI 2.0 ve 3.0 dünya FMU'su dışa aktarma (world.export_fmu);** C# betikleri isteğe bağlı olarak yalıtılmış, sınırlı bir süreçte çalışır.
- **GPU toplu katı koşusu:** aynı sahnenin binlerce varyasyonu tek seferde (experiment.gpu_batch), işlemcinin bütün çekirdeklerinden 16–22 kat hızlı.

## 0.13.0 — 6 Aralık 2026 (Erken erişim)

**Performans, güvenilirlik ve bütünleşme. Montaj kendi ortamında açılır ve dünyaya eklemleriyle geçer; teller ısınır, sigortalar atar, mıknatıslar alanını çizer; başsız API güvenilir, sorgulanabilir ve geri alınabilir.**

### Yeni

- **Montaj kendi ortamında:** Çalıştır yerine **Dünyada dene** (F5). İkinci yüz ya da eksen seçilince eşleme paneli açılır (uyan ilişkiler, yazılan mesafe ya da açı). Ağaçta her parçanın serbestliği ve **Eşlemeler** klasörü; mil ve delik geçmesi (boşluklu, ara, sıkı) parçaların ağından okunur, çakışma gerçek ağlarla bulunur. Eşlemeler dünyada eklem olur; cetvel (M), eklemler ve çakışmalar görünümde.
- **Bağlamsal geçiş:** dünyada ya da montajda bir parçanın sağ tık **Git** menüsü devresine, PCB'sine ve koduna götürür; şemada **Montajda göster**. Seçilen nesneye bağlı olanlar kesik çizgili kutuyla görünür.
- **Malzeme editörü:** gerilme–şekil değiştirme modeli (akma ve çekme noktaları sürüklenir ya da yazılır), log eksenlerde S-N eğrisi, sıcaklıkla E ve akma. **CSV içe al…** ölçülmüş eğriyi okur ve uydurur (E, %0,2 ötelemeli akma, çekme, kopma; Basquin). Kütüphane malzemesi değişmez, kopyası projede saklanır; katı cisim, esnek gövde, FEM, ısı ve yorulma onu kullanır.
- **Isınan teller:** kablo kendi kesitinde PVC içinde bakırdır: akımla ısınır, kızarır, yalıtımı yumuşar, dumanlanır ve yanar, erir, kopan uçlar arasında ark yanar. Akkor lambanın flamanı ve sigortanın teli aynı modeldir; **Çıplak tel** parçası (nikrom, tungsten, bakır, çelik, alüminyum).
- **Sigortalar ve koruma:** hızlı ve gecikmeli cam, seramik ve bıçak sigortalar standartlarının eğrileriyle; **Sigorta kutusu**; B, C ve D **otomatik sigorta** (ısıl ve manyetik açtırma, tıklayınca açılıp kapanır); **kaçak akım rölesi** (30 mA).
- **Manyetik alan:** akım taşıyan kablolar, bobinler ve mıknatıslar tek alanda; dünya görünümünde **Manyetik alan** katmanı (alan çizgileri ve şiddet haritası); bobinde indüksiyon, iletkende girdap akımı frenlemesi.
- **Render'da yeni fizik:** oynatmada teller kaydedildiği gibi kızarır, kararır, kopar ve ark atar; manyetik alan saniyede on kez kaydedilip çizilir; analiz ağacında en sıcak tel ve eriyen tel, ark, atan sigorta anları (tıklayınca o ana gider). Render penceresi ortak panellerde, analiz ağacıyla tek çalışma alanı.
- **Eğitimler:** başlangıç sayfasında öğrenme yolunun beş seviyesi ve dokuz adım adım eğitim (parça modelleme, montaj kurma, analiz ve render; sıvı, ısı ve buhar, kumaş, hava, esnek gövdeler, akımla ısınan tel).
- **Proje yönetimi:** son projenin menüsü (aç, yeniden adlandır, Explorer'da göster, çoğalt, sabitle, listeden kaldır), **Tüm projeler**; eski bir sürümün projesi bu sürümün biçimine dönüştürülür, neyin değiştiği söylenir.
- **Düzenleyiciler:** nesnenin kendi dönme noktası; sahne ağacında göz, kilit ve hayalet; **Ortam** grubu (ışık, rüzgâr, yerçekimi, kameralar); PCB'de katman çubuğu ve tek Üretim bölümü; parça editöründe özellik geçmişi paneli ve geri alma çubuğu; Bileşen ekle ayarları da bulur; ayarlar komut paletinden aranır.
- **API ve başsız:** her metodun şeması (`api.schema`, `api.openrpc`); düzenlemelerde geri al, yinele ve deneme kipi; her koşunun kimliği ve kaydı; sonuç sorguları (`analysis.query`), geometri sorguları, koşula kadar koşma (`sim.run_until`); sensörlerin tek saati ve gürültüsüz değeri; temas kuvvetleri; manyetik alan (`field.*`); belgeler resim olarak (şema SVG, PCB SVG/PDF); 4096 piksele kadar başsız kamera, kesit ve saydam çizim; deneyin neden başarısız olduğu (`experiment.diagnose`).
- **Kurulum:** ilerleme bütün ayrıntısıyla, uygulamanın görünüşünde; ne yaptığının raporu (`/REPORT`), başka bir sürümü kurma ve anahtarlarının listesi.

### Değişenler

- **Simgeli seçimler** ve her temada küçük yazıda en az 4,5:1 karşıtlık (WCAG AA).
- **Bilgiler küçük tablolar;** görünümlerde açıklama satırı yok, alan etiketleri yalnız ad ve birim.
- **Her şablon kadrajlı açılır;** şablon şemaları besleme ve toprağı kendi simgeleriyle gösterir.
- **Deneyin koşuları çekirdeklere yayılır:** servo kolun kartın koduyla sekiz koşusu 12,0 s yerine 1,8 s. Hava ve gerilme çözücüleri vektör komutlarıyla hızlandı.
- **Mühendislik ortamı olarak adlandırma:** araç örnekleri ve şablonları araç olarak anılır; uygulama montaj belgesine montaj der.

### Düzeltmeler

- Kütle kutusu parçanın kütlesini gösterir, yazılan kütle malzeme değişince korunur; metal, ahşap ve cam gövde bütün hacmini tartar, dolgu yalnız baskıyı hafifletir.
- Pencere büyüyünce ya da tam ekranda seçim kutusu ve tutamaklar parçayı hemen izler; tam ekran görev çubuğunu da kapatır.
- Bir kola ya da rokete sabitlenmiş küre yuvasında serbestti; artık kaynaklı, yalnız parçasının altındaki küre sarhoş tekerdir.
- Su bardağının tabanına batan blok bazen geri sıçrayıp suyu bardaktan fırlatıyordu; artık tabanda kalır.
- Kullanıcının verdiği adlar çevrilmez; sayı kutusu ilk tıklamada bütün değeri seçer.
- Linux başsız paketinde Türkçe raporlar.
- API: yanlış yazılmış malzeme, sıvı ve parametre adları olası adıyla reddedilir; anlık görüntü alındığı dünyayı korur; yeni dünya bir öncekinin sonuçlarıyla başlamaz.

### Fizik

<!-- [fizik-0.13] -->
- **Manyetik alan:** akım taşıyan her tel ve bobin kendi alanını, mıknatıs kendininkini üretir; alanlar toplanır. İki paralel tel birbirini çeker ya da iter, pusula ve manyetometre dünyanın alanını, Hall sensörü mıknatısı okur.
- **Doğal frekanslar ve rezonans:** mekanizmanın kipleri eklemlerinden, yaylarından, servolarından ve yerçekiminden bulunur. Birine yakın dönen motor ya da pervane `resonance_near` uyarısı verir.
- **Dayanım analizinde ısıl gerilme:** düğüm düğüm sıcaklık (dünyadan ya da parçanın kendi ısı iletiminden), eleman başına malzeme (bimetal şerit, katmanlı kart), katman katman gerilme. Tutulmuş çubuk, bir yüzü sıcak plaka, bimetal şerit ve kanatçık kapalı çözümleriyle örtüşür.
- **Özellikler sıcaklıkla değişir:** yapı çeliği EN 1993-1-2'yi, 6061-T6 alüminyum el kitabı eğrilerini izler; plastik camsı geçişinde yumuşar. Esnek gövdeler, bağlantılar, dayanım analizi ve dünyanın ısısı bunları kullanır; enerji defteri ısıyı ∫c_p dT ile sayar.
- **Ağ, hatanın olduğu yerde kendini inceltir:** eleman başına hata tahmini, seçilen bölgede ya da tur tur iyileştirme; yüzlere basınç, esnek destek, simetri düzlemi ve cıvata ön yükü. Delikli plaka ders kitabındaki gerilme yığılmasına yakınsar.
- **Ölçülmüş malzeme eğrileri ve kalıcı şekil:** ölçülmüş gerilme–şekil değiştirme eğrisi olan malzeme plastisite analizinde o eğri boyunca pekleşir; akma sınırını geçecek kadar yüklenen parça yük kalkınca kalıcı şeklini tutar.
- **Malzeme çifti başına sürtünme:** her çift için statik ve kinetik sürtünme ve Stribeck eğrisi; denetçiden ya da API'den. Bantta yapış-kay kapalı çözümü izler.
- **Momentum defteri:** enerji defterinin yanında gövdelerin momentumu, kaynağına göre (yerçekimi, zemin, hava, tekerlekler, pervaneler, sönüm, dışarıdan her itiş kendi kaynağıyla). Hiçbir kaynağın yazmadığı fark raporlanır.
- **Geçerlilik uyarıları:** Mach 0,3'ün üstü, malzeme tablolarından sıcak, Biot sayısı 0,1'in üstü, adımın izleyemediği kadar hızlı titreşim, %5'ten büyük şekil değiştirme, %3'ten fazla sıkışan sıvı, Reynolds 20 000'in altında kanat, anma değerlerini aşan MOSFET. Her biri aralığın dışına çıkınca bir kez, geri dönünce bir kez bildirilir.
- **Dişli boşluğu ve kumaş:** servonun dişli boşluğu; kumaş noktalarının yanında üçgenleriyle de çarpışır (masa örtüsü masanın kenarından sarkar).
- **Koşunun başı:** zeminin içine konmuş parçalar zemine oturtulur, kablolar ilk adımdan önce yerine oturur. Modelin jumper kabloları Çalıştır'dan sonra saniyelerce sallanmaz.
- **Sıcaklıktaki parçalar:** LED'in ışığı ve ileri gerilimi eklem sıcaklığıyla veri sayfasının eğrisini izler.
- **Yüzen parçalar ve sıvılar:** açık suda batan hacim, kaldırma merkezi ve metasantr yüksekliği; bir kabın sıvısı ve bir kesitten geçen debi ölçülür.

## 0.12.0 — 4 Aralık 2026 (Erken erişim)

**Fizik derinliği ve doğrulama; proje merkezli arayüz. Çözücüler arasında bir enerji defteri, sıvı, ısı ve temas birbirini doğru görür; proje bir klasördür, gezgin tek gezinme, robot ve analiz kendi belgeleridir.**

### Yeni

- **Proje bir klasör:** başlangıç sayfasında **Yeni proje** (ad, yer, şablon). Gezgin tek gezinmedir: başlığındaki **+** devre ve kart, robot, parça ya da dünya ekler; sağ tıkta yeniden adlandır (o belgeyi kullanan dünyalar yeni ada bağlanır), çoğalt, dışa aktar, içe aktar, sil. Son açık proje bir sonraki açılışta gelir.
- **Şablon kapakları:** her şablonun kapağı şablonun kendisinden 3B çizilir (devrede kart ve parçaları, robotta robot, dünyada sahnesi); devre, robot ve dünya şablonları tek listede, tür etiketi yok. Yeni proje penceresi seçilen şablonun kapağını gösterir.
- **Robot kendi belgesi:** kendi Montajı olan bir dosya; birden çok projenin kartını ve parçasını alır, dünyaya dosyasına bağlı robot olarak konur. Bir projenin Montajı robot belgesi olarak kaydedilebilir.
- **Analiz bir belge:** kaydedilen render (.rwanalysis) dünyasını hatırlar, gezginden dünyasıyla açılır, kendine kaydedilir; **Yeniden koş** ve **Bütün çalışmaları sırayla koş** (render sırası).
- **Parçalar modellerine canlı bağlı:** Parça sayfasında model kaydedilince açık Montaj ve dünyalardaki parçaları yerlerinde güncellenir; kapalıyken değişeni dünya açılınca söyler.
- **Fareyle bekleyince önizleme:** gezginde, sahne ağacında, devrenin parça listesinde ve şablon kartlarında satırlar tek satır; ayrıntılar bekleyince açılan kartta.
- **Dayanım analizinde frekans yanıtı ve geçici yük:** parçanın doğal frekansları, yük sallanınca genlik eğrisi (her kip bir tepe), ani yükte ya da darbede yer değiştirme; dinamik büyütme katı. API: `part.frequency_response`, `part.transient`.
- **Render:** kuvvet akışı (yükün eklemlerden geçişi, parçalar yarı saydam); temaslar ve kareler arasındaki darbeler, radyo bağlantıları, kolların çalışma alanı, pilin ısınması ve devre verimi; parçaların içinde alanlar (kesit ve eş değer yüzeyi); ısı kamerasında en sıcak noktalar; enerji defterinin akış şeması.
- **3B görünüm:** ortam engellemesi, cam ve suda kırılma, her sırada saydam katmanlar, ölçülmüş yüzey pürüzlülüğü ve kabartma, aynı ağın kopyaları tek çizimde; Dünya görünümünden PNG, MP4 ve kayıtlı kamera görünümleri.
- **Parçalar ve makineler:** kasalı fanlar, ısıtıcılar ve Peltier, sıvı pompası, sıvı selenoid valf, tek etkili silindir ve döner eyleyici, acil durdurma, emniyet rölesi ve kapı anahtarı; on bir parametrik robot parçası; üretim hattı şablonu.
- **Manyetik kuvvet:** kalıcı mıknatıs (her parça mıknatıs olabilir: N35 … N52, ferrit), doğrusal solenoid ve tutucu elektromıknatıs çeliği çeker; mıknatıs veri sayfasına %8, solenoid eğrilerine %10 içinde.
- **3B hava, iki yönlü:** "3B hava" bileşeniyle parça dünyada kendi akış kutusunda uçar; hava onu iter ve büker, o da havayı. Akış çözücüsünde yerel ağ inceltme (iç içe ince kutu), dönen geometri (Magnus) ve yüksek Reynolds doğrulamaları; sonlu kanatta açıklık boyunca stall.
- **Devre ve PCB:** DC tarama ve parça değeri taraması, osiloskopta FFT, PCB ısı katmanı, sürüm karşılaştırma (Dosya → Önceki sürümler → Karşılaştır), PLC için fonksiyon blok diyagramı (FBD), ölçüm grafiği.
- **Parça sayfası:** esnek bölgeler ve canlı menteşe, CAD gibi ölçüm, içe aktarılan ağların onarımı, özellikler sekmeli, kütüphane bir Ekle paneli.
- **API ve başsız:** `energy.balance`, `sim.accuracy`, `world.edit` ile birleştirme (`join`), `start: rest`, tekerlek odometrisi, kartın, parçanın ve montajın API'den kurulması, başsız kablolar uygulamanın modellerinin pinlerine takılıyor.

### Değişenler

- **Arayüz daha sık:** otomatik ölçek büyük ekranda büyütmüyor, yazılar ve satırlar küçüldü; şema teknik çizim gibi ince çizgili ve küçük yazılı; panellerde, iletişim kutularında ve başlangıç sayfasında açıklama yazısı yok, ipuçları yalnız ad ve kısayol: adlar, değerler, durumlar ve uyarılar kalır.
- **Sayfa başına tek araç çubuğu:** PCB'nin kartın üstündeki görünüm şeridi araç çubuğuna geçti, seyrek işler **…** menüsünde ve komut paletinde.
- **Üç 3B editörde aynı gezinme:** Parça, Montaj ve Dünya aynı fareyle (orta tuş döndürür, Shift+orta ve sağ tuş kaydırır), aynı görünüm küpüyle; sağdaki panel her sayfada **Özellikler**.
- **Tek boşluk sistemi:** kenar boşlukları 2 px ölçeğinde, tokenlarıyla; token denetimi boşluğu da izliyor.
- **Logo ve dosya simgeleri:** logo hiçbir yerde kutu içinde değil (uygulamada temanın yazı rengiyle, simgede yuvarlak); dosya türü simgeleri tek renk, yazısız, yalnız sembol.
- **İlk robot rehberi:** yalnız ilk açılışta sorulur (**Atla** ile geçilir), sonra **Yardım → İlk robot rehberi**; başlangıç sayfasında düğmesi yok. Başlangıç sayfasında **Boş proje** kartı.
- **Dünyada düzenleme yalnız değişeni yeniden kuruyor:** ×4 sahnelerde bir düzenleme 30–50 ms.

### Düzeltmeler

- Render'ın açıklayıcı çizimleri (izler, oklar, kuvvet çubukları, akış çizgileri, kesitler) gölge düşürmüyor.
- Grafikler sık veride sahte tepeler çizmiyor.
- Başlangıç sayfası kendini sonsuza dek yerleştirebiliyordu.
- Gezginden açılan bir .rwanalysis devre projesi gibi okunuyordu.
- Delik kenarındaki gerilme ağın ızgarasının nereye düştüğüne bağlıydı.
- Temas ve uçuş ağırlıklı dünyalarda fizik sekiz kata kadar yavaşlamıştı.

### Fizik

- **Kumaş, kâğıt ve kubbe:** kumaş olarak işaretlenen parça, malzemesi gibi uzayan, kayan, eğilen ve burulan bir yapraktır: masaya serilir, bayrak gibi dalgalanır, eğik yüzeyde sürtünmesine göre tutar ya da kayar. Kâğıt katlanınca kat izini tutar, pamuk açılır; düşen kâğıt düz bir yaprağın hızıyla iner. Küreye serilen yaprak, yükü kabuk gibi taşıyan bir kubbedir.
- **Açık su:** parçacıkla doldurulamayacak kadar büyük havuz, göl ya da deniz parçası; dalgası ve akıntısıyla. Tekne, şamandıra ve su altı robotu yerel yüzeyin altındaki suyla yüzer; oyuk tekne kenarından su alana kadar yüzer, sonra batar.
- **Fazla eğilen parçalar:** esnek kirişin eğilmesi malzemesi gibi pekleşir, esnek plaka kalıcı eğik kalır, kopma uzamasını geçecek kadar bükülen şerit kırılır.
- **Temas ve sürtünme:** bilyenin darbesi iki malzemenin Hertz temasını izler; sürtünme kaymaya başlamadan hemen önce daha yüksek (yapış-kay), ıslak yüzeyde daha düşüktür; iki yüz arasındaki ince sıvı filmi sıkışırken onları yastıklar.
- **Isı:** parçalar birbirine ışır, sıcaklıkla büyür (mil burcunda sıkışabilir), soğukta kırağı tutar; kapalı kapta basınç kapağı kaldırır.
- **Hızlı dönen parçalar:** hareketli bir çerçevede hızlı dönen tekerlek ya da rotor jiroskop gibi presesyon yapar.
- **Esnek parça katı parçalara karşı:** iki mesnet üstündeki cetvel kiriş kuramının dediği kadar sarkar; iki çene arasında sürtünmesine göre tutulur ya da kayar.

## 0.11.0 — 2 Aralık 2026 (Erken erişim)

**Proje yapısı ve arayüz: kopyalar yerine bağlar. Bir robot dünyaya projesine bağlı konur ve proje değişince güncellenir; arayüz daha az sorar, daha az tıklatır.**

### Yeni

- **Dünyada projesine bağlı robotlar:** bir projenin montajı (kart, parçalar, şasi, eklemler, kablolar) Kartlar › Robot ekle ile dünyaya tek parça konur. Proje değişince dünya açılırken söylenir; Güncelle robotu yerini, dünyaya kurulan kablo ve eklemleri ve dünyada değiştirilen değerleri (kalın ve noktalı görünür, Kaynağa döndür geri alır) koruyarak getirir. Tek başına konan kartlar da projelerini izler. Birden çok robot bir dünyada kendi koduyla koşar. PCB'de ayak izi olsa da motor, pil ve modüller montajda ayrı gövdedir.
- **Proje haritası:** Dosya → Proje haritası klasördeki projeleri, dünyaları, parçaları, analizleri ve kayıtları gösterir; her projenin hangi dünyada robot ya da kart olarak kullanıldığı ve güncel olup olmadığıyla. Bir proje kaydedilince onu kullanan dünyalar söylenir.
- **Arayüz:** soru yerine Geri al'lı bildirimler ve zil; Geri al neyi geri aldığını söyler; uzun sağ tık menüleri yazınca aranır, Dünya'da Shift+A ya da boş yere sağ tık aranabilir Ekle menüsünü açar; bütün sağ tık menüleri tek düzende; sayı alanlarının etiketi sürüklenince değer değişir; iki-üç kısa seçenek yan yana, evet/hayır ayarları anahtar; birden çok nesne birlikte düzenlenir; Bileşen ekle en üstte; Çalıştır'ın yanında seçenekler oku; Tab ile denetçide alandan alana geçilir; sol ray ve kart başlıkları klavyeyle ve ekran okuyucuyla kullanılır; Analiz ve Yeni başlayan çalışma alanları (simgelerin yanında yazılar).
- **Fırçalar:** pist fırçası zemine çizilen çizgiyi yumuşatıp çizgi izleme bandı yapar; engel serpme kutu, taş ya da direkleri birbirine değmeden dağıtır; [ ] ve Shift+teker fırçaların ortak denetimi.
- **API ve başsız:** devre API'den kurulur (`circuit.new`, `circuit.edit`); çizim arduino-cli ile derlenir (`firmware.build`); tasarım optimize edilir (`experiment.optimize`: CMA-ES, Bayes, Pareto); koşu birkaç satırla anlatılır (`analysis.summary`); gerçek bir kayıt simülasyonun yanına konur (`analysis.compare`); projeler git'te okunur fark verir; sürümlü gözlem şeması, görev dosyaları, uzak MCP; robotlar ve proje haritası (`world.links`, `project.map`); yanlış yazılmış alanlar ve yakın adlar önerilerle; ESP32, Pico ve STM32 kodu başsız araçta.
- **Öğrenme:** sıfırlamada alan rastgeleleştirme (kütle, sürtünme, sensör gürültüsü, eylem gecikmesi), eğitimin kaydı ve grafiği (`TrainingLog`).

### Düzeltmeler

- `world.edit` ile kurulan bir dünyanın anlık görüntüsü geri yüklenince kabloları ikiye katlanıyor (2 → 4, RC devresinde 3 → 6) ve devrenin değerleri değişiyordu; düzenlemeden önceki adımlar da yeniden atılıyordu.
- Tek ışınlı mesafe sensörü alt sınırının altındaki uzaklığı geçerli okuyordu; `sensor.add` en küçüğü en büyüğünden büyük aralığı, negatif uzaklığı ve sınır dışı sayıları kabul edip sessizce kırpıyordu.
- `sensor.add` ile eklenen sensör bir sonraki `world.edit`'te kayboluyordu.
- Dış incelemenin öteki bulguları: API'den sürülen motorlar veri sayfası hızında, yanlış yazılmış alanlar reddediliyor, bulunamayan ad en yakınıyla söyleniyor.

### Fizik

- **Eklem zincirleri tek sistem:** gövdeleri üzerinden bağlı eklemler (robot kolu, halka zinciri, hafif halkalardan asılı yük) her geçişte tek sistem olarak çözülür. İki 10 g'lık halkadan asılı yük, 1:1'den 100 000:1'e her oranda menteşeleri 0,004 mm açar; önceden 1000:1'de 8,8 mm açıyordu, 17 000:1'de çözücü bozuluyordu. Paralelkenar bağlantı ve iki yataktaki mil gibi kapalı döngüler de çözülür.
- **Teller uzar ve kopar:** gerilen tel önce kıvrımını açar, sonra yükü bakır taşır: akar, pekleşir, kopma uzamasında kopar ve devresi açılır. Düzleşen telin kuvvetini katı çözücü taşır, bu yüzden ağır bir yükü tutan ince tel de kararlı çözülür. 30 cm'lik 22 AWG tel 71,6 N'da %45,7 uzayıp kopar. Kalıcı uzama kalır. Tuttuğu 2 kg'lık yük 25 cm'den düşünce teli koparır.
- **Mesh bölgeleri:** bir modelin seçilen yüzlerinden oluşan bölge esner, kalanı rijit kalır. Fizik modeli bölgenin ayırdığı rijit parçalara böler; aradaki bandı yüzlerinden ölçer (kalınlık, boy, en, katlanma ekseni) ve canlı menteşe olarak eğer. API'de `region.list` ve `region.set` var; yüzleri parça düzenleyicide seçmek 0.12'de geliyor.
- **Profil çözücünün içini gösterir:** `sim.profile`, katı cisim çözücüsünün evrelerini ayrı verir: çarpışmanın kutuları ve temasları, kısıtların kurulumu, çözücünün geçişleri, gevşetme, eklem yükleri. Alt adım sayısını ve esnek gövdelerin kendi işini de verir.
- **Buharın kütle dengesi doğrulandı:** kapaklı bardakta suyun her gramı her adımda bir yerdedir: bardakta, buharda, siste, kapakta, geri damlamış ya da odaya karışmış. Toplamı son mikrograma kadar korunur.
- Lehimli bir tel ucu, fişli uç gibi yuvasından çıkıyordu; artık tutar, çok çekilen tel kopar.

## 0.10.0 — 1 Aralık 2026 (Erken erişim)

**AI ve başsız: bir ajan simülasyonun tamamını görür, üzerinde deney yapar ve sonuçları ile raporları makinenin okuyacağı biçimde, uygulama açılmadan alır.**

### Yeni

- **Uygulama açılmadan deney ve raporu:** `experiment.run` API'den tasarlanmış bir deney koşar (etkenler, tohumlu tekrarlar, her ölçüt kabul ölçütüyle değerlendirilir ve teorinin yanına konur), `analysis.run` bir koşuyu render'ın kaydettiği gibi kaydeder, `analysis.video` oynatmasını GIF yazar (gölgeler, her karenin zamanı, düşüş yandan) ve `analysis.export` kararı, her koşuyu, videoyu ve grafikleri tek bir HTML sayfasına koyar; her deney CI için `junit.xml` de yazar. Yeni ölçüler: bir an (`time <= seviye`), periyot, eğim. `python/examples/paper_drop.py` A4 kâğıt düşürmeyi böyle yaklaşık 13 s'de yapar.
- **Anlık görüntü ve itilen olaylar:** `sim.snapshot` koşuyu saklar, `sim.restore` onu bit bit geri getirir (kartların yazılımı, devre, fizik); aynı noktadan başka bir yol denenir. `events.subscribe` koşunun olaylarını yoklanmadan, adımlar sürerken iter.
- **Render'ın hesapladığı her şey API'den:** raporlar (hareket, eklemler, temaslar, yorulma, spektrum, enerji, güç), her kanal, oynatmanın istenen andaki resmi (gerilme, yorulma, sıcaklık ya da hızla boyanmış), sıcaklık ve gerilme alanları, LiDAR taramaları, akışın kareleri ve kalıcı kodlarıyla olaylar; `sim.profile` koşuyu hangi çözücünün yavaşlattığını söyler.
- **Ekransız resim ve veri:** `render.frame` renk, derinlik, sınıf ve nesne maskeleri ve nokta bulutu verir; ışığın yönü, pozlama ve gölgeyle. Işığı ve renkleri değişen görüntü veri setleri COCO ve YOLO için yazılır; nokta bulutları PCD ve ROS `PointCloud2` olarak; dünya API'den kurulur ve düzenlenir; başsız araç Modbus TCP ve OPC UA ile bir kapsayıcıda çalışır.
- **Açık kıyaslama dünyaları:** `benchmarks/` serbest düşmeyi, bir sarkacın periyodunu, PLC'li bir hidrolik silindiri ve kâğıt düşürmeyi her CI koşusunda teoriyle karşılaştırır (serbest düşme %0,005, sarkaç %0,1 içinde).
- **AI asistanları için:** MCP sunucusuna `run_experiment`, `save_state`, `restore_state`, `solver_profile`, `run_analysis`, `plot_channels`, `render_replay`, `replay_video`, `export_report` ve `analysis_report` geldi; bir rehber sayfası ([15. AI ajanları](15-ai-ajanlari.md)) araçları API'nin yanında ve uygulama açılmadan bütün bir deneyi gösterir, site dil modelleri için `llms.txt` verir.
- **Canlı menteşe:** **Bileşen ekle → Canlı menteşe** kutu biçimli bir parçaya kendi malzemesinden katlandığı ince bantlar verir (kapaklı kutu, klips, tepsi): her bant eğilir, akar ve katlanışının bir kısmını tutar, her katlanışta yorulur, uzama sınırını geçince yırtılır (0,4 mm'lik PLA bandı 26°'de; polipropilen 180° katlansa da yırtılmaz). Kart bandın rijitliğini ve sınırlarını, çalışırken her bandın açısını, uzamasını, kalıcı açısını, katlanmalarını ve yorulmasını yazar; API okur (`hinge.get`), deney ölçer. Malzemelere polipropilen eklendi. Bandı parça düzenleyicide parçanın üstünde seçmek sonraki sürümde.
- **Render:** yedi yeni türüyle sonuç kataloğu ve raporu (HTML); 3B'de yorulma hasarı; ısıl harita; günlüğüyle yükleme ekranı; kameraların görüntüsü ve oynatmada her sensör (LiDAR noktaları ve ışınları, çizgi sensörlerinin lekeleri, okuma kartı); istenen yere konan ve akış gibi okunan akış kesiti; uçan cismin havası, onu izleyen bir kutuda.

### Düzeltmeler

- Modbus TCP modülü simülasyon yoğunken de yanıt verir: sunucusu ortak iş parçacığı havuzunu bekliyor ve bir istemciyi zaman aşımına düşürebiliyordu.
- Bir deneyin anı artık ne kadar sık örneklendiğine bağlı değil (gövdenin durumu fiziğin onu hesapladığı anla tarihlenir).
- Esnek gövde render raporlarında tek gövdedir; parçaları ayrı satırlar, aralarındaki eklemler de eklem olarak listeleniyordu.
- Çok gövdeli oynatmanın resimleri ve videoları tek gövdelininki kadar hızlı.

### Fizik

- **Düşen kâğıt gerçekteki gibi düşer:** hiçbir şeye bağlı olmayan ince bir levha (kâğıt, kart, gevşek bir plaka) havada yalnız sürüklenmez. Andersen, Pesavento ve Wang'ın (2005) düşen levha modeli, üç boyutta, ona ötelenmesinden ve dönüşünden kaldırma, açısına göre sürükleme ve taşıdığı havayı verir: levha çırpınır ya da takla atar. Suda düşen alüminyum levha ölçülen hızların %11 içinde çırpınır. **A4 kâğıt düşürme** şablonu 1,5 m'den yaklaşık 1,6 s'de iner.
- **Havasının üstüne iner:** yere ya da masaya yaklaşan levhanın altındaki hava kenarlarından sıkılarak çıkar (Reynolds ince filmi, yüzün üstünde çözülür). Düz düşen kâğıt yere çarpmaz, en çok ağırlığının 3,5 katıyla itilir; önceden raporda 153 g darbe görünüyordu. Son yarım milimetrede Stefan yasasıyla batar; yana itilen yaprak havasının üstünde 1 m kayar.
- **Kâğıt eğilir:** şablonun kâğıdı 0,1 mm kalınlığında esnek bir plakadır ve tek yaprak olarak uçar. Köşesiyle yere değen yaprak orada eğilir; darbe rijit yaprağınkinin onda biri kadardır.
- **Parçanın içindeki sıcaklık:** malzemesi ve biçimi gerektiren parça (plastik bir parça, uzun ince bir metal) tek sıcaklık değil, kendi katısı üstünde bir hücre ızgarasıdır. Isı geldiği yerden girer, uzak uç geç ısınır, her bağlantı oturduğu hücrenin sıcaklığıyla zayıflar.
- **Plakanın gerilmesi hücre hücre:** esnek plaka her hücresinin gerilmesini tutar; render'ın gerilme görünümü plakayı hücre hücre boyar.
- **Pervaneler render'ın havasını itki diski olarak iter:** 90 m/s'lik pervane uçları bütün uçuşa çok küçük bir adım dayatıyor ve havayı taşırıyordu. PS5 uçağının 7 s'lik uçuşu artık kararlı, 5,9 cm'lik hücrede çözülür.
- Hiçbir şeyin tutmadığı bir gövde artık havada uyumaz: hava yastığında batan yaprak zeminin yarım milimetre üstünde donuyordu.
- Bir milimetreden ince çizilen esnek plaka kendi kalınlığıyla eğilir: 0,1 mm'lik bir kâğıt bin kat sert eğiliyordu. Esnek gövdenin parçaları darbelerini bütün gövdenin ağırlığıyla ölçer.
- İnce çizilen bir yaprağın kaldırma kuvveti kendi hacmindendir: kâğıdınki on kat büyüktü.

## 0.9.0 — 1 Aralık 2026 (Erken erişim)

**Doğruluk ve görünürlük: her arıza görünür, her giriş doğrulanır, belgeler uygulamayla aynı adları kullanır.**

### Yenilikler

- **Tek arıza modeli:** yanan devre parçası, kopan kablo, STOP ya da FAULT'a düşen PLC, arızaya geçen makine, kopan eklem ya da parça, duran çözücü aynı yoldan geçer: **Olaylar**'da arıza olarak yazılır, nesnesini bir sonraki çalıştırmaya dek işaretler (yanan parça kömürleşir, öteki arızalar kırmızı yanıp söner; sahne ağacında ve denetçide nedeni), **Sorunlar**'da **Çalışmadaki arızalar** altında listelenir ve **Arıza olunca simülasyonu duraklat** açıksa türü ne olursa olsun zamanı durdurur. API'de aynı arızalar alanıyla (`circuit`, `cable`, `machine`, `mechanics`, `vehicle`, `solver`) `failure` olayı olarak, `sim.status`'ta `faults` listesi olarak gelir.
- **Olay listesi düzenli:** her satırın noktası türünü söyler; listenin üstündeki düğmeler her türü sayısıyla gizler ya da gösterir, satırlar kaynağa göre gruplanır, kutuda aranır; bir arıza satırı arızalı nesneyi seçer.
- **Her sayı kutusu aynı kuralla okur:** sayı, hesap, elektriksel birimlerde SI öneki ("4k7", "100n", "3V3") ve ardından birim; ondalık ayırıcı nokta da virgül de olur, binlik ayırıcı yoktur. Okunamayan, sonsuz, akla yatmayacak büyüklükte ya da aralık dışı bir değer sessizce alınmaz: kutunun altında nedeni yazar ("En çok 50 m olabilir."), değer sınıra çekilmez; yazarken değerin nasıl okunduğu görünür ("= 4.7 kΩ").
- **PLC ve HMI çalışmadan denetlenir:** derlenmeyen bir PLC programı ve PLC'sinin programında olmayan bir değişkene bağlı panel öğesi (yazım hatalı "Sicaklk") **Sorunlar**'da **PLC ve HMI** altında listelenir; HMI tasarımcısı en yakın adı önerir. Derlenmeyen bir programı kaydederken sorulur.
- **Alt düzenleyicilerde geri alma:** ölçülü eskiz, footprint düzenleyici ve parça oluşturucu her değişikliği geri alır (Ctrl+Z, Ctrl+Y), kaydedilmemiş değişikliklerle kapatırken sorar.
- **Render'da yeni:** görünümdeki bir noktanın değerini her karede veren iğneler; sonuç yuvaları ve grafiklerde imleçle ölçüm, FFT, ikinci eksen; akışın akım çizgileri, hız kesiti ve sıvının parçalara basıncı; gerilme, sıcaklık ve kablo akımı için ortak renk ölçeği (aralık, logaritmik, eşik); PNG, PNG dizisi, GIF ve Windows'un kendi kodlayıcısıyla MP4; bir sonraki render'ın tahmini süresi; radyonun ve fiziksel kabloların kayda girmesi ve kaydedilmeyenlerin listesi.
- **İçe aktarmada birim sorulur:** STL, OBJ ve PLY birim taşımadığı için içe aktarmadan önce birim sorulur, çıkacak boyut gösterilir ve olağandışı boyutta uyarılır.
- **Çarpışma şekli sayıyla:** denetçi, fiziğin çarpıştırdığı şeklin hacmini modelin hacmine oranla ve başsız koşunun kutusunu söyler.
- **Özelliklerin durumu:** doğrulama sayfası her özelliği referansla doğrulandı, işlevi sınandı ya da deneysel diye listeler; uygulamada deneysel özelliklerin yanında bir işaret durur.
- **Deneylerde kabul ölçütleri** ve API adlarıyla ölçüm (`machine:`, `pin:`, `pose:`); başsız araçta bir adım sürerken `ping`, `sim.status`, `sim.cancel`.
- **AI asistanları için:** MCP sunucusu (`python -m robotwin.mcp`) RobotWin'i bir AI asistanına mühendislik aracı olarak sunar: dünya yükler, zamanı ilerletir, sensörleri okur (kameranın karesi resim olarak gelir), eyleyicileri sürer, olayları ve arızaları okur. API, Dünya sayfasının 27 hazır dünyasını uygulamadaki adlarıyla açar; `hello`, deney raporları ve toplu koşular sürümü, commit'i ve sistemi kaydeder.

### Düzeltmeler

- Bir kutuya yazılan değer artık sessizce alınmaz: dirence "abc" yazılınca 1 kΩ olmaz, "∞" ve "1e308" hiçbir yerde kabul edilmez.
- Uygulamada makine ve PLC arızası yalnız uyarıydı, kopan eklem nesnesini işaretlemiyordu; ikisi de arızadır.
- Bir kameranın gördüğü artık bilgisayarın hızına ve grafik ayarına bağlı değil: kare zamanında çekilir, hep aynı kalitede çizilir.
- Kod düzenleyici okuyamadığı (ikili ya da UTF-8 olmayan) bir dosyanın üzerine yazmaz.
- Dünya'nın olay listesi, sonu görünürken en yeni satırı izler; okumak için yukarı kaydırılmışsa yerinde kalır.
- Çalıştır'a basınca pencere çizim derlenirken donmaz; ilk robot rehberi takılmaz; merdiven düzenleyicinin yorumları dünya çalışırken yazılabilir.
- API istekleri ya hep ya hiç uygulanır, parametreler yalnız sonlu sayıdır, hatalar İngilizce ve kararlı bir nedenle gelir.
- Eski sürümlerin kaydettiği dosyalar: 0.8.0 ve 1.7.0'ın kaydettiği bütün örnek dünyalar ve projeler testlerde açılıp çalıştırılır.

### Fizik

- **Yüz koşu bit bit aynı:** birden çok çekirdeğe dağılan bütün hesapları (adalar, temas arama, kablolar, sıvı) kullanan bir sahne yüz kez koşulduğunda her koşunun bütün durumu aynıdır.
- **Güçlü yerçekimi:** kayma, durma yolu, küp yığını, sarkaç ve çelik cetvel 1, 10 ve 100 g'de kuramla karşılaştırıldı; 100 g'de sonuçlar 1 g'dekilerle aynı (sarkaç periyodu %0,03 içinde, menteşe 4,6 µm açılır).
- **Yüz dişlilik dizi:** 20 ve 40 dişli sırayla 100 dişli, her bağ %98 verimli: son dişli oranların çarpımıyla döner (10⁻⁵ içinde), motor yükün torkunu verimlerin çarpımıyla öder (1/0,98⁹⁹, %0,01 içinde), dizi kararlı döner.
- **Dengesiz rotor:** eksenden 50 mm'de 10 g taşıyan disk, yaylı ve sönümlü kızaktaki çerçevesini zorlanmış salınım kuramının %0,5 içinde sallar; rezonansta motorun verdiği iş sönümleyicinin aldığına %0,05 içinde eşittir.
- **Yüzen tekne:** 100 g yük taşıyan içi boş PLA tekne Arşimet'in söylediğinden 1,8 mm sığ yüzer (22,3 mm, kuram 24,1); 10° yatırılınca yükü tabanındayken doğrulur, yükü direğin tepesindeyken alabora olur.
- **Fanla soğuyan devre:** motorun döndürdüğü pervane yanındaki 10 Ω 2 W direncin üstüne 9,2 m/s hava gönderir; direnç bir dakikada durgun havadaki 97 K yerine 81 K ısınır, aynı hızdaki rüzgârda da 81 K.
- **İki kart, bir motor:** gerçek yazılımlarıyla iki Uno aynı DRV8833 kanalının birer girişinde: birinin PWM'i motoru döndürür, öteki de PWM verince köprü fren ile boşta arasında gidip gelir ve motor durur.
- **Gecikme ölçümü:** deneylerde yeni ölçüt `latency:kaynak@eşik -> kaynak@eşik`, bir nedenin eşiğini geçmesinden sonucun kendi eşiğini geçmesine kadar geçen süredir. Bir Uno döngüsünde kod bir adım, sürücü 1,37 ms, motorun akımı 1,9 ms, motorun yarı hızı 19 ms tutar, her kenarda aynı.
- **Ağ kalitesi:** her gerilme sonucu ağının en-boy oranını, ölçekli Jacobian'ını ve eğri elemanların Jacobian oranını yazar; kötü biçimli eleman varsa sayısını ve en kötüsünün yerini söyler.
- **Havanın ızgarası:** zamanla çözülen hava notlarında hücre boyunu, en küçük parçanın kaç hücre olduğunu, sınır tabakayı ve y+'yı yazar; dört hücreden ince bir parçada ve hücre bütçeye göre büyüdüğünde uyarır.
- **Sıvının basınç haritası:** sıvının bir parçaya basışı yüzeyinde iki parçacık aralığı genişliğinde hücre hücre tutulur ve render'a kaydedilir. 3 cm sulu bardağın tabanı ρ·g·H'yi ortasından kenarına %3 içinde okur; hücreler suyun ağırlığını %0,2 içinde taşır.
- **Kütleleri çok farklı bağlı cisimler:** ölçüldü ve mekanik sayfasında sınır olarak yazılı. 10 g'lık halkalardan asılı yükte eklemler 100:1'de 0,9 mm, 1000:1'de 8,8 mm açılır.
- **Modelin varsayımları:** fizik sayfaları başsız sürümle masaüstü arasındaki farkı ve kanat olmayan gövdelerin havada yalnız sürüklendiğini yazar (düşen kâğıt çırpınmaz, düz düşer).
- **Düzeltmeler:**
    - Motor sürücüleri enerji üretiyordu: anahtar direnci ters işaretliydi, 12 V'luk köprü 10 Ω yüke 15 V veriyordu. Artık çıkış akımla düşer; motorların hızı ve akımı biraz değişir.
    - DRV8833 iki girişi LOW iken fren yapıyordu; veri sayfasındaki gibi artık boşta kalır, iki girişi HIGH iken fren yapar. L298N artık 1,4 V doyma + 1,15 Ω düşürür (veri sayfasının 1 A'de 2,55 V'u, 2 A'de 3,7 V'u).
    - Dişli dizileri yük altında esniyordu: 100 dişlide son dişli 2 s'de turunun %12'si kadar geride kalıyordu. Bir gövdeden bağlı dişliler artık birlikte çözülür; fark %0,2.
    - Eklem yayları kendi başına sönümlüyordu: 10 Hz'lik yaylı çerçeve rezonansta %14 kısa sallanıyordu. Artık sönüm yalnız sönümleyiciden gelir.
    - 100 g'de 1 ms adımla küp yığını kendi içine çöküyordu; sahne artık kendi yerçekiminin saatinde çözülür.
    - Eklemler enerji kaçırıyordu: sürtünmesiz çift sarkaç bir dakikada salınım enerjisinin %87'sini kaybediyordu, artık %20'sini.
    - Render'ın gerilme çözümü eklemin momentini iki noktadan alıyordu: duvara kaynaklı konsol kökünde 33,5 MPa okuyordu (kuram 14,2), artık 14,13 MPa.
    - Yuvarlak parçaların gerilme ağında yüzeyde ince elemanlar kalıyordu (kürede %2,4); artık kalmıyor, yüzey yine yuvarlak.
    - NaN ya da saçma büyüklükte bir boyut, kütle, konum ya da yerçekimi dünyayı bozuyordu; artık okunduğu yerde parçanın kendi değeriyle değiştirilir ve Sorunlar'da listelenir. Kütlesi 0 olan parça her yerde otomatik kütle alır.
    - Bardağın basınç haritası ayna hücreleri birleştirip tabanın ortasında 500 Pa okuyordu (ρ·g·H 294), köşedeki itişin yukarı payı da kayboluyordu. Artık taban ortasından kenarına 286–297 Pa okur.
    - Aracın MPU-6050'si ivmeyi yirmi dilimden birinde yirmi katı okuyordu; artık mekaniğin kendi adımındaki ivmeyi okur.
    - Patlayan PET şişe lülesinden 6,5 kN itkiyle kalkıyordu: yırtık, çapın %30'una büyümüş bir lüle sayılıyordu. Artık kap yan duvarındaki yırtıktan yana doğru boşalır; 10 bar'da patlayan şişe rampasında devrilir, kalkmaz.

## 0.8.1 — 1 Aralık 2026 (Erken erişim)

**Acil düzeltmeler: emniyet, güvenlik ve veri kaybı. 0.8.0'ın bağımsız incelemesinde başsız deneylerle bulunan hataların hepsi düzeltildi ve her biri bir testle korunuyor.**

### Düzeltmeler

- **PLC STOP'ta çıkışlar:** arızayla STOP'a düşen PLC'nin valf çıkışı taramalar arasında enerjili kalıyor, silindir stroğun sonuna gidiyordu. Artık çalışmayan bir PLC her adımda bütün çıkışlarını kapalı tutar; Modbus bobinleri ve OPC UA değişkenleri de temizlenir.
- **Makine arızaları:** PLC STOP'u, derleme hatası ve enjekte edilen arızalar başsız koşuda ve API'de görünmüyordu. Artık olay kanalında arıza olarak görünür, nesne `failed` listesine girer, `--run` 5 koduyla biter, deneyde o koşu başarısız sayılır.
- **Otomasyon API'si:** dünya olmayan bir dosya sunucuyu çökertiyordu; artık her hata bir yanıttır. Sunucu varsayılan olarak belirteç ister, dosyaları yalnız çalışma klasöründe okur ve yazar, satır, toplu istek, adım ve istemci sayısını sınırlar, bir web sayfasının isteğini okumadan kapatır. ROS köprüsünün komut konusu kısa bir yöntem listesiyle sınırlı.
- **Dünya'da geri alma:** belgenin yalnız bir kısmı geri geliyordu (eşleşmeler, HMI, katmanlar, oda ışığı gelmiyordu); silinip geri getirilen kart devresiz ve kodsuz dönüyordu. Artık bütün belge, kartların devresi ve koduyla birlikte geri gelir.
- **Yedekler ve ayarlar:** farklı klasörlerdeki aynı adlı iki proje yedek geçmişini paylaşıyordu; artık her belgenin kendi yedekleri var. Ayarlar, panel düzenleri ve çalışma alanları yarım yazılamaz; okunamayan dosya ezilmeden önce kenara alınır ve uygulama bunu söyler.
- **Onay pencereleri:** silme onaylarında Enter "Sil"e basıyordu. Artık yıkıcı bir düğme hiçbir zaman varsayılan değildir; Enter Vazgeç'e basar.
- **ESP32 yalıtımı:** korumalı alan kurulamayınca çizim sessizce uygulamanın içinde çalışabiliyordu. Artık olay günlüğü çizimin nerede çalıştığını her zaman yazar; başka bir bilgisayardan gelmiş ve güvenilmeyen bir dosyanın çizimi korumalı alan olmadan hiç çalışmaz.
- **Güncellemeler:** kurulum programı yalnız sürümün kendi verdiği özetle doğrulanıyordu. Artık sürümler imzalı; uygulama imzayı içindeki anahtarla doğrulamadan güncellemeyi çalıştırmaz.
- **Logo:** başlık çubuğundaki logo açık temalarda kayboluyordu; artık her temada aynı.
- **Besleme uyarıları:** parça adını iki kez yazıyordu.

### Yenilikler

- **Adım sırası denetimi:** render, koşunun başını bağlı çözücülerin sırası ters çevrilmiş olarak yeniden çalıştırıp farkı ölçer; zaman adımı denetimiyle birlikte açıksa sıranın etkisini adımınkiyle oranlar.
- **PLC'nin G/Ç'si okunur:** `machine.get` ve render kanalları I0–I7, Q0–Q7 ve tarama sayısını verir; `machine.get` PLC'nin neden STOP'ta olduğunu da söyler.
- **Linux'ta CI:** çekirdeğin testleri, başsız araç ve Python istemcisi Linux'ta da sınanıyor; belgelenen Python test komutu bütün testleri koşar.
- **Hata bildirimi şablonu:** sürüm, işletim sistemi, beklenen ve gerçek sonuç, günlükler; Headless, Python ve ROS bileşenleri.

### Fizik

- **Burkulan kiriş yay yapar:** iki ucu tutulu kiriş ısınıp Euler yükünü aşınca kazandığı boy ilk modunun yayına gider. Yay çizilir, eğilmesi gerilmeye eklenir, soğuyunca düzelir. 300 mm'lik çelik şerit +30 K'de ortasından 3,35 mm yay yapar (kuram 3,41 mm).
- **Plakalar ısıyla büyür:** esnek plaka sıcaklığıyla iki yönde α·ΔT kadar büyür; ankastre kenarı da onunla genişler. İki ucu tutuluysa büyüyemez ve ısıl gerilme taşır.
- **Yoğuşma eğimde akar:** parçadaki damla, ağırlığı temas çizgisinin tutuşunu yenince kayar ve yolundaki damlaları toplar. Eğik kapak alt kenarından damlar, bardağın duvarındaki film suya geri akar. Damlalar Dünya görünümünde ve render'da görünür.
- **Oda neminden çiy:** odanın havasının çiy noktasının altındaki bir parça, dünyada hiç su olmadan da havanın nemini toplar (soğuk kutu terler) ve gizli ısısını alır; üstüne çıkınca yoğuşma kurur. Dünyada su yoksa düşen damla yeni bir su olur.
- **Sıvıda parçacıktan ince türbülans:** sıvılar parçacık aralığından küçük girdapların sönümünü Smagorinsky modeliyle taşır; çalkalanan su daha gerçekçi yatışır.
- **Düzeltmeler:**
    - 200 mm'lik hidrolik silindir uç konumda 206,38 mm okuyordu. Uç kapakları artık sert durdurucu; konum strok içinde kalır, taşma ayrı bir büyüklüktür (`over`).
    - Buhar kapağının damlayıp damlamaması milyarda bir kelvine bağlıydı; Linux'ta hiç damlamıyordu. Kapağın altına sıçrayan su, suyun yüzeyi sanılıyordu. Buhar artık suyun yüzeyinden çıkar.
    - Sarkaç, esnek gövdeler ve buhar şablonu her platformda Windows'ta kaydedilen izlerle karşılaştırılır.

## 0.8.0 — 30 Kasım 2026 (Erken erişim)

**Erken erişimde ilk sürüm: esnek gövdeler, buhar ve sıvıların ısısı, gerçek taşıyıcı çizgi; Raspberry Pi Pico, STM32 ve Bluetooth; referans programlarla karşılaştırma; ilk açılışta hızlı kurulum.**

### Yenilikler

- **Erken erişim:** sürümler artık 0.x olarak numaralanır; bu, 1.7.0'dan sonraki ilk sürümdür. Uygulama sürümünün yanında "Erken erişim" yazar; 1.0–1.7 olarak yayımlananları güncelleyici eski sayar.
- **Esnek gövdeler:** kirişler, iki yönde eğilen plakalar, çubuklar, ovalleşip burkulan ince borular, kemer ve silindirik panel gibi eğri gövdeler ve kanatlar gerçek parça gibi eğilir ve burulur; gerilme, akma ve kalıcı eğilme, ısıl genleşme ve burkulma, bimetal şerit. Yeni şablon: **Esnek gövdeler**.
- **Sıvılar ve buhar:** sıvının kendi sıcaklığı; akmazlığı ve yoğunluğu sıcaklıkla değişir; buharlaşır ve havanın basıncına göre kaynar. Buhar odaya yükselir, sise döner, soğuk yüzeyde yoğuşup damlar; **Kaplamalar → Buhar yoğunluğu** görünmeyeni gösterir. Yeni şablon: **Buhar: kaynayan su ve soğuk kapak**.
- **Uçuş:** kanatlar gerçek taşıyıcı çizgiyle (Glauert'ün çözümüyle %0,5 içinde, AVL ile karşılaştırıldı); esnek kanat kendi kaldırmasıyla eğilir; motorlu planörün uçuş kartı kanatları yön dümeniyle düzler.
- **Yeni kartlar:** Raspberry Pi Pico ve Pico W (ikinci çekirdek, PIO, I²C, SPI, LED şeritleri, Bluetooth), STM32 Blue Pill ve Nucleo-F401RE; Uno'nun girişleri kendi çevriminde okunur.
- **Bluetooth ve ağ:** ESP32'de BLE (NimBLE ve Bluedroid), Bluetooth Classic ve BluetoothSerial, HC-05 / HC-06 modülü, Bluepad32 kumandaları; dünyada internet sunucusu (MQTT, HTTP(S), NTP, DNS, TLS); metal gövdeler radyoyu gölgeler.
- **ESP32:** LittleFS, SPIFFS ve Preferences ile yeniden başlatmada kalan flaş, WiFiManager, FastLED, WebServer, HTTPClient; MCPWM'nin tamamı; emülatörde RSA, SHA ve AES; hızlı modda derlenmeyen çizim kendiliğinden donanım uyumlu modda çalışır; üçüncü taraf kütüphane tablosu.
- **Ortam sensörleri:** NTC, LM35, TMP36, LDR, PIR, mikrofon, IR engel, yansıma ve toprak nemi sensörleri ölçtüklerini dünyanın kendisinden (ısı, ışık, hareket, ses, sıvı) okur.
- **Analiz:** yorulma (rainflow ve Miner toplamı), doğal frekanslar, render'da makineler, kirişler, sıvı ve esnek gövde kanalları; FMI 3.0 ve devreyi FMU olarak dışa aktarma; hidrolik silindir, valf ve ünite; osiloskopta maske testi ve referans izi.
- **Doğrulama:** MuJoCo, PyBullet, ngspice, KiCad'in DRC'si ve AVL ile aynı senaryolar; teoriye karşı 184 ölçüm; şablonların uzun koşusu ve uygulamanın bellek denetimi (soak).
- **Kullanım:** ilk açılışta hızlı kurulum (dil, tema, arayüz boyutu, rehber); cümleyle konuşan komut paletinde favoriler ve son kullanılanlar; Ayarlar'da "Sık kullanılanlar" ve "Değiştirilenler"; başlangıç sayfası pencerenin genişliğini kullanır, örnekler ve son işler kartlarda; çalışma alanları; Sorunlar panelinde hızlı düzeltmeler.
- **Büyük sahneler ve güvenlik:** bin nesnelik dünya açılır ve çalışır, çözücüler çekirdeklere dağılır, aynı kartın kopyaları belleği paylaşır; eklentilerde izinler ve imzalar, başka yerden gelen dosyalardaki koda güven onayı, ESP32 çizimleri yalıtılmış süreçte.

### Fizik

- **Esnek gövdeler:** kutu, plaka, çubuk, boru ve kanat gerçek parça gibi eğilir ve burulur. Plaka iki yönde eğilir, ince cidarlı boru ovalleşip burkulur, eğri gövdeler (kemer, halka, silindirik panel) kendi yayında durur. Gerilme, akma ve kalıcı şekil çalışırken izlenir.
- **Isı ve esnek gövdeler:** kiriş ısınınca uzar, iki ucu tutuluysa ısıl gerilme taşır ve Euler yükünde burkulur. Bimetal şerit Timoshenko'nun eğriliğiyle kıvrılır, malzeme sıcaklıkla yumuşar.
- **Sıvıların ısısı:** sıvı ıslattığı parçalardan ısı alır, akmazlığı ve yoğunluğu sıcaklıkla değişir. Ölçülmüş havuzlar gibi buharlaşır ve havanın basıncının dediği yerde kaynar (2000 m'de su 93,4 °C).
- **Buhar:** buhar odaya yükselir, oda havasıyla karışınca sis olarak görünür, soğuk bir kapakta yoğuşup damlar. **Kaplamalar → Buhar yoğunluğu** görünmez buharı da gösterir. Yeni şablon: **Buhar: kaynayan su ve soğuk kapak**.
- **Kanatlar:** gerçek taşıyıcı çizgi, Glauert'ün çözümüyle %0,5 içinde; esnek kanat kendi kaldırmasıyla eğilir. Motorlu planör kanatlarını yön dümeniyle düzlüyor.
- **Radyo gölgeleri:** hareket eden metal gövdeler radyoyu bulundukları yerde gölgeler; bakır, kurşun ve invar da metal sayılır.
- **Düzeltmeler:** su bardağının tabanına batan blok sıkışan suyla bardaktan fırlıyordu; sabit parçaların vidaları havadaydı; plakanın render kaydı düz oynuyordu.

### Düzeltmeler

- **Araç çubuğu ve etiket:** Dünya ve Devre sayfalarında oynat grubu süre değiştikçe kayıyordu; seçili parçanın etiketi görünüm küpünün ve araç şeritlerinin altında kalıyordu.
- **Kart:** DRC KiCad'in bulduğu dört şeyi kaçırıyordu (bağlantısız bakır, serigrafi çakışması ve kenarı, peddeki referans); dışa aktarılan kartta referanslar yer değiştiriyordu; aynı kartın her kopyası belleği ayrı dolduruyordu (25 kopyada 1,7 GB → 0,37 GB).
- **Devre ve besleme:** BJT'nin doyma akımı sıcaklıkla ölçeklenmiyordu; sınırda gezinen besleme her geçişte, servo her harekette uyarı yazıyordu; besleme uyarıları parçanın adını iki kez yazıyordu.
- **Malzemeler:** pirinç ve çinko parçalar PLA gibi benzetiliyordu; LED renkleri büyük harfle yazılınca tanınmıyordu.
- **Görüntüler:** hareketli görüntülerde gökyüzü bej çıkıyordu; ayrıntılar [CHANGELOG.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/CHANGELOG.md)'de.

## 1.7.0 — 26 Kasım 2026

**Büyük sürüm: İngilizce arayüz, kendi GPU çizicimiz, ESP32 emülatörü, mekanizmalar, PLC ve endüstri hücreleri, KiCad ve FMU köprüleri.**

### Yenilikler

- **Dil ve görünüm:** uygulama artık İngilizce açılır, Türkçe bir tıkla (Ayarlar → Genel → Dil); başka diller dil paketiyle eklenir. 16 temalı galeri ve kendi temanız, vurgu rengi, her temada okunur yazılar. Ayarlar kategorilerde ve aranabilir; kısayollar değiştirilebilir; ayarlar dışa/içe aktarılır. Belge başına yedekler ve tek tıkla eski sürümlere dönüş.
- **Hız:** her 3B görünüm kendi GPU çizicimizle çizilir (güneş gölgeleri üç kademede); simülasyonlar kendi iş parçacığında çalışır; açılış ekranı ilk anda gelir, ilk pencere 1174 ms'den 712 ms'ye indi. Performans katmanı hangi çözücünün dünyayı yavaşlattığını gösterir.
- **ESP32, iki çalışma modu:** hızlı mod (bilgisayarda derlenmiş çizim) ve donanım uyumlu mod: **kendi Xtensa LX6 çekirdeğimiz** gerçek ESP32 firmware'ini iki çekirdekle çalıştırır. UART, I²C, SPI, RMT (WS2812), PCNT (enkoder), MCPWM, DAC, dokunmatik, derin ve hafif uyku, bekçi köpekleri, Wi-Fi istasyon ve erişim noktası (firmware'in kendi lwIP'iyle). İki mod şablon şablon karşılaştırıldı. Hızlı modda ESP-NOW var; çizim gerçek bir ESP32'nin yığınını aşacak kadar bellek tutunca hızlı mod uyarır. Gerçek karta derleyip yükleme de var.
- **Arduino Uno:** hata ayıklayıcıda Yazmaçlar ve Zaman çizelgesi (mantık analizörü) sekmeleri; UART TX/RX pinleri bit bit; bit zamanlı SPI ana birimi (MCP3008 gibi); Arduino uyumluluk tablosu.
- **NeoPixel (WS2812B) şeritler** devrede ve dünyada, gerçek firmware ile.
- **Mekanizmalar:** dişliler, kasnaklar, GT2 kayışlar, rulmanlar (yüke göre sürtünme), miller, vidalı miller, kremayer, boşluk ve kayış esnemesi, eklemde yay ve sönümleyici. Step motorlar ve A4988, DRV8825, TMC2209 sürücüleri; Arduino Z ekseni örneği.
- **Robotik:** kurduğunuz kolların ve tekerlekli robotların kinematiği, hız ve konum PID ayarlayıcısı, kol yol ve yük denetimi. URDF ve xacro içe aktarma; ROS 2 köprüsü (rosbridge: saat, eklem durumları ve komutları, mobil robotlar; dünyadaki LiDAR, IMU, kamera, GPS ve pusula da ROS'a yayımlanır; MoveIt için FollowJointTrajectory eylemi).
- **Endüstri hücreleri:** Yapısal Metin (IEC 61131-3) ile çalışan PLC: kendi fonksiyon blokları ve fonksiyonları, diziler (çok boyutlu da), yapılar, sayımlar, VAR_IN_OUT, metin (STRING). Merdiven diyagramı düzenleyicisi, HMI operatör paneli, istasyon çevrim süresi ve darboğaz. Modbus TCP ve RTU (sunucu, istemci, uzak G/Ç), **OPC UA sunucusu ve istemcisi** (UA_READ, UA_WRITE). Pnömatik silindir, 5/2 ve çift bobinli valf, kompresör, hava tankı, vakum ejektörü; fotoelektrik sensör, limit anahtarı; ekipman arıza senaryoları.
- **Devre:** AC analizi (Bode), üreticilerin SPICE modelleri, osiloskopta UART/I²C/SPI çözücü ve matematik kanalları, anahtarlamalı regülatör modülleri, değerden pil, hat arızası enjeksiyonu, pinlerin ısıl hasarı, **FMU modelleri** (FMI 2.0 eş simülasyon), **KiCad şemalarını açma** (bağlantılar kicad-cli ile birebir).
- **PCB:** üretilebilirlik ve test denetimleri (DFM/DFT), diferansiyel çiftler ve uzunluk eşleme, muhafaza denetimi, Gerber çapraz denetimi, KiCad'den yerleşimi geri alma, şema değişikliklerinin rapordaki etkisi, kaynak ve maliyetli malzeme listesi.
- **Parça ve Montaj:** ölçülendirilmiş eskizler, parametreler ve formüller, montaj eşlemeleri, 3B baskı denetimi, STEP ve IGES (Open CASCADE).
- **Ölçüm ve doğrulama:** sensör kayıtları ve arıza senaryoları, sıcaklığın sensörlere etkisi, duruş füzyonu deneyleri, güven aralıklı deneyler ve Python, korunum ve zaman adımı yakınsama denetimleri, her modelin sınırları parçasıyla birlikte.
- **Proje denetimi:** bir projenin bu bilgisayarda eksik olanları; parçalar yeniden adlandırılınca kimliklerini korur; tasarım alternatifleri.

Ayrıntılar ve düzeltmelerin tamamı: [CHANGELOG.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/CHANGELOG.md).

## 1.6.1 — 24 Kasım 2026

**Üstteki sekmeler: kaydırma, sabitleme, tam liste ve dosya adları.**

### Yenilikler

- **Çok sekmeyle rahat çalışma:**
  - Sekmeler sığmazsa şerit fare tekerleğiyle ve beliren oklarla kayar. Etkin sekme her zaman görünür alana getirilir.
  - **▾** düğmesi, görünmeyenler de dahil bütün açık sekmeleri listeler.
  - Sağ tıklayıp **Sabitle**: sekme en solda kalır, kapatma düğmesinin yerinde bir iğne görünür. Orta tıkla ve toplu kapatmalarla kapanmaz; dosya bir dahaki açılışta da sabit gelir.
  - **Ctrl+Shift+T** kapatılan dosyayı yeniden açar.

### Değişenler

- **Sekme dosyanın adını gösterir:** kayıtlı proje ve dünya, içindeki başlık yerine dosya adıyla görünür. Örneğin "osiloskop test.rwproj" artık "Yeni Devre" diye görünmez. **Farklı kaydet** belgenin iç adını da dosya adı yapar (Parça sayfası zaten böyleydi).
- Aynı adlı iki sekme klasörleriyle, iki yeni belge numarayla ayrılır.
- Kaydedilmemiş değişiklik, adın sonuna "•" eklemek yerine kapatma düğmesinin yerinde bir nokta olarak görünür. İmleç üstüne gelince kapatma düğmesi geri gelir.

## 1.6.0 — 24 Kasım 2026

**Hata ayıklama: Arduino kodunu satır satır izleyin; kart bir satırda durunca devre ve dünya da o anda durur.**

### Yenilikler

- **Kesme noktası, adım ve değişkenler (Arduino Uno / Nano):**
  - Kod sayfasında bir satırın numarasına tıklayın: satıra kesme noktası konur.
  - Kart o satıra gelince durur. Devredeki simülasyon ya da dünya da aynı simüle edilmiş anda durur; kodu, gerilimleri, kabloları ve parçaları tek bir anda görürsünüz.
  - **Devam** (F5), **Adım** (F10), **İçine** (F11), **Dışına** (Shift+F11) ve **Satırda dur** ile ilerleyin.
  - **Değişkenler** sekmesi kodunuzdaki global ve `static` değişkenleri türleri ve adresleriyle gösterir. Değerler kart çalışırken de yenilenir; değişenler renkli görünür.

  Ayrıntılar: [4. Kod](04-kod.md#hata-ayıklama-kesme-noktası-adım-değişkenler).

### Düzeltmeler

- **Uno'nun saati devreninkinden ileri gidiyordu:** her zaman diliminde taşan çevrimler birikiyordu (yaklaşık %0,05 hızlı). Artık program, dilimin bitiş zamanına ait çevrime kadar çalışır; bir simüle saniyenin sonunda tam 16 000 000 çevrimdedir.
- **Çalışan dünya, sayfası görünmezken duruyordu:** Kod sayfasındayken dünya "çalışıyor" görünse de hiç ilerlemiyor, seri çıktısı da kesiliyordu. Artık arka planda çalışmayı sürdürür; 3B görünüm sayfaya dönünce yetişir.

## 1.5.1 — 24 Kasım 2026

**Arduino derleyicisi kurulumla gelir; ilk robotunuzu 5–10 dakikada çalıştıran etkileşimli rehber.**

### Yenilikler

- **Arduino derleyicisi kurulumla gelir:** arduino-cli, Arduino AVR çekirdeği ve kütüphane listesi uygulamayla birlikte kurulur. Uno / Nano kodu kurulumdan hemen sonra derlenir; ayrıca bir şey kurmanız gerekmez. Kendi arduino-cli'nizi **Ayarlar → Derleyiciler**'den seçebilirsiniz.
- **İlk robotun: etkileşimli rehber:** ilk açılışta önerilir; **Başlangıç** ve **Yardım** menüsünden yeniden açılır. Adımlar:
  - hazır servo kolu açın;
  - Arduino kodunu değiştirin ve karta yükleyin;
  - kolun hareketini izleyin;
  - **Kablolar ve ölçümler**'de akımı ölçün;
  - kaydedin.

  Kart her adımda neye basacağınızı gösterir ve adımı yaptığınızı kendisi fark eder. Karttaki düğme adımı sizin yerinize yapar. Ayrıntılar: [1. Başlarken](01-baslarken.md#i̇lk-robotun-etkileşimli-rehber).

### Düzeltmeler

- **Ağır bir simülasyon uygulamanın geri kalanını bekletiyordu:** bir kareden uzun süren dünya ya da devre her kareyi dolduruyordu. Simülasyon çalıştığı sürece kodun kaydı, otomatik yedek, sol şerit, sensör görünümleri, panel düzeninin kaydı, rehberin denetimleri ve otomasyon API'si bekliyordu (gerçek zamanın 0,7 katında koşan çizgi izleyen bunlardan biriydi). Artık bu işler 0,2 s beklediğinde sonraki kare simülasyona az zaman ayırır ve sıra onlara gelir. Ağır bir simülasyon yaklaşık onda bir yavaşlar, hafif olanlar eskisi gibi koşar. Çizgi izleyenin dünyası saniyede 36 yerine 49 kare çizer.
- **Ekran görüntüsü, ölçüm ve öz test çalıştırmaları kullanıcının ayarlarına yazıyordu:**
  - kendi pencere konumlarını (ekran dışı), panel düzenlerini ve son açılan dosyalarını kullanıcınınkilerin üstüne kaydediyorlardı;
  - belgelerin ekran görüntülerinde kullanıcının son dosyalarını ve yedeklerini gösteriyorlardı.

  Komut satırından yapılan çalıştırmalar artık varsayılan ayarlarla başlar ve hiçbir şey kaydetmez.

## 1.5.0 — 24 Kasım 2026

**Sol çubuk, Parça ve Montaj baştan: robotun bütün parçaları tek yerde, Montaj projeyi izliyor. ESP32'de Arduino kütüphaneleri, 32 katmanlı PCB.**

### Yenilikler

- **Sol çubuk üç grupta:** **ELEKTRONİK** (Devre, PCB, Kod), **MEKANİK** (Parça, Montaj), **TEST** (Dünya).
  - Başlangıç artık akışın bir adımı gibi durmuyor; alttaki araçlarda ve sol üstteki logoda.
  - Montaj'ın kendi simgesi var.
  - Genişletilince (Ctrl+B) her sayfa ne işe yaradığını ve durumunu yazar.
- **Modelle'nin yeni adı Parça; bir dosyada istediğiniz kadar parça olur.** En üstteki her nesne ayrı bir parçadır. **Montaja gönder** her parçayı ayrı bir gövde yapar:
  - Parçalar modellendikleri düzenle, var olanların yanına ve hiçbir şeye değmeden gelir.
  - Değiştirip yeniden gönderince yerinde güncellenir; kendi orijini ve bağlantıları korunur.
  - Silinen parçalar için montajdan kaldırılsın mı diye sorulur; iç içe duran ayrı parçalar için uyarı çıkar.
- **Montaj robotun kendisi:**
  - Kurarken hangi projelerin ve nasıl geleceği sorulur: **PCB'li** (lehimli kart + ayrı motor ve piller), **PCB'siz** (her parça ayrı) ya da **Otomatik**.
  - Birden çok proje aynı montajda yan yana durabilir; Parça sayfasındaki parçalar da gelebilir.
  - Projeyle birlikte kaydedilir (**Ctrl+S**).
  - Turuncu **MONTAJ** rozeti ve **Montajı çalıştır** düğmesiyle Dünya'dan ayrılır.
  - Ayrıntılar: [6. Montaj](06-montaj.md).
- **Montaj projeyi izler:** her açılışta devre, PCB ve kod değişiklikleri gelir.
  - Yeni parça eklenir, silinen kalkar, değişen parça ve kod yerinde güncellenir.
  - Parçaları koyduğunuz yerler, kurduğunuz bağlantılar ve kendi kablolarınız korunur.
- **Robot örnekleri Montaj'da gerçek araç:** Engelden kaçan ve çizgi izleyen robot gerçek parçalardan kurulur:
  - şase, motor millerine takılı tekerlekler, sarhoş teker;
  - şasenin üstünde birbirine değmeden kart, pil ve modüller;
  - kendi arenasında, kendi koduyla.
- **Denemek için ortam:** Montaj'ı atölye, çizgi pisti, engelli ya da rampalı alanda deneyin.
- **ESP32'de Arduino kütüphaneleri:** çizimin içerdiği kurulu kütüphaneler, kendi bağımlılıklarıyla birlikte çizimle derlenir. Kütüphaneler sekmesi ESP32 için de arar.
- **PCB'de 32 bakır katmana kadar**. Kart ayarları penceresi, yığının sığması için en az gereken kalınlığı yazar.
- **Çizgi izleyen örnek gerçek optik TCRT5000 modülleri kullanır** (kızılötesi LED, fototransistör, LM393). Montajında gerçek tekerleklerle oval pisti izler: 8 saniyede bir tur, en çok 22 mm sapma.
- **Montaj açıkken soldaki Dünya** artık bir test dünyasına geçer; Montaj'ı yeniden göstermez.

### Düzeltmeler

- **Başsız çalıştırmada ve render'da sensörler kördü:** dünyanın sensörleri (çizgi modülleri, kamera, LiDAR, GPS, enkoder) yalnız devrede bir IMU varken kuruluyordu. Bu yüzden bir çizgi izleyenin render'ı hiçbir şey görmüyordu. Artık uygulamadaki gibi kurulurlar.
- **Arenadan kurulan dünyada başlangıç ve zemin kayboluyordu:** oval pistin başlangıcı (alt düzlük) düşüyordu ve zemin optik sensörlere beyaz yerine koyu gri görünüyordu.

- **Montaj projenin tek seferlik kopyasıydı:**
  - Sonraki devre ve kod değişiklikleri ona hiç gitmiyordu.
  - Proje yeniden adlandırılınca boş bir montaj kuruluyordu.
  - Aynı adlı iki proje tek montajı paylaşıyordu.
  - Uygulama kapanınca montaj işi kayboluyordu.
- **Parça sayfasından gönderince Dünya sayfasına atlanıyordu.** Parçalar devrenin kartının üstüne düşüyordu ve iç içe başlıyordu.
- **Kod sayfası Montaj'daki kartı ayrı bir kart gibi gösteriyordu.** Montaj'da "Kartı düzenle" ise bir kopyayı açıyordu.
- **Robot örnekleri Montaj'da dağınık parçalarla açılıyordu.** Başlangıç sayfası da var olmayan bir "Başlat" düğmesini anlatıyordu.
- **Türkçe Windows'ta MSVC iletileri bozuk karakterle okunuyordu** ("i�erme dosyas�").
- **`src/` altında aynı adlı iki `.cpp` birbirinin çıktısını eziyordu.**
- **Kart ayarları penceresi küçük ekranlarda ekrandan taşabiliyordu.**
- **Uzun durum yazıları sağdaki sayıların üstüne taşıyordu.**

## 1.4.2 — 24 Kasım 2026

**Kod sayfası bir kod editörü gibi çalışır: klasörler, her karta yükleme, gerçek başlıklardan tamamlama ve Arduino kütüphaneleri. Ayarlanabilir AC/DC güç kaynağı ve kategorili parça kütüphanesi.**

### Yenilikler

- **Kod sayfasında gezgin:**
  - **KARTLAR** bölümünde projedeki ve açık dünyadaki her programlanabilir kart kendi kod klasörüyle durur.
  - **KOD KLASÖRLERİM** bölümünde diskteki klasörler vardır: `Belgeler\RobotWin\Kod` ve diskten açtığınız her klasör (ör. Arduino IDE çizim klasörü).
  - Klasörlere dosya ve alt klasör (`src/`) eklenir; dosya ya da klasör içe aktarılır (sürükle-bırak da olur).
  - Klasör istediğiniz yere Arduino çizim klasörü olarak kaydedilir, zip olarak dışa aktarılır, yeniden adlandırılır, silinir.
- **Kod her karta yüklenir:** **Kart** listesinde projedeki ve açık dünyadaki her Arduino Uno, Nano ve ESP32 var. **Karta yükle ve çalıştır**, klasördeki kodu karta kopyalar, derler ve projeyi ya da dünyayı çalıştırır.
- **Çok dosyalı çizimler:** ana `.ino`, yanındaki `.h` / `.cpp` dosyaları ve `src/` alt klasörleri tek bir çizim olarak birlikte derlenir. Bu Uno / Nano'da da ESP32'de de geçerlidir.
- **Kod tamamlama** kartın gerçek başlık dosyalarından gelir: `.`, `->`, `::` ve `#include <` yazınca ya da **Ctrl+Space** ile açılır. Değişkenin türünü bilir: `kol.` yazınca `Servo` üyeleri listelenir. Sağdaki panel imzayı ve açıklamayı gösterir. Parantez açınca parametreler satırın üstünde görünür.
- **Kütüphaneler sekmesi:** yaklaşık 10 000 Arduino kütüphanesinde arama yapar. **Kur ve ekle** kütüphaneyi kurar ve `#include` satırını ekler; kurulu kütüphaneler kaldırılabilir. Kurulu olmayan bir başlık işaretlenir ve onu sağlayan kütüphane önerilir.
- **Ayarlanabilir AC/DC güç kaynağı:** DC (CV/CC), AC (RMS gerilim, frekans, faz) ya da DC üstünde AC verir. AC'de akım sınırı iki yönde de geçerlidir ve rapor gerçek RMS değerleri verir. Hazır ayarlar: 12 V~ 50 Hz, 24 V~ 60 Hz, 230 V~ şebeke, 12 V DC + 1 V dalgalanma. Ayrıntılar: [8. Ölçü aletleri](08-olcu-aletleri.md#ayarlanabilir-acdc-güç-kaynağı).
- **Kategorili parça kütüphanesi:** her parçanın bir ana kategorisi ve bir alt kategorisi var (ör. Pasif → Direnç, Kondansatör; Ölçüm & Kaynak → Güç kaynağı, Sinyal jeneratörü), parça sayılarıyla. **Kütüphane** sayfasında her parçanın bir **Özellikler** tablosu var.

### Düzeltmeler

- **Servo kol şablonunda ikinci kol kendi ekseni etrafında dönüyordu:** yazılım dirseği bütün hareket boyunca omuzun tersine sürüyordu. Artık dirsek omuzu yarım açıyla ve 2°'lik adımlarla izler.
- **Modül kartlarındaki pin yazıları yanlış pinleri gösterebiliyordu:** kart baskıları pin isimleri olmadan önbelleğe alınıyordu. Bu yüzden pin sırası farklı bir modül (ya da pin eşlemesi değiştirilmiş bir modül) öncekinin VCC / GND yazılarını başka sinyal taşıyan pinlerin üstünde gösterebiliyordu.
- **HC-SR04'ün ön yüzündeki yazı pinlere göre tersti:** önden bakınca "Vcc" GND pininin üstündeydi.
- **Basit dünya modelleri:** servo kablosu üç renkli (kahverengi GND, kırmızı V+, turuncu SIG); motorların A / B uçları kırmızı / siyah.

## 1.4.1 — 24 Kasım 2026

**Render'daki hava gerçek hava; kablolar render'da simülasyondaki gibi; Devre'nin alt panelleri taşınır, kapanır, ayrı pencereye alınır.**

### Değişenler

- **Render'daki hava gerçek hava:** kaydın tamamı boyunca zamanla çözülür. Parçalar kayıttaki gibi hareket eder ve havayı kendi yüzey hızlarıyla iter; dünyanın rüzgârı kutunun yüzlerinden girer; zemin duvardır. Rüzgâr yoksa ve hiçbir şey kıpırdamıyorsa akış da yoktur. Eskiden duran montaja 2 m/s'lik bir "test hızı" üfleniyordu.
- **Hava 3B duman olarak görünür:** havayla taşınan parçacıklar hız yönünde kısa izler bırakır (mavi yavaş, kırmızı hızlı). Düz kesit düzlemi kalktı.
- **Rüzgâr tüneli testi** ayrı bir seçenek: hızı, yönü (0° = +X, 90° = +Y) ve eğimi seçilir.
- **Servoların, motorların ve kartların gerilmesi:** render listesinde artık bileşenler de var. Üstüne bir şey takılı olanlar (ör. ikinci servoyu taşıyan servo) varsayılan olarak işaretli.
- **Devre'nin alt sekmeleri** (osiloskop, multimetre, arıza tespiti, Monte Carlo, kart pinleri, seri monitör, olaylar) Dünya'nın panelleri gibi çalışır:
  - üst kenardan sürüklenerek boyutlandırılır;
  - kapatılır, çizimin yanına yerleştirilir ya da ayrı pencereye alınır;
  - şeridin sağındaki düğmeler seçili sekmeyi ayrı pencereye alır, yerini seçtirir ya da kapatır; bölmeyi gizler.

  Kapatılanlar **Görünüm → Devre panelleri** ile geri açılır.
- **Sol ray:** projenin aşamaları (Devre → PCB → Kod → Modelle → Montaj) aynı çizgide. Dünya ayrı bir belge olduğu için bir ayraçla altta duruyor.
- **Montaj kendini anlatır:** projenin devresinde parça yoksa boş bir dünya açmak yerine ne yaptığını söyler.
- **Dünyadaki kartlar Devre'den açılır:** Devre sayfası boşken açık dünyanın Arduino / ESP32 kartlarını listeler. Tek tıkla kartın devresi ve kodu açılır; şablondaki hazır program düzenlenebilir koda dönüşür.
- **Servo başlığına / motor miline tak:** "…ne tak" parçanın yüzünü çıkışa yatırır; kol gibi uzun bir parçanın ucu eksenin üstüne gelir ve kol dışarı uzanır. "Olduğu yerde sabitle" eski davranıştır.

### Düzeltmeler

- **Render'da kablolar uzun izler halinde uzuyordu:** editördeki kablo düzeninden çiziliyorlardı. Render kabloları ip olarak hiç kurmuyordu da. Artık canlı dünyadaki iplerin aynısı simüle edilir, kaydedilir ve oynatılır.
- **Render sahnesinde parçalar ve kablolar sürüklenebiliyordu;** render artık yalnızca izlenir.
- **Kaydedilen render'da hava akışı kayboluyordu;** artık kablolarla birlikte dosyaya yazılır.
- **Render'daki kanal aramasında Boşluk ve ok tuşları yazmıyordu.**
- **Servo gövdesinde gerilme 10¹³ MPa çıkıyordu:** eğri yüzeye taşınan ara düğümler bazı elemanları neredeyse katlıyordu. Artık bozulacak eğri elemanlar düz kalır. Ağ, yüzeyle bağlı olmayan ayrık parçacıkları da dışarıda bırakır.
- **Kayıtlı render açılınca soldaki ayarlar** pencerenin varsayılanlarını gösteriyordu; artık render'ın kendi ayarlarını gösterir.
- **Boş devre sayfasında başıboş prob rozetleri ve ölçü aleti kabloları** görünüyordu.

## 1.4.0 — 23 Kasım 2026

**Sıvılar gerçek fizikle akar; akış analizi gerçek Reynolds sayısında; her çözücünün teoriden sapması bir sayfada.**

### Yenilikler

- **Sıvılar:** su, deniz suyu, alkol, süt, ayçiçek yağı, gliserin ve bal parçacıklarla akar. Her birinin gerçek yoğunluğu, viskozitesi ve yüzey gerilimi kullanılır. Sıvı kabın duvarlarına gerçek basıncını uygular; kap suyun ağırlığını taşır, suya bırakılan bir parça kaldırma kuvveti görür. Su malzemeye göre ıslatır: camı çok iyi, PLA'yı daha az, PTFE'yi hiç. Havadaki damlacıklar dünyanın havasında sürüklenir.
- **Cam ve kaplar:** **CAM** malzemesi saydam çizilir; su bardağın içinden görünür. Silindire **tube.wall** ile et kalınlığı, **tube.bottom** ile taban verilince bardak ya da kâse olur. **Mekanik → Sıvılar** bölümünden su dolu ya da boş bir bardak ve su hacmi eklenir.
- **Su bardağı şablonu:** ESP32, yan yatırılmış bir SG90'ın kolundaki cam bardağı 90° devirir; 193 ml su kâseye dökülür.
- **Su gibi görünen su:** yüzey parçacıklardan kesintisiz kurulur. İnce tabaka ve düşen akış sürekli görünür. Fresnel yansıması (dik bakınca saydam, yatık bakınca gökyüzü), güneş parlaması ve 1/60 s pozlamalı damla izi var.
- **Render her şeyi tam hesaplar:**
  - sıvı doğruluk ayarının fizik adımında (Hassas'ta 0,1 ms) çözülür;
  - basınç, sıkışma %0,2'nin altına inene kadar yinelenir;
  - 40 000 parçacığa kadar (Referans'ta 120 000) kullanılır;
  - sıvı kaydı daha ince bir yüzeyle oynatılır.
- **Kayıtlı render'ı aç:** render penceresi bir `.rwanalysis` dosyasını yeniden hesaplamadan oynatır.
- **Akış analizi gerçek Reynolds sayısında:** düzenlenmiş çarpışma ve LES ile, eğri duvarlar gerçek konumlarında. Her sonuç, ne kadar güvenilir olduğunu yazar: ızgara belirsizliği (GCI), sınır tabaka (y+) ve tıkanma oranı.
- **Doğrulama sayfası:** **Yardım → 12. Doğrulama** ve README, her çözücünün teoriden ve kıyaslama problemlerinden sapmasını ve hata payını gösterir. Örneğin Schäfer–Turek silindiri %0,8, hidrostatik su basıncı %2,1, baraj yıkılması deneyi %4–8.

### Düzeltmeler

- **ESP32 kartlar render'da boşta kalıyordu:** render'ın çalıştırıcısında çizim derleyicisi yoktu. Artık render canlı dünyadaki yazılımın aynısını çalıştırır.
- **Küre sürüklemesi %30 yüksekti** (Re 20); şimdi standart eğrinin %8–11 içinde.
- **Kanal girişi debinin %93'ünü veriyordu;** giriş artık tam debiyi veren bir hız sınırı.
- **Yardım'daki çok sütunlu tablolar** son sütunu tek harf genişliğine eziyordu.

## 1.3.0 — 23 Kasım 2026

**Kablolar gerçek bir telin gidebildiği yerden gider; birbirine bağlı parçalar artık iç içe geçmez; PS5 kumandalı uçak; roket ateşlemesi gerçekteki zinciriyle.**

### Yenilikler

- **Kablo yolu:** Her kablo, iki fişi arasındaki boşlukta katı parçalara değmeyen en kısa yoldan döşenir. Kapalı bir gövdenin içindeki kablo içeride kalır; dışarı çıkması gereken kablo gerçek bir delikten çıkar. Otomatik kablo boyu bu yolun %10 fazlası artı 15 mm'dir.
- **Gerçek kablo delikleri:** Kabukta "Kablo deliği" işaretli bir duvar, deliğin çevresindeki çerçevedir; tel ve itme çubuğu yalnızca açıklıktan geçer. Deliğin boyu, yüksekliği ve yatay konumu her yüz için ayrı ayarlanır.
- **Tünelleme yok:** Hızlı hareket eden bir tel ince bir duvarı tek adımda atlayamaz; deliğin kenarına bastırılan tel duvarın içinden değil, deliğe geri kayar.
- **Tutarlılık denetimi:** Birbirine bağlı ama iç içe geçmiş parçalar (örneğin pin uçları tabana gömülü bir kart), katı bir parçanın içinden geçen teller, başka bir parçanın içinde kalan fişler ve uçları arasında yol olmayan teller simülasyon başlarken **Olaylar** sekmesinde raporlanır.
- **İçi boş borular:** Silindire boru et kalınlığı verilebilir; roket gövde borusunun içinde motor merkezleme halkalarıyla durur.
- **PS5 kumandalı uçak:** 1 m'lik eğitim uçağı, model uçak sahasında pistten kalkar. DualSense ile uçar; dengeleme, menzil dışında arıza modu (failsafe) ve takip kamerası vardır.
- **Canlı girişler render'da tekrar oynatılır:** Kayıt sırasında kumanda, seri port, USB, IR, konveyör ve anahtar olayları zamanlarıyla saklanır; analiz aynı girişlerle baştan hesaplanır.
- **Kaynaklı parçalar tek rijit gövde:** Kırılmaz sabit bağlantılarla birleşen parçalar tek gövde olarak çözülür; hafif bir parçadan geçen zincir artık esnemez, kaynakların taşıdığı yük yine ölçülür.
- **Roket ateşlemesi gerçekteki gibi:** e-kibrit ateşleyici barutu yakar, yakıt yüzeyi ısınıp tutuşur, alev lüleye doğru yayılır; aşındırıcı yanma, gerçek gaz, lüle akış ayrılması, motor gövdesinin ısınması, geri sayımlı fırlatma anahtarı ve paraşüt.
- **Vida ve yapıştırıcı gerçek fizikle:** sabit bağlantıya M3 vida, yapıştırıcı, köpük bant, kelepçe ya da lehim seçilir; kopma kuvveti ve ısı iletimi buna göre hesaplanır.
- **Malzemeler, renkler ve yüzeyler:** malzeme listesi fiziğin bildiği her malzemeyi sayılarıyla gösterir; renk seçimi ve yüzey işlemi.
- **Sade denetçi:** sağ panel yalnızca nesnenin kullandığı bölümleri gösterir; basınçlı kap, paraşüt, hava ayarı ve davranışlar açıksa görünür (**Kaldır** ile), diğerleri **Özellik ekle ▾** menüsündedir.
- **Taşınabilir paneller:** palet, denetçi ve alt sekmeler sola, sağa, alta yerleşebilir ya da ayrı pencere olur.
- **Başsız çalıştırma kablo fiziği:** dışa aktarılan geometri dosyası fiş konumlarını da içerir; başsız koşucu uygulamadaki aynı kabloları simüle eder.
- **Yeni şablonlar:** Kapalı gövdeli gezgin (kablo delikleri, ESP32 kare çizer), Trafik ışığı ve yaya butonu (ESP32), Sarkaç (periyodu teoriyle %0,1 içinde uyuşur), PS5 kumandalı uçak, Katı yakıtlı roket.

### Düzeltmeler

- **Teller duvarlardan geçiyordu:** PS5 uçağında 9 tel kabinin yan duvarlarından dışarı çıkıyordu; şimdi pistten kalkıştan inişe hiçbiri bir duvardan geçmiyor.
- **Teller hareket eden parçaların bir adım gerisinde kalıyordu:** 12 m/s'deki bir uçağın içinde 12 mm. Teller artık gövdelerden sonra hesaplanır.
- **Teller dünyaya göre sönümleniyordu:** uçuşta tellere yaklaşık 4 g'lik sahte bir geri itme demekti. Sönüm artık telin uçlarına göre, hava sürüklemesi telin çevresindeki havaya göre hesaplanır.
- **Roket kanatçıkları gövdeye teğet duruyordu** (fırıldak gibi); artık gövdeden dışarı doğru, radyal duruyor.
- **Şablonlarda iç içe geçmiş parçalar:** pin uçları tabana gömülü kartlar, servonun içindeki pil, havada duran servo, birbirinin içinden geçen X gövde kolları, Uno'nun ve pilin içindeki LiDAR direği, kuyruğa giren itme çubukları düzeltildi.
- **Uçağın servo fişleri gövdenin dışında kalıyordu:** kabin fişleri içine alacak kadar uzatıldı; kuyruk borusu ve itme çubukları arka duvardaki 16 mm'lik delikten, motor kabloları motorun yanındaki 7 mm'lik delikten geçer.
- **İleri uçuşta pervane itkisi** artık ilerleme oranına göre azalır; duran pervane katı bir disk gibi sürüklenmez.
- **Uygulama ile başsız koşucu arasında parça kütleleri farklıydı;** ikisi de artık veri sayfası kütlelerini kullanır.
- **Oyun görünümü araziyi çizmiyordu;** artık çim, pist ve yollar gökyüzüyle birlikte görünür.

## 1.2.0 — 22 Kasım 2026

**Modelle'de kesme araçları; bütün mesajlar tek dilde.**

- **Bıçak (K):** çizilen çizgi boyunca keser; seçili yüzleri ya da bir tarafı silerek. **Dilimle:** nesneyi iki kapalı parçaya ayırır.
- **Fark, birleşim, kesişim** kendi bölümlerinde; **halka kesim (Ctrl+R)**, **pah kır (Ctrl+B)**, **kalınlık ver**, **kenar ekstrüzyonu**.
- **Seçim:** kenar ve yüz halkaları, bağlı parça (L), seçimi büyütme ve küçültme.
- Kesme işlemlerinden sonra parçalar kapalı kalır, hacim korunur.
- KiCad içe aktarma, çözücü, ESP32 ve API mesajları yalnızca Türkçe.

## 1.1.0 — 21 Kasım 2026

**Tek ortak fizik: devre, katı cisimler, ısı, hava, gaz ve radyo birbirini etkiler.**

- **Gerçek Montaj:** montaj devrenin kendisinden kurulur; ağlar gerçek uzunlukta jumper kablolara dönüşür.
- **Modelin şeklinde katı cisimler**, **uçuş** (kanat, kuyruk, kanatçık, perdövites), **gaz fiziği ve roketler** (su roketi, katı yakıt), **ısı ağı** ve ısı kamerası.
- **Analiz ve render:** FEM gerilme, 2B CFD, 3B akım çizgileri, kaydedilen koşuyu her parçadaki gerilmeyle yeniden oynatma.
- **Endüstriyel robot hücresi**, **sensörler ve kameralar** (çizgi, LiDAR, IMU, GPS), **arazi düzenleyici**.
- **Otomasyon API ve SDK:** Python/Gymnasium, ROS 2 köprüsü, başsız çalıştırma.
- **Uygulama içi Yardım (F1), Haberler ve otomatik güncelleme.**

## 1.0.0 — 20 Kasım 2026

**İlk genel sürüm:** kartlarınızı tasarlayın, dünyaya koyun, kablolayın ve hepsini birlikte gerçek fizikle simüle edin. Tasarımdan gerçeğe hattı (Devre → PCB → Kod → Modelle → Montaj → Dünya), şema editörü, PCB, Arduino ve ESP32 emülasyonu, modelleyici, açık dünya, radyo ve kumandalar, ölçü aletleri.
