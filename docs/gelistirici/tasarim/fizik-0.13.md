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

Hata; düzeltildi: 12de1e76. Kaynak sınırına yalnız bütün katmanlarla varıyordu (yarım katman kadar şaşıyordu); son katman artık kısmi, sınır yarım parçacık içinde. `LiquidSourceFlow` ölçülen debiyi verir. Test: `SourceTests`.

## Çok oranlı zaman adımı {#cok-oranli}

Yol haritasında: `cok-oranli` (0.13, P1). Her fizik adası kendi alt adımıyla ilerler: esnek bir plaka 10 µsde giderken dünyanın geri kalanı kendi adımında kalır; birleşme belirlenimci.

Durum: tasarım, onayınızı bekliyor.

**Sorun.** Ölçüm (4 çekirdek, 2 s benzetim): `esnek-govdeler` 10,6 s sürüyor, 10,4 s'si gövdelerde. Esnek plaka ≈10 µs'lik alt adım istiyor ve bütün sahne bu adımla ilerliyor.

**Model.** Sahne bugün de adalara ayrılıyor (`PhysicsScene.Islands.cs`). Her ada kendi alt adımını seçer: hiΔ = Δt / 2^k, en küçük k bayrağıyla. Bu k adanın en sert üyesinin istediğinden gelir: esnek plakada eleman CFL'si h ≤ c·L/√(E/ρ), eklem zincirinde bugünkü kural. Adımlar ikinin kuvveti olduğundan bütün adalar Δt sonunda buluşur. Adalar arası bağlar adımın başında ve sonunda değişir, ada içinde değişmez: kablo, alan, sıvı itişi, ısı. Adım içinde iki ada temas ederse ikisi bir sonraki Δt'de tek ada olur, küçük olan alt adımla. Temas kaçmasın diye adaların sınır kutuları Δt boyunca süpürülür; kesişen adalar baştan birleşik çözülür.

**Belirlenimcilik.** Ada sırası en küçük gövde dizinine göre sabit. Adalar çekirdeklerde yan yana ama sonuç iş parçacığı sayısından bağımsız: her ada yalnız kendi gövdelerine yazar, birleştirme sabit sırada. Bayrak `MultiRate` kapalıyken bugünkü yol bit bit aynı.

**Doğrulama.**

- Bayrak kapalı: altın izler aynı.
- Bayrak açık, `esnek-govdeler` ve plaka testleri tek alt adımlı çalışmaya karşı: plakanın sehimi ve ilk frekansı %1 içinde; enerji defteri kapanıyor; aynı dünya iki kez ve 1/4/8 çekirdekte aynı sonuç.

**Performans hedefi.** `esnek-govdeler` 10,6 s → 3 s altı. Ölçülünce bayrak varsayılan olur; altın izler ayrı bir commit'te, gerekçesiyle yeniden kaydedilir.

**Enerji defteri.** Değişmez; adaların iş ve ısı kayıtları aynı hesaplara.

## Sıvının kütlesi, hacmi ve debisi ölçülür {#sivi-olcum}

Yol haritasında: `sivi-olcum` (0.13, P1). Bir kaptaki ve bir kesitten geçen sıvının kütlesi, gerçekleşen hacmi ve anlık debisi; parçacık sayısı ve yoğunluk hatası raporu.

Durum: tasarım, onayınızı bekliyor.

**Ölçüler.**

- **Kaptaki sıvı:** kabın (kabuk ya da oyuk parça) iç hacmindeki parçacıklar, işaretli uzaklık alanıyla seçilir.
  - kütle Σm;
  - hacim kütle/ρ(T), sıvının o sıcaklıktaki gerçek yoğunluğuyla;
  - "gerçekleşen hacim" N·hücre;
  - yoğunluk hatası: iç parçacıklarda ρi/ρ0 − 1'in ortalaması ve en büyüğü (çözücünün sıkışması).
