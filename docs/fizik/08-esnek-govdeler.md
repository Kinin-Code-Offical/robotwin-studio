# Esnek gövdeler

**Bileşen ekle → Esnek gövde** verilen bir kutu, plaka, silindir ya da kanat gerçek parça gibi eğilir ve burulur. Bunu öbür her şeyle aynı katı cisim çözücüsünde yapar: malzemesinden ve kesitinden gelen açısal yaylarla bağlı rijit parçalardan oluşan bir zincir (kiriş) ya da kafestir (plaka). Parçalar her parça gibi çarpışır, ağırlık taşır, kuvvet alır. Esnek gövdenin ayrı bir çözücüsü yoktur; dünyada hiçbir şeyin onun esnek olduğunu bilmesi gerekmez.

![Esnek gövdeler şablonu: ucundaki ağırlıkla eğilen çelik cetvel, burulan alüminyum plaka, çelik kemer ve bimetal şerit](../images/world-flex-bodies.png)

## Kirişler: parça zinciri

Gövde en uzun kenarı boyunca $`n`$ parçaya bölünür (varsayılan 10). Komşular ortak yüzlerinde üç açısal yayla bağlanır: ikisi eğilmede, biri burulmada. Her biri kesitten ve parça boyu $`\ell`$'den gelir:

```math
k_{b} = \frac{E\,I}{\ell}, \qquad k_{t} = \frac{G\,J}{\ell}, \qquad I_{y} = \frac{b\,h^3}{12},\; I_{z} = \frac{h\,b^3}{12}
```

Dolu çubuğun kesiti daire, borununki (`tube.wall` ile) halkadır: her yönde $`I = \pi(r_d^4 - r_i^4)/4`$ ve $`J = 2I`$. Yaylar, her parçanın kendi salınımının **sönüm oranıyla** (varsayılan 0,02) sönümlenir. **Sabit** bir gövde −eksen ucundan ankastredir; bir eklem parçayı bağlandığı yerden tutar.

**Parçalar birlikte çözülür.** Gövdenin bütün parçaları, aralarındaki yaylar ve gövdeye tutturulmuş parçalar (ucuna asılan ağırlık) alt adımda tek bir bantlı denklem takımıdır. Komşu iki parçanın ortak noktası malzemenin kendisi kadar esner: aralık boyunca $`E A/\ell`$, kaymada $`\tfrac{5}{6}\,G A/\ell`$ (yuvarlak kesitte 0,9). Eğilme ve burulma yayları alt adımın ortalama hızıyla alınır: titreşen gövde, alt adım ne olursa olsun enerjisini kendi sönümünden başka bir şeye yitirmez. Uzama ve kayma alt adımın vardığı yerden alınır; alt adımdan yüzlerce kat hızlıdır ve doğrudan dengesine gider.

Esnek parçanın teması yumuşak değildir: parçanın kendi yayları zaten esner, temas da onu tam tutar. Baştan iç içe duran parçalar yavaşça ayrılır. Parçaların birleştiği yan yüzler gövdenin yüzeyi değildir; hiçbir şey oraya değmez. Bir şeye değen gövdede yayların çeyreği alt adımın son hızıyla alınır: ortalama hız en hızlı kipleri de sürdürür, temas onları alt adımdan alt adıma beslerdi. Serbest salınan gövdede bu pay yoktur.

**Alt adım.** Parçaların kendi salınımı sınır koymaz. Alt adım gövdenin iki ucu serbestken ilk titreşimine, $`\omega_1`$'e, göre seçilir: $`h = 0{,}25/\omega_1`$, en çok 0,25 ms; bütün olarak dönen gövde bir alt adımda 1/40 radyandan fazla dönmez. İlk titreşimin sıklığındaki hata $`(\omega_1 h)^2/12`$, yani %0,5'tir. Bir kesit bir yönde çok daha sertse (şeridin kendi düzlemindeki, kanadın veter yönündeki eğilmesi) ve alt adım onu çözemiyorsa o eksen de alt adımın vardığı yerden alınır, momenti eklemin tepki torkundan okunur. Canlı menteşelerin bantları parça parça çözülür: $`\omega = \sqrt{k/I_p}`$ ile tek başına $`\omega h \le 6`$, bir şey değerken $`\omega h \le 1{,}5`$.

