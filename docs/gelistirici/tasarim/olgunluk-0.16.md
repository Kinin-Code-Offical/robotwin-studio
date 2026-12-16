# 0.16: görüntü, hız ve canlı hasar

0.15 genel fizik motorunu ve öğrenilmiş modelleri tamamlar. 0.16 yeni bir alan açmaz: var olanı daha anlaşılır, daha hızlı ve
daha gerçek yapar. Dışarıdan gelen bir öneri listesi (14 başlık) bu sürümün girdisidir. Aşağıda her başlığın bugünkü karşılığı,
eksiği ve yol haritasındaki maddesi var.

## Bildirilen hatalar: güncel motorda yeniden ölçüldü

Liste 0.15.1'in bağımsız denemelerinden hatalar bildiriyor. Düzenekler yeniden kuruldu, sayılar 14 Aralık 2026'nın motorundan:

| Bulgu | 0.15.1'de | Bugün | Test |
| --- | --- | --- | --- |
| Sürgülü kapı, rayın hizası dışında bir engele çarpınca | 77,5 mm içine giriyor, raydan 32,09 mm kayıyor, defter %99,74 açık | 0,002 mm; 0,1 mm; %0,2 (5–500 kg engel, 1 ve 3 m/s) | `ReportedWorldsTests` |
| 54 bloklu Jenga kulesi | 3,10 mm iç içe | dururken 0,033 mm, ortasından blok çekilirken 0,062 mm | `ReportedWorldsTests` |
| Hızlı üç eksenli serbest dönüş: açısal momentum | %8,02 | 10⁻¹¹ (60 rastgele küme) | `SpinTests`, `RandomLabInvariantTests` |
| Mıknatısların enerjisi | %2,5–20 sapma | mıknatısların verdiği ile cismin aldığı %0,04 içinde | `MagnetLedgerTests` |
| Diferansiyel sürüşte sağ ve sol dönüş | %32,9 fark | hazır araçlarda %0–0,7 | `DriveSymmetryTests` |
| Yüksek kütle oranında içe girme | kalan penetrasyon | duran yük 100 000:1'de 0,000 mm. Hafif parça iki cisim arasında sıkışırken (365:1) 3,7 mm'den 0,5 mm'nin altına indi | `LoadOnPlateTests`, `RandomLabArenaTests` |
| Eşzamanlı simetrik çarpışma | küçük yönsel sapma | en çok 1,2 µm | `SymmetricCollisionTests` |
| Sigorta atınca enerji defteri | küçük farklar | %0,035 | `FuseEnergyTests` |
| Düz temasın ısı iletmemesi | ısı yolu yok (güncel motorda da öyleydi: 20 W'lık bakır bloğun altındaki alüminyum 25,00 °C'de kalıyordu) | 14 Aralık'ta düzeltildi: yol temasın yükünden ve yerinden, 60 s'de 53 J; temasla gelip gidiyor, grafikte kenarı var | `TouchHeatTests` |

Bildirilen düzeneklerin dosyaları elimizde yok; kapı ve kule tarife göre kuruldu. Farkı sürdüren bir dünya dosyası gelirse o da
teste girer. Etkileşim grafiği eksiklerinden açık su, dönen mıknatıs ile bobin, uyuyan ve eskiyen temaslar 0.15.3'te eklendi
(`InteractionGraphTests`).

## Başlıklar, bugün ve eksik

