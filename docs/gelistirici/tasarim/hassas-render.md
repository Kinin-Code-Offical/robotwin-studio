# Hassas render: kendiliğinden kurulum ve canlı plan

15 Aralık 2026. Yol haritası maddesi `hf-render`; üst tasarım [hibrit-baglasim.md](hibrit-baglasim.md), "Hassas render: otomatik
kurulum ve canlı plan". Bu not onun uygulama sırasıdır: her karar önce ölçülür, klasik yolla öğrenilmiş model yan yana konur, kazandırmayan
girmez.

Yeri: `Analysis/AnalysisRun*.cs` (koşu ve kayıt), `Analysis/Jobs/StressJob.cs` (gerilme), `Analysis/Fem` (ağ ve çözücü),
`Analysis/AnalysisSettings.cs` (ayarlar), `Studio/Analysis/RenderWindow*.cs` (pencere), `analysis.*` (API).

## Bugün kullanıcı ne seçiyor

Render penceresi dünyadan yalnız iki şey okur: gerilmesi çözülecek parçalar (hareketli ya da bir şey tutan her parça) ve havanın
kıpırdayıp kıpırdamadığı (rüzgâr, pervane, kanat). Gerisi sabittir ya da kullanıcıya kalır: doğruluk hep "Hassas" (0,1 ms adım),
her parçaya aynı ağ (700 hücre), saniyede 15 gerilme karesi, denetimler kapalı.

## Ölçüm: süre nereye gidiyor

46 hazır dünya, pencerenin kendi ayarlarıyla, 2 saniyelik kayıt, 15 çekirdek:

- **Kuru dünyalarda sürenin %75–95'i gerilmedir.** Hareketin kendisi 0,1 ms adımla 1–5 saniye sürer. Sürenin çoğu da yanlış
  yerdeydi: her çekirdek aynı parçanın katılığını yeniden kurup çarpanlarına ayırıyordu. Küp gibi bir parçada 30 an tek
  çekirdekte 6,3 s, on beş çekirdekte 11,5 s sürüyordu.
- **Sıvılı dünyalarda sürenin hepsi kayıttır.** Bardağa dökme ve kaynayan tencere beş dakikada bitmiyor (40 000 parçacık, 0,1 ms).
- **En zorlanılan an çoğu kez çözülmüyordu.** Anların yarısı eşit aralıklı, yarısı yük tepelerindendi, ama eşit aralıklı bir kareye
  yakın tepe atlanıyordu. 30 dünyada akmanın %0,5'inden çok zorlanan 63 parçanın 29'unda bildirilen en büyük gerilme
  gerçeğinin %90'ının altındaydı, en kötüsünde %2'si.
- **Dört hazır dünyada render çöküyordu.** Trafik konisinin ağı belleğin sonuna kadar kesiliyordu.

## Birinci dilim: doğru an, bir kez çözüm

1. **Önce tepeler.** Anların yarısı en büyük yük tepeleridir, birbirinden uzak; kalan yarı eşit aralıklıdır.
2. **Katılık bir kez çarpanlarına ayrılır** (satır öbekleri çekirdeklere bölünerek) ve çekirdekler onu paylaşır. Sonuç bit bit aynıdır.
3. **Eşit parçalar ağı ve çarpanları paylaşır** (dört teker, on koni).
4. **Yükü değişmeyen an yeniden çözülmez.** İki anın düğüm yükleri, toplamlarının binde birinden az farklıysa tek çözüm ikisine de
   yeter: gerilme yükte doğrusaldır. Duran parça bir kez çözülür.

Boştaki bilgisayarda, 2 saniyelik render (saniye):

| Dünya | Önce | Sonra |
| --- | --- | --- |
| servo kol | 14,7 | 6,7 |
| motor ve teker | 4,5 | 1,6 |
| planör | 16,8 | 3,7 |
| ESP32 dört pervaneli | 37,2 | 5,5 |
| mini drone | 18,5 | 3,1 |
| SCARA hücresi | 30,7 | 4,4 |
| araba | 18,5 | 6,8 |
| sensörlü gezgin | 58,2 | 11,6 |
| PS5 kumandalı uçak | çöküyordu | 51 |

Tepe seçimi aynı 63 parçada, bütün anların çözümüne karşı:

| Seçim (30 an) | %1 içinde | %10'dan eksik | En kötü |
| --- | --- | --- | --- |
| önceki | 29 | 29 | 0,02 |
| önce tepeler | 56 | 4 | 0,45 |
| önce tepeler, yarısı kesit gerilmesinden | 56 | 4 | 0,45 |

Kesit gerilmesi (canlı kırılmanın hesabı: yükler ve atalet kesitten geçirilir) tepeyi yük toplamından daha iyi bulmuyor, o yüzden
girmedi. Kalan dört parça tekerlek ve küredir: gerilmeleri temas noktasının altındaki düğümün yerine bağlıdır, an seçimine değil.

## İkinci dilim: adımı render seçer

**Doğruluk** "Otomatik" açılır (`AnalysisRun.Auto.cs`). Dünya Hızlı, Standart, Hassas ve Referans adımlarında sırayla yürütülür; her koşu
bir öncekiyle bütün süre boyunca karşılaştırılır ve ikisi uyuşunca durulur. Gerilme, hava ve ısı bir kez, duran adımda çözülür.

- **Ölçüt.** Her nesnenin yolundaki fark, gittiği yolun %1'i (az gidenlerde boyunun %1'i, en çok 0,5 mm); her parçanın en büyük
  yükündeki fark %5. Öbür kanallar söylenir ama karar vermez: kıpırdamayan büyüklükler (eklem açıklığı 10⁻¹¹ m, yatak sürtünmesi)
  adımdan adıma kendilerinden çok değişiyor.
