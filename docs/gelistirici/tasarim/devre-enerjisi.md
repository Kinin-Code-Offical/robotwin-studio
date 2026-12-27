# Devrenin enerjisi nereye gidiyor

*26 Aralık 2026 · [devre-enerjisi]; 27 Aralık 2026 · [sonen-enerji] [ortak-enerji] [rampa] [is-isi]*

## Bugün

"Pil ne kadar dayanır, enerjiyi ne yiyor?" sorusunun yanıtı yalnız dünyada var, o da bütün devre için tek sayı: `energy.balance` elektrik hesabını parçalara ayırmaz. Bir devre taslağında (`circuit.run`) ve araç projesinde hiç yanıt yok; `circuit.signals` o anki gücü verir, PWM ile sürülen bir yükte o an rastgele bir andır.

Oysa her parçanın verdiği ve yitirdiği, çözücünün her adımında sayılıyor: dünyanın ısı hesabı bununla çalışıyor (`CircuitBooks`).

## Karar

1. Defter koşunun olur. Devre, araç ve dünya aynı defteri tutar; dünyada fiziğin tuttuğu defter kullanılır, ikincisi açılmaz.
2. Her parça için koşu başından beri dört sayı: verdiği (pil, besleme), ısıya çevirdiği, iş olarak verdiği (motor mili, servo, pompa, fan) ve içinde tuttuğu (kondansatör, bobin, dönen rotor).
3. İş, uçlarından giren enerjiden ısı ve tutulan çıkarılarak bulunur. Uçlardan giren, akım ile gerilimin çarpımıdır; motorun denklemlerinden ayrı bir sayıdır.
4. Açık kalan söylenir: verilen, ısı, iş ve tutulanın toplamına eşit çıkmıyorsa fark `unaccounted_j` olur. Sıfırlanmaz, gizlenmez.
5. Pil için kalan enerji ve bugüne kadarki ortalama çekişle kaç saat dayanacağı verilir.
6. Yöntem `circuit.energy`. `ref` tek parçayı, `reset` sayımı şu andan başlatmayı ister. Bakmak koşunun durumuna dokunmaz: bakılan koşu ile bakılmayan aynı özeti verir. Sayımın başı ise koşunundur: `reset` geri dönüşte yinelenir.
7. Dünyada kabloların ısısı ayrı satırlardadır, kablonun kimliğiyle.
8. Bir motorun dişlisinde ve milinde sürtünmeye giden iş değil ısıdır, üç koşucuda da. Dünyada bu sürtünmeyi motorun modeli değil eklem çözer; eklemin saydığı ısı motorun satırına geçer. Servonun işi de eklemin saydığı iştir: adım sonundaki torkla hızın çarpımı, sallanan bir kolda bunun iki katını gösteriyordu.
9. Bir adımın enerjisi, iki ucundaki güçlerin ortalaması çarpı süresidir [darbe-isi]. Yalnız sondaki güçle sayılınca kare dalgayla dolan bir kondansatörün direnci altıda bir eksik ısınıyordu. Bir kesintiden sonraki adımın başı, önceki adımın sonu değildir: orada yalnız kendi sonu sayılır.
10. `actuator.set` ile dünyada sürülen eyleyici kendi beslemesindedir [surulen-motor]: uçları devreden ayrılır, `release` ile geri takılır. Gerilimle sürülen motorun beslemesi satırında "verdiği" olur, ısısı kendi akımınındır ve fazlası sargıyı yakar. Hızla, torkla ya da açıyla sürülende işi veren dışarısıdır; devredeki parçanın işi değildir.
11. Defter her adımı çözücünün o adımı çözdüğü kuralla yazar [sonen-enerji]. Bir kenardan sonraki adımlar geri Euler'dir: taşınan yük, adımın sonundaki akım çarpı süredir. Orada verilen de alınan da adım sonundaki güçle sayılır; trapez adımlarında iki ucun ortalaması kalır (9). Ortalama, büyük bir kondansatörün arkasındaki beslemeyi %12'ye kadar eksik gösteriyordu.
12. Geri Euler adımı, tuttuğu enerjiden ½·C·ΔV² ve ½·L·ΔI² kadarını söndürür. Bu enerji ısıdır ve sahibi vardır: bir MOSFET kapısı açılınca 100 nF'ı birkaç nanosaniyede, 10 ns'lik adımın içinde boşaltır; adımın sonunda akım bitmiştir, güçten hiçbir şey okunmaz. Çözücü söneni toplar ve bir sonraki adımda daha az ısı üretenlere, azaldıkları kadar paylaştırır: akımı taşıyan odur, yanında çekmeyi sürdüren yük değil. Azalan yoksa hepsi ürettiği ısıya göre paylaşır. Isı, parçanın defterine de kendi sıcaklığına da girer.
13. Söndürme adımı uzun olmaz [rampa]. Bir girişin birkaç pikofaradı sönerken çözücü tek bir geri Euler adımını temponun boyunda atıyordu; aynı adımda yükselen bobin akımı da sonundaki değeriyle taşınıyor, kaynak %5'e kadar fazla veriyordu. Yavaş bir büyüklük o adımda yüzde birden çok değişecekse adım yalnız sönene yetecek kadar sürer.
14. Alanı ortak iki sargı M·i₁·i₂ de tutar [ortak-enerji]; yarısı birinin, yarısı ötekinindir. Dünyada sargılar birbirinden uzaklaşırken bu enerji devreden bir şey almadan değişir: iki defter de yeni değerden saymaya devam eder.
15. Dünyada servonun ve fanın ısısı da defterden gelir [is-isi]: devrenin her adımında çektiği, eksi kolunun ya da kanatlarının işi. Eskiden fizik adımının sonundaki akımla sayılıyordu; 1 kHz'lik darbeyle beslenen bir servo, darbenin yerine göre ya hiç ısınmıyor ya da dört katı ısınıyordu. Fanın havaya verdiği güç, o adımda çektiğinin ortalamasını aşamaz.

