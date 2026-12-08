# Fizik alanlarının bağlaşımı: güç portları, kendiliğinden kurulan bağlayıcılar ve karar katmanı

8 Aralık 2026. Genel fizik motoru tasarımının ([hibrit-fizik.md](hibrit-fizik.md)) 3–6. adımlarının (ortak nesne,
operatör kütüphanesi, etkileşim grafiği, fizik derleyicisi) bağlaşım kısmı ve öğrenilmiş modellerin hızlı kipteki ara
hesaplarda kullanımı. Koddan önceki tasarım.

Sahibi: Ana oturum. Çekirdek: `CoreSim/src/RobotTwin.CoreSim/Sandbox/` (WorldPhysics ve alt sistemleri), `Mechanics/`,
`Sandbox/EnergyLedger.cs`.

## Bugün

Alanlar arası etkiler elle yazılmış çağrılar. Örnek: `WorldPhysics.Expansion.cs` sıcak bir parçanın çarpışma şeklini
1 + α·(T − T_oda) ile büyütür ve kaymalı yatakta milin yuvasını sıkıştırmasını Lamé basıncıyla hesaplar; ama ağ ya da çok
parçalı bir parça boyunu korur, sıcaklık esnek gövdenin sertliğini değiştirmez, genleşen esnek gövde gerilmez. Her yeni
etki yeni bir elle yazılmış çağrı, her eksik etki sessiz bir boşluk.

## İlke: her şey güç portlarından bağlanır

Her operatör (klasik çözücü ya da öğrenilmiş model) dış dünyayla **portlardan** konuşur. Bir port bir efor ve bir akış
çiftidir; çarpımları güçtür, böylece her aktarımın enerjisi kendiliğinden sayılır.

| Alan | Efor | Akış | Güç |
| --- | --- | --- | --- |
| Öteleme | kuvvet | hız | F·v |
| Dönme | tork | açısal hız | τ·ω |
| Elektrik | gerilim | akım | V·I |
| Isı | sıcaklık | ısı akısı (ısıl güç) | Q̇ |
| Akış (sıvı, gaz) | basınç | hacim debisi | p·Q |
| Manyetik | manyetomotor kuvvet | akı değişimi | ℱ·dΦ/dt |
| Işık | ışınım | ışık gücü | Φ_e |

Güç taşımayan etkiler için **özellik portları** vardır: bir alanın durumu öbürünün malzeme özelliğini ya da geometrisini
değiştirir (sıcaklığa bağlı direnç, sertlik, yoğunluk; ısıl genleşme ve şekil değiştirmenin çarpışma şekline ve akış
sınırına geçmesi).

