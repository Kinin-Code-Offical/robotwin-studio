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
| Hazır bir dünya, dosya ya da JSON açmak; dünya kurmak ve düzenlemek | `world.load`, `world.edit`, `parts.list` | `load_world`, `call` |
| İçinde ne olduğunu görmek | `world.describe`, `object.list`, `machine.list` | `describe_world` |
| Tek çağrıda etki edip gözlemek | `actions` ve `observe` ile `sim.step` | `step` |
| Sensör okumak (kamera resim olarak), eyleyici sürmek | `sensor.read`, `actuator.set`, `pin.write` | `read_sensors`, `set_actuator` |
| Aynı noktadan başka bir yol denemek | `sim.snapshot`, `sim.restore` (bit bit) | `save_state`, `restore_state` |
| Gerçek robot için eğitmek: kütleler ve sürtünme her bölümde yeniden çekilir | `world.reset {randomize: {mass, friction}}` | `reset` |
| Olayları yoklamadan duymak | `events.subscribe` (adımlar sürerken itilir), `events.poll` | `events` |
| Bir koşuyu kaydedip her kanalını okumak | `analysis.run`, `analysis.channels`, `analysis.channel` | `run_analysis`, `list_channels`, `plot_channels` |
| Koşuya bakmak | `analysis.frame`, `analysis.video`, `render.frame` | `render_replay`, `replay_video`, `render_view` |
| Önce ne olduğunu birkaç satırda okumak | `analysis.summary` (arızalar ve en olası nedenleri, uyarılar, geçilen sınırlar) | `run_summary` |
| Raporlarını almak | `analysis.report`, `analysis.export` (HTML ya da JSON) | `analysis_report`, `export_report` |
| Deney yapmak | `experiment.run` | `run_experiment` |
| Gerçek robotun kaydını simülasyonun yanına koymak (sapma, hata, gecikme, karar) | `analysis.compare` | `compare_recording` |
| Bir kartın kodunu değiştirip derlemek, dünyada sınamak | `firmware.build` (satır satır iletiler), sonra `experiment.run` (`junit.xml`) | `build_firmware`, `run_experiment` |
| JSON olarak yazılmış bir görevde politika eğitmek (dünya, gözlemler, eylemler, ödül, başarı) | Python `robotwin.task.load_task`, `evaluate` | – |
| Sınırlar ve ölçütler içinde en iyi tasarım değerlerini bulmak | `experiment.optimize` | `optimize_design` |
| Hangi çözücünün yavaş olduğunu görmek | `sim.profile` | `solver_profile` |
| Her okumanın, eylemin ve olayın biçimini bilmek (sürümlü JSON Şeması) | `api.schema`, `hello {schema_version}` | `robotwin://api/schema` kaynağı |
| Devreyi pinden pine kurmak, denetlemek, çalıştırıp kaydetmek | `circuit.new`, `circuit.edit`, `circuit.netlist`, `circuit.run`, `circuit.save` | `build_circuit`, `run_circuit` |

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
