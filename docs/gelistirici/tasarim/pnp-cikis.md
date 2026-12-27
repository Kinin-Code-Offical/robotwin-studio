# 24 V çıkışlar: PNP, akım sınırı ve ısıl kapanma

27.12.2026

## Bugün

- PLC'nin, uzak G/Ç modülünün, silindirlerin, ünitelerin ve sensörlerin 24 V çıkışları 1 Ω'la 24 V'a, kapalıyken 1 Ω'la GND'ye bağlıdır.
- Bir girişe bağlanan iki sensör çıkışından biri yüksek, öteki düşükken aralarından 8 A geçer ve ikisi de 2 ms'de yanar. Gerçekte bu bağlantı yaygındır (VEYA) ve hiçbir şey olmaz.
- GND'ye değen çıkıştan 16 A geçer, çıkış 1 ms'de kalıcı olarak yanar.
- Bobin kapanırken akımı 1 Ω üzerinden döner, yavaş söner.
- Uzak G/Ç modülünün 0–10 V analog çıkışı GND'ye değince 1 A verir.

## Veri sayfaları

- ST VNI8200XP (DS11044, sekiz kanallı 0,5 A yüksek taraf anahtarı): 0,11 Ω; kısa devrede 1,1 A (0,7–1,7); 180 °C'de kapanır, 160 °C'de açılır; bobin kapanırken çıkış besleme − 50 V'ta tutulur; kapalıyken en çok 2 µA verir, boşta en çok 1 V gösterir; şekil 18, yalnız kendi bakırıyla 58 K/W.
- Siemens S7-1500 DQ 32x24VDC/0.5A ST (A5E03485060-AD): 0,5 A, “electronic clocking” ile kısa devre koruması (eşik 1 A), 0,5 A'de en az L+ − 0,8 V, L+ − 53 V'a sınırlama, 5 W lamba, iki çıkış mantık için koşut bağlanabilir.
- Siemens S7-1500 AQ 4xU/I ST (A5E03484696): gerilim çıkışı kısa devrede en çok 24 mA verir, yük en az 1 kΩ olmalıdır.

## Karar

1. **24 V çıkış yalnız akım verir** (`HighSide`): açıkken 1 Ω ile beslemeye bağlıdır, kapalıyken boştadır (2 µS ile GND'ye).
2. **Akım 1,1 A'de tutulur.** Sınırdayken anahtarın üstünde kalan gerilim onu ısıtır.
3. **180 °C'de kapanır, 160 °C'ye soğuyunca yeniden dener.** Isı yolu sayfanın eğrisidir: 5,2 K/W (4,3 ms), 7,3 K/W (76 ms), 15,2 K/W (5,5 s) ve gövde 30,8 K/W (1,84 J/K); eğriden en çok %9 ayrılır.
4. **Bobin 50 V'ta söner**: çıkış beslemenin 50 V altına iner, bobinin enerjisi anahtarda ısı olur.
5. **Dışarıdan verilen gerilim** beslemeyi 0,7 V geçince gövde diyodundan geri akar; 250 °C'de çıkış yanar.
6. **Olay ve tanı**: `output_off`, `output_on`, `OUTPUT_OFF`. 0,5 A'i aşan sürekli akım da söylenir.
7. **5 V çıkışlar** (kol, konveyör, ışık perdesi ve modülün seri ucu) iki yönlü sürücü olarak kalır: mikrodenetleyici girişine göredir.
8. **Analog çıkış** iki yönde de 24 mA'de tutulur; bundan fazlasını isteyen yükte gerilimi düşer.

## Sınırlar

- Her çıkış kendi ısı yolundadır; komşu kanalın ısısı ve kılıfın 130 °C'deki ortak kapanması yoktur.
- 24 V beslemenin kendisi sınırsızdır: modüllerin besleme ucu yoktur, grup başına 4 A sınırı gözetilmez.
- Analog çıkışın ayrı bir kısa devre tanısı yoktur; 10 mA'i aşan sürekli akım söylenir.

## Doğrulama

- `PnpOutputTests`: iki çıkış bir girişte, kısa devrede akım, kapanma süresi eğriye karşı, aralıklı deneme ve düzelme, bobinin sönme süresi kapalı formüle karşı, boş çıkış, geri akan akım, enerji defteri, tanı, analog çıkışın yük eğrisi.
