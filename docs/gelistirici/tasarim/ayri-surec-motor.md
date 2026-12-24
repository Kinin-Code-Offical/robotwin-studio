# Motorun kendi sürecinde çalışması

23 Aralık 2026 · yol haritası `per-surec` · koddan önceki tasarım

## Neden

- **İki kurulum yolu.** Uygulama dünyayı `WorldSession` ile (`Studio/World/`, 13 dosya, 3 035 satır), API, Python ve MCP `WorldRunner` ile
  (`CoreSim/Automation/`) kuruyor. İkisi devreyi, yazılımı, fiziği, algılayıcıları, radyoyu ve beslemeyi ayrı ayrı bağlıyor. Birinde
  unutulan bir alt sistem sonuçları ayırıyor ([eşitlik tablosu](../basliksiz-esitlik.md)).
- **Aynı bellek.** Motor ile arayüz tek yığını paylaşıyor. Çöp toplayıcı birini temizlerken öbürünü de durduruyor; arayüzün ayırdıkları
  da motorun duraklarına ekleniyor.
- **Aynı kader.** Motorda yakalanmayan bir hata (yerel kod, yığın taşması, bellek bitmesi) kaydedilmemiş tasarımla birlikte uygulamayı
  kapatıyor.
- **Aynı kilit.** Kilidin bedeli küçüldü (simülasyon saniyede 5–11 ms bekliyor, [per-kilit-ve-cizim](per-kilit-ve-cizim.md)) ama arayüz iş parçacığının her
  işi hâlâ kilidi alıyor. Ayrı süreçte kilit yoktur.

Hız için yapılmıyor: adımın kendisi aynı kalır. Beklenen kazanç, uzun durakların kısalması ve çökmenin yayılmamasıdır.

## Ölçülen

İki .NET süreci, paylaşılan bellek ve adlı olaylarla; istek gönder, karşı taraf yaz, uyan. Makine başka sınamalarla yüklüyken, 2 000 tur:

| Yazılan | Gidiş dönüş, medyan | %99 | Okuyanın kopyası, medyan |
|---|---|---|---|
| 64 bayt | 8 µs | 14 µs | 0,2 µs |
| 8 KB | 11 µs | 21 µs | 3 µs |
| 100 KB | 46 µs | 213 µs | 34 µs |
| 600 KB | 194 µs | 446 µs | 184 µs |
| 4 MB | 1,3 ms | 2,6 ms | 1,3 ms |

Bir nesnenin duruşu 56 bayt: 100 nesne 6 KB. Tek duyarlıkla 50 000 sıvı parçacığının yerleri 600 KB. İkisi de 16,7 ms'lik karenin yanında
küçük. Sonuç: **taşıma darboğaz değil**; iş, uygulamanın motora doğrudan dokunduğu yerleri azaltmakta. Bunlar bugün oturumun 96, fizik
nesnesinin 56 ayrı üyesi (ad sayımı, `Studio/RobotWin.Studio`).

## Yapı

```
RobotWin.Studio (arayüz)                    RobotWin.Engine (motor)
  EngineClient  ── komutlar (sıralı) ──▶      EngineHost ─ WorldRunner
                ◀─ cevaplar, olaylar ──
                ◀─ kare belleği (kopya) ─     adımın sonunda yayımlanır
```

- **Tek koşucu.** Motor sürecinde yalnız `WorldRunner` çalışır; `WorldSession` onun istemcisi olur ve kendi kurulumu kalkar.
- **Aynı ikili.** Motor, kurulumdaki başsız programın bir kipidir (`RobotWin.Headless --engine <ad>`). Yeni bir program dağıtılmaz.
- **Bir pencere, bir motor.** İkinci pencerenin kendi motoru olur. Motor, onu açanın iş nesnesindedir ve onunla kapanır.

### Üç kanal

1. **Komutlar ve cevaplar.** Adlı boru, sıralı, her birinin numarası var. Biçim API'nin bugünkü yöntemleridir (249 yöntem, şemalı);
   uygulamaya özel ikinci bir dil yazılmaz. Uygulamanın gereksinip API'de bulunmayan her şey API'ye eklenir.
