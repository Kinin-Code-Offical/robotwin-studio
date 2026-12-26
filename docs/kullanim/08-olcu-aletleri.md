# 8. Ölçü aletleri

RobotWin Studio'daki ölçü aletleri gerçek cihazlar gibi davranır: osiloskobun probu devreye yük olur, multimetrenin sigortası atabilir, laboratuvar güç kaynağı akım sınırına girer. Aletlerin çoğu **Devre** sayfasının alt sekmelerindedir.

![Devre sayfası ve osiloskop](../images/schematic.png)

## Osiloskop

**Osiloskop** sekmesi 4 kanallı bir dijital osiloskoptur.

### Prob takma

1. Simülasyonu başlatın (F5).
2. Ölçmek istediğiniz kabloya tıklayın; prob ilk boş kanala takılır.
3. Belirli bir kanal için kabloya sağ tıklayıp **… → osiloskop CH1** … **CH4** seçin. Prob simülasyondan önce de takılabilir; simülasyon başlayınca ölçer.

### Ayarlar

| Bölüm | Ayarlar |
| --- | --- |
| Yatay | Zaman/div, konum, kayan (roll) mod |
| Kanal | Volt/div, konum, kuplaj (DC / AC / GND), prob 1× / 10×, 20 MHz bant sınırı, ters çevir, akım probu |
| Tetik | Mod (**Auto**, **Normal**, **Tek**), kaynak (1–4), eğim (yükselen / düşen), seviye, bekleme süresi |
| Matematik | **A−B**, **A+B**, **A×B** (bir gerilimle bir akımın çarpımı güçtür, W), **∫A** (akımdan yük, C; güçten enerji, J), **dA/dt** (yükselme hızı, V/s), **FFT** (A'nın spektrumu dBV ya da dBA olarak, Hann penceresi, solda 0 Hz; **FFT aralığı** bandın tamamını ya da onda, yüzde, binde birini gösterir, otomatik ölçek en güçlü çizgiye göre ayarlar; ölçüm satırı tepenin pencereye göre düzeltilmiş frekansını ve seviyesini, çözünürlüğü (1 / kayıt süresi) verir; zaman imleçleri Hz ve dB okur); A ve B herhangi iki kanal. Ölçek sonuca göre kendiliğinden ayarlanır, ölçümler matematik kanalında da çalışır (V×I'nın **ortalaması** ortalama güçtür). |
| Düğmeler | **RUN / STOP**, **TEK**, **AUTOSET**, **REF**, imleçler |

![Motor akımının spektrumu: 490 Hz PWM ve harmonikleri](../images/scope-fft.png)

**Prob yüklemesi** açıkken prob devreye 1 MΩ ∥ 110 pF (1×) veya 10 MΩ ∥ 12 pF (10×) olarak bağlanır; yüksek empedanslı devrelerde ölçümün devreyi nasıl etkilediğini görürsünüz.

Otomatik ölçümler: tepe, dip, tepeden tepeye, genlik, ortalama, RMS, periyot, frekans, görev oranı, yükselme ve düşme süresi.

**REF (referans):** gerçek osiloskopların REF belleği gibi ekrandaki dalgayı saklar. Saklanan ekran sonraki koşuların altına kendi kanal renklerinde soluk olarak çizilir ve simülasyonu durdurup yeniden başlatınca da kalır: bir direnci değiştirip yeni dalgayı eskisinin üstünde görürsünüz. Zaman/div ve kayıt uzunluğu aynıysa durum satırı her kanalın referanstan sapmasını RMS olarak yazar (`REF CH1 Δ120 mV`). **REF**'e bir daha basmak referansı kaldırır.

