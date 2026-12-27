# Katı cisim ve temas

Dünyadaki her nesne bir katı cisimdir: kütle merkezinde konumu, yönelimi (birim kuaterniyon), doğrusal ve açısal hızı, kütlesi ve asal eylemsizlik momentleri vardır. Servo kolları ve motor milleri, gövdeye menteşeyle bağlı ayrı küçük rotorlardır.

## Hareket denklemleri

```math
m\,\dot{\mathbf{v}} = \mathbf{F}, \qquad
I\,\dot{\boldsymbol{\omega}} + \boldsymbol{\omega} \times (I\boldsymbol{\omega}) = \boldsymbol{\tau}
```

Kuvvetler: yerçekimi, temaslar, eklemler, [hava](04-aerodinamik.md) (sürükleme, kanatlar, pervaneler), [gaz itkisi](05-gaz-ve-roket.md), kablolar (ip olarak), ortam kuvvet alanları (rüzgâr, fan, mıknatıs).

## Tümleştirme

Her fizik adımı (1 ms) sabit alt adımlara bölünür. Her alt adımda yarı örtük (simplektik) Euler uygulanır; jiroskopik terim örtük çözülür, böylece hızlı dönen bir pervane ya da tekerlek enerji kazanıp sapıtmaz. Jiroskopik terim dönmeyi yalnız çevirir (ω·(ω × Iω) = 0), ama örtük adım takla atan bir gövdenin enerjisini çevirirken eritir; adımın yönü korunur, büyüklüğü önceki ½ωᵀIω enerjisine geri getirilir, böylece serbest takla atan bir gövde enerjisini korur (orta ekseni çevresinde döndürülen bir plaka tekrar tekrar takla atar ve enerjisini milyarda bir içinde korur). Yönelimi her alt adımda tam ω·h döner, eklemlerinin kolları ve enerji defteri de onu öyle alır (birinci dereceden kuaterniyon adımı 2·atan(ω·h/2) döndürüyordu: 2000 rad/s'de 0,5 ms'lik alt adımda gereken 1 rad yerine 0,93):

```math
\mathbf{v}_{n+1} = \mathbf{v}_n + h\,\frac{\mathbf{F}}{m}, \qquad
\mathbf{x}_{n+1} = \mathbf{x}_n + h\,\mathbf{v}_{n+1}, \qquad
q_{n+1} = \operatorname{normalize}\!\left(q_n + \tfrac{h}{2}\,\boldsymbol{\omega}_{n+1} \otimes q_n\right)
```

İnce ve hızlı cisimler (pervane kanadı, mermi gibi düşen parça) için alt adım sayısı artırılır (sürekli çarpışma denetimi), böylece bir adımda öbür tarafa geçmezler.

**Çok oranlı adım.** Cisimler adım içinde karşılaşamayacak adalara ayrılır: eklem, kaynak, ip ya da kuplajla, ya da birbirine değebilecek sınırlarla bağlı olanlar bir adadır (her cismin sınırı adımda gidebileceği kadar büyütülür). Her ada en çok isteyen cisminin alt adımını alır: esnek gövdenin parçaları kendi salınımlarınınkini (çelik cetvel yaklaşık 30 µs), dünyanın geri kalanı sahnenin 0,5 ms'sini. Aynı orandaki adalar birlikte ilerler, ötekiler uyuyan cisimler gibi durur, çünkü birbirini itecek hiçbir şeyleri yoktur. Her oran kendi temaslarının sıcak başlangıcını tutar, en yavaş oran önce gider. Sıra sabittir, aynı dünya her çalıştırmada ve her makinede aynı sonucu verir. Kinematik bir cisim hareket ederken bütün cisimler en ince alt adımı alır. Esnek gövdeler şablonu 2 s'yi 13,6 s yerine 6,0 s'de koşar; cisimleri tek oranın bıraktığı yerin 0,9 mm içinde.

**Uyarlanabilir adım.** Dünya ayarlarında adım "Uyarlanabilir" seçilince her cisim kendi hata tahmininin izin verdiği alt adımı alır. Tahmin cismin hareketinden ölçülür: adımdaki ivmesi a ve ivmesinin önceki adımdan değişimi ȧ. Yarı örtük Euler cismi alt adımın sonundaki hızıyla yürüttüğü için konumu saniyede ½·h·|a| öne geçer. İvmeyi alt adım boyunca sabit aldığı için hızı her alt adımda ½·h²·|ȧ| kaçırır, bu da bir saniyede ¼·h·|ȧ| konum eder. İkisinin toplamı (dönmesininki yarıçapında eklenir) toleransın sınırladığı hatadır: cismin bir saniyede topladığı konum hatası (mm/s). Hata toleransın üstündeyse sonraki adımın alt adımı oranla hemen küçülür (en kısa 20 µs); yarısının altındaysa oranla büyür (en çok iki katı); arada aynı kalır. Tahmin atılan adımdan sonra ölçülür, hiçbir adım iki kez çözülmez: bir çarpma cismin o anki alt adımıyla karşılanır, ardından gelen adımlar daha incedir. Tahmin bütün adım üzerinden alınır: çözücünün alt adımlar arasındaki küçük dalgalanması orada ortalanır, alt adımdan alt adıma ölçülse 1/h ile büyür ve adımı boşuna küçültürdü.

Dokunan, yere ya da sabit bir cisme yakın, ya da eklem, kaynak, tel veya kuplajla bağlı bir cisim en çok sabit 0,5 ms'yi alır. Temaslar ve eklemler o adıma göre ayarlı yaylardır, daha uzun adım onları yumuşatır (1 ms'de 20°'lik çelik rampadaki kutu beşte biri kadar kayıyordu). Yalnız serbest uçan cisimler daha uzun alt adım alır. Cisimlerin alt adımları çok oranlı adımın adalarıdır. Varsayılan tolerans 3 mm/s'dir: 1 g altında serbest düşen bir cisim 0,5 ms'de 2,45 mm/s toplar ve sabit adımda kalır. Aynı dünya her çalıştırmada aynı sonucu verir. Varsayılan adım "Sabit"tir.

**Hiçbir şey değişmiyorken uzun adım.** Hızlı kipte ya da `sim.mode` `longer_steps` ile, temasları, tutanları ve sürücüleri dört adımdır değişmeyen bir ada 0,5 ms'lik iki alt adım yerine 1 ms'lik tek alt adım atar; ilk değişiklikte hemen olağan adımlara döner. Temasları ve eklemleri olağan adımın sertliğini korur, bu yüzden duran parça adım değişince yerinden oynamaz. Sürülen bir arabanın gövdeleri yaklaşık üçte iki maliyetle çözülür. Sürüş sonundaki yeri olağan adımınkinin en çok iki katı kadar sapar: 0,0625 ms'lik adıma göre metrede 0,6–1,8 mm yerine 1–3,4 mm. 35°'lik çelik rampada PTFE blok 0,6 s'de 955,8 yerine 956,6 mm gider, yuvarlanan bilye ikisinde de 701,8 mm. Hassas kipte kapalıdır.

Ölçülenler:

- Serbest düşen cisim 0,5 s'de 3 mm/s toleransta 1,23 mm, 0,3 mm/s'de (53 µs) 0,13 mm hata yapar (izin verilen 1,5 ve 0,15 mm).
- Yerçekimsiz, serbest bir kutu 10 ms'lik adımlarla bir saniyede 2000 yerine 135 alt adım alır ve tam yerinde biter.
- 0,5 m'den düşen çelik bilye sabit adımdakiyle aynı 423,1 mm sıçrar; çarpmadan sonra alt adımı 20 µs'ye iner, sonra 0,5 ms'ye döner.
- 30°'lik sarkacın periyodu kuramın %0,01 içindedir.
- Sarkaç ve servo kol şablonları 2 s sonunda sabit adımın bıraktığı yerin 0,16 ve 0,05 mm içinde biter. Varsayılan toleransta 4000 yerine 7619 ve 6656 alt adım alırlar: eklemli cisimlerin 0,5 ms'de topladığı hata 3 mm/s'nin üstündedir.

## Temas ve eklemler: yumuşak ardışık itme

