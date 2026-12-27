# Devre çözücü

Bir dünyadaki bütün kartlar, parçalar ve kablolar tek bir analog devre olarak çözülür. Kablolar gerçek bakır dirençleriyle devrededir. Takılı her uç kendi temasını ekler: atlama kablosunun Dupont yuvası 25 mΩ (AWG 22 ve incesi), daha kalın tel için boyutlanmış fiş kesitinin karesiyle azalan bir değer (AWG 16 1,6 mΩ, AWG 12 0,3 mΩ). Kablo kendi bakırı ve yalıtımıyla ısınır, 160 °C'de yanar: 3S LiPo 20 cm AWG 30 ile kısa devre edilince kablo 30 ms içinde yanar; AWG 12 ile 2,3 s boyunca 200–300 A akar, hücreler saniyede 20 K kadar ısınır, sonra kablo yanar. İki kart arasında GND kablosu yoksa ortak toprakları da yoktur.

## Modifiye düğüm analizi (MNA)

Her düğümün gerilimi ve gerilim kaynaklarının (pil, regülatör çıkışı, endüktans) akımı bilinmeyendir. Kirchhoff akım yasası her düğüm için bir denklem, her kaynak için bir kısıt denklemi verir:

```math
\begin{bmatrix} G & B \\ C & D \end{bmatrix}
\begin{bmatrix} \mathbf{v} \\ \mathbf{i} \end{bmatrix}
=
\begin{bmatrix} \mathbf{i}_s \\ \mathbf{e} \end{bmatrix}
```

$`G`$ iletkenlik matrisi, $`B, C`$ kaynakların bağlandığı düğümler, $`\mathbf{i}_s`$ akım kaynakları, $`\mathbf{e}`$ kaynak gerilimleridir. Her eleman bu matrise kendi katkısını "damgalar" (stamp): bir direnç $`R`$ iki düğümü arasına $`1/R`$ ekler.

Matris seyrektir (bir düğüm yalnız komşularına dokunur) ve seyrek LU ile çözülür: pivot sırası bir kez Markowitz kuralı ve eşikli pivotlamayla (sütunun en büyük girdisinin en az onda biri, en az yeni girdi doğuran önce) seçilir ve bir pivot fazla küçülene dek her Newton yinelemesinde ve zaman adımında yeniden kullanılır. Hem seçim hem matrisin dizini yalnız var olan girdilerle çalışır; binlerce düğümlü bir devre bir anda başlar.

## Doğrusal olmayan elemanlar: Newton-Raphson

Diyot, transistör, MOSFET, motor sürücü gibi elemanların akımı gerilime doğrusal bağlı değildir. Her adımda sistem $`\mathbf{F}(\mathbf{x}) = 0`$ Newton-Raphson ile çözülür:

```math
J(\mathbf{x}_k)\,\Delta\mathbf{x} = -\mathbf{F}(\mathbf{x}_k), \qquad \mathbf{x}_{k+1} = \mathbf{x}_k + \Delta\mathbf{x}
```

Her eleman, o anki çalışma noktasındaki eğimini (Jacobian katkısı) ve eşdeğer akımını damgalar. Örneğin diyot (Shockley):

```math
I = I_s\left(e^{V/(n V_T)} - 1\right), \qquad V_T = \frac{kT}{q} \approx 25{,}9\ \text{mV}\ (27\,^\circ\text{C})
```

