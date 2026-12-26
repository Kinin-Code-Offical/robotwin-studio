# Yan yana adım: mekanik, devre ve yazılımla aynı anda (`per-alt`)

Durum: üç şerit yazıldı (24 Aralık 2026): gövdeler, halatlar ve devre aynı anda. Uygulamada açık gelir (çalıştır düğmesinin okunda **Gövdeler ayrı çekirdekte**), başsız koşuda ve API'de istenince. Yol haritası maddesi: `per-alt` (0.16, P1).

## Ölçüm

Bir dünyanın bir milisaniyesi bugün sırayla koşuyor: kartların yazılımı ve devre 50 µs'lik dilimlerle (birbirini bekleyen bir
zincir), sonra mekanik (fizik planının bütün işleçleri), sonra algılayıcılar. Başsız koşuda, yazılım ve devre açıkken, 53 gövdeli
araçta (18 Aralık, `82d4925f`), 1,2 s'lik yarım gaz dönüşünde:

| Pay | Süre |
|---|---|
| Yazılım | 0,07 s |
| Devre (1 kHz PWM) | 0,58 s |
| Gövdeler | 0,35–0,41 s |
| Isı ve kalan | 0,03 s |
| Toplam | 1,07–1,10 s (1,09–1,12×) |

364 gövdeli dünyada aynı evre: devre 0,80 s, gövdeler 0,85 s, ısı 0,13 s; toplam 2,27 s (0,53×). İki büyük pay ayrı
çekirdeklerde koşsa evre, ikisinin büyüğü kadar sürer: 1,09 s yerine yaklaşık 0,70 s, 2,27 s yerine yaklaşık 1,3 s. 7 Aralık'taki
ölçüm de aynıydı (servo kolda 871 → yaklaşık 440 ms/s).

Zincirin içinde kazanç yok: kartın bir sonraki dilimini mekanikle aynı anda koşmak bit bit aynı sonucu verir ama %1,5 kazandırır
(7 Aralık). Kazanç mekaniğin bütün adımını devre ve yazılımın **sonraki** milisaniyesiyle aynı anda koşmakta.

## Neyi değiştirir

