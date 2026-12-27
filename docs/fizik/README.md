# Fizik ve matematik

RobotWin Studio'da her özellik ayrı bir "efekt" değil, aynı fiziğin parçasıdır. Devre, mekanik, ısı, hava, gaz ve radyo tek bir zaman adımında birbirine bağlı çözülür: bir motorun çektiği akım pilin gerilimini düşürür, motorun sargısını ısıtır, sargı ısındıkça direnci artar, torku azalır, araba yavaşlar, havanın direnci azalır… Bu bölüm her çözücünün denklemlerini, varsayımlarını ve doğrulamasını anlatır.

## Birbirine bağlı çözücüler

```mermaid
flowchart LR
    FW["Yazılım<br/>(ATmega328P / ESP32)"] -- "pin, PWM, I²C, UART" --> C["Devre<br/>MNA + Newton-Raphson"]
    C -- "pin gerilimleri, ADC" --> FW
    C -- "motor torku, servo komutu" --> M["Mekanik<br/>katı cisim + temas"]
    M -- "mil hızı → zıt EMK, yük torku" --> C
    C -- "I²R, anahtarlama kaybı" --> T["Isı ağı<br/>toplu düğümler"]
    T -- "sargı direnci, pil sıcaklığı" --> C
    M -- "hız, konum" --> A["Hava<br/>sürükleme, kanat, pervane"]
    A -- "kuvvet, moment" --> M
    A -- "taşınım (hava hızı)" --> T
    G["Gaz<br/>basınçlı kap, lüle, yakıt"] -- "itki, kütle" --> M
    G -- "duvar ısısı" --> T
    M -- "konum" --> R["Radyo<br/>yol kaybı, gölgeleme"]
    R -- "paketler, RSSI" --> FW
```

## Bir zaman adımı

Dünya sayfası her karede simülasyonu küçük dilimlerle ilerletir. Bir dilimin içinde sıra şöyledir:

```mermaid
sequenceDiagram
    participant Y as Yazılım
    participant R as Radyo
    participant D as Devre
    participant M as Mekanik (1 ms)
    participant I as Isı
    Y->>D: pin durumları, PWM görev oranları
    R->>Y: gelen paketler, kumanda raporları
    D->>D: Newton-Raphson, uyarlanır adım (≤ 1 ms)
    D->>M: motor ve servo komutları
    M->>M: hava, gaz, kanat kuvvetleri + katı cisim adımı
    M->>D: mil hızları, yük torkları
    M->>I: hava hızları
    D->>I: güç kayıpları
    I->>D: sargı ve pil sıcaklıkları
```

## Çözücüler