Üstel terim taşmasın diye gerilim adımı sınırlanır (SPICE'taki gibi "pnjlim"). İki tahmin arasında gidip gelen bir yineleme, oturana dek adım adım kısaltılır. Çalışma noktası ilk denemede bulunamazsa devre ona derece derece götürülür: önce her düğüm, sonra kaldırılan bir iletkenlikle tutulur; ardından kaynaklar sıfırdan, boyunu kendi ayarlayan adımlarla yükseltilir. Direnç, diyot ve transistörlerden kurulan bin rastgele devrenin her biri çalışma noktasını bulur; sonuç parçaların yazılış sırasına bağlı değildir (`RandomLabCircuitTests`).

## Zamanda ilerleme

Kondansatör ve endüktans, her adımda eşdeğer bir iletkenlik ve akım kaynağıyla (companion model) yer değiştirir. Trapez kuralı:

```math
i_{n+1} = \frac{2C}{h}\left(v_{n+1} - v_n\right) - i_n
```

Ani değişimlerden sonra (anahtar, PWM kenarı, eleman arızası) salınım yapmasın diye 0,1 µs'lik iki adım geri Euler ile atılır: $`i_{n+1} = \tfrac{C}{h}(v_{n+1} - v_n)`$. Üçüncü adımın boyunu bu ikisinin eğriliği belirler (en çok, devrenin önceki adımının altıda biri) ve oradan sonra her adım toleransa tutulur: kenarın ardından gelen çözülür, ardından bir şey gelmeyen kenar (bir girişin birkaç pikofaradına giden lojik seviye) birkaç adıma geçilir. Zaman sabiti bir mikrosaniye ve üstü olan tek kutbun arkasında darbe dizisinin çözülen her noktası kapalı formdan en çok %0,45 sapar, hiçbiri gittiği seviyeyi %0,2'den fazla aşmaz. Kural yine de bir düğümü cevabının çevresinde zikzak çizer bırakırsa (bir MOSFET'in birkaç miliohm'unun arkasındaki savak gibi) bir geri Euler adımı daha bunu bitirir. Hızlı bir şey sönerken bir bobinin akımı da yükseliyorsa üçüncü adım yalnız sönene yetecek kadar sürer, tempoyu ondan sonra trapez kuralı alır: geri Euler akımı adımın sonundaki değeriyle taşır, 200 µs'lik tek adımda darbeyle sürülen bir valf beslemesinden %5 fazla çekiyordu. Geri Euler adımlarında sönen enerji (½·C·ΔV², ½·L·ΔI²) kaybolmaz: akımı o adımda taşıyan parçanın ısısıdır. 24 V'taki 100 nF'ı saniyede 5000 kez boşaltan bir MOSFET bundan 0,144 W ısınır.

Adım boyu yerel kesme hatasına göre ayarlanır. Trapez kuralında hata, gerilimin üçüncü türevinden kestirilir:

```math
\text{LTE} \approx \frac{h^3}{12}\,\dddot{v}, \qquad h_{\text{yeni}} = h\left(\frac{\varepsilon}{\text{LTE}}\right)^{1/3}
```

Her bilinmeyen kendi hatasına göre tutulur. Cihazların adım boyunca integre ettiği büyüklükler (kondansatörün gerilimi, sargının akımı, motorun akımı ve hızı) toleransa tutulur. Hiçbir cihazın integre etmediği düğüm her adımda bunlardan ve kaynaklardan yeniden çözülür, kendi hatası olmaz: yine izlenir, çünkü dalga biçimi orada görülür ve adımdan sonra toplanan bir iç durum (erimeye doğru ısınan sigorta teli) yalnız orada kendini gösterir; ama mutlak payı daha geniştir (0,1 mV yerine 5 mV). Sürücünün diyotunun yükün akımını devraldığı köşe, toprağa yakın bir düğümde milivoltun onda biri için adım reddettirmez. Hangi bilinmeyenlerin integre edildiği cihazlardan öğrenilir (adımın modelini kurarken adım boyunu kullanan cihaz, damgaladığı bilinmeyenlerde integre ediyordur; sargı ve motor kendi bilinmeyenlerinde tutar); `sim.accuracy` kaç tane olduğunu (`error_states` / `unknowns`) ve adımı hangi bilinmeyenlerin tuttuğunu (`held_by`) verir. 1 kHz'de transistörünün bıraktığı bobinin akımı kenardan 276,3 µs sonra sıfıra iner; toleransın ellide biriyle koşan başvuruda 278,0 µs. Yalnız 10 Ω'unun arkasındaki düğümden izlenirken 295–309 µs'de iniyordu. Bölücüden geçen 50 mV'luk sinüs 20 ms'de 523 yerine 204 adım alır; bölücünün düğümü her adımda son basamağına kadar doğrudur.

| Durum | Yöntem | Adım |
| --- | --- | --- |
| Sakin devre | Trapez | 1 ms'ye kadar; dinlenirken en çok 10 ms, onu uyandıran adım kısa adımlarla yeniden atılır |
| Hızlı değişim, PWM kenarı | Trapez, küçülen adım | µs mertebesi |
| Anahtar / arıza sonrası | Geri Euler (iki adım, hızlı bir şey hâlâ sönüyorsa üçüncüsü de) | 0,1 µs, sonra bu ikisinin izin verdiği kadar |

### Bağımsız parçalar

Bir dünyada devrenin yalnız referansı paylaşan kısımları (her biri kendi pili ve kartıyla iki robot) matriste hiç buluşmaz. Böyle her parça kendi matrisi, adım boyu, hata geçmişi ve yeniden başlamasıyla çözülür; birindeki bir kenar ötekinin adımını kısaltmaz. Bütün parçalar, kartların ve mekaniğin çalıştığı her dilimin sonunda buluşur. Bir parça, bir cihazın birbirine bağladığı her şeydir: yazdığı ve okuduğu düğümler, kendi kol akımları ve onu oluşturan cihazlar (rölenin bobini ve kontakları tek parça). Sonradan başka bir parçaya uzanan cihaz (beslemesini sürmeye başlayan pin, başka bir ağa kapanan anahtar) iki parçayı, yeniden ayrı çözülmeden önce birleştirir. Parçalar birden çok çekirdekte yan yana çözülebilir; sonuç iki durumda da aynıdır.

## Eleman modelleri (seçme)

### DC motor

Elektrik ve mekanik denklemler birlikte çözülür:

```math
V = R(T)\,I + L\frac{dI}{dt} + K_e\,\omega, \qquad
J\frac{d\omega}{dt} = K_t I - b\,\omega - T_c\,\mathrm{sgn}(\omega) - \lambda\,\frac{T_\text{yük}}{N}
```

Sargı direnci bakırın sıcaklık katsayısıyla ısınır: $`R(T) = R_{25}\,[1 + 0{,}00393\,(T - 25)]`$. Sargı sıcaklığı [ısı ağından](03-isi.md) gelir; yük torku $`T_\text{yük}`$ milin bağlı olduğu [katı cisimden](02-mekanik.md) gelir. Fırçaların ve yatakların kuru sürtünmesi $`T_c`$ harekete karşıdır; dururken rotoru yerinde tutan neyse odur, en çok $`T_c`$: yokuşa park edilen araba olduğu yerde kalır.

Dişli kutusu, hangi taraf sürerse sürsün içinden geçenden payını alır: motor yükü sürerken $`\lambda = 1/\eta`$, yük motoru sürerken (inen bir ağırlık, kendi hızıyla giden bir araba) $`\lambda = \eta`$. Aradaki fark dişli kutusunda ısıya döner. Dünyada bu pay motor milindeki sürtünmedir: rotorun verdiği ile yükün aldığından büyük olanın $`1-\eta`$ katı. Hangi yöne etki edeceğini gövdelerin çözümü bulur. Rotorun kuru sürtünmesi $`T_c`$ de oradadır. Motorun bir engele dayadığı kol $`\eta (K_t I - T_c) N`$ ile bastırır; kaldırdığı ağırlık $`(K_t I + T_c) N/\eta`$ değerine ulaşana kadar yukarıda kalır; akımsız motor $`T_c N/\eta`$ kadar yükü hiç kaymadan tutar (sarı 1:48 motorda 27 mN·m). Araçta bir taraftan ötekine geçiş rotorun beşte bir radyan dönmesiyle olur; dururken dişliler ikisinin arasındaki herhangi bir payla tutar. $`\eta`$'yı parçanın **Dişli verimi** değeri verir. 0 iken orana göre alışılmış değer kullanılır: her 4:1 için bir kademe, plastik dişlide % 90, metal dişlide % 92 (sarı 1:48 motorda % 73). Dişlisiz motor kayıpsızdır.

### Motor sürücüleri

Motor sürücüleri ve uçuş kartının MOSFET'leri ortalama modelle çözülür. On binlerce hertzlik anahtarlamayı adım adım izlemek her adımı küçültür ama motorun gördüğünü değiştirmez. Bir yarım köprünün çıkışı, PWM'in yüksek olduğu payda besleme, düşük olduğu payda topraktır; anahtarın direnci arkasında bu ikisinin ortalaması verilir. Girişten çekilen akım çıkışın payı kadardır, güç korunur.

Step motorun rotoru aynı Newton yinelemesinde çözülür: torku, sargılarının ters EMK'sı ve yatağının sürtünmesi, adımın başında dondurulmuş açıyla değil, adımın bittiği açı ve hızla alınır. 1 A'de tutulan bir NEMA 17, 5,4·10⁻⁶ kg·m²'lik rotorunda $`N K I`$ = 8,3 N·m/rad'lık bir yaydır: 197 Hz dolayında salınır ve 1 ms'lik bir adım bu salınıma enerji katmamalıdır. Adım ne olursa olsun 0,1 s içinde durur. Kuru sürtünmesi, adımın sonunda rotoru durduran kadardır, en çok $`T_c`$: akım varken hedefinin bu kadar yakınında durur (1 A'de tam adımın 0,04'ü), akım yokken mıknatıslarla yataklar $`T_\text{takılma} + T_c`$'ye kadar yükü kıpırdamadan tutar. Dünyada iki sürtünme de milin eklemindedir: kuru olan ve hızla artan. Bu hızda tam adım onu salınımıyla aynı anda iter; çıplak bir NEMA 17 gibi saniyede yaklaşık 150–210 tam adım arasında adım kaçırır, aynı hızda 1/16 adım izler. Çalışma noktasında step sürücüsü her fazı, oturmuş bir kıyıcı gibi hedef akımında tutar. Laboratuvar güç kaynağının çıkış kondansatörü vardır (470 µF): kaynak akım çekemez; sürücünün sönümü ya da frenleyen bir motor ona kısa süre akım geri gönderir.

Step sürücüsünün akım ayarı da ortalamasıyla çözülür: bir faz ya hedefine varana dek tam açıktır ya da hedefinde tutulur, bırakılan bir sargının akımı da ya diyotlardan akar ya da bitmiştir. Hangisi olduğuna adımın çözümü içinde karar verilir. Böylece 1 A'e ayarlı bir sürücü, akımı tutan bir sargı yokken de (direnç, küçük bobin) 1 A verir. Motor beslemesi çipin alt sınırının (A4988'de 8 V, DRV8825'te 8,2 V, TMC2209'da 4,75 V) altına düşünce çıkışlar kapanır; gerilim geri geldikten 1 ms sonra açılır. A4988'de bu süre yük pompasının dolması, DRV8825'te iç devrelerin oturması için veri sayfasında verilendir; TMC2209 için bir değer bulunamadı, aynısı alındı. Çipin mantığını besleyen gerilim (A4988'de VDD, ötekilerde motor beslemesi) düşerse adım sayacı başlangıç konumuna döner. Gerçek bir A4988, uçları kısa devreyken her 1 µs'lik körleme süresinden sonra 30 µs kapanır ve akımı darbeler hâlindedir; ortalama model bu darbeleri göstermez, ayarlanan akımı verir.

Bir çıkıştaki yükte anahtarın taşıyacağı akım ortalamadan hesaplanır: çıkış çiftinden dışarı giden akım oradaki R direncinden geçer, açılan anahtar V/(R + R_on/2) taşır. Bu değer 3 µs boyunca çipin sınırının üstünde kalırsa çip köprülerini kapatır ve kapalı tutar. A4988 bunu toprağa kısa devrede 2,1 A'de yapar ve SLP alçalana ya da VDD kesilene kadar açmaz. DRV8825 toprağa, beslemeye ve sargının iki ucu arasındaki kısa devrede 3 A'de yapar ve RST alçalana ya da motor beslemesi kesilene kadar açmaz. Arıza tespiti çıkışın adını söyler. TMC2209 için bir değer bulunamadı: kısa devresi söylenir, köprüleri çalışmayı sürdürür. Farklı fazların birbirine değen iki çıkışı modelde çipi kilitlemez. Kapalı sürücünün çıkışlarında yalnız anahtarların gövde diyotları kalır: toprakla motor beslemesi arasındaki gerilimlerde akım geçmez, bunun dışındakiler 0,7 V'luk diyotlardan geçer.

- **H-köprü (DRV8833):** veri sayfasının tablosu uygulanır. Bir giriş yüksekken sürer: çıkışı yüksek, öteki düşük. İkisi düşükken boşta kalır, iki çıkış da açıktır ve motor serbest döner. İkisi yüksekken fren yapar, iki çıkış da düşüktür.
- **Yön, hız ve uyku girişleri ayrı olan köprüler (L298N, TB6612FNG kartları):** L298N'de her çıkış kendi girişini izler; iki giriş aynıysa motor frenlenir, ENA düşükken iki çıkış da açıktır. ENA'daki PWM bu yüzden hızlı, girişteki PWM yavaş sönümdür. TB6612FNG'de PWMA düşükken köprü fren yapar, iki yön girişi de düşükken ya da STBY düşükken boşta kalır. STBY çipin içinde toprağa çekilidir: bağlanmazsa sürücü uyur. Mantık beslemesi yoksa ikisinin de çıkışları açıktır.
- **PWM:** bir girişte PWM, öteki düşükken hızlı sönümdür; darbelerin arasında köprü açıktır. Öteki yüksekken yavaş sönümdür; arada fren yapar. Hızlı sönümde motorun akımı her aranın içinde sıfıra iner. Bu, küçük bir motorda analogWrite'ın yüzlerce hertzinde böyledir. Ortalamada akım yalnız köprünün iletim payında akar; köprünün direnci gibi sargınınki de o paya bölünür. Bu yüzden yarım çevrimde yükü hafif motor yavaş sönümde tam hızının yarısında, hızlı sönümde daha hızlı döner. On binlerce hertzde akım aralarda diyotlardan akmayı sürdürür; orada hızlı sönüm modelin söylediğinden yavaştır.
- **Bipolar köprü (L298N):** anahtarları akımdan bağımsız bir doyma gerilimi düşürür, üstüne bir direnç gelir: 1,4 V + 1,15 Ω. Bu, veri sayfasının tipik 1 A'de 2,55 V'u ve 2 A'de 3,7 V'udur. MOSFET köprülerinde (TB6612 0,5 Ω, DRV8833 0,36 Ω) yalnız direnç vardır.
- **Girişler:** çip, veri sayfasının "yüksek" saydığı gerilimden (V(IH)) sonra girişi yüksek okur: DRV8833 2 V, L298N 2,3 V, TB6612 mantık beslemesinin 0,7'si. 3,3 V'luk bir kartın PWM'i bu yüzden motora 5 V'luk kartınkiyle aynı payı verir.
- **Sürücünün kendi koruması:** DRV8833'te bir çıkışın akımı 3,3 A'e ulaşınca anahtar akımı orada sınırlar; 4 µs sürerse o H-köprüsünün bütün anahtarları kapanır, yükün akımı gövde diyotlarından beslemeye dönerek söner ve köprü 1,35 ms sonra yeniden dener. Öteki köprü çalışmayı sürdürür. Kilitlenen bir motor bu yüzden yanmaz, saniyede yüzlerce kez denenen köprüyle kesik kesik itilir. Jonksiyon DRV8833'te 160 °C'ye, TB6612'de 175 °C'ye, L298N'de 150 °C'ye varınca bütün çıkışlar kapanır; DRV8833 45 K, ötekiler 20 K soğuyunca açılır. L298'in kapanma sıcaklığını ve geri dönüş farkını veri sayfası vermez; bu iki değer varsayımdır. DRV8833'ün dört çıkışı tek yongadır: hepsinin kaybı aynı jonksiyonu ısıtır ve anahtarların direnci ısındıkça kelvin başına %0,19 artar (veri sayfasının 4. şekli). Taşıyıcı kartın havaya ısıl direnci (88 K/W) ile ısı sığası (0,42 J/K), bir kart üreticisinin oda sıcaklığındaki denemesine oturtulmuştur: iki motorun her birinde 1,5 A'i yaklaşık bir dakika, 1,2–1,3 A'i sürekli taşır. TB6612 ile L298N akımlarına bakmaz. Yalın MOSFET köprüsünde bu korumaların hiçbiri yoktur: ısınınca yanar.

### Pil

```math
V = n\,\text{OCV}(\text{SoC}) - V_p - I\,R(\text{SoC}), \qquad
\frac{dV_p}{dt} = \frac{I R_p - V_p}{\tau}, \qquad
\frac{d\,\text{SoC}}{dt} = -\frac{I}{3600\,Q}
```

| Kimya | OCV (0 / 20 / 50 / 100 % doluluk) | Hücre direnci | Polarizasyon (hücre başına $`R_p`$, $`\tau`$) |
| --- | --- | --- | --- |
| Alkalin | 0,90 / 1,20 / 1,30 / 1,60 V | 0,15 Ω | 0,25 Ω, 15 s |
| NiMH | 1,00 / 1,20 / 1,25 / 1,40 V | 0,03 Ω | 0,02 Ω, 30 s |
| Li-ion | 3,00 / 3,70 / 3,82 / 4,20 V | 0,05 Ω | 0,02 Ω, 30 s |
| LiFePO4 | 2,50 / 3,25 / 3,30 / 3,45 V | 0,03 Ω | 0,015 Ω, 30 s |

Direnç boşalmanın sonuna doğru artar: $`R = R_0\,[1 + 3(1-\text{SoC})^4]`$. Son %0,2'lik dilimde gerilim dizden sıfıra doğrusal iner (bir anda düşmez).

Hücrenin kimyası soğukta yavaşlar. Direnci ve polarizasyon direnci Arrhenius'a uyar; beşte biri (kontaklar ve akım toplayıcılar) değişmez:

```math
R(T) = R_{25}\left[0.2 + 0.8\,e^{\frac{E_a}{R_g}\left(\frac{1}{T} - \frac{1}{298.15\,\text{K}}\right)}\right]
```

$`E_a`$ lityum iyon, NiMH ve düğme pillerde 25 kJ/mol, LiFePO4 ve alkalin pillerde 30 kJ/mol, çinko–karbonda 32 kJ/mol, kurşun–asitte 22 kJ/mol'dür. Bir 18650'nin 50 mΩ'u böylece 0 °C'de 111 mΩ, −10 °C'de 163 mΩ, 45 °C'de 31 mΩ olur. Hücrenin verebildiği yük de soğukta azalır: lityum iyon hücre 0 °C'de yükünün %92'sini, −10 °C'de %82'sini, −20 °C'de %70'ini verir; alkalin pil %70, %45 ve %20'sini. Soğuğun tuttuğu pay yükün sonudur; soğuk hücre daha boş görünür ve daha erken keser (bunu bir olay söyler), kalanını ısındıkça geri verir. Sıcaklık hücrenin kendisinindir: I²R'si, ağırlığının tuttuğu ısıyla (1 J/g·K) onu ısıtır, bir dünyada ısı ağı taşır. −10 °C'lik odada 7 A çeken 3 Ah'lik hücre beş dakikada 20 °C'ye ısınır, direnci 163'ten 57 mΩ'a iner. Her devre parçası koşuya odanın sıcaklığında başlar.

Pil, saklayabildiğinden çok yük almaz: şarj edilebilen dolunca, alkalin, çinko–karbon ve düğme pil ise hiçbir zaman yük almaz. Yine de basılan akımın bütün gücü pilin içinde ısıya döner. Bir adımda

```math
Q_\text{ısı} = E_\text{kimya} - \int V I\,dt - \Delta\left(\tfrac12 \frac{\tau}{R_p} V_p^2\right)
```

ısınır; $`E_\text{kimya}`$ dolulukla değişen enerjidir, son terim polarizasyonun tuttuğudur ve yük kalkınca ısıya döner. Arıza tespiti şarj edilemeyen bir pilin şarj edildiğini (`BATTERY_CHARGED`), dolu bir pile akım basılmaya devam edildiğini (`BATTERY_OVERCHARGED`) ve şarj akımının sınırı aştığını söyler (lityum ve NiMH'de 1C, kurşun–asitte 0,4C).

### Bilgisayarın USB portu

Kartı besleyen port, 5 V'un önünde bir güç anahtarıdır (TPS2041B'nin veri sayfası). 1 A'e kadar yalnız kablonun ve konnektörün direnci görünür, üstünde anahtar akımı 1 A'de tutar. 8 ms kesintisiz sınırda kalan port kapanır; bilgisayar onu 100 ms sonra yeniden açar (Linux'un hub sürücüsündeki süre). Porta geri akan akım tutulmaz. Anahtarın ısısı bilgisayarda kalır, karta yazılmaz. Arıza tespiti kapanan portu (`USB_PORT_OFF`), kendi sigortası olmayan kartlarda 0,5 A'i aşan sürekli akımı da söyler. Uno ve Nano'yu kendi 0,5 A'lik sigortaları korur. USB 3 portları ve şarj aletleri daha çok verir; onlar için kart 5V pininden bir kaynakla beslenir.

### 24 V çıkışlar

PLC'nin, uzak G/Ç modülünün, silindir ve ünite sensörlerinin 24 V çıkışları yalnız akım verir (PNP). Açıkken 1 Ω ile beslemeye bağlıdır, kapalıyken boştadır; bu yüzden birkaç çıkış bir girişe bağlanabilir. Kısa devrede akım 1,1 A'de tutulur, çıkış 180 °C'de kapanır ve 160 °C'ye soğudukça yeniden dener (ST'nin VNI8200XP'si; ısı yolu sayfasının eğrisidir). Kapanan çıkış bir bobinin akımını beslemenin 50 V altında söndürür: 24 V beslemede çıkış −26 V'a iner. Olay `output_off`, arıza tespiti `OUTPUT_OFF`'tur; 0,5 A'i aşan sürekli akım da söylenir. `io_v=5` olan çıkışlar iki yönlü sürer, bir mikrodenetleyicinin girişine göredir. Uzak G/Ç modülünün 0–10 V analog çıkışları 24 mA'den fazlasını vermez.

### USB-C şarjlı lityum pil

Pilin içindeki devre gerçek elemanlardan kurulur:

```mermaid
flowchart LR
    USB["USB-C 5 V"] --> CHG["CC/CV şarj çeviricisi"]
    CHG --> CELL["Hücre(ler)"]
    CELL --> REG["Sabit çıkış<br/>(yalnız 1,5 V AA)"]
    REG --> OUT["Pil +"]
    CELL --> FET["Deşarj ve şarj FET'leri<br/>+ gövde diyotları"]
    FET --> NEG["Pil −"]
    BMS["Koruma çipi (DW01)"] -. "keser / bağlar" .-> FET
```

| Koruma | Eşik | Kestiği | Geri bağlama |
| --- | --- | --- | --- |
| Aşırı deşarj | hücre 40 ms boyunca < 2,4 V | deşarj FET'i (şarj cihazının akımı gövde diyodundan geçmeye devam eder) | yalnız şarj cihazı takılınca |
| Aşırı şarj | hücre 80 ms boyunca > 4,28 V | şarj FET'i (yükün akımı gövde diyodundan geçmeye devam eder) | hücre < 4,1 V, ya da hücre 4,28 V'un altındayken yük akım çekince |
| Aşırı akım | 10 ms boyunca > 3 A (tek hücre) / > 6 A (2S paket) | deşarj FET'i | 1 s sonra yeniden dener |

Gecikmeler yonganın kendi gecikmeleridir (DW01A, tipik): bir anahtarlama kenarındaki mikrosaniyelik sıçrama ne dolu ne boş hücredir, hiçbir şeyi kesmez.

Şarj, akımı $`I_\text{şarj}`$ ile sınırlı bir 4,2 V/hücre çeviricisidir: hücre 4,2 V'a ulaşana kadar sabit akım, sonra sabit gerilimde azalan akım. Boş hücreye önce bu akımın onda biri verilir (hücre başına 2,9 V'a, yükselticide 3 V'a kadar). Akım, ayarının onda birine (yükselticide 30 saniye boyunca beşte birine) inince şarj biter; dolu hücre 4,05 V'un (yükselticide 4,0 V) altına inince yeniden başlar.

Çeviricinin USB'den çektiği güç, hücrelere verdiği ile kaybının toplamıdır:

- **Tek hücreli paket (TP4056):** doğrusaldır. USB'den hücreye giden akımın aynısı çekilir, aradaki gerilim ısıdır. AA'ların her biri kendi başına şarj edilir; dördü birlikte dört katını çeker.
- **Çok hücreli paket (IP2326):** 5 V'u yükseltir. Kaybı girişindeki 0,14 Ω ile kendi çektiği 20 mA'dir. 8 V · 1 A için USB'den 1,7 A çeker, verimi %94'tür; 8 V · 1,5 A'de %92. Girişi 4,65 V'un altına inerse akımını kısar, 4,55 V'ta durur.
- **1,5 V AA'nın düşürücüsü:** kaybı I² · 0,35 Ω'dur. 1 A çekilen pil, 0,3 A çekilenden sekizde bir daha az yük verir (XTAR AA'nın ölçülmüş 1863 ve 2120 mAh'i). Hücresi 0,7 Ah'tir: üzerinde yazan 2600 mWh.

Pillerin USB-C girişi bir bilgisayar portu değil, 5 V'luk bir şarj aletidir.

### Parçaların kendi sıcaklığı

Her parça kendi sıcaklığında çalışır: gövdesininki dünyanın ısı ağında, bağlantısınınki ya da sargısınınki onun üstünde. Direnç sıcaklık katsayısını, diyotun bağlantısı doyma akımının yasasını, pil soğuğunu (yukarıda), motor sargısının bakırını ve mıknatıslarını izler.

- **LED:** ışığı e^(−(Tj − 25 °C)/T0) ile düşer: T0 kırmızı AlInGaP için 107 K, kehribar, turuncu ve sarı için 62 K, yeşil InGaN için 650 K; mavi ve beyazda düz. İleri gerilimi −1,8 mV/K (AlInGaP) ya da −2,0 mV/K (InGaN) kayar. İkisi de Broadcom Moonstone eğrilerine uydurulmuştur (AV02-0129EN).
- **Seramik kondansatör:** değeri sınıfının tipik eğrisiyle (C0G düz; X7R ve X5R ±%15 içinde; Y5V +%22/−%82; Z5U).
- **Alüminyum elektrolitik:** −40 °C'de değeri %18 azalır, ESR'si 7,5 katına çıkar.
- **Mikrodenetleyici saati:** Uno'nun seramik rezonatörü −36 ppm/K (−20…80 °C'de ±%0,2); Nano'nun AT kesim kristali Bechmann kübiği, ±10 ppm içinde; diyapazon kristali −0,034 ppm/K². millis() ve zamanlayıcılar onunla, kartın sıcaklığında yürür.
- **Sıvı kristal ekran:** tepkisi viskozitesiyle yavaşlar, Arrhenius 0,4 eV: 0 °C'de 4 kat, −20 °C'de 16 kat (`DisplayResponseFactor`).

## Kayıplar ve arızalar

Her eleman anlık güç kaybını raporlar; [ısı ağı](03-isi.md) bunu sıcaklığa çevirir. Sınırlarının dışında sürülen elemanlar gerçekteki gibi bozulur: direnç yanar (açık devre), MOSFET'in kapı oksidi delinir, lityum pil termal kaçağa girer, kablo erir. Bozulan eleman devrede yeni durumuyla (açık / kısa) kalır.

## Geçerlilik aralığı

Modelin doğruluğu aşağıdaki aralıkta ölçülmüştür; sayıların testi `CircuitAccuracyTests` ile `AnalogSimulatorTests`'tedir, zamanda ilerlemeninkiler [Doğrulama](../kullanim/12-dogrulama.md) bölümünde de.

| Konu | Model | Ölçülen | Model dışında kalan |
| --- | --- | --- | --- |
| Devre denklemleri | MNA, doğrusal olmayan elemanlarda Newton-Raphson; tüm dünya tek devre | Aynı girdiler bit bit aynı sonucu verir; döngüsel gerilim kaynakları tekil matris olarak bildirilir | Dağıtılmış devre: iletim hattı, yansıma, anten etkisi (kablolar yalnız bakır dirençleriyle) |
| Zamanda ilerleme | Trapez kuralı, yerel kesme hatasına göre adım (uygulamada en çok 0,2 ms) | RC şarjı (τ 1 ms) üstel eğriden en çok 5,21 mV (5 V'ta); RL akımı en çok 1,04 mA (1 A'de). Kayıpsız LC tankı 100 periyotta genliğini 1,0000 V'ta tutar; periyodu, periyot başına 64 adımda %0,080 uzun çıkar, trapez kuralının (ωh)²/12'si kadar: adım yarıya inince bu hata 3,99–4,00 kat küçülür (ikinci derece). Çözücünün salınımda kendi seçtiği adımda (periyot başına yaklaşık 25) %0,7 uzundur | Adımdan hızlı olaylar ayrı ayrı görülmez: MHz'lik saat kenarları, anahtarlamalı güç katının ns'lik geçişleri (bunlar ortalama davranışıyla girer) |
| Yarı iletkenler | Diyot: Shockley, seri direnç, kırılma; BJT: Ebers-Moll + Early etkisi; MOSFET: Shichman-Hodges (seviye 1) + gövde diyodu, çığ enerjisi yazılı olanda kırılma ve kristalin ısınması; sıcaklıkla doyma akımı | LED akımı direnç ve ileri gerilimden beklenen değerde, NPN doymada 0,25 V altında, aktif bölgede β 140–160, zener 5,1–5,35 V | Kısa kanal etkileri, eşik altı iletim, yük depolama (ters toparlanma), üreticinin ayrıntılı SPICE modelleri |
| Potansiyometre ve bobin | Potansiyometre: iki direnç, yolu ısısını havaya veren bir şerit; en sıcak yeri 250 °C'ye varınca orası yanar (yarı ya da orta uç açık devre). Bobin: endüktans + sargı direnci, I²·R ile ısınır, bakırının direnci ısındıkça artar (%0,393/K), 250 °C'de yanar; doyma akımı verilmişse çekirdeği doyar: o akımda endüktansın onda biri gider, iki katında beşte biri kalır | 10 kΩ karbon yol anma gücü 0,05 W'ta 55,0 °C, 10 kΩ sermet yol 0,5 W'ta 80,0 °C; yolun sıcaklığı 400 parçalı şeridinkiyle aynı. Anma akımının dört katında bobinler 59,7–128,0 s'de yanar, kapalı formül 59,7–128,0 s verir. 12 V altında doyan 100 µH'lik bobinin akımı ngspice-47'ninkiyle on binde iki içinde aynı | Isınınca düşen doyma akımı, çekirdek kaybı |
| Röle | Bobin: endüktans + ısınan bakır (75 K/W), çekme ve bırakma akımla; anma geriliminin %130'unu aşınca arıza tespiti söyler, 225 °C'de yanar. Kontaklar: yol, sıçrama, ark | Aynı boyda bir rölede bobin içinden ölçülen ısınma anma geriliminde 26,6 K, bir buçuk katında 45,6 K; model 24,3 K ve 50,2 K. Çekme gerilimi 20 °C'den 80 °C'ye %24 artar, ölçülen %22 | Kontak akımının bobini ısıtması, yanarken kısalan sarımlar |
| Pinler | Kartın, modülün ve kapının bacağı yongasının veri sayfasındaki sınırla korunur: toprağın 0,6 V altında, beslemesine diyodu olan beslemesinin 0,6 V üstünde de iletir; olmayan, sınırının 1 V üstünde toprağa iletir. Koruması 0,25 W harcayan bacak yanar | 5 V'la beslenen bir kapıya 1 kΩ üzerinden verilen 12 V: 6,27 mA (elle hesapla aynı), sayfanın izin verdiği 20 mA'in içinde | Yonganın kilitlenmesi (latch-up); sayfası giriş sınırı vermeyen ya da kartının şeması bulunamayan modüller (OLED, GPS, MS5611, ADXL375, TMC2209) |
| Hava çekirdekli bobin, solenoid, elektromıknatıs | Bakır direnci (sıcaklıkla artar) + endüktans: sarımların havadaki endüktansı (Nagaoka), demir devresininki daha büyükse o. Dünyada her adım boşluğa ve akıma göre yenilenir | Akım L/R'de %63'e varır (en çok %1 sapmayla); masadaki endüktans dünyanınkiyle aynı | Demirin histerezisi |
| Pil | OCV(SoC) eğrisi, iç direnç, polarizasyon (RC), kimyaya göre; soğukta yavaşlayan kimya, yaşlanma; saklayamadığı yük ısıdır | Yük altında gerilim düşer, doluluk akımla azalır. Darbelerle dolup boşalan 16 hazır pilin kimyasal hesabı 1 mJ içinde kapanır | Dolmaya yaklaşan NiMH'nin azalan şarj verimi ve −ΔV'si, aşırı şarjda 4,2 V'u aşan lityum gerilimi |
| Isıtıcı, Peltier ve fan | Isıtıcı: V²/P'lik direnç, gücü gövdesinde ısıya döner, ısı yolu yalnız bacakları (30 K/W); Peltier: R + Seebeck EMK S·ΔT, soğuk yüzden Qc = S·I·Tc − ½I²R − K·ΔT pompalar, sıcak yüze Qc + P verir; S, R, K ve direncin sıcaklıkla artışı (%0,45/K) veri sayfasının Vmax, Imax, ΔTmax, Qmax değerlerinden. Fan (kasalı, fırçasız, kendi sürücüsüyle): anma geriliminde anma akımını çeker (V/I'lık yük), kalkış geriliminden (anmanın %45'i) itibaren anma devri × V/V_anma döner, kalkış süresiyle oraya varır; dünyada kanat halkası büyüklüğünde bir disk +Z yüzünden üfler, itkisi anma debisinin momentumu (2ρQ²/A), hava akımı önündekini soğutur, kanatların gücü odaya, çektiğinin kalanı onu ısıtır; yalnız devrede de aynı debinin gücü ayrılır (`FanAirTests`: 80 mm fan 12 V'ta 1,80 W çeker, 1,37 W'ı havanındır) | TEC1-12706 12 V'ta 5,8 A çeker, ΔT = 0'da 49 W pompalar; 6,4 A'de Qmax'ı olan 50 W'ı, ΔT = 66 K'de sıfırı verir; 40 W kartuş bloksuz havada 60 s'de 300 °C'yi geçer; 40 mm 5 V fan 6,27 V'ta 7519 dev/dk döner, 125,5 mA çeker, 12,78 m³/h üfler (anması × V/5 V), hava akımı 30 mm üstündeki 2 W direnci odanın 42,73 K üstünde tutar (durgun havada 73,41 K, akımın 6,92 m/s'lik rüzgârında 42,74 K) | Fanın debisi serbest havada: kanaldan ya da soğutucu kanatlarından karşı basınç yok; ters bağlanınca ne çeker ne döner |
| Selenoid valf | Bobini bakır bir sargı (25 °C'de V/I, +%0,39/K: ısındıkça daha az çeker; zaman sabiti 2 ms/W, IEC 60947-5-1'in DC-13 sınıfından), anma akımının %65'inde çeker, %30'unun altında bırakır; enerjisizken kapalı (NC) ya da açık (NO). Dünyada gövdesi oturduğu geçidin yuvasıdır: kapalıyken sıvıyı tutar, açıkken sıvı geçidin izin verdiği hızla içinden geçer | Bir tankın dibindeki 30 × 25 mm'lik yarıktaki 12 V NC valf: kapalıyken suyu tutar (0,4 s'de geçen yok); açılınca bobini 254 mA çeker (20 °C odada 48 Ω'da 12 V), tank yarıktan √h zamanla doğrusal düşerek boşalır, Cd 0,539 (parçacıkların o yarıkta 0,53–0,55'i, inceldikçe keskin kenarın 0,61'i); 5 V'ta kapalı kalır | Bobininin akımıyla gecikir (12 V 3 W'lıkta 6 ms), pistonunun yolda geçen süresi yoktur (gerçeği 10–50 ms'de); akışı valfin kendi deliği değil geçidin boyutu belirler |
| Sıvı pompası | Anma geriliminde anma akımını çeker; çarkı anma geriliminin üçte birinden itibaren devrinin V/V_anma'sında döner. Çevresindeki sıvıyı çeker, hortumunun ucundan verir (dünyada bir nokta; yoksa üstünden), eğrisinin oraya kaldırabildiği hızla: H₀·s² − (H₀/Q₀²)·Q² = Δz + v²/2g, en büyük debisi Q₀ ve kapalı basma yüksekliği H₀'dan, ikisi de devriyle (s) ölçeklenir; sıvıya verdiği ρgQ(Δz + v²/2g) enerji defterinde sıvılara, kalanı onu ısıtır | Su tankındaki 12 V pompa (240 L/h, 3 m), hortumunun ucu 0,5 m yukarıda: 0,468 m'ye karşı 3,654 L/dk, devrinin 0,995'inde (kabloların düşümü) eğrisi üzerinde, bir saniyede o debinin verdiği 61,0 mL; 398 mA; kapalı basma yüksekliğinin üstünde ya da kuru, hiçbir şey vermez; defter %0,2 içinde kapanır | Hortum simüle edilmez (içinde su ve sürtünme yok); akım yüke göre değişmez |
| Arızalar | Sınırın dışında sürülen eleman bozulur ve devrede açık/kısa kalır | Aşırı yüklenen direnç açık devreye geçer, dirençsiz LED yanar | Sınırın içinde yıpranma ve yaşlanma: eleman yalnız sınırını aşınca bozulur |
