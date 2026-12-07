# Parça çalışmasında sünme

7 Aralık 2026. Test ve API oturumu (çekirdek), Ana oturum (panel). Kullanıcı 7 Aralık'ta onayladı.

Durum: yapıldı. Çekirdek ve API: veri modeli dab45999, koşu 08711951, API 5fe53a11. Panel: Analiz türünde Sünme; A (MPa, saat ile
yazılır, n ya da m değişince yazıldığı gibi kalır), n, m, Q, Q verilince referans sıcaklığı, sıcaklık, süre, an sayısı; sonuçta
zaman çubuğu (saat yazılır, en yakın ana gider), t = 0 ile sonun karşılaştırması, en çok yer değiştiren noktanın log zamanda
eğrisi, "Sünme gerinimi" katmanı; renk ölçeği bütün anların en büyüğüne göre sabit (Pages/ModelPage.Creep.cs). Seçili düğüm
yerine en çok yer değiştiren nokta çizilir: panelde düğüm seçimi yok.

## Bugün

- Çekirdekte sünme var, parça çalışmasında yok.
  - `Analysis/Fem/Creep.cs`, `NortonBailey`: ε̇_c = A·exp(−Q/(R·T))·σⁿ·tᵐ. Sabit gerilmede kapalı biçim
    ε_c = A·σⁿ·t^(m+1)/(m + 1). Değişen gerilmede şekil değiştirme pekleşmesiyle adımlanır.
  - `Analysis/Fem/CreepFem.cs`: çözülmüş cisimde her tümleme noktası von Mises gerilmesiyle sünüyor (Prandtl–Reuss
    yönü). Sünme gerinimi başlangıç gerinimi olarak modele geri giriyor, gerilmeler gevşiyor ve yayılıyor. Zamanda açık;
    bir adımda hiçbir nokta elastik geriniminin onda birinden fazla sünmüyor.
  - Doğrulanmış (`CreepFemTests`):
    - Çekmedeki çubuk kapalı biçimi %1 içinde sünüyor; ucu %0,5 içinde uzuyor.
    - Sabit momentteki kiriş, yüzey gerilmesi elastik değerin (2n + 1)/(3n)'ine düşerek kararlı sünme profiline
      gevşiyor.
- `PartStudy` türleri: statik, frekans, geçici, burkulma, plastik.
- Malzeme kütüphanesinde (`StructuralMaterial`) sünme verisi yok. PLA ve ABS için yayımlanmış bir Norton–Bailey
  katsayısı bulunamadı; uydurma değer girilmeyecek.

## Hedef

### Çalışma türü

- `PartStudy.Kind` için yeni değer: `creep` (`PartStudy.Creep`). Sıradaki tür adı **Sünme**.
- Kuvvet, basınç, yerçekimi ve sabitlemeler statikteki gibi. Yükler t = 0'da konur ve süre boyunca sabit kalır.
- Küçük yer değiştirme. Sıcaklık alanı ve esnek mesnet bu adımda yok; mevcut ön denetim iletileri bunları zaten
  yalnız kendi türlerine bırakır.

### Parametreler

`PartStudy`'de yeni bir `CreepLaw` nesnesi (`StudyCreep`, `Analysis/Studies/StudyCreep.cs`). Boşken (null) çalışma
koşmaz.

| Alan | Birim (dosyada) | Panelde | Not |
|---|---|---|---|
| `A` | 1/(Paⁿ·s^(m+1)) | MPa ve saat birimiyle girilen A | Zorunlu, > 0 |
| `N` | — | n | Zorunlu, ≥ 1 |
| `M` | — | m | −1 < m ≤ 0; birincil sünmede negatif, kararlı sünmede 0 |
| `ActivationEnergy` | J/mol | Q, kJ/mol | İsteğe bağlı; 0 ise sıcaklık etkisi yok |
| `ReferenceCelsius` | °C | A'nın ölçüldüğü sıcaklık | Q verildiğinde zorunlu |
| `Celsius` | °C | Çalışma sıcaklığı | Parçanın her yerinde aynı |
| `Hours` | h | Süre | > 0 |
| `Frames` | — | Kaç anın saklanacağı | Varsayılan 20 |

Birimler:

- Kaynaklar A'yı çoğunlukla MPa ve saatle verir. Panel A'yı MPa ve saatle alır, dosyaya SI olarak yazar:
  A_SI = A_MPa,h · 10^(−6n) · 3600^(−(m+1)).
