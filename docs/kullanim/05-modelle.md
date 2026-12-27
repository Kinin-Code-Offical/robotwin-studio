# 5. Parça

**Parça** sayfası robotunuzun mekanik parçalarını (şase, braket, kutu, tekerlek göbeği…) 3 boyutlu modellediğiniz yerdir. Nesne modu, düzenleme modu ve klavyeyle hızlı dönüşümlerle çalışır.

Bir dosyada istediğiniz kadar parça olur:
- Sağdaki **Parçalar** listesinde en üstteki her nesne ayrı bir parçadır.
- Bir nesneyi ötekine bağlarsanız (**Ctrl+P**) ikisi tek parça olur; örneğin bir göbeğe takılı lastik.
- Biten parçaları **Montaja gönder** ile robotun [Montaj](06-montaj.md)'ına koyarsınız; her biri ayrı bir gövde olur.

![Parça sayfası](../images/modeler.png)

## Gezinme

| Fare / tuş | İşlev |
| --- | --- |
| Orta tuşla sürükle | Görünümü döndür |
| Shift + orta tuşla sürükle | Kaydır |
| Sağ tuşla sürükle | Kaydır |
| Tekerlek | İmlecin altındaki yere yaklaş / uzaklaş |
| Numpad 1 / 3 / 7 | Önden / sağdan / üstten görünüm |
| Numpad 5 | Perspektif / ortografik |
| Home | Her şeyi sığdır |
| Numpad . | Seçime odaklan |

Bir araç çalışırken de görünüm döner, kayar ve yaklaşır; araç o ana kadarki değerini korur. Tekerlek aracın kendisininse (halka kesimde kesim sayısı, pahta parça sayısı) **Ctrl** + tekerlek yakınlaştırır.

## Nesne ekleme

