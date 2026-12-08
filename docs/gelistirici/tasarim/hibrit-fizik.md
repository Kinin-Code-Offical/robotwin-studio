# Hibrit fizik motoru: genel fizik kuralları ve fiziği anlayan model

8 Aralık 2026. Kaynaklar: hibrit fizik motoru önerisi ve 0.14.1'in dış test raporu (11 test turu, Linux başsız paketiyle).
Koddan önceki tasarım; 0.15 aşamasının ilk hedefi.

Sahibi: Ana oturum. Çekirdek: `CoreSim/src/RobotTwin.CoreSim/` (Mechanics, Sandbox, Automation). Çalışma zamanı: ayrı
bir derleme, `RobotTwin.CoreSim.Learned` (yeni). Veri üretimi ve eğitim hattı bu deponun dışındadır; depoya yalnız
modeli çalıştıran kod ve model kartının biçimi girer.

## Amaç

Motor bir mekanizmanın adını ya da amacını bilmeden, geometriden, malzemelerden ve yerleşimden hangi fiziksel
fenomenlerin etkin olduğunu ve hangi nesnelerin birbirini nasıl etkilediğini bulur. Örnek: bakır sargı, demir çekirdek,
mıknatıs ve mil → akım alan doğurur, alan kuvvet ve tork verir, tork rotoru döndürür, dönen rotor geri EMK doğurur,
direnç ısınır, sıcaklık direnci değiştirir. Bunu her mekanizmaya ayrı kod yazmadan yapan katman, fiziği anlayan modeldir.
Model sonuç sayısı üretmez; sayıları klasik çözücüler verir.

Aynı anlayış iki işe yarar:

- **Hızlı kip:** bulunan ilişkiler gerçek zamanlı modellere bağlanır; hangi bölgenin ve çözücünün sık, hangisinin seyrek
  çalışacağına karar verilir; adımlar arasındaki durumlar bir öngörücüyle ilerletilir ve klasik çözücü her adımı denetleyip
  düzeltir.
- **Render kipi:** problemin matematiği kurulur: operatörler, alanlar arası bağlaşımlar, sınır ve başlangıç koşulları,
  çözücü seçimi ve sırası. Derleyici birimleri ve tutarlılığı denetler, klasik çözücüler (FEM, CFD, MNA, ODE/DAE,
  elektromanyetik alan) sayıları hesaplar.

## Değerlendirme

- **Öğretmenler bağımsız motorlar.** Model, eğitildiği çözücünün hatalarını da öğrenir. Bu yüzden RobotWin'in kendi
  sonuçlarıyla değil, bağımsız açık kaynak motorların ve analitik çözümlerin sonuçlarıyla eğitilir. Böylece model hattı,
  dış raporun doğruladığı hataların klasik çözücülerde giderilmesini beklemeden, onunla paralel başlar.
- **Tamamen arka planda.** Modelin çıktısı kullanıcıya ayrıca gösterilmez ve hiçbir sonuç "model tahmini" diye ayrılmaz:
  her sayıyı klasik çözücü verir ya da denetler. Denklem kalıntısı ya da korunum denetimini geçmeyen bir öngörü sessizce
  bırakılır, o adım klasik çözücüyle yapılır.
- **Tek model.** Güven, birkaç modelin birbirine bakmasından değil, fiziksel denetimlerden (denklem kalıntısı, enerji,
  momentum, kütle ve yük korunumu, temas girişi, kısıt hatası) gelir.
- **Derleyici doğrular.** Model ilişkileri ve formülasyonu önerir; bağlaşım derleyicisi bunu doğrulanmış operatör
  kütüphanesiyle kurar, birim ve tutarlılık denetler, eksik ya da çelişkili bağlaşımı reddeder. Model serbest biçimde
  denklem üretmez.
- **Çıkarılanlar.** Fiziği bilgilendirilmiş sinir ağları (PINN): her problem için yeniden eğitilir, etkileşimli bir motorda
  çözücüden yavaştır. Dil modeli yok.

