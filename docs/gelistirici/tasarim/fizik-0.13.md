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

Durum: tasarım, onayınızı bekliyor. `em-alan`ın alanı ve önbelleği üstüne kurulur.

**1. Faraday: bobinde gerilim.** Bobinin akı bağı λ = N·∫B·dA. Alan dışarıdan gelir: mıknatıslar, öteki bobinler, kablolar. İntegral, sargının ortalama yarıçapında kesitin üstünde alınır (Gauss: 4 yarıçap × 8 açı); uzun bobinde boyunca 4 dilim. Devrede bobin, R + L ile seri bir gerilim kaynağıdır: e = −dλ/dt, adımdan adıma (λn − λn−1)/Δt, enerji korunsun diye devrenin kendi adımıyla. Akı, öteki kaynakların birim akımı ya da birim yüzey akımı başına `em-alan`daki gibi saklanır. Hareket edince yeniden kurulur, akım değişince yeniden hesap gerekmez. Dönen mıknatısın önündeki bobin böylece jeneratördür; ayrı bir model yok.

**2. Öz ve karşılıklı endüktans.** Bobinin kendi L'si: sonlu solenoid, L = μ0·N²·A/h·kN, Nagaoka katsayısı eliptik integrallerden. Bugün devrede hiç yok (cf-manyetik'in sınırı). İki bobinin karşılıklı endüktansı M birinin birim akımının ötekinden geçen akısı, aynı Gauss integraliyle; M'ler devrede bağlı bobin olarak (transformatör). Bağ katsayısı k = M/√(L1·L2) raporlanır.

**3. Çekirdek ve doyma.** Bobine `core` = demir, ferrit ya da yok. Demir çekirdekte akı, `Magnetics.CoilCircuit`in Fröhlich B–H eğrili manyetik devresinden; L(i) = N·dΦ/di akımla düşer. Doyma devrede endüktansın akıma bağlı olmasıyla görünür. Çekirdekli bobinin dış alanı da `em-alan`da çekirdeğin akısıyla büyür.

**4. Girdap akımı: bakır boruda mıknatıs.** İletken parça (bakır, alüminyum boru ya da plaka) halkalara bölünür: borunun boyunca dilimler, plakada eş merkezli halkalar. Her halka bir R–L devresidir: R = 2π·r/(σ·t·h), L kendi halka endüktansı, halkalar arası M. Gerilim mıknatısın hareketinden (1. maddedeki gibi), akım halkanın denkleminden. Halka akımları `em-alan`a kaynak olarak girer; mıknatısa geri kuvvet I·dl × B'nin tepkisi. Isı halkanın I²R'sinden borunun ısı düğümüne. Referans: ince cidarlı boruda düşen dipolün son hızı, F = (45/1024)·μ0²·m²·σ·w·v/a⁴ (Levin ve ark., Am. J. Phys. 74, 815, 2006; Saslow 1992) ve aynı makaledeki ölçüm.

**5. Kıvılcım ve ark.** Bobinin akımı kesilince L·di/dt kontağın aralığında gerilim yükseltir. Aralık Paschen'e göre delinir: V = B·p·d/(ln(A·p·d) − ln(ln(1 + 1/γ))), havada A = 112,5 1/(kPa·cm), B = 2737,5 V/(kPa·cm), γ = 0,01; basınç ortamdan. Delinince ark başlar. Ark tek modeldir: Ana oturumun istediği gibi `HeatedWire`daki ark ortak bir `ArcColumn` yardımcısına taşınır. İçinde malzemenin katot ve anot düşümü (bakırda 13 V), 1500 V/m × aralık, Norton kaynağı olarak devreye basılması, en küçük akımın altında sönmesi ve aralığı büyütme adımı var; tel, sigorta ve kontak aynı kodu kullanır. Olaylar `arc_struck` ve `arc_out`. Ark enerjisi ∫V·I dt kontağı aşındırır: gümüş alaşım kontakta joule başına kütle kaybı, kontak direnci kayıpla artar. Ölçümle doğrulanırsa rölenin elektriksel ömrü (veri sayfasındaki çevrim sayısı) kendiliğinden çıkar. Görünüm ve ses için ark olayları uzunluk, akım, güç ve enerji taşır; renk `Incandescence.Glow`dan.

**Doğrulama.**

- Bobinden düşen mıknatısın gerilim darbesi: dipolün akısının türeviyle ve ölçümle (Kingman, Rowland, Popescu, Eur. J. Phys. 23, 2002).
- Bakır borudaki son hız: Levin ve ark. 2006 formülüyle ve ölçümüyle.
- Solenoidin L'si Nagaoka ile; iki eş eksenli halkanın M'si Maxwell'in kapalı biçimiyle.
- 1:10 transformatörde gerilim oranı.
- 1 mm hava aralığının delinme gerilimi Paschen eğrisinde (≈4,5 kV).
- Röle kontağının kıvılcımı: 12 V, 100 mH, 0,5 A bobin.
- Enerji: mıknatısın kaybettiği kinetik enerji = halkalarda ısı + bobinde elektrik.

**Performans.** Akı integralleri önbellekte, hareket yoksa adım başına bobin × kaynak çarpımı. Boru: 50 halka × halka kadar M, kurulunca saklanır. Hedef: düşen mıknatıs ve bakır boru dünyası adım başına 0,5 ms altında.

**Enerji defteri.** İndüksiyon mekanik ↔ elektrik aktarımı olarak "indüksiyon" satırında; girdap ısısı Isı hesabına; ark enerjisi ısıya ve ışığa.

