# 0.15.10 incelemesi: tiklerin doğrulanması, gerilemeler ve yeni hatalar

Bu sayfa, [0.8.0 incelemesinden](INCELEME_0.8.0.md) üç hafta sonra 0.15.10 için yapılan ikinci bağımsız turun sonucudur (22 Aralık 2026). İki amacı var:

1. Yol haritasında "bitti" diye işaretlenen 0.8.0 bulgularının gerçekten kapandığını kendi deneylerimizle doğrulamak.
2. Aradaki 1415 commit'in getirdiği yeni hataları ve gerilemeleri bulmak.

Yöntem:

- `RobotWin.Headless`, `main`'in 0.15.10 sonrası commit'inden (7ab1170) Linux'ta (4 çekirdek) derlendi. 0.8.0'ın başsız deneyleri (H1–H17) aynen yeniden koşuldu.
- Karşılaştırma için 0.8.0 aynı makinede `v0.8.0` etiketinden derlendi. Performans iki sürüm sırayla, aynı dünya dosyalarıyla ölçüldü.
- API'nin 250 yönteminin her biri parametresiz, yanlış türde ve uç değerlerle çağrıldı: 7886 çağrı.
- 51 yerleşik örneğin her biri `--run 5` ile koşuldu.
- CI'ın gece koşularına bakıldı. 0.8.0'da Linux'ta kırık olan testler (OCCT köprüsü, buhar) burada da koşuldu.
- Studio yalnız Windows'ta çalıştığı için arayüz maddeleri çalıştırılarak denenmedi; Windows'taki Studio testleri CI'da yeşil.

İşaretler ve öncelikler 0.8.0 incelemesindekiyle aynı: **Doğrulandı** (başsız deneyle yeniden üretildi), **Kodda** (kök neden kaynakta gösterildi); **P0** emniyet ve güvenlik, **P1** yanlış sonuç ya da ciddi sorun, **P2** belirgin sorun, **P3** iyileştirme. Bu sayfa da kod içermez.

## Özet

- **0.8.0'ın P0 ve P1 başsız bulgularının hepsi kapalı** ve burada yeniden denendi (H1–H17, K26). API 7886 kötü çağrının hiçbirinde düşmedi.
- **Fizik sağlamlaştı.** 1:1000 kütle oranlı eklem zinciri 0.8.0'da 3 s'de 8,6 mm uzuyordu, şimdi hiç uzamıyor. 12 kutuluk yığın 60 s'de kaymıyor. Ertelenen buhar işleri yapılmış: oda neminden çiy, eğik yüzeyde akan film, kapalı kapta doyma.
- **İki yerleşik örnek her koşuda arızaya düşüyor:** SCARA hücresi ve üretim hattı (B1, B2). Biri 0.8.0'da temiz koşan dünyanın gerilemesi.
- **4 çekirdekte katı cisim ağırlıklı dünyalar 0.8.0'dan %27–46 yavaş** (aynı makine, sırayla ölçüldü; B3). 0.13 aşaması sitede "Bitti" görünüyor ama bitti ölçütü ("4 çekirdekte en az 2,5 kat") karşılanmıyor (B7).
- **API'de tek bir uzun ad sunucuyu saniyelerce, en kötü durumda dakikalarca kilitleyip GB'larca bellek ayırtabiliyor** (B4).

En önemli dört iş:

1. Yolda çarpışma denetiminin uyarı kipinde arıza yazmaması ve kavranan bloğu çarpışma saymaması; üretim hattının açılışta emniyete düşmemesi.
2. Her yerleşik örneğin CI'da arızasız koşması (B10): bu iki hatayı CI yakalamadı.
3. 4 çekirdekteki gerilemenin nedeninin bulunması; performans taban çizgisinin sürümden sürüme değil sabit bir referansa göre izlenmesi.
4. API'de girdi uzunluğu sınırı ve "bunu mu demek istediniz?" önerisinin kısa tutulması.

## 1. 0.8.0 bulgularının durumu

