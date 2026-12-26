# Genel fizik motoru: klasik çözücüler ve öğrenilmiş modeller

8 Aralık 2026. Kaynaklar: klasik çözücülerle öğrenilmiş modellerin birlikte çalıştığı genel fizik motoru mimarisi (şartname) ve 0.14.1'in dış test
raporu (11 test turu, Linux başsız paketiyle). Koddan önceki tasarım; 0.15 aşamasının hedefi.

Sahibi: Ana oturum. Çekirdek: `CoreSim/src/RobotTwin.CoreSim/` (Mechanics, Sandbox, Analog, Analysis, Automation).
Öğrenilmiş modellerin çalışma zamanı ayrı bir derleme, `RobotTwin.CoreSim.Learned` (yeni). Veri üretimi ve eğitim hattı
bu deponun dışındadır; depoya yalnız modelleri çalıştıran kod ve model kartının biçimi girer.
Alanlar arası bağlaşımın ayrıntısı (güç portları, kendiliğinden kurulan bağlayıcılar, karar katmanı, hızlı kipte ara hesaplar): [hibrit-baglasim.md](hibrit-baglasim.md).

## Amaç

Her mekanizma için ayrı davranış kodu yazılan bir simülasyon değil, mekanizmaların davranışını temel fiziksel kurallardan
çıkaran genel bir fizik motoru. Motor mekanizmanın adını ya da amacını bilmez; geometriyi, malzemeleri, fiziksel
özellikleri, alanları ve etkileşimleri hesaplar, davranış bunlardan çıkar: çizilen iki dişli gerçek diş temasıyla döner,
makaradan geçen ip kuvvet aktarır, mıknatıslar kutuplarına göre çeker ya da iter, ayrı bobinler birbirinde indüksiyon
doğurur, su çarkı akışla, piston gaz basıncıyla döner, kanat aerodinamik kuvvet, mercek kırılma verir. Hazır analitik
modeller hız için kalır ama fiziksel etkileşimin yerine zorunlu olarak kullanılmaz.

Öğrenilmiş modeller ayrı bir kip, asistan ya da ayar değildir; motorun hesaplama mimarisinin bir parçasıdır. Normal kullanıcı onları
açmaz, model seçmez, ayarlamaz, hangi hesabın sinir ağıyla yapıldığını bilmek zorunda değildir; internet ya da dış hizmet
gerekmez. Simülasyon ve render bugünkü gibi başlatılır. Uzman kullanıcı ve API ise hangi sonucun hangi yöntemle
(matematik, interpolasyon, öğrenilmiş model, klasik çözücü) üretildiğini, kullanılan operatörleri, çözücü bağlantılarını,
belirsizliği ve performans profilini teşhis çıktılarından sorgulayabilir: kullanıcı deneyiminde görünmez, teknik doğrulamada
şeffaf.

## Bugünkü motor ve değişen

Dünya fiziği tek bir sınıfta, her alt sistemin kendi adım yöntemiyle (anahtarlar, makineler, kanatlar, gaz, sabit kuvvet,
mıknatıs, indüksiyon, valf, pompa, sıvı, su, esnek gövde, menteşe…) ve bunları elle yazılmış sabit bir sırayla çağıran
bir adımla çalışıyor. Nesneler metin anahtarlı parametreler taşıyor, her alt sistem kendi listesini tutuyor: aynı bakır
parça her alt sistemde ayrı bir kayıt. Bağlaşımlar elle yazılmış: iki alt sistem ancak biri ötekini adıyla çağırıyorsa
etkileşiyor; mekanizmaya özel kod buradan doğuyor.

Motor baştan yazılmaz. Klasik çözücüler (rijit cisim ve temas, MNA devre, ısı ağı, FEM, CFD, sıvı, toprak, ip ve kumaş,
manyetik ve indüksiyon) kalır ve operatör kütüphanesi olur. Değişen, çözücülerin etrafındaki iskelettir: ortak fiziksel
nesne, operatör olarak tanımlanan çözücüler, elle yazılmış sıranın yerine etkileşim grafiği ve derleyicinin kurduğu
çalışma planı, ve öğrenilmiş modellerin bu iskeletteki belirli yerlere takılması. Her adım arkadan uyumludur: önce davranış aynen
korunarak yapı değişir (altın izler ve bugünkü testler değişmeden geçer), sonra genelleştirilir.

## Adımlar

1. **Kritik hatalar.** Dış raporun doğrulanan hataları (aşağıdaki tablo).
2. **Genel geometrik temas ve etkileşimler.** İçbükey parçaların çarpışma geometrisi (diş boşlukları kapanmaz,
   hassasiyet ayarlanabilir), ipin makaraya sarılması ve kayması, mıknatıslar arası kutuplu kuvvet ve tork, bobinler arası
   karşılıklı endüktansın geometriden hesabı. Dişli, makara, mıknatıs ve bobin burada özel kodsuz çalışmaya başlar.
3. **Ortak fiziksel nesne ve alan.** Her nesne için tek kayıt: kimlik, görsel ve fiziksel geometri, tek malzeme (mekanik,
   elektrik, ısı, manyetik, optik özellikleriyle) ve tek durum (konum, hız, sıcaklık, akım, mıknatıslanma, şekil
   değişimi). Alt sistemler bu kaydı okur ve yazar, kendi kopyalarını tutmaz; birbirlerine etkileri bu ortak dünyadan
   geçer. Geçiş kademeli: önce sıcaklık ve malzeme.
4. **Operatör kütüphanesi.** Her alt sistem adımı kendini tanımlayan bir operatör olur: okuduğu ve yazdığı durum, uygulandığı
   nesneler, birimleri, koruduğu büyüklükler, geçerlilik aralığı, zaman ölçeği, maliyeti. İlk geçişte fizik değişmez.
   Hedef kütüphane: Newton–Euler, temas ve sürtünme kısıtları, Maxwell, Kirchhoff, Faraday ve Lenz, Fourier, Navier–Stokes,
   termodinamik, elastisite, malzeme bağıntıları, optik ve dalga, kütle–momentum–enerji korunumu.
5. **Dinamik etkileşim grafiği.** Düğümler nesneler, geometrik bölgeler, ağ düğümleri, malzemeler ve alanlar; kenarlar
   temas, kuvvet ve tork aktarımı, elektriksel iletim, elektromanyetik etkileşim, ısı aktarımı, akışkan basıncı, elastik
   şekil değiştirme, optik etkileşim, enerji aktarımı ve kısıtlar. Operatörlerin uygulanma koşullarından ve geometri
   sorgularından kurulur, geometri, konum, malzeme ya da durum değişince güncellenir. Kesin olarak hesaplanabilen ilişkiler
   matematikle kurulur; gereksiz sinir ağı hesabı yapılmaz.
6. **Matematiksel fizik derleyicisi.** Grafikten çalışma planı: denklem sistemi, birim ve boyut denetimi, eksik ya da
   çelişkili denklemler, başlangıç ve sınır koşullarının doğrulanması, bağımlılık ve hesap sırası, art arda ya da yinelemeli
   bağlaşım, her operatörün kendi adım aralığı, gerekli matrisler, uygun çözücülerin bağlanması, yakınsama ölçütleri.
   Bugünkü elle yazılmış sıranın yerini alır. Alanlar arası zincirler (akım → Joule ısısı → sıcaklık → genleşme → gerilme;
   sıcaklık → direnç → akım; alan → kuvvet → hareket → alan; basınç → şekil değiştirme → geometri → akış; sürtünme → ısı →
   malzeme özelliği → sürtünme; ışık → sensör → devre; gaz basıncı → hareket → hacim → basınç ve sıcaklık) operatörler
   birbirine bağlanabildiği için kendiliğinden kurulur. Öğrenilmiş modeller geçerli operatörlerden yeni bağlantılar önerebilir,
   doğrulanmamış fizik yasası üretemez. Hassas render da derleyiciden geçer.
7. **Ara durum modeli.** Simülasyonun yayımladığı iki durumun arası bugün kare saatiyle çiziliyor. Basit harekette
   doğrusal ya da Hermite interpolasyonu yeterliyse model kullanılmaz; kumaş, kablo, esnek gövde, akış, titreşim, sıcaklık
   ve gerilme dağılımı gibi doğrusal olmayan değişimlerde öğrenilmiş model tamamlar. Yalnız görüntü içindir: motorun sonraki
   hesaplarını besleyen öngörülerden ayrıdır ve ölçümleri değiştirmez; henüz hesaplanmamış bir duruma doğru belirsizliği
   hesaba katar; çarpışma, kırılma ve ani hareket değişiminde klasik sonuç önceliklidir.
