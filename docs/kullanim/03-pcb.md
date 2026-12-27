# 3. PCB

**PCB** sayfası (araç çubuğunun başındaki **PCB** düğmesi, Alt+2) devrenizi baskılı devre kartına dönüştürür: parçaları yerleştirir, bakır yolları çizer, kuralları denetler ve üretime gönderilecek dosyaları çıkarırsınız.

![PCB sayfası](../images/pcb.png)

## Şemadan karta

1. Devreyi **Devre** sayfasında çizin.
2. **PCB** sayfasına geçin. Şemadaki parçalar karta gelir; bağlanması gereken pinler ince çizgilerle (bağlantı çizgileri) gösterilir.
3. Şemayı sonradan değiştirirseniz PCB sayfasına döndüğünüzde kart kendiliğinden güncellenir, yerleşiminiz korunur. Değişiklik yerleşimden bir şey götürecekse (karttan kalkan ya da ayak izi değişen parça, artık olmayan hatlardaki iz ve via'lar) kart olduğu gibi kalır ve sayfanın üstünde ne olacağı söylenir: **Kartı güncelle** ile uygulanır. O zamana kadar **Güncelle** düğmesi vurgulu durur, üzerine gelince her değişikliği listeler. Karttan kalkan parçanın yeri hatırlanır; şemaya geri dönerse oraya konur. Kart parçaları adlarıyla değil kimlikleriyle izler: bir parçanın adını değiştirmek (R1 → R7) onu yerinde bırakır. Bir hattın adı değişince (etiketi yeniden adlandırmak, ya da adsız bir hattın adını aldığı parçanın adı değişince) izleri, via'ları ve dolguları yeni adıyla kalır; eskiden artık olmayan hattın bakırı diye silinirdi.
4. **Parça ekle** ile kütüphaneden doğrudan karta parça koyabilirsiniz; parça şemaya da eklenir.

![Kart güncel değil: güncellemeden önce soruyor](../images/pcb-ask.png)

## Birden çok kart

Bir şema birden çok kartın devresi olabilir: ana kart ve bir ön panel, bir sensör kartı. Şemada bir parçayı seçip denetçinin **Kart** kutusundan bir kart seçin ya da yeni bir ad yazın; parça o kartın düzenine geçer. PCB sayfasında parçaları seçip sağ tık → **Karta taşı** da aynı işi yapar; ayak izleri öbür karta geçer. Proje birden çok kart taşıyınca PCB sayfasının araç çubuğunda kart seçici çıkar: her kartın kendi düzeni, kuralları ve üretim dosyaları vardır.

Araç çubuğundaki **…** listesinde **Yeni kart**, **Kartı yeniden adlandır**, **Kartı kaldır** ve **Demetler** bulunur; aynı komutlar kart seçiciye sağ tıklayınca ve komut paletinde de çıkar. Kaldırılan kartın parçaları ana karta geçer. Ana kart kaldırılamaz.

Kartlar arasındaki kablolar **Demetler** penceresindedir. Bir demet bir karttaki konnektörü öbür karttaki konnektöre bağlar; telleri pin pin, konnektörlerin pin sırasıyla eşleşir (**Ters**: A'nın son pini B'nin ilk pinine, ters çevrilmiş bir şerit kablo gibi). Uzunluğu milimetre olarak yazılır.

Şemada kart değiştiren bir hat, iki karttaki konnektör pinlerinden geçmelidir; ERC bunu denetler:

| Kural | Ne zaman |
| --- | --- |
| `net-crosses-boards` (hata) | Bir hat iki kartta pin taşıyor ama o hattın hiçbir demet teli bu kartları birleştirmiyor |
| `harness-shorts-nets` (hata) | Bir demet teli iki ayrı hattı birleştiriyor (örneğin ters takılmış bir kablo) |
| `harness-pin-count` (hata) | Demetin iki ucundaki konnektörlerin pin sayısı farklı |
| `harness-end-missing` (hata) | Demetin ucundaki parça şemada yok |
| `harness-open-end` (uyarı) | Bir tel, öbür kartta hiçbir yere bağlı olmayan bir pine gidiyor |
| `harness-same-board`, `harness-not-connector` (uyarı) | İki uç aynı kartta; bir uç konnektör değil |

Simülasyon bütün kartları tek devre olarak çözer; demet telleri ideal bağlantıdır. Montaj'da her kart ayrı bir nesnedir; demetin telleri, demette yazan boyda ve kalınlıkta kablolar olarak iki kartın konnektörleri arasına takılır. Birden çok kartlı bir proje dünyaya da bütün kartları ve demetiyle gelir; projesinin dosyası varsa ona bağlı kalır. Örnek: **İki Kart: Ön Panel**.

## Kart ayarları

**Kart ayarları** düğmesi şunları açar:

- Bakır katman sayısı: **2**'den **32**'ye kadar çift sayılar (Üst bakır, İç 1 … İç 30, Alt bakır). Seçilen yığın kart kalınlığına sığmıyorsa pencere en az gereken kalınlığı yazar; kalınlığı artırın ya da prepreg'i inceltin.
- Kart kalınlığı, bakır ağırlıkları, dielektrik.
- Kör / gömülü via'lar.
- Hat sınıfları (yol genişliği ve boşluk) ve üretim kuralları. Via'ların halkası ve iki via deliği arası ayrıca verilebilir (üreticiler pedden dar halkaya izin verir; 0 = ped değeri).
- **Üretici:** kartın gideceği üretici (JLCPCB, PCBWay, OSH Park). Pencere, üreticinin kendi sayfasında yayımladığı standart sınırları bu kartın katman sayısı ve bakır ağırlığına göre yazar (yol/aralık, delik, ped ve via halkası, delik aralıkları, kenar, maske köprüsü) ve kaynağını gösterir; **Sınırları kurallara yaz** bunları üretim kurallarına koyar, DRC de onlarla denetler. Üretime hazırlık ekranı kartı seçilen üreticinin sınırlarıyla ayrıca denetler (kartın kopyasında, aynı DRC ve DFM denetçileriyle); katman sayısı ya da bakır ağırlığı üreticinin yaptığını aşıyorsa bunu hata olarak yazar. Üreticiler değerlerini zamanla değiştirir: sipariş öncesi güncel sayfalarına bakın.

![Kart ayarları: 12 katmanlı yığın](../images/pcb-stackup.png)

Kart kenarını sol araç çubuğundaki **kart kenarı** aracıyla çokgen olarak çizebilir, **montaj deliği** ekleyebilirsiniz.

## Yerleştirme

- Parçaları fareyle sürükleyin. **R** döndürür, **F** parçayı alt / üst yüze çevirir, **L** kilitler.
- **Yerleştir** düğmesi bağlantılara göre otomatik yerleşim yapar; kilitli parçalar yerinde kalır.
- **Ortak seçim:** devrede seçtiğiniz parça PCB'de de seçili olur, PCB'de seçtiğiniz devrede; Montajda ayrı nesne olarak duran parça (motor, sensör, batarya…) Montajda da seçilir, Montajda seçtiğiniz de devrede ve PCB'de; bir dünyada o projenin kartları (örneğin bir test dünyasındaki kopyaları) varsa parça her kopyada kendi 3B modeliyle mavi yanar ve ilk kart seçilir (yalnız parça kimliğiyle eşleşir, başka bir kartın aynı adlı R1'i alınmaz); baktığınız görünüm yerinden oynamaz; parçayı başka sayfada seçip bu sayfaya döndüğünüzde parça seçili bekler ve ekranın dışındaysa ölçek korunarak ortaya getirilir (Montajın 3B görünümünde bakış ona döner). PCB'de yakınlaştırdığınız yer de sayfalar arasında korunur (kart yalnız ilk açılışta ya da yeni parça gelince bütün olarak sığdırılır). 3B kart görünümünde de seçili parça vurgu renginde bir kutuyla çerçevelenir. Simülasyon çalışırken PCB'de seçtiğiniz parçanın panelinde **Canlı değerler**: içinden geçen akım (MOSFET'te ID ve VGS, servoda açı, motorda devir), sıcaklık, en yakın olduğu sınır (yüzdesiyle) ve her pedin gerilimi; saniyede birkaç kez yenilenir. Parça kimliğiyle çalışır: yeniden adlandırılmış parça yine aynı parçadır. **Ayarlar → Dünya ve düzenleme → Ortak seçim** kapatır. Görünümü de o parçaya götürmek için parçaya sağ tıklayıp **Git** menüsünden sayfayı seçin.

## Yol çizimi

### Elle (etkileşimli)

1. **X** tuşuna basın (yol aracı).
2. Bir pede tıklayın ve fareyi hedefe doğru götürün. Yol, engellerin etrafından dolaşır ve boşluk kurallarına uyar.
3. Tıklayarak ara noktaları sabitleyin; hedef pede tıklayınca biter.

| Tuş | İşlev |
| --- | --- |
| V | Via koy ve katman çiftinin öbür katmanına geç (çift Katmanlar sekmesinde; varsayılan üst ↔ alt, 4 ve 6 katmanda iç katmanlar da seçilebilir) |
| PgUp / PgDn | Via ile üst / alt katmana geç |
| / | Açı yönü (önce çapraz / önce düz) |
| Boşluk | 45° / 90° mod |
| W / Shift+W | Yol genişliği: sonraki / önceki |
| Backspace | Son parçayı geri al |
| Enter veya çift tık | Bitir |
| Esc | İptal |

Çizilmiş bir yolu **G** ile sürükleyebilirsiniz; bağlı uçlar da gelir.

### Otomatik

**Rota çiz** düğmesi tüm bağlantıları otomatik çizer: bütün katmanlarda arar, hat sınıfı genişlik ve boşluklarına uyar, gerekirse iç düzlemlere via atar. Birkaç kez dener ve en iyisini bırakır; durum çubuğu denemeyi ve çizilen bağlantıyı sayar, **Durdur** o ana kadarki en iyisini alır.

## Bakır alanlar (dolgu)

1. **Z** ile dolgu alanı çizin veya hazır **+ GND (üst)** seçeneğini kullanın. 4 ve daha çok katmanlı kartlarda **+ GND düzlemi (İç 1)** de vardır.
2. **Doldur** ile alanları doldurun. **B** doldurur, **Ctrl+B** dolguyu boşaltır.

Dolgu, boşluk, ısıl bağlantı (thermal relief), öncelik ve ada temizleme kurallarına göre yapılır.

## Damla (teardrop)

Araç çubuğundaki **Damla** düğmesi damlaları açar: ince bir hattın ped ya da via'ya girdiği yerde bakır pedden hatta doğru genişler, böylece delik kayarsa, aşındırma yerse ya da kart esnerse bağlantı kopmaz. Paneldeki ayarlar: pedlerde ve via'larda ayrı ayrı, eğri ya da düz kenar, uzunluk ve genişlik pedin boyutunun yüzdesi olarak (varsayılan %50 ve %100) ve en fazla uzunluk / genişlik (mm). Damla hattın kendi çizgisi boyunca durur; hat pedin ortasından girmese de onunla hizalıdır ve pedin kenarından taşmaz. Başka bir hatta kural aralığından yakın düşecek damla önce daraltılır, olmuyorsa hiç konmaz; bu yüzden DRC'yi bozmaz. Damlalar saklanmaz, hatlardan her an yeniden çıkar: çizimde, Gerber bakır katmanlarında (bölge olarak) ve başka hatların dökümlerinde (çevrelerinde aralık bırakılır) hep güncel haliyle bulunur. Ayar değişince dökümler yeniden doldurulur. KiCad'e verilen dosyaya damlalar yazılmaz; KiCad'de kendi damla ayarıyla yeniden üretilir.

## Çizim araçları ve via

Araç şeridi kartın sol kenarında durur (≡ tutamağından başka bir kenara, köşeye ya da ayrı pencereye taşınır). Köşesinde küçük üçgen olan düğmeler araç gruplarıdır: basılı tutunca ya da sağ tıklayınca gruptaki araçlar adlarıyla açılır, seçilen araç düğmenin yüzü olur. **Çizim** düğmesi ise çizim araçlarını yanında kendi şeridinde açar ve kapatır.

- **Çizim** şeridi: **Çizgi** (her bitiş yeni çizginin başı olur, Esc bitirir), **Dikdörtgen** (iki karşı köşe), **Daire** (merkez, çevreden bir nokta), **Yay** (merkez, başlangıç, bitiş), **Çokgen** (köşeler; çift tık, ilk köşe ya da Enter kapatır), **Bezier eğrisi** (başlangıç, bitiş, sonra iki denetim noktası) ve **Resim…** (bir kartın fotoğrafı, bir çizim; seçili katmana konur, yarı saydam görünür, tıklanınca seçilir ve taşınır; Gerber'e ve üretime girmez, KiCad'e `image` olarak gider). Backspace son noktayı geri alır. Tuvalin sol üstündeki seçenek çubuğundan katman (üst / alt serigrafi, üst / alt montaj, çizimler), çizgi kalınlığı ve **Dolgulu** seçilir. Serigrafideki şekiller Gerber'e yazılır (dolgulu olanlar taranarak), KiCad'e `gr_line`, `gr_rect`, `gr_circle`, `gr_arc`, `gr_poly`, `gr_curve` olarak gider; bir pedin üstüne düşen serigrafi çizimini DRC bildirir. Şekiller seçilir, taşınır (M), silinir; seçim süzgecinde **Çizimler** olarak geçer.
- **Silici** (sol şeritte, çöp kutusu biçimli): her tıklama altındaki öğeyi siler (yol, via, parça, yazı, çizim …; seçim süzgecinin izin verdikleri). Her silme Ctrl+Z ile geri alınır.
- **Tam ekran artı imleç** ve **İmleç kutupsal (uzaklık ve açı)** (Katmanlar sekmesi): imleçten kartın iki kenarına uzanan ince bir artı çizilir; durum satırındaki imleç yeri x, y yerine başlangıç noktasına uzaklık (r) ve açı (θ, saat yönünün tersine) olarak yazılır. Seçimler saklanır.
- **Ratsnest eğri çizilsin** (Katmanlar sekmesi): bağlanmamış hatların çizgileri hafif eğri çizilir, aynı sıradaki üst üste binen çizgiler ayırt edilir. Seçim saklanır.
- **Yerel ratsnest**: Katmanlar sekmesinde **Ratsnest** kapalıyken seçili parçaların bağlantı çizgileri görünür. Bir parçaya sağ tık ▸ **Yerel ratsnest'i göster** onunkileri seçim kalkınca da gösterir; aynı yerden gizlenir. Sık bir kartta yalnız yerleştirilen parçanın bağlantılarını görmeye yarar.
- **Yazı kutusu**: Yazı penceresinde Enter ile birden çok satır yazılabilir. **Kutu genişliği** verilirse satırlar o genişliğe göre sözcük sözcük kayar; **Çerçeve** kutunun çevresine yazı kalınlığında bir çizgi çizer. Satırlar kutunun içinde soldan ve yukarıdan dizilir, kutu yazının yerinde ortalanır ve onunla döner. Gerber'e serigrafi olarak, KiCad'e gr_text_box olarak gider; kopyalanınca ayarları korunur.
- **Tablo** (Çizim grubunda): sol üst köşeye tıklanınca 3 × 3 bir tablo seçili katmana konur ve düzenleyicisi açılır. Hücreler bir ızgarada yazılır (Enter yeni satır); **+ Satır / − Satır / + Sütun / − Sütun** öbür hücrelerin yazısını korur; üst satırda her sütunun genişliği, sol sütunda her satırın yüksekliği (mm), altta yazı boyu, çizgi kalınlığı ve katman verilir. Yazılar hücrenin solundan ve üstünden başlar; alt katmanda tablo ve yazıları aynalanır. Tablo seçilir, taşınır (M), çift tıkla ya da E ile düzenlenir, tek adımda geri alınır; Gerber'e serigrafi olarak (serigrafi DRC'si de görür), KiCad'e `table` olarak gider.
- **Kilitleri geçersiz kıl** (Katmanlar sekmesi): açıkken kilitli parçalar da taşınır, döndürülür ve çevrilir; kilit üstlerinde kalır. Seçim saklanır.
- **Ön ayar** (Katmanlar sekmesinin başında): **Tüm katmanlar**, **Üst taraf**, **Alt taraf**, **Yalnız bakır** ya da **Yalnız etkin katman** tek seçimde gösterilir; taraf seçilince etkin katman da o olur.
- **Görüş alanları** (Katmanlar sekmesi, ön ayarın altında): şimdiki görünümü (yerini ve yakınlığını) bir adla **Kaydet**. Listede ada tıklamak o görünüme döner, çöp kutusu siler. Aynı adla kaydetmek eskisinin yerine geçer; görüş alanları kartla kaydedilir.
- **45° kısıtı** (görünüm çubuğunda ızgaranın yanındaki açı düğmesi): çizilen çizgiler ve çokgenler, dolgu, yasak bölge ve kart kenarı köşeleri bir önceki noktadan yalnız yatay, dikey ya da 45° gider; imleç o doğrultu üstünde ızgaraya oturur. Mıknatısın yakaladığı nokta (ped, yol ucu) yakalandığı yerde kalır. Seçim saklanır.
- **Mıknatıs** (**Kart** sekmesinde **Izgara ve birim** altında): imleç ızgaradan önce yakınındakine gider: **Pedlere yakala** pedin, via'nın ve deliğin merkezine, **Yollara yakala** yolun ucuna ya da orta çizgisine (her biri **Hiç**, **Çizerken** ya da **Her zaman**), **Çizimlere ve kart kenarına yakala** çizimlerin, ölçülerin ve kenarın köşelerine ve merkezlerine. Yakalanan yerde küçük bir elmas görünür. Çizim araçları, dolgu ve kenar köşeleri, cetvel ve ölçüler kullanır; seçimler saklanır.
- **Orijin** (ızgara orijini ve delik/yerleşim dosyası orijini; boş yere sağ tık ▸ **Orijin**): **Izgara orijinini buraya koy** ızgarayı o noktadan geçirir, yakalama da ona göre olur (konnektör bir delikten 2,54 mm adımla dizilir, köşeden değil). **Delik/yerleşim orijinini buraya koy** Gerber, delik (Excellon) ve dizgi (CPL) dosyalarının (0, 0) noktasını oraya taşır; dosyalar oradan sağa ve yukarı ölçer. Mıknatıs açıksa nokta yakındaki pede, deliğe ya da köşeye oturur. Izgara orijini mavi bir halka ve artı, delik/yerleşim orijini bir hedef olarak çizilir; **sıfırla** ile köşeye döner. İkisi de kartla kaydedilir, KiCad'e yazılır ve KiCad'den okunur.
- **Ölçü** aracı (Ctrl+Shift+H), türleriyle. Araç şeridindeki **Ölç** düğmesi bir gruptur: basılı tutunca ya da sağ tıklayınca ölçme ve ölçünün türleri simgeleriyle listelenir, seçilen tür düğmenin yüzü olur; tür seçenek çubuğundaki **Tür** ile de değişir: **Hizalı** (iki nokta, sonra çizginin yanı), **Dik (yatay / dikey)** (iki nokta, sonra üstüne ya da altına çekince yatay, yanına çekince dikey uzaklık), **Yarıçap** (merkez, çemberden bir nokta, sonra dışarı; "R 3.00 mm" yazar), **Kılavuz** (okun ucu, sonra yazının yeri; not sorulur) ve **Merkez işareti** (merkez, sonra artının ucu). Seçili ölçünün **Yazı** kutusu ölçülen değerin yerine yazılacak metni (kılavuzda notu) alır, boşsa değer yazılır. Ölçüler çizimde, Çizdir'de, Gerber'de ve KiCad'de aynı çizgilerle çıkar.
- **Yol** grubu: **Yol** (X) ve **Uzunluk ayarı**. Yol çizerken seçenek çubuğunda yol genişliği (hat sınıfından ya da bir adım), via boyutu ve etkin katman seçilir; yanında canlı durum durur: **DRC temiz** ya da **DRC: engel** rozeti (yol imlece boşluk kuralını bozmadan gidebiliyor mu), hat ve sınıfı, sınıfın boşluk kuralı, bu yolun uzunluğu / hattın çizili toplamı ve eklenen via sayısı. Çubuk sağ üstteki görünüm çubuğuna yetişecek kadar genişlerse onun altına iner.
- **Araç çubuğu** sayfanın tek çubuğudur. Solda işler (geri al, parça ekle, güncelle, **otomatik**, DRC, katman, 3B), sağda görünüm: **Bul** (Ctrl+F; parçayı tanımlayıcısından ya da değerinden, hattı ve yazıyı bulur, seçince oraya gider, hattı vurgular), ve sığdır. Köşesi işaretli düğmeler bir gruptur, basılı tutunca ya da sağ tıklayınca öteki işleri açılır: **otomatik**te yerleştir, rota çiz, dolguları yenile ve damla; **sığdır**da kartı sığdır, seçime sığdır, yakınlaştır ve uzaklaştır. Seyrek işler **…** menüsündedir: ızgara ve 45° kısıtı (işaretli satırlar), footprint düzenleyici, modül yap, KiCad'e aktar ve KiCad'den al; dar pencerede güncelle, yerleştir, doldur ve kart ayarları da oraya geçer. Seçimi döndür (R), öbür yüze çevir (F), **aynala** (seçili çizimler ve yazılar soldan sağa, seçimin ortasına göre; parçalar aynalanmaz, öbür yüze çevrilir) ve kilitle (L), bir şey seçilince **seçimin üstünde çıkan çubukta** durur; sağ tık menüsünde, kısayollarında ve komut paletinde de vardır; çizimler de R ile çeyrek tur döner.
- **Alanlar** grubu: **Bakır dolgu alanı** (Z) ve **Yasak bölge**. Yasak bölge köşelere tıklanarak çizilir; seçenek çubuğundan neyin yasak olduğu (yol, via, dolgu, parça) ve katmanı (etkin katman ya da bütün katmanlar) seçilir. Dolgu bu alanı boş bırakır, iki yönlendirici de kenarlarını aşmaz, DRC içindeki yolu, viayı, dolguyu ve (isteniyorsa) parçayı **Yasak bölge** hatası olarak bildirir. KiCad'e keepout bölgesi olarak gider. Kırmızı taralı çizilir; kenarından seçilir, taşınır, silinir.
- **Delikler** grubu: **Montaj deliği** ve **Via**. Via aracı tıklanan yere bir via koyar; altındaki yolun, pedin ya da dolgunun hattını alır (dikiş viaları için).

