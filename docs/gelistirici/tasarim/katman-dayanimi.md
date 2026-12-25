# Katmanın ve lifin yönüne göre dayanım (`katman-dayanimi`)

Durum: tasarım (26 Aralık 2026). `canli-hasar` maddesinin kalanı: baskı parça her yönden aynı yükü taşıyor, çam çıta damarı
boyunca yarılmıyor, %20 dolu bir baskı som parça kadar dayanıyor.

## Hangi malzeme, hangi yön

İki tür yönlü malzeme var; ikisinin de zayıf düzlemi bellidir.

| Tür | Yönü | Zayıf düzlem | Malzemeler |
|---|---|---|---|
| Katmanlı | katmanların üst üste geldiği yön (p) | p'ye dik tek düzlem | PLA, PETG, ABS, kontrplak, MDF |
| Lifli | lifin gittiği yön (g) | g'yi içeren her düzlem | çam, balsa, karbon çubuk |

Zayıf düzlemin iki dayanımı var: açılmaya karşı Z, kaymaya karşı S.

| Malzeme | Boyunca | Z | S | Kaynak |
|---|---|---|---|---|
| PLA | 55 MPa | 27 MPa | 27 MPa | üreticinin kendi ölçümü 17 ± 3 (boyunca 51); başka üreticilerde boyuncanın 0,77 ve 0,89'u; dik basılmış çubuk 14–22. Ortası alındı. |
| PETG | 53 MPa | 30 MPa | 30 MPa | üç yönde 47, 50 ve 30 ± 5; üreticide 18 ± 4, başka üreticilerde 0,68 ve 0,84'ü |
| ABS | 42 MPa | 22 MPa | 22 MPa | katmana dik yükte %47,8 düşüş; bir üreticide 0,89'u |
| Çam | 80 MPa | 2,9 MPa | 7,8 MPa | Wood Handbook çizelge 5-3a, ponderosa çamı, %12 nem (öbür çamlar 2,1–3,2 ve 6,2–9,6) |
| Balsa | 14 MPa | 0,9 MPa | 2,8 MPa | aynı kitabın sert ağaç bağıntıları, 160 kg/m³ |
| Karbon çubuk | 1300 MPa | 40 MPa | 68 MPa | tek yönlü karbon–epoksi levhanın bilinen değerleri |
| Kontrplak | 40 MPa | 2 MPa | 2 MPa | katların arasında yuvarlanma kesmesi |
| MDF | 20 MPa | 0,55 MPa | 1,5 MPa | iç yapışma, EN 622-5 |

Z ve S boyuncanın payı olarak tutulur: sıcakta ve projenin kendi malzemesinde onunla birlikte değişir. Zayıf düzlem gevrek
kopar; katmana dik çekilen PLA %0,9–1,8 uzamada, PETG %0,9–3,3'te ayrılıyor.

## Yön nereden gelir

Nesnenin `grain` değeri: `x`, `y`, `z` ya da `auto`. `auto`: baskı en kısa kenarı yukarı gelecek biçimde yatırılır, ağaç ve
karbon en uzun kenarı boyunca kesilir. İkisi de parçayı en sağlam yapan yöndür. Eksenler parçanın kendi eksenleridir.

## Ne zaman kopar

Her kesitten geçen kuvvet ve moment biliniyor. Kesitin dış çizgisindeki noktada gerilme, kesitin dikine σ ve onun içinde τ'dur:
S = σ·n⊗n + τ·(n⊗t + t⊗n). Zayıf düzlemin gördüğü, S·q'nun düzleme dik payı (σq) ile düzlemin içindeki payıdır (τq). Kopma:

(max(σq, 0) / Z)² + (τq / S)² ≥ 1

Katmanlıda q = p. Liflide q, kesitin dikinin life dik payıdır; kesit life dikse kesmenin yönüdür (kısa kirişin damarı boyunca
yarılması). Zayıf düzlem önce varıyorsa parça akmaz, eğilmez; o düzlemden ayrılır. Öbür durumda bugünkü hesap aynen geçerlidir.

Kesitler parçanın üç asal eksenine diktir. Zayıf düzlem hiçbirine yakın değilse (8°'den uzak) ona dik bir kesit dizisi eklenir.

Kopan yer: zayıf düzlem kesitin kendisiyse kesit, değilse kesitin ağırlık merkezinden geçen zayıf düzlem.

Kopma enerjisi: katmanlar arasında 1 kJ/m² (PLA'da ölçülen 0,75–2,4), ağaçta lif boyunca 0,25 kJ/m².

## Doluluk

Baskının ağırlığı duvarlar (%35) ile içinin doluluğundan bulunuyor. Dayanımı ve esneklik modülü de aynı payla iner:
0,35 + 0,65 × doluluk. Ölçülenler: karbon katkılı PLA'da %25, 50, 75 dolulukta tam dolunun 0,22, 0,52 ve 0,63'ü; başka bir
çalışmada %40 dolulukta 0,63'ü (bağıntı 0,61 verir).

## Nerelerde

1. Canlı kırılma: duran yük, vuruşun parçadaki salınımı, yorulma (zayıf düzlemde gerilme, dayanımların oranı kadar büyük sayılır).
2. Render'ın güvenlik katsayısı: aynı ölçüt her düğümün gerilmesinde; doluluk da burada.
3. Arayüz: Özellikler'de malzemenin altında yön seçimi. API: `world.object.set` ile `grain`; kopmanın düzlemi `breaks.list`te.

## Ölçütler

- Katmana dik çekilen çubuk Z × kesitte, katman boyunca çekilen bugünkü yükünde kopar; 45°'de ikisinin arasında, ölçütün
  elle çözülen değerinde ve katmanın düzleminden.
- Dik basılmış konsol çubuk b·h²·Z/(6L)'de kopar, yatık basılan eğilir.
- Kısa çam kiriş ortasından yüklenince 1,5·V/A = S'de damarı boyunca yarılır, uzunu enine kopar; geçiş boyu iki formülün
  kesiştiği yerdedir.
- %20 dolu baskı, som olanın 0,48'inde kopar.
- Hazır dünyaların hiçbirinde kendiliğinden kopan parça yok.
