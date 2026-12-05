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
- Bağ motoru var: `CoreSim/Sandbox/WorldMates.cs`. Türleri: yüz yüze (Mate), aynı hiza (Flush), eş eksenli
  (Concentric), paralel, dik, mesafe, açı, sınırlı mesafe, sınırlı açı, simetrik, genişlik. Arayüzü dünya sayfasında
  "Hizala" aracı (`Pages/WorldPage.Mates.cs`).
- Eklem aracı (B): gövdeye sabitle, menteşe, kızak, servo başlığına ya da mile tak (`Pages/WorldPage.CableTable.cs`).
- Nesnenin kendi döndürme noktası var (`cap-nokta`).
- Girişim yalnız kutularla bakılıyor (`ModelPage.Interpenetrating`): gerçek geometriyle değil; boşluk ve geçme yok.
- Ölçme yalnız parça sayfasında var; iki parça arasında ölçülemiyor.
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
| Fizik | bağ çözücü, serbestlik sayımı, bağdan ekleme dönüşüm, gerçek geometriyle girişim, mil–delik boşluğu, kütle ve ağırlık merkezi | `CoreSim/src/RobotTwin.CoreSim/Sandbox/WorldMates*.cs` ve yeni `Assembly*.cs`, testleri |
| Test | "robot" metinlerinin montaja çevrilmesi (kod ve en.json), montaj e2e denetimi (`--fault montaj-ortam`), hazır projelerin yeni ortamda sıfırdan kurulması | `Studio/RobotWin.Studio/Lang/en.json` ilgili satırları, `MainWindow.NavCheck.cs` ve yeni e2e dosyası, `docs/gelistirici/test/` |

### Sözleşmeler (CoreSim, fizik oturumu yazar, ana oturum kullanır)

- `MateSolver.Solve(WorldDocument w, ISet<string>? fixedIds = null)`:
  - verir: `MateSolveResult`;
  - `Solved` (bool); her bağ için `MateState` (Satisfied, Unsolved, OverDefined) ve artık hata;
  - her nesne için serbestlik sayısı ve serbest eksenleri.
  - Nesnelerin konumunu yerinde değiştirir.
- `MateSolver.Drag(WorldDocument w, string objectId, Vec3 targetPoint)`: sürüklenen parçayı yalnız serbest eksenlerinde
  hedefe yaklaştırır, bağlı parçaları da çözer.
- `AssemblyInterference.Find(WorldDocument w, AssemblyGeometry geometry)`: `InterferencePair` listesi verir.
  - Her çift: `A`, `B`, `VolumeM3`, kesişim kutusu.
  - "Bilerek sıkı" işaretli bağların çiftleri atlanır.
- `AssemblyFit.Of(WorldDocument w, WorldMate concentric)`:
  - verir: `FitResult`, içinde `Kind` (Clearance, Transition, Interference), `AmountM` ve mil ile deliğin çapları;
  - `ThroughOk` (mil delikten geçiyor mu), `Reason`.
- `MatesToJoints.Convert(WorldDocument montaj)`: montaj dünyaya konarken bağları eklemlere çevirir (tablo yukarıda).
  `WorldRobots.Place` bunu çağırır.
- `AssemblyMass.Of(WorldDocument w)`: toplam kütle, ağırlık merkezi, eylemsizlik.

### Kurallar

- Her oturum yalnız kendi dosyalarına ve kendi worktree'sine yazar. Ortak dosyalarda (en.json, CHANGELOG, yol haritası)
  yalnız kendi satırlarını ekler ve temiz rebase'ten sonra gönderir.
- Sözleşmeler önce imza ve boş gövdeyle gönderilir. Ana oturum arayüzü onlara karşı yazar, gövdeler sonra dolar.
- Ekranı (bilgisayar kullanımı) aynı anda tek bir oturum tutar. Test oturumu ekrana geçmeden önce sorar.
- Bir oturum başka bir katmanda hata bulursa düzeltmez; sahibine yazar.
