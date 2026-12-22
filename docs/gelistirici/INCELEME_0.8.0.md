# 0.8.0 incelemesi: hatalar, arayüz ve yol haritası

Bu sayfa 0.8.0 (erken erişim) için yapılan bağımsız incelemenin sonucudur. Üç kaynağı birleştirir:

1. **Kendi başsız testlerimiz (Linux):** `RobotWin.Headless` `main`'in 0.8.0 commit'inden (5195a27) derlendi. Otomasyon API'si, toplu koşu (`--run`) ve deney (`--experiment`) modları 17 dünya şablonuyla ve dört yerleşik örnekle çalıştırıldı: hidrolik pres ve üç arızalı türevi, fabrika hücresi, SCARA, esnek gövdeler, buhar, su bardağı, araba, sarkaç, servo kol, dron ve diğerleri. İkinci turda CoreSim test takımının tamamı (1748 test) ve Python istemcisinin testleri de Linux'ta koşuldu.
2. **Kod incelemesi:** Studio (WPF, ~132 bin satır), CoreSim'in otomasyon, PLC ve hidrolik kodu, Python istemcisi ve ROS 2 köprüsü. Kılavuzun güncel ekran görüntüleri de (`docs/images/en/`) arayüzün görsel değerlendirmesi için kullanıldı.
3. **Dış değerlendirme (ChatGPT):** PLC, hidrolik, Headless ve AI kullanımı üzerine. Her iddia kodla ve deneyle sınandı; sonuçlar 6. bölümde.

İşaretler:

- **Doğrulandı:** başsız deneyle yeniden üretildi.
- **Kodda:** kaynak kodda kök nedeni gösterildi.
- **Olası:** kodda güçlü belirti var ama çalıştırılarak denenmedi. Studio yalnız Windows'ta çalıştığı için arayüz bulgularının çoğu bu türdendir.

Öncelikler: **P0** güvenlik ya da veri/emniyet kaybı · **P1** yanlış sonuç ya da ciddi kullanım sorunu · **P2** belirgin sorun · **P3** iyileştirme.

Bu sayfa kod içermez. Her maddede ne yapılması gerektiği yazılıdır, nasıl yapılacağı geliştiricinin kararıdır.

Maddelerin güncel durumu (biten maddeler tikli) herkese açık [yol haritası sayfasında](https://kinin-code-offical.github.io/robotwin-studio/yol-haritasi/), arayüz önerilerinin maketleri [Arayüz yönü](https://kinin-code-offical.github.io/robotwin-studio/yol-haritasi/arayuz/) sayfasında.

## Özet

RobotWin'in özellik genişliği büyük, sayısal çekirdeği de sağlam:

- Aynı tohumla koşular bit bit aynı.
- Toplu ve tekil adımlama aynı sonucu veriyor.
- Kod genelinde boş `catch {}` yok.
- Proje dosyaları atomik yazılıyor.

Sorunlar beş yerde toplanıyor:

1. **Emniyet ve arıza görünürlüğü.** Arızaya düşen PLC çıkışını enerjili tutuyor. Bu arıza ne olay kanalında ne `failed` listesinde ne de toplu koşunun çıkış kodunda görünüyor.
2. **API sağlamlığı ve güvenliği.** Tek bir hatalı istek sunucuyu çökertebiliyor. Hata dönen istek yine de durumu değiştiriyor. Dosya yolları ve uzak erişim sınırsız. ESP32 çiziminin yalıtımı kurulamazsa kod kullanıcıya sorulmadan uygulamanın içinde çalışıyor.
3. **Platformlar arası doğrulama yok.** CI yalnız Windows'ta koşuyor; Linux'ta 4 test kırık. Buhar damlaması Linux başsız sürümünde Windows'takinden farklı davranıyor.
4. **Veri kaybı riskleri.** Dünyada geri alma (Ctrl+Z) belgeyi yarım geri yüklüyor. Yedekler yalnız dosya adına göre tutuluyor. Ayarlar atomik yazılmıyor. Alt editörlerde geri alma yok.
5. **Arayüzün iş akışı.** Özellikler var ama dağınık: aynı iş için birden çok giriş noktası, sayfalar arasında farklı kısayollar, geçersiz girişlerin sessizce yutulması. Arıza, derleme ve çalışma durumları tek bir yerde görünmüyor.

En önemli beş iş:

1. PLC STOP'ta çıkışların zorla kapanması.
2. Makine arızalarının API'ye ve olay kanalına aktarılması.
3. API isteklerinin "ya hep ya hiç" çalışması ve sunucunun çökmez olması.
4. Dünya geri almasının tüm belgeyi geri yüklemesi.
5. Arıza ve durum bilgisinin tek bir "durum merkezi"nde toplanması.

---

## 1. Başsız testlerle doğrulanan hatalar

### H1. PLC STOP'a düşünce çıkışlar enerjili kalıyor: P0, Doğrulandı + Kodda

**Deney.** Hidrolik pres şablonunun PLC programına, silindir ileri sürülürken N tarama sonra sıfıra bölme eklendi (N = 5, 20, 40).

| Arıza | PLC STOP zamanı | Silindir STOP anında | 8 s sonra | Q0 gerilimi |
| --- | --- | --- | --- | --- |
| yok (normal çevrim) | – | – | çevrime devam, en çok 201,03 mm | çevrime göre |
| 5 tarama | 0,08 s | 8,23 mm | **206,38 mm** (uçta) | **23,57 V** |
| 20 tarama | 0,24 s | 30,98 mm | **206,38 mm** | **23,57 V** |
| 40 tarama | 0,44 s | 59,59 mm | **206,38 mm** | **23,57 V** |

Üç durumda da PLC `run = 0` gösteriyor. Buna rağmen valf bobini enerjili kalıyor ve silindir stroğun sonuna kadar gidiyor.

**Kök neden.**

- Arızalı taramada çıkışlar bir kez kapatılıyor (`CoreSim/.../Sandbox/WorldPhysics.Plc.cs:180-186`).
- Tarama zamanı gelmeyen her fizik adımında ise 189. satır çıkışları programın donmuş görüntüsünden (`program.Outputs`) yeniden sürüyor.
- `StProgram.Scan` arızada bu görüntüyü temizlemiyor (`Industrial/StructuredText.cs:235-255`).
- Varsayılan çevrimde çıkış adımların büyük çoğunluğunda açık kalıyor.
- Modbus bobinleri de eski çıkışları yayımlıyor (`SyncPlcModbus`).
- Sınıfın kendi belgesi "STOP'ta çıkışlar kapalı" diyor (Plc.cs:32-33, 57-60). Kod bunu yapmıyor.

**Yapılmalı:**

- "Çalışmıyor" durumu (arıza, program yok, derleme hatası) **her adımda** bütün çıkışları güvenli duruma (kapalı) zorlamalı.
- Arıza anında çıkış görüntüsü ve Modbus/OPC UA bobinleri de temizlenmeli.
- İleride PLC başına "STOP'ta çıkış davranışı" ayarı eklenebilir (kapat / son değeri tut). Varsayılan "kapat" olmalı ve arayüzde görünmeli.
- **Regresyon testi:** farklı arıza zamanları × farklı tarama süreleri × farklı yükler (hidrolik, pnömatik, motor). Beklenen sonuç: Q = 0 V, silindir hızı 0.
- **Neden testlerden kaçtı:** `PlcWorldTests.cs:62`'deki testin adı STOP'ta çıkışların kapalı olduğunu söylüyor, ama testin kendisi çıkışı hiç sınamıyor.

### H2. Makine arızaları API'de, olay kanalında ve toplu koşuda görünmüyor: P0, Doğrulandı + Kodda

**Deney.** Yukarıdaki üç arızalı koşuda:

- `sim.status.failed` boş kaldı.
- `events.poll` ve `sim.step(events=true)` yalnız "4 nesne, 7 kablo…" bilgisini verdi.
- `RobotWin.Headless --run 3 --world hydraulic_fault20.rwworld` **çıkış kodu 0** ile bitti; raporda STOP'tan hiç söz yok.

Bu yüzden bir CI hattı ya da bir AI ajanı bu emniyet arızasını hiç fark etmez.

**Kök neden.**

- PLC STOP, derleme hatası, enjekte edilen makine arızaları ve "hidrolik ünite yok" gibi iletiler `MachineSay` ile `_machineLog`'a yazılıyor.
- Bu kayıt yalnız masaüstü uygulamada boşaltılıyor (`World/WorldSession.Cell.cs:18`).
- `WorldRunner.DrainMechanicsEvents` onu okumuyor (`Automation/WorldRunner.cs:414-425`).
- Yan etki: API modunda bu kayıt hiç boşalmıyor, uzun koşularda sınırsız büyüyor.

**Yapılmalı:**

- Makine iletileri olay kanalına aktarılmalı; arızalar `failure` türünde olmalı ve `failed` listesine girmeli.
- `machine.get` PLC için arıza metnini, I/Q bitlerini ve tarama sayısını vermeli.
- `--run` makine arızası olduğunda sıfırdan farklı çıkış kodu döndürmeli (bugün yalnız çözücü durunca 4 dönüyor). `--experiment` başarısız koşuda zaten 1 dönüyor; ama PLC'si STOP'a düşen bir koşu "başarılı" sayılıyor, çünkü arıza koşuya hiç ulaşmıyor.
- Olay kuyruğu dolunca (5000) eski olayları sessizce atmamalı; bir `dropped` sayacı vermeli.

### H3. 200 mm'lik silindir 206,38 mm gösteriyor: P1, Doğrulandı

**Deney.** Normal çevrimde en çok 201,03 mm. Valf açık kalıp silindir uca dayanınca 206,38 mm (+%3,2).

**Neden** (kodda): `machine.get` içindeki `x`, kayar eklemin ham koordinatı (`WorldPhysics.Hydraulics.cs:48`). Uç durdurucu yumuşak bir sınır. Röle basıncındaki itiş eklemi sınırın içine bastırıyor. Model içeride kırpıyor (`:362`) ama okunan değer kırpılmıyor. Pnömatik silindirde de aynı desen var.

**Yapılmalı:**

- Raporlanan konum [0, strok] aralığına kırpılmalı; taşma ayrı bir büyüklük olarak verilmeli.
- Uç durdurucu sertleştirilmeli: sert sınır ya da uçta itişin sınırlanması.
- Kabul ölçütü belgelenmeli: uçta en çok kaç mm taşma kabul edilir.

### H4. Hata dönen `sim.step` yine de zamanı ilerletiyor: P1, Doğrulandı + Kodda

**Deney.** `sim.step {dt: 0.01, observe: ["pose:INVALID"]}` → `-32002 Nesne 'INVALID' bulunamadı`. Ama zaman 0 → 0,01 s oldu. Yeniden deneyen bir ajan farkında olmadan zamanı ilerletir.

**Kök neden:**

- Adım döngüsü (`Automation/ApiSession.cs:532-544`) gözlem adlarının denetiminden (`:558-559`) önce çalışıyor.
- Aynı desen başka yerlerde de var:
    - `actions` parametresi `dt` denetiminden önce uygulanıyor.
    - `world.reset` önce sıfırlayıp sonra gözlemde hata veriyor.
    - `world.load` eski dünyayı atıp sensör eklemede hata verirse yarım yüklü dünya kalıyor.

**Yapılmalı:**

- Her istek "önce bütün parametreleri doğrula, sonra değiştir" ilkesiyle çalışmalı (ya hep ya hiç).
- Durum değiştikten sonra oluşan hatalarda hata verisine `time` eklenmeli.
- Toplu isteklerin (batch) kısmi uygulanma davranışı belgelenmeli.

**İkinci deney (30 Kasım, akşam).** Aynı istekte geçerli bir sürüş eylemi ve geçersiz bir pin eylemi gönderildi. İstek -32602 hatası döndü, ama sürüş eylemi uygulanmış kaldı: araba sonraki 1 saniyede 0,30 m ilerledi. Yani hata dönen bir istek yalnız zamanı değil, aktüatörleri de değiştirebiliyor.

### H5. Dünya olmayan bir dosya sunucuyu çökertiyor: P0, Doğrulandı

**Deney.** `world.load {path: "/etc/passwd"}` → yanıt yok. Süreç `Unhandled exception. System.Text.Json.JsonException` ile kapandı.

**Neden:** istek sınırındaki istisna süzgeci `JsonException`'ı kapsamıyor (`ApiSession.cs:134-136`). Sunucu döngüsü yalnız G/Ç hatalarını yakalıyor (`ApiServer.cs:118-126`). Bozuk bir `geometry` dosyası da aynı yoldan çöker.

**Yapılmalı:** istek sınırında her istisna yakalanıp JSON-RPC hatasına çevrilmeli (-32602 / -32603). Bir istemcinin hatası sunucuyu ve öteki istemcileri asla düşürmemeli.

### H6. Bozuk `world_json` sessizce boş dünya olarak kabul ediliyor: P2, Doğrulandı

**Deney.** `world.load {world_json: "{\"Objects\": 5}"}` başarı döndü ve "Yeni Dünya" adlı boş bir dünya yükledi.

**Yapılmalı:** şema doğrulaması yapılmalı; tanınmayan ya da yanlış türdeki alanlar hata olarak raporlanmalı.

### H7. API güvenliği: P0, Doğrulandı + Kodda

Doğrulanan davranışlar:

- **Uzak erişim belirteçsiz açılıyor.** `--host 0.0.0.0 --allow-remote` belirteç olmadan dinlemeye başladı; `shutdown` de kimlik doğrulama istemiyor.
- **Yerel ağ arayüzü tarayıcıdan sürülebiliyor.** 127.0.0.1'e gönderilen bir HTTP POST'un başlık satırları hata verdi, ama gövdesindeki JSON-RPC satırı **çalıştırıldı** (`"pong"` döndü). Herhangi bir web sayfası, kullanıcının makinesindeki açık API'ye `text/plain` POST ile komut gönderebilir.
- **Dosya yolları sınırsız.**
    - `world.save` istenen yere yazıyor (yalnız `.rwworld` ekliyor).
    - `world.export_geometry` **herhangi bir dosyayı uzantı denetimi olmadan** yazıyor ya da üzerine yazıyor (`overwrite.cfg` oluştu).
    - `world.load`, `geometry` ve `firmware.set` herhangi bir dosyayı okuyor. Hata iletileri dosyanın var olup olmadığını da sızdırıyor.
- **Bellek sınırı yok.** Satır sonu olmayan 300 MB veri gönderilince sunucu 1,68 GB belleğe çıktı (`ReadLine` sınırsız). Bağlantı sayısı, toplu istek boyu ve tek bir `sim.step`'in süresi de sınırsız. Bir adım sürerken bütün istemciler bekliyor; bağlantı kopsa da adım iptal edilmiyor.
- **Dünyalar ağ açabiliyor.** Bir `world_json`, 0.0.0.0'a bağlanan Modbus/OPC UA sunucusu açabilir.
- **ROS 2 köprüsü açık kapı.** `/robotwin/command` konusu, dosya yazanlar ve `shutdown` dahil bütün yöntemleri DDS alanındaki herkese açıyor. Bozuk JSON düğümü öldürüyor.

**Yapılmalı:**

- Varsayılan olarak belirteç zorunlu olmalı; yerel kullanım için otomatik üretilip başlatıcıya iletilmeli.
- İlk satır geçerli JSON-RPC değilse ya da HTTP gibi görünüyorsa bağlantı kapatılmalı.
- Dosya işlemleri yapılandırılmış bir çalışma klasörüyle sınırlanmalı ve uzantılar zorlanmalı.
- Satır ve toplu istek boyu, bağlantı sayısı, istek başına simülasyon ve duvar saati süresi sınırlanmalı; uzun adımlar iptal edilebilir olmalı.
- ROS köprüsünde yöntem izin listesi kullanılmalı ve ayrıştırma hataları yakalanmalı.
- Proje açık kaynak olduğu için bu maddeler herkese açık izleniyor; bu yüzden 0.8.1'in ilk işleri arasında.

### H8. Sayısal girdi denetimi: P1, Doğrulandı

- **Aşırı değerler kabul ediliyor.** `object.set_pose {position: [1e308, 0, 0]}` kabul edildi. Bir sonraki adımda çözücü durdu ve neden olarak **yanıltıcı** bir ileti verdi: "Devre matrisi 'O8/BT1' parçasında tekil". Fizik patlaması devre arızası gibi görünüyor.
- **NaN ve sonsuz değerler sızıyor** (kodda). JSON'da sayı olmayan dizi öğeleri NaN oluyor. `"Infinity"` dizgisi sayı olarak kabul ediliyor. Gerilim, hız ve tork için aralık denetimi yok.
- **Çok küçük `dt` sessizce kabul ediliyor.** `dt: 1e-12` sessizce bir adım sayıyor; anlamlı bir alt sınır yok.

**Yapılmalı:**

- Bütün sayısal girdiler sonlu olmalı ve moda göre aralık denetiminden geçmeli.
- Çözücü durduğunda ilk sonlu olmayan büyüklüğün kaynağı (nesne, gövde, devre) doğru raporlanmalı.

### H9. JSON-RPC uyumsuzlukları: P2, Doğrulandı

- **Boş toplu istek yanıtsız kalıyor.** `[]` hiç yanıt almıyor; istemci zaman aşımına kadar asılı kalıyor (test aracımız böyle takıldı). Kurala göre -32600 dönmeli.
- **Hata kodları tutarsız:**
    - Var olmayan gözlem adı -32002 dönüyor; parametre hatası olarak -32602 dönmeli.
    - `events.poll {max: -1}` -32603 dönüyor.
    - Bozuk dosya -32603, eksik dosya -32002 dönüyor.
    - Nesne olmayan `params` sessizce yok sayılıyor.
- **Hata iletileri yalnız Türkçe** ("Nesne bulunamadı", "sayı bekleniyor"); uygulamanın varsayılan dili İngilizce. AI ajanları ve yabancı kullanıcılar için iletiler İngilizce ve kalıcı kodlu olmalı (örneğin `data.reason: "unknown_object"`). Türkçe metin isteğe bağlı olarak eklenebilir.
- **Python istemcisi yanıt kimliğini denetlemiyor** (kodda: `python/robotwin/client.py:93-104`). 120 saniyelik zaman aşımından sonra gelen geç yanıt, sonraki çağrının yanıtı sanılıyor.

### H10. Deney modu: tanım doğrulanmıyor, hatalar raporda gizli: P1, Doğrulandı

**Deney.** `--experiment` hidrolik dünyasında `machine:Silindir.x` ölçütüyle çalıştırıldı.

- Altı koşunun **altısı da başarısız** oldu ("Dünyada 'machine:Silindir' adında bir nesne yok").
- Süreç `ROBOTWIN_EXPERIMENT_DONE` ile ve çıkış kodu 1 ile bitti; bu doğru. (Bu sayfanın ilk sürümü burada "çıkış kodu 0" diyordu: ölçüm bir boru üzerinden alınmıştı ve kod borunun son komutuna aitti. Yeniden ölçüldü, düzeltildi.)
- Hata yalnız `runs.csv`'nin son sütununda görünüyor. `report.md` "6 failed" diyor ama tabloları 0 ile dolduruyor.
- API'nin gözlem öneklerini (`machine:`, `part:`, `pin:`) deney ölçütleri tanımıyor; ikisi ayrı dil konuşuyor.
- Geçersiz ölçüt adı (`nope:zz`) koşu başlamadan reddedilmiyor.

**Yapılmalı:**

- Deney tanımı başta doğrulanmalı.
- API'nin gözlem adları ölçüt olarak da kullanılabilmeli.
- Raporda hatalar en üstte özetlenmeli.
- "Kabul ölçütü" (örneğin `x_max ≤ 0.2`) eklenip sonuç başarılı/başarısız olarak verilmeli.

### H11. Başsız modda kablolar sessizce fiziksiz: P1, Doğrulandı + Kodda

**Deney.** 4 kablolu araba dünyası Linux'ta yüklendi. Olay kanalında kabloların fiziksiz kaldığına dair hiçbir uyarı yok.

**Neden:**

- Fiş konumları yalnız Windows'taki `--bake-geometry` ile üretilen dosyadan geliyor.
- Konumu olmayan kablolar sessizce atlanıyor (`WorldPhysics.Cables.cs:112`).
- Üretilmiş dosyada dünyanın özeti (hash) yok; dünya değişince eski geometri sessizce uygulanıyor.

**Yapılmalı:**

- Kısa vadede: bir uyarı olayı ve `cable_physics: off | partial | on` durum alanı; geometri dosyasına dünya özeti ve uyuşmazlıkta uyarı.
- Uzun vadede: fiş konumları CoreSim'de hesaplanmalı, böylece Linux'ta da tam kablo fiziği olur.

### H12. Esnek gövde, buhar ve sıcaklık alanları API'den okunamıyor: P2, Doğrulandı

**Deney.** Esnek gövde şablonunda (10 nesne) ve buhar şablonunda (6 nesne) `machine.list` **boş** döndü. Levhanın parça konumları, gerilmesi, buhar miktarı ve su sıcaklık dağılımı hiçbir yöntemle alınamıyor. Modeller CoreSim'de var (`WorldPhysics.FlexState/FlexPlate/Vapour`, `Mechanics/Liquid`), ama API'ye bağlı değil.

Ayrıntı 4. bölümde.

### H13. Firmware'in hız maliyeti: P2, Doğrulandı

Ölçümler (4 çekirdekli Linux):

| Senaryo | Firmware açık | Firmware kapalı | Fark |
| --- | --- | --- | --- |
| Engelden kaçan robot, araç modu | RTF 1,22 | RTF 9,49 | ~7,8× |
| Araba dünyası | RTF 3,70 | RTF 4,53 | küçük |

Bu bir hata değil; ATmega328P emülasyonunun maliyeti. Ama kullanıcı bunu bilmiyor.

**Yapılmalı:** 5. bölümdeki "hızlı / hassas mod" ve profiler işleri.

### H14. Linux'ta test takımı kırık ve hiç koşulmuyor: P1, Doğrulandı

**Deney.** `dotnet test CoreSim/tests/RobotTwin.CoreSim.Tests -c Release` Linux'ta (4 çekirdek) çalıştırıldı: 1748 test, **1599 geçti, 4 başarısız**, 145 atlandı, süre 12 dk 50 s.

Başarısız testler:

- **`OcctBridgeTests` (3 test):** "the Open CASCADE bridge is built for Windows" iletisiyle başarısız oluyor. Bu testler Windows dışında atlanmalı, başarısız sayılmamalı.
- **`VapourTests.SteamCondensesOnAColdLidAndDripsBack`:** "12 s: dripped back 0.00 g" ölçüyor. Buhar kapakta yoğuşuyor (0,05 g), ama film geri damlamıyor.
    - Sonuç `DOTNET_PROCESSOR_COUNT` 1, 4 ve 24 ile **aynı**. Yani iş parçacığı yarışı değil, platforma bağlı bir sayısal fark. Olası neden: matematik kütüphanesi, Windows'ta CRT, Linux'ta libm.
    - Uygulamanın kendisi bu davranışı Windows'ta gösteriyor (kılavuzdaki damla GIF'i). Buna göre aynı dünya **Linux başsız sürümünde farklı davranıyor**.

