# Aerodinamik

## Atmosfer

Hava yoğunluğu, basıncı ve sıcaklığı Uluslararası Standart Atmosfer'den (ISA) yüksekliğe göre alınır. Troposferde:

```math
T = T_0 - L\,h, \qquad p = p_0\left(\frac{T}{T_0}\right)^{g/(R L)}, \qquad \rho = \frac{p}{R\,T}
```

$`T_0 = 288{,}15`$ K, $`L = 0{,}0065`$ K/m, $`p_0 = 101\,325`$ Pa, $`R = 287{,}05`$ J/kg·K.

## Sürükleme: yüzey yüzey

Bir cismin havaya karşı direnci üç kısımdan oluşur ve her biri gerçekte olduğu yerde hesaplanır:

| Kısım | Nerede | Katsayı |
| --- | --- | --- |
| Durma basıncı | Akışa bakan (öndeki) yüz | ayrık cismin basınç sürüklemesinin %70'i |
| Taban emmesi | Arkadaki yüz | %30'u |
| Yüzey sürtünmesi | Akış boyunca uzanan yan yüzler | $`C_f = 0{,}004`$ (türbülanslı levha, $`Re \approx 10^5\text{–}10^6`$) |

```math
\mathbf{F} = -\tfrac{1}{2}\,\rho\,(C_D A)(\hat{\mathbf{u}})\,\lvert\mathbf{u}\rvert\,\mathbf{u}, \qquad \mathbf{u} = \mathbf{v}_\text{cisim} - \mathbf{v}_\text{rüzgâr}
```

Tek başına bir cisim ölçülmüş $`C_D`$ değerini aynen korur (sürtünme bunun içindedir):

| Şekil | $`C_D`$ | Kaynak |
| --- | --- | --- |
| Küre | 0,47 | alt kritik $`Re`$ (10³–2·10⁵) |
| Kutu yüzü | 1,05 | düz yüzlü blok |
| Silindir, yandan | 1,0 | çapraz akış |
| Silindir, eksen boyunca | 0,9 | kısa silindir |
| Model gövdesi (zarf) | yüzlerinden | aşağıya bakın |

