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
4. `sim.step {duration: 10}`. Robot çizgiyi izlemeli; kartın kendi pinleri de aynı motor sinyallerini verir (osiloskop ya da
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

## Gerçek PLC (Modbus TCP)

Yol haritasında: `hil-modbus-istemci`. Dünyadaki bir PLC'nin yerine Modbus TCP sunucusu olan gerçek bir PLC geçer: dünyanın
PLC girişleri (I0–I7) ona yazılır, çıkışları (Q0–Q7) ondan okunur.

1. PLC'ye dünyadaki PLC'nin programının aynısını yükleyin (ör. hidrolik pres şablonunun Yapısal Metin programı); girişleri
   bobin 16–23'ten, çıkışları bobin 0–7'ye yazacak biçimde eşleyin.
2. `world.load {example: "hydraulic-press"}`, sonra
   `modbus.client {plc: "<dünyadaki PLC>", host: "<PLC'nin IP'si>", port: 502, unit: 1, period_ms: 20}`.
3. `sim.step {duration: 30}`; pres çevrimlerini tamamlamalı.
4. `modbus.client_status`: istek sayısı, zaman aşımları, son gidiş-dönüş; `plc.get` ile adım değişkeni.
5. Ağ kablosu çekilip takılınca olaylarda bağlantı kaybı ve dönüşü görünmeli.

| Ölçüm | Beklenen | PLC'de ölçülen |
|---|---|---|
| Gidiş-dönüş (yerel ağ) | 1–10 ms | ölçülecek |
| Zaman aşımı 5 dakikada | 0 | ölçülecek |
| 30 s'deki pres çevrimi | dünyadaki PLC'nin kendi programıyla aynı | ölçülecek |

## Rapor şablonu

```
### <Kart ya da PLC> — <tarih>

Donanım: <kart/PLC, firmware ya da program sürümü, bağlantı (USB, ağ)>
Dünya: <şablon ya da dosya, commit>

| Ölçüm | Beklenen | Ölçülen | Uyuyor mu |
|---|---|---|---|
| Gidiş-dönüş | <…> | <…> | <…> |
| Hata/kayıp | <…> | <…> | <…> |
| Davranış (çizgide kalma, pres çevrimi) | <…> | <…> | <…> |

hil.status / modbus.client_status çıktısı: <yapıştırın>
Not: <gözlem>
```