**Gerilme ve akma.** Her eklemin momenti kesitinin gerilmesini verir:

```math
\sigma = \frac{M_y\,c_y}{I_y} + \frac{M_z\,c_z}{I_z}, \qquad \tau = \frac{T\,r}{J}, \qquad \sigma_{eş} = \sqrt{\sigma^2 + 3\tau^2}
```

İki eğilme gerilmesi köşede toplanır; yuvarlak kesitte bileşke moment alınır, $`\sigma = M\,r/I`$. Malzemenin akma sınırı aşılınca olay yazılır. Plastik momente ($`\sigma_y\,b\,h^2/4`$; boruda $`4\sigma_y(r_d^3 - r_i^3)/3`$) varan kesit plastik mafsal olur ve yük kalkınca eğik kalır. Mafsal malzemesi gibi pekleşir: plastik momenti plastik olarak döndüğü her radyan için $`(H/E)\,k`$ artar. Burada $`H = (\sigma_u - \sigma_y)/(\varepsilon_b - \sigma_y/E)`$ malzemenin doğrusal pekleşme modülüdür (S235 çeliği 0,48 GPa, PLA 0,11 GPa), $`k = E\,I/\ell`$ kesitin yayıdır. Dış lifi malzemenin kopma uzamasını geçen mafsallı kesit ($`\theta\,h/(2\ell) \ge \varepsilon_b`$) kırılır: eklemi bırakır, olay yerini yazar, geri kalanı düşer. 2 mm'lik PLA şerit ilk kesitinde yaklaşık 35° katlanınca kırılır; aynı boydaki çelik şerit yalnız eğilir. E ve akma sınırı gövdenin o anki sıcaklığındaki değerlerdir (PLA camsı geçişine yaklaşınca yumuşar).

## Plakalar: kafes

İnce ve geniş bir gövde (orta kenarı üç hücreden geniş, kalınlığı yarım hücreden ince) iki yönde eğilen bir parça kafesi olur: kenarlarda yarım, köşelerde çeyrek parçalar. Komşular ortak kenarlarının ortasında bağlanır: düzlem içi eksen çevresinde eğilme, kenar çevresinde burulma. Her hücrenin iki köşegeni, düzlem içi normalleri çevresinde bir eğilme yayı taşır; Poisson bağlaşımı buradan gelir. Yaylar, kafesin enerjisini plakanınkine eşitler:

```math
D = \frac{E\,h^3}{12(1 - \nu^2)}, \qquad U = \frac{D}{2}\left[\kappa_u^2 + \kappa_v^2 + 2\nu\,\kappa_u\kappa_v + 2(1-\nu)\,\kappa_{uv}^2\right]
```

Bu yüzden dar bir şerit kiriş gibi $`E\,I`$ ile eğilir ve enine serbestçe kıvrılır, geniş bir levha $`D`$ ile eğilir. Her parçanın eğrilikleri kenarlarının dönüşlerinden gelir. $`m = D(\kappa + \nu\kappa')`$ ve $`D(1-\nu)\kappa_{uv}`$ momentlerinden yüzey gerilmeleri $`6m/h^2`$ ve düzlem gerilmede von Mises çıkar. Her parçanın gerilmesi tutulur; render plakayı hücre hücre bununla boyar. Kendi ağırlığıyla sarkan 200 mm'lik çelik plakanın ortasında kökteki hücre 3,63 MPa taşır; geniş konsolun $`6m/h^2`$'si o hücrenin kenarında 3,88 MPa'dır, enine $`\nu\sigma`$ kısıtı von Mises'i biraz düşürür. Gerilme serbest kenara doğru $`q(a-x)^2/2`$ momenti gibi düşer, serbest kenarda 0,15 MPa olur. Plakada akma yalnızca olay olarak yazılır; plastik mafsal yoktur. Sabit plaka −u kenarı boyunca ankastredir. Parçaların çarpışma kutuları en az 1 mm kalındır; plaka çizilen kalınlığıyla eğilir ve gerilme taşır (0,1 mm'lik bir kâğıt 1 mm'lik bir kart gibi bin kat sert eğilmez). Hiçbir şeye bağlı olmayan esnek plaka havada tek bir yaprak gibi uçar ([düşen plaka](04-aerodinamik.md)).

