# Çizim şeridi: hızlı kipte çizimin beklemeleri (`cizim-serit`)

Durum: yazıldı (25 Aralık 2026). Windows'ta, çizimin kendi sürecinde geçerlidir; Linux'ta yalnız ikinci bölüm geçerlidir.

## Ölçüm

Hızlı kipteki ESP32, Pico ve STM32 kartlarında en pahalı kalem çizimin kendisi değil, onu beklemekti. Dört pervaneli
örnekte bir dilimin (`RunUntil`) süresi ortalama 87 µs, aynı bölümden geçen düz bir soru-yanıt 2–7 µs. Aradaki fark iki
şeyden geliyordu:

- Çizimin her görevi bir işletim sistemi iş parçacığıydı; sıra birinden ötekine koşul değişkeniyle geçiyordu. Her geçiş
  uyanan bir iş parçacığı demekti: boş bir bilgisayarda 5–10 µs, dolu olanda milisaniyeler.
- `delay` içindeki çizime de her dilimde soruluyordu.

## Bir iş parçacığı, çok görev (`cizim-lif`)

Çizimin sürecinde görevler aynı iş parçacığının lifleridir (Windows fiber): sırayı alan görevin yığınına geçilir, çekirdeğe
girilmez. Sıra ve saat kuralları değişmez; sonuç eski düzenle bit bit aynıdır.

- **İstisnalar.** C++ çalışma ortamı "şu an yakalanan istisna"yı iş parçacığında tutar; her geçişte görevin kendi değeri
  saklanıp geri konur (`os::Handling`).
- **Takılan görev.** Yongada bekçi, burada bilgisayarın saati: ayrı bir iş parçacığı 50 ms'de bir bakar. Süresini aşan görev
  durdurulur, sıra ondan alınır; kart, bekçinin sözüyle yeniden başlar.
- **Çökme ve taşan yığın.** Her lifin girişinde aynı yakalama vardır; 1 MB'lik yığın kendi koruma sayfasıyla gelir.
- **`thread_local`.** Böyle bir değişkeni olan çizim (nesne dosyasında `.tls$` bölümü) eski düzende kalır: her göreve kendi iş
  parçacığı.
- Uygulamanın kendi sürecinde çalışan çizim ve Linux'taki derleme eski düzendedir.

## Boş dilim (`bos-dilim`)

Bir dilimin yanıtı, çizimin en erken ne zaman çalışacağını da söyler (`rw_next_due`): görevlerin uyanma anlarının,
zamanlayıcıların ve bekleyen işlerin en erkeni. O andan önce biten dilimler sorulmaz. Araya bir şey girerse (pin değişimi, seri
bayt, radyo, ayar) söz geçersizdir ve sonraki dilim sorulur. Atlanan dilimlerin sonu, çizim yeniden çalışmadan önce ona
bildirilir (`rw_skipped`), saatin gördüğü değerler değişmez. Darbe sayacı, PIO ve seviye kesmesi olan çizimde söz verilmez.

## Kazanç

Bir benzetim saniyesinin duvar süresi (ms), işlemcileri tümüyle dolu bir bilgisayarda, iki sürüm aynı anda:

| Dünya | Önce | Sonra | İşlemci süresi, önce → sonra |
|---|---|---|---|
| `esp32-quad` | 3465 | 751 | 1125 → 656 |
| `motor-glider` | 781 | 351 | 547 → 422 |
| `ps5-car` | 502 | 222 | 336 → 281 |
| `trafik-isigi` | 298 | 162 | 188 → 180 |
| `esp32-espnow` | 291 | 172 | 258 → 188 |

50 ms'de bir uyanan bir çizimde 10.000 dilimin 9885'i sorulmaz.

## Sınama

`SketchTaskTests`: üç görev, kuyruk, semafor, zamanlayıcı ve beklemeyi aşan istisnalar eski düzenle aynı metni aynı mikrosaniyede
yazar; `thread_local` her görevin kendisinindir; takılan görev, boş adrese yazma ve okuma, sıfıra bölme ve sonsuz yığın kartı
yeniden başlatır. On yedi hazır dünyada seri çıktı, konumlar ve gerilimler iki sürümde aynıdır.

## Kalan

- Linux'ta lifler (`ucontext`).
- I2C aktarımının baytları tek soru-yanıtta.