- **Kesitten debi:** kullanıcının koyduğu bir düzlem parçası (dikdörtgen ya da daire, dünyada bir nesne). Adım başına içinden işaretle geçen parçacıklar → kütle debisi ve hacim debisi. Pencereyle ortalanır, kaynaktaki gibi on katman ya da 0,1 s.
- **Kaynak:** `LiquidSourceFlow` (`h-sivi-kaynak`'ta yapıldı).

Hepsi API'de ve görünümde (Test ve API oturumu, Ana oturum).

**Doğrulama.**

- Tabandaki yarıktan boşalan tank: kesitteki debi Torricelli'nin Q = Cd·A·√(2gh)'siyle ve tanktaki kütle kaybıyla (mevcut orifis testi).
- Kütlenin korunumu: tank + akan = başlangıç, parçacık sayısı tam.
- Durgun bardakta yoğunluk hatası Doğrulama'daki %0,16 ile aynı.

**Performans.** Kap için parçacık başına bir uzaklık sorgusu, istenince ya da 10 Hz. Kesit adım başına parçacık sayısıyla doğrusal, ızgarada yalnız komşu hücreler.

**Enerji defteri.** Etkisi yok, yalnız ölçer.

## Kaldırma ve basınç merkezi görünür {#kaldirma-merkezi}

Yol haritasında: `kaldirma-merkezi` (0.13, P1). Yüzen her parçanın kaldırma merkezi, basınç merkezi ve batan hacmi görünümde ve APIde.

Durum: tasarım, onayınızı bekliyor.

**Model.**

- **Açık su:** `Water.cs` batan hacmi ve kaldırma merkezini zaten hesaplıyor. Eksikleri: basınç merkezi, su hattı alanı ve metasantr.
  - BM = I_suhattı/V, I su hattı kesitinin yatırma eksenine göre ikinci momenti;
  - GM = KB + BM − KG.
- **Parçacıklı sıvı:** gövdeye gelen itiş F ve moment M (itme tamponları) → basınç merkezi, etki çizgisinin gövdeye en yakın noktası r = (F × M)/|F|².
  - Batan hacim F_düşey/(ρ·g), durgunken.
  - Kaldırma merkezi gövdenin yerel yüzeyin (gövdenin çevresindeki parçacıkların en üst katmanı) altında kalan kısmının ağırlık merkezi, kesilmiş dışbükey parçalarla.
- **Görünüm ve API:** B, P ve G noktaları, GM ve batan hacim (Ana oturum ve Test ve API oturumu).

**Doğrulama.** Kutu mavna (L × B × T) analitik çözümle; `water.barge-roll`'daki yalpa periyodu GM'den T = 2π·k/√(g·GM) ile:

- B, T/2 derinlikte;
- BM = B²/(12·T);
- %20 yatırılmış kutuda B'nin kayması kapalı biçimiyle;
- küre ve yatık silindirde batan hacmin ağırlık merkezi formülleriyle;
- parçacıklı tankta mevcut gövde testinde (`liq.hull-draft`) batan hacim Arşimet'le.

**Performans.** Açık suda kapalı biçim; parçacıkta istenince.

**Enerji defteri.** Etkisi yok.

## Yük kalkınca kalıcı şekil değiştirme ölçülür {#kalici-sekil-olcum}

Yol haritasında: `kalici-sekil-olcum` (0.13, P1). Yük kaldırıldıktan sonra kalan şekil değiştirme ayrıca ölçülür ve raporlanır; plastik şekil değiştirme ve enerjisi haritada.

Durum: tasarım, onayınızı bekliyor.

**Bugün.** FEM doğrusal elastik; akma yalnız güvenlik katsayısında (σ_akma/σ_vM). Dünyada esnek gövdenin plastik mafsalı var (`FlexState`), kablonun da kalıcı uzaması.

**Model.**

- **FEM:**
  - J2 plastisite, izotropik pekleşme (malzemenin akma ve çekme dayanımı ile kopma uzamasından iki doğrulu eğri; `malzeme-editor`le ölçülmüş eğri);
  - Gauss noktasında geri dönüş eşlemesi (radial return), tutarlı teğet rijitlik, Newton;
  - yük adımlarla artar, sonra sıfıra iner.
  - Raporlanan: kalıcı yer değiştirme alanı, eşdeğer plastik şekil değiştirme haritası, plastik iş (∫σ:dεp) ve geri esneme.
- **Dünyada:** yük kalkınca esnek gövdenin ve kablonun kalıcı şekli ayrıca raporlanır; mafsal açıları ve plastik enerji.

**Doğrulama.**

- Tek eksenli çubuk: yükle ve boşalt, kalıcı şekil değiştirme ε − σ/E.
- Dikdörtgen kesitli kirişin tam plastik momenti Mp = σy·b·h²/4. Akmanın ötesinde yüklenip boşaltılan kirişin kalıcı sehimi elastik–tam plastik kapalı çözümle.
- Kalın cidarlı borunun iç basınçla kısmi akması: Hill'in kapalı çözümü.

**Performans.** Newton, adım başına 3–8 yineleme. Seyrek Cholesky her yinelemede yeniden çarpanlanır; teğet az değişince eskisi ön koşul olur.

**Enerji defteri.** Plastik iş ısıya (Taylor–Quinney 0,9).

## Eklem ve dişli boşluğu {#eklem-boslugu}

Yol haritasında: `eklem-boslugu` (0.13, P1). Eklemlerde ve dişli çiftlerinde boşluk (backlash) ve onun konum hatasına, titreşime ve darbeye etkisi.

Durum: tasarım, onayınızı bekliyor.

**Bugün.** Motorun dişli kutusunda boşluk var (`Assembly.BacklashDeg`, `Drivetrain`); eklemlerde ve dünyadaki dişli çiftlerinde yok.

**Model.** Eklem ve dişli çifti başına `backlash`: açısal boşlukta derece, kayar eklemde mm. Boşluk içinde bağ kısıt değil, serbest: ölü bölgeli tek yönlü kısıt çifti, bir yanda temas, öbür yanda temas. Temas anında çarpma, malzeme çiftinin geri sekme katsayısıyla. Dişli çiftinde boşluk diş kalınlığı açığından (GearGeometry: j = Δs). Eklem başına değer denetçide.

**Doğrulama.**

- Boşluklu sarkacın yön değiştirmesinde ölü bölge kadar kayıp hareket.
- Konum hatası boşluğa eşit: bir kol, motor yön değiştirince boşluk kadar geri kalır.
- Boşluklu dişli çiftinde titreşim ve darbe: çarpma hızı v = ω·r ile, geri sekme katsayısıyla.
- Enerji defterinde çarpma kaybı.

**Performans.** Kısıt başına iki tek yönlü satır, sıfıra yakın ek.

**Enerji defteri.** Çarpma kaybı mekanik → ısı.

## Statik ve dinamik sürtünmenin ayrıntılı tanımı {#surtunme-ayrinti}

Yol haritasında: `surtunme-ayrinti` (0.13, P1). Malzeme çifti başına statik ve kinetik katsayı, Stribeck eğrisi ve hıza bağlı sürtünme; denetçide ve APIde.

Durum: tasarım, onayınızı bekliyor.

**Bugün.** Malzeme çifti başına statik ve kinetik katsayı var (`Materials.cs`); hıza bağlı değil.

**Model.** Stribeck eğrisi: μ(v) = μk + (μs − μk)·exp(−(v/vs)^δ) + σv·v. vs Stribeck hızı, δ ≈ 1–2, σv viskoz terim (yağlı çiftte). Değerler çift başına; tablosu olmayan çift bugünkü gibi. Çözücüde temasın teğet sınırı o adımın kayma hızıyla. Yapış–kay geçişinde sayısal salınım olmasın diye v < v_eşik'te statik sınır. İsteğe bağlı: yapışma süresiyle büyüyen μs (Dieterich), sonraki iş.

**Doğrulama.**

- Eğik düzlemde kayma açısı tan θ = μs.
- Kayan bloğun yavaşlaması μk·g.
- Yay–kütle sürükleme düzeneğinde yapış–kay periyodu ve genliği, Stribeck'li sürtünmenin kapalı çözümüyle (Berger 2002'deki model).
- Bilinen yağlı çift eğrisi (çelik–bronz): ölçülmüş Stribeck eğrisine uyum.

