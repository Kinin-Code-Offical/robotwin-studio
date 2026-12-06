# Dünyanın sesi

6 Aralık 2026. Yol haritası maddesi: **ses** (0.14, Ana oturum). 0.14'ün onayıyla, koddan önceki tasarım.

## Bugün

- **Hoparlör.** Uygulama çalışan dünyayı hoparlörden çalıyor: fırçalı motorun komütatör sesi, servonun dişlisi, buzzer, röle
  tıkı, ark, ısınan parçanın cızırtısı ve arızalar. Ses dünyada konumlu: uzaklık, yön ve Doppler (`Sandbox/SpatialAudio.cs`).
  Her sesin şiddeti kaynağa göre elle seçilmiş bir sayı; fiziğin hiçbir büyüklüğüne bağlı değil.
- **Sessiz kalanlar.** Step motor, fırçasız motor, pervane, fan ve dişli ses vermiyor. Çarpma yalnız raporlanan darbelerde
  (cismin ağırlığının 15 katı) çalan, malzemesi olmayan bir tık.
- **Mikrofon modülü** yalnız buzzer'ları duyuyor: tek bir ton, 2300 Hz (`WorldSensing.Ambient.cs`). Başsız koşucu da
  mikrofonu aynı yerden okuyor; hoparlör yalnız uygulamada.

## Model: sesin gücü, kaynağın gücünün bir payı

Her kaynak harcadığı ya da ilettiği mekanik gücün küçük bir payını sese çevirir (akustik verim η): W = η·P. Ses, serbest
alanda küresel yayılır: r uzaklıkta etkin basınç p² = ρc·W / (4πr²), ρc havanın dünyadaki sıcaklığında (20 °C'de
413 Pa·s/m). Frekanslar kaynağın kendi mekanizmasından gelir.

| Kaynak | Güç P | Frekanslar | η |
|---|---|---|---|
| Fırçalı DC motor | uçlarındaki güç \|V·I\| | komütasyon: 6 × devir/s (3 oluklu rotor) ve ikinci harmoniği | 1·10⁻⁶ |
| Fırçasız motor (`poles` parametresi olan DC eşdeğeri) | \|V·I\| | elektriksel frekans p/2 × devir/s ve altı adımlı komütasyonun 6 katı | 1·10⁻⁶ |
| Step motor | sargıların gücü Σ\|v·i\| | tam adım frekansı 4N × devir/s ve harmonikleri | 1·10⁻⁶ |
| Fan | \|V·I\| | kanat geçişi z × devir/s (7 kanat) | 1·10⁻⁶ |
| Pervane | mil gücü \|Q·ω\| | kanat geçişi B × devir/s, ikinci ve üçüncü harmoniği | 1·10⁻⁵ |
| Dişli çifti | iletilen güç \|yük × hız\| | diş geçişi z × devir/s ve ikinci harmoniği | 1·10⁻⁷ |
| Buzzer | — | 2300 Hz, 10 cm'de 85 dB (bugünkü değer) | — |

- **Step motor.** Adım frekansı motorun ses tayfında en büyük tepedir ve harmonikleri tayf boyunca sürer (TI, SLVAES8,
  *Stepper motor audible noise*). Tam adım frekansı 4N × devir/s'dir; N rotorun diş sayısıdır, 50 dişte 200 adım/tur.
- **Çarpma.** Çarpışmanın kinetik enerjisinin bir payı ε sese gider: E = ε·½·m·v². m etkin kütle, v yaklaşma hızıdır.
  - Pay, malzemenin kayıp katsayısından gelir: ε = α·η_rad / (η_rad + η). α = 2·10⁻³, çarpmanın parçada çınlamaya kalan
    payıdır. η_rad = 10⁻³, çınlamanın sese giden kaybıdır. η, malzemenin kendi kaybıdır (`StructuralMaterial.LossFactorOf`).
  - Sonuç: metal 1,3·10⁻³, ahşap 1,8·10⁻⁴, baskı plastikleri 6,5·10⁻⁵, kauçuk 2·10⁻⁵. Payın aralığı 10⁻⁵…10⁻²
    (E. J. Richards, *Energy input, vibrational level and machinery noise*).
  - Ses, parçanın çınlama frekansında sönen bir tondur: W(t) = (E/τ)·e^(−t/τ). Enerjinin sönüm süresi
    τ = 1 / (2π·f·(η + η_rad)): 12 kHz'de çelik 8 ms, 3 kHz'de PLA 2 ms.
  - Çınlama frekansı parçanın ilk eğilme modudur: f ≈ 0,47·(h/L²)·√(E/(ρ(1−ν²))). h en ince kenar, L en uzun kenar;
    malzeme sabitleri `StructuralMaterial`'den. Frekans 100 Hz–12 kHz aralığına sınırlanır.
  - Hızla şiddet: E ∝ v², basınç ∝ v.
