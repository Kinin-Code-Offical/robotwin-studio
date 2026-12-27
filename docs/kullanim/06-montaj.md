# 6. Montaj

**Montaj** robotun bütün parçalarının bir araya geldiği yerdir:
- projelerinizin kartları ve parçaları gerçek 3B parçalar olarak gelir,
- [Parça](05-modelle.md) sayfasında modellediğiniz gövde, braket ve tekerleklerle birleşir.

Montaj projenin bir parçasıdır:
- proje dosyasının içinde saklanır,
- **Ctrl+S** projeyle birlikte kaydeder,
- her açılışta projedeki devre, PCB ve kod değişikliklerini alır.

Her şey [Dünya](07-dunya.md) sayfasıyla aynı gerçek fizikle çalışır. Montaj açıkken sayfanın solunda turuncu **MONTAJ** rozeti görünür. Çalıştır düğmesi de **Montajı çalıştır** der.

![Montaj: engelden kaçan robot şasesinde](../images/montaj-rover.png)

## Montajı kurmak

Bir projede **Montaj**'a ilk kez geçince ne geleceği sorulur. Hiçbir şey sessizce tahmin edilmez.

![Montajı kur penceresi](../images/montaj-dialog.png)

- **Projeler:** bu proje ve açık diğer projeler listelenir. Her proje için bir biçim seçersiniz:
  - **PCB'li:** PCB sayfasında karta yerleştirilmiş parçalar tek bir kart olarak gelir, lehimli halleriyle. Motor, pil, servo gibi kartın dışındaki parçalar ayrı gelir ve kablolarla karta bağlanır.
  - **PCB'siz:** her parça ayrı gelir ve pin pin kablolanır; atlama kablolu bir prototip gibi.
  - **Otomatik:** PCB'de yerleşik parça varsa PCB'li, yoksa PCB'siz.
- **Dosyadan proje ekle:** başka bir `.rwproj` dosyası da aynı montaja gelir ve var olanların yanına kurulur. Birden çok projenin devresi böyle tek montajda birleşir.
- **Parça sayfası:** modellediğiniz parçalar da gelsin mi? Her biri ayrı bir gövde olur.

Araç örneklerinde (**Araç: Engelden Kaçan**, **Araç: Çizgi İzleyen**) pencere sorulmaz: örnek aracın kendisidir.

## Neyi nereye koyar?

| Projede | Montajda |
| --- | --- |
| PCB'ye yerleştirilmiş parçalar (PCB'li biçimde) | Kartın üstünde; kart tek bir nesnedir, devresi ve kodu içindedir |
| Diğer parçalar (motor, servo, pil, sensör, Arduino/ESP32 modülü…) | Her biri kendi gerçek 3B parçası |
| Hatlar (net) | Kablolar; atlama kabloları 5 cm adımlarla, parçaların çevresinden dolaşan yola yetecek uzunlukta; fırçalı motorun telleri uçlarına lehimlidir, yoluna göre kesilir ve yolu boyunca kelepçelenir. Kartın pinleri `RefDes.Pin` biçiminde görünür (ör. `J2.1`) |
| Aracın mekaniği (iki ya da dört motorlu gezgin) | Şase plakası, motor millerine takılı tekerlekler; iki motorluda sarhoş teker, dört motorluda ikinci dingil. Kart, pil ve modüller şasenin üstüne birbirine değmeden yerleşir; sensörler mekaniğin söylediği yerde durur, LiDAR güvertenin ortasında, kamera önünde bir ayağın üstünde; robot arenasının başlangıç noktasındadır |

![Montaj: çizgi izleyen robot oval pistinde](../images/montaj-line.png)

Bir araçta sağ motor gerçek kitlerdeki gibi aynalı takılır ve kabloları ters bağlanır. Böylece koddaki "ileri" gerçekten ileri gider.

Aracın devresine sonradan eklenen algılayıcı, kart, pil ya da motor araçta boş bir yere kendiliğinden konur: algılayıcılar öne yan yana, kartlar güverteye, motor boşta kalan tekerleğe.

