# GPU'da hesap

7 Aralık 2026. Ana oturum. Tasarım; kod kullanıcının onayından sonra.

Yol haritası maddesi: **per-gpu** (0.14, Performans). Bugün GPU yalnız çizimde kullanılıyor. Madde sıvı ve buhar
parçacıklarını, 3B hava akışını, LiDAR ve derinlik ışınlarını GPU'da istiyor; başsız sürüm için platformlar arası bir yol
ya da CPU yedeği.

## Bugün

- Uygulamanın kendi Direct3D 11 çizicisi var (`Render/GpuHost.cs`). Aygıtı uygulama açılınca kurulur; GPU yoksa WARP'a düşer.
- Hesap işlerinin hepsi CPU'da:
  - **3B hava akışı** (`Lbm3D`, D3Q19): Vector256 ile dörder hücre, z dilimleri çekirdeklere dağılmış. Re 100 000'de küre
    81 s.
  - **LiDAR ve derinlik kamerası**: sahnenin üçgenlerine ışın atılıyor (BVH, CPU).
  - **Sıvı** (SPH; Side chat DFSPH'ye geçiriyor) ve **buhar** parçacıkları.
- Bu işler belirlenimci: aynı tohum, aynı sonuç, bit bit. Altın izler buna dayanıyor.

## Seçenekler

**(a) Kendi Direct3D 11 hesap gölgelendiricilerimiz.**
- Çizicinin aygıtı hesap için de kullanılır (HLSL `cs_5_0`). Yeni bağımlılık yok.
- Yalnız Windows. Başsız sürüm Linux'ta bugünkü CPU koduyla koşar (CPU yedeği).
- GPU'suz makinede WARP aynı gölgelendiriciyi CPU'da koşar; bugünkü vektörlü CPU kodundan yavaştır, o yüzden GPU yoksa
  CPU kodu seçilir.

**(b) ILGPU kütüphanesi** (NCSA lisansı, .NET).
- Çekirdekler C# ile yazılır; CUDA (NVIDIA), OpenCL (AMD, Intel) ve CPU arka uçları var. Linux başsızda da GPU.
- Bir bağımlılık daha; sürücü ve arka uç farkları bizim denetimimizde değil.

**Öneri: (a).** Motor bizim kalır; uygulamada zaten bir D3D11 aygıtı var. Başsız Linux'ta GPU, ihtiyaç doğarsa (b) ile
sonradan eklenebilir: çekirdeklerin girdi ve çıktı biçimi aynı tutulur.

## Hedef

1. **Ortak altyapı.** Çekirdekte `IGpuDevice` (tampon, HLSL çekirdeği, gönderim, yükleme ve okuma) ve `GpuCompute.Open`; uygulamada
   bunun Direct3D 11 karşılığı. Hesap kendi iş parçacığında koştuğu için çizicinin değil kendi aygıtı vardır (aynı kart). Aygıt
   yoksa (başsız, düzey 11'in altı) `Open` null verir ve çağıran CPU yoluna gider.
2. **3B hava akışı** (ilk iş, en büyük kazanç). D3Q19 adımının çarpışma ve akışı tek gölgelendiricide, iki tamponla;
   sınır koşulları (duvar, giriş–çıkış, sünger, kayan taban, iç içe ızgara) CPU'dakiyle aynı. Hücre başına 19 float32.
3. **LiDAR ve derinlik kamerası.** Sahnenin üçgenleri ve BVH'si GPU'ya bir kez yüklenir, yalnız dönüşümler her adımda;
   ışın başına bir iş parçacığı.
4. **Sıvı ve buhar.** DFSPH bittikten sonra (Side chat): komşu araması (hücre ızgarası, sayma–sıralama), yoğunluk,
   basınç çözümü ve integrasyon gölgelendiricide.

## Belirlenimcilik

- GPU'nun toplama sırası CPU'dakinden farklıdır; sonuç bit bit aynı olmaz. Aynı aygıtta aynı girdi aynı sonucu verir
  (atomik toplama kullanılmaz; indirgemeler sabit ağaçla).
- **Varsayılan:** canlı dünya CPU'da kalır (altın izler ve kayıtlar her makinede aynı). GPU render'ın analizlerinde (hava
  akışı, LiDAR) ve Ayarlar'da "Hesap: Otomatik / CPU / GPU" ile açılır. Otomatik: render GPU'yu kullanır, canlı dünya CPU'yu.
- Her sonucun künyesine (`provenance`) hesabın yapıldığı aygıt yazılır.
- API'de `device: "cpu" | "gpu" | "auto"` (analysis.run ve render için).

## Doğrulama

- Hava akışı: GPU ile CPU aynı dünyada; hız ve basınç alanları %0,1 içinde, sürükleme katsayısı %0,5 içinde; kürede Re 100
  000 süresi ölçülür.
- LiDAR ve derinlik: aynı sahnede her ışının mesafesi 1e-5 m içinde.
- Sıvı: DFSPH'nin kendi doğrulama örnekleri (damla salınımı, birikinti) GPU'da da aynı sınırlar içinde.
- GPU yokken her şey bugünkü gibi CPU'da koşar; testler iki yolu da sınar (CI'da WARP ile).

## Kalan (bu tasarımın dışında)

- Başsız Linux'ta GPU (ILGPU ya da Vulkan ile).
- FEM çözümü GPU'da (seyrek Cholesky ve CG).

## Durum

- 7 Aralık: kullanıcı onayladı, (a) seçildi. Ortak altyapı yapıldı: `GpuCompute` (CoreSim/src/RobotTwin.CoreSim/Compute/GpuCompute.cs) ve
  Direct3D 11 karşılığı (Studio/RobotWin.Studio/Render/GpuComputeDevice.cs). Çizim öz testi (`--render-test`) bir çekirdeği GPU'da, yoksa WARP'ta
  koşup CPU ile karşılaştırıyor: RTX 5070 Laptop'ta 10 000 sayıda en büyük fark 2,4·10⁻⁷.
- 7 Aralık: **3B hava akışı GPU'da** (CoreSim/src/RobotTwin.CoreSim/Analysis/Cfd/Lbm3D.Gpu.cs).
  - Hücre başına bir iş parçacığı. CPU adımının her kuralı aynı sırayla: iç içe kutu, dünya kutusunun uzak alanı, kaygan
    taban, Zou–He basınç yüzleri, hız girişi, eğri ve hareketli duvar, düzenlenmiş çarpışma, Smagorinsky, sünger.
  - Katıya bitişik her akışkan hücre 18 bağının kuvvetini ve bağın parçasını yazar. Kuvvetler dilim dilim ve parça parça,
    CPU'nun sırasıyla toplanır (atomik yok).
  - GPU'ya yalnız değişen gider: hücre alanları 4096'lık bloklar halinde karşılaştırılır. Yoğunluk ve hız CPU'da yalnız
    `Uncover` ve `Shift` ile değişir; bunlar işaretlenir.
  - Derleyici notu: bir döngüde yerel diziye `continue` arkasından yazılan değerler kayboldu (hem kartta hem WARP'ta hepsi
    sıfır). Bağ başına iş tek dönüşlü bir işleve alındı; dizi her turda bir kez yazılıyor.
  - Derlenen çekirdekler işlem boyunca saklanır. İlk açılış 0,8 s, sonrakiler 0,25 s.
  - Ölçüm (1 M hücre, küre, RTX 5070 Laptop): CPU 12,8 ms/adım. GPU tek tek çağrıldığında 3,4 ms/adım (alanların her adımda
    geri gelmesiyle), toplu adımda 1,2 ms/adım.
  - Doğrulama (Studio/RobotWin.Studio.Tests/GpuAirTests.cs), CPU ile %0,1 hız ve %0,5 kuvvet içinde:
    - eğri duvarlı ve iki parçalı tünel, kaygan taban ve sünger;
    - rüzgârda dünya kutusu: hareketli blok, pervane diski, açılan hücre, kayan kutu;
    - periyodik silindirde basınç yüzleri;
    - yan basınç yüzleri;
    - iç içe kutu;
    - GPU'dan CPU'ya dönüş.
  - Dünya kutusunun yüz kuralı içeri akışın işaretine göre seçer. Durgun havanın çıkış yüzünde hız sıfıra çok yakın
    olduğunda tek ve çift duyarlık farklı tarafı seçebilir; ikisi de doğrudur. Sınama bu yüzden rüzgârla başlayan kutuda
    yapılır.
  - Analizlerin iki hava akışı (zamanla gerçek hava ve montaj tüneli) `OnGpu` ile GPU'ya geçer. Ayarlar → Simülasyon ve fizik
    → Hesap aygıtı (Otomatik / CPU / GPU), API'de `analysis.run` `device`. Sonucun `compute_device`'ı ve künyesi aygıtı
    söyler. Canlı dünyanın havası CPU'da kalır.
  - Çizim öz testi küreli tüneli CPU'da ve GPU'da 120 adım koşup karşılaştırır.
- Kalan: LiDAR ve derinlik ışınları; DFSPH bitince sıvı ve buhar.
