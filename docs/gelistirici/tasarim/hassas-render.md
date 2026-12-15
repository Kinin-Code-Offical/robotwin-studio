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

## Sıradaki kararlar

Her biri ayrı dilim; giriş koşulu yanında.

1. **Adım.** Doğruluk "Otomatik" olur: dünya hızlı adımla ve yarısıyla kısa bir keşif koşusunda yürütülür, aradaki fark istenen
   sınırın altına inene kadar adım yarılanır. *Koşul:* hazır dünyalarda seçilen adımın sonucu, Referans adımınkinden sınırdan çok
   ayrılmaz; keşif, kazandırdığından az sürer.
2. **Sıvının çözünürlüğü.** Parçacık sayısı ve adım, aynı keşifle. Asıl süre burada.
3. **Emek, zorlanan parçaya.** Önce her parçanın en zor anı kaba ağda çözülür; akmanın yüzde birine varmayan parça orada kalır,
   varanın ağı incelir ve ağ denetimi kendiliğinden yapılır. *Koşul:* toplam süre artmadan en zorlanan parçanın ağ
   belirsizliği düşer.
4. **Yakınsamayan sonucun adı.** Adımı, ağı ya da çözücüsü yakınsamayan sayı sonuçta böyle yazılır (`hf-guvenilirlik` ile).
5. **Canlı plan.** Isınan bölgenin gerilme artışı, yalnız o bölge için istenir; güçlü bağlaşım birlikte yinelenir.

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

Az parçada klasik yol bir saniyenin altında ve kesindir, model gerekmez. Yüzlerce parçada model adayları verir, klasik yol yalnız
onları doğrular. *Giriş koşulu:* modelin seçtiği çiftler doğrulanınca toplam süre klasik grup aramasından (bütün çiftler birden, sonra
ikiye bölerek) az, ve sonucu değiştiren hiçbir çift kaçmıyor. Kazanmazsa model bu işe girmez.

Her durumda sayıyı klasik çözücü verir.