| Başlık | Bugün var | Eksik | Madde |
| --- | --- | --- | --- |
| 1. Başsız resim | Her çekirdekte çizen ışın kamerası: gölge, ışığın yönü, pozlama, kesit, saydam ve patlatılmış görünüm, kadraj | Malzemenin dokusu, pürüzlülüğü, metalliği, camı ve suyu; yumuşak gölge, ortam örtülmesi, gökyüzü ışığı; GPU | `bas-isik`, `bas-gpu` |
| 2. Video | Başsız GIF (kare hızı, ağır çekim, olayın çevresi, katmanlar), uygulamada MP4, ara kareler, nesneyi izleyen kamera | Başsız MP4 ve WebM, 24/30/60 kare, aynı anda birkaç kamera, olaya kendiliğinden yakın plan | `video-cikti`, `video-olay` |
| 3. AI'ın görmesi | Derinlik, yüzey normali, nesne ve sınıf maskesi, malzeme kimliği, görünürlük, hareket, nokta bulutu, sıcaklık ve gerilme; kamera parametreleri ve zaman | Çarpışma geometrisi, kuvvet ve tork okları, kütle merkezi ve atalet eksenleri, eklem ve sınırları, temas noktaları aynı resimde | `ai-katman` |
| 4. API'den CAD | Çekme, döndürme, loft, sweep, sarmal, boolean, delik, havşa, yuvarlatma, formüllü ölçüler, yerleştirme; kısıtlı eskiz, dişliler, vida dişi, desenler, standart bağlantı elemanları, gerçek yüzeyli STEP | STEP'in Linux'ta okunması, teknik resim ve tolerans | `step-okuma`, `d10-4`, `d10-12` |
| 5. Görsel ve fiziksel geometri | Uygulamada çarpışma şekilleri görünümü, hacim ve en uzak sapma; bağlı parçalar için gömülme denetimi | Aynı ölçüler API'de, her parça için başlangıç gömülmesi ve boşluk denetimi, deliği kapanan parçanın uyarılması | `carpisma-denetim` |
| 6. Hasar ve kırılma | Eklem, kablo, pervane, kol ve esnek gövdede kopma, akma ve yorulma; parça analizinde çatlak, delaminasyon, sünme | Katı bir parçanın canlı dünyada parçalara ayrılması ve bunun kütleye, devreye, ısıya, aerodinamiğe ve grafiğe yansıması | `canli-kirilma`, `kirilma-sonuclari`, `canli-hasar` |
| 7. Klasik motor | Yukarıdaki tablo | Sıkışan hafif parça | `dr-sikisma` |
| 8. Etkileşim grafiği | Temas, eklem, ip, kablo, ısı, mıknatıs, sıvı, gaz, indüksiyon, ışık; büyüklüğü, operatörü, doğduğu ve bittiği an | – | `hf-cizge` |
| 9. Öğrenilmiş modeller | Arka planda; üst üste duranlar, sabit cisimler, sınırsız parça; emin olmadığında klasik çözüme dönüyor | İçbükey parçalar, sürtünme ısısı ve sıcaklığa bağlı sürtünme | `hf-baglanti`, `hf-duzeltme`, `hf-denetim` |
| 10. CPU ve GPU | Adaların, sıvının ve analizlerin çok çekirdekli çözümü; akışın, ışınların ve toplu deneyin GPU'su | Alt sistemlerin ayrı çekirdeklerde yürümesi, tek dünyanın FEM'i ve teması GPU'da, değişmeyen bölgenin atlanması | `per-alt`, `per-simd-2`, `tek-dunya-gpu` |
| 11. Akıcılık | Gerçek zaman oranı, gecikme kilidi, çözücü profili | %1 ve %0,1 en kötü kareler, kumanda ve yayınlama gecikmesi, çöp toplama duraklamaları; hepsi `--bench` ve CI'da sınırlı | `akicilik-olcum` |
| 12. Hassas render | Uyarlanan ağ, hata tahmini, kontrol noktasından devam, güvenilirlik denetimi | Çözücünün ve ağın kendiliğinden seçimi, kalan süre, yakınsamayan sonucun sonuçta yazması | `hf-render` |
| 13. Laboratuvar | On bir rastgele aile, elle hesaplanan cevaplar, bozulan dünyanın sadeleşmesi | Bütün mekanizmalar: saat, bilardo, rulman, dişli kutusu, pompa, su çarkı, çok eklemli robot | `lab-mekanizma` |
| 14. Olgunluk | – | Bu sürümün kendisi | – |

