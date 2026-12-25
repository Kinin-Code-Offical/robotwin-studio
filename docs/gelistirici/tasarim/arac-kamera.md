# Araçtaki kamera ve kamera modülünün API'si

26 Aralık 2026. Montaj sayfasındaki araca (robot araba, quadcopter) ve çıplak devreye konan kamera modülünün, ve her kamera
modülünün API'den okunmasının koddan önceki tasarımı.

Çekirdek: `Automation/RunnerCameras.cs` (yeni), `Automation/WorldRunner.Cameras.cs`, `Automation/VehicleRunner.cs`,
`Automation/CircuitRunner.cs`, `Automation/ModuleSensor.cs`, `Sandbox/Sensing/CameraUnit.cs`,
`Sandbox/Sensing/CarriedSensors.cs`, `Mechanics/Assembly.cs`, `Sandbox/ProjectAssembly.cs`.

## Bugün

- Dünyadaki kamera modülü çalışıyor: ESP32 çizimi `esp_camera_fb_get` ile kare istiyor, koşu merceğin gördüğünü çiziyor. Aynı
  modül bir araca ya da çıplak devreye konunca yok: `esp_camera_init` hata veriyor, çizim "kamera bulunamadı" diyor.
- Araçta montaj yeri de yok: kamera öteki modüllerin arasına diziliyor.
- `sensor.list` hiçbir yerde kamera modülünü saymıyor. Kamerasını dışarıdan (Python'dan, bir Pi gibi) okumak isteyen, modülün
  yanına ayrıca `sensor.add` ile kusursuz bir kamera koymak zorunda; modülün pozlaması, gürültüsü ve merceği okunamıyor.

## Karar

1. **Tek yol.** Çizimin isteklerini kameraya bağlayan ve isteneni çizen kod `WorldRunner`'dan `RunnerCameras`'a taşınır; dünya,
   araç ve çıplak devre aynı sınıfı sürer. Dünyadaki koşular aynı kalır.
2. **Yeri.** `SensorKind.Camera`: araca konan kamera kendiliğinden güvertenin önüne, öne bakacak biçimde oturur, önde
   ultrasonik modül varsa onun üstüne. Yeri ve yönü öteki algılayıcılar gibi değişir. Eski dosyalarda modül olarak duran kamera
   yerinde kalır ve oradan bakar. Proje bir dünyaya alınınca kamera aynı yükseklikte bir ayağın üstünde durur.
3. **Ne görür.** Arenayı: zeminin çizgilerini, duvarları kendi yükseklikleriyle, engelleri, itilen kutuları. Araç kendi
   gövdesini görmez (LiDAR'daki gibi). Aydınlık odanınkidir; araç dönerken kare bulanır ve eğilir.
4. **Çıplak devrede** çevre yoktur: kamera boş bir ufku görür. `esp_camera_init` başarılıdır, kareler kamera hızında gelir.
5. **Besleme.** Dünyadaki eşik: VCC anma geriliminin %80'inin altındaysa kamera yok gibidir.
6. **Bir kameranın bir okuyanı vardır.** Kareyi bir çizim alıyorsa `sensor.read` çizimin son aldığı kareyi verir, koşu değişmez.
   Kamerayı hiçbir çizim sürmüyorsa okuyan API'dir: okuma, kameranın hızının izin verdiği yeni kareyi çektirir.
7. **API.** `sensor.list`'te `camera` türü: dünyada `<nesne>.camera`, araçta ve devrede refdes. Okuması `sensor.add`'in
   kamerasıyla aynı adlarla (`width`, `height`, `encoding`, `data`), üstüne modülün kendi bildikleri: pozlama, kazanç, kare
   sayısı, hızı.

## Sınırlar

- Kare düz renk ve gölgeyle çizilir (başsız koşudaki gibi); uygulamanın Montaj sayfası da bunu kullanır.
- Aracın kendi gövdesi ve tekerlekleri karede görünmez.
- Kameranın eğimi yoktur; yatay bakar. Eğim, araçtaki yerleşimin API'siyle birlikte ayrı bir iş.

## Doğrulama

- Odada duran araçta duvarın kenarları karede iğne deliği formülünün söylediği satır ve sütunda.
- Araç dönünce kare döner: bir engel, dönüş açısı kadar kayar.
- ESP32 çizimi araçta ve çıplak devrede kareyi alır; beslemesiz kamerada başlatma hatası alır.
- Çizimi olmayan kamera API'den kamera hızında okunur; çizimi olan kamerayı okumak koşuyu değiştirmez.
- Proje dünyaya alınınca aynı yerdeki kamera aynı kareyi görür.
- Dünya kamerasının sınamaları değişmeden geçer.
