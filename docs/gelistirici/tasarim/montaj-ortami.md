# Montaj ortamı: parçaları ve devreleri birleştiren tasarım belgesi

5 Aralık 2026. Onaylandı ("buna göre başla"). Kullanıcı: "Yarattığında montaj ile dünyanın farkı ne? İç içe girmiş, aynı şeye
benziyorlar. Montaj yüzleri birbirine bağlama, paralel yapma, dairesel ortalama, sabitleme (anchor), cetvel gibi
özelliklere sahip olacak bir mantıkta var olmalı." Ve: "Parçalar birbirinin içinden geçecekse tam geçirmeyi sağlamalı;
iç içe geçen parça varsa hata göstermeli; boşluk varsa sorun yok." Ve: "Amaç hiçbir zaman robota yönelik değil."

İlgili: `proje-gezinme.md` (montaj projenin kendi belgesi), `docs/gelistirici/test/sifirdan-projeler.md`.

## Amaç

- **Program bir mühendislik ortamıdır** (kullanıcı: "Bu programın amacı artık robot değil; istenilenin yapılabildiği bir
  ortam, mühendislik ortamı olması"). Robot odaklı değildir.
- Bir proje her şey olabilir: bir 3B yazıcı, su ya da sıvı fiziği denemesi, tek bir parçanın dayanım analizi, iplerle
  bağlanan nesnelerle bir fizik deneyi ve daha fazlası (kullanıcı: "adam isterse 3D printer yapar, isterse su fiziğini
  test eder, isterse sadece bir parçayı analiz eder, isterse iplerle bağlayabilir"). Hiçbir belge zorunlu bir adım
  değildir: montajsız proje olur, devresiz proje olur. Parça ya da devre bir dünyaya montajdan geçmeden de konur.
- **Montaj**, bir projenin parçalarının (3B modeller) ve devrelerinin (kartlar, motorlar, sensörler, piller, kablolar)
  nasıl bir araya geldiğini tutan belgedir. Ne olduğu fark etmez: bir makine, mekanizma, cihaz, araç ya da kol.
  - Montajda fizik çalışmaz: geometri ve bağlar vardır.
  - Hareket, bağların serbest bıraktığı eksenlerde parçayı elle sürükleyerek görülür (kolu çevirince dirsek de döner).
  - Çıktısı montaj belgesidir. Bir dünyaya tek bir montaj olarak eklenir ve dosyasına bağlı kalır.
- **Dünya**, montajların denendiği ortamdır: zemin, engeller, ışık, rüzgâr, sıvı, birden çok montaj. Zaman akar, kod
  koşar, sensörler okur, analiz kaydedilir.
- Montajdaki bağlar dünyada fiziğin eklemlerine dönüşür. Fizik tektir; montaj için ayrı bir fizik yoktur.

## Bugün (koddan)

- Montaj, `IsAssembly` işaretli bir `WorldDocument`. Dünya sayfasının kendisiyle açılıyor: aynı şerit, aynı palet,
  Çalıştır düğmesi, deneme ortamı seçimi. Bu yüzden ikisi aynı görünüyor.
- Bağ motoru var: `CoreSim/src/RobotTwin.CoreSim/Sandbox/WorldMates.cs`. Türleri: yüz yüze (Mate), aynı hiza (Flush), eş eksenli
  (Concentric), paralel, dik, mesafe, açı, sınırlı mesafe, sınırlı açı, simetrik, genişlik. Arayüzü dünya sayfasında
  "Hizala" aracı (`Pages/WorldPage.Mates.cs`).
- Eklem aracı (B): gövdeye sabitle, menteşe, kızak, servo başlığına ya da mile tak (`Pages/WorldPage.CableTable.cs`).
- Nesnenin kendi döndürme noktası var (`cap-nokta`).
- Çekirdek büyük ölçüde hazır:
  - bağ çözücü (`WorldMates.Solve`: durum, toplam serbestlik, artık hata, sorunlu bağlar);
  - bağ önerisi (`WorldMates.Likely`);
  - bağdan ekleme dönüşümü (`WorldMates.JointFor`);
  - gerçek geometriyle çakışma (`Sandbox/Interference.cs`: çiftler, ortak hacim, merkez); montajda kendiliğinden
    hesaplanıp görünümde işaretleniyor;
  - boşluk doğrulama (`Sandbox/Clearance.cs`) ve delik hizası (`Sandbox/HoleAlignment.cs`).
- Bunlar dünya sayfasının genel "Değerlendir" ve "Bağla" gruplarına gömülü; montaj ile dünya aynı ortamı kullanıyor.
- Eksikler:
  - parça başına serbestlik ve serbest eksende sürükleme;
  - mil–delik geçme sınıfı ve "tam geçirme";
  - iki parça arasında ölçme (cetvel yalnız parça sayfasında);
  - ağaçta Bağlar klasörü ve serbestlik işareti.
- (Parça sayfasındaki `ModelPage.Interpenetrating` yalnız kutularla bakar; montajın çakışması ondan ayrıdır.)
- Kullanıcıya görünen metinlerde "robot" geçiyor: "Robot eklendi", "Robotu kaldır", "robot belgesi", "Açık dünyaya
  robot olarak koy", "{0} robot ya da kart eskide" ve benzerleri.

## Hedef

### 1. Ayrı çalışma ortamı

- Montaj belgesi açılınca montaj ortamı açılır, dünya sayfası değil:
  - solda montaj ağacı: Parçalar, Devreler ve altında **Bağlar** klasörü (her bağ bir satır, durumu bir işaret);
  - sağda denetçi: seçili parça ya da bağ;
  - üstte ikonlu şerit: Seç, Bağla, Ölç, Sabitle, Girişim, Patlat;
  - Çalıştır yok; onun yerine **Dünyada dene** (montajı bir dünyaya ekler ve onu açar).
- Dünya sayfasında Hizala ve bağ araçları kalkar. Montaj oraya tek parça gelir; içindeki bağlar eklem olarak çalışır.

### 2. Bağlar

- Seçilebilen öğeler: düz yüz, silindirik yüz, kenar, eksen (bir silindirin ya da deliğin ekseni), nokta, parçanın
  referans düzlemleri.
- Türler: yüz yüze, aynı hiza, paralel, dik, eş eksenli (dairesel ortalama), teğet, mesafe, açı, simetrik, genişlik
  (ortalama), sınırlı mesafe, sınırlı açı, **sabitle** (anchor: parça yerinde kilitlenir).
- Mekanik bağlar: menteşe (eş eksenli + yüz yüze), kızak, dişli ya da oran, motor ya da servo başlığı.
- İki öğe seçilince en olası bağ ilk sırada önerilir: iki silindir için eş eksenli, iki düz yüz için yüz yüze.
- Çözücü bizim: rijit parçalar ve kısıt denklemleri, Newton yöntemiyle. Çözülemeyen ya da fazla tanımlı bağ kırmızı
  işaretlenir, nedeni yanında yazar.
- Her parçanın kalan serbestliği ağaçta görünür (tam tanımlı ya da eksik). Sürükleyince parça yalnız serbest
  eksenlerinde hareket eder.

### 3. Girişim, boşluk ve geçme

- **Girişim:** iç içe geçen parça çiftleri gerçek geometriyle (üçgen ağlarla) bulunur. Kesişim hacmi kırmızı gösterilir.
  Liste denetçidedir; bir satıra tıklayınca o çift görünür.
- **Boşluk:** eş eksenli bir bağda mil ve delik çapları okunur. Sonuç üç sınıftan biridir:
  - boşluklu: boşluk değeriyle yazılır, sorun yok;
  - geçiş;
  - sıkı: girişim miktarıyla, kırmızı.
- **Tam geçirme:** eş eksenli + yüz yüze bağla mil deliğe sonuna kadar oturur. Mil geçemiyorsa (delik kör ya da dar)
  bağ nedenini söyler.
- Kontroller her bağdan sonra kendiliğinden çalışır. Uyarı verir, işi engellemez.
- Bilerek sıkı geçen parçalar (pres geçme) bağda işaretlenir; o çiftin uyarısı susar.

### 4. Ölçme

- Cetvel, iki öğe arasında şunları ölçer: en kısa mesafe, merkezler arası mesafe, açı, çap ve yarıçap, yüz alanı.
- Sonuç görünümde etiket olarak çıkar. İstenirse montajla birlikte kaydedilen bir ölçü olarak kalır.
- Montajın kütlesi ve ağırlık merkezi işaretle gösterilir.

### 5. Diğer

- Patlatılmış görünüm (bugün var) montaj şeridine taşınır.
- Malzeme listesi: parça, adet, malzeme, kütle. CSV olarak dışa aktarılır.

### 6. Dünyaya geçiş

- Montaj dünyaya tek bir montaj olarak girer ve dosyasına bağlı kalır. Montaj değişince dünya bunu söyler ve güncellenir.
- Bağlar fiziğin eklemlerine dönüşür:

  | Montajdaki bağ | Dünyadaki eklem |
  |---|---|
  | sabit ya da tam tanımlı | sabit eklem |
  | eş eksenli + yüz yüze | menteşe |
  | kızak | kayar eklem |
  | dişli ya da oran | oranlı eklem |
  | motor ya da servo başlığı | motorlu eklem |

### 7. Sözcükler

- Kullanıcıya görünen metinlerde "robot" kalmaz. Her yerde montaj denir: "Montaj eklendi", "Montajı kaldır", "Dünyaya
  ekle", "{0} montaj ya da kart eskide".
- İç tür adları (`WorldRobots`, `WorldRobot`) bir yeniden adlandırma turuna kadar kalabilir.
- Programı tanıtan metinler de mühendislik ortamı diye anlatır: Hakkında ("… açık dünyada robot simülasyonu" yazıyor),
  README, GitHub açıklaması, kurulum ve ilk açılış rehberi ("İlk robot rehberi", "Tebrikler, ilk robotunuz çalıştı!").

## İnceleme: kurulu bir CAD programının montaj ekranları (5 Aralık)

Programın örnek menteşe montajı (iki kanat ve pim) bir kopyadan açıldı. Görülenler:

- **İki şerit sekmesi.**
  - Montaj sekmesi: bileşen ekle, bağ, bileşeni taşı, doğrusal çoğaltma, bağlantı elemanları, referans geometrisi,
    malzeme listesi, patlatma görünümü.
  - Hesapla sekmesi: girişim algılama, boşluk doğrulama, delik hizalama, kütle özellikleri, ölçüm.
  - Tasarım ile denetim ayrı duruyor.
- **Bağ paneli.**
  - En üstte bir seçim kutusu var; iki öğe seçilir.
  - Bağ türleri üç sekmede:
    - Standart: çakışık, paralel, dik, teğet, eş merkezli, kilitle, mesafe, açı;
    - Gelişmiş: profil merkezi, simetrik, genişlik, yol, doğrusal bağlayıcı, sınırlı mesafe ya da açı;
    - Makine: kam, yuva, menteşe, dişli, kremayer–pinyon, vida, kardan mafsalı.
  - Mesafe ve açının değer kutuları var. Hizalama yönü iki düğmeyle değişir (aynı yön, ters yön).
  - Altta bu oturumda kurulan bağların listesi ve önizleme seçeneği var.
- **Ağaç.**
  - Her parçanın adının önünde serbestlik işareti: sabit, eksik tanımlı, fazla tanımlı.
  - Ayrı bir Bağlar klasörü var. Her satırda türün simgesi, tür ve numara, bağlanan iki parça yazar.
- **Girişim algılama.**
  - İncelenecek parçalar seçilir, Hesapla'ya basılır.
  - Sonuç listesinde her çift ve kesişim hacmi yer alır. Bir çift yok sayılabilir, sonuçlar kaydedilebilir.
  - Seçenekler: yüzey teması girişim sayılsın mı; girişen parçalar şeffaf olsun mu; girişmeyen parçalar tel kafes,
    gizli ya da şeffaf mı görünsün.
  - Sonuç yoksa "girişim yok" yazar.
- **Boşluk doğrulama** ve **delik hizalama** ayrı komutlar: seçilen parçalar arasındaki en küçük boşluk bir eşikle
  karşılaştırılır; parçalar arasında hizasız delikler bulunur.
- **Ölçüm** küçük, yüzen bir pencere:
  - simge şeridinde birim, merkez/en kısa/en uzun mesafe, XYZ, noktadan noktaya ve geçmiş var;
  - seçilen öğelerin sonucu pencerede ve görünümde etiket olarak çıkar.

**Bizde uygulanışı.**
- Şerit, ikonlarla iki grupta: tasarım (Bağla, Taşı, Sabitle, Patlat) ve denetim (Girişim, Boşluk, Ölç, Kütle).
- Bağ paneli denetçide açılır:
  - seçim kutusu iki öğeyi gösterir;
  - türler üç ikon grubunda (Standart, Gelişmiş, Makine);
  - en olası tür önerilir;
  - değer kutuları ve hizalama yönü düğmesi vardır.
- Ağaçta parça satırının başında serbestlik işareti ve ayrı bir Bağlar klasörü olur.
- Girişim ve boşluk sonuçları denetçide liste olur: tıklanınca o çift görünür, istenirse yok sayılır.
- Ölçüm görünümün köşesinde küçük bir kart olur; sonuç görünümde etiket olarak çıkar.

## Sıra

1. Sözcükler. Montaj belgesi (+ → Montaj, gezginden sürükle-bırak, Montaja ekle) zaten çalışıyor; gönderilir.
2. Ayrı montaj ortamı: şerit, Bağlar klasörlü ağaç, Dünyada dene; dünyada Hizala kalkar.
3. Montajda yüz, kenar ve eksen seçimi.
4. Bağ aracı: öneri, çözücü, serbestlik gösterimi, serbest eksende sürükleme.
5. Girişim, boşluk ve tam geçirme.
6. Cetvel, kütle ve ağırlık merkezi.
7. Bağların dünyada eklemlere dönüşmesi.

Arayüz adımlarından önce, ekran düzenini uydurmamak için kurulu bir CAD programının montaj ekranları incelenir:
bağ seçimi, bağ listesi, girişim ve ölçme pencereleri.

## Durum (5 Aralık akşam)

- 1. adım: sözcükler (test oturumu, a6304f12) ve montaj belgesi tamam.
- 2. adım tamam: montaj ortamı (Dünyada dene, gizlenen çalıştırma araçları ve sekmeler, Bağ kur başta, Sabitle,
  denetimler montajda); dünyada bağ yok; bağla aracında hedef ağaçtan seçilebilir.
- Fizik oturumu sözleşmeleri gönderdi (72bf85f8): `MateSolver`, `AssemblyFit`, `AssemblyMass`, `MatesToJoints`,
  `AssemblyInterference`, `WorldMate.PressFit`.
- Ağaçta Bağlar klasörü ve parça başına serbestlik işareti tamam (çözücü kopyada çalışır, hiçbir şey kımıldamaz).
- Fizik oturumu çekirdeği doldurdu (abfcb518): serbest eksenler, Drag, mil–delik geçme, bağdan ekleme (dişli dahil),
  gerçek ağla çakışma.
- Cetvel tamam (Ölç, M; `AssemblyMeasure`): iki yüz, eksen ya da nokta arasında mesafe, açı ve ΔX/ΔY/ΔZ; paralel
  yüzlerin ve eksenlerin aralığı, eksenin yüze yüksekliği. Çizgi ve değeri görünümde, değerler köşedeki kartta.
  Çap, yüz alanı ve montajla kaydedilen ölçü sonra.
- Parça belgeleri kendi sekmelerinde açılır; her sekme parçasını geri alma geçmişiyle tutar.
- Şerit gruplandı (kullanıcının isteği, 5 Aralık): ortadaki Dünyada dene düğmesi kalktı; montajın araçları dört
  ikon grubunda: bağla (bağ, eklem, kablo), tut ve düzenle (sabitle, desen, patlat), denetle ve ölç (çakışma,
  boşluk, delik hizası, cetvel, kütle ve ağırlık merkezi), Dünyada dene.
- Parçanın sağ tık menüsü: üstte ikonlu kısayollar, altında yalnız o parçanın bağlantıları, sonra öbür komutlar;
  görünümde de açılır. Ağaçtaki bağ satırı kendi başına seçilir; Delete bağı siler.
- Dünyada montaj tek parça (kullanıcının isteği, 5 Aralık): ağaçta tek satır, bir parçasına tıklamak bütününü
  seçer, bütün taşınır ve döner, denetçide montaj kartı (konum, Montajı aç, güncelle, kaldır); iç bağlantıları
  dünyanın ağacında yok. Dünyanın paletinde Kartlar yerine Montajlar, Parçalar yok; Oluştur ve Ekle araması da
  montaj sunar. Montaj sekmesinin simgesi montajın.
- Sırada: bağ paneli (seçim kutusu, ikonlu türler, öneri, hizalama), serbest eksende sürükleme; hazır dünya
  şablonlarının parçaları montaj olarak yeniden kurulması.

## Şablonlar yeni sisteme göre (kullanıcının isteği, 5 Aralık)

Kullanıcı: bütün şablonlar baştan, olması gereken sisteme göre kurulacak. Bugün bir dünya şablonu tek bir dünya
dosyası; cihazın parçaları dünyada tek tek duruyor. Yeni sistemde bir şablon bir projedir:

- **Montaj belgeleri:** şablondaki her cihaz (birbirine eklem, kablo, bağ ya da dişliyle bağlı parçalar; içinde kart ya
  da devre parçası olan ya da hareket eden en az iki parça) ayrı bir Montaj dosyası olur. Adı şablonun adı (tek cihaz)
  ya da cihazın ana parçasının adı (birden çok cihaz).
- **Dünya belgesi:** cihaz dışında kalanlar (zemin, masa, duvarlar, engeller, şeritler, arazi, sıvılar, kumaşlar, tek
  başına duran serbest cisimler) dünyada kalır; her Montaj dünyaya tek parça olarak, şablondaki yerinde konur ve
  dosyasına bağlı kalır.
- Cihazı olmayan fizik deneyleri (sıvı, kumaş, rüzgâr, düşen kâğıt) yalnız dünyadır.
- Devre örneklerinin içinde gömülü Montaj varsa o da ayrı Montaj belgesi olur, devresine bağlı.

Davranış aynı kalmalı: her şablonun eski dünyası ile yeni projenin dünyası aynı süre başsız koşulur ve adı aynı
nesnelerin konumları karşılaştırılır (`--fault template-split`); sapma kabul edilmez. Ardından test oturumu her şablonu
arayüzden sıfırdan bu düzende kurar ve kıyaslar (sifirdan-projeler.md).

## Test

- Servo kol ve tüm hazır projeler sıfırdan bu ortamda kurulur; sonuçlar `sifirdan-projeler.md`'ye yazılır.
- Her bağ türü için çözücü testi yazılır: iki kutu yüz yüze, mil–delik eş eksenli, açı, mesafe; fazla tanımlı bağ
  da denenir.
- Girişim testi: bilinen kesişim hacmi; boşluklu ve sıkı mil–delik çiftleri.
- `--snapshot` montaj e2e: belge oluşturma, sürükle-bırak, bağ, girişim uyarısı, dünyaya geçiş.

## Oturumlar arası iş bölümü

Kullanıcı üç oturumun birlikte çalışmasını istedi. Ayrı ayrı yapılan parçaların birbirine uymaması riski var. Bunu
önlemek için her katmanın tek bir sahibi var, katmanlar arasındaki sözleşme bu notta yazılı, birleştirmeyi ve uçtan
uca testi ana oturum yapıyor.

| Oturum | Sahip olduğu | Dosyalar |
|---|---|---|
| Ana | montaj ortamının arayüzü (şerit, Bağlar klasörlü ağaç, Dünyada dene), yüz/kenar/eksen seçimi, bağ aracı, cetvel ve girişim panelleri, metinler, birleştirme, uçtan uca test | `Studio/RobotWin.Studio/Pages/WorldPage*`, `World/WorldScene*`, `MainWindow*`, `Shell/*` |
| Fizik | çözücünün eksikleri (parça başına serbestlik, sürükleme), mil–delik geçme, mekanik bağların eklem karşılığı, çakışmanın doğrulanması | `CoreSim/src/RobotTwin.CoreSim/Sandbox/WorldMates*.cs`, `Interference.cs`, yeni `AssemblyFit.cs`, testleri |
| Test | "robot" metinlerinin montaja çevrilmesi (kod ve en.json), montaj e2e denetimi (`--fault montaj-ortam`), hazır projelerin yeni ortamda sıfırdan kurulması | `Studio/RobotWin.Studio/Lang/en.json` ilgili satırları, `MainWindow.NavCheck.cs` ve yeni e2e dosyası, `docs/gelistirici/test/` |

### Sözleşmeler (CoreSim, fizik oturumu yazar, ana oturum kullanır)

Var olanların üzerine kurulur, yeniden yazılmaz.

- `WorldMates.Solve` nesne başına serbestlik de verir: her nesnenin kalan serbestlik sayısı ve serbest eksenleri.
- `WorldMates.Drag(WorldDocument w, string objectId, Vec3 target)`: sürüklenen parça yalnız serbest eksenlerinde
  hedefe yaklaşır, bağlı parçalar yeniden çözülür.
- `AssemblyFit.Of(WorldDocument w, WorldMate concentric)`:
  - verir: `FitResult`, içinde `Kind` (Clearance, Transition, Interference), `AmountM` ve mil ile deliğin çapları;
  - `ThroughOk` (mil delikten geçiyor mu), `Reason`.
- `WorldMates.JointFor` mekanik bağların hepsini kapsar: menteşe, kızak, dişli ya da oran, motor ya da servo başlığı.
- `Interference`, bilinen kesişim hacimli testlerle doğrulanır.

### Kurallar

- Her oturum yalnız kendi dosyalarına ve kendi worktree'sine yazar. Ortak dosyalarda (en.json, CHANGELOG, yol haritası)
  yalnız kendi satırlarını ekler ve temiz rebase'ten sonra gönderir.
- Sözleşmeler önce imza ve boş gövdeyle gönderilir. Ana oturum arayüzü onlara karşı yazar, gövdeler sonra dolar.
- Ekranı (bilgisayar kullanımı) aynı anda tek bir oturum tutar. Test oturumu ekrana geçmeden önce sorar.
- Bir oturum başka bir katmanda hata bulursa düzeltmez; sahibine yazar.
