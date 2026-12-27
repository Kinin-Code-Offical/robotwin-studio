# Bilgisayarın USB portu

27.12.2026

## Bugün

- Kartların USB'si 0,1–0,2 Ω arkasında sınırsız 5 V'luk bir kaynaktır. Pico'nun VBUS pini toprağa değince 19 A, Nucleo'nun U5V pini değince 71 A akar; arıza tespiti ikisinde de susar.
- Uno ve Nano'yu kendi sigortaları korur; ESP32, Pico, Nucleo ve Blue Pill'de sigorta yoktur.
- “USB 5 V” kaynağı da sınırsızdır.
- Arıza tespitinin kısa devre kuralı kartların yalnız 5V pinine bakar.

## Kaynaklar

- TI TPS2041B (0,5 A'lik USB güç anahtarı): kısa devrede sabit 1 A verir (0,75–1,25 A), aşırı akımı 8 ms sonra bildirir (4–15 ms). Bilgisayarlar ve kendinden beslemeli hub'lar portlarını böyle korumak zorundadır.
- Linux 6.6'nın hub sürücüsü (`port_event`): aşırı akım bildirilince 100 ms bekler, sonra portun gücünü yeniden açar.

## Karar

1. **Port bir güç anahtarıdır** (`UsbPort`): 1 A'e kadar bugünkü 5 V ve direnç, yük daha fazlasını isteyince sabit 1 A.
2. **8 ms kesintisiz sınırda kalan port kapanır**, 100 ms sonra yeniden açılır. Kısa devre duruyorsa yine kapanır.
3. **Akım geri de akar**: 5V pinine daha yüksek bir gerilim verilirse bugünkü gibi porta gider.
4. **Kartın gücü portun payıdır**: anahtarın ısısı bilgisayardadır, karta yazılmaz.
5. **Olay ve tanı**: `usb_port_off`, `USB_PORT_OFF`. Kendi sigortası olmayan kartta 0,5 A'i aşan sürekli akım da söylenir.
6. **“USB 5 V” kaynağının akım sınırı 1 A'dir**; aynı ayar bütün sabit kaynaklarda vardır, boşken (0) sınır yoktur.
7. **USB-C şarjlı piller** bilgisayar portundan değil şarj aletinden beslenir; onların kaynağı değişmez.
8. **`SUPPLY_SHORT`** kartın 5V, 3V3, VBUS, VSYS ve U5V pinlerinin hepsine bakar.

## Sınırlar

- USB 3 portları ve şarj aletleri daha çok verir; sınır kartlarda değiştirilemez.
- Anahtarın ısınıp kendini kapatması yoktur: port ondan önce kapanır.
- Windows aşırı akımdan sonra portu kapalı tutabilir; burada Linux'un davranışı vardır.

## Doğrulama

- `UsbPortTests`: altı kartta kısa devre, sınırın iki yanındaki yükler, kısa darbeler, büyük kondansatör, kapanma ve açılma süreleri, geri akan akım, olay ve tanı; pinlerin toprağa bağlanması.
