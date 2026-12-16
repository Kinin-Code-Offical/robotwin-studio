# 0.14 fizik tasarımları (Test ve API oturumu)

Fizik oturumunun 0.14 maddelerinden Test ve API oturumuna geçenler (6 Aralık). Usul [fizik-0.14.md](fizik-0.14.md) belgesindekiyle aynı: her madde kısa bir başlıkla yazılır ve koda geçer. Başlıktaki kimlik yol haritasındaki kimliktir. Her başlık modeli, denklemleri, doğrulandığı referansı, testleri ve enerji defterine etkisini söyler.

## MOSFET ve sürücü anahtarlama kayıpları {#anahtarlama-kaybi}

Durum: yapıldı (6 Aralık).

**Önce.** Ayrıntılı MOSFET (`Mosfet`, geçici çözümde kapı kapasiteleriyle) anahtarlamanın kaybını kendiliğinden çözüyordu, ama ölçen yoktu, çıkış kapasitesi (C_oss) yoktu. Ortalama PWM katında (`AveragedPwmDriver`: TB6612, L298N, DRV8833, ESC, uçuş kontrolcüsü) anahtarlama kaybı `0,02·|I|` W'lık uydurma bir terimdi: frekansı, gerilimi, anahtarlama süresini bilmiyordu, kaynaktan da çekilmiyordu (ısıtıyordu ama enerji defterine girmiyordu).

**Model.**

- Ortalama kat: her PWM periyodunda anahtar iki kez tüm beslemeyi yük akımını taşıyarak geçer. Endüktif yükte, serbest dolaşım diyodu çıkışı kenetlerken kaybedilen enerji ½·V·I·(t_r + t_f) olur (sert anahtarlama tahmini). Kayıp P_sw = ½·V·I·(t_r + t_f)·f'dir. Akım iletim payına bölünür, ısı kaybındaki gibi.
- Kayıp kaynaktan çekilir: ½·I·(t_r + t_f)·f akımı girişten toprağa akar. Bu akım gerilimden bağımsızdır, bir önceki adımın akımıyla yazılır. Isıl duruma iletim kaybıyla birlikte girer.
- Verim η = P_çıkış / P_giriş'tir. P_giriş = V·(d·I + çekilen).
- Frekansın kaynağı, sırayla:
  1. Girişi süren mikrodenetleyici pininin PWM'i (`DigitalPin.PwmFrequency`; pin ortalamayla sürülse de).
  2. Girişte görülen kenarların periyodu (sinyal üreteci). Kenar iki periyot gelmezse unutulur.
  3. Katın kendi frekansı: BLHeli_S ESC 24 kHz, Betaflight'ın fırçalı motorları 16 kHz, API'den komutla sürülen kat.
- Tam açık ya da kapalıyken anahtarlama yoktur.
- Anahtarlama süreleri veri sayfalarından:

  | Sürücü | t_r + t_f | Kaynak |
  |---|---|---|
  | DRV8833 | 180 + 160 ns | 5 V, 16 Ω |
  | TB6612FNG | 24 + 41 ns | |
  | L298 | 0,7 µs yükselme + 0,2 µs düşme | kaynak akımı |
  | ESC | 50 ns | ölçülmedi: parametre `tsw` |
  | Fırçalı uçuş kontrolcüsü | 100 ns | ölçülmedi: kapıyı MCU pini doğrudan sürer |

- Ayrıntılı MOSFET: bir geçiş, kanalın doyumda (V_ds ≥ V_ov) akım taşıdığı aralıktır: açılışta akımın kenetten kanala geçişi ve Miller platosu, kapanışta tersi. Her geçişin enerjisi ∫P dt'dir: `LastSwitchingEnergy` (sinyal `ESW`), `Transitions`, `SwitchingEnergy`. `DrainSourceCapacitance` (C_ds = C_oss − C_rss) eklendi: kapalıyken beslemeye dolar, açılışta kanaldan boşalır.

**Doğrulama.**

- `MosfetSwitchingValidationTests.TheSwitchingEnergyFollowsTheGateChargeModel`. Kapı yükü devresi: R_g 10 Ω, C_gs 1,3 nF, C_gd 0,2 nF, 10 A kenetli, 24 V. Kapalı biçimle karşılaştırıldı:
  - açılış V_kenet·∫½K(v_g − V_th)² dt + ½·(V_kenet + V_ov)·(I + I_g)·t_p;
  - kapanış ½·(V_kenet + V_ov)·(I − I_g)·t_p + akımın kapıyla düşüşü.
- Sonuç: açılış 1,576 µJ (kuram 1,553, %+1,4), kapanış 1,751 µJ (kuram 1,755, %−0,2).
- 0,5 nF C_ds ile platoda kanal I ± I_g·(1 + C_ds/C_gd) taşır. Açılışa ½·C_ds·(V² − V_ov²) eklenir. Sonuç %+5,0 ve %+0,1.
- Doğrulama sayfasında `el.mosfet-eon`, `el.mosfet-eoff`.
- `SwitchingLossTests`:
  - kayıp ½·V·I·(t_r + t_f)·f'ye eşit;
  - kaynak çıkış + iletim + anahtarlama kadarını verir;
  - verim 1 − kayıplar/giriş;
  - on kat frekans on kat kayıp, tam açıkken sıfır;
  - ısıl denge 25 + R_th·(P_iletim + P_sw), 100 kHz'de 1 kHz'den sıcak;
  - frekans 490 Hz'lik PWM pininden ve 5 kHz'lik kare dalganın kenarlarından okunur.

**Enerji defteri.** Ortalama katın anahtarlama kaybı artık kaynaktan çekilir ve ısıya gider: kaynağın verdiği, yükün aldığıyla katın ısısının toplamına eşittir.

**Kalan / dışarıda.** R_ds(on)'un sıcaklıkla artışı ortalama katta yok (ayrıntılı MOSFET'te var: K ∝ T^−1,5). Eklenirse ESC'nin 25 K/W'lık ısıl direnciyle 20 A'de ısıl kaçak olur; o direnç ölçülmüş değil. Diyotun ters toparlanma yükü (Q_rr) yok.

## Devre gürültü analizi {#gurultu-analizi}

Durum: yapıldı (6 Aralık).

**Model.** SPICE'ın .NOISE'u gibi, çalışma noktasındaki küçük işaret devresi üstünde çalışır (`AnalogSimulator.Noise`, AC analiziyle aynı G + jωC ayrıştırması). Her cihaz gürültü kaynaklarını iki düğüm arasındaki ilintisiz gürültü akımları olarak verir (`AnalogDevice.Noise`):

| Cihaz | Kaynak |
|---|---|
| Direnç | Isıl gürültü 4kT/R, kendi sıcaklığında. Direncin bütün alt türleri dahil: bobin, termistör, ısıtıcı tel… |
| Diyot | Atış gürültüsü 2qI ve 1/f gürültüsü K_F·I^A_F/f. Seri direnç varsa ikisi uçlara r_d/(r_d + R_s) ile ölçeklenerek ulaşır, direnç de 4kT·R_s/(r_d + R_s)² ekler. |
| BJT | Kolektörün 2qI_C'si, bazın 2qI_B'si, bazın 1/f gürültüsü. |
| MOSFET | Uzun kanal ısıl gürültüsü ⁸⁄₃kT·K·V_ov·(1 + η + η²)/(1 + η). Doyumda ⁸⁄₃kT·g_m, V_ds = 0'da 4kT·g_ds0. Bir de 1/f gürültüsü. |
| Op-amp | Giriş gerilim gürültüsü, giriş katının kutup düğümüne g_m·e_n akımı olarak; e_n²·(1 + f_c/f). Giriş akım gürültüsü her girişe. |

Çıkıştaki yoğunluk, her kaynağın yoğunluğunun çıkışa transempedansının karesiyle çarpımlarının toplamıdır. Bütün transempedanslar her frekansta tek bir devrik çözümle (Aᵀ·y = e, eşlenik ağ) bulunur. Bir giriş kaynağı verilirse oradan kazanç hesaplanır ve gürültü girişe göre de verilir. Bant boyunca RMS hesaplanırken iki nokta arası yoğunluk f'nin kuvveti olarak integrallenir.

Op-amp değerleri veri sayfalarından alındı; 1/f köşeleri iki noktadan yerleştirildi:

| Op-amp | Gerilim gürültüsü | Akım gürültüsü |
|---|---|---|
| LM358 | 40 nV/√Hz | |
| LM324 | 35 nV/√Hz | |
| NE5532 | 1 kHz'de 5 nV/√Hz, 30 Hz'de 8 nV/√Hz → beyaz 4,878 nV/√Hz, köşe 50,7 Hz | 1 kHz'de 0,7 pA/√Hz, 30 Hz'de 2,7 pA/√Hz → beyaz 0,529 pA/√Hz, köşe 752 Hz |
| TL072 | 1 kHz'de 37 nV/√Hz, 10 kHz'de 21 nV/√Hz → beyaz 18,38 nV/√Hz, köşe 3052 Hz | 80 fA/√Hz |
| MCP6002 | 28 nV/√Hz | 0,6 fA/√Hz |

LM741'in TI veri sayfası gürültü vermiyor; tanımın 40 nV/√Hz'i kalır. Parametreler: `en`, `enfc`, `in`, `infc`.

**API.** `circuit.ac`: uygulamanın AC analiziyle eşlik; API'de yoktu. `circuit.noise`: çıkış ve girişe göre yoğunluk (nV/√Hz), RMS (µV), parça ve tür başına pay. MCP araçları `circuit_ac` ve `circuit_noise`.

**Doğrulama** (`NoiseAnalysisTests`, doğrulama sayfasında `el.noise-*`):

- 1 kΩ: √(4kTR), 15 basamak.
- RC'nin bütün frekanslardaki gürültüsü √(kT/C): 1 kΩ'da ve 1 MΩ'da aynı, %0,02 içinde.
- 1 mA'lik diyot: √(2qI)·r_d.
- Ortak kaynaklı MOSFET: √(⁸⁄₃kT·g_m·R_D² + 4kT·R_D).
- NE5532 ×11, 30 Hz ve 1 kHz'de gürültü kazancı formülüyle %1 içinde; veri sayfasının iki noktası da tutuyor.
- API: bölücünün yoğunluğu √(4kT·R1‖R2), kazancı ½, payları yarı yarıya.

**Kalan / dışarıda.** Transistörlerin baz ve kanal direnci gürültüsü (modellerde direnç yok). Uygulamanın devre sayfasında gürültü eğrisi (`SchematicPage.Ac.cs`, ana oturumun dosyası) yok; çekirdek ve API hazır.

## Rulman aşınması ve yağlama {#rulman-asinma}

Durum: kısmen (6 Aralık). Rulmanların yorulma ömrü yapıldı. Burç aşınması ve yağlama kaldı.

**Model** (`Sandbox/WorldPhysics.Life.cs`, `BearingLife`). Bir mil bir katalog rulmanı parçasında dönüyorsa (608, 688, 625, 6000) o menteşenin rulman ömrü tutulur.

- Katalog değerleri SKF'nin sayfalarından: 608-2Z için C 3,45 kN, C0 1,37 kN; 628/8-2Z için (688'in eşi) 1,33 / 0,57 kN; 625-2Z için 1,14 / 0,38 kN; 6000-2Z için 4,75 / 1,96 kN.
- Her adımda eklemin tepki kuvveti eksene göre radyal F_r ve eksenel F_a'ya ayrılır.
- Sabit bilyalı rulmanın eşdeğer yükü ISO 281'e göre: F_a/F_r ≤ e iken P = F_r, öte yanda P = 0,56·F_r + Y·F_a. e ve Y, F_a/C0'dan tablodan aradeğerlenir.
- Dönülen devrin payı (P/C)³·Δn/10⁶ toplanır (Palmgren–Miner). Toplam bire varınca L10 dolmuştur: on rulmandan biri yorulmuştur. Bu durumda `bearing_l10_reached` olayı çıkar; arıza sayılmaz, istatistiktir.
- Statik eşdeğer yük ISO 76'ya göre P0 = max(F_r, 0,6·F_r + 0,5·F_a). Bu yük C0'ı aşarsa `bearing_overloaded` olayı çıkar.
- Uygulama ve başsız koşucu aynı `WorldPhysics`'i kullandığı için ikisinde de çalışır.

**API.** `world.life` → `bearings[]`. MCP aracı `world_life`.

**Doğrulama** (`BearingLifeTests`):