| Alan | Yöntem | Adım | Sayfa |
| --- | --- | --- | --- |
| Devre | Modifiye düğüm analizi (MNA), Newton-Raphson, trapez / geri Euler, yerel kesme hatasıyla uyarlanır adım | 1 µs – 1 ms | [Devre çözücü](01-devre.md) |
| Mekanik | Yarı örtük (simplektik) Euler, dönmenin enerjisini koruyan örtük jiroskopik terim, yumuşak ardışık itme (sequential impulse) ile temas ve eklemler | 1 ms, alt adımlı | [Katı cisim ve temas](02-mekanik.md) |
| Isı | Toplu ısıl ağ: her parça bir ya da birkaç düğüm, iletim + taşınım + ışınım | 50 ms | [Isı](03-isi.md) |
| Hava | Yön bağımlı sürükleme (ön yüz, taban, sürtünme; birleşik parçalar birbirini örter), şerit teorisi + kaldırma çizgisi, pervane C_T/C_P | 1 ms | [Aerodinamik](04-aerodinamik.md) |
| Gaz | İdeal gaz, izentropik lüle akışı, Bernoulli su jeti, basınca bağlı katı yakıt yanması | 1 ms, iç alt adımlı | [Gaz ve roketler](05-gaz-ve-roket.md) |
| Radyo | Serbest uzay + log-mesafe yol kaybı, engel kaybı, log-normal gölgeleme, FSK bit hatası | paket başına | [Radyo](06-radyo.md) |
| Sıvılar | Konum tabanlı akışkan (PBF), yoğunluk haritalı duvarlar, gerçek viskozite ve yüzey gerilimi, iki yönlü etkileşim | alt adım (CFL), canlıda en çok 3 ms | [Sıvılar](07-sivilar.md) |
| Esnek gövdeler | Açısal yaylarla (EI/ℓ, GJ/ℓ) bağlı rijit parça zinciri; plaka kafesi (D ve Poisson köşegenleri); Brazier ovalleşmesi ve yerel burkulma, ısıl genleşme ve gerilme, Euler burkulması, bimetal, eğri gövdeler | katı cismin alt adımı (ω·h ≤ 1,5–6) | [Esnek gövdeler](08-esnek-govdeler.md) |
| Buhar | Görünür buharı taşıyan hava hücre hücre çözülür (sıkıştırılamayan akış, kaldırma kuvveti, k–ε girdapları), zayıf buhar parsellerle; aşırı doymuşlukta sis, çiy noktasının altında yoğuşma, Tate damlaları | 50 ms (ısı adımı) | [Sıvılar](07-sivilar.md#buhar-sis-ve-yoğuşma) |

## Enerji defteri

Çözücüler sırayla adım atar ve aralarındaki her bağ kendi kodundadır: direncin gücü gövdesinin ısısına, temasın sürtünmesi iki yüzeye, motorun mili gövdelere. Defter (`WorldPhysics.Energy`, `EnergyBalance()` ile okunur) hepsini birlikte denetler: her bağ her adımda bir hesaptan ötekine taşıdığı enerjiyi kendi adıyla yazar, her hesap elinde ne tuttuğunu söyler.

| Hesap | Tuttuğu |
| --- | --- |
| Elektrik | kondansatörlerin, bobinlerin ve dönen motor rotorlarının tuttuğu: ½CV², ½LI², ½Jω² |
| Mekanik | gövdelerin hareketi ve yüksekliği: ½mv² + ½ωᵀIω + m·g·z |
| Isıl | parçaların ve sıvıların odanın üstündeki ısısı: Σ C·(T − T_oda) |
| Kimyasal | hücrelerin yükü × eğrisi boyunca açık devre gerilimi |
| Buhar | buharlaşan ve kaynayanla giden ısı |
| Akışkan | gaz, yakıt ve sıvılar: bir kabın basıncı ve yanması, hidrolik ya da pnömatik silindir, sıvıların itişi |
| Esneklik | gerilen ya da bükülen: kablolar, esnek gövdeler, eklem yayları |
| Oda | dünyanın dışı: hava, zemin, şebeke ya da tezgâh beslemesi, bir betiğin itişi |

Son dördü burada depo tutmaz (kendi modelleri tutar). İlk dördünden birinin açığı Δdepo − (giren − çıkan) farkıdır: bir bağın yazmadığı ya da iki kez yazdığı enerji. Yazılan yerler:

| Yer | Nereden → nereye |
| --- | --- |
| hücreler (yük × doluluklarının gerilimi), beslemeler (V·I) | Kimyasal → Elektrik, Oda → Elektrik |
| yanan hücrede kalan enerji; tepkimelerinin gövdesinde bıraktığı ısı | Kimyasal → Oda; Oda → Isıl |
| parçaların kaybı, hücrenin iç direnci ve saklayamadığı yük, motorun bakır, sürtünme ve dişli kaybı, Peltier'in girişi | Elektrik → Isıl |
| kabloların bakırı ve fiş temasları; fanın kanatlarından havaya | Elektrik → Oda |
| motorun, servonun ve step motorun mili | Elektrik → Mekanik |
| öteki eklemlerin sürücüleri, uç durakları, çözücünün katı eklemleri tutuşu | Oda ↔ Mekanik |
| eklem yayları, esnek gövdeler, çeken kablolar | Esneklik ↔ Mekanik |
| havanın sürüklemesi ve kaldırması, kanatlar, pervaneler, paraşütler; odanın rüzgârı, kaldırma kuvveti ve dönme sürüklemesi; yürüyen bant; betikler ve sabit kuvvetler | Oda ↔ Mekanik |
| gaz itkisi ve giden yakıt, silindirler, sıvıların itişi | Akışkan ↔ Mekanik |
| eklem ve yatak sürtünmesi; temasların sürtünmesi, yuvarlanma direnci ve çarpmaları (zeminin payı odaya) | Mekanik → Isıl (→ Oda) |
| sıcak gaz, jetler, çiy | Oda → Isıl |
| odanın havasına giden ısı | Isıl → Oda |
| buharlaşma ve kaynama, buharın kendi sıcaklığıyla c·(T − T_oda); yoğuşma ve damlalarının havuza katılması | Isıl → Buhar; Buhar → Isıl |

İş nasıl ölçülür: bir kuvvetin işi kuvvet × gövdesinin alt adımda gittiği yol, bir torkunki × döndüğü açı; ikisi de alt adımdaki hızından ve dönüşünden (v·h, ω·h), eklemlerin satırlarının ve kinetik enerjisinin saydığı gibi. Bir eklemin sürücüsü ve sürtünmesi: alt adımdaki itkileri × eklemin hareketi; Gauss–Seidel çözümünde satırların itkileri birbirine karşı iter, geçiş geçiş toplamları eklemin yaptığı değildir. Çarpılan rijit bir tutuş ya da uç durak, alt adımın başında ya da sonunda 0,1 m/s'den hızlı ayrılıyorsa (eklemi onu bir başkasına tutarken yerden seken bir parça): itkisi × önceki ve sonraki hızının ortalaması, −½·P·(v₀ + v₁), bir temasın çarpması gibi, çünkü ikisini ölçülecek bir yol olmadan bir anda durdurur. Bir gövdeyi doğrudan değiştiren bir aşama (fırlatmanın verdiği hız, roketin giden kütlesi, eklenen gövde) gövdelerin enerjisindeki değişimi kendi adıyla yazar. Bir temasın ısısı, itkilerinin çözümün başındaki ve sonundaki hareketin ortalaması üzerinden işidir, satırları üzerinden −½·P·(v₀ + v₁): çözüm itkileri nasıl paylaştırırsa paylaştırsın, itkilerinin hareketten aldığı enerjinin tam kendisi. Bir çarpmada bu sürtünme için de geçerlidir (eğik bir kenar duran hâlde çarpar, kayarak ayrılır); kalan bir temas, kayan ya da duran, ayrıldığı kaymadan hesaplanır, böylece duran bir gövdeye adımın yerçekimi ısı üretmez; çarpma eşiğinin altında, alt adımın kuvvetlerinden önceki yaklaşmanın durdurulanı da ısıdır (dönen tırtıklı bir tekerleğin makaraları zemine vurur).

Ölçülen (EnergyLedgerTests):

- betonda 3 m/s ile kayıp duran 1 kg çelik kutu: gövdelerden 4,484 J çıkıyor, açık 0,016 J;
- 20 s soğuyan 120 °C çelik blok: odaya 118,70 J, açık yok;
- bir dakika 10 Ω direnç besleyen dört AA pil: devreye 212,50 J; dirence 185,33 J, pillerin kendi direncine 24,84 J, kablolara 2,33 J; açık 0,008 J (%0,004);
- 20° yatık bırakılan PET silindir 16 ve 25 m/s'de: 144 ve 295 J hareket gidiyor, ikisinde de açık 0,04 J (9,1 ve 7,9 J idi);
- bütün örnek dünyalar 10 s: her hesabın açığı taşınan enerjinin %1'inden az (sakin bir dünyada 10 mJ); en çoğu, su roketinin burnunun üstüne inişi, %0,05 (%1,05 idi);
- yalnız devrenin hesabı, hücrelerin ve beslemelerin verdiğine göre: her örnek dünyada %0,1'in altında eksik (motorlu dünyalarda %4'e varıyordu: rotorların hareketi hiçbir hesapta değildi, birçok parça da ısısını hiç söylemiyordu). Her katalog parçasının ısı diye söylediği, rastgele devrelerde uçlarındaki V·I ile karşılaştırılır (ToldPowerTests).

