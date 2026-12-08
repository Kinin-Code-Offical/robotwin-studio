# Hibrit fizik motoru: genel fizik kuralları ve öğrenen hızlandırıcılar

8 Aralık 2026. Kaynaklar: hibrit fizik motoru önerisi ve 0.14.1'in dış test raporu (11 test turu, Linux başsız paketiyle).
Koddan önceki tasarım; 0.15 aşamasının ilk hedefi.

Sahibi: Ana oturum. Çekirdek: `CoreSim/src/RobotTwin.CoreSim/` (Mechanics, Sandbox, Automation). Çalışma zamanı: ayrı
bir derleme, `RobotTwin.CoreSim.Learned` (yeni). Veri üretimi ve eğitim hattı bu deponun dışındadır; depoya yalnız
modelleri çalıştıran kod ve model kartının biçimi girer.

## Değerlendirme

Yön doğru: hedef, her mekanizmaya ayrı davranış yazmak değil, mekanizmaları ortaya çıkaran genel fizik kurallarını
çözmek. Öneriden şunlar değişti:

- **Öğretmenler bağımsız motorlar.** Öğrenen bir model, eğitildiği çözücünün hatalarını da öğrenir. Bu yüzden modeller
  RobotWin'in kendi sonuçlarıyla değil, bağımsız açık kaynak motorların ve analitik çözümlerin sonuçlarıyla eğitilir;
  RobotWin'in bir sonucu ancak bağımsız bir kaynakla uyuştuğu yerde veriye girer. Böylece yapay zekâ hattı, dış raporun
  doğruladığı hataların ve genel fizik eksiklerinin (gerçek diş teması, ip ve makara, kutuplu mıknatıs, geometriden
  indüksiyon) klasik çözücülerde giderilmesini beklemeden, onunla paralel başlar.
- **Yapay zekânın yeri.** Rijit cisim, temas, eklem ve devre adımları zaten ucuzdur ve kısıtları kesin tutmak zorundadır:
  orada model sonuç üretmez, yalnız çözücüye ilk tahmin verir (çözücü yine kendi toleransına kadar çözer). Kazanç pahalı alan
  çözümlerindedir: akış (CFD), gerilme ve şekil değiştirme (FEM), ısı alanı, manyetik alan.
- **Fizik derleyicisi kurallarla.** Hangi fiziksel ilişkinin kurulacağı (iletken halka + değişen akım → manyetik alan →
  karşılıklı endüktans; iki mıknatıs → kutuplu kuvvet ve tork; kayan temas → sürtünme ısısı) belirlenimci kurallarla
  kurulur, birimleri denetlenir, eksik ya da çelişkili bağlaşım raporlanır. Öğrenen bir model burada yalnız öneri sırası ve
  eksik bağlaşım uyarısı olabilir; denklemi kendisi kurmaz.
- **Çıkarılanlar.** Fiziği bilgilendirilmiş sinir ağları (PINN): her problem için yeniden eğitilir, etkileşimli bir motorda
  çözücüden yavaştır. Dil modeli yok.
- **Korunanlar.** Tamamen yerel çalışma; belirsizlik ölçümü ve klasik çözücüye dönüş; korunum denetimleri; model tahmini
  ile çözücü sonucunun her yerde ayrı etiketlenmesi; analitik (indirgenmiş) model ile geometrik model ayrımı.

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
bağlantısı, manyetik etkileşim, ısı aktarımı, akış etkileşimi, enerji aktarımı. Aynı çizge üç işe yarar: güvenilirlik
raporu (hangi model, hangi varsayım, hangi etki hesaplanmadı), bağlaşım derleyicisi ve öğrenen modellerin girdisi.

### 2. Bağlaşım derleyicisi

Mevcut çözücüler operatör kütüphanesidir: rijit cisim ve temas, MNA devre, ısı ağı, FEM, CFD, SPH sıvı, toprak, ip ve
kumaş, manyetik ve indüksiyon. Derleyici çizgeden hangi operatörün hangi nesneye ve alana uygulanacağını kurallarla seçer,
birimleri denetler, çözücüler arası aktarımları enerji defterine bağlar, adım ve yakınsama ölçütlerini belirler; kapsam
dışında kalan bir fenomeni sessizce yanlış hesaplamak yerine "desteklenmiyor" diye raporlar. Her alan için iki yol kalır:
analitik model (hızlı, geçerlilik aralığı yazılı) ve geometrik model (davranış temastan ve alandan çıkar); hangisinin
kullanıldığı sonuçta görünür.