## Sıra

1. **Motor önce.** 0.15.x: eklemlerin açısal momentumu (`eklem-momentum`), sıkışan hafif parça (`dr-sikisma`), duran temastan ısı
   (`temas-isi`), öğrenilmiş modelin üçüncü sürümü.
2. **Görmek.** `bas-isik` ve `ai-katman`: bir mekanizmanın resmine bakan kişi ya da AI ne olduğunu ve ne taşıdığını anlamalı.
   Ardından `video-cikti`.
3. **Ölçmek.** `akicilik-olcum` ve `lab-mekanizma`: hızlandırmadan önce sayı, yeni özellikten önce kural.
4. **Kırılmak.** `canli-kirilma`, sonra sonuçları.
5. **Hızlanmak.** `per-alt`, `tek-dunya-gpu`.
6. `model-api-cad` ve `carpisma-denetim` aralara girer; ikisi de ötekileri beklemez.

## İlk iki işin tasarımı

**Başsız ışık (`bas-isik`).** Işın kamerası kalır, yanına yansıma ve ışık hesabı gelir: her yüzeyin rengi, pürüzlülüğü, metalliği ve
saydamlığı uygulamanın malzeme tablosundan (`Materials3D`) okunur; iki kopya tutulmaz, tablo çekirdeğe taşınır. Işık üç kaynaktan:
güneş (açısal çapı kadar yumuşak gölge), gökyüzü (yönü eşit dağılan birkaç ışınla, aynı ışınlar ortam örtülmesini verir) ve
sahnenin ışıkları. Cam ve su kırılma ve Fresnel ile. Gürültü tohumlu ve pikselin yerine bağlı: aynı dünya, tohum ve kamera aynı
resmi verir, bir çekirdekte de yirmi dörtte de. Eski düz resim `style: flat` ile kalır, çünkü eğitim verisi ve eski kayıtlar ona
bağlı. Ölçütler: düz bir levhanın parlaklığı cosθ yasasında, beyaz fırın testinde enerji artmaz, camın yansıttığı Fresnel'in
verdiği kadar; 1280 × 720 bir resim bu bilgisayarda 1 saniyenin altında.

**Fiziksel katmanlar (`ai-katman`).** `render.frame` `layers` listesi alır: `collision`, `contacts`, `forces`, `com`, `inertia`, `joints`.
Her katman hem resme çizilir hem sayısı verilir (nesne, nokta, yön, büyüklük, birim, ölçek), böylece ok okunmak zorunda kalınmaz.
Sayılar yeni bir hesap değildir: `contacts.list`, `hinge.list` ve `world.graph` ne diyorsa odur; test ikisini karşılaştırır.

**Olayın yakın planı (`video-olay`).** `analysis.video`'ya iki alan gelir: `closeups` ve `cameras`. Kayıt değişmez; karar, koşu bittikten
sonra kayıttan verilir, aynı kayıt hep aynı filmi verir.

1. *An.* Kaydın olaylarından: kırılan parça, kopan bağlantı ya da kablo, çarpma. Kırılma çarpmadan önce gelir; çarpmalar verdikleri
   enerjiyle (itki × bağıl hız / 2) sıralanır, en büyüğün ellide birinden küçüğü anılmaz. En çok üç an (istenirse başka sayı). Nerede
   olduğu olayın kendi noktasıdır. `analysis.moments` aynı listeyi verir.
2. *Kadraj.* Ana görünüşün yönünden, çarpan cismin üç katı ya da kırılan parçanın tamamı sığacak uzaklıktan. Nokta başka bir cismin
   arkasında kalıyorsa kamera çevresinde dolanıp ilk açık yönü alır. Geçiş yumuşaktır: hedef, yön ve uzaklık birlikte kayar.
