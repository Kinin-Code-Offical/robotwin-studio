# Aracın ve devrenin kendi modülleri: okuma, sıfır hatası, hız

26 Aralık 2026. Montaj sayfasındaki aracın ve tek başına bir devrenin GPS, pusula, MPU-6050 modüllerinin ve motorlarının
API'den okunması, dünyadakilerle aynı modeli kullanması ve aracın istenen hızda gitmesinin tasarımı.

Çekirdek: `Sandbox/Sensing/CarriedSensors.cs`, `Automation/ModuleSensor.cs`, `Automation/Sensors.cs`,
`Automation/VehicleRunner.cs`, `Mechanics/Mechatronics.cs`.

## Bugün

- Araçtaki ve devredeki GPS ile pusula, çizime değer veriyor ama `sensor.list`'te yok. Motorların açısı ve hızı da yok; dünyada
  her motorun `encoder`'ı var.
- Araçtaki MPU-6050 kusursuz: sıfır noktası kaymıyor, ısınmıyor. Dünyadaki aynı parça 40 mg ve 3 °/s kayar, açıldıktan sonraki
  dakikalarda ısınarak sürüklenir. Kalibrasyonu unutulmuş bir çizim araçta doğru, gerçekte yanlış çalışır.
- Araçtaki pusula ve GPS, aracın ortasında ve araçla aynı yöne bakıyor sayılıyor. Güvertede 90° dönük duran pusula, dönük
  olduğunu bilmiyor.
- Dünyadaki pusula, IMU ve GPS, beslemesi kesildikten sonra da "beslendim, ölçtüm" diyor.
- `drive.differential` m/s ister, ama araçta bunu `max_speed`'in (0,6 m/s sayılır) payı olarak göreve çevirir: 0,15 m/s istenen
  araç 0,21 m/s gider, pil zayıfladıkça yavaşlar.

## Karar

1. **Tek model.** Araçtaki ve devredeki MPU-6050, dünyadakinin `ImuModel`'ini sürer: her yonganın kendi sıfırı, sürüklenmesi,
   ısınması. Tohum koşunun tohumundan ve refdes'ten gelir.
2. **Yerinden ölçer.** Pusula, GPS ve IMU kendi ayağının yerini, dönüklüğünü ve hızını alır (`MechatronicSystem.MotionOf`);
   kopan modülle birlikte gider.
3. **Okuma.** GPS, pusula, IMU refdes adıyla, dünyadaki modüllerle aynı alanlarla okunur. IMU'nun bugünkü `value` ve `triggered`
   alanları kalır. Motor ve servolar `<refdes>.encoder`. `fusion.ekf` araçta da kendi modülleriyle çalışır.
4. **Besleme.** Üç ortamda da beslemesi kesilen modül `powered: false`, `valid: false` der. Dünyada hiçbir kartın okumadığı IMU ve
   pusula bugünkü gibi beslemesiz de değer verir.
5. **Hız.** `mode: speed` (varsayılan) araçta tekerleği istenen hızda tutar: görev oranını motorun hızı belirler, bir robotun
   kodlayıcılı hız döngüsü gibi. `max_speed` ya da `mode: voltage` verilirse bugünkü pay davranışı kalır. `actuator.set`
   tekerlek motorunda `speed` de alır. Tek yönlü sürücüde yavaşlamak boşa bırakmaktır; motoru H köprüsünün iki
   çıkışı arasında olan araç geri de gider ve fren yapar.

## Sınırlar

- Araçtaki modüllerin yanındaki akımların manyetik alanı pusulaya eklenmez; dünyada eklenir.
- Hız döngüsü tekerleği tutar: kayan lastik aracı yavaşlatır.
- Algılayıcı arızaları (`sensorfault`) dünyadaki nesnelerindir.

## Doğrulama

`CarriedReadingsTests`: modüller ve motorlar adlarıyla okunur; 0°, 90° ve −37° dönük pusula kendi eksenlerindeki alanı 2 mG
içinde okur; 59 yongada sıfır hatası 40 mg ve 3 °/s'nin %20'si içinde, bir dakikada ısınma kapalı formda; beslemesi kesilen modül
susar, dünyada da devrede de; gidilen yol kodlayıcının söylediğidir; istenen hız dolu ve boş pilde %5 içinde tutulur.