**Performans.** Temas başına bir üstel; ihmal edilebilir.

**Enerji defteri.** Sürtünme ısısı bugünkü gibi.

## Mekanizmanın doğal frekansı ve rezonans uyarısı {#rezonans-uyari}

Yol haritasında: `rezonans-uyari` (0.13, P1). Bir mekanizmanın doğal frekansları hesaplanır; bir motor ya da titreşim kaynağı onlara yaklaşınca uyarı olayı çıkar.

Durum: tasarım, onayınızı bekliyor.

**Model.** Mekanizma (rijit gövdeler + eklemler + yaylar + esnek parçalar) çalışma noktasında doğrusallaştırılır: M·q̈ + K·q = 0. q eklemlerin serbest koordinatları; K eklem yaylarından, esnek parçaların modal rijitliğinden, yerçekiminin geometrik terimlerinden. Özdeğer çözümü: küçükse yoğun, büyükse mevcut kaydırmalı ters alt uzay (`ElasticModel.Modal`). Kaynaklar dönme frekanslarıyla izlenir: motor (dönüş ve dişli kademeleri), pervane (kanat geçişi), titreşim motoru, Modbus ya da PLC'nin sürdüğü eyleyiciler. Bir kaynak doğal frekansın %10 içine girince uyarı olayı (`resonance_near`): frekans, mod şekli, kaynak.

