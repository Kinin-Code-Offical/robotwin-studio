# 0.14 fizik tasarımları

Yol haritasının 0.14 maddelerinin tasarımları, 0.13'teki usulle: her madde burada kısa bir başlıkla yazılır ve hemen koda geçer. Başlıktaki kimlik yol haritasındaki kimliktir. Bir başlık modeli, denklemleri, doğrulandığı referansı (ölçüm, analitik çözüm ya da yayımlanmış değer), testleri ve enerji defterine etkisini söyler; madde bitince durumu ve commit'i eklenir.

Sahibi: Fizik oturumu. 0.13'ün tasarımları [fizik-0.13.md](fizik-0.13.md) belgesinde.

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
