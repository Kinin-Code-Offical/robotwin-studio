# Çipin besleme sınırı

26.12.2026

## Bugün

- Kartın çipi beslemesine bağlı bir dirençtir. Uno'nun 5V pinine 12 V verilince regülatörü ve sigortası etkilenir, ATmega328P 12 V'ta programını sürdürür.
- Arıza tespiti kartta neyin bozulduğunu kendi iç adıyla söyler: “U1 (F1)”.

## Veri sayfaları

Besleme ile toprak arasındaki mutlak en yüksek gerilim:

| Çip | Sınır |
|---|---|
| ATmega328P | 6,0 V |
| ESP32 | 3,6 V |
| RP2040 (IOVDD) | 3,63 V |
| STM32F103, STM32F401 (VDD − VSS) | 4,0 V |

## Karar

1. **Çip beslemesinin üstünde bir yüktür ve sınırını bilir** (`ChipLoad`). ESP32'nin çipi de aynı türdendir.
2. **Sınır aşılınca arıza tespiti söyler.** 3,3 V, 3,6 V'luk sınıra doğası gereği yakındır; pay azaldı uyarısı verilmez.
3. **Sınırın 1,15 katı 1 ms sürerse çip delinir** ve kısa devreye yakın bir direnç olur (`chip_overvoltage`).
4. **Yanan çipin programı durur**: devrede, araçta ve dünyada aynı. Onarım yeni bir çip takar, program baştan başlar.
5. **Arıza tespiti kartın parçasını adıyla söyler**: mikrodenetleyici, 5 V regülatörü, 3,3 V regülatörü, USB sigortası, USB diyodu, D13 pini.
6. **`sim.status`** her kartın çipi için `power` der: `on`, `off`, `burnt`.

## Sınırlar

- 1,15 kat, 1 ms ve yanan çipten kalan 10 Ω hiçbir veri sayfasında yoktur; kabuldür.
- Sınırın az üstünde kalan çip yıpranmaz.
- Düşük beslemede çipin hangi komutu yanlış yürüteceği modellenmez; eşiğin altında program durur.

## Doğrulama

`ChipSupplyTests`: beş gerilim, kısa darbe, sekiz kartın sınırı, üç ortamda yanma ve onarım.
