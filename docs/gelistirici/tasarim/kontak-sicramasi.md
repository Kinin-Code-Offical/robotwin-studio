# Kontak sıçraması

26.12.2026

## Bugün

- Düğme, anahtar, sınır anahtarı ve röle kontağı bir anda ve bir kez değişir. Kesmeyle düğme sayan bir kod benzetimde doğru sayar, gerçek kartta bir basışı birkaç kez sayar.
- Öğrenme yolunun ikinci düzeyi “düğmenin sıçramasını yazılımda giderin ve osiloskopta görün” der; görülecek sıçrama yoktur.

## Ölçümler

- J. Ganssle, *A Guide to Debouncing*: 18 anahtar, her biri 300 kez. İki aykırı örnek dışında ortalama 1,56 ms, en çok 6,2 ms. Yedi anahtar kapanırken belirgin uzun sıçrar; çoğunun açılıştaki sıçraması çoğu kez 1 µs'nin altındadır, bir sonraki basışta yüzlerce µs olabilir. Bir mikro anahtar 1,18 ms'yi hiç geçmez; bir basışında 12–86 µs süren 7 açık ve 6–95 µs süren 7 kapalı aralık sayılmıştır. 3 A'lik röle kapanırken 0,41–1,08 ms, bırakırken 2,3–2,9 ms sıçrar. Aynı anahtarın iki basışı birbirine benzemez.
- Omron B3F düğmesinin veri sayfası: en çok 5 ms. Dilcikli (reed) ORD324'ünki: en çok 0,3 ms.

## Karar

1. **Sıçrayan şey hareketli kontaktır.** Yayıyla sabit kontağa çarpar, geri seker, yeniden çarpar. Her sekişin süresi bir öncekinin çarpışmanın geri verdiği kadarıdır (0,5–0,85), arada kontaklar değer. Sekiş ilkinin %4'ünden kısalınca kontak oturur.
2. **Parçanın değeri ortalama süredir**: `bounce` (s). Düğme ve anahtar 1,5 ms, mikro anahtar 0,6 ms, dilcikli (reed) anahtar 0,1 ms, makaralı ve dilli anahtar, acil durdurma, emniyet rölesi ve röle 1 ms. 0 verilen kontak temiz değişir.
3. **Her işletme ayrıdır.** Vuruş hızı (sürenin 0,4–2,2 katı) ve her çarpışmanın geri verdiği, parçanın adından ve kaçıncı işletme olduğundan çekilir: aynı koşu yine aynı sıçrar.
4. **Açılırken** kontak yarı yarıya temiz ayrılır; öbür yarısında kapanıştakinin tersi olur, yarı sürede: değişler kısalır, aralıklar uzar.
5. **Rölenin NC kontağı 2,6 kat uzun sıçrar**: onu bobin değil, yay kapatır.
6. **Her değiş ve ayrılış gerçek bir kontaktır.** Yük taşıyorsa ark çizer, kontak aşınır; bobinin gerilim sivrisi oradan geçer. Arkın gerilimi ölçülmüş eğrilerdendir (`ArcColumn`).
7. **`Closed` elin ya da bobinin istediğidir**, `Touching` kontağın o andaki hâli. Uygulama ve API birinciyi, `CLOSED` sinyali ikinciyi söyler.
8. Koşu başlamadan verilen hâl ve DC çözümü sıçramaz.
9. **Rölenin ortak kontağı bir aradan ötekine uçar** ([role-gecis]): bıraktığından ayrılır, aralığı (0,7 mm) açılış hızıyla (0,5 m/s) geçer, 1,4 ms boyunca ikisine de değmez. Üreticiler çekme süresini NO'nun, bırakma süresini NC'nin ilk değişine kadar sayar; onun için çalışma süresinin sonu varıştır, ayrılış o kadar öncedir. Bobin yolda vazgeçerse kontak geldiği yere, uçtuğu kadar sürede döner.

## Sınırlar

- Kontağın kayarak ve kirle değmesi (birkaç ohm'luk ara değerler) yoktur; değen kontak hemen kendi direncindedir.
- Otomatik sigortanın ve kaçak akım rölesinin kontakları sıçramaz: arkları da modelde yoktur.
- Büyük bir kapanış akımı kontağı kaynatmaz (yapıştırmaz).
- PLC'nin girişinde süzgeç yoktur; taraması sıçramadan uzun olduğu için bir basışı yine bir kez görür.

## Doğrulama

- 16 düğme, 300'er basış: ortalama süre verilenin %3'ü içinde, en uzunu 6,2 ms'nin altında, aralıklar µs–yüzlerce µs.
- Çekme dirençli girişte bir basış birkaç düşen kenar verir; 10 kΩ ve 1 µF'lik süzgeç tek kenar bırakır.
- Aynı koşu iki kez, aynı kenarlar aynı anda. Kaydedilip geri yüklenen koşu da.
- Rölede önce NC açılır, 1,4 ms sonra NO kapanır; bırakırken tersi. Çalışma süresinin sonu NO'nun ilk değişidir. Dışa yazılan SPICE dosyasını ngspice-47 çözdü: çekerken 1,400 ms, bırakırken 1,414 ms.
- 0 verilen kontak bugünkü gibi temizdir; sıçrama bitince akım ve gerilim temiz kontağınkidir.
