# Gerçek kartla döngü doğrulaması

Yol haritasında: `d18-7`, `hil-seri`, `hil-zaman`, `hil-modbus-istemci`. Gerçek bir kartın simüle dünyayı seri hattan
sürdüğünü masadaki donanımla denemek için adımlar. Yazılımla yapılabilen kısım testlerde sanal karşılıklarla sınanır
(`HilTests`). Bu sayfa kartla yapılan denemenin adımlarını ve sonuçlarını tutar.

## Gereken

- Bir Arduino Uno (ya da Nano) ve USB kablosu. ESP32 ve Pico da olur; pin numaraları kartın kendi numaraları.
- `tools/hil/RobotWinHil` kütüphanesi: klasörü Arduino'nun `libraries` klasörüne kopyalayın (ya da derlerken
  `arduino-cli compile --library tools/hil/RobotWinHil`).

## Adımlar

1. `examples/LineFollowerHil` çizimini karta yükleyin. Seri monitörü kapatın: port bir anda tek programa açılır.
2. Başsız sunucuyu ya da uygulamanın API'sini başlatın ve çizgi izleyen şablonu yükleyin:
   `world.load {example: "line-follower", world: true}`.
3. `hil.ports` ile kartın portunu bulun, sonra `hil.connect {board: "Arduino Uno", port: "COM5"}`. Yanıtta
   `firmware: "RWHIL/1 …"` görünmeli.
4. `sim.step {seconds: 10}`. Robot çizgiyi izlemeli; kartın kendi pinleri de aynı motor sinyallerini verir (osiloskop ya da
   LED ile görülebilir).
5. `hil.status`: `round_trip_ms` (USB seri hattın gidiş-dönüşü), `crc_errors`, `lost`, `realtime.lag_ms`.
6. Kablo çekilip takılınca olaylarda `hil_lost` ve `hil_back` görünmeli.

## Beklenen

| Ölçüm | Beklenen | Kartta ölçülen |
|---|---|---|
| Gidiş-dönüş (Uno, 115200 baud, USB) | 2–20 ms | ölçülecek |
| `crc_errors` 1 dakikada | 0 | ölçülecek |
| Robotun çizgide kalması | kendi yazılımıyla koşan şablon kadar | ölçülecek |
| `realtime.lag_ms` | `max_lag_ms`'in altında | ölçülecek |

"Kartta ölçülen" sütunu kart masaya gelince doldurulur.

## Emülatörle aynı deneme

`HilTests.AnUnoWithTheHilSketchFollowsTheLineOverTheSerialLine`: aynı çizimin derlenmiş hâli
(`LineFollowerHil.uno.hex`) emüle edilen bir Uno'da koşar ve onun seri portu hat olur. Robot, şablonun kendi yazılımıyla
gittiği yolun %60–140'ı kadar yol alır. Uzunluklar arasındaki fark hattın gecikmesinden gelir: sensör değerleri satır satır
115200 baudla gelir.
