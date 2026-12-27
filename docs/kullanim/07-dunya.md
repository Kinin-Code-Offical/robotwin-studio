# 7. Dünya

**Dünya** sayfası her şeyin bir araya geldiği yerdir. Tasarladığınız kartları, katalogdaki parçaları, mekanik gövdeleri ve 3D modelleri gerçek fizikli bir ortama koyar, kablolarla bağlar, vidalar veya menteşelerle birleştirir ve hepsini birlikte çalıştırırsınız. Devre, kartların yazılımı, radyo ve fizik aynı anda, adım adım hesaplanır.

![Arduino ile iki eksenli servo kol](../images/world-servo-arm.png)

![Çalışırken: Arduino iki servoyu sırayla döndürüyor, kollar onlarla dönüyor](../images/world-servo-arm-run.gif)

## Üç 3B editörde aynı gezinme

Parça, Montaj ve Dünya aynı fareyle gezilir: orta tuşla ya da Alt+sol tuşla sürükleyince döner, Shift+orta tuşla ya da sağ tuşla sürükleyince kayar, tekerlek yakınlaştırır; sağ tıklayıp bırakınca (sürüklemeden) menü açılır. Montaj ve Dünya'da boşlukta sol tuşla sürüklemek de döndürür (Parça'da orada kutuyla seçilir). Üçünde de sağ üstte aynı görünüm küpü durur: bir yüzüne ya da köşesine tıklayınca o yönden bakılır. Parça sayfasında küpün altında perspektif/ortografik ve hepsini sığdır düğmeleri kalır. Sağdaki panelin adı her sayfada **Özellikler**.

## Özellikler: nesnenin denetçisi

Sağdaki **Özellikler** paneli (nesnenin denetçisi; Devre, PCB ve Parça sayfalarındakiyle aynı adda) seçili nesnenin yalnızca gerçekten kullandığı bölümleri gösterir: önce ad, konum ve yön, fizik (sabitlik, malzeme, kütle), boyut ve görünüş; sonra nesnenin türüne özgü bölümler (kart, bileşen, kanat bağlantısı, kabuk, anahtar, kumanda). Bir gövdeye eklenebilen ek fizikler (**Kabuk**, **Basınçlı kap**, **Kurtarma paraşütü**, **Hava (özel ayar)**, **Davranış**) yalnızca açıksa görünür ve başlıklarında **Kaldır** vardır; diğerleri **Özellikler → Bileşen ekle** menüsündedir.

Denetçi bileşen kartlarından oluşur: **Konum ve yön**, **Fizik**, nesnenin türüne göre kinematik, araç, kabuk gibi bölümler. Kartın başlığına tıklamak onu katlar (uygulama açık kaldıkça hatırlanır). Başlıktaki ⋮ menüsü: **Konum ve yön** kartında konumu / dönüşü kopyala ve başka bir parçaya yapıştır, dönüşü sıfırla, zemine indir; **Fizik** kartında sıfırla; her kartta hepsini katla / aç. **Bileşen ekle** aranabilir bir liste açar: yazdıkça süzülür, kategoriler kendi listesini açar, Enter ilkini ekler; üzerine gelinen bileşenin ne eklediği listenin altında yazar. Eklenen bileşen kendi kartında açık gelir, görünüm ona kayar ve kart bir an vurgulanır: ayarları (kabukta duvar ve kablo delikleri, paraşütte kanopi çapı ve açılma zamanı, kapta gaz ve lüle…) hemen oradadır. Bir eklemin yayı, yatağı ya da dişli bağı **Mekanik bağlantılar** kartında o eklemin altında açılır. Bileşen, kartın başlığındaki **Kaldır** ya da ⋮ → **Bileşeni kaldır** ile çıkar. Başlıktaki **?** kılavuzu o bileşenin bölümünde açar (kendi bölümü olmayan kartta kılavuzda adını arar). Kabuk, basınçlı kap, paraşüt ve arıza senaryosunun başlığında bir kutu vardır: işareti kaldırınca bileşen kapanır, çalıştırmada hiç yokmuş gibi davranılır (kabuk yeniden dolu gövde olur), ama ayarları saklanır ve kutu yeniden işaretlenince aynen geri gelir. Bu bileşenlerin ⋮ menüsünde **Bileşeni kopyala** ve **Değerleri yapıştır** vardır; kopyalanan bileşeni taşıyabilen ama henüz taşımayan bir parçada herhangi bir kartın ⋮ menüsü **Yeni bileşen olarak yapıştır** sunar (kabuk yalnız kutuya, kap ve kabuk aynı gövdeye birlikte gelmez). **Fizik** kartının ⋮ menüsü sabitliği, malzemeyi, doluluğu, kütleyi, sönümü ve kilitleri kopyalayıp başka parçaya yapıştırır.

## Bir dünya açmak

- **Yeni dünya** (Ctrl+Shift+N): sonsuz tabanlı boş bir atölye.
- **Bu devreyi yeni bir dünyaya koy:** açık devrenizi bir kart olarak yeni dünyaya koyar.
- **Aç…:** kayıtlı bir `.rwworld` dosyası.
- **Dünya şablonları** (Başlangıç sayfası veya **Dosya → Dünya şablonundan**):

