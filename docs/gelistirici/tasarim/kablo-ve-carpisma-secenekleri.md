# Yalnız elektrik kablo ve parça başına çarpışma şekli

17 Aralık 2026. Çok parçalı bir aracın (364 parçaya bölünmüş kaporta, 40 kablo) gerçek zamana yaklaşması için iki seçenek.
Her biri bir dosya alanı, bir denetçi satırı ve bir API alanıdır; var olan fizik yolları değişmez.

Yeri: `Sandbox/WorldDocument.cs` (kablo alanı), `Sandbox/WorldPhysics.Cables.cs` (halatlar), `Sandbox/WorldPhysics.cs` (parçanın
çarpışma şekli), `Studio/RobotWin.Studio/Pages/WorldPage.Cables.cs` ve `Studio/RobotWin.Studio/Pages/WorldPage.Inspector.cs` (denetçi), `world.edit` (API).

## Ölçüm

- Araç penceresinde, kapıları hareketli ve kapalı ağlı araçta sürenin %34'ü kablolar, %34'ü katı cisimler, %19'u devredir.
  24 kablo benzetilen saniye başına 0,4–0,6 s tutar.
- 364 parçalı dünyada yarım saniyelik benzetim ana iş parçacığında 1,65 s tutar; çarpışmayacak çiftlerin her adımda yeniden
  kurulması kalktıktan sonra kalan yük parça sayısıyla doğrusaldır.
- Görünmeyen (şeffaf boyanmış) kablolar da halat olarak benzetilir: sarkar, parçalara dayanır, uçlarını çeker.

## 1. Yalnız elektrik kablo

Kablonun `ElectricalOnly` alanı (dosyada `electricalOnly`, varsayılan kapalı). Açıkken:

- **Fizik:** halat kurulmaz. Kablo sarkmaz, hiçbir şeye dayanmaz, uçlarını çekmez, fişi çıkmaz, kopmaz.
- **Elektrik:** aynen çalışır. Boyu, verilmişse `Length`, verilmemişse serildiği yolun boyudur; direnci, ısınması ve yanması buna
  göre hesaplanır.
- **Görünüş:** serildiği yol iki ucundaki parçalarla birlikte taşınır. Her nokta, A ucundaki parçanın çerçevesindeki yeri ile
  B ucundaki parçanın çerçevesindeki yerinin, yol boyunca konumuna göre karışımıdır. İki uç aynı katı öbekteyse yol katı olarak
  taşınır; bir uç açılan bir kapıdaysa yol iki çerçeve arasında düzgün esner.
- **Başsız koşu:** fiş yerleri bilinmeyen kablolar zaten böyle çalışır; alan bunu açıkça seçilebilir yapar ve uyarı olayını
  (`cables_without_physics`) bu kablolar için susturur.

Denetçi: kablonun kartında "Kelepçeli"nin altında bir anahtar, **Yalnız elektrik**. API: `world.edit` `connect` ve `set` işlemlerinde
`electrical_only`; kablo listesinde aynı alan.

Test: yalnız elektrik bir kablolu araçta halat yoktur, kablo akımını taşır, noktaları araçla birlikte gider; aynı dünya fizikli
kabloyla da açılır.

## 2. Parça başına çarpışma şekli

Parçanın `collision.shape` parametresi:

| Değer | Çarpışma şekli |
|---|---|
| (yok) | Bugünkü davranış: kapalı ağ dışbükey parçalara bölünür, açık ağ dış zarfını alır. |
| `none` | Parça hiçbir şeye çarpmaz. Kütlesi ve eylemsizliği sayılır, eklemleri ve kaynakları tutar. |
| `hull` | Ağın dış zarfı (tek dışbükey şekil); bölme yapılmaz. |
| `box` | Ağın kendi eksenlerindeki sınır kutusu. |
| `pieces` | Kapalı ağ dışbükey parçalara bölünür (`collision.pieces`, `collision.tolerance`); parçalar tek gövdenin içinde kalır, sonucu diske önbelleğe alınır. Açık ağda dış zarf. |

Kütle ve eylemsizlik seçilen şekilden değil, bugünkü gibi parçanın kendisinden gelir; `none` ve `box` yalnız neye değdiğini
değiştirir.

Denetçi: Fizik bölümünde, ağlı parçalarda bir seçim kutusu, **Çarpışma şekli** (Kendiliğinden, Yok, Dış zarf, Kutu, Parçalı).
API: parametre olarak (`world.edit` `set` `params`).

Test: aynı ağ beş değerle kurulur; `none` yere düşen bir kutuyu geçirir, `box` sınır kutusunda, `hull` zarfında, `pieces`
oyuğunda tutar.

## Durum

17 Aralık: ikisi de yazıldı (`CablePhysicsStatusTests`, `CollisionShapeTests`, `ApiParameterCheckTests`). 364 parçalı, 40 kablolu
dünyada yarım saniye: kablolar halatken bütün çekirdeklerde 10,6 s işlemci süresi ve 2,05 s; yalnız elektrikken 3,0 s ve 1,8 s.
Kalan yük katı cisim adımındadır (1,3 s): kaynaklı parçaların her biri hâlâ ayrı gövdedir.

17 Aralık, kaynak öbeği: adımın içi ölçüldü. Katı cisim adımının yarısı hiçbir aşamaya yazılmayan işti; bunun dörtte üçü dört
yerdeydi: öbeği her adım parçalarından yeniden kurmak (0,11 s), kaynak yükleri (0,11 s, parça sayısının karesiyle), öbek
eylemsizliğini her alt adımda parçalardan toplamak (0,10 s) ve kuvvet döngüsü (0,09 s, üçte biri hava sürüklenmesi). İlk üçü
`[kaynak-obek]` ile 0,32 s'den 0,11 s'ye indi (`WeldGroupTests`); aynı dünyada yarım saniye 1,52 s'den 1,45 s'ye geldi (makine
başka işlerle yüklüyken). Sırada kalanlar, ölçülen payıyla: çözücü 0,45 s (kurulum 0,11, çözüm 0,23, gevşeme 0,10), kuvvet
döngüsü 0,09 s, uyku 0,08 s, ısı çözümü 0,08 s, adım başı kayıp toplama ve etkileşim çizgesi 0,10 s.