## Tasarım kural denetimi (DRC)

**DRC** düğmesi kartı denetler:

- Hat sınıfı boşlukları, yol genişliği, delik ve halka boyutu
- Kart kenarına uzaklık
- Parça avlusu (courtyard) çakışması, ped üstünde serigrafi. Pin sırasına takılan bir modülün avlusu, sıranın değil kartının tamamıdır
- Bağlanmamış hatlar, boşta kalan yol ve via'lar
- Güncel olmayan dolgular
- Yol akım kapasitesi

Hatalar listede, ele alınma sırasına göre türlerinin başlığı altında görünür: **Kritik** (kısa devre, aralıklar, akım, katman, yasak bölge: kart çalışmaz), **Bağlanmamış** (açık hatlar, boşta yol uçları, bağlantısız vialar), **Üretim** (genişlik, delik, halka, kenar, DFM/DFT, serigrafi, dolgu), **Uzunluk** (uzunluk ve fark çifti eşleme), **Mekanik** (gövde çakışması, kutu); her başlıkta kaç işaret olduğu yazar, kabul edilmiş istisnalar en sonda. Birine tıklayınca kartta o yer gösterilir. **F8** sonraki, **Shift+F8** önceki işarete gider (listenin üstündeki oklar da).

Listenin üstündeki **Hatalar**, **Uyarılar** ve **İstisnalar** düğmeleri sayılarıyla birlikte o türü gösterir ya da gizler. Bir satıra sağ tıklayınca:

- **İstisna olarak işaretle…**: bilerek kabul edilen bir işaret (örneğin kart kenarındaki bir test noktası) bir notla sayımdan çıkar. İstisna kartla kaydedilir; aynı kural aynı yerde aynı şeyi bulduğu sürece geçerlidir (sayılar biraz değişse de). İşaretin konusu 1 mm'den fazla kayarsa ya da başka parçalar arasında çıkarsa yeniden sayılır. **İstisnalar** düğmesi açıkken istisnalar gri olarak listelenir ve sağ tıkla geri alınır.
- **Bu kuralın önemi**: kural **Hata**, **Uyarı** ya da **Denetleme** (hiç bildirilmez) olur.

**Kural önemleri** bütün kuralları gruplarıyla (Elektriksel, Üretim, Mekanik, Sinyal bütünlüğü, Düzen ve bakım, Üretim ve test) ve son çalıştırmadaki işaret sayılarıyla listeler; her biri için önem seçilir, **Hepsini varsayılana döndür** ayarları siler. Önemler ve istisnalar kartla kaydedilir ve geri alınabilir. **Raporu kaydet…** son çalıştırmayı metin dosyası olarak yazar: tarih, kart, sayılar, hatalar, uyarılar, istisnalar (notlarıyla) ve denetlenmeyen kurallar.