Yeni gelen her proje var olanların yanına, yere kurulur. Hiçbir şey başka bir şeyin içinde başlamaz; iç içe başlayan gövdeleri fizik birbirinden fırlatırdı.

## Montaj projeyi izler

Montajı her açtığınızda, ya da sağdaki **Projeden güncelle** ile, projedeki değişiklikler gelir:

- Devreye eklenen parça montaja eklenir ve kablolanır. Araçta şaseye, boş bir yere takılır; başka montajda yanına konur. Silinen parça kaldırılır.
- Tekerlek motorunun yerine konan motor onun yerini ve tekerleğini alır.
- Değişen parça (tür, değer) ve kod yerinde güncellenir. Kart, PCB'nin ve kodun son halini alır.
- Kablolar hatları izler.

Sizin yaptıklarınız korunur:
- parçaları koyduğunuz yerler,
- kurduğunuz bağlantılar,
- kendi çektiğiniz kablolar.

Montaj parçaları adlarıyla değil kimlikleriyle izler: devrede bir parçanın adını değiştirmek (R1 → R7) onu montajda yerinde bırakır, yalnız adı değişir.

Durum çubuğu neyin değiştiğini yazar.

Montajdaki kartın kodu projenin kodudur. **Kod** sayfası bu kartları ayrı kart diye göstermez; kodu projede yazarsınız. Montajda bir kartı seçip **Şema**, **PCB** ya da **Kod** deyince kopyası değil, projenin kendisi açılır.

## Montajdaki projeler

Denetçide, hiçbir şey seçili değilken, **Montajdaki projeler** bölümü bulunur:

- Her projenin biçimi değiştirilebilir (PCB'li / PCB'siz / Otomatik). Montaj hemen yeni biçime geçer.
- **+ Proje ekle:** başka bir projeyi ekler.
- **Montajdan çıkar:** projenin kartı, parçaları ve kabloları kalkar.

## Robot belgesi

Robot kendi belgesi de olabilir: kendi Montajı olan bir dosya. Proje gezgininde **+** menüsündeki **Yeni robot** boş bir robot belgesi açar; bir devrenin sağ tıkında **Montajı robot belgesi olarak kaydet** projenin Montajını robot belgesi yapar (proje kendi Montajını da korur). Robot belgesi birden çok projenin kartını ve parçasını alabilir; her biri kendi projesine bağlı kalır. Gezginde **Robotlar** altında durur; tıklanınca Montaj olarak açılır. Sağ tıkta **Açık dünyaya robot olarak koy** onu dünyaya robot olarak koyar: robot belgesine bağlıdır, belge değişince dünyada "güncel değil" diye görünür ve yerinde güncellenir (bir projenin robotu gibi).

## Parça sayfasından gelen parçalar

Parça sayfasında **Montaja gönder** her parçayı ayrı bir gövde olarak gönderir:

- Parçalar modellendikleri düzenle gelir; örneğin şase ve tekerlekleri yerli yerinde. Montajda var olanların yanına, yere kurulurlar.
- Bir parçayı değiştirip yeniden gönderince şekli, kütlesi ve malzemesi yerinde güncellenir. Parça bir tarafa doğru büyüse de kendi orijini (dolayısıyla vida delikleri ve bağlantıları) yerinde kalır.
- Parçalar modellerine canlı bağlıdır: Parça sayfasında modeli kaydedince açık Montaj ve dünyalardaki parçaları kendiliğinden güncellenir (her biri tek geri alma adımı). Kapalıyken modeli değişen bir Montaj ya da dünya açılınca **Modeli değişen parça** bildirimi çıkar; **Güncelle** onları yerlerinde, bağlantıları ve kablolarıyla birlikte günceller.
- Parça sayfasında sildiğiniz bir parça montajda duruyorsa, kaldırılsın mı diye sorulur.
- İç içe duran iki ayrı parça (ör. lastik ve göbeği) için uyarı çıkar. Tek parça olacaklarsa Parça sayfasında **Ctrl+P** ile birini ötekine bağlayın; ayrı kalacaklarsa montajda **Bağla** ile birleştirin.

## Bağlamak ve denemek