- Eşdeğer yük tablonun aradeğeriyle aynı.
- 1000 devir 500 N'da ve 3000 devir 1000 N'da: Miner toplamı ISO 281'in küp ortalamasını (921,008 N) ve L10'u verir.
- 608'de dikey duran, 600 dev/dk dönen mil: rulmanın yükü Y·m·g ile %0,03 içinde, L10 (C/P)³ ile %3 içinde.

**Burçlar** (`BushLife`):

- Kuru POM burç (`plastic`): Archard'ın özgül biçimi V = k·F·s ile aşınır.
  - k ≈ 1·10⁻⁵ mm³/(N·m), POM–çelik. Kaynak: Ünal ve diğ., Tribology International 2004; kuru pim–disk deneyi, paslanmaz çeliğe karşı, 0,88 m/s.
  - Bu k yükle pek değişmez, hızla çok değişir; 1,7 m/s üstünde artar.
  - Aşınan derinlik, hacmin izdüşüm alanına (d·L, L = d) bölümüdür.
- Yağ emdirilmiş bronz burç (`bronze`): Oilite. İçindeki yağ ISO VG 68 mineral yağ; kaynak RS PRO veri sayfası, dolgu Shell Tellus S2 MX 68.
  - Yağın viskozitesi burcun sıcaklığında ASTM D341'den (Walther) bulunur. Dayanak noktaları 40 °C'de 68 cSt ve 100 °C'de 8,6 cSt.
  - Hersey sayısı μN/P olarak hesaplanır.
  - Petroff film sürtünmesi f = 2π²·(μN/P)·(r/c). Boşluk, uyum modelinin (d20-17) çap boşluğudur: d'nin %0,25'i.
- Doğrulama (`ABushWearsOrRunsOnItsOil`): kendi ağırlığıyla burçta asılı yatay mil, 600 dev/dk.
  - Yük m·g ile %0,03 içinde.
  - Kayma yolu 10·π·d.
  - POM'da aşınma k·F·s ile %3 içinde.
  - Bronzda Petroff formülü 3 basamak tutuyor.

**Kalan.**

- Yağlı bronzun sınır yağlamadaki aşınma katsayısı: kaynak bulunamadı.
- Stribeck rejim geçişi eklemin sürtünmesine bağlı değil. Burç yine Bearings'teki μ ile döner; Petroff yalnız raporlanır.
- Rulmanın a_ISO çarpanı: yağın viskozite oranı κ = ν/ν1 gerekir, gresi bilinmiyor.
- Doğrusal rulmanlar: 7 Aralık'ta yapıldı. `LinearBearingLife` (ISO 14728-1): L10 = (C/P)³ × 50 km, P çubuğa dik yük (eklemin tepkisinin eksene dik kısmı), değişen yük Miner toplamıyla. LM8UU için Misumi LMU8 değerleri: C 265 N, C0 380 N. Kayar eklem bir LM8UU'dan ya da `linear-ball` yataklı eklemden ömrünü tutar; `world.life` → `linear_bearings[]`. Doğrulama (`ALinearBearingRunsItsLifeAlongItsRod`): yatay çubukta sürülen LM8UU'da yük kendi ağırlığı (0,1570 / 0,1569 N), yol 50,0 mm, ömür 50 km·(C/P)³ ile %3 içinde. Ray (MGN) için katalog değeri girilmedi.

## Dünyada yorulma ve parça ömrü {#yorulma-omur}

Durum: kısmen (7 Aralık). Dişli dişlerinin ve esnek gövdelerin canlı yorulması; çekirdekte spektral yorulma (Dirlik) ve lehimin ısıl çevrim ömrü (Engelmaier). Dirlik'in ve Engelmaier'in dünyaya bağlanması kaldı (tasarım notu).

**Önce.** Analizlerde FEM yorulması vardı (`Analysis/Fem/Fatigue.cs`: düğüm başına yağmur akışı sayımı, Basquin S-N, Goodman, Miner, ömür haritası). Canlı menteşede şekil değiştirme–ömür hesabı vardı. Dünyanın çalışan parçalarında yorulma yoktu.

**Model** (`GearToothLife`). Kavrayan bir dişlinin her dişi, dişlinin her devrinde bir kez yüklenir: kök gerilmesi sıfırdan Lewis'in σ = F_t/(b·m·Y) değerine çıkıp geri iner. Y, 20° tam dişte diş sayısına göre Shigley'in Tablo 14-2'sinden alınır.

- F_t, dişli çiftinin `GearContact` kuvvetidir.
- Yük titreşimli olduğundan tam tersinir eşdeğer genlik Goodman ile bulunur. Ömür, analizlerin kullandığı S-N doğrusundan gelir (`Fatigue.CyclesToFailure`). Hasar Miner toplamıdır.
- Toplam bire varınca `gear_tooth_fatigue` olayı çıkar. `world.life` → `gears[]`.

**Doğrulama** (`BearingLifeTests`):

- Lewis tablosu ve aradeğeri.
- z20 bir z40'ı 0,5 N·m frenle sürerken F_t 25,00 N. Kök gerilmesi Lewis'inkiyle aynı: z20'de 9,705 MPa, z40'ta 8,029 MPa.
- Hasar devir/N ile %1 içinde. Pinyon iki kat döner ve Y'si küçüktür; önce o yorulur.

**Kalan.**

- Lehim bağlantılarının ısıl çevrim yorulması: Coffin–Manson ya da Norris–Landzberg yalnız oran verir. Mutlak ömür için paket başına bir başvuru testi gerekir (IPC-9701).
- Esnek gövdelerin canlı yorulması: 7 Aralık'ta yapıldı. Fizik oturumu kesitlerin işaretli momentlerini açtı (`FlexReading.SectionMoments`, `RootMoments`, `ModulusA`, `ModulusB`); `FlexFatigueLife` her kesitin (önce kenetin) dört köşe lifinde σ = σ_ısıl ± M_A/W_A ± M_B/W_B'yi her adımda akış içinde yağmur akışıyla sayar (`StreamingRainflow`, ASTM E1049), çevrim genliği Goodman'la tam tersinire çevrilip malzemenin S-N doğrusundan alınır, Miner toplamı; bire varınca `flex_fatigue`; `world.life` → `flex[]`. Doğrulama (`FlexFatigueTests`): akış sayımı bütün serinin çevrimlerini verir (5000 noktada 1075 çevrim); salınan alüminyum cetvelin kenet lifinde canlı hasar, lifin kaydedilen geriliminin çevrimdışı sayımıyla aynı (4,80·10⁻¹⁸); durunca lifin gerilmesi ağırlığın M/W'si (7,142 / 7,151 MPa).
- Kare aralığından hızlı titreşimin spektral yorulması (Dirlik).

### Spektral yorulma ve lehim ömrü (yorulma-omur, ikinci adım)

**Model** (`Analysis/Fem/SpectralFatigue.cs`).

- `SpectralFatigue`: rastgele titreşimin güç spektral yoğunluğundan yorulma. Karelerin örnekleyemeyeceği kadar hızlı titreşim için (bir motorun dengesizliği, pervane kanat geçişi).
  - Spektral momentler m0, m1, m2, m4 (yamuk kuralı).
  - Dirlik (1985) yağmur akışı genlik yoğunluğu. S-N doğrusu N = C·Sa^(−k) ile saniye başına hasar kapalı biçimde:
    ν_p/C·m0^(k/2)·[D1·Q^k·Γ(1+k) + √2^k·Γ(1+k/2)·(D2·|R|^k + D3)].
  - Dar bant (Rayleigh) formülü karşılaştırma için.
  - Malzemenin S-N doğrusu (`SnLine`): analizlerin 10³–10⁷ doğrusu ya da ölçülmüş Basquin uyumu.
  - Kayıttan spektrum: Welch (Hann pencereli, yarı örtüşen parçalar).
  - Γ: Lanczos (g = 7).