Bu yapı, birbirine portlarla bağlanan alt sistemlerin enerjiyi yapısal olarak koruduğu bağ grafiği ve port-Hamilton
sistemleri yaklaşımıdır. Alt sistemleri ayrı ayrı öğrenip portlardan birleştiren çalışmalar da aynı yapıyı kullanıyor
([Kaynaklar](#kaynaklar) 3, 4). İki sonucu:

- **Defter kendiliğinden kapanır.** Her bağlayıcının iki ucundaki güç enerji defterine yazılır; aradaki fark ancak adı
  konmuş bir dönüşümse (Joule ısısı, sürtünme ısısı) kabul edilir. Açıklanamayan fark bir hata kaydıdır.
- **Klasik ve öğrenilmiş aynı yere oturur.** Bir öğrenilmiş model de aynı portları taşır; enerji akışı denetlenir.

## Kendiliğinden kurulan bağlayıcılar

Bağlayıcılar mekanizmaya göre değil, fenomene göre bir katalogdan gelir. Her biri bir koşul (hangi nesnede, hangi
temasta, hangi bölgede) ve bir yasa taşır. Etkileşim grafiği her güncellendiğinde koşulları sağlanan yerlerde bağlayıcılar
kendiliğinden kurulur ve koşul bozulunca kalkar. Koşullar kesin kurallardır, sinir ağı gerekmez.

| Bağlayıcı | Koşul | Yasa | Portlar |
| --- | --- | --- | --- |
| Joule ısısı | Akım taşıyan iletken | P = I²R | elektrik → ısı |
| Sıcaklıkla direnç | İletkenin sıcaklığı | R(T) = R₀(1 + α_R·ΔT) | ısı → elektrik özelliği |
| Isıl genleşme | Sıcaklığı ve genleşme katsayısı olan katı | ε = α·ΔT | ısı → geometri, gerilme |
| Sıcaklıkla sertlik | Esnek ya da FEM'li katı | E(T), ν(T) | ısı → mekanik özellik |
| Sürtünme ısısı | Kayan temas | P = μ·N·v_kayma, iki yüzeye ısıl etkinliklerine göre | mekanik → ısı |
| Şekil değiştirme ısısı | Plastik akan katı | P = σ:ε̇_p | mekanik → ısı |
| Manyetik kuvvet ve tork | Alanda akım ya da mıknatıslanma | Lorentz, Maxwell gerilimi | manyetik → mekanik |
| Geri gerilim | Alanda hareket eden iletken | Faraday | mekanik → elektrik |
| Akış–yapı | Akışa değen yüzey | basınç ve kesme kuvveti; şekil değişince akış sınırı | akış ↔ mekanik |
| Gaz–piston | Kapalı gaz hacminin hareketli sınırı | F = p·A; hacim değişince p, T | akış ↔ mekanik, ısı |
| Işık–sensör | Işık alan algılayıcı yüzey | ışınımdan foto akım | ışık → elektrik |

Bugünkü elle yazılmış bağlaşımlar (genleşme, Joule ısısı, sürtünme ısısı, mıknatıs çekmesi) bu katalogun ilk örnekleri olur:
önce davranışları aynen korunarak bağlayıcıya çevrilir, sonra genelleşir (genleşmede ağ ve çok parçalı parçalar, esnek
gövdede gerilme).

## Karar katmanı: bağlayıcılar arasında kim karar veriyor

Bağlayıcılar arasında karar veren bir katman vardır: her bağlayıcı için derleyici dört karar verir ve durum değiştikçe yeniden verir:

1. **Önem.** Etkinin büyüklüğü ucuz bir ölçek hesabıyla kestirilir ve bir eşikle karşılaştırılır. Örnek: genleşmenin
   uzunluğa etkisi α·ΔT_en çok·L, en yakın temas aralığıyla ya da parçanın toleransıyla kıyaslanır. Eşiğin çok altındaki
   bağlayıcı uyur ama izlenir; durum değişip eşiğe yaklaşınca uyanır.
2. **Yön.** Geri etki önemsizse tek yönlü (ısı → genleşme), değilse iki yönlü (akım → ısı → direnç → akım).
3. **Sıklık.** İki tarafın zaman ölçeği. Isının zaman ölçeği L²·ρc/k saniyeler, mekaniğinki milisaniyeler: bilgi ısı
   adımında bir kez geçer, hızlı taraf aradaki değerleri doldurur (çok hızlı adımlama).
4. **Sertlik.** İki yönlü ve güçlü bir bağlaşımda (yoğun akışta hafif yapı, sert elektromekanik devre) tek bir
   alışveriş kararsız olur: aynı adım içinde yinelenir (Aitken gevşetmesi ya da yarı-Newton, IQN-ILS) ya da tek bir denklem
   sisteminde birlikte çözülür. Zayıf bağlaşımda bir alışveriş yeter.

Kararların önce ölçek hesabı ve zaman ölçeğiyle, belirlenimci olarak verilmesi gerekiyor. Bağlantı modeli yalnız
grafiğin büyük ve karmaşık olduğu dünyalarda önem ve sıklık kararını hızlandırır. Yanlış karar fark edilir: uyuyan bir
bağlayıcının tahmini etkisi büyüdükçe ya da defterde açıklanamayan fark çıktıkça bağlayıcı yükseltilir; tersine
indirilmez, güvenli yön tercih edilir.

### Örnek: ısı → esneklik

100 mm uzunluğunda, 10 mm kalınlığında bir alüminyum kol (α = 23·10⁻⁶ /K) 50 K ısınıyor, ucu bir yuvaya 0,1 mm aralıkla
giriyor.

- **Kurulum:** kolun sıcaklığı ve genleşme katsayısı var → ısıl genleşme bağlayıcısı; esnek gövdesi var → sıcaklıkla
  sertlik bağlayıcısı.
- **Önem:** uzama 23·10⁻⁶ · 50 · 100 mm = 0,115 mm > 0,1 mm aralık → önemli, bağlanır. Alüminyumun sertliği aynı
  sıcaklık farkında yaklaşık %2–3 düşer → küçük ama izlenir.
- **Yön:** genleşmenin ısıya geri etkisi (ısıl-elastik ısınma) önemsiz → tek yönlü.
- **Sıklık:** ısının zaman ölçeği 10 mm alüminyumda yaklaşık 1 s; ısı adımı 0,05 s. Uzunluk ve sertlik her ısı adımında
  güncellenir, mekanik adımlar arada doğrusal doldurulmuş değeri kullanır.
- **Sonuç:** kol yuvaya değer, temas basıncı ve gerilme oluşur, sürtünme ısısı geri besler (temas → ısı bağlayıcısı kendi
  kurallarıyla kurulur). Bunların hiçbiri "kol" ya da "yuva" diye bir kod bilmez.

## Hızlı kipte öğrenilmiş modeller ara hesaplarda

### Yalnız görüntü için ara durumlar

Simülasyon iş parçacığının yayımladığı iki durum arası:

- **Rijit cisim ve sıcaklık:** matematiksel tamamlama (Hermite, açısal hızla dönme) yetiyor; ölçüldü, model
  kullanılmaz.
- **Kumaş, kablo, esnek gövde:** saf öğrenilmiş ara kare, verisi çok isteyen ve iki ucu tutturması zor bir iştir.
  Literatürde işe yarayan yol: hareketin ana hatlarını ucuz, az serbestlik dereceli bir fizik çözümü verir, öğrenilmiş
  model ayrıntıyı ekler; zaman tutarlılığı bir önceki karenin ayrıntısıyla sağlanır ([Kaynaklar](#kaynaklar) 5, 6).
  Bizde: ara karede kaba bir fizik alt adımı, ayrıntıyı öğrenilmiş model ekler, düzeltme B durumunda sıfıra iner
  (kare kesin hesaplanan duruma tam oturur).
- **Akış:** parçacıklar hız alanıyla taşınır; model gerekmez.

Bu kareler hiçbir ölçümü değiştirmez ve fiziğe geri beslenmez.

### Fiziği besleyen ara hesaplar

1. **Güçlü bağlaşımda ilk tahmin.** Öğrenilmiş model, iki alanın arayüz değerlerinin (kuvvet, yer değiştirme, sıcaklık)
   bu adımdaki sonucunu önceden tahmin eder; yarı-Newton yinelemesi oradan başlar ve daha az yinelemede yakınsar. Akış–yapı
   etkileşiminde bu yolla yakınsamanın hızlandığı gösterildi; tahmin hataları birikebildiği için sonuç her adımda klasik
   yinelemeyle düzeltilir ([Kaynaklar](#kaynaklar) 1, 2).
2. **Yavaş tarafın doldurulması.** Çok hızlı adımlamada hızlı çözücü, yavaş tarafın değerini iki alışveriş arasında
   doldurur. Değişim doğrusal değilse (faz değişimi, ani ısınma) doldurmayı öğrenilmiş model yapar.
3. **Büyük adım düzeltmesi.** Büyük adımla çözülen hareketin hassas çözümle farkını kapatır (sıranın 8. adımı).

Her üçü de port ve defter denetiminden geçer; geçmeyen hesap klasik yoldan yeniden yapılır.

## Hassas render: otomatik kurulum ve canlı plan

**Kurulum.** Etkileşim grafiği, bağlayıcılar ve hesap planı normal simülasyonda zaten canlı. Render'a basılınca motor hassas
çözümü bunlardan kendisi kurar: hangi fizik alanları (akış, ısı, gerilme, elektromanyetik), hangi bağlaşımlar ve yönleri,
sınır koşulları (sabitlenen yerler eklemlerden, yükler temaslardan ve akıştan), ağın nerede sıklaşacağı, çözücüler ve
sırası, tek tek mi birlikte yinelenerek mi çözülecekleri. Kurulumu anlama modeli önerir, derleyici birimleri ve tutarlılığı
denetleyerek doğrular. Kullanıcı analiz türü ya da parça seçmez; yalnız neye bakacağını seçer (hangi parçanın gerilmesi,
hangi kesitteki akış, hangi zaman aralığı). Sayıları her zaman klasik çözücüler verir.

**Canlı plan.** Kurulum hesabın başlangıcıdır; hesap ilerledikçe plan yönetilir. Her adımda:

1. **Gözlem:** denetçi alanların durumunu ve bağlayıcıların tahmini önemini izler. Örnek: ağın bir bölgesinde sıcaklık,
   genleşmenin aralığa ya da toleransa göre önemli olacağı eşiği geçer.
2. **İstek:** uyuyan bağlayıcı o bölge için uyanır; derleyici ilgili çözücüden yalnız o bölgenin artışını ister (esneklik
   çözücüsünden sıcaklık artışının doğurduğu gerilme artışı), bütün parçayı baştan çözdürmez.
3. **Geri besleme:** gelen sonuç başka bir alanı değiştiriyorsa (gerilme bir temas basıncını, temas basıncı ısı geçişini)
   o alandan da güncelleme istenir; sertlik sıcaklıkla belirgin değişiyorsa iki alan aynı adımda birlikte yinelenir.
4. **Ağ:** gerilmenin, sıcaklığın ya da akışın hızla değiştiği yerde ağ sıklaşır, sakin yerde seyrekleşir.
5. **Doğrulama:** her istek ve cevap enerji defterinden ve denklem kalıntısından geçer; yakınsamayan bölgede adım küçülür.

Öğrenilmiş modellerin buradaki rolü önden görmektir: hangi bölgenin birazdan ısınacağını ya da gerilme toplayacağını
kestirir (ağ, sıcak nokta oluşmadan sıklaşır), hangi bağlayıcının uyanacağını önerir, ek hesaplara ilk tahmini verir. İsteği
karşılayan ve sayıyı veren klasik çözücü, doğrulayan bağımsız denetimdir. Uzman ve API kurulumu, planın her değişikliğini ve
her isteği görür.

## Sıraya oturması

- **Adım 4 (operatörler):** bugünkü alt sistemler portlarını ve özellik portlarını tanımlar; davranış değişmez,
  bağlayıcı başına güç deftere yazılmaya başlar.
- **Adım 5 (grafik):** bağlayıcı katalogu, koşullar, kendiliğinden kurulma ve kalkma.
- **Adım 6 (derleyici):** karar katmanı (önem, yön, sıklık, sertlik), çok hızlı adımlama, güçlü bağlaşımda yineleme.
- **İlk prototip (mekanik ve ısı):** ilk kendiliğinden bağlayıcılar ısıl genleşme, sıcaklıkla sertlik ve sürtünme
  ısısı; bugünkü genleşme kodu aynen korunarak bağlayıcıya çevrilir, sonra ağ ve çok parçalı parçalara genişler.
- **Adım 8 ve 10:** büyük adım düzeltmesi, bağlantı modeli; güçlü bağlaşımda ilk tahmin.
- **Adım 11 (hassas render):** otomatik kurulum ve canlı plan; ağın hesap sırasında uyarlanması.

**Ölçütler:**
- bağlayıcı başına defter farkı açıklanmış dönüşümlerle sıfır;
- ısı → esneklik örneği analitik sonucuyla (uzama, Lamé basıncı);
- güçlü bağlaşım örneğinde yineleme sayısı ve kararlılık;
- altın izler davranışı koruyan adımlarda değişmez.

## Kaynaklar

1. Totounferoush, Schumacher, Schulte, "Partitioned deep learning of fluid-structure interaction", 2021,
   [arXiv:2105.06785](https://arxiv.org/abs/2105.06785v1).
2. Tiba ve diğerleri, "Machine-learning enhanced predictors for accelerated convergence of partitioned fluid-structure
   interaction simulations", 2024, [arXiv:2405.09941](https://arxiv.org/abs/2405.09941).
3. "Learning subsystem dynamics in nonlinear systems via port-Hamiltonian neural networks", 2024,
   [arXiv:2411.05730](https://arxiv.org/html/2411.05730v1).
4. "Stable port-Hamiltonian neural networks", 2025, [arXiv:2502.02480](https://arxiv.org/html/2502.02480v2).
5. "Neural garment dynamic super-resolution", 2024, [arXiv:2412.06285](https://arxiv.org/html/2412.06285v1).
6. Lee ve diğerleri, "Efficient cloth simulation using miniature cloth and upscaling deep neural networks", 2019,
   [arXiv:1907.03953](https://arxiv.org/abs/1907.03953).