### 3. Öğrenen hızlandırıcılar

Güvenli olandan riskliye üç tür:

1. **Çözücü hızlandırıcı.** Model, yinelemeli çözücüye ilk tahmin ya da ön koşullandırıcı verir: CFD'nin basınç çözümü,
   FEM ve devre Newton adımları, temas impulsları. Sonuç çözücünün kendi toleransındadır: doğruluk değişmez, yineleme
   sayısı düşer. Model yanılırsa yalnız hız kaybedilir.
2. **Alan vekilleri.** Hızlı kipte, pahalı alan çözümünün yerine geçen model: kullanıcının çizdiği gövde, kanat, pervane,
   su çarkı ya da tekne için akış kuvvetleri; mıknatıs ve bobin geometrisinden alan, kuvvet, karşılıklı endüktans; bir
   parçanın gerilme alanı. Topluluk (birkaç bağımsız model) belirsizliği eşiği aşınca, girdi eğitim dağılımının dışına
   düşünce ya da korunum denetimi bozulunca o adım klasik çözücüyle çözülür. Doğru kipte vekil sonuç vermez.
3. **Hata ve inceltme tahmincisi.** Hangi bölgenin ve adımın hassas çözülmesi gerektiğini önerir (uyarlanabilir adım ve
   ağ inceltme kararları); çözümü yine klasik çözücü yapar.

Kullanılan mimariler: ağ ve parçacık alanları için çizge sinir ağları (MeshGraphNets türü, türdeş olmayan çizge),
ızgara alanları için sinir operatörleri (Fourier ve DeepONet türü), dönme ve ötelemeye eşdeğişkin katmanlar (kuvvet ve
tork yönleri), korunum için doğrudan düzeltme katmanları (çıktı kütleyi, momentumu ve enerjiyi tutacak şekilde
izdüşürülür), belirsizlik için topluluk.

### 4. Güvenilirlik kapısı

Her adımda: NaN ve sonsuz, enerji, momentum, açısal momentum, kütle ve yük korunumu, temas girişi, eklem kısıt hatası,
denklem kalıntısı. Model tahmini bu denetimlerden geçmezse reddedilir ve adım klasik çözücüyle yeniden yapılır. Sonuçlar
`analysis.reliability`'de sınıflanır: analitik olarak doğrulandı, ölçümle doğrulandı, sayısal olarak yakınsadı, işlevsel
olarak çalışıyor, geçerlilik sınırı dışında, desteklenmeyen fenomen, sayısal olarak kararsız; model tahmini olan her sayı
öyle işaretlidir.

## Veri

- **Öğretmen motorlar.** Yalnız veri üretmek için ayrı süreçte çalışırlar; uygulamaya girmezler, eğitilen model bizimdir:

  | Alan | Motorlar |
  | --- | --- |
  | Akış | OpenFOAM, SU2 |
  | Yapı, ısı, manyetik alan | CalculiX, Elmer |
  | Rijit cisim, temas, eklem, ip | MuJoCo, Drake, Project Chrono |
  | Toprak, tanecikli ortam, araç–zemin | Project Chrono |
  | Mıknatıs ve bobin alanı | Magpylib (analitik) |

- **Çapraz denetim.** Bir örnek, iki bağımsız kaynak (iki motor ya da motor ve analitik çözüm) toleransı içinde uyuşursa ve
  zaman adımı ile ağ yarıya indirildiğinde değişmiyorsa "güvenilir" etiketiyle eğitime girer; uyuşmayan örnek dışarıda
  kalır ve hangi motorun neden saptığı ayrıca incelenir. Böylece bir motorun kendi yaklaşıklığı da modele geçmez.
- **Öbür kaynaklar.** Analitik çözümler (bağımsız kıyas kataloğu, aşağıda); lisansı uygun açık veri kümeleri (silindir
  arkasında akış, kanat profili, şekil değiştiren levha, PDE kıyas kümeleri); RobotWin'in doğru kipi, yalnız bağımsız bir
  kaynakla uyuştuğu yerde; gerçek ölçümler (laboratuvar ve kullanıcı ölçümleri, sonra).
