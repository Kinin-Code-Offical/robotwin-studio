# 0.13 fizik tasarımları

Yol haritasının 0.13 maddelerinin tasarımları. Bir madde koda geçmeden önce burada tasarlanır ve proje sahibi onaylar. Her başlık bir madde; başlıktaki kimlik yol haritasındaki kimliktir. Bir tasarım şunları söyler: model, denklemler, doğrulanacağı referans (ölçüm, analitik çözüm ya da yayımlanmış değer), testler, performans ve enerji defterine etkisi.

Sahibi: Fizik oturumu. Arayüz tasarımları [Arayüz yönü](../../yol-haritasi/arayuz/#tasarim-013) sayfasında.

## Manyetik alan: teller, bobinler ve mıknatıslar {#em-alan}

Yol haritasında: `em-alan` (0.13, P1). Akım taşıyan her kablonun ve bobinin manyetik alanı Biot–Savart ile, mıknatısınki kendi mıknatıslanmasıyla hesaplanır; alanlar üst üste biner. İki paralel tel birbirini çeker ya da iter (Ampère), pusula ve manyetometre sensörü dünyanın alanını ve yakındaki kabloları görür, Hall sensörü mıknatısı okur. Alan çizgileri ve şiddet haritası görünümde açılır. Bitti: düz telin ve solenoidin alanı formülüyle, iki telin kuvveti Ampère tanımıyla birebir.

Tasarım: yazılacak.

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
