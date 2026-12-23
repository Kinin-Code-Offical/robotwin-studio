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
- Studio yalnız Windows'ta çalıştığı için arayüz maddeleri çalıştırılarak denenmedi. Arayüz bölümleri (B12–B25) kaynağın 0.8.0 ile karşılaştırılmasına ve depodaki ekran görüntülerine dayanıyor; görüntülerin tarihi her bulguda yazılı.

İşaretler ve öncelikler 0.8.0 incelemesindekiyle aynı: **Doğrulandı** (başsız deneyle yeniden üretildi), **Kodda** (kök neden kaynakta gösterildi), **Görüntüde** (kılavuzun 22 Aralık ekran görüntülerinde görüldü); **P0** emniyet ve güvenlik, **P1** yanlış sonuç ya da ciddi sorun, **P2** belirgin sorun, **P3** iyileştirme. Bu sayfa da kod içermez.

## Özet

- **0.8.0'ın P0 ve P1 başsız bulgularının hepsi kapalı** ve burada yeniden denendi (H1–H17, K26). API 7886 kötü çağrının hiçbirinde düşmedi.
- **Fizik sağlamlaştı.** 1:1000 kütle oranlı eklem zinciri 0.8.0'da 3 s'de 8,6 mm uzuyordu, şimdi hiç uzamıyor. 12 kutuluk yığın 60 s'de kaymıyor. Ertelenen buhar işleri yapılmış: oda neminden çiy, eğik yüzeyde akan film, kapalı kapta doyma.
- **İki yerleşik örnek her koşuda arızaya düşüyordu:** SCARA hücresi ve üretim hattı (B1, B2). 22 Aralık'ta düzeltildi; `main` c4e2366c'de ikisi de arızasız koşuyor.
- **4 çekirdekte araba dünyası 0.8.0'dan %23, fabrika hücresi %45 yavaş** (aynı makine, sırayla ölçüldü; B3). Kayıp iki basamakta gelmiş: 0.11'de eklem zincirlerinin doğru çözülmesi, 0.12'de tek bir commit'e bağlanamayan küçük eklemeler. 22 Aralık'taki ilk düzeltmeden sonra da yaklaşık üçte bir duruyor. 0.13 aşaması sitede "Bitti" görünüyor ama bitti ölçütü ("4 çekirdekte en az 2,5 kat") karşılanmıyor (B7).
- **Ana sayfalar sadeleşti:** araç çubukları 22 Aralık'ta 4. bölümdeki öneriye göre azaltıldı, koyu temadaki biçimsiz onay kutuları ve kayıt düğmesi düzeltildi (B12, B13). Zayıf kalan yan ayrı pencerelerdi: ikisi yapılan işi sormadan atabiliyor, 14'ü küçük ekrana göre ayarlanmıyordu; 22 Aralık'ta düzeltildi (B20–B25).
- **API'de tek bir uzun ad sunucuyu kilitleyip GB'larca bellek ayırtabiliyordu** (B4). Düzeltildi: 100 bin karakterlik ad artık 0,04 s'de yanıtlanıyor.
- **23 Aralık'ta B26–B39 `main` ed4246f4 üzerinde yeniden ölçüldü:** düzeltmeler tutuyor, 51 yerleşik örneğin 50'si arızasız koşuyor (kalan biri, konusu gereği teli eriten örnek). Aynı turda altı yeni bulgu çıktı (B40–B45). Üçü sessizce yanlış sonuç veriyor: kopyalanan parça davranışını, dünyaya konan montaj kendi malzemesini kaybediyor; tam dik duran parça döndürülünce yanlış yöne bakıyor.
- **Dördüncü turda altı bulgu daha var (B46–B51).** İkisi ağır: parçaya pah kırılınca kayıtlı dayanım analizi başka yüzeyleri tutup yüklüyor ve 32,4 MPa yerine 0,39 MPa gösteriyor; çizilmiş bir PCB'de parçaları yeniden numaralandırmak kısa devre bırakıyor.
- **Beşinci tur arayüzün bugünkü ekran görüntülerinden yapıldı (B52–B56).** En somutu PCB'nin otomatik rotası: dört kez deniyor ama en iyi denemeyi değil sonuncuyu saklıyor, 36–72 parçalı kartta 8–37 s sürüyor ve durdurulamıyor.
- **Altıncı turda programın "üretime hazır" dediği kartların gerçekten hazır olup olmadığına bakıldı (B57–B60).** Kendi çizdiğiniz ayak izi projeyle birlikte gitmiyor: proje başka bilgisayarda açılınca parça karttan siliniyor ve bütün denetimler yeşil kalıyor.
- **Yedinci turda kod dosyalarına, görünürlüğe ve klavyeye bakıldı (B61–B64).** En önemlisi: Kod sayfası diskteki dosyayı yazdıkça eziyor; dosya o sırada başka bir düzenleyicide değiştiyse o değişiklik sessizce kayboluyor.
- **Sekizinci turda `main`'in yeni düzeltmeleri aynı deneylerle denetlendi, sonra parça araması ve PCB'nin bağlantı hesabı sınandı (B65, B66).** Akşam gelen 20 commit B40–B43, B46, B47, B52, B57, B58 ve B61–B63'ü kapattı. Yeni ve en ağır olanı: elle çizilen kartta kopuk kalan bir hat "hepsi bağlı" görünebiliyor.

Kalan en önemli üç iş:

1. PCB'de kopuk hattın bağlı sayılması (B65). Sessizce yanlış sonuç veren ya da iş kaybettiren öteki bulgular kapandı.
2. Arkasında sekiz ve daha çok parça çeken araç yerinde patinaj yapıyor (B44).
3. Arabada 4 çekirdekteki hız kaybı (B3; fabrika hücresinde kapandı).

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
| B1 | SCARA hücresi örneği her koşuda arızaya düşüyor | P1 | Doğrulandı + Kodda; **düzeltildi** |
| B2 | Üretim hattı örneği açılışta emniyet durmasına düşüyor | P1 | Doğrulandı; **düzeltildi** |
| B3 | 4 çekirdekte katı cisim ağırlıklı dünyalar 0.8.0'dan yavaş | P1 | Doğrulandı; nedeni bulundu, bir kısmı geri alındı |
| B4 | Uzun bir ad API'yi kilitleyip GB'larca bellek ayırtıyor | P2 | Doğrulandı + Kodda; **düzeltildi** |
| B5 | Birkaç parametrede tür denetimi yok; uzun yol iç hata veriyor | P3 | Doğrulandı; **düzeltildi** |
| B6 | Aynı arıza aynı yanıtta iki dilde | P3 | Doğrulandı; **düzeltildi** |
| B7 | 0.13 "Bitti" görünüyor, bitti ölçütü karşılanmıyor | P2 | Doğrulandı; **düzeltildi** |
| B8 | Sonuçlar çekirdek sayısına bağlı (bit düzeyinde) | P3 | Doğrulandı; **düzeltildi** |
| B9 | Yol haritasındaki inceleme bağlantılarının bir kısmı yanlış yere gidiyordu | P3 | Bu dalda düzeltildi |
| B10 | Yerleşik örneklerin arızasız koştuğunu sınayan test yok | P2 | Doğrulandı; **düzeltildi** |
| B11 | Yol haritasının "güncelleme" tarihi eskide kalıyor | P3 | Doğrulandı; **düzeltildi** |
| B12–B18 | Arayüzün durumu, ana sayfalar (aşağıda) | P2–P3 | **düzeltildi** |
| B20–B25 | Ayrı pencereler ve kısayollar (aşağıda) | P2–P3 | Kodda; **düzeltildi** |
| B26–B31 | İş büyüdükçe aşırı yavaşlayan yerler (aşağıda) | P1–P3 | Doğrulandı; **düzeltildi** |
| B32 | Kopyalanan kutunun kapağı asıl kutuya vidalanıyor | P1 | Doğrulandı; **düzeltildi** |
| B33 | Kazılan toprağın miktarı ızgaraya bağlı, topaklar aynı noktada doğuyor | P1 | Doğrulandı; **düzeltildi** |
| B34–B39 | Büyüme taramasının ikinci turu (aşağıda) | P1–P3 | Doğrulandı; **düzeltildi** |
| B40 | Davranış ve kendine özgü hava ayarı parçayı izlemiyor (kopya, kes, sil, ad değiştir) | P1 | Doğrulandı; **düzeltildi** |
| B41 | Dünyaya konan montaj malzemesini, davranışını, yükünü ve sensörünü kaybediyor | P1 | Doğrulandı; **düzeltildi** |
| B42 | Tam dik duran parça döndürülünce yanlış yöne bakıyor | P1 | Doğrulandı; **düzeltildi** |
| B43 | Proje malzemesinin yoğunluğu titreşim ve ısı hesabına girmiyor; malzeme tablosu açık dünyalar arasında ortak | P2 | Doğrulandı + Kodda; **düzeltildi** |
| B44 | Otuz ikiden çok temasla yük çeken araç yerinde patinaj yapıyor | P2 | Doğrulandı + Kodda |
| B45 | STEP yazma, katı işlemleri ve kalan küçük işler | P3 | Doğrulandı |
| B46 | Parça değişince dayanım analizi başka yüzeyleri tutuyor ve yüklüyor | P1 | Doğrulandı; **düzeltildi** |
| B47 | Yeniden numaralandırmak çizilmiş PCB'de kısa devre bırakıyor | P1 | Doğrulandı; **düzeltildi** |
| B48 | Projenin ikinci kartı Montaj'a, dünyaya ve API'ye çıkmıyor | P2 | Doğrulandı + Kodda |
| B49 | Parçanın boyu değişince delik ve pah eski yerinde kalıyor | P2 | Doğrulandı |
| B50 | Küçük düzenleyicilerde sağ tık menüsü ve kopyala yapıştır yok | P2 | Kodda |
| B51 | Ad değişince ve silince kopan öteki bağlar | P3 | Doğrulandı + Kodda |
| B52 | Otomatik rota en iyi denemeyi değil sonuncuyu saklıyor, durdurulamıyor | P2 | Doğrulandı; **düzeltildi** |
| B53 | Boş panel dolu panel kadar yer kaplıyor | P2 | Görüntüde + Kodda |
| B54 | Devre şablonlarının kapağından hangi devre olduğu anlaşılmıyor | P2 | Görüntüde + Kodda |
| B55 | Aynı şeyin birkaç adı ve birkaç biçimi var | P3 | Görüntüde + Kodda |
| B56 | Arayüzde kalan küçük işler | P3 | Görüntüde + Kodda |
| B57 | Kendi ayak izi projeyle gitmiyor, parça karttan sessizce siliniyor | P1 | Doğrulandı + Kodda; **düzeltildi** |
| B58 | "Üretime hazır" denetiminin kaçırdıkları | P2 | Doğrulandı + Kodda; **düzeltildi** |
| B59 | İngilizce arayüzde Türkçe devre olayları | P2 | Görüntüde + Doğrulandı |
| B60 | Pencerelerde düğme sırası ve küçük tutarsızlıklar | P3 | Görüntüde + Kodda |
| B61 | Kod sayfası diskteki dosyayı sormadan eziyor | P1 | Kodda; **düzeltildi** |
| B62 | Metin kutuları ve seçili satır zor seçiliyor | P2 | Doğrulandı + Kodda; **düzeltildi** |
| B63 | 35 yer yalnız fareyle çalışıyor, tema seçimi de öyle | P2 | Kodda; **düzeltildi** |
| B64 | Dosya hataları İngilizce ve ne yapılacağını söylemiyor | P3 | Doğrulandı + Kodda |
| B65 | Kopuk hat bağlı, bağlı via kopuk sayılıyor | P1 | Doğrulandı + Kodda |
| B66 | Parça araması isteneni bulmuyor | P2 | Doğrulandı + Kodda |

### B1. SCARA hücresi örneği her koşuda arızaya düşüyor (P1, Doğrulandı + Kodda)

`--run 5 --example scara-cell` çıkış kodu 5 ile bitiyor. Kol (`O1`) `failed` listesinde, her blokta bir arıza var: "Collision on the path: Tutucu ↔ Blok 1, 0.06 s into the move (2 mm overlap)", ardından Blok 2 ve 3 (1,49 / 4,32 / 7,07 s). 0.8.0'dan dışa aktarılmış aynı dünya 0.8.0'da arızasız, 0.15.10'da aynı arızalarla koşuyor. İki ayrı hata var:

- **Uyarı kipi arıza yazıyor.** Kolun "Yolda çarpışma denetimi" parametresinin varsayılanı `uyar`. Bu kipte de ileti arıza olarak gönderiliyor (`WorldPhysics.Machines.cs:472`, `MachineSay(..., true, EventCodes.PathCollision, ...)`). H2'den beri makine arızası koşuyu başarısız saydığı için, yalnız uyarması gereken denetim koşuyu düşürüyor. Uyarı kipinde ileti bir uyarı olmalı.
- **Kavranacak blok çarpışma sayılıyor.** Tutucunun almaya indiği bloğa yaklaşması 2–3 mm iç içe geçme olarak yakalanıyor. Kavrama hareketinin hedefi denetimin dışında tutulmalı (ya da kavrama payı kadar tolerans).

CI bunu yakalamadı (B10).

**Düzeltildi (22 Aralık).** Kökünde ikinci hata vardı: vakumla tutulan parça biliniyor, parmakların sürtünmesiyle tutulan bilinmiyordu. Kol, alıp taşıdığı bloğu blokun ilk yerinde "engel" sayıyordu; bloğun ağırlığı eklem torklarında da yoktu. Artık parmakların bastığı gövde nesnesinin tümüyle birlikte taşınıyor, uyarı kipi uyarı yazıyor. Uyarısız da koşuyor (ExamplesRunCleanTests).

### B2. Üretim hattı örneği açılışta emniyet durmasına düşüyor (P1, Doğrulandı)

`--run 5 --example production-line` çıkış kodu 5: "The safety circuit opened: the arm made a controlled stop", t = 0,05 s (`main` 9804fec0'da da aynı). O anda ışık perdesi kesilmemiş (`blocked: 0`), bakım kapısı kapalı ("Guard door closed"), kimse acil durdurmaya basmamış. Örneğin açıklaması emniyetin yalnız acil durdurmaya basınca devreye girdiğini söylüyor. Büyük olasılıkla emniyet rölesi açılışta kapanmadan kol SAFE girişini düşük görüyor. Açılışta röle kapanana kadar kol beklemeli ya da bu ilk durma arıza sayılmamalı.

**Düzeltildi (22 Aralık).** Kendiliğinden başlayan kol, emniyet girişini hiç okumadan başlatılıyordu. Artık önce giriş okunuyor, kol devre kapanana dek bekliyor (ExamplesRunCleanTests).

### B3. 4 çekirdekte katı cisim ağırlıklı dünyalar 0.8.0'dan yavaş (P1, Doğrulandı)

Aynı makinede, aynı dünya dosyalarıyla, `--run`, sürümler sırayla ve her biri üçer kez (medyan RTF; büyük olan hızlı). Araba 15 s, fabrika 10 s, servo kol 4 s; `main` 9804fec0:

| Dünya, 4 çekirdek | 0.8.0 | 0.10.0 | 0.11.0 | 0.14.0 | 0.15.10 | `main` | `main`, 0.8.0'a göre |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Araba | 5,55 | 5,37 | 4,36 | 2,68 | 4,08 | 4,28 | **−%23** |
| Fabrika hücresi | 3,49 | 3,21 | 2,15 | 1,43 | 2,22 | 1,93 | **−%45** |
| Servo kol | 1,16 | 0,92 | 0,89 | 0,80 | 1,01 | 1,04 | −%10 (ölçüm dağılımının içinde) |

- **İlk basamağın nedeni bulundu: `f65e24b9` (1 Aralık, 0.11), eklem zincirlerinin tek sistem olarak çözülmesi.** Hemen önceki commit ile bu commit art arda üçer kez koşuldu; sonuçlar hiç örtüşmüyor:

    | 4 çekirdek, 10 s | Önceki (`c7835a4d`) | `f65e24b9` | Değişim |
    | --- | --- | --- | --- |
    | Araba | 3,71–4,04 | 3,12–3,41 | −%19 |
    | Fabrika hücresi | 2,19–2,27 | 1,66–1,79 | −%20 |

- **Bu bir hata değil, bir bedel.** Aynı commit 1:1000 kütle oranlı zincirde eklemin açılmasını 8,8 mm'den 0,004 mm'ye indirmiş (0.8.0 incelemesindeki bulgu). Geri alınmamalı, ucuzlatılmalı; bunun ilk adımı aşağıda.
- **İkinci basamak 0.12'de, tek bir commit'te değil.** Fabrika hücresi 0.11'de 1,65–2,15, 0.12'de 1,29–1,33; 0.13 ve 0.14'te aynı düzeyde. Kayıp, `6aef3637` (1,52–1,71) ile `7643ff4f` (1,23–1,41) arasındaki 23 çekirdek commit'inde birikiyor. En olası aday `4cc05767` (çarpışmaların enerji hesabı) hemen önceki commit'ten ayırt edilemedi: 1,55 ve 1,44, dağılımları örtüşüyor. Aralığın öteki büyük işleri enerji defteri ve dönmenin tam okunması; bunların maliyeti profille ölçülmeli.
- **Tek çekirdekte kayıp görünmüyor:** ayrı bir takımda (üçer koşu) 0.8.0 → `main` araba 1,28 → 1,40, fabrika 0,88 → 1,05, servo kol 0,32 → 0,38. Bu kısa koşularda .NET'in derlemesi de aynı çekirdeği kullandığı için bu sayılar hesabın kendi maliyetini ayırt etmez.
- Yan yana adım bu kayba neden değil: başsız koşuda `sim.mode` onu ve kabloların kendi çekirdeğindeki adımını kapalı gösteriyor.
- **Fark koşunun uzunluğuna bağlı.** Fabrika hücresi ilk 6 saniyede 0.8.0 ile aynı hızda (2,44 ve 2,41), 10 ve 20 saniyede yavaş. Araba her uzunlukta yavaş (%23–46). Karşılaştırmalar aynı uzunlukta yapılmalı.
- `sim.profile`'a göre sürenin %76–79'u katı cisimlerde.
- Tek koşuluk ölçümlerde esnek gövdeler 2,5–2,8 kat hızlanmış, su bardağı yaklaşık %23 yavaşlamış.
- Performans taban çizgisi (`tools/perf/baseline.json`) 2 Aralık'ta yeniden ölçülürken simülasyon saniyesinin maliyeti yükselmiş: araba 71,8 → 117,5 ms, fabrika 240 → 320 ms, SCARA 76 → 158 ms. Taban çizgisi o günden beri değişmedi. Gerileme denetimi sürümün kendi taban çizgisine göre çalıştığı için bu kayma uyarı vermedi. Sabit bir referansa karşı da izlenmeli. **22 Aralık'tan beri izleniyor:** `tools/perf/reference.json` her şablonun sürüm bilgisayarındaki en iyi düzeyi; CI ve sürüm akışı ona karşı karşılaştırır, yalnız gerekçesi yazılarak yükselir. On dokuz sürümün geçmişi [performans sayfasında](PERFORMANS.md).

**İlk düzeltme (22 Aralık, `306453f2`).** Zincir çözümü dört şeritli oldu, gereksiz ikinci çarpanlara ayırma kalktı; 25 kablolu 1:20 araçta tam gazda gövde adımı 261 ms'den 163 ms'ye indi. Yeni `main` 0.8.0 ile aynı makinede, sırayla, iki takımda yeniden ölçüldü:

| 4 çekirdek (medyan RTF) | 0.8.0 | `main` 9804fec0 | `main` c4e2366c | 0.8.0'a göre |
| --- | --- | --- | --- | --- |
| Araba, 15 s (3 koşu) | 5,62 | 3,01 | 3,51 | −%38 |
| Araba, 10 s (2 koşu) | 4,54 | 3,02 | 2,97 | −%35 |
| Fabrika, 10 s (3 koşu) | 3,03 | 2,09 | 1,93 | −%36 |
| Fabrika, 10 s (2 koşu) | 3,02 | 1,91 | 2,12 | −%30 |
| Servo kol, 3 s (2 koşu) | 0,85 | 0,75 | 0,75 | −%12 |

Kablolu 1:20 araçtaki kazanç bu iki dünyada görülmüyor: araba bir takımda %17 hızlanmış, öbüründe değişmemiş; fabrikada fark ölçüm dağılımının içinde. **0.8.0'a göre yaklaşık üçte birlik kayıp duruyor.**

**Yeniden ölçüm (23 Aralık, `main` ed4246f4, daha hızlı bir makine).** Yukarıdaki araba sayıları eski bir dünya dosyasıyla alınmıştı. O dosyada tekerlekler motor milinden 12 mm kaçık; araba sallanarak gidiyor ve fark olduğundan farklı görünüyor. Güncel araba şablonuyla, dört sürüm aynı dosyada, üçer koşu (medyan RTF):

| | 0.8.0 | 0.15.10 | `main` e1498cc8 | `main` ed4246f4 | 0.8.0'a göre |
| --- | --- | --- | --- | --- | --- |
| Araba 12 s, 4 çekirdek | 8,71 | 6,26 | 6,82 | 5,55 | **−%36** |
| Araba 12 s, 1 çekirdek | 2,74 | 3,13 | 3,22 | 2,83 | +%3 |
| Fabrika hücresi 10 s, 4 çekirdek (4 koşu) | 4,72 | – | – | 4,59 | −%3 |

- **Fabrika hücresindeki fark kapandı.** Arabadaki sürüyor ve yalnız çok çekirdekte görülüyor.
- Arabada son basamak `ec86178b` (23 Aralık, eklem ile taşıdığı yük tek sistem): çözücünün gevşetme evresi 12 → 36 ms/s. Bu değişiklik doğruluk için gerekli; geri alınmamalı.
- Birer kez koşulan on dünyada (PS5 aracı ve uçağı, sonar, mecanum, kapalı gezgin, mini drone, sensörlü gezgin, SCARA, fabrika, motor-tekerlek) bu basamak görülmüyor: farklar −%10 ile +%12 arasında.
- Eski araba dosyasıyla yapılan örneklemede katı cisim süresinin yaklaşık %13'ü `FindAnswer` ve `YieldWithAxes` içinde bellek sıfırlama ve kopyalamada geçiyor (`Mechanics/PhysicsScene.ChainAnswers.cs:206`, `:249`). Zincirin yanıtı her alt adımda bütün gövdeler için baştan kuruluyor; oysa kodda daha çok temas eden ya da ekseni olan gövdelerin satırları okunuyor. Denenmedi; ilk bakılacak yer burası.

### B4. Uzun bir ad API'yi kilitleyip GB'larca bellek ayırtıyor (P2, Doğrulandı + Kodda)

Bulunamayan bir ad için "bunu mu demek istediniz?" önerisi (`Automation/Json.cs:113`, `Closest`), gelen adı bilinen her adla tam bir düzenleme uzaklığı matrisiyle karşılaştırıyor. Matris girdi uzunluğu × ad uzunluğu kadar; girdi uzunluğunun sınırı yalnız satır sınırı (32 milyon karakter).

| İstek | Süre | Bellek (tepe) |
| --- | --- | --- |
| `object.get_pose`, 1 milyon karakterlik `id` | 1,4 s | 414 MB |
| `object.get_pose`, 4 milyon karakterlik `id` | 5,2 s | 1,3 GB |
| `validation.list`, 400 bin karakterlik `id` | 24,5 s | – |

İstekler sırayla yürüdüğü için bu süre boyunca öteki bütün istemciler bekliyor. 32 milyon karakterde bellek onlarca GB'a, süre dakikalara çıkar. Belirteç gerektiği için dışarıdan bir saldırı değil, ama yanlışlıkla ad yerine bir dosyanın içeriğini gönderen bir betik sunucuyu düşürebilir. Uzunlukları eşikten çok farklı adlar karşılaştırılmamalı, adlar makul bir uzunlukta (örneğin 256 karakter) kesilmeli. Hata iletisi gelen değeri de olduğu gibi geri yazıyor (4 MB'lık yanıt); geri yazılan değer kısaltılmalı.