Araç çubuğundaki **+ (Ekle)** ya da **Shift+A** görünümün üstünde **Ekle** panelini açar; sayfa yan tarafta bir kütüphane sütunu olmadan, görünüm geniş açılır. Panel eklenebilen her şeyi katlanan gruplarda tutar ve gruplar kapalı başlar: **Şekiller**, **Profilden** (örnek bir eskizle gelirler, **Özellikler**'de değiştirilir), **Gövde ve plakalar**, **Braket ve bağlantı**, **Cıvata ve somun**, **Hareket aktarımı** ve **Güç**. Her satır eklediği şeyin küçük resmi, adı ve malzemesidir; imleç bir satırda yarım saniye durunca yanında önizleme açılır: büyük resmi, ne olduğu, malzemesi ve kaç ölçü aldığı. Panel açılınca yazmaya başlamak arar (ad, açıklama ya da malzeme; arama bulduğu grupları açar): **Enter** bulunan ilkini ekler, **Esc** paneli kapatır. Tıklanan satır görünümün ortasına eklenir; görünüme sürüklenirse imlecin altındaki zemine, ızgaraya oturarak eklenir. Son eklenenler **Son kullanılanlar** altında durur. Panelin altında **Referans düzlem / eksen / nokta** ve **STL / OBJ / PLY / STEP içe aktar…** vardır. Aynı liste isteyen için **Pencere** menüsünden açılan **Kütüphane** panelinde de durur.

![Ekle paneli: gruplar kapalı başlar, iki grup açık](../images/model-add-panel.png)

Eklenebilenler:

- **Temel şekiller:** Kutu, Silindir, Koni, Küre, Simit, Boru, Kama, Delikli plaka.
- **Profil:** dikdörtgen, daire, çokgen, kanal veya serbest bir çizimi kalınlık vererek uzatın (ekstrüzyon). **Koniklik (draft)** açısı duvarları yukarı doğru içe eğer, delikleri genişletir: kalıptan çıkacak ya da kolay basılacak parçalar için. Eksi açı tersine genişletir.
- **Geçiş (loft):** alt profilden üst profile geçen katı: kare tabandan yuvarlak ağza bir huni, bir hava kanalı geçişi. İki profil de dikdörtgen, daire, çokgen ya da kanal olabilir; **Yükseklik** aralarındaki mesafe, **Burulma** üst profili döndürür (burgu).
- **Süpürme (sweep):** bir kesiti 3B bir yol boyunca taşır: kulp, boru, bükülmüş çubuk, kablo kanalı. Kesit profil düzenleyicisiyle, yol **Yol noktaları** kutusuna "x,y,z; …" (mm) yazılarak verilir. Köşelerde kesit ikiye bölen düzlemde durur, böylece duvar kalınlığı bükümde korunur; kesit yol boyunca kendi çevresinde dönmez.
- **Helis (yay):** yuvarlak bir teli helis üstüne sarar: basma, çekme ve açık yaylar. **Ortalama çap**, **Tel çapı**, **Adım** (bir turda yükselme), **Tur sayısı** ve **Kapalı uçlar** verilir. Kapalı uçlarda ilk ve son tur tel kalınlığında sarılır, uç sarımlar birbirine değer. Adım telden küçük verilirse sarımlar birbirine girmesin diye tel kalınlığına açılır.
- **Sarma (wrap):** bir profili silindirin çevresine sarar. Profilin X'i çevre boyunca (+X yönünden başlayarak), Y'si eksen boyuncadır; yazı ya da şekil delikleriyle çizilir. **Silindir çapı** sarılacak yüzün çapıdır. **Kabartma (+) / oyma (−)** ile gövde yüzeyden dışarı ya da içeri doğru kalınlık alır. **Bölüm açısı** eğrinin ne kadar ince izleneceğidir. Gövde yüzeyi 0,1 mm aşar: aynı çaptaki bir silindire **Birleştir** ile kabartma, **Kes** ile oyma olur (bir milin üstüne ad plakası, bir düğmeye kavrama oluğu).
- **Sınır ile katı:** ikiden çok kesitten geçen bir gövdedir (şişe, vazo, ergonomik bir sap). Kesitler alttan üste şekil düzenleyiciyle çizilir, **Kesit yükseklikleri** `0; 25; 50` gibi yazılır; **Üste kesit ekle** ve **Üst kesiti kaldır** ile kesit sayısı değişir. Gövde kesitlerden düz parçalarla değil eğrilerle geçer. **Uçlarda dik** açıkken alt ve üst kesitlerden dik çıkar (şişe boynu gibi), kapalıyken eğri uçlarda da sürer. **Kesitler arası bölüm** eğrinin inceliğidir. Kesitler, Geçiş'teki gibi sağdan (+X) başlayarak eşlenir.
- **Döndürme:** bir profili eksen etrafında döndürerek gövde oluşturun.
- **Gövde ve plakalar:** 2WD şasi plakası, Muhafaza kutusu + kapak, Arduino Uno montaj plakası (Uno'nun kendi dört deliğinde ara ayaklar), Raspberry Pi montaj plakası (58 × 49 mm delik deseni).
- **Braket ve bağlantı:** SG90 servo braketi, L braket, Altıgen ara parça (M3), Ara burç, HC-SR04 tutucu, N20 motor kelepçesi, Kablo klipsi.
- **Cıvata ve somun:** altıgen cıvata (ISO 4017), silindir başlı (ISO 4762) ve havşa başlı (ISO 10642) cıvata, setuskur (ISO 4026), altıgen somun (ISO 4032), pul (ISO 7089) ve saplama. **Anma ölçüsü** listeden seçilir (M2–M20), baş, anahtar ağzı ve hatve standarttan gelir. Dişleri gerçektir (ISO 68-1): cıvata, aynı boydaki somuna yan yüzeyleriyle oturur. **Gerçek diş** 0 yapılırsa yerine aynı hacimde düz bir mil gelir; çok cıvatalı montajda hafiftir. **Diş boşluğu** 3B baskı içindir.
- **Hareket aktarımı:** tekerlek göbeği, düz ve helis dişli, iç dişli, kremayer, GT2 kasnağı, mil kaplini ve sabit bilyalı rulman (604–6205, ISO 15 ölçülerinde). Dişlilerin dibi, dişi açan takımın bıraktığı eğridir: az dişli dişli alttan kesilir, **Profil kaydırma** bunu giderir. Aynı modül ve basınç açısındaki iki dişli, adım daireleri değecek uzaklıkta birbirini çevirir: (m·z₁ + m·z₂) / 2.
- **Güç:** 18650 pil yatağı (1–6 hücre).

Parçaların ölçüleri sonradan **Özellikler**'de değiştirilir; yerdeki parça ölçüsü değişince yerde kalır. Doğrulama (`GearGeometryTests`, `ScrewThreadTests`, `RobotPartsLibraryTests`): dişlinin çevresi, kremayer takımın yuvarlanırken bıraktığından 0,2 µm'den az ayrılır (6–40 diş, kaydırılmış profiller); eş dişliler bir diş adımı boyunca iç içe girmeden ve verilen boşluğu koruyarak döner; diş çapları ISO 724'ün değerlerindedir, diş hacmi profilinden hesaplananla binde bir içinde aynıdır; her standart parça her boyunda kapalı bir katıdır; m = 1,5, z = 24 dişlinin diş üstü çapı 39 mm, taban dairesi 32,25 mm; altıgen ara parça anahtar ağzı 5,5 mm; Uno plakasının ayakları kartın delik koordinatlarındadır.

### Ölçülü eskiz

Bir profili ölçülü eskizle de çizebilirsiniz. Profili seçin, denetçide **Ölçülü eskize çevir…** düğmesine basın. Dikdörtgen dış şekil ve yuvarlak delikler ölçüleriyle gelir. Eskiz penceresinde:

1. **Çizgi**, **Dikdörtgen**, **Daire**, **Yay**, **Elips** ve **Spline** ile kabaca çizin. Yakın bir noktaya tıklamak o noktayı paylaşır; neredeyse yatay ya da dikey çizilen çizgi öyle kalır. **Elips**: merkez, büyük eksenin ucu, sonra küçük eksenin genişliği; büyük ekseni ucundaki noktayla döner, küçük yarı ekseni yarıçap gibi ölçülür (yarıçap, çap, eşit, eşmerkezli). **Spline**: geçeceği noktalara sırayla tıklanır, çift tık, Enter, Esc ya da sağ tık bitirir; ilk noktaya tıklamak eğriyi kapatır. Noktalar sıradan eskiz noktalarıdır: taşınır, ilişki ve ölçü alır, eğri onlardan geçer (merkezcil Catmull-Rom: noktalar sıklaşınca düğüm atmaz). Açık bir spline çizgi ya da yayla kapanırsa, kapalı elips ve kapalı spline tek başına profil olur; aynalanır ve çoğaltılır, budanmaz.
2. Seçip ilişki verin: yatay, dikey, paralel, dik, eşit, teğet, çakışık, orta nokta, eşmerkezli, simetrik, sabit.
3. Ölçü verin: uzunluk, mesafe, yatay/dikey ölçü, çap, yarıçap, açı. Değeri kısıt listesinden değiştirin.
4. İki çizginin birleştiği köşe noktasını seçince mm kutusunun yanında **Köşe radyüsü** ve **Pah** çıkar. Çizgiler geri kesilir; radyüs iki çizgiye teğet bir yayla (yarıçapı ölçü olarak gelir), pah düz bir kenarla birleştirir. Köşe, çizgilerin uzantısında sanal sivri olarak kalır; çizgilerin uzunluk ölçüleri ona kadar ölçmeye devam eder. **Yardımcı geometri** açıkken çizilenler profile girmez, yalnız yol gösterir.
5. **Aynala**: tek bir yardımcı çizgiyi (eksen) ve aynalanacak çizgi, daire ve yayları birlikte seçin. Kopyalar eksenin öbür yanına gelir; her kopya noktası aslına simetri ilişkisiyle bağlıdır, yani aslı değişince kopya da izler. Eksen üstündeki noktalar kopyalanmaz, paylaşılır; kopyalanan daireler aslıyla eşit kalır.
6. **Buda**: bir çizginin tıklanan parçası, iki yanındaki kesişimler arasında silinir; hiçbir şey kesmiyorsa çizginin tamamı gider. Daire ve yaylar da budanır: iki yerden kesilen bir daire kalan yaya döner (ölçüsü ve ilişkileri onda kalır), bir yay ucundan kısalır ya da ortası çıkarılıp eşit yarıçaplı iki yaya ayrılır; tek yerden kesilen daire budanmaz. Kesilen uç, onu kesen öğenin üstünde tutulur. **Uzat**: çizginin tıklanan yakınındaki serbest ucu, önünde kesiştiği ilk çizgi, daire ya da yaya kadar uzar. Budanan ya da uzatılan çizginin uzunluk ölçüsü kaldırılır (artık o çizgi yok).
7. **Doğrusal çoğalt / Dairesel çoğalt**: çizgi, daire ya da yay seçince altta **Adet** (aslı dahil) ile X ve Y adımı (mm) çıkar; bir nokta da seçerseniz onun çevresinde döndürür, adımın yerine yayılma **Açı**sı gelir (360° tam tur, eşit aralık). Her kopya bir öncekine ölçüyle bağlıdır: sırada yatay ve dikey ölçü, dairede merkezden çıkan yardımcı kollar arasında eşitlik ve açı. Aslı taşınınca ya da büyüyünce bütün sıra izler; bir aralığın ölçüsünü kısıt listesinden değiştirebilirsiniz.

Sağ tuşla sürüklemek görünümü kaydırır; sürüklemeden bırakınca seçilenin menüsü açılır (ilişkiler, yardımcı geometri, kopyala, çoğalt). Kopyalanan şekil kendi içindeki ilişki ve ölçüleriyle yapıştırılır.

Her değişiklik hemen çözülür ve çizim ölçülere oturur. Pencerenin sağında eskizin durumu yazar:
- kaç serbestlik kaldığı;
- **tam kısıtlı** olduğu (her nokta ve yarıçap belirli, çizgiler yeşil);
- hangi kısıtın başkalarını tekrarladığı.

Öteki kısıtlarla çelişen bir kısıt geri alınır ve çeliştiği kısıtlar adıyla yazılır. Kapalı çizgi ve yay döngüleri profil olur: en büyüğü dış şekil, içindekiler delik.

Pencere kapandıktan sonra ölçüler denetçide de durur. Bir ölçüyü değiştirdiğinizde parça yeniden çözülür.

### Parametreler ve formüller

Hiçbir şey seçili değilken denetçide **Parametreler** bölümü vardır. Burada adlı değerler tanımlayın: `genislik = 80`, `yukseklik = genislik / 2`, `delik_x = genislik * 3 / 4`. Bir parametre sayı ya da öteki parametrelerden bir formül olabilir. Liste hangi sırada yazılırsa yazılsın, parametreler birbirine gereken sırayla hesaplanır. Döngü (a = b, b = a), tanımsız ad ve iki kez tanımlanan ad adıyla yazılır.

Bir parçanın ölçüsüne (kalınlık, çap…) ya da ölçülü eskizin bir ölçüsüne `=genislik` gibi bir formül yazınca o ölçü parametreye bağlanır. Bağlı ölçünün adının önünde **ƒ** görünür; kutuya tıklayınca formülü gösterir. Parametre değişince bağlı ölçüler de, eskizler de yeniden çözülür. Ölçüye düz bir sayı yazmak bağı kaldırır. Parametrenin adı değişince onu kullanan bütün formüllerdeki ad da değişir.

Formülün sonucu satırda yazar. Satırın sonundaki sayı parametrenin kaç formülde geçtiğidir; tıklayınca altında ağacı açılır: ona bağlı parametreler, onlara bağlı olanlar ve en uçta parçaların ölçüleri. Bir ölçüye tıklamak parçasını seçer. Parametrenin açıklaması da orada yazılır.

Formüllerde şunlar kullanılabilir:
- `+ − * / % ^` ve parantez;
- ondalık nokta ya da virgül (`2,5`);
- `pi`;
- derece cinsinden `sin cos tan asin acos atan atan2`, ayrıca `sqrt abs min max round floor ceil hypot`.

Fonksiyon değerlerini `;` ile ayırın (`max(a; b)`), ya da virgülden sonra boşluk bırakın (`max(a, b)`). Düz sayı alanlarına da `20*2` ya da `sqrt(2)*10` yazılabilir.

## Taşıma, döndürme, ölçekleme

1. Nesneyi tıklayarak seçin (**A** hepsini seçer, **Alt+A** seçimi kaldırır).
2. **G** taşı, **R** döndür, **S** ölçekle.
3. İsterseniz **X**, **Y** veya **Z** ile bir eksene kilitleyin ve bir sayı yazın (örneğin `G` `X` `20` → X yönünde 20 mm).
4. **Enter** onaylar, **Esc** iptal eder.

Ekrandaki taşıma / döndürme / ölçekleme tutamaçlarını da sürükleyebilirsiniz. **Yapış** açıkken ızgaraya yapışır; **Ctrl** basılıyken yapışma geçici olarak kapanır. Döndürme, Montaj ve Dünya'daki **Izgara ve yakalama** penceresinin döndürme adımına oturur (varsayılan 15°): üç sayfa aynı adımı kullanır. Tutamaçlar da aynı davranır: döndür halkalarının kameraya bakan yarısı çizilir ve tutulur, tutamaç sürüklerken yerinde kalır, dönülen açı halkanın düzleminde bir dilim ve yanında sayı olarak görünür.

## Boolean (CSG) işlemleri

Delik açmak, cep oymak veya parçaları birleştirmek için:

1. Önce "araç" nesneleri, en son asıl nesneyi seçin (en son seçilen etkin nesnedir; Shift+tık seçime ekler).
2. Özellikler panelindeki **Kes, kırp, birleştir** bölümünden (ya da sağ tık menüsünden, Q araç menüsünden) seçin:
   - **Fark (kırp):** iç içe geçen araçların hacmini etkin nesneden oyar (delik, cep, kırpma).
   - **Birleşim:** araçları etkin nesneyle tek kapalı gövdede birleştirir.
   - **Kesişim:** yalnızca ortak hacmi bırakır.

Araç nesneleri sahneden kalkar ama kaybolmaz: her biri etkin nesnenin **Özellik geçmişi**ne bir özellik olarak girer. Sonuç yine kapalı (su geçirmez) bir gövdedir.

**Gövdeleri karşılaştır**: iki gövde seçiliyken sağ tık ▸ **Gövdeleri karşılaştır…** her birinin hacmini, yüzey alanını ve boyutunu, durdukları yerde ortak hacmi ve yalnız birinde olan hacmi gösterir. Böylece bir parçanın yeni hâli eskisiyle karşılaştırılır; aynıysa "Aynı gövde" yazar.

### Özellik geçmişi

Fark, birleşim, kesişim ve delik sihirbazının delikleri parçayı ağa çevirmez. Parçanın tabanı (örneğin kutu ve ölçüleri) olduğu gibi kalır, işlemler denetçide **Özellik geçmişi** altında sırayla listelenir ve parça her değişiklikte bunlardan yeniden kurulur. Bu yüzden kutuyu uzatınca yuva yine boydan boya keser.

Ölçü değişince özellikler parçayla birlikte gider. Delik, cep ve çıkıntı kendi yüzünde kalır; her yönde kenara mı ortaya mı daha yakınsa ona uzaklığını korur. Böylece uçtan 10 mm içerideki delik uçtan 10 mm içeride kalır, levhanın ortasındaki dört motor deliğinin arası açılmaz. Dairesel desen ekseniyle gider, yarıçapı değişmez. Pah ve yuvarlatma kenarında, birleştirilen gövde yakın olduğu kenarda durur. Bir çıkıntının ya da cebin ölçüsü ya da yeri değişince üstündekiler de onunla gider. Başka bir yer isterseniz **Konum**'a formül yazın (`=genislik / 4`).

- Her özelliğin kutusu onu **bastırır**: parçaya uygulanmaz, ama silinmez.
- Listenin başında tabanı durur (◆ Kutu); özelliğin adına tıklamak onu açar: aracın kendi ölçüleri (silindirin çapı, boyu) ve **Konum X / Y / Z**; deliklerde **Ölçü**, **Tür** ve **Derinlik**. Her ölçü sayı ya da modelin parametrelerinden bir formül (`=genislik / 2`) alır.
- Satırın **⋯** menüsü: **Düzenle**, **Yukarı al** / **Aşağı al** (sıra değişir: önce göbek eklenip sonra delinirse delik göbeği de deler), **Doğrusal desen**, **Dairesel desen** ve **Ayna** (özellik sıra hâlinde, bir eksenin çevresinde ya da bir düzlemin ötesinde yeniden yapılır), **Aracı ayır** (araç yeniden ayrı bir nesne olur) ve **Sil** (özellik geçmişten çıkar).
- Desenin ölçüleri altında açılır: **Adet** (aslı dahil), adım, sıra sayısı ve sıra adımı; dairede eksen, merkez ve açı; aynada düzlem ve yeri. Kopyalar aslını izler: deliğin ölçüsü ya da yeri değişince hepsi değişir, delik bastırılınca kopyaları da kalkar.
- **Diş aç** (silindirin ölçülerinin altında): milin ucuna çapının kendi metrik dişini açar; **Derinlik** dişin boyu, **Hatve** 0 ise normal hatvedir.
- **Kaburga…** (Kes, kırp, birleştir bölümü): parçanın kendi XZ, YZ ya da XY düzleminde bir çizginin iki ucunu, düzlemin yerini ve bir kalınlık verin. Kaburga çizgiden parçanın yakın olan tarafına doğru, parçanın sınırlarına kadar dolar ve düzlemin iki yanına eşit kalınlıkta olur. Bir L braketin iç köşesinde çizgiyle duvarlar arasındaki üçgeni doldurur (payanda). Geçmişe **Kaburga** olarak girer; uçları ve kalınlığı sonradan değişir.
- **Pah ve yuvarlatma** seçili kenarda da geçmişe girer: parçayı düzenleme kipinde (Tab) açıp kenarları seçin, **Ctrl+B** ile pah kırın (tekerlek ya da **+** ile yuvarlatın). Parça henüz parametrikse (bir taban ya da geçmişi olan bir ağ, bu düzenlemede başka bir şey değişmemişse) sonuç ağa pişmez, geçmişe **Pah** ya da **Yuvarlatma** olarak girer; **Genişlik** ve **Bölüm sayısı** sonradan değişir. Kenarlar uçlarıyla saklanır, parçanın ölçüsüyle birlikte gider ve önceki özellikler değişince aynı doğru üzerinde yeniden bulunur: kutu uzayınca, genişleyince ya da kalınlaşınca yuvarlatma bütün kenarı izler, önündeki bir çentik kenarı ikiye bölerse iki parça da yuvarlanır; kenar artık yoksa özellik ⚠ ile söyler.
- **Geçmişi ağa uygula** tabanı ve özellikleri tek bir düzenlenebilir ağa çevirir (tabanı zaten ağ olan bir parçada da). Düzenleme kipinde taşıma, çıkarma gibi bir geometri değişikliği de bunu yapar.
- İşini yapmayan ya da başarısız olan özellik geçmişte ⚠ ve sarıyla işaretlenir, nedeni altında yazar: aracı boş, parçaya değmeyen kesme ya da delik, parçanın içinde kapalı kalıp yüzeye açılmayan delik ya da cep, parçanın içinde kalan birleşim, örtüşmeyen kesişim, parçanın hepsini kaldıran kesme; uygulanamayan bir işlemde parça o özellikten önceki hâliyle kalır. Delik özelliğinin kutuları **Ölçü** ve **Tür** diye adlandırılmıştır.

Her değişiklik geri alınabilir.

### Delik sihirbazı

**Kes, kırp, birleştir** bölümündeki **Delik sihirbazı…** deliği çapla değil vida ölçüsüyle açar: **Tür** (geçiş deliği, silindir başlı vida yuvası, 90° havşa, dişi açılmış delik, kılavuz deliği, ısıyla gömme somun), **Ölçü** (M2–M20, gömme somunda M10'a kadar), **Geçme** (sıkı / normal / gevşek, ISO 273) ve **Derinlik** (0: boydan boya; gömme somunda somunun boyu). Ölçüler standartlardandır: silindir başlı yuva DIN 974-1, havşa ISO 15065, kılavuz çapları kaba diş. **Yüzeye yerleştir**'den sonra her tıklama tıklanan yüzeye, yüzeyin dik yönünde bir delik açar; sağ tık bitirir. Her delik geri alınabilir.

## Dilimleme

Bir nesneyi iki parçaya ayırmak için nesneyi seçin ve **K**'ye (ya da **Dilimle**) basın. Ekranda kesme çizgisinin başına ve sonuna tıklayın: nesne o çizgi boyunca, bakış yönünde kesilir. İki parça da kesit yüzüyle kapatılır, yani ikisi de kapalı gövdedir. Kesitteki delikler açık kalır (boru kesilince halka kesit çıkar). Sonra parçalardan birini seçip **G** ile taşıyabilir, **R** ile döndürebilirsiniz.

![Dilimlenmiş boru, pah kırılmış blok, kalınlık verilmiş tepsi](../images/modeler-cut.png)

Diğer nesne işlemleri: **Ctrl+J** birleştir, ayna kopya (X / Y / Z), doğrusal ve dairesel dizi, **Ctrl+P** ebeveyn yap, **Alt+P** ebeveyni kaldır, **Shift+D** çoğalt, **H** gizle, **Alt+H** hepsini göster. Çoğaltma, ayna ve diziler nesneye bağlı çocukları da alır; kopyanın çocuğu kopyaya bağlıdır.

**Referans geometri**: **Ekle** (Shift+A) ▸ **Referans düzlem**, **Referans eksen** ya da **Referans nokta** seçime göre yapılır. Düzlem: düzenleme kipinde seçili üç noktadan, seçili bir düzlemden 20 mm uzakta, seçili iki paralel düzlemin ortasında ya da seçili bir eksene dik. Eksen: iki noktadan, seçili yuvarlak bir parçanın (silindir, koni, boru, simit, döner gövde) ekseninde ya da seçili iki düzlemin kesiştiği yerde. Nokta: seçili noktada ya da seçili parçaların ortasında. Seçim yoksa görünümün ortasında yatay bir düzlem, dik bir eksen ya da bir nokta gelir. Referansların katısı yoktur: dışa aktarmaya, kütleye ve montaja girmez; ince bir çerçeve, kesik bir eksen çizgisi ya da bir artı olarak adıyla çizilir ve çizgisine tıklanarak seçilir. Taşıma, döndürme ve ebeveyn bağı her nesnedeki gibidir; denetçide yalnız yeri ve çizim boyu vardır. Bir düzlem parçalarla birlikte seçiliyken sağ tık ▸ **Ayna kopyası · Düzlem1 düzlemine göre** parçaları o düzleme göre aynalar; bir eksen seçiliyken **Dairesel dizi…** kopyaları o eksenin çevresinde dağıtır.

Paneller öbür sayfalardaki gibidir: **Kütüphane** solda, **Parçalar** ve **Özellikler** sağda durur. Her biri başlığından sürüklenip öbür yana ya da ayrı pencereye alınır, başlıktaki düğmeyle şeride küçültülür ya da gizlenir; yerleşim saklanır. **N** sağdaki panelleri şeride küçültür ve geri getirir, **T** soldaki araç şeridini gizler ve geri getirir; **Ctrl+Space** görünümün çevresindeki her şeyi kaldırır.

**Özellikler** bir parça seçiliyken adının altında dört sekmeye ayrılır; her seferinde yalnız biri görünür ve seçilen sekme parçadan parçaya korunur. Seçili sekme adıyla, ötekiler simgesiyle durur (adı üstüne gelince):

| Sekme | İçinde |
| --- | --- |
| **Nesne** | Dönüşüm (Konum, Döndürme ve Ölçek, her biri tek satırda X · Y · Z; harfi sürüklemek değeri değiştirir), Boyut ve şeklin kendi ölçüleri |
| **İşlemler** | Özellik geçmişi ve **Kes, kırp, birleştir** (delik sihirbazı da burada: yüzde gezdirilen imleç deliğin ağzını gösterir, tıklamak açar); işini yapmayan bir özellik varsa sekmede ⚠ |
| **Malzeme** | Malzeme, doluluk, katman ya da lif yönü, renk (renk kutusu paleti açar, yanına #RRGGBB yazılır) ve gölgelendirme |
| **Analiz** | Ölçüm (boyut, hacim, kütle, ağırlık merkezi, atalet) ve 3B baskı denetimi |

## Düzenleme modu

**Tab** ile düzenleme moduna geçin. **1**, **2**, **3** tuşları nokta, kenar ve yüz seçimidir. Seçili noktaları, kenarları ya da yüzleri **G** / **R** / **S** ile taşıyın, döndürün, ölçekleyin (nesne modundaki gibi eksen kilidi ve sayı girişiyle).

Seçim: yüz modunda tık, içinde delik olan düz bir yüzün tamamını alır; aynı yere bir daha tıklamak yalnız imlecin altındaki parçasını. **Alt+tık** (sürüklemeden) tıklanan kenarın halkasını seçer, yüz modunda yüz halkasını; **Shift+Alt+tık** ekler. **L** seçimle bağlantılı bütün parçayı seçer. **Ctrl+Numpad +/−** seçimi bir halka büyütür ya da küçültür.

| Tuş | İşlev |
| --- | --- |
| Araç şeridi | Çıkar, İçe kaydır, Pah kır, Yuvarla, Kalınlık ver ve Kabuk elde bekler: görünüme basın, sürükleyin, bırakın; ya da değeri yazıp Enter'a basın. Esc ya da sağ tık aracı bırakır. Aşağıdaki tuşlar ise imlecin altında hemen başlar. **Shift** basılıyken sürükleme onda bir hızla gider |
| E | Ekstrüzyon: yüzleri normal yönünde çıkarır; nokta/kenar modunda seçili kenarlardan yeni yüz çekip taşır |
| I | İçe öteleme (inset) |
| K | Bıçak: ekrana çizilen çizgi boyunca keser (seçim varsa yalnız seçili yüzleri). **C** kipi değiştirir: kes / sağ tarafı sil / sol tarafı sil; silinen tarafın açıklığı kapatılır |
| Ctrl+R | Halka kesim: imlecin altındaki kenarın dörtgen halkası boyunca yeni bir kenar halkası. Basın, kenar boyunca sürükleyip bırakın: kesim orada durur. Ortaya yaklaşınca ortaya oturur (Shift basılıyken oturmaz); iki yandaki uzunluk yanında yazar. Yazılan sayı yakın uçtan uzaklıktır (mm), eksi sayı öteki uçtan. Tekerlek veya +/− kesim sayısını değiştirir |
| O | Orantılı düzenleme aç / kapa: seçili noktalar G, R ya da S ile taşınırken, döndürülürken ya da ölçeklenirken yarıçap içindeki noktalar da gelir. Seçime yakın olanlar çok, uzaktakiler az gelir, yumuşak bir tepe ya da çukur oluşur. Taşırken fare tekerleği yarıçapı değiştirir; etki çemberi pivotun çevresinde kesik çizgiyle görünür. Açıkken mod satırında "orantılı" yazar; seçim ve yarıçap saklanır. |
| Sağ tık ▸ Döndürerek çoğalt | seçili yüzler (yüz yoksa seçili kenarlar) nesnenin X, Y ya da Z ekseni çevresinde, verilen merkezden geçen eksende **Adım sayısı** kadar adımla **Açı** kadar döndürülerek çoğaltılır. 360° tam tur kendine kapanır (bir profilden kasnak, flanş, vazo); daha azı uçta seçimin bir kopyasıyla kapanır. Eksen üstündeki noktalar tek kalır, böylece eksene değen bir profil dolu bir gövde olur. |
| Ctrl+B | Pah kır (bevel): seçili kenarların yerine düz pah yüzü; fareyle genişlik ya da mm yazın. Üç pahın buluştuğu köşeye köşe yüzü eklenir. Tekerlek ya da **+** parça sayısını artırır: pah yuvarlanır |
| Yuvarla (radyüs) | seçili kenarlar iki yüze teğet dairesel bir yayla yuvarlanır (8 parçayla başlar, tekerlekle değişir); her kenarı yuvarlanmış köşe küre parçasıyla kapanır, gövde kapalı kalır |
| F | Yüz doldur |
| M | Birleştir |
| P | Seçimi ayrı nesne yap |
| X veya Del | Sil |
| Shift+N | Normalleri yeniden hesapla |

**Kalınlık ver** yüzeye içe doğru et kalınlığı verir: açık bir yüzey kalın bir duvar olur, kapalı bir gövde içi boş kabuğa döner (örneğin üst yüzü silinmiş kutu → tepsi). Köşelerde kalınlık eşit kalır. **Kabuk** aynısını seçili yüzleri açarak yapar: yüz modunda (3) açılacak yüzleri seçin (kutunun üstü, bir yan), **Kabuk**'a basıp duvar kalınlığını sürükleyin ya da yazın; gövde açık ağızlı, eşit duvarlı bir muhafaza olur.

**Alt böl**, **Yumuşat** (Catmull–Clark), mesafeye göre birleştirme, üçgenleme ve normalleri ters çevirme gibi işlemler panelde ve sağ tık menüsündedir.

![Düzenleme modu: halka kesimler ve kalınlık verilmiş tepsi](../images/modeler-cut-edit.png)

### Esnek bölgeler

Bir parçanın bir kısmı esneyebilir, kalanı rijit kalır: kapaklı kutunun menteşe bandı, bir kat yeri. Düzenleme modunda (Tab) yüz kipinde (3) esneyecek yüzleri seçin; Özellikler'in **Esnek bölgeler** bölümünde **+ Seçili yüzlerden bölge** onları bir bölge yapar. Bölgenin adı, esnek olup olmadığı, malzemesi (verilmezse parçanınki), kalınlığı (0 ise yüzlerinden ölçülür) ve sönümü orada değişir; **Seçili yüzleri ekle**, **çıkar** ve **Seçili yüzler bu bölge olsun** yüzlerini düzeltir, bölgenin adına tıklamak yüzlerini seçili gösterir. Esnek bölgeler görünümde turuncu çizilir. Parça dünyaya gidince fizik bölgeyi bu yüzlerden kurar: bölge parçayı rijit parçalara ayırır ve aralarında canlı menteşe olarak eğilir (bkz. [Esnek gövdeler](../fizik/08-esnek-govdeler.md)). Ağın yüzleri sonradan değişirse bölüm kaç yüzün artık olmadığını söyler.

![Esnek bölge: kapağın ortasındaki menteşe bandı turuncu, yeni bölge olacak yüzler seçili](../images/modeler-regions.png)

## Malzeme ve kütle

Her nesneye bir malzeme (PLA, PETG, ABS, Naylon, Akrilik, Kontrplak, MDF, FR4, Alüminyum, Çelik, Karbon, Kauçuk) ve doluluk oranı (3D baskı için) verin. **Katman yönü** (ahşap ve karbonda **Lif yönü**) parçanın kendi eksenlerinden biridir, parçayla birlikte döner ve dünyaya onunla gider; **Otomatik** baskıyı en kısa kenarı yukarı gelecek biçimde yatırılmış, ağacı en uzun kenarı boyunca kesilmiş sayar. Kütle hacimden otomatik hesaplanır; dünyaya gönderdiğinizde bu kütle kullanılır. Özellikler panelinin **Ölçüm** bölümü boyutları, hacmi, yüzey alanını, kütleyi, ağırlık merkezini ve asal atalet momentlerini gösterir. **Kütle özellikleri…** tam raporu açar: ağırlık merkezinde atalet tensörü (g·mm²), asal eksenler ve momentler; tek nesnede değerler **Dünya eksenleri** ya da **Nesnenin eksenleri** (nesnenin kendi başlangıç noktası ve dönüşü) boyunca verilir; birden çok nesne seçiliyse toplamları (paralel eksen teoremiyle). **Panoya kopyala** raporu metin olarak verir.

### Laminat

Elyaf katmanlarından yapılan bir parça için Özellikler panelinin **Malzeme** sekmesinde **+ Laminat** seçilir. İlk laminat dört karbon katmanıdır (0°, 90°, 90°, 0°; T300/5208) ve x boyunca 100 N/mm çekilir. Katmanlar alttan üste sıralanır. Her satırda katmanın malzemesi (T300/5208, AS/3501, Scotchply 1002), elyaf açısı **θ** (parçanın x eksenine göre, −90…90°) ve kalınlığı **t** (mm) vardır; kalınlık malzemenin katman kalınlığıyla gelir. **+ Katman** son katmanın bir kopyasını üste ekler, × bir katmanı kaldırır. **N (N/mm)** genişlik başına x, y ve kayma (xy) kuvvetleri, **M (N·m/m)** genişlik başına momentlerdir. Bölüm klasik laminasyon kuramıyla hemen hesaplanır. Başlıkta katman sayısı ve toplam kalınlık görünür. **İlk katman hasarı** Tsai–Wu ölçütüne göre ilk kırılan katmanı ve yüklerin o katman kırılana dek kaç katına çıkabileceğini yazar (1'in altı kırmızı). Altında orta düzlemin şekil değiştirmeleri (εx, εy, γxy, µε) vardır. Tablo her katmanın, Tsai–Wu indeksinin daha yüksek olduğu yüzündeki gerilmeleri kendi eksenlerinde (σ1 elyaf boyunca, σ2 elyafa dik, τ12 kayma; MPa) ve Tsai–Wu indeksini verir; 1 ve üstü kırmızıdır. API'den özel değerlerle yazılmış bir katman malzemesi adıyla görünür ve korunur. **Laminatı kaldır** parçayı tek malzemeye döndürür.

### 3B baskı denetimi

Basılan bir malzemedeki (PLA, PETG, ABS, Naylon) parçanın denetçisinde **3B baskı** bölümü vardır. Yazıcınızı seçin; parça durduğu gibi (Z yukarı, en alt noktası tablada) denetlenir:
- **Tabla:** yazıcının baskı hacmine sığıp sığmadığı (yan çevrilmiş hâli de denenir).
- **Ağ:** kapalı olup olmadığı; açık ağ dilimlenemez.
- **Sarkma:** 45°'den yatık, aşağı bakan ve tablada olmayan yüzlerin alanı; bunlar destek ister. Altı yönden biri daha az sarkma veriyorsa yazılır, **Bu yüzü tablaya çevir** parçayı o yöne döndürür.
- **Duvar:** her yüzden parçanın içinden karşı yüze ölçülen en ince duvar. İki çizgiden (0,9 mm) ince yerler uyarılır.
- **Tabla teması** ve **tahmin:** filament (g, m), süre ve katman sayısı. Tahmin; çevre duvarlarını, dolulukla iç kısmı ve sarkmaların altındaki desteği yazıcının akışıyla sayar.

## Görünüm modları

Araç çubuğunun sağında iki düğme vardır. **Görünüm** menüsünde parçanın çizilişi, yanındaki düğmede kesit, analiz ve statik analiz bulunur (basılı tutunca ya da sağ tıklayınca üçü açılır; düğme son seçileni açıp kapatır).

- **Katı görünüm** (Z), **Tel kafes** (Shift+Z), **X-ray (saydam)** (Alt+Z), **Kenarlar**; hepsi **Z** menüsünde de var.
- **Ölç** aracı: iki noktaya tıklayın, mesafeyi gösterir (köşelere yapışır). Tıkladığınız iki yüz arasındaki açıyı da yazar; yüzler paralelse aralarındaki dik aralığı verir (bir duvarın kalınlığı, iki flanş arası). Bir deliğin duvarına tıklayınca deliğin çapını, merkezini ve derinliğini gösterir (delikler parçanın kendi şeklinden bulunur). İlk tık düz bir yüze geldiğinde o yüzün alanını ve çevresini de yazar (aynı düzlemde birbirine bitişen bütün çokgenler tek yüz sayılır; delikli bir yüzün çevresine deliklerinki de girer). Uzunluklar ve alanlar Ayarlar › Birimler'de seçilen birimdedir (mm, cm, inç, mil).
- **Kesit**: bütün nesneler X, Y ya da Z boyunca bir düzlemle kesilir, kameraya bakan yarı kaldırılır ve kesit yüzü parçanın renginde, taranmış olarak gösterilir; duvarlar, delikler ve kaburgalar görünür. Yan yana iki parça ayrı yönde taranır; iç içe geçtikleri yerde taramalar çaprazlaşır. Görünümün üstündeki çubukta eksen seçilir, kaydırıcı düzlemi modelin içinden geçirir, **Ters** öbür yarıyı gösterir. Yalnız görüntüdür: nesneler değişmez; düzenleme modundaki nesne kesilmez. Çubuktaki **Özellikler…** kesitin özelliklerini gösterir: düzlemdeki kesitin alanı, çevresi, ağırlık merkezi, ağırlık merkezinden geçen eksenlere göre atalet momentleri ve çarpımı, asal momentler ve asal eksenin açısı, kutupsal moment, atalet yarıçapları ve kesit modülleri (mm, mm², mm³, mm⁴). Seçili nesnelerin, seçim yoksa görünenlerin kesiti alınır; sonuç panoya kopyalanabilir. Bir kirişin ya da profilin eğilmeye ne kadar dayanacağını görmek için kullanılır.

  ![Kesit: plaka ve deliğine oturan yatak, ayrı yönlerde taranmış](../images/model-section.png)

- **Analiz**: yüzler bir analize göre boyanır, alttaki çubukta her rengin alanı ve payı yazar. **Draft**: çekme yönüne (X, Y, Z, **Ters**) göre her yüzün draft açısı (90° eksi yüzün çekme yönüyle açısı); en az açı kadar ya da fazlası **pozitif** (yeşil, kalıbın bir yarısından çıkar), eksi o kadar ya da azı **negatif** (kırmızı, öbür yarı), arası **draft gerekli** (sarı: düz duvarlar kalıba sürtünür). En az açı yazılıp Enter'la değişir. **Eğrilik**: her yüzün komşularıyla ne kadar büküldüğü (yarıçap); düz, R > 50 mm, 10…50, 2…10 ve 2 mm'den dar bantlarda; keskin kenarlar bükülme sayılmaz. **Simetri**: gövdelerin ortasından geçen X, Y ya da Z düzleminde aynası olmayan yüzler kırmızı. Yalnız görüntüdür; kesitle birlikte de çalışır.
- **Statik analiz** (yükü taşıyan kiriş simgesi): parçanın doğrusal analizi, solda bir çalışma panelinde yukarıdan aşağı: **Analiz türü** (**Statik**: yük durur, **Büyük yer değiştirme** açıkken parçanın dönmeleri adım adım izlenir; **Frekans yanıtı**: yük sallanır; **Geçici yük**: ani yük ya da darbe; **Rastgele titreşim**: parça tutulduğu yerden rastgele bir ivmeyle sarsılır; **Burkulma**: yük parça burkulana dek büyütülür; **Plastik**: yük akmanın ötesine konup kaldırılır; **Çatlak**: yükler parçadaki bir çatlağı açar; dinamik türlerde **Sönüm oranı ζ**, geçici yükte yükün biçimi ve darbenin süresi), **Malzeme** (E, ν ve akma sınırıyla), **Sabitlemeler** (düzenleme kipinde, Tab, yüz seçimiyle seçilen yüzler **+ Seçili yüzleri sabitle** ile; **Tutulan eksenler** XYZ ise her düğümü yerinde tutulur, bir ya da iki eksen seçilirse yüz o eksenlerde durur, öteki yönlerde sürtünmesiz kayar: silindir mesnet, simetri düzlemi; **+ Esnek mesnet**: yüzler birim alan başına bir yayla tutulur, **Sertlik** N/mm³, her yöne ya da yalnız X, Y ya da Z boyunca; kauçuk takoz, zemin), **Yükler** (**+ Yük** menüsünden, seçili yüzlere ya da parçanın tümüne; türleri aşağıda; **Sıcaklık**, °C: yüzler o sıcaklıkta tutulur, parça içinden kararlı iletimle ısınır, öteki yüzleri yalıtılmıştır, ısıl gerilme **Gerilmesiz T**'ye göre hesaplanır; **Yerçekimi**), **Ağ** (eleman boyu, 0 = otomatik; **ağ yakınsaması denetimi** iki kaba ağla daha çözer), **Ön denetim** (sabitleme yoksa, yük yoksa, yüzler artık parçada yoksa ne eksik olduğunu yazar; parça tutulduğu hâlde bir eksen çevresinde dönebiliyorsa, bir yüze iki ayrı sıcaklık verilmişse ya da bir yük doğrudan mesnede gidiyorsa bunu da) ve **Çöz**. Bir satıra tıklayınca yüzleri seçili gösterilir. Parça ikinci derece dörtyüzlülerle (T10) ağlanır ve uygulamanın kendi sonlu eleman çözücüsüyle çözülür. Gerilmenin toplandığı deliklerin, çentiklerin ve iç köşelerin çevresinde ağ eleman boyunun üç katına kadar inceltilir (rapor ne kadar inceldiğini yazar). Otomatik eleman boyu, ağ parçayı kaplayana dek küçülür; yazılan boy parçanın yarısından çoğunu ağın dışında bırakıyorsa (elemandan ince duvarlar) çözülmez ve bunu yazar.

  Seçilen yüzeyler parça değişince de izlenir: delik, pah ya da kesikten sonra çalışma aynı yüzeyi, bölünmüşse bütün parçalarını tutar ve yükler. Yüzey kesilip gittiyse **Ön denetim** hangi sabitlemenin ya da yükün yüzeyini kaybettiğini yazar.

  Yük türleri (yön ve eksen X, Y, Z boyunca ya da üç sayıyla verilir):

  - **Kuvvet** (N) ve **Basınç** (kPa): yüzlere eşit yayılır; basınç her yüzü içe doğru iter.
  - **Tork** (N·m): yüzleri eksen çevresinde (sağ el) burar; bir mil ucunda burulmanın kendi dağılımı T·r/J'dir. Yuvarlak bir yüzün ya da düz bir yüzün ekseni kendiliğinden alınır.
  - **Uzak yük** (N): parçanın dışındaki bir noktada (**Yer**, mm) etkiyen kuvvet; seçili yüzlere kuvvet ve moment olarak aktarılır. Kola takılıp 20 cm ötede taşınan bir yük böyle verilir.
  - **Nokta yükü** (N): yüzeyde bir yere konur ve **Yarıçap** içine yayılır (0: bir buçuk eleman). Tek düğüme konan kuvvetin gerilmesi ağ inceldikçe sınırsız büyürdü; bu yüzden yarıçap bir elemandan küçük olamaz.
  - **Yatak yükü** (N): yuvarlak deliği bir pim gibi iter; basınç ittiği yarıda kosinüsle dağılır, öteki yarıda yoktur.
  - **Cıvata** (N): seçili yuvarlak delikten geçen cıvatanın sıkma kuvveti. Başı deliğin bir ucundaki halkaya, bağlandığı parça öteki ucundaki halkaya aynı kuvvetle basar; **Sıkma torku** yazılırsa kuvvet T = 0,2·F·d'den bulunur (d, deliğin çapından). Yalnız bir ucu açık delikte cıvatayı dişi tutar: diş deliğin duvarını açık uca doğru çeker, oradaki halka geri basılır. Cıvata parçayı sıkar, itmez; üstünde yalnız cıvata olan parçaya sabitleme gerekmez.
  - **İvme** (g): parçanın tümünü, kütlesiyle orantılı, yerçekimi gibi bu yönde çeker (5 g düşme, iniş).
  - **Merkezkaç** (dev/dk): parça, **Yer**'den geçen eksen çevresinde düzgün döner; her noktası eksenden dışa ρ·ω²·r ile çekilir (pervane, fan kanadı, volan).

  - **Simülasyondan**: dünyada bir koşuda parçanın taşıdığı temas, eklem, kaynak ve ip kuvvetleri. Dünyada **Render** penceresinde parçanın **Gerilme**'si açıkken alınan koşu, o parçanın yüklerini saklar; parçanın analizinde **+ Yük ▸ Simülasyondan** aynı biçimdeki parçanın koşularını sıralar. Yükler en zorlu on iki anıyla gelir; hepsi tek tek çözülür ve en yüksek gerilmeli an gösterilir, **An** listesi birini seçer. Parçanın ağırlığı ve ivmesi de alındığı için yükler dengededir: sabitleme gerekmez, parçayı kendi ataleti tutar. Dünyada sabit duran bir parçanın tutulduğu yüzü ise seçilir.

  Yükler parçanın üstünde de görünür: kuvvet bir ok, tork ve merkezkaç bir halka, basınç yüze yayılmış küçük oklardır; her birinin yanında değeri yazar. Oku boyunca sürüklemek yükü büyütür ya da küçültür, ucundaki noktayı sürüklemek yönünü çevirir (eksenlere ve yüzün normaline oturur; **Shift** basılıyken oturmaz), değere tıklamak onu yazdırır. Sürüklerken **Esc** eski haline döndürür.

  Çatlak ve topoloji türleri ivme, merkezkaç ve simülasyon dışındaki yükleri alır. Yüklerin hepsi kuvvet değilse çatlağın çevrimdeki salınımı yüzdeyle yazılır.

  **Yük durumları** (statik analizde) yükleri adlarıyla durumlara ayırır: her yükün **Yük durumu** alanına bir ad yazılır (ölü, hareketli, rüzgâr). **+ Kombinasyon** durumları çarpanlarıyla toplar (1,35·ölü + 1,5·hareketli); kombinasyon yoksa her durum tek başına çözülür. Ağ bir kez kurulur, hepsi onun üstünde çözülür ve en yüksek gerilmeli kombinasyon kendiliğinden gösterilir; tablo hepsinin gerilmesini ve emniyetini yazar, **Kombinasyon** listesi birini parçanın üstünde gösterir.

  **Akma sınırındaki yük** (statik analizde) parçanın ne kadar yüke dayandığını yazar: tüm yüklerin ortak çarpanı ve her yükün, ötekiler olduğu gibi dururken emniyet katsayısını 1 yapan büyüklüğü (N, N·m, dev/dk…). Sıcaklığın gerilmesi büyütülmez.

  Geçici yükte her yüke bir **zaman tablosu** verilebilir: t (ms) ve çarpan, elle ya da iki sütunlu bir **CSV** dosyasından; noktaların arası doğrusaldır, son değer tutulur. Tablosu olmayan yükler çalışmanın ani yükünü ya da darbesini izler.
  Dinamik türlerde parçanın tutulduğu yerdeki en düşük sekiz doğal frekansı bulunur ve yük, yükün durduğu haldeki en çok hareket eden noktada izlenir. **Modlar** tablosu her modun frekansını ve X, Y, Z yönündeki etkin kütle payını (parçanın kütlesinin yüzdesi) yazar; **Σ** satırı payların toplamıdır, her yönde %90'a yaklaşması bulunan modların yükü karşıladığını gösterir. Bir modun numarasına tıklayınca parça o modun biçimiyle (büyütülmüş) ve hareketinin büyüklüğüyle (0–1) boyanır; bir sonuç çipi olağan görünüme döndürür. **Dinamik yanıt** bölümü bir eğri gösterir. **Frekans yanıtı**nda bu, genliğin frekansa (logaritmik) göre eğrisidir: her kipte bir tepe vardır. **Geçici yük**te ise yer değiştirmenin zamana göre eğrisidir. İkisinde de kesikli çizgi yükün durduğu haldeki değeri gösterir; altında tepenin yeri ve yükün durduğu hale göre katı yazar. Bu kat gerilmeyi de aynı oranda büyütür. Kipler süperpozisyonla çözülür (her kip aynı sönümlü bir salınıcı; dışarıda kalan kipler yükü durur gibi karşılar). Çelik konsol kirişte ilk kip 814 Hz çıkar (kiriş teorisi 815 Hz). ζ = 0,02 ile rezonansta uç yükün durduğu halin 24,3 katı gider (1/2ζ = 25); ani yükte 1,89 katı gider.
  **+ Yer değiştirme** (statik analizde) seçili yüzleri kuvvetle değil, verilen kadar (mm) götürür: sıkı geçen bir parça, bir krikonun kaldırdığı uç. Bunun kaç newton istediği sonuç tablosunda yazar. Küçük yer değiştirmeli analizde, yük durumu ve yük sınırı olmadan çalışır.
  **Büyük yer değiştirme** (statik analizde) parçayı yük altında adım adım büker. Yükler yönlerini korur ve parça bükülen haliyle yük taşır. Gerilme, bükülen parçanın kendi gerilmesidir (Cauchy). Uzun ince bir şeritte doğrusal analizin uzattığı sehim böylece düzelir: ucundan 2·EI/L² ile itilen 60 × 4 × 1 mm PLA şerit 29,3 mm iner (elastika 29,6 mm), doğrusal analiz 39,3 mm derdi.
  **Burkulma** türü, yüklerin kaç katında parçanın burkulacağını bulur. Bunlar doğrusal burkulmanın en düşük dört yük çarpanıdır ve not olarak yazılır; sonuç tablosunda en düşüğü **Burkulma çarpanı** olarak görünür. Çarpan 1'in altındaysa parça bu yüklerde burkulur ve kırmızı yazıyla uyarılır. **Şekil değişimi** açıkken parça ilk burkulma biçimiyle çizilir. Yüklerin gerilmesi parçayı geometrik rijitliğiyle yumuşatır; parça (K + λ·Kσ)·φ = 0 olduğunda burkulur. Yalnız çekilen bir parça burkulmaz. Bir ucu tutulu, öbür ucundan ekseni boyunca itilen 200 × 10 × 10 mm çelik kolon Euler'in π²EI/(4L²) yükünün %0,13 üstünde burkulur. Kusursuz geometri varsayılır: gerçek bir parça kusurları yüzünden daha düşük yükte burkulur.
  **Plastik** türü yükleri adım adım koyup tümüyle kaldırır. Malzeme akınca J2 (von Mises) plastikliğiyle akar; pekleşmesi malzemenin akma, çekme dayanımı ve kopma uzamasından gelir. von Mises ve yer değiştirme yük altındaki plastik çözümü gösterir. Yük kalkınca **Kalıcı şekil** parçanın kalan biçimini, **Artık gerilme** içinde kalan gerilmeyi gösterir; tabloda ikisinin en büyüğü ve en büyük plastik şekil değiştirme yazar. Uç momentleriyle ilk akmasının 1,4 katında bükülüp bırakılan bir çelik çubuk, kiriş teorisinin kalan eğriliğini %0,7 farkla verir.
  **Sünme** türü yükleri saatlerce tutar: parça Norton–Bailey yasasıyla süner (ε̇ = A·e^(−Q/RT)·σⁿ·tᵐ), gerilmeleri gevşer ve yayılır. **Sünme yasası** bölümüne A (MPa ve saatle, kaynakların verdiği gibi), n, m, isteğe bağlı Q (kJ/mol) ve A'nın ölçüldüğü sıcaklık yazılır; malzemenin ölçülmüş yasası varsa kendiliğinden gelir. Ayrıca parçanın **Sıcaklık**'ı, **Süre (saat)** ve saklanacak **An sayısı** girilir. Sıcaklık yüzleri verilirse her nokta kendi sıcaklığında süner. Sonuçta **Zaman** çubuğu anlar arasında gezer (saat de yazılabilir). Tablo t = 0 ile sondaki yer değiştirmeyi ve von Mises'i karşılaştırır; ayrıca en çok yer değiştiren noktanın log zamanda eğrisi ve **Sünme gerinimi** katmanı görünür. Renk ölçeği bütün anlarda aynıdır.
  **Topoloji** türü, parçanın kendi ağında yükleri en az esneyerek taşıyan malzeme dağılımını arar (SIMP). **Hacim oranı** (%5–95) parçanın ne kadarının kalacağını verir. **+ Seçili yüzleri koru** ile seçilen yüzler de dolu kalır; sabitlenen ve yüklenen yüzler zaten dolu kalır. Yerçekimi bu türde kapalıdır. Önce tam parçanın statik çözümü yapılır, sonra 150 yinelemeye dek optimizasyon. Çözerken durum satırı ilerlemeyi yüzde olarak yazar, **Durdur** çözümü keser. Sonuçta **Yoğunluk** her düğümün doluluğunu gösterir (0 boş, 1 dolu). Tabloda kalan hacim oranı ve uyumun (yüklerin yaptığı iş) ilk ve son değeri, grafikte uyumun yinelemelere göre değişimi vardır. **Parça olarak ekle** yoğunlukların bıraktığı parçayı aynı malzemeyle, bu parçanın yanına yeni bir parça olarak ekler. 3456 elemanlı bir parça yaklaşık bir dakikada çözülür.
  **Rastgele titreşim** türünde parça, tutulan yüzlerinden bir eksen boyunca rastgele bir ivmeyle sarsılır (taban uyarımı). Bu türde yükler, sıcaklıklar ve yerçekimi kullanılmaz: sarsıntı yüktür. **Titreşim yoğunluğu (PSD)** tablosunun her satırına frekans (Hz) ve yoğunluk (g²/Hz) yazılır; noktaların arası log–log çizilir. İlk tablo NASA GEVS'in bir bileşen için yeterlilik düzeyidir (14,1 g rms). **+ Satır** son satırın bir oktav üstüne bir satır ekler, × bir satırı kaldırır; tablonun altında girişin g rms değeri görünür. **Yön** X, Y ya da Z'dir; **Mod sayısı** (1–100) kullanılan en düşük modlardır; **Sönüm oranı ζ** her modda aynıdır. Sonuçta **RMS von Mises** (1σ) her noktadaki eşdeğer gerilmenin RMS'ini, **Emniyet katsayısı** akma sınırının 3σ tepeye oranını, **Ömür** ise malzemenin S-N doğrusundan Dirlik yöntemiyle saat olarak ömrü gösterir. Tabloda giriş, en yüksek RMS gerilme, 3σ tepe, en düşük emniyet katsayısı ve en kısa ömür vardır. **Modlar** tablosu kütlenin en az %1'ini sarsan modları frekanslarıyla ve eksen boyunca kütle paylarıyla yazar; **Σ** bütün modların toplamıdır ve %80'in altında kalırsa daha çok mod önerilir.
  **Çatlak** türü, parçanın yüzeyinden içeri giden düz cepheli bir kenar çatlağını yüklerin altında çözer. **Yer (mm)** çatlağın ağzıdır (parçanın kendi eksenlerinde X, Y, Z); **Düzlemin normali** çatlak düzlemine dik eksen, **Cephe** çatlağın ucunun uzandığı eksendir, **Derinlik (mm)** çatlağın içeri boyudur. İlk çatlak parçanın üstünde, ortasında, uzun kenarına dik ve yüksekliğinin onda biri derinliktedir. **+ Seçili yüzden** ağzı seçili yüzün ortasına koyar ve çatlağı o yüzden içeri doğru büyüyecek biçimde çevirir. **K_IC (MPa√m)** malzemenin tokluğudur, başka bir değer yazılabilir. **Yük çevrimleri** açıkken yükler sıfırdan tepeye tekrar eder: **ΔF (N)** kuvvetin salınımı, **Paris C**, **Paris m** ve **ΔK_th** malzemeninkidir, değiştirilebilir. Bu türde yalnız kuvvet ve basınç yükü vardır (sıcaklık ve yerçekimi yok), ağ yakınsaması denetimi kullanılmaz. Sonuçta **Çatlak cephesi** tablosu cephe boyunca ortalama K_I, K_II, K_III, eşdeğer K, J, K_IC ve güvenliği (K_IC / K_eş) yazar; K_eş K_IC'yi aşarsa uyarı çıkar. Grafik K_eş'in çatlak boyuyla değişimini ve K_IC çizgisini gösterir. Çevrimlerle **Büyüme** bölümü kırılmaya kadar çevrim sayısını (eşiğin altında ∞), kritik boyu ve çatlak boyunun çevrimlere göre eğrisini verir. Renkler çatlaklı parçanın gerilmesi ve yer değiştirmesidir; çatlağın ucundaki gerilme doğası gereği akmanın üstündedir, bu yüzden akma uyarısı bu türde gösterilmez.

  Çözüm şunları varsayar:

  - Malzeme doğrusal elastik, yer değiştirme küçüktür; gerilme akma sınırının altında geçerlidir (**Büyük yer değiştirme** ve **Plastik** dışında).
  - Baskı parçanın dayanımı ve rijitliği doluluğu kadardır (%30 dolu PLA, som olanın 0,55'i). PLA, PETG, ABS, naylon, kontrplak ve MDF katmanlarının arasından, ahşap ve karbon lifi boyunca daha düşük yükte ayrılır; emniyet katsayısı, ömür ve akma sınırındaki yük bunu sayar. Rastgele titreşim ve çatlak türleri saymaz ve bunu ön denetimde yazar.
  - Cam, seramik, beton ve akrilik akmadan kırılır; emniyet katsayıları çekme ve basma dayanımlarından okunur, von Mises'ten değil. Bastırılan cam, çekilenin on katından çoğunu taşır.
  - Kuvvet ve basınç yüzeye düzgün yayılır. Keskin bir iç köşe ve sabitlemenin kenarı, ağ inceldikçe büyüyen tekil bir tepe verir; bu yüzden en yüksek değerin yanında %98'lik değer de yazılır.
  - Sabit yüz tamamen tutulur, gerçek bağlantıdan daha rijittir. Kayar yüz tutulan eksende hiç kıpırdamaz, öteki yönlerde sürtünmesiz kayar. Esnek mesnet çekmede de tutar, ayrılmaz.
  - Cıvatanın sıkma kuvveti yük altında değişmez: bağlantı açılmaz ve cıvata dış yükten pay almaz.
  - Sıcaklık kararlı iletimle dağılır; sıcaklığı verilmeyen yüzler yalıtılmıştır ve yük kombinasyonlarında çarpan almaz.
  - Burkulma kusursuz bir geometri içindir; gerçek parça daha düşük yükte burkulur.
  - Kötü biçimli bir elemanın çevresindeki gerilme güvenilmez: eleman boyu küçültülür.

![Dayanım analizi: çelik konsol kirişin frekans yanıtı, 814 Hz'de tepe](../images/part-frequency.png)
  Sonuç parçanın üstünde renklerle görünür: **von Mises**, **yer değiştirme**, **emniyet katsayısı** (akma sınırına ve katmanların ya da lifin ayrıldığı yüke göre, hangisi önceyse; 1'in altı kırmızı yazıyla uyarılır), **ömür**, **ağ kalitesi** ya da, sıcaklık verilmişse, **sıcaklık**. **Ağ kalitesi** her düğümü en kötü elemanının değeriyle boyar: ölçekli Jacobian ile (eğri elemanlarda) Jacobian oranının küçüğü; düzgün eleman 1, 0,1'in altı kötüdür (kırmızı). Kırmızı yerdeki gerilmeye güvenilmez. **Ömür** yükler tekrarlanınca her noktanın kaç çevrimde yorulup kırılacağıdır (S-N eğrisi); kısa ömür kırmızıdır ve en kısa ömür tabloda yazar. Yükün nasıl tekrarlandığı seçilir: **0 → tepe** (yük gelip gider) ya da **± tepe** (yük yön değiştirir). 0 → tepe'de ortalama gerilme Goodman doğrusuyla hesaba katılır: çekilen yer bastırılan yerden çabuk yorulur, basıdaki ortalama gerilmeden ise pay alınmaz. Dayanım sınırı olan bir çelik, ± tepe yükte bu sınırın, 0 → tepe yükte 2·Se·σu/(Se + σu)'nun altında sonsuza dek yaşar; bu ömrün üstü 10⁹ diye yazar. Renk ölçeği on banttır: birimi (MPa / kPa / Pa, mm / µm), sonucun kendi aralığı ya da **Sabit ölçek** ile elle verilen aralık (çalışmalar aynı ölçekte karşılaştırılır); **Şekil değişimi** parçayı büyütülmüş biçimde gösterir. **Güvenilirlik** bölümü ağı (eleman sayısı ve boyu, sabit ve yüklü düğümler), çözücüyü (yineleme, artık, toplam yük), ağ belirsizliğini (GCI, %98'lik gerilmenin üç ağdaki değerinden; ağdan bağımsız değerle), ve **referans çözümü** (cevabı bilinen bir durum, uçtan yüklü çelik konsol kiriş, aynı çözücüyle çözülür ve kiriş teorisiyle farkı yazılır) yazar; altında bu çözümün kendi notları durur (en ince eleman, eğri yüzeyin dışında kalan düğümler, kötü biçimli elemanlar). Bir değişiklikten sonra yeniden çözünce **Karşılaştırma** önceki ve şimdiki sonucu yan yana koyar; **İki görünümde yan yana** görünümü ikiye böler: şimdiki çözüm solda (düzenleyicinin kendi görünümünde), önceki sağda, aynı kamerayla (görünümü döndürmek ikisini birlikte döndürür) ve ikisini birden kapsayan tek renk ölçeğiyle (bir renk iki görünümde aynı değerdir). Parçanın şekli değişince sonuç artık ona uymaz: renkler parçadan kalkar ve panel yeniden çözmeyi ister. Çalışma parçayla birlikte kaydedilir.

![Statik analiz: çelik konsol kirişin gerilmesi](../images/part-study.png)

## Kaydetme ve dışa aktarma

- Model `.rwmodel` dosyası olarak kaydedilir (Ctrl+S).
İkisi de araç çubuğundaki **…** menüsündedir.

- **İçe aktar:** STL, OBJ, PLY, COLLADA (`.dae`) ve CAD dosyaları: STEP (.step, .stp), IGES (.iges, .igs). CAD dosyaları Open CASCADE ile ağa çevrilir; montajdaki her gövde yerinde ve renginde gelir. STL, OBJ ve PLY birim taşımaz: içe aktarmadan önce küçük bir pencere birimi sorar (mm, cm, m, inç), her birimle çıkacak boyutu gösterir ve makul boyutu veren birimi önerir (milimetreyle dışa aktarılmış bir OBJ metre sayılırsa 50 m'lik bir parça olur); seçilen birimle parça bir milimetreden küçük ya da 20 metreden büyükse uyarır. Aynısı **Dünya**'da model eklerken de sorulur. İçe aktarılan ağ gelirken onarılır: çakışan köşeler birleştirilir, alanı olmayan ve iki kez verilmiş yüzler silinir, T-bağlantılar bölünür, 64 kenara kadar delikler (birkaç eksik üçgenin bıraktığı boşluk) ortasından yelpazeyle doldurulur ve bütün yüzler aynı yöne, dışa çevrilir. Durum çubuğu ne yapıldığını ve onarılamayanı yazar (`Ağ onarıldı: 1 delik dolduruldu, 1 ters yüz çevrildi`; daha büyük açıklık ya da üç yüzün paylaştığı kenar kalırsa kaç tane olduğu ve parçanın kapalı katı olmadığı); sağlam bir ağ olduğu gibi gelir. Doğrulama (`MeshRepairTests`): üst yüzü eksik, bir üçgeni ters, biri iki kez, biri alansız 10 mm'lik küp kapalı 1000 mm³'lük küp olur; uçları açık bir boru 16 kenarlık sınırla açık kalır ve söylenir, sınırsız iki ucu da dolar.
- **Teknik resim:** **…** listesindeki **Teknik resim…** parçayı kaydetmeden önce paftasıyla gösterir (Dışa aktarmanın **PDF teknik resim** türü aynı paftayı doğrudan yazar): A4'te üç görünüş ve izometrik görünüş, dış ölçüler, gizli çizgiler, malzeme ve kütle. Yuvarlak delikler adlandırılır (A1, A2, B1 …; bir harf bir çap ve derinliktir) ve sağdaki tabloda çapı, derinliği ve görünüşün sol alt köşesinden yeri yazar; A4'e sığmayan tablo için pafta A3 olur. **DXF** bir görünüşün (üstten, önden, soldan) görünen çizgilerini 1:1 ve milimetre yazar: lazer ya da su jetiyle kesmek içindir, delikler gerçek çemberdir. Doğrulama: `PartDrawingTests`.
  - **Kesit:** **Dikey kesit** ya da **Yatay kesit** seçiliyken bir görünüşe tıklanan yerden parça kesilir. Düzlem yakınındaki delik eksenine ya da ortaya gelir; kesilen yüz taralıdır, üstünde A–A yazar. Çizgisinden sürüklenir ya da yeri yandaki listeye yazılır; öbür yandan da baktırılır.
  - **Ayrıntı:** bir görünüşün ya da kesitin üstünde sürüklenen daire paftada büyük çizilir; ölçeği kendiliğinden seçilir ya da listeden verilir.
  - Seçilen Delete ile silinir, Ctrl+Z geri alır. Pafta gerektikçe A4'ten A0'a büyür, parçanın ölçeği küçülmez. Kesitler ve ayrıntılar parçayla saklanır; pafta PDF, SVG ve DXF olarak kaydedilir. Dünyada ve montajda aynı pencere görünümün kamera menüsündeki **Teknik resim…** ile açılır. Doğrulama: `SheetSectionTests`.
- **Dışa aktar:** STL (mm), OBJ, PLY, STEP (mm), PDF ve DXF. STEP'e üçgenler değil yüzeyler yazılır: düz yüzler bütün, silindir, koni, küre ve yuvarlatılmış kenarlar gerçek yüzeydir; dosyayı açan program deliği çapıyla görür. Vida dişi, dişli yanağı ve elips gibi çekilmiş eğriler de tek tek eğri yüzeydir: sekiz M6 dişli delikli bir levha 16 230 üçgen yerine 694 yüz, 3,6 MB tutar. Açık (kapalı olmayan) ağlar için uyarı verir. 3D yazıcıya göndermek için STL kullanın. Doğrulama (`StepWriterTests`): eğik, çapraz ve havşalı delikler, küre, simit ve yuvarlatılmış blok dahil on altı katı Open CASCADE'de kapalı tek katı olarak açılır; gmsh'in çekirdeği hacimlerini kapalı formülle 10⁻¹² içinde, iki silindirin kesiştiği katıda 2·10⁻⁶ içinde aynı ölçer (`RealStepTests`). Vida dişlerinin hacmi formülüyle 3·10⁻⁶, dişlilerinki 4·10⁻⁵ içindedir (`StepSweepTests`, `RealStepTests`); on altıdan az dişli, dibi oyulan bir dişlide ağın kendi çözünürlüğü yüzünden 3·10⁻⁴'e çıkar. Doğrulama (`RealStepTests`, bağımsız bir çekirdekle: gmsh'in kendi Open CASCADE'i): gmsh'in yazdığı kutu, silindir, küre, delikli plaka ve kenarları yuvarlatılmış blok gmsh'in hacmi ve sınır kutusuyla gelir (düz yüzlerde tam, eğrilerde ağın sapması kadar: −0,40 … +0,06 %); köprünün yazdığı STEP dosyaları gmsh'te birer katı olarak, hacim milyonda bir, kutu 0,1 µm içinde aynı okunur.

## Montaja gönder

**Montaja gönder** düğmesi seçili parçaları (seçim yoksa hepsini) projenin [Montaj](06-montaj.md)'ına gönderir:

- Her parça hesaplanan kütlesiyle ayrı bir gövde olur.
- Parçalar modellendikleri düzenle gelir ve montajda var olanların yanına, yere kurulur.
- Projenin montajı henüz yoksa önce kurulur. Parça sayfasından ayrılmazsınız.
- Bir parçayı değiştirip yeniden gönderince yerinde güncellenir. Kendi orijini ve bağlantıları yerinde kalır.
- İç içe duran iki ayrı parça için uyarı çıkar. Silinen parçalar montajdan kaldırılsın mı diye sorulur.

![Montaja gönderilen parçalar robotun yanında](../images/montaj-parts.png)

Bir parçayı test dünyasına engel ya da rampa gibi **tek bir gövde** olarak koymak için sağ tık menüsünden **Test dünyasına tek gövde olarak koy** deyin. Bu seçenek montajı değil, açık bir test dünyasını hedefler.

---

[← Önceki: 4. Kod](04-kod.md) · [İçindekiler](README.md) · [Sonraki: 6. Montaj →](06-montaj.md)
