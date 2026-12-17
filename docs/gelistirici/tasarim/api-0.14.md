# 0.14 API, başsız ve gerçek donanım tasarımları

Yol haritasının 0.14 maddelerinden Test ve API oturumunun olanları. Her başlık bir madde; başlıktaki kimlik yol haritasındaki
kimliktir. Bir tasarım şunları söyler: yöntem adları, parametrelerin ve yanıtın JSON şeması, hata yanıtları, davranış ve
sınırlar, testler. 0.14 için 6 Aralık'ta onaylandı: bölüm yazılır,
kod hemen gelir. Bir madde bitince başlığın altındaki "Durum" satırı güncellenir.

Aşamanın ölçütü: gerçek bir Arduino seri hattan simüle dünyayı sürüyor; gerçek bir robotun kaydı simülasyonla üst üste
çiziliyor ve sapması raporlanıyor.

Ortak kurallar (0.13'ten): hatalar `ApiException` biçiminde (`code`, `received`, `expected`, `suggestions`); her yeni yöntem
`api.schema`'da görünür, iki dilde API belgesine satır olarak girer; MCP'ye `api` önekli araç olarak `mcp_schemas.json`'dan gelir.

## Gerçek donanım ve dijital ikiz

### Gerçek kart döngüde (seri hat) {#hil-seri}

Durum: yapıldı (6 Aralık). Tasarımdan farkı: protokol ikili çerçeve yerine sağlama toplamlı metin satırları (seri monitörde okunur, çizimden kolay yazılır); `A` milivolt taşır, kart kendi ADC sayısına çevirir; gecikme yankının gidiş-dönüşü olarak verilir.

Yol haritasında: `hil-seri` (P1). Masadaki gerçek bir Arduino ya da ESP32, dünyadaki bir kartın yerine geçer: kartın pin
çıkışları gerçek karttan gelir (motorları, servoları, LED'leri sürer), girişleri (sensörlerin gerilimleri, düğmeler) karta gider.

**Hat protokolü RWHIL/1.** Çerçeve: `0xA5`, tür (1 bayt), uzunluk (1 bayt), yük, CRC-8 (polinom 0x07, tür+uzunluk+yük üstünde).
Kayıp bayt bir sonraki `0xA5`'e kadar atlanır; bozuk çerçeve `crc_errors`'a sayılır.

| Tür | Yön | Yük | Anlamı |
|---|---|---|---|
| `H` 0x48 | iki yön | sürüm, kart adı | merhaba; bağlantıda ilk çerçeve |
| `D` 0x44 | kart → sim | pin, değer (0/1) | dijital çıkış |
| `P` 0x50 | kart → sim | pin, görev (0–65535) | PWM |
| `S` 0x53 | kart → sim | pin, darbe (µs) | servo |
| `A` 0x41 | sim → kart | pin, değer (0–65535, Vref'e göre) | analog giriş |
| `I` 0x49 | sim → kart | pin, değer (0/1) | dijital giriş |
| `T` 0x54 | iki yön | sıra no, gönderenin saati (µs) | gecikme ölçümü (yankı) |

**Kart tarafı.** `tools/hil/RobotWinHil/` Arduino kütüphanesi: `RobotWinHil.begin(Serial, 115200)`; `hil.digitalWrite`,
`hil.analogWrite`, `hil.servo(pin, us)`, `hil.analogRead(pin)`, `hil.digitalRead(pin)`, `hil.poll()` (döngüde). Kart gerçek
pinlerini de sürer; HIL yalnız aynısını hatta da yazar. Örnek çizim `examples/Follower`.

**Simülasyon tarafı.** Çekirdekte `Hil/HilLink` (protokol, sayaçlar, gecikme) bir `IHilTransport` üstünde. Taşıyıcılar:
seri port (`System.IO.Ports`), TCP (ESP32 Wi-Fi ya da köprü), bellek içi çift (testler). Dünyadaki kartın yazılımı koşmaz; pin
yazmaları kartın pin durumuna kartın kendi yazılımı yazmış gibi girer, bu yüzden dünyadaki bütün kablolama (sürücüler, motorlar)
olduğu gibi çalışır. Simülasyon her adımda kartın giriş pinlerinin değişenlerini (`A`, `I`) gönderir.

**API.**
- `hil.connect {board, port | tcp: "host:port", baud=115200, transport?: serial|tcp}` → `{connected, firmware, latency_ms}`.
  Hatalar: `unknown_board`, `port_unavailable` (öneriler: bulunan portlar), `no_hello` (2 s içinde merhaba gelmedi).
- `hil.status` → `{board, frames_in, frames_out, crc_errors, lost, latency_ms: {mean, p95, max}, last_frame_age_ms}`.
- `hil.disconnect`.
- `hil.ports` → bulunan seri portlar.
- Olaylar: `hil.connected`, `hil.lost` (500 ms çerçeve gelmedi), `hil.latency` (p95 eşiği aşıldı).

**Sınırlar.** Kart başına bir bağlantı; 115200 baudda saniyede ~2000 çerçeve. Pin dışı çevre birimleri (I²C, SPI) hatta yok.

**Testler.** Bellek içi taşıyıcıda C# ile yazılmış bir "sanal kart" protokolü konuşur: PWM yazması dünyadaki motoru döndürür,
simüle edilen potansiyometrenin gerilimi karta `A` olarak gider; CRC bozulması ve bayt kaybı sayılır; yankı gecikmesi ölçülür.
Gerçek kartla doğrulama kullanıcının kartıyla (`d18-7`).

### Donanımla gerçek zaman senkronu {#hil-zaman}

Durum: yapıldı (6 Aralık). En yavaş alt sistem `sim.profile` yerine koşucunun kendi üç sayacından (yazılım, devre, mekanik) gelir.

Yol haritasında: `hil-zaman` (P1). Gerçek donanım bağlıyken simülasyon duvar saatine kilitlenir.

- `sim.realtime {lock: bool, max_lag_ms=50}`; HIL bağlanınca kilit kendiliğinden açılır.
- Koşucu adım başına duvar saatini bekler (simülasyon hızlıysa); geride kalırsa yetişmeye çalışmaz, gecikmeyi tutar.
- `sim.realtime` yanıtı ve `hil.status`: `{locked, lag_ms, max_lag_ms, behind_s, slowest: {subsystem, ms_per_step}}`;
  `slowest` `sim.profile`'dan gelir.
- Olay `realtime.behind` (gecikme `max_lag_ms`'i ilk aştığında; geri dönünce `realtime.caught_up`).

**Testler.** Yapay olarak yavaş bir alt sistemle (adım başına bekleme) gecikme büyür, olay gelir, en yavaş alt sistem doğru adlanır;
hızlı dünyada simülasyon zamanı duvar saatinden %2'den fazla ayrılmaz.

### Gerçek PLC'ye Modbus istemcisi {#hil-modbus-istemci}

Durum: yapıldı (6 Aralık). Tasarımdan farkı: istemci dünyadaki bir PLC nesnesinin yerine geçer (kartın HIL ile yerine geçmesi gibi). Bu yüzden kanal eşlemesi `map` listesi değil, PLCnin sekiz girişi ve sekiz çıkışı için birer adres (`inputs`, `outputs`); dünyanın kablolaması olduğu gibi çalışır.

Yol haritasında: `hil-modbus-istemci` (P2). Simülasyon Modbus TCP istemcisi olarak gerçek bir PLC'nin giriş ve çıkışlarını okur
ve yazar.

- Çekirdekte `ModbusTcpClient`: işlev kodları 1, 2, 3, 4, 5, 6, 15, 16; zaman aşımı, yeniden bağlanma.
- `modbus.client {host, port=502, unit=1, period_ms=20, map: [{plc: "coil:0" | "di:3" | "hr:10" | "ir:2", world: "<nesne>.<kanal>", dir: read|write, scale?}]}`:
  `read` PLC'den dünyaya (PLC'nin çıkışı makineyi sürer), `write` dünyadan PLC'ye (sensörler PLC'nin girişine).
- `modbus.client_status` → `{connected, polls, errors, last_error, round_trip_ms}`; `modbus.client_stop`.
- Hatalar: `connect_failed`, `modbus_exception` (PLC'nin istisna kodu ve anlamı), `unknown_channel`.

**Testler.** Çekirdeğin kendi `ModbusTcpServer`'ı "gerçek PLC" olur: bobin dünyadaki konveyörü çalıştırır, dünyadaki sensör PLC'nin
giriş yazmacına yazılır; istisna kodu (geçersiz adres) hata olarak döner.

### Gerçek kaydın simülasyonla karşılaştırılması {#ikiz-kayit}

Durum: yapıldı (6 Aralık). Bir torbanın zamanı ilk iletiden 0 başlar; simülasyonla hizalamak için `offset_s`.

Yol haritasında: `ikiz-kayit` (P1, kısmen). CSV yapıldı (`analysis.compare`). Kalan: rosbag2 ve seri günlük, HTML'de üst üste grafik.

- **rosbag2.** MCAP depolaması (ROS 2 Iron'dan bu yana varsayılan; sıkıştırmasız, zstd, lz4) ve sqlite3 (`.db3`). İletiler CDR'den
  çözülür: `sensor_msgs/JointState`, `nav_msgs/Odometry`, `geometry_msgs/PoseStamped`, `geometry_msgs/Twist`,
  `sensor_msgs/Imu`, `std_msgs/Float64|Float32|Int32|Bool`. Kanallar `/joint_states.position[kol]`, `/odom.pose.x` gibi adlanır.
- **Seri günlük.** Arduino IDE'nin zaman damgalı satırları (`12:01:02.345 -> a=1 b=2`), Serial Plotter biçimi (`a:1,b:2`),
  `t=<ms>` alanı olan satırlar. Zaman: satırdaki `t`/`millis` varsa o, yoksa damga.
- `analysis.compare {path, format?: csv|mcap|db3|serial, topics?[], map?, …}` (var olan parametrelerle).
- **HTML raporu.** `report.html`: kanal başına SVG grafiği (gerçek, simülasyon, fark), sapma tablosu; çevrimdışı açılır.

**Testler.** Elle yazılmış küçük bir MCAP (sıkıştırmasız ve zstd) ve `.db3` dosyası `JointState` ile; seri günlüğün üç biçimi;
HTML'nin her kanal için bir grafik içermesi.

### Ölçüme göre parametre kalibrasyonu {#ikiz-kalibrasyon}

Durum: yapıldı (6 Aralık). Tasarımdan farkı: yalnız en küçük kareler (Levenberg–Marquardt); Bayes araması `experiment.optimize`de var, ölçüt olarak kaydı alacak yolu yok. Kayıt tek bir dosya parametresi değil, `recording` nesnesi (biçim, konular, saat kayması).

Yol haritasında: `ikiz-kalibrasyon` (P2). Gerçek kayda en yakın simülasyonu veren parametreler bulunur.

- `analysis.calibrate {recording, channels[], params: [{path, min, max, start?}], method: least_squares|bayes, budget=40, seconds?}`.
- Amaç: kanalların RMS farklarının aralıklarına bölünmüş karelerinin toplamı (birimsiz).
- `least_squares`: Levenberg–Marquardt, Jacobian sonlu farkla; `bayes`: var olan Bayes eniyileyicisi.
- Yanıt: `{params: [{path, value, sigma}], residual, runs, history[]}`; `sigma` en iyi noktadaki Jacobian'dan
  (`sqrt(diag((JᵀJ)⁻¹)·s²)`). Rapor `calibration.md`.

**Testler.** Sürtünme katsayısı bilinen bir dünyanın kaydı, katsayı değiştirilmiş dünyada aranır: bulunan değer gerçeğine %3 içinde,
`sigma` sıfırdan büyük.

### Gerçek robotun canlı gölgesi {#ikiz-ros-canli}

Durum: yapıldı (6 Aralık). Gölge ayrı bir kopya değil: robotun kendi gövdeleri resim için bir anlığına gerçek konuma taşınır, çizilir, geri konur. Uygulamada saydam çizim ana oturumun işi (WorldScene).

Yol haritasında: `ikiz-ros-canli` (P2).

- `twin.shadow {object, source: ros, joints_topic=/joint_states, pose_topic?, map?}`: ROS 2 köprüsünden gelen eklem durumları ve
  konum, dünyadaki nesnenin saydam bir kopyasını sürer (fizik dışı, temas etmez).
- `twin.status` → `{joints: [{name, real, sim, diff}], pose_diff_m, age_ms}`; olay `twin.diverged` (eşik aşıldı).
- Başsız resimde gölge `render.frame`'in `ghost` görünümüyle çizilir; uygulamadaki çizim ana oturuma bildirilir.

**Testler.** Köprüye kaydedilmiş `JointState` iletileri verilir: gölgenin eklemleri iletiyle aynı, fark doğru, eşik olayı gelir.

### Gerçek donanımla HIL doğrulaması {#d18-7}

Durum: kısmen (6 Aralık). Yazılım ve emülatörle sınama bitti; kartla ölçüm kullanıcının kartıyla.

Yol haritasında: `d18-7` (P2). `hil-seri`, `hil-modbus-istemci` ve `hil-zaman`ın gerçek kartla denenmesi.
Yazılımla yapılabilen kısım sanal karşılıklarla test edilir. Kullanıcının kartıyla deneme adımları
docs/gelistirici/test/hil-dogrulama.md'ye yazılır (bağlantı, çizim, beklenen gecikme, kayıt). Gerçek kartta ölçülen gecikme
sonuç olarak oraya girer.

### Gerçek deney ve akademik kıyaslamalarla karşılaştırma {#d19-3}

Yol haritasında: `d19-3` (P1, kısmen). Yayımlanmış veriyle karşılaştırmalar var. Kalan: kendi ölçümlerimiz.
`ikiz-kayit` ile ölçüm dosyasından rapora giden yol hazır olur. Ölçüm düzeneği (motor ısınması, konnektör, kağıt) kullanıcının
elindeki donanımı ister; adımları `12-dogrulama.md`'ye eklenir.

### Dünyanın FMU olarak dışa aktarılması {#fmu-disa}

Durum: kısmen (6 Aralık). Tasarımdan ayrılış: motor ayrı süreçte değil, devre FMU'sunun NativeAOT ikilisinde (aynı DLL; resources'ta world.json varsa dünya). Daha hızlı, kurulum istemiyor. FMI 3.0 dünya FMU'su 7 Aralık'ta yapıldı: `world.export_fmu {fmi_version: 3}`, aynı NativeAOT ikilisi (binaries/x86_64-windows), Float64 portlar birimleriyle, zaman bağımsız değişken (istenen `time` çıkışı varsa o). Doğrulama (`AnExportedWorldRunsAsAnFmi3Fmu`): çekirdeğin FMI 3 yükleyicisiyle her adım motorun doğrudan koşusuyla bit bit aynı; FMPy iki sürümü de şemaya göre sorunsuz buldu ve kendisi koşturup aynı sonucu (0,0805 m, 200,0 dev/dk) verdi. Kalan: linux64 ikilisi (NativeAOT çapraz derlenemiyor; Linux CI işi gerekiyor).

Yol haritasında: `fmu-disa` (P2). Devre FMU'su var (`fmu-export`). Dünya için FMI 2.0 co-simulation FMU'su:

- `world.export_fmu {path, inputs: ["motor1.voltage", …], outputs: ["imu.ax", …], step_s}`.
- FMU'nun ikilisi (`binaries/win64`, `linux64`) dünya koşucusunu çalıştıran küçük bir yerel ara katman: başsız motoru ayrı süreçte
  başlatır, JSON-RPC ile `fmi2DoStep`'i `sim.step`'e çevirir. Dünya dosyası FMU'nun `resources/` klasöründe.
- `modelDescription.xml`: giriş ve çıkış değişkenleri birimleriyle.

**Testler.** Dışa aktarılan FMU çekirdeğin kendi FMU yükleyicisiyle açılır, girişi yazılır, çıktısı aynı dünyanın doğrudan koşusuyla
aynı.

### Deneysel CSV ile ve analitik referansla karşılaştırma {#deney-csv-karsilastirma}

Durum: yapıldı (6 Aralık). Bant deneyin tekrarlarından değil, aynı analizin başka tohumlarla koşularından (`runs`); formül uygulamanın ifade dilini kullanır (`g` yerine `g0`).

Yol haritasında: `deney-csv-karsilastirma` (P1).

- `analysis.overlay {channel, measured?: {path, time, column}, formula?: "<t'ye bağlı ifade>", runs?: experiment, path?: .svg|.png}`.
- Grafikte: simülasyon (deney tekrarlarıyla %95 güven bandı), ölçüm, analitik eğri, farklar.
- Yanıt: `{rms_vs_measured, rms_vs_formula, max_abs, within_band_fraction, figure}`.
- İfade dili: `+ - * / ^`, `sin cos exp sqrt log abs`, sabitler `pi g`. Hatalı ifade `invalid_formula`.

**Testler.** Sarkacın açısı küçük açı çözümüyle (`a*cos(2*pi*t/T)`), serbest düşme `0.5*g*t^2` ile.

## Algılama

### Radyo engelinde gerçek biçim {#e-radyo-engel}

Durum: yapıldı (7 Aralık). Kutu, silindir, küre ve kenar kırınımı, küçük parça hepsi tek Babinet perdesinden; model dosyasından gelen gövde fiziğin ayırdığı dışbükey parçalarının her biriyle ayrı engel (WorldPhysics.ConvexPieces), fizik yoksa kendi yüzeyinin kutusuyla. Bulunan hata: içe aktarılan modeller (WorldObjectKind.Model) radyoda hiç gölge yapmıyordu. Doğrulama: 40 cm genişliğinde iki çelik levhalı U modelinde levhalar arasındaki boşluktan 1,46 dB, levhadan 19,20 dB; modelin tek kutusu boşluğu da 17,07 dB ile kapatıyordu. Orta yoldaki simetrik küçük engel arkasındaki Arago parlaklığı gerçek bir olgu, kalan iş değil.

Yol haritasında: `e-radyo-engel` (P3). Bugün radyo engeli parçanın kutusu ve 3 cm'den küçük parçalar gölge yapmıyor.

- Engel parçanın kendi fizik şekli (silindir, küre, birleşik gövde, dışbükey parçalar).
- Kenar kırınımı: Fresnel–Kirchhoff bıçak kenarı (ITU-R P.526 yaklaşımı `J(ν) = 6.9 + 20 log(√((ν−0.1)²+1) + ν − 0.1)`).
- Küçük parça (boyutu dalga boyunun birkaç katından küçük): kayıp boyutun dalga boyuna oranıyla.

**Testler.** Metal levhanın kenarında gölge eğrisi ITU-R P.526 ile 1 dB içinde; 1 cm'lik çubuk 2,4 GHz'te bağlantıyı az
zayıflatıyor, 30 cm'lik levha güçlü.

### Sensör füzyonu ve gelişmiş algılama {#d11-12}

Durum: yapıldı (6 Aralık). Nesne algılama `detector` sensörü; GPS/IMU füzyonu `fusion.ekf`, SLAM `fusion.slam`.

Yol haritasında: `d11-12` (P3, kısmen). Alt maddeleri `fuzyon-ekf`, `fuzyon-slam`. Nesne algılama: `detector` sensörü kameranın
gördüğü nesneleri kutularla verir (instance resminden; kaçırma olasılığı, kutu gürültüsü, sınıf karışıklığı).

### GPS ve IMU füzyonu {#fuzyon-ekf}

Durum: yapıldı (6 Aralık). Ölçüm gürültüsü yenilenme dizisinden kestirilmiyor; sensörlerin kendi gürültü ayarından ya da `gps_sigma`dan alınıyor. Yön düzeltmesi IMUnun duruşundan (`heading`).

Yol haritasında: `fuzyon-ekf` (P2).

- Çekirdekte `Ekf2D`: durum `[x, y, θ, v, b_ω, b_a]`. Tahmin IMU (dönüş hızı, ileri ivme) ile; düzeltme GPS (konum), odometri (hız).
  Ölçüm gürültüsü yenilenme (innovation) dizisinden kestirilir (isteğe bağlı).
- `fusion.ekf {imu, gps, odom?, duration_s, gps_outage?: [t0, t1], path?.csv}` → `{rms_m, max_m, track: {t[], est[], truth[], sigma[]}}`.

**Testler.** Araç örnek dünyasında tahmin gerçeğe 1 m içinde; GPS kesilince hata ve `sigma` büyüyor, GPS dönünce iniyor.

### 2B SLAM {#fuzyon-slam}

Durum: yapıldı (6 Aralık). Harita her parçacıkta ayrı değil, en iyi parçacığın konumundan tek harita (FastSLAM yerine sadeleştirilmiş Rao–Blackwell). Hata ölçüsü gerçek ızgarayla değil, her dolu hücrenin en yakın katıya uzaklığıyla.

Yol haritasında: `fuzyon-slam` (P3).

- Çekirdekte `GridSlam`: olasılık ızgarası (log-odds), parçacık süzgeci (FastSLAM 1.0 benzeri, tarama eşleştirmeyle öneri).
- `fusion.slam {lidar, odom, duration_s, resolution_m=0.05, particles=30, path?.png|.pgm}` → `{map_error_m, pose_rms_m, map}`.
- Harita gerçeğiyle karşılaştırılır: gerçek ızgara dünyanın kesitinden; hata, haritadaki dolu hücrelerin en yakın gerçek
  duvara ortalama uzaklığı.
- ROS 2 köprüsü `/scan`, `/odom`, `/tf`'yi zaten yayımlıyor; `slam_toolbox` ile kullanım belgeye girer.

**Testler.** Bir oda dünyasında harita gerçeğine 5 cm içinde.

### Termal kamera sensörü {#termal-kamera}

Durum: yapıldı (6 Aralık). Piksel nesnenin yüzey ortalamasını okur; parça içindeki sıcaklık dağılımı (düğüm başına) `render-olay-kalan` ile gelir. `render.frame` ile değil, `sensor.read` ile.

Yol haritasında: `termal-kamera` (P2).

- Sensör türü `thermal_camera`: ışın kamerasının vurduğu yüzeyin sıcaklığı (parçanın ısıl alanı ya da düğümü),
  yayıcılık (malzemeden), yansıyan ortam. Gürültü NETD (varsayılan 50 mK), çözünürlük (varsayılan 160 × 120), FOV.
- Çıktı: sıcaklık matrisi (°C) ve `palette: iron|rainbow|gray` ile PNG; ölçeğin alt ve üst ucu otomatik ya da verilen.
- `sensor.read` ve `render.frame {camera: <termal kamera>}`.

**Testler.** Isıtılmış bir blok ile soğuk zemin: bloğun pikselleri bloğun sıcaklığında (gürültü sınırı içinde), zemin ortamda.

## Mimari ve başarım

### Gerçek fiziksel checkpoint {#gercek-checkpoint}

Tasarımı 0.13'te (`api-0.13.md#gercek-checkpoint`). 17 Aralık: bellekte yapıldı, alt sistem başına kod yerine bütün durumun kopyasıyla (oradaki "Uygulamada değişen"). İlk tasarımdaki uygulama sırası: katı gövdeler, eklemler, rastgele üreteçler, bekleyen komutlar
(ilk aşama, bit bit devam testiyle); sonra devre, mikrodenetleyici belleği, ısı, sıvı, kablo, kumaş, plastik.
Her alt sistem `ICheckpointable {Save(BinaryWriter), Load(BinaryReader)}`.

### ESP32 hızlı modu Linux'ta {#esp32-linux}

- Derleyici: `g++` ya da `clang++` (`-shared -fPIC`); çizim ve HAL kaynakları Windows'takiyle aynı, yalnız dışa aktarma ve
  çağrı biçimi `#ifdef`'li.
- Yükleme `dlopen`/`dlsym` (`NativeLibrary`); iki kart aynı çizimi ayrı kopyadan (`/tmp`'de kopya) yükler.
- Yalıtılmış süreç POSIX paylaşılan bellek (`shm_open`) ve semaforla (`sem_open`).
- Derleyici yoksa olay: nedeni ve paket adı (`apt install g++`).
- Test: Linux CI işinde bir ESP32 örnek dünyası; seri çıktı ve pin zamanlaması Windows'taki altın izle aynı.

### Simülasyon motoru ayrı süreçte {#per-surec}

Masaüstü ve başsız aynı koşucuyu (`WorldRunner`) kullanır. İlk adım: uygulamanın `WorldSession`'ı ile `WorldRunner`'ın kurulumu tek
bir kurucuda birleşir (bugün iki ayrı kod yolu, `basliksiz-esitlik`teki "Fizik" satırı). Ayrı süreç ikinci adım: motor
`RobotWin.Headless --serve` olarak çalışır, uygulama durumu paylaşılan bellekten okur. `WorldSession*.cs` ana oturumun dosyaları:
birinci adım onunla birlikte yapılır.

### FMU ikilileri ve C# betikleri ayrı süreçte {#e-ayri-surec}

Durum: kısmen (7 Aralık). FMU ayrı süreçte; ayrı bir Sandbox.exe yerine RobotWin.Headless --fmu-sandbox (zaten kurulumda), adlandırılmış boru yerine standart giriş/çıkış. Windows'ta süreç bir iş nesnesinde (bellek sınırı `SandboxedFmuInstance.MemoryLimitMb` = 1024 MB, sahibi kapanınca ölür, işlenmeyen istisnada pencere açmadan biter) ve kendi belirtecini düşük bütünlüğe indirir (`--low`): kullanıcının dosyalarına yazamaz, FMU'yu %LOCALAPPDATA%\Temp\Low'a açar (`Fmi/SandboxSecurity.cs`). Doğrulama (`FmuSandboxTests`): sürecin bütünlüğü 0x1000, iş nesnesinin sınırı 1024 MB, bu süreç orta düzeyde kalır; aynı çıktılar ve çöken FMU testleri geçer. Kalan: C# betiklerinin ayrı süreçte koşması (betik API'si her adımda anlık durumla ve komutlarla taşınmalı; betiği yükleyen uygulama tarafı Ana oturumun); Linux'ta bellek sınırı (setrlimit).

- `RobotWin.Sandbox.exe`: FMU ikilisini ya da derlenmiş C# betiğini yükleyen küçük süreç; adlandırılmış boru üzerinden
  `fmi2DoStep`/betik çağrıları. Düşük yetkili belirteç (Windows: kısıtlı belirteç, iş nesnesi, bellek sınırı).
- Çökme simülasyonu düşürmez: olay `sandbox.crashed`, nesne "durdu" durumuna geçer.
- Test: kasıtlı çöken bir FMU; uygulama ve koşu ayakta, olay geliyor.

### Hızlı ve hassas çalışma modu {#h13}

`sim.mode {fast|accurate}`: hızlı modda yazılım zaman dilimi büyür, temas alt adımları azalır, ısı ve sıvı seyrek; hassas modda
tersi. Hangi ayarın ne kadar kazandırdığı `sim.profile`'dan. Fizik oturumuyla birlikte: fizik tarafındaki ayarlar ondan gelir.
Test: engelden kaçan robot hızlı modda yazılım açıkken en az 3 kat gerçek zaman, sonucu (yol) hassas moddan %5 içinde.

### Düşük donanımlı bilgisayarlarda performans ölçümü {#d13-3}

Zayıf makine öykünmesi: `--perf-check` iş nesnesiyle 2 çekirdeğe ve %30 işlemci oranına sınırlanır (tools/scripts/weak_machine.ps1),
bellek sınırı 4 GB. Her şablonun gerçek zaman oranı tabloya; asgari gereksinim belgeye (`kurulum`). Gerçek zayıf makinede ölçüm
kullanıcının makinesiyle.

### Başsız kamera görüntüsünün masaüstüyle eşdeğerliği {#d11-1}

Başsızda GPU: Windows'ta başsız koşu Direct3D 11'i ekransız (WARP yedekli) kullanır; çizici `Render/GpuHost.cs` ana oturumun.
Bu maddenin API tarafı: `render.frame {renderer: ray|gpu}`. GPU yoksa (Linux) ışın kamerası. Ana oturumla birlikte.

### ESP32 hız iddialarının gerçek firmware ile doğrulanması {#d8-2}

Kalan: hızlı modda hesap süresinin yongadaki karşılığı (çevrim tahmini: derlenmiş çizimin temel bloklarına Xtensa çevrim tablosu)
ve gerçek bir ESP-IDF projesiyle ölçüm tablosu. İkincisi kullanıcının kartıyla.

## Yapay zekâ ve deneyler

### Projelerin yapay zekâ tarafından eksiksiz oluşturulması {#ai-proje-uretim}

Durum: kısmen (6 Aralık). project.validate geldi. Kalan: aynı projelerin uygulamanın --selftest yolunda açıldığının denetimi (uygulama dosyaları ana oturumun).

API'yle kurulan bir proje, uygulamada açılıp her özelliğiyle düzenlenebilmeli.

- `project.validate {path}`: dosyaları uygulamanın yükleyicileriyle açar; eksik alan, bilinmeyen kimlik, kopuk bağlantı, uygulamada
  düzenlenemeyecek (salt okunur kalacak) öğe listesi.
- Test: API'yle kurulan örnek proje (devre, PCB, parça, montaj, dünya, yazılım) `project.validate`'den temiz geçer; uygulamanın
  `--selftest` yolunda açılır.

### Başsızda uçtan uca ürün tasarlama {#basliksiz-uretim}

Durum: bitti (7 Aralık). join'in ekseni ve noktası parçalardan bulunuyor (6 Aralık). `model.feature` parçanın özellik geçmişine delik sihirbazı deliği, dikdörtgen ya da yuvarlak cep, yuvarlatma ya da pah, özellik olarak boolean ekler; bastırır, geri açar, siler (Parça sayfasının geçmişiyle aynı kayıt, uygulamada düzenlenir). Kenarlar bir noktaya en yakın keskin kenar ya da kural olarak (`vertical`, `all`) seçilir; kural parça değişince yeniden bulunur (`ModelFeature.EdgeRule`). `model.constrain` model parametrelerini (birbirinin formülü), parçanın ölçüsünü formüle bağlamayı ve bir parçayı yüzüyle ötekinin yüzüne (aralık formül olabilir, ortası verilen eksenlerde ortalanır) yerleştirmeyi yapar; hep ya da hiç. `world.edit`'e `add_model` geldi: parça taslağı ya da bir .rwmodel dünyaya model olarak girer (başsız zincirin eksik halkası). Uçtan uca test (`HeadlessProductTests`): NEMA 17 tutucu plakası motorun ölçülerinden parametrelerle kurulur, Ø22,5 cep, motorun 31 mm karesinde dört M3 geçiş deliği (ISO 273 normal, Ø3,4), dikey kenarlara 4 mm yuvarlatma; hacim geometrinin verdiği 13724,9 mm³'e %0,04 içinde (cep ve delikler 10⁻⁹'a kadar aynı); motor NEMA 23 yapılınca plaka 66,4 mm'ye büyür ve hacim tam 23767,0; burç yüzünden plakanın üstüne oturtulur ve birleştirilir, kendi hacmi eklenir; devre ve PCB kurulur, montaja parça ve motor bağlanır, dünyada bırakılan tutucu yere oturur, `project.validate` projeyi temiz bulur. Yan bulgu ve düzeltme: delik ya da cepten sonra gelen yuvarlatma köşelerde eksik kesiyordu (boolean'ın üçgenlere böldüğü yüzlerde geri çekilme noktası köşegene ya da yakın bir ara noktaya düşüyordu; hacimde %0,22). Artık yuvarlatmadan önce köşedeki eş düzlemli yüzler birleştirilir, köprüler köşelerden uzağa taşınır, düz kenardaki ara noktalar kaldırılır. Kalan sapma: bir köşenin bir yayı eşit olmayan geri çekilme eğrisiyle çiziliyor (hacimde %0,04).

Gereksinimden teslim edilebilir projeye her adım başsızda. Eksik halkalar `basliksiz-esitlik.md`'de; bu sürümde kapanacaklar:
montaj bağının eksen ve noktasını parçadan bulmak (`join` `kind: auto`), parametrik CAD işlemleri (`model.feature`: delik, cep,
yuvarlatma, boolean) ve kısıtlar (`model.constrain`). Test: bir motor tutucu gereksinimden (ölçüler) API'yle tasarlanır, devresi ve
PCB'si kurulur, montajı yapılır, dünyada koşar, `project.validate`'den geçer.

### Yapay zekâ için ek görüntü kanalları {#ai-goruntu-kanallari}

Durum: yapıldı (6 Aralık). Hareket alanı gövdelerin hızından (öteleme ve dönme); alan haritası şimdilik sıcaklık ve hız, nesne başına (parça içi alan `analysis.frame` katmanlarında). Tel kafes üçgen kenarları değil, nesne ve yüzey yönü sınırları.

`render.frame {output: normal|material|visibility|motion|flow|field:<büyüklük>|wireframe}`:
- `normal`: dünya çerçevesinde yüzey normali (RGB = (n+1)/2, ayrıca float dizi).
- `material`: malzeme kimliği haritası ve sözlük.
- `visibility`: nesne başına görünen piksel / toplam (kapanma oranı).
- `motion` ve `flow`: iki kare arasındaki piksel hareketi (gövdelerin hızından), optik akış.
- `field:temperature|stress|pressure`: piksel başına büyüklük.
- `wireframe`: üçgen kenarları.

**Testler.** Kürenin normal haritası analitik normalle; dönen diskin hareket alanı `ω × r` ile.

### Büyük sonuç verisi ve bilimsel dosya biçimleri {#buyuk-veri}

Durum: yapıldı (7 Aralık). `analysis.export` yerine ayrı `analysis.data` (raporla karışmasın). CSV, JSON, Parquet, Arrow (.arrow, .feather), HDF5 (.h5), VTU, XDMF, STL, GLB, STEP. Kendi yazıcılarımız; pyarrow, h5py ve meshio ile okundu, STEP Open CASCADE köprüsüyle geri okunup kutunun ölçülerini verdi. Tasarımdan farklar: HDF5'te kanal adının eğik çizgileri iç içe gruplar (`body/Kutu/z` aynı yolla bulunur), üst veri sabit uzunluklu UTF-8 dizgi öznitelikleri; XDMF verisi dosyanın içinde (yanında .h5 yok), üst veri `Information` öğelerinin `Name`/`Value` özniteliklerinde (ParaView okur; meshio bu öğeleri okumuyor, öğeler çıkarılınca ağı ve alanları okuyor); STEP düzlemsel üçgenlerden yüzeyli katı (FACETED_BREP), milimetre.

`analysis.export {path, format: csv|json|parquet|arrow|hdf5|vtu|xdmf|glb|stl|step, level: summary|stats|reduced|region|raw}`.
- Parquet, Arrow ve HDF5: kendi yazıcılarımız (sütun başına düz kodlama, sıkıştırmasız); dosyalar testte pyarrow ve h5py
  kuruluysa onlarla da okunur.
- VTU/XDMF: ısı ve gerilme alanları düğümlerde; GLB/STL/STEP: geometri anı.
- Her dosyada üst veri: birimler, koordinat sistemi, örnekleme, `run_id`.

### İki deneyin karşılaştırılması {#deney-karsilastirma}

Durum: yapıldı (7 Aralık). Zaman, olay ve çevrimle hizalama (bir nesnenin n. turu, açısal hızı toplanarak; ya da bir PLC'nin n. taraması); nesne başına fark ve resim; parça içinde gerilme ve geometri farkı (iki koşu kendi anına kadar analiz edilir, ilk koşunun ağında düğüm düğüm). Tasarımdan farklar: `quantity` adları `stress` ve `geometry` (hareket farkı `position` ve `speed`te), parça `object` ile seçilir. Doğrulama: iki kat yerçekiminde yerde duran blokta gerilme oranı 2,000, fark A'nın kendi gerilmesi ve şekil değiştirmesi; rampadan yuvarlanan silindirin 2. turu √2 erken (1,4385, %1,7); koşu kendisiyle sıfır fark.

`experiment_compare` (MCP) 0.13'te geldi. Kalan: aynı anda, aynı olayda ya da aynı çevrimde fark tablosu ve fark resmi.
`experiment.diff {a, b, at: time|event|cycle, quantity: position|temperature|stress|motion}` → tablo ve `render.frame` biçiminde
renkli fark resmi (iki koşunun aynı andaki sahneleri, fark ölçeği).

### Paralel deneylerde kaynak yönetimi {#kaynak-yonetimi}

Durum: yapıldı (7 Aralık). Bütçe ve denetim çekirdekte `ExperimentControl` (koşular arasında duraklatma, bellek kısma, çekirdek sınırı); sonuç önbelleği (`cache`: dünya, tanım, düzeyler ve tohumun SHA-256'sı), koşu düzeyinde checkpoint ve devam (`checkpoint`, `resume`), render kuyruğu (`render.queue`: dondurulmuş sahne, çekirdek sınırı). GPU bütçesi yok: GPU'da koşan deney yok (gpu-toplu-deney). Bir koşunun içindeki durumdan devam gercek-checkpoint maddesinin işi; burada yarıda kalan koşu baştan koşulur. Doğrulama: aynı deney önbellekle dört koşuyu da aynı değerlerle önbellekten alır, değişen dünyada yeniden koşar; yarıda iptal edilip checkpoint'ten sürdürülen deney yalnız kalanları koşup baştan sona koşulanla aynı değerleri verir; kuyruğun resimleri, oturum ilerlerken bile, o andaki render.frame ile bit bit aynı.

Deney havuzu: `experiment.start` (arka planda) → `experiment_id`; `experiment.pause|resume|cancel|status`; bütçe
`{cores, memory_mb, seconds}`; koşu sonuçları geldikçe (`partial`); başlamadan yük tahmini (`experiment.estimate`: bir koşunun ilk
saniyesinden). Checkpointten devam `gercek-checkpoint`le.

### Dünya düzeyinde Monte Carlo ve belirsizlik {#monte-carlo-dunya}

Durum: yapıldı (6 Aralık). Dağılım ayrı bir sözdizimiyle (`normal(μ,σ)`) değil, var olan `distribution` ile; tolerans `nominal`, `tolerance`, `tolerancePercent`. Rapor `experiment.uncertainty` yanıtında.

`experiment` faktörlerine dağılım (`normal(μ,σ)`, `uniform`, `tolerance: ±`) ve `runs: N`. Rapor: başarı oranı (Wilson güven
aralığı), başarısızlığa yol açan parametreler (lojistik regresyon katsayısı ve sıra korelasyonu), dağılım histogramları. Test: tek
parametreye bağlı bilinen bir eşikte başarı oranı analitik değerine güven aralığı içinde.

### Arızanın nedenini araştırma {#nedensel-ariza}

Durum: yapıldı (6 Aralık). Zincirin bağı dünyanın eklemleri ve kabloları (temaslar koşu boyunca değiştiği için kullanılmaz); karşılaştırmalı deney `verify` ile aynı çağrıda.

`experiment.cause {run_id, event}`: olayın önceki olaylarla fiziksel bağ (aynı nesne, bağlı nesne, kablo/eklem komşuluğu) ve zaman
sırasıyla zinciri; kesin neden (değiştirilince olay kalkıyor, karşılaştırmalı deneyle sınanmış) ile olası neden ayrılır;
`verify: true` şüpheli parametreyi değiştiren karşılaştırmalı deneyi başlatır.

### Otomatik mühendislik raporu {#otomatik-rapor}

Durum: yapıldı (6 Aralık). PDF yazıcısı ayrı bir sınıf (`Formats/PdfDocument`, standart Helvetica, WinAnsi: Türkçe harflerin bir kısmı Latin karşılığıyla). Teorik karşılaştırma deney ölçütlerinin `theory` değerinden.

`report.build {path, format: html|pdf|md|json, sections?[]}`: amaç, proje, parçalar, sınır koşulları, modeller, çözücü ayarları,
resimler, ölçümler, grafikler, arızalar, güvenilirlik raporu, teorik karşılaştırma. PDF kendi yazıcımızla (çekirdekteki PDF yazıcısı).

### Yüksek seviyeli Python SDK {#python-sdk-2}

Durum: yapıldı (6 Aralık). Deney kurucusu (`robotwin.experiment.Experiment`) zaten vardı; `World.experiment` canlı sunucuda koşar ve sonucu soru sorulabilen bir nesne olarak verir.

`robotwin.World`, `robotwin.Experiment`, `robotwin.Run`, `robotwin.Report` sınıfları JSON-RPC'nin üstünde: `World.open()`,
`w.objects["kol"].mass`, `w.run(seconds)`, `Experiment(...).add_factor(...).run()`, `run.channels["imu.ax"]` (NumPy dizisi),
`run.render(t)`, `Report(run).save()`. Test: python/tests/test_sdk.py.

### Çok amaçlı, kısıtlı ve sağlam tasarım optimizasyonu {#tasarim-optimizasyon-2}

Durum: yapıldı (6 Aralık). Var olan `experiment.optimize`ye eklendi; kısıtlar ayrı bir liste değil, ölçütlerin `accept`i (zaten öyleydi). Ayrık seçim `choices` ile.

`experiment.optimize {objectives: [{metric, goal: min|max}], constraints: [{metric, op, value}], variables: [{path, min, max} | {path, choices}], robust?: {tolerances, runs}, fidelity?: [low, high]}`.
NSGA-II; ayrık seçimler (kütüphane parçası); sağlamlık: her aday toleranslarla N kez, kötü durum ya da ortalama−kσ; çok doğruluklu:
adaylar önce kısa ya da kaba ayarla elenir. Yanıt: Pareto kümesi, hassasiyet (sıra korelasyonu). Test: bilinen Pareto sınırlı
analitik amaçlar (ZDT1) ve küçük bir dünya.

### Otomatik regresyon testi üretimi {#regresyon-uret}

Durum: yapıldı (6 Aralık). Dünya uygulamanın kendi dosyası (.rwworld): test uygulamada da açılır. Toleranslı devre çekilişlerinin tohumu deneyin tohumu olduğu için regresyonda değişebilir.

`experiment.regression {run_id, out}`: başarısız ya da işaretlenmiş bir koşudan, aynı dünyayı ve tohumu kullanan, gözlenen
hatayı denetleyen bir deney tanımı (`experiment.json`, `stop_when`, beklenen ölçüt) ve pytest dosyası yazar. Test: üretilen test
hatalı dünyada düşer, düzeltilmiş dünyada geçer.

### GPU hızlandırmalı toplu deneyler {#gpu-toplu-deney}

Durum: kısmen (7 Aralık). Arayüz (batch: true) ve ölçüt (throughput) geldi. Paylaşılan dünya kurulumu: koşu başına kurulumun en pahalı kısmı modellerin çarpışma zarflarıydı (delikli bir plakada 5,9 ms); zarflar yalnız ağa bağlı olduğu için ağın anahtarıyla bir kez kurulup aynı ağdan her gövdeye paylaşılır (değişmez şekiller), koşu kendi kütlesini ve durumunu tutar: FromMesh 2,2 ms, modelli bir dünyanın kurulumu 7,3 → 5,4 ms (`SharedSetupTests`, altın izler aynı). Kalan: GPU yolu (tasarım notu test-api-0.14-kalan.md, 6. bölüm; onay ve GpuHost bekliyor).

Aynı dünyanın değişkenleri toplu koşar. Bu sürümde: koşucu havuzu çekirdeklere yayılır (paylaşılan dünya kurulumu, kopya başına
durum), GPU yolu (katı gövde adımının hesaplama gölgelendiricisi) ayrı bir tasarım ister; burada ölçüt ve arayüz (`batch: true`)
kurulur.

### Otomatik malzeme ve model kalibrasyonu {#model-kalibrasyon}

Durum: yapıldı (6 Aralık). Çekme yapısal çözücünün kendi iki doğrulu yasasıyla; bulunan değerler malzemeye kendiliğinden yazılmaz, yanıtta döner.

`ikiz-kalibrasyon`un aynısı, deney kaydı yerine laboratuvar verisiyle: çekme eğrisi (gerilme–birim şekil), ısınma eğrisi, sönüm.
`material.calibrate {test: tensile|heating|damping, data: csv, params[]}` → bulunan değerler ve belirsizlik.

### Sentetik eğitim verisi üretimi {#sentetik-veri}

Durum: yapıldı (7 Aralık). rgb, derinlik, örnek maskesi, kutular, 6B poz, kavrama ve fizik tahmini; COCO, YOLO, NumPy, HDF5, Parquet, ROS 2 bag. Poz nesnenin kendi çerçevesinde (world.describe'ınki); katının o çerçevedeki yeri `objects[].shape`. Kavrama paralel tutucu için katının yüz çiftlerinden; fizik tahmini dünyanın kopyası `predict_s` ileri koşturularak. ROS bag ROS 2 biçiminde (MCAP + metadata.yaml), ROS 1 değil. Doğrulama: kutunun köşeleri poz ve K'dan maskenin sınırlarına 1 piksel; kavrama genişlikleri kutunun ölçüleri; havadaki kutu ½gt²'ye %1,1; h5py, pyarrow ve rosbags dosyaları okudu, torbadaki örnek resmi HDF5'tekiyle aynı.

`dataset.generate {camera, frames, randomize: {light, camera_pose, materials, noise}, outputs: [rgb, depth, instance, boxes, pose6d], format: coco|yolo|numpy|hdf5|parquet, path}`.
Rastgeleleştirme projeyi değiştirmez (her karede kopya sahne). Test: COCO JSON'un kutuları instance maskelerinin sınırlarıyla aynı;
YOLO satırları normalize.

### Başsız render: çok çekirdekte çizim ve patlatılmış görünüm {#render-kamera-kalan}

Durum: yapıldı (6 Aralık). Patlatma, dünyanın kayıtlı patlatma adımları yerine otomatik (merkezden dışa) patlatmayı kullanır.

- Işın kamerası satır blokları hâlinde `Parallel.For` ile çizer; sonuç tek çekirdekle bit bit aynı.
- `render.frame {exploded: 0..1}`: montaj parçaları montaj merkezinden uzaklaştırılmış bir sahne kopyasında; koşunun gövdeleri
  oynamaz.

### Olay renderı: kayıt ayarı ve düğüm başına renk {#render-olay-kalan}

Durum: yapıldı (6 Aralık). Ayarlar `sim.record` yöntemi yerine `analysis.run`ın var olan `record` seçeneğinde; kumaşın ayrı hızı yok (kanallarla, `rate`).

- `sim.record {heat_hz, liquid_hz, cable_hz, cloth_hz, memory_mb}`; sınır dolunca seyreltme (her ikinci kare), olay `record.thinned`.
- Gerilme ve sıcaklık düğüm başına (köşe rengi, üçgen içinde ara değer); parçanın tek rengi yalnız düğümsüz parçalar için.

### Analiz katmanları: kalan büyüklükler {#analiz-katmanlari-kalan}

Durum: yapıldı (7 Aralık). `strain`, `principal_stress`, `mode_shape`, `heat_flux`, `pressure`, `current_density`, `voltage_drop`, `center_of_lift`, çizgilerin kapanması. Kablo akımı ve gerilim düşümü analizde kanal olarak kaydedilir (`cable/<id>/current`, `/drop`), kaldırma merkezi kanadın kendi ekseninde (`aero/<id>/col-x|y|z`); üçü de çizgi katmanı: kablolar kayıtlı halatları boyunca (yoksa uçları arasında), kaldırma merkezi artı ve ok. Doğrulama: kızaran telin seri üç kablosunda akım bir, en büyük yoğunluk ince kablonun I/A'sı; düz simetrik kanatta merkez çeyrek veterde, açıklığın ortasında.

`analysis.frame {layer: strain|heat_flux|pressure|principal_stress|current_density|voltage_drop|mode_shape:<n>|center_of_lift}`; çizgi
katmanlarında (akım çizgisi, oklar) kapanma: gövdenin arkasında kalan kısım çizilmez (`occlude: true`).

### Belge görüntüsü: kalan belgeler {#belge-goruntu-kalan}

Durum: bitti (7 Aralık). scope ve material_curve (6 Aralık); ladder ve fbd (7 Aralık): PLC'nin programı IEC 61131-3'ün grafik simgeleriyle (`PlcPlot`), basamaklar güç rayları arasında, her hücre simgesi ve operandıyla (kontaklar, bobinler, zamanlayıcı, sayıcı, karşılaştırma, paralel dalın dikey bağı); FBD ağları bloklar editördeki yerinde, girişler solda çıkışlar sağda, bağlar dik açılı. Ortak vektör çizim katmanı `VectorPlot` aynı çizimden SVG ve tek sayfalık vektör PDF üretir. `object` dünyanın PLC'si (tek PLC varsa verilmeyebilir), fbd `network?`. Doğrulama (`PlcPlotTests`): SVG geçerli XML, her simge ve operand yerinde; pypdf PDF'i sıkı kipte okudu, metni doğru; PyMuPDF iki biçimi de aynı resme çizdi. Yan bulgu: FBD tek satırda yazılmış bildirimlerde (`VAR a : BOOL; … END_VAR`, derleyicinin kabul ettiği) değişkenin türünü bulamıyor, program derlenmiyordu; düzeltildi. drawing ve assembly (7 Aralık): A4 yatay paftada teknik resim (`WorldDrawing`). drawing: parça kendi çerçevesinde birinci açı izdüşümüyle (ISO 5456-2: ön görünüş, altında üstten, sağında soldan görünüş) ve izometrik görünüşle, gizli çizgiler kesikli, toplam ölçüler, standart ölçek (ISO 5455), antet (ad, malzeme, kütle, ölçek, birim, izdüşüm yöntemi). assembly: dünyanın parçaları patlatılmış izometrik görünüşte (`render.frame`'in otomatik patlatmasıyla), her kalemin balonu ve parça listesi (kalem, ad, adet, malzeme, kütle; aynı parçalar tek kalem). Çizgiler `HiddenLines`'tan: kırık kenarlar (30°), açık sınırlar ve dış hatlar, her çizgi göze giden ışınla görünür ve gizli parçalara bölünür, başka bir çizginin üstüne düşen çizgi tekrar çizilmez. Doğrulama (`HiddenLinesTests`): 40 × 20 × 10 kutunun önden görünüşü 100,00 mm çizgi, gizli yok; önündeki 40 × 10 levhanın arkasında 20 × 30 blok: görünür 159,90 mm (160), gizli 20,10 mm (iki yan, 10'ar mm); Ø20 silindirin yandan dış hattı 100,00, üstten çemberi 62,81 mm (72 kenarlı çokgenin çevresi); kütleler elle hesapla aynı (alüminyum taban 259,2 g, çelik direk 123,3 g); pypdf ve PyMuPDF paftaları okudu. pcb3d (7 Aralık): taslağın kartı 3B PNG olarak (`BoardMesh`, `MeshPicture`): kart dış hattına göre kesilmiş ve katman yığınının kalınlığında laminat, üstünde ve altında lehim maskesi, kenarı çıplak, maske altında yollar, pedlerin altın kaplaması ve delikleri, viyalar, montaj delikleri, serigrafi; her parçanın gövdesi footprint'in yüksekliğinde, kendi yüzünde, kenarı boyunca ped sırası olan yanında pinlerin içine çekilmiş (DIP ve TO-220 gövdesi pinlerinden ayrık). Görünüş `view` = iso, top, bottom, front; ortografik kamera, piksel başına dört ışın. Parçalar gövde kutusu olarak çizilir; uygulamanın ayrıntılı parça modelleri uygulamada. Doğrulama (`BoardMeshTests`): 50 × 30 kartın ağı tam ±25 × ±15 mm, 1,6 mm; DIP-8 gövdesi pinlerinin ortasında ve hiçbir pinin üstünde değil, tepesi kalınlık artı footprint yüksekliği; üstten bakışta düzenin yerleştirdiği her noktada doğru renk (maske, maske altındaki yol, pedin altını, delik, gövde); aynı kart her seferinde aynı resim.

`doc.render {kind: schematic|pcb|pcb3d|drawing|assembly|ladder|fbd|scope|material_curve, format: svg|png|pdf}`; şemada semboller
kütüphanenin çizimiyle. Çiziciler çekirdekte (SVG), PNG çekirdeğin raster çizicisiyle, PDF çekirdeğin PDF yazıcısıyla.

### Görevi uygulamada seçip izlemek {#ai-gorev-kalan}

Ana oturumun (6 Aralık'ta Test ve API oturumundan devralındı). Görev dosyası `python/robotwin/task.py`'nin biçimindedir; ödülü,
başarısı ve başarısızlığı şimdiye dek yalnız Python'da hesaplanıyordu. Çekirdek de aynı dosyayı okur ve izler; uygulama ve API
aynı izleyiciyi kullanır.

**Çekirdek** (Automation klasöründe). `TaskSpec`: dosyayı okur, `load_task` gibi denetler (bilinmeyen anahtar, eksik dünya, gözlemsiz
görev, bozuk ifade; hepsi birden). `TaskExpression`: task.py'nin küçük dili (sayılar, adlar, `+ - * / ** %`, karşılaştırmalar,
`and or not`, `a if c else b`, `abs min max sqrt exp log hypot clip sum mean`); başka hiçbir şey çalışmaz. `TaskTracker`: her
adımdan sonra değerleri okur (`<sensör>.<alan>[i]`, `pose:<nesne>.<alan>[i]`, `pin:`, nesne biçimi ve `reduce`), ödülü getiriye
ekler, başarıyı ve başarısızlığı yargılar; bölüm başarıda, başarısızlıkta ya da `max_episode_steps`'te biter.

**API.**
- `task.open {path | task, world?, example?, seed?}`: görevin dünyasını `world.load` gibi yükler (dünya, tohum, yazılım,
  sensörler, `load_options`), izlemeyi başlatır. Yanıt: `{name, world, dt, max_episode_steps, values[], reward, success, failure}`.
  Kullanılamayan görev bütün sorunlarıyla `InvalidParams`.
- Her `sim.step` çağrısı bölümün bir adımıdır; `world.reset` sonrakini başlatır. Bitmiş bölümde adımlar sayılmaz.
- `task.status` → `{name, episode, step, return, ended: null | success | failure | steps, values {ad: sayı}, episodes [{episode,
  steps, return, end, time_s}], success_rate, mean_return}`. `task.close` izlemeyi bırakır. Görev açık değilken `NotLoaded`.
- Python: `Client.task_open`, `task_status`, `task_close`.

**Uygulama.** Dünya sayfasında çalıştır düğmesinin okunda **Görev…**: görev dosyası seçilir ve açık dünyada izlenir (API'nin `world` / `example` ile görevi başka bir dünyada çalıştırması gibi; projeye bağlı gezinme bozulmasın diye uygulama görevin dünyasını kendisi açmaz). Görünümün üstünde ince bir şerit: görevin adı, bölüm, adım / sınır, getiri, son sekiz bölüm renkli noktalarla (başarı, başarısızlık, adım sınırı; üstüne gelince getirisi) ve başarı oranı. Ajan dünyanın kendi denetleyicisidir (kartın kodu, betiği). Her dt × frame_skip benzetim süresi bir adımdır. Bölüm bitince dünya başa döner ve yeniden çalışır; **Durdur** koşuyu bitirir, şeridin × düğmesi görevi kapatır. Değerler API'nin okumalarıyla (çekirdekteki `Observations`) okunur: konumlar, pinler ve dünyanın kendi sensörleri (adıyla, alanları snake_case). Görevin `sensors` listesindeki API sensörleri uygulamada eklenmez; onlara dayanan değer NaN'dır.

Durum: yapıldı (6 Aralık). Çekirdek, API ve uygulama; `--snapshot --page world --fault task` şeridi örnek bölümlerle gösterir.

**Testler.** Aynı görev dosyası ve aynı ifadeler Python'da ve çekirdekte aynı değeri verir (tablo testi); tohumlu iki bölümün
getirisi ve sonu `task.status`'ta; bozuk görev bütün sorunlarıyla reddedilir; ifade dili dışındaki bir şey (öznitelik, çağrı)
reddedilir.

### Eğitimin videoları {#ai-rl-paralel-kalan}

Durum: yapıldı (6 Aralık). Videolar rl.train'de değil, Python'daki TrainingLog'da (eğitim döngüsü kullanıcının: SB3 ya da kendi döngüsü); biçim GIF.

`rl.train {…, videos: {episodes: [first, best, last] | [n…], format: mp4|gif}}`: seçilen bölümler başsız videoyla kaydedilir,
rapora bağlanır.

### Başsız resim ile uygulamanın kaydının karşılaştırılması {#basliksiz-render-kumas-kalan}

0.13'teki "Kalan 2" (nesne maskelerinin kesişim/birleşim ölçütü). Uygulamanın `--snapshot` öz denetimi ekransız çizer; fare ve
ekran istemez. Ekranda gözle karşılaştırma ekran turları açılınca.