- Dönüşüm tek bir yerde, çekirdekte olur (`StudyCreep.FromMegapascalHours`). Panel ve API ikisi de onu kullanır.
- Panel A'yı yine MPa ve saatle gösterir.

Ön doldurma:

- Malzemeye isteğe bağlı bir `Creep` alanı eklenir (`StructuralMaterial.Creep`, `NortonBailey?`). Bugün hiçbir
  malzemede dolu değil.
- Ölçülmüş ve kaynağı belli bir veri bulunursa yalnız kaynağıyla birlikte eklenir. Kaynak, malzeme kütüphanesi
  belgesindeki tabloya yazılır.
- Malzemede değer varsa yeni sünme çalışması oradan ön dolar; değerler elle yine değişir.

### Ön denetim (`PartStudy.Check`)

Hata:

- `Sünme yasası yok.` CreepLaw boş ya da A ≤ 0.
- `Sünme üssü n geçersiz.` n < 1.
- `Sünme zaman üssü m geçersiz.` m ≤ −1 ya da m > 0.
- `Sünme süresi yok.` Hours ≤ 0.
- `Sünme etkinleşme enerjisi geçersiz.` Q < 0.
- `Sünmede referans sıcaklığı yok.` Q > 0 iken referans sıcaklığı verilmemiş.
- `Sünme sıcaklığı geçersiz.` Çalışma sıcaklığı −273,15 °C ya da altı.
- Sıcaklık alanı ve esnek mesnet için mevcut iletiler (`Sıcaklık yalnız statik…`, `Esnek mesnet yalnız…`).
- İletilerin hepsi `StudyCreep.Faults` içinde; panel aynı listeyi kullanabilir.

Uyarı:

- `Sünme sıcaklığı camsı geçişin üstünde.` Çalışma sıcaklığı malzemenin `GlassTransition` değerini aşıyorsa
  (metallerde yok).

### Koşma (`PartStudyRunner`)

1. Statik çalışmayla aynı ağ, malzeme ve yük durumu kurulur.
2. `CreepFem` model, yasa, yük ve sabitlemelerle kurulur. t = 0'da elastik çözüm alınır.
3. Süre `Frames` eşit olmayan ana bölünür: logaritmik aralık, ilk an süre/1000. Birincil sünme başta hızlıdır.
4. Her ana `Advance` ile gelinir ve o anın alanları saklanır. İlerleme `t / süre` olarak bildirilir; iptal her adımda
   denetlenir.
5. Adım sayısı bir sınırı (200 000) aşarsa koşu durur ve bir not düşer. O ana kadarki anlar sonuçta kalır.

### Sonuç (`PartStudyResult`)

- `CreepTimes`: saklanan anlar (s).
- Her an için:
  - düğüm yer değiştirmesi;
  - eleman von Mises gerilmesi (gevşemiş hâliyle);
  - eşdeğer sünme gerinimi (eleman ortalaması).
- Son anın değerleri mevcut alanlara da yazılır (`Displacement`, `VonMises`); karşılaştırma ve rapor olduğu gibi
  çalışır.
- Özet: en büyük yer değiştirme t = 0'da ve sonda; en büyük gerilme t = 0'da ve sonda; en büyük sünme gerinimi.
- Statikteki gibi emniyet katsayısı, akma dayanımına göre her an için.

### Panel (Ana oturum)

- Tür seçiminde **Sünme** simgesi.
- Parametre alanları yukarıdaki tablodaki gibi. Her sayı alanı yazılabilir; kaydırıcı olanlar `SliderInput` ile.
- Sonuç katmanları:
  - **Yer değiştirme**, **Gerilme** ve yeni **Sünme gerinimi**.
  - Altta zaman çubuğu: anlar arasında gezilir, değer yazılabilir (saat).
- Seçili düğümün yer değiştirmesi zamana karşı küçük bir eğri olarak çizilir; geçici çalışmanın eğrisiyle aynı
  bileşen.
- Açıklama yazısı yok; değerler ve uyarılar.

### API

- `part.creep` (`Automation/ApiSession.PartCreep.cs`): `part.transient` ile aynı parça, yük ve sabitleme parametreleri
  (`object?`, `fixed`, `load`, `force`, `material?`, `element_size?`, `probe?`). Parçanın öteki API'leri `part.` ile
  başladığı için tasarımdaki `analysis.creep` adı yerine bu ad kullanıldı.
- Sünme parametreleri: `A`, `n`, `m?`, `units?` (`MPa-h` varsayılan ya da `SI`), `q?` (kJ/mol), `reference_c?`,
  `celsius?`, `hours`, `frames?`.
