# Sakin adım: hiçbir şey değişmiyorken 1 ms alt adım (`sakin-adim`)

Durum: yazıldı (25 Aralık 2026). Hassas kipte kapalıdır, çünkü yer hatasını iki katına yaklaştırır; hızlı kip onu kendiliğinden açar, hassas kipte `sim.mode` `longer_steps` ile açılır.

## Ölçüm

Dört tekerli, dişlileri ve direksiyonu olan 1 kg'lık araba, yalnız katı cisimler, 16 rastgele sürüş (hız 120–280 rad/s,
direksiyon ±0,35 rad), iş parçacığının çevrimi (milyon / benzetim s). Hata: 0,0625 ms'lik koşuya göre yer farkı / gidilen yol,
ortanca / onda dokuz (mm/m).

| Evre | 0,5 ms (bugün) | Hep 1 ms | Sakinken 1 ms (4 adım bekleyerek) | Sakin adımların payı |
|---|---|---|---|---|
| Kalkış | 860; 1,28 / 1,33 | 416; 2,44 / 2,50 | 408; 2,51 / 2,56 | %99 |
| Düz yol | 864; 0,57 / 0,59 | 424; 1,08 / 1,10 | 424; 1,11 / 1,13 | %98 |
| Viraj | 1469; 0,92 / 1,37 | 828; 1,75 / **4,96** | 1022; 1,39 / 1,88 | %68 |
| Duruş | 1431; 1,24 / 1,77 | 786; 2,89 / **5,64** | 1050; 2,39 / 3,41 | %60 |
| Duran | 1319; 1,18 / 1,82 | 718; 3,09 / **5,90** | 865; 2,36 / 3,37 | %77 |

- Denetimsiz üst sınır: düz yolda ×0,49, virajda ×0,56, duruşta ×0,55. Sakinken 1 ms: ×0,49, ×0,70, ×0,73.
- Hep 1 ms bazı arabalarda virajda ters teper: alt adım başına tur 25'in altından 90–111'e çıkar (`SteeredCarTests`, 1 kg).
- Düz yoldaki hata yarım adımlık zaman kaymasıdır: hız adımın sonunda, yer o hızla alınır, yer ½·h·Δv ileride kalır (0,25 ms
  yerine 0,5 ms). Dünyanın 1 ms'lik adımından küçük.
- Varsayılanı 1 ms yapılmış motorla kıyas dünyaları (11), `ApiAccuracy`, sürtünme, yığın, sarkaç sınamalarının hepsi geçiyor
  (167'de 162; kalanlar iş sayısı ve sıkışmış parça sınamaları).

Uygulamadaki arabada (25 kablo, kart yazılımı ve devresi açık) sürerken katı cisimler saniye başına 480–550 ms tutuyor; devre ile yazılım
390 ms, kablolar 230 ms (devreyle aynı anda). Yolun yarısı katı cisimlerin adımıdır.

## Neyi değiştirir

Bugün 1 ms'lik dünya adımı her ada için en az iki alt adımdır. Sakin bir ada bir alt adım atar. Hareket bit bit aynı kalmaz;
altın izler değişir. Bu yüzden önce kapalı duran bir seçenek olarak girer; varsayılan olması ayrı bir karardır.

## Sakin ne demek

Bir ada (birbirine değen ya da bağlı cisimler), son 4 adımın hepsinde şunlar olduysa sakindir:

1. Temasları aynı temaslar, itenler aynı itenler.
2. Tutan sürtünme tutuyor, kayan kayıyor (sınırının 0,999'u).
3. Zincirin çözümü her geçişte tek turda bitti.
4. Eklem durdurucusu, akma, kopma ya da tutma başlamadı, bitmedi.
5. Cisimlerin hiçbirinin kendi sınırı (dönme, esneme, çift itişi, ağır yük, ince ve hızlı cisim) 1 ms'nin altında değil.
6. Dışarıdan gelen değişmedi: sürücünün hedefi, kuvvet ve tork bir önceki adımınkinden %10'dan az ayrı.

Biri bozulursa sonraki adım 0,5 ms'dir. Olayın kendisi 1 ms'de çözülür: temas adımdan önce aranıyor ve sıçrama yaklaşma hızından
geldiği için bu beklenen bir kayıp değil, ama ölçülecek (aşağıda 3. yargı).

## Yaylar aynı kalmalı

Temas yayı 480 Hz, eklem yayı 240 Hz; ikisi de bugün 0,25/h ile sınırlı. 1 ms'de bu 250 Hz demek: temas 3,7 kat yumuşar, duran
parça her geçişte 1,1 µm yerine 4 µm batar ve geçişte zıplar. Sınır 0,5/h olursa iki adımda da aynı yaydır ve duran parça
yerinden oynamaz. Yaylar örtük çözüldüğü için bu kararlı. (Viraj hatası da 0,25/h'de daha büyük: tek koşuda 11,7 yerine 7,0 mm.)

## Nerede

- `PhysicsScene.Adaptive.cs` cisim başına alt adım sınırını, `PhysicsScene.MultiRate.cs` adaların kendi alt adımını zaten taşıyor.
  Sakin ada oraya bir sınır olarak girer (`HeldToFixed`'in 0,5 ms'de tuttuğu değen ve bağlı cisimler için 1 ms).
- Sayaç ve imza duruma aittir: denetim noktasıyla kaydedilir ve geri yüklenir, yoksa geri yüklenen koşu ayrılır.
- Karar yalnız durumdan çıkar, saatten değil: aynı dünya her makinede aynı koşar.

## Yargı

1. Kıyas dünyaları, `ApiAccuracy`, enerji ve momentum defterleri iki kipte de aynı sınırlarda.
2. Duran yığın, araba, sıkışmış parça: geçişte yer değişimi 0,1 µm altında.
3. Rastgele düşen kutu, top, silindir: sıçrama yüksekliği ve duruş yeri, 0,5 ms koşusunun kendi hatası kadar (0,0625 ms'ye göre).
4. Rastgele 24 sürüş: hatanın onda dokuzu 0,5 ms'dekinin iki katını geçmez, en kötü 10 ms'de iş artmaz.
5. Kaydet, geri yükle, yinele: bit bit aynı.
6. Duvar saati: araba dünyası, fabrika hücresi, servo kol; duruş ve kalkış iki kez.

## Dilimler

1. Yay sınırı 0,5/h (tek başına 0,5 ms koşularını değiştirmez: 480 < 500).
2. Sakinlik imzası ve sayacı, yalnız okunur (kaç adım sakin: tanı sayacı).
3. Seçenek: sakin ada 1 ms. Yargının hepsi.
4. Yargının hepsi geçince varsayılan açık; altın izler ve doğrulama tabloları aynı değişiklikte yenilenir.

## Bütün arabada ölçüm

Devresi, yazılımı ve kabloları olan araba (25 Aralık 2026, başlıksız, dört çekirdek, duvar ms / benzetim s; dört sürüş evresinin
ortalaması, kipler sırayla koşularak):

| Kip | Üç şerit | Hepsi sırayla |
|---|---|---|
| Hassas | 360 | 524 |
| Hassas, uzun adımla | 291 | 460 |
| Hızlı, uzun adımsız | 344 | 370 |
| Hızlı (uzun adımla) | 233 | 304 |

Uzun adım bütün dünyalarda zorla açıkken kıyas dünyaları, `ApiAccuracy`, model sınırları, enerji ve momentum defterleri, denetim
noktaları ve yan yana adım sınıfları (284 sınama) aynı sınırlarda geçti.