| Şablon | İçerik |
| --- | --- |
| Boş atölye | Sonsuz taban, 25 °C |
| Kabloyla bağlı iki kart | 9 V güç kartı ve LED kartı ayrı PCB'lerde; iki kablo bağlanınca LED'ler yanar |
| Arduino ile iki eksenli servo kol | Uno iki SG90 servoyu sürer; ikinci servo birincinin koluna vidalı |
| Arduino ile step motorlu Z ekseni (vidalı mil) | Uno, A4988 ile NEMA 17'yi döndürür; T8 vidalı mil taşıyıcıyı rampalı hızla 40 mm kaldırıp indirir |
| Arduino, LCD ve OLED (I²C kablolu) | Uno, 16×2 LCD, 128×64 OLED ve potansiyometre I²C kablolarıyla bağlı |
| İki tekerlekli araba (gerçek fizik) | PLA şase, iki TT motor ve tekerlek tek aks üzerinde, bilyeli sarhoş teker, 4×AA pil |
| Ultrasonik mesafe sensörü ve engeller | HC-SR04 önündeki engele gerçekten ölçüm yapar |
| Pil, motor ve tekerlek | 4×AA pil TT motoru sürer, tekerlek motor milinde |
| Fabrika hücresi (robot kol + konveyör) | 6 eksenli kol, konveyör bandı, ışık perdesi |
| Üretim hattı (ayıklama, robot, emniyet) | 2,8 m konveyör, PLC'li ayıklama istasyonu (fotosel, itici, ret kasası), paletleyen robot, emniyet rölesinden geçen acil durdurma ve koruma kapısı |
| SCARA al-bırak (paralel tutucu) | SCARA kol parçaları paralel tutucuyla taşır |
| Pervane itki standı | 8520 motorlar ve pervaneler: devir, itki, tork, akım canlı |
| Mini drone kalkışı | Dört 8520 motorlu 40 g X gövde itkiyle havalanır |
| ESP32 dörtlü | Fırçasız motorlar, ESC'ler, MPU-6050; ESP32'deki uçuş yazılımı gövdeyi dengede tutar |
| Elektronik kutusu | Kapaklı içi boş gövde, içinde Uno ve 9 V pil; sığma denetimi, röntgen ve patlatılmış görünüm |
| Motorlu planör (İHA) | 1 m planör, 2212 fırçasız motor, ESP32 uçuş kartı; denge yalnız pilin konumuyla |
| Planör | Balsa gövde, karbon kuyruk borusu, Nano + iki servo, itme çubukları; elden atılır |
| Mekanum tekerlekli araba | Dört TT motor ve mekanum tekerleklerle yana kayar |
| Işıklar: LED'ler ve lambalar | Karanlık odada LED'ler, RGB LED, güç LED'i, ampul ve LED şerit |
| Kumandalı araba (ESP32 + PS5 kumanda) | Kendi PCB'li ESP32 + DRV8833 kartı, USB-C şarjlı 2S pil, eşleşmiş DualSense |
| PS5 kumandalı uçak: pistten kalkış, ESP32 uçuş kartı | 1 m eğitim uçağı, kanatçıklar, üç tekerlekli iniş takımı, Bluepad32 uçuş kartı, model uçak sahası ([ayrıntı](#ps5-kumandalı-uçak)) |
| Su roketi | 2 L PET şişe, 0,6 L su, 4 bar; su jeti, hava itkisi, kanatçıklar |
| Katı yakıtlı motor test standı (KNSB) | İki BATES şeker yakıt tanesi; basınç ve itki yanma hızından çıkar |
| Katı yakıtlı roket: e-kibritle fırlatma ve paraşüt | G sınıfı KNSB motorlu 41 mm roket; 2 s geri sayımla kapanan anahtar e-kibriti ateşler, roket ~1 km'ye çıkar, tepe noktasında paraşüt açılır |
| Kap ve bilyeler: içi boş parçalar | Modelleyicide yapılmış tepsi ve boru; bilyeler ve küpler tepsinin içine, bir bilye borunun deliğinden yere düşer |
| Su bardağı: servo suyu döker | ESP32, yan yatırılmış bir SG90'ın kolundaki cam bardağı 90° devirir; 193 ml su kâseye dökülür ([sıvılar](#sıvılar)) |
| Çizgi izleyen araç | Mat, solmuş ve parlak bant üstünde 5 kanallı TCRT5000 |
| Sensör gezgini | Kamera, LiDAR, GPS, IMU, pusula ve enkoderler canlı |
| ESP32 + OV2640 kamera ile bant bulma | Kamera pisti yukarıdan görür, ESP32 bandı bulur |
| Rüzgâr, fan, konveyör ve ifadeler | Türbülanslı rüzgâr, fan, konveyör ve ifadeyle yazılan kuvvetler |
| Arazi parkuru, Kapalı atölye | Şekillendirilmiş arazi, boyalı zemin katmanları |
| Esnek gövdeler: cetvel, plaka, kemer, bimetal | Ucundaki ağırlıkla eğilen çelik cetvel, köşesinden burulan alüminyum plaka, eğri kemer ve ısınınca kıvrılan bimetal şerit; kart canlı sehim, moment ve gerilme gösterir |
| Buhar: kaynayan su ve soğuk kapak | 900 °C'lik taş suyu kaynatır; buhar görünür sise döner, soğuk kapakta yoğuşur ve damla damla geri düşer |

## Ekranın bölümleri

- **Üst araç çubuğu** (yalnız simgeler; adları ipucunda):
  - Solda: dünyanın ya da montajın simgesi, geri al / yinele, **Bağla** grubu (kablo K, eklem B, bağ H, ip) ve cetvel (M). Bir gruba basılı tutunca ya da sağ tıklayınca öteki araçları açılır. Montaj'da bağlama araçları, sabitle, patlatılmış görünüm ve denetimler ortadadır.
  - Ortada: çalıştır / duraklat, 10 ms ilerlet, durdur ve başa dön, kayıt ve hız (1× gerçek zaman).
  - Sağda: kamera, kamera takibi, hepsini sığdır ve **Görünüm** (sahne + oyun, kaplamalar, panellerin yeri).
- **Seçimin yanındaki çubuk:** sığdır, döndürme adımı kadar çevir, çoğalt, sabitle, etkinleştir, bağla ve sil; Montaj'da desenle çoğalt da vardır.
- **Sahnenin üstündeki kaplamalar**: solda **Araçlar** (seç, taşı, döndür, ölçekle; hepsi bir arada ile dikdörtgen tek düğmede), üstte **Izgara ve yakalama** (mıknatıs, adım, tam pencere), sağ üst köşede çerçevesiz **görünüm küpü**. Küpün bir yüzüne tıklamak o yöne (üst, ön, sağ…), bir köşesine tıklamak o köşeden izometrik bakışa geçer. Küp kamerayla birlikte döner, yüzleri eksen renklerindedir (X kırmızı, Y yeşil, Z mavi); kaplama menüsünden gizlenebilir. Hepsini sığdır (F) üst çubuğun sağındadır.
- **Sol panel sekmeleri:** **Sahne**, **Kartlar**, **Parçalar**, **Mekanik**, **Ortam**.
- **Ortada** 3D görünüm.
- **Sağda** denetçi: seçili nesnenin adı, konumu, fiziği, kabloları ve bağlantıları.
- **Alt sekmeler:** **Olaylar**, **Seri monitör**, **Kablolar ve ölçümler**, **RF**, **Sensörler**.
- **PLC ve HMI denetimi:** dünyadaki PLC programları ve operatör paneli, hiçbir şey çalışmadan denetlenir. Derlenmeyen bir program (PLC bir sonraki çalıştırmada STOP'ta başlardı) ve PLC'sinin programında olmayan bir değişkene bağlı bir panel öğesi (yazım hatalı "Sicaklk" gibi; eskiden öğe sessizce cansız kalırdı) **Sorunlar**'da **PLC ve HMI** alanında listelenir. HMI tasarımcısında böyle bir değişkenin kutusunun altında programdaki en yakın ad önerilir ("SICAKLIK mı?"). Derlenmeyen bir programı kaydederken önce sorulur (**Yine de kaydet** / **Vazgeç**); düzenleyici pencerelerinden kaydedilince hemen söylenir. Çalışan bir PLC derlenmeyen programı yüklemez, eski programıyla sürer: gerçek bir PLC de derlenmeyen bir yüklemeyi geri çevirir.
- **Olaylar ve arızalar:** her satırın başındaki nokta türünü söyler (kırmızı arıza, sarı uyarı, gri bilgi), arızaların metni kalındır. Listenin üstündeki üç düğme her türü sayısıyla gösterir ve basınca o türü gizler ya da gösterir; katman düğmesi satırları kaynaklarına göre gruplar, arama kutusu kaynakta ve iletide arar. Bir arızanın satırına tıklamak arızalı nesneyi seçer. Arıza tek bir modelden geçer: yanan devre parçası, kopan kablo, STOP ya da FAULT'a düşen PLC ve arızaya geçen makine, kopan eklem ya da parça, duran çözücü. Hepsi **Olaylar**'da arıza olarak yazılır, nesnesini bir sonraki çalıştırmaya dek işaretler (yanan parça kömürleşir, öteki arızalar kırmızı yanıp söner; sahne ağacında "arıza" işareti ve hangi alanın arızası olduğu, denetçide **DURUM** satırında nedeni) ve **Sorunlar**'da **Çalışmadaki arızalar** alanında listelenir. **Arıza olunca simülasyonu duraklat** ayarı açıksa hangi türden olursa olsun her arızada zaman durur. API'de aynı arızalar `failure` olayı olarak, alanlarıyla birlikte gelir.

  ![Olaylar'da bir arıza: boğazı daraltılmış şeker motoru aşırı basınçla patlıyor; satırı kırmızı noktalı ve kalın, listenin üstünde bir arıza sayılı, durum çubuğunda hata sayısı ve arızanın nedeni](../images/world-fault-events.png)

### Panelleri yerleştirme

**Sahne** (dünyadaki nesnelerin ağacı), **Ekle** (eklenebilecek parçalar), **Özellikler** ve alt sekmelerin her biri (Olaylar, Seri monitör, Kablolar ve ölçümler, RF, Sensörler) taşınabilir bir paneldir:

- **Ayrı pencereye almak:** Panelin başlığını ya da alttaki sekmesini tutup sürükleyin. Panel kendi penceresine kopar ve fareyle birlikte gelir; başlıktaki pencere düğmesi de aynı işi yapar. Pencereyi ikinci ekrana taşıyabilirsiniz. Ayrı penceredeki panel de simülasyon sırasında canlı güncellenir.
- **Kenara yerleştirmek:** Ayrı pencereyi başlığından sürükleyip ana pencerenin üzerine getirince **Sol**, **Sağ** ve **Alt** kılavuzları çıkar. Fare bir kenara yaklaşınca panelin oturacağı alan vurgulanır, bırakınca panel oraya yerleşir. Ortada bırakılan pencere ayrı kalır. Pencerenin üstündeki **Sola / Sağa / Alta** düğmeleri sürüklemeden yerleştirir. Pencereyi kapatmak paneli son durduğu yere geri koyar.
- **Aynı kenarda birden çok panel:** Aynı kenara konan paneller üst üste dizilir. İçeriği kısa olan panel yalnız içeriği kadar yer tutar, kalanı ötekiler alır. Aralarındaki çizgiyi sürükleyince yükseklikler sizin verdiğiniz gibi kalır; çizgiye çift tıklayınca yeniden içeriğe göre ayarlanır. Kenar çizgisini sürükleyerek sütun genişliğini ayarlayın. Örneğin Seri monitörü Özellikler'in altına, Olaylar'ı Ekle'nin altına alıp alt bölmeyi kapatarak sahneyi büyütebilirsiniz.
- **Panel menüsü:** Başlıktaki **⋯** düğmesi ya da başlığa veya sekmeye sağ tık: **Solda**, **Sağda**, **Alt bölmede (sekme)**, **Ayrı pencerede**, **Yukarı / Aşağı taşı**, **Gizli**. Sahne, Ekle ve Özellikler alt bölmeye konamaz.
- **Görünüm** (araç çubuğunun sağ ucundaki düğme) ya da **Görünüm → Dünya panelleri:** her panelin nerede olduğunu gösterir ve değiştirir. Gizlenen paneller buradan geri açılır. Ayrıca **Alt bölmeyi göster**, **Sol ve sağ panelleri yer değiştir**, **Ayrı pencereleri geri yerleştir** ve **Düzeni sıfırla** buradadır.

Düzen, ayrı pencerelerin konumu ve boyutu dahil saklanır; programı kapatıp açtığınızda aynen gelir. Sahne + Oyun görünümünde (G) **Paneller** kapalıyken kenar sütunları ve alt bölme gizlenir, ayrı penceredeki paneller açık kalır.

![Özellikler ve Seri monitör solda, Sahne, Ekle ve Olaylar sağda; Kablolar ve ölçümler altta](../images/world-panels.png)

![Ayrı pencere sürüklenirken çıkan yerleştirme kılavuzları; sol kenar seçili, panelin oturacağı alan vurgulu](../images/world-panel-guides.png)

### Görüntü, video ve kamera görünümleri

Görünümün üstündeki **Kamera** düğmesi (resim simgesi):

- **Görüntü kaydet** görünümü PNG olarak kaydeder: görünüm boyutunda, Full HD (1920 × 1080), 4K (3840 × 2160) ya da görünümün iki katı. Görüntü büyütülmez, o boyutta yeniden çizilir: GPU çizerinde ışıkları, gölgeleri ve malzemeleriyle; Direct3D 11 açılamayan bilgisayarda WPF ile aynı çözünürlükte.
- **Videoya kaydet (MP4)…** görünümü o andan durdurulana kadar saniyede 30 kare MP4 olarak kaydeder (görünüm boyutunda, en çok 1920 piksel genişlik): koşu çalışırken ne görünüyorsa. Kayıt sürerken durum çubuğu süreyi yazar; aynı menüdeki **Kaydı durdur** dosyayı kapatır. Video gerçek zamanı izler: yavaş bir karede son kare yinelenir.
- **Görünümü kaydet…** kameranın yerini (baktığı nokta, uzaklık, dönüş ve eğim) bir adla dünyayla birlikte saklar; kayıtlı görünümler menüde listelenir, tıklanınca kamera oraya döner, **Kayıtlı görünümü sil** birini siler. Her görüntü ve video aynı çerçeveden alınabilir.

Kayıtlı bir koşunun ağır çekim filmi, GIF'i ya da kareleri render penceresindedir (**Analiz**).

### Kamera takibi

Sağ üstteki takip düğmesi (Shift+F) koşu sırasında kamerayı seçili parçaya, seçim yoksa ilk hareketli parçaya bağlar. Düğmeye basılı tutunca ya da sağ tıklayınca biçimi seçilir:

| Biçim | Ne yapar |
| --- | --- |
| **Birlikte takip et** | Parçayla birlikte gider, yönü değişmez |
| **Arkasından takip et** | Parçanın gidiş yönüyle birlikte döner; araç geri giderken arkasında kalır |
| **Yerinden izle** | Olduğu yerde durur, parçaya bakar |

Kamera sabit hızda geride kalmaz; çarpma ve titreşim görüntüyü sarsmaz. Döndürme, kaydırma ve yakınlaştırma takip sürerken de çalışır. **Görünümü kaydet…** takibi de saklar: o görünüme geçince kamera aynı parçayı yeniden izler.

### Zemin

Zemin karoları ufka kadar uzar; uzaklaştıkça ince çizgiler söner, on katı aralıklı olanlar kalır. Sahne ağacında **Ortam › Zemin** satırı ayarlarını açar:

- **Sınırlı:** genişliği ve derinliği olan bir taban. Malzemesi ve algılayıcıların gördüğü zemin kenarında biter; çevresine duvar konabilir. Duvarlar dünyanın parçasıdır: çarpan durur, sıvı arkalarında kalır, kamera ve uzaklık algılayıcıları görür.
- **Sonsuz:** her yerde zemin. Uzağa giden araçlar için; duvarı yoktur.
- **Malzeme:** ızgara, beton, asfalt, ahşap, fayans, halı, çim, kum, buz, çelik ya da kauçuk. Parçaların zeminde nasıl kaydığını da belirler.

Sonsuz tabanı sağ tık menüsünden (**Oluştur › Zemin › Sonsuz taban**) ya da ekleme aramasından (Shift+A) da ekleyebilirsiniz. Yeni dünyalar sonsuz tabanla başlar. Arazili bir dünyada zemin arazidir; kenarındaki doku ufka kadar sürer.

## Adım adım: ilk dünyanız

Bu örnekte bir pil bir motoru, motor da bir tekerleği döndürecek.

1. **Yeni dünya** (Ctrl+Shift+N) açın.
2. **Parçalar** sekmesinde aramaya `pil` yazın ve **4×AA Pil 6 V**'u ekleyin. Sonra `motor` yazıp **TT Redüktörlü Motor 1:48**'i ekleyin.
3. Motoru seçin. Sağdaki **Fizik** bölümünde **Yerinde sabit** anahtarını açın. Böylece motor dönerken yerinden kaçmaz.
4. **Mekanik** sekmesinden bir **Tekerlek** ekleyin.
5. Tekerlek seçiliyken **Bağla** aracını (B) seçin ve motora tıklayın. Açılan menüden motorun miline takan satırı seçin ("… · Miline tak: ucu miline oturur, birlikte döner").
6. **Kablo çek** aracını (K) seçin. Pilin `+` pinine, sonra motorun bir pinine tıklayın. Aynısını pilin `−` pini ve motorun diğer pini için yapın. Fare bir pinin üstündeyken pinin adı, canlı gerilimi ve kaç kablo bağlı olduğu görünür.
7. **Dünyayı çalıştır** (F5). Motor döner, tekerlek döner, motor sesi duyulur.
8. Alttaki **Kablolar ve ölçümler** sekmesinde her kablonun akımını, gücünü ve yük yüzdesini görün.
9. **Durdur ve başa dön** (Shift+F5) ile her şeyi başlangıç durumuna getirin.

## Nesne türleri

### Kartlar

Kendi tasarladığınız devre + PCB + kod üçlüsü. **Kartlar** sekmesinde:

- **Açık sekmeden:** açık bir devreyi karta dönüştürüp ekler.
- **Proje dosyasından kart ekle (.rwproj)…**
- **Yeni boş kart tasarla**
- **Hazır modül kartları:** Arduino Uno, Arduino Nano, ESP32 DevKit V1, ESP32 DevKitC, fırçalı uçuş kontrolcüsü.

Aynı tasarımı birden çok kez koyabilirsiniz; kopyalar aynı devreyi paylaşır. Kart seçiliyken denetçide:

- **Şema · PCB · Kod:** kartın devresini, baskılı devresini ve kodunu açar ([4. Kod](04-kod.md)); araç çubuğunun başındaki düğmeler ve sağ tıktaki **Git** menüsü de aynı yere gider.
- **Ayrı proje dosyası olarak dışa aktar…**

### Robotlar: projesine bağlı montaj

Bir kartı tek başına değil, projenin bütün montajını (kart, ayrı parçalar, şasi, eklemler, kablolar) dünyaya koymak için **Kartlar** sekmesinde **Robot ekle** altından **Açık sekmeden robot** ya da **Proje dosyasından robot ekle…** seçin (bir devre projesi ya da bir robot belgesi: kendi Montajı olan dosya). Robot tek parça olarak gelir ve projesine bağlı kalır:

- Dünya açılırken projesi değişmiş robotlar bir bildirimle söylenir; **Güncelle** robotu projenin şimdiki montajıyla değiştirir. Robotun dünyadaki yeri, dünyaya kurduğunuz kablolar ve eklemler (bir masaya vida, bir güç kaynağının kablosu) korunur; parçası projeden çıkmış bir bağlantı kaldırılır ve söylenir. Bir adımda geri alınır.
- Robotun bir parçası seçiliyken denetçideki **Robot** kartı projesinin durumunu gösterir: **Projesinden güncelle**, **Bağı kopar** (parçalar dünyada kalır, projeyi artık izlemez) ve **Robotu kaldır**.
- Projesi bulunamazsa robot dünyadaki kopyasıyla çalışmaya devam eder.
- Robotun bir parçasında dünyada değiştirdiğiniz değerler (kütle, malzeme, bir parametre) robotundan farklı sayılır: Robot kartında listelenir, parametrenin etiketi kalın ve noktalı altı çizili görünür, **Kaynağa döndür** onları robotundakilere döndürür. Robot projesinden güncellendiğinde bu değerler korunur.

Proje dosyasından tek başına konan bir kart da projesini izler: proje değişmişse dünya açılırken söylenir ve kart seçiliyken denetçide **Projesinden güncelle** görünür; kartta artık olmayan bir parçaya giden kablolar kaldırılıp söylenir.

Sol kenardaki **proje gezgini** (**Ctrl+B**) aynı bilgiyi kalıcı olarak gösterir: klasörün belgeleri, her projenin kaç dünyada kullanıldığı ve projesi değişmiş robotlar sarı noktayla (bkz. [Başlarken](01-baslarken.md)). **Dosya → Proje haritası…** açık belgenin klasöründeki projeleri, dünyaları, parçaları, kütüphaneleri, analizleri ve kayıtları listeler: her projenin hangi dünyada robot ya da kart olarak kullanıldığını ve bu kullanımın güncel olup olmadığını gösterir; bir satıra tıklamak belgeyi açar. Bir proje kaydedildiğinde onu kullanan dünyalar (klasöründekiler ve son açılanlar) bir bildirimle söylenir.

### Engel serpmek

**Ortam** sekmesindeki **Engel serp** bölümü kutu, taş (küre) ya da direk (silindir) türünden istenen sayıda engeli rastgele boy ve yönde, görünümün ortasındaki dairenin içine birbirine değmeden koyar (LiDAR ve gezinme denemeleri için). En küçük ve en büyük boy, sayı ve alanın yarıçapı seçilir; her basış başka bir dağılım verir, Ctrl+Z hepsini birden geri alır.

### Sıvı ve ısı fırçaları

**Mekanik** sekmesindeki sıvıların altında **Sıvı fırçası** var: sıvının türünü (su, deniz suyu, etanol, süt, yağ, gliserin, bal), bir kabın ne kadar dolacağını ve serilen tabakanın derinliğini seçin, anahtarı açın. Bir bardağa ya da kâseye (duvarı ve tabanı olan dik bir silindir) tıklamak onu duvarının içinde, tabanının üstünde o seviyeye kadar doldurur; zemine ya da bir parçanın üstüne sürüklemek sürüklenen dikdörtgene o derinlikte bir sıvı tabakası serer, tek tık 10 cm'lik bir kare serer. Dünya çalışınca sıvı parçacıklarla akar: serilen tabaka gerçekte olduğu gibi yayılır. **Musluk** kipinde tıklanan yerin 10 cm üstüne ya da tıklanan kabın ağzının üstüne, ayarlanan debide (L/dk) ve en çok ayarlanan miktarda aşağı akan küçük bir musluk konur. Bir sıvının denetçisindeki **Musluk** anahtarı herhangi bir sıvı hacmini kaynağa çevirir: debi, en çok miktar, aktığı yüz, boş başlaması ve çalışırken o ana kadar akan miktar.

**Ortam** sekmesindeki **Isı fırçası** nesnelere üç şeyden birini boyar: **Sıcaklık** (dünya başlarken o sıcaklıktadırlar; ısı ağı, sıvılar ve enerji defteri bunu okur), **Kaynak** (gövdelerine sürekli o kadar watt girer: ısıtıcı plaka) ya da **Termostat** (onları o sıcaklıkta tutar, gerekirse ısı alır; en çok güç yazılıysa o sınırdır). Değeri yazın, anahtarı açın ve dairenin altından geçecek biçimde nesnelerin üstünden sürükleyin; Ctrl ile sürüklemek boyananı kaldırır. Boyanan bir nesnenin denetçisinde **Isı** kartı açılır (başlangıç sıcaklığı, ısı kaynağı, termostat ve çalışırken uygulanan güç); kart **Bileşen ekle → Isı** ile de eklenir. **[ ]** ya da **Shift+teker** daireyi büyütür ya da küçültür. Her iki fırça da **Esc** ya da sağ tıkla bırakılır, bir vuruş tek bir geri almayla geri alınır; aynı anda yalnız bir fırça elde olur.

### Parçalar

Katalogdaki tek bir parça: servo, motor, pil, sensör, ekran, Arduino… **Parçalar** sekmesinde arama kutusu ve kategoriler vardır: Geliştirme, Elektromekanik, Güç, Sensör, Ekran, Anahtarlama, **Kablosuz ve USB**. Parametreleri denetçideki **Parametreler** bölümünden değiştirin.

Tek başına konmuş bir Arduino veya ESP32'yi **Kart tasarımına dönüştür ve kodunu aç** ile programlanabilir bir karta dönüştürebilirsiniz.

### Mekanik gövdeler

**Mekanik** sekmesindeki **Temel şekiller:** Kutu, Plaka / şase, Kol / çubuk, Silindir, Tekerlek (kauçuk lastikli), Küre / bilye, Masa / sabit zemin. Boyut ve renk denetçiden ayarlanır. **Gövde kabukları** (kapaklı içi boş gövdeler) içinde kart ve pil taşır; **Uçuş yüzeyleri** (kanat, irtifa dümenli yatay kuyruk, yön dümenli dikey kuyruk) gerçek kaldırma, sürükleme ve moment üretir.

### Çarpışma şekilleri

Her parçanın katı gövdesi kendi 3D modelinden çıkarılır: yuvarlak bir motor gövdesi yuvarlanır, kanat sivrilen biçimiyle, kumanda kendi dış hattıyla çarpışır (sınır kutusu değil). Bacaklar, pinler ve kablo uçları gibi ince parçalar gövdeye katılmaz. **Görünüm → Çarpışma şekilleri (dünya)** fiziğin gerçekten çarpıştırdığı gövdeleri modellerin üzerinde yarı saydam çizer; simülasyon çalışırken gövdelerle birlikte hareket eder. İçi boş modeller (modelleyicide yapılmış ya da içe aktarılmış tepsi, kap, boru, U braket) dışbükey parçalara ayrılır; böylece içlerine bir şey konabilir, bir bilye borunun deliğinden geçer. Yuvarlak delikler tam çapında açık kalır: Ø10 bir delikten Ø9,8 bir pim geçer, Ø10,4 bir pim geçmez. Birbirini kesen deliklerin çevresi bütün olmadığından bunlar kapalı kalabilir; **Montaj denetimi** kapanan deliği, iç içe duran parçaları ve birbirine sabitken aralarında boşluk kalanları listeler. Örnek: **Kap ve bilyeler** şablonu. Matematiği: [Katı cisim ve temas](../fizik/02-mekanik.md).

Farkı sayıyla da görürsünüz: bir modelin ya da parçanın denetçisinde **Fizik** kartının altında çarpışma şeklinin türü (dışbükey zarf, kutu, küre, silindir) ve hacminin modelin hacmine oranı yazar; %100'ün çok üstü, şeklin parçanın çevresine boşluk kattığını söyler (bir L braketin zarfı köşesini doldurur). İki mesafe bunun nerede olduğunu söyler: şeklin modelden en çok ne kadar taştığı (10 mm'lik bir L braketin zarfı köşesinden 4 mm uzakta durur, Ø100 bir topun çevresindeki küp köşelerinde 36,6 mm) ve model şeklin dışına çıkıyorsa ne kadar çıktığı (şeklin dışarıda bıraktığı bir pim ya da kulak, hacimler tutsa da hiçbir şeye çarpmaz). Aynı satır, başsız bir koşunun pişirilmiş geometri olmadan kullandığı kutunun oranını da verir; başsız koşuda da modelin kendi şeklini istiyorsanız `--bake-geometry` ile geometriyi pişirin ([API](../gelistirici/API.md)).

![Kap ve bilyeler: tepsinin zemin ve duvar parçaları, borunun dilimleri](../images/world-containers.png)

### Basınçlı kaplar ve roketler

**Mekanik → Basınçlı kaplar ve roketler** bölümünde PET şişe (su roketi), hava tankı, katı yakıtlı motor ve roket kanatçığı vardır. Silindir, kutu veya küre bir gövdeyi denetçide **Bileşen ekle → Basınçlı kap (gaz fiziği)** ile basınçlı kap yapabilirsiniz:

- **Gaz, basınç, iç hacim, duvar, su:** kabın içindekiler. Gaz ideal gaz yasasıyla (p·V = m·R·T) hesaplanır.
- **Lüle:** boğaz ve çıkış çapı, jetin çıktığı yüz. Akış izentropiktir; basınç oranı yeterince yüksekse boğazda ses hızına ulaşır, genişleyen lüle gazı süpersonik hızlandırır. İtki ṁ·vₑ + (pₑ − pₐ)·Aₑ olarak gövdeye lülenin olduğu yerden uygulanır.
- **Vana açılır (s):** rampa lüleyi bu ana kadar kapalı tutar.
- **Su:** lüleyi kapattığı sürece önce su çıkar (Bernoulli; roketin ivmesi suyu lüleye bastırır), sonra hava.
- **Katı yakıt:** KNSB, KNDX veya APCP tanesi; yanma hızı basınca bağlıdır (r = a·pⁿ). Oda basıncı, yanma yüzeyinin ürettiği gaz ile lüleden çıkan gazın dengesinden kendiliğinden çıkar; itki eğrisi hazır okunmaz. Motora bağlı bir **e-match** devreden ateşlenince ya da **Ateşleme zamanı** gelince tutuşur.
- **Patlama:** basınç, duvarın çeper gerilmesini (σ = p·r/t) malzemenin dayanımına çıkarırsa kap patlar.

Kabın kütlesi gaz, su ve yakıt azaldıkça düşer; sıcak gaz duvarı ve lüle boğazını ısıtır (ısı kamerasında görünür). Çalışırken denetçide basınç, sıcaklık, itki, yakıt yüzeyinin sıcaklığı, yanan yüzey oranı ve durum canlı okunur. **Su roketi**, **Katı yakıtlı motor test standı** ve **Katı yakıtlı roket** şablonlarıyla başlayın. Matematiği: [Gaz ve roketler](../fizik/05-gaz-ve-roket.md).

### Ateşleme ve fırlatma

Katı yakıt, e-kibrit ateşlendiği an yanmaz. E-kibrit ve üzerindeki ateşleyici barutu yanar, sıcak gazı yakıt yüzeyini ısıtır; yüzeyi tutuşma sıcaklığına çıkan bölge yanar ve alev lüleye doğru yayılır. Denetçide **Ateşleyici barutu (g)** ve **Ateşleyici yanma süresi (ms)** ayarlanır. Barutu 0 yaparsanız yalnız e-kibrit başı kalır; şekerli yakıt çoğu zaman tutuşmaz ve olay günlüğü nedenini yazar ("yakıt yüzeyi en çok 122 °C oldu").

E-kibriti ateşlemenin iki yolu var:

- **Fırlatma kontrolcüsü:** pil → anahtar → e-kibrit → pil. Anahtarın denetçisinde **Kendiliğinden kapanır (s)** bir geri sayım verir. Simülasyon çalışırken **Kapat** düğmesi anahtarı elle kapatır.
- **Kartla:** bir MOSFET'i karttan sürüp e-kibriti ateşleyin (ör. altimetre ya da uzaktan kumanda ile).

E-kibrit, motorun **Ateşleme** ayarında seçilir ya da motora mekanik olarak bağlanır.

### Paraşüt

Herhangi bir gövdeye denetçide **Bileşen ekle → Kurtarma paraşütü** ile paraşüt verin ve **Kanopi çapı (m)** girin. Paraşüt, altimetre tırmanmanın bittiğini görünce (ya da **Açılma zamanı**nda) atılır. Kanopi, ipler gerilince dolma süresiyle açılır; açılma şoku ve iniş hızı fizikten çıkar. Çalışırken kanopi sahnede çizilir.

![Katı yakıtlı roket rampada: karton gövde, kanatçıklar, pil ve fırlatma anahtarı](../images/world-rocket-pad.png)

### Etiket ve katman

Denetçide nesnenin adının altında **Etiket** ve **Katman** vardır. Etiket parçanın ne olduğunu betiklere ve aramalara söyleyen bir sözcüktür (engel, hedef); listeden seçilir ya da **Etiket ekle…** ile yazılır. Katman çarpışmalar için bir gruptur: **Katman ekle…** yeni bir katmana ad verir (31'e kadar), **Çarpışma matrisi…** katman çarpışma matrisini açar. Matriste işareti kaldırılan iki katmanın parçaları birbirinin içinden geçer; zemin, arazi ve kablolar her zaman çarpışır. Değişiklik seçili bütün nesnelere uygulanır ve çalıştırmada etkilidir. Sahne ağacının araması nesneleri ada ya da türe göre bulur; sözcüğün önündeki `t:` etikete, `l:` katmana göre süzer (`t:engel`, `l:duvarlar`).

Eklemlerle birbirine bağlı parçalar, en çok iki eklem uzaktaysa birbirine çarpmaz; daha uzaktakiler gerçekteki gibi çarpışır. Bir montajın parçalarının hiçbirinin birbirine çarpmaması isteniyorsa, montajdaki herhangi bir parçanın **Fizik** bölümünde **Montaj kendine çarpmasın** açılır. Montajın zemin, duvar ve öteki nesnelerle çarpışması sürer.

Kendi 3D modeli olan bir parçanın neye değeceği **Fizik** bölümündeki çarpışma seçimiyle belirlenir. **Kendiliğinden**: kapalı model dışbükey parçalara bölünür (oyuğu oyuk kalır), açık model dış zarfını alır. **Yok**: parça hiçbir şeye, zemine de çarpmaz; kütlesi sayılır, eklemleri ve kaynakları tutar (bir gövdenin içindeki parçalar için). **Dış zarf**: modelin dış zarfı, tek dışbükey şekil. **Kutu**: modelin sınır kutusu. **Parçalı**: kapalı model dışbükey parçalara bölünür. Parçanın kütlesi ve eylemsizliği hangisi seçilirse seçilsin modelinindir. Bölme yalnız **Kendiliğinden** ve **Parçalı**da yapılır; sonucu diskte saklanır. Bir model bir kez bölünür: dünyası sonraki her açılışta, uygulama güncellendikten sonra da, parçaları diskten alır. Kapalı getirilen içi boş bir gövde (kalınlığı olan duvarlar, eksik üçgen yok) böylece oyuğunu korur ve içine döşenen kablolar içeride kalır; açık getirilirse dış zarfını alır, zarf oyuğu doldurur ve içindeki kabloları yüzeyine iter.

### Tetik bölgesi

Bir gövdeye **Bileşen ekle → Tetik bölgesi** verince parça, hiçbir şeyin çarpmadığı, içinden geçilen bir bölgeye döner (zemin ve diğer parçalar ona değmez). Bir parçanın sınır küresi bölgenin kutusuna değdiği anda **girdi**, değmez olunca **çıktı** olayları yazılır; çalışırken kartında içindeki parçalar listelenir. Bir parçaya sabitlenen bölge onunla gider: bir tutucunun erişimi, bandın ucundaki algılama alanı. Kartın kutusuyla kapatılınca yeniden katı bir parçadır.

### Esnek gövde

Bir kutu gövdeye **Bileşen ekle → Kumaş** verince gövde, iki uzun kenarı boyunca bir yaprak olur; en ince kenarı kalınlığıdır. Pamuk (malzeme **fabric**) çözgü ve atkı yönünde ayrı gerilme, kayma ve eğilme sertliğiyle uzar, kayar ve eğilir; başka bir malzeme (kâğıt, ince metal ya da plastik levha) sertliğini kendi E'sinden alır ve plastik momentini geçince kat izini tutar. Kartta **Hücre** (uzun kenar boyunca, varsayılan 24) ve **Tutturma** (bir eklem yalnız bağlantı noktasındaki parçacıkları ya da **Bütün kenar**ı tutar) vardır. Kumaş zemine ve parçalara sürtünmesiyle değer, havada sürüklenir; çalışırken parçacıklarının durduğu gibi çizilir, render kaydı da onları tutar. Örnek: **Kumaş: masa örtüsü ve rüzgârda bayrak** şablonu.

Bir kutu gövdeye **Bileşen ekle → Açık su** verince kutu bir havuz, göl ya da deniz olur; üstü su yüzeyidir. Kartta **Sıvı** (tatlı su, deniz suyu …), **Dalga** (genlik), **Dalga boyu**, **Dalga yönü** ve **Akıntı** vardır; dalgalar derinliğin dağılım bağıntısıyla yürür. İçindeki her parça yerel yüzeyin altında kalan hacmi kadar kaldırma, suya göre sürükleme ve eklenen kütle alır; içi boş tekne kenarından su alana kadar yüzer, sonra batar. Çalışırken yüzey dalgalarıyla çizilir. Örnek: **Göl: dalgada kayık ve şamandıra** ve **Su altı aracı** şablonları.

**Bileşen ekle → 3B hava** parçayı dünyada kendi akış kutusunda uçurur: hava her adımda parçanın her parçasına kuvvet ve moment verir, parça da hareketiyle havayı iter (esnek parçada her parçası ayrı). Parçanın şerit modeli ve genel sürüklemesi o zaman devre dışı kalır. Kartta kutunun parçanın boyuna göre büyüklüğü (**Kutu**), kutu boyunca sığan en ince hücrelerin sayısı (**Hücre**) ve beklenen **En hızlı hava** vardır. İnce hücreler yalnız parçanın yanındadır; dışa doğru iki ve dört kat büyürler. Hücre sayısını artırmak kuvveti gerçeğe yaklaştırır, süreyi uzatır. Kutuda yalnız o parça vardır; yüzey en az bir hücre kalınlığında olmalıdır.

**Bileşen ekle → Mıknatıs** gövdeyi kendi Z ekseninde mıknatıslı kalıcı bir mıknatıs yapar (**Sınıf** N35 … N52 ya da ferrit); iki yüzü de önündeki çelik parçaları çeker, tepkisi mıknatısa gelir. İki mıknatıs kutuplarına göre çeker ya da iter; değdiklerinde, aralarına giren kuvvet çekmelerini aşana dek birlikte kalırlar. Doğrusal solenoid ve tutucu elektromıknatıs **Parçalar → Eyleyiciler** altındadır: bobinleri devreden akım çeker, +Z yüzlerinin önündeki çeliği (solenoidde pistonu) çekerler.

Kutu ya da plaka biçimli bir gövdeye **Bileşen ekle → Esnek gövde** verince parça, en uzun kenarı boyunca bir kiriş gibi eğilir ve burulur: çelik cetvel, kart, karbon çubuk, ince bir kol. Eğilme direngenliği malzemenin E'si ile kesitin atalet momentinden (genişlik × kalınlık³ / 12; iki yön ayrı), burulma G·J'den gelir; kütle de parçanın kendi kütlesidir. Kartta **Parça sayısı** (varsayılan 10) ve **Sönüm oranı** (varsayılan 0,02) değişir; kart, bir ucundan tutulunca ilk eğilme frekansını da yazar. Gövde **Sabit** ise −eksen ucu kenetlidir, gerisi serbesttir; bir eklem, bağlandığı yerdeki parçayı tutar (uca asılan bir ağırlık ucu çeker). Çalışırken kiriş ekranda büküldüğü gibi çizilir; olaylarda parça sayısı ve fiziğin seçtiği alt adım yazar. Parçalar birlikte çözülür: parça sayısı alt adımı küçültmez, yalnız hesabı büyütür. Baskının doluluğu sertliğini ve dayanımını ağırlığı kadar indirir. Ahşap ve karbon life dik yönde boyuna göre 12–33 kat yumuşaktır; **Lif yönü** seçilince parça ona göre eğilir. Katmanları boyuna dik duran baskı, eğilince o katmanların arasından birden kopar; lifi enine olan tahta yarılır. Kart, önce hangisinin varacağını yazar. Hepsi yan yana: **Esnek gövdeler: cetvel, plaka, kemer, bimetal** şablonu.

Boyu çapından uzun bir **silindire** de Esnek gövde verilebilir: ekseni boyunca yuvarlak bir kiriş olarak eğilir ve burulur (çelik mil, karbon boru, alüminyum boru). Dolu bir çubuğun kesiti daire, `tube.wall` verilmiş bir borununki halkadır: I = π(r⁴dış − r⁴iç)/4 her yönde aynı, J = 2I (yuvarlak kesit çarpılmaz). Parçalar silindir, borunun parçaları halkadır. Gerilme bileşke momentten σ = M·r/I ve τ = T·r/J ile hesaplanır. Plastik moment 4·σa·(r³dış − r³iç)/3'tür ve iki yöndeki momentin bileşkesine uygulanır. Borunun varsayılan kütlesi artık halkasınındır (ve tabanı varsa onunki); önceden kütle verilmezse dolu silindir kadar ağırdı.

Doğruluğu (`FlexRodTests`), yatay tutulan çubuk ve borunun kendi ağırlığıyla:

- Ø8 mm × 400 mm çelik çubuğun ucu 0,306 mm sarkar (qL⁴/8EI: 0,308), ilk eğilme frekansı 35,36 Hz'dir (35,30).
- Ø20 × 1 mm × 600 mm alüminyum borunun ucu 0,1375 mm sarkar (0,1374), ilk eğilme frekansı 53,33 Hz'dir (52,85); kütlesi halkanın 96,7 g'ıdır.
- Çubuğun kökünde moment 0,3089 N·m (qL²/2: 0,3097), gerilme 6,145 MPa'dır (M·r/I: 6,161).
- Plastik momentinin 1,3 katı yük asılı Ø4 mm çubuk akar ve kalıcı eğik kalır.

İnce cidarlı bir borunun ovalleşmesi ve yerel burkulması aşağıda; bir kubbenin zarı (çift eğrilikli kabuk) modellenmez. Fizik ayrıntıları: [Esnek gövdeler](../fizik/08-esnek-govdeler.md).

Esnek bir gövde, dünyanın geri kalanı için tek parçadır:

- **Isı:** ısı modeli bütün kütlesini ve yüzeyini görür; aynı çubuğun esnek ve rijit hâli aynı hızda soğur.
- **Isıl genleşme:** kiriş, odanın sıcaklığından (boyutları o sıcaklıkta verilir) α·ΔT kadar uzar (300 mm alüminyum çubuk 100 K'de 0,69 mm). İki ucu statik parçalara tutuluysa uzayamaz: −E·α·ΔT basınç taşır (100 mm çelik çubuk 50 K'de −118 MPa) ve bu, akma denetimine girer. Basınç Euler burkulma yüküne varınca kiriş burkulur (olay); gerilme burkulma gerilmesinde kalır. Ötesinde, kritik şekil değiştirmenin üstünde kazandığı boy ilk modu boyunca bir yaya gider (eğildiği yana, düz bir şeritte aşağı), yay çizilir ve eğilmesi gerilmeye eklenir; soğuyunca düzelir. Plaka iki yönde genleşir, ankastre kenarı da enine onunla büyür; iki ucundan tutuluysa o yönde −E·α·ΔT taşır (burkulması modellenmez).
- **Bimetal:** kartta **Bimetal: ikinci katman** seçilirse şeridin ince yüzüne ikinci bir malzeme konur (**İkinci katmanın kalınlık payı** varsayılan yarı). Isınınca az genleşen katmanına doğru kıvrılır (Timoshenko'nun eğriliği), odanın sıcaklığında düzdür; sıcak yerleştirilirse baştan kıvrıktır, tutuluysa ucu dayandığı yere bastırır. Yarısı Invar yarısı pirinç 100 × 10 × 1 mm şerit 50 K ısınınca ucundan 6,9 mm kıvrılır.
- **Sabit itiş:** kütle merkezine etkir; serbest bir esnek çubuk F/m ile bütün olarak gider, iki ucu birlikte.
- **Tetik bölgesi:** her parçasını görür; kenetli bir cetvelin ucu bölgeye girince sayılır.
- **Sıcaklık:** sertliği ve akma sınırı malzemenin o sıcaklıktaki değeridir. 55 °C'deki havada PLA cetvel, camsı geçişine (60 °C) yaklaştığı için 25 °C'dekinin 1,45 katı sarkar.
- **Alt adım:** gövdenin kendi ilk titreşimine göre seçilir, en çok 0,25 ms; parçalarının sayısına ve bir şeyin değmesine bağlı değildir. Kenetli bir çelik cetvele düşen 50 g'lık blok düşer ve durur.
- **Analizler:** bir analizin doğruluk ayarı esnek gövdenin istediği alt adımı büyütemez; zaman adımı denetiminin yarım adımı onu da yarıya indirir.

**İnce cidarlı borular** (r/t ≥ 5) eğilirken kendi duvarlarıyla da davranır:

- **Ovalleşme (Brazier):** eğildikçe kesit yassılaşır, ζ = (1−ν²)·κ²·r⁴/t² kadar. Boru E·I·(1 − 3ζ/2) ile eğilir, yani doğrusal kuramdan fazla sarkar. Moment 0,987·E·r·t²/√(1−ν²)'de tepe yapar; kesit orada (ζ = 2/9) çöker.
- **Yerel burkulma:** basılan duvar σkr = γ·E·t/(r·√(3(1−ν²)))'de burkulur. γ, NASA SP-8007'nin bükülmedeki azaltma katsayısıdır: γ = 1 − 0,731·(1 − e^(−√(r/t)/16)).

Hangisi önce gelirse (ya da plastik moment) kesit orada bükülür ve olay günlüğe yazılır. Bükülmüş kesit o momentten fazlasını taşımaz; çöktükten sonraki düşüş modellenmez. Ø40 × 0,2 mm alüminyum boru Brazier sınırında (57,4 N·m) çöker. Ø66 × 0,1 mm bir içecek kutusu duvarı ise 65 MPa'da yerel burkulur (22 N·m).

**Kanat da esnek gövde olabilir** (simetrik kanat; tek dikey dümen değil): açıklığı boyunca kiriş olarak eğilir ve burulur. Her kaldırma şeridi kendi parçasının yerinde, eğilmiş ve burulmuş hâliyle havayı görür; kaldırması, sürüklemesi ve yunuslama momenti o parçayı iter. Bu yüzden kanadın eğilmesi ve burulması yerel hücum açısını değiştirir. Çalışırken kanat kendi profilinin dilimleriyle eğilmiş çizilir.

Parçaların kesiti bir yönde çok sertse (bir şeridin ya da kanadın kendi düzlemindeki eğilmesi) ve alt adım bunu çözemiyorsa, o yöndeki eğilme doğrudan dengesine gider; momenti eklemin tepki torkundan okunur.

Doğruluğu: 300 × 25 × 1 mm çelik cetvel bir ucundan tutulunca kendi ağırlığıyla 4,66 mm sarkar (kiriş teorisi 4,68), ilk eğilme frekansı 9,08 Hz'dir (teori 9,06); ucuna 20 g asılınca sehim 8,76 mm (teori 8,81). `FlexBodyTests`.

İnce ve geniş bir gövde (bir kenarı üç hücreden genişse ve kalınlığı hücrelerinin yarısından inceyse: sac, kart, panel) kiriş değil **plaka** olur ve iki yönde birden eğilir. Bir kafes kurulur: kenarlarda yarım, köşelerde çeyrek parçalar, hücreler kenarların izin verdiği kadar kareye yakın, varsayılan olarak uzun kenar boyunca 6 hücre. Komşu parçalar ortak kenarlarının ortasında bağlıdır: düzlem içi eksen etrafında eğilme, kenar etrafında burulma, düzlem içi dönmede direngen. Her hücrenin iki köşegeni yalnız düzlem içi normali etrafında eğilme yayı taşır; Poisson bağlaşımını bu yaylar sağlar. Yaylar kafesin enerjisi plakanınkiyle aynı olacak biçimde seçilir: D = E·h³/(12(1 − ν²)), D/2·[κu² + κv² + 2ν·κu·κv + 2(1 − ν)·κuv²]. Bu yüzden dar bir şerit kiriş gibi E·I ile eğilir, enine serbestçe kıvrılır; geniş bir levha D ile eğilir, kıvrılamaz. Statik bir plakanın −u kenarı kenetlidir. Kart plakanın D'sini, ν'sünü ve kare bir plakanın kenarından tutulunca ilk frekansını yazar. Çalışırken her parçanın eğrilikleri kenarlarının dönüşlerinden alınır, momentler m = D(κ + ν·κ′) ve D(1 − ν)·κuv, yüzey gerilmeleri 6·m/h², von Mises'in düzlem gerilmesi hesaplanır; sehim serbest kenarın ortasındandır. Her hücrenin gerilmesi de **Sahne → Gerilme (oynatma)** grubunda kayıtlıdır: oynatmada gerilme kipi plakayı hücre hücre boyar. Plakada plastik mafsal yoktur; akma yalnız olay olarak bildirilir.

Doğruluğu (`FlexPlateTests`): 200 × 200 × 2 mm çelik plaka bir kenarından tutulunca:

- İlk (eğilme) frekansı 42,34 Hz'dir; Leissa'nın konsol kare plakası (λ² = 3,492) 42,31 Hz verir.
- İkinci (burulma) frekansı 99,48 Hz'dir (Leissa λ² = 8,525: 103,29 Hz, −%3,7). 10 hücreyle 42,17 ve 101,35 Hz olur (−%0,3, −%1,9).
- Kendi ağırlığıyla serbest kenarın ortası 0,215 mm sarkar: geniş plakanın q·a⁴/(8D)'si (0,212) ile şeridinki (0,231) arasında.

**Eğrilik yarıçapı** (m; 0 düz, eksi işaret öbür yana) gövdeyi bir yay boyunca kurar: kiriş ince kenarına doğru eğrilir (kemer, halka parçası, kanca), plaka uzun kenarı boyunca yüzüne doğru (silindirik panel). Eğrilik gövdenin dinlenme şeklidir; gövde onun çevresinde eğilir ve dururken de eğri çizilir. 200 mm yarıçaplı çeyrek daire çelik şerit (20 × 1 mm) ayağından tutulunca kendi ağırlığıyla 2,31 mm sarkar ve 2,93 mm öne yatar; eğri kiriş kuramı 2,27 ve 2,91 mm verir. Aynı boyda düz şerit 5,63 mm sarkardı. Çift eğrilikli kabuk (kubbe) yoktur.

Maliyeti hücre sayısıyla artar; alt adımı artmaz (bu plakada 0,24 ms). Plaka, test bilgisayarında bir simülasyon milisaniyesini 6 hücreyle yaklaşık 2,3 ms'de, 10 hücreyle 7 ms'de, 16 hücreyle 23 ms'de hesaplar.

Çalışırken kart canlı okur: uç sehimi, en büyük eğilme momenti, eşdeğer (von Mises) gerilme ve yeri, akmaya göre güvenlik katsayısı. Gerilme her kesitte σ = M·c/I (iki yönde, köşede toplanır) ve burulmanın τ'su ile hesaplanır; statik gövdenin kenetli ucu ayrıca hesaplanır (cetvelin kendi ağırlığıyla kökte 20,74 MPa, teori 20,79). Gerilme malzemenin akma sınırını geçince olaylarda yazar. Kesit oradan sonra dayanım analizindeki plastiklikle lif lif akar; akma dış liflerden içe yayıldıkça momenti plastik momente (σa·b·h²/4) doğru yükselir. Gövde yük kalkınca da eğik kalır ve artık gerilmesini taşır (kalıcı şekil kartta yazar). Bir yöne sonra öbür yöne bükülen kesit, malzemesinin pekleşmesi kinematikse geri yönde daha erken akar. İnce cidarlı borularla bimetaller plastik momentte birden akmaya devam eder. Bunlar kayda da girer: oynatmada gövde kaydedildiği gibi eğik çizilir, grafiklerde **Esnek gövde** grubunda uç sehimi, moment, gerilme, güvenlik ve kalıcı şekil vardır. Kirişin her parçasının gerilmesi de (iki ucundaki kesitlerin büyüğü) **Sahne → Gerilme (oynatma)** grubunda kayıtlıdır: oynatmada gövdeyi gerilmesiyle renklendirmek içindir.

![Esnek gövdeler şablonu: ucundaki ağırlıkla eğilen çelik cetvel, burulan alüminyum plaka, çelik kemer ve bimetal şerit](../images/world-flex-bodies.png)

### Canlı menteşe

Kutu biçimli bir gövdeye **Bileşen ekle → Canlı menteşe** verince parça kendi malzemesinden ince bantlarla katlanır: kapaklı
kutu, klips, katlanan tepsi. Kartta **Bant konumları** (uzun kenar boyunca ortadan, m; birden çoksa `;` ile), **Bant
kalınlığı** (0,4 mm), **Bant uzunluğu** (1,5 mm), **Bandın hizalandığı yüz** ve **Sönüm oranı** değişir. Kart bandın
rijitliğini (E·w·t³/(12·L)) ve kaç dereceye katlanınca akıp kalıcı açı tuttuğunu, kaç derecede yırtıldığını yazar (0,4 mm'lik
bir PLA bandı 6,1°'de akar, 26°'de yırtılır; polipropilen 180° katlansa da yırtılmaz); çalışırken her bandın açısını,
uzamasını, kalıcı açısını, sayılan katlanmalarını ve yorulma hasarını gösterir. Bant yırtılınca ya da yorularak çatlayınca
olaylarda yazar. Fiziği: [Esnek gövdeler](../fizik/08-esnek-govdeler.md).

### Sabit kuvvet

Hareket edebilen bir parçaya **Bileşen ekle → Sabit kuvvet** ile ekleyin: **Kuvvet (N) X · Y · Z** her fizik adımında parçanın kütle merkezine etkir (F = m·a), **Tork (N·m) X · Y · Z** onu döndürür. Altlarındaki kutular değeri dünya eksenleri yerine parçanın kendi eksenlerinde verir; böylece bir roketin itkisi ya da bir pervanenin çekişi parça döndükçe onunla döner. Z yukarıdır. Yerçekimi, sürükleme, temaslar ve bağlantılar aynı fizikte işlemeye devam eder; sabitlenmiş bir parçaya eklenmez. Kartın kutusuyla kapatılabilir, ⋮ menüsüyle kopyalanıp başka parçaya yapıştırılabilir.

### Kısıtlar

**Bileşen ekle → Kısıtlar** altında dört tane vardır. Kartta **Kaynak** listeden ya da yanındaki damlalıkla sahneden seçilir: imlecin altındaki parça çerçevelenir, tık onu kaynak yapar, **Esc** bırakır. Parça o andaki farkı korur, kaynak taşınınca ya da döndürülünce izler, ona takılı parçalar da birlikte gelir.

- **Hedefe bak kısıtı**: parçanın **Bakan eksen**i (kamera ve mesafe sensörü +X boyunca bakar) hep kaynağa döner, yan yatmadan.
- **Konum kısıtı**: parça kaynağıyla aynı uzaklıkta kalır; **İzlenen eksenler** X, Y, Z ayrı ayrı seçilir, **Uzaklık (mm)** elle de verilir.
- **Dönüş kısıtı**: parça kaynağıyla birlikte döner; **Açı farkı (°)** aradaki açıdır.
- **Üst nesne kısıtı**: parça kaynağına takılıymış gibi onunla taşınır ve döner, sahne ağacı değişmez.

**Şimdiki yerini koru** parçanın kaynağa göre şimdiki yerini yeni fark yapar. Kısıtlar dünyayı düzenlerken tutar. Çalışırken parçaları yalnız fizik yürütür: kuvvetler, eklemler ve temaslar. Bu yüzden çalışma, kısıtların bıraktığı yerden başlar. Çalışırken de birlikte gitmesi gereken bir parçayı takın ya da hizalayın. Ölçek kısıtı yoktur, çünkü bir parçanın boyu gerçek boyudur. Kart kutusuyla kapatılır; kaynak da kopyalanırsa kopya, kaynağın kopyasını izler.

![Ateşlemeden 0,1 s sonra: 24 bar, 1275 °C, 100 N itki; yakıt yüzeyinin tamamı yanıyor](../images/world-rocket-ignite.png)

![Tepe noktasında açılan 45 cm paraşütle iniş](../images/world-rocket-chute.png)

### Sıvılar

![Su bardağı şablonu: servo cam bardağı deviriyor, su kâseye dökülüyor](../images/world-glass-pour.png)

![Dökülürken: su parçacıkları bardağın ağzından akıp kâsede toplanıyor](../images/world-glass-pour-run.gif)

**Mekanik → Sıvılar** bölümünden su dolu ya da boş bir cam bardak, veya bir su hacmi (kutu ya da silindir) eklenir. Sıvı nesnesinin kutusu ya da silindiri, dünya başlarken sıvının dolduracağı hacimdir; içinde duran katı parçaların yeri boş kalır. Denetçide sıvının türü seçilir: su, deniz suyu, etil alkol, süt, ayçiçek yağı, gliserin, bal. Her birinin gerçek yoğunluğu, viskozitesi ve yüzey gerilimi kullanılır.

- Sıvı parçacıklarla çözülür ve kabın duvarlarına gerçek basıncını uygular. Bir bardak suyun ağırlığını taşır, suya bırakılan bir parça kaldırma kuvveti görür, bal yavaş akar.
- Değen sıvılar birbirini iter: musluk bardaktaki suyu yükseltir, yağ suyun içinden çıkıp üstünde durur. Karışacak olanlar da (su ve etil alkol) itişir, ama birbirinde çözünmez.
- Cam (malzeme **CAM**), akrilik ve PET her biçimde saydam çizilir; su bardağın içinden görünür. Su, öbür sıvılar ve bu malzemeler arkalarındakini kırılma indisleriyle Snell yasasına göre büker: su 1,333, yağ 1,474, cam 1,52, akrilik 1,49, PET 1,575. Su dolu bir bardağın ardındaki kol eğri görünür, havuzun dibi olduğundan yukarıda görünür; ince bir cam duvar ise arkasını yalnız kalınlığı kadar kaydırır. Bir silindire **tube.wall** ile et kalınlığı, **tube.bottom** ile taban verilince bardak ya da kap olur.
- Canlı görüntüde sıvı başına yaklaşık 3000 parçacık kullanılır ve sıvı sakinken 3 ms'de, hızlanınca 1 ms'de bir çözülür; durgun su "uyur".
- Render her şeyi tam hesaplar (doğruluk ayarına göre 6000–30 000 parçacık, her fizik adımında) ve sıvıyı daha ince bir yüzeyle yeniden oynatır.
- Islattığı yüzeyden ısıyı sıvı alır. Durgun su için katsayı ~500 W/m²K, havada ~10; daha ağdalı bir sıvıda (μ_su/μ)^¼ kadar azdır (ayçiçek yağı ~180, bal ~50). Sıvının kendi sıcaklığı vardır: başlangıçta **temperature** değeri (varsayılan oda sıcaklığı), sonra aldığı ısıyla ısınır (suyun c_p'si 4182 J/kg·K). Tümü aynı sıcaklıktadır, karıştığı varsayılır. Serbest yüzeyinden, yani hacminin derinliğine oranından, havaya ısı verir. Suya bırakılan 80 °C'lik 20 mm çelik küp 2 s'de 4,3 K soğur, havada 0,13 K. Bloğun verdiği ısının %99,9'unu su ve bardak alır. Akmazlığı sıcaklığıyla değişir (Andrade'nin μ(T)'si, el kitabının değerlerine oturtulmuş): 40 °C'deki bal 20 °C'dekinden yaklaşık on kat ince akar, 80 °C'deki su üç kat. Yoğunluğu da sıcaklığıyla değişir: su Kell'in denklemiyle, öbürleri genleşme katsayısıyla. 80 °C'deki su 20 °C'dekinden %2,7 fazla yer kaplar; sıcak yerleştirilen sıvı hacmini o sıcaklığın yoğunluğuyla doldurur. Kaynama noktasında (su 100 °C, etil alkol 78,4 °C) sıcaklığı orada kalır. Gelen fazla ısı sıvıyı gizli ısısıyla buharlaştırır (suyun 2,257 MJ/kg'ı); kaynayan kütle yüzeyinden eksilir ve kaynamanın başladığı olay olarak yazılır. Yağ ve bal kaynamadan önce duman çıkarır ya da karamelleşir; bunlar kaynamaz.

Denklemler ve doğrulama: [Sıvılar](../fizik/07-sivilar.md).

**Buhar.** Sıvı görünür buhar verecek kadar sıcaksa üstündeki hava çözülür: buharı taşıyan hava ısındığı için yükselir, kapağın altından açık kenara akar, çevreden hava alarak genişler, soğur ve taşıyabileceğinden fazla buharı görünür sise döner. Sis seyreldikçe yeniden buharlaşır. Kaynarken buhar yüzeyin hemen üstünde saydamdır, birkaç santimetre yukarıda beyazlaşır. Daha soğuk sıvının buharı doymuş hava parselleri olarak ayrılır: etil alkolünkü havadan ağır olduğu için bardaktan taşıp aşağıda kalır. Sahne buharı ışığın içinden geçtiği bir hacim olarak çizer; güneş, parçaların gölgesi ve buharın kendi gölgesi üstüne düşer, önündeki parça onu kapatır. Çiy noktasının altındaki bir parçaya değen buhar orada yoğuşur, gizli ısısıyla parçayı ısıtır; parçadaki damlalar görünür, eğik bir yüzeyde aşağı akar ve damla damla sıvıya geri düşer. Odanın nemi de (**Ortam → Hava → Bağıl nem**) çiy noktasının altındaki parçalarda çiy olarak toplanır: soğuk bir kutu terler. **Kaplamalar → Buhar yoğunluğu** görünmeyen buharı türüne göre renkli gösterir (açıklaması sahnenin sol üstünde); render penceresinde de aynı kutu vardır. Denemek için: **Buhar: kaynayan su ve soğuk kapak** şablonu. Fizik ayrıntıları: [Sıvılar](../fizik/07-sivilar.md).

![Buhar şablonu: kızgın taşın kaynattığı suyun buharı kapağın kenarlarından çıkıyor, sise dönerek yükseliyor](../images/world-vapour.png)

![Buhar yoğunluğu kaplaması: görünmeyen su buharı, sol üstte en yoğun yerin değeriyle](../images/world-vapour-density.png)

![Soğuk kapakta yoğuşan buhar damla damla bardağa geri düşüyor](../images/world-vapour-drips.gif)

![Render penceresi: zaman çizelgesinde suyun kütlesi azalırken buharlaşan kütle artıyor; havadaki buhar, sis ve yoğuşan kütle de kendi şeritlerinde](../images/world-render-steam.png)

### 3D modeller

**Dışarıdan model → 3D model ya da robot içe aktar (STL, OBJ, PLY, DAE, STEP, IGES, URDF)…** ile kendi modelinizi ekleyin. Kütle, ağırlık merkezi ve eylemsizlik malzemeden hesaplanır. Parça sayfasında yaptığınız bir parçayı sağ tık menüsündeki **Test dünyasına tek gövde olarak koy** ile buraya getirebilirsiniz. Robotun parçaları ise **Montaja gönder** ile robotun montajına gider ([5. Parça](05-modelle.md), [6. Montaj](06-montaj.md)).


### Robot tanımları (URDF ve xacro)

ROS'ta yazılmış bir robotu (`.urdf` ya da `.xacro`) aynı düğmeyle ya da **Dosya → Aç** ile getirin; Aç onu kendi dünyasında açar. Gövdesi olan her bağlantı bir parça olur, sıfır duruşunda yerine konur; şekli görsel ağlarından (STL, OBJ, PLY, COLLADA `.dae`, STEP), okunamazsa çarpışma ağlarından gelir, renkleri URDF'nin malzemelerinden. COLLADA ağı kendi biriminde okunur, sahnesindeki düğümlerin dönüşümleriyle yerleşir ve malzemelerinin rengini alır (dosyanın yukarı ekseni, RViz ve Gazebo'daki gibi uygulanmaz). xacro'nun `load_yaml`'ı da çalışır: YAML dosyasındaki eşlemeler `cfg['joint_limits']['shoulder']` ya da `cfg.joint_limits.shoulder` ile okunur, `!degrees` radyana çevrilir. Gövdesi olmayan çerçeveler (`tool0` gibi) üst bağlantıya katılır. Döner ve sürekli eklemler menteşe, kayar eklemler kızak olur; sınırları gelir. Her hareketli eklemin bir **motoru** vardır (URDF `<ros2_control>` ya da `<transmission>` ile motorlu eklemlerini sayıyorsa yalnız onların; ötekiler, örneğin sarhoş tekerleğin dönen ekseni, serbest döner. Sayılan eklemin `command_interface`'i `velocity` ise hız, `position` ise konum alır. `<mimic>` eklemi, örneğin tutucunun ikinci parmağı, kendi hedefi olmadan izlediği eklemi `multiplier` ve `offset` ile izler; denetçide hedef yerine izlediği eklem görünür): URDF'nin `effort` değeri tork sınırı, `velocity` değeri en yüksek hız olur. Döner ve kayar eklemler konum tutar (başta 0), sürekli eklemler hız alır (başta durur). Böylece kol yerçekimine karşı duruşunu korur. Parçayı seçip denetçinin **Mekanik bağlantılar** bölümündeki **Motor hedefi** alanını değiştirin; çalışırken eklem hemen o açıya döner. Robotun bağlantıları, bu biçimin yazıldığı benzetimcilerin okuduğu gibi, birbirine çarpmaz; tanım istemedikçe (`<selfCollide>true</selfCollide>` içeren bir `<gazebo>` öğesi). Zemin ve öteki bütün nesneler onlara çarpar. Anahtarı ilk parçanın **Fizik** bölümündeki **Montaj kendine çarpmasın**dır.

Kök bağlantı ROS'taki `world` ise ona sabit bağlanan parça tabana vidalanır. Gövdesiz başka bir kök (gezgin robotlardaki `base_footprint`) robotun bir çerçevesidir; altındaki parça o çerçeveyi taşır. Yoksa kol sabit, tekerlekleri olan bir robot (adında *wheel* geçen sürekli eklemler) serbest durur. `package://paket/…` ağları URDF'nin klasöründen yukarı doğru ve yanındaki depolarda paketin klasörü (adı ya da `package.xml`'deki adı) aranarak bulunur. xacro, biçiminin dediği gibi açılır: özellikler ve kapsamları, varsayılan ve blok parametreli makrolar, `ns` ile `include`, `if`/`unless`, `load_yaml`, `arg` ve `$(find …)`; `${…}` içindeki, listeleri, sözlükleri, `a if b else c` yazımı, metin biçimleme ve matematik işlevleriyle bir Python ifadesi olarak okunur. Varsayılanı olmayan bir bağımsız değişken API'den verilir (`add_urdf`, `args`). Gazebo için yazılmış algılayıcılar (`<gazebo reference="bağlantı"><sensor …>`) hızları, bağlantı üzerindeki konumları, çözünürlükleri, menzilleri, gürültüleri ve eklentilerinin konu adlarıyla (`~/out:=scan`, `<topicName>`, `<topic>`) parçaya eklenir: tek ya da çok katmanlı lazer tarayıcılar, IMU'lar, mercekleriyle kameralar, derinlik kameraları, ultrasonik ve kızılötesi uzaklık algılayıcıları ve temas algılayıcıları. Bunlar koşunun kendi algılayıcılarıdır: API ve Python onları adlarıyla okur, ROS bağlantısı yayımlar. Robotun kamerası robotun geri kalanını görür; içinde durduğu kutu ve yakın kesme uzaklığından yakındakiler görüntüsünde yoktur. Okunamayan her şey içe aktarmanın sonunda listelenir.

Bir bağlantı, `<inertial>` öğesinde ne yazıyorsa odur: kütlesi, kütle merkezi ve çarpım terimleriyle birlikte eylemsizliği oradan alınır. Bu öğesi olmayan bağlantınınki şeklinden ve malzemesinden hesaplanır. Gövdesiz bir çerçevedeki kütle, sabitlendiği parçaya eklenir; hiçbir cismin olamayacağı bir eylemsizlik şekilden hesaplanır ve listede belirtilir. Eklemin sönümü ve sürtünmesi `<dynamics>` öğesinden gelir.

Dünyadaki bir robot API'den (`world.export_urdf`), Python'dan (`sim.export_urdf("robot.urdf")`) ya da `python/examples/export_urdf.py` ile robot tanımı olarak yazılır: birbirine bağlı parçalar, `meshes/` klasöründe STL olarak şekilleri, kütleleri, eylemsizlikleri, eklemleri, motorları ve algılayıcıları. Bir tanımın tutamayacağı şeyler, örneğin çevrimi kapatan bir eklem, yanıtta sayılır.

### ROS 2 bağlantısı (rosbridge)

Dünya, ROS 2 tarafında çalışan `rosbridge_server`'a bağlanabilir (ROS 2'de: `ros2 launch rosbridge_server rosbridge_websocket_launch.xml`, WSL ya da başka bir bilgisayar olabilir). Ekle panelinin **Ortam** sekmesinde **ROS 2 (rosbridge)** bölümüne adresi yazın (öntanımlı `ws://localhost:9090`) ve **ROS 2'ye bağlan**'a basın. Dünya çalışırken:

| Konu | Yön | Tür | İçerik |
| --- | --- | --- | --- |
| `/clock` | yayın | `rosgraph_msgs/msg/Clock` | Simülasyonun saati, 100 Hz (`use_sim_time` ile çalışan düğümler için). |
| `/joint_states` | yayın | `sensor_msgs/msg/JointState` | Her menteşe ve kızağın konumu (rad / m) ve hızı, URDF'deki adıyla, 50 Hz. |
| `/joint_command` | dinleme | `sensor_msgs/msg/JointState` | Adı geçen eklemlerin motor hedefi: konum (rad / m) ya da sürekli eklemlerde hız (rad/s). |
| `/joint_trajectory` | dinleme | `trajectory_msgs/msg/JointTrajectory` | Konum motorlu eklemler noktalardan zamanında geçer (ros2_control'ün yörünge denetleyicisinin konusu gibi): iki nokta arası konum ve hızlardan kübik, hız yoksa doğrusal; son noktada durur. Motorlar kendi tork ve hız sınırlarıyla izler. Yeni yörünge ya da `/joint_command` çalışanın yerini alır. İzlenemeyecek bir noktası olan yörünge (konumu verilmemiş eklem, NaN, ileri gitmeyen süre) bütünüyle reddedilir. |
| `/joint_trajectory_controller/follow_joint_trajectory` | eylem sunucusu | `control_msgs/action/FollowJointTrajectory` | MoveIt'in denetleyicisi: hedefin yörüngesi `/joint_trajectory` gibi yürür, saniyede on geri bildirim (istenen, gerçek, fark) gider. Sonunda hedefin konum toleransı verdiği eklemler içindeyse başarılı; zaman toleransı içinde (verilmezse 1 s) varamazsa GOAL_TOLERANCE_VIOLATED ile iptal edilir. Dünyada olmayan eklem INVALID_JOINTS döndürür; yeni hedef eskisini keser; iptal eklemleri olduğu yerde tutar. Rosbridge'in eylem desteği (ROS 2 Jazzy ve sonrası) gerekir. MoveIt'in `moveit_controllers.yaml` dosyasında `joint_trajectory_controller`, `action_ns: follow_joint_trajectory` olarak tanıtılır. |
| `/odom` | yayın | `nav_msgs/msg/Odometry` | Yerde serbest duran robotun kök çerçevesinin (`base_footprint`) başladığı yere göre konumu ve kendi çerçevesindeki hızı, 50 Hz. Simülasyonun gerçeğidir (tekerlek kayması içinde yok). |
| `/tf` | yayın | `tf2_msgs/msg/TFMessage` | `odom` → kök çerçeve. Üstündeki bağlantıları `robot_state_publisher` URDF ve `/joint_states` ile yayımlar. |
| `/cmd_vel` | dinleme | `geometry_msgs/msg/Twist` | İleri hız (`linear.x`, m/s) ve dönüş hızı (`angular.z`, rad/s); diferansiyel sürüş gibi sürüş tekerleklerinin hızına çevrilir. 0,5 s yeni komut gelmezse tekerlekler durur. |
| `/scan` | yayın | `sensor_msgs/msg/LaserScan` | URDF'nin bildirdiği lazer tarayıcı: ışınları bu dünyaya kendi hızında atılır (kendi robotunu görmez), gürültüsü bildirildiği gibi; dönüşü olmayan ışın `range_max`'ın ötesindedir. Çok katmanlı olan, eklentisi istiyorsa bütün katmanlarını `sensor_msgs/msg/PointCloud2` olarak, yoksa ufka en yakın katmanı yayımlar. |
| `/imu` | yayın | `sensor_msgs/msg/Imu` | URDF'nin bildirdiği IMU: taşındığı parçanın hareketinden yön, açısal hız ve özgül kuvvet (duran robotta yukarı doğru 9,81 m/s²), bildirilen gürültüyle. |
| `/<kamera>/image_raw`, `/camera_info` | yayın | `sensor_msgs/msg/Image`, `CameraInfo` | URDF'nin bildirdiği kamera, eklentisinin verdiği konularda (rgb8): çözünürlüğü, görüş açısı, mercek bozulması ve gürültüsüyle. Derinlik kamerasının görüntüsü metredir (32FC1), noktaları `sensor_msgs/msg/PointCloud2` olarak gider. |
| `/<algılayıcı>` | yayın | `sensor_msgs/msg/Range`, `gazebo_msgs/msg/ContactsState` | Uzaklık algılayıcısının en yakın yankısı (yoksa `max_range`'in ötesinde) ve temas algılayıcısının parçasına bastıranlar: nerede, hangi yönde, ne kadar. |
| `/robotwin/<parça>/scan` | yayın | `sensor_msgs/msg/LaserScan` | Dünyadaki LiDAR parçası (RPLIDAR, LD06, 16 kanallı): kendi tarama düzeni ve gürültüsüyle ölçtüğü tur, saat yönünün tersine eşit aralıklı; çok kanallıda ufka en yakın kanal. `<parça>` parçanın adı (`Ön LiDAR` → `on_lidar`), çerçeve de odur. |
| `/robotwin/<parça>/imu` | yayın | `sensor_msgs/msg/Imu` | Dünyadaki IMU (MPU-6050 …): sapması ve gürültüsüyle ölçtüğü ivme ve açısal hız. |
| `/robotwin/<parça>/image_raw` | yayın | `sensor_msgs/msg/Image` | Dünyadaki kamera: pozlaması ve gürültüsüyle işlenmiş her yeni kare (bgra8). |
| `/robotwin/<parça>/fix`, `/magnetic_field`, `/pressure` | yayın | `sensor_msgs/msg/NavSatFix`, `MagneticField`, `FluidPressure` | GPS konumu (HDOP'tan kovaryans), pusulanın ölçtüğü alan (tesla) ve BMP280, MS5611 ya da MS5837'nin ölçtüğü basınç (Pa). ADXL375 `/imu` yayınlar; ölçmediklerinin ilk kovaryansı −1'dir. Beslemesi olmayan algılayıcı yayın yapmaz. |

Sürüş tekerlekleri, tabana takılı, hız motorlu ve ekseni robotun yanına bakan eklemlerdir; tekerlek izi ve yarıçapı robotun kendi şekillerinden ölçülür (ros2_control'ün diferansiyel sürüş denetleyicisine elle yazılan değerler). İkinci bir robotun konuları ve çerçeveleri `/robot2` altına gider. Robotun kameraları bilgisayarın zamanının en çok dörtte birini alır: sırası gelmeyen görüntü atlanır, simülasyon onun için yavaşlamaz. Ağ görüntülerden yavaşsa bekleyenlerin en eskisi atılır (bir konunun en çok 8 MB'ı bekler). Değeri NaN ya da sonsuz olan komut izlenmez. Bölümde gönderilen ve gelen mesaj sayısı, ROS'un gördüğü eklemler, gezginin tekerlekleri, izi ve yarıçapı, son `/cmd_vel` komutu ve komutlardaki bilinmeyen adlar görünür. Bağlantı dünya durunca da açık kalır; bir sonraki çalıştırmada kendiliğinden kullanılır.
**MoveIt ve Nav2 ile:** dünyanın kolu ve gezgini ROS 2'nin kendi araçlarıyla sürülür. MoveIt'in `move_group`'u (OMPL, KDL, basit denetleyici yöneticisi) kolun URDF'iyle ve `joint_trajectory_controller` adıyla planladığı yörüngeyi yukarıdaki eylem sunucusuna gönderir; Nav2'nin `navigation_launch.py`'si (planlayıcı, denetleyici, davranışlar, BT gezgini, hız yumuşatıcı, çarpışma gözetimi) `/odom`, `/tf` ve `/scan`'den gezgini `/cmd_vel` ile hedefe götürür; haritasız çalışmada bütün çerçeveler `odom`, maliyet haritaları gezginin çevresinde kayan pencerelerdir. İkisi de dünyanın `/clock`'uyla (`use_sim_time`) çalışır. Örnek kurulum `tools/ros/moveit_demo.py` ve `tools/ros/nav2_demo.py`'dir. Doğrulama (`RealRosTests`, CI'nin moveit ve nav2 işleri, ROS 2 Jazzy): MoveIt dört eklemli kola 17 noktalı bir yörünge planlar ve yürütür, eklemler hedefin 0,03 rad içinde durur; Nav2 gezgini 1,3 m ötedeki hedefe sürer (SUCCEEDED, hedefin 0,35 m içinde).

### Robot kolda yol denetimi

**Mekanik → Robot hücresi**ndeki kontrolörlü kol her hareketi başlamadan önce yolun tamamında dener: hareket, hiçbir eksen örnekler arasında 1°'den (kayar eksen 2 mm'den) fazla dönmeyecek sıklıkta örneklenir; her örnekte bağlantıların kutuları, flanştaki tutucu ve taşıdığı parça dünyadaki öteki katı cisimlere, zemine ve kolun iki eklem ötedeki kendi bağlantılarına karşı sınanır. Hareketin başında zaten süren temaslar (alınacak kutunun konveyöre değmesi gibi) sayılmaz. **Yolda çarpışma denetimi** ayarı *uyar* ise (öntanımlı) çarpışacak hareket **Olaylar**'a neyin neye, hareketin kaçıncı saniyesinde çarpacağıyla yazılır ve kol yine gider (fizik çarpışmayı gerçekten yaşatır); *durdur* ise kol hareket etmeden arızaya geçer; *kapalı* denetimi kaldırır. Engellerin o anki yerleri kullanılır: konveyörde ilerleyen bir kutunun ileride nerede olacağı hesaba katılmaz.

Hücre panelindeki **Sapma** satırı, kolun ucunun tuttuğu ağırlık altında ne kadar indiğini verir: her eksenin redüktörü yük altında burulur (endüstriyel redüktörde anma torkunun N·m'si başına ~350 N·m/rad, hobi servosunun konum döngüsünde ~6), eklemlerin bu küçük açıları Jacobian ile uca taşınır. **yükten** kısmı, alınan parçanın eklediğidir: yüksüz öğretilen bir nokta, kutu alındığında bu kadar aşağıda kalır. 6 eksenli endüstriyel kol uzanmışken 5 kg ile birkaç onda bir milimetre, servo kol 150 g ile milimetreler.

### Fotoelektrik sensör ve sınır anahtarı

**Mekanik → Robot hücresi** altında. **Fotoelektrik sensör**ün merceği parçanın +X yönüne bakar. *Difüz* kipte cisimden yansıyan ışığı görür: menzil beyaz kart (%90 yansıtma) içindir; yansıyan ışık uzaklığın karesiyle azaldığından koyu cisimde kısalır (kauçuk, %8: 300 mm'lik sensörde yaklaşık 90 mm). *Reflektörlü* ve *karşılıklı* kipte ışın menzil uzaklığındaki reflektöre ya da alıcıya gider, rengi ne olursa olsun araya giren her cisim keser. **Çıkış açık** ayarı OUT'un cisim varken mi yokken mi yüksek olacağını seçer; çıkış **tepki süresi** kadar gecikir. Dünya çalışırken ışın sahnede çizilir.

**Sınır anahtarı**nın makaralı kolu +X yönüne uzanır. Bir cisim makarayı **ön strok**tan fazla bastırınca C–NO kapanır, C–NC açılır; yarım milimetre geri gelince bırakır. Kontaklar devrede gerçek anahtardır: bir PLC girişine, Modbus modülüne, röleye ya da doğrudan motorun devresine bağlanır.

### Üretim hattı

**Üretim hattı** şablonu fabrika hücresini istasyonlu bir hatta büyütür. 2,8 m'lik konveyör her 5 s'de bir kutuyu
ayıklama istasyonundan geçirir: kapının 35 cm önündeki fotosel PLC'ye kutunun geldiğini söyler, PLC 1,25 s sonra
140 × 60 mm itme plakalı Ø32 × 300 mm silindiri sürer ve her ikinci kutuyu bantın yan kılavuzlarındaki açıklıktan ret
kasasına iter. Diğer kutular sona varır, robot onları palete dizer. Acil durdurma ve bakım kapısının anahtarı emniyet
rölesinden geçer: rölenin ilk emniyet kontağı ışık perdesinin OSSD'sini robotun SAFE girişine taşır, ikincisi PLC'ye hattın
çalışabileceğini söyler; bant ve itici de durur. Başta operatörün reseti (0,2 s basılan Reset butonu) röleyi kapatır. Acil
durdurmaya tıklayın ya da kapının dilini uzaklaştırın: robot kontrollü durur, bant durur; durdurmayı bırakınca ya da dili
yerine koyunca Reset'e basılana dek hiçbir şey başlamaz. Her konveyöre böyle bir açıklık verilebilir: **Kılavuzdaki
açıklık** (bant boyunca, ortadan) ve **genişliği**; her silindire **itme plakası** (genişlik × yükseklik, mm).

### Acil durdurma, emniyet rölesi ve koruma kapısı

**Mekanik → Robot hücresi** altında (*Güvenlik*). **Acil durdurma** kilitlenen kırmızı bir mantar butondur, iki NC kontağı vardır
(11–12, 21–22): dünyada tıklamak (ya da denetçideki **Kapat/Aç**, API'de `switch.set`) ona basar, iki kontak da açılır ve
çevirerek bırakılana dek açık kalır. **Koruma kapısı anahtarı** kapının dili başındayken iki kanalını kapalı tutar (başı +X'e
bakar; 12 mm içindeki bir cisim dil sayılır, 8 mm girince kapanır), kapı açılınca onları zorla açar. **Emniyet rölesi**
(A1/A2'de 24 V) ikisini izler: S11–S12 ve S21–S22 iki kanalı, S33–S34 denetimli resetidir. Emniyet kontakları 13–14 ve 23–24
yalnız iki kanal kapalıyken reset butonu *bırakılınca* kapanır; takılı ya da köprülenmiş bir buton makineyi yeniden başlatmaz.
Bir kanal açılınca 20 ms içinde açılırlar ve bir sonraki resete dek açık kalırlar. İki kanal 0,5 s'den uzun ayrı kalırsa
(bir kontak kaynamış) röle kilitlenir, ikisi de açılınca sıfırlanır. 31–32 PLC için yardımcı NC kontaktır; 13–14'ü bir
kontaktörün bobinine ya da robotun SAFE girişine bağlayın.

### PLC (Yapısal Metin)

**Mekanik → Robot hücresi → PLC** sekiz sayısal girişi (I0–I7 → `%IX0.0`–`%IX0.7`) ve sekiz çıkışı (Q0–Q7 ← `%QX0.0`–`%QX0.7`) olan, IEC 61131-3 Yapısal Metin (ST) çalıştıran bir PLC'dir. Her **çevrim süresinde** girişleri okur (G/Ç geriliminin yarısının üstü 1), programı bir kez çalıştırır ve çıkışları yazar. Denetçideki düzenleyicide program yazılırken denetlenir; hata satırıyla birlikte gösterilir. **Kaydet ve PLC'ye yükle** dünya çalışırken programı PLC'ye de yükler (soğuk başlar). Panelde RUN/STOP, tarama sayısı, giriş ve çıkış bitleri ve değişkenler canlı görünür; PLC'nin lambası RUN'da yeşil, STOP'ta kırmızıdır.

**Çalışma alanı…** (Yapısal Metin ve merdiven PLC'lerinde) programı kendi penceresinde açar: solda proje ağacı (program, değişkenler, programın tanımladığı fonksiyon blokları ve fonksiyonlar; birine tıklayınca satırına gidilir) ve blok kütüphanesi (zamanlayıcılar, sayıcılar, kenarlar, tutucular, Modbus, fonksiyonlar; tıklayınca çağrısı imlecin yerine yazılır), ortada **Program**, **Değişkenler** ve **İzleme** sekmeleri, altta konsol. **Değişkenler** `VAR` bloklarını tablo olarak gösterir: bölüm, ad, adres (`%IX0.0`, `%QX0.0`, `%MW0`), tür, ilk değer, açıklama ve dünya çalışırken canlı değer; tabloda yapılan her değişiklik program metnine yazılır, tablonun tutamadığı satırlar (aynı satırda birden çok ad, `TYPE` blokları) olduğu gibi kalır. **İzle** kutusu işaretli değişkenler (en çok dört) **İzleme** sekmesinde son saniyeleriyle çizilir. Konsol denetimin iletilerini gösterir; bir hataya tıklayınca satırına gidilir. Başlıkta RUN/STOP, tarama sayısı ve çevrim süresi canlı yazar; **Kaydet ve PLC'ye yükle** (Ctrl+S) programı kaydeder, dünya çalışıyorsa PLC'ye de yükler. Merdiven PLC'sinde **Program** sekmesi merdiven düzenleyicisidir (canlı kontaklar ve bobinlerle), değişken tablosu bildirimleri düzenler (**Metin olarak** düğmesiyle `VAR` blokları metin olarak da), kütüphanedeki TON, TOF, TP, CTU ve kenar blokları seçili hücreye konur.

![PLC çalışma alanı](../images/plc-workspace.png)

Desteklenenler: `VAR … END_VAR` (`AT` adresleriyle: bit `%IX0.0`, `%QX0.0`, `%MX4.7`, bayt `%MB3`, sözcük `%MW2`, iki sözcük `%MD1` (`%MW2` ile `%MW3`, düşük olan önce), dört sözcük `%ML0`; bir `%MW`'ye bağlanan REAL ya da DINT sonraki sözcüğü de alır, bir adresin iki adı tek yerdir), BOOL, tamsayılar SINT, INT, DINT, LINT ve işaretsizleri USINT, UINT, UDINT, ULINT, BYTE, WORD, DWORD, LWORD, REAL, LREAL, TIME (`T#1s500ms`), STRING, 16#FF, 2#1010 ya da türüyle `WORD#16#FF` yazılan sayılar; TON, TOF, TP, R_TRIG, F_TRIG, CTU, CTD, CTUD, SR, RS blokları; Modbus istemcisi MB_READ ve MB_WRITE (aşağıda); `IF … ELSIF … ELSE`, `CASE … OF` (istasyonun adımları), `FOR`, `WHILE`, `REPEAT`, `EXIT`; aşağıdaki işlevler. Derlenmeyen program ya da çalışırken hata (sıfıra bölme, bitmeyen döngü) PLC'yi STOP'a alır ve çıkışları düşürür; **Yeniden başlat** RUN'a döndürür. Yeni PLC; lamba, flaşör ve bir itici istasyonu (parça gelince silindiri ileri sür, ileride geri çek, geride say) içeren örnek programla gelir. **Modbus TCP sunucusu** açılırsa (öntanımlı port 5021) SCADA ya da HMI PLC'ye bağlanır: tutma yazmaçları `%MW0`–`%MW255` (yazılabilir; program bir sonraki taramada görür), ayrık girişler `%IX`, bobinler `%QX`.

**İşlevler.** ABS, SQRT, LN, LOG, EXP, EXPT, SIN, COS, TAN, ASIN, ACOS, ATAN, ATAN2, TRUNC; MIN, MAX, LIMIT, SEL, MUX, MOVE; SHL, SHR, ROL, ROR; işlemlerin işlev biçimleri ADD, SUB, MUL, DIV ve GT, GE, EQ, LE, LT, NE; iki tür arasındaki dönüşümler (`INT_TO_REAL`, `TO_INT`); metin için LEN, LEFT, RIGHT, MID, CONCAT, INSERT, DELETE, REPLACE, FIND. Girişler sırayla ya da adla verilir: `LIMIT(MN := 0, IN := x, MX := 100)`. Programın kendi tanımladığı işlev önce gelir: kendi `DEG_TO_RAD`'ınız sizindir.

**Sayılar.** Program bir PLC'nin yazmaçları gibi hesaplar. İki tamsayı 32 bitte hesaplanır (biri LINT ise 64 bitte, genişi işaretsizse işaretsiz) ve sonuç yazıldığı değişkenin genişliğine kesilir; iki UDINT'in `simdi - son` farkı sayaç başa döndükten sonra da doğrudur. NOT ve kaydırmalar işledikleri sayının genişliğini korur. REAL tek duyarlıktır, yaklaşık yedi basamak: büyük bir toplama eklenen küçük bir adım gerçek PLC'deki gibi yitebilir; LREAL çift duyarlıktır. LINT, ULINT ve LWORD 2^53'e kadar tam doğrudur.

Doğrulama (`RandomStProgramsTests`, `StNumbersTests`): 3000 rastgele program, türlerinin ikinci bir hesabıyla değişken değişken aynı sonucu verir.

**Modbus istemcisi.** PLC, dünyadaki başka Modbus cihazlarını (uzak G/Ç modülleri, Modbus'ı açık başka PLC'ler) tesis ağı üzerinden birim kimliğiyle okur ve yazar:

- `MB_READ`: `REQ`'in yükselen kenarında `UNIT` adresli cihazdan `FC` 1 (bobin), 2 (ayrık giriş), 3 (tutma yazmacı) ya da 4 (giriş yazmacı) ile `ADDR`'deki değeri ister;
- `MB_WRITE`: `FC` 5 (bobin) ya da 6 (tutma yazmacı) ile `VALUE`'yu yazar;
- yanıt gelene kadar `BUSY` (tesis ağının gidiş-dönüşü 5 ms), sonra bir tarama boyunca `DONE` (okumada değer `VALUE`'da);
- hata olursa `ERROR` ve `STATUS`: cihazın istisna kodu (1 işlev, 2 adres, 3 değer) ya da 200 ms'de yanıt gelmezse 11 (cihaz yok ya da ağ kopuk).

```
Oku(REQ := TRUE, UNIT := 2, FC := 3, ADDR := 1);
IF Oku.DONE THEN Seviye := Oku.VALUE; END_IF
```

**OPC UA istemcisi.** `UA_READ` ve `UA_WRITE`: PLC bir OPC UA istemcisi olur. `REQ`'in yükselen kenarında `URL`'deki sunucuda (`'opc.tcp://192.168.0.10:4840'`) `NODE` değişkenini (`'ns=1;s=Hat1.HIZ'`, `'ns=2;i=1001'`, GUID için `g=…`, base64 baytlar için `b=…`) okur ya da yazar. `UA_READ` sayıyı `VALUE`'ya, metni `TEXT`'e verir; `UA_WRITE` `VALUE`'yu ya da metin düğümüne `TEXT`'i düğümün kendi türüne çevirip yazar. İstek ağdayken `BUSY`, sonra bir tarama `DONE` ya da `ERROR` ve `STATUS` (OPC UA durum kodunun üst sözcüğü: 32820 = 0x8034 düğüm yok, 0x803B yazılamaz, 32773 = 0x8005 bağlantı yok, 32775 = 0x8007 okunamayan yanıt). Tarama isteği beklemez; bağlantı istekler arasında açık kalır; sunucu onu kapatmış ya da yeniden başlamışsa yeniden kurulur. Güvenli bir sunucu için `SECURITY := 'SIGNANDENCRYPT'` (ya da `'SIGN'`), kullanıcıyla `USER` ve `PASSWORD` verin (Basic256Sha256). PLC'nin kendi sertifikası ilk kullanımda yapılır. Tanımadığı bir sunucuyu reddeder (`STATUS` 0x801A); sunucunun sertifikası `%LOCALAPPDATA%\RobotWinStudio\pki\rejected` klasörüne düşer, `trusted` klasörüne taşıyınca bağlanır. Yanlış parolada `STATUS` 0x801F olur.

**OPC UA sunucusu.** PLC'nin **OPC UA sunucusu** açılırsa (öntanımlı port 4840) dünya çalışırken bir OPC UA sunucusu olur: UaExpert, bir SCADA ya da HMI `opc.tcp://127.0.0.1:4840` adresine bağlanır. **Objects** altında PLC'nin adıyla bir nesne, içinde programın her değişkeni (`ns=1;s=<PLC>.<DEĞİŞKEN>`, dizilerin elemanları `A[3]`) ve RUN durumu vardır. Türler IEC türünden gelir: BOOL → Boolean, INT → Int16, DINT → Int32, UINT/WORD → UInt16, REAL → Float, LREAL ve TIME (ms) → Double. Girişler (%IX) yalnız okunur; diğerlerine yazılan değeri program bir sonraki taramada görür. Gezinme (Browse), okuma, yazma ve abonelik (değer değişince bildirim, değişmezse canlı tutma) desteklenir. Aynı port ve adresteki PLC'ler aynı sunucuda ayrı nesnelerdir. En çok 100 istemciye hizmet verir; bir oturum yalnız açıldığı ya da son etkinleştirildiği bağlantıda yanıt alır ve istemcinin istediği sürede (10 s ile bir saat arası) istek gelmezse kapanır.

**OPC UA güvenliği.** OPC UA sunucusu açıkken PLC'nin ayarlarında üç seçenek daha görünür:

- **OPC UA güvenliği:** `yok` (güvenliksiz, öntanımlı), `imza` (Basic256Sha256 imzalı ya da imzalı ve şifreli) ya da `imza ve şifre` (yalnız şifreli). Güvenlik açıkken güvenliksiz oturum açılamaz, yalnız uç noktalar sorulabilir. Sunucunun sertifikası ilk açılışta yapılır ve saklanır (`%LOCALAPPDATA%\RobotWinStudio\pki\own`); UaExpert gibi istemciler ona bir kez güvenir.
- **OPC UA kullanıcıları:** `operatör:parola, izleyici:parola:okur` biçiminde. `:okur` ile biten kullanıcı okur ama yazamaz. Kullanıcı tanımlıysa anonim giriş kapanır. Parola ağa her zaman sunucunun sertifikasıyla şifrelenmiş gider.
- **Kabul edilen istemciler:** `güvenilenler` yalnız `pki\trusted` klasöründeki sertifikaları kabul eder. Tanınmayan bir istemci reddedilir; sertifikası `pki\rejected` klasörüne düşer ve olay günlüğü nereye taşınacağını yazar. `hepsi` her istemciyi kabul eder (kapalı bir deneme ağı için).

Dinlenen adres `0.0.0.0` iken güvenlik ve kullanıcı yoksa olay günlüğü uyarır: ağdaki herkes PLC'yi okuyup yazabilir.

**Başka yerden gelen dosyadaki kod.** İnternetten indirilmiş (Windows'un işaretlediği) bir proje ya da dünya kod taşıyorsa bu kod uygulamanın yetkilerini almaz. Dünyanın C# betikleri, tanımladıkları kuvvet alanları ve rüzgâr kaynaklarıyla birlikte, ve FMU parçaları kendi süreçlerinde çalışır: en çok 1 GB bellek, dosyalarınıza yazamaz, 5 saniyeyi aşan çağrıda durdurulur. Betiğin kendi devre parçaları eklenmez, çünkü devre çözücüsünde çalışırlardı. O süreç kurulamıyorsa simülasyon başlamadan önce dosyanın kaynağına güvenip güvenmediğiniz sorulur. **Güven ve çalıştır** dosyanın işaretini kaldırır, bir daha sorulmaz. ESP32 kodu korumalı alanda, Arduino kodu emülatörde çalıştığı için onlar sorulmaz; korumalı alan kurulamazsa böyle bir dosyanın ESP32 kodu hiç çalışmaz.

**Kendi blokları, fonksiyonlar ve diziler.** Program kendi `FUNCTION_BLOCK`'larını ve `FUNCTION`'larını tanımlayabilir (programdan önce ya da sonra):

- `FUNCTION_BLOCK`'un `VAR_INPUT`, `VAR_OUTPUT` ve `VAR` değişkenleri her örnekte ayrıdır ve taramalar arasında korunur; içinde TON gibi blokları ve başka kendi bloklarını kullanabilir. Örnek, standart bloklar gibi çağrılır: `D1(IN := Dugme, Q => Lamba);`, çıkışı `D1.Q`.
- `FUNCTION` durum tutmaz (değişkenleri her çağrıda baştan başlar); sonucu kendi adına atanır. Adlı (`Olcek(Ham := x, Ust := 10.0)`) ya da `VAR_INPUT` sırasıyla (`Olcek(x, 0.0, 10.0)`) çağrılır; verilmeyen giriş başlangıç değerini alır. Kendini çağıramaz.
- Diziler: `ARRAY[1..8] OF INT := [3, 1, 4]`, zamanlayıcı ve blok dizileri de (`Gecikme : ARRAY[0..3] OF TON;` → `Gecikme[i](IN := …);`, `Gecikme[i].Q`). Dizinin dışındaki bir indis PLC'yi STOP'a alır. Panelde ve HMI'da elemanlar `A[3]` adıyla görünür.
- Blok ve fonksiyonların içinde doğrudan adres (`%IX0.0`) ya da `AT` kullanılmaz: girişler programda okunup bloğa verilir.
- Türler `TYPE … END_TYPE` içinde tanımlanır. Yapılar: `Parca : STRUCT No : INT; Agirlik : REAL := 0.5; END_STRUCT;`. Alanları `P.No` ile okunup yazılır; yapılar iç içe olabilir, alan dizi olabilir (`P.Olcum[2]`), yapı dizisi olabilir (`Hat[i].No`). `P := Q;` ve `Hat[i] := P;` bütün yapıyı alan alan kopyalar; başlangıç değeri `P : Parca := (No := 1, Agirlik := 2.0);` ile verilir. Panelde ve HMI'da alanlar `P.No`, `Hat[2].No` adıyla görünür.
- Sayımlar: `Durum : (Bekle, Calis := 10, Ariza);`. Değerleri adlarıyla (`Calis`) ya da `Durum#Calis` biçiminde kullanılır; `CASE` etiketi de olabilirler.
- `VAR_IN_OUT` çağıranın kendi değişkenini bloğa ya da fonksiyona verir; bloğun yaptığı değişiklik çağırana geri yazılır. Yapılar ve diziler bloklara böyle geçirilir: `Tasi(Hedef := Hat[2]);`. Her çağrıda verilmesi gerekir.
- Metinler `STRING` (en çok 80 karakter) ya da `STRING[20]` ile tanımlanır; uzun metin bu uzunlukta kesilir. Yazılışı `'Merhaba'`; içinde `$'` tırnak, `$$` dolar, `$N` satır sonu, `$41` gibi iki onaltılı rakam bir karakterdir. Fonksiyonlar IEC 61131-3'teki gibi, konumlar 1'den sayılır: `LEN`, `LEFT(S, 3)`, `RIGHT`, `MID(S, L, P)`, `CONCAT(A, B, …)`, `INSERT`, `DELETE`, `REPLACE`, `FIND`; girişler adla da verilir (`MID(IN := S, L := 2, P := 3)`). Çevirmek için `INT_TO_STRING`, `REAL_TO_STRING`, `TIME_TO_STRING`, `STRING_TO_INT('42')`, `STRING_TO_REAL`. Metinler `=`, `<`, `>` ile karşılaştırılır; `+` ile değil `CONCAT` ile birleştirilir. Metin dizileri, yapı alanları, blok girişleri ve fonksiyon dönüşleri olabilir; panelde tırnak içinde görünür, OPC UA'da String olarak okunup yazılır.
- Çok boyutlu diziler: `M : ARRAY[1..3, 0..3] OF INT;`, eleman `M[i, j]`. Başlangıç değerleri satır satır verilir; `[10(0), 2(1)]` on tane 0 ve iki tane 1 demektir. Yapı, metin ve blok dizileri de çok boyutlu olabilir (`Izgara[1, 2].Dolu`).

```
FUNCTION_BLOCK Sicrama
VAR_INPUT IN : BOOL; PT : TIME := T#30ms; END_VAR
VAR_OUTPUT Q : BOOL; END_VAR
VAR Acik, Kapali : TON; END_VAR
Acik(IN := IN, PT := PT);
Kapali(IN := NOT IN, PT := PT);
IF Acik.Q THEN Q := TRUE; ELSIF Kapali.Q THEN Q := FALSE; END_IF
END_FUNCTION_BLOCK
```

**Dil** *Merdiven* seçilirse program merdiven diyagramıdır (LD): **Merdiven düzenleyiciyi aç** solda değişkenleri (`VAR … END_VAR`), ortada basamakları gösterir. Her basamak yedi sütun kontak ve bloktan, sağda bobin sütunundan oluşur; araç çubuğundan seçili hücreye normalde açık / kapalı kontak, yükselen / düşen kenar, karşılaştırma, TON, TOF, TP, CTU, tel, bobin, ters bobin, set ve reset bobini konur, **│ bağ** hücrenin sağından alt satıra dikey bağ çizer (paralel kol; tutma devresi böyle kurulur). Seçili hücrenin değişkeni, parametresi (`T#2s`, `5`, `>= 50`) ve sayıcının sıfırlama girişi üstteki kutulardadır (**Enter** kutuya, kutudan yeniden hücreye geçer). Oklar hücreler ve basamaklar arasında gezer, **Delete** hücreyi boşaltır. Basamağın adına tıklamak basamağı bütünüyle seçer: kopyalanır, çoğaltılır, yapıştırılır, taşınır. Kopyanın zamanlayıcı ve sayıcıları kendi adlarını alır (`T1` → `T2`, `T1.Q` → `T2.Q`), tanımları değişkenlere eklenir. Program çizilirken denetlenir; **Oluşan Yapısal Metin** basamakların neye çevrildiğini gösterir. Dünya çalışırken güç geçiren kontaklar ve TRUE bobinler yeşil yanar.

**Dil** *FBD* seçilirse program fonksiyon blok diyagramıdır (IEC 61131-3 FBD): **FBD düzenleyiciyi aç** blokları bir düğüm tuvalinde gösterir. Üstte ağ seçilir (**Ağ ekle**, **Ağı sil**; ağlar yukarıdan aşağı sırayla çalışır, her birinin açıklaması yanındaki kutuda). **Blok ekle**, Shift+A ya da çift tık arayarak blok koyar; birkaç blok birlikte seçilip taşınır, bağlarıyla kopyalanır: okunan ve yazılan değişken (adı ya da `%IX0.0`, `%QX0.1`, `%MW2` gibi doğrudan adres), sabit (`TRUE`, `5`, `2.5`, `T#2s`), AND, OR, XOR, NOT, karşılaştırmalar (>, ≥, <, ≤, =, ≠), ADD, SUB, MUL, DIV, MOD, MAX, MIN, LIMIT, SEL, MUX (dört girişe kadar), ABS, SQRT, EXPT, LN, LOG, EXP, trigonometri işlevleri, TRUNC, kaydırmalar SHL, SHR, ROL, ROR ve TON, TOF, TP, CTU, CTD, CTUD, R_TRIG, F_TRIG, SR, RS blokları. Bir çıkış bir girişe sürüklenerek bağlanır; pinler türüne göre renklidir (BOOL yeşil, sayı mavi, TIME turuncu, türü değişkeninden gelen gri) ve tür uymayan bağ kurulmaz (TON'un ET'si bir AND'e gitmez), geri besleme de kurulmaz (değer bir değişkene yazılıp yeniden okunur). Bağlı olmayan PT ya da PV bloğun değerini kullanır (`PT = T#2s`); CTU'nun R'si ve SR'nin R'si bağlı değilse FALSE'tur. Sağda seçili bloğun değişkeni ya da örnek adı (boşsa bir ad verilir) ve değeri, altında programın `VAR` blokları; altta diyagramın derlenip derlenmediği. Diyagram Yapısal Metne çevrilip aynı yorumlayıcıda çalışır; her bağın değeri gizli bir değişkende tutulur, böylece dünya çalışırken her bağın üstünde değeri yazar (TRUE / FALSE, sayı, saniye) ve üstteki şerit RUN, STOP ya da FAULT der. **Kaydet ve yükle** çalışan PLC'ye de yükler.

![FBD düzenleyicisi: TON'un girişi TRUE, geçen süresi 1,19 s, lambası henüz FALSE](../images/fbd-editor.png)

Doğrulama (`FbdTests`): SR ile mühürlü start / stop basınca tutar, bırakınca tutmaya devam eder, Stop'ta düşer; 200 ms'lik TON lambayı 190 ms'de yakmaz, 210 ms'de yakar; geçen süre bağın gizli değişkeninden 100 ms okunur; `%MW0` 58 iken ≥ 50 alarmı yanar ve 58 + 5 LIMIT ile 60'a kesilir; TIME bir BOOL girişine, BOOL bir PT'ye bağlanmaz, geri besleme reddedilir; dünyadaki PLC FBD'sini derleyip çalıştırır. `RandomDiagramsTests`: 3000 rastgele diyagram, bloklarının tek bir Structured Text ifadesinde iç içe yazılmışıyla tam aynı sonucu verir. Hata, ağını ve bloğunu söyler.

**Çevrim süresi ve darboğaz:** PLC'nin **Adım değişkeni** (öntanımlı `Adim`, istasyonun `CASE` adımlarını tutan değişken) izlenir: panel şu anki adımı ve ne kadardır orada olduğunu, tamamlanan çevrimleri (ilk adıma her dönüş) ve ortalama çevrim süresini, en uzun süren adımı ve çevrimin yüzde kaçını aldığını gösterir. İstasyonu yavaşlatan adım (örneğin kısılmış bir silindir stroku) böyle bulunur.

### HMI (operatör paneli)

Alt paneldeki **HMI** sekmesi, PLC'lerin değişkenlerine bağlı bir operatör panelidir. Panel **Tasarla…** ile açılan **HMI tasarımcısında** çizilir:

- **Ekranlar** (solda, en üstte): panelin birden çok ekranı olabilir; **+ Ekran** ekler, çipe tıklayınca o ekran tasarlanır. Öğe seçili değilken sağda ekranın adı değiştirilir ya da ekran (üstündeki öğelerle) silinir; ilk ekran panelin açıldığı ekrandır. **Ekrana git** düğmesi seçilen ekranı açar.
- **Palet** (solda): göstergeler (lamba, sayı, çubuk, kadran, trend), kontroller (düğme, anahtar, ayar değeri, motor), alarm listesi, yazı ve ekran düğmesi. Bir öğeyi panele sürükleyin ya da tıklayın.
- **Panel** (ortada): bir HMI ekranının boyutunda (800 × 480, 1024 × 600, 1280 × 800, 1024 × 768), ızgaralı. Öğe sürüklenerek taşınır, köşesinden çekilerek boyutlanır; seçiliyken oklar ızgara adımı kadar (Shift ile 1 piksel) kaydırır, **Sil** kaldırır, **Ctrl+D** çoğaltır. Birkaç öğe birlikte taşınır; sağ tık menüsü onları hizalar, eşit aralıkla dağıtır, öne ya da arkaya alır ve başka ekrana kopyalar. Yakınlık %50–150.
- **Özellikler** (sağda): etiket, PLC ve değişken (programdaki değişkenlerin listesi ya da `%MW3` gibi bir adres), çubuk, kadran, ayar ve trend için aralık, birim; trendin en çok dört serisi ve gösterdiği süre; motorun **Başlat**, **Durdur**, **Çalışıyor**, **Arıza** değişkenleri; konum ve boyut.
- **Alarmlar** sekmesi: her alarm bir PLC değişkenine bağlıdır: düzeyi (HH çok yüksek, H yüksek, L düşük, LL çok düşük, mesaj), koşulu (`>=`, `>`, `<=`, `<`, `=`, `<>`) ve eşiği, operatörün okuyacağı metni.

Her değişiklik geri alınabilir ve panel dünyayla birlikte kaydedilir; tasarımcıdan önce yapılmış paneller sıra sıra yerleştirilir.

![HMI tasarımcısı](../images/hmi-designer.png)

Dünya çalışırken panel canlıdır: lambalar, sayılar, çubuk ve kadran programın değerlerini gösterir, trend son saniyeleri çizer; **düğme** basılı tutulduğu sürece değişkeni TRUE yapar (operatörün parmağı gibi), **anahtar** açıp kapatır, **ayar** yazılan değeri Enter ile programa verir, motorun **Başlat** ve **Durdur** düğmeleri de basılıyken TRUE yazar. Alarm koşul tutunca gelir, bırakınca gider; alarm listesinde onaylanana kadar kalır (tıklayınca ya da **Onayla** ile hepsi), sekmenin üstünde etkin ve onaysız alarm sayısı yazar. Panel kendi boyutunda, kaydırma çubuklarıyla görünür; **Sığdır** sekmeye sığdırır. Birden çok ekran varsa sekmenin üstündeki listeden de ekran seçilir. Girişe (`%IX`) bağlı değişkenler yazılamaz: onları pinleri belirler.

![Çalışan HMI paneli](../images/hmi-panel.png)

### Pnömatik silindir

**Mekanik → Robot hücresi → Pnömatik Silindir** çift etkili bir silindir ve üstündeki tek bobinli 5/2 valftir; mil parçanın +X yönünde çıkar. **SOL** bobini enerjilenince (bobin anma akımının %65'inde çeker, %30'unda bırakır) besleme ön hazneye, arka hazne egzoza bağlanır ve piston ileri gider; bobin bırakılınca geri döner. Her hazne kendi hava kütlesi ve sıcaklığıyla çözülür: valften akış ISO 6358'e göredir (kritik basınç oranının altında boğulmuş), dolan hava ısınır, genleşen soğur, duvar oda sıcaklığına çeker. Pistonu basınç × alan iter, contalar sürtünür; uçlarda strok biter. **Hız ayarı** egzozu kısar (çıkış kısmalı hız denetimi). **EXT** ve **RET** uç konumlardaki manyetik sensörlerin çıkışlarıdır. Bobin devrede gerçek bir yüktür: bir Modbus modülünün, kartın ya da sınır anahtarının devresinden sürülür. Mil kutuları iter; panelde konum, hız, iki haznenin basıncı, kuvvet ve harcanan hava (normal litre) görünür.

**Valf** `çift bobin` yapılırsa (ya da *çift bobinli* hazır parçayla) valf yaysızdır: **SOL** ileri, **SOL2** geri gönderir, ikisi de bırakılınca son konumunda kalır (hafızalı valf), ikisi birden enerjiliyse kımıldamaz. Elektrik kesilince silindir olduğu yerde kalsın isteniyorsa bu valf seçilir.

**Etki** `tek etkili (yaylı)` yapılırsa (ya da *tek etkili* hazır parçayla) silindir 3/2 valfli tek etkili bir silindirdir:
enerjilenince valf kapak tarafını doldurur, bırakılınca boşaltır ve yay pistonu geri iter. Mil tarafı havalandırma deliğinden
odanın havasını solur, beslemeden hava almaz: çift etkili bir strokun yarısı kadar hava harcar. Yay geride tam kuvvetin %6'sı,
strok sonunda %12'si kadar geri iter (**Yay kuvveti** altında ayarlanır); duvara dayalı Ø20 tek etkili silindir 6 barda
188,5 N eksi yayın 18 N'ini iter.

**Mekanik → Robot hücresi → Döner Aktüatör** 5/2 valfli, kremayer-pinyonlu bir döner aktüatördür: enerjilenince üstündeki
tabla parçanın +Z ekseni çevresinde **dönme açısı** kadar (90° ya da 180°) döner, bırakılınca geri döner. Silindirin havasıdır:
kremayer pinyonun yarıçapı × açı kadar yol alır, tork basınç × piston alanı × o yarıçaptır (Ø32, 8 mm pinyon, 6 bar: 3,86 N·m).
Döndürmek için tablaya bir parça bağlanır; EXT ve RET uç sensörleridir.

### Kompresör ve hava tankı

**Mekanik → Robot hücresi → Kompresör** pistonlu bir kompresör, tankı ve basınç anahtarıdır:

- tank basıncı **çalışma basıncına** (öntanımlı 6 bar) düşünce motor çalışır, **durma basıncında** (8 bar) durur; pompa **serbest hava verimi** kadar hava basar, karşısındaki basınç arttıkça biraz azalarak;
- silindirin **Hava kaynağı**na kompresörün adı yazılırsa (ör. `KMP1`) silindir havasını o tanktan alır. Besleme, silindirin kendi **besleme basıncı** (regülatör) ile tank basıncından küçük olanıdır;
- silindirlerin çektiği hava tanktan eksilir: kompresör yetişemezse basınç düşer, silindirler yavaşlar ve zayıflar. Ø32 × 200 mm'lik bir silindiri saniyede iki kez süren hat dakikada yaklaşık 116 NL ister; 30 L/dk'lık küçük bir kompresör buna yetişemez;
- **RUN** motor çalışırken, **PS** tank basıncı çalışma basıncının üstündeyken yüksektir: bir PLC "hava yok" alarmını buradan kurar;
- **L** ve **N** motorun beslemesidir (**Motor besleme gerilimi**, öntanımlı 230 V). Bağlanınca motor gücünü devreden çeker: 230 V'ta 750 W 3,26 A eder, kalkışın ilk 0,3 s'sinde bunun beş katı; sigorta, kesici ya da kaynağın akım sınırı bunu görür (ince kablo yanar). Anma geriliminin %80'inin altındaki besleme motoru kaldırmaz, çalışırken o kadar düşerse motor durur (`motor_supply_low` olayı). Hidrolik ünitede de aynı pinler var: akımı pompanın karşı koyduğu basınçla değişir. Boş bırakılınca ikisi de eskisi gibi kendi ideal beslemesiyle çalışır;
- panelde tank basıncı, motorun çalışma oranı, kaç kez devreye girdiği, basılan ve çekilen hava görünür.

Vakum vantuzunun **Vakum üreteci** `ejektör` yapılırsa (ya da *ejektörlü* hazır parçayla) vakumu basınçlı havayla çalışan bir venturi üretir:

- ulaşabildiği vakum besleme basıncıyla yükselir: en yüksek vakumuna (öntanımlı 85 kPa) ~4,5 bar'da varır, 1,5 bar'da üçte birine iner;
- açıkken **hava tüketimi** kadar havayı **Hava kaynağı**ndaki kompresörün tankından çeker;
- hava hattı zayıflarsa tutma kuvveti düşer: Ø50 mm'lik vantuz 6 bar'da 5 kg'lık kutuyu kaldırır, 1,5 bar'da kaldıramaz.

Vakum tutunca vantuzun körüğü kapanır ve parçayı kendiliğinden en çok 12 mm yukarı çeker. Kaçırdığı parçayı yeniden tutması için üstüne tekrar bastırılması gerekir.

### Hidrolik silindir ve hidrolik ünite

**Mekanik → Robot hücresi → Hidrolik Silindir** çift etkili bir silindir ve üstündeki 4/3 yön valfidir (kapalı orta konum, yaylı merkezleme); mil parçanın +X yönünde çıkar. **SOLA** enerjilenince basınç ön hazneye gider ve piston ileri çıkar, **SOLB** enerjilenince arka hazneye gider ve geri döner; ikisi de bırakılınca kanallar kapanır, sıkışan yağ mili olduğu yerde tutar (elektrik kesilince yük düşmez).

- **Hız**, valfin iki kenarındaki akıştan gelir: basınç tarafından giren ve tanka çıkan yağ aynı hızla akar, her kenarda Q = Kv √Δp (türbülanslı lüle akışı). **Valf anma debisi** bir kenarın 10 bar düşümdeki debisidir. Yük arttıkça giriş kenarındaki düşüm azalır ve silindir yavaşlar.
- **Kuvvet** basınç × alandır. Yük yağın verebileceğinden büyükse silindir durur. Uç konumda ya da bir engele dayanınca pompanın debisi emniyet valfinden döner, basınç valfin ayarına çıkar ve silindir tam kuvvetle iter.
- Geri dönüş daha hızlıdır: milin tarafındaki alan daha küçük olduğundan aynı debi pistonu daha hızlı taşır.
- Bobinler devrede gerçek yüktür (öntanımlı 10 W: 24 V'ta 0,42 A). Hücre G/Ç'lerinin 24 V çıkışları 0,5 A'lik, korumalı transistör çıkışlarıdır; daha güçlü bir bobin araya bir röle ister, yoksa çıkış ısınıp kapanır.

**Mekanik → Robot hücresi → Hidrolik Ünite** bir elektrik motoru, sabit deplasmanlı dişli pompa, yağ tankı ve basınç emniyet valfidir:

- pompanın debisi **deplasman × devir**dir (%93 hacimsel verimle): 8 cm³ × 1450 dev/dk ≈ 10,8 L/dk;
- silindirin **Hidrolik ünite**sine ünitenin adı yazılırsa (ör. `HPU1`) silindir ondan beslenir. Hat basıncı, pompanın debisi silindirlerin çektiği ile emniyet valfinden tanka dönenin toplamına eşit olduğu yerdedir: valf geniş, pompa küçükse silindirlerin hızı pompanın debisiyle sınırlanır (Ø40 mm'lik silindir 10,8 L/dk ile ≈ 0,14 m/s);
- silindirler durunca debi emniyet valfinden döner. Basınç valfin ayarına (ve tam debide %10 üstüne) çıkar, o güç yağı ısıtır, tankın yüzeyi ısıyı odaya verir;
- **RUN** motor çalışırken, **PS** hat basıncı ayarın %80'inin üstündeyken yüksektir;
- panelde hat basıncı, pompa ve emniyetten dönen debi, motor gücü ve yağ sıcaklığı görünür; silindirin panelinde valfin konumu, haznelerin basınçları, kuvvet ve çektiği debi.

**Hidrolik silindir (PLC ile)** şablonu hazır bir örnektir: 8 cm³'lük pompalı ünite Ø40 × 200 mm'lik silindiri besler, PLC silindiri uç sensörlerine kadar ileri ve geri sürüp strokları sayar.

Yağın sıkışmasıyla oluşan basınç dalgaları milisaniyenin altında söner, dünyanın adımından kısadır. Bu yüzden hidrolik ağ her adımda yarı durağan çözülür: hız valf akışından ve yükten, kuvvet basınçtan gelir; mil kızağı bu hızı, kuvveti basınç × alanla sınırlı bir sürüşle izler.

### Arıza senaryoları

Fotosel, sınır anahtarı, pnömatik silindir ve Modbus modülü, denetçide **Bileşen ekle → Arıza senaryosu** ile belli bir anda bozulabilir: kirli lens (menzil düşer), takılı ya da ölü çıkış, yapışık kontak, kırık kol, conta kaçağı, takılı valf, düşük besleme, kopuk ağ. **Başlama zamanı** ve varsa **büyüklüğü** (kalan menzil, kaçak, basınç) ayarlanır; arıza başlayınca **Olaylar**'a yazılır. Böylece PLC programının arızaya tepkisi (sonsuza dek bekleyen bir adım, zaman aşımı alarmı) gerçek arızadan önce denenir.

Hidrolik tarafın arızaları sağlam devreyle aynı debi dengesinden geçer:
- **Hidrolik silindir:** takılı valf (sürgü olduğu yerde kalır), iç kaçak (aşınmış piston contası, L/(dk·bar): yük altında yavaşlar, uçta dururken de yağ çeker ve yağı ısıtır; emniyetten dönen debi o kadar azalır).
- **Hidrolik ünite:** aşınmış pompa (kalan hacimsel verim, %: debi ve hız onunla düşer), düşük emniyet valfi (bar: hat basıncı ve kuvvet düşer, basınç anahtarı PS kapanmaz), motor koruması atması (pompa durur, basınç sıfırlanır, RUN çıkışı kapanır).

Robotun sensörleri de aynı yoldan bozulabilir:
- **IMU (MPU-6050):** jiroskop kayması (°/s), titreşim gürültüsü (m/s²), donmuş ölçüm, I²C'den yanıt gelmemesi.
- **Pusula (HMC5883L):** yakında mıknatıs (µT), I²C'den yanıt gelmemesi.
- **GPS:** uydu kaybı (NMEA sürer, konum geçersizdir), yansıma (doğuya sapma, m).
- **LiDAR:** kirli pencere (menzil kısalır), takılmış motor.
- **Çizgi sensörleri:** kirli lens (sinyal düşer), TCRT5000'de yanmış IR LED.

Böylece yazılımın bozuk ölçüme tepkisi denenir: yönü tümleyen hesabın kayması, bir sensör susunca zaman aşımı, sensör füzyonunun hatalı girdiyi ayıklaması.

### Modbus TCP uzak G/Ç

**Mekanik → Robot hücresi → Modbus TCP Uzak G/Ç** modülünün 8 sayısal girişi (DI1–DI8) ve 8 sayısal çıkışı (DO1–DO8) vardır; kablolarla ışık perdesine, konveyörün fotoseline, robotun girişlerine bağlanır. Dünya çalışırken modül bir Modbus TCP sunucusudur (öntanımlı `127.0.0.1:5020`, birim 1): aynı bilgisayardaki PLC, HMI ya da SCADA programı (Codesys, Node-RED, `pymodbus` …) gerçek bir modüle bağlanır gibi bağlanır. **Dinlenen adres** `0.0.0.0` yapılırsa ağdaki başka bilgisayarlar da bağlanabilir.

| Modbus | Adres | Anlamı |
| --- | --- | --- |
| Bobin (01, 05, 15) | 0–7 | DO1–DO8: yazılan değer çıkış pinini sürer |
| Ayrık giriş (02) | 0–7 | DI1–DI8: pindeki gerilim G/Ç geriliminin yarısını aşarsa 1 |
| Giriş yazmacı (04) | 0 | Girişlerin bit sözcüğü (DI1 = bit 0) |
| Tutma yazmacı (03, 06, 16, 23) | 0 | Çıkışların bit sözcüğü; yazılırsa bobinler ondan alınır |
| Giriş yazmacı (04) | 1–4 | AI1–AI4: 0–10 V analog giriş, milivolt (12 bit, 2,44 mV adım; giriş direnci 100 kΩ) |
| Tutma yazmacı (03, 06, 16) | 1–2 | AO1–AO2: 0–10 V analog çıkış, milivolt (12 bit); yük en az 1 kΩ |

Aynı portu paylaşan modüller birim kimlikleriyle ayrılır (ağ geçidi arkasındaki cihazlar gibi). Açılan portlar ve açılamayanlar **Olaylar** sekmesinde yazar.

#### Modbus RTU (seri hat)

**Veri yolu** `rtu` yapılınca (ya da **Modbus RTU Uzak G/Ç** hazır parçasıyla) aynı tablo modülün 5 V TTL seri başlığından (**RX**, **TX**) Modbus RTU ile sunulur. Bir Arduino'nun TX'ini (D1) modülün RX'ine, modülün TX'ini Arduino'nun RX'ine (D0) bağlayın, GND'leri de birleştirin: çizim kablo üzerinden usta (master) olur.

- **RTU baud hızı** (1200–115200) ve **RTU çerçevesi** (`8E1` Modbus'un öntanımlısı, `8O1`, `8N2`, `8N1`) çizimin `Serial.begin(9600, SERIAL_8E1)` ayarıyla aynı olmalıdır. Uymazsa karakterler bozuk gelir ve modül yanıt vermez, gerçekteki gibi.
- Bir çerçeve, 3,5 karakterlik sessizlikle (19200 baud üstünde 1,75 ms) biter; CRC-16 tutmayan, bozuk karakterli ya da başka adrese giden çerçeve yanıtsız kalır.
- Adres 0 yayındır: modül uygular ama yanıt vermez.
- Yanıt, isteğin sonundan 3,5 karakter sonra TX'ten bit bit çıkar.
- Denetçide yanıt sayısı, CRC hataları ve bozuk karakterler görünür. Hat arızası enjektörü RX hattına konursa hataların nasıl sayıldığı izlenebilir.

## Kablolar

- Her kablonun bir kesiti (AWG), uzunluğu ve rengi vardır. Varsayılan 24 AWG'dir; DC motor veya pil bağlarken 22 AWG.
- Kablonun direnci gerçek bakır direncidir. Akım sınırı aşılırsa kablo ısınır ve yanar; **Kablolar ve ölçümler** sekmesinde **YANDI** yazar.
- Kablo kendi kesitinde PVC içinde bakırdır: akımla ısınır, havaya taşınım ve ışınımla soğur. Yalıtımı 105 °C'de yumuşar, 200 °C'de dumanlanır (kablodan duman yükselir), 300 °C'de yanar. Kızgın bakır sıcaklığının renginde parlar. 1085 °C'de eriyip kopar; akım yetiyorsa kopan uçlar arasında ark yanar, cızırtısı duyulur, aralık açılınca söner. Şablon: **Kızaran tel ve ark**.
- Akkor lambanın flamanı ve sigortanın teli aynı tel modelidir: lamba soğukken anma akımının yaklaşık on üç katını çeker, birkaç on milisaniyede ısınır, aşırı gerilimde flamanı erir. **Çıplak tel** parçası (nikrom, tungsten, bakır, çelik, alüminyum; çapı ve boyu yazılır) aynı modelle ısınır ve kızarır: köpük kesme teli, ampulsüz flaman.
- **Yalnız elektrik** açık bir kablo akımını taşır, başka bir şey yapmaz: sarkmaz, parçalara dayanmaz, uçlarını çekmez, fişi çıkmaz. Serildiği yol iki ucundaki parçalarla birlikte taşınarak çizilir. Bir gövdenin içinde kalan kablo demetleri böyle benzetimin süresinden pay almaz.
- **Kelepçeli** açık bir kablo yoluna göre kesilir ve yolu boyunca kablo bağlarıyla tutulur. Tek bir rijit gövdenin içindeyse (iki ucu birbirine sabitlenmiş parçalardaysa) gövde ne yaparsa yapsın onunla gider, sert kalkışta ve dar dönüşte de; koşunun süresinden neredeyse hiç almaz. Oradaki gevşek bir kablo, gövdenin ivmesi 0,15 g'den çok değişince sallanır. Kelepçeli kabloya başka bir şey değerse (üstüne kapanan bir kapı) kablo yine hareket eder.
- **Servonun kendi kablosu** parçanın bir parametresidir: **Kablo boyu** (mm), kasadan fişe kadar. Mikro servo 55 mm, standart boy servo 60 mm kabloyla gelir; fiş kablonun ucunda durur ve kablolar oraya takılır. Dar bir gövdede kabloyu kısaltın; 0 yazınca fiş kasanın dibine oturur ve fişe taktığınız kablolar servonun bütün kablosu olur: boyu, yolu ve **Kelepçeli** ile **Yalnız elektrik** seçenekleri öteki kablolardaki gibidir. Kablo ne kadar uzun olursa olsun servonun çarpışma gövdesi kasasıdır.
- Kartlar, bir kablo bağlanana kadar elektriksel olarak birbirinden ayrıdır. İki kart arasında sinyal taşıyorsanız GND'yi de bağlayın.
- Kabloyu kaldırmak için denetçide **Kabloyu sök**'e basın.

### Besleme raporu

Veri sayfasında besleme aralığı bilinen her modülün (GY-521, HC-SR04, GPS ve pusula modülleri, LiDAR, kamera, WS2812, servolar, TCRT5000, PIR, karakter LCD) besleme pini kendi GND'sine göre koşu boyunca izlenir. Gerilim bir kez aralığa girdikten sonra en alt sınırın altına düşerse (motorun kalkış akımı, zayıf pil, ince kablo, regülatör düşümü) **Olaylar**'a hemen bir besleme düşmesi (brown-out) yazılır; toparlandığında ne kadar sürdüğü ve en düşük değeri eklenir. Üst sınırın aşılması da yazılır. Dünya durunca **Besleme raporu** parçaların aralığa giriş sırasını, her birinin besleme düşmelerini ve hiç yeterli beslemeyi görmeyenleri listeler. Kartlar (Arduino, ESP32) kendi besleme düşmesi sıfırlamalarını ayrıca bildirir.

## Mekanik bağlantılar

Bir nesne seçiliyken **Bağla** (B) aracıyla başka bir nesneye tıklayın. Denetçinin **Mekanik bağlantılar** kartında bir bağlantının satırına tıklamak onu sahnede gösterir: öteki parça turuncu çerçeveyle, tuttuğu nokta ve menteşe ya da kızaksa ekseni turuncu çizilir; ikinci tık ya da başka bir seçim gizler. Başka bir parçaya bağlı nesnede altındaki **Isı bağları** kartı, dünya çalışırken her bağlı parçaya giden ısı yolunu iletkenliği (W/K) ve akan ısıyla (yönüyle) gösterir; bir motorun gövdesi ya da dişli kutusu gibi parçasıyla birlikte.

| Seçenek | Ne olur |
| --- | --- |
| **Servo kolu / Motor miline sabitle (birlikte döner)** | Nesne servo koluna veya motor miline takılır ve onunla döner. Yalnızca hedefin kolu veya mili varsa çıkar. Potansiyometrenin düğmesi de böyle bir mildir: ona takılan parça ortadaki ucu döndürür (uçtan uca 280°, ayar direncinin vidası 25 tur), sürtünmesi (6 mN·m) onu bırakıldığı yerde tutar; devre bir kolun açısını böyle okur. |
| **… gövdesine sabitle (vida / yapıştırıcı)** | İki nesne tek parça gibi hareket eder |
| **Menteşe ile bağla (serbest döner)** | Bir eksen etrafında serbest döner |
| **Kızakla bağla (doğrusal kayar)** | Bir doğru boyunca kayar |
| **Karakter eklemiyle bağla (omuz / kalça: sınırlı burulur ve salınır)** | Bağlantı noktası yerinde kalır; parça sınırlar içinde burulur ve salınır |
| **Yapılandırılabilir eklemle bağla (her eksen kilitli / sınırlı / serbest)** | Altı eksenin her biri ayrı ayrı kilitli, sınırlı ya da serbest |

En çok iki eklemle birbirine bağlı parçalar birbiriyle çarpışmaz; pimde birbirine değen parçalar böylece takılmaz. Bir bağlantının **Bağlı parçalar çarpışsın** kutusu (Kırılma bölümünde) bunu o bağlantı için kaldırır: kasasına çarpan bir kapak orada durur, kolun parçaları birbirine değer. Bunun için parçaların pimde boşluğu olmalıdır. Bir nesneyi sürüklediğinizde ona takılı her şey de gelir. Bağlantıyı kaldırmak için denetçide **Bağlantıyı çöz**.

### İp ve makara

**Bağla** grubundaki **İp çek** aracı (araç çubuğunda Bağla düğmesini basılı tutun ya da sağ tıklayın) mekanik bir ip,
sicim ya da tel kurar. İlk tık ipin bir ucunu bağlar: bir parçanın üstüne ya da zemine. Sonra tıklanan her parça, ipin
etrafından geçtiği makara, tambur ya da çividir. Bir parçaya çift tık ya da zemine tık öbür ucu bağlar. Çizerken ipin
yolu görünür. Geri silme tuşu son parçayı geri alır, Enter öbür ucu imlecin olduğu yere bağlar, Esc ipi bırakır.

İp yalnız çeker ve boyunu korur. Sarıldığı parçaları yükler, onları sürtünmesiyle döndürür ve sürtünme sınırını
(e^(μθ)) aşınca üstlerinde kayar. Sahne ağacının **İpler** bölümünde bir ipe tıklayınca kartı açılır:

- **Uzunluk:** ip başlangıçta gergindir; elle uzatılınca gevşek başlar, **Gergin başlasın** geri alır.
- **Çap**, **Malzeme** (naylon, polyester, aramid, çelik tel) ve **Esneklik modülü**.
- Sarıldığı her parça için ona sarılı **tam tur** sayısı (vinç tamburu gibi) ve sürtünme (μ).
- **İpi kaldır.**

Makara bir menteşeyle zemine bağlanıp iki yük ipin uçlarına asılınca Atwood makinesi, iki makarayla palanga kurulur.
Simülasyon çalışırken ip, simülasyonun yoluyla çizilir. API'de aynı ip `world.edit` → `add_rope` ile kurulur.

### Sınırlar ve kırılma

Denetçide her bağlantının altında katlanmış bir **Kırılma** bölümü vardır (menteşe ve kızakta **Sınırlar ve kırılma**). **Hareket sınırlı** işaretlenince menteşe **Alt sınır** ile **Üst sınır** arasında döner (°), kızak o aralıkta kayar (mm). **Kırılma kuvveti** (N) ve **Kırılma torku** (N·m) aşılınca bağlantı kopar, olaylara yazılır ve parçalar serbest kalır; örneğin bir konsolun ucuna asılan yük köşebendi eğip koparır. 0 kopmaz demektir; vidalanmış ya da yapıştırılmış bir bağlantıda kuvvet verilmedikçe bağlantı türünün kendi dayanımı geçerlidir.

### Kırılan parçalar

**Ortam** sekmesindeki **Parçalar kırılabilir** açıkken katı bir parça, taşıyamadığı yükün altında en zorlanan kesitinden ayrılır. Parçaların kütlesi, ataleti ve çarpışma şekli kesilen geometriden gelir; yeniden kırılabilirler.

![Yarım metreden düşen çelik bilye iki desteğin üstündeki cam şeridi kırıp aşağı geçiyor: düşerken, kırdığı an, 0,4 s sonra](../images/world-break.png)

- **Malzeme:** dayanım, uzama ve kırılma tokluğu parçanın malzemesinden okunur. Cam, seramik, beton ve akrilik gibi gevrek malzeme çekilince az, bastırılınca çok taşır: 40 × 40 mm kesitli beton direk 4,2 kN çekmede kopar, 40 kN basmada ezilir. Çelik ve PLA gibi sünek malzeme bütün kesiti akınca kopar.
- **Katman ve lif yönü:** PLA, PETG, ABS, naylon, kontrplak ve MDF katmanlarının arasından; ahşap, balsa ve karbon çubuk lifi boyunca daha kolay ayrılır. Dik basılmış PLA çubuk, yatık basılanın yarı yükünde kopar. Yön, **Özellikler**'deki **Katman yönü** (ahşapta **Lif yönü**) satırından seçilir; **Otomatik**'te baskı en kısa kenarı yukarı gelecek biçimde yatırılmış, ağaç en uzun kenarı boyunca kesilmiş sayılır. %20 dolu baskı som olanın 0,48'ini taşır. Render'ın emniyet katsayısı da aynı dayanımları kullanır.
- **Düz yatan parça** bütün yüzüyle taşınır: yere ya da bir tablaya yatmış cam, ortasına konan ağırlıkta bükülmez, düz düşünce kırılmaz. Aynı cam iki ayağın üstünde kırılır. İçi oyuk ya da üçgen ağ çarpışmalı bir altlıkta köşelerinden tutulmuş sayılır.
- **Vuruş:** bir darbe binde birkaç saniyeden kısadır; parça o sürede ne kadar esneyebilirse o kadar zorlanır, darbe bitince de salınır. 20 mm çelik bilye 4 mm cam şeridi 7 cm'den kırmaz, 20 cm'den kırar. Parça, vuran cisim sekip gittikten sonra da kırılabilir. Vuran, kopmanın gerektirdiği enerjiyi getirmiyorsa parça kırılmaz; kırarsa yalnız o enerjiyi verir ve parçaların arasından yoluna devam eder.
- **Küçük parça daha sağlamdır:** gevrek malzeme en kötü kusurundan kırılır, küçük parçada o kusur daha küçüktür. Kırılan camın yarısı bütünün 1,10 katını, onda biri 1,39 katını taşır; betonda fark %3 ve %10'dur. Vurulan cam bu yüzden parçalara ayrılır, toz olmaz.
- **Yarıda duran çatlak:** gevrek parçaya vuran, kopmanın gerektirdiği enerjiyi getirmiyorsa çatlak başlar, enerjinin yettiği yerde durur; sonraki vuruş onu oradan sürdürür. Tek vuruşta kopan beton çubuk, o hızın yarısıyla vuruldukça derinliğinin %25, %49, %74 ve %95'ine kadar çatlar, beşincide ayrılır. Çatlak parça kalan kesitiyle taşır, çatlağı kapatan yönde ise bütün parça kadar. Kontrplak ve MDF katmanlarının arasından boydan boya da yarılır; duran yükte yarık, yanındaki basıncın onu kapattığı yerde durur, vuruşlarda ise gevşeyen yarı salınarak sonunda kopar. Çatlak parçanın üstünde çizgi olarak görünür, derinliğiyle **Olaylar**'a yazılır. Çatlak analizin kaydında da vardır: oynatma onu, açan vuruştan başlayarak çizer.
- **Eklemden geçen darbe:** vurulan parçaya bağlı olanlar da zorlanır: yere düşen bir blok, üstündeki çubuğu kökünden koparabilir.
- **Bükülme:** çelik, alüminyum, PLA gibi sünek bir parça önce akar: eğilir (ya da burulur) ve öyle kalır. Duran yük onu sertleşen metal taşıyana dek, vuruş getirdiği enerji bitene dek büker; harcanan enerji ısı olur, vuran da o kadar az seker. Malzemesinin uzayabileceğinden çok bükülen yerinden kopar, ileri geri bükülen çatlar. Cam ve devre kartı bükülmeden kırılır.
- **Çatlak ve yüzeyi:** gevrek parça en büyük çekmeye dik açılır: eğilen ya da çekilen çubukta dümdüz, burulanda 45° eğik. Kenarlarından uzağa vurulan cam levha, vurulan yerin çevresinde yıldız gibi ayrılır: kıran en hafif vuruşta 4, sert vuruşta 14'e kadar çatlak. Yüzey malzemenindir: cam çatlağın başladığı yerde düz, uzaklaştıkça pürüzlüdür; ahşap lifi boyunca kıymıklanır; metalde çukurcuklar ve kenarda dudak, plastikte tane ya da yırtık kalır. İki parça aynı yüzeyi taşır, birbirine oturur.
- **Yorulma:** gidip gelen yük, dayanımın çok altında da olsa parçayı yıpratır. Her kesitin dışındaki gerilme çevrim çevrim sayılır, malzemenin S–N eğrisinden düşülür; ömrü dolan kesit kopar. Çelik, sürekli dayanım sınırının altında hiç yıpranmaz.
- **Sıcak parça** daha az taşır: 55 °C'deki PLA, soğuktaki dayanımının %69'unda kırılır.
- **Hızlı dönen parça** kendi kendini çeker; taşıyamadığı hızda dağılır.
- **Bağlı olanlar:** eklem, ip, kablo ve zaman çizelgesindeki yük, tuttuğu yerin kaldığı parçayla gider.
- **Her parça kendi başına:** kırılınca parça, ısısından payını ve bulunduğu yerin sıcaklığını alır; havaya ve değdiği cisme kendi yüzeyinden ısı verir, rüzgârı kendi yüzünden alır, suda kendi hacmi kadar yüzer. Kırılan mıknatısın parçaları ayrı mıknatıslardır, kırılan çeliği mıknatıs parça parça çeker.
- **Devre kartı:** kart, FR-4 levhasının kalınlığı ve konturuyla kırılır, montaj delikleri onu zayıflatır. Kırıktan geçen yollar, dolgular ve bacaklar kopar; her parça üstünde kalan devreyle çalışmayı sürdürür, beslemesi öbür yarıda kalan söner. Açılan ağlar **Olaylar**'a yazılır.
- **Kartın üstündeki parça:** lehimi ya da bacakları taşıyamayınca karttan kopar: kablo çekince, bir şey vurunca ya da kart birden durunca. Kendi cismi olarak yoluna gider, pedleri çıplak kalır, devre onsuz sürer; ona takılı kablo onunla gider. 10 g'lık röleyi koparan sarsıntı yonga direnci yerinde bırakır: lehimi koparmak enerji ister, 5 mg'lık parçanınki yetmez. Sıcak lehim daha az taşır. Parçanın adı, gelen yük ve taşıyabildiği yük **Olaylar**'dadır.
- **Yük kırıktan sonra:** bastıran şeyin de ağırlığı vardır; kuvvet, boşalan parçayı düşüş hızından hızlı izlemez, bir yere dayanan parçayı eskisi gibi bastırır.
- **Render'da gerilme:** parça kırılınca her parçasının, eğilince eğik hâlinin gerilmesi kendi şekli ve kendi yükleriyle yeniden çözülür; renk haritası parçaları ve kıvrımı izler. Bütünün binde ikisinden küçük kıymıklar gri kalır; parçaya çarpılan anın kendisi çözülmez.
![Ahşap ve cam çubuk, bütünken ve kırıldıktan sonra: ahşabın uçları lif boyunca kıymıklı, camın kesiti pürüzlü](../images/world-break-surface.png)

- **Kayıt:** ilk kırılma **Olaylar**'da arızadır; kesit alanı ve gerilmesiyle yazılır. Dünya durunca parça yeniden bütündür.

Keskin köşedeki gerilme yığılması (yorulmada da) ve geniş bir levhada vuruş noktasının çevresindeki yerel eğilme hesaba girmez; bunlar için parçanın yapısal analizi vardır. Vuruşun içindeki salınımlar yorulmaya sayılmaz, kopan parçanın ömrü baştan başlar. Bükülen yer kıvrımlı çizilir, çarpışmada iki düz parçadır; yük kalkınca metalin az geri yaylanması ve bir derecenin onda birinden küçük eğilmeler görünmez; halka ve çatal gibi kesitin iki kez geçtiği parçalar bükülmez, kırılır. Art arda gelen iki darbenin salınımı toplanmaz. Boydan yarılan parça, yarık öbür uca varana dek tek parça gibi eğilir; oyuk kesitte çatlak bütün derinliği dolu sayar; kayıt oynatılırken yarım çatlak çizilmez. Kalınlığı kadar kısa ya da bütünün iki yüzde birinden hafif bir parça daha fazla bölünmez, bir parça en çok 48 kırığa ayrılır. Elektronik parçalar kırılmaz; kartın üstündekiler levhayı sertleştirmez. Kırılmaları, bükülmeleri ve yarım çatlakları API'de [`breaks.list`](../gelistirici/API.md), harcanan ömrü `world.life` verir.

### Karakter ve yapılandırılabilir eklem

İkisi de aynı altı eksenli eklemdir. Eklemin çerçevesinde X eklemin eksenidir, Y ikinci eksendir (salınım ekseni), Z ikisine diktir. **Karakter eklemi** omuz, kalça ya da bir kuklanın uzuvları içindir. Bağlantı noktası yerinde kalır, parça eksen çevresinde **Burulma alt sınırı** ile **Burulma üst sınırı** arasında döner (yeni eklemde −20° … 70°). Eksenden sapması **Salınım 1 sınırı** (Y çevresinde) ile **Salınım 2 sınırı**nın (Z çevresinde) çizdiği elips koninin içinde kalır (yeni eklemde 40°). 0° o salınımı kilitler.

**Yapılandırılabilir eklemde** denetçideki ızgarada her eksenin **Doğrusal** (kayma) ve **Açısal** (dönme) hareketi ayrı seçilir: **Kilitli**, **Sınırlı** ya da **Serbest**. Yeni eklemde hepsi serbesttir. Altında yalnız sınırlı eksenlerin alanları çıkar:

- Sınırlı kaymalar tek bir **Doğrusal sınır** (mm) paylaşır: üçü sınırlıysa bir küre, ikisi bir disk, biri bir doğru parçası.
- Sınırlı burulmanın alt ve üst sınırı vardır.
- Salınımların her birinin kendi sınırı vardır; ikisi de sınırlıysa elips koni olur.

Katlanmış **Sürücüler** bölümü parçayı bir hedefe çeken yay ve sönümdür. **Kayma yayı** (N/mm) ve **Kayma sönümü** parçayı **Hedef konum**a (eklem çerçevesinde, mm) çeker. **Dönme yayı** (N·mm/°) ve **Dönme sönümü** de onu **Hedef burulma / salınım**a döndürür. Sürücüler kilitli eksenlerde çalışmaz. Yaylar örtük çözülür, bu yüzden sert yay da kararlı kalır.

Örnek: 30° koniyle asılı bir kol 51°'ye kadar çıkacak bir itişte 30°'de durur. Bağlantı noktası 0,2 mm içinde kalır. 5 cm doğrusal sınırlı dikey bir kızak yerçekimiyle 5 cm iner ve orada durur.

### Vidalama, yapıştırma, bant, kelepçe, lehim

Sabit bir bağlantının denetçide **bağlantı türü** seçilir. Seçim yalnız bir etiket değildir; bağlantının üç fiziğini belirler:

1. **Dayanım:** Vidada parça başına taşınan yük × vida sayısı alınır. Yapıştırıcı, bant ve lehimde iki parçanın gerçekten karşılaşan yüzü bulunur ve yarısı yapışmış sayılır. Bu yüz küçük parçalara bölünür; her biri açılmaya ve kaymaya karşı kendi dayanımını, koparken de kendi enerjisini harcar.
   - Dümdüz çekilen ya da kaydırılan yüz bütün alanıyla taşır: 1 cm²'lik yüzünden epoksiyle asılı ağırlık 750 N'a kadar tutunur.
   - Ucundan yüklenen parça yüzü kenarından açar ve çok daha azında ayrılır: 20 × 30 mm'lik yüzüyle duvara yapıştırılmış kol dümdüz kaydırıldığında 4500 N taşırken, 100 mm uzağındaki yükün 359 N'unda soyulur.
   - Parça yapıştırıcıdan zayıfsa parça bırakır: lifine dik çekilen çama epoksiyle asılı ağırlık 145 N'da çamdan ayrılır.
   - Olay günlüğü önce açılmaya başladığını, sonra çekilerek mi, kayarak mı, kenarından soyularak mı ayrıldığını yazar. Denetçi yapışan yüzü ve düz çekişte en çok ne taşıyacağını gösterir; API'de `world.joints` bunları `glue` alanında verir.
2. **Isı geçişi:** Yapıştırıcı katmanı iletkenliği ÷ kalınlığı kadar, vida ve kelepçe yüzleri sıktığı kadar geçirir. Yüzü bütünüyle kaplayan ince bir yapıştırıcı ısıyı en iyi geçirir: epoksiyle birleşen iki alüminyum blok bir dakikada aynı sıcaklığa gelir, kelepçeyle aralarında 10 K fark kalır.
3. **Sıcaklık:** Yapıştırıcılar ve plastik dişler ısınınca yumuşar. Dayanım, yumuşama sıcaklığından bırakma sıcaklığına kadar doğrusal düşer. Bağlantının sıcaklığı, iki parçanın ısı ağındaki ortalamasıdır. Sıcak tutkalla tavana yapıştırılmış 1 kg'lık blok 25 °C'de tutar, parçalar 95 °C'deyken düşer.

| Bağlantı türü | Dayanım | Isı geçişi (katman, temas payı) | Yumuşar → bırakır |
| --- | --- | --- | --- |
| Sabit (belirtilmemiş) | kırılmaz | iki M3'ün ön yüküyle basılı | — |
| M3 vida + somun (2 adet) | 2 × 1000 N | ön yüküyle basılı | — |
| Plastiğe vida (M3, 2 adet) | 2 × 250 N | 2 × 125 N ile basılı | 60 → 110 °C |
| Japon yapıştırıcısı (siyanoakrilat) | 6 MPa | 4000 W/m²K, %50 | 80 → 120 °C |
| Epoksi | 15 MPa | 2000 W/m²K, %70 | 60 → 110 °C |
| Sıcak tutkal | 1,5 MPa | 400 W/m²K, %30 | 55 → 85 °C |
| Çift taraflı köpük bant | 0,5 MPa (çekmede 0,48) | 100 W/m²K, %80 | 90 → 150 °C |
| Kelepçe (zip bağı) | 220 N | 110 N ile basılı | 80 → 160 °C |
| Lehim (Sn63/Pb37) | 30 MPa | 200 000 W/m²K, %30 | 150 → 183 °C |

Kapak (kutu kapağı) ayrıca **vidalı** işaretlenebilir; kenara oturduğunda vidalanır, oturmazsa "vidalanamıyor" uyarısı çıkar.

### Dişli, kayış ve vidalı mil

Menteşeyle ya da kızakla bağlı bir parçayı seçip **Bileşen ekle → Dişli, kayış, vidalı mil, kam** ile dünyadaki başka bir eklemi seçin, sonra türünü:

| Tür | Eklemler | Ne olur |
| --- | --- | --- |
| **Dişli çifti** | menteşe + menteşe | Öteki dişli diş sayılarının oranında, ters yönde döner. |
| **Kayış** | menteşe + menteşe | Kasnak çaplarının oranında, aynı yönde döner (zincir de böyledir). |
| **Kremayer ve pinyon** | menteşe + kızak | Pinyonun her turu çevresi kadar kaydırır. |
| **Kayışlı taşıyıcı** | menteşe + kızak | 3B yazıcının X/Y ekseni gibi: kasnağın her turu çevresi kadar. |
| **Vidalı mil** | menteşe + kızak | Milin her turu somunu hatvesi kadar ilerletir. |
| **Kam ve itici** | menteşe + kızak | Mil döndükçe itici kamın profilince kalkar: **Kalkış** (mm) ve **Tepe sayısı** (eksantrik tek tepe), kalkış L/2·(1 − cos nθ). İticinin ağırlığı ve yükü mile tork olarak geri gelir. |

Bağ bir motor değil, bir kısıttır: iki eklem birlikte hareket eder ve sürülen taraftaki yük sürücüye geri yansır. Taşıyıcıyı kaldıran vidanın motoru ağırlığı tork olarak hisseder. Ölçüler parçadan gelir: silindirin çapı dişlinin diş sayısıdır (modül 1), kasnağın ya da vida milinin çapıdır. Silindir değilse 20 ve 40 diş, GT2 kasnağı ya da T8×8 vida alınır. **Ters yön**, çapraz kayışı, araya giren bir ara dişliyi ya da sol vidayı anlatır.

**Dönüş yönü:** her eklemin artı yönü, kendi ekseni çevresinde sağ el kuralıyla dönüştür (başparmak eksen boyunca, parmaklar artı yönde). Sürücü eklem kendi ekseninde artı yönde dönerken dişli çifti ötekini onun ekseninde eksi yönde, kayış artı yönde döndürür; **Ters yön** bunu çevirir. Eksenleri kesişen millerde (kardan milinden tekere giden konik dişli) "aynı" ve "ters" iki milin kendi eksenlerine göredir, bu yüzden gözle bakılır: bağlı parçalardan biri seçilince sahnede iki milin çevresinde birer ok çizilir. Oklar, sürücü artı yönde dönerken ötekinin döndüğü yönü gösterir; teker ters dönüyorsa **Ters yön** açılır.

**Verim** dişin ya da vida dişinin sürtünmesidir ve taşıdığı yükle orantılıdır. Varsayılanlar: düz dişli %98, kremayer %95, kayış %97. Vidalı milde verim dişin eğiminden hesaplanır (trapez diş, plastik ya da bronz somun, μ = 0,15): T8×8 yaklaşık %66, T8×2 yaklaşık %36. Verim %50 ya da altındaysa vida **kendini kilitler**: motor dururken yük mili geri çeviremez. Bu yüzden T8×2 milli dikey eksen olduğu yerde kalır, T8×8 milli eksen yavaşça iner. Çalışırken **Canlı ölçüm** bağın yükünü ve eklemin hızını gösterir.

**Boşluk**, dişliler arasındaki toplam boşluktur; dişlide derece, kremayer, kayışlı taşıyıcı ve vidada milimetre olarak sürülen tarafta verilir. Boşluğun içinde iki taraf birbirinden bağımsız hareket eder, dişler ancak yanaklar değince iter. Yön değiştiren bir motor boşluğu geçene kadar sürülen tarafı oynatmaz; 1° boşluk 0,1 rad/s'de 175 ms bekleme demektir. **Kayış rijitliği** (N/mm) kayışın yük altında esnemesidir: bir kayış iki tarafı yay gibi bağlar, 0 rijittir.

### Yay ve sönüm

Menteşeyle ya da kızakla bağlı bir parçaya **Bileşen ekle → Yay ve sönüm** ile eklemin kendi yayı verilir. Menteşede bu bir burulma yayıdır (**N·mm/°**), kızakta helezon yay (**N/mm**). Katalogdaki yay sabiti olduğu gibi girilir. Yay, eklemi **serbest konumuna** çeker ve motorla birlikte çalışır: geri dönüş yaylı bir kolu tutan motor, yayın k·θ torkunu taşır. **Sönüm** hızla orantılı bir frendir (amortisör, gaz yay, kapı kapatıcı). Alt adımın izleyebildiği bir yay, adımın başındaki uzamasıyla iter (simplektik): kendi başına enerji kaybetmez, sönüm yalnız **Sönüm**'den gelir. Alt adımın izleyemeyeceği kadar sert bir yay örtük çözülür, bu yüzden çok sert yay da kararlı kalır. Kızakta 1 kg kütle 1000 N/m yayda 9,81 mm sarkar ve 199 ms periyotla salınır; kritik sönümle hiç aşmadan yerine oturur. Çalışırken **Canlı ölçüm** yayın torkunu ya da kuvvetini ve eklemin konumunu gösterir.

### Rulman ve yatak

**Bileşen ekle → Rulman / yatak** ile eklemin döndüğü ya da kaydığı yatak seçilir. Yatağın sürtünmesi taşıdığı yükle artar. Menteşede sürtünme torku μ × yük × delik çapı / 2'dir (SKF'nin basitleştirilmiş sürtünme momenti). Kızakta sürtünme kuvveti μ × raya dik yüktür.

| Menteşe | μ | Kızak | μ |
| --- | --- | --- | --- |
| Bilyalı rulman (608) | 0,0015 | Doğrusal rulman (LM8UU) | 0,003 |
| İğneli rulman | 0,0025 | Bilyalı ray (MGN) | 0,004 |
| Bronz burç (yağlı) | 0,08 | Tekerlekli taşıyıcı (V-slot) | 0,005 |
| Plastik burç (POM / PTFE) | 0,15 | Kayar yatak (plastik, kuru) | 0,15 |
| Pim, baskı parçasında (kuru) | 0,3 | | |

10 kg'lık bir volan 8 mm'lik bilyalı rulmanda 10 rad/s'den iki saniyede ancak 0,02 rad/s yavaşlar, bronz burçta 1,26 rad/s. Ağır bir parça yatağını daha çok frenler. Bağlantının **sürtünme** değeri yükten bağımsız kısım olarak kalır (keçe, gres). Çalışırken **Canlı ölçüm** yatağın o anki sürtünmesini gösterir.

Kaymalı yataklarda (bronz ve plastik burç, pim) **Geçme** bir ISO 286 geçmesi seçer (H7/f7 … H7/p6). Listede her geçmenin bu delik çapındaki boşluğu µm olarak yazar. Seçilen geçmenin ortalama boşluğu burcun olağan boşluğunun yerine geçer; eksi değer sıkı geçmedir ve yatağı hemen sıkar. Isıyla büyüyen mil boşluğu kapatabilir. Vidalı bir bağlantıda (**vida ve somun**) **Sıkma torku** vida başına torku verir; ön yükü VDI 2230'a göre ondan gelir. 0, vidanın ya da parçanın izin verdiği en yüksek torktur.

### Güç aktarım parçaları: gerçekteki gibi kurulan mekanizma

**Mekanik** paletinin **Güç aktarımı** grubunda gerçek ölçülü parçalar vardır: POM düz dişliler (modül 1, 20/30/40/60 diş, involüt profil), pirinç z12 pinyon, GT2 kasnaklar (20/40/60 diş), 608ZZ, 688ZZ, 625ZZ ve 6000ZZ rulmanlar, KP08 yataklı rulman, Ø8 ve Ø5 çelik miller, T8 vidalı miller (hatve 8 ve 2) ile pirinç somunları, LM8UU doğrusal rulman, mil bileziği ve 5 × 8 esnek kaplin. 3B modelleri ölçülerinden kodla üretilir: dişlinin involüt dişleri, kasnağın GT2 boşlukları, rulmanın bilezikleri ve kapakları, vidanın çok ağızlı trapez dişi. Kütleleri malzemelerinden (POM, pirinç, çinko döküm, çelik, alüminyum) ya da katalog değerinden gelir. Halka biçimli parçaların çarpışma şekli de halkadır, mil deliğinden geçer.

Parçaları gerçek bir makinedeki gibi yerleştirin. Bağlantıları siz çizmezsiniz; **Mekanizmayı kur** (ya da dünyayı çalıştırmak) parçaların yerinden okur:

- Rulmanın ya da KP08'in deliğinden geçen mil, o rulmanda **döner**. Menteşenin sürtünmesi rulmanın türünden gelir.
- Deliği mile oturan dişli, kasnak, bilezik ya da kaplin mile **setuskurla sabitlenir**.
- Çubuğa geçen LM8UU çubuk boyunca **kayar**.
- Bölüm daireleri değen, eksenleri paralel ve modülü aynı iki dişli **kavrar**: eksen mesafesi m·(z₁+z₂)/2 olmalıdır.
- Vidalı mile geçen somun, bağlı olduğu kızaklı taşıyıcıyı **sürer**. Sağ el vida: mil üstten bakınca saat yönünde dönünce somun yükselir.
- Kavrayan dişliler dişi dişe değil, dişi boşluğa gelecek biçimde başlar: kurulurken sürülen dişli en çok yarım diş adımı çevrilir.
- Bölüm dairesi kremayerin bölüm çizgisine değen ve ekseni kremayere dik pinyon kremayerle **kavrar** (kremayer m1, bölüm çizgisi üst yüzün 1 mm altında). Kremayer bir kızakta kayıyorsa pinyon onu sürer. Kremayer sabitse pinyon onun üstünde yuvarlanır ve milinin döndüğü arabayı taşır (CNC portalı gibi). Pinyonun her turu çevresi kadar yol demektir: z20 için 62,8 mm.

**Kayış:** bir kasnağı seçip denetçide **Kayış tak → (öteki kasnak)** düğmesine basın. Eksenler paralel, kayış olukları aynı düzlemde olmalıdır. Kayışın boyu iki düz açıklık ile sardığı yaylardan hesaplanır. Alınacak kapalı GT2 kayışın boyu ve gerdirmek için kasnağın ne kadar kaydırılacağı yazılır. 20T ile 40T kasnak 80 mm arayla 220,5 mm kayış ister; 232 mm'lik kayış için kasnak 5,75 mm kaydırılır. Miller çap oranında, aynı yönde bağlanır. Kayış sahnede gerçek GT2 ölçüleriyle çizilir: 0,63 mm sırt ve 2 mm adımlı dişler ilk kasnağın oluklarına oturur, kasnak döndükçe dişler kayışla yürür.

Varsayım yapılmaz: mile takılı olmayan dişli düşer, rulmandan geçmeyen mil tutulmaz, dar delik takılmaz, bol delikte mil boşta kalır. Böyle durumlar **Olaylar** sekmesinde ve parçanın denetçisinde yazar. Rulmanları ve KP08'leri gövdeye bağlayın ya da **Sabit** işaretleyin; KP08 sabitse taban yuvalarında iki M6 cıvata görünür. Kurulan bağlantılar **Mekanik bağlantılar** bölümünde görünür ve düzenlenebilir.

**Step motor:** **Parçalar** sekmesindeki NEMA 17 (17HS4401 ya da ince 17HS08) ve A4988 sürücüyle bir eksen baştan sona kurulur. Bağlantılar şunlardır:
- 12 V → VMOT, 5 V → VDD;
- RST → yanındaki SLP (boş kalırsa A4988 sıfırlamada kalır, motor dönmez);
- STEP'e kartın pini ya da bir kare dalga, DIR'e yön;
- 1A/1B → motorun A+/A−, 2A/2B → B+/B−.

Motorun Ø5 D kesitli miline geçen kaplin, dişli ya da kasnak mile sabitlenir. Kaplinin öteki ucundaki vidalı mil motorla döner. Motor gerçek denklemleriyle çalışır:
- iki sargının direnci ve endüktansı;
- rotor açısına bağlı karşı-EMK ve tork (1,8° adım);
- mıknatısların takılma torku.

Sürücü STEP kenarlarını sayar, MS1–MS3 ile 1/16'ya kadar mikro adım atar ve faz akımlarını akım sınırına göre VMOT'un yettiği kadar sürer. Bu yüzden hız arttıkça tork düşer. Motorun torku fizikteki rotoru döndürür. Milin ataleti, vidanın yükü ve sürtünmesi motorun kendisine yansır: aşırı yük ya da rampasız hızlı başlangıçta motor gerçekteki gibi adım kaçırır. Az yüklü bir motor, rotorunun kendi salınımına yakın hızda tam adımla sürülünce de kaçırır (NEMA 17'de saniyede 100–200 tam adım): bu hızın üstünde başlatın ya da MS1'i bağlayıp yarım adım kullanın.

Motor kaçırdığı adımları sayar: ilkinde olay günlüğüne yazar, **Arıza tespiti** milin darbelerin gösterdiği yerden kaç adım ve kaç derece uzakta olduğunu söyler. Osiloskopta ve kayıtta `LOST` kanalıdır.

A4988'in yanında iki sürücü daha var; ayakları aynıdır:
- **DRV8825:** M0–M2 ile 1/32 mikro adım. Kendi 3,3 V mantığını yapar, VDD ayağı yoktur (o ayak FAULT). RST ile SLP'yi içeriden toprağa çeker: ikisini de 3,3–5 V'a bağlayın. VMOT 8,2–45 V.
- **TMC2209:** MS1/MS2 ile 1/8, 1/16, 1/32 ya da 1/64. Her adımı iki STEP kenarı arasında 1/256'ya yayar (MicroPlyer), bu yüzden motor sessiz ve düzgün döner. VM 4,75–29 V.

Akım sınırını sürücünün **Akım sınırı** değeriyle ayarlayın; bu, karttaki Vref ayarının karşılığıdır.

Bir motor ucu toprağa değerse A4988 ve DRV8825 kapanıp kilitlenir; DRV8825 beslemeye değen uçta ve kısa devre sargıda da kilitlenir. Kısa devreyi giderin, sonra A4988'de SLP'yi, DRV8825'te RST'yi alçaltıp yükseltin.

**Arduino ile Z ekseni:** **Arduino ile step motorlu Z ekseni** şablonundaki `z-axis-stepper` yazılımı (yerleşik, kütüphanesiz) bir Uno'dan A4988'i sürer: D2 → DIR, D3 → STEP, D8 → EN. Taşıyıcıyı T8 vidalı milde 40 mm kaldırır ve indirir. Hızı sabit ivmeyle artırıp azaltır (AccelStepper'ın yaptığı rampa). Rampasız tam hızla başlayan motor durur, rampayla başlayan izler.

Fizik bir animasyon değildir. Dişliler ve vida kısıt çözücüyle bağlanır (sanayideki çok gövdeli dinamik programları da böyle yapar). Motorun torkunu yük, verim, boşluk ve rulman sürtünmesi belirler. Dişlerin birbirine tek tek değmesini çarpışmayla çözmek hem yavaş hem kararsız olurdu; dişliler bu yüzden kendi gövdelerinde değil, kavrama kısıtında buluşur. Kendi 3B modelinizi kullanmak isterseniz **Bağla** aracıyla menteşe ya da kızak kurun, sonra **Bileşen ekle → Dişli, kayış, vidalı mil, kam** ile eşleyin. Fizik aynı yoldan çalışır.

### Bağlar: parçaları yüzünden, kenarından, ekseninden yerleştirmek

![Bağ paneli: göbeğin deliği ve mil seçili, mil Eş eksenli olarak yerinde gösteriliyor](../images/mate-panel.png)

Araç çubuğundaki **Bağ** aracını (H) seçin. İmlecin altındaki yüz, delik, mil, kenar ya da köşe tıklamadan önce parlar; tıklayınca panelin 1. satırına girer. Sonra öteki parçada ikincisini seçin. Parça hemen gideceği yerde gösterilir; **Ekle** (Enter) bağı kurar, eklenene kadar belge değişmez.

- **Ne seçileceği:** delik, mil, teker ya da dişlinin yuvarlak yüzü eksenini verir. Üst üste binen yerlerde **Tab** sıradakine geçer (Shift+Tab geriye). Üstteki süzgeç yalnız yüz, kenar, eksen ya da nokta seçtirir.
- **Seçimi değiştirmek:** panelde bir satıra tıklayın, sonra yenisini seçin; öteki satır yerinde kalır. Çarpı ya da Geri tuşu bırakır, Esc hepsini bırakır.
- **Ara referans:** satırın sağındaki düğmeyle aynı parçada bir yer daha seçin. İki yüzün orta düzlemi, iki yüzün kesiştiği eksen ya da iki noktanın ortası bağın ucu olur. Aynı yerde parçanın kendi düzlemleri, eksenleri ve merkezi de vardır.
- **Bağın türü:** seçilenlere uymayan türler sönük durur. En olası olanı kendiliğinden seçilir. Ters duruyorsa **Ters çevir** düğmesine basın.

Türler:
- **Yüz yüze:** iki yüz birbirine dayanır; **Aynı hiza:** iki yüz aynı yöne bakar ve aynı düzlemde durur.
- **Eş eksenli:** mil deliğinde.
- **Çakışık:** köşe köşeye, kenara ya da yüze; eksen bir düzlemde.
- **Paralel**, **Dik**, **Mesafe** ve **Açı**. Eksenle yüz arasında açı yüzün kendisinedir: yüze dik duran mil 90°, yüze yatan mil 0°.
- **Aralık sınırı** (Mesafe ve Açı'da): parça bir aralıkta serbesttir; aralığın dışındaysa yakın ucuna getirilir. Aralığın içindeyken serbestliği azaltmaz.
- **Simetrik:** iki yüz, eksen ya da noktadan sonra 3. satıra simetri düzlemi olacak yüz gelir. **Genişlik:** oluğun bir yüzü, tırnağın bir yüzü, oluğun öbür yüzü, tırnağın öbür yüzü; tırnak oluğun ortasına oturur, **Ortadan kayma** onu ortadan kaydırır.
- **Dişli:** iki eksen birlikte döner; diş sayıları yazılır.

Sabit parça yerinde kalır, öteki parça olabildiğince az hareketle yerine oturur. Vidalı ya da gruplu parçalar onunla birlikte gider. Kurulan bağlar sahne ağacında listelenir: çift tıklamak bağı panelde açar, seçimleri ve değeri değişir. Ekrandaki **SD** etiketi parçada kaç serbestlik kaldığını gösterir. Örneğin deliğindeki milin iki serbestliği kalır (kayar ve döner), omzu da yatağa dayanırsa bire iner.

Bağlar parçayı yerleştirir; çalışırken parçayı tutan eklemdir. Bir ya da hiç serbestlik kaldığında **Bağlardan eklem kur** düğmesi o eklemi kurar: dönmek kaldıysa ekseninde menteşe, kaymak kaldıysa kızak, hiçbiri kalmadıysa sabit bağlantı. Öteki bağlarla çelişen bir bağ eklenmez ve çeliştiği bağlar adıyla yazılır. Bir parçayı sürüklediğinizde ona bağlı parçalar da birlikte gelir.

### Kol kinematiği: ileri ve ters kinematik

Servolarla kurduğunuz bir kolun bir parçasını seçin (örneğin servo kol şablonunda **Kol 2**). Denetçide **Kinematik (kolun ucu)** bölümü çıkar. Program, bağlantıları izleyerek tabandan seçtiğiniz parçaya giden zinciri kendisi bulur.

- **Taban:** sabit bir nesne ya da zemine bağlı parça. Kol serbest duruyorsa zincirin en ağır parçası taban sayılır.
- **Eksenler:** zincirdeki her servo kolu, motor mili, menteşe ve kızak.
- **Uç noktası:** seçtiğiniz parçanın son eksene en uzak yüzünün ortası.

![Servo kolun ters kinematiği: erişim alanı, iskelet ve servoların panelden sürülmesi](../images/world-arm-kinematics.png)

| Bölümde | Ne gösterir |
| --- | --- |
| Servo satırları | Her servonun açısı (90° kurulduğu konum, 0–180° arası) ve ağırlığın o servoya yüklediği torkun kilitlenme torkuna oranı. Menteşe ve kızaklar "serbest" yazar: açılarını fizik belirler. |
| Uç (model) | Açılardan hesaplanan uç noktası (ileri kinematik). |
| Uç (fizik) | Çalışırken fiziğin ölçtüğü uç noktası ve modelle farkı. Fark, eklemlerin esnemesi ve servonun ölü bandı kadardır; servo kolda 0,2–0,3 mm. |
| Tekilliğe uzaklık | %0 olduğunda kol gergin ya da katlanmıştır: ucu bazı yönlere ancak çok büyük açılarla oynatabilirsiniz. %10'un altında uyarı çıkar. |
| Erişim | Ucun servoların bütün açılarında gidebildiği en yakın ve en uzak mesafe. |

**Ters kinematik:**

1. Hedef noktayı milimetre olarak yazın ya da **Sahnede seç** düğmesine basıp sahnede bir yere tıklayın. Nokta, ucun o anki yüksekliğindeki düzlemden alınır.
2. **Çöz** düğmesine basın. Servo açıları bulunur; serbest menteşeler olduğu gibi kalır.
3. Çözümü kullanın:
   - Dünya dururken **Önizle**, servoları bu açılara çevirip kolu sahnede gösterir.
   - Çalışırken **Servoları sür**, servolara bu açıları verir. Bu, sinyal kablosuna servo test cihazı takmak gibidir: yazılımın darbelerinin yerine geçer, servo ise kendi hızı, torku ve beslemesiyle döner. **Yazılıma bırak** komutu geri verir.
   - **Açıları kopyala**, açıları koda yapıştırılacak sabitler olarak panoya alır, servonun bağlı olduğu pinle birlikte (örneğin `const int OMUZ_SERVOSU = 75;   // 74.9° · D9`).

Hedef ulaşılamıyorsa en yakın nokta ve nedeni yazılır, nedeni de ayrıntısıyla: hedef kolun erişim alanındaysa ama bir eksenin sınırı engelse hangi eksen olduğu, oraya hangi açıyla gideceği ve aralığı ("Dirsek servosu oraya ancak 205° ile gider, aralığı 0…180°"); erişim dışındaysa ilk eksenden ne kadar uzakta olduğu ve kolun en çok ne kadar uzandığı; ilk eksene çok yakınsa kolun ne kadar içeri katlanabildiği. Bunun için çözücü hedefi eksenler sınırsızmış gibi bir kez daha çözer. Çözüm sahneyle de denetlenir: kolun hareket eden parçaları (kollar, servolar, uç) şu anki konumdan çözülen konuma giderken her eksen en çok 1° dönecek sıklıkta, kolun dışındaki her nesneye ve zemine karşı sınanır; bir şeye çarparsa hangi parçanın neye, yolun yüzde kaçında ve ne kadar iç içe çarptığı yazılır ("Oraya giderken Kol 1 ile Engel çarpışır (yolun %25'inde, 1.6 mm iç içe)"), çözülen konumun kendisi çakışıyorsa "Bu konumda … çakışır". Kolun kendi tabanı ve parçaları engel sayılmaz; başlangıçta zaten değen bir parça yalnızca daha derine girerse, ucun varış yerinde değdiği yüzey (ucu bir yüzeye koymak) hiç sayılmaz.

Bütün servo eksenleri paralelse (servo kol şablonundaki gibi) uç tek bir düzlemde gezer. Bu durumda hedef o düzleme indirilir. Fark 1 mm'den büyükse bu da yazılır.

**Motorlu eksenler (içe aktarılan robotlar):** URDF ya da xacro ile gelen bir kolun eklemleri motorludur ([Robot tanımları](#robot-tanımları-urdf-ve-xacro)); ters kinematik onları da çözer ve satırlarında bağlantının adı görünür. Dururken **Önizle** kolu çözülen duruşta gösterir, **Motor hedefi yap** çözümü motorların hedefi olarak kaydeder (dünya çalışınca kol oraya gider; geri alınabilir). Çalışırken **Eksenleri sür** motorlara çözülen değerleri verir; her eksen URDF'deki tork ve hız sınırıyla gider, satırda motorun hedefi (→) görünür. Motorlu eksenler koda girmez; **Açıları kopyala** yalnız servolar için çıkar.

Çözümde bir servo kilitlenme torkunun yarısından fazlasını harcıyorsa uyarı çıkar. **Erişim alanını sahnede göster** açıkken şunlar çizilir:

| Renk | Ne |
| --- | --- |
| Mavi noktalar | Ucun gidebildiği yerler |
| Sarı çizgi | Kolun eksenlerden uca iskeleti |
| Turuncu | Hedef |
| Yeşil | Ulaşılan en yakın nokta |

### Tekerlekli aracın kinematiği ve odometri

Tekerlekli bir robotun şasisini seçin (örneğin araba şablonunda plaka). Denetçide **Sürüş kinematiği** bölümü çıkar.

![Mekanum araba yana kayarken: tekerlek hızları, tekerleklerden ve gerçek hız, odometri sapması, sahnede iki yol](../images/world-vehicle-kinematics.png)

Program, millerinde tekerlek olan motorları bulur ve sürüş türünü kendisi tanır:

| Tür | Özelliği |
| --- | --- |
| Diferansiyel (2 tekerlek ve sarhoş teker) | İleri gider ve döner; yana gidemez. |
| Kızaklı (4 tekerlek) | Dönerken tekerlekler yana kayar. |
| Mekanum | Her yöne gider. A tipi tekerlek sağ öne ve sol arkaya, B tipi sol öne ve sağ arkaya gelir; yerleri karışıksa araç yavaş ve kayarak döner, dönme kolu burada yazar. |
| Omni | Her yöne gider. |

İz genişliği, aks aralığı ve tekerlek çapı not olarak yazılır.

| Bölümde | Ne gösterir |
| --- | --- |
| Tekerlek satırları | Çalışırken her tekerleğin dev/dk hızı ve ileri mi geri mi döndüğü. |
| Tekerleklerden | Tekerlek hızlarından hesaplanan şasi hızı ve dönüş hızı (ileri kinematik). |
| Gerçek | Şasinin fizikte gerçekten gittiği hız. Fark büyükse kayma yüzdesi yazılır. |
| Odometri | Tekerlek enkoderlerinden tahmin edilen konum ve yön. |
| Sapma | Tahminin gerçek konumdan farkı ve gidilen yola oranı. |

**Odometriyi sıfırla**, tahmini gerçek konuma getirir. Her çalıştırma da kendiliğinden sıfırdan başlar. **Yolları sahnede göster** açıkken iki yol çizilir:

- turuncu: tahmin edilen yol;
- yeşil: gerçek yol.

Düz zeminde iki tekerlekli araba 46 cm'lik bir yayda yolun %1'inden az sapar. Tekerlek patinajı, kızaklı dönüş ve tümsekler sapmayı büyütür, gerçekte olduğu gibi.

**Ters kinematik:** istediğiniz ileri hızı, (mekanum ve omni için) yana hızı ve dönüş hızını yazın. Her tekerleğin dev/dk olarak ne kadar ve hangi yöne dönmesi gerektiği hemen altında görünür. Dönüş yarıçapı da yazılır. Kızaklı araçta dönüşün tekerleklerin hesapladığından yavaş olacağı ayrıca belirtilir.

### PID ayarlayıcı: motorun hız döngüsü

Bir DC motoru seçin. Denetçide **Hız kontrolü → PID ayarlayıcı…** düğmesine basın ya da sahne ağacında motora sağ tıklayın. Ayarlayıcı kendi penceresinde açılır.

Deneyler dünyanın bir kopyasında yapılır: yazılım çalışmaz, fizik tamdır. Motorun yükü, ona taktığınız tekerlek ve sürdüğü araçtır. Birimler yazılımınızdakiyle aynıdır: komut PWM (0–255), hız çıkış milinin dev/dk'sı.

![PID ayarlayıcı: adım testi ve model, seçilen kuralın modeldeki ve gerçek fizikteki yanıtı, PWM komutu](../images/world-pid-tuner.png)

1. **Adım testi:**
   - Besleme gerilimini (dünyadaki pilden kendiliğinden alınır) ve test PWM'ini girin, **Adım testini çalıştır**'a basın.
   - Duran motora PWM birden verilir ve hız oturana kadar ölçülür.
   - Ölçümden birinci dereceden ölü zamanlı bir model çıkarılır (Smith'in iki nokta yöntemi). Kazanç (K), zaman sabiti (τ) ve ölü zaman (θ) yazılır, model ölçümün üstüne çizilir.
2. **Kural:**
   - Yazılımınızda PID'in çalıştığı periyodu girin; yarım periyot ölü zamana eklenir.
   - İsterseniz kapalı çevrim zaman sabitini (τc) ve denenecek hızı da girin.
   - Dört kural listelenir. Her birinin kazançları (Kp, Ki, Kd) ve modelde öngörülen yükselme, aşma ve oturma süreleri görünür:

     | Kural | Ne zaman |
     | --- | --- |
     | SIMC (PI) | Çoğu motor hız döngüsü için ilk seçim |
     | IMC (PID) | Ölü zaman belirginse |
     | Ziegler–Nichols | Klasik, agresif |
     | Cohen–Coon | Ölü zaman büyükse |

3. **Gerçek fizikte dene:**
   - Seçtiğiniz kazançlar, kopyaladığınız kodla aynı ayrık PID olarak fizikte çalışır: ölçümün türevi, çıkış sınırı ve sınırda integralin durması (anti-windup).
   - Modelin öngördüğü yanıt ile fizikte olan aynı grafikte görünür, sayılarla karşılaştırılır.
   - PWM çoğu zaman sınırdaysa ya da fizikteki aşma modelden çok fazlaysa nedeni yazılır.
4. **Kodu kopyala:** kazançlar, periyot ve sınırlarla birlikte Arduino'ya yapıştırılacak bir `pidStep(setpoint, y)` işlevi.

**Konum döngüsü (enkoderli motor, DC servo):** pencerenin üstündeki seçimden **Konum döngüsü**'nü seçin. Adım testi aynıdır; model hızı verir, konum onun integralidir.

- Kurallar SIMC'nin tümleyen süreç kurallarıdır:

  | Kural | Ne zaman |
  | --- | --- |
  | SIMC (PD) | İlk seçim: aşmasız ve hızlı |
  | SIMC (PID) | Yük çekiyorsa (kol, yerçekimi): kalıcı hatayı kapatır |
  | SIMC (PID), yumuşak | Sürtünme ve boşluk varsa |

- Ayar noktası derecedir (boş: 90°). Fizikte açı enkoder gibi sayılır, tur aşınca da sürer.
- Konum döngüsü motoru iki yönde sürer: **İki yönlü sürücü** açık kalır.
- Kopyalanan kodda `y`, enkoderden okunan açıdır. Dönen değerin işareti yönü, büyüklüğü PWM'i verir.

## Fizik ve ortam

Her nesnenin denetçisinde **Fizik** bölümü:

- **Sabit:** nesne zemine veya masaya sabitlenmiştir, hareket etmez.
- **Malzeme:** fiziğin bildiği her malzeme: PLA, PETG, ABS, PET, Naylon, PTFE, Akrilik, Alüminyum, Çelik, Bakır, Kurşun, Karbon, Ahşap, Kontrplak, Balsa, MDF, Karton, Kauçuk, FR4, Köpük (EPS), Cam, Beton, Seramik. Sürtünme ve sekme malzemeye göre değişir. Listenin altındaki kart malzemenin sayılarını gösterir: yoğunluk, elastisite modülü, akma dayanımı, ısı iletimi, özgül ısı, ışınım ve yumuşama/erime sıcaklığı.
- **Malzeme editörü:** kartın bir satırına tıklamak (ya da hiçbir şey seçili değilken denetçideki **Malzemeler**) editörü o özellikte açar. Solda projenin malzemeleri ve kütüphane, ortada eğri, sağda değerler. **σ–ε** sekmesinde gerilme–şekil değiştirme modeli çizilir: akmaya kadar doğrusal, sonra çekme dayanımına ve kopma uzamasına doğrusal pekleşme. Akma ve çekme noktaları sürüklenir ya da sağda yazılır. **CSV içe al…** ölçülmüş mühendislik eğrisini (uzama, gerilme; başlıkta `%`, `‰` ya da `µε` ve birim: Pa, kPa, MPa, GPa, N/mm², kgf/mm², psi, ksi, bar; bilinmeyen birimli tablo okunmaz) okur ve uydurur: E ilk doğrusal kısmın eğiminden, akma %0,2 ötelemeyle, çekme en yüksek gerilmeden, kopma son uzamadan. Sapma eğrinin altına yazılır. **S-N** sekmesi yorulma eğrisini log eksenlerde çizer. Ölçülmüş noktalar (çevrim, genlik) Basquin σa = σ'f·(2N)^b ile uydurulur ve yorulma hesabı bu eğriyi kullanır. Ölçüm yoksa 10⁷ çevrimdeki nokta sürüklenir. **Sıcaklık** sekmesi E'yi ve akmayı sıcaklığa göre çizer; içe alınan tablo (°C, E GPa, akma MPa; başlığında K, °F ya da başka bir gerilme birimi de olabilir) onların yerine geçer. Kopma uzaması %5'in altındaki malzemenin **Basma dayanımı** da yazılır; yazılmazsa kopyalandığı malzemenin basma/çekme oranı geçer. **Weibull modülü** dayanımın parçadan parçaya ne kadar dağıldığını söyler (cam 7, beton 24): küçükse küçük bir parça büyüğünden daha çok taşır. Kütüphane malzemesi değişmez: **Projeye kaydet** bir kopyasını projeye ekler, nesne onu malzeme listesinin başında bulur. Katı cisim, esnek gövde, FEM, ısı ve yorulma onun değerlerini kullanır. Temas, sürtünme, ıslanma ve elektrik iletimi kopyalandığı malzemeninkidir.
- **Doluluk (%)** ve **Kütle (g, 0 = otomatik)**.
- **Gelişmiş fizik** (kullanılınca açık gelir): **Kinematik** işaretli parçayı yerçekimi, kuvvetler, çarpmalar ve eklemler itmez; verilen **Hız (m/s)** ve **Dönüş (°/s)** ile (dünya eksenlerinde, ya da bir davranışın `SetVelocity` ile verdiğiyle) gider ve önündekini sonsuz ağırmış gibi iter: asansör, piston, taşıyıcı tabla. Sabit parçalar ve duvarlar onu durdurmaz; uyuyan bir parçaya değince onu uyandırır. **Kütle merkezini elle ver** kütle merkezini parçanın kendi çerçevesinde (mm) verir: gizli bir pil ya da karşı ağırlık; parçanın şekli yerinde kalır, ağırlık merkezi ayağının dışına çıkan parça devrilir. İşaretlenince şeklin verdiği değerle başlar. **Eylemsizliği elle ver** parçanın eksenleri çevresindeki eylemsizlik momentlerini (g·cm², kütle merkezinden geçen eksenlere göre) verir: ölçülmüş ya da CAD'den alınmış değerler. **Ara değerleme** parçanın 1 ms'lik fizik adımları arasında nasıl çizildiğidir: **Ara değerle** (varsayılan) son iki adımın arasından çizer, akıcıdır ve en çok bir adım geridedir; **Öngör** hızı ve dönüşüyle karenin zamanına kadar ilerletir, geride kalmaz ama bir çarpmadan bir adım önce görünebilir; **Yok** son adımı olduğu gibi çizer. Yalnız görüntüdür: fizik, sensörler ve betikler adımın kendi konumunu okur. **Doğrusal sönüm** ve **Açısal sönüm** hızın ve dönüşün saniyede ne kadarının söndüğüdür (1/s; 2 yazınca hız bir saniyede yaklaşık yedide birine iner): yağlı bir kızak, sıvı içinde hareket, bir fren. **Konumu dondur X · Y · Z** parçayı o dünya ekseni boyunca sabit tutar (örneğin Z: düşmez ama kayabilir), **Dönüşü dondur** o eksen çevresinde döndürmez. Kısıtlar temas ve bağlantı kuvvetlerine de uygulanır.

**Görünüş ve yüzey** bölümü (gövdeler ve içe aktarılan modeller):

- **Renk:** hazır renk kutularından birine tıklayın, **Renk kodu**na `#RRGGBB` yazın ya da **Malzeme rengi** ile malzemenin kendi rengine dönün.
- **Yüzey:** mat boya, parlak boya/vernik, parlatılmış metal, fırçalanmış metal, siyah eloksal, oksitli/paslı, ahşap damarı, karbon örgü, kraft kâğıt, kauçuk kaplama, 3B baskı katmanları. Doku gerçek ölçekte çizilir (0,2 mm baskı katmanı, 2×2 dimi karbon örgü…). GPU çizicisinde her yüzeyin ölçülmüş pürüzlülüğü ve metalliği vardır (fırçalanmış metal 0,38 ve metal, parlak boya 0,22, mat boya 0,85), dokusunun deseni de kabartma olarak ışığı büker: baskı katmanlarının oyukları, fırça çizikleri, ahşabın yıllık halkaları ışıkta görünür. Yüzey yalnız görüntü değildir: ısıl ışınımı (ε) belirler. Parlatılmış alüminyum (ε 0,05) ısısını çok az ışınımla verir, siyah eloksal (ε 0,85) çok daha hızlı soğur. Isı ağı, soğuma ve ısı kamerası bu değerle hesaplanır. Örnek: **Malzeme ve yüzey vitrini** şablonu.

![Malzeme ve yüzey vitrini: ahşap, karbon, fırçalanmış alüminyum, pas, kraft, kauçuk, PLA baskı](../images/world-surfaces.png)

![180 s sonra ısı kamerası: parlatılmış blok hâlâ sıcak, siyah eloksal blok soğumuş](../images/world-surfaces-thermal.png)

**Ortam** sekmesi:

- **Yerçekimi:** Dünya 9.81, Ay 1.62, Mars 3.71, Jüpiter 24.8, Sıfır yerçekimi.
- **Fizik adımı** (sahne ağacının **Ortam** bölümünde): **Sabit** her gövdeyi aynı alt adımla yürütür (öntanımlı, sonuçlar her zamanki gibi). **Uyarlanabilir** her gövdeye kendi hata tahmininin izin verdiği alt adımı verir: çarpmadan sonra adım incelir (20 µs'ye kadar), serbest uçan bir gövde daha uzun adım atar; değen ve bağlı gövdeler en çok 0,5 ms'de kalır. **Tolerans** (mm/s) bir gövdenin bir saniyede biriktirebileceği hızdır; küçüldükçe adımlar incelir. Çalışırken performans figürleri son adımın en ince ve en kaba alt adımını ve kalan en büyük hatayı gösterir. Ayrıntı: [Mekanik](../fizik/02-mekanik.md).
- **Ortam sıcaklığı**, **zemin genişliği / derinliği**, **zemin sürtünmesi (μ)**, **çevre duvarları**.
- **Engel ekle** / **Engelleri temizle**.
- Hava, rüzgâr, türbülans ve kuvvet alanları: bkz. [Fizik betikleri (SDK)](../gelistirici/SDK.md).
- **Akış kutusu (CFD):** **+ Akış kutusu** dünyaya kararlı bir akış kutusu koyar: görünümün baktığı yerde, zeminde 200 × 40 × 40 mm, x− yüzünden 0,02 m/s hava girer (kanalda Re ≈ 53), x+ yüzünden çıkar. Kutu görünümde mavi kenarlarıyla, giren yüzleri okla çizilir. **Köşe 1** ve **Köşe 2** kutunun iki karşı köşesidir (mm). **Hücre (mm)** 0 iken en dar kenarın on altıda biridir; altında hücre boyu ve hücre sayıları görünür. **Akışkan** hava, su ya da yoğunluğu ve viskozitesi yazılan özel bir akışkandır. Altı yüzün her biri **Duvar**, **Basınç** (Pa) ya da **Hız**dır (kutuya giren hız, m/s). **+ Katı bölge** ve **+ Gözenekli bölge** kutunun içine bir kutu koyar (gözenekli bölgenin direnci μ/K, Pa·s/m²). **Dünyanın parçaları akışta katı** açıkken dünyadaki parçalar akışı keser. İki z yüzü birlikte **Periyodik** olabilir (uzun bir cismin bir dilimi). **Zamanda izle (s)** 0'dan büyükse akış geliştikten sonra o süre izlenir: sonuçta katıların koparttığı girdapların frekansı, Strouhal sayısı, basınç düşümünün salınımı ve ölçüm noktasındaki dik hızın grafiği görünür. **Çöz** akışı arka planda kafes Boltzmann yöntemiyle oturana dek çözer, **Durdur** keser. Sonuçta her açık yüzün debisi (L/s, kutuya giren) ve ortalama basıncı, açık yüzler arasındaki basınç düşümü, en yüksek hız, Reynolds sayısı ve hücre boyu vardır. Grafik x boyunca ortalama basıncı ve debiyi gösterir. Kurulum dünyanın dosyasında saklanır; API'de `world.edit`'in `flow_box`'ı onu kurar ve değiştirir, `cfd.solve` aynı biçimde çözer.

Servolar devreden gelen darbe komutunu okur; kolun açısı ve çektiği akım devreye geri döner. DC motorlar devrenin hesapladığı hızla döner; mile binen yük motora geri yansır. Sert çarpmalar ve kopan bağlantılar **Olaylar** sekmesine yazılır. Hava sürüklemesi yüz yüz etkir: bir parçanın bağlı başka bir parçanın örttüğü yüzü havayı görmez ([Aerodinamik](../fizik/04-aerodinamik.md)).

## Isı kamerası

**Görünüm → Isı kamerası (dünya)** modelleri gerçek bir ısı kamerası gibi sıcaklığa göre renklendirir (demir paleti). Fare bir parçanın üstündeyken o noktanın sıcaklığı ve parçanın düğümleri (TT motorun sargısı, gövdesi, dişli kutusu) görünür. Birbirine bağlı ya da vidalı parçaların arasındaki ısı yolları turuncu çizgilerle çizilir: çizgi sıcak parçadan soğuğa gider, ucundaki nokta soğuk parçadadır, ısı akışı arttıkça kalınlaşır (10 mW'tan azı çizilmez). Fare bir parçanın üstündeyken bağlı olduğu parçalara giden ısı da watt olarak yazar. Matematiği: [Isı](../fizik/03-isi.md).

Devredeki parçaların (direnç, regülatör, MOSFET, sürücü, step motor) kendi sıcaklığı dünyanın ısısıyla birdir:

- Parçanın ortamı, durduğu düğümün sıcaklığıdır: kendi gövdesi ya da üstünde durduğu kart.
- Veri sayfasındaki ısıl direncinden yalnız düğümün durgun havada modellemediği payı kendinde tutar; havaya, suya ve bacaklarına giden yolu düğüm modeller.
- Düğüm de durgun havada en iyi soğuyan parçasının veri sayfasının söylediği kadar soğur. Yüzeyinin yetmediğini bacakları, kartı ya da bağlantısı taşır; rüzgâr, pervane akımı ya da sıvı bunun üstüne soğutur.

Sonuç olarak tek başına duran 2 W'lık bir direnç durgun havada veri sayfasının sıcaklığına çıkar. Suda ya da rüzgârda daha serin (4 m/s rüzgârda ısınmasının yaklaşık %72'si), sıcak bir komşunun ya da ısınan kartın üstünde daha sıcak çalışır. Güç almayan bir direnç bile vidalı olduğu sıcak bloğun ısısını alır.

Kendi ısıl direnci (`rth`) verilmiş bir motor da (8520: 40 K/W) durgun havada devre modeliyle aynı ısınır: bunun dörtte biri sargıdan gövdeye, kalanı gövdeden havaya. Pervanesinin hava akımı onu ayrıca soğutur. İtki standında tam gazda 1,5 A çeken bir 8520'nin sargısı 100 °C'de dengelenir.

## Sensörler ve ekranlar

Sensörler hazır değer üretmez. Gerçek veri sayfası özellikleriyle dünyayı ölçerler: ışın atarlar, zemine bakarlar, gövdenin hareketini alırlar. Sonra kendi gürültülerini ve hatalarını eklerler. Hepsi **Parçalar** sekmesindedir.

Bir tasarımın kartındaki sensör de dünyayı ölçer: kartla birlikte hareket eder, ayak izinin durduğu yerden ve döndüğü yöne bakar. LiDAR, kamera ve çizgi dizileri karta yalnız soketiyle bağlanır ve nerede durduklarını çizim söylemez. Onları dünyaya ayrı parça olarak koyup karta kabloyla bağlayın.

| Sensör | Ne ölçer | Nasıl hesaplanır | Hata ve sınırlar |
| --- | --- | --- | --- |
| **HC-SR04 ultrasonik** | Engele uzaklık | Demetinde (eksenin 19° yanında yarı güçte) yankısı duyulan en yakın şey: yüzeyi sensöre bakan cisim, su ya da kumaş. Demetten çok eğik bir duvar ile çok ince ve uzak bir direk ya da top yankı vermez; sensörün kendi montajı sayılmaz. Devre sayfasında çalıştırılan aracınki de böyle duyar | Yankı süresi havanın sıcaklığındaki ses hızından; 2 cm–4 m, menzil dışında 38 ms; ölçüm başına σ 1,5 mm titreşim; 450 µs gecikme |
| **Çizgi sensörü** (TCRT5000, QRE1113, TCRT/QTR dizileri) | Zemindeki çizgi | Kızılötesi LED ve fototransistör: zeminin dağınık yansıtması, parlak bantta ayna yansıması, güneş ve lamba ışığı. Fototransistör devrede gerçek akım kaynağıdır, doyuma girer | Yükseklikle sinyal değişir (TCRT5000'de tepe 2,5 mm, 0,2–15 mm). Mat siyah bant ≈ %6 yansıtır. Zeminin başka malzemeden yaması ve arazinin boyalı katmanı kendi ışığını geri verir. Montajdaki araçta modül kendiliğinden yerden 4 mm yukarıda durur. Basit **TCRT5000 Çizgi Sensörü Modülü**'nün gözü bileşen yüzündedir (+Z): çizginin üstüne ters asılır |
| **LiDAR** (A1 sınıfı, LD06 sınıfı) | 360° mesafe taraması | Her örnekte sahneye ışın atılır; tarama hızı ve örnek sayısı veri sayfasından | A1: 8000 örnek/s, 5,5 Hz, 0,15–12 m, ≈ %1. LD06: 4500 örnek/s, 10 Hz, 0,02–12 m, ±45 mm. Koyu yüzey daha kısa menzil verir. LD06 noktalarını TX pininden 230400 baud'da kendi paketleriyle yayınlar: bir kartın UART'ı onları telden okur (`UartPinTests`: 1 m'deki duvar 899 mm, 447 paketin hepsi CRC'den geçer). A1, RX pininden 115200 baud'da RPLIDAR isteklerini alır: `A5 20` (SCAN) yanıt tanımlayıcısıyla başlayıp her ölçümü 5 baytlık düğümle yollar (standart taramada 2000 ölçüm/s), `A5 25` durdurur; GET_INFO, GET_HEALTH, GET_SAMPLERATE yanıtlanır (`UartPinTests`: 1 s'de 2002 düğüm, 6 tur, duvar 900 mm). EXPRESS_SCAN (`A5 82 05 kip …`) Express kipinde (1) 84 baytlık kapsüllerle saniyede 4000, Boost kipinde (2) 132 baytlık kapsüllerle saniyede 8000 ölçüm yollar; GET_LIDAR_CONF (`A5 84`) üç kipi, örnek sürelerini (500/250/125 µs), 12 m menzili, yanıt türlerini (81/82/84), adlarını ve tipik kipi (Boost) verir, firmware 1.29'daki gibi. A1 bir üçgenleme tarayıcısıdır: lazeri eksenden 24 mm kaçık ve taretin 8° gerisine bakar, yani bir noktanın açısı taretin açısından mesafeye göre 2,5° (25 cm) ile 7,8° (8 m) arası geride kalır. Express kapsülü bu farkı her nokta için taşır, Boost kapsülü onu Slamtec sürücüsünün formülüne bırakır. `RplidarModeTests` üç kipi Slamtec SDK'sının kendi çözme koduyla (satır satır aktarılmış) okur: önündeki duvarın noktaları ±40°'de x = 899–900 mm, saçılma ≈ 9 mm (A1'in %1'lik gürültüsü). Fark Slamtec'in formülünden en çok 0,05°. ESP32'de de: Boost'ta 3744, Express'te 1920 nokta (yarım saniyede), sağlama hatası yok. Modül araçta ve tek başına bir devrede de aynı çalışır: araçta güvertenin ortasının üstünde durur ve arenayı kendi yüksekliğiyle görür, masada döner ve paketlerini dönüşsüz yollar |
| **IMU** (MPU-6050, GY-521) | İvme ve açısal hız | Gövdenin fizikteki gerçek hareketinden özgül kuvvet ve dönme hızı alınır | Açılışta sapma, yavaş sapma kayması, beyaz gürültü (400 µg/√Hz, 0,005 °/s/√Hz), sayısal alçak geçiren süzgeç |
| **GPS** (NEO-6M, NEO-M8N) | Konum, hız | Ortamın coğrafi konumundan; NMEA çıkışı | CEP 2,5 m (M8N: 2,0 m), gökyüzü görüşüne göre büyür; soğuk başlatma 27 s, sıcak 1 s; en çok 5 Hz (M8N: 10 Hz); çözüm 80 ms öncesini anlatır (o çağla damgalı) |
| **Pusula** | Manyetik yön | Dünya'nın alanı ve bulunduğu yerde dünyanın kendi alanı (mıknatıslar, bobinler, akım taşıyan kablolar), gövdenin yönü | Sert demir sapması; eksen başına 2 mG gürültü tabanı; kazanca göre 0,73–4,35 mG/LSB çözünürlük ve ±0,88–8,1 G aralık; duyarlılık °C başına −%0,3 |
| **Hall sensörü** (SS49E) | Manyetik akı yoğunluğu | Aynı alanın yazılı düz yüzünden (+Y) geçeni | Alansızken beslemesinin yarısı, 5 V'ta 1,4 mV/G (besleme oranlı), ±1000 G ötesinde doyar |
| **Barometre** (BMP280, MS5611) | Basınç, yükseklik | Dünyanın havası (deniz seviyesi basıncı ve rakımı), sensörün yüksekliğinde, standart atmosferle (ISA), su altındaysa üstündeki su da; sıcaklığı üzerinde durduğu nesnenin | Veri sayfalarına göre: ölçüm 5,5 … 37,5 ms (BMP280) ya da 0,5 … 8,2 ms (MS5611) sürer, bitmeden okuyan program bir öncekini alır; BMP280'in süzgeci, bekleme süreleri ve gürültüsü (×1'de 3,3 Pa, ×16'da 1,3 Pa); I²C ve SPI |
| **Sıcaklık** (NTC termistör, LM35, TMP36) | Sıcaklık | Üzerinde durduğu nesnenin ısı ağındaki sıcaklığı: sıcak bir bloğa vidalı NTC blokla ısınır, devre kartındaki kart kadar sıcaktır. Masada ve araçta: parçaya kendi sıcaklığı verilmediyse odanınki | LM35 10 mV/°C (0–150 °C), TMP36 500 mV + 10 mV/°C (−40…125 °C); NTC'nin boncuğu durgun havaya 2 mW/K verir ve 7 s geriden izler, 90 °C'lik bloğa epoksiyle yapışıkken 87 °C okur |
| **LDR** | Aydınlık | Yüzüne (+Z) düşen ışık: odanın ışığı, çevresindeki yüzeylerin yansıttığı, dünyadaki LED ve lambalar (ışın açısı, gölge, zeminden yansıma) | CdS hücresi ışığa 20 ms, karanlığa 30 ms'de döner; kapalı kutunun altında karanlık |
| **PIR** (HC-SR501) | Hareket | Görüşündeki (+Z, 110°, 7 m) sıcak cisimlerin hareketi: sıcaklık farkı × görünen alan × açısal hız | Açılışta 60 s ısınma, 5 s yüksek (hareket sürerse uzar), sonra 2,5 s kör; oda sıcaklığındaki cisim ve duran cisim görünmez |
| **Ses modülü** | Ses | Dünyanın sesi: motorlar, step motorlar, fanlar, pervaneler, dişliler, buzzer'lar (10 cm'de 85 dB, 2,3 kHz) ve çarpmalar; uzaklık iki katına çıktıkça 6 dB az | Ön yükselteçsiz elektret, 28 mV/Pa: çıkış ses dalgasının kendisidir, kartın ADC'si onu örnekler |
| **IR engel modülü** | Engel | LED'lerinin baktığı yöne (+X, pimlerinin karşısı) ışın: yüzeyin yansıtması / uzaklığın karesi | Beyaz kâğıdı 15 cm'den, siyah kauçuğu 3,6 cm'den görür; engel varken LOW |
| **Toprak nem probu** | Nem | Bıçağının son 6 cm'sinin (+X ucu) daldığı sıvının ya da toprağın iletkenliği, 10 kΩ bölücüde | Musluk suyunda beslemenin ≈ %35–45'i, deniz suyunda ≈ %1, yağda ve havada %100 |
| **İvmeölçer ±200 g** (ADXL375) | Kalkış ve çarpma ivmesi | Gövdenin gerçek ivmesi (duran gövdede 1 g, düşende 0) | 49 mg/LSB, 13 bit; sıfır kayması ±400 mg, sıcaklıkla ±10 mg/°C; veri sayfası gürültüsü |
| **Derinlik** (MS5837) | Su basıncı, derinlik | p = p_atm + ρ·g·h: açık suda dalgasıyla, kaba dökülmüş suda üstünde duran sütunla | Sıvının yoğunluğu okumayı belirler. Kuru bir teknenin içinde teknenin havası ölçülür |
| **Enkoderli motor** | Dönüş | Motor milinin fizikteki açısı | Darbe sayısı motor modelinden |
| **Kamera** | Görüntü | Aşağıya bakın | |

**Toprak ve kum.** Gevşek zeminler (kum, nemli kum, çakıl, kil, çamur, çim) çalışmada değişir. Tekerlek Bekker'in bağıntısıyla batar ve izini bırakır; aynı yükle ikinci geçiş daha derine batmaz. Bir gövde zemine taşıyabileceğinden fazla bastırırsa (Terzaghi–Vesić) zemin göçer: kazılan toprak gövdenin önünde küçük kum topakları olarak çıkar. Topaklar her şeyle çarpışır; kova taşır, bıçak iter, eğilen kova döker. Yere oturan topak yeniden zemine katılır ve yığın kendi yığılma açısında durur (kuru kum 34°, nemli 40°). Gevşek zemin üstündeki su toprağın hidrolik iletkenliğiyle içine geçer; nemli kum daha az batar, kil ıslandıkça çamurlaşır, nemli toprak koyu görünür. Toprak nem probunun bıçağı topraktaysa toprağın nemini okur (**Dönme**'nin Y'si 90° iken bıçak aşağı bakar). Çalışma durunca zemin düzenleyicideki hâline döner; betikten `terrain.soil` ve `terrain.wet`.

**Dünyanın sesi.** Her kaynak kendi gücünün küçük bir payını sese çevirir; frekansları kendi mekanizmasından gelir. Fırçalı motor devrinin 6 katında, step motor tam adım hızında, pervane ve fan kanat geçişinde, dişli çifti diş geçişinde ses verir. Bir çarpma, hızının karesiyle büyüyen enerjinin bir payıyla çarpılan parçanın kendi frekansında çınlar; metal uzun, plastik kısa çınlar. Bir tasarım kartının buzzer'ı ve fanı karttaki yerinden, karta telle bağlı motoru kartın bulunduğu yerden duyulur. Hoparlörden duyulan, mikrofon modülünün duyduğu ve `sound.at` ile okunan aynı sestir. Ses serbest alanda yayılır: yansıma ve yankı yok.

**Cam ışığa saydam, sese katıdır.** Cam, saydam akrilik ve PET ışığı geçirir (iki yüzü birlikte 0,92, 0,92 ve 0,89'unu; bir parçanın 0 ile 1 arasındaki `transmittance` ayarı herhangi bir parçaya kendi değerini verir). LiDAR'ın, IR ya da ToF mesafe ölçerin ve derinlik kamerasının ışını açıyla karşılaştığı camdan geçip arkasındakini ölçer; 3° içinde dik gelinen cam ışını ayna gibi geri yollar ve ölçülen o olur. Tarayıcılar camı böyle görür; açıyla yaklaştığı cam kapıya robotun çarpması da bundandır. Kamera camın arkasındakini camın payı kadar sönük görür; ultrasonik sensörün yankısı camdan her açıda döner; gün ışığı pencereden içeri girer. 1 m önde 6 mm'lik cam ve 2 m'de duvarla IR mesafe ölçer cam dikken 0,967 m, cam 20° döndürülmüşken 1,920 m okur; ultrasonik sensör iki durumda da 0,967 m okur. Bir parçanın `reflectance` ayarı (0 ile 1 arası; ayna yaklaşık 0,9) onu ayna yapar: ona açıyla gelen ışın ışığın döndüğü gibi döner ve yoluna devam eder, okunan mesafe yolun tamamıdır; LiDAR aynanın gösterdiğini aynanın arkasında duruyormuş gibi görür. Dik gelen ışında ayna ölçülür.

- **I²C ekranlar** (SSD1306 OLED, 16×2 LCD) kartın yazdıklarını 3D modelin üzerinde canlı gösterir.
- LED'ler ve lambalar yanar; aşırı ısınan parçalar kızarır, bozulan parçalardan kıvılcım çıkar. 3D görünümün çizdiği ışıkla LDR'nin gördüğü ışık aynı modelden gelir: LED'in akımı (darbeyle sürülüyorsa yandığı sürenin payı) ve rengi, ışık akısı, ışın açısı (5 mm dağınık mercek 60°, güç LED'i ve şerit 120°, ampul her yöne).
- Odanın aydınlığı **Aydınlık (lx)** × **Oda ışığı**'dır: oda ışığı kısılınca LDR'ler ve kameralar da karanlığı görür.

### Kamera nasıl çalışır

Kamera (OV7670, OV2640 / ESP32-CAM, 720p USB, Pi kamera v2 / IMX219), sahneyi kendi merceğinden gerçekten görüntüler. Görüntü, sensörün yapacağı işlemlerden sırayla geçer:

1. **Çekim:** Kamera, merceğinin konumundan (nesnenin +X yönüne bakar) ve modelin yatay görüş açısıyla, seçilen çözünürlükte sahneyi çizer. Örneğin OV2640 için 54,5°, IMX219 için 62,2°. Kare tam zamanında çekilir: bir kamera karesinin sırası geldiğinde simülasyon o anda bekler, kare çizilince sürer; kameranın gördüğü (ve kodun onunla yaptığı) bilgisayarın hızına bağlı değildir. Kamera, görünümün 3B kalite ayarından bağımsız olarak hep aynı kaliteyle çizer.
2. **Netlik:** Mercek, odaklandığı uzaklığın önünde ve ardında kalanı bulanıklaştırır (ince mercek yasası). Bulanıklık çemberi f²/(N·(s − f))·|d − s|/d'dir: f odak uzunluğu (sensörün genişliğinden ve görüş açısından), N diyafram (parçanın **aperture** değeri, yoksa modelinki, f/2), s odak uzaklığı (parçanın **focus** değeri; yazılmamışsa hiperfokal uzaklık: bu modüller fabrikada böyle ayarlanır, yarısından sonsuza kadar sensörün iki pikselinden keskin kalır). OV2640'ta hiperfokal uzaklık yaklaşık 0,8 m'dir: 10 cm'deki zemin sensörün on beş kadar pikseli genişliğinde bulanıklaşır. Uzaklık kameranın görüşünden 32 × 24 ışınla ölçülür. Gerçekçilik kapatılırsa (**noise** = false) netlik de kapanır.
3. **Pozlama:** Otomatik pozlama önce örtücü süresini, sonra kazancı ayarlar. Sahne ne kadar karanlıksa görüntü o kadar gürültülü olur.
4. **Gürültü:** Foton atış gürültüsü (piksel kuyusunun doluluğuna göre) ve okuma gürültüsü kazançla birlikte büyür. Değerler modelin piksel boyutundan ve kuyu kapasitesinden gelir.
5. **Hareket:** Kamera dönerken pozlama süresi boyunca bulanıklık oluşur. Yuvarlanan örtücü satırları sırayla okuduğu için hızlı dönüşte görüntü eğilir.
6. **Mercek ve çıkış:** parçanın **k1** ve **k2** değerleri yazılıysa merceğin bozulması görüntüyü büker (eksi k1: fıçı, geniş açılı mercek gibi düz çizgileri dışa doğru eğer; artı: yastık), kenarlarda vinyet oluşur, sonra nicemleme yapılır. Sürücü JPEG istediyse görüntü JPEG'e sıkıştırılır.
7. **Kare hızı:** Sensörün o çözünürlükteki sınırına uyar (OV2640: UXGA'da 15, SVGA'da 30, CIF'te 60 kare/s). Bir ESP32 sürüyorsa DVP bağlantısının sınırı da geçerlidir.

ESP32 taslakları kamerayı gerçek `esp_camera` arayüzüyle kullanır: `esp_camera_init`, `esp_camera_fb_get`, `sensor->set_framesize`. Kamera kart tarafından beslenmiyorsa başlatma hata döndürür. Başsız koşum ve Devre sayfasındaki koşu da taslağın karelerini çizer, düz renk ve gölgeyle: aracın kamerası arenayı, tek başına bir devreninki boş bir ufku görür. **Sensörler** sekmesi her sensörün son ölçümünü ve kameranın son karesini gösterir.

**Sensör verisini kaydet (CSV)** anahtarı açıkken çalışma boyunca her sensörün her ölçümü bir tabloya yazılır. Sensörün ölçtüğünün yanında simülasyonun bildiği gerçek değer durur (IMU'nun gerçek ivmesi ve dönüş hızı, GPS konumunun gerçek hatası, çizgi sensörünün altındaki zeminin gerçek yansıtması). Son sütun etikettir: o anda sensörde etkin arıza senaryosu ya da `normal`. Dünya durunca tablolar **Belgeler\RobotWin\Sensör kayıtları\&lt;dünya&gt;-&lt;zaman&gt;** klasörüne sensör başına bir CSV ve bir README olarak yazılır; **Klasörü aç** onu açar. Füzyon ve arıza tespiti denemeleri için etiketli veri böyle aynı koşudan çıkar.

**Sıcaklık sensörleri de etkiler.** Ortam sıcaklığı (Ortam → Ortam sıcaklığı) havanın yoğunluğunu ve ses hızını belirler: HC-SR04'ün yankısı 0 °C'de 331, 40 °C'de 355 m/s ile döner; 58 µs/cm ile bölen bir taslak 1 m'yi soğukta 104, sıcakta 97 cm okur. IMU'nun sıfır noktaları ve duyarlılığı çipin sıcaklığıyla kayar; her çipin katsayısı kendinedir. Çip, takıldığı yerin sıcaklığından kendi ısısıyla birkaç dakikada yaklaşık 3 °C ısınır: açılışta yapılan jiroskop kalibrasyonu ilk dakikalarda ve yanındaki motor sürücü kartı ısıttığında kayar. MPU-6050'nin TEMP_OUT yazmacı ve Sensörler kartı çipin sıcaklığını gösterir; CSV kaydında `chip_temp_c` sütunu vardır. Pusulanın duyarlılığı °C başına %0,3 düşer, çizgi sensörünün fototransistörü de kendi sıcaklığını izler.

**Duruş füzyonu karşılaştırması** anahtarı açıkken dünyadaki ilk IMU'nun (ve varsa pusulanın) ölçümleri dört duruş kestiricisinden aynı anda geçer: yalnız jiroskop tümlemesi, tümleyen süzgeç, Mahony ve Madgwick. IMU kartı her birinin eğim hatasını (gerçek ve kestirilen düşey arasındaki açı) ve yön hatasını, anlık ve koşu boyunca RMS olarak gösterir. Filtreler sensörün gerçek gürültüsünü, sapmasını, sıcaklık kaymasını ve arıza senaryolarını görür; gerçek duruşu simülasyon bilir. Kayıt da açıksa `fusion_<IMU>.csv` her filtrenin roll/pitch/yaw değerlerini ve hatalarını gerçeğin yanında yazar. Mahony'nin integral terimi jiroskop sapmasını da kestirir.

![Ultrasonik sensör ve engel](../images/world-sonar.png)

## Kumandalar, radyo ve USB

![ESP32 ve PS5 kumandalı araba](../images/world-ps5-car.png)

**Parçalar → Kablosuz ve USB** kategorisinde: DualSense (PS5), DualShock 4 ve Xbox kumandaları, **Bilgisayar + USB kablosu**, **Wi-Fi Modem (2.4 GHz)**, **İnternet Sunucusu**, **BLE Beacon Etiketi**, **IR Kumanda (NEC, 21 tuş)**, **TSOP38238 IR Alıcı**, **HC-05 / HC-06 Bluetooth Seri Modül**.

### HC-05 Bluetooth seri modülü

Modülün VCC'si 3,6–6 V ister (üstündeki regülatör mantığı 3,3 V yapar), GND ortaktır. Kartın TX'i modülün **RXD**'sine, modülün **TXD**'si kartın RX'ine bağlanır (Uno'da D1 → RXD, D0 ← TXD ya da SoftwareSerial pinleri; ESP32'de Serial2). Modül, **Bluetooth adı** ile (varsayılan HC-05) görünür bir köledir: bir ESP32'nin `BluetoothSerial`'ı onu adıyla bulur. Bağlıyken RXD'ye gelen her çerçeve havadan ana cihaza gider, ondan gelenler TXD'den bit bit (**Baud hızı**, varsayılan 9600, 8N1) çıkar; **STATE** bağlıyken HIGH'tır. Akımı durumuna göredir: bağlantı beklerken yaklaşık 35 mA, bağlıyken 8 mA (regülatörü sayesinde VCC'den bağımsız). VCC 3,6 V'un altına inerse modül kapanır, bağlantı kopar. Doğruluğu: TXD'si RXD'sine kablolu bir modüle ESP32'den gönderilen 8 karakter 24 ms'de geri döner (9600 baud'da çerçeveler ve her yönde bir bağlantı olayı; `Hc05Tests`).

**AT komut kipi:** **EN** (KEY) açılışta HIGH ise (örneğin kartın 3V3'üne bağlı) modül AT kipinde başlar: ayarı ne olursa olsun 38400 baud, görünür değildir ve her satırı CR LF ile biten komutlara veri sayfasındaki gibi yanıt verir (yalnız LF ile biten satıra yanıt yoktur; seri monitörde "Both NL & CR" gerekir). `AT`, `AT+NAME=…`/`AT+NAME?`, `AT+UART=9600,0,0`/`AT+UART?`, `AT+ROLE=0|1`, `AT+PSWD=…`, `AT+CMODE=0|1`, `AT+BIND=98d3,31,fd1234`, `AT+ADDR?`, `AT+VERSION?`, `AT+STATE?`, `AT+ORGL`, `AT+RESET`, `AT+INIT`, `AT+INQ`, `AT+LINK=…` ve hata kodları (`ERROR:(0)` bilinmeyen komut, `ERROR:(12)` geçersiz baud…). Ayarlar modülün flash'ında kalır: dünya durunca nesnenin özelliklerine yazılır, bir sonraki çalıştırmada modül onlarla açılır. Aynı ayarlar inceleyicide de vardır: **Rol** (0 köle, 1 ana), **Eşleşme PIN'i**, **Çerçeve**, ana için **bağlanma** (0: **bağlı adres**, 1: herhangi bir köle).

**Ana rol:** Rolü 1 olan bir HC-05 açılınca kendisi bağlanır: CMODE 1'de sorgulamayla bulduğu ilk köleye (1,28 s), CMODE 0'da bağlı adrese (sayfalama, 0,16 s); bağlantı koparsa yeniden dener. Kölenin PIN'i ananınkiyle aynı olmalıdır, değilse eşleşme reddedilir (olay günlüğünde yazar). Bir ESP32 `BluetoothSerial` ile ana olduğunda `setPin()` ile verdiği PIN'i verir; vermezse Bluedroid modülün PIN isteğini yanıtsız bırakır ve eşleşme olmaz (çizim `connect()`'te 32 s bekler). Modülün EIR'ı olmadığından ESP32 onu adıyla ancak 20,48 s'lik sorgu bitip adı sorulunca bulur (yaklaşık 21 s); adresiyle bağlanmak (`connect(adres)`) bunu beklemez. İki kartı iki HC-05 ile telsiz seri bağlamak böyle olur. Doğruluğu `Hc05Tests`'te: AT kipindeki yanıtlar, ana-köle bağlanma süreleri (CMODE 1'de sorgulama, CMODE 0'da sayfalama) ve PIN reddi.

### İnternet sunucusu

**İnternet Sunucusu** dünyanın internetindeki bir sunucudur, modemin arkasında durur. Kartlar onu iki modda da modemin ağından (modem yoksa dünyanın sanal ev ağından) görür; bir ESP32'nin kendi erişim noktasının internete çıkışı yoktur.

- **MQTT aracısı** (1883): MQTT 3.1.1; QoS 0, 1 ve 2, saklanan iletiler, `+` ve `#` jokerleri, vasiyet iletisi. PubSubClient gibi kütüphaneler bağlanır, abone olur, yayınlar; bir kartın yayınını öbürü alır.
- **HTTP sunucusu** (80): GET bir yola en son gönderileni (yoksa **HTTP yanıtı**nı), `/time` dünyanın saatini JSON olarak verir; POST ve PUT gövdeyi o yolda saklar.
- **NTP** (123): dünyanın saati. `configTime(0, 0, "pool.ntp.org")` ve `getLocalTime` çalışır.
- **TLS**: MQTT 8883'te, HTTPS 443'te, kendinden imzalı bir sertifikayla (RSA 2048, sunucunun adı içinde). Kart `WiFiClientSecure` ile `setInsecure()` diyerek bağlanır ya da sunucuyu doğrular: denetçide **Sertifikayı kopyala (setCACert için)** sertifikayı çizime yapıştırılacak bir `ROOT_CA` dizisi olarak panoya koyar, `setCACert(ROOT_CA)` ile verilir; kart sunucuya bu adla bağlandığında doğrulama geçer. Sunucunun kimliği (sertifika ve anahtarı) dünyayla kaydedilir, bu yüzden yapıştırılan sertifika sonraki oturumlarda da geçerlidir; sunucunun adı değişince yenisi üretilir. Gerçek yonga derlemesinde el sıkışmayı yazılımın kendi mbedTLS'i yapar; hızlı modda şifreleme atlanır, aynı servise düz bağlanılır.
- **DNS:** modem sunucunun **adını** (öntanımlı `sunucu.robotwin`) onun **adresine** (öntanımlı `10.0.0.1`) çözer. **Tüm adlar bu sunucuya** açıkken her ad, internetteki gibi bu sunucuya gider: `broker.hivemq.com`, `pool.ntp.org` gibi adlar değiştirilmeden çalışır.
- **Gecikme** bir yönde internetin gecikmesidir (öntanımlı 10 ms).
- Dünya çalışırken denetçi bağlı MQTT istemcilerini, yayın, saklanan ileti, HTTP ve NTP istek sayılarını ve sunucunun son günlük satırlarını gösterir; bağlanan ve kopan istemciler **Olaylar**'a da yazılır. **RF** panelinde dünyadaki sunucular trafikleriyle listelenir.

**İnternete bağlı iki kart** şablonunda bir ESP32 saniyede bir sayacı sunucuya gönderir ve saati NTP'den alır, öbürü sayacı okur; iki modda da çalışır.

### Kumanda

1. Kumandayı seçin. Denetçide **Eşleştirme modu (PS + Create basılı)** ile ESP32'yle eşleştirin.
2. **Sanal kumandayı aç (fare / klavye)** ile (ya da **Simülasyon › Sanal kumanda**) ekrandaki kumandayı kullanın (W/S gaz, A/D direksiyon), ya da gerçek bir kumandayı USB veya Bluetooth ile bilgisayara bağlayın. Görünmezse **Kumandaları yeniden tara**.
3. **ESP32'ye uzaklık** kaydırıcısı (simülasyon çalışırken) sinyalin uzaklıkla nasıl zayıfladığını gösterir.
4. **Kumandayı aç/kapat** ve **Eşleşmeyi unut** düğmeleri de buradadır.
5. Bir betik ya da ajan aynı kumandayı API'de `gamepad.set` ile tutar (tetikler, çubuklar ve düğmeler; bir sonraki çağrıya kadar basılı kalır); `analysis.run` `inputs: "session"` ile analiz koşusunu aynı raporlarla aynı anlarda sürer.

ESP32 seçiliyken **Örnek kodu yükle: kumandalı araba (Bluepad32)** hazır bir araba kodu yükler.

### PS5 kumandalı uçak

![Pistin başında PS5 kumandalı uçak: balsa kabin, karbon kuyruk borusu, kanatçıklı kanat, üç tekerlekli iniş takımı](../images/world-ps5-plane.png)

**PS5 kumandalı uçak** şablonu, bir model uçak sahasında asfalt pistin başında duran 1 m'lik bir eğitim uçağıdır. Hiçbir şey betikli değildir: uçağı siz uçurursunuz, fizik ve uçuş kartının yazılımı sonucu belirler.

- **Gövde:** içi boş balsa kabin (kanadın altında vidalı balsa kapak), Ø8 karbon kuyruk borusu, 4° dihedralli Clark Y kanat (dış yarılarında kanatçıklar; onları gövdenin içinde, kanadın tam altında duran bir SG90 burulma çubuklarıyla oynatır), itme çubuklarıyla irtifa ve yön dümenleri.
- **Güç:** 2212 1000KV fırçasız motor, 8×4,5" pervane, 20 A ESC, 3S 850 mAh LiPo. Kütle 402 g; ağırlık merkezi, kurşun konmadan yalnız pilin yeriyle veterin %30'unda.
- **İniş takımı:** çelik tel bacaklar ve alüminyum lama. Tekerlekler akslarında serbest döner; naylon göbeğin çelik tel üzerindeki sürtünmesi de hesaplanır.
- **Uçuş kartı:** ESP32 + MPU-6050, Bluepad32 ile DualSense'i okur. Kod gerçek bir ESP32'de de çalışır (ESP32'yi seçip **Kod**'a bakın).

| Kumanda | Klavye (sanal kumanda) | İşlev |
| --- | --- | --- |
| Options (≡), R2 bırakıkken | Enter | Motoru kurar (ışık çubuğu yeşil, kısa titreşim) |
| ✕ | Space | Motoru kilitler, gaz hemen kesilir (ışık kırmızı) |
| R2 | F | Gaz |
| Sağ çubuk sağ / sol | L / J | Kanatçıklar (yatış) |
| Sağ çubuk geri / ileri | K / I | İrtifa dümeni (burun yukarı / aşağı) |
| Sol çubuk sağ / sol | D / A | Yön dümeni |
| △ | R | **Dengeli** / **Manuel** mod (ışık yeşil / turuncu) |
| Yön tuşu yukarı / aşağı | ↑ / ↓ | Yunuslama trimi (0,5°) |

**Uçmak:** Options ile kurun, R2'yi sonuna kadar basın. Uçak pistte hızlanır; yaklaşık 9–10 m/s'de sağ çubuğu biraz geri çekin, kalkar. **Dengeli** modda çubuk bir açı ister (en çok 45° yatış, 25° yunuslama), bırakınca uçak kendini düzler. Gaz azaldıkça burun kendiliğinden biraz iner, böylece gazı kestiğinizde uçak hız kaybedip düşmez, süzülür (yaklaşık 7 m/s, 6:1). **Manuel** modda çubuk dümenleri doğrudan oynatır.

**Menzil ve arıza modu:** DualSense ile ESP32 arasındaki Bluetooth bağlantısı gerçek bir radyo bağlantısı gibi uzaklıkla zayıflar; açık sahada yaklaşık 90 m'de kopar (**RF** sekmesinde RSSI görünür). Bağlantı koparsa uçuş kartı motoru keser ve uçak burnu hafif aşağıda, 10° yatışla geniş bir daire çizerek süzülür. Kumanda yeniden menzile girince kontrol hemen geri gelir.

**Kamera:** **Sahne + Oyun** görünümünde (G) oyun tarafı **Pilot gözü** ile açılır: bir RC pilotunun gördüğü gibi, kumandanın durduğu yerden uçağa bakar ve uzaklığa göre yakınlaşır. **Takip kamerası** uçağın boyuna göre arkasından izler.

![Takip kamerası: tırmanan uçak, asfalt pist ve çim saha](../images/world-ps5-plane-flight.png)

![Kalkış: uçak pistte hızlanıp havalanıyor, kamera arkasından izliyor](../images/world-ps5-plane-flight-run.gif)

### USB

**Bilgisayar** nesnesini bir karta yöneltip **USB'yi tak** deyin. Kablo takılıyken kart 5 V ile beslenir ve kartın seri portu **Seri monitör** sekmesine bağlanır. **USB'yi çıkar** ile ayırın. API'de aynısını `control.set`, bilgisayarın kimliğiyle yapar: `false` kabloyu çıkarır, `true` takar.

**USB-C şarjlı lityum piller** (**Parçalar → Güç**): USB-C girişli 18650 hücre, 2S 18650 paket (7.4 V) ve sabit 1.5 V veren USB-C AA hücreler. İçlerinde gerçek elektronik çalışır: koruma devresi (aşırı deşarj 2.4 V, aşırı şarj, aşırı akımda keser; boş bir paket ancak şarj cihazı takılınca uyanır) ve sabit akım / sabit gerilim şarj devresi (4.2 V'a kadar 1 A, sonra akım azalır; hücre dolunca durur). 2S paketin şarjı 5 V'u yükseltir ve USB'den 1.7 A çeker. **Bilgisayar + USB kablosu** nesnesini pile yöneltip takın: pil şarj olur, çıkarınca şarj durur.

**Paketin deşarj oranı:** etiketindeki C sayısı ile kapasitesinin çarpımı, bitene kadar verebildiği akımdır (25C × 2,2 Ah = 55 A). Bunu pilin **Sürekli deşarj oranı** kutusuna yazın; 0 ise kimyasının alışılmış oranı alınır (lityum iyon 5C, NiMH 2C, alkalin 0,5C). Arıza tespiti paketi buna göre yargılar.

**Kullanılmış pil:** pilin **Yaşı (gün)** ve **Çevrim sayısı** kutuları koşudan önce yaşadığını verir; kapasitesi azalmış, iç direnci artmış başlar. İkisinden biri 0'dan büyükse **Geçmiş sıcaklık**, **Geçmiş şarj** ve **Çevrim derinliği** de sorulur. İkisi de 0 olan pil yenidir.

### Radyo ortamı

Wi-Fi, BLE ve Bluetooth sinyalleri uzaklıkla, engellerle ve gövdelerle zayıflar. Alttaki **RF** sekmesinde cihazlar, sinyal gücü (RSSI), kanal ve saniyedeki paket sayısı görünür. **Sönümleme**, **Dalgalar** ve **Bağlantı çizgileri** seçenekleri radyo görselleştirmesini açar / kapatır. IR kumanda yalnızca görüş hattında çalışır; tuşları denetçideki **IR kumanda tuşları (NEC)** bölümündedir. Matematiği: [Radyo](../fizik/06-radyo.md).

Hareket eden gövdeler radyoyu fiziğin onları koyduğu yerde ve döndükleri gibi gölgeler (devrilen bir kapı artık aradaki ışını kesmez); cihazlar da yerleriyle birlikte gider. Uzaklaşan bir robot sinyalini kaybeder, kapanan çelik kapı aradaki ışından 20 dB alır. Kayıp malzemeden gelir (adı Türkçe ya da İngilizce olsun):

| Malzeme | Kayıp |
| --- | --- |
| Metal | 20 dB |
| Karbon ve beton | 12 dB |
| Ahşap ve MDF | 4 dB |
| Plastik | 2 dB |
| Su | 20 dB |

## Etkin ve devre dışı nesneler

Denetçide nesnenin adının solundaki kutu **etkin** anahtarıdır (Alt+Shift+A, sahne ağacının sağ tık menüsünde **Devre dışı bırak / Etkinleştir**). Kapalı bir nesne ve üstüne takılı her şey sahneden çıkar, kabloları çizilmez ve çalıştırmada hiç yokmuş gibi davranılır: fizik gövdesi kurulmaz, devreye girmez, sensörleri okumaz. Dosyada kalır; sahne ağacında soluk görünür ve oradan seçilip yeniden açılabilir. Çalışırken değiştirilemez; durdurup değiştirin. **Gizle** ise yalnız görüntüden kaldırır, nesne simülasyonda kalır.

## Kaplamalar

Araç çubuğunda **Görünüm** → **Kaplamalar…** ya da 1 tuşunun solundaki tuş sahne görünümünün kaplamalarını listeler: **İpucu satırı**, **Tutamaç**, **Teknik vurgu**, **Buhar yoğunluğu** (sıvıların havadaki görünmez buharı, her sıvınınki kendi renginde ve açıklamalı; sis bu kapalıyken de görünür), **Sensör kaplamaları** (mesafe sensörlerinin ışınları, kameraların ve lidarların görüş alanları) ve **Izgara**. Her biri ayrı açılıp kapanır; **Hepsini gizle** temiz bir görünüm verir. Seçimler saklanır.

**Seçim süzgeci:** soldaki araç şeridinin altındaki huni düğmesi tıklamanın neyi seçebileceğini seçtirir: **Mekanik** (gövdeler, modeller, şase), **Elektronik** (kartlar, parçalar), **Sensörler**, **Kablolar**. Süzülen nesneye tıklayınca arkasındaki seçilir; kalabalık bir robotta kabloları ya da şaseyi geçip bir sensörü seçmek böyle kolaylaşır. Süzgeç açıkken düğme vurgulu durur ve seçiminiz saklanır; **Hepsi** süzgeci kaldırır.

**Teknik vurgu** seçtiğiniz nesnenin neye bağlı olduğunu üstünde gösterir: kabloları vurgu renginde ve biraz kalın, her bağlantısı turuncu bir noktayla (bağlantı noktası) ve menteşe ya da kızakta döndüğü veya kaydığı eksenle (sınırı varsa kesikli çizgiyle ne kadar gidebileceği: menteşede açı aralığı eksenin çevresinde bir yay, kızakta kayma aralığı eksen boyunca; yay parçanın yerleştirildiği yönden ölçülür ve parçayla dönmez), ağırlık merkezi teknik çizimdeki simgesiyle (iki çeyreği koyu daire; fiziğin hesapladığı yerde). Servo ve motorlarda çıkış milinin ekseni de çizilir; dünya çalışırken milin çevresindeki oklu yay torkun hangi yöne döndürdüğünü gösterir, değeri etikette "τ … N·m" olarak yazar. Nesnenin hemen üstündeki küçük etiket adını, kütlesini, kablo ve bağlantı sayısını, dünya çalışırken de hızını yazar. İşaretler her zaman görünür: parçanın içinde ya da tutamacın arkasında kalmaz.

Sahne görünümünün üstünde **kaplama panelleri** durur:

- **Araçlar:** Q W E R tutamaçları; Y ve T tek düğmede.
- **Izgara ve yakalama:** yakala (mıknatıs), taşıma adımı ve tam pencere.

Bir panel **≡** tutamağından sürüklenir; sürüklerken görünümün kenarlarında ve köşelerinde mavi bırakma bölgeleri belirir. Bir bölgede bırakılan panel oraya yerleşir: üst ve alt kenarda yatay bir satır, yanlarda dikey bir sütun olur. Köşede ya da bölge dışında bırakılan panel kendi düzeninde kalır; bölge dışındaki yüzer. Tutamağa sağ tıklayınca **Panel** (başlığıyla), **Yatay** ya da **Dikey** düzen seçilir; kenara yerleşmiş panel yalnız daraltılıp genişletilebilir. **Daralt** paneli simgesine ve bir ▾ işaretine indirir, ▾ içeriğini açar; **Gizle** onu kaldırır. Kaplama menüsünün **Paneller** bölümü her paneli gösterir ya da gizler. **Hazır düzenler** bölümünde şimdiki yerleşim bir adla kaydedilir, adına tıklanınca geri gelir, × ile silinir; **Varsayılan düzen** ilk hâline döndürür. Yerleşim ayarlarda saklanır. Tutamağa çift tıklamak ya da sağ tık ▸ **Ayrı pencereye al** paneli küçük bir pencereye çıkarır; yine çift tık ya da **Yerine koy** geri yerleştirir. Aynı kenardaki paneller yan yana durur. İlk açılışta araçlar solda dikey, ızgara üstte yataydır; hiçbirinde başlık yazısı yoktur.

## Izgara ve yakalama

Izgara ve yakalama şeridinin sonundaki düğme **Izgara ve eksen** penceresini açar:

- **Tutamacın yeri** (Pivot / Merkez) ve **Tutamaç eksenleri** (Yerel / Dünya): tutamaçların nerede durduğu ve hangi eksenleri aldığı.
- **Izgaraya yakala:** taşıma, döndürme ve boyut sürüklemeleri adımlara oturur. Kapalıyken her sürükleme serbesttir; açıkken Alt basılı tutmak o sürüklemeyi serbest bırakır.
- **Izgarayı göster** ve **Saydamlık:** zemindeki çizgiler. İnce çizgiler taşıma adımında, kalın çizgiler her on adımda bir çizilir (çok küçük adımlarda çizgiler sıklaşmasın diye ikiye katlanır). **Düzlem**: XY yalnız zemindeki ızgaradır; XZ ya da YZ seçilince zemine ek olarak ızgaranın yerinden geçen dik, saydam bir ızgara da çizilir.
- **Adımlar:** **Taşı** (seçili uzunluk biriminde; mm, cm, inç, mil yazılabilir), **Döndür** (derece; döndür tutamacı ve Ctrl+E bu kadar çevirir), **Boyut** (ölçek tutamacı; 0 ise taşıma adımı). **X, Y ve Z aynı adım** kapatılınca Y ve Z kendi taşıma adımlarını alır; sürüklemeler ve tutamaç her eksende kendi adımına oturur, zemin çizgileri de buna göre çizilir.
- **Izgaranın yeri**: ızgara çizgilerinin başladığı X ve Y (mm); yakalama da oradan sayılır. **Dönüş °** ızgarayı o noktadan geçen dikey çevresinde döndürür: çizgiler, dik ızgara düzlemi ve X / Y yakalama onu izler, böylece açılı duran bir duvar ya da makine boyunca parçalar dizilir. Döndürülmüş ızgarada eksen okları parçayı kendi doğrultusunda tam adımlarla taşır. **Seçiliden al** ızgarayı seçili parçanın yerine ve dönüşüne taşır, **Dünyaya sıfırla** dünyanın başlangıç noktasına ve 0°'ye döndürür.
- **Seçiliyi ızgaraya oturt** seçili parçayı, üstüne takılanlarla birlikte, X ve Y'de en yakın ızgara noktasına taşır. **Varsayılana dön** 5 mm, 15°, bağlı adım, dünyanın başlangıcındaki zemin ızgarasına döner.

Ayarlar kaydedilir; her dünya ve montaj onlarla açılır.

## Sahne ağacı

**Sahne** sekmesi dünyadaki her şeyi neyin neye takılı olduğuna göre ağaç olarak gösterir (örneğin "servo koluna takılı", "mile takılı", "sabit"). Çalışırken 60 °C üstündeki sıcaklıkları ve **ARIZALI** nesneleri gösterir. Altında **Kablolar** listesi vardır. Her satır tek satırdır: nesnenin türünü gösteren simgesi (kutu, silindir, küre, tekerlek, motor ya da servo, pil, lamba, sensör, kart, sıvı, boş nesne), adı ve soluk bir kısa notu. Fareyi bir satırın üstünde biraz bekletince küçük bir önizleme penceresi türünü, malzemesini, boyutunu, konumunu ve katmanını gösterir. **Sahne** ve **Kablolar** başlıkları sayılarıyla durur ve tıklanınca katlanır. Üstteki **Hiyerarşi / Türe göre** seçimi ağacı türlerine göre gruplara da ayırır: kartlar, parçalar, mekanik, sıvılar, 3D modeller, boş nesneler. Sağ tık: **Odakla**, **Alt nesneleri gizle/göster**; çift tık nesneye odaklanır.

**Boş nesneler:** şekli, kütlesi ve devresi olmayan, adı olan bir yer. Sahne ağacında sağ tık → **Oluştur**: **Boş nesne** (Ctrl+Alt+N; Ctrl+Shift+N burada Yeni dünya), **Boş alt nesne** (Alt+Shift+N, seçilinin yerinde ve ona takılı; örneğin bir kolun uç noktası) ve **Boş üst nesne** (Ctrl+Shift+G, seçilenlerin ortasında, seçilenleri altına alır). Altındakiler düzenleyicide onunla taşınır ve döner; bir şeye takılı parça (servo kolu, mil) mekaniği bozulmasın diye yerinde kalır, ancak hepsi aynı parçaya sabitse grup o parçaya takılır. Çalıştırmada boş nesne yoktur: altındakiler onun takılı olduğu yere takılı sayılır, boş nesne boşta duruyorsa serbesttir; yani fizik değişmez. **Yalnız bunu sil** boş nesneyi kaldırıp altındakileri bırakır (gruptan çıkarma).

**Sürükleyerek üst nesne değiştirme:** sahne ağacında bir satırı başka bir satırın üstüne sürükleyip bırakmak onu o nesneye, durduğu yerde sabitler (sabit bağlantı); bırakılabilecek satır sürüklerken vurgulanır. Ağacın boş yerine bırakmak sabit bağlantıyı kaldırır, parça serbest kalır. Servo koluna, mile ya da menteşeye takılı parçalar mekaniği bozulmasın diye sürüklenerek taşınmaz (onları Bağla aracıyla değiştirin); bir parça kendisine ya da kendi üstünde duran bir şeyin altına alınamaz. Her bırakma tek adımda geri alınır.

**Desenle çoğaltma:** sahne ağacında sağ tık, Montaj'da seçimin yanındaki çubuk ya da denetçinin altındaki **Desenle çoğalt…** seçili parçaların (takılı olanlarıyla) kopyalarını **Doğrusal** bir sırada (adet ve X · Y · Z adımı, mm) ya da **Dairesel** olarak bir eksen (X, Y, Z) ve merkez (mm) çevresinde dizer. Adete aslı dahildir; 360° tam tur kopyalara eşit paylaşılır, daha küçük bir açıda sonuncusu açının sonuna gelir. Merkez, parçanın takılı olduğu nesnenin yeridir (bir plakanın ortası). **Kopyaları aslının sabit olduğu yere tak** açıkken bir plakaya vidalı parçanın kopyaları da aynı bağlantıyla plakaya takılır. Tek adımda geri alınır, kopyalar seçili gelir.

**Sahnede arama:** **Sahne** sekmesinin üstündeki kutuya yazılan, adında, parçasında, türünde ya da etiketinde geçen nesneleri düz bir liste olarak gösterir. `t:` ile başlayan arama yalnız etiketlere (`t:engel`), `l:` ile başlayan yalnız katmanlara bakar. Sekme değişince arama temizlenir.

**Çoklu seçim:** Ctrl+tık (sahnede ya da ağaçta) nesneyi seçime ekler ya da çıkarır, ağaçta Shift+tık iki satır arasını seçer (Ctrl+Shift+tık mevcut seçime ekler), sahnede boş yerde Shift+sürükle bir dikdörtgen çizer ve ortası içinde kalan her görünen nesneyi seçer (Ctrl+Shift+sürükle seçime ekler; düz sürükleme kamerayı döndürmeye devam eder), Ctrl+A hepsini seçer, Ctrl+I seçimi tersine çevirir (seçili olmayanların hepsi). **Seçim fırçası** (C) imlecin altına bir daire koyar: sol tuşla sürükleyince ortası dairenin altından geçen her nesne seçime girer, Ctrl ile sürükleyince çıkar; aralarındakini yakalamadan dağınık parçalar böyle seçilir. Boyutunu öteki fırçalar gibi [ ] ya da Shift+teker değiştirir, Esc ya da sağ tık fırçayı bırakır. Ağaçta sağ tık ▸ **Alt nesneleri seç** nesneyi ve ona takılı her şeyi seçer. Son tıklanan **etkin** nesnedir: denetçi ve tutamaç onundur, denetçide kaç nesnenin daha seçili olduğu yazar. Seçili parçanın etiketinin altında küçük bir araç çubuğu durur: sığdır, çoğalt, sabitle ya da serbest bırak (seçilenlerin hepsini), devre dışı bırak, başka bir nesneye bağla, sil; her biri tuşu gibi çalışır, dünya çalışırken ve sürüklerken gizlenir. Tutamaçla taşıma ve döndürme seçili hepsine uygulanır (Merkez seçiliyken hepsi tek merkez çevresinde, Pivot'ta her biri kendi pivotu çevresinde döner; başka bir seçili parçaya takılı olan onunla gider, kilitli olan yerinde kalır); kopyala, kes, çoğalt ve sil de hepsini alır.

## Zaman çizelgesi

Alt paneldeki **Zaman çizelgesi** sekmesi parçalara zamanında kuvvet, tork, darbe, hız ve ivme verir. Her nesnenin bir izi vardır; izdeki her klip bir yüktür ve dünyayla kaydedilir.

![Zaman çizelgesi: dört nesnenin izleri, kuvvet, tork, darbe ve hız klipleri; çalışan dünyada etkin yükler sahnede ok ve dönme yayı olarak](../images/world-timeline.png)

| Klip | Ne yapar |
| --- | --- |
| **Kuvvet** (N), **Tork** (N·m) | Süresi boyunca iter ya da döndürür |
| **Darbe yükü** (N·s), **Döndürme darbesi** (N·m·s) | Ne kadar kısa sürerse sürsün bütününü verir: 2 N·s, 1 kg'lık kutuyu 2 m/s'ye çıkarır |
| **Hız** (m/s), **Dönme hızı** (rad/s) | Süresi boyunca o hızda tutar; bunun için gereken kuvveti uygular. Yalnız kendi yönünü tutar: x yönünde itilen kutu yine düşer. 0 parçayı durdurur |
| **Anlık hız**, **Anlık dönme** | O anda verilir: fırlatma, dönerek başlama |
| **İvme** (m/s²) | Parçanın her yerine aynı ivmeyi verir, bir alan gibi |
| **Rüzgâr** (m/s), **Yerçekimi** (m/s²) | Bütün dünyaya etkir ve çizelgenin en üstündeki **Ortam** izinde durur. Dünyanın kendi rüzgârına ve yerçekimine eklenir: yukarı 9,81 m/s² dünyayı o süre ağırlıksız bırakır. Yatay bir yerçekimini fonksiyonla ya da kayıttan vermek, zemini sarsmakla aynı şeydir |
| **Eklem yükü** (N·m, kızakta N) | Menteşenin ya da kızağın iki parçasını birbirine karşı döndürür ya da iter: birine verdiğinin tersini ötekine verir |
| **Eklem hızı** (rad/s, m/s), **Eklem konumu** (rad, m) | Eklemi süresi boyunca o hızda tutar ya da verilen yolda götürür; konum, eklemin kurulduğu yerden sayılır. Eklemin kendi motoru bu sürede bekler, sonra kaldığı yerden sürer. **Gücü sınırlı** en çok uygulanacak torku ya da kuvveti belirler |

- **Eklemek:** çubuktaki simgeyi bir ize ya da 3B görünümdeki bir cismin üstüne sürükleyin; simgeye tıklamak seçili nesneye imlecin anında ekler. İzin boş yerine sağ tık da aynı listeyi açar; bir parçanın menteşe ve kızakları bu listenin sonundadır ve kendi izlerinde durur. Sahne ağacından çizelgeye bırakılan nesneye boş bir iz açılır.
- **Taşımak:** klibi izinde sürükleyin. Başka bir ize ya da 3B görünümdeki başka bir cisme bırakırsanız o cisme geçer.
- **Uzatmak, kısaltmak:** klibi ucundan çekin. Üst köşelerindeki kareler yumuşak giriş ve çıkışıdır.
- **Değer:** klibe çift tıklayıp yazın. Yönü, etki noktası, dalga biçimi, tekrarı ve tutulan hızın en çok uygulayacağı kuvvet **Özellikler**'dedir.
- **Bağlı her şeye:** yük yalnız o parçaya değil, ona bağlı her parçaya uygulanır (bir aracı bütünüyle fırlatmak).
- **Yapışma:** klipler imlece, birbirlerinin uçlarına ve cetvele yapışır; Alt basılıyken yapışmaz.

| Kısayol (çizelge odaktayken) | İşlev |
| --- | --- |
| Del · Ctrl+C / X / V / D | Sil · kopyala / kes / yapıştır / çoğalt |
| S | İmlecin anında böl |
| ← / → (Shift: büyük adım) | Seçili klipleri, seçim yoksa imleci kaydır |
| F · Home | Hepsini sığdır · başa dön |
| Ctrl+tekerlek · Shift+tekerlek · orta tuş | Yakınlaştır · kaydır · sürükleyerek kaydır |

### Etki yeri

Kuvvet ve darbe yükü ağırlık merkezine etki eder. Başka bir yerden uygulamak için **Özellikler → Etki yeri**'nde:

- **Yüzeyden seç**'e basın, 3B görünümde parçanın üstünde bir yere tıklayın. Esc vazgeçer.
- Ya da **Ağırlık merkezinde**'yi kapatıp noktayı parçanın kendi eksenlerinde, mm olarak yazın.

Nokta parçayla gider; merkezden kaçık bir kuvvet parçayı döndürür de. Kırılan parçada nokta, üstünde olduğu parçada kalır.

### Zamanla değişen klip

**Değer → Fonksiyon** seçilince kuvvet, tork, hız, dönme hızı ve ivme kendi yazdığınız fonksiyonları izler. Altında eğrisi siz yazarken çizilir, klibin üstünde de o eğri durur.

![Fonksiyonlu klip: Özellikler'de büyüklük 5*exp(-t), yönün X ve Y'si cos ve sin, altında üç bileşenin ve büyüklüğün eğrisi; çizelgede klipler kendi eğrileriyle](../images/world-load-function.png)

| Kutu | Anlamı |
| --- | --- |
| **Büyüklüğü** | Yükün büyüklüğü: `5*sin(2*pi*t)`. Eksi değer yönü tersine çevirir |
| **Yön X, Y, Z** | Yönün üç bileşeni; her biri sayı ya da fonksiyondur. X'e `cos(2*pi*t)`, Y'ye `sin(2*pi*t)` yazınca yön saniyede bir tur döner |

- Büyüklük boş bırakılırsa X, Y ve Z doğrudan yükün bileşenleridir (N, m/s …).
- **Değişkenler:** `t` yükün başlamasından beri geçen süre, `T` yükün süresi, `time` koşunun saati (s); `x`, `y`, `z` etki noktasının yeri (m); `vx`, `vy`, `vz` o noktanın hızı (m/s). `-80*x` bir yay, `-2*vx` bir sönümleyicidir.
- **Fonksiyonlar:** `sin`, `cos`, `exp`, `sqrt`, `abs`, `min`, `max`, `if(t < 0.5, 5, 0)`, `pulse(t, başlangıç, süre)`, `square(t, periyot)`, `smoothstep`, `noise` ve ötekiler kutunun yanındaki *fx* düğmesindedir; hazır biçimler de oradadır. Açılar radyandır.
- Klibe çift tıklayıp sayı yerine fonksiyon da yazılabilir.
- Yumuşak giriş ve çıkış ile dalga biçimi fonksiyonla çarpılır.
- X, Y, Z'si fonksiyon olan bir hız, yazdığınız her bileşende tutulur; 0 bırakılan yönde parça serbesttir.

**Dosyadan okunan yük:** ölçülmüş bir kuvveti, bir çekiç darbesini ya da bir deprem kaydını aynen uygulamak için kutunun *fx* düğmesinden **Dosyadan…**'ı seçin. Dosya bir CSV ya da metin tablosudur: ilk sütun zaman, ötekiler değerlerdir.

```
t (ms);Fx (kN);Fy (N)
0;0;0
0,5;1,2;30
1;0,4;12
```

- Her sütun adıyla çağrılan bir fonksiyon olur: kutuya `Fx(t)` yazılır. `2*Fx(t)` ya da `Fx(t - 0.1)` gibi işlemlere girer; öteki kutulara `Fy(t)` yazılabilir.
- Klibin süresi kaydın süresi olur. İki örneğin arası doğrudur, kaydın dışında değer 0'dır.
- Birim başlıkta (`F (kN)`, `F/kN`, `F, kN`, `F_kN`) ya da başlığın altındaki satırda okunur: ms, kN, kgf, N·mm, g, rpm ve benzerleri çevrilir. Birim yoksa saniye ve SI sayılır.
- Ayırıcı noktalı virgül, sekme, virgül ya da boşluk; ondalık işareti nokta ya da virgül olabilir, binlikler ayrılmış olabilir (`1.234,5`). `#`, `%` ve `//` ile başlayan satırlar açıklamadır; başlık böyle bir satırda da durabilir.
- Okunamayan satır, numarasıyla söylenir.
- Kayıt fizik adımından sık olsa da parça kaydın bütün itmesini (N·s) alır.

### Olayla başlayan klip

Klip saate göre değil, dünyada olan bir şeyle de başlayabilir. Klibi seçip **Özellikler**'de **Başlatan**'ı seçin:

| Başlatan | Ne zaman |
| --- | --- |
| **Değince** | Seçilen parça başka bir parçaya, zemine ya da herhangi bir şeye değince; **En az kuvvet** verilirse temas o kuvveti bulunca |
| **Bölgeye girince**, **Bölgeden çıkınca** | Seçilen parça ya da herhangi biri bir tetik bölgesine girince, ondan çıkınca |
| **Pin gerilimi aşınca**, **altına inince** | Bir devre parçasının pini yazılan gerilimi geçince: bir sensörün çıkışı, bir kartın pini |
| **Kırılınca** | Seçilen parça kırılınca |

![Zaman çizelgesinde bir olayı bekleyen klip kesik çizgiyle, Özellikler'de onu başlatan temas: hangi parça, neye değince, en az hangi kuvvetle](../images/world-load-event.png)

- **Gecikme:** klibin başlangıcı olaydan sayılır. Bekleyen klip çizelgenin başında kesik çizgiyle durur; olay olunca olduğu ana geçer.
- **Her seferinde:** kapalıyken yalnız ilk olay başlatır. Açıkken klip bitince yeni olayı bekler; birbirine değen parçalar yeniden değmiş sayılmak için 10 ms ayrı kalmalıdır.
- Çalıştırınca zaten olmuş olan (zeminde duran kutunun teması) hemen başlatır.

### Çalışan dünyada parçayı çekmek

Dünya çalışırken bir parçaya sol tuşla basıp sürükleyin: bastığınız nokta imlecin peşinden gelir, parça o noktadan asılı kalır. Kuvvet bastığınız noktayla imleç arasındaki çizginin ucunda yazar.

![Çalışan dünyada bir kutu köşesinden tutulmuş, imlecin ardından havada asılı; çizginin ucunda çekiş kuvveti yazıyor](../images/world-pull.png)

- **Uzaklık:** parça, tutulduğu andaki uzaklıkta gezer; sürüklerken tekerlek onu yaklaştırır ya da uzaklaştırır.
- **Güç:** çekiş en çok parçanın ve ona bağlı her şeyin ağırlığının 12 katıdır. Makinenin bir kolu eklemlerinden çekilir, duvara dayanan parça duvara bastırır; sabit parça gelmez.
- **Bırakmak:** tuşu bırakınca parça o anki hızıyla gider, yani fırlatılabilir. Esc de bırakır.
- **Klip yapmak:** çizelge çubuğundaki **Elle çekmeyi klip yap** (el simgesi) açıkken her çekiş, kuvveti saniyenin yüzde biri aralıklarla kaydedilmiş bir klip olarak çizelgeye düşer. Dünya yeniden başlatıldığında aynı itişi verir; klibin değeri değiştirilince itişin bütünü o oranda büyür.

Dünya çalışırken eklenen ya da değiştirilen klip hemen geçerlidir. Etkin yük 3B görünümde değeriyle görünür, olay günlüğüne başlarken ve biterken yazılır; yaptığı iş enerji defterinde **zamanlı yük** satırındadır. Aynı yükler [API](../gelistirici/API.md)'de `load.add`, `load.list`, `load.set` ve `load.remove`, elle çekme `load.pull` ve `load.release` iledir.

## Çalıştırma

| Düğme / tuş | İşlev |
| --- | --- |
| **Dünyayı çalıştır** / **Duraklat** / **Devam** (F5) | Başlat, duraklat, sürdür |
| **10 ms ilerlet** | Tek adım |
| **Durdur ve başa dön** (Shift+F5) | Durdurur, her şeyi başlangıç konumuna getirir |
| Hız | 0.01×, 0.1×, 0.5×, Gerçek zaman, 5× |
| **Hızlı çalışma** (çalıştır düğmesinin oku) | Kartlar kodunu çalıştırırken devre ve mekanik onda bir sıklıkla adımlanır: kod yine her çevrimi çalışır ve her giriş değişimini kendi çevriminde, yarım milisaniye sonra görür. Gövdeler, değdikleri ve onları iten şeyler değişmedikçe iki kat uzun adım atar. Sürülen bir araba 1,5 kata kadar hızlı koşar. Kapalıyken hassas |
| **Kablolar ayrı çekirdekte** (çalıştır düğmesinin oku; açık gelir) | Gövdeler sırayla adımlanır; halat olarak benzetilen kabloların adımı, devrenin ve kartların sonraki dilimleriyle aynı anda başka bir çekirdekte koşar. Kabloların gövdelere uyguladığı kuvvet eskisi gibi bir sonraki gövde adımından önce verilir; fişin temas direnci ve çıkan fiş devreye bir adım geç ulaşır. Koşu her seferinde aynı sonucu verir. 25 kablolu araçta sürüş gerçek zamanın 0,81 yerine 0,93–0,95 katında. |
| **Gövdeler ayrı çekirdekte** (çalıştır düğmesinin oku; açık gelir) | Katı gövdelerin adımı bir çekirdekte, halat olarak benzetilen kabloların adımı başka bir çekirdekte, devrenin ve kartların sonraki milisaniyesi üçüncüsünde, üçü aynı anda koşar. Kısa süren bir adım ayrı çekirdeğe verilmez. Motorun yükü, servonun açısı ve algılayıcıların okuması devreye bir milisaniye geç ulaşır; koşu her seferinde aynı sonucu verir. Yazılımı, devresi ve çok gövdesi olan dünyada kazandırır: 54 parçalı, 25 kablolu araba gerçek zamanın 0,9 yerine 1,3 katına kadar çıkabiliyor. Gövdeleri okuyan algılayıcılar (çizgi, lidar, GPS, IMU, pusula, kodlayıcı) her adımı bitince okur. Kayıt ve ROS bağlantısı gövdelerin her adımını bütün görür; koşuyu ne yavaşlatır ne değiştirir |
| **Görev…** (çalıştır düğmesinin oku) | Bir görev dosyası (pekiştirmeli öğrenme görevi, `robotwin.task` biçiminde) açık dünyada izlenir: görünümün üstündeki şerit bölümü, adımı, getiriyi, son bölümleri (yeşil başarı, kırmızı başarısızlık, gri adım sınırı) ve başarı oranını gösterir. Ajan dünyanın kendi kodudur; bölüm bitince dünya başa döner ve yeniden çalışır. Şeridin × düğmesi görevi kapatır |

Kartta yazılım yoksa **Olaylar** sekmesine "Yüklü yazılım yok (kart boşta)" yazılır.

## Kayıt ve render

Gerçek zamanlı çalıştırma ekrana yetişmek zorundadır. **Render** ise bir kaydı ekrandan bağımsız olarak baştan sona yeniden hesaplar ve sonra video gibi oynatır.

1. Araç çubuğunda **● Kayıt**'a basın (Ctrl+R). Dünya duruyorsa baştan çalışmaya başlar; çalışıyorsa durmaz, kayıt o andan başlar. Render bu durumda koşunun başından o ana kadarını kaydetmeden, aynı girdilerle (kumanda, seri yazılar, anahtarlar) yeniden geçer.
2. İstediğiniz an **Kaydı bitir**'e basın. Render penceresi açılır ve önce canlı koşunun kendi kaydını gösterir: zaman çizelgesi (kartların pin kenarları ve kesmeleri, seri satırları, olaylar), devre ve hareket kanalları, oynatma; bunlar dünya çalışırken kaydedilir, render beklenmez. Ardından bu süre tam fizikle (gerilme, akış, ısı) hesaplanmaya başlar ve bitince kaydın yerini alır. **Simülasyon › Render** (Ctrl+F5) ile süreyi kendiniz de girebilirsiniz.

![Render: gerilme, kuvvetler ve hava akışı](../images/world-render.png)

**Ne render edilsin?** Render penceresinin solundaki katalog her sonucu bir döşeme olarak gösterir: simgesi, ne gösterdiğini söyleyen bir satır, maliyeti (**anında**, **hafif**, **orta**, **ağır**) ve açıkken içinde kendi ayarları. Üstteki hazır seçimler (**Hızlı bakış**, **Yapı**, **Isı**, **Elektrik ve enerji**, **Hepsi**) adlarındakini işaretleyip gerisini kaldırır. Çözülen analizler (gerilme, doğal frekanslar, ısınma, hava akışı) kayıtla birlikte hesaplanır; raporlar kayıttan anında okunur ve her biri kendi sekmesinde açılır:

- **Hareket izleri:** her gövdenin yolu sahnede hızına göre renkli (birlikte giden parçalar tek iz çizer; alttaki iz düğmesi açıp kapar); **Hareket** sekmesinde yolun uzunluğu, en yüksek hız ve ivme, yükseklik farkı ve yer değiştirme, satıra tıklayınca hızı ve ivmesi.
- **Eklemler:** her eklemin açı aralığı (bir turdan fazlası turla), hızı, tepki kuvveti ve momenti, sürücü torku, gücü ve yaptığı iş.
- **Temas ve darbe:** her gövdenin en büyük temas kuvveti, zamanı ve itmesi, darbe olayları. Temaslar fiziğin her adımında toplanır: itme ve tepe kuvvet kayıt hızına bağlı değildir. Bir vuruşun kuvveti, sürdüğü yüzlerce mikrosaniyenin tepesidir (malzemelerden, yuvarlak cisimde Hertz temasından) ve adım boyuna bağlı değildir; vurulan parçanın gerilmesi kendi salınımıyla birlikte, en çok zorlandığı anda çözülür.
- **Yorulma ömrü:** gerilmesi çözülen her parçanın hasarı, kayıttaki yükler sürekli tekrarlanırsa kaç tekrarda ve ne kadar sürede kırılacağı (işaretlenince gerilme de açılır). Sahnede, gerilme renginin sağdaki alan seçiminde **Yorulma hasarı** her noktanın hasarını log ölçekte boyar (en hasarlı nokta kırmızı, onun milyonda biri mavi); iğne o noktanın hasarını okur.
- **Titreşim spektrumu:** her gövdenin ivmesinin en güçlü frekansları ve genlik spektrumu, 1 kHz'e kadar; doğal frekanslar da açıksa bir parçanınkine %10 yakın tepe rezonans diye işaretlenir.
- **Enerji bilançosu:** kinetik, potansiyel ve mekanik enerji zamanla; pillerin verdiği, sürücülerin işi ve parçalarda ısıya dönen.
- **Güç ve pil:** devrenin her parçasının ortalama ve tepe gücü, enerjisi; pilin şarjı ve bu tüketimle ne kadar dayanacağı.

![Hızlı bakış render'ı: kataloğun döşemeleri, arabanın izi sahnede, Hareket sekmesinde gövdelerin yolu ve hızı](../images/world-render-reports.png)

![Yorulma hasarı: servo kolun parçaları her noktanın hasarına göre renkli, iğne bir noktanınkini okuyor](../images/world-render-fatigue.png)

**Render alınırken** görünümün yerini bir yükleme ekranı alır: arkada fotoğraf, neyin render edildiği (seçilen analizler ve raporlar), sürmekte olan adım, çubuğu ve kalan süre. **Günlük** düğmesi o ana kadarki adımları başladıkları zamanla açar; **İptal et** render'ı durdurur. Render alınamazsa ekran nedeni ve günlüğüyle kalır, bir tıklama görünümü geri getirir. Kaydedilen bir koşunun ardından render penceresi kendiliğinden açıldığında önce **Ne render edilsin?** kartı gelir: bir hazır seçim render'ı hemen başlatır, **Seçtiklerimle** soldaki katalogda işaretli olanları render eder, **Şimdi değil** kartı kapatır; koşunun kendi kaydı arkada oynar.

**Sensörler render'da da görünür:** dünyada kamera varsa oynatmada her birinin o anki görüntüsü görünümün köşesinde durur (adı, çözünürlüğü ve görüş açısıyla; en çok üç kamera); görüntü kameranın kayıttaki yerinden ve kendi görüş açısıyla çizilir. LiDAR'ın taraması ışınlarının çarptığı noktalar olarak sahnededir (saniyede en çok 20 tarama kaydedilir); kafadan noktalara giden soluk ışınlar tarama düzlemini gösterir. 2B LiDAR yalnız kafasının yüksekliğindeki düzlemi tarar: o düzlemden alçak bir cisim görülmez, ışınlar üstünden geçip arkasındakine çarpar (sensör gezgininde kafa 12,4 cm'de, 12 cm'lik kırmızı kutu görünmez). Açılar önden saat yönünde sayılır; A1'in lazeri eksenden 24 mm kaçık olduğundan yakın noktaların açısı gerçekteki gibi kayar. Çizgi sensörlerinin her kanalının lekesi zeminde, gördüğü yansımayla açılıp koyulaşarak durur. Sol üstteki kart her sensörün o anki okumasını yazar: çizgi sensörlerinin yansıması ve çıkışı, IMU'nun ivmesi ve dönüş hızı, pusulanın yönü, GPS'in konumu, enkoderin sayımı ve devri, kameranın pozlaması ve kare hızı. Okumalar kaydın **Sensörler** grubunda grafik olarak da durur; alttaki göz düğmesi hepsini açıp kapar.

**Hesaplananlar**

- **Her kare:** her nesnenin konumu ve yönü, servo kolu ve motor mili açıları, hızlar, ivmeler, temas ve eklem kuvvetleri, her parçanın akım, gerilim, güç ve sıcaklık sinyalleri, devre düğümleri, seri port çıktısı.
- **Teller, sigortalar ve manyetik alan:** her kablonun, sigortanın, lambanın ve çıplak telin bakır sıcaklığı, akımı, yalıtımın durumu, erimesi ve arkı; otomatik sigortanın bimetal ısısı, kaçak akım rölesinin kaçak akımı; akım taşıyan kablolara etkiyen manyetik kuvvet ve mıknatıs yakınında hareket eden iletkenlerin girdap akımı frenlemesi ve ısısı. Oynatmada teller kaydedildiği gibi kızarır, yalıtımı kararır, kopar ve ark atar. Mıknatıs ya da bobin varsa manyetik alan saniyede on kez kaydedilir: oynatmada alan çizgileri ve şiddet haritası (alttaki mıknatıs düğmesi). Analiz ağacının **Sonuçlar** bölümünde en sıcak tel, alanın en güçlü değeri ve eriyen tel, ark, atan sigorta ve otomatik sigorta anları; satıra tıklamak o ana gider.
- **Gerilme:** işaretlediğiniz her parça, "gerilme kare hızında" (varsayılan 15 kare/s) ve en yüklü anlarda, o anki gerçek yükleriyle FEM ile çözülür. İnce uzun parçalarda kiriş elemanları kullanılır. Gövdeler ve modellerin yanında servolar, motorlar ve kartlar da listededir. Üstüne bir şey takılı olanlar (ör. üstünde ikinci servo taşıyan servo) varsayılan olarak işaretlidir.
- **Yorulma:** gerilmesi çözülen her parçanın notlarında, her düğümün bütün kayıt boyunca gerilmesi rainflow ile döngülere sayılır (ASTM E1049), her döngünün hasarı malzemenin S-N doğrusundan alınır (10³ çevrimde çekme dayanımının %90'ı, 10⁷ çevrimde yorulma dayanımı; çelikte bunun altı sonsuz ömür, alüminyum ve plastiklerde doğru sürer) ve Miner kuralıyla toplanır. Not en kötü düğümdeki döngü sayısını, en büyük genliği, koşunun hasarını ve koşunun kaç kez tekrarlanabileceğini (çalışma süresi olarak da) yazar. Bir döngünün genliği iki ucu arasındaki gerilme farkının yarısıdır, o sırada çeken ortalama gerilme Goodman doğrusuyla eklenir: sabit yükün üstündeki küçük bir titreşim küçük sayılır. Dönen bir milin her turu bir döngüdür, kayıt ne kadar seyrek olursa olsun. Malzemelerin yorulma dayanımı tipik değerlerdir.
- **Doğal frekanslar:** **Doğal frekanslar** işaretliyse gerilmesi çözülen her parçanın en düşük altı doğal frekansı da bulunur ve notlarına yazılır. Parça gerilmesindeki gibi tutulur: sabit parça en alt yüzeyinden, serbest parça hiçbir yerden; serbest parçanın altı rijit cisim kipi sıfırdadır ve listeye girmez. Çözüm tutarlı kütle matrisiyle (ρ NᵀN'nin hacim integrali) ve kayan-ters altuzay yinelemesiyledir. Parçayı en düşük frekansına yakın sallayan bir motor, pervane ya da dişli onu rezonansa sokar. Render penceresinde ölçeğin altındaki seçimden **Kip 1–6** seçilince parçaların o kipteki şekli genliğe göre renkli görünür ve oynatırken titreşir.
- **Hava akışı (3B, zamanla):** dünyadaki gerçek hava, kaydın tamamı boyunca zamanla çözülür (3B lattice-Boltzmann). Render süresinin en büyük payını alabildiği için kutu yalnız dünyada rüzgâr ya da havayı iten bir parça (pervane, kanat) varsa açık başlar; altında neden açık ya da kapalı olduğu yazar. Parçaları kayıttaki gibi hareket eden, dünyaya sabit bir kutu kullanılır; parçaların çevresi yarı boy hücreli ikinci bir kutuda çözülür:
  - hareket eden her parça havayı kendi yüzey hızıyla iter ve sürükler;
  - dünyanın rüzgârı (esintileriyle) kutunun yüzlerinden girer;
  - zemin bir duvardır;
  - kutu gerçekten hareket eden parçaların çevresine kurulur, hücre en ince hareketli parçayı çözecek kadar küçüktür.

  Hava başka hiçbir şeyle sürülmez. Dünyada rüzgâr yoksa ve hiçbir parça kıpırdamıyorsa akış da yoktur; **Günlük** bunu yazar. Hava, havayla taşınan **duman parçacıklarıyla** 3B gösterilir: her parçacık hızı yönünde kısa bir iz bırakır (mavi yavaş, kırmızı hızlı), durgun hava görünmez. Her karede havanın hareketli parçalara uyguladığı kuvvet de yazılır.
- **Rüzgâr tüneli testi (isteğe bağlı):** dünyada olmayan sabit bir havayla ölçüm yapar. Montaj birkaç anda kayıttaki duruşunda tutulur ve seçtiğiniz **hız**, **yön** (0° = +X, 90° = +Y) ve **eğimde** hava üflenir. Sonuç montaja etkiyen kuvvet, sürükleme katsayısı (Cd) ve akım çizgileridir. Notlar sonucun ne kadar güvenilir olduğunu yazar:
  - y+;
  - kuvvetin oturup oturmadığı;
  - iki ızgarada çözülen ilk andan gelen ızgara belirsizliği.

  Çözücülerin teoriden sapması: [12. Doğrulama](12-dogrulama.md).
- **Isınma:** devrenin ısıttığı her parçanın sıcaklığı, dünyanın kendi ısı hesabından: parçaların gerçek kaybı ve ısı sığası, motorun sargısı ve gövdesi, temasla iletim, ışınım, hava ya da su. Kendi tasarımınız olan bir baskı devre kartının ayrıca haritası çıkar: her bileşenin kaybı kendi ayak izine verilir ve kartın bakırıyla yayılır.

**Oynatma**

- **Oynat / duraklat:** Boşluk tuşu. **Kare kare ilerleme:** ← →. **Başa / sona:** Home / End. Hız ×0,05 ile ×2 arasında seçilir (ağır çekim).
- **Akışın kendi çizimi:** görünüm çubuğundaki **akım çizgileri** simgesi sıvının ve havanın o anki akışından geçen çizgileri hızla renklendirerek çizer (mavi yavaş, kırmızı hızlı). Sıvıda tohumlar parçacıkların en hızlı bölgelerinden, havada akış kutusunun en hızlı noktalarından seçilir. **Kesit** simgesi 3B akışın içinden geçen bir düzlemde hız haritası çizer; yalnız akışkanın içi renklidir, katı ve boşluk saydam kalır. Parçaların bozmadığı hava (durgun hava ya da rüzgâr) saydamdır; hızı ondan ne kadar ayrılırsa rengi o kadar belirgindir, kesit de akışın değiştiği bölgeye kırpılır: iz, jet ve parçaların çevresindeki akış görünür, kutunun gerisi boş kalır. Açıkken görünümün altındaki kart düzlemi seçer (**Boyuna**: akış yönünde dikey, **Enine**: akışa dik, **Yatay**, ya da **Üçü birden**) ve kaydırıcı ya da yazılan yüzde onu akış kutusunun bir yanından öbürüne taşır; yanındaki seçim kesitte neyin gösterileceğini değiştirir: **Hız**, **Basınç** (mavi düşük, kırmızı yüksek, sıfıra yakın olan saydam) ya da **Girdap** (havanın ne kadar döndüğü, |∇×v|: iz ve uç girdapları kırmızı). Yalnız bir parçanın kesitindeki 2B akış çözüldüyse sonuçlarda **Akış (2B)** sekmesi açılır: akışın hız ya da girdap resmi, ortalama Cd ve Cl, Strouhal ve Reynolds sayıları, duvardaki y+, oturup oturmadığı ve Cd ile Cl'nin zaman grafiği. **Renk: basınç** seçiliyken sıvının parçalara bastığı basınç, yüzeyde küçük yamalar olarak 0'dan koşunun en yükseğine kadar renklenir.
- **Parçaların içindeki alanlar:** kesit kartındaki seçim akış yerine **Sıcaklık**, **Gerilme** ya da **Buhar yoğunluğu** da olabilir. O zaman düzlem, o alanı taşıyan parçaların çevresindeki kutudan geçer. **Sıcaklık** fiziğin parçanın içinde hücre hücre çözdüğü alanı ve kartın ısı haritasını, kendi katı hücreleri üzerinde gösterir. **Gerilme** çözülen parçanın dört yüzlülerinin içinde köşeler arasında okunur. **Buhar yoğunluğu** buhar bulutlarını o andaki yoğunluklarıyla gösterir. Kart aynı alanın **Eş değer yüzeyi**ni de çizer: alanın seçilen değeri kestiği yüzey, ölçeğin yüzdesiyle seçilir, o değerin renginde ve yarı saydam. Renkler pencerenin tek ölçeğindedir: kip aynı alanı gösteriyorsa (ısı kamerası, gerilme) onun ölçeği, değilse alanın koşu boyunca aralığı, sağdaki ölçek çubuğunda.
- **Ağ kenarları:** görünüm çubuğundaki ızgara simgesi alanların çözüldüğü ağları ince çizgilerle gösterir: gerilmesi çözülen parçanın o anki (büyütülmüş) şekliyle sonlu eleman ağı, parçanın içindeki ısı alanının hücreleri ve havanın kesitinde kafes hücreleri. Böylece bir ayrıntının alandan mı, ağın kabalığından mı geldiği görülür.
- **Kuvvet akışı:** görünüm çubuğundaki **Kuvvet akışı** simgesi (eklem) yükün eklemlerden geçişini çizer: her çalışan eklem, önceki gövdeden eklemin noktasına ve oradan sonraki gövdeye uzanan bir çubuktur; çubuğun kalınlığı ve rengi eklemin o anda taşıdığı kuvvetin koşunun en büyüğüne oranıdır (soğuktan sıcağa), eklemin noktasında bir top ve sonraki gövdeye etkiyen kuvvetin oku durur. Zemine bağlı eklemin çubuğu noktasından başlar. Yük parçaların içinden geçtiği için simge açıkken parçalar yarı saydam olur. Açıklama satırı yük taşıyan eklem sayısını ve en yüklü eklemi kuvveti ve torkuyla yazar.


  ![Kuvvet akışı: servo kolda yükün eklemlerden geçişi, parçalar yarı saydam](../images/world-render-force-flow.png)
- **Temaslar, radyo ve çalışma alanı:** görünüm çubuğundaki **Temaslar** simgesi gövdelerin değdiği noktaları kuvvetleriyle (turuncu nokta ve ok) ve kareler arasındaki en sert darbeleri kırmızı halkayla gösterir; fizik darbeyi her adımda tuttuğu için bir kareden kısa vuruş da görünür. **Radyo** simgesi aynı kanaldaki düğümler arasına çizgi çeker, son bir saniyedeki paket kaybına göre yeşilden kırmızıya. **Çalışma alanı** simgesi her kolun ucunun eklemlerinin sınırları içinde erişebildiği yerleri yüksekliğe göre renkli bir bulut olarak çizer. **Güç ve pil** sekmesi her pilin sıcaklığını (başta → sonda, en yükseği) ve devrenin verimini (sürücülerin işi / pillerin verdiği enerji) de gösterir.
- **Isı kamerasında en sıcak noktalar:** **Renk: sıcaklık** kipinde oda sıcaklığının en az yarım derece üstündeki en sıcak sekiz parçanın en sıcak noktası, °C değeriyle turuncu bir etiket taşır; görünüm döndükçe etiket parçayla gider.
- **Tahmini süre:** ayarların altındaki satır bir sonraki render'ın ne kadar süreceğini söyler: son render'ın ölçülen süreleri (kayıt, gerilme, hava, ısı, denetimler) şimdiki ayarlara ölçeklenir; kayıt ve ısı süreyle, gerilme çözüm sayısıyla (kare hızı × süre × parça). Son render'ın ölçmediği bir analiz açılınca tahmin edilmez, adı yazılır; doğruluk değiştiyse tahminin kaba olduğu söylenir. İlk render'dan önce yalnız hava akışının kendi tahmini gösterilir.
- **Renk ölçeği:** gerilme, sıcaklık ve kablo akımı renkleri aynı ölçek düzenleyicisini kullanır (görünümün sağ üstündeki ölçeğin altında): aralık **Render'ın en yükseği** (bütün kayıt boyunca aynı, kareler karşılaştırılır), **Bu karenin en yükseği** (her kare kendi en yükseğine göre) ya da **Sabit aralık** (alanın biriminde yazılır; renderlar aynı ölçekte karşılaştırılır); gerilmede ayrıca **Akma sınırı**. **Logaritmik** ölçek onlu adımlarla çizer: on kat küçük değerler de renk alır. **Eşik** kutusuna yazılan değerin altı gri kalır (sıcaklıkta parçanın kendi rengi), yalnız sınırı aşan yerler öne çıkar. Ölçeğin etiketleri ve altındaki not aynı eşlemeyi söyler.
- **Kayıt kapsamı:** render dünyadaki her çözücünün büyüklüklerini kaydeder: gövdeler, eklemler, devre, makineler ve PLC'nin girişleri, çıkışları ve adımı, esnek gövdeler, sıvının ve buharın sıcaklığı, gaz, paraşüt; ayrıca radyo düğümlerinin paket sayıları ve hızları (**Radyo**) ve fiziksel kabloların iki ucundaki çekme (**Kablolar**). Kaydedilmeyenler (kamera görüntüsü ve LiDAR taraması, kart belleği) **Kayıt** bölümünün altında yazar; eğrisi olmayan bir şey sessiz bir sinyal sanılmaz.
- **Resim ve video:** dosya düğmelerinin yanındaki resim düğmesi görünümü olduğu gibi (renkler, kaplamalar, iğneler, kare satırı) dışa aktarır: **Bu kare (PNG)** rapora konacak tek bir kare; **Bütün kareler (PNG dizisi)** kaydın her karesi numaralı PNG olarak (bir video düzenleyiciye ya da ffmpeg'e); **Hareketli GIF** döngülü bir film (saniyede 20 kare, en çok 300 kare, en çok 960 piksel genişlik); **Video (MP4)** H.264 bir video (saniyede 30 kare, en çok 1920 piksel genişlik, en çok beş dakika), Windows'un kendi kodlayıcısıyla, ek bir şey kurmadan. Kareler seçili oynatma hızıyla ilerler: ×0,1 hızlı bir anın on kat yavaş filmini verir. Ölçeğin seçim kutuları ve fare ipucu resme girmez. **Yakın planlı video (MP4)** kaydın kırılmalarına ve sert çarpmalarına kendisi yaklaşır, orada yavaşlar ve geri çekilir; görünüm, düğmeye bastığınız andaki bakıştan başlar. Kayıtta böyle bir an yoksa seçilemez.
- **Örnek (iğne):** görünüm çubuğundaki örnek aracını açıp bir parçanın üstüne tıklayın: o noktaya bir iğne konur ve etiketi her karede o noktanın değerini verir. Gerilme kipinde altındaki yüzey üçgeninde düğümlerden ara değerlenen von Mises gerilmesi, ısı kamerasında o noktanın sıcaklığı, öbür kiplerde o malzeme noktasının hızı. İğne parçayla birlikte hareket eder; oynatırken değer de değişir. Sağ tık iğneyi kaldırır; en çok 12 iğne kalır. İğneler yeni bir render'da ve yuva değişince yerinde kalır.
- **Zaman çizelgesinin yükleri:** her klibin değeri, tutulan bir hızın ya da eklemin aldığı kuvvet ve tork kanal listesinde **Yükler** altındadır; grafiği öteki kanallarla yan yana çizilir, çalışırken eklenen klip o andan sonra görünür. Analiz ağacının **Yükler** bölümünde her klip ne zaman etkidiğiyle yazar, tıklayınca eğrisi çizilir. Render penceresinin önerdiği süre son klibin bitişini kapsar.
- **Sonuç yuvaları:** bu dünyanın her render'ı (canlı koşunun kaydı ve açılan bir kayıt da) kendi yuvasında tutulur; ikinci sonuçtan sonra Render düğmesinin üstünde yuva seçici görünür. Seçilen yuva aynı anından oynatılır; **Grafikler**'de öbür yuvaların aynı kanalları kesikli çizgiyle üst üste çizilir (iki ayar, iki doğruluk ya da bir parçanın iki hâli tek eksende). En çok altı yuva tutulur, yenisi en eskisinin yerini alır. Sürüklemek görünümü döndürür, iğne koymaz.
- **Renk:** gerilme (von Mises, deforme şekil büyütülmüş), hız okları, sıcaklık, elektrik ya da basınç. **Basınç** pnömatik ve hidrolik silindirleri yüksek haznelerine, kompresörü tankına, hidrolik üniteyi hat basıncına, gaz kabını iç basıncına göre boyar; her parça renderdaki kendi en yükseğine göre okunur (havanın 6 barı ile yağın 160 barı aynı ölçeğe sığmaz) ve gösterge en yüksek dördünü bar olarak yazar. Görünümün sağ üstündeki **renk çubuğu** ölçeği aralığıyla gösterir (gerilme, sıcaklık, kablo akımı). Gerilmede altında **Ölçek** seçilir: render'ın en yüksek değeri, her malzemenin akma sınırı (çubuk o zaman akmaya oran olarak okunur) ya da **sabit aralık** (alt ve üst uç elle yazılır; dışındaki değerler uç renklerde kalır, böylece iki render aynı ölçekte karşılaştırılır). **Birim** gerilmeyi MPa, kPa ya da Pa olarak yazar; otomatikte önek değere göre seçilir.
- **Kuvvetler:** temas kuvvetleri turuncu, eklem kuvvetleri camgöbeği ok. **Hava:** o anki duman (rüzgâr tünelinde akım çizgileri ve aerodinamik kuvvet, mor ok). **Buhar yoğunluğu:** kayıttaki buharın görünmez kısmı da, sıvısının renginde (buhar sisi her zaman çizilir); en yoğun buhar ve sis, sıvının kütlesi, buharlaşan, kaynayan ve yoğuşan kütleyle birlikte zaman çizelgesinin **Sıvılar** grubundadır.
- **Kablolar** render'da simülasyondaki iplerin kendisi olarak çizilir: sarkar, gerilir ve çekilen fiş yuvasından çıkar. Render sahnesi yalnızca izlenir; içindeki parçalar ve kablolar taşınamaz.
- **Makineler de oynatılır:** robot kolu kaydedilen eksen açılarıyla, tutucunun parmakları ve vantuz yollarıyla, silindirlerin milleri konumlarıyla, bant yürüyüşüyle, lambalar, ışık perdesi ve PLC durumlarıyla çizilir; ışık perdesinin ışınları ve fotoelektrik sensörün ışığı kesildikleri yerde biter; besleyicinin getirdiği kolilere kaydın neresinde ortaya çıktılarsa orada görünür, alındıklarında kaybolur.
- Kanal aramasında yazarken Boşluk ve ok tuşları metne gider; oynatma kısayolları ancak kutunun dışındayken çalışır.
- **Zaman çizelgesi:** kaydın tamamı tek zaman ekseninde, katlanabilir gruplarda: olaylar (arızalar, uyarılar, çarpmalar, bilgi), her programlanabilir kart için seri porta yazdıkları, kesmeleri (her işleyici girişinden RETI'sine bir çubuk: `TIMER0_OVF`, `USART_UDRE` …) ve kıpırdayan pinleri kenar kenar (ATmega328P kartlarında yonganın kendi mantık çözümleyicisinden; ESP32 kartlarında yazılımın sürdüğü `GPIOn` pinleri, iki modda da), sonra makineler (silindirlerin konumu, hızı, hazne basınçları, kuvveti ve harcanan hava ya da debi; kompresör ve hidrolik ünitenin basıncı, pompa ve emniyet debisi, motor gücü, yağ sıcaklığı; tutucular, bantlar, ışık perdeleri, fotoelektrik sensörler, sınır anahtarları, PLC adımı ve çevrim süresi, kol eksenleri, basınçlı kaplar ve kanatlar), devre sinyalleri ve düğüm gerilimleri, eklem açıları, gövdelerin hızı ve sahnenin temasları. Her grup önce hikâyeyi anlatan şeritleri gösterir (en çok 8; hiç değişmeyen büyüklükler gizli), başlığındaki **+N** gerisini açar. Oynatma anı dikey çizgidir; bir yere tıklayınca oynatma oraya gider, sol tuş basılı sürüklenince oynatma imleçle ileri geri gider. Tekerlek şeritleri kaydırır, Ctrl+tekerlek yakınlaştırır, Shift+tekerlek ya da orta tuşla sürükleme zamanda kaydırır, çift tık bütün koşuyu gösterir; imlecin altındaki şeridin o andaki değeri üstte yazar. Yalnız 0 ya da 1 olan kanallar (PLC bobinleri ve girişleri, bir pinin durumu, atan sigorta) da mantık izi olarak çizilir. Pin izleri ve kesmeler `.rwanalysis` dosyasına da kaydedilir. ESP32 kartlarında donanım uyumlu kipte kesmeler de çizilir: her işleyicinin girişinden dönüşüne bir çubuk, adını kesme matrisinin o kesmeye bağladığı kaynaktan alır (`CCOMPARE0` RTOS tiki, `TG0_T0`, `GPIO`, `UART0` …; APP çekirdeğininkilerin sonunda `(APP)`). Hızlı kipte yonganın çekirdeği çalışmadığından kesme çizilmez.
- **Grafikler:** kaydedilen her kanal. Grafiğe tıklayınca ya da sürükleyince o saniyeye atlanır. **Shift+tık** A imlecini, bir sonraki Shift+tık B imlecini koyar; köşedeki kutu her kanalın iki imleçteki değerini, Δt, Δy ve 1/Δt'yi verir (sağ tık imleçleri kaldırır). **Ctrl+tekerlek** imlecin çevresinde yakınlaştırır, **Ctrl+sürükle** sürüklenen aralığa yakınlaştırır, orta tuş kaydırır, çift tık yeniden tümünü gösterir; y ekseni görünene göre ayarlanır, düz tekerlek sayfayı kaydırmayı sürdürür. Olaylar grafiğin üstünde çentiklerle görünür (arıza kırmızı, uyarı sarı, çarpma mor). **Frekans (FFT)** seçili kanalların genlik spektrumunu çizer. Farklı birimde iki kanal seçilince ikincisi sağdaki kendi ekseninde çizilir.
- **Parçalar · gerilme:** her parçanın en kötü anı ve emniyet katsayısı. Satıra tıklayınca o ana gidilir.
- **Isı** sekmesi ısınması hesaplanan parçayı yukarıdan bir ısı haritası olarak gösterir: renkler gökkuşağı, ısı kamerası ya da gri, yanında °C ölçeği; en sıcak ve en soğuk nokta ve her ısı kaynağı (kartın bileşenleri) sıcaklığıyla etiketli, imlecin altındaki noktanın konumu ve sıcaklığı üstte. Harita üzerinde sürüklenen çizginin boyundaki sıcaklık sağdaki ikinci grafikte çizilir; ilk çizgi en sıcak noktadan geçer. **Shift** ile sürüklenen kutu bir bölge kutusudur: içindeki en düşük, en yüksek ve ortalama sıcaklık kutunun üstünde yazar. **Film** düğmesi haritanın kayıt boyunca ısınıp soğumasını sabit ölçekle GIF ya da MP4 olarak kaydeder. Üstteki grafik parçanın en yüksek ve ortalama sıcaklığını zamanla gösterir.
- **Günlük** sekmesi; sonuçlar `.rwanalysis` ya da CSV olarak saklanır.
- **Çalışma belgesi:** kaydedilen render (`.rwanalysis`) projenin bir belgesidir. Sonucu, ayarlarını ve hangi dünyada alındığını tutar. İlk **Kaydet** onu projenin klasörüne, dünyasının yanına önerir; sonrakiler kendi dosyasına yazar. Proje gezgininde **Çalışmalar** altında durur. Tıklanınca önce kendi dünyası açılır, sonra render penceresi çalışmayla birlikte gelir. Sağ tıkta **Yeniden koş** çalışmayı dünyasının şimdiki hâli üzerinde aynı ayarlarla yeniden alır ve dosyasına yazar. **Bütün çalışmaları sırayla koş** projedeki her çalışmayı arka arkaya koşar (render sırası). Koşu arka planda sürer, durum çubuğu hangisinin koştuğunu yazar. Alttaki rapor düğmesi render'ı tek bir HTML sayfası olarak yazar ve açar: enerji, hız, gerilme ve güç grafikleri, raporların tabloları ve olaylar; sayfa dışarıdan hiçbir şey yüklemez, çevrimdışı açılır ve yazdırılır.

**Canlı girdiler de kaydedilir.** Kayıt sürerken elle verdiğiniz her girdi, etkili olduğu simülasyon anıyla birlikte saklanır: kumanda raporları (çubuklar, tetikler, tuşlar, hareket; yalnızca değiştiklerinde), kumandayı açıp kapama, eşleştirme, seri monitörden gönderilen metin, USB tak / çıkar, IR tuşları, bant başlat / durdur, ışık perdesi testi ve fırlatma anahtarı. Render bunları aynı anlarda yeniden uygular; **Günlük** sekmesi kaç girdinin oynatıldığını yazar. Nesneleri fareyle sürüklemek henüz kaydedilmez.

Render'ın adım boyunu **Doğruluk** belirler. **Otomatik**'te (varsayılan) dünya önce kaba, sonra ince adımla yürütülür ve iki sonuç karşılaştırılır: her nesnenin yolundaki fark gittiği yolun %1'inin (az gidenlerde boyunun %1'inin, en çok 0,5 mm'nin), her parçanın en büyük yükündeki ve her esnek gövdenin en büyük eğilmesiyle gerilmesindeki fark %5'in altına inince durulur. Her adımda esnek gövdelerin parçaları ve buharlaşan sıvının üstündeki havanın hücreleri de incelir; **Parça sayısı** kendiniz verdiğiniz gövde olduğu gibi kalır. Gerilme, hava ve ısı bir kez, seçilen adımda çözülür; çok zorlanan parçanın ağı da en zorlandığı yerde, en büyük gerilmesi %5'ten az değişene kadar kendiliğinden incelir. Seçilen adım ve kalan fark sonucun altında yazar; adım inceldikçe küçülmeyen bir fark (üst üste devrilen parçalar gibi) "adımla yakınsamıyor" diye belirtilir. Adımı kendiniz de seçebilirsiniz: **Hızlı**, **Standart**, **Hassas** ya da **Referans**. Girdiler aynı olsa da kaotik bir hareket (ör. tutunma kaybındaki bir uçak) canlı koşudan zamanla biraz ayrışabilir.

## Tezgâhla karşılaştırma

Simülasyonun gerçeğe ne kadar yakın olduğunu en iyi aynı düzeneği tezgâhta çalıştırıp ölçerek görürsünüz. Render penceresinin **Grafikler** sekmesinde **Tezgâh ölçümü içe aktar (CSV)** ile bir ölçüm kaydı açın, soldan karşılaştırılacak simülasyon kanalını (ör. servonun akımı) seçin ve **Seçili kanalla karşılaştır**'a basın. İlk sütun zamandır; birimini başlığı söyler (`t_ms`, `Zaman (µs)`, `millis()`; söylemezse saniye). Sütunları virgül, noktalı virgül, sekme ya da boşluk ayırabilir, ondalık nokta ya da virgül olabilir; osiloskopların başlığın altına yazdığı birim satırı da okunur. Yarım kalmış satırlar atlanır.

RobotWin iki sinyali zamanda hizalar, ölçümü grafiğe turuncu çizer ve şunları yazar:

- **gecikme:** ölçüm kaydının simülasyona göre ne kadar kaydığı;
- **ölçüm ≈ k × sim + c:** gerçek parçanın modelden oransal farkı (örneğin klon servo 1,30×);
- RMSE, en büyük fark ve zamanı;
- **uyum:** farkın ölçüm aralığının %10'u içinde kaldığı zamanın oranı;
- **ilk ayrılma:** iki sinyalin 50 ms'den uzun süre ayrıldığı ilk an (örneğin kolun gerçekte bir yere takıldığı an).

Kayıt biçimi: ilk satır başlık, ilk sütun zaman. Başlıkta `ms` ya da `us` varsa birim ona göre alınır, yoksa saniye kabul edilir. Ayırıcı virgül, noktalı virgül ya da sekme olabilir; ondalık virgül de olur. Başlığında `mA` / `mV` olan sütunlar A / V kanallarıyla karşılaştırılırken otomatik çevrilir.

Örnek kayıt çizimi (Arduino + INA219, servonun beslemesine seri):

```cpp
#include <Wire.h>
#include <Adafruit_INA219.h>
#include <Servo.h>
Adafruit_INA219 ina;
Servo s;
void setup() {
  Serial.begin(115200);
  ina.begin();
  s.attach(9);
  Serial.println("t_ms,akim_mA");
}
void loop() {
  unsigned long t = millis();
  s.write((t / 1000) % 2 ? 135 : 45);   // simülasyondaki komutla aynı hareket
  Serial.print(t); Serial.print(','); Serial.println(ina.getCurrent_mA());
  delay(5);                             // 200 Hz
}
```

Seri monitör çıktısını `.csv` olarak kaydedip içe aktarın. Aynı çizimi simülasyondaki karta da yükleyin ve render alın.

## Fare ve klavye

| Fare | İşlev |
| --- | --- |
| Nesneyi sol tuşla sürükle | Taşı (takılı her şeyle birlikte); dünya çalışırken [tutup çek](#çalışan-dünyada-parçayı-çekmek) |
| Shift + sürükle | Yüksekliği değiştir |
| Alt + sürükle | 5 mm ızgarayı yok say |
| Boşlukta sol tuşla sürükle | Görünümü döndür |
| Sağ tuşla sürükle | Kaydır |
| Tekerlek | Yakınlaştır |
| Nesneye çift tık / boşluğa çift tık | Odaklan / üstten görünüm |

| Tuş | İşlev |
| --- | --- |
| K | Kablo çek |
| B | Bağla |
| H | Bağ: iki parçayı yüzünden, kenarından, ekseninden ya da noktasından yerleştir. Enter ekler, Tab imlecin altındaki sıradakine geçer, Geri son seçimi, Esc hepsini bırakır |
| W / E / R / Y / T / Q | Taşı / döndür / ölçekle / hepsi bir arada / dikdörtgen tutamacı / tutamaçsız |
| Ctrl+C / Ctrl+X / Ctrl+V | Kopyala / kes / yapıştır (takılı olanlarla) |
| Ctrl+Shift+V | Seçilinin üstüne takılı olarak yapıştır |
| F2 | Yeniden adlandır |
| Ctrl+Alt+F | Görünüme taşı |
| Ctrl+Shift+F | Görünümle hizala: seçili parça kameranın yerine ve yönüne gelir (önü, +X, kameranın baktığı yöne) |
| Ctrl+E / Ctrl+Shift+E | 15° döndür / ters yönde |
| Ctrl+D | Çoğalt |
| Del | Sil |
| Ctrl+Z / Ctrl+Y | Geri al / yinele |
| Shift+F | Kamera seçili nesneyi takip etsin |
| F | Seçime / her şeye sığdır |
| Esc | İptal, seçme aracına dön |

Nesneler yalnızca simülasyon dururken taşınabilir. Konumu ve açıyı denetçideki **Konum ve yön** alanlarına sayı yazarak da girebilirsiniz.

### Sahne ağacının menüsü

**Sahne** sekmesindeki bir satıra sağ tıklayınca: **Kes**, **Kopyala**, **Yapıştır**, **Bunun üstüne takılı olarak yapıştır**, **Yeniden adlandır** (F2, ad satırda kutuya döner), **Çoğalt**, **Sil**, **Yalnız bunu sil**, **Odakla**, **Görünüme taşı**, **Görünümle hizala**, **Görünümü seçime hizala** (kamera parçanın gözünden, +X yönüne bakar: bir kamera parçasının ne göreceği), **Sahnede referansları bul** ve **Oluştur ▸** (boş nesneler, gövde şekilleri, kütüphanenin her hazır parçası kategorisine göre **Parça ▸** altında, akımla yanan LED ve lambalar **Işık ▸**, buzzer ve hoparlörler **Ses ▸** altında, ayrıca kart, parça, mekanik ve ortam sekmeleri). Kopyalama, çoğaltma ve silme parçaya takılı olan her şeyi, aralarındaki bağlantıları, kabloları ve ilişkileri birlikte alır; kopyalanan bir kol başka bir dünyaya da bütün olarak yapıştırılır. Boş yere sağ tık yapıştırma ve oluşturmayı açar.

**Varsayılan üst nesne yap**: bundan sonra eklenen, yapıştırılan ya da çoğaltılan her nesne, durduğu yerde o nesneye takılır. Örneğin bir robot gövdesi seçilirse sensörler ve kartlar doğrudan gövdeye bağlanır. Birlikte gelen bir montaj tabanından takılır, parçaları tabanda kalır. Varsayılan üst nesne ağaçta kalın yazılır; aynı menüden kaldırılır ve dünyayla kaydedilir.

### Taşı, döndür, ölçekle tutamaçları

Seçili parçanın üstündeki tutamaçlar soldaki araç şeridiyle ya da W, E, R, Y, T ile seçilir (Y ve T aynı düğmenin grubundadır), Q onları kaldırır. Montaj'da ve Dünya'da aynıdır.

- **Taşı (W):** bir ok o eksen boyunca, renkli kareler iki eksenin düzleminde (kare kameraya bakan çeyrekte durur), ortadaki kare ekran düzleminde taşır.
- **Döndür (E):** kırmızı, yeşil, mavi halkalar X, Y, Z çevresinde döndürür (halkanın kameraya bakan yarısı görünür); dış beyaz halka bakış ekseni çevresinde, halkaların içi serbest döndürür. Sürüklerken dönülen açı sarı bir dilimle gösterilir, değer görünümün altında yazar.
- **Ölçekle (R):** eksen uçlarındaki küpler o eksende, ortadaki küp üç eksende birden boyutlandırır (gövdeler ve arazi nesneleri; hazır parçaların boyu modelinden gelir).
- **Hepsi bir arada (Y):** üçü birlikte.
- **Dikdörtgen (T):** Parçanın kameraya en çok bakan yüzünde, şekil kutusu boyunca bir dikdörtgen çizilir: köşelerinde mavi noktalar, ortasında pivot halkası vardır. Bir kenarı ya da köşeyi sürüklemek parçayı o yüzün eksenlerinde boyutlandırır; karşı kenar yerinde kalır, köşede **Shift** oranı korur. İçini sürüklemek parçayı o düzlemde taşır. Bir köşenin hemen dışından sürüklemek onu yüzün normali çevresinde, ortası çevresinde döndürür. Boyut adımı, ızgara ve döndürme adımı geçerlidir, **Alt** serbest bırakır. Gövdeler ve arazi nesneleri boyutlandırılır.
- **Köşe yakalama (V):** parçayı serbestçe ya da taşı tutamacının ortasından sürüklerken V basılı tutun: parçanın imlece en yakın köşesi tutulur ve imleç başka bir parçanın köşesine yaklaşınca iki köşe tam üst üste gelir (köşeler parçanın kendi eksenlerindeki şekil kutusunun köşeleridir); kutular, kartlar ve parçalar kenar kenara dizilir. Yakında köşe yoksa tutulan köşe imlecin altındaki yüzeye oturur (köşeden yüzeye). V basılıyken tutamaçlar seçili parçanın imlece en yakın köşesine geçer (pivotu köşeye): taşı tutamacı o köşeyi taşır, döndür ve ölçekle tutamaçları o köşe çevresinde döndürür ve büyütür; V bırakılınca tutamaç parçanın kendi pivotuna döner.
- **Yüzeye oturtma (Ctrl+Shift):** parçayı serbestçe sürüklerken ya da taşı tutamacının ortasından sürüklerken Ctrl+Shift basılı tutun: parçanın tabanı imlecin altındaki yüzeye (başka bir parçanın, arazinin ya da zeminin) oturur; parçanın kendisi ve üstüne takılanlar hesaba katılmaz.
- **Bakışla döndürme (Ctrl+Shift+tık, döndürme tutamacıyla):** döndürme tutamacı açıkken (E) Ctrl+Shift basılı bir yüzeye tıklayın. Seçili parça, kendi +X ekseni (kamera ve mesafe sensörü bu yöne bakar) o noktaya bakacak biçimde döner, yan yatmaz. Üstüne takılanlar onunla birlikte döner.
- **Pivot / Merkez** (**Izgara ve eksen** penceresinde): tutamaç parçanın pivotunda ya da şeklinin ortasında durur. **Yerel / Dünya:** eksenleri parçanınkiler ya da dünyanınkiler (ölçek her zaman yereldir).

**Arazi modu.** Görünümün solundaki araç çubuğu iki modla başlar: **Nesne** (seç, taşı, döndür …) ve **Arazi**. Arazi'de çubuğun araçları zeminin araçlarıdır: yükselt, alçalt, yumuşat, düzleştir, yüksekliğe ayarla, pürüz, aşındır, teras, sıkıştır, sürükle, rampa, damga, boya ve yol (tuşlar 1–0, U, I, O ve Y). Sağdaki geniş panel o zaman seçili aracındır: fırçası (boyut, güç, sertlik; sürükleyerek ya da yazarak; şekli daire, kare, kaya ya da leke, dönüşü Q / E), aracın aldıkları (hedef yükseklik, damga, dokusuyla yüzey katmanı), geçmiş ve zeminin boyutu. Bir nesne seçmek Nesne moduna döndürür. Taş, ağaç ve koni gibi arazi nesneleri paletin Ortam sekmesindedir.

**Işıklar.** Ortam sekmesindeki **Işıklar** nokta, spot, yönlü ve alan ışığını kendi nesneleri olarak koyar; Bileşen ekle → **Işık** herhangi bir parçaya ışık takar. Işığın kartında türü, ışık akısı (lm; yönlü ışıkta aydınlık, lx), renk sıcaklığı (K), menzili ve spotun koni açısıyla tam şiddetli iç konisi vardır; ışık nesnesinin −Z yönünde parlar, döndürme aracıyla yönlenir. Seçili ışığın menzili (nokta ışıkta üç çember), spotun konisi (zemine değdiği yerde biter) ve yönü görünümde çizgiyle durur; küçük kareleri sürükleyerek menzil, koni açısı ve iç koni ayarlanır, bırakınca tek bir geri alınabilir düzenleme olur. Işık sensörleri sahne ışıklarını görünümün çizdiği gibi alır.

**Güneş ve pozlama.** Sahne ağacının Ortam bölümündeki **Güneş** satırı seçilince görünümde güneşin durduğu yerde turuncu bir kare çıkar; sürüklemek güneşi gökte dolaştırır (yükseklik ve yön), görünüm de sensörler de onu oradan alır. Kartında güneşin kendi aydınlığı (**Güneş (lx)**: açık öğle 100 000, bulutlu 20 000, kapalı yerde 0), odanın ışığı ve **Pozlama** vardır. Pozlama kapalıyken her ışık kendi ölçeğinde görünür (bir lamba 60 lx'te, güneş 50 000 lx'te tam beyaz); **Elle** açılınca bütün ışıklar (oda, güneş, sahne ışıkları, LED'ler) tek bir kameranın pozlamasıyla çizilir: EV100 değerinde tam beyaz 1,2·π·2^EV lx'tir (EV 7 ≈ 480 lx bir ofis, EV 15 ≈ 124 000 lx güneş). Pozlama yalnız görüntüyü değiştirir, fiziği değil.

Taşıma ızgaraya, döndürme 15° adımlarla yapışır; **Alt** basılıyken serbesttir. Parçaya takılı olan her şey (servo kolu, sensör, kablolar) onunla birlikte gider; aradaki menteşelerin yeri ve ekseni de döner.

## Kaydetme

**Kaydet** (Ctrl+S) dünyayı `.rwworld` dosyası olarak saklar. İçindeki kartlar tam projeleriyle (devre, PCB, kod) birlikte kaydedilir; dosyayı başka bir bilgisayarda açtığınızda her şey hazırdır.

---

[← Önceki: 6. Montaj](06-montaj.md) · [İçindekiler](README.md) · [Sonraki: 8. Ölçü aletleri →](08-olcu-aletleri.md)