8. **Öğrenilmiş düzeltme katmanı.** Düşük maliyetli çözümün (kaba akış alanı, kaba FEM, sıvı parçacıkları, büyük adım)
   yüksek hassasiyetli klasik sonuçla farkını öğrenen küçük modeller; klasik sonuçlarla beslenir ve klasik çözümün
   yerine geçmez, onu tamamlar ve hızlandırır.
9. **Hata denetimi ve klasiğe dönüş.** Enerji defteri, model sınırı denetimi, denklem kalıntısı, korunumlar (kütle,
   momentum, açısal momentum, elektriksel yük, enerji), etki-tepki, kısıtlar, temas koşulları, birim tutarlılığı ve sınır
   koşulları bağımsız bir denetim katmanı olur. Her öğrenilmiş çıktı buradan geçer; geçmezse klasik çözücü çalışır,
   gerekirse son doğrulanmış duruma dönülüp yeniden hesaplanır. Belirsizlik ve hata denetimi modelin kendi değerlendirmesine
   bırakılmaz.
10. **Bağlantı modeli.** Hangi koşulda hangi operatörün ve bağlaşımın gerektiğini öğrenen model: büyük dünyalarda grafiği
    hızlandırır, hesap açısından önemsiz bağlaşımları ayıklar. Etiketleri bağlaşımı kapatıp sonucun değişip değişmediğine
    bakarak çıkarılır.
11. **Hassas render'da çözücülerin dinamik bağlanması.** Derleyici, operatör seçimi ve bağlantı modeliyle render'ın
    matematiği kurulur: etkin fenomenler, operatörler, alanlar arası bağlantılar, sınır koşulları, çözücüler ve
    bağımlılıkları, hesap sırası, yinelemeli ya da eş zamanlı çözüm, ağ yoğunluğu, sayısal sorun çıkabilecek bölgeler.
    Hesabı klasik çözücüler yapar; hızlı simülasyonun durumları ilk tahmin olur, gerekirse başlangıçtan yeniden hesaplanır.
12. **Bağımsız doğrulama.** Kıyas kataloğu, rastgele fizik laboratuvarı, bağımsız motorlar, analitik çözümler, ölçümler.
13. **Yeni alanlar.** Başarı sağlandıkça elektromanyetik, yapı, akış, optik.

## Adım 3: ortak fiziksel nesne (ilk dilimler)

Bugün bir parçanın durumu alt sistemlere dağılmış durumda. Sıcaklığı ısı ağının düğümünde duruyor. Pilin ve motorun devre
tarafındaki ısıl durumu bu düğümden her ısı adımında kopyalanıyor. Rulman ömrü, faz değişimi ve sensörler kendi sıcaklık
alanlarını tutuyor. Malzemesi de birkaç tabloda ayrı ayrı okunuyor: sürtünme, ısı, yapı, iletkenlik. Kopyalar elle tutarlı
tutuluyor; biri unutulunca etki sessizce kayboluyor.

- **Tek kayıt.** Her dünya nesnesi için bir `PhysicalObject`: kimliği, gövdesi (fiziksel geometri), tek malzemesi ve
  durumu. Alt sistemler kayda bakar, kendi kopyalarını tutmaz.
- **Her durum alanının bir sahibi var.** Sıcaklığı ısı ağı yazar; öbürleri okur. Konumu ve hızı katı çözücü, akımı devre
  yazar. Bir alanı iki operatör yazmaz; adım 4'te bu, operatörlerin okuma ve yazma listelerinden denetlenir.
- **Kopya yerine bağ.** Devre tarafındaki bir cihaz (pil, motor sargısı, ısınan direnç) sıcaklığını kaydın kendisinden
  okur. Kaydın değeri yalnız ısı adımında değiştiği için okunan değer bugünkü kopyayla aynıdır; davranış değişmez.
- **Malzeme tek kayıt.** Nesnenin malzeme adı, yapı malzemesi (esneklik, akma, ısıl özellikler) ve öbür tablolar aynı
  kayıttan okunur. Proje malzemeleri bu kaydın içine girer.
- **Sıra.** (1) Kayıt ve sıcaklık: pilin ve motorun kopyaları bağa döner. (2) Öbür sıcaklık kopyaları: ısınan cihazlar,
  rulman, faz, sensörler. (3) Malzeme. (4) Akım, mıknatıslanma ve şekil değişimi. Her dilimde altın izler ve bugünkü
  testler aynen geçer.
- **Bağlaşımla ilişkisi.** [Bağlaşım tasarımındaki](hibrit-baglasim.md) güç ve özellik portları bu kaydın alanlarını okur ve
  yazar. Örneğin ısıl genleşme bağlayıcısı sıcaklığı kayıttan okur ve geometriyi kayda yazar.
- **Durum.** Dört dilim de girdi. Kayıt (`PhysicalObject`, `WorldPhysics.ObjectOf`) kimliği, gövdeyi, tek malzemeyi
  (`ObjectMaterial`: temas yüzeyi, yapı ve ısı malzemesi, iletkenlik, kayıp çarpanı) ve durumu tutuyor. Sıcaklık ve faz ısı
  ağından, şekil değişimi esnek çözücüden, mıknatıslanma mıknatıstan ya da sargıdan, akım devre cihazlarından okunuyor.
  Kopya sayılmayanlar: Peltier yüzleri, bağsız motor kasası, rulman ve sensörler, alan tellerinin ve servonun adım başı
  akımı (hepsi adım girdisi ya da kendi durumu). Malzemeyi tek kayda toplarken bir tutarsızlık çıktı: MDF bir parça ahşap
  gibi, MDF zemin MDF gibi temas ediyordu; düzeltildi.

## Adım 4: operatör kütüphanesi

Bugün `WorldPhysics.Advance` her adımda kırk kadar alt adımı elle yazılmış bir sırayla çağırıyor. Hangisinin neyi okuyup
yazdığı yalnız kodun içinde yazılı. Enerji defteri her aşamanın kuvvetlerini adıyla kaydediyor; zaman ölçümü ise yalnız
kaba gruplar halinde (sürücüler, hava, esnek gövdeler, sıvılar, gövdeler, kablolar, ısı).

- **Operatör tanımı.** Her alt adım bir `PhysicsOperator` tanımı taşır: kimliği ve adı (defterdeki aşama adıyla aynı),
  okuduğu ve yazdığı durum alanları (ortak kayıttaki konum ve hız, sıcaklık, faz, şekil değişimi, mıknatıslanma, akım ve
  gerilim, basınç ve hacim), katkıları (kuvvet ve ısı akısı gibi birden çok operatörün topladığı büyüklükler), portları
  ([bağlaşım tasarımındaki](hibrit-baglasim.md) efor–akış çiftleri ve özellik portları), uygulandığı nesneler (kayıt
  üzerinde bir koşul), koruduğu büyüklükler (enerji, momentum, kütle, yük) ve defter hesabı, geçerlilik aralığı (model
  sınırı denetimlerine bağ), zaman ölçeği (dünya adımı, alt adım ya da her n adımda bir) ve maliyeti.
- **Katalog `Advance`'in kendisi.** `WorldPhysics.Operators` bugünkü sırayı tutar. `Advance` her çağrıdan sonra o
  operatörün işaretini koyar. Maliyet böylece operatör başına ölçülür (adım süresi ve ayrılan bellek), çalışan sıranın
  katalogla aynı olduğu da bir testle denetlenir. Fizik değişmez, altın izler aynen geçer.
- **Sahiplik denetimi.** Bir durum alanını tek operatör yazar; katkılar toplanır. Denetim katalogdaki okuma ve yazma
  listelerinden yapılır. Bugün iki yazanı olan bir alan çıkarsa adıyla listelenir ve derleyiciye (adım 6) kalır.