- `SolderLife`: bacaksız lehim bağlantısının ısıl çevrim ömrü, Engelmaier modeli (IPC-SM-785, IPC-D-279).
  - Δγ = F·L_D·Δα·ΔT/h.
  - N_f = ½·(Δγ/(2ε'_f))^(1/c); ε'_f = 0,325; c = −0,442 − 6·10⁻⁴·T_sj + 1,74·10⁻²·ln(1 + f).
  - Mutlak ömür (popülasyonun yarısı), paket başına test gerektirmez. Notta istenen IPC-9701 başvuru testi bunun yerini almadı: Engelmaier'in kendisi yayımlanmış mutlak modeldir.

**Doğrulama** (`SpectralFatigueTests`).

- Γ tablolardan (Γ(5) = 24, Γ(½) = √π, Γ(4,5), Γ(11)).
- Dar bantta (50 Hz'te 1 Hz) Dirlik Rayleigh'in 0,9998'i.
- İki tepeli geniş spektrum (10 ve 80 Hz) için 2²⁰ örneklik (44 dakika) Gauss sinyali, tek ters FFT ile:
  - sinyalin varyansı m0 ile %0,1 içinde;
  - yağmur akışı sayımının hasarı 1,108·10⁻³/s; Dirlik 0,946'sı, Rayleigh 1,93 katı (dar bant geniş bandı abartır);
  - Welch spektrumundan Dirlik 0,966.
- Engelmaier: üssün formülü; 2512 direnç, alümina/FR-4, 0–100 °C, 0,1 mm bağlantıda Δγ 0,0315 ve N_f 400 çevrim; iki kat Δγ'de ömür 2^(1/c) ile bölünür.

**Kalan.**

- Dirlik'in dünyaya bağlanması: bir parçanın titreşim kaynağından (motor, pervane) gerilme spektrumu ve `world.life`'ta ömrü. Yeni bir yüzey; tasarım notu gerekiyor.
- Engelmaier'in dünyadaki lehimlere bağlanması: devre kartındaki parçaların konumu ve sıcaklık çevrimi.
- Esnek gövdelerin canlı yorulması: 7 Aralık'ta yapıldı (aşağıda).

## Mekanik tolerans ve üretim hatası analizi {#tolerans-analiz}

Durum: yapıldı (6 Aralık).

**Model** (`Mechanics/ToleranceStack.cs`):

- `IsoFits`: ISO 286-2'nin tabloları, µm cinsinden.
  - IT5–IT11, 500 mm'ye dek.
  - Millerin temel sapmaları: d, e, f, g, h için es; k (yalnız IT4–7), m, n, p için ei.
  - A–H delikleri için EI = −es. JS ve js simetriktir.
  - Bir geçmenin en küçük ve en büyük boşluğu ve türü: boşluklu, geçiş ya da sıkı.
- `ToleranceStack`: bir ölçü zinciri. Her ölçünün yönü (±1), dağılımı ve ısıl büyümesi vardır.
  - Normal dağılımda sınırlar ±3σ'ya, düzgün dağılımda genişlik/√12'ye karşılık gelir.
  - Isıl büyüme ISO 1'in 20 °C'sinden: L·α·(T − 20).
  - Sonuçlar: en kötü durum (yarı genişliklerin toplamı), RSS (σ² = Σσᵢ², bir sınırın altında kalma payı normal yasayla) ve tohumlu Monte Carlo.
- Dünyada: kaymalı yatağın eklemi bir ISO geçmesi taşıyabilir (`WorldJoint.Fit`, örneğin "H7/g6"). Ortalama boşluğu, burcun %0,25'lik payının yerine ısıl sıkışma modeline girer (d20-17). Sıkı geçme soğukken de bastırır.

**API.** `assembly.fit` ve `assembly.tolerance`. MCP araçları `assembly_fit` ve `assembly_tolerance`.

**Doğrulama** (`ToleranceStackTests`):

- Tabloların yayımlanmış sınırlarıyla karşılaştırma:
  - Ø8 H7/g6 boşluğu 5–29 µm;
  - Ø20 H7/p6 −35 … −1 µm (sıkı geçme);
  - Ø50 H7/k6 geçiş geçmesi;
  - Ø25 f7 −20/−41 µm;
  - Ø20 G7 +7/+28 µm.
- Dört ölçülü zincir, biri düzgün dağılımlı:
  - en kötü durum 0,06–0,44 mm;
  - 200 000 Monte Carlo koşusunun σ'sı RSS ile %0,03 içinde;
  - 0,2 mm'nin altında kalma payı 0,0899, normal yasa 0,0881.
- Isıl büyüme: 50 K sıcak çelik ile alüminyum arasında −55 µm.
- Yatak geçmesi: H7/g6 Ø8'de 17 µm, H7/p6'da −12 µm.

**Dışarıda.** K, M, N ve P deliklerinin Δ kuralı; IT4'ten ince ve IT11'den kaba dereceler. Uygulamada eklemin `Fit`'ini seçecek alan (ana oturumun dosyaları).

## Bağlantı elemanlarında ön yük ve gevşeme {#on-yuk}

Durum: kısmen (6 Aralık). Ön yük, sıcaklıkla değişimi ve gevşemenin başladığı eşik yapıldı. Titreşimde ön yük kaybının hızı ve sünme kaldı.

**Model** (`Sandbox/BoltedJoint.cs`). M3 8.8 vida ve somun.

Varsayılan değerler:

| Ne | Değer | Kaynak |
|---|---|---|
| Vida dişi | P 0,5 mm, d2 2,675 mm, d3 2,387 mm, A_s 5,03 mm² | ISO 724 |
| Vida malzemesi | R_p0.2 640 MPa | 8.8 sınıfı |
| Somun oturma çapı | d_w 4,6 mm | ISO 4032 |
| Delik | 3,4 mm | ISO 273, orta |
| Diş ve oturma sürtünmesi | μ_G = μ_K = 0,12 | VDI 2230, B sınıfı |
| Yüzey sürtünmesi | μ_T = 0,2 | |

Bağıntılar:

- Sıkma torku: M_A = F_M·(0,16·P + 0,58·d2·μ_G + D_Km/2·μ_K) (VDI 2230, R13/1).
- Ön yükün iki sınırı vardır:
  - Vidanın sınırı: R_p0.2'nin ν = 0,9'u, çekme ile diş burulmasının birleşiminde (VDI 2230, R5/1).
  - Somun altında yumuşak parçanın taşıyabildiği: akma dayanımı × π/4·(d_w² − d_h²). Güvenli yan budur; VDI'nin sınır yüzey basıncı daha yüksektir.
  - Basılmış parçada ikinci sınır çok daha önce gelir: PLA'da 377 N, vidanın sınırı 2545 N.
- Rijitlikler: vida k_b = A_s·E/l; parçalar için Shigley'in 30°'lik kesik konileri, k_m = 0,5774·π·E·d / (2·ln(5·(0,5774·l + 0,5·d)/(0,5774·l + 2,5·d))). Dış çekmenin vidaya gelen payı C = k_b/(k_b + k_m).
- Sıcaklıkla ön yük değişimi: ΔF = (α_parça − α_vida)·ΔT·l·k_b·k_m/(k_b + k_m).
- Ayrılma yükü F_V/(1 − C). Kayma yükü μ_T·F_V; Junker'in titreşimle kendiliğinden gevşemesi kaymayla başlar.

Dünyada: `vida-somun` bağlantıları canlı izlenir.

- Kavrama boyu iki parçanın en ince yanlarının toplamıdır. Isıl genleşme katsayısı ikisinin kalınlıkla ağırlıklı ortalamasıdır. Somunu yumuşak parça taşır.
- Ön yük eklemin sıcaklığıyla değişir. Sıfıra inince `bolt_loose` olayı çıkar.
- Eklemden geçen kesme, çekmenin azalttığı sıkmada sürtünmenin tuttuğunu aşınca `bolt_slipping` olayı çıkar; çekme ayrılma yükünü aşınca `bolt_separating`.
- Varsayılan tork: vidanın ya da parçanın izin verdiği kadar (`WorldJoint.TighteningTorque` ile değişir).

**API.** `assembly.bolt` hesaplar. `world.life` → `bolts[]`.

**Doğrulama** (`BoltedJointTests`):

- Tork ve sınırlar VDI'nin bağıntılarıyla aynı.
- M3 8.8 için F_M,zul 2545 N ve 1,288 N·m: VDI tablolarının mertebesinde.
- Rijitlikler Shigley'inkilerle aynı. Isınınca plastik bağlantı sıkılır, soğuyunca gevşer.
- Dünyada iki PLA plaka: ön yük somun altındaki PLA'nın 377 N'u, kayma yükü 2·0,2·377 N.

**Kalan.**

- Titreşimde ön yük kaybının hızı: Junker eğrisi; kaynaklı veri bulunamadı.
- Plastik parçanın sünmesiyle ön yük gevşemesi.
- Eklemde çekme ile kesmenin ayrılması: 7 Aralık'ta yapıldı. Vidaların ekseni sıkılan parçanın en ince yanı. Eklemin kuvveti vidalar boyunca (çekme; yön bilinmediği için hep çekme sayılır, güvenli yan) ve onlara dik (kesme) ayrılır. Çekme sıkmadan (1 − Φ) kadarını alır: yüzeyler μ·n·(F_V − (1 − Φ)·F_A/n) kesme tutar (VDI 2230). Çekme n·F_V/(1 − Φ)'yi aşınca `bolt_separating` olayı. `world.life` → `bolts[]`'a `axial_n`, `shear_n`, `holding_shear_n`. Doğrulama (`APullAlongTheScrewsOpensTheJointAndAShearAcrossThemSlipsIt`): saf kesmede sınır eskisi gibi μ·n·F_V; kayma yükünün 1,5 katı çekme artık kaydırmaz; ayrılma yükünde yüzeyler hiçbir şey tutmaz.

## Isıl temas direnci ve soğutucu–fan birlikte {#isil-temas}

Durum: yapıldı (6 Aralık). Önce yalnız temas iletkenliği vardı. Sonra makroskobik düzlük eklendi ve model dünyaya bağlandı (aşağıda "Düzlük").

**Önce.** Isıl ağda bağlı parçalar arasındaki iletkenlik sabitti: 400 W/m²K × ayak izinin %15'i. Yapıştırıcının kendi değeri vardı. Fanın akımı önündeki parçayı soğutuyordu ([cf-aktuator]). Isı yolları ve akışları API'deydi ([baglantilar]).

**Model** (`Sandbox/ContactConductance.cs`):

- Pürüzlerden geçen ısı (Mikic):
  - metallerde plastik temas, Yovanovich'in bağıntısıyla: h_c = 1,25·k_s·(m/σ)·(P/H_c)^0,95;
  - polimerlerde elastik temas: h_c = 1,54·k_s·(m/σ)·(√2·P/(E'·m))^0,94.
  - Eğim bilinmiyorsa Antonetti'nin m = 0,125·(σ/µm)^0,402 bağıntısı kullanılır.
  - Mikro sertlik için Tabor'un H ≈ 3·σ_y'si alınır.
- Aradaki gazdan geçen ısı (Yovanovich): h_g = k_g/(Y + M). Burada Y = 1,185·σ·(−ln(3,132·P/H_c))^0,547; havada M 0,37 µm.

**API.** `assembly.contact`.

**Doğrulama.** Incropera Tablo 3.1, metal arayüzleri, vakumda 100 kN/m². Her yüzey 1 µm RMS:

| Malzeme | Model | Incropera |
|---|---|---|
| Alüminyum | 2,0·10⁻⁴ m²K/W | 1,5–5,0·10⁻⁴ |
| Paslanmaz çelik | 16,6·10⁻⁴ m²K/W | 6–25·10⁻⁴ |

Bağıntılar formülleriyle birebir. 10 µm'lik baskı plastiğinde havanın payı katıdan büyüktür.

**Neden dünyaya bağlanmadı.** 10 MPa'da model Incropera'nın 4–8 katını verir. Gerçek arayüzün düzlük ve dalgalılık hatası modelde yok. Vidalı bağlantının basıncı da yalnız vidaların çevresinde toplanır; dağılımı bilinmiyor. Ön yükün basıncıyla bağlansaydı iki vidalı alüminyum plaka 100 W/K'den fazla geçirirdi. Ölçülen birkaç W/K'dir.

**Kalan.**

- Düzlük ve dalgalılık (makro temas) modeli; ardından vidalı bağlantının iletkenliğinin ön yükten gelmesi.
- Termal macun ve ped bağlantıları.
- Isı yollarının uygulamada görünümü (ana oturumun dosyaları).

## Kumaşın mühendislik verileri {#kumas-muhendislik}

Durum: yapıldı (6 Aralık). Önce harita, enerji ve dışa aktarım yapıldı; sonra yırtılma ve dikiş (aşağıda "Yırtılma ve dikiş").

**Model** (`Mechanics/Cloth.cs`):

- `StrainMap()`, her hücre için:
  - çözgü ve atkı şekil değiştirmesi: hücrenin iki ızgara çizgisi yayının dinlenme boyuna göre uzaması;
  - kayma γ: köşe açısının dinlenmedekinden farkı;
  - genişlik başına kuvvet: kesitten geçen yay ve köşegen kuvvetlerinin hücrenin kendi u ve v yönlerindeki bileşenleri, genişliğe bölünmüş. Komşu hücreyle ortak çizgilerin kuvvetinin yarısı bu hücreye düşer. Köşegenin sertliği ızgara çizgisinden düşüldüğü için "Y·ε" kesitteki kuvveti tam vermez; bu yüzden kuvvet, kesitten geçenlerin toplamı olarak hesaplanır.
- `ElasticEnergy()`: yayların ½k·(l − l₀)²'si (zar) ve menteşelerin ½K·(φ − φ₀)²'si (bükülme; kat yerleri dahil, dinlenme dönüşlerine göre).
- `ToObj()`: şimdiki ağ.

**API.** `cloth.state` ile `map` ve `energy`. Ağ için `cloth.export`.

**Doğrulama** (`ClothEngineeringTests`):

- 0,5 kg blok taşıyan, asılı 200 × 50 mm şerit: ortadaki sıranın kuvveti 98,16 N/m; alttaki ağırlık bölü genişlik 98,24 N/m. Şekil değiştirmesi %1,963, F/(Y·W) ile aynı.
- Kendi ağırlığıyla kısa bir çıkıntı (l = c/2, küçük sehim): bükülme enerjisi 53,4 nJ. Konsolun q²·l⁵/(40·B·w) değeri 47,9 nJ; fark %12, ızgaranın ayrıklığından.
- OBJ'nin köşe ve üçgen sayıları ağınkilerle aynı.

**Kalan.**

- Yırtılma: kuvvet ya da uzama sınırında yay kopar, yırtık ilerler.
- Dikiş: iki kumaşın kenarlarını birleştiren, kendi dayanımı olan bağlantı.

## Sigortanın uç kapaklarının ısıl kütlesi {#sigorta-uc-kapak}

Durum: yapıldı (6 Aralık).

**Model** (`HeatedWire.EndCaps`). 5 × 20 mm cam ve seramik sigortanın teli ısısını artık ortam sıcaklığındaki uçlara değil, iki pirinç uç kapağına verir.

| Ne | Değer | Kaynak |
|---|---|---|
| Kapak ölçüsü | Ø5,2 × 6 mm | IEC 60127-2 standart sayfaları |
| Kapak malzemesi | pirinç: 8,5 g/cm³, 380 J/(kg·K) | |
| Kapak et kalınlığı | 0,2 mm | varsayım, ölçülmedi |
| Kapak kütlesi ve ısı sığası | kapak başına 0,20 g; ikisi 0,15 J/K | yukarıdakilerden |
| Klips | fosfor bronz, k 70 W/(m·K); şerit 0,4 × 4 mm, karta 8 mm | geometriden |
| Klips iletkenliği | 14 mW/K | geometriden |
| Kapağın kendi taşınım ve ışınımı | ≈10 W/(m²·K) × 1,2 cm² | |
| Kapaktan yuvaya toplam | 30 mW/K | |

Telin uç iletkenliği, kapaktan yuvaya iletkenlikle seri toplamı eski değere eşit olacak biçimde kurulur. Böylece uzun süreli erime akımı ve kısa arızadaki I²t değişmez.

**Doğrulama** (`FuseEndCapTests`). 1 A hızlı ve gecikmeli sigortalar:

- 1,5·In'i tutar; IEC 60127-2'nin 2,1, 2,75, 4 ve 10·In kapılarının içindedir.
- 10·In'de kapaklı ve kapaksız aynıdır.

**Bulgu.** Cam tüpte tel ısısının çoğunu ışınımla verir; uç yolu yalnız 0,3–1,7 mW/K'dir. Kapaklar 5 s'de ısınır. Orta bölge birkaç yüzde kayar, ama maddenin beklediği gibi erkene değil: soğuk kapaklar başta daha çok çektiği için biraz geçe. Hızlı 1 A sigorta 2,1·In'de kapaklı 399 ms'de, kapaksız 366 ms'de atar.

**Kalan.** Yalnız 0,2 mm'lik et kalınlığı varsayımdır. Kapağın tartılması bu değeri ölçüme bağlar.

### Düzlük (isil-temas, ikinci adım)

Düzlük δ, parçanın kendi genel toleransından alınır: ISO 2768-2 K sınıfı, yüzün boyuna göre. Bu bir tasarım girdisidir; veriye uydurulmuş bir değer değildir.

**Model** (`ContactConductance.Flat`):

- Yüzeyler küresel taç kabul edilir: R = b²/(2δ), iki taç birlikte bunun yarısı.
- Makro temas yarıçapı Hertz'ten: a = (3F·R/(4E'))^⅓.
- Lekenin içinde pürüzler, ortalama basınç F/(πa²) ile Mikic–Yovanovich'e göre ısı geçirir.
- Leke çevresinde ısı her iki parçaya yayılır: daralma direnci ψ/(2k_s·a), ψ = (1 − a/b)^1,5.
- Lekenin dışında hava δ/2 + M'lik ortalama boşluktan ısı taşır.
- İşlenmiş yüzey Ra 1,6 µm alınır; σ ≈ 1,25·Ra.
- Dünyada iki metal parça vida ve somunla bağlıysa bastıran kuvvet vidaların ön yüküdür (on-yuk). Plastik bağlantılar eski sabit değerde kalır.

**Incropera ile karşılaştırma.** K sınıfı Ø25 mm yüzeyin düzlüğü 0,1 mm'dir. Incropera'nın Tablo 3.1'deki numuneleri ise laboratuvar düzlüğündedir. Sapmanın nedeni modeldeki bağıntılar değil, bu düzlük farkıdır:

| | 100 kPa | 10 MPa |
|---|---|---|
| Alüminyum | 22,8·10⁻⁴ m²K/W (Incropera en çok 5) | 2,8·10⁻⁴ (en çok 0,4) |
| Paslanmaz çelik | 314·10⁻⁴ (en çok 25) | 47·10⁻⁴ (en çok 4) |

**Dünyada.** İki M3'lü 50 mm alüminyum plaka 4162 N ön yükle 2,45 W/K geçirir: lekeden 1,81, havadan 0,63. Önceki sabit 400 W/m²K × %15 değeri 0,15 W/K veriyordu. Test: `TwoScrewedAluminiumPlatesPassHeatByTheirPreload`.

### Yırtılma ve dikiş (kumas-muhendislik, ikinci adım)

**Model** (`ClothSheet.Strength`, `SeamU`, `SeamEfficiency`):

- Her ızgara çizgisi yayı, temsil ettiği genişliği bilir (iki yanındaki hücrelerin yarısı).
- Gerilme kuvveti, dayanım × bu genişliği geçince yay kopar ve artık yük taşımaz. Yükü komşularına geçer; yırtık böylece kendiliğinden ilerler.
- İki karşılıklı çizgisi kopan hücrenin köşegenleri de gider: o hücre ayrılmıştır.
- Dayanımın kaynağı:
  - Kumaşta parametre (`cloth.strength`, N/m), şerit deneyinden (ASTM D5035). Kaynaklı bir tipik değer bulunamadığı için öntanımı yoktur; verilmezse kumaş yırtılmaz.
  - Film, kağıt ya da plastik levhada malzemenin çekme dayanımı × kalınlık.
- Dikiş (`cloth.seam`: çözgü boyunca yeri, 0–1) iki paneli birleştirir. Kumaş dayanımının `cloth.seam_efficiency` kadarını taşır; öntanım 0,8.
- İlk yırtılmada `cloth_torn` olayı çıkar; dikişten mi yırtıldığını söyler.

**Doğrulama** (`AStripTearsWhereItsStrengthOrItsSeamGives`). Durağanda 98 N/m taşıyan şerit, blok ilk düştüğünde bunun iki katını görür (aniden uygulanan yük):

- 80 N/m dayanımda baştan sona yırtılır ve blok düşer.
- 400 N/m dayanımda tutar.
- Dayanımın %20'sini taşıyan bir dikiş (80 N/m), dikişin olduğu sırada ayrılır.

**Dışarıda.** Yırtılan çizgiyi aşan bükülme menteşeleri ve burulma kalır; zar kuvveti taşımazlar.

## CFD sınır koşulları, akış bölgeleri ve basınç kaybı {#cfd-sinir}

Durum: kısmen (6 Aralık). 2B çözücüde basınç sınırı ve kesit ölçüleri, 3B çözücüde x yüzlerinde basınç sınırı yapıldı.

**Model** (`Analysis/Cfd/Lbm2D.cs`):

- `LbmBoundary.Pressure`: kenar, kendi yoğunluğunda tutulur (p = c_s²·ρ; `LeftDensity`, `RightDensity`, `BottomDensity`, `TopDensity`). Hız, kenarın o anki hızıdır.
- Hız girişi zaten vardı: Ladd'in hareketli duvarı, profil seçilebilir.
- `FlowRate(x)`: kesitten geçen kütle debisi. `MeanPressure(x)`: kesitteki ortalama basınç. Basınç kaybı iki kesitin farkıdır.

**Doğrulama** (`CfdBoundaryTests`). İki duvar arasında düzlem Poiseuille akışı:

- Basınç girişi, basınç çıkışı: debi G·H³/(12μ) ile %0,02 içinde. Giriş ve çıkış debisi ortadakiyle %0,5 içinde.
- Parabolik hız girişi, basınç çıkışı: debi korunur; basınç gradyanı 12μQ/H³ ile %0,13 içinde.

**Kalan.**

- 3B çözücüde (`Lbm3D`) basınç sınırı.
- Kullanıcının tanımladığı akış bölgeleri; sınır koşullarının analizde ve API'de seçilmesi.
- Uyarlanabilir çözünürlük (`LbmNest` bir başlangıç).
- Akış kaynaklı titreşim.

### 3B basınç yüzleri (cfd-sinir, ikinci adım)

**Model** (`Analysis/Cfd/Lbm3D.cs`):

- `InletDensity` ve `OutletDensity`: x− ve x+ yüzü verilen yoğunlukta tutulur (p = c_s²·ρ). NaN olduğunda eski davranış sürer: hız girişi (Ladd) ve sıfır gradyanlı çıkış.
- Zou ve He'nin basınç sınırı, Hecht ve Harting'in D3Q19 biçimiyle. Akıştan sonra, yüzdeki hücrenin içeri giren beş dağılımı çıkan dağılımlardan kurulur: hücrenin yoğunluğu verilen değer, yüze paralel hızı sıfır; içeri doğru hız kütlenin dengesinden gelir. Enine momentum düzeltmeleri N_xy ve N_xz ile.
- Geçiş, kenar hücrelerinin skaler yolunda ayrı bir adımdır. SIMD çekirdeği x = 0 ve x = nx − 1'e hiç dokunmaz; eşlik bozulmaz.
- `FlowRate(x)`: kesitten geçen kütle debisi. `MeanPressure(x)`: kesitteki ortalama basınç.

**Doğrulama** (`Lbm3DPressureTests`):

- İki duvar arasında yalnız basınç farkıyla sürülen kanal: debi düzlem Poiseuille'in H³·Δp/(12·ν·L) değerine %0,04 içinde. Giriş ve çıkış debisi aynı; yüzlerin basıncı verilen değerde (tek duyarlıklı yoğunlukla altı basamak); ortadaki basınç doğrusal düşüşün ortasında.
- SIMD ve skaler yol basınç yüzleriyle birebir aynı akışı verir.

**Kalan.**

- Kullanıcının tanımladığı akış bölgeleri; sınır koşullarının analizde ve API'de seçilmesi.
- y ve z yüzlerinde basınç sınırı: 7 Aralık'ta yapıldı. Zou–He her eksende tek bir genel biçimle (`ZouHe(f, ρ, eksen, yön)`: normal hız bilinen popülasyonlardan, giren her popülasyon karşıtı artı c_n·ρu_n/3 ya da /6, eksi yüzün teğet momentumunun yarısı). `YMinDensity`, `YMaxDensity`, `ZMinDensity`, `ZMaxDensity`; `FlowRate(eksen, dilim)`, `MeanPressure(eksen, dilim)`. Doğrulama (`ADuctDrivenAcrossYOrZCarriesBoussinesqsFlow`): 10 × 16 hücrelik dikdörtgen kanal y ve z boyunca yalnız iki yüzün basınç farkıyla sürülür; debi Boussinesq'in seri çözümüne %0,43 içinde, kütle boyunca korunur, yüzler kendi basıncında.
- Uyarlanabilir çözünürlük (`LbmNest` bir başlangıç).
- Akış kaynaklı titreşim.

## Akışkan ile katı arasında ısı aktarımı {#cht}

Durum: bitti (6 Aralık). 2B ve 3B konjuge ısı aktarımı, geçici hal ve analize bağlantı yapıldı.

**Model** (`Analysis/Cfd/LbmThermal2D.cs`). Akış ızgarasında ayrı bir sıcaklık alanı:

- D2Q5 taşınım–yayınım kafes Boltzmann'ı: g_eq = w·T·(1 + 3·c·u), her hücrenin kendi yayınırlığından τ = 3α + ½.
- Hız akış çözücüsünden gelir. Katı hücrelerde hız sıfırdır ve katının yayınırlığıyla iletim olur.
- Akışın getirdiği ısı parçaya, parçanınki akışa aynı alan üzerinden geçer.
- Kenarlar: sabit sıcaklık (karşı-geri-sıçrama), yalıtım (geri sıçrama), çıkış (sıfır gradyan) ve periyodik.
- Ortak ρc varsayılır. Kararlı hal yalnız iletkenliklere bağlıdır: her bölgenin α'sı, k'sinin ortak ρc'ye bölümü olarak verilir.

**Doğrulama** (`ConjugateHeatTests`):

- Sıcak ve soğuk duvar arasında, yarısı katı (α 10 kat) yarısı durgun akışkan: akı her iki katmanda seri dirençle birebir; arayüz sıcaklığı 0,9091.
- Sabit sıcaklıktaki iki levha arasında laminer akış (Pe 42):
  - duvar gradyanından tam gelişmiş Nu 7,70; Shah ve London 7,54, fark +%2,2;
  - taşınan ısının dengesinden Nu 7,96. Kafesin hafif sıkıştırılabilirliği yüzünden Σu kanal boyunca %6 düşer; denge bunu ısı sayar.

**Kalan.**

- Geçici hal için gerçek ρc oranı.
- 3B çözücü.
- Dünyadaki parçalara (ısıl ağ) ve analiz akışına (cfd) bağlanması.

## Pervane verimi ve kavitasyon {#pervane-kavitasyon}

Durum: kısmen (6 Aralık). Wageningen B-serisinin katsayıları, kavitasyon sayısı ve Keller ölçütü yapıldı; dünyaya bağlanmadı.

**Model** (`Aero/WageningenB.cs`):

- Açık su katsayıları: K_T = Σ C·J^s·(P/D)^t·(A_E/A_0)^u·Z^v, 39 terimle; K_Q 47 terimle; η₀ = J·K_T/(2π·K_Q).
  - Kaynak: Oosterveld ve van Oossanen 1975. 120 ölçülmüş pervanenin regresyonu, Rn = 2·10⁶.
  - Katsayılar Bernitsas, Ray ve Kinley'nin yeniden basımından alındı: Michigan Üniversitesi rapor 237, 1981, Tablo 1 (raporun metin dosyasından).
  - Geçerlilik: 2–7 kanat, A_E/A_0 0,30–1,05, P/D 0,5–1,4.
- Kavitasyon sayısı (0,7R'de): σ = (p₀ + ρgh − p_v)/(½ρ·(V_A² + (0,7πnD)²)). Başlangıç ölçütü −Cp_min ≈ σ.
- Keller'in en küçük açılım alanı oranı: A_E/A_0 = (1,3 + 0,3Z)·T/((p₀ + ρgh − p_v)·D²) + k.

**Doğrulama** (`WageningenTests`):

- Terim sayıları 39 ve 47.
- B4-70, P/D 1,0: K_T(0) 0,455, 10K_Q(0) 0,675. K_T, J 1,06'da sıfıra iner. η₀ tepesi 0,694, J 0,84'te.
- P/D 0,6 ve 1,4'te itkinin sıfırlandığı J, P/D'nin 0,95–1,2 katı. Verim tepesi pitch arttıkça yükselir ve daha büyük J'ye kayar.
- σ ve Keller ölçütü tanımlarıyla birebir.

**Kalan.**

- Raporun eğrileriyle noktasal karşılaştırma: eğriler yalnız şekil olarak var (PDF'te B4-70 sayfası 47).
- Dünyadaki su altı pervanesine bağlanması: bugün hava pervanesinin UIUC eğilimini su yoğunluğuyla kullanıyor.
- Kavitasyonda itki düşüşü.
- Burrill çizgisi.

### Pervane, dünyada (pervane-kavitasyon, ikinci adım)

Dünyaya bağlandı.

- Yeni parça: B3-50 Ø40 mm tekne pervanesi (`prop-b3-40`). Durağan C_T ve C_P değerleri serinin kendi K_T(0) ve 2π·K_Q(0)'ıdır.
- `Propeller.AreaRatio` ve `Blades` verilmişse, pervane suda serinin K_T(J) ve K_Q(J) eğrisini izler. J = V_A/(nD); η₀ raporlanır.
- Kavitasyon sayısı derinlikten hesaplanır: açık suyun yüzeyinden ölçülür (`Scene.LiquidDepthAt`). Parçacıklı sıvının yüzeyi bilinmediği için orada derinlik 0 alınır; kavitasyon için güvenli yan budur.
- Kanat sırtının kavitasyondaki payı Carmichael bağıntısından gelir (MIT 2.611 ders notu). Kanat yükü τ_c = T/(A_P·½ρV_R²); izdüşüm alanı Taylor'ın A_D·(1,067 − 0,229·P/D) bağıntısıyla.
- `propeller_cavitating` olayı iki kez çıkar: kavitasyon başlayınca ve pay bağıntının geçerlilik sınırı olan %25'i geçince.

**Doğrulama** (`WageningenTests`):

- Notun örneği tutuyor: σ 0,4 ve τ_c 0,2 için %8,88.
- 30 dev/s ve 0,6 m/s'de itki, tork ve verim serinin formülüyle 9 basamak aynı.
- 120 dev/s'de, 2 cm derinlikte %13,6; 10 m derinlikte %6,5.

**Kalan.**

- İtki düşüşünün kendisi: nicel ve yayımlanmış bir yasa bulunamadı. %25'in ötesi yalnız bildirilir.
- ~~Serinin sayısal açık su tablosuyla noktasal karşılaştırma~~ yapıldı (8 Aralık): B4-70, P/D 1,0, yayımlanmış eğrinin noktalarıyla (Heliciel'in doğrulama sayfası, Bernitsas, Ray ve Kinley'den): K_T(0) 0,4547 (0,455), en yüksek verim 0,6946, J 0,842'de (0,695, 0,842), itki J 1,0618'de sıfır (1,062). `WageningenTests.TheB4_70MatchesThePublishedCurvesPoints`.

Durum: bitti. İtki düşüşü için yayımlanmış nicel bir yasa yine bulunamadı (Burrill ölçütü yalnız sınır verir; Gawn–Burrill serisinin ΔK_T bağıntıları erişilebilir değil). Madde katsayıları, verimi ve kavitasyon başlangıcını istiyor; hepsi yapıldı. %25'in ötesi bildirilir.

### Geçici hal (cht, ikinci adım)

Korunan nicelik artık entalpidir: H = ρc·T, akışkanın ρc'si birim alınır.

- Dinlenme dağılımı ρc·T − (1 − w₀)·T değerini alır; hareketli dağılımlar w·T·(1 + 3c·u) olarak kalır.
- Isı akısı yine −k·∇T'dir; iletkenlik hücre başına k = c_s²(τ − ½).
- Katının ısı sığası oranı `SolidHeatCapacityRatio` ile verilir. Dinlenme dağılımının pozitif kalması için oran en az ⅔ olmalıdır.

**Doğrulama** (`ASealedSolidAndFluidSettleAtTheirHeatCapacitiesMean`). Her yanı yalıtılmış iki katman: katı 1'de, akışkan 0'da başlar. R = 1, 3 ve 10 için ortak sıcaklık R/(R + 1)'e 5 basamakla oturur. Isı başlangıçtakiyle birebir aynı kalır. Kararlı hal sonuçları değişmedi.

**Kalan.** Analizin akış çözümüne ve dünyanın ısıl ağına bağlanma: parçanın akıştan aldığı ısı taşınım katsayısı. Bir de 3B çözücü.

### Analize bağlantı (cht, üçüncü adım)

Açık kafes yerine örtük kararlı hal. Havanın kafesteki yayınırlığı çok küçük; ısıl sınır tabakanın kurulması milyonlarca adım ister. Bu yüzden akış oturunca hız alanı dondurulur ve sıcaklık tek çözümle bulunur.

**Çözücü** (`Analysis/Cfd/SteadyHeat3D.cs`):

- ∇·(u·T) = ∇·(α∇T), akış ızgarasının hücrelerinde sonlu hacim; 7 noktalı yıldız.
- Taşınım Patankar'ın kuvvet yasası şemasıyla: a_nb = D·max(0, (1 − 0,1|P|)⁵) + max(−F, 0).
- Katıda kendi yayınırlığıyla iletim (yüzde harmonik ortalama); tutulan hücreler, altı yüz için sabit, yalıtılmış ya da çıkış.
- BiCGSTAB, Jacobi ön koşullu; çarpım ve kurulum katman katman paralel.

**Duvar yasası, iki ölçekli.** Analizin hücresi sınır tabakadan kalındır. Tutulan hücre ile açık hücre arasındaki her yüzden akış geçmez; iletkenliği şöyledir:

- Tabakanın uzunluğu: yüzey boyunca koşu `RunLength`. Duvar hücrelerinde û·∇s = 1, rüzgâr yönünden; havanın duvardan uzaklaşan bileşeni sayılmaz. Duvar dışından gelen hava 0'dan başlar (durma noktası, ön kenar).
- Dış hız: bir hücre dışarıdaki hücrenin yüzeye paralel hızı. Duvarın yanındaki hücreyi kafesin kendi kaymazlığı yavaşlatır.
- Tabaka y'den kalınsa hücreler onu çözer: y boyunca iletim α/y.
- İnceyse tabakanın kendisi: laminerde (Re_x < 5·10⁵) Pohlhausen h/ρc = 0,332·Re_x^(−½)·Pr^(−⅔)·U; türbülansta Colburn 0,0296·Re_x^(−0,2)·Pr^(−⅔)·U.
- Türbülanslı tabaka y'den kalınsa Launder–Spalding ısıl duvar fonksiyonu: u_τ log yasasından, T⁺ Jayatilleke'nin P'siyle; iletken alt tabaka y⁺ ≈ 12'ye kadar.

**Analizde** (`AnalysisRun.Air`, `AnalysisRun.Thermal`):

- Isı analizi açıksa, 3B hava akışının son karesi dondurulur. Topluluğu izleyen kutuda hız topluluğun çerçevesine alınır.
- Parçalar 1'de, zemin ve sabit yapının geri kalanı havanın sıcaklığında tutulur. Kutu yüzleri: havanın çıktığı yerde çıkış, girdiği yerde ortam.
- Her parçanın ısı çıkışı ıslak yüzlerine bölünür: h = ρc_p·q·dx/(dt·yüz sayısı). Hareketli, duran ve sabit parçaların hepsi alır.
- Isı analizi o parça için convection_h yerine bunu kullanır; doğal taşınımla Churchill'in karma taşınımıyla birleşir: h = (h_akış³ + h_doğal³)^⅓.
- Kayıt notu parçaların h değerlerini yazar.

**Doğrulama** (`SteadyHeatTests`, `AirHeatTests`):

- Blasius sınır tabakasında ısıtılmış düz levha, Pr = 1: yerel Nu_x 0,332·Re_x^½'ye %1 içinde. Levha ızgaranın yüzü olarak 19,74, tutulan hücre satırı ve duvar yasasıyla 19,90; Pohlhausen 19,94.
- Duvar yasasının kapalı biçimleri: alt tabakada α/y; y⁺ = 100'de u_τ/T⁺; alt tabaka sınırı y⁺ 12,17.
- Düz levhada koşu ön kenardan hücre hücre artar; çözülmemiş laminer tabakanın iletkenliği Pohlhausen'e birebir.
- Analizde 4 m/s rüzgârda standdaki 8520 motor (Ø8,5 mm): h 44 W/m²K; Hilpert'in silindiri 68. Yanındaki pil kendi h'sini (38,8) alır ve ısı analizi onu kullanır.
- Bağıntılar (`ForcedConvectionTests`): Churchill–Bernstein Re 2270'te Hilpert'e %10, Churchill–Ozoe levhası havada Pohlhausen'in %1,8 altında (Prandtl düzeltmesi); Whitaker durgun havada Nu 2. Biçim, dönüş ve akış yönü doğru bağıntıyı ve uzunluğu seçer.

**Sınır ve geçiş.** Bütçenin verdiği hücre parçanın dörtte biri kadarsa duvar yasası h'yi düşük verir (motor 44, Hilpert 68): kafesin duvar yanındaki hızı ve dondurulmuş izdeki ılık hava. Bu yüzden:

- Orta boyutu sekiz hücreden dar parça ağa biçim olarak sığmaz. h'si biçiminin bağıntısından gelir (`Analysis/Cfd/ForcedConvection.cs`):
  - silindir enine akışta Churchill–Bernstein, ekseni boyunca Churchill–Ozoe levhası; ikisinden büyüğü;
  - küre Whitaker;
  - en ince kenarı orta kenarın üçte birinden az olan blok levha, akış yönündeki boyuyla Churchill–Ozoe (Re 5·10⁵'ten sonra karışık tabaka);
  - öteki bloklar, akışa dik orta kenarı çaplı silindir (dünyanın kendi taşınımı gibi).
- Yaklaşma hızı parçanın yanındaki hücreden değil, önünden alınır: önce çevresindeki havanın yönü, sonra o doğrultuda parçanın yarı köşegeni artı bir buçuk çap ilerideki hücrelerin ortalaması; parçanın kendi hızına göre.
- Sekiz hücreyi aşan parçalarda duvar yasası kalır. Kayıt notu hangi parçanın bağıntıyla hesaplandığını yazar.
- Motorun h'si artık Churchill–Bernstein'dan geliyor; Hilpert'e %15 içinde.

## Ayrıntılı CFD ile yapının çift yönlü bağlanması {#fsi}

Durum: 2B bitti (16 Aralık), 3B `fsi-2`'de. Kanadın uç sehimi kıyasın iki katıydı; nedeni akış çözücüsünün köşeleriydi, aşağıda.

**Model** (`Analysis/Cfd/ElasticFlap2D.cs`, `Lbm2D.Tracked`):

- Kanadın hücreleri katıdır ve izlenir: akış, her akışkan hücresinin bağlantılarıyla kanada verdiği momentumu ayrı tutar.
- Her bağlama adımı üç iş yapar:
  1. Yükü sütun sütun toplar.
  2. Konsolu çözer: uçtan köke kesme ve moment, kökten dışa eğim ve sehim; EI·w'' = M, w(0) = w'(0) = 0.
  3. Bükülen alt ve üst yüzeyi bağlantıların duvar kesirleriyle akışa geri verir. Böylece hücreden küçük sehim de akışı değiştirir.
- Rijitlik 2B düzlem şekil değiştirmedeki plakanın değeridir: E·h³/(12(1 − ν²)).
- Bağlama isteğe bağlıdır ve adım adım ilerler; kanat yerine oturana dek tekrarlanır.

**Doğrulama** (`FsiTests`):

- Schäfer–Turek 2D-1 (Re 20), D 20 hücre: C_D 5,630 (kıyas 5,57–5,59), C_L 0,0101 (kıyas 0,0104–0,0110).
- Turek–Hron FSI1 (E 1,4 MPa, ν 0,4): silindir çapı 20 hücrede uç 0,708 mm, 40 hücrede 0,817 mm (kıyas 0,8209);
  kaldırma ikisinde 0,790 N/m (0,7638, +%3,5), sürükleme 14,386 ve 14,328 N/m (14,295).

**İki kat sehim neydi.** İlk sonuç 1,48 mm idi (kıyas 0,82). Bağımsız bir çözüm (aynı kanal, P2–P1 sonlu eleman, 5300 üçgen, aynı kiriş)
kıyası kendi başına verdi: uç 0,830 mm, kaldırma 0,765, sürükleme 14,287 N/m. Kıyas ve kiriş doğruydu; akış çözücüsü bükülmeye yarı tepki veriyordu.

- *Neden.* Duvarın yeri yalnız katı hücreye giden bağlantılara soruluyordu. Keskin bir köşeden geçen ama iki ucu da akışkan olan köşegen
  bağlantı açık kalıyor, akış köşenin içinden sızıyordu. Köşe tam iki hücrenin ortasındayken sızıntı simetriktir ve görünmez; rijit
  kanadın kıyası bu yüzden tutuyordu. Kanaldaki düz levha yarım hücre kayınca kaldırma sıfıra inecekken %59'u kalıyordu, bir adım sonra
  işaret değiştiriyordu. Ara değerleme yöntemi (Bouzidi, ikinci derece Bouzidi, TRT) bunu değiştirmiyor.
- *Düzeltme (`fsi-kose`).* Duvarın yeri akışkan–akışkan bağlantılara da sorulur. Köşeyi kesen bağlantı iki taraftan da duvardır; katının
  içinde kalan payı yarıma ulaşınca bütünüyle, azken o oranda. Bütünüyle kapatmak, köşeyi yalnız sıyıran bağlantıda fazla kaçıyordu.
  Duvardan dönüş merkezî doğrusal ara değerlemeyle (Ginzburg, Verhaeghe, d'Humières 2008): duvar nerede olursa olsun tek kural.
- *Kirişte.* Yük, yoğunluğu 1 olan akışkanın basıncı çıkarılarak toplanır: kapalı bir cismi itmez ama cismin bir parçasını iter. Akışın
  kanat boyunca sürüklemesi kanadı gerer (uç %5 daha az kalkar), yüzlerin sürtünmesi yarı kalınlıkla moment verir. Sehim, sütunların
  nokta yüklerinin kapalı çözümüyle bulunur.

**Rijit hal (CFD1).** Aynı geometride kanat rijit tutulur. Sonuç: sürükleme 14,371 N/m (kıyas 14,29, +%0,6), kaldırma 1,127 N/m (kıyas 1,119, +%0,75).

Akış tarafı, 4 hücre kalınlıktaki kanatla da doğru.

**Kalan.**

- 3B.
- Dünyadaki esnek gövdelere ve analize bağlanma.
- Zamanla değişen kıyaslar (FSI2 ve FSI3).

## Sünme ve viskoelastisite {#sunme}

Durum: kısmen (7 Aralık). Yasalar çekirdekte; FEM'de sünme yapıldı. Analize ve API'ye bağlanmadı.

**Model** (`Analysis/Fem/Creep.cs`):

- Norton–Bailey sünmesi: ε̇ = A·e^(−Q/RT)·σⁿ·tᵐ.
  - Sabit gerilmede kapalı biçim: ε = A·e^(−Q/RT)·σⁿ·t^(m+1)/(m+1).
  - Değişen gerilmede şekil değiştirme pekleşmesiyle adımlanır: hız, ulaşılan şekil değiştirmeye o gerilmenin varacağı andan alınır.
  - Sıcaklık bağımlılığı Arrhenius'la.
- Prony serisi: E(t) = E∞ + Σ Eᵢ·e^(−t/τᵢ). Simo'nun özyinelemeli adımı, adım içinde doğrusal giden şekil değiştirmeyi tam çözer.
  - Tek kollu hali Maxwell, bir yayın yanındaki tek kollu hali standart doğrusal katıdır.
  - Şekil değiştirme hızına bağlılık bu yolla gelir.
- Kelvin–Voigt ve Maxwell sünmesi kapalı biçimleriyle.

**Doğrulama** (`CreepTests`):

- 120 MPa'da 10 saat, 36 s'lik adımlarla: kapalı biçimle 12 basamak aynı.
- 80 MPa'ya düşüşten sonraki pekleşme elle hesapla aynı.
- Arrhenius oranı tanımıyla aynı.
- Maxwell gevşemesi 50 s'de σ₀·e^(−5) ile 10⁻⁶ içinde.
- Üç kollu seride sabit hızda gerilme kapalı biçimle 12 basamak aynı.

**Kalan.**

- Analizde ve API'de sünme (parçanın kayıttaki yükleri altında uzun süre).
- Malzeme kütüphanesine ölçülmüş sünme ve Prony katsayıları.
- Sıcaklığa bağlı yorulma.

### FEM'de sünme (sunme, ikinci adım)

**Model** (`Analysis/Fem/CreepFem.cs`). Başlangıç şekil değiştirmesi kancası Fizik oturumunun (`ElasticModel.InitialStrain`, `StiffnessRule`, `PointStress`):

- Rijitliğin her integrasyon noktasında sünme şekil değiştirmesi, noktanın von Mises gerilmesinde Norton–Bailey yasasıyla büyür. Eşdeğer sünme şekil değiştirmesi ε̄_c üzerinde şekil değiştirme sertleşmesi kullanılır.
- Yön Prandtl–Reuss: Δε_c = Δε̄_c·(3/2)·s/σ_vm; hacim değişmez.
- Sünme şekil değiştirmesi cisme başlangıç şekil değiştirmesi olarak geri verilir. Sonraki çözüm onu gerilmeden çıkarır; gerilmeler gevşer, yeniden dağılır ve yasanın kararlı haline oturur.
- Zamanda açık adım. Hiçbir nokta bir adımda elastik şekil değiştirmesinin onda birinden fazla sünmez. Rijitlik değişmediği için çarpanlanmış K her adımda yeniden kullanılır.
- Neden noktalarda: ikinci derece elemanda sünme eleman içinde sabit tutulunca, toplam şekil değiştirmenin eleman içinde değişen kısmı hiç gevşemedi. Kiriş kararlı profilin altına kaymayı sürdürdü (1e6 s'de %9 altında). Noktalarda tutulunca oturdu.

**Doğrulama** (`CreepFemTests`):

- Çekmede çubuk (Norton–Bailey, n 4,5, m −0,4, 50 MPa, 1 saat): her noktada sünme şekil değiştirmesi kapalı biçimle birebir; uç uzaması 171,658 µm, beklenen 171,658.
- Sabit momentli kiriş (n 5, 20 × 10 × 2 hücre, T10): dış satırın gerilmesi elastik doğrudan kararlı sünme profiline iner: σ(y) = M·y^(1/n)/I_n, I_n = 2b·(h/2)^(2 + 1/n)/(2 + 1/n). Elastikte 26,730 MPa (kiriş 26,730); sünmeden sonra 21,321 (kararlı 21,32). 2·10⁵ ile 10⁶ s arasında %0,1 değişir; kaymaz.

## Kırılma mekaniği {#kirilma-mekanigi}

Durum: kısmen (7 Aralık). Doğrusal elastik kırılma mekaniği çekirdekte; FEM'den J ve K, düz cephede; karma modda K_I, K_II ve K_III ayrı.

**Model** (`Analysis/Fem/Fracture.cs`):

- Gerilme şiddet çarpanı K_I = Y·σ·√(πa). Geometri çarpanları Tada, Paris ve Irwin'in el kitabından:
  - kenar çatlaklı şerit, çekmede (Tada'nın polinomu, a/b 0,6'ya dek);
  - ortası çatlak levha (Feddersen'in sekant düzeltmesi);
  - yarı düzlemde yüzey çatlağı (1,1215);
  - penny çatlak: 2σ·√(a/π).
- Enerji salım hızı G = K²/E'. Düzlem gerilmede E' = E, düzlem şekil değiştirmede E/(1 − ν²). Doğrusal elastik cisimde J = G.
- Kritik çatlak: K_I = K_IC eşitliğinden ikiye bölmeyle bulunur.
- Paris yasası, da/dN = C·ΔK^m. Çatlakla değişen Y için ln a üzerinde Simpson integrali; sabit Y için kapalı biçim.

**Doğrulama** (`FractureTests`):

- Tada tablosu: a/b 0,5'te 2,83, 0,3'te 1,66; sığ çatlakta 1,12.
- Feddersen: 2a/W 0,5'te √sec(π/4).
- 300 MPa'da, K_IC 50 MPa·√m olan çelikte kritik kenar çatlağı 6,730 mm; o derinlikte K_I = K_IC.
- Paris: 1 mm'den 10 mm'ye 801 149 çevrim, kapalı biçimle 9 basamak aynı. Sonlu şeritte Y büyüdüğü için çevrim sayısı daha az.

**Kalan.**

- FEM'den J-integrali ve çatlak ucunda K: ortak çözücüye bir kanca gerekir.
- Çatlak başlangıcının ve ilerlemesinin parçada gösterimi, hasar dağılımı.
- Malzeme kütüphanesine K_IC ve Paris katsayıları.

### FEM'den J ve K (kirilma-mekanigi, ikinci adım)

**Model** (`Analysis/Fem/CrackIntegral.cs`). Çözülmüş elastik cisimde düz bir çatlak cephesinin J-integrali, eşdeğer alan integraliyle (de Lorenzi 1982; Shih, Moran ve Nakamura 1986):

- J·∫q ds = ∫_V (σ_ij·∂u_i/∂x_k·d_k − W·d_j)·∂q/∂x_j dV. d çatlağın ilerleme yönü; W = ½σ:ε.
- q ağırlığı: cepheye `inner`'dan yakın düğümlerde 1, `outer`'a doğru doğrusal azalır, ötesinde 0. Düğümlerden şekil fonksiyonlarıyla aradeğerlenir; elemanları izlemesi gerekmez.
- Alanlar modelin kendisinden okunur (`ElasticModel.ElementFields`, Fizik oturumunun okuma yolu): yer değiştirme gradyanı, şekil değiştirme, gerilme; elemanın 14 noktalı kuralında. Paylaşılan çözücüye dokunulmadı.
- Doğrusal elastikte J = G, K_I = √(E'·J). Simetri düzleminde yarım model integralin yarısını taşır; `symmetric` ikiye katlar.

**Doğrulama** (`CrackIntegralTests`). Çekmede kenar çatlaklı şerit (yükseklik 2b), yarısı çatlak düzleminin üstünde modellendi: bağ bölgesi simetriyle tutuldu, çatlak yüzleri serbest, düzlem şekil değiştirme; 40 × 80 hücre, ikinci derece dörtyüzlüler.

- a/b 0,3: K 1,5957 MPa·√m, Tada 1,6115 (−%0,98).
- a/b 0,5: K 3,5025, Tada 3,5423 (−%1,12).
- İki ayrı alan (2–6 ve 3–10 hücre) aynı J'yi verir: fark %0,01'in altında.

**Kalan.**

- Karma mod (K_II, K_III) için etkileşim integrali; eğri cephe boyunca yerel J.
- Analizde bir parçanın çatlağının tanımlanması, ağın çatlağa göre açılması ve API'de sunulması.
- Çatlak başlangıcının ve ilerlemesinin parçada gösterimi, hasar dağılımı.
- Malzeme kütüphanesine K_IC ve Paris katsayıları.

### Karma mod (kirilma-mekanigi, üçüncü adım)

**Model** (`CrackIntegral.StressIntensities`). J iki modu ayırmaz: J = (K_I² + K_II²)/E'. Ayırmak için etkileşim integrali (Yau, Wang ve Corten 1980; Shih ve Asaro 1988):

- Cismin alanına birim K'lı bir yardımcı uç alanı eklenir: Williams'ın mod I, sonra mod II alanı. Gerilme ve ∂u/∂x₁ kapalı biçimde.
- I = ∫_V (σ_ij·u^yrd_i,1 + σ^yrd_ij·u_i,1 − σ^yrd_ik·ε_ik·δ_1j)·q,j dV. J ile aynı alan ve aynı q ağırlığı.
- Cephenin kendi eksenlerinde: 1 ilerleme yönü, 2 çatlak düzleminden dışarı, 3 cephe boyunca. Cismin gerilmesi ve yer değiştirme gradyanı bu eksenlere döndürülür.
- K = E'/2·I. E' düzlem şekil değiştirmede E/(1 − ν²).
- K_II'nin işareti: front × growth yönündeki yüz, öbürüne göre ilerleme yönünde kayıyorsa artı.

**Doğrulama** (`CrackIntegralTests`). Testlerde çatlak, kutu ağında y = 0 düzleminde uçun gerisindeki düğümler ikilenerek açılır; düzlemin altındaki elemanlar kopyaları alır.

- Kenarları Williams alanına göre yer değiştirilmiş çatlaklı kare (2 × 2 m, 40 × 40 hücre, T10, düzlem şekil değiştirme). İç kısım çözülür, K'lar geri okunur:

| Verilen K_I, K_II (MPa·√m) | Okunan K_I | Okunan K_II |
|---|---|---|
| 1, 0 | 1,0044 | −0,0007 |
| 0, 1 | −0,0010 | 1,0044 |
| 1, 0,5 | 1,0039 | 0,5015 |

  İki ayrı alan (2–6 ve 3–9 hücre) dört basamak aynı.
- Çekmede kenar çatlaklı şeridin tamamı (a/b 0,5, simetri kullanılmadan): K_I 3,4960 MPa·√m, Tada 3,5423 (−%1,3). J'den 3,5035 (fark %0,2). K_II 0,002, K_I'in binde biri.

**Kalan.**

- K_III (yırtılma modu): 7 Aralık'ta yapıldı. `CrackIntegral.StressIntensitiesAll` üç modu birden verir; mod III'ün yardımcı alanı Williams'ın düzlem dışı alanı (u3 = 2/μ·√(r/2π)·sin(θ/2)), K_III = μ·I. Doğrulama (`ACrackedSquareTornAsWilliamsFieldGivesItsKIIIBack`): kenarları bu alana göre çatlak boyunca kaydırılan karede düzlem içi her yerde tutulur, içte u3 Laplace'tan bulunur (yüzlerin kesmesini tutulan düzlem içi bileşenler alır); K_III 1,0024 ve −0,6014 (verilen 1 ve −0,6), iki alan aynı, K_I ve K_II sıfır.
- Eğri cephe boyunca yerel J ve K.
- Analizde bir parçanın çatlağının tanımlanması, ağın çatlağa göre açılması ve API'de sunulması.
- Çatlak başlangıcının ve ilerlemesinin parçada gösterimi, hasar dağılımı.
- Malzeme kütüphanesine K_IC ve Paris katsayıları.

## Topoloji optimizasyonu {#topoloji}

Durum: kısmen (6 Aralık). 2B SIMP yayımlanmış kıyasla birebir; 3B SIMP (top3d) yapıldı.

**Model** (`Analysis/Fem/Topology.cs`, `Simp2D`). Andreassen, Clausen, Schevenels, Lazarov ve Sigmund'un 88 satırlık kodu (2011); kökü Sigmund'un 2001'deki 99 satırı:

- Birim, iki doğrusal, düzlem gerilme elemanları. Rijitlik E_min + xᵖ·(E₀ − E_min).
- Uyum c = UᵀKU ve duyarlılığı.
- Süzgeç: Sigmund'un duyarlılık süzgeci ya da Bruns ve Tortorelli'nin yoğunluk süzgeci, r_min yarıçaplı koni üzerinde.
- Optimallik ölçütü güncellemesi: adım 0,2; hacim çarpanı ikiye bölmeyle. Yoğunluklardan hiçbiri 0,01'den fazla oynamayınca durur.
- Çözücü: genel rijitliğin bant Cholesky ayrışımı.

**API.** `analysis.topology`: dikdörtgen bir alan, yükler, mesnetler, istenen hacim → yoğunluk haritası.

**Doğrulama** (`TopologyTests`). Andreassen ve diğ. 2011, Şekil 3: MBB kirişinin yarısı, 60×20 eleman, hacim 0,5, p 3, r_min 2,4.

| Süzgeç | Sonuç | Yayımlanmış | Yineleme |
|---|---|---|---|
| Duyarlılık | c 216,81 | 216,81 | 106 |
| Yoğunluk | c 233,71 | 233,71 | 144 |

Ayrıca:

- Eleman rijitliği simetrik; katı öteleme şekil değiştirmesizdir.
- API'den kurulan konsol, yükün doğrultusuna göre ayna simetrik çıkar.

**Kalan.**

- 3B ve projenin parçalarının kendi FEM ağında optimizasyon.
- Sonucun parçaya dönüştürülmesi (eşik, yüzey).
- Uygulamada görünüm.

### 3B (topoloji, ikinci adım)

**Model** (`Analysis/Fem/Topology3D.cs`, `Simp3D`). Liu ve Tovar'ın 169 satırlık kodu (top3d, 2014); `Simp2D`'nin adımları üçüncü eksende:

- Birim, üç doğrusal altıyüzlüler; rijitlik 2 × 2 × 2 Gauss noktasıyla.
- Süzgeç konisi üç boyutta; duyarlılık ya da yoğunluk süzgeci, optimallik ölçütü, adım 0,2.
- Düğümler z en hızlı, x en yavaş numaralanır: x uzun kenarsa bant en dardır. Çözücü bant Cholesky.

**API.** `analysis.topology`'ye `nelz`: 2 ve üstü kutu demektir. Yük ve mesnetlerde `z`, `fz`, `fix`'te z. `preset: mbb` kutuda bütün derinlik boyunca.

**Doğrulama** (`Topology3DTests`, `TopologyTests`):

- Eleman rijitliği simetrik; düzgün şekil değiştirmede enerji tam ½(λ + 2μ); katı öteleme enerjisiz.
- MBB kirişinin yarısı iki eleman kalınlığında levha (orta düzlem simetriyle z'de tutulu, serbest yüzler düzlem gerilmede): birim kalınlıkta uyum 214,54; yayımlanmış 2B değer 216,81 (−%1,0; süzgecin konisi kalınlık boyunca da uzanıyor). Hacim 0,5000.
- Orta düzleminden yüklenen 24 × 8 × 6 konsol, o düzleme göre ayna simetrik çıkar (fark 1,7·10⁻⁶).
- API'den kurulan MBB kutusu (30 × 10 × 2): hacim 0,5, katmanlar aynı.

**Kalan.**

- Uygulamada görünüm.

### Parçanın kendi ağında (topoloji, üçüncü adım)

**Model** (`Analysis/Fem/ElasticModel.Topology.cs`, `ElasticModel.OptimiseTopology`; dayanım analizinin `topology` türü). Dayanım analizinin ikinci derece dörtyüzlüleri (T10) üzerinde, `Simp3D`'nin adımları:

- Her elemanın rijitliği E_min + x̄ᵖ·(E₀ − E_min); E_min malzemeninkinin binde biri, p 3.
- Yoğunluk süzgeci, elemanların ortalarının r yarıçaplı konisi üzerinde, komşuların hacimleriyle ağırlıklı (eşit olmayan elemanlar oldukları gibi sayılır). r varsayılan olarak 1,5 eleman boyu.
- Yumuşatılmış Heaviside izdüşümü (Wang, Lazarov ve Sigmund 2011), 0,5'te; dikliği β 1'den 16'ya, tasarım her oturduğunda (en geç 25 yinelemede bir) iki katına çıkar. Süzgeç tek başına bir süzgeç yarıçapı genişliğinde gri bir kuşak bırakır.
- Duyarlılık izdüşümden ve süzgeçten geri geçer; optimallik ölçütü güncellemesi, adım 0,2 (β 4'ün üstünde 0,2·4/β), hacim ikiye bölmeyle tutulur. β 16'da 0,2'lik adım elemanları basamağın iki yanına atıyor, uyum her iki yinelemede bir ±%3 sallanıyordu; küçülen adımla son on yinelemede %0,3.
- Sabitlenen ve yüklenen yüzlerin elemanları ve korunan yüzler katı kalır.
- Sonuç parçası: en yoğun elemanlar, yoğunlukların doldurduğu hacim kadar; yüzeyleri, katı bir elemanla boş biri ya da dış arasındaki yüzlerdir. Yüzey Taubin düzgünleştirmesinden geçer (hacmini korur); parçanın kendi yüzeyindeki noktalar yerinde kalır, dış yüzler düz kalır.

**Neden elemanların kendisi.** Yoğunlukların düğümlerdeki ortalamasının 0,5 yüzeyi daha düzgündür, ama bir eleman kalınlığındaki her şeyi aşındırır. Konsolun uç levhası ince bir boyuna asılı kaldı ve yoğunlukların dediğinin 46 katı eğildi. Elemanların kendisi, çözülen tasarımın aynısıdır.

**Doğrulama** (`TopologyPartTests`). 60 × 7,5 × 20 mm çelik konsol, bir ucu sabit, öbür ucu aşağı itiliyor, hacim %40:

- Izgara SIMP (top3d) aynı kutuda iki ağda: tüm kutunun uyumunun 3,670 ve 3,541 katı. Kaba altıyüzlüler eğilmede serttir (üç eleman kalınlığında), bu yüzden değer ağ inceldikçe düşer; birinci dereceden ötedeğerlemesi 3,411. Parçanın kendi ağında (3456 T10, izdüşümsüz) 3,301: ötedeğerlemenin %3,2 altında.
- Dayanım analizi olarak: yoğunluklar hacmin %40,0'ını doldurur; parça kutunun %39,1'i, kapalı ve dışa bakar.
- Parça aynı yükle yeniden çözülür: ucu tüm kutunun 2,46 katı gider; yoğunlukların uyumu 2,27 kat diyordu.

## Kompozit ve çok katmanlı malzemeler {#kompozit}

Durum: kısmen (7 Aralık). Klasik laminat teorisi; mod I (kohezif DCB), mod II (kohezif ENF) ve karma mod (kohezif MMB, Benzeggagh–Kenane) katman ayrılması yapıldı. FEM'e bağlanma kaldı.

**Model** (`Analysis/Fem/Laminate.cs`). Katman sayısı ve açılar serbest:

- Her katmanın indirgenmiş rijitliği Q ve laminat eksenlerine döndürülmüş hali Q̄(θ).
- Laminatın A, B ve D matrisleri.
- Kuvvet ve moment bileşkeleri altında orta düzlem şekil değiştirmeleri ve eğrilikleri.
- Her katmanın alt ve üst yüzünde, kendi malzeme eksenlerinde gerilmeleri.
- Kırılma ölçütleri:
  - Tsai–Wu, F12 = −½√(F11·F22) ile; yük katsayısı da verilir.
  - Hashin'in dört biçimi: lif çekme ve basma, matris çekme ve basma.
- İlk kırılan katman ve onun yük katsayısı.

**Doğrulama** (`LaminateTests`):

- Kaw, Mechanics of Composite Materials (2. baskı), grafit/epoksi katman:
  - Örnek 2.6: Q11 181,8, Q12 2,897, Q22 10,35, Q66 7,17 GPa.
  - Örnek 2.7: 60°'de Q̄ 23,65 / 32,46 / 20,05 / 109,4 / 54,19 / 36,74 GPa; dört basamak aynı.
- Kapalı biçimler:
  - simetrik laminatta B = 0;
  - ters simetrik [0/90]'da B11 = (Q22 − Q11)·t²/2 = −B22;
  - [0/±45/90]s düzlem içinde izotroptur: A11 = A22, A66 = (A11 − A12)/2, A16 = A26 = 0.
- Kırılma ölçütleri katmanı kendi dayanımlarında kırar. [0/90]s laminat çekildiğinde ilk 90°'lik katmanın matrisi kırılır; bu Y_t'de olur.

**Kalan.**

- Katman ayrılması: katmanlar arası gerilme, kohezif ara yüz.
- FEM'de kabuk elemanı olarak kullanılması.
- Malzeme kütüphanesine kompozit katmanlar; API.

### Katman ayrılması (kompozit, ikinci adım)

**Model** (`Analysis/Fem/Delamination.cs`, `CohesiveDcb`). Kohezif bölgeyle katman ayrılması, mod I çift konsol kirişte (DCB, ASTM D5528):

- Kalınlığı h, genişliği b olan iki kol, a₀ başlangıç çatlağının ötesinde aralarındaki düzlemden yapışık; uçlarından açılır. Simetriden tek kol modellenir: ara yüzün üstünde Hermite elemanlı Euler–Bernoulli kirişi.
- Ara yüz iki doğrulu çekme–ayrılma yasası taşır (Alfano ve Crisfield 2001; Camanho ve Dávila 2002): σ_max'a kadar K₀ rijitliği, sonra δ_f = 2·G_c/σ_max'ta sıfıra doğrusal yumuşama; birim alan başına G_c yutar.
- Hasar geri dönmez; kapanmada temas cezası kalır.
- Uçlar adım adım açılır (yer değiştirme denetimi, ara yüzün sekant rijitliğiyle yineleme). Her açıklıkta kuvvet, çatlak boyu (ara yüzün tamamen koptuğu yer) ve yutulan enerji çıkar.

**Doğrulama** (`DelaminationTests`). Karbon/epoksi: E₁₁ 150 GPa, kollar 1,98 mm, 20 mm genişlik, a₀ 55 mm, G_c 352 J/m², σ_max 30 MPa, 600 eleman.

- Çatlak ilerlerken kuvvet LEFM'in P = √(⅔)·(b·G_c)^¾·(EI)^¼/√δ eğrisine %0,3 içinde (δ 4,5–12 mm, çatlak 56→94 mm).
- Tepe 63,2 N; kendi açıklığında aynı eğrinin üstünde. a₀ için LEFM yükü 67,2 N; kohezif bölge kökü yumuşattığı için çatlak etkin olarak 3,5 mm uzun (düzeltilmiş kiriş teorisinin dediği gibi).
- Ara yüzün yuttuğu enerji açılan alanın G_c katının %3,4 üstünde: çatlağın önündeki kısmen harcanmış süreç bölgesi.
- Kollara yapılan iş, kolların tuttuğu ½·P·δ ile yutulanın toplamına %0,2 içinde eşit.

**Kalan.**

- Mod II (ENF) ve karma mod (Benzeggagh–Kenane ölçütü).
- Laminat FEM'inde (kabuk ya da katı) katmanlar arasında kohezif ara yüz.
- FEM'de kabuk elemanı; malzeme kütüphanesine kompozit katmanlar; API.

### Mod II katman ayrılması (kompozit, üçüncü adım)

**Model** (`Analysis/Fem/DelaminationEnf.cs`, `CohesiveEnf`). Uçtan çentikli eğilme deneyi (ENF, ASTM D7905):

- İki kollu kiriş; a₀ başlangıç çatlağı bir mesnetten içeri uzanır. 2L açıklıklı mesnetlere oturur, ortadan aşağı itilir.
- İki kol da modellenir: Euler–Bernoulli kirişi, düğümde u, w, w'. Ara yüz s = u_üst − u_alt + h/2·(w'_üst + w'_alt) kadar kayar.
- Kaymada iki doğrulu yasa (τ_max, G_IIc; DCB'deki mod I yasasının aynısı), geri dönmez.
- Ara yüzün dik yönünde ceza kolları birlikte tutar. Başlangıç çatlağında yalnız bastırmaya karşı: orada kollar serbestçe kayar.
- Ortası adım adım itilir (yer değiştirme denetimi, sekant yinelemesi). Her adımda kuvvet, çatlak boyu ve yutulan enerji çıkar.
- LEFM kapalı biçimleri (ASTM D7905, kiriş teorisi):
  - esneklik C = (2L³ + 3a³)/(8·E·b·h³);
  - G_II = 9a²P²/(16·E·b²·h³), dolayısıyla P_c = 4b/(3a)·√(E·h³·G_IIc).
- Yer değiştirme denetiminde ilerleme a > L/∛3 ≈ 0,69·L'de kararlı; deney bu yüzden a₀ = 0,75·L ile kuruldu.

**Doğrulama** (`DelaminationEnfTests`). Karbon/epoksi kollar: E₁₁ 150 GPa, 1,98 mm, 20 mm genişlik; açıklık 200 mm, a₀ 75 mm; G_IIc 800 J/m², τ_max 60 MPa; 400 eleman.

- Başlangıç rijitliği 56 886 N/m, kiriş teorisi 57 048 (−%0,3).
- Tepe 325,06 N; kendi sehiminde LEFM eğrisinde 324,19. a₀ için LEFM yükü 343,16 N; mod I'deki gibi kohezif bölge kökü yumuşatıyor (0,95).
- Çatlak 82→93 mm ilerlerken kuvvet LEFM eğrisine %0,4 içinde.
- Bu aralıkta ara yüzün yuttuğu 172,59 mJ; G_IIc·b·Δa 171,10 mJ (%0,9).
- Yapılan iş 1226,13 mJ, kirişin tuttuğu ile yutulanın toplamı 1224,52 mJ.

**Kalan.**

- Karma mod: aşağıdaki dördüncü adımda yapıldı.
- Laminat FEM'inde (kabuk ya da katı) katmanlar arasında kohezif ara yüz.
- FEM'de kabuk elemanı; malzeme kütüphanesine kompozit katmanlar; API.

### Karma mod katman ayrılması (kompozit, dördüncü adım)

**Model** (`Analysis/Fem/DelaminationMmb.cs`, `CohesiveMmb`). Karma modlu eğilme deneyi (MMB, ASTM D6671; Reeder ve Crews 1990):

- ENF'nin iki kollu kirişi. Çatlak bir uçtan içeri uzanır; alt kol 2L açıklıklı mesnetlere oturur.
- Yük rijit bir kaldıraçla gelir:
  - menteşe üst kolu çatlak ucunda P·c/L ile yukarı çeker;
  - kaldıracın semeri ortadan P·(c + L)/L ile aşağı iter;
  - c, semerden yükün uygulandığı uca olan uzunluk.
- Kaldıracın boyu mod karışımını belirler ve bu karışım çatlak boyundan da yükten de bağımsızdır:
  G_II/G = 3(c + L)²/(4(3c − L)² + 3(c + L)²), c ≥ L/3. c = L/3'te karışım saf mod II'dir: ENF, semerde 4P/3.
- Kaldıracın ucu adım adım aşağı indirilir. Uç yer değiştirmesi δ = (c + L)/L·(−w_semer) + c/L·w_menteşe tam tutulur:
  sekant sistemi K·x = g çözülür, P = δ/(gᵀx).
- Ara yüzde Camanho ve Dávila'nın (2002) karma mod iki doğrulu yasası:
  - iki yönde aynı ceza katsayısı K;
  - açılma ile kayma birlikte δ_m = √(⟨δ_n⟩² + δ_s²); mod II payı B = δ_s²/δ_m²;
  - başlangıç δ₀ = √(δ₀,I² + (δ₀,II² − δ₀,I²)·B^η);
  - tokluk Benzeggagh ve Kenane'nin (1996) ölçütü: G_c = G_Ic + (G_IIc − G_Ic)·B^η;
  - hasar geri dönmez; bastırmada ceza kalır.
- Kayma dayanımı varsayılan olarak τ₀ = σ₀·√(G_IIc/G_Ic) (Turon, Camanho, Costa ve Renart 2010). Tek ceza katsayısıyla
  yasanın tutarlı kaldığı dayanım budur: ara yüz, kırılma mekaniğinin verdiği mod payında kopar.
  - Bağımsız seçilmiş 30/60 MPa ile yük %6,5 yüksek çıktı; kopan bölgedeki mod payı 0,61 idi, olması gereken 0,5.
- Bir noktanın mod payı tam koptuğu anda dondurulur. Sonrasında kolları serbestçe açılır, nokta yeniden tutmaz.
- Yutulan enerji, ara yüz çekmelerinin açılmada ve kaymada yaptığı işten, sekantta geri verilecek kısım çıkarılarak
  hesaplanır. G_c(B) kayıt hesabı ancak mod payı sabitken geçerli; işten giden hesap her yolda doğru.
- LEFM kapalı biçimleri (kiriş teorisi):
  - G = P²·a²·k/(b²·h³·E), k = 3(3c − L)²/(4L²) + 9(c + L)²/(16L²);
  - esneklik C = ((c + L)²·L/4 + 2a³·k/3)/(E·b·h³);
  - kritik yük P_c = b/a·√(E·h³·G_c(B)/k);
  - yer değiştirme denetiminde a > ∛(3(c + L)²L/(16k)) iken kararlı.

**Doğrulama** (`DelaminationMmbTests`).

Kurulum: ENF'nin karbon/epoksi kolları (E₁₁ 150 GPa, 1,98 mm, 20 mm); açıklık 200 mm, a₀ 70 mm; G_Ic 352, G_IIc 800 J/m², η 2;
σ₀ 30 MPa; 400 eleman.

| B (kaldıraç) | c (mm) | Başlangıç rijitliği / kiriş teorisi | Büyürken P / LEFM | Yutulan / G_c·b·Δa | Kaymanın işteki payı |
|---|---|---|---|---|---|
| 0,2 | 215,47 | 0,983 | 1,013–1,014 | 1,017 | 0,1994 |
| 0,5 | 87,44 | 0,991 | 0,999–1,002 | 1,001 | 0,4998 |
| 0,8 | 55,82 | 0,995 | 0,992–0,999 | 0,986 | 0,8010 |

- Büyüme aralığı çatlağın 75→95 mm ilerlediği bölüm.
- Yapılan iş, kirişin tuttuğu ile yutulanın toplamına üç durumda da %0,13 içinde eşit.
- Tepe, a₀ için LEFM yükünün 0,94–0,96'sı. Mod I'de ve mod II'de olduğu gibi bunu kohezif bölgenin yumuşak kökü veriyor.
- c = L/3'te esneklik ve kritik yük ENF'ninkiyle 10⁻¹² içinde aynı.

**Kalan.**

- Laminat FEM'inde (kabuk ya da katı) katmanlar arasında kohezif ara yüz.
- Kabuk elemanı; malzeme kütüphanesine kompozit katmanlar ve ara yüz toklukları; API.

### Biçimi verilmiş kanatla ayırıcı sınama (fsi)

Kanada yapı çözülmeden konsolun uç yükü biçimi verilir, kaldırmanın nasıl düştüğü bağımsız sonlu eleman çözümüyle karşılaştırılır
(silindir çapı 20 hücre, kaldırma N/m):

| Uç sehimi | Sonlu eleman | Önceki | Şimdi |
|---|---|---|---|
| 0 | 1,117 | 1,127 | 1,127 |
| 0,82 mm (0,16 hücre) | 0,767 | 0,948 | 0,743 |
| 1,64 mm | 0,394 | 0,773 | 0,457 |
| 2,40 mm (0,48 hücre) | 0,054 | 0,608 | 0,218 |
| 2,60 mm (hücreler değişti) | −0,037 | −0,531 | −0,232 |
| 5 mm (1 hücre) | −1,103 | −1,080 | −1,099 |

Bir hücrelik sehimde önce de doğruydu, çünkü köşe yine iki hücrenin ortasına geliyordu. Hücrelerin el değiştirdiği yarım hücrede kalan
sıçrama ağla küçülür. Sınama: `FsiTests.ABentBarMovesTheLiftAsFiniteElementsSay` ve `APlateMovedByPartOfACellMovesTheFlowAsFar`.

## Render simülasyonunun gelişimi {#r-simulasyon}

Durum: onaylandı (7 Aralık), yapıldı. Doğrulama: `DenseRecordTests` (pencere, 1 ms adımlı tam koşuyla bit bit aynı), `CheckpointTests` (sürdürülen render kesintisizle bit bit aynı; başka dünyanın ara kaydı reddedilir), `SharedStressTests` (FEM anları tek çekirdek ve çok çekirdekte bit bit aynı). Akış kareleri ayrıca dağıtılmadı: rüzgâr tünelinin her karesi `Lbm3D`'de zaten bütün çekirdekleri kullanıyor (z dilimleri), zamanla ilerleyen havada da her kare bir öncekinden başlıyor. FEM'de anlar, ayrıştırılmış rijitlikle doğrudan çözülüyor (önceden ilk an eşlenik gradyanla çözülüyordu).

**Neden düz değil.** Analizin kanalları sabit hızda kaydedilir (`OutputRate`); zaman örnek sırasından çıkar. FFT, belirsizlik bandı (Monte Carlo zarfı) ve adım denetimi buna dayanır. Kanalların hızı olay anında değişirse üçü de bozulur.

**1. Olay anlarında sıklaşan kayıt.** Ana kanallar sabit hızda kalır. Yanına zaman damgalı bir "yoğun kayıt" eklenir:

- Bir çarpışma ya da arıza olayı geldiğinde, sonraki pencere (öntanım 50 ms) adımın k'da biri ile (öntanım 10) ilerletilir.
- Seçili kanallar her alt adımda kendi zamanlarıyla ayrı bir listeye yazılır.
- Olaydan önceki an, son olaydan bu yana tutulan halka arabelleğin son karesinden gelir. Geri sarmak gerekmez.
- Grafikler ve video yoğun kaydı ana kanalın üstüne zamanıyla çizer.
- FFT ve belirsizlik bandı yalnız ana kanalları okur.

**2. Uzun render'da ara kayıt ve kaldığı yerden sürdürme.** İki yol:

- (a) Tam durum kaydı. Fizik, devre, mikrodenetleyici, sıvı, ısı ve kablo durumunun bit bit yazılması gerekir. Bu, taşınan gercek-checkpoint maddesine bağlıdır.
- (b) Belirlenimli yeniden koşu. Kaydın kendisi (kanallar, olaylar, alan kareleri) belirli aralıklarla diske yazılır. Sürdürmede dünya aynı tohumla kayıt anına dek kayıtsız ve hızlı modda yeniden koşulur, ardından kayda eklenir. Simülasyon belirlenimli olduğu için (altın izler bunu korur) sonuç aynıdır. Kazanç, kayıtların ve analizlerin yeniden yapılmamasıdır; adımlar yeniden atılır.

Önerim (b), (a) gelince ona geçmek. Sürdürme, ara kayıt dosyasının dünyanın ve ayarların özeti tutmuyorsa reddedilir.

**3. Gerilme ve akış çözümlerinin çekirdeklere dağılması.** FEM anları ve akış kareleri birbirinden bağımsızdır; deney toplu koşusu gibi çekirdeklere dağıtılır. Sonuçlar sırayla birleştirilir; sonuç, tek çekirdekteki koşuyla bit bit aynı kalmalı.

**Doğrulama planı.**

- Yoğun kayıtta, olay penceresinin içindeki değerler 1/k adımlı tam koşununkilerle bit bit aynı.
- Sürdürülen render'ın kanalları, kesintisiz render'ınkilerle bit bit aynı.
- Dağıtılmış FEM ve akış, tek çekirdektekiyle aynı.