3. *Hız.* Çarpan cisim kadrajı filmin 0,8 saniyesinde geçecek kadar yavaşlatılır; kaydın iki örneği arasına altıdan çok kare düşecek
   kadar yavaşlatılmaz (uydurulan hareket görülecek bir şey değildir). Köşedeki saatin yanında o anki hız yazar.
4. *Kameralar.* Her kamera aynı kayıttan kendi dosyasını yazar: verilen yer ya da `front`, `back`, `left`, `right`, `top`, `iso`.
   Kareleri aynı anlardadır, yan yana oynatılabilir.

Ölçüt: düşen bir bilyenin filminde en yavaş kareler vuruş anındadır ve bilye o karelerde kadrajın ortasındadır; hiç olay yoksa film
eskisiyle aynıdır.

**Canlı kırılma (`canli-kirilma`).** Kural tek: bir parçanın bir kesiti, taşıdığı yükü taşıyamıyorsa ve kopacak enerji varsa oradan
ayrılır. Mekanizmaya, örneğe ya da parça adına özel kural yoktur.

1. *Yük.* Parçaya binen her kuvvet bilinir (`Mechanics/BodyLoads.cs`: temaslar, eklemler, ipler, ağırlık; toplamı kütle × ivme).
   Bir kesitin bir yanındaki yüklerden o yanın ataleti (kütlesi × ivmesi, açısal ivme ve merkezkaç dahil) düşülünce kalan, kesitten
   geçen kuvvet ve momenttir. Katı cisim için bu, sonlu eleman çözmeden kesin dengedir.
2. *Kesit.* Parçanın geometrisi asal eksenleri boyunca on altışar yerden kesilir; her kesitin alanı, atalet momentleri, plastik
   modülü, burulma sabiti ve dış noktaları bir kez hesaplanıp saklanır. Delik ve boyun böylece kendiliğinden en zayıf yer olur.
3. *Dayanım.* Gevrek malzeme (uzaması %5'in altında) en büyük asal çekmesi çekme dayanımını geçince; sünek malzeme kesitin
   bütünü kopma gerilmesinde akınca (normal kuvvet ile moment doğrusal, kesme ve burulma karesel etkileşimle) kopar.
   Kesit, gövdenin ucuna kendi kalınlığının yarısından yakın duramaz (Saint-Venant): daha kısa bir güdük bükülüp ikiye ayrılmaz,
   ezilir. Ufalanma da böylece biter, kalınlığı kadar kısa kırığın kopacak kesiti yoktur.
4. *Enerji.* Çarpmanın parçaya verebileceği enerji kopmanınkinden azsa parça ayrılmaz: gevrekte K_Ic²/E × alan, sünekte kopma
   gerilmesi × uzama × akan hacim. Duran bir yükte enerjiyi yük verir; orada aşımın birkaç adım sürmesi yeter.
   Kıran vuruş, parça sağlammış gibi çözülmüştür: bilye camdan sekerdi. O yüzden adım, vuruşun ulaştığı bütün cisimler için geri
   alınır, kopma enerjisi vuranla parçanın yaklaşmasından düşülür ve vuruş bir sonraki adımda parçalara yeniden gelir.
5. *Ayrılma.* Ağ o düzlemden kesilir ve kapatılır. İki parçanın kütlesi, ataleti ve çarpışma şekli kendi ağından gelir; hızları
   v + ω × r olduğundan momentum ve açısal momentum aynen korunur; kopma enerjisi deftere temas kaybı olarak, ısısı parçaya yazılır.
   Eklemler, ipler, kablolar ve zaman çizelgesinin yükleri tuttukları yerin kaldığı parçaya geçer. Sabit bağlantının tuttuğu yer
   dayanağı değil (o, iki merkezin ortasında olabilir), iki parçanın birbirine değdiği yerdir. Parçalar yeniden kırılabilir.
6. *Görüntü.* Uygulama da ekransız motor da aynı iki ağı çizer.

Her adımda bütün parçalar için bu hesap yapılmaz: yüklerin toplamı, en ince kesitin dayanımına göre kaba bir sınırın altındaysa
(neredeyse her zaman) birkaç çarpmayla geçilir.

Ölçütler: ankastre kirişin kopma yükü b·h²·σ/(6L) (gevrek) ve b·h²·σ/(4L) (sünek) ile; düşen çubuğun kırılma yeri en büyük
momentin yerinde; enerjisi yetmeyen çarpma kırmaz; hiçbir dünya şablonu kendi kendine kırılmaz; momentum yuvarlama hatasında korunur.

**Darbede salınım (`kirilma-salinim`).** Darbenin tepe kuvveti parçaya duran yük gibi veriliyordu. 20 mm çelik bilye 4 mm cam şeridi
0,3 m/s'de (4,5 mm'den düşünce) kırıyordu; sonlu eleman çözümü o vuruşta camın dayanımının dörtte birini buluyor. Şerit 93 µs'de o
kadar eğilemez, esnediği için de daha az itilir.

