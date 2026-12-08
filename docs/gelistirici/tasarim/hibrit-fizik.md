# Hibrit fizik motoru

8 Aralık 2026. Kaynaklar: hibrit fizik motoru önerisi (şartname) ve 0.14.1'in dış test raporu (11 test turu, Linux başsız
paketiyle). Koddan önceki tasarım; 0.15 aşamasının ilk hedefi.

Sahibi: Ana oturum. Çekirdek: `CoreSim/src/RobotTwin.CoreSim/` (Mechanics, Sandbox, Automation). Çalışma zamanı: ayrı
bir derleme, `RobotTwin.CoreSim.Learned` (yeni). Veri üretimi ve eğitim hattı bu deponun dışındadır; depoya yalnız
modeli çalıştıran kod ve model kartının biçimi girer.

## Hedef

Tek motor, tek dünya, tek fizik çizgesi, tek model. Motor bir mekanizmanın adını ya da amacını bilmeden geometriden,
malzemelerden ve yerleşimden fiziksel ilişkileri belirler ve bunları matematiksel çözümlere dönüştürür; her mekanizmaya ayrı
davranış kodu gerekmez. Hızlı simülasyon ile yüksek hassasiyetli render aynı dünyayı, aynı çizgeyi ve aynı fizik anlayışını
kullanır ve birbirini besler. Yapay zekâ matematiğin yerine geçmez; matematiğin daha genel, hızlı ve verimli kullanılmasını
sağlar. Gerekli temel operatörler ve çözücüler motorun içinde bulunur; model olmayan bir çözücünün yerine geçmez.

## Modelin üç rolü

1. **Anlama.** Dünyayı fizik çizgesine çevirir: hangi nesnelerin nasıl etkileştiğini (temas, kuvvet ve tork aktarımı,
   elektrik bağlantısı, manyetik etkileşim, ısı ve akış etkileşimi, kısıtlar, enerji aktarımı), hangi fenomenlerin etkin
   olduğunu ve nerede hassasiyet gerektiğini bulur. Örnek: bakır sargı, demir çekirdek, mıknatıs ve mil → akım alan doğurur,
   alan kuvvet ve tork verir, tork rotoru döndürür, dönen rotor elektromanyetik sistemi etkiler, direnç ısınır, sıcaklık
   elektriksel ve mekanik özellikleri, ısıl genleşme geometriyi değiştirir. İki kip de bu anlayışı kullanır.
2. **Hızlı kip.** Model fiziğin gelişimini gerçekten hesaplar: kuvvet, tork, hız ve ivme; pahalı adımların arasındaki
   durumlar; elektriksel, mekanik, ısıl, manyetik ve akış etkileşimlerinin yaklaşığı; şekil değiştirme ve alan değişimleri.
   Hangi bölgenin daha hassas hesaplanacağına, çözücülerin ne sıklıkla çalışacağına karar verir; değişimin az olduğu
   bölgelerde maliyeti düşürür. Çarpışma, kırılma, ani kuvvet değişimi gibi kritik olaylarda klasik çözücü devralır; klasik
   çözücü belirli aralıklarla durumu düzeltir. Bu sayılar simülasyonun kendisidir: kullanıcıya ayrıca "tahmin" diye
   gösterilmez. Fiziksel denetimi geçmeyen bir öngörü arka planda klasik hesapla değiştirilir.
3. **Render kipi.** Model problemin matematiğini kurar: geometri ve malzemeleri inceler, etkin fenomenleri ve etkileşim
   çizgesini çıkarır, operatörleri, sınır ve başlangıç koşullarını, alanlar arası bağlaşımı, çözücüleri, çözücüler arası veri
   ve enerji aktarımını, bağımlı denklemlerin hesap sırasını, gerektiğinde eş zamanlı ya da yinelemeli çoklu fizik çözümünü
   önerir. Sayıları klasik çözücüler (FEM, CFD, MNA, ODE, DAE, elektromanyetik alan) verir; model nihai sonucu üretmez.

**Birleşim noktası:** hızlı kip render'a hangi bölgelerin ve bağlaşımların önemli olduğunu söyler; render'ın aynı dünyadaki
hassas sonuçları hızlı kipin öngörülerini düzeltir ve onun eğitim verisine girer. Hızlı kipin sonuçları hassas kipte
doğrulanmadan nihai mühendislik verisi sayılmaz.