- **Portlar ve defter.** Güç taşıyan her operatör portunu tanımlar. Defterdeki aşamalar operatör kimliğine eşlenir ve
  operatör başına güç defterden okunur (bağlaşım tasarımında adım 4'ün ölçütü).
- **Görünürlük.** Operatörler kullanıcı arayüzünde görünmez. API salt okunur bir sorgu verir: hangi operatörler, hangi
  nesnelere uygulanıyor, ne kadar sürüyor.
- **Sıra.** (1) Tanım türü, katalog, `Advance`'teki işaretler, operatör başına ölçülen maliyet, sıra testi. (2) Okuma,
  yazma ve katkı listeleri, portlar, sahiplik testi. (3) Defter eşlemesi, operatör başına güç, API sorgusu. Her dilimde
  altın izler ve bugünkü testler aynen geçer.
- **Durum.** Üç dilim de girdi. Katalog 47 operatör (`PhysicsOperator`, `WorldPhysics.Operators`); her birinin
  maliyeti ölçülüyor (`CostOf`), alanları ve portları tanımlı, defter yerleri ona bağlı (`LedgerOf`, `EnergyOf`); API'de
  `sim.operators`. Bugün iki yazanı olan alanlar adlarıyla listelendi (`SharedWrites`): konum ve hız (durum denetimi ve
  fırlatma), sürücü, şekil değişimi, aşınma ve çözücü ayarı (her biri kendi eklemleri, parçaları ya da ayarı). Üç defter
  yeri birden çok operatörün ortak yeri (`SharedSites`). Tek-yazan denetimi bir hata buldu: hızlı kip kapanınca açıldığı
  andaki alt adımı geri yazıyordu; düzeltildi. İlk ölçümde iki operatör arasındaki defter işi (her aşamanın kuvvetlerinin
  adıyla alınması) sonraki operatörün süresine yazılıyordu; adım 6'nın ikinci diliminde defterin kendi süresi oldu.

## Adım 5: dinamik etkileşim grafiği

Bugün kimin kiminle etkileştiği alt sistemlerin kendi listelerinde duruyor: temaslar sahnede, eklemler ve ipler
çözücüde, ısı yolları ısı ağında, mıknatıs çiftleri ve bobin bağları kendi adımlarında. API'nin `world.graph`'ı
bunlardan yalnız eklemleri, kabloları ve anlık temasları her sorguda yeniden topluyor.

- **Düğümler.** Ortak kayıtlar (`PhysicalObject`) ve dünyanın kendisi (zemin, oda havası). Bölgeler, ağ düğümleri ve
  alanlar sonraki dilimlerde düğüm olur.
- **Kenarlar operatörlerden.** Her operatör nerede uygulandığını kendi verir: iki uç, kenarın türü (temas, eklem, ip,
  kablo, elektrik, ısı, mıknatıs, indüksiyon, sıvı, gaz, ışık), onu kuran operatör ve bir ölçüsü (temas kuvveti, ısıl
  iletkenlik, mıknatıs kuvveti, karşılıklı endüktans). Koşullar kesin kurallardır: temas sahnenin temas listesinden,
  ısı yolu ısı ağından, mıknatıs çifti erişim mesafesinden. Sinir ağı yok.
- **Güncelleme.** Grafik her adımın sonunda operatörlerin kendi durumlarından güncellenir. Bir kenar kurulunca ve
  kalkınca bu değişim olarak kaydedilir (yeni temas, kopan ip, erişime giren mıknatıs). Derleyici (adım 6) bu
  değişimlerden hangi operatörün nerede çalışacağını seçer.
- **Kullanım.** `WorldPhysics.Graph` motorun içinden okunur. API'nin `world.graph`'ı aynı grafiği verir; bugünkü
  `joint`, `cable` ve `contact` kenarları aynı adlarla kalır, öbürleri eklenir. Kullanıcı arayüzünde görünmez.
- **Sıra.** (1) Grafik türü; temas, eklem, ip, kablo, ısı yolu, mıknatıs ve bobin kenarları; her biri sahibinin
  durumuyla aynı (test). (2) Adım sonu güncelleme ve kurulma/kalkma değişimleri. (3) Sıvı, gaz, ışık ve elektrik
  kenarları; bölge ve alan düğümleri. Fizik değişmez, altın izler aynen geçer.
- **Bölge ve alan düğümleri.** Ayrı düğüm açılmadı: bir alan, onu tutan nesnenin durumudur. Sıvı kendi nesnesi, kapalı
  gaz kabı, pervanenin hava akımı pervanesi, odanın havası `world`; bir parçanın sıcaklık hücreleri parçanın kendisi.
  Kenar o nesneden çıkar ve alanın oradaki değerini taşır (W/K, m/s, N). Kart içi devre düğümleri kartın kaydında kalır.
- **Tamlık ölçütü: nedensellik.** Hazır bir dünyada bir parça itilir (3 cm/s) ya da ısıtılır (40 K); bir saniye içinde
  1 µm'den ya da 10⁻⁴ K'den çok değişen her şey, grafiğin kenarlarıyla ona bağlı olmalıdır
  (`InteractionCausalityTests`). Ölçüt ilk koşusunda eksik kenarları kendisi gösterdi: ışınımla ısı alışverişi (fabrika
  hücresinde 42, sarkaç dünyasında 27 bağsız etki), ıslak parçanın sıvısıyla ısı alışverişi, dişli ve kayışlar, makaradan
  geçen ip, pervane ve jet havası. Eklendikten sonra 46 hazır dünyada bağsız etki kalmadı.
- **Durum.** Bitti: 13 kenar türü, her birinin ölçüsü kuramla sınanıyor (`InteractionGraphTests`, `InteractionEdgeTests`).

## Adım 6: fizik derleyicisi

Bugün adımın sırası `Advance`'te elle yazılı ve her operatör her adımda çağrılıyor, işi olmasa da. Bir operatörün neyi
okuyup yazdığı, nerede uygulandığı ve ne kadar sürdüğü artık biliniyor (adım 4 ve 5). Derleyici bunlardan adımın planını
kurar.

- **Bağımlılık sırası.** Bir alanı okuyan operatör, aynı adımda onu yazandan sonra gelir. Bilerek bir önceki adımın
  değerini okuyan bağlar (kablonun çekişi, kumaşın itişi bir sonraki adımda uygulanır) "gecikmeli" diye adıyla
  işaretlenir. Derleyici okuma ve yazma listelerinden sırayı çıkarır. Bugünkü elle yazılmış sıranın bu kurallara uyan
  geçerli bir sıra olduğu testle denetlenir.
- **Bağlaşım yolu.** İki operatör birbirinin yazdığını okuyorsa döngü vardır: akım → kayıp → sıcaklık → direnç → akım,
  sürücü → mil hızı → yük → devre. Derleyici her döngüyü bulur ve nasıl çözüldüğünü raporlar: art arda (bir adım
  gecikmeyle) ya da yinelemeli. Bugün hepsi art arda; güçlü bağlaşımda yineleme sonraki dilimlerde.
- **Eksik ve çelişkili bağlaşım.** Okunan ama kimsenin vermediği alan ya da adı konmamış ikinci yazan bir derleme
  hatasıdır. Birimler alanlardan ve portlardan gelir; portlar arasında birim uyuşmazlığı raporlanır.
- **İşi olmayanı atlamak.** Her operatör uygulandığı bir şey olup olmadığını söyler (gaz kabı, rulman, sıvı, mıknatıs
  yoksa atlanır). Atlanan operatör zaten bir şey
  yapmayacağı için sonuç aynıdır.
- **Plan `Advance`'in yerini alır.** Plan, sırası ve her operatörün adım aralığıyla `Advance`'te koşar. İlk geçişte
  sıra bugünküyle aynıdır, altın izler ve benchmark dünyaları aynen geçer. Operatör başına farklı adım aralığı
  (ısı her n adımda bir gibi) davranışı değiştirir; doğruluğu ölçülerek ayrı dilimde girer.
- **Görünürlük.** API'de `sim.plan`: sıra, döngüler ve çözülüşleri, atlananlar, uyarılar. Kullanıcı arayüzünde görünmez.
- **Durum.** (1), (2) ve (3) girdi; ek dilimde defter, son alımdan beri hiçbir şey kıpırdamadıysa aşamanın kuvvetlerini
  almıyor (iki bloklu dünyada adım başına 3 alım, 20 yerine). (4) karma hesap yöneticisine (adım 9) geçiyor: operatörlerin
  kendi aralıkları bugün içlerinde (ısı `ThermalStep`, geçerlilik kendi aralığı, ölçüm 5 adımda bir); güçlü döngülerde
  yineleme öğrenilmiş operatörlerle birlikte, ölçülerek girer. Bugün her döngü bir adım gecikmeyle art arda; benchmark
  dünyaları kuramdan %0,5 içinde. `Advance` artık elle yazılmış çağrı dizisi değil: planın sırasıyla dönen tek bir
  döngü, her operatörün işi ve ardından gelen defter ve zaman işi bir tabloda (`WorldPhysics.Run.cs`). Plan döngüleri kendiliğinden buluyor (devre ile ısı, esneme ile ısı, eyleyici ile
  gövdeler); port denetimi indüksiyonun girdap ısısında eksik ısıl portu buldu. Atlama 24 operatörde, her birinin koşulu
  kendi adımının boşluğu. Ölçüm düzeltildi: iki operatör arasındaki defter işi artık defterin süresi. İki blokluk bir
  dünyada defter adım başına 17 µs (adımın %11'i), atlanan 24 operatörün payı 2,7 µs; kazanç asıl defterde aranmalı.
- **Sıra.** (1) Bağımlılık çizgesi, döngüler, eksik ve çelişkili bağlaşım raporu, bugünkü sıranın geçerliliği,
  `sim.plan`. (2) İşi olmayan operatörü atlamak, ölçülen kazanç. (3) `Advance` planı koşar. (4) Operatör başına adım
  aralığı ve güçlü bağlaşımda yineleme. Her dilimde altın izler ve benchmark dünyaları yeşil kalır.

## Adım 9: hata denetimi ve klasik ikize dönüş

Her öğrenilmiş operatörün aynı fiziği hesaplayan klasik bir ikizi vardır. Modelin çıktısı ikizin yerine ancak denetimden
geçerse kullanılır; geçmezse cevabı ikiz verir ve neden kaydedilir.

- **Kapsam.** Model yalnız eğitildiği aralıkta sorulur (şekil, malzeme, parça sayısı, hız ve itiş aralığı). Dışındaki
  girdi doğrudan ikize gider.
- **İkizle uyum.** İkiz ucuzsa model onunla sürekli karşılaştırılır. Son pencerede uyum kartındaki doğrulamanın belirgin
  altına düşerse model o dünyada bırakılır, bir olay yazılır ve ikiz tek başına kalır.
- **Fiziksel denetim.** Durumu değiştiren öğrenilmiş operatörlerde çıktı korunum ve geçerlilikten geçer: enerji
  defterinde açıklanamayan fark, momentum, iç içe geçme, sayı olmayan değer. Geçmeyen adım ikizle yeniden hesaplanır.
- **Görünürlük.** Kullanıcı görmez. API hangi cevabın hangi yöntemle verildiğini ve dönüşlerin nedenini gösterir.
- **Sıra.** (1) Bağlantı modeli: kapsam, ikizle uyum penceresi, bırakma ve olay. (2) Durumu değiştiren ilk öğrenilmiş
  operatörle birlikte fiziksel denetimler. (3) Dönüşlerin sayımı ve nedenleri `sim.plan`'da.
- **Durum.** (1) girdi: son 40 çiftte temas kesinliği ya da duyarlılığı 0,7'nin altına inen model bırakılıyor
  (`LinkSetAside`, `learned_model_set_aside` olayı); `world.couplings` o andan sonra klasik cevabı veriyor. Kapsam da girdi: kartın
  `kapsam`ı dışındaki dünya (başka bir parçanın ya da sabit cismin üstündeki parça, sabit cisim, eklem ya da ip, eğitimde
  görülmemiş şekil, malzeme, boyut, sıcaklık, hız, dönüş, itiş, parça sayısı ya da yayılma) bütünüyle ikize gidiyor,
  nedenleriyle. (3) girdi: `sim.plan`'ın `learned` alanı her denetimde cevabı kimin verdiğini sayıyor (model ya da ikiz ve
  nedeni). (2) durumu değiştiren ilk öğrenilmiş operatörü bekliyor: düzeltme modeli ölçülmüş fayda vermediği için motorda
  değil.

## Bağlantı modelinin kazancı: ölçüldü (10 Aralık 2026)

Karar katmanında (hibrit-baglasim.md) model, iki parça arasında etkin olmadığından emin olduğu bağlayıcıyı seyrekleştirir ya
da atlar; temas algılaması hiçbir zaman modelin sözüyle atlanmaz. Önce payı ölçüldü: 1 ms adımla 3 s, `sim.operators`.

| Dünya | ms / benzetim s | `thermal` | `links` (modelin gölge denetimi) | `bodies` |
|---|---|---|---|---|
| zeminde 5 blok | 47,1 | %3,0 | %41 → %33 (çıkarım hızlandı) | %27 |
| 3 katlı yığın | 35,5 | %4,2 | %31 → %24 | %31 |
| sabit platform | 45,1 | %7,0 | %35 → %26 | %28 |
| sıcak blok | 28,8 | %4,3 | %24 → %19 | %34 |
| MotorWheel, Containers, SensorRover | 37–223 | %1–13 | kapsam dışı (%0) | %53–90 |

- **Karar.** Modelin kapatabileceği en büyük bağlayıcı (`thermal`: ısı yolları, iletim) kapsamındaki dünyalarda adımın
  %3–7,5'i; sürtünme ısısı ve μ(T) temas çözücüsünün içinde, maliyeti ölçülemeyecek kadar küçük. Model bedava olsa bile
  kazanç en çok %7,5; denetimi ise %19–41 alıyordu. Bağlayıcı seyreltme açılmadı: model gölgede kalıyor.
- **Asıl kazanç gölge denetiminde.** Denetim her yarım saniye aynı soruyu soruyordu (cevabı 2,5–6 ms). Artık yalnız dünyanın
  etkileşimleri değişince (temas kuruldu ya da koptu; en çok yarım saniyede bir), değişmezse 5 saniyede bir: `links` %0,0;
  adım zeminde 47,1 → 29,7 ms/s (−%37), yığında 35,5 → 25,5 (−%28), platformda 45,1 → 34,4 (−%24), sıcak blokta
  28,8 → 25,9 (−%10). Klasik ikizle aynı hız; cevaplar aynı (sınav 0,994). Çıkarım da hızlandı (ilk katmanın düğüm payı
  düğüm başına bir kez, vektör döngüsü).
- **Sıradaki.** Kazanç, modelin adımı değiştiren ilk işinde aranır (adım 7–8: düzeltme ya da ara durum); bağlantı modeli
  bugünkü hâliyle kapsam, denetim ve görünürlük işini görüyor.

## Bağlantı modeli, sınırsız dünya: komşuluklar ve pencereler (14 Aralık 2026)

Modelin eğitimi en çok altı parçalık düzeneklerdi; dünya bundan büyükse eskiden bütünüyle ikize kalıyordu. Artık dünya
komşuluklara bölünüyor (`WorldPhysics.AdviseWorld`), parça sayısının sınırı yok:

- **Komşu.** İki parça, merkezlerini birleştiren doğru boyunca gerçek şekilleriyle 20 mm'den yakınsa, ya da modelin 4
  saniyelik ufkunda hızlarıyla ve altlarındaki yüzeyin sürtünmesini aşan itiş ve ağırlık payıyla birbirine ulaşabiliyorsa
  komşudur (yuvarlanan parçayı sürtünme durdurmaz; parça başına en çok 0,6 m). Eğitim verisinde değen parça çiftlerinin
  %98'i, zemin ve sabit cisim temaslarının %99'u bu kuralla komşu. Komşular zemin planında bir ızgarayla bulunur.
- **Pencere.** Eğitimdeki boyu aşmayan komşu grubu tek penceredir. Aşan grupta her parçanın çevresinde bir pencere açılır
  (parça ve en yakın komşuları); bir çiftin cevabı, iki ucunun çevresindeki pencerelerin ortalamasıdır. Listelenmeyen çift
  komşu değildir.
- **Kapsam pencere başına.** Eklem, ip, görülmemiş malzeme ya da boyut yalnız kendi komşuluğunu ikize bırakır (`declined`,
  nedenleriyle); dünyanın geri kalanı yanıtlanır.
- **Gölge denetimi.** Her denetim en çok iki pencere sorar: önce etkileşimi değişen parçaların pencereleri, sonra sırayla
  öbürleri. Maliyeti dünyanın boyuyla büyümez: 60 parçada 2,6 ms, 200'de 3,3 ms, 1000'de 6,4 ms (en çok yarım saniyede bir).
- **Sınav.** `LinkModelExamTests` çok parçalı dünyalarla da ölçüyor: 60 parçalık alan, iki sabit platform ve çevresinde 60
  parça, onar katlı 20 kule (200 parça).

## Bağlantı modeli: dünyanın zemin tutuşu ve bozuk sürtünme etiketleri (14 Aralık 2026)

200 rastgele düzenek iki motorda 2 saniye yan yana yürütülünce modelin eğitiminde iki eksik çıktı:

- **Zemin tutuşu.** Dünyanın tutuş ayarı (varsayılan 0,9) zemindeki her çiftin sürtünmesini ölçekler: malzeme tablosunun
  1,2–1,4 katı, kauçuk zeminde 0,78 katı. Eğitim bunu hiç görmemişti; model sıradan bir dünyada zemin sürtünmesini düşük
  okuyor. Motor artık ölçeği modele verebiliyor (`LinkScope.ReadsGrip`, kartta `zemin_tutusu`), ama yalnız onunla eğitilmiş
  modele. Bugünkü model (v2) ölçekle de sınandı: duvarda 0,983 → 1,000, alanda 0,913 → 0,902, platformlarda 0,996 → 0,979;
  toplamda kazanç yok, v2 olduğu gibi kaldı.
- **Bozuk etiketler.** 10–14 Aralık arasında üretilen, birden çok parçalı ve sabit cisimli düzeneklerde sürtünme yanlış
  çiftlere verilmiş. Bulut verisinin 150 000 düzeneğinden 54 000'i bu yüzden eğitime girmiyor. v2 böyle 1800 düzenek
  gördü: temas cevapları sınavdan geçiyor, sabit cisim yanındaki sürtünme cevapları güvenilir değil (simülasyonu
  değiştirmiyorlar).
- **Sürtünme sınavı.** `LinkModelExamTests` artık sürtünmeyi de soruyor, cevabı statikten bilinen 160 dünyada: v2 zeminde
  önemli olduğu 20 durumun 20'sini, sabit cisim yanında 80'in yalnız 27'sini biliyor (platform 8/20, rampa 19/40, duvar
  0/20). Kartında yazıyor (`surtunme_sinavi`).
