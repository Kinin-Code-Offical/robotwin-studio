# Simülasyonu bekletmeyen arayüz ve kendi iş parçacığında çizim

6 Aralık 2026. 0.14 ile onaylandı; adımlar sırayla uygulanıyor.

Yol haritası maddeleri: **per-kilit** ve **per-render** (0.14'e taşındı, Performans). 0.13'ün bitti ölçütündeki "arayüz simülasyonu hiç
bekletmiyor" bu iki maddeye dayanır. Bu not kodu yazmadan önceki tasarımdır; onaydan sonra adım adım uygulanır.

## Bugün

- **Tek kilit.** Çalışan bir dünya ya da devre kendi iş parçacığında ilerler (`Simulation/SimThread.cs`). İki iş parçacığını
  tek bir kilit, `SimThread.Gate`, ayırır. Simülasyon en çok 2 ms'lik parçalar hâlinde ilerler ve arayüz beklerken parçasını
  bir sonraki adımda bitirir.
- **Arayüz kilidi her işte tutar.** `Dispatcher.Hooks` ile arayüz iş parçacığı çizim dışındaki her işi (girdi, zamanlayıcı,
  gönderilmiş iş, bağlama) kilidi tutarak yapar. Sayfalar çalışan simülasyonu kilidin varlığını bilmeden okur ve değiştirir.
  Bedeli: arayüz bir girdiyi ya da zamanlayıcıyı işlerken simülasyon bekler.
- **Çizim de okur.** Çizim geçişinde sahnenin karesi, osiloskop, multimetre, oyun görünümü ve radyo katmanı simülasyonu
  `SimThread.Hold()` içinde okur.
- **GPU çizici.** `Render/GpuHost.cs` her karede (`CompositionTarget.Rendering`) WPF sahnesini `SceneMirror` ile okur: her
  ağ, dünya dönüşümü, malzeme ve ışık. Bu okuma arayüz iş parçacığındadır. Çizim Direct3D 11'de yapılır, resim iki
  `D3DImage` ile gösterilir.
- Simülasyonun arayüzü ne kadar beklediği bugün ölçülmüyor.

## Hedef

1. **Yayımlanan durum.** Simülasyon her parçasının sonunda değişmez bir kopya yayımlar (`SimSnapshot`): nesnelerin
   konumları (esnek gövdelerin parçalarıyla), eklem açıları, kabloların akımı ve sıcaklığı, kartların pin durumları,
   son yayından beri alınan prob ve osiloskop örnekleri, simülasyon zamanı ve durumu. İki kopya dönüşümlü tutulur ve
   `Interlocked.Exchange` ile değiştirilir. Arayüzün okuyanları (sahne karesi, osiloskop, multimetre, denetçinin canlı
   değerleri, HMI, durum satırı) en son kopyayı kilitsiz okur.
2. **Komut kuyruğu.** Çalışan simülasyona arayüzden giden her değişiklik bir komut olur: buton, kaydırıcı, klavyeyle
   sürüş, pin zorlama, durdurma, adım, çalışırken parametre değişikliği. Komutlar `ConcurrentQueue<Action<…>>` ile
   sıralanır. Simülasyon iş parçacığı onları bir sonraki parçasının başında, en çok 2 ms sonra, sırasıyla uygular.
   Simülasyon dururken yapılan düzenlemeler bugünkü gibi doğrudandır.
3. **Kilit kancadan kalkar.** Okuyanların hepsi kopyayı, yazanların hepsi kuyruğu kullanınca `Dispatcher.Hooks` kilidi
   tutmaz. `Hold()` yalnız simülasyonun başlaması, durması ve dururkenki düzenlemeler için kalır.
4. **Kendi iş parçacığında çizim.** GPU çizicinin kendi iş parçacığı olur.
   - Sahnenin durağan ağları yalnız sahnenin yapısı değişince okunur ve yüklenir: düzenleme yapılınca, her karede değil.
     `SceneMirror` bu iş için arayüzde kalır.
   - Karedeki dönüşümler simülasyonun yayımladığı kopyadan gelir.
   - Çizim, anahtarlı muteksi olan paylaşılan bir dokuya yapılır. Bu doku `D3DImage` için D3D9Ex'te açılır. Arayüz
     iş parçacığı yalnız hazır kareyi gösterir: `Lock`, `SetBackBuffer`, `AddDirtyRect`, `Unlock`.
   - Paylaşılan doku açılamazsa (WARP, eski sürücü) bugünkü yol kullanılır.

## Adımlar

Her adım kendi denetimiyle ayrı bir değişikliktir.

1. **Ölçüm.**
   - `SimThread` iki süreyi sayar: arayüzün kilidi tuttuğu süre ve simülasyonun bekleyerek geçirdiği süre.
   - İkisi Performans panelinde görünür ve başsız bir kıyasla ölçülür (servo kol, fabrika hücresi, kumaş).
   - Bugünkü değerler bu adımda kaydedilir.
2. **Dünyanın kopyası.** Dünyanın konumları, eklemleri ve zamanı kopyada yayımlanır. Sahnenin karesi onları kopyadan okur
   ve kilidi tutmaz.
3. **Ölçü araçları.** Osiloskop, multimetre ve denetçinin canlı değerleri kopyadan okur.
4. **Kuyruk.** Çalışma sırasındaki girdiler kuyruğa alınır: HMI, butonlar, kaydırıcılar, klavyeyle sürüş, servo
   komutları.
5. **Kancasız kilit.** Dünya oturumlarında `Dispatcher.Hooks` kilidi bırakır. Devre oturumları bundan sonra gelir.
6. **Çizim iş parçacığı.**
   - Sahnenin yapı sürümüne göre tutulan durağan ağ önbelleği.
   - Kopyadan gelen kare dönüşümleri.
   - Paylaşılan doku ile gösterim.
   - Hata olursa bugünkü yola dönüş.

## Kabul ölçütü

- **Bekleme.** Ağır bir dünya çalışırken arayüzün girdileri ve zamanlayıcıları simülasyonu bekletmez: simülasyonun
  bekleme süresi toplam sürenin %1'inin altındadır. Simülasyon bir çekirdeği tam kullanırken arayüzün karesi 16 ms'nin
  altındadır.
- **Aynı sonuçlar.** Altın izler değişmez; simülasyonun belirlenimciliği etkilenmez.
- **Testler:**
  - bir okuyan hiçbir zaman yarım yazılmış bir kopya görmez;
  - kuyruktaki komutlar sırasını korur;
  - paylaşılan doku açılamazsa çizim bugünkü yola döner.

## Riskler

- **Gizli okuma yolları.** Çizim dışında simülasyonu okuyan arayüz yolları olabilir; örneğin seçilince kurulan denetçi.
  Hata ayıklama derlemesinde bir denetim, simülasyon iş parçacığı dışında kilitsiz yapılan her erişimi günlüğe yazar.
  Bu yollar kopyaya ya da kuyruğa taşınır.
- **Direct3D–WPF bağlantısı.** Bağlantı karmaşıktır. Bugünkü yol her zaman geri dönüş olarak kalır.
- **Kopyanın maliyeti.** Kopyanın yayını her parçada küçük bir maliyettir. Yalnız değişen nesneler kopyalanır; büyük
  sahnelerde maliyet ölçülür.

## İş bölümü

Ana oturum arayüzü, çizim iş parçacığını ve birleştirmeyi yapar. Fizik oturumu `WorldSession`'ın kopya yayınını ve
komutların uygulanmasını yapar; her iki tarafın altın izleri değişmeden kalır.

## Durum (6 Aralık 2026)

- **Ölçüm.** Bench kilidin süresini ve sayısını yazıyordu; artık kimin tuttuğunu da yazıyor (`tutan` satırı: işlem, girdi ya da
  `Hold()`'u çağıran yöntem). Bütün şablonlarda kilidin neredeyse tamamını sahnenin karesi tutuyor; zamanlayıcılar ve girdiler
  saniyede 1 ms'nin altında.
- **Kare önce okur, sonra kurar.** Kare kilit altında yalnız gösterdiğini kopyalar: kabloların akımı, ısısı, ipi ve fişleri;
  sensör okumaları, GPS ve kameraların konumu; radyo halkaları, bağlantılar ve kızılötesi ışınlar; besleyicinin kolileri ve
  ışık perdesiyle fotoselin ışınları. 3B modeller kilit bırakıldıktan sonra bu kopyadan kurulur (`FrameBuild`). Kamera
  kareleri de kilitsiz çizilir; simülasyon onları her zamanki gibi bekler ve görüntü kısa bir kilitle teslim edilir. Geç
  kalmış bir çizim geçişi (girdi önceliğiyle koşan `RenderMessageHandler`) artık kilidi tutmaz.
- **Sonuç** (Release, 6 s, simülasyonun saniyede beklediği): sensörlü gezgin 137 → 19 ms, kameralı çizgi izleyici 85 → 8,
  üretim hattı 30 → 15, çizgi izleyici 38 → 11, PS5 araba 35 → 12, fabrika hücresi 24 → 12, servo kol 16 → 10–14, su bardağı
  16–17, kumaş 22. Hedef (%1, saniyede 10 ms) çoğunda yakın; kalan, karenin okuma kısmı (kinematik, sıvı ve kumaş
  yüzeyleri, canlı değerler) ve her karedeki iki el değiştirme.
- **Kumaş** da okuma–kurma: parçacıkların yeri kilit altında kopyalanır, ağ kilitten sonra kurulur; kumaş şablonunda bekleme saniyede 22 ms'den 11 ms'ye indi.
- **Radyo katmanı** kendi kilidini almıyor: gösterdiğini karenin kilidi altında (`Update`) kopyalıyor, `OnRender` kopyadan çiziyor. Saniyede el değiştirme 137'den 77'ye indi (servo kol, PS5 araba).
- **Çizim iş parçacığı (per-render), ölçüm:** GPU çizimi zaten bir kare geride ve asenkron; arayüz iş parçacığında kalan D3D11 komut gönderimi kare başına 0,35–1,3 ms, sahne aynası 0,06–0,24 ms. Ayrı iş parçacığı bütün görünümlerin tek bir çizim kuyruğundan geçmesini ister; kazancı küçük, riski büyük olduğundan sonraya önerildi.
- **Su yüzeyi** de okuma–kurma: her açık suyun kopyası (`WaterBody.Snapshot`) kilit altında alınır, dalga ağı kilitten sonra kurulur; gölde simülasyonun beklemesi saniyede 6 ms. Bu sırada bulunan hata: uygulamada açık suyun modeli sınırsızdı (erken dönüş), fizik gölü bir nokta kuruyordu; düzeldi.
- **Jetler** de okuma–kurma: fıskiyelerin durumu kilit altında okunur, gazın parçacıkları ve alevler kilitten sonra ilerletilip kurulur. WPF'nin animasyonlu çizim geçişi (`AnimatedRenderMessageHandler`, girdi önceliğinde) de kilidi tutmaz. Simülasyonun saniyede beklediği: su roketi 22 → 7 ms, şeker motoru 25 → 2, katı yakıtlı roket 7, üretim hattı 10, sensörlü gezgin 9, göl 6, su altı robotu 5.
- **Esnek gövde** zaten hedefin altında: kilidi saniyede 7 ms. Yalnız parçaların dönüşümü değişiyor.
- **Sıvı, buhar ve ultrasonik ışınlar** da okuma–kurma ayrımında.
  - Sıvının parçacıkları yalnız yeni bir yüzey gerektiğinde kopyalanıyor (saniyede 30 kez; işçi ağı örerken hiç). Bitmiş yüzey kilit tutan bir dispatcher işiyle değil, bir sonraki karenin kurmasıyla gösteriliyor.
  - Buhar bulutları ve damlalar kilit altında okunup kilitten sonra kuruluyor; ultrasonik ışınlar da öyle.
  - Buhar kapağı 47 → 12 ms, ESP-NOW 26 → 7, PS5 araba 33 → 11.
- **Bütün şablonlar** (6 Aralık, başka iş koşmazken): çoğu saniyede 6–12 ms; mini drone 19, PS5 uçak 14.
- **Olaylar kilitten sonra** (7 Aralık): karenin okuduğu olayların arayüze dokunan karşılığı kilit bırakılınca yapılıyor: arıza
  listesi ve bildirimi (`Failure`, `FaultsChanged`), olayların sesi ve günlüğün satırları (`WorldSession.FlushLog`). Mini
  dronun inişinde tek bir kare 62 ms kilit tutuyordu; en uzun tutuş 0,7 ms'ye, simülasyonun beklemesi saniyede 22 ms'den 8 ms'ye
  indi. Release, 6 s: servo kol 9, üretim hattı 10, mini drone 8, PS5 uçak 12, buhar kapağı 11, sensörlü gezgin 10, kumaş 21 ms
  (kumaşta kare başına 0,2 ms; kalan, kilidin el değiştirmesi).
- **Dünyanın kopyası (2. adım, 7 Aralık).** Simülasyon iş parçacığı, bir kare istediğinde parçasının sonunda nesnelerin
  çizim konumlarını, port açılarını ve kanat sapmalarını değişmez bir kopyada yayımlıyor (`WorldPhysics.PublishRender`,
  `WorldSession.DrawState`). Kare kinematiği bu kopyadan okuyor; dönüşümler, portlar, kanatlar ve kayışlar kilitten sonra
  kuruluyor (`ReadKinematics` / `ApplyKinematics`). Rüzgâr katmanı da okuma–kurma: rüzgâr yalnız okların, fanların ve
  çorabın noktalarında kilit altında örnekleniyor, oklar kilitten sonra kuruluyor; kumaşta en uzun tutuş 13,6 ms'den 5,6 ms'ye
  indi. Release, 6 s, simülasyonun saniyede beklediği: servo kol 8, üretim hattı 8, mini drone 6, kumaş 21 → 5, PS5 uçak 8–11,
  buhar kapağı 9, sensörlü gezgin 5 ms. Hedef (saniyede 10 ms) bütün şablonlarda tutuyor.
- **Kapanış (7 Aralık).** Kabul ölçütü tutuyor: simülasyonun beklemesi bütün şablonlarda saniyede 5–11 ms (toplam sürenin
  %0,5–1,1'i), kare 16,7 ms'de. Kalan adımlar ölçüldü ve gerekmedi:
  - **3. adım (ölçü araçları):** canlı değerler, oturumun panelleri ve olayları karenin kilidinde birlikte kare başına
    0,05–0,1 ms; kopyadan okumak beklemeyi saniyede 3 ms'den fazla azaltamaz.
  - **4. ve 5. adım (kuyruk, kancasız kilit):** girdiler ve zamanlayıcılar kilidi bütün şablonlarda saniyede 0,5 ms'den az
    tutuyor (`tutan` satırı). Kancayı kaldırmak bu kazanç için arayüzün simülasyona dokunan her yolunu kuyruğa taşımayı
    ister; gizli okuma yolları riski (Riskler) kazançtan büyük. Kanca güvenlik ağı olarak kalıyor.
  - Kilidin kalanı karenin el değiştirmesi (saniyede 60 kez, her biri ~0,1 ms).
  - Sensörlü gezginde kameralar arayüzde saniyede 150 ms kilit tutuyor; bu sırada simülasyon kameranın karesini zaten
    bekliyor (`WorldSession.Sense.cs`), kilidin bekletmesi yok (simülasyonun beklemesi 5 ms).
- **Çizim iş parçacığı (6. adım, per-render, 7 Aralık).** Pencerenin çizicisi karelerini kendi iş parçacığında kaydediyor:
  - Arayüz iş parçacığı yalnız WPF'den okunması gerekeni yapıyor (`GpuRenderer.Queue`): sahne aynası, yeni ya da değişmiş
    ağlar ve resimler (önbelleğe yüklenir). Durağan ağlar zaten önbellekte; dönüşümler WPF'ye simülasyonun yayımladığı
    kopyadan geliyor (2. adım).
  - Çizim iş parçacığı Direct3D 11 komutlarını önbellekten kaydediyor (WPF'ye dokunmadan) ve GPU'nun bitirmesini bekliyor.
  - Bitmiş kare bir sonraki karede `D3DImage`'a veriliyor, bugünkü gibi bir kare geriden. Paylaşılan yüzey ancak GPU onu
    bitirince gösterildiği için anahtarlı mutekse gerek kalmadı. Çizim sürerken görünüm bir kare atlar ve eskisi ekranda
    kalır.
  - Bağlam, önbellekler ve gölge haritası tek bir kapıyla korunuyor: kaydı çizim iş parçacığı, okumayı ve süpürmeyi arayüz
    tutuyor.
  - Geri dönüş: iş parçacığında bir hata olursa görünümler bugünkü yola (arayüzde çizim) döner, orada da olursa WPF'nin
    çizimine. `ROBOTWIN_RENDER_THREAD=0` hep bugünkü yolu kullanır. Ekran dışı çiziciler (öz test, kamera algılayıcıları,
    resimler) satır içinde kalır.
  - Ölçüm (Release, 6 s, arayüzün kare başına çizim süresi, ortalama): servo kol 0,45 → 0,12 ms, üretim hattı 0,47 → 0,06,
    PS5 uçak 0,48 → 0,15, sensörlü gezgin 0,91 → 0,67 (kameraların yenilenen resimleri). Kare hızı aynı (60 ve 120 FPS).
    Çizim iş parçacığı kare başına 1,9–2,4 ms çalışıyor (GPU'yu beklemesi içinde).
  - Öz test (`--render-test`): pencereli bir çizici aynı sahneyi iş parçacığında ve satır içinde çiziyor, iki resim bayt
    bayt aynı.

## Yan yana adımda kare (20 Aralık 2026)

7 Aralık'taki kapanışta simülasyonun kilit için beklemesi bütün şablonlarda saniyede 5–11 ms'ydi. Kablolu araçta (54 nesne,
25 kablo, 161 FPS) gövdelerin adımı devrenin yanında koşarken (`yan-yana-adim.md`) bu ölçü tutmuyor:

| Koşu (sürüş çevrimi, 24 s) | Simülasyon bekledi | Arayüz tuttu | Gerçek zaman |
|---|---|---|---|
| Sırayla | 28 ms/s | 26 ms/s | ×0,76 |
| Yan yana, parça sonunda bitirerek | 27–35 ms/s | 26–33 ms/s | ×0,83–0,85 |
| Yan yana, parça sonunda bitirmeden ([yan-parca]) | 108–128 ms/s | 110–130 ms/s | ×0,90–0,95 |

[yan-parca] ile gövdelerin adımı parçanın sonunu aşıyor; kilidi alan onu bitiriyor (`SettleUnderGate`). Kare saniyede 161 kez
kilit alıyor, her seferinde uçuştaki gövde adımını bekliyor ve planın kalanını arayüz iş parçacığında koşuyor. Kilit
altındaki ölçülen okuma kare başına 0,2 ms; tutuşun kalanı bu bitirme: tezgâhın yeni satırına göre arayüzün tuttuğu
116–130 ms/s'nin 85–99 ms/s'si yanındakini bitirirken geçiyor. Bu sırada devre ilerleyemiyor: yan yana koşmanın kazancının
bir kısmı her karede geri veriliyor.

İşlemcinin çekirdek türü neden değil (8 hızlı, 16 verimli çekirdek): simülasyon iş parçacığı zamanının %2–6'sını, gövde
adımları %9'unu verimli çekirdekte geçiriyor (`Shell/CpuCores.cs`, tezgâhın `çekirdek` satırı). Bütün süreci hızlı
çekirdeklere bağlamak koşuyu yavaşlatıyor (×0,93 → ×0,58): kartların öykünücüsü çekirdek bulamıyor.

### Yapılan

- **Tezgâh neyin nereye gittiğini söylüyor.** `kilit` satırı arayüzün tutuşunun ne kadarının yanındakini bitirirken geçtiğini,
  yeni `çekirdek` satırı simülasyon iş parçacığının ve gövde adımlarının zamanının ne kadarını verimli çekirdekte
  geçirdiğini verir (`Simulation/SimThread.cs`, `Shell/CpuCores.cs`, `WorldPhysics.BodiesTicksByProcessor`).
- **Teller yayımlanan durumda** ([kare-kablo], motor tarafı). `WorldFrame` her kablonun telini de taşıyor
  (`PublishRender` → `PublishCables`); yayımlanan kopya sonraki adımlarla değişmez.

### Dalda, ekranda görülmeyi bekliyor (`kare-kilit`)

- **Tel, parçalarla aynı ana çizilir.** Kare parçaları iki yayın arasında, kendi saatiyle çiziyor ([suzul]); telleri ise
  baktığı andaki hâliyle. İkisi birkaç milisaniye ayrı anlara ait: 4 m/s'de giden araçta tel gövdeye göre 1–2 cm oynar.
  Dalda tel de iki yayın arasında, parçalarla aynı ana çiziliyor (`WorldSession.Drawn`, `WorldScene.RopePoints`).
- **Yayın adımın sonunda** ([kare-yayin]). Yan yana koşarken parça sonunda gövdeler beklenip yayımlanıyor (`WaitBodies`);
  dalda istek duruyor ve adımın kendi sonu yayımlıyor (`WorldPhysics.StepDone` → `WorldSession.StepEnded`).

### Kalan

Kare kilidi almadan çizebilmeli: okuduğu her şey yayımlanmış olmalı. Bugün kilit altında kalanlar:

| Okuma | Ne okuyor | Yol |
|---|---|---|
| `s.Frame()` | olaylar, paneller, ses | düşük hızda, kilitle |
| `UpdateLive`, `ReadyFrame`, `RadioFrame` | canlı değerler, LED'ler, radyo bağları | durumu düşük hızda oku, canlandırmayı her karede yap |
| `UpdateBroken/Flex/Cloths/Waters/Cell` | kırık parçalar, esnek gövdeler, kumaş, su, hücre | bunlar varken kare bugünkü gibi kilit alır |
| Sıvı, buhar, toprak, jet, paraşüt | parçacıklar | bunlar varken kare bugünkü gibi kilit alır |

Kilit altı okumaların her biri "oku" ve "kur" diye ikiye ayrılmadan karenin hızı düşürülemez: canlandırmalar (radyo
dalgaları, efektler) okumayla aynı işlevde. Ayrım işlev işlev yapılacak; yanlış ayrılan okuma çökme değil, gecikmiş resim
verir (hızlı kare yalnız yayımlanmış veriye dokunur).

### Kabul ölçütü

Kablolu araçta, yan yana koşuda simülasyonun beklemesi saniyede 30 ms'nin altında; karenin kilidi beklediği en uzun süre
yarıya iniyor; tel ile gövde aynı karede aynı ana ait (yan yana iki kare karşılaştırması).

## Teller çizilen durumdan, parçasıyla taşınarak (20 Aralık 2026)

Sürüş tezgâhında arayüz iş parçacığı saniyede 67 MB ayırıyordu (kare başına ~420 kB) ve bunun çoğu kablolardı: arabanın 25
telinin her biri her karede yeniden kurulan bir tüptü. Tüp, tel "yerinden oynadıysa" yeniden kurulur; karşılaştırma odada
yapıldığı için süren arabanın bütün telleri her karede oynamış sayılıyordu.

Telin biçimi takılı olduğu parçanın çerçevesinde karşılaştırılıp tüp parçayla birlikte bir dönüşümle taşınınca
(`[tel-tasima-cizim]`, `CableLook.Carry`) ilk ölçümde tellerin yalnız %8'i tutuldu. İki ayrı uyumsuzluk çıktı:

1. Teller koşunun en son anından (`CaptureCables`), parçalar ise çizilen durumdan (iki yayımlanmış durum arasında, koşunun
   ~6 ms gerisinde) alınıyordu: tel, uçları dışında, parçasının koşunun resme öndeliği kadar ilerisinde çiziliyordu
   (4,4 m/s'de 25 mm). Teller artık çizilen durumdan geliyor ve iki durum arasında pozlar gibi aralanıyor (`[kare-kablo]`,
   `WorldSession.Drawn`). %31 tutuldu.
2. Yayımlanan pozlar gövdenin son iki adımı arasında aralanıyor (`RenderPoseOf`), tel ise durduğu yerde yayımlanıyordu:
   her karede adımın başka bir payı kadar (4,4 m/s'de 2 mm'ye dek) parçasından ayrı. Tel artık ilk ucunun takılı olduğu
   parçanın çizildiği pozla yayımlanıyor (`PublishCables`, `DrawnBody`). %72 tutuldu; kalanı gerçekten oynayan teller.

Ölçüm (araba, sırayla adım, 24 s, ikişer koşu): ayrılan bellek 113–115 → 97 MB/s (arayüz 67–68 → 49), kısa çöp geçişi
153–156 → 131–132, kabloların karedeki payı 0,26 → 0,18 ms. Kalan arayüz payı: her karede kurulan yol listeleri
(`RopePath`, `Smooth`) ve gerçekten oynayan tellerin tüpleri.

Testler: `SideBySideTests.APublishedWireGoesWithItsPartAsThatIsDrawn` (19 tel, parçaları durdukları yerden 0,68 mm geride
çiziliyor: parçalarından görülen sapma 0; değişiklik olmadan 685 µm).

## Uzun adım kimseyi bekletmez (24 Aralık 2026, `[kare-beklemez]`)

Simülasyon iş parçacığı kilidi adımların arasında bırakır, tek bir adımın içinde bırakamaz. Ağır bir dünyada (su, çok
temaslı bir an) bir adım 10–150 ms sürebiliyor; kare, panellerin zamanlayıcıları ve fare o adımın bitmesini bekliyordu.

- **Kare en çok 3 ms bekler** (`SimThread.TryHold`, `CountedGate.TryEnter`). Alamazsa borç yazılır (`SimThread.Owe`): okuma,
  adım biter bitmez bir kez yapılır (`OwedTurns`, `GiveTurns`), sonraki kare onu gösterir.
- **Kilitsiz kare de ilerler** (`WorldScene.DrawPublished`). Parçalar, miller, kanatlar, teller, seçimin çerçevesi ve takip
  kamerası koşunun yayımladığı durumlardan, karenin kendi saatiyle çizilir. Sıcaklık, sıvı, kırılan ve bükülen parçalar son
  okunduğu gibi, bir adım geriden kalır.
- **Zamanlayıcılar** `SimThread.OnTick` ile çalışır: kilit yoksa borç yazılır, pencere durmaz.
- **Farenin hareketi** kilidi en çok 1 ms bekler (`SimThread.Input.cs`). Alamayan hareket bırakılır, adım bitince farenin o
  anki yeriyle bir kez yeniden verilir: her hareket söyleyeceğinin hepsini söyler, aradakiler bir şey kaybettirmez. Ondan
  sonra gelen tıklama, tuş ya da tekerlek ondan sonra işlenir. Pencerenin ham hareket raporu ve imleç sorusu kilit istemez;
  kamera sürüklenirken hareketin kendisi de istemez (`SimThread.TurnsCamera`), kamerayı zaten kare döndürüyor.
- **Tıklama, tuş ve tekerlek** kilidi eskisi gibi alır: koşuyu değiştirebilirler.
- WPF bir girdiye konan işareti ondan türeyenlere kopyalıyor. İşaret her girdide yeniden yazılmalı: yazılmayınca kamera
  bırakılırken kilit arayüzde kalıyor, koşu duruyordu.

Ölçüm, makine doluyken (hazır dünya, 8 s; önce → sonra):

| | Bardakta su | Arabayı sürmek |
|---|---|---|
| Kare hızı | 120 → 212 | 163 (sonra) |
| Geç kare | 20 → 2 | 47–52 → 16 |
| En kötü kare | 27 → 21 ms | 70–194 → 27 ms |
| Arayüzün kilidi en uzun bekleyişi | 25,9 → 0,0 ms | 0,7 ms (sonra) |
| Kumandadan harekete | 9,3 → 11,1 ms | 10 ms (sonra) |

Yalnız borçla (yayımlanan durum çizilmeden) su sahnesinde karelerin %43'ü duruyor, kumandadan harekete 23,5 ms geçiyordu;
yayımlanan durumla %13 ve 11,1 ms. Kalan duran kareler, koşu gerçek zamanın %15'inde yürürken yeni durum gelmeyen anlar.

Fare pencerenin üstünde gezerken (saniyede 125 hareket, bardakta su): 162 → 231 kare/s, geç kare 6 → 1, en kötü kare
24,6 → 12,3 ms, arayüzün kilidi en uzun bekleyişi 19,8 → 0,0 ms. Tezgâh: `ROBOTWIN_BENCH_MOUSE=1`.

Sınamalar: `OwedTurnsTests`, öz sınamada `gate-long-step` (400 ms'lik adımlar koşarken kare, kamera, zamanlayıcı ve fare
beklemiyor; borçlu okuma ve bırakılan hareket bir kez, adımın dışında ve kilitle; bir kamera sürüklemesi pencerenin kendi
raporlarıyla baştan sona verilip kilidin geri alındığına bakılıyor).

Kalan: tıklama, tuş ve tekerlek bir adımın bitmesini bekler.

## Koşu pencerenin yanında kurulur (24 Aralık 2026, `[baslat-arkada]`)

Çalıştır'a basınca devre, kartlar, gövdeler, sıvılar ve kablolar kurulup dinlendiriliyor. Bu iş arayüzün iş parçacığındaydı,
pencere sonuna kadar duruyordu.

Başlatma üç parçadır (`World/WorldSession.Start.cs`):

1. **Hazırlık** (arayüz): önceki koşu biter, ayarlar okunur, sahnenin çizdiği gövdeler ve kablo uçları alınır
   (`CapturedGeometry`). Sahne WPF'nindir, başka bir iş parçacığından okunmaz.
2. **Kurulum** (arka plan): `WorldRunner` kurulur, çöp toplayıcı bir kez tam çalışır.
3. **Başlangıç** (arayüz): günlük, hata ayıklayıcı, sensörler bağlanır; saat ve adımlar başlar.

- **Kilit tutulmaz.** Koşuyu başlayana kadar kurandan başkası görmez. Kilit tutulsaydı pencerenin sıraya koyduğu ilk iş onu
  bekler, pencere yine dururdu.
- **Belge değişirse** kurulan koşu atılır, dünya son hâliyle yeniden kurulur (`WorldPage.StartAnew`). Yarım okunmuş bir belge
  hiçbir koşuya girmez.
- **Durdur** başlatmadan vazgeçirir. Kurulum yarıda kesilmez, bitince atılır: kart süreçleri ve ağ kapıları düzgün kapanır.
  O arada yeniden Çalıştır denirse ikinci kurulum birincinin bitmesini bekler.
- **Koşunun başlamasını bekleyen iş** (kayıt, adım adım, robot kolunun düğmeleri) `Run(begun)` ile verilir ve ilk adımdan önce
  yapılır: kayıt sıfırdan başlar, adım tam 10 ms'dir.
- Anlık görüntü ve denetimlerde başlatma çağrıyla birlikte biter (`WorldPage.StartsBeside`).

Çalıştır'a basınca pencerenin en uzun duruşu (önce → sonra, ms):

| Dünya | Önce | Sonra |
| --- | --- | --- |
| Bardakta su | 2027 | 126 |
| Kablolu araba | 1580 | 385 |
| Üretim hattı | 662 | 168 |
| Fabrika hücresi | 266 | 74 |

Sınamalar: `--run-parity` 49 dünyayı arka plandaki kurulumla koşturup pencereli ve penceresiz sonucu bit bit karşılaştırır ve
sonradan sorulan bir biçim olmadığına bakar; öz sınamada `start-beside`; `--journeys` her hazır dünyada başlatır, başlarken
değiştirir, durdurur ve yeniden başlatır.

## Çizimin süreci sırada beklemez (24 Aralık 2026, `[cizim-sirasi]`)

ESP32, Pico ve STM32 çizimleri kendi süreçlerinde koşar, simülasyon her dilimde (0,1–1 ms) onların yanıtını bekler. Süreç
normal öncelikteydi ve penceresi yoktu; başka programlar işlemciyi doldurunca sırası en sona kalıyor, araba bir seferde 70 ms'ye
kadar duruyordu. Boş makinede görünmediği için ölçümler onu ancak yük altında gösterdi.

Süreç artık uygulamanın bir öncelik basamağı üstünde başlar (`WindowsSketchLink.Native.OneAbove`). Arka plana alınmış bir
uygulamanınki onunla birlikte arkada kalır. Çizim mikrosaniyelerle çalışıp yeniden uyuduğu için başka programların payını almaz.
Linux'ta öncelik yükseltmek yetki ister, orada değişmedi.

25 kablolu, ESP32'li araba, iki uygulama aynı anda ve başka işlerin yükü altında (5 çift):

| | Önce | Sonra |
| --- | --- | --- |
| Gerçek zamana göre hız | ×0,34–0,53 | ×0,78–0,86 |
| Çizimin payı (ms/s) | 290–1505 | 78–89 |
| Geç kare (24 s'de) | 6–38 | 1–7 |

Simülasyonun kendi iş parçacığını yükseltmek denendi, bir şey kazandırmadı (beş çiftte ortalama ×0,82 ve ×0,80).

Yük altında iki sürüm ardı ardına değil **aynı anda** koşturularak karşılaştırılır: dışarıdaki yük ikisine de aynı düşer.
Sınama: `Esp32IsolationTests.ASketchsProcessDoesNotWaitBehindTheOthers`.

## Kilit bir kez sorulur (24 Aralık 2026, `[kilit-bir-kez]`)

Arayüzün bir işi başlarken "bunun için kilit gerekir mi" diye soruluyor, biterken aynı soru yeniden soruluyordu. Yanıt işin
önceliğine bakar (çizim önceliğindeki iş kilitsizdir), öncelik ise iş koşarken değişebiliyor: kare saati (`FrameClock`) bekleyen
işi kendi iş parçacığından çizim önceliğine yükseltir, WPF de (`Dispatcher.SetPriority`) işi önce uyandırıp yeni önceliği sonra
yazar. Arayüz işi arada başlatırsa başta kilit alınır, sonda iş çizim sayılır, kilit geri verilmez. Koşu o andan sonra durur;
pencere çalışmaya devam ettiği için nedeni görünmez.

- Karar iş başlarken bir kez verilir ve işle birlikte saklanır (`SimThread.Running`); biten iş kendi aldığını geri verir.
- Kare saatinin zamanlayıcısı baştan "yalnız çizer" diye bilinir (`SimThread.OnlyDraws`): yarışa denk gelen kare de kilit almaz.

Sıklığı: yalnız WPF'le yapılan denemede 300.000 işte 2, yani saniyede 165 karede kabaca çeyrek saatte bir; yüklü makinede daha
sık. Hata 0.15.11'de geldi (d3328224c). Onu `--journeys` buldu: 68 projelik gezinti bir dünyada "koşu ilerlemedi" dedi, bellek
dökümünde kilidin sahibi boşta bekleyen arayüzdü ve `_operations` 1'de kalmıştı. Sınama: öz sınamada `gate-once`.
