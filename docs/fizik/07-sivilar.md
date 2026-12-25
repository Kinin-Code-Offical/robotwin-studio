# Sıvılar

Su, yağ, bal gibi sıvılar dünyada parçacıklarla çözülür. Her parçacık sıvının kütlesinden eşit bir pay taşır; parçacıklar gerçek yoğunlukta durur, gerçek viskozite ve yüzey gerilimiyle akar. Sıvı katı parçaları iter, parçalar da sıvıyı iter: bir bardak suyun ağırlığını taşır, suya bırakılan bir parça kaldırma kuvveti görür.

## Sıvının kendisi: konum tabanlı akışkan (PBF)

Sıkıştırılamazlık, her parçacık için bir yoğunluk kısıtıdır (Macklin ve Müller 2013). Bu kısıt, sahnedeki diğer XPBD kısıtları (kabloların teli gibi) ile aynı biçimde çözülür.

- **Yoğunluk:** komşulardan SPH toplamı, $`\rho_i = \sum_j m\,W(\lVert x_i - x_j\rVert, h)`$. $`W`$ kübik spline çekirdektir; $`h`$ parçacık aralığının iki katıdır, yaklaşık 33 komşu.
- **Parçacık kütlesi:** $`m = \rho_0 / S_0`$. Burada $`S_0`$ kusursuz kübik kafesin çekirdek toplamıdır, yani dinlenmedeki sıvı tam olarak gerçek yoğunluktadır.
- **Kısıt:** $`C_i = \max(\rho_i/\rho_0 - 1,\ 0)`$. Basınç yalnızca iter; serbest yüzey serbesttir.
- **Düzeltme:** $`\lambda_i = -C_i / (\sum_k \lvert\nabla_k C_i\rvert^2 + \varepsilon)`$ ve $`\Delta x_i = \tfrac{m}{\rho_0}\sum_j (\lambda_i + \lambda_j)\nabla W_{ij}`$. Bu her alt adımda birkaç kez yinelenir (canlı görüntüde 4, render'da 5–12).
- **Her yöne eşit basınç:** her çift kendi doğrultusunda iter, bu yüzden bir parçacığın itişleri $`\lambda_i S_i`$ gerilmesini taşır; $`S_i = -\tfrac{m}{\rho_0}\sum_j \tfrac{W'(r)}{r}\,r\otimes r`$ komşularının dizilişidir. Kesilmiş bir diziliş bir yöne ötekinden çok taşır. Dar duvarların arasında sıra sıra dizilen su böylece bir tane yığını gibi kesme kuvveti tutar, dengesinden %25–60 uzakta dururdu. Her parçacığın basıncı $`S_i`$'nin tersiyle tartılır ve geriye yalnız $`\lambda_i`$ kalır; duvar kendine dik payını verir ($`2\pi\int_d^h z^2 W\,\mathrm{d}z`$). Çevresi boş olan parçacıkta (serbest yüzey, kenar, sıçrayan damla) itişler olduğu gibi kalır.
- **İtişlerin doğrultusu:** bir çift, alt adımın başında durduğu yerlerin doğrultusunda, bir duvar da o andaki dikmesi boyunca iter. Hız konum değişiminden alındığı için ancak böyle bir itiş sıvıyı döndürmez. $`S_i`$ de aynı doğrultularla toplanır. Alt adımın sonundaki doğrultularla toplandığında akışın o alt adımda ne kadar kestiği basınçla çarpılıp bir kesme gerilmesi olurdu, yani $`\nu \approx p\,\Delta t/\rho`$ kadar yapay bir viskozite: 50 mm suyun dibinde suyun kendisininkinin yaklaşık 500 katı. Duvarın itişi son dikmesiyle verildiğinde de kabıyla dönen su basınçla frenlenirdi. Çiftin ne kadar ittiği, alt adım ne kadar uzun olursa olsun, ikisinin alt adıma bir milisaniye girildiğindeki uzaklığıyla tartılır. Sonunda tartılınca çalkalanan su alt adımın her milisaniyesi için kritik sönümün %0,5'ini daha yitirirdi; başında tartılınca parçacıkları durduran bir şey kalmaz, durgun su 30–50 mm/s ile titrer.
- **Turların payı:** her parçacığın $`\lambda`$'sı turlarda birikir, canlı izlenirken de render'da da. İlk tur önceki alt adımınkinin 0,4'üyle başlar, ikincisi kaba düzeyindir (aşağıda), sonrakiler bulduğu düzeltmenin 0,7 ve 0,4'ünü alır. Basınç taşıyan parçacık yoksa kaba düzey de yoktur; paylar o zaman 0,7, 0,4 ve 0,5'tir. Başlangıçta alınmayan pay her alt adımda suyun ne kadar sıkışık durduğundan yeniden bulunur. Render'da turlar tolerans sağlanana dek sürer.
- **Kaba düzey:** bir tur itişi komşulardan öteye taşımaz, derin suyun ağırlığı ise tabana kadar inmelidir. İkinci turda basıncın geniş ve düzgün parçası 8 parçacık aralıklı düğümlerde bulunur: $`\lambda_i = \sum_a N_a(x_i)\,\Lambda_a`$, $`N_a`$ düğümün üçlü doğrusal payıdır. $`\Lambda`$, parçacıkların birbirine gerçekten verdiği itişler altında her düğümün payına düşen sıkışmayı sıfırlar: $`A\,\Lambda = -\sum_i N_a C_i`$, $`A = \sum_i G_i^\top G_i`$, $`G_i`$ parçacığın her düğümün birim basıncıyla ne kadar kaydığıdır (duvarların görüntüleri de içindedir). Eşlenik gradyanla çözülür, geriye kalan pürüzü parçacıkların kendi turları alır. Yüzeyde duran, basınç taşımayan parçacık katılmaz. Yüzey geriliminin tuttuğu suda basınç iki parçacık katında 200 Pa'a çıkar, düğümler bunu izleyemez; her parçacığın payı, kendi basıncının düğümlerininkine oranıyla tartılır (20 ms'lik ortalama, en çok 1,5). Bu düzey yokken 2 mm parçacıkla 50 mm su %1,8, 150 mm su %3,8, 200 mm su %7,6'ya kadar sıkışıyordu; şimdi hepsi %0,01 içinde. Düzgün parça turlara kalmadığı için adım uzamaz, derin suda kısalır.
- **Basınca göre alt adım:** yerinden δ kadar oynayan parçacığı basınç, $`p\,\Delta t^2/(\rho s^2)`$ ile orantılı bir payla daha da iter; pay yarıya yaklaşınca duran su dağılır. Alt adım bu oranı 0,3'ün altında tutar: 2 mm parçacıkta 120 mm derinliğe kadar 1 ms, sonrasında daha kısa.

**Diverjanssız çözücü (deneme, kapalı).** `LiquidBody.DivergenceFree` (dünyada `LiquidQuality.DivergenceFree`) basıncı hız düzeyinde çözer (DFSPH; Bender ve Koschier 2015). Her alt adımda iki çözüm yapılır: önce hız alanının sıkıştıran diverjansı sıfırlanır; yerçekimi, viskozite ve yüzey gerilimi uygulanır; ardından hızların alt adım sonunda bırakacağı yoğunluk dinlenme yoğunluğuna çekilir. İkisi de α katsayısıyla Jacobi yinelemesidir, duvarlar yoğunluk haritalarıyla aynıdır. Konum tabanlı çözücü hızları düzelttiği hareketten aldığı için adım uzadıkça daha çok enerji söndürür. Ağırlıksız, %15 uzatılmış bir damla 1 ms'lik alt adımlarda salınmıyor; 0,1 ms'de yavaşça geri dönüyor. Akinci yüzey gerilimiyle (`TensionModel.Akinci`: yakında iten, uzakta çeken kohezyon ve komşuların yüzey normallerinden eğrilik terimi) damla salınır ve enerjisini korur. γ = 64σ'da 7,5 Hz çıkıyor (Rayleigh 10,9 Hz). Kipin enerjisi parçacıkların kendi hareketine geçer: kip birkaç salınımda söner, toplam kinetik enerji kalır. γ'nın σ'ya göre ayarı ve bu karışma henüz çözülmedi. Varsayılan konum tabanlı çözücüdür.

## Duvarlar

**Duvar bir aynadır.** Duvarın arkasında önündeki sıvının görüntüsü durur: duvara $`d_i`$ ve $`d_j`$ uzaklıktaki iki parçacığın birbirine ayna içinden uzaklığı $`r'^2 = r^2 + 4\,d_i d_j`$'dir, her parçacık kendi görüntüsünü de görür. Görüntü aynı basıncı ve aynadan görünen aynı gerilmeyi taşır. Köşede iki duvar birbirinin de aynasıdır, orada görüntülerin görüntüleri durur; 120°'lik köşede iki duvarın kendi görüntüleri arkayı tam doldurur, daha geniş köşede her duvarınki aradaki düzleme kadar uzanır. Daha yakın bir duvarın düzleminden hiç dışarı çıkmayan duvar ayrıca sayılmaz (aynı duvarın yanındaki tahtası, bardağın altındaki masa). Köşenin arkasında süren duvar da gizli kenarıyla değil yüzüyle sayılır. Böylece tahtadan, karodan, altı ya da sekiz duvardan kurulan kapta da su durulur. Durgun sıvıyla dolu yarı uzay sayılan bir duvar (aşağıdaki harita) önündeki parçacıkların dizilişini bilmez: akış suyu duvar boyunca incelttiğinde duvar yine düz bir katmana verdiğini verir, basıncı yarım aralıktaki temas taşır ve temas yalnız enerji alır. Aynadaki görüntü katmanla birlikte incelir ve kalınlaşır. Temas yarım aralığın 0,8'inde bekler; yalnız duvara fırlatılan ya da bir yandan bastırılan parçacığı tutar. Yarım parçacıktan dar bir aralıktan su geçmez, dörtte üç parçacıklık aralıktan gerçekte geçeceğinden az geçer.

