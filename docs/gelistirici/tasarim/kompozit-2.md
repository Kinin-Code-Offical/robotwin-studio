# Kompozitte kabuk eleman ve kohezif ara yüz (`kompozit-2`)

Yol haritasındaki adı `kompozit-2` (0.16, P2). 0.14'teki `kompozit`in devamı. Bu belge yolu ve ölçütleri verir; iş bu belgeye
göre yapılır.

## Bugün

- **Laminat:** klasik laminasyon teorisi (`Analysis/Fem/Laminate.cs`). Katmanlar (malzeme, açı, kalınlık) A, B, D matrislerini
  verir; kesit kuvvetleri ve momentlerinden katman gerilmeleri, Tsai–Wu ve Hashin'e göre ilk katman kırılması bulunur
  (`part.laminate`, Laminat paneli). Parçanın şekli hesaba girmez: kesit kuvvetleri elle verilir ya da tek bir değerden okunur.
- **Katman ayrılması:** kohezif bölge, kiriş modellerinde (`Delamination.cs`, `DelaminationEnf.cs`, `DelaminationMmb.cs`):
  ASTM D5528, D7905 ve D6671 deneyleri. Parçanın ağında değil.
- **FEM:** dört ve on düğümlü tetler (`ElasticModel`). İnce laminatı tetle ağlamak katman başına birkaç eleman ister; bir
  milimetrelik sekiz katmanlı panel milyonlarca eleman olur.

## Yol

1. **Laminat kabuk eleman.** Dört düğümlü düz kabuk, birinci mertebe kayma deformasyonu (Mindlin–Reissner). Her düğümde üç
   öteleme ve iki dönme, ayrıca küçük bir delme (drilling) rijitliği. Zar ve eğilme laminatın A, B, D matrisleriyle bağlanır,
   enine kayma A44, A55 ve 5/6 kayma düzeltmesiyle. İnce panellerde kilitlenmemesi için enine kayma MITC4 (Bathe ve Dvorkin
   1985) ile ara noktalardan bağlanır. Rijitlik bantlı Cholesky ile çözülür (ağın düğüm sırası bandı daraltır). Çıktı:
   düğüm yer değiştirmeleri, eleman başına kesit kuvvetleri ve momentleri, katman başına gerilme ve ilk katman kırılması
   (`Laminate`'in kendi ölçütleriyle, ikinci bir kopya tutulmaz).
2. **Kohezif ara yüz.** İki kabuk katmanı (alt laminatlar) aynı düğüm ızgarasında, orta düzlemleri ayrık durur. Aralarında
   sıfır kalınlıklı dört düğümlü ara yüz elemanları, `CohesiveDcb` ile aynı çift doğrusal çekme–ayrılma yasası: K₀'a kadar
   rijit, σ_max'tan sonra doğrusal yumuşama; mod I ve II karışımı Benzeggagh–Kenane ile (MMB'deki gibi). Hasar geri dönmez.
   Çözüm yer değiştirme denetimli adımlarla, ara yüzün kesen rijitliğiyle Newton (kiriş modelindeki gibi).
3. **API.** `part.laminate` bir düz panel için kabuk çözümünü alır: kenar koşulları (ankastre, basit mesnet, serbest), yayılı
   ya da noktasal yük, istenirse kohezif ara yüz. Sonuçlar: en büyük çökme, katman başına en büyük Tsai–Wu, ayrılan alan.
   Laminat paneli aynı çağrıyı kullanır.

## Ölçütler

- **Navier (kapalı biçim).** Dört kenarı basit mesnetli kare çapraz katlı plaklar ([0/90/90/0], [0/90], E₁/E₂ = 25,
  G₁₂ = G₁₃ = 0,5·E₂, G₂₃ = 0,2·E₂, ν₁₂ = 0,25) sinüs yayılı yük altında: orta çökme FSDT'nin Navier çözümüne a/h = 5, 10,
  20, 100'de 16 × 16 ağla %1 içinde; a/h = 1000'de (ince, kilitlenme sınaması) %2 içinde. Çözüm testin kendi içinde
  hesaplanır (her (m, n) için 5 × 5 doğrusal sistem), tablodan okunmaz.
- **Yama testi.** Düzensiz ağda sabit zar gerilmesi ve sabit eğrilik tam (makine duyarlılığında) çıkar.
- **Bağlaşım.** Simetrik olmayan [0/90] şeritte çekme eğilme verir; ölçülen eğrilik CLT'nin (A, B, D'nin tersi) verdiğine %1
  içinde.
- **Katman gerilmesi.** Düzgün eğilmede bir elemanın katman gerilmeleri ve Tsai–Wu yedeği `Laminate`'in aynı kesit kuvvetleri
  için verdiğine eşit (1e-9).