Defterin bulduğu, artık düzeltilmiş olanlar: bir beslemenin gücü kendi parçasında ısı sayılıyordu (kartın USB beslemesi kartı kartın çektiği her şeyle ısıtıyordu, bir Arduino'da 0,28 W; tezgâh beslemesi verdiği her şeyle); ESP32'nin kendi 0,26 W'ı ve WS2812'nin çektiği hiçbir şeyi ısıtmıyordu; step sürücüsü sargıya beslemeden çektiğinden fazlasını veriyordu, anahtarlarının R_on·i²'si (0,7 A'de tutarken 0,55 W) yoktan geliyordu, onun ve motorunun kayıpları hiçbir şeyi ısıtmıyordu; doğrusal regülatör boştaki akımını V_in·I_q diye bildiriyor, devre V_in²·I_q/12 V çekiyordu; tutan bir servo çektiğinin %85'ini ısıya, kalanını hiçbir şeye çeviriyordu; yatağın ısısı sürtünmesi × ısı adımının sonundaki hızdı, artık eklemin bütün sürtünmesi, çözücünün adım boyunca aldığı kadar; yuvarlanma direnci ve dönme sürtünmesi hareketi alıp hiçbir şeyi ısıtmıyordu; sıvının başlangıçtaki ısısı ilk ısı adımına kadar kaçıyordu, ondan ayrılan buhar sıcaklığını yazılmadan götürüyordu, bir yoğuşma damlası havuzuna kendi sıcaklığıyla değil havuzunkiyle katılıyordu (60 °C kapaktan 90 °C suya düşen 75 mg damla: 9 J); eğik bir çarpmanın sürtünmesi, kenarın geçtiği kaymanın üzerinden değil ayrıldığı kaymadan hesaplanıyordu (16 m/s'de 20° yatık PET silindir yitirdiği hareketten 9,1 J fazla ısı yazıyordu); takla atan bir gövdenin örtük jiroskopik adımı enerjisini eritiyor, bunu hiçbir şey almıyordu (70 rad/s ile takla atan PET silindir 6,5 W kaybediyordu); rijit bir eklemle başka bir gövdeye bağlı bir gövde yerden tek başına sekiyor, eklem ikisini bir adım sonra birbirine karşı durduruyordu: hiçbir kuvvetin bir şeyi yerinden oynatmadığı esnek olmayan bir çarpışma, küresel bir eklemin noktası da hiç ölçülmüyordu (su roketinin şişesindeki burun konisi: 19,1 J'lük inişinin 8,2 J'ü); gövdenin yönelimden okunan dönüşü büyüdükçe ω·h'nin gerisinde kalıyordu, 2650 rad/s'de pervanenin sürükleme torkunun işi motorun sürüşüne göre %16 eksik okunuyordu (pervane standı %1,8 açık); tırtıklı tekerleğin eşik altındaki küçük çarpmaları hareketi alıp hiçbir şeyi ısıtmıyordu (mekanum araba %1,4 açık); HC-SR04'ün 75 mW'ı hiçbir şeyi ısıtmıyordu.