**Doğrulama.**

- Kütle–yay sistemi √(k/m)/2π.
- Çift sarkaçın iki modu kapalı biçimle.
- Ankastre kirişin ilk üç modu Euler–Bernoulli ile; FEM modal sonuçla örtüşmeli.
- Dengesiz motorlu bir taşıyıcıda genliğin rezonansta büyüdüğü dünya testi; uyarının o anda çıkması.

**Performans.** Yeniden doğrusallaştırma eklem açıları belirgin değişince, ya da 1 Hz. Yoğun çözüm 100 serbestliğe kadar milisaniyeler.

**Enerji defteri.** Etkisi yok.

## Isıl gerilme ve bimetal katman analizi {#fem-isil-gerilme}

Yol haritasında: `fem-isil-gerilme` (0.13, P1). FEMde sıcaklık alanından ısıl gerilme ve şekil değiştirme; bimetal ve çok katmanlı şeritte katman başına iç gerilme.

Durum: tasarım, onayınızı bekliyor.

**Bugün.** FEM'de yalnız düzgün ısıl şekil değiştirme α·ΔT var (`ElasticModel.ThermalStrain`).

**Model.**

- Sıcaklık alanı düğüm başına T(x): dünyanın ısı alanından (`HeatField`) ya da FEM'in kendi kararlı ısı iletim çözümünden. İkinci için aynı ağ ve T10 elemanlar, k·∇²T = 0 ve sınır koşulları: sabit T, ısı akısı, taşınım h(T − T∞).
- Gauss noktasında ε_ısıl = α(T)·(T − T_ref)·I; eşdeğer düğüm yükleri ∫Bᵀ·D·ε_ısıl dV.
- Çok malzemeli parça: eleman başına malzeme; bimetal şerit, katmanlı kart.
- Katman başına iç gerilme raporu.

**Doğrulama.**

- Bimetal şerit: Timoshenko'nun (1925) eğrilik formülü, 1/ρ = 6·(α2 − α1)·ΔT·(1 + m)² / (h·(3(1 + m)² + (1 + m·n)(m² + 1/(m·n)))).
- İki ucu tutulmuş çubuk: σ = −E·α·ΔT.
- Doğrusal sıcaklık farklı serbest plaka: gerilmesiz eğilir, κ = α·ΔT/h.
- Kalın cidarlı silindirde radyal sıcaklık dağılımının gerilmesi: kapalı çözüm.

**Performans.** Isı çözümü aynı seyrek Cholesky'yle, bir kez. Yük vektörü ucuz.

**Enerji defteri.** Çevrimdışı çözücü, etkisi yok.

## FEM ağ iyileştirme, kalite haritası ve sınır koşulları {#fem-ag-iyilestirme}

Yol haritasında: `fem-ag-iyilestirme` (0.13, P1). Otomatik ve bölgesel ağ iyileştirme, ağ kalite haritası, kullanıcının tanımladığı sınır koşulları (yer değiştirme, basınç, yay, sıcaklık); modal ve dinamik sonuçların ayrıntılı görünümü.

Durum: tasarım, onayınızı bekliyor.

**Model.**

- **Kalite haritası:** eleman başına en-boy oranı, en küçük dihedral açı ve Jacobian oranı (`TetMesh.Quality` var). Haritada renkle, kötü elemanların listesi.
- **Otomatik iyileştirme:** Zienkiewicz–Zhu gerilme düzeltme hata tahmincisi; elemanın hatası hedefin üstündeyse en uzun kenardan ikiye bölünür (Rivara), uygunluk için komşular da. Hedef hata ya da en çok eleman sayısına kadar yinelenir.
- **Bölgesel iyileştirme:** kullanıcının seçtiği yüz, kenar ya da kutuda hedef eleman boyu.
- **Sınır koşulları:** yer değiştirme (sabit, kayar, simetri), basınç, yay (yüze yayılı rijitlik), uzak kuvvet ve moment (RBE3 benzeri dağıtma), cıvata ön yükü. Hepsi yüz seçimiyle.

