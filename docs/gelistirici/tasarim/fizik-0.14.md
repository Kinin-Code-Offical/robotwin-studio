# 0.14 fizik tasarımları

Yol haritasının 0.14 maddelerinin tasarımları, 0.13'teki usulle: her madde burada kısa bir başlıkla yazılır ve hemen koda geçer. Başlıktaki kimlik yol haritasındaki kimliktir. Bir başlık modeli, denklemleri, doğrulandığı referansı (ölçüm, analitik çözüm ya da yayımlanmış değer), testleri ve enerji defterine etkisini söyler; madde bitince durumu ve commit'i eklenir.

Sahibi: Fizik oturumu. 0.13'ün tasarımları [fizik-0.13.md](fizik-0.13.md) belgesinde. Test ve API oturumuna geçen maddelerin (anahtarlama kaybı, gürültü, ısıl temas, faz değişimi, ön yük, rulman, yorulma, tolerans, kumaş, sigorta uç kapağı) tasarımları [fizik-0.14-ek.md](fizik-0.14-ek.md) belgesinde.

## Menteşe sürtünmesinin kısa adımda yönü {#mentese-surtunme-adim}

Yol haritasında: `mentese-surtunme-adim` (0.14, P1, hata). 1 ms'den kısa adımlarda menteşenin sürtünmesi hafif bir parçayı ters yöne döndürüyordu: 0,068 N·m sürtünmeli bir menteşede 50 rad/s'le dönen 2 g'lık servo kolu 0,6°'de durması gerekirken, 0,1 ms alt adımda 20 ms sonra −17°'deydi.

**Neden.** Menteşenin eksen satırları (sürtünme, sınır, sürüş, yay) noktasının üstünde çözülür: bir satır parçaya tork verdiğinde, menteşe noktası yerinde kalsın diye noktaya bir dengeleme itişi de eklenir ve noktanın biriken itişine yazılır. Yumuşak adım (konum düzeltmesi yapan geçiş) noktanın biriken itişinin bir kesrini her yinelemede geri verir. Bu geri verme, eksen satırlarının dengeleme itişlerini de kapsıyordu. Sınırına dayanmış bir sürtünme satırının (hafif parçada her alt adımda öyle) dengelemesi geri verilince nokta tuttuğunu bıraktı. Parça kendi kütle merkezi çevresinde döndü, gevşeme geçişi hızını sıfırladı ama konum kaldı. Hız sıfır görünürken açı her alt adımda aynı miktar kaydı. 1 ms'de kayma sıfıra doğru sönüyordu, 0,1 ms'de sürüp gitti.

**Düzeltme.** Noktanın biriken itişinden eksen satırlarının koyduğu dengeleme ayrı tutulur (`Joint.PointCoupled`: ısınma başlangıcında satırların taşıdığı itişlerden kurulur, her dengelemeyle büyür). Yumuşak adım yalnız noktanın kendi ittiğini geri verir. Kod: `Mechanics/PhysicsScene.cs` (`WarmStart`, `SolveJoints`).

**Doğrulama.** `BearingTests.AHingesFrictionSlowsAPartTheSameWayAtAnySubstep`: menteşeden 15 mm açıkta kütle merkezli 2 g ve 200 g'lık parça, 50 rad/s'den, iki sürtünmeyle (birinde 0,45 ms'de durur, ötekinde 20 ms boyunca yavaşlar), 1 ms, 0,5 ms ve 0,1 ms adımda:

- hiçbir adımda geri dönmez;
- 10 ms'deki hızı ω0 − T/I·t ile 0,01 ω0 içinde (I menteşe çevresinde);
- döndüğü açı sürtünme yasasıyla (ω0²·I/(2T) ya da ω0·t − ½·T/I·t²) %3 ve bir adımın yolu içinde.

Düzeltmeden önce 0,1 ms'de −17° (yasa 0,64°), sonra 0,50°.

Yan etkileri, hepsi doğru yöne:

- Dişli boşluğu (`BacklashTests`): boşluksuz kol 1°'yi her adımda aynı sürede döner (1 ms'de 2,0 ms, 0,1 ms'de 1,9 ms; önce 3,0 ve 0,5 ms). 4° boşluğun gecikmesi adım küçüldükçe kurama yaklaşır: 1, 0,5 ve 0,1 ms'de 6,0, 5,0 ve 4,2 ms, kuram 4,14 ms (önce 5,0, 4,5 ve 6,3 ms). Test artık 0,1 ms'de 0,2 ms içinde, 1 ms'de iki adım içinde ölçer; doğrulama satırı 0,1 ms'nin.
- Bardağı enerjisiz bir servoda asılı duran şablonda suyun başlangıçtaki çalkantısı 22,8 mm/s'den 23,3 mm/s'ye (sınır 30 mm/s).
- Altın izlerde sarkaç 10⁻⁷ kadar kaydı; izler yeniden kaydedildi.
- Su altı robotu (`UnderwaterPropellerTests`): gövdesi motorun tepkisiyle döner, 1,5 s'de ne kadar yükseldiği kaotiktir (10⁻⁷ m dürtülmüş 16 koşuda üstü 85–98 mm, bir kez 95 mm'lik suyun üstünde). Test dört dürtülmüş koşuya bakar: her biri ilerler, motoru suyla yüklenir; ortancası suyun altında kalır.

**Enerji defteri.** Değişmez: sürtünme satırının işi "sürtünme" satırında; ortadan kalkan kayma hızsız bir konum değişimiydi, deftere girmiyordu.

Durum: bitti.

## Model geçerlilik sınırı uyarılarının genişlemesi {#gecerlilik-uyari}