Defter bir denetimdir: yazmak çözücülerin yaptığı hiçbir şeyi değiştirmez.

### Momentum defteri

Enerjinin yanında gövdelerin momentumu da deftere yazılır (`WorldPhysics.MomentumBalance()`). Her kaynağın doğrusal itmesi ve dünyanın orijinine göre açısal itmesi, hareketli gövdelerin tuttuğu (Σ m·v, Σ x × m·v + I·ω) ve hiçbir kaynağın yazmadığı fark.

| Kaynak | Nedir |
| --- | --- |
| Yerçekimi | her alt adımda m·g |
| Zemin | hareketli bir gövdeyle hareket edemeyen arasındaki her çözücü itmesi: zemin, sabit ya da kinematik parça, dünyaya eklem, duran parça |
| Hava | gövdelere sürükleme ve kaldırma |
| Tekerlekler | lastik modelinin kuvvetleri |
| Pervaneler | itki ve düzlem içi sürükleme |
| Dışarıdan | sahnenin dışından gelen kuvvetler: sıvılar, kablolar, gaz, alanlar, mıknatıslar, betikler |
| Sönüm | gövdenin sürüklemesi |

İki hareketli gövde arasındaki itmeler eşit ve zıttır, toplamı değiştirmez. Yazılmamış fark Δ(tuttukları) − Σ kaynaklardır. Çarpışan serbest gövdeler doğrusal momentumlarını tam korur. Zemine düşen kutu yerçekiminden aldığını zeminden geri alır. Sarkaç şablonu ve tekerleğindeki motor yazılmamış bir şey bırakmaz. Dışarıdan satırı yerlerine bölünür (`OutsideSites`: sıvının itişi, kabloların çekişi, gaz, alanlar, mıknatıslar, sabit kuvvet); her biri, enerji defterinin işini yazdığı aynı itişin itmesidir. Çiftlerin öbür yanı da kendi defterini tutar: her sıvı (duvarlarına karşı momentumu ve kütlesi; `Media`), her gaz kabı (lüleden çıkan kütle; `Vessels`) ve her kablonun teli (`Cables`). Telin defterinde yerçekimi, kendi sönümü, hava, zemin, değdiği parçalar ve iki fişin ona verdiği itiş ayrı satırlardadır. Her fişte tel ile parça eşit ve zıt itiş alır: asılı bir telin ağırlığı fişlerin parçalarına biner. İki fişi de aynı gövdede (kaynaklı ya da eklemli bir çerçevede) duran tel o gövdeye bütün olarak verir: ağırlığını ve onu dışarıdan iteni, kütle merkezinde. Kendi eylemsizliği ve pervane disklerinin dışarıda tutmasının itişi (orada katı bir şey yok: tel itilir, hiçbir şey itilmez) telde kalır (`Kept` satırı). Çerçeveye verilince dışarıda tutmanın itişi, kumandasız mini dronu tellerinin ağırlığının dört katı hızla yuvarlıyordu.