**`main`'de (9804fec0) kısmen kapandı:** `object.get_pose` 1 milyon karaktere 0,04 s'de 189 karakterlik bir hatayla yanıt veriyor. `validation.list` açık: 100 bin karakter 8 s.

**Düzeltildi (22 Aralık).** 256 karakterden uzun bir ad karşılaştırılmıyor, uzunluğu çok farklı adlar atlanıyor, geri yazılan değer kısaltılıyor. 2 milyon karakter 4–19 ms'de, en çok 26 MB ile yanıtlanıyor (ApiLongNamesTests).

### B5. Birkaç parametrede tür denetimi yok; uzun yol iç hata veriyor (P3, Doğrulandı)

7886 çağrının 4138'i doğru bir parametre hatası, yalnız 3'ü iç hata (-32603) döndü; hiçbir çağrı sunucuyu düşürmedi. Kalan boşluklar:

- Bulunduğunda on kadar parametre yanlış türü sessizce kabul ediyordu. **`main`'de (0e649063) sayı ve doğru/yanlış bekleyenler kapandı;** dizi bekleyenler kalıyor: `render.frame`'de `sensor_mm` ve `layer_objects`, `analysis.trust`'ta `results` bir metni kabul ediyor.
- `events.subscribe` olmayan olay kodlarını ve türlerini (`"zz"`) uyarmadan kabul ediyor; `events.codes`'a göre denetlenmeli. `main`'de de açık.
- Çok uzun bir yol `dataset.generate`, `sim.checkpoint` ve `world.save`'de `PathTooLongException` ile iç hata veriyor; parametre hatası olmalı. Son ikisi `main`'de de açık.
- Sonucu dizi olan yöntemlerde (`object.list` gibi) tanınmayan parametre sessizce yok sayılıyordu; `main`'de reddediliyor.

**Düzeltildi (22 Aralık).** Liste beklenen yerde tek bir metin, tek öğeli liste sayılıyor ve denetleniyor; `focal_mm` olmadan `sensor_mm`, `layers` olmadan `layer_objects` reddediliyor. Bilinmeyen olay kodu ve türü ile çok uzun yol parametre hatası.

### B6. Aynı arıza aynı yanıtta iki dilde (P3, Doğrulandı)

