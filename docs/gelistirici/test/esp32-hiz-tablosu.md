# ESP32 hız tablosu: gerçek firmware ve gerçek kart

Yol haritasında: `d8-2`. Hızlı mod ve donanım uyumlu mod hızının gerçek bir ESP-IDF ya da Arduino-ESP32 projesinin firmware'iyle
ölçülmesi ve aynı firmware'in gerçek yongada geçen süresiyle karşılaştırılması için adımlar ve rapor şablonu. Yazılım tarafı:
emülatör gerçek yonga için derlenmiş `.elf`'i değiştirmeden açar (`firmware.set {board, path}`), `--esp32-compare` yerleşik
çizimleri iki modda ölçer. Kartla yapılan ölçüm kullanıcı yaptığında bu sayfaya eklenir.

## Gereken

- Bir ESP32 geliştirme kartı (ESP32-DevKitC ya da ESP32-DEVKIT-V1), USB kablosu.
- Arduino-ESP32 3.3 ya da ESP-IDF 5.x; ölçülecek proje (yoğun hesaplı bir döngüsü olan gerçek bir proje: filtre, PID, FFT,
  sıkıştırma, protokol ayrıştırma).

## Adımlar

1. Projede ölçülecek işi `esp_timer_get_time()` ile sarın ve süresini Serial'e yazın (`T,<ad>,<mikrosaniye>` satırları);
   işi 100 kez tekrarlayın.
2. Projeyi gerçek yonga için derleyin, karta yükleyin, seri çıktıyı `kart.log` olarak kaydedin.
3. Aynı `.elf`'i emülatörde koşturun:
   - `world.load {path: "<projenin dünyası>"}`
   - `firmware.set {board: "<kart>", path: "<proje>/build/<ad>.elf"}`
   - `sim.step {duration: 10}`, sonra `serial.read` ile aynı `T,…` satırlarını alın (`emulator.log`).
4. Hızlı modda da koşturun (kartın çalışma modu *Hızlı simülasyon*): Arduino çizimi kaynaktan derlenir.
5. Her mod için bir duvar saati ölçümü: `sim.profile` ile simülasyon saniyesi başına geçen gerçek süre.

## Rapor şablonu

```
### <Projenin adı> — <tarih>, <kart>, <araç zinciri ve sürümü>

| İş | Kartta (µs) | Donanım uyumlu modda, simülasyon saatiyle (µs) | Fark % | Hızlı modda, simülasyon saatiyle (µs) |
|---|---|---|---|---|
| <ör. 1024 noktalık FFT> | <…> | <…> | <…> | <…> |

| Mod | Simülasyon saniyesi başına gerçek süre | Gerçek zamana göre |
|---|---|---|
| Donanım uyumlu | <s> | <kat> |
| Hızlı | <s> | <kat> |

Seri çıktılar aynı mı: <evet/hayır; farklıysa ilk farklı satır>
Not: <sapmanın olası nedeni: önbellek, flaş bekleme, kesmeler>
```