18 Aralık, kapılı dünya (53 gövde, 53 eklem; duran arabada 36 kaynak, 11 tutulan eklem, 4 bağ, 16 temas, 20 birimlik tek eklem
zinciri): yarım saniye 0,85 s sürüyordu, katı cisim adımı 0,68 s, bunun 0,52 s'si çözücü. Çözücünün içi ölçüldü: zinciri kurmak
0,10 s, gevşemede yeniden çarpanlarına ayırmak 0,07 s, eklem geçişleri 0,21 s, temas geçişleri 0,13 s. İlk ikisinin nedeni sistem
matrisinin her girdisi için iki birimin satırlarının yeniden açılmasıydı; `[zincir-birim]` ile aynı sayılar bir kez alınıyor (51 örnek
dünyada 2000 adım sonunda konumlar bit bit aynı) ve yarım saniye 0,77 s'ye indi. Geçişlerin nedeni ayrı: dünya sahneleri alt adım
başına 16 yanlı ve 4 gevşeme geçişi yapıyor (`WorldPhysics.Build`: "kaynaklı montajlar zincirdir, daha çok geçiş onları katı tutar").
Kaynaklar artık tek gövde ve eklem zincirleri doğrudan çözülüyor; duran ya da düzgün giden bir arabada ilk geçişlerden sonrakiler
hiçbir hızı değiştirmiyor. Sıradaki adım: geçişleri yakınsayınca bitirmek (bir geçiş hiçbir gövdenin hızını toleranstan çok
değiştirmediyse dur, en çok 16). Bu fiziği yuvarlama düzeyinde etkiler; tam test turu ve doğrulama sayfalarının yeniden yazılması
gerekir.

18 Aralık, ölçümün kendisi: o güne dek ölçülen yarım saniye, yüklemeden hemen sonraki yerleşme anıydı (kapılar kapanır, araba
tekerleklerine oturur). Yerleştikten sonra kapılı dünya yarım saniyeyi 0,13 s'de (gerçek zamanın 3,8 katı), 364 parçalı kablo
dünyası 0,27 s'de (1,8 katı) koşuyor. Asıl ölçüt sürüş olduğundan sürüş evreleri ölçüldü: kullanıcının dünya dosyalarının
kopyaları, başsız koşu, yazılım ve devre açık (benzetim süresi / duvar süresi):

| Evre | Kapılı dünya (53 gövde) | Kablo dünyası (364 gövde, kablolar yalnız elektrik) |
|---|---|---|
| Yüklemeden sonraki ilk 2 s | 0,85× | 0,57× |
| Boşta | 3,0× | 1,2× |
| Tam gaz (15 km/h) | 1,97× | 0,73× |
| Yarım gaz, sağa / sola | 1,09× / 1,06× | 0,49× / 0,50× |
| Gaz sıfır | 1,88× | 0,85× |

Kapılı dünyada yarım gazda sürenin yarısı devre benzetimidir (kısmi gazda PWM); kablo dünyasında sürerken katı cisim adımının
yarısı yine hiçbir aşamaya yazılmayan parça başı işlerdir (hareket eden öbekte sürükleme, kuvvet ve durum döngüleri).

18 Aralık, geçişleri yakınsayınca bitirmek: denendi, ana dala alınmadı. Bir adanın geçişleri, bir geçiş kısıtlarının taşıdığı
itmeleri (temasın itişi ve sürtünmeleri, eklem satırı, nokta, bağ) 10⁻¹⁰'undan çok değiştirmediğinde bitirildi; en az iki
düzeltmeli, bir gevşetme geçişi. Duran dünyada geçişlerin %65–80'i yapılmıyor (kapılı dünyanın ilk yarım saniyesi 0,77 s'den
0,61 s'ye, boşta 3,0×'ten 3,6×'e); sürerken hiçbiri bırakılmıyor, sürüş evreleri aynı kalıyor. Tam turda yedi test düştü ve
bunlar yuvarlama farkı değil: darbe defterleri (düşen cismin kaybettiği hareketin ısıya yazılması) sınırının dokuz katı açıldı,
bir pres dünyasının enerji defteri %2,4 açık verdi, bir kartın kırılması iki yerine üç parça verdi. Yani bugünkü sonuçlar, bir
geçişin neredeyse hiçbir şeyi değiştirmediği alt adımlarda bile sonraki geçişlere dayanıyor (geçişten geçişe büyüyen kipler; ilk
ölçüt, gövde hızlarına bakmak, ayrıca birbirini götüren satırları kaçırıyordu). Önce bu bağımlılığın nerede olduğu bulunmalı
(darbe defterlerinin yarım geçiş hesabı, kırılma eşiği); kazanç yalnız duran dünyada olduğu için sırası sürüşteki iki kalemden
sonradır.

18 Aralık, `[ccd-obek]`: kablo dünyasında sürerken hiçbir aşamaya yazılmayan işin yarısı tek yerdeydi. Hızlı ince gövdelere daha
ince alt adım veren denetim, her ince parçayı öbür 363 gövdenin hepsiyle (hız farkı, uzaklık) karşılaştırıp en sonda aynı kaynaklı
öbekte olduklarını buluyordu: araba hareket ederken adım başına 0,3 ms. Aynı öbektekiler artık en başta eleniyor; hangi alt
adımların alındığı değişmedi (51 örnek dünyada konumlar bit bit aynı, `KeptApartTests`). Kablo dünyası: tam gaz 0,72× → 0,85×,
yarım gaz 0,49× → 0,60× / 0,58×, gaz sıfır 0,85×. Sürerken kalanlar, evre başına: devre 0,5–0,8 s (yarım gazda en büyük kalem),
kuvvet döngüsü 0,08–0,13 s, uyku defteri 0,06–0,10 s (gövde başına sözlük aramaları).