1. *Parça dilimlenir.* Kesitlerin arasındaki dilimler katıdır, kütle ve ataletleri ağdan gelir; her kesit iki dilimi çekme, kesme,
   burulma ve eğilme yayıyla bağlar (yayın boyu kesitin payına düşen uzunluk). Yavaş bir yükte kesitten geçen, katı cismin
   dengesinin verdiğiyle aynıdır. Dilim sayısı darbe süresinin eğilme dalgasını onda birine bölecek kadardır.
2. *Öbürleri.* Parçaya bağlı her montaj kolu ve vuran cisim, kendi kütlesi ve ataletiyle tek katıdır; zemine kaynaklı olan yerinden
   oynamaz. Eklem kilitlediği yönlerde bağ, temas tek yönlü yaydır. Vuruşun hızı, yayı ve geri verdiği pay motorun kaydındandır
   (`WorldProbe.MetAt`), dayanakların ön yükü önceki adımdandır.
3. *Zaman.* Newmark, darbe süresinin yirmide biriyle; band matris bir kez çarpanlarına ayrılır, temas ve eklemler küçük bir sistemle
   sonradan eklenir. Darbe bitince parça en uzun salınımının yarısı kadar izlenir. Darbeden önceki yükün kesitlerdeki payı üstüne eklenir.
4. *Kopma.* Dayanımını ilk geçen kesit, geçtiği anda kopar. Temas sürüyorsa vuruş geri alınıp parçalara yeniden gelir; bittiyse
   vuran sekip gitmiştir, parça zamanı gelince kopar.
5. *Geçen darbe.* Vurulan parça değil, ona bağlı olan da kırılabilir: aynı denklemde darbe bu kez komşu katıya iner.

Her darbede çözülmez: motorun tepki kuvvetleriyle katı cisim dengesi, 1,8 katıyla bile (yarım sinüs darbede tek bir kipin en çok
aştığı pay 1,77) dayanımın altındaysa geçilir.

Ölçütler: yavaş yükte kesit yükleri katı dengesiyle aynı; kenara inen serbest çubukta ve tabanı birden duran ankastre çubukta kiriş
kuramı; cam şeridi kıran hız sonlu eleman çözümününkiyle; örnek dünyaların hiçbiri kendi kendine kırılmaz.

Sınırlar: art arda gelen iki darbenin salınımı toplanmaz, bağlı öbür parçalar esnemez.

**Canlı hasar (`canli-hasar`).** Kırılmanın bildiği kesit yükleri hasarı da ilerletir.

1. *Yorulma.* Her kesitin dış çizgisinin on altı yönündeki uç noktalarında eğilme (σ) ve burulma (√3·τ) bir düzlemde tek noktadır; geçmiş
   o düzlemin dört yönü boyunca yağmur akışıyla sayılır. Yük türünü koruyorsa genlik von Mises'inkidir, duran bir burulma dönerken
   eğilen milin ömründen bir şey almaz (Sines). Ortalama çekme Goodman'la, akmanın bıraktığından çok olmadan sayılır. Miner toplamı bire
   varınca kesit kopar. Malzemenin sürekli dayanımına (çelik dışında 10⁹ çevrimlik gerilmeye) hiç varmamış parça hiç sayılmaz.
