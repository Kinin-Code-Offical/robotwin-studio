# Ters bağlanan besleme

26.12.2026

## Bugün

- Kütüphanedeki 106 besleme uçlu parçaya 5 V ters verildi. Hiçbiri bozulmadı: 68'i ters yönde kendi çalışma akımını çekti, 38'i neredeyse hiç akım çekmedi.
- Hiçbir bulgu beslemenin ters olduğunu söylemiyordu; modülün neden çalışmadığı görünmüyordu.

## Veri sayfaları

- Bir yonganın toprağından beslemesine alt katmanının diyodu vardır. Sayfaların çoğu bu yüzden beslemeye en az −0,3 V der.
- Pololu'nun TB6612FNG kartında motor beslemesi ters gerilime karşı korumalıdır, VCC değildir. DRV8833 kartında VIN korumalıdır. A4988 ve DRV8825 kartlarının sayfasında koruma yazmaz.
- HC-SR501'in girişinde seri bir diyot vardır.

## Karar

1. **Yongalı her parçanın beslemesinde alt katman diyodu vardır** (`SubstrateDiode`): 0,7 V ve 1 Ω. Doğru beslemede hiçbir şey çekmez.
2. **Isınır ve yanar.** 10 mJ/K ve 120 K/W ile hesaplanır, 250 °C'de yanar; beslemesi arasında 10 Ω kalır (`supply_reversed`). Akımı sınırlı bir kaynakta sağ kalır.
3. **Yanan parça ölüdür.** Algılayıcısı okunmaz, veri yolunda yanıt vermez; doğru bağlansa da onarılana kadar çalışmaz.
4. **Kartta yanan, kartın o parçasıdır**: VIN'den verilirse regülatörü, 5V pininden verilirse mikrodenetleyicisi.
5. **Korumalı girişe diyot konmaz**: TB6612FNG'nin VM'i, DRV8833'ün VM'i, HC-SR501. Joystick'te yonga yoktur.
6. **Arıza tespiti `SUPPLY_REVERSED` der.** Devre hiç çalıştırılmadan da çizimden görülür: besleme ucu toprağa, toprak ucu beslemeye bağlıysa.
7. **SPICE dışa aktarımı** diyodu eşiğinin üstünde düz giden bir akım kaynağı (B öğesi) olarak yazar.

## Sınırlar

- 1 Ω, 10 mJ/K, 120 K/W, 250 °C ve kalan 10 Ω hiçbir sayfada yoktur. Küçük bir kılıfın ve bir santimetrelik bağ telinin olağan değerleridir, kabuldür.
- Yongaların arasındaki farklar (kılıf, kıyılmış bakır) sayılmaz.
- Ters beslemede sinyal pinlerinden geçen akım yalnız kartların pinlerinde hesaplanır.

## Doğrulama

`ReversedSupplyTests`: akım, sınırlı ve güçlü kaynakta ısınma, kütüphanedeki her parça, kartların besleme uçları, devrede ve dünyada yanan algılayıcı, çizimden bulgu, korumalı girişler.