| # | 0.8.0'da | 0.15.10'da | Kanıt |
| --- | --- | --- | --- |
| H1 | PLC STOP'ta çıkışlar enerjili kalıyor | **Kapalı** | Arızadan bir adım (20 ms) sonra Q0 0,0003 V; silindir arızanın konumunda kalıyor (7,15 / 28,62 / 57,23 mm) |
| H2 | Makine arızası API'de ve çıkış kodunda görünmüyor | **Kapalı** | `failure` olayı, `status.failed`, `--run` çıkış kodu 5, deneyde başarısız koşu (çıkış kodu 1) |
| H3 | Silindir 206,38 / 200 mm | **Kapalı** | En büyük konum 200,00 mm |
| H4 | Hata dönen istek zamanı ilerletiyor | **Kapalı** | `world_modified: false`, zaman ilerlemiyor; geçersiz bir eylemin yanındaki geçerli eylem de uygulanmıyor |
| H5 | Tek istek sunucuyu çökertiyor | **Kapalı** | `/etc/passwd` çalışma alanı dışı diye reddediliyor; bozuk `world_json` hata dönüyor; sunucu ayakta |
| H6, H8, H17 | Şema ve sayı doğrulaması yok | **Kapalı**, birkaç boşluk B5'te | `dt` 1e-6…10 s, `steps` tamsayı; `"3"`, `true`, 2,5 reddediliyor |
| H7 | API güvenliği | **Kapalı** | `--allow-remote` ile de belirteç üretiliyor; HTTP POST okunmadan kapanıyor; dosyalar `--workdir` içinde, uzantılar zorunlu; 200 MB'lık satır bağlantıyı kapatıyor, bellek 130 MB (0.8.0'da 1,68 GB) |
| H9 | Boş toplu istek yanıtsız | **Kapalı** | -32600 "An empty batch"; bir toplu istekte en çok 256 istek |
| H10 | Deney tanımı doğrulanmıyor | **Kapalı** | Geçersiz tanım koşmadan çıkış kodu 2, kabul ölçütü sağlanmazsa 3, düşen koşu 1 |
| H11 | Başsızda kablolar sessizce fiziksiz | **Kapalı** | `status.cable_physics: off` ve yüklemede uyarı |
| H12 | Esnek gövde, buhar, sıcaklık okunamıyor | **Kapalı** | `machine.get` PLC'nin girişlerini, çıkışlarını ve taramasını veriyor; `flex.*`, `liquid.list`, `vapour.get` var |
| H13 | Firmware'in hız maliyeti | **Kısmen** | `sim.mode` var. Engelden kaçan robot, ısınmış bir süreçte: firmware açıkken `accurate` RTF 0,59, `fast` 1,30; firmware kapalıyken 63. Hızlı kip iki kat kazandırıyor, firmware hâlâ maliyetin neredeyse tamamı |
| H14 | Linux'ta testler kırık, CI yalnız Windows | **Kapalı** | 21 Aralık gece koşusu (7ab1170): Linux hızlı ve yavaş testler, Windows, gerçek ROS 2, Nav2, MoveIt, ESP-IDF yeşil. OCCT köprüsü ve 19 buhar testi burada da geçti (damlama dahil) |
| H15, H16 | Python testleri CI'da yok; adım sürerken hafif istekler bekliyor | **Kapalı** | Python testleri CI'da; uzun bir adım sürerken `ping` 1–5 ms, `sim.status` 2 ms |
| per-deney | Deney koşuları sırayla | **Kapalı** | 8 koşuluk deney 1 çekirdekte 5,4 s, 4 çekirdekte 2,1 s |
| K26 | Güncelleme paketinin imzası denetlenmiyor | **Kapalı** | v0.15.10'un `SHA256SUMS.txt.sig` imzası depodaki ve uygulamaya gömülü açık anahtarla doğrulandı (`openssl dgst -verify`: Verified OK) |

Fizik sınamaları (0.8.0 incelemesinin 17. bölümü):