- Dönüş:
  - anlar (saat);
  - okuma noktasında her anda yer değiştirme, gerilme ve sünme gerinimi;
  - her anda parçanın en büyük yer değiştirmesi, gerilmesi ve sünme gerinimi;
  - istenirse bir anın alanı (`field: "displacement" | "stress" | "creep_strain"`, `at`: saat).
- Her yanlış değer kendi parametresinin adıyla döner (`A`, `n`, `m`, `q`, `reference_c`, `celsius`, `hours`, `frames`,
  `units`, `field`).

### Dosya

- `PartStudy.CreepLaw` boş olabilen bir nesne. Eski dosyalar olduğu gibi açılır; yeni alanlar yalnız sünme
  çalışmasında yazılır.
- `Clone` yeni nesneyi de kopyalar.

## Doğrulama

Sonuçlar (`StudyCreepTests`, `ApiPartCreepTests`):

1. **Sabit yükte tek eksenli çubuk**, çalışma yoluyla:
   - Kurulum:
     - 100 × 10 × 10 mm PLA çubuk, 10 MPa çekme.
     - Üç yüzü simetri düzlemi gibi tutuldu: kök X'te, bir yan Y'de, alt Z'de.
     - Yasa A = 1,6·10⁻⁷ (MPa, saat), n = 3, m = −0,5; 1000 saat, 6 an.
   - Orta düzlemin uzaması her anda (σ/E + A·σⁿ·t^(m+1)/(m + 1))·L/2 ile beş basamak aynı: 1000 saatte 648,84 µm.
   - Ortadaki sünme gerinimi her anda kapalı biçimle 10⁻⁴ içinde aynı. Gerilme 9,9997 MPa'da kalıyor.
   - Uç yüzün ortalama uzaması da her anda kapalı biçimle aynı (1000 saatte 1297,67 µm); sınır %1.
   - Bu doğrulama çalışmanın yük dağıtmasındaki bir hatayı ortaya çıkardı. Hata bütün çalışma türlerini etkiliyordu ve
     ayrı bir düzeltmeyle giderildi:
     - Kuvvet yüzeydeki düğümlere eşit paylaştırılıyordu.
     - Ayrıca her pay, 1,5 eleman boyu içindeki bütün yüzey düğümlerine yeniden yayılıyordu; yükün bir kısmı yan yüzlere
       geçiyordu.
     - Bu yüzden uç yüzün uzaması 1000 saatte %1,0 (40 °C'de %1,3) geride kalıyordu.
     - Artık yük, yüzeydeki ağ üçgenlerinin alanına göre tutarlı paylarla doğrudan düğümlere veriliyor.
2. **Birim dönüşümü:**
   - MPa ve saatle verilen yasa elle hesaplanan değerle 10⁻¹² içinde aynı.
   - SI ile verilen aynı yasa, hem çalışmada hem API'de aynı koşuyu veriyor.
3. **Sıcaklık:** Q = 90 kJ/mol, referans 23 °C, çalışma 40 °C.
   - Malzeme 40 °C'deki rijitliğiyle alındı.
   - Orta düzlem, katsayısı A·exp(−Q/R·(1/T − 1/T_ref)) olan kapalı biçimle beş basamak aynı: 1000 saatte
     3833,10 µm.
4. **Gevşeme:** sabit momentteki kirişin kararlı sünme profiline gevşemesi çekirdekte doğrulandı (`CreepFemTests`).
   Çalışma yoluyla tekrarlanmadı: dörtlü eğilme için çalışmada çizgi mesnet yok.
5. **Ön denetim:** her hata iletisi kendi eksik ya da yanlış değerinde, tek başına çıkıyor.
6. **İptal ve ilerleme:**
   - İptal bir anın onda biri içinde duruyor.
   - İlerleme hiç azalmıyor ve 1'de bitiyor.
7. **API** (`part.creep`): kökünden tutulup 500 N ile çekilen aynı çubukta ortadaki sünme gerinimi her anda kapalı
   biçimle aynı (100 saatte 4,0000·10⁻⁴); gerilme 5 MPa.

## Kalan (bu tasarımın dışında)

- Sünmeyle yorulma, sıcaklık alanıyla sünme (her noktada kendi sıcaklığı), zamanla değişen yükler.
- Prony serisiyle doğrusal viskoelastik çalışma (`PronySeries` çekirdekte var).
- Malzeme kütüphanesine ölçülmüş sünme verisi.