Ahşap ve karbonda kafesin iki yönü ayrı sertliktedir. Düzlem gerilmenin katsayıları lif yönünden bulunur ($`D_u`$, $`D_v`$, bağlaşım $`D_{uv}`$, burulma $`D_t = G h^3/12`$):

```math
U = \tfrac12\left[D_u\kappa_u^2 + D_v\kappa_v^2 + 2D_{uv}\,\kappa_u\kappa_v + 4D_t\,\kappa_{uv}^2\right]
```

Plakanın kenarlarına eğik duran lifin eğilmeyle burulma arasında kurduğu bağ alınmaz.

## Doluluk, katman ve lif

Baskının doluluğu $`E`$'yi, akmayı ve dayanımı ağırlığıyla aynı payla indirir ($`0{,}35 + 0{,}65\times`$doluluk). Lifli malzemede kirişin $`E`$'si boyunun lifle yaptığı açıdan gelir:

```math
\frac1E = \frac{\cos^4\theta}{E_\parallel} + \frac{\sin^4\theta}{E_\perp} + \sin^2\theta\cos^2\theta\left(\frac1G - \frac{2\nu}{E_\parallel}\right)
```

Çamda $`E_\perp = 0{,}078\,E_\parallel`$, $`G = 0{,}075\,E_\parallel`$. Kesitin çekilen dış lifinde katmanların ya da lifin payı ölçülür: $`(\sigma/Z)^2 + (\tau/S)^2`$. Bire varınca, zayıf düzlem gövdeyi enine kesiyorsa gövde orada kopar; boyunca gidiyorsa bir kez söylenir, iki yarı yan yana durur. Yorulma da o düzlemde sayılır; bastırılan düzlem yıpranmaz. Ölçütün ayrıntısı: [katman ve lif](../gelistirici/tasarim/katman-dayanimi.md).

## Gevrek malzeme

Cam, seramik, beton ve akrilik akmadan kırılır; çekilince $`T`$, bastırılınca ondan çok büyük $`C`$ taşırlar. Render'ın gerilmesi, Tasarım sayfasının analizi ve canlı kırılma aynı ölçütü okur: en büyük ve en küçük asal gerilmeyle ($`\sigma_1 \ge \sigma_3`$) harcanan pay

```math
\max\left(\frac{\sigma_1}{T},\; \sigma_1\left(\frac1T - \frac1C\right) - \frac{\sigma_3}{C},\; \frac{\sigma_1 - \sigma_3}{C}\right)
```

bire varınca parça kırılır. Ortadaki doğru yalnız $`C > 2T`$ iken vardır. Ayrıntısı: [gevrek kırılma](../gelistirici/tasarim/gevrek-kirilma.md).

Yorulma da aynı payı okur. Bir çevrimin her ucu için, uca doğru salınımın yarısının payı genlik, ucun payından geriye kalan ortalama sayılır; ikisi Goodman doğrusuyla tam tersinir bir çekmeye çevrilir ve kötü uç geçerlidir. Salınımın bastıran kısmı çatlağı kapatır, sayılmaz. 100 MPa ile basılıp bırakılan cam bu yüzden ±3,5 MPa ile çekilmiş gibi yorulur. Rastgele titreşimde ömür, dik gerilmesi en çok değişen düzlemden okunur.

## İnce cidarlı borular

$`r/t \ge 5`$ olan boru kendi duvarıyla da eğilir:

- **Ovalleşme (Brazier):** $`\kappa`$ eğriliğine bükülünce kesiti $`\zeta = (1-\nu^2)\,\kappa^2 r^4/t^2`$ kadar yassılaşır ve $`E I (1 - 3\zeta/2)`$ ile eğilir. Moment $`0{,}987\,E\,r\,t^2/\sqrt{1-\nu^2}`$'de tepe yapar; kesit orada çöker ($`\zeta = 2/9`$).
- **Yerel burkulma:** basılan duvar $`\sigma_{kr} = \gamma\,E\,t/(r\sqrt{3(1-\nu^2)})`$'de burkulur. $`\gamma`$, NASA SP-8007'nin eğilmedeki azaltma katsayısıdır: $`\gamma = 1 - 0{,}731\,(1 - e^{-\sqrt{r/t}/16})`$.

Hangisi önce gelirse (ya da plastik moment) kesit orada bükülür: olay yazılır, kesit o momentten fazlasını taşımaz. Çöktükten sonraki düşüş modellenmez.

## Eğri gövdeler

**Eğrilik yarıçapı** gövdeyi bir yay boyunca kurar: kiriş ince kenarına doğru eğrilir (kemer, halka parçası, kanca), plaka uzun kenarı boyunca yüzüne doğru (silindirik panel). Eğriliği eklemlerin dinlenme açıları tutar: gövde eğri dinlenme biçiminin çevresinde eğilir, parçaları yay boyunca yerleşir ve öyle çizilir (dururken de).

## Isı

Isı modeli için esnek gövde tek parçadır: bütün kütlesi ve yüzeyiyle. Aynı çubuk esnekken de rijitken de aynı hızda soğur ([Isı](03-isi.md)).

- **Genleşme:** kiriş, boyunun yapıldığı oda sıcaklığından $`\alpha\,\Delta T`$ kadar uzar. Parçalar rijit kalır, eklemlerin bağlantı noktaları açılır; uç, sürekli bir çubuğunkiyle aynı yere gider.
- **Isıl gerilme ve burkulma:** iki ucundan sabit parçalarla tutulan kiriş uzayamaz ve akma denetiminde $`\sigma = -E\,\alpha\,\Delta T`$ taşır. Euler yüküne, $`\pi^2 E I/(K L)^2`$'ye vardığında burkulur ($`K`$: iki ucu ankastre 0,5, biri mafsallı 0,7, ikisi mafsallı 1): olay yazılır. Kritik şekil değiştirmenin üstündeki pay kirişin fazladan boyu $`\Delta L`$'dir: kiriş ilk modu boyunca $`a = (2/\pi)\sqrt{L\,\Delta L}`$ kadar yay yapar (ankastrede $`w = \tfrac a2(1 - \cos 2\pi x/L)`$, mafsallıda $`w = a\sin \pi x/L`$; ikisi de kirişi $`a^2\pi^2/(4L)`$ kısaltır). Her eklem modun eğriliği × parça boyu kadar döner, kiriş zaten hangi yana eğilmişse o yana. Yayı yaylar tutar ve gerilmeye eğilme olarak girer ($`M = E I \kappa`$); basma burkulma gerilmesinde kalır. Euler yükünün altına soğuyunca düzelir.
- **Bimetal:** şeridin ince yüzündeki ikinci katman, şeridi az genleşen katmanına doğru Timoshenko'nun eğriliğiyle kıvırır:

```math
\kappa = \frac{6\,\Delta\alpha\,\Delta T\,(1+m)^2}{h\left[3(1+m)^2 + (1+mn)\left(m^2 + \frac{1}{mn}\right)\right]}, \qquad m = \frac{t_1}{t_2},\; n = \frac{E_1}{E_2}
```

  Oda sıcaklığında düzdür; eğilme sertliği iki katmanın kesitidir.
- **Plakalar:** plaka iki yönde $`\alpha\,\Delta T`$ kadar genleşir. Parçaları rijit kalır, genleşmeyi her kenardaki eklemler taşır (bağlantı noktaları u boyunca $`1 + \alpha\Delta T\,L_u/(L_u - c_u/2)`$ ile, enine aynı biçimde v ile açılır); ankastre kenarı ortasından enine yayılır. u boyunca iki ucundan tutuluysa o yönde $`-E\,\alpha\,\Delta T`$ taşır, enine yine büyür.

