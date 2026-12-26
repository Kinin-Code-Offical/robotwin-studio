# Katmanın ve lifin yönüne göre dayanım (`katman-dayanimi`)

Durum: yazıldı ve ölçüldü (26 Aralık 2026). `canli-hasar` maddesinden: baskı parça her yönden aynı yükü taşıyordu, çam çıta damarı
boyunca yarılmıyordu, %20 dolu bir baskı som parça kadar dayanıyordu.

## Hangi malzeme, hangi yön

İki tür yönlü malzeme var; ikisinin de zayıf düzlemi bellidir.

| Tür | Yönü | Zayıf düzlem | Malzemeler |
|---|---|---|---|
| Katmanlı | katmanların üst üste geldiği yön (p) | p'ye dik tek düzlem | PLA, PETG, ABS, naylon, kontrplak, MDF |
| Lifli | lifin gittiği yön (g) | g'yi içeren her düzlem | çam, balsa, karbon çubuk |

Zayıf düzlemin iki dayanımı var: açılmaya karşı Z, kaymaya karşı S.

| Malzeme | Boyunca | Z | S | Kaynak |
|---|---|---|---|---|
| PLA | 55 MPa | 27 MPa | 27 MPa | üreticinin kendi ölçümü 17 ± 3 (boyunca 51); başka üreticilerde boyuncanın 0,77 ve 0,89'u; dik basılmış çubuk 14–22. Ortası alındı. |
| PETG | 53 MPa | 30 MPa | 30 MPa | üç yönde 47, 50 ve 30 ± 5; üreticide 18 ± 4, başka üreticilerde 0,68 ve 0,84'ü |
| ABS | 42 MPa | 22 MPa | 22 MPa | katmana dik yükte %47,8 düşüş; bir üreticide 0,89'u |
| Naylon | 65 MPa | 29 MPa | 29 MPa | üreticinin basılmış çubukları; Z boyuncanın 0,45'i |
| Çam | 80 MPa | 2,9 MPa | 7,8 MPa | Wood Handbook çizelge 5-3a, ponderosa çamı, %12 nem (öbür çamlar 2,1–3,2 ve 6,2–9,6) |
| Balsa | 14 MPa | 0,93 MPa | 2,1 MPa | aynı kitabın sert ağaç bağıntıları, 160 kg/m³ |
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

Kesitler parçanın üç asal eksenine diktir; zayıf düzlem eğikse ölçüt onu yine bu kesitlerin gerilmesinden bulur. Zayıf düzleme dik
ayrı bir kesit dizisi denendi, bırakıldı: eğik kesit çubuğun ucunda köşeyi keser, yükü o küçücük alana yığar. Çekilen
baskı çubuğunda katmanlar 30°, 45° ve 55° eğikken kopma elle hesaba göre %13, %26 ve %48 erken geldi; yalnız asal kesitlerle fark en çok %0,1.

Darbede zayıf düzlem ancak vuruşun enerjisi onu boydan boya açmaya yetiyorsa verir. Yetmiyorsa kapalı kalır ve parça bütünmüş gibi eğilir
ya da enine kırılır: 0,3 m'lik yatık bir şeridin katmanını açmak 9 J ister, enine kırılması bunun çok altında bir enerjiyle olur. Kısmen
açılan katman (vuruşun altında bir bölge) modellenmez.

Kopan yer: zayıf düzlem kesitin kendisiyse kesit, değilse kesitin ağırlık merkezinden geçen zayıf düzlem.

