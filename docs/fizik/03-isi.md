# Isı

Her parça bir ya da birkaç ısıl düğümdür. Elektriksel kayıplar, sürtünme ve sıcak gaz düğümleri ısıtır; ısı, vidalarla bağlı parçalara iletimle, havaya taşınım ve ışınımla gider. Sıcaklık geri dönüp devreyi ve mekaniği değiştirir.

## Düğüm denklemi

```math
C_i\,\frac{dT_i}{dt} = P_i \;-\; \sum_j G_{ij}\,(T_i - T_j) \;-\; h_c A_i\,(T_i - T_\infty) \;-\; \varepsilon\,\sigma A_i\,\left(T_i^4 - T_\infty^4\right)
```

| Sembol | Anlamı |
| --- | --- |
| $`C_i = m_i\,c_p`$ | Isıl kapasite (J/K): kütle × malzemenin özgül ısısı |
| $`P_i`$ | Düğümü ısıtan güç (W): $`I^2R`$, anahtarlama, sürtünme, gaz |
| $`G_{ij}`$ | Bağlı parçalar arası iletkenlik (W/K) |
| $`h_c`$ | Taşınım katsayısı (W/m²K) |
| $`\varepsilon`$ | Malzemenin yayınırlığı (PLA 0,92, alüminyum 0,1…) |

Ağ 50 ms adımla ilerler. Işınım doğrusallaştırılır: $`h_r = \varepsilon\sigma\,(T^2 + T_\infty^2)(T + T_\infty)`$.

Parçalar birbirine de ışır. Bir parçanın ötekileri görüşü $`F_{ij}`$, gövdesinin yüzlerindeki nokta ızgarasından kosinüs ağırlıklı yönlerde ışın atılarak bulunur; ışının ilk değdiği parça payını alır, bu yüzden başka bir parçanın arkasında kalan gölgelenir, zemin oda sayılır. İki parça $`\sigma (T_i^4 - T_j^4) / [(1-\varepsilon_i)/(\varepsilon_i A_i) + 1/(A F) + (1-\varepsilon_j)/(\varepsilon_j A_j)]`$ alışverişi yapar ($`A_i`$, $`A_j`$ her birinin ötekini gören yüzleri); bu, birbirini gören hücreler arasında paylaştırılır. Parça yüzeyinin ötekileri gören kısmı artık odaya ışımaz. Görüşler, bir parça ötekinden ya da odadan yarım kelvinden fazla farklıyken yarım saniyede bir yeniden atılır. Işın yalnız odadan çeyrek kelvinden fazla farklı parçalardan çıkar: ikisi de bunun içindeyse aralarında yarım kelvinden az fark vardır ve bir şey akmaz. Daha serin bir parçanın sıcakla alışverişindeki payı sıcağın onu görüşünden gelir ($`A_i F_{ij} = A_j F_{ji}`$); alışverişe katılan yüzleri, sıcağın ışınlarının değdiği yüzleridir. Çeyrek kelvini geçerek ısınan bir parça, duran görüşlere kendi ışınlarını ekler. Isıyla büyüyen bir parçanın ışınları büyümüş şeklinden çıkar, $`A F`$'si de büyümüş yüzleriyle sayılır (120 °C'deki PLA levhanın yüzü %1,4 geniş). Görüşler bunu izler: atıldıklarından beri binde bir büyümüş ya da küçülmüşse, hiçbir şey oynamasa da yeniden atılır.

## Taşınım: gerçek hava hızıyla

Bir katının taşınım katsayısı boyutundan, sıcaklığından ve üstünden geçen havanın hızından gelir; havanın etrafından aktığı boyutu, yani orta boyutu $`D`$ üzerinden (çubuğun ya da direncin çapı, küpün kenarı, kartın genişliği). Doğal taşınım Churchill ve Chu'nun, zorlanmış taşınım Churchill ve Bernstein'ın bağıntısıyla hesaplanır; ikisi $`\text{Nu} = (\text{Nu}_n^3 + \text{Nu}_f^3)^{1/3}`$ olarak birleşir:

```math
\text{Nu}_n = \left[0{,}6 + \frac{0{,}387\,\text{Ra}^{1/6}}{\left[1 + (0{,}559/\text{Pr})^{9/16}\right]^{8/27}}\right]^2, \qquad
\text{Nu}_f = 0{,}3 + \frac{0{,}62\,\text{Re}^{1/2}\,\text{Pr}^{1/3}}{\left[1 + (0{,}4/\text{Pr})^{2/3}\right]^{1/4}}\left[1 + \left(\frac{\text{Re}}{282000}\right)^{5/8}\right]^{4/5}, \qquad
h_c = \frac{\text{Nu}\,k}{D}
```