### Aralık çözümlemesi

Ctrl+tık ile iki öğe seçin (hat, via, parça ya da dolgu) ve komut paletinden (Ctrl+K) **Aralık çözümlemesi**ni açın. Pencere iki öğenin hattını ve hat sınıfını, aralarında geçerli olan aralığı ve bunun hangi sınıftan geldiğini (iki sınıftan büyüğü; dolgunun kendi aralığı daha büyükse o) ve paylaştıkları her bakır katmanında bakırlarının gerçek uzaklığını yazar; kuralın altındaki katman **KURAL DIŞI** diye kırmızı görünür. Bir parça seçildiğinde öteki öğeye en yakın, başka hattaki pedi hesaba katılır.

### Üretim ve test (DFM/DFT)

**Üretim ve test (DFM/DFT)** anahtarı açıkken DRC, üreticinin ve dizgi hattının bakacağı şeyleri de uyarı olarak ekler:

- **Asit tuzağı:** 90°'den dar açıyla birleşen yollar (pedde ya da viada değil; aşındırma sıvısı köşede kalır).
- **Maske köprüsü:** iki ped arasında 0,1 mm'den dar lehim maskesi seti (açıklıklar birleşir, lehim köprü kurabilir).
- **Pedde via:** SMD pedin içindeki açık via (lehimi emer; dolgulu ve kapatılmış via gerekir).
- **Kenara yakın SMD:** kart kenarına 2 mm'den yakın SMD ped (dizgi hattı kenardan tutar; panel kenar payı gerekir).
- **Fidüsyel yok:** 0,65 mm ve daha ince adımlı bir parça varken ikiden az fidüsyel.
- **Mezar taşı riski:** iki pedli SMD parçanın bir pedi çok daha geniş bakıra bağlıysa (fırında iki uç aynı anda erimez).
- **Okunmaz serigrafi:** 0,8 mm'den alçak ya da 0,15 mm'den ince yazı.
- **Delik çeşidi:** sekizden çok farklı delik çapı (her biri bir takım değişimi).
- **Test erişimi yok / prob aralığı:** iki ya da daha çok pedi olan her hat için test probunun değebileceği bir yer (delikli ped, test noktası parçası ya da alt yüzde en az 0,8 mm ped) aranır; olmayanlar listelenir, iki prob 1,27 mm'den yakınsa uyarı çıkar. Özet satırı **test kapsamını** verir.