18 Aralık, kelepçeli kablolar (`[bagli-tasima]`): kablo dünyasının 40 kablosunun hepsi kelepçeli (`Tied`). Halat olarak
bırakıldıklarında tam gazda 1,5 s'lik koşunun 0,94 s'si kablolardı: taşıma kuralı gövdenin ivmesi 0,15 g'yi aşınca kelepçeli teli
de gevşek tel gibi serbest bırakıyordu (kalkışta 40 telin hiçbiri taşınmıyordu), iki parça arasında sıkışan üç tel hiç durulmadığı
için boştayken bile adım başına 0,13 ms alıyordu, ön farlara giden teller de 5 mm yakınlarındaki ön tekerler yüzünden adımlanıyordu.
Kelepçeli tel artık çevresinde gövdesinden başka bir şey olmadığı anda, beklemeden ve her ivmede taşınıyor; yalnız başka bir gövde
1 mm yakınına geldiğinde serbest kalıyor (`TiedCableTests`). Gövdelerin konumları değişmedi (51 örnek dünyada bit bit aynı). Kablo
dünyası, kablolar halat: boşta 0,90× → 1,1×, tam gaz 0,55× → 0,73×, yarım gaz 0,47× → 0,52×, gaz sıfır 0,63× → 0,76×. Sürerken 40
telin 37'si taşınıyor; kalan üçüne ön aks parçaları gerçekten değiyor.

18 Aralık, devre (9. madde): ölçüldü. Yarım gazda devre saniyede 43 bin alt adım atıyor (boşta 11,5 bin), alt adım başına 11 µs:
Newton'un damgalama ve çözme işi bunun 4,4 µs'si, kalanı parça başına sanal çağrılar (kabul 2,6 µs, enerji defteri 1,6 µs, adım
başı 0,8 µs, hata kestirimi 0,6 µs). Alt adım sayısını PWM kenarları değil, kenarlar arasında motor akımının üstel eğrisini
%0,5 hatayla izleyen adım denetimi belirliyor (kenar başına ~17 adım); 1 kHz PWM, zaman sabiti 0,3 ms dolayındaki motorda gerçek
bir dalgalanma yarattığı için ortalamaya çevirmek bu modda doğru olmaz. Ortalama PWM hızlı kipte var (`AveragePwm`): aynı
hızlar (15,1 km/h; dönüşte 11,9 ve 11,0 km/h), kapılı dünya boşta 5,2×, tam gazda 3,7×, yarım gazda 2,8×. Bu turda yalnız kesin
olan alındı: kablonun ısı kaybındaki sabit üsler bir kez hesaplanıyor (`[tel-sabit]`).

18 Aralık, 16. ve 19. maddeler: LED'in (ve ampulün) teli artık ışığının arkasından, bacaklarından çıkıyor (`[isik-arkasi]`,
`CableExitTests`: dik duran LED'de 9,9 mm aşağı, yan yatırılmış LED'de ışığın tersine 9,9 mm; direnç eskisi gibi yukarı). Kural
parçanın katalog kaydından okunur, bu yüzden düzenleyicide döşenen kablo ile koşudaki aynı yönden çıkar. Yere pinleriyle basan bir
LED'de aşağısı ve yanlar kapalıdır; tel son çare olarak yine yukarı çıkar. 19. maddenin asıl düzeltmesi önceden yapılmıştı
(`PairKeys`); aynı anahtar düzeni iki yerde daha kalmıştı (yüzey yeniden örme, sac ağı) ve anahtarları okunduğu için özetleri
yayılarak düzeltildi (`[cift-ozet]`).

7. ve 17. maddeler: bağın yön kuralı kılavuza yazıldı ve bağlı bir parça seçilince iki milin çevresine birer ok çiziliyor
(`[bag-yonu]`; çapraz eksenli dişlide her mil kendi ekseni çevresinde sağ el kuralıyla, `GearTrainTests`). Servonun kablosu
parçanın **Kablo boyu** parametresi oldu (`[servo-kablo]`, `Sandbox/ServoLeads.cs`): kural çekirdekte tek yerde durur, uygulamanın
modeli kabloyu o boyda çizer, başsız koşu fişi aynı yere koyar (uygulamanın kendi denetimi ikisini karşılaştırır: 3 servo × 3 boy
× 3 pin, 0 µm fark). Yan bulgu: uygulama standart boy servonun çarpışma gövdesine kablosunu ve kolunu da katıyordu (126 × 44 mm);
gövde artık kasa, pin tablosunun iki satırı yeniden üretildi.

13. ve 18. maddeler, aracın dünyalarının kopyalarında ölçüldü (başsız, kablolar halat). Tek parça gövdeli, kapıları
menteşeli dünyada 25 kablonun 328 noktasından 19'u aracın kutusunun dışında (en çok 45 mm: tavanın üstünde ve tabanın
altında). Neden: gövde üçgeni eksiltilmiş açık ağ, çarpışma şekli dış zarfı; zarf oyuğu dolduruyor ve içindeki kablo noktalarını
en yakın yüzüne itiyor. Aynı araç kapalı ağlarla kurulunca (üçgen silmeden, 199 880 üçgen) gövde 37 dışbükey parçaya bölünüyor ve
dışarıda 0 nokta kalıyor; 364 parçaya bölünmüş dünyada 2 nokta, en çok 7,7 mm. Kapalı ağlı araç ilk açılışta 40,7 s (kesim, bütün
çekirdeklerde 321 s), sonra 2,9 s; kesim yapıya göre adlandırıldığı için her güncellemede yeniden ödeniyordu, artık kesimin kendi
sürümüne göre saklanıyor (`[kesim-surumu]`, `ConvexDecomposition.CutVersion`, `ConcaveCollisionTests`). Aracın kapılı dünyası
3,0 s'de açılıyor. 18. madde yeniden üretilemedi: aynı dünyada 25 kablonun hepsi kelepçeli ve halatken araç 2 s boyunca 0,0°
yatıyor (kablonun iki ucunun bağlı olduğu montajın parçalarına itişi iç kuvvettir, `a2e84b97`).

