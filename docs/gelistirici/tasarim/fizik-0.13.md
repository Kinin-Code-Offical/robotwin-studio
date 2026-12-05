# 0.13 fizik tasarımları

Yol haritasının 0.13 maddelerinin tasarımları. Bir madde koda geçmeden önce burada tasarlanır ve proje sahibi onaylar. Her başlık bir madde; başlıktaki kimlik yol haritasındaki kimliktir. Bir tasarım şunları söyler: model, denklemler, doğrulanacağı referans (ölçüm, analitik çözüm ya da yayımlanmış değer), testler, performans ve enerji defterine etkisi.

Sahibi: Fizik oturumu. Arayüz tasarımları [Arayüz yönü](../../yol-haritasi/arayuz/#tasarim-013) sayfasında.

## Manyetik alan: teller, bobinler ve mıknatıslar {#em-alan}

Yol haritasında: `em-alan` (0.13, P1). Akım taşıyan her kablonun ve bobinin manyetik alanı Biot–Savart ile, mıknatısınki kendi mıknatıslanmasıyla hesaplanır; alanlar üst üste biner. İki paralel tel birbirini çeker ya da iter (Ampère), pusula ve manyetometre sensörü dünyanın alanını ve yakındaki kabloları görür, Hall sensörü mıknatısı okur. Alan çizgileri ve şiddet haritası görünümde açılır. Bitti: düz telin ve solenoidin alanı formülüyle, iki telin kuvveti Ampère tanımıyla birebir.

Durum: yapıldı (bu kural gelmeden başlamıştı); tasarım yapılanı anlatır, onayınızı bekler. Kod: `Mechanics/MagneticField.cs`, `Sandbox/WorldPhysics.Field.cs`.

**Model.** Dünyanın bütün kaynakları tek bir B alanında toplanır:

- Akım taşıyan kablo: ipinin her düz parçası sonlu doğru parçasının tam Biot–Savart çözümü, B = μ0·I/(4π·d)·(cos θ1 − cos θ2) φ̂. Akım devrenin kablo aygıtından, A ucundan B ucuna. Bakırın yarıçapı a içinde alan d/a² ile eksende sıfıra iner (yuvarlak iletkende Ampère yasası), iki tel dokunsa da sonlu kalır.
- Bobin (solenoid, tutucu elektromıknatıs): sonlu solenoid; yüzey akımı K = N·I/h, yarıçapı sargının ortalaması (kutup ile gövde yanı arası), parçanın Z ekseni boyunca.
- Kalıcı mıknatıs: düzgün mıknatıslanmış silindir, yan yüzünde K = Br/μ0. Sonlu solenoidin alanı içte ve dışta kapalı biçimli: Derby ve Olbert (Am. J. Phys. 78, 229, 2010), Bulirsch'ün genel tam eliptik integrali cel(kc, p, c, s) ile. Yuvarlak parçanın yarıçapı kendisinin; köşeli bloğunki yüzüyle eş alanlı daire.
- Dünya: ortamın şiddeti, eğimi ve sapması.

**Kuvvet.** Kablonun her parçasına F = I·∫dl × B; parça başına dört Gauss noktası. Başka bir tel parçanın boyundan yakınsa parça, alt parçaları aradaki boşluk kadar kısa olana dek bölünür (en çok 64). Kuvvet ipin parçacıklarına, fişteki parçacıklarınki fişin takılı olduğu parçaya verilir. Mıknatıs ya da bobin aynı kuvvetle geri itilir, parçaların kollarının döndürmesiyle: Σ (r − c) × (−F). Dünya'nın düzgün alanında kuvvet tam: I·(Δr × B).

**Hız.** Bir telin öteki tellerden ve mıknatıslardan gördüğü alan, onların durduğu yerde amper başına (parça başına ∫dl × B) saklanır. Her adımda kuvvet = saklanan × akımlar, akım değişse de doğru. Yeniden kurma koşulu: Σ_parça |F_parça|·δ/(boşluk − δ) > ağırlığın binde biri. Burada δ, parçanın kendi uçlarının ve ona en yakın kaynağın kurulduğundan beri yer değiştirmesi. Başka telin 3 mm içindeki parçaları (kesişme, dokunma) her adımda durdukları gibi hesaplanır (kurarken 6 mm, gecikmeli). Olası en büyük itişi hafif telin ağırlığının binde birinin altındaki çiftler atlanır: kutuların arası, B ≤ μ0·I·L/(4π·d²). Duran tellerin maliyeti yok denecek kadar az. Kurmalar çekirdeklerde yan yana. Ölçüm: birbirine dolanmış, 3 A taşıyan 24 kablo yerleşince adım başına ≈0,7 ms.

**Okuyanlar.** Pusula (HMC5883L) alanı bulunduğu yerde Dünya'nınkinin üstüne okur. Yeni parça SS49E doğrusal Hall sensörü kendi Z ekseni boyuncakini besleme oranlı gerilim olarak verir: alansızken beslemenin yarısı, 5 V'ta 1,4 mV/G, 0,86–4,21 V'ta doyar (Honeywell, tipik). Görünüm için `MagneticFieldAt`, `MagneticFieldLines` (her mıknatıstan ve bobinden geçen, akım taşıyan her telin çevresinde dolanan çizgiler, RK4) ve `MagneticFieldSlice`.

**Doğrulama.** `MagneticFieldTests`:

- düz tel μ0·I/(2π·r) ile 1e-6 içinde;
- solenoidin ortası μ0·n·I·b/√(a² + b²) ile 1e-9 içinde; ekseni dışı, sarımlarının tek tek toplamıyla %0,2 içinde;
- mıknatısın eksenel alanı formülüyle 1e-9 içinde;
- iki paralel telin kuvveti, sonlu teller için Ampère, μ0·I1·I2/(2π)·(√(L² + d²) − d)/d, 1e-6 içinde;
- dünyada gidiş ve dönüş kablolarının itişi, iplerin kendi Biot–Savart toplamıyla tabanı içinde;
- pusula, N42 diskin alanını 0,1 mG içinde;
- Hall çıkışı formülüyle;
- alan çizgileri mıknatısın içinden kapanır.

Satırlar Doğrulama sayfasında (Manyetik alan).

**Enerji defteri.** Kabloya ve mıknatısa giden iş "manyetik alan" satırında, Elektrik hesabından.

**Sınırlar.**

- Telin kendi alanının kendisine etkisi (çember kuvveti) yok.
- Bobinde demir çekirdek yok (havada); tutucu elektromıknatısın dış alanı bundan büyük çıkar.
- İki mıknatıs hâlâ mıknatıs ve çelik gibi çeker, itmez.
- İndüksiyon yok: hareket eden mıknatıs bobinde gerilim üretmez (`em-induksiyon`).
- Kalan iş arayüzde: alan çizgileri ve şiddet haritası.

## İndüksiyon, bobin çekirdeği ve kıvılcım {#em-induksiyon}

Yol haritasında: `em-induksiyon` (0.13, P1). Bobinden geçen mıknatıs gerilim üretir (Faraday), dönen mıknatıs jeneratör olur, iletken plakada girdap akımı frenler. Bobin çekirdeği doyar, iki bobin birbirine bağlanır (transformatör). Bobin akımı kesilince kontakta kıvılcım çakar: hava, aralığa ve basınca göre (Paschen) delinir; röle ve anahtar kontakları her açılışta aşınır. Kıvılcım ve ark görünür ve ses çıkarır. Bitti: düşen mıknatısın bobinde ürettiği gerilim ve bakır borudaki yavaş düşüşü ölçümle örtüşüyor; 1 mm aralığın delinme gerilimi Paschen eğrisinde.

Tasarım: yazılacak.

## Soğuk ve sıcağın elektrik parçalarına etkisi {#isi-etken}

Yol haritasında: `isi-etken` (0.13, P1). Her parça kendi sıcaklığında çalışır: direnç sıcaklık katsayısıyla, LEDin ileri gerilimi ve parlaklığı, pilin kapasitesi ve iç direnci soğukta, motorun sargı direnci ısınınca, kondansatörün kapasitesi, kristalin frekansı, LCDnin tepkisi soğukta. Sıcaklık dünyanın ısısından gelir (ortam, güneş, yakın sıcak parça). Bitti: -20 °Cde LiPonun verdiği enerji ve +60 °Cde LEDin ışığı üretici eğrisinde.

Tasarım: yazılacak.

## Küçük sıvı kaynakları hedef hacmi verir {#h-sivi-kaynak}

Yol haritasında: `h-sivi-kaynak` (0.13, P1). 6 mLlik kaynak enerji verisine göre ≈4 mL veriyor. Kaynağın verdiği hacim ve anlık debisi hedefe eşit ya da sapması raporlanır.

Tasarım: yazılacak.

## Çok oranlı zaman adımı {#cok-oranli}

Yol haritasında: `cok-oranli` (0.13, P1). Her fizik adası kendi alt adımıyla ilerler: esnek bir plaka 10 µsde giderken dünyanın geri kalanı kendi adımında kalır; birleşme belirlenimci.

Tasarım: yazılacak.

## Sıvının kütlesi, hacmi ve debisi ölçülür {#sivi-olcum}

Yol haritasında: `sivi-olcum` (0.13, P1). Bir kaptaki ve bir kesitten geçen sıvının kütlesi, gerçekleşen hacmi ve anlık debisi; parçacık sayısı ve yoğunluk hatası raporu.

Tasarım: yazılacak.

## Kaldırma ve basınç merkezi görünür {#kaldirma-merkezi}

Yol haritasında: `kaldirma-merkezi` (0.13, P1). Yüzen her parçanın kaldırma merkezi, basınç merkezi ve batan hacmi görünümde ve APIde.

Tasarım: yazılacak.

## Yük kalkınca kalıcı şekil değiştirme ölçülür {#kalici-sekil-olcum}

Yol haritasında: `kalici-sekil-olcum` (0.13, P1). Yük kaldırıldıktan sonra kalan şekil değiştirme ayrıca ölçülür ve raporlanır; plastik şekil değiştirme ve enerjisi haritada.

Tasarım: yazılacak.

## Eklem ve dişli boşluğu {#eklem-boslugu}

Yol haritasında: `eklem-boslugu` (0.13, P1). Eklemlerde ve dişli çiftlerinde boşluk (backlash) ve onun konum hatasına, titreşime ve darbeye etkisi.

Tasarım: yazılacak.

## Statik ve dinamik sürtünmenin ayrıntılı tanımı {#surtunme-ayrinti}

Yol haritasında: `surtunme-ayrinti` (0.13, P1). Malzeme çifti başına statik ve kinetik katsayı, Stribeck eğrisi ve hıza bağlı sürtünme; denetçide ve APIde.

Tasarım: yazılacak.

## Mekanizmanın doğal frekansı ve rezonans uyarısı {#rezonans-uyari}

Yol haritasında: `rezonans-uyari` (0.13, P1). Bir mekanizmanın doğal frekansları hesaplanır; bir motor ya da titreşim kaynağı onlara yaklaşınca uyarı olayı çıkar.

Tasarım: yazılacak.

## Isıl gerilme ve bimetal katman analizi {#fem-isil-gerilme}

Yol haritasında: `fem-isil-gerilme` (0.13, P1). FEMde sıcaklık alanından ısıl gerilme ve şekil değiştirme; bimetal ve çok katmanlı şeritte katman başına iç gerilme.

Tasarım: yazılacak.

## FEM ağ iyileştirme, kalite haritası ve sınır koşulları {#fem-ag-iyilestirme}

Yol haritasında: `fem-ag-iyilestirme` (0.13, P1). Otomatik ve bölgesel ağ iyileştirme, ağ kalite haritası, kullanıcının tanımladığı sınır koşulları (yer değiştirme, basınç, yay, sıcaklık); modal ve dinamik sonuçların ayrıntılı görünümü.

Tasarım: yazılacak.

## Mekanik özellikler sıcaklıkla değişir {#malzeme-sicaklik}

Yol haritasında: `malzeme-sicaklik` (0.13, P1). E, akma ve çekme dayanımı, ısı iletimi ve özgül ısı sıcaklığa bağlı tablo; bütün çözücüler kullanır.

Tasarım: yazılacak.

## Çözücüler arası enerji ve momentum ayrı ayrı {#enerji-momentum}

Yol haritasında: `enerji-momentum` (0.13, P1). Enerji defterine ek olarak momentum ve kütle defteri; her çözücü çiftinin aktardığı ayrı satırda.

Tasarım: yazılacak.

## Model geçerlilik sınırı uyarılarının genişlemesi {#gecerlilik-uyari}

Yol haritasında: `gecerlilik-uyari` (0.13, P1). Her fizik modeli geçerlilik aralığından çıkınca (Reynolds, şekil değiştirme, sıcaklık, zaman adımı) uyarı olayı verir.

Tasarım: yazılacak.