- **Etiket kapısı.** Artık hiçbir büyük üretim, etiketleri iki denetimden geçmeden başlamaz: kâğıt üstünde cevabı bilinen
  sahneler (her tür ve bağ için "var" ve "yok", yanında iki parça ve bir sabit cisimle) ve iki bağımsız motorun uyuşması.
  İlk çalıştırmada üç eksik daha buldu: MuJoCo'nun yumuşak teması hızlı kayan parçayı yüzeyden kaldırıyor (taşıdığı yük
  düşüyor), PyBullet'in varsayılan ayarı hafif silindiri kendiliğinden yuvarlıyordu, sabit cisimli düzeneklerin %9–16'sı iç
  içe başlıyordu. Öğretmen artık sahnelerin hepsinden geçen PyBullet (0,25 ms adım); MuJoCo ikinci görüş.
- **Sıradaki.** Yaklaşık 14 000 temiz düzenek, yarısı varsayılan tutuşla, beşte biri rastgele (0,3–1,5) tutuşla; sonra
  baştan eğitim ve sınav. Yeni model ancak her türde v2 kadar iyiyse yerine geçer.

## Bağlantı modeli: gerçek aralık ve temasın ısısı (14 Aralık 2026)

Temiz verinin ilk üçte biriyle yapılan deneme eğitimi sürtünme sınavının 160 sorusunu da bildi (v2: 103). O sınav kolaydır:
içinde itilen parça hemen her zaman "önemli"dir. Aynı deneme temasta geriledi: 200 parçalı kulelerde 0,957 (v2: 0,995), başka
üreteçten gelen yan yana dizili parçalarda 0,42 (v2: 1,00), duvara yaslanan tahtada 0,12 (v2: 0,78).