- **Umutsuz fark.** Adımla küçülmeyen, ya da küçüldüğü hızla bir sonraki adımda da sınırın üç katında kalacak fark için ince koşu
  yapılmaz; sonuç "adımla yakınsamıyor" diye yazılır.
- **Sıvı.** Sıvılı dünyada en ince adım Hassas'tır; Referans (120 000 parçacık) yalnız istenirse.
- **Hava.** Hareket kaba adımda dursa da havanın ızgarası Hassas'taki kadar incedir.

40 hazır dünya, 2 saniye, her adım Referans'a karşı da ölçülerek:

| Durduğu yer | Dünya | Kalan gerçek hata |
| --- | --- | --- |
| Standart, oturdu | 28 | yük en çok %6,7, yol sınırın içinde |
| Hassas, oturdu | 3 | yük en çok %6,5 |
| Referans, oturdu | 2 | bir önceki adımla farkı %3,3 ve %1,5 |
| oturmadı, söylüyor | 7 | devrilen kutular, rüzgârda savrulan parçalar, sert çarpan teker ve kanatçık |

Eski varsayılan (her dünyada Hassas) yedi dünyada aynı belirsizliği söylemeden veriyordu. Toplam hareket süresi 98 saniyeden 140
saniyeye çıktı: bütün dünyalarda sonucun adımdan bağımsızlığı artık ölçülüyor, ve gerilme çözümlerinden kazanılan bunun katlarıdır.

Oturmayan dünyalardan arazi parkurunda fark motorun kendisindendir: yapışkan zeminde duran hafif bir kutunun iki köşesinde
birbirini götüren sürtünme kuvvetleri adım küçüldükçe büyüyor (0,5 ms'de 6 N, 0,05 ms'de 960 N; net kuvvet hep ağırlığı kadar).
Hareketi bozmaz, gerilmeyi bozar; temas çözücüsünde düzeltilecek.

Servo kolda kolun ucu en ince adımda bile 1,2 mm oynar (yolunun %0,8'i): sınırın içinde, ama adımla küçülmüyor. Kartın darbeleri dört
adımda da 1 µs içinde aynı; fark, taban plakasının kolun tepkisiyle masada 3 mm kayarken 0,6 mm oynamasından gelir.

## Sıradaki kararlar

Her biri ayrı dilim; giriş koşulu yanında.

1. **Sıvının çözünürlüğü.** Parçacık sayısı ve adım, aynı keşifle. Asıl süre burada.
2. **Emek, zorlanan parçaya.** Önce her parçanın en zor anı kaba ağda çözülür; akmanın yüzde birine varmayan parça orada kalır,
   varanın ağı incelir ve ağ denetimi kendiliğinden yapılır. *Koşul:* toplam süre artmadan en zorlanan parçanın ağ
   belirsizliği düşer.
3. **Yakınsamayan sonucun adı.** Adımda var; ağı ya da çözücüsü yakınsamayan sayı da sonuçta böyle yazılır (`hf-guvenilirlik` ile).
4. **Canlı plan.** Isınan bölgenin gerilme artışı, yalnız o bölge için istenir; güçlü bağlaşım birlikte yinelenir.

## Öğrenilmiş modelin yeri

Bağlantı modeli render kurulumunda iki soruya aday: hangi çiftler değecek, hangi sürtünme sonucu değiştirir.

- **Temas:** gerek yok. Keşif koşusu temasların kendisini verir.
- **Sürtünmeye duyarlılık:** klasik yol, her malzeme çiftinin sürtünmesini %20 oynatıp dünyayı yeniden yürütmektir. Onar katlı
  kulelerde, 4 saniyelik benzetim:

| Parça | Malzeme çifti | Klasik, koşular art arda | Model |
| --- | --- | --- | --- |
| 3 | 3 | 0,7 s | 12 ms |
| 6 | 6 | 1,2 s | 6 ms |
| 60 | 28 | 21 s | 135 ms |
| 200 | 34 | 281 s | 182 ms |

Model cevabı saniyenin onda birinde verir, ama iş gerçekten kısalıyor mu diye ayrıca ölçüldü: 10 rastgele dünya (8–27 parça, bir ile üç
katlı yığınlar, yarısı itiliyor), her malzeme çiftinin gerçek etkisi tek tek koşuyla biliniyor. Klasik arama bütün çiftleri birden
oynatır, sonuç değişirse ikiye böler; modelli arama önce modelin önerdiği çiftleri tek tek sınar, kalanını klasik yolla arar.

| | Koşu | Kaçan çift |
| --- | --- | --- |
| tek tek | 124 | 0 |
| klasik arama | 114 | 0 |
| modelin önerisiyle başlayan arama | 113 | 0 |

Model sonucu değiştiren 32 çiftin 19'unu biliyor ve 69 çift öneriyor. Eğitildiği soru da tam bu değil: ona sürtünmenin bütünüyle
kalkmasının hareketi değiştirip değiştirmediği soruldu, burada gereken %20'lik belirsizliğin etkisi. **Karar:** kazanç yok, model
render kurulumuna girmiyor; kapsam, denetim ve `world.couplings` işini görmeyi sürdürüyor. Bu iş için yeniden denenecekse önce
etiketi değişmeli: "değeri %20 oynayınca sonuç ne kadar oynar".

Her durumda sayıyı klasik çözücü verir.
