# Gerçek robotun gölgesi uygulamada

6 Aralık 2026. Yol haritası maddesi: **ikiz-golge-uygulama** (0.14, Ana oturum). Arayüz tasarımı; kod kullanıcının onayından
sonra.

## Bugün

- **API.** `twin.shadow` gerçek bir robotun eklem durumlarını ve taban konumunu ROS 2 köprüsünden (ya da `twin.feed` ile
  doğrudan) alır. Dünyadaki robotun saydam bir kopyasını ileri kinematikle o duruma koyar: fiziği yoktur, hiçbir şeye
  değmez. Bir eklem ya da taban eşiğinden fazla ayrılınca `twin_diverged`, yeniden örtüşünce `twin_back` olayı düşer.
  `render.frame shadow: true` gölgeyi resme çizer.
- **Çekirdek.** Gölge (`Ros/TwinShadow.cs`) başsız koşucuya (`WorldRunner`) bağlı. Uygulamanın dünya oturumunda gölge yok.

## Hedef

### Açmak

- **Yer.** Çalıştır düğmesinin okundaki menüye, **Hızlı çalışma** ve **Görev…** öğelerinin yanına **Gerçek ikiz…** gelir.
- **Pencere.** Tek bir küçük pencere açılır. Satırları:
  - **Robot:** dünyadaki eklemli nesneler.
  - **Kaynak:** ROS 2 köprüsünün adresi (`ws://ana-makine:9090`) ya da bir kayıt dosyası (JSON satırları: `twin.feed`'in
    aldığı mesajlar).
  - **Eklem konusu:** öntanımlı `/joint_states`.
  - **Konum konusu:** isteğe bağlı; `PoseStamped`, adında *odom* varsa `Odometry`.
  - **Eşik:** derece ve milimetre, yazılarak da girilir.
  - **Bağlan** düğmesi.
- Alanlar bilgi metni taşımaz; anlamları ipuçlarındadır.
- **Kayıt.** Ayarlar dünya belgesinde saklanır (isteğe bağlı bir `twin` bölümü); belge yeniden açılınca pencere aynı
  değerlerle gelir. Bağlantı kendiliğinden kurulmaz.

### Gölge

- Robotun kendi modelleri, gerçek robotun eklem açılarında ve taban konumunda çizilir: saydam (öntanımlı 0,45) ve vurgu
  rengine boyanmış.
- Ayrılan bir eklemin parçası uyarı rengini alır.
- Gölge çalışma sırasında da durgunken de görünür. Dünya durmuşsa simüle edilen robot başlangıç konumundadır ve gölge onun
  üstünde gerçek robotu gösterir.

### Durum şeridi

Görev şeridiyle aynı yerde ve biçimde, görünümün altında ortada küçük bir şerit:

- robotun adı;
- bağlantı noktası: bağlı, bekliyor ya da koptu;
- son mesajın yaşı (ms);
- en büyük fark (° ya da mm); eşiği aşınca uyarı renginde;
- kapatma düğmesi.

Görev şeridi de açıksa ikisi yan yana durur.

### Olaylar

`twin_diverged` ve `twin_back` uygulamanın **Olaylar** günlüğüne düşer: hangi eklem ve ne kadar. Başsız koşucuda olduğu gibi.

### Çekirdek

- `TwinShadow`, robotun gövdelerini ve eklemlerini bir arabirimden okur (`ITwinHost`: gövdeler, eklemler, simülasyon zamanı).
  Bu arabirimi `WorldRunner` da uygulamanın dünya oturumu da uygular.
- Gölgenin pozları, kopya ve kilit düzeniyle uyumludur: kare onları kilit altında alır, çizim kilitten sonra kurulur.
- ROS bağlantısı oturumdan bağımsız yaşar: dünya durup yeniden çalışınca kopmaz (bugünkü `_rosLink` gibi).

## Kabul

- Kayıt dosyasından beslenen gölge, aynı mesajlarla başsızdaki `twin.shadow` ile aynı pozları verir.
- Eşiği aşan bir eklem uyarı rengini alır ve Olaylar'a bir kez `twin_diverged`, geri dönünce bir kez `twin_back` düşer.
- Dünya durup yeniden çalışınca gölge ve bağlantı sürer.
- Arayüz denetimleri temiz: contrast_check, layout_check (%100–200), frame_check.

## Sınırlar

- Yalnız eklem açıları ve taban pozu; gerçek robotun kuvvetleri, akımları ve sensörleri gölgeye girmez.
- ROS 1 köprüsü yok; ROS 2 rosbridge ve kayıt dosyası.