- **Neden: modelin gördüğü aralık.** İkinci girdi biçimi iki parçanın aralığını merkezlerini birleştiren çizgi boyunca, her
  birinin o yöndeki uzanımından hesaplıyor. Yan yana duran kutularda bu 2–4 mm, en çok 30 mm yanlış: gerçekten değen çiftler
  −13 ile −0,5 mm, 0,3–5 mm uzakta duranlar −11 ile +2 mm görünüyor. Model ikisini ayırt edemez, daha çok veri de öğretemez.
- **Üçüncü biçim.** Çiftin 15 girdisine üç sayı eklenir: şekillerin gerçek en kısa uzaklığı (oran ve mm'nin logaritması, en çok
  50 mm) ve iki parçanın itişinin onları birbirine bastırması. Motor uzaklığı kendi en yakın nokta hesabından alır; eğitim
  hattının başka bir motorla hesapladığıyla 2·10⁻⁵ içinde aynı. Kulelerde temas 0,998'e, dizilerde 0,76'ya çıktı.
- **Sorusu olmayan temas.** Birbirine 0,05 mm'den yakın olup hafif olanın yükünün yüzde birinden azını aktaran çift eğitimde de
  "bilinmiyor" sayılır: bir motor hep "değiyor", öbürü çoğu kez "değmiyor" der. Eski verinin sürtünme etiketi bozuk
  düzenekleri de artık atılmaz, yalnız temasları öğretilir.
- **Eksik düzenekler.** Yaslanan parça (merdiven problemi; kapıda yedi sahnesi var) ve boyunca itilen sıra üretime girdi. Dış
  sınavlara benzedikleri için hiç görülmemiş üçüncü bir dış küme ayrıldı: oluk, mengene, çıkmalı kule, raf.
- **Isı etiketleri.** Öğretmen düz iki yüzü dört küçük noktadan ısı geçirir sayıyordu. Motorun temas ısısı (düzlük tacı, pürüz,
  hava filmi) ortanca 640 kat çok geçirir. Bir örnekte iletim etiketlerinin %28'i değişti, sürtünme ısısınınkiler değişmedi.
  Isının kötü iletken parçanın içine yayılması zamanla hesaplanır: plastikte 4 saniyede yaklaşık 1 mm. İnce ağlı tam çözümle
  fark tipik bir hava filminde %10–15, en çok %30.
- **Bilinen fark.** Motorun sıcaklık alanı bu ilk saniyelerde kaba kalıyor: plastik, ahşap ve kauçuk parçaya 4 saniyede geçen ısı
  tam çözümün 2–3 katı.
- **Dördüncü biçim: yakın aralık.** Üçüncü biçimde uzaklık milimetrenin logaritmasıydı; 0 ile 0,1 mm arası 0,04'tü. Baştan
  değen 5 224 çiftin hepsi "değiyor" etiketliyken model itilen sıralarda onda birine "değmiyor" dedi. Aynı uzaklık bir de
  yüzde bir milimetrenin logaritmasıyla verilir (değen 0, 0,05 mm 0,8, 0,5 mm 1,7, 50 mm 3,7).
- **Havada başlayan, yerinde duran.** Üreteçler iç içe başlamasın diye her parçayı dayanağının 0,5 mm üstüne koyar; parça 10
  ms'de oturur, cevap değişmez. Uygulamada ise parça oturmuştur, aralığı sıfırdır. Yakın aralığı okuyan ilk model bu yüzden
  sürtünme sınavında 160'tan 133'e düştü: dayanağına değen parçayı hiç görmemişti. Her düzenek artık oturmuş haliyle de
  öğretilir ve ölçümler iki halde de yapılır.
- **Atılan düzeneklerin yakınsayan cevapları.** Eğitime yalnız yakınsamış çözüm girer; ölçüt, 4 saniye sonraki yerin adım
  yarılanınca yolun %1'inden çok oynamamasıydı. Üst katı itilen yığınların %56'sı bu yüzden atılıyordu: düşen parçanın yeri
  adımla kayar, ama sorulan yer değil, "değiyor mu" ve "sürtünmesi önemli mi"dir. Artık kaotik olmayan düzenekte cevabın
  kendisi sınanır: temas üç adım boyunda aynıysa, sürtünme iki adımda aynı yönde ve eşikten üç kat uzaksa alınır, kalanı
  "bilinmiyor" sayılır. İkinci motor bu cevapların %98'inde aynı fikirde. Görülmemiş partilerin atılan düzeneklerinde
  yığın içi sürtünme puanı 0,60'tan 0,83'e çıktı.
- **İki tür daha.** İki ya da üç ayağa oturan kiriş ve komşusuna devrilen dik parça; kapıya beş sahneleri eklendi.
- **Pencerede görünmeyen dayanak.** Motor büyük dünyayı altı parçalık pencerelere böler; on katlı kulenin ortasındaki pencerede
  en alttaki parçanın dayanağı yoktur. Eğitimde böyle pencere yoktu, deneme modelleri kulelerde zaman zaman değmeyen çifte
  "değiyor" dedi (0,994–0,999). Eğitimde düzeneklerin %30'unda bir iki parça gizlenir, yalnız temas sorulur; gizlenene değen
  parçanın zemin bağı sorulmaz, çünkü motor onu parçanın kendi penceresinden okur.