Havanın özellikleri film sıcaklığında alınır; $`h_c`$ 2 W/m²K'nin altına inmez, çünkü odanın havası hiç tam durgun değildir. Durgun havada havadan 20 K farklı 60 mm'lik blok 5,0 W/m²K, 10 K sıcak bir kart 4,2, 50 K sıcak 3 mm'lik çubuk 15, 120 K sıcak 2 W'lık direncin 5 mm'lik gövdesi 14 alır; 4 m/s'de direnç 94 alır. Eskiden parçanın boyutu ve sıcaklığı ne olursa olsun $`\max(6, 10{,}45 - v + 10\sqrt v)`$ idi (insan için bir rüzgâr soğuğu formülü); küçük sıcak parçalar rüzgârda az, büyükler durgun havada fazla soğuyordu.

Buradaki $`v`$ parçanın üstünden geçen gerçek hava hızıdır: gövdenin havaya göre hızı (rüzgâr dahil), üstündeki pervanenin itme akışı ve kendi dönen yüzeyi (dış rotorlu motorun çanı). Pervane akışı, disk teorisinden indüklenen hız $`v_i`$ ile, diskten $`d`$ uzaklıkta:

```math
v_\text{akış} = v_i\left(1 + \frac{d}{\sqrt{d^2 + r^2}}\right)
```

Bir fan da böyle çalışır: devreden beslenen bir motorun döndürdüğü pervane, akışındaki bir direnci ya da kartı rüzgârla aynı yoldan soğutur. 1S LiPo'daki 8520 motorun 55 mm pervanesi (24 000 dev/dk, 18 gf) yanındaki 10 Ω 2 W direncin (kendi 15 × 5 mm'lik gövdesi) üstüne 9,8 m/s hava gönderir; direnç bir dakikada durgun havadaki 73 K yerine 39 K ısınır, 9,8 m/s'lik bir rüzgârda da 39 K.

## Motor: ısının gerçek yolu

Bir motor tek düğüm değildir; ısı gerçekte geçtiği parçalardan geçer:

```mermaid
flowchart LR
    W["Sargı<br/>bakır kaybı I²R(T)"] -- "G = 0,12 W/K" --> K["Motor gövdesi<br/>fırça, yatak sürtünmesi"]
    K -- "G = 0,02 W/K" --> D["Dişli kutusu (TT)<br/>dişli sürtünmesi"]
    D -- "vidalar" --> S["Bağlı olduğu şase"]
    K --> H["Hava"]
    D --> H
```

Sargının sıcaklığı bakırın direncini değiştirir (°C başına +%0,393); ısınan motor aynı gerilimde daha az akım çeker ve daha az tork verir. Sarı TT motorun vidaları plastik dişli kutusuna girdiği için ısı şaseye çok az ulaşır; bu yüzden şase değil sargı ısınır.

Mıknatısların akısı da sıcaklıkla düşer: ferrit mıknatıs °C başına −%0,2, NdFeB −%0,12. Isınan motorun karşı-EMK ve tork sabiti küçülür; boşta daha hızlı döner, amper başına daha az tork verir. Gövdesi 25 °C'den 92 °C'ye ısınan ferritli bir motor boşta %13,6 daha hızlı döner (`MotorThermalTests`).

Dünyanın dışında (Devre sayfası, araç montajı) motorun kendi modeli çalışır ve aynı yapıdan kurulur (`MotorHeat`): ağırlığı, yüzeyi, sargısının payı ve varsa plastik dişli kutusu dünyadakiyle aynıdır. Sargı hafiftir, kilitlenince birkaç saniyede ısınır; gövde ağırdır, dakikalar ister. Havası durgundur ve motor bir yere bağlı değildir. Ölçülen (`MotorHeatTests`): 6 V'ta kilitlenen sarı TT motorun sargısı devrede 81 s'de, dünyada 82 s'de yanar. `rth` ve `cth` parametreleri iki yerde de geçerlidir. Dünyada bu işi yukarıdaki ısı ağı yapar; mıknatıslar orada gövde (kutu) düğümünün sıcaklığını izler.

