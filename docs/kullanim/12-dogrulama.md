# 12. Doğrulama: teoriden ne kadar sapıyor?

RobotWin Studio'daki her çözücü, sonucu bilinen problemlerle sınanır: analitik çözümler, yayımlanmış kıyaslama (benchmark) problemleri ve datasheet değerleri. Aşağıdaki her satır bir otomatik testtir; testler her derlemede (CI) çalışır ve sapma **kabul sınırını** aşarsa derleme başarısız olur.

- **Teori / referans:** analitik formül, kıyaslama probleminin yayımlanmış değeri ya da üretici verisi.
- **Simülasyon:** testin son çalıştırmada ölçtüğü değer.
- **Mutlak hata:** simülasyon eksi referans, ölçünün kendi biriminde (referans bir aralık ya da sözle verilmişse —).
- **Bağıl hata:** aynı farkın referansa oranı (ya da testin kendi ölçüsü).
- **Kabul sınırı:** testin izin verdiği en büyük hata.
- **Test, kaynak, başlangıç koşulları ve geçerlilik aralığı:** her bölümün sonunda. Satırlardaki sayılar (kütle, açı, Reynolds sayısı, devre değerleri) testin başlangıç koşullarıdır.
- **Sürüm:** tablolar RobotWin Studio 1.7.0'dan sonraki ana dalın test paketinden (28 Kasım 2026); bir sayı değişirse testin kendisi de değişmiştir. Mekanik tablosunun ilk satırları, kütle oranı tablosu ve boyut tablosu doğrudan testlerin çıktısıdır: test sayısını yazar, CI sayfanın başka bir şey söylediği her satırda başarısız olur (`tools/scripts/validation_tables.py`).

Testleri kendiniz çalıştırmak için: `dotnet test RobotWinStudio.sln`. Her test ölçtüğü değeri çıktısına yazar. Uygulamada bu bölüm komut paletinden (**Doğrulama raporu**) ve parçanın statik analizindeki güvenilirlik bölümünden açılır.

## Özelliklerin durumu

Her özellik üç durumdan birindedir. **Doğrulandı:** sonucu bilinen problemlerle (analitik çözüm, yayımlanmış kıyaslama, datasheet) karşılaştırılır, kabul sınırı CI'da denetlenir; aşağıdaki bölümler bunlardır. **Sınandı:** işlevi otomatik testlerle sınanır, bir referansla sayı sayı karşılaştırılmaz. **Deneysel:** çalışır, ama gerçeğiyle ya da bir ölçümle karşılaştırılmadı; uygulamada yanında sarı bir **deneysel** işareti durur ve ipucu neyin eksik olduğunu söyler.

| Özellik | Durum | Kanıt |
| --- | --- | --- |
| Katı cisim, eklemler, kaynaklar, esnek gövdeler, kabloların uzaması ve kopması | Doğrulandı | Bölüm 1 |
| Gerilme analizi (FEM) | Doğrulandı | Bölüm 2 |
| Isı | Doğrulandı | Bölüm 3 |
| Aerodinamik ve uçuş | Doğrulandı | Bölüm 4 |
| Akış (CFD) | Doğrulandı | Bölüm 5 |
| Sıvılar | Doğrulandı | Bölüm 6 |
| Gaz, roket, hidrolik | Doğrulandı | Bölüm 7 |
| Devre, elektromekanik parçalar, sensörler | Doğrulandı | Bölüm 8 |
| AVR (Arduino Uno, Nano) emülasyonu | Doğrulandı | `ArduinoCompatTests` (çevrim sayımlı, gerçek derleyicinin çıktısı) |
| ESP32 donanım uyumlu mod | Sınandı | `Esp32EmulatedBoardTests`, `Esp32SocPeripheralTests` |
| PLC (Yapısal Metin, merdiven), HMI | Sınandı | `StructuredTextTests`, `LadderTests`, `PlcWorldTests`, `HmiCheckTests` |
| Modbus, OPC UA | Sınandı | `ModbusTests`, `OpcUaTests` |
| FMU eş benzetimi | Sınandı | `FmuTests` |
| ESP32, Pico ve STM32 hızlı simülasyonun zamanlaması | Deneysel | kod yerelde çalışır; komut düzeyinde zamanlama yok |
| Radyo yayılımı ve RSSI | Deneysel | `Esp32RadioTests` protokolü sınar; yayılım bir ölçümle karşılaştırılmadı |
| ROS 2 köprüsü | Sınandı | `RosBridgeTests` protokolü; `RealRosTests` gerçek ROS 2 Jazzy ile (rosbridge, MoveIt, Nav2), CI'da |

## 1. Mekanik (katı cisim, eklemler, kaynaklar)

