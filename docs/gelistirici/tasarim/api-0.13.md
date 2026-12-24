# 0.13 API ve başsız tasarımları

Yol haritasının 0.13 maddelerinin tasarımları. Bir madde koda geçmeden önce burada tasarlanır ve proje sahibi onaylar. Her başlık bir madde; başlıktaki kimlik yol haritasındaki kimliktir. Bir tasarım şunları söyler: yöntem adları, parametrelerin ve yanıtın JSON şeması, hata yanıtları, davranış ve sınırlar, uygulamadaki karşılığı, testler.

Sahibi: Test ve API oturumu. Arayüz tasarımları [Arayüz yönü](../../yol-haritasi/arayuz/#tasarim-013) sayfasında.

## Başsız render: kumaş, esnek gövde, açık su ve karmaşık geometri {#basliksiz-render-kumas}

Yol haritasında: `basliksiz-render-kumas` (0.13, P1). render.frame ve render videosu kumaşı parçacıklarıyla, esnek gövdeyi eğilmiş hâliyle, açık suyu dalgalarıyla, sıvıyı ve karmaşık CAD geometrisini uygulamadaki gibi çizer. Belirleyicilik: aynı dünya, tohum ve kamera her platformda aynı resmi verir (görüntü özeti testte tutulur); kumaşın, esnek gövdenin ve üretilen geometrinin (boolean, dolgu, delik, yuvarlatma) sonucu çalıştırmadan çalıştırmaya bit bit aynı. Bitti: her biri için bir test, başsız resim uygulamanın kaydıyla eşdeğer.

Durum: büyük kısmı yapıldı (c5119f55, bu kural gelmeden başlamıştı); kalanın tasarımı aşağıda, onayınızı bekler.

**Yapılan.** Başsız kamera katı gövdelerin yanında, kare başına kurulan görsel yüzeyleri de ışınla dener (`Automation/VisualSurfaces.cs`). Kumaş parçacıklarının üçgenleriyle, sıvı parçacıklarının çevresindeki yüzeyle (`LiquidSurface`, uygulamanın canlı hücresi), açık su dalgalarıyla, CAD parçası fizik zarfı yerine kendi ağıyla çizilir. Ağlar uygulamanınkiyle aynı kurulur; uygulamanın su ağı da çekirdekteki `VisualMeshes.Water`'dan gelir. Saydam gövdenin arkasındaki sıvı camın rengiyle harmanlanır. `analysis.frame` ve `analysis.video` kaydın tuttuklarını çizer (`ReplayMoment`). Kumaş ve göl şablonları çekirdekte.

**Kalan 1: esnek gövde uygulamadaki gibi.** Tekrar oynatmada esnek gövde bugün parça kutularıdır. Uygulamanın düzgün esnek ağı (`World/WorldScene.Flex.cs`) çekirdeğe `VisualMeshes.Flex(pieces, size, axis)` olarak taşınır; uygulama ve başsız kamera aynı fonksiyonu kullanır.

**Kalan 2: uygulamanın kaydıyla eşdeğerlik.** Uygulamaya `--snapshot … --fault render-equivalence:<şablon>` öz denetimi:

1. Şablon kurulur, 1 s koşar.
2. Sabit kamerayla uygulamanın görünümü nesne kimliği boyamasıyla (her nesne düz bir renk, ışıksız) bitmap'e çizilir.
3. Aynı kamerayla başsız `render.frame output=instance` alınır.
4. Her nesnenin iki maskesi karşılaştırılır.

Ölçüt: nesne başına kesişim/birleşim ≥ 0,90, toplam ≥ 0,95. Renk ve ışık karşılaştırılmaz.

**Kalan 3: platformlar.** Beş dünyanın 8 × 8 blok, 16 basamaklı resim özeti `HeadlessRenderTests`'te tutulur. Linux CI işinde farklı çıkarsa nedeni bulunur (sinüsün son biti, sıralama), özet platforma göre ayrılmaz.

**Testler.**
- `HeadlessRenderTests`: yapıldı.
- Eşdeğerlik öz denetimi: kumaş, göl, su bardağı, esnek gövdeler, CAD parçası.
- Esnek ağın uygulama ve çekirdekte aynı köşeleri verdiği bir birim testi.

## ESP32 hızlı modunda hesap zamanı {#h-esp32-hesap-zamani}

Yol haritasında: `h-esp32-hesap-zamani` (0.13, P1, hata). Hızlı modda çizimin kendi saati (`micros`, `millis`) ağır hesabı 0 µs görüyordu; yonga aynı işe 1,1–7,1 ms harcar. PID'in dt'si, zaman aşımları ve örnekleme hızı yanlış çıkıyordu.

Durum: yapıldı.

**Model.** Çizimin her kod satırı derlemede zaten çalışma zamanına başladığını söylüyor (`RW_LINE`, kesme noktaları için). Artık deyiminin yongada kaç çevrim tuttuğunu da söylüyor (`RW_LINE_C(yer, çevrim)`).

- Ayraçlı her döngü her turunda başlığının denetimini ve adımını, gövdesinin aynı satırdaki kısmını öder: `{`'in hemen içinde `RW_COST(n)`.
- Tek deyimli gövde aynı satırdaysa `{ RW_COST(n); deyim; }` ile sarılır.

Maliyet `Firmware/Esp32/SketchCost.cs`'te hesaplanır:

- işlemler (ad, sayı, işleç) × 0,45 çevrim;
- çağrı başına 12 çevrim;
- bilinen kütüphane çağrılarının maliyeti.

Çalışma zamanı çevrimleri görevin üstünde biriktirir. Bir sonraki Arduino çağrısıyla ya da 2400 çevrime (240 MHz'te 10 µs) ulaşınca simülasyon zamanına ekler, işlemcinin o anki saatiyle. Hiçbir şey çağırmayan döngü de saati ilerletir, kesmelere ve öteki görevlere yer açar. Tahmin belirleyicidir.

**Kalibrasyon.** `--esp32-compare` altı iş yükünü (CRC32, FFT, matris, sıralama, metin, PID) donanım uyumlu modun gerçek yonga derlemesiyle karşılaştırır. Tahmin ÷ yonga oranları: 2,07, 0,77, 1,25, 0,97, 1,10, 1,11. 16 Aralık'ta (`d8-2-2`) çekirdek boru hattının çevrimlerini sayınca ve tahmin kayan noktayı ayırınca: 1,96, 0,74, 1,08, 0,99, 0,99, 0,95. Tablo `ESP32_MODLARI.md`'de.

**Sınırlar.**
- Çizimin eklediği kütüphanelerin içi yalnız çağrılarıyla sayılır.
- Derleyicinin iyileştirmesi (birkaç işlemi tek komutta yapma) sayılmaz; sıkı tamsayı döngüsü iki kata kadar fazla okunur.
- Mikrosaniye doğruluğu donanım uyumlu modda.

**Testler.**
- `Esp32ComputeTimeTests`: 1 KB'lık CRC'nin süresi 100–2000 µs, 4 KB'lığın dört katı, iki koşuda aynı.
- `SketchLineHookTests`: kancalar ve döngü maliyetleri.

## Manyetik alan API'de {#em-alan-api}

Yol haritasında: `em-alan`ın (Fizik oturumu) başsız API'si. Alan modeli `em-alan`'da; burada onun API'ye bire bir açılması.

Durum: yapıldı.

**Yöntemler.**

| Yöntem | Parametreler | Yanıt |
|---|---|---|
| `field.at` | `x, y, z, earth=true` | `{b_t[x,y,z], magnitude_t, magnitude_g}` (`MagneticFieldAt`) |
| `field.lines` | `per_source=8, earth=false, max_points=600` | `[{points[[x,y,z]…]}]` (`MagneticFieldLines`) |
| `field.slice` | `corner, u, v, nu=24, nv=24, earth=true` | `{nu, nv, b_t[], magnitude_t[]}` (`MagneticFieldSlice`) |
| `field.cable_force` | `cable` | `{cable, force_n[x,y,z], magnitude_n}` (`MagneticForceOnCable`) |

**Hatalar.**
- `unknown_cable` (önerilerle);
- aralık dışı `per_source` (1–64), `max_points` (10–10000), `nu` ve `nv` (2–256): `expected` ile.

**Testler.** `ApiFieldTests`:
- mıknatısın eksenindeki alan yüzey akımı formülüyle binde bir içinde;
- dilimin ortası `field.at` ile aynı.

## Gerçek fiziksel checkpoint {#gercek-checkpoint}

Yol haritasında: `gercek-checkpoint` (0.13, P1). Anlık görüntü komutları baştan oynatmak yerine durumun kendisini tutar: gövdeler ve hızlar, eklemler, kondansatör gerilimleri ve bobin akımları, mikrodenetleyici belleği, sıcaklık alanları, sıvı parçacıkları, plastik şekil değiştirme, kablolar, rastgele sayı üreteçleri, bekleyen komutlar. Durum özeti (hash) ve iki durumun sayısal karşılaştırması; aynı andan dallanan deneyler. Bitti: geri yüklenen durumdan devam, baştan oynatmayla bit bit aynı.

Durum: yapıldı (17 Aralık): bellekte, `.rwstate` dosyasında ve `experiment.run`'ın `from_checkpoint`'inde.

**Dosya.** `.rwstate` bir zip: `manifest.json` (biçim, kimlik, zaman, özet, parçalar, sürüm: CoreSim'in ve çalışma zamanının modül kimlikleri), `state.bin` (durum: her nesne alan alan; oturum, parça kütüphanesi, bir türün statik alanındaki tekiller, türler ve yöntemler adıyla; JSON metniyle), `world.bin` (yüklendiği haliyle dünya) ve `calls.json` (yükleme ve o zamandan beri yapılan çağrılar). Dosya aynı sürümün herhangi bir oturumunda kendi dünyasını getirir; başka bir sürümün dosyası `checkpoint_version` ile reddedilir, `replay: true` onun çağrılarını yeniden yapar. Durum türleri, yöntemleri ve temsilcileri adlarıyla taşıdığı için elle hazırlanmış bir dosya açıldığında kod çalıştırabilirdi; dosyada bir de `signature` var (dört girdinin HMAC-SHA256'sı, kullanıcı başına `%LOCALAPPDATA%\RobotWinStudio\state.key`'deki 32 rastgele baytla). İmzası bu kullanıcının olmayan ya da sonradan değişmiş dosyanın durumu hiç okunmaz (`checkpoint_foreign`); `replay: true` çağrılarını yeniden yapar, bir porta ya da adrese bağlanacak olanları yapmaz (`left_out`). Yeniden yapılan çağrılar dosya yazmaz: yalnız dosya yazanlar günlüğe girmez, koşuyu da yürütenler (`sensors.record`, `fusion.slam`, `fusion.ekf`) dosyasız yapılır. Anahtarlarının karması süreçten sürece değişen sözlükler (nesne kimliği, demet) okunurken sıralarıyla yeniden doldurulur. Örnek dünyalarda dosya 30 KB ile 0,6 MB arası (su bardağı 5,7 MB), yazma 30–250 ms, okuma 10–110 ms.

**Dallanan deneyler.** `spec.from_checkpoint`: her koşu checkpoint'in kendi kopyasından başlar, `duration` oradan sayılır. Etkenler dünyanın kurulum ayarları olamaz (dünya kurulmuş); o anda verilen komutlardır: `actuator.<ad>.voltage|duty|speed|torque|angle`. Tekrar bir: rastgele üreteçler durumun parçası, her tekrar aynı koşu olurdu.

**Uygulamada değişen.** Alt sistem başına `IStateful` yerine koşucunun eriştiği her nesne bütünüyle kopyalanır (`StateCopy`): böylece bir alt sistem yeni bir alan edindiğinde checkpoint geride kalmaz. Dizgiler, türler, alanı olmayan nesneler ve bir türün kendi statik alanlarında tuttuğu tekiller paylaşılır; kapanışlar kopyalanan hedefleriyle yeniden kurulur; kimliğe göre anahtarlanmış sözlükler sıralarıyla yeniden doldurulur. Yerel tutamaç, iş parçacığı ya da süren bir `Task` tutan koşu günlükten oynatılır (`replayed`). Özet, her değerin SHA-256'sı; duvar saati ölçümleri (adım süreleri, ayrılan bayt, yan yana çözme kararının ölçüleri) ve adım içi geçici tamponlar dışarıda. `parts`, koşucunun üyeleri ve `session`'dır.

**Bugün.** `sim.snapshot` ve `sim.restore` dünyayı baştan yükleyip o ana kadarki çağrıları yeniden oynatır (günlük). Uzun bir koşuda restore koşunun kendisi kadar sürer.

**Model.** Her alt sistem durumunu kendisi yazar ve okur: `IStateful { string Part; int Version; void Save(StateWriter); void Load(StateReader); }`. Yazıcı ikili ve küçük endian'dır, double'lar bit bit yazılır.

| Parça | Ne tutulur |
|---|---|
| `bodies` | konum, yönelim, hız, açısal hız, uyku, uyarlanır adım |
| `joints` | birikmiş itmeler, sürücü hedefleri, sınır durumları |
| `circuit` | düğüm gerilimleri, kondansatör gerilimleri, bobin akımları, Newton'un son çözümü, hasarlar |
| `firmware` | AVR (yazmaçlar, SRAM, EEPROM, zamanlayıcılar, USART tamponları); Xtensa emülatörü (yazmaçlar, bellek, çevre birimleri) |
| `thermal` | ısı düğümleri ve 3B ızgaralar |
| `liquids` | parçacık konumları ve hızları, buhar parçaları |
| `plastic` | kalıcı şekil değiştirme, kırıklar |
| `cables` | ip parçacıkları, fişler |
| `cloth` | parçacıklar, katlanmalar |
| `rng` | her gürültü kaynağının iç durumu |
| `pending` | gecikmedeki komutlar, bekleyen olaylar |

**Yöntemler.**

| Yöntem | Parametreler | Yanıt |
|---|---|---|
| `sim.checkpoint` | `{name?, path?}` | `{id, time, hash, bytes, parts: {bölüm: {version, bytes, hash}}}` |
| `sim.checkpoint_restore` | `{id \| path}` | `{id, time, hash, took_s}` |
| `sim.checkpoint_diff` | `{a, b, tolerance?=0}` | `{equal, parts: {bölüm: {equal, max_abs, first: {key, a, b}}}}` |
| `experiment.run` | yeni `spec.from_checkpoint` | her koşu o andan başlar (aynı andan dallanan deneyler) |

- `path` verilince dosyaya `.rwstate` yazılır: zip, `manifest.json` (sürüm, commit, dünya özeti, parça sürümleri) ve parça başına bir dosya.
- `hash` SHA-256'dır, parçaların sırasıyla.

**Hatalar.**
- `unknown_checkpoint`;
- `checkpoint_mismatch`: dünya özeti farklı (`received`: dosyanınki, beklenen: yüklü olanınki);
- `checkpoint_version`: parça sürümü eski;
- `world_modified: false` her zaman, çünkü geri yükleme önce bütün parçaları okur, sonra yazar.

**Sınırlar.** ESP32 hızlı modunun yerel DLL'i: çizimin global değişkenleri ve yığını DLL'in kendi belleğindedir. `rw_memory` dışa aktarımıyla veri bölümü ve yığın tutulur; iş parçacığı yığınları tutulamaz. Bu yüzden hızlı modda kart, o kart için günlükten oynatılır ve yanıtın `parts.firmware.replayed` alanında söylenir. Donanım uyumlu mod tam tutulur.

**Uygulamada.** Zaman çizelgesindeki "Buradan dallan" düğmesi aynı checkpoint'i kullanır (arayüz tasarımı ana oturumda).

**Testler.**
- Her şablon için 1 s koş, checkpoint, 1 s koş → A; geri yükle, 1 s koş → B. A ile B'nin özetleri eşit (bit bit).
- Dosyaya yaz, yeni oturumda yükle, aynı.
- İki farklı anın farkı sıfırdan büyük ve doğru parçada.
- Bozuk ya da eski dosya reddedilir, dünya değişmez.

## Olay anında ve istenen anda render {#render-olay}

Yol haritasında: `render-olay` (0.13, P1). render.frame ve video bir olayın (kopma, çarpışma, en yüksek akım, en yüksek sıcaklık) öncesi ve sonrasında, istenen anda; sıcaklık, sıvı, kablo, kumaş ve şekil değiştirme geçmişi kayıtlı; ara değerlenmiş kare öyle işaretlenir. Sabit renk ölçeği (en küçük, en büyük, palet, logaritmik), şekil değiştirme büyütmesi, katmanların üst üste bindirilmesi; derinlik, nesne kimliği ve segmentasyon haritaları, pikselden nesne sorgusu.

Durum: kısmen. Yapılanlar: olay, tepe ve zaman anı (`moment`, `unknown_event`, `out_of_range`), iki örnek arasında gövdelerin ara konumu ve `interpolated`/`sample_time` (videoda * ile), kaydın bütünü üzerinden sabit ölçek ve `scale` {min, max, palette, log}, `overlays` [{kind, alpha}], `deform_scale` (çözülmüş parçanın bükülmüş yüzeyi), `render.pick`. Kalan: ısı ızgaraları, sıvı, kablo ve kumaş geçmişinin kayıt hızı ve bellek sınırı ayarı (`record`), piksel başına (düğüm başına) gerilme ve sıcaklık rengi; bugün parça başına tek renk.

**Yöntemler.** `analysis.frame` ve `analysis.video` anı üç yoldan alır:

- `time` (bugünkü);
- `event: {code?, source?, index=0}`: kaydın olaylarından biri (`part_failed`, `impact`, `cable_break`…), `offset_s` ile öncesi ya da sonrası;
- `peak: {channel, of: max|min}`: bir kanalın en büyük ya da en küçük anı (en yüksek akım, en yüksek sıcaklık).

`analysis.video` için `around: {event|peak, before_s=0.5, after_s=0.5}` verilir.

Yanıt `sample_time` (en yakın kayıt örneği) ve `interpolated` taşır. İki örnek arasında ara değerlenmiş kare `true` döner ve videonun altyazısında işaretlenir.

**Renk ölçeği.** `scale: {min?, max?, palette: viridis|inferno|coolwarm|grey, log: false}`. Verilmezse kaydın bütününün aralığı alınır, kare kareye değişmez; yanıtta kullanılan ölçek döner.

**Diğer seçenekler.**
- `deform_scale`: şekil değiştirmenin büyütmesi; FEM düğüm kaymaları ölçekle çarpılarak çizilir.
- `overlays: [{kind, alpha}]`: birden çok katman üst üste.

**Pikselden nesne.** Yeni `render.pick {x, y, eye, target, fov_deg, time?}` → `{object, name, class, point, normal, distance, value?}`. `value`, o katmanın değeridir (sıcaklık, gerilme).

**Kayıt.** Isı ızgaraları, sıvı parçacıkları, kablo ipleri, kumaş ve FEM şekil değiştirmesi analiz kaydına girer (bugün kısmen). Kayıt hızı ve bellek sınırı `record` ayarıyla.

**Hatalar.**
- `unknown_event`: `received` istenen kod; `suggestions` kayıttaki kodlar.
- `out_of_range`: zaman kaydın dışında.

**Sınırlar.** Kayıt hızından kısa olaylar (birkaç ms'lik darbe) ara değerlenir ve işaretlenir. Şekil değiştirme yalnız FEM ile çözülen parçalarda.

**Testler.**
- Düşen kutu: `event: impact` karesi çarpma anında (zemin teması).
- `peak` en yüksek akımın zamanını verir.
- Sabit ölçekle iki kare aynı rengi aynı değere verir.
- `render.pick` bilinen bir noktanın nesnesini ve uzaklığını verir.

## Sonuç sorguları ve otomatik olay tespiti {#sonuc-sorgu}

Yol haritasında: `sonuc-sorgu` (0.13, P1). Kanallar üzerinde en küçük/en büyük ve zamanı, ortalama, RMS, integral, türev, yüzdelik, eşik geçişi ve üstünde kalma süresi, yerleşme ve aşım, FFT, korelasyon, faz farkı; birimleri ve örneklemesiyle. Noktada, çizgi boyunca, yüzeyde ve kesitte alan sorguları. Bir deneyin önemli olayları (aşırı akım, sıkışma, aşırı ısınma, akma, salınım, kablo kopması, yakınsamama) zamanı, nesneleri ve önem derecesiyle kendiliğinden listelenir.

Durum: yapıldı. Tasarımdan farkları: sıcaklık, gerilme ve yer değiştirme `object` ister ve noktalar parçanın ekseninde verilir (hız ve basınç dünya ekseninde, yalnızca 3B akışta); `severity` süzgeci o ve daha ağır olanları verir; parçaların kırılması ayrı `break` türüyle gelir; bulgular olay günlüğüne ikinci kez yazılmaz (çoğu zaten bir olaydan okunur).

**Kanal sorguları.** `analysis.query {channel | channels[], op, from?, to?, …}` → `{value, unit, at?, samples, rate_hz}`. İşlemler:

- `min`, `max` (zamanıyla), `mean`, `rms`, `integral` (yamuk), `derivative` (merkezi fark, kanal olarak döner), `percentile {p}`;
- `crossings {level, direction}`, `time_above {level}`;
- `settling {band=0.02}`, `overshoot`;
- `fft {window: hann}`: tepeler `[{hz, amplitude}]`;
- `correlation {with}`, `phase {with, hz}`.

Birim kanalınkinden türer: integralde birim × s, türevde birim/s.

**Alan sorguları.** `analysis.field {kind: temperature|stress|displacement|velocity|pressure, time, at}`. `at` üç biçimde verilir:

- nokta `[x, y, z]`;
- doğru `{from, to, n}`;
- düzlem `{origin, normal, size, n}`.

Yanıt değerler ve birimdir; ızgara dışındaki nokta `null` döner.

**Olay tespiti.** `analysis.findings {severity?, kinds?}` → `[{code, time, until?, objects[], severity: info|warning|critical, value, unit, limit, message}]`. Kurallar parçaların kendi sınırlarından okunur (veri sayfası değerleri):

| Kod | Ne zaman |
|---|---|
| `overcurrent` | akım anma değerinin üstünde |
| `stall` | motor akım çekiyor, mil durmuş, 0,2 s'den uzun |
| `overheat` | sıcaklık parçanın sınırının üstünde |
| `yield` | von Mises akmanın üstünde |
| `oscillation` | büyüyen genlikli FFT tepesi |
| `cable_break` | kablo koptu |
| `nonconvergence` | çözücünün yakınsamadığı adımlar |

Her biri olay günlüğüne de girer.

**Hatalar.** `unknown_channel` (önerilerle), `invalid_param` (`level` yok, `p` 0–100 dışında).

**Sınırlar.** FFT eşit aralıklı örnek ister; kayıt öyledir. Alan sorguları yalnız çözülen parçalarda.

**Testler.** Bilinen sinüs ve basamak kanallarında her işlem analitik değeriyle. `findings`, bilerek aşırı yüklenen motorda `stall` ve `overheat` verir, sakin dünyada hiçbir şey vermez.

## Sayısal güvenilirlik raporu {#guvenilirlik-raporu}

Yol haritasında: `guvenilirlik-raporu` (0.13, P1). Her koşunun sonunda: enerji (var), momentum ve kütle korunumu, eklem kısıt hatası, en derin iç içe geçme, Kirchhoff artıkları, ısı bilançosu, FEM ağ ve zaman adımı duyarlılığı, CFD artıkları; modellerin geçerlilik sınırı aşımı. Aynı deneyi birkaç zaman adımı ve ağ çözünürlüğünde koşturan otomatik yakınsama çalışması.

Durum: yapıldı. Tasarımdan farkları: momentum ve kütle korunumu ile ısı bilançosu ayrı denetim değil, enerji defterinin açıklanamayan payında görünür; yakınsama çalışması mevcut time_step_check, order_check ve mesh_check ile yapılır, yeni bir toplu çalışma eklenmedi; analiz raporuna "Güvenilirlik" bölümü otomatik-rapor maddesine kaldı. Test: kaba adımlı sarkacın adım payı ince adımlınınkinin üç katından büyük; enerji kaçıran dünya testi yerine düşen kutunun enerji denetimi ok.

**Yöntem.** `analysis.reliability` (`analysis.run`'dan sonra) → `{verdict: ok|caution|unreliable, reasons[], checks: {…}}`. Denetimler:

| Denetim | Kaynak | Eşik |
|---|---|---|
| `time_step` | `time_step_check`: yarım adımla koşunun farkı | göreli fark < %2 ok, < %10 caution |
| `order` | `order_check`: çözücü sırası değişince fark | aynı eşikler |
| `energy` | enerji defterinin açıklanamayan payı | < %1 ok, < %5 caution |
| `contacts` | en derin iç içe geçme, `model_limits` | sınırın altında ok |
| `circuit` | Newton yakınsamaması, adım küçültmeleri | sıfır ok |
| `fem` | `mesh_check`: ağ yarıya inince gerilmenin değişimi | < %5 ok |
| `cfd` | geçiş sayısı, kalan (residual) | ayara göre |
| `determinism` | aynı tohumla iki kısa koşunun özeti | eşit ok |

Her denetim `{status, value, unit, threshold, note}` döner. Çalıştırılmamış bir denetim `status: skipped` ve onu açan ayarla gelir.

**Hatalar.** `not_loaded`, `unsupported` (analiz yok).

**Sınırlar.** Denetimler ek koşu ister. `time_step_check` ve `order_check` koşuyu iki katına çıkarır, bu yüzden varsayılan kapalıdır ve yanıt bunu söyler.

**Uygulamada.** Analiz raporuna "Güvenilirlik" bölümü olarak girer (`otomatik-rapor` ile).

**Testler.**
- Kaba adımlı yay-kütle `caution` ya da `unreliable` verir, ince adımlı `ok`.
- Bilerek enerji kaçıran (muted) bir dünya `energy: caution`.

## Yapay zekâ için açık hata yanıtları {#h-hata-bicimi}

Yol haritasında: `h-hata-bicimi` (0.13, P1). Hata yanıtı alanı, gelen değeri, önerileri, beklenen aralığı, dünyanın değişip değişmediğini (world_modified) ve yeniden denenebilirliğini (recoverable) verir.

Durum: yapıldı (4f7bb9a9); kalan `expected`'ın tasarımı aşağıda.

**Yapılan.** Her hatanın `error.data`'sı şunları taşır:
- `reason`, `param`;
- `received`: o parametre için gönderilen;
- `suggestions`: malzeme, sıvı, parça, parametre ve ayar adı için en yakınları;
- `world_modified`: istek simülasyonu değiştirdiyse `true` (`time` ile);
- `recoverable`: sunucunun kendisi çökmedikçe `true`.

`world.edit` her işlemi önce denetler, sonra uygular (hep ya da hiç).

**Kalan: `expected`.** Beklenen: `{type: number|integer|string|boolean|object|array, min?, max?, one_of?[], unit?}`.

- `J.Num(p, name, min, max)` ve `J.Int` aralığını, seçim listeleri `one_of`'u doldurur.
- `api-tam-sema`'nın şemasından otomatik gelir; o madde yapılınca her parametre için tutarlı olur.

**Testler.** `ApiParameterCheckTests` (yapıldı); `expected` için: aralık dışı sayı `{min, max}`, yanlış seçim `{one_of}` verir.

## Kumaşın fiziksel durumu APIden okunur {#h-kumas-durum}

Yol haritasında: `h-kumas-durum` (0.13, P1). Kumaşın parçacık konumları, gerilmesi, bükülmesi ve katlanmaları APIden okunabilir.

Durum: yapıldı (cloth.list, cloth.state; `ClothSheet.State()`). `contacts` alanı yok: temaslar `h-temas-kuvvet`in `contacts.list`inde.

**Yöntem.** `cloth.state {id, positions=false, max_points=20000}` →

```json
{"id": "O3", "nx": 25, "ny": 25, "particles": 625, "pinned": [0, 24],
 "stretch": {"max": 0.031, "mean": 0.004, "where": [x, y, z]},
 "shear": {"max_deg": 4.2},
 "bend": {"max_curvature_1_m": 180, "where": [x, y, z]},
 "folds": [{"from": [x, y, z], "to": [x, y, z], "angle_deg": 168}],
 "creased": true, "contacts": 212, "kinetic_j": 0.0012,
 "positions": [x0, y0, z0, …]}
```

- `stretch`: kenar kısıtlarının boyunun dinlenme boyuna oranı − 1.
- `shear`: kayma kısıtlarının açısı.
- `bend`: komşu üçgenlerin dihedral açısından eğrilik.
- `folds`: dihedral açısı 120°'yi geçen ardışık kenar zincirleri.
- `creased`: kalıcı kırışık; `ClothSheet.Creased`.

`cloth.list` → `[{id, name, nx, ny, kinetic_j, creased}]`.

**Hatalar.** `unknown_object` (önerilerle); kumaş olmayan nesne `invalid_param` (`expected: cloth`).

**Sınırlar.** `positions` en çok `max_points` parçacık; fazlası seyreltilir ve `stride` döner.

**Testler.**
- Köşelerinden asılı örtü: en büyük gerilme köşelerde, değeri kenar kısıtının kuvvet dengesinden.
- Ortasından katlanan şerit: tek `fold`, açısı katlanmanınkiyle.
- Düz duran örtü: `folds` boş.

## Temas kuvvetleri ve darbe süresi raporlanır {#h-temas-kuvvet}

Yol haritasında: `h-temas-kuvvet` (0.13, P1). Her temasın normal ve sürtünme kuvveti, temas noktası ve darbenin süresi raporlanır.

Durum: yapıldı (`contacts.list`; darbe olayının `peak_force_n`, `duration_s`, `relative_speed_m_s`, `impulse_ns` alanları). Darbe süresi açılıp kapanan temasla değil, malzeme çiftinin temas süresiyle (yuvarlakta Hertz) ölçülür; analiz kaydına kaydedilen dosyalarda olayların bu alanları tutulmaz.

**Canlı temaslar.** `contacts.list {object?, min_force_n=0}` → `[{a, b, a_name, b_name, point: [x, y, z], normal: [x, y, z], normal_force_n, friction_force_n, slip_speed_m_s, penetration_m, since_s}]`. Kaynak, çözücünün son adımdaki temas manifoldu ve birikmiş itmeler: kuvvet = itme / adım.

**Darbeler.** Bir çiftin teması başladığında ölçüm açılır, bittiğinde (iki adım temassız) kapanır. `impact` olayı şunları taşır:
- `peak_force_n`;
- `duration_s`;
- `impulse_ns`;
- `relative_speed_m_s`.

**Rapor.** `analysis.report` `contacts.bodies[]` `peak_normal_n`, `peak_friction_n`, `contact_time_s` ile genişler. `contacts.impacts[]` `duration_s` ve `impulse_ns` taşır.

**Hatalar.** `unknown_object`.

**Sınırlar.** Adımdan kısa darbe bir adım sürer görünür: `duration_s` adımdır ve `resolved: false` döner.

**Testler.**
- Eğik düzlemdeki kutu: normal = m·g·cos θ, sürtünme = m·g·sin θ (%1).
- Çelik bilyenin çelik levhaya çarpması: temas süresi Hertz'in analitik değeriyle (%15), itme = m·Δv (%2).

## Isıl en büyük, ortalama ve iç sıcaklık ayrı {#h-isil-ayrim}

Yol haritasında: `h-isil-ayrim` (0.13, P2). Bir parçanın yüzey ve iç sıcaklığı, en büyüğü ve ortalaması ayrı ayrı okunur.

Durum: yapıldı (`thermal.list`). `thermal.get`in en sıcak ve en soğuk noktası yok: o noktalar `analysis.heat_field`de.

**Yöntem.** `thermal.list` her nesne için şunları verir: `temperature_c` (bugünkü, en sıcak dış yüzey, geri uyum), `surface_max_c`, `surface_mean_c`, `core_c`, `mean_c`, `min_c`.

- Yüzey düğümleri: ızgaranın havaya ya da başka gövdeye bakan hücreleri.
- `core_c`: kütle merkezine en yakın iç hücre.
- `mean_c`: kütleyle ağırlıklı ortalama.
- Tek düğümlü (topak) parçada hepsi aynıdır ve `lumped: true` döner.

`thermal.get {object}` bunlara ek olarak `hottest: [x, y, z]` ve `coldest: [x, y, z]` verir.

**Hatalar.** `unknown_object`.

**Testler.**
- Dışarıdan ısıtılan küp: yüzey > ortalama > çekirdek.
- İçten ısıtılan (direnç) küp: çekirdek en sıcak.
- Topak parça: dördü eşit.

## Atomik ve geri alınabilir API işlemleri {#api-atomik}

Yol haritasında: `api-atomik` (0.13, P0). Bir yazma çağrısı ya bütünüyle olur ya hiç olmaz; her yazma geri alınabilir (api.undo) ve dünyadaki değişikliği fark olarak verir.

Durum: yapıldı. `edit.undo`, `edit.redo` (ve `world.undo`, `world.redo`), dört düzenleme yönteminde `dry_run`; reddedilen çağrının dünyayı, koşuyu ve ayarları değiştirmediği `ApiAtomicityTests` ile her durum değiştiren yöntem için denetlenir. Bilinmeyen parametre adlarının reddi `api-tam-sema` ile gelir.

**Kural.** Durumu değiştiren her yöntem önce bütün parametrelerini denetler, sonra uygular. Yarıda kalan bir değişiklik yoktur. Bugün `world.edit`, `world.reset` ve `energy.balance` böyle. Kalanlar tek tek ele alınır: `actuator.set`, `sensor.add`, `circuit.edit`, `pcb.edit`, `model.edit`, `firmware.set`, `plc.set`, `switch.set`.

**Geri alma.** Tasarımı değiştiren yöntemler (`world.edit`, `circuit.edit`, `pcb.edit`, `model.edit`) bir geri alma yığınına tasarımın önceki hâlini koyar.

- `undo {steps=1}` ve `redo` → `{undone: [method], world}`.
- Yığın en çok 50 adımdır.
- Koşunun kendisi (simülasyon zamanı) geri alınmaz; o `gercek-checkpoint`'tir.

**Kuru deneme.** Aynı yöntemler `dry_run: true` alır. Değişiklik denetlenir, uygulanmaz; yanıt ne değişeceğini söyler: `{would: {added[], removed[], changed[]}}`.

**Hatalar.** `nothing_to_undo`; reddedilen istek her zaman `world_modified: false`.

**Testler.** Her durum değiştiren yöntem için hatalı bir parametre gönderilir; öncesi ve sonrası checkpoint özeti eşit olmalıdır (`gercek-checkpoint`'in özetiyle). `undo` ve `redo` tasarımı bit bit geri getirir.

## Tam tipli, kendini açıklayan API {#api-tam-sema}

Yol haritasında: `api-tam-sema` (0.13, P0). Her yöntemin parametreleri tipi, birimi, varsayılanı, sınırları, yan etkileri ve örneğiyle şemada; parçalar, malzemeler, sensörler, çözücüler, render katmanları ve dosya biçimleri çalışırken keşfedilir.

Durum: yapıldı, tasarımdan farkıyla. Bildirimsel tablo yerine her yöntemin zaten yazılı olan imzası ayrıştırılıyor (`ApiMethodSchema`): 140'ı aşkın yöntem tek seferde şemalı oldu ve imza ile şema ayrılamaz. `api.schema {method}`, `api.openrpc`; bir yöntemin parametresinden bir harf kaymış ad önerisiyle reddedilir, hiçbir yöntemin okumadığı uzak ad uyarıyla yanıtlanır; bir yöntemin imzasında unutulmuş ama başka yerde okunan ad (`ApiParamNames`, kaynaktan; bir test eşit tutar) asla reddedilmez. Aralık hataları `expected` taşır. Sınır: sonuçların şeması imzanın sonuç tanımı kadardır; birimler imzada yazılı olduğu kadar.

**Bugün.** Her yöntemin bir yardım dizgesi var (`methods`). `api.schema` yalnız gözlemlerin, eylemlerin, olayların ve `sim.step`'in şemasını verir.

**Model.** Yöntemler bildirimsel bir tablodan kurulur:

```csharp
Method("analysis.run")
  .Param("seconds", Num(0.01, 600, "s"), 2)
  .Param("accuracy", OneOf("fast", "standard", "fine", "reference"), "standard")
  .Param("fem", Obj(...))
  .Result(Ref("analysis_summary"))
  .Errors("not_loaded", "invalid_param")
  .Example(...)
```

Okuma (`J.Num` vb.) aynı tablodan yapılır. Böylece şema ile davranış ayrılamaz ve `h-hata-bicimi`'nin `expected`'ı buradan gelir.

**Yöntemler.**
- `api.schema {method?}` → JSON Schema 2020-12: her yöntemin `params` ve `result`'ı, birimler (`x-unit`), aralıklar, seçimler, varsayılanlar, örnekler, hata kodları.
- `api.openrpc` → OpenRPC 1.3 belgesi; istemci üreticileri için.
- `methods` aynen kalır.

**Hatalar.** `unknown_method` (önerilerle).

**Sınırlar.** Geçiş adım adım yapılır: tabloya taşınmamış yöntemin şeması `x-partial: true` ile yalnız yardım dizgesini taşır.

**Testler.**
- Her yöntemin şeması var.
- Testlerdeki bütün istek ve yanıtlar şemaya göre doğrulanır (bir test bütün API testlerinin trafiğini kaydedip denetler).
- OpenRPC belgesi resmî şemasına uyar.

## Koşul ya da olay gerçekleşince duran koşu {#kosul-durdur}

Yol haritasında: `kosul-durdur` (0.13, P1). Bir koşu bir koşul (motor sıcaklığı 80 °Cyi geçince), bir olay (kablo koptuğunda), denge ya da doğruluk sınırı aşılınca durur; o anda anlık görüntü, render ve ölçüm alınır, isteğe bağlı başka bir deney başlar.

Durum: yapıldı (`sim.run_until`, deneyde `stop_when`). Tasarımdan farkı: geçişin anı adım içinde ara değerlenmez; `time` koşulun ilk tuttuğu denetimdir, çözünürlüğü `check_every_s`.

**Yöntem.** `sim.run_until {until, timeout_s, check_every_s?=adım}` → `{met, time, reason: condition|event|timeout, values: {…}, event?}`.

`until` üç biçimden biridir:
- bir ifade: `{expr: "Kutu.z < 0.05 && t > 0.2"}`, mevcut ifade dili (`Sdk/Expressions`), kanalları ve nesne alanlarını okur;
- bir olay: `{event: {code: part_failed|impact|cable_break|threshold, source?}}`;
- `{any: [...]}` ya da `{all: [...]}`.

**Deneyde.** `experiment.run` `spec.stop_when` aynı biçimi alır. Koşu koşul gerçekleşince biter; ölçütler o ana kadar alınır, `stopped_at` döner.

**Hatalar.**
- İfade sözdizimi: `invalid_param`, `received` ifade, `message` sütunu söyler.
- Bilinmeyen nesne: `unknown_object`.
- Gerçekleşmezse hata değildir: `met: false, reason: timeout`.

**Sınırlar.** Koşul adım sonunda denetlenir; geçişin tam anı adım içinde doğrusal ara değerlemeyle `time` olarak verilir (`interpolated: true`).

**Testler.**
- Düşen kutu `z < 0.05`: zaman analitik serbest düşüşle bir adım içinde.
- `event: impact` ilk çarpmada durur.
- `timeout` dünyayı o ana getirir.

## Geometri ve bağlantı sorguları {#geometri-sorgu}

Yol haritasında: `geometri-sorgu` (0.13, P1). Her nesnenin yüzleri, kenarları, bağlantı noktaları, kütle merkezi ve atalet tensörü, ağı ve çarpışma geometrisi; ışın, hacim içi, en yakın nokta, çarpışma öngörüsü, açıklık, montaj denetimi, elektrik ve mekanik bağlantı çizgesi, serbestlik derecesi. Sonuçlar dünya, nesne ve CAD koordinatları arasında dönüştürülür.

Durum: yapıldı. Tasarımdan farkı: `exact` seçeneği yok; mesafe fizik şekilleri üzerinden (CAD parçasında dışbükey parçaları), küre merkezi ve yarıçapıyla, silindir kenarlarıyla.

**Yöntemler.**

| Yöntem | Yanıt |
|---|---|
| `geometry.bounds {object}` | `{min, max, size}` (dünya), `local: {min, max}` |
| `geometry.mass {object}` | `{mass_kg, com: [x, y, z], inertia: [[…]], volume_m3, material}` |
| `geometry.distance {a, b}` | `{distance_m, point_a, point_b, touching}` (en yakın noktalar; içe geçmişse eksi derinlik) |
| `geometry.raycast {from, direction, max_m}` | `{hit, object, point, normal, distance_m}` |
| `geometry.overlap {a?, b?}` | iç içe geçen çiftler `[{a, b, depth_m}]` |
| `world.graph` | `{nodes: [{id, name, kind}], edges: [{a, b, kind: joint|cable|mount|contact, id}]}`: bağlantı grafiği; bir nesnenin neye takılı olduğu, devrenin hangi kablosu hangi parçaları bağladığı |

**Hatalar.** `unknown_object` (önerilerle).

**Sınırlar.** Mesafe fizik şekilleri üstündendir (CAD parçasında dışbükey parçalar). `exact: true` ile görsel ağ üstünden BVH'le hesaplanır, daha yavaştır.

**Testler.**
- İki küpün mesafesi analitik.
- Kütle ve eylemsizlik bilinen şekillerde formülle.
- Grafikte servo kolu servoya, servo şaseye bağlı.

## Başsız render: çözünürlük ve kamera {#render-kamera}

Yol haritasında: `render-kamera` (0.13, P1). 720p–4K ve üstü; perspektif ve ortografik; ön, arka, yan, üst ve izometrik görünüm; nesneye yakınlaşma, nesneyi izleyen kamera, kesit, nesne gizleme ve saydamlaştırma, patlatılmış görünüm, saydam arka planlı PNG, kırpılmış bölge.

Durum: yapıldı (6 Aralık). Yapılanlar: 4096 piksele kadar ve 64 MB sınırı, `focal_mm` ve `sensor_mm`, ortografik, `samples`, hazır `view`ler, `hide`, `camera.add/list/remove` ve izleyen kamera; 6 Aralık'ta `section` (kesit düzlemi), `ghost` (saydamlaştırma), `background: transparent` (RGBA ve PNG) ve `crop`. 0.14'e kalan: resmin çekirdeklerde parça parça çizilmesi (ışın kamerasının döngüsü paylaşılan durum tutuyor) ve patlatılmış görünüm (koşunun gövdelerini oynatmadan bir sahne kopyası ister).

**Çözünürlük.** `width` ve `height` 4096'ya kadar. Resim parçalar (tiles) hâlinde çekirdeklerde yan yana çizilir. Bellek sınırı yanıt başına 64 MB'tır; üstü `invalid_param`, `expected` ile.

**Kamera modeli.**
- `fov_deg` ya da `focal_mm` ve `sensor_mm: [w, h]`;
- `projection: perspective|orthographic` (`ortho_height_m`);
- `lens: {k1, k2, p1, p2}` (mevcut bozulma);
- `exposure`;
- `samples: 1|4|16` (kenar yumuşatma, piksel başına ışın).

**Adlı kameralar.** `camera.add {name, eye, target | follow: object, offset}` dünyaya kaydedilir. `render.frame {camera: name}` kullanır. `camera.list` ve `camera.remove` vardır. Uygulamadaki görünüm kayıtlarıyla aynı kayıttır.

**Hatalar.** `unknown_camera` (önerilerle), `invalid_param` (aralık).

**Testler.**
- Ortografik kamerada küpün kenarı piksel olarak ölçeğiyle.
- `focal_mm` ile `fov_deg` aynı resmi verir.
- 4096 × 4096 kare bellek sınırı içinde.
- `follow` hareket eden nesneyi ortada tutar.

## Bilimsel analiz katmanları renderda {#analiz-katmanlari}

Yol haritasında: `analiz-katmanlari` (0.13, P1). Gerilme (von Mises, asal), sıcaklık ve ısı akısı, hız, basınç, girdap ve akış çizgisi, gerçek ve büyütülmüş şekil değiştirme, temas ve eklem kuvvetleri, titreşim biçimleri, akım yoğunluğu ve gerilim düşümü, kaldırma merkezi; birden çok katman üst üste; renk ölçeği, birim ve büyütme elle.

Durum: kısmen. Yapılanlar: `analysis.frame` katmanları `safety_factor`, `displacement`, `velocity`, `contact_forces` (oklar), `streamlines`; çözülmüş parçada düğüm başına renk (VisualSurface köşe renkleri), `legend`, `notes`, `unknown_overlay`; canlı `render.frame` analiz türlerine `unsupported`. Kalan: `strain`, `heat_flux`, `pressure` (kayıtta parça başına yok), asal gerilmeler, akım yoğunluğu ve gerilim düşümü, titreşim biçimleri, kaldırma merkezi; çizgiler örtülmeyi hesaba katmaz.

**Katmanlar.** `render.frame` ve `analysis.frame` `overlays: [{kind, alpha=1, scale?}]` alır:

- `stress` (von Mises), `strain`, `displacement` (`deform_scale` ile), `safety_factor`;
- `temperature`, `heat_flux`;
- `velocity`, `pressure` (CFD kesiti ya da yüzeyde);
- `streamlines` (çizgi);
- `contact_forces` (oklar);
- `fatigue`.

Her katman kendi renk ölçeğini (`render-olay`) ve yanıtta açıklamasını döner: `legend: {kind, unit, min, max, palette}`.

**Kaynak.** Değerler analiz kaydından gelir. Canlı `render.frame`'de yalnız canlı olanlar (sıcaklık, hız, temas) vardır; ötekiler `unsupported` döner ve `analysis.run`'ı önerir.

**Hatalar.** `unknown_overlay` (önerilerle); çözülmemiş parça için katman yoktur ve `notes`'ta söylenir.

**Testler.**
- Ucundan yüklü kirişte `stress` katmanının en kırmızı pikseli ankastre uçta.
- `temperature` sıcak parçada.
- İki katmanın üst üste binmesi `alpha` ile karışır.

## Mühendislik belgelerinin başsız görüntüsü {#belge-goruntu}

Yol haritasında: `belge-goruntu` (0.13, P1). Şema (bütünü, seçili parça, vurgulanmış hat), PCB (üst, alt, katmanlar, 3B), CAD (teknik resim, kesit, ölçü, ağ), montaj (patlatılmış, eklemler), yazılımın pin eşleşmesi, PLC (merdiven, FBD), osiloskop ve mantık analizörü, FEM ve CFD, malzeme eğrisi başsızda resim olarak alınır.

Durum: kısmen. Yapılanlar: `doc.render` kind schematic (çekirdekte SchematicPlot: parça gövdesi kütüphane kutusuyla, pinler, referans ve değer, teller, bağlantı noktaları, etiketler, sayfa sembolleri; `net` vurgusu, `part` işareti, `page`), kind pcb (BoardPlot ile SVG ve PDF, `layers` ya da `side`), kind model (ışın kamerasıyla PNG; çekirdekte PngImage). Kalan: şemanın PNG ve PDF'i, sembollerin kütüphane çizimiyle (bugün gövde kutusu), PCB'nin PNG'si ve 3B görünümü, teknik resim, montaj, PLC, osiloskop ve malzeme eğrisi.

**Yöntem.** `doc.render {kind, path?, format: png|svg|pdf, width?, height?, …}`:

- `kind: schematic`: `page?`;
- `kind: pcb`: `layers?`, `side: top|bottom`, `3d?: false`;
- `kind: model`: `view: front|top|iso`, `section?`;
- `kind: drawing`: teknik resim sayfası.

Çizerler çekirdekteki biçim dışa aktarıcılarının ortak çizim katmanıdır (SVG yolu; PNG ona rasterleştirilir). Uygulamanın sayfaları da aynı çizimi kullanır. Yanıt `{path?, bytes, width, height, digest}` ya da `data` (base64) verir.

**Hatalar.**
- `not_loaded`: bu türde belge yok;
- `unknown_layer`;
- `outside_workspace`.

**Sınırlar.** 3B PCB ve model görünümü başsız ışın kamerasıyla çizilir (gölgeli, düz renk).

**Testler.**
- Örnek şemanın SVG'sinde her parçanın referansı var.
- PCB üst bakır katmanının PNG özeti sabit.
- Dört sayfalı şema dört sayfa verir.

## Sensörlerin ortak zamanla kaydı ve gerçek değer {#sensor-zaman-esit}

Yol haritasında: `sensor-zaman-esit` (0.13, P1). Kamera, LiDAR, IMU ve diğer sensörler aynı simülasyon anında ölçer; görüntü, konum, eklem açısı, akım ve komut ortak zaman damgasıyla kaydedilir; sensörün okuduğu ile gerçek değer (ground truth) ayrı verilir.

Durum: yapıldı (6 Aralık). Kayıt CSV yazar; Parquet büyük veri biçimleriyle (`buyuk-veri`, 0.14) gelir. IMU'nun gerçek değeri gürültüsüz ama filtresi yerinde: filtresiz 1 ms'lik hız farkı temas çözücüsünün adım adım titreşimini taşıyor (duran arabada 1,4 m/s²), fiziksel bir ivme değil.

**Kayıt.** `sensors.record {sensors[], rate_hz, duration_s}` koşar ve ortak zaman ekseninde bir tablo döner (ya da `path` ile CSV veya Parquet yazar). Her satır:

```json
{"t": 0.100, "imu.ax": {"measured": 0.12, "truth": 0.10, "sampled_at": 0.0995, "delivered_at": 0.1010}}
```

- `truth`: gürültüsüz, gecikmesiz, nicemsiz gerçek değer; fizikten aynı anda okunur.
- `sampled_at`: sensörün örneklediği an.
- `delivered_at`: verinin kartın ya da API'nin eline geçtiği an (iletişim gecikmesi).
- Ortak eksene en yakın örnekle oturur; `align: nearest|linear|hold`.

`sensor.read` de `truth`'u isteğe bağlı verir (`truth: true`).

**Hatalar.** `unknown_sensor` (önerilerle), `invalid_param` (oran sensörün kendi oranından büyük olunca uyarı ve `expected`).

**Testler.**
- Gürültüsü açık IMU'nun ölçümleri `truth` çevresinde kendi gürültü yoğunluğuyla dağılır.
- 115200 baudluk GPS'in `delivered_at - sampled_at` değeri cümlenin aktarım süresine eşit.

## MCP araçlarının alanlara göre yeniden düzeni {#mcp-yuksek-seviye}

Yol haritasında: `mcp-yuksek-seviye` (0.13, P1). MCP araçları proje, devre, PCB, CAD, montaj, dünya, yazılım, simülasyon, checkpoint, sensör, analiz, render, doğrulama, optimizasyon, teşhis, rapor ve kaynaklar altında; görüntü, JSON, dosya ve büyük sonuçlara başvuru döner; karmaşık işler tek komutla başlar.

Durum: yapıldı (6 Aralık). Elle yazılmış eski araçların şemaları (sınırları ve açıklamalarıyla) yerinde kaldı; yeni ince araçların şeması ve açıklaması `api.schema`'dan üretilir, `python/robotwin/mcp_schemas.json`'a yazılır (araç listesi istemci için simülatörü başlatmasın diye). Büyük sonuç (256 bin karakter üstü) dosyaya yazılır, yanıt `resource_link` ve sonucun ana hatlarını verir. Kaynaklar (robotwin://) MCP kaynakları olarak zaten vardı.

**Bugün.** MCP sunucusu (`python/robotwin/mcp.py`) API yöntemlerine birebir yakın birçok araç sunuyor.

**Düzen.** Araçlar alanlara göre gruplanır:
- `world_*`: yükle, düzenle, sorgula;
- `sim_*`: koş, `run_until`, checkpoint;
- `analysis_*`: koş, sorgu, bulgular, rapor;
- `render_*`;
- `firmware_*`;
- `experiment_*`;
- `circuit_*`, `pcb_*`, `model_*`.

Her alanda birkaç üst düzey araç vardır. Örnekler:
- `analysis_investigate {world, seconds, question?}`: koşar, `findings` ve `reliability` döner;
- `experiment_compare {a, b}`.

Araçların girdi şemaları `api-tam-sema`'dan üretilir; elle yazılmaz.

**Hatalar.** API'nin hata biçimi araç sonucuna aynen geçer (`isError` ile `received`, `suggestions`).

**Testler.**
- Araç listesinin anlık görüntüsü (adlar ve şemalar).
- Her araç bir API yöntemine ya da tanımlı bir diziye karşılık gelir.
- Bir senaryo testi: yükle, koş, bulguları al.

## Deney kimliği ve izlenebilirlik {#bilimsel-iz}

Yol haritasında: `bilimsel-iz` (0.13, P1). Her deneyin benzersiz kimliği; proje, yazılım ve malzeme verisinin özeti (hash) ve sürümü; uygulama ve çekirdek sürümü, commit ve platform kaydedilir; sonuçlar bu kimlikle saklanır.

Durum: yapıldı (6 Aralık). Makine adı kaydedilmez (kişisel bilgi): işlemci sayısı ve platform yeter. `runs.csv`'ye başlık satırı eklenmedi, okuyan programları bozmasın diye: künye yanındaki `experiment.json`'da. Çözücü sürümleri ayrı ayrı yazılmıyor; uygulamanın sürümü ve commit'i hepsini belirliyor.

**Kimlik.** Her `analysis.run` ve `experiment.run` bir kimlik (`run_id`, UUID v7, zamana göre sıralı) ve bir künye alır:
- sürüm, commit, platform, .NET;
- dünyanın özeti (kanonik JSON'un SHA-256'sı);
- tohum, ayarlar;
- çözücü sürümleri (her alt sistemin `Version`'u);
- girdi dosyalarının özetleri (yazılım HEX'i, pişmiş geometri);
- süre ve makine.

**Yöntemler.**
- `analysis.provenance {run_id?}` → künye.
- Künye her dışa aktarmanın içinde gider: `experiment.json`, rapor, CSV başlığı.
- `experiment.replay {provenance | path}` aynı koşuyu kurar; dünya özeti tutmazsa `provenance_mismatch` hatası döner, farkı `received` ve `expected` söyler.

**Testler.**
- Aynı künyeden yeniden koşu aynı sonuç özetini verir.
- Dünya değişince `provenance_mismatch` döner.
- Künye bütün dışa aktarmalarda var.

## Başarısız deneyin otomatik teşhisi {#deney-teshis}

Yol haritasında: `deney-teshis` (0.13, P1). Bir deney başarısız olunca olaylar, sınır aşımları ve doğrulama sonuçlarından olası nedenler sıralanır; kesin bilinen neden ile ilişkiye dayanan tahmin ayrılır.

Durum: yapıldı (6 Aralık). Testler: düşme deneyinde (Ay'ın yerçekimi başarısız) faktör ve ilk ayrışma; yapay kayıtlarla sıkışmanın şüphelilerin başına geçmesi ve yalnız başarısız koşuda kopan kablonun yüksek güvenle gelmesi. Teori değeriyle karşılaştırma (başarılı koşu yokken) bulguları kıyassız sıralar.

**Yöntem.** `experiment.diagnose {id?}` (son deney) → `{failed: [{metric, value, accept, run}], first_deviation: {metric, time, run}, suspects: [{cause, evidence[], confidence: high|medium|low}]}`.

**Nasıl.**
- Başarısız koşuların kayıtları, başarılı koşularınkiyle ya da teori değeriyle (`theory`) karşılaştırılır.
- Ayrışmanın ilk anı kanal kanal bulunur.
- O anın çevresindeki `findings` (`sonuc-sorgu`), yani aşırı akım, sıkışma, temas ve kopma, şüpheli olarak sıralanır.
- Faktörlü deneylerde başarısızlığı en çok açıklayan faktör de verilir: ölçütün faktöre duyarlılığı, sıra korelasyonu.

**Hatalar.**
- `unknown_experiment`;
- deney başarılıysa `nothing_failed` hata değildir; boş `failed` döner.

**Sınırlar.** Teşhis kanıtla sıralanmış bir aday listesidir, kesin neden değildir. `confidence` kanıtın sayısı ve zaman yakınlığından gelir.

**Testler.**
- Motoru zayıf seçilmiş bir kol deneyinde şüphelilerin başında `stall` ve motorun torku gelir.
- Kablo kopan deneyde `cable_break`.