Yayın koşulu aynı: yeni model, aynı motorda, hiçbir sınav satırında v2'den kötü olmayacak.

**v3 (15 Aralık).** Dört aday aynı ayarla eğitildi; seçim, hiçbirinin görmediği son üç partide yapıldı, sınava ve dış kümelere
bakılmadan. Seçilen, aynı motorda (29f5ffac):

| Sınav | v2 | v3 |
|---|---|---|
| Temas, 60 parçalı alan / 200 parçalı kuleler / iki platform | 0,913 / 0,995 / 0,996 | 1,000 / 1,000 / 1,000 |
| Temas, zemin, yığın, platform, rampa, duvar | 1,000 ×4, duvar 0,982 | 1,000 ×5 |
| Sürtünme önemliyken: zemin / sabit cisim yanında | 20/20 / 27/80 | 20/20 / 80/80 |
| Sürtünme önemsizken | 56/60 | 60/60 |

Görülmemiş partilerde (520 düzenek, oturmuş haliyle) F1: temas zeminle 0,95 → 0,99, sabit cisimle 0,81 → 0,93, parçalar arası
0,79 → 0,87; sürtünme zeminle 0,72 → 0,87, sabit cisimle 0,22 → 0,89, parçalar arası 0,39 → 0,65.

Hiç kullanılmamış üçüncü dış küme (oluk, mengene, çıkmalı kule, raf; 232 düzenek): temasta parçalar arası 0,84 → 0,99, sabit
cisimle 0,96 → 0,99, zeminle 0,86 → 0,81. Geride kaldığı yerler: çıkmalı kulede parçaların birbirine sürtünmesi (0,46 → 0,03;
v2 değen her çifte "önemli" der), oluktaki parçanın zeminle teması ve sürtünmesi (8 örnekte; temas 0,33 → 0,18, sürtünme 0,36 → 0,18). Kartında yazıyor
(`ucuncu_dis_kume`).

## Büyük dünyada ısı: parçalar arası ışınım kendi hızında (14 Aralık 2026)

Bağlantı modelinin büyük dünyada kazandırıp kazandırmayacağına bakılırken ölçüldü: yığılmış, bir kısmı sıcak bloklarda adımın
%58'i (50 blok), %79'u (100), %91'i (200) `thermal`. Hepsi parçalar arası ışınım (200 blokta hücre hücre 110 000 bağ); model
ışınım için bir şey söylemiyor, gerçek bir ısı akışı da tahminle kapatılmaz. Klasik yöntem yetti:

- **Muhasebe.** Bağlar her adımda listelerden tek tek çıkarılıp yeniden kuruluyordu; artık görüş değişene kadar duruyor
  (200 blok 963 → 222 ms/s, sonuç bit bit aynı).
- **Kendi hızı.** Her bağın alışverişi 20 ms'de bir, uçlarının sıcaklığından hesaplanıp birinden alınıp öbürüne veriliyor
  (aradaki ısı tam korunuyor) ve arada sabit güç olarak tutuluyor; ısı çözümü bağları artık gezmiyor. Bir hücre ya da
  parça iki yenileme arasında fazlasının beşte birinden çoğunu verecekse yenileme her adıma döner. İki sıcak, dört soğuk
  parçada 60 s sonra her adımla dört ondalığa dek aynı (RadiationExchangeTests).
- **Sıradaki.** Isı çözümünün kalanı (hücre taramaları) da sıcaklığın saniyelerle değiştiği yerde daha seyrek adımlanabilir;
  hız, en hızlı zaman sabitinden seçilir.

## Karma hesap yöneticisi

Her olay ve bölge için yöntemi motor seçer: serbest düşme matematikle, sabit hızlı hareket interpolasyonla, karmaşık şekil
değiştirme öğrenilmiş yaklaşık modelle, büyük akış alanı düşük çözünürlüklü hesap ve öğrenilmiş düzeltmeyle, hassas
çarpışma klasik temas çözücüsüyle, ani kırılma yüksek hassasiyetli sayısal çözümle; kararsız durum yeniden hesaplanır,
yüksek belirsizlikte klasik çözücüye dönülür. Bir klasik algoritma daha hızlı ve güvenilirse o kullanılır; öğrenilmiş
model yalnız doğrulukta, performansta ya da genellemede ölçülmüş fayda verdiği yerde devreye girer.

## Güvenilirlik sınıfları (`hf-guvenilirlik`)

`analysis.reliability` bütün koşuya tek hüküm verir. Uzmanın sorusu daha dar: *şu* sayı nereden geliyor, ne kadar oynar, o yöntem hiç
kurama karşı sınandı mı? `analysis.trust` son kaydın her sonucu için (hareket, yükler, gerilme, sıcaklık, devre, hava, sıvı, esnek gövde,
kırılma …) bunu söyler.

- *Sınıf.* `verified`: bu koşuda yakınsadı ve yöntemi doğrulama sayfasında kurama ya da ölçüme karşı sınandı. `converged`: yakınsadı,
  sınanmış satırı yok. `unchecked`: bu koşuda yakınsamasına bakılmadı; hangi ayarın baktıracağı yazılır. `unsettled`: ince hesapla hâlâ
  oynuyor. `out_of_range`: bir modelin sınandığı aralığın dışına çıktı. `unsupported`: motorun hesaplamadığı bir şey sonucu belirliyor.
  `unstable`: çözücü yakınsamadı, durdu ya da enerji kayboldu. En kötüsü geçerlidir.
- *Yöntem.* Sonucu üreten operatörlerin kimlikleri (`sim.operators`, `sim.plan` ile aynı) ve çözücünün adı.
- *Belirsizlik.* Ölçülen fark: yarım adımla, ince ağla, ince ızgarayla. Ölçülmediyse sayı yoktur; tahmin yazılmaz.
- *Dayanak.* Doğrulama sayfasının satırları: kaç tane, en çok sapanı hangisi. Sayfa motorun içindedir, `validation.list` onu verir; iki kopya
  tutulmaz.

Uygulamada hiçbir sınıf ya da etiket gösterilmez; bu yalnız API'nindir.

## Modeller ve eğitim

- Büyük dil modeli yok: ortak dünya temsili üzerinde alanlara uzmanlaşmış küçük modeller (türdeş olmayan çizge ağları,
  ağ tabanlı ağlar, eşdeğişkin ağlar, sinir operatörleri, öğrenilmiş kalıntı modelleri); mekanik, ısıl, elektromanyetik ve
  akış modelleri ayrı çalışır, yalnız gerekeni belleğe alınır.
- Veri: rastgele ama fiziksel olarak geçerli geometriler, malzemeler, kütle dağılımları, mekanizmalar, temaslar, kuvvetler
  ve başlangıç koşulları yüksek hassasiyetli klasik çözücülerle hesaplanır; kaydedilen görüntü değil fiziksel durumlar, alan
  dağılımları, hızlar, ivmeler, kuvvetler, torklar, enerji aktarımı, matematiksel bağlantılar ve çözücü kalıntılarıdır.
- Güvenilirlik: yalnız RobotWin'in sonuçlarıyla eğitilmez; doğrulanmış RobotWin sonuçları, analitik çözümler, bağımsız
  sayısal çözücüler, akademik kıyas verileri ve laboratuvar ölçümleri birlikte. Yakınsamamış ya da hatalı simülasyon eğitim
  hedefi olmaz (hatalı durumları tanımayı öğretmek için ayrı tutulabilir). Eğitim, doğrulama ve bağımsız test verisi ayrıdır.
- Modeller motora ancak 1–6. adımlar tamamlandıktan sonra girer; eğitim hattı o sırada depo dışında hazırlanır.

## Yerel çalışma, donanım ve ölçüm

Tamamen yerel: ONNX Runtime ile ayrı bir derlemede, alan başına küçük modeller. Modeller kurulumun varsayılan bileşenidir
(seçim yok) ve uygulamanın kendi güncelleyicisiyle, yalnız değişen paket olarak güncellenir; çalışırken internet gerekmez.

- **Her zaman açık, ayarsız.** Hibrit motorun açma/kapama ayarı ya da modu yoktur. Motor her makinede öğrenilmiş modelleri
  klasik ikizleriyle ölçerek seçer, denetimden geçmeyen çıktıyı kendiliğinden klasik hesapla değiştirir; hassas render'ın
  sayıları zaten klasik çözücülerden gelir. Tek davranış, tek test ve destek yolu demektir. Bugünkü hesap aygıtı seçimi
  hibrit motor için kullanıcıya bırakılmaz.
