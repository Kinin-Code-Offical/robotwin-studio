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

## Durum (18 Aralık)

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
- Kalan: ENF'de çatlağın başladığı ve yükleme noktasına koştuğu son altı adım (adım başına 2–3 mm) 60 yinelemede durmuyor;
  tuttukları sonuç yine kiriş eğrisinde. Bunun yolu sönüme göre denetlenen yay boyu (dissipation-based arc-length).
  Panelde kohezif ara yüzün API'ye açılması ve Laminat paneli arayüzünün panel çözümünü göstermesi.

## Kapsam dışı

- Eğri kabuklar ve rastgele parça yüzeyleri (bu adımda düz paneller); katmanın kendi içinde ilerleyen hasar.