Bugün k. milisaniyenin mekaniği bitmeden k+1. milisaniyenin devresi başlamaz: motorun yük torku, servonun ölçülen açısı,
basılan anahtar, ultrasonik uzaklık, parçanın sıcaklığı devreye aynı milisaniyenin sonunda ulaşır. Yan yana adımda devre k+1'i
koşarken mekanik k hâlâ koşuyor olur; mekaniğin devreye yazdıkları bir milisaniye geç ulaşır. Sonuçlar değişir (bir milisaniyelik
gecikme; gerçek bir kodlayıcının ya da ADC'nin gecikmesi mertebesinde), ama koşu belirlenimci kalır: birleşme noktası sabittir,
iş parçacıklarının zamanlamasına bağlı hiçbir şey yoktur.

Bu yüzden bir seçenektir, kapalıyken her şey bugünkü sırayla ve bit bit aynı koşar. İlk olarak hızlı kipin (`h13`) içinde açılır;
altın izler ve doğrulama sayfaları kapalı haliyle korunur.

## Nasıl

Fizik planının işleçleri devreye neyle dokunduklarını zaten bildiriyor (`StateField.Circuit` okur, `StateField.CircuitInput`
yazar). Bugünkü bildirimlere göre devreyi okuyanlar: `sources`, `actuators`, `ready-parts`, `machines`, `gas`, `coils`,
`induction`, `valves`, `pumps`, `resonance`, `field`, `cables`, `thermal`, `interactions`; devreye yazanlar: `switches`,
`machines`, `induction`, `cables`, `feedback`, `thermal`. Ağır işleçlerin çoğu devreye hiç dokunmuyor: `bodies`, `liquids`,
`flex`, `cloths`.

Adım üç bölüme ayrılır; sıra planın sırasıdır, yalnızca nerede koştukları değişir:

1. **Önce** (ana iş parçacığı, devrenin k. milisaniyesi bittikten sonra): plandaki ilk ağır işlece kadar olan işleçler. Devreyi
   okurlar, sürücüleri ve kuvvetleri kurarlar; devreye yazdıkları bugünkü gibi hemen yazılır.
2. **Ağır** (işçi iş parçacığı): devreye dokunmayan ardışık işleçler (`liquids`, `bodies` ve aralarındakiler; ilk sürümde
   yalnız bunlar). Bu sırada ana iş parçacığı devrenin ve yazılımın k+1. milisaniyesini koşar.
3. **Sonra** (ana iş parçacığı, ikisi de bitince): kalan işleçler (`cables`, `feedback`, `thermal`, algılayıcılar, betikler).
   Devreyi k+1'in sonundaki haliyle okurlar; yazdıkları k+2. milisaniyede görülür.

Bir `Step(dt)` çağrısı dönmeden son ağır bölüm birleştirilir ve "sonra" bölümü koşar: çağıranın gördüğü durum tamdır. Çağrı
başına ilk milisaniyenin yanında koşacak mekanik yoktur; 50 ms'lik çağrıda kayıp %2, birer milisaniyelik çağrılarda kazanç olmaz.

Ağır bölüm koşarken ana iş parçacığının gövdelere dokunduğu yerler birleşme noktasına alınır:

- **Radyo ve kızılötesi** (`BeforeCircuit` içinde, görüş hattı için sahneye ışın atıyor): son birleşmedeki konumlarla.
- **Algılama** (IMU okumaları, `Sensing.Advance`): "sonra" bölümünün sonunda.
- **Olaylar**: ağır bölümde doğan fizik olayları bir kuyruğa girer, birleşmede sırayla verilir.
- **İşleç süreleri** (`OperatorCosts`, bayt sayımı): işçi iş parçacığının kendi sayacıyla.
- **`WorkTeam`**: gövdelerin adaları ile devrenin şeritleri aynı takımı aynı anda isteyebilir; ikinci isteyen bugün işi kendi
  iş parçacığında yapar. Ölçülecek; gerekirse iki ayrı takım.

## Güvence

- Ağır bölüm boyunca işleçlerin devreye ulaştığı alan (`_stepSim`) boştur: bildirmeden devreye dokunan bir işleç ilk testte
  düşer. Ayrıca bir test, kaynağında devreye dokunan her işlecin bunu bildirdiğini denetler.
- Seçenek kapalıyken 51 örnek dünya 2000 adımda bit bit aynı kalır (bugünkü karşılaştırma).
- Seçenek açıkken aynı dünya iki kez koşunca bit bit aynı çıkar (belirlenim), 1 ve 16 iş parçacığında da.
- Seçenek açık ve kapalı sonuçlar arasındaki fark ölçülür ve yazılır: araçta hız, dönüş ve duruş; servo kolda konum; PID'li
  bir örnekte kapalı çevrimin oturması. Bir milisaniyelik gecikmenin beklenen etkisinden büyük fark hata sayılır.
- Uygulamanın dünya oturumu (`WorldSession`) alt sistemleri ayrı bağlıyor: aynı bölme orada da yapılır ve başsız koşuyla aynı
  sonuç verdiği test edilir.

## Sıra

1. Planı üç bölüme ayıran ve bölümleri bugünkü gibi art arda koşan düzenleme (davranış değişmez; bit bit aynı).
2. Ana iş parçacığının gövdelere dokunduğu yerler birleşme noktasına (radyo, algılama, olaylar); hâlâ art arda.
3. Seçenek: ağır bölüm işçi iş parçacığında. Belirlenim ve fark testleri.
4. Ölçüm: 53 ve 364 gövdeli dünyalarda evreler; servo kol; mini dron. Kazanç ölçülen payların büyüğüne inmiyorsa nedenine bakılır.
5. Uygulama oturumu, seçeneğin hızlı kipe bağlanması, kılavuz ve API (`sim.options`).
6. Sonraki adım, ayrı ölçümle: kabloların ve ısının ağır kısımlarını da ana iş parçacığından almak.

## İlk sürümde ölçülen (18 Aralık)

Yazılan: sıranın 1–3. adımları, başsız koşuda (`RunnerOptions.SideBySide`, `sim.mode` `side_by_side`). Ağır bölüm yalnız
`Scene.Step`; `bodies` işlecinin kalanı (indüksiyon, kırılma, kırılan kartlar, duran temaslar) ve sonraki işleçler birleşmede
koşuyor. Radyonun parçaları son tam adımdaki yerleriyle okunuyor; gövdeleri okuyan algılayıcılar (çizgi, lidar, GPS, IMU, pusula,
kodlayıcı) ve algılayıcı ışınları adımın bitmesini bekliyor, böyle bir dünyada kazanç olmaz.

Art arda, aynı yük altında ölçüldü (makinede başka oturumların işleri koşarken; sıralı koşu o gün sessiz makinede 1,09 s idi):

| Dünya, evre | Sırayla | Yan yana |
|---|---|---|
| 53 gövde, boşta (2 s) | 0,67 s | 0,59 s |
| 53 gövde, tam gaz (1,5 s) | 0,80 s | 0,67 s |
| 53 gövde, yarım gaz sağa / sola (1,2 s) | 1,38 s / 1,41 s | 1,02 s / 0,94 s |
| 53 gövde, gaz 0 (2 s) | 1,18 s | 0,94 s |
| 364 gövde, halat kablolar, boşta (2 s) | 2,16 s | 1,41 s |
| 364 gövde, tam gaz (1,5 s) | 2,82 s | 2,15 s |
| 364 gövde, yarım gaz sağa / sola (1,2 s) | 3,07 s / 2,98 s | 2,13 s / 2,19 s |
| 364 gövde, gaz 0 (2 s) | 3,01 s | 3,13 s |

- İki yan yana koşu gövdenin konumunu 16 haneye kadar aynı veriyor; kapalıyken 51 örnek dünya 2000 adımda bit bit aynı.
- Sırayla koşuya göre fark: motorun döndürdüğü teker 11 rad'da 0,75 µrad ayrı. Araçta 6,4 s'lik sürüşün sonunda yön 3° ayrı
  (−92° / −89°): dönerken lastiğin tutunması kaotik, bir milisaniyelik gecikme oraya büyüyerek ulaşıyor.
- Gövdelerin adımı kendi iş takımıyla koşuyor (çekirdeklerin yarısı): ortak takımda gövdelerin adaları ile devrenin şeritleri
  birbirinin geçişinin bitmesini bekliyordu (milisaniyelik bekleyişlerle), gövde adımı %44 uzuyordu ve dönüşler 1,15 s / 1,03 s
  sürüyordu. Takımın seçimi sonucu değiştirmiyor (konum aynı 16 hane). 364 gövdeli dünyanın satırları ortak takımla ölçüldü.
- 364 gövdeli dünyanın gaz 0 evresi kazanmıyor: durduktan sonra takımların tutulması bir milisaniyelik gecikmeyle farklı
  oturuyor (2 tutulan, sırayla 10).

## Halatlar ve parça sınırı (19 Aralık)

Kablolar düzeldikten sonra (bkz. `kablo-ve-carpisma-secenekleri.md`) arabanın sürüşünde üç pay kaldı: devre, gövdeler, halatlar.
Yan yana adımda halatlar hâlâ çağıranın iş parçacığındaydı, uygulamada ise kazanç ölçülenden çok küçük çıkıyordu (×0,76 → ×0,83).

- `[yan-kablo]` Halatların kendi adımları gövdelerin adımının hemen ardından, aynı iş parçacığında atılır
  (`StepRopesAhead`): her halat gövdeleri yalnız okur; gövdelere verdiği kuvvetler ve çektiği fişler planın kendi sırasında
  (`StepCables`) verilir, halatlar çekirdeklere dağıtılırken olduğu gibi. Çizen, halatın son verilişteki noktalarını okur
  (`CableRope.Shown`).
- `[yan-parca]` Uygulamada simülasyon iş parçacığı kilidi en çok 2 ms'lik parçalar hâlinde tutar; bir parça bir iki dilimdir ve
  her parçanın sonunda gövdelerin adımı bekleniyordu: dilimlerin en çok yarısı devreyle yan yana koşuyordu. Artık parça sonunda
  beklenmez; kilidi sonra kim alırsa (arayüz, API) önce onu bitirir (`ISimThreadWork.SettleUnderGate`), iş parçacığının kendi
  sonraki parçası da öyle. Karenin çizdiği duruşlar için yalnız gövdelerin adımı beklenir.

Ölçüm (54 parçalı araba, 25 halat, yazılım ve devre açık; gerçek zamanın katı):

| Evre (başsız) | Sırayla | Yan yana (önce) | Yan yana (halatlarla) |
|---|---|---|---|
| Boşta | 3,65 | 3,79 | 4,20 |
| Tam gaz | 1,39 | 1,41 | 1,54 |
| Yarım gaz, dönüş | 0,86–0,89 | 1,03–1,07 | 1,39–1,43 |
| Gaz bırakıldı | 1,36 | 1,65 | 1,82 |

Uygulamada sürüş çevrimi: sırayla ×0,76; yan yana ×0,83 → ×0,90. Uygulamada her çözücü başsız koşudakinden 1,3–1,45 kat yavaş
(çizim aynı işlemcide); kalan fark orada. İki yan yana koşu halatlarıyla birlikte bit bit aynı (`SideBySideTests`).

## Yalnız halatlar devrenin yanında (20 Aralık 2026) — tasarım

**Ölçüm (`263d06d3`, araba, uygulamanın sürüş tezgâhı, sırayla adım, ×0,85).** Simüle saniye başına: katı cisimler 377 ms,
devre 324 ms, kablolar 264–286 ms, yazılım 62 ms, ısı 23 ms. Gövdelerin yan yana adımı (yukarıdaki) hızı ×0,95'e çıkarıyor
ama arayüzün kilidi tutmasını 26'dan 107–125 ms/s'ye, takılmayı dakikada 27'den 52'ye çıkarıyor: her kare havadaki gövde
adımını kilit altında bitirmek zorunda (0,3 ms'ye kadar bekleyiş). Varsayılan yapılmadı.

**Öneri.** Planı gövdelerde değil kablo işlecinde böl: gövdeler sırayla adımlanır ve durur; halatların adımı
(`StepRopesAhead`, bugün gövde adımının ardından aynı görevde koşan kısım) ayrı bir göreve bırakılır ve çağıran, devrenin ve
yazılımın sonraki dilimleriyle devam eder. Planın kablodan sonraki işleçleri (alan, indüksiyon, ısı, …: halat noktalarını
okuyorlar) bugünkü yan yana adımdaki gibi birleşme anına kalır; birleşme (`Finish`) sonraki adım vadesi geldiğinde ya da
biri dünyayı kilit altında okumak istediğinde olur ve plan kablo işlecinin kendisinden sürer (`StepCables` ileride atılmış
adımı görüp ittirmeleri, fiş çıkmalarını ve temas dirençlerini sırayla teslim eder).

**Neden örtüşür.** ESP32'li dünyada dilim 100 µs, gövde adımı 0,5 ms: iki gövde adımı arasında beş dilim devre ve yazılım
var (duvar saatiyle ~190 µs); bir halat adımı ~130 µs. Halatların 264 ms/s'sinin hemen hepsi kritik yoldan çıkar; beklenen
hız ×1,1–1,2.

**Neyi değiştirir.** Halatların gövdelere ittirmesi bugünkü gibi bir sonraki gövde adımından önce verilir (gövdeler için
sıra aynı). Fişteki temas direnci ve çıkan fiş devreye bir adım geç ulaşır (yan yana adımdaki gecikmenin aynısı; koşu aynı
ölçüde yinelenebilir). Kablodan sonraki işleçlerin devreye verdikleri de bir adım geç.

**Okuyanlar.** Gövdeler havada değildir: `WaitBodies` / `Settled` bu kipte beklemez (algılayıcılar her dilimde gövdeyi
okuyabilir, örtüşme kaybolmaz). Halatı okuyan (`CablePoints`, yayımlanan teller) havadayken `Shown` kopyasını alır
(`RopesRunning`). Kare artık telleri yayımlanan durumdan çizdiği için halatı beklemez; kilit altında dünyaya dokunan herkes
bugünkü gibi önce `Finish` eder (en çok bir halat adımı kadar bekleyiş, 0,13 ms).

**Seçenek.** `WorldPhysics.RopesBeside`, `RunnerOptions.RopesBeside`, API `sim.mode` `ropes_beside`. `SideBySide` açıkken o
geçerli (halatlar gövdelerle birlikte gider). Önce kapalı gelir; iki koşunun bit bit aynılığı, sırayla koşuya yakınlığı ve
bütün şablonlarda deneme geçtikten sonra uygulamada varsayılan açılır.

**Kabul.** Arabada sürüş tezgâhı ×1,0 ve üstü; kilit tutma ve takılma sırayla adımdakinden kötü değil; `SideBySideTests`
kalıbıyla iki koşu bit bit aynı, teller sırayla koşudakinin onda bir milimetresi içinde.

### Yapıldı ve ölçüldü (20 Aralık, aynı gün)

Motor, koşucu ve API yazıldı (`WorldPhysics.RopesBeside`, `RunnerOptions.RopesBeside`, `sim.mode` `ropes_beside`); testler:
`SideBySideTests.TheRopesAloneAreSteppedBesideTheCircuit` (üç dünya: 400 adımın 400'ü devrenin yanında, iki koşu bit bit aynı,
teller sırayla koşudakinden en çok 1,3 µm, gövdeler 0,2 µm; gövde kipi ikisi açıkken geçerli).

Uygulamada ilk ölçüm ×0,88–0,93'te kaldı: kare her seferinde havadaki halatları kilit altında bitiriyordu (kilit tutma
27 → 68–74 ms/s). İki değişiklikle giderildi: kare kilidi yalnız okumak için alıyor (`SimThread.HoldToRead`: yalnız halatlar
havadayken bitirmez; içinde dünyayı değiştirecek olan önce `SettleNow` der, içinde `Hold()` ile alınan kilit bunu kendisi
yapar; elle çekme ve arazi fırçası sırasında kare eskisi gibi tam kilit alır) ve radyo katmanının kare içindeki kendi kilidi de
okuma kilidi oldu (tezgâhın `tutan` satırı kare içinde kimin bitirdiğini adıyla gösterdi: `RadioOverlay.Take`, saniyede 162
kez, 25 ms/s).

| Araba, sürüş tezgâhı (sırayla ikişer koşu, aynı makine durumu) | Sırayla | Halatlar yanında |
|---|---|---|
| Gerçek zamanın katı | 0,81 / 0,81 | 0,95 / 0,93 |
| Arayüzün kilidi tutması | 27–29 ms/s | 32 ms/s |
| Takılma (dakikada) | 40 / 40 | 22 / 32 |
| En büyük sıçrama | 7,4 / 6,1 ms | 3,9 / 3,2 ms |

Uygulamada açık gelir (çalıştır düğmesinin oku: **Kablolar ayrı çekirdekte**); başsız koşuda ve API'de istenince.

## Isıl görüşlerin atışı adımlara yayılır (20 Aralık 2026) — tasarım

**Ölçüm (`1797820a`, araba, uygulamanın sürüş tezgâhı).** Çöp toplayıcının duruşları kalktıktan sonra bir sürüşün 20 ms'yi
geçen duruşlarının hepsi ısıl görüş atışı: uzun sürüşte dakikada 33–35 atış, her biri tek bir adımın içinde 8–20 ms
(parça kümesi değişince tam atış 20–32 ms). Tezgâhın `takılmalar` satırı dakikadaki 47–71 geç karenin 23–28'ini bu
adımları bekleyen karelere yazıyor (kare, kilidi adım bitene dek alamıyor). Bir atışın bileşimi: 14 ılık parçanın
53 440 ışınından 17–20 bini yeniden atılıyor, 34–36 bini soruluyor (`[gorus-artimli]`); yeniden atılanların üçte ikisi
direksiyonla dönen iki ön aks parçasının gövdeye bakan ışınları (her atışta 2 × 5760). İş 16 çekirdekte toplam ~100 ms
işlemci süresi; adımın geri kalanı o sırada bekliyor.

**Öneri.** Atışı tek adımda bitirmek yerine izleyen adımlara yay: görüşlerin yeniden atılması gerektiği adımda (t₀)
gövdelerin pozları ve ışın ağacı bir kez alınır (anlık görüntü); ışınlar, yüzlerin ızgara sıralarına bölünmüş iş
parçaları olarak, sonraki adımların her birinde payına düşen kadarıyla (ekibin çekirdeklerinde) atılır; sonuç
t₀ + `ViewLag` (50 ms simülasyon süresi) anında uygulanır. Görüşler zaten yarım saniyede bir atılıyor
(`ViewRecast`); 50 ms daha eski olmaları, aralarında bir kelvinin altında fark olan parçaların alışverişinde
ölçülemez. Arka plan görevi yok: bütün iş koşunun kendi iş parçacığında, adımlar arasında yapılır; kırılma ya da
parça eklenmesi gibi yapısal bir değişiklikle yarışacak bir okuyucu kalmaz.

- **Anlık görüntü.** `PhysicsScene.BodyRays` kurulurken her gövdenin pozunu kendine alır ve ışını o pozla sınar
  (bugün canlı pozu okuyor; aynı adımda kullanıldığı için fark yoktu). `RaysOfFace`, `CellOf` ve `FaceOf` gövde
  pozunu `_viewPoses`'tan (t₀) okur.
- **İş parçası.** (yüz, ızgara sırası): en çok 6 × 32 = 192 ışın, bir milisaniyenin altında. Işınların sonuçları
  sayfalarındaki kendi yerlerine yazılır; sıra ve adım sayısı sonucu değiştirmez. Toplama (`Take`) ve birleştirme
  (`MergeViews`) uygulanma anında, bugünkü sırayla yapılır: sonuç, aynı anlık görüntüden tek adımda atılanla bit bit
  aynıdır.
- **Pay.** Geçen sürenin `ViewLag`'e oranı kadar iş parçası bitmiş olur (adım boyundan bağımsız); `ViewLag` dolduğunda
  kalan ne varsa biter ve sonuç uygulanır. Başsız koşu ile uygulama aynı adımda aynı sonucu uygular.
- **Eşzamanlı kalanlar.** İlk atış (henüz görüş yokken) ve `ViewsInFull` sınama anahtarı bugünkü gibi tek adımda.
  Atış sürerken yeni ılınan parçaların ışın eklemesi (`newcomers`) uygulanmanın ardına kalır.
- **Yarıda kalan atış.** Isıl düğümler yeniden kurulursa (kırılma, parça ekleme/çıkarma), koşu durur ya da durum geri
  yüklenirse süren atış bırakılır ve sıradaki atış tam yapılır (sayfalar yarım yazılmış olabilir).

**Güvence.** (1) Yayılan atışın uyguladığı görüşler, aynı t₀ pozlarından tek adımda atılanlarla bit bit aynı
(`RadiationExchangeTests`, yeni sınama; anahtar: `ViewsSpread`). (2) Adım boyu 1 ms ve 0,25 ms ile aynı anda aynı
görüşler uygulanır. (3) Isı alışverişinin enerji defteri değişmez; hareketli ılık parçası olan altın izler ve
doğrulama satırları yeniden ölçülür (görüşler 50 ms geç yenilendiği için küçük kayma beklenir, tablolar farkı
yazarsa güncellenir). (4) Sürüş tezgâhında ≥ 20 ms duruşlar ve `takılmalar` satırındaki kilit beklemeleri.

**Beklenen.** Atışın işi aynı kalır (koşu yavaşlamaz, hızlanmaz); 8–32 ms'lik tek dilim 50 adıma bölünür
(adım başına ~0,2–0,4 ms). Sürüşte 20 ms'yi geçen duruş kalmaması, kilit beklemesinden geç karelerin dakikada
23–28'den birkaça inmesi beklenir.

### Yapıldı ve ölçüldü (20 Aralık, aynı gün)

İş parçası bir yüz satırı yerine ızgaranın bir noktası oldu (32 ışın): satır başına iş 192 ışınken bir adımın payı sekiz
parçaya iniyor ve en yavaşı kadar sürüyordu (ısının payı simüle saniye başına 23'ten 40 ms'ye çıkmıştı). Paylar her fizik
adımında `StepThermal`'den atılıyor, sonuç ısının `ViewLag` sonrasındaki adımında uygulanıyor. Yeni ılınan parçaların ışınları da
yayılıyor; koşunun ilk atışı tek adımda. Sessiz makinede önceki yapıyla sırayla, 60 s sürüş:

| | Önce | Sonra |
|---|---|---|
| Isı için ≥ 20 ms duruş | 3–4 | 1 (ilk atış) |
| Kilidi bekleyen geç kare | 20–25 | 2–4 |
| Geç kare (dakikada) | 35–58 | 18–37 |
| Isının payı (ms / simüle s) | 29–30 | 33–34 |
| Gerçek zamanın katı | ×0,89–0,90 | ×0,90–0,91 |

Yayılan atış ile aynı atışın tek adımda atılıp aynı süre tutulması bit bit aynı görüşleri veriyor (kayan panjurla); bir
doğrulama satırı son hanesinde oynadı (`heat.radiation-10`, 6707,1 → 6707,2 mW).

## Üç şerit: gövdeler, halatlar ve devre aynı anda (24 Aralık 2026) — tasarım

**Ölçüm (`377194bea`, araba, tam gaz ve dönüş, başsız).** Simüle saniye başına: gövdeler 460–500 ms, devre ile yazılım
240–290 ms, halatlar 190–260 ms, ısı ve kalan 60 ms. Halatlar devrenin yanındayken yol gövdeler + devre (×1,15–1,33);
gövdeler devrenin yanındayken halatlar onların ardından koştuğu için yol gövdeler + halatlar (×1,07–1,34). Üçü ayrı
çekirdekte koşarsa yol en uzunu kadardır: gövdeler ve kalan, beklenen ×1,7–1,8.

**Engel.** Halat, gövdelerin adımın sonundaki yerine göre çözülür; gövdeler aynı anda adımlanırken o yer daha yok. Kaba
denemede (gövdeleri hareket ederken okuyarak) halatların payı 220'den 600–1000 ms'ye çıktı: gövdesiyle taşınan teller
taşınamaz oldu, her adımda yeniden çözüldü.

**Öneri.** Halatlar gövdeleri adımın başında alınmış bir görüntüden okur: her gövdenin yeri ve dönüşü, o anki hızıyla adımın
sonuna götürülmüş olarak (`SceneBody.Seen`, `PhysicsScene.SeeBodies(ahead)`). Hata ivme × adım²: 10 m/s²'de 10 µm. Halat
bulunduğu yeri de çizilirken bu kadar kaçırır; bir adım geride kalsaydı 2 m/s'lik arabada fiş telinden 2 mm ayrı dururdu.

- Halatın gövdelere verdiği kuvvet, çıkan fiş ve lehimin çözücüye bıraktığı çekiş (`SceneTether`) birleşmede verilir.
  Çözücü adımın içinde çekişi okuduğu için halat onu da saklar, birleşmede yazar.
- Aynı görüntüde: hangi gövdeler birbirine kaynaklı (çözücü grupları adımın başında yeniden kuruyor) ve sahnenin saati.
- Sırayla koşuda görüntü o anki yerdir (`ahead` = 0): sonuç bit bit bugünkü.
- Tekerin altında çöken zeminde (`toprak`) arazi gövdelerin adımında değişir: böyle bir dünyada halatlar bugünkü gibi
  gövdelerin ardından koşar.
- Üç şeridin üç ayrı takımı olur (devre: ortak takım; gövdeler; halatlar); toplam çekirdek sayısını geçmez.

**Kuvvetin bir adım gecikmesi.** Sırayla koşuda k. adımın halatı gövdelerin k. adım sonundaki yerini görür, itişi k+1'de
verilir. Üç şeritte itiş yine k+1'de verilir; eksik olan yalnız k. adımın ivmesidir. Hafif parçada (telin ucundaki LED)
bunun sarsıntı doğurmadığı ayrıca sınanır.

**Kabul.** Kapalıyken altın izler ve kıyas dünyaları bit bit aynı. Açıkken: iki koşu bit bit aynı; teller sırayla koşudakinin
onda bir milimetresi içinde; hafif parçalar (0,4 g LED, üç tel) sırayla koşudan çok sarsılmaz; arabada başsız ×1,5 ve üstü,
uygulamanın sürüş tezgâhında geç kare artmaz.

### Yapıldı ve ölçüldü (24 Aralık, aynı gün)

**Bir adım geç kalan bağ her parçada zararsız değil.** Tasarımın "sarsıntı doğurmadığı sınanır" dediği iki yer bozuk çıktı:

- *Hafif parça.* Telin ucundaki 0,4 g'lık LED'i tutan yay, parçanın kütlesine göre sert: itiş bir adım geç gelince parça
  sallanıp duruyor. Halatın bir uçta istediği hız değişiminin parçanın verebileceğine oranı 0,42'yi geçince sarsıntı başlıyor;
  0,25'in üstündeki halatlar gövdelerin ardından koşar (`PartRopes`, `AnswersFrom`), kalanı onlarla birlikte.
- *Adım motoru.* Rotorun açısı devreye bir adım eski ulaşınca 300 Hz'lik salınımı besleniyor ve motor adım kaybediyor: z
  ekseni 160,53 yerine −1,42 adım attı. Rotor artık kendi hızıyla devrenin bulunduğu ana götürülüyor (`Stepper.Drive`,
  `_circuitAhead`): 160,54 adım. Kusur, seçenek açılan önceki sürümlerde de vardı.

**Kısa adım ayrı çekirdeğe verilmez.** Bir işi vermek ve geri almak 20–40 µs tutuyor; on parçalı arabada (134 → 182 ms/s) ve
hidrolik preste (×0,46) işin kendisinden pahalıydı. Her parçanın süresi izlenir, kazancı 60 µs'yi geçmeyen adımı çağıran kendisi
atar. Kim atarsa atsın adım aynıdır: hepsi şeritte, hepsi çağıranda ve motorun seçtiği gibi koşulan üç koşu bit bit aynı.

**Kare yarım adım beklemez.** Kare geldiğinde bir adım havadaysa kilidi alan onu bitirmek zorundaydı. Vadesi gelen adım, kare
bekliyorsa iki adımın arasında tutulur (`HoldBetween`, `StepOwed`, `Go`): kare bütün bir adım bulur, koşu değişmez.

**Her dilimde bakan, bütün adım bulur.** Kayıt, gövdeleri izleyen sanal algılayıcı (IMU, tekerlek ölçümü) ve ROS bağı her
dilimin sonunda gövdeleri okuyor; onlar bağlıyken adımlar sırayla atılır (`SimRunner.Sampled`), bırakınca şeritler geri gelir
(25 Aralık'tan beri yalnız `Sliced` olayını dinleyen dış bir konak için; ötekiler adımın sonunda çağrılır, bkz. son bölüm).

**Kimse ötekinin yazdığını okumaz; bu, zamanlamaya bağlı olmadan sınanır.** Uygulama ile koşucunun eşitlik denetimi 49 dünyadan
ikisinde (mini dron, su altı aracı) her koşuda başka sonuç verdi: telleri pervane dairesinin dışında tutan kural pervanenin yerini
görüntüden değil, o sırada adımlanan gövdeden okuyordu (`KeepOutPush`). İki koşuyu karşılaştıran sınamalar iş parçacıkları aynı
hızda gittikçe geçiyordu. Artık bir kip şeritleri en sona bırakıyor (`LanesLast`: iş, beklenince yapılır; önce gövdeler, sonra
halatlar) ve sonucun, her işi hemen ve önce halatları yapan koşuyla bit bit aynı olması isteniyor
(`NoPartOfAStepReadsWhatAnotherWrites`, yavaş biçimi bütün hazır dünyalarda).

**Şerit sayısı sınırlı.** Uyanık bekleyen iş parçacığı boş çekirdek varken işe yarar. Bir süreçte aynı anda en çok üç şerit
(büyük makinede çekirdeklerin dörtte biri) verilir; bulamayan işini kendisi görür: çok oturumlu bir sunucuda her dünyanın üç
iş parçacığı uyanık beklemesin diye. Öncelikleri çağıranınkidir.

| Araba (54 parça, 25 halat), sırayla ikişer koşu | Halatlar yanında | Üç şerit |
|---|---|---|
| Başsız, sürüş (gerçek zamanın katı) | 1,24–1,64 | 1,80–2,34 |
| Uygulama, gerçek zaman hedefiyle | 0,86–0,92 | 0,99 |
| Uygulama, üç kat hız istenince (tavan) | 0,87–0,92 | 1,30–1,31 |
| Uygulama, geç kare (gerçek zaman / üç kat) | 4–6 / 9–14 | 3–4 / 7–8 |

Başka işlerle meşgul makinede aynı sürüş 0,79–0,85 yerine 0,96–0,99, tavanı 0,78 yerine 1,16–1,31. Öteki hazır dünyaların çoğu
aynı (gürültü içinde); servo kol ×1,43, toprak alanı ×1,55, kapalı gezgin ×1,21. Sırayla koşuya uzaklık 1,5 s
sonunda arabada 0,39 mm, planörde 0,22 mm, servo kolda 0,13 mm, çizgi izleyende 0,03 mm, kalanlarda 0,01 mm'nin altında.
Kaotik dünyalar (pervanesi bir engele çarpan su altı aracı) sırayla koşarken bir nanometrelik itmeyle de aynı ölçüde ayrılıyor.

## Üç şeritten sonra sürüşün kalan maliyeti (24 Aralık 2026)

Arabanın bir saniyesi, şeritlerin zaman çizelgesiyle (1000 adım/s, sürücü yüksek öncelikte, ms):

| | Duvar | Gövdeler | Halatlar | Devre + yazılım | Sırayla kalan |
|---|---|---|---|---|---|
| Tam gaz | ~530 | 415–425 | ~220 | ~220 | 90–150 |
| Yarım gaz, dönüş | ~465 (önce ~550) | ~325 | ~225 | ~320 (önce ~440) | ~90 |
| Duran | ~390 | 205–235 | ~185 | ~215 | ~65 |

**Darbe payı ayağın kendisinden okunur ([darbe-payi]).** Ortalamalı sürücü girişindeki PWM'in kenarlarını 2 ms'lik süzgeçten
geçiriyordu: 1 kHz'de pay her darbede beslemenin onda biri kadar inip çıkıyor, motorun akımı da onunla. Bu salınım ne ortalamanın
(ortalamada darbe yoktur) ne gerçeğin; devre de onu izlemek için adımını kısaltıyor ve geri alıyordu. Pay artık girişi süren
ayağın görev oranı × yüksekken okunan + kalanı × alçakken okunan (`AveragedPwmDriver.ShareHigh`; ayak, 1 kΩ'a kadar seri
dirençlerin ardından da bulunur: `DigitalPin.Driving`). Girişi başka bir şey sürüyorsa süzgeç eskisi gibi çalışır.

| Araba, devrenin adımı (1/s) | Önce | Sonra |
|---|---|---|
| Tam gaz | 11 633 | 11 633 |
| Yarım gaz | 30 575 | 19 592 |
| Çeyrek gaz | 36 416 | 19 664 |

Geri alınan adım 6343 ve 7723'ten sıfıra indi. Tutuk rotorda (4 Ω, 1 mH) akımın salınımı %2,5–6,3'ten %0,03'ün altına.

**Sırayla kalan kısım ([seri-kisim]).** Etkileşim çizgesi adımın bağlarını bir öncekiyle söz sözüne aynıysa yeniden kümelemez
(11–12 → 4 µs); enerji defteri, elindeki aynı ad nesnesinin yerini hatırlar ve metni her kayıtta özetlemez; kaynaklar bir kez
ayrılır (8 → 2,5 µs); telin manyetik alanında, birbirine değse bile eşiğin altında kalacak çiftin yeri hesaplanmaz. Sonuç aynıdır:
49 hazır dünyada enerji defteri, çizge, bağlar ve parça duruşları önceki kodla harf harf aynı.

**Çekirdekler.** Halatların takımı 4 yerine 8 çekirdekle altıda bir, 2'ye göre üçte bir kısalıyor; gövdelerin takımı 3, 4 ve 8'de
aynı. İkisine de çekirdeklerin üçte biri verilir (`LaneCores`), halatlar devrenin yanında yalnızsa yarısı.

| Araba (sırayla üçer tur, aynı anda ölçülen üç yapı) | Önce | Sonra |
|---|---|---|
| Üç şerit (gerçek zamanın katı) | 1,89 | 2,15 |
| Halatlar yanında | 1,03 | 1,15 |
| Sırayla | 0,79 | 0,89 |

**Sıradaki en uzun şerit gövdelerin kendi çözücüsü.** Devre tarafında kalan fikir: her PWM kenarı bütün devrenin adımını yeniden
başlatıyor (0,5, 1,9, 7,4, 30 µs). Hiçbir bobin, kapasite ya da motor durumunun fark etmediği bir kenar adımı baştan başlatmayabilir;
yarım gazda ~20 bin adım ~12 bine iner. Üç şeritli arabada duvar süresini değiştirmez (gövdeler daha uzun), sırayla koşan
işlerde ve çok motorlu dünyalarda değer.

## Kayıt, sanal algılayıcı ve ROS açıkken üç şerit (25 Aralık 2026)

**Bugün.** Gövdelere her dilimin sonunda bakan biri varsa (`SimRunner.Sampled`: kayıt, sanal IMU, tekerlek ölçümü, ROS bağı) adımlar
sırayla atılıyor. Araba sürülürken kayda basmak ya da ROS'a bağlanmak hızı üçte bir düşürüyor ve koşuyu da değiştiriyor: kayıtlı koşu
kayıtsız koşunun aynısı değil.

**Gözlem.** Gövdeler yalnız kendi adımları bitince değişir. Bakanların gövdelerden istediği hep "en son biten adım"dır; dilimin sonu
onun için yalnızca elverişli bir andı. Devrenin değerleri ise dilimin sonunda, çağıranın iş parçacığında zaten hazır.

**Öneri: iki çağrı.**

- `Stepped(zaman, adım)`: gövdelerin her bütün adımından sonra, bir sonraki başlamadan önce, koşuyu yürüten iş parçacığında. Adımın
  bittiği anın zamanıyla gelir. Sırayla koşuda adımın hemen ardından, şeritlerde birleşmede. Sanal IMU ile tekerlek ölçümü, kaydın adım
  başına topladıkları (temas ve eklem ortalaması, titreşim, en sert yük) ve ROS bağı buradan çalışır. ROS'tan gelen komut her iki
  durumda da bir sonraki adımda etkilidir.
- `WhenWhole(bakış)`: havada bir şey yoksa hemen, varsa o adım bitince. Kayıt örneğini iki yarıda yazar: devre, yazılım ve
  paket sayaçları örneğin anında; gövdeler, algılayıcı okumaları, eklemler, makineler, halatlar ve pozlar adım bitince aynı satıra. Sahnenin filmi ve
  canlı ikizin mesajları da bununla alınır.

`Sliced` olayının sözü kalır (dinleyen varken adımlar sırayla), ama motorun kendisi artık onu dinlemez.

**Kabul.** Kayıtlı, IMU'lu ve ROS'lu koşu, onlarsız koşuyla bit bit aynı durumdan geçer. Sırayla koşudaki kayıt önceki sürümün
kaydıyla aynı değerleri verir. İki yarıda yazılan satır, adımın bitmesi beklenerek yazılanla aynıdır. Şeritlerin sırası değiştirilince
(`LanesLast`) kayıt değişmez. Arabada kayıt açıkken hız, kaydın kendi maliyeti dışında düşmez.

**Dünyanın kendi algılayıcıları.** Çizgi, lidar, GPS, IMU, pusula ve kodlayıcı da aynı yoldan okur (`SenseWhenWhole`): dilimin okuması
sıraya girer, o ana varan adım bitince yapılır. Çıkışları devreye, motorun yükü gibi, bir adım geç ulaşır. Önceden çağıran her dilimde
gövdeleri bekliyordu, böyle bir dünyada şeritler bir şey kazandırmıyordu; ışık, ısı, alan ve engel okuyanlar ise adım sürerken
yarı yolda bakıyordu.

**Ölçüldü.**

- 49 hazır dünya sırayla, önceki sürümle yan yana: canlı kayıt ve hesap kaydı, 77 461 kanal ve iz bit bit aynı. Ayrılan tek kanal
  PLC'nin bilgisayarda ölçülen tarama süresi.
- Kayıt, sanal IMU ve bakışlarla izlenen koşu izlenmeyenle bit bit aynı (üç dünya); algılayıcısı olan hazır dünyaların okumaları
  gövdeleri kim adımlarsa adımlasın aynı (`SampledStepTests`).
- Sürülen araba, gövdesinde sanal IMU ile: gerçek zamanın 1,30 yerine 1,95 katı, algılayıcısız arabayla aynı.
- Kendi algılayıcısıyla koşan dünyalarda bir saniyenin bedeli: çizgi izleyen 300 → 210 ms, algılayıcılı gezgin 472 → 433 ms; dört
  pervaneli araç, planör ve uçak ölçü payı içinde aynı.

## Kartın çipi devrenin yanında (26 Aralık 2026) — yazıldı

**Ölçüm (`3338ba900`, 24 mantıksal çekirdek, makine başka işlerle dolu, üç şerit açık).** Bir simülasyon saniyesinin ms'leri:

| Dünya | Koşu | Yazılım | Devre | Gövdeler (kendi şeridinde) |
|---|---|---|---|---|
| Servo kol | 349 | 213 | 85 | 170 |
| Z ekseni | 364 | 163 | 181 | 55 |
| ESP32 dört pervaneli | 346 | 65 | 216 | 168 |

Uno'lu dünyalarda en uzun yol artık gövdeler değil: çip ile devre aynı iş parçacığında art arda koşuyor.

**Bugün.** 50 µs'lik her dilimde önce çip dilimini koşar (girişleri dilimin başındaki devreden), sonra devre aynı dilimi çözer
(çıkışlar kenar kenar, kendi anlarında). Çipin k+1. dilimi devrenin k. dilimini bekler: girişler oradan gelir.

**Elenen yol: girişleri bir dilim daha geç vermek.** Çip o zaman hep önde koşabilir, ama 50 µs'lik giriş gecikmesi 100 µs olur.
Cevabı mikrosaniyelerle beklenen hatlarda (DHT, HX711) bu, programın gördüğünü değiştirir; iki kip iki ayrı sonuç verirdi.

**Öneri: önden koş, tutmazsa geri al.** Dilimlerin çoğunda çipin girişleri değişmez. Çip k. dilimini verir vermez k+1.'yi başka bir
çekirdekte, girişleri değişmemiş sayarak koşar; devre bu sırada k. dilimi çözer. Sıra çipe gelince:

- girişler sayıldığı gibiyse dilim hazırdır, çıkışları devreye verilir;
- değilse çip dilimin başındaki hâline döner ve bugünkü gibi koşar.

Sonuç her iki durumda sırayla koşununkinin bit bit aynısıdır. Bir seçenek değildir, bir hız yoludur; sonucu değiştirmediği için ne
API'de ne uygulamada anahtarı vardır.

**Çip önden koşarken dışarıya dokunamaz.** Şu noktalarda durur ve sıranın kendisine gelmesini bekler; o an sayılanlar tutmuşsa gerçek
değerlerle sürer, tutmamışsa bırakır:

- ADC'nin bittiği an (besleme ve analog giriş dilimin başındaki gerçek değerdir);
- I²C ve SPI'da karşıya geçen her bayt, bir SPI aygıtının seçim ucunun kenarı, LED şeridine bağlı ucun kenarı;
- sürülen bir ucun girişe çevrilmesi (hattın düzeyi devrenindir) ve EEPROM yazması.

Besleme, brown-out, seri hattın girişi, girişe ayrılmış uçların düzeyleri ve kenarları sıra gelince karşılaştırılır. Çip bir dilimde
sıcaklığa göre saatini değiştirecekse o dilim önden koşulmaz.

**Kimse yarım hâl görmez.** Önde koşan bir dilim varken çipe dışarıdan bakan (bellek, kayıt, seri monitör) önce onu geri aldırır:
`FirmwareCoSimulation.Mcu` bunu kendisi yapar. `Step` biterken önde dilim kalmaz. Hata ayıklayıcı ya da zaman çizelgesi kaydı takılıysa
önden koşulmaz.

**Ne zaman.** İş yalnız kazandırdığı yerde verilir: çipin ve devrenin dilimi birkaç mikrosaniyeyi aşıyorsa ve öngörüler tutuyorsa. İşe
kimse başlamamışsa sırası gelen kendisi yapar (`StepLane`).

**Sınırlar.** ESP32, Pico ve STM32'nin hızlı kipi yerel kod koşar, hâli geri alınamaz; onlar sırayla koşmayı sürdürür. Dört ve üstü
Uno'lu dünyada kartlar zaten birbirinin yanında koşuyor.

**Ölçüldü (26 Aralık 2026, `[cip-onde]`).** Eski ve yeni derleme aynı anda, üç şerit açık, ortanca (en çok) ms/s: servo kol 340 (375) → 286
(336), z ekseni 391 (430) → 297 (341); çizgi izleyen ve ışıklar aynı kaldı. Uno'lu dünyalar, LED şeridi, I²C ataletölçer, Bluetooth modülü ve
birbirine bağlı iki kart önden koşarak ve koşmadan bit bit aynı (`ChipAheadTests`). İki kart arasındaki seri hatta dilimlerin ellide biri
geri alınır; hazır dünyalarda binde birinden azı.

**Kabul.** Geri alınan çip, dilime başlamadan önceki çiple bütün alanlarında aynı (durum özetiyle). Uno'lu hazır dünyalar ve kart
sınamaları önden koşarak ve koşmadan bit bit aynı; rastgele programlar, giriş kenarları, ADC, I²C, SPI ve seri hatla da. Servo kol ve z
ekseni ×1,3 ve üstü hızlanır.

## Çip olaydan olaya (26 Aralık 2026) — yazıldı

Servo kolda en uzun yol hâlâ çipti: AVR çekirdeği her komuttan sonra üç zamanlayıcıyı, seri hattı, ADC'yi, bekçiyi ve bütün kesme bayraklarını
tek tek yokluyordu. Oysa çoğu komut hiçbirine dokunmaz ve hangisinin ne zaman bir bayrak kaldıracağı bellidir.

Çekirdek artık programı bir sonraki olaya kadar kendi başına koşturuyor (`[avr-vade]`): zamanlayıcının en yakın eşleşmesi, tepesi ya da dibi,
gönderilen baytın sonu, ADC'nin bitişi, sıradaki giriş kenarı. Arada yalnız sayaçlar yürür; program bir sayacı okuyunca o ana getirilir.
Bir çevre birimi yazmacına yazan, uyuyan ya da kesmeleri açan komut döngüyü durdurur; kesmeleri açan, bekleyen bir kesme yoksa durdurmaz
(`micros()` her çağrıda bunu yapar).

Sonuç, her komuttan sonra bakan döngünün bit bit aynısı: rastgele 400 programın 16.000 dilimi (bütün zamanlayıcı kipleri, seri hat, ADC, I²C,
bekçi, uyku, giriş kenarları) ve altı örnek program (`AvrDeadlineTests`). Tek değişen uyku: uyuyan çip artık olayın kendi çevriminde uyanıyor,
eskiden 64 çevrime kadar geç uyanıyordu.

| Program | Önce (ms/s) | Şimdi (ms/s) |
|---|---|---|
| Servo tarama | 172 | 63 |
| Z ekseni | 150 | 47 |
| Çizgi izleyen | 204 | 71 |
| Engelden kaçan | 242 | 67 |
| I²C ekranlar | 232 | 62 |

İki adım birlikte, dünyanın tamamı: servo kol 320 (337) → 184 (276), z ekseni 402 (435) → 256 (314) ms/s. En uzun yol artık servo kolda
gövdeler, z ekseninde devre.

## Kumaşlar yan yana (26 Aralık 2026) — yazıldı

Kumaşlar gövdelerin adımından sonra sırayla çözülüyordu. O sırada gövdeler durur, kumaş onları yalnız iter (itişi sonraki adımda işler);
öyleyse iki kumaşı birbirine bağlayan tek şey, ikisinin de itebileceği bir parçadır. `[kumas-yan-yana]` her kumaşın yakınındaki ve iğnelendiği
hareketli parçaları toplar, ortak parçası olanları aynı iş parçacığında kendi sırasında bırakır, kalanları en az yüklü olana verir.
İş, gövdelerin ve kabloların bitmiş şeritlerinde yapılır; kazanılacak süre bir şeridin bedelinden azsa hepsi sırayla çözülür.

**Kabul.** Sırayla, yan yana ve "şerittekiler en son" düzeninde bütün tanecikler bit bit aynı (`ClothLanesTests`).

| Dünya | Sırayla (ms/s) | Yan yana (ms/s) |
|---|---|---|
| Dört masa örtüsü, ilk saniye | 7150 | 2440 |
| Dört masa örtüsü, dördüncü saniye | 2730 | 1170 |
| Masa örtüsü ve bayrak, 4 saniyenin ortalaması | 1104 | 1031 |

Tek kumaşın içi ayrıca ölçüldü: çözümün durma ölçüsünü gevşetmek yineleme başına kazandığını geçiş sayısıyla geri veriyor (%10), makine kodunda
satır içine alınmamış bir şey yok. İlk saniyenin pahası, örtü kenarlardan düşerken değen yerlerin her adımda değişmesi (adım başına dört çözüm).