Temaslar ve eklemler hız düzeyinde kısıt olarak çözülür (Catto'nun "soft step" yöntemi). Her kısıt için itme:

```math
\lambda = -\,m_\text{eff}\,\big(J\mathbf{v} + \beta\,C/h\big)\,\gamma, \qquad m_\text{eff} = \left(J M^{-1} J^\top\right)^{-1}
```

$`C`$ kısıtın ihlali (iç içe geçme derinliği, eklem kayması), $`\beta`$ yumuşak konum düzeltmesi, $`\gamma`$ yumuşatma katsayısıdır. Kısıtlar Gauss-Seidel sırasıyla 4 kez geçilir, ardından 2 gevşetme geçişi yapılır; önceki adımın itmeleriyle başlanır (sıcak başlatma). Gevşetme konumlar ilerledikten sonra yapıldığı için eklemlerin bağlantı noktalarının kolları ve menteşenin eksenleri o ana kadar cisimlerle birlikte döndürülür: gevşetme, bağlantı noktalarının şimdiki yerinde çözülür. Adımın başındaki kollarla çözülünce her eklem enerji ve açısal momentum kaybediyordu: sürtünmesiz bir çift sarkaç 20 s'de salınım enerjisinin yarısını kaybediyordu. Düzeltmeli çözüm eklemin noktasını, bağlantı noktalarının alt adımın sonunda olacakları yere hedefler: kol yayı üzerinde döner, R(ω·h)·r, kütle merkezi düz gider; bağlantı noktalarını yaylarına büken itme yumuşak adımın esnemesinin dışında, rijit tutulur. Teğete hedeflenince dengesiz bir rotorun bağlantı noktası her alt adımda eksenden dışarı kaçıyor, gevşetme hızının radyal kısmını geri alıyordu: kütle merkezi sürtünmesiz menteşenin ekseninden 1 mm kaçık disk bir saniyede 500 rad/s'de enerjisinin %18'ini, 2000 rad/s'de %81'ini kaybediyordu (yumuşak eklem rotorun kendi dönüşü altında 1,8 mm de açılıyordu). Artık %0,001 içinde koruyor.

| Kısıt | Ne sağlar |
| --- | --- |
| Temas (normal) | İç içe geçmeyi önler: ilk mikrometreden geri iten sert ve çok sönümlü bir yay gibidir (ölü bant yok), böylece eğik bir arayüzün basılan tarafı geri iter. Bir köşenin derinliği öteki cismin o köşeye bakan yüzüne göre ölçülür. Yaklaşan iki yüzey alt adımın sonuna kadar tam aradaki boşluk kadar yaklaşabilir; çevresinde başka cisim yokken birbirine gelen iki cisim değdiği yerde seker, düşen bilye zeminin üstünde değil zeminde döner. Kalabalıkta yaklaşma hızı bir sonraki alt adımın boşluğuna göre önceden sınırlanır, cisimler birbirinin içine girmesin diye. Sekme katsayısı malzeme çiftinden |
| Sürtünme | Coulomb konisi: $`\lvert \lambda_t \rvert \le \mu\,\lambda_n`$, statik ve kinetik $`\mu`$ ayrı. Temas adımın başında 5 mm/s'den yavaş kayıyorsa yapışıktır ($`\mu_s`$); adımın kendi kuvvetlerinin eklediği hız (eğimde yerçekimi, bir itme) bu kararı değiştirmez, onu statik sürtünme karşılar |
| Yuvarlanma direnci | Lastik, bilye: $`\tau \le c_{rr}\,r\,\lambda_n`$ |
| Sabit eklem | İki gövde tek parça (vida, yapıştırıcı) |
| Menteşe | Tek eksende dönme; sınır, sürücü (konum: PD, hız: motor) |
| Kızak | Tek eksende kayma |
| Küresel | Uç noktalar çakışık, dönme serbest |

Bir eklem, tasarım kuvvetini aşınca kopar; olay **Olaylar** sekmesine yazılır.

### Temas yamaları

Düz bir yüz düz bir yüze değdiğinde (yere düşen kutu, masada duran kutu) yamanın noktaları tek sistem olarak çözülür: $`K\,\Delta\lambda = -(v_n + \text{bias})`$, burada $`K = J M^{-1} J^\top`$ yamanın noktaları üzerinden alınır. Dört eş düzlemli nokta yalnız üç yönü tutar ($`K`$ tekildir); en küçük kareler ve en küçük normlu çözüm (sözde ters, Jacobi özdeğer yöntemiyle) simetrik bir yükü noktalara eşit dağıtır. Çekmesi gereken noktalar birlikte bırakılır, geri kalan yeniden çözülür (etkin küme). Yamanın yumuşak adım kipi ortalama ayrımından bir kez seçilir. Sürtünme normal itmeler oturduktan sonra her noktada çözülür; sekme de aynı yolla birlikte verilir.

Noktalar tek tek çözüldüğünde ilk köşe kutuyu bir an tek başına durdurup eğiyor, her köşenin sürtünmesi o eğilmeye karşı itiyordu. 1 m'den düz bırakılan 10 cm'lik kutu yerden 0,14 m/s yana kayarak ve 0,17 rad/s dönerek kalkıyor, düştüğü yerden 85 mm ötede duruyordu. Birlikte çözülünce yan hızı ve dönmesi 10⁻¹² düzeyinde kalır, düştüğü yerde durur (0°, 45° ve başka bir yüzünün üstünde). Yalnız gerçekten düz yamalar (tek normal, noktalar birbirinden ayrık, aralıkları 10 µm içinde) birlikte çözülür; eğik bir parça ya da esnek bir gövdenin yarısı değen hafif parçası eskisi gibi nokta nokta çözülür.

Yükü köşeler taşır, sürtünme ise yüzün tamamında etkir. Düzgün basılı bir yüz, normali çevresinde dönerken $`M = \mu N \bar r`$ ile frenlenir; $`\bar r`$ yüzün ortasından ortalama uzaklığıdır: diskte yarıçapın 2/3'ü, karede yarı köşegenin 0,54'ü, çizgide yarı boyun yarısı. Köşelerde sürtünürken, ahşabın üstünde 10 rad/s ile dönen 60 mm'lik çelik blok 8,2°'de duruyordu; şimdi 15,3°'de duruyor. Her köşenin sürtünmesi, kendi yükünün konisi içinde, yükün ortasına o oranda yaklaştırılarak uygulanır; düz kayma ve yükün köşelere dağılımı değişmez. Masanın ayakları ya da bir borunun ağzı durdukları yerde sürtünür (`FaceFrictionTests`).

### Engebeli zeminde duran parça

Bir parçanın bastığı noktaların normalleri birbirinden ayrıysa (engebeli zemindeki kutu, hafif eğik iki levhaya oturan blok) noktalar birbirine karşı itişebilir: aralarındaki doğru boyunca, toplamı sıfır olan kuvvetler. Her nokta derinliğinden kendi normali boyunca çıkarılır, rijit parça buna ancak böyle bir çiftle uyar; çift hiçbir şeyi hareket ettirmediği için de geri alınmaz ve her alt adımda birikir. Çamurdaki 0,25 kg'lık kutunun her köşesi 500 µs'lik adımda 3 N, 100 µs'likte 102 N ile itiyordu; parçanın hareketi doğru, üstündeki kuvvet ve gerilme yanlıştı. Alt adımın sonunda, kaymayan noktaların kuvvetlerinden birbirini götüren bölümü çıkarılır: iki noktada aralarındaki doğru boyunca olan, üç ve daha çok noktada noktaların düzleminde, toplam itme ve dönmenin en küçük kareler payından artan. Kalan, parçayı olduğu gibi tutan en küçük kuvvetlerdir; hiçbir nokta çekmez, sürtünme konisinden çıkmaz. Normalleri 20°'den çok ayrılan noktalar (oluk, pim çevresindeki halka) sıkar ve olduğu gibi kalır.

- Aynı kutunun en yüklü noktası her adımda 1,235 N taşır (ağırlığı 2,453 N).
- İki eğik levhaya oturan kauçuk blok her levhayı taşıdığının en çok %1'i kadar yana iter; %96'sıyla itiyordu (`SelfStressTests`, 30 rastgele blok).

### Eklemli bir parçaya çarpma

Bir eklemin tuttuğu parça darbeyi onu tutanla birlikte alır. Çarpma olan alt adımda temaslar ve eklemler, hiçbir şey değişmeyene kadar sırayla çözülür (en çok 60 tur): önce konumları ilerleten çözümde, sonra hızların kaldığı katı çözümde, en son da vurulan noktaların $`v_n' = -e\,v_n`$ ile geri atıldığı sekmede. Temasın itmesi neredeyse doğruca eklemin içine gidiyorsa ikisi onu birbirine geri verir ve sıradan geçişler yetmez; turlar eşlenik gradyan gibi hızlandırılır (Silcowitz, Niebe ve Erleben 2010). Çarpma itmesi bir sonraki alt adımın başlangıcına karışmaz.

- Menteşeli çelik çubuk sabit bloktan geldiği hızın 0,920'siyle döner (e = 0,92; ahşapta 0,500, kauçukta 0,800), menteşesi 0,04 µm açılır ve yiten enerjinin tamamı değen yüzlerdedir (`JointedBlowTests`). Darbeyi önce serbest parça gibi alıp sonra menteşesine çekilirken 0,64'üyle dönüyor, ısının beşte dördü menteşeye yazılıyordu.
- Yükünün onda dokuzu miline giden bir pim, eğik yüze değdiği alt adımda durur; altı milisaniyeye yayılıyordu.
- Makaranın üstünden akan zincirin mafsalları 0,07 mm, ucu savrulurken 0,17 mm açılır (önce 1,1 mm).
- Bir parçaya binen temas ve eklem kuvvetlerinin toplamı kütle × ivmedir, milyonda bir içinde: her itme, uygulandığı andaki yönüyle sayılır (`BodyLoadsTests`).

Küçük parçalar da büyükler gibi değer. İç içe geçmiş iki dışbükey gövdenin çıkış yönü en kısa olandır: bilinen yönde dışarı alınır, yüzeyleri arasındaki en yakın noktalar daha kısa bir yön gösterdikçe o yöne dönülür. Taştığı yüzde köşesi olmayan bir parçanın (paletten geniş bir pim) teması, yüzlerin kesiştiği yerdendir.

### Hafif bir parçanın üstündeki ağır yük

Ağır bir yükü taşıyan hafif bir parçanın (10 kg'lık yükün altındaki 10 g'lık blok, bir makine ayağının altındaki şim) iki yanındaki temaslar, normalleri ve sürtünmeleriyle her geçişte tek sistem olarak çözülür. Yama yama çözüldüğünde bir temasın yük altındaki esnemesi yumuşak adımınkiydi: etkin kütlesi × ω². Etkin kütle de taşıdığı ne olursa olsun hafif parçanınkiydi. Bloğun bin katı kütledeki yük bloğa duruşta 1,08 mm, 100 000 katı 20 mm gömülüyor, blok da yere 12,6 mm giriyordu. Birlikte çözülünce ($`K = J M^{-1} J^\top`$ bütün satırlar üzerinden) her temas tuttuğu kadar serttir; yükün bloğa, bloğun yere ağırlığı $`K`$ içinde dengelenir. Yığının satırları katıdır, gömülen nokta yumuşak adımın hızıyla dışarı itilir. Yumuşaklık satır satır geri verildiğinde yükünkünün yüzde birkaçı kadar bir itme hafif blokta kalıyor ve onu fırlatıyordu. Yığın, en ağır hareketli komşusu kendi kütlesinin on katı ya da daha ağır olan bir parçanın çevresindeki düz yamalar ve tek noktalardır (en çok 16 nokta). Çekmesi gereken noktalar tek tek, en çok çekenden başlayarak bırakılır; yeniden yaklaşan geri alınır. Sürtünmesi konisinden taşacak olan yüz kayar: sürtünmesi, kaymasına karşı koninin sınırında tutulur, en çok zorlanan yüzden başlanır ve geri kalanı yeniden çözülür. Böylece plakasının bin katına kadar ağır bir yük, altında kayan plakayla birlikte v²/2μg sonra durur (`LoadOnPlateTests`); orada nokta nokta çözülürken 70 kat ağır bir yük kayıp plakayı bırakıyordu. 1:1'den 100 000:1'e kadar her oranda yük duruşta birkaç mikrometre içinde kalır (`MassRatioContactTests`).

Ağır yük bir cisim değil de bir kuvvetse (mengene, pres, tutucu, mıknatıs) parçanın temasları aynı yoldan, birlikte ve katı çözülür. Temasın yumuşaklığı gördüğü kütlenin üstünde 480 Hz'lik bir yaydır: yüksek yığınları salınmaktan korur, ama 3 g'lık bir parçayı 100 N altında 2,7 mm gömüyor, 1000 N altında zeminin içinden geçiriyordu. Şimdi parça iki yükte de yüzeyde durur (`PressedContactTests`). Dışarıdan gelen kuvvet, bir kızağın motorununki de, temastan temasa ittiği yönde izlenir; eklemlerle bastırılan parça, yüzünün bir süre taşıdığı yükten tanınır. Sınır, parçanın ağırlığının 50 katıdır (`PhysicsScene.HeavyLoad`); altında duran bir temas en çok 50 µm kadar esner. Baştan 20 µm'den fazla iç içe kurulan parçalar yine yumuşakça ayrılır: ayrılırken katı tutulan bir yük, parçalardan biri kopana dek büyürdü.

Birbirinin içine çizilmiş parçalar (burcundaki mil, vidasındaki somun) ağır yük sayılmaz: iki karşıt yüzden itişiyorlarsa ya da itişlerinin gömeceğinin iki katından derindelerse yumuşak temasta kalırlar. Esnemeden tutulduklarında iki yüz birbirinden sonu gelmeyen itme istiyordu; hazır Z ekseninde kaplin ile vidalı mil bir adımda 2,7 MN ile itişiyordu, şimdi parçalar arasındaki en büyük kuvvet 0,6 kN.

### Dişli dizileri

Dişli, kayış ve vida bağları eklemlerin hızlarını bir oranla bağlayan kısıtlardır. Bir gövde üzerinden birbirine bağlanan katı bağlar (bir dişli dizisi, bir redüktörün kademeleri) her geçişte tek bir denklem sistemi olarak birlikte çözülür. Sistemin matrisi $`K = J M^{-1} J^T`$ dizinin sırasıyla bantlıdır; alt adım başına bir kez çarpanlarına ayrılır (bantlı Cholesky), her geçişte doğrusal zamanda çözülür.

Tek tek çözüldüklerinde her bağ, yük altında yalnız kendi dişlisinin eylemsizliği kadar sert bir yay gibi esniyordu. Yüz dişlilik bir dizide son dişli iki saniyede turunun %12'si kadar geride kalıyordu. Birlikte çözülünce her bağ, tuttuğu dizinin tamamı kadar serttir: hızlar oranlarını tam korur, yük motora bağların verim çarpımıyla döner. Boşluklu (backlash) ya da esneyen bağlar kendi başına çözülür. Bir servonun dişli boşluğu `backlash` ayarıyla (derece) verilir. Boşluğun içinde kol dişlilerden bağımsız, yalnız yatağının sürtünmesiyle döner; son dişli motorun boştaki hızıyla boşluğu kapatır, iki yanından birine dayanınca sürüş eskisi gibi kola geçer. Bu yüzden yön değiştiren bir servonun kolu boşluk bölü dişlinin hızı kadar geç döner (SG90, 4°: 4,1 ms). Geri besleme kolun ekseninde olduğu için boşluk kalıcı konum hatası bırakmaz.

Katı bir bağ (boşluğu ve esnemesi olmayan) yumuşak adımın esnemesi olmadan tutulur; hatası yumuşak adımın hızıyla kapanır. Bağ bir eklemin çocuğunu döndürür, ebeveynine yani taşıyıcıya yaslanır: bir tekerin dişli tahriki, tekerin içinde döndüğü aks taşıyıcısına yaslanır. Taşıyıcıyı bir zincirde eklemler tutuyorsa, taşıyıcının bağın satırındaki payı zincir üzerinden alınır: $`J M^{-1} J^\top - y^\top y`$, $`L\,y = C`$ ($`L`$ zincirin bantlı çarpanı, $`C`$ yaslanmanın bir biriminin zincirin satırlarından istediği). Her geçişte taşıyıcıya yaslanan itki geçişin sonunda eklemlerden geçirilir. Yumuşak adımın esnemesiyle bir bağ, en hafif parçasının eylemsizliği × ω² kadar sert bir yaydı: servo kolundan 2,5 g'lık aks taşıyıcısına giden kayış, lastik 1 mN·m ile geri çekerken taşıyıcıyı koldan 4,8° geride bırakıyordu. Şimdi 0,01° içinde durur; dişliyle dönen tekerin taşıyıcısı da menteşesinin tuttuğu aks çevresinde dönmez (`CouplingTests`).

**Duran eklemler.** Bir şeyin tuttuğu yerde duran menteşe ya da kızak (hız istemeyen sürücüsü, dayaması, sürtünmesi) asılı olduğu gövdeyle tek katı cisim olarak taşınır; yükü onu tutanı geçtiği adımda bırakılır. Birbirinden bağımsız hareket edemeyen eklemler tek takım olarak durur ya da gider: dişli, kayış ya da vidayla bağlı olanlar ve aynı katı parçaları aynı doğru çevresinde döndürenler (bir motorun mili ile miline sabitlenen parça için çizilen menteşe). Takım, dişlerinin geçirebileceği çekişlerle her eklemin yükü o eklemi tutanın içinde kalabildiği sürece durur: katı bir bağ her çekişi geçirir; boşluklu bağ yalnız dokunan yanağından ve yalnız o yanağın ittiği yönde; gerilmiş kayış gerilmesinin verdiğini; gücün $`\eta`$ kadarını geçiren bağ çekişinin $`(1/\eta - 1)`$ katını kendisi tutar (ince vida somununu tutar). Bir hıza doğru sönümleyici olan sürücü dururken o hızın torkuyla iter: yerine varamamış, dişlilerinin sürtünmesinden az iten servo durur. Yerin bir parçaya verdiği, parçanın yükü değildir: yerin dört tekere itişi tek tek belirli değildir; tekerler tutulunca kendi içinde dengeli bir düzene oturur ve teker dönebildiği an kaybolur. Bu yüzden bir parçası hareket edemeyen bir şeyin üstünde duran takım, çözücü onu durduktan sonra, yer dışında bir şey değişene dek durur (bir eklemin yerin payı çıkarılmış yükü, yer dışındaki her şeyin gövdeden istediği, takımı tutan, bir sürücünün itişi); değişince bırakılır ve çözülür. Bırakılıp da kımıldamayan takım iki katı bekleyişten sonra yeniden alınır (50 ms'den 3,2 s'ye).

**Hiçbir şeyi döndüremeyen sürücü.** Tek katı cismin iki parçası arasındaki sürücü hiçbir şeyi döndürmez ama iter: hız tutan sürücü en büyük torkuyla, sönümleyici ya da yay o hızın ya da o konumun torkuyla. Tekeri kendi gövdesine sabitlenmiş motor bu yüzden yükünü görür ve kilit akımını çeker.

**Motorun rotoru.** DC motorun devre modeli rotorunu, milin bir önceki adımda aldığı yükle bir adım yürütür; gövdeler adımı rotor da içindeyken çözer: rotor, milin ekleminde onunla dönen bir atalettir (oranı $`N`$ olan dişlinin çıkışında $`J_r N^2`$; dişlinin kaybı bu mildeki sürtünmedir). Gövdeler arasında yeri yoktur, onlarla taşınan bir dönüşü de yoktur. Kendi hâline kalsa adımı, devrenin o yük olmadan götürdüğü hızda bitirirdi; milin çevirdiği şey payını alır, ikisi adımı tek hızda bitirir, bu hız ve aradan geçen tork devre modeline geri yazılır. Motor ve yük, hangisi ağır olursa olsun tek atalet gibi hızlanır ve durur: miline rotorunun on iki katı atalet bağlı dişlisiz bir 130 motor tek-atalet modelini son hızının % 0,05'i içinde, dişli bir motor % 0,2'si içinde izler. Koşu, her motorun modeli milinin olduğu yerdeyken başlar.

**Hobi servosu.** Kolunun açısını oransal denetleyen dişli bir motordur: 1°'lik ölü bandın içinde sürüş yoktur, 4° dışında tam sürüş vardır, arada motorun tork–hız doğrusu. Dişlilerinin sürtünmesi boşta akımının söylediği kadardır; yarısı her hızda vardır, yarısı hızla büyür (DC motor modelindeki gibi). Böylece boşta hızı veri sayfasınınkidir ve ölü bandın kenarında sürüş sürtünmeyi hâlâ yener: yüksüz kol ölü bandın içinde durur, motor kapalıdır, servo boşta akımını çeker. Sönümleyici bir sürücü kapatıldığında ya da yönü döndüğünde eklemin kendi satırları (sürücü, sürtünme, sönüm) baştan başlar: bir önceki alt adımdan tutulan itkiler sürücünün o zamanki komutu içindi.

**Zayıf beslemede servo.** Motorunun akımı, sargılarda olduğu gibi, aldığı gerilimle orantılıdır; bir direncin arkasında ikisi gerilim bölücünün koyduğu yerde buluşur: servo daha yavaş döner, daha küçük torkta durur. Elektroniği 3 V ile 2,5 V arasında bırakır. Besleme motorun aldığını veremiyorsa motor o iş ödenene kadar sürüşsüz kalır ve kol seğirir. Bu yüzden servo bir mekanizmaya devreden aldığından fazlasını hiç vermez: dört AA pille 8 Ω arkasında yere bastırılan kol, sağlam beslemenin koyduğu yere varır; 200 Ω arkasında ilk saniyede 5° döner ve aldığı 49 mJ'un 17 mJ'unu verir.

### Eklem zincirleri

Gövdeleri üzerinden birbirine bağlı eklemlerin (bir robot kolu, bir halka zinciri, hafif halkalardan asılı bir yük) katı satırları da her geçişte tek bir sistem olarak çözülür: bağlantı noktalarını bir arada tutan satırlar ve bir menteşenin ya da sabit eklemin yasakladığı dönmeler. Sınırlar, sürücüler, yaylar ve sürtünme kendi satırları olarak kalır. Satırlar zincir boyunca sıralanır (Cuthill–McKee), $`K = J M^{-1} J^T`$ bantlıdır; alt adım başına ve gevşetmeden önce kollar döndükten sonra bir kez çarpanlarına ayrılır, her geçişte doğrusal zamanda çözülür. Esnek gövdenin malzemesi olan eklemler (sert noktalar) önceki gibi tek tek çözülür. Zincirdeki bir menteşenin sınırı, sürücüsü ve yayı düz satırlardır: noktasını zincir her geçişte tutar.

Tek tek çözüldüklerinde bir eklemin yük altındaki esnemesi yumuşak adımın sertliğiydi: hafif halkanın etkin kütlesi × ω². Ne kadar ağır yük taşırsa taşısın esneme bununla belirleniyordu. İki 10 g'lık halkadan asılı, onların bin katı ağır yük menteşeleri 8,8 mm açıyordu, geçiş sayısını artırmak bunu değiştirmiyordu; 17 000 katta çözücü bozuluyordu. Birlikte çözülünce her eklem tuttuğu zincirin tamamı kadar serttir. Menteşeler her oranda (1:1'den 100 000:1'e) 0,004 mm açılır, 60°'den bırakılan bin kat ağır yük 2 s'de salınım enerjisinin %0,26'sını kaybeder (tek tek: 18 mm ve %82).

Kapalı bir döngü (paralelkenar bağlantı, delta robotun kolları) bazı yönleri iki kez tutar; sistemi orada tekildir. Çarpanlara ayırma, önceki satırların zaten tuttuğu her satırı dışarıda bırakır; geri kalanlar onu tutar. Bunu kütlelere değil geometriye bakarak ölçer (her gövde birim kütleli, kendi dönme yarıçaplarıyla): bir milin ikinci yatağı, birincisinin ekseninden yatak aralığının binde biri kadar sapsa da aynı eksende sayılır. Kütlelerle ölçülseydi ağır yük altındaki hafif halkanın satırı da tekrar sanılırdı, birkaç mikrometre sapan ikinci yatak ise tutulup mili hizasız yataklar gibi sıkıştırırdı (sürülen pinyon %3,5 yavaşlıyordu). 10 g'lık iki krank üstünde taşınan 10 kg'lık çubuk paralelkenar olarak salınır: menteşeler 0,007 mm açılır, çubuk yatay kalır, enerjinin %0,1'i gider (tek tek: 3,8 mm ve %21).

Paralelkenar gibi en kısa ve en uzun kolunun toplamı öteki ikisininkine eşit olan mekanizmalar turda iki kez tek çizgiye gelir. Orada son pim, öteki pimlerin tutmadığı hiçbir şeyi tutmaz; çizgiden biraz ötede de önemsiz bir açıklığı düzeltmek için sınırsız bir itme ister. Kollar çizginin birkaç alt adım yakınındayken pimin zayıf yönü bırakılır, mekanizma kendi hızıyla geçer. Çizginin çevresinde pimin açıklığı, mekanizmanın yolundan sapması ile bir kaldıraç kolunun çarpımıdır ve kol çizgide sıfıra iner. Açıklık sabit tutulsaydı sapma sınırsız büyürdü; bu yüzden açıklık kolla birlikte küçülür ve büyür, çizgiden uzakta da turun bir parçasında kapatılır. Kolları ters yöne dönen (çapraz) paralelkenar da böyle döner: 30–550 rad/s'de bırakıldıktan 1,5 s sonra enerjisi %0,2 içindedir.

### Temasa yaslanan zincir

Makaradan sarkan bir vinç zincirinde her halkayı makaraya bastıran, kendi ağırlığı değil zincirin çekişidir: 3 g'lık halkalara 5 kg asılınca yüzlerce katı. Temaslar ve eklemler sırayla çözüldüğünde ikisi de halkanın küçük kütlesine göre esniyordu. Yarım kiloda mafsallar 0,5 mm açılıyor, 5 kg'da hesap geçersiz sayılara gidiyordu. Ağır yük altında bir eklem grubunun bütün temasları tek sistemdir ve gövdeleri, eklemlerinin bıraktığı kadar iter:

```math
K = J M^{-1} J^\top - C^\top \left(G M^{-1} G^\top\right)^{-1} C
```

$`J`$ temasların, $`G`$ eklemlerin satırları, $`C`$ ikisinin ortak gövdeler üzerinden bağıdır; ters, zincirin bantlı çarpanıyla alınır. Her çözümün değişimi aynı anda eklemlerden geçirilir, eklemler de temasların itmesini esnemeden tutar. Kendisinin 50 katı ağırlığın asılı olduğu bir parça, yükünü ilk değişten öğrenmeyi beklemeden böyle çözülür. Yükün gerdiği halkalar bir telin boncukları gibi salınır ($`\omega^2 = \sum F r / I`$; 5 kg altında 4000 rad/s); böyle bir zincir, salınımının istediği alt adımı kendi alır.

- İki ucunda 0,5, 5 ve 50 kg olan zincir (bir halkanın 17 000 katına kadar): mafsallar duruşta en çok 29 µm açılır, makara ağırlığın tamamını taşır (982,00 N'a 982,2 N). 5 mm düşüp sarsılarak oturan 0,5 ve 5 kg'lık yükler de tutar.
- Sabit bir tamburda çelik zincir 4:1 yükü kaymadan tutar; kayan zincir kayış bağıntısının ($`T_2/T_1 = e^{\mu\pi}`$) verdiği ivmeyle iner, %2 içinde (`ChainOverPulleyTests`).
- Rastgele kurulan 400 menteşeli zincir ve sarkaçta en büyük açılma 0,55 mm'dir (`RandomLabTests`).

Bir dişlinin ya da kayışın bağladığı eklem öbeği böyle çözülmez: zincirin sistemi bağı tutmaz, eklemler üzerinden çözülen temaslar bağın tuttuğu parçayı döndürüyordu. Böyle bir öbeğin temasları ancak tek bir parçanınki gibi, bir süredir taşıdıkları yükle ağır yük sayılır. 3,9 N'luk 1:20 bir araç (tek mil dört tekeri de döndürür, iki aks taşıyıcısı servo kolundan kayışla yönlenir) dört tekerinde döner: dar dönüşte hiçbir teker 8,9 N'dan fazla taşımaz (tek mil orada tekerleri sürtüp sektirir), taşıyıcılar kolun 0,011° içinde kalır, araç 1,5 m/s hızını korur. Eklemler üzerinden çözülürken tekerler 30–59 N ile bastırılıyor, araç 0,3–0,85 m/s'ye yavaşlıyordu (`SteeredCarTests`).
- Sınır: yükü halkaların 50 katından hafif olan zincir yumuşak adımda kalır ve 0,1 mm'ye kadar açılır. Alt adımı 100 µs'ye elle sabitlenmiş bir sahnede 100 kg'ın 3 g'lık halkalara düşerek oturması çözülemez.

### Adalar

Hareket eden gövdeler aralarındaki her temas, eklem ve kuplajla adalarda birleşir; hareket etmeyen bir gövde (sabit, kinematik, uyuyan) hiçbir şeyi birleştirmez, çünkü itme almaz. Adalar hareket eden gövde paylaşmaz; her adanın kısıtları bütün listedeki sıralarıyla kendi başına taranır, adalar birden çok çekirdekte yan yana: sonuç her şeyi birlikte taramanınkiyle tam olarak aynıdır. Aynı zemindeki iki robot iki adadır. Aynı sahne yüz kez koşulduğunda (adalarda devrilen kuleler, çekirdeklerde yan yana kablolar ve bardağa dökülen su) her koşunun bütün durumu bit bit aynıdır.

İki katı yüz yüze sınanmadan önce, sınır kutuları örtüşen bir çift destek fonksiyonları üzerinden Gilbert-Johnson-Keerthi algoritmasıyla boşluk için sınanır: boşluğun alt sınırı temas payını geçince çiftten temas çıkamaz. Kanıtlanan boşluk, ikinci gövdenin birincinin çerçevesindeki duruşuyla saklanır; gövdeler birbirine göre bundan az hareket ettikçe çift yeniden sınanmaz.

### Uyku

Bir şeyin tuttuğu ve 0,4 s boyunca 2 mm/s'den yavaş kalan ada uyur: çözüme girmez, hareket etmez. Sürülen eklemi, tekerleği ya da pervanesi olan ada uyumaz. Uyuyan bir cisim neyin üstünde durduğunu hatırlar: değdiği cisimlerin yerini, biçimini, malzemesini ve bant hızını, altındaki zemini, kendi kilitlerini ve kütlesini, onu tutan eklem, ip ve dişli bağlarını. Bunlardan biri değişince (bir desteğin 20 µm'den çok oynaması, kütlenin %1'den çok değişmesi), ona bir kuvvet etkiyince ya da hareket eden bir cisim ulaşınca, birlikte uyuduğu bütün yığınla uyanır.

- Rafı, eklemi, ipi ya da kilidi alınan kutu, o anda serbest düşmeye başlar: yarım saniyede 1,23 m.
- Yay üstünde uyuyan üç kutunun en üstündeki alınınca levha 3,92 mm kalkar, üç katı ağırlaşınca 7,85 mm iner: yayın verdiği (`SleepWakeTests`).

### Kaynaklı parçalar: tek rijit gövde

Yumuşak kısıtın sertliği gövdenin kütlesiyle orantılıdır. Ağır bir gövdeyle hafif bir parça arasındaki zincir, örneğin 400 g'lık bir uçak gövdesi → 6 g'lık tel bacak → 10 g'lık tekerlek, bu yüzden gerçek çelikten çok daha esnek davranır: tekerlek yükte birkaç derece rot açısı yapar. Bu nedenle **kırılmaz sabit bağlantılar** (kırılma kuvveti ya da bağlantı türü verilmemiş sabit eklemler, kabuk duvarları, vidalı kapaklar) ayrı kısıt olarak çözülmez. Bunlarla birleşen parçalar her adımda tek bir rijit gövdede toplanır:

```math
M = \sum m_i, \qquad \mathbf{x}_G = \frac{\sum m_i \mathbf{x}_i}{M}, \qquad I_G = \sum \Big( R_i I_i R_i^\top + m_i \big(\lVert\mathbf{d}_i\rVert^2 E - \mathbf{d}_i\mathbf{d}_i^\top\big) \Big), \quad \mathbf{d}_i = \mathbf{x}_i - \mathbf{x}_G
```

- **Grubun hızı:** Parçaların momentumundan ve açısal momentumundan bulunur. Böylece adımlar arasında bir parçaya ne yapıldıysa (fırlatma, itme) kaybolmaz.
- **Kuvvetler:** Her parçaya etkiyen kuvvet ve tork (yerçekimi, sürükleme, kanat, pervane, motor) gruba toplanır. Grup tek gövde olarak, tam eylemsizlik tensörüyle ve örtük dönme terimiyle tümleştirilir.
- **Temas ve eklemler:** Her parça kendi şekliyle çarpışır. Temas ve başka gövdelere giden eklemler gruba, kütle merkezinden ölçülen kollarla uygulanır.
- **İç yükler:** Grup içindeki kaynakların taşıdığı kuvvet ve tork ters dinamikle bulunur. Kaynağın bir yanındaki parçaların adım boyunca momentum değişiminden dış itmeler (uygulanan, temas, diğer eklemler) çıkarılır. Kayıtlar, gerilme ölçümleri ve render'daki FEM yükleri bu değerleri kullanır.

**Grup adımdan adıma kalır.** Kaynaklar aynı parçalar arasındaki aynı kaynaklar olduğu sürece grup tutulur. Grubun parçalarını son yerleştirmesinden beri hiçbirine dokunulmadıysa (konum, hız, kütle ve eylemsizlik son bitine kadar karşılaştırılır) grup kendi konumundan ve hızından devam eder, hiçbir şey toplanmaz. Eylemsizliği kendi eksenlerinde tutulur ve her alt adımda bir kez dünyaya çevrilir, $I_G = R\,I_{\text{grup}}\,R^\top$; yukarıdaki parça toplamı yeniden yapılmaz. İki adım arasında bir parçası taşınan, itilen ya da değişen grup yeniden parçalarından toplanır, yani ilk madde geçerliliğini korur. İç yüklerin üzerinden toplandığı kaynak ağacı grup kurulurken bulunur (en ağır parçadan başlayarak enine; bir döngüyü kapatan kaynak ağacın dışında kalır ve yük taşımaz).

Birbirine sabitlenmiş 364 parçalı bir gövdede bu üç iş (grubu toplamak, eylemsizliği, kaynak yükleri) benzetilen her yarım saniyenin 0,32 saniyesini alıyordu ve yüklerin payı parça sayısının karesiyle büyüyordu; şimdi 0,11 saniye alıyor. Duran 201 parçalı bir grupta her kaynak ötesindeki ağırlığı %0,03 içinde taşır.

Doğrulama: bir bloğun üstüne kaynaklı 0,5 kg'lık parçada kaynak 4,905 N taşır (0,5 × 9,81). 0,2 kg'lık, ağırlık merkezi 0,1 m dışarıda olan bir konsolda kaynağın momenti 0,196 N·m çıkar (beklenen 0,1962). Hafif ucu 2 N ile itilen bir zincirde parçalar birbirine göre 10⁻⁶ dereceden fazla dönmez. Vida ve yapıştırıcı gibi kırılabilir bağlantılar ayrı eklem olarak kalır, çünkü kopmaları eklemin kendi kuvvetiyle sınanır.

### Kablolar: etki ve tepki

Kablolar kütleli birer iptir. Bir gövdeye dayanan kablo o gövdeyi iter; kablonun gördüğü düzeltme $`m\,\Delta x/h^2`$ eşit ve zıt yönde gövdeye uygulanır. Önceki sürümde temas tek yönlüydü: kablo pinlerini çekiyordu ama dayandığı gövde hiçbir tepki almıyordu. Bu, yerde duran bir dörtlüyü motorlar çalışmadan havaya kaldırıyordu. İki ucu aynı rijit gövdede olan bir kablo o gövdeye yine dayanır (şekli için), ama aralarındaki kuvvetler içtir: pinlere çekişi ve gövdeye itişi birbirini götürür, bu yüzden ikisi de uygulanmaz. Uygulansaydı gecikmeli fiş gerilimi ile anlık temas itmesi arasındaki fark gövdeye bir tekme verirdi. Pervane diskleri kablolar için katı sayılmaz, çünkü disk yalnızca palların süpürdüğü hacimdir. Pervane diskinden geçen bir kablonun gerçekte kesilmesi henüz modellenmiyor.

### Çalıştırmanın başı

Çalıştır'a basıldığında her şey durduğu yerden başlar. Zeminin içine yerleştirilmiş serbest bir parça (alt yüzüne göre konmuş bir Arduino, lehim pinleri 2,9 mm zeminde) ya da yalnızca birbirine bağlı bir parça grubu ilk adımdan önce zeminin üstüne konur. Grup en derin noktasına göre bütün olarak kaldırılır, eklemleri biçimini korur. Sabit bir parçaya ya da dünyaya bağlı bir grup yerinde kalır. Öyle olmasa zemin parçayı ilk adımlarda yukarı atar, ona takılı kablolar da saniyelerce sallanırdı. Kablolar ilk adımdan önce 1500 adıma kadar gevşetilir; duruma gelen kablonun gevşetmesi erken biter. Gevşetmenin son beşte biri kritik sönüme yakın sönümlenir (15/s): sallanan bir atlama kablosunun en yavaş salınımı 1 ila 2 Hz'dir, daha güçlü sönüm sarkmayı yarım saniyelik bir sürünmeye çevirir. Durgun yatan bir atlama kablosu böylece hemen uykuya geçer.

### Doğal frekanslar ve rezonans uyarısı

Mekanizma durduğu yerde doğrusallaştırılır: eklemlerin serbest koordinatlarında (menteşenin açısı, kızağın yolu, küresel eklemin üç dönüşü) $`M\,\ddot q + K\,q = 0`$. $`M`$ gövdelerin kütlesi ve dünya eylemsizliği eklemlerin Jacobian'larıyla; $`K`$ eklem yayları, konum sürüşleri, hobi servonun konum döngüsü (bandı boyunca durma torku) ve yerçekiminin eğriliği. Genelleştirilmiş simetrik özdeğer problemi $`M`$'nin Cholesky çarpanıyla ve Jacobi dönmeleriyle çözülür. Çift sarkacın iki modu kapalı biçimle, yaydaki kütle $`\sqrt{k/m}/2\pi`$ ile aynıdır; çözücü sarkacı bulunan frekansta sallar. Bir motorun mili (tur başına bir), dişli kutusundaki rotoru ve bir pervanenin turu ile pal geçişi bir doğal frekansın %10 içine girince ya da adım içinde onun üzerinden geçince `resonance_near` olayı çıkar; %15 uzaklaşınca yeniden kurulur. Modlar bir şey dönerken saniyede bir yeniden bulunur. Statik bir parçaya ya da dünyaya bağlı ağaçlar hesaba girer; serbest yüzen mekanizma, döngüyü kapatan eklem ve dişli bağları girmez.

### Kablonun uzaması ve kopması

Kesilmiş bir tel hiçbir zaman tam düz değildir, damarları da birbirine oturur. Çekilen tel önce bu kıvrımını açar: boyunun %0,5'i kadar, telin kendi ipinin yumuşak sertliğiyle. Sonra yükü bakır taşır. Düz telin eksenel sertliği bakırın E·A'sıdır (22 AWG'de 38,1 kN). Bakır akma dayanımında akmaya başlar, kalıcı uzamanın kareköküyle çekme dayanımına pekleşir ve kopma uzamasında kopar. Değerler ortak malzeme tablosundaki tavlı bakırın: 117 GPa, 70 ve 220 MPa, %45. Tavlı damarlar sünektir, yükü sonuna kadar paylaşır; iletken bakırının bütün dayanımını taşır. Yayımlanan değerle karşılaştırma: yumuşak 22 AWG 7/30 telin en az kopma yükü 17,2 lb, bakır kesitine göre 215 MPa; model 220 MPa.

Düzleşen telin bakır kuvveti katı çözücünündür. Tel iki fişi arasında tek yönlü (yalnız çeken), örtük bir yay olarak çözülür: boyu kıvrımın açıldığı yer, sertliği E·A bölü telin boyu, kuvveti en çok o anki akma kuvveti ve fişin tutabildiği kadar. Bu yüzden ağır bir yükü tutan ince tel de, hafif bir parçayı çeken kalın tel de kararlı çözülür. Gevşek tel çözücüye hiçbir şey vermez: adaları birleştirmez, düşen bir parçayı tutuyor sayılmaz. Tel bir parçanın çevresinden dolanıyorsa (parça bükümün içinde kalıyorsa) yolu o noktalardan geçer ve her fiş kendi dolandığı yere doğru çekilir, makaradaki gibi. Telin akması her adımda konumundan hesaplanır (geri dönüş eşlemesi). Kalıcı uzama kalır: yük kalkınca tel yalnız esnek kısmı kadar kısalır, ipi de o kadar uzun olur.

Telin fişin içinde kalan ucu (bir buçuk dilimi, bir jumper'da 41 mg) takıldığı parçayla gider ve onun ağırlığına, dönme direncine katılır; parçanın ağırlığının yüzde birinden azsa sayılmaz. Telden hafif bir parçayı tel durduğu yerde değil, hızının götürdüğü yerde karşılar: durduğu yere çekilen parça telin içinden sallanıp hiç durulmuyordu.

Bir fiş tutabileceğinden fazla çekilirse (Dupont fiş 3,5 N) o kuvvetle tutarak yuvasından kayar, 4 mm kayınca çıkar. İçindeki enerji bu kuvvetin 4 mm'deki işinden (14 mJ) az olan bir silkme fişi yerinden oynatır ama çıkarmaz. Lehimli uç çıkmaz; orada tel kopar. Kopma uzamasına gelen tel en çok çekilen fişin dibinden kopar, o fişi bırakır ve devresi açılır (`cable_broken`). 24 AWG bir jumper'ın fişi bakırı zorlamadan çok önce çıkar; aynı fişteki 36 AWG tel önce kopar (2,8 N).

Ani yük durağan yükten çok daha fazla çeker. 2 kg'lık bir ağırlık 30 cm'lik 22 AWG telde kalıcı uzama bırakmadan asılı durur. Telin 5 cm gevşeğinden düşerse onu %15,1 uzatır (51 N'a kadar çekerek). 25 cm'den düşerse teli koparır: tel kopana kadar o kadar enerji alamaz.

### Kablo yolu, delikler ve sürekli çarpışma

Bir kablo yalnızca gerçek bir telin gidebileceği yerden gider:

- **Yol bulma:** Fişlerin çevresindeki boşluk hücrelere bölünür. Bir katının (ya da zeminin) merkezine telin yarıçapı artı hücrenin üçte biri kadar yaklaştığı hücre doludur; 2 mm'lik bir duvar bile 4 mm'lik hücrelerden bir katmanı kapatır. Boş hücrelerin en kısa zinciri (A*) bulunur, sonra gerilir: düz çizginin hiçbir katıya değmediği yerde düz gider. Kaba ızgara dar bir açıklıktan (10 mm'lik bir kablo deliği, iki servo arası) geçemezse daha ince ızgarayla yeniden aranır; bulunan yol kesin ışın testiyle doğrulanır. Tel yola, her köşesine bir parçacık düşecek biçimde serilir; böylece hiçbir parçası dolandığı katının köşesini kesmez. Otomatik kablo boyu bu yolun %10 fazlası artı 15 mm'dir.
- **Fiş çıkışı:** Tel pinden parçanın yukarı ekseninde çıkar; orada başka bir parça varsa (bir plakanın altındaki motorun uçları) parçanın ekseninden ilk açık yönü seçer. LED ya da ampul yukarı ekseni boyunca ışık verir, bacakları arkasındadır: teli ters yönden, bacaklarından çıkar. Böylece bir gövdenin duvarındaki deliğe oturtulmuş lamba gövdenin içinden kablolanır, merceğinin önünden değil.
- **Gerçek delikler:** Kabukta `holes` ile işaretli bir duvar, deliğin çevresindeki dört parçalı çerçevedir (`hole`, `hole.z`, `hole.u`; tek bir yüz için `hole.+x.size` gibi). Tel ve itme çubuğu yalnızca açıklıktan geçer. Editördeki model de aynı tanımdan çizilir.
- **Açık modeller:** Modeli açık bir yüzey olan parça (su geçirmez değil: bir sac, bir yüzü eksik bir kabuk) öteki gövdelerle dışbükey zarfı olarak çarpışır. Tel ise yüzeyin kendisiyle, üçgenleriyle ve iki yanından karşılaşır; sıvı, buharın havası ve kumaş da öyle (açık bir kaba dökülen su içinde kalır, zarf onu dışarı atıyordu). Zarf parçanın kendi boşluğunu doldurur: böyle panellerden kurulu bir gövdenin kabloları bütün panellerin zarflarının içinde kalıyor, fişleri arasında açık yol bulunmuyor, her adımda hepsi birden itiyordu. Tel boşlukta, duvarın iç yüzüne yaslanarak ya da dışında durur; bir sac hangi yana bakarsa baksın teli taşır. Yüzeyin, telin dışına itileceği bir içi yoktur; bu yüzden onu kesen geri alınır: bir yüzde durdurulan tel parçacığı, yanındaki yüzün izin verdiğinden öteye kaymaz; uçları bir kenarın iki yanında kalıp paneli kesen bir tel parçası da o alt adımdaki hareketinde kesmediği yere döner.
- **Geçitler:** Tel bir parçanın ancak içinden serilebiliyorsa (fişi parçanın duvarının arkasında, lambanın ucu takıldığı panelden çıkıyor, kutuda kablo deliği yok) o parçayı orada geçer: kesişme yerindeki tel parçacıkları o parçayla karşılaşmaz, telin geri kalanı karşılaşır. Gerçek telin orada bir açıklığı vardır. Yerinden oynayabilen bir parça açıklığından telde asılı kalır: düzleşen tel fişten açıklığa, oradan öbür fişe gider; bakırı da kıvrımı da parçayı fişleri çektiği gibi çeker (12 cm telde 20 g ile 1 kg arası: statiğin m·g bölü iki eğimine %0,6 içinde). Hiç açık yolu olmayan kablo yine bildirilir.
- **İçi boş borular:** `tube.wall` (m) verilen bir silindir iki ucu açık bir borudur: 16 duvar parçasıyla çarpışır, boru eylemsizliğine sahiptir. Bir roketin motoru gövde borusunun deliğinde merkezleme halkalarıyla durur.
- **Sürekli çarpışma:** Bir tel parçacığının bir alt adımdaki hareketi, gövdenin kendi çerçevesinde (gövde de hareket etmiş olabilir) bir katıya girerse eriştiği yüzde durdurulur. 1 cm'lik bir hareket 2 mm'lik bir duvarı tek adımda geçer; yalnızca dışarı itme teli öbür taraftan çıkarırdı. İki parçacık arasındaki parça telin yarıçapında bir kapsül olarak ele alınır: ayırıcı eksenlerle onu en kısa yoldan dışarı çıkaran itme bulunur. Deliğin üst kenarına çekilen bir tel duvarın içinden değil, deliğe geri kayar. Bu temaslar uzunluk düzeltmesinden sonra bir kez daha uygulanır, böylece köşeden dönen gergin bir telin kirişi köşeyi kesmez.
- **Adım sırası:** Kablolar gövdelerden sonra adımlanır ve temasları parçaların o anki yerine göre çözülür. Önceden kablolar önce adımlanıyordu: 12 m/s'deki bir uçağın içindeki tel gövdenin 12 mm gerisinde kalıyordu. Fişlere çekiş bir sonraki adımda uygulanır.
- **Dayandığı parçalar çözümün içinde:** Telin uzunluğu ve sertliği çözülürken dayandığı parçalar da her turda birlikte çözülür. Ayrı çözüldüğünde gergin tel her adımda parçanın içine çekiliyor, temas onu bir adımda bir yüzden, ötekinde yandaki yüzden geri çıkarıyordu; kenara dayanan tel hiç durmuyordu. Bir tel parçasını dışarı iten düzeltme iki ucuna kaldıraç kollarıyla paylaştırılır ve parçaya tepkisi aynı doğruda uygulanır; iki uca eşit verildiğinde asılı kısım her adımda enerji kazanıyordu. Çözümün içinde tutulan parçalar yerinde duranlar ve telin kendi gövdesininkilerdir; hafif, serbest bir parça (telin üstündeki pul) telden sonra, kendi kütlesiyle karşılaşır.
- **Sürtünme:** Telin parçacıkları da, iki parçacık arasında bir kenara dayanan ortası da sürtünür ($`\mu = 0{,}5`$). Çözümün sonundaki son uzunluk düzeltmesi yatan teli değdiği yüzeyde kaydırırdı; bu yüzden itmelerin o adımda henüz kullanılmamış sürtünme payı bir kez daha uygulanır ve tel yattığı yerde kalır. Masanın kenarından sarkan bir telin tutunabildiği en uzun sarkan pay Euler–Eytelwein bağıntısınındır: sarkan ağırlık masada yatanın en çok $`\mu e^{\mu\pi/2}`$ katıdır ($`\mu = 0{,}5`$ için boyun %52'si; 10 mm'lik parçalara bölünmüş 0,6 m'lik tel %47–55'inde kayar).
- **Sönüm ve hava:** Telin kendi (malzeme) sönümü uçlarına göre bağıl hareketine etki eder, dünyaya göre değil; dünyaya göre sönüm 12 m/s'deki bir uçağın içindeki teli yaklaşık 4 g ile geriye iterdi. Hava sürüklemesi ayrıdır ve gerçektir: akışa dik bir silindir (Cd ≈ 1,2), açıktaki tel için rüzgâra göre, iki fişi de kapalı bir gövdede olan tel için o gövdeyle taşınan havaya göre.
- **Gövdeyle taşınan teller:** İki fişi aynı rijit gövdede olan ve çevresinde o gövdeden başka bir şey (durulurken 1 mm içinde) bulunmayan bir tel, gövdeye göre 0,2 s durduktan sonra gövdeyle birlikte taşınır. Bu, gövdenin hissettiği etkin yerçekimindeki (g − a, gövde çerçevesinde) değişim telin en derin noktasını 3 mm'den az sallayacak kadar küçük kaldıkça sürer: asılı tel iki ucundan geçen doğrunun çevresinde döner, o nokta da doğrunun altındaki derinliği kadar bir kolla, değişimin g'ye oranı kadar oynar. 70 mm derin sarkan bir halka g'nin yirmide birinde bırakılır; 10 mm derin bir tel beşte birinde de taşınır. Bunun dışında tel yeniden adımlanır (kalkış, dönüş, iniş). Düz uçuşta bir uçağın kablolaması, tezgâhta duran bir kablo gibi hesap tutmaz. Yolu boyunca **kelepçelenmiş** bir tel gövdeye kablo bağlarıyla tutulur, kendi ağırlığıyla asılı durmaz: koşudan önce döşendiği yol boyunca durulur, çevresinde gövdesinden başka bir şey olmadığı anda, beklemeden ve her ivmede taşınır; ancak başka bir şey 1 mm yakınına geldiğinde yeniden adımlanır. Kırk kelepçeli telden oluşan bir araba tesisatı 0,4 g'lik kalkış boyunca taşınır; kırk gevşek tel aynı kalkışta serbest kalır ve sallanır.
- **Taşınan tel neyi hisseder, yakın olan nedir:** Gövdenin ivmesi 20 ms üzerinden alınır. Tek adımlık bir sarsıntı (bir derzden geçen teker, bir milisaniye boyunca 0,15 g) telin hızını saniyede bir milimetre değiştirir ve teli bıraktırmaz. Telin kendi gövdesinin duvarının arkasındaki parça (davlumbazın ardındaki teker) tele erişemez ve yakın sayılmaz; zemin de öteki parçalar gibi sayılır. Yakınlık sınırı 1 mm artı telin o andaki ivmede sallanabileceği yoldur (en çok 4 mm).
- **Denenmiş ivmeler:** Bırakılan bir tel çoğu kez hiç sallanmaz: kısa ve serttir ya da bir parçaya yaslanır. Hangi ivmelerde kımıldamadan durduğu (en çok on iki) tutulur; bunların arasında kalan bir ivme de yenisi sayılmaz, çünkü teli tutan itmeler iki yükün karışımında aynı oranda karışır. Tel ancak bunların dışına çıkan bir ivmede yeniden bırakılır, yattığı yer değişirse hepsi unutulur. İki duvar arasındaki tel aynı kalkış ve duruşun ikinci turunda hiç adımlanmaz (ilk turda 441 adım); boşta asılı tel her turda sallanır.
- **Erişim dışındaki parçalar:** Bir parça tele sınır küresiyle yakındır; bir montajda çoğu parçanın küresi telin tamamını içine alır. Her tel parçacığına, bunlardan hangilerinin bir tel parçasının yarı boyu, telin yarıçapı ve 4 mm'den uzakta kaldığı bir kez sorulur; bunlar o parçacık için, tel ile parça birbirine göre 4 mm oynayana dek dışarıda bırakılır. Oynama, telin takılı olduğu parçadan bakılarak ve ikisi de telin son adımlandığı andaki yerinde alınarak ölçülür (gövdeler bir adım ilerdedir: 10 m/s'de bir santimetre). Parçacığın karşılaşabileceği hiçbir şey dışarıda kalmaz; tel, her parçanın sorulduğu durumdakiyle bit bit aynı yerde durur.

### İp ve makara

Çekirdekte bir bağ (ip, tel) yolu üstündeki parçalara sarılabilir: makara, tambur, çivi, baba. Sarıldığı parça ipi bir çember boyunca taşır (yarıçapı, ekseni ve ipin hangi yönden döndüğü). Yol A ucundan ilk çembere düz, her çemberin yayı üstünde, iki çember arasında düz, B ucuna gider. Her çember kendi düzlemindedir; uçlar ve öbür parçalar o düzlemin yanında nerede durursa dursun, parçanın ekseni boyunca bakınca düz parça çembere teğettir (oluğunda duran ip gibi). İpin parçalarına verdiği, boyunun onların yerine göre tam türevidir; eğik duran makaralar ondan ne momentum ne enerji kazanır. Teğet noktaları her alt adımda parçaların yerinden bulunur, yaylar onlarla yürür. Yay kaldığı yerden sürer: tambur ipi tur tur sarar, ipin ayrıldığı parça ip ona yeniden yaslanana dek atlanır, tamburun çemberi içinde ona bağlı uç kenardan tutar; ip bitince öbür yana sarılır. İpin içinden geçtiği delik yolun bir noktasıdır; ip oradan, kalanı nereye çekiyorsa o yöne sürer. İki tür satır vardır:

- **Boy:** tek yönlü (ip yalnız çeker), ipin yayı boyunun ötesinde. İtmesi ipin her yerindeki gerilmedir; uçlara ve sarıldığı her parçaya, yaslandığı yerden etki eder: makara yükünü taşır, kolun ucundaki makara kola orada yük verir.
- **Kaymasızlık:** her sarılmada bir tane. İpin parçaya akışı, parçanın teğet noktasındaki jant hızına eşittir. İtmesi iki yandaki gerilmelerin farkıdır ve parçayı döndürür. Kapstan bağıntısıyla sınırlıdır: gergin yan gevşek yanın en çok e^(μθ) katıdır (μ ip–parça sürtünmesi, θ ipin yattığı açı); sınır aşılınca ip kayar.

Böylece makaranın ataleti, ip–makara sürtünmesi ve kayması, palanganın mekanik avantajı ayrı bir bağıntı yazılmadan aynı denklemlerden çıkar (`RopePulleyTests`):

| Düzenek | Analitik | Ölçülen |
| --- | --- | --- |
| Atwood, 1 ve 1,5 kg, yatakta 1 kg makara | a = (m₂ − m₁)·g / (m₁ + m₂ + I/r²) = 1,635 m/s² | 1,638 m/s²; jant ipin hızında |
| Sürtünmesiz sabit makara | (m₂ − m₁)·g / (m₁ + m₂) = 1,962 m/s² | 1,965 m/s² |
| Kapstan, μ 0,3, π sarılma (e^μθ = 2,566), 2 : 1 | tutar | 0,0002 m/s² |
| Aynısı, 3 : 1 | g·(m₂ − e^μθ·m₁) / (m₂ + e^μθ·m₁) = 0,764 m/s² | 0,780 m/s²; gerilmeler tam e^μθ oranında |
| 2 : 1 palanga, 2 kg hareketli makara, 1,5 kg ağırlık | g·(m_b − m_p/2) / (m_b + m_p/4) = 2,453 m/s² | 2,457 m/s²; yük ağırlığın yolunun yarısını alır |
| Bir ucu mafsallı 1 kg kiriş, öbür ucunda pime sarılı (ya da delikten geçen) ip | m·g/4 = 2,4525 N | 2,4525 N |
| 0,5 m ipte ağırlık, pim boyunca 50 mm yana çekilmiş | sarkacın çeyreği, 0,3548 s | 0,3546 s |
| Baba, μ 0,15, iki buçuk tur, tuttuğundan %5 fazla | 0,2 s'de 47,85 mm/s hızlanır | 47,86 mm/s |

İp değdiği parçaları tek adada birleştirir; çarpma anında satırları eklemler ve temaslarla birlikte, sonuna kadar çözülür. Dünyanın mekanik ipi (`WorldRope`, API'de `world.edit` içinde `add_rope`) bunu kullanır: uçları parçaların kendi çerçevesindeki noktalara (ya da dünyaya) bağlanır, sırayla verilen parçaların çevresinden döşenir. Sertliği ipin E·A'sı bölü boyudur; boyu verilmezse çalışma başlarken tam gergin döşenir, dönme yönü verilmezse ipi parçanın içinden değil çevresinden büken yön seçilir, yarıçap verilmezse parçanın kendi yarıçapı alınır. Dünyada yatağa takılı 1 kg makaradan geçen 1 ve 1,5 kg'lık kutular 1,638 m/s² ile iner (analitik 1,635), API'yle kurulan sürtünmesiz sabit makarada 1,965 m/s² (1,962). Elektrik kabloları eskisi gibi büküldükleri noktalardan geçer ([tasarım](../gelistirici/tasarim/ip-makara.md)).

### Tutarlılık denetimi

Birbirine bağlı parçalar birbirleriyle çarpışmaz, çünkü bağlantı yüzeylerinde değerler. Bu yüzden bağlandığı güvenlik duvarına yarısı gömülü bir motor fizikte hiç fark edilmezdi. Denetim çarpışma süzgecinin gizlediğini raporlar:

- **gömülü:** Bağlı iki parça 1 mm'den fazla iç içe (yataklı parçalar hariç: mil yatağın içinden geçer). Kart ve modüllerin altındaki pin ve bacaklar 2,9 mm iner; bir kart yüzeye bu pinlerin üstünde konur.
- **kablo:** Bir tel bir katının içinden geçiyor, ya da bir fiş başka bir parçanın içinde kalıyor.
- **yol yok:** İki uç arasında bir katının içinden geçmeyen yol yok (deliksiz kapalı bir kutu).

Denetim simülasyon başlarken **Olaylar** sekmesine, anlık görüntü günlüğüne ve tüm şablonların çakışma raporuna (`--overlap-report`) yazılır. Bilinen sınır: dolu bir kart dışbükey zarfıyla çarpışır. Bileşenlerinin arasından geçen bir tel zarfın içinde sayılabilir.

### Manyetik alan

Bir dünyanın bütün kaynakları tek bir alanda toplanır, her noktada okunur (`MagneticFieldAt`):

- **akım taşıyan kablo**: ipinin her düz parçası Biot–Savart'ın sonlu doğru parçası çözümüyle, akımı devrenin çözdüğü gibi A ucundan B ucuna; bakırının yarıçapı içinde alan eksende sıfıra iner, yuvarlak iletkende Ampère yasasının verdiği gibi;
- **bobin** (solenoid, tutucu elektromıknatıs): sarımı × akımı boyuna yayılmış, sargısının ortalama yarıçapında sonlu bir solenoid, parçanın Z ekseni boyunca;
- **kalıcı mıknatıs**: düzgün mıknatıslanmış silindir, yan yüzünde Br/μ0 yüzey akımı; sonlu solenoidin alanı içte ve dışta kapalı biçimlidir (Derby ve Olbert, Bulirsch'ün genel tam eliptik integraliyle);
- **Dünya**: ortamın alanı (şiddeti, eğimi ve sapması).

Darbeli bir beslemede (PWM) cisimlerin adımı darbenin yalnız bir yerini görür. Bu yüzden alan, akımın son adım boyunca ortalamasıyla; demirin ve tellerin birbirini çekmesi, akımın karesinin ortalamasıyla hesaplanır (`PulsedMagnetTests`: 490 Hz–5 kHz arasında, darbenin her fazında %1 içinde).

Kablonun akımı her parçasında I·dl × B kuvveti görür (dört Gauss noktası; başka bir tele yakın parça aradaki boşluk kadar kısa alt parçalara bölünür): akımları aynı yönde iki kablo birbirini çeker, gidiş ve dönüş kabloları birbirini iter. İtiş ipin parçacıklarına, fişlerin payı takılı oldukları parçaya verilir; mıknatıs ya da bobin de parçaların kollarının döndürmesiyle aynı kuvvetle geri itilir. Pusula aynı alanı bulunduğu yerde, Dünya'nınkinin üstüne okur; doğrusal Hall sensörü (SS49E) yazılı düz yüzünden (+Y) geçeni: alansızken beslemesinin yarısı, 5 V'ta 1,4 mV/G, ±1000 G ötesinde doyar. Çizim için `MagneticFieldLines` her mıknatıstan ve bobinden geçen, akım taşıyan her telin çevresinde dolanan çizgileri izler; `MagneticFieldSlice` bir düzlem üzerindeki alanı verir.

Bir telin ötekilerden gelen alanı onların durduğu yerde amper başına saklanır; itişi ağırlığının binde biri kadar değişebilecek kadar oynadıklarında yeniden kurulur. Oynama tellerin birbirine göre yerinden ölçülür: hepsinin birlikte kaydığı yol (bir dronun telleri onunla uçarken) hiçbir itişi değiştirmez. Başka bir telin 3 mm içindeki parçaları (kesişme) durdukları gibi alınır ve birbirlerine göre oynayıp itişlerini toplamda bu binde birin dörtte biri kadar değiştirebilecek olana dek tutulur; her biri o parçanın kendi aralığına göre bölünerek tümlenir. Mini dron 2 m/s ile taşınırken 500 adımda 3993 yerine 768 kez kurulur. Olası en büyük itişi bu binde birin altında kalan çiftler atlanır. Sınırlar: telin kendi alanının kendisine etkisi (çember kuvveti) yok; bobinde demir çekirdek yok. İki mıknatıs birbirini kutuplarına göre çeker ya da iter ve çevirir: birinin mıknatıslanması yan yüzeyindeki akım tabakası (M = Br/μ0) olarak ötekinin tam alanında halkalara bölünür, her halkanın I·dl × B'si toplanır; on iki boyuttan uzakta iki dipol olarak. Birbirine yapışan iki küçük mıknatıs hizalarının çevresinde saniyede binlerce kez salınır; adım bunu izleyemediğinden tork, mıknatısı o adımda alanından saptığı kadar döndürecek olanla sınırlıdır.

**Mıknatıs çifti:** iki mıknatıs kutuplarıyla iter, çeker ve birbirini döndürür. Kuvvet, dar olanın yüzey akımının ötekinin alanında gördüğü I·dl × B'dir: boyunca 8–16 Gauss noktası, çevresinde 24–64 nokta, yüzeyler yaklaştıkça çoğalır (10 µm'den %0,6, yarıçapın onda birinden %0,01 içinde). Kutuplar kaplamanın altındadır: değen iki mıknatıs arasında 20 µm kalır. Yaklaşan bir çift değmeden hemen önce milisaniyede milimetrelerce yol alır, bu yüzden kuvveti her alt adımda bulundukları yerde yeniden bulunur. Alt adım, çekmenin dikliğinin ve burmanın verdiği salınımın yirmide birinden uzun olmaz; duran çiftin yükünü teması taşır, kendi alt adımına gerek kalmaz. Çelikle mıknatısın ve bobinin çekmesi de böyle hesaplanır. Ø10 × 5 mm N42 bir çift, 6–10 mm'den alanın verdiği enerjiyle buluşur (%4 içinde), yan yana geldiğinde birlikte kalır ve değerken formülün verdiği 31,9 N'nin onda dokuzunu tutar, onda birini aşınca kopar (`MagnetPairTests`). Kuvvet milisaniyede bir bulunurken on iki çiftten on biri çarpışıp aldığından çok enerjiyle birbirinden fırlıyor, değen çift yarı yükte kopuyordu.

### İndüksiyon

Sargı (**Sargı (hava çekirdekli)** parçası, solenoidin ve tutucu elektromıknatısın sargısı) devrede bakırının direnci, kendi endüktansı ve indüklenen gerilim olarak seri durur:

- **İndüklenen gerilim:** her adımda e = −dλ/dt; λ dışarıdakinin sarımlarından geçen akısı. Devre önce, cisimler ardından aynı milisaniyeyi ilerler: gerilim o milisaniyenin akı değişimidir (parçaların başındaki hızından öngörülür, şaşan kısmı sonrakine eklenir), mıknatısa gelen itme de o sürede geçen ortalama akımın yolun ortasındakidir. Devrenin aldığı, milin yitirdiğidir: 12 rastgele jeneratörde %2 içinde, çoğunda %1'in altında (`RandomLabGeneratorTests`). Mıknatısın akısı çemberden çembere gelir (sargının sarımlarıyla mıknatısın yüzey akımı arasında Neumann integrali); kablonunki sargının kesiti üstünden. Sargının içinden geçen ya da önünde dönen mıknatıs gerilim üretir; yüklüyse akımı mıknatısı frenler.
- **Endüktans:** havada Nagaoka katsayısı × μ0·N²·π·a²/ℓ. Demirliyse demir devresinin taşıdığı akımdaki ve aralığındaki artımsal endüktansı; demir doydukça düşer. Aralığı kapatan piston geri EMK indükler.
- **Transformatör:** birbirine yakın sargılar devrede karşılıklı endüktanslarıyla örtük bağlanır. M konumlarından ve yönelimlerinden çemberden çembere Neumann integraliyle gelir: eş eksenli iki sargıda Maxwell'in halka formülüyle, her yönelimde birinin alanının ötekinin sarımlarından geçen akısıyla aynı; ters çevrilende işareti döner, yan yanada negatif, dik durunca sıfır (`CoilCouplingTests`). Kısa devre ikincilin akımı birincilinkine karşı akar (Lenz) ve birincil, ikincilin kendine yansıyan empedansını görür. Sargılar kımıldamadıkça M yeniden hesaplanmaz.
- **Devre bobini:** dünyaya konan bir **Bobin** de sargıdır. Gövdesinde, kendi endüktansını havada verecek kadar sarım, ekseni gövdesinin uzun kenarı boyunca (çekirdeği hava sayılır). Yan yana iki bobin ya da bir bobin ile bir sargı transformatördür; yanından geçen mıknatıs bobinde gerilim indükler.
- **Girdap akımı:** bakır, alüminyum ya da pirinç boru (`tube.wall`) halkalar yığınıdır: her biri 2π·r/(σ·w·h) direnci ve endüktansıyla, Maxwell'in eş eksenli halka formülüyle birbirine bağlı. Boru boyunca giden mıknatıs halkaların akısını değiştirir, akımları onu frenler (örtük, hafif mıknatıs kalın boruda salınmadan oturur), ısıları boruya geçer.

Sınırlar:

- girdap borusundaki mıknatıs borunun ekseninde olmalı;
- plaka ve diskte henüz girdap akımı yok;
- sargının demiri dışarıdaki akıyı toplamaz.

### Kıvılcım ve ark

Tek ark modeli erimiş telin kopan uçlarına, sigortanın teline ve açılan kontaklara hizmet eder. Elektrot düşümleriyle (gümüş 12 V, bakır 13 V) artı sütununun gerilimiyle yanar, en küçük akımının (0,4 A) altında söner; düşümlerin ısısı elektrotları eritir. Sütunun gerilimi aralıkla artar, akımla azalır; yedi laboratuvarın ölçümlerine uydurulan bağıntılardan gelir (J. Paukert, 1993): 1 mm'de 36,32·I⁻⁰·¹²⁴ V, 5 mm'de 71,39·I⁻⁰·¹⁸⁶ V, 10 mm'de 105,25·I⁻⁰·²³⁹ V. Anahtarın gümüş kontakları 0,5 m/s ile 0,4 mm, röleninkiler 0,7 mm açılır; röle böylece veri sayfasındaki eğrinin yüklerini (25 V DC 10 A, 40 V 2 A, 56 V 1 A; 230 V AC 10 A) keser:

- **Erimiş köprü:** en küçük ark akımı kadar akım taşırken ayrılırlarsa hemen ark çekerler.
- **Endüktif sıçrama:** daha küçük bir akım kesilince bobinin sıçraması aralığın 10 pF'ını hava delinene kadar doldurur. Delinme Paschen yasasıyla (A = 11,25 /(Pa·m), B = 273,75 V/(Pa·m), γ = 0,01) ya da mikro aralıkta 75 V/µm alan emisyonuyla, hangisi küçükse, ama arkın kendi düşümünün (gümüşte 12 V) altında olmaz: daha azıyla yanan bir şey yoktur. Kıvılcım atlar (`gap_breakdown`).
- **Baştan açık:** koşu başlamadan açık olan kontaklar tam yolları kadar ayrıktır (0,4 mm, birkaç kilovolt); yalnız koşu içinde ayrılan kontaklar sıfırdan açılır.
- **Süren ark:** devrenin yanık tuttuğu ark (0,4 mm'de 48 V DC) kontakları bütün ısıtır; ısı yaylarından ve uçlarından (0,02 W/K) kaçtığından hızlı gelirse eriyip giderler ve bir daha değmezler (`contacts_worn`). Kısa bir ark yalnız yüzeyi eritir, eriyenin on binde 2,7'si savrulur, gerisi yerinde donar: 230 V AC 10 A yüz bin kez açılabilir. Serbest geçiş diyotu sıçramayı, dolayısıyla kıvılcımı önler.

### Kontak sıçraması

Düğmenin, anahtarın ve rölenin hareketli kontağı sabit kontağa çarpar, geri seker ve yeniden çarpar. Her sekiş bir öncekinin, çarpışmanın geri verdiği kadarıdır (0,5–0,85). Sekiş ilkinin %4'ünden kısalınca kontak oturur.

| Parça | Ortalama sıçrama |
| --- | --- |
| Düğme, anahtar | 1,5 ms |
| Mikro anahtar | 0,6 ms |
| Dilcikli (reed) anahtar | 0,1 ms |
| Makaralı ve dilli anahtar, acil durdurma, emniyet rölesi | 1 ms |
| Röle, NO (bobinin kapattığı) | 1 ms |
| Röle, NC (yayın kapattığı) | 2,6 ms |

- **Her işletme ayrıdır:** süre ortalamanın 0,4–2,2 katıdır; bir basışta kontak 6–13 kez, birkaç mikrosaniyeden bir milisaniyeye kadar ayrılır. Aynı koşu yeniden koşulunca aynı sıçrar.
- **Açılırken** kontak yarı yarıya temiz ayrılır, öbür yarısında yarım süreyle sıçrar.
- **Yük altında** her ayrılış kendi arkını çeker ve kontağı aşındırır.
- Parçanın **Kontak sıçraması** değeri ortalama süredir; 0 temiz değişen bir kontaktır.

Süreler ölçümlerdendir: J. Ganssle'ın 18 anahtarda 300'er basışlık ölçümü (ortalama 1,56 ms, en çok 6,2 ms; bir röle kapanırken 0,41–1,08 ms, bırakırken 2,3–2,9 ms). Dilcikli anahtarınki veri sayfasındandır (en çok 0,3 ms). Testi: `ContactBounceTests`.

## Çarpışma şekilleri

```mermaid
flowchart TD
    M["Parçanın 3D modeli"] --> V["Köşe noktaları<br/>(nesne çerçevesinde)"]
    V --> T{"İnce parça mı?<br/>(iki kısa kenar < 4 mm)"}
    T -- "evet: bacak, pin, kablo" --> X["Atlanır"]
    T -- "hayır" --> C["Çarpışma sınırına kırpılır"]
    C --> H["Dışbükey zarf<br/>(en çok 120 köşe)"]
    H --> B["Katı cisim<br/>kütle merkezi ve eylemsizlik zarftan"]
```

| Nesne | Çarpışma şekli |
| --- | --- |
| Kutu, plaka | Kutu (tam) |
| Silindir, tekerlek | Silindir (tam, analitik) |
| Küre, bilye | Küre (tam) |
| Katalog parçası, kart, kanat | Kendi 3D modelinin dışbükey zarfı |
| Modelleyiciden ya da içe aktarılan model (STL/OBJ) | Ağın kendisi: dışbükeyse zarfı, içi boşsa (tepsi, kap, boru, U braket) dışbükey parçaların birleşimi |
| Sabit engel, arazi | Kutu / üçgen ağ (BVH ile) |

Görmek için: **Görünüm → Çarpışma şekilleri (dünya)**.

### İçi boş parçalar: dışbükey parçalara ayırma

Tek bir dışbükey zarf, tepsinin ya da borunun içini doldurur; içine hiçbir şey konamaz. Bu yüzden kapalı bir model ağı, zarfı gövdeyi belirgin biçimde aşıyorsa dışbükey parçalara ayrılır ve çarpışma bu parçaların birleşimiyle hesaplanır. Kütle, kütle merkezi ve eylemsizlik ise her zaman ağın kendisinden gelir.

Bir parçanın "boşluk payı", zarfının gövdeden ne kadar büyük olduğudur:

```math
E = V_{\text{zarf}} - V
```

Ayırma açgözlüdür: $`E`$ değeri en büyük olan parça bir düzlemle iki kapalı parçaya kesilir (kesit yüzeyleri kapatılır, kesitteki delikler açık kalır), her taraf kendi ayrı katılarına bölünür. Düzlem iki türden seçilir:

| Parçanın içi | Aday düzlemler | Seçim |
| --- | --- | --- |
| Az sayıda düz iç yüz (tepsi, braket, cep) | İçbükey kenarlara (iç köşelere) komşu yüzlerin düzlemleri | Kalan zarf hacmi en küçük olan; hacim hemen azalmasa da kesilir, çünkü her kesim bir iç köşeyi yok eder |
| Eğri iç yüz (delik, büküm) | Köşe koordinatlarındaki eksen düzlemleri ve en derin girintiden geçen düzlemler | $`\sum V_{\text{zarf}}`$ en çok azalan |

Her parçada $`E \le 0{,}03\,V_{\text{toplam}}`$ olunca ya da 24 parçaya ulaşınca durulur. Örnek: 2,5 mm duvarlı 90 × 60 × 30 mm tepsi tam olarak zemin ve dört duvar olmak üzere 5 parçaya, Ø40/Ø30 mm boru uzatılmış bir halka olduğundan tam olarak 32 prizmaya ayrılır (aşağıda). Bir parçanın `collision.tolerance` (izin verilen zarf fazlası, gövdenin hacminin yüzdesi) ve `collision.pieces` (en çok parça) değerleri bu sınırları kendisi için değiştirir.

**Yuvarlak delikler.** Bir delik gövdenin hacminin küçük bir kısmıdır, hacim payı onu kapatırdı: Ø10 aşağı ve Ø6 enine delikli 60 × 40 × 30 mm blok iki dolu parça çıkıyordu. Bu yüzden delikler önce ayrılır: her deliğin çevresindeki kare kesitli sütun kesilip alınır ve iç yüzleri deliğin çemberine değen sekiz dışbükey parçayla değiştirilir. Delik tam çapında açık kalır, iki yüzün arasında yarıçapın en çok %8'i kadar boşluk olur. Bir parçada en geniş 24 delik açık tutulur. Çevresinde bütün malzeme olmayan delik (kenara çok yakın ya da başka bir delikle kesişen) bu yolla alınamaz; kapanıp kapanmadığını `world.check` ve montaj denetimi söyler.

**Uzatılmış dış hatlar.** Bir dış hattın düz uzatılmasıyla oluşan katı (dişli, dişli kasnak, kam, plakadan kesilmiş braket; her yüzü bir eksen boyunca ya da ona dik, köşeleri iki düzlemde) düzlemle kesilmez, tam olarak ayrılır: üst yüzünün üçgenleri, birleşimleri dışbükey kaldıkça ikişer ikişer birleştirilir (Hertel–Mehlhorn), her dışbükey çokgen iki düzlem arasında bir prizma olur. Boşluğun hiçbir yeri doldurulmaz: evolvent dişlinin diş boşlukları açık kalır (12, 20 ve 60 dişte parçaların zarfları gövdenin %100,000'ü; diş başına iki parça). Hacim payıyla ve 24 parçayla açgözlü kesildiğinde boşluklar kapanıyor, dişler disk gibi buluşuyor ve sıkışıyordu. Bir parçanın zarfı bütün köşelerini taşır (128'e kadar), böylece evolvent yanaklar çizildiği gibi kalır. Kendi çizilen iki dişli (20 ve 30 diş), aralarında dişli bağıntısı olmadan yalnız temasla −20/30 oranında döner: ölçülen −0,6678, girme en çok 0,011 mm (`EvolventGearTests`).

İki gövde çarpışırken her parça çifti ayrı ayrı denenir; ışın (ultrasonik, LiDAR, kamera) ve kablo teması da parçalara göre hesaplanır, yani yukarıdan atılan bir ışın tepsinin iç zeminine çarpar.

**Kesimler yüzey değildir.** İki parçanın paylaştığı yüz, gövdenin bir yüzü değil yalnız bir kesimdir. Bir parçanın en yakın çıkışı orada aranmaz, kesimin ötesine bakan bir temas da komşu parçanındır; böylece düz bir yüzdeki kesim çizgisi kenar sayılmaz. Yüzey sayıldıklarında, delikli bir plakada kayan blok bir kesime takılıp 6 mm yükseliyor ve plakadan düşüyordu; şimdi blok, pul, bilye ve silindir deliksiz plakadakiyle aynı yolu alır (50 µm içinde). 32, 128 ve 256 düz yüzlü bir borunun içine 1000 N ile bastırılan 3 g'lık bilye, silindir ve blok yüzeyde durur. Bir kenara boylu boyunca yaslanan silindir ona iki uçtan değer. 256 yüzlü halkaları ve sekiz bilyesi olan, 20 N yük altında 100 rad/s dönen bir rulmanda bilyeler, yuvarlanmanın verdiği 38,5 rad/s'ye karşı 34,9 rad/s ile dolanır ve yatağa en çok 39 µm girer (`HollowContactTests`).

Birbirine en çok iki eklemle bağlı parçalar (ör. motor – rotor – tekerlek) birbirleriyle çarpışmaz; montajın kendi iç teması gerçekte vida ve yuvalarla sağlanır.

## Malzemeler

Sürtünme ve sekme, iki yüzeyin malzeme çiftinden gelir (kauçuk–zemin, çelik–çelik, PLA–ahşap…). Bir malzemenin sekme katsayısı, rijit bir düzlemdeki sekmesidir (sertleştirilmiş çelik 0,92, dolu kauçuk 0,80, ahşap 0,45). Bir çift, her yüzeyin geri verdiği enerjiyi, çarpmanın ne kadarını üstlendiğine, yani esnekliğine göre verir (iki yüzey seri bağlı iki yaydır): $`e^2 = (e_a^2/k_a + e_b^2/k_b)/(1/k_a + 1/k_b)`$. Böylece kauçuk bir top sert her yüzeyde kauçuk gibi sekerken (ahşapta 0,78, betonda 0,79), çelik bir bilye betonda betonunkine yakın seker (0,62; beton zemine bırakılan bir rulman bilyesinde 0,60 ölçülür). Yumuşak ve enerji yutan zeminler (halı, çim, kum) ölçülmüş çiftlerini korur. Zemin bölgeleri (halı, fayans, kum) kendi sürtünmesini taşır. Kütle, hacim × malzeme yoğunluğu × dolulukla hesaplanır, isterseniz elle girilir. 0 kütle otomatik demektir (fizik menüsünün **Sıfırla**'sı da bunu yazar).

**Yaylanan parça.** Uzun ve ince bir parça (eninden üç, kalınlığından on kat uzun) vuran cismin altında eğilir, darbenin bir kısmını kendi titreşiminde tutar, doğrulurken vuranı geri fırlatır. Böyle bir parçaya 0,3 m/s ve üstü hızla gelen darbe sonuna kadar çözülür: parça, her biri ötekine kesitiyle bağlı dilimlerdir; onu tutanlar ve ona vuranlar yanında durur. Vuran cisim bu hesabın verdiği hızla yoluna devam eder. İki ayak üstündeki 3 mm alüminyum şerit 0,26 kg çelik bilyeyi hızının 0,83'üyle geri yollar, kalın çubuk 0,43'üyle; boşlukta ise bilye şeritle birlikte ilerler. Sekme, şeridin aldığı saniyenin yüzde birkaçına yayılmaz, bir anda olur. Geniş levhalar, hareketli parçalara bağlı parçalar ve o sırada başka bir şeye de değen cisimler yalnız malzemelerine göre seker.

**Kırığın görünüşü.** Gevrek bir parçanın çatlağı, başladığı yerdeki en büyük asal çekmeye dik gider; bunu eğilme ile burulma birlikte verir (kesitten ½·atan2(2τ, σ) kadar dönük). Sünek parça kesiti boyunca ayrılır. Yüzüne, kenarlarından uzağa vurulan ya da bastırılan bir levha (boyu eninden çok uzun olmayan, eni kalınlığının altı katı) yıldız gibi açılır. Levhayı dayanımına kadar eğen enerjide, $`\sigma^2 V / 18E`$, dört çatlak olur; sayı, vuruş enerjisinin buna oranının dördüncü köküyle, yani hızın kareköküyle artar. Cam ve akrilik levhalarda ölçülen de budur (Vandenberghe ve ark., Phys. Rev. Lett. 110, 174302); en çok 14. Katıları çatlakların düzlemleri keser; kütle, atalet ve çarpışma bundan gelir. Pürüzlü yüzey yalnız çizilen parçalarındır: camda başlangıcın çevresinde genişliğini gerilmenin verdiği ayna ($`\sigma\sqrt{r} = 2{,}7\,K_{Ic}`$), ötesinde pürüz; ahşapta lif boyunca kıymıklar; metalde çukurcuklar ve 45° dudak. Boyları parçanın kalınlığının paylarıdır, gerçek bir kırıktan ölçülmemiştir. İki yan aynı yüzeyi alır: ikisi de kapalıdır, birbirine oturur, hacimleri bütününkiyle 10⁻⁴ içinde aynıdır (`BrokenSurfaceTests`). Yüzey koşunun yanında yapılır; kimsenin bakmadığı koşu hiç yapmaz.

**Islak temaslar.** İki yüzeyin arasındaki su (içinde oldukları sıvı ya da birinin üstündeki yoğuşma veya çiy) onları yağlar. Orada olduğu sürece sürtünmeleri çiftin kuruya göre ıslak payıdır; film kuruyunca geri gelir. Her malzemenin bir payı var: pürüzlü, gözenekli bir yüzey suyu boşaltır (asfalt ve beton 0,85; lastik ıslak yolda tutuşunun yaklaşık 0,7'sini korur), pürüzsüz sert bir yüzeyi su yağlar (cam 0,40, fayans 0,45, metaller 0,60, buz 0,35), plastikler az değişir (0,85), PTFE hiç değişmez. Bir çift √(wa·wb) alır. Değerler sürtünme tablolarından tipik değerlerdir (kuruya karşı ıslak ya da yağlı); gerçek bir çift pürüze ve hıza göre değişir. Bir başkasına yaklaşan ıslak yamanın sıkışma filmi de vardır (bkz. Sıvılar).

**Statikten kinetiğe.** Yüzeyler birbirinin üstünden kaydıkça sürtünme statikten kinetiğe Stribeck eğrisiyle düşer: $`\mu = \mu_k + (\mu_s - \mu_k)\,e^{-(v/v_s)^2}`$, $`v_s`$ = 5 mm/s (hızla zayıflama, kuru temaslarda ölçüldüğü gibi). Duran bir gövde statik sürtünmesinin tamamına sahiptir; 10 mm/s ile kayan neredeyse kinetiktedir. Kayma hızı alt adımın başında, kuvvetlerinden önce okunur; eğimin çekişi onu hiç belirlemez. Yapış-kay buradan gelir: yayla sürüklenen blok μs·m·g'de kopar ve yay kuvveti 2(μs − μk)·m·g düşene dek kayar, döngü döngü. Sürtünme sıcaklıkla değişmez (lastiğin ısınması, camsı geçişine yaklaşan polimer, 0 °C'ye yaklaşan buz).

**Çiftin kendi eğrisi.** Bir dünya, bir malzeme çiftinin sürtünmesini kendisi verebilir (`WorldDocument.FrictionPairs`): statik ve kinetik katsayı, Stribeck hızı $`v_s`$, üs $`\delta`$ (ölçülmüş eğrilerde 1–2) ve yağlı çiftin viskoz terimi $`\sigma_v`$: $`\mu(v) = \mu_k + (\mu_s - \mu_k)\,e^{-(v/v_s)^\delta} + \sigma_v\,v`$. Verilmeyen değer tablonunkidir. Diğer çiftler tablodaki gibi kalır. Eğimde blok $`\tan\theta = \mu_s`$'ye kadar tutunur, kayan blok $`v^2/(2\,\mu_k\,g)`$'de durur, bantta yaya bağlı blok Coulomb kapalı çözümüyle yapışıp kayar, temasın katsayısı eğriyi birebir izler (bkz. [Doğrulama](../kullanim/12-dogrulama.md)).

### Geçersiz değerler

Hiçbir parçanın taşıyamayacağı bir değer simülasyonu bozmaz. Örneğin sayı olmayan (NaN) ya da 1e308 gibi saçma büyüklükte bir boyut, kütle ya da konum, NaN açılar, eklemin NaN noktası ya da ekseni, NaN ya da 1e308 yerçekimi. Bu değer okunduğu yerde, parçanın onsuz alacağı değerle değiştirilir; dünya belgesi değişmez. Kural şöyle:

- Sayı olmayan bir kenar en küçük boyuttur (2 mm). Bir kilometreden uzun kenar bir kilometre alınır.
- Kütle pozitif bir sayı değilse otomatik kütle kullanılır. Kütle 0,1 g ile bir milyon ton arasında tutulur.
- Konumun sayı olmayan koordinatı 0 alınır. Bin kilometreden uzak bir koordinat bin kilometrede tutulur.
- Açıları sayı olmayan parça döndürülmemiş alınır.
- Eklemin noktası sayı değilse parçanın merkezi, ekseni sayı değilse düşey eksen alınır.
- Yerçekimi sayı değilse Dünya'nınki alınır; ±10 000 m/s²'de (bin g) tutulur.

Dünyanın geri kalanı olduğu gibi çalışır. Değiştirilen her değer `WorldPhysics.InputIssues`'da listelenir. Örnek: "Kutu 2: kütlesi geçersiz (NaN kg); 0.079 kg alındı."

Önceden NaN boyut ya da kütle kurulumu durduruyordu. NaN eklem noktası ya da yerçekimi her cismin hareketini NaN yapıyordu. 1e308 kütle de kendi parçasınınkini. Doğrulama sayfası bunları 26 durumda sınar: her birinin yanında sağlam bir blok düşer.

## Geçerlilik aralığı

Modelin doğruluğu aşağıdaki aralıkta ölçülmüştür; her sayının testi [Doğrulama](../kullanim/12-dogrulama.md) bölümündedir.

| Konu | Model | Ölçülen | Model dışında kalan |
| --- | --- | --- | --- |
| Gövdeler | Katı cisim: parçalar eğilmez, uzamaz | Momentum ve açısal momentum makine hassasiyetinde korunur | Esneme, titreşim, kırılma öncesi şekil değişimi (gerilme ayrı, durağan bir FEM analizidir) |
| Zaman adımı | 0,5 ms alt adım, yarı örtük Euler (birinci derece) | Atılan cisim 1 s'de 2,45 mm önde; sarkaç periyodu 2·10⁻⁷ doğru | ~100 Hz'in üstündeki salınımlar (kısa, sert bir milin burulması) adımda çözülmez, sönümlenmiş gibi davranır |
| Temas | Sert ve çok sönümlü bir yay gibi davranan yumuşak kısıt: yük altında mikrometreler kadar iç içe geçer, eğik bir arayüzün basılan tarafı geri iter | Düşen kutunun merkezi 0,5 ms'de 29,999 mm, 4 ms'de 29,936 mm (teori 30); yirmi bloklu (2 m) yığının tepesi 20 s'de 0,029 mm kayar | Deformasyonlu temas alanı, yüzey pürüzlülüğü. Çok yüksek yığınlar: 0,5 ms'de otuz blok 1 mm kadar salınır, kırk blok yavaşça kayar; 2 ms'de on beş blok durur, yirmisi devrilir |
| Sürtünme | Coulomb, statik ve kinetik μ ayrı, malzeme çiftinden; temasın yapışık mı kayıyor mu olduğu adımın başındaki harekete bakar | Ahşap üstünde ahşap (μs 0,50): kutu 25°'lik eğimde (sınır 26,6°) 30 s'de 0,000 mm sürünür (2 ms'de 0,015 mm); 30°'de kopar ve 2,357 m/s² ile kayar (teori 2,356) | Yağlanma, sıcaklıkla değişen μ, yapış-kay titreşiminin frekansı |
| Kütle oranı | Ardışık itme (4 geçiş + 2 gevşetme) | 100 kat ağır bloğu taşıyan hafif blok zemine ve üstteki bloğa 0,16 mm gömülür | Eklem zincirleri tek sistem çözüldüğü için hafif halkalardan asılı ağır yükte eklemlerin açılması orana bağlı değildir (1:1'den 100 000:1'e 0,004 mm). Temaslar hâlâ ardışıktır: ağır bir yığının altındaki hafif blok, oran büyüdükçe daha çok gömülür |
| Eklemler | Hız düzeyinde kısıt + konum düzeltmesi | Sallanan beş halkalı zincirde ayrılma 0,05 mm (4 ms'de 0,54 mm); uzayda dönen menteşeli çift bir dakikada enerjisinin %0,5'ini, açısal momentumunun %1,5'ini kaybeder; kaotik çift sarkaç 1 ms adımda bir dakika boyunca salınım enerjisini %0,2 içinde korur; kütle merkezi sürtünmesiz menteşenin ekseninden 1 mm kaçık, 2000 rad/s dönen disk enerjisini korur | Menteşenin ve kızağın kendi boşluğu (dişli bağlarında ve servoda var) ve eklem esnemesi, dişli diş teması. Milinde 1° eğik rotor 2000 rad/s'de saniyede enerjisinin %3,5'ini kaybeder (örtük jiroskopik adım). Eklemlerin yumuşak adımından (240 Hz, yaklaşık 1500 rad/s) hızlı dönen ağır bir rotor, taşındığı serbest çerçeveyi kararsız kılar: 1 kg'lık çerçevede 2000 rad/s dönen 0,3 kg'lık disk çerçevenin 3,2 rad/s'lik yalpasını 0,3 s içinde 150 rad/s'nin üstüne çıkarır; dönüşten sert eklemler (0,1 ms alt adımda 2400 Hz) tutar. Daha yavaşta çerçevenin yalpası bir saniye içinde söner, gerçek bir jiroskopik gövde onu korur (30 g'lık bir drone'un dört 2500 rad/s pervaneyle 5 rad/s'lik yuvarlanması) |
| Yerçekimi | Sahne kendi yerçekiminin saatinde çözülür. k·g altındaki sahne 1 g'deki hareketin aynısını √k kat hızlı yapar. Bu yüzden g, 1 g'yi %5 aşınca alt adım √(g / 10,3 m/s²) kat kısalır, temasların ve eklemlerin sertliği o kat artar | 1, 10 ve 100 g'de eğimde kayma ivmesi ve durma yolu teorinin %0,15'i içinde. Beş küplü yığın durur, küpler birbirine 0,028 mm basar. Sarkaç periyodu %0,03 içinde, menteşe 4,6 µm açılır (1 g'de 4,4). Çelik cetvelin kök gerilmesi 10 g'de 103,6 MPa (teori 104,0) | Koşu √k kat yavaşlar: 100 g'de on kat, tavan olan 10 000 m/s²'de (bin g) 31 kat. Malzemenin bu yükte ezilmesi modelde yok, temasın sertliği malzemeden gelmez |
| Dişli dizileri | Bir gövde üzerinden bağlı katı bağlar her geçişte tek sistem (bantlı Cholesky) | 100 dişlilik dizide hız oranı 10⁻⁵ içinde; motor torku, yükün torkunun verim çarpımına (1/0,98⁹⁹) bölümünün %0,01'i içinde; son dişlinin açısı 2 s'de turunun %0,21'i kadar ayrılır (kalkıştaki sarsıntıdan) | Dişlerin teması ve esnemesi. Kapalı dişli döngüleri (fazla kısıtlı) bağ bağ çözülür |
| Kablolar | Kütleli ip (XPBD). Düzleşince bakırın esnemesi, akması ve kopması katı çözücüde tek yönlü bir yay | 22 AWG telin çekme eğrisi teoriyle aynı, %45,70 uzayıp 71,62 N'da kopar (teori %45,69, 71,62 N); 4 kg'ın bıraktığı kalıcı uzama %5,109 (teori %5,109) | Telin dolandığı parçaya taşıdığı yük (o parça yalnız telin kendi itişini alır); damarların tek tek kopması; ısınan bakırın dayanımı; telin ortasından kopması (en çok çekilen fişin dibinden kopar) |
| Hızlı cisimler | İnce ve hızlı cisimde alt adım artar (sürekli çarpışma) | Pervane ve mermi gibi parçalar duvarın öbür yanına geçmez | Ses üstü hızlar, darbe dalgaları |
