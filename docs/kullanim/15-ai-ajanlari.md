# 15. AI ajanları

RobotWin Studio bir program ya da AI ajanı için penceresi olmadan çalışır: uygulamanın aynı devresi, yazılımı, fiziği ve
sensörleri, bir JSON-RPC API'si (`RobotWin.Headless` ya da `--api` ile uygulama) üzerinden, Python'dan ya da AI asistanları
için bir MCP sunucusu aracılığıyla sürülür. Ajan simülasyonun tamamını görür, ona etki eder, üzerinde deney yapar ve her
sonucu okuyabileceği biçimde alır: sayılar, resimler, video, raporlar ve test sonuçları.

## İki giriş yolu

- **Bir AI asistanı (MCP):** `python -m robotwin.mcp` RobotWin'i Model Context Protocol üzerinden sunar (stdio, yalnız
  Python paketi). Asistanın yapılandırmasına:

  ```json
  {"mcpServers": {"robotwin": {"command": "python", "args": ["-m", "robotwin.mcp", "--example", "kagit-dusurme"]}}}
  ```

  Başka bir bilgisayardaki asistan ona HTTP ile ulaşır: `python -m robotwin.mcp --http 0.0.0.0:8765` bir belirteçle
  (`--http-token` ya da `ROBOTWIN_MCP_TOKEN`), uç nokta `http://HOST:8765/mcp`, her istemcinin kendi simülatörü olur.

- **Kendi betiğiniz ya da ajanınız:** `from robotwin import launch` kendi sürecinde başsız bir sunucu başlatır ve bir istemci
  verir; her API yöntemi `sim.call("yöntem", ...)` ile çağrılır, sık kullanılanların kendi Python yöntemleri vardır.
  Yöntemler [API başvurusunda](../gelistirici/API.md).

## Uygulama açılmadan bütün bir deney

`python/examples/paper_drop.py` örnek kalıptır: bir dünya yüklenir, ölçütlerle değerlendirilen bir deney koşulur, bir koşu
kaydedilir, kararı, her koşuyu, hareketli resim olarak oynatmayı ve grafikleri taşıyan tek bir HTML sayfası yazılır.

```python
from robotwin import launch

with launch(example="kagit-dusurme", firmware=False, extra_args=["--workdir", out]) as server, server.client() as sim:
    result = sim.experiment(spec, out=out + "/deney")            # karar, her koşu, junit.xml
    sim.analysis(seconds=5, accuracy="fast", rate=100)            # render'ın kaydettiği gibi bir koşu
    sim.export(out + "/rapor.html", video={"fps": 20})            # karar + video + grafikler tek sayfada
```

Deney (`spec`) neyin değiştiğini (`factors`), kaç kez (`repeats`, her biri kendi tohumuyla) ve neyin ölçüldüğünü
(`metrics`) söyler: bir gövdenin konumu, hızı, eğimi ya da sıcaklığı, bir düğümün gerilimi, bir makinenin büyüklüğü; tek
sayıya indirgenir (`final`, `max`, `mean`, `time <= 0.01` gibi bir an, `period`), bir koşunun düşmesi gereken aralıkla
(`accept`) ve teorinin verdiği değerle (`theory`). Bkz. [13. Deneyler](13-deneyler.md).

MCP sunucusu asistanın kendi okuyacağı kaynaklar da sunar: çalışan API'nin yöntemleri ve parametreleri
(`robotwin://api/methods`) ve bir kaynak kopyasında bu rehber, API başvurusu, deney rehberi, kâğıt düşürme örneği ve
kıyaslamalar. İki istemi bütün bir işi başlatır: `experiment` bir soruyu deneyle ve videolu raporla yanıtlar, `diagnose` bir
sorunu yeniden üretir, nedenini bulur ve kaydedilen durumdan bir düzeltmeyi dener.

## Bir ajanın yapabildikleri