2. **Kare belleği.** Paylaşılan bellekte üç yuva: biri yazılır, biri son yayımlanandır, biri okunur. Yazan hiç beklemez, okuyan yarım bir
   kare görmez. İçerik çizilenlerin düz hâlidir: zaman, duruşlar, port açıları, kanatlar, kablolar; ayrıca sıvı ve kumaş
   noktaları, canlı değerler, prob örnekleri.
   - Nesneler kareye adla değil sıra numarasıyla yazılır. Ad tablosu dünya kurulurken bir kez gönderilir.
   - Yalnız istenen yazılır: görünmeyen kumaş, kapalı osiloskop gönderilmez.
   - Yer yetmezse motor yeni ve büyük bir bellek açar, adını bir sonraki karede bildirir.
3. **Olaylar.** Günlük, arıza, kırılma, kesme noktası. Komutlarla aynı boruda, simülasyon zamanıyla.

### Adımı kim yürütür

Motor. Duvar saatini ve hız çarpanını o izler; bugün `SimThread`'in yaptığı iş oraya taşınır. Arayüz yavaşladığında adım yavaşlamaz.
Girdiler simülasyon zamanıyla uygulanır ve `InputJournal`'a bugünkü gibi yazılır. Bir koşuyu tekrarlamak için gereken her şey motordadır.

### Süreç dışına çıkamayanlar

- **Kamera kareleri.** Uygulama kameranın resmini GPU'da çiziyor, simülasyon o resmi bekliyor. Motor "kare gerekli" olayını yayımlar,
  arayüz çizer ve pikselleri paylaşılan belleğe yazar. Süre dolarsa motor kendi çizicisine geçmez: iki çizici farklı piksel verir ve
  sonuç makinenin hızına bağlı kalırdı. Bekler, süreyi olay olarak bildirir.
- **Oyun kumandası, seri port, USB kart.** Aygıtı motor açar. İstisna, pencerenin odağına bağlı olan klavyedir: arayüzden komut olarak gider.
- **Eklentiler ve betikler.** Bugünkü ayrı süreçlerinde kalır; sahibi motor olur.
- **Hata ayıklayıcı.** Durdur, adımla, değişken oku: komuttur. Motor durmuşken cevap vermeyi sürdürür.

## Çökme ve toparlanma

- Motor kapanırsa boru kopar; arayüz çıkış kodunu ve son olayları gösterir, tasarım açık kalır.
- Motor belirli aralıkla durumunu yazar (`StateFile`; aynı yapımın başka bir sürecinde okunabiliyor). "Kaldığı yerden" bu kayıttan, sonraki
  girdiler de `InputJournal`'dan uygulanarak sürer. Durum yazılamıyorsa (`Unwritable`) yalnız baştan başlatma önerilir.
- Aynı yerde ikinci kez çökerse kendiliğinden yeniden denenmez.
- Cevap gelmemesi çökme değildir: ağır bir adım uzun sürebilir. Motor her adımın başında kare belleğindeki sayacı artırır. Sayaç
  duruyorsa arayüz "adım sürüyor" der ve durdurma düğmesi süreci kapatır.

## Bellek

- Motorun toplayıcı ayarı arayüzünkinden ayrılır. Bugün ikisi için tek ayar var (`ConserveMemory` 5).
- Kare yayını yığında yer ayırmaz: `PublishRender` sabit bir yerleşime yazar.

## Adımlar

Her adım tek başına main'e girer ve kendi sınaması vardır.

1. **Tek kurulum.** `WorldSession`'ın kurduğu her şey `WorldRunner`'a taşınır; uygulama aynı süreçte `WorldRunner` kullanır.
   Sınama: bütün şablonlar iki yoldan 5 s koşar, durum özetleri (`StateCopy` özeti) bire bir aynıdır. Sonra eski yol silinir.
   **Yapıldı (23 Aralık).** 49 şablonun 49'u 5 s boyunca bit bit aynı (önce 0,5 s'de 28'i aynıydı; algılayıcılı gezgin, kameralı hat ve
   ESP-NOW gerçekten ayrılıyordu). Karşılaştıran `--run-parity`, tam CI onu 0,5 s ile koşuyor. Oturumun eski kurulumu silindi.
   Yan bulgu: dünyanın internet sunucusu bilgisayarın saatini veriyordu, aynı koşu iki kez aynı çıkmıyordu; saat artık koşunun
   girdisi (`clock`).