3. ve 11. maddeler (aynı aracın URDF'i, kopyası üzerinde): 16 gövde, 15 eklem, 183 506 üçgen; kurma soğukken 11,1 s, sonra 1,1 s.
Benzetim gerçek zamanın 0,22 katındaydı ve sürenin tamamı temas aramasındaydı (saniyede 4,37 / 4,46 s). Parça çifti sayacı
tek bir gövde çiftini gösterdi: sürgülü kapı ile sağ ön kapı (üç eklem uzakta) kurulduğu duruşta 1,647 mm iç içe; çağrı başına
19 parça çifti, 55 temas, 2,2 ms. 11. maddedeki 2,3° aralık da aynı çiftin itişiydi. Kural (`[urdf-kendine]`): URDF'ten gelen
robotun bağlantıları, tanım `<selfCollide>` ile istemedikçe birbirine çarpmaz (içe aktarma ilk parçaya `collision.assembly=off`
yazar; seçenek `UrdfImportOptions.SelfCollide`, API'de `add_urdf` `self_collide`). Sonuç: ilk yarım saniye 0,70×, sonra 1,7×,
3,2× ve yerleşince 10× gerçek zaman; sağ ön kapı 0,00°.

Sürüş gerçekçiliği (yanal kayma, yaylı süspansiyon, Ackermann): motorun bunlar için ayrı bir modeli yok, gerek de yok; üçü de
var olan parçalardan çıkıyor ve araç düzeyinde kapalı biçimleriyle sınandı (`CarHandlingTests`, kullanıcının kuracağı gibi
gövde + göbek + teker + eklem). Yaylı göbekler (kızak eklemi + yay): gövde 4,914 mm çöküyor (m·g/4k = 4,905) ve 140,6 ms'de bir
yaylanıyor (2π√(m/4k) = 140,5). Kilitli tekerler hangi yöne kayarsa kaysın aynı tutunuyor: 1 m/s'den ileri, yana ve 45° çapraz
70,5 mm (μ 0,723; sürtünme karesi olsaydı çaprazda %71'inde dururdu). Arka tekerler kilitliyken araç yön kararsız: yoluna 10°
yan gönderilince 51°'ye kadar açılıyor; ön tekerler kilitliyken 0°'ye düzeliyor (ders kitabı sonucu, el freniyle kuyruk
kaydırmanın nedeni). Tekerler dönerken araç ön tekerlerin gösterdiği virajı %7 geniş alıyor (1,52 / 1,64 rad/m). Ackermann bir
bağlantıdır: iki mafsal, arka aksın ortasına bakan kollar ve rot; dış teker dört çubuk geometrisine 0,0000° ile uyuyor (iç teker
30° iken dış 24,16°; tek merkezli dönüş koşulundan 1,74° uzak, yamuğun kendi hatası).

## Son ölçüm (18 Aralık, `58cb0d08`)

Başsız, ölçülen aracın dosyalarının kopyalarında, yazılım ve devre açık; benzetilen süre / geçen süre:

| Evre | Kapılı dünya (53 gövde) | Kablolu dünya (364 gövde), kablolar halat | yalnız elektrik | hızlı kip |
|---|---|---|---|---|
| Boşta | 3,0–3,1× | 1,14× | 1,23× | 1,5× |
| Tam gaz (15,1 / 14,6 km/sa) | 1,96× | 0,71× | 0,89× | 0,90× |
| Yarım gaz, sağa ve sola dönüş | 1,10× / 1,06× | 0,51× / 0,50× | 0,61× / 0,60× | 0,80× |
| Gaz 0 (araç duruyor) | 1,89× | 0,75× | 0,89× | 0,96× |

Yükleme: kapılı dünya 3,7 s, kablolu dünya 6,3 s. Kayışla direksiyon, taklit eklemli sürüme göre: boşta %13, tam gazda %17,
dönüşlerde %15–16, gaz bırakılıp durulan evrede %30 daha uzun (bütün evrelerin toplamında %19). Duruş evresindeki fark bilinen
açık maddedir: bağlı (dişli, kayış) eklemler dururken tutulmuyor (`PhysicsScene.HeldJoints`: "geared or belted … is never held"),
kayışlı aracın eklem zinciri bu yüzden daha uzun kalıyor.

## Takım halinde tutulan eklemler (18 Aralık)

Ölçüm önce: aracın sürüş evreleri çeyrek saniyelik dilimlerle, her dilimde tutulan ve serbest eklemler, sürücülerin hedefi ve torku.
Dört ayrı neden çıktı:

1. **Bağlı eklem hiç tutulmuyordu.** Dişli, kayış ya da vidayla bağlı eklem duruyor olsa da her alt adımda çözülüyordu: duran
   araçta dört teker, kardan ve (kayışlı direksiyonda) iki aks.
2. **Servo kolu ilk direksiyon hareketinden sonra bir daha tutulmuyordu.** Servo orantılı bandının içinde, hedefine 1,5° kala
   duruyor: 68,2 mN·m ile itiyor, kendi dişli sürtünmesi 68,2 mN·m tutuyor. Kural "hız isteyen sürücü tutulmaz" diyordu; sürücü
   bir sönümleyici olduğu için dururken yalnızca o hızın torkuyla iter. Servo kolu serbestken (iki paralel menteşeli halka
   çözülürken) gövde maliyeti çeyrek saniyede 0,050 s'den 0,083 s'ye çıkıyordu.
3. **Duran motor dişlileri üzerinden geri döndürülemiyordu.** Motorun mili tutulunca, miline sabitlenen parça için çizilen menteşe
   de motorun katı gövdesinin içinde kalıyor, o menteşeye dişliyle bağlı tekerler gövdeye kilitleniyordu. Tekerlere gelen hiçbir
   çekiş motora ulaşmıyor, sürücü 0 yük okuyordu (testte: 8 mN·m altında teker 0,0000 rad döndü; çözülen takım 4,36 rad).
4. **Yerin tepkisi yük sayılıyordu.** Tekerler tutulunca yerin dört tekere itişi kendi içinde dengeli bir düzene oturuyor: aks
   çevresinde 0,3 mN·m'ye varan, kalıcı, teker yatağının tuttuğu 0,08 mN·m'nin üstünde. Teker dönebildiği an bu yük yok; yük
   diye alınınca takım 50 ms'de bir tutulup bir adım sonra bırakılıyordu.

Kural (`Mechanics/PhysicsScene.HeldJoints.cs`, `[tutulan-takim]`):

- **Takım.** Birbirinden bağımsız hareket edemeyen eklemler tek takımdır: bir bağın iki ucu ve aynı iki katı parça arasında aynı
  doğru çevresinde dönen (aynı yönde kayan) eklemler. Takımın hepsi 50 ms durunca birlikte tutulur, birlikte bırakılır. Bağları
  kendi üstüne kapanan ya da yere bağlı bir ekleme bağlanan takım tutulmaz (eskisi gibi çözülür).
- **Duruş denetimi.** Uçlardan içeri: her eklemin yükü, sürücüsünün itişi ve kendi tutucuları (sürtünme, hız istemeyen katı
  sürücü, dayama) düşülünce kalan, takımın ilk eklemine giden bağa kalır. Bağın geçirebildiği çekiş aralığı: katı bağ her
  çekiş; boşluklu bağ yalnız dokunan yanağın ittiği yönde (yanağa 10 µrad kala dokunuyor sayılır); gerilen kayış gerilmesinin
  verdiği tek değer; verimi η olan bağ çekişinin (1/η − 1) katını kendisi tutar. Aralık boş kalırsa takım o adım bırakılır.
  Tutulurken sürücülerin torku ve bağların yükü, her bağ en az çekişi taşıyacak biçimde yazılır (motorun yük geri beslemesi
  bundan gelir).
- **Sönümleyici sürücü.** Hıza doğru sönümleyici olan sürücü dururken `sönüm × hedef hız` ile iter (en çok torkuna dek).
  Durmuş sayılan hızın (1 mrad/s) altındaki sürünme durmadır: itiş payı `sönüm × 1 mrad/s` kadar aşabilir.
- **Yer.** Bir parçası hareket edemeyen bir şeye basan takım eklem eklem tartılmaz. Çözücü onu durdurmuştur; yer dışında bir
  şey değişene dek durur: bir eklemin yerin payı çıkarılmış yükü (tutucuların binde biri), gövdesinden yer dışındaki her şeyin
  istediği kuvvet ve tork, tutucuların toplamı, bir sürücünün itişi (eklemin kendi tutucuları almıyorsa). Gövdeden istenen
  kuvvetteki değişimi yer, üstünde duran eklemlere geçirir; her biri bunun, kendi tutucusunun yerdeki koluna bölümü kadarını
  kendisi tutar (teker yatağının sürtünmesi bölü teker yarıçapı), birlikte yuvarlandıkları için toplamı sayılır; torkta bu,
  eklemin gövde merkezine uzaklığıyla çarpılır. Ölçülen araçta 20 mN ve 1,4 mN·m: kablo halatlarının gövdeyi adımdan adıma
  0,4 mN·m oynatması takımı bırakmaz (yalnızca on binde birlik payla bırakıyordu; 364 gövdeli dünyada boşta 1,14×'ten 0,82×'e
  düşmüştü, şimdi 1,21–1,24×). Değişince bırakılır, hareket edip etmeyeceğine çözücü karar verir. Gövdesine başka takımlar
  katılıp ayrıldıysa yükler yeniden alınır.
- **Bekleyiş.** Yükleriyle bırakılıp da 50 ms boyunca hareket etmeyen takım iki katı bekleyişten sonra yeniden alınır
  (50 ms … 3,2 s).

Ölçülen (başsız, yazılım ve devre açık; ölçüm kurucusuyla kurulan araç, 53 gövde; gövdelerin çözümüne giden süre, çeyrek saniye
başına):

| Durum | Önce, taklit / kayış | Sonra, taklit / kayış |
|---|---|---|
| Boşta, sürüşten önce | 0,028 / 0,039 s | 0,013 / 0,013 s |
| Tam gaz, düz | 0,050 / 0,065 s | 0,047 / 0,048 s |
| Yarım gaz, dönerken | 0,083 / 0,100 s | 0,063 / 0,101 s |
| Durduktan sonra | 0,042–0,048 / 0,099 s | 0,058 s (4 s, sonra 0,012) / 0,012 s |
| İkinci kalkış, tam gaz | — | 0,047 / 0,028 s |

Boşta bütün evre 3,2× / 2,9× gerçek zamandan 3,9× / 3,9×'e çıktı. Kayışla direksiyon, beş evrenin toplamında taklit eklemli
sürümden %15 uzun (ikinci turda %2); dönüş evrelerinde %20–25 uzun (kayış tekerin kuvvetini servoya geri taşıdığı için servo
dönüş boyunca çalışıyor), durunca ondan hızlı.

Ölçülen aracın dosyalarının kopyalarında (benzetilen süre / geçen süre; yükleme 3,4 s ve 6,3 s; ikinci turun dönüşlerinde ısıl
görüş atışları var):

| Evre | Kapılı dünya, ilk tur | ikinci tur | Kablolu dünya (364 gövde, halat kablolar) |
|---|---|---|---|
| Boşta | 3,71× | 3,81× | 1,21–1,24× |
| Tam gaz (15,1 km/sa) | 2,00× | 2,38× | 0,65× |
| Yarım gaz, sağa ve sola | 1,09× / 1,12× | 0,88× / 1,00× | 0,53× / 0,52× |
| Gaz 0 | 2,06× | 1,95× | 0,71× |

Bilinen sınırlar:

- Taklit eklemli direksiyonda araç durduktan sonra akslar yaklaşık 4 s tutulmuyor: taklit sürücüsü lastiğin sürtünmesine karşı
  3,7–4,7 mN·m ile itip hedef hızı 0,01 rad/s dolayında kalıyor. O sürede teker takımı alınıp bırakılıyor (gövde maliyeti
  0,058 s; önce 0,045 s). Sonra hepsi tutuluyor.
- Yere basan takımda eklemlerin tek tek yükü okunmuyor: motorun okuduğu yük, takım son çözüldüğündeki yüktür.
- Ölçüm betiğinde ilk kalkışın ilk çeyrek saniyesi 3 kat pahalı görünür: ilk kez çalışan çözücü yollarının derlenip ısınması
  (kademeli derleme kapatılınca yok). Uygulamada bir kez olur.

### Isıl görüşlerin atılması (`[gorus-paralel]`)

Aynı ölçümün ikinci turunda çıktı: motor ısınıp parçalar arasında yarım kelvin fark oluşunca (yaklaşık 11 s sürüşten sonra)
parçaların birbirini ne kadar gördüğünü veren ışınlar, direksiyon ya da tekerler gövdeye göre her kıpırdadığında yarım saniyede bir
yeniden atılıyor. 53 parçalı araçta 366 bin ışın tek iş parçacığında atış başına 0,47 s tutuyordu (ilk atış 0,7–1,0 s):
dönerken saniyede iki atış, benzetimin geri kalanı kadar. Her parçanın ışınları artık bir iş parçacığının kendi işi; gördükleri
parça sırasıyla birleştirildiği için toplamlar tek iş parçacığındakiyle bit bit aynı. Atış başına 0,09–0,13 s (ilk atış
0,3–0,4 s); dönüş evreleri ikinci turda 0,6×'ten 0,88–1,00×'e çıktı.

Kalan: 364 parçalı dünyada atış hâlâ 0,5–1,7 s (2,5 milyon ışın, her ışın bütün gövdelere tek tek bakıyor); ikinci turda evreler
0,25–0,58×. İki yol ölçülmeden seçilmedi: ışınları yalnız odadan farklı sıcaklıktaki parçalardan atmak (soğuk parçaların payı
karşılıklılıktan gelir) ve atış aralığını görüşlerin gerçekten ne kadar değiştiğine göre uzatmak.

**Sürüşte takılma (20 Aralık, `01f1424f` üzerinde ölçüm).** Uygulamanın sürüş tezgâhında (araba kopyası, sırayla adım, 24 s)
koşunun bir kare süresinden uzun durduğu yerler artık nedenine göre sayılıyor (`durmalar` satırı, `[durma-sayimi]`): 20 ms ve
üstü duruşların hemen hepsi ısıl görüşlerin atılması, 24 s'de 7–8 kez, her biri 41–45 ms (ortalamada "ısı 30 ms/s" olarak
görünüyordu; en uzun duruşu tek başına veren satır da hep bunu gösteriyordu). Atış başına 43 düğüm, 14 ılık parçadan 53 440
ışın, ışın başına 4–5 µs, işlemci süresi 205 ms; sekiz iş parçacığında duvar süresi en yavaş tek parçanınki kadardı (ön aks:
6144 ışın, 25–31 ms).

- `[gorus-yuz]` Atış artık yüz yüz paylaştırılıyor ve bütün çekirdeklerde koşuyor (`WorkTeam.Wide`); her yüzün ışınlarının
  ne gördüğü sırasıyla tutulup sonra tek iş parçacığının toplayacağı sırayla ekleniyor (toplamlar bit bit aynı; altın izler
  değişmedi). Tutulan sayfalar atıştan atışa saklanıyor (her atışta bir megabayt yeniden ayrılınca çöp toplayıcının orta
  kuşak geçişleri 2'den 9'a çıkmıştı). Duruş 41–45 ms → 29–33 ms.
- `[donen-gorus]` Yerinde dönen parça (iki atış arasında bir turdan fazla: 12,6 rad/s) görüşleri yeniden attırmıyor: yeniden
  atılsa o an hangi yüzünü gösteriyorsa onun görüşü olurdu, duran görüşten daha doğru değil. Silindir ve küre için bu zaten
  vardı; ağ ya da zarf biçimli dişli, mil, pervane için yoktu (bu arabanın tekerleri silindir, onda fark etmiyor).
- Ölçülüp bırakılan: çöp toplayıcının `SustainedLowLatency` kipi durdurarak yapılan tam geçişi önlemedi (neden: küçük nesnelerin
  bütçesi, sıkıştırarak, 187 MB; koşunun 9. saniyesinde bir kez, 55–62 ms).

- `[gorus-artimli]` (20 Aralık, sonra) Parçalar birbirine göre oynadığı için yeniden atılırken her parçanın ışınları
  saklanıyor ve yalnız o parçaya göre yerinden oynamış gövdelere soruluyor: onlardan birine değmiş ışın yeniden atılır;
  öteki ışınlara yalnız "oynayanlardan biri artık değdiğin şeyin önüne geçiyor mu" diye sorulur (yalnız oynayan gövdelerin
  kutu ağacında, eski değme uzaklığına kadar); hiçbir şeyin kendisine göre oynamadığı parçanın ışınlarına dokunulmaz.
  Sıcaklığıyla yeni biçim almış gövde (genleşme) oynamış sayılır, kendi ışınları baştan atılır. Yirmi atışta bir hepsi baştan
  atılır (durma payının içinde sürünen parçalar birikmesin). Duran gövdeler tam duruyorsa sonuç bütün ışınları baştan atmakla
  bit bit aynı (`RadiationExchangeTests.ViewsCastAgainOnlyWhereAPartMovedAreTheViewsCastAnew`: plakalar arasına sürülen
  perde, 15 680 ışının 6917'si yeniden atıldı, 8763'üne yalnız perde soruldu; sıcaklıklar ve akılar eşit). Arabada 20 ms'yi
  geçen ısı duruşu koşu başına 7–8'den 2'ye indi (biri ilk atış), ısının payı 30 → 23 ms/s.

**Kalan (sırayla).** (1) İlk atış ve yirmide bir yapılan tam atış 30 ms duruyor: görüşleri o anın pozlarının kopyasından
koşunun yanında atıp sabit bir simülasyon gecikmesiyle uygulamak (belirlenimci, duruş yok).
(2) Koşarken saniyede 113 MB ayrılıyor (koşunun iş parçacığı 40, arayüz 67: kare başına ~420 kB); saniyede 6 kısa çöp geçişi
bundan. Arayüzün payının büyük adayı her karede yeniden kurulan kablo ağları: gövdesiyle taşınan telin biçimi gövdede
değişmiyor, dönüşümle çizilebilir. (3) Arayüzün kilidi 60 ms tuttuğu kareler bulundu ve kapandı (`[kumanda-tarama]`): gerçek kumandası olmayan dünya her karede "takıldı mı" diye soruyor, iki saniyede bir bilgisayarın bütün HID aygıtlarına ve dört XInput yerine çizen iş parçacığında bakılıyordu (çoğunlukla 11 ms, bazen 63 ms: koşuların yarısında en uzun kilit tutuşu). Bakış artık arka planda; üç sürüşte en uzun tutuş 13–16 ms.

Testler: `HeldTrainTests` (8): dişli çift, dişlileri üzerinden geri döndürülen motor, kendi sürtünmesine karşı iten servo,
boşluktaki teker, yükünü tutan ve tutmayan vida, yerde duran araba, bekleyiş. 51 örnek dünya 2000 adım sonunda bit bit aynı.

## Açık modeller ve sürüşte kablolar (19 Aralık)

Uygulamada, kumandayla sürülen 54 parçalı arabada (25 halat kablo) simülasyon gerçek zamanın 0,39 katında kalıyordu: kablolar
simüle edilen saniye başına 1,13 s (%45), devre 0,60 s, katı cisimler 0,55 s. Kareler akıcıydı (161 FPS); yavaş olan koşunun
kendisiydi. Araba dururken bile kablolar saniye başına 1,1–1,4 s istiyordu.

**Kök neden.** Gövde panellerinin modelleri su geçirmez değil (her birinde tek üçgen eksik: 3 sınır kenarı). Su geçirmez olmayan
model parçalara bölünmez, tek dışbükey zarfı olarak çarpışır. Yan panelin, tavanın, davlumbazların, stop ve menteşelerin zarfları
aracın içini dolduruyor: 25 kablonun 25'i de "açık yolu yok" diye zarfların içinden serilmişti (birinde 68 mm), her adımda on
zarf birden itiyor, hiçbiri durmuyor, hiçbiri taşınmıyordu. Zaman da bu zarfların yüzlerinde gidiyordu (tel parçası başına her
zarfın bütün yüzleri).

**Kararlar.**

1. `[acik-kabuk]` Açık modelin zarfı gövdeler içindir. Tel, modelin kendi yüzeyiyle karşılaşır: üçgen ağacı (`MeshBvh`), iki
   yandan (`CollisionShape.Surface`, `TwoSided`; `SceneBody.WireShape`). Halat, yol bulucu ve fiş çıkışı bunu sorar. Yüzey ilk
   kablo sorduğunda, model başına bir kez kurulur.
2. Yüzeyin içi olmadığı için kesişme geri alınmalı, itilemez: bir yüzde duran parçacığın kayması yandaki yüzde biter; bir
   parçada durdurulan parçacık öteki parçalara yeniden sorulur (en çok üç tur); uçları kenarın iki yanında kalıp yüzeyi kesen tel
   parçası, o alt adımdaki hareketinde kesmediği son yere döner (altı yarılama).
3. `[gecit]` Tel bir parçanın ancak içinden serilebiliyorsa parçada orada bir delik vardır (`CableRope.OpenPassages`, serimden
   sonra, yatışmadan önce): parçanın kendi çatısında bir yer, duvarın normali ve telin 2 mm payı. Deliğin içindeki tel o parçayla
   karşılaşmaz, geri kalanı karşılaşır. Yüzeyi alt adımın başında da kesmiş bulunan parça için de delik açılır: çözücünün kaçırdığı
   bir kesişme sonsuza dek iki yandan itilmez.
   - **Tutuş** (`HoldPassages`): telin deliğe en yakın noktası ortasından 0,5 mm'den uzağa gitmez; XPBD kısıtıdır (çarpanı alt adımda
     birikir, kenar bir tel parçacığının verdiğinin 0,15'i kadar verir), uzunluk ve eğilmeyle birlikte çözülür. İtiş tele diktir: tel
     delikten kayar. Yaklaşan parça her seferinde ancak bir komşusuna geçer.
   - **Denenip bırakılanlar.** Telin duvarın düzlemini kestiği yeri tutmak: tel duvara yakın eğimle geçerken kesişme aşırı duyarlıdır,
     bir ilmeği düzlemi başka yerde kesince delik oraya sıçradı (sarsılan arabada 77 m/s). Kesen iki parçacığı parçadan muaf tutmak
     (0.15.11'e kadar): geçiş duvarda telin sarkmasıyla 14 mm, taşınan fişle 44 mm gezdi, çekilen tel kayamadı.
   - Fişinin yuvası deliğin içinde olan teli yuva tutar, delik ayrıca tutmaz. Fişi çıkmış uç delikten geçince delik teli bırakır.
4. `[yumusak-ivme]` Taşınan telin hissettiği ivme 20 ms üzerinden alınır ve son sorulduğundan beri geçen süreye bölünür (uyuyan
   tel sorulmuyordu: iki saniye önceki hız tek adıma bölününce bin g okunuyordu).
5. `[siper]` Telin kendi gövdesinin duvarı arkasındaki yabancı parça yakın sayılmaz; zemin de öteki parçalar gibi 5 mm'de sayılır.
6. `[uzak-govde]` Her tel parçacığına, yakın gövdelerden hangilerinin erişim dışında olduğu (yarı parça boyu + yarıçap + 4 mm)
   bir kez sorulur; tel ile gövde birbirine göre 4 mm oynayana dek o gövde o parçacık için sorulmaz. Ölçü, telin takılı olduğu
   parçadan ve ikisi de telin son adımındaki yerinde alınır (gövdeler bir adım ileride: ilk yazımda şimdiki yerleriyle
   karşılaştırılınca 11 m/s'deki kutuda tel kapağın içinden geçti; `CableRouteTests` yakaladı). Sonuç bit bit aynı
   (`CableRope.KeepFar`).
7. `[siki-kanit]` (20 Aralık) Erişim dışı sayılmak için parçacığın yarı parça boyu + 4 mm açıkta durması gerekiyordu: santimlik
   parçalı telde bir santim. Model arabanın içinde hemen her panel tele bundan yakın; adımlanan telin sorduğu parçaların yarısı
   panelden 6 mm'den uzaktaydı ve her geçişte her biri için bir ışın ile bir uzaklık araması yapılıyordu. Artık bulunan
   uzaklığın kendisi saklanıyor: bir noktasına d₁, h ötedeki bir noktasına d₂ uzaklıkta duran yüzey aradaki doğruya
   (d₁ + d₂ − h)/2'den fazla yaklaşamaz. Bir ucu erişimde olan parça ortasından bir kez daha sorulur; bu sınır, telin
   yarıçapı düşüldükten sonra, tel ile gövdenin o zamandan beri oynamış olabileceği kadardan 2 mm (`RoomKept`) fazlaysa parça
   sorulmaz. Parçacık da kendi uzaklığıyla aynı kuralla atlanır. Adımın getirebileceği pay hızdan değil, son adımda gerçekten
   gidilen yoldan da alınır ve tel serilirken kural kapalıdır: serilen tel duruştan bir adımda milimetrelerce oynar, hızı bunu
   haber vermez (ilk yazımda araba yüklenirken 24 karşılaşma kaçtı ve sürüş adım adım ayrıldı; yalnız yeni kuralın atladığı
   her karşılaşmayı yine de sorup teli oynatanı yazan geçici bir denetimle bulundu).

**Ölçüm** (arabanın dünyasının bir kopyası, başsız, halat kablolar açık, yazılım ve devre açık; gerçek zamanın katı):

| Evre | Önce | Sonra |
|---|---|---|
| Boşta | 0,48–0,54 | 3,4–3,5 |
| Tam gaz | 0,51 | 1,0–1,3 |
| Yarım gaz, dönüş | 0,44–0,51 | 0,65–0,82 |
| Gaz bırakıldı | 0,43 | 0,9–1,25 |

Kablolar: boşta saniye başına 1,35 s → 0,01 s (25 kablonun 25'i uyuyor); sürüşte 0,7–1,1 s → 0,25–0,30 s. Açık yolu olmayan
kablo 25 → 2. Adımlanan bir halatın adımı 190–250 µs → 65–85 µs; karşılaşmaların %81–95'i sorulmuyor.

**Kalan.** Yarım gazda en büyük pay artık devre (PWM: simüle saniye başına 0,5 s). Sürüşte halatların üçte biri hâlâ adımlanıyor
(ivme değişirken sallanıyorlar); paralel dağıtımın kendisi adım başına ~150 µs. Tekerin davlumbazın içine 1–2 mm girdiği yerde
siper işlemiyor (model çakışması). Açık modelle sıvı, buhar ve kumaş hâlâ zarfla karşılaşıyor.

**Sürüşte adımlanan teller (20 Aralık, `d87586e0` üzerinde ölçüm).** Adımlanan bir halatın adımı 76–105 µs; bunun 47–64 µs'si
açık (kapalı olmayan) ağlarla parça sınaması: adım başına 42–52 sınama, her biri bir ışın (0,9 µs) ve bir uzaklık araması.
Denenip ölçümle elenenler:

- Dönen parçalar (tekerlekler, miller) kanıtlarını her adımda yitiriyor, ama payları küçük: parça sınamalarının 47 µs'sinin
  2 µs'si. Onlar için ayrı bir kanıt yazılmadı.
- Teli hareketli parçalardan uzak sermek (dal `uzak-doseme`, itilmedi): arka sinyal teli kardan milinin 0,5 mm yanından
  kalktı, ama taşınan tel sayısı artmadı (23 → 22). Teller hareketli parça yüzünden değil kendi salınımından adımlanıyor.
- Sürüş boyunca adımlanan iki tel 283 ve 290 mm'lik gevşek arka sinyal telleri: gövdeye göre 10–16 mm/s ile oynuyor,
  0,2 s içinde 2 mm (en çok 5–7 mm, gaz bırakılınca 21 mm) geziniyorlar. Adımlanmaları doğru; öteki 23 tel taşınıyor.

`[siki-kanit]` ile aynı arabada kabloların süresi (ana dal ile sırayla üçer koşu, ortalama): tam gaz 0,39 → 0,34 s, yarım gaz
sağa 0,36 → 0,31 s, sola 0,35 → 0,30 s, gaz bırakılınca 0,53 → 0,47 s (%11–14). Sürüş adım adım aynı (devrenin alt adım
sayıları dört evrede de eşit: 25 242, 35 822, 38 362, 28 002).

Testler: `OpenModelWireTests` (14; `AWireBesideOpenPanelsLiesAlikeLeavingItsPiecesOut` yeni kural için).

## Sıra

1. Yalnız elektrik kablo: motor, başsız koşu, API, denetçi, kılavuz.
2. Çarpışma şekli: motor, denetçi, kılavuz.
3. 364 parçalı dünyada ölçüm: kablolar yalnız elektrik, iç parçalar `none`.
