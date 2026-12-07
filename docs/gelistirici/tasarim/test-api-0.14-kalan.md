# 0.14'ün kalanı: yeni yüzeyli işler (Test ve API oturumu)

7 Aralık 2026. Kullanıcının kararıyla 0.14'te hiçbir madde 0.15'e taşınmıyor. Bu belge, Test ve API oturumunun
maddelerinden arayüz ya da yeni bir API yüzeyi açanları topluyor; her biri için kod, kullanıcının onayından sonra yazılır.
Panel tarafı Ana oturumun; çekirdek ve API bu oturumun. Her bölümde doğrulama kapalı biçime ya da yayımlanmış değere
karşı.

Yalnız çekirdekte kalan kısımlar zaten yapıldı ya da yapılıyor (yol haritası notlarında):
buyuk-veri, sentetik-veri, analiz-katmanlari-kalan, deney-karsilastirma, kaynak-yonetimi, e-radyo-engel, doğrusal rulman
ömrü, vidalı bağlantıda çekme/kesme ayrımı, Dirlik ve Engelmaier çekirdeği, K_III.

## 1. Parçada çatlak (kirilma-mekanigi) {#k-catlak}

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

## 7. Başsızda uçtan uca üretim (basliksiz-uretim)

Tasarımı api-0.14.md'de onaylı (`model.feature`, `model.constrain`); yeni not gerekmiyor.