Rulmanlar da ısınır. Bir eklemin rulman sürtünmesi (yük × μ × çap/2) ile hızının çarpımı ısıdır; yarısı eklemin bağladığı her iki parçaya gider (`WorldPhysics.BearingHeat`). Çelik bir disk 20 tur/s'de plastik burçta 2,28 W ısı üretir, bilyalı rulmanda bunun yüzde biri (`BearingHeatTests`). Hızlı dönen bir PLA menteşe pimi böylece çevresindeki plastiği ısıtır; plastik camsı geçişine yaklaşınca her ısınan parça gibi yumuşar.

Sürtünen ve çarpışan yüzeyler de ısınır. Bir temasın hareketten aldığı, değdiği yerde ısıdır: çözümden sonra kalan kaymadaki kinetik sürtünmesi (adım boyunca $`\mu N\,v_\text{kayma}`$; yapışık bir temas ısı üretmez) ve bir çarpmanın esnek olmayan payı, yani normal itmesinin yaklaşma ve sekme hızlarının ortalaması üzerindeki işi ($`\tfrac12 m(1-e^2)v_n^2`$). O sırada dönen bir parçaya gelen darbe iki yarıda sayılır: her itme kendi yarısının hızları ve yeri üzerinden, birbirine dayanan ve bağlı olan her şeyde aynı biçimde. Cisimlerin kaybettiği, temasların ısındığı kadardır. İki yüzey bunu, tek bir temas sıcaklığını gören iki cisim gibi, ısıl efüzyonlarına $`\sqrt{k\rho c}`$ göre paylaşır: ahşap zeminde kayan çelik blok %98'ini alır, betondaki PLA blok %24'ünü; zeminin payı zemine gider. Isı parçaya, temasın o anda değdiği yerden girer: dönerken zeminin tek noktasına sürten bir disk çevresi boyunca ısınır. 3 m/s'den duruncaya kadar kayan 1 kg'lık kutu 4,5 J'lük hareketinden 4,497 J ısı üretir, 30° çelik rampada kayan çelik blok kaybettiği 3,9709 J'ü 3,9709 J ısıya çevirir, betonda seken çelik bilye $`\tfrac12 mv^2(1-e^2)`$ = 98,8 mJ'e karşı 98,9 mJ; 5 m/s'den betonda kayan 0,2 kg'lık alüminyum blok ortalamada 12,75 mK ısınır (%92'lik payıyla 12,79 mK), sürtünen yüzü 18 mK. Yuvarlanan tekerleğin histerezisi lastiğini henüz ısıtmaz.

## Devre parçaları

Bir devre parçasının kendi sıcaklığı dünyanın ısı ağındadır: ortamı, gövdesinin düğümüdür (ya da üstünde durduğu kartın). Veri sayfasındaki $`R_{th}`$, parça ile o düğüm arasında bölünür. Gövdenin yüzeyi durgun havada taşınım ve ışınımla ne atıyorsa atar; $`1/R_{th}`$'ye eksik kalanı bacakları, kartı, bağlantısı taşır ve bunlar havadan bağımsızdır. Bir rüzgâr, pervane akışı ya da sıvı yalnız yüzeyi ek olarak soğutur. 2 W'lık bir direncin kendi 15 × 5 mm'lik gövdesi durgun havada $`1/R_{th}`$'nin üçte birini yüzeyinden atar (ışınımla 14 W/m²K), kalanını bacakları; 4 m/s rüzgârda yüzeyinin $`h`$'si 94 W/m²K olur ve sıcaklık artışı durgun havadakinin 0,45'ine iner.

Bir parça paketinin izin verdiği hızda ısınır, devre sayfasında da dünyada da. Gövdesi ağırlığı kadar ısı tutar (kütle × özgül ısı). Jonksiyon gövdeden önce ısınır; aradaki yol, veri sayfasındaki geçici ısıl empedans eğrisinden alınmış birkaç üstel ısınmanın toplamıdır. 1 W'ı 10 ms taşıyan bir 1N4007'nin jonksiyonu 1 K, 1 s taşıyanınki 20 K ısınır; BZX55'te aynı süreler 63 ve 130 K'dir. Dirençte, sargıda ve ısıtıcıda ısı gövdenin her yerinde doğar, bu yüzden tek sıcaklıkları vardır. Çeyrek watt'lık bir direnç bu ağırlıkla anma gerilimin 2,5 katını, standardın istediği gibi 5 s taşır; sürerse yanar.