Yol haritasında: `gecerlilik-uyari` (0.14, P1, 0.13'ten kalan). 0.13'te altı uyarı geldi (tasarım [fizik-0.13.md](fizik-0.13.md#gecerlilik-uyari)); kalan üçü:

- **Plaka sehimi.** Kirchhoff plakası orta yüzeyini uzatmadan eğilir. İki ucundan tutulan plaka ise sehim yapabilmek için uzamak zorundadır: zar gerilmesi (w/h)² ile büyür, sehim kalınlığa yaklaşınca baskın olur. Ölçü: plakanın parçalarının sıkıştırılmış köşesinden göre dinlenme yerlerinden dik uzaklığının en büyüğü, kalınlığa bölünür; sınır 1. Üç kenarı serbest plaka silindir gibi eğilir, uzama gerekmez: rijit parçalı kafes büyük dönmeyi tam izler, uyarı yok. Uzak kenarın tutulması ısıl genleşmenin kullandığı `PlateHeldAcross` ile anlaşılır.
- **Dar açıklık.** Bir açıklıktan geçen sıvı kesitinde 4'ten az parçacıkla parçacıkların akışıdır, sıvınınki değil. Açıklığı bilinen yerler: pompanın hortumu (çap / pompalanan sıvının parçacık aralığı) ve sıvı kaynağının ağzı (dar kenarındaki parçacık sayısı). Sınır 4.
- **Kendi üstüne sarılmış kablo.** Akım taşıyan kablonun kendi alanı hesaba katılmaz. Kendi parçalarından üç ya da daha uzaktakiler birbirinin 6 mm yakınındaysa, o parçanın kendisinden alabileceği en büyük itiş tek düz geçişin alanıyla sınırlanır: I·ℓ·μ0·I/(2π·aralık). Bunların toplamı kablonun tabanını (ağırlığının binde biri, alan çözücüsünün tuttuğu duyarlık) geçince uyarı.

Kod: `Sandbox/WorldPhysics.Validity.cs`, `WorldPhysics.SelfPush` (`Field.cs`), `PumpUnit.Across`, `LiquidSource.Across`.

**Doğrulama.** `ValidityWarningTests`:

- 200 mm kare çelik plaka kendi ağırlığı altında. Tek kenarından tutulan 0,5 mm'lik plaka 3,4 mm sarkar, kalınlığının yedi katı, silindir gibi: uyarı yok. İki ucundan tutulan 1 mm'lik plaka q·a⁴/(384D) ≈ 0,02 mm sarkar: uyarı yok. 0,2 mm'lik plaka ≈ 0,44 mm (ölçülen 2,1 kalınlık): bir kez.
- 2,5 mm parçacıklı suyu 8 mm hortumla çeken pompa (3,2 parçacık): bir kez; 12 mm hortum (4,8): yok.
- 10 cm boyunca 1 mm aralıkla kendi üstüne katlanmış 3 A'lik tel: sınır Ampère'in 0,18 mN'unun bir ile iki buçuk katı arasında (ölçülen 0,36 mN); düz tel: sıfır.
- Şablonlar (sarkaç, esnek gövdeler, motor-tekerlek, planör, su bardağı) yine aralıklarının içinde.

Durum: bitti.

## Çözücüler arası enerji ve momentum ayrı ayrı: sıvının yanı ve kütle {#enerji-momentum}

Yol haritasında: `enerji-momentum` (0.14, P1, 0.13'ten kalan). 0.13'te gövdelerin momentum defteri geldi (tasarım [fizik-0.13.md](fizik-0.13.md#enerji-momentum)); kalan çiftlerin öbür yanı ve kütle defteri.

**Sıvının defteri.** Her sıvı kendi momentumunu (Σ m·v) ve ona ne verdiğini tutar (`LiquidBody.Book`):

- yerçekimi (alt adım başına g·M·h);
- hareketli gövdelerin duvarları, sabit gövdelerinkiler ve zemin: her yuvanın itişinin parçacığı durduran kısmı, kütlesi bölü alt adım (yalnız örtüşmeden kurtaran kısmı momentum değildir);
- hava (püskürtünün sürüklenmesi), dışarıdan itişler (pervane diski), gelen ve giden parçacıkların taşıdığı momentum.

Birbirine değen sıvıların itişi ayrı satırdadır (`Others`); bütün sıvılarda toplamı sıfırdır. Bir sıvının kendi içindeki basıncı ve viskozitesi parçacıktan parçacığa eşit ve zıttır, deftere girmez; defterin açıklamadığı çözücünün kendi hatasıdır. Hareketli duvarların satırı gövdelerin "sıvı itişi" sitesinin işaretçe tersidir.

**Bulunan iki hata.**

- Duvarların kaymasız viskozitesi sıvıyı duvarın hızına doğru sürüklüyordu ama karşılığı duvara yazılmıyordu: sıvının içinde hareket eden bir parça sıvının viskoz direncini hissetmiyordu. Örtük adımda v − v* = h·Σ c (v_j − v) + h·Σ c_w (v_w − v); her duvarın payı (m·h·c_w·(v_w − v)) artık o duvarın yuvasına, itişleri gibi yazılır. Uzayda sarsılan su dolu kutuda itişlerin %1,9'u iki yanda da yoktu, şimdi %0,3.
- Defterler ilk adımda sıvılar adımlandıktan sonra açılıyordu: sıvının ilk itişi ikisinin defterinde de yoktu. Artık adımın en başında açılır.

**Kütle.** Sıvının kütlesi: başta, şimdi, gelen (kaynaklar, pompanın çıkışı, damlayan yoğuşma), pompanın aldığı, kaynayıp giden (parçacık olarak), dünyadan düşen. Suyun bütünü de: yapılan buhar, henüz parçacık olarak alınmamış kısmı, duman olmayı bekleyen, havadaki, sis, parçalardaki film, geri damlayan, odanın havasına karışan, parçalardan kuruyan; odanın nemi çiy olarak gelir ve düşülür. Bu hesap buharın cinsine göredir: iki bardak suyun odaya karışan buharı ayrılamaz. Kod: `WorldPhysics.MomentumBalance().Media` (`MediumBooks`).

**Doğrulama.** `MomentumLedgerTests`, `VapourTests`:

- uzayda süzülen, yarısı su dolu, altı plakalı kutu sarsılır: suyun kazandığı, duvarlarının ona ittiği; ikisi eşit ve zıt; açıklanmayan itişlerin binde beşinden az;
- su bardağında duran su yarım saniyede yerçekiminden 0,94 N·s alır, bardak ve zemin geri verir; açıklanmayan on binde birin altında;
- dakikada 1 L akan musluk: gelen kütle ve taşıdığı aşağı momentum defterde, kütle defteri tam kapanır;
- rastgele kurulan kaplarda (bir ya da iki sıvı, sıcak ya da soğuk taş, kapak, kuru ya da nemli oda; `RandomLabPotTests`) su, kütle ve ısı defteri kapanır, momentumun açığı on binde birin altındadır;
- 10 °C kapak altında 60 °C su 3 s buharlaşır: suyun bütünü milyonda bir miligram içinde, momentum defteri binde birin altında.

**Roket (6 Aralık).** Momentum defterinde yeni kaynak: `MomentumSource.MassChange`.

- Bir gövdenin kütlesi ya da eylemsizliği adımlar arasında değişince (yanan yakıt, çıkan gaz ve su), o kütlenin gövdenin kendi hızında taşıdığı momentum yazılır: m·v ve x × m·v + I·ω'nın yeni ve eski farkı.
- Göreli itişi zaten itkidir ("gaz" yeri, ṁ·vₑ + (pₑ − pₐ)·Aₑ). Defter bu ikisiyle kapanır.
- Her gaz kabının kütle defteri (`MomentumBalance.Vessels`): başlangıç, lüleden çıkan ve şimdiki kütle.
- Su roketinin 1 s'lik uçuşu bunlarsız %27 yazılmamış kalıyordu. Artık yazılmamış 0; şişe 657,0 g'dan 53,3 g'a indi, lüleden çıkan 603,7 g ile miligramına kadar aynı. Sayım sırasında bulunan iki ayrıntı: su biterken son adımın debisi kırpılıyordu, geri emilen hava da sayılmıyordu. Artık gerçekten çıkan su hacmi ve işaretli gaz debisi sayılıyor. (`MomentumLedgerTests`)

**Kabloların kendi yanı (8 Aralık).** `CableRope.Books`, `MomentumBalance.Cables`.

- **Defter.** Telin serbest parçacıklarının her alt adımdaki momentum değişimi kaynaklarına bölünür: yerçekimi, kendi sönümü, hava, yük, zemin, değdiği hareketli parçalar (tepkileri onlara itilir), sabit parçalar, dışarıda tutma, iki fiş. Uzama ve bükülme kısıtları serbest iki parçacık arasında eşit ve zıttır; fişin tuttuğu (sabitli) bir parçacığa karşı düzeltme, fişin tele verdiği itiştir (m·Δx/h). Uyuyan tel durur: fişler çektiği kadar iter, ağırlığın kalanını zemin tutar. Bir gövdenin içinde duran tel onunla taşınır.
- **Ölçülen üçüncü yasa farkı.** Fişler tele yalnız eksenel değil yanlamasına da iter (yuvası telin ucunu düz tutar), parçaya ise süzülmüş eksenel gerilim gidiyordu. Asılı bir telin ağırlığı parçalara binmiyordu (kol şablonunda her fişte 3–5 mN·s / 2 s, telin ağırlığının yarısı kadar). Kaynaklı bir gövdenin içindeki tel çerçeveye hiçbir şey vermiyordu: ne fişlerden ne değdiği yerden.
- **Kapatma.** Her fişin parçası, fişin o adımda tele verdiği itişin tam tersini alır (vektör olarak). Bakır gergin olduğunda bakırın çekişi parçalar arasındaki bağın (tether) işi olarak kalır, telinki önceki gibi eksenel. Uyuyan tel son itişini sürdürür. Bir gövdenin içinde taşınan tel ağırlığını ve ivmesini o gövdeye verir; değdiği çerçeve parçaları da tepkisini alır.

**Doğrulama.** `MomentumLedgerTests.TheCablesBooksCloseAndTheirPlugsActAndReact`: kol şablonunun altı kablosu ve arabanın dört kablosu, 2 s.

- Her telin defteri kapanır: yazılmamış, kaynakların toplamının 10⁻⁵'i (yuvarlama).
- Her fişte tel ile parçanın itişleri eşit ve zıt (fark 0).
- Parçalar tellerin ağırlığını taşır (kolda telin 7,28 mN·s'lik ağırlığının 7,27'si).
- Gövdelerin defteri değişmeden kapanır. Altın izler değişmedi.

Durum: bitti.

## Yüzen sistemlerin kararlılığı {#gemi-kararlilik}

Yol haritasında: `gemi-kararlilik` (0.14, P2). Metasantr yüksekliği 0.13'te vardı (`WaterStability`, kaldirma-merkezi); eklenen doğrultma momenti eğrisi ve devrilme açısı.

**Model.** Açık suda yüzen parça kendi ekseni etrafında 0'dan istenen açıya yatırılır (aslında su düzlemi döndürülür). Her açıda düzlem, su çekimini (hacmi) koruyacak yüksekliğe sekant yöntemiyle getirilir; batan hacmin merkezi B, ağırlık merkezi G. Doğrultma kolu GZ = ((B − G) × n)·eksen, n yatık suyun normali; artısı parçayı doğrultur. Doğrultma momenti ρ·g·V·GZ. Eğriden: en büyük kol ve açısı; kolun yeniden sıfıra düştüğü açı (kararlılığın bittiği, devrilme açısı); dik dururken kararsızsa (GM < 0) kolun önce eksi olup sıfırı geçtiği yatma (loll) açısı. Kod: `WorldPhysics.RightingCurve` (`Stability.cs`).

**Doğrulama.** `StabilityTests`:

- 400 × 300 × 100 mm, suyun yarı yoğunluğundaki mavna uzun ekseni etrafında: güverte kenarı suya girene dek (18,4°) düz bordalı teknenin GZ = sin φ·(GM + ½·BM·tan²φ)'si 5°, 10° ve 15°'de %0,5 içinde (ölçülen milimetrenin yüzde biri içinde), dikteki eğimi GM; sonra daha yavaş yükselir, 31°'de 52,9 mm'yle tepe yapar.
- Suyun yarı yoğunluğundaki kare kesitli kütük dik dururken kararsız (GM = −H/12) ve 45,00°'ye yatar, köşegeni dik (tan φ = √(−2GM/BM) = 1).

Durum: bitti.

## Dalga spektrumları ve düzensiz deniz {#dalga-spektrum}

Yol haritasında: `dalga-spektrum` (0.14, P2). Açık suda tek düzenli (Airy) dalga vardı.

**Model.** Düzensiz deniz bir tayftan dalgalar toplamıdır. Pierson–Moskowitz (gelişmiş deniz) S(ω) = (5/16)·Hs²·ωp⁴·ω⁻⁵·exp(−(5/4)(ωp/ω)⁴); JONSWAP (büyüyen deniz) bunun γ^exp(−(ω − ωp)²/(2σ²ωp²)) katı (σ tepenin altında 0,07, üstünde 0,09), alanı Hs²/16 kalsın diye 1 − 0,287·ln γ ile ölçeklenir (DNV-RP-C205). Tayf 0,5·ωp'den 4·ωp'ye eşit bantlara bölünür; her bantta bir dalga, frekansı bandın içinde rastgele (deniz kendini tekrarlamaz), genliği √(2·S(ω)·Δω), fazı rastgele, ikisi de tohumdan (aynı tohum, aynı deniz); dalga sayısı suyun derinliğinin dağılma bağıntısından, ω² = g·k·tanh(k·d), Newton yöntemiyle. Yüzey, eğimi ve altındaki yörünge hızları dalgaların toplamı; yüzen parçalar onun üstünde iner, kalkar, yalpalar. Parametreler: "water.sea" (jonswap, pm), "water.hs", "water.tp", "water.gamma", "water.seadir", "water.seawaves", "water.seed". Kod: `Fluids/WaveSpectrum.cs`, `WaterBody.SetSea`, `WorldPhysics.ApplySea`.

**Doğrulama.** `WaveSpectrumTests`:

- tayfların altındaki alan Hs²/16: Pierson–Moskowitz binde bir, JONSWAP (γ 3,3) %2 içinde (ölçülen %0,24); JONSWAP'ın tepesi Tp'de;
- her dalga derinliğinin dağılma bağıntısında (milyarda bir);
- 1 m derin suda JONSWAP denizi (Hs 100 mm, Tp 1,2 s, 128 dalga): bir noktada on dakikalık kaydın 4σ'sı Hs'nin %3'ü içinde (ölçülen 99,0 mm), en güçlü dalgası Tp'de; aynı tohum aynı deniz;
- dünyanın suyu denizini parametrelerinden alır, yüzeyin normali yüksekliğin eğiminden.

Durum: bitti. Uygulamanın suyu çizimi (`WorldScene.Water.cs`, ana oturum) aynı denizi `WorldPhysics.ApplySea` ile kurmalı.

## Boru ağları, pompa ve valf karakteristikleri {#boru-agi}

Yol haritasında: `boru-agi` (0.14, P2). Yeni çözücü.

**Model.** Rezervuarlar (sabit yük) ile talepli düğümler arasında borular, pompalar ve valfler; sıvının kararlı debileri ve yükleri. Her bağlantının debisi, üstündeki yük farkı için kendi yük kaybının tam tersi; düğümlerin yükleri süreklilik (her düğüme giren, talebine eşit) üzerinde Newton yöntemiyle, en çok ağın yük açıklığı kadar adımla:

- boru: Darcy–Weisbach, h = (f·L/D + ΣK)·v²/(2g); f Colebrook–White'tan (Re 2000'in altında 64/Re, 4000'e dek ikisi yumuşakça karışır);
- pompa: yük eğrisi H = H0 − c·Q² kapatma yükü ve serbest debisinden, devir oranıyla benzerlik yasaları (H0·n², serbest debi·n), geri dönmez (çek valf);
- valf: Q = Kv·√(Δp/SG) (Q m³/h, Δp bar); açıklığa göre Kv: doğrusal x·Kvs, eşit yüzdeli Kvs·R^(x − 1) (R 50), hızlı açılan √x·Kvs.

Kod: `Fluids/PipeNetwork.cs`.

**Doğrulama.** `PipeNetworkTests`:

- 10 mm, 10 m boruda 1 m yük altında yağ (Re ≈ 3): Hagen–Poiseuille milyonda bir içinde;
- 50 mm, 100 m çelik boruda 10 m yük altında su (Re ≈ 106 000): Swamee–Jain'in açık debi formülü %2 içinde (ölçülen 4,174 L/s);
- 5 m basan pompa ve valf: Q = √((H0 − Δz)/(c + k)), tam ve %70 devirde milyonda bir içinde; basamayacak kadar yavaş pompada akış yok;
- valf karakteristikleri ve tanımı (Q = Kv·√(Δp/SG));
- iki rezervuarlı, dört düğümlü halkalı ağ: her düğüm mikrolitre/saniye içinde dengede, her halkada yük kayıpları toplamı sıfır, özdeş paralel borular eşit paylaşır.

Durum: bitti. Dünyaya ve API'ye bağlanması sonra (borunun dünyadaki gösterimi tasarım ister).

## Pil yaşlanması {#pil-yaslanma}

Yol haritasında: `pil-yaslanma` (0.14, P2). Pilin sıcaklığı 0.13'te vardı (soğuk hücre); yaşı yoktu.

**Model.** Literatürdeki yarı deneysel yaşlanma modellerinin biçimi (lityum iyon için Schmalstieg vd., J. Power Sources 257, 2014): takvim kaybı t^0,75 ile büyür, sıcakta hızlanır (Arrhenius, 50 kJ/mol: 10 K'de yaklaşık iki katı), dolu tutulunca da (lityumda 1 + 1,5·(SoC − 0,5)); çevrim kaybı lityum hücrelerde eşdeğer tam çevrimin karekökü (hücrenin fabrikadaki 50 oluşum çevriminden sayılır: √N sıfırda sonsuz diktir), nikel ve kurşunda doğrusal; sığ çevrim payından az aşındırır (DoD^1,5 ölçeğinde: çevrim başına √DoD). Sabitler her kimyanın tipik veri sayfası değerleri; makalenin kendi katsayıları değil (doğrulayamadım): lityum iyon 500 tam çevrimde %80, 25 °C'de yarı dolu rafta yılda %2,5; LiFePO4 2000 çevrim, %1,5; NiMH 500, %3; kurşun asit 300, %4; birincil piller yalnız raf kaybı. Direnç kaybedilen kapasiteyle büyür: %80'de bir buçuk katı. Değişen koşullarda her yasa eşdeğer süresiyle (ya da geçen yükle) taşınır: şimdiye dek kaybedilen, bugünkü hızla o kadar sürede varılacak yerdir.

Pilin geçmişi parametrelerle verilir: "age_days", "age_cycles", "age_temp", "age_soc", "age_depth". Koşu onu yaşadığı süre ve geçen yükle yaşlandırır; yaşın aldığı yükün kimyasal enerjisi enerji defterinde ("pil yaşlanması"). Kod: `Analog/Devices/BatteryAgeing.cs`, `Battery.Ageing`, `Battery.EffectiveCapacityAh`.

**Doğrulama.** `BatteryAgeingTests`:

- her kimya kendi çevrim sayısında tam %80'de, direnci bir buçuk katında; çeyrek çevrimde √N ya da doğrusal yasanın payı; yarı derin çevrimde √½ kadar aşınma;
- lityum iyon rafta 25 °C'de bir yılda %2,50, 35 °C'de %4,81, dolu tutulunca %4,37; dört yıl bir yılın 4^0,75 katı;
- bin küçük adım tek adımla aynı (yasalar eşdeğer süreyle taşınır);
- 500 çevrim yaşlı 0,01 Ah lityum hücre 10 Ω'a yeni hücrenin yükünün %80'ini verir (8,018 / 9,999 mAh), daha düşük gerilimde.

Yan etki: dört pervaneli uçağın paketi öne alınmış uçuşu kaotik; 10⁻⁴ m dürtülmüş sekiz koşuda en büyük yatma 10,3–14,5° (yaşlanmayla 9,9–15,9°); test dört dürtülmüş koşunun ortancasına bakar (15°'nin altı, her biri 20°'nin altı).

Durum: bitti.

## Hızlı mod: fizik ve devre tarafı {#h13}

Yol haritasında: `h13` (ana oturumun; tasarımı [api-0.14.md#h13](api-0.14.md#h13)). Koşucu ve uygulama tarafı ana oturumda; fizik ve devre tarafı burada.

**Devre.** `AnalogOptions.AveragePwm`: PWM süren bir pin (analogWrite) ortalamasını sürer; yüksek ve alçak yarıları görev oranıyla ağırlıklı paralel (Vcc'ye d/R, toprağa (1 − d)/R), çözücünün duracağı kenar yok. Süzen her şey aynısını görür (girişini süzen motor sürücü, RC süzgeç, LED'in ortalama akımı); pini mantık olarak örnekleyen (başka kartın pulseIn'i) sabit bir düzey görür. Koşu sırasında değişebilir. Ölçüm: 976 Hz, %30 PWM 10 kΩ / 10 µF'a: kenarlarla 9642 adımda 1,5013 V, ortalamayla 1008 adımda 1,4999 V.

**Fizik.** `WorldPhysics.Fast`: katı cisim çözücüsünün geçişleri yarıya (16 → 8, gevşeme 4 → 2); alt adım 0,5 ms kalır. 1 ms alt adımla 20°'lik çelik rampadaki kutu 2 s'de 118 yerine 25 mm kaydı, sarkaç 1,3° öndeydi; geçişlerin yarıya inmesi ikisini de binde bir içinde bıraktı. Sıvı, hava, ısı ve kablolar kendi adımlarında. Koşu sırasında değişebilir (bir sonraki adımdan).

**Doğrulama.** `FastPhysicsTests`: süzgecin gerilimi iki kipte de 1,5 V'un %1'i ve dalgalanmanın içinde, ortalamada adım dokuzda bir; koşu ortasında ortalamaya geçiş; sarkacın açısı ve kutunun kayması 2 s'de hassas kipin %1'i içinde.

Durum: fizik ve devre tarafı bitti; koşucu ve uygulama bağlantısı ana oturumda.

## Dişli temas gerilmesi ve verimi {#disli-temas}

Yol haritasında: `disli-temas` (0.14, P2). Dişli çifti sabit %98 verimle geçiyordu, temas gerilmesi yoktu.

**Model.** Standart düz dişli çifti (20° kavrama açısı, baş yüksekliği m, standart eksen mesafesinde), `Mechanics/GearMesh.cs`:

- kavrama oranı εα = [√(ra1² − rb1²) + √(ra2² − rb2²) − a·sin α]/(π·m·cos α);
- temas gerilmesi ISO 6336-2'nin nominal σH0 = ZH·ZE·Zε·√(Ft/(d1·b)·(u + 1)/u): ZH = √(2/(cos²α·tan α)) (20°'de 2,495), ZE = √(1/(π·((1 − ν1²)/E1 + (1 − ν2²)/E2))) (çelikte 189,8 √MPa), Zε = √((4 − εα)/3). Zε'siz hali hatve noktasında yan yüzeylerin yarıçapları (ρ = r·sin α) arasındaki Hertz silindir gerilmesi;
- verim η = 1 − μ·HV, Ohlendorf'un kayıp çarpanı HV = π·(u + 1)/(z1·u)·(1 − εα + ε1² + ε2²); μ yağlanmış yan yüzeyin ortalama kayma sürtünmesi, 0,06.

Dünyada: iki menteşe arasındaki dişli bağının verimi dişlerinden (20:40 %99,0, 17:17 %98,6); iki dişli parçası arasındaysa (kendi parçası ya da miline cıvatalı) `WorldPhysics.GearContact` yükünden teğetsel kuvveti, temas gerilmesini, verimi ve kavrama oranını verir. Kremayer ve pinyon %95'te kaldı (kızak sürtünmesi de onda).

**Doğrulama.** `GearMeshTests`:

- ISO'nun Zε'siz gerilmesi hatve noktasındaki Hertz silindir gerilmesine 10⁻¹² içinde eşit; ZH 2,495, ZE çelikte 189,8 √MPa; 20:40'ın kavrama oranı 1,635 (ders kitabının 1,6–1,7'si);
- Ohlendorf'un çarpanı, yan yüzeylerin kayma sürtünmesinin kavrama yolu boyunca integrali (yük iki çift kavradığı yerde paylaşılır) ile 17:17, 20:40 ve 25:90'da beş basamak aynı;
- dünyada 0,5 N·m ile frenlenen z40'ı süren z20: dişlerde 25,00 N, verim 1 − μ·HV.

Durum: bitti.

## Doğrusal burkulma {#fem-burkulma}

Yol haritasında: `fem-burkulma` (0.14, P2): doğrusal burkulma yükleri ve biçimleri.

**Model.** `Analysis/Fem/ElasticModel.Buckling.cs`:

- Yüklerin σ₀ gerilmesi parçayı geometrik rijitliğiyle yumuşatır: Kσ_ai,bi = ∫ ∇Na·σ₀·∇Nb dV. Her yer değiştirme bileşeni aynıdır. Tümlev 5. derece kuralladır; bu kural T10'un doğrusal gerilmesinde tamdır.
- σ₀ elastiktir: mekanik ve ısıl. Cıvata ön yükü dışarıda kalır.
- Parça (K + λ·Kσ)·φ = 0 olduğunda burkulur. Bu, −Kσ·φ = μ·K·φ (λ = 1/μ) olarak en büyük μ'ler için çözülür:
  - K⁻¹(−Kσ) üzerinde alt uzay yinelemesi; K bir kez çarpanlarına ayrılır, profili çok genişse eşlenik gradyanla çözülür.
  - Alt uzayda Rayleigh–Ritz; K tutulan yerde pozitif tanımlıdır.
- Sıkışma μ > 0 verir. Yalnız çekilen parçada pozitif μ yoktur, burkulma da yoktur. Yuvarlama gürültüsü sayılmaz: μ, en büyük |μ|'nün 10⁻⁹'undan büyük olmalı.

**Uygulamada.** Dayanım analizinin dördüncü türü **Burkulma**'dır (`PartStudy.Buckling`).

- En düşük dört çarpan notlara yazılır. En düşüğü sonuç tablosunda görünür; 1'in altındaysa kırmızı uyarı çıkar.
- **Şekil değişimi** ilk burkulma biçimini çizer.
- Varsayımlara kusursuz geometri eklenir.

**Doğrulama.** `BucklingTests`, 200 × 10 × 10 mm çelik çubuk:

- Bir ucu tutulu, öbür ucundan itilen çubuk:
  - Euler'in π²EI/(4L²) yükünün %0,13 üstünde burkulur (10 294 N, Euler 10 281 N).
  - İkinci çift dokuz katın %1,5 altındadır (kayma).
  - Biçim 1 − cos(πx/2L)'ye uçtakinin 0,0009'u içinde uyar.
  - Doğrulama sayfasında `fem.buckling-1` satırı.
- Öbür ucu yalnız yandan tutulan (pim) çubuk, Engesser'in kaymayla düzeltilmiş (4,4934/L)²EI yükünün %0,9 altında burkulur.
- Çarpan yükle ters orantılıdır; çekilen çubuk burkulmaz.
- Parça çalışması 1 kN'la 5 mm ağda 10,415 çarpanını verir (Euler 10,281).

Durum: bitti.

## FEM yorulma ömrü haritası {#fem-yorulma}

Yol haritasında: `fem-yorulma` (0.14, P2): FEM sonucundan yüzey başına ömür haritası.

**Model.** `Fatigue.LifeMap`, `Fatigue.EquivalentAmplitude`.

- Her düğümün ömrü, gerilmesinden ve malzemenin S-N eğrisinden çevrim sayısı olarak bulunur (`Fatigue.CyclesToFailure`: Basquin doğrusu ya da ölçülmüş eğri; çelikte dayanım sınırının altı sonsuz).
- Yük iki biçimde tekrarlanabilir:
  - **± tepe**: genlik von Mises gerilmesinin kendisidir.
  - **0 → tepe**: genlik de ortalama da tepenin yarısıdır. Ortalama Goodman doğrusuyla eşdeğer tam ters genliğe çevrilir: σar = σa/(1 − σm/σu). Bu yalnız ortalama çekiyorsa yapılır; işaret gerilmenin hidrostatik kısmından alınır. Basıdaki ortalamadan pay alınmaz.

**Uygulamada.**

- Dayanım analizinin sonuçlarında dördüncü görünüm **Ömür**'dür. Renk log₁₀ N'dir; 10⁹'un üstü tavandır. Kısa ömür kırmızıdır.
- Gösterge değerleri 2,3·10⁵ biçiminde yazar.
- Bir seçici **0 → tepe** ile **± tepe** arasında geçer. İki harita da çözümde hesaplanır, seçim yeniden çözdürmez.
- Tabloda en kısa ömür yazar.

**Doğrulama.** `LifeMapTests`:

- S235 çeliğinin (σu 360 MPa, Se 180 MPa) dayanım sınırı Goodman diyagramındaki yerindedir: ± tepede Se, 0 → tepede 2·Se·σu/(Se + σu) = 240 MPa. Sınırın %0,1 altı sonsuz yaşar, %0,1 üstü 10⁷'den az yaşar. Yalnız bastıran yükün ömrü, genliği tepenin yarısı olan ters yükünkine eşittir.
- 700 N'la eğilen 100 × 10 × 10 mm çubuk, kökten 30 mm'de yaklaşık 293 MPa taşır:
  - 0 → tepede çekilen üst lif 7·10⁴ çevrim yaşar, bastırılan alt lif sonsuz.
  - ± tepede ikisi de yaklaşık 5·10³ çevrim yaşar.
  - En kısa ömür, en yüksek gerilmenin S-N ömrüdür.

Durum: bitti.

## FEM plastikliği: karma pekleşme, yük yolu, artık gerilme {#fem-plastik}

Yol haritasında: `fem-plastik` (0.14, P2): J2 plastikliği, izotropik ve kinematik pekleşme, geri dönüş, kalıcı şekil ve artık gerilme. Esnek gövdelerin plastik mafsal modelinin yerini alır.

**Önceden vardı.** J2 plastikliği, izotropik doğrusal ya da ölçülmüş eğriyle pekleşme, radyal geri dönüş, tutarlı teğetle Newton, yükleyip bırakma, kalıcı şekil (`kalici-sekil-olcum`).

**Eklenen.** `Analysis/Fem/ElasticModel.Plastic.cs`:

- Karma pekleşme: `StructuralMaterial.KinematicShare` (0 izotropik … 1 kinematik).
  - Akma yüzeyinin büyüklüğü pekleşmenin izotropik payıyla büyür: σy(α) = σy0 + (1 − k)(σ(α) − σy0).
  - Merkezi (geri gerilme b) kinematik payla akışla birlikte kayar: Prager, Δb = Hk·Δγ·ξ/q; ξ = s − b, q onun von Mises'i.
  - Geri dönüş ξ'yi akma yüzeyine indirir: Δγ = (q − σy)/(3μ + Hi + Hk). Teğet tüm pekleşmeyle kurulur (Simo–Hughes, kutu 3.2).
  - Plastik iş, adımın ortasında σ:Δεp'dir.
- Yük yolu: `SolvePlastic(f, tutulan, yol, adım, adımda)`. Yük sırayla yolun her çarpanına götürülür (yükle, ters çevir, bırak); her yakınsamış adım çağırana bildirilir.
- Yolun tepesindeki gerilme ve sonunda kalan artık gerilme düğümlere aktarılır: her T10 elemanda dört Gauss noktasından geçen doğrusal alan köşelerde değerlendirilir, kenar ortalarında ortalanır.

**Doğrulama.** `SpringbackTests`:

- Bauschinger: 1,5σy'ye çekilip −1,5σy'ye itilen çubuk.
  - Kinematik pekleşmede tam σmax − 2σy = −125 MPa'da yeniden akar ve −1,5σy/E − 0,5σy/H'de biter (%0 fark).
  - İzotropik pekleşmede geri akmaz ve −1,5σy/E + 0,5σy/H'de biter.
- Geri yaylanma: 100 × 10 × 10 mm çelik çubuk, uçlarında kiriş teorisinin kendi gerilmesiyle (dış liflerde σy) 1,4·My momentle bükülür. Kiriş teorisine göre:
  - Yük altındaki eğrilik −%0,4 farklı.
  - Bırakınca kalan eğrilik −%0,7 farklı (doğrulama satırı `fem.springback`).
  - Dış lifteki artık gerilme ∓95,9 MPa (teori ∓100,5).

**Kalan.**

- ~~Uygulamada açılması~~: dayanım analizinin **Plastik** türü (`PartStudy.Plastic`) bitti. Yükleri sekiz adımda koyup sekiz adımda kaldırır. Yük altında plastik gerilmeyi ve yer değiştirmeyi gösterir; ardından **Kalıcı şekil** ve **Artık gerilme** görünümlerini, en büyük plastik şekil değiştirmeyi de tabloda verir. Düğüm değerleri Gauss noktalarından geçen doğrusal alandandır. Akan elemanlarda noktaları kopyalamak da denendi: kiriş testinde artık gerilme −75 MPa'ya düştü (teori −100,5), komşu elastik elemanlar yüzünden tepe değer de akmanın üstünde kaldı. Bu yüzden doğrusal alanda kalındı; tekil köşede düğüm değeri akmayı biraz geçebilir. Test: `SpringbackTests.APlasticStudyKeepsTheSetOfALoadPastTheYield`.
- ~~Dünyadaki esnek gövdeler~~ bitti: plastik mafsalın yerine kesit lifleri geldi (`Sandbox/WorldPhysics.FlexFibres.cs`).
  - Her kesit bir lif ızgarasıdır: dikdörtgende 16 × 16, çubukta 8 halka × 32 dilim. Lifler eğrilikleriyle uzar, ε = κa·z + κb·y. Her lif FEM'in tek boyutlu J2 yasasıyla, malzemenin karma pekleşmesiyle akar.
  - Kesitin momenti liflerin toplamıdır. Izgara, ikinci momenti tam kesitinkine eşitlenecek biçimde ölçeklenir; elastikte yay momentinin aynısını verir.
  - Eklem yayı momenti dinlenme açısının kaymasıyla taşır (eğilme − M/k), mafsaldaki gibi. İlk akmaya varmamış kesit hesaplanmaz.
  - İnce cidarlı borular mafsalda kalır, çünkü önce duvar burkulur ya da kesit çöker. Bimetaller de mafsalda kalır (iki malzeme).
  - Doğrulama (`FlexYieldTests`):
    - 400 × 10 × 10 mm, 20 parçalı S235 konsol uçtan 1,2·My'ye kadar yavaş yüklenip bırakılınca 171,8 µm kalıcı şekil tutar. Kiriş teorisi 160,1 µm verir (+%7; doğrulama satırı `flex.yield-set`).
    - Eski mafsal 1,5·My'nin altında hiç kalıcı şekil tutmazdı.
    - Aynı yükte 200 mm'lik FEM, kökü daralmaya serbestken teorinin %2,5 altında kalır. Kök yüzü bütün tutulunca %25 az akar: kesitin yanları daralamaz, gerilme üç eksenli olur ve von Mises düşer.
  - Mevcut esnek gövde, plaka, kanat, altın iz, şablon ve enerji testleri geçer (290).
  - Bulunan ve ayrı düzeltilen hata: kalın kesitli bir çubuk çok parçaya bölününce (10 × 10 mm'yi 20 parçaya) parçaların ω'sı esnek alt adımın tabanını aşıyor ve dünya patlıyordu.
- Ölçülmüş bir çekme eğrisiyle pekleşme `kalici-sekil-olcum`'da var. Geri yaylanma ölçüm yerine kiriş teorisiyle karşılaştırıldı (`fem.springback`, `flex.yield-set`).

Durum: bitti.

## Sıvının yüzey gerilimi modeli {#sivi-yuzey-modeli}

Yol haritasında: `sivi-yuzey-modeli` (0.14, P1). `yuzey-gerilim-dogrulama`, `sivi-karismaz` ve `sivi-kabarcik` buna dayanır.

**Bulunan.** Test oturumunun su birikintisi kapalı biçimin (h = 2·l_c·sin(θ/2)) altında kaldı: PTFE'de %26, PLA'da %33.

- Yapışma kapalıyken (θ = 180°) birikinti 3,41 mm'de durdu; kapalı biçim 5,46 mm. Buradan etkin σ, suyunkinin 0,39 katı.
- Kirkwood–Buff bağıntısı sürekli bir ortam varsayar. Parçacık kafesinin kesme işi bu çözünürlükte (h = 2s) süreklinin ancak 0,84'ü.
- Asıl sorun: kohezyonun sin(πr/h) çekimi parçacıkları kendi tepe noktasındaki aralığa toplar ve sıvı kafese kilitlenir. Ağırlıksız serbest bir blok yuvarlanmıyor, uzun kalıyor; sıvı küçük bir akma gerilmesi varmış gibi davranıyor. Birikintide yerçekimi bu kilidi aşıyor, damlada yüzey gerilimi aşamıyor.
- Yol üstünde düzeltilen: sıkışmazlık itişi açısal momentumu korumuyordu. Ağırlıksız damla 0,7 s'de 12 rad/s'ye kadar kendi kendine dönüp dağılıyordu (57152ffd, `LiquidSpinTests`).
- Kohezyon kazancını birikintiye göre ayarlamak bir çözüm değil: hem birikinti bağımsız bir doğrulama olmaktan çıkar, hem de kilit sürer.

**Yöntem.** Akinci, Akinci ve Teschner (2013), "Versatile Surface Tension and Adhesion for SPH Fluids":

- Kohezyon, kısa erimde iten bir çekirdekle C(r) olur. Böylece kümelenmeye karşı durur.
- Eğrilik terimi −γ·m·(n_i − n_j) eklenir. n, renk alanının ölçekli gradyanıdır (n_i = h·Σ m/ρ_j ∇W). Yalnız yüzeyde sıfırdan farklıdır ve yüzeyi küçültür; kilitli kafeste damlayı yuvarlayan kuvvet budur.
- Yüzeydeki eksik komşular K_ij = 2ρ0/(ρ_i + ρ_j) ile düzeltilir.
- Duvar yapışması, aynı yazıdaki sınır parçacığı yapışmasının yarı uzay karşılığıdır: (1 + cos θ)/2 ile ölçeklenir.
- Kuvvetin σ'ya bağlanması yöntemin kendi kanonik sınamasından türetilir, birikintiden değil. Kanonik sınama, serbest bir damlanın l = 2 salınımıdır: ω² = 8σ/(ρR³) (Rayleigh). Kazanç ve nasıl ölçüldüğü kodda not olarak durur.
- CSF (renk alanından eğrilik, kuvvet σκn) de düşünüldü ama seçilmedi: iç kohezyonu yoktur ve konum tabanlı çözücüde serbest yüzeyi bir arada tutmaz; düşük çözünürlükte eğriliği de gürültülüdür.

**Doğrulama.**

- Kanonik: ağırlıksız bir blok 0,2 s içinde yuvarlanır; l = 2 frekansı Rayleigh'e %10 içinde.
- Bağımsız: Test oturumunun su birikintisi (`SurfaceTensionValidationTests`, PTFE ve PLA) kapalı biçime %15 içinde. Ardından Jurin kılcal yükselmesi ve küçük damla açısı.
- Bütün sıvı testleri (Liquid, Vapour, LiquidCoupling, Golden, şablonlar) yeniden koşulur. Bir altın iz değişirse hangisinin, neden ve ne kadar değiştiği commit mesajına yazılır.

**İlk deneme (6 Aralık).** Akinci kohezyonu, eğrilik terimi ve yüzey düzeltmesi, s = 0,5 mm'de (damla yarıçapı 14 parçacık).

- Eğrilik terimi kafes kilidini çözüyor. Yalnız kohezyonla kalan blok 0,4 s'de bile yuvarlanmıyor; eğrilikle %15 uzatılmış bir elipsoit yaklaşık 30 ms'de küreye dönüyor ve salınıyor.
- Salınım frekansı yaklaşık 20 Hz, Rayleigh'in l = 2 değeri ise 6,2 Hz. Eğrilik kazancı ×0,5'ten ×2'ye değişince frekans neredeyse aynı kalıyor ve salınım iki-üç periyotta sönüyor; gerçek bir su damlasının viskoz sönüm süresi ise R²/(5ν) ≈ 10 s. Bu çözünürlükte konum tabanlı çözücünün yüzey dinamiği σ'yı değil kendi sertliğini ve sönümünü izliyor. Rayleigh frekansı bu yüzden burada kalibrasyon olamaz.
- Duragan ölçü olarak 180°'lik birikinti (duvar çekimi kapalı) laboratuvarın "sessile puddle" yöntemiyle σ'yı doğrudan verir: h = 2·l_c. Yeni modelle bu birikinti 2 s sonra hâlâ 10,6 mm'de ve yavaşça yayılıyor (beklenen 5,46 mm; gerçek su yarım saniyede oturur). Sıvı bu çözünürlükte büyük bir ek viskozite ya da akma gerilmesi varmış gibi davranıyor; bu, yüzey kuvveti ne olursa olsun bütün kılcal ölçüleri bozar.
- Sonuç: nicel kılcallık için çözücü düzeyinde bir değişiklik gerekiyor. Ya yüzeyde daha ince parçacık (uyarlanabilir çözünürlük) ya da basıncı açık çözen bir yöntem (IISPH/DFSPH); yüzey terimi tek başına yetmiyor. Deneme kodu dalda tutulmadı. Dönme hatasının düzeltmesi (57152ffd) bundan bağımsız ve main'de.

Durum: inceleniyor; çözücü değişikliğinin kapsamı ana oturumla ve kullanıcıyla kararlaştırılacak.

## Faz değişiminde kütle ve gizli ısı {#faz-degisim-izleme}

Yol haritasında: `faz-degisim-izleme` (0.14, P2): buharlaşan, yoğuşan ve donan kütle ile gizli ısının ayrı defteri; kapalı kapta basınç ve sıcaklık analizi.

**Defter.** `WorldPhysics.PhaseBooks` (`Sandbox/WorldPhysics.Phase.cs`) her tür (su, etanol buharı…) için tutulur. Her faz değişiminin kütlesi ve gizli ısısı, değişimin olduğu yerde, aynı sayıyla yazılır:

- Isı alanlar:
  - kaynama: ısıl adımın buhar gücü;
  - yüzeyden buharlaşma: L(T);
  - pusun yeniden buharlaşması: puf dengesi;
  - parçadan kuruma: L(T_s);
  - kırağının süblimleşmesi: L + L_f;
  - erime: L_f.
- Isı verenler:
  - pus oluşumu;
  - parçada yoğuşma: L(T_s);
  - odanın neminden çiy (L) ya da kırağı (L + L_f);
  - donma: L_f.
- `VapourIn` / `VapourOut` buhara giren ve buhardan çıkan kütledir. `HeatTaken` / `HeatGiven` alınan ve verilen gizli ısıdır.

**Kapalı kap.** `VesselState(sıvının kimliği)` kapalı kabın gazını okur:

- basınç ve iki parçası: kapanırken hapsolan hava p₀·(T/T₀)·(V₀/V) ile toplanan buhar ρ_v·R·T/M (`Headspace.AirPressure`, `VapourPressure`);
- buharın sıvının sıcaklığındaki doyma basıncı (Antoine) ve bağıl doyma;
- sıcaklık, hacim ve o basınçta kaynama noktası.

**Doğrulama.** `PhaseBookTests`:

- 95 °C açık su: 2 s'de 22,9 mg buharlaşır, defterdeki sıvının kendi sayısıyla aynı. Isısı 2,2728 MJ/kg, o sıcaklıktaki L 2,2731. Buhara giren eksi çıkan kütle 22,4 mg, havadaki ve odaya karışan buharla aynı.
- 25 °C ve %60 nemli odada −10 °C blok: 7,10 mg kırağı, 2,8994 MJ/kg (L + L_f 2,8993); çiy yok.
- 5 kg kapakla kapalı, kaynayan tencere: 109 055 Pa = 100 160 Pa hava + 8 894 Pa buhar, tam eşit. Buhar doymanın altında; su 101,94 °C'de kaynar, Antoine'ın o basınçtaki değeriyle aynı.

Durum: bitti.

## Büyük yer değiştirme {#fem-buyuk}

Yol haritasında: `fem-buyuk` (0.14, P2): geometrik doğrusal olmama, Newton–Raphson ve yay uzunluğu, burkulma sonrası; esnek gövdelerin büyük dönme modeliyle karşılaştırma.

**Model.** `Analysis/Fem/ElasticModel.Large.cs` (`SolveLarge`), toplam Lagrange formülasyonu:

- F = I + ∇u, Green–Lagrange şekil değiştirmesi E = ½(FᵀF − I).
- Saint Venant–Kirchhoff gerilmesi S = λ·tr(E)·I + 2μE: büyük dönme, küçük şekil değiştirme.
- İç kuvvet ∫(F·S)·∇N dV₀.
- Tutarlı teğet: malzeme parçası λ(F∇Na)(F∇Nb)ᵀ + μ[(FFᵀ)(∇Na·∇Nb) + (F∇Nb)(F∇Na)ᵀ] ile geometrik parçası (∇Na·S·∇Nb)·I. Küçük yerdeki doğrusal rijitliğe iner.
- Her adım Newton ile çözülür. Yakınsama: artığın yükün 10⁻⁹'una inmesi ya da düzeltmenin yer değiştirmenin 10⁻¹⁰'una inmesi (çok küçük yükte artık yuvarlama tabanındadır).
- Yay uzunluğu Crisfield'in küresel yöntemidir: ψ² = |K⁻¹f|² ilk adımda, yarıçap yakınsama zorluğuna göre (beş yineleme hedefi) uyarlanır, tam yüke varınca son adım yük kontrolüyle kapanır.

**Doğrulama.** `LargeDeflectionTests`; elastika testin içinde atışla çözülür (θ'' = −k·cos θ ya da −k·sin θ, θ(0) = 0, θ'(1) = 0):

- 200 × 5 × 5 mm çelik konsol, uçta 2·EI/L² ölü yük. Uç inişi 0,4922 L (elastika 0,4935), geri çekilmesi 0,1600 L (0,1606); doğrusal teori 0,667 L derdi. Satır `fem.large-bend`.
- Aynı çubuk ekseni boyunca Euler yükünün 1,2 katına itilir, binde bir yan yük kusur olarak eklenir. Yay uzunluğuyla 55 adımda tam yüke varır; ucun yana sehimi 0,6408 L (burkulma sonrası elastika 0,6488, −%1,2). Satır `fem.postbuckling`.
- Küçük yükte doğrusal çözümle aynı.
- Esnek gövdelerle karşılaştırma: dünyadaki 200 × 10 × 1 mm, 20 parçalı PLA şerit, ağırlıksız, uç parçasında 2·EI/a² ölü yük. Ucun yer değiştirmesi 104,32 mm, elastika 104,39 mm (99,22 mm iniş ve 32,45 mm geri çekilme; −%0,07). Satır `flex.large-bend`. Esnek gövdelerin parçalı büyük dönme modeli bu sehimde FEM kadar doğru.

**Uygulamada.** Dayanım analizinin statik türünde **Büyük yer değiştirme** anahtarı vardır (`PartStudy.LargeDisplacement`). Yükler on adımda konur. Yer değiştirme, düğümlerdeki Cauchy gerilmesi (σ = F·S·Fᵀ/det F, `ElasticModel.LargeStress`) ve onlardan çıkan emniyet katsayısı ile ömür, küçük yer değiştirmenin cevabının yerine geçer. Varsayım satırı da buna göre değişir. Test: `LargeDeflectionTests.AStudyWithLargeDisplacementFollowsTheElastica`. 60 × 4 × 1 mm PLA şerit 2·EI/L² ile 29,27 mm iner (elastika 29,61 mm); anahtar kapalıyken 39,28 mm.

Durum: bitti.

## Parçalar arası temas {#fem-temas}

Yol haritasında: `fem-temas` (0.14, P2): sürtünmeli temas, cıvatalı bağlantının ön gerilmesi, geçme bağlantılar; Hertz %5 içinde, ön gerilmeli cıvatanın sıkıştırdığı plakalar.

**Yapılan (7 Aralık).** `Analysis/Fem/ElasticModel.Contact.cs` ve `TetMesh.Combine`:

- Düğümden yüzeye temas. Her bağımlı düğüm, parçanın yapıldığı halde ana yüzün en yakın noktasıyla eşlenir: yüzün kuadratik şekil fonksiyonları ve normali kullanılır (küçük kayma). Ana yüz katı bir düzlem de olabilir.
- Boşluk g = g₀ + (u_s − Σ N_k u_k)·n ≥ 0, artırılmış Lagrange ile sağlanır. Her turda kapanan boşluklara ε = 10·E·h ceza konur, çarpanlar kuvvet olarak tutulur, ardından λ ← max(0, λ − ε·g). Bitiş: basan boşluklar kapalı ve açık olanların hiçbiri basmıyor. Değen düğüm (g = 0) baştan etkin sayılır.
- İki ayrı ağ tek modelde birleşir; desen, elemanlara ek olarak her bağlantının düğümlerini kapsar.

**Doğrulama.** `FemContactTests`:

- Katı zemine basan blok basıncını tam geçirir (100,00 N / 100,00 N) ve zemine girmez.
- Ayrı ağlanmış iki blok (yüz düğümleri eşleşmiyor) kuvvetin hepsini geçirir; alttakinin gerilmesi %7 içinde düzgün. Düğümden yüzeye temas eşleşmeyen ağlarda yama testini tam geçmez; tam geçiş için havan (mortar) yöntemi gerekir.

**Sürtünme (8 Aralık).** `Analysis/Fem/ElasticModel.Friction.cs`. Daha önceki üç deneme (aşağıda) sistemleri simetrik tutmaya çalıştığı için oturmadı. Bu kez:

- **Yük yolu.** Yükler adım adım konur (`FrictionSteps`, 8). `SolveContactPath` birden çok yük bacağı alır: önce bastır, sonra it. Sürtünmenin cevabı sıraya bağlıdır: Cattaneo'nun kısmi kayması önce basılıp sonra itilen yüzeyindir, aynı oranda birlikte büyüyen yükte yüzey kaymaz. İlk bacak 1/64 ve 1/16'lık iki küçük adımla başlar: bir çizgi ya da noktadan değen parça, temas yaması oluşmadan öbürüne bastırılmasın.
- **Her adımda yarı düzgün Newton.** Normal p = ⟨λ − ε·g⟩. Teğette deneme kuvveti λ_T − ε_T·(s − s₀); μ·p içindeyse yapışır, dışındaysa μ·p ile deneme yönünde kayar (geri eşleme). Kayan düğümün tutarlı teğeti μ·p·ε_T/|t*|·(P − ŝŝᵀ) ve normal kuvvete bağ olan −μ·ε·ŝnᵀ'dir. Bu bağ simetrik değildir: doğrusal sistemler BiCGSTAB ile çözülür. Ön koşullayıcı simetrik kısmın Cholesky çarpanıdır; tam teğetten kayan düğüm başına bir ranklık farkla ayrıldığı için birkaç çarpımda oturur. Çarpan BiCGSTAB 25 çarpımda oturdukça turdan tura tutulur. Adım oturunca normal ve teğet çarpanları artırılır: yapışan düğüm çapasına göre kuvvetini tutar, cezanın esnekliğiyle sürünmez.
- **Değen ama basmayan düğüm** teğette baştan yapışık sayılır (normal ve teğet ceza). Böyle sayılmazsa ilk Newton adımı parçayı fırlatıyordu (artık 10⁵).

**Doğrulama.** `FrictionContactTests`: 10 mm'lik çelik blok, 1 MPa'yla katı zemine basılı, μ 0,3, arka yüzü yumuşak bir yayla (10⁵ N/m) bağlı, üstünden itiliyor:

- μN'nin yarısıyla (15 N): zemin 14,998 N taşır, blok kımıldamaz (kenar düğümleri basıncın Poisson yayılmasıyla kayar, ortası yapışır).
- μN'nin 1,5 katıyla (45 N): hiçbir düğüm yapışmaz, zemin tam μN taşır (30,003 N), yay kalanı alır: 149,88 µm (beklenen 150,00).

**Denenen, gönderilmeyen: Cattaneo'nun kısmi kayması.** Düzlem şekil değiştirmede silindir dilimi (R 10 mm, 0,3 mm kalınlık; yüzleri düz tutulmuş, kutu ağı sektöre bükülerek temasta inceltilmiş, 32 301 bilinmeyen), Hertz yarı genişliği 1,5 mm olacak kadar bastırılıp μP'nin yarısıyla itildi. İtmenin temas üzerindeki momenti üst yaya konan doğrusal bir normal yükle sıfırlandı.

- Hertz tutuyor: a 1,4545 mm (Hertz 1,5000; aynı ağ sürtünmesiz 1,4502).
- Yapışma bölgesi tutmuyor: kuvvetlerin ikinci momentinden yarı genişlik 0,718 mm, Cattaneo 1,028 mm (−%30). ν 0,3 ile −%12 idi; ν 0,49'da (Dundurs β ≈ 0) fark büyüdü, yani sebep normal–teğet bağı değil.
- Teğet artırılmış Lagrange sonucu değiştirmedi (0,714 → 0,718 mm).
- Düğüm düğüm döküm: itilen yöndeki kenarda kayma bölgesi temiz (x > 0,49 mm, her düğüm tam μp). Arkadaki kenarda sürtünme kuvveti düğümden düğüme işaret değiştiriyor. Bu, ikinci derece (T10) elemanlarda düğümden yüzeye temasın bilinen yapay davranışı: düzgün bir yüzey kuvvetinin köşe ve kenar ortası düğümlerine düşen payları çok farklıdır, düğüm başına tek ceza onları birbirine karşı salındırıyor.
- Gereken: ceza ve kuvvetleri yüz üzerinde integralle dağıtan (havan/segment) temas. Ayrı bir iş.
- **İkinci tur (8 Aralık), gönderilmedi.**
  - Yüz integralli temas: bağımlı yüzlerin yedi Gauss noktasında boşluk ve kayma, kuvvet şekil fonksiyonlarıyla düğümlere. Blok testi aynı sonuçları verdi (30,003 N, 149,88 µm). Silindirde ilk yük adımı oturmadı: temas bir çizgide başlıyor, Gauss noktaları en alt çizgide olmadığı için başta hiçbiri değmiyor (sistem tekil); en yakın noktalar değmiş sayılınca da Newton ilerlemedi (artık 0,94'te kaldı).
  - Düğüm cezası düğümün temsil ettiği alanla (kuadratik yüz dört alt üçgene bölünür; köşe alanın 1/12'si, kenar ortası 1/4'ü): yapışma yarı genişliği 0,616 mm, Cattaneo 1,029 (−%40). Daha kötü.
  - Dökümün gösterdiği: basınç simetrik, kayma değil. İtilen yan geniş bir bantta kayıyor, arka yan çoğunlukla yapışık. Cattaneo yarı uzayı varsayar: uzaktaki itiş temas bölgesini rijitçe öteler. Bu sektör ise temas yarı genişliğinin yalnız dört katı derin ve yanları serbest; üstten itilince kesilip eğiliyor, temasın iki yanı farklı yer değiştiriyor. Sınamanın kendisi yarı uzayı temsil etmiyor olabilir. Temas küçültülünce (a 0,6 mm) çözüm temas kuvveti bulmadı; incelenmedi.
  - Sonraki deneme: yarım disk (yük merkezden), ya da iki eş silindir. İkisi de yarı uzaya daha yakın.

**Kalan.**

- ~~Sürtünme (yük adımlarıyla)~~ yapıldı (yukarıda). Kalan: Cattaneo'nun kısmi kaymasını geçirecek yüz integralli (havan) temas.
- ~~Ön gerilmeli cıvatanın sıkıştırdığı plakalar~~ bitti (`BoltedPlateTests`). Ayrı ağlanmış, temas eden 40 × 40 × 5 mm iki çelik plaka; 20 kN ön yük 16 mm pulun alanına üstten ve alttan basar.
  - Ön yükün hepsi bağlantıdan geçer (19 894 N; pulun dairesi yüzlerin merkezleriyle seçildiği için 20 000 N değil).
  - Plakalar cıvatanın çevresinde basılı kalır ve kenarlarına doğru açılır (3,64 µm).
  - Basılı bölgenin çapı (kuvvetin %99'unu taşıyan yarıçap) 20,16 mm. VDI 2230'un bağlantıdaki basınç konisi d_w + l_K·tan φ = 20,65 mm (tan φ = 0,362 + 0,032·ln(β_L/2) + 0,153·ln y = 0,465); fark −%2,4.
- Hertz %5. Ağ üreticisi ızgara çizgileri boyunca incelttiği için temas yamasını yerel inceltmek bütün parçayı inceltiyor. Ana oturumun kararıyla Hertz, `fem-ag-iyilestirme`'nin yerel inceltmesinin doğrulaması olarak onunla birlikte kapanacak.

Durum: kısmen.

## Yerel ağ inceltme (ikiye bölme) ve Hertz {#fem-ag-iyilestirme-bolme}

Yol haritasında: `fem-ag-iyilestirme` (çözücü tarafı) ve `fem-temas`'ın Hertz'i. Ana oturumun kararıyla Hertz, yerel inceltmenin doğrulaması olarak onunla birlikte kapandı.

**Sorun.** Ağ üreticisi ızgaradan kurulur. Var olan bölgesel inceltme ızgara çizgilerini böler; o çizgiler bütün parçadan geçer. Bir küre temasını 0,15 mm'ye inceltmek, bütün küreyi o yönlerde inceltiyordu.

**Yöntem.** `TetMesh.FromSolidLocal` (`Analysis/Fem/TetMesh.Local.cs`):

- Parça kendi boyunda doğrusal ağlanır.
- Bölgelerdeki elemanlar, en uzun kenarları bölgenin boyundan uzun kaldıkça en uzun kenarlarından ikiye bölünür. Rivara'nın en uzun kenar yolu kullanılır: bir kenar bölünmeden önce, ona komşu her eleman o kenarı kendi en uzunu olarak taşımalıdır; değilse önce o elemanın en uzun kenarı bölünür. Ağ uyumlu kalır ve açıları sınırlı olur.
- Bir sınır kenarının yeni orta düğümü parçanın yüzeyine oturtulur. Bir eleman ters dönecekse düz ortada kalır.
- Ardından kuadratik elemanlar (eğri sınır orta düğümleriyle) ve yüzey bulunur.

**Doğrulama.** `LocalRefineTests` ve `HertzContactTests`:

- 20 mm küp, 4 mm'den bir köşesinde 0,5 mm'ye inceltilir. O köşede en uzun kenar 0,500 mm. Her yüz en çok iki elemanda; sınırı küpün bütün yüzeyi (2400 mm²), hacmi tam. Ölçekli Jacobian en az 0,58.
- İçinde inceltilmiş küpte çekme gerilmesi her yerde düzgün (yama testi, 10⁻⁸).
- Kürenin dibinde inceltilen yüzey düğümleri kürenin üstünde.
- Hertz: R 10 mm çelik kürenin çeyreği (simetri düzlemleri), 2 mm ağ, kutbunun altında 0,15 mm'ye bölünmüş, katı düzleme basıyor.
  - Temas yarıçapı düğüm kuvvetlerinin ikinci momentinden alınır: Hertz basıncı için ∫p·r²dA / ∫p dA = (2/5)·a².
  - a 1,4849 mm (Hertz 1,5000, −%1,0), p₀ 21,42 GPa (Hertz 20,99, +%2,0). Doğrulama satırı `fem.hertz`.

**Kalan.** Bu inceltme henüz dayanım analizine bağlı değil; analiz delik ve köşelerde ızgara inceltmesini kullanıyor. Ayrıca `fem-ag-iyilestirme`'nin arayüz parçaları duruyor: kalite haritası, sınır koşullarının yüz seçimiyle girilmesi, modal ve dinamik sonuçların ayrıntılı görünümü.

### Dayanım analizine bağlama denemesi (7 Aralık)

Amaç: çalışmaya "ağı hataya göre incelt" anahtarı. Zienkiewicz–Zhu tahmini her turda ağı hatanın toplandığı yerde inceltir, son turun çözümü çalışmanın sonucu olur. Sabit düğüme değen elemanlar işaretlenmez, çünkü kenetin kenarı tekildir ve her turu kendine çeker. İki yol denendi, ikisi de gönderilmedi.

**İkiye bölmeyle.** 25 × 40 × 1 mm'lik çeyrek plaka, R 5 mm delik, 3 mm ağ:

- Tahmini hata turdan tura düştü (%3,45 → %0,65), ama Kt 2,52'den 2,27'ye indi (Peterson 3,133).
- Sebep taban ağ. Tek hücre kalınlığındaki plakada deliğin bütün duvar düğümleri üst ya da alt yüzün üstünde. Izgaranın oturtması onları "yüzeyde" sayıp bırakıyor; delik 7 mm'ye varan bir çokgen kalıyor. İkiye bölme o yanlış biçimi inceltiyor.
- Kenar düğümleri için bir öznitelik oturtması denendi. Düğüm, üstünde olduğu yüzlerin düzleminde tutuldu; yüzeyden kopuk komşu yüzlerin, kendi normalleri boyunca bulunan yüzeyine en küçük kareyle yaklaştırıldı. Taban delik %5–8'e kadar düzeldi. Ama ince elemanlar arasında eski düğümler yerinde kaldı, delik dalgalandı ve Kt 4,3–4,9'a çıktı.
- Doğru yol ya inceltme sırasında düğüm düzgünleştirme (iç düğümleri yer açacak biçimde kaydırmak), ya da boyut alanıyla çalışan yapısız bir ağ üretici. İkisi de ayrı bir iş.

**Izgara çizgileriyle** (`AdaptiveFem`, her turda yeniden ağlar). 100 × 50 × 5 mm plaka, Ø5 mm delik, 8 mm ağ:

- %5 hedefle bir turda durdu, Kt 1,17 (Peterson 3,023). Bütün parçanın enerji normu yerel bir tepeyi göstermiyor.
- %1 hedefle, yüklü ve sabit düğümlere değen elemanlar dışarıda bırakılınca üç turda Kt 2,95'e geldi (−%2,5).
- Ama 432 elemandan 33 720'ye çıktı ve elemanların %15'i kötü biçimli oldu. Çizgiler bütün plakayı kesiyor; delikten uzakta 0,6 × 8 × 5 mm'lik hücreler kalıyor. Her çalışmada bu uyarıyı gösteren bir anahtar sanayi düzeyinde değil.

**Kalan.** Çalışmaya bağlama, ya düğüm düzgünleştirmeli ikiye bölmeyi ya da yapısız ağ üreticiyi bekliyor. Bu denemeden giren tek düzeltme ikiye bölmede: bir sınır kenarının yüzeye oturan yeni düğümü, iki yarının her biri bütünün hacminin en az dörtte birini tutmuyorsa düz ortada kalır. Önceden yalnız işaretine bakılıyordu ve yüzey noktası başka bir düğüme yaklaşınca neredeyse yassı elemanlar doğuyordu: üçüncü turda ters dönmüş elemanlar, sıfır uzunluklu kenarlar. Hertz ve yerel inceltme sonuçları değişmedi (a 1,4848 mm, p₀ 21,418 GPa). Denemelerin kodu çalışma klasöründe saklı, gönderilmedi.

## Ağ kalitesi haritası {#fem-ag-kalite-haritasi}

Yol haritasında: `fem-ag-iyilestirme`'nin arayüz parçası. Ana oturum 7 Aralık'ta arayüz parçalarını bu oturuma bıraktı.

**Sorun.** Ağ kalitesi yalnız bir özet satırıydı (en kötü değer ve yeri). Kötü elemanların nerede toplandığı, yani hangi gerilmeye güvenilmeyeceği, parçanın üstünde görünmüyordu.

**Yöntem.**

- `MeshQuality.Element`: her elemanın kalitesi, ölçekli Jacobian ile (eğri elemanda) Jacobian oranının küçüğü. Düzgün eleman 1, 0,1'in altı kötü, 0 ve altı ters dönmüş.
- `NodeQuality(mesh)`: her düğüm en kötü elemanının değerini alır. `PartStudyResult.NodeQuality` çözümle gelir.
- Sonuçlarda **Ağ kalitesi** çipi. Ölçek her ağ için 0–1; düşük değer kırmızı, emniyet katsayısındaki gibi. Tabloda en kötü değer yazar.

**Doğrulama.** `MeshQualityTests.TheQualityMapGivesEachNodeItsWorstElement`:

- Delikli plakada her düğüm, elemanlarının en kötüsünden büyük değildir.
- Haritanın en küçüğü, özetin en kötü değeridir.
- İğne gibi ince hücrelerin bütün düğümleri 0,1'in altındadır.

Görüntü `--fault study:quality` ile alındı. contrast, layout, frame ve token denetimleri temiz.

## Yüz seçimiyle sınır koşulları {#fem-sinir-kosullari}

Yol haritasında: `fem-ag-iyilestirme`'nin arayüz parçası; yol haritasının sözü "kullanıcının tanımladığı sınır koşulları (yer değiştirme, basınç, yay, sıcaklık)".

**Var olan.** Dayanım analizinde seçili yüzler tamamen sabitlenebiliyor, kuvvet ve basınç yüklenebiliyor. Çözücüde esnek mesnet (`ElasticModel.AddSupport`, yüzey başına yay), eksen eksen tutma (`FixNodes(x, y, z)`) ve sıcaklık alanından ısıl gerilme (`SolveTemperature`, `NodeTemperature`) zaten var; analiz bunları kullanamıyordu.

**Karar.**

- **Kayar sabitleme:** bir sabitlemenin tuttuğu eksenler seçilir (X, Y, Z ya da ikisi). Hepsi tutulursa sabit, biri ya da ikisi tutulursa yüz diğer yönlerde kayar (silindir mesnet, simetri düzlemi). Tutulan yönde yer değiştirme sıfırdır.
- **Esnek mesnet:** seçili yüzler yatak katsayısı k (N/mm³, birim alan başına yay) ile tutulur: her yöne ya da yalnız X, Y ya da Z boyunca. Kauçuk takoz, zemin, yumuşak bağlantı. Statik (küçük yer değiştirme), frekans ve geçici analizde; burkulma, plastik ve büyük yer değiştirme kendi teğet rijitliğini kurduğu için orada kullanılmaz (ön denetim hatası).
- **Sıcaklık:** seçili yüzler verilen sıcaklıkta tutulur; parçanın içi kararlı iletimle ısınır, öteki yüzler yalıtılmıştır. Isıl gerilme bu alandan ve malzemenin genleşme katsayısından gelir; gerilmesiz sıcaklık çalışmayla birlikte saklanır (20 °C). Yalnız statik (küçük yer değiştirme) analizde. Sonuçlarda **Sıcaklık** çipi alanı gösterir.
- Yalnız kayar sabitlemeler varsa her eksen bir yerde tutulmalı, yoksa ön denetim parçanın serbest kaldığını söyler. Her yöne esnek mesnet tek başına da parçayı tutar.
- **Bırakılan:** sıfırdan farklı zorla yer değiştirme. Tutulan serbestlik derecesine değer vermek, her analiz türünde yükün sol tarafa taşınmasını (K·u_p) ve sonuçlara geri eklenmesini ister; ayrı bir iş.

**Uygulama notları.**

- Sıcaklık alanı rijitlik kurulmadan önce çözülür: her eleman kendi sıcaklığındaki E ile kurulur, ısıl yükü de o sıcaklıkta hesaplanır.
- Esnek mesnet, ortası seçili yüzün üstünde (eleman boyunun onda biri içinde) kalan ağ yüzlerine uygulanır. Düğüm toleransı (eleman boyunun 0,35'i) kullanılınca kenar boyundaki yan yüzler de giriyordu; 20×20 mm'lik blok %25 sert çıktı.

**Doğrulama.** `StudyBoundaryTests`:

- Kayar: 100×10×10 mm çubuğun bir ucu yalnız X'te, iki yan yüzü Y ve Z'de tutulur, öteki uç 10 MPa ile çekilir. Ortada gerilme 10,000 MPa'dır.
- Esnek mesnet: 1 N/mm³'lük takoz üstünde 20×20 mm'lik çelik bloğa 400 N; blok 1,0000 mm çöker (F/(k·A)).
- Sıcaklık: iki ucu 20 ve 120 °C'de tutulan bakır çubukta sıcaklık doğrudan 1 mK'den az sapar. Silindir mesnetlerde eşit ısıtılan çubuk α·ΔT·L kadar uzar, gerilmez. İki ucu boyuna tutulup 20 K ısıtılan çubukta gerilme −E·α·ΔT'dir (çelik 48,32 MPa, bakır 39,54 MPa).
- Doğrusal sıcaklık alanı yüz boyu tutulan bir çubuğu gerer: serbest şeklinde uç yüzler eğrilir. Uçları her yönde sabit 10:1 çubukta eksenel gerilme uçların daralmayı tutmasıyla %3 artar. İkisi de fizik, hata değil.

## Modların ayrıntılı görünümü {#fem-mod-gorunumu}

Yol haritasında: `fem-ag-iyilestirme`'nin son arayüz parçası, "modal ve dinamik sonuçların ayrıntılı görünümü".

**Var olan.** Frekans yanıtı ve geçici yük analizi parçanın en düşük sekiz modunu bulur (kütleye göre birimlenmiş biçimleriyle), ama sonuçta yalnız frekansları bir satırda yazıyordu. Hangi modun parçayı nasıl oynattığı ve sekiz modun yükü ne kadar karşıladığı görünmüyordu.

**Karar.**

- Mod biçimleri sonuçla gelir (`PartStudyResult.ModeShapes`).
- Her modun **etkin kütle payı** X, Y ve Z'de: Γ = φᵀ·M·r (r o yöndeki birim öteleme), m_etkin = Γ² (φᵀMφ = 1), parçanın kütlesine bölünür. Payların toplamı modların yükü ne kadar karşıladığını söyler; mühendislikte yaygın ölçüt her yönde %90.
- Panelde **Modlar** tablosu: numara, frekans, X/Y/Z yüzdeleri ve toplam satırı. Bir moda tıklayınca parça o modun biçimiyle (büyütülmüş) ve biçimin büyüklüğüyle (0–1) boyanır; sonuç çiplerinden biri seçilince olağan görünüme dönülür.

**Doğrulama.** `PartStudyTests.TheCantileversFirstBendingModesCarryWhatBeamTheorySays`: kök ucu sabit 100×10×10 mm çelik konsolun iki eş ilk eğilme modu (814 Hz) Y'de ve Z'de toplam %61,2 taşır (Euler–Bernoulli %61,3); ikinci eğilme çifti %19,2 (%18,8), eksenel mod %80,8 (%81,1). Eş frekanslı iki mod kesitin köşegenleri boyunca çıkabilir; tablo bu yüzden ikisine de Y ve Z payı yazar.

## Sıvı çözücüsü: yoğunluk ve diverjans ayrı çözülen SPH {#sivi-cozucu}

Yol haritasında: `sivi-yuzey-modeli` (kısmen), `yuzey-gerilim-dogrulama`, `e-sivi-dokme`. 6 Aralık'taki ilk denemenin bıraktığı karar (yukarıda, [Sıvının yüzey gerilimi modeli](#sivi-yuzey-modeli)): kılcallık için çözücü düzeyinde değişiklik.

**Sorun.** Konum tabanlı çözücü (PBF) yoğunluğu her alt adımda bir kısıt olarak sıfıra çeker. Bu çözünürlükte sıvıya kendi sertliğini ve sönümünü verir: damla 6,2 Hz yerine 20 Hz salınır, birikinti 2 s'de 5,46 mm yerine 10,6 mm'de kalır, sıvı akma gerilmesi varmış gibi davranır. Yüzey kuvveti ne olursa olsun kılcal ölçüler bu yüzden tutmaz. Dökmede 1 ms'lik adım ~2 ms sürüyor; çoğu, duvar ve yoğunluk yinelemeleri.

**Karar önerisi: DFSPH** (Bender ve Koschier, "Divergence-Free SPH", 2015; 2017 genişletmesi). İki ayrı basınç çözümü:

- **Diverjans çözümü:** hız alanı sıkışmasız olsun (Dρ/Dt = 0). Sıvıya PBF'nin kısıt sertliğini değil gerçek sıkışmazlığı verir. Serbest yüzeyde basınç yalnız iter.
- **Yoğunluk çözümü:** biriken yoğunluk hatası düzeltilir (ρ/ρ₀ − 1 < %0,1).
- Her ikisi parçacık başına α katsayısıyla, Jacobi benzeri birkaç yinelemede, önceki adımın sonucundan başlayarak. Basınç açık bir alan olur; duvarlara giden kuvvet ondan okunur.
- **Duvarlar:** bugünkü yoğunluk haritaları (Koschier ve Bender 2017) değişmeden kalır; DFSPH ile birlikte yayımlanmış yöntemdir.
- **Viskozite:** gerçek ν, örtük (Weiler ve diğerleri 2018); kaymaz duvar bugünkü gibi.
- **Yüzey gerilimi:** Akinci, Akinci ve Teschner (2013) kohezyon + eğrilik + yüzey düzeltmesi; duvar yapışması (1 + cos θ)/2 ile. Kuvvetin σ'ya bağlanması Rayleigh salınımından (artık çözücünün sertliği karışmadığı için kanonik sınama olabilir).
- **Adım:** CFL (Δt ≤ 0,4·h/v_max) ile; bugünkü "alt adımda 0,3 aralık" kuralının yerine.
- PBF bir süre ayar olarak kalır (iki çözücü yan yana karşılaştırılsın); bütün testler geçince DFSPH varsayılan olur, PBF kaldırılır.

**Altın izler.** Sıvılı şablonların izleri değişir. Hangisinin, neden ve ne kadar değiştiği commit mesajına yazılır.

**Doğrulama.**

- Hidrostatik: kaptaki suyun tabana basıncı ρgh, %1.
- Baraj yıkılması: cephenin ilerleyişi Martin ve Moyce (1952) ölçümleriyle (boyutsuz zamana göre), %5–10.
- Rayleigh l = 2 damla salınımı ω² = 8σ/(ρR³), %10; viskoz sönüm süresi R²/(5ν) ile.
- 180°'lik birikinti h = 2·l_c, %5; PTFE ve PLA birikintileri (`SurfaceTensionValidationTests`) %15.
- Jurin kılcal yükselmesi h = 2σ·cos θ/(ρ·g·r), %15 (`yuzey-gerilim-dogrulama`).
- Bütün sıvı testleri (Liquid, Vapour, LiquidCoupling, LiquidSpin, MomentumLedger, Golden, şablonlar).
- `e-sivi-dokme`: dökme şablonunda 1 ms'lik adımın süresi 1 ms'nin altına; ölçülerek, `PhysicsTimes` payıyla.

**İlk ölçümler (8 Aralık).**

- Birikinti doğrulaması bugünkü çözücüyle geçiyor: PTFE 4,08 mm (beklenen 4,47, −%9), PLA 3,36 mm (3,32, +%1). 6 Aralık'taki −%26 ve −%33, basınç itişinin merkezi yapılmasından (57152ffd, damla kendi kendine dönmüyor) önceydi. `SurfaceTensionValidationTests` atlanmadan koşuyor.
- Serbest damla hâlâ kilitli: ağırlıksız, %15 uzatılmış 5 mm'lik damla 0,5 s'de yalnız %10'a iniyor, salınmıyor (Rayleigh l = 2: 10,9 Hz). Birikintide yerçekimi kilidi aşıyor; serbest yüzeyde aşamıyor. Kılcal yükselme ve damla salınımı bu yüzden henüz doğrulanamaz.
- Yalnız diverjans çözümü (DFSPH'nin yarısı, konum izdüşümünün ardından hız alanının sıkışması sıfırlanır) denendi, gönderilmedi: damla gevşiyor (%15'ten %5,7'ye) ama aşırı sönümlü, salınmıyor; birikintiyi yayıp 2,66 mm'ye indiriyor (yüzeyde ρ₀'ın altındaki parçacıkların içe toplanmasını sınırlamak da yetmedi).
- Sıradaki: yoğunluk çözümünün de κ ile hız düzeyinde yapılması (tam DFSPH) ve Akinci kohezyonu ile eğrilik teriminin birlikte gelmesi. Kilidi eğrilik terimi çözüyor (6 Aralık), salınımın σ'yı izlemesi için de çözücünün kendi sertliğinin karışmaması gerekiyor.

**İkinci ölçümler.** Tam DFSPH (`LiquidBody.Dfsph.cs`, `DivergenceFree`, kapalı) ve Akinci yüzey gerilimi (`TensionModel.Akinci`, `AkinciScale` = γ/σ) yapıldı. `DropOscillationTests`.

- **Kilidin kaynağı.** Konum tabanlı çözücüde %15 uzatılmış damla 1 ms'de %9–11'de kalıyor (Akinci ile de). 0,1 ms'lik alt adımda %2'ye iniyor ve geri dönüyor. Sönüm adımla büyüyor: izdüşümün hızı düzelttiği hareketten alması. Viskozite, uyku ve yineleme sayısı fark etmiyor.
- **DFSPH.** Kutudaki su konum tabanlıdakiyle aynı yükseklikte durur (16,65 / 16,61 mm), daha sakin (0,07 / 0,36 µJ), en çok %6,7 sıkışma (konum tabanlı %4,3), yoğunluk çözümü alt adımda ~25 yineleme. Sarsılan su kutusunun defteri kapanır (yazılmamış %0,2).
- **Damla.** Yuvarlak durdurulup l = 2 kipi hız alanı olarak verilen damla, Akinci γ = 64σ ile 7,5 Hz'de salınır (Rayleigh 10,9 Hz); kinetik enerji korunur (786 → 782 nJ), ama kip birkaç salınımda parçacıkların kendi hareketine geçer. Sıkıştırılmış kafesten bırakılan damlanın ilk yarım salınımda %90 sönmesi de bu karışmadır.
- **Kohezyon.** Kirkwood–Buff çift çekimi DFSPH ile damlayı diske çevirip dağıtıyor (−%65): yalnız çeken bir çift kuvveti, sıkıştırmaya karşı koyan konum kısıtı olmadan kümeleniyor. DFSPH ile Akinci gerekli.
- **Kalan.** γ'nın σ'ya ayarı (Rayleigh'den; frekans √γ ile: ~γ = 130σ), kipten gürültüye geçişin (çözünürlük, yarıçapta 10 parçacık) azaltılması, sonra birikinti ve Jurin kıyasları DFSPH ile; geçerse varsayılan yapılır ve altın izler yeniden yazılır.

**Üçüncü ölçümler.**

- **Durağan ayar.** Süperhidrofob kaplamada (160°, malzeme tablosuna eklendi) birikinti yalnız σ'ya bağlıdır: h = 2·l_c·sin 80° = 5,37 mm. DFSPH + Akinci ile γ = 64σ'da sıvı tek katman olup tabladan akar, 128σ'da 2,5 s'de hâlâ yayılır (2,9 mm), 256σ'da 4,71 mm (−%12) ve 0,5 s'den sonra hiç kıpırdamaz (yüksek γ'da jel gibi kilitlenme şüphesi). Durağan ayar ~γ = 300σ diyor; damla frekansı ise ~130σ'da Rayleigh'i aşıyor: tek bir γ ikisini birden tutmuyor.
- **Kılcal yükselme yok.** Aralarında 3 mm olan iki cam levha (θ = 25°) havuzda: Jurin +4,49 mm. Ölçülen, levhaların arası havuzdan alçak: konum tabanlı −0,43, DFSPH + çift kohezyonu −1,26, DFSPH + Akinci 256σ −0,33 mm (`CapillaryRiseTests`, atlanıyor). Duvarların Young–Dupré çekimi birikintiyi temas açısında tutuyor ama altı parçacık aralıklı levhalar arasında sütunu yukarı çekmiyor. Çözünürlük değil: 6 mm aralıkta (12 parçacık, Jurin +2,25 mm) konum tabanlı −0,18, DFSPH + Akinci 256σ +0,10 mm.
- **0.16'ya (`sivi-yuzey-2`).** Duvar ıslatmasının sütun ölçeğinde doğrulanması (yoğunluk haritasının duvar dibinde sıvıyı itip itmediği, yapışma çekiminin menisküsün eğriliğine katkısı), yüksek γ kilidi, sonra γ'nın tek ayarı; DFSPH varsayılan değil.
- **Damlanın çınlaması (19 Aralık, ölçüldü).** Kılcal kipteki (`LiquidBody.Capillary`, 0,5 mm parçacık) ağırlıksız damla Rayleigh'in dönemiyle oranı 3, 5 ve 7 mm yarıçapta 0,61, 0,65, 0,63: frekans yarıçapla Rayleigh gibi ölçekleniyor, yani katı gibi bir esneklik değil, dinamikte yaklaşık 2,5σ gibi davranan bir gerilim (durgun birikinti ise σ'nın %12 içinde). Dış adım (1, 0,5, 0,25 ms) etkisiz: sıvı kendi adımını bir parçacıklık kılcal dalganın beşte birine (105 µs) indiriyor. Bu adım zorla 50 ve 25 µs'ye inince oran 0,70 ve 0,73; adımla yavaş yaklaşıyor, bire gitmiyor. Sonraki soru, izdüşümün yüzeydeki eksik yoğunluğa kattığı gerilimin dinamikte durgunluktakinden farklı işleyip işlemediği.
- **Çınlamanın kaynağı (19 Aralık, ölçüldü).** İzdüşüm yalnız sıkışmayı düzeltir (`max(0, ρ/ρ₀ − 1)`), eksik yoğunluğa gerilim katmaz. Hızlı çınlama yüzey geriliminden değil, parçacık yığınının katı gibi kaymaya direnmesinden geliyor. Kılcal kipte basıncı yüzeyde de eşitleyen düzeltme (`Even`, payı 1) kapatılınca damla yuvarlaklaşmıyor: %17 uzun duruyor ve bu biçimin çevresinde 3, 5 ve 7 mm yarıçapta 36, 60 ve 92 ms dönemle titriyor. Dönem yarıçapla doğru orantılı, yani sabit kayma modüllü esnek bir küre (Lamb'in l = 2 kipiyle G ≈ 39 Pa; 5 mm damlanın Laplace basıncı 29 Pa). Eşitleme bu kayma gerilimini kısmen gevşetiyor: payı 0,25'te damla %3, 0,5'te %1 uzun kalıyor; 1'de yuvarlaklaşıp 62 ms dönemle sönerek çınlıyor; 2'de dönem 79 ms'ye (Rayleigh'in 0,86'sı) çıkıyor ama salınım büyüyor, düzeltme enerji katıyor. Yüzeyde kapalı, içte açıkken damla Rayleigh'e yakın (~95 ms) salınıyor ama ağır sönümle ve %3 uzun duruyor. Oran σ ile değişmiyor (1, 1,5, 2 ve 3 kat σ'da 0,66–0,69), genlikle de az (%5–48 uzunlukta 60–71 ms). Payı ayarlamak çözüm değil: yığının kayma gerilimini enerji katmadan gevşeten bir yol gerekiyor (momentumu ve enerjiyi koruyan parçacık kaydırma ya da gevşeme süresi çınlamanın çok altında açık bir kayma gerilimi). `sivi-yuzey-2` buradan başlamalı; ölçüt damlanın Rayleigh dönemi, birikintinin yüksekliği ve Jurin farkı birlikte.
- **Yüzeyin derisi (`sivi-deri`, 19 Aralık, yapıldı).** Yapışmanın eşitlemesi içte kapatılınca damla %15 uzun kalıyor (katılığın kaynağı içteki çekim); yüzeyde de tam eşitlenince gerilim siliniyor (damla Rayleigh'den üç kat yavaş). Yüzeyde yalnız çekimin yüzey düzlemindeki sapması (P·D·P'nin izsiz kısmı) eşitlenince derinin kayma direnci gidiyor, gerilim kalıyor. Render alt adımında oran 0,61–0,65'ten 0,73–0,79'a, 16 µs'de 0,81–1,0'a çıktı; Jurin'de camda iki yön değme çizgisinin tutunuşu içinde (dürtülmüş sekiz koşuda 0,1–0,7 mm ayrık, bir Linux koşusunda 1,35), birikintiler aynı. Kalan iki şey: büyük damlada içte biraz katılık (iç eşitleme Neumann serisinin ikinci terimiyle ve 0,6'da kesiliyor) ve alt adıma bağlılık; derinin genleşme direnci (yüzey seyrelince çekimin artması) de ölçülmedi.
- **Islatma açısı (19 Aralık, ölçüldü; `sivi-islatma` önerisi).** Kılcal kipte duvarın çekimi temas açısını tutturamıyor. 8 mm'lik küp birikinti (h = 2·l_c·sin(θ/2)) verilen 60, 63, 70, 75, 80, 100 ve 110°'de etkin 83,5, 83,5, 82,6, 80,7, 86,3, 114,6 ve 116,6° gibi duruyor; 25 ve 40°'te tek parçacıklık bir filme yayılıyor (camda ilk 1,25 s 0,51 mm kalınlık, 21 mm çap; sonra parçacıkların yarısı filmde, ortada 3,2 mm yığın). Yani 25–75° arası temsil edilemiyor: ya film ya ~80°. Histerezis küçük: dengeden ince bir diskten başlayan PLA 75,3°'ye, naylon 79°'ye çekiliyor (küpten 81 ve 84°). Jurin kollarında aynı film cam ve naylon duvarlara menisküsün 8–11 mm üstüne tırmanıyor ve dar kolu fazla dolu gösteriyor (camda 4,1 mm, yasa 3,0); 0,4 s'de kollar hâlâ çalkalandığından testin son 67 ms ortalaması evreye göre sapıyor (kauçukta +1,15 / son an −0,12). Elenenler: duvarın kaymazlığı (viskoz duvar terimi sıfırken birikinti aynı), ilk katmanın sıkışması (ρ/ρ₀ 0,997, kenarı içe çekiliyor), basıncın eşitlenmesi (film açık/kapalı aynı), ilk katmana çekimin büyüklüğü (tam ıslatmada duvar, sıvı yüzeyinin kendi alt katmanının çekiminin 0,91'i). Yön: açıyı çift çekimin enerji dengesine bırakmak yerine temas çizgisinde Young'ı doğrudan koymak (duvar ve serbest yüzeyin ikisine de yakın parçacıkta yüzey normali ile duvar normalinin açısından duvar boyunca σ(cos θ − cos θ_yerel) kadar bir kuvvet; Breinlinger ve ark. 2013'ün duvar normali düzeltmesinin çift çekimdeki karşılığı). Ölçüt: 25–110°'de birikinti yüksekliği, Jurin iki yönden ve uzun koşuyla, camda film yüksekliği.
- **Kesme esnekliği ve değme çizgisi (20 Aralık, ölçüldü).** Doğrudan sınama: ağırlıksız serbest damlada (R 4 mm, 0,5 mm parçacık, 2176) burulma kipi v = κ·z·(−y, x, 0); yüzey yalnız kendi üstünde kayar, yüzey gerilimi onu geri getirmez, sıvıda yalnız söner (viskozla 120 ms'de 0,96). Bugün salınıyor: 23 ms'de sıfırı geçiyor, dönemi ~88 ms; esnek kürenin ₀T₂ kipiyle (ξ = 2,50) G ≈ 13 Pa, çınlamanın Kelvin kipinden çıkan değerle aynı. Yüzey gerilimi kapalıyken (`SurfaceTensionFactor` 0) aynı damla düzgün söner (0,84). Kapalı, dolu kutuda (serbest yüzey yok) diverjanssız girdap 1 mm parçacıkta (kılcal değil, eşitleme yok) L 16 / 24 mm'de 26,5 / 42 ms'de tersine dönüyor: boyla orantılı, G ≈ 43 / 41 Pa; σ kapalıyken söner. Basınç tek başına esneklik yapmaz: σ kapalı, g 9,81 ve 98,1 iken girdap tersine dönmeden söner (ama yerçekimi altında hızlı: 40 ms'de 0,37, suyun viskozitesinin ~300 katı kadar; konum düzeltmesinin sönümü). Yani esnekliği çift çekimin dizilişe bağlı sertliği yapıyor; `EvenPull` çekimin gerilmesini eşitliyor, sertliğini (uzaklıkla değişimini) değil. Çekimi yalnız yüzey bölgesinde (eksik komşuluk, duvar dolu sayılarak) tutmak damlanın burulmasını ancak yavaşlatıyor (dönem ~120 ms): bu boyda damlanın yarıdan çoğu yüzey bölgesinde. Değme çizgisinde Young kuvveti denendi (ilk katın duvar düzlemindeki ıslak izinin kenarına σ·Δ dışa, çekim nötr ½): cos θ ancak ~0,33·Δ kayıyor, Δ ≳ 1,5'te tek katlı filme kaçıyor; ahşap, alüminyum, PTFE'de ilerleyen ve çekilen açı aynı (takılma değil, sertlik). Yerçekimsiz damlada bugünkü açılar (hacimden): cam 25 → 36°, ahşap 60 → 69°, çelik 70 → 73°, PLA 75 → 77°, alüminyum 80 → 85,5°, kauçuk 100 → 98°, PTFE 110 → 109°; 0,25 mm'de çelik 68°, PTFE 111° (yakınsıyor), cam 40° (yakınsamıyor). Öneri (`sivi-yuzey-2`): kılcal kipte yüzey gerilimini çift çekim yerine yüzeyin biçiminden almak (renk alanının eğriliği ile CSF; çekim yalnız ince tabakayı ve akıntıyı tutmak için kılcal olmayan kipte kalır) ve değme açısını duvardaki yüzey normalini Young'ın açısına çevirerek vermek (Breinlinger ve ark. 2013). İkisi de dizilişe bağlı sertlik taşımaz ve açıyı doğrudan koyar. Ölçütler: burulan damla salınmaz; Rayleigh dönemi %3 içinde; yerçekimsiz damlada 25–110° 3° içinde; birikinti yüksekliği, Jurin iki yönden, camda film yüksekliği; doğrulama sayfasının sıvı satırları.
- **Canlı sıvının basıncı: çalkalanma çok çabuk sönüyor (22 Aralık, ölçüldü).** 100 × 20 mm cam kapta 50 mm su, 2 mm parçacık, ilk çalkalanma kipi; suyun kütle merkezinin salınımına sönümlü kosinüs uyduruldu (artık %1–2). Kuram: ω² = g·k·tanh(kH), dönem 374 ms; gerçek suyun sönümü bu kapta kritiğin %0,9'u (iki uzun duvarın sınır tabakası). Bugün frekans %11 yüksek, sönüm %13,7. Terimler tek tek kapatıldı: viskozite %13,2; hava %11,3; yüzey gerilimi yokken frekans 0,99, sönüm %4,9. Yüzey gerilimi parçacık çiftlerinin çekimidir; suyun içinde çekimler birbirini götürür ama her çift yay gibi kalır (kesme esnekliği maddesiyle aynı kök).
  - *Denenenler.* Çekim yalnız yüzeyde: frekans 0,99, sönüm %7,6; ama su içeriden çekilmeye dayanmaz, 0,5 mm'lik ağırlıksız blokta 288 parçacık kopar (bugün 24). Çekim yalnız sıkışan suda kapalı, kalanı `EvenPull` ile eşitli: blok sağlam, frekans 0,99–1,03, sönüm %9–12,5. İkisinde de duran kap uykuya dalmaz: su 0,2 s'de 0,09 aralıklık bir akışla durulmadan dolanır. Duran suyu bugün yerinde tutan bu sahte esnekliktir; altındaki akışı basınç çözücüsü besler.
  - *Asıl eksik.* Basınç her alt adımda sıfırdan çözülür (4 Jacobi yinelemesi): yerçekimi suyu g·h² kadar sıkıştırır, izdüşüm geri iter. Titreşim, basınçla orantılı sürtünme ve duran suyun dolanması buradan gelir.
  - *Öneri.* λ biriktirilir, toplamı yalnız itebilir, geçen alt adımınkinden başlar (ılık başlangıç), yineleme gevşetilir. İlk deneme (0,9 ile başlama, 0,5 gevşetme): sönüm %1,5, frekans %9 yüksek; ama duran suyun en hızlı parçacığı 54 yerine 109 mm/s. Gevşetmesiz hâli kararsız. Sıra: gevşetmenin Jacobi için köşegenden seçilmesi, alt adım değişince λ'nın h² ile ölçeklenmesi, sonra çekimin sıkışan suda bırakılması ve uykunun suyun toplu akışından okunması.
  - *Ölçüt.* Çalkalanma dönemi %2, sönüm kritiğin %3'ü içinde; duran kap uyur ve titreşimi bugünkünden az; ağırlıksız blok açısal momentumunu korur, 128'den az parçacık yitirir; baraj cephesi, iki kollu kap, kılcal ve buhar satırları sınırlarında; adım süresi bugünkünün 1,2 katını geçmez.
  - *Üçüncü tur (22 Aralık).* Kalan sönümün üç kaynağı ayrıldı. (1) Duvar, durgun sıvıyla dolu yarı uzay sayılıyordu; akış duvar katmanını inceltince basıncı temas taşıyor, temas da enerji alıyordu. Duvar artık ayna: arkasında sıvının görüntüsü var. (2) Basıncın eşitlenmesi alt adımın sonundaki doğrultularla toplanıyordu, itişler ise başındaki doğrultularda; aradaki fark ν ≈ p·Δt/ρ kadar yapay viskoziteydi. (3) Duvarın itişi son dikmesiyle veriliyordu; kabıyla dönen su basınçla frenleniyordu. Üçü de adımın başındaki doğrultuya geçti. Sonuç: dönem kuramın %1'inde, sönüm %5; yüzey gerilimi kapalıyken %1,2 (gerçek su %0,9). Kalan %4 yüzey geriliminin serbest yüzeydeki kaybıdır (`sivi-yuzey-2`).
  - *Sıkışma.* Her alt adım basıncın 0,4'üyle başladığı için kalanı suyun sıkışıklığından bulunur; hata g·H·Δt²/s² ile büyür. Denenen: λ'nın yavaş bir belleği (gerekli kazancı verir ama derin ve ince suda salınır), Chebyshev payları 0,36/2,6/0,48/0,93 (kararsız) ve 0,35/1,6/0,45/0,8 (blok dağılır, çalkalanma %8 hızlanır). 1 / 0,4 / 0,7 suyu en az sıkışık tutar (%1,2) ama 1,7 mL'lik birikinti bir buçuk saniye titrer. Alınan: 0,7 / 0,4 / 0,5 (%1,6; dört turda 0,4 ile %2,0). İlk pay 1,2 ya da son pay 1 olunca duran su da titrer.
  - *Kaba düzey (`sivi-kaba-duzey`, 23 Aralık).* Belleğin çözemediği buydu: bir tur, H derinlikli sütunun yavaş kipinin yalnız (s/H)²'si kadarını alır, belleği uzatmak da o kipi salındırır. Tek boyutlu modelde kipi bir kaba ızgara düzeltmesi tek seferde alıyor ve kararlı. Denenen biçimler: (1) düğümleri 4 aralıkta, matrisi komşuların momentlerinden (κ·∇λ + 2λ·g) kuran biçim duvar dibinde %4 yanlış itiyor, üç adımda dağılıyordu; yüzey parçacıklarını hepsi/hiçbiri diye ayırmak da öyle. (2) Birebir Galerkin: A = Σ Gᵀ·G, G parçacıkların gerçek itişlerinden; sıkışma 50–150 mm'de %0,00. Alınan bu. Düğüm aralığı 4, 5, 6 ve 8'de sonuç aynı; 8 alındı. 27 düğümü aynı olan parçacıklar bir yamada toplanır, eşlenik gradyan yama matrisleriyle çarpar: 2500 parçacıkta 4,7 yerine 0,4 ms, uzağa sıçrayan damla boş düğüm getirmez.
  - *Yüzey tartısı.* Kaba düzey PLA üstündeki 0,2 mL birikintiyi 3,81 yerine 3,96 mm'ye kaldırdı. Yüzey gerilimi basıncı iki katta 200 Pa'a çıkarır; 8 aralıklı düğümler üst katı fazla itip %0,8 gevşetiyordu. Belleği 0,4'ten 0,7'ye çıkarmak yarısını alıyor ama 200 mm suyu dağıtıyor. Alınan: parçacığın payı, geçen alt adımdaki basıncının düğümlerininkine oranıyla tartılır. Oran her alt adımda yeni alınırsa iki parçacığın çarpışması sonrakine taşınır ve derin su yine dağılır; 20 ms'lik ortalaması dağıtmıyor. O turun kendi yerel düzeltmesi de kaldırıldı: üst kat −%0,2'den %0,0'a, birikinti 3,78 mm'ye geldi (toleransla tam çözülen 3,77).
  - *Basıncın alt adımı.* 200 mm (2 mm parçacık, 1 ms) kaba düzeyle de dağıldı: itişler basınçla orantılı, yerinden oynayan parçacığı p·Δt²/(ρ·s²) kadar daha iter. 0,37'de (150 mm) kararlı, 0,49'da değil; alt adım 0,3'te tutulur, basınç düğümlerin ortalamasından okunur ki iki parçacığın çarpışması alt adımı bölmesin.
  - *Kapağa kadar dolu kap.* Her yerde aynı basınç hiçbir şeyi oynatmaz, denklemi yoktur; köşegene en büyüğünün binde biri eklenir. Ortalama basınç ağırlığınkinin 1–8 katı arasında gezer: parçacıklar bozulunca %0,02 fazla yer ister ve kap vermez.
  - *Aynanın çekimi.* Görüntüler yalnız ittiğinde PLA üstündeki 1,7 mL su tek katmana yayıldı (yüksekliği kuramın 0,24–0,4'ü): yana iten basıncın karşısında yana çeken gerilim yoktu. Görüntüler artık sıvının kendisi gibi çeker. Bunun yapışma işi örgüde toplanınca 1,26 σ çıkar (kesintisiz sıvıda σ); duvarın yarı uzayı kalanı verir. σ sayıldığında birikintiler %10–20 alçak durdu ve 16 rad/s ile dönen kapta su duvara fazla bastırılıp kenardan atladı.
  - *Kalan kayıp nerede (22 Aralık, ölçüldü).* 63 × 16 mm sığ tankta, 2 mm parçacıkta sönüm camda %19, alüminyumda %15,6, kauçukta %12, PTFE'de %8; yüzey gerilimi yokken %2,4 (gerçek %1,3; önceki sürüm camda %38,8). Adım (1–0,125 ms), tur sayısı (4–16), viskozite, hava ve parçacık boyu (1,3–3,2 mm) değiştirmiyor; gerilimle artıyor (σ/4'te %6,9, 4σ'da %19,7) ve genlik küçüldükçe büyüyor (0,3 m/s'de %7,7, 0,02 m/s'de %26,5). Neden yüzeyin parçacık alışverişi: dalga geçerken yüzey bir yerde genişler, bir yerde daralır; daralan yerde içeri itilen her parçacık yüzey enerjisini titreşime verir, titreşim söner. Çevrim başına σ·k·ξ ≈ 0,03 J/m², dalganın enerjisi kadar.
  - *Denenip alınmayanlar.* (1) Çekim yalnız yüzeyde, enerjiden türetilmiş (E = K·Σ(1 − c)², c komşu doluluğu): sönüm %21,5, alışveriş duruyor. (2) Gerilme tensörü (CSS, duvarda aynanın görüntüleri ve Breinlinger normali): derin tankta %0,9, sığda %1,5–2,9; ama bu sayılar gerçek sönüm değil: duran su hiç durmuyor, camda 75–110 mm/s ile dolaşıyor (çift çekimde 1–2 mm/s) ve akıntı çalkalanmayı besliyor. Ağırlıksız damla da yuvarlanmadan %20 basık takılıyor: gerilmedeki birkaç yüzdelik gürültü, damlayı yuvarlayan basınç farkından büyük. (3) Düzleştirilmiş normalle eğrilik kuvveti (CSF): sığda %1,1; kaba damla dağılır. (4) İç basıncın çekmesine izin: damla salınmadan, aşırı sönümlü yuvarlanır.
  - *2 mm ve iri parçacıkta çalışan biçim (22 Aralık, deneme kodu).* İki parçadan oluşuyor. (a) Aynı gerilme dört aralıklık çekirdekle, duvarda aynanın görüntüleriyle, normali çevirmeden; örgü katsayısı 2,62. (b) Duvarın açısı, duvara dik ve yalnız uzaklığa bağlı bir potansiyelle: U(d) = −(σ·cosθ/ρ)·2A(d), A çekirdeğin duvar düzlemindeki payı, ∫ρU = −σ·cosθ. Camda duran su duruluyor (0,8 s sonra yüzey 2, içi 10 mm/s ve azalıyor), sığ cam tankta sönüm %4,1 (bugün %19), açısız duvarda %2,3 (gerilimsiz %2,4, gerçek %1,3), derin tankta %0,9–1,0 (gerçek %1,0), frekans %1,5 içinde. Ağırlıksız damla salınıyor: 5 mm'de 96 ms (Rayleigh 92; bugün 71), 12 mm'de 2 mm parçacıkla 362 ms (342).
  - *Duvar açısında denenip alınmayanlar.* Normali duvarda temas açısına çevirmek (Breinlinger) camda 75–110 mm/s'lik dolaşım doğuruyor. Islak duvara −σ·cosθ gerilimi vermek (Young) alüminyum ve PTFE'de sakin, camda 2 mm'de 40–50, 1 mm'de 100 mm/s dolaşıyor: duvar boyunca, uzaklıkla azalan bir kuvvet rotasyonel, hiçbir basınç onu dengeleyemez. Potansiyelin rotasyoneli sıfır.
  - *Neden henüz alınmadı.* 1 mm parçacıkta duvar açısı olmadan da duran suda 40 mm/s'lik kalıcı bir sahte akıntı var (adımı dörde bölmek değiştirmiyor); camda su tabandan kaçıyor. Yani biçim incelmeyle iyileşmiyor.
  - *Alınan biçim (23 Aralık, `sivi-yuzey-2`).* Gerilme tensörü değil, bir enerji: E = (σ·s²/Λ)·Σ(1 − φ), φ parçacığın çevresinin sıvı olan payı, çekirdek dört aralığa uzanan w(r) = 315/(64πH³)·(1 − r²/H²)³, Λ düz yüzeyin bir s²'sindeki toplam eksik (o gün küp örgünün yüzünden 0,466; 25 Aralık'tan beri 0,492, aşağıda `sivi-gerilim`). Eğimi çiftler arasında bir çekim, enerjiden türediği için sahte akıntı yok. Duvar, kendi arkasında kalan çekirdek payının (1 + cosθ)/2'si kadar sıvı sayılır: çekimi dikmesi boyunca ve yalnız uzaklığa bağlı. Önceki çift çekimin sorunu biçimi değil uzanımıydı: iki aralıkta biten çekim dizilişi yay gibi tutuyordu. Basınç yüzeyde de eşitlenir. Render'ın ayrı kılcal kipi (`LiquidBody.Capillary`) kalktı; canlı ve çözülen sıvı aynı yolu kullanır, adım kılcal dalganın sınırının 0,55'idir.
  - *Sonuç.* Derin tank (100 × 50 mm, 2 mm parçacık) kuramın %1'inde, sönüm %1,2 (gerçek %1,0; önce %5); sığ tank (63 × 16 mm) %2,9 (gerçek %1,3; önce %19). Damla 5 mm'de 87 ms (Rayleigh 92; önce 71), 12 mm'de 2 mm parçacıkla 355 ms (342). 3 ve 9 mm'lik kollar camda 2,94 mm (yasa 3,00; önce 3,82), PTFE'de −1,12 (−1,13; önce −0,22), iki yönden aynı yere varıyor. Birikintiler kendi hacimlerindeki damlanın yüksekliğinin %7'si içinde.
  - *Duvarların birleşimi.* Geniş çekimle altıgen ve sekizgen kapta, üç tahtalı duvarda ve karo tabanda su durulmuyordu. Yüzey gerilimi kapalıyken de durulmuyordu, eski biçimde de: hata duvarların sayımındaydı, eski çekimin yay gibi tutuşu onu örtüyordu. Üç nedeni vardı: birbirine 60°'den az dönük duvarların ikincisi hiç sayılmıyordu; komşu tahta, kenarından geçen ve parçacıkla dönen eğik bir düzlemle sayılıyordu; 120°'lik köşede ortak görüntü fazladandı. Şimdi her duvar, düzleminin arkasındaki her şeyin yerine geçer: yakın bir duvarın düzleminden çıkmayan ayrıca sayılmaz, köşenin arkasında süren duvar yüzünün düzlemiyle sayılır, geniş köşede görüntüler açıortay düzlemine kadar uzanır (`LiquidBody.Union.cs`). Denenip bırakılan: arkadaki duvarın payını öndekinden düşmek (kenar düzlemi parçacıkla döndüğü için akıntı doğuruyor).
  - *İnce tabaka (`sivi-ince-tabaka`).* İki ve daha çok katlı tabakanın enerjisi iki yüzeyinkinin 0,975'i ve 0,999'u; tek katınki 0,74'ü, seyreldikçe de düşüyordu. Bu yüzden 1 mm parçacıkla PTFE'ye bırakılan 2,5 mL su 66 mm'ye dağılıyordu. Enerjiye boş çevrenin payına göre bir ek terim geldi (`Thinness`): 0,55 aralık kalınlığa kadar metrekare başına 2σ, tek başına kalan parçacıkta damlanınki (4,84 σs²); parçacık duvarda yatıyorsa duvarın payı düşülür, geriye σ(1 − cosθ) kalır. Düz yüzeyde ve içeride terim sıfırdır; ikinci bir duvarın kapladığı yer eksik sayılmaz, yoksa dolu bir kabın köşesi ince tabaka sanılırdı. Tabanın sürtünmesi de filmin kendi kalınlığıyla: 3ν/h² (`Drags`); bir aralığın dörtte birinden sonra parçacık bir damladır ve değme çizgisinin ağdalı kaybı (de Gennes 1985) aynı büyüklüktedir. 2 mm parçacıkta 0,5 mm'lik film saniyede 13 yavaşlıyor (kuram 12, önce 0,9).
  - *Bedeli.* Her parçacık dört aralık içindeki yaklaşık 270 komşusuna bakar. Yerler hücre sırasıyla bir kez dizilir, sekizer sekizer hesaplanır; 12 500 parçacıkta çekim 8,3 yerine 3,2 ms, adımın bütünü önceki biçime göre işlemci süresinde %20 uzun.
  - *Kalan.* DFSPH'nin Akinci gerilimi ayrı duruyor.
- **Gerilimin ayarı (25 Aralık, `sivi-gerilim`).** Beslenen birikintinin kenarı kuramın 0,64'ü kadar tutuyor görünüyordu. Kenarın gerçekten uyguladığı kuvvet ölçülünce sapmanın bir bölümünün kenardan gelmediği çıktı: hiç tutmayan, duran birikinti de fazla derindi (hacmindeki Young–Laplace damlasına göre PLA'da +%6–7, PTFE'de +%3; aralıktan ve başlangıçtan bağımsız). Ağırlıksız damlanın salınımı da %5 hızlıydı.
  - *Neden.* κ, dinlenme örgüsünün düz yüzü σ tutsun diye seçilmişti: küp örgünün yüzünde Σ k·w = 0,4658. Düzensiz dizilen sıvıda aynı toplam (1/s)·∫ z·w dV = 63/512·H/s = 0,4922; örgünün bütün yönlere ortalaması da 0,4906. Gerilim böylece 1,057 kat fazlaydı.
  - *Duvar.* Duvarın payı ise sürekli sıvıya göreydi, oysa sıvı duvarın yanında gerçekten katman katman durur (ilk katman 0,5–0,6 aralıkta, ikincisi 1,6'da). O katmanların toplamı 0,4792: duvar %2,7 zayıf çekiyordu. Üç malzemede kalan fark (1 + cosθ) ile orantılı çıktı, bunu gösteren oydu.
  - *Sonuç.* PLA +%1–3, akrilik +%2–3, PTFE %0–1 (0,5, 0,75 ve 1 mm aralık). Kuruyan kenar kuramın 0,75'i yerine 0,85'i. Sınama: `ASmallPuddleLiesAsDeepAsItsAngleAndItsTensionSay` (±%5; önceki ayar PLA'da geçemez).
  - *Kalan.* Yayılan kenar sınırdaki tutuşunun %83–88'ini bulur ve ortalamada bunun %85–90'ını uygular: kenar yer yer takılıp yürür. Eğik levhada kayma açısı doğru olduğu için tutuş büyütülmedi. Camdaki 1,2 mm'lik birikinti iki parçacık katında takılıp %20–45 derin kalır; daha ince parçacık ister.
- **Değme çizgisinin tutunması (23 Aralık, `sivi-degme-cizgisi`).** Bir damlanın kenarı dışarı ancak ilerleyen açının üstünde, içeri ancak gerileyen açının altında yürür. Duvarın çekimi tek açıyla çalışıyordu: damla en küçük eğimde kayıyor (3°), PTFE'ye dökülen 8 mL su üç saniyede bir metreye dağılıyordu.
  - *Kuvvet.* Çizginin her metresi, kendine dik yönde σ·(cos θg − cos θi)/2'ye dek direnir; hareket sürerken de o kadar. w enindeki damlada toplamı Furmidge'in σ·w·(cos θg − cos θi)'sidir. Duvarın çekimi iki kosinüsün ortasında kalır.
  - *Çizgi nerede.* Duvara değen tek katta, parçacığın üç aralık yarıçaplı dairesindeki komşularının ağırlık merkezi parçacıktan ne kadar uzakta (b, daire yarıçapıyla; ağırlık (1 − r²/R²)²). Dolu tabanda sıfır, düz kenarda 0,291 ve kenara dik. Parçacığın çizgi payı b·(b − 0,08), içeriye doğru sıraların toplamı bir aralıkta bir olacak biçimde ölçekli. Ayrı bir sınamada kare ve üçgen dizilişte, 0,8–1,3 yoğunlukta ve 0,2 aralık titreşimle 9 aralıklık dairede çizgi boyu kuramın 0,94–1,07 katı, dolu tabanda yalancı çizgi yok. Bir iki parçacıklık damla ayrı sayılır (dairenin doluluğu 0,35'in altında: her yöne tutar); 3 parçacıktan 114'e dek damlada toplam, Furmidge'in 0,97–1,07 katı, tek parçacıkta 0,62'si. Başka bir duvarın dibinde katman o duvardaki görüntüsüyle sürer: dolu kabın köşesi kenar sayılmaz.
  - *Uygulama.* Basınç çözüldükten sonra, parçacığın duvara göre o alt adımdaki yer değiştirmesi sınır içinde bütünüyle geri alınır; sınırı aşarsa sınır kadar. Basınçtan önce hıza uygulanan tutma, basıncın her alt adımdaki itişi kadar sürünüyordu. Tepkisi duvara ve deftere, öteki itişler gibi.
  - *Kenar boyunca.* Gerçek çizgi kendi boyunca bedelsiz kayar. Parçacık sırası da öyle kayınca arkadaki sıra aralarından sızdı: tutulması gereken damla 2–6 mm/s süründü, tabanı ondan hızlı aktı (0,5 mm'lik parçacıkta; 36 parçacıklık damlada yoktu). Dik yöndeki sınırın 0,3'ü kenar boyunca da tutar (elips sınır): sürünme 1,05 mm'den 0,06 mm'ye indi (yarım saniyede), kayma eğimi yerinde kaldı. 0,1 yetmiyor, 0,5 hareket başladıktan sonra damlayı yavaşlatıyor.
  - *Açılar.* Ölçülmüş çiftler: cam 36/12° ve akrilik 71–75/25–58°, naylon 69/42°, PTFE 106–116/90–106°, PET 70–83/49–57°, silikon kauçuk 110/71°, PLA 86/55°. Ötekilerde θg = 0,9·θi − 11,5° (birçok yüzeyin ölçümünden geçen doğru), iki kosinüsün ortası tablodaki açıya oturtulmuş. Yüzeyin pürüzü ve kiri bu değerleri değiştirir; tablo temiz, düzgün yüzey içindir.
  - *Çalkantıya etkisi.* Kabın duvarındaki çizgi de tutar ve salınımı söndürür: 100 mm'lik cam kapta 4,4 mm genlikte çevrimin kaybı 4·f·∮|η|dl, sönüme 1,5 puan ekler. Sınır katmanıyla birlikte %2,5; ölçülen de o.
  - *Sınır.* Tutma duvarın ıslanmış yerini hatırlamaz: suyun çekildiği yerde kalan ince tabaka yoktur, yeniden ilerleyen kenar kuru duvarda ilerler gibi tutulur.
  - *Küçük kap ölçümleri.* 12 × 10 × 6 mm'lik kapta 0,5 mm parçacıkla ölçülen bozukluk (frekans 0,55, sönüm %78) modelin değil adımındı: yerleştirme 1 ms ile, kılcal dalganın iki katıyla yapılıyordu ve su kaynıyordu (`[sivi-ince-adim]`, düzeltildi).

## Birden çok sıvı: karışmayan, karışan ve kabarcık {#sivi-cok-faz}

Yol haritasında: `d4-12` (şemsiye), `sivi-karismaz`, `sivi-karisim`, `sivi-kabarcik`. [Sıvı çözücüsüne](#sivi-cozucu) dayanır.

**Bugün.** Her sıvı yalnız katılara karşı adımlanıyor; iki sıvı birbirini görmüyor, hava kabarcığı yok (`WorldPhysics.Liquids.cs`). Aynı cinsten iki sıvı da görmüyor: musluğun suyu bardaktaki suyun, fırçayla dökülen ikinci su birincinin içinden geçer; soğuk kapaktan damlayan çiy de öyle.

**Ortak çözüm** (`sivi-karismaz`, 23 Aralık). Değebilecek sıvıların parçacıkları tek bir gizli çözücüde birlikte adımlanır; her parçacık kendi sıvısının numarasını taşır. Dünyadaki sıvılar oldukları gibi kalır: adımdan önce yerlerini ve hızlarını verir, adımdan sonra geri alır; kütleleri, sıcaklıkları, ölçümleri ve defterleri ayrıdır. Komşu araması, ayna duvarlar, kaba düzey, dört şeritli döngüler ve tutunma böylece iki kez yazılmaz. İkisini ayrı çözüp yüzeyde itiş değiştirmek denenmeyecek: basınç arayüzden bir turda bir parçacık geçer, duvarın aynası da öteki sıvıyı göstermez.

- *Basınç.* Kısıt sayı yoğunluğuyla (Solenthaler ve Pajarola 2008): c = V·ΣW − 1, V parçacığın hacmi. Bütün parçacıklar aynı aralıkta olduğundan V aynıdır ve bugünkü toplam değişmez. λ basınçtır (p·h²); parçacık onunla kendi yoğunluğunun tersi kadar yürür: Δx = (1/ρ)·ΣV·(Λ + Λ′)·∇W. Çift birbirine eşit ve ters iter. Kaba düzeyin matrisinde her parçacık yine 1/ρ ile tartılır.
- *Gerilim.* Çiftin çekimi bugünkü enerji, katsayısı iki sıvının ayrılma işiyle: W = σ₁ + σ₂ − σ₁₂. Karışan iki sıvıda σ₁₂ = 0. Yağ–su için σ₁₂ ölçülmüş değer (malzeme tablosunda, kaynağıyla). Merceğin açıları ve yayılıp yayılmayacağı buradan kendiliğinden çıkar.
- *Ağdalık.* Çiftin ağdalığı iki sıvınınkinin harmonik ortalaması, itişi eşit ve ters.
- *Duvarlar.* Her sıvı kendi değme açısıyla çekilir ve tutunur. İki sıvının arasındaki çizginin tutunması yok (sınır olarak yazılır).
- *Aralık.* Ortak çözüm tek aralık ister. Kurulurken izdüşümleri 5 cm'den yakın duran sıvılar ortak aralık alır: toplam hacim, toplam parçacık sayısına bölünür, elle verilmiş aralık korunur. Daha uzakta duranlar da kendi aralıkları 1,6 kattan yakınsa alır (bir bardaktan ötekine dökülen). Aralığı ayrı iki sıvının karşılaşması aşağıda (`sivi-iki-boy`).
- *Uyku ve adım.* Birlikte uyur, birlikte uyanır, aynı alt adımla yürürler. Birbirinden uzakken ayrı çözülürler ve sonuç bugünküyle bit bit aynıdır.

Sırası: (1) aynı cinsten iki sıvı, basınç, (2) yoğunluk farkı, (3) gerilim ve ağdalık, (4) dünya: aralık, defterler, uyku, uyarılar, ısı. Hepsi bitti (23 Aralık).

Bitti: ikiye bölünmüş su tek sıvıyla aynı davranır; yağ suyun üstüne çıkar, arayüz düzleşir, iki hacim %1 içinde korunur; tabandaki basınç ρ₁·g·h₁ + ρ₂·g·h₂ (%1); iki tabakanın çalkalanması ω² = g·k·(ρ₁ − ρ₂)/(ρ₁·coth kh₁ + ρ₂·coth kh₂) (hedef %5'ti, 3,3 mm parçacıkla %6,8 yavaş: karışan iki sıvının yüzü iki üç aralık kalınlaşıyor); musluğun suyu bardağın düzeyini yükseltir.

**İki boy parçacık** (`sivi-iki-boy`, 23 Aralık). Ortak çözüm tek aralık istediği için bardak ile havuz ya iki aralığın arasında buluşuyordu (bardakta enine 4 parçacık) ya da birbirinin içinden geçiyordu. Şimdi her biri değene kadar kendi inceliğinde kalır, değen kısım kalabalık olanın boyuna geçer:

- *Kim geçer.* Öteki boydan bir parçacığa 1,1 × (iki aralığın ortalaması) kadar yaklaşan ve arasında duvar olmayan parçacık, çevresinde (büyük aralığın üç katı) öteki boydan daha çok hacim varsa. İki yöne de işler. Hesap sıvı çiftine göre değil boya göredir: çift çift sayılınca suyun üstündeki yağ suyun boyuna geçip kendi eski boyuna geri dönüyordu (3003 parçacık 8466 kez).
- *Ne zaman.* Yüzeyde, içeri girmeden. İki boy birbirini itmediği için yarısı içerideyken geçirilen parçacığı yer bulmak için 8–16 mm yukarı koymak gerekiyordu; birkaç katmanlık sıvıda enerji üçte bir artıyordu.
- *Nereye.* Gelen kütle ve momentum bir parçacık edene kadar bekler (defterde durur). Parçacık o boydaki bütün sıvılardan ve duvarlardan 0,8 aralık açık en yakın yere konur, hızı oradan gelenlerin ortalamasıdır. Artan, 0,1 s yeni gelen olmazsa yavaşça bütün parçacıklara dağıtılır; hemen dağıtılınca havuz bir adımda şişiyordu.
- *Yer açma.* Konan parçacık komşularına sıkışıktır. Adımdan önce aynı kısıt hızsız çözülür, parçacıklar yerlerinde aralanır (%1'in altındaki sıkışma kendi ağırlığınındır, dokunulmaz). Adıma bırakılınca 40 g su havuzun üstünde 0,8 m/s ile dağılıyordu.
- *Kime.* Aynı cinstense değdiği sıvıya, sıcaklığı ısı sığalarıyla ortalanır. Başka cinstense kendi cinsinden, o aralıkta yeni bir sıvıya; o da ötekiyle ortak çözülür.
- *Aralık.* Kurulurken ortak aralık yalnız birbirine değerek çizilenlere, akan musluğa ve ona yetişenlere, bir de aralıkları 1,6 kattan yakın olanlara verilir.
- *Pay denendi, gerekmedi.* Geçmek için öteki boydan 1,5 kat fazla sıvı istemek ne bardağın akışını ne enerjiyi değiştirdi.

Bitti: 4 mm parçacıklı bardak, dibindeki delikten 10 mm'lik havuza boşalırken içinde kalan su havuzsuz akışınkine %1 yakın; havuz gelen hacim kadar yükselir; ılık su havuzu iki ısının ortalamasına getirir; yağ suyun üstünde kalır; kayıttan bit bit sürer. İki ile dört sıvılı 36 rastgele dökmede kütle son basamağa kadar korunuyor, enerji en çok %4 artıyor (10 mm parçacıkla birkaç katmanlık iki düzende %6 ve %8).

**Kumaşın teması çözümün içinde** (`kumas-temas`, 24 Aralık). Bugün kumaş temassız çözülür, sonra yüzeye giren her parçacık tek başına dışarı konur ve bu itiş hızı olur. Çelik levhada 2 mm'lik itiş 20 mm'lik gözü %10 gerer: yüzlerce joule. Serbest düşen sert levhaların dörtte biri yere değince sonsuza gidiyordu; temassız salınan levhanın enerjisi ise hep azalıyor, yani çözücü değil temas yanlış.

- *Kural.* Temas, örtük adımın kendi teriminde bir yaydır: `½·k·girme²`, `k = 100·m/h²`; m, parçacığın taşıdığı kütledir (kendisi ve üstündeki gövdenin payı). Bütün levha birlikte durur. Sürtünme aynı terimde teğet yaydır: tutunurken `k`, kayarken `μN/|kayma|`.
- *Serbest gövde.* Altı bilinmeyeni kumaşla birlikte çözülür, sistemden 6 × 6'lık Schur tümleyeniyle çıkarılır. Gövdenin durduğu yer (zemin, sabit masa) de bu denklemin içindedir. Öngörülen gövde hızı bir sonraki adımın gerçek hızıyla aynı çıkar. Denenip bırakılan: gövdenin ne kadar çekileceğini önceki adımdan tahmin etmek; 60 rastgele kutunun 26'sı duruyordu, bu yolla 60'ı.
- *Boşluk*, gövdeyle parçacığın son hızlarıyla birlikte gidecekleri yerde ölçülür. Gövdenin bu adımdaki yerinde ölçülünce kutu tam değme yüksekliğinde bırakılıyordu.
- *Geçişler.* İlk çözüm bir önceki adımın temaslarıyla başlar; sonuçta yeni giren, çeken ya da kayan varsa oradan yeniden çözülür. Her geçiş adımın enerjisini (eylemsizlik, yaylar, temaslar) düşürdüğü kadar gider. En çok on geçiş, dururken iki.
- *Ne zaman yeter.* Dengesiz kalan kuvvetin alt adımda yapacağı iş, ağırlığın yaptığının binde birinin altına inince. Küçük bir artık hızlı levhada büyük iş yapar: yalnız artığa bakınca 10 cm'lik yükseklik kadar enerji doğuyordu. Bir temasın kayması, ancak bıraktığı kuvvet dengeyi bozacak kadarsa yeni geçiş ister.
- *Doğrudan çözüm.* Eşlenik gradyanlar uzun sürecekse sistem bant çarpanıyla çözülür (çelik levha).
- *Baştan var olan örtüşme* çözüme girmez; `kumas-zemin` kuralıyla yalnız yer değiştirir. Yarıçapın ellide biri içeride bırakılır, yoksa temas her adım kopup yeniden kurulur.
- *Üçgenler* de aynı terimdir: üç parçacığın ortalaması, ağırlık 1/3.
- *Yargıç.* Rastgele levhalar (malzeme, kalınlık, duruş, engel): eskiden 60'ın 14'ü patlıyor, 27'si enerji kazanıyordu; şimdi 3000'in 2999'u iyi, patlayan yok. Masa örtüsündeki rastgele kutular: 60'ın 0'ı duruyordu, şimdi 200'ün 198'i.
- *Bedel* (625 düğüm, 1 ms adım, düşüş / durulduktan sonra): masa örtüsü 2,3 / 1,3 ms (eskiden 1,2 / 0,8), üstünde kutuyla 3,3 / 1,5 (1,3 / 0,9; eskiden kutu örtünün içinden geçiyordu), top üstünde 1,8 / 1,0 (1,2 / 0,9), küçük kutu üstünde 1,3 / 0,33 (1,1 / 0,7), yerde 0,8 / 0,37 (0,7 / 0,4), perde aynı, çelik levha 0,9 / 0,36 (eskiden patlıyordu). Düşerken her adımda altı geçiş gerekiyor; eşikleri gevşetmek geçişi azaltmadı.
- *Kalan.* Birkaç parçacığın üstünde duran küçük kutu 2–5 mm/s titreyebilir (200'de 2). Bir gövdenin içinde başlayan levha hızla çıkabilir (en çok 41 m/s görüldü), ama patlamaz.

**Götürülen su** (`yuzen-titreme`, 24 Aralık). Gövdeyle sıvı sırayla adımlanır, sıvının itişi gövdenin bir önceki hızlanışına cevaptır. Cevabın payı m_a/m'dir (m_a: götürülen su). Bire yaklaşınca itiş her adım işaret değiştirir, birin üstünde büyür. Rastgele yüzen cisimlerle bulundu:

- *Ölçü.* Aynı dünyanın iki koşusundan birinde gövdeye 20 mm/s eklenince ilk adımın itiş farkı m_a'yı verir: 40 mm'lik yarı batık kutuda kütlesinin 0,79'u (kuram 0,92), 30 mm'lik küpte 0,30'u (0,26).
- *Kural.* `LiquidPushes`: kaynaklı parçalar tek gövde sayılır, 6 × 6 kütleyle çözülür, bekletilen itiş gövdenin alacağıdır. Düzeltme parçalara kütleleriyle pay edilir, kaynakların yüküne girmez.
- *Sonuç.* 42 g bardak ve 176 g su: 0,1 s'de patlıyordu, şimdi en çok 4 mm/s. Suyun onda biri yoğunlukta şamandıra: itişin titremesi ağırlığının 2,4 katından 0,1 katına, düşey hız 15'ten 0,9 mm/s'ye. Salınımın ilk dibi 52 yerine 71 ms'de (kuram 70).
- *Kalan.* Suyun kendi kıpırtısı gövdeye geçiyor (0,05–0,15 g). Menteşeyle ağır gövdeye bağlı hafif parça kendi kütlesiyle sayılır; itişi M/m adım gecikir.

**Karışan sıvılar** (`sivi-karisim`; tuzlu su ve tatlı su):

- Tek sıvı, parçacık başına bir derişim (tuzun kütle kesri). Akışla taşınır (parçacıkla birlikte); yayılması SPH Laplasyeniyle (Brookshaw 1985 / Monaghan 2005), gerçek difüzyon katsayısıyla (tuz için ≈ 1,5·10⁻⁹ m²/s).
- Yoğunluk derişimle değişir: ρ = ρ_w·(1 + β·c). Böylece tuzlu su dibe çöker ve katmanlaşır.
- İletkenlik sensörü derişimden okur (deniz suyu ölçümlerine göre); pH sensörü için asit–baz derişimi aynı yoldan.
- Bitti: 1B difüzyon erf çözümüyle %5; kilit değişimi deneyinde (lock exchange) cephe hızı Shin, Dalziel ve Linden (2004) ölçümleriyle %10.

**Kabarcıklar** (`sivi-kabarcik`): havayı ayrı parçacıklarla çözmek (yoğunluk oranı 1/800) bu çözünürlükte kararsız ve pahalı. Bunun yerine kabarcıklar ayrık küreler:

- Her kabarcığın yarıçapı, kütlesi ve sıcaklığı vardır. Kaldırma, sürükleme (Clift, Grace ve Weber 1978 bağıntıları, küresel ve basık rejim), eklenmiş kütle; aynı kuvvetin tersi çevresindeki sıvı parçacıklarına (iki yönlü).
- Birleşme (iki kabarcık örtüşünce hacimleri toplanır), Weber sayısıyla bölünme, serbest yüzeyde patlama.
- Doğuş: pompa emişi yüzeye yakınsa hava alır (emme ağzının üstündeki sıvı derinliği ve debiye göre); çalkalanan sıvıda yüzeyin sıkışıp hava hapsettiği yerlerde (Ihmsen ve diğerleri 2012'nin hapsolmuş hava ölçütü); kaynamada buhar kabarcığı (bugünkü buharlaşmayla birlikte).
- Isı: kabarcık sıvıyla Ranz–Marshall Nusselt bağıntısıyla ısı alışverişi yapar.
- Bitti: 1–5 mm hava kabarcığının suda yükselme hızı Clift bağıntısına ve ölçümlere %15 içinde; gliserinde küçük kabarcık Hadamard–Rybczynski hızına %10.

**Arayüz.** Sıvı kaynağının ve kabın malzeme listesinde yağlar ve tuzlu su; kabarcık için ayrı bir nesne yok. Ölçüm panelinde her sıvının hacmi ve derişim.

## FDM 3B yazıcı {#fdm}

Yol haritasında: `fdm-1` (eriyik ve katmanlar), `fdm-2` (soğuma, çarpılma, basılan parça).

**Ölçek kararı.** Boncuğu SPH parçacıklarıyla çözmek (0,4 mm boncukta parça başına milyonlarca parçacık) olmaz. Yazıcı, gerçekte olduğu gibi üç katmanda modellenir:

- **Nozul ve eriyik akışı:** ısıtıcı blok ve nozul bir ısıl düğüm zinciri (ısıtıcı gücü, termistör, PID'i kullanıcının firmware'i sürer). Eriyiğin viskozitesi sıcaklık ve kayma hızıyla (Carreau, sıcaklığa WLF ya da Arrhenius kaydırması; PLA, PETG, ABS için yayımlanmış değerler). Nozuldaki basınç düşümü debiye göre; ekstruder adım motorunun torku o basıncı yenemezse eksik akış ve adım kaçırma.
- **Boncuk:** nozul hareket ettikçe yığılan boncuk dilimleri. Kesit, debi ve hızdan (genişlik = Q/(v·h)); tablada ya da alttaki katmanda bir yükseklik alanı (voksel). Her dilimin sıcaklığı ve kaynaşma geçmişi.
- **Kaynaşma:** komşu boncuklar arasında bağ, Tg'nin üstünde geçirilen süreyle büyür (reptasyon; Yang ve Pitchumani 2002, Bellehumeur ve diğerleri 2004). Bağ derecesi katman yönündeki dayanımı belirler.

**Soğuma ve çarpılma** (`fdm-2`): her dilim taşınımla (fan hızı, ortam) ve tablaya iletimle soğur. Tg'den oda sıcaklığına inerken ısıl büzülme; katman katman ısıl-elastik FEM (var olan `ElasticModel` ısıl yükü) ve tablaya yapışmanın sınırı (yapışma gerilmesi aşılınca köşe kalkar).

**Basılan parça:** baskı bitince yükseklik alanı bir ağa dönüşür ve dünyada katı bir gövde olur. Malzemesi dik yönde zayıf (bağ derecesine göre ortotropik), dayanım analizi bunu kullanır.

**Dünyada.** Yazıcı şablonu: çerçeve, üç eksen adım motoru ve kayışları, ekstruder motoru, ısıtıcı blok, termistör, ısıtmalı tabla, fan, kart. Kartın firmware'i G-code'u kendisi okur; şablonla birlikte basit bir G-code yorumlayıcı örnek sketch gelir. Basılacak model projedeki bir parça; dilimleme (katmanlar ve yollar) çekirdekte, yazıcının "dosyası" olarak.

**Doğrulama.**

- `fdm-1`: boncuk genişliği Q/(v·h), %2; nozul basıncı Hagen–Poiseuille'ün kayma incelmesiyle düzeltilmiş biçimine %10; ısıtıcı bloğun ısınma eğrisi bir nozul bloğunun ısıl kütlesi ve gücüyle (zaman sabiti %10).
- `fdm-2`: ince uzun ABS ve PLA çubuğun köşe kalkması yayımlanmış ölçümlerle (ör. Armillotta, Bellotti ve Cavallaro 2018); katman yönü çekme dayanımının düzlem içine oranı test verisiyle (PLA için yaklaşık 0,5–0,8).

**Arayüz.** Yazıcı bir şablon ve bir hazır parça; dilimlemenin ayarları (katman, doluluk, hız, sıcaklıklar) yazıcının denetçisinde. Baskı sırasında boncuklar sahnede yükselir; renk sıcaklık ya da bağ derecesi.

## Uyarlanabilir zaman adımı {#adaptif-adim}

Yol haritasında: `adaptif-adim`.

**Bugün.** Sahne sabit alt adımlarla ilerliyor; ince ve hızlı gövdeler için CCD fazladan alt adım ekliyor (`CcdSubsteps`), sert yaylar ve menteşeler kendi saatlerinde (çok oranlı, `MultiRate`).

**Yöntem.** Adım boyu hata tahmininden:

- Her alt adım iki yarım adımla da çözülür (adım ikileme, Richardson); gövdelerin konum ve hızlarındaki fark yerel hatanın tahminidir.
- Hata kullanıcının toleransının üstündeyse adım küçülür ve yeniden çözülür; çok altındaysa sonraki adım büyür (en çok iki katı). Çarpışma ve temas olayları adımı kendiliğinden kısaltır.
- Belirlenimcilik korunur: adım dizisi yalnız durumdan hesaplanır, saat zamanından değil.
- Varsayılan bugünkü sabit adım ("Sabit"); "Uyarlanabilir" ayarı açılınca tolerans girilir. Varsayılan değişmediği için altın izler değişmez.

**Arayüz.** Dünya ayarlarında adım kipi (Sabit / Uyarlanabilir) ve tolerans (kaydırıcı ve yazılabilir değer). Performans katmanında o anki adım boyu.

**Doğrulama.** Sarkacın enerji kayması ve periyot hatası toleransa göre; düşen kürenin çarpma anı; şablonlarda aynı doğrulukta hızlanma ölçülerek yazılır.

**Yapılan.** `PhysicsScene.StepMode`, `Tolerance`; dünyada `WorldSpec.StepMode` ("adaptive") ve `StepTolerance` (m/s). Uygulamanın ve başsız koşucunun dünyası ikisini de `WorldPhysics.Build`'den okur.

- **Adım ikileme yerine sonradan ölçülen tahmin.** Sahnenin tam durumunu (sıcak başlangıçlar, defterler, toprak, uyku) kaydedip geri yüklemek her alt sistemi saracaktı. Onun yerine birinci dereceden yöntemin hatası cismin hareketinden ölçülür: saniyede ½·h·|a| (konum, adım sonundaki hızla yürüdüğü için) ve ¼·h·|ȧ| (hız, ivme alt adımda sabit alındığı için). Adım ikileme bu farkın yarısını görürdü. Hiçbir adım iki kez çözülmez; tolerans aşılınca sonraki adım küçülür.
- **Tahmin adım üzerinden.** Alt adımdan alt adıma ölçülen ȧ, çözücünün dalgalanmasıyla 1/h büyüdü ve servo kolu 20 µs'ye kadar indirdi (2 s'de 100 750 alt adım). Adımın ortalama ivmesiyle dalgalanma ortalanır: 6656 alt adım.
- **Temas ve eklem sabit adımı aşmaz.** Yumuşak adımın sertliği alt adıma bağlıdır (çeyrek alt adım hızı); bunu kesme hatası tahmini görmez. Bu yüzden hızlanma yalnız serbest uçan cisimlerde olur: yerçekimsiz bir kutu 10 ms adımda saniyede 135 alt adım alır. Eklemli şablonlar varsayılan toleransta daha çok alt adım alır, çünkü 0,5 ms'deki hataları 3 mm/s'nin üstündedir.
- **Doğrulama** (`AdaptiveStepTests`): düşüşte hata toleransın izin verdiğinin altında (3, 1 ve 0,3 mm/s); varsayılan kip sabit adımın aynısı (bit bit); çarpmadan sonra alt adım küçülür ve sıçrama sabit adımınkiyle aynıdır (421,8 mm); 30°'lik sarkacın periyodu %0,01 içinde, iki koşu bit bit aynı; sarkaç ve servo kol şablonları sabit adımın 0,16 ve 0,05 mm içinde.

Durum: çekirdek bitti; dünya ayarlarındaki seçim ve performans katmanındaki adım boyu arayüzün işi.

## Topoloji optimizasyonu: parçanın kendi ağında {#topoloji-parca}

Yol haritasında: `topoloji` (kısmen: 2B ve 3B SIMP kıyaslarla yapıldı; [fizik-0.14-ek.md](fizik-0.14-ek.md#topoloji)).

**Kalan iş.** Projenin parçasında, dayanım analizindeki sabitleme ve yüklerle optimizasyon; sonucun parçaya dönüşmesi.

- Ağ: dayanım analizinin dörtyüzlü ağı (yoğunluk eleman başına); SIMP, OC güncellemesi ve yoğunluk süzgeci 3B'deki gibi.
- Kısıtlar: hedef hacim oranı; korunacak yüzler (sabitleme ve yük yüzleri ile kullanıcının seçtikleri katı kalır).
- Sonuç: yoğunluğun 0,5 eş yüzeyi (marching tetrahedra), düzgünleştirilir ve yeni bir parça olarak eklenir; aynı yükle dayanım analizi yeniden çözülür.

**Arayüz.** Dayanım analizinin türlerine "Topoloji": hacim oranı (kaydırıcı ve yazılabilir değer), korunacak yüzler (yüz seçimiyle), Çöz; sonuçta yoğunluk haritası ve "Parça olarak ekle".

**Doğrulama.** 3B konsol kıyası (top3d) parçanın kendi ağında %5; dönüştürülen parçanın hacmi hedef orana %3; sonucun dayanım analizinde gerilmesi tam parçanınkiyle karşılaştırılır.

**Yapılan.** Çekirdek: `PartStudy.Kind = "topology"`, `VolumeFraction`, `KeepFaces`; sonuçta `Density` (düğüm), `ElementDensity`, `Compliance` (yineleme yineleme), `TopologyVolume`, `TopologyPart` (mm, "Parça olarak ekle" için). Yöntem ve ölçümler: [fizik-0.14-ek.md](fizik-0.14-ek.md#topoloji). İki karar:

- Eşik yüzeyi yerine elemanların kendisi. Düğüm ortalamasının yüzeyi bir eleman kalınlığındaki bağları kesti.
- Heaviside izdüşümü eklendi: tasarım 0 ile 1'e iner, parça yoğunlukların dediği kadar taşır (2,46 kat; yoğunluklar 2,27 diyordu).

Durum: çekirdek bitti; dayanım analizinde tür seçimi, hacim oranı, korunan yüzler, yoğunluk haritası ve "Parça olarak ekle" arayüzün işi.

## FSI kalan, pervane dünyada, temasın kalanı, kabloların defteri

Bunlar çekirdekte; tasarımları var olan notlarda. Burada yalnız yöntemleri:

- **`fsi`:** kanadın uç sehiminin kıyasın iki katı çıkması önce çözülür (kıyasın sınır koşulları ve kanadın kök tutulması yeniden okunur; 2B çözücüde ağ yakınsaması). Ardından 3B: var olan 3B akış çözücüsüyle aynı bölümlenmiş bağlama, örtük olmayan alt yineleme ve Aitken gevşetmesiyle.
- **`pervane-kavitasyon`:** dünyadaki su altı pervanesi, hava pervanesinin eğrileri yerine Wageningen B katsayılarını kullanır (ilerleme oranından K_T, K_Q); kavitasyon sayısı Keller ölçütünü aşınca uyarı ve itki düşüşü bildirilir (nicel yasa yok).
- **`fem-temas`, Cattaneo:** düğümden yüzeye yerine yüz integralli (havan) temas. Bağımlı yüzlerin Gauss noktalarında boşluk ve kayma ölçülür, ceza ve sürtünme kuvvetleri şekil fonksiyonlarıyla düğümlere dağıtılır (Puso ve Laursen 2004). Bitti: silindirin yapışma yarı genişliği Cattaneo'ya %10; var olan temas testleri.
- **`enerji-momentum`, kablolar:** kablonun kendi momentum defteri. Önce fişlerin halata verdiği ile gövdelere giden süzülmüş gerilim arasındaki üçüncü yasa farkı ölçülür; kapatmak için fiş kuplajı aynı itişi iki yana yazacak biçimde değişir. Bitti: kablolu şablonlarda yazılmamış momentum binde birin altında.
- **`d5-10`:** şemsiye madde; `fem-temas` bitince biter.

## Duran fiziğin uyuması {#fizik-uyku}

Yol haritasında: `fizik-uyku`.

**Var olan.** Duran gövdeler (sahnenin uykusu, `PhysicsScene.Phys.cs`), durgun su (`LiquidBody.Asleep`) ve duran halatlar (`CableRope.Asleep`) zaten hesaplanmıyor; bir şey dokununca uyanıyorlar.

**Ölçüm.** Dört şablon 3 s boyunca duruşta koşturuldu, `PhysicsTimes` payları okundu. Isının payı Sarkaç, Kaplar ve Kabuk kutuda fizik süresinin %1–5'i. Yüzeyler şablonunda 1,48 s'nin 0,54 s'si. Onun da 0,46 s'si ısı ağının kendisi değil, parçalar arası ışınımın görüş hesabı: her parçanın her yüzünden 6×6 nokta × 32 yön, parça başına yaklaşık 7000 ışın. Bu hesap, parçalar arasında yarım kelvinden büyük fark kaldıkça her yarım saniyede bir yeniden yapılıyordu; hiçbir şey kıpırdamasa da.

**Karar.**

- Görüşler, döküldükleri andaki bütün gövdelerin konumlarıyla birlikte saklanır. Hiçbir gövde 0,1 mm'den çok kaymamış ve 1 mrad'dan çok dönmemişse ve ışıyan parçalar aynıysa yeniden dökülmez. Sıcaklığa bağlı iletkenlik her adımda yine hesaplanır.
- Bir gövde kımıldayınca, bir parça eklenince ya da sıcaklıklar eşitlenip yeniden ayrılınca görüşler hemen yeniden dökülür.
- Dengedeki ısı ağı atlanmıyor: 50 ms'lik adımı duran bir dünyada fizik süresinin yaklaşık %2'si. Atlamak, uyanma koşullarının (güç, temas ısısı, ortam) hatasını göze almaya değmiyor.

**Doğrulama.** `RadiationExchangeTests.PlatesAtRestCastTheirViewsOnceAndAMovedOneAgain`: 100 °C'lik plakanın 10 mm üstündeki plaka 10 s boyunca görüşleri bir kez döker, 4,66 W alır; yana kaydırılınca görüşler ikinci kez dökülür ve geçen ışınım 1 mW'a düşer. Var olan ışınım testleri değişmedi. Yüzeyler şablonunda ısının payı 3 s'de 0,53 s'den 0,22 s'ye indi.

## Sıvının adımı ve iki yüzey arasındaki film {#sivi-adim}

**Ölçüm.** "Kapaklı kapta kaynayan su" dünyası gerçek zamandan yavaştı. Sürenin %90'ı buharın değil, 2550 su parçacığınındı: kaynayan su hiç uyumaz ve 1 ms'de bir çözülüyordu. 1 ms sınırı, basınç yalnız parçacık turlarıyla bulunurken konmuştu (3 ms'de duran sütun %8 sıkışıyordu). Kaba düzeyden beri sütun 1–5 ms'de yoğunluğunu %0,3 içinde tutuyor.

**Uzun adımın üç engeli ve karar.**

- **Sönüm.** Çiftin itişi alt adımın sonundaki uzaklıkla tartılınca çalkalanan su, alt adımın her milisaniyesi için kritik sönümün %0,5'ini daha yitiriyordu. Başındaki uzaklıkla tartılınca sönüm yok, ama durgun su 30–50 mm/s ile titriyor. İtiş, alt adım ne kadar uzun olursa olsun bir milisaniye sonraki uzaklıkla tartılır (`LeanTime`); 1 ms ve altında sonuç bit bit aynıdır.
- **İtme.** Sıvı kendi adımı dolana dek bekletiliyor, itişi de sonraki adımına kadar her fizik adımında veriliyordu. Adım boyu değişince cisme sıvının verdiğinden çoğu ya da azı gidiyordu (1 ms'lik ilk itiş üç kez). Sıvı artık cisimlerin önünden kendi adımı kadar gider (`LiquidBody.Ahead`), itişi o süre boyunca verilir. Defter, adım 1–4 ms arasında değişirken 10⁻¹⁷ N·s'ye kapanır.
- **Önden gitmenin bedeli.** Cisim aralığın ortasında bir şeye çarparsa sıvı bunu göremez. Bu yüzden uzun adım yalnız sakin sıvıda atılır: bir parçacık ya da duvar adım boyunca parçacık aralığının 0,3'ünden çok gidecekse sıvı her fizik adımında çözülür. Sıvının taşıdığı bir şey o süre içinde bir yere değecekse de öyle (`Landing`, [inis-adimi]): itiş adıma eşit yayıldığı için 3 ms'lik adımda bardak, masaya daha değmeden suyunca bastırılıyor ve ağırlığının iki katıyla düşüyordu (26 mm'den 0,71 yerine 0,85 m/s).

**Kalan bedel.** 3 ms'de en çok sıkışan tek parçacık %1,2 yoğun, 1 ms'de %0,3 (3 cm sulu bardak ve servoda asılı bardak); tabanın ortasındaki basınç ρgH'nin %3–6 üstünde. Ortalama yoğunluk, tabana binen yük ve sönüm aynıdır. Yavaş bırakılan artıkla (`_leftOver`) ilgisi yok: kapatılınca da aynı.

**Film.** Bir temasın ıslak olup olmadığı "yakınında sıvı var mı" diye soruluyordu. Bardaktaki yağ, bardağın tabanının içinden masayı ıslatıyor, bardak yağın filmi üstünde masadan 0,1 mm yukarıda asılı kalıyor ve itilince hiç yavaşlamadan kayıyordu. Şimdi bir parçacık iki yüzeye de değecek ve araya başka cisim girmeyecek (`LiquidBody.Gap.cs`). Kutu kabın duvarları ayrı cisim olduğu için araya giren yalnız iki cisimden biri değil, sahnedeki herhangi bir cisim olabilir.

**Doğrulama.** `LiquidSloshTests.SloshingWaterLosesNoMoreInLongerSteps`, `LiquidSpeedTests` (dörtlü yol 3 ms'de de tek tek yolla bit bit aynı), `WaterTakenAlongTests.WhatIsHeldBackIsGivenInFull` (sıvı 1, 3 ve değişen adımda), `WetFrictionTests` (yağlı bardak ve ballı kutu masada durur; suyun içindeki bilyenin altı ıslaktır).

## Sıvının içinde hareket eden cisim {#sivi-govde}

**Ölçüm.** Sıvı, cisimlerin adım boyunca kendi hızlarıyla gideceğini varsayıyordu. 40 ve 28 mm'lik iki bacaktaki iki pistondan küçüğü 3 ms'lik adımda 1,9 m/s'ye fırladı; 10 g'lık bardak içindeki 600 g suyla masada titredi. Neden aynı: hafif cisim, suyun ona verdiği itişle zaten yavaşlayacakken tam hızıyla suya giriyor, itiş bir adım sonra geri geliyor.

**Karar.** Sıvının dört basınç turu, içindeki serbest cisimleri de (`LiquidBody.Movers.cs`, `Mover`) çözer.

- **Tur başına yürüme.** Her turdan sonra cisim, o ana kadarki itişlerle ulaşacağı hıza göre yer değiştirir. Turun itişleri duran duvara karşı bulunduğundan, gidilen yol `m·(m + M)⁻¹` ile küçültülür (`GiveWay`); kaba düzeyin denklemleri altı hareketi kendileri taşır (`PressNodes`, `MoversPress`).
- **Destekler** (`LiquidBody.Supports.cs`). Sahnenin son adımındaki temaslar sürtünmeleriyle, bir iki milimetre uzaktakiler aralıklarıyla sayılır. Destek sayılmazsa bardağın tabanı suyun altından kaçar.
- **Kalan itiş paylaşılır** (`ShareTheRest`). Sahne cisme itişin tamamını verir, turlar ise ona yolun bir bölümünü vermişti. Farkın cisimle suyu arasında paylaşılmadığı hâlde 3 g'lık kutu 0,4 g'lık bir ileri geri kuvvetle sonsuza dek titriyordu. Paylaşımla 0,2–0,33 g'lık gürültü 0,02–0,05 g'a indi (0,3–0,8 yoğunluk, 40 mm kutu, 3,5 ve 5 mm parçacık).
- **Çekiş sayılır.** Yüzey gerilimi ve akmazlık basınçtan sonra uygulanır. Cisme verdikleri, son iki adımın küçüğü (minmod) olarak basınç çözümüne girer; girmediğinde yüzen kutu 0,7 mm derinde duruyordu.

**Doğrulama.** `WaterTakenAlongTests`, `NarrowVesselTests`, `LiquidWithBodiesTests`; 18 rastgele kapta (beş sıvı, 0,4–3 mm cidar) her şey sonunda 0,0000 m/s.

## Bal ne kadar hızlı akar {#agdali-cozum}

**Ölçüm.** İki levha arasında bırakılan balın iniş hızı kuramdan beş kata kadar büyüktü. Akmazlık tek Jacobi geçişiyle alınıyordu: parçacık, komşusunun eski hızına göre yavaşlıyor, komşu aynı momentumu almıyordu. Çift başına alınanla verilen eşit olmayınca momentum yolda yitiyor. Suda pay alt adımda %1'in altındadır, görünmez; balda parçacık komşularının hızının neredeyse tamamını alır.

**Karar.** Bir parçacık alt adımda komşularının hızının %5'inden çoğunu alacaksa (`Thick`) bütün parçacıklar, duvarlar ve hareketli cisimler birlikte çözülür: eşlenik gradyan, her çift iki yönde tek ağırlık (`DragAlong`). İnce sıvı tek geçişte kalır.

**Duvar.** Yarı uzay duvarla birlikte gidiyor sayılınca akış, duvar yarım aralık ötedeymiş gibi kayıyordu (sekiz parçacıkta %25 hızlı). Duvarın gerisi artık akışın aynı doğru üzerindeki uzantısıdır (`WallStill`; Morris ve ark. 1997). Pay yarım aralıktan yakında büyümez: temasa dayanan parçacık yine bir aralık kalınlığındadır. Tek kat ve daha ince film `3ν/h²` ile frenlenir (`Drags`).

**Doğrulama.** `LiquidWithBodiesTests.AThickLiquidSinksBetweenPlatesAsItsViscosityLets` (bal, gliserin, yağ: kuramın 1,06–1,12 katı; ağırlığın tamamı levhalarda), `LiquidFilmTests`.

## Düşen kaptan fırlayan sıvı {#dusen-kap}

**Ölçüm.** Masaya düşen 16 rastgele kabın 14'ünde sıvı, indiği hızın 4,2 katına kadar yukarı fırlıyordu. İki kaynağı vardı. Sıvı, kabı masanın içinden geçmiş sanıyor ve sonraki adımda duvarı bir milimetre geri çekerken bunu duvarın hızı sayıyordu. Turların bıraktığı sıkışma da bir sonraki adımda bir anda boşalıyordu.

**Karar.** Duvar bulunduğu yerden cismin kendi hızıyla gider; sanılan yerle gerçek yer arasındaki fark 20 ms'lik bir üstelle kapatılır (`Foresee`, `CatchUp`). Sabit hızda fark sıfırdır: 0, 0,5, 2 ve 15 m/s ile giden tankta su aynı kıpırtıyla durur. Varmak üzere olunan temaslar da destektir. Sıvının yanından ayrılan cismin yeri unutulur; başka yerden dönerse arada kalan yolu süpürmez.

Alt adımın sonunda kalan sıkışma ölçülür. Son 0,1 saniyedeki alışılmış değerinin (`_usual`, `Mostly`) üstünde kalan kısmı aynı üstelle bırakılır (`_leftOver`), geri kalanı hemen çözülür. Kalanın tamamı yavaş bırakılınca durgun suyun her adımda bıraktığı artık birikti: derin su %0,17 sıkıştı, damla %8 daraldı ve levhadan %20 erken kaydı.

**Doğrulama.** `LiquidWithBodiesTests.ADroppedCupsLiquidIsNotThrownUp`: aynı 16 kapta en çok 0,12 kat; kap da masaya düşüş hızıyla iner. `LiquidMovingVesselTests` (giden tank, derin su), `DropHoldTests`.

## Buharlaşınca kayan numaralar {#numara-kaymasi}

Bir parçacık eksilince kalanlar yeniden numaralanıyor (`Compact`), ama basıncın son değeri, komşuluk biçimi ve kenar bilgisi eski numaralarda kalıyordu: buharlaşan suda parçacıklar birbirinin basıncıyla başlıyordu. Numaraya göre tutulan her dizi artık parçacığıyla taşınır (`Follow`). Yeni bir dizi eklenirse buraya da eklenir.
