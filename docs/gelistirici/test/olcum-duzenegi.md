# Kendi ölçümlerimizle karşılaştırma

Yol haritasında: `d19-3`. Simülasyonu masadaki bir ölçümle karşılaştırmak için düzenek, adımlar ve rapor şablonu. Yazılım
tarafı hazır: ölçülen kayıt (CSV, bag ya da seri günlük) `analysis.overlay` ile simülasyonun kanalının üstüne çizilir ve
sapması (RMS, ortalama sapma, en büyük fark) raporlanır; `analysis.calibrate` bilinmeyen bir katsayıyı (ısı taşınım katsayısı,
temas direnci) kayda en iyi uyan değere getirir ve belirsizliğini verir. Ölçümler kullanıcı yaptığında bu sayfaya ve
`12-dogrulama.md`'ye eklenir.

## Ortak adımlar

1. Ölçümü CSV olarak kaydedin: ilk sütun `time` (s), sonra her ölçülen büyüklük bir sütun (birimleri sütun adında:
   `motor_c`, `current_a`). Seri günlük ve ROS bag de olur (`analysis.compare` nasıl okuyorsa).
2. Aynı düzeneği dünyada kurun (ölçüler, malzemeler, ortam sıcaklığı), dosyayı kaydedin.
3. Başsız sunucuda:
   - `world.load {path: "duzenek.rwworld"}`
   - `analysis.run {seconds: <kaydın süresi>, thermal: true}`
   - `analysis.channels` ile karşılaştırılacak kanalın adını bulun.
   - `analysis.overlay {channel: "<kanal>", measured: {path: "olcum.csv", column: "<sütun>"}, runs: 10, path: "karsilastirma.svg"}`
   - Bilinmeyen katsayı varsa: `analysis.calibrate {recording: {path: "olcum.csv"}, channels: {"<sütun>": "<kanal>"}, params: [{target: "<nesne>.<ayar>", min: …, max: …}], out: "kalibrasyon.md"}`
4. Sonucu aşağıdaki şablonla rapora yazın; grafiği (`karsilastirma.svg`) yanına koyun.

## 1. Motor ısınması

- **Düzenek:** küçük bir DC motor (ör. 130 boyu ya da N20), sabit gerilimli güç kaynağı, gövdesine kaptonla yapıştırılmış bir
  termokupl ya da NTC, akım ölçer. Mil yüksüz ya da bilinen bir frenle (sürtünme diski) yüklü.
- **Ölçüm:** 10 dakika boyunca saniyede bir gövde sıcaklığı ve akım; oda sıcaklığı başta ve sonda.
- **Dünyada:** aynı motor parçası, aynı gerilim ve yük, ortam sıcaklığı ölçülen.
- **Karşılaştırılan:** gövde sıcaklığının eğrisi ve kararlı değeri; akım. Taşınım katsayısı bilinmiyorsa `analysis.calibrate`
  ile bulunur, sonra ikinci bir gerilimde kalibrasyonsuz karşılaştırılır.

## 2. Konnektörün ısınması

- **Düzenek:** bir konnektör çifti (ör. XT30 ya da 2,54 mm başlık), elektronik yük ya da güç direnci, bilinen akım (1–5 A),
  konnektörün gövdesinde termokupl, konnektörün iki ucu arasında milivoltmetre (temas direnci = gerilim düşümü / akım).
- **Ölçüm:** her akım basamağında 5 dakika: sıcaklık ve gerilim düşümü.
- **Dünyada:** aynı kablo kesitleri ve konnektör; akım basamakları.
- **Karşılaştırılan:** temas direnci (ölçülen gerilim düşümünden) ve kararlı sıcaklık artışı her basamakta.

## 3. Kâğıdın düşmesi

- **Düzenek:** A4 (80 g/m²) kâğıt, 1,5 m yükseklik, arkada ölçekli bir pano, saniyede en az 60 kare çeken bir telefon.
- **Ölçüm:** üç bırakış açısıyla (0°, 12°, 30°) beşer bırakış: iniş süresi ve en büyük sallanma açısı (videodan kare kare).
- **Dünyada:** `12-dogrulama.md`'deki `bench.paper-drop` sahnesi aynı açılarla.
- **Karşılaştırılan:** iniş süresinin ortalaması ve dağılımı, sallanma açısı; simülasyonun `runs` bandının ölçümü kapsayıp
  kapsamadığı (`band.measured_inside`).

## Rapor şablonu

```
### <Ölçümün adı> — <tarih>

Düzenek: <parçalar, ölçüm aletleri ve doğrulukları, ortam sıcaklığı>
Kayıt: <dosya adı, süre, örnekleme>
Dünya: <dosya adı ve commit>

| Büyüklük | Ölçülen | Simülasyon | Fark | Fark % | Kabul |
|---|---|---|---|---|---|
| <ör. kararlı gövde sıcaklığı> | <°C> | <°C> | <K> | <%> | <±%> |

analysis.overlay: rms <…>, bias <…>, max_abs <…>; band içinde: <evet/hayır>
Kalibre edilen: <katsayı = değer ± σ> (varsa)
Not: <sapmanın olası nedeni>
```