1. **Bağla** (B): bir parçayı seçin, takılacağı yere tıklayın. Bu başka bir parça, servo kolu ya da motor mili olabilir. Sağ tık menüsünde menteşe gibi hareketli bağlantılar vardır. Tam yerine oturtmak için **Bağ** (H): iki parçada birer yüz, delik, mil, kenar ya da köşe seçin ([ayrıntısı](07-dunya.md#bağlar-parçaları-yüzünden-kenarından-ekseninden-yerleştirmek)).
2. **Kablo** (K) ile kendi kablolarınızı çekin.
3. **Montajı çalıştır** (F5): kartların yazılımı, devre ve mekanik birlikte çalışır. Motorlar devrenin hesapladığı hızla döner, sensörler dünyayı ölçer, yük ve çarpmalar devreye geri yansır.
4. **Denemek için ortam:** sağdaki listeden atölye, boş zemin, oval ya da sekiz çizgi pisti, engelli ya da rampalı alan seçin. Robot montajıyla birlikte ortamın başlangıç noktasına taşınır.

Birden çok robotu ya da özel bir test alanını [Dünya](07-dunya.md) sayfasındaki ayrı dünyalarda kurarsınız.

## Çakışma algılama

Araç çubuğundaki denetim düğmesinin grubunda (basılı tutun ya da sağ tıklayın) **Çakışma algılama**, **Boşluk doğrulama**, **Delik hizası**, **Kütle ve ağırlık merkezi** ile **Tolerans zinciri** vardır. **Çakışma algılama** (komut paletinde "çakışma algıla") aynı yeri kaplayan parça çiftlerini ortak hacimleriyle (mm³) listeler. Parçalar kendi yüzeyleriyle, bulundukları yerde karşılaştırılır: deliğin içi boştur (deliğindeki mil çakışmaz), içi boş kutunun da. Birlikte dönen dişliler ve sıkı geçen parçalar eklemle bağlı sayılır; sıvılar ve algılama bölgeleri katı değildir. Seçenekler:

- **Değen yüzeyleri de çakışma say:** yalnızca değen parçalar da listelenir.
- **Eklemle bağlı parçaları da denetle:** servo koluyla servo, tekerle motor gibi bilerek iç içe olanlar da sayılır (öntanımlı olarak atlanır).
- **Yalnız seçili parça:** seçili parçanın başkalarıyla çakışmaları.

Bir satır seçilince ilk parça seçilir, durum çubuğu çakışmanın hacmini ve ortasını söyler. Pencere açıkken sahnede çalışılabilir; **Hesapla** yeniden denetler.

## Boşluk doğrulama

**Boşluk doğrulama** (aynı grupta; komut paletinde "boşluk doğrula"), birbirine **En az boşluk**'tan (mm) yakın duran parça çiftlerini en kısa mesafeleriyle listeler: kablonun bükülme payı, fanın nefes alanı, tolerans. Mesafe parçaların kendi yüzeyleri arasında kesin olarak ölçülür: Ø3 mil Ø3,2 delikte ortalı duruyorsa boşluk 0,1 mm'dir. Bir satır seçilince sahnede iki uç arasına boşluğu gösteren bir çizgi çizilir. Çakışan çiftler "çakışıyor" diye listelenir (kapatılabilir); eklemle bağlı parçalar ve yalnız seçili parça seçenekleri çakışma algılamadaki gibidir.

**Delik hizası** (aynı grupta; komut paletinde "delik hizası"), iki parçada birbirinin devamı olan ama ekseni biraz kayık delikleri listeler: cıvatanın geçmeyeceği yerler. Delikler parçaların kendi şekillerinden bulunur (içe bakan yuvarlak duvarlar; dışa bakan pim ve mil delik sayılmaz). Eksenleri **En çok kayma**'dan (mm) fazla ayrık delikler ayrı delik sayılır, tam hizalı olanlar listelenmez; aralarında pul kadar (1 mm'ye kadar) boşluk olan delikler de birbirinin devamı sayılır. Bir satır seçilince deliklerin buluştuğu yerde iki eksen arasına kaymayı gösteren bir çizgi çizilir. Satırda iki deliğin çapı da yazar.

## Tolerans zinciri

İki yüz arasındaki aralığın, parçalar toleransları içinde yapıldığında ne kadar değişeceğini gösterir. **Ölç** aracıyla iki parçanın paralel iki yüzüne tıklayın ve ölçü kartındaki **Tolerans zinciri** düğmesine basın; ya da denetim düğmesinin grubundan **Tolerans zinciri**'ni seçip iki yüze tıklayın. Aradaki ölçüler [bağlardan](07-dunya.md#bağlar-parçaları-yüzünden-kenarından-ekseninden-yerleştirmek) bulunur: her parçanın iki bağı arasındaki boyu, bağların aralıkları ve bir milin deliğindeki boşluğu.

- **Genel tolerans:** ISO 2768-1'in ince, orta, kaba ve çok kaba sınıfı; ölçünün büyüklüğüne göre ± payı verir.
- **Tolerans** sütunu: bir ölçünün kendi toleransı. Sınıf (`f`, `m`, `c`, `v`), ISO 286 sınıfı (`H7`, `g6`) ya da sapma (`±0,1`, `+0,1/-0,05`) yazılır; silinirse genel tolerans geçerlidir.
- **Alt sınır** ve **Üst sınır:** aralığın kabul edilen sınırları. **Sınır dışı**, yapılan montajların ne kadarının dışarıda kalacağıdır.
- **Sıcaklık:** verilirse her parça 20 °C'den o sıcaklığa malzemesiyle büyür.
- **Pay:** aralığın dağılımında ölçünün payı; en büyüğünü daraltmak en çok işe yarar.

Çubuk en kötü durumu (bütün ölçüler sınırında) ve ±3σ aralığını (montajların %99,7'si) ölçekli çizer; sınırın dışına taşan kısım kırmızıdır. Üstüne geldiğiniz ölçü parçaların üzerinde gösterilir. Zincir montajla kaydedilir, sahne ağacında **Tolerans zincirleri** altında durur, bir parçanın boyu ya da yeri değişince yeniden hesaplanır. Dışa aktar düğmesi zinciri PDF ya da CSV olarak yazar.

## Patlatılmış görünüm

**Patlatılmış görünüm** düğmesi parçaları adım adım ayırır (montaj sırası, bakım, belgeler); yalnız görüntüdür, parçaların yeri değişmez.

- **Yeni adım:** sahnede bir parça seçin, yön (±X, ±Y, ±Z ya da ortadan dışa doğru) ve uzaklık verip **Adım ekle**. Parçaya bağlı olanlar onunla birlikte gider; kendi adımları üstüne eklenir.
- **Otomatik patlat:** en büyük serbest parça yerinde kalır. Bir parçaya bağlı her parça ondan bir **Aralık** uzaklaşır, böylece zincir (servo, kol, ikinci servo…) kat kat açılır; serbest parçalar eksen boyunca sırayla ya da ortadan dışa doğru ayrılır. En derindeki parça önce çıkar.
- **Adımlar** listesinde sıra **Yukarı**/**Aşağı** ile değişir, adım silinir. Adımlar dünyayla birlikte kaydedilir ve geri alınabilir.
- **Görünüm** kaydırıcısı toplu hâlden patlatılmışa adım adım ilerler; **Oynat** ve **Topla** bunu canlandırır. Kablolar ayrılan uçlar arasında gevşek çizilir. Pencere kapanınca montaj toplu hâline döner.

## Kayıt ve arıza deneyleri

Montaj bir dünya olduğu için dünyanın bütün araçları burada da çalışır:
- **Kayıt** ile simülasyonu kaydedip render penceresinde yeniden oynatabilirsiniz.
- Pil kısa devresi ya da motor sıkışması gibi arızaları deneyebilirsiniz.
- **Görünüm → Isı kamerası** ve **Görünüm → Çarpışma şekilleri** ile içeri bakabilirsiniz.

---

[← Önceki: 5. Parça](05-modelle.md) · [İçindekiler](README.md) · [Sonraki: 7. Dünya →](07-dunya.md)