Diverjanssız çözücüde duvar yoğunluk haritasıdır.

### Yoğunluk haritası

Her katı parça ve zemin, duvarın gerisinde "sıvı varmış gibi" yoğunluk katkısı verir (Koschier ve Bender 2017). Katkı, parçacığın duvara uzaklığı $`d`$'nin bir fonksiyonudur ve yerelde düz bir duvar varsayılır:

```math
\rho_\text{duvar}(d) = \frac{m}{s^3}\,\Phi(d), \qquad \Phi(d) = \int_{z>d} W\,\mathrm{d}V = \int_d^h A(z)\,\mathrm{d}z, \qquad A(z) = 2\pi\int_z^h W(r)\,r\,\mathrm{d}r
```

$`\Phi`$ ve $`A`$ bir kez tablolanır. Bunun üç sonucu vardır:

- Duvar, arkasındaki sıvının hidrostatik basıncını taşır.
- Parçacık duvara değmeden geri itilir.
- Bu itişin tepkisi duvarın cismine kuvvet olarak uygulanır.

Sıvı gövdelerden önce, gövdelerin hızlarının adım boyunca onları götüreceği yere karşı adımlanır; itişi gövdelere aynı adımda uygulanır. Gövdelerden sonra adımlandığında itişi bir adım geç geliyordu: su altında bardağın tabanına inen çelik taş, tabana sıkıştırdığı suyun itişini zaten geri sekerken alıyor ve kuru camdan sektiğinden hızlı kalkıyordu (0,125 ms'lik alt adımda 0,59 m/s). Artık inen bloğun altındaki su filmi onu sönümler: taş hem 0,5 hem 0,125 ms'de tabandan 0,05 m/s ile kalkar, kuru camda 0,61 m/s.

**Sıvının içinde hareket eden, sıvıyla birlikte çözülür.** Pistonun karşısına çıkan su, pistonun tam hızıyla gitmez: piston suyu yürütürken yavaşlar. Bu yüzden basıncın her turu gövdeyi de, o ana kadar aldığı itiş kadar yürütür:

```math
\Delta v = \Delta t\,\left(a + m^{-1}(F + F_\sigma)\right)
```

$`F`$ basıncın itişi ve döndürmesi, $`m`$ gövdenin (ona kaynaklı her şeyle birlikte) kütlesi ve ataleti, $`a`$ onu hızlandıran başka ne varsa (önce yerçekimi), $`F_\sigma`$ sıvının yüzeyinin ve akmazlığının son adımda verdiğidir. Bir turun itişleri duran duvara karşı bulunur; gövde o turda yalnız yanında götürdüğü suyla gideceği kadar, yolun $`m\,(m + M)^{-1}`$ kadarını gider. Kaba düzeyin denklemleri gövdenin altı hareketini kendileri taşır. $`M`$ ıslanan yüz üzerinde $`\rho\,\ell\,n n^T`$ olarak toplanır; $`\ell`$, gittiği ya da döndüğü yöne göre suya dönük yüzün karekökünün dörtte biridir: kürenin $`\tfrac{1}{2}\rho V`$'sini ve kare levhanın $`0{,}455\,\rho a^3`$'ünü %10 içinde verir. Son turdan sonra gövdeyle su arasında kalan fark da ikisine aynı biçimde paylaştırılır. Gövde itişin tamamını aynı adımda, son basamağa kadar alır.

- **Gövdeyi taşıyan, sıvının içinde de taşır:** gövdelerin son adımındaki temaslar, sürtünmeleriyle birlikte, ve varmak üzere olduğu temaslar. Masadaki 26 g'lık bardak içindeki 295 g suyla kımıldamadan durur.
- **Gövde hızıyla yol alır.** Sıvının sandığı yerde değilse (arada masa onu durdurmuşsa) bu fark bir hareket değildir: 20 ms içinde yavaşça kapatılır; turların her zamankinden çok sıkışık bıraktığı da öyle. Hareket sayıldığında, düşen bardağın suyunun fazladan gittiği bir milimetre suyu geri fırlatıyordu, geldiği hızın dört katına kadar. 5–60 mm'den düşen, beş ayrı sıvılı on altı bardak ve kutuda sıvı, indiği hızın en çok 0,12'si kadar yukarı gider.
- **Diverjanssız çözücüde** gövdenin duvarları basınçların parçasıdır; gövdeye onu suyuyla birlikte hızlandıracak itiş verilir, $`F' = m\,(m + M)^{-1}\,(F + R)`$. Bekletilen $`R \leftarrow F + R - F'`$ gövdenin alacağıdır: adımlar boyunca itişin tamamını alır.

Bu tepki yüzeyde de tutulur: cismin kendi çerçevesinde iki parçacık aralığı genişliğindeki hücrelere, her hücrenin itişi orada ıslattığı alana (yüzeye yaslanan her parçacığın hacmi, yüzden yarım aralık ötesine kadarki katmanın kalınlığına bölünür: rahat dururken bir aralık²) bölünerek bir basınç haritası olur (render ıslak yüzeyi bununla boyar, kayda adım adım girer). Tabanla ondan yükselen duvar aynı yerde buluşsalar da ayrı hücrelerdir. Hücrenin alanı ıslattığı yüzeydir: eğri bir duvarın ancak sıyırdığı ya da tabanın kenarında yarısı kuru bir hücre de kendi basıncını okur. Haritanın hücreleri birlikte cismin kuvvetini tam taşır. 6 cm durgun suyun yan duvarında basınç her derinlikte ρ·g·d'nin %3'ü içindedir; 3 cm su dolu bardağın tabanı ortasından duvar dibine kadar ρ·g·H'yi %2 içinde okur (294 Pa için ortası 295, kenarı 290 Pa).

Düz yüzlü basit cisimlerde (kutu, zemin) bu düz duvar formülü kullanılır. Çok parçalı ya da örgü cisimlerde (bir bardak gibi) cismin kendi çerçevesindeki bir ızgarada katının çekirdek integrali doğrudan önceden hesaplanır: $`\Phi(x) = \int_\text{katı} W(\lVert x - y\rVert)\,\mathrm{d}y`$, her hücrenin katı payı işaretli uzaklıktan bulunup çekirdekle evriştirilerek. Böylece bardağın iç köşesi, ince duvarı ve duvarın arkasındaki bir parça gerçekte olduğu kadar basınç uygular. Aynı yöne bakan iki düz yüzden arkadaki, öndekinin gölgesinde kaldığı için basınç katmaz. Aralarında duvar olan parçacıklar, duvar ne kadar ince olursa olsun komşu sayılmaz: iki yanında duranı yalnız duvar iter.

Uzaklık, her cismin işaretli uzaklık fonksiyonundan gelir. Çok parçalı ya da örgü cisimlerde (25 dışbükey parçadan oluşan bir bardak gibi) bu fonksiyon, cismin kendi çerçevesinde bir ızgarada bir kez örneklenir. Hücre, parçacık aralığının üçte biridir. Sorgu bu ızgarada üç doğrusal ara değerlemedir, normal de alanın gradyanından gelir. İki yüzün tam ortasında, yani kabın kenarları boyunca ve köşelerinde, bu ara değer tek başına hiçbir kapta olmayan çapraz bir duvar verirdi: gözün köşelerindeki uzaklıklar her metrede bir metre artan bir düzlemde değilse katının kendisine sorulur. [kap-kosesi]

**Tünelleme yok:** bir parçacık bir adımda katı bir duvarı aşamaz. Bu, cismin kendi çerçevesinde denetlenir (bardak dönüyor olabilir). Uzaklık en fazla gidilen yol kadar değişebildiği için iki uçtaki boşluk toplamı hareketten büyükse kesin ışın atılmaz. Çoğu parçacık bu sayede ucuzca geçer.

## Viskozite ve yüzey gerilimi

- **Viskozite:** sıvının gerçek kinematik viskozitesi $`\nu = \mu/\rho`$. Morris ve arkadaşlarının (1997) SPH Laplace operatörü kullanılır:

  ```math
  \frac{\mathrm{d}v_i}{\mathrm{d}t} = \sum_j \frac{2\nu\,m}{\rho_j}\,\frac{r_{ij}\cdot\nabla W_{ij}}{r_{ij}^2 + 0{,}01\,\ell^2}\,(v_i - v_j)
  ```

  Örtük olarak alınır; bu yüzden bal ($`\nu \approx 7\cdot10^{-3}`$ m²/s) da aynı adımda kararlıdır. İnce sıvıda komşular üzerinden tek geçiş yeter. Bir parçacığın alt adımda komşularının hızının yirmide birinden çoğunu alacağı koyu sıvıda ise tek geçiş, bir parçacıktan aldığını hiçbir komşuya vermiyordu: bal iki levha arasından beş kata kadar hızlı iniyordu. Orada bütün parçacıklar, duvarlar ve sıvının içinde hareket eden gövdeler birlikte çözülür (eşlenik gradyan, her çiftin iki yönde tek ağırlığı); birinin yitirdiğini öteki kazanır.

  Duvar, cisimle birlikte hareket eden kaymasız bir sınırdır: sıvı onun yüzünde onun hızıyla gider. Sıvının duvarın gerisindeki görüntüsü aynı doğru üzerinde sürer: yüzün $`z`$ gerisinde, $`d`$ önündeki parçacığın hızının $`-z/d`$ katı. Duvarın payı bu yüzden $`\tfrac{2\pi}{d}\int_d^h z\,W(z)\,\mathrm{d}z`$'dir. Girdapların payı (aşağıda) duran yarı uzay üzerindendir, $`2\pi\int_d^h W(z)\,\mathrm{d}z`$. İki levha arasında altı katlı bal, gliserin ya da yağ dilimi, dikdörtgen kanal kuramından %5–12 hızlı iner ve ağırlığının tamamı levhalara biner.
- **Parçacıktan küçük türbülans:** birkaç milimetrelik parçacıklarla ve m/s hızlarda su, parçacık aralığının altında türbülanslıdır. O girdaplar momentumu komşular arasında suyun kendi viskozitesinden çok daha hızlı taşır. Bunu Smagorinsky'nin girdap viskozitesi verir, $`\nu_t = (C_s\,\Delta)^2\,|S|`$: $`C_s = 0{,}12`$ (Dalrymple ve Rogers 2006, SPH için), $`\Delta`$ parçacık aralığı, $`|S| = \sqrt{2\,S:S}`$ komşuların hızlarından gerinim hızı. Her çiftin viskozitesine ($`\nu + \bar\nu_t`$) ve duvara eklenir. Yavaş akışta neredeyse sıfırdır; bir jette ya da sıçramada büyür. Onsuz, bardağın dibine çarpan bloğun altından 6 m/s ile sıkışan su duvar boyunca yükseliyor ve tek parçacık olarak bardaktan çıkıyordu.
- **Yüzey gerilimi:** çevresinde sıvı eksik olan parçacığın enerjisi yüksektir. Dört parçacık aralığına uzanan yumuşak bir çekirdekle, $`w(r) = \tfrac{315}{64\pi H^3}\left(1 - r^2/H^2\right)^3`$ ve $`H = 4s`$, parçacığın çevresinin sıvı olan payı $`\varphi_i = s^3\sum_j w(r_{ij})`$, yüzeyin enerjisi de

  ```math
  E = \frac{\sigma s^2}{\Lambda}\sum_i (1 - \varphi_i)
  ```

  $`\Lambda = \tfrac{1}{s}\int_{z>0} z\,w\,dV = \tfrac{63}{512}\,H/s = 0{,}492`$, düz bir yüzeyin bir $`s^2`$'lik parçasının altındaki parçacıkların toplam eksiğidir; böylece bir metrekare yüzey sıvının gerçek $`\sigma`$'sına mal olur. (Küp örgünün yüzü altında 0,466'dır, ama sıvı öyle dizilmez.) Bu enerjinin eğimi her iki parçacık arasında bir çekimdir, $`\propto (1 - r^2/H^2)^2\,r`$. Sıvının içinde çekimler birbirini götürür; yüzeyde, ince bir tabakada ve bir akış boyunca sıvıyı bir arada tutar. Uzanım önemlidir: iki aralıkta biten çekimler dizilişi yay gibi tutar. Onlarla damla döneminin dörtte üçünde çınlıyor, sığ cam tankta çalkalanma her salınımda yüksekliğinin %70'ini yitiriyordu (sönüm kritiğin %19'u).

  Bir parçacık kalınlığındaki ya da daha ince tabakaya, enerjisinin iki yüzeyinden eksik kalanı eklenir: yaklaşık yarım aralığa kadar metrekare başına $`2\sigma`$, altındaki duvarın geri verdiği kadar az. Böylece duvardaki film ne kadar yayılmış olursa olsun $`\sigma(1 - \cos\theta)`$ ile toplanır. Tabanı da onu bir parçacığın değil kendi kalınlığıyla yavaşlatır: $`3\nu/h^2`$.

  $`\sigma`$ sıvının sıcaklığını izler: su ve çoğu su olanlar IAPWS denklemiyle (20 °C'de 72,74 mN/m, 100 °C'de 58,91), etil alkol, gliserin, yağ ve bal ölçülmüş eğimleriyle (kelvin başına 0,06–0,08 mN/m).
- **Kılcallık:** yüzey gerilimi sıvıyı kendisi yürütür; canlı izlenen sıvıda da render'daki gibi. Uzatılıp bırakılan ağırlıksız damla yuvarlanır ve Rayleigh'in dönemiyle salınır: 0,5 mm parçacıkla 5 mm'lik damla 92 yerine 90 ms, 2 mm parçacıkla 12 mm'lik damla 342 yerine 366 ms. Su dar aralıkta yükselir: 3 ve 9 mm'lik iki cam kolun düzeyleri 3,0 mm ayrı durur (yasa 3,0), PTFE'de −1,1 (yasa −1,1). 63 mm'lik cam tankta 16 mm su kendi frekansının 0,99'unda çalkalanır ve salınımı kritiğin %5,9'uyla söner (sınır tabakaları %1,3, kenarının cama tutunması %3,5).
- **Islanma:** her duvar, sıvı dolu bir yarı uzay gibi çeker; çekim $`(1 + \cos\theta)/2`$ ile, sıvı duvarın yanında sıra sıra durduğu için bir de 1,027 ile ölçeklenir. Bu, Young–Dupré tutunma işini verir: $`W = \sigma(1 + \cos\theta)`$. 0,7 mL'lik birikinti, hacmindeki Young–Laplace damlasının derinliğinde durur (%3 içinde). Çekim duvarın kendi dikmesi boyuncadır ve yalnız uzaklığa bağlıdır, bu yüzden duvar boyunca akış doğurmaz. Açılı iki duvarın ikisinin de arkasında kalanın yarısı birine, yarısı ötekine sayılır; duvarın kalınlığı değil yüzü önemlidir. Temas açısı $`\theta`$ cismin malzemesinden gelir:

  | Malzeme | Cam | Çelik | PLA | ABS | Akrilik | Ahşap | Kauçuk | PTFE |
  | --- | --- | --- | --- | --- | --- | --- | --- | --- |
  | Su ile temas açısı θ | 25° | 70° | 75° | 80° | 70° | 60° | 100° | 110° |
  | İlerleyen / gerileyen | 35 / 8° | 79 / 60° | 90 / 59° | 90 / 70° | 78 / 61° | 69 / 50° | 118 / 83° | 118 / 103° |

  Yağ ve alkol çoğu yüzeyi daha iyi ıslatır (≈20°). Duvar da sıvının çekişini tepki olarak taşır.
- **Damlanın tutunması:** damlanın kenarı dışarı ancak ilerleyen, içeri ancak gerileyen açının ötesinde yürür. Kenarın her metresi, kendine dik yönde $`\tfrac{1}{2}\sigma(\cos\theta_r - \cos\theta_a)`$'ya dek direnir. Eğik yüzeydeki damla Furmidge'in $`m g \sin\alpha = \sigma\,w\,(\cos\theta_r - \cos\theta_a)`$ eğimine dek durur, sonra kayar. Dökülüp damlalara ayrılan su kalır, yavaş ilerleyen birikinti ilerleyen açının, toplanan gerileyen açının yüksekliğinde durur. Kabın duvarındaki kenar da tutar ve çalkantıyı söndürür. Cam, akrilik, naylon, PET, PLA, PTFE ve kauçuğun açıları ölçülmüştür; ötekilerin gerileyen açısı, birçok yüzeyin ölçümünden geçen $`\theta_r = 0{,}9\,\theta_a - 11{,}5°`$ doğrusundandır. Hepsi temiz ve düzgün yüzey içindir.
- **Hava direnci:** havaya açık parçacıklar (sprey, damla, ince akış) dünyanın havasında sürüklenir. Her parçacık, kendi hacminde bir küre olarak ele alınır; sürükleme katsayısı Schiller–Naumann bağıntısından gelir ($`C_D = 24/Re\,(1 + 0{,}15\,Re^{0{,}687})`$, Re 1000'in üstünde 0,44). Rüzgâr da hesaba katılır. Sıvının iç kütlesi kendini korur.
- **Sıkışma filmi:** sıvının içinde birbirine yaklaşan iki yüzey sıvıyı aradan sıkıştırıp çıkarır, sıvının akmazlığı da onları tutar. Parçacıktan dar aralıkta parçacık kalmaz; bu yüzden her ıslak temas yamasına Reynolds yağlamasından gelen film, yamanın ortasında verilir. Yanındaki bir parçacık iki yüzeye de değiyor ve araya başka cisim girmiyorsa yama ıslaktır: bardağın içindeki, altındaki masayı ıslatmaz. Yüze yüz değen bir yama, alanınca bir disk gibi yaklaşma hızına karşı $`F = \tfrac{3\pi}{2}\,\mu R^4 v / h^3`$ (Stefan), eğilmesine karşı $`M = \tfrac{\pi}{8}\,\mu R^6 \omega / h^3`$ ile direnir. İki yüz birbirinin üstünde kayarken film kesilir: onları $`F = \mu A v / h`$ ile, biri öbürünün üstünde dönerken $`M = \tfrac{\pi}{2}\,\mu R^4 \omega / h`$ ile tutar. Aradaki sıvının yoldan çekilmesi de gerekir: yanında $`\tfrac{3\pi}{20}\,\rho R^4 / h`$ kadar kütle taşır ve $`\tfrac{15\pi}{56}\,\rho R^4 v^2 / h^2`$ ile iter (Kuzma). Suda düşen bir şeyi ağdalılıktan çok önce bu durdurur. Eğri bir gövde küre gibidir, $`F = 6\pi\,\mu R^2 v / h`$. Her biri temaslarla birlikte çözülen örtük bir sönümleyicidir; aralık ne kadar daralırsa daralsın tutar, 10 µm'nin altında yüzeylerin pürüzü değer. Aralık bir parçacığa genişledikçe söner, orada parçacıklar taşır. Yüzeyler ayrılırken çeker, en çok film üzerindeki ortam basıncı kadar; ötesinde film kavitasyona uğrar. Yaptığı iş temasın ısısıdır. Suyun içinde tabana oturan disk Stefan yasasına %0,6 içinde, balın içinde oturan bilye kürenin yasasına %0,6 içinde uyar. Bir kenarın ya da köşenin (yama alanı yok) filmi yoktur. Filmin itişi sıvıya bütün yüze yayılmış olarak, yüzü düz tutan döndürmesiyle bildirilir; filmin tuttuğu blok sıvının çözümünde de yerinde durur.
- **Tabanda yatanın altı:** tabanda yatan bir bloğun altındaki aralığa parçacık sığmaz, ama oradaki su yine de iter. Aralık, iki gövdenin değdiği yerden 1,5 parçacıktan çok ayrıldıkları yere dek izlenir. Kenarındaki basınç oradaki parçacıklarınkidir; kuru kenarda sıfırdır, çatlaktan akış olmaz. İçeride $`\nabla^2 (p - \rho\,\mathbf{g}\cdot\mathbf{x}) = 0`$'dır, duran ince bir filmdeki gibi. Aralıkta duran parçacıklar kendileri iter; basıncın itişinden onların eksik bıraktığını iki gövde eşit ve zıt olarak alır. Taş blok tabana, ağırlığından yerini aldığı suyunkini çıkarınca kalanla basar; tahta blok yüzeye çıkar; arkası kuru bir baraj tabanı boyunca $`\rho g h`$'nin yarısıyla kaldırılır; açık bir deliğin üstündeki tıkaç yerinde tutulur.

| Sıvı (20 °C) | Yoğunluk (kg/m³) | Viskozite (mPa·s) | Yüzey gerilimi (mN/m) |
| --- | --- | --- | --- |
| Su | 998,2 | 1,002 | 72,8 |
| Deniz suyu | 1024,8 | 1,08 | 73,5 |
| Etil alkol | 789,3 | 1,20 | 22,3 |
| Süt | 1030 | 2,0 | 45 |
| Ayçiçek yağı | 919 | 55,8 | 33,5 |
| Gliserin | 1261 | 1410 | 63,4 |
| Bal | 1420 | ≈10 000 | 50 |

## Zaman adımı

Bir alt adımda hiçbir parçacık, parçacık aralığının 0,3'ünden fazla yol almaz (CFL koşulu). Su hızlandıkça alt adım sayısı kendiliğinden artar.

Parçacıkların çekimi açık (explicit) adımlanır; bu yüzden alt adım, tek parçacık boyundaki kılcal dalganın süresinin 0,55'ini de aşmaz: $`\sqrt{\rho s^3/2\pi\sigma}`$ (Brackbill, Kothe ve Zemach 1992), suda 2 mm aralıkta 4,2 ms, 1 mm'de 1,5 ms, 0,5 mm'de 0,52 ms. 1,15 mm ve daha iri parçacıkta sınır 1 ms'nin üstünde kalır. Payın 0,6'sına kadar duran su 1 mm/s dolayında, 0,7–0,9'unda 10–40 mm/s kıpırdar; iki katında kabından fışkırır. Dünya başlamadan önceki yerleştirme de aynı sınıra uyar.

**Canlı görüntü** etkileşimlidir:

- Sıvı (yaklaşık 3000 parçacık, 4 yineleme) sakinken 3 ms'de bir çözülür; bir parçacık ya da duvar bu sürede parçacık aralığının 0,3'ünden çok gidecekse ya da sıvının taşıdığı bir şey bir yere değmek üzereyse 1 ms'lik her fizik adımında. Durgun su 3 ms'de de ortalama yoğunluğunu ve tabandaki ağırlığını korur; en çok sıkışan parçacık %1,2 yoğundur, 1 ms'de %0,3. Suyun basıncı daha kısasını isterse adım yine kısalır (yukarıda, basınca göre alt adım). Sıvı, cisimlerin gideceği yere göre onlardan kendi adımı kadar önde çözülür ve onları bütün o süre iter; cisimler tam sıvının verdiği itmeyi alır.
- Durgun bardaktaki durgun su "uyur"; üstünde ya da içinde yüzen bir şey varsa onunla birlikte. Parçacıklar yüzen cismi durgun suda da saniyenin beşte birinde 0,1 mm kadar dürter, bir oraya bir buraya. Bu yüzden cisim (ve üstünde duran yükü) 0,6 s boyunca yerinden parçacık aralığının 0,15'inden çok ayrılmadığında durmuş sayılır. Uyuyan su onu, dururken verdiği ortalama itişi dengeye getirerek yerinde tutar. Cismi taşıdığı ağırlığın beş binde birinden çok iten bir şey (rüzgâr, el, ip) suyu uyandırır.

**Render** her şeyi tam hesaplar; ne kadar sürdüğü önemsizdir:

- Sıvının alt adımı parçacıklarının arasına göredir: Hızlı'da en çok 0,5 ms, Standart'ta 0,25, Hassas'ta 0,2, Referans'ta 0,1 ms; uyku yoktur.
- **Doğruluk** **Otomatik**'teyken iki adımın sonucu karşılaştırılırken sıvının ağırlık merkezinin yolu da sayılır (fark gittiği yolun onda birini, en az 0,5 mm'yi geçmemeli).
- Sıvı, dünya başlarken hacmini tam dolduran bir ızgarayla (yükseklikte tam sayıda katman) kurulur, kütlesi başlangıç sıcaklığının yoğunluğuyla ρ(T₀)·V'ye eşitlenir ve zaman ilerlemeden yoğunluk kısıtı izdüşürülerek durgun hâle getirilir: su ilk andan gerçek kütlesinde ve yoğunluğunda, hareketsiz başlar.
- Basınç, en büyük sıkışma bir toleransın altına inene kadar yinelenir (Hassas'ta %0,2, Referans'ta %0,05); sabit bir yineleme sayısıyla yetinilmez. Canlıdaki gibi önceki adımınkinden başlar: her adımda sıfırdan bulununca yoğunluk tutuyor, ama tek tek parçacıkların basıncı 36 mm suda ±70 Pa oynuyordu, şimdi ±18 Pa.
- Doğruluk ayarına göre 8 000–120 000 parçacık kullanılır (Hassas'ta 40 000).
- Yüzey daha ince bir ızgarada çıkarılır.

## Görünüş

Yüzey parçacıklardan şu adımlarla kurulur:

1. Parçacık merkezleri komşularına doğru yumuşatılır (Yu ve Turk 2013). Bu, durgun yüzeyi düzleştirir.
2. Her parçacığın çekirdeği, komşularının dağılımına göre (kovaryansının ana eksenleri) gerilir. Bunlar Yu ve Turk'ün anizotropik çekirdekleri:
   - ince bir tabakada düzlem içinde uzar, normal yönde incelir;
   - ince bir akışta akış yönünde uzar;
   - sıvının içinde yuvarlak kalır.

   Böylece kuru bir tabana yayılan tabaka ve düşen akış kesintisiz görünür.
3. $`\phi = \sum_j W(\lvert G_j(x - \bar x_j)\rvert)\det G_j / S_0`$ alanı bir ızgarada örneklenir.
4. $`\phi = 1/2`$ yüzeyi "surface nets" yöntemiyle çıkarılır; normaller alanın gradyanından gelir.
5. İkiden az komşusu olan, tek başına uçan parçacıklar damlacık olarak çizilir. Canlı görüntüde her damla, gerçek bir kameranın 1/60 s'lik pozlamasında çizeceği iz kadar hızı yönünde uzatılır; düşen ince bir akış kopuk toplar değil, bir şerit olarak görünür.

WPF'te gölgelendirici olmadığı için optik köşe başına hesaplanır:

- Yüzeyin kameraya göre Fresnel yansıması Schlick yaklaşımıyla bulunur; su için $`F_0 = ((n-1)/(n+1))^2 \approx 0{,}02`$.
- Dik bakınca sıvı neredeyse saydamdır ve kendi rengini gösterir.
- Yatık bakınca gökyüzünü yansıtır.
- Keskin bir parlama güneşi taşır.

Cam ve akrilik parçalar sıvıdan sonra çizilir; bu sayede su bardağın içinden görünür.

## Birden çok sıvı

Değen sıvılar tek çözücüde birlikte adımlanır. Her biri kendi kütlesini, sıcaklığını, ölçümlerini ve defterlerini tutar; adımda parçacıkları bir arada durur.

- **Basınç:** bütün parçacıkların hacmi aynıdır, bu yüzden kısıt kütleyi değil hacmi sayar (Solenthaler ve Pajarola 2008). Bir çiftin itişleri eşit ve terstir; her parçacık kendi sıvısının $`1/\rho`$'suyla yürür. Suyun üstündeki yağın altında taban $`\rho_1 g h_1 + \rho_2 g h_2`$'yi %0,1 içinde taşır.
- **Aralarındaki gerilim:** iki ayrı sıvının çifti $`\sigma_1 + \sigma_2 - \sigma_{12}`$ ile çekişir; bu, onları ayırmanın işidir. $`\sigma_{12}`$ ayçiçek yağı ile ötekiler arasında 26 mN/m ([su üstünde ölçülmüş](https://doi.org/10.3390/pr9112002)), karışanlar arasında 0'dır.
- **Akmazlık:** iki ayrı sıvının çifti, ikisinin harmonik ortalamasıyla sürüklenir.
- **Isı:** sıvının ıslattığı parçaya geçer gibi, art arda birer filmden geçer. Yalnız açık havanın altında kalan buharlaşır.
- **Parçacık boyu:** birlikte çözülen sıvıların aralığı tektir. Birbirine değerek ya da üst üste çizilenlere dünya kurulurken ortak aralık verilir. Akan bir muslukla yukarıdan bakınca ona 5 cm'den yakın duranlara ve kendi aralıkları 1,6 kattan yakın olanlara da verilir; biri ötekine boşaltılan iki bardak gibi. Üst üste çizilen ikisinden küçüğü oradadır, büyüğü o kadar eksiktir.
- **İki boy buluşunca:** ötekiler değene kadar kendi aralığında kalır. Öteki boydan bir parçacığa değen parçacık, büyük aralığın üç katı içinde öteki boydan daha çok sıvı varsa onun boyuna geçer: havuza dökülen bardak, düştüğü yerde havuzun boyunu alır. Kütlesi, momentumu ve ısısı onunla gider. Bunlar bir parçacık edene kadar bekler, sonra en yakın boş yere konur; orada gereken yer adımdan önce açılır ve hız vermez. Cinsi ayrıysa geçen kısım, kendi cinsinden o aralıkta ikinci bir sıvı olur; ölçüm ikisini bir sayar.
- **Verdiği:** iki yarım çizilen su, tek seferde çizilmiş gibi durur; musluk, içine aktığı suyu yükseltir; kendi kadar suyun altından bırakılan 15 mm yağ 3 saniyede üste çıkar. Birbirine ulaşmayan sıvılar, son bitine kadar tek başlarına gidecekleri gibi gider.

## Açık su (havuz, göl, deniz)

`water` bir sıvıya (su, deniz suyu …) ayarlanmış bir gövde parçacık değil açık sudur: kutusunun üstünde, yüzeyi kutunun tepesinde, parçacıkla doldurulamayacak kadar büyük bir havuz. Yüzeyi doğrusal (Airy) dalgalar taşır: `water.wave` yüksekliğinde, `water.wavelength` boyunda, +x'ten `water.wavedir` derece yönde, derinliğine göre $`\omega^2 = g k \tanh(k d)`$ ile; bir de akıntı (`water.current.x`, `water.current.y`). İçindeki her parça yerel yüzeyin (eğimine yatırılmış) altında tam kırpılan hacminden Arşimet kaldırması, hareket eden suya (akıntı ve dalga yörüngesi) karşı sürükleme, dönmesine yüz yüz sönüm ve taşıdığı suyu eklenen kütle olarak ($`0.5\,\rho V`$) alır; bu sonuncusu bağlı olduğu bütün eklemli düzene göre. Oyuk bir tekne su kenarından taşana kadar su hattının altındaki bütün dış kutusu kadar su taşırır; taşınca dolar ve batar. Kuru bir teknenin içindeki şey kendi kaldırmasını almaz. Yüzeyinin altındaki pervane, parçacıklı tanktaki gibi suyun yoğunluğuyla çalışır. Aynı tekne gölde parçacıklı tanktaki kadar derin yüzer, kutu duba hidrostatik periyodunda yalpalar, küçük bir şamandıra dalgaları izler.

## Yüzen parça nereden taşınır

- **Açık su** (`WaterStability`): batan hacim ve kaldırma merkezi (gövde yüzeyde tam kırpılır) ve ağırlık merkezi. Parçanın kendi iki yatay ekseni etrafındaki metasantr yükseklikleri de verilir: BM, su düzlemi sabit su çekimiyle bir miliradyan yatırılınca kaldırma merkezinin kayması (her gövde için I_su hattı/V), GM = BM − BG. Suyun yarı yoğunluğunda 400 × 300 × 100 mm kutu mavna: B omurgasının 25,00 mm üstünde, GM 125,00 ve 241,67 mm, tam KB + B²/(12T) − KG.
- **Parçacıklı sıvı** (`LiquidPush`): parçaya itiş ve döndürme, ve etki çizgileri üstündeki basınç merkezi (merkezinden F × M/|F|²). Tankın yan duvarında 60 mm suda 19,7 mm yukarıda etki eder (üçte bir: 20,00).

## Doğrulama

Sayılar [12. Doğrulama](../kullanim/12-dogrulama.md) sayfasındadır:

- **Durgun su:** 6 cm su, yan duvara hidrostatik kuvvetini %0,5 içinde uygular. İç yoğunluk gerçek yoğunluğun %0,1 içindedir, en büyük sıkışma %1'in altındadır (render'ın 0,1 ms adımında %0,01).
- **Başlangıç:** bardaktaki su dünya başlarken tam ρV kütlesinde (odanın 25 °C'sinde ρ 997,05 kg/m³) ve hareketsizdir.
- **Serbest kap:** zemindeki serbest bir kap, içindeki suyun ağırlığını %0,1 içinde taşır.
- **Baraj yıkılması:** su cephesi Martin ve Moyce (1952) deneyinin %3–8 önündedir. Sayısal yöntemler bu deneyde genelde önde gider, çünkü deneyde kapak bir anda kalkmamıştır.
- **Buharlaşma:** bir metrekare su yüzeyi, Shah'ın (2012) ölçülmüş havuz buharlaşması korelasyonunun %6 içinde buharlaşır (25–80 °C su, 20–25 °C oda). Küçük bir kap metrekare başına daha hızlı buharlaşır, çünkü sınır tabakası incedir.
- **Dibe batan blok:** su bardağına bırakılan çelik blok tabana iner, altındaki su filmine sekmeden oturur ve bardakta kalır. Su üstüne kapanırken bir iki damla sıçratır, damla arada bir kenardan aşar. Blokla taban arasında sıkışan parçacık bir duvardan ötekine itildikçe hız kazanıyor, 27 m/s ile fırlıyor ve bloğu bardaktan atıyordu. Artık bir duvarın itmesinin yalnızca parçacığı duvara karşı durduran payı (esnek olmayan temas) ona hız, duvara tepki verir; gerisi onu yalnızca çakışmadan kurtarır. Bloğun altından dışarı sızan parçacık bloğun yanına, orada duran suyun içine çıkarılır; bunun sıkıştırdığı da 20 ms içinde yavaşça bırakılır. Bir anda bırakıldığında suya bardaktaki bütün enerjinin %43'üne kadarını yoktan veriyordu. 1,8 ya da 7,85 g/cm³'lük bir bloğun battığı 36 bardakta su ile blok artık 10 ms içinde en çok %0,35 kazanır.
- **Yüzen tekne:** 100 × 60 × 40 mm'lik, 2 mm duvarlı içi boş PLA tekne 100 g yükle Arşimet'in söylediğinden 0,1 mm derin yüzer (24,2 mm, kuram 24,1; parçacık aralığı 5 mm). Yükü tabanındayken 10° yatırılınca 0,3 s içinde doğrulur; yükü 60 mm'lik direğin üstündeyken (ağırlık merkezi metasantrın üstünde) alabora olur.
- **Delikten boşalma (Torricelli):** bir tank tabanındaki 16 mm'lik yarıktan √h = √h₀ − Cd·A·√(2g)/(2·A_tank)·t ile boşalır. Parçacıklar yarık boyunca dört parçacıkla Cd 0,566, 5,3 ile 0,579 veriyor; eksik çözünürlüğün, yarık boyunca parçacık sayısında birinci dereceden ve 0,617'ye gidiyor (keskin kenarlı deliğin 0,61'i). Parçacıktan dar bir aralık suyu tutar: sıvı kendi aralığında çözülür, ondan ince bir çatlaktan sızıntı görülmez (`OrificeTests`).

## Sıcaklık, yoğunluk ve kaynama

Sıvının tek bir sıcaklığı vardır (karıştığı varsayılır); ıslattığı parçalarla ve serbest yüzeyinden havayla ısı alışverişi yapar ([Isı](03-isi.md)).

- **Akmazlık:** Andrade, $`\mu(T) = \mu_{20}\,e^{B(1/T - 1/293{,}15)}`$; kaynama noktasına kadar (en çok 250 °C).
- **Yoğunluk:** suda Kell'in (1975) denklemi, 0–100 °C'de tablolara %0,01 içinde; öbür sıvılarda $`\rho(T) = \rho_{20}/(1 + \beta\,(T - 20))`$. Parçacıkların kütlesi değişmez, kısıtın $`\rho_0`$'ı o sıcaklığınkidir: ısınan sıvı genleşir. Sıcak yerleştirilen sıvının kütlesi $`\rho(T_0)\,V`$'dir.
- **Buharlaşma:** sıvı kaynama noktasının altında da serbest yüzeyinden buharlaşır. Yüzeyle hava arasında yatay yüzeyin doğal taşınımı vardır (Lloyd ve Moran: $`Nu = 0{,}54\,Ra^{1/4}`$, $`Ra > 10^7`$'de $`0{,}15\,Ra^{1/3}`$; üstündeki hava hem sıcaklığı hem de içindeki buhar yüzünden hafifler; en az 2 W/m²K, çünkü bir odanın havası hiç tam durmaz). Buhar aynı akışla taşınır (Chilton–Colburn benzeşimi):

  ```math
  \dot m = \frac{h}{\rho\,c_p\,Le^{2/3}}\,A\,(\rho_{v,s} - \rho_{v,\infty})\,\frac{\ln\big((1 - x_\infty)/(1 - x_s)\big)}{x_s - x_\infty}
  ```

  $`\rho_{v,s}`$ yüzeyin sıcaklığında doymuş buharın yoğunluğu, $`\rho_{v,\infty}`$ odanın nemindeki. Son çarpan, kaynamaya yaklaşınca buharın durgun havadan kendi çıkışıdır (Stefan; 80 °C suda üçte bir daha fazla). Buharlaşan kütle gizli ısısını sıvıdan alır ve yüzeyden parçacık parçacık eksilir. Yüzey, sıvının yukarıdan kapladığı alandır (bardağın ağzı, birikintinin üstü). Odanın nemi dünyanın atmosfer ayarından gelir (varsayılan kuru hava).
- **Kaynama:** sıvının buhar basıncı Antoine denklemine uyar, $`\log_{10} p = A - B/(C + T)`$ (p mmHg, T °C; deniz suyunda ve sütte çözünenler onu Raoult'a göre %1,9 ve %1 düşürür). Sıvı, buhar basıncının havanın basıncına eşit olduğu sıcaklıkta kaynar: su deniz seviyesinde 99,997 °C'de, dünyanın atmosfer ayarlarında 2000 m'de 93,4 °C'de. Kaynama noktasının üstüne çıkmaz: ısı adımında o sıcaklıktaki net ısı girişi $`P`$ buhara gider, $`\Delta m = P\,\Delta t / L(T)`$ kadar kütle en üstteki parçacıklardan başlayarak yüzeyden eksilir. Gizli ısı sıcaklıkla düşer (Watson, $`L \propto (T_c - T)^{0{,}38}`$: su 20 °C'de 2,49, 100 °C'de 2,257 MJ/kg).

| Sıvı | ρ (20 °C, kg/m³) | β (1/K) | Kaynama (1 atm) | L (MJ/kg, kaynarken) |
| --- | --- | --- | --- | --- |
| Su | 998,2 | Kell | 100 °C | 2,257 |
| Deniz suyu | 1024,8 | suyun eğrisi | 100,6 °C | 2,26 |
| Etil alkol | 789,3 | 1,09·10⁻³ | 78,4 °C | 0,846 |
| Süt | 1030 | suyun eğrisi | 100,2 °C | 2,26 |
| Ayçiçek yağı | 919 | 7·10⁻⁴ | kaynamaz | — |
| Gliserin | 1261 | 5·10⁻⁴ | 290 °C | 0,97 |
| Bal | 1420 | 5·10⁻⁴ | kaynamaz | — |

## Buhar, sis ve yoğuşma

Sıvının üstündeki hava, buharı görünecek kadar sıcaksa (oda havasıyla karışınca 0,4 g/m³'ten çok sis verecekse) **çözülür** (`WorldPhysics.Steam.cs`, `Mechanics/AirFlow.cs`). Daha zayıf buharlaşma parsellerle taşınır; onların kuralları aşağıda.

Çözülen hava:

- **Izgara:** sıvının çevresine kurulan bir kutu. Hücreler yüzeyin üstünde yarıçapının beşte biri kadardır, dışarı ve yukarı doğru büyür; çizgiler bardağın ağzına ve kapağın hizasına oturur. İki hücrenin ortası arasından bir yüzey geçiyorsa aralarındaki yüz kapalıdır: hücrelerden çok ince bir cam ya da kapak sızdırmaz.
- **Akış:** sıkıştırılamayan, kendi ağırlığıyla sürülen gaz. Her hücrenin havası sıcaklığından, buharından ve sisinden ne kadar hafifse o kadar kaldırılır, $`g(\rho_{oda} - \rho)/\rho_{oda}`$; basınç, hızı hacmini koruyacak hâle getirir (çok ızgaralı önkoşullu eşlenik gradyan). Yalnız buharın kendi hacmi içeri girer, yoğuşan buharınki çıkar. Buhar, ısı, momentum ve girdaplar yüzlerden geçen havayla taşınır; hiçbiri kaybolmaz.
- **Girdaplar:** hücreden küçük olanlar enerjileriyle ($`k`$) ve onun ısıya dönme hızıyla ($`\varepsilon`$) taşınır, $`\nu_t = 0{,}09\,k^2/\varepsilon`$. $`C_{\varepsilon 1}`$ yuvarlak akışların 1,60'ıdır: yükselen bir kolon havayı ölçülen kolonlar gibi içine alır ($`\alpha = 0{,}10`$; ölçülen 0,10–0,12), bırakılan sıcak bir hava topu yüksekliğiyle orantılı genişler ve yüksekliğinin karesi zamanla düzgün artar. Durgun odanın kendi girdapları (2 cm/s) buharı hafifçe sallar.
- **Sıcaklık, buhar ve sis:** hücre, içindeki su ve ısıyla tek bir dengededir: suyun havanın taşıyabileceğinden fazlası sistir ve gizli ısısını o havaya vermiştir. Sıcak doymuş havanın soğuk havayla karışması aşırı doymaya yol açar; buhar bu yüzden görünür. 95 °C'lik bir bardağın en yoğun hücresinde 8,9 g/m³ sis vardır; karışma çizgisinin tepesi 10,1'dir.
- **Parçalar:** bitişiğindeki hava parçaya ısı verir ya da ondan alır (hızında, bir plakanın laminer tabakası; durgun havada kendi taşınımı) ve sürtünmeyle yavaşlar. Çiy noktasının altındaki bir yüzeyde buhar ısı-kütle benzeşimiyle yoğuşur; buharın havanın çoğu olduğu yerde yüzeye doğru kendi akışı bunu hızlandırır (Stefan, $`\ln\frac{P - e_s}{P - e_\infty}`$). Gizli ısısını ve duyulur ısısını o parça alır.
- **Kutudan çıkan** buhar parsel olarak sürer, inceldiğinde odaya karışır. Kütlesi her adımda son basamağına kadar yazılır.
- Hava kendi çekirdeğinde, fiziğin geri kalanının yanında ilerler (saniyede 20 adım); sonucu ne zaman biterse bitsin aynıdır.

Buharın görüntüsü bu hücrelerden çizilir: damlacıkların sönümü $`\beta = 3\,LWC/(2\,\rho_l\,r_d)`$ ($`r_d = 5`$ µm) boyunca ışık azalır, güneşin ve göğün ışığı saçılır. Hücreden ince yapı, girdapların kendi boyu ve hızıyla akışa taşınan bir dokudan gelir ve toplam sisi değiştirmez. `render.frame` `style: real` ile aynı hacmi çizer, kayıtlı koşular onu oynatır.

Parseller:

- **Çıkış:** parsel, sıvının sıcaklığında doymuş havadır; o buharı taşıyacak kadar büyüktür ($`V = m/(\rho_{sat} - \rho_{oda})`$) ve buharın yüzeyden çıktığı hızla (Stefan akısı; kaynayan suda ~0,1 m/s) kalkar. Sıvının havuzlarının serbest yüzeyinden, rastgele seçilen bir sütunun en üst parçacığının üstünden çıkar: buhar yüzeyden eşit ayrılır. Havuz, parçacıkların bir buçuk aralıktan yakın komşularla bağlı olduğu, sıvının en az onda birini tutan kısmıdır. Kapağın ya da bardak ağzının altına sıçramış bir parça ya da asılı bir damla yüzey sayılmaz, kaynama da parçacıklarını oradan almaz.
- **Hareket:** sıcaklığı ve içindeki buhar yüzünden kaldırma kuvveti alır (su buharı havadan hafif, 18 g/mol; etil alkolünkü ağır, 46 g/mol: bardaktan taşıp aşağıda kalır). Havanın sürüklemesi küreninkidir ($`C_D = 0{,}5`$); rüzgâr onu taşır.
- **Karışma:** yükselen bir ısıl gibi gittiği yolun 0,2'si kadar genişler, durgun odada da girdaplarla yayılır ($`K = 2 \cdot 10^{-4}`$ m²/s). Aldığı hava odanın sıcaklığında ve neminde gelir; parsel soğur ve incelir.
- **Sis:** parseldeki buhar havasının o sıcaklıkta taşıyabileceğinden fazlaysa fazlası damlacığa yoğuşur ve gizli ısısı parseli ısıtır. Sıcak doymuş havanın soğuk havayla karışması aşırı doymaya yol açar; buhar bu yüzden görünür. İncelince sis yeniden buharlaşır. Görünürlük damlacıkların sönümüdür: $`\beta = 3\,LWC/(2\,\rho_l\,r_d)`$, taze buharın $`r_d = 5`$ µm damlacıklarıyla.
- **Yoğuşma:** çiy noktasının altındaki bir parçaya değen parsel, ısı-kütle benzeşimiyle ($`h/(\rho c_p Le^{2/3})`$, değdiği alan üzerinden) yoğuşur; gizli ısısını ve sıcaklığının duyulur ısısını o parçaya verir. Sisi de üstüne çöker. Parsel bir kapaktan geçemez, altında yayılır.
- **Kapalı kap:** sıvının üstü kapalıysa (her yanında kabın duvarı, üstünde kapak; sıvının yüzeyinden atılan bir dik ve sekiz yatay ışınla bulunur; kabın içinde kalan ve yanından yukarı yol olan cisim, örneğin içine düşen taş, kapak değildir) sıvı odanın havasına değil kabın iç havasına buharlaşır. İç havadaki buharı parsellerinden sayılır, dağılıp odaya karışmaz; buharlaşma, iç hava sıvının yüzeyinde tutulabilenle doyunca durur. Bir kabın içinde buhar önce sıvının üstündeki hava sütununu geçer: açık kapta ağza, kapaklıda iç havanın ortasına kadar. Bu difüzyondur; sütunun havası altta daha hafifse (daha sıcak ya da daha nemli) sütunun kendi taşınımı onu hızlandırır (Globe ve Dropkin'in alttan ısıtılan katmanı, $`\text{Sh} = 0{,}069\,\text{Ra}^{1/3}\text{Pr}^{0{,}074}`$, en az 1), ağzın taşınımıyla seri bağlıdır; havadan ağır buharın (etanolünkü) sütunu durgun kalır ve yalnız difüzyonla geçer. 40 °C ve %50 nemli odada 85 mm derindeki 40 °C'lik su 95 µg/s buharlaşır; sütununun saf difüzyonuyla (~26) çıplak bir yüzey (birkaç yüz, eskiden olduğu gibi) arasındadır. Kapaklı bardak aynı hızla başlar ve iç havasını $`1 - e^{-t/\tau}`$ ile doldurur, τ iç havanın tutabileceğinin o hıza oranıdır (76 s): 30 s'de %28; yaklaşık %5'i kapağın kenarından sızar. Su her adımda bir yerdedir: bardakta, parsellerde buhar ve sis, kapakta film, geri damlayan, odaya karışan, kuruyan ya da parsel olmayı bekleyen; toplamları 6 s boyunca son mikrograma kadar korunur.
- **Damla:** yoğuşan film, bir yüzeyin altında asılı filmin damlalara ayrıldığı aralıkta (Rayleigh–Taylor dalga boyu $`2\pi\sqrt{2}\,l_c`$, su için 24 mm) toplanır. Bir parçada yoğuşan iki sıvının damlaları (ya da odanın çiyiyle bir sıvınınkiler) ayrı toplanır, ayrı kurur, ayrı düşer. Tate kütlesine ($`2\pi\,l_c\,\sigma \cdot 0{,}6/g`$, su 75 mg, etil alkol 15 mg) varınca sıvının kendi parçacıkları olarak oradan düşer ve sıvının ısısına kendi sıcaklığıyla katılır. Sıvı kaynarken önce havuzlarından eksilir; kapağın altında asılı damla kaynamaz.
- **Çiy:** odanın kendi nemi de, havasının çiy noktasının altındaki bir parçada yoğuşur (soğuk bir kutu terler). Dünyada hiç sıvı olmasa da olur. Hızı parçayı soğutan aynı $`h`$ ile ısı-kütle benzeşiminden, havaya açık yüzeyi üzerinden gelir, $`\dot m = h_m A (\rho_{v,oda}\,T_{oda}/T_s - \rho_{sat}(T_s))`$: odanın buharı aynı kısmi basınçla parçanın sıcaklığında alınır, çünkü yoğuşmayı kısmi basınç belirler. İki sıcaklıktaki yoğunluklar karşılaştırılınca çiy noktası 0,45 K düşük çıkıyordu; şimdi 25 °C ve %60'ta 16,71 °C, Magnus–Sonntag bağıntısıyla 0,02 K içinde. Havaya açık yüzey ışınla ölçülür: zemine ya da başka parçaya dayanan yüz çiy almaz (yerdeki küpte 5/6). Sıvının buharlaşması ve parselin bir parçada yoğuşması da aynı kısmi basınçla hesaplanır. Yüzeye bir damla aralığında eşit dağılır; parçanın bir şeye dayandığı yerde oluşmaz. Gizli ısısını parça alır. Çiy noktasının üstündeki bir parçadaki yoğuşma aynı yolla odaya geri kurur ve parçayı soğutur: ıslattığı alan üzerinden, ince çiy için en az 10 µm'lik bir film kadar. Buharın değdiği yerde kurumaz, oradaki hava buharındır. Çiyin damlaları da akar ve düşer. Dünyada suyu yoksa düşen damla onun için yapılan bir su olur (**Yoğuşan su**).
- **Akış:** eğik bir yüzeydeki damla, yüzey boyunca ağırlığı temas çizgisinin tutuşunu yenene kadar yerinde kalır. Bu Furmidge ölçütüdür: $`m g \sin\alpha = \sigma\,w\,(\cos\theta_r - \cos\theta_a)`$. $`\theta_a`$ ve $`\theta_r`$ parçanın malzemesinin ilerleyen ve gerileyen açılarıdır (*Damlanın tutunması*); $`w`$ damlanın yarım küre başlık olarak genişliğidir. Çelikteki su dik duvarda 7 mg'da kayar; 12°'den dik bir kapağın altında düşecek kadar ağırlaşmadan (75 mg) akar. Sonra temas çizgisindeki sıvı kamasının izin verdiği hızla kayar (Cox–Voinov, önde ve arkada çizginin uzunluğu başına $`3\mu U \ln(w/2\lambda)/\theta`$, $`\lambda`$ bir nanometre). Parçanın yüzeyini kenarlarından dönerek izler, yolundaki damlaları toplar ve daha aşağı gidemediği yerde birikir. Eğik bir kapak alt kenarından damlar; bardağın duvarındaki film suya geri akar ve parçacık parçacık ona katılır.

900 °C'lik taşın kaynattığı suyun üstündeki soğuk kapak 3 s'de 0,66 g yoğuşma alır: bardağın ağzında yaklaşık 1,5 kW/m²K, biraz hava karışmış buharın yoğuşmasında olağan. Kapağın ortalaması gizli ısıyla 15 K ısınır. İlk damla ~5 s'de suya düşer. 25° eğik bir kapağın altında buhar yokuş yukarı da yayılır; 8 s'de 25 mg'dan ağır her damla alt kenara akmış ya da oradan damlamıştır (yoğuşanın beşte dördü), küçükleri yerinde durur. 25 °C ve %60 nemli odada 5 °C'lik 60 mm çelik blok 10 s'de 6,9 mg çiy toplar; gizli ısısı (17,48 J), kuru odadaki eşine göre fazladan ısınmasıdır (17,41 J). Her parçanın üstündeki yoğuşma render'da bir kanaldır (**üstündeki yoğuşma**). Dünya görünümü sisi ve parçalardaki yoğuşmayı çizer: her nokta, kütlesinin yüzeye oturduğu genişlikte bir sıvı damlası; eğimde akarken görünür. Kayıtlı koşular damlaları da oynatır. **Kaplamalar (\`) → Buhar yoğunluğu** ve render penceresinin **Buhar yoğunluğu** kutusu görünmez buharı da gösterir: her sıvınınki kendi renginde (su mavi, etil alkol amber), odanın kendi buharının üstündeki yoğunluğu kadar koyu (log ölçek), açıklamalı. Kayıtlı koşular buharı da oynatır; her sıvının **havadaki buharı**, **sisi**, **parçalarda yoğuşan** ve **en yoğun buharı / sisi** kanalları render'ın zaman çizelgesinde açık gelir. Şablon: **Buhar: kaynayan su ve soğuk kapak**.

## Gelmeye devam eden sıvı (musluk, hortum, sızıntı)

`liquid.flow` (L/dk) verilen bir sıvı gövdesi sıvısını o debiyle yüzlerinden birinden verir: `liquid.flow.dir` o yüzü gövdenin kendi eksenlerinde adlandırır (`+z`, üst yüz; ya da `-z`, `+x`, `-x`, `+y`, `-y`). Sıvı yüzden bütün parçacık katmanları hâlinde, debinin o yüzden geçerken aldığı hızla çıkar, v = Q / A (yüzün alanı parçacıklarının hücreleri), gövdenin `temperature` sıcaklığında; `liquid.flow.max` litre gelene ya da sıvı 200 000 parçacığa ulaşana kadar. `liquid.empty` (`true`) onu kendi hacmi olmadan, yalnız akanla başlatır. Gelen sıvının sıcaklığı sıvının tek sıcaklığına karışır, ısı sığası hemen ona katılır. Dünyanın dışından gelir: enerji defteri onun sıcaklığını c·m·(T − T_oda) ve hareketini ½·m·v² odadan yazar (`sıvı kaynağı`). Ölçülen (`SourceTests`): 1 L/dk, 60 °C'lik 20 mm'lik musluk 3 s'de 48,72 mL veriyor (debinin 50,00 mL'si, bütün bir 1,62 mL'lik katman eksik), 60 °C suyun yoğunluğunda 47,91 g; ısı defteri getirdiği 7013 J'ün 0,0000 J'ü içinde kapanıyor.

## Sıvıyı ölçmek

- **Bir kabın tuttuğu** (`LiquidIn`): kabın kendi kutusundaki (tüpün ya da bardağın deliği ve yüksekliği) parçacıklar. Kütleleri, sıvının o sıcaklıktaki yoğunluğundan hacimleri ve hücrelerinin yaptığı hacim.
- **Yoğunluk hatası** (`LiquidDensityError`): iç parçacıkların ρ/ρ0 − 1'inin ortalaması ve en büyüğü. İç demek, çoğunluk kadar komşusu olanlar; yüzeyde ve duvarda daha az komşu yoğunluğu bile bile düşürür.
- **Ölçüm kesitinden debi** (`AddLiquidSection`, `LiquidSectionFlow`): herhangi bir yerde bir disk. Her alt adımda içinden geçen parçacıklar, durdukları yerden vardıkları yere bakılarak birer kez sayılır; normali boyunca işaretlidir, 0,1 s'de ortalanır; bir de geçenlerin toplamı.
- **Kaynağın debisi** (`LiquidSourceFlow`): on katmanında ortalanır.

Bardağa 30 mL döken musluk 29,90 g verir; altındaki kesitten 29,90 g geçer, bardak 29,90 g tutar, durgun su yoğunluğunun %0,15 içindedir.

## Su altında pervane

Pervane diskin bulunduğu ortamda çalışır (`WorldPhysics.MediumAt`): diskin yarıçapı içinde sıvı parçacıkları varsa o sıvının yoğunluğu, yoksa havanınki. İtki ve tork yoğunlukla ölçeklenir: suda havanın 815 katı. Suyun torku motoru yavaşlatır ve daha çok akım çeker. Disk, gövdeye verdiği itkinin tersini arkasındaki parçacıklara impuls olarak verir; momentum korunur, su diskten geçerken hızlanır. Pervanenin göbeği sıvıya katı bir plaka olarak değil itki diski olarak görünür (ince kanatlar suyu önlerinde süpürmez). Sürükleme torku göbeğin ataletine örtük uygulanır, böylece hafif göbek suda kararlı kalır.

## Sınırlar

- **Zayıf buhar parsellerle taşınır:** bir parsel içi düzgün bir puftur; içindeki karışma, girdap ölçeğinden küçük akış ve parsellerin birbirini etkilemesi yoktur. Çözülen havada ise yoğunluk farkı yalnız kaldırma kuvvetinde sayılır (Boussinesq), hücreden küçük girdaplar ortalamalarıyla girer ve bütün damlacıklar 5 µm alınır. Odanın nemi ayardan gelir, buharla artmaz. Kapalı bir kabın iç havası buharla dolar ve buharlaşmayı durdurur. Ağzına oturan bir kapağın altında (kapağın hemen altından sekiz ışın her yönde duvara değer) gazın basıncı yükselir: kapak inerken hapsolan hava, şimdiki sıcaklığında ve hacminde p·(T/T₀)·(V₀/V), ve o zamandan beri toplanan buhar, ρ_v·(R/M)·T. Kapağı yukarı iter (düşükse aşağı çeker), kabı da o kadar aşağı; sıvı o basınçta kaynar (Antoine). 0,2 mm'den fazla kalkan kapak onu dışarı salar; kaynayan tencerede hafif kapak tıkırdar. Aralıkla tutulan kapak basınç yapmaz. Gaz her fizik adımında kapağıyla birlikte yürür: sıkışınca p·V^1,4 sabit kalacak kadar ısınır, ısısını durgun havanın ilettiği hızla duvarlara verir. Kabın içinde inen bir pistonun çevresindeki g genişliğindeki boşluktan sızar: boyunca Δp = 12·μ·L·Q/(P·g³), girip çıkarken 1,5·ρ·u²/2. Sıvının yüzeyine bir parçacık aralığından yakın havanın basıncı hesaplanmaz. Çiyin hızı parçanın üstündeki durgun havanın katsayısıyla gider; bu katsayı boyutundan ve sıcaklık farkından gelir (Churchill ve Chu, bkz. Isı): havadan 20 K soğuk 60 mm'lik blokta yaklaşık 5 W/m²K. Eskiden sabit 10,45 W/m²K idi; çiy iki kat hızlı oluşuyordu. Yoğuşan film damlalar hâlinde toplanıp akar, ince bir tabaka olarak yayılmaz. 0 °C'nin altındaki yüzey odanın nemini buzun buhar basıncına (Buck) göre kırağı olarak, süblimleşme ısısıyla toplar. Üstündeki su donar, kırağısı da 0 °C'nin üstündeki ya da altındaki ısısının yettiği kadar erir; eriyene dek yüzeyi 0 °C'de tutar, eriyince su olarak akar ve damlar. Kırağı akmaz, yüzeyini yalıtır (taze kırağı, 150 kg/m³ ve 0,1 W/m·K) ve üstündeki teması kaygan yapar. Kırağının görünüşü (beyaz) henüz çizilmiyor.
- **Parçacıktan ince film yok:** bir parçacıktan ince bir tabaka (kuru tabana yayılan ilk su gibi) parçalara bölünür. Canlı görüntüde parçacık 3–4 mm'dir, Hassas render'da 1,7 mm, Referans'ta 1,2 mm. Kendiliğinden 1,2 mm'den ince seçilmez; sıvının parçacık aralığı verilirse 0,1 mm'ye kadar, en çok bir milyon parçacıkla, istenen kadardır. Döken bir bardağın dış yüzünden süzülen ince film de bu yüzden görünmez. Sıvının içinde birbirine yaklaşan iki yüzeyin arasındaki film ise dışarıda kalmaz: yukarıdaki sıkışma filmi onu taşır.
- **Tabandaki yuvarlak cisimler:** parçacıklar cisme göre küçük değilken bir kürenin altındaki itişleri kabadır. 22 mm'lik bir küre 4,5 mm parçacıkla yerini aldığı suyun ağırlığının 1,3 katıyla, 3 mm ile 1,1 katıyla kaldırılır; altı düz olanlar ağırlıklarının onda biri içindedir. Kürenin altındaki film onu inerken tutar, kayarken tutmaz. Diverjanssız çözücü, parçacıksız bir aralıktan itiş vermez.
- **En küçük damlalar:** canlı görüntünün parçacıkları 3–4 mm'dir: suyu çalkalanır, damlar, duvara tırmanır; ama birkaç milimetrelik bir damla orada tek parçacıktır. Yayılan bir birikintinin kenarı iki açısının söylediğinin yaklaşık 0,65'i, kuruyanınki 0,85'i kadar tutar. Çelik, alüminyum, ABS, ahşap, beton ve FR4 için ölçülmüş açı çifti yok; onlarınki ötekilerden geçen doğrudan gelir.
- **Girdap erken söner, yavaş giden cisim fazla direnç görür:** suyun ağırlığını taşıyan itişler bir girdabı döndürenlerin yüzlerce katıdır; dizilişlerindeki ve çözümlerindeki küçük sapma sürtünme gibi davranır. Su kaydığı ya da döndüğü yerde olduğundan 100–400 kat akmaz gibidir: 50 mm/s ile dönen 52 mm'lik girdapta 0,2 s sonra hızın %64'ü kalır (gerçek suda %99,7'si); su altında 10 mm/s ile yürütülen 20 mm'lik küpü su 3,5 mm'lik parçacıklarla 2,4 mN, 2,5 mm'liklerle 1,7 mN tutar, gerçekte 0,025 mN kadar. Hafifçe itilen yüzen cisim çabuk durur. Çalkalanma, eğilen bardak, fıskiye ve düşen damla neredeyse hiç dönmediği için bundan etkilenmez.
- **Durgun su hafifçe soluk alır:** kımıldamayan bir bardakta durgun su, başlangıçtan 0,2 s sonra yaklaşık 11 mm/s, bir saniye sonra 7 mm/s rms hızını korur (yüzeyi 20 ve 16, içi 10 ve 6): 3–4 mm parçacıklarda konuma dayalı çözücünün kalıntısı, adımda parçacığın yüzde birinden az. Çalkantı değildir: bir şey taşımaz, yüzen bir gövde yerinde kalır; ama küçük bir şamandıradaki (5 mm parçacıkta 40 mm en) ivmeölçer bunu adımdan adıma 0,02–0,05 g, jiroskop 3–5 °/s olarak okur.
- **Sıvılar birbirinde çözünmez:** su ve etil alkol birbirini iter, ısı alıp verir, ama her biri kendi parçacıklarında kalır. Karışan iki sıvının arasındaki yüz iki üç aralık kalınlığındadır ve üstündeki dalga 3 mm parçacıkta %7 yavaş gider. Her sıvının tek sıcaklığı vardır. İki sıvının arasındaki yüzün duvara değdiği çizgi tutunmaz.
- **İki boyun buluştuğu yer:** geçen kısım, bulunduğu yerin en çok bir aralık ötesine konur. İki ile dört sıvılı 36 rastgele dökmede enerji en çok %4 arttı; 10 mm parçacıkla birkaç katman derinliğinde olan ikisinde %6 ve %8. İnce bir sıvıya dökülen kaba sıvı çok daha fazla parçacık olur (10 mm'den 4 mm'ye her biri 16) ve koşu o kadar yavaşlar. Diverjanssız çözücü her sıvıyı ayrı çözer: orada iki ayrı cins yine birbirinin içinden geçer, koşu bunu bir kez söyler (`model_limit`).
- **Hava kabarcığı yok:** sıvının içinde hava kabarcığı oluşmaz.
- **Açık su dalga yapmaz:** içindeki gövde dalga yaymaz; dalıp çıkması ve yalpası bu yolla enerji kaybetmez (yüksekten bırakılan tekne inip kalkmayı sürdürür, düşürülen tekne su alabilir) ve yalpaya eklenen eylemsizlik yoktur. Dalgaları doğrusal ve tek dizidir, kırılmaz. Parçacıklar ve açık su karşılaşmaz: göle dökülen parçacıklı sıvı parçacık kalır.
- **Dar kap:** altı ile on iki parçacık genişliğindeki iki kollu bir preste 4 mm'lik parçacıklarla su, dengesinin yarım milimetre yakınında durur; parçacık küçüldükçe bu pay da küçülür.
- **Yan basınç tam ρ·g·d değil:** 6 cm durgun suyun yan duvara basıncı, 4 mm'lik parçacıklarla alt üçte ikide ρ·g·d'nin %2 içinde, yüzeye yakın yerde %5 altındadır; toplamı %1 eksiktir.