- **η değerleri** tipik büyüklüklerdir, tek bir ölçülmüş parçanın değeri değildir. 130 boyu bir motor boşta (≈0,4 W)
  30 cm'de ≈54 dB, yükte (3 W) ≈63 dB verir.

## Çekirdek

- **Kaynaklar.** `WorldSensing`'in yeni ses kısmı dünyanın ses kaynaklarını nesnelerine bağlar. Motorlar ve fanlar
  devreden, pervaneler ve dişli çiftleri fizikten, buzzer'lar bugünkü gibi gelir. Her kaynak konumunu ve tonlarını verir
  (Hz, 1 m'deki etkin basınç). Fazlar kaynağın kimliğinden sabittir, sonuç belirlenimci kalır.
- **Çarpmalar.** `PhysicsScene` yaklaşma hızı geri sekme eşiğini aşan her çarpmayı kaydeder; rapor eşiğine bakmaz. Bunu
  yalnız ses dinlenirken yapar (`HearImpacts`). Bir adımda bir cisim için yalnız en sert çarpma tutulur.
- **Bir noktadaki ses.** `SoundAt(p)` o noktadaki tonları ve sönen çarpma tonlarını verir; her biri uzaklıkla 1/r azalır.
  Ses fiziğin durumunu değiştirmez.
- **Mikrofon modülü** tek ton yerine bu dalganın kendisini verir: `ControlledSource.Wave(t)`, en çok 12 ton ve sönen
  çarpmalar. Kartın ADC'si dalgayı örnekler; firmware'in FFT'si motorun tonunu görür.
- **API.** `sound.at` bir nesnede ya da noktada ses basınç düzeyini (dB) ve en güçlü tonları verir. Başsız koşucu ile
  uygulama aynı `WorldSensing`'i kullanır.

## Uygulama

- **Kaynaklar çekirdekten.** `SimSounds` kaynakları çekirdekten okur. Her sesin şiddeti kameranın bulunduğu yerdeki
  basınçtan gelir: 0,2 Pa (80 dB, gürültülü bir oda) tam ölçektir. Konum ve Doppler bugünkü gibi `SpatialAudio`'dan.
- **Yeni tınılar:**
  - adım (darbeli, harmonikli);
  - kanat (pervane ve fan);
  - diş geçişi;
  - çınlayan vuruş (çarpma: frekansı ve sönümüyle).
- **Sınır.** Aynı anda en çok 12 ses çalar; en yüksekleri seçilir. Röle, ark, cızırtı ve arıza sesleri bugünkü gibi kalır.

## Kabul

- Step motorun tonu adım hızıyla doğrusal değişir: iki adım hızında mikrofonun tayfındaki tepe 4N × devir/s'dedir.
- Çarpmanın şiddeti hızla değişir: iki yükseklikten düşen aynı top için tepe basınçların oranı çarpma hızlarının oranıdır.
- Mikrofonun tayfında motorun tonu görünür: fırçalı motorun tepesi 6 × devir/s'dedir.
- Altın izler değişmez. Yalnız mikrofonlu dünyalarda devre farklı bir dalga görür.

## Durum (6 Aralık 2026)

- Çekirdek, API (`sound.at`, `sound.sources`) ve uygulamanın hoparlörü tamam.
- Testler (`WorldSoundTests`):
  - z ekseni şablonunun step motoru saniyede 150 ve 300 tam adımda 150,0 ve 300,0 Hz'de öter. 6 cm'deki mikrofonun
    çıkışında adım hızındaki tepe, yanındakinin 200 katı.
  - TT motoru 10 076 dev/dk'da 1008 Hz'de, 30 cm'de 59 dB.
  - 5 ve 20 cm'den düşen çelik bilyenin çınlaması hızlarının oranında: 6 dB.
  - Ses fiziği değiştirmez.

## Sınırlar

- Serbest alan: duvarlardan yansıma, odanın yankısı ve engelin gölgesi yok.
- Havanın sesi soğurması ve rüzgârın sesi taşıması yok.
