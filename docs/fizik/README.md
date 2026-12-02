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
| Mekanik | Yarı örtük (simplektik) Euler, örtük jiroskopik terim, yumuşak ardışık itme (sequential impulse) ile temas ve eklemler | 1 ms, alt adımlı | [Katı cisim ve temas](02-mekanik.md) |
| Isı | Toplu ısıl ağ: her parça bir ya da birkaç düğüm, iletim + taşınım + ışınım | 50 ms | [Isı](03-isi.md) |
| Hava | Yön bağımlı sürükleme (ön yüz, taban, sürtünme; birleşik parçalar birbirini örter), şerit teorisi + kaldırma çizgisi, pervane C_T/C_P | 1 ms | [Aerodinamik](04-aerodinamik.md) |
| Gaz | İdeal gaz, izentropik lüle akışı, Bernoulli su jeti, basınca bağlı katı yakıt yanması | 1 ms, iç alt adımlı | [Gaz ve roketler](05-gaz-ve-roket.md) |
| Radyo | Serbest uzay + log-mesafe yol kaybı, engel kaybı, log-normal gölgeleme, FSK bit hatası | paket başına | [Radyo](06-radyo.md) |
| Sıvılar | Konum tabanlı akışkan (PBF), yoğunluk haritalı duvarlar, gerçek viskozite ve yüzey gerilimi, iki yönlü etkileşim | alt adım (CFL), canlıda en çok 3 ms | [Sıvılar](07-sivilar.md) |
| Esnek gövdeler | Açısal yaylarla (EI/ℓ, GJ/ℓ) bağlı rijit parça zinciri; plaka kafesi (D ve Poisson köşegenleri); Brazier ovalleşmesi ve yerel burkulma, ısıl genleşme ve gerilme, Euler burkulması, bimetal, eğri gövdeler | katı cismin alt adımı (ω·h ≤ 1,5–6) | [Esnek gövdeler](08-esnek-govdeler.md) |
| Buhar | Sıvının buharı parsellerle: kaldırma kuvveti, ısıl sürüklenme ve karışma, aşırı doymuşlukta sis, çiy noktasının altında yoğuşma, Tate damlaları | 50 ms (ısı adımı) | [Sıvılar](07-sivilar.md#buhar-sis-ve-yoğuşma) |

## Enerji defteri

Çözücüler sırayla adım atar ve aralarındaki her bağ kendi kodundadır: direncin gücü gövdesinin ısısına, temasın sürtünmesi iki yüzeye, pilin yükü devreye. Defter (`WorldPhysics.Energy`, `EnergyBalance()` ile okunur) hepsini birlikte denetler: her bağ her adımda bir hesaptan ötekine taşıdığı enerjiyi kendi adıyla yazar, her hesap elinde ne tuttuğunu söyler.

| Hesap | Tuttuğu |
| --- | --- |
| Elektrik | hiçbir şey: gelen geçer (kondansatörün ve bobinin milijoule'leri dışında) |
| Mekanik | gövdelerin hareketi ve yüksekliği: ½mv² + ½ωᵀIω + m·g·z |
| Isıl | parçaların ve sıvıların odanın üstündeki ısısı: Σ C·(T − T_oda) |
| Kimyasal | hücrelerin yükü × eğrisi boyunca açık devre gerilimi |
| Buhar | buharlaşan ve kaynayanla giden gizli ısı |
| Oda | dünyanın dışı: hava, zemin, şebeke ya da tezgâh beslemesi |

Bir hesabın açığı Δdepo − (giren − çıkan) farkıdır: bir bağın yazmadığı ya da iki kez yazdığı enerji. Şimdiye kadar yazılanlar:

| Yer | Nereden → nereye |
| --- | --- |
| hücreler (OCV·I), beslemeler (V·I) | Kimyasal → Elektrik, Oda → Elektrik |
| parçaların kaybı, hücrenin iç direnci, motorun bakır, sürtünme ve dişli kaybı, Peltier'in girişi | Elektrik → Isıl |
| kabloların bakırı ve fiş temasları | Elektrik → Oda |
| yatak sürtünmesi; temasların sürtünmesi ve çarpmaları (zeminin payı odaya) | Mekanik → Isıl (→ Oda) |
| sıcak gaz, jetler, çiy | Oda → Isıl |
| odanın havasına giden ısı | Isıl → Oda |
| buharlaşma ve kaynama; yoğuşma | Isıl → Buhar; Buhar → Isıl |

Henüz yazılmayanlar: motor milinin gövdelere verdiği, havanın gövdelere uyguladığı kuvvetler ve gaz, hidrolik, pnömatik depolar; yazılana kadar devrenin ve gövdelerin açığı olarak görünürler. Ölçülen (EnergyLedgerTests):

- betonda 3 m/s ile kayıp duran 1 kg çelik kutu: gövdelerden 4,484 J çıkıyor, açık 0,016 J;
- 20 s soğuyan 120 °C çelik blok: odaya 118,70 J, açık yok;
- bir dakika 10 Ω direnç besleyen dört AA pil: devreye 212,50 J; dirence 185,33 J, pillerin kendi direncine 24,84 J, kablolara 2,33 J; açık 0,008 J (%0,004). Hücrelerin deposu yazdıklarından 0,18 J (%0,09) ayrı: açık devre eğrileri 50 noktada integre ediliyor.

Defter bir denetimdir: yazmak çözücülerin yaptığı hiçbir şeyi değiştirmez.

## Belirlenimcilik

Aynı dünya ve aynı girişler bit düzeyinde aynı sonucu verir: rastgele görünen her şey (gölgeleme, tolerans çekilişleri) dünyaya ve tohum değerine bağlı sabit bir fonksiyondur. Bu sayede bir kayıt yeniden oynatılabilir, testler kesin sonuç verir ve render penceresi canlı simülasyonu aynen yeniden hesaplayabilir. Birden çok çekirdeğe dağılan hesaplar (adalar, temas arama, kablolar, sıvı) da bunu bozmaz: hepsini kullanan bir sahne yüz kez koşulduğunda her koşunun bütün durumu bit bit aynıdır.

## Başsız ve masaüstü

Başsız sürüm (`RobotWin.Headless`, Python paketi) ve masaüstü uygulama aynı fizik motorunu kullanır. Fark, dünyanın motora nasıl verildiğindedir:

- **Gövde biçimleri:** uygulama her parçanın gövdesini kendi 3B modelinden kurar. Başsız sürüm, uygulamanın ürettiği bir geometri dosyası yoksa birkaç parça dışındaki gövdeleri katalog ölçülerinde kutu sayar: temas noktaları, eylemsizlik ve sürükleme buna göre değişir. `--bake-geometry` ile üretilen dosya uygulamanın gövdelerini verir; `sim.status`'un `geometry` alanı hangisinin kullanıldığını söyler.
- **Kablolar:** bir kablo ancak fişlerinin yeri biliniyorsa ip olarak simüle edilir (sarkma, çekme, takılma); bu yerler uygulamanın modellerinden gelir. Yoksa kablo akımını taşır, fiziği yoktur (`cable_physics`).
- **ESP32:** çizim derlenemeyen bir makinede başsız sürüm ESP32 kartlarını boşta bırakır.
- **Eklem komutları ve sanal algılayıcılar** API'nin idealleştirilmiş eklentileridir; pin ve sürücü komutları gerçek devreden geçer.

Bunların tam listesi [API belgesindeki](../API.md#fidelity-notes-what-is-not-identical-to-the-app) aslına uygunluk notlarındadır. Aynı geometriyle aynı dünya iki tarafta da aynı sonucu verir.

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