Kendi kartı olan bir modül (sensör, ekran, sürücü, telsiz) kartının ağırlığı kadar ısı tutar (900 J/kgK) ve yüzeylerinden soğur: 0,14 W çeken bir çizgi sensörü odasından 8 K sıcaktır (`ModuleHeatTests`). Bir tasarım kartına telle bağlı parça (pil, motor, servo, Peltier modülü, ısıtıcı, fan, bobin) kartı değil kendi gövdesini ısıtır ve ısısını kartın çevresindeki havaya verir: tek başına dünyada duran aynı parça gibi. Karta lehimli parçaların ısısı karta gider (`HungPartsTests`). Şekli bilinmeyen bir parçanın gövdesi yer tutucu bir kutudur (30 × 20 × 12 mm, 10 g). Bu kutu parçanın kendisi değildir: yüzeyi durgun havada veri sayfasının $`1/R_{th}`$'sinden fazlasını atamaz (rüzgâr bunu orantılı artırır), ısı kapasitesi de parçanın veri sayfasındaki ısı kapasitesidir (parçaya bir kütle verilmişse onunkidir). Kendi paket gövdesindeki parça, kendisine bir malzeme seçilmedikçe paketinin tuttuğu ısıyı tutar (direncin epoksi altındaki seramiği 850 J/kgK, TO-220'nin bakır tablı kalıbı 650, kartuş ısıtıcının paslanmaz çeliği 500): 0,25 g'lık AXIAL-400 gövdesindeki ¼ W'lık direnç 180 s'de artışının %92'sine varır (R_th·C ≈ 72 s). Böylece eleman ile gövdesi aynı sıcaklığı okur: 9 V pildeki ¼ W'lık 470 Ω direnç (0,19 W, 340 K/W) 90,2 °C'ye ısınır, dünyadaki gövdesi de. Kutu eskiden yüzeyinden on iki kat fazla ısı atıyor ve elli kat fazla ısı tutuyordu: eleman 87 °C okurken gövdesi 27 °C'de kalıyordu.

Termoelektrik (Peltier) modülün ağda iki yüzü vardır: +Z yanı sıcak, −Z yanı soğuk yüzdür; her biri ısısının ve yüzeyinin yarısını tutar, ona bağlanan parça kendi yanındaki yüzü ısıtır ya da soğutur. Her ısıl adımda pompaladığı ısı girer: soğuk yüzden $`Q_c = S I T_c - \tfrac12 I^2 R - K\,\Delta T`$ çıkar, sıcak yüze $`Q_h = Q_c + V I`$ girer. $`I`$ ile $`I^2 R`$ devrenin o süredeki bütün adımlarından toplanır, bu yüzden PWM ile sürülen bir modül de akımının taşıdığı kadar pompalar; modül iki yüzün sıcaklığını okur, Seebeck gerilimi ve pompalaması onları izler. İki yüz de modülün alümina plakasıdır, yapıştırıcısı da ikisinde aynı iletir. 12 V'ta iki 43 g'lık alüminyum blok arasına epoksiyle yapıştırılmış TEC1-12706 alttaki bloğu 30 s'de 25'ten 17,6 °C'ye soğutur, üstteki bloğu 62,8 °C'ye ısıtır (dört sıcaklıklı ayrı bir modelden en çok 0,1 °C farkla); soğutucusuz sıcak yüzü öyle ısınır ki en büyük farkına (70 K) varır ve neredeyse hiç pompalamaz.