## Katmanlar

### 0. Doğruluk tabanı (dış rapor, P0–P1)

| Bulgu | Durum |
| --- | --- |
| API ile düzenlemede arazi ve gömülü tasarımların kaybı | 0.14.2'de düzeltildi (dünya dosyasının tamamı taşınıyor) |
| API sayılarını 9 ondalığa yuvarlıyor (0,04 µL/s → 0) | düzeltildi: tam double hassasiyeti (`ApiPrecisionTests`) |
| Açıkça sıfır girilen sürtünme varsayılana dönüyor | düzeltildi: 0 sürtünmesiz, boş bırakılan tablonun (çift ve zemin) |
| Sabit tork, sabit kuvvet yoksa uygulanmıyor | düzeltildi: kuvvet ve tork ayrı ayrı |
| NaN/sonsuz durumun yayılması | düzeltildi: son geçerli duruma dönüş, koşu durur, cisim/temas/eklem adıyla (`invalid_state`); deney koşusu `experiment.regression` ile teste döner |
| Sigorta eriyince enerji açığı (1 Ω'da %85) | araştırılacak: ısı adımında gücün yerine biriken enerji |
| Aşırı kütle oranında temas girişi (1000:1'de 19 mm) | araştırılacak: kütle oranına dayanıklı temas çözümü |
| Çok eklemli zincirde 30–40 ms'de geçersiz durum | araştırılacak |
| Kendi evolvent dişlilerinde yapay giriş ve sıkışma | araştırılacak: içbükey ayrıştırmanın diş boşluklarını kapatması |
| Fiziksel iple Atwood makinesi | araştırılacak: ipin güzergâhı, makara ataleti, ip–makara sürtünmesi |
| Aynı kutuplu mıknatısların çekmesi | doğrulandı: mıknatıs–çelik modeli mıknatıs–mıknatısa da uygulanıyor |
| Ayrı bobinler arasında indüksiyon yok | araştırılacak: karşılıklı endüktans altyapısı var, düzenekte sıfır |

### 1. Fizik çizgesi

Dünya tek bir türdeş olmayan çizgeye dönüşür. Düğümler: cisimler, yüzeyler, ağ düğümleri, eklemler, elektrik düğümleri,
malzeme bölgeleri, alanlar (akış, ısı, manyetik). Kenarlar: temas, eklem kısıtı, kuvvet ve tork aktarımı, elektrik
bağlantısı, manyetik etkileşim, ısı aktarımı, akış etkileşimi, enerji aktarımı. Aynı çizge modelin girdisi, bağlaşım
derleyicisinin girdisi ve güvenilirlik raporunun (hangi model, hangi varsayım, hangi etki hesaplanmadı) kaynağıdır.

### 2. Fiziği anlayan model

Girdi: çizgenin geometri, malzeme ve yerleşim özellikleri. Çıktı: hangi düğümde hangi fenomenlerin, hangi kenarda hangi
bağlaşımların etkin olduğu (çizgede kenar ve tür bulma) ve render için formülasyon: her alanın operatörü, bağlaşım
terimleri, sınır koşulu türleri, çözücü sırası. Mimari: türdeş olmayan çizge sinir ağı, dönme ve ötelemeye eşdeğişkin
katmanlarla; tek model.

### 3. Bağlaşım derleyicisi

Mevcut çözücüler operatör kütüphanesidir: rijit cisim ve temas, MNA devre, ısı ağı, FEM, CFD, SPH sıvı, toprak, ip ve
kumaş, manyetik ve indüksiyon. Derleyici modelin önerdiği ilişkilerden ve formülasyondan çalışan bir problem kurar:
birimleri denetler, bağımlılıkları ve çözüm sırasını belirler, eksik ya da çelişkili denklemleri, eksik sınır koşullarını
bulur, çözücüler arası aktarımları enerji defterine bağlar, adım ve yakınsama ölçütlerini koyar. Model yoksa ya da önerisi
reddedilirse derleyici bugünkü kurallarla kurar. Kapsam dışında kalan bir fenomen sessizce yanlış hesaplanmaz,
"desteklenmiyor" diye raporlanır. Her alan için iki yol kalır: analitik model (hızlı, geçerlilik aralığı yazılı) ve
geometrik model (davranış temastan ve alandan çıkar); hangisinin kullanıldığı güvenilirlik raporunda görünür.

### 4. Hızlı kipte öngörücü ve denetim

Adımlar arasında öngörücü bir sonraki durumu önerir; klasik çözücü denklem kalıntısını ve korunumları ölçer, toleransın
içindeyse kabul eder, dışındaysa o adımı kendisi çözer. Çarpışma, kırılma, ani kuvvet değişimi gibi kritik olaylarda klasik
çözücü önceliklidir. Akış kuvvetleri gibi pahalı bir etkinin hızlı yaklaşığı da bu öngörücünün bir parçası olabilir;
kalıntıyla denetlenir.

### 5. Güvenilirlik kapısı

Her adımda: NaN ve sonsuz, enerji, momentum, açısal momentum, kütle ve yük korunumu, temas girişi, eklem kısıt hatası,
denklem kalıntısı. Sonuçlar `analysis.reliability`'de sınıflanır: analitik olarak doğrulandı, ölçümle doğrulandı, sayısal
olarak yakınsadı, işlevsel olarak çalışıyor, geçerlilik sınırı dışında, desteklenmeyen fenomen, sayısal olarak kararsız.

## Veri: ilişkiler ve formülasyon, sayılar değil

- **Öğretmen motorlar.** Yalnız veri üretmek için ayrı süreçte çalışırlar; uygulamaya girmezler, eğitilen model bizimdir:

  | Alan | Motorlar |
  | --- | --- |
  | Akış | OpenFOAM, SU2 |
  | Yapı, ısı, manyetik alan | CalculiX, Elmer |
  | Rijit cisim, temas, eklem, ip | MuJoCo, Drake, Project Chrono |
  | Toprak, tanecikli ortam, araç–zemin | Project Chrono |
  | Mıknatıs ve bobin alanı | Magpylib (analitik) |

- **Etkin bağlaşımlar ablasyonla.** Rastgele bir düzenek öğretmen motorlarla çözülür; sonra her bağlaşım teker teker
  kapatılıp yeniden çözülür. Kapatılması sonucu toleransın ötesinde değiştiren bağlaşım "etkin"dir. Model, geometri ve
  malzemelerden hangi bağlaşımların etkin olduğunu öğrenir.
- **Formülasyon.** Aynı düzenekler için doğru formülasyon (operatörler, bağlaşımlar, sınır koşulları, çözücü sırası)
  yapılandırılmış hedef olarak kaydedilir; render kipi bunu öğrenir.
- **Çapraz denetim.** Bir örnek, iki bağımsız kaynak (iki motor ya da motor ve analitik çözüm) toleransı içinde uyuşursa ve
  zaman adımı ile ağ yarıya indirildiğinde değişmiyorsa eğitime girer; uyuşmayan örnek dışarıda kalır ve hangi motorun neden
  saptığı ayrıca incelenir.
- **Rastgele fizik laboratuvarı** hem doğrulama aracı hem veri üreticisidir: seed'li rastgele geometri, malzeme, kütle
  dağılımı, eklem, ip, mıknatıs, bobin, akış bölgesi ve başlangıç koşulu; geometrik geçerlilik denetimi; koşu; ölçüm;
  korunum ve zaman adımı yakınsaması denetimi.
- **Kayıt.** Düzenek çizgesi, etkin bağlaşımlar, formülasyon, ham fiziksel durumlar (float64), kuvvetler ve enerji
  aktarımları; görüntü değil.
- **Aşamalar.** Newton mekaniği; temas ve sürtünme; çok cisimli mekanizmalar; elektrik ve ısı; elektromanyetik etkileşim;
  akış; iki alanın bağlaşımı; karmaşık çoklu fizik; görülmemiş geometri ve mekanizmalar.

## Eğitim

- **Yer:** veri üretimi ve eğitim bu deponun dışında yapılır; büyük koşular geçici bulut kaynaklarında, iş bitince
  kaynaklar silinir.
- **Doğrulama:** eğitimde hiç görülmemiş geometri ve mekanizmalardan ayrılmış test kümesi; ölçütler etkin bağlaşımları
  bulma doğruluğu (kaçırılan ve fazladan bulunan), formülasyonun derleyiciden geçme oranı ve hızlı kipte öngörücünün kabul
  oranıyla kazandırdığı süre.
- **Teslim:** ONNX ve bir model kartı (öğretmen motorlar, veri sürümü, kapsam, doğrulama sonuçları, SHA-256); kurulumun
  isteğe bağlı bir bileşeni olarak `packs` sürümünden iner.

## Çalışma zamanı

- `RobotTwin.CoreSim.Learned`: ONNX Runtime ile çıkarım (Windows'ta GPU için DirectML, Linux'ta CPU). Çekirdek bu
  derlemeye bağlı değildir: model ya da derleme yoksa her şey bugünkü kurallar ve klasik çözücülerle çalışır.
- Çıkarım çizge üzerinden, yalnız değişen bölgeler için; sonuç önbelleği.
- Hızlı kipte öngörücü, aynı doğrulukta bağımsız bir kıyasla zaman kazandırdığı ölçülmeden açılmaz.

## Bağımsız kıyas kataloğu (ilk dilim)

Mekanik: serbest düşme, sürtünmesiz ve sürtünmeli eğik düzlem, Atwood makinesi (fiziksel ip ve makara), evolvent dişli
çifti (aktarım oranı temastan), krank-biyel, çift sarkaç enerjisi, 1000:1 kütle oranında yığın. Elektromanyetik: aynı ve
zıt kutuplu mıknatıs kuvveti mesafeye göre, mıknatısın manyetik torku, iki eş eksenli bobinin karşılıklı endüktansı
(Neumann), bakır borudan düşen mıknatıs. Akış ve ısı: Hagen–Poiseuille, Torricelli boşalması, küre ve silindir
sürüklemesi, Fourier iletimi, Newton soğuması. Nedensellik denetimleri: dişliler ayrılınca aktarım kesilir, ip kesilince
yük düşer, mıknatıs ters çevrilince kuvvet yön değiştirir, akım sabitlenince indüksiyon söner.

## Sıra

İki hat aynı anda yürür.

**Motor hattı:**
1. Doğruluk tabanı: doğrulanan dört hata düzeltildi; sonra araştırılacaklar (kutuplu mıknatıs, bobinler arası indüksiyon,
   sigorta enerjisi, kütle oranı, zincir, dişli, ip).
2. Bağımsız kıyas kataloğu ve rastgele fizik laboratuvarı; güvenilirlik sınıfları.
3. Fizik çizgesi ve bağlaşım derleyicisi.

**Model hattı:**
1. İlk pilot: manyetik ve mekanik ilişkiler. Rastgele mıknatıs, bobin, demir ve iletken düzenekleri; öğretmenler analitik
   alan çözümü ve rijit cisim motoru; etkin bağlaşımlar ablasyonla; çizgede bağlaşım bulma. Ölçüt: görülmemiş düzeneklerde
   etkin bağlaşımları bulma doğruluğu.
2. Isı ve elektrik bağlaşımları (direnç ısınması, sürtünme ısısı, sıcaklıkla değişen özellikler), sonra akış.
3. Render formülasyonu: aynı düzeneklerin operatör, bağlaşım ve sınır koşulu hedefleriyle; derleyiciden geçme oranı.
4. Çalışma zamanı ve derleyiciye bağlanma; hızlı kipte öngörücü ve kalıntı denetimi.