- **Donanımı tanır.** Açılışta ekran kartı (DirectML, belleği), çekirdekler ve kullanılabilir bellek; ekran kartında FP16,
  yoksa işlemcide FP32; başsız Linux'ta işlemci. Hassas hesapta gereken sayısal hassasiyet korunur.
- **Her makinede ölçerek karar verir.** İlk açılışta ve her güncellemeden sonra birkaç saniyelik bir ölçüm: her model o
  makinede klasik ikiziyle yarışır, aynı doğrulukta daha hızlı değilse orada kullanılmaz. Zayıf bir bilgisayarda
  öğrenilmiş modeller kendiliğinden devreden çıkar, motor yine doğru çalışır. Donanım değişince ölçüm yenilenir. Bir
  modelin kendi maliyeti sağladığı kazancı geçemez.
- **Kaynakları paylaştırır.** Modeller yalnız gerekince yüklenir, gerek kalmayınca bellekten çıkar; değişmeyen bölgeler
  önbellekte, bağımsız bölgeler çekirdeklere dağılır; model çalıştırma simülasyon ve çizim iş parçacıklarıyla yarışmayan
  ayrı bir kuyruktadır.
- **Tekrarlanabilir.** Aynı makinede aynı girdi aynı sonucu verir (modeller belirlenimci bir sırayla çalışır); farklı
  donanımlar arasındaki küçük farklar bağımsız denetimin toleransı içinde kalır.
- **Görünmez ama şeffaf.** Normal kullanıcı hiçbir ayar ya da etiket görmez. Hangi makinede hangi modelin kullanıldığı,
  ölçüm sonuçları ve bölge başına yöntem teşhis, profil ve API çıktılarındadır. Klasikle eşit doğrulukta kıyas için
  API ve test araçlarında yalnız klasik hesap koşturan teknik bir parametre bulunur; arayüzde yoktur, motor her zaman açık
  kalır. Çalışma zamanıyla birlikte gelir.
- **Ölçüm.** FPS, simülasyon hızı, gecikme, bellek ve sayısal doğruluk ayrı ayrı ölçülür; yalnız daha çok kare çizmek fizik
  motorunun hızlandığı anlamına gelmez. Model yoksa ya da hiçbiri kazanç vermiyorsa her şey klasik çözücülerle çalışır.

## Başarı ölçütleri

Daha yüksek gerçek simülasyon hızı, daha akıcı fiziksel görselleştirme, daha düşük hesap maliyeti, daha az özel mekanizma
kodu, görülmemiş mekanizmalarda doğru davranış, alanların tutarlı bağlanması, uzun süreli sayısal kararlılık, güvenilir
enerji ve momentum muhasebesi, hassas render'da bağımsız matematiksel çözümlerle uyum, yerel donanımda verimli çalışma,
kullanıcı müdahalesi gerektirmeyen otomatik hesap yönetimi. Öğrenilmiş modelli yaklaşım aynı doğruluktaki klasik çözücüyle
karşılaştırılır; gerçek hızlanma ya da genelleme kazancı yoksa o hesapta kullanılmaz.

## İlk prototip: mekanik ve ısıl

Sürtünme, hareket, temas ve ısı aktarımının birlikte hesaplandığı rastgele düzenekler; hızlı simülasyon ile hassas
matematiksel çözüm karşılaştırılır. İlk modeller ortak dünya kodlayıcısı, fizik anlama modeli (hangi etkileşimlerin ve
bağlaşımların etkin ve önemli olduğu) ve mekanik düzeltme (büyük adımla hassas çözüm arasındaki fark); ısıda klasik hesap
ölçümde zaten ucuz ve doğru olduğu için model yoktur, rijit cisim ve sıcaklıkta ara durumlar matematikle verilir.

İlk prototip ayrı bir deneme sürümü değildir: başarı ölçütleri (aynı doğrulukta gerçek hızlanma, uzun koşuda kararlılık,
bozulan tahminde klasiğe dönüş, hassas kipte bağımsız referanslarla uyum) ekran kartlı ve kartsız Windows, ARM64 ve başsız
Linux makinelerinde ölçülür; geçince bir 0.15.x erken erişim sürümünde, yukarıdaki donanım otomatiğiyle herkese açık
çıkar.

## Doğruluk tabanı (dış rapor, P0–P1)