| Ölçüm | Teori / referans | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:mech.hinge-pendulum-->Menteşeli fiziksel sarkaç periyodu | 0,89769 s | 0,89767 s | −0,00003 s | −0,003 % | ±0,5 % |
| <!--v:mech.pendulum-template-->Sarkaç şablonu periyodu (30°, büyük genlik düzeltmeli) | 1,1091 s | 1,1081 s | −0,0010 s | −0,09 % | ±1 % |
| <!--v:mech.pendulum-energy-->Sarkaç enerjisinin korunması | 0 | ≈0 % | ≈0 % | ≈0 % | ±3 % |
| <!--v:mom.free-collision-->Çarpışan iki serbest gövde (1 ve 3 kg, yerçekimsiz): toplam momentumlarının değişimi | 0,000000 % | 0,000000 % | 0 % | — | ±10⁻⁹ N·s |
| <!--v:mom.falling-box-->Zemine düşen çelik kutu, 1,5 s: hiçbir kaynağın yazmadığı momentum, yazılanların hepsine göre | 0,000000 % | 0,000000 % | 0 % | — | ±10⁻⁴ % |
| <!--v:mom.blow-break-->15 m/s ile serbest cam şeride çarpıp onu 47 kez kıran çelik bilye: temasların yazdığı ısı, hareketin kaybettiğine göre | 0,7155 J | 0,7155 J | 0 J | ≈0 % | her adımda bilyenin enerjisinin ±10⁻⁸'i |
| <!--v:mom.blow-bend-->Bir ucu tutulu PLA çubuğa 0,62 m'den düşüp onu büken ve kıran 0,5 kg: yazılan enerji, hareketin ve yüksekliğin kaybettiğine göre | 5,491 J | 5,491 J | 0 J | ≈0 % | düşüşünkinin ±%0,3'ü |
| <!--v:mech.bounce-->Sekme yüksekliği e²·h | 0,4232 m | 0,4228 m | −0,0004 m | −0,10 % | ±5 % |
| <!--v:mech.car-torque-->Sabit torkla araba ivmesi | 0,9714 m/s² | 0,9714 m/s² | 0 m/s² | ≈0 % | ±5 % |
| <!--v:mech.slope-slide-->Eğimde kayma ivmesi | 2,356 m/s² | 2,356 m/s² | 0 m/s² | ≈0 % | ±5 % |
| <!--v:mech.p-sag-->P-kontrollü kolun sarkması | 1,405° | 1,405° | 0° | ≈0 % | ±1 % |
| <!--v:mech.mode-spring-->200 N/m yaydaki 0,5 kg kütlenin doğal frekansı (√(k/m)/2π) | 3,1831 Hz | 3,1831 Hz | 0 Hz | ≈0 % | ±%0,01 |
| <!--v:mech.mode-pendulum2-->Çift sarkacın hızlı modu, 1 m çubuklarda iki 1 kg nokta kütle (√((g/l)(2 + √2))/2π) | 0,9211 Hz | 0,9211 Hz | 0 Hz | ≈0 % | ±%0,1 |
| <!--v:asm.interference-->5 mm iç içe, 3 ve 2 mm kaykık iki 20 mm küp: ağlarının paylaştığı hacim (5 × 17 × 18 mm) | 1530,0 mm³ | 1530,0 mm³ | 0 mm³ | ≈0 % | ±%0,5 |
| <!--v:mech.backlash-->4° dişli boşluklu SG90 geri döndürülünce kolunun gecikmesi (boşluk bölü dişlinin boştaki hızı), 0,1 ms'de | 4,14 ms | 4,20 ms | +0,06 ms | +1,4 % | ±0,2 ms |
| <!--v:mech.weld-weight-->Kaynağın taşıdığı ağırlık (0,5 kg) | 4,905 N | 4,905 N | 0 N | ≈0 % | ±2 % |
| <!--v:mech.weld-moment-->Kaynakta eğilme momenti | 0,1962 N·m | 0,1962 N·m | 0 N·m | ≈0 % | ±5 % |
| <!--v:mech.weld-group-->Serbest dönen kaynaklı grup, açısal momentum | korunur | ≈0 % | — | ≈0 % | ±1,5 % |
| <!--v:mech.wire-momentum-->Tel ile blok arasında momentum (etki-tepki) | 0 | 2,2·10⁻⁵ kg·m/s | +2,2·10⁻⁵ kg·m/s | iç alışverişe göre ≈%2,6 | 5·10⁻⁵ |
| <!--v:mech.headon-momentum-->Kafa kafaya çarpışma, toplam momentum (çelik, 1 kg ile 3 kg) | korunur | 4·10⁻¹⁶ kg·m/s fark | — | ≈0 | 4·10⁻⁹ |
| <!--v:mech.headon-restitution-->Ayrılma / yaklaşma hızı (Newton'un çarpışma yasası, e = 0,92) | 0,9200 | 0,9200 | 0 | ≈0 % | ±0,02 |
| <!--v:mech.restitution-->0,5 m'den bırakılan 20 mm'lik top: geri sekme hızı / çarpma hızı. Çelik bloğa çelik (sertleştirilmiş çelik 0,9–0,95; masa tenisi topu ITTF'nin çelik bloğunda 0,89–0,92), ahşaba ve betona kauçuk (dolu kauçuk top 0,70–0,85), beton zemine çelik (rulman bilyesi: 0,60 ölçülmüş), ahşaba çelik | 0,9–0,95; 0,70–0,85; 0,70–0,85; 0,60; 0,45–0,62 | 0,920; 0,775; 0,791; 0,624; 0,535 | — | — | aralıklar; çiftin e'si −0,02 / +0,01 |
| <!--v:mech.headon-energy-->Çarpışmada kaybolan enerji, (1 − e²)·½μv² | 0,5184 J | 0,5184 J | 0 J | ≈0 % | ±2 % |
| <!--v:mech.strip-stands-->2 m/s ile iki ayak üstündeki 3 mm alüminyum şeride düşen 0,26 kg çelik bilye: geri fırlatıldığı hız, şeridin kendi kiplerine göre | 1,692 m/s | 1,728 m/s | +0,036 m/s | +2,1 % | ±0,1 m/s |
| <!--v:mech.strip-spring-->Aynısı bir ucundan tutulu şeridin ucunda, ayrı bir sonlu eleman kirişine göre | 1,803 m/s | 1,807 m/s | +0,004 m/s | +0,2 % | ±0,1 m/s |
| <!--v:mech.strip-free-->Aynısı boşlukta serbest şeritte: bilyenin yoluna devam ettiği hız | 1,077 m/s | 1,080 m/s | +0,003 m/s | +0,3 % | ±0,1 m/s |
| <!--v:mech.hertz-->Çelik bloğa 0,5 m'den düşen 20 mm'lik bilye, darbesi Hertz temasının verdiği gibi ((4/3)·E*·√R·δ^(3/2), 2,87·(m²/(R·E*²·v))^⅕): çelik / kauçuk | 56,2 µs'de 6738 N / 1255,2 µs'de 42 N | 56,2 µs'de 6744 N / 1255,1 µs'de 42 N | +6 N; 0 | +%0,1; %0 | ±%5 |
| <!--v:mech.material-damping-->300 × 25 × 2 mm esnek konsolun sönerek salınması (18 Hz, 1 ms adım): modelin kendisininkinin (0,0095–0,010) üstündeki sönüm oranı malzemesinin η/2'sine göre, PLA / çelik | 0,0150 / 0,0003 | 0,0148 / 0,0003 | 0 / 0 | −%2 / — | ±%40 ± 0,001 |
| <!--v:mech.contact-heat-->Sürtünme ve çarpmalar yüzeyleri ısıtır: betonda 3 m/s'den duruncaya kayan 1 kg'lık çelik kutu / betonda seken çelik bilye (½mv²(1 − e²), e 0,624) / 2 s duran kutu / betonda 5 m/s'den kayan 0,2 kg'lık alüminyum bloğun ortalama ısınması (ısının %92,3'ü efüzyon payı) | 4,5000 J; 98,885 mJ; 0; 12,79 mK | 4,5000 J; 98,922 mJ; 6·10⁻¹⁴ J; 12,74 mK | — | 0 %; +0,04 %; —; −0,4 % | ±2 %; ±3 %; < 10⁻⁶ J; −5 / +2 % |
| <!--v:mech.stack-heat-->25 mm'den birlikte düşüp 1 s duran 1 / 2 / 10 kutuluk yığın (1 kg, 5 cm): temasların ısısı / yığının kaybettiği enerji | 1 | 0,999 / 1,000 / 1,001 | — | −%0,06 / +%0,05 / +%0,08 (sekmelerindeki serbest uçuşta tümlevin kendisi) | %2 / %1,5 / %0,5 |
| <!--v:mech.ramp-heat-->30° çelik rampada 0,82 m kayan 1 kg çelik blok (μk 0,57, tan 30° = 0,577), 1,000 → 1,050 m/s: kaybettiği potansiyel enerji eksi hız kazancı / ısı | eşit | 3,9709 / 3,9708 J | −0,0001 J | %0 | ±%2 |
| <!--v:mech.off-centre-->Merkez dışı vuruş: momentum ve açısal momentum | korunur | 6·10⁻¹⁶ (‖L‖ 0,225) | — | ≈0 | %1 |
| <!--v:mech.flat-drop-->1 m'den düz bırakılan 10 cm'lik kutu, sekip durana dek 1,5 s (0°, 45°, yan yüzünde): en büyük yan hız / dönme / durduğu yerin kayması (temas yaması tek sistem) | 0 / 0 / 0 | 7,8·10⁻¹⁴ m/s / 2,0·10⁻¹³ rad/s / 1,4·10⁻¹⁴ m (nokta nokta: 0,26 m/s / 0,83 rad/s / 102 mm) | — | — | 10⁻⁹ |
| <!--v:mech.face-spin-->Ahşabın üstünde 10 rad/s ile dönen çelik blok (μ 0,4975), 60 × 60 / 100 × 20 mm / 60 mm disk: durana dek döndüğü açı (yüze düzgün yayılan basınç, ω²·I / (2·μ·N·r̄)) | 15,34 / 19,53 / 13,21° | 15,34 / 19,53 / 13,21° | — | — | ±%3 |
| <!--v:mech.dzhanibekov-l-->Serbest kutu ara ekseninde (Dzhanibekov): devrilir, ‖L‖ 6 s'de | korunur | 0 %, yönü 0,00° | — | ≈0 % | ±2 %, 1° |
| <!--v:mech.dzhanibekov-e-->Aynı kutunun dönme enerjisi, 6 s | korunur | ≈0 % | — | ≈0 % | ±3 % |
| <!--v:mech.major-axis-->Büyük ekseninde dönen serbest kutu, 120 s: ‖L‖ / enerji | korunur | 0 % / 0 % | — | — | ±0,5 % / ±1 % |
| <!--v:mech.gyro-nutation-->Menteşesinde 0,3 kg'lık disk 2000 rad/s dönen, 3,2 rad/s yalpalayan 1 kg'lık çerçeve, boşlukta, 0,5 / 0,1 ms alt adımla 1 s: nütasyonun frekansı, h/√(I₁I₂) | 64,26 Hz | 64,0 / 64,5 Hz | −0,26 / +0,24 Hz | −%0,4 / +%0,4 | ±%2 |
| <!--v:mech.gyro-across-->Aynı: çerçevenin diskin eksenine dik dönüşü (I₁ω₁² + I₂ω₂² korunur) | 2,266 … 3,343 rad/s | 2,267 … 3,343 / 2,267 … 3,343 rad/s | — | en çok %0 | −3 … +%1 |
| <!--v:mech.gyro-kept-->Aynı: ‖L‖ / enerji / diskin kendi dönüşü | korunur | %0,00 / %0,00 kaydı; %0 / %0; 2000,5000 rad/s | — | — | %0,5 / %0,001 / 0,01 rad/s |
| <!--v:mech.gyro-precession-->Aynı disk duran çerçevede, eksenine dik sabit 0,05 N·m altında 1 s: ekseninin döndüğü açı (τ/h hızında presesyon) | 46,263 mrad | 46,230 mrad (0,012 mrad yana) | −0,033 mrad | −%0,07 | ±%1 |
| <!--v:mech.gyro-drone-->Dört pervanesi ±2500 rad/s dönen, 5 rad/s yuvarlanan 30 g'lık drone, 0,5 / 0,1 ms'de 1 s: yuvarlanması / enerjisi | 5 rad/s; korunur | 5,0000 rad/s; +%0,00017 | 0 | %0 | ±%0,2; %0,001 |
| <!--v:mech.gyro-motor-->Serbest çerçevede diski döndüren motor (0,1 N·m, 0,5 s, diskin jirostat olarak adımlandığı hızın üstüne): ikisinin açısal momentumu / enerji ve motorun işi | 0; eşit | 6·10⁻¹⁶ N·m·s (diskinki 0,050); 2,5906 / 2,5906 J | — | %0 | diskinkinin %0,1'i; ±%0,5 |
| <!--v:mech.wheel-precession-->0,2 m'lik ucundan mafsallı aks üstünde 2000 rad/s dönen 0,5 kg'lık tekerlek, 0,1 / 0,5 ms'de 1 s: mafsal çevresinde dönme hızı (m·g·r/(I·ω)); ne kadar sarkıyor | 0,800 rad/s; ~5 mm (2·τ·I/L²) | 0,812 / 0,812 rad/s; 5,3 / 5,3 mm | +0,011 / +0,012 rad/s | +%1,4 / +%1,4 | ±%5; < 10 mm |
| <!--v:mech.wheel-burnout-->Kayan arabada kauçuk tekerlek zemine karşı 1,5 N·m ile 0,2 s döndürülüyor (patinaj): sırtın kayma ısısı, motorun işinden tekerleğin ve arabanın tuttuğu çıkınca | 69,916 J | 69,915 J | 0 J | %0 | ±%3 |
| <!--v:mech.chain-rest-->10 g'lık iki menteşeli halkadan asılı yük, 2 s: eklemlerin dururken açılması (1:1 / 100:1 / 1000:1 / 17 000:1 / 100 000:1; eklem zinciri tek sistem) | 0 | her oranda en çok 0,0000 mm | +0,0000 mm | — | 0,01 mm |
| <!--v:mech.chain-swing-->Aynı 1000:1 yük 60°'den bırakılınca 2 s: menteşelerin en çok açılması / salınım enerjisinin değişimi | 0 / 0 | 0,000 mm / −%0,13 (tek tek: 26 mm / −%88) | — | −%0,13 | 0,05 mm / −%0,5 … +%0,1 |
| <!--v:mech.parallelogram-->10 g'lık iki krank üstünde 10 kg'lık çubuk (paralelkenar, kapalı döngü), 45°'den 2 s: menteşelerin açılması / çubuğun eğilmesi / enerji | 0 / 0 / 0 | 0,0000 mm / 0,0000° / −%0,09 (tek tek: 3,8 mm / −%20) | — | −%0,09 | 0,05 mm / 0,01° / −%1 … +%0,1 |
| <!--v:scale.slide-->1 / 10 / 100 g, 30° ahşap eğimde kayma ivmesi / teori | 1 | 1,0000 / 0,9993 / 1,0000 | — | en çok −0,07 % | ±2 % |
| <!--v:scale.stop-->1 / 10 / 100 g, çelik bloğun betonda durma yolu / teori (1,5·√k m/s'den) | 1 | 0,9985 / 0,9987 / 0,9985 | — | en çok −0,15 % | ±2 % |
| <!--v:mech.wet-glass-->20° cam rampada çelik blok: kuruyken 0,3 s'de ne kadar kayıyor; ıslakken 0,3 s'de ne kadar kayıyor (μk 0,40 × 0,49, v̇ = g·(sin θ − μk·cos θ) − μ·A·v/(h·m), arasındaki su 10 µm'de kesiliyor); kuruyunca 2 s sonra hızı | 0; 68,15 mm; 0 | 0,040 mm; 66,81 mm; 0,000 mm/s | −1,34 mm | −%2,0 (5 mm/s yapışma hızının altındaki ilk 8 ms'si ıslak statik sürtünmede) | 1 mm; −4 / 0 %; 1 mm/s |
| <!--v:mech.stick-slip-->Yapış-kay: ahşap üstünde 1 kg'lık ahşap blok (μs 0,50, μk 0,30) 50 N/m'lik yayla 10 mm/s'de sürükleniyor, 25 s: koptuğu andaki yay kuvveti (μs·m·g); bir kaymada yay kuvvetinin düşüşü (2(μs − μk)·m·g); her döngü aynı | 4,905 N; 3,924 N | 4,931 N; 3,982 N, 2 döngüde de | +0,026 N; +0,058 N | +%0,5; +%1,5 | −1 / +%2; ±%3 |
| <!--v:fric.incline-->Aynı çiftle giderek dikleşen eğimlerde bir blok: tan θ = μs olunca kaymaya başlar (tan θ) | 0,5000 | 0,4998 | −0,0002 | −0,04 % | ±1 % |
| <!--v:fric.stop-->Dünyanın kendi çifti (μs 0,50, μk 0,30): 1 m/s'lik 1 kg blok v²/(2·μk·g)'de durur | 169,89 mm | 169,64 mm | −0,25 mm | −0,15 % | ±1 % |
| <!--v:fric.stick-slip-->Aynısı 10 mm/s'lik bantta 200 N/m yaya karşı: yayın çekişi μk·m·g − k·√(Δ² + (v_b/ω)²) ile μs·m·g arasında | 0,976…4,905 N | 0,963…4,912 N | −0,013 / +0,007 N | +0,1 % | ±2 %; ±0,1 N |
| <!--v:fric.stribeck-->Temasının v_s'de kayarken sürtünmesi (10 mm/s, σv 0,5 s/m): μk + (μs − μk)/e + σv·v | 0,3786 μ | 0,3786 μ | 0 μ | ≈0 % | ±2 % |
| <!--v:scale.stack-->1 / 10 / 100 g, beş ahşap küplü yığın, 1 s: kayma; küplerin birbirine basması | 0 | 0,000 / 0,000 / 0,000 mm; 0,027 / 0,028 / 0,028 mm | — | — | 1 mm; 0,05 mm |
| <!--v:scale.pendulum-->1 / 10 / 100 g, 30 cm çubuk sarkaç (5°): periyot; menteşenin açılması | 897,69 / 283,88 / 89,769 ms; 0 | 897,67 / 283,89 / 89,769 ms; 0,0 / 0,0 / 0,0 µm | — | en çok 0 % | ±1 %; 6 µm |
| <!--v:scale.ruler-->1 / 10 g, kendi ağırlığıyla eğilen 300 × 25 × 2 mm çelik cetvel: kök gerilmesi; uç sarkması | 10,40 / 103,96 MPa; 1,170 / 11,696 mm | 10,37 / 103,64 MPa; 1,164 / 11,627 mm | — | −0,3 %; −0,6 % | ±3 % |
| <!--v:mech.repeat-->Aynı sahne 100 kez, 0,16 s (adalarda devrilen kuleler, yan yana adımlanan altı kablo, bardağa dökülen su): bütün durum | hepsi aynı | 100'ü bit bit aynı | 0 | — | fark yok |
| <!--v:mech.gear-train-->100 dişlilik dizi (20 ve 40 diş sırayla, her bağ %98 verimli), 2 s: son dişlinin hızı / oranların çarpımı; motor torku / (yük·0,5 / 0,98⁹⁹); son dişlinin açısının orandan ayrılması | 1; 1; 0 | 1,0000; 1,0000; turunun %0,00'i | — | ≈0; ≈0 | ±10⁻⁴; ±%1; %0,5 (bağ bağ çözülürken %12) |
| <!--v:mech.rotor-swing-->Dengesiz rotor (0,5 kg disk, eksenden 50 mm'de 10 g) 2 kg'lık yaylı ve sönümlü kızakta (10 Hz, %5): çerçevenin salınımı ω/ωn = 0,5 / 1 / 2 | 0,0663 / 1,9920 / 0,2650 mm | 0,0662 / 1,9905 / 0,2645 mm | — | −0,05 / −0,08 / −0,19 % | ±%1 |
| <!--v:mech.rotor-work-->Aynı rotor, kararlı salınımın son saniyesinde motorun verdiği iş / sönümleyicinin aldığı | 1 | 0,9990 / 0,9992 / 0,9992 | — | — | ±%1 |
| <!--v:mech.rotor-offset-->Sürtünmesiz menteşede serbest dönen, kütle merkezi eksenden 1 mm kaçık disk, 500 / 2000 rad/s'de 1 s (0,5 ms alt adım): enerji | korunur | 0,0000 / 0,0000 % | — | — | ±%0,1 |
| <!--v:mech.rotor-tilted-->Aynı disk ortalanmış ama milinde 1° eğik (dinamik dengesiz), 500 / 2000 rad/s'de 1 s: enerji / dönüş | korunur | 0,0000 / 0,0000 %; 500,000 / 2000,000 rad/s | — | — | ±%0,01 |
| <!--v:mech.hinged-pair-->Uzayda dönen menteşeli çift, 60 s: momentum / açısal momentum / enerji | korunur | 8·10⁻¹⁵ / 0,0 % / 0 % | — | — | 10⁻⁶ / ±3 % / ±1 % |
| <!--v:mech.double-pendulum-->Yatay bırakılan sürtünmesiz çift sarkaç, 60 s (kaotik, 1 ms adım): enerji | korunur | en çok +0,17 %, en az −0,17 % (salınım enerjisinin) | — | — | yaratmaz; ≤ %2 kayıp |
| <!--v:mech.boxes-rest-->Zeminde ve 15° kauçuk yokuşta duran kutular, 120 s: kayma / en hızlı | 0 | 0,0 µm / 0,000 mm/s | 0 | — | ≤ 0,1 mm (zemin), 1 mm (yokuş) |
| <!--v:mech.vacuum-energy-->Boşlukta atılan cismin mekanik enerjisi, 2 s | korunur | en çok %0,087 | — | 0,087 % | ±0,2 % |
| <!--v:mech.passivity-->Sekmelerde enerji artışı (pasiflik) | 0 | 0 J | 0 J | ≈0 | başlangıcın %1'i |
| <!--v:mech.terminal-->Havada düşen kürenin son hızı | 8,5568 m/s | 8,5567 m/s | 0 m/s | ≈0 % | ±0,5 % |
| <!--v:mech.wind-box-->Rüzgârın kutuya kuvveti | 0,31607 N | 0,31557 N | −0,00050 N | −0,16 % | ±2 % |
| <!--v:mech.invalid-->Geçersiz değerli dünyalar (NaN ya da 1e308 boyut, kütle, konum; NaN açı, eklem noktası ve ekseni; NaN ve 1e308 yerçekimi; sıfır ve eksi boyut ve kütle), 26 durum, 0,3 s: hata / NaN hareketli cisim / yanındaki sağlam bloğun düşüşü | 0 / 0 / bozulmaz | 0 / 0 / aynı | — | — | 0 / 0 / zeminde |

### Kablonun uzaması ve kopması

Testler: `CableStretchTests`. 22 AWG tel: 0,3255 mm² bakır, E·A 38,1 kN, akma 22,8 N, kopma 71,6 N.

| Ölçüm | Teori / referans | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:cable.copper-->Bakırın kopma gerilmesi (yumuşak 22 AWG 7/30, en az 17,2 lb) | 215 MPa | 220 MPa | +5 MPa | +%2,5 | −%3 … +%5 |
| <!--v:cable.elastic-->30 cm'lik tele yavaşça bırakılan 1,5 kg: uzama (kıvrım + W/E·A) | %0,53761 | %0,53761 | 0 | — | ±%0,003 |
| <!--v:cable.set-->Aynı telde 4 kg: kalıcı uzama (akma eğrisinin tersi) | %5,109 | %5,109 | 0 | — | ±%1 |
| <!--v:cable.unload-->4 kg'ın 3 kg'ı kaldırılınca: uzama (kalıcı uzama kalır, esnek kısmı geri gelir) | %5,6334 | %5,6334 | 0 | — | ±%0,005 |
| <!--v:cable.curve-->0,1 m/s ile çekilen tel: çekme eğrisi %0,2–40 boyunca | bakır eğrisi | aynı | — | <%0,01 | %1 |
| <!--v:cable.break-->Aynı tel: koptuğu uzama / kuvvet | %45,69 / 71,62 N | %45,70 / 71,62 N | +%0,02 / 0 N | — | ±%0,2 / ±%0,1 |
| <!--v:cable.weakest-->Dupont fişli 24 AWG / 36 AWG ve lehimli 24 AWG: ne olur, kaç N'da | çıkar 3,50 / kopar 2,79 / kopar 45,04 | çıkar 3,50 / kopar 2,79 / kopar 45,04 | 0 | — | ±%0,1 |
| <!--v:cable.drop-caught-->2 kg, 5 cm gevşekten düşer: kalıcı uzama (enerji: m·g·(h + δ) = eğrinin altındaki iş) | %15,21 | %15,18 | −%0,03 | — | ±%5 |
| <!--v:cable.drop-breaks-->2 kg, 25 cm'den düşer | kopar | kopar | — | — | aynı |
| <!--v:cable.world-->Lehimli 24 AWG, 100 N ile çekilen parça (dünya): kopar, devre açılır | 45,0 N, açık | 45,0 N, 1·10¹² Ω | — | — | ±%5 |

### Esnek gövdeler (kiriş ve plaka)

| Ölçüm | Teori / referans | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:flex.ruler-sag-->300 × 25 × 1 mm çelik cetvel, kendi ağırlığıyla uç sehimi (q·L⁴/(8·E·I)) | 4,678 mm | 4,652 mm | −0,026 mm | −0,6 % | ±3 % |
| <!--v:flex.ruler-f1-->Aynı cetvelin ilk eğilme frekansı (βL = 1,875) | 9,06 Hz | 9,08 Hz | +0,02 Hz | +0,2 % | ±3 % |
| <!--v:flex.ruler-20g-->Ucuna 20 g asılı cetvelin sehimi | 8,81 mm | 8,76 mm | −0,05 mm | −0,5 % | ±3 % |
| <!--v:flex.ruler-stress-->Cetvelin kök gerilmesi (6·M/(b·h²)) | 20,79 MPa | 20,74 MPa | −0,05 MPa | −0,3 % | ±3 % |
| <!--v:flex.yield-set-->400 × 10 × 10 mm, 20 parçalı S235 esnek konsol ucundan ilk akmasının 1,2 katına yüklenip bırakılınca: tuttuğu kalıcı şekil (kiriş teorisi, iki doğrulu çelik) | 160,1 µm | 171,8 µm | +11,7 µm | +7,3 % | ±%15 |
| <!--v:flex.large-bend-->Ucunda 2·EI/a² ölü yük taşıyan 200 × 10 × 1 mm, 20 parçalı PLA esnek şerit: ucunun yer değiştirmesi (elastika) | 104,4 mm | 104,3 mm | −0,1 mm | −0,1 % | ±%2 |
| <!--v:flex.over-edge-->Bir kenarından tutulan 200 × 60 × 1 mm alüminyum sac, 10 mm ötede bir ayağın kenarına yaslanır; yatay bırakılınca kenarın taşıdığı en büyük kuvvet, durağanının iki katına karşı, kendi 10 mm'lik parçalarının zincirinde elle: 2·M/a | 6,0 N | 5,8 N | −0,3 N | −5 % | ±10 % |
| <!--v:flex.simply-supported-->Aralarında 380 mm olan iki bıçak ağzına konan 400 × 25 × 1 mm çelik cetvel: aradaki sehimi, q·L²·(5L² − 24a²)/(384·E·I)'ya göre | 1,250 mm | 1,248 mm | −0,002 mm | −0,2 % | ±5 % |
| <!--v:flex.plate-f1-->200 × 200 × 2 mm çelik konsol plaka, 1. kip (Leissa, λ² = 3,492, ν = 0,3) | 42,31 Hz | 42,34 Hz | +0,03 Hz | +0,08 % | ±3 % |
| <!--v:flex.plate-f2-->Aynı plaka, 2. (burulma) kip (λ² = 8,525) | 103,29 Hz | 99,73 Hz | −3,56 Hz | −3,4 % | ±5 % |
| <!--v:flex.plate-sag-->Aynı plakanın serbest kenar ortası sehimi: geniş plaka q·a⁴/(8D) ile şerit q·a⁴/(8D(1−ν²)) arasında | 0,2116–0,2310 mm | 0,2147 mm | — | aralıkta | aralık |
| <!--v:flex.rod-sag-->Ø8 × 400 mm çelik çubuk, kendi ağırlığıyla uç sehimi (I = πr⁴/4) | 0,3080 mm | 0,3069 mm | −0,0012 mm | −0,4 % | ±3 % |
| <!--v:flex.rod-f1-->Aynı çubuğun ilk eğilme frekansı | 35,30 Hz | 35,37 Hz | +0,07 Hz | +0,2 % | ±3 % |
| <!--v:flex.rod-stress-->Aynı çubuğun kök gerilmesi (M·r/I) | 6,161 MPa | 6,145 MPa | −0,015 MPa | −0,3 % | ±3 % |
| <!--v:flex.tube-sag-->Ø20 × 1 × 600 mm alüminyum boru, uç sehimi (I = π(r⁴dış − r⁴iç)/4) | 0,1374 mm | 0,1365 mm | −0,0009 mm | −0,69 % | ±3 % |
| <!--v:flex.tube-f1-->Aynı borunun ilk eğilme frekansı | 52,85 Hz | 52,86 Hz | +0,01 Hz | ≈0 % | ±3 % |
| <!--v:flex.cool-->300 × 25 × 2 mm çelik çubuk, esnek ve rijit, 120 °C'den durgun havada 5 s soğuma | −1,374 K (rijit) | −1,374 K | 0 K | ≈0 % | ±2 % |
| <!--v:flex.push-->Serbest esnek çubuğa 0,5 N sabit itiş: 0,2 s'deki yol (½·F/m·t²), kökte ve uçta | 84,93 mm | 84,94 / 84,94 mm | +0,01 mm | +0,01 % | ±3 % |
| <!--v:flex.pla-warm-->150 × 20 × 3 mm PLA cetvelin 55 °C'deki sehimi, 25 °C'dekine oranla (E(25)/E(55)) | ×1,453 | ×1,453 | 0 | ≈0 % | ±3 % |
| <!--v:flex.drop-energy-->Kenetli çelik cetvele 28 mm'den düşen 50 g blok: en büyük mekanik enerjisi | 259,96 mJ (başlangıç) | 259,96 mJ | 0 mJ | ≈0 % | +0,1 % |
| <!--v:flex.brazier-sag-->Ø40 × 0,2 mm alüminyum boru, Brazier sınırının %85'inde uç sehimi (M/EI = κ − 1,5·C·κ³ boyunca integral; doğrusal kuram 3,562) | 3,911 mm | 3,962 mm | +0,052 mm | +1,3 % | ±3 % |
| <!--v:flex.brazier-ovality-->Aynı yükte ilk kesitte (kenetten yarım parça, 15 mm) yassılma ζ | 0,098 | 0,098 | 0 | −0,3 % | ±5 % |
| <!--v:flex.brazier-collapse-->Aynı borunun çöktüğü yük, Brazier sınırına (0,987·E·r·t²/√(1−ν²)) oranla | 1,000 | 1,013 | +0,013 | +1,3 % | ±3 % |
| <!--v:flex.local-buckling-->Ø66 × 0,1 mm alüminyum borunun yerel burkulduğu yük, σkr·I/ro'ya oranla (NASA SP-8007 azaltma katsayısıyla) | 1,000 | 1,0010 | +0,0010 | +0,10 % | ±3 % |
| <!--v:flex.plate-warm-->200 × 200 × 2 mm alüminyum plaka, bir kenarı ankastre, +99,3 K: serbest kenarın boyuna / enine yer değiştirmesi (α·ΔT·L) | 0,4579 / 0,4579 mm | 0,4580 / 0,4580 mm | +0,0001 mm | ≈0 % | ±5 % |
| <!--v:flex.plate-held-->Aynı plaka iki ucundan tutulu: o yöndeki gerilme (−E(T)·α·ΔT) ve serbest kenarın yer değiştirmesi | −151 MPa / 0 | −150,0 MPa / 0,0000 mm | — | ≈0 % | −5 / +3 %, α·ΔT·L'nin ±5 %'i |
| <!--v:flex.bar-grows-->300 mm alüminyum çubuk, bir ucu ankastre, +100 K: ucun boyuna yer değiştirmesi (α·ΔT·L) | 0,6900 mm | 0,6898 mm | −0,0002 mm | −0,03 % | −5 / +3 % |
| <!--v:flex.bar-held-->100 × 10 × 10 mm çelik çubuk, iki ucu ankastre, +50 K: ısıl gerilme (−E(T)·α·ΔT) | −119,97 MPa | −119,84 MPa | +0,13 MPa | +0,11 % | ±1 % |
| <!--v:flex.strip-buckling-->300 × 25 × 1 mm çelik şerit, iki ucu ankastre, +30 K: burkulma gerilmesi (π²·E·I/(L/2)²/A) | −7,31 MPa | −7,31 MPa | 0 MPa | ≈0 % | ±0,1 % |
| <!--v:flex.strip-bow-->Aynı şerit +29,6 K'de: ortasının yayı, a = (2/π)·√(L·ΔL) | 3,422 mm | 3,224 mm | −0,198 mm | −5,8 % | ±10 % |
| <!--v:flex.arc-sag-->200 mm yarıçaplı çeyrek daire çelik şerit (20 × 1 mm), ayağından ankastre, kendi ağırlığı: uç sehimi (aynı merkez çizgisinde birim yük yöntemi) | 2,267 mm | 2,314 mm | +0,047 mm | +2,1 % | ±5 % |
| <!--v:flex.arc-forward-->Aynı şeridin ucunun öne yatması | 2,910 mm | 2,933 mm | +0,022 mm | +0,8 % | ±5 % |
| <!--v:flex.panel-->200 mm genişliğinde çeyrek silindir panel, aynı yük: serbest kenarın yer değiştirmesi (geniş plaka D·b; şerit E·I 3,843 mm) | 3,520 mm | 3,527 mm | +0,007 mm | +0,2 % | D·b'nin −%10'u … E·I'nın +%10'u |
| <!--v:flex.wood-across-->Bir ucundan tutulan, lifi enine duran 200 × 10 × 3 mm çam çıta, kendi ağırlığı: uç sehimi (q·L⁴/(8·E⊥·I)) | 1,863 mm | 1,854 mm | −0,009 mm | −0,5 % | −6 / +3 % |
| <!--v:flex.layers-snap-->Katmanları boyuna dik basılmış, bir ucundan tutulan esnek PLA şerit, ağırlığı artırılıyor: katmanlarının arasından koptuğu ağırlık (Z·b·h²/6 momentinde) | 3,667 N | 3,736 N | +0,070 N | +1,9 % | ±%4 |
| <!--v:flex.bimetal-->100 × 10 × 1 mm bimetal şerit (yarısı Invar, yarısı pirinç), bir ucu ankastre, +49,7 K: ucun kıvrılması (Timoshenko) | 6,930 mm | 6,933 mm | +0,003 mm | +0,05 % | ±3 % |
| <!--v:flex.hinge-hardening-->İlk kesitini plastik momentine getiren ağırlığın 1,15 katı altındaki 100 × 10 × 3 mm çelik çubuk: ağırlığının mafsala verdiği moment, Mp + (H/E)·k·θp'ye göre (Mp 5,288 N·m) | 5,645 N·m | 5,692 N·m | +0,047 N·m | +0,8 % | (H/E)·k·θp'nin ±%25'i |
| <!--v:flex.plate-hinge-->Bir kenarından sıkılı 200 × 200 × 3 mm çelik plaka, ilk mafsalının ağırlığının 1,05 katı altında: ağırlığının ilk sırasına birim genişlikte verdiği moment, mp + (H/E)·(D/ℓ)·θp'ye göre (mp = σy·h²/4 = 528,75 N·m/m) | 536,6 N·m/m | 533,6 N·m/m | −3,0 N·m/m | −0,6 % | ±3 % |
| <!--v:flex.plate-set-->Aynı plaka yükü kalkınca: serbest kenarının kalıcı sehimi, mafsallarının tuttuğu dönüşlere göre | 40,20 mm | 39,97 mm | −0,23 mm | −0,6 % | ±10 % |
| <!--v:cloth.peirce-->Düz tutulan ve eğilme boyunun iki katı taşan pamuklu şerit (150 g/m², eğilme rijitliği 10⁻⁴ N·m): kirişin açısından Peirce'ın c = l·[cos(θ/2)/(8·tan θ)]^⅓ ile bulunan eğilme boyu, (B/w)^⅓'e göre | 40,81 mm | 40,60 mm | −0,21 mm | −0,5 % | ±5 % |
| <!--v:cloth.stretch-->0,5 kg'lık blok taşıyan 200 × 50 mm pamuklu şerit (5 kN/m): uzaması, F·L/(Y·W)'ye göre | 3,930 mm | 3,926 mm | −0,004 mm | −0,1 % | ±5 % |
| <!--v:cloth.paper-fall-->Düz bırakılan 200 × 150 mm kâğıt (80 g/m²): düşme hızı, √(2·m·g/(ρ·C_n·A))'ya göre, C_n 1,17 | 1,046 m/s | 1,046 m/s | 0 m/s | ≈0 % | ±10 % |
| <!--v:shell.dome-point-->Tepesine 2 N basılan, kenarından tutulan çelik küresel kabuk (R 0,5 m, t 1 mm, 160 mm kare): çökmesi, Reissner'ın P·R·√(3(1 − ν²))/(4·E·t²)'sine göre | 2,07 µm | 2,20 µm | +0,13 µm | +6,3 % | ±15 % |
| <!--v:hinge.sag-->80 × 20 × 2 mm PP şerit, ortasında 0,4 × 1,5 mm canlı menteşe, bir yarısı tutulu: öbür yarısının ağırlığıyla bandın eğilmesi (M/k, k = E·w·t³/(12·L)) | 2,713 mrad | 2,718 mrad | +0,005 mrad | +0,2 % | ±2 % |
| <!--v:hinge.plastic-->Aynı bant 90° katlanınca taşıdığı moment (elastik-plastik kesit: σy·w·t²/4·(1 − (κy/κ)²/3)) | 26,302 mN·m | 26,293 mN·m | −0,010 mN·m | −0,04 % | ±1 % |
| <!--v:hinge.set-->Aynı bant yavaşça bırakılınca durduğu açı (θ − M/k) | 75,58° | 75,56° | −0,01° | — | ±0,5° |
| <!--v:hinge.tear-->Aynı boyda PLA bandın yırtıldığı açı (dış lifi kopma uzamasında: 2·L·ε/t) | 25,78° | 25,85° | +0,07° | — | 0 … +0,5° |
| <!--v:hinge.fatigue-->Aynı boyda ABS bant 60° katlanıp açılarak: çatladığı katlanma sayısı (şekil değiştirme–ömür, en derin katlanmasında) | 4,28 | 4,5 | +0,22 | — | ±0,75 |
| <!--v:region.band-->Kapağı düz açık kutu, tek model (40 mm eninde, 1,5 mm boyunda, 0,4 mm kalınlığında bant; bandın yüzleri bölge): banttaki yüzlerden ölçülen kalınlık × boy × en | 0,4 × 1,5 × 40 mm | 0,39999932 × 1,50000118 × 39,99999911 mm (dünya modeli float32 tutar) | 1,2 nm | — | 10 nm |
| <!--v:region.share-->Aynı model: kapağın kütle payı (kapalı parçaların hacmi, 1 600 / 17 600 mm³) | 1/11 = 0,09091 | 0,09091 | 0 | — | ±%0,1 |
| <!--v:region.sag-->Aynı model, kutu tutulu, polipropilen bant: kapağın ağırlığıyla bandın eğilmesi (M/k) | 8,981 mrad | 8,976 mrad | −0,005 mrad | −%0,06 | ±%2 |
| <!--v:region.rigid-->Parçayı ayırmayan bölge (kutunun üst yüzü) | bildirilir, rijit | bildirilir, tek gövde | — | — | aynı |

**Test:** `FlexBodyTests`, `FlexPlateTests`, `FlexRodTests`, `TubeShellTests`, `FlexThermalTests`, `CurvedFlexTests`, `LivingHingeTests`, `MeshRegionTests`, `SharedPhysicsTests` (esnek gövde dünyanın geri kalanı için tek parça: ısı, sabit itiş, tetik, sıcaklıkla sertlik, temasta enerji). Plaka varsayılan 6 hücreyle; burulma kipi hücreler küçüldükçe Leissa'ya yaklaşır (6 → 10 hücre: −%3,8 → −%1,9).

### Zaman adımı yakınsaması

Aynı hareket, çözücünün adımı her seferinde yarıya indirilerek yeniden çalıştırılınca doğru yanıta yaklaşmalı, uygulamanın kullandığı adımda (0,5 ms, `PhysicsScene.MaxSubstep`) da yeterince yakın olmalıdır. Sayılar `TimeStepConvergenceTests`'ten:

| Ölçüm | 4 ms | 2 ms | 1 ms | 0,5 ms (uygulama) | 0,25 ms |
| --- | --- | --- | --- | --- | --- |
| <!--v:step.projectile-->Atılan cismin 1 s sonraki konum hatası | 19,62 mm | 9,81 mm | 4,90 mm | 2,45 mm | 1,23 mm |
| <!--v:step.pendulum-->Menteşeli sarkacın periyodu, bağıl hata | 3,3·10⁻⁵ | 8,0·10⁻⁶ | 1,8·10⁻⁶ | 3,1·10⁻⁷ | 7,9·10⁻⁸ |
| <!--v:step.box-->Düşüp duran kutunun merkez yüksekliği (teori 30 mm) | 29,936 mm | 29,984 mm | 29,996 mm | 29,999 mm | 29,999 mm |
| <!--v:step.chain-->Sallanan beş halkalı zincirde en büyük eklem ayrılması, 10 s | 0,00 mm | — | — | 0,000 mm | — |

Atılan cismin hatası her yarılamada tam yarıya iner: yarı örtük (simplektik) Euler birinci derecedir, hata da a·T·h/2 formülünün verdiği kadardır. Sarkaç periyodu ikinci dereceye yakın yakınsar; 0,25 ms'deki 1,6·10⁻⁷, karşılaştırılan analitik formülün kendi kesme hatasıdır (büyük genlik düzeltmesinin θ⁴ terimi). Temas sert ve çok sönümlü bir yay gibidir: kutu yükü altında en çok 64 µm iç içe geçer (en kaba adımda, yay adımla yumuşadığı için), ne batar ne havada kalır. Küçük ve hızlı cisimlerde çözücü çarpışmayı kaçırmamak için adımı kendisi küçültür (sürekli çarpışma algılama); atılan cisim bu etkinin dışında kalsın diye 40 cm'liktir.

### Uzun bekleme ve yığınlar

Yavaş sürünme ve kayma ancak zamanla görünür: her adımda biraz kaybeden bir itme çözücüsü, tutması gereken eğimde kutuyu aşağı yürütür, yığını yavaş yavaş eğer. Sayılar `LongRestTests`'ten (ahşap üstünde ahşap, μs 0,50, μk 0,30):

| Ölçüm | Teori | 0,5 ms (uygulama) | 2 ms |
| --- | --- | --- | --- |
| <!--v:rest.creep-20-fine--><!--v:rest.creep-20-coarse-->20°'lik eğimdeki kutunun 30 s'de kayması | 0 | 0,000 mm | 0,000 mm |
| <!--v:rest.creep-25-fine--><!--v:rest.creep-25-coarse-->25°'lik eğimde (sınır 26,6°) | 0 | 0,000 mm | 0,000 mm |
| <!--v:rest.slide-theory--><!--v:rest.slide-fine--><!--v:rest.slide-coarse-->30°'lik eğimde kayma ivmesi | 2,356 m/s² | 2,357 m/s² | 2,361 m/s² |
| <!--v:rest.stack-fine--><!--v:rest.stack-coarse-->Yirmi bloklu yığının tepesi, 20 s (2 ms'de on blok) | 0 | 0,014 mm | 0,001 mm |
| <!--v:rest.heavy-on-light-->100 kat ağır bloğu taşıyan hafif bloğun gömülmesi | 0 | 0,00 mm | — |
| <!--v:rest.pyramid-->On beş genişlikte, her sırası alttakinin aralıklarına oturan 120 bloklu piramit: tepesinin 5 s'deki kayması / bir bloğun en çok gömülmesi | 0 / 0 | 0,000 / 0,000 mm | — |
| <!--v:rest.fourbar-swing-->Krank-sarkaç dört çubuk (zemin 200, krank 50, biyel 200, sarkaç 150 mm), bir dakikada 60 tur: sarkacın salınımı | 41,810° | 41,810° | — |
| <!--v:rest.fourbar-hinges-->… menteşelerinin açılması: ilk / son 10 s'de en çok, sonda | 0 | 0,00 / 0,00 / 0,000 mm | — |
| <!--v:rest.gears-minute-->Yük altında bir dakika dönen on dişli (20 ve 40 diş): sonuncunun açısının orandan sapması, ilk / son 10 s'de en çok | 0 | 0,0 / 0,0 mrad | — |

Yığında bloklar ikide bir 2 mm kaydırılmıştır, hiçbir arayüz simetrik değildir. Temasın yapışık mı kayıyor mu olduğuna adımın başındaki harekete bakılarak karar verilir: adımın kendi kuvvetlerinin eklediği hız (eğimde yerçekimi, bir itme) statik sürtünmenin karşılayacağı şeydir. Daha yüksek yığınların ve kaba adımların sınırı [Mekanik](../fizik/02-mekanik.md) bölümünün geçerlilik aralığında.

**Test, kaynak, koşullar ve geçerlilik:** `PhysicsSceneTests`, `ConservationTests`, `TimeStepConvergenceTests`, `LongRestTests` ve kaynak / tel / rüzgâr testleri. Referanslar analitik: fiziksel sarkacın periyodu (büyük genlik serisiyle), Newton'un çarpışma yasası, momentum, açısal momentum ve enerjinin korunumu, Euler denklemleri (ara eksen), karesel sürüklemede son hız. Koşullar: yer çekimi 9,81 m/s², uygulamanın adımı 0,5 ms (`PhysicsScene.MaxSubstep`); kütle, açı, çarpışma katsayısı ve hızlar satırlarda. Geçerlilik: [Mekanik](../fizik/02-mekanik.md) bölümünün geçerlilik aralığı.

### Modellerin geçerlilik sınırları

Bir model belli bir aralıkta sınanmıştır; dışına çıkan koşu bunu kendisi söyler. Bir temas 1 mm'den derinde ya da bir eklem 1 mm açık beşte bir saniye kalırsa koşunun günlüğüne bir kez **geçerlilik** uyarısı düşer: o bölgedeki konumlara, yüklere ve enerji defterine güvenilmez. Başsız koşuda aynı uyarı `model_limit` olayıdır ve `sim.status`'ta `model_limits` olarak durur. Bir darbe ya da başta birbirinin içine konmuş parçalar birkaç adımda dışarı itilir; uyarı yalnız çözücünün taşıyamadığı bir yükte çıkar. Her modelin kendi aralığı da aynı biçimde denetlenir; dışına çıkınca bir kez, geri girince bir kez (`model_limit_back`) söylenir:

| Model | Aralığı |
| --- | --- |
| Hava (sürükleme, kaldırma, kanatlar) | Mach 0,3'ün altı: sıkıştırılamaz |
| Sıcaklık tablolu malzemeler | tablolarının ulaştığından sıcak değil (6061-T6: özgül ısıda 327 °C, dayanımda 371 °C; çelik 1200 °C) |
| Tek sıcaklıkta tutulan katı parça | Biot sayısı h·L/k 0,1'in altında (odadan 1 K'den fazla farklıyken) |
| Adım | mekanizmanın en hızlı kipi 10 adımdan uzun |
| Esnek gövdeler | şekil değiştirme %5'in altında |
| İki ucundan tutulan esnek plakalar | sehim kalınlığının altında (üç kenarı serbest plaka uzamadan silindir gibi eğilir, ne kadar olursa olsun) |
| Sıvılar | %3'ün altında sıkışma (zayıf sıkıştırılabilir parçacıklar) |
| Bir açıklıktan geçen sıvılar (pompanın hortumu, kaynağın ağzı) | kesitte en az 4 parçacık |
| İç içe iki sıvı | birlikte çözülüyor (diverjanssız çözücü her birini ayrı çözer: birbirini itmezler) |
| Akım taşıyan kablolar | kendi alanı onu ağırlığının binde biri kadar itebilecek biçimde kendi üstüne sarılmamış (kendi alanı hesaba katılmaz) |
| Kanat kesitleri | veter Reynolds sayısı 20 000'in üstünde (2 m/s'den hızlı uçarken) |
| MOSFET'ler | drain-source gerilimi ve drain akımı anma değerlerinin içinde (modelin uydurulduğu güvenli çalışma alanı) |

Her çözücünün kendi hatası koşu boyunca `sim.accuracy` ile okunur.

Katı temaslarda kütle oranı (`ModelLimitTests`): 5 cm'lik, 1 kg'lık kutu kendisinden hafif bir kutunun üstünde, 1 s:

| Alttaki / üstteki kütle | En derin temas | Uyarı |
| --- | --- | --- |
| <!--v:limit.mass-ratio-1-->1 : 1 | 0,005 mm | yok |
| <!--v:limit.mass-ratio-10-->1 : 10 | 0,001 mm | yok |
| <!--v:limit.mass-ratio-100-->1 : 100 | 0,001 mm | yok |
| <!--v:limit.mass-ratio-1000-->1 : 1000 | 0,001 mm | yok |
| <!--v:limit.mass-ratio-10000-->1 : 10 000 | 0,002 mm | yok |

Hafif cismin iki yanındaki temaslar tek sistem olarak çözülür ([Mekanik](../fizik/02-mekanik.md)): yük her oranda hafif cismin içinden zemine taşınır. Ardışık çözümde 1 : 1000'de 5,6 mm, 1 : 10 000'de 43 mm gömülüyordu. Eklem zincirleri de tek sistem çözüldüğü için hafif halkalardan asılı ağır yükte sınır yoktur. 44 hazır dünyadan yalnız Z ekseni uyarı verir: taşıyıcısı vida milinin üstüne 1,2 mm basar, milin yatağı 1,5 mm açılır.

Başsız kamera (`ModelLimitTests`, `ApiVisionTests`): ışın izleyerek çizer: malzemelerin renk ve deseninde, dünyanın kendi zemininin üstünde, güneş ve gökyüzü altında, yansıma, cam ve dünyanın lambalarıyla, parçaları uygulamanın modelleriyle; `style: flat` ile düz renk ve tek ışıkla. Ölçülen (`RealLookTests`): güneşten 30, 45, 60 ve 75° döndürülen mat yüz ışığının 0,865, 0,705, 0,499 ve 0,259'unu veriyor (kosinüs: 0,866, 0,707, 0,500, 0,259), gölgeyi yapanın 0,5 m ötesinde gölgenin kenarı 4,6 mm geniş (güneşin 0,53°'si: 4,6 mm), cam bloğun arkasından göğün %98'i geliyor ve hiçbir yüzey aldığından fazla ışık vermiyor. Gün ışığı, dünyanın açık zemindeki ışık düzeyidir (verilmediyse 400 lx), oda ışığıyla kısılır; lambalar ışık algılayıcılarının aldığı huzmelerle aydınlatır: karanlık zeminin 0,5 m üstündeki 800 lm'lik ampul, 0,3 m ötedeki zemine gün ışığının 0,412'si kadar ışık veriyor (160 lx'i: 0,401), uzaklaştıkça %7 içinde cos³θ ile azalıyor; LED'li ve ampullü karanlık odada ampulün 6 cm yanındaki zemin uzaktakinin 2,631 katı parlak (39 lx'i ve odanın 24'üyle: 2,633). 1 m yükseklikten 73° eğik bakan 320 × 240 nokta bulutunun zemine uzaklığı en çok 0,000 mm'dir (1,5 m'ye kadar), bir kare 24 ms sürer.

Katı işlemler (`SolidOperationTests`): eğik ve üst üste binen rastgele gövdelerin (kutu, silindir, küre, halka, kama, boru, koni) birleşimi, farkı ve kesişimi kapalı çıkıyor, hacimleri birbirini tutuyor (A + B = birleşim + kesişim) ve rastgele noktalar iki gövdeye göre nerede olmaları gerekiyorsa orada. 3000 çiftin beşinde sonuç açık sayılıyor (çoğu bir çizgi boyunca kendine değiyor); hacimleri doğru. Delinen bir plakada kendi 8 köşesi ve deliklerin çemberlerinden başka köşe kalmıyor; göbek, cep ve delikten önce de sonra da aynı kenara yapılan yuvarlatma aynı hacmi alıyor (1 mm³'ün milyonda biri içinde). En büyük hacim farkı milyonda 7: köşeler 1 µm içinde birleştirilir.

Serbest uçuşta yarı örtük Euler adımı enerjiyi saniyede ½·m·g²·h kadar geride bırakır (0,5 ms'de kilogram başına 24 mJ/s); yumuşak sekmeler bunu geri kazandırmaz, bu yüzden 25 mm'den düşen tek bir 1 kg'lık kutu enerji defterinde %1,8 açık bırakır. Bu, temasların değil tümleştiricinin payıdır.

Hızlı dönen bir rotor, dinamik dengesizse, miline göre yuvarlak değilse ya da milinde eğikse, dönen yatak yükünü serbest bir çerçeveye aktarmaz: çerçeve onunla sarsılmaz ve açısal momentum bir turda ortalaması sıfır salınır (2000 rad/s'de 1° eğik 0,3 kg'lık diskte ±%0,9, iki kanatlı pervanede ±%0,1). Sabit bir menteşede tamdır: 1° eğik disk enerjisini %0,0000 korur (`UnbalancedRotorTests`).

Esnek levhaların ve yüksek yığınların sınırları [Esnek gövdeler](../fizik/08-esnek-govdeler.md) ve yukarıdaki yığın tablosundadır.

### Bir milimetreden otuz metreye

Her L boyunda aynı dört ölçüm, uygulamanın adımında (1 ms, 0,5 ms alt adım): 10° bırakılan L boyunda sarkaç, ahşapta √(gL) ile kayan L kenarlı kutu, 20° eğimde 3 s tutulan aynı kutu, çeliğe L yükseklikten bırakılan L/10 yarıçaplı çelik bilye (`ScaleTests`).

| L | Sarkaç periyodu (2π√(L/g)·(1 + θ²/16)) | Kayma (v²/2μg'nin) | 20°'de sürünme | Sekme (e² = 0,846'nın) |
| --- | --- | --- | --- | --- |
| <!--v:scale.1mm-->1 mm | −%0,002 | %98,42 | 0 | 0,840 |
| <!--v:scale.1mm-fine-->1 mm, 0,1 ms'de | +%0,008 | %99,57 | 0 | 0,843 |
| <!--v:scale.1cm-->1 cm | +%0,007 | %99,52 | 0 | 0,831 |
| <!--v:scale.10cm-->10 cm | +%0,008 | %99,85 | 0 | 0,846 |
| <!--v:scale.1m-->1 m | +%0,008 | %99,95 | 0 | 0,845 |
| <!--v:scale.10m-->10 m | +%0,008 | %99,99 | 0 | 0,846 |
| <!--v:scale.30m-->30 m | +%0,008 | %99,99 | 0 | 0,846 |

Adımın bıraktığı hata, hareket boyuna göre hızlandıkça büyür: sarkacın periyodunda (ω·h)², sekmede yerçekiminin bir alt adımda eklediğinin çarpma hızına oranı, g·h / v (1 ms'de bir milimetre: −%7; 0,1 ms'de: −%1). Sınırlar çözücünün mutlak eşikleri: bir temas 5 mm/s'nin altında yapışır (milimetrelik kutu %1,6 erken durur), 0,1 m/s'nin altındaki çarpma bir iniştir, bu yüzden yarım milimetreden az düşen bilye sekmez.

## 2. Gerilme analizi (FEM, ikinci derece T10 elemanlar)

| Ölçüm | Teori | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:fem.cantilever-tip-->Konsol uç sehimi (Timoshenko) | 0,20156 mm | 0,19993 mm | −0,00163 mm | −0,81 % | −3 / +2 % |
| <!--v:fem.tension-stress-->Çekme çubuğu (çelik, 100 × 10 × 10 mm, 1 kN): orta kesitte gerilme F/A | 10,000 MPa | 10,000 MPa | 0 MPa | ≈0 % | ±2 % |
| <!--v:fem.plastic-set-->Aynı çubuk akmasının 1,5 katına çekilip bırakılınca (250 MPa, pekleşme H 755 MPa): kalıcı uzaması (σ − σy)/H·L | 16562,50 µm | 16562,50 µm | 0 µm | ≈0 % | ±%1 |
| <!--v:fem.springback-->100 × 10 × 10 mm çelik çubuk ilk akmasının 1,4 katı uç momentleriyle bükülüp bırakılınca: kalan eğriliği (kiriş teorisi, elastik–tam plastik: κy·c/ye − M/EI) | 0,214 1/m | 0,213 1/m | −0,002 1/m | −0,7 % | ±%4 |
| <!--v:fem.measured-curve-->Ölçülmüş gerilme–şekil değiştirme eğrisi olan çelik çubuk (akma 250 MPa, tepe 410 MPa) 360 MPa'ya çekilince: şekil değiştirmesi eğrinin oradaki gerçek şekil değiştirmesine karşı; σ/E dışında hepsini tutar | 1,3651 % | 1,3651 % | 0 % | ≈0 % | ±2 % |
| <!--v:fem.tension-stretch-->Aynı, uç uzaması F·L/(E·A) | 5,0000 µm | 4,9848 µm | −0,0152 µm | −0,30 % | −3 / +1 % |
| <!--v:fem.cantilever-root-->Konsol kök gerilmesi | 60,00 MPa | 60,06 MPa | +0,06 MPa | +0,11 % | ±5 % |
| <!--v:fem.cantilever-quarter-->Konsolda σxx (L/4) | 45,00 MPa | 45,06 MPa | +0,06 MPa | +0,14 % | ±5 % |
| <!--v:fem.beam-element-->Kiriş elemanı uç sehimi ve kök gerilmesi | 0,2000 mm / 60 MPa | aynı | — | 0 % | ±0,01 % / ±0,1 % |
| <!--v:fem.kt-->Delikli plaka gerilme yığılması Kt (Peterson, sonlu genişlik), 0,8 / 0,83 / 1,2 mm hücre | 3,133 | 3,139 / 3,113 / 3,085 | +0,006 / −0,020 / −0,048 | +0,2 / −0,6 / −1,5 % | ±%3 |
| <!--v:fem.regular-tet-->Ağ kalitesi, düzgün dörtyüzlü: en-boy oranı / ölçekli Jacobian | 1 / 1 | 1,000 / 1,000 | 0 | ≈0 % | ±10⁻⁹ |
| <!--v:fem.round-meshes-->Yuvarlak ve delikli parçaların ağı (65 × 26 mm tekerlek, Ø40 mm küre, delikli plaka): kötü biçimli eleman; en düşük ölçekli Jacobian | 0 | 0 / 0 / 0; 0,21 / 0,10 / 0,16 | — | — | 0 eleman; > 0 (düzeltmeden önce 42 / 171 / 0 eleman, en düşük 0,05) |
| <!--v:fem.relief-->Serbest ivmelenen çubuk (atalet dengesi), orta gerilme | 250,00 kPa | 250,00 kPa | 0 kPa | ≈0 % | ±10 % |
| <!--v:fem.pressed-block-->İki yüz arasında sıkışan 50 mm çelik blok, köşe temaslarıyla 1 kN: gerilme her yerde F/A | 0,4000 MPa | 0,4000 MPa | 0 MPa | ≈0 % | ±0,1 % |
| <!--v:fem.three-edges-->İki kenara oturan çelik çubuk (200 × 20 × 10 mm, açıklık 180), ortasından bir kenarla 100 N: karşı yüzde 3FL/(2bh²) | 13,50 MPa | 13,18 MPa | −0,32 MPa | −2,4 % | −5 / +1 % |
| <!--v:fem.blow-0.3-->Serbest çelik çubuğun (300 × 10 × 10 mm) ortasına 1 kN yarım sinüs darbe, ilk eğilme periyodunun 0,3 katı süreyle: karşı yüzün en büyük gerilmesi (Euler–Bernoulli kipleri; aynı yük dursaydı 225 MPa) | 179,1 MPa | 171,7 MPa | −7,4 MPa | −4,15 % | ±5 % |
| <!--v:fem.blow-0.8-->Serbest çelik çubuğun (300 × 10 × 10 mm) ortasına 1 kN yarım sinüs darbe, ilk eğilme periyodunun 0,8 katı süreyle: karşı yüzün en büyük gerilmesi (Euler–Bernoulli kipleri; aynı yük dursaydı 225 MPa) | 321,8 MPa | 317,1 MPa | −4,7 MPa | −1,46 % | ±5 % |
| <!--v:fem.blow-2.5-->Serbest çelik çubuğun (300 × 10 × 10 mm) ortasına 1 kN yarım sinüs darbe, ilk eğilme periyodunun 2,5 katı süreyle: karşı yüzün en büyük gerilmesi (Euler–Bernoulli kipleri; aynı yük dursaydı 225 MPa) | 230,5 MPa | 224,0 MPa | −6,5 MPa | −2,83 % | ±5 % |
| <!--v:fem.blow-soft-->Orta yerinden 2·10⁵ N/m'lik bir kenara 2 m/s ile inen serbest çelik çubuk (300 × 20 × 6 mm): karşı yüzün en büyük gerilmesi (yay üstünde kiriş kipleri; esnemese 149 MPa) | 168,8 MPa | 164,7 MPa | −4,1 MPa | −2,40 % | ±7 % |
| <!--v:fem.blow-hard-->Orta yerinden 2·10⁶ N/m'lik bir kenara 2 m/s ile inen serbest çelik çubuk (300 × 20 × 6 mm): karşı yüzün en büyük gerilmesi (yay üstünde kiriş kipleri; esnemese 470 MPa) | 216,4 MPa | 213,3 MPa | −3,0 MPa | −1,41 % | ±7 % |
| <!--v:fem.blow-joined-->Ortasından kaynakla birleşik iki yarım çelik çubuk (birlikte 300 × 20 × 6 mm), dörtte birinden 2 m/s ile 10⁶ N/m'lik kenara iniyor: darbenin karşı yüzündeki gerilme, tek parça çubuğunkine göre | 133,5 MPa | 136,0 MPa | +2,5 MPa | +1,88 % | ±7 % |
| <!--v:fracture.strip-ball-->İki kenara oturan cam şerit (240 × 40 × 4 mm), ortasına 1,65 m/s ile 33 g çelik bilye: canlı kırılmanın gördüğü en büyük gerilme (serbest kipler, bilye ve iki kenar tek yönlü yay) | 56,3 MPa | 52,5 MPa | −3,8 MPa | −6,69 % | −8 / +5 % |
| <!--v:fracture.landing-block-->Yere inen çelik bloğa tutturulmuş cam çubuk (200 × 6 × 6 mm): kökünden koptuğu iniş hızı (ankastre çubuğun kipleri, bloğun duruşu altında) | 1,68 m/s | 1,73 m/s | +0,05 m/s | +2,74 % | ±6 % |
| <!--v:fracture.board-->Bir kenarından tutulu devre kartı (80 × 30 × 1,6 mm), öbür kenarına artan kuvvet: kırıldığı yük, FR-4 çubuğun b·h²·σ/6 momentinden | 53,3 N | 53,4 N | 0 N | +0,07 % | ±%5 |
| <!--v:fracture.worn-->Bir ucu tutulu alüminyum çubuk (200 × 10 × 12 mm), ucu 25 Hz ile kökünde dayanımının ±0,85'ine dek iki yana itiliyor: koptuğu çevrim (S–N doğrusu) | 1646 | 1700 | +55 | +3,3 % | ±%10 |
| <!--v:fracture.worn-pulled-->Aynı çubuk, dayanımının 0,35'i duran çekme üstünde ±0,45'i: koptuğu çevrim (S–N doğrusunda Goodman doğrusu) | 9848 | 10252 | +404 | +4,1 % | ±%10 |
| <!--v:fracture.warm-->Bir ucu tutulu PLA çubuk (200 × 10 × 12 mm) 55 °C'de, ucu gittikçe daha sert itiliyor: kırıldığı yük (kalan dayanımıyla b·h²·σ/4) | 70,9 N | 69,7 N | −1,2 N | −1,7 % | ±%3 |
| <!--v:fracture.burst-->200 mm uzunluğunda serbest çelik çubuk gittikçe hızlı dönüyor: dağıldığı hız (ortasında ρ·ω²·R²/2) | 28920 rpm | 29065 rpm | +145 rpm | +0,5 % | ±%2 |
| <!--v:fracture.bend-aluminium-->Bir ucu tutulu alüminyum çubuk (200 × 10 × 12 mm), ucundan akmaya başladığı momentin 1,6 katına itilip bırakılıyor: üstünde kalan eğilme (katmanları tek tek toplanarak, ∫κ_p dx) | 7,28° | 7,27° | −0,01° | −0,1 % | ±%15 |
| <!--v:fracture.bend-steel-->Aynısı S235 çeliğinden, 1,65 katına | 6,82° | 6,83° | +0,02° | +0,2 % | ±%15 |
| <!--v:fracture.section-askew-->10 × 20 mm kesit, zayıf yönünden 18° kaçık momentte akıyor: M₁/M₁₀ + ¾·(M₂/M₂₀)² | 1,000 | 0,998 | −0,002 | −0,2 % | ±%1,5 |
| <!--v:fracture.bend-cracked-->4 mm çelik tel çatlayana dek ileri geri bükülüyor: çevrimlerinin birim şekil ömrü doğrusundan düşülen payları toplamı (Miner) | 1,00 | 1,00 | 0 | ≈0 % | ±%10 |
| <!--v:fracture.bent-stress-->Aktığı momentin 1,65 katıyla bükülmüş çelik çubuğun eğik hâlinde çözülen gerilmesi, üstündeki yük sürerken yarı yolda (kalan kolun M/S'si) | 192,4 MPa | 194,4 MPa | +2,0 MPa | +1,0 % | ±%7 |
| <!--v:fracture.layers-pulled-->PLA çubuk (100 × 10 × 12 mm), katmanları boyuna dik, gittikçe daha sert çekiliyor: katmanlarının arasından ayrıldığı yük (dayanımının yarısı × kesit) | 3300 N | 3302 N | +2 N | +0,07 % | ±%1,5 |
| <!--v:fracture.layers-askew-->Aynısı, katmanları 45° eğik: açılma ve kayma payları birlikte, b·h/(c·√(c²/Z² + s²/S²)) | 4667 N | 4670 N | +4 N | +0,07 % | ±%1,5 |
| <!--v:fracture.layers-infill-->Aynısı katmanları dik ve %20 dolu (duvarlarla 0,48'i dolu) | 1584 N | 1585 N | +1 N | +0,07 % | ±%1,5 |
| <!--v:fracture.layers-upright-->Bir ucu tutulu, dik basılmış PLA çubuk (120 × 10 × 12 mm), ucuna artan kuvvet: b·h²·Z/6 momentinde koptuğu yük | 57,9 N | 57,4 N | −0,4 N | −0,8 % | ±%4 |
| <!--v:fracture.grain-pulled-->Lifine dik çekilen çam çubuk (100 × 10 × 12 mm): yarıldığı yük (2,9 MPa × kesit) | 348 N | 348 N | 0 N | +0,07 % | ±%1,5 |
| <!--v:fracture.grain-split-->Bir ucu tutulu kısa çam çubuk (32 × 10 × 20 mm), ucuna artan kuvvet: lifi boyunca yarıldığı yük (1,5·F/(b·h) = 7,8 MPa) | 1040 N | 1041 N | +1 N | +0,07 % | ±%4 |
| <!--v:fracture.glue-hung-->Epoksiyle 1 cm² yüzünden tavana asılı ağırlık, yüzün yarısı yapışmış: bıraktığı ağırlık (15 MPa × 0,5 cm²) | 750 N | 748 N | −2 N | −0,3 % | ±%3 |
| <!--v:fracture.glue-on-wood-->Aynısı çam kirişe, lifine dik: çamdan ayrıldığı ağırlık (2,9 MPa × 0,5 cm²) | 145 N | 145 N | 0 N | −0,3 % | ±%5 |
| <!--v:fracture.glue-lever-->Ucundan yüklenen tok yapıştırıcı yüzü (20 × 30 mm): taşıdığı en büyük moment (yüz azar azar döndürülerek) | 29,22 N·m | 29,23 N·m | +0,01 N·m | +0,04 % | ±%2 |
| <!--v:fracture.glue-blow-->Bantla tutulan 100 g'lık parçaya 1 ms'lik vuruş: koptuğu vuruşun enerjisi (kopma enerjisi × alan; vururken bandın tuttuğu da üstüne biner) | 0,780 J | 0,902 J | +0,122 J | +15,7 % | −%3 … +%20 |
| <!--v:fracture.concrete-pulled-->40 × 40 × 150 mm beton (C25/30) direk, başından artan kuvvetle çekiliyor: koptuğu yük (2,6 MPa × kesit) | 4,16 kN | 4,16 kN | 0 kN | +0,07 % | ±%1,5 |
| <!--v:fracture.concrete-pressed-->Aynı direk, başından bastırılıyor: ezildiği yük (25 MPa × kesit) | 40,00 kN | 40,03 kN | +0,03 kN | +0,07 % | ±%1,5 |
| <!--v:fracture.cracked-section-->20 × 50 mm kesitin kenarında derinliğinin 0,3'ü kadar çatlak (K_c 1 MPa·√m), çatlağı açan yönde eğiliyor: çatlağın ilerlediği moment (Tada, K = K_c) | 34,97 N·m | 34,97 N·m | 0 N·m | ≈0 % | ±%0,1 |
| <!--v:fracture.split-stops-->MDF çubuk (40 × 6 × 60 mm, katmanları yatık), üst yüzünde ortadan 15 mm yanda büyüyen basma: açan yükün üç katında katmanların arasındaki yarığın durduğu yer (q·(1,8 − 1,6·s) − 0,8·q = (1 − s)²) | 23,6 mm | 23,5 mm | 0 mm | −0,2 % | ±0,8 mm |
| <!--v:fracture.piece-pulled-->20 × 20 × 200 mm cam direğin kırıldıktan sonra kalan dörtte biri artan kuvvetle çekiliyor: koptuğu yük (45 MPa × 0,25^(−1/7) × kesit) | 21,94 kN | 21,96 kN | +0,02 kN | +0,07 % | ±%1,5 |
| <!--v:fem.concrete-pressed-->Tasarım sayfasının analizinde bastırılan beton çubuğun (kesiti 1 cm²) taşıdığı yük: yük × emniyet katsayısı (25 MPa × kesit) | 2,500 kN | 2,500 kN | 0 kN | ≈0 % | ±%0,01 |
| <!--v:fem.sharp-corner-->Keskin iç köşe (90°): eleman yarılandıkça tepe gerilmenin değişimi, 1 − 2^−0,4555 (Williams) | 27,1 % | 27,0 % | 0 % | −0,1 % | ±2 puan |
| <!--v:fem.thermal-bar-->İki ucu tutulmuş çelik çubuk 50 K ısınınca (100 × 10 × 10 mm): boyuna gerilme −E·∫α dT (α EN 1993-1-2'ye göre sıcaklıkla artar) | −121,97 MPa | −121,97 MPa | 0 MPa | ≈0 % | ±0,1 % |
| <!--v:fem.thermal-plate-->Bir yüzü 20 K sıcak serbest alüminyum plaka (2 mm): gerilmesiz eğrilik α·ΔT/h | 0,2300 1/m | 0,2300 1/m | 0 1/m | ≈0 % | ±1 % |
| <!--v:fem.bimetal-->Invar–pirinç şerit (1 + 1 mm) 100 K ısınınca: eğrilik (Timoshenko 1925) | 1,398 1/m | 1,400 1/m | +0,003 1/m | +0,19 % | ±3 % |
| <!--v:fem.fin-->Alüminyum kanatçık (100 × 4 × 4 mm, kök 100 °C, h 25 W/m²K): uç sıcaklığı, cosh profili | 63,32 °C | 63,33 °C | +0,01 °C | +0,010 % | ±0,3 °C |
| <!--v:mat.al-yield-200-->6061-T6 akma dayanımı 200 °C'de (ASM, 10 000 saat; 149 ile 204 °C arası doğrusal) | 111,1 MPa | 111,1 MPa | 0 MPa | ≈0 % | ±0,1 % |
| <!--v:mat.pla-warm-beam-->PLA konsolun 50 °C'deki sehiminin 20 °C'dekine oranı: E(20)/E(50) | 1,2003 × | 1,2003 × | 0 × | ≈0 % | ±0,1 % |
| <!--v:mat.steel-kirchhoff-->Uçları 20 ve 600 °C çelik çubuğun ortası, k(T) EN 1993-1-2 (Kirchhoff dönüşümü) | 278,32 °C | 278,33 °C | +0,01 °C | +0,002 % | ±0,2 °C |
| <!--v:mat.fit-e-->Ölçülmüş çekme eğrisinden elastisite modülü: Ramberg–Osgood eğrisi, 6061-T6'nın tipik değerleri (n = 17), malzeme editörünün uydurması | 68,9 GPa | 68,6 GPa | −0,3 GPa | −0,4 % | ±1 % |
| <!--v:mat.fit-yield-->Aynı eğriden %0,2 ötelemeli akma dayanımı | 276,00 MPa | 275,95 MPa | −0,05 MPa | ≈0 % | ±2 % |
| <!--v:fem.adaptive-kt-->Delikli plaka (çeyrek, 3 mm hücre) hata tahminiyle inceltilerek, 3 tur: Kt Peterson'a karşı; tahmini hata %4,97 → 0,67 → 0,24 | 3,133 | 1,841 → 3,017 → 3,151 | +0,018 | +0,6 % | ±3 % |
| <!--v:fem.symmetry-->Desteğin üstünde ortasından bastırılan plaka: simetri düzlemli yarısı bütününe karşı, yükün altındaki çökme | −8,0124 µm | −8,0123 µm | +0,0001 µm | ≈0 % | ±0,5 % |
| <!--v:fem.moved-bar-->100 × 10 × 10 mm çelik çubuğun ucu 0,05 mm çekilir (yük yok): uçta gereken kuvvet, E·A·δ/L | 10000,0 N | 10000,0 N | 0 N | ≈0 % | ±%0,1 |
| <!--v:fem.moved-tip-->Aynı çubuk konsol, ucu 0,2 mm aşağı götürülür: gereken kuvvet, δ/(L³/3EI + L/κGA) | 99,2 N | 100,0 N | +0,8 N | +0,76 % | ±%2 |
| <!--v:fem.support-->10⁹ N/m³ destek üstünde 20 × 20 × 10 mm çelik blok, üstünde 1 MPa: üstünün oturması p/k + p·H/E | −1000,050 µm | −1000,050 µm | 0 µm | ≈0 % | ±1 % |
| <!--v:fem.bolt-->12 × 12 mm kovana yapışık 4 × 4 mm çelik cıvata, 2 kN'a sıkılmış, uçları 1 kN ile ayrılmaya çekiliyor: cıvatanın çekişten payı, P·Ab/(Ab + Am) | 111,1 N | 111,1 N | 0 N | ≈0 % | ±5 % |
| <!--v:fem.part-reference-->Parça düzenleyicinin statik analizi: konsol uç sehimi (yüz seçimiyle sabitleme ve kuvvet, 2,5 mm eleman; analizin referans çözümü) | 0,2015 mm | 0,2006 mm | −0,0009 mm | −0,5 % | ±5 % |
| <!--v:fem.modal-1-->Doğal frekans: 200 × 10 × 10 mm çelik konsol, 1. eğilme (Euler–Bernoulli, βL = 1,8751) | 203,8 Hz | 204,1 Hz | +0,3 Hz | +0,14 % | ±2 % |
| <!--v:fem.modal-2-->Aynı konsol, 2. eğilme (βL = 4,6941; kayma ve dönme ataleti düşürür) | 1277,5 Hz | 1264,8 Hz | −12,7 Hz | −1,0 % | −4 / +2 % |
| <!--v:fem.buckling-1-->Burkulma: 200 × 10 × 10 mm çelik kolon, bir ucu tutulu, öbür ucundan ekseni boyunca itilen (Euler, π²EI/(4L²)) | 10281 N | 10294 N | +13 N | +0,13 % | −2 / +1 % |
| <!--v:fem.fibres-askew-->Lifi çekme yönüne 45° duran çam blok: esneklik modülü (1/E = c⁴/E∥ + s⁴/E⊥ + s²c²(1/G − 2ν/E∥)) | 1,3557 GPa | 1,3557 GPa | 0 GPa | ≈0 % | ±10⁻⁶ |
| <!--v:fem.wood-across-->Bir ucu ankastre, lifi enine duran çam çıta: uç sehimi (Timoshenko kirişi, E⊥ ile) | 6,025 mm | 6,010 mm | −0,015 mm | −0,26 % | ±%3 |
| <!--v:fem.mdf-through-->Kalınlığı boyunca çekilen MDF blok: esneklik modülü (düzlemindekinin 0,027'si) | 94,50 MPa | 94,50 MPa | 0 MPa | ≈0 % | ±10⁻⁶ |
| <!--v:fem.plywood-askew-->Kendi düzleminde, katlarının lifine 45° eğik çekilen kontrplak: esneklik modülü (4/(2/E + 1/G − 2ν/E)) | 2,0742 GPa | 2,0742 GPa | 0 GPa | ≈0 % | ±10⁻⁶ |
| <!--v:fem.plywood-slides-->Bir ucu ankastre kısa kalın kontrplak (90 × 30 × 18 mm), ucunda 100 N: uç sehimi (P·L³/(3·E·I) + 1,2·P·L/(G·A), %35'i katların kayması) | 0,3220 mm | 0,3197 mm | −0,0022 mm | −0,69 % | ±%3 |
| <!--v:fem.large-bend-->Büyük sehim: ucunda 2·EI/L² ölü yük taşıyan 200 × 5 × 5 mm çelik konsolun ucunun inişi (elastika) | 98,69 mm | 98,45 mm | −0,25 mm | −0,2 % | ±%2 |
| <!--v:fem.postbuckling-->Burkulma sonrası: aynı çubuk ekseni boyunca Euler yükünün 1,2 katına itilince ucunun yana sehimi (burkulma sonrası elastika) | 129,8 mm | 128,2 mm | −1,6 mm | −1,2 % | ±%2 |
| <!--v:fem.hertz-->Temas: 1,5 mm temas yarıçapı için katı düzleme bastırılan çelik kürenin (R 10 mm) tepe basıncı (Hertz; ağ altında 0,15 mm'ye ikiye bölünerek inceltildi) | 20,99 GPa | 20,94 GPa | −0,05 GPa | −0,2 % | ±%5 |
| <!--v:fem.modal-free-->Aynı çubuk serbest-serbest, 1. eğilme (βL = 4,7300; altı rijit kip ayrıldı) | 1297,1 Hz | 1285,8 Hz | −11,3 Hz | −0,9 % | −3 / +2 % |
| <!--v:fem.modal-ball-->Serbest çelik kürenin (çap 20 mm) ilk titreşimi: Lamb'in burulma kipi, 2,501·√(G/ρ)/a | 125,08 kHz | 124,55 kHz | −0,54 kHz | −0,43 % | −%1 / +%2 |
| <!--v:fem.ring-oval-->Serbest cam halkanın (Ø70, cidar 2,5, boy 10 mm) oval titreşimi: cidarın eğilmesi, (t/R²)·√(E/12ρ)·6/√5/2π | 1432 Hz | 1437 Hz | +5 Hz | +0,35 % | ±%3 |
| <!--v:fem.oscillator-->Dinamik analiz: adımlar arasında doğrusal yükle adımlanan bir kipin osilatörü (ani yük ζ = 0 / 5 / 30 %, rampa), periyotta yedi adım: en büyük hata | 0 | p/k'nın 1·10⁻¹⁴ katı | — | — | 10⁻⁹ |
| <!--v:fem.frf-->200 × 10 × 10 mm konsol ucundan sallanıyor (ζ = %2): f1/1000'de; tepede; yarım güç bandı | statik sehim; f1'de 0,9707/(2ζ) = 24,27 × statik; 2ζ = 0,040 | 1,0000 ×; 204,07 Hz'de 24,27 × (f1 204,12); 0,0403 | — | 0,00 / 0 / +0,7 % | ±0,1 / ±3 / ±5 % |
| <!--v:fem.sudden-load-->Aynı konsolun uç yükü bir anda konuyor: sönümsüz tepe; sönümlü (ζ = %5) 25 periyot sonra | 2 × statik; statik | 1,982 ×; 0,9996 × | — | −0,9 %; −0,04 % | 1,95–2,02; ±0,5 % |
| <!--v:fem.shaft-life-->Yorulma: iki yatak arasında ortasından 560 N yüklenen Ø10 × 200 mm çelik mil saniyede 50 tur dönerken (yükü saniyede 200 kez okunur) 1 s'lik koşunun kaç kez tekrarlanabileceği: her tur ±32·M/(π·d³) = 285 MPa'lık bir döngü | 148 | 148 | −1 | −0,50 % | ±30 % |
| <!--v:an.contact-impulse-->Render kaydı: 0,5 m'den bırakılıp 1,5 s sonra duran 1 kg kutunun temaslarının toplam itmesi, m·g·t (Hızlı ve Hassas, saniyede 100–2000 örnek: en sapanı) | 14,71 N·s | 14,70 N·s | −0,01 N·s | −0,08 % | ±2 % |
| <!--v:an.shake-->Titreşim spektrumu: 1 N'luk 430 Hz kuvvetle sallanan 0,2 kg kütle (kayıt saniyede 200 örnek): tepenin frekansı | 430,0 Hz | 430,0 Hz | 0 Hz | ≈0 % | ±1 Hz |
| <!--v:fem.rainflow-->Yorulma: rainflow sayımı, ASTM E1049-85 örnek geçmişi (−2, 1, −3, 5, −1, 3, −4, 4, −2) | aralık 3/4/6/8/9: 0,5/1,5/0,5/1/0,5 döngü | aynı | 0 | 0 | tam eşleşme |
| <!--v:fem.pressure-->Aynı çalışmada düzgün basınçlı konsol (10 kPa, alüminyum) | 21,74 µm | 21,74 µm | 0 µm | ≈0 % | −10 / +20 % |
| <!--v:fem.load-transfer-->Duvara kaynaklı 200 × 20 × 5 mm çelik konsol, ucunda kaynaklı 0,5 kg; render'ın fizikten kaydettiği kaynak kuvveti ve momentiyle: kaynağın taşıdığı / kökteki gerilme (T10; kiriş) | 6,445 N / 14,21 MPa | 6,445 N / 13,99; 14,21 MPa | 0 / −0,22; 0 MPa | 0 / −1,5 %; 0 % | ±2 % / ±10 %; ±2 % |

**Test, kaynak, koşullar ve geçerlilik:** `FemValidationTests`, `PartStudyTests`, `GridConvergenceTests`, `DynamicAnalysisTests`. Referanslar: kiriş teorisi (Euler–Bernoulli ve Timoshenko), F/A ve F·L/(E·A), sonlu genişlikte delikli plaka için Peterson'un gerilme yığılması tabloları, ivmelenen çubukta atalet dengesi. Koşullar: malzeme, boyut ve yük satırlarda; ikinci derece T10 elemanlar. Geçerlilik: doğrusal elastik malzeme ve küçük yer değiştirme; akmanın ötesi ve burkulma bu tablonun dışında.

**Ağ iyileştirme ve sınır koşulları** (`AdaptiveFem`, `ElasticModel.ErrorEstimate`, `AddPressure`, `AddSupport`, `Symmetry`). Hata Zienkiewicz ve Zhu'ya göre tahmin edilir: düğümlerin ortalanmış gerilmesi her elemanın kendisininkine karşı, enerji normunda, eleman eleman ve bütünün payı olarak. Izgara bölgelerle inceltilir: elle seçilmiş bir kutu ya da hatası en büyüğün yarısını geçen her elemanın çevresinde, yarı boyuna kesilen bir kutu. Hücreler kutu, dörtyüzlüler uyumlu kalır; kesim o çizgiler boyunca parçanın içinden geçer. Turlar pay hedefin altına inene dek sürer. Yüzlere basınç, esnek destek (metrekare başına yay, bir yönde ya da her yönde) ve simetri düzlemi (eksen boyunca tutulur, eğikse sert destek) verilir. Bir noktadaki kuvvet ve moment çevresindeki yüzeye yayılır. Cıvatanın ön yükü (`AddBolt`, `TightenBolts`) gövdesinin elemanlarında eksen boyunca bir kısalma şekil değiştirmesidir; gövde sıktığı parçalara karşı ön yükü taşıyacak biçimde bulunur. Dış yük sonra bağlantının kendi rijitliklerine göre paylaşılır. Her elemanın kalitesi (en-boy oranı, ölçekli Jacobian, eğri elemanın Jacobian oranı) sonucun notlarındadır.

**Plastisite** (`ElasticModel.SolvePlastic`): malzemenin akma, çekme dayanımı ve uzamasından doğrusal izotropik pekleşmeli J2 (von Mises) plastisitesi. Her Gauss noktasında gerilme radyal dönüşle bulunur; her yük artımının dengesi tutarlı teğeti üstünde Newton yöntemiyle (Simo ve Taylor). Adım adım yüklenir, aynı adımlarla bırakılır; kalıcı yer değiştirme, eşdeğer plastik şekil değiştirme ve plastik iş raporlanır. Ölçülmüş bir eğrisi varsa (`StructuralMaterial.StressStrain`, malzeme düzenleyicinin) o eğri boyunca pekleşir: akmasından sonraki gerçek noktaları, plastik şekil değiştirmeye karşı gerçek gerilme; radyal dönüş onun üstünde Newton yöntemiyle. Küçük şekil değiştirmeler. Akmasının altında çekilen çubuk hiçbir şey tutmaz; 1,5 katında boyunun tam (σ − σy)/H'sini tutar, 20 adımında 44 yinelemede. Dünyada esnek gövdenin plastik mafsalları da işlerini sayar: plastik momentinin ötesinde bükülen çelik cetvel 1,11 J aldı, Mp × kalıcı/L 1,03 J.

## 3. Isı

| Ölçüm | Teori | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:heat.conduction-->1B geçici iletim (Fourier serisi), en büyük hata | — | 0,0174 K / 80 K | — | %0,02 | 0,1 K |
| <!--v:heat.plate-->Isıtılan plakanın konveksiyon enerji dengesi | 18,797 K | 18,798 K | +0,001 K | +0,004 % | ±2 % |
| <!--v:heat.plate-source-->Plakanın 5 mm'lik bir yerine verilen 0,5 W (1,6 mm, 17 W/m·K, iki yüzünde 10 W/m²K), 15 mm ötedeki ısınma: sonsuz levhada Q·K₀(m·r)/(2π·k·t) | 3,218 K | 3,227 K | +0,009 K | +0,28 % | ±2 % |
| <!--v:heat.cube-->Dünyada 20 mm çelik küp, 80 °C'den 20 °C durgun havada 10 s (toplu ısı dengesi: 20 mm kenarı üzerinden, küpün hareketsiz havadaki payıyla Churchill ve Chu'nun durgun hava h'si o anki sıcaklığında, ve ε 0,3 ışınım) | 79,4899 °C | 79,4892 °C | −0,0007 K | −0,1 % | soğumanın ±%1'i |
| <!--v:heat.ball-->Aynı havada 25 mm'lik alüminyum bilye, 80 °C'den 25 °C durgun havada 200 s (Yovanovich'in herhangi bir biçim için bağıntısı, √A üzerinden; ışınımla) | 69,77 °C | 69,78 °C | +0,01 °C | ≈0 % | soğumanın ±%5'i |
| <!--v:heat.small-cube-->25 mm'lik alüminyum küp, aynı koşullar | 71,31 °C | 70,99 °C | −0,32 °C | ≈0 % | soğumanın ±%5'i |
| <!--v:heat.expansion-->Isıl genleşme: 520 °C'de 100 mm'lik çelik küpün tepesi 20 °C'dekine göre (ortası çevresinde büyür, α·ΔT·h/2); bronz burçta (8 mm, %0,25 boşluk) 0,5 N·m ile 0,2 s döndürülen çelik mil, büyümesinin boşluğu kapattığı sıcaklığın 15 K altında ve 35 K üstünde (20 °C gövdede 228 °C) | 300,0 µm; döner / sıkışır | 300,0 µm; 9316 rad / 0,0000 rad | 0 µm | %0,0 | ±%3; sıkışmada < 0,01 rad |
| <!--v:heat.tt-burn-->Kilitli TT motoru 4×AA'da: sargının 130 °C'yi geçip yandığı an (gövde ~14 J/K, havaya ~35 K/W, sargı gövdenin ~45 K üstünde) | ~220 s | 169 s | — | — | 150–600 s |
| <!--v:heat.block-water-->Bardak suyundaki 80 °C'lik çelik blok, 3 s: suyun ve bardağın aldığı ısı / bloğun verdiği (199,4 + 5,1 J / 204,9 J; bardağın ısısı hücrelerinin ortalamasından) | 1,000 | 0,998 | −0,002 | −0,2 % | 0,97–1,0 |
| <!--v:heat.water-column-->Bardaktaki su sütunu 20 °C'den 80 °C'ye ısınınca, 0,9 s: yüksekliğinin oranı / yoğunlukların oranı (Kell: 998,2 / 971,8) | ×1,0272 | ×1,0266 | −0,0006 | −%2 (artışın) | artışın ±%30'u |
| <!--v:heat.boiling-->99,5 °C'lik bardak suyuna 600 °C'lik çelik blok, 100 °C oda, 3 s: suyun ısınması + bardak + kaynayanın gizli ısısı (192 + 12,7 + 2087 J) / bloğun verdiği (2291 J); su 99,997 °C'de, 0,833 g kaynadı | 1,0000 | 1,0002 | +0,0002 | +0,02 % | 0,95–1,002 |
| <!--v:heat.resistor-->10 Ω 2 W direnç (kendi 15 × 5 mm'lik, 2 g'lık gövdesi) 4×AA'da, durgun hava, 600 s: parçanın sıcaklığı, 25 °C + P·R_th (veri sayfası 42,5 K/W); dünyadaki gövdesi 147,9 °C | 148,2 °C | 148,0 °C | −0,3 K | −0,2 % (artışın) | −5 / +3 % |
| <!--v:heat.resistor-block-->Aynı direnç güçsüz, 80 °C'lik çelik bloğa vidalı, 60 s: parçanın sıcaklığı / dünyadaki gövdesininki (15 × 5 mm'lik yüzü bloğun ısısını yavaş alır) | 37,43 °C | 37,42 °C | −0,01 K | — | ±0,5 K |
| <!--v:heat.resistor-draught-->Aynı direnç 4 m/s rüzgârda, 240 s: sıcaklık artışı / durgun havadaki P·R_th (55,9 K / 125,1 K); gövdesi durgun havada 1/R_th'nin üçte birini yüzeyinden atar (Churchill ve Chu, 350 mm² üzerinde ışınımla 14 W/m²K), kalanını bacakları; 4 m/s'de yüzeyin h'si 94 W/m²K (Churchill ve Bernstein) | 0,46 | 0,50 | +0,04 | — | 0,35–0,8 |
| <!--v:heat.resistor-prop-->10 Ω 2 W direnç (kendi AXIAL-800 gövdesi), 1S LiPo'daki 8520 motorun 55 mm pervanesinin akışında, 60 s: direncin üstündeki hava (disk teorisi v_i…2·v_i) / sıcaklık artışı, aynı hızda rüzgârdakine göre | v_i 5,83…11,7 m/s; 1 | 9,81 m/s; 38,52 / 38,64 K | — | −0,3 % | v_i…2·v_i; ±3 % (durgun hava 73,40 K) |
| <!--v:heat.cell-resistance-->2 Ω'a bağlı 18650 (lityum iyon, 25 °C'de 50 mΩ): direnci 0 °C'de / −10 °C'de / 45 °C'de, 25 °C'dekine göre (lityum iyon hücrelerin DC direnci: yaklaşık ×2, ×3–4 ve ×0,6–0,8) | ~2; 3–4; 0,6–0,8 | 2,21; 3,26; 0,62 | — | — | 1,8–2,6; 3,0–4,0; 0,55–0,8 |
| <!--v:heat.cell-warms-->−10 °C'lik odada 7 A çeken 3 Ah'lik lityum iyon hücre, 5 dk: kendi ısınması / direncinin önceye oranı | ısınır; düşer | +15,2 K; 0,57 | — | — | > 5 K; < 0,8 |
| <!--v:heat.cell-cutoff-->Aynı hücre, yükünün %15'i kalmış, 10 Ω'a: 25 °C'de / −10 °C'de (orada yükünün %82'sini verir, son %18'i tutulur) / yeniden 25 °C'ye ısınınca | verir; keser; verir | 3,587 V; 0,000 V; 3,587 V | — | — | > 3,4 V; < 0,1 V; > 3,4 V |
| <!--v:heat.resistor-standin-->470 Ω ¼ W direnç 9 V pilde, gövdesi yer tutucu kutu (şekli bilinmiyor), 180 s: parçanın sıcaklığı, 25 °C + P·R_th (340 K/W) / dünyadaki gövdesininki | 90,2 °C; gövdeyle aynı | 89,8 / 89,8 °C | −0,3 K | −0,5 % | −10 / +3 %; gövde en çok 3 K altında |
| <!--v:heat.resistor-axial-->9 V pilde 470 Ω ¼ W direnç kendi AXIAL-400 gövdesinde (0,25 g, epoksi altında seramik 850 J/kgK), 180 s: 25 °C + P·R_th artışının payı (1 − e^(−180/72)) / dünyadaki gövdesi ona göre | %92; eşit | %92 (59,9 / 65,2 K); 59,9 K | — | +%0,1 | %88–96; −1 / +0,5 K |
| <!--v:heat.fin-->Ucundan 100 °C'lik çelik bloğa tutturulan 150 × 3 × 3 mm alüminyum çubuk, durgun 20 °C hava, dengede: dokuz hücresinin taban yükselişine oranı / kanat profili cosh(m(Lc − x))/cosh(m(Lc − x₀)), m = √(h·P/(k·A)) = 10,81 1/m, Lc = L + A/P | 1,000 … 0,397 | 1,000 … 0,399 | en çok 0,002 | — | ±0,02 |
| <!--v:heat.8520-winding-->8520 motor itki standında 55 mm pervaneyle (1,50 A, 2,96 W bakır kaybı), 90 s: sargının gövdeden farkı / bakır kaybı × `rth`'nin sargı payı (10 K/W); sargı 85,8 °C'de dengede | 29,6 K | 28,1 K | −1,5 K | −5 % | ±%20 |

**Esnek gövdenin içindeki sıcaklık:** esnek kirişin her parçası bir hücredir (kesiti kendi kütlesinden). 150 × 10 × 0,3 mm alüminyum şerit bir ucundan 100 °C'de tutulan çelik bloğa sıkılı, durgun 20 °C havada: 9 parçasının sıcaklık artışı kanat çözümüne cosh(m(Lc − x))/cosh(m·Lc) kök artışının en çok 0,038'i kadar uyar (±0,05). Devre parçalarının ve motorların içi kendi iç düğümleridir: eleman ile gövdesi; sargı, çekirdek ve kasa.

**Taşınım ölçüme karşı ve parçalar arası ışınım:**

| Ölçüm | Referans | Simülasyon | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- |
| Durgun hava, yatay silindir Ø3 / 10 / 30 / 50 mm, +30…60 K (Morgan 1975, ölçümlerden) | 19,07 / 9,90–11,28 / 6,90 / 7,13 W/m²K | 15,74 / 8,51–9,86 / 6,26 / 6,69 | −17,5 / −14,0…−12,6 / −9,3 / −6,2 % | −20 / +10 % |
| Rüzgârda silindir Ø5 / 10 / 30 / 50 mm, 1–10 m/s (Hilpert 1933, ölçümlerden) | 46,76 / 53,89 / 31,47 / 54,49 W/m²K | 47,57 / 58,26 / 34,56 / 54,45 | +1,7 / +8,1 / +9,8 / −0,1 % | −15 / +20 % |
| Dikey 100 mm plaka, +30 K: kendi bağıntısı (Churchill–Chu, yüksekliği üzerinden), modelin yatay silindir bağıntısı yerine | 5,67 W/m²K | 5,05 | −11 % | modelin sınırı |
| Hizalı paralel kareler, kenar = aralık: görme faktörü (Howell C-11) | 0,1998 | 0,1998 | 0 | ±0,001 |
| 100 °C'deki 3 mm PLA plakanın 10 mm üstündeki eşi (F 0,827): geçen ısı, yüzlerinin iki yüzeyli gri değişimi | 3,35 W | 3,80 W | +13,4 % | −3 / +16 % (kenarları da birbirinin yüzünü görür) |
| Aynı plaka 300 mm yana kaydırılmış: geçen ısı | 0 | 0,001 W | — | < 5 mW (kenarının sıyırarak görüşü) |

Durgun havada uzun ve ince parçalar Morgan'ın ölçümlerinden biraz sıcak kalır (Churchill–Chu düşük Rayleigh sayısında altta kalır). Her parça kendi yüzeyinden soğur; biçiminin hareketsiz havaya verdiği ısı kendi sığasından gelir (küre, silindir, kutu), küre kendi bağıntılarını izler (Churchill 1983, Whitaker 1972). Parçanın yönü taşınıma girmez: küre dışında her parça orta boyutu üzerinden yatay silindirdir (dikey plakada −%11). Parçalar arası ışınım, her parçanın yüzlerinden atılan ışınlarla bulunan görüş faktörlerini izler: her biçim ve her açı, başka bir parçanın arkasındaki gölgelenir, ısı birbirini gören hücrelere iner. Yüz yüze ince plakalar, paralel karelerin tam görüş faktörüne göre:

| Ölçüm | Teori / referans | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:heat.radiation-10-->Aralarında 10 mm olan, yüz yüze iki 100 × 100 × 0,5 mm PLA plaka, biri 120 °C'de: geçen ısı, σ·A·(T₁⁴ − T₂⁴)/(2(1 − ε)/ε + 1/F)'ye göre, F 0,827 | 6462,5 mW | 6745,3 mW | +282,8 mW | +4,4 % | −3 / +8 % |
| <!--v:heat.radiation-30-->Aynısı, aralık 30 mm (F 0,580) | 4709,0 mW | 4844,7 mW | +135,7 mW | +2,9 % | −3 / +8 % |
| <!--v:heat.radiation-100-->Aynısı, aralık 100 mm (F 0,200) | 1730,2 mW | 1725,1 mW | −5,0 mW | −0,3 % | −3 / +8 % |

Aralarındaki üçüncü plaka hepsini alır (`RadiationTests`). Parçalar arasındaki hava iletmez.

**Test, kaynak, koşullar ve geçerlilik:** `ThermalValidationTests`, `SharedPhysicsTests`, `ThermalWorldTests`, `DeviceHeatTests`, `HeatFieldTests`, `FlexHeatFieldTests`, `ConvectionMeasurementTests`, `RadiationExchangeTests`. Referanslar: 1B geçici iletimin Fourier serisi çözümü, ısıtılan plakanın enerji dengesi, kanat denklemi (uçtan taşınımlı, düzeltilmiş boy). Geçerlilik: [Isı](../fizik/03-isi.md) bölümünün geçerlilik aralığı.

## 4. Aerodinamik ve uçuş

| Ölçüm | Teori / referans | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:aero.glauert-cl-->Düz kanat C_L 4°'de, Glauert'ün taşıyıcı çizgi seri çözümü (60 terim): dikdörtgen AR 4 / 6 / 10, 0,5 konik AR 8 (yan başına 4 / 4 / 8 / 6 şerit) | 0,2818 / 0,3170 / 0,3532 / 0,3474 | 0,2806 / 0,3157 / 0,3527 / 0,3470 | −0,0012 / −0,0013 / −0,0005 / −0,0004 | −0,4 / −0,4 / −0,2 / −0,1 % | ±1 % |
| <!--v:aero.glauert-e-->Aynı kanatların açıklık verimi e | 0,972 / 0,954 / 0,921 / 0,983 | 0,969 / 0,949 / 0,920 / 0,983 | −0,004 / −0,005 / −0,002 / 0 | −0,4 / −0,5 / −0,2 / 0 % | ±1,5 % |
| <!--v:aero.induced-->İndüklenmiş sürükleme, dikdörtgen AR 6, 6°: eliptik yükün C_L²/(π·AR)'si | 0,0128 | 0,0144 | +0,0016 | +12,3 % | −20 / +40 % |
| <!--v:aero.naca-cl-->NACA 0012 kesiti, Re 3,6·10⁵ (Sheldahl ve Klimas 1981, SAND80-2114, Tablo 2): C_l 2° / 4° / 6° / 8° | 0,220 / 0,440 / 0,660 / 0,854 | 0,220 / 0,440 / 0,660 / 0,868 | 0 / 0 / 0 / +0,014 | 0 / 0 / 0 / +2 % | ±0,03 |
| <!--v:aero.naca-cd-->Aynı, C_d 0° / 4° / 8° | 0,0079 / 0,0098 / 0,0153 | 0,0080 / 0,0095 / 0,0140 | +0,0001 / −0,0003 / −0,0013 | +1 / −3 / −8 % | ±15 % |
| <!--v:aero.clmax-->Aynı tablo, C_l,max Re 8·10⁴ / 1,6·10⁵ / 3,6·10⁵ / 7·10⁵ / 10⁶ / 2·10⁶ | 0,723 / 0,853 / 0,981 / 1,075 / 1,121 / 1,217 | 0,750 / 0,856 / 0,980 / 1,082 / 1,136 / 1,242 | +0,027 / +0,003 / −0,001 / +0,007 / +0,015 / +0,025 | +3,8 / +0,4 / −0,1 / +0,6 / +1,3 / +2,1 % | ±6 % |
| <!--v:aero.stall-angle-->Aynı, stall açısı | 7 / 9 / 10 / 11 / 12 / 13° | 8,2 / 9,3 / 10,7 / 11,8 / 12,4 / 13,6° | +1,2 / +0,3 / +0,7 / +0,8 / +0,4 / +0,6° | +0,3 … +1,2° | −1 / +1,5° |
| <!--v:aero.deep-cl-->Derin stall 45° / 60° / 90° (Re 3,6·10⁵): C_l | 1,085 / 0,875 / 0,070 | 1,088 / 0,904 / 0,000 | +0,003 / +0,029 / −0,070 | +0,003 / +0,029 / −0,070 | ±0,1 |
| <!--v:aero.deep-cd-->Aynı, C_d | 1,075 / 1,470 / 1,800 | 0,967 / 1,480 / 2,010 | −0,108 / +0,010 / +0,210 | −10 / +1 / +12 % | ±15 % |
| <!--v:aero.past-stall-->Aynı tablo, stall'ın hemen ardı (11–25°, Re 1,6·10⁵ / 3,6·10⁵ / 7·10⁵ / 10⁶ / 2·10⁶; 30 nokta): kaldırmanın ayrılmış akışa düşüşü | örn. Re 3,6·10⁵: 12° 0,483, 14° 0,289, 20° 0,612 | 0,491 / 0,288 / 0,610 | ortalama sapma 0,022, en çok 0,073 | — | ortalama 0,04, en çok 0,12 |
| <!--v:aero.fourbar-->Dört çubuk bağlantısı, 45° kol → yüzey | 20,70° | 20,69° | −0,01° | −0,05 % | ±0,5° |
| <!--v:aero.flex-lift-->Esnek ama sert (12 mm çelik) kanadın kaldırması, aynı rijit kanada göre (15 m/s, 5°) | 6,130 N | 6,131 N | +0,001 N | +0,01 % | ±1 % |
| <!--v:aero.flex-sag-->10 mm PLA kanadın kendi kaldırmasıyla uç sehimi, o şerit yükleriyle konsol hesabı Σ Fᵢ·aᵢ²·(3L − aᵢ)/(6EI) | 8,85 mm | 8,82 mm | −0,03 mm | −0,4 % | ±5 % |
| <!--v:aero.rocket-cd-->Model roket Cd (OpenRocket sınıfı) | 0,5–0,7 | 0,64 | — | aralıkta | 0,4–0,8 |
| <!--v:aero.plate-model-->Düşen plakanın yarı-durağan modeli, kendi katsayılarıyla (2005b: C_T 1,2, C_R π, A 1,4, B 1,0, μ 0,2), sonsuz şerit: I* = 1,1 / 1,4 | çırpınır / takla atar | ±87° / 4 s'de 16 tur | — | — | tanım |
| <!--v:aero.plate-flutter-->Suda düşen alüminyum levha, 19 cm × 0,81 mm, eni kalınlığının 14 katı (Andersen ve ark. 2005a, tablo 1): ortalama yana / aşağı hız, dönüş | 19,8 / 9,0 cm/s, 6,8 rad/s | 21,1 / 8,0 cm/s, 9,2 rad/s | — | +6 % / −11 %, +35 % | hızlar ±%20, dönüş −%20…+%60 |
| <!--v:aero.plate-tumble-->Aynı levha, eni kalınlığının 8 katı, 60°'den: takla, ortalama yana hız ve dönüş | 15,9 cm/s, 14,5 rad/s | takla; 12,1 cm/s, 25,6 rad/s | — | −24 %, +77 % | takla; yana ±%30, dönüş ×1–2 |
| <!--v:aero.a4-->A4 kâğıt (80 g/m²), 1,5 m: iniş süresi / düz düşen yaprağın son hızıyla (C_D 1,19) | ≥ 1,43 s | 1,62 s; 19°'ye kadar sallanır | — | — | 1,43–3 s |

Stall'dan sonra kaldırma, Re'den neredeyse bağımsız bir doğruya (ayrılmış akış, derece başına ≈ 0,054) düşer; düşüş Re 1,6·10⁵'te bir dereceden kısa sürer, 10⁶'da birkaç dereceye yayılır. Model bu ikisini tablodan alır (`LeadingEdgeStall`); düşük hızda stall'a giren model uçak kaldırmanın çoğunu gerçekteki gibi birden kaybeder.

İndüklenmiş sürüklemenin eliptik yükten fazlası dikdörtgen kanadın gerçek açıklık verimidir (e 0,95) ve kesit sürüklemesinin α ile artmasıdır. Eskiden her kanat tek bir e = 0,85 kullanıyordu; dikdörtgen AR 6 kanatta indüklenmiş sürükleme %12 fazlaydı.

**Sonlu kanatta stall, açıklık boyunca** (taşıyıcı çizgi, her şerit kendi kesit polariyle, doğrusal olmayan): `AeroFiniteWingStallTests`.

| Ölçüm | Referans | Simülasyon | Kabul sınırı |
| --- | --- | --- | --- |
| <!--v:aero.finite-clmax-->Okunsuz dikdörtgen NACA 0012 kanadın C_L,max'ı, kesitinin c_l,max'ına oranı: AR 6 / 8 (Raymer, denk. 12.15, rüzgâr tüneli verisinden) | ≈ 0,9 | 0,912 / 0,927 | 0,82–0,98 |
| <!--v:aero.finite-stall-angle-->Kanat kesitinden geç stall'a girer (indüklenen açı kadar): stall açısı, kesit 10,9° | > 10,9° | 12,5 / 12,0° | büyük |
| <!--v:aero.first-stall-->İlk stall'a giren yer, yarı açıklığın yüzdesi: dikdörtgen / 0,25 konik (Anderson, Fundamentals of Aerodynamics 5.3, ip ve akış görüntüleri) | kök / uçlara yakın | %5 / %80 | < %35 / > %50 |
| <!--v:aero.post-stall-->Stall'ın ardından (+4°): C_L ve stall'daki açıklık payı | düşer, büyür | 0,823 → 0,434; %12 → %82 | — |

**Test, kaynak, koşullar ve geçerlilik:** `AeroWingTests`, `AeroFiniteWingStallTests`, `AirfoilValidationTests`, `FlexWingTests`, `PlateAeroTests` ve uçuş testleri. Referanslar: Andersen, Pesavento ve Wang 2005 (J. Fluid Mech. 541: düşen levhanın ölçümü ve yarı-durağan modeli), Prandtl'ın taşıyıcı çizgi teorisi ve Glauert'ün seri çözümü, Sheldahl ve Klimas 1981 (SAND80-2114) NACA 0012 tabloları. Koşullar: açıklık oranı, hücum açısı ve Reynolds sayısı satırlarda. Geçerlilik: Re 8·10⁴–2·10⁶ ve 0–90° (tablonun kapsadığı); [Aerodinamik](../fizik/04-aerodinamik.md) bölümünün Sınırlar ve doğrulama kısmı.

## 5. Akış (CFD, kafes Boltzmann)

Akış çözücüsü düzenlenmiş (regularized) çarpışma ve Smagorinsky LES ile gerçek Reynolds sayısında çalışır. Eğri duvarlarda duvarın gerçek konumunu kullanır (Bouzidi, ikinci derece sınır). Giriş, debiyi tam veren bir hız sınırıdır; yanlar ortam basınçlı açık sınırdır.

| Ölçüm | Referans | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:cfd.poiseuille-->Kanal akışı (Poiseuille) u_max | 1,0837·10⁻³ | 1,0770·10⁻³ | −0,0067·10⁻³ | −0,6 % | ±1 % |
| <!--v:cfd.st1-cd-->Silindir, Schäfer–Turek 2D-1 (Re 20) Cd | 5,5795 | 5,629 | +0,0493 | +0,9 % | ±2 % |
| <!--v:cfd.st1-cl-->Aynı, kaldırma Cl | 0,0106 | 0,0101 | −0,0005 | −5 % | 0,005–0,016 |
| <!--v:cfd.st2-st-->Silindir, Schäfer–Turek 2D-2 (Re 100) Strouhal | 0,300 | 0,2996 | −0,0004 | −0,12 % | ±5 % |
| <!--v:cfd.st2-cd-->Aynı, en büyük Cd | 3,23 | 3,343 | +0,113 | +3,5 % | ±5 % |
| <!--v:cfd.st2-cl-->Aynı, en büyük Cl | 1,00 | 0,972 | −0,028 | −2,8 % | 0,8–1,1 |
| <!--v:cfd.fsi1-tip-->Silindirin arkasında esnek kanat, Turek–Hron FSI1 (silindir 20 hücre): kanat ucunun sehimi (iki kat ince ağda 0,817 mm) | 0,821 mm | 0,708 mm | −0,113 mm | −13,80 % | −20 / +10 % |
| <!--v:cfd.fsi1-lift-->Aynı, silindir ve kanadın kaldırması | 0,764 N/m | 0,790 N/m | +0,027 N/m | +3,49 % | ±5 % |
| <!--v:cfd.sphere100-->Küre Re 100, Cd (Schiller–Naumann) | 1,092 | 1,182 | +0,091 | +8,3 % | −8 / +10 % |
| <!--v:cfd.sphere20-->Küre Re 20, Cd (Schiller–Naumann) | 2,610 | 2,906 | +0,296 | +11,3 % | −8 / +15 % |
| <!--v:cfd.cube-->Küp, yüzü akışa dönük, Re 10⁵ (gerçek Re, LES), Cd | ≈1,05 (Hoerner) | 1,053 | — | +0,3 % | ±15 % |

Kürede kalan farkın çoğu çözüm alanının sonlu olmasından gelir: düşük Re'de küre akışı uzağa kadar bozar. Re 20'de alan 4 çaptan 8 ve 18 çapa genişleyince sapma +%11,5'ten +%6,6'ya ve +%5,1'e iner; hücreyi inceltmek bir şey değiştirmez (çapta 10 hücreyle 2,775, 20 hücreyle 2,774). Re 100'de hücre de önemlidir: 8 çaplık alanda çapta 10 hücreyle +%8,8, 16 ile +%4,3, 24 ile +%2,6. Standart sürükleme eğrisinin (Schiller–Naumann) kendisi de ölçümlerden ±%5 sapar.

**Ağ inceldikçe:** çözücü ikinci derece yakınsar; hücre boyu yarıya inince sapma yaklaşık dörtte birine iner. Testlerden daha ince ağlarla yapılan ölçümler:

| Ölçüm | Kaba ağ | İnce ağ |
| --- | --- | --- |
| DFG 2D-1 Cd (çapta 20 → 40 hücre) | +0,80 % | +0,20 % |
| DFG 2D-2 Strouhal / Cd max / Cl max (20 → 40) | −0,03 % / +3,3 % / −3,4 % | +0,27 % / +1,8 % / −1,6 % |
| Küp Re 10⁵ Cd (kenarda 12 → 16 → 20 hücre) | +0,3 % / −2,7 % | −1,7 % |

**Önce ve sonra** (bu sürümdeki akış iyileştirmeleri):

| Ölçüm | Önce | Şimdi |
| --- | --- | --- |
| Küre Re 20, Cd sapması | +30 % | +11 % |
| Silindir Re 100 | kapalı alanda Strouhal +21 % | DFG kıyaslamasında −0,03 % |
| Kanal girişinin debisi | %93 | %100 |
| Re 10⁵ akış | ağda Re 1500'e düşürülüyordu | gerçek Re (τ0 − ½ ≈ 2·10⁻⁵) |

**Uygulamadaki 3B akış analizi** her sonucun yanına güvenilirliğini yazar: gerçek Reynolds sayısı, hücre boyu, tıkanma oranı, sınır tabakanın çözülüp çözülmediği (y+), kuvvetin oturup oturmadığı ve ilk anın iki ızgarayla yeniden çözülmesinden gelen **ızgara belirsizliği (GCI)**. Sınır tabaka hücreden inceyse yüzey sürtünmesi eksik çözülür; keskin kenarlı küt cisimlerin (kutu, araba gövdesi) basınç sürüklemesi yine geçerlidir.

**Render'daki gerçek hava (zamanla, hareketli duvarlar):**

| Ölçüm | Teori / kaynak | Simülasyon | Mutlak hata | Bağıl hata | Tolerans |
| --- | --- | --- | --- | --- | --- |
| <!--v:cfd.block-fall-->40 × 30 × 20 mm blok 0,2 s düşer, havanın ona kuvveti (½ρv²·Cd·A, Cd 1,05) | 2,91 mN | 2,67 mN | −0,24 mN | −8 % | ±40 % |
| <!--v:cfd.floor-->Zeminin havaya sürtünmesi, Re_x = 26 400: uzun düz levhanın katsayısı (0,0592·Re_x^(−1/5)) | 0,0077 | 0,0080 | +0,0003 | +4 % | −30 / +40 % |
| <!--v:cfd.in-cells-->Rüzgârdaki küp (kenarı 8 hücre, Re 100), yüzleri tam hücre ortalarından geçerken: yüzleri hücrelerin arasındayken aldığı C_d | 1,50 | 1,56 | +0,06 | +4 % | ±%5 |
| <!--v:cfd.crossing-->Durgun havanın hücrelerinden geçen küp (kenarı 16 hücre, Re 10 000): aynı küpün rüzgârda dururken C_d'si | 1,03 | 1,06 | +0,03 | +3 % | ±8 % |
| <!--v:cfd.render-moving-->Render'da durgun havada 2,65 m/s ile giden 60 mm küp: aynı küpün 2,65 m/s rüzgârda dururken aldığı kuvvet | 15,18 mN | 14,30 mN | −0,88 mN | −6 % | ±8 % |
| <!--v:cfd.render-cube-->Render'da 5 m/s rüzgârda sabit duran 50 mm küp: ½ρv²·Cd·A, Cd 1,05 (Hoerner) | 39,4 mN | 40,6 mN | +1,2 mN | +3 % | −15 / +25 % |
| <!--v:cfd.still-->Rüzgârsız dünyada yerde duran parça: hava akışı | yok | yok | — | — | hiç akış karesi yok |
| <!--v:cfd.prop-ground-->55 mm pervane, diski yerden 61 mm (≈1,1 çap): diskten geçen hız, itki diski kuramının v_i'si (izi zemine çarpar ve diske geri çekilir) | 6,20 m/s | 6,94 m/s | +0,75 m/s | +12 % | −50 / +60 %, kararlı |

Blok düşerken hücre 3,3 mm'dir ve akış hâlâ gelişmektedir (cisim ivmelenir). Önceki sürüm duran bir montaja 2 m/s'lik bir "test hızı" üflüyordu; artık hava yalnızca rüzgârdan ve parçaların kendi hareketinden gelir.

**Yüksek Reynolds sayısında başka şekiller, dönen geometri, yerel ağ inceltme** (`CfdHighReynoldsTests`):

| Ölçüm | Referans (rüzgâr tüneli / çözüm) | Simülasyon | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- |
| <!--v:cfd.sphere1e5-->Küre Re 10⁵, Cd, çapta 20 hücre (14 hücrede +%33, 40 hücrede +%3) | 0,47 (Achenbach 1972) | 0,520 | +10,6 % | −5 / +25 % |
| <!--v:cfd.cylinder1e4-->Uzun silindir Re 10⁴, Cd, çapta 14 hücre (28 hücrede +%7), z periyodik | 1,15 (Roshko 1961, Norberg 2003) | 1,312 | +14,1 % | −15 / +25 % |
| <!--v:cfd.plate-->Kare düz plaka, akışa dik, Re 10⁵, Cd, kenarda 14 hücre | 1,17 (Hoerner) | 1,102 | −5,8 % | ±15 % |
| <!--v:cfd.magnus-->Dönen silindir (Magnus), Re 100, dönme oranı ωR/U = 1: C_L / C_D | 2,488 / 1,108 (Kang, Choi ve Lee 1999) | 2,647 / 1,169 | +6,4 / +5,5 % | ±10 / ±12 % |
| <!--v:cfd.nest-->Yerel inceltme: küre Re 100, kaba ağ (çapta 6 hücre) tek başına / çevresinde iç içe ince kutuyla (çapta 12) | 1,092 (Schiller–Naumann) | 1,419 / 1,165 | +29,9 / +6,7 % | iç içe ±8 %; hücreler düzgün ince ağın %22'si |

Ayrılması keskin kenarda olan cisim (plaka, küp) 14 hücrede onda bir içinde doğrudur; pürüzsüz cisim (küre) kaba ağda erken ayrılır ve fazla sürüklenir: 14 hücrede +%33, 20 hücrede +%12. Yerel inceltme ona bu hücreleri yalnız cismin çevresinde verir. Silindirin girdap kopma frekansı (Strouhal 0,20) 14 hücrede çözülmüyor: kaldırmanın spektrumu 0,10 ile 0,29 arasında tepe veriyor; test yalnız sürüklemeyi tutar. Magnus koşusunda yanal sınırlardaki emici katman dolaşımın yana akışını yutar (onsuz koşu 3600 adımda patlıyordu).

**Otomobil benzeri gövde, ölçülmüş sınır** (`AhmedBodyTests`): Ahmed gövdesi (1044 × 389 × 288 mm, ön kenarları 100 mm yuvarlatılmış, arkası düz, yerden 50 mm) tünelin Re 4,3·10⁶'sında, kaymalı zemin üstünde 10 hücre yüksekliğinde. Çözücü bu Reynolds sayısında kararlı kalır; ama yuvarlak burnu birkaç hücredir ve duvar modeli olmadığından sınır tabakası çözülmez: tünelinkinin yaklaşık üç katı sürüklenir (16 hücrede 0,97). Duran kaymaz zemin ya da açık alt yüz bu Reynolds sayısında dağıldı.

| Ölçüm | Teori / referans | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:cfd.ahmed-->Ahmed gövdesi, düz arka, Cd (Ahmed, Ramm ve Faltin 1984) | 0,25 | 0,70 | +0,45 | +181 % | ölçülmüş sınır: ×1 … ×4, kararlı |

**Çift yönlü 3B hava** (`WorldAir3DTests`): "air3d" bileşeni olan parça dünyada kendi akış kutusunda uçar; havanın her parçacığa kuvveti ve momenti parçaya geri verilir, esnek parçanın her parçasına ayrı ayrı.

| Ölçüm | Referans | Simülasyon | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- |
| <!--v:air3d.moving-->3 m/s ile durgun havada giden 60 mm küp (160 hücre): aynı küpün 3 m/s rüzgârda dururken aldığı kuvvet | 17,9 mN | 17,6 mN | −1 % | ±6 % |
| <!--v:air3d.ball-->100 mm küre, 5 m/s rüzgârda, varsayılan kutuda (Cd 0,47) | 54,6 mN | 71,7 mN | +31 % | −15 / +40 % |
| <!--v:air3d.wind-->60 mm küp, 3 m/s rüzgârda, havanın itişi (½ρv²·Cd·A, Cd 1,05) | 0,0201 N | 0,0181 N | −9,9 % | ±30 % |
| <!--v:air3d.fall-->2 g'lık 60 mm küp, durgun havada yüzü aşağı düşer: 1,2 s'de hızı (Cd 1,05'in son hızı) | 2,961 m/s | 2,941 m/s | −0,7 % | −10 / +20 % |
| <!--v:air3d.fall-force-->Aynı, son hızda havanın kuvveti / ağırlığı | 0,0196 N | 0,0204 N | +4 % | ±20 % |
| <!--v:air3d.strip-->Sıkılı kauçuk şerit (200 × 40 × 12 mm) 10 m/s yukarı rüzgârda: ucun kalkışı / ölçülen hava kuvvetiyle düzgün yüklü konsol | 20,70 mm | 20,33 mm | −1,8 % | ±40 % |


**Test, kaynak, koşullar ve geçerlilik:** `CfdValidationTests`, `CfdHighReynoldsTests`, `WorldAir3DTests`. Referanslar: Poiseuille akışı, Schäfer ve Turek'in DFG kıyaslaması (2D-1, 2D-2), Schiller–Naumann sürükleme eğrisi, Hoerner'in küp verisi. Koşullar: Reynolds sayısı satırlarda, silindirde çapta 20 hücre (ağ tablosunda 40), girişte debiyi tam veren hız sınırı. Geçerlilik: düşük Mach sayısı (sıkıştırılamaz akış); ince sınır tabakalarda yüzey sürtünmesi eksik çözülür (y+ notu).

## 6. Sıvılar (parçacıklı akışkan)

| Ölçüm | Teori / referans | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:liq.wall-force-->6 cm durgun suyun yan duvara kuvveti (ρgD²L/2) | 1,0576 N | 1,0531 N | −0,0044 N | −0,4 % | ±5 % |
| <!--v:liq.slosh-->Kapalı tankın yarısındaki su sütunu bırakılır, 60 s: parçacık / kütle / iç yoğunluk / durulunca yüzey (hacmi ÷ taban 30,0 mm) | korunur | 3000 / 3000; kesin; en çok %0,00; 29,2 mm | — | −2,6 % | 0 / 0 / ±1 % / ±3 % |
| <!--v:liq.slosh-period-->100 × 20 mm cam tankta 50 mm su (2 mm parçacık), ilk çalkalanma kipi: dönem (ω² = g·k·tanh(kH), k = π/L) | 374 ms | 375 ms | +1 ms | +0,3 % | ±3 % |
| <!--v:liq.slosh-damping-->Aynı çalkalanmanın sönümü, kritik sönümün payı (kuram: sınır tabakaları, √(2νω)/W, ve kenarın cama tutunması, 4·f·∮η·dl) | %2,8 | %2,6 | — | — | ±%30 |
| <!--v:liq.slosh-shallow-->63 × 20 mm cam tankta 16 mm su (2 mm parçacık): çalkalanmanın sönümü, kritik sönümün payı (kuram: sınır tabakaları ve kenarın cama tutunması) | %4,8 | %5,9 | — | — | ±%30 |
| <!--v:liq.puddle-->PLA'da duran 0,7 mL su, 0,75 mm parçacık, kenarı tutmuyor: ortasının derinliği (hacmindeki, tabana 75° ile değen Young–Laplace damlası) | 3,14 mm | 3,22 mm | +0,08 mm | +3 % | ±%5 |
| <!--v:liq.puddle-ptfe-->Aynısı PTFE'de (110°) | 4,14 mm | 4,16 mm | +0,02 mm | ≈0 % | ±%5 |
| <!--v:liq.drop-slides-->PLA levhada 0,5 mm parçacıkla su damlası, levha yavaşça eğilir: kaydığı eğim (Furmidge, m·g·sin α = σ·w·(cos θg − cos θi)) | 30,0° | 31,0° | +1,0° | +3 % | sin: 0,8–1,35 |
| <!--v:liq.drop-slides-ptfe-->Aynı damla PTFE'de | 11,3° | 10,7° | −0,5° | −5 % | sin: 0,8–1,35 |
| <!--v:liq.edge-fed-->PLA'da beslenen su birikintisi: yayılan kenarının bir metresinin tuttuğu (σ·(cos θg − cos θi)/2) | 18,6 mN/m | 12,0 mN/m | −6,5 mN/m | −35 % | 0,45–1,15 katı |
| <!--v:liq.edge-dries-->Aynı birikinti kururken: çekilen kenarının tuttuğu | 18,6 mN/m | 15,8 mN/m | −2,8 mN/m | −15 % | 0,65–1,15 katı |
| <!--v:liq.two-pressure-->20 mm suyun üstünde 15 mm yağ, 2,5 mm parçacık: tabanlarındaki basınç (ρ₁·g·h₁ + ρ₂·g·h₂) | 331,1 Pa | 331,0 Pa | −0,1 Pa | ≈0 % | ±1 % |
| <!--v:liq.two-sway-->Kapalı tankta suyun üstünde etil alkol, 3,3 mm parçacık: aralarındaki yüzün salınma hızı (ω² = g·k·(ρ₁ − ρ₂)/(ρ₁·coth kh₁ + ρ₂·coth kh₂), duvar tabakalarının aldığı çıkarılmış) | 6,94 rad/s | 6,54 rad/s | −0,40 rad/s | −5,8 % | −9 / +3 % |
| <!--v:liq.two-tap-->Musluk, içinde 57 mL su duran bardağa 12 mL verir: ikisinin birlikte derinliği (hacimlerinden) | 24,2 mm | 24,4 mm | +0,2 mm | +0,8 % | −4 / +5 % |
| <!--v:liq.two-heat-->12 mm 20 °C suyun üstünde 12 mm 70 °C yağ, 1 s: suyun aldığı ısı (art arda birer film, 174 W/m²K, tankın 16 cm²'si) | 13,4 J | 13,0 J | −0,3 J | −3 % | 0,8–1,5 katı |
| <!--v:liq.spin-->72 × 72 mm kapta 36 mm su (3 mm parçacık), kap 12 rad/s ile döner: suyun dönüş hızı / kabınki; yüzeyinin eğriliği / Ω²/2g | 1; 1 | 0,979; 0,96 | — | −2,1 %; −4 % | 0,96 … 1,02; ±%10 |
| <!--v:liq.sinks-honey-->Aralarında 3 mm olan iki levha arasında bırakılan bal, enine altı parçacık: 12–24 ms sonra iniş hızı (kanal akışının kurulması) | 0,8 mm/s | 0,8 mm/s | 0 mm/s | +5,5 % | ±15 % |
| <!--v:liq.sinks-glycerol-->Aynı yolla gliserin, 2 mm ara | 2,1 mm/s | 2,3 mm/s | +0,1 mm/s | +5,6 % | ±15 % |
| <!--v:liq.sinks-oil-->Aynı yolla ayçiçek yağı, 1,5 mm ara | 22,0 mm/s | 24,6 mm/s | +2,6 mm/s | +11,9 % | ±15 % |
| <!--v:liq.column-->50 mm derin durgun su (2 mm parçacık): iç yoğunluğu / kendi yoğunluğu; düzeyi / tuttuğu suyunki | 1; 1 | 1,000; 1,000 | — | 0 %; 0 % | ±0,2 %; ±1 % |
| <!--v:liq.rock-->Kapalı tank 60 s boyunca ±10 mm, 1 Hz sallanır (8 mm parçacık): parçacık / iç yoğunluk / durunca yüzey (24,0 mm) | korunur | 300 / 300; en çok %0,01; 23,7 mm | — | −1,3 % | 0 / ±1 % / ±3 % |
| <!--v:liq.wall-map-->Aynı duvarın basınç haritası: hücreleri birlikte / duvarın kuvveti; 8 / 16 / 24 / 32 / 39 mm'de basınç (ρ·g·d 510 / 431 / 354 / 277 / 204 Pa) | duvarınki; ρ·g·d | 1,0561 / 1,0531 N; 522 / 462 / 381 / 303 / 225 Pa | — | 0; +1 / +4 / +3 / +4 / +5 % | tam; ±15 % |
| <!--v:liq.glass-load-->3 cm sulu bardak: basınç haritasının yukarı itişi / suyun ağırlığı; tabanın ortalama basıncı (ρ·g·H 294 Pa) | 0,944 N; 294 Pa | 0,944 N; 299 Pa | 0 N; +5 Pa | 0 %; +1,8 % | ±1 %; ±10 % |
| <!--v:liq.glass-floor-->Aynı bardak: tabanın ortasında (r < 10 mm) ve duvar dibindeki kenarında (r > 25 mm) basınç | 294 Pa; 294 Pa | 299 Pa; 307 Pa | +5 Pa; +13 Pa | +1,8 %; +4,4 % | ±8 %; ±8 % |
| <!--v:liq.density-->Durgun suyun iç yoğunluğu | 998,2 kg/m³ | 998,3 kg/m³ | +0,1 kg/m³ | +0,01 % | ±1 % |
| <!--v:liq.compression-->En büyük sıkışma | 0 | %0,33 | — | — | %3 |
| <!--v:liq.free-tank-->Serbest kabın taşıdığı su ağırlığı | 1,6922 N | 1,6922 N | 0 N | ≈0 % | ±3 % |
| <!--v:liq.centre-of-pressure-->6 × 6 cm tankta 6 cm durgun su: yan duvara itişinin etki ettiği yükseklik (derinliğin üçte biri) | 20,00 mm | 19,73 mm | −0,27 mm | −1,4 % | ±2 mm |
| <!--v:liq.start-mass-->Dünya başlarken bardaktaki suyun kütlesi (ρV, odanın 25 °C'sinde ρ 997,05 kg/m³) | 192,45 g | 192,45 g | 0 g | ≈0 % | ±0,01 % |
| <!--v:liquid.section-total-->Musluk bir ölçüm kesitinden bardağa 30 mL döker: kesitten geçen kütle, musluğun verdiğine karşı | 29,96 g | 29,96 g | 0 g | ≈0 % | ±%2 |
| <!--v:liquid.glass-holds-->Aynısı: bardağın tuttuğu kütle | 29,96 g | 29,96 g | 0 g | ≈0 % | −%3 … 0 |
| <!--v:liq.start-rest-->Bardaktaki su, başlangıçtan 0,2 s sonra: ortalama hız / sıkışma | 0 / 0 | 13,5 mm/s / %0,65 | — | — | < 30 mm/s / < %2 |
| <!--v:liquid.source-2-->6 mL'lik kaynak (60 °C su, musluğun yüzü 20 × 20 mm), 2 mm parçacık: verdiği hacim | 6,000 mL | 5,999 mL | −0,001 mL | −0,02 % | ±½ parçacık |
| <!--v:liquid.source-3-->Aynısı 3 mm parçacıkla | 6,000 mL | 5,989 mL | −0,011 mL | −0,19 % | ±½ parçacık |
| <!--v:liquid.source-4-->Aynısı 4 mm parçacıkla | 6,000 mL | 5,976 mL | −0,024 mL | −0,39 % | ±½ parçacık |
| <!--v:liquid.narrow-press-->48 ve 20 mm'lik iki kolu olan dar preste 4 mm'lik parçacıklarla su, kollarında birer piston: küçük pistonun ağırlıkların istediği yükseklik farkı, 2,5 s sonra | 17,9 mm | 18,0 mm | +0,1 mm | ≈0 % | ±4 mm |
| <!--v:liquid.capillary-glass-->Altından bağlı 3 ve 9 mm'lik iki cam kol, 0,5 mm parçacık: düzeylerinin farkı, 2σ·cosθ/(ρg)·(1/d₁ − 1/d₂) (eşit düzeyden ve 6 mm yukarıdan bırakılanın ortası) | 3,00 mm | 3,03 mm | +0,03 mm | +1 % | ±0,4 mm |
| <!--v:liquid.capillary-ptfe-->Aynısı PTFE kollarda | −1,13 mm | −1,05 mm | +0,08 mm | +7 % | ±0,4 mm |
| <!--v:liquid.drop-swing-->%15 uzatılıp bırakılan 5 mm yarıçaplı ağırlıksız su damlası: salınım süresi (Rayleigh) | 92 ms | 90 ms | −2 ms | −2 % | yuvarlanır; 0,9–1,1 katı |
| <!--v:liquid.source-flow-->1 L/min musluk: akarken penceresi (on katmanı) boyunca ölçülen debisi | 1,0000 L/min | 1,0002 L/min | +0,0002 L/min | +0,02 % | ±%10 |
| <!--v:liq.pour-->Su bardağı şablonu: kâseye dökülen su (ESP32 + SG90) | — | %94 | — | — | > %60 |
| <!--v:liq.dam-break-->Baraj yıkılması, cephe x/a (Martin ve Moyce 1952), T = 0,84 … 2,98 | 1,22 … 3,67 | 1,25 … 3,82 | — | +2,3 … +8,7 % | ±12 % |
| <!--v:liq.surface-tension-->Sıcaklıkla yüzey gerilimi: su 0 / 20 / 50 / 80 / 100 °C'de (IAPWS); etil alkol 50 °C'de (Vázquez ve ark. 1995); çözücüde 80 °C'de tutulan su havuzu | 75,65 / 72,74 / 67,94 / 62,67 / 58,91 mN/m; 19,89 mN/m; ×0,8616 | %0,1 içinde; 19,80 mN/m; ×0,8617 | — | ≤ %0,1; −%0,4; +%0,01 | ±%0,2; ±%1; ±%1 |
| Bardağın dibine bırakılan 20 mm çelik blok, sekiz dürtülmüş koşu: suyun en yükseği / en hızlı parçacık | bardakta (< 120 mm) | 74–99 mm / 2,7–9,8 m/s | — | — | < 120 mm / < 10 m/s |
| Hassas render, su bardağı: parçacık / kütle / en büyük sıkışma | — / 192,45 g / 0 | 41 760 / 192,45 g / %0,01 | — | — | tolerans %0,2 |
| <!--v:liq.viscosity-->Akmazlık sıcaklıkla (CRC): su 80 °C / gliserin 40 °C | 0,355 mPa·s / 0,284 Pa·s | 0,355 mPa·s / 0,284 Pa·s | — | +0,02 / +0,1 % | ±2 / ±3 % |
| <!--v:liq.honey-->40 °C'de tutulan bal, çözücüye giden akmazlık (20 °C'dekine oranla) | ~0,1 | 0,0951 | — | — | 0,08–0,12 |
| <!--v:liq.block-cools-->80 °C'lik 20 mm çelik küp 20 °C suya bırakıldı: 2 s'de soğuma, suda / havada (su ~500 W/m²K) | — | 4,193 K / 0,103 K | — | ×41 | > ×15 |
| <!--v:liq.evaporation-->1 m² su yüzeyinden buharlaşma (Shah 2012, ölçülmüş havuzların korelasyonu), 20 °C ve %50 oda: su 25 / 40 / 60 / 80 °C | 0,161 / 0,745 / 2,985 / 11,16 kg/h | 0,169 / 0,795 / 3,198 / 11,09 kg/h | +0,008 / +0,050 / +0,213 / −0,07 kg/h | +5,0 / +6,7 / +7,1 / −0,6 % | ±15 % |
| <!--v:liq.boiling-point-->Kaynama noktası (buhar tabloları): su deniz seviyesinde / 2000 m'de, etil alkol | 100,00 / 93,4 / 78,37 °C | 99,997 / 93,36 / 78,32 °C | −0,003 / −0,04 / −0,05 °C | — | ±0,3 °C |
| <!--v:liq.latent-->Suyun gizli ısısı (buhar tabloları) 20 / 60 °C | 2,454 / 2,359 MJ/kg | 2,488 / 2,377 MJ/kg | +0,034 / +0,018 MJ/kg | +1,4 / +0,8 % | ±2 % |
| <!--v:liq.evaporation-share-->80 °C su bardağı, 20 °C ve %50 oda: havaya verdiği ısının buharlaşmayla giden payı | — | %66 | — | — | %50–90 |
| <!--v:liq.block-glass-->Su bardağına bırakılan 20 mm çelik blok: tabanda sekmesi / en hızlı su / suyun en yükseği (bardak 100 mm) | bardakta kalır | 0,0 mm / 1,7 m/s / 98 mm (10⁻⁷ m dürtülmüş dört koşunun ortancası) | — | — | her biri < 1 mm / her biri < 5 m/s / bir iki damla dışında hepsi bardakta |
| <!--v:liq.hull-draft-->100 × 60 × 40 mm içi boş PLA tekne, 100 g yükle, tankta (5 mm parçacık): su çekimi (Arşimet m / ρLB) | 24,09 mm | 24,28 mm | +0,2 mm | +0,8 % | ±1 mm |
| <!--v:liq.on-the-floor-->Su dolu tankın tabanında yatan taş blok (30 × 30 × 20 mm, 2500 kg/m³), 4,5 mm parçacık: tabana bastığı, ağırlığının payı olarak (Arşimet) | 0,601 | 0,578 | −0,022 | −3,71 % | ±0,1 |
| <!--v:liq.ball-honey-->80 mm'lik bardakta balın içinde batan 20 mm bilye (2500 kg/m³), 4,5 mm parçacık: hızı (Stokes, bardağın duvarı için Faxén) | 11,9 mm/s | 12,4 mm/s | +0,5 mm/s | +4,3 % | ±10 % |
| <!--v:liq.tap-tray-->150 mm yukarıdaki musluk (1,5 L/dk) bir tepsiye akıyor: tepsiyi ittiği kuvvet (ρQv + tuttuğu suyun ağırlığı) | 99,7 mN | 101,2 mN | +1,5 mN | +1,5 % | ±5 % |
| <!--v:liq.ball-light-->Suyun içinde bırakılan 20 mm'lik hafif top (100 kg/m³), 4 mm parçacık: 10 ms sonraki hızı; 40 ms'de çıktığı (eklenen kütle, Cd 0,5). Sonrasında su bu boyda bir topa fazla koyu gelir | 0,140 m/s; 10,3 mm | 0,142 m/s; 7,4 mm | — | +%2; −%28 | −%15 / +%10; −%40 / +%5 |
| <!--v:liq.hull-tip-->Aynı tekne 10° yatırılmış, 1,2 s (7 mm parçacık): yük tabanda / 60 mm direkte | doğrulur / alabora | 0,2° / 116° | — | — | < 4° / > 45° |
| <!--v:water.hull-draft-->Aynı tekne açık suda (göl, parçacıksız): su çekimi, m/(ρ·L·B)'ye göre | 24,09 mm | 24,09 mm | 0 mm | ≈0 % | ±2 % |
| <!--v:water.barge-gm-->Aynı mavna dik dururken: uzun ekseni etrafındaki metasantr yüksekliği (KB + B²/(12T) − KG) | 125,00 mm | 125,00 mm | 0 mm | ≈0 % | ±%1 |
| <!--v:pipe.turbulent-->10 m yük altında 100 m, 50 mm çelik borudan (ε 0,045 mm) su: debisi (Swamee–Jain'in açık biçimi, Colebrook'unkinin %2'si içinde) | 4,174 L/s | 4,174 L/s | 0 L/s | ≈0 % | ±%2 |
| <!--v:water.sea-hs-->1 m derin suda JONSWAP tayfından düzensiz deniz (Hs 100 mm, Tp 1,2 s, γ 3,3, 128 dalga): yüzeyin bir noktada on dakikalık kaydının standart sapmasının dört katı | 100,0 mm | 99,0 mm | −1,0 mm | −1,0 % | ±%3 |
| <!--v:water.barge-gz-->Aynı mavna uzun ekseni etrafında 15° yatırılınca doğrultma kolu (düz bordalı teknenin sin φ·(GM + ½·BM·tan²φ)'si, güverte kenarı 18,4°'den sonra suya girer) | 33,75 mm | 33,75 mm | 0 mm | ≈0 % | ±%0,5 |
| <!--v:water.barge-roll-->Suyun yarı yoğunluğunda 400 × 300 × 100 mm kutu duba, açık suda 5° yatırılmış: yalpa periyodu, 2π·√(I/(m·g·GM))'ye göre | 0,5180 s | 0,5176 s | −0,0004 s | −0,1 % | ±5 % |
| <!--v:water.buoy-heave-->Suyun yarı yoğunluğunda 100 mm küre, 3 m boyunda 40 mm Airy dalgalarında: dalga frekansındaki dalıp çıkması: yerindeki su gibi yüzeyle birlikte, (K − (m + mₐ)·ω²·e^(−3kR/8))/(K − (m + mₐ)·ω²) kadar | 40,17 mm | 39,97 mm | −0,21 mm | −0,5 % | ±1 % |
| <!--v:liq.orifice-->Tank tabanındaki 16 mm'lik yarıktan boşalma (Torricelli): 4 / 5,3 parçacık genişliğinde boşalma katsayısı Cd ve inceldikçe | 0,61 (keskin kenarlı) | 0,565 / 0,578 → 0,615 | — | +%1 | 0,58 … 0,66 |
| <!--v:liq.gap-->Parçacıktan dar aralık, 4 mm parçacık, 0,5 s: 2 mm / 3 mm (gerçek su 3 mm'den Torricelli'nin 0,61'iyle akar) | tutar; ≤ 653 | 0; 316 / 4200 dışarıda | — | — | ≤ %1; ≤ Torricelli |
| <!--v:liq.underwater-prop-->Tankta su altında 8520 motor ve 55 mm pervane (1S LiPo), 0,4 s: diskin ortamının yoğunluğu (havanınkine oranı) ve diskin önünde / üstünde / arkasındaki suyun jet boyunca hızı (itki diski: hızlanır, v_i = √(T/(2ρA)) mertebesinde; jet hemen arkadaki motora ve 0,7 çap alttaki tabana çarpar); devri, havadakine göre | ×815; v_i 0,304 m/s | ×814; 0,041 / 0,083 / 0,231 m/s; 1270 / 25785 rpm | — | — | %1; artarak, 0,3–2·v_i; havadakinin beşte birinden az |
| <!--v:vap.mist-->95 °C su bardağının buharı, 20 °C ve %50 oda: en yoğun sis (doymuş havanın oda havasıyla karışma çizgisinin tepesi, gizli ısıyla; üçte bir buhar) | 10,1 g/m³ | 8,9 g/m³ | −1,2 g/m³ | −12 % | ±15 % |
| <!--v:vap.plume-->Isıtılan diskten yükselen hava kolonu (kaldırma akısı 2·10⁻³ m⁴/s³), diskten 0,8 m yukarıda: yarı genişliği ve hızı, 0,34 m'den sonra Morton, Taylor ve Turner'ın denklemleri ölçülen hava alımıyla (α 0,11; 0,10–0,12) izlenince | 127 mm; 0,301 m/s | 122 mm; 0,310 m/s (α 0,101) | — | −%4,4; +%3,0 | ±%10 |
| <!--v:vap.thermal-->Bırakılan 40 mm yarıçaplı sıcak hava topu: yükseldikçe genişlemesi dr/dz (Scorer ve sonrası); yüksekliğinin karesinin zamanla düzgünlüğü (R²) | 0,2–0,35; 1 | 0,26; 1,000 | — | — | 0,18–0,36; > 0,99 |
| <!--v:vap.conserved-->Buharın korunumu: buharlaşan = havada + sis + odaya karışan + yoğuşan | 0,023 g | 0,023 g (henüz parsel olmayan 3 mm altı pay bekler) | — | ≈0 % | ±2 % |
| <!--v:vap.lid-latent-->900 °C'lik taşla kaynayan suyun üstündeki soğuk çelik kapak, 3 s: gizli ısıdan ısınma / kapağın ortalamasının fazladan ısınması (duyulur ısı da; buharın değdiği yer çok daha sıcak) | 14,95 K | 16,12 K | — | — | ≥ %80'i |
| Damla kütlesi (Tate, 2π·l_c·σ·0,6/g) / aralığı (Rayleigh–Taylor 2π√2·l_c), su | 75 mg / 24 mm | 75 mg / 24 mm | — | — | tanım |
| Furmidge eşiği, çelikteki su (ilerleyen / gerileyen açı 79 / 60°): dik duvarda kayan damla / Tate kütlesinden (75 mg) önce aktığı eğim | 7 mg / 12° | 7 mg / 12° | — | — | tanım |
| <!--v:vap.dew-latent-->5 °C'lik 60 mm çelik blok, 25 °C ve %60 oda, 10 s: çiyin gizli ısısı / kuru odadaki eşine göre fazladan ısınması (6,9 mg çiy) | eşit | 18,99 / 18,93 J | −0,07 J | −0,3 % | ±10 % |
| <!--v:vap.dew-dries-->Aynı blok 40 °C'ye ısıtılınca 5 s'de kuruyan çiy (durgun havanın ~4,6 W/m²K'si altında 10 µm'lik filmin zaman sabiti ~64 s) | %7,5 | %8,1 | +%0,6 | — | ≥ %5 |
| <!--v:vap.dew-point-->Çiy noktası, 25 °C ve %60 oda (Magnus–Sonntag: a = 17,62, b = 243,12 °C); 0,3 K altındaki blok çiy alır, 0,3 K üstündeki almaz | 16,693 °C | 16,713 °C | +0,020 K | — | ±0,05 K |
| <!--v:vap.dew-rate-->5 °C'lik aynı bloğun ilk çiy hızı (ısı-kütle benzeşimi, havaya açık beş yüzü, aynı kısmi basınç, 60 mm'lik blok üzerinde, küpün hareketsiz havadaki payıyla Churchill ve Chu'nun durgun hava h'si) | 0,753 mg/s | 0,753 mg/s | +0,001 mg/s | ≈0 % | ±%5 |
| <!--v:vap.frost-->Kırağı: aynı blok −10 °C'de, 10 s: ilk hızı buz üstündeki benzeşime göre (Buck'ın buz üstündeki buhar basıncı); hepsi buz; kuru ikizine göre aldığı ısı, süblimleşmeninki (buharın ve buzun gizli ısısı) | 1,523 mg/s; hepsi; 44,11 J | 1,524 mg/s; 15,21 / 15,21 mg; 43,99 J | +0,001; 0; −0,12 J | %0; %0; −%0,3 | ±%5; ±%0,1; ±%10 |
| <!--v:vap.frost-melts-->30 °C ve %90 odada −1 °C'lik çelik plaka (30 × 30 × 2 mm): kırağı tutar, sonra 0 °C'yi geçer; kırağısı eriyip su olur, hiçbiri kaybolmaz | 0 °C'yi geçince kırağı 0; su = toplanan | önce 1,17 mg kırağı, sonra 0; toplanan 2,09 mg'ye 2,09 mg su | 0 mg | %0 | ±%0,1 |
| <!--v:vap.lid-pressure-->900 °C'lik çelik küple ısıtılan 95 °C'lik su bardağı, ağzına oturan çelik kapakla: 0,226 kg'lık kapak ağırlığı iç havanın alanına eşit olunca kalkar ve tıkırdar; 5 kg'lık kapak basıncı tutar, su o basınçta kaynar (Antoine); ağzın 5 mm üstünde tutulan kapak | 676 Pa; 11,3 kPa'da 102,86 °C'de kaynar; basınç yok | 1127 Pa, 2 s'de 36 kalkış; 102,86 °C; 0 Pa | +451 Pa; 0 | +%67 (buhar 50 ms'lik her ısıl adımda toplanır, adımda 465 Pa'ya kadar); %0 | −%5 / + bir adımın artışı; ±0,01 °C; 0 |
| <!--v:vap.headspace-->85 mm derinde 40 °C'lik su, oda 40 °C ve %50, 30 s: açıkken buharlaşması (sütununun saf difüzyonu ~26 µg/s ile çıplak yüzeyin birkaç yüzü arasında); kapaklıyken iç havanın tuttuğu, $`1 - e^{-30/\tau}`$'ya göre, τ tutabileceğinin başladığı hıza oranı (94,8 µg/s → 76 s) | 26–400 µg/s; %33 | 94,9 µg/s; %30 (2,13 / 7,12 mg) | —; −%3 | — | arada; 0,7–1,15 × |
| <!--v:vap.stone-->Buhar şablonunun çelik taşı su altında bardağın tabanına inerken: 0,5 ms / 0,125 ms alt adımda tabandan en hızlı kalkışı, kuru camdakine göre | kurunun onda birinden az | 0,000 / 0,000 m/s (kuru 0,610) | — | — | < 0,061 m/s |
| Bardaktaki suyun üstünde bırakılan 20 mm'lik çelik blok: tabanda sekmesi; sıkıştırdığı suyun çıktığı yükseklik (bardak 100 mm); 10⁻⁷ m dürtülmüş sekiz koşuda | az seker; bardakta kalır | 0,0 mm; 81 mm; sekiz koşuda 0–11 mm ve 74–90 mm, dördü hiç sekmeden | — | — | < 15 mm; < 100 mm |
| <!--v:film.disc-->Sıkışma filmi: 40 mm'lik çelik disk suyun içinde 0,3 mm'den tabana düz oturuyor, 0,5 / 0,1 ms'de 1 s: aralığı Stefan yasasına göre, 1/h² − 1/h₀² = 4Wt / (3πμR⁴); eğilmesi; filmin ısısı düşüşün enerjisine göre | 1 s'de 27,79 µm; 0; eşit | 27,77 / 27,79 µm, 20 ms'den sonra en çok %0,46 / %0,37; 0,00 µrad; 131,712 / 131,712 µJ | −0,02 µm | ≤ %0,46 | ±%1; 1 µrad; ±%2 |
| <!--v:film.honey-->Aynı film, balın (μ 10 Pa·s) içinde 0,5 mm'den oturan 10 mm'lik çelik bilyenin çevresinde: aralığı h₀·e^(−Wt / 6πμR²)'ye göre, 0,3 s | 38,38 µm | 38,17 µm, en çok %0,6 | −0,22 µm | −%0,6 | ±%1 |
| <!--v:vap.lid-total-->60 °C su, 10 °C kapak, 6 s: suyun her adımdaki toplamı (bardak, buhar, sis, film, damlayan, odaya karışan, kuruyan, bekleyen) | sabit | 0,0000 µg sapma | 0 | 0 | 10⁻⁶ mg |
| <!--v:vap.sloped-lid-->25° eğik soğuk çelik kapak, 900 °C'lik blokla kaynayan su, 8 s: kenardan uzakta duran en ağır damla (temas çizgisinin tuttuğundan ağırı kenara akar, Furmidge); kapakta yoğuşanın kenara akan ya da oradan damlayan payı | ≤ 26 mg | 22 mg; %80 | — | — | +%5; ≥ %35 |
| Kaynayan su ve soğuk kapak, 600 °C'lik ısıtan blok milyarda bir kelvin farklı beş koşu: 3 s'de / 12 s'de yoğuşan (parçacıklar başka yoldan gider, toplam aynı kalır) | aynı | 0,405–0,406 / 1,667–1,670 g | — | ±0,1 % | ±15 % |
| <!--v:vap.buoyancy-->Etil alkol (20 °C) ve su (60 °C) buharı, 0,5 s sonra ortalama düşey hız | çöker / yükselir | −0,009 / +0,081 m/s | — | — | < 0 / > 0,02 |

Bardaktaki suyun başlangıçtaki ortalama hızı, bu testte güçsüz servoya asılı bardağın hafif sallanmasından ve PBF'nin serbest yüzeyindeki birkaç parçacığın titreşiminden gelir; render'ın 0,1 ms adımında sıkışma %0,01'e iner.

Baraj yıkılması deneyinde kapak bir anda kalkmadığı için sayısal yöntemler deneyin genelde %5–10 önünde gider. Ayrıntılar: [Sıvılar](../fizik/07-sivilar.md).

Buharlaşmada küçük kap metrekare başına havuzdan hızlıdır (sınır tabakası incedir); tablo bir metrekareyi Shah'ın havuz verisiyle karşılaştırır. Kaynama noktası Antoine denkleminden, gizli ısı Watson'ın bağıntısından gelir.

**Test, kaynak, koşullar ve geçerlilik:** `LiquidTests`, `UnderwaterPropellerTests` (su altında pervane), `SharedPhysicsTests` (sıvının ıslattığı yüzeyden aldığı ısı, buharlaşma, kaynama), `VapourTests` (buhar, akan yoğuşma, çiy), `SqueezeFilmTests`, `LiquidCouplingTests` (sıvıya inen gövdenin altındaki sıkışma filmi), `GoldenTraceTests` (Windows'ta kaydedilen izler: her platform ve milyarda bir kelvin dürtülmüş dünya onlarda kalır). Referanslar: hidrostatik basınç ve kaldırma, Martin ve Moyce 1952 baraj yıkılması deneyi, Shah 2012 (havuz buharlaşması), buhar tabloları. Koşullar: su 998,2 kg/m³, boyutlar satırlarda. Geçerlilik: [Sıvılar](../fizik/07-sivilar.md) bölümünün Sınırlar kısmı.

## 7. Gaz ve roket

| Ölçüm | Teori / referans | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:gas.piston-swing-->Rüchardt deneyi: 40 mm'lik kare delikte 49 mm hapsolmuş havanın üstüne bırakılan 1 kg'lık pistonun salınım süresi (p·V^1,4 sabit) | 88,9 ms | 88,5 ms | −0,4 ms | ≈0 % | ±%3 |
| <!--v:gas.piston-leak-->Aynı delikte, çevresinde 0,2 mm boşluk olan 0,1 kg'lık pistonun 40 mm inişi: altındaki hava boşluktan çıkar | 381 ms | 379 ms | −3 ms | −1 % | ±%5 |
| <!--v:gas.blowdown-->Hava tankı boşalması, 0,5 s (adyabatik) | 4,671 bar | 4,709 bar | +0,038 bar | +0,8 % | −2 / +3 % |
| <!--v:gas.blowdown-2s-->Aynı tank, 2 s (duvardan ısı geçişiyle adyabatik ile izotermal arasında) | 1,563–2,121 bar | 1,818 bar | — | aralıkta | arada olmalı |
| <!--v:gas.knsb-pressure-->KNSB motor oda basıncı | 2,26 MPa (kararlı) | 2,58 MPa | — | +14 % (başlangıç geçişi) | −20 / +25 % |
| <!--v:gas.knsb-isp-->KNSB özgül itki | 110–140 s (literatür) | 136 s | — | aralıkta | 100–165 s |

**Test, kaynak, koşullar ve geçerlilik:** `GasPhysicsTests`, `RocketIgnitionTests`, `SolidRocketFlightTests`. Referanslar: ideal gazın adyabatik ve izotermal boşalması, KNSB yakıtı için yayımlanmış amatör roket verileri (literatür aralığı). Koşullar: tank hacmi, basınç ve lüle satırlarda. Geçerlilik: [Gaz ve roket](../fizik/05-gaz-ve-roket.md) bölümünün Doğrulama kısmı.

### Hidrolik

| Ölçüm | Teori / referans | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:hyd.out-->Ø40/22 × 200 mm silindir, 10,8 L/dk pompa: ileri strok süresi (pompa sınırlı, strok / (Q / A)) | 1,384 s | 1,386 s | +0,002 s | +0,2 % | ±10 % |
| <!--v:hyd.back-->Aynı silindir, geri strok (mil tarafı alanı) | 0,965 s | 0,968 s | +0,003 s | +0,3 % | ±10 % |
| <!--v:hyd.force-->Uç konumda kuvvet (emniyet valfi tam debide, 110 bar × A) | 13 823 N | 13 823 N | 0 | ≈0 % | −5 / +12 % |
| <!--v:hyd.end-stop-->Aynı yükte uç durdurucuda taşma; raporlanan konum (strok 200 mm) | 0 / 200 mm | 0,000 mm / 200,00 mm | 0,000 mm | — | ≤ 0,5 mm / ≤ strok |
| <!--v:hyd.pump-curve-->Tanktan suyu 0,5 m kaldıran 12 V sıvı pompası (240 L/h, 3 m): verdiği basma yüksekliğine karşı debisi (H₀s² − (H₀/Q₀²)Q² = Δz + v²/2g); bir saniyede verdiği | 0,473 m'de, devir oranı 0,995: 3,650 L/dk; 60,8 mL | 3,650 L/dk; 61,0 mL | 0 | 0 %; +0,3 % | ±%0,1; −15 / +5 % (bütün katmanlar) |
| <!--v:hyd.pump-loop-->Aynı pompa suyu iki tank arasında 6 s döndürüyor, 2 s'den sonra kararlı (ikincinin 0,2 m üstüne kaldırıyor, aradaki duvarın dibindeki yarıktan geri akıyor): suyun kütlesi; çektiğinden ısısı ve suya verdiği çıkınca kalan | korunur; 0 | önce ve sonra 3100 parçacık, 0,60072 kg; 28,67 J'de 0,00 mJ | 0 | 0 %; %0,00000 | tam; ≤ %0,5 |

**Test, kaynak, koşullar ve geçerlilik:** `HydraulicsTests`, `PumpTests`, `PumpLoopTests`. Referanslar: sabit deplasmanlı pompanın debisi (deplasman × devir × hacimsel verim), süreklilik (v = Q / A), kuvvet dengesi (F = p A). Ağ yarı durağan çözülür: yağın sıkışmasıyla oluşan milisaniyenin altındaki basınç dalgaları modellenmez.

## 8. Elektrik, elektromekanik, sensörler

| Ölçüm | Teori / referans | Simülasyon | Mutlak hata | Bağıl hata | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| <!--v:el.rc-->RC şarjı (1 kΩ, 1 µF, 5 V), uygulamanın adımında üstel eğriden en büyük fark | 0 | 5,21 mV | +5,21 mV | %0,10 | 10 mV |
| <!--v:el.rl-->RL akımı (10 Ω, 10 mH, 10 V), aynı | 0 | 1,05 mA | +1,05 mA | %0,10 | 5 mA |
| <!--v:el.lc-amplitude-->Kayıpsız LC tankı (1 mH, 1 µF), 100 periyot sonra genlik | 1,0000 V | 0,9987 V | −0,0013 V | −0,13 % | ±%1 |
| <!--v:el.lc-period-->Aynı tankın periyodu, periyot başına 64 adım | 198,692 µs | 198,850 µs | +0,158 µs | +0,080 % (trapezin (ωh)²/12'si) | ±0,1 % |
| <!--v:el.lc-order-->Periyot hatasının adım yarıya inince küçülmesi (T/32 → T/256) | 4 kat (ikinci derece) | 3,99 / 4,00 / 4,00 | — | — | 3,6–4,4 |
| <!--v:el.no-load-->TT motorun (1:48) yüksüz devri ve akımı, 6 V (parçanın veri sayfası) | 200 rpm / 0,15 A | 200 rpm / 0,15 A | — | 0 / 0 % | ±2 / ±10 % |
| <!--v:el.energy-->Dişli motorun enerji bilançosu, 3 s: kaynağın verdiği = kablo + sargı + sürtünme + dişli + yüke iş + depolanan (volan, sargının alanı) | 8,309 J | 8,309 J (0,434 + 3,482 + 1,040 + 0,937 + 2,187 + 0,229) | — | ≈0 % | ±0,5 % |
| <!--v:el.winding-heat-->Aynı motorda sargı ısısı = kendi sıcaklık artışı + gövdesine geçen | 3,482 J | 2,995 + 0,487 J | — | −2·10⁻⁴ J | 10⁻³ J |
| <!--v:el.slope-current-->10° eğimde motor akımı artışı | 0,048 A | 0,045 A | −0,004 A | −8 % | ±25 % |
| <!--v:el.box-current-->Kutu iterken akım artışı | 0,052 A | 0,053 A | +0,002 A | +3 % | ±35 % |
| <!--v:el.encoder-->Enkoder kenarları: motorun verdiği / ESP32 PCNT'nin dörtlü çözüp saydığı | 1577 | 1577 | 0 | ≈0 % | ±2 kenar |
| <!--v:el.inrush-peak-->DC motorun kalkış akımı, tepe (6 V, 2 Ω, 1 mH, k 0,01; sargı ve rotor denklemlerinin ince adımlı çözümü) | 2,7906 A | 2,7899 A | −0,0007 A | −0,02 % | ±2 % |
| <!--v:el.inrush-time-->Aynı, tepeye varış | 1,90 ms | 1,90 ms | 0 ms | ≈0 % | ±0,2 ms |
| <!--v:el.mosfet-vth-->MOSFET açılışı, kapı yükü devresi (R_g 10 Ω, C_gs 1,3 nF, C_gd 0,2 nF, 10 A kenetli): kapının eşiğe varışı R_g·C_iss·ln(V/(V − V_th)) | 5,350 ns | 5,350 ns | 0 ns | ≈0 % | ±3 % |
| <!--v:el.mosfet-plateau-->Aynı, Miller platosu C_gd·ΔV_ds·R_g/(V − V_p) | 8,625 ns | 8,714 ns | +0,089 ns | +1,0 % | ±7 % |
| <!--v:el.mosfet-charge-->Aynı, 10 V'a kadar kapı yükü | 19,965 nC | 19,965 nC | 0 nC | ≈0 % | ±2 % |
| <!--v:el.mosfet-eon-->Aynı, açılışta kaybedilen enerji: eşikten platoya akım kenetten kanala geçer (V_kenet·∫½K(v_g − V_th)² dt), platoda drain düşer (½·(V_kenet + V_ov)·(I + I_g)·t_p) | 1,553 µJ | 1,576 µJ | +0,022 µJ | +1,4 % | ±7 % |
| <!--v:el.mosfet-eoff-->Aynı, kapanışta kaybedilen enerji: platoda drain yükselir (kanalda I − I_g), sonra akım kapıyla düşer | 1,755 µJ | 1,751 µJ | −0,004 µJ | −0,2 % | ±7 % |
| <!--v:el.noise-resistor-->Gürültü analizi, 1 kΩ direnç 25 °C'de: √(4kTR) | 4,0578 nV/√Hz | 4,0578 nV/√Hz | 0 nV/√Hz | ≈0 % | ±0,01 % |
| <!--v:el.noise-ktc-->Aynı, 1 kΩ ve 1 nF RC'nin bütün frekanslardaki gürültüsü: √(kT/C), R'den bağımsız | 2,029 µV | 2,029 µV | 0 µV | −0,01 % | −0,2 / +0,05 % |
| <!--v:el.noise-shot-->Aynı, 1 mA'lik diyot: atış gürültüsü √(2qI)·r_d, r_d = nV_T/I | 0,805 nV/√Hz | 0,805 nV/√Hz | 0 nV/√Hz | ≈0 % | ±1 % |
| <!--v:el.noise-mosfet-->Aynı, ortak kaynaklı MOSFET (g_m 2 mS, R_D 1 kΩ): √(⁸⁄₃kT·g_m·R_D² + 4kT·R_D) | 6,198 nV/√Hz | 6,198 nV/√Hz | 0 nV/√Hz | ≈0 % | ±0,5 % |
| <!--v:el.noise-opamp-->Aynı, NE5532 eviremeyen ×11 (1 kΩ / 10 kΩ), 1 kHz: gürültü kazancı formülü, veri sayfasının 5 nV/√Hz ve 0,7 pA/√Hz'i | 69,89 nV/√Hz | 69,89 nV/√Hz | −0,01 nV/√Hz | −0,01 % | ±1 % |
| <!--v:el.stepper-sudden-->Step motor, ani yükte adım kaçırma torku (enerji yöntemi, mıknatıslar ve kuru sürtünmeyle) | 0,1238 N·m | 0,1258 N·m | +0,0019 N·m | +1,6 % | −2 / +5 % |
| <!--v:el.l298n-->L298N, 12 V, tam görev, 10 Ω / 5 Ω yük: köprünün düşümü (veri sayfası tipik: 1 A'de 2,55 V, 2 A'de 3,7 V) | 2,492 / 3,378 V | 2,492 / 3,378 V | 0 / 0 V | — | ±0,1 V |
| <!--v:el.drv-coast-->DRV8833 ve TT motor (6 V), 1 s tam hızda, sonra 50 ms: iki giriş LOW (boşta) / iki giriş HIGH (fren), kalan hız | boşta döner / durur | %75 / %4,5 | — | — | > %50 / boştakinin yarısından az |
| <!--v:el.drv-decay-->Aynı, yarım görev: yavaş sönüm / hızlı sönüm, tam hıza oranı | ≈ %50 / daha hızlı | %47,1 / %89,1 | — | — | %42–55 / yavaşın 1,2 katından fazla |
| <!--v:el.two-boards-->İki Uno gerçek yazılımlarında (Arduino uyumluluk çizimi) aynı DRV8833 kanalının birer girişinde, TT motor: A'nın analogWrite(9, 128)'i tek başına / B'ninki de eklenince motorun hızı | ileri döner / durur | 930,6 / 0,0 rad/s | — | — | > 300 / tek başınakinin %5'inden az |
| <!--v:el.latency-->Bir Uno'nun D2'yi D9'a kopyalayan döngüsü, DRV8833, TT motor; 0,5 Hz kare dalganın iki yükselen kenarında gecikme ölçütleri: kod / köprünün yarı iletimi (2 ms süzgeç: τ·ln 2) / akımın durma akımının yarısı / motorun yarı hızı | ≤ bir adım; 1,386 ms; köprüden sonra; akımdan sonra | 0,050; 1,373; 1,9; 19,2 ms | — | — | ≤ 50 µs; ±1 adım; sıralı, her kenarda aynı |
| <!--v:el.stepper-slow-->Aynı, yavaş artan yükte (K·I ± detent) | 0,144–0,188 N·m | 0,1856 N·m | — | aralıkta | aralık |
| <!--v:el.reg-load-->LM7805 yük regülasyonu, 5 mA → 1,5 A (TI veri sayfası: tipik 10, en çok 25 mV) | 10 mV | 11,96 mV | +1,96 mV | +20 % | en çok 25 mV |
| <!--v:el.reg-impedance-->LM7805 çıkış empedansı, çıkış kondansatörü yok (veri sayfası Şekil 7, grafikten): 100 Hz / 1 kHz / 10 kHz / 100 kHz | 8 / 9 / 28 / 270 mΩ | 8,0 / 8,6 / 32,7 / 305,0 mΩ | 0 / −0,4 / +4,7 / +35,0 mΩ | 0 / −4 / +17 / +13 % | ±40 % |
| <!--v:el.reg-step-->LM7805, 0,1 µF üzerinde 0,1 → 0,6 A basamak (1 µs): çıkışın çöküşü, modelin denklemlerinin ince adımlı çözümüne göre | 244,5 mV | 243,9 mV | −0,5 mV | −0,2 % | ±5 % |
| <!--v:el.gps-->GPS medyan yatay hatası (datasheet CEP) | 2,50 m | 2,64 m | +0,14 m | +5 % | 1,2–4,5 m |
| <!--v:el.wheel-mesh-->Tekerlek ağının yarıçapı (ortalama / en kötü) | — | %0,00 / %0,00 | — | — | en kötü ≤ %3 |
| <!--v:el.serial2-->Kendine bağlı tel, ESP32 Serial2 9600 8N1, 8 karakter: son baytın durdurma bitinin ortasına dek 79,5 bit | 8,281 ms | 8,311 ms | +0,030 ms | +0,4 % | ±2 % |
| <!--v:el.lidar-compensation-->RPLIDAR A1'in açı düzeltmesi 0,25–8 m'de (Slamtec sürücüsünün formülü: 8° − 24 mm/mesafe) | 2,509–7,832° | 2,496–7,830° | en çok −0,053° | — | ±0,08° |
| <!--v:el.lidar-modes-->A1'in üç kipinde (standart, Express, Boost) 0,9 m'deki duvar, Slamtec'in çözme koduyla, ±40° | x = 900 mm | 899,4–899,8 mm (saçılma 9,1–9,5 mm) | −0,6 mm | −0,07 % | ±5 mm |
| <!--v:el.lidar-conf-->A1 GET_LIDAR_CONF: örnek süreleri, menzil, yanıt türleri (firmware 1.29) | 500 / 250 / 125 µs, 12 m, 81/82/84 | 500 / 250 / 125 µs, 12 m, 81/82/84 | 0 | — | birebir |
| <!--v:el.pio-ws2812-->Pico PIO ws2812, 800 kHz: bölücü (133 MHz / 10 / 800 kHz) | 16,625 (16 + 160/256) | 16,160 | 0 | — | birebir; şeritteki dört renk birebir |
| <!--v:el.pio-irq-->Pico PIO IRQ, 133 MHz / 2078,125 / 64 çevrim = 1 kHz: 500 ms'de kesme (t = 0 dahil) | 501 | 501 | 0 | 0 | ±3 |
| <!--v:el.bluepill-tim2-->Blue Pill TIM2, 100 Hz (STM32duino'nun bölücü seçimi: 720 000 çevrim / 65 536 + 1) | PSC 11 | 11 | 0 | — | birebir |
| <!--v:el.bluepill-servo-->Blue Pill servo darbesi: map(767, 0, 1023, 1000, 2000), TIM1 50 Hz (72 MHz / 22 / 65 454) | 1749 µs, 50,0004 Hz | 1749 µs, 50,000 Hz | 0 µs | ≈0 % | ±3 µs |
| <!--v:el.bluepill-adc-->Blue Pill ADC, PA0'da 0,825 V (12 bit, 10 bit okunur) | 256 | 256 | 0 | ≈0 % | ±2 |
| <!--v:el.ble-services-->Pico W BTstack servis keşfi, tek 128 bitlik servis: MTU değişimi + bir yanıt + son istek, 15 ms aralık | 45 ms | 48 ms | +3 ms (2 ms'lik bağlam adımı) | +6,7 % | 44–54 ms |
| <!--v:el.ble-characteristic-->Aynı bağlantıda tek özelliğin keşfi (bir yanıt + son istek) ve CCCD aboneliği (tutamaç bulunur, sonra yazılır) | 30 ms, 30 ms | 34 ms, 34 ms | +4 ms | +13 % | 29–36 ms |
| <!--v:el.ble-read-->Pico W okuma yanıtı, MTU 23 (dinamik değer: önce uzunluk sorusu, sonra MTU − 1 baytlık tampon) | 22 bayt | 22 bayt | 0 | — | birebir |
| <!--v:el.nucleo-tim2-->Nucleo-F401RE TIM2, 100 Hz, 84 MHz'ten (STM32duino'nun bölücü seçimi: 840 000 / 65 536 + 1) | PSC 13 | 13 | 0 | — | birebir |
| <!--v:el.nucleo-morpho-->Nucleo-64 ST morpho: CN7 ile CN10'un dış sıraları arası (UM1724, Şekil 5) | 63,50 mm | 63,50 mm | 0 | — | birebir |
| <!--v:el.uno-headers-->Uno R3 başlıkları deliklere göre: güç başlığının 1. pini, SCL ve D0 en yakın deliklerinden (UM1724'ün Uno uyumlu ölçüleri) | 13,97 / 3,56 / 2,54 mm | 13,97 / 3,56 / 2,54 mm | 0 | — | birebir |
| <!--v:el.lm35-tmp36-->LM35 / TMP36 çıkışı, nesnesi 60 / −10 °C'de (veri sayfaları: 10 mV/°C; 500 mV + 10 mV/°C) | 599,7 / 400,3 mV | 600,0 / 400,0 mV | +0,3 / −0,3 mV | ≈0 | ±10 mV |
| <!--v:el.ldr-led-->5 mm kırmızı LED (20 mA, 1,5 lm, 60° dağınık mercek) altında 4,2 cm'deki LDR, karanlık oda: I0/d² | 765 lx | 803 lx (zeminden yansıma dahil) | +39 lx | +5 % | ×0,4–×2,5 |
| <!--v:el.buzzer-->Aktif buzzer'dan 10 cm'de ses basıncı (veri sayfası 85 dB) ve ön yükselteçsiz mikrofon modülünün çıkışı (28 mV/Pa): 2√2·p·S | 85,0 dB, 28,4 mV t-t | 85,1 dB, 28,4 mV t-t | +0,1 dB; 0 mV | ≈0 | 15–40 mV |

**Test, kaynak, koşullar ve geçerlilik:** `CircuitAccuracyTests`, `MotorStartValidationTests`, `MosfetSwitchingValidationTests`, `StepperTests`, `RegulatorLoadValidationTests`, `EnergyBalanceTests`, `EncoderMotorWorldTests`, `AmbientSensingTests` ve sensör testleri. Referanslar: RC, RL ve LC devrelerinin analitik çözümleri, modelin kendi denklemlerinin ince adımlı çözümü, veri sayfaları (TI LM7805, SNOSBT0L), step motor için enerji yöntemi. Koşullar: devre değerleri satırlarda. Geçerlilik: [Devre](../fizik/01-devre.md) bölümünün geçerlilik aralığı.

### Manyetik kuvvet

Kalıcı mıknatıs: düzgün mıknatıslanmış silindirin yüzlerindeki manyetik yük, kalın çelik plakanın aynasındaki karşı görüntüsüyle (her yüz çifti diskin kapalı biçimli eksenel alanıyla); kaplama ve yüzey pürüzü için 0,02 mm temas aralığı. Solenoid ve tutucu elektromıknatıs: hava aralığı ile doyan demir yolunun (Fröhlich) manyetik devresi, akı bobinin akım × sarımından her aralıkta çözülür, kuvvet ko-enerjinin türevi.

| Durum | Referans | RobotWin | Fark |
|---|---|---|---|
| <!--v:mag.d84-->N42 disk Ø12,7 × 6,35 mm, çelik plakaya temas (K&J D84, Case 1) | 48,4 N | 50,9 N | +5,2 % |
| <!--v:mag.d82-->N42 disk Ø12,7 × 3,18 mm, temas (K&J D82) | 28,6 N | 30,9 N | +8,2 % |
| <!--v:mag.d82-paper-->Aynı disk, 0,76 mm kâğıt arayla | 13,3 N | 14,2 N | +7,1 % |
| <!--v:mag.ledex-b12-->Ledex B12 solenoid, dört görev çevrimi eğrisi (178–561 A·sarım, 0,64–5,08 mm strok; grafiğin 1 oz'dan büyük okunan 16 noktası) | veri sayfası | — | en çok −10,4 % |

**Test ve sınırlar:** `MagneticsTests` (dünyada mıknatıs çeliği kaldırır, alüminyumu bırakır; 12 V solenoid pistonunu yalnız enerjiliyken çeker). İki mıknatıs kutuplarına göre birbirini çeker ya da iter ve çevirir: biri ötekinin tam alanında yan yüzeyinin akım tabakasıyla (`MagnetPairTests`: yakında kuvvet enerjinin eğimiyle %0,1, uzakta iki dipolünküyle %0,4 içinde; tork m × B ile %0,4 içinde; etki ve tepki eşit); bobinin endüktansı ve pistonun geri EMK'sı devrede (bkz. Manyetik alan, indüksiyon); çok hafif bir parça bir adımda yüzeyi geçmesin diye çekiş o adımda aralığı kapatacak kadarla sınırlı.

### Manyetik alan

Akım taşıyan kablonun her düz parçası Biot–Savart'ın sonlu doğru parçası çözümüyle; bobin ve mıknatıs sonlu solenoidin kapalı biçimli alanıyla (Derby ve Olbert, Bulirsch'ün genel tam eliptik integrali), mıknatıs yan yüzündeki Br/μ0 yüzey akımıyla; Dünya'nın alanı ortamdan; hepsi üst üste. Telin parçasına etki I·dl × B, parça başına dört Gauss noktası, başka bir tele yakın parçalar aradaki boşluk kadar kısa alt parçalara bölünür.

| Durum | Formül | RobotWin | Fark | Bağıl | Tolerans |
|---|---|---|---|---|---|
| <!--v:em.wire-->10 A taşıyan 100 m'lik düz telin 10 mm yanında (μ0·I/(2π·r)) | 200,000 µT | 200,000 µT | 0 µT | ≈0 % | ±%0,0001 |
| <!--v:em.solenoid-->100 mm boyunda, 20 mm çapında, metrede 1000 amper-sarım solenoidin ortası (μ0·n·I·b/√(a² + b²)) | 1,2322 mT | 1,2322 mT | 0 mT | ≈0 % | ±%0,0000001 |
| <!--v:em.ampere-->1 m'lik iki paralel tel, 10 mm arayla, 10 A ve 10 A (aynı yön): kuvvet (Ampère, sonlu teller) | −1,98010 mN | −1,98010 mN | 0 mN | ≈0 % | ±%0,0001 |
| <!--v:em.ampere-repel-->Aynı teller, 10 A ve −10 A (ters yön) | 1,98010 mN | 1,98010 mN | 0 mN | ≈0 % | ±%0,0001 |
| <!--v:em.compass-->Dünyada Ø10 × 4 mm N42 diskin 28 mm üstündeki GY-271 pusula: mıknatısın katkısı (eksenel alan formülü) | 19125,6 mG | 19125,6 mG | 0 mG | ≈0 % | ±%3 |
| <!--v:em.faraday-->Ø10 × 5 mm N42 disk 500 sarımlı, Ø24 × 20 mm sargının içinden düşüyor: indüklenen gerilimin tepesi (kendi yolunun kapalı biçimli −dλ/dt'si) | 574,73 mV | 572,75 mV | −1,98 mV | −0,34 % | ±%3 |
| <!--v:em.transformer-->10:1 transformatör (L1 100 mH, L2 1 mH, k 0,999), 50 Hz, açık devre: gerilim oranı (ω·M/√(R1² + ω²·L1²)) | 0,09989 | 0,09989 | 0 | ≈0 % | ±%0,1 |
| <!--v:em.eddy-tube-->Ø10 × 10 mm N42 mıknatıs Ø26 × 2 mm bakır boruda düşüyor: son hızı (ince cidarın sürüklemesi σ·w·2π·a·v·∫B_ρ² dz) | 41,0 mm/s | 41,0 mm/s | 0 mm/s | +0,10 % | ±%5 |
| <!--v:em.eddy-levin-1-->Levin ve ark.'nın bakır borusu (iç yarıçap 7,85 mm, cidar 1,9 mm), bir Ø12,7 × 6,35 mm 6 g mıknatıs: düşme hızı (ölçüm, arXiv physics/0603270 Tablo I) | 7,40 cm/s | 6,35 cm/s | −1,05 cm/s | −14,2 % | ±%15 |
| <!--v:em.eddy-levin-2-->Aynı boruda iki mıknatıs yapışık (en yavaş düşen) | 6,40 cm/s | 5,95 cm/s | −0,45 cm/s | −7,0 % | ±%15 |
| <!--v:em.eddy-levin-3-->Üç mıknatıs yapışık | 7,20 cm/s | 7,42 cm/s | +0,22 cm/s | +3,1 % | ±%15 |
| <!--v:em.paschen-->1 mm hava aralığının delinme gerilimi, 1 atm (Paschen; ölçüme uyan Schumann formülü 24,36·pd + 6,72·√pd kV) | 4607 V | 5035 V | +427 V | +9,3 % | ±%10 |
| <!--v:em.hall-->Aynı diskin 10 mm üstündeki SS49E Hall sensörü: 5 V'ta çıkışı (eksenel alan, 2,5 V + 1,4 mV/G) | 2926,7 mV | 2926,7 mV | 0 mV | ≈0 % | ±%0,001 |

**Test ve sınırlar:** `MagneticFieldTests`: solenoidin eksen dışındaki alanı sarımlarının tek tek toplamıyla %0,001 içinde; mıknatısın eksenel alanı formülüyle birebir; dünyada 40 W ısıtıcının gidiş ve dönüş kabloları birbirini iter, her birine etki kendi ipinin Biot–Savart hesabıyla alanın tabanı içinde; mıknatısın alan çizgileri içinden geçip kapanır; doğrusal Hall sensörü (SS49E) kendi Z ekseni boyunca alanı besleme oranlı gerilim olarak verir, ±1000 G ötesinde doyar. Telin kendi alanının kendisine etkisi (çember kuvveti) yok; bobin demir çekirdeksiz (havada) sayılır. Bir tel çiftinin olası en büyük itişi hafif telin ağırlığının binde birinin altındaysa atlanır; tellerin alanı amper başına saklanır ve itiş bu taban kadar değişebilecek kadar oynadıklarında yeniden kurulur.

### Parçaların sıcaklığı

Elektrik parçaları kendi sıcaklıklarında çalışır: LED'in ışığı ve ileri gerilimi bağlantı sıcaklığıyla (Broadcom Moonstone, AV02-0129EN), seramik kondansatör sınıfıyla (EIA), elektrolitik değeri ve ESR'si soğukta, mikrodenetleyicinin saati rezonatörünün ya da kristalinin sıcaklığıyla, sıvı kristal ekranın tepkisi viskozitesiyle.

| Durum | Referans | RobotWin | Fark | Bağıl | Tolerans |
|---|---|---|---|---|---|
| <!--v:isi.led-red-->Kırmızı (AlInGaP) LED'in 75 °C bağlantıda ışığı, 25 °C'ye göre (veri sayfasının eğrisinden okunan) | 62,0 % | 62,7 % | +0,7 % | +1,1 % | ±3 puan |
| <!--v:isi.led-amber-->Kehribar LED, aynı | 45,0 % | 44,6 % | −0,4 % | −0,8 % | ±3 puan |
| <!--v:isi.led-vf-alingap-->2,0 V'luk LED'in ileri gerilim kayması, 20 mA, devrede 25 → 75 °C | −1,80 mV/K | −1,81 mV/K | −0,01 mV/K | −0,4 % | ±%15 |
| <!--v:isi.led-vf-ingan-->3,2 V'luk (InGaN) LED, aynı | −2,00 mV/K | −2,01 mV/K | −0,01 mV/K | −0,4 % | ±%15 |
| <!--v:isi.electrolytic-cold-->100 µF elektrolitik −40 °C'de: RC zaman sabiti, 1 kΩ (o sıcaklıktaki değeri) | 82,00 ms | 82,00 ms | 0 ms | ≈0 % | ±%2 |
| <!--v:isi.tuning-fork-->32,768 kHz diyapazon kristali −10 °C'de: günlük sapma (−0,034 ppm/K²) | −3,60 s/gün | −3,60 s/gün | 0 s/gün | ≈0 % | ±%0,5 |

**Test ve sınırlar:** `PartTemperatureTests`. X7R ve X5R ±%15 içinde, Y5V +%22/−%82 içinde; elektrolitiğin Z(−25)/Z(20) ≤ 4, Z(−40)/Z(20) ≤ 8; seramik rezonatör ±%0,2 (−20…80 °C), AT kristal ±10 ppm (−20…70 °C). Kondansatör eğrileri sınıflarının tipik eğrileridir, belirli bir üreticinin değil; rezonatörün sıcaklıkla değişimi veri sayfasının sınırına giden düz bir eğim olarak alınır.

## 9. Diğer programlarla karşılaştırma

Aynı senaryo, aynı boyutlar, kütleler, sürtünme ve adım, başka programlarda da koşturuldu. Her motor kendi temas modelinin analitik yanıtıyla karşılaştırılır: RobotWin'in yuvarlanma direnci kendi referansında, MuJoCo'nun yumuşak temasları ve yay–sönüm sekmesi kendisinde. Betikler `tools/compare/` klasöründe, RobotWin tarafı `EngineComparisonTests`.

**Katı cisim: RobotWin, MuJoCo 4.0.1 ve PyBullet** (1 ms adım; MuJoCo implicitfast ve eliptik sürtünme konisi, PyBullet 50 çözücü yinelemesi; sekmede RobotWin ve MuJoCo 0,25 ms):

| Senaryo | Teori | RobotWin | MuJoCo | PyBullet |
| --- | --- | --- | --- | --- |
| <!--v:cmp.incline-->30° eğimde kayan kutu, μk 0,30: ivme | 2,3563 m/s² | ≈0 % | +0,73 % | −0,28 % |
| <!--v:cmp.stopping-->1,5 m/s'den duran kutu, μk 0,45: mesafe | 0,25484 m | −0,15 % | −0,23 % | −0,30 % |
| <!--v:cmp.rebound-->0,5 m'den düşen çelik bilye, e 0,92: sekme yüksekliği | 0,4232 m | −0,10 % | +0,06 % (yay–sönümle ayarlı; MuJoCo 4.1.0) | +4,5 % (1 ms; 0,25 ms'de hiç sekmiyor) |
| <!--v:cmp.slide-roll-->2 m/s kayan top yuvarlanmaya geçer (5/7·v0) | 1,3927 m/s | −0,44 % | −0,35 % | 0,00 % |
| <!--v:cmp.cylinder-->10° eğimde yuvarlanan silindir: ivme | 1,0970 m/s² | ≈0 % | −0,17 % | +0,12 % |
| <!--v:cmp.pendulum-->Fiziksel sarkaç, 5°: periyot | 0,89769 s | ≈0 % | +0,01 % | +0,01 % |
| <!--v:cmp.dp-mode1-->İki çubuklu sarkaç, 1. kip (θ2/θ1 = +1,43): periyot | 1,28412 s | +0,01 % | +0,01 % | +0,01 % |
| <!--v:cmp.dp-mode2-->İki çubuklu sarkaç, 2. kip (θ2/θ1 = −2,10): periyot | 0,47890 s | +0,12 % | +0,10 % | +0,10 % |
| <!--v:cmp.free-body-->Torksuz asimetrik cisim, 5 s: açısal momentum / enerji kayması | 0 | 3,7·10⁻¹⁵ / 7,2·10⁻¹⁵ | 5,3·10⁻⁴ / 2,1·10⁻⁴ | 6,1·10⁻⁴ / 3,7·10⁻⁴ |
| <!--v:cmp.stack-top-->6 kutuluk yığın, 3 s: tepe yüksekliği (rijit 0,55 m) | 0,55 m | 0,54996 m | 0,54726 m | 0,54993 m |
| <!--v:cmp.stack-speed-->Aynı yığında en büyük hız | 0 | 9,1·10⁻¹⁵ m/s | 1,4·10⁻⁵ m/s | 5,9·10⁻⁵ m/s |
| 64 kutunun yığılması, 1 simülasyon saniyesinin süresi (aynı bilgisayar) | — | 132 ms | 152 ms | 136 ms |

İki çubuklu sarkacın kipleri M⁻¹K'nin özdeğerlerinden gelir; her kip kendi özvektörüyle 1°'de tek başına başlatılır (1 ms adımda periyotlar adım adım ölçülür). CoppeliaSim ve Gazebo fiziği bu motorlarla (Bullet, ODE, DART, MuJoCo) çözdüğünden eklemli zincir burada onlar yerine sınanır. Yuvarlanma direnci RobotWin'in malzeme çiftinden gelir (kauçuk–kauçuk 0,015); öbür iki motorda yoktur, onların yüzdesi kendi analitik yanıtlarına göredir. Süre satırında RobotWin büyük sahnelerde çekirdeklere dağılır; MuJoCo ve PyBullet tek iş parçacığında çalışır.

**Devre: RobotWin ve ngspice-47** (aynı SPICE dosyası, `CoreSim/tests/RobotTwin.CoreSim.Tests/Fixtures/Libs/compare.lib`; 27 °C, aynı en büyük adım):

| Devre | Referans | RobotWin | ngspice |
| --- | --- | --- | --- |
| <!--v:cmp.rc-->RC (1 kΩ, 1 µF, 5 V basamak): 1 ms ve 2 ms'de | 3,16060 / 4,32332 V | 3,16060 / 4,32332 V | 3,1606 / 4,32332 V |
| <!--v:cmp.rlc-->Seri RLC (10 Ω, 1 mH, 1 µF): ilk tepe ve zamanı | 8,02325 V, 100,611 µs | 8,02321 V (−0,002 %), 100,600 µs (−0,011 %) | 8,0234 V, 100,616 µs |
| <!--v:cmp.rectifier-->Yarım dalga doğrultucu (1N4148, 100 µF, 1 kΩ): 80–100 ms ortalama, tepe, dip | ngspice | 8,5244 / 9,2738 / 7,7645 V (−0,004 % / 0 / 0) | 8,52471 / 9,27379 / 7,7645 V |
| <!--v:cmp.ce-->Ortak emetörlü katın kolektörü (Gummel–Poon: IS, BF, BR, VAF) | ngspice | 6,3286 V (0 %) | 6,3286 V |
| <!--v:cmp.nmos-->Seviye 1 NMOS, doymada: savak gerilimi 10/1,02 | 9,80392 V | 9,80392 V | 9,80392 V |

Karşılaştırma bir hata buldu ve düzeltildi: BJT'nin doyma akımı (IS) sıcaklıkla ölçeklenmiyordu, yalnız Vt değişiyordu. Isınan transistörün Vbe'si silisyumdaki gibi ≈−2 mV/K düşeceğine ≈+2,3 mV/K yükseliyordu. Ortak emetörlü kat ngspice'tan %0,28 ayrılıyordu; artık IS, SPICE'ın yasasıyla (TNOM 27 °C, XTI, EG) ölçekleniyor ve fark sıfır.

**Kart: RobotWin'in DRC'si ve KiCad 10.0.8'in DRC'si** (motor sürücü kartı yerleştirilip yönlendirildi, sonra her seferinde bir kusur eklendi; RobotWin kartı KiCad projesi olarak dışa aktarır, `kicad-cli pcb drc` aynı kartı denetler, `tools/compare/kicad_drc.py`):

| Kart | RobotWin | KiCad |
| --- | --- | --- |
| Temiz | hata yok | hata yok |
| VBAT pedinden GND pedine yol | Kısa devre | shorting_items (ayrıca solder_mask_bridge) |
| VBAT yolunun 0,1 mm yanında GND yolu (kural 0,2 mm) | Yol-yol aralığı, Bağlanmamış | clearance, unconnected_items |
| 0,1 mm yol (en az 0,15 mm) | Minimum yol genişliği | track_width |
| Kenara 0,05 mm yol (en az 0,5 mm) | Kart kenarı, Bağlanmamış | copper_edge_clearance, unconnected_items |
| VBAT yolları kaldırıldı | Bağlanmamış (hat başına 1) | unconnected_items (eksik bağlantı başına 3) |
| Temiz kartın serigrafisi | pedde 2 parça (7 ped), çakışma 3 çift, kenarda 2 | silk_over_copper 7, silk_overlap 5 öğe (aynı 3 çift), silk_edge_clearance 2 |

Karşılaştırma dört eksik buldu, hepsi düzeltildi:
- Bir ağın hiçbir pedine bağlanmayan bakır parçası bağlantısız sayılmıyordu.
- İki parçanın serigrafisinin çakışmasına bakılmıyordu.
- Kart kenarının kestiği serigrafiye bakılmıyordu.
- Pedin üstündeki referans yazısına bakılmıyordu.

Ayrıca dışa aktarılan kartta referans yazıları parçayla dönüyordu; ters çevrilmiş parçanın referansı altına düşüyordu. RobotWin'in kendi Gerber'i ise yazıyı hep dik ve parçanın üstünde basar. Artık KiCad'deki referans RobotWin'in bastığı yerde, iki çıktının serigrafisi aynı.

**Kanat: RobotWin ve AVL 3.52** (Drela ve Youngren'in girdap kafesi programı; düz, burulmasız NACA 0012 kanatlar, kesitin kaldırma eğimi RobotWin'inki gibi derecede 0,11 (CLAF 1,003), Mach 0; RobotWin yan başına 4 şeritle; `tools/compare/avl_cases.py`):

| Kanat | AVL C_L 4° / 6° | RobotWin C_L 4° / 6° | Fark | AVL e | RobotWin e |
| --- | --- | --- | --- | --- | --- |
| <!--v:avl.ar4--><!--v:avl.ar4-e-->Dikdörtgen AR 4 | 0,2520 / 0,3770 | 0,2806 / 0,4208 | +11,3 / +11,6 % | 0,994 | 0,969 |
| <!--v:avl.ar6--><!--v:avl.ar6-e-->Dikdörtgen AR 6 | 0,2943 / 0,4403 | 0,3157 / 0,4735 | +7,3 / +7,5 % | 0,984 | 0,949 |
| <!--v:avl.ar10--><!--v:avl.ar10-e-->Dikdörtgen AR 10 | 0,3381 / 0,5061 | 0,3519 / 0,5278 | +4,1 / +4,3 % | 0,960 | 0,914 |
| <!--v:avl.taper--><!--v:avl.taper-e-->0,5 konik AR 8 | 0,3296 / 0,4934 | 0,3470 / 0,5205 | +5,3 / +5,5 % | 0,996 | 0,983 |

Taşıyıcı çizgi kanadı tek bir girdap çizgisine indirir; girdap kafesi veter boyunca da çözer ve küçük açıklık oranında daha az kaldırma bulur. Fark açıklık oranı küçüldükçe büyür (AR 10'da %4, AR 4'te %11). RobotWin'in e'si Glauert'ün çözümüyle %0,5 içindedir; AVL'nin Trefftz düzleminden hesapladığı e 0,96–1,00'dır. Model uçakların AR 6–10 kanatlarında kaldırma eğimi bu yüzden %4–8 yüksektir; bu, taşıyıcı çizgi modelinin bilinen sınırıdır.

## Açık kıyaslama dünyaları

`benchmarks/` beklenen sonuçlarıyla dünyalar taşır: API üzerinden başsız çalıştırılır ve her CI koşusunda teoriyle
karşılaştırılır (`BenchmarkWorldTests`; elle `python benchmarks/run.py`; [benchmarks/README.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/benchmarks/README.md)).
Her biri bir şablon ve ölçütleri teorinin değerini ve bir koşunun düşmesi gereken aralığı taşıyan bir deneydir; koşu tek bir
`junit.xml` ve her ölçütü teorisinin yanında gösteren bir tablo yazar.

| Kıyaslama | Teori | Ölçülen |
| --- | --- | --- |
| <!--v:bench.free-fall-->0,5 m düşen 50 mm'lik küp | √(2h/g) = 0,31928 s | 0,31929 s (+%0,003; havasızda 0,31903 s, 1 ms'lik adımın integrasyonu) |
| <!--v:bench.pendulum-->30°'den bırakılan sarkaç şablonu | 2π√(I/(m·g·h)) · 2K(sin 15°)/π = 1,1091 s | 1,1088 s (−%0,03) |
| <!--v:bench.hydraulic-->PLC'nin sürdüğü Ø40 mm silindir | Q/A = 0,14308 m/s, emniyet valfinin 110 bar'ı | 0,14308 m/s, 110 bar |
| <!--v:bench.paper-drop-->1,5 m'den üç eğimle A4 kâğıt | 1,43 s'den sonra iner, 12°'yi geçer, durgun yatar | 1,74, 1,79, 2,17 s; 19°, 28°, 59° |
| <!--v:bench.pushed-block-->5 N'la itilen 1 kg çelik blok, μ = 0,3 | a = F/m − μ·g: 0,2 m'de 0,44097 s | 0,4407 s (−%0,05) |
| <!--v:bench.incline-->30°'lik iki rampada blok: sürtünmesiz ve μ = 0,2 | a = g·(sin θ − μ·cos θ): 0,4 m'de 0,40386 ve 0,49954 s | 0,4036 s (−%0,05); 0,4993 s (−%0,04) |
| <!--v:bench.rolling-sphere-->5 N'la itilen 1 kg Ø50 mm çelik bilye | a = F/(1,4·m): 0,3 m'de 0,40988 s (yuvarlanma direnci en çok +%0,2) | 0,4100 s (+%0,04) |
| <!--v:bench.atwood-->Menteşeli 1 kg makaradan geçen dünya ipinde 1 ve 1,5 kg | a = (m₂ − m₁)·g/(m₁ + m₂ + m_p/2): 0,2 m'de 0,49462 s | 0,4944 s (−%0,05) |
| <!--v:bench.stack-->10 g çelik pulun üstünde 10 kg blok (1000:1) | blok pulun 5 mm'deki üst yüzünde durur, pul kıpırdamaz | tabanı 4,998 mm, pulun yolu 0,001 mm |
| <!--v:bench.heated-block-->Havada 10 s boyunca 20 W alan 100 g alüminyum blok | ΔT = P·t/(m·c) = 2,2297 K | 2,2273 K (−%0,11) |
| <!--v:bench.magnet-poles-->100 mm arayla eş eksenli N42 diskler: zıt ve aynı kutuplar | iki diskin manyetik yük tabakalarından kesin kuvvet (dipolün %0,83 altı): 1 mm'de 0,07725 s çekilerek, 0,07777 s itilerek | çekilen 0,0774 s (+%0,13), itilen 0,0779 s (+%0,13) |
| <!--v:bench.cooling-ball-->25 °C durgun havada soğuyan 80 °C'lik 25 mm alüminyum bilye | Yovanovich'in bağıntısı (√A üzerinden Nu = 3,545 + 1,023·F·Ra^¼) ve ışınım: 100 s sonra 74,55 °C | 74,58 °C |
| <!--v:bench.terminal-speed-->45 m'den düşen 40 mm'lik, 2,7 g'lık top | √(2·W/(ρ·C_D·A)) = 8,717 m/s, Clift ve Gauvin'in eğrisinden C_D 0,462 (Re 22 500) | 8,703 m/s (−%0,16) |
| <!--v:bench.magnet-in-tube-->Dik bakır boruda (Ø26 × 2 mm) düşen 5,89 g'lık N42 mıknatıs | σ·w·2π·a·v·∫B_ρ² dz = m·g: 0,2479 m/s | 0,2481 m/s (+%0,08) |
| <!--v:bench.mutual-inductance-->100 Hz'de sürülen bobinin (500 sarım, Ø40 × 20 mm) ekseninde 30 ve 60 mm ötede eş iki bobin, biri de eksene dik | ω·M·Î, M Maxwell'in halka bağıntısının iki sargı boyunca integrali: 6,2524 ve 1,2416 mV; dik bobinde 0 | 6,2465 mV (−%0,09), 1,2405 mV (−%0,09); dik bobinde 0 |
| <!--v:bench.heat-conduction-->5 W alan bakır küp, çelik küp ve 25 °C'de tutulan bakır küp, 20 mm'lik, lehimli | P·(L/kA + lehim + bakırın içi), havanın aldığı düşülmüş: 30,722 °C | 30,731 °C |
| <!--v:bench.friction-heat-->0,2 N·m sürtünmeyle 100 rad/s dönen 200 g bakır disk ve eş yatağı, 10 s; yanında sürtünmesiz bir çift | ΔT = τ·ω·t/(2·m·c) = 1,2987 K; sürtünmesiz çiftte 0 | disk 1,2971 K (−%0,13), yatak 1,2971 K; sürtünmesiz çift soğuk |
| <!--v:bench.gear-pair-->90°/s ile dönen 20 dişli çark 40 dişli bir çarkla kavrar, bir başkasının 3 mm açığında durur | çeyrek tur 1 s ve ters yönde 2 s; ayrılan çark durur | 1,0000 s ve 2,0000 s; ayrılan çark kıpırdamaz |

## Sizin modeliniz için

Bu tablolar çözücülerin doğruluğunu gösterir; sizin modelinizin gerçeğe yakınlığı ayrıca ağınıza, mesnetlerinize ve parça verilerinize bağlıdır:

- **FEM:** Her gerilme sonucu ağın kalitesini notlarına yazar: en-boy oranı (düzgün dörtyüzlüde 1), ölçekli Jacobian (1 düzgün, 0 yassı) ve eğri elemanların Jacobian oranı. En-boy oranı 10'un üstünde, ölçekli Jacobian ya da Jacobian oranı 0,1'in altında olan eleman varsa sayısını ve en kötüsünün yerini bir uyarıyla verir; oradaki gerilmeye güvenmeyin, eleman boyunu küçültün. **Doğruluk** **Otomatik**'teyken dayanımının %5'inden çok zorlanan her parçanın en zor anı, en zorlanan yerde yarı boy elemanla yeniden çözülür; en büyük gerilme %5'ten az değişene kadar ağ orada incelir. Keskin bir iç köşede gerilme her ince ağda büyür: böyle bir sonuç "ağla yakınsamıyor" diye yazılır, köşeyi yuvarlatın. **Ağ yakınsaması denetimi** öbür parçaların en kötü anını daha kaba iki ağla da çözer ve farkı yazar. Yükler parçaya ağdan bağımsız girer: yüz yüze temas değdiği yüze, kenar ve nokta temasları parçanın oradaki kalınlığının yarısı kadar çevreye, eklem de bağlandığı yerin çevresine yayılır. Daha dar yerdeki ezilme bu gerilmede yoktur. **.inp dışa aktarma** aynı durumu CalculiX, ANSYS ya da Abaqus'ta çözmeniz için yazar.
- **CFD:** 3B analizin notlarındaki ızgara belirsizliği (GCI) ve y+ değerine bakın.
- **Parça yayılımı:** datasheet değeri tipik değerdir; klon servo ve motorlar akımda %30–40 sapabilir. Render'daki belirsizlik bandı bu aralığı çizer.
- **Zaman adımı:** Render'daki **Zaman adımı denetimi** koşunun ilk 2 saniyesini fiziğin yarım adımıyla yeniden çalıştırır ve parçaların yolunun ve kaydedilen her büyüklüğün ne kadar değiştiğini yazar. Yarı örtük Euler birinci derece olduğundan bu fark, koşunun kendi adım hatasının ölçüsüdür: %2'nin altı adımdan bağımsız, %10'a kadar az duyarlı sayılır; %10'un üstündeyse daha yüksek doğrulukla render alın. Titreşen, çok az değişen ya da sayı olan kanallar (temas sayısı) karşılaştırılmaz: adımdan bağımsız olarak koşudan koşuya değişirler. **Doğruluk** **Otomatik**'teyken adım zaten böyle seçilir (koşunun bütünü iki adımla karşılaştırılır; ölçüt nesnelerin yolu ve parçaların en büyük yüküdür) ve bu sekmede kalan fark yazar.

Render bu ölçülerin hepsini kaydının başında **Sayısal belirsizlik** başlığı altında bir arada yazar: zaman adımı, gerilme ağları, akış ızgarası (GCI) ve parça toleransları.

Render penceresinin **Doğruluk** sekmesi aynı ölçüleri rapor olarak gösterir: en üstte koşunun kararı (denetimlerin en kötüsü), altında her denetim bir satır: değişimini %2 ve %10 sınırlarına karşı gösteren bir çubuk, kararı rengiyle (yeşil bağımsız, sarı az duyarlı, kırmızı duyarlı) ve bağımsız değilse ne yapılacağı (doğruluğu bir kademe yükseltmek, parçanın ağını inceltmek, akış ızgarasını inceltmek).

![Doğruluk sekmesi: zaman adımına az duyarlı bir büyüklük ve önerisi](../images/render-accuracy.png)