Bunlar hata değil uyarıdır: kurala uymayan kart üretilebilir, ama daha pahalıya ya da daha düşük verimle.

### Kutu

**DRC** sekmesindeki **Kutu** anahtarı kartın gireceği kutuyu tanımlar. Açılınca kartın ve parçalarının birkaç milimetre payla sığdığı bir kutu önerilir; ölçüler iç ölçülerdir:

- uzunluk kartın X'i, genişlik Y'si boyunca, yükseklik tabandan kapağa;
- kartın sol üst köşesinin iç sol ve üst duvarlara uzaklığı;
- ayak yüksekliği (tabandan kartın altına) ve delikli parçaların kesilmiş uçlarının boyu;
- pay: bir duvara bundan yakın kalan gövde uyarılır.

DRC her parçanın gövdesini (avlusunun alanı, ayak izinin yüksekliği kadar; alt yüzdeki parçalarda kartın altına doğru) duvarlara, tabana ve kapağa göre denetler:

- giren her şey hatadır ("Q1 kapağa 0,6 mm giriyor (gövdesi 15 mm, kartın üstünde 14,4 mm var)");
- payın içinde kalan uyarıdır;
- delikli parçaların uçları tabana değiyorsa ya da kart kutuya sığmıyorsa yine hatadır.