| İhtiyaç | API | MCP aracı |
| --- | --- | --- |
| Hazır bir dünya, dosya ya da JSON açmak; dünya kurmak ve düzenlemek | `world.load`, `world.edit`, `parts.list`, `parts.describe` | `world_load`, `api_call` |
| KiCad, SPICE ya da Fritzing kütüphanesinin parçalarını, üreticinin SPICE modelini almak | `parts.import` | `api_call` |
| İçinde ne olduğunu görmek | `world.describe`, `object.list`, `machine.list` | `world_describe` |
| Parçaları yüzleri ve eksenleriyle birleştirmek, neyin hâlâ oynadığını görmek | `world.edit` (`mate`, `mate_joint`), `world.mates` | `world_edit`, `world_mates` |
| Bir devrenin parçalarını, kartını ve kablolarını üç boyutta birleştirmek, bu montajı devreye göre güncel tutmak | `assembly.sync`, `assembly.add`, `assembly.remove`, `assembly.open`, `assembly.save` | `assembly_sync`, `assembly_add`, `assembly_remove`, `assembly_open`, `assembly_save` |
| Zemini sermek, biçimlendirip boyamak, üstüne parkur parçaları koymak | `world.edit` (`terrain`, `ground`, `add_prop`), `terrain.describe`, `terrain.sample` | `world_edit`, `world_terrain`, `world_terrain_at` |
| Aşınan parçaların ömürlerinden ne kadarını kullandığı: rulmanların L10'u | `world.life` | `world_life` |
| Bir geçmenin sınırları, bir ölçü zincirinin boşluğu (en kötü durum, RSS, Monte Carlo, ısıl genleşme), bir vidanın ön yükü, bir temasın ısı iletkenliği | `assembly.fit`, `assembly.tolerance`, `assembly.bolt`, `assembly.contact` | `assembly_fit`, `assembly_tolerance`, `assembly_bolt`, `assembly_contact` |
| Tek çağrıda etki edip gözlemek | `actions` ve `observe` ile `sim.step` | `sim_step` |
| Sensör okumak (kamera resim olarak), eyleyici sürmek | `sensor.read`, `actuator.set`, `pin.write` | `sensor_read`, `sim_actuator` |
| Aynı noktadan başka bir yol denemek | `sim.checkpoint`, `sim.checkpoint_restore` (bit bit, milisaniyelerde), `sim.checkpoint_diff` | `checkpoint_save`, `checkpoint_restore`, `checkpoint_diff` |
| Gerçek robot için eğitmek: kütleler ve sürtünme her bölümde yeniden çekilir | `world.reset {randomize: {mass, friction}}` | `sim_reset` |
| Olayları yoklamadan duymak | `events.subscribe` (adımlar sürerken itilir), `events.poll` | `sim_events` |
| Bir koşuyu kaydedip her kanalını okumak | `analysis.run`, `analysis.channels`, `analysis.channel` | `analysis_run`, `analysis_channels`, `analysis_plot` |
| Koşuya bakmak | `analysis.frame`, `analysis.video`, `render.frame` | `render_replay`, `render_video`, `render_view` |
| Önce ne olduğunu birkaç satırda okumak | `analysis.summary` (arızalar ve en olası nedenleri, uyarılar, geçilen sınırlar) | `analysis_summary` |
| Raporlarını almak | `analysis.report`, `analysis.export` (HTML ya da JSON) | `report_analysis`, `report_export` |
| Deney yapmak | `experiment.run` | `experiment_run` |
| Bir dünya hakkındaki soruyu tek çağrıyla yanıtlamak: kaydedilmiş koşu, ne olduğu, ne kadar güvenilir olduğu, özet | `analysis.run`, `analysis.findings`, `analysis.reliability`, `analysis.summary` | `analysis_investigate` |
| Bir deneyin neden başarısız olduğunu bulmak ya da iki deneyi yan yana koymak | `experiment.diagnose`, `experiment.result` | `diagnosis_experiment`, `experiment_compare` |
| Sensörleri ortak saatte gerçek değerle kaydetmek | `sensors.record` | `sensor_record` |
| Eklenmiş ya da robotun kendi modülü olan GPS ve IMU'yu genişletilmiş Kalman süzgeciyle birleştirip hatasını görmek | `fusion.ekf` | `sensor_fusion` |
| Eklenmiş ya da robotun kendi modülü olan LiDAR'la 2B SLAM yapıp haritanın hatasını görmek | `fusion.slam` | `sensor_slam` |
| Gerçek bir kartı seri hattan döngüye almak | `hil.connect` | `hardware_connect` |
| Gerçek robotu canlı izlemek: ROS 2 eklem durumlarını simülasyonunkilerin yanında | `twin.shadow`, `twin.status` | `hardware_twin`, `hardware_twin_status` |
| Dünyayı başka bir araca FMI 2.0 FMU olarak vermek | `world.export_fmu` | `world_export_fmu` |
| Devreyi başka bir araca FMI 2.0 ya da 3.0 FMU'su olarak vermek | `circuit.export_fmu` | `circuit_export_fmu` |
| Döngüdeki gerçek kartlar, gidiş-dönüş ve kayıplar | `hil.status` | `hardware_status` |
| Gerçek kartı döngüden çıkarmak | `hil.disconnect` | `hardware_disconnect` |
| Bilgisayarın seri portları | `hil.ports` | `hardware_ports` |
| Bir PLC'nin programı: metni, basamakları ya da ağları, değişkenleri ve derlenmeyen yerleri | `plc.program` | `world_plc_program` |
| Çalışan PLC'ye program yüklemek ya da derlenip derlenmediğini denemek | `plc.load` | `world_plc_load` |
| PLC çiziminin blokları ve hücreleri | `plc.blocks` | `world_plc_blocks` |
| Gerçek bir PLC'yi Modbus TCP ile dünyadaki PLC'nin yerine almak | `modbus.client` | `hardware_plc` |
| Gerçek PLC bağlantısı: okumalar, hatalar, çıkışlar | `modbus.client_status` | `hardware_plc_status` |
| Gerçek PLC'yi çıkarmak | `modbus.client_stop` | `hardware_plc_stop` |
| Koşuyu duvar saatine kilitlemek | `sim.realtime` | `sim_realtime` |
| Görev dosyasının bölümlerini izlemek (ödül, başarı, başarısızlık) | `task.open`, `task.status`, `task.close` | `sim_task`, `sim_task_status`, `sim_task_close` |
| Gerçek robotun kaydını simülasyonun yanına koymak (sapma, hata, gecikme, karar) | `analysis.compare` | `validation_recording` |
| Bir kanalı ölçümle, formülle ve koşuların bandıyla çizmek; farkları | `analysis.overlay` | `analysis_overlay` |
| Analizi dosyada saklamak; saklanandan yeniden koşmadan yanıtlamak | `analysis.save`, `analysis.open` | `analysis_save`, `analysis_open` |
| Gerçek kayda en yakın dünya parametrelerini hatalarıyla bulmak | `analysis.calibrate` | `analysis_calibrate` |
| Işık, kamera ve renkler değiştirilerek etiketli eğitim resimleri (COCO, YOLO, NumPy) üretmek | `dataset.generate` | `render_dataset` |
| Örneklenmiş deneyi Monte Carlo olarak okumak: başarı oranı ve aralığı, kritik parametreler, dağılımlar | `experiment.uncertainty` | `experiment_uncertainty` |
| Başarısız bir koşudan regresyon testi (dünya, deney, pytest) yazmak | `experiment.regression` | `experiment_regression` |
| Başarısız koşunun arızasının nedenini bulmak: olay zinciri ve kesin neden | `experiment.cause` | `diagnosis_cause` |
| Bir koşunun her sonucunun yöntemi, belirsizliği ve güvenilirlik sınıfı | `analysis.trust` | `validation_trust` |
| Motorun yöntemleri kurama ve ölçüme karşı nerede sınandı | `validation.list` | `validation_cases` |
| Son analizin mühendislik raporunu yazmak (HTML, Markdown, PDF, JSON) | `report.build` | `report_build` |
| İki deneyin koşularını aynı anda karşılaştırıp farkı çizmek | `experiment.diff` | `experiment_diff` |
| Sonuçları bir düzeyde veri dosyası olarak yazmak (CSV, JSON, Parquet, VTU, STL, glTF) | `analysis.data` | `analysis_data` |
| Deneyleri bütçeyle arka planda koşturmak; duraklatmak, sürdürmek, iptal etmek, süre tahmini | `experiment.start`, `experiment.status`, `experiment.estimate` | `experiment_start`, `experiment_status`, `experiment_estimate` |
| Laboratuvar eğrisinden malzemenin ya da modelin sayıları | `material.calibrate` | `analysis_material` |
| Bir kartın kodunu değiştirip derlemek, dünyada sınamak | `firmware.build` (satır satır iletiler), sonra `experiment.run` (`junit.xml`) | `firmware_build`, `experiment_run` |
| JSON olarak yazılmış bir görevde politika eğitmek (dünya, gözlemler, eylemler, ödül, başarı) | Python `robotwin.task.load_task`, `evaluate`; `task_experiment` onu deney olarak yazar | – |
| Sınırlar ve ölçütler içinde en iyi tasarım değerlerini bulmak | `experiment.optimize` | `optimization_run` |
| Hangi çözücünün yavaş olduğunu görmek | `sim.profile` | `sim_profile` |
| Her okumanın, eylemin ve olayın biçimini bilmek (sürümlü JSON Şeması) | `api.schema`, `hello {schema_version}` | `robotwin://api/schema` kaynağı |
| Devreyi pinden pine kurmak, denetlemek, çalıştırıp kaydetmek | `circuit.new`, `circuit.edit`, `circuit.netlist`, `circuit.run`, `circuit.save` | `circuit_build`, `circuit_run` |
| Devrenin elektrik kurallarını denetlemek, önemlerini ayarlamak, bir işareti nedeniyle kabul etmek | `circuit.erc`, `circuit.edit` | `circuit_erc`, `circuit_build` |
| Devrede ya da koşuda neyin yanlış olduğunu ve ne yapılacağını bulmak; yananların yerine yeni parça koymak | `circuit.diagnose`, `circuit.part`, `circuit.repair` | `circuit_diagnose`, `sim_repair` |
| Devrenin enerjisinin nereye gittiğini ve pilin ne kadar dayanacağını görmek | `circuit.energy` | `circuit_energy` |
| Her parçanın veri sayfasındaki beslemeyi alıp almadığını ve ne zaman düştüğünü görmek | `circuit.supplies` | `circuit_supplies` |
| Tasarımın varyantlarını tutmak, birini seçmek, yan yana koşturmak | `circuit.variants`, `circuit.compare_variants`, `circuit.edit` | `circuit_variants`, `circuit_compare_variants`, `circuit_build` |
| Devreyi araç yapmak, algılayıcı, kart ve motorlarını araca yerleştirmek, araca kol ya da tutucu bağlamak | `circuit.vehicle`, `circuit.edit` | `circuit_vehicle`, `circuit_build` |
| Alınacak parçaları kaynak ve fiyatlarıyla listelemek, tedarikçinin sipariş dosyasını yazmak | `circuit.bom`, `circuit.edit` | `circuit_bom`, `circuit_build` |
| Devreyi, sayfaların pinleriyle birleşen birkaç sayfaya bölmek | `circuit.edit`, `circuit.netlist` | `circuit_build` |
| Parçaları numaralamak, sayfaya not, tablo ve çizim koymak, ağlara sınıf vermek | `circuit.edit`, `circuit.drawings` | `circuit_build`, `circuit_drawings` |
| Kartı yerleştirmek; katmanlarını, kurallarını, hat sınıflarını, çizimlerini ayarlamak; üstündekileri okumak | `pcb.layout`, `pcb.edit`, `pcb.items`, `pcb.settings` | `pcb_layout`, `pcb_edit`, `pcb_items`, `pcb_settings` |
| Kartı denetlemek ve ölçmek: kurallar, üretime hazırlık, uzunluk ve gecikme, empedans | `pcb.drc`, `pcb.readiness`, `pcb.report`, `pcb.impedance` | `pcb_drc`, `pcb_readiness`, `pcb_report`, `pcb_impedance` |
| Çalışan devreye osiloskop ya da multimetre takmak: dalga biçimi, frekans, doluluk, spektrum, çözülen UART, I²C ya da SPI | `scope.set`, `scope.read`, `meter.set`, `meter.read` | `circuit_scope`, `circuit_scope_read`, `circuit_meter`, `circuit_meter_read` |
| Devrenin frekans yanıtı ve gürültüsü: çıkışta ve girişte yoğunluk, RMS, hangi parçadan geldiği | `circuit.ac`, `circuit.noise` | `circuit_ac`, `circuit_noise` |

