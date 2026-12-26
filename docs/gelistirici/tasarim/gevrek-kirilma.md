# Gevrek malzemenin kırılması (`gevrek-olcut`, `malzeme-tam`)

Durum: yazıldı ve ölçüldü (26 Aralık 2026). `canli-hasar` maddesinden: camın, betonun ve akriliğin emniyeti von Mises gerilmesinin akmaya oranından
okunuyordu. Bastırılan cam, çekilenle aynı yükte kırılmış sayılıyordu; gerçekte on katından çoğunu taşır.

## Malzemeler

| Malzeme | Çekmede T | Basmada C | C/T | Kaynak |
|---|---|---|---|---|
| Cam (soda-kireç) | 45 MPa | 700 MPa | 15,6 | üretici çizelgeleri: eğmede 41–45, basmada 700–900; alttaki alındı |
| Akrilik | 72 MPa | 124 MPa | 1,7 | üretici çizelgesi, ASTM D695 |
| Beton C25/30 | 2,6 MPa | 25 MPa | 9,6 | Eurocode 2 |
| Seramik (porselen karo) | 35 MPa | 200 MPa | 5,7 | karonun ölçünlü eğme dayanımı en az 35; basmada porselenin alt sınırı |

Aynı işte dört malzemenin daha kendi değerleri oldu; temas tablosu onları tanıyor, gerilme tarafı PLA sanıyordu:

| Malzeme | E | Akma / kopma | Yoğunluk | Not |
|---|---|---|---|---|
| Naylon (PA6) | 2,33 GPa | 63 / 65 MPa | 1140 kg/m³ | basılmış çubuk; katmanlarının arasında payı 0,45 |
| PTFE | 0,52 GPa | 10 / 25 MPa | 2200 kg/m³ | akması, belirgin sünmeye başladığı gerilme |
| Köpük (EPS 30) | 10 MPa | 0,20 / 0,25 MPa | 30 kg/m³ | %10 ezilmede 200 kPa |

## Ölçüt

Değiştirilmiş Mohr. σ1 ≥ σ3 en büyük ve en küçük asal gerilme, çekme artı:

- σ1 = T: çekme onu ayırır.
- σ1·(1/T − 1/C) − σ3/C = 1: öbür iki yön, çekildiğinden çok bastırıyorsa.
- σ1 − σ3 = C: her yanı basılıyken yalnız fark sayılır; her yönden eşit basınç kırmaz.

Harcanan pay üçünün büyüğüdür, 1 olunca kırılır. Ortadaki doğru yalnız C > 2T iken kullanılır: daha küçük oranda (akrilik) doğrunun köşesi öbür ikisinin
içine düşer ve her yönden eşit basılan parça kırılmış çıkardı. T = C iken geriye en büyük kayma gerilmesi (Tresca) kalır.

Pay yükle dışbükey büyür; önyüklü bir parçada (cıvata) yük çarpanı bu yüzden ikiye bölerek bulunur ve tektir.

## Nerede okunur

- **Render ve Tasarım analizi:** emniyet katsayısı, renkler, akma sınırındaki yük ve bulgular. von Mises haritası olduğu gibi durur.
- **Canlı kırılma:** kesitin en çok çekilen ve en çok basılan lifi ayrı ayrı; duran yük, vuruş ve yorulmada azalmış dayanım aynı yoldan geçer.
- **Temas:** ezilme sertliği ve cıvatanın yatağı, akma ile C'nin büyüğünden.
- **Ömür haritası:** çatlak çekilen yerde ilerler. Yük gelip giderken harcanan pay, aynı payı harcayan çekmeye çevrilir; ± yükte iki yönün büyüğü sayılır.
  Bastırılıp bırakılan cam bu yüzden neredeyse hiç yıpranmaz.
- **Projenin kendi malzemesi:** `Crushes` (API'de `crushes_pa`). Boşsa kopyalandığı malzemenin C/T oranı; kopma uzaması %5 ve üstündeyse yoktur.

Akan malzeme eskisi gibi von Mises ile okunur.

## Ölçüldü

| Durum | Elle | Motor |
|---|---|---|
| 40 × 40 mm beton direk, çekme | 4,160 kN | 4,163 kN |
| Aynısı, basma | 40,000 kN | 40,030 kN |
| Analizde T/2 ve C/2 ile yüklü çubuk (beton, cam, seramik, akrilik): emniyet | 2 | 2,00000 |
| Render'da cam çubuk, burulma: harcanan pay | 0,3200 | 0,3205 |

Sınamalar: `BrittleStrengthTests` (T/C oranının her değerinde köşeler, yönden bağımsızlık, eşit basınç).

## Kırılan parçanın dayanımı [kucuk-parca]

Gevrek malzeme en kötü kusurundan kırılır. Kopan parçada o kusur yoktur, kalanların en kötüsü daha küçüktür. Weibull'un ölçeği: bütünün s payı kadar olan
parça `s^(−1/m)` katını taşır. Önce her parça bütünün dayanımını taşıyordu ve iki ucundan tutulan cam çubuğa vuran bilya onu saklanabilen en çok parçaya (48)
kadar bölüyordu; şimdi 20 parça olur.

- m: cam 7 (cam tasarım ölçütlerinde kullanılan değer), beton 24 (Bažant'ın büyüklük etkisi verileri), seramik 18 (feldspatlı porselen, dört nokta eğme).
- Akrilikte ölçülmüş bir değer bulunmadı, orada parça bütün kadar sağlamdır. Akan malzemede ölçek yoktur.
- Pay kütleden okunur. Bütünün ilk kırılması değişmez: tablodaki dayanım bütün parçanındır, parçanın kendi büyüklüğü (numuneye göre) sayılmaz.
- C (basma) olduğu gibi kalır. Projenin kendi malzemesinde `Weibull` (API'de `weibull`); boşsa kopyalandığı malzemeninki.

Sınama: `PieceStrengthTests` (kalan parça çekilir: cam yarısı 19,874 kN elle, 19,889 motorda; dörtte biri 21,942 / 21,959; beton yarısı 1,070 / 1,071).

## Kalan

Rastgele titreşim analizi ve render'ın yorulma hasarı basılan gevrek parçayı hâlâ çekilen gibi sayar (güvenli tarafta). Camın dayanımının yüzey çizikleriyle ve
yükün süresiyle düşmesi yoktur.
