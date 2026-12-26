# Devrenin enerjisi nereye gidiyor

*26 Aralık 2026 · [devre-enerjisi]*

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

## Sınırlar

- Servonun işi kolunun verdiğidir; çektiğinin kalanı ısıdır.
- LED'in ışığı ısı satırındadır.
- Kendi beslemesi olmayan ideal kaynaklar (SPICE'ın denetimli kaynakları, SDK algılayıcısının çıkışı) açık kalana girer.
- Dünyada kayıpların ısısı 50 ms'de bir yazılır; iki yazım arasında `energy.balance` elektrik hesabını o kadar açık gösterir.
- Adım motorunun mıknatısları mili gövdelerin her alt adımında, milin o anki açısında çeker (`ShaftMagnets`); devre mili bir gövde adımında bir öğrenir, arada rotoru kendisi salındırır ve sargıların verdiği farkı izleyen adımlarda kapatır. Geriye verilen işin yüzde biri kadar bir açık kalır. Eşzamandan çıkıp hızla dönen bir motorda (saniyede 2000 adım) açık büyür.
- Kalkış sınırının üstündeki hızlarda (saniyede 1200 adımın üstü) motorun kalkıp kalkmaması başlangıçtaki en küçük farka bağlıdır: yan yana ve sırayla koşan iki dünya ayrı sonuç verebilir.
- Kalan süre, pilin gerilim eğrisi altındaki enerjisidir; koruma devresinin erken kesmesi hesapta yoktur.

## Doğrulama

- Dirençli devrede verilen enerji V²/R·t'dir; iç dirençli pilde ısının payı R_iç/(R_iç + R)'dir.
- Kondansatör dolarken verilenin yarısı ısı, yarısı tutulandır.
- Boşta dönen motorda iş sıfıra iner; yüklü motorda iş, yükün torku ile açının çarpımıdır.
- Kare dalgayla dolan kondansatörde direncin ısısı kapalı biçimdedir.
- Defter devrede, araçta ve dünyada kapanır; yürüyen aracın motorlarında iş, çekilenin küçük bir payıdır.
- Hazır devrelerin, araçların ve dünyaların hepsinde açık kalan ölçülür.
- API'den sürülen motor, aynı gerilimdeki beslemeye kablolanmış eşiyle aynı hızda döner, aynı akımı çeker ve aynı kadar ısınır; devresi o sırada ona bir şey vermez.
- Kontrol noktasından dönülen koşu, dönülmeyenle aynı defteri tutar.