| Deney | 0.8.0 | 0.15.10 |
| --- | --- | --- |
| 1 cm'lik bilye 100 m'den 2 ve 0,5 mm'lik levhaya (34,7 m/s) | Delip geçmedi | Delip geçmedi |
| 12 kutuluk yığın, 60 s | En çok 0,09 mm kayma | 0,00 mm |
| 0,05 kg'lık çubuğa asılı 50 kg kutu (1:1000), 3 s | 8,6 mm uzama | 0,00 mm |

Arayüz maddeleri (K, U, L) burada çalıştırılarak denenmedi. Kodda bir kısmına bakıldı: proje gezgini ve proje haritası (`ProjectExplorer`, `ProjectMapWindow`), PLC'de FBD ve deneyde ölçüm grafiği (`MeasureNode`, kabul ölçütü düğümü) var. Bu maddelerin çoğu aynı gün (2 Aralık) bitti olarak işaretlenmiş; Windows'ta kısa bir duman testi (her sayfa açılıyor, ana akışlar çalışıyor) önerilir.

## 2. Yeni bulgular

| # | Bulgu | Öncelik | Durum |
| --- | --- | --- | --- |
| B1 | SCARA hücresi örneği her koşuda arızaya düşüyor | P1 | Doğrulandı + Kodda |
| B2 | Üretim hattı örneği açılışta emniyet durmasına düşüyor | P1 | Doğrulandı |
| B3 | 4 çekirdekte katı cisim ağırlıklı dünyalar 0.8.0'dan yavaş | P1 | Doğrulandı |
| B4 | Uzun bir ad API'yi kilitleyip GB'larca bellek ayırtıyor | P2 | Doğrulandı + Kodda |
| B5 | Birkaç parametrede tür denetimi yok; uzun yol iç hata veriyor | P3 | Doğrulandı |
| B6 | Aynı arıza aynı yanıtta iki dilde | P3 | Doğrulandı |
| B7 | 0.13 "Bitti" görünüyor, bitti ölçütü karşılanmıyor | P2 | Doğrulandı |
| B8 | Sonuçlar çekirdek sayısına bağlı (bit düzeyinde) | P3 | Doğrulandı |
| B9 | Yol haritasındaki inceleme bağlantılarının bir kısmı yanlış yere gidiyordu | P3 | Bu dalda düzeltildi |
| B10 | Yerleşik örneklerin arızasız koştuğunu sınayan test yok | P2 | Doğrulandı |
| B11 | Yol haritasının "güncelleme" tarihi eskide kalıyor | P3 | Doğrulandı |

### B1. SCARA hücresi örneği her koşuda arızaya düşüyor (P1, Doğrulandı + Kodda)

`--run 5 --example scara-cell` çıkış kodu 5 ile bitiyor. Kol (`O1`) `failed` listesinde, her blokta bir arıza var: "Collision on the path: Tutucu ↔ Blok 1, 0.06 s into the move (2 mm overlap)", ardından Blok 2 ve 3 (1,49 / 4,32 / 7,07 s). 0.8.0'dan dışa aktarılmış aynı dünya 0.8.0'da arızasız, 0.15.10'da aynı arızalarla koşuyor. İki ayrı hata var:

- **Uyarı kipi arıza yazıyor.** Kolun "Yolda çarpışma denetimi" parametresinin varsayılanı `uyar`. Bu kipte de ileti arıza olarak gönderiliyor (`WorldPhysics.Machines.cs:472`, `MachineSay(..., true, EventCodes.PathCollision, ...)`). H2'den beri makine arızası koşuyu başarısız saydığı için, yalnız uyarması gereken denetim koşuyu düşürüyor. Uyarı kipinde ileti bir uyarı olmalı.
- **Kavranacak blok çarpışma sayılıyor.** Tutucunun almaya indiği bloğa yaklaşması 2–3 mm iç içe geçme olarak yakalanıyor. Kavrama hareketinin hedefi denetimin dışında tutulmalı (ya da kavrama payı kadar tolerans).