## Matematiksel fizik derleyicisi

Model serbest biçimde denklem üretmez; doğrulanmış operatör kütüphanesinden seçer: Newton–Euler, Maxwell, Kirchhoff,
Faraday, Fourier ısı iletimi, Navier–Stokes, elastisite, termodinamik denklemler, malzeme bağıntıları, temas ve sürtünme
kısıtları. Model hangi operatörün hangi nesneye ve alana uygulanacağını önerir; derleyici denklem sistemini kurar, birim
denetler, bağımlılıkları belirler, eksik ya da çelişkili denklemleri bulur, sınır koşullarını doğrular, matrisleri kurar,
çözücüler arası bağlantıları kurar, zaman adımlarını ve yakınsama ölçütlerini koyar. Model ilişkileri keşfeden ve öneren
katman, derleyici onları doğrulayan ve çalıştırılabilir yapan katmandır. Model yoksa derleyici bugünkü kurallarla kurar.

## Fizik yasaları ve güven

- Enerji, momentum, açısal momentum, kütle ve elektriksel yük korunumu, etki-tepki, mekanik kısıtlar, temas girişi,
  denklem kalıntıları, boyut ve birim tutarlılığı eğitimde ve çalışırken denetlenir; mümkün olan yerde kayıp fonksiyonunda
  değil, ağın yapısında ya da çıktıyı düzelten katmanlarda uygulanır.
- Tek model. Güven, ayrı modellerin topluluğundan değil fiziksel denetimlerden gelir; ayrıca eğitim dağılımının dışındaki
  geometriler ve düzenekler tanınır. Toleransın dışına çıkan öngörü reddedilir, gerçek çözücü çalışır; hata biriktiğinde durum
  düzeltilir, gerektiğinde son doğrulanmış durumdan yeniden hesaplanır.
- Sonuçlar `analysis.reliability`'de sınıflanır: analitik olarak doğrulandı, ölçümle doğrulandı, sayısal olarak yakınsadı,
  işlevsel olarak çalışıyor, geçerlilik sınırı dışında, desteklenmeyen fenomen, sayısal olarak kararsız.

## Fizik çizgesi

Düğümler: nesneler, geometrik yüzeyler, ağ düğümleri, elektrik bağlantıları, malzeme bölgeleri, fiziksel alanlar.
Kenarlar: mekanik temas, kuvvet ve tork aktarımı, elektrik bağlantısı, manyetik etkileşim, ısı aktarımı, akış etkileşimi,
mekanik kısıtlar, enerji aktarımı. Model nesnenin ne olduğunu ezberlemez, fiziksel özelliklerini ve etkileşimlerini öğrenir.
Ortak bir dünya kodlayıcısı ve alanlara özgü uzmanlaşmış başlıklar; türdeş olmayan çizge sinir ağı, dönmeye ve ötelemeye
eşdeğişkin katmanlar.

## Doğruluk tabanı (dış rapor, P0–P1)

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

## Eğitim

- **Öğretmenler bağımsız.** Model yalnız RobotWin'in sonuçlarıyla eğitilmez, yoksa onun hatalarını da öğrenir. Bağımsız açık
  kaynak motorlar (akış: OpenFOAM, SU2; yapı, ısı, manyetik alan: CalculiX, Elmer; rijit cisim, temas, eklem: MuJoCo, Drake,
  Project Chrono; mıknatıs ve bobin alanı: Magpylib), analitik çözümler ve gerçek ölçümler; bir örnek iki bağımsız kaynak
  uyuşur ve zaman adımı ile ağ inceltildiğinde değişmezse eğitime girer. Böylece model hattı, motor düzeltmelerini
  beklemeden onlarla paralel yürür.
- **Ne kaydedilir.** Görüntü değil: fiziksel durumlar, alanlar, çözücü kalıntıları, kuvvetler, enerji aktarımları, etkin
  bağlaşımlar (her bağlaşım teker teker kapatılınca sonucu toleransın ötesinde değiştiren bağlaşım etkindir) ve doğru
  formülasyon (operatörler, denklem çizgesi, sınır koşulları, çözücü bağlantıları).