Bir konnektör duvardan dışarı çıkacaksa (USB soketi, DC jakı) **Duvardaki açıklıklar** altında o duvara bir açıklık ekleyin: konumu kartın koordinatıyla, alt kenarı tabandan. Gövdesi açıklığın içinde kalan parça duvara girmiş sayılmaz. Kutu kartla birlikte kaydedilir; ayarlar kapalıyken tek satırlık özet görünür.

### Fark çiftleri ve uzunluk eşleme

**Hatlar** sekmesinde **Fark çiftleri** bölümü birlikte gitmesi gereken iki hattı tutar (USB D+/D−, CAN H/L). **Adlarından bul**, adı `+`/`-`, `_P`/`_N` ya da `H`/`L` ile biten hatları çift yapar. Her çiftin yanında yollanmış iki uzunluk, farkları ve yolun ne kadarının çiftin aralığında yan yana gittiği görünür; **Aralık** ve **En çok fark** (USB 2.0 tam hızda ~2,5 mm, yüksek hızda ~1,25 mm) ayarlanır. **Uzunluk grupları** aynı anda varması gereken hatları (paralel veri yolu, saat ve verisi) bir toleransla tutar. Bir hattın uzunluğu yollarıyla geçtiği viaların gövdesidir (kartın kalınlığının iki katman arasındaki payı). DRC, farkı sınırı aşan çifti, yolunun %60'ından azı yan yana giden çifti ve yayılımı toleransı aşan grubu uyarır. **Yol uzunlukları** her hattın uzunluğunu listeler. Her çiftin yanında uzunluk farkı zaman olarak da yazar (ps): dış katmanda yol, katman yığınındaki dielektrik ve yol genişliğinden hesaplanan etkin εr ile (Hammerstad–Jensen mikroşerit), iç katmanda εr ile ilerler.

### Empedans

Bir yolun karakteristik empedansı katman yapısından hesaplanır: dış katmanda yol, altındaki dielektriğin üstünde bir mikroşerittir (Hammerstad–Jensen, bakır kalınlığıyla), iç katmanda üstündeki ve altındaki bakır katmanlar arasında bir şerit hattır (Wheeler; iki yanın dielektriği farklıysa iki simetrik hattın paraleli). Yanındaki katmanlar dolu referans düzlemi sayılır; lehim maskesi dış yolu 1–3 Ω düşürür ve hesaba katılmaz. Seçili yolun başlığında yaklaşık empedansı yazar.

**Hatlar** sekmesinde her hat sınıfının kartında sınıfın yol genişliğinin dış ve iç katmanda verdiği empedans görünür. **Hedef empedans** (Ω, 0 = yok) verilince, hedefi veren genişlikler yazar ve **Genişliği hedefe ayarla** sınıfın genişliğini dış katmandakine getirir. Fark çiftlerinde **Fark empedansı** hedefi (USB 90 Ω, Ethernet ve LVDS 100 Ω, CAN 120 Ω) çiftin yol genişliği ve aralığıyla karşılaştırılır (IPC-2141 bağlaşım katsayıları); **Aralığı hedefe ayarla** aralığı hedefe getirir, hiçbir aralık yetmiyorsa gereken yol genişliğini söyler. DRC, hedefi olan sınıfın her yolunu bulunduğu katmandaki genişliğiyle ±%10'a göre denetler (iki ped arasında daraltılan yol gibi) ve tutturmayan yerde gereken genişliği ya da aralığı yazar. Fark çiftlerinin zaman olarak eğikliği de aynı modelin etkin εr'siyle hesaplanır.

**Uzunluk ayarı (menderes):** yol aracının grubundadır (yol düğmesini basılı tutun). Kısa kalan hattın uzun, düz bir parçasına tıklayın; parça 45° köşeli kıvrımlarla, çiftinin öteki yarısının ya da uzunluk grubunun en uzun hattının uzunluğuna getirilir. Kıvrımlar hat sınıfının aralığını başka bakıra ve kart kenarına karşı korur; sığmazsa nedenini söyler (hangi yola ya da pede yakın). Seçenek çubuğundan hedef (çift / grup ya da elle mm), genlik, en çok genlik, bacak aralığı ve köşe tipi seçilir. Geri alınabilir. Bir fark çiftinin yarısında eğikliği (skew) ayarlar: kıvrımlar küçük genlikle (yol genişliğinin 1,5 katından) ve eşinden uzak yana atılır, böylece iki yol yan yana kalır; sonuçta kalan eğiklik çiftin izin verdiğiyle birlikte yazılır.

**Fark çifti yolu:** yol aracının grubundadır (yol düğmesini basılı tutun). Bir çiftin (D+/D−, `_P`/`_N`, CAN H/L) pedine tıklayın: iki pedi birden alır. Her tıklama çiftin orta hattına bir bacak ekler (önce düz, sonra 45°); iki yol bu hattın iki yanından çiftin **Aralık**'ıyla, köşelerde gönyeli olarak birlikte gider, pedlerinden 45° ile çıkıp çifte katılır. İmlecin yanında iki uzunluk ve farkları görünür. Karşı uçtaki çift pedlerine tıklayınca yollar yerine konur; **Enter** ya da çift tık olduğu yerde bitirir, **Geri** son bacağı alır, **Esc** bırakır. Başka bir hattın bakırına fazla yaklaşan ya da uçları ters sırada olan (yollar kesişir) çift kırmızı çizilir ve konmaz. Adından bulunan çift, yol konunca kartın çiftlerine eklenir; DRC onu aralığına ve farkına göre denetler. Köşelerde iç yol kısa kalır: fark sınırı aşarsa uzunluk ayarı eşitler. Seçenek çubuğundan genişlik ve katman seçilir.

## Isı katmanı