CI bunu yakalamadı (B10).

### B2. Üretim hattı örneği açılışta emniyet durmasına düşüyor (P1, Doğrulandı)

`--run 5 --example production-line` çıkış kodu 5: "The safety circuit opened: the arm made a controlled stop", t = 0,05 s. O anda ışık perdesi kesilmemiş (`blocked: 0`), bakım kapısı kapalı ("Guard door closed"), kimse acil durdurmaya basmamış. Örneğin açıklaması emniyetin yalnız acil durdurmaya basınca devreye girdiğini söylüyor. Büyük olasılıkla emniyet rölesi açılışta kapanmadan kol SAFE girişini düşük görüyor. Açılışta röle kapanana kadar kol beklemeli ya da bu ilk durma arıza sayılmamalı.

### B3. 4 çekirdekte katı cisim ağırlıklı dünyalar 0.8.0'dan yavaş (P1, Doğrulandı)

Aynı makinede, aynı dünya dosyalarıyla, `--run`, iki sürüm sırayla üçer kez (medyan RTF; büyük olan hızlı):

| Dünya | 0.8.0, 1 çekirdek | 0.15.10, 1 çekirdek | 0.8.0, 4 çekirdek | 0.15.10, 4 çekirdek | Değişim, 4 çekirdek |
| --- | --- | --- | --- | --- | --- |
| Araba | 1,41 | 1,46 | 4,72 | 2,56 | **−%46** |
| Fabrika hücresi | 1,24 | 0,98 | 2,98 | 1,71 | **−%43** |
| Servo kol | 0,45 | 0,46 | 1,04 | 0,76 | **−%27** |
| Esnek gövdeler | 0,09 | 0,23 | 0,13 | 0,36 | +%180 |
| Su bardağı | 0,04 | 0,03 | 0,13 | 0,10 | −%23 |

(1 çekirdek ve esnek gövdeler, su bardağı tek koşu.)

- Tek çekirdekte araba ve servo kol aynı hızda; gerileme çok çekirdekte. 0.15.10 daha çok çekirdek kullanıyor (4 çekirdekte ortalama dolu çekirdek araba 1,3 → 1,8, servo kol 1,1 → 1,6) ama daha yavaş koşuyor. Paralelleştirmenin (yan yana adım, kendi çekirdeğindeki kablolar, her çekirdekte ısı görüş açıları) eşgüdüm maliyeti küçük dünyalarda kazancını aşıyor gibi.
- `sim.profile`'a göre sürenin %76–79'u katı cisimlerde.
- Esnek gövdeler 2,5–2,8 kat hızlanmış; su bardağı %23–25 yavaş.
- Performans taban çizgisi (`tools/perf/baseline.json`) 2 Aralık'ta yeniden ölçülürken simülasyon saniyesinin maliyeti yükselmiş: araba 71,8 → 117,5 ms, fabrika 240 → 320 ms, SCARA 76 → 158 ms. Taban çizgisi o günden beri değişmedi. Gerileme denetimi sürümün kendi taban çizgisine göre çalıştığı için bu kayma uyarı vermedi. Sabit bir referansa (örneğin 0.8.0'ın aynı makinede ölçülen hızı) karşı da izlenmeli.

### B4. Uzun bir ad API'yi kilitleyip GB'larca bellek ayırtıyor (P2, Doğrulandı + Kodda)

Bulunamayan bir ad için "bunu mu demek istediniz?" önerisi (`Automation/Json.cs:113`, `Closest`), gelen adı bilinen her adla tam bir düzenleme uzaklığı matrisiyle karşılaştırıyor. Matris girdi uzunluğu × ad uzunluğu kadar; girdi uzunluğunun sınırı yalnız satır sınırı (32 milyon karakter).