Sabit birleştirilmiş iki parça ısıyı gerçekten buluşan yüzlerinden geçirir: yapıştırılmış ya da lehimli yüzler ortak alanlarından, katmanın iletkenliği ve değen payıyla (epoksi %70'ine 2000 W/m²·K, lehim %30'una 200.000). Vidayla ya da kelepçeyle sıkılan yüzler, üst üste duran iki yüz gibi (aşağıda) değer, ağırlık yerine ön yükle basılarak: her vida yüzün kendi payını kendi kuvvetiyle sıkar, plastiğe vida ve kelepçe taşıyabildiğinin yarısıyla. Türü belirtilmemiş sabit bağ iki M3 vida sayılır. Tek vidayla (0,9 N·m) kuru bağlanan TO-220'nin 15,5 × 10 mm'lik bakır kulağı böylece alüminyum soğutucuya 0,95 °C/W ile değer; Motorola'nın AN1040 notu 1,2 ölçer (`ContactConductanceTests`). Yolun kalanı parçaların içidir. Sıcaklık alanı olan bir parçada ısı yüzden altındaki hücrelere girer; hücrenin ortasına da zamanla varır, ilk anda derinliği $`\sqrt{\pi\alpha t}`$'dir. 30 saniyedir sıcak plakada duran bir PLA ayak birkaç milimetre ısınmıştır, 15 mm'lik hücresinin ortasına kadar değil; yumuşama ve eklemin gücü de bu yüzün sıcaklığından okunur, arkasındaki hücreninkinden değil. Tek sıcaklıklı bir parçada bir yüzden giren ısı $`L/3kA`$ ile karşılaşır; karşı yüzden çıkan ısı buna $`L/6kA`$ ekler, böylece içinden geçen ısı bütün boyunu ($`L/kA`$) görür. Karşı yüz bunu $`L^2/\pi^2\alpha`$ kadar sonra duyar. Kopan eklem ısı da taşımaz. Ölçülen (`JointHeatTests`): 80 ve 20 °C'lik iki bloğun arasına uçlarından lehimli 10 × 10 × 100 mm'lik çubuk Fourier'nin verdiğini taşır (bakır 13,358 W'a karşı 13,364; alüminyum 6,196'ya 6,199; çelik 2,003'e 2,011). 45 °C'de tutulan bakır, çelik ve bakır küpten oluşan 20 mm'lik yığında son küp bir dakikada 38,90 °C'ye varır, ayrı yazılmış bir boyutlu çözüm de 38,90 der. Menteşeler, kızaklar ve yüzleri ayrı çizilmiş parçalar için küçük parçanın en büyük yüzü sayılır. Diğerinin deliğine oturtulmuş bir parça (`yuva`: delik ve sıkma vidası, 3D yazıcının nozul bloğunun kartuşunu ve termistörünü tuttuğu gibi) bütün yüzeyiyle değer, %80'i ince bir hava boşluğundan 2500 W/m²·K ile. 6 × 20 mm'lik bir kartuş böyle 0,87 W/K geçirir; bloğun yüzüne vidalıyken 0,007 W/K geçiriyordu. 40 × 40 × 20 mm'lik alüminyum bloğa oturtulmuş 40 W'lık bir kartuş bloğun yaklaşık 30 K üstünde çalışır, blok saniyede 0,4 K ısınır; vidalıyken kartuş 40 s içinde 430 °C'yi geçiyor, blok 1 K ısınıyordu.

Yalnız değen parçalar da ısı iletir, temasın taşıdığı yüke ve değdiği yere göre. İki düz yüz, düzgünlük paylarının (ISO 2768-2 K) tepelerinde buluşur: oradaki pürüzler lekenin kendi basıncında iletir (Mikic ve Yovanovich), ısı lekeden çevreye yayılır, yandaki düzgünlüğün yarısı kadar aralıkta kalanı hava taşır. Bilye Hertz'in dairesinde, yan yatan silindir Hertz'in şeridinde değer, çevresindeki havayla birlikte. Tek sıcaklıklı bir parçada ısının değme yerinden içeri yayılması da sayılır: $`B`$ yarıçaplı yüzdeki $`b`$ yarıçaplı lekeden $`(1 - b/B)^{1{,}5}/(4kb)`$. Yol temasla gelir ve gider, etkileşim grafiğinin bir kenarıdır, bir yüzün örttüğü alan havaya ısı vermez. Sıcaklık alanı olan parçalarda yüz, iki parçanın hücre sınırlarından kesilir ve her hücre üstüne düşen alan kadar pay alır. Zemindeki parça ısısını zemine de verir: oda sıcaklığında yarı sonsuz bir katı ($`4kb`$). Ölçülen (`TouchHeatTests`): çelik levhada 40 mm'lik, 0,3 kg çelik blok 0,41 W/K, aynı genişlikte ucunda duran disk 0,32 (onun π/4'ü), yan yatan aynı silindir 0,08, bilye 0,03. 20 W ile ısıtılan 50 mm'lik bakır blok, üstünde yattığı 10 mm'lik alüminyum levhaya dakikada 53 J geçiriyor, levhada biriken de o kadar. Aralarında eklem olan parçalar bağlantılarının yolunu kullanır.

## Pil

