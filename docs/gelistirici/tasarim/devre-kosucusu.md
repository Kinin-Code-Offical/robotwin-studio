# Devre ve Montaj sayfaları API'nin koşucusuyla (`per-surec`)

Durum: yapıldı (25 Aralık 2026). Yol haritası maddesi: `per-surec` (0.16).

## Önce

Dünya sayfasının koşusu 23 Aralık'tan beri API'nin, Python'un, analizlerin ve kayıtların kullandığı `WorldRunner`; pencere yalnız
duvar saatini, çizimi, günlüğü ve elleri ekliyor. Devre ve Montaj sayfalarının koşusu (`Simulation/SimulationSession.cs`) ise kendi
kopyasıydı: devreyi kendi derliyor, kartları, I²C/SPI aygıtlarını, LED şeritlerini, aracın mekaniğini ve algılayıcılarını kendi
bağlıyor, dilimleri kendi atıyor. Çekirdekte aynı işi `CircuitRunner` ve `VehicleRunner` yapıyor. İki kopya şurada ayrılıyordu:

| Konu | Sayfa | API |
|---|---|---|
| Derlemesi olmayan Uno/Nano çizimi | sessizce boşta | derlenir, olmazsa nedeni söylenir |
| Uno/Nano saatinin kristali ve sıcaklığı | yok | var |
| İvmeölçer, uzaklık algılayıcısı, uçuş denetçisi gürültüsünün tohumu | parçanın varsayılanı | koşunun tohumu |
| Dosyası bulunmayan yazılım | dosya hatası | hangi dosyanın nerede arandığı |
| ESP32 yazılımının rasgele sayıları | varsayılan | koşunun tohumu |
| Mekaniğin ağır arızasında duraklama ("Arızada duraklat") | duraklamaz | olay olarak gelir |
| Hızlı kip | yok | var |
| Ortam sıcaklığı | ayarlardaki | devrede verilen, araçta her zaman 25 °C |

Araca pusula ve GPS eklenince ([arac-pusula]) aynı iş iki yere yazıldı; barometre ve yerçekimi düzeltmesi ([arac-algi]) bir yerde
unutulmuştu. Çekirdeğe gelecek her yenilik (osiloskop API'si, çalışma sırasında ölçülen hız) aynı yolu iki kez yürür.

## Karar

`SimulationSession` bir `SimRunner`ın istemcisi olur: montajı olan projede `VehicleRunner`, olmayanda `CircuitRunner`. Sayfaların
kullandığı üyeler (`Compiled`, `Simulator`, `Mechanics`, `Firmware`, `Esp32Boards`, `I2cDeviceOf`, problar, osiloskop, multimetre)
yerinde kalır, koşucudan okur.

Koşucuya eklenenler, hepsi API'den gelen koşuyu değiştirmeyen seçenekler:

- `RunnerOptions.AmbientC`: belgede yazmıyorsa odanın sıcaklığı (varsayılan 25 °C); araçta da geçerli. API'de `sim.load` aracın
  `ambient`ini bununla alır.
- `RunnerOptions.Instruments`: çözücü başlamadan önce devreye eklenenler (sayfanın multimetresi ve osiloskop problarının yükü).
- `SimRunner.Substepped`: çözücünün kabul ettiği her adım; sayfanın probları burada örneklenir. Bölünmüş devrede (dünya) yok.

Pencerede kalanlar: duvar saati ve simülasyon iş parçacığı, günlük, sesler, yanma animasyonu, zorlanma özeti, izlenen yol, problar,
hata ayıklayıcı. Kart yazılımlarının derlenmesi (`FastBuild`, `ChipBuild`, eksik derlemenin söylenmesi) dünya oturumuyla ortak bir
yere alınır.

**Dilim.** Tam hızda sayfa da yalnız bütün dilimleri koşar, kalanı saate borç kalır: koşu, saatin ve karelerin nasıl düştüğünden
bağımsızdır ve başsız koşunun aynısıdır. Ağır çekimde (1 ms'lik dilim gözle görülür bir beklemeyken) dilim bölünür, bugünkü gibi:
`min(dilim, max(10 µs, hız × 1 ms))`.

**Mekanik kurulamazsa** bugün günlük söyler ve devre tek başına koşar; öyle kalır (`CircuitRunner`a dönülür).

**Derleme.** Çalıştır'a basınca derlenmemiş çizimler pencere kilitlenmeden önce derlenir, Dünya sayfasındaki gibi durum
çubuğunda yazar; sonra koşu kurulur.

## Sınama

`--run-parity` devreleri ve araçları da koşar: bütün devre örnekleri ve üç araç, bir kez sayfanın oturumuyla, bir kez koşucuyla;
düğüm gerilimleri, aygıt sinyalleri, kartların işlemcileri ve yazdıkları, aracın gövdeleri son bitine kadar aynı olmalı.

## Sonuç

- 15 hazır devre ve üç araç, 2 s: sayfanın oturumu (düzensiz parçalarla) ile koşucu (eşit parçalarla) son bitine kadar aynı.
- `--run-parity --parity-only duraklar`: devrede kesme noktası, "Arızada duraklat", kurulamayan devre ve ağır çekim, elle ve simülasyon
  iş parçacığında.
- `SimulationSession` 1811 satırdan 1409 satıra indi; kart, veri yolu, LED şeridi ve araç algılayıcısı kurulumu yalnız çekirdekte.
- Kalan: Devre sayfasında hızlı kip (koşucuda var, sayfada düğmesi yok).
