# Başsız resim ekran kartında

26 Aralık 2026. Ana oturum. Yol haritası maddesi: **bas-gpu** (0.16). İşlemcideki adımlar (sırada 1 ve 2) ve gökyüzü ışınlarının kartı (3 ve 5) yapıldı, ölçütler tuttu; görünen yüzey ve yansıma (4) işlemcide kaldı.

## Bugün

- Gerçekçi resim (`style: real`, `Automation/RealLook.cs`) her noktayı işlemcide izler: görünen yüzey, güneşe bir ışın, her lambaya bir
  ışın, gökyüzüne birkaç ışın, parlak yüzeyde yansıma, camda kırılma. Süreyi ışınların bulduğu yüzey belirler; aydınlatma hesabı azdır.
- Ölçüm (26 Aralık, 1280×720, 24 iş parçacığı, başka işlerle paylaşılan işlemci; ışın aramaları ayrı ayrı sayıldı):

  | dünya | resim | ışın | model ağında arama | cisimlerde arama | kalanı (aydınlatma, doku) |
  |---|---|---|---|---|---|
  | factory-cell | 0,92 s | 18,2 M | %64 | %6 | %30 |
  | displays | 0,68 s | 14,7 M | %65 | %7 | %28 |
  | car | 0,97 s | 18,1 M | %39 | %13 | %48 |
  | line-follower | 1,42 s | 19,6 M | %65 | %13 | %22 |

  Nokta başına yaklaşık 20 ışın düşüyor. Çoğu gökyüzü ışınıdır: her biri bir yüzey arar, sonra o yüzeyden güneşe bakar.
- Gölge ışınlarının hepsi birden resmin yaklaşık %10'u (atılmadan ölçüldü). İlk çarpmada durmak en çok %5 kazandırırdı; yapılmadı.
- Kartta bugün bir ışın çekirdeği var (`Mechanics/SceneRaysGpu.cs`): cisimlerin **çarpışma** şekillerini tanır, LiDAR ve derinlik kamerası
  kullanır. Parça modellerini (`LookMesh`, `VisualSurface`), zeminin karolarını ve buharı bilmez.

## Karar

**Işını kart bulur, yüzeyi işlemci aydınlatır.** Kart yalnız "bu ışın neye, nerede çarptı" sorusunu cevaplar; renk, doku, ışık, cam ve buhar
hesabı bugünkü C# kodunda kalır.

- Tek aydınlatma kodu olur: kartlı ve kartsız resim aynı kuraldan çıkar, biri değişince öteki geride kalmaz.
- Bütün resmi kartta izlemek malzeme tablosunu, dokuları, lambaları ve buharı HLSL'de ikinci kez yazmak demekti. Kazancı daha büyük olurdu,
  ama iki kopyanın ayrılması eğitim verisini sessizce bozardı.
- Bunun sınırı ölçümden belli: aydınlatma işlemcide kaldıkça hızlanma factory-cell'de en çok 3 kat, car'da 2 kat olabilir; ışınların karta
  gidip gelmesi (18 M ışın, yaklaşık 0,9 GB) bundan da yer. Gökyüzü ışınlarının bulduğu yüzey bu yüzden **dokusuz**, malzemenin ortalama
  rengiyle aydınlatılır: ışık zaten 49 noktaya ortalanıyor. Bu kural iki yolda da geçerlidir ve gökyüzü ışınının tamamı (yüzey, güneşi
  görüyor mu, renk) kartta bitebilir; geri yalnız noktanın toplamı döner.

## Nasıl

1. **Gökyüzü payı ayrı toplanır.** İlk taslak bütün izlemeyi dalgalara bölüyordu; gerekmiyor. Resim zaten iki geçiştir: görünen yüzeyin
   gökyüzünden aldığı ışık (`irradiance`) ayrı tutulur, komşu noktalara ortalanır ve en sonda eklenir. Işınların çoğu bu payındır, sonuçları
   yalnız toplanır, hiçbiri bir sonrakini belirlemez. İlk geçiş bu yüzden noktanın yerini, normalini ve zarını (`Dice`) sıraya yazar;
   sırayı işlemci ya da kart topluca cevaplar.
   - Yansımada ve camın arkasında görülen yüzeylerin gökyüzü ışınları azdır; işlemcide, bugünkü yerinde kalır.
   - Zar noktanın sırasından gelir, geliş sırasından değil: resim çekirdek sayısından ve cevaplayandan bağımsız kalır.
2. **Kartın çekirdeği.** Girdi: ışın (başlangıç, yön, uzaklık, atlanacak cisim) ve dünyanın iki tablosu: cisimlerin çarpışma şekilleri
   (bugünkü çekirdek) ve model ağları (dört kutulu ağaç, bir kez yüklenir, kullanıldıkça kalır; duruşları her resimde gider). Çıktı:
   uzaklık, yüzey, üçgen ve üçgendeki yer. Noktanın yeri ve yüz normali işlemcide, çift duyarlıkla üçgenden yeniden hesaplanır; gölge
   ışınları böylece kendi yüzeyine takılmaz.
   Gökyüzü ışınında kart işi bitirir: çarptığı yüzeyin ortalama rengi, oradan güneşe bir ışın ve gökyüzünün rengi. Geri noktanın toplamı döner.
3. **Gölge ışınları** ilk çarpmada durur; cam ışığı geçirdiği için yalnız opak yüzeyde. Camın arkası işlemcide sürer.
4. **Ne zaman kart.** Bir dalgada 20 000 ışından azı işlemcide kalır (yükleme ve okuma daha uzun sürer). Kart yoksa, Linux'ta ve
   Ayarlar "İşlemci" diyorsa her şey bugünkü yolda.

