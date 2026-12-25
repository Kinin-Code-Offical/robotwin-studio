# SLAM ve konum süzgeci robotun kendi modülleriyle

26 Aralık 2026. `fusion.slam` ve `fusion.ekf`'in, dünyaya sonradan takılan ideal algılayıcıların yanında robotun üstündeki
gerçek modüllerle (LD06, RPLIDAR, MPU-6050, NEO-6M, HMC5883L) de çalışmasının tasarımı.

Çekirdek: `Automation/ApiSession.Fusion.cs`, `Automation/SlamLidar.cs` (yeni), `Automation/ModuleSensor.cs`.

## Bugün

- `sensor.list` robotun LiDAR modülünü sayıyor, `sensor.read` turunu veriyor, ama `fusion.slam` ona "a LiDAR sensor" diyerek
  hayır diyor: yalnız `sensor.add` ile takılanı alıyor. Robotunun kendi LiDAR'ıyla harita çıkarmak isteyen, aynı yere ideal bir
  ikincisini takmak zorunda. Araçta SLAM hiç yok.
- Çok katmanlı bir LiDAR'da (`layers`) bütün katmanların uzaklıkları düz bir taramaymış gibi haritaya giriyor: her katmandan
  birkaç ışın kalıyor, aşağı bakanların zemine değdiği yerler duvar oluyor. 15 katmanlı LiDAR'la 3 m'lik odada duran robotun
  haritası 14 hücre, bir kısmı duvardan 22 cm uzakta.
- `fusion.ekf` da modüllerin ölçtüğünü almıyor.

## Karar

1. **Aynı yöntem, iki kaynak.** `lidar` hem `sensor.add`'in LiDAR'ı hem de bir modülün adı olabilir (`<nesne>.lidar`, araçta
   refdes). Dünyada da araçta da koşar.
2. **Modülün turu bir kez kullanılır.** Modül saniyede 5–13 tur atar; süzgeç daha sık adım atıyorsa aradaki adımlarda yalnız
   odometri işler. Aynı turu yeniden saymak onu olduğundan güvenilir gösterir. Koşudan önce başlamış tur sayılmaz.
3. **Dönerken yol alan robot.** Bir turun ilk ve son noktası arasında robot yer değiştirir. Her nokta, ölçüldüğü andaki
   konumdan robotun şimdiki konumuna odometriyle taşınır; gerçek sürücülerin yaptığı da budur. Gerçek konum kullanılmaz.
4. **Dönüşü olmayan ışın** modülde "boş" demek değildir: koyu yüzey, çok yakın cisim ve menzil dışı aynı görünür. Haritada boş
   yer açmaz. `sensor.add`'in LiDAR'ında menzil içinde bir şey olmadığı kesindir, o açar.
5. **Tek katman.** Çok katmanlı tarayıcının yalnız ufka en yakın katmanı alınır, uzaklığı yatay izdüşümüyle.
6. **`drive`** modülde modülün kendisini yol boyunca götürür; bağlı olduğu robot onunla gelir.
7. **Konum süzgeci.** `imu` ve `gps` modül olabilir; GPS'in yalnız yeni düzeltmeleri girer. MPU-6050 yönünü bilmez: `compass`
   verilirse yön ondan, verilmezse yalnız jiroskoptan ve yoldan gelir.

## Sınırlar

- Eğilen robotta tarama düzlemi de eğilir; harita düz sayılır.
- Hareket eden cisimler haritada iz bırakır.

## Doğrulama

- Dört duvarlı odada LD06 ve A1 modülüyle haritanın duvarları gerçek duvarlara 5 cm'den yakın, konum hatası odometrinin tek
  başına biriktirdiğinden küçük.
- Saniyede 2 radyan dönen robotta harita 1 cm içinde. Noktalar taşınmadan aynı koşu 16 cm kayıyor.
- Beslemesi kesik modül tur vermez, sonuç bunu söyler.
- Çok katmanlı tarayıcı boş zeminde duvar çizmez.
- NEO-6M, MPU-6050 ve HMC5883L taşıyan robotta yön pusulayla 1,5° içinde; konum hatası GPS'in kendi sapmasından büyük değil.
- `sensor.add`'in tek katmanlı LiDAR'ının, GPS'inin ve IMU'sunun sonuçları değişmez.
