# Araçtaki LiDAR ve algılayıcı modüllerinin API'si

25 Aralık 2026. Montaj sayfasındaki araca (robot araba, quadcopter) ve çıplak devreye konan LiDAR modülünün, ve kartın okuduğu
algılayıcı modüllerinin API'den okunmasının koddan önceki tasarımı.

Çekirdek: `Sandbox/Sensing/LidarUnit.cs` (yeni), `Sandbox/Sensing/CarriedSensors.cs`, `Mechanics/World3D.cs`,
`Mechanics/Mechatronics.cs`, `Mechanics/Assembly.cs`, `Sandbox/ProjectAssembly.cs`, `Automation/ModuleSensor.cs` (yeni),
`Automation/VehicleRunner.cs`.

## Bugün

- Dünyadaki LiDAR modülü sahneye ışın atıyor, LD06 noktalarını UART'tan akıtıyor, A1 isteklere yanıt veriyor. Aynı modül bir
  araca ya da çıplak devreye konunca susuyor: tarama yok, TX'inden tek bayt çıkmıyor. Kitaplığı çalışan bir çizim "LiDAR bağlı
  değil" diyor.
- Araçta montaj yeri de yok: `SensorKind` çizgi, engel, ultrasonik ve IMU'dan ibaret; LiDAR güvertedeki öteki modüllerin arasına
  diziliyor.
- Pusula ve GPS'in aynı eksiği `CarriedSensors` ile kapandı; LiDAR onlardan ayrı olarak çevresini görmek zorunda.
- Dünyadaki LiDAR, çizgi, GPS, pusula ve IMU modüllerinin ölçtüğünü pencere gösteriyor, API veremiyor. `sensor.list` yalnız
  uzaklık modülünü ve kodlayıcıyı sayıyor.
- Araca `sensor.add` ile takılan LiDAR'ın ve uzaklık algılayıcısının ışını arenayı kuş bakışı bir düzlemde arıyor: duvarların
  tepesi yok, eğik ışın düz ışın kadar uzağa gidiyor, içi boş bir modelin ağzı kapalı, cam ışığı geçirmiyor. 3,2 × 2,4 m odada
  0,3 m duvarla rastgele 3904 ışının 783'ü yanlış yerde bitiyor.

## Karar

1. **Tek LiDAR.** Taramayı, UART'ı, A1'in isteklerini ve açılışını dünyadaki `WorldSensing` içinden `LidarUnit`'e taşı; dünya,
   araç ve çıplak devre aynı sınıfı sürer. Dünyadaki koşular aynı kalır.
2. **Yeri.** `SensorKind.Lidar`: araca konan LiDAR kendiliğinden güvertenin ortasına, 3 cm üstüne oturur (quadcopter'de 2 cm);
   yeri ve yönü öteki algılayıcılar gibi değişir. Eski dosyalarda modül olarak duran LiDAR modül yerinde kalır ve oradan tarar.
   Proje bir dünyaya alınınca LiDAR aynı yükseklikte bir ayağın üstünde durur.
3. **Ne görür.** Aracın kendi gövdesi dışındaki her şeyi: arenanın duvarlarını kendi yükseklikleriyle, engelleri, yokuşu,
   içe aktarılan modelleri kendi yüzeyleriyle, itilen kutuları, zemini. Dönüş gücü yüzeyin yansıtmasından, dünyadaki gibi.
   `sensor.add`'in araçtaki ışınları da aynı yoldan geçer.
4. **Duvarın üstünden bakan LiDAR.** Hazır arenaların duvarı 8 cm, robotun üstündeki LiDAR'ın düzlemi daha yüksekte: gerçekte
   de duvarları göremez. Duvar sonsuz yükseltilmez; koşu başında `lidar_over_walls` uyarısı iki yüksekliği söyler.
5. **Çıplak devrede** çevre yoktur: modül döner, paketlerini yollar, her nokta "dönüş yok" der. Susmak bozuk modül demektir.
6. **Besleme.** Dünyadaki eşikler: VCC anma geriliminin %85'inin altındaysa ya da MOTOCTL 1,5 V'un altındaysa durur.
7. **API.** Kartın okuduğu her modül `sensor.list`'te: dünyada `<nesne>.lidar`, `.line`, `.gps`, `.compass`, `.imu`, araçta ve
   devrede refdes. `sensor.read` modülün kendi yongasının son ölçtüğünü verir, gürültüsü ve kusurlarıyla; LiDAR'ınki
   `sensor.add`'in LiDAR'ıyla aynı adlarla (`ranges`, `angle_min`, `angle_increment`, `range_min`, `range_max`).

## Sınırlar

- Kamera araçta yine görüntü vermez: görüntüyü çizen pencere ve render dünyaya bağlı. Ayrı bir iş.
- Aracın kendi direği ya da tekerleği ışını kesmez; dünyadaki LiDAR da kendi montajını görmez.
- Çok kanallı tarayıcı araçta da çalışır, UART'ı yoktur (dünyadaki gibi).
- Çizgi izleyenin ve ultrasonik modülün araçtaki kendi modelleri değişmez.

## Doğrulama

- Odada duran araç: her açıdaki uzaklık odanın kapalı formülünü modülün gürültüsü içinde tutar, araç dönünce tarama döner.
- LD06'nın TX ucundaki gerilim 8N1 olarak geri okunur; sağlama toplamı tutar, noktalar odanın duvarlarıdır.
- Aynı yere `sensor.add` ile konan LiDAR aynı uzaklıkları verir.
- Beslemesi kesilen modül susar, geri gelince yeniden başlar; çıplak devrede her nokta "dönüş yok".
- Rastgele yönde binlerce ışın odanın duvarını, duvarın üstünü ve zemini kapalı formüldeki uzaklıkta ve normalle bulur.
- Dünya koşularının LiDAR sınamaları değişmeden geçer.