Pilin ısısı, kimyasının verdiğinden uçlarına ulaşmayandır: iç direncin I²·R'si, polarizasyonun V_p²/R_p'si ve [saklayamadığı yükün gücü](01-devre.md). Lityum iyon hücreler 130 °C'yi aşınca termal kaçağa girer: devrede açık devre olur, olay yazılır ve hücre, tuttuğu elektrik enerjisinin 1,45 katını verir. Dörtte biri iki saniyede kendi gövdesini ısıtır (dolu bir 18650'yi 450 °C'ye), kalanı gazla ve alevle odaya gider; bu sayılar 18650'lerin kalorimetre ölçümlerindendir. Yanındaki parçalar gövdesinden temasla, ışınımla ve havayla ısınır; komşu hücre 130 °C'yi geçerse o da alev alır. LiFePO4 195 °C'de bozulur ve alev almaz.

## Gövdenin kendi ısıtıcısı ya da termostatı

`heat.w` bir gövdenin ısısına o kadar watt koyar (bir plakaya boyanmış ısıtıcı, sıcak bir nokta). `heat.hold` (°C) ile termostattır: her ısı adımında gövdeyi o sıcaklıkta tutacak kadarını koyar ya da alır, geri Euler adımının içinde; `heat.w` verildiyse her iki yönde en çok |`heat.w`|, verilmediyse sınırsız. Dünyanın dışından gelir: enerji defteri onu odadan, soğuturken odaya yazar (`ısı kaynağı`). Ölçülen (`SourceTests`): 10 mm'lik çelik küpe 20 s 1 W 20,000 J yazıyor; 50 °C'de tutulunca yüzeyinin kaybettiği 0,153 W ile 50,000 °C'de duruyor; 25 °C odada 10 °C'de tutulunca 0,081 W çekiyor; yalnız 0,02 W ile gücünün hepsini veriyor ve 30 s'de 25,15 °C'ye çıkıyor. Isı defteri 10⁻⁴ J içinde kapanıyor.

## Parçanın içindeki sıcaklık alanı

Isı bir parçanın içinde zamanla yayılır. Plastik bir parçada ya da uzun ince bir metal parçada bu yayılma görünür bir sıcaklık farkı bırakır: ucundan tutulan bir çubuk o uçta sıcak, öbür ucunda soğuktur. Böyle bir parça tek sıcaklık değil, kendi katısının üstüne kurulan bir hücre ızgarasıdır. Her hücre içindeki malzeme kadar ısı kapasitesi ve yüzeyden kendi payını taşır. Komşu hücreler $`G = k\,A/\Delta x`$ ile iletir.

Hücre sayısı parçanın malzemesinden ve biçiminden gelir. Her eksende bir kanadın sönüm uzunluğu

```math
m = \sqrt{\frac{h\,P}{k\,A}}
```

ile ($`h = 25`$ W/m²K, $`P`$ ve $`A`$ o eksene dik kesitin çevresi ve alanı) eksen boyunca $`m\,L / 0{,}25`$ hücre kurulur. Böylece sonlu hacimler sürekli kanadı yaklaşık $`(m\,\Delta x)^2/12`$, yani binde beş içinde verir. Bir eksende en çok 24, toplamda en çok 128 hücre olur. Fazlası gerekirse hücresi en ince kalacak eksen hücre bırakır; uzun plastik bir çubuk hücrelerini boyunca tutar, enindekileri bırakır. 20 mm'lik çelik küp ya da kısa kalın alüminyum blok tek sıcaklıkta kalır: ısıyı kendi içinde hemen dağıtır. Devre parçaları, motorlar, piller ve esnek gövdeler bugün tek sıcaklıktadır.

Isı geldiği yerden girer:

- Bir eklem, bağlantı noktasındaki hücreden iletir.
- Bir yatak, döndüğü hücreyi ısıtır.
- Bir sıvı, parçacıklarının değdiği hücreleri ısıtır.
- Bir jet, çarptığı hücreyi ısıtır.
- Bir buhar bulutu, değdiği hücreye hem ısısını hem gizli ısısını bırakır.

Parçanın içinden yayılan ısı (kaptaki gazın ısısı gibi) hücrelere kapasitelerine göre dağılır. Her hücre odaya kendi kuru yüzeyinden, kendi sıcaklığındaki ışınımıyla ısı verir.

Malzeme her yerinde kendi sıcaklığına göre tepki verir. Durumu en sıcak hücresi belirler. Her bağlantı, bağlantı noktasındaki hücrenin sıcaklığına göre zayıflar ya da erir. Bir ucundan 120 °C'lik bloğa tutturulan PLA çubukta o uç camsı geçişi aşar ve bağlantı dayanımının %1'ine iner. Soğuk uçtaki bağlantı ise tam dayanımını korur. Yapıştırıcı ve vidalar da üstünde oturdukları hücrenin sıcaklığıyla zayıflar.