- **Aşamalar.** Newton mekaniği; temas ve sürtünme; çok cisimli mekanizmalar; elastik şekil değiştirme; elektrik ve ısı;
  elektromanyetik etkileşim; akış ve gaz; iki alanın bağlaşımı; karmaşık çoklu fizik; görülmemiş geometri ve mekanizmalar.
- **Yer.** Bu deponun dışında; büyük koşular geçici bulut kaynaklarında, iş bitince kaynaklar silinir.
- **Teslim.** ONNX ve bir model kartı (öğretmenler, veri sürümü, kapsam, doğrulama, SHA-256); kurulumun isteğe bağlı bir
  bileşeni olarak `packs` sürümünden iner.

## Yerel çalışma

Tamamen yerel: küçük, uzmanlaşmış ağlar; ONNX Runtime ile CPU ve GPU (FP16/FP32 öngörü, gerektiğinde FP64 klasik çözüm);
bölgelere göre hesap, yalnız değişen bölgelerin güncellenmesi, çizge üzerinden toplu çıkarım, model ve hesap önbelleği,
donanıma göre ayarlanan hassasiyet. Çekirdek `RobotTwin.CoreSim.Learned`'e bağlı değildir: model yoksa her şey bugünkü
kurallarla ve klasik çözücülerle çalışır. Modelin çalışma maliyeti klasik çözücününkini geçmez; hız kazancı bağımsız
kıyaslarla ölçülür.

## İlk prototip: mekanik ve ısıl

Rastgele geometrili rijit cisimler, temas ve sürtünme, hareket ve kuvvet öngörüsü, sürtünmeden ısı, ısı aktarımı,
sıcaklığa bağlı özellikler (sürtünme katsayısı, ısıl genleşme); hızlı simülasyon modelle, hassas çözüm matematiksel
bağlaşımla. Ölçütler: klasik çözücüye göre anlamlı hızlanma, belirlenen toleranslar içinde sonuç, görülmemiş geometrilerde
genelleme, uzun koşularda kararlılık, güvenilmez öngörüde kendiliğinden klasik çözücüye dönüş, hassas kipte bağımsız
matematiksel referanslarla uyum. Başarılı olunca elektromanyetik, elektriksel, yapısal ve akış fiziği eklenir.

## Bağımsız kıyas kataloğu (ilk dilim)

Mekanik: serbest düşme, sürtünmesiz ve sürtünmeli eğik düzlem, Atwood makinesi (fiziksel ip ve makara), evolvent dişli
çifti (aktarım oranı temastan), krank-biyel, çift sarkaç enerjisi, 1000:1 kütle oranında yığın. Isı: Fourier iletimi,
Newton soğuması, sürtünmeden ısı (kayan bloğun kaybettiği enerji = ürettiği ısı). Elektromanyetik: aynı ve zıt kutuplu
mıknatıs kuvveti mesafeye göre, mıknatısın manyetik torku, iki eş eksenli bobinin karşılıklı endüktansı (Neumann), bakır
borudan düşen mıknatıs. Akış: Hagen–Poiseuille, Torricelli boşalması, küre ve silindir sürüklemesi. Nedensellik
denetimleri: dişliler ayrılınca aktarım kesilir, ip kesilince yük düşer, mıknatıs ters çevrilince kuvvet yön değiştirir,
akım sabitlenince indüksiyon söner.

## Sıra

**Motor hattı:**
1. Doğruluk tabanı: doğrulanan dört hata düzeltildi; sonra araştırılacaklar (kutuplu mıknatıs, bobinler arası indüksiyon,
   sigorta enerjisi, kütle oranı, zincir, dişli, ip).
2. Bağımsız kıyas kataloğu ve rastgele fizik laboratuvarı; güvenilirlik sınıfları.
3. Fizik çizgesi ve matematiksel fizik derleyicisi.

**Model hattı:**
1. İlk prototip (mekanik ve ısıl): rastgele düzenekler, bağımsız öğretmenler, anlama (etkin bağlaşımlar), hızlı kip
   öngörücüsü (durum gelişimi, kuvvetler, ısı), render formülasyonu; yukarıdaki ölçütler.
2. Çalışma zamanı ve derleyiciye bağlanma; iki kipin birbirini beslemesi.
3. Sonraki aşamalar: çok cisimli mekanizmalar, elastik şekil değiştirme, elektrik, elektromanyetik, akış, iki alanın
   bağlaşımı, karmaşık çoklu fizik.