2. *Sıcaklık.* Kesitin dayanımı parçanın o anki sıcaklığındaki dayanımıdır.
3. *Kalıcı bükülme.* Sünek parçanın akan kesiti bir mafsaldır: parça orada iki cisme ayrılır, aralarındaki metal aktığı momenti taşır, fazlasını
   değil (`Mechanics/BendLaw.cs`). Parça boyunca moment, akmanın başladığı andaki gibi azaldığından bükülmenin tamamı (∫κ_p dx) yalnız mafsalın
   momentine bağlıdır; kesitin yasası iki doğrulu gerilme eğrisinden gelir. Geri bükülmede yasa iki kat büyütülüp dönüş noktasından başlar
   (Masing), iç içe bükmeler sırayla kapanır. Duran yükün o ana kadar yaptığı eğilme saniyenin ellide birinde alınır, vuruş ise geri alınıp
   akan mafsala yeniden gelir. Bir vuruş tek mafsal açar, zincirin ilk akan bulduğu kesitte ve parçanın uzun yönünde: katı dengesi vuruşun tepe
   itkisini her parçada ayrı ayrı sayıyor, 3,9 kg'lık rulo şeridi altı yerden bükerek getirdiğinin iki katı enerji yutuyordu. Duran yük adımla değil
   süreyle (2,5 ms) ölçülür. Çözücüde mafsal akarken bilinen bir momenttir ve dönen yanı durduracağından çok olamaz, durunca zincirle
   birlikte çözülen bir kilittir (`Mechanics/PhysicsScene.Yielding.cs`): sürtünme satırı, birkaç gramlık kök parçası yüzünden momentin yarısını
   taşıyabiliyordu. Duran bir şeye tutturulmuş kök, mafsalın yükünü kendi bağlantısına geçirir. Çizimde akan boy, yasanın verdiği eğrilikle kıvrılır.
4. *Dönüş.* Çevre hızı 30 m/s'yi geçen cisim, ona değen olmasa da bakılır; merkezkaç kesit yükünde zaten vardır.

**Parçaların gerilmesi (`parca-gerilme`).** Render'ın gerilmesi parça bütünken çözülüyor, kırılınca duruyordu. Kayıt artık her parçanın yükünü kendi
gövdesinde toplar. Kopan parça kendi yüzeyinde çözülür. Bükülmenin hâlâ bir arada tuttuğu parçalar tek katıdır: yüzeyleri akan boyda dilimlenip eğik
hâline kıvrılır, mafsalın momenti iç kuvvettir, dış yükler o hâle taşınır, kalanı atalet dengesi kapatır (`Analysis/PieceStress.cs`). Çözülen her nokta
düz parçadaki yerine geri eşlenip saklanır; oynatırken her anın kendi eğikliğine konur.

Ölçütler: çevrim sayısı S–N doğrusuyla (tam değişken ve ortalamalı), sürekli dayanımın altındaki çelik hiç yıpranmaz, dağılma hızı
ρω²R²/2 ile; kalan eğilme katmanların tek tek toplamıyla, vuruşta enerji defteriyle, ileri geri bükülen tel birim şekil ömrüyle; örnek dünyaların hiçbiri kendi
kendine kırılmaz ya da eğilmez.

Bilinen sınırlar: yük kalkınca geri yaylanma görünmez, yalnız çekme ve basma akıtmaz, çarpışmada eğik parça iki düz parçadır, çentikteki gerilme artışı ve vuruşun içindeki salınım yorulmaya girmez, kesitler yalnız asal eksenlere diktir (eğik
kopma yüzeyi yaklaşıktır), keskin köşedeki gerilme yığılması nominal kesitte görünmez.