**Sınırlar.** Yer değiştirme akımı ve dalga yok (yarı-durağan); girdap akımı yalnız halka geometrili parçalarda (boru, plaka, disk), rastgele katıda değil; histerezis kaybı yok, doyma var.

## Soğuk ve sıcağın elektrik parçalarına etkisi {#isi-etken}

Yol haritasında: `isi-etken` (0.13, P1). Her parça kendi sıcaklığında çalışır: direnç sıcaklık katsayısıyla, LEDin ileri gerilimi ve parlaklığı, pilin kapasitesi ve iç direnci soğukta, motorun sargı direnci ısınınca, kondansatörün kapasitesi, kristalin frekansı, LCDnin tepkisi soğukta. Sıcaklık dünyanın ısısından gelir (ortam, güneş, yakın sıcak parça). Bitti: -20 °Cde LiPonun verdiği enerji ve +60 °Cde LEDin ışığı üretici eğrisinde.

Durum: tasarım, onayınızı bekliyor.

**İlke.** Her elektrik parçası dünyanın ısı ağındaki sıcaklığında çalışır: üstünde durduğu nesnenin ya da kendi gövdesinin, öz ısınmasıyla. Bugün çoğu parça 25 °C sayılıyor. Her model sıcaklığı bir girdi olarak alır; katsayılar veri sayfasından, parça başına parametre.

**Parçalar.**

- **Direnç:** R(T) = R25·(1 + α·(T − 25)). α zaten var (`TempCoefficient`); eksik olan ortam sıcaklığının dünyadan gelmesi.
- **LED:** ileri gerilim Vf(T) = Vf25 + kV·(T − 25), kV ≈ −2 mV/K. Işık akısı veri sayfasının bağıl eğrisinden: AlInGaP kırmızı ve sarıda kabaca −%0,5…−1/K, InGaN mavi, yeşil ve beyazda −%0,1…−0,3/K.
- **Pil (LiPo, Li-ion, NiMH, alkalin):**
  - iç direnç Arrhenius'la, Ri(T) = Ri25·exp(Ea/R·(1/T − 1/T25)), Ea üretici eğrisine uydurulur;
  - kullanılabilir kapasite soğukta düşer, uç gerilimine Ri·I düşümüyle erken varılır;
  - LiPo 0 °C altında şarj edilemez, uyarı olayı.
- **Motor:** sargı direnci bakırın α'sıyla (0,00393/K); mıknatısın Br'si NdFeB'de −%0,12/K, ferritte −%0,2/K. Kt ve Ke bununla düşer, ısınan motor zayıflar.
- **Kondansatör:**
  - seramikte sınıfına göre C(T) (C0G sabit, X7R ±%15, Y5V +%22/−%82);
  - elektrolitikte C ve ESR soğukta, ESR −40 °C'de ×10'a kadar.
- **Kristal:**
  - 32,768 kHz diyapazonda Δf/f = −0,034 ppm/K²·(T − 25)²;
  - AT kesimde kübik eğri.
  - MCU'nun saati bu frekansla yürür, RTC'ler gecikir.
- **LCD:** tepki süresi soğukta sıvı kristalin viskozitesiyle uzar, 0 °C altında görüntü izi kalır.
- **Yarı iletken:** diyot ve transistörün Vbe'si −2 mV/K (modelde var olup olmadığı tek tek denetlenecek).

**Isı ağı.** Parçanın sıcaklığı `TemperatureOf(objectId)`dan. Karttaki küçük parçalar kartın sıcaklığı artı kendi ısıl dirençleri × güçleri. Güneş, yakın sıcak parça, soğuk ortam kendiliğinden gelir.

**Doğrulama.**

- −20 °C'de LiPonun verdiği enerji üretici eğrisinde: örnek bir hücrenin 0,2C boşalma eğrileri, −20…60 °C.
- +60 °C'de kırmızı ve beyaz LED'in bağıl ışığı veri sayfasının eğrisinde.
- 32,768 kHz kristalin −10 ve +60 °C'de günlük sapması (saniye/gün) parabolde.
- 70 °C'deki motorun hızı ve akımı soğuk motora göre Br ve R katsayılarıyla.
- X7R'nin C'si −55 ve 125 °C'de sınıf sınırında.

**Performans.** Parça başına birkaç çarpma; sıcaklık devre adımından seyrek, ısı ağının adımıyla güncellenir.

**Enerji defteri.** Değişiklik yok: dirençlerin ısısı zaten Isı hesabında, artan direnç bunu kendiliğinden büyütür.

**Sınırlar.** Yaşlanma (kapasite kaybı, LED'in ışık kaybı) yok; nem etkisi yok; ısıl kaçak (pilin) ayrı madde.

## Küçük sıvı kaynakları hedef hacmi verir {#h-sivi-kaynak}

Yol haritasında: `h-sivi-kaynak` (0.13, P1). 6 mLlik kaynak enerji verisine göre ≈4 mL veriyor. Kaynağın verdiği hacim ve anlık debisi hedefe eşit ya da sapması raporlanır.

Hataydı, düzeltildi. Kaynak sınırına yalnız bütün katmanlarla varıyordu, yarım katman içinde kaçırıyordu; son katman artık kısmi, sınır yarım parçacık içinde. `LiquidSourceFlow` ölçülen debiyi on katmanlık pencerede verir. Testler: `SourceTests`; satırlar Doğrulama sayfasında (Sıvılar).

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