- **Rastgele fizik laboratuvarı** hem doğrulama aracı hem veri üreticisidir: seed'li rastgele geometri, malzeme, kütle
  dağılımı, eklem, ip, mıknatıs, bobin, akış bölgesi ve başlangıç koşulu; geometrik geçerlilik denetimi; koşu; ölçüm;
  korunum ve zaman adımı yakınsaması denetimi. Denetimi geçmeyen örnek veri kümesine girmez, hata kaydı olur ve
  sadeleştirilip regresyon testine dönüşür.
- **Kayıt.** Ham fiziksel durumlar (float64), alanlar, çözücü kalıntıları, kuvvetler, enerji aktarımları; görüntü değil.
  Biçim: Parquet ve NPZ. API'nin sayıları tam hassasiyetle yazması önkoşuldur (Json.cs düzeltmesi).

## Eğitim

- **Yer:** veri üretimi ve eğitim bu deponun dışında, geçici bulut kaynaklarında yapılır; iş bitince kaynaklar silinir.
- **Doğrulama:** eğitimde hiç görülmemiş geometrilerden ayrılmış test kümesi; ölçütler hata, korunum ihlali ve aynı
  makinede klasik çözücüye göre hız.
- **Teslim:** ONNX (FP16 ve FP32) ve bir model kartı (öğretmen motorlar, veri sürümü, kapsam aralığı, doğrulama sonuçları,
  SHA-256); kurulumun isteğe bağlı bir bileşeni olarak `packs` sürümünden iner.

## Çalışma zamanı

- `RobotTwin.CoreSim.Learned`: ONNX Runtime ile çıkarım (Windows'ta GPU için DirectML, Linux'ta CPU). Çekirdek bu
  derlemeye bağlı değildir: model ya da derleme yoksa her şey klasik çözücüyle çalışır.
- Toplu çıkarım çizge üzerinden, yalnız değişen bölgeler için; model ve sonuç önbelleği.
- Bir vekil, aynı doğrulukta bağımsız bir kıyasla klasik çözücüden hızlı olduğu ölçülmeden açılmaz.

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
1. Doğruluk tabanı: doğrulanan dört hata (hassasiyet, sıfır sürtünme, tek başına tork, geçersiz durum kapısı), sonra
   araştırılacaklar (kutuplu mıknatıs, bobinler arası indüksiyon, sigorta enerjisi, kütle oranı, zincir, dişli, ip).
2. Bağımsız kıyas kataloğu ve rastgele fizik laboratuvarı; güvenilirlik sınıfları.
3. Fizik çizgesi ve bağlaşım derleyicisi.

**Yapay zekâ hattı:**
1. Veri hattı (depo dışında): rastgele geometri, öğretmen motor vakaları, toplu koşular, çapraz denetim, veri kümesi;
   eğitim ve ONNX'e çıkış.
2. İlk vekil: kullanıcı geometrisinde akış kuvvetleri (bugün yalnız parça türüne özgü analitik modeller var), OpenFOAM ve
   SU2 öğretmen, küre ve silindir sürüklemesiyle doğrulama. Ölçüt: hızlı kipte bir adım 1 ms altında, öğretmenlere göre
   kuvvette %5 içinde, kapsam dışında klasiğe dönüş.
3. Çalışma zamanı (`RobotTwin.CoreSim.Learned`, ONNX Runtime) ve dünyaya bağlanması.
4. Çözücü hızlandırıcı: CFD basınç çözümü ve FEM için öğrenilmiş ilk tahmin. Ölçüt: aynı toleransta yineleme %40 az.
5. Manyetik alan vekili (Magpylib ve Elmer öğretmen) ve hata/inceltme tahmincisi.

Önerinin ilk prototipi (rijit cisim ve ısı) dördüncü sıraya alınmadı: o çözücüler zaten gerçek zamanın çok altında çalışıyor;
bir modelin onlardan ucuz olması ve aynı doğruluğu vermesi zor, kazancı ölçülemeyecek kadar küçük.
