# Robot tanımındaki algılayıcılar

24 Aralık 2026. URDF ve xacro ile gelen bir robotun kamera, derinlik, temas ve çok katmanlı lazer algılayıcıları için koddan
önceki tasarım.

Çekirdek: `Formats/UrdfSensors.cs` (okur), `Sandbox/RobotSensor.cs` (dünyada durur), koşunun algılayıcıları ve ROS bağlantısı.

## Bugün

- Tanımın `<gazebo><sensor>` öğelerinden yalnız lazer tarayıcı ile IMU okunuyor. 19 açık depodaki robot dosyalarında
  25 kamera, 5 derinlik kamerası ve 33 temas algılayıcısı "henüz yok" notuyla dışarıda kalıyor.
- Okunan ikisi de yalnız uygulamanın ROS bağlantısında yaşıyor (`RosWorldLink.Sensors.cs`). `sensor.list` robotun hiçbir
  algılayıcısını göstermiyor; API ve Python ile çalışan biri aynı taramayı `sensor.add` ile elle yeniden tarif ediyor.
- Çok katmanlı bir tarayıcının yalnız yatay taraması alınıyor.

## Karar

1. **Tek kaynak.** Robotun algılayıcıları koşunun algılayıcılarıdır: `SensorRegistry`, dünyadaki her `RobotSensor` için
   kendi türünden bir algılayıcı kurar. `sensor.list`, `sensor.read`, `sensor.record`, `observe` ve Python onları tanımdaki
   adlarıyla görür; listede ROS konusu, çerçevesi ve hızı da yazar. Aynı ad ikinci kez gelirse sonuna numara alır.
2. **Türler.** `camera` ve `wideanglecamera` renkli görüntü, `depth`/`depth_camera` derinlik, `rgbd`/`rgbd_camera` ikisi
   birden, `contact` ve `bumper` temas, `ray`/`lidar` düşey taramasıyla. Eklentisi `libgazebo_ros_range` olan bir `ray`
   uzaklık algılayıcısıdır (`range`): demetindeki en yakın şey. Öteki türler (`sonar`, `gps`, `force_torque` …) eskisi gibi
   notta söylenir.
3. **Temas algılayıcısı** `sensor.add` ile de eklenir (`type: "contact"`): parçaya değen her yüzey için kim, nerede, hangi
   yönde ve kaç newton; toplam kuvvet ve değiyor mu.
4. **Yakın sınır.** Bir kameranın `<clip><near>` uzaklığından yakındaki yüzey çizilmez; yoksa kamera kendi kutusunun içini
   görür. API'nin kamera türleri bunu `range_min` ile alır. Kamera, iğne deliğinin ya da yakın sınırının içinde kaldığı parçaları
   görmez, robotun ötekilerini görür: bilek kamerası parmakları görür.
5. **ROS.** Renkli görüntü `sensor_msgs/Image` (rgb8), derinlik 32FC1 (metre), yanında `sensor_msgs/CameraInfo`; tanım
   istiyorsa `sensor_msgs/PointCloud2`; uzaklık `sensor_msgs/Range`; temas `gazebo_msgs/ContactsState`. Konular eklentinin yazdığı adlardır
   (`cameraName` + `imageTopicName`, `~/image_raw:=…`, `<topic>`).
6. **Hız.** Görüntüyü bu bilgisayarın çekirdekleri ışın atarak çizer. Bütün kameralar birlikte saatin en çok dörtte birini
   alır: bir kare `c` sürdüyse sonraki kare en erken `3c` sonra çizilir ve sıra en çok bekleyenindir. Zamanı gelen kare
   atlanır, simülasyon yavaşlamaz. API'den okunan kare her zaman o anın karesidir.

## Sınırlar

- Mercek bozulmasının k3 terimi modelde yok; sıfır değilse notta söylenir.
- Tanımdaki çözünürlük aynen kullanılır. `sensor.add`'in 640 × 480 sınırı yalnız elle eklenenler içindir.
- `sensor.add` ile eklenen kamera eskisi gibi parçasının bütün montajını görmez (`ignore_own`); robotun bildirdikleri görür.

## Doğrulama

- Işığı bilinen bir sahnede bilinen yerdeki küp: kameranın odak uzunluğundan beklenen pikselde, derinliği milimetre içinde.
- Temas: masada duran küpün algılayıcısı ağırlığını okur (%1), havadaki küpünki değmiyor der.
- Aynı robot dışa aktarılıp geri alındığında algılayıcıların hepsi aynı kalır.
- Açık depolardaki 63 algılayıcı alınır; notlarda yalnız desteklenmeyen türler kalır.