| İstek | Süre | Bellek (tepe) |
| --- | --- | --- |
| `object.get_pose`, 1 milyon karakterlik `id` | 1,4 s | 414 MB |
| `object.get_pose`, 4 milyon karakterlik `id` | 5,2 s | 1,3 GB |
| `validation.list`, 400 bin karakterlik `id` | 24,5 s | – |

İstekler sırayla yürüdüğü için bu süre boyunca öteki bütün istemciler bekliyor. 32 milyon karakterde bellek onlarca GB'a, süre dakikalara çıkar. Belirteç gerektiği için dışarıdan bir saldırı değil, ama yanlışlıkla ad yerine bir dosyanın içeriğini gönderen bir betik sunucuyu düşürebilir. Uzunlukları eşikten çok farklı adlar karşılaştırılmamalı, adlar makul bir uzunlukta (örneğin 256 karakter) kesilmeli. Hata iletisi gelen değeri de olduğu gibi geri yazıyor (4 MB'lık yanıt); geri yazılan değer kısaltılmalı.

### B5. Birkaç parametrede tür denetimi yok; uzun yol iç hata veriyor (P3, Doğrulandı)

7886 çağrının 4138'i doğru bir parametre hatası, yalnız 3'ü iç hata (-32603) döndü; hiçbir çağrı sunucuyu düşürmedi. Kalan boşluklar:

- Yanlış türü sessizce kabul eden parametreler: `render.frame` (`labels`, `sensor_mm`, `layer_objects`, `shadow_alpha`), `render.record` (`quality`), `sensor.read` (`truth`), `analysis.run` (`reference`, `stress`, `thermal`), `assembly.bolt` (`part_material`), `analysis.trust` (`results`).
- `events.subscribe` olmayan olay kodlarını ve türlerini (`"zz"`) uyarmadan kabul ediyor; `events.codes`'a göre denetlenmeli.
- Çok uzun bir yol `dataset.generate`, `sim.checkpoint` ve `world.save`'de `PathTooLongException` ile iç hata veriyor; parametre hatası olmalı.
- Tanınmayan bir parametre çoğu yöntemde `warnings` ile söyleniyor. Sonucu dizi olan yöntemlerde (`object.list` gibi) uyarının yeri olmadığı için sessizce yok sayılıyor.

### B6. Aynı arıza aynı yanıtta iki dilde (P3, Doğrulandı)

