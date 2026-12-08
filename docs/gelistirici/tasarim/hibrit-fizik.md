# Hibrit fizik motoru: genel fizik kuralları ve öğrenen hızlandırıcılar

8 Aralık 2026. Kaynaklar: hibrit fizik motoru önerisi ve 0.14.1'in dış test raporu (11 test turu, Linux başsız paketiyle).
Koddan önceki tasarım; 0.15 aşamasının ilk hedefi.

Sahibi: Ana oturum. Çekirdek: `CoreSim/src/RobotTwin.CoreSim/` (Mechanics, Sandbox, Automation). Eğitim araçları:
`tools/ml/` (yeni). Çalışma zamanı: ayrı bir derleme, `RobotTwin.CoreSim.Learned` (yeni).

## Değerlendirme

Yön doğru: hedef, her mekanizmaya ayrı davranış yazmak değil, mekanizmaları ortaya çıkaran genel fizik kurallarını
çözmek. Öneriden şunlar değişti:

- **Sıra.** Öğrenen bir model, eğitildiği çözücünün hatalarını da öğrenir. Dış raporun doğruladığı hatalar (aşağıda
  "Doğruluk tabanı") ve genel fizik eksikleri (gerçek diş teması, ip ve makara, kutuplu mıknatıs, geometriden indüksiyon)
  önce klasik çözücülerde giderilir; veri ancak yakınsadığı ve korunum denetiminden geçtiği kanıtlanan koşulardan alınır.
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
| API sayılarını 9 ondalığa yuvarlıyor (0,04 µL/s → 0) | doğrulandı: `Automation/Json.cs` `N()` |
| Açıkça sıfır girilen sürtünme varsayılana dönüyor | doğrulandı: `Sandbox/WorldPhysics.Friction.cs` (`> 0` denetimi) |
| Sabit tork, sabit kuvvet yoksa uygulanmıyor | doğrulandı: `Sandbox/WorldPhysics.ConstantForce.cs` (`cforce` anahtarı şartı) |
| NaN/sonsuz durumun yayılması | geçersiz durum kapısı: son geçerli durum, sorumlu cisim/eklem/temas, yeniden üretilebilir deney |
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

- **Kaynaklar.** (1) RobotWin'in doğru kipi, yalnız zaman adımı ve ağ yarıya indirildiğinde değişmeyen (yakınsamış) ve
  korunum denetiminden geçen koşular. (2) Bağımsız referans çözücüler, yalnız veri üretmek için ayrı süreçte: OpenFOAM
  (akış), CalculiX ve Elmer (yapı, ısı, manyetik). (3) Analitik çözümler: bağımsız kıyas kataloğu (aşağıda). (4) Açık veri
  kümeleri, lisansı uygun olanlar: ağ tabanlı akış ve yapı kümeleri (silindir arkasında akış, kanat profili, şekil değiştiren
  levha), PDE kıyas kümeleri. (5) Gerçek ölçümler: laboratuvar ve kullanıcı ölçümleri (sonra).
- **Rastgele fizik laboratuvarı** hem doğrulama aracı hem veri üreticisidir: seed'li rastgele geometri, malzeme, kütle
  dağılımı, eklem, ip, mıknatıs, bobin, akış bölgesi ve başlangıç koşulu; geometrik geçerlilik denetimi; koşu; ölçüm;
  korunum ve zaman adımı yakınsaması denetimi. Denetimi geçmeyen örnek veri kümesine girmez, hata kaydı olur ve
  sadeleştirilip regresyon testine dönüşür.
- **Kayıt.** Ham fiziksel durumlar (float64), alanlar, çözücü kalıntıları, kuvvetler, enerji aktarımları; görüntü değil.
  Biçim: Parquet ve NPZ. API'nin sayıları tam hassasiyetle yazması önkoşuldur (Json.cs düzeltmesi).

## Eğitim (Google Cloud)

- **Veri üretimi:** Linux başsız paket (`RobotWin-Headless-<sürüm>-linux-x64`) ve referans çözücü kapsayıcıları Compute
  Engine'in kesintiye uğrayabilen (spot) CPU makinelerinde, Cloud Batch işleri olarak; çıktılar Cloud Storage'a.
- **Eğitim:** PyTorch ve PyTorch Geometric, spot GPU (L4) ya da Vertex AI özel eğitim işi; her deney yapılandırması ve
  veri sürümüyle kayıtlı.
- **Doğrulama:** eğitimde hiç görülmemiş geometrilerden ayrılmış test kümesi; ölçütler hata, korunum ihlali ve aynı
  makinede klasik çözücüye göre hız.
- **Teslim:** ONNX (FP16 ve FP32) ve bir model kartı (veri sürümü, kapsam aralığı, doğrulama sonuçları, SHA-256); kurulumun
  isteğe bağlı bir bileşeni olarak `packs` sürümünden iner. Kimlik bilgileri depoya girmez.
- **Gerekenler:** bir Google Cloud projesi, faturalandırma, bir Cloud Storage kovası ve eğitim işlerine ait bir hizmet hesabı.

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

1. Doğruluk tabanı: doğrulanan dört hata (hassasiyet, sıfır sürtünme, tek başına tork, geçersiz durum kapısı), sonra
   araştırılacaklar (kutuplu mıknatıs, bobinler arası indüksiyon, sigorta enerjisi, kütle oranı, zincir, dişli, ip).
2. Bağımsız kıyas kataloğu ve rastgele fizik laboratuvarı; güvenilirlik sınıfları.
3. Fizik çizgesi ve bağlaşım derleyicisi.
4. Veri hattı (`tools/ml/`, Google Cloud) ve ilk vekil: kullanıcı geometrisinde akış kuvvetleri (bugün yalnız parça türüne
   özgü analitik modeller var; doğru kipte CFD ile, bağımsız olarak OpenFOAM ve küre/silindir sürüklemesiyle doğrulanır).
   Ölçüt: hızlı kipte bir adım 1 ms altında, klasik CFD'ye göre kuvvette %5 içinde, kapsam dışında klasiğe dönüş.
5. Çözücü hızlandırıcı: CFD basınç çözümü ve FEM için öğrenilmiş ilk tahmin. Ölçüt: aynı toleransta yineleme %40 az.
6. Manyetik alan vekili ve hata/inceltme tahmincisi.

Önerinin ilk prototipi (rijit cisim ve ısı) dördüncü sıraya alınmadı: o çözücüler zaten gerçek zamanın çok altında çalışıyor;
bir modelin onlardan ucuz olması ve aynı doğruluğu vermesi zor, kazancı ölçülemeyecek kadar küçük.
