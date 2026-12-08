# Fiziksel ip ve makara

8 Aralık 2026. Yol haritasındaki `dr-ip-makara` maddesinin (0.15, genel fizik motorunun 2. adımı: genel geometrik temas ve
etkileşimler) koddan önceki tasarımı.

Sahibi: hibrit fizik oturumu. Çekirdek: `Mechanics/CableRope.cs`, `Mechanics/PhysicsScene.Tethers.cs`,
`Sandbox/WorldPhysics.Cables.cs`.

## Bugün

- Dünyada mekanik bir ip yok. İp gibi davranan tek şey elektrik kablosu: iki ucu pinlere takılır, parçacık zinciri
  olarak çözülür (`CableRope`), gerildiğinde katı çözücüye bir bağ (`SceneTether`) olarak geçer.
- Gergin kablo bir parçanın çevresinden bükülüyorsa bağın yolu iki kılavuz noktasından geçer (`GuideA`, `GuideB`): uçlar
  kılavuzlara doğru çekilir, kılavuzlar arası uzunluk sabit tutulur. Kılavuzlar dünyada sabit noktalardır. Makara olan
  parça ne yükü taşır ne döner: ip makaranın üstünden sürtünmesiz kayar, makaranın ataleti ve ip–makara sürtünmesi yoktur.
- Bu yüzden hazır makara bağıntısı (`[couple]` kayış) olmadan kurulan Atwood makinesi, makaranın ataletini hiç görmez.
  Kayış bağıntısı da ipin kendisi değil, iki eklemin hızları arasındaki elle verilmiş bir oran.

## Hedef

1. **Mekanik ip:** iki ucu bir cismin üstündeki herhangi bir noktaya (pin olmadan) bağlanan, malzemesi, çapı, boyu ve
   kopma yükü olan bir nesne. Elektrik kablosu aynı fiziği kullanır, yalnız ayrıca akım taşır.
2. **Güzergâh:** ip kullanıcının verdiği sırayla parçaların çevresinden döşenir (makara, kanca, çubuk); döşenmiş yol
   başlangıç durumudur, sonra ip kendi fiziğiyle hareket eder.
3. **Sarılma:** gergin ipin yolu, sarıldığı her cismin yüzeyinde o cisimle birlikte hareket eden bir yay parçasıdır
   (giriş ve çıkış teğet noktaları cismin kendi çerçevesinde). Yolun uzunluğu her adımda bu yaylar ve aradaki doğru
   parçalarından hesaplanır; ip boyunu korur (tek taraflı bağ, bugünkü gibi).
4. **Makara ve sürtünme:** sarıldığı cisim dönebiliyorsa ip ile cisim arasında kaymasızlık satırı kurulur: ipin o yaydaki
   hızı yüzeyin hızına eşit. İki yandaki gerilmeler T₁ ve T₂ ise satırın taşıyabileceği fark kapstan bağıntısıyla
   sınırlıdır: |T₁ − T₂| ≤ T_küçük·(e^(μθ) − 1), θ sarılma açısı, μ çiftin sürtünmesi. Sınır aşılınca ip kayar ve sürtünme
   kinetik değerinde kalır; kayma ısısı iki yüzeye yazılır. Böylece makaranın ataleti, yatak sürtünmesi ve ip–makara
   kayması aynı denklemden çıkar.
5. **Palanga:** birden çok makaradan geçen tek ip; her yay kendi satırını taşır, ip boyunca gerilme her makarada kapstanla
   değişir. Mekanik avantaj ayrıca yazılmaz, geometriden gelir.

## Çözücüde

- Bağın satırı bugün iki uç cismi içerir. Sarılma yaylarının cisimleri de satıra girer: yolun uzunluğunun zamana göre
  türevi her yayın cisminin hızını ve dönmesini içerir (giriş ve çıkış teğetleri boyunca).
- Kaymasızlık satırı her sarılmada bir tanedir; sınırı kapstanın verdiği kuvvettir (sürtünme konisi gibi, normal yük
  yerine ipin küçük gerilmesi). Bu satırlar ve bağ satırı, eklem zincirleri gibi tek sistem olarak çözülür: hafif ip ile
  ağır yük arasında kütle oranı sorunu doğmaz (bkz. `dr-kutle-orani`).
- Parçacık zinciri gevşek ipin biçimi, çarpışmaları ve dalgaları için kalır; gergin ip katı çözücünün bağıdır.

## Doğrulama (analitik)

- **Atwood:** a = (m₂ − m₁)·g / (m₁ + m₂ + I/r²), makara yatakta; makara sabitken ve sürtünmesizken I/r² yok.
- **Kapstan:** sabit bir silindire θ açısıyla sarılmış ip, bir ucundaki T₁ yükünü öbür uçtaki T₂ ≥ T₁·e^(−μθ) ile tutar;
  sınırda kayar.
- **Palanga:** n kollu palangada yükü dengeleyen kuvvet W/n (sürtünmesiz makaralarla), uç ip n kat yol alır.
- **Boy korunumu:** salınan yükte ipin boyu birkaç mikrometre içinde.

## Sıra

1. Sarılma yaylarının cisimle birlikte hareket etmesi ve bağ satırında yayların cisimleri (makara yükü taşır).
2. Kaymasızlık ve kapstan satırı (makara döner, atalet ve kayma).
3. Mekanik ip nesnesi, güzergâh döşeme ve API.
4. Palanga ve doğrulama sayfası.
