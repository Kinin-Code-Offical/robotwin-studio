# 0.14'ün kalanı: yeni yüzeyli işler (Test ve API oturumu)

7 Aralık 2026. Kullanıcının kararıyla 0.14'te hiçbir madde 0.15'e taşınmıyor. Bu belge, Test ve API oturumunun
maddelerinden arayüz ya da yeni bir API yüzeyi açanları topluyor; her biri için kod, onaydan sonra yazılır.
Panel tarafı Ana oturumun; çekirdek ve API bu oturumun. Her bölümde doğrulama kapalı biçime ya da yayımlanmış değere
karşı.

Yalnız çekirdekte kalan kısımlar zaten yapıldı ya da yapılıyor (yol haritası notlarında):
buyuk-veri, sentetik-veri, analiz-katmanlari-kalan, deney-karsilastirma, kaynak-yonetimi, e-radyo-engel, doğrusal rulman
ömrü, vidalı bağlantıda çekme/kesme ayrımı, Dirlik ve Engelmaier çekirdeği, K_III.

## 1. Parçada çatlak (kirilma-mekanigi) {#k-catlak}

**Durum (7 Aralık): çekirdek ve API yapıldı.** `PartCrack` (Analysis/Studies): parça, çatlak düzlemi z = 0 ve cephe x olacak biçimde döndürülür; ağın ızgarası çatlak düzleminden ve cepheden geçer (`TetMesh.FromSolid`'in yeni aşırı yüklemesi), cephenin çevresinde y ve z'de incelir; ağ düzlemde cephenin arkasında açılır (`TetMesh.SplitAlong`). K_I, K_II, K_III etkileşim integralinden, J alan integralinden, cephe boyunca ortalama. Paris için parça altı çatlak boyunda daha çözülür, K(a) log–log aradeğerlenir, da/dN = C·ΔK^m K_max = K_IC olana dek integrallenir; ΔK_th altında büyüme yok. Malzemede `FractureToughness`, `ParisC`, `ParisM`, `ThresholdDeltaK`; değerler yalnız kaynağıyla: 6061-T6 K_IC 29 MPa·√m (ASM Vol. 2), PMMA 1,0 ve cam 0,75 (Ashby ve Jones, Tablo 13.1), ferrit–perlit çelik Paris C 6,89·10⁻¹², m 3,0, ΔK_th 6 MPa·√m (Barsom ve Rolfe). Tasarımdan fark: çatlak bir kenar (yüzeyden açılan, boydan boya düz cepheli) çatlak; yüzey çatlağı (eğri cephe) kirilma-mekanigi'nin eğri cephe işiyle gelecek. 17 Aralık: geldi (`kirilma-mekanigi-2`, `SurfaceCrack`): yarı eliptik cephe ağa uydurulur, J cephe boyunca eğri cephe alan integraliyle; çekilen plakada Newman–Raju'ya her 10°'de %4 içinde. Doğrulama (`PartCrackTests`): kenetli tabanlı, çekilen 6 × 40 × 200 mm şeritte a 8 ve 12 mm'de K_I Tada'ya +%1,7 ve +%2,2, K_II ve K_III K_I'in binde biri, J'den K %2,7 içinde; şerit döndürülünce K aynı (22,0972 MPa·√m); 4 mm'den 0–100 MPa çevrimde Paris ömrü Tada'nın K'sıyla kapalı integrale −%9,5, kritik boy −%1,5.

**Bugün.** Çekirdekte J, K_I, K_II, K_III (etkileşim integrali) ve kohezif katman ayrılması var; yalnız kutu ağında,
testlerde kesilen çatlakla. Parça çalışmasında çatlak yok; malzemede kırılma tokluğu yok.

**Malzeme.** `StructuralMaterial`'a isteğe bağlı alanlar, yalnız kaynağıyla:

| Alan | Birim |
|---|---|
| `FractureToughness` (K_IC) | Pa·√m |
| `ParisC`, `ParisM` (da/dN = C·ΔK^m) | m/çevrim, (Pa·√m)^m |
| `ThresholdDeltaK` (ΔK_th) | Pa·√m |

- Önerilen ilk değerler: 6061-T6 ve 7075-T6 alüminyum, 4340 çelik (ASM Handbook Vol. 19); PLA ve ABS için yayımlanmış K_IC
  (kaynak bulunursa).
- Kaynağı bulunmayanlar boş kalır.

**Parça çalışması.** "Bileşen ekle" ile **Çatlak**:

- Yüzeyde bir nokta, çatlak düzleminin normali, cephe doğrultusu, boy (kenar çatlağı) ya da derinlik (yüzey çatlağı).
- Çekirdek ağı çatlakta açar: düzleme bir eleman boyundan yakın düğümler düzleme taşınır, düzlemin iki yanındaki elemanlar
  düğümleri ayırır (testlerdeki kesmenin genel hâli).
- Sonuç: K_I, K_II, K_III, J; K_eq/K_IC emniyeti; Paris ile verilen yük çevriminde çatlağın büyüme eğrisi ve kritik boya
  kadar çevrim sayısı.
- Panel: çatlak çizgisi parçanın üstünde; sonuçta K değerleri ve emniyet; ömür eğrisi.

**API.** `part.crack {object?, fixed, load, force, material?, element_size?, crack: {point mm, normal, front, length_mm}, cycles?: {delta_force}}`
→ `{k_i, k_ii, k_iii (MPa·√m), j, k_ic, safety, growth?: [{cycles, length_mm}], cycles_to_failure?}`.

**Doğrulama.**

- Çekmede kenar çatlaklı şerit: Tada'ya %2 içinde (ağ uyduğunda).
- Merkez çatlaklı levha: K_I = σ·√(πa)·√(sec(πa/W)).
- Paris'in kapalı biçimi: merkez çatlakta N = ∫ da / (C·(Δσ√(πa))^m).

## 2. Laminat ve kompozit (kompozit) {#k-laminat}

**Durum (7 Aralık): klasik laminat API'si ve katman kütüphanesi yapıldı.** `part.laminate`: katmanlar alttan üste (kütüphane katmanı ya da değerleriyle verilen), ABD, orta düzlem şekil değiştirmesi ve eğrilikleri, her katmanın malzeme eksenlerinde gerilmesi, Tsai-Wu ve Hashin göstergeleri, ilk katman kırılması ve o andaki bileşke kuvvetler. Kütüphane: Tsai ve Hahn Tablo 1.4'ten T300/5208, AS/3501, Scotchply 1002. Doğrulama (`PartLaminateTests`): [0/90]s T300/5208'in A11, A12, A66, D11, D22'si Q'lardan elle hesapla aynı (48039,3 N/mm, 1448,46, 3585,00; 1670,6 N·mm, 331,0), B sıfır; tek yönlü Scotchply'de ilk katman X_t'de (5,3100 kat, Tsai-Wu'nun kökü X_c ne olursa olsun X_t), Hashin lif çekmesi 1. Kalan: kabuk elemanı (MITC4) ve laminatlı parça çalışması, kohezif ara yüz (Side chat'in FEM dosyalarıyla).

**Bugün.** Çekirdekte klasik laminat teorisi (ABD) ve kohezif katman ayrılması (DCB, ENF, MMB); FEM'de kabuk elemanı yok.

**Malzeme.** Katman malzemeleri, kaynağıyla:

- Alanlar: E1, E2, G12, ν12, katman kalınlığı, Xt, Xc, Yt, Yc, S, G_Ic, G_IIc, η.
- Önerilen ilk değerler: AS4/3501-6, T300/5208, E-cam/epoksi (Daniel ve Ishai; MIL-HDBK-17).

**Analiz.**

- `part.laminate {plies: [{material, angle_deg, thickness_mm}], loads: {n: [Nx, Ny, Nxy], m: [Mx, My, Mxy]}}`
  → `{abd, ply_stresses[], failure: {tsai_wu, hashin}, first_ply_failure_load}`.
- Kabuk elemanı (MITC4) ve laminatlı parça çalışması. İkinci adım; Side chat'in FEM dosyalarıyla birlikte.
- FEM'de katmanlar arası kohezif ara yüz. Üçüncü adım.

**Panel.** Parçanın malzemesinde **Laminat**: katman tablosu (malzeme, açı, kalınlık), açılar yazılabilir.

**Doğrulama.**

- [0/90]s ve [±45]s laminatlarının ABD'si ders kitabı örnekleriyle.
- İlk katman kırılması Tsai-Wu örneğiyle.
- Kabuk elemanı: basit mesnetli ortotrop levhanın Navier çözümü.

## 3. Rastgele titreşim ve lehim ömrü (yorulma-omur) {#k-titresim}

**Durum (7 Aralık): çekirdek ve API yapıldı.** `RandomVibration` (Analysis/Studies): modal üst üste binme; modların çapraz spektral momentleri bir kez integrallenir, her düğümde von Mises'in momentleri Σ (SᵢᵀQSⱼ)·Mᵢⱼ (Preumont ve Piéfort'un eşdeğer gerilme PSD'si), RMS √m₀, ömür Dirlik'le. `part.random_vibration` ve `board.solder_life` (Engelmaier; bacaksız seramik çip dirençler ve kondansatörler, L_D pedlerin ortasından en uzak bağlantıya, Δα alümina 6,5 ile FR-4 16 ppm/K). Doğrulama: (RandomVibrationTests) kökünden 0,04 g²/Hz (20–200 Hz) ile sarsılan 200 × 20 × 4 mm alüminyum ankastre kirişte birinci frekans 82,22 Hz (Euler–Bernoulli 81,66), modun kütle payı %61,2 (kuram %61,3), ortadaki yüzey lifinde σ_rms birinci modun kapalı biçimine +%1,3; altı modla aynı (bandın dışındaki modlar katkı vermiyor), ömür en kısa kökte. (board.solder_life) 0805 dirençte L_D 0,950 mm, Δγ ve N_f elle hesapla aynı (100 °C salınım, 25 °C ortalama, günde iki: 8727 çevrim, 11,9 yıl).

**Bugün.** Çekirdekte Dirlik spektral yorulması ve Engelmaier lehim ömrü var; dünyaya ve çalışmalara bağlı değiller.

**Rastgele titreşim çalışması.** `PartStudy.Kind = "random_vibration"`:

- Girdi: taban ivmesinin güç spektral yoğunluğu (g²/Hz tablosu) ve ekseni.
- Parçanın modları (var olan frekans çalışması) ile her düğümde gerilme PSD'si; Dirlik ile düğüm başına hasar hızı ve
  ömür haritası. Ayrıca 1σ ve 3σ gerilme.
- Panel: PSD tablosu (frekans, g²/Hz; yazılabilir), sonuçta ömür katmanı.
- API: `part.random_vibration {fixed, psd: [[hz, g2_per_hz]...], axis, material?, modes?=20, damping?=0.02}`
  → `{rms_stress_mpa, life_h, worst: {point mm, life_h}, grms}`.
- Doğrulama:
  - Tek serbestlik dereceli sistemde Miles formülü: σ_rms = √(π/2·f_n·Q·PSD).
  - Çubukta modal toplam, doğrudan frekans yanıtıyla aynı.

**Lehim ömrü.** `board.solder_life {board?, delta_t_c, mean_c, cycles_per_day}`:

- Karttaki her bacaksız parça için L_D (paketin yarı köşegeni) ve Δα (paket malzemesi ile FR-4).
- Sonuç Δγ ve N_f.
- Paket genleşme katsayıları kaynağıyla (alümina 6,5 ppm/K, FR-4 düzlemde 14–17 ppm/K).

## 4. CFD sınırları ve akış bölgeleri (cfd-sinir) {#k-cfd}

**Durum (7 Aralık): yüzler ve bölgeler yapıldı.** Tasarımdan fark: yüz ve bölge koşulları zamana bağlı `analysis.run`'a değil, ayrı bir kararlı akış çözümüne (`cfd.solve`, çekirdekte `DuctFlow`) girdi; analizdeki 3B hava akışı hareket eden parçaların çevresindeki açık hava için, kanal ve iç akış ise oturmuş bir çözüm ister. Her yüz duvar (kutunun hemen dışında bir katman katı hücre), basınç (Zou–He) ya da hız (`Lbm3D.FaceVelocity`: hücre içerideki komşunun yoğunluğuyla dengeye alınır; hız, ilk iç kesitin debisi u·A olana dek düzeltilir); bölgeler katı ya da gözenekli (`Lbm3D.Resistance`: Brinkman sürüklemesi −(μ/K)·u, Guo kuvvet terimiyle; sürüklemeli hücrelerde düzenlenmiş çarpışma kapalı, yoksa kuvvetin yarısı kaybolur); dünyanın parçaları katı. Kafesin zaman adımı τ = 1'den, Mach 0,1 ve yoğunluğun binde birden fazla değişmemesi sınırlarıyla. Doğrulama (`DuctFlowTests`): 10 mm kare kanalda suyun debisi okunan basınç gradyanının Boussinesq debisine −%0,10, giren ile çıkan %0,45 içinde (kafesin sıkıştırılabilirliği); hız yüzü tam u·A taşır; kanalı kesen gözenekli tıkacın düşüşü Darcy'nin duvarlardaki Brinkman katmanıyla düzeltilmiş değerine +%0,7. Girdap kopması da 7 Aralık'ta yapıldı: `cfd.solve`'un `seconds`'ı akışı oturduktan sonra (kutuyu iki kez geçecek kadar) zamanda izler; z yüzleri birlikte periyodik olabilir (`PeriodicZ`: uzun bir cisim için ince dilim); enine hız katıların iki genişlik arkasında örneklenir (kopma periyodunda en az 40 örnek), frekansı izgesinin ince taramasıyla bulunur, St = f·L/U (L katıların akışa dik genişliği, U hız yüzünün hızı); kararsız koşuda yüzlere ince bir soğurucu katman (Lbm3D.Sponge) konur, yoksa çıkıştaki basınç sınırı girdapları yansıtır ve kafes dağılır. Doğrulama (`DuctFlowTests`): 80 mm kanalda 10 mm silindir, Re 150: St 0,2097; kanalın 1/8 tıkanması için U_etkin = U/(1 − D/H) düzeltmesiyle 0,1835, Roshko'nun serbest silindiri 0,212·(1 − 21,2/Re) = 0,1820'ye %0,8. Kalan: uyarlanabilir çözünürlük (iki ızgara) ve kilitlenme (FSI, Side chat'le).

**Bugün.**

- 2B çözücüde dört kenarda basınç sınırı ve kesit ölçüleri.
- 3B çözücüde x yüzlerinde basınç sınırı (Zou–He).
- y ve z yüzleri çekirdekte yapılıyor (yeni yüzey açmaz).

**API.** `analysis.run {cfd: {faces: {x_min|x_max|y_min|y_max|z_min|z_max: {pressure_pa} | {velocity_m_s: [x,y,z]} | {wall}}, regions: [{box: [[x,y,z],[x,y,z]], kind: solid | porous, resistance?}]}}`.

- Sonuçta yüz başına debi ve ortalama basınç; iki yüz arasında basınç kaybı.

**Panel.** Analiz ayarlarında CFD bölümü: yüz başına sınır koşulu seçimi; bölgeler sahnede kutu olarak.

**Uyarlanabilir çözünürlük.** `LbmNest`'in iki ızgaralı hâli; ince ızgara katıların çevresinde.

**Akış kaynaklı titreşim.**

- Silindirin arkasında girdap kopması: Strouhal St ≈ 0,2 (Re 300–2·10⁵).
- Esnek gövdede kilitlenme. FSI ile, Side chat'le.

**Doğrulama.**

- Kanalda Poiseuille akışı (her yüz çiftinde).
- Gözenekli bölgede Darcy basınç kaybı.
- Silindirde Strouhal 0,2 ± 0,02.

## 5. Sünmenin kalanı (sunme) {#k-sunme}

**Durum (7 Aralık): sıcaklık alanı ve zamanla değişen yük yapıldı.** Parça çalışmasında sıcaklık yüzleri sünmede de olur: her integrasyon noktası elemanının sıcaklığında sünme yasasının Arrhenius katsayısıyla süner (`CreepFem`, `ElasticModel.NodeTemperature`). Yük çarpanı tablosu (saat, çarpan; her çarpan bir sonrakine dek kalır, ilkinden önce 1): adımlar tablonun değişim anlarını aşmaz, çözüm değişimden sonraki yükle yapılır (`StudyCreep.LoadHistory`). API: `part.creep`'e `load_history` ve `temperatures`. Doğrulama (`ApiCreepHistoryTests`): 50 saat çekilip bırakılan PLA çubuğun sünme gerinimi 100. saatte 50. saatteki kapalı biçimde (2,8284·10⁻⁴), gerilmesi sıfır, elastik uzaması geri döner (%5 içinde; kenet ucunun daralmasını tutar); iki ucu 60 °C'de tutulan çubuk Arrhenius katsayısıyla (×4,383) kapalı biçimin ve düzgün 60 °C koşusunun aynısı (1,7533·10⁻³). Sünmeyle yorulma ve viskoelastik çalışma da 7 Aralık'ta yapıldı. `part.creep`'in `creep_fatigue`'u: her düğümde sünme payı Σ Δt/t_r (Larson–Miller kopma eğrisi çağrıda verilir: LMP = T·(C + log t_r), log σ'ya göre aradeğerli), yorulma payı n/N_f (sıfırdan çalışmanın yüküne çevrim, Goodman, malzemenin S-N doğrusu), toplam ≤ 1 (ASME III-NH'nin doğrusal toplamı); bir noktada (`at`) ya da en kötü düğümde. `part.viscoelastic`: Prony serisi çağrıda (E∞ ve kollar), Poisson oranı malzemeninki; tek malzeme ve tek yükte karşılık ilkesi kesindir: u(t) = u_elastik(E)·E·J(t), J serinin sünme uygunluğu (`PronySeries.CreepCompliance`, sabit gerilmeyi tutan adımlarla). Doğrulama (`ApiCreepHistoryTests`): standart doğrusal katının J(t)'si kapalı biçimle 10⁻⁶ içinde, çubuğun ortası σ·L·J'ye %1,2 içinde; 200 °C'de 5 MPa'da 100 saatin sünme hasarı Larson–Miller'dan 100/255,5 = 0,3914 (aynı). Ölçülmüş PLA/ABS/PETG sünme ve Prony verisi: kaynağı doğrulanabilen bir değer bulunamadı, kural gereği boş.

- **Sıcaklık alanıyla sünme.** Parça çalışmasında sıcaklık yüzleri sünmede de olur; her nokta kendi sıcaklığında sünme
  yasasını kullanır (Arrhenius). Panelde mevcut sıcaklık bileşeni sünmede de açılır.
- **Zamanla değişen yük.** Sünme çalışmasında yük çarpanı tablosu (saat, çarpan), yazılabilir.
  - Doğrulama: yük kaldırılınca sünme gerinimi kalır, elastik kısım döner.
- **Sünmeyle yorulma.** Doğrusal hasar toplamı (ASME III-NH): D_creep + D_fatigue ≤ 1.
  - Yorulma payı çevrim sayısından, sünme payı Larson–Miller kopma süresinden.
  - Malzeme verisi gerektirir.
- **Viskoelastik çalışma.** `PartStudy.Kind = "viscoelastic"`: malzemenin Prony serisi (yalnız kaynağıyla), sabit
  gerinimde gevşeme, sabit yükte sünme.
  - Doğrulama: standart doğrusal katının kapalı biçimleri.
- **Ölçülmüş malzeme verisi.** PLA, ABS ve PETG için yayımlanmış sünme ve Prony verisi bulunursa, kaynağıyla.

## 6. GPU'da toplu deney (gpu-toplu-deney) {#k-gpu}

- Aynı yapıdaki N dünyanın katı gövde adımı tek bir hesaplama gölgelendiricisinde. XPBD ile, kopya başına durum
  dizileri; temas yalnız düzlem ve kutu-kutu.
- GPU altyapısı Ana oturumun (GpuHost).
- Önce paylaşılan dünya kurulumu yapılıyor: çekirdekte, yeni yüzey yok.
- Doğrulama: GPU'daki koşuların sonuçları işlemcideki koşularla aynı tohumda %0,1 içinde; çıktı oranı ölçülür.

**Durum (7 Aralık): yapıldı.** `Compute/BatchRigid.cs`: kutular ve zemin, küçük adımlı XPBD (8 alt adım × 4 geçiş); zemin teması bir kutunun batan köşeleri, kutu-kutu teması altı yüz ekseninde en az örtüşen eksenin yüzü (SAT); yüzler paralelse iki yüzün kenarları örneklenir, böylece ortak dikdörtgenin köşeleri (kenarların kesiştiği yerler) taşır; bir temasın noktaları aynı durumdan bulunup ortalanır (Jacobi: hiçbir köşe önce gelmez, duran kutu kaymaz); Coulomb sürtünmesi itmenin μ katıyla sınırlı; temasın hız adımı ayrılmayı sıfırlar (esnek olmayan temas: derin bir girişim kutuyu fırlatmadan konumla çözülür), bir geçişin ayırma hızı 2 m/s ile sınırlı. Hız konum farkından değil düzeltmenin kendisinden güncellenir (tek duyarlıkta büyük iki konumu çıkarmamak için). Koşu başına bir GPU iş parçacığı; işlemci ikizi aynı algoritma, aynı tek duyarlılıkta. API: `experiment.gpu_batch`. Doğrulama: uçuş alt adımların kapalı biçimi, eğik bırakılan kutu düz oturur, 2 m/s'de μ 0,3 ile kayan kutu v²/(2μg)'nin %0,3 içinde durur, üç kutu üst üste 2 s'de 1 mm/s'nin altında (`BatchRigidTests`); RTX 5070'te 4096 koşu × 3 kutu işlemcinin bütün çekirdeklerinden 16–22 kat hızlı (saniyede ~42 000 koşu), koşuların ortancası işlemcininkiyle 0,006 mm içinde, %96'sı metrenin binde biri içinde, topluluğun ortalama konumu %0,1 içinde; kalanlar yuvarlanan kutular: son bitteki bir yuvarlama farkı bir kutuyu öbür yana devirir (`GpuBatchRigidTests`). Sınır: kesişen iki kenar bulunmaz; yalnız kutular.

## 7. Başsızda uçtan uca üretim (basliksiz-uretim)

Tasarımı api-0.14.md'de onaylı (`model.feature`, `model.constrain`); yeni not gerekmiyor.