Bir parçanın sıcaklığı (API'nin `temperature_c`'si, grafikler, ısı kamerası) en sıcak hücresidir. Isı dengesinde sayılan ise ortalamasıdır, yani ısısının kapasitesine bölümü. Render alanı hücre hücre kaydeder. Oynatmada parçanın her noktasının sıcaklığı hücrelerin arasından okunur.

## Malzemenin tepkisi

| Durum | Ölçüt | Etkisi |
| --- | --- | --- |
| Yumuşama | camsı geçiş sıcaklığını aşınca (PLA 60 °C, ABS 105 °C) | Elastiklik modülü düşer, bağlantılar gevşer |
| Erime | erime sıcaklığına ulaşınca | Bağlantı bırakılır, olay yazılır |
| Isıl gerilme | $`\sigma = -E\,\alpha\,\Delta T`$ (FEM analizinde) | Gerilme haritasına eklenir |

**Sıcaklığa bağlı tablolar.** Yapı çeliğinin ve 6061-T6 alüminyumun özellikleri yayımlanmış eğrilerden gelir. Eğriler 20 °C'deki değerin katı olarak tutulur ve noktalar arasında doğrusaldır. Tablonun dışında son değer kullanılır ve bu bir geçerlilik uyarısıdır.

| Malzeme | Özellik | Kaynak |
| --- | --- | --- |
| Yapı çeliği | E, akma (k_E,θ ve k_y,θ), ısı iletkenliği, özgül ısı (735 °C Curie tepesi dahil), genleşme (750–860 °C faz dönüşümünde sıfır) | EN 1993-1-2 |
| Alüminyum 6061-T6 | Akma ve çekme dayanımı (o sıcaklıkta 10 000 saat sonra) | ASM Handbook, Cilt 2 |
| Alüminyum 6061-T6 | E (yaklaşık) | MMPDS |
| Alüminyum 6061-T6 | Özgül ısı | NIST-JANAF |

Tablosu olmayan malzemeler yumuşama formülünü kullanır: plastiklerde camsı geçişte E büyüklük mertebesiyle düşer, metallerde yavaşça. Esnek gövdeler, canlı menteşeler, bağlantıların kopma kuvvetleri ve gerilme analizi bu değerleri okur. FEM'de her eleman kendi ortalama sıcaklığındaki E, akma ve iletkenlikle çalışır. Isıl şekil değiştirme $`\int\alpha\,dT`$'dir. İletkenlik sıcaklıkla değişince ısı çözümü sıcaklık alanı yerine oturana kadar yinelenir. Dünyanın ısı hücreleri cp'yi adım boyunca sıcaklıklarında alır (tablonun altındaki alan ∫cp dT, köşeleri ve Curie tepesiyle tam çözülür; enerji defteri de aynısını sayar), iletkenliklerini iki hücrenin ortalama sıcaklığında.

Görmek için: **Görünüm → Isı kamerası (dünya)**. Fare bir parçanın üstündeyken o noktanın sıcaklığı ve parçanın düğümleri gösterilir.

**Isıl genleşme.** Bir parçanın çarpışma şekli oda sıcaklığındaki çizilmiş boyutudur, 1 + α·(T − T_oda) ile ölçeklenir (kutu, küre, silindir, dışbükey gövde; ağ ya da çok parçalı parça boyutunu korur). Düz yataklı bir menteşe (bronz ya da plastik burç, baskı deliğinde pim) çapın %0,25'i çalışma boşluklu bir delikteki mildir: mil deliğinden fazla büyüyünce geçme Lamé basıncıyla sıkar, göbeği çapının iki katı dolu mil için p = δ / (d·[(1/E_h)·((D² + d²)/(D² − d²) + ν_h) + (1/E_s)·(1 − ν_s)]), yatağın sürtünmesi de eklemi μ·p·π·d·L·d/2 ile tutar: sıcak mil soğuk burçta sıkışır. Büyürken başka parçalar arasında sıkışan rijit parça E·α·ΔT ısıl gerilmesini taşımaz; esnek parça taşır (bkz. Esnek gövdeler).

### FEM'de ısıl gerilme

Gerilme analizi parçanın her düğümünde bir sıcaklıkla çalışır. Sıcaklık dünyanın ısı alanından ya da parçanın kendi kararlı ısı iletim çözümünden gelir. İkincisinde aynı ağ ve aynı T10 elemanlarla $`\nabla\cdot(k\,\nabla T) = 0`$ çözülür; sınırda sabit sıcaklık, ısı akısı ve $`h\,(T - T_\infty)`$ taşınımı verilir.