CI yalnız `windows-latest` üzerinde çalışıyor (`.github/workflows/ci.yml:15`), oysa başsız araç Linux için de yayımlanıyor. Bu fark bu yüzden hiç görülmemiş.

**Yapılmalı:**

- CI'a Linux işi eklenmeli: CoreSim testleri, Headless derlemesi ve Python testleri.
- Windows'a özgü testler platform koşuluyla atlanmalı.
- Buhar damlaması için kök neden bulunmalı.
- Windows ile Linux arasında seçili şablonlarda "aynı sonuç" karşılaştırması (altın iz) eklenmeli. Bugünkü belirlenimcilik iddiası yalnız aynı platform içinde doğrulanıyor.

### H15. Python istemcisinin testleri CI'da yok ve belgelenen komutla kırık: P2, Doğrulandı

- Belgelenen komut `python -m unittest discover -s python/tests` ile `test_experiment` içe aktarılamıyor ("No module named 'robotwin'"). `test_robotwin.py` yolu kendisi ekliyor, `test_experiment.py` eklemiyor. `pytest` ile de aynı hata çıkıyor.
- `PYTHONPATH=python` verilince bütün testler geçiyor: 20 test, ROS köprüsü dahil.
- CI'da Python testlerini koşan bir adım yok; yalnız belge ve bağımlılık denetimleri var.

**Yapılmalı:** test dosyalarının yol kurulumu birleştirilmeli (ya da paket kurularak çalıştırılmalı) ve Linux CI işine Python testleri eklenmeli.

### H16. Bir istemcinin uzun adımı bütün istemcileri bekletiyor: P2, Doğrulandı

**Deney.** Bir istemci 30 s'lik `sim.step` yaparken (duvar saatinde 2,1 s), ikinci istemcinin `ping`'i **1,9 s** bekledi.

Belgelenmiş bir davranış ("istekler sırayla"), ama paralel ortamda bir izleme istemcisi (durum ekranı, ROS köprüsü) simülasyon sürdükçe yanıt alamıyor.

**Yapılmalı:** `ping`, `sim.status` ve `events.poll` gibi salt okunur, hafif istekler adım sürerken yanıtlanabilmeli; uzun adımlar parçalara bölünüp iptal edilebilmeli.

### H17. Adım sayısı sessizce yuvarlanıyor; mantıksal değer ve metin sayı sayılıyor: P2, Doğrulandı

**Deney.** `sim.step {dt: 0.01, steps: X}`:

| `steps` | Atılan adım | Zaman |
| --- | --- | --- |
| `2.5` | 2 | 0,02 s |
| `2.9` | 3 | 0,03 s |
| `true` | 1 | 0,01 s |
| `false` | 0 | 0 |
| `"3"` | 3 | 0,03 s |
| `0.001` | 0 | 0 |

Kesirli sayılar banker yuvarlamasıyla (2,5 → 2) sessizce tamsayıya çevriliyor; `true`/`false` ve sayı içeren metinler de kabul ediliyor. Bir AI ajanının hatalı ürettiği bir değer hata vermek yerine beklenmedik bir adım sayısına dönüşüyor.

**Yapılmalı:** `steps` yalnız pozitif bir tamsayı olmalı; kesirli sayı, mantıksal değer ve metin -32602 ile reddedilmeli.

**API zamanı ile fizik zamanı (dış değerlendirmenin "hata adayı"):** uyuşmazlık bulunmadı. 20 m'den serbest düşen 5 cm'lik çelik küpte `dt = 0,01 × 50`, `dt = 0,5 × 1`, `dt = 0,07 × 7` ve `dt = 0,0003 × 1000` aynı zamanı ve aynı konumu verdi. Analitik düşüşten kalan %0,3'lük fark hava direnciyle açıklanıyor.

### Bu turda sorunsuz bulunanlar

- **Belirlenimcilik:** aynı tohumla tekrar koşu ve toplu/tekil adımlama, dört dünyada bit bit aynı.
- **Sensörler:** lidar ve IMU gürültüsü tohuma bağlı (aynı tohum aynı sonuç, farklı tohum farklı sonuç). Lidar engeli doğru mesafede görüyor (0,53 m). Menzil sensörü engeli adıyla bildiriyor. 160×120 kamera okuması ~60 ms.
- **Dron:** irtifa tutma kipinde 1 m hedefe 5 s'de 0,974 m, yatış ve yunuslama 0.
- **PLC'nin toparlanması:** `world.reset` STOP'taki PLC'yi yeniden RUN'a alıyor. Ancak STOP'tan çıkmanın başka API yolu yok (4. bölüm).
- **Hata işleme:** Studio kodunda boş `catch {}` yok. Güncelleme indirmesindeki hata, iptal ve yeniden deneme akışı düzgün.

---

## 2. Kod incelemesinde bulunan hatalar (Studio)

Bu bölümdeki maddeler Windows'ta çalıştırılarak denenmedi. Kanıtlar kod satırlarıdır; en ağır olanlar ikinci kez elle okunarak doğrulandı (✔).

### 2.1 Veri kaybı