- **Kohezif.** Kabuklarla kurulan DCB, `CohesiveDcb` kiriş modelinin tepe yükünü %3, yayılma evresindeki yükü %3 içinde
  verir; ENF'nin tepe yükü `DelaminationEnf`'e %3 içinde. Ara yüzün soğurduğu enerji, ayrılan alan × G_c'ye %2 içinde.
- Hız: 32 × 32 elemanlı sekiz katmanlı panel bir saniyenin altında; kohezif DCB (200 eleman) beş saniyenin altında.

## Durum (19 Aralık)

- Kabuk eleman bitti: Navier'e %0,31 içinde (a/h 5…1000), serbest şeritte CLT'ye 1e-11, katman gerilmeleri 1e-10.
- Kohezif ara yüz, DCB (mod I): tepe yük kiriş modeline %1,3, yayılan çatlaktaki yük %1,34 içinde; enerji ve çatlak boyu
  tutuyor. Çatlak başlarken kabuklarda bir adımda 3 mm koşuyor (kirişte 0,9 mm), 5,5 mm açıklıkta birleşiyorlar. 300
  elemanlı DCB 1 s sürüyor (ölçüt 5 s).
- ENF (mod II): başlangıç çatlağında katmanlar yalnız birbirine bastırıyor, sürtünmesiz kayıyor. 400 elemanla eğim kiriş
  teorisine %0,1, tepe yük `CohesiveEnf`'e %0,5, kararlı büyümedeki yük %0,56 içinde; son adımda çatlak 18,0 mm (kiriş 17,9),
  enerji %0,17 içinde; 60 adım 8 s.
- Çözücü: yumuşayan ara yüz teğeti sınırdan ya da bir dallanmadan sonra pozitif olmaktan çıkar. Cholesky düşünce sekanta
  inmek Newton'u doğrusal yakınsamaya bırakıyordu (her yinelemede kalıntının %3'ü). ENF'de şeridin enine simetrisi yuvarlama
  hatasından bozuluyor ve çatlak tek kenar boyunca koşuyordu. Teğet artık LDLᵀ ile çözülüyor; adımlar 2–5 yinelemede
  bitiyor. Kalıntıya göre bir çizgi araması var. Altı yinelemeden sonra her düğüm bulunduğu dalda tutuluyor (yükleme ya da
  boşalma; bastırılmış ya da ayrık) ve ayrılan payı geçince çevriliyor; temas durumları en çok iki kez çevriliyor (başlangıç
  çatlağında neredeyse sıfır basınçla değen kollar her seferinde bir iki düğüm çevirip durmuyordu).
- API (19 Aralık): `part.laminate`'in `panel`'i laminatı kabuk paneli olarak çözer: boyutlar, her kenar basit/ankastre/
  serbest, basınç ya da noktasal kuvvet; çökme, katman başına en büyük Tsai–Wu ve ilk kırılan katman yük çarpanıyla. Basit
  mesnetli kare [0/90/90/0] Navier serisine %0,07, ankastre şerit ve iki ucu basit şerit kirişe %0,02 ve %0,12 içinde;
  24 × 24 panel 0,03 s. Hiçbir kenarın tutmadığı düzlem içi kaymayı milyarda bir sertlikte yumuşak yaylar tutar; enine
  tutulmayan panel (bir ankastre ya da iki basit kenardan az) nedeniyle geri çevrilir.