## Bir ajan için iyi alışkanlıklar

- **Tohum koşuyu tekrarlanır yapar:** aynı dünya, tohum ve çağrılar bit bit aynı koşuyu verir. Tohumu `world.load`'da verin
  ve raporladığınız şeyde saklayın.
- **Yeniden yüklemek yerine anlık görüntüyle dallanın:** bir karardan önce `sim.snapshot`, öteki yolu denemek için
  `sim.restore`. Geri yükleme oraya varmak ne kadar sürdüyse o kadar sürer.
- **Metne değil koda bakın:** her olayın kalıcı bir `code`'u vardır (`events.codes` listeler); iletisi insanlar içindir.
- **Ölçüt ve teoriyle değerlendirin:** her ölçüte `accept` ve `theory` koyun; deneyin `passed`'ı, `junit.xml` ve raporun
  kararı bunu söyler, elle karşılaştırılacak sayılar yerine.
- **Koşuları hızlı tutun:** `sim.profile` koşuyu yavaşlatan çözücüyü söyler; `accuracy: "fast"` ile kayıt deneyin koşuları
  gibi adım atar.
- **Dosyalar çalışma klasöründe kalır:** sunucu yalnız `--workdir`'in altını okur ve yazar; yolları onun içinde verin.
- **Kıyaslamalarla denetleyin:** `python benchmarks/run.py` beklenen sonuçları ve teorisi olan dünyaları koşar; birini
  bozan bir değişiklik önce orada görünür.