| # | Sorun | Kanıt | Öncelik |
| --- | --- | --- | --- |
| K1 ✔ | **Dünyada Ctrl+Z belgeyi yarım geri yüklüyor.** Yalnız başlık, ortam, nesneler, kablolar, eklemler ve parçalar geri geliyor. Eşleşmeler (mate), kaplinler, patlatılmış görünüm, HMI, SDK, katmanlar ve oda ışığı gelmiyor. Kartların devre/kod tasarımları (`Designs`) anlık görüntüde hiç yok: son Arduino'yu silip geri alınca kart **devresiz ve kodsuz** geri geliyor. Kılavuz (07-dunya.md) HMI düzenlemelerinin geri alınabildiğini söylüyor. | `Shell/Workspace.cs:972-990`, `WorldDocument.cs:597, 913` | P0 |
| K2 ✔ | **Yedekler dosya adıyla tutuluyor.** Farklı klasörlerdeki iki `robot.rwproj` aynı yedek geçmişini paylaşıyor. "Geri yükle" bir projeyi ötekinin sürümüyle ezebiliyor. Kaydedilmemiş iki "Yeni Devre" aynı dakikada aynı dosyaya otomatik kaydediliyor. | `Shell/Backups.cs:35-39, 66-73, 113-131` | P1 |
| K3 | **Ayarlar ve panel düzenleri atomik yazılmıyor.** Bozuk dosya açılışta sessizce varsayılanlara dönüyor: tema, kısayollar, sık kullanılanlar ve yedek ayarları kaybolur, ilk kayıtta da kayıp kalıcı olur. | `Shell/AppSettings.cs:311-341`, `DockManager.cs:1329`, `WorkspaceProfiles.cs:174` | P1 |
| K4 | **Alt editörlerde geri alma ve "kaydedilmedi" sorusu yok.** Ayak izi, eskiz, merdiven (ladder) ve parça oluşturucu etkilenir. Ayak izi ve eskizde Esc pencereyi kapatıp işi atıyor; merdivende basamak silme onaysız. | `Pcb/FootprintEditor.cs:597`, `Modeling/SketchEditorWindow.cs:106`, `Pages/LadderWindow.cs` | P1 |
| K5 | **Kod editörü (olası).** Okunamayan bir dosyada yer tutucu metin ("// okunamadı") düzenlenebilir kalıyor; 400 ms'lik otomatik kayıt onu gerçek dosyanın üstüne yazabilir. Diskteki kod düzenlemeleri uygulama kapanırken boşaltılmıyor olabilir. | `Pages/CodePage.xaml.cs:377-386, 472-499` | P1 |
| K6 | "Ayarlar kaydedildi" kayıt başarısız olsa da gösteriliyor. | `Pages/SettingsPage.xaml.cs:497-502` | P2 |
| K7 | Ayar içe aktarma onaysız ve geri alınamaz. `{}` bile bütün tercihleri sıfırlıyor; aralık dışı değerler (ölçek 0) kabul ediliyor. | `Pages/SettingsPage.More.cs:309-331` | P2 |
| K8 | Takılı olmayan sürücüdeki son dosyalar listeden kalıcı olarak siliniyor. Erişilemeyen ağ yolu açılışı bekletebiliyor. | `Shell/Workspace.cs:1025-1067` | P2 |
| K9 | "Proje klasörü" ayarı kaydet/aç pencerelerinde kullanılmıyor. Ayar boşaltılırsa yedekler göreli bir klasöre (çoğunlukla Program Files'a) yazılmaya çalışıyor. | `SettingsPage.xaml.cs:122, 592-602`, `Backups.cs:25` | P2 |

### 2.2 Yanlış sonuç veren girişler

| # | Sorun | Kanıt | Öncelik |
| --- | --- | --- | --- |
| K10 | **Şema parametreleri doğrulanmıyor.** Dirence "abc" yazılırsa simülasyonda sessizce 1 kΩ oluyor; "NaN" ve negatif değerler geçiyor; "1m" (mili) ile "1M" (mega) için geri bildirim yok. | `SchematicPage.xaml.cs:830, 1111-1117`, `PartLibrary.cs:94-95` | P1 |
| K11 | **Dünya sayısal alanları NaN/Infinity kabul ediyor.** Eklem sınırlarında alt ≤ üst denetimi yok. Bileşen parametreleri ham metin olarak saklanıyor; hidrolik strok `NaN` olabilir. Geçersiz I²C adresi sessizce 0 oluyor. | `WorldPage.xaml.cs:499-502, 1161, 1278-1284`, `WorldPage.JointLimits.cs:60`, `WorldPhysics.Hydraulics.cs:238` | P1 |
| K12 | AC analiz alanları SI öneklerini tanımıyor ("10k" → 10 Hz); geçersiz değer sessizce varsayılana dönüyor. PCB sayı kutusu geçersiz girişi sessizce geri alıyor. | `SchematicPage.Ac.cs:113`, `Pcb/PcbForms.cs:53-65` | P2 |
| K13 | **Türkçe "I" sorunu.** Ağ ve PCB aramasında `CurrentCultureIgnoreCase` kullanılıyor; tr-TR'de "miso" aranınca "MISO" bulunmuyor. | `SchematicPage.Nets.cs:96-101`, `PcbPage.Inspect.cs:200` | P2 |
| K14 | Ondalık ayırıcı tutarsız: aynı sayfada "2.5" ve "2,5" birlikte görünüyor; İngilizce arayüzde "Precise (0,1 ms)". | `WorldPage.xaml.cs:494` / `WorldPage.GridSnap.cs:171`, Render ekran görüntüsü | P2 |
| K15 | (0,0)'daki parça "yerleştirilmemiş" sayılıp her senkronda yeniden otomatik yerleştiriliyor (olası). | `PcbPage.xaml.cs:709-715` | P3 |

### 2.3 Kararlılık ve performans

| # | Sorun | Kanıt | Öncelik |
| --- | --- | --- | --- |
| K16 | **Her alan değişikliği bütün denetçiyi ve 3B sahneyi yeniden kuruyor**, üstüne tam JSON anlık görüntü alıyor (200 adım, gömülü ağlarla). X'ten Y'ye Tab'la geçince odak kayboluyor; büyük sahnede düzenleme yavaşlıyor. | `WorldPage.xaml.cs:229-249`, `World/WorldScene.cs:220-257`, `Workspace.cs:935` | P1 |
| K17 | ESP32 derlemesi Çalıştır'a basınca UI iş parçacığında yapılıyor; pencere ilerleme göstermeden donuyor. Derleme hatası yalnız uyarı olarak kalıyor ve koşu "programlı kart" diye devam ediyor. | `World/WorldSession.cs:84, 707, 716` | P1 |
| K18 | Merdiven editörü 150 ms'de bir bütün basamakları yeniden çiziyor ve ST'yi yeniden derliyor. Yorum alanı yazılamıyor (odak kayboluyor), dünya dururken bile CPU harcanıyor. | `Pages/LadderWindow.cs:185, 287, 296-317` | P1 |
| K19 | Kenar çubuğu, kapalı ya da simge durumunda olsa bile her 3 s'de UI iş parçacığında tam ERC çalıştırıyor. Otomatik kayıt kirli belgeleri UI iş parçacığında seri hâle getiriyor. | `MainWindow.xaml.cs:547-558, 721-750` | P2 |
| K20 | Derleme istisnaları yakalanmıyor; durum "Derleniyor…"da kalıyor ve genel hata işleyici simülasyonu durduruyor. F7/F5 devre dışı düğmeleri atlayıp ikinci bir derleme başlatabiliyor; İptal düğmesi yok. | `Firmware/ArduinoCompiler.cs:354-385`, `CodePage.xaml.cs:802-819, 1002-1011` | P2 |
| K21 | Arka planda yol çizme/DRC sürerken geri alma ve yan panel açık kalıyor; sonuç sessizce atılabiliyor (olası). | `PcbPage.xaml.cs:1293-1336` | P2 |
| K22 | Her Render penceresi `AppSettings.Changed`'a abone olup hiç ayrılmıyor; kapanan render'lar bellekte kalıyor (olası). | `World/WorldScene.cs:113`, `Analysis/RenderWindow.cs:146` | P2 |
| K23 | Kayıt durumu Durdur'da sıfırlanmıyor: düğme "Kaydı bitir"de kalıyor, sonraki render yanlış süreyle açılıyor. | `WorldPage.Analysis.cs:40-71`, `WorldPage.xaml.cs:252-260` | P2 |
| K24 | 71 `BeginChange/CommitChange` çiftinin hiçbiri istisnaya karşı korunmuyor: yarım uygulanmış değişiklik ve öksüz anlık görüntü kalabiliyor. `Workspace.CancelChange` ile `ModelEditor.CancelChange` aynı adla farklı şey yapıyor. | `PcbPage.xaml.cs:345-351`, `Modeling/ModelEditor.cs:220-234` | P2 |

### 2.4 Güvenlik (kodda)

| # | Sorun | Kanıt | Öncelik |
| --- | --- | --- | --- |
| K25 ✔ | **ESP32 hızlı modunun yalıtımı sessizce düşebiliyor.** Yalıtımlı süreç başlatılamazsa çizim DLL'i **uygulamanın kendi sürecine** yükleniyor; yalnız kartın olay günlüğüne bir satır yazılıyor. Süreç sunucusu (`.host`) hiç yoksa o satır da yazılmıyor. AppContainer kurulamazsa çizim, kullanıcının tam yetkileri ve ağ erişimiyle düz bir alt süreçte çalışıyor. `CodeTrust`, ESP32'yi "korumalı alanda çalışır" diye güven sorusunun dışında tutuyor. Kılavuz koşulsuz yalıtım vaat ediyor (`04-kod.md:235`, `07-dunya.md:349`). Sonuç: internetten gelen bir projenin çizimi kullanıcıya sorulmadan dosyalara ve ağa erişebilir. | `Firmware/Esp32/Esp32CoSimulation.cs:598-628`, `Esp32SketchProcess.cs:47-60, 168-189`, `Shell/CodeTrust.cs:13-14` | P1 |
| K26 | **Güncelleme kurulum programının imzası denetlenmiyor.** Yayında SHA-256 yoksa yalnız boyut denetimiyle "Çalıştır" öneriliyor; özet varsa da aynı yayından geliyor. Authenticode denetimi hiç yok. | `Updates/UpdateFlow.cs:52-54`, `UpdateCore.cs:239` | P2 |

**Yapılmalı:**

- K25: kodun nereden geldiği bilinmiyorsa (internet işaretli dosya) yalıtımsız çalışma ya reddedilmeli ya da `CodeTrust` ile sorulmalı.
- K25: kartın yalıtım düzeyi (korumalı / süreç / uygulama içi) arayüzde görünmeli.
- K25: kılavuz gerçek davranışı anlatmalı.
- K26: kurulum programı çalıştırılmadan önce kod imzası doğrulanmalı; doğrulanmamış "yine de çalıştır" yolu kaldırılmalı.

### 2.5 Rehber, HMI, Modelleyici, Sorunlar paneli, ilk açılış

| # | Sorun | Kanıt | Öncelik |
| --- | --- | --- | --- |
| K27 | **"İlk robot" rehberi bitirilemez hâle gelebiliyor.** Rehberin dünyası yalnız 1. adımdaki "Servo kolu aç" düğmesiyle tanınıyor. Kullanıcı şablonu kendisi açarsa ya da 1. adımı atlarsa sonraki adımların hiçbiri tamamlanmış sayılmıyor; "benim yerime yap" düğmeleri hiçbir şey yapmıyor ya da yanlış belgeyi kaydediyor. | `MainWindow.Guide.cs:114-137, 149-209, 246` | P1 |
| K28 | Rehberde kaldığı yerden devam yok: kart kapatılınca, dil değişikliğinden sonra yeniden başlatılınca ya da çökmede ilerleme kayboluyor. | `MainWindow.Guide.cs:99, 395-403` | P2 |
| K29 | Öğrenme yolundaki elle yapılan adımlar denetlenmiyor ("Yaptım, sonraki" her zaman ilerliyor). Rehber kartı sabit, taşınamıyor ve küçültülemiyor; küçük pencerede hedefi örtebilir (olası). | `MainWindow.Learning.cs:139`, `Guide.cs:258-273` | P3 |
| K30 | **HMI değişkenleri PLC'ye karşı denetlenmiyor.** Yazım hatalı bir değişken çalışırken "—" ya da sönük lamba olarak görünüyor; durmuş dünyadan ayırt edilemiyor. Ona bağlı alarm hiç tetiklenmiyor. Min/Max için min < max denetimi yok. Silinen PLC'nin kimliği bayat kalıyor. | `World/HmiDesigner.cs:557, 581, 625-648, 713`, `WorldPage.Hmi.cs:68` | P2 |
| K31 | Derlenmeyen PLC programı uyarısız kaydedilip yükleniyor ve çalışan PLC STOP'a düşüyor; derleme hatalarının yalnız ilki durum çubuğunda görünüyor. | `WorldPage.Plc.cs:44-52` | P2 |
| K32 | **Sorunlar paneli çalışma zamanını kapsamıyor.** Yalnız ERC, DRC, son kod derlemesi, montaj/proje denetimi ve model sınırları sayılıyor. Dünya arızaları, firmware çökmesi/bekçi sıfırlaması, PLC STOP ve derleme hataları, HMI ve model özellik hataları sayılmıyor. PLC STOP'tayken durum çubuğu "0 hata" gösterebilir. Proje denetimi satırları sorunun kaynağına (satır, parça) götürmüyor. | `MainWindow.Problems.cs:44-50`, `MainWindow.Check.cs:172-174`, `ProjectCheckWindow.cs:187, 201` | P2 |
| K33 | Modelleyicide başarısız ya da etkisiz özellikler sessiz kalıyor: parçayı ıskalayan kesme ya da boş araç geçmişte işaretlenmiyor. Ağ tabanlı parçada "Geçmişi ağa uygula" hiçbir şey yapmıyor. Delik ölçü ve tür kutuları etiketsiz. Eskiz kısıt hataları ise iyi gösteriliyor. | `Modeling/ModelFeatures.cs:113-116`, `ModelEditor.cs:830`, `ModelPage.History.cs:24-141` | P2 |
| K34 | Açılış sırasında ana pencere kurulamazsa her zaman üstte duran açılış ekranı kapanmıyor, hata penceresi de çıkmıyor (olası). Hızlı kurulum, gösterildi bayrağı kurulumdan önce kaydedildiği için ilk açılış yarıda kalırsa bir daha önerilmiyor. | `App.xaml.cs:225, 315-347`, `StartupSplash.cs:86`, `Guide.cs:71-74` | P2 |

### 2.6 Montaj ve logo

| # | Sorun | Kanıt | Öncelik |
| --- | --- | --- | --- |
| K35 ✔ | **PCB'si olan bir proje Montaj'a tek bir kart nesnesi olarak giriyor.** PCB eşitlemesi, ayak izi olan her parçayı karta koyuyor: motor iki lehim pedi (`WIRE-2`), servo 3 pinli başlık, HC-SR04 4 pinli başlık olarak. Montaj ise "PCB'deki her şey karta lehimli" kabul ediyor. Engelden kaçan robot denendi: PCB'siz Montaj 12 nesne (7 parça, şasi, iki tekerlek, sarhoş teker, teker ayağı); PCB'li Montaj **tek nesne** ("… (kart)"): pil, motorlar, sensör ve sürücüler kartın içinde, şasi ve tekerlek yok. Bir motoru karttan silmek de işe yaramıyor; sonraki eşitlemede geri ekleniyor. `AssemblyForm.WithPcb`'nin kendi belgesi "motorlar, piller … ayrı, karta kabloyla bağlı" diyor. PCB'nin 3B modelini üreten kod da motoru ve servoyu "kart dışında" sayıp tel uçları ve konnektör çiziyor; yani kavram 3B çizimde var, Montaj'da yok. | `CoreSim/.../Pcb/Board.cs:1001` (`Synchronize`), `Sandbox/ProjectAssembly.cs:681-710` (`UsePcb`, `OnBoard`, `BoardPackage`), `Sandbox/WorldDocument.cs:288-298`, `Studio/.../Models3D/GenPackages.cs:390, 418` | P1 |
| K36 ✔ | **Başlık çubuğundaki logo açık temalarda bozuluyor.** Logo şeffaf zemin üzerine sabit, neredeyse beyaz bir mürekkeple (`#EDEDEF`) ve neredeyse siyah deliklerle (`#0E0E10`) çiziliyor. Açık zeminde beyaz halka ve kol kayboluyor, yalnız koyu delik noktaları kalıyor. Yedi açık temanın ve özel açık temanın hepsinde böyle. Aynı çizim Ayarlar → Hakkında'da da kullanılıyor (olası, aynı neden). Ana sayfa, Yardım, açılış ekranı ve uygulama simgesi logonun koyu kutulu sürümünü kullandığı için doğru görünüyor. Kılavuzdaki açık temalı Kod görüntüsünde de bozukluk görülüyor (`docs/images/en/code-debug-unified.png`, sol üst). Karşıtlık denetimi yalnız yazıları yargıladığı için bunu yakalamıyor. | `Branding/Logo.cs:17-18, 23-33`, `MainWindow.xaml.cs:158`, `Pages/SettingsPage.xaml.cs:57` | P2 |

**Yapılmalı:**

- K35: 9. bölümdeki "kart dışı" kavramı. Kısa vadede Montaj, konnektör ya da tel pedi ayak izi taşıyan parçaları (motor, servo, pil, modüller) kart dışı saymalı: kartta konnektörü kalır, cihaz ayrı bir 3B gövde olur ve konnektöre kabloyla bağlanır.
- K36: logo her yerde **aynı** olmalı. En sade çözüm, başlık çubuğunda ve Hakkında'da da uygulama simgesindeki koyu kutulu logoyu kullanmak: tema ne olursa olsun aynı görünür. Logo tema rengine boyanacaksa hem mürekkep hem delik rengi temadan alınmalı ve tema değişince yeniden çizilmeli. Karşıtlık denetimi logoyu ve simgeleri de kapsamalı; açık temalarda alınan ekran görüntüleri bir regresyon testine eklenmeli.

---

## 3. Arayüz ve kullanıcı deneyimi değerlendirmesi

Ana ilke (ChatGPT'nin değerlendirmesiyle aynı): **RobotWin'in sorunu özellik eksikliği değil, özelliklerin bir iş akışı olarak sunulmaması.** Aşağıdakiler kod incelemesi ve kılavuzun güncel ekran görüntüleri (Ana sayfa, Dünya, Render) üzerinden yapıldı.

### 3.1 Genel kabuk ve gezinme

- **Yıkıcı onaylarda Enter "Sil"e basıyor** ✔ (P1, U1). `Dialog.Show`'da ilk düğme her zaman birincil ve varsayılan. Diskten silme, çalışma alanı silme ve montaj kaldırma bu düzenle çağrılıyor. Tek düğmeli pencereler Esc ile kapanmıyor. Yıkıcı işlemlerde tehlike stili kullanılmalı, varsayılan Vazgeç olmalı.
- **Sol gezinme ve kartlar klavye ve ekran okuyucuyla kullanılamıyor** (P1, U2).
    - Ray, örnek kartları, şablon satırları ve tema kutuları fareyle tıklanan `Border`/`Grid`'ler; odak alamıyorlar.
    - ~126 yalnız simgeli düğmeye karşılık uygulamada yalnız 2 `AutomationProperties` var.
    - Klavye denetimi (`KeyboardAudit`) bu öğeleri göremiyor.
    - `docs/ACCESSIBILITY.md` eskimiş ("yalnız Türkçe", "her zaman koyu tema").
- **Otomatik arayüz ölçeği metni okunamaz kılıyor** (P1, U3). Ölçek 1920×1032'ye göre hesaplanıyor ve 0,6'ya kadar iniyor. 1366×768'de ya da %150 Windows ölçeklemesinde gövde metni ~9 px'e düşüyor; pencereyi ekranın yarısına yaslamak her şeyi %60'a küçültüyor. Varsayılan olarak 1'in altına inilmemeli; küçültme isteğe bağlı olmalı.
- **Kısayol etiketleri dört yerde elle yazılmış** (P2): menü, komut paleti, ray ipuçları ve ana sayfa listesi. Kullanıcı tuşu değiştirince bunlar eski tuşu göstermeye devam ediyor. Etiketler tek kaynaktan (`Shortcuts` kaydı) okunmalı. Aynı tuşun çakıştığı yerler de var: Ctrl+B ray / PCB dolgu kaldırma / Model pah.
- **Hatalar yalnız gizlenebilen durum çubuğunda** (P2, U5). ~23 hata iletisi (otomatik kayıt dahil) yalnız durum çubuğuna yazılıyor. Durum çubuğu odak kipinde gizleniyor ve gizleme tercihi kaydedilmiyor. Hatalar için bildirim (toast) ve bildirim geçmişi olmalı.
- **Ana sayfa** (ekran görüntüsünden):
    - Ana sayfa açıkken bile üstte boş bir "New Circuit" sekmesi duruyor.
    - Durum çubuğu ana sayfada "0 parts · 0 wires" gösteriyor.
    - "News · 11 new" yazıyor ama 3 haber görünüyor.
    - "No saved projects yet" boş durumunda eylem yok ("İlk robotunu yap", "Örnek aç").
    - Sağ sütunda büyük boşluk var; alttaki ray simgeleri (kütüphane, ayarlar, yardım) etiketsiz.
- **Örnek açmanın üç ayrı yolu farklı davranıyor** (P2). Ana sayfa bilgi ekranı gösterip rehber öneriyor; Dosya menüsü ve Yeni düğmesi bunları göstermiyor. Etiketler birbirini tutmuyor: "Yeni devre / kart" ile "Yeni devre projesi", "Dünya şablonundan" ile "Dünya şablonları". Uygulama içi bir ipucu var olmayan bir menü yolunu gösteriyor (`MainWindow.xaml.cs:637`).
- **Montaj → Dünya geçişi kullanıcıyı kaybettiriyor** (P2). Projeden Dünya'ya geçince boş bir dünya açılıyor; robot içinde değil. "Robotu bu dünyaya koy / boş dünya / şablon" diye sorulmalı.

### 3.2 Dünya sayfası

- **Arıza ve durum modeli dağınık** (P1, U8, en önemli UX işi):
    - PLC STOP yalnız uyarı satırı olarak görünüyor. Sahnede işaret yok, duraklatma yok.
    - ESP32 durması, bekçi sıfırlaması ve düşük gerilim (brown-out) bilgi düzeyinde kaydediliyor.
    - Çözücü durunca durum satırı yazılmıyor ve düğme bozuk duruma "Devam" öneriyor.
    - "Arızada duraklat" ayarı yalnız devre arızalarına uygulanıyor; eklem kopması ve kablo ayrılması kapsam dışı.
    - Olaylar listesinde önem rengi, süzgeç ve kendiliğinden kaydırma yok. Ekran görüntüsünde uzun iletiler kesiliyor ve "V+ fell / recovered" satırları listeyi dolduruyor.

    Önerilen: Çalıştır düğmesinin yanında kalıcı bir **durum merkezi**. Kaynak başına (kart, PLC, kablo, eklem, çözücü) tek bir arıza modeli, kalıcı rozet ve sayaç, her kaynak için ortak duraklatma politikası. Olay listesinde önem rengi, süzgeç, tekrarlayan olayların gruplanması ("×12") ve iletinin tamamını gösteren satır.
- **Kart ve firmware durumu görünmüyor** (P1, U9). Kodsuz kart da çalışıyormuş gibi görünüyor; eski derleme yalnız günlükte belirtiliyor. Her kart ve PLC için bir durum çipi olmalı (çalışıyor / kod yok / derleme hatası / durdu / STOP), derleme de Çalıştır'dan önce arka planda ilerleme göstererek yapılmalı.
- **Denetçi düzenleme deneyimi** (P1). K16'daki yeniden kurma odağı kaybettiriyor. Ayrıca:
    - Sınırlar sessizce uygulanıyor: boyut en az 1 mm, duvar 0,3 mm, kanat 0,5 mm.
    - Geçersiz değer sessizce yok sayılıyor.
    - "Kütle (g, 0 = otomatik)" gibi sihirli değerler kullanılıyor.

    Ortak, doğrulayan bir sayı alanı gerekli: sonlu sayı, alt/üst sınır, birim, kırmızı hata durumu ve "neden" ipucu. Bu alan uygulamanın her yerinde aynı olmalı.
- **Çalışırken düzenleme tutarsız** (P2). Sürükleme engelleniyor, ama denetçi düzenlemeleri, Sil ve "Bileşen ekle" çalışıyor; değişiklikler fizik kopyasına geçmiyor. "Etkin" kutusu çalışırken sessizce hiçbir şey yapmıyor. Ya düzenleme kilitlenmeli ya da "sonraki çalıştırmada uygulanır" diye açıkça gösterilmeli.
- **Ekleme noktaları çok, adlar tutarsız** (P2):
    - Ekleme için 7 palet sekmesi, ağaçta "Oluştur" menüsü, "Bileşen ekle", ayrı bir "Davranış…" ve komut paleti var.
    - "Bileşen ekle" 31 denetçi bölümünün en altında kalıyor.
    - Kılavuz "Özellik ekle → Arıza senaryosu" diyor, düğmenin adı "Bileşen ekle".
    - Parça paleti arama yokken kategorileri sessizce 40 öğede kesiyor ("tümünü göster" yok).
- **Render penceresi** (P2; yol haritasında "baştan yapılacak" olarak duruyor). Ekran görüntüsü ve koddan:
    - Sabit 1440×900 pencere, sabit 290 px ayar sütunu, ayırıcısız 250 px sonuç sekmeleri; ortak panel sistemi dışında.
    - Süre 120 s'de, gerilme 12 parçada sessizce kesiliyor.
    - Dünya sayfasının fare ipucu ("Left: select/move…") oynatma görünümünde gereksiz yere tekrar ediliyor.
    - "Automatic unit" açılır kutusu kesik.
    - 0,4 s'lik kayıt 74,5 s sürüyor ama tahmini süre ve iptal yok.
    - `Render()` ateşle-unut çağrılıyor; beklenmeyen hatalar kayboluyor.

    Önerilen: ortak yerleşim sistemine taşınmalı, başlamadan önce tahmini süre gösterilmeli, iptal ve arka plan kuyruğu eklenmeli, sınırlar görünür olmalı.
- **Küçük sorunlar** (P3):
    - "1 programmed boards" tekil/çoğul hatası.
    - Araç ipucunda "τ -0.000 N·m" (negatif sıfır).
    - "Fixed (anchored to the ground/ta…" satırı kesiliyor.
    - Sol dikey araç çubuğu etiketsiz.
    - Başka bir dünya sekmesine geçmek çalışan dünyayı uyarısız durduruyor.

### 3.3 Editörler (Devre, PCB, Kod, Model)

- **Geri alma ne yaptığını söylemiyor ve Devre ile PCB tek yığını paylaşıyor** (P1, U13). PCB'de Ctrl+Z sessizce bir şema düzenlemesini geri alabiliyor. Her adımın bir etiketi olmalı ("Geri al: R3 taşındı"), bir geçmiş listesi olmalı ve adımın hangi sayfadan geldiği görünmeli.
- **Gezinme editörden editöre değişiyor** (P2):
    - Tekerlek yakınlaştırması: Şema, PCB ve ayak izi kaydırma miktarını yok sayıyor (dokunmatik yüzeyde çok hızlı yakınlaşıyor); Model saygı gösteriyor.
    - Kaydırma: Şemada orta tuş ya da Space, PCB'de orta ya da sağ tuş, Modelde orta tuş ya da Alt+sol.
    - Sığdırma: Şemada F/Home, PCB'de Home; PCB'de F seçimi çeviriyor.

    Ortak bir gezinme sözleşmesi ve ayarlarda çakışma denetimi olmalı.
- **PCB'de üst üste binen nesneler seçilemiyor** (P2). Yolun altındaki parça tıklanamıyor. Alt+tık ile dolaşma ya da "seçimi netleştir" menüsü eklenmeli.
- **Otomatik yerleştirme bütün yolları onaysız siliyor** (P2). Geri alınabiliyor, ama kullanıcıya bu söylenmiyor.
- **Değer alanları parse edilen değeri göstermiyor** (P1, K10). Alanın altında "= 1 mΩ" gibi bir yankı ve ERC'de "anlaşılamayan değer" kuralı olmalı.
- **Kod sayfası** (P2):
    - "project" firmware'i derlenmemişse ileti teknik: "Could not find file '…\project'". Onun yerine "Bu kartın kodu derlenmemiş" denip "Derle" eylemi sunulmalı.
    - Eski derleme yalnız simülasyon günlüğünde belirtiliyor; Çalıştır düğmesinde rozet olmalı.
    - Derleme için İptal düğmesi yok.
- **Merdiven (ladder) editörü RUN/STOP/FAULT göstermiyor** (P1, U16, H1 ile bağlantılı). Arızalı PLC'nin kontakları son durumda donup canlıymış gibi görünüyor. Pencerede durum bandı, tarama sayısı ve "Yeniden başlat" düğmesi olmalı; RUN dışında kontaklar griye dönmeli.

### 3.4 Kütüphane ve ayarlar

- Kullanıcının kendi parçaları silinemiyor.
- Sonuçsuz aramada boş ızgara görünüyor; "sonuç yok" durumu yok.
- Arama kutusu sabit 520 px genişlikte.
- Son dosyaları temizleme onaysız.
- İngilizce arayüzde bile Türkçe klasör ve dosya adları oluşturuluyor ("Yedekler", "Kod", "Adsız").
- Dil paketi klasörü ayar klasöründen ayrı (`RobotWin\lang` ile `RobotWinStudio`).

### 3.5 Belgeler ile arayüz arasındaki farklar

- **Dünya bölümü var olmayan bir düğmeyi anlatıyor (D1).** "Özellik ekle ▾ / Add feature ▾" artık yok; düğmenin adı "Bileşen ekle / Add component" (`Pages/WorldPage.Features.cs:163`). Eski ad şuralarda geçiyor:
    - `docs/kullanim/07-dunya.md` satır 11, 134, 158, 441, 549, 568, 572, 634;
    - `docs/en/guide/07-world.md` aynı satırlar;
    - `11-yenilikler.md:276` ve `11-whats-new.md:273`.

    Aynı sayfa 13, 168, 172, 227 ve 231. satırlarda doğru adı kullanıyor, yani belge kendi içinde de tutarsız. `en.json:6725`'te de bayat bir girdi var.
- **Kod bölümü koşulsuz yalıtım vaat ediyor** (K25).
- **`docs/ACCESSIBILITY.md` eskimiş:** "yalnız Türkçe" ve "her zaman koyu tema" diyor.
- **CI'daki belge denetimi bu farkları yakalamıyor.** `tools/scripts/doc_check.py` menü yollarını denetliyor ve bu incelemede 81 belgede 0 sorun buldu; düğme adlarını ise kapsamıyor. Denetim, belgelerdeki kalın arayüz etiketlerini dil paketindeki gerçek etiketlerle karşılaştıracak şekilde genişletilmeli.

### 3.6 İş akışı önerileri (yeni özellik değil, mevcutların birleştirilmesi)

1. **Proje durum şeridi.** Üstte `Devre ✓ → PCB ⚠ 2 DRC → Kod ✓ derlendi (12:04) → Dünya ● çalışıyor`. Her aşama tıklanabilir olmalı ve eksik/eski adımı göstermeli. "Kullanıcı devre, PCB, firmware ve dünya arasında kaybolmamalı" sorununun doğrudan yanıtı budur.
2. **Bir parçanın tek kartı.** Seçili parçanın elektriksel bağlantıları, mekanik bağlantıları, firmware pinleri ve canlı durumu (gerilim, sıcaklık, arıza) tek bir yerde gösterilmeli; bugün dört sayfaya dağılmış durumda.
3. **Aşamalı gösterim.** Denetçide yalnız nesnede var olan bölümler açık olmalı, gerisi tek satırlık "Ekle…" listesinde. "Bileşen ekle" düğmesi denetçinin başına sabitlenmeli.
4. **Tek "örnek aç" ve tek "yeni" akışı.** Bütün giriş noktaları aynı bilgi ekranını ve rehber önerisini göstermeli.
5. **Durum ve arıza merkezi** (3.2): uygulamanın her sayfasından erişilebilir, tek bir arıza listesi.
6. **Doğrulayan ortak girdi denetimleri** (sayı + birim + aralık + SI öneki): Devre, PCB, Dünya, Render ve Ayarlar'da aynı davranış.

---

## 4. Headless ve yapay zekâ: geliştirme yönü

Hedef: bir AI ajanının yalnız `sim.step` çağırması değil, **simülasyonun tamamını gözlemleyebilmesi ve sonucun doğruluğunu makine tarafından okunabilir biçimde alması.** Headless grafik arayüzsüz kalmalı; görüntü yalnız istendiğinde üretilmeli.

Bugün API'de 40 yöntem var (oturum, dünya, adım/olay, nesne, makine, sensör, aktüatör, pin, sürüş, uçuş, seri, firmware, devre). Eksik olanlar:

| Yetenek | Bugün | Yapılmalı |
| --- | --- | --- |
| Arıza ve olaylar | Makine arızaları kayıp (H2); yalnız yoklama (poll) | Bütün kaynaklar olay kanalında; olaylara abonelik (bildirim olarak itme); kalıcı arıza kodları |
| PLC | Yalnız `run`, `step`, `scan` | I/Q görüntüsü, değişkenler, arıza metni; `plc.restart`, `plc.load` |
| Görüntü | Yalnız ışın izlemeli kamera/derinlik sensörü | **Ekransız render:** istenen anda PNG, derinlik, kuvvet ve gerilme kaplaması; isteğe bağlı MP4. Ortak sahne verisinden platformlar arası; GPU yoksa düşük kaliteli CPU yolu. |
| Esnek gövdeler | Okunamıyor | Ağ düğümleri, şekil değiştirme, gerilme, en çok gerilen bölge |
| Sıvı, buhar, ısı | Yalnız gaz kabı skalerleri | Parçacık/alan örnekleme (sıcaklık, yoğunluk, buhar ve sis miktarı), toplam kütle ve enerji |
| Kablolar | Linux'ta çoğu zaman fiziksiz (H11) | Kablo durumu (gerilme, kopma, fiş kuvveti); CoreSim'de fiş konumu |
| Durum yönetimi | Yalnız `world.reset` | Simülasyon anlık görüntüsü kaydet/geri yükle (dallanan deneyler için) |
| Deney | Ölçütler API'den ayrı bir dil; kabul ölçütü yok (H10) | Ölçüt = gözlem adı; kabul ölçütleri; parametre taraması; başarılı/başarısız özetli tek komutla rapor (grafikler, olay zaman çizelgesi, teori karşılaştırması, yeniden üretilebilir deney dosyası) |
| CI | Toplu koşu makine arızasında bile 0 koduyla bitiyor | Anlamlı çıkış kodları; JUnit/JSON sonuç biçimi |
| AI araç arayüzü | Python SDK var | Python SDK üzerine **MCP sunucusu**. Önerilen araç adları (ChatGPT'nin önerisi, makul): `robotwin_create_world`, `robotwin_add_component`, `robotwin_run_simulation`, `robotwin_capture_frame`, `robotwin_get_flex_mesh`, `robotwin_plot_signals`, `robotwin_compare_theory`, `robotwin_run_batch`. Bunlar yeni adlardır, bugünkü API yöntemleri değildir. |
| İstek anlamı | Hata dönen istek durumu değiştirebiliyor (H4) | Ya hep ya hiç; dolu bir `data` alanı (neden, alan, `time`) |
| Güvenlik | H7 | Belirteç, çalışma klasörü, sınırlar, yetenek bayrakları |

Önemli bir not: Headless'ın 40 dünya şablonundan yalnız 4'ünü (`car`, `line-follower`, `obstacle-avoider`, `quadcopter`) adıyla açabildiği görüldü. CoreSim'deki bütün `WorldExamples` şablonları API'den adıyla açılabilmeli. Bu inceleme için onları ayrı bir araçla dosyaya dökmek gerekti.

---

## 5. Yol haritası

Sürümler büyüklüğe göre önerilmiştir. Her aşamanın bir **bitti ölçütü** var.

### Aşama 0: acil düzeltme sürümü (0.8.1)

Emniyet, güvenlik ve veri kaybı:

- [ ] H1: PLC STOP'ta çıkışların her adımda zorla kapatılması; Modbus/OPC UA bobinlerinin temizlenmesi; regresyon testi.
- [ ] H2: makine iletilerinin olay kanalına ve `failed`'a aktarılması; `--run` arızada sıfırdan farklı çıkış kodu; deneyde arızalı koşunun başarısız sayılması.
- [ ] H5: istek sınırında bütün istisnaların yakalanması (sunucu çökmez).
- [ ] H7: varsayılan belirteç; HTTP benzeri bağlantının kapatılması; dosya işlemlerinin çalışma klasörüyle sınırlanması; satır, toplu istek ve bağlantı sınırları.
- [ ] K1: Dünya geri almasının bütün belgeyi (tasarımlar dahil) geri yüklemesi; her alanı gidip-geri sınayan test.
- [ ] K2, K3: yedeklerin proje kimliğiyle tutulması; ayarların atomik yazılması ve bozuk dosyanın saklanıp kullanıcıya bildirilmesi.
- [ ] Yıkıcı onaylarda varsayılan düğmenin Vazgeç olması.
- [ ] K25: ESP32 yalıtımı kurulamazsa çizim sorulmadan uygulamanın içinde ya da tam yetkiyle çalışmamalı; yalıtım düzeyi görünmeli; kılavuz düzeltilmeli.
- [ ] K36: başlık çubuğundaki logonun açık temalarda bozulması; logo her temada aynı görünmeli.
- [ ] K26: güncelleme kurulum programının kod imzası doğrulanmalı.
- [ ] H14: CI'a Linux işi (CoreSim, Headless, Python testleri); Windows'a özgü testler Linux'ta atlanmalı.

**Bitti ölçütü:** 6. bölümdeki regresyon testleri CI'da yeşil; bu sayfadaki başsız deneyler tekrar çalıştırıldığında H1, H2, H5 ve H7 yeniden üretilemiyor.

### Aşama 1: doğruluk ve görünürlük (0.9)

- [ ] H3: silindir konumunun kırpılması ve taşmanın ayrı raporlanması; uç durdurucu kabul ölçütü.
- [ ] H4, H6, H8, H9: API isteklerinin ya hep ya hiç çalışması; sayısal doğrulama; şema doğrulaması; tutarlı hata kodları ve İngilizce kalıcı hata nedenleri; boş toplu istek; Python istemcisinde kimlik eşleme.
- [ ] H10: deney tanımının doğrulanması, gözlem adlarının ölçüt olarak kullanılması, kabul ölçütleri.
- [ ] H11: kablo fiziği durumu ve uyarısı; geometri dosyasına dünya özeti.
- [ ] **Durum ve arıza merkezi** (3.2): tek arıza modeli, kart/PLC durum çipleri, olay listesinde renk, süzgeç ve gruplama, her kaynak için duraklatma politikası.
- [ ] Merdiven editöründe RUN/STOP/FAULT bandı ve yeniden başlatma; yorum düzenleme hatası (K18).
- [ ] **Ortak doğrulayan girdi denetimi** ve onun Devre (K10), Dünya (K11), AC/PCB (K12) ve Render'da kullanılması; ondalık ayırıcı politikası (K14); Türkçe "I" düzeltmesi (K13).
- [ ] Firmware derlemesinin Çalıştır'dan önce arka planda yapılması ve "derlenmemiş / eski derleme" uyarıları (K17, 3.3).
- [ ] Alt editörlerde geri alma ve "kaydedilmedi" sorusu (K4); kod editöründe K5.
- [ ] H14: buhar damlaması Linux'ta farklı (0,00 g); kök neden ve Windows ile Linux arasında altın iz karşılaştırması.
- [ ] K35: PCB'li projenin Montaj'da tek nesneye inmesi; parça başına "kart dışı" bilgisi ve konnektör + kablo ile bağlanan ayrı gövdeler (9. bölüm, 1. adım).
- [ ] L1, L2: robotun test dünyasına bağlı bir örnek olarak konabilmesi; dünyadaki kartın kaynağından güncellenmesi ve "eskide kaldı" işareti (12. bölüm).
- [ ] L8, L9: çapraz seçimin test dünyasındaki kartlara da ulaşması; Sorunlar panelinin çalışma zamanını sayması.
- [ ] H15, H16: Python testlerinin yol kurulumu; adım sürerken hafif isteklerin yanıtlanması.
- [ ] Sorunlar panelinin dünya, firmware, PLC, HMI ve model alanlarını kapsaması; proje denetimi satırlarının kaynağa götürmesi (K32).
- [ ] "İlk robot" rehberinin şablon elle açıldığında ya da adım atlandığında da ilerlemesi (K27).
- [ ] HMI değişkenlerinin ve PLC programının kaydetmeden önce denetlenmesi (K30, K31).
- [ ] Belgelerdeki "Özellik ekle" adının düzeltilmesi ve belge denetiminin arayüz etiketlerini de kapsaması (3.5).

**Bitti ölçütü:** her arıza türü (PLC, firmware, kablo, eklem, çözücü) hem arayüzde kalıcı olarak hem de API'de `failure` olayı olarak görünüyor; geçersiz bir sayı hiçbir alanda sessizce kabul edilmiyor.

### Aşama 2: AI ve Headless platformu (0.10)

- [ ] Bütün dünya şablonlarının API'den adıyla açılması.
- [ ] PLC, esnek gövde, sıvı/buhar/ısı ve kablo gözlem yöntemleri (4. bölüm tablosu).
- [ ] Simülasyon anlık görüntüsü kaydet/geri yükle.
- [ ] Olay aboneliği (itme).
- [ ] **Ekransız render:** önce PNG ve derinlik, sonra kaplamalar (kuvvet, gerilme), sonra video; GPU yoksa CPU yolu.
- [ ] Fiş konumlarının CoreSim'de hesaplanması (Windows'ta geometri üretme zorunluluğunun kalkması).
- [ ] MCP sunucusu (Python SDK üzerinde) ve örnek ajan senaryoları.
- [ ] Tek komutla deney raporu: grafikler, olay zaman çizelgesi, teori karşılaştırması, yeniden üretilebilir deney dosyası; CI için JUnit/JSON çıktısı.

**Bitti ölçütü:** bir AI ajanı, örneğin "A4 kâğıdı 3 m'den beş hava yoğunluğu ve dört açıyla bırak, düşüş süresini, dönmeyi, şekil değiştirmeyi ve en büyük gerilmeyi karşılaştır, videolu rapor üret" isteğini masaüstü uygulamaya dokunmadan baştan sona yapabiliyor.

### Aşama 3: proje yapısı ve arayüz (0.11)

- [ ] Proje durum şeridi; Montaj → Dünya akışı; tek "örnek aç" ve tek "yeni" akışı (3.1, 3.5).
- [ ] Denetçide aşamalı gösterim, "Bileşen ekle"nin sabitlenmesi, adların tek terimde birleştirilmesi (3.2).
- [ ] Denetçinin yerinde güncellenmesi (yeniden kurulmaması) ve geri almanın fark (diff) olarak saklanması (K16).
- [ ] Etiketli geri alma geçmişi; Devre ve PCB yığınlarının ayrılması (3.3).
- [ ] Ortak gezinme sözleşmesi, kısayol çakışma denetimi, kısayol etiketlerinin tek kaynaktan gelmesi.
- [ ] Render penceresinin ortak yerleşim sistemine taşınması: tahmini süre, iptal, kuyruk, görünür sınırlar.
- [ ] Erişilebilirlik: ray ve kartların düğmeye dönüşmesi, `AutomationProperties` adları, klavye denetiminin tıklanabilir öğeleri de kapsaması, `ACCESSIBILITY.md`'nin güncellenmesi; otomatik ölçeğin 1'in altına inmemesi.
- [ ] Bildirim geçmişi (durum çubuğuna bağımlı olmayan hata gösterimi); ana sayfa boş durumları.
- [ ] Rehberde kaldığı yerden devam, taşınabilir rehber kartı, elle adımların basit denetimi (K28, K29); modelleyicide başarısız/etkisiz özelliklerin işaretlenmesi (K33); açılış hatasında açılış ekranının kapanıp hata göstermesi (K34).
- [ ] Sabit açıklama metinlerinin kaldırılması ve açıklama kuralı (10. bölüm); Devre, PCB ve Kod sayfalarının sadeleşmesi (bölüm 11).
- [ ] Çok kartlı proje: bir şemadan birden çok kart, kartlar arası kablo demeti ve konnektörler (9. bölüm, 2. adım).
- [ ] Proje klasörü, robotun kendi belgesi, bir dünyada birden çok robot, eklemli parçanın dünyaya gitmesi, kopyalar yerine canlı bağlar, kullanıldığı yerler; sol ray yerine proje gezgini ve proje haritası (12. bölüm: L3–L6, L10, L11).
- [ ] Büyük sınıfların aşamalı bölünmesi (aşağıda). Bu iş, arayüzü yeniden yazmak yerine yapılmalı.

**Bitti ölçütü:** yeni bir kullanıcı "ilk robot" senaryosunu (devre → kod → dünya → çalıştır → arızayı bul) kılavuza bakmadan tamamlıyor. Bu, en az 5 kişiyle yapılacak küçük bir kullanılabilirlik testiyle ölçülmeli.

### Aşama 4: performans ve kalibrasyon

- [ ] **Hızlı / hassas çalışma modu.** Hassas modda çevrim doğruluğu korunur. Hızlı modda uygun olduğu bilinen alt sistemler daha ucuz modellerle çalışır. Kullanıcı ne kadar doğruluk karşılığında ne kadar hız kazandığını görür (H13).
- [ ] **Profiler.** Fizik, devre, firmware, kablo ve sensör sürelerinin ayrı ayrı gösterilmesi (`Shell/SolverCosts.cs`'nin geliştirilmesi ve API'ye açılması).
- [ ] UI iş parçacığından ERC, otomatik kayıt seri hâle getirmesi ve derlemenin alınması (K19); simge durumunda zamanlayıcıların duraklatılması.
- [ ] Her model için **geçerlilik sınırlarının** belgelenmesi. Örnekler: esnek levha (çok ince kâğıdın çırpınması doğrulanmadı), 1000:1'in üstündeki kütle oranları, yüksek cisim yığınları, iki eklem mesafesindeki parçaların çarpışmaması, headless ile masaüstü geometri farkları, headless kameranın basitleştirilmiş görüntüsü.
- [ ] Sayısal çözüm hassasiyetinin kullanıcıya gösterilmesi.
- [ ] Ölçümle karşılaştırma: motor ısınması, konnektör kopma kuvveti, hidrolik basınç dalgalanması, kâğıt aerodinamiği (rüzgâr tüneli ya da yayımlanmış deney verisi).

### Kod yapısı (her aşamaya yayılır)

Arayüzü baştan yazmak yerine, sorumlulukları test edilebilir parçalara ayırmak:

| Dosya | Satır | Önerilen ayrım |
| --- | --- | --- |
| `Pages/WorldPage.xaml.cs` (+56 parça, ~15 bin) | 2304 | Çalıştırma denetleyicisi (çalıştır/adım/durdur/kayıt, arıza toplama; K23 ve 3.2'yi tek yerde çözer); denetçi bölümleri bir liste olarak; geri almalı komut katmanı; geri alma servisi (K1); otomasyon ve ekran görüntüsü kancaları ayrı sınıfta; palet oluşturucular |
| `Pages/PcbPage.xaml.cs` | 2568 | Senkron (`BringUpToDate`…), arka plan işçisi (yol, DRC), yan panellerin ayrı denetimlere bölünmesi |
| `Pcb/BoardCanvas.Editing.cs` | 1940 | Bağlam menüsü, taşıma/sürükleme, tablo güdümlü kısayollar |
| `MainWindow.*` (12 parça) | 5142 | Komut kaydı (menü, palet, kısayol etiketleri tek kaynak); test ve ekran görüntüsü kancaları ayrı servis |
| `Pages/SchematicPage.xaml.cs` | 1918 | Denetçi, multimetre, Monte Carlo, ekran görüntüsü fikstürleri ayrı parçalar |
| Ortak | – | 16 elle kurulan çerçevesiz pencere için tek bir temalı iletişim kutusu tabanı (pencerelere başlık ve erişilebilir ad da kazandırır); 71 `BeginChange/CommitChange` için tek, istisnaya dayanıklı işlem yardımcısı (K24) |

---

## 6. Eklenmesi gereken regresyon testleri

Bu incelemedeki her doğrulanmış hata otomatik bir teste dönüşmeli:

1. PLC STOP: arıza zamanı {erken, orta, geç} × tarama {5, 10, 20 ms} × yük {hidrolik, pnömatik, DC motor}. Beklenen: bütün çıkışlar 0 V, aktüatör durur, bir `failure` olayı, `failed` listesinde PLC.
2. `--run`: arızalı dünyada sıfırdan farklı çıkış kodu; `--experiment`: PLC'si STOP'a düşen koşu başarısız sayılır.
3. Silindir: uç durdurucuda en çok %1 taşma (ölçüt belirlenecek); raporlanan konum strok içinde.
4. API ya hep ya hiç: geçersiz `observe`, `actions` ya da `dt` ile `sim.step` sonrası zaman ve durum değişmemiş.
5. API dayanıklılığı: dünya olmayan dosya, bozuk JSON, bozuk `world_json`, boş toplu istek, dev satır, HTTP isteği. Beklenen: sunucu yaşar, doğru hata kodu döner.
6. Sayısal: NaN, sonsuz ve aşırı değerler reddedilir.
7. Dünya geri alma: her `WorldDocument` alanı ve tasarımlar için ekle → geri al → yinele gidip-gelişi.
8. Yedek: aynı adlı iki proje birbirinin geçmişini görmez.
9. Belirlenimcilik (bugün geçiyor, korunmalı): toplu/tekil adımlama ve tekrar koşu bit bit aynı.
10. Platformlar arası: seçili şablonlar Windows ve Linux'ta aynı olay dizisini ve sınır içinde aynı büyüklükleri veriyor (buhar damlaması dahil).
11. ESP32 yalıtımı: süreç sunucusu yokken ya da başlatılamazken internet işaretli bir çizim uygulama içinde çalışmıyor.
12. Rehber: şablonu elle açarak ya da 1. adımı atlayarak rehber sonuna kadar ilerleyebiliyor.

---

## 7. Dış değerlendirme (ChatGPT) maddelerinin sonucu

| İddia | Sonuç | Not |
| --- | --- | --- |
| PLC STOP sonrası Q0 ~23,57 V, silindir ilerliyor, üç arıza zamanında | **Doğrulandı** | Aynı sayılar (23,57 V; STOP 0,08/0,24/0,44 s). Kök neden H1. |
| 200 mm'lik silindir 206,38 mm | **Doğrulandı** | Valf açık kalınca uç durdurucuya dayanıyor (H3). Normal çevrimde 201,03 mm. |
| Bazı PLC arızaları `sim.status.failed`'da görünmüyor | **Doğrulandı, daha geniş** | Hiçbir makine arızası görünmüyor; olay kanalında ve toplu koşuda da yok (H2). |
| Başarısız `sim.step` zamanı ilerletiyor | **Doğrulandı** | H4; aynı desen `actions`, `world.reset` ve `world.load`'da da var. |
| Uzak API'de belirteç zorunlu değil, dosya yetkileri | **Doğrulandı, daha geniş** | Ayrıca yerel HTTP POST ile çalıştırma ve rastgele dosya üzerine yazma (H7). |
| API bağlantı ve işlem sınırları yok | **Doğrulandı** | 300 MB satır → 1,68 GB bellek (H7). |
| Fiziksel kablo için pin koordinatları gerekiyor | **Doğrulandı** | Ayrıca sessizce atlanıyor (H11). |
| Esnek levha, buhar ve su sıcaklığı Headless'tan okunamıyor | **Doğrulandı** | H12. |
| Firmware açıkken hız 11,39× → 0,93× | **Doğrulandı (oran)** | Bizim makinede 9,49 → 1,22 (~7,8×). Hata değil, emülasyon maliyeti (H13). |
| Toplu ve tekil adımlama aynı sonucu veriyor | **Doğrulandı** | Dört dünyada bit bit aynı. |
| Arduino robotunun sıkışması motor hatası değil | **Katılıyoruz** | Örnek firmware geri manevra yapmıyor; örneğin kendisi geliştirilmeli. |
| Kâğıdın çırpınması doğrulanamadı | **Katılıyoruz** | Hata değil, model sınırı. Geçerlilik sınırı olarak belgelenmeli (Aşama 4). |
| Model kısıtları (kütle oranı, yığın, kubbe, plastik deformasyon, ısıl burkulma çizimi, headless geometri/kamera) | **Kabul** | Bir kısmı zaten "sonraki sürüme bırakılanlar"da (kubbe, burkulan kirişin yayı). Tamamı geçerlilik sınırları belgesine girmeli. |
| İzolasyon başarısızsa ESP32 kodunun ana süreçte çalışabilmesi | **Doğrulandı (kodda)** | Yalıtım kurulamazsa çizim uygulamanın içinde, AppContainer kurulamazsa tam yetkiyle çalışıyor; kullanıcıya sorulmuyor (K25). Linux'ta ESP32 hızlı modu olmadığı için çalıştırılarak denenmedi. |
| Sürekli yeni mühendislik alanı eklenmemeli | **Katılıyoruz** | Bu yol haritası yeni alan eklemiyor; var olanları güvenilir, görünür ve kullanılır yapıyor. |

---

## 8. Arayüzün yönü: öneri

Bu bölüm bir hata listesi değil, arayüzün nereye gitmesi gerektiğine dair bir görüş. Kod ve ekran görüntülerinden çıkan üç gözleme dayanıyor:

- **Düğme yükü:** Dünya sayfasının kodunda yaklaşık 130 düğme ve menü öğesi, denetçide nesne türüne göre açılan 31 bölüm, 7 palet sekmesi var.
- **"Bileşen ekle" yarım kalmış:** Unity'deki Add Component gibi aranabilir bir seçici zaten var (`Pages/WorldPage.Features.cs`). Ama yalnız bir menü olarak; denetçi hâlâ "bu nesne türüyse şu bölümü göster" mantığıyla kuruluyor ve düğme 31 bölümün altında kalıyor.
- **Üç 3B editör, iki farklı kural seti:** Montaj, Dünya'yla aynı editör; tek fark belgenin projeye ait olması. Parça sayfası ise Blender benzeri ayrı bir modelleyici. Gezinmesi, yön küpü, panel adları ("Library / Parts / Properties" ile "Palette / Scene / Inspector") ve kısayolları farklı.

### 8.1 Bileşen modeli: Unity'nin denetçisi, Unity'nin boş başlangıcı değil

Evet, yön Unity'nin nesne + bileşen modeli olmalı. Ama yalnız menüde değil, denetçinin kendisinde:

- **Her özellik bir bileşen kartı.** Katı cisim, eklem, motor sürüşü, kabuk, kanat, basınçlı kap, arıza senaryosu, sensör, PLC programı, davranış ve kablo fiziği aynı biçimde görünmeli. Her kartın başında aç/kapa anahtarı ve bir "⋯" menüsü (sıfırla, kopyala, başka nesneye yapıştır, kaldır, belgeyi aç) olmalı.
- **Denetçi yalnız nesnede olanı gösterir.** Bugünkü 31 bölüm yerine nesnenin taşıdığı 3–6 kart. "Bileşen ekle" denetçinin en üstünde sabit duruyor ve nesneye göre önerilerle açılıyor (servoya "kol yükü", "eklem sınırı"; kutuya "kabuk", "arıza").
- **Fizik varsayılan olarak açık kalmalı.** Unity'de Rigidbody eklenmeden hiçbir şey düşmez; bu yeni başlayan için tuzaktır. RobotWin'de kütüphaneden gelen her parça bugünkü gibi kütlesi, malzemesi ve çarpışma biçimiyle hazır gelmeli. Bileşenler fiziği **açmak** için değil, **inceltmek** için eklenmeli (özel kütle, sürtünme, esneklik, aerodinamik).
- **Veri modeli de bileşen olmalı.** Bugün özellikler nesnenin parametrelerine ve dünyanın ayrı listelerine (eşleşmeler, kaplinler, kabuklar…) dağılmış durumda. Bu yüzden geri alma her listeyi ayrıca hatırlamak zorunda kalıyor; K1'deki hata bunun sonucu. Nesne başına bir bileşen listesi hem denetçiyi hem geri almayı hem de API'nin gözlem yöntemlerini tek yapıya bağlar.

### 8.2 Düğmeler: araç kipleri, bağlam ve komut paleti

- Her sayfada **tek bir araç çubuğu**, en çok 8 araç: Seç, Taşı, Döndür, Bağla, Kablo, Ölç, Kes ya da sayfanın kendi kipleri.
- Seyrek işler **sağ tık menüsüne** ve **komut paletine** (Ctrl+K) gitmeli; düğme olarak durmamalı.
- Seçimin yanında küçük bir **bağlam çubuğu**: seçili nesneye o an uygulanabilecek 3–5 iş.
- **Çalışma alanı profilleri** (Elektronik, Mekanik, Robotik, Endüstri, Analiz…) zaten var; bunlar dağınıklığı azaltmanın ana aracı olmalı. Yeni kullanıcı için PLC, HMI, Modbus, OPC UA, radyo ve arazi gibi uzman panelleri gizleyen bir "Başlangıç" profili eklenmeli.

### 8.3 Parça, Montaj, Dünya: üç ayrı 3B editör yerine bir akış

Bugünkü yapı kafa karıştırıyor: Montaj ile Dünya aynı ekran, ama farklı adlarla ve farklı yerlerden açılıyor. Parça sayfası ise bütün bir robotu (şasi, tekerlek, kutu) tek belgede modellemeye izin veriyor ve montajla çakışıyor.

Önerilen ayrım:

| Aşama | Ne yapılır | Ne yapılmaz |
| --- | --- | --- |
| **Parça** | Tek parçanın biçimi (eskiz, özellik geçmişi, delikler, malzeme). Çok gövdeli parça olabilir, ama robotun kendisi değil. | Eklem, motor, kablo, fizik |
| **Robot** (bugünkü Montaj) | Projenin kartları, parçaları, eklemleri ve kabloları; robotun kendisi. Projeyle birlikte kaydedilir. | Ortam, arazi, engeller |
| **Test** (bugünkü Dünya) | Robotun **bağlı bir kopyası** ortama konur; ortam, engeller, senaryolar, ölçümler. Robotta yapılan değişiklik teste kendiliğinden yansır (Unity'deki prefab gibi). | Robotu yeniden kurmak |

Bunun sonuçları:

- **Montaj → Dünya geçişindeki "boş dünya" sorunu** ortadan kalkar: test sahnesi her zaman bir robot örneğiyle açılır.
- **Montaj ve Dünya tek editörde birleşir.** Üstte "Robot / Test sahnesi" anahtarı olur; palette yalnız o bağlama uyan sekmeler görünür (Robot'ta kartlar ve parçalar, Test'te ortam, arazi ve senaryolar).
- **Üç 3B görünüm tek bir kural setini paylaşır:**
    - aynı yön küpü ve gezinme tuşları;
    - aynı panel adları: "Kütüphane", "Sahne ağacı", "Özellikler";
    - aynı taşıma/döndürme aracı.
- **Analiz bir pencere değil, bir belge olur.** Render penceresinin yerine Fusion'daki "simülasyon çalışması" gibi, projeye kaydedilen ve yeniden koşulabilen bir "Çalışma" belgesi gelir: süre, doğruluk, parçalar, sonuçlar.

### 8.4 Sol ray: araç listesi değil, iş akışı

Bugünkü ray (Elektronik: Devre, PCB, Kod; Mekanik: Parça, Montaj; Test: Dünya) zaten bir sıra anlatıyor; eksik olan, aşamaların durumu. 3.6'daki proje durum şeridi bu raya taşınmalı: her aşamanın yanında küçük bir durum işareti (tamam / uyarı / eski / arıza) ve fareyle üstüne gelince tek satırlık açıklama. Kullanıcı nerede olduğunu ve sıradaki adımın ne olduğunu raydan okuyabilmeli.

### 8.5 Uygulama sırası

Bütün arayüzü baştan yazmak gerekmiyor. Önerilen sıra:

1. **Ortak denetçi kartı ve doğrulayan alan denetimi.** Her yeni ve değişen bölüm bunu kullanır.
2. **Dünya denetçisinin bileşen kartlarına geçmesi.** Önce veri modelinde bileşen listesi, sonra kartlar.
3. **Üç 3B editörün ortak gezinme, yön küpü ve panel adları.**
4. **Montaj ile Dünya'nın "Robot / Test sahnesi" olarak birleşmesi ve bağlı robot örneği.**
5. **Araç çubuklarının sadeleşmesi** ve "Başlangıç" çalışma alanı profili.
6. **Raydaki durum işaretleri; analizin "Çalışma" belgesine dönüşmesi.**

Her adımdan sonra 5 kişilik kısa bir kullanılabilirlik testi yapılmalı: "ilk robot" senaryosu ve "bir arızayı bul" senaryosu. Ölçülecekler: süre, takılınan yer, yanlış tıklama.

---

## 9. Devre, PCB ve Montaj: bağlantı modeli

### 9.1 Devre ile PCB neden ayrı?

Ayrı olmaları doğru; KiCad, Altium, Fusion Electronics ve EasyEDA da böyle çalışır. Şema **neyin neye bağlı olduğunu** söyler: mantık, değerler, simülasyon. PCB **bakırın nereden geçtiğini** söyler: konum, iz, katman, delik. İkisini tek ekranda birleştirmek ikisini de zorlaştırır.

Sorun ayrılıkta değil, ikisinin arasındaki köprünün eksik olmasında:

1. **Bir parçanın kartta mı, kart dışında mı olduğu söylenemiyor.** Ayak izi olan her parça karta geliyor. Motor ve pil iki lehim pedi, servo ve sensör modülleri pin başlığı olarak geliyor. Elektrik açısından doğru (kartın üstünde bu cihazların bağlantı noktası durur), ama "bu cihaz kartın dışında, kabloyla bağlı" bilgisi hiçbir yerde tutulmuyor.
2. **Bir proje yalnız bir kart taşıyabiliyor.** Ana kart ile sensör kartı olan bir robot için iki ayrı proje açılıyor; kartlar arası kablolar Montaj'da elle çekiliyor. İki şema birbirini bilmiyor: kartlar arasında ortak ERC, ortak ağ adı ya da konnektör denetimi yok.
3. **Montaj PCB'yi "her şey lehimli" diye okuyor** (K35). PCB'li bir robot Montaj'da tek kart nesnesine iniyor.

### 9.2 Bugün nasıl işliyor

1. **Devre:** şema çizilir ve simüle edilir.
2. **PCB:** şemadan kart üretilir. Şema değişince "Kartı güncelle" bildirimi çıkar (engelleyici değil, iyi).
3. **Montaj:** proje 3B'ye üç biçimde alınır.
    - *Ayrı parçalar* (PCB yoksa varsayılan): her parça ayrı 3B gövde olur, ağlar kabloya dönüşür; gezgin projelerde şasi ve tekerlekler kendiliğinden kurulur. Doğru çalışıyor.
    - *PCB ile* ve *Otomatik* (PCB varsa): karttaki her parça tek kart nesnesine gömülüyor (K35).
4. **Birden çok proje:** Montaj birden çok projeyi tutabiliyor; aralarındaki bağlantıyı kullanıcı elle kurar.

### 9.3 Önerilen model: tek şema, birden çok fiziksel yer

Her parçanın bir **"Nerede?"** özelliği olsun:

| Değer | PCB'de | Montaj'da |
| --- | --- | --- |
| **Kartta** (hangi kart) | Parçanın kendisi, ayak iziyle | Kart nesnesinin içinde |
| **Kart dışı, kabloyla** | Yalnız bağlantı noktası: konnektör ya da tel pedi, "M1 bağlantısı" adıyla | Ayrı 3B gövde; karttaki konnektörüne ağların kablosuyla bağlı |
| **Kartsız** (prototip) | Yok | Ayrı gövde, pinden pine kablo (bugünkü "ayrı parçalar") |

- **Varsayılanı parça türü belirler:** dirençler, entegreler ve regülatörler kartta; motorlar, servolar, piller, sensör ve ekran modülleri kart dışında. Kullanıcı tek tek ya da seçerek değiştirebilir (sağ tık → "Karta al / Kart dışına çıkar").
- **Şemada görünür olur:** her parçanın tanıtıcısının yanında kartını gösteren küçük bir renk işareti; isteğe bağlı olarak kart başına açık renkli bir zemin.
- **PCB kart dışı cihazı cihaz gibi değil, bağlantı noktası olarak gösterir.** Bugün kartta "M1" adıyla bir motor duruyormuş gibi görünüyor.
- **Montaj üç yerin hepsini doğru kurar:** kart nesnesi, ayrı cihaz gövdeleri ve konnektörlerden cihazlara kablolar. Gezgin projelerde şasi ve tekerlek kurulumu PCB'li projede de çalışır.
- **Çapraz seçim bütün görünümlerde.** Bugün Devre, PCB, Montaj ve Kod arasında parça kimliğiyle çalışıyor (`Shell/CrossProbe.cs`); test dünyasındaki kart kopyaları kaynağına bağlı olmadığı için orada çalışmıyor (L2). (Bu sayfanın önceki sürümü çapraz seçimin Montaj'ı kapsamadığını söylüyordu; yanlıştı, düzeltildi.) Devre'de R3 seçilince PCB'de ve Montaj'da da vurgulanmalı.

**Uygulama sırası:**

1. Parça başına "kartta / kart dışı" bilgisi, PCB eşitlemesinin ve Montaj'ın buna uyması (K35'i kapatır).
2. Çok kartlı proje: "Nerede?" birden çok kart adı alabilir; PCB sayfasında kart seçici olur; kartlar arasında geçen ağlar için iki uçta konnektörlü bir kablo demeti kendiliğinden önerilir; ERC kartlar arası ağların konnektörden geçtiğini denetler; Montaj her kartı ayrı nesne olarak demetle bağlar.
3. Prototipten karta geçiş: PCB'siz kurulmuş bir Montaj'a sonradan PCB eklenince kart dışı parçalar yerlerinde kalır, yalnız kartta olanlar kart nesnesine toplanır (eşitleme konumları zaten koruyor).

---

## 10. Sabit açıklama metinleri

Arayüzde sabit duran açıklama cümleleri çok (U18). Kaba bir sayım (kaynakta, desenle):

- 70 karakteri aşan 48 sabit metin;
- 60 karakteri aşan 119 açıklama paragrafı (`Hint`, `Note`, `Help` gibi yardımcılarla), bunların 66'sı Dünya sayfasında.

Ekran görüntülerinde de görülüyor:

- Montaj denetçisinin üçte birinden fazlasını 5 adımlık "Montaj nasıl kurulur" metni kaplıyor.
- Devre'de nesne seçili değilken Özellikler paneli bir açıklama cümlesi ve 12 satırlık bir kısayol listesiyle dolu.
- 3B görünümlerin, PCB tuvalinin ve Kod zaman çizelgesinin altında sürekli duran fare/tuş açıklama satırları var. PCB'ninkinde 15 kısayol yazıyor.
- Kod sayfasında Değişkenler ve Yazmaçlar panellerinin altında birer paragraf, durum çubuğunda bir cümle var.
- Sahne ağacının üstünde "sürükleyince şuna bağlanır, boşluğa bırakınca serbest kalır" paragrafı duruyor.

Sabit bir arayüz her açılışta kendini anlatmamalı. İlk kullanımda yardımcı olan cümle, ikinci günden sonra yalnız yer kaplar ve asıl denetimleri aşağı iter. Ama bilgi silinmemeli, yeri değişmeli. Önerilen kural:

1. **Sabit arayüzde yalnız kısa etiket, birim, değer ve durum bulunur.** Cümle bulunmaz.
2. **Açıklamanın dört yeri var:**
    - **"?" düğmesi.** Bölüm başlıklarında zaten var (`Shell/CardHelp.cs`); bütün açıklamalar onun açtığı karta taşınmalı.
    - **Boş durum.** Alan boşken ne yapılacağını söyler, dolunca kaybolur. Montaj'ın 5 adımlık metni buraya gitmeli.
    - **Bir kezlik ipucu.** İlk kullanımda bir kez görünür ve "Anladım" ile kapanır; ayarlarda "ipuçlarını yeniden göster" seçeneği olur.
    - **Araç ipucu ve kılavuz.**
3. **Tuş açıklama satırları** yalnız bir araç etkinken ve yalnız o aracın 2–3 tuşuyla görünmeli (örneğin kablo aracında "Esc: bitir"). Tam liste F1'de ve komut paletinde.
4. **Açıklama isteyen etiket yeniden tasarlanmalı.** "Kütle (g, 0 = otomatik)" yerine bir "Otomatik" anahtarı ve bir alan; "Delik pedi Ø (0 = kaplamasız)" yerine bir "Kaplamalı" anahtarı.
5. **Renk anlamları cümleyle değil işaretle anlatılmalı.** "Turuncu: son bakıştan beri değişti" yerine, değerin üstüne gelince çıkan bir ipucu ya da başlıkta küçük bir lejant işareti.
6. **"Başlangıç" çalışma alanı profili** ipuçlarını açık, diğer profiller kapalı başlatır.
7. **Bir metin denetimi eklenmeli.** Projede yerleşim, karşıtlık ve klavye denetimleri zaten var. Aynı biçimde bir metin denetimi, her sayfada sürekli görünen paragraf sayısını ölçüp bir bütçeyle karşılaştırmalı.

---

## 11. Sayfa sayfa öneriler: Devre, PCB, Kod

### 11.1 Devre

- **Özellikler paneli seçim yokken boş kalmalı ya da yalnız küçük bir "Proje" kartı göstermeli** (ad ve tolerans kipi). Kısayol listesi F1'e, tolerans açıklaması "?" kartına gitmeli.
- **Tek bir araç şeridi.** Bugün üstte 11, solda 13 etiketsiz simge var. Solda kip araçları (Seç, Tel, Etiket, Güç, Metin) kalmalı; döndür, aynala ve sil gibi işler yalnız seçim varken seçimin yanında çıkmalı.
- **Canlı gerilim etiketleri her pinde durmamalı.** Varsayılan olarak yalnız fareyle üstüne gelinen ya da prob konan ağlar gösterilmeli, "hepsini göster" isteğe bağlı olmalı.
- **Örnek devreler okunabilir olmalı.** LCD + OLED örneği 4 parça, 0 tel ve 25 ağla tamamen ağ etiketleriyle bağlı; yeni başlayan bağlantıyı okuyamaz. Kısa bağlantılar tel, güç ve veri yolları etiket olmalı.
- **Alt panelde 9 sekme var:** osiloskop, multimetre, arıza bulma, Monte Carlo, frekans yanıtı, kart pinleri, seri monitör, olaylar, ağlar. Üç gruba toplanmalı:
    - *Ölçüm:* osiloskop, multimetre, ağlar;
    - *Analiz:* Monte Carlo, frekans yanıtı, arıza bulma; Dünya'daki gibi kaydedilen bir "Çalışma" belgesi olarak;
    - *Çalışma:* seri monitör, olaylar, kart pinleri.
- **Ölçümün iki yolu birleşmeli.** Şemadaki ölçü aleti sembolleri (voltmetre, ampermetre, multimetre) ile Multimetre sekmesi aynı işi iki yoldan yapıyor. Tek bir prob aracı olmalı: bir ağa prob konunca osiloskop ve multimetre o ağı kendiliğinden gösterir.
- **Simülasyon zamanı** ("Duraklatıldı · t = 1,5 s") sağ üst köşeden çalıştırma düğmelerinin yanına alınmalı.
- **Arıza bulma, ERC ve Sorunlar paneli** üç ayrı yerde; tek bir "Sorunlar" listesinde birleşmeli (K32).
- **Değer alanları** SI yankısıyla doğrulanmalı (K10).
- **Parça paletinde** "bu projede kullanılanlar" ve "sık kullanılanlar" olmalı. Kütüphane sayfasındaki model durumu işaretleri (simülasyon modeli, ayak izi, 3B model, mekanik model) palette de görünmeli.

### 11.2 PCB

- **Yaklaşık 42 etiketsiz simge dört ayrı grupta:** iki üst araç çubuğu, tuvalin üstünde yüzen bir görünüm çubuğu ve sol şerit. Bunlar şöyle toplanmalı:
    - tek araç çubuğu: Seç, Yol, Dolgu, Via, Ölç, Metin ve katman seçici;
    - görünüm araçları (sığdır, yakınlaştır, ızgara) köşede küçük bir gruba;
    - içe/dışa aktarma Dosya menüsüne.
- **Kart biçimi hazır düğmeleri** (pah, daire, altıgen, kenar çentiği, L) Özellikler'de beş ayrı düğme olarak duruyor; tek bir "Kart biçimi" listesine dönüşmeli.
- **Alt satırdaki 15 kısayollu açıklama** ve "Seçim: bir parça, iz, via… tıklayın" cümlesi kaldırılmalı (10. bölüm).
- **DRC sayısı** sağ panelin sekmesinde ("DRC · 2") duruyor; araç çubuğunda tıklanabilir bir işaret olmalı ve Sorunlar'a bağlanmalı.
- **Kart dışı cihazlar** "M1 bağlantısı" gibi konnektör olarak görünmeli (9. bölüm).
- **PCB'nin 3B görünümü dördüncü bir 3B görünüm.** Parça, Montaj ve Dünya ile aynı gezinme ve yön küpünü kullanmalı (8.3).

### 11.3 Kod

- **Korunması gerekenler iyi işliyor:** derleme durumu ve saati sağ üstte, durulan satır, çağrı yığını, osiloskopla eşlenen zaman çizelgesi.
- **Sabit açıklamalar kaldırılmalı:** Değişkenler ve Yazmaçlar panellerinin altındaki paragraflar, zaman çizelgesinin kullanım satırı, durum çubuğundaki "birleşik görünüm" cümlesi.
- **İki çalıştırma grubu aynı görsel dili konuşmalı.** Simülasyonun oynat/durdur düğmeleri ile hata ayıklayıcının devam/adım düğmeleri farklı görünüyor. Hata ayıklayıcı yalnız program durduğunda öne çıkmalı.
- **Derleme** için İptal düğmesi (K20) ve "bu kartın kodu derlenmemiş" uyarısı (3.3) eklenmeli.

---

## 12. Bağlantılar: proje, robot ve dünya

Eksikler tek tek ekranlardan çok, belgelerin birbirine nasıl bağlandığında. Aşağıdakiler kodda doğrulandı.

### 12.1 Bugün neyin neye bağlı olduğu

| Nereden → nereye | Bugün | Bağın türü | Sorun |
| --- | --- | --- | --- |
| Devre projesi → Montaj | Montaj, projenin dosyasının içinde saklanıyor ve projeyi izliyor: devre, PCB ya da kod değişince güncelleniyor, konumlar korunuyor. Montaj'a başka projeler de eklenebiliyor. | canlı | Montaj yalnız sahibi olan projenin dosyasında duruyor. İkinci projeyi tek başına açan kişi bu montajı görmüyor. |
| Devre projesi → Dünya | Dünyaya "kart" olarak giriyor. Dünya projenin **kopyasını** saklıyor (`WorldDesign`: "dünya kendi kopyasını tutar"). Kaynak yol yazılıyor ama uygulamada hiç okunmuyor. | kopya | Proje değişince dünyadaki kart eskide kalıyor. Dünyada "Kartı düzenle" ile yapılan değişiklik projeye dönmüyor. Aynı kartın iki ayrı gerçeği oluşuyor. |
| Parça → Montaj | "Montaja gönder (her parça ayrı)"; yeniden gönderince yerinde güncelleniyor. | elle | Parça değişince Montaj bundan haberdar olmuyor. |
| Parça → Dünya | "Test dünyasına tek gövde olarak koy (engel, rampa …)". | kopya, tek gövde | Çok parçalı bir model dünyaya eklemleriyle gidemiyor. |
| Montaj → Dünya | **Yok.** Montaj açıkken Dünya aşamasına geçince son test dünyası ya da boş yeni bir dünya açılıyor (`MainWindow.NavigateStage`); robot gelmiyor. | yok | Robot ancak kendi Montaj'ının içinde "Denemek için ortam" ile denenebiliyor. İki robotu aynı dünyada denemek mümkün değil. |
| Devre → PCB | Bir proje bir kart; ayak izi olan her parça karta gidiyor. Şema değişince "Kartı güncelle" bildirimi çıkıyor. | canlı | Kart dışı bilgisi yok (K35); bir projede birden çok kart yok. |
| Kod → Kart | Kod, projenin içinde kartın tanıtıcısına bağlı. | canlı | Dünyadaki kart kopyası kendi kod kopyasını taşıyor (yukarıdaki kopya sorunu). |
| Çapraz seçim | Devre, PCB, Montaj ve Kod arasında, parça kimliğiyle. | canlı | Test dünyasındaki kart kopyalarına ulaşmıyor (kopya sorunu). |
| Sorunlar paneli | Devre, PCB, son kod derlemesi, montaj ve proje denetimi. | — | Dünya, PLC, HMI ve Parça hataları sayılmıyor (K32). |

### 12.2 Sol ray gerçekten bir akış mı?

Hayır. Ray altı aşamayı tek bir çizgiyle bağlıyor (Devre → PCB → Kod → Parça → Montaj → Dünya) ve aralarında akan noktalar çiziyor. Bu tek bir boru hattı izlenimi veriyor. Gerçek ilişkiler ise çoktan bire:

- PCB isteğe bağlı. Kod bir karta bağlı, bir aşama değil. Parça devreden bağımsız.
- Bir robot (Montaj) birden çok devreyi ve birden çok parçayı birleştirir.
- Bir dünya birden çok robotu, kartı ve parçayı birleştirmeli: iki robotun aynı pistte yarışması, bir robot kolunun konveyörle çalışması gibi.
- Bir parça robota girmeden doğrudan dünyaya gidebilmeli: engel, rampa ya da kendi eklemleri olan bir düzenek olarak.

Yapı bir çizgi değil, bir ağaç: **kaynaklar** (devreler, parçalar) → **birleşimler** (robotlar) → **sahneler** (dünyalar) → **sonuçlar** (çalışmalar).

### 12.3 Önerilen yapı

Unity'nin proje yapısına benzer: varlıklar (assets) → prefab → sahne.

| Katman | Belge | İçinde | Kullanıldığı yer |
| --- | --- | --- | --- |
| Kaynak | Devre projesi | Devre, bir ya da birden çok PCB, kod | Robot, Dünya |
| Kaynak | Parça | Biçim, malzeme, delikler | Robot, Dünya |
| Birleşim | Robot (bugünkü Montaj) | Devrelere ve parçalara bağlantılar, eklemler, kablolar | Dünya |
| Sahne | Dünya | Robot örnekleri, kart örnekleri, parçalar, ortam, senaryolar | Çalışma |
| Sonuç | Çalışma | Bir dünya, ayarlar ve sonuçlar (bugünkü Render penceresi ve deneyler) | — |

Kurallar:

1. **Kopya değil, bağlantı.** Dünyaya konan robot, kart ya da parça, kaynağına bağlı bir örnektir; kaynak değişince örnek güncellenir. Örnekte yalnız konum, başlangıç durumu ve isteğe bağlı küçük farklar (örneğin kodun başka bir sürümü) saklanır. Bağı koparmak bilinçli bir işlem olur.
2. **Robot kendi belgesidir.** Bugün Montaj bir projenin dosyasının içinde duruyor. Birden çok proje alabildiği için ya kendi dosyası olmalı ya da proje klasöründe ayrı bir belge.
3. **Bir dünya birden çok robot alır.**
4. **Parça doğrudan dünyaya gidebilir:** tek gövde olarak ya da eklemleriyle; robot olmak zorunda değil.
5. **Proje klasörü.** Bütün bu belgeler bir proje klasöründe durur; uygulama bu klasörü bir proje haritası olarak gösterir.
6. **Her bağın durumu görünür:** güncel, eskide kaldı ya da kırık.

### 12.4 Sol ray yerine: proje gezgini ve proje haritası

- **Proje gezgini.** Rayın üst kısmı sabit bir boru hattı yerine Devreler, Parçalar, Robotlar, Dünyalar ve Çalışmalar listesine dönüşür. Her belgenin yanında bir durum işareti ve kaç yerde kullanıldığı görünür.
- **Editörler kip olarak kalır.** Bir belge seçilince ilgili editör açılır (Devre/PCB/Kod, Parça, Robot, Dünya). Editörler yine rayda durabilir, ama aralarındaki çizgi ve akan noktalar kalkar.
- **Proje haritası (salt okunur).** Belgeleri ve aralarındaki bağları bir bakışta gösteren bir çizim: eskide kalan bağ turuncu, kırık bağ kırmızı. Düzenleme gezginde yapılır; harita bir düğüm editörü değil (13. bölüm).
- **Kullanıldığı yerler.** Bir devreyi değiştirmeden önce hangi robotların ve dünyaların etkileneceği görülür.

### 12.5 Eksik bağlantıların listesi

| # | Eksik | Öncelik |
| --- | --- | --- |
| L1 | Robot (Montaj) test dünyasına konamıyor. | P1 |
| L2 | Dünyadaki kart projenin kopyası; kaynak yol okunmuyor, değişiklikler iki yöne de akmıyor. | P1 |
| L3 | Bir dünya birden çok robot alamıyor. | P1 |
| L4 | Parça dünyaya yalnız tek gövde olarak gidiyor; eklemli bir düzenek gidemiyor. | P2 |
| L5 | Parça değişince Montaj ve dünya kendiliğinden haberdar olmuyor (elle yeniden gönderme). | P2 |
| L6 | Montaj sahibi projenin dosyasında; ikinci proje bu montajı göremiyor. | P2 |
| L7 | Kart dışı bilgisi yok (K35) ve bir proje yalnız bir kart taşıyor. | P1 |
| L8 | Çapraz seçim test dünyasındaki kart kopyalarına ulaşmıyor (Devre, PCB, Montaj ve Kod arasında çalışıyor). | P2 |
| L9 | Sorunlar paneli çalışma zamanını kapsamıyor (K32). | P2 |
| L10 | "Kullanıldığı yerler" bilgisi yok; bir devreyi değiştirmenin hangi robotu ve dünyayı etkilediği görünmüyor. | P2 |
| L11 | Sol ray tek bir boru hattı gibi görünüyor; gerçek ilişkiler çoktan bire. | P2 |

Bu maddelerin yol haritasındaki yeri: L1, L2 (kaynaktan güncelleme ve "eskide kaldı" işareti), L7 (kart dışı), L8 ve L9 0.9'da; robotun kendi belgesi, proje klasörü, çok robotlu dünya, eklemli parça, canlı bağlar, kullanıldığı yerler ve proje gezgini 0.11'de.

---

## 13. Düğüm tabanlı düzenleyiciler: Unity ve Blender'dan ne alınmalı

Unity'nin Shader Graph ve Visual Scripting'i ile Blender'ın Geometry Nodes ve Shader Nodes'u aynı fikre dayanıyor: veri bir düğümden ötekine akıyor, bağın kendisi ekranda bir nesne. Bu, işin kendisi bir veri akışı olduğunda işe yarar. Bir şeyin zaten kendi çizimi varsa (şema, 3B montaj), aynı bağları bir de düğümlerle çizmek ikinci bir düzenleme yeri açar ve 12. bölümdeki karışıklığı artırır.

**Ölçüt:** düğüm editörü ancak dört koşul birlikte varsa doğru: iş bir sinyal ya da veri akışı; onu düzenleyecek başka bir yer yok; grafikler küçük kalıyor (bir ağ, bir ölçüm); kullanıcı o alanda düğüm gösterimini zaten tanıyor.

> Bu bölümün ilk hâli dört düğüm grafiği öneriyordu: sistem grafiği, kontrol grafiği, proje haritası ve deney akışı. Yukarıdaki ölçüte göre yeniden bakıldı; ikisi kaldı, öbürleri aşağıda nedenleriyle geri çekildi.

**Düğüm editörü iki yerde doğru:**

1. **PLC'de fonksiyon blok diyagramı (FBD).** IEC 61131-3'ün grafik dili: Siemens TIA Portal'da ve CODESYS'te (FBD, CFC) endüstriyel otomasyoncuların her gün kullandığı gösterim. RobotWin'de bugün Yapısal Metin ve merdiven var, FBD yok. Bloklar yorumlayıcıda zaten var (TON, TOF, TP, CTU, CTD, CTUD, R_TRIG, F_TRIG, SR, RS, SEL, LIMIT); bir FBD ağı Yapısal Metne derlenir, yeni bir çalıştırıcı gerekmez. Çalışırken her bağda canlı değer (TRUE, 0,32 s), merdivenin izleme görünümündeki gibi.
2. **Ölçüm grafiği.** Kanallar (pin gerilimi, motor akımı, eklem açısı, sıcaklık, sensör okuması) → işlemler (süzgeç, birim, fark, integral, türev, RMS, FFT, eşik) → çıkışlar (osiloskop izi, CSV sütunu, deney ölçütü, kabul ölçütü). Bugün bu iş üç yere dağılmış ve sabit: osiloskobun matematik kanalları yalnız iki kanalı birleştiriyor (A−B, A×B, ∫A, dA/dt); deney ölçütü bir kanal ve bir indirgemeden ibaret (son, ortalama, en küçük, en büyük, rms, aralık; `ExperimentMetric`); kabul ölçütü yok (H10). Grafik bir dosya olarak kaydedilir; başsız deney ve AI aynı tanımı kullanır.

İkisi aynı düğüm denetimini kullanır.

**Nerede doğru değil:**

- **Sistem grafiği (geri çekildi).** Elektrik bağları şemada, mekanik bağlar Montaj'da ve dünyada zaten çiziliyor; ısı bağları elle kurulmuyor, temastan ve montajdan geliyor. Aynı bağları bir düğüm grafiğinde yeniden çizmek üçüncü bir düzenleme yeri açar; 100 parçalı bir robotta da okunmaz. Asıl soru "bu neye bağlı?" ve yeri seçilen nesnenin denetçisi: elektrik, mekanik ve ısı komşuları canlı değerleriyle bir **Bağlantılar** listesinde, satıra tıklayınca sahnede vurgulanır (teknik vurgu bugün kabloları ve eklemleri zaten gösteriyor).
- **Kontrol grafiği (geri çekildi).** Robotun davranışı gerçek yazılımda (kartın kodu) ya da PLC programında; RobotWin'i farklı kılan da gerçek yazılımın çalışması. Simulink benzeri ikinci bir denetleyici yolu bunu atlar. PLC'nin grafik dili FBD'dir (yukarıda); kartlar için kod.
- **Proje haritası ve deney akışı (geri çekildi).** Proje yapısı dosyalar ve başvurulardan oluşuyor: gezgin ağacı ve "kullanıldığı yerler" bunu bir düğüm grafiğinden daha açık gösterir (12.4). Deney koşusu sabit bir sıra (parametreler, koşu, istatistik, rapor) ve bir form yeter; içindeki tek akış ölçüm, o da ölçüm grafiğine gider.
- **Test senaryoları** (bölgeye girince arıza ver, şu olursa koşuyu başarısız say): olay mantığı düğümlerde çabuk spagettiye döner; oyun motorlarındaki görsel betiklerin bilinen sorunu bu. Olay → koşul → eylem satırlarından oluşan bir kural listesi daha okunur.
- **Parça modelleme:** doğru model özellik ağacı (Fusion, SolidWorks); bugünkü Parça sayfası da böyle.
- **Şema:** zaten bir bağlantı çizgesi; kendi kuralları ve standart sembolleri var.
- **Malzeme ve gölgelendirici:** RobotWin bir render aracı değil; malzeme özellikleri bir panelde kalmalı.

**Unity ve Blender'dan alınacaklar** (iki editör için):

- Türüne göre renkli soketler; yanlış türü kabul etmeyen bağlantılar (BOOL çıkışı TIME girişine, akım kanalı sıcaklık ölçütüne bağlanamaz).
- Arayarak ekleme (Blender'daki Shift+A).
- Gruplar ve alt grafikler (FBD'de kullanıcının kendi fonksiyon bloğu); çerçeveler; yeniden yönlendirme düğümü.
- Otomatik düzen ve mini harita.
- **RobotWin'e özgü olan:** simülasyon çalışırken her bağda canlı değer.

Maket: [Arayüz yönü, düğüm editörü](https://kinin-code-offical.github.io/robotwin-studio/yol-haritasi/arayuz/#dugum).

---

## 15. Arayüz öğeleri, fırçalar ve menüler

Uygulamada bugün:

- 126 onay kutusu var; yalnız 38'i anahtar ("Switch") biçiminde.
- 67 radyo düğmesi ve 173 açılır liste var; buna karşılık yalnız 11 kaydırıcı.
- 92 engelleyici iletişim kutusu ve 32 bağlam menüsü var.
- Fırça yalnız arazi düzenlemede var: yarıçap, güç, sertlik, düzleştirme, pürüz ve rampa.

Her öğe aşağıda tek tek ele alındı. Maddelerin aşamaları yol haritası sayfasında.

### 15.1 Modern arayüz öğeleri

| Öğe | Bugün | Öneri |
| --- | --- | --- |
| Anahtar ve onay kutusu | 126 onay kutusundan 38'i anahtar; seçim tutarsız. | **Tek kural:** hemen etki eden aç/kapa ayarı anahtar olur. Listeden seçim ve sonradan uygulanan seçenek (Render penceresindeki "yeniden hesapla"yla uygulananlar gibi) onay kutusu kalır. Çoklu seçimde farklı değerler varsa üç durumlu kutu kullanılır. Yani hepsini anahtara çevirmek değil, kuralı uygulamak. |
| Bölmeli düğme | 2–4 seçenek için radyo düğmesi ya da açılır liste. | Tek bakışta görülen bölmeli düğme (örneğin "Kartta / Kart dışı"). |
| Sayı alanı | Yazılan değer kabul edilir ya da sessizce geri alınır (K10–K14). | Etiketi sürükleyerek değiştirme (Blender ve Unity gibi); alana işlem yazma (25,4*2); birim ve SI öneki; kaydırıcıyla eşli alan. 0.9'daki doğrulayan alanın üstüne kurulur. |
| Onay penceresi | 92 engelleyici iletişim kutusu. | **Onay yerine geri alma:** silme gibi işler hemen yapılır ve bir bildirim "Geri al" sunar. Onay yalnız geri dönüşü olmayan işlerde (diskten silme) kalır. |
| Bildirim | Hatalar gizlenebilen durum çubuğunda (U5). | Kısa süreli bildirim ve bildirim geçmişi. |
| Bağlı örnek | Yok (12. bölüm). | Örnekte kaynaktan farklı olan değer kalın ve noktalı görünür; "kaynağa döndür" ile geri alınır (Unity prefab gibi). |
| Çoklu seçim | Denetçi tek nesne için. | Farklı değerler "—" gösterir; yazılan değer hepsine uygulanır. |
| Bölünmüş düğme | Her seçenek ayrı düğme. | Çalıştır ▾ (adım adım, kayıtla, hassas mod), Dışa aktar ▾. |
| Simge ve yazı | Araç çubuklarında yalnız simge. | Başlangıç profilinde simgenin yanında kısa yazı. |

### 15.2 Fırçalar

Arazi fırçası iyi bir başlangıç: yarıçap [ ] tuşlarıyla, güç, sertlik, düzleştirme, pürüz ve rampa. Önerilen, aynı fırça denetimini başka işlere de taşımak:

| Fırça | Ne yapar | Neden |
| --- | --- | --- |
| Ortak denetim | Yarıçap [ ] ile, güç Shift+tekerlek ile, düşüş eğrisinin önizlemesi, kayıtlı fırça ayarları, kalem basıncı. | Bütün fırçalar aynı elle kullanılsın. |
| Çizgi izleyen pist | Zemine istenen biçimde siyah bant çizer. | Bugün pist yalnız oval ve sekiz şablonlarından geliyor; çizgi izleyen robot RobotWin'in en sık örneklerinden. |
| Yüzey ve sürtünme | Zemine buz, kum, halı gibi bölgeler boyar. | Gezgin robotları farklı zeminlerde sınamak. |
| Saçma | Çok sayıda engeli, taşı ya da kutuyu rastgele boyut ve yönle serpiştirir. | LiDAR ve gezinme testleri. |
| Sıvı | Bir bölgeyi sıvıyla doldurur ya da bir kaynak tanımlar. | Bugün sıvı yalnız şablonlardan geliyor. |
| Isı | Yüzeylere başlangıç sıcaklığı ya da ısı kaynağı boyar. | Isıl testler. |
| Seçim | Boyayarak çok sayıda nesne, PCB öğesi ya da yüzey seçer. | Sahnede, PCB'de ve modelleyicide. |

### 15.3 Menüler: bağlam menüsü ve sol tık

| Öneri | Ayrıntı |
| --- | --- |
| Tek düzen | Bugün 32 bağlam menüsü her sayfada farklı sırada. Her yerde önce nesneye özgü işler, sonra ortak düzenleme (kopyala, yapıştır, sil), sonra "Diğer". Kısayollar tek kaynaktan gösterilir (U4). |
| Aranabilir menü | Menü açıkken yazınca öğeler süzülür (Blender'daki F3 gibi); uzun Oluştur ve Bileşen ekle menülerinde en çok işe yarar. |
| Özelleştirme | Sık kullanılanı en üste sabitlemek, kullanılmayanı gizlemek, sırayı değiştirmek; çalışma alanı profiliyle birlikte kaydedilir ve ayarlarla dışa aktarılır. |
| Boş alana sağ tık | Tuvalde ya da sahnede boş yere sağ tıklayınca o sayfaya uygun, aranabilir bir Ekle menüsü (Shift+A ile de). |
| Pasta menü | 3B görünümde bir tuş basılı tutulunca imlecin çevresinde açılan görünüm ve araç menüsü (Blender gibi). |
| Kartların ⋯ menüsü (sol tık) | Denetçideki her bileşen kartında aynı menü: sıfırla, değerleri kopyala, yapıştır, kaldır, yardım (8.1). |
| Seçim çubuğu (sol tık) | Sol tıkla seçince seçimin yanında en olası 3–5 iş; ayarlardan kapatılabilir. |

---

## 16. Donanım ve iş parçacıkları

### 16.1 Bugün

- **Tek simülasyon iş parçacığı, tek kilit.** Canlı simülasyonların hepsi tek bir simülasyon iş parçacığında ilerliyor ve arayüzle tek bir genel kilidi (`SimThread.Gate`) paylaşıyor. Arayüz bir girdiyi, zamanlayıcıyı ya da bağlamayı işlerken simülasyon bekliyor (`Simulation/SimThread.cs`).
- **Çok çekirdek yalnız birkaç yerde.** Sıvı çözücüsü (`WorkTeam`), seyrek doğrusal sistem, analiz koşuları ve kablo yolu bulma. Katı cisim fiziği, devre, firmware ve ısı tek çekirdekte. CoreSim'de 13 `Parallel.For` var.
- **SIMD yok.** Kodda hiç vektör komutu (`Vector<T>`, `Vector128/256`) kullanılmıyor.
- **GPU hesaplamada yok.** GPU yalnız çizimde. GPU çizici her karede WPF sahnesini okuyor (`SceneMirror`); bu iş arayüz iş parçacığında yapılıyor.
- **Deney koşuları sırayla yürüyor** (`Experiment.cs`).

### 16.2 Ölçüm (4 çekirdekli Linux, başsız `--run`)

| Dünya | RTF, 1 çekirdek | RTF, 4 çekirdek | Ortalama dolu çekirdek (4 çekirdekte) |
| --- | --- | --- | --- |
| Su bardağı (sıvı) | 0,14 | 0,22 | 3,7 |
| Esnek gövdeler | 0,16 | 0,21 | 2,3 |
| Araba | 2,14 | 3,91 | 1,2 |
| Fabrika hücresi | 1,28 | 2,23 | 1,3 |
| Servo kol | 0,62 | 1,50 | 1,3 |

- **Katı cisim, devre ve firmware ağırlıklı dünyalar fiilen tek çekirdekte.** 4 çekirdekteki hızlanmanın bir kısmı .NET'in arka plan işlerinden (çöp toplama, JIT) geliyor.
- **Sıvı çözücüsü dört çekirdeği dolduruyor ama duvar saatinde 1,73 kat hızlanıyor.** İşçiler iş beklerken dönerek bekliyor (`WorkTeam`: `SpinOnce(-1)`, `SpinWait`, `Yield`). Dizüstü bilgisayarda bu ısı ve pil demek; çizim ve arayüzle de yarışıyor.

### 16.3 Öneri: işleri mantıksal parçalara ayırmak

1. **Genel kilit kalksın.** Simülasyon her adımın sonunda durumun salt okunur bir kopyasını yayımlar; arayüz ve çizici onu okur. Komutlar (sürükle, değer değiştir, durdur) bir kuyrukla simülasyona gider. Böylece simülasyon hiç beklemez ve arayüz hiç takılmaz.
2. **Alt sistemler ayrı çekirdeklerde.** Her adımda devre, her mikrodenetleyici, fizik adaları ve ısı paralel çalışır ve sabit sırayla birleştirilir; belirlenimcilik korunur. Birden çok kartlı dünyalar en çok kazanır: her mikrodenetleyici kendi çekirdeğinde, belirli aralıklarla eşlenir.
3. **Deney koşuları paralel.** Koşular bağımsız; çekirdek sayısıyla neredeyse doğrusal hızlanır. En ucuz kazanç bu.
4. **Sıvı iş takımında karma bekleme.** Kısa süre dönüp sonra uyuyan bekleme, daha iyi iş bölüşümü ve parçacıkların hücre sırasına göre dizilmesi (önbellek yerelliği).
5. **SIMD.** Sıvı çekirdekleri, seyrek matris çarpımı, FEM ve esnek gövdeler .NET'in vektör desteğiyle hızlanabilir.
6. **GPU hesaplaması.** Sıvı ve buhar parçacıkları, 3B hava akışı, LiDAR ve derinlik ışınları; başsız sürüm için platformlar arası bir yol ya da CPU yedeği.
7. **Çizim kendi iş parçacığında**, WPF sahnesini kopyalamak yerine simülasyonun yayımladığı durumdan.
8. **Simülasyon motoru ayrı süreçte.** Masaüstü ve başsız aynı motoru kullanır: sonuç farkları (H11, H14) kalkar, bir çözücü çökmesi uygulamayı düşürmez.

1 ve 7, 0.11'deki arayüz işleriyle birlikte planlanmalı; ikisi de arayüz iş parçacığının yükünü alıyor.

---

## 17. Fizik testleri, ikinci tur

| Test | Sonuç | Değerlendirme |
| --- | --- | --- |
| Delip geçme: 1 cm'lik çelik bilye 100 m'den 2 mm ve 0,5 mm'lik çelik levhaya | Bilye hiçbir örnekte levhanın altına geçmedi, sekti. Çarpma hızı 34,7 m/s. | Sağlam. Hava direnciyle beklenen analitik çarpma hızı 34,6 m/s: sürükleme modeli de doğru. |
| 12 kutuluk yığın, 60 s | En büyük yatay kayma 0,09 mm; düşeydeki 5,7 mm'lik oturma başlangıçtaki boşluklarla aynı. | Sağlam. |
| Kütle oranı: 0,05 kg'lık çubuğa asılı kutu, iki menteşe | Kütleler eşitken zincir 3 s'de 0,02 mm uzadı; 1:1000'de (50 kg kutu) **8,6 mm** (%2,9). | Belgelerde bilinen sınır; şimdi sayısal karşılığı var. Çözüm yolu: zincirler için eklem uzayında çözüm (Featherstone) ya da kütle oranına göre ek yineleme. |
| API zamanı ile fizik zamanı | Serbest düşmede dört farklı adımlamada aynı sonuç (H17). Fizik 1 ms'lik tam adımlarla ilerliyor, artan süre bir sonraki çağrıya kalıyor: konum, API zamanının en çok 1 ms gerisinde olabilir. | Küçük; belgelenmeli ya da `sim.step` sonunda kalan süre de adımlanmalı. |

---

## 14. Dış değerlendirmenin 21 bölümlük listesi

ChatGPT, 21 bölümde 254 maddelik bir yol haritası önerdi. Liste olduğu gibi alınmadı: her madde eski yol haritasına, bu incelemeye, kılavuza ve koda karşı tek tek denetlendi; kanıtı (dosya ve satır, test adı ya da yol haritası satırı) yazıldı. Sonuç:

| Durum | Madde | Ne oldu |
| --- | --- | --- |
| Zaten var | 59 | Yol haritası sayfasında 0.8.0 altında tikli, kanıtıyla. Örnek: modal analiz, yorulma, birleşik zaman çizelgesi, komut paleti, kayıtlı panel yerleşimi, URDF içe aktarma, FMU, Gymnasium. |
| Kısmen var | 155 | "Kısmen var" olarak işaretli; eksik olan kısım maddede yazıyor. |
| Yok | 38 | Yapılacak olarak eklendi. |
| Yanlış varsayım | 2 | Alınmadı (aşağıda). |

65 madde bu incelemenin bir bulgusuyla aynı çıktı (örneğin PLC STOP H1, atomik API H4, ESP32 yalıtımı K25); yeni madde olarak eklenmedi, ilgili maddeye "dış liste" numarasıyla bağlandı. Kalan 187 madde aşamalarına yerleşti. Fizik, CFD, sıvı ve FEM derinleştirmeleri için yeni bir aşama açıldı: 0.12, "Fizik derinliği ve doğrulama". Performans maddeleri 0.13'e ("Performans ve donanım") gitti.

**Alınmayan iki madde:**

| No | Madde | Neden |
| --- | --- | --- |
| 13.6 | .NET 10 LTS geçişinin değerlendirilmesi | Proje zaten .NET 10 LTS'de (bütün projeler net10.0, C# 14); geçiş 0.8.0'dan önce bitti. |
| 14.15 | Render ile mühendislik analiz görünümünün ayrılması | RobotWin'de Render fotogerçekçi görüntü değil, tam fizikli analiz koşusu; canlı görünüm ayrı, 'Renk: yok' kipi var. Ad karışıklığı U12 ('Çalışma') |

**Bu karşılaştırmada düzelen iki iddia (bu sayfanın kendisinde):**

- H10, deney modunun çıkış kodu: ilk sürüm "0" diyordu; ölçüm bir boru üzerinden alınmıştı. Doğrusu 1 (başarısız koşu varken). Düzeltildi.
- L8, çapraz seçim: ilk sürüm Montaj'ı kapsamadığını söylüyordu. Devre, PCB, Montaj ve Kod arasında çalışıyor; eksik olan yalnız test dünyasındaki kart kopyaları. Düzeltildi.

Maddelerin tamamı, durumları ve kanıtları herkese açık [yol haritası sayfasında](https://kinin-code-offical.github.io/robotwin-studio/yol-haritasi/); orada "Dış liste" numarasıyla da aranabilir.