- API'de ayrılma (19 Aralık): `panel`'in `delamination`'ı paneli bir katmanın üstünden ikiye böler, alt laminatları kohezif
  ara yüzle bağlar. Başlangıç çatlağı (yapışmayan dikdörtgen) verilebilir. Yük eşit adımlarla artar ya da yükler yerine bir
  nokta bastırılır (yarı statik batırma, ASTM D6264). Sonuçlar: ara yüzün yumuşamaya başladığı yük çarpanı (yükün binde biriyle
  çözülür; o ana kadar tepki yükle orantılı, temas da), yük altında durmayan ilk adım (ayrılma koşar), adım başına çökme,
  bastırılan noktanın kuvveti, katmanların açılması, ayrılan ve yumuşayan alan, harcanan enerji, sonda düğüm başına hasar.
  Kenarlar iki katmanda da aynı tutulur; +z basıncı alt katmana alttan, −z üst katmana üstten biner.
  - İki eşit izotrop katlı (ν = 0) basit mesnetli şerit, 1,5·Q/h'nin kayma dayanımına ulaştığı yükte ayrılmaya başlıyor:
    %1,6 içinde. Fark, kenar düğümünün çekmesinin ilk elemanın ortalaması olmasından (Δx/L).
  - Yapışık [0/90/90/0]₂ kare, bölünmemiş panelle aynı çöküyor (5 haneye). Yarıları hiç yapışmamış olan, yarıların D'leri
    toplanmış Navier serisine %0,17 içinde (bütününün 3,96 katı).
  - Ankastre panel yük altında (basınç ya da ortadan kuvvet) ayrılmaya başlayınca çöküyor: başlangıçtan sonraki ilk adım
    durmuyor. Kayma dayanımına göre başlangıç yükü, bir milimetrelik panelde LEFM'in ilerleme yükünden çok yüksek; çatlak
    oluştuğu anda koşuyor. Bastırılan noktada ise büyüme kararlı: önce tek panelin o noktadaki sertliği (111,95 N/mm; tek
    panel 111,96), başlangıçtan sonra her adımda daha çok ayrılma, iki kat derinlikte sertliğin %73'ü.
  - Enerji her adımda ayrılan alan × G_Ic ile (ayrılan + yumuşayan) × G_IIc arasında.
  - Davies'in eşiği (P_c = π·√(32·D·G_IIc/3), ortadan bastırılan plakta ortadaki ayrılmanın büyüdüğü kuvvet, ayrılmanın ve
    plağın boyundan bağımsız): ν = 0,3 izotrop 2 mm ankastre kare, ortada 30 ya da 44 mm başlangıç çatlağı. 6,25 mm elemanla
    büyüme 3,8–5,1 kN (100 ve 150 mm plakta aynı aralık), 4,2 mm elemanla (100 mm, 30 mm çatlak) 2,9–3,1 kN'luk düz bir
    plato; Davies 2,33 kN. Kohezif bölge
    (E·G_IIc/τ²) ~20 mm, ağ inceldikçe Davies'e yaklaşıyor. Repro paylaşılan notlarda (kompozit-12-19).
  - Çözücü: düğümler kısa kenar boyunca numaralanıyor (bant bir sıra düğüm genişliğinde). LDLᵀ satır satır, her satırın payı
    alttaki satırlardan bir kerede düşülüyor (satırlar bellekte okundukları sırada); sonuçlar aynı, üç kat hızlı (ENF 8 → 3,8 s).
- Sönüme göre denetlenen yay boyu (19 Aralık; Gutiérrez 2004, Verhoosel–Remmers–Gutiérrez 2009): `Dissipate(enerji)`
  adımında yük çarpanı serbestlik dereceleriyle birlikte bulunur, kısıt ara yüzün adımda aldığı enerji:
  ½·f̂ᵀ(λ₀·Δu − Δλ·u₀) = Δτ. Teğet bir kez çarpanlarına ayrılır, iki sağ taraf çözülür. `Advance` yolu sürer: hiçbir düğüm
  yumuşamazken yol orijinden geçen bir doğru (ara yüz sıfıra boşalır, temas ölçeklenir); yük tam olarak sonraki düğümün
  yumuşamaya başladığı yere (onset ya da daha önce ulaştığı ayrılma) götürülür, oradan enerjiyle. Enerji adımı en çok verilen
  enerji, sekiz yinelemenin altında oturursa 1,5 katı, durmazsa yarısı. Ara yüzün aldığı, verilenin çeyreğinden azsa yol
  hiçbir şey almıyordur: ölçü birinci mertebe, temas dönerken olmayanı okur (ilk denemede 637 ↔ 1016 kPa döngüsü). Şu an
  yumuşayan düğümler (bir dişin son, neredeyse kırılmış düğümleri) bir sonraki yumuşama hesabına girmez; yük yeniden
  artarken kırılmayı tamamlarlar (girince 213 kPa'da 25 adım sürünüyordu).
  - ENF kuvvetle yüklenip böyle izlenince 87 adımın hepsi duruyor (yer değiştirmeyle 6 adım durmuyordu), tepe ve büyüyen
    çatlaktaki kuvvet kiriş modeline %0,4 içinde, 1,9 s.
  - Ankastre [0/90/90/0]₂ panel basınç altında: başlangıçta yük düşüyor, her diş iki düğüm (156 mm²) kırarken yük 1139
    kPa'dan ~200 kPa'ya iniyor, yeniden yüklenip 800–1100 kPa'da bir sonraki dişe geçiyor; 16 × 16 ağın tanesi. 150 adımın
    hepsi duruyor, 3,6 s (ilk sürümde aynı yol 4 dakikaydı: her başarısız deneme 60 yineleme, düğümün yumuşadığı yeri yarılayarak
    arıyordu).
  - Bastırılan noktada yol geri sıçramayı da izliyor (ayrılma koşarken nokta 12 mm'den 5 mm'ye dönüyor, kuvvet 1275 N'dan
    440 N'a). 69 adımın 2'si durmuyor.
- Kalan: bastırılan panelde durmayan iki adım; kaba ağda dişler (her diş bir düğüm halkası). Laminat paneli arayüzünün panel ve
  ayrılma çözümünü göstermesi.

## Kapsam dışı

- Eğri kabuklar ve rastgele parça yüzeyleri (bu adımda düz paneller); katmanın kendi içinde ilerleyen hasar.