Her Gauss noktasında elemanın kendi malzemesiyle serbest ısıl şekil değiştirme $`\varepsilon_{th} = \alpha\,(T - T_{ref})\,I`$ olur. Eşdeğer düğüm yükleri $`\int B^T D\,\varepsilon_{th}\,dV`$, gerilme $`D\,(\varepsilon - \varepsilon_{th})`$. Elemanların her biri ayrı malzemede olabilir: bimetal şerit, katmanlı kart. Gerilme katman katman raporlanır: bir eksen boyunca en küçük, en büyük ve hacim ortalaması gerilme, en büyük von Mises ve o katmanın malzemesine göre güvenlik katsayısı. Bir düğümün güvenlik katsayısı, ona değen en zayıf malzemenin akmasıyla bulunur.

İki ucu tutulmuş çubuk $`-E\,\alpha\,\Delta T`$ ile sıkışır. Bir yüzü sıcak serbest plaka gerilmesiz $`\kappa = \alpha\,\Delta T/h`$ eğrilir. Invar–pirinç şeridin eğriliği Timoshenko'nun formülünü %0,3 içinde verir; pirinç katman ortalamada sıkışır, Invar çekilir, ikisinin kuvvetleri dengelenir (bkz. [Doğrulama](../kullanim/12-dogrulama.md)).

## Geçerlilik aralığı

Modelin doğruluğu aşağıdaki aralıkta ölçülmüştür; her sayının testi [Doğrulama](../kullanim/12-dogrulama.md) bölümündedir.

| Konu | Model | Ölçülen | Model dışında kalan |
| --- | --- | --- | --- |
| Canlı ısı ağı | Parça bir ya da birkaç düğüm; malzemesi ve biçimi isteyen parça kendi katısı üstünde bir hücre ızgarası (en çok 128 hücre); 50 ms adım, geri Euler (koşulsuz kararlı) | Dişli motorda sargının ısısı, sıcaklık artışı ile havaya geçenin toplamına 10⁻⁶ J içinde eşit; bloğa tutturulan alüminyum çubuğun her hücresi kanat profiline 0,002 içinde | Devre parçasının, motorun, pilin ve esnek gövdenin içindeki sıcaklık dağılımı (sıcak nokta: ısıl analiz); bir hücreden küçük ayrıntılar; 50 ms'den kısa ısıl olaylar (yanan direnç gibi hızlı olayları elemanın kendi ısıl modeli izler) |
| Devre parçasının paketi | Ağırlığından gövde sığası, veri sayfası eğrisinden iç yol (DO-41, DO-35, DO-201, TO-92, SOT-23, TO-220) | Jonksiyonun ısınması sayfanın eğrisinden: DO-41, TO-92 ve TO-220 FET'te en çok %5, DO-35'te %7, TIP31'de %13 | SOT-23'ün 10 ms'den kısa darbeleri (%21), LED'in geçici eğrisi, sıcaklıkla değişen ısıl direnç |
| Isıl analiz | Parçanın içinde sonlu hacim ağı | 1B geçici iletim Fourier serisinden en çok 0,0174 K (80 K'lik adımda); ısıtılan plakanın denge sıcaklığı enerji dengesinden %0,005 | Ağ hücresinden küçük ayrıntılar |
| Taşınım | Parçanın orta boyutu üzerinden Churchill ve Chu (doğal) ile Churchill ve Bernstein (zorlanmış), gerçek hava hızıyla | — | Yüzeyin yönüne ve şekline bağlı taşınım (dikey plaka, iç kanal), sınır tabakanın ayrıntısı |
| Işınım | Gri cisim, doğrusallaştırılmış: odaya, yüzeyinin öteki parçaların bıraktığı kısmıyla; parçalar arasında ışınla bulunan görüş faktörleriyle, gölgeli | Yüz yüze ince plakalar 10 mm aralıkta tam görüş faktörünün gri değişiminin +%4, 100 mm'de %0,3 içinde | Üç ya da daha çok yüzey arasındaki yansımalar, sıvının parçalara ışınımı, güneş ışınımı |
| Malzeme | Camsı geçiş ve erime eşikleri, ısıl gerilme (FEM) | — | Sürünme (creep), ısıl yorulma, yanma kimyası |