## Belirlenimcilik

Aynı dünya ve aynı girişler bit düzeyinde aynı sonucu verir: rastgele görünen her şey (gölgeleme, tolerans çekilişleri) dünyaya ve tohum değerine bağlı sabit bir fonksiyondur. Bu sayede bir kayıt yeniden oynatılabilir, testler kesin sonuç verir ve render penceresi canlı simülasyonu aynen yeniden hesaplayabilir. Birden çok çekirdeğe dağılan hesaplar (adalar, temas arama, kablolar, sıvı) da bunu bozmaz: hepsini kullanan bir sahne yüz kez koşulduğunda her koşunun bütün durumu bit bit aynıdır.

## Başsız ve masaüstü

Başsız sürüm (`RobotWin.Headless`, Python paketi) ve masaüstü uygulama aynı fizik motorunu kullanır. Fark, dünyanın motora nasıl verildiğindedir:

- **Gövde biçimleri:** uygulama her parçanın gövdesini kendi 3B modelinden kurar: ince bacakları ve uçları dışında, modelin dışbükey zarfı. Başsız sürüm aynı zarfları aynı modellerden alır (`ModelBody`); bir tasarımın kartını ikisi de çevre çizgisinden ve üstündekilerden kurar (`BoardBody`). İki yolla koşulan 33 hazır dünyanın 31'i bir saniye sonra birbirinden en çok 0,02 mm ayrıdır; kalan ikisinden biri 0,05 mm, öteki suda sürüklenen bir robottur ve kendi yolu da 0,1 µm yukarıdan başlayınca o kadar değişir. `--bake-geometry` ile üretilen dosya uygulamanın gövdelerini son basamağına kadar verir; `sim.status`'un `geometry` alanı hangisinin kullanıldığını söyler.
- **Kablolar:** bir kablo fişlerinin yerinden ip olarak simüle edilir (sarkma, çekme, takılma); bu yerler uygulamanın modellerinden gelir. Geometri dosyası yokken başsız kablo akımını taşır, fiziği yoktur; koşu çekirdeğin pin yerlerini isterse (`cable_ropes`, `PinPlaces`) iptir: tasarım kartının başlıkları ve konnektörleri uygulamanın kart modelindeki yerlerinde (o da aynı yerden alıyor), bir parçanın pinleri modelindeki yerinde (`ModelBody`), çekirdeğin o parça için kurduğu gövdenin üstünde. Kaçının ip olduğunu `cable_physics` söyler.
- **ESP32:** çizim derlenemeyen bir makinede başsız sürüm ESP32 kartlarını boşta bırakır.
- **Eklem komutları ve sanal algılayıcılar** API'nin idealleştirilmiş eklentileridir; pin ve sürücü komutları gerçek devreden geçer.

Bunların tam listesi [API belgesindeki](../gelistirici/API.md#uygulamayla-tam-olarak-aynı-olmayanlar) aslına uygunluk notlarındadır. Aynı geometriyle aynı dünya iki tarafta da aynı sonucu verir.

## Doğrulama

Her model, kendi testinde ders kitabı çözümüyle ya da yayımlanmış ölçümle karşılaştırılır. Örnekler:

| Model | Karşılaştırma | Sonuç |
| --- | --- | --- |
| Hava tankı boşalması | Adyabatik ve izotermal kapalı çözümler | Simülasyon ikisinin arasında, ilk 0,5 s'de adyabatiğe %1 yakın |
| KNSB motor | Kararlı yanma basıncı $`p = (K_n \rho a c^*)^{1/(1-n)}`$ | 2,36 MPa (teori 2,26 MPa), Isp 130 s |
| Su roketi (2 L, 0,6 L, 4 bar) | Yayımlanmış uçuşlar ve simülatörler (30–50 m) | 38,8 m |
| Küre sürüklemesi | $`C_D = 0{,}47`$ (alt kritik Re) | Her yönde 0,486 (sürtünme dahil) |
| Silindir yuvarlanması | Gerçek silindir ile model gövdesi | Model gövdesi gerçek silindirin %63'ü kadar yuvarlanır, kutu %5 |
| Kumandalı araba | Düz sürüş, tek aks | 1,86 m'de 4 mm sapma, 0,93 m/s |