`sim.status`'un `faults[].message`'ı Türkçe ("Yolda çarpışma: …", "PLC STOP: 23. satırda sıfıra bölme."), aynı arızanın olayı İngilizce ("Collision on the path: …"). PLC'nin derleme ve çalışma hataları olaylarda da Türkçe. Deney tanımının doğrulama hatası da yalnız Türkçe ayrıntı veriyor. API'nin kalıcı dili İngilizce olmalı (0.8.0'daki H9); Türkçe metin ayrı bir alanda verilebilir.

**Düzeltildi (22 Aralık).** `sim.status` arızaları artık `code`, olayındaki İngilizce `message` ve `message_tr` ile geliyor. PLC'nin derleme ve çalışma iletileri ile deney, eniyileme ve ölçüm grafiği denetiminin iletileri API'de ve olaylarda İngilizce, uygulamada seçilen dilde (`Told`).

### B7. 0.13 "Bitti" görünüyor, bitti ölçütü karşılanmıyor (P2, Doğrulandı)

0.13'ün bitti ölçütü: "Katı cisim, devre ve firmware ağırlıklı dünyalar 4 çekirdekte en az 2,5 kat hızlanıyor." Ölçülen (`main` 9804fec0, aynı takımda 1 → 4 çekirdek, üçer koşunun medyanı): araba 2,1 kat (1,40 → 2,89), fabrika hücresi 2,3 kat (1,05 → 2,41), servo kol 2,0 kat (0,38 → 0,75). 0.8.0 aynı takımda 3,6, 2,8 ve 3,2 kat hızlanıyordu. Bu ölçütü taşıyan madde (`per-alt`, alt sistemler ayrı çekirdeklerde) 0.16'ya "kısmen" olarak taşınmış; 0.13'ün bütün maddeleri bittiği için aşama "Bitti" görünüyor.

Bir aşama ancak bitti ölçütü sınandığında bitti sayılmalı. Ölçütü taşıyan madde başka aşamaya geçince ölçüt de onunla gitmeli ya da yeniden yazılmalı. Sayfa, ölçütü sağlanmamış ama maddeleri bitmiş bir aşamayı ayrı göstermeli.

**Düzeltildi (22 Aralık).** Listede aşamanın `olcut_acik` alanı ölçütün tutmayan kısmını söylüyor; sayfa o aşamayı "Ölçütü açık" gösteriyor. 0.13 (hızlanma) ve 0.11 (en az 5 kişiyle kullanılabilirlik testi) öyle.

### B8. Sonuçlar çekirdek sayısına bağlı (P3, Doğrulandı)

Aynı tohumla, aynı istemciyle, `taskset` ile 1 ve 4 çekirdekte 5 s: araba ve servo kol bit bit aynı, fabrika hücresinde vantuzun konumu 1,5·10⁻¹⁰ m farklı (30 s'de 5·10⁻⁹ m). İki 4 çekirdekli koşu birbiriyle aynı. Yani tekrarlanabilirlik aynı çekirdek sayısında sağlanıyor, makineler arasında değil. Bu dünyada fark büyümüyor, ama kaotik bir düzenekte büyüyebilir. Altın izler hem tek işçiyle hem çok işçiyle koşulmalı; farkın kaynağı bulunmalı (paralel bir toplamın sırası olabilir, denenmedi).

### B9. Yol haritasındaki inceleme bağlantıları (P3, bu dalda düzeltildi)

Sitedeki "İncelemede …" bağlantıları incelemede ilk eşleşen metne gidiyor. Yaklaşık 18 maddenin bağlantısı yanlış yere ya da hiçbir yere gitmiyordu:

- U1, U2, U3, U5, U8, U9, U13, U16, U18 ve D1 incelemenin metninde hiç geçmiyordu.
- "16" bir tablodaki "16 elle kurulan pencere"ye, "11" bir "11 new" yazısına gidiyordu.
- Bir maddenin kaynağı serbest metindi ("test oturumu …") ama bağlantı gibi gösteriliyordu.

Düzeltme: kimlikler incelemedeki maddelerin yanına yazıldı. Yalnız sayı olan bir kaynak başlığını arıyor ("16" → "16."). İnceleme kimliği olmayan bir kaynak bağlantısız metin olarak gösteriliyor.

Sitenin yerel derlemesinde 51 ayrı bağlantının hepsi tarayıcıda (Chromium) açıldı: 49'u doğru yere gitti. "11." ve "16." sayfanın başındaki içindekiler listesinde kaldı, çünkü aynı yazı önce orada geçiyor. Bu dokuz madde artık bölümün tamamını değil ilgili alt bölümü gösteriyor (11.2 ve 16.3).

### B10. Yerleşik örneklerin arızasız koştuğunu sınayan test yok (P2, Doğrulandı)

Gece CI'ı yeşil ama B1 ve B2'deki örnekler her koşuda arızaya düşüyor. Her yerleşik örneğin birkaç saniye başsız koşup arıza olayı vermediğini sınayan bir test eklenmeli. Kızaran tel gibi arızayı göstermek için yapılmış örnekler beklenen arızalarını bildirmeli; test bunları ayırsın. 51 örneğin hepsi bu makinede toplam birkaç dakikada koştu.

**Düzeltildi (22 Aralık).** ExamplesRunCleanTests katalogdaki her dünyayı 5 s koşturuyor; bir arızayı göstermek için yapılmış örnek beklenen arızasını bildiriyor (`expected_faults`).

### B11. Yol haritasının "güncelleme" tarihi eskide kalıyor (P3, Doğrulandı)

Sayfa "Güncelleme 14.12.2026" diyor; liste 20 Aralık'ta değişti (`yol_haritasi.yml`'e 750 commit). Tarih elle yazılıyor ve unutuluyor. Listenin son commit'inin tarihinden alınmalı ya da sitenin derlemesi bunu denetlemeli.

**Düzeltildi (22 Aralık).** Sayfa listedeki en yeni maddenin tarihini gösteriyor.

### Arayüzün durumu (B12–B18)

Yol haritasındaki arayüz maddelerinin biri dışında hepsi tikli. Kaynağa göre tiklerin çoğu gerçek:

- Sol ray kalktı, düzenleyiciler başlık çubuğunda; proje gezgini sol panel oldu.
- Görünümlerin altındaki sabit fare satırı 5 Aralık'ta kalktı; açıklamalar "?" düğmesine taşındı ve bir test yeni yönerge cümlesi eklenmesini engelliyor.
- Ayak izi, eskiz ve parça oluşturucuda geri alma, yineleme ve kapatırken soru var (`SnapshotUndo`). Yol haritasındaki "sırada" notu eskiydi, düzeltildi.
- Yalnız simgesi olan düğmelerin ekran okuyucu adı ipucundan geliyor (`Shell/ReaderNames.cs`); öncesinde Dünya sayfasındaki 80 düğmenin 57'sinin adı yoktu.
- Yük zaman çizelgesi, aramalı menüler, halka menü, FBD düzenleyicisi ve ölçüm grafiği eklendi.

Zayıf kalan yan **yoğunluktu**. Geniş bir pencerede aynı anda görünen, yalnız simgesi olan düğmeler ve alt panel sekmeleri:

| Sayfa | Simge düğmesi, 0.8.0 | 0.15.10 | Alt sekme, 0.8.0 | 0.15.10 |
| --- | --- | --- | --- | --- |
| PCB | 40 | 33 | – | – |
| Devre | 30 | 30 | 9 | 10 |
| Dünya | 21 | 23 | 6 | 7 |
| Montaj | sayılmadı | 29 | – | – |
| Parça (nesne modu) | 26 | 26 | – | – |
| Kod | 7 | 7 | – | – |

Sayım XAML'dan yapıldı; gizli duranlar ve yalnız başka bir kipte çıkanlar sayılmadı, kodla eklenen birkaç düğme de dışarıda. İnceleme sırasında PCB sadeleşmiş, öteki sayfalar 0.8.0'daki kadar kalabalıktı.

**Düzeltildi (22 Aralık).** Araç çubukları 4. bölümdeki öneriye göre azaltıldı. CI'ın Windows'ta saydığı: Devre 18, PCB 19, Dünya 22, Montaj 22, Parça 15.

### B12. Onay kutuları, radyo düğmeleri ve açılır başlıklar temayı izlemiyor (P2, Kodda + 14 Aralık görüntüsü)

`Theme/Controls.xaml:15–29` bu üç denetimin yalnız yazı rengini değiştiriyor; çizim Windows'un varsayılanı. Koyu temada bembeyaz kareler çıkıyor ve ekranın en parlak öğesi onlar oluyor. Kodla kurulan 169 onay kutusunun 91'i böyle; 32'si Render penceresinde. Anahtar (`Switch`), düğme, liste ve kaydırıcı temanın kendi çizimini kullanıyor, yani eksik olan üç şablon. Tek dosyada düzelir ve bütün sayfaları etkiler.

**Düzeltildi (22 Aralık).** Üç denetimin ve stilsiz açma düğmesinin çizimi temaya taşındı (`Theme/Controls.xaml`).

### B13. Kayıt düğmesi biçimsiz (P2, Kodda + 14 Aralık görüntüsü)

`Pages/WorldPage.xaml:138`'deki kayıt düğmesine stil verilmemiş; aynı çubuktaki bütün öteki düğmelerin stili var. Koyu çubukta açık gri bir kare olarak duruyor (görüntüde 221, 221, 221; çubuk 17, 17, 19) ve beyaz Oynat düğmesinin yanında ikinci ana düğme gibi görünüyor. Kayıt sürerken de Windows'un varsayılan basılı rengini alıyor.

**Düzeltildi (22 Aralık).** Kayıt düğmesi çubuktaki öteki araçların stilini kullanıyor.

### B14. Ondalık ayırıcı aynı pencerede karışık (P2, Kodda)

`k10-k14`'teki "tek ondalık ayırıcı politikası" giriş kutularında uygulanmış, çizilen sayılarda değil. Türkçe arayüzde grafik eksenleri (`Analysis/LinePlot.cs:306`), ısı haritası (`Analysis/ThermalMap.cs:339–392`), PCB imleç konumu (`Pages/PcbPage.Lifecycle.cs:907–912`) ve PID penceresinin besleme değeri nokta kullanıyor; öteki yerler virgül. Ölçüm grafiğinde eksen "0.5", yanındaki sonuç "0,9128" yazıyor. Dosyaya yazılan sayılar noktalı kalmalı, ekrandakiler dilin ayırıcısını izlemeli.

**Düzeltildi (22 Aralık).** Ekrana yazılan sayılar ve birimli değerler (`SiValue.Shown`) dilin ayırıcısını izliyor; dosya, kod ve API noktalı kaldı.

### B15. Şekil adları Türkçe arayüzde İngilizce (P3, Kodda + 14 Aralık görüntüsü)

Sahne ağacı ve denetçi temel şeklin iç adını olduğu gibi yazıyor: "box · PLA", "cylinder", "plate", "wheel" (`Pages/WorldPage.SceneTree.cs:363`, `Pages/WorldPage.Inspector.cs:499`). Malzeme adı çevriliyor, şekil çevrilmiyor.

**Düzeltildi (22 Aralık).** Şekil adları tek yerden ve arayüzün dilinde (`Shell/ShapeNames.cs`); ham yazılan malzeme anahtarı da çevriliyor.

### B16. Düğüm düzenleyicilerinde geri alma yok (P2, Kodda)

Öteki alt düzenleyicilere gelen geri alma ölçüm grafiğine (`World/MeasureGraphWindow.cs`) ve FBD'ye (`Pages/FbdWindow.cs`) gelmemiş. İkisinde de Delete bir düğümü bağlarıyla birlikte geri dönüşsüz siliyor. FBD kapanırken kaydetmeyi soruyor; ölçüm grafiği sormuyor, Esc bütün değişikliği atıyor. `SnapshotUndo` ikisine de uygulanabilir.

**Düzeltildi (22 Aralık).** İki pencerede de geri al ve yinele var; ölçüm grafiği değişiklikle kapatılırken soruyor. Öz denetim ikisinde de bir düğümü silip geri alıyor.

### B17. Arayüz denetimleri CI'da koşmuyor (P2, Kodda)

Depoda iyi denetimler var: kontrast (`contrast_check.py`), taşma ve örtüşme (`layout_check.py`), klavyeyle erişim (`keyboard_check.py`), sabit renk ve boyut (`token_scan.py`). `CONTRIBUTING.md` bunlar için "CI'ın baktığı" diyor, ama `.github/workflows` içinde hiçbiri çağrılmıyor. `token_scan.py --check` burada koşuldu: 0,4 s, temiz; hemen CI'a eklenebilir. Ötekiler Windows işine girmeli. Kontrast denetimi yalnız yazılara baktığı için B12 ve B13'ü görmez; stilsiz denetimi yakalayan bir denetim de gerekli.

**Düzeltildi (22 Aralık).** Üç denetim CI'da kendi Windows işinde, `token_scan.py --check` derleme işinde koşuyor. Klavye denetimi aslında hiç bakmıyormuş: rapor ilk Tab kuralında hata alıyor, sayfa kapanmıyor, denetim de bunu "bulgu yok" sayıyordu. Artık hatayla ya da hiç bitmeyen sayfa denetimi düşürüyor. Kontrast denetimi temada stili olmayan denetimi de söylüyor; bununla Kod sayfasının dosya ağacı bulundu ve düzeltildi.

### B18. Kılavuzdaki görüntülerin çoğu eski arayüzü gösteriyor (P2, Doğrulandı)

Türkçe kılavuzdaki 81 görüntünün 70'i, sabit açıklama satırlarının kalktığı 5 Aralık değişikliğinden önce çekilmiş; 36'sı Giriş, Devre, PCB, Montaj ve Dünya sayfalarında. Montaj ve Dünya görüntülerinde artık olmayan fare satırı ve yazılı "Hiyerarşi / Türe göre" anahtarı duruyor; bugün anahtar simge, sahne ağacı da paletten ayrı. `doc_images.py` hepsini yeniden çekebiliyor; her sürümden önce koşulmalı ve arayüz değişikliğinden eski kalan görüntü denetimde uyarı vermeli.

İki küçük kalıntı:

- PLC çalışma alanının kütüphanesinde hâlâ "Tıklayın: çağrı imlecin yerine yazılır…" yönergesi duruyor (`World/PlcWorkspace.cs:338`).
- Devre'deki "Kısayollar (F1 · ?)" ipucu yanlış: F1 kılavuzu açıyor, kısayol listesini yalnız ? açıyor (`Pages/SchematicPage.xaml`, `MainWindow.Menu.cs:392`).

**Düzeltildi (22 Aralık).** Bütün görüntüler iki dilde bugünkü arayüzle çekildi, iki kalıntı temizlendi. `made.json` her görüntüye en son hangi sürümle bakıldığını tutuyor, `doc_check.py` eskiyenleri uyarıyor.

**Düzeltme (23 Aralık).** "Bütün görüntüler" doğru değildi, yalnız listedekiler çekilmiş. Kılavuzda kullanılan 14 görüntü hâlâ 29 Kasım'dan (7'si Türkçe, 7'si İngilizce: `code-debug-unified`, `fmu-block`, `hmi-designer`, `hmi-panel`, `kicad-schematic-import`, `part-study`, `plc-workspace`); bazılarında kalkmış sol ray görünüyor. 17 eski görüntü de hiçbir sayfada kullanılmıyor, silinebilir. `doc_check.py` bunları görmüyor, çünkü yalnız `shots.json`'daki adlara bakıyor; sayfalarda geçen her görüntüye bakmalı.

### Pencereler ve iletişim kutuları (B20–B25)

Buraya kadarki arayüz bulguları ana sayfalardandı. Bu bölüm onların dışında açılan yaklaşık 40 pencereye bakıyor (22 Aralık, `main` 7109d727); hepsi kaynaktan okundu, Studio çalıştırılmadı.

İyi durumda olanlar: silen ya da üzerine yazan sorularda Enter artık silmiyor. Eskiz, footprint, parça, merdiven, FBD, PLC ve ölçüm grafiği düzenleyicileri kaydedilmemiş işi soruyor. Ekranda sürekli duran uzun yazı 0.8.0'da 216 yerdeydi, bugün 40; kalanların çoğu açıklama değil, canlı değer.

### B20. Malzeme düzenleyicisi kaydedilmemiş değişikliği sormadan atıyor (P2, Kodda)

Değerler ve eğri noktaları bir kopyada düzenleniyor, "Projeye kaydet" ile yazılıyor. Pencereyi kapatmak, Esc'e basmak ya da listeden başka bir malzeme seçmek bu kopyayı sormadan siliyor (`Pages/MaterialEditorWindow.cs`, `Choose` ve kapatma düğmesi). Bu pencerede geri alma da yok. Öteki düzenleyicilerin kullandığı ortak geçmiş (`Shell/SnapshotUndo`) hem soruyu hem Ctrl+Z'yi getirir.

**Düzeltildi (22 Aralık).** Geri al ve yinele var; kapatmak ve başka malzeme seçmek, kaydedilmemiş değişiklik varsa soruyor.

### B21. Deney penceresinde Durdur biten koşuları da atıyor (P2, Kodda)

- **Durdur:** 200 koşunun 190'ı bitmişken durdurulan deneyden hiçbir sonuç kalmıyor; sonuç yalnız bütün koşular bitince yazılıyor (`World/ExperimentWindow.cs`, `RunOrCancel`).
- **Kapat ya da Esc:** koşuyu durdurmuyor. Deney arkada sürüyor, durduracak düğmesi kalmıyor; biterse sonucunu haber vermeden klasöre yazıyor.
- **Deneyin tanımı** (etkenler, ölçüler, ölçüm grafiği) "Deneyi kaydet…" denmeden kapatılınca sormadan gidiyor.

Çekirdekte duraklatma, sürdürme ve kaldığı yerden devam zaten var (`ExperimentControl`, `kaynak-yonetimi`), ama Studio onu kullanmıyor. Pencere bunu kullanmalı: Duraklat ve Durdur, biten koşular saklansın, kapatırken sürüyorsa sorsun.

**Düzeltildi (22 Aralık).** Durdurulan deney biten koşularının sonucunu veriyor; Duraklat ve Sürdür geldi; koşu sürerken ya da tanım kaydedilmemişken kapatmak soruyor. API'de `experiment.cancel` de biten koşuları veriyor.

### B22. HMI tasarımcısında Ctrl+Z çalışmıyor (P2, Kodda)

Her değişiklik dünyanın geri alınabilir bir adımı, ama tasarımcının kendi tuşları yalnız oklar, Delete ve Ctrl+D (`World/HmiDesigner.cs`, `OnKey`). Yanlışlıkla silinen bir öğeyi geri getirmek için ana pencereye geçmek gerekiyor. Ctrl+Z ve Ctrl+Y dünyanın geçmişine bağlanmalı.

**Düzeltildi (22 Aralık).** Bağlandı.

### B23. Büyük pencereler küçük ekrana göre ayarlanmıyor (P2, Kodda)

1920 × 1080 ekranda %150 ölçekte kullanılabilir yükseklik yaklaşık 680 birim. 14 pencerenin sabit yüksekliği bundan büyük: render (900), PID ayarı, merdiven, parça oluşturucu (820), kütüphane yöneticisi (800), FBD, içe aktarma (780), footprint, deney, sürüm karşılaştırma (760), eskiz (720), parça listesi, malzemeler, ölçüm grafiği (700).

- Deney, eskiz, parça listesi ve malzemeler çerçevesiz: ekranı kaplatma düğmeleri yok, boyutları yalnız sağ alttaki tutamaçtan değişiyor. Hesaba göre deneyin Çalıştır satırı ekranın altında kalıyor, eskizin Uygula satırı kısmen kesiliyor.
- HMI tasarımcısı ve PLC çalışma alanı boyutunu ekrana göre kısıyor; aynı kural ortak bir yerde olup hepsine uygulanmalı.
- Ana pencereden başka hiçbir pencere yerini ve boyutunu hatırlamıyor; render ya da merdiven her açılışta ortada ve ilk boyutunda.
- CI'daki yerleşim ve klavye denetimleri yalnız ana sayfalara bakıyor; pencereler de listeye girmeli.

**Düzeltildi (22 Aralık).** Pencereler açılırken ekrana göre kısılıyor, yer ve boyut hatırlanıyor (`Shell/WindowPlace.cs`). Yerleşim ve klavye denetimi 20 pencereyi %150 ölçekli 1080p ekranda açıyor; ikisinde (render, parça oluşturucu) üst üste binen düğme buldu, onlar da düzeltildi.

### B24. Değiştirilen kısayol ipuçlarında eski tuşla görünüyor (P3, Kodda)

Ayarlar'da bir kısayol değiştirilince tuş çalışıyor, ama araç ipuçları, sağ tık menüleri ve komut paletindeki sayfa komutları tuşu sabit yazıdan gösteriyor. Örneğin kablo aracı K'ye taşınınca ipucunda W kalıyor. Hepsi tuşu kısayol listesinden (`Shell/Shortcuts`) almalı.

**Düzeltildi (22 Aralık).** Alıyor (`Shell/ShownKeys.cs`); `--fault keys` değiştirilen bir tuşla ipuçlarını, menüleri ve paleti sınıyor.

### B25. Ortak işlerin tuşu sayfaya göre değişiyor (P3, Kodda)

Sayfaların araç tuşları bilerek KiCad, Unity ve Blender'a benziyor; bunlar kalmalı. Ama her yerde aynı olan işlerin ortak tuşunda birkaç boşluk var:

| İş | Devre | PCB | Dünya, Montaj | Parça |
| --- | --- | --- | --- | --- |
| Sığdır | F, Home | Home | F (**Home yok**) | Home |
| Çoğalt | Ctrl+D | Ctrl+D | Ctrl+D | Shift+D (**Ctrl+D yok**) |
| Bul | Ctrl+F | Ctrl+F | **yok** (sahne ağacında arama kutusu var) | **yok** |

Bugünkü tuşlar kalsın; eksik üç yere ortak tuş eklensin.

**Düzeltildi (22 Aralık).** Dünya ve Montaj'da Home ve Ctrl+F, Parça'da Ctrl+D, Home ve Ctrl+F var; Parça'nın ağacına arama kutusu geldi.

### Performans: iş büyüyünce süre nasıl artıyor (B26–B31)

22 Aralık'ta `main` 0db2b966 üzerinde, 4 çekirdekli Linux'ta ölçüldü. Yaklaşık 70 iş geçici bir ölçüm programıyla boyutu ikiye katlanarak koşuldu; her boyutta tekrarların en kısası alındı. Üs, süreyle boyut arasındaki bağdır: 1 ise iş iki katına çıkınca süre de iki katına çıkar, 2 ise dört, 3 ise sekiz katına. Tablodaki üs, ölçülen en büyük boyutlar arasındaki değerdir ve ±0,3 kadar oynar.

| # | İş | Ölçülen süre | Üs | Beklenen |
| --- | --- | --- | --- | --- |
| B26 | Dünyaya aynı adla nesne eklemek | 250: 24 ms, 500: 284 ms, 1000: 2,1 s | ~3 | 1 |
| B26 | Desenle çoğaltmak | 200: 17 ms, 400: 157 ms, 800: 1,7 s | ~3 | 1 |
| B27 | PCB kural denetimi (DRC) | 200 parça: 0,19 s, 400: 0,8 s, 800: 3,5 s | 2,1 | 1–1,2 |
| B28 | PCB otomatik yerleşimi | 96 parça: 0,19 s, 192: 1,2 s, 384: 6,7 s | 2,4–2,7 | 2 |
| B29 | Fizik adımı, Y boyunca dizili cisimler | 800: 5,5 ms, 1600: 18 ms, 3200: 69 ms | ~1,9 | 1–1,2 |
| B30 | İki gövdeyi karşılaştırmak | 400 yüz: 0,5 s, 800: 1,5 s, 1600: 5,5 s | 1,8 | 1–1,5 |
| B31 | Şema düzenleme (`SchematicTidy`) | 96 parça: 0,15 s, 192: 1,0 s, 384: 7,6 s | 2,9 | 1–2 |

**Sorun çıkmayan yerler.** Netlist, devre derleme, parça listesi, malzeme ve gövde ağı işlemleri, dünyayı kurmak, çakışma denetimi, temaslı yığınlar ve eklem zincirleri 1–1,4 arasında büyüyor. Uyuyan dünya neredeyse bedava: 400 cisim 0,6 ms. Koşu sırasında bellek çöpü önemsiz (benzetim saniyesi başına 3–15 MB, duraklama en çok %0,1) ve koşu uzadıkça adım yavaşlamıyor. Studio'nun 3B sahnesinde her karede çağrılan 283 yöntem kaynakta tarandı (çalıştırılmadı); döngü içinde gereksiz arama yalnız birinde çıktı (`WorldScene.SelectionBox.cs`).

Hazır dünyaların adım profilinde de tek bir suçlu yok; en büyük pay eklem zinciri çözücüsünde (`SolveJointChain`, %10–15). B3'teki yavaşlık bu bulgulardan gelmiyor.

### B26. Nesne eklemek ve desenle çoğaltmak küp hızıyla yavaşlıyor (P1, Doğrulandı)

`WorldDocument.UniqueName` (`Sandbox/WorldDocument.cs:881`) boş ad ararken "Kutu 2", "Kutu 3"… diye her adayı bütün nesnelerle baştan karşılaştırıyor. Bir ekleme N² iş, N ekleme N³. `NextId` (satır 865) de her eklemede bütün nesne, kablo, eklem ve yük listesini geziyor. Desenle çoğaltma, yapıştırma, serpme ve robot ekleme bu ikisini her kopya için çağırıyor. Desen penceresi 500 kopyaya izin veriyor ve iş arayüzü bekletiyor.

Parça düzenleyicide aynı arama bir kez daha yazılmış (`Modeling/ModelDocument.cs:678` ve `:689`): aynı adlı 400 nesne 0,2 s, 800 nesne 1,5 s. Serpme de (`Sandbox/WorldScatter.cs:48`) 800 nesnede 1,3 s sürüyor. İkisi de aynı düzeltmeyle kapanır.

Denendi: adlar bir kümede, son numara bir sayaçta tutulunca 1000 nesne 3515 ms yerine 0,5 ms sürdü; kimlikler ve adlar birebir aynı.

**Düzeltildi (22 Aralık).** Adlar ve en büyük numara bir ekleme işi boyunca bir kez okunuyor. Aynı makinede 2000 nesne 7,0 s → 0,03 s, 800 kopyalık desen 0,53 s → 0,009 s; adlar ve kimlikler aynı.

### B27. DRC'nin süresinin çoğu serigrafi denetiminde (P1, Doğrulandı)

`SilkOverPads` (`Pcb/Drc.cs:549`) her parçanın her yazı çizgisini karttaki her pedle karşılaştırıyor, yakın olup olmadıklarına bakmadan. 100–800 parçalı kartlarda DRC'nin %63–98'i burada geçiyor. Hemen üstündeki `SilkOverlaps` önce kutulara bakıyor; bu bakmıyor.

Denendi: çizgilerin çevreleyen kutusuna önce bakılınca 400 parçada 42 kat, 800 parçada 127 kat hızlandı. 233 bulgulu karışık bir kartta da liste birebir aynı çıktı. 800 parçalı DRC yaklaşık 3,1 s'den 0,4 s'ye iner. Kalan yol, ped ve via çiftleri de herkesi herkesle karşılaştırıyor; büyük kartlar için ızgara gerekir.

**Düzeltildi (22 Aralık).** Yazı, yol, ped, via, delik ve bağlantı denetimleri yalnız yakındakilere bakıyor (`Pcb/NearGrid.cs`). 800 parça 5,7 s → 0,12 s, 3200 parça 0,35 s; 138 bin satırlık bulgu listesi birebir aynı.

### B28. Otomatik yerleşim büyük kartta arayüzü donduruyor (P2, Doğrulandı + Kodda)

`AutoPlacer.TryPlace` (`Pcb/AutoLayout.cs:44`) her parça için dört dönüşü, kartın bütün ızgara noktalarını ve her noktada yerleşmiş bütün parçaları deniyor. Sığmazsa kartı büyütüp baştan başlıyor. "Yerleştir" düğmesi bunu arayüz iş parçacığında yapıyor (`PcbPage.Lifecycle.cs`, `OnPlace`); 384 parçada pencere yaklaşık 7 s donar. Yollandırma ve DRC zaten arka planda; yerleşim de öyle olmalı.

Denendi: çakışmaya yalnız yakındaki parçalarla bakmak 192 parçada 2,7 kat hızlandırdı, yerleşim aynı kaldı. 100 parçanın altında kazanç yok.

**Düzeltildi (22 Aralık).** Yerleşim arka planda, kartın bir kopyasında yapılıyor. Kendisi de hızlandı: 384 parça 7,9 s → 0,5 s, yerleşim aynı.

### B29. Çarpışma taraması yalnız X eksenine bakıyor (P2, Doğrulandı)

Geniş faz cisimleri X'e göre sıralıyor (`Mechanics/PhysicsScene.cs:1610`, `SweepFrom`). Cisimler Y boyunca dizilince hepsi X'te üst üste görünüyor ve herkes herkesle karşılaştırılıyor. Aynı 3200 küre X boyunca dizilince adım 4,3 ms, Y boyunca 69 ms. Sıralama ekseni cisimlerin en çok yayıldığı eksen olmalı. Sonucun bit düzeyinde aynı kalması için temasların işlenme sırası korunmalı.

**Düzeltildi (22 Aralık).** Cisimler Y'ye göre şeritlere de ayrılıyor, temasların sırası korunuyor. 3200 küre Y boyunca X boyuncakiyle aynı sürüyor (1200 → 240 ms), dağınık 1600 cisim iki kat hızlı; hareket bit bit aynı.

### B30. Gövde karşılaştırması üç katı işlemi yapıyor, biri yeter (P2, Doğrulandı)

`ModelCompare.Compare` (`Modeling/ModelCompare.cs:38`) kesişimi ve iki farkı ayrı ayrı hesaplıyor; her biri iki gövdenin ağacını baştan kuruyor. Kapalı gövdelerde farkların hacmi kesişimden çıkıyor: A'nın hacmi eksi ortak hacim. Üç boyutta denendi, sonuçlar arasındaki göreli fark en çok 3×10⁻¹⁴. Süre üçte bire iner. Bu iş de arayüzü bekletiyor.

Katı işlemlerin kendisi de yüz sayısıyla 1,5–2 üssüyle büyüyor (6400 yüzlü iki küre: 3,8 s). Sürenin üçte ikisi `Csg.SplitPoly`'de; dışbükey gövdede ağaç dengeli bölünemiyor, uzun bir zincire dönüyor.

**Düzeltildi (22 Aralık).** Kapalı gövdelerde tek katı işlem yapılıyor ve iş arka planda. Katı işlemin kendisi de hızlandı: her yüz yalnız değdiği yüzlerle kesiliyor (6400 yüzlü iki küre 18 s → 1,2 s, 1024 kenarlı mili enine delmek 12,6 s → 0,27 s). Bu sırada bir doğruluk hatası çıktı ve düzeltildi: küçük girintili bir yüz dışbükey sayılıyor, bazı birleşimlerin hacmi %2,2'ye kadar fazla çıkıyordu.

### B31. Küçük işler (P3, Doğrulandı + Kodda)

- **Şema düzenleme:** `SchematicTidy.Apply` her etiketten sonra bütün netlisti yeniden kuruyor. Bugün yalnız yerleşik örnekler hazırlanırken çağrılıyor; kullanıcı düğmesi olmadan önce düzeltilmeli.
- **Damlalar:** açıkken kart her değiştiğinde bütün damlalar yeniden hesaplanıyor, her yol bütün via ve pedlerle karşılaştırılıyor (1600 parça: 225 ms, arayüzde).
- **Şemaya parça eklemek** (`NextRefDes`) ve **sahneye cisim eklemek** (`PhysicsScene.AddBody`, `Bodies.Contains`) her seferinde bütün listeyi geziyor. 3200 parça 0,14 s, 16 000 cisim 1 s.

**Tekrarını önlemek için:** CI'daki performans testleri sabit bir boyutun süresine bakıyor, büyümeyi görmüyor. Bu işler N ve 2N boyutunda koşulup oranı sınanmalı; oran makinenin hızından bağımsızdır.

**Düzeltildi (22 Aralık).** Şema düzenleme değişiklikleri toplu deniyor, uymayanları ikiye bölüyor. Ölçülürken devre listesinin de telli şemada boyutun karesiyle büyüdüğü çıktı: her nokta her telle karşılaştırılıyordu, şimdi yalnız yakındakilerle. 384 parça 40 s → 0,005 s. Damlalar yakına bakıyor (800 parça 0,37 → 0,14 s), cisim eklemek listeyi gezmiyor. `GrowthTests` bu işleri N ve 2N boyutunda koşup oranını sınıyor.

### Büyüme taramasının ikinci turu (B32–B39)

22 Aralık'ta `main` 8c83c3bb üzerinde, aynı makine ve yöntemle yaklaşık 70 iş daha ölçüldü. Hazır dünyalar 1'den 32'ye kadar kopyalanarak da koşuldu; B32 ve B33 böyle çıktı. "Denendi" yazan düzeltmeler uygulamada değil, ayrı bir deneme programında sınandı. Studio yalnız okundu.

| # | İş | Ölçülen süre | Üs | Beklenen |
| --- | --- | --- | --- | --- |
| B34 | Bağlı parçayı sürüklemek, fare hareketi başına | 20 parça: 68 ms, 40: 0,6 s, 60: 3,8 s | 3–4,5 | 1–2 |
| B34 | Çelişen montaj bağlarını bulmak | 19 bağ: 0,15 s, 39 bağ: 5,7 s | ~5 | 2–3 |
| B35 | PCB'de yol önizlemesi, hedef kapalıyken | ortanca 33–338 ms, en çok 1,1 s | – | birkaç ms |
| B36 | Eskizde nokta sürüklemek, fare hareketi başına | 40 çizgi: 6 ms, 80: 27 ms, 160: 68 ms, 320: 0,5 s | 2–2,6 | 1–1,5 |
| B37 | Geri alma geçmişinin belleği, 100 adım | 100 parça: 117 MB, 400 parça: 366 MB | – | birkaç MB |
| B38 | Şemayı çizmek, boşta uç araması | 200 parça: 9 ms, 400: 16 ms, 800: 64 ms | 1–2 | 1 |

**Sorun çıkmayan yerler.** STL, OBJ, PLY, STEP, PDF, PNG ve Gerber okuma-yazma, PLC taraması, sıvı, ısı ağı, SLAM, delik bulma, kesit, gizli çizgiler, SPICE dışa aktarma ve netlist boyutla orantılı büyüyor. Hazır dünyalar 32 kopyaya kadar orantılı; PS5 uçağı B32 giderilince (8 kopyaya kadar ölçüldü).

### B32. Kopyalanan kutunun kapağı asıl kutuya vidalanıyor (P1, Doğrulandı)

Vidalı kapak hangi kutunun kapağı olduğunu `lid.of` alanında tutuyor. `WorldFragment.PasteInto` (`Sandbox/WorldFragment.cs:81`) kopyada eklem, kablo, bağ ve kısıt kimliklerini yeniliyor, bunu yenilemiyor. Kopyanın kapağı böylece asıl kutuyu gösteriyor ve çalışma başlayınca ona vidalanıyor. Kopyala-yapıştır, Çoğalt ve Desen aynı yoldan geçiyor.

Yarım metre arayla kopyalanan boş bir kutuda denendi. Asıl kutu kaldırılınca kopyanın kapağı 742 mm gitti, kendi kutusu yerinde kaldı. Kopya itilince kutusu 1,9 m gitti, kapağı geride kaldı. `lid.of` elle düzeltilince iki kapak da kendi kutusuyla hareket etti.

Yavaşlığa da yol açıyor. PS5 uçağının iki kopyasında kapak gövde duvarlarına sıkışıyor, benzetimin bir saniyesi 51–54 s sürüyor; bağ düzeltilince 7 s. Sekiz uçakta 121 s yerine 12 s.

Yapılacak: yapıştırma `lid.of` alanını da yenilesin; nesne kimliği taşıyan alanların tek bir listesi olsun, yeni bir alan unutulmasın. `ScrewLids` (`Sandbox/WorldPhysics.Shells.cs:262`) yalnız yüksekliğe bakıyor; kapak yanlamasına da kutunun üstünde değilse vidalamasın.

**Düzeltildi (22 Aralık).** Sorun kapaktan genişti. Kopyada servonun kanadı, kuyruğun arkasında uçtuğu kanat, motorun ateşleyicisi, kumandanın kartı, silindirin hidrolik ünitesi ve birlikte hareket eden eklemler de asıl parçaları gösteriyordu, kopyalanan grup asılla tek grup sayılıyordu; bir projenin dünyaya yerleştirilen ve yenilenen robotunda da öyle. İpler ve sensörler hiç kopyalanmıyordu, başka bir dünyaya yapıştırılan kart devresiz kalıyordu. Nesne gösteren ayarlar artık tek listede (`Sandbox/WorldReferences.cs`); yapıştırma, çoğaltma, desen ve robot yerleştirme oradan geçiyor. Vida kapağın üstünde durduğu kutuya giriyor, yanındakine değil; eski dosyalardaki yanlış bağlar da böylece doğru kutuyu tutuyor. `WorldReferencesTests` her hazır dünyayı kopyalayıp asıla bağlı kalan ayar arıyor.

### B33. Kazılan toprak ızgaraya bağlı, topaklar aynı noktada doğuyor (P1, Doğrulandı)

Zemine taşıyabileceğinden fazla basan cisim toprağı kazıyor ve kazılan toprak topaklar olarak çıkıyor. Burada iki hata var.

**Miktar.** `TerrainRun.Dig` (`Mechanics/Landscape/TerrainRun.cs:80`) iz ne kadar küçük olursa olsun en az bir ızgara hücresinin tamamını kazıyor. 100 × 5 mm'lik aynı bıçak, 40 N ile 0,3 s bastırılınca:

| Izgara | 10 mm | 20 mm | 50 mm | 100 mm | 250 mm | 500 mm |
| --- | --- | --- | --- | --- | --- | --- |
| Kazılan (cm³) | 21 | 101 | 178 | 457 | 1439 | 1438 |
| Topak | 5 | 28 | 49 | 127 | 400 | 400 |

Son iki sütun 400 topak sınırına dayanıyor. PS5 uçağının çim sahası 500 mm ızgarada.

**Yer.** Cisim yanlamasına 2 cm/s'den hızlıysa `DigUnder` (`Mechanics/PhysicsScene.Soil.cs:80`) bir adımda çıkan bütün topakları aynı noktaya koyuyor. Uçak çimin üstüne kaydırılınca bir adımda yaklaşık 100 topak iç içe doğdu ve temas sayısı 52'den 4954'e çıktı. Benzetimin bir saniyesi 197–212 s sürdü; pist üstünde 1–5 s.

Denendi: kazılan hacim izin kendi alanıyla sınırlanıp topaklar yan yana konunca bıçak her ızgarada 14–31 cm³ kazdı, uçağın aynı yerdeki süresi 7–16 s'ye indi. Deneme hacmi düzeltiyor, batma derinliğini düzeltmiyor: bıçak kaba ızgarada 2 mm, ince ızgarada 32 mm batıyor. Hücreden küçük izin derinliği ayrıca ele alınmalı. Toprak testleri yalnız 10 mm ızgarayla koşuyor; aynı deney birkaç ızgarada sınanmalı.

### B34. Montajda bağlı parça sürüklenirken bütün serbestlikler yeniden hesaplanıyor (P1, Doğrulandı + Kodda)

Bağlı bir parça sürüklenirken her fare hareketinde `WorldMates.Drag` (`Sandbox/WorldMates.cs:920`) çalışıyor. Bu yöntem en çok 12 adım atıyor ve her adımda `NullSpace` (satır 807) ile bütün montajın serbest yönlerini baştan çıkarıyor. Bunun için parça başına altı bilinmeyenli bir matrisin tam özdeğer çözümü yapılıyor (satır 836). 40 parçada sürenin yaklaşık %79'u orada.

Denendi: serbest yönler, bağların satırlarını sırayla dikleştirerek bulununca (Gram–Schmidt) 40 parçada 21–65 kat, 60 parçada 35–77 kat hızlandı. Bulunan yönler aynı: fark en çok 2×10⁻¹³, serbestlik sayısı eşit. Kazanç yalnız bu hesap için; sürüklemenin tamamı daha az hızlanır.

Bağlar çeliştiğinde suçlu, her bağ tek tek çıkarılıp bütün montaj yeniden çözülerek aranıyor. 39 bağda 5,7 s; 40 bağın üstünde hiç aranmıyor. Bu iş arka planda yapılmalı.

**Düzeltildi (22 Aralık).** Denklemler artık okudukları bilinmeyenleri bildiriyor; türevler, sıra ve çözüm yalnız onlarla kuruluyor (`Modeling/LeastSquares.cs`). Sürükleme bütün serbest yönleri aramıyor: parçanın istenen hareketinin bağların serbest bıraktığı kısmını buluyor, adımlar arasında serbestlik saymıyor. 40 parçalık zincirde 2,9 s yerine 43 ms, 60 parçada 10,9 s yerine 43 ms. Çözümlerin sonucu bit bit aynı, sürüklemeninki 0,03 mikrometre ve 0,00001 derece içinde. Çelişen bağlar dünyayı kopyalamadan aranıyor: 20 parçada 1,06 yerine 0,07 s, sınır 40 yerine 80 bağ (79 bağda 0,4 s).

### B35. PCB yol önizlemesi ulaşılamayan hedefi sonuna kadar arıyor (P2, Doğrulandı + Kodda)

Yol çizerken her fare hareketinde `InteractiveRouter.Walkaround` (`Pcb/InteractiveRouter.cs:228`) çalışıyor. İmleç başka bir netin bakırının üstündeyse yöntem hedefin kapalı olduğunu biliyor (satır 236), ama arama yine o hedefi arıyor ve pencere ya da 120.000 adım bitene kadar sürüyor. Denenen noktaların yaklaşık %20'si böyleydi. Açık hedefler ortanca 1–31 ms.

Denendi: hedef kapalıyken ona en yakın boş nokta aranınca kısa yollarda ortanca 55–64 ms yerine 4 ms, 30 mm'lik yollarda 126–141 ms yerine 15–23 ms oldu. 360 denemenin 353'ünde yol aynı noktada bitti, kalanında en çok 0,4 mm uzakta. En yakın boş noktaya da ulaşılamıyorsa deneme yavaşladı (30 mm'de 230–396 ms); arama bu durumda bir kez yapılıp bırakılmalı.

**Düzeltildi (22 Aralık).** Kapalı hedefte arama, hedefe en yakın boş noktaya gidiyor. 150 rastgele yolun hepsi eskisiyle aynı noktada ve aynı uzunlukta bitti; kapalı hedefte ortanca 14 ms yerine 0,8 ms, en çok 45 ms yerine 6 ms.

### B36. Eskiz çözücüsü sürüklerken gereksiz iş yapıyor (P2, Doğrulandı + Kodda)

Eskizde nokta sürüklenirken her fare hareketinde bütün eskiz çözülüyor (`Modeling/SketchEditorWindow.cs:767`). Türev tablosu tek tek oynatılarak ve bütün noktalar için dolduruluyor, oysa her kısıt birkaç noktaya bağlı. Ardından gereksiz kısıtlar aranıyor (`Modeling/SketchConstraints.cs:871`); sürüklerken bu sonuca bakılmıyor. 320 çizgide bu parça sürenin üçte biri.

Yapılacak: sürüklerken gereksiz kısıt araması atlansın, türevler yalnız ilgili noktalar için hesaplansın. Çelişki açıklaması 74 kısıtta 0,9 s sürüyor; arka planda yapılmalı.

**Düzeltildi (22 Aralık).** B34'ün çözücüsüyle birlikte; sürüklerken serbestlik ve yinelenen kısıt aranmıyor. 160 çizgide 67 ms yerine 2,3 ms, 320 çizgide 444 ms yerine 7 ms, sonuç bit bit aynı. Çelişki açıklaması 40 çizgide 159 yerine 38 ms, sınırı 80 yerine 150 kısıt.

### B37. Geri alma her adımda bütün projeyi iki kez yazıya çeviriyor (P2, Doğrulandı + Kodda)

`Workspace.Edit` (`Shell/Workspace.cs:731`) ve `BeginChange` (satır 661) aynı değişiklikte bütün projeyi ayrı ayrı JSON'a çeviriyor. Geçmiş 200 adıma kadar bu yazıların tamamını tutuyor (`Shell/ChangeHistory.cs:13`). Dolgulu 400 parçalık kartta bir adım 4,7 MB, 100 adım 366 MB. Bunun çoğu hesaplanan bakır dolgusu; dolgu olmadan adım 0,7 MB.

Yapılacak: yazı bir kez üretilsin, dolgu geçmişe yazılmasın. Yetmezse sıkıştırılsın: aynı adım 6 ms'de 0,2 MB'a iniyor.

**Düzeltildi (22 Aralık).** Yazı bir kez üretiliyor ve yanda sıkıştırılıyor (`PackedText`); dolgu geçmişte kalıyor, geri alınan kart dolgusuyla geliyor. İki yüzü dolgulu 400 parçalık kartta bir adım 1356 KB yerine 213 KB, beklenen süre 0,03 ms. Dünyanın geçmişi de öyle.

### B38. Her çizimde baştan yapılan işler (P2, Doğrulandı + Kodda)

- **Şema:** `IsConnectionPointCached` (`Editor/SchematicCanvas.cs:793`) adına rağmen sonucu saklamıyor. Her uç için bütün kablo, etiket ve parçalar geziliyor. Noktalar bir kez toplanınca 800 parçada 47–64 ms yerine 0,9 ms sürdü, boşta uç sayısı aynı.
- **PCB:** bağlanmamış ağ çizgileri her çizimde baştan hesaplanıyor (`Pcb/BoardCanvas.Rendering.cs:377`). 1600 parçada 10 ms; kart değişmediyse saklanan sonuç yeter.

**Düzeltildi (22 Aralık).** Şemanın noktaları çizim başına bir kez toplanıyor (`Design/ConnectionPoints.cs`); bağlanmamış ağ çizgileri kart değişince hesaplanıyor (`BoardConnectivity.Stamp`). Denetimi: `RedrawCacheTests`.

### B39. Kalan küçük işler (P3, Doğrulandı)

- **AC analizi** her frekansta dolu matris çözüyor; geçici analizde seyrek çözücü zaten var. 800 düğüm: 0,3–0,4 s.
- **Yumuşak taşıma** (16.000 nokta: 0,33 s), **nokta birleştirme** (32.000 yüz: 77 ms), **FBD** (1600 blok: 0,18 s) ve **kart karşılaştırma** (3200 parça: 0,2 s) kareye yakın büyüyor. Bugünkü boyutlarda acil değil; B31'deki büyüme testine eklenmeli.

**Düzeltildi (22 Aralık).** AC ve gürültü analizi seyrek çözücüye geçti: eleme sırası bir kez seçiliyor (800 düğümde 60 ms), her frekans 26 ms yerine 0,2 ms; kazançlar on haneye kadar aynı. Yumuşak taşıma en yakın noktayı bir ağaçta buluyor, blok şeması ve kart karşılaştırması aramalarını bir kez diziliyor, birleşen yüzler tek geçişte ayıklanıyor. Altısı da büyüme testinde.

### Düzeltmelerin denetimi ve üçüncü tur (B40–B45)

23 Aralık'ta `main` ed4246f4 üzerinde. Önce eski bulgular aynı deneylerle yinelendi, sonra yeni eklenen yerler tarandı. Studio yalnız okundu; "denendi" yazan düzeltmeler depo dışındaki bir kopyada sınandı.

**Tutan düzeltmeler.**

| İş | Önce | Şimdi |
| --- | --- | --- |
| Bağlı parça sürüklemek, 60 parça (B34) | 3,8 s | 91 ms |
| Şemayı düzenlemek | 891 ms | 3,2 ms |
| Desen, 1600 parça | 5,0 s | 24 ms |
| Dünyaya 1000 parça eklemek | 3,1 s | 55 ms |
| PCB denetimi, 400 parça | 1,3 s | 65 ms |
| Otomatik yerleştirme, 384 parça | 3,4 s | 0,26 s |
| Eskiz çözümü, 128 öğe | 386 ms | 3,8 ms |
| Geri alma geçmişi, 400 parça, 100 adım (B37) | 471 MB | 25 MB |
| Kopyalanan kutunun kapağı (B32) | asıl kutuya vidalı | kendi kutusunda |

**Sorun çıkmayan yerler.**

- 51 yerleşik örneğin 50'si 2 saniyelik koşuda çıkış kodu 0 ile, arızasız bitti. 51'incisi Kızaran tel: tel örneğin konusu gereği eriyor ve koşu bunu arıza sayıyor (çıkış kodu 5).
- 49 hazır dünya iki kez koşunca, adımlar bölününce ve kaydedilip açılınca bit bit aynı.
- Montajlara bölünebilen 39 hazır dünyanın 37'si bölünmüşken de aynı koşuyor (en büyük fark 0,01 mm); iki roket ayrılıyor (B42).
- API 253 yöntemde 6.084 hatalı çağrının hiçbirinde iç hata vermedi, takılmadı.
- Katı birleştirme ve çıkarma 17.410 rastgele çiftte doğru hacmi verdi.

### B40. Davranış ve kendine özgü hava ayarı parçayı izlemiyor (P1, Doğrulandı + Kodda)

Bir parçaya bağlanan davranış (`Sdk.Behaviors`) ve o parçaya özgü hava ayarı (`Sdk.ObjectAero`) dünyanın ayrı bir listesinde, parçanın kimliğiyle duruyor. Parçayı kopyalayan ve silen kod bu iki listeye bakmıyor (`Sandbox/WorldFragment.cs`, `Sandbox/WorldDocument.cs:1070`).

| İşlem | Sonuç |
| --- | --- |
| Havada duran plakayı kopyala (Ctrl+C/V, Çoğalt, Desen) | Asıl 0,301 m'de duruyor, kopya yere düşüyor |
| Kendine özgü hava ayarı olan topu kopyala | 0,5 s'de asıl top 1,49 m'ye, kopya 0,72 m'ye iniyor |
| Kes, yapıştır | Davranış kayboluyor |
| Sil, sonra yeni kutu ekle | Yeni kutu silinenin kimliğini alıyor ve **33 cm'de havada asılı kalıyor** |
| "Mıknatıs"ın adını değiştir | Çekilen top artık çekilmiyor |

Hiçbirinde uyarı yok. Silinen parçanın kimliği yeniden verildiği için (`NextId`, satır 865) sahipsiz kalan ayar ilgisiz bir parçaya geçiyor.

Yapılacak:

- Kopyalama iki listeyi de taşısın, kimlikleri `WorldReferences` içinde yenilesin (B32'nin düzeltildiği yer).
- Silme iki listeyi de temizlesin.
- Davranışın hedefi ad yerine kimlikle tutulsun; eski dosyada ad okunup kimliğe çevrilsin. Hidrolik silindirin `unit` alanı da adla bağlı: ünitenin adı değişince silindir bir uyarıyla kendi varsayılan basıncına dönüyor.

**Bitti ölçütü:** her davranış ve hava ayarı için kopya asılla aynı yolu izler; silinen parçanın kimliğini alan yeni parça hiçbir şey devralmaz; ad değiştirmek çalışmayı değiştirmez.

**Düzeltildi (23 Aralık).** Bir parçaya ait olup dünyanın bir listesinde duran her şey tek yerden taşınıyor (`Sandbox/WorldBelongings.cs`): davranışlar (betiği ve eklentisiyle), hava ayarı, zamanlı yük, sensör, malzeme, sürtünme çifti; yalnız o parçaya etki eden bir kuvvet alanı kopyaya da etki ediyor. Kopya asılla aynı yolu izliyor (son basamağa kadar). Silme bu listelerin hepsini ve parçayı gösteren her ayarı temizliyor; daha önce silinmiş parçalardan dosyada kalanlar dosya açılırken atılıyor. Davranışın hedefi denetçide listeden seçiliyor ve kimlikle saklanıyor; adla yazılmış olanlar da çalışıyor ve ad değişince onlar da değişiyor (silindirin hidrolik ünitesi de). Eklenti ve betikler ayarlarının ne gösterdiğini `[Parameter(Means = …)]` ile söyleyebiliyor. `WorldBelongingsTests` dünyanın her listesini sayıyor: yeni bir liste eklenirse ya taşınanlara ya dünyanın kendisine yazılması gerekiyor.

### B41. Dünyaya konan montaj malzemesini, davranışını, yükünü ve sensörünü kaybediyor (P1, Doğrulandı + Kodda)

`WorldRobots.CopyIn` (`Sandbox/WorldRobots.cs:645`), montajı dünyaya koyarken ve yenilerken parçaları, eklemleri, kabloları ve kartları taşıyor; altı şeyi taşımıyor: davranışlar, hava ayarları, zamanlı yükler, sensörler, proje malzemeleri ve sürtünme çiftleri. Her birinden bir tane olan montaj dünyaya hiçbiri olmadan geliyor.

En ağır sonucu malzemede. Projenin kendi malzemesinden yapılmış bir blok montajda 7,000 kg. Dünyaya konunca aynı oturumda yine 7,000 kg, çünkü malzeme tablosu bellekte duruyor (B43). **Program kapatılıp açılınca 1,240 kg** ve uyarı yok. `WorldFragment` ile yapıştırınca yük, sensör ve malzeme geliyor; iki yol aynı işi ayrı ayrı yapıyor.

Yapılacak: `CopyIn` da `WorldFragment`'ı kullansın. Aynı adlı ama değeri farklı bir malzeme gelirse kullanıcıya sorulsun ya da ad ayrılsın. Bilinmeyen malzeme adı dünya açılırken uyarı versin.

**Bitti ölçütü:** montaj tek başına ve dünyada, program yeniden açıldıktan sonra da aynı kütleyle ve aynı yolda koşar; montajın her listesi için bir test bunu sınar.

**Düzeltildi (23 Aralık).** `CopyIn` artık yapıştırmanın kodunu kullanıyor. Her listeden bir tanesi olan bir montaj dünyaya 0°, 37° ve 90° döndürülerek kondu, dünya kaydedilip açıldı: bütün parçalar tek başına koştuğu yerin 1 µm'den yakınında, kütleler aynı. Dünya eksenindeki itişler, yayların sabit uçları ve alanlar montajla birlikte dönüyor. Yenilenen montajda her biri bir kez duruyor, dünyada eklenenler kalıyor. Aynı adlı ama değeri farklı malzeme kendi adını alıyor ("Ağır karışım 2"). Bilinmeyen malzeme koşunun başında ve `project.validate`'te söyleniyor.

### B42. Tam dik duran parça döndürülünce yanlış yöne bakıyor (P1, Doğrulandı + Kodda)

Parçanın yönü üç açıyla saklanıyor. Dönme hesabı yapılıp açıya geri çevrilirken (`Quat.ToEuler`, `Mechanics/Math3D.cs:121`) eğim tam ±90° ise öteki iki açı belirsiz kalıyor ve yuvarlama artıklarından hesaplanıyor. 90°'den milyarda bir derece ayrılınca sonuç doğru; tam 90°'de rastgele 20.000 yönün hepsi yanlış, en çok 180°. Kullanıcı açıyı elle 90 yazdığında ya da parçayı 90°'ye oturttuğunda tam bu değer oluşuyor.

| Kendi ekseninde 15°'lik adımlarla döndürülen araç | Yanlış yöne bakan parça | En büyük hata |
| --- | --- | --- |
| Su roketi | 115 parça yerleşiminin 64'ü | 165° (kanatçık) |
| Katı yakıtlı roket | 184'ün 59'u | 165° (kanatçık) |
| Planör | 276'nın 60'ı | 98° (kuyruk borusu) |
| PS5 uçağı | 552'nin 80'i | 98° (kuyruk borusu) |
| Araba, mini drone, çizgi izleyen | 0 | – |

Döndürülen su roketinin kanatçıkları şişeye 3 mm'ye kadar giriyor ve roket yana 1,3–2,5 m sapıyor (0° döndürmek bile yetiyor); hiç döndürülmemişi düz çıkıyor. Aynı yol `RotateAssembly` ile döndürme aracında, desende, montaj bağında (dik duran bir parça bağlanınca gereksiz yere 60°'ye kadar dönüyor) ve montajı dünyaya koyarken kullanılıyor.

**İki roket şablonunun montaja bölünememesinin** (`TemplateProject.Unsplit`) bir nedeni de bu. Su roketinde başka fark yok. Katı yakıtlı rokette ikinci neden, ateşleyiciyi gösteren `igniter` bağının iki montaj arasında kaybolması; bölünmüş roket bu yüzden hiç ateşlenmiyor.

Yapılacak: eğim ±90° iken dönme tek açıya yazılsın (yuvarlanma 0, sapma öteki iki matris öğesinden). Denendi: aynı 20.000 yönde en büyük hata 0,000003°, öteki 200.000 rastgele yönde bugünkü sayılardan farkı 1e-11°'nin altında.

**Bitti ölçütü:** her hazır dünya kendi ekseninde döndürülünce parçaları birbirine göre yerinde kalır; su roketi `Unsplit` listesinden çıkar.

**Düzeltildi (23 Aralık).** Denenen çözüm uygulandı. Aynı hata su altı robotunun motorlarında da vardı. Hazır dünyaların hepsi 15°'lik adımlarla döndürülünce biçimini koruyor (`RotateAssemblyTests`). Döndürülmeden konan montajın açılarına hiç dokunulmuyor: mecanum aracı bölünmüşken son basamaktaki farktan 4 mm ayrılıyordu. İki roket ve fabrika hücresi de artık bölünüyor, `Unsplit` listesi kalktı: 49 şablonun hepsi bölünmüşken aynı koşuyor (en büyük fark 0 mm).

### B43. Proje malzemesinin yoğunluğu titreşim ve ısı hesabına girmiyor (P2, Doğrulandı + Kodda)

`ProjectMaterial.ToStructural` (`Analysis/Fem/ProjectMaterial.cs:67`) esneklik, akma, ısı iletimi ve ötekileri aktarıyor, **yoğunluğu aktarmıyor**; temel malzemeninki kalıyor. Gövdenin kütlesi doğru yoğunluğu kullanıyor, bu yüzden fark ancak analizde ortaya çıkıyor.

200 × 20 × 10 mm çubukta ilk doğal frekans 1240 kg/m³ ile 68,2 Hz, 7000 kg/m³ ile yine 68,2 Hz; olması gereken 28,7 Hz. Koda göre aynı yoğunluk ısınma hızında, kumaşta, darbede ve ses hesabında da kullanılıyor.

İkinci sorun: malzeme tablosu (`UserMaterials`) adla ve bütün program için tek. API'de iki oturum aynı adlı ama farklı değerli malzeme kullanınca sonuncusu ötekini değiştiriyor: ilk oturumun çubuğu 68,2 Hz iken ikincisi açılınca 304,9 Hz oldu. Koddaki açıklama bu durumu biliyor; çözümü açık.

Yapılacak: yoğunluk da aktarılsın; tablo açık dünyaya ya da oturuma bağlansın.

**Bitti ölçütü:** bir malzemenin her alanı değiştirilince onu kullanan her hesap değişir ve bunu bir test alan alan sayar; iki oturum birbirinin sonucunu değiştirmez.

**Düzeltildi (23 Aralık).** Kendi malzemesinin yoğunluğu her analize giriyor: aynı çubukta frekans 7000 kg/m³ ile 28,7 Hz. Her oturum, koşu ve analiz kendi dünyasının malzemesini kullanıyor. `ProjectMaterialTests` ve `ApiMaterialsTests` burada da geçti.

### B44. Otuz ikiden çok temasla yük çeken araç yerinde patinaj yapıyor (P2, Doğrulandı + Kodda)

`ec86178b`'den beri eklemle bağlı her şey temaslarıyla birlikte çözülüyor. Birlikte çözmenin üç sınırı var: sürtünme için 21, yük için 32 temas (`PhysicsScene.ChainRows.cs:23`), bir zincirde 16 gövde (`PhysicsScene.ChainAnswers.cs:24`). Sınır aşılınca temaslar tek tek çözülüyor ve tekerleğin çekişi yüke ulaşmadan sönüyor. Koşu bunu bildirmiyor.

Arabaya menteşeyle bağlı, yerde kayan 33 g'lık kutular takıldı (kutu başına 4 temas), 1,1 s sonunda:

| Kutu | `e1498cc8` (önce) | `ed4246f4` | Sınırlar 72'ye çıkarılınca (denendi) |
| --- | --- | --- | --- |
| 5 | – | 693 mm | 693 mm |
| 6 | 660 mm | 518 mm | 688 mm |
| 7 | – | 313 mm | 681 mm |
| 8 | 634 mm | **0 mm**, tekerlek 20 rad/s dönüyor | 675 mm |
| 12 | 560 mm | **0 mm** | 650 mm |
| 16 | 462 mm | **0 mm** | **0 mm** |

Sekiz kutuda sürtünme toplam 0,4 N; araba bunu rahat çekmeli. Maliyet de artıyor: 12 kutuda katı cisimler dört çekirdekte 508 → 3.096 ms/s, yani gerçek zamandan üç kat yavaş.

- **Kapsamı dar.** Aynı deney kendi tekerlekleri üzerinde dönen römorklarla yapılınca yeni sürüm eskisinden iyi: 3 ve daha çok römorkta eskisi geri gidiyor ya da yolun yarısında kalıyordu, yenisi çekiyor. Aynı kutular bilinen bir kuvvetle çekilince 1–20 kutunun hepsinde sonuç elle hesaplananla aynı.
- **Hazır dünyalar:** 26'sında zincir başına temas sayıldı; yalnız mecanum aracı sınırı aşıyor (38), ötekiler en çok 20. Mecanum eskisi gibi 3 saniyede 1,93 m yana gidiyor, ama bu sırada 1 mm yerine 33 mm öne kayıyor ve 2° dönüyor. Sınır büyütülünce kayma azalmıyor (87 mm), yani nedeni sınır değil.
- **Sınırı yalnız büyütmek çözüm değil:** 16 kutu öyle de yürümüyor, demek ki orada ikinci bir neden var. Tekerlekli 6 römorkta da tek çekirdekte bir saniyenin hesabı 18 saniyeye çıkıyor.
- 4 kutuda kalkış da gecikiyor (588 mm, `ec86178b`'de 704 mm); sınırların altında olduğu için nedeni ayrı.

Yapılacak: bir yüzün köşeleri ayrı temas olarak değil tek yüz olarak sayılsın (8 kutu 32 değil 8 temas sayılır; denenmedi). Sınır yine aşılırsa koşu bunu bir uyarıyla söylesin.

**Bitti ölçütü:** yukarıdaki tabloda 1–24 kutunun hepsi, çekiş sürtünmeyi aştığı sürece yürür; süre kutu sayısıyla orantılı kalır.

**Kısmen düzeldi (23 Aralık, `96f552b6`).** Aynı deneyde 5, 6 ve 7 kutu artık 700, 694 ve 688 mm gidiyor (eskiden 693, 518, 313) ve hesap gerçek zamana yakın. **8, 12, 16 ve 24 kutuda araba hâlâ 0 mm gidiyor**, tekerlekler 21 rad/s dönüyor. Yeni `TowingTests` 24 bloğa kadar geçiyor, çünkü orada sade bir araba blokları küresel mafsallı kısa bir okla çekiyor; hazır araba örneği ve menteşeyle bağlı kutular teste girmeli. Sınırlar kodda aynı duruyor (`MostGrips` 21, `MostLoads` 32).

### B45. STEP yazma, katı işlemleri ve kalan küçük işler (P3, Doğrulandı)

- **Küre ve halka içeren parçayı STEP'e yazmak yavaşladı.** 12.800 yüzlü küre 0,22 s yerine 3,8 s, 3.200 yüzlü 70 ms yerine 1,3 s; dosya aynı. Sürenin %83'ü `StepSweeps.FindRamps` içinde (`Formats/StepSweeps.cs:243`): sarmal yüzey araması küre tanınmadan önce çalışıyor ve deneme sınırı yalnız başarılı denemeleri sayıyor. Başarısız denemeler de sayılsın ya da küre önce tanınsın.
- **Katı birleştirmede yüzler birbirinden milyonda bir ile yüzde bir milimetre arasında kayık ise** 10.846 çiftin 5'inde sonuç bozuk çıkıyor (açık kenar ya da yanlış hacim). Örnek: 15 mm yarıçaplı altıgen silindir ile 5 mm'lik küre, 0,000017 mm kayık. İşlemden sonra hacim ve kapalılık denetlensin, tutmazsa parçalar biraz kaydırılıp yinelensin.
- **Kareye yakın büyüyen ama bugün küçük kalanlar:** bütün parçaları silmek (3200 parça 0,11 s), elektrik kuralı denetimi (1600 parça 0,15 s), büyük eskizi baştan kurmak (320 çizgi 0,22 s), parça belgesine teker teker şekil eklemek (3200 şekil 1,8 s). Büyüme testine eklenmeli.
- **`main`'deki son beş tam CI koşusunun beşi de kırmızı.** Son ikisinde düşen tek test `SolverAllocationTests.TheHeatAndLiquidStepsMakeLittleGarbage`: sıvı adımı saniyede 4 MB'tan az bellek ayırmalı, burada da 4,3 MB ölçüldü. Fark küçük, ama kırmızı kalan bir koşu yeni bir hatayı gizler.

**Kısmen düzeldi (23 Aralık).** 12.800 yüzlü kürenin STEP'e yazılması aynı ölçümde 5,4 s'den 0,8 s'ye indi. Yüzleri çok az kayık katılarda bozuk sonuç 7.856 çiftte 4 iken 8.520 çiftte 0. Elektrik kuralı denetimi ve toplu silme büyüme testine girdi. `main`'in CI'ı yeşil. Kalanlar:

- Büyük eskizi baştan kurmak ve parça belgesine teker teker şekil eklemek (bu turda ölçülmedi).
- Sıvı adımının bellek testi `941b2683` ile burada da geçiyor.
- `BoardFractureTests.WhatBrokeABoardFollowsItDownAndDoesNotGrindIt` şansa bağlı. Kırılan kartın bir parçası 10 başlangıçtan 1'inde bir an için zemine gömülüyor: `ed4246f4`'te 26,7 mm, `987d66be`'de 15,2 mm. Test dört başlangıç deniyor, bu makinede yeni sürümde biri buna denk geliyor.

### Dördüncü tur: kopan bağlar ve küçük düzenleyiciler (B46–B51)

23 Aralık'ta aynı `main` (ed4246f4) üzerinde. B40'taki hatanın benzerleri arandı: bir şey kopyalanınca, silinince, adı ya da biçimi değişince ona bağlı olan ne kopuyor? Çekirdekteki 74 kopyalama işlevi her alanı doldurulmuş nesnelerle denendi. 62'si her şeyi taşıyor. Kalan 12'nin kullanıcıyı etkilediği görülen tek kaybı B48'deki kart adı. Studio yalnız okundu.

### B46. Parça değişince dayanım analizi başka yüzeyleri tutuyor ve yüklüyor (P1, Doğrulandı + Kodda)

Dayanım çalışması, tutulan ve yüklenen yüzeyleri ağdaki sıra numarasıyla saklıyor (`Analysis/Studies/PartStudy.cs`, `StudyFixture.Faces`; `StudyLoads.cs`, `StudyLoad.Faces`). Parçaya bir işlem eklenince yüzeyler yeniden sıralanıyor, numara başka bir yüzeyi gösteriyor. Ön denetim yalnız numaranın var olup olmadığına bakıyor.

100 × 20 × 10 mm çelik çubuk, bir ucundan tutulu, öteki ucunda aşağı 100 N. Uzun bir kenara 2 mm pah kırılınca:

| | Tutulan | Yüklenen | En büyük gerilme | Sehim | Güvenlik |
| --- | --- | --- | --- | --- | --- |
| Kayıtlı çalışma | alt yüz | yan yüz | 0,39 MPa | 0,00001 mm | 600 |
| Yüzeyler yeniden seçilince | sol uç | sağ uç | 32,4 MPa | 0,103 mm | 7,2 |

Program "hazır" diyor ve uyarı vermiyor. Aynı kutuda 11 ayrı değişiklik (boy, delik, pah, kesme, ekleme, nervür) denendi: altı yüzün toplam 66 takibinden 27'si doğru kaldı, 37'si başka yüze geçti, 2'si yüzün yalnız bir parçasını gösterdi. Parçaya boyanan esnek bölgeler (`ModelObject.Regions`) de yüz numarasıyla duruyor; onlarda aynı kayma beklenir (Kodda).

**Denenen çözüm.** Yüzey numarayla değil yeriyle saklansın: düzlemi ve çevresi. Değişiklikten sonra o düzlemde, o çevrenin içinde kalan bütün yüzler bulunur. Aynı 66 takipte 64 doğru, 2 "bulunamadı", 0 yanlış; pahlı çubuk 32,4 MPa veriyor. Bulunamayan iki yüz, boyu uzatılan çubuğun uçları. Orada bugünkü numara doğru; işlem ağacı değişmemişse numara kullanılabilir. Silindir gibi eğri yüzeyler bu denemede yoktu.

- Bulunamayan yüzey için çalışma çözülmesin, hangi sabitlemenin ya da yükün yüzeyini kaybettiği yazılsın.
- Bir yüzey bulunup parçalara ayrılmışsa hepsi alınsın.

**Bitti ölçütü:** 11 değişikliğin hepsinde kayıtlı çalışma, yüzeyler elle yeniden seçilmiş gibi aynı sonucu verir ya da açıkça "yüzey bulunamadı" der.

**Düzeltildi (23 Aralık).** Seçilen yüzeyler numaralarının yanında kendileriyle de saklanıyor (`Modeling/PickedSurface.cs`) ve parçadaki her değişiklikten sonra yerinde aranıyor; yalnız ölçü değiştiyse numara geçerli, taşınan düz yüzey kendi doğrultusunda bulunuyor. 66 takibin 66'sı elle yeniden seçilenle aynı (28'inde numara değişmişti). Pahlı çubukta kayıtlı çalışma ile elle seçilen aynı sonucu veriyor: 30,8 MPa ve 0,102 mm (4 mm elemanla). Delik duvarı gibi eğri yüzeyler de izleniyor: enine ikinci bir delikten sonra bütün parçaları alınıyor. Kesilip giden yüzey "1. yükün yüzeyi parçada bulunamadı" diye söyleniyor, çalışma çözülmüyor; kesik geri alınınca yüzey yeniden bulunuyor. Esnek bölgeler de aynı yoldan. Aynı işte: üstünde işlem olan simetrik parça aynalanınca delikleri aynalanmıyordu. Test: `PickedSurfaceTests`.

### B47. Yeniden numaralandırmak çizilmiş PCB'de kısa devre bırakıyor (P1, Doğrulandı + Kodda)

Etiketsiz bir hattın adı ilk pininden geliyor ("R3.A"). Numaralar kayınca "R3.A" bu kez komşu hattın adı oluyor. `BoardDocument.FollowRenamedNets` (`Pcb/Board.cs`, satır 1135) eski ad hâlâ kullanılıyorsa hattı değişmemiş sayıyor: bakır eski adla kalıyor, pedler yeni hatta geçiyor.

| İşlem (otomatik çizilmiş, hatasız kart) | Parça | Sonraki DRC |
| --- | --- | --- |
| Ortadan bir parça silip numaraları kapatmak | 12 | 49 hata, 32'si kısa devre |
| Aynısı | 24 | 125 hata, 85'i kısa devre |
| Sağdan sola çizilmiş devreyi soldan sağa numaralandırmak | 12 | 63 hata, 43'ü kısa devre |
| İki etiketin adını takas etmek | 6 | 12 hata, 8'i kısa devre |

PCB sayfası bu durumda bir şey sormuyor ve göstermiyor, çünkü silinen iz yok (`BoardChanges.Destructive`). Bütün hatları etiketli olan devrelerde numaralandırmak sorun çıkarmıyor: çizgi izleyen ve engelden kaçan robot projeleri temiz kaldı. Silinen parçanın yerine yenisini koyup numaralandırmak da temiz; sorun, numaralar kayınca başlıyor.

**Denenen çözüm.** Hattın adı pedlerine göre izlensin: eski hattın bütün pedleri tek bir hatta geçmişse, eski ad başka bir hatta kullanılsa bile bakır oraya taşınsın; sınıf atamaları da sırayla değil birlikte taşınsın. Depo dışındaki kopyada bu değişiklikle yukarıdaki dört işlemin hepsi 0 hata veriyor. Kart, netlist ve şemayla ilgili 488 çekirdek testi de değişiklikle ve değişikliksiz aynı sonucu verdi (450 geçti, 28 atlandı; düşen 10'u iki durumda da aynı ve deneme makinesinin ESP32 bağlayıcısından).

Adı değişen hattın arkasında kalanlar da taşınsın: rengi, fark çifti, uzunluk grubu ve kabul edilmiş DRC istisnaları. Bugün "N1"in adı "CLK" olunca yalnız hat sınıfı geliyor; fark çifti artık hiç denetlenmiyor ve kabul edilmiş uyarılar geri geliyor.

**Bitti ölçütü:** numaralandırma ve ad takası sonrasında DRC öncekiyle aynı; renk, fark çifti, grup ve istisnalar yeni adla duruyor.

**Düzeltildi (23 Aralık).** Denenen çözüm uygulandı (`Pcb/NetRenames.cs`): yol, via, dolgu, montaj deliği, hat sınıfı, renk, fark çifti, uzunluk grubu ve kabul edilmiş uyarılar hattı pedlerinden izliyor. Yukarıdaki dört işlemden sonra DRC öncekiyle aynı. PCB güncelleme önizlemesi de ad takasını silinen ve eklenen hat yerine ad değişikliği sayıyor. Test: `RenumberedBoardTests`.

### B48. Projenin ikinci kartı Montaj'a, dünyaya ve API'ye çıkmıyor (P2, Doğrulandı + Kodda)

Bir şema birden çok karta bölünebiliyor (`cok-kart`), ama ikinci kartı yalnız PCB sayfası biliyor.

- **Montaj:** örnekteki ön panel kartı (konnektör ve LED, 10 iz) Montaj'da kart olarak yok; LED ve konnektör ayrı parçalar olarak duruyor. Ana kart kart olarak geliyor. Dünya da aynı yoldan alıyor.
- **API:** `pcb.get`, `pcb.drc`, `pcb.gerber`, `pcb.edit` yalnız ana kartla çalışıyor (`ApiSession.Pcb.cs`). Sürüm karşılaştırması da yalnız ana kartı görüyor (`ProjectDiff.cs:227`).
- **Kart adı:** ikinci kart yeniden adlandırılamıyor ve silinemiyor. Yanlış yazılan bir ad listede kalıyor; adı düzeltmek için parçaları tek tek seçmek gerekiyor.
- **Yapıştırma:** ön paneldeki konnektörü kopyalayınca kopya ana karta gidiyor (`SchematicFragment.Copy`, `BoardName` taşınmıyor).
- **Demet:** iki ucunu parça adıyla tutuyor. J1'in adı J9 olunca demet kopuyor ve ERC iki hata veriyor. Numaralar yer değiştirirse demet sessizce başka konnektörlere geçebilir. Uçlar parçanın kimliğiyle (`Uid`) tutulsun.

**Bitti ölçütü:** İki Kart örneği Montaj'da iki kart ve aralarında bir demet olarak durur; API'de kart seçilebilir; kart yeniden adlandırılır ve silinir.

**Kısmen düzeldi (23 Aralık, `987d66be`).** API'nin PCB işlemleri `board` alıyor, Montaj her kartı ayrı nesne ve demeti kablo olarak gösteriyor, sürüm karşılaştırması bütün kartlara bakıyor, kopya kendi kartında kalıyor, demet ad değişince konnektörü izliyor. `ProjectBoardsTests` burada da geçti. Kalan: kartı yeniden adlandırmak ve silmek çekirdekte ve API'de var, **arayüzde düğmesi yok**.

### B49. Parçanın boyu değişince delik ve pah eski yerinde kalıyor (P2, Doğrulandı)

İşlemler parçanın ortasına göre sabit koordinatla duruyor.

| Değişiklik | Sonuç | Uyarı |
| --- | --- | --- |
| Uç yüzünde 10 mm derin M3 deliği olan çubuğu 100'den 160 mm'ye uzat | Delik yüzeyde değil, **çubuğun içinde kapalı bir boşluk** | yok |
| Aynı çubuğu 80 mm'ye kısalt | Delik yok oluyor | "Etkisiz: delik parçaya değmiyor." |
| Uca 10 mm uzaktaki M5 deliği, boy 160 | Uca uzaklığı 40 mm | yok |
| Uzun kenarı pahlı çubuğun enini ya da kalınlığını değiştir | Pah yok oluyor | "Kenar bulunamadı." |

Ölçüyle oynanan parametrik bir parçada kullanıcı deliğin yüzle, pahın kenarla gitmesini bekler. Yapılacak: delik ve pah, konulduğu yüzü ve kenarı bilsin (B46'daki yüzey takibi burada da işe yarar); delik yüze ve seçilen kenara uzaklığıyla tanımlansın. İlk adım olarak, parçanın içinde kapalı kalan delik uyarı versin.

**Bitti ölçütü:** dört satırda da delik yüzünde, pah kenarında kalır.

### B50. Küçük düzenleyicilerde sağ tık menüsü ve kopyala yapıştır yok (P2, Kodda)

Ana sayfaların sağ tık menüleri ortak bir düzende (`Shell/MenuOrder`: kes, kopyala, yapıştır, çoğalt, adlandır, sil). Ayrı pencerelerde çizim yapılan altı düzenleyicide bu menü hiç yok:

| Düzenleyici | Sağ tık menüsü | Kopyala, yapıştır | Çoklu seçim | Del tuşu | Geri al |
| --- | --- | --- | --- | --- | --- |
| HMI tasarımcısı | yok | yalnız Ctrl+D | yok | var | var |
| Merdiven | yok | yok | yok | **yok** | var |
| Blok diyagramı (FBD) | yok | yok | yok | var | var |
| Ölçüm grafiği | yok | yok | yok | var | var |
| Footprint | yok | yok | var | var | var |
| Eskiz | yok, sağ tuş kaydırıyor | yok, desen ve ayna var | var | var | var |
| *Yük zaman çizelgesi (karşılaştırma)* | *var* | *var* | *var* | *var* | *var* |

Öneri, işe yarama sırasıyla:

1. Altısına ortak menü ve ortak tuşlar. Eskizde sağ tuşla sürüklemek kaydırmaya devam etsin, sürüklemeden bırakınca menü açılsın.
2. **Merdiven:** basamağı ve hücreyi kopyala, yapıştır, çoğalt; Del hücreyi boşaltsın; oklar hücreler arasında gezsin. Aynı motor için on basamak yazmak bugün on kez elle kurmak demek.
3. **HMI:** çoklu seçim, hizala, eşit aralıkla dağıt, öne ve arkaya al, öğeyi başka ekrana kopyala.
4. **FBD ve ölçüm grafiği:** ikisi de `Analysis/NodeCanvas` kullanıyor; çoklu seçim ve kopyalama orada bir kez yazılınca ikisine de gelir.

**Bitti ölçütü:** altı düzenleyicide de sağ tık, seçili öğenin işlerini gösterir ve ana sayfalardaki tuşlar aynı işi yapar.

### B51. Ad değişince ve silince kopan öteki bağlar (P3, Doğrulandı + Kodda)

- **Kabul edilmiş ERC uyarıları** parçanın adıyla tutuluyor: R1'in adı R7 olunca kabul edilen iki uyarı geri geliyor, eskileri listede kalıyor (`Design/ErcPolicy.cs`). Parçanın kimliğiyle tutulsun.
- **Parça modelinin parametresi** yeniden adlandırılınca ona bağlı formüller kopuyor; program bunu yalnız söylüyor (`ModelPage.Panels.cs:1194`). Formüllerdeki ad da değişsin.
- **Silinen parçanın dayanım çalışması** belgede kalıyor. Kimlik yeniden verildiği için sonra eklenen parça bu çalışmayı devralıyor (`ModelDocument.NextId`).
- **Birlikte çoğaltılan ana parça ve çocuğu:** kopyanın çocuğu asıl parçaya bağlı kalıyor, kopya taşınınca gelmiyor (`ModelOps.Duplicate`). Ayna kopyası ve desen çocukları hiç almıyor.
- **PCB çizilirken geri al:** otomatik çizim sürerken Ctrl+Z'ye basılırsa sonuç atılıyor ve durum satırı "Otomatik rota çiziliyor…" yazısında kalıyor (`PcbPage.Lifecycle.cs`, `if (Board != board) return;`). Durum satırı sonucun atıldığını söylesin.

**Bitti ölçütü:** her satır için bir çekirdek testi ya da `--fault` denetimi.

### Beşinci tur: bugünkü ekranlar (B52–B56)

23 Aralık'ta aynı `main` (ed4246f4) üzerinde. Kılavuz için 22 Aralık'ta çekilen ekran görüntüleri tek tek incelendi, görülen her şey kaynakta doğrulandı. Görüntüde kuşkulu görünen ama kaynakta düzgün çıkan üç şey yazılmadı: duraklatınca durum satırı, Montaj ağacındaki besleme etiketleri (23 Aralık'ta düzeltilmiş) ve Parça'daki "G ile taşıyın" satırı (yalnız belge görüntüsünde).

### B52. Otomatik rota en iyi denemeyi değil sonuncuyu saklıyor, durdurulamıyor (P2, Doğrulandı + Kodda)

`AutoRouter.Route` (`Pcb/AutoLayout.cs`, satır 396) bağlantıları dört kez baştan çiziyor; her seferinde önce çizilemeyenleri deniyor. Sonunda hangi deneme iyiyse o değil, sonuncu kalıyor. Rastgele bağlanmış 9 kartta (5–8 entegre, 30–40 direnç, kart başına 92–135 bağlantı):

| | Çizilemeyen bağlantı, 9 kart toplam |
| --- | --- |
| Yalnız ilk deneme | 58 |
| **Bugün (dördüncü deneme)** | **86** |
| Dördünün en iyisi | 45 |

Bir kartta ilk deneme 1 bağlantıyı, sonuncusu 9 bağlantıyı açık bırakıyor. API'deki `route` da aynı yolu kullanıyor.

**Süre.** Kolay zincir devrede 192 parça 0,3 s. Sık bağlı kartta 36 parça 8 s, 48 parça 23 s, 72 parça 37 s. Bu sürede PCB sayfasının tuvali kapalı; ilerleme ve iptal yok, yalnız "Otomatik rota çiziliyor…" yazıyor. Sürenin yaklaşık yarısı hiç yol bulunamayan aramalara gidiyor ve her bağlantı için 13 MB bellek yeniden ayrılıyor.

**Denenen çözüm.** Depo dışındaki kopyada en iyi deneme saklandı: 8 kartta çizilemeyen 67'den 29'a indi. İlk iyileşmeyen denemede durmak süreyi 38 s'den 26 s'ye indiriyor, bir kartta 1 yerine 3 bağlantı açık kalıyor. Projenin 58 PCB testi bu değişiklikle geçiyor.

- En iyi deneme saklansın.
- Durum satırında ilerleme görünsün ("2. deneme, 84 / 104 bağlantı"). Durdur, o ana kadarki en iyi sonucu bıraksın.
- Arama dizileri bağlantılar arasında yeniden kullanılsın.

**Bitti ölçütü:** sonuç hiçbir kartta ilk denemeden kötü değil; uzun süren rota bir saniye içinde durdurulabiliyor.

**Düzeltildi (23 Aralık).** En iyi deneme saklanıyor (en az açık bağlantı, sonra en kısa yol ve en az via), durum satırında deneme ve çizilen bağlantı sayısı görünüyor, Durdur 10 ms içinde o ana kadarki en iyisini bırakıyor. Altı sık kartta açık bağlantı 22 → 9, 17 → 3, 35 → 18, 36 → 23, 76 → 35 ve 80 → 53; aramanın ayırdığı bellek 742 MB'tan 11 MB'a indi, süre aşağı yukarı aynı. API'de `route` deneme sayısını ve süre sınırını alıyor (`attempts`, `seconds`). Aynı işte bulunan: rota kendi hattının deliği üstüne via deliği açabiliyordu, artık açmıyor. Test: `AutoRouterTests`.

### B53. Boş panel dolu panel kadar yer kaplıyor (P2, Görüntüde + Kodda)

Yan yana yığılan paneller yüksekliği içeriğe bakmadan eşit bölüşüyor (`Shell/DockManager.cs`, `Weight = 1`).

- **Parça:** sağdaki üç panelin her biri 350 piksel. "Geçmiş" boşken bu yerin içinde tek satır var ("Özellik geçmişi yok"); aynı anda Parçalar'ın son satırı ve Özellikler'in Boyutlar'dan sonrası görünmüyor.
- **Dünya:** Palet'in üst yarısı sahne ağacı, alt yarısı ekleme listesi. Panel yarım yüksekliğe yerleştirilince ağaçta yalnız Güneş, Zemin, Yerçekimi ve Fizik adımı kalıyor; altı nesnenin hiçbiri görünmüyor.
- **Dünya'da başlık da yanıltıyor:** sahne ağacının panelinin adı "Palet".

Öneri:

1. İçeriği payından kısa olan panel içeriği kadar yer kaplasın, artan yer öteki panellere geçsin. Elle değiştirilen yükseklik korunsun.
2. Sahne ağacı kendi paneli olsun (**Sahne**), ekleme listesi ayrı panel (**Ekle**).
3. Ortam grubu ilk açılışta kapalı dursun; ağaç nesnelerle başlasın.

**Bitti ölçütü:** 1080p ekranda Parça sayfasında boş Geçmiş en çok 80 piksel; Servo kol örneğinde altı nesnenin hepsi kaydırmadan görünüyor.

### B54. Devre şablonlarının kapağından hangi devre olduğu anlaşılmıyor (P2, Görüntüde + Kodda)

Başlangıç sayfasındaki 18 devre şablonunun kapağı, devrenin parçalarını yere dağıtıp kabloyla bağlayan bir 3B sahne (`Shell/TemplateCovers.cs`). İkisi araç olarak tanınıyor (çizgi izleyen, engelden kaçan). Kalan 16'sında koyu zemine dağılmış küçük parçalar ve kablolar var, birbirinden ayırt edilmiyor:

| RC alçak geçiren filtre | NAND kapısı | Op-amp yükselteç |
| --- | --- | --- |
| ![RC filtre kapağı](../assets/covers/example-rc-filter.jpg) | ![NAND kapağı](../assets/covers/example-nand-logic.jpg) | ![Op-amp kapağı](../assets/covers/example-opamp-amp.jpg) |

Yeni kullanıcı ilk bunları görüyor. Devrenin kendisini çizen kod zaten var (`HomePage.Examples.cs`, `Picture`), ama yalnız ekran kartı kapağı çizemediğinde kullanılıyor.

Öneri: gövdesi olmayan devre şablonunun kapağı **şemasının çizimi** olsun, temanın renkleriyle. Araçlar ve dünyalar 3B kalsın. Site galerisi de aynı kapakları kullanır.

**Bitti ölçütü:** başlığı kapatılan kapağa bakan biri devrenin türünü söyleyebiliyor.

### B55. Aynı şeyin birkaç adı ve birkaç biçimi var (P3, Görüntüde + Kodda)

- **Parça sayfası** aynı 10 şeyi tek ekranda üç adla sayıyor: listede "10 parça", sayfanın alt satırında "Nesne 1/10", pencerenin alt satırında "10 gövde".
- **Net:** çevirisinde "net" geçen metinlerin 123'ünde "hat", 25'inde "ağ". PCB "Hatlar", DC tarama "Ağlar", sürüm karşılaştırması "Ağ değişti" diyor.
- **Güncel olmayan belge:** "eskide" (8 metin), "gerisinde" (9), "güncel değil" (3).
- **Konum alanı:** Dünya'da etiketsiz üç kutu ve "Dönme (°)"; Parça'da X, Y, Z harfli ve birimi içinde kutular ve "Döndürme". İkincisi hem daha açık hem bir satır kısa.
- **Birim:** PCB'nin Kart sekmesinde "Köşe yarıçapı (mm)" var, altındaki "Yeni kenar köşe yarıçapı" ve "Delik pedi Ø" birimsiz.

Öneri: kısa bir terim listesi (parça, nesne, gövde, hat, güncel değil) ve listeye uymayan metni yakalayan bir dil testi; konum ve dönüş için iki sayfada tek ortak alan.

**Bitti ölçütü:** terim testi CI'da; Dünya ve Parça aynı konum alanını kullanıyor.

### B56. Arayüzde kalan küçük işler (P3, Görüntüde + Kodda)

- **Olaylar dar panelde okunmuyor.** Saat, kaynak ve ileti yan yana; 300 piksellik panelde iletiye 80 piksel kalıyor ve bir cümle 5–6 satıra bölünüyor. Panel darken kaynak iletinin üstüne geçsin (`Simulation/EventLogView.cs`).
- **B14'ten kalan noktalı sayılar.** Besleme ve darbe olayları "4.76 V", "582.3 N" yazıyor (`SupplyMonitor.cs`, satır 218–223); 7 örnekte sayı içeren 17 olayın 5'i böyle. Ölçüm grafiğinde "kabul 0.5 … 1.5" yanında "0,912" duruyor.
- **İki alt satır.** Parça ve Kod sayfalarında sayfanın kendi durum satırı ile pencerenin durum satırı üst üste. Biri yeter.
- **Sürüm karşılaştırması** şemayı JSON satırları olarak yan yana gösteriyor. Üstteki özet iyi; altta iki şemanın çizimi olsun, eklenen ve çıkan parçalar renkle ayrılsın, metin ikinci sekmede kalsın.
- **İlk açılışta "34 yeni haber".** Yeni kurulan programda geçmişin tamamı okunmamış sayılıyor (`UpdateManager.IsUnread`). İlk açılışta yalnız kurulu sürümün haberi yeni sayılsın.
- **Kapanan render penceresi bellekte kalıyor.** Her pencere kendi 3B sahnesini kuruyor, sahne de program boyunca yaşayan `AppSettings.Changed` olayına bağlanıp hiç ayrılmıyor (`World/WorldScene.cs`, satır 174). Pencere açılıp kapandıkça sahneler birikir. Yalnız koddan okundu, bellek ölçülmedi.

**Bitti ölçütü:** her satır için bir arayüz testi ya da yeni ekran görüntüsü.

### Altıncı tur: üretime hazırlık ve İngilizce arayüz (B57–B60)

23 Aralık'ta aynı `main` (ed4246f4) üzerinde. PCB denetimi iki yoldan sınandı: temiz bir karta tek tek hata konup DRC'nin ne dediğine bakıldı; sonra 600 rastgele kartta bakır, programın kendi uzaklık hesabı kullanılmadan nokta nokta çizilip DRC ile karşılaştırıldı.

İyi haber: yol, ped, via ve dolgu arasındaki 366 kısa devrenin **hepsini** DRC buldu. Kaçanlar aşağıda.

### B57. Kendi ayak izi projeyle gitmiyor, parça karttan sessizce siliniyor (P1, Doğrulandı + Kodda)

PCB sayfasındaki "Footprint'i düzenle…" yeni ayak izini kullanıcı klasörüne kaydediyor, parçaya yalnız adını yazıyor (`PcbPage.xaml.cs`, `AssignFootprint`). Proje kaydedilirken gömülen şey kullanıcı parçaları (`LibraryManager.EmbedUsedParts`); ayak izleri gömülmüyor. SPICE modelinden içe aktarılan parça da ayak izinin yalnız adını taşıyor (`SpiceImportSession.cs`, satır 203).

Altı dirençli bir kartta R3'e kendi ayak izi atandı, proje kaydedildi ve ayak izini tanımayan ikinci bir süreçte açıldı:

| | Kendi bilgisayarında | Başka bilgisayarda |
| --- | --- | --- |
| Karttaki ped | 12 | **10** |
| Delik dosyasındaki delik | 12 | **10** |
| Proje denetimi | sorun yok | sorun yok |
| DRC | Geçti | **Geçti** |
| Bağlantı bütünlüğü | Geçti | **Geçti** |
| Gerber ve delik dosyaları | Geçti | **Geçti** |
| Malzeme listesi | 6 parça | 6 parça |

R3 malzeme listesinde duruyor ama kartta delikleri yok. Kart böyle sipariş edilirse parça takılamaz. Aynı şey bilgisayar değiştirince ya da kullanıcı klasörü silinince de olur.

- Kaydederken karttaki yerleşik olmayan her ayak izi projeye yazılsın, açarken oradan okunsun.
- Ayak izi bulunamayan parça sessizce atlanmasın: DRC'de hata, proje denetiminde "Eksik", tuvalde kesikli bir çerçeve ve parçanın adı.
- Projedeki eski kopya da yenilensin: `EmbedUsedParts` parça projede varsa ona dokunmuyor, sonradan düzeltilen parça karşı tarafa eski hâliyle gidiyor (koddan okundu).

**Bitti ölçütü:** kendi ayak izini kullanan proje, boş bir kullanıcı profilinde aynı Gerber dosyalarını veriyor; ayak izi silinince DRC hata veriyor.

**Düzeltildi (23 Aralık).** Proje dosyası kartlarındaki yerleşik olmayan ayak izlerini taşıyor (`library/footprints.json`; ek kartlar ve modüller de), uygulamadan da API'den de kaydedilince. Boş bir bilgisayarda açılan proje aynı Gerber ve delik dosyalarını üretiyor. O bilgisayarda aynı adla başka bir ayak izi varsa projedeki kendi adıyla (`AD@…`) kalıyor, ikisi karışmıyor. Kütüphanede sonradan değişen kullanıcı parçasının projedeki kopyası her kayıtta yenileniyor; SPICE'tan gelen parça ayak izini de taşıyor. Ayak izi yine de bulunamıyorsa parça karttan silinmiyor: yerinde kesik çizgili çerçeve ve adıyla duruyor, hatları korunuyor, proje denetimi hata veriyor ve üretim dosyası yazılmıyor. "HDR-1x6-BENIM" gibi yalnız başı yerleşik bir ada benzeyen ad da artık o yerleşik ayak izi sayılmıyor. Test: `ProjectFootprintTests`. Bu incelemenin deneyi de geçti: aynı proje ayak izini tanımayan süreçte 12 pedle açılıyor.

### B58. "Üretime hazır" denetiminin kaçırdıkları (P2, Doğrulandı + Kodda)

**Kaplamalı montaj deliği ile ped arası denetlenmiyor.** `Drc.cs` montaj deliğini yalnız yollarla karşılaştırıyor. 600 rastgele kartta montaj deliği ile ped arasında 309 kısa devre oluştu, 104'ü bildirilmedi. 13 kartta kısa devreye karşın listede tek hata yok; yalnız "Gövde çakışması" uyarısı var. Örnek: GND'ye bağlı 6 mm'lik delik R1'in N1 pedine değiyor, sonuç "0 hata, 2 uyarı". Kaplamasız delik pedin 0,05 mm yanına açılınca da yalnız bu uyarı çıkıyor.

**Vianın akımı denetlenmiyor.** 5 A geçen hatta yollar 5 mm, aradaki via 0,3 mm delikli: 0 hata. Aynı akım 0,3 mm yolda hata veriyor. 25 µm kaplamalı böyle bir via kaba hesapla 1–2 A taşır.

**Yapılamayacak katman dizilimi geçiyor.** Kart ayarları penceresi 12 katman ve 1,6 mm için "Yığın en az 1,72 mm" diyor ama Tamam'a izin veriyor; üretime hazırlık listesi 12 ve 20 katmanlı 1,6 mm kartı "Geçti" gösteriyor. Hesap zaten var (`BoardStackup.MinimumThickness`), yalnız pencerede kullanılıyor.

- Montaj deliği pedlerle, vialarla ve öteki deliklerle de karşılaştırılsın: kaplamalıysa hatların aralığı, kaplamasızsa delik aralığı kuralıyla. Depo dışındaki kopyada kaplamalı delik için denendi: aynı 600 kartta bildirilmeyen kısa devre kalmadı, projenin PCB testleri geçiyor (104 geçti, 2 atlandı).
- Akım denetimine via girsin (delik çevresi × kaplama kalınlığı; aynı yerdeki vialar akımı paylaşır).
- Katman dizilimi üretime hazırlık listesinde bir satır olsun.

**Bitti ölçütü:** rastgele kart karşılaştırması teste giriyor ve DRC'nin bildirmediği kısa devre sayısı 0.

**Düzeltildi (23 Aralık, `96f552b6`).** Aynı 600 kartta bildirilmeyen kısa devre 0. 3 A geçen hatta 0,3 mm delikli via hata veriyor (en çok 1,6 A), yan yana vialar akımı paylaşıyor. 12 ve 20 katmanlı 1,6 mm kart "Kaldı" gösteriyor. `main` aynı sırada dolgunun başka hattın üstüne binmesini de düzeltti; burada bağımsız çizimle önce 584 karttan 1'inde görülüyordu, şimdi 827 kartta yok.

### B59. İngilizce arayüzde Türkçe devre olayları (P2, Görüntüde + Doğrulandı)

"Design alternatives" penceresinin Failure sütununda aynı arızanın yarısı Türkçe: "Q1: Vds 70.0 V, anma değerinin (55 V) üstünde…", altında "Q1: drain-source avalanche breakdown at 70 V". Çekirdekteki olay metinleri uygulamanın kendi çeviricisinden geçirildi: devre elemanlarının en az 13 iletisi İngilizce pakette yok.

| Eleman | Türkçe kalan ileti |
| --- | --- |
| MOSFET | anma gerilimi, anma akımı, yeniden değerlerin içinde |
| Devre kesici, kaçak akım rölesi | manyetik atma, ısıl atma, kaçak akımla atma |
| Kontak ve röle | ark söndü, kontak aşındı, aralık delindi |
| Kopan tel | ark başladı, ark söndü |
| Adım motoru, pil | sargı yandı, pil soğukta tükendi |

Hepsinin İngilizcesi olayın içinde zaten var. Dünya sayfası paket bilmiyorsa onu gösteriyor (`WorldSession.Events.cs`, `TextOf`); Devre sayfası (`SimulationSession.cs`, satır 651) ve alternatif karşılaştırması (`VariantComparison.cs`, satır 94 ve 159) göstermiyor.

Öneri: `TextOf` ortak olsun, bütün sayfalar onu kullansın.

**Bitti ölçütü:** İngilizcede çevirisi olmayan olay metni bırakmayan bir dil testi.

### B60. Pencerelerde düğme sırası ve küçük tutarsızlıklar (P3, Görüntüde + Kodda)

- **Onay ve vazgeçme düğmelerinin yeri değişiyor.** Dokuz pencerede önce onay ("Oluştur, Vazgeç"), bütün PCB pencerelerinde, ayak izi düzenleyicisinde ve modül kaydında önce Vazgeç. Alışkanlıkla sağdakine basan biri bir pencerede onaylar, ötekinde vazgeçer. Windows'ta yaygın sıra önce onay; tek bir ortak düğme satırı kullanılsın.
- **Aynı düğme iki adla:** 15 yerde "Vazgeç", 4 yerde "İptal".
- **Tasarım alternatifleri:** pencerenin asıl işi olan Karşılaştır en silik düğme, Seç ise her satırda beyaz. Karşılaştır öne çıksın, Seç sıradan düğme olsun. "Kartların kodunu da çalıştır" onay kutusu da öteki sayfalardaki gibi anahtar olsun.
- **Kart ayarları:** üretici listesi "None (the board's" diye kesiliyor. "Via ring" ve "Via hole to hole" 0 gösteriyor; anlamı "öteki kuralla aynı". 0 yerine geçerli değer soluk yazılsın.
- **PCB sayfasının alt satırı şemayı sayıyor:** kartta 6 parça varken "13 parts · 12 wires" yazıyor (`MainWindow.xaml.cs`, satır 569). Kartın parça, yol ve via sayısı yazılsın.
- **İngilizce özetlerde tekil adlar:** "Part 9", "Wire 5", "Net 25". Çoğul olmalı.

**Bitti ölçütü:** düğme sırasını denetleyen bir arayüz testi; öteki satırlar için yeni ekran görüntüsü.

### Yedinci tur: kod dosyaları, görünürlük ve klavye (B61–B64)

23 Aralık'ta aynı `main` (ed4246f4) üzerinde. Renkler kaynaktaki tema tanımlarından hesaplandı, öteki bulgular koddan okundu. [Erişilebilirlik sayfasında](ERISILEBILIRLIK.md) zaten yazılı eksikler (Windows Yüksek Karşıtlık, hareketi azaltma, ekran okuyucunun göremediği tuvaller) burada yinelenmedi.

### B61. Kod sayfası diskteki dosyayı sormadan eziyor (P1, Kodda)

Kılavuz diskteki bir klasörün, örneğin Arduino IDE çiziminin, Kod sayfasında açılabileceğini söylüyor. Böyle bir dosyada yazma durduktan 0,4 saniye sonra bütün metin diske yazılıyor (`CodePage.xaml.cs`, `OnTextChanged` ve `FlushDisk`).

- **Dışarıdaki değişiklik kayboluyor.** Dosyanın açıldıktan sonra değişip değişmediğine bakılmıyor ve klasör izlenmiyor. Aynı dosyayı VS Code'da ya da Arduino IDE'de değiştirip Studio'da tek harf yazmak, öteki düzenleyicide yapılanı siler. `git pull` için de aynı.
- **Yarım dosya kalabilir.** Dosya yerinde yazılıyor. Yazma sırasında program kapanırsa ya da disk dolarsa kullanıcının kodu yarım kalır. Ayarlar için bunu önleyen yazma zaten var (`Shell/SafeFile.cs`), kod dosyasında kullanılmıyor.
- **Kılavuz başka şey söylüyor:** "Diskteki dosyalarda **Ctrl+S** kaydeder." Denemek için bir satır değiştirip kaydetmeden kapatan biri dosyasının değiştiğini bilmez.
- **Satır sonları karışıyor.** Enter `\n` ekliyor; dosya `\r\n` kullanıyorsa yeni satırlar farklı sonla biter.
- **Silme kalıcı.** Kod sayfasında silinen dosya ve klasör geri dönüşüm kutusuna gitmiyor (`CodeWorkspace.cs`, satır 316). Proje gezgininde gidiyor.

Öneri:

1. Diskteki dosya yalnız Ctrl+S ile ve derlerken kaydedilsin, sekmede kaydedilmemiş işareti olsun. Kendiliğinden kayıt istenirse ayar olarak kalsın.
2. Yazmadan önce dosyanın tarihi ve içeriği açıldığı andakiyle karşılaştırılsın. Değiştiyse sorulsun: diskteki, benimki, karşılaştır. Studio'da değişiklik yoksa diskteki hâl kendiliğinden yüklensin.
3. Yazma `SafeFile` üzerinden, silme geri dönüşüm kutusuna olsun; dosyanın kendi satır sonu korunsun.

**Bitti ölçütü:** açık dosya dışarıda değişince Studio'da yazılan harf onu ezmiyor; test bunu ve satır sonlarını sınıyor.

**Düzeltildi (23 Aralık).** Diskteki dosya yalnız Ctrl+S ile ve derlemeden önce kaydediliyor; kaydedilmemiş dosyanın adında nokta var, kapatırken soruluyor, çökmeden sonra geri geliyor. Yazmadan önce dosyanın içeriği okunduğu andakiyle karşılaştırılıyor: değiştiyse iki metin yan yana gösterilip hangisinin kalacağı soruluyor, burada yazılan yoksa yeni hâli kendiliğinden yükleniyor. Yazma geçici dosya üzerinden; dosyanın satır sonu ve kodlaması (UTF-8 işareti, UTF-16) korunuyor. Silinen dosya ve klasör geri dönüşüm kutusuna gidiyor. Yazarken kaydetme ayar olarak duruyor. Aynı işte kapananlar: içe aktarma, "Diske kaydet", yeni dosya ve ad değiştirme aynı adlı bir dosyanın üstüne sormadan yazabiliyordu. Test: `DiskTextTests`, sayfanın kendisinde `--selftest` (code-on-disk).

### B62. Metin kutuları ve seçili satır zor seçiliyor (P2, Doğrulandı + Kodda)

Uygulama yazılarının karşıtlığını kendisi denetliyor; olağan yazı renkleri bütün temalarda yeterli. Kutu kenarı ve seçili satır gibi yazı olmayan öğeleri denetleyen bir şey yok. WCAG bunlar için en az 3:1 ister (1.4.11).

| Panele göre karşıtlık | Grafit (varsayılan) | 15 tema | Yüksek karşıtlık |
| --- | --- | --- | --- |
| Metin kutusunun kenarı | **1,17** | 1,16–1,34 | 3,64 |
| Metin kutusunun içi | 1,04 | 1,03–1,06 | 1,07 |
| Listede seçili satır | **1,25** | 1,19–1,32 | 1,73 |

Hangi sayının değiştirilebilir kutu, hangisinin yalnız yazı olduğu bu yüzden zor anlaşılıyor; parlak odada ya da ucuz ekranda kenar hiç görünmez. Açık temalarda bir sorun daha var: vurgu rengi küçük yazıda da kullanılıyor ("Öneri:", derleme durumu) ve 63 açık tema–vurgu eşleşmesinin 52'si 4,5:1'in altında. Beyaz temada varsayılan mavi 3,9, sarı 2,8.

![Solda bugünkü, sağda önerilen kutu ve satır renkleri; koyu ve açık temada](../assets/img/inceleme-kutu-karsitlik.png)

Öneri, yukarıdaki gibi:

- Yalnız metin kutusu ve açılır liste için ayrı bir kenar rengi, panele karşı 3:1 (Grafit'te `#636365`, Beyaz'da `#8D8D8F`). Panel ve kart çizgileri bugünkü gibi silik kalsın, yoksa ekran kalabalıklaşır.
- Seçili satır her listede aynı olsun: vurgu renginin soluğu ve solda 2 piksellik çizgi. Bugün ağaçlarda mavimsi, listelerde gri.
- Açık temada vurgu rengi yazı olarak kullanıldığı yerde 4,5:1'e kadar koyulaşsın. Bunu yapan işlev var (`Themes.Readable`).

**Bitti ölçütü:** karşıtlık denetimi kutu kenarını ve seçili satırı da ölçüyor, bütün temalarda 3:1'in altında kutu yok.

**Düzeltildi (23 Aralık).** Metin kutusu ile açılır listenin kendi kenar rengi var; her temada zeminlerin hepsine karşı en az 3:1 olacak kadar yazı rengine yaklaştırılıyor, panel ve kart çizgileri eski silikliğinde. Seçili satır her listede ve ağaçta aynı: vurgu renginin soluğu ve solda 2 piksellik çizgi. Vurgu rengi yazıda, simgede ve ince çizgide 4,5:1'e kadar koyulaşıyor (koyu temalarda açılıyor), dolgu olarak değişmedi. Karşıtlık denetimi ikisini de ölçüyor; ilk koşusunda açık temanın en koyu zemininde 2,98:1 kalan kutuları ve seçili satırdaki 4,4:1'lik soluk notları buldu, onlar da düzeldi.

### B63. 35 yer yalnız fareyle çalışıyor, tema seçimi de öyle (P2, Kodda)

35 yerde tıklama yalnız fare olayına bağlı; Tab oraya gelmiyor, Enter çalışmıyor. Bunu çözen yardımcı sınıf zaten var (`Shell/ActivatableGrid.cs`: Tab, Enter, odak çerçevesi, ekran okuyucu adı) ama yalnız proje gezgininde ve kip çubuğunda kullanılmış. Yol haritasındaki "Ray ve kartlar klavyeyle kullanılabilsin" maddesi bitti görünüyor.

| Yer | Klavyeden başka yolu |
| --- | --- |
| Tema ve vurgu rengi (Ayarlar) | **yok** |
| Açılıp kapanan panel başlıkları (Parça, PCB, Devre) | **yok** |
| Arazi katmanı, parça rengi | **yok** |
| Dünya'da ekleme listesi | bulunamadı |
| Başlangıçtaki şablon kartları | Yeni proje penceresi, Ctrl+K |
| PCB katman listesi | Page Up / Page Down (yalnız katman değiştirme) |

İlk satır en kötüsü: erişilebilirlik sayfası az gören kullanıcıya "Yüksek karşıtlık temasını seçin" diyor, o tema klavyeyle seçilemiyor.

Öneri: bu yerler `ActivatableGrid`'e geçsin; tema ve renk kutuları ok tuşlarıyla gezilen bir seçim grubu olsun.

**Bitti ölçütü:** fare olayı olup klavye odağı almayan öğeyi bulan bir test; bilerek bırakılanlar (pencere sürükleme) listeli.

**Düzeltildi (23 Aralık).** Tıklanınca bir şey yapan çizili öğelerin hepsi Tab ile gelinen, Enter ya da Boşluk ile basılan, ekran okuyucunun adıyla okuduğu düğmeler. Aynı türden çok öğe (temalar, vurgu renkleri, parça renkleri, arazi katmanları, PCB katmanları, sahne ve parça ağacı, Dünya'nın ekleme listesi, belge sekmeleri, merdiven hücreleri) tek Tab durağı: içinde ok tuşlarıyla gezilir, ağaçta Sağ açar, Sol kapatır. Basınca liste yeniden kurulsa da odak aynı öğede kalıyor. Şema ve PCB'nin parça listelerinde arama kutusundan Aşağı listeye iner, Enter parçayı ekler. Dünya ve Parça sayfasının kendi tuşları (Tab, Boşluk) klavyeyle gelinen bir düğmenin tuşunu artık almıyor. Testler: `MouseOnlyTests` kaynakta düz öğeye bağlı fare olayını bulur, bırakılan 20 dosyanın her biri nedeniyle listeli; `keyboard_check.py` aynısını açık pencerede arar; gerçek tuş olayları `--selftest` içinde (drawn-buttons).

### B64. Dosya hataları İngilizce ve ne yapılacağını söylemiyor (P3, Doğrulandı + Kodda)

98 yerde kullanıcıya istisnanın ham metni gösteriliyor, 72'sinde bu bir dosya ya da sistem hatası olabilir. .NET bu metinleri her dilde İngilizce veriyor (tr-TR ayarıyla denendi). Türkçe arayüzde görülenler:

- "Kaydedilemedi: The process cannot access the file '…' because it is being used by another process."
- "Dosya açılamadı": "End of Central Directory record could not be found." (yarım kalmış proje dosyası; denendi)

Öneri: tek bir işlev sık görülen beş durumu seçilen dilde ve çözümüyle söylesin: dosya başka programda açık, yazma izni yok, disk dolu, dosya bulunamadı, dosya bozuk. Ham metin "Ayrıntı" altında kalsın.

**Bitti ölçütü:** ham sistem metni doğrudan gösterilen yer kalmıyor (tarama testi).

### Sekizinci tur: yeni düzeltmelerin denetimi, bağlantı hesabı ve parça araması (B65–B66)

23 Aralık akşamı `main`'e 20 commit geldi (sonuncusu `941b2683`). Dokundukları bulgular bu incelemenin eski deneyleriyle yeniden sınandı:

| Bulgu | Önce | `941b2683` | |
| --- | --- | --- | --- |
| B40 | havada tutulan plakanın kopyası düşüyor | kopya da aynı yükseklikte (0,301 m) | kapandı |
| B41 | montajın altı listesi dünyaya gelmiyor | hepsinden birer tane geliyor, kütle aynı | kapandı |
| B42 | döndürülen rokette 115 yerleşimin 64'ü yanlış | 0 | kapandı |
| B43 | iki oturum birbirinin malzemesini değiştiriyor | her oturumun kendi malzemesi | kapandı |
| B44 | 8 kutu çeken araba 0 mm | 5–7 kutu düzeldi, 8 ve fazlası **0 mm** | yarım |
| B46 | 66 yüzey takibinin 27'si doğru | projenin kendi testi 66'sını da buluyor | kapandı |
| B47 | 12 parçalı kart yeniden numaralanınca 49 hata | altı denemenin hepsinde 0 | kapandı |
| B52 | 5 sık kartta 32 bağlantı açık | 18 | kapandı |
| B57 | başka bilgisayarda 12 pedin 10'u | 12 | kapandı |
| B58 | 309 kısa devrenin 104'ü bildirilmiyor | 0 | kapandı |
| B62 | kutu kenarı 1,17:1 | en kötü temada 3,02:1 | kapandı |

B61 ve B63 pencere istediği için burada yalnız mantık testleri koştu (166 test geçti). Sayı kutuları da sınandı ve sorun çıkmadı: virgül ve nokta aynı okunuyor, belirsiz yazım ("1.234,5") tahmin edilmek yerine geri çevriliyor.

B62'den küçük bir artık var: seçili satırın yeni zemini üstünde soluk yazı 4,5:1'in altına iniyor. Panel üstünde 144 tema–vurgu eşleşmesinin 32'sinde böyle; varsayılan temada 4,32, sarı vurguda 3,91. Seçili satırda soluk yazı ikincil yazı rengini alırsa kapanır.

### B65. Kopuk hat bağlı, bağlı via kopuk sayılıyor (P1, Doğrulandı + Kodda)

İkisi de `Pcb/Connectivity.cs`'te. Bağlantısı eksik hat çizgileri, DRC ve üretime hazırlık listesi bu hesaba dayanıyor.

**Kopuk hat bağlı görünüyor.** Aynı parçanın aynı hattaki iki pedi, arada bakır olmasa da birleşik sayılıyor (satır 218). Bu, içeriden bağlı bir düğme için doğru; pin başlığı, klemens ve röle için yanlış.

Deney: GND R1'den bir pin başlığının 1. pinine geliyor, 4. pinden R2'ye gidiyor, iki pin arasında bakır yok.

| | Sonuç |
| --- | --- |
| GND'nin gerçek bakır parçası | **2** |
| Bağlanmamış hat çizgisi | yok |
| DRC | 0 hata |
| Bağlantı bütünlüğü | Geçti, "2 hattın hepsi bakırla bağlı" |

Kart üretilince R2'nin toprağı havada kalır; benzetim şemaya baktığı için çalışıyor görünür. Üç uçlu klemenste de aynı. **Otomatik rota etkilenmiyor**, bütün pedleri kendisi bağlıyor: 18 hazır devrenin çizilen kartlarında 330 hattın hiçbirinde böyle kopukluk yok. Sorun elle çizilen kartta.

**Bağlı via kopuk görünüyor.** Yolun orta çizgisi vianın dışında kalırsa via o yola bağlı sayılmıyor (satır 249), yol ne kadar geniş olursa olsun.

| Yol genişliği | 0,6 mm'lik via bakırın tamamen içinde | Bağlı sayıldığı uzaklık |
| --- | --- | --- |
| 1 mm | merkezden 0,2 mm'ye kadar | 0,3 mm |
| 2 mm | 0,7 mm | 0,3 mm |
| 5 mm | **2,2 mm** | **0,3 mm** |

Akım için geniş yola yan yana via koyan kullanıcı "hiçbir pede bağlanmayan bakır" hatası alıyor. Yeni via akımı denetimi de o viayı saymıyor.

- İki ped yalnız numarası aynıysa ya da parça tanımı içeride bağlı diyorsa birleşik sayılsın.
- Vianın merkezi yolun bakırının içindeyse bağlı sayılsın.

**Denenen çözüm.** İkisi de depo dışındaki kopyada (`987d66be`) uygulandı. Kopuk başlık ve klemens artık "1 hat bağlanmamış: GND" diyor, via yolun bakırı boyunca bağlı sayılıyor, 18 hazır devrenin kartları değişmeden geçiyor. Projenin PCB, KiCad ve Gerber testleri de geçiyor (158 geçti, 2 atlandı).

**Bitti ölçütü:** rastgele kartlarda hesap, bakırı nokta nokta birleştiren bağımsız bir sayımla aynı sonucu veriyor (teste girer).

### B66. Parça araması isteneni bulmuyor (P2, Doğrulandı + Kodda)

Devre, Kütüphane, PCB ve Dünya'daki parça araması yazılanı metnin içinde arıyor; sonuçları sıralamıyor. Kütüphanedeki 388 parçaya kullanıcıların yazacağı türden sorgular soruldu ve beklenen parça ilk üçte mi diye bakıldı (beklenen parçayı bu incelemede biz seçtik):

| | Türkçe, 55 sorgu | İngilizce, 49 sorgu |
| --- | --- | --- |
| Hiçbir şey bulunmuyor | 21 | 12 |
| Beklenen parça ilk üçte, bugün | **29** | **32** |
| Beklenen parça ilk üçte, denenen aramayla | **51** | **45** |

Örnekler:

| Yazılan | Bugün | Beklenen |
| --- | --- | --- |
| arduino | IRLZ44N, PWM 490 Hz | Arduino Uno |
| röle | Buton 6×6 mm, Otomatik sigorta | Röle |
| 100nf, 10kΩ, 4k7, 1uf | hiçbir şey | o değerdeki parça |
| kondansator, dugme, guc, kirmizi led | hiçbir şey | Türkçe harfli karşılığı |
| düğme | CR2032 pil | Buton |
| hcsr04, opamp | hiçbir şey | HC-SR04, op-amp |

**Dört arama dört ayrı kuralla çalışıyor.** Devre açıklamaya da bakıyor, PCB bakmıyor: "diyot", "transistör", "mosfet" ve "kondansatör" PCB'de sıfır sonuç. Dünya sözcükleri ayırmıyor: "servo sg90" ve "kırmızı led" orada sıfır, Devre'de var. Türkçe arayüzde Dünya'da "irlz44n" de bulunmuyor, çünkü I harfi ı'ya çevriliyor. Ctrl+K paletinde Türkçe harf eşleme zaten var (`Shell/PaletteMatch.cs`), bu dört kutuda yok.

**Denenen çözüm.** Tek bir arama: harfler eşlenir, sayı ve birim değer olarak okunur ("0.1uf" ile "100 nF" aynı), adı tutan parça öne, açıklamada geçen sona gelir, birkaç eş anlamlı var (düğme, batarya, opamp gibi). "9v pil" ile "voltage regulator"ü hâlâ bulamıyor. "transistör" ve "ekran"da doğru türden parça geliyor ama beklediğimiz değil.

Öneri: arama çekirdekte tek işlev olsun, dört kutu da onu kullansın. Sorgu listesi teste girsin.

**Bitti ölçütü:** listedeki sorguların en az %90'ında beklenen parça ilk üçte; dört sayfa aynı sorguya aynı sırayı veriyor.

## 3. Yerleşik örnekler

51 örneğin her biri `--run 5 --example <ad>` ile koşuldu (ESP32, Pico ve STM32 çizimleri g++-multilib ile derlendi). 48'i çıkış kodu 0 ile bitti. Üçü arızayla bitti:

- SCARA hücresi ve üretim hattı: hata (B1, B2); 22 Aralık'ta düzeltildi, ikisi de artık çıkış kodu 0.
- Kızaran tel: ince kablonun 4,88 A'de erimesi örneğin kendisi, yani beklenen arıza. Örnek artık beklenen arızasını bildiriyor (`expected_faults`, B10).

## 4. Araç çubukları: sayfa sayfa öneri (uygulandı)

**22 Aralık'ta uygulandı** (`65b67aef`, `1c696c81`): Devre 18, PCB 19, Dünya 22, Montaj 22, Parça 15 düğme. CI her sayfayı sayıyor ve sınırı aşan sayfada kalıyor. Dünya ve Montaj öneriden üç ve bir düğme fazla; bu makul. Son düzen [tasarım notunda](tasarim/arayuz-yogunluk.md). Aşağıdaki tablolar önerinin ilk hâli.

Üç kural: düğmeler simge olarak kalır, araç şeritlerinin yeri değişmez, hiçbir iş kaybolmaz. Tabloda yalnız değişen düğmeler var. "Bugünkü öbür yolu", işe düğme olmadan nereden ulaşıldığını gösterir (kodda denetlendi).

### 4.1 PCB: 33 → 19

| Düğme | Öneri | Bugünkü öbür yolu |
| --- | --- | --- |
| Otomatik yerleştir, Otomatik rota, Dolguları doldur, Damla | Tek "Otomatik" düğmesi, menülü | Otomatik yerleştir ve Doldur dar pencerede "…" menüsünde |
| Uzaklaştır, Yakınlaştır, Seçime sığdır, Kartı sığdır | Tek "Sığdır" düğmesi, menülü | Tekerlek, + ve −, Home (kart) |
| Izgara, 45° | Alt satıra, imleç konumunun yanına; ızgara adımı zaten orada yazıyor | Izgara adımı: sağ tık ▸ Izgara |
| Kart ayarları | Araç çubuğundan kalkar | Özellikler'in Kart sekmesinde aynı düğme |
| Üretim kuralları | Araç çubuğundan kalkar | Üretim'in okunda "Üretime hazır mı?" |
| Ölçüler, Kart kenarı | Çizim araçları grubuna | – |
| Silici, Hattı vurgula | Seç düğmesinin grubuna | Del; sağ tık ▸ Hattı vurgula |

### 4.2 Devre: 30 → 18

| Düğme | Öneri | Bugünkü öbür yolu |
| --- | --- | --- |
| Döndür, Aynala, Sil | Dünya'daki gibi seçimin yanında küçük çubuk; seçim yokken görünmez | R, X, Del, sağ tık |
| Numaralandır, Dışa aktar, Kısayollar | "…" menüsüne | Sağ tık, komut paleti; kısayollar için ? |
| Yakınlaştır, Uzaklaştır, Sığdır | Tek "Sığdır" düğmesi | Tekerlek, + ve −, F |
| Bağlantı noktası | Kablo grubuna | J |
| Metin | Çizim araçları grubuna | T |
| Silici, Hattı vurgula | Seç düğmesinin grubuna | Del; sağ tık ▸ Bağlantıyı vurgula |
| Multimetre uçları | Multimetre sekmesinin başına | – |

Alt paneldeki 10 sekme üç grupta toplanır: **Ölçüm** (osiloskop, multimetre, hatlar), **Analiz** (DC tarama, frekans cevabı, Monte Carlo, arıza tespiti), **Çalışma** (seri monitör, olaylar, kart pinleri).

### 4.3 Dünya: 23 → 19, Montaj: 29 → 21

| Düğme | Öneri | Bugünkü öbür yolu |
| --- | --- | --- |
| Seçileni takip et | Kamera menüsüne | Shift+F |
| Tutamacın yeri, Tutamaç eksenleri, Izgara ve yakalama | Tek "Izgara ve eksen" düğmesi | – |
| Kaplamalar, Panel düzeni | Tek "Görünüm" düğmesi | Görünüm ▸ Dünya panelleri |
| Montaj: Çakışma, Boşluk, Delik hizası, Kütle merkezi | Tek "Denetle" grubu | İlk üçü komut paletinde |
| Montaj: Desenle çoğalt | Düzenle grubuna (Çoğalt'ın yanına) | – |

Onaylanan montaj tasarımının şeridi altı düğmeydi: Seç, Bağla, Ölç, Sabitle, Girişim, Patlat. Montajın orta çubuğunda bugün 12 düğme var; öneri tasarıma yaklaştırır.

### 4.4 Parça: 26 → 15

| Düğme | Öneri | Bugünkü öbür yolu |
| --- | --- | --- |
| Yeni, Aç, Kaydet | Kalkar; başlık çubuğundaki Aç ve Kaydet parçayla da çalışıyor | Dosya ▸ Yeni 3D model, Ctrl+O, Ctrl+S |
| İçe aktar, Dışa aktar | "…" menüsüne | – |
| Birleşim, Fark, Kesişim | Araç çubuğundan kalkar | Özellikler ▸ Kes, kırp, birleştir; Q basılıyken açılan halka menü |
| Katı, Tel kafes, Saydam, Kenarlar | Tek "Görünüm" düğmesi | Z, Shift+Z, Alt+Z |
| Analiz, Statik analiz | Tek "Analiz" grubu | – |

Kod sayfası zaten sade; değişiklik önerilmiyor.

**Bitti ölçütü:** geniş pencerede görünen simge düğmesi sayısı yukarıdaki sayıları geçmez ve bir test bunu sayar; her taşınan iş komut paletinde de bulunur.

## 5. Önerilen sıradaki işler

Yol haritasında 0.15'e (acil: B1, B2, B10) ve 0.16'ya (B3–B8, B11–B66) eklendi; her madde bu sayfaya bağlanır.

22 Aralık'ta düzeltilenler: B1, B2, B4–B7, B10–B32, B34–B39. 23 Aralık'ta: B33 (bıçak her ızgarada 46–48 mm kazıyor, duran tekerlek Bekker'in dediği kadar batıyor: `DugSoilTests`), B8 (fabrika hücresi ile çekiçler bir ve birkaç çekirdekte bit bit aynı: `CoreCountTests`), sessizce yanlış sonuç veren altı bulgu (B40, B41, B42, B46, B47, B57), kod dosyasının ezilmesi (B61), otomatik rota (B52), kutu ve seçili satır renkleri (B62), yalnız fareyle çalışan yerler (B63), PCB'nin üretime hazırlık denetimi (B58) ve malzeme yoğunluğu ile şema denetiminin hızı (B43, B45). Kalan:

1. B65: elle çizilen kart açık devre üretilebilir. Çözümü denendi.
2. B44: sekiz ve daha çok kutu çeken araç.
3. Arayüz: B66 (çözümü denendi), B53, B54, B59, B50 ve B48'in düğmeleri.
4. B49.
5. B3: arabada 0.8.0'a göre kalan yavaşlık (fabrika hücresinde kapandı).
6. B45'in kalanı, B51, B55, B56, B60, B64 ve B18'den kalan görüntüler.