Kopma enerjisi: katmanlar arasında 1 kJ/m² (PLA'da ölçülen 0,75–2,4), ağaçta lif boyunca 0,25 kJ/m².

## Doluluk

Baskının ağırlığı duvarlar (%35) ile içinin doluluğundan bulunuyor. Dayanımı ve esneklik modülü de aynı payla iner:
0,35 + 0,65 × doluluk. Ölçülenler: karbon katkılı PLA'da %25, 50, 75 dolulukta tam dolunun 0,22, 0,52 ve 0,63'ü; başka bir
çalışmada %40 dolulukta 0,63'ü (bağıntı 0,61 verir).

## Nerelerde

1. Canlı kırılma: duran yük, vuruşun parçadaki salınımı, yorulma (zayıf düzlemde gerilme, dayanımların oranı kadar büyük sayılır).
2. Render'ın güvenlik katsayısı: aynı ölçüt her düğümün gerilmesinde, kirişte kesitin dış lifleriyle ortasında; yorulması da o düzlemde
   sayılır. Doluluk burada da dayanımı, sertliği ve ağırlığı indirir. Akma payı renklendirmesi hangisi yakınsa onu gösterir.
3. Arayüz: Özellikler'de malzemenin altında yön seçimi. API: `world.object.set` ile `grain`; kopmanın düzlemi `breaks.list`te.

## Ölçütler

- Katmana dik çekilen çubuk Z × kesitte, katman boyunca çekilen bugünkü yükünde kopar; 45°'de ikisinin arasında, ölçütün
  elle çözülen değerinde ve katmanın düzleminden.
- Dik basılmış konsol çubuk b·h²·Z/(6L)'de kopar, yatık basılan eğilir.
- Kısa çam kiriş ortasından yüklenince 1,5·V/A = S'de damarı boyunca yarılır, uzunu enine kopar; geçiş boyu iki formülün
  kesiştiği yerdedir.
- %20 dolu baskı, som olanın 0,48'inde kopar.
- Render, kırılma sınamasının ankastre çubuğuna onu koparan yükün 1,3 katında 1,3 der.
- Hazır dünyaların hiçbirinde kendiliğinden kopan parça yok.

## Esnek gövdeler

Doluluk, esnek gövdenin sertliğini, akmasını ve dayanımını da indirir; önceden yalnız ağırlığı iniyordu ve %20 dolu bir şerit olması gerekenin 0,48'i
kadar eğiliyordu. Kirişte her kesitin, plakada her hücrenin çekilen yüzünde zayıf düzlemin payı ölçülür. Pay bire varınca düzlem gövdeyi enine
kesiyorsa eklem kopar, boyunca gidiyorsa olaya bir kez yazılır. Yorulma da düzlemde sayılır.

## Lif yönünde esneklik

Dayanımı yöne bağlayıp sertliği her yönde aynı bırakmak yanlış sonuç veriyordu. Ankastre bir çıtanın dibinde enine daralma engellenir, orada enine
ν·σ kadar gerilme doğar; E⊥ gerçekte 12 kat küçük olduğu için bu gerilme de küçüktür. Her yönde aynı E ile çıta dayanımının 0,044'ünde yarılmaya
0,595 yakın çıkıyordu; doğrusu 0,052.

Lifli malzeme life dik her yönde aynıdır (enine izotrop). Beş sabiti vardır:

| Malzeme | E⊥/E∥ | G/E∥ | ν (boyuna) | ν (enine) | Kaynak |
|---|---|---|---|---|---|
| Çam | 0,078 | 0,075 | malzemenin | 0,39 | Wood Handbook çizelge 5-1, altı çamın ortası (teğet ve ışın yönlerinin ortalaması) |
| Balsa | 0,03 | 0,045 | malzemenin | 0,45 | aynı çizelge |
| Karbon çubuk | 0,08 | 0,04 | malzemenin | 0,4 | tek yönlü karbon–epoksi levhanın bilinen değerleri |

Levhalarda (kontrplak, MDF) sıra terstir: kalınlıkları boyunca yumuşaktırlar. Aynı beş sabit kalınlık eksenine göre yazılır:

| Malzeme | E⊥/E (düzlem) | G/E | ν (düzlemde) | ν (kalınlığa) | Kaynak |
|---|---|---|---|---|---|
| MDF | 0,027 | 0,066 | 0,25 | 0,32 | Ganev ve ark., yoğunluğa göre ölçülen E₁, E₃, G₁₃, ν₁₃ (667 ve 786 kg/m³'ün ortası) |
| Kontrplak | 0,149 | 0,022 | 0,043 | 0,426 | E ve ν: huş kaplama, Wood Handbook çizelge 5-1, art arda dik duran katların paralel toplamı; G: huş levhalarda ölçülen 155–207 N/mm² (Metsä Wood teknik belgesi, EN 789), eğilme modüllerinin ortasına bölünmüş |

**Kontrplağın düzlemi [kontrplak-kayma].** MDF düzleminde her yöne aynıdır, kontrplak değil: katlarının lifi birbirine dik iki yönde gider. İki yönün
ikisinde de E kadar serttir, arada yalnız kayması tutar. Düzlem içi kayma modülü G₁₂ = 0,074·E (700 kg/m³ huş levha: 520 / 7000 N/mm², EN 12369-2;
kalınlık boyunca ölçülen 155–207'nin çok üstünde olduğundan düzlem içi değerdir). Eğik çekilince 1/E(θ) = (c⁴ + s⁴)/E + c²s²·(1/G₁₂ − 2ν/E): 45°'de
8 yerine 2,07 GPa. Çözücüde levha önce her yöne aynı, aynı yumuşaklıkta kayan bir levha sayılır; iki yön arasındaki fark tek bir terimle eklenir:
κ·(M:ε)·M, M = a⊗a − b⊗b, κ = E/(2(1 + ν)) − G₁₂. Katların iki yönü parçanın kendi eksenleridir (levha lifi boyunca kesilir).

- **Katı çözücü** (`FibreStiffness`): gerilme λ, μ ve lif yönündeki üç ek terimle bulunur; ısıl gerilme, cıvata, burkulma, büyük yer değiştirme, topoloji
  ve ağ sıklaştırma aynı sınıfı kullanır. Plastik analiz her yönde aynı E ile çözer; ön denetim bunu yazar.
- **Kirişler** (render'ın kirişi, esnek gövde, vurulan parça): boyun lifle yaptığı açıdaki E, `StructuralMaterial.Lengthwise`.
- **Esnek plaka**: düzlem gerilmenin Q₁₁, Q₂₂, Q₁₂, Q₆₆ katsayıları. Kenarlara eğik duran lifin eğilme–burulma bağı alınmaz.

FR4 kalınlığı boyunca da düzlemindeki
kadar sert alınır: kartlar ince olduğundan sehime etkisi binde birin altındadır. Cıvatanın sıktığı bölgenin yayı düzlemdeki E ile hesaplanır.

## Tasarım sayfasının analizi

Yön tasarım parçasının kendisindedir (`ModelObject.Grain`): kendi eksenlerinden biri, boşsa kenarlarına göre. Parça dünyaya gönderilince gövdenin
`grain` parametresi, parçanın modeldeki dönüşüyle çevrilmiş yön olur; eksenlere oturmayan yön üç payıyla yazılır (`0.866,0,-0.5`).

Analiz (`PartStudy.Of`) parçanın doluluğunu ve yönünü alır, çalışmayla kaydetmez. Malzeme doluluk kadar yumuşar ve zayıflar (`Filled`), sünme yasası
aynı payla hızlanır (A/payⁿ). Emniyet katsayısı akma ile düzlemlerin ayrılmasından önce gelendir; büyük yer değiştirme, plastik ve sünme çözümleri de öyle
okunur. Ömür her düzlemde ayrıca sayılır: basılan düzlem kapalı kaldığı için yön değiştiren yük onu yalnız çeken yarısıyla yıpratır.

Akma sınırındaki yük, düzlemde (σ/Z)² + (τ/S)² = 1'in yük çarpanına göre köküdür. Düzlem açılırken ve kapalıyken iki ayrı ikinci derece denklem çıkar;
köklerden yalnız biri kendi bölgesinde kalır. Bulunan yükle yeniden çözünce katsayı 1,00000 çıkar (`StudyGrainTests`).

Rastgele titreşim ve çatlak analizi katman arasını zayıf saymaz; ön denetim bunu yazar.