`sim.status`'un `faults[].message`'ı Türkçe ("Yolda çarpışma: …", "PLC STOP: 23. satırda sıfıra bölme."), aynı arızanın olayı İngilizce ("Collision on the path: …"). PLC'nin derleme ve çalışma hataları olaylarda da Türkçe. Deney tanımının doğrulama hatası da yalnız Türkçe ayrıntı veriyor. API'nin kalıcı dili İngilizce olmalı (0.8.0'daki H9); Türkçe metin ayrı bir alanda verilebilir.

### B7. 0.13 "Bitti" görünüyor, bitti ölçütü karşılanmıyor (P2, Doğrulandı)

0.13'ün bitti ölçütü: "Katı cisim, devre ve firmware ağırlıklı dünyalar 4 çekirdekte en az 2,5 kat hızlanıyor." Ölçülen (0.15.10, 1 → 4 çekirdek): araba 1,8 kat, fabrika hücresi 1,7 kat, servo kol 1,7 kat. Bu ölçütü taşıyan madde (`per-alt`, alt sistemler ayrı çekirdeklerde) 0.16'ya "kısmen" olarak taşınmış; 0.13'ün bütün maddeleri bittiği için aşama "Bitti" görünüyor.

Bir aşama ancak bitti ölçütü sınandığında bitti sayılmalı. Ölçütü taşıyan madde başka aşamaya geçince ölçüt de onunla gitmeli ya da yeniden yazılmalı. Sayfa, ölçütü sağlanmamış ama maddeleri bitmiş bir aşamayı ayrı göstermeli.

### B8. Sonuçlar çekirdek sayısına bağlı (P3, Doğrulandı)

Aynı tohumla, aynı istemciyle, `taskset` ile 1 ve 4 çekirdekte 5 s: araba ve servo kol bit bit aynı, fabrika hücresinde vantuzun konumu 1,5·10⁻¹⁰ m farklı (30 s'de 5·10⁻⁹ m). İki 4 çekirdekli koşu birbiriyle aynı. Yani tekrarlanabilirlik aynı çekirdek sayısında sağlanıyor, makineler arasında değil. Bu dünyada fark büyümüyor, ama kaotik bir düzenekte büyüyebilir. Altın izler hem tek işçiyle hem çok işçiyle koşulmalı; farkın kaynağı (paralel bir toplamın sırası) bulunmalı.

### B9. Yol haritasındaki inceleme bağlantıları (P3, bu dalda düzeltildi)

Sitedeki "İncelemede …" bağlantıları incelemede ilk eşleşen metne gidiyor. Yaklaşık 18 maddenin bağlantısı yanlış yere ya da hiçbir yere gitmiyordu:

- U1, U2, U3, U5, U8, U9, U13, U16, U18 ve D1 incelemenin metninde hiç geçmiyordu.
- "16" bir tablodaki "16 elle kurulan pencere"ye, "11" bir "11 new" yazısına gidiyordu.
- Bir maddenin kaynağı serbest metindi ("test oturumu …") ama bağlantı gibi gösteriliyordu.

Düzeltme: kimlikler incelemedeki maddelerin yanına yazıldı. Yalnız sayı olan bir kaynak başlığını arıyor ("16" → "16."). İnceleme kimliği olmayan bir kaynak bağlantısız metin olarak gösteriliyor.

### B10. Yerleşik örneklerin arızasız koştuğunu sınayan test yok (P2, Doğrulandı)

Gece CI'ı yeşil ama B1 ve B2'deki örnekler her koşuda arızaya düşüyor. Her yerleşik örneğin birkaç saniye başsız koşup arıza olayı vermediğini sınayan bir test eklenmeli. Kızaran tel gibi arızayı göstermek için yapılmış örnekler beklenen arızalarını bildirmeli; test bunları ayırsın. 51 örneğin hepsi bu makinede toplam birkaç dakikada koştu.

### B11. Yol haritasının "güncelleme" tarihi eskide kalıyor (P3, Doğrulandı)

Sayfa "Güncelleme 14.12.2026" diyor; liste 20 Aralık'ta değişti (`yol_haritasi.yml`'e 750 commit). Tarih elle yazılıyor ve unutuluyor. Listenin son commit'inin tarihinden alınmalı ya da sitenin derlemesi bunu denetlemeli.

## 3. Yerleşik örnekler

51 örneğin her biri `--run 5 --example <ad>` ile koşuldu (ESP32, Pico ve STM32 çizimleri g++-multilib ile derlendi). 48'i çıkış kodu 0 ile bitti. Üçü arızayla bitti:

- SCARA hücresi ve üretim hattı: hata (B1, B2).
- Kızaran tel: ince kablonun 4,88 A'de erimesi örneğin kendisi, yani beklenen arıza. Başsız bir istemci bunu bozuk bir örnekten ayıramıyor; örnek beklenen arızasını bildirebilmeli (B10).

## 4. Önerilen sıradaki işler

Yol haritasında 0.15'e (acil: B1, B2, B10) ve 0.16'ya (B3–B8, B11) eklendi; her madde bu sayfaya bağlanır.

1. B1 ve B2: iki örneğin düzeltilmesi ve B10'daki testle korunması.
2. B3: 4 çekirdekteki gerilemenin profille bulunması (katı cisim adımı, yan yana adımın eşgüdümü, ısı görüş açıları). Sabit referansa karşı performans izlemesi.
3. B7: aşama durumu bitti ölçütüne bağlansın.
4. B4, B5, B6: API'nin girdi uzunluğu, tür denetimi ve dil düzeni.
5. B8: çekirdek sayısından bağımsız sonuç ya da en azından altın izlerin tek ve çok işçiyle sınanması.