## Sınırlar

- Servonun işi kolunun verdiğidir; çektiğinin kalanı ısıdır.
- LED'in ışığı ısı satırındadır.
- Kendi beslemesi olmayan ideal kaynaklar (SPICE'ın denetimli kaynakları, SDK algılayıcısının çıkışı) açık kalana girer.
- Dünyada kayıpların ısısı 50 ms'de bir yazılır; iki yazım arasında `energy.balance` elektrik hesabını o kadar açık gösterir.
- Adım motorunun mıknatısları mili gövdelerin her alt adımında, milin o anki açısında çeker (`ShaftMagnets`); devre mili bir gövde adımında bir öğrenir, arada rotoru kendisi salındırır ve sargıların verdiği farkı izleyen adımlarda kapatır. Geriye verilen işin yüzde biri kadar bir açık kalır. Eşzamandan çıkıp hızla dönen bir motorda (saniyede 2000 adım) açık büyür.
- Kalkış sınırının üstündeki hızlarda (saniyede 1200 adımın üstü) motorun kalkıp kalkmaması başlangıçtaki en küçük farka bağlıdır: yan yana ve sırayla koşan iki dünya ayrı sonuç verebilir.
- Trapez adımlarında iki uçtaki gücün ortalaması yaklaşıktır: en çok 200 µs'lik adımlarla hızlı anahtarlanan bir rölede açık %3,5'e çıkar, 1 µs'lik adımlarda %0,2'nin altındadır.
- Akım taşıyan iki sargının birbirini çekmesi ve uzaklaşırken birbirinde uyandırdığı i·dM/dt gerilimi modellenmez.
- Kalan süre, pilin gerilim eğrisi altındaki enerjisidir; koruma devresinin erken kesmesi hesapta yoktur.

## Doğrulama

- Dirençli devrede verilen enerji V²/R·t'dir; iç dirençli pilde ısının payı R_iç/(R_iç + R)'dir.
- Kondansatör dolarken verilenin yarısı ısı, yarısı tutulandır.
- Boşta dönen motorda iş sıfıra iner; yüklü motorda iş, yükün torku ile açının çarpımıdır.
- Kare dalgayla dolan kondansatörde direncin ısısı kapalı biçimdedir.
- Bir MOSFET'in her açılışta boşalttığı kondansatör onu ½·C·V² ısıtır: 24 V, 100 nF, 5 kHz'te 50 ms'de 7,24 mJ (elle 7,23) ve kristali bu ısı kadar ılınır.
- Rastgele 666 anahtarlamalı devrede (besleme, kondansatör, MOSFET ya da BJT, valf, röle, bobin, diyot) açık ortanca %0,016, en çok %3,5; aynı devreler 1 µs'lik adımlarla en çok %1. Önceki kuralda 217 devrenin en kötüsü %74'tü.
- Aynı devrelerde kaynağın verdiği, 1 µs'lik adımlarla bulunandan en çok %2 ayrılır (önce %12). Kalan fark diyotsuz valflerdedir: çığdan çıkan bobin MOSFET'in sığasıyla çınlar ve bir sonraki açılış bu çınlamanın bir anına denk gelir.
- Birbirine bağlı iki sargının defteri her an kapanır (bağ katsayısı 0,95'e kadar); akım taşırken ayrılan iki bobinde dünyanınki de.
- Defter devrede, araçta ve dünyada kapanır; yürüyen aracın motorlarında iş, çekilenin küçük bir payıdır.
- Hazır devrelerin, araçların ve dünyaların hepsinde açık kalan ölçülür.
- API'den sürülen motor, aynı gerilimdeki beslemeye kablolanmış eşiyle aynı hızda döner, aynı akımı çeker ve aynı kadar ısınır; devresi o sırada ona bir şey vermez.
- Kontrol noktasından dönülen koşu, dönülmeyenle aynı defteri tutar.
