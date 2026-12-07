# Otomasyon API'si

RobotWin Studio, arayüz olmadan çalışan **belirlenimci bir simülasyon çalıştırıcısı** ve yerel bir **JSON-RPC API sunucusu** içerir. Böylece akademik robotik, ROS 2, otonom araç ve İHA çalışmaları ve robot öğrenmesi için betiklenebilir:

- devre, kartların gerçek yazılımı (ATmega328P öykünmesi, ESP32 HAL modeli) ve mekanik, uygulamanın birebir dilimlemesiyle aynı adımda ilerler; aynı tohum + aynı komutlar ⇒ bit düzeyinde aynı koşu;
- koşular işlemcinin izin verdiği hızda (çoğu sahnede gerçek zamandan çok hızlı) ilerler, sıfırlanabilir; çok sayıda örnek ayrı süreçler olarak paralel çalışır;
- sensörler adlarıyla okunur (ultrasonik parçalar, enkoderler, aracın çizgi/engel sensörleri; ayrıca herhangi bir nesneye takılabilen sanal IMU, GPS, odometri, 2B/3B LiDAR, RGB/derinlik kamerası, mesafe ve çizgi sensörleri);
- eyleyiciler üç düzeyde sürülebilir: **pinler** (istemci yazılımın yerini alır), **sürücüler** (motor sürücü kanallarının / ESC'lerin PWM görev oranı) ve **eklemler** (ideal DC motor gerilimi, hız, tork, servo açısı);
- araçlar: diferansiyel sürüş yardımcısı, quadcopter kurma / gaz / tutum / irtifa tutma hedefleri;
- devrenin içi: düğüm gerilimleri, parça başına akımlar, sıcaklıklar ve arızalar, çözücünün ham sinyalleri;
- kart başına seri giriş/çıkış, yazılım değiştirme, olaylar (parça arızaları, çarpmalar, darbeler, uyarılar).

## Hızlı başlangıç (Python)

```python
from robotwin import launch

with launch(example="car", seed=1) as server:            # kendi sürecinde başsız sunucu
    sim = server.client()
    sim.add_sensor("lidar", name="scan", object="O1", offset=[0, 0, 0.05])
    sim.add_sensor("odometry", name="odom", object="O1")
    sim.drive(0.2, 0.0)                                   # 0,2 m/s ileri
    r = sim.step(dt=0.01, steps=100, observe=["scan", "odom"])
    print(r["time"], r["rtf"], r["observation"]["odom"]["position"])
    sim.reset(seed=1)                                     # aynı tohum → aynı koşu
```

Çalışan bir sunucuya bağlanmak: `RobotWinClient("127.0.0.1", 5555)`. Pekiştirmeli öğrenme (`RobotWinEnv`, Gymnasium uyumlu), paralel ortamlar ve taklit öğrenme [`python/README.md`](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/python/README.md) içinde anlatılır.

## Python istemcisi olmadan

Protokol TCP üzerinden düz JSON satırlarıdır; her dil kullanılabilir. PowerShell:

```powershell
$c = [System.Net.Sockets.TcpClient]::new("127.0.0.1", 5555)
$s = $c.GetStream(); $w = [System.IO.StreamWriter]::new($s); $r = [System.IO.StreamReader]::new($s)
$w.WriteLine('{"jsonrpc":"2.0","id":1,"method":"world.load","params":{"example":"car"}}'); $w.Flush(); $r.ReadLine()
$w.WriteLine('{"jsonrpc":"2.0","id":2,"method":"sim.step","params":{"dt":0.01,"steps":100,"observe":["pose:O1"]}}'); $w.Flush(); $r.ReadLine()
```

## Parçalar nasıl birleşir

```mermaid
flowchart LR
    P["Sizin kodunuz<br/>Python, ROS 2, C#, PowerShell…"] -- "JSON-RPC 2.0<br/>TCP üzerinden satır başına bir JSON" --> S["API sunucusu<br/>RobotWin.Headless ya da RobotWinStudio.exe --api"]
    S --> R["WorldRunner / VehicleRunner"]
    R --> F["Yazılım<br/>ATmega328P, ESP32"]
    R --> C["Devre çözücü"]
    R --> M["Dünya fiziği<br/>gövdeler, hava, gaz, ısı"]
    R --> RA["Radyo ortamı<br/>ESP32 ↔ kumandalar"]
    R -- "gözlem, olaylar" --> S
    S -- "sonuç" --> P
```

## Sunucuyu başlatmak

| Komut | Ne yapar |
| --- | --- |
| `RobotWin.Headless --api 5555` | Platformlar arası başsız sunucu (.NET 10, Windows/Linux/macOS). Uno ya da Nano'nun yalnız kaynağıyla (HEX'siz) gelen çizimi uygulamanın derlediği gibi arduino-cli ile derlenir: kurulu uygulamanın derleyicisi ve AVR çekirdeği, ya da verilen (`--arduino-cli`, `ROBOTWIN_ARDUINO_CLI`) veya kurulu olan (Arduino CLI, PATH); HEX `%LOCALAPPDATA%/RobotWin/build/avr` altında saklanır, derlenmeyen çizim yeniden denenmez; derleyici yoksa kart boşta kalır ve bir olay nedenini söyler. |
| `RobotWin.Headless --api 0 --example car --parent-pid 1234` | Boş bir port seçer, örneği yükler; `ROBOTWIN_API_READY port=<n>` satırını yazar; üst süreçle birlikte kapanır. |
| `RobotWin.Headless --run 5 --world robot.rwworld [--dt 0.01] [--seed 3]` | Toplu koşu: JSON raporu `build` (sürüm, commit, platform, çalışma zamanı) ile standart çıktıya yazar (çözücü durduysa çıkış kodu 4, bir parça ya da makine arızalandıysa, örneğin PLC STOP'a düştüyse 5). |
| `RobotWinStudio.exe --api 5555 [--world f.rwworld]` | Uygulamanın kendisi, pencere açmadan: dünya gövdeleri uygulamanın 3B modellerinden gelir (arayüzle birebir aynı fizik), ESP32 çizimleri uygulamanın MSVC ayarlarıyla derlenir. |
| `RobotWinStudio.exe --bake-geometry f.rwworld [--out g.json]` | Uygulamanın gövde geometrisini dünyanın yanına yazar (`f.rwworld.geometry.json`); başsız araç onu kendiliğinden kullanır. |

Ortak seçenekler: `--seed N`, `--no-firmware`, `--firmware-dir KLASÖR` (`builtin:` hex dosyaları için), `--host ADRES --allow-remote` (geri döngü dışı), `--token T`, `--workdir KLASÖR`. Aracı derlemek: `dotnet build tools/RobotWin.Headless -c Release` (çıktı `builds/RobotWin.Headless/Release/net10.0/`).

Sunucu varsayılan olarak yalnızca `127.0.0.1` üzerinde dinler. Başka bir makineden erişim için `--host 0.0.0.0 --allow-remote --token GIZLI` kullanın; istemci ilk çağrıda `hello {"token": "GIZLI"}` göndermelidir.

**Güvenlik.**

- **Belirteç varsayılan:** `--token T` verilmezse sunucu bu koşu için bir belirteç üretir ve hazır satırında yazar (`ROBOTWIN_API_READY port=5555 ... token=…`); istemci her şeyden önce `hello {"token": "…"}` gönderir (Python'daki `Server` bunu kendisi yapar). `--no-token` belirteci kapatır, yalnız yerel adreste.
- **Dosyalar çalışma klasöründe:** `world.load`, `geometry`, `world.save`, `world.export_geometry` ve `firmware.set` yalnız `--workdir` içindeki yolları alır (varsayılan: sunucunun başlatıldığı klasör; göreli yollar ondan), her biri kendi uzantısıyla.
- **Sınırlı istekler:** bir satır en çok 32 M karakter, bir toplu istek en çok 256 istek, tek bir `sim.step` duvar saatinde en çok 300 s (sonra `"truncated": true` ile döner); aynı anda en çok 16 istemci. İlk satırı JSON nesnesi ya da dizisi olmayan bağlantı (örneğin bir web sayfasının HTTP isteği) okunmadan kapatılır. Bir yöntemin hatası her zaman bir yanıttır, sunucunun sonu değil.
- **Dünyaların ağ sunucuları yerel kalır:** API'den yüklenen bir dünya Modbus TCP ve OPC UA'yı yalnız 127.0.0.1'de sunar; sunucu `--allow-remote` ile başlatılmadıysa.

**Kapsayıcıda.** Deponun `Dockerfile`'ı başsız aracı Linux x64 için kendi .NET'iyle kurar:

```bash
docker build -t robotwin-headless .
docker run --rm -p 5555:5555 robotwin-headless                     # API; belirteci hazır satırında
docker run --rm robotwin-headless --run 2 --example car            # toplu koşu, JSON raporu standart çıktıda
docker run --rm -v "$PWD:/work" robotwin-headless --experiment /work/sweep.json --out /work/results
```

API kapsayıcının içinde her adresi dinler ve belirtecini ister; dosyaları yalnız `/work` altında okur ve yazar. CI imajı her
push'ta kurup çalıştırır.

## Kablo protokolü

TCP üzerinden JSON-RPC 2.0, **satır başına bir JSON değeri** (UTF-8, `\n`). İstekler toplu gönderilebilir (bir JSON dizisi). `id` taşımayan bildirimlere yanıt verilmez. Sonlu olmayan sayılar `null` olarak gönderilir (ör. dönüşü olmayan bir LiDAR ışını). Bütün bağlantılardan gelen istekler geliş sırasıyla birer birer yürütülür; yalnız üç hafif istek, bir adım sürerken başka bir bağlantıya hemen yanıtlanır: `ping`, `sim.status` (çalışan adımın 50 ms'de bir bıraktığı durum, `stepping: {done, of}` ile) ve `sim.cancel` (çalışan adımı şimdiki diliminden sonra durdurur; adımın sonucu `"cancelled": true` taşır).

```text
→ {"jsonrpc":"2.0","id":1,"method":"world.load","params":{"example":"car","seed":7}}
← {"jsonrpc":"2.0","id":1,"result":{"kind":"world","title":"Araba","objects":[...],...}}
→ {"jsonrpc":"2.0","id":2,"method":"sim.step","params":{"dt":0.01,"steps":50,"actions":[{"drive":{"v":0.2,"w":0}}],"observe":["O2.encoder","pose:O1"]}}
← {"jsonrpc":"2.0","id":2,"result":{"time":0.5,"steps":50,"rtf":1.8,"observation":{...},"failed":[],"halted":false}}
```

Hata kodları: `-32700` ayrıştırma hatası, `-32600` geçersiz istek, `-32601` bilinmeyen yöntem, `-32602` hatalı parametre, `-32603` iç hata, `-32001` yüklü bir şey yok, `-32002` bulunamadı, `-32003` bu kipte desteklenmiyor, `-32004` yetkisiz.

Her hata bir `data` taşır: `reason`, programlar için kalıcı bir İngilizce sözcük (`parse_error`, `invalid_request`, `unknown_method`, `invalid_param`, `invalid_data`, `invalid_world`, `not_loaded`, `unsupported`, `unauthorized`, `outside_workspace`, `no_firmware`, `circuit_error`, `internal`, ya da olmayan bir şey için `unknown_<tür>`: `unknown_object`, `unknown_sensor`, `unknown_board`, `unknown_pin`, `unknown_part`, `unknown_actuator`, `unknown_machine`, `unknown_body`, `unknown_file`, `unknown_observation`); hatalı bir parametre varsa `param` (`steps`, `actions[1].pin` …); istek simülasyonu değiştirmeye başlamışsa `time`, simülasyon zamanı. İletiler İngilizcedir ve insanlar içindir; programlar `reason`'ı okur. Ayrıca `received` (o parametre için gönderilen), `suggestions` (hata biliyorsa büyük olasılıkla kastedilen değerler: malzeme, sıvı, parça, parametre adı; `waterr` → `water`), `world_modified` (yalnız istek simülasyonu değiştirmişse true; o zaman `time` ne zaman olduğunu söyler) ve `recoverable` (sunucunun kendisi çökmedikçe true: oturum olduğu gibi sürer) taşır.

Dünya gövdesinin parametreleri (`world.edit` `params`) fiziğin okuduğu gibi denetlenir: okunan bir addan bir harf kaymış ad reddedilir (`unknown_param`, `cloth.cellz` → `cloth.cells`), sıvının ya da açık suyun adı var olan biri olmalıdır (`unknown_liquid`), sayılan ya da boyutlu olanlar aralığında olmalıdır (`out_of_range`: `cloth.cells` 2 … 80, `flex.segments` 2 … 40 …); hiçbirine yakın olmayan ad tutulur ve sonucun `warnings` listesinde söylenir.

```text
← {"jsonrpc":"2.0","id":3,"error":{"code":-32602,"message":"'steps': expected a whole number","data":{"reason":"invalid_param","param":"steps","received":2.5,"world_modified":false,"recoverable":true}}}
```

**Ya hep ya hiç.** Bir istek bir şeyi değiştirmeden önce bütün parametrelerini denetler, gözlem adlarını arar ve eylemlerini etkisiz dener: hata dönen `sim.step`, `world.reset` ve `world.load` zamanı ilerletmemiş, eylem uygulamamış, dünyayı sıfırlamamış ya da değiştirmemiştir. **Sayılar JSON sayısıdır:** sonlu (`"3"`, `true`, `Infinity` olmaz), sayım olan yerde tamsayı (`steps`, `seed`, `max`: `2.5` yuvarlanmaz, reddedilir) ve makul bir aralıkta (konum ±100 km, `dt` 1 µs … 10 s, motor gerilimi ±1000 V içinde). Açma/kapama parametreleri yalnız `true` ve `false` alır. `world_json` sıkı okunur: dünyada olmayan bir alan ya da yanlış türde bir değer, adını söyleyen bir hatadır. Toplu istek ya hep ya hiç değildir: istekleri sırayla çalışır, her biri kendi yanıtını alır.

Birimler: SI (m, s, rad, V, A, °C); adında belirtilen yerlerde (`rpy_deg`, `angle`) derece. Çerçeveler: dünya Z yukarı; gövde ve sensörlerde x ileri / y sol / z yukarı (ROS REP-103). Kuaterniyonlar `[x, y, z, w]`.

## Zaman modeli

`sim.step {dt, steps}` `steps × dt` saniye ilerletir. Her `dt` içeride uygulamanın aynı adım dilimlerine bölünür (1 ms; ATmega328P varsa 50 µs; ESP32 varsa 100 µs): yazılım → devre çözücü (uyarlanır, `max_step` varsayılanı uygulamadaki gibi 2e-4 s) → mekanik (1 ms sabit adım). Yanıt o çağrının duvar saati süresini ve gerçek zaman çarpanını verir; `sim.status` ortalamaları tutar. `pace: 1.0` çağrıyı duvar saatine kilitler (0,5 = yarı hız). Masaüstü işlemcide tipik gerçek zaman çarpanı: mikro quadcopter ≈ 15–30×, analog çizgi izleyen ≈ 14×, iki tekerlekli dünya arabası ≈ 1,7× (dünya fiziği, 16 çözücü yinelemesi), yazılımlı Arduino robotu ≈ 0,8× (çevrim doğruluklu AVR öykünmesi). Daha çok iş için daha çok süreç kullanın.

Mekanik tam 1 ms'lik adımlarla ilerler: bir çağrının `dt`'sinden artan süre sonraki çağrıyı bekler; bu yüzden bir poz mekaniğin son tam adımıdır (`sim.status` bunun zamanını `mechanics_time` olarak verir, `time`'ın en çok 1 ms gerisinde) ve aynı toplam süre, çağrılara nasıl bölünürse bölünsün aynı pozları verir.

## Kipler

- **Dünya** (`.rwworld` ya da `example` ile Dünya sayfasının hazır dünyalarından birinin adı): Dünya sayfasının kum havuzu dünyaları. Adlar uygulamadaki şablon adlarıdır: `servo-arm`, `z-axis`, `car`, `factory-cell`, `scara-cell`, `esp32-quad`, `shell-box`, `motor-glider`, `glider`, `esp32-mdns`, `esp32-internet`, `hydraulic-press`, `esp32-espnow`, `esp32-neopixel`, `trafik-isigi`, `ps5-car`, `kapali-gezgin`, `ps5-plane`, `water-rocket`, `sugar-motor`, `solid-rocket`, `surfaces`, `containers`, `su-bardagi`, `esnek-govdeler`, `buhar-kapak`, `sarkac`, `kagit-dusurme`, `su-alti-robotu`; `hello` bunları listeler. Birkaç şablon henüz yalnız uygulamada kurulur (yerleşimleri bir parçanın 3B modelini okur); biri yüklenince bunu söyler. Nesnelerin kimlikleri `O1`, `O2` …; hareketli çıkışı olan bileşenler (motor mili, servo kolu) eyleyicidir; kartlar programlanabilir.
- **Araç** (Montaj sayfası düzeneği olan `.rwproj` ya da `example: "line-follower" | "obstacle-avoider" | "quadcopter"`): şema simülasyonunun robot arabası / quadcopter'ı ve arenası. Gövde `vehicle` nesnesidir; hazır sensörler `odom`, `imu`, `gps` ve takılı her sensör için bir tane (refdes adıyla).

## Yöntem başvurusu

### Oturum

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `hello` | `token?`, `schema_version?` (istemcinin yazıldığı şema sürümü) | ad, `api_version` ("1.0"), çalışan yazılım (`version`, `commit`, `platform`, `runtime`: bir sonucu yinelemek için onunla kaydedin), arka uç (`headless`/`studio`), sensör türleri, örnekler, `schema_version`; `schema_version` sorulunca `schema_compatible` (aynı ana sürüm) ve `schema_note` |
| `api.schema` | `def?` (tek bir tanım: `sensor_reading`, `reading_lidar`, `observation`, `action`, `event`, `step_result` …) | sensör okumalarının, gözlemlerin, eylemlerin, olayların ve `sim.step` yanıtının JSON Şeması (2020-12), `version`'ıyla; [`schema/robotwin-api.schema.json`](../schema/robotwin-api.schema.json) olarak yayımlanır. Eklenen bir alan küçük sürümü, kaldırılan ya da adı değişen büyük sürümü artırır; istemci bilmediği alanları yok sayar |
| `api.schema` `{method}` | `method` | bir yöntemin parametreleri JSON Schema 2020-12 olarak, imzasından okunmuş (`type`, `enum`, `default`, `required`, `x-instead-of`), sonucunun tanımı ve `checked` (parametre adlarının denetlenip denetlenmediği) |
| `api.openrpc` | – | her yöntemin OpenRPC 1.3 belgesi, istemci üreticileri için |
| (her yöntem) | | yöntemin bir parametresinden bir harf kaymış ad ("durationn") onunla birlikte reddedilir (`suggestions`); hepsinden uzak bir ad yanıtlanır, sonucun `warnings`'i kullanılmadığını söyler; aralığı dışındaki sayı aralığını `expected` {type, min, max} ile söyler |
| `ping` | – | `"pong"` |
| `methods` | – | `{yöntem: yardım}` |
| `shutdown` | – | `true`; süreç kapanır |

### Dünya

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `world.load` | şunlardan biri: `path` (.rwworld / .rwproj), `example`, `world_json`, `project_data` (base64 bir .rwproj); `seed`=0, `firmware`=true, `start`=`steady` (`rest`: devre t = 0'da enerjilenir, her kondansatör boş, gerçeğindeki gibi; `steady`: DC çalışma noktasından), `network`=false (dünyanın Modbus TCP ve OPC UA sunucuları çalışırken modüllerinin verdiği adres ve portta açılır: bir PLC ya da SCADA programı onları gerçek modüller gibi okur ve sürer), `max_step`=2e-4, `rel_tol`=1e-3, `damage`=true, `mode`=`accurate` (`fast`: `sim.mode` gibi), `geometry` (pişmiş JSON yolu), `environment` (dünya kipi: `{track: "oval"\|"eight"\|"none", track_scale, friction, gravity, ambient_c, humidity (0 … 1; öntanımlı 0) ve bir deneyin değiştirebildiği öbür dünya ayarları, snake_case ya da adıyla (air_density, wind_x, wind_y, wind_z, gust, floor_material …; yanlış yazılan reddedilir), obstacles: [{x, y, size_x, size_y, height}], clear_obstacles}`), `arena` (araç kipi: `oval`, `eight`, `obstacles`, `empty` …), `sensors` (`sensor.add` parametrelerinin listesi) | `world.describe` ile aynı |
| `parts.list` | `query?`, `category?`, `max`=200 | eklenebilenler: katalogun hazır parçaları (TT motor, 4×AA pil kutusu) ve çıplak parçaları, `[{id, name, category, part, pins[]}]` |
| `world.edit` | `ops`: düzenlemeler listesi (aşağıda), en çok 500 | `{ids, world}`: her düzenlemenin yaptığı ya da dokunduğu kimlik ve `world.describe`. Ya hep ya hiç: biri başarısızsa yüklü dünya olduğu gibi kalır; hepsi tutunca dünya yüklemenin ayarlarıyla (tohum, yazılım, çözücü) baştan kurulur |
| `edit.undo`, `edit.redo` | – | son düzenleme (`world.edit`, `circuit.edit` ya da `pcb.edit`, `model.edit`) geri alınır ya da yeniden yapılır, en çok 50 `{undone \| redone, left, world?}`; `world.undo` ve `world.redo` aynıdır. Her düzenleme yöntemi `dry_run` da alır: bütünüyle denetlenir, hiçbir şey uygulanmaz; `world.edit` neyi ekleyip sileceğini ve değiştireceğini `would`'da söyler |
| `world.reset` | `seed?`, `randomize?: {position: σ m, yaw_deg: σ, mass: yayılım, friction: yayılım, sensor_noise: yayılım, action_latency_ms: ms ya da [alt, üst]}`, `observe?: [adlar]` | `{time: 0, seed, randomized?, observation?}`: devreyi, yazılımı ve fiziği baştan kurar; eklenen sensörler kalır; eyleyici komutları silinir. Bir dünyada `mass` (0 … 0,9) her serbest nesnenin kütlesini, `friction` zeminin sürtünmesini yüklendiği hâlin ± o payı içinde tohumdan çeker (aynı tohum, aynı dünya; alan rastgeleleştirmesi için), `sensor_noise` eklenen her sensörün gürültüsünü (σ) aynı biçimde çeker, araçta da; `action_latency_ms` her `sim.step` eyleminin gönderildikten o kadar sonra ulaşmasını sağlar (bir sayı ya da [alt, üst] içinde çekilen), adım ulaştığı anda bölünür; `randomized` çekilenleri verir (nesnelere göre `mass_kg`, `friction`, sensörlere göre `sensor_noise`, `action_latency_ms`); onlarsız bir sıfırlama dünyayı yüklendiği gibi geri getirir |
| `project.map` | `folder`, `depth`=3 | `{folder, documents: [{path, kind, title, modified, unreadable, used_in, uses}]}`: klasördeki RobotWin belgeleri (project, world, part, library, analysis, recording); bir projeyi kullanan dünyalar (`used_in`), bir dünyanın tuttuğu projeler (`uses`), her biri `{world, project, as: robot \| board, name, state}` |
| `project.validate` | `path` (bir .rwproj, .rwworld, .rwpart, model dosyası ya da klasör), `depth`=3 | belgeler uygulamanın kendi yükleyicileriyle açılır; eksiksiz ve düzenlenebilir açılmayacak olanlar: `{documents, errors, warnings, clean, issues[{document, severity, code, subject, detail}]}`. Hatalar `unreadable`, `unknown_part` (uygulama düzenleyemediği boş bir kutu gösterir), `broken_link` (hiçbir nesneye bağlı olmayan eklem, kablo ya da sensör), `missing_file` (model ya da robotun projesi yok), `missing_field`, `duplicate` (aynı referanslı iki parça), `erc` (devrenin elektrik kuralı hataları); uyarılar `out_of_date` (robotun projesi yerleştirildikten sonra değişti), `no_firmware` |
| `world.links` | – | `{robots: [{id, name, path, state, objects, overrides: [{object, field, robot, now}]}], boards: [{design, name, path, state, objects}]}`: projelerinden konan robotlar ve tek başına konan kartlar; `state` `up_to_date`, `source_changed`, `source_missing` ya da `source_unreadable` (proje `path`'ten yeniden okunur) |
| `world.describe` | – | `kind`, `title`, `environment` (pistin `start` [x, y, yaw] dahil), `objects` (id, ad, tür, parça, poz, geometri: şekil/min/max/kütle/çıkış/sensör), `joints`, `cables`, `boards`, `actuators`, `sensors` (araç kipi: tür, kütle, boyutlarla `vehicle` bloğu) |
| `world.life` | – | `bearings` [{`joint`, `part`, `name`, `c_n`, `c0_n` (kataloğun dinamik ve statik yük sayıları), `revolutions`, `load_n` (şimdiki eşdeğer yük), `mean_load_n` (koşunun küp ortalaması), `damage` (L10'un kullanılan payı), `life_revolutions`, `life_h` (koşunun yük ve hızında L10), `static_safety` (C0 bölü en büyük statik yük), `peak_static_n`}]: dünyanın millerinin döndüğü rulmanlar (608, 688, 625, 6000), ISO 281 ve Palmgren–Miner ile; `gears` [{`coupling`, `part`, `name`, `teeth`, `module_mm`, `material`, `form_factor` (Lewis'in Y'si), `root_stress_mpa`, `peak_root_stress_mpa`, `revolutions`, `damage` (bir dişin çevrimlerinin Miner toplamı), `life_h`}]: kavrayan dişlilerin dişlerinin malzemenin S-N doğrusundaki eğilme yorulması; `bushes` [{`joint`, `kind` (plastic: kuru POM; bronze: yağ emdirilmiş), `bore_mm`, `load_n`, `sliding_m`, `worn_mm3`, `worn_um` (Archard, V = k·F·s), `temperature_c`, `oil_cst` (Walther ile VG 68), `hersey` (μN/P), `petroff_mu`}]; `bolts` [{`joint`, `screws`, `torque_nm`, `assembly_preload_n`, `preload_n` (eklemin sıcaklığının değiştirdiği), `temperature_c`, `load_n`, `slip_n`, `separating_n`, `grip_mm`}]: vidalı bağlantılar (`vida-somun`); olaylar `bolt_loose`, `bolt_slipping`, `bearing_l10_reached`, `bearing_overloaded` ve `gear_tooth_fatigue` |
| `world.phase` | – | `species` [{`species` (sıvı ya da buhar, ör. `water`), `boiled`, `evaporated`, `mist_formed`, `mist_evaporated`, `condensed_on_parts`, `dew`, `frost`, `dried`, `sublimated`, `frozen`, `melted` (her biri {`kg`, `heat_j`}: dünya başladığından beri bu yolla faz değiştiren kütle ve aldığı ya da verdiği gizli ısı), `heat_taken_j` (buharlaşma, süblimleşme, erime), `heat_given_j` (yoğuşma, kırağılaşma, donma), `vapour_in_kg`, `vapour_out_kg` (havaya giren ve havadan çıkan)}] |
| `world.vessel` | `id` (bir sıvı) | `id`, `closed` (false: sıvı odaya açık, başka alan gelmez), `pressure_pa`, `air_pa` (kapatılan hava), `vapour_pa`, `saturation_pa` (sıvının sıcaklığında buharın), `relative_saturation`, `temperature_c`, `volume_l` (üst boşluk), `boiling_point_c` (o basınçta), `vented` |
| `assembly.fit` | `size_mm`, `fit` (delik/mil: `H7/g6`, `H7/p6`, …), `hole_material?`, `shaft_material?`, `hole_c`=20, `shaft_c`=20 | `hole`, `shaft` {`class`, `lower_um`, `upper_um`}, `min_um`, `max_um` (boşluk; eksisi sıkılık), `kind` (clearance \| transition \| interference), `at_temperature?` {`min_um`, `max_um`, `kind`}: ISO 286'nın sınırları (IT5–IT11; miller d e f g h js k m n p, delikler D E F G H JS; 500 mm'ye dek) |
| `assembly.tolerance` | `dims` [{`name?`, `nominal_mm`, `lower_mm`, `upper_mm` ya da `class` (anma ölçüsünde ISO 286 sınıfı), `direction`=1 (−1 boşluktan alır), `distribution`=normal \| uniform, `material?`, `temperature_c`=20}], `limit_mm`=0, `runs`=10000, `seed`=1 | `nominal_mm`, `mean_mm`, `worst` {`min_mm`, `max_mm`}, `rss` {`sigma_mm`, `min_mm`, `max_mm`, `below_limit`}, `monte_carlo` {`runs`, `mean_mm`, `sigma_mm`, `min_mm`, `max_mm`, `below_limit`}: bir ölçü zincirinin boşluğu, her ölçü malzemesiyle 20 °C'den büyüyerek |
| `assembly.bolt` | `torque_nm?` (öntanımlı: vidanın ya da parçanın izin verdiği kadar), `grip_mm`=6, `part_material`=steel, `thread_friction`=0.12, `head_friction`=0.12, `face_friction`=0.2, `delta_t`=0 | `preload_n`, `screw_limit_n` (VDI 2230: R_p0.2'nin ν 0.9'u), `bearing_limit_n` (somun altında parçanın akması), `torque_at_limit_nm`, `screw_stiffness_n_um`, `part_stiffness_n_um` (Shigley'in kesik konileri), `joint_constant`, `thermal_change_n`, `separating_n`, `slip_n`: M3 8.8 vida ve somun |
| `assembly.contact` | `material_a`, `material_b`=material_a, `pressure_kpa`, `roughness_um`=1 (RMS, her yüzey), `roughness_b_um?`, `air`=true | `solid_w_m2k`, `gas_w_m2k`, `total_w_m2k`, `resistance_m2k_w`, `regime` (plastic \| elastic): bastırılmış iki yüzeyin ısıl temas iletkenliği, pürüzlerden Mikic–Yovanovich, aradaki gazdan Yovanovich |
| `analysis.topology` | `nelx`=60, `nely`=20, `nelz`=1 (2 ve üstü: altıyüzlülerden bir kutu, (nely + 1)·(nelz + 1) ≤ 300, uzun kenar x), `volume`=0.5, `penalty`=3, `radius`=2.4, `filter`=sensitivity \| density, `preset?` (mbb; kutuda bütün derinlik boyunca), `loads?` [{`x`, `y`, `z?`, `fx`, `fy`, `fz?`}], `supports?` [{`x`, `y`, `z?`, `fix`: x \| y \| z \| xy \| xyz …}], `max_iterations`=500 (kutuda 200) | `compliance`, `iterations`, `volume`, `densities` (üstten satır satır; kutuda z 0'dan katman katman): dikdörtgen ya da kutu biçimli bir eleman ızgarasında yükler ve mesnetler altında malzemenin nereye gideceği; SIMP ve optimallik ölçütü (88 satırlık kod gibi, 3B'de top3d gibi) |
| `world.save` | `path` | yüklü dünyayı (`environment` değişiklikleriyle) `.rwworld` olarak kaydeder; uygulamanın Dünya sayfasında açılır. Tasarımı kaydeder: bir bölümün rastgele kütleleri ve sürtünmesi girmez; API ile eklenen sensörler onunla kaydedilir (yüklenince yeniden eklenir), `temporary: true` ile eklenenler dışında |
| `world.export_geometry` | `path?` | gövde geometrisi + kablo uzunlukları (`.geometry.json` biçimi) |
| `world.export_fmu` | `path` (.fmu), `inputs`[] (`actuator.mode`: voltage, duty, speed, torque ya da angle; `pin.PIN`: PWM doluluğu 0 … 1), `outputs`[] (`sensor.field`, noktalarla okumanın içine, sayılarla listelerine; `actuator.field`, `actuator.list`'ten; `object.x`, `y`, `z`, `vx`, `vy`, `vz`, `wx`, `wy`, `wz`, `roll`, `pitch`, `yaw`; `pin.PIN.voltage`; `time`), `step_s`=0.01, `firmware`=false, `name?`, `runtime?` (robotwin_fmu.dll) | yüklü dünya, sensörleriyle, FMI 2.0 ortak benzetim FMU'su olarak (`binaries/win64`): FMU'nun ikilisindeki motor dünyayı koşar, her iletişim adımı girişleri yazar ve dünyayı `step_s` adımlarla koşar; çıkışlar birimleriyle. Adlar dünya bir kez koşturularak denetlenir. `{path, bytes, identifier, guid, step_s, inputs[{name, vr, unit}], outputs[…]}`. Hatalar: `runtime_missing` (tools/scripts/build_fmu_runtime.ps1 derler), `invalid_param` (sürülemeyen ya da okunamayan ad; `inputs` ya da `outputs` altında) |

`world.edit`'in düzenlemeleri (konumlar m, açılar derece; nesne kimliği ya da adıyla):

| `op` | Alanlar |
| --- | --- |
| `add_part` | `part` (`parts.list`'ten bir kimlik), `name?`, `position?`, `rpy_deg?`, `fixed?`, `mass_g?`, `params?` |
| `add_body` | `shape` (box, plate, cylinder, sphere, wheel), `size` [x, y, z], `material?`, `name?`, `position?`, `rpy_deg?`, `fixed?`, `mass_g?`, `params?` |
| `move` | `id`, `position?`, `rpy_deg?` |
| `set` | `id`, `name?`, `fixed?`, `mass_g?`, `material?` (gövde), `params?` (`{ad: değer}`, null birini kaldırır) |
| `remove` | `id` (kabloları ve eklemleri de gider) |
| `connect` | `a`, `b` olarak `nesne:pin` (`"Pil:+"`; parçanın pini katalogdan denetlenir), `awg?`=24, `length?` (m), `color?` |
| `disconnect` | `cable` (kimlik ya da ad) |
| `join` | `a`, `b` (nesneler), `fastening?` (`vida-somun`, `vida-plastik`, `siyanoakrilat`, `epoksi`, `sicak-tutkal`, `bant`, `kelepce`, `lehim`: dayanımı ve ısı yolu), `name?` — ikisi uygulamadaki gibi birbirine sabitlenir; `kind`: `fixed` (varsayılan) \| `hinge` \| `slider`, `axis?` [x, y, z] ve `anchor?` [x, y, z] m ile (dünya çerçevesi): `a`, `b` üzerinde eksen çevresinde döner ya da eksen boyunca kayar, uygulamanın bağ aracının kurduğu gibi; verilmeyen o aracın bulduğu gibi parçalardan bulunur (menteşe hareketli parçanın yuvarlak ekseni ya da en ince yanı çevresinde, küçük bir tutucunun ortasında ya da parçanın tutucuya yakın ucunda; kızak en uzun yanı boyunca) (bağlayıcı yalnız sabit bağı tutar); eklemin kimliğini döndürür |
| `unjoin` | `joint` (kimlik ya da ad) |
| `add_robot` | `path` (bir `.rwproj`), `position?`, `yaw_deg?`, `name?` — projenin montajı (kaydedilen, yoksa devresinden kurulan) projesine bağlı tek bir robot olarak, ortası `position`'da; kimlik robotunkidir (`R1`) |
| `refresh_robot` | `robot` (kimlik ya da ad) — proje değiştiyse projesinden güncellenir: yeri ve dünyaya kurulan kablolar ve eklemler korunur, parçası kalmayan bağlantı kaldırılır |
| `unlink_robot` | `robot` — nesneleri dünyanın kendi nesneleri olarak kalır, projeyi artık izlemez |
| `remove_robot` | `robot` — nesneleri, eklemleri ve kabloları çıkarılır |
| `revert` | `id`, `field?` (`name`, `material`, `mass`, `static`, `color`, `param:<anahtar>`) — robotun bir parçası robotunun getirdiği hâline döner: tek alan ya da dünyada değişen hepsi |
| `scatter` | `shape` (box, sphere, cylinder), `count`=20 (≤2000), `center` [x, y, z], `radius`=1 m, `size_min`=0.05, `size_max`=0.15 m, `seed`=1, `material?`, `fixed`=true — rastgele boy ve yönde engeller dairenin içine birbirine değmeden serpilir; kimliği yapılanların listesidir (daire ayrı tutamazsa daha az) |
| `refresh_board` | `board` (kart nesnesinin kimliği ya da adı, ya da tasarımının kimliği) — kartın her kopyası yerinde durarak projesinin devresini, PCB'sini ve kodunu alır; kartta artık olmayan bir parçaya giden kablo kaldırılır (robotun kartı robotunu izler) |

Bir düzenlemenin almadığı alan (`positon`) olası olanıyla reddedilir; bilinmeyen parça kimliği (`cap-100ue`, `18650`) olası parçayla (`ecap-100u`, `bat-18650`) ve benzerleriyle. Hiçten bir dünya kurmak için boş atölyeden başlayın (`world.load {"example": "empty"}`). Python'da: `sim.parts("motor")`,
`sim.edit([{"op": "add_part", "part": "bat-4aa", "name": "Pil"}, …])`.

### Adımlama ve olaylar

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `sim.step` | `dt`=0,01 (≤10), `steps`=1 (ya da `duration`: `dt`'lik tam adımlar, sonuncusu tam o süreye varacak kadar kısaltılır), `actions?` (önce uygulanır, aşağıya bakın), `observe?` (adlar), `pace?`, `stop_on_failure?`, `events?` | `time`, `steps`, `sim_time`, `wall_time`, `rtf`, `halted`, `failed` (nesne kimlikleri), `events_pending`, `observation?`, `events?` |
| `sim.run_until` | `until`: {`expr`} \| {`event`: {`code`, `source?`}} \| {`any`: […]} \| {`all`: […]}, `timeout_s`=10, `check_every_s`=0.01 | koşul gerçekleşene dek koşar `{met, reason: condition \| event \| timeout \| halted, time, took_s, values{}, event?}`: nesnelerin `x`, `y`, `z`, `vx`, `vy`, `vz`, `speed`, `w`, `temperature`'ı (kimlik ya da adla, `Kutu.z < 0.05 && t > 0.2`) ve `t` üzerine ifade dilinde bir ifade, kodlu bir olay (bir kaynaktan) ya da birkaçının herhangi biri ya da hepsi; her `check_every_s`'de denetlenir; süre dolması hata değil yanıttır; olaylar `events.poll`'da kalır. Deneyin `stop_when`'i aynısını alır ve her koşuyu orada bitirir |
| `sim.status` | – | zaman, tohum, rtf, rtf_average, wall_time, halted, failed, `faults` (koşunun sıfırlanana dek bütün arızaları: `{time, object, source, area, message}`), boards, `cable_physics`, `geometry` (dünya kipinde; bir adım sürerken başka bir bağlantıdan sorulursa `stepping: {done, of}` da) |
| `sim.profile` | `reset?` | koşuyu hangi çözücünün yavaşlattığı, dünya yüklendiğinden beri (ya da `reset: true` ile son `sim.profile`'dan beri): `simulated_s`, `wall_s`, `rtf`, en pahalısı önde `solvers` `[{name, seconds, ms_per_sim_s, share, allocated_bytes, allocated_mb_per_sim_s}]` (her birinin o sürede yönetilen yığında ayırdığı bayt: çöp toplayıcıya çıkardığı iş) (`firmware`, `circuit` ve dünyanın fiziği kendi sayaçlarının böldüğü gibi: `rigid_bodies`, `cables`, `liquids`, `heat`, `drives`, `air_and_gas`, `scripts`, `ranging_sensors`, `mechanics_other`; `flexible_bodies` esnek gövdelerin gerilmesi, akması ve bantları, parçalarının eklemleri `rigid_bodies`'tedir), `circuit_substeps`, `newton_iterations`, `physics_steps`, `memory` (sürecin şimdiki belleği: `managed_bytes`, `working_set_bytes`, `peak_working_set_bytes`, `collections` [0, 1, 2. kuşak]; `gpu` null: çözücüler CPU'da çalışır, GPU yalnız çizer) ve katı cisim çözücüsünün içinde en pahalısı önde `rigid_body_phases` `[{name, seconds, ms_per_sim_s, share}]` (`collision_bounds`: sınır kutuları ve sıralaması; `collision_contacts`: tarama ve dar evre; `constraint_setup`: eklemlerin, tellerin ve kuplajların satırları, adalar, eklem zincirleri; `solve`: çözücünün geçişleri; `integrate`; `relax`: gevşetme ve geri sekme; `joint_loads`; `other`), `rigid_body_substeps`, `bodies`, `joints`. Simülasyon saniyesi başına milisaniyelerin toplamı 1000'in altındayken koşu gerçek zamanda kalır |
| `sim.cancel` | – | bir adım çalışıyorsa `true` (adım şimdiki diliminden sonra durur ve `"cancelled": true` ile yanıtlanır), yoksa `false` |
| `sim.mode` | `mode?`: `fast` ya da `accurate` | `{mode, firmware_slice_s}`. Hızlı: kartların yazılımı on kat uzun dilimlerde çalışır (Uno'nun 50 µs yerine 0,5 ms'si, ESP32'nin 100 µs yerine 1 ms'si); yazılım çalışırken devre ve mekanik onda bir sıklıkla adımlanır; program yine her çevrimi çalışır ve her giriş değişimini kendi çevriminde, bir dilim sonra görür. Sonraki dilimden geçerlidir; `mode` verilmezse koşunun kipini söyler |
| `events.codes` | – | `[{code, description}]`: her olayın kalıcı kodu ve ne anlama geldiği |
| `sim.snapshot` | `name?` | `{id, time, calls}`: koşuyu şimdiki haliyle saklar (yüklendiği dünya —bir dosyanın yolu değil okunduğu andaki içeriği—, tohumu ve o zamandan beri koşuyu değiştiren her çağrı); geri yükleme sonrasından hiçbir şey taşımaz (yolda bir komut, sonradan verilen gecikme) |
| `sim.restore` | `id` | `{id, time, calls, took_s}`: koşuyu o anlık görüntüdeki haline bit bit getirir: dünya yeniden yüklenir, çağrılar yeniden yapılır (benzetim belirlenimcidir), durumun her parçası nasıl tutulursa tutulsun geri gelir (kartın belleği, devre, sıvılar, ESP32'nin yerel kodu). Oraya varmak ne kadar sürdüyse o kadar sürer, hız sınırı olmadan. Dışarıyla konuşan bir kart (internet, dışarıdaki bir Modbus istemcisi) aynı yanıtları yeniden duymaz |
| `sim.snapshots` / `sim.forget` | – / `id?` | saklanan anlık görüntüler (en çok 64; en eskisi gider) / birini ya da hepsini siler |
| `events.subscribe` | `codes?`, `kinds?` | `{subscribed}`: bundan sonra koşunun olayları adımlar sürerken (kim adım atarsa atsın) bu bağlantıya JSON-RPC bildirimi olarak itilir: her adım diliminden sonra `{"jsonrpc": "2.0", "method": "events", "params": {time, events: [...]}}`; `codes` ve `kinds` daraltır. `events.poll` kuyruğunda da kalırlar. Bunları beklemeyen bir istemci `id`'siz satırları atlayabilir |
| `events.unsubscribe` | – | bu bağlantı aboneyse `true` |
| `events.poll` | `max?` | `[{time, source, kind: info\|warning\|failure\|impact, code, message, message_tr, value, area?}]` (boşaltılır): `code` olayın kalıcı kodu (`vessel_burst`, `firmware_running`, `joint_broken`, `plc_stop`, `cylinder_extended`, `light_curtain_broken`, `arm_tracking_error` … `events.codes`'a bakın; metne değil koda bakın), `message` İngilizce metni, `message_tr` uygulamanın Türkçesi; bir arızanın `area` alanı nereden geldiğini söyler: `circuit` (bir parça yandı ya da bozuldu), `cable`, `machine` (STOP ya da FAULT'taki PLC, bir makinenin arızası), `mechanics` (bir eklem ya da parça koptu, ayrıldı), `vehicle`, `solver` (koşu durdu) |

`actions` öğeleri: `{actuator, mode, value, ...}` (`actuator.set` gibi), `{pin, board?, mode, duty?, frequency?, angle?}` (`pin.write` gibi), `{drive: {v, w, ...}}`, `{flight: {...}}` (`flight.set` gibi) ya da `actuator.set`, `actuator.release`, `pin.write`, `drive.differential`, `drive.stop`, `flight.arm`, `flight.set`, `flight.motors`, `serial.write`, `object.set_pose` yöntemlerinden biriyle `{method, params}`. Hepsi ilki uygulanmadan önce denenir: biri hatalıysa hiçbiri uygulanmaz.

`observe` adları: herhangi bir sensör adı, `pose:<nesne>`, `pin:<kart>.<pin>` (ya da `pin:<pin>`), `part:<ref>`, `status`, `flight`.

### Nesneler

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `object.list` | – | `[{id, name, kind, static}]` |
| `object.get_pose` | `id` (kimlik ya da ad) | `position`, `orientation` [x,y,z,w], `rpy` (rad), `linear_velocity`, `angular_velocity` (dünya çerçevesi) |
| `object.set_pose` | `id`, `position?`, `orientation?` ya da `rpy_deg?`, `keep_velocity?` | yeni poz; eklemli bütün düzenek katı olarak taşınır, hızlar sıfırlanır; `velocity?` [x, y, z] m/s ve `angular_velocity?` [x, y, z] rad/s onu tek bir katı cisim olarak harekete geçirir (atış, çarpma; sabit bir cisim değil) |

### Makineler ve PLC'ler

Bir render'ın dünyanın makineleri için kaydettiği büyüklükler (*Makineler* kanalları), dünya çalışırken okunur; PLC'ler bütün olarak görünür.

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `machine.list` | – | `[{id, name, part, quantities: [{key, label, unit}]}]`: pnömatik ve hidrolik silindirler, kompresörler, hidrolik üniteler, tutucular ve vantuzlar, konveyörler, ışık perdeleri |
| `machine.get` | `id` (kimlik ya da ad) | şimdiki `{anahtar: değer}`: örneğin hidrolik silindirin `x`'i (m, strok içinde), `over` (uç durdurucuyu aşan m), `v` (m/s), `pa`, `pb` (bar gösterge) |
| `plc.list` | – | `[{id, name, running, fault}]` |
| `plc.get` | `id` (kimlik ya da ad) | `running`, `fault` (çalışma arızası, derleme hataları ya da "no program"), `scans`, `scan_us`, `clock_ms`, `inputs` ve `outputs` (%IX0.0–0.7 ve %QX0.0–0.7, true ya da false), `variables` (programın her değişkeni büyük harfli adıyla: BOOL true ya da false, STRING metin, dizinin öğeleri tek tek), `step` (sıralı programın adımı) |
| `plc.set` | `id`, `name`, `value` | bir değişkeni operatör paneli gibi yazar: program değiştirene dek tutar; girişler (pini her taramada belirler) ve türünün almadığı değer reddedilir. `plc.get` döndürür |

Python'da: `sim.machines()`, `sim.machine("Silindir")`, `sim.plcs()`, `sim.plc("PLC")`, `sim.plc_set("PLC", "Hedef", 40)`; adımda `observe=["machine:Silindir"]`.

### Kablolar

Dünyanın kabloları, uygulamanın denetçisinin gösterdiği gibi (araçta kablo yoktur).

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `cable.list` | – | her kablo: `id`, `name`, `a` ve `b` (`nesne:pin`), `awg`, `length_m`; devrede `current_a` (A ucundan B ucuna), `drop_v`, `power_w` (ısıya dönen), `resistance_ohm` (bakır ve iki temas), `burnt` (ve `failure`); fiziksel olarak `plug_a`, `plug_b` (fiş pininde mi), `tension_a_n`, `tension_b_n` (halatın çekişi), `physics` (false: burada halat yok) |
| `cable.get` | `id` (kimlik ya da ad) | bunlardan biri |

Python'da: `sim.cables()`, `sim.cable("C1")`.

### Esnek gövdeler

Esnek bir gövde (kiriş, plaka, çubuk, ince boru, eğri gövde, esnek kanat), denetçinin çalışırken okuduğu gibi.

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `flex.list` | – | `[{id, name}]` |
| `flex.get` | `id` (kimlik ya da ad) | `tip_deflection_m`, `moment_nm` (en büyüğü, −eksen ucundan `where_m` uzakta), `bending_stress_pa`, `shear_stress_pa`, `equivalent_stress_pa` (von Mises), `yield_pa`, `safety` (akmanın gerilmeye oranı), `plastic` ve `residual_tip_m` (plastik mafsal ve bıraktığı kalıcı şekil), `ovalization` ve `buckled` (ince boru), `thermal_stress_pa`, `thermal_buckled`; `pieces_stress_pa` parça parça (plakanınki hücre hücre, `pieces` sırasıyla); `pieces`: her parçanın `position`, `orientation` ve `length_m`'si |
| `cloth.list` | | dünyanın kumaşları `[{id, name, nx, ny, particles, kinetic_j, creased}]` |
| `cloth.state` | `id`, `positions`=false, `max_points`=20000 | kumaşın durumu: `stretch` {max, mean, where} (bağın boyunun dinlenme boyuna oranı eksi 1), `shear` {max_deg} (hücre köşesinin dik açıdan sapması), `bend` {max_curvature_1_m, where}, `folds` [{from, to, angle_deg}] (üçgenleri 120°'den fazla ayrık bakan kenarlar, çizgiler hâlinde), `pinned`, `creased`, `kinetic_j`; `positions` ile parçacıkları `[x, y, z …]` (`max_points`'i aşınca her `stride`'ıncısı); `map`=true ile her hücrenin `strain_u`, `strain_v`, `shear_rad` değerleri ve kesitinden geçen genişlik başına kuvvetler `force_u_n_m`, `force_v_n_m`, `force_shear_n_m` (yaylarının ve köşegenlerinin kesitten geçen kuvveti); `energy` {`membrane_j`, `bending_j`}: tuttuğu esnek enerji (kumas-muhendislik) |
| `cloth.export` | `id`, `path` (.obj) | `path`, `vertices`, `triangles`, `bytes`: kumaşın şimdiki şekil değiştirmiş ağı, Wavefront OBJ olarak |
| `region.list` / `region.set` | `id` / `id`, `regions` | bir modelin üçgenleriyle seçilmiş bölgeleri `[{name, faces, flexible, material, thickness_m, damping}]`, fiziğin onu böldüğü rijit parçalar (`pieces`: `triangles`, `volume_m3`), yüzlerinden ölçülen her bant (`bands`: `thickness_m`, `length_m`, `width_m`, `axis`, `pivot_m`, `material`, `stiffness_nm_per_rad`, `yield_fold_deg`, `tear_fold_deg`) ve kullanamadığı bölgeler (`problems`) / modelin bölgelerini kurar (`faces` modelin üçgenleri; boş liste siler) ve dünyayı yeniden yükler |
| `hinge.list` / `hinge.get` | – / `id` | canlı menteşeli parçalar, bir modelin esnek bölgeleri de `[{id, name, bands}]` / bir parçanın bantları: fiziğin aldığı boyutları (`thickness_m`, `length_m`, `width_m`), `stiffness_nm_per_rad` (E·w·t³/(12·L)), aktığı ve yırtıldığı katlanmalar (`yield_fold_deg`, `tear_fold_deg`) ve her bandın şimdiki hali: `angle_deg`, `moment_nm`, `strain`, `peak_strain`, `yielded`, `set_angle_deg`, `cycles` (sayılan katlanmalar), `damage` (Miner), `life_folds`, `broken`, `broken_by` (`tore` ya da `fatigue`); her bandın kendi `thickness_m`, `length_m`, `width_m` ve `material` değeri de (bir modelin bantları her biri kendi yüzlerinden ölçülür; onlarda `at_m` boştur) |

Python'da: `sim.flexes()`, `sim.flex("Cetvel")`.

### Isı, sıvılar ve buhar

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `thermal.list` | – | her nesnenin `temperature_c`'si (en sıcak dış yüzeyi; sıvının kendi sıcaklığı; ısı alışverişi yoksa odanınki); `surface_max_c`, `surface_mean_c` (dış yüzeyinin en sıcağı ve alanla ağırlıklı ortalaması), `core_c` (ortasına en yakın hücre), `mean_c` (ısı sığasıyla ortalama), `min_c`, `max_c`, `lumped` (tek sıcaklık: hepsi eşit) |
| `contacts.list` | `object?`, `min_force_n`=0 | son fizik adımının her teması `[{a, a_name, b, b_name, point, normal, normal_force_n, friction_force_n, friction [x, y, z], slip_speed_m_s, penetration_m}]` (`b` null: zemin); bir gövdenin temaslarının sürtünmeleri vektör olarak toplanır. `impact` olayı `peak_force_n`, `duration_s` (temasın süresi, yuvarlak gövdede Hertz'inki), `relative_speed_m_s` ve `impulse_ns` taşır; `analysis.report`'un `contacts.impacts`'i de |
| `geometry.bounds` | `object` | bir nesnenin katılarını şimdi saran kutu `{min, max, size, centre}` (m, dünya ekseni) |
| `geometry.mass` | `object` | fiziğin tuttuğu gibi `{mass_kg, com, inertia_kg_m2 [[3×3]] (kütle merkezine göre, dünya eksenleri), volume_m3, material}` |
| `geometry.distance` | `a`, `b` | iki nesnenin katıları arasındaki boşluk ve en yakın noktaları `{distance_m, point_a, point_b, touching}` (GJK; değince 0 ve touching) |
| `geometry.raycast` | `from`, `direction`, `max_m`=10, `ignore?` | bir ışının karşılaştığı ilk katı ya da zemin `{hit, object, name, point, normal, distance_m}` |
| `geometry.overlap` | `a?`, `b?`, `min_depth_m`=0,0001 | şimdi iç içe geçen katılar `[{a, b, depth_m, point}]` |
| `world.graph` | `contacts`=true | `{nodes [{id, name, kind}], edges [{a, b, kind: joint \| cable \| contact, id?, detail?}]}`: neyin neye eklemle, kabloyla bağlı olduğu ve neyin neye değdiği |
| `field.at` | `x`, `y`, `z`, `earth`=true | bir noktadaki manyetik alan `{b_t [x, y, z], magnitude_t, magnitude_g}`: kabloların, bobinlerin ve mıknatısların, `earth` ile Dünya'nınki de |
| `field.lines` | `per_source`=8, `earth`=false, `max_points`=600 | her mıknatıstan ve bobinden geçen, akım taşıyan her kablonun çevresinde dolanan alan çizgileri `[{points [[x, y, z] …]}]` |
| `field.slice` | `corner`, `u`, `v` [x, y, z], `nu`=24, `nv`=24, `earth`=true | bir düzlem üzerinde B `{nu, nv, b_t [[x, y, z] …], magnitude_t []}`, `u` boyunca satır satır |
| `field.cable_force` | `cable` | bir kabloya şimdi etkiyen manyetik kuvvet `{cable, force_n [x, y, z], magnitude_n}` |
| `sound.at` | `id` ya da `x`, `y`, `z`, `tones`=8 | bir nesnedeki ya da noktadaki ses `{db, pa, tones [{hz, pa}]}`: düzeyi (dB SPL, serbest alan) ve en güçlü tonları (etkin Pa); mikrofon modülünün duyduğuyla aynı |
| `terrain.soil` | `x`, `y` | bir noktadaki toprak, çalışmanın bıraktığı gibi `{layer, loose, moisture, saturation, pressed_m, height_change_m, repose_deg, bearing_kpa, bekker {n, kc, kphi, cohesion_pa, friction_deg}, dug_m3, poured_m3, clumps}` |
| `terrain.wet` | `x`, `y`, `radius`=0.1, `moisture` | bir yarıçap içindeki gevşek toprağın nemini (θ, her toprağın gözenekliliğiyle sınırlı) çalışmanın geri kalanı için ayarlar |
| `sound.sources` | – | şimdi ses veren her kaynak `[{key, object, kind, position, db_1m, tones [{hz, pa_1m}]}]`: motorlar, step motorlar, fanlar, pervaneler, dişli çiftleri, buzzer'lar ve hâlâ çınlayan çarpmalar |
| `energy.balance` | `reset?` (defter baştan), `mute?` [bağ adları: denetimin kendisini sınamak için kayda alınmayan bağ] | `accounts` [{`account`: electrical, mechanical, thermal, chemical, vapour, room; `store_j`, `in_j`, `out_j`, `unaccounted_j`: Δdepo − (giren − çıkan)}], `flows` [{`from`, `to`, `joules`}], `sites` [{`site` (İngilizce), `site_tr`, `from`, `to`, `joules`}, büyükten küçüğe], `total_flow_j`, `unaccounted_share` (en büyük açığın bütün akışa oranı; daha az aktıysa 10 mJ'ye oranı). Çözücüler arası her bağ taşıdığı enerjiyi yazar; açık, yazılmayan ya da iki kez yazılan bir bağdır. Yalnız dünya |
| `liquid.list` | – | her sıvı: `temperature_c`, `boiling_c` (odanın basıncında), `boiled_kg`, `evaporated_kg`, `vapour_rate_kg_s` (şimdi çıkan), `condensed_kg` (geri damlayan) |
| `vapour.get` | `max`=200 (0 … 3000) | sıvıların üstündeki buhar: `parcels`, `vapour_kg`, `mist_kg`, `balance` (sıvıların bıraktığı her şeyin yeri: `left_kg` ile `in_air_kg`, `mist_kg`, odaya karışan `mixed_kg`, yoğuşan `condensed_kg` (bundan parçalarda şimdi `film_kg`, geri damlayan `dripped_kg`), henüz puf olmayan `pending_kg` ve hep 0 kalan `unaccounted_kg`; `dew_kg` ve `dried_kg` odanın kendi nemi) ve parselleriyle alan, en yoğunu önce: `position`, `radius_m`, `vapour_density` ve `mist_density` (odanınkinin üstünde kg/m³), `opacity` (0–1), `temperature_c`, `age_s`, `species`, `source` |

Python'da: `sim.temperatures()`, `sim.liquids()`, `sim.vapour()`.

### Ekransız resim

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `render.frame` | `eye?` [x, y, z] ve `target?` [x, y, z] ya da `object?` (bakılan), ya da `camera` (saklanan) ya da `view`: front, back, left, right, top ya da iso (`distance?` ile), `width`=320 ve `height`=240 (8 … 4096, resim başına 64 MB), `fov_deg`=60 ya da `sensor_mm`=[36, 24] ile `focal_mm`, `projection`: perspective ya da orthographic (`ortho_height_m`), `samples`=1, 4 ya da 16, `hide?` [nesneler], `output?`: `rgb`, `depth`, `segmentation`, `instance` ya da `points` (`depth: true`, `output: depth` gibi), `overlay?`: `temperature` ya da `stress`, `range_max?`, `shadows?`, `light?` [x, y, z] (ışığa doğru), `exposure`=1, `colour_seed?` (her nesne tohumdan çekilen bir renkte: veri setinin çeşitliliği) | dünyanın şimdiki hâlinin kamera okuması (aşağıdaki kamera sensörleri), `eye`, `target`, `time` ile; kaplamayla `scale`'i (`low`, `high`, `unit`: °C ya da akmanın payı). Göz de hedef de verilmezse bütün sahne kadraja alınır; yalnız nesne verilirse ona yakından bakılır. Başsız kamerayla aynı ışın izleme: düz renkler ve tek ışık, GPU gerekmez Kumaş parçacıklarıyla, sıvı parçacıklarının çevresindeki yüzeyle (bardağının içinden de), açık su dalgalarıyla, CAD parçası kendi ağıyla (fizik onu zarfıyla tutsa da cepleri, delikleri ve yuvarlatmalarıyla) uygulamadaki gibi çizilir; aynı dünya, tohum ve kamera aynı resmi verir.. Ortografik resim `projection` ve `metres_per_pixel` söyler; `samples` 4 ya da 16 piksel başına 2 × 2 ya da 4 × 4 ışın çizip ortalamasını alır (yalnız renkli); 64 MB'ı aşan resim `expected.max_bytes` ile `invalid_param`. `section` {point, normal} normalin tarafındakini keser (yanıt düzlemi söyler; derinlik yine kameradan); `ghost` [nesneler] onları arkalarındakinin üstünde saydam çizer (`ghost_alpha` 0 … 1, 0,35); `shadow: true` `twin.shadow`'un gerçek robotunu bulunduğu yerde saydam çizer (`shadow_alpha`=0.45; yanıtta `shadow` {pixels, alpha}); `background`: `transparent` resmi `rgba8` yapar, nesne olmayan yer (gök, zemin) saydam, `png` (base64, RGBA) ekler; `crop` [x, y, genişlik, yükseklik] o bölgeyi verir (`cx`, `cy` onunla kayar). `exploded` 0–1 parçaları montajlarının ortasından otomatik patlatmanın o payı kadar uzaklaştırılmış çizer, sahnenin bir kopyasında (koşunun gövdeleri yerinde kalır). Satırlar bütün çekirdeklerde çizilir; resim tek çekirdeğin çizdiğiyle bit bit aynı. Resmin dışına taşan kırpma `expected` {width, height} ile `invalid_param`; saydamlaştırma ve saydam arka plan renkli resmindir Yapay zekâ için kanallar (`output`): `normal` (dünya çerçevesinde float32 x y z, ayrıca (n + 1)/2 olarak `png`), `material` (aynı ad için hep aynı mono16 kimlik, `materials[{id, name}]`), `motion` (float32 du/dt, dv/dt: görülen noktanın resimdeki hızı, piksel/s), `flow` (hareket × `dt`=1/30: kare başına piksel), `visibility` (`visibility[{object, name, visible_px, unoccluded_px, fraction}]`: her nesnenin görünen pikselleri bölü tek başınayken kapladığı pikseller), `wireframe` (rgb8: nesnenin ya da yüzey yönünün `crease_deg`=30'dan çok değiştiği yerler), `field:temperature` ve `field:speed` (float32: görülen nesnenin yüzey sıcaklığı °C ya da hızı m/s, nesne yoksa NaN). |
| `dataset.generate` | `path` (bir klasör), `frames`=10, `width`=320, `height`=240, `eye?`, `target?` \| `view?`, `randomize?` {`camera_m`=0.05, `light`=true, `colours`=true, `noise`=0.02}, `outputs?` [`rgb`, `depth`, `instance`] (rgb ve instance), `format`: `coco` \| `yolo` \| `numpy` = coco, `seed`=1, `min_area_px`=20 | eğitim için dünyanın etiketli resimleri: kamera her karede biraz oynar, ışık başka yönden gelir, nesneler başka renklerde, renge gürültü eklenir; dünya değişmez. Kutular her örneğin piksellerinin sınırları (sınıf: nesnenin adı). `coco`: `images/*.png`, `*_instance.npy`, `*_depth.npy`, `annotations.json`; `yolo`: `images/`, `labels/*.txt` (sınıf cx cy w h, normalize), `classes.txt`; `numpy`: `rgb.npy` (N, H, W, 3), `depth.npy` (float32), `instance.npy` (uint16), `boxes.json`. `{path, frames, format, boxes, categories[], images[], files[]}` döner |
| `render.pick` | `x`, `y` (piksel), `width`=320, `height`=240, `eye`, `target`, `fov_deg`=60; son analizin oynatması için `time` (ya da `event`, `peak`) ve `overlay?` | bir resmin pikselinin gördüğü, `render.frame` ile aynı iğne deliğinden: `{hit, object, name, class, point, normal, distance, ray}` (zemin için `floor`), katman varsa oradaki `value` ve `unit` |
| `render.record` | `fps`=10, `width`=320, `height`=240, `eye?` ve `target?` ya da `object?`, `fov_deg`=60, `max_frames`=600 | canlı koşuyu filme almaya başlar: simülasyon zamanının her 1/`fps`'inde bir resim, adımlar koşarken (uzun bir adımın kareleri içinden gelir), her birinde zaman yazılı. `{recording, fps, width, height}` |
| `render.record_stop` | `path?` (.gif) | `render.record`'dan beri alınan resimler GIF olarak: `{frames, seconds, bytes, full, path}`, yol verilmezse GIF'in kendisi `data` (base64). Hata `not_recording` |
| `doc.render` | `kind`: schematic, pcb, model, scope ya da material_curve; `format` (şema svg, pcb svg ya da pdf, model png, scope ve material_curve svg ya da png); scope `channels?` [adlar] (son analizin; verilmezse ilk dördü), material_curve `material` (fiziğin aldığı mühendislik gerilme–şekil değiştirme eğrisi: ölçülmüş noktaları varsa onlar, yoksa akmaya kadar elastik, kopma uzamasında çekme dayanımına doğru; yanıtta `e_gpa`, `yield_mpa`, `ultimate_mpa`, `elongation`, `measured`), bu grafikler için `width`=960 ve `height`=400; `path?`; şema `page?` (sıra, ad ya da uid), `net?` (vurgulanır), `part?` (işaretlenir); pcb `layers?` [KiCad adları] ya da `side`=top ya da bottom; model `object`, `view`=iso, `width`=640, `height`=480 | devre taslağının şeması, kartının katmanları ya da dünyadaki bir nesne resim olarak: `{kind, format, bytes, digest (SHA-256), path ya da data (base64)}`, şemanın `pages`, kartın `layers` ve `available`; olası adla `unknown_layer`, `unknown_part`, `unknown_page`; `pcb.layout`'tan önce `no_board` |
| `camera.add` | `name`; `eye` ve `target`, ya da `view` (`distance` ile), ya da `offset` ile `follow` (bir nesne); `fov_deg?`, `projection?`, `ortho_height_m?` | dünyayla saklanan bir kamera, uygulamanın kayıtlı görünümleriyle aynı listede (hedef, uzaklık, yaw, pitch); izleyen kamera nesnesine göre konumunu korur. `render.frame {camera}` ondan bakar |
| `camera.list` | | saklanan kameralar `[{name, eye, target, distance, yaw_deg, pitch_deg, follow?, offset?, fov_deg?, projection?, ortho_height_m?}]`, izleyen kamera nesnesinin şimdiki yerinde |
| `camera.remove` | `name` | `{removed}`; `unknown_camera` olası adla |

Python'da: `save_png(sim.render(overlay="stress"), "gerilme.png")`. MCP'de `render_view` aracı resmi döndürür.

### Bir koşuyu kaydetmek (render'ın analizi)

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `analysis.run` | `seconds`=2, `accuracy`: `fast`, `standard` (varsayılan), `fine` ya da `reference`, `rate`=200 örnek/s, `stress?` ve `thermal?` (her gövde için true ya da nesne listesi), `firmware?`; analiz penceresinin ayarları: `fem?` {`method`: `auto`, `tet` ya da `beam`, `element_mm`, `cells`, `instants`, `mesh_check`, `modal`}, `heat?` {`cell_mm`, `convection_h`, `extend_s`, `frames`}, `cfd?`: true ya da {`object` (verilmezse hareket eden ilk gövde), `speed_m_s`, `axis` (`+X` … `-Z`), `three_d`, `tunnel`, `direction_deg`, `elevation_deg`, `resolution`, `passes`, `smagorinsky`, `follow`}, `record?` {`bodies`, `joints`, `circuit`, `nodes`}, `uncertainty_runs?`, `time_step_check?`, `order_check?`; bunlardan birinden bir harf kaymış anahtar onunla birlikte reddedilir | yüklü dünyayı uygulamanın render'ı gibi baştan, bir kopyasında koşar (canlı koşu yerinde kalır) ve sonucu tutar: `simulated_s`, `took_s`, `samples`, `channels`, `groups`, `stress`, `thermal`, `events`. `sim.status` ne kadar ilerlediğini söyler, `sim.cancel` durdurur `record` tekrar oynatmanın geçmişlerini de alır: `liquid_hz`=60 (sıvılar, buharları ve basınçlarıyla), `heat_hz`=60 (parçaların sıcaklık alanları), `cable_hz`=60 ve `memory_mb`=1024; aşılınca bu geçmişlerin her ikinci karesi atılır, hızları yarıya iner (`record_thinned` olayı). `record` `dense_window_s`=0,05 ve `dense_factor`=10: bir çarpma ya da kırılmadan sonra o kadar süre ana kaydın yanındaki ikinci bir kayda her alt adımda yazılır (0: yok); `cores?` (0 = hepsi) gerilme anları için, sonuç her sayıda aynı; `checkpoint?` {`path`, `every_s`} o ana kadarki kaydı gittikçe oraya yazar, `analysis.resume` için |
| `analysis.resume` | `path` | yarıda kesilmiş bir render'ı yüklü dünyada ara kaydından sürdürür: oraya kadar kayıtsız yeniden koşar, sonra kayda devam eder; kesilmemiş olanla bit bit aynı kayıt, `analysis.run` ile aynı yanıt. Başka bir dünyanın ya da başka ayarların ara kaydı `bad_param` |
| `analysis.channels` | `prefix?`, `group?`, `max`=2000 | `[{name, label, unit, group, count}]` |
| `analysis.channel` | `name` ya da `names` (en çok 32), `from?`, `to?` (s), `max`=2000 nokta | `{time, every, channels: [{name, label, unit, values, min, max, mean, last}]}`, `max` noktaya eşit seyreltilir, son örnek hep kalır |
| `analysis.stress` | – | çözülen parçalar: `object`, `name`, `material`, `yield_pa`, `frames` [{time, max_von_mises_pa}] |
| `analysis.summary` | `language?`: `en` (varsayılan) ya da `tr`, `max_notes`=8 | son analizin kurallarla yazılmış özeti, ilk okunacak yer: `headline`, `failures`, `warnings`, `findings` [{`severity` (failure, warning, note), `time`, `source`, `code`, `text`, `count`, `cause` (hemen öncesinde olan: aynı kaynağın bir saniye içindeki son arızası, uyarısı ya da çarpması, yoksa bir çarpma), `value`, `unit`}] — koşunun durması, her parçanın arızası, kodlarına göre uyarılar, gerilmesi çözülen bir parçanın akma sınırını geçmesi (`stress_yield`) ya da 1,5'tan küçük emniyet katsayısıyla dayanması (`stress_margin`), koşu içinde ya da 10 000 tekrardan önce yorulma, rezonans, %20'nin altına inen pil; sonra notlar: en uzağa ve en hızlı giden gövde, en çok yüklenen eklem, en sert çarpma, en sıcak parça, en az payla dayanan parça, piller; `text` (hepsi satır satır). HTML raporu onunla açılır, JSON dışa aktarımı onu taşır (`summary`) |
| `analysis.compare` | `path` (gerçek bir kayıt: başlıklı CSV; rosbag2 `.mcap` (parçaları sıkıştırmasız, zstd ya da lz4) ya da `.db3`, iletileri `konu.alan` sütunları olarak: `/joint_states.position[dirsek]`, `/odom.pose.x`, `/odom.pose.yaw`, `/imu.linear_acceleration.z`, `/cmd_vel.linear.x`, `/x.data`; JointState, Odometry, PoseStamped, Pose, Twist(Stamped), Imu, Float64/32, Int32/64, Bool'dan, zaman her iletinin başlığından, 0'dan başlayarak; kartın seri `.log`'u: seri monitörün `12:01:02.345 -> a=1 b=2`'si, `a:1,b:2` ya da `anahtar=değer`, zamanı `t_s`, `t`/`ms`/`millis` ya da damgadan), `format?`: `csv` \| `mcap` \| `db3` \| `serial` (uzantıdan), `topics?[]`, `time_column`="time", `channels` {sütun: kanal}, `tolerance?` {sütun: RMS}, `offset_s?` (kaydın zamanlarına eklenir), `max_lag_s`=0.5, `out?` | gerçek robot son analizin yanında, her sütun kendi kanalıyla kaydın kendi zamanlarında: `{passed, channels: [{column, channel, unit, samples, bias (simülasyon − gerçek), rms, max_error, max_error_time, nrms (RMS / aralık), correlation, lag_s (pozitif: simülasyon geç), tolerance, passed}], files}`; `out` her sütunun `comparison-<sütun>.csv`'sini, `report.md`, `report.html` (her kanalın gerçek ve simüle değerleri üst üste, altında farkları; çevrimdışı açılır) ve `junit.xml` yazar |
| `analysis.overlay` | `channel`, `measured?` {`path` (`analysis.compare`'in okuduğu CSV, torba, seri günlük), `column`, `time`="time", `offset_s`=0}, `formula?` (`t`'ye bağlı; `+ - * / ^`, `sin cos exp sqrt log abs …`, `pi`, `g0`), `vars?` {ad: değer}, `runs?` (2–50), `path?` (.svg \| .png) | son analizin kanalı karşılaştırıldığı şeylerle tek grafikte: ölçüm noktalar, formül çizgi, başka tohumlarla koşuların yayıldığı bant (ortalama ± 1,96 σ). `{channel, unit, samples, vs_measured{samples, rms, bias (simülasyon − ölçüm), max_abs, at}, vs_formula{…}, band{runs, method, mean_width, measured_inside}, figure}`. Hatalar: `unknown_channel`, `invalid_formula` (okumanın durduğu yer), `invalid_param` |
| `analysis.calibrate` | `recording` {`path` (CSV, torba, seri günlük), `format?`, `topics?[]`, `time`="time", `offset_s`=0}, `channels` {sütun: kanal}, `params` [{`target` (`nesne.ayar` \| `environment.ayar`, deney faktörleri gibi), `min`, `max`, `start?`}], `budget`=40, `seconds?`, `out?` (.md) | son analizin dünyasını gerçek kayda en yakın getiren parametreler: her değerlendirmede dünya onlarla yeniden koşar; her kanalın aralığına bölünmüş hatası üstünde sınırlı Levenberg–Marquardt. `{params[{target, value, sigma (bir standart hata, Jacobian'dan), min, max, start}], cost, rms[{column, rms}], runs, converged, history[]}`; `out` bir tablo yazar. Hatalar: `invalid_param` (dünyada olmayan hedef), `unknown_channel`, `unsupported` (dünya analizi yok) |
| `material.calibrate` | `test`: `tensile` \| `heating` \| `damping`, `data` {`path`, `x`, `y`} (birim şekil değiştirme ve gerilme; zaman ve sıcaklık; zaman ve yer değiştirme), `stress_unit`=MPa \| Pa, `mass_kg?`, `area_m2?`, `specific_heat?` | bir malzemenin ya da modelin sayıları laboratuvar eğrisinden, simülasyonun kullandığı yasaya oturtularak: çekme → yapısal çözücünün iki doğrulu yasasında `E_pa`, `yield_pa`, `ultimate_pa` (uzama: son birim şekil değiştirme); ısınma → `ambient_c`, `start_c`, `tau_s` (kütle, alan ve özgül ısıyla `h_w_m2k`); sönüm → `amplitude`, `zeta`, `omega_rad_s`, `phase_rad`, `offset`, `frequency_hz`. `{test, params{}, sigma{}, rms, samples, converged, model}` |
| `analysis.report` | `kinds?`: `motion`, `joints`, `contacts`, `fatigue`, `spectrum`, `energy`, `power`'tan herhangileri (verilmezse hepsi) | render'ın raporları, her biri bir anahtarda: `motion` [{body, name, path_m, max_speed_m_s, max_acceleration_m_s2, rise_m, displacement_m}], `joints` [{joint, name, kind (linear | rotary), min_mm, max_mm (kızağın yolu), speed_unit, drive_unit, peak_drive_n (kızak), min_angle_deg, max_angle_deg, max_speed, peak_force_n, peak_torque_nm, peak_drive_nm, peak_power_w, work_j}], `contacts` {bodies: [{name, peak_force_n, peak_time_s, impulse_ns}], impacts: [{time, source, code, message}]}, `fatigue` [{part, material, damage, repetitions, life_s, peak_amplitude_pa, cycles}] (gerilmesi çözülen parçalar), `spectrum` [{body, channel, frequency_hz, amplitude_m_s2, near_mode_hz, near_mode_part}], `energy` {kinetic_end_j, potential_change_j, mechanical_change_j, battery_out_j, joint_work_j, device_heat_j}, `power` [{device, name, mean_w, peak_w, energy_j, battery, soc_start, soc_end, runtime_s}] (pil tükenmiyorsa `runtime_s` null) |
| `analysis.export` | `path` (.html ya da .json), `format?` (uzantıdan), `language?`: `en` (varsayılan) ya da `tr`, `video?`: true ya da `{from, to, fps, speed, width, height, object, overlay}`, `experiment?`=true | son analizi yazar: bir HTML sayfası (enerji, hız, yükseklik, gerilme ve güç grafikleri içinde çizili, düşen kâğıdın kaldırması, sürüklemesi, hava yastığı ve eğimi, esnek gövdenin eğilmesi, raporlar tablo, olaylar; dosyanın dışına bir şey bağlanmaz; esnek gövde raporlarda ortasıyla tek gövdedir) ya da bir CI işinin denetleyeceği JSON (koşunun sayıları, `analysis.summary`'nin verdiği `summary`, `analysis.report`'un verdiği `reports`, `events`). `video` oynatmayı sayfaya hareketli resim olarak koyar (`analysis.video`'nun yaptığı gibi; .json'un yanına .gif olarak); oturumun son `experiment.run`'ı kararı, ölçütleri ve her koşusuyla en başta yer alır (`experiment: false` koymaz); `{path, format, bytes, video, experiment}` |
| `report.build` | `path` (.html \| .md \| .pdf \| .json), `purpose?`, `plots?` [kanal], `sections?` [`purpose`, `project`, `boundary`, `models`, `picture`, `measurements`, `plots`, `faults`, `reliability`, `theory`] = hepsi | son analizin mühendislik raporu: amaç, parçalar (tür, malzeme, kütle, sabit), sınır koşulları (yerçekimi, ortam, sürtünme, sabit parçalar, eklemler, kablolar), modeller ve çözücü ayarları, sonun resmi, her kanalın en küçüğü, en büyüğü ve sonu, grafikler, arızalar ve uyarılar, güvenilirlik raporu, deney ölçütlerinin teori değerleriyle karşılaştırması. HTML (resimler içinde), Markdown (resimler yanında, `<ad>_files/`), PDF, JSON. `{path, format, sections[], bytes, files[]}` |
| `analysis.data` | `path` (.csv \| .json \| .parquet \| .arrow \| .h5 \| .vtu \| .xdmf \| .stl \| .glb \| .step), `level`: `summary` \| `stats` \| `reduced` \| `region` \| `raw` = raw, `channels?[]` (adlar ya da başları), `from?`, `to?` (s), `points`=2000, `time?` (.vtu .stl .glb: an), `object?` (.vtu) | son analizin sonuçları veri dosyası olarak: her kanalın en küçüğü, en büyüğü ve sonu (`summary`), ortalaması, sapması, en küçüğü, en büyüğü, RMS'i, %5 / 50 / 95'i ve sonu (`stats`), `points` noktaya seyreltilmiş seri, bir pencere (`region`) ya da hepsi (`raw`); CSV (üst veri `#` satırlarında), JSON ya da Parquet (double sütunlar, üst veri anahtar–değer çiftleri); `.vtu` çözülmüş parçanın gerilme alanı (düğümlerde von Mises, yer değiştirme, birim şekil değiştirme, asal gerilme) ya da sıcaklık alanı; `.stl` ve `.glb` dünyanın o andaki katıları. Her dosyada `run_id`, çerçeve ve birimler, örnekleme. `{path, format, level, rows, columns, bytes, metadata{}}` |
| `analysis.provenance` | `run_id?` (yoksa oturumun son koşusu) | koşunun künyesi: `run_id` (UUID v7, zamana göre sıralı), `kind` (`analysis` \| `experiment`), `made_at`, `version`, `commit`, `platform`, `runtime`, `processors`, `world{title, sha256}` (önizleme resmi olmadan kayıtlı dünya), `inputs[]` (her tasarım ve özel parça SHA-256'sıyla: kodlarıyla devreler, üretilmiş geometri), `seed`, `settings` (çağrının parametreleri ya da deneyin tanımı), `took_s`, `results_sha256` (analizde her kanalın örnekleri bit bit; deneyde her koşunun tohumu, düzeyleri ve değerleri). `analysis.run` ve `experiment.run` bunu `provenance` olarak döner; `experiment.json`, `report.md`, `junit.xml` ve analiz dışa aktarımına girer. Hatalar: `no_run`, `unknown_run` |
| `analysis.frame` | `time`, ya da `event` {`code?`, `source?`, `index`=0 (−1 sonuncusu), `offset_s`}, ya da `peak` {`channel`, `of`: max ya da min, `offset_s`}; `eye?`, `target?` ya da `object?`, `width`=320, `height`=240, `fov_deg`=60, `render.frame`'deki gibi `output?`, `overlay?`: `stress`, `fatigue`, `temperature` ya da `speed`, `overlays?` [{`kind`, `alpha`=1}], `scale?` {`min`, `max`, `palette`: heat, viridis, inferno, coolwarm ya da grey, `log`}, `deform_scale?`, `shadows`=true | o saniyedeki oynatmanın resmi (her gövde kayıttaki yerinde, gölgesi altındakinin üstünde), `render.frame`'in verdiği gibi, `time` ile; bir kaplama her gövdeyi akmasına göre gerilmesiyle, yorulma hasarıyla (log₁₀), sıcaklığıyla ya da hızıyla boyar, `scale` ve her gövdenin değerini (`values`) ekler Tekrar oynatma kaydın tuttuğunu çizer: kumaşların parçacıkları, esnek gövdelerin parçaları, sıvılar ve o anki dalgalar.. An kaydın bir olayı ya da bir kanalın tepesi olabilir (`moment` hangisi olduğunu söyler, `unknown_event` kayıttaki kodları sayar, kaydın dışı `out_of_range`); iki örnek arasında gövdeler aralarına konur ve kare `interpolated` der (`sample_time` öncesindeki örnek). Katmanların ölçeği `scale` verilmezse kaydın bütününün aralığıdır, bir renk her karede aynı değerdir; birden çok `overlays` `alpha`larıyla karışır (yanıtta `overlays`); `deform_scale` her çözülmüş parçayı yer değiştirmesinin o kadar katıyla bükülmüş yüzeyiyle çizer. Katmanlar ayrıca `safety_factor` (düşüğü kırmızı), `displacement`, `velocity`, resmin üstüne çizgi olarak `contact_forces` (oklar, `arrow_scale` m/N) ve `streamlines`; `stress`, `safety_factor` ya da `displacement` altında çözülmüş parça kendi yüzeyinde düğüm düğüm renklenir. Her katman `legend` içinde döner [{kind, unit, min, max, palette, log, reversed, per_node ya da lines}]; `notes` gerilmesi çözülmemiş parçaları ve parça başına tutulmayan türleri (`strain`, `heat_flux`, `pressure`) söyler; bilinmeyen tür olası adla `unknown_overlay`, `render.frame` yalnız analizde olan türlere `unsupported` der `temperature` katmanında sıcaklık alanı olan parça hücrelerinden nokta nokta boyanır. Başka katmanlar: `strain` (çözülmüş parçaların düğümlerinde eşdeğer birim şekil değiştirme, m/m), `principal_stress` (en büyük asal gerilme, Pa), `mode_shape` (`mode`=1 ve `deform_scale` ile: parça o titreşim biçiminde bükülür; `fem` `modal` ister), `heat_flux` (sıcaklık alanının hücrelerinden k·|∇T|, nokta nokta, W/m²), `pressure` (sıvının ıslak yüzeye basıncı, en yakın parçadan, Pa). Çizgi katmanları gövdelerin arkasında gizlenir (`occlude`=true). |
| `analysis.video` | `path` (.gif), `from?`, `to?` (s) ya da `around` {`analysis.frame`'deki gibi `event` ya da `peak`, `before_s`=0,5, `after_s`=0,5}, `fps`=20, `speed`=1 (0,5: ağır çekim), `width`=480, `height`=360, `fov_deg`=50, `eye?`, `target?` ya da `object?`, `overlay?`, `overlays?`, `scale?`, `deform_scale?`, `shadows`=true | oynatma hareketli GIF olarak, her kare `analysis.frame`'in çizdiği gibi, köşesinde zamanıyla. `object`, `eye` ya da `target` yoksa tek bir görünüş hareket eden her şeyi tutar; hareket yatayda olduğundan çok aşağı yukarıysa (bir düşüş) yandan bakar; `{path, bytes, frames, width, height, fps, from, to, eye, target}`; iki örnek arasındaki kareler zamanlarının yanında * ile işaretlenir |
| `analysis.thermal` | `object?`, `time?` | `object` yoksa: ısınan parçalar ızgaralarıyla (`nx`, `ny`, `nz`, `dx`…), ısı kaynakları, tepe ve geçmiş (en yüksek, ortalama, güç); varsa: o parçanın `time`'daki karesinin sıcaklık ızgarası (`values_c`, `values[(k·ny + j)·nx + i]`), en düşük ve en yüksek |
| `analysis.heat_field` | `object?`, `time?` | bir parçanın içindeki sıcaklık (malzemesi ve biçimi isteyen parça katısının üstünde bir hücre ızgarası taşır): `object` yoksa alanı olan parçalar (`cells`, `hottest_c`, `coldest_c`); varsa her hücrenin nesne çerçevesindeki merkezi (`centres`, her biri x, y, z, m) ve `time`'daki sıcaklığı (`values_c`) |
| `analysis.lidar` | `object?`, `time?` | LiDAR'ların kayıttaki taramaları (saniyede en çok 20): `object` yoksa `[{object, name, scans}]`; varsa `time`'a en yakın tarama: `origin` ve `points` (her biri x, y, z, dünya, m). Öbür sensörlerin okumaları kanaldır: `prefix` `sense/` ile `analysis.channels` (çizgi sensörlerinin yansıması, çıkışı ve lekesi, IMU ivmesi ve dönüş hızı, pusula yönü, GPS konumu, enkoder sayımı ve devri, kameranın pozlaması ve kare hızı) |
| `analysis.stress_field` | `object`, `time` | çözülen bir parça en yakın karede: düğüm başına `nodes` (her biri x, y, z, m), `surface` (üçgenler), `von_mises_pa`, `displacement_m` ve `fatigue_damage` |
| `analysis.modal` | – | doğal frekansları çözülen parçalar `[{object, name, frequencies_hz}]` |
| `analysis.flow` | `time?` | `time` yoksa: hava akışının kareleri (`cd`, `cl`, `drag_n`, `strouhal`, ızgara, `converged`); varsa: en yakın karenin kesiti (`ux`, `uy`, `pressure_pa`, `vorticity`, `solid`) ve akım çizgileri |
| `analysis.events` | `from?`, `to?`, `kind?`, `code?`, `max`=1000 | analizin olayları `[{time, source, kind, code, message, message_tr, value}]` (`message` İngilizce, `value` bir çarpmanın kuvveti N, bir parçanın sıcaklığı …) |
| `analysis.query` | `channel` ya da `channels[]`, `op`, `from?`, `to?`; `p` (yüzdelik), `level` ve `direction`=both (crossings, time_above), `band`=0,02 (settling), `with` (correlation, phase), `hz` (phase), `max_peaks`=5 (fft) | son analizin bir kanalına sorulan soru: `min`, `max` (`at` ile, zamanı), `mean` ve `rms` (zaman ağırlıklı), `integral` (yamuk, birim × s), `derivative` (merkezi fark, birim/s cinsinden seri), `percentile`, `crossings` (`times`), `time_above` (s), `settling` (son değerinin ±band × basamak içinde kalması için s), `overshoot` (basamağın %'si), `fft` (`peaks` [{hz, amplitude}], Hann penceresi), `correlation` (Pearson), `phase` (derece, `with` öndeyse +) → `{channel, op, value, unit, samples, rate_hz, …}`; `unknown_channel` olası adla |
| `analysis.field` | `kind`: temperature, stress, displacement, velocity ya da pressure; `object` (temperature, stress, displacement); `time?` (son kare); `at`: `[x, y, z]`, bir doğru `{from, to, n=20}` ya da bir düzlemde kare `{origin, normal, size, n=10}` | bir alanın noktalardaki değerleri: ısıtılan parçanın içinde (°C, parçanın ekseni), çözülen parçada (von Mises Pa, yer değiştirme m ve `vectors`, dörtyüzlülerinden ara değerle; parçanın ekseni), 3B hava akışında (m/s ve `vectors`, Pa; dünya ekseni) → `{kind, unit, time, frame, points, values, vectors?, value?}`; dışarıdaki nokta `null` |
| `analysis.findings` | `severity?` (critical, warning ya da info: o ve daha ağırı), `kinds?[]` | koşunun önemli olayları kendiliğinden `[{code, time, until?, objects, severity, value, unit, limit, count, message}]`: `overcurrent` ve `overheat` (parçaların kendi sınırları), `stall` (akım çeken ama mili duran motor, ≥ 0,2 s), `yield` (akma gerilmesini geçen çözülmüş parça ya da akan esnek parça), `break`, `oscillation` (genliği yarı yarıya büyüyen eklem ya da gövde salınımı), `cable_break`, `nonconvergence` |
| `analysis.reliability` | `determinism`=false, `determinism_s`=0,2 | son analizin sayılarına ne kadar güvenilebileceği: `{verdict: ok, caution ya da unreliable, reasons, skipped, checks}`; her denetim `{status, value, unit, threshold {ok_below, caution_below}, note, enable?}`: `time_step` (koşu yarım adımlı koşuya karşı, bir kanalın aralığının %'si: < 2 ok, < 10 caution), `order` (mekanik önce çözülmüş koşuya karşı, aynı eşikler), `energy` (defterin açıklayamadığı pay, akan enerjinin: < %1, < %5), `contacts` (en derin temas ve en geniş eklem açıklığı, mm; aşılan model sınırı unreliable), `circuit` (yakınsamayan adımlar, duran çözücü), `fem` (daha ince ağda tepe gerilme: < %5, < %15), `cfd` (oturmayan kareler, ağın belirsizliği), `determinism` (aynı tohumdan iki kısa koşu, kayıtlarının SHA-256'sı aynı). Koşmamış denetim `skipped` ve onu açan `enable` ile gelir |

Python'da: `sim.analysis(seconds=1)`, `sim.channels("body/")`, `sim.channel(["body/O1/pz"])`, `sim.report("motion", "energy")`, `sim.export("run.html", video=True)`, `sim.video("run.gif", speed=0.5)`, `sim.frame(0.5, overlay="stress")`, `sim.thermal()`, `sim.stress_field("O3", 0.5)`, `sim.flow(0.5)`.
MCP'de `run_analysis`, `list_channels`, `plot_channels` (grafik resim olarak; çizgilerin adları ve sayıları metinde) ve
`analysis_report`, `render_replay` (bir saniyedeki oynatma resim olarak, bir alanla boyanmış), `replay_video` ve
`export_report`.

### Deneyler

| Yöntem | Parametreler | Sonuç |
|---|---|---|
| `experiment.run` | `spec` ([rehberdeki](../kullanim/13-deneyler.md) gibi bir deney: `name`, `duration`, `sample_interval`, `repeats`, `seed`, `tolerances`, `firmware`, `factors`, `metrics`, `batch` (her çekirdek, boşta bırakılan yok); snake_case ya da camelCase, etkenin değerleri sayı ya da metin) ya da `file` (kaydedilmiş bir deney), `out?` (klasör) | yüklü dünyayı ya da deneyin `world_file`'ını etkenlerin her birleşiminde, tohumlu tekrarlarıyla, her koşuyu dünyanın başından çalıştırır; her ölçüt indirgenir ve kabul ölçütüyle değerlendirilir; `{name, world, made_with, took_s, throughput {batch, cores, wall_s, runs_s, runs_per_s, speedup (koşuların kendi süresinin duvar süresine oranı), mean_run_s}, runs_total, runs_failed, runs_accepted, passed, combinations: [{levels, runs, accepted, metrics: [{name, source, reduce, accept, n, mean, sd, ci95_low, ci95_high, min, max, theory, difference, passed}]}], runs: [{combination, seed, levels, values, accepted, missed, error}], files}` (`difference`: ortalamanın ölçütün `theory`'sinden uzaklığı, onun payı olarak). `out` ayrıca `runs.csv`, `summary.csv`, `report.md`, `experiment.json` ve `junit.xml` (CI için her koşu bir test durumu) yazar. Çalışamayacak bir tanım her sorunuyla birlikte geri çevrilir; `sim.status` kaç koşunun bittiğini söyler, `sim.cancel` durdurur |
| `experiment.optimize` | `spec`: `name`, `duration`, `sample_interval`, `repeats`=1 (denemenin ortalaması alınan tohumlu koşuları), `seed`, `firmware`, `metrics` (deneyinkiler gibi; `accept` ölçütleri tasarımın kısıtlarıdır), `variables` [{`target` (etken gibi), `min`, `max`, `integer?`, `start?`}], `objective` {`metric`, `goal`: `min`, `max` ya da `target` ile bir sayı olan `target`} ya da `objectives` (arama ilkini izler; birden çoksa denenen tasarımların Pareto cephesi de verilir), `budget`=40 (en çok deneme), `method`: `cmaes` (varsayılan), `bayes` (yavaş bir koşu: Gauss süreci ve beklenen iyileşme, az deneme) ya da `random`, `population?`; ya da `file`; `out?` (bir klasör) | en iyi tasarım değerleri: her deneme yüklü dünyayı (ya da `world_file`'ı) bir deneyin çalıştırdığı gibi çalıştırır, arama CMA-ES'tir (yönü ve adımı sıraladığı denemelerden öğrenir: türev gerekmez, gürültü ve birbirine bağlı değişkenler sorun olmaz), bir ölçütün dışında kalan tasarım içindekilerin hepsinden sonra sıralanır, yakın olan önce; `{name, world, made_with, method, took_s, trials_total, generations, converged, stop, best: {trial, generation, levels, values, objective, feasible, violation, missed}, history (kuşaklara göre en iyi hedef), pareto, trials, files}`. `out` `trials.csv`, `optimize.json`, `report.md` ve iki hedefte `pareto.svg` yazar; `sim.status` izler, `sim.cancel` durdurur `method`: `nsga2` kuşaklar boyunca bir Pareto sınırı üretir (birkaç amaç, kısıtlar ölçütlerin kabulüyle). Bir değişken aralık yerine `choices` [değerler] olabilir (kütüphane parçası, malzeme). `robust` {`runs`=8, `tolerances` {hedef: ±}, `reduce`: `worst` \| `mean_k_sigma`, `k`=2} her denemeyi toleranslarına karşı değerlendirir. `fidelity` {`duration`, `keep`=0.5} NSGA-II'nin çocuklarını önce kısa koşularla eler (denemelerde `fidelity`: `low`, hiçbir zaman sonuç değil). Sonuca `sensitivity[{variable, objective, spearman}]` ve her denemenin `objectives[]`'i eklenir. |
| `task.open` | `path` (bir görev dosyası, [robotwin.task](../../python/robotwin/task.py)'in yazdığı biçimde) ya da `task` (JSON'u); `world?`, `example?`, `seed?` aynı görevi başka bir dünyada çalıştırır | görevin dünyasını `world.load` gibi yükler (dünyası, tohumu, yazılımı, sensörleri ve `load_options`'ı) ve bölümlerini izler: sonraki her `sim.step` bir adımdır, robotwin.env'in yargıladığı gibi yargılanır (değerler adımın gözlediklerinden, yoksa sensörün gürültüsü olmadan okunur; ödül, ulaşıldığı adımda başarı ya da başarısızlık ödülü; bölüm başarıda, başarısızlıkta, `terminate_on_failure` false değilse arızalı bir parçada ya da duran çözücüde, ya da `max_episode_steps`'te biter), `world.reset` sonrakini başlatır. `{name, world, dt, frame_skip, max_episode_steps, values, reward, success, failure}`. Kullanılamayan görev bütün sorunlarıyla geri çevrilir (`bad_task`); başka bir dünya yüklemek görevi kapatır |
| `task.status` | – | `{name, episode, step, return, ended` (sürerken `null`, `success`, `failure` ya da `steps`), `values` (son adımda her değer), `episodes: [{episode, steps, return, end, time_s}]` (`end`: yarıda kesilen için `reset` de), `success_rate, mean_return}`; açık görev yokken `-32001` |
| `task.close` | – | bir görev açıksa `true`; dünya yüklü kalır |
| `experiment.replay` | `path` (`out` ile yazılmış bir `experiment.json`) ya da `run_id` (oturumun bir deneyi), `out?` | deneyin yeniden koşulmuş sonucu; `replay_of` (kayıtlı koşunun kimliği) ve `same_results` (sonuçların SHA-256'sı tutuyor) ile. Dünya kayıtlı olan olmalı: değilse `provenance_mismatch`, iki dünyanın SHA-256'sı `received` ve `expected` olarak. 0.13'ten önce kaydedilmiş `experiment.json`'da künye yok: `invalid_param` |
| `experiment.result` | `run_id?` (yoksa son deney) | deneyin `experiment.run`'ın verdiği sonucu, `provenance`'ıyla: iki deneyi yan yana koymak için (MCP aracı `experiment_compare`). Hatalar: `unknown_experiment` |
| `experiment.diagnose` | `run_id?` (yoksa son deney), `seconds?` (yeniden koşuların uzunluğu; yoksa deneyin süresi) | `failed[]` (her başarısız koşu: `combination`, `seed`, `levels`, `missed` ya da `error`); `factors[]` en güçlüsü önce (düzey başına `failure_rate`, `rank_correlation`: sayısal düzeyin başarısızlıkla Spearman sıra korelasyonu, + düzey büyüdükçe başarısız; `strength`); `failed_run` ve `reference_run` (başarılı bir koşu, varsa aynı tohumla), ikisi de yeniden kaydedilir; `first_deviation` (`channel`, `unit`, `time`, `failed`, `reference`, `from_start`: başarılı koşunun o kanaldaki aralığının %5'inden çok ayrılan ilk kanal; ilk örnekten ayrı olan, faktörün değiştirdiği bir ayar, yalnız sonra ayrılan yoksa); `suspects[]` (`cause`: bulgu türü, `objects`, `time`, `confidence`: `high` \| `medium` \| `low`, `evidence[]`): başarısız koşunun başarılı koşuda olmayan olayları; kritikse ve ayrışmadan önce ya da en çok 0,1 s sonra geldiyse high. Başarısız koşu yoksa boş `failed`, hata değil. Hatalar: `unknown_experiment` |
| `experiment.uncertainty` | `run_id?` (yoksa son deney), `bins`=12 | örneklenmiş bir deney Monte Carlo çalışması olarak: `{runs, success{passed, failed, rate, wilson95[lo, hi]}, parameters[{factor, coefficient (başarısızlığın standartlaştırılmış düzeylere lojistik regresyonu), odds_per_sd, spearman_with_failure, mean_passed, mean_failed}] (en güçlüsü önce), metrics[{name, n, mean, sd, ci95[lo, hi], p5, p50, p95, histogram{edges[], counts[]}}]}`. Etkenler üretim toleransı olarak da verilebilir: `nominal` ile `tolerance` (±, mutlak) ya da `tolerancePercent` |
| `experiment.regression` | `run_id?` (yoksa son deney), `run?` (1'den; yoksa ilk başarısız), `out` (bir klasör) | bir koşu için regresyon testi: `world.rwworld` (deneyin dünyası, koşunun etken düzeyleri içine yazılmış), `experiment.json` (koşunun tohumuyla, aynı ölçüt ve kabullerle tek koşu; `experiment.run {file}` okur) ve `test_regression.py` (onu başsız sunucuyla koşup geçtiğini denetleyen pytest). `{files[], run{combination, seed, levels{}, missed?, error?}, reproduces}`. Hata `no_failed_run` |
| `experiment.cause` | `run_id?` (yoksa son deney), `event?` (kodu; yoksa geçen koşuda olmayan ilk arıza), `verify`=false, `seconds?` | başarısız bir koşunun arızası neden oldu: başarısız ve geçen koşu yeniden oynatılır; arıza ve ondan önce geçen koşuda olmayan olaylar, ona bağlı olanlar üstünden zincir (aynı nesne, bir eklem, bir kablo); farklı olan etkenler neden adayı, `verify` ile her biri denenir (başarısız koşu o tek etken geçen koşunun düzeyindeyken yeniden): arıza kalkarsa `certain`, kalırsa `ruled_out`, denenmediyse `possible`. `{failed_run, reference_run, event{time, code, source, message}, chain[{time, code, source, message, relation, before_s}], causes[{factor, failed_level, reference_level, verdict}], verified}`. Hatalar `no_failed_run`, `no_passing_run`, `unknown_event` |
| `experiment.diff` | `a`, `b` (koşu kimlikleri), `run_a`=1, `run_b`=1, `at`: {`time`} \| {`event`: kod}, `quantity`: `position` \| `speed` \| `temperature` = position, `width`=320, `height`=240, `palette`=heat | iki deneyin koşuları yeniden oynatılır ve aynı anda karşılaştırılır (bir zaman, ya da her biri kendi ilk o türden olayında): her nesnenin yer, hız ve sıcaklık farkı, ve ilk koşunun sahnesinde her nesne farkına göre boyanmış resim. `{a{run_id, run, time}, b{…}, quantity, objects[{object, name, position_m, speed_m_s, temperature_c}], largest{object, name, value}, picture{width, height, data, png, scale{min, max, unit, palette}}}`. Hata `unknown_event` (o olayı olmayan koşu) |
| `experiment.start` | `spec` (`experiment.run` gibi), `budget?` {`cores`, `memory_mb`, `seconds`} | arka planda, başkalarının yanında bir deney: en çok `cores` çekirdekte, süreç `memory_mb`'tan çok tutarken yeni koşu başlamaz, `seconds`'ta durur (durum `over_budget`). `{experiment_id, total, state}` |
| `experiment.status` | `experiment_id?`, `wait_s?` | `{experiment_id, name, state: running \| paused \| done \| cancelled \| failed \| over_budget, done, total, passed, failed, elapsed_s, eta_s, result?}` (bitince sonuç, `experiment.run`'ınki gibi, koşu kimliğiyle; `wait_s` sonu o kadar bekler); kimlik yoksa bütün arka plan deneyleri |
| `experiment.pause` / `experiment.resume` / `experiment.cancel` | `experiment_id` | duraklatılan deney yeni koşu başlatmaz; iptal edilenin koşuları sonraki adımlarında durur. Durumu döner |
| `experiment.estimate` | `spec` | ne kadar süreceği, ilk düzeylerinin bir koşusundan: `{runs, seconds_per_run, cores, estimate_s, memory_mb_per_run}` |

Bir ajan bütün bir deneyi ve raporunu uygulama açılmadan yapar: `world.load`, `experiment.run`, `analysis.run`, sonra
`video` ile `analysis.export` kararı, her koşuyu, oynatmayı ve grafikleri tek sayfada verir.
`python/examples/paper_drop.py` bunu A4 kâğıt düşürme için yapar (üç eğim; her biri inişine, havanın onu ne kadar
salladığına ve sonunda durgun yatıp yatmadığına göre) ve on beş saniyeden kısa sürer. Python'da
`sim.experiment(spec, out="results")`; MCP'de `run_experiment`.

### Sensörler

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `sensor.list` | – | açıklamalar (`name`, `type`, `object`, sınırlar, çözünürlük) |
| `sensor.types` | – | `sensor.add` ile eklenebilen türler |
| `sensor.read` | `name` ya da `names[]` (yoksa kameralar dışında hepsi), `truth?` (`name` ile) | okuma(lar); her okumada `time` vardır; `truth: true` aynı andaki gürültüsüz okumayı `truth` olarak ekler |
| `sensor.add` | `type`, `name?`, `object?`, `offset?` [x,y,z] (nesne çerçevesi), `rpy_deg?`, `temporary?` (yalnız koşunun: dünyayla kaydedilmez), türün parametreleri (üst düzeyde ya da `params` içinde); her sensör ayrıca `rate_hz` (kendi örnekleme saati), `latency_s` (örneklemeden teslime), `baud` ve `message_bytes` (seri sensör: iletinin aktarımı, bayt başına 10 bit, teslime eklenir; GPS'in iletisi varsayılan 72 bayt) alır | açıklama |
| `sensor.remove` | `name` | bool |
| `sensors.record` | `sensors?[]` (yoksa kameralar dışında hepsi), `observe?[]` (`pose:`, `pin:`, `part:`, `machine:`), `rate_hz` = 100, `duration_s` = 1, `align`: `hold` \| `nearest` \| `linear` = `hold`, `path?` (.csv) | dünyayı koşturur ve tek zaman ekseninde kaydeder: `times[]` ve `channels{"imu.linear_acceleration.z": {measured[], truth[], sampled_at[], delivered_at[]}}`. `truth` satırın anındaki gürültüsüz değer; kendi `rate_hz`'i olan sensör kendi saatinde örnekler (aradaki satırlar `hold` ile son örneği tekrarlar, `nearest` ile yakın olanı alır, `linear` ile ikisinin arasından çizer); `delivered_at` `latency_s`'i ve seri iletinin aktarımını ekler. `observe` kanalları gerçek değerdir. `warnings[]`: kayıt sensörden hızlıysa `rate_above_sensor` ve `expected`. `path` ile CSV (önce t, sonra her kanalın dört sütunu) ve dizilerin yerine `channel_names[]`. Hatalar: `unknown_sensor` (var olan adlarla), `invalid_param` |
| `fusion.ekf` | `imu`, `gps`, `odom?`, `duration_s`=10, `rate_hz`=100, `gps_hz`=5, `gps_sigma?` (sensörün `noise`'u, yoksa 1 m), `heading`=true, `gps_outage?` [t0, t1], `path?` (.csv) | dünyayı koşturur, GPS'ini ve IMU'sunu (ve odometrenin hızını, IMU'nun duruşundan 10 Hz'te yönü) genişletilmiş Kalman süzgeciyle birleştirir; durum [x, y, yön, hız, jiroskop kayması, ivmeölçer kayması]; her adımda GPS anteninin gerçek yerine karşı. `{rms_m, max_m, final_sigma_m, biases{gyro, accel}, gps_sigma_m, outage{start, end, error_at_end_m, sigma_at_end_m, error_1s_after_m}?, track{t[], est[[x,y]], truth[[x,y]], sigma[]}, path?}`. Hatalar: `invalid_param` (başka türden sensör), `no_fix` |
| `fusion.slam` | `lidar` (bir nesnedeki LiDAR), `drive?` {`path` [[x, y], …], `speed`=0.3} (nesne bu yol boyunca sürülür; yoksa dünya `duration_s` koşar), `rate_hz`=10, `resolution_m`=0.05, `particles`=30, `beams`=90, `odom_noise`=0.02, `extent_m`=12, `path?` (.pgm) | LiDAR ve odometriden 2B SLAM (gerçek hareket, orantılı gürültüyle): doluluk ızgarası üstünde parçacık süzgeci. Harita dünyayla karşılaştırılır: her dolu hücrenin sensör yüksekliğinde en yakın katıya uzaklığı. `{map_error_m, map_error_p95_m, occupied_cells, pose_rms_m, final_pose_error_m, scans, map{width, height, resolution_m, origin}, path}` |
| `hil.connect` | `board`, `port?` (COM5, /dev/ttyACM0) ya da `tcp?` (host:port), `baud` = 115200, `wait_hello` = true, `slow_ms` = 50, `realtime` = true | RobotWinHil kütüphanesiyle (`tools/hil/RobotWinHil`, RWHIL/1 protokolü) yazılmış bir çizimi koşan gerçek kart dünyadaki bir kartın yerine geçer: dünyadaki kartın yazılımı durur, pinleri gerçek kartın yazdıklarını izler (dijital, PWM, servo darbesi), girişleri gerçek karta gider (milivolt, düzey) değişince ve her 100 ms simülasyon zamanında; koşu duvar saatine kilitlenir. `{board, transport, firmware, connected}` döner. Olaylar `hil_connected`, `hil_lost` (0,5 s sessiz), `hil_back`, `hil_slow` (yankının gidiş-dönüşü `slow_ms`'i aştı). Hatalar: `port_unavailable` (var olan portlarla), `no_hello` (2 s'de merhaba gelmedi), `already_connected` |
| `hil.status` | `board?` | `links[]`: `{board, transport, firmware, alive, frames_in, frames_out, crc_errors, garbage, lost, round_trip_ms{mean, p95, max, samples}, last_frame_age_ms, outputs[]}` ve `realtime` (`sim.realtime` gibi) |
| `hil.disconnect` | `board?` | gerçek kart ayrılır: dünyadaki kartın pinleri bırakılır, kendi yazılımı yeniden koşar; `{disconnected}` |
| `hil.ports` | — | `{ports[]}`: bu bilgisayarın seri portları |
| `sim.realtime` | `lock?`: bool, `max_lag_ms` = 50 | koşuyu duvar saatine kilitler: öndeyken bekler; yetişemezse devam eder, ne kadar geride olduğunu söyler. `{locked, lag_ms, worst_lag_ms, max_lag_ms, behind, behind_s, slowest{subsystem: firmware \| circuit \| mechanics, ms_per_sim_s}}`. Olaylar `realtime_behind` (gecikme `max_lag_ms`'i aştı), `realtime_caught_up` |
| `modbus.client` | `plc`, `host`, `port` = 502, `unit` = 1, `outputs` = `coil:0` (`coil` \| `di` \| `hr` \| `ir`:adres), `inputs` = `coil:16` (`coil` \| `hr`:adres), `period_ms` = 20, `timeout_ms` = 1000 | gerçek bir PLC Modbus TCP ile dünyadaki bir PLC'nin yerine geçer: her dönemde dünyadaki PLC'nin I0–I7 giriş düzeyleri ona yazılır (8 bobin ya da bir tutma yazmacının alt 8 biti), Q0–Q7 çıkışları geri okunur (8 bobin ya da ayrık giriş, ya da bir yazmacın alt 8 biti). Dünyadaki PLC'nin programı durur; `plc.get` gerçek PLC'nin giriş ve çıkışlarını gösterir. Başarısız bir okuma çıkışları kapatır (`remote_plc_lost`, sonra `remote_plc_back` olayı). `modbus.client_status` döner. Hatalar: `connect_failed`, `invalid_param` (tablo:adres olmayan adres, salt okunur tabloya giriş yazmak) |
| `modbus.client_status` | `plc` | `{plc, host, port, unit, outputs, inputs, period_ms, connected, healthy, polls, errors, last_error, round_trip_ms, outputs_now[], inputs_now[]}`; `last_error` sunucunun istisnasını adlandırır (`Modbus exception 2 (illegal data address) to function 3`). Hata `no_client` |
| `modbus.client_stop` | `plc` | gerçek PLC ayrılır; dünyadaki PLC'nin kendi programı yeniden koşar. `{stopped}` |
| `twin.shadow` | `object` (robot ya da parçalarından biri), `url?` (rosbridge, `ws://host:9090`; verilmezse iletiler `twin.feed` ile gelir), `joints_topic`=/joint_states, `pose_topic?` (`geometry_msgs/PoseStamped`, adında odom varsa `nav_msgs/Odometry`), `threshold_rad`=0.05, `threshold_m`=0.05, `timeout_s`=10 | gerçek robotun canlı gölgesi: eklem durumları ve taban konumu dünyadaki robotun saydam bir kopyasını, simülasyonun robotu tuttuğu yerden ileri kinematikle konumlandırır (fizik dışı, hiçbir şeye değmez). `twin.status` döner. Olaylar `twin_diverged` (bir eklem ya da taban eşiğinden fazla ayrıldı; değer en büyük fark) ve `twin_back`. Hatalar: `connect_failed`, `not_found` |
| `twin.feed` | `message` (bir `sensor_msgs/JointState` {`name`[], `position`[]} ya da konum iletisi), `topic?` (eklem konusu) | gerçek robottan bir ileti doğrudan (bir kayıt ya da ROS'suz bir robot); `twin.status` döner |
| `twin.status` | — | `{robot, source, connected, joints_topic, pose_topic, messages, joints[{name, kind, real, sim, diff}], pose_diff_m, age_ms, diverged, threshold_rad, threshold_m, unknown[]}` (`unknown`: iletilerde olup robotta eklemi olmayan adlar) |
| `twin.stop` | — | gölge biter, ROS bağlantısı kapanır; `{stopped}` |

Hazır sensörler; dünya: `<nesne>.range` (HC-SR04 parçası: `range`, `in_range`, ışının `from`/`to`'su, `echo_pulse`), `<nesne>.encoder` (motor/servo çıkışı: `angle`, `velocity`, 1440 cpr'de `ticks`). Araç: `odom`, `imu`, `gps` ve takılı her sensör refdes adıyla (`value`, `triggered`, `range`).

Sanal sensör türleri (`sensor.add`), varsayılanlarıyla:

| Tür | Parametreler | Okuma |
| --- | --- | --- |
| `imu` | `accel_noise`=0, `gyro_noise`=0 (σ), `filter_tau`=0,004 s | `orientation`, `rpy`, `angular_velocity` (sensör çerçevesi), `linear_acceleration` (özgül kuvvet, dururken z'de ≈ +9,81) |
| `gps` | `origin_lat`=41,0082, `origin_lon`=28,9784, `origin_alt`=40, `noise`=0 m, `noise_vertical` | `latitude`, `longitude`, `altitude`, `position_enu`, `velocity_enu`, `covariance_diagonal` (x = doğu, y = kuzey) |
| `odometry` / `pose` | `noise`=0; `source`: `truth` (varsayılan) / `wheels`, `cpr`=0 (tekerlek turu başına enkoder sayımı, 0 = ideal) ve `velocity_tau`=0,05 s ile | `position`, `orientation`, `rpy`, `linear_velocity` / `angular_velocity` (gövde çerçevesi, ROS odometrisi), `linear_velocity_world`; `wheels` sürüş tekerleklerinin enkoderlerinden gerçek bir robot gibi ölü hesap yapar (gerçek pozdan başlar, kaymayla sürüklenir, taşınan robotu görmez) ve `distance` ekler |
| `lidar` | `samples`=360, `angle_min`=−π, `angle_max`=π, `range_min`=0,05, `range_max`=8, `layers`=1, `vfov_deg`, `noise`=0, `ignore_own`=true | LaserScan alanları: `angle_min/max/increment`, `range_min/max`, `ranges` (null = dönüş yok; 3B'de `layers × samples` değer) |
| `range` | `range_min`=0.02, `range_max`=4, `noise` | `range` (null = uzaklık yok), `status`: `ok`, `below_min` (`range_min`'den yakın: `valid` false) ya da `no_return` (`range_max` içinde bir şey yok), `hit_object` |
| `camera` | `width`=64, `height`=48 (≤640×480), `fov_deg`=60, `range_max`=20 | `encoding` "rgb8", `width`, `height`, `step`, `fx`, `fy`, `cx`, `cy`, `data` (base64, sol üstten satır sırasıyla) |
| `depth` | kamera gibi | `encoding` "32FC1" (little-endian float32 metre, +inf = hiçbir şey) |
| `segmentation` | kamera gibi | `encoding` "mono16" (piksel başına little-endian uint16: sınıfı), görünenlerin `classes`'ı [{id, name}]: 0 hiçbir şey, 1 zemin, sonra kart, bileşen, gövde, model … (her seferinde aynı numaralar) |
| `instance` | kamera gibi | `encoding` "mono16" (her pikselin nesnesi; zemin ve gökyüzü 0), `instances` [{id, object, name}]: nesne numarasını kareden kareye korur |
| `pointcloud` | kamera gibi | `encoding` "xyz32" (dünya çerçevesinde little-endian float32 x, y, z, metre), `count` |
| `thermal_camera` | `width`=160, `height`=120, `fov_deg`=45, `netd_k`=0.05, `palette`: `iron` \| `rainbow` \| `gray`, `scale_min?`, `scale_max?` (°C), `sky_c?` (oda − 20), `range_max`=50 | `encoding` "32FC1": her pikselin görünür sıcaklığı (°C, little-endian float32, satır satır), bir radyometrenin okuduğu gibi: görülen nesnenin yüzey sıcaklığı malzemesinin yayıcılığıyla ve yansıyan odayla, zemin odanın sıcaklığında, gökyüzü daha soğuk; piksel başına NETD gürültüsü. `min_c`, `max_c`, `scale{min_c, max_c, palette}`, `objects{id: °C}`, `png` (renk ölçekli resim, base64) |
| `detector` | `width`=320, `height`=240, `fov_deg`=60, `miss`=0.05, `min_px`=64, `box_noise_px`=2, `confusion`=0.02, `range_max`=50 | bir nesne algılayıcı: `detections[{object, class (nesnenin adı), box [x, y, w, h], confidence, visible_px}]`, örnek resminden, eğitilmiş bir algılayıcının yaptığı gibi: her nesne `miss` olasılıkla kaçırılır, görünen alanı `min_px`'in altına düştükçe daha çok; kutunun her kenarı `box_noise_px` kadar şaşar; ara sıra görüşteki başka bir sınıf (`confusion`). Gerçek değer (`sensor.read` `truth`) hiçbir şeyi kaçırmaz |
| `line` | `threshold`=0,4, `noise` | `value` (zemin yansıtma: siyah çizgi ≈ 0,06, beyaz ≈ 0,85), `on_line` |

Gerçek bir sensörün olamayacağı bir ayar kırpılmaz, ayarın adı ve nedeniyle reddedilir (`invalid_param`): `range_max`'tan küçük olmayan `range_min`, negatif uzaklık, gürültü ya da hız, 1 … 4096 dışında `samples`, 1 … 64 dışında `layers`, 1 … 640 dışında `width`, 1 … 480 dışında `height` (tam sayı), (0, 180) dışında `fov_deg`, 0 … 1 dışında `threshold`, `angle_max`'tan küçük olmayan `angle_min` ya da 2π'den geniş tarama.

Genişletmek (C#): başka modüller parça sensörlerini `SensorRegistry.RegisterProvider(runner => IEnumerable<ISimSensor>)`, yeni sanal türleri `SensorRegistry.RegisterType("ad", (runner, spec) => ISimSensor)` ile kaydeder; API değişmeden `sensor.list`, `sensor.read`, `sim.step observe` ve ROS köprülerinde görünürler.

### Eyleyiciler

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `actuator.list` | – | dünya: her hareketli çıkış için bir tane (`type` motor / servo / joint, `modes`, motor sabitleri; şu an ne yaptığı: `angle_rad`, `speed_rad_s`, `speed_rpm`; motorun `voltage_v`, `current_a`, `winding_c`, `jammed`; servonun 0 … 180° ölçeğinde `angle_deg` ve `target_deg`) ve her PWM sürücü eleman için; araç: tekerlek/pervane motorları (sürücüleri, `duty`, `voltage_v`, `current_a`, çıkış milinde `speed_rpm`, `winding_c`, `jammed`, tekerleğin `detached`, pervanenin `broken` alanıyla) ve sürücüler |
| `actuator.set` | `name`, `mode`, `value`, `max_torque?`, `supply?`=6 V | aşağıya bakın |
| `actuator.release` | `name?` (yoksa hepsi) | `true`; denetim devreye/yazılıma geri döner |
| `pin.write` | `board?` (nesne kimliği/adı/refdes; tek kart varsa gerekmez), `pin` ("D5", "A0", "IO21"), `mode`: `high` `low` `input` `pullup` `pwm` (`duty` 0–1, `frequency`=490) `servo` (`angle` 0–180°, 50 Hz) `release` | pin durumu |
| `pin.read` | `board?`, `pin` | `voltage`, `level`, `mode`, `current`, `pwm_frequency`, `pwm_duty`, `overridden` |
| `drive.differential` | `v` m/s, `w` rad/s (+ = sola), `left?`/`right?` motor kimlikleri, `base?`, `wheel_radius?`, `track?`, `mode`: `speed` (varsayılan) / `voltage`, `max_torque?`, `supply?`; araç: `max_speed`=0,6 | kullanılan tekerlekler (motor, taraf, tekerlek hızı / görev oranı) |
| `drive.stop` | – | her şeyi bırakır |

Sürme düzeyleri:

1. **Pinler**: yazılımın gördüğü düzey; bir kart pinini her dilimde bir seviyede / PWM'de / servo darbesinde tutar. `firmware: false` (ya da `firmware.enable {enabled:false}`) ile en iyisidir: denetleyici istemcinin kendisidir ve sinyal yine gerçek devreden (sürücüler, H köprüleri, servolar) geçer.
2. **Sürücüler**: bir PWM anahtarında (motor sürücü kanalı, uçuş kartı MOSFET'i) `mode: duty`; komut verilirken lojik girişi yok sayılır. Araçlarda tekerlek/pervane motorları refdes ile adlandırılır ve sürücülerine çözülür.
3. **Eklemler** (dünya kipi): hareketli bir çıkışın devreyi atlayan ideal komutu: `voltage` (parçanın motor sabiti, direnci ve dişli oranından DC motorun tork–hız doğrusu), `duty` (= değer × `supply`), `speed` (çıkış milinde rad/s, `max_torque` ile sınırlı), `torque` (N·m), `angle` (servo kolu, derece, 90 = orta, servonun kendi tork/hız modeliyle sürülür).

`drive.differential` (dünya) tekerlek motorlarını (yan aks) bulur, taraflarını şase çerçevesinden (taban nesnesinin +x'i ileri; varsayılan: motorların sabitlendiği nesne), tekerlek yarıçapını ve iz genişliğini takılı tekerleklerden alır, sonra çıkış mili hızlarını sürer. Açık çevrimdir: doğruluk için `odom` ile çevrimi kapatın (sarhoş teker sürtünmesi ve kayma gerçek dönüş hızını düşürür). Araç kipinde sürücülerin görev oranını ayarlar (`taraf hızı / max_speed`; iz genişliği sürülen tekerleklerin aralığıdır; tek yönlü sürücüler geri gidemez).

### Uçuş (İHA, araç kipi, quadcopter)

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `flight.status` | – | `armed`, `powered`, `mode`, `throttle`, çubuk girdileri, `target_altitude`, `altitude`, `roll`/`pitch`/`yaw` kestirimi, `motor_commands`, `props_broken`, `speed`, `distance`, `mass` |
| `flight.arm` | `armed`=true | durum |
| `flight.set` | `throttle` 0–1, `roll` / `pitch` / `yaw` −1…1 (çubuklar: en çok 25° eğim, 3 rad/s sapma), `mode`: `angle` (elle gaz) / `altitude` (gaz = tırmanma hızı çubuğu, 0,5 tutar), `target_altitude` m, `armed` | durum |
| `flight.motors` | `duty`: [4] (null birini bırakır) | ham motor PWM görev oranları (uçuş denetleyicisinin yerine geçer) |

İrtifa kipinde kurmak gazı ortalar (0,5) ve `target_altitude` verilmediyse o anki yüksekliği (≥ 0,6 m) tutar. Pozitif pitch burnu aşağı eğer (+x yönünde hızlanır), pozitif roll sağa yatırır (−y yönünde hızlanır), pozitif yaw sola döndürür.

### Seri, yazılım, devre

| Yöntem | Parametreler | Sonuç |
| --- | --- | --- |
| `serial.read` | `board?`, `clear`=true | son okumadan beri `{refdes: metin}` |
| `serial.write` | `text`, `board?` | `true` (kartın RX'ine) |
| `firmware.set` | `board`, `hex` ya da `path` (Intel HEX; ikisi de yoksa silinir) | kart; bir sonraki `world.reset`'te uygulanır |
| `firmware.build` | `board?`, `source` (çizimin metni) ya da `path` (.ino), `fqbn?` (karttan: `arduino:avr:uno`, `arduino:avr:nano`), `apply`=true, `timeout_s`=300 | çizimi derler, derlenirse karta yükler ve koşuyu baştan başlatır (dünyadaki bir kart onu tutar: sıfırlama, geri dönme ve deneyin koşuları onu alır): `{ok, board, fqbn, diagnostics: [{file, line, column, severity, message}], flash_bytes, ram_bytes, applied, took_s, log?}`. Derlenmeyen çizim bir hata değil, iletileriyle bir yanıttır. AVR kart arduino-cli ile derlenir (başsız aracın `--arduino-cli`'ı, `ROBOTWIN_ARDUINO_CLI`, programın yanındaki, sonra PATH'teki; hiçbiri yoksa `no_toolchain`); dünyaya konmuş bir ESP32, Pico ya da STM32 uygulamadaki gibi koşu başlarken derlenir ve derlenmeyen çizim derleyicinin kendi iletilerini çizimin dosyası, satırı ve sütunuyla verir (önbellekteki başarısız derlemeden de); derleyici yoksa koşunun nedenini söyleyen cümlesi |
| `firmware.enable` | `enabled` | durum; koşu sıfırlanır |
| `circuit.voltage` | `node`: hat adı, ya da dünyada `nesne:pin` | volt; bilinmeyen hat (ya da hiçbir yere bağlanmamış pin) `unknown_node` hatası: en yakın ad ve var olan hatlarla |
| `circuit.part` | `ref`: bileşen nesne kimliği, `nesne/R2` (karttaki parça) ya da bir refdes | `devices` (id, tür, arıza, `signals`: I, V, P, T …), `temperature`, `failed` |
| `circuit.signals` | `prefix`, `max`=500 | `circuit.signals` | `prefix`, `max`=500 | çözücünün ham sinyalleri |

### Devre kurmak

Devre bir taslak olarak parça parça kurulur, pinleri şema düzenleyicinin birleştirdiği gibi uçlarındaki ağ etiketleriyle
birleşir; elektrik kuralı denetimiyle bir netlist olarak okunur, oturumun simülasyonu olarak çalışır ve uygulamanın açtığı
bir proje olarak kaydedilir.

| Yöntem | Parametreler | Sonuç |
|---|---|---|
| `circuit.new` | `title?` | taslak (`circuit.netlist` gibi) — boş bir taslak |
| `circuit.open` | `path?` (.rwproj) | taslak — proje, ya da yol verilmezse şimdi yüklü devre |
| `circuit.edit` | `ops` (hep ya da hiç, en çok 500) | taslak ve `results` (her düzenlemenin tanımlayıcısı ya da ağı) |
| `circuit.netlist` | – | `title`, `parts` [{`ref`, `part`, `preset`, `params`, `pins` {pin: ağ ya da null}}], `nets` [{`name`, `ground`, `pins` ["R1.A" …]}], `unconnected`, `warnings`, `erc` [{`severity`, `code`, `message`, `ref`, `net`}], `firmware` [{`board`, `file`, `target`, `hex`, `source`}] |
| `circuit.dc_sweep` | `source` (bir gerilim kaynağının ref'i, pil değil), `from`, `to` (V), `points`=51 (2 … 10001), `nets?` (öntanımlı bütün ağlar), `ambient?` | `source`, `values` [V], `nets` {ad: [V]}, `current` [kaynağın + ucundan çıkan A], `failed` (çalışma noktası bulunmayan adımlar; değerleri null). Taslakta SPICE'ın .DC'si; çalışan simülasyona dokunulmaz, hiçbir şey hasar görmez |
| `circuit.ac` | `source` (bir gerilim kaynağının ref'i), `output` (bir ağ), `reference`=GND, `from`=1, `to`=1e6 (Hz), `per_decade`=20, `ambient?` | `frequencies` [Hz], `db`, `phase_deg`, `corner_hz` (−3 dB; yoksa NaN): taslağın çalışma noktasında, devre sayfasının AC analizi gibi |
| `circuit.noise` | `output`, `reference`=GND, `source?` (kazanç ve girişe göre gürültü için), `from`=1, `to`=1e6 (Hz), `per_decade`=20, `ambient?` (°C) | `frequencies`, `output_nv` [nV/√Hz], `rms_uv` [bant boyunca µV]; `source` ile: `gain`, `input_nv`, `input_rms_uv`; `parts` [{part, rms_uv, share}], `kinds` [{kind: thermal \| shot \| flicker \| voltage \| current, rms_uv}]. Dirençlerin kendi sıcaklıklarındaki ısıl gürültüsü 4kT/R, eklemlerin atış gürültüsü 2qI, MOSFET kanalının ⁸⁄₃kT·g'si, 1/f gürültüsü K_F·I^A_F/f, op-amp'ların veri sayfasındaki giriş gürültüsü |
| `circuit.run` | `world.load` gibi: `seed`, `firmware`, `start` (rest | steady), `ambient`, `max_step`, `rel_tol`, `damage`, `sensors` | `world.describe` gibi — taslak simülasyon olarak yüklenir; ondan sonra alınan anlık görüntü bu devreye döner |
| `circuit.save` | `path` (.rwproj) | tam yol |
| `project.diff` | `a`, `b` (iki .rwproj ya da iki .rwworld) | `{same, changes: [{kind, subject, detail}]}`: projenin kendi sözleriyle ne değişti — `part_added`, `part_removed`, `part_changed` (adı değişti, başka parça, değerler, taşındı), `net_added`, `net_removed`, `net_changed` (kazandığı ve kaybettiği pinler), `firmware_added`, `firmware_removed`, `firmware_changed` (çizimin satırları, yeniden derlendi), `entry_changed` (PCB, montaj, kütüphane, Montaj); bir dünyada `object_added`, `object_removed`, `object_changed` (taşındı, döndü, boyut, malzeme, kütle, değerler, çizim), `cable_added`, `cable_removed`. Başsız araç bunu `--diff ESKI YENI` ile, dosyayı git için metin olarak `--textconv DOSYA` ile verir |

| `op` | Alanlar |
|---|---|
| `add_part` | `part` (`parts.list`'ten bir parça ya da hazır parça: `resistor`, `led5-red`, `bat-9v`, `arduino-uno` …), `ref?` (yoksa sıradaki boş tanımlayıcı: R1, R2 …), `params?` (`{resistance: "4k7"}`), `x?`, `y?` (ızgara; yoksa ötekilerin sağına), `rotation?` (90°'lik adımlarla) |
| `connect` | `a`, `b` `REF.PIN` olarak (`"R1.A"`, `"U1.D13"`; pin adıyla ya da ped numarasıyla), `net?` (yoksa birinin bulunduğu ağ, o da yoksa N1, N2 …) |
| `net` | `pins` (ya da `pin`), `name` — pinler o ağa; `GND` topraktır |
| `disconnect` | `pin` — etiketleri kaldırılır |
| `set` | `ref`, `params?` (null birini kaldırır), `new_ref?`, `x?`, `y?`, `rotation?` (ağları onunla gider) |
| `remove` | `ref` (etiketleri ve kodu onunla gider) |
| `firmware` | `board`, `path` (.hex; ESP32, RP2040 ya da STM32 için .ino) ya da `hex` / `source`; ikisi de verilmezse kod kaldırılır |

Adı konmuş iki ağ hiç birleştirilmez (`net_conflict`: 5V ile GND'yi birleştirmek kısa devre olurdu; önce birini ayırın);
başka bir parçanın pinine, bir etikete ya da bir tele konan parça reddedilir (onunla kendiliğinden birleşirdi). `world.load`
bir projenin .rwproj baytlarını base64 olarak da alır (`project_data`). Python'da: `sim.new_circuit()`,
`sim.circuit_edit([...])`, `sim.run_circuit()`, `sim.save_circuit("led.rwproj")`.

## MCP sunucusu (AI asistanları)

`python -m robotwin.mcp`, RobotWin Studio'yu bir AI asistanına Model Context Protocol üzerinden sunar (stdio; yalnız
Python paketi, başka bağımlılık yok). Asistan onu bir komut olarak başlatır:

```json
{"mcpServers": {"robotwin": {"command": "python", "args": ["-m", "robotwin.mcp", "--example", "factory-cell"]}}}
```

Başsız simülatör ilk araç çağrısında başlar, asistan ayrılınca durur. `--connect HOST:PORT --token T` çalışan bir
uygulamayı ya da sunucuyu kullanır; `--example AD` ya da `--world DOSYA` başlangıçta bir dünya yükler, `--no-firmware`
kartları programları olmadan çalıştırır. Araçlarının yanında kaynaklar (çalışan API'nin yöntemleri,
`robotwin://api/methods`, ve bir kaynak kopyasında AI ajanları rehberi, bu başvuru, deney rehberi, kâğıt düşürme örneği ve
kıyaslamalar) ve iki istem sunar: `experiment` (bir soruyu deneyle ve videolu raporla yanıtla) ve `diagnose` (bir sorunu
yeniden üret, nedenini bul, kaydedilen durumdan bir düzeltmeyi dene).

**Başka bir bilgisayardan.** `--http [HOST:]PORT` aynı sunucuyu stdio yerine `/mcp` adresinde akışlı HTTP ile sunar: bir
POST bir ileti taşır, yanıtı JSON olarak döner; `initialize` kendi simülatörü olan bir oturum açar (`Mcp-Session-Id`),
`DELETE` kapatır (`--max-sessions`, varsayılan 4). Bir host verilmezse 127.0.0.1'de dinler; başka her yerde bir belirteç
ister (`--http-token T` ya da `ROBOTWIN_MCP_TOKEN`), her istek onu `Authorization: Bearer T` olarak gönderir. Bir tarayıcı
sayfası onu yalnız bu bilgisayardan ya da `--allow-origin` ile adı verilen bir kaynaktan çağırabilir. Başsız sunucunun
kendi çalışma klasörü sınırı (`--workdir`) yazdığı her dosyayı bir klasörde tutar.

```bash
ROBOTWIN_MCP_TOKEN=… python -m robotwin.mcp --http 0.0.0.0:8765 --example factory-cell
```

Araçlar:

| Araç | Yaptığı |
| --- | --- |
| `load_world` | adıyla hazır bir dünya (`example`) ya da `.rwworld` / `.rwproj` (`path`) yükler, tanımını döndürür |
| `describe_world` | nesneler, kartlar, eyleyiciler, sensörler, makineler |
| `step` | `seconds` kadar (varsayılan 0,1) `dt` adımlarıyla ilerletir; önce `actions` uygulanır, `observe` döner |
| `status` | zaman, gerçek zaman oranı, çalışmadaki arızalar |
| `reset` | dünyayı baştan başlatır (istenirse başka bir `seed` ile) |
| `get_pose` | bir nesnenin konumu, yönü ve hızları |
| `read_sensors` | adıyla sensörler; kameranın karesi PNG resim, derinlik kamerasınınki gri resim olarak döner |
| `set_actuator` | motor, servo ya da sürücü: gerilim, görev oranı, hız, tork, açı ya da bırakma |
| `events` | alanıyla arızalar, uyarılar, çarpmalar, kartların iletileri |
| `save_state`, `restore_state` | koşuyu şimdiki haliyle saklar ve bit bit geri getirir; aynı noktadan başka bir yol denenir |
| `solver_profile` | koşuyu hangi çözücünün yavaşlattığı: her birinin simülasyon saniyesi başına milisaniyesi ve payı |
| `build_circuit`, `run_circuit` | bir devreyi parça parça, pinden pine kurar (hep ya da hiç; netlist'i ve kural denetimi döner), sonra simülasyon olarak çalıştırır ve .rwproj olarak kaydeder |
| `run_experiment` | yüklü dünyada tasarlanmış bir deney: etkenler, tohumlu tekrarlar, ölçütleriyle ölçüler; karar ve her koşu |
| `compare_versions` | bir projenin ya da dünyanın iki sürümü arasında ne değişti, projenin kendi sözleriyle |
| `build_firmware` | bir kartın çizimini derleyip yükler: iletiler dosya, satır ve sütunuyla, ya da kart yeni kodu çalıştırır |
| `optimize_design` | bir hedefe göre, sınırlar ve ölçütlerin kabulü içinde en iyi tasarım değerleri (CMA-ES): en iyi deneme, ilerleme, Pareto cephesi |
| `run_analysis`, `list_channels`, `plot_channels` | bir koşuyu uygulamanın render'ı gibi kaydeder, kanallarını listeler, resim olarak çizer |
| `render_replay`, `replay_video` | kaydedilen koşunun bir saniyesi resim olarak (bir alanla boyanmış) ya da hareketli GIF olarak |
| `compare_recording` | gerçek robotun kaydı (CSV) son analizin yanında: her sütun için sapma, hatalar, korelasyon, gecikme ve karar |
| `run_summary` | kaydedilen koşu birkaç satırda: arızaları ve her birinin hemen öncesinde olan, uyarılar, geçilen sınırlar, bilinmeye değer sayılar |
| `analysis_report`, `export_report` | kaydedilen koşunun raporları ya da deneyin kararı, oynatma ve grafiklerle tek bir HTML sayfası |
| `call` | bu API'nin herhangi bir yöntemi, adı ve parametreleriyle |

## Python, ROS 2, rosbridge

- Python istemcisi, Gymnasium ortamı, paralel ortamlar, taklit öğrenme: [`python/README.md`](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/python/README.md).
- ROS 2 düğümü, başlatma dosyası, URDF dışa aktarımı: [`ros2/robotwin_bridge/README.md`](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/ros2/robotwin_bridge/README.md). Düğüm `/clock`, `/tf`, `/odom`, `/scan`, `/imu`, `/fix`, `/camera/image_raw` yayımlar, `/cmd_vel` dinler.
- ROS'suz WebSocket (rosbridge v2 alt kümesi, roslibjs / web panoları için): `python -m robotwin.rosbridge --example car --port 9090`.

## Uygulamayla tam olarak aynı olmayanlar

- ESP32 kartları ile kumandalar arasındaki Wi-Fi, BLE ve Bluetooth bağlantıları başsız koşuda da çalışır (`WorldRunner.Radio`: kumandanın `Input`'unu ayarlayarak sürün). IR kumandalar, sesler ve seri monitörün USB kablosuna bağlı oluşu başsız koşuda yoktur.
- `RobotWin.Headless`, pişmiş geometri yoksa gövde boyutlarını veri sayfası ölçülerinden yaklaşık hesaplar (TT motor, 4×AA pil, ESP32, Nano ve Uno uygulamayla aynı; diğer parçalar kutu). Uygulamanın birebir gövdeleri için `RobotWinStudio.exe --api` ya da `--bake-geometry` kullanın. Kablolar yalnız fişlerinin yeri bilinince halattır (sarkar, çeker, takılır); bu yerler pişmiş dosyadaki uygulama modellerinden gelir, yoksa kablo akımını taşır ama fiziği yoktur. `sim.status` durumu söyler: `cable_physics` (`none`, `on`, `partial`, `off`; `cables_without_physics` ile) ve `geometry` (`baked`, `stale`, `approximate`, `app`); başta bir uyarı olayı da söyler. Pişmiş dosya yapıldığı dünyanın bir anahtarını tutar; o günden beri değişmiş (nesneleri ya da kabloları) bir dünya dosyayı `geometry: "stale"` ve bir uyarıyla yükler: yeniden pişirin.
- ESP32, Pico ve STM32 kartları yalnızca çizimleri derlenebilen yerde (Windows'ta MSVC), HEX'siz Uno ve Nano çizimleri yalnızca arduino-cli bulunan yerde çalışır; başka yerde böyle bir kart boşta kalır ve bir olay nedenini söyler. `ApiSession`'ı kendi programına gömen derlemeleri kendisi verir (`ApiHostOptions.Esp32Builder`, `Rp2040Builder`, `AvrBuilder`: `AvrSketchCache.Builder()`).
- Eklem düzeyindeki eyleyici komutları ve sanal sensörler idealleştirilmiş eklemelerdir (yukarıda anlatıldı); pin ve sürücü komutları gerçek devreden geçer.
- Işın izlemeli kamera düz renkli ve düşük çözünürlüklüdür: öğrenme hatları içindir, fotogerçekçi değildir.