Katmanlar sekmesindeki **Isı katmanı** (Kapalı, Sıcaklık, Güç kaybı) devre çalışırken 2B kartta her parçanın ayak izini sıcaklığına ya da kaybettiği güce göre boyar; parça yeterince büyük görünüyorsa değeri üstüne yazılır, bantlar sağ alttaki göstergededir. Bantlar sabittir, en sıcak parçaya göre gerilmez: 35, 50, 70 °C, ticari parçanın 85 °C'si, endüstriyel parçanın 125 °C'si; güçte 10 mW, 50 mW, 0805 direncin 125 mW'ı, ¼ W, 1 W. Güç kaybı yaklaşık bir saniyelik ortalamadır (PWM'li bir anahtar ortalamasını gösterir); motorun bakır, sürtünme ve dişli kayıpları, pilin I²R'si sayılır, kaynağın verdiği güç sayılmaz.

![Isı katmanı: motor sürücü kartında güç kaybı](../images/pcb-heat.png)

## 3D görünüm

**3D** düğmesi kartı parçalarıyla birlikte 3 boyutlu gösterir. Simülasyon çalışırken LED'ler yanar, ısınan parçalar kızarır.

## Üretim dosyaları

| Düğme | Ne üretir |
| --- | --- |
| **Üretim** | `<ad>-gerber.zip`: tüm bakır katmanların Gerber dosyaları, lehim maskesi, pasta, serigrafi, kart kenarı, PTH / NPTH / kör delik (Excellon) dosyaları, BOM ve dizgi dosyası (CPL) |
| **KiCad'e aktar** | `<ad>-kicad.zip`: KiCad 8 projesi (`.kicad_pro`, `.kicad_sch`, `.kicad_pcb`), netlist, sembol ve ayak izi kütüphaneleri, SPICE ve Gerber |

Gerber ZIP'ini doğrudan kart üreticisine yükleyebilirsiniz.

Üretim düğmesinin yanındaki ok, kartın bütün dışa aktarmalarını tek menüde toplar: üretim dosyaları (düğmenin kendisi), üretime hazırlık denetimi, katman çizimi (PDF / SVG) ve KiCad'e aktarma.