**Doğrulama.**

- Delikli plakada gerilme yığılması Kt (Peterson): iyileştirdikçe 3,0'a yakınsar, hata tahmini gerçek hatayı izler.
- Ankastre kirişin uç sehimi ağ yoğunluğuyla yakınsar.
- Simetri koşullu çeyrek model tam modelle aynı.
- Yay sınırı kapalı biçimli yay–kiriş çözümüyle.

**Performans.** Bölme yerel, yeni ağda Cholesky baştan; yakınsama 3–5 turda.

**Enerji defteri.** Etkisi yok.

## Mekanik özellikler sıcaklıkla değişir {#malzeme-sicaklik}

Yol haritasında: `malzeme-sicaklik` (0.13, P1). E, akma ve çekme dayanımı, ısı iletimi ve özgül ısı sıcaklığa bağlı tablo; bütün çözücüler kullanır.

Durum: tasarım, onayınızı bekliyor.

**Model.** Malzeme özellikleri sıcaklığa bağlı tablo olur: E, ν, akma ve çekme dayanımı, ısı iletkenliği k, özgül ısı cp, genleşme α, yoğunluk. Tablo noktaları arasında parçalı doğrusal, dışında son değer ve geçerlilik uyarısı.

- Kaynaklar: metallerde MMPDS ve ASM eğrileri (Al 6061-T6, çelik 1018 ve 304); plastiklerde camsı geçiş çevresinde (PLA 55–65 °C, PETG, ABS) üretici veri sayfaları. Plastiklerde E camsı geçişte iki kat değil, büyüklük mertebesi düşer.
- Bütün çözücüler malzemenin o anki sıcaklığındaki değeri okur: dünya (esnek gövde, temas), FEM (eleman sıcaklığı), ısı (k(T), cp(T)), sıvı (zaten var).
- Arayüzü `malzeme-editor`.

**Doğrulama.**

- 6061-T6'nın 200 °C'deki akma dayanımı MMPDS eğrisinde.
- 60 °C'de PLA'dan kirişin sehimi oda sıcaklığındakine göre E(T) oranında.
- Isı iletiminde k(T)'li çubuğun kararlı profili Kirchhoff dönüşümüyle kapalı biçimde.

**Performans.** Tablo aramaları; ihmal edilebilir.

**Enerji defteri.** cp(T) ile ısı enerjisi ∫cp dT olur; defter bunu kullanır.

## Çözücüler arası enerji ve momentum ayrı ayrı {#enerji-momentum}

Yol haritasında: `enerji-momentum` (0.13, P1). Enerji defterine ek olarak momentum ve kütle defteri; her çözücü çiftinin aktardığı ayrı satırda.

Durum: tasarım, onayınızı bekliyor.

**Bugün.** Enerji defteri var: hesaplar ve aktarım satırları, "site" başına.

**Model.**

- **Momentum ve kütle defteri,** enerji defterinin yanında. Her çözücü çifti (gövdeler ↔ sıvı, gövdeler ↔ hava, kablo ↔ gövde, alan ↔ kablo ve mıknatıs, roket gazı ↔ gövde) aktardığı doğrusal ve açısal momentumu kendi satırına yazar.
- Dışarıdan gelenler ayrı satırlarda: yerçekimi, zemin, sabitlenmiş gövdeler, kaynaklar. Zemin ve sabit gövdeler "dünya dışı" hesabıdır.
- Her satırda Σ = 0 denetlenir. Tutmayan çift raporlanır: örneğin iki açık parçanın Biot–Savart kuvveti eşit-zıt değildir, bu beklenen ve belgelenen bir sapmadır.
- Kütle: sıvı ve gaz parçacıkları, buharlaşma, roket yakıtı.

**Doğrulama.**

- Serbest uzayda çarpışan gövdeler: toplam momentum korunur.
- Sıvı dolu serbest kapta dış kuvvet yokken kap + sıvı momentumu sabit.
- Roket: itki ile kütle debisi × çıkış hızı aynı satırda.
- Kapalı devrede (iki kablo bir halka) manyetik kuvvetlerin toplamı sıfır.

**Performans.** Her aktarım noktasında birkaç toplama.

**Enerji defteri.** Değişmez; yanına iki defter gelir.