2. **Arayüz sınırı.** `IEngine`: komut, kare, olay. Uygulamanın motora dokunan 96 + 56 üyesi buradan geçer; uygulama aynı süreçtedir.
   Sınama: `Studio` içinde çalışan bir koşunun parçalarına dokunan yer kalmaz. **Yapıldı (24 Aralık):** koşunun fiziği, devresi,
   algılayıcıları, radyosu ve beslemesi yalnız onu yürüten oturumundur (`WorldSession`), başka yerden derlenmez; `EngineBoundaryTests`
   bunu tutar. `WorldPhysics`'in sabitleri ve belgeye sorulan durağan soruları (bir gövdenin hacmi, bir kabuğun kapağı) kalabilir:
   koşan bir nesne taşımazlar.
   - **Yer.** Arayüz çekirdektedir (`CoreSim/src/RobotTwin.CoreSim/Automation/Engine/IEngine.cs`), çünkü ayrı süreçteki motor da aynı arayüzü karşılayacak.
     Aynı süreçteki karşılığı `RunnerEngine`'dir ve `WorldRunner`'ın üstünde durur. Uygulamada `WorldSession.Engine`: koşu yokken boş.
   - **Kural.** Sınırdan yalnız değer geçer: sayı, liste, kayıt (`EngineReadings.cs`), bir de tasarımın kendi parçaları (yük, merdiven
     diyagramı). Halat, makine, gövde gibi bir motor nesnesi dışarı verilmez. `RunnerEngineTests.OnlyValuesCross` bütün üyelerin
     türlerini gezip bunu denetler. Okunan kayıt o anındır, koşu ilerleyince değişmez.
   - **Yer ve hareket** ayrı, küçük bir arayüzdedir (`IWorldState`): kolun ve aracın kinematiği yalnız onu ister, fiziği tanımaz.
   - **Çizim** `IEngineView`'dedir (`IEngine.View`): parçalar, kırıklar, kumaş, sıvılar, buhar, jetler, alan çizgileri, çarpışma şekilleri.
     Karşılığı `PhysicsView` bir `WorldPhysics` üstünde durur; uygulamanın koşu yokken kendi kurduğu dünyayı da o gösterir. Büyük
     alanlar çağırana ait dizilerdir. Tek istisna buhar havasıdır (`Steam`): dört ısı adımı sonra yeniden yazılır, çizen önce alır.
     Yayımlanan duruş karesi 3. adımın kare belleğindedir (`TakeFrame`).
   - **Sıra.** 2a denetçi panelleri, PLC, HMI, kol kumandası (**yapıldı, 24 Aralık**); 2b sahnenin çizdikleri (**yapıldı, 24 Aralık**:
     on dört dünyanın resmi önce ve sonra aynı); 2c görevler, gerçek robot ikizi, sesler, komutlar ve sınama raporları (**yapıldı,
     24 Aralık**); 2d koşunun öbür parçaları: devre, algılayıcılar, radyo, besleme, betikler (**yapıldı, 24 Aralık**: 38 yer; sekiz
     dünyanın resmi önce ve sonra aynı).
   - **Devre, radyo, betikler** (`IEngineCircuit`, `IEngineRadio`, `IEngineScripts`) dünyanın nesnesiyle sorulur: servo, motor, bacak,
     ekran, lamba. Bir ekran `DisplayFrame` olarak, yalnız resmi değiştiğinde verilir; bir kartın üstündeki ekran da öyledir.
   - **Algılayıcılar** (`IEngineSensing`): her okuma bir kez, bütün olarak yayımlanır. Kayıt tutan (CSV, füzyon) okumaları adım adım
     toplu alır (`TakeKept`), motora bağlanmaz. Kamera resmi iki adımdır: motor o an çekilecek resimleri söyler (`DuePictures`: mercek,
     yön, boy, dönüş), sahne çizip geri verir (`Submit`). Adım 5'teki kare isteği bunun süreçler arası hâlidir. JPEG'i yalnız çekirdek
     yazar: kart, uygulamada da pencere olmadan da aynı baytları okur.
   - **Koşunun kendi işi** `IEngineTelemetry`'dedir (`IEngine.Telemetry`): süreler, adım boyu, durum özeti (`Digest`) ve geliştirici
     dökümü (`Report`). Sormak koşuyu değiştirmez.
   - **İkiz** eklem zincirini tek okumada alır (`IWorldState.ChainOf`): gövdeler, aralarındaki eklemler ve taban. Gerçek robotun
     duruşu bu okumanın üstünde hesaplanır, motorda bir şey oynatılmaz.