**Maske testi:** **Maske (div)** seçimi referansın çevresine ±0,1, ±0,25 ya da ±0,5 bölmelik bir bant çizer (her kanalın kendi V/div'inde; referans yoksa ekrandaki dalga referans olur). Durum satırı her yakalamada sonucu yazar: bütün örnekler bandın içindeyse **MASKE: GEÇTİ**, değilse **MASKE: KALDI (N)** ve dışarı taşan örnek sayısı. Gerçek osiloskopların geçti/kaldı maskesi gibi: bir değişiklikten sonra dalganın hâlâ toleransta olup olmadığını tek bakışta görürsünüz.

**Kanal adı ve rengi, dışa aktarma:** Dikey bölümünde seçili kanala bir ad verilir (**Ad**, Enter ile; ölçek satırında ve CSV başlığında görünür) ve rengi yedi düz renkten seçilir (**Renk**; kanalın kendi rengini seçmek varsayılana döner). **CSV** ekrandaki örnekleri yazar: zaman sütunu ve ekrandaki her kanal (ve matematik), başlığında kanal, ad ve birim (`CH1 Motor akımı (A)`), sayılar noktalı. **PNG** osiloskop ekranını göründüğü gibi, ekranın kendi ölçeğinde kaydeder. **Grafik** ekrandaki kaydı aynı yerde, frekans cevabı ve DC taramanın kullandığı ortak grafikte açar: her kanal kendi biriminde (gerilim solda, akım sağdaki eksende), zaman kaydın başından, Ctrl+tekerlekle yakınlaştırma ve Shift+tıkla A/B imleçleri. Kayıt açıldığı anki gibi durur; düğmeye yeniden basınca canlı ekrana dönülür. Matematik izi birimi kanallarınkinden biriyse gelir (V×A'nın vatı üçüncü bir eksen isterdi).

### Seri protokol çözücü

Osiloskop panelinin **Çözücü** bölümü probladığınız kabloları UART, I²C ya da SPI olarak okur ve ekranın altına bir çözüm şeridi çizer (baytlar kutu, START/STOP ve ACK işaret, hatalar kırmızı). **UART**: A kanalı hat; **Baud** ve **Eşlik** (yok, çift, tek); başlangıç biti, veri bitleri (önce düşük bit), eşlik ve bitiş biti bitlerin ortasından okunur, bitiş biti düşükse çerçeve hatası, eşlik tutmazsa eşlik hatası. **I²C**: A SCL, B SDA; START (tekrarlı START dahil), 7 bitlik adres ve R/W, her bayttan sonra ACK/NACK, veri, STOP. **SPI**: A SCK, B veri (MOSI ya da MISO), isteğe bağlı CS (düşükken seçili); **Mod** 0–3 saatin boştaki seviyesini ve verinin okunduğu kenarı belirler. Mantık eşiği kaydın en düşük ve en yüksek seviyesinin ortasıdır; yavaş bir kenar, bir parazit ya da yanlış baud hızı gerçekteki gibi görünür. Arduino Uno'nun `Serial`'ı TX pinini (D1) bit bit sürer: D1'e prob bağlayıp UART çözücüyü açınca çizimin yazdıkları hattın geriliminden okunur. Alıcısı da RX pininden (D0) okur: bir kartın TX'ini ötekinin RX'ine bağlayın, ikinci kart birincinin yazdıklarını kablodan alır (aşağıda).

Çözüm şeridindeki bir bayta tıklayınca zaman imleçleri o baytın başına ve sonuna gider (süresi imleç okumasında), kablosu devrede vurgulanır ve durum satırı baytı zamanıyla birlikte yazar ("UART 0x41 · 2,08 ms · 1,04 ms · N5"); seçili bayt şeritte çerçevelenir.

### Seri hattan alma

Uno'nun USART alıcısı D0'daki gerilimi, devrenin adımları arasında eşiği geçtiği anlarıyla izler ve yongadaki gibi çözer:

- düşen kenar başlangıç bitidir; ortasında hâlâ düşükse kabul edilir, değilse parazit sayılıp bırakılır;
- her bit, ortasının çevresindeki üç örneğin çoğunluğuyla okunur (`U2X` ile 1/8, değilse 1/16 bit arayla): örneklerden yalnız birine denk gelen kısa bir parazit atılır;
- karakter boyu (5–8 bit), eşlik (yok, çift, tek) ve bitiş biti sayısı `UCSR0B`/`UCSR0C`'den gelir; `Serial.begin(9600, SERIAL_8E1)` gibi ayarlar hem göndermede hem almada geçerlidir;
- bitiş biti düşükse **FE0** (çerçeve hatası), eşlik tutmazsa **UPE0**;
- alınan karakter iki karakterlik tampona girer, üçüncüsü kaydırma yazmacında bekler; program okumadan dördüncünün başlangıç biti gelirse bekleyen kaybolur ve sonraki karakter **DOR0** (taşma) ile okunur.

Seri monitörden yazılanlar aynı tampona bir çerçeve süresi arayla girer ve hiç kaybolmaz.

### Hat arızası enjeksiyonu

**Ölçüm & Kaynak › Arıza enjeksiyonu** altındaki iki parça, yazılımın arızalı bir hatla ne yaptığını denemek içindir:

| Parça | Bağlantı | Arıza türü |
| --- | --- | --- |
| **Hat Arıza Enjektörü** | HAT arızalanacak hatta, GND (ve yüksek arızalarda VCC) beslemeye | `glitch-low` / `glitch-high`: rastgele anlarda kısa parazit darbeleri (hattı GND'ye ya da VCC'ye çeker); `stuck-low` / `stuck-high`: bir andan sonra hat o seviyede takılı |
| **Gevşek Temas** | teli A ile B arasından geçirir | `intermittent`: rastgele kısa kopukluklar (gevşek konnektör, çatlak lehim); `open`: bir andan sonra tamamen kopuk |

Ayarlar: ortalama sıklık (darbeler rastgele, ortalama bu sıklıkta gelir), darbe ya da kopukluk süresi, başlangıç, süre (0 = sürekli) ve tohum (aynı tohum her çalıştırmada aynı arızaları verir). Enjektörün kısa devresi 1 Ω'dur.

Arıza devreye fiziksel olarak girer, sonucu devre belirler:

- 9600 baud'da 2 µs'lik darbeler alıcının çoğunluk oylamasında elenir, mesaj sağlam ulaşır;
- 60 µs'lik darbeler bitleri çevirir; boştaki hatta sahte karakterler doğar (`FF`, `FB`);
- bir başlangıç bitinin hemen önüne düşen kısa bir darbe, çerçeveyi yarım bit erken başlatabilir: gerçek yongada da böyledir;
- sürücüsüyle çekişen bir kısa devre pini ısıtır: pin, I²t'yi taşıyamayacağı kadar uzun süren bir aşırı akımda yanar (sürekli kısa devrede birkaç milisaniye), mikrosaniyelik darbelerde yanmaz.

## Multimetre

**Multimetre** sekmesi 6000 sayımlı, true-RMS, otomatik kademeli bir el multimetresidir.

1. **Ölçü aleti** listesinden **Prob multimetre (kırmızı / siyah uçlar)** seçin.
2. Bir kabloya sağ tıklayıp **Multimetre kırmızı ucu → …** ve başka bir kabloya **Multimetre siyah ucu (COM) → …** seçin.
3. Döner anahtarla işlevi seçin: DC V, AC V, DC A, AC A, Ω, süreklilik (30 Ω altında öter), diyot, kapasite, frekans + görev oranı.

Dikkat edilecekler (gerçek multimetrede olduğu gibi):

- Akım ölçmek için multimetre devreye **seri** bağlanır. mA girişinde 440 mA, A girişinde 11 A sigorta vardır; aşırı akımda sigorta atar.
- Gerilim girişi devreye 10 MΩ yük olur.
- Enerjili devrede direnç ölçmeye çalışırsanız uyarı verir.

Multimetreyi devreye bir parça olarak da koyabilirsiniz: **Dijital Multimetre (6000 sayım)** veya **Multimetre (akım, mA girişi)**. Sonra **Ölçü aleti** listesinden bu parçayı seçin.

## Laboratuvar güç kaynağı

Kütüphanede **Lab. Güç Kaynağı 0-30 V 3 A** ve **Lab. Güç Kaynağı 5 V / 100 mA** bulunur.

- **CV / CC:** ayarlanan gerilimi verir; akım sınırına ulaşınca sabit akıma (CC) geçer. Kısa devrede devreniz yanmaz, kaynak CC'ye geçer.
- **OVP:** aşırı gerilim korumasıdır; tetiklenince çıkışı kapatır.
- Çıkış anahtarı vardır; kaynak akım çekemez (yalnızca verir).

Yeni bir devreyi ilk kez denerken **5 V / 100 mA** kaynağı kullanmak, hataların parça yakmasını önler.

## Ayarlanabilir AC/DC güç kaynağı

**Ayarlanabilir AC/DC Kaynak 0-30 V DC / 0-24 V AC, 3 A** üç çıkış tipinden birini verir. Tip, denetçideki **Çıkış tipi** ayarıyla seçilir:

| Çıkış | Ne verir |
| --- | --- |
| **DC** | Laboratuvar kaynağı gibi ayarlı gerilim (CV) ve akım sınırı (CC) |
| **AC** | Sinüs: **RMS gerilim**, **frekans** ve **faz** ayarlanır (tepe = √2 × RMS; 12 V~ için tepe 17 V) |
| **DC + AC** | DC geriliminin üstünde AC dalgalanma; doğrultulmuş beslemeyi ya da gürültülü bir hattı taklit eder |

- AC'de akım sınırı iki yönde de geçerlidir: kaynak akımı hem verir hem çeker ve tepe akımı sınırda tutar.
- **OVP**, gerilimin mutlak değerine bakar.
- Sembol ayarı gösterir, ör. `12V~` ya da `12+1~`. Devredeki gerilim göstergeleri AC hatlarda RMS değeri `V~` ile yazar; multimetrenin AC gerilim kademesi de gerçek RMS ölçer. Simülasyon raporu tam periyotlar üzerinden gerçek RMS gerilim ve akımı verir.

Hazır ayarlar: **AC Kaynak 12 V RMS 50 Hz** (trafo çıkışı; köprü doğrultucu ve kondansatör denemeleri), **AC Kaynak 24 V RMS 60 Hz** (endüstriyel kontrol gerilimi), **Şebeke 230 V RMS 50 Hz** (tepe 325 V) ve **DC 12 V + 1 V RMS dalgalanma 100 Hz** (regülatör ve filtre denemeleri).

## Toleranslar

Gerçek parçalar etiket değerlerinde değildir. Sağ paneldeki **Simülasyon: parça toleransı** seçeneği:

| Mod | Ne olur |
| --- | --- |
| **Nominal (ideal değerler)** | Tüm parçalar tam etiket değerinde |
| **Gerçekçi (sabit tohum)** | Her parça toleransı içinde sabit bir gerçek değer alır (direnç ±%5, seramik ±%10, elektrolitik −20/+80 %, hFE, LED Vf…). Aynı **Tohum** her zaman aynı kartı verir; **Yeni** başka bir kart çeker. |
| **Monte Carlo (N koşu)** | Dağılımı görmek için alttaki **Monte Carlo** sekmesini kullanın |

Ayar projeyle kaydedilir ve devresinin koştuğu her yerde geçerlidir: bu sayfada, araçta, dünyadaki kartta, API'de ve FMU'sunda. **Üretim** değeri *klon* olan servo ya da motor her kipte datasheet'inden sapar.

## Monte Carlo

**Monte Carlo** sekmesi devreyi N kez, her seferinde toleransları yeniden çekerek çalıştırır ve seçtiğiniz bir hattı ölçer.

1. Ölçülecek hattı ve ölçüyü seçin (son değer, ortalama, en büyük, en küçük, tepeden tepeye, RMS).
2. **Çalıştır**'a basın (**İptal** ile durdurun).
3. Sonuç bir histogram olarak görünür; en küçük ve en büyük değer ile hangi koşuda çıktıkları ve yayılım yazılır.

Monte Carlo sırasında kart yazılımı çalışmaz; analog devre incelenir.

## Üretici SPICE modelleri

Bir diyot, Schottky, zener, NPN/PNP transistör ya da MOSFET seçiliyken denetçideki **SPICE modeli yapıştır…** üreticinin `.model` kartını alır (veri sayfası ya da üreticinin kütüphanesindeki gibi; `+` devam satırları, `*` ve `;` yorumları, SPICE ekleri: f p n u m k MEG G, mil). Kartın değerleri parçanın değerleri olur (tek geri alınabilir değişiklik): diyotta IS, N, RS, BV, IBV, EG, CJO; transistörde IS, BF, BR, VAF, CJE, CJC; MOSFET'te VTO. Modelimizin kullanmadığı parametreler (örneğin TT, XTI) durum çubuğunda listelenir. Doğrulama: 1N4148 kartıyla diyot 9 mA'de Shockley denkleminin söylediği gerilimi düşürüyor.

## Frekans cevabı (AC analizi)

**Frekans cevabı** sekmesi devrenin küçük işaret cevabını hesaplar (SPICE'ın .AC analizi gibi): devre yeniden derlenir, çalışma noktası çözülür ve seçilen **giriş kaynağı** 1 V'luk küçük işaretle sürülürken (öteki kaynaklar dinlenir) **çıkış hattının** gerilimi, **referansa** göre, her frekansta karmaşık sayı olarak bulunur. Kondansatörler, bobinler ve motor sargıları gerçek empedanslarıyla, transistörler, diyotlar ve işlemsel yükselteçler çalışma noktasındaki eğimleriyle (küçük işaret modelleri) girer. Sonuç Bode çizimidir: logaritmik frekans ekseninde kazanç (dB) ve faz (°); yanında en düşük frekanstaki kazanç, −3 dB köşe frekansı ve en yüksek kazanç yazılır. Çalışan simülasyona dokunulmaz.

**Gürültü** açıkken aynı tarama devrenin gürültüsünü de hesaplar. Her direncin ısıl gürültüsü (4kT/R), eklemlerin atış gürültüsü (2qI), 1/f gürültüsü ve işlemsel yükselteçlerin giriş gürültüleri çıkışa taşınır. Alttaki grafik çıkışın gürültü yoğunluğunu (dBV/√Hz) ve kesik çizgiyle giriş kaynağına göre gürültüyü çizer. Yanında bant boyunca toplam etkin gürültü ve en çok katkı veren üç parça, paylarıyla yazılır. Betikten aynısı `circuit.noise`.

## DC tarama

**DC tarama** sekmesi bir gerilim kaynağını iki değer arasında adım adım değiştirir (SPICE'ın .DC analizi gibi), her adımda devrenin çalışma noktasını çözer ve seçilen **hatların** gerilimini ve sağdaki kendi ekseninde **kaynağın akımını** kaynağın değerine karşı çizer: bir diyotun akım–gerilim eğrisi, bir transistörün geçiş eğrisi, bir regülatörün düşme gerilimi, bir bölücünün doğrusu. Öteki kaynaklar değerlerinde kalır; pil taranmaz (gerilimi kimyasından gelir). Parçalar yol boyunca hasar görmez: tarama devrenin yanacağı yere kadar gidip yanmanın nerede başladığını gösterebilir. Grafik ortak grafiktir: Ctrl+tekerlek yakınlaştırır, Shift+tık A/B imleçlerini koyar. Çalışan simülasyona dokunulmaz; betikten aynısı `circuit.dc_sweep`.

![DC tarama: 1 kΩ arkasında 1N4148 ve 10 k / 10 k bölücü, kaynak 0 … 5 V taranıyor](../images/dc-sweep.png)

Üstteki seçim **Parça değeri** yapılınca kaynak yerine bir parçanın değeri taranır (SPICE'ın .STEP'i gibi): **Taranan parça** ve **Değer** (direnç, potansiyometrenin konumu, bir kaynağın ayarı; parçanın sayı alan her değeri), iki uç ve adım sayısı. **Onluk adımlar** değeri her adımda aynı oranla büyütür (100 Ω, 158 Ω, 251 Ω, …) ve grafiğin ekseni de buna göre yazılır; geniş aralıklar için. Parça seçilince aralık kendi değerinin onda biri ile on katı olarak önerilir (potansiyometrenin konumu 0 … 1). Grafik seçilen hatların gerilimini ve sağdaki eksende parçanın kendi akımını çizer. Devrede parçanın değeri değişmez; betikten aynısı `circuit.param_sweep`. Doğrulama (`ParameterSweepTests`): 10 V'luk 1 k / R2 bölücüde R2 100 Ω … 10 kΩ onluk adımlarla taranınca çıkış her adımda 10·R2/(1 k + R2), R2'nin akımı çıkış/R2; potansiyometrenin sürgüsü 0 … 1 boyunca 0 … 5 V'u tekdüze geçer, ortada 2,5 V.

![Parça değeri taraması: 5 V'luk 10 k / 10 k bölücünün alt direnci 1 k … 100 k onluk adımlarla taranıyor](../images/param-sweep.png)

Doğrulama (`AcAnalysisTests`): 1 kΩ / 1 µF alçak geçiren süzgeç 159,15 Hz'te −3,01 dB ve −45°, on kat üstünde −20 dB; seri RLC rezonansında (1591,5 Hz) kazanç 0 dB, faz 0°; ortak emetörlü yükselticinin kazancı çalışma noktasındaki gm'den beklenenle %2 içinde.

## Arıza tespiti

**Arıza tespiti** sekmesi devrenizdeki tasarım hatalarını bulur.

- **Analiz et:** devreyi kurallara göre tarar: besleme kısa devresi, dirençsiz LED, ters LED, ters elektrolitik kondansatör, boşta kalan girişler, toprak eksikliği, pinden doğrudan motor sürme, geri dönüş (flyback) diyodu eksikliği, regülatör sorunları, aynı I²C adresinde iki modül…
- **Simülasyonda canlı:** simülasyon sırasında parçaların sınır değerlerine ne kadar yaklaştığını, pilin aşırı yüklenip yüklenmediğini (pil, motor sürücü, sigorta ve direnç bir saniye süren yükle yargılanır: motorun yol alması sayılmaz), düğme, anahtar ve röle kontağından geçen akımı (6 mm'lik bir düğme 50 mA, bir SRD rölesi 10 A taşır; sizinki başkaysa **Kontak akımı** değerini yazın), parçanın beslemesinin veri sayfasındaki aralığın dışına çıkmasını (SG90 servoya 9 V), kart pinine çipin kaldırdığından fazla gerilim gelmesini (ESP32'ye 5 V), motor sürücünün besleme gerilimini, step motorun faz akımını ve kaçırdığı adımları, anahtarlamalı regülatörün çıkışını neden tutamadığını, güç kaynağının CC moduna girip girmediğini ve multimetre sigortasını izler.
- **Neden?:** yanan bir parçanın neden yandığını açıklar.

Programlar aynı bulguları İngilizce olarak [API](15-ai-ajanlari.md)'nin `circuit.diagnose` yönteminden alır. `circuit.energy` ise devrenin enerjisinin nereye gittiğini parça parça söyler: ne kadarı
ısı oldu, motor ne kadarını iş olarak verdi, ne kadarı tutuluyor ve pil bu çekişle kaç saat gider.

## Dünyada ölçüm

**Dünya** sayfasında:

- Alttaki **Kablolar ve ölçümler** sekmesi her kablonun akımını, gücünü ve yük yüzdesini gösterir.
- Kablo çekme aracında fare bir pinin üstündeyken pinin canlı gerilimi görünür.
- Seçili nesnenin denetçisinde **Canlı ölçüm** bölümü vardır.

## Kayıt

**Dosya → Simülasyon kaydını kaydet (.rwsim)…** ölçüm kanallarını, olayları ve seri çıktıyı projeyle birlikte saklar. Kaydı açınca dalga biçimleri osiloskopta, olaylar günlükte yeniden görünür.

---

[← Önceki: 7. Dünya](07-dunya.md) · [İçindekiler](README.md) · [Sonraki: 9. Klavye kısayolları →](09-kisayollar.md)