## Model geçerlilik sınırı uyarılarının genişlemesi {#gecerlilik-uyari}

Yol haritasında: `gecerlilik-uyari` (0.13, P1). Her fizik modeli geçerlilik aralığından çıkınca (Reynolds, şekil değiştirme, sıcaklık, zaman adımı) uyarı olayı verir.

Durum: tasarım, onayınızı bekliyor.

**Bugün.** `WorldPhysics.Limits.cs` temas ve eklem sınırlarını denetliyor: kütle oranı, sızma. Doğrulama sayfasında her modelin geçerlilik aralığı yazılı.

**Model.** Her model kendi geçerlilik koşullarını bildirir; adım sonunda denetlenir; aralık dışına çıkınca bir kez olay (`model_limit`, model, nicelik, değer, aralık), geri girince yine bir kez.

- Hava ve kanat: Reynolds (sürükleme katsayısı tablosunun aralığı), Mach > 0,3 (sıkıştırılamaz varsayım), kanat hücum açısı tablonun dışında.
- Esnek gövde: şekil değiştirme > %5 (küçük şekil değiştirme), plaka sehimi > kalınlık.
- Isı: Biot > 0,1, toplu (lumped) gövde için.
- Sıvı: parçacık sayısı kesitte < 4 (orifis), yoğunluk hatası > %3, CFL.
- Devre: bir aygıt model aralığının dışında (diyotta ters kırılma, MOSFET'te SOA).
- Zaman adımı: en hızlı yay–kütle periyodu < 10 adım.
- Alan: kablo kendi üstüne sarılmış (öz alan yok).

**Doğrulama.** Her koşul için bir dünya testi: aralığın içinde olay yok, dışında tam bir kez. Doğrulama sayfasındaki geçerlilik satırlarıyla bire bir eşleşme denetimi (her satırın bir koşulu).

**Performans.** Adım başına model başına sabit sayıda karşılaştırma; olaylar ayrık.

**Enerji defteri.** Etkisi yok.

## Malzeme editörünün fizik tarafı {#malzeme-editor}

Yol haritasında: `malzeme-editor` (0.13, P1). Arayüzü Ana oturumun ([Arayüz yönü](../../yol-haritasi/arayuz/#malzeme-editor)); bu bölüm eğrinin çözücülere nasıl girdiğini tasarlar. Durum: yapıldı (6 Aralık, Ana oturum): `Analysis/Fem/ProjectMaterial.cs` (proje malzemesi, `UserMaterials`, `MaterialFit`); S-N uydurması `Fatigue.cs`'te. FEM plastisitesi ölçülen eğriyi tablo pekleşmesi olarak kullanır (6 Aralık, Fizik oturumu): εp = εt − σt/E'ye karşı σt, radyal dönüş Newton'la, tutarlı teğet eğrinin eğimiyle.

**Gerilme–şekil değiştirme eğrisi.** Mühendislik eğrisi CSV'den ya da elle (nokta listesi). Gerçek gerilme–gerçek şekil değiştirmeye dönüştürülür, boyun vermeye kadar: σt = σ·(1 + ε), εt = ln(1 + ε). Eğriden çıkanlar:

- E: ilk doğrusal kısmın en küçük kareler eğimi;
- akma: %0,2 ötelemeli;
- çekme dayanımı ve kopma uzaması;
- pekleşme: plastik kısmı Ramberg–Osgood ya da Voce'a uydurma, ya da tablo olarak doğrudan.

Uydurmanın kalıntısı raporlanır. Kullananlar: FEM plastisitesi (`kalici-sekil-olcum`), esnek gövdenin plastik mafsalı, kablonun akma eğrisi (bugün bakır için sabit).

**S-N eğrisi.** Basquin σa = σf'·(2N)^b, nokta listesinden uydurma; ortalama gerilme düzeltmesi (Goodman, Gerber); dayanım sınırı. Kullanan: `Fatigue.cs` (bugün malzeme başına sabit).

**Sıcaklık tabloları.** `malzeme-sicaklik`.

**Doğrulama.** Yayımlanmış çekme eğrisinden (6061-T6, MMPDS) uydurulan E, akma ve çekme değerleri tablo değerleriyle %2 içinde. İçe alınan eğriyle FEM'deki tek eksenli çubuğun cevabı eğrinin kendisi. Basquin uydurması bilinen çelik verisinde.

**Performans ve enerji defteri.** Etkisi yok, yalnız girdi.