Modelleyiciden ya da dosyadan gelen bir gövdenin direnci, onu saran kutudan değil kendi yüzlerinden hesaplanır. Akışa $`\theta`$ açısıyla bakan bir yüz, izdüşüm alanı üzerinde $`C_p \approx 0{,}8\,\sin^2\theta`$ taşır (Hoerner'in ses altı ön gövde kestirimi): düz yüz 0,8, 20°'lik koni ≈ 0,09, ince bir ogive burun neredeyse sıfır. Arkada kalan yüzler $`0{,}15\,\sin^2\theta`$ taban emmesi görür; daralan kuyruk bu emmeyi geri kazanır, küt taban kazanmaz.

### Birleşik parçalar birbirini örter

Bir parçanın yüzünü ona bağlı başka bir parça kapatıyorsa, o yüz ne durma basıncı ne taban emmesi görür. Örtülme, her gövdenin her eksen yüzünde, gerçek çarpışma şekillerinden geçen çizgilerle ölçülür (12 × 12 örnek):

```mermaid
flowchart LR
    N["Burun konisi<br/>ön yüz: açık<br/>taban: borunun örttüğü"] --- B["Gövde borusu<br/>ön yüz: burnun örttüğü<br/>taban: açık<br/>yanlar: sürtünme"]
    B --- F["Kanatçıklar<br/>kanat kuvvetleri"]
```

Böylece bir roketin direnci "ayrı ayrı uçan parçaların toplamı" değil, burnun ön yüzü + kuyruğun tabanı + boyunca sürtünmedir. Örtülme, her gövdenin kendi boyutları üzerinde örneklenir; ince uzun bir boru da (Ø41 × 500 mm) doğru ölçülür. Doğrulama: burun + boru eksenel $`C_D`$ ayrı parçalarda 1,37 idi, birleşikte 0,64 (gerçek küt tabanlı roketlerde 0,5–0,7); ogive burunlu, üç köşeli kanatçıklı katı yakıtlı roket 0,62 (OpenRocket sınıfı kestirimler 0,5–0,7) ve uçuş boyunca böyle kalır; su roketinin tepe noktası 26 m'den 39,6 m'ye çıktı (yayımlanmış uçuşlar 30–50 m).

### Eğik akış

Her eksen, hızın kendi bileşeninin dinamik basıncını görür (Allen ve Perkins'in çapraz akış ilkesi). Kuvvet akışa tam ters olmak zorunda değildir; eğik duran düz bir yüz yana da iter:

```math
F_i = -\tfrac{1}{2}\,\rho\,(C_D A)_i\,\lvert u_i\rvert\,u_i \quad (\text{kutu, her eksen ayrı}), \qquad
\mathbf{F}_\perp = -\tfrac{1}{2}\,\rho\,(C_D A)_\text{yan}\,\lvert\mathbf{u}_\perp\rvert\,\mathbf{u}_\perp \quad (\text{silindirin yuvarlak kesiti})
```

Bu yüzden ince uzun bir gövdenin küçük hücum açısında ($`\alpha`$) yan akıştan gelen ek direnci $`\sin^2\alpha`$ ile büyür, $`\sin\alpha`$ ile değil: 2°'lik yalpa bir roketin direncini neredeyse değiştirmez. Küre her yönde aynı alanı gösterir ve tüm hızı görür. Model gövdelerinde kesitin yuvarlak mı düz mü olduğu, 45°'deki gölge alanı ölçülerek anlaşılır.

## Kanatlar: şerit teorisi + kaldırma çizgisi

Kanat açıklık boyunca şeritlere bölünür; şeritler uçlara doğru daralır (kosinüs aralığı), çünkü yük en hızlı orada düşer. Her şerit kendi yerel hava hızını görür ($`\mathbf{V} + \boldsymbol{\omega}\times\mathbf{r}`$), böylece yuvarlanma sönümü ve asimetrik tutunma kaybı geometriden çıkar.

Simetrik bir yüzeyde (kanat, yatay kuyruk) her şeridin çeyrek veter çizgisinde bir at nalı girdabı vardır: bağlı parçası şerit boyunca uzanır, iki bacağı akış yönünde sonsuza gider, şiddeti $`\Gamma_j = \tfrac12 V_j c_j C_{l,j}`$'dir. Bütün girdapların bir şeridin ortasında oluşturduğu aşağı akış (Biot–Savart) o şeridin indüklenmiş açısıdır:

```math
\alpha_{i,k} = \sum_j K_{kj}\, C_{l,j}\, \frac{V_j}{V_k}, \qquad \alpha_{e,k} = \alpha_k - \alpha_{i,k}
```

Denklem kesitin kutup eğrisiyle birlikte (tutunma kaybında doğrusal olmayan $`C_l`$; Phillips ve Snyder 2000) $`I + a_0 K`$ matrisiyle yarı-Newton adımlarıyla çözülür. Kesit kuvveti indüklenmiş açı kadar geriye yatar; indüklenmiş sürükleme $`D_i = \sum_k L_k \sin\alpha_{i,k}`$'dir. Açıklık boyunca yük, uç kaybı ve hangi şeridin önce tutunmayı kaybettiği planformdan çıkar: dikdörtgen AR 6 kanatta $`e \approx 0{,}95`$, 0,5 konik kanatta $`\approx 0{,}98`$, Glauert'ün seri çözümündeki gibi. Gövdedeki dikey kuyruk gibi tek bir panelde ve açıklık oranı elle verilmişse her şerit kendi $`\alpha_i = C_l/(\pi e AR)`$'siyle kalır. Kesit katsayıları profilin (Clark Y, NACA 0012, NACA 2412, düz levha) ±180° kutup eğrisinden gelir; tutunma kaybı ve sonrası dahildir. Kumanda yüzeyleri açıyı $`\tau\,\eta(\delta)\,\delta`$ kadar kaydırır ve menteşe momentini servoya geri verir. Kuyruk, öndeki kanadın aşağı akışını görür: $`\varepsilon = 2C_{L,w}/(\pi AR_w)`$.

![Motorlu planör güç altında tırmanıyor: kanatlar taşıyıcı çizgiyle, uçuş kartı yön dümeniyle kanatları düz tutuyor](../images/world-motor-glider-run.gif)

## Düşen plaka: kâğıt, kart, levha

Hiçbir parçaya bağlı olmayan ince bir kutu (kalınlığı kısa kenarının dörtte birinden az; kanat değil) havada plaka gibi uçar. Bir kâğıt yaprağı, bir kart, serbest bir levha böyledir. Model Andersen, Pesavento ve Wang'ın (J. Fluid Mech. 541, 2005) yarı-durağan modelidir, üç boyuta taşınmıştır. Plakanın normali ile hareketinin oluşturduğu düzlem modelin düzlemidir; veter hareket yönünde, açıklık ona dik yöndedir.

- **Kaldırma** dolaşımdan gelir: $`\Gamma = -C_T\,c\,u\,v/|V| + \tfrac12 C_R\,c^2\,\omega`$. Birinci terim ötelenmeden gelir ve büyük açıda tutunmayı kaybeder; ikincisi plakanın kendi dönüşünden gelir ve takla atan kartı kaldırır. Kuvvet $`\rho\,\Gamma`$ çarpı açıklıktır ve harekete diktir. $`C_T = 1{,}0`$ ve $`C_R = 1{,}2`$, makalenin deneyine uydurulmuş değerlerdir (1,0–1,4).
- **Sürükleme** harekete karşıdır: $`\tfrac12\rho A\,(C_D(0)\cos^2\alpha + C_D(\pi/2)\sin^2\alpha)\,|V|\,V`$. Yandan sürükleme kalın plakada kenarın basıncıdır ($`1{,}1\,h/c`$; makalenin 0,08 ve 0,13'ü), ince plakada yüzlerin laminer sürtünmesidir ($`2\cdot1{,}328/\sqrt{Re}`$).
- **Dönüşün sönümü**: yüzün her parçası kendi normal hızıyla bastırılır, $`\tfrac12\rho\,C_D(\pi/2)\,|v_n|\,v_n`$. Düzgün kısım merkezde moment vermez, dönüşün yüz boyunca değişen hızı verir.
- **Taşıdığı akışkan** (Kirchhoff'un eklenmiş kütlesi): yüzüne dik yönde $`\alpha\,\rho\,\tfrac{\pi}{4}\,a^2 b`$ (DNV-RP-C205: karede 0,579, sonsuz şeritte 1). Bağlaşım kuvveti ile plakayı akışa yüzünü dönmeye zorlayan $`(M_a V) \times V`$ momenti de buradan gelir. Plaka yalnız uçarken bu kütleyle ivmelenir; bir şeyin üstünde yatarken bütün ağırlığı oradadır.
- **Kaldırma kuvveti**: yerinden ettiği akışkan onu kaldırır.
- **Altındaki hava yastığı**: zemine ya da bir masaya yaklaşan yüzün altındaki hava kenarlardan dışarı sıkılır (Reynolds'un ince film akışı, akışın ataletiyle). Basınç yüzün üstündeki bir ızgarada (uzun kenarında 24 hücre) Reynolds denkleminden çözülür: $`-\nabla\cdot(h^3/12\mu\,\nabla p) = v`$, hava kenarlardan çıktığı için orada $`p = 0`$. Akışın ataleti $`\mu + \rho\,v\,h/6`$ olarak girer; düz aralıkta bu $`12\mu\,v/h^3 + 2\rho\,v^2/h^2`$ verir. Taşıdığı film havası $`-\nabla\cdot(h/\rho\,\nabla p) = \dot v`$'den gelir, düz aralıkta $`\rho\,\dot v/h`$. Her hücre kendi aralığını kullanır: basınç aralığın dar olduğu yerde toplanır, geniş olduğu yerden kaçar. Eğik inen plakayı düzelten moment de buradan gelir; bir kenarının üstüne yatan plaka ise hızla düşer. Film örtük çözülür, milimetrenin altındaki aralıkta da kararlıdır. Kayan yüzle zemin arasındaki hava kesilir ($`\mu\,u/h`$). Aralık yüzün kısa kenarının yarısını geçince etkisi söner, kısa kenarı kadar uzakta hiç kalmaz. Yaprağın kendi dalgalılığı (0,5 mm) son havanın kaçtığı aralığa eklenir.

Sonlu açıklık için: ötelenmenin kaldırması taşıyıcı çizginin $`AR/(AR + 2)`$ eğimiyle düşer (süzülmenin bağlı akışı). Dönüşün kaldırması düşmez: büyük açılarda dönen kısa plaka onu kenarlarından kopan girdaplarda tutar, onu da düşürünce A4 kâğıt düz düştü. Yüzüne dik sürükleme Hoerner'in açıklık oranı tablosundandır (karede 1,18, sonsuz şeritte 2,0).

Modelin kendi makalesindeki katsayılarla (C_T 1,2, C_R π, A 1,4, B 1,0, μ₁ = μ₂ = 0,2) sonsuz şerit I* = 1,1'de çırpınır, 1,4'te takla atar; makalenin 3. şekli de böyledir. Suda düşen alüminyum levhaların ölçümüne (19 cm boy, 0,81 mm kalınlık) göre:

- Eninin 14'te biri kalınlıktaki levha çırpınır. Model yana 21,1, aşağı 8,0 cm/s gider (ölçülen 19,8 ve 9,0) ve %35 hızlı döner.
- 8'de biri kalınlıktaki, 60°'den bırakılan levha takla atar. Model yana 12,1 cm/s gider (ölçülen 15,9).

A4 kâğıt (**A4 kâğıt düşürme** şablonu) 1,5 m'den 1,6 s'de iner: düz düşen bir yaprağın son hızından 0,2 s geç, 18°'ye kadar sallanarak.

Şablondaki kâğıt eğilir: 0,1 mm kalınlığında, 6 × 4 hücrelik bir esnek plakadır ([esnek gövdeler](08-esnek-govdeler.md)). Bütün yaprağın havası (kaldırması, sürüklemesi, dönüşünün sönümü, taşıdığı hava, kaldırma kuvveti ve hava yastığı) ortalama hareketinde hesaplanır ve parçalarına o hareket olarak dağıtılır. Her parçanın bu hareketin dışındaki çırpınması yüzündeki basınçla söner. Böylece hava yaprağı bütün olarak döndürür ve yavaşlatır, eğilmesine yalnız direnir. Parçaların darbeleri bütün yaprağın ağırlığıyla ölçülür. 10° eğik bırakılan yaprak 58° eğikken köşesiyle yere değer: rijit olsa ağırlığının 210 katı darbeyle tek adımda dururdu, kâğıt orada eğilir ve darbe 18,5 kat olur.

Düz düşen A4 kâğıt altındaki havaya iner: en çok ağırlığının 3,5 katıyla itilir; katı zemin onu tek adımda durdururdu. Son yarım milimetrede Stefan'ın ince film yasasıyla batar, $`W h^3/(12\mu\int\varphi)`$: 1,740 mm/s, yasa 1,744 mm/s. Zeminin hemen üstünde yana 1 m/s ile bırakılan yaprak havasının üstünde 1,02 m kayar; havasız 0,16 m'de durur.

## Pervaneler

İlerleme oranı $`J = V/(nD)`$ ile (UIUC veritabanı eğilimlerine uyum, Brandt & Selig 2011):

```math
T = C_T\,\rho\,n^2 D^4, \qquad Q = \frac{C_P}{2\pi}\,\rho\,n^2 D^5, \qquad
C_T = C_{T0}\left(1 - \frac{J}{J_0}\right), \qquad C_P = C_{P0}\left(1 - \left(\frac{J}{1{,}2\,J_0}\right)^2\right)
```

$`J_0 \approx 1{,}05\,P/D`$ (adım/çap). Pervane torku motora yük olarak geri döner; itki gövdeye uygulanır.

Dünyadaki her pervane bu eğriyi kullanır: itki, pervaneye eksenden giren hava hızıyla azalır, uçak pervanenin adım hızına yaklaşınca sıfıra iner, ötesinde pervane frenler (rüzgârla döner). Örnek: 8×4,5" pervane 8 200 dev/dk'da yerde ≈ 4,2 N iter; 12 m/s ileri hızda (J ≈ 0,4) ≈ 1,3 N. Önceki sürümlerde dünya pervaneleri yalnızca statik $`k_T\,\omega^2`$ kullanıyordu; bu sayfa ile kod uyuşmuyordu, düzeltildi.

Pervanenin üflediği havanın önündeki yer onu daha güçlü ittirir: $`T' = T\,(1 + \tfrac14 e^{-h/(0{,}6\,D\cos\theta)})`$; $`h`$ diskin yerden yüksekliği, $`\theta`$ üflediği hava ile düşey aşağı arasındaki açıdır. İnmek üzere olan bir drone dörtte bire kadar fazla itki alır; yer boyunca ya da yukarı üfleyen pervane hiç almaz. Burada yer yalnız arazidir, diskin altındaki masa ya da kutu sayılmaz. Pervanenin ve fanın gösterilen itkisi bu payı içerir.

**Pervanenin gövde olarak direnci.** Dönen pervanenin bütün kuvvetleri yukarıdaki modeldedir. Durdukça eksenel akış yalnız palların kendi alanına çarpar: katılık $`\sigma \approx 0{,}1`$ ile disk alanının onda biri ($`C_D \approx 1{,}1`$), ve bu pay pallar hızlandıkça $`V^2/(V^2 + (0{,}75\,\omega R)^2)`$ ile söner. Yandan akış pal kalınlığını çap boyunca görür. Pervane dolu bir disk gibi direnç görmez (8" pervanede bu, 8 m/s'de 1,1 N'luk hayalî bir fren olurdu).

## Sınırlar ve doğrulama

- **Kanat ve serbest plaka olmayan gövdeler** havada yalnız sürüklenir: kuvvet gövdenin kütle merkezine, gövde eksenleri boyunca ½ρ·C_D·A·v² olarak gelir. Kaldırma ve basınç merkezinin momenti yoktur. Bir montaja bağlı ince levha montajın sürüklemesini alır.
- **Düşen plaka** yarı-durağandır: girdapların plakanın kendi izine çarpması ve hızlanırken kaldırmanın gecikmesi (Wagner) yoktur. Çırpınmadan taklaya geçiş ölçülenden ağır plakadadır. Geçişe yakın plakanın birden çok hareketi vardır: 8'de biri kalınlıktaki alüminyum levha 15°'den bırakılınca sallanıp arada döner, 60°'den takla atar. Takla atanın batma hızı dönüş kaldırmasına çok bağlıdır (4–10 cm/s, ölçülen 11,5). Hava yastığı yalnız sabit yüzeylere karşıdır (zemin, masa); hareket eden bir gövdenin üstüne inen plaka onu sıkıştırmaz. Eğilen yaprağın filmi ortalama düzleminden hesaplanır. Eğik yüzün kayarken altına hava çekmesi (kızak yatağının kaldırması) yoktur. Yaprağın hücreleri 5 cm'dir: köşesiyle çarpan kenar sırası yine bir adımda durur, darbe gerçek kâğıdınkinden büyüktür. Yaprak katlanmaz ve buruşmaz.
- **Gerçek zamanlı uçuş** her fizik adımında yukarıdaki şerit + kaldırma çizgisi modeliyle hesaplanır. Modellenmeyenler: pervane rüzgârının (slipstream) kanada ve kuyruğa etkisi, gövde–kanat girişimi. Esnek kanat şeritlerin yüküyle eğilir ve burulur, eğilmesi şeritlerin hücum açısını değiştirir ([Esnek gövdeler](08-esnek-govdeler.md)). Kuyruk yalnızca kanadın aşağı akışını görür.
- **3B hava (iki yönlü):** "Bileşen ekle → 3B hava" ile parça dünyada kendi akış kutusunda uçar (kafes Boltzmann, LES). Parçanın her parçası her hava adımında kutuya hareket eden duvar olarak yerleşir; havanın her parçaya kuvveti ve momenti o parçaya geri verilir, esnek parçanın her parçasına ayrı ayrı. Parçanın şerit modeli ve genel sürüklemesi o zaman devre dışı kalır. Kutunun içinde, her biri dışındakinin yarısı kadar ve gözleri onunkilerin yarısı kadar olan kutular iç içe durur (varsayılanda üç): hava parçanın çevresinde rahat dolanır, ince gözler yalnız parçanın yanındadır. Dıştaki kutu içtekine rüzgârı verir, içteki de üst üste geldikleri yerde dıştakine kendi havasını geri verir; böylece parçanın izi ikisinde de aynıdır. Ayarlar: kutunun parçanın boyuna göre büyüklüğü (10), bu boyca en ince hücrelerden kaç tane sığdığı (128), beklenen en hızlı hava (10 m/s). Sınırlar: kutuda yalnız o parça vardır (zemin ve öbür parçalar duvar değildir); yüzey en az bir hücre kalınlığında olmalıdır. Doğrulama: [Doğrulama](../kullanim/12-dogrulama.md), 5. bölüm.
- **3B akış (lattice-Boltzmann)** yalnızca render'da, kaydın birkaç anında (her yarım saniyeye bir an, en çok altı) çözülür ve uçuşa geri beslenmez. Çözücü D3Q19 kafesidir:
- **Render ağında otomobil benzeri gövdeler:** birkaç hücrelik yuvarlak burun, gerçeğinin akışı tuttuğu yerde ayrılır; hücreden ince sınır tabakası için duvar modeli yoktur: Ahmed gövdesi tünel değerinin yaklaşık üç katı sürüklenir (Doğrulama, CFD bölümü). Zemin üstünde akış kutusunun alt yüzü kaymalı bir yol olabilir (`FloorSlip`); bir otomobilin Reynolds sayısında duran zeminin sınır tabakası çözülmez.
  - **Çarpışma:** düzenlenmiş (regularized) BGK; dengesiz kısım ikinci momentinden yeniden kurulur. Bu, gevşeme süresi τ → ½'ye kadar kararlıdır, böylece akış **gerçek Reynolds sayısında** çözülür (1 m'lik model uçakta ≈ 10⁵). Hücreden küçük girdaplar Smagorinsky alt ızgara modeliyle (LES) temsil edilir; C = 0,1, bir cismin kestiği akışın değeridir. Cisimden uzak türbülansın 0,17'si yuvarlak bir cismin yanındaki havayı koyulaştırıyor, hava erken ayrılıyordu: 20 hücrelik küre %20 fazla sürükleniyordu, 0,1 ile %12 fazla. Kesit (2B) akışı, girdapları daha az ve daha büyük olduğu için 0,17'de kalır; API'de verilen güç (`cfd.smagorinsky`) ikisinde de geçerlidir.
  - **Gerilmenin tazelenmesi:** bu kadar ince havada bir hücrenin gerilmesi sönmez, her çarpışmada işaret değiştirir. Bir köşenin yanlış koyduğu gerilme hücreden hücreye işareti değişerek akıp gider ve bittiği yerde, bir kutunun yüzünde ya da duvarda, orada olmayan bir basınç bırakır. Bu yüzden her adımda gerilmenin %4'ü komşu hücrelerin hızından alınır; yoğunluk ve momentum değişmez. Kendi viskozitesiyle bunu söndüren akışa (hücre başına küçük Reynolds sayısı) dokunulmaz.
  - **İlk esinti:** hava, hızının %1'i kadar küçük girdaplarla başlar. Kusursuz düzgün havada bakışımlı bir cismin izi hiç uyanmıyor, küp gerçeğinden dörtte bir az sürükleniyordu; kesit (2B) akışında kare çubuk ölçülen 2,1 yerine 1,65 alıyor, rüzgâra dik hiç itilmiyordu. Esinti bir kez konur ve akışla çıkar; yavaş akışta söner.
  - **Duvar:** her parçanın işaretli uzaklık fonksiyonundan, her kafes bağlantısında yüzeyin gerçek konumu bulunur ve ara değerli geri sekme (Bouzidi) uygulanır. Eğri yüzeyler basamaklı değil, ikinci derece doğrulukla görülür. Hücreden ince parçalar bir hücre kalınlığında temsil edilir. Izgaraya dik düz yüzü hava, doldurduğu hücrelerin sınırında duyar; bu yüzden kutunun yeri ve hücre boyu (en çok %5) böyle yüzler hücre sınırına gelecek biçimde seçilir. Dünyanın 3B havasında da böyledir.
  - **Sınırlar:** giriş, debiyi tam veren hareketli duvar hız sınırıdır (Ladd). Yanlar ortam basıncında açıktır; parçanın ittiği hava yana çıkabilir. İçeri emilen hava tünelin rüzgârıyla birlikte gelir ve ne kadar hızlı emilirse basıncı o kadar düşüktür: kendi ½ρv²'si ve peşinden gelmek zorunda olan daha dıştaki hava için 2ρUv kadar. 2 katsayısı türetilmedi, seçildi: denenen paylar içinde yandaki girdabın söndüğü, küpün ve silindirin sürüklemesinin tünelin genişliğine en az bağlı kaldığı pay budur (küp 4 küp genişliğinde 1,05, 8 küp genişliğinde 1,10 alır). Kenarlar boyunca bir sönüm bölgesi basınç dalgalarının ve girdapların sınırdan geri yansımasını önler.
  - **Alan:** montajın 1,5 boyu önde, 4 boyu arkada, 3,2 boyu enine. Kuvvet, ardışık ortalama pencereleri %1 içinde kalınca okunur.
  - **Güvenilirlik:** her sonucun notlarında tıkanma oranı, sınır tabaka kalınlığı ve ilk hücrenin y+ değeri, ilk anın iki ızgarada çözülmesinden gelen ızgara belirsizliği (GCI, Roache) yazar. Sınır tabaka hücreden inceyse yüzey sürtünmesi eksik çözülür; keskin kenarlı küt cisimlerin basınç sürüklemesi yine geçerlidir. Sonuç endüstriyel bir CFD çözücüsünün ağ çalışmasının yerini tutmaz.
  - **Zamanla çözülen hava** (rüzgâr tüneli kapalıyken parçaların ittiği gerçek hava) da notlarında ızgarasını yazar: hücre boyu, en küçük parçanın ve topluluğun kaç hücre olduğu, havayı en hızlı iten parçanın (rüzgârda topluluğun) sınır tabakası ve ilk hücrenin y+ değeri. En küçük parça dört hücreden azsa çevresindeki girdapların ve izin çözülmediğini, ona etkiyen kuvvetin yaklaşık olduğunu söyler. Hücre kaydın süresine ve doğruluğa göre büyütüldüyse bunu da söyler.
  - **Uçanla giden kutu:** kayıt boyunca kendi boyundan çok yol alan ve dağılmayan bir topluluğun (kalkan bir uçak, uzaklaşan bir araç) havası, bütün yolunu kaplayan bir kutuda değil, onun çevresindeki bir kutuda çözülür. Kutu toplulukla birlikte gider ve havayı onun gördüğü gibi çözer: hız değişince bütün hava o kadar ters yönde hız alır, birlikte giden parçalar hücrelerinde durur, önden dokunulmamış hava girer, iz arkadaki yüzden çıkar. Böylece durgun havada giden küp, aynı rüzgârda duran küple aynı kuvveti alır (2,65 m/s'de ikisi de 1,1 katsayıyla). Dönen ya da birbirine göre kayan parçaların bıraktığı hücreler komşularının havasıyla dolar. Böylece hücreler, bütün yolu kaplayan kutununkinden incedir: 0,2 m düşen 10 mm'lik blokta 1,52 mm (sabit kutuda 1,96 mm); 2 s'de 10,3 m süzülen atılmış planörde 22 mm (sabit kutuda 34 mm), kaldırma ve sürükleme ikisinde de aynı mertebede. 40 mm'lik düşen bloğun sürüklemesi kutuyla birlikte de ½ρv²·C_D·A'dır (2,91 mN). Render ayarlarında `aero_follow` ile kapatılabilir.
  - **Pervaneler itki diski olarak:** dönen kanatlar bu ızgarada çözülmez. 203 mm'lik pervanenin 90 m/s'lik uçları bütün uçuşun adımını belirliyor ve havayı taşırıyordu. Pervane havaya diski olarak verilir: kayıttaki itkisi diskin hücrelerine (yarıçapı içinde, ekseni boyunca bir hücre kalınlığında) momentum olarak eklenir ve hava ekseninin tersine itilir. Adımı pervane uçları değil, uçanın hızı ve en hızlı iz ($`2\sqrt{T/(2\rho A)}`$) belirler. Kutu diske ekseni boyunca iki çap, yanlarına bir çap yer bırakır. Standdaki 8520 motorun 55 mm'lik pervanesi (200 mN) diskten 5,4 m/s geçirir; disk teorisinin $`v_i`$'si 5,9 m/s'dir.
  - **Kutunun yüzleri:** hava dışarı çıktığı yerde kendi hızıyla ve ortam basıncında çıkar. İçeri girdiği yerde dışarıdaki durgun (ya da rüzgârlı) havadan gelir. Kenarın kendi içeri akışı geri beslenince pervane izinin yüzden çektiği hava kendi kendini büyütüyor ve kafesin hızının 0,3'üne kaçıyordu.
  - **Taşma:** her karede en hızlı hücre ölçülür. Kafesin ses hızına yaklaşınca (0,35) hava durdurulur ve o ana kadar taşmaya başlamış kareler (0,25'ten hızlı) atılır; render taşmış kareyi akış diye çizmez. Notta kaç kare kaldığı yazar.
- **Doğrulama testleri** her sürümde çalışır. Sayıların tamamı [12. Doğrulama](../kullanim/12-dogrulama.md) sayfasındadır:
  - Poiseuille kanal akışı;
  - Schäfer–Turek DFG silindir kıyaslamaları: 2D-1 (Re 20) sürüklemesi %1 içinde, 2D-2 (Re 100) Strouhal sayısı %0,1 içinde;
  - Re 20 ve Re 100 kürede sürükleme, standart sürükleme eğrisinin (Schiller–Naumann) %8–11 üstünde (sonlu alan etkisi);
  - FEM'de ısıl genleşme ve serbest ivmelenen çubukta atalet dengesi.
  Model uçak ölçeğindeki akış için bağımsız bir doğrulama (rüzgâr tüneli ya da uçuş verisi) henüz yapılmadı.
- **Parçaların kapalı gövde içindeki direnci:** içi boş bir gövdenin (kabuk) içindeki parçalar havayı görmez; direnç kabuğun dış yüzlerindedir.

## Rüzgâr ve türbülans

Ortalama rüzgâra Dryden modeliyle birinci derece süzülmüş rastgele sağanaklar eklenir; bunlar rüzgârın yönünde, ona dik ve düşey çekilir, bu yüzden aynı rüzgâr hangi yandan eserse essin aynı sağanakları getirir. Rüzgâr hem sürüklemeyi hem kanatların gördüğü açıyı hem de [taşınımla soğumayı](03-isi.md) değiştirir.