## Ne zaman bitti sayılır

- Hazır dünyaların hepsinde kartlı ve kartsız resim arasında kanal başına ortalama fark 0,5 / 255'in, 8 / 255'ten çok ayrılan nokta payı
  binde 2'nin altında (tek duyarlık kenarlarda öteki yüzeyi seçebilir).
- Aynı kart, aynı tohum, aynı kamera: aynı resim, bit bit.
- Gökyüzü payını ayrı toplayan işlemci yolu bugünkü resmi bit bit verir ve ondan yavaş değildir.
- factory-cell 1280×720: kartla 0,45 s'nin altında (bugün işlemcide 0,92 s). Tutmazsa darboğaz yazılır, madde açık kalır.
- Resmin künyesinde aygıtın adı (`provenance`); API'de `device: "cpu" | "gpu" | "auto"` (render.frame, render.video).

## Sıra

1. Gökyüzü ışınlarında dokusuz ortalama renk, önce işlemcide. **Yapıldı [resim-hizi]:** gölge ışını da artık çarptığı yüzeyin desenini
   hesaplamıyor. Resim farkı ortalamada en çok 0,063 / 255, tek noktada en çok 6. Yedi dünyanın toplamı 7,71 → 6,38 s (car 0,93 → 0,69 s,
   su-bardagi 1,55 → 1,07 s, factory-cell 0,79 → 0,78 s).
2. Gökyüzü payının sıraya yazılması, işlemcide. **Yapıldı:** resim bit bit aynı. Bütün resmin payı ikinci bir geçişe bırakılınca %7 yavaşladı
   (iki geçişin arasında çekirdekler birbirini bekliyor), bu yüzden işlemci sırayı satır satır cevaplar; kart bütün resmi birden alacak.
3. Model ağları kartta ve gökyüzü ışınları orada: ışınların çoğu bunlar. **Yapıldı** (`Automation/SkyRaysGpu.cs`). Kart her ışının neye,
   nerede çarptığını ve oradan güneşi görüp görmediğini bulur; rengi işlemci verir. Kart bir sonraki 131 bin noktayı ararken çekirdekler
   öncekinin renklerini hesaplar. 11 milyon ışın yaklaşık 50 ms sürer.
4. Birincil ışınlar ve yansıma. **Gerekmedi:** ölçüt onlarsız tuttu. Sürenin çoğu artık burada (factory-cell'de 0,47 s'nin yaklaşık
   0,25 s'si görünen yüzey, güneş ve yansıma; 0,08 s'si gökyüzü ışınlarının rengi; 0,05 s'si ortalama); daha büyük resimler
   yavaş kalırsa sıradaki adım budur.
5. API ve Ayarlar. **Yapıldı:** `render.frame`, `render.record` ve `analysis.frame` `device` alır, cevap neyin çizdiğini söyler; Ayarlar'daki
   Hesap aygıtı buna da geçer.

## Sonuç

26 Aralık 2026, 1280×720, başka işlerle paylaşılan işlemci; her sürüm sırayla beşer resim, en kısası / ortancası; parantezde işlemci saniyesi:

| dünya | 0.15.14 | işlemci | kart |
|---|---|---|---|
| factory-cell | 0,84 / 0,88 s (11,3) | 0,52 / 0,56 s (7,3) | 0,47 / 0,49 s (3,3) |
| car | 0,93 / 0,94 s (12,2) | 0,42 / 0,45 s (6,7) | 0,36 / 0,45 s (2,9) |
| lights | 0,88 / 1,07 s (12,3) | 0,72 / 0,75 s (9,8) | 0,84 / 0,91 s (7,0) |
| su-bardagi | 1,60 / 1,67 s (16,8) | 0,51 / 0,67 s (7,4) | 0,47 / 0,54 s (3,9) |
| displays | 0,56 / 0,62 s (7,8) | 0,43 / 0,57 s (5,9) | 0,36 / 0,37 s (2,7) |
| buhar-kapak | 0,82 / 0,88 s (9,4) | 0,47 / 0,52 s (5,6) | 0,46 / 0,49 s (3,4) |
| mecanum | 1,12 / 1,14 s (13,3) | 0,88 / 0,95 s (9,6) | 0,64 / 0,69 s (5,1) |

- Kartın resmi işlemcininkinden en çok 2 / 255 ayrılır, ortalaması 0,001'in altında; aynı kart aynı resmi bit bit yeniden verir
  (`GpuPictureTests`: yedi dünya, iki yön).
- İşlemcideki kazanç iki kuraldan: ışığının yüzde birinden azı göze ulaşacak yansıma izlenmez, zayıf yansımaya altı yerine iki ışın gider
  (**ayna-pay**: resim ortalamada 0,3 / 255 değişir, tek tük benek sayısı aynı kalır).
- Dik yüzeyin geri verdiği gökyüzü ışığı ufkun rengiydi, gelenin yaklaşık iki katı; şimdi gökyüzünün önündeki yarısının ortalaması
  (**duvar-gok**, sayısal tümlevle yüzde 1 içinde).
- Resmin çalışma dizileri (1280×720'de çeyrek GB) artık resimden resme saklanıyor. Aynı anda ölçülen 30'ar resimde ortancalar: factory-cell
  0,48 → 0,37 s, car 0,45 → 0,41 s, su-bardagi 0,58 → 0,55 s, displays 0,48 → 0,43 s. **0,45 s ölçütü tuttu.**