**Üretime hazırlık** (üst çubukta Üretim'in yanındaki okun menüsünde): dosyalar gitmeden önce bütün denetimler tek pencerede, her biri sonucuyla: kart kenarı ve ölçüler, tasarım kuralları (DRC), bağlantı bütünlüğü (bağlanmamış hatların adlarıyla), bakır dolguların güncelliği, DFM/DFT ve test erişimi, delikler (çap sayısı, en küçüğü kurala göre), Gerber ve delik dosyalarının bağımsız okuyucuyla kartla karşılaştırılması, BOM (kılıfı ya da değeri eksik parçalar) ve dizgi dosyası. **Empedans kontrolü** hedef verilmişse tutup tutmadığını, verilmemişse katman yapısından hesaplanan değerleri yazar. **Üreticinin kural seti** seçilen üreticinin sınırlarına uyup uymadığını yazar (üretici seçilmemişse **denetlenmedi**). Burada yapılmayan denetimler de (panelleme) **denetlenmedi** olarak yazar. Denetimler kartın kopyasında arka planda koşar; **Üretim dosyalarını kaydet…** ZIP'e geçer (bir sorun varsa düğme **Yine de kaydet…** olur).

### Çizdir (SVG / PDF)

**Dosya → Kartı çizdir (SVG / PDF)…** (ya da komut paletinde **Çizdir (SVG / PDF)**) çizdirme penceresini açar. Her katman Gerber'e yazılan çiziminin aynısıyla, 1:1 ölçekte çizilir: dolgular, damlalar, yollar, pedler, via'lar, maske açıklıkları, pasta, serigrafi ve kenar. Biçim: **PDF: her katman bir sayfa**, **SVG: her katman ayrı dosya** (adın sonuna katmanınki eklenir, örneğin `kart-F_Cu.svg`) ya da **SVG: hepsi tek dosyada** (katmanlar kartta durdukları sırayla, her biri kendi grubunda). Katmanlar tek tek ya da **Hepsi**, **Bakır**, **Üst taraf**, **Alt taraf** düğmeleriyle seçilir. Seçenekler: renkli ya da hepsi siyah (toner transferi, film), aynalı, delikler gerçek çapında açık, kart kenarı her katmanda ve altta kartın ve katmanın adı. Seçimler hatırlanır.

ZIP kaydedilir kaydedilmez diskten geri okunup denetlenir. Okuyucu, dosyaları yazan koddan bağımsız olarak Gerber ve Excellon belirtimlerine göre yazılmıştır:

- her katman 20 µm'lik (büyük kartlarda biraz daha iri) piksellerle çizilir;
- aynı katman kartın kendi geometrisinden ayrıca çizilir: yollar, pedler biçimleriyle, vialar, bakır dökümler, maske açıklıkları, pasta, serigrafi ve kart kenarı;
- ikisi üst üste konur; bir pikselden kalın her fark nerede olduğu ve alanıyla bildirilir ("eksik (4.00, 4.00) mm, 27.9 mm²");
- delik dosyaları delik delik eşlenir: kaplamalı / kaplamasız ayrımı, çap ve kör/gömülü via katmanları dahil.

Yanlış birim, ters çevrilmiş eksen, yanlış açıklık boyu, ters dönen yay ya da kaybolan bir nesne dosyalar üreticiye gitmeden görünür. Durum çubuğu sonucu yazar ("9 Gerber ve 2 delik dosyası kartla aynı"); bir fark varsa yerleriyle bir pencere açılır.

### KiCad'den geri alma

Kartı **KiCad'e aktar** ile KiCad'e götürüp orada yerleştirdiyseniz ya da yolladıysanız **KiCad'den al** ile `.kicad_pcb` dosyasını seçin:

- önce neyin değiştiği listelenir: taşınan, döndürülen, öbür yüze alınan ya da kilitlenen parçalar (referanslarıyla), hat hat yol sayısı, uzunluğu ve via sayısı, ayarlarıyla bakır dolgular, yasak bölgeler, montaj delikleri, yazılar, çizimler ve ölçüler, gruplar, kartın ölçüsü ve dış hattı, bakır katmanlar ve katman dizilimi, sıfır noktaları;
- **değişiklikleri al** onları bu karta taşır (tek bir geri alınabilir adım); dolgular yeniden doldurulur;
- ayak izleri ve şema bu projenindir: KiCad'de ayak izi, değeri ya da bir pedinin hattı başka olan bir parça ve yalnız KiCad'de olan bir parça listede görünür ama alınmaz; KiCad'in kendi şemasına göre adlandırdığı bir hat (`/PWM`, `Net-(R1-Pad2)`) üstündeki pedlerden bu kartın hattıyla eşlenir;
- dış hat her biçimde olabilir: çizgiler, yaylar, daireler ve eğriler izlenir; içindeki kesikler ve bu kartta olmayan katmanlardaki çizimler alınmaz, listede yazar;
- yollar yaylarıyla gelir (yaylar 10°'lik kirişlerle); çeyrek tur olmayan bir açı (45°) en yakın çeyrek tura yuvarlanır ve listede yazar;
- KiCad'de başka bir yere çizilmiş bir kart, dış hattının köşesi bu kartın başlangıcına gelecek şekilde kaydırılır.

## Ayak izi ve modül

- **Footprint:** ayak izi düzenleyicisi. SMD ve THT pedler, serigrafi, avlu ve üretim katmanı çizip kullanıcı kütüphanenize kaydedersiniz. Birlikte seçilen pedlerin boyu, şekli ve deliği bir kerede değişir; yapıştırılan pedler sıradaki numaraları alır. Karta koyduğunuz ayak izi projeyle birlikte de kaydedilir: proje başka bilgisayarda aynı kartı verir. Ayak izi bulunamayan parça kartta kesik çizgili çerçeveyle durur; başka bir ayak izi seçilene dek üretim dosyası yazılmaz.
- **Parça tablosu** (araç çubuğunun **…** listesinde): karttaki her parça değeri, ayak izi, yeri, açısı, yüzü ve kilidiyle tek tabloda, her biri kendi hücresinde düzenlenir. Seçili satırlardan birine yazdığınız tek adımda hepsine geçer; değer yalnız aynı birimle ölçülen parçalara gider ve Devre sayfasında da değişir. Tabloda seçili satırlar kartta seçili parçalardır. Taşınan parçanın pedlerindeki yol uçları onunla gider. Bir pinin ayak izinde pedi yoksa hücre kırmızı olur ve pedsiz kalan pinleri yazar.
- **Modül yap:** bu kartı kütüphaneye tek bir parça olarak kaydeder. Başka devrelere tek parça gibi eklenir, içi yine tam simüle edilir.

## Görünüm

**Hat renkleri**: **Hatlar** sekmesinin **Hat atamaları** listesinde her hattın yanındaki kutucuğa tıklayıp bir renk seçin; o hattın bakırı (hatlar, damlalar, dökümler, via halkası) her katmanda bu renkte görünür, böylece bir besleme ya da bir yol kart boyunca izlenir. **Renk yok** katmanın rengine döndürür; **Bütün hat renklerini kaldır** hepsini siler. Renkler kartla kaydedilir ve yalnız görünüştür: Gerber, delik ve KiCad dosyaları değişmez.

Tuvalin sağ üstündeki araç kutusundaki ızgara düğmesi ızgarayı gösterir ya da gizler (yakalama değişmez; seçim saklanır).

**Katmanlar** sekmesindeki **Saydamlık** kaydırıcıları yolları (damlalarıyla), via'ları, pedleri ve dolguları ayrı ayrı soluklaştırır; değer yazılabilir ve saklanır. **Dolguları yalnız kenarıyla göster** dökümleri yalnız sınır çizgileriyle çizer, altlarındaki yollar görünür. Yalnız görünüş değişir.

| Tuş | İşlev |
| --- | --- |
| Home veya F | Sığdır |
| + / − / tekerlek | Yakınlaştır / uzaklaştır |
| Orta tuş veya sağ tuşla sürükle | Kaydır |
| PgUp / PgDn | Etkin katman |
| H | Yalnızca etkin katmanı göster / hepsini göster |
| 1 tuşunun solundaki tuş | İmleçteki hattı vurgula (Seç grubundaki göz biçimli **Hattı vurgula** aracı tıklananı vurgular; aynı hatta ya da boşa tıklamak kaldırır) |
| Ctrl+Shift+M | Ölç |
| Ctrl+Shift+H | Ölçü |
| Ctrl+G / Ctrl+Shift+G | Grupla / grubu çöz (gruptaki bir öğeye tıklamak bütün grubu seçer, birlikte taşınır) |
| T | Serigrafi yazısı |
| ? | Tüm PCB kısayolları |
| F8 / Shift+F8 | Sonraki / önceki DRC işareti |

**Katmanlar** sekmesinin altındaki **Seçim süzgeci** tıklamanın, kutu seçiminin ve Ctrl+A'nın hangi türleri alacağını belirler: parçalar (ve aralarında kilitli olanlar), yollar, vialar, yazılar, montaj delikleri, dolgu alanları, ölçüler, kart kenarı. Kapalı bir tür çizilmeye ve denetlenmeye devam eder, yalnızca seçilemez; örneğin vialar kapalıyken bir via'nın altındaki yol doğrudan seçilir. **Hepsi** bütün türleri açar ya da kapatır.

**Kart** sekmesindeki **İstatistikler…** kartın neyden yapıldığını gösterir: boyut ve alan, üst / alt yüzdeki, delikli ve SMD parçalar, ped türleri, vialar, hat ve yol sayısı, katman katman yol uzunluğu, dolgu alanları ve delik listesi (her çap, kaplamalı ya da değil, ped / via / montaj deliği ve sayısı). **Panoya kopyala** üretici teklifi için metin olarak verir. Komut paletinden de açılır ("kart istatistikleri").

---

[← Önceki: 2. Devre](02-devre.md) · [İçindekiler](README.md) · [Sonraki: 4. Kod →](04-kod.md)