| Bulgu | Durum |
| --- | --- |
| API ile düzenlemede arazi ve gömülü tasarımların kaybı | 0.14.2'de düzeltildi (dünya dosyasının tamamı taşınıyor) |
| API sayılarını 9 ondalığa yuvarlıyor (0,04 µL/s → 0) | düzeltildi: tam double hassasiyeti (`ApiPrecisionTests`) |
| Açıkça sıfır girilen sürtünme varsayılana dönüyor | düzeltildi: 0 sürtünmesiz, boş bırakılan tablonun (çift ve zemin) |
| Sabit tork, sabit kuvvet yoksa uygulanmıyor | düzeltildi: kuvvet ve tork ayrı ayrı |
| NaN/sonsuz durumun yayılması | düzeltildi: son geçerli duruma dönüş, koşu durur, cisim/temas/eklem adıyla (`invalid_state`); deney koşusu `experiment.regression` ile teste döner |
| Sigorta eriyince enerji açığı (1 Ω'da %85) | düzeltildi: enerji çözücünün her adımında sayılıyor, açık %0,035 (`FuseEnergyTests`) |
| Aşırı kütle oranında temas girişi (1000:1'de 19 mm) | düzeltildi: 100 000:1'de 0,000 mm (`MassRatioContactTests`); iki cisim arasında sıkışan hafif parça sırada (`dr-sikisma`) |
| Çok eklemli zincirde 30–40 ms'de geçersiz durum | düzeltildi: zincir tek sistem olarak çözülüyor, kendi halkalarına değen zincirde de (`RandomLabTests`, `MassRatioContactTests`) |
| Kendi evolvent dişlilerinde yapay giriş ve sıkışma | düzeltildi: diş boşlukları açık kalıyor, aktarım oranı temastan (`EvolventGearTests`) |
| Fiziksel iple Atwood makinesi | düzeltildi: kıyas kataloğunda, %0,05 içinde (`benchmarks/atwood.json`) |
| Aynı kutuplu mıknatısların çekmesi | düzeltildi: mıknatıslar kutuplarıyla, iki diskin kesin kuvvetine %0,46 (`benchmarks/magnet-poles.json`) |
| Ayrı bobinler arasında indüksiyon yok | düzeltildi: ayrı bobinler karşılıklı endüktanslarıyla bağlı (`CoilCouplingTests`) |

## Bağımsız kıyas kataloğu (ilk dilim)

Mekanik: serbest düşme, sürtünmesiz ve sürtünmeli eğik düzlem, itilen blok (a = F/m − μg), yuvarlanan küre
(a = F/1,4m), Atwood makinesi (fiziksel ip ve makara), evolvent dişli çifti (aktarım oranı temastan), krank-biyel, çift sarkaç
enerjisi, 1000:1 kütle oranında yığın. Isı: Fourier iletimi, Newton soğuması, sürtünmeden ısı (kayan bloğun kaybettiği
enerji = ürettiği ısı). Elektromanyetik: aynı ve zıt kutuplu mıknatıs kuvveti mesafeye göre, mıknatısın manyetik torku, iki
eş eksenli bobinin karşılıklı endüktansı (Neumann), bakır borudan düşen mıknatıs. Akış: Hagen–Poiseuille, Torricelli
boşalması, küre ve silindir sürüklemesi. Nedensellik denetimleri: dişliler ayrılınca aktarım kesilir, ip kesilince yük
düşer, mıknatıs ters çevrilince kuvvet yön değiştirir, akım sabitlenince indüksiyon söner.

**Durum.** Mekanik dilim girdi: `benchmarks/` altında API üzerinden koşan dünyalar (itilen blok, sürtünmesiz ve sürtünmeli
eğik düzlem, yuvarlanan bilye, Atwood, 1000:1 yığın), her test turunda teoriyle karşılaştırılıyor ve doğrulama sayfasına
yazılıyor; hepsi %0,05 içinde. Isıdan ilk kıyas: 20 W'la ısıtılan alüminyum blok (ΔT = P·t/(m·c), %0,07). Elektromanyetikten ve
nedensellikten ilk kıyas: zıt ve aynı kutupları karşılıklı mıknatıs çiftleri, iki diskin kesin kuvvetiyle %0,46 içinde. Serbest düşme ve
sarkaç zaten oradaydı. Kurarken bir ölçme hatası bulundu: deneyler hızı ve
yolu nesneyle dönen taban noktasından okuyordu; artık kütle merkezinden. Sırada ısı, elektromanyetik, akış, dişli ve
nedensellik dilimleri.

## Rastgele fizik laboratuvarı (ilk dilim)

Kıyas kataloğu bilinen düzenekleri sınar, laboratuvar kimsenin kurmadığı düzenekleri. Tohumlu bir üreteç geçerli dünyalar kurar:
rastgele şekil (kutu, küre, silindir), boyut, malzeme, duruş ve yükseklikle zemine ve sabit rampalara bırakılan cisimler. Her dünya
uygulamanın ve başsız koşucunun kurduğu gibi kurulup koşulur; bozulmaması gereken kurallar her adımda denetlenir:

- Sayılar sonlu kalır, koşu durmaz.
- Pasif bir dünyada (motor, itiş, ısıtıcı yok) cisimlerin kinetik ve konum enerjisi toplamı başlangıçtakini aşmaz; temasların
  yumuşaklığı için küçük bir pay bırakılır.
- Hiçbir cisim zeminin altına geçmez.

Bozulan bir dünya, hatayı hâlâ veren en küçük hâline sadeleştirilir (cisimler teker teker çıkarılır) ve tohumuyla birlikte yazılır;
böylece regresyon testine dönüşür. Aynı üreteç
eğitim verisinin düzeneklerini de verir.

**Yarım adım yakınsaması** (`RandomLabStepTests`). Rastgele boyutlu dokuz düzenek (sürtünmeli rampada blok, kayıp yuvarlanan
top, seken top, sürtünmeli menteşede sarkaç, motorlu krank, yaylı kızak, masadan kayan blok, kafa kafaya iki kutu, kola düşen
ağırlık) 1, 0,5, 0,25 ve 0,125 ms adımda koşar: her yarılamada uçların arası kapanır (ortancası %70'in altına), dünyanın
cisim adımında (0,5 ms) yarı adımla fark düzeneğe göre en çok 0,01–1,4 mm'dir. Aynı ölçü bütün hazır dünyalarda yapıldı ve
adıma bağlı üç şey buldu: su altındaki pervane 0,5 ms'de %7 hızlı dönüyordu, su roketi 1 ms'de %1 hızlı gidiyordu, türbülans
her adımda yeniden çekildiği için yarım adım başka bir rüzgâra rastlıyordu. Üçü de düzeltildi. Yakınsamayan iki yer: bir
sekmede yuvarlanması duran top ([seken-yuvarlanma]) ve denetleyicisiz uçan drone (dengesiz; kalkıştaki farkı büyütür).

**Durum.** İlk dilim girdi (`RandomLabTests`): 3–150 mm'lik cisimler 1,5 m'ye kadar yükseklikten, 100 tohumda hiçbiri
kuralları bozmadı; testte 60 tohum koşuyor. Enerji kuralı yalnız dünya sakinken uygulanır: çarpışma anında yumuşak temasın
depoladığı enerji (sayılmayan) geri verildiği için ilk denemede bir yanlış alarm çıktı. İkinci kural, sabit bir levhanın
içinden geçmemek, gerçek bir hata buldu: uzun ince bir çubuk levhanın yan kenarını çaprazlayınca hiçbir köşesi levhanın
içinde olmadığından kutu-kutu teması hiç oluşmuyor, çubuk 20 mm'lik levhadan geçiyordu. Kutulara kenar-kenar eksenleri
ve teması eklendi; iki tohum regresyon testi oldu.

**İkinci dilim: yasalar** (`RandomLabInvariantTests`, `RandomLabBooksTests`, `RandomLabMechanismTests`, `OffsetStackTests`,
`SymmetricCollisionTests`). Her aile bir dünyada değil, her dünyada tutması gereken bir kuralı sınar:

| Aile | Kural | Bulduğu ve düzeltilen |
| --- | --- | --- |
| Uzayda çarpışan kümeler (60) | Momentum, açısal momentum, enerji artmaz | Kayan iki cismin temas kolu iki noktaya ayrılıyordu: açısal momentum %0,4 kayıyordu, şimdi 10⁻¹¹ |
| Aynadaki dünya (200) | Aynanın yansıttığı dünya aynanın görüntüsü gibi koşar | Temas noktası boşluğun ortasında değildi; köşe köşeye çarpan kutular tek kutunun yüzünü normal alıyordu |
| Aynı dünya iki kez (20) | Bit bit aynı | – |
| Düşen cisimler ve zincirler (120) | Enerji ve momentum defteri kapanır; değen her çift grafikte | Hızlı bir zincirde eklem, olmayan bir duruşla yazılıyordu |
| Serbest mıknatıslar (40) | Yalnız birbirlerini döndürürler | Torklar ayrı ayrı sınırlanıyordu: açısal momentum yarısına kadar bozuluyordu, şimdi 10⁻¹² |
| Kanatlar ve sürgüler (60) | Durağında durur, raydan çıkmaz, enerji kazanmaz | Durağa çarpmanın enerjisi iki ayrı yolla yazılıyordu (%18), şimdi %0,2 |
| Her şekil her şeklin üstünde (1920) | Hiçbir cisim ötekinin içine girmez | Yan yatan silindir kutudan düşüyordu; kenar-yan buluşmalarında temas yoktu; gövdenin dışı yüz düzlemlerinden ölçülüyordu |
| Dönen ve köşede yuvarlanan bilyeler (`HertzPatchTests`) | Yavaşlama Hertz lekesinin verdiği kadar | Leke yarıçapın %6'sı sayılıyordu: çelik bilye köşede sürünüyordu |
| Statik (270 blok, 78 rampa) | Elle hesaplanan cevap: durur ya da devrilir, kalır ya da kayar | – |
| Kaydırılmış yığınlar | 5 mm ve 5° kaydırılmış on blok durur | Yüzlerin örtüştüğü alanın dört köşesinden ikisi temas etmiyordu, yığın devriliyordu |
| Rastgele devreler (400 direnç ağı, 120 RLC, 1000 diyotlu ve transistörlü) | Düğüm analizi ve kendi denklemleri; yazılış sırasından bağımsız | 300 devrenin 3'ünde çalışma noktası bulunmuyordu; PWM kenarından sonra adım on nanosaniyelerde kalıyordu; LC periyodu %1,3 uzundu |
| Sıcak ve soğuk odalar (60) | Hiçbir parça sıcaklık aralığının dışına çıkmaz, ısı yokuş aşağı akar, defter kapanır | Gösterilen akış parçaların ortalamasından hesaplanıyordu |
| Her adımda sürtünme konisi (`RandomLabConeTests`) | Hiçbir temas yükünün izin verdiğinden fazla sürtünmez | Duvara yaslanan silindir, yüksüz bir noktanın 0,06 N'uyla itiliyordu |
| Duvarlı alana fırlatılan cisimler (`RandomLabArenaTests`) | Enerji kazanılmaz, duvardan geçilmez, sonunda herkes durur | Ağır bir cismin yanındaki hafif kutu duvara 16 mm giriyordu |
| Dik silindir duvara yaslı, üstüne kenardan konan cisimler (`UprightCylinderTests`) | a = p/1,5; ağırlık merkezi tablanın üstündeyse durur, değilse düşer | Silindir itilince yerinden kıpırdamıyordu; kutu 4 s'de 1,8 mm sürünüyordu |
| Kayan plakadaki yük (`LoadOnPlateTests`), dönen yüz (`FaceFrictionTests`) | v²/2μg; μ·N·r̄ | 70 kat yük plakayı bırakıyordu; kare yüz dönmeye neredeyse iki kat direniyordu |

Motorların ortak eksiğini motorları karşılaştırmak göstermez: yüz sürtünmesi üç motorda da köşelerdeydi, onu formül buldu.

Açık kalan: aynı anda değen birkaç noktanın çözülme sırası. Aynalı dünyaların yaklaşık %2'si bu yüzden ayrılıyor (ilk farkta
hız en çok 0,1 m/s).

## Nasıl ilerlenir

Her adımın önce tasarımı, sonra kodu ve testleri; davranışı değiştirmeyen yapısal adımlarda altın izler ve bugünkü testler
aynen geçer; uygulama ve başsız koşucu her adımda birlikte; her adım ölçümle kapanır.