## Kanatlar

Esnek kanat açıklığı boyunca eğilir ve burulur. Her kaldırma şeridi ([Aerodinamik](04-aerodinamik.md)) havayı kendi parçasının olduğu yerde, onun eğilmiş, burulmuş ve hareket eden hâliyle görür; kaldırması, sürüklemesi ve yunuslama momenti o parçayı iter. Kanadın eğilmesi ve burulması böylece yerel hücum açısını değiştirir.

## Canlı menteşe

Bir kutu parçanın iki sert kısmını, parçanın kendi malzemesinden ince bir bant birleştirebilir: kapaklı kutu, klips, katlanan tepsi. Parametreler:

- `hinge.at`: bandın parçanın uzun kenarı boyunca ortasından uzaklığı (m). Birden çok bant `;` ile ayrılır.
- `hinge.thickness`: bandın kalınlığı t (varsayılan 0,4 mm).
- `hinge.length`: bandın parça boyunca uzunluğu L (1,5 mm).
- `hinge.face`: bandın ince kenarın hangi yüzüyle aynı hizada olduğu (+1 üst, −1 alt, 0 orta).
- `hinge.damping`: sönüm oranı (0,02).

Bir modelin (mesh) bandı yüzeyleri seçilerek kurulur: **mesh bölgeleri**. Parça sayfasında düzenleme modunda seçilen yüzlerden bölge yapılır (Özellikler › Esnek bölgeler); bölgeye esneklik, malzeme, kalınlık ve sönüm verilir, kalanı rijit kalır. Parça dünyaya gönderilince bölge, modelin üçgenleri olarak gider. API'de `region.set` ile de kurulur.

Fizik bölgeyi modelin kendi yüzlerinden kurar:

- **Parçalar:** Bölgelerin dışındaki yüzler, köşe paylaşmayan rijit parçalara ayrılır. Köşeler konumla birleştirilir, bu yüzden üçgen çorbası olarak gelen bir model de olur. Her parçanın bandın kestiği yere bir kapak eklenir; böylece parça kapalı bir katıdır ve kütlesi, eylemsizliği ve dışbükey parçaları kendi biçiminden gelir. Modelin kütlesi parçalara hacimleriyle bölünür. Yerinde tutulan bir modelin en büyük parçası tutulur, gerisi serbesttir.
- **Bant:** Bir bölgenin birbirine bağlı yüzleri bir banttır. Tam iki parçaya değen bant ikisini birleştirir. Ölçüleri yüzlerinden alınır: iki parçadaki kenarlarının ana doğrultusu katlanma ekseni, aralarındaki uzaklık boyu L, eksen boyunca yayılımı eni w, ikisine dik yayılımı (bölge vermediyse) kalınlığı t'dir. Mafsal bandın ortasındadır. Bant yukarıdaki menteşedir: 40 katmanlı elastik-plastik kesit, kalıcı büküm, yorulma ve yırtılma. Malzemesi bölgenin malzemesidir (verilmediyse parçanınki).
- **Kullanılamayan bölge:** Parçayı ayırmayan ya da ikiden fazla parçaya değen bölge bildirilir ve parçayla rijit kalır.

Her parçanın yeri çalışırken (`RegionPosesOf`) ve analizde (`regp/` kanalları) okunur. Dünya çalışırken ve bir kayıt oynatılırken sahne her parçayı fiziğin koyduğu yerde çizer; bant iki parçası arasında eğilmiş çizilir (her noktası bandın boyunca kendi tarafındaki parçaya harmanlanarak gider). Durunca model yine tek parçadır.