3. **Düz kare.** Yayımlanan duruşlar sabit yerleşimli belleğe yazılır, hâlâ aynı süreçte.
   Sınama: okuyan hiç yarım kare görmez (yazan ve okuyan tam hızda, her karenin sağlaması); yayın yığında bayt ayırmaz.
   **Yapıldı (24 Aralık).** Üç yuva tek blokta (`FrameMemory`), hangisinin son yayımlandığını bloğun ilk sayısı söyler; iki taraf yalnız
   onu takas eder, kimse beklemez. Neyin nerede durduğu `FrameLayout`'tadır: dünyada bir şey değişince ya da bir telin noktaları yerine
   sığmayınca yeni blok açılır. Okuyan kareyi kendi kopyasına alır (`WorldFrame`, `IEngineView.TakeFrame`), hangi anı çizeceğini
   `FrameClock` seçer. 60 000 kare tam hızda yazılırken okunan binlerce karenin hiçbiri yarım değil; yayın da çizim de sıfır bayt ayırıyor
   (önce kare başına 7–26 KB). RC araçta uygulamanın ayırdığı 70 MB/s'den 55'e indi. Sıvı ve kumaş noktaları, canlı değerler ve prob
   örnekleri aynı bloğa 4. adımda girer.
4. **Ayrı süreç, seçimle.** `--engine` kipi ve `EngineClient`. Ayar kapalı gelir.
   Sınama: altın izler iki kipte bire bir aynı; motor süreci ortada öldürülünce uygulama ayakta, tasarım açık, kayıttan devam eden koşu
   kesilmemiş koşuyla bire bir aynı.
5. **Kamera ve aygıtlar.** Kare isteği, kumanda, seri port.
   Sınama: kameralı çizgi izleyici iki kipte aynı yolu gider.
6. **Varsayılan.** Aşağıdaki ölçütler bütün şablonlarda tutunca açılır, aynı süreçteki yol yalnız sınamalarda kalır.

## Kabul ölçütleri

- Sonuç: altın izler ve durum özetleri iki kipte bire bir aynı.
- Hız: simülasyonun hızı aynı süreçtekinin %2'si içinde; başlatmaya eklenen süre 300 ms'nin altında.
- Akıcılık: 60 s'lik sürüşte arayüzün en uzun karesi bugünkünden uzun değil.
- Girdi: tuşa basmaktan adıma en çok bir adım + 1 ms ek gecikme.
- Bellek: iki sürecin toplamı bugünkünün 100 MB üstünü geçmez.

## Riskler

- **Doğrudan okuma yolları.** Denetçi, HMI ve ölçü araçları nesnelere doğrudan bakıyor. 2. adımın sınaması kalanları derlemede gösterir.
- **Canlı düzenleme.** Çalışırken değiştirilen değerlerin hepsinin komutu olmalı; olmayanlar 1. adımda listelenir.
- **Sürüm uyuşmazlığı.** Durum kaydı yalnız aynı yapımda okunur. Motor ile arayüz birlikte kurulur, el sıkışmada yapım numarası sorulur.
- **Güvenlik yazılımı** yeni bir süreci geciktirebilir. Motor uygulama açılırken hazırlanır, ilk çalıştırmada beklenmez.

## İş bölümü

- Fizik: 1. adımın motor tarafı, 3. adım, `EngineHost`, altın izlerin iki kipte koşması.
- Uygulama: `WorldSession`'ın istemciye dönüşmesi, 2. adım, kamera, ayar.
- 1. adım öbürlerinden bağımsız olarak yararlı ve ilk o yapılmalı: iki kurulum yolunu tek başına kapatır.

## Yapılmayacaklar

- Motoru ağdaki başka bir bilgisayarda çalıştırmak. Aynı komut dili ileride buna izin verir; kare belleği vermez.
- Fiziği devreden ayrı bir sürece koymak: her milisaniyede iki kez el sıkışma gerekir ve adımın yan yana koşan işlerini böler.