Parça bantlardan rijit parçalara bölünür. Her bant ortasında bir mafsaldır: kısa bir eğilme elemanı merkezinin çevresinde eğilir (Howell'ın sözde rijit gövde modeli). Mafsalın momenti bandın kendisinden gelir. $`\theta/L`$ eğriliğinde, kalınlığı boyunca 40 katmanda hesaplanır; her katman önce elastiktir, sonra malzemenin akma gerilmesinde akar. Böylece bant elastikken $`E\,w\,t^3/(12L)`$ sertliğindedir, en çok tam plastik moment $`\sigma_y\,w\,t^2/4`$'ü taşır ve aktığı bükümü saklar. 90° katlanan polipropilen menteşe bırakılınca yalnız $`M/k`$ kadar geri döner ve 76°'de kalır. Yay her adımda o anki momenti ve teğet sertliğiyle örtük çözülür.

Parçalar birbirine çarpar: kapak kutunun üstüne kapanır, ters yöne katlanınca oluğun kenarları birbirine değer.

Bandın dış katmanının şekil değiştirmesi $`\varepsilon = t\,\theta/(2L)`$ geldikçe döngülere sayılır (rainflow). Her döngünün hasarı malzemenin şekil değiştirme–ömür eğrisinden alınır ve Miner kuralıyla toplanır:

```math
\varepsilon_a = \frac{S(N)}{E} + \varepsilon'_f\,(2N)^c, \qquad \varepsilon'_f = \ln(1 + \text{kopma uzaması})
```

Burada $`S(N)`$ malzemenin S-N doğrusudur (Basquin); ikinci terim Coffin–Manson'ın plastik kısmıdır. Toplam bire varınca bant çatlar. $`\varepsilon`$ malzemenin kopma uzamasını aşarsa hemen yırtılır. İki durumda da eklem kopar, parçalar ayrılır ve olay yazılır (`living_hinge_cracked`, `living_hinge_torn`).

Bu yüzden menteşenin malzemesi belirleyicidir. 0,4 × 1,5 mm'lik bir bant için:

- **PLA** (kopma uzaması %6): 26°'de yırtılır.
- **ABS:** 60° katlanıp açılınca dört-beş katlanmada yorulup çatlar.
- **Polipropilen:** düz katlanıp (180°) açılarak bir milyon kez katlanır.

Kopma uzamaları el kitabı değerleridir. $`c`$ üssü Manson'ın genel −0,6'sıdır. Polipropileninki tasarım kılavuzlarına uydurulmuştur: düzgün kalıplanmış, 0,2–0,4 mm kalınlığında ve 1,5 mm uzunluğunda homopolimer bir menteşe 180°'lik 10⁶ katlanmayı aşar; genel −0,6 onu on katlanmada kırardı. Her bandın açısı, momenti, dış şekil değiştirmesi, kalıcı açısı, sayılan katlanmaları, hasarı ve en derin katlanmasında ne kadar dayanacağı okunur (`WorldPhysics.LivingHingesOf`).

## Kumaş, kâğıt ve kabuklar

`cloth` açık bir gövde rijit bir parça değil, parçacıklardan bir yapraktır: kutusunun iki uzun kenarı yaprak, en ince kenarı kalınlığıdır. Izgara çizgileri boyunca yaylar çözgü ve atkı yönünde uzamasını, hücrelerin köşegenleri kaymasını, her parçacıkta iki ızgara çizgisi boyunca birer mafsal eğilmesini taşır; her hücrenin köşelerinin düzleminden çıkması burulmasını, $`2B(1-\nu)`$, taşır. Kumaş birim genişlikteki sertliklerini verildiği gibi alır (varsayılan pamuk: 150 g/m², 5 kN/m, kaymada 50 N/m, eğilmede $`10^{-4}`$ N·m); kâğıt ya da ince metal veya plastik levha $`E t`$, $`G t`$ ve $`E t^3/(12(1-\nu^2))`$'yi malzemesinden alır. Birim genişlikte $`\sigma_y t^2/4`$ plastik momentini geçen mafsal kat izi tutar ve malzemesi gibi pekleşir. Geri Euler ile ilerler: her alt adım, dengesinin gerektirdiği kadar Newton adımı alır (dururken iki, en çok on). Her adım bütün yaprak üzerinde, yaprağın son gidişinden başlayan eşlenik gradyanlarla çözülür. Yaprak bunun uzun süreceği kadar sertse matrisi, her parçacık kendi eksenlerinde olmak üzere, çarpanlarına ayrılır; çarpan yaprakla birlikte dönerek önkoşul olarak kalır, yenisi ancak daha ucuza gelince kurulur. Parçacıkları her gövdeye ve zemine iki malzemenin sürtünmesiyle çarpar, değdiğini geri iter, birbirinden uzak durur. Üçgenleri de kalınlığının yarısı (en az 0,5 mm) kadar kalın levhalar olarak çarpışır ve gövdeden en kısa yoldan dışarı itilir: kutu ya da dışbükey zarfla ayırıcı eksenlerle (gövdenin yüzleri, üçgenin normali, kenarlarının gövdenin eksenleriyle vektörel çarpımları), yuvarlak gövdeyle ortasındaki ve kenar ortalarındaki işaretli uzaklıkla. Böylece masanın üstünde duran ve kenarından sarkan parçacıkların arasındaki üçgen masanın köşesini kesmez. İtki, üçgenin gövdeye en çok girdiği yere (kutuda ve dışbükey zarfta o yüzün ortasına) gelir ve üç parçacığa kaldıraç kuralıyla pay edilir: dar bir rafın üstündeki sert levha, ortası rafın kenarını geçince devrilir. Yaprağın değdiği şey yaprakla birlikte çözülür: yüzey, parçacığın alt adımdaki eylemsizliğinin yüz katı sertlikte bir yaydır, $`k = 100\,m/h^2`$ ($`m`$: parçacığın taşıdığı kütle); sürtünme yüzey boyunca $`\mu_s N`$'ye kadar tutan, $`\mu_k N`$ ile kayan bir yaydır. Serbest gövdenin altı bilinmeyeni, üstünde durduğu yerle birlikte aynı sistemdedir: masa örtüsünün üstündeki kutu örtüyü masaya bastırır ve üstünde kıpırdamadan durur. Dokunuşun yayı da gövdenin dayandığı yer de alt adıma son adımda taşıdığı yükle başlar; yük taşımak için her adımda yeniden batması gerekmez. Gövde, yerleşmemiş dokunuşların yaylarının değil, çözülen kendi gidişinin karşılığı olan itkiyi alır. Alt adım, dengesiz kalanın yapacağı iş yaprağın ağırlığının yaptığı işin binde birine inince biter: çelik olsun pamuk olsun, bir şeyin üstüne düşmek yaprağa enerji vermez. Bir üçgen iğnelendiği gövdeyle çarpışmaz; hava her üçgene dik bastırır ($`\tfrac12\rho C_n v_n^2`$, $`C_n`$ 1,17) ve boyunca sürükler. Durağan yaprak bir kenarından tutulur; bir eklem, bağlantı noktasının yakınındaki parçacıkları (`cloth.pin` = `edge` ile bütün kenarını) öteki parçada tutar, parçacıklar onu çeker. Eğri serilen yaprak o biçimi dinlenme biçimi olarak tutar: küreye serilen yaprak yükü zarıyla taşıyan bir kubbedir.

Hiçbir parçacığı 0,4 s boyunca 20 µm'den uzağa gitmeyen yaprak uyur: yeniden çözülmez, dayandığı ve asıldığı parçaları son adımdaki gibi iter, yalnız kendisinin taşıdığını (örtünün üstündeki bardağı) yerinde tutar. Yanındaki ya da onu tutan bir parça 1 mm/s'yi geçince veya 5 µm oynayınca, yanına yeni bir parça gelince, yerçekimi değişince, rüzgârın ya da bir itmenin değişimi ağırlığının yüzde birini aşınca uyanır (`cloth.state`: `asleep`).

## Doğrulama

Sayılar [12. Doğrulama](../kullanim/12-dogrulama.md) sayfasının 1. bölümündedir (`FlexBodyTests`, `FlexPlateTests`, `FlexRodTests`, `FlexThermalTests`, `CurvedFlexTests`, `FlexWingTests`): çelik cetvelin sehimi ve ilk frekansı kiriş teorisinin %0,4 içinde, konsol plakanın ilk frekansı Leissa'nın %0,07 içinde, Brazier çökme yükü %0,8 içinde, bimetal şeridin kıvrılması Timoshenko'nun %0,04 içinde, çeyrek daire şerit eğri kiriş teorisinin %2,1 içinde. Canlı menteşe (`LivingHingeTests`): bandın elastik eğilmesi $`M/k`$'nin %0,3, katlanmış bandın momenti elastik-plastik kesitinkinin %0,03 içinde, PLA bandın yırtıldığı açı $`2L\varepsilon/t`$'nin 0,03° içinde.

## Sınırlar

- **Sıkıldığı yere yakın bir dayanak hücreye bağlıdır:** parçalar kendi içinde bükülmez. Bir kenarından tutulan ve 10 mm ötede bir kenara yaslanan 200 mm'lik sac, bırakılınca o kenara 10, 20 ve 40 hücreyle 4, 6 ve 7 N basar; tek parça bir kiriş 8,7 N basardı. Ucun sarkması 20 hücreden sonra %3 içinde kalır.
- **Kubbeler yapraktır:** çift eğrilikli kabuk, eğrisine serilmiş bir kumaş yaprağıdır (tepesi noktasal yükte Reissner'ın %6 içinde); esnek plakanın rijit hücreli kafesi düz ya da silindirik kalır.
- **Kumaş ve kâğıt:** kat izi ızgaranın izin verdiği kalıcı dönüşü tutar: yaprak parçacıklarında eğilir, bir mafsal $`\kappa_y\,\Delta x`$'e kadar elastik kalır (1 mm hücreli kâğıt katı yaklaşık 60° açılır). Kat çizgileri çizilmez: yaprak nerede bükülürse orada kat izi alır. Yaprağın iki katı üçgenleriyle değil parçacıklarıyla birbirinden uzak durur; hızlı bir katlamada bir parçacık öbür kattan geçebilir. Yaprağın ısı modeli yoktur.
- **Yay ilk modunkidir:** ısıyla burkulan kirişin biçimi, fazladan boyunun verdiği genlikte ilk burkulma modudur (küçük sehimler); büyük, birden sıçrayan elastika modellenmez.
- **Canlı menteşe:** bant ortasında bir mafsaldır. Düz katlanınca bandın ilmeği yerine mafsal bandın kalınlığı kadar esner ve yüzler birbirine oturur. Akan katmanlar pekleşmez; ortalama şekil değiştirmenin ömre etkisi (Morrow) alınmaz. Bir kutu parçanın bantları uzun kenarına diktir. Bir modelin bandı (mesh bölgesi) tek bir mafsaldır: uzun bir esnek bölge (boyu eninden büyük) ışın gibi bölünmez, ortasında eğilir. Bandın dolandığı parça ondan yük almaz, yalnız parçaları birbirine çarpar.
- **Plakalar ısıdan burkulmaz** (iki ucundan tutuluysa gerilmeyi taşır). Plakanın kenarı birim genişlikte $`\sigma_y h^2/4`$'te mafsallaşır ve kirişin eklemi gibi pekleşir; hücrelerinin köşegenleri aynı kalıcı dönüşü alır. Plaka yırtılmaz.
- **Plastiklik mafsalındır:** kesit plastik momentine kadar elastiktir, sonra bir parça boyunda orada mafsallaşır ($`\sigma_y b h^2/6`$ ile $`\sigma_y b h^2/4`$ arasında akmanın yavaş yavaş yayılması izlenmez). Pekleşme izotrop ve doğrusaldır: geri bükülen mafsal büyümüş momentini iki yönde de taşır (Bauschinger etkisi yok). Sürünme yoktur: akma sınırının altında sabit yük taşıyan plastik parça sehimini hep korur. FEM çözücüsü doğrusal elastiktir: akmadan sonraki gerilmeleri elastik gerilmelerdir.
- **Maliyet:** takım alt adım başına bir kez çarpanlarına ayrılır; bu, hücre sayısının dördüncü kuvvetiyle artar (çelik plakada bir milisaniye 6 hücreyle 2,3 ms, 10 hücreyle 7 ms, 16 hücreyle 23 ms sürer).
