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
- **Esnek gövde ve buhar.** Adımla birlikte esnek gövdenin parçaları ve buharlı havanın hücreleri 1, 1,5, 2 ve 3 kat incelir (`AnalysisSettings.Refine`);
  gövdenin en büyük eğilmesi ve gerilmesi de %5 içinde kalmalıdır. 200 × 150 × 1 mm'lik konsol levha 130 parçada durur: ucu 1,736 mm, 247 parçayla 1,739.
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

## Üçüncü dilim: gerilme ağdan bağımsız

Plan, zorlanan parçanın ağını inceltmekti. İnceltince görülen: bildirilen en büyük gerilme çoğu parçada ağın kendisiydi.

27 kuru dünyada yüklü parçaların en zor anı, 350'den 11 200 hücreye kadar altı ağda çözüldü. Önceki motorda akmanın %1'inden çok
zorlanan 28 parçanın 5'inde 700 hücrenin sayısı en ince ağınkinin %5 içindeydi; 44 parçanın 25'inde iki katından çok sapıyordu. Üç
nedeni vardı:

- **Temas yükü ağa yayılıyordu.** Her temas noktasının kuvveti 1,5 eleman boyu içindeki düğümlere dağıtılıyordu: eleman küçüldükçe aynı
  kuvvet daha dar yere biner, gerilme sonsuza büyür (servo kolun tabanı 8,8 mm elemanla 0,06 MPa, 2,8 mm ile 2,3).
- **Eksendeki eklem yükü birkaç düğüme düşüyordu.** Eklemin yükü parçanın orta genişliğinin yarısı kadar uzağa yayılır; yuvarlak ya da kare bir
  parçanın ekseninden yüzeyi tam o kadar uzaktadır. Yük, yüzeye bir saç teli daha yakın kalan birkaç düğüme biniyordu (mini drone motoru 2,4 →
  31 MPa; doğrusu 0,09).
- **Atalet dengesi yuvarlak parçada açıktı.** Atalet momenti düz kenarlı elemanlardan, atalet kuvveti eğri kenarlılardan hesaplanıyordu; %1'lik açık,
  çözüm sırasında parçayı tutan üç düğüme biniyordu. Mesnet tepkisi oranı kuvvetleri vektör olarak topladığı için bunu göstermiyordu.

Yeni kural (`ElasticModel.Touch.cs`):

- **Yüz yüze temas, değen yüze.** Kayıt her temas noktasının hangi gövdeyle, hangi düzlemde olduğunu da tutar; aynı kesintisiz yüzün noktaları birlikte
  alınır (masanın dört ayağı dört ayrı yüzdür). Kuvvet, noktaların çevrelediği alanın, ağırlık merkezi kuvvetin geçtiği yer olan parçasına eşit
  basınçla yayılır: ortadan yüklenen yüzün hepsi, kenarından yüklenenin kenar boyu bir şeridi.
- **Kenar ve nokta teması, parçanın oradaki kalınlığının yarısı kadar çevreye.** Daha dar yerdeki ezilme temasın kendi gerilmesidir, kalınlık taşımaz; kaynaklı
  levhaların yapısal gerilmesi de 0,4 kalınlıktan ötede okunur (IIW).
- **Eklem, bağlandığı yerin çevresine**, uzaklık yüzey boyunca sayılarak.
- Düğüm kuvvetlerinin toplamı ve momenti her ağda tam yükünkidir; yer değiştirme parçanın kendi ortalama yerinden ölçülür.

Aynı ölçüm yeni kuralla: akmanın %1'inden çok zorlanan parça 28'den 17'ye indi (öbürleri ağın sahte tepesiydi), 12'si en ince ağın %10 içinde; yer
değiştirmede iki kat sapan kalmadı (17 parçaydı).

**Ağ kendiliğinden oturur.** Otomatik doğrulukta, dayanımının %5'i ile %125'i arasında zorlanan parçanın en zor anı, tepenin çevresinde yarı boy elemanla
yeniden çözülür; tepe %5'ten az değişene kadar orada incelir, sonra bütün anlar o ağda bir kez çözülür. İlk denetim tutarsa ağ olduğu gibi kalır.

| | Önce (700 hücre) | Otomatik | Sekiz kat ince ağ, tepede yine inceltilmiş |
| --- | --- | --- | --- |
| araba plakası (%13) | 6,67 MPa | 6,67 (fark %0,5) | 6,68 |
| planör kabini (%37) | 4,42 | 4,42 (%0,1) | 4,42 |
| mecanum şasesi (%9) | 6,31 | 6,31 (%0,8) | 6,26 |
| su roketi kanatçığı (%33) | 1,25 | 3,90 (%3,3) | 3,86 |

- Eşiklerin nedeni süredir: %1'den başlayınca SCARA tutucusu (dayanımının %1'i) ve kat kat kırılan roket kanatçıkları render'ı 4 → 15 ve 8 → 46 saniyeye
  çıkarıyordu. %5'in altında üç katlık hata bile karar değiştirmez; akmanın ötesinde doğrusal çözümün sayısı gerilme değildir.
- Farkın her turda yarılanması, yükün yerinin ağdan ince olduğunu; aynı kalması tekilliği gösterir: 90°'lik keskin iç köşede her yarılanmada 1 − 2^−0,4555 =
  %27,1, ölçülen %27,0. Böyle parça eski ağında bırakılır ve "ağla yakınsamıyor" yazılır.

**Bir parçanın anları birkaç çözümden kurulur.** Gerilme yükte doğrusaldır; 30 anın yükü çoğu parçada binde bir hatayla 3–9 temel yükün toplamıdır (ağırlık,
atalet, eklem kuvvetleri). Yalnız onlar çözülür. Temas noktası dolaşan teker ve bilyede hepsi gerekir. 2 saniyelik otomatik render, on dünyada, bu dilimden önce ve sonra:
ikisi de 59 saniye; tek tek en çok su roketinde artıyor (2,9 → 6,4).

**İçi boş parçalar (`boru-gerilme`, 16 Aralık).** `tube.wall` taşıyan bir parça (bardak, kâse, boru, kâğıt roket gövdesi) fizikte halka ve tabandır, ama gerilme
onu dışındaki dolu silindir olarak çözüyordu: bardakta 73 cm³ cam yerine 385 cm³, 0,11 MPa yerine 0,0045. Artık `TubeSolid`'dir ve kendi ağını alır
(`TetMesh.Tube.cs`): daire üçgenlenir, yükseklik boyunca aynı üçgenler üst üste konur, cidar iki (uzun ve çok ince boruda bir) ikinci derece katmandır, kenarlar gerçek
daire üstündedir. Yerel inceltme ve ağ seçimi aynı yoldan sürer. Sınaması: serbest cam halkanın oval titreşimi 1437 Hz (kuram 1432), çekilen boruda F/A.

**Kutu kabuklar (`kabuk-gerilme`, 17 Aralık).** `shell` taşıyan bir kutu fizikte taban ve ona kaynaklı dört duvardır; gerilme yalnız tabanın gövdesini alıyordu.
`PartOf` artık beşini tek katı olarak verir, `LoadsOnPart` beş gövdenin yüklerini tabanın çerçevesinde toplar ve köşe kaynaklarının iç kuvvetlerini atar. Kutuya sabitlenen bir
parça (vidalı kapak, duvara ya da tabana bağlı kart) ona en yakın duran yüzeylerden tutunur: yükü oralara, toplamı ve momenti aynı kalacak biçimde paylaşılır.
Ağı kendi yüzeylerine oturur (`BoxShellSolid`, `TetMesh.BoxShell.cs`): çizgiler her yüzeyde ve delik kenarındadır, cidar iki hücredir. Eşit hücreli ağ, hücrenin yedide
birinden ince cidarı görmüyordu; rastgele 200 kutunun üç hücre boyundaki ağlarından üçte birinde hacmin %3'ünden fazlası eksikti, çoğu boştu.

**İnce düz cidarlı modeller (`ince-gorus`, 17 Aralık).** Aynı eksik çizilen ve içe aktarılan kutularda da vardı. `ThinWalls` parçayı hücrenin dört yüzde biri adımla tarar;
görülmeyen cidarlar parçanın %5'inden fazlasıysa ve eksenlerine düz bakıyorsa ağ o incelikte kurulur. `CellFor` boyu seçer: cidarın altı katı, eleman sayısı on beş bini
aşarsa daha uzun. Ağ üreticisi istenen boya uyar, boyu çağıran seçer; yoksa ağ doğrulaması aynı ağı kendisiyle karşılaştırırdı.

**Dönel parçalar (`donel-ag`, 17 Aralık).** Basamaklı hücreler yuvarlak bir yüzü ancak çok sayıda küçük hücreyle izler: planörün 2 mm itme çubuğu 1,35 mm hücrede
kareye dönüyor, 1 mm cidarlı bardak hiç ağ almıyordu. Bir eksen çevresinde dönel parçanın kesiti (`Section`, bir hücre kalınlığında katı) her parçanınki gibi
hücrelere bölünür, kaçan cidarlar `CutThinWalls` ile enine kesilir, iki yanı boş tek hücrelik cidar ikiye bölünür. Kesitin her dikey çizgisi eksen çevresinde bir halka
olur; halkadaki düğüm sayısı dışta aralığı hücre boyu tutar, içe doğru sıklaştıkça yarıya iner, ortası yelpazedir. Kesitin tutulan her hücresi iki halkası arasındaki
prizmalara, her prizma köşe sırasına göre üç dörtyüzlüye döner (`TetMesh.Revolved.cs`). Eksen `TurnedAbout` ile bulunur: silindirin kendi ekseni; başka bir parçada
sınır kutusunun ortasından geçen üç eksen denenir, uzaklık kesitin 24 × 24 noktasında on iki açıda yarıçapın %3'ü içinde aynı kalmalıdır. Örnek açılar arasına düşen
bir delik bunu geçebildiği için üçgenle gelen parçada her yüzün eksenden dışarı ya da eksen boyunca baktığı da denetlenir. Bu yola altı hücreden ince silindir ve
hücrenin bir buçuk katından ince yuvarlak cidarlı dönel parça girer; geri kalan parçaların ağı değişmez.
Eşik hücre boyuna bağlı olduğundan, çapı altı ile on iki hücre arasında kalan çubukta ağ doğrulamasının ince ağı ızgaralı, iri ağları halkalı çıkar;
doğrulama o zaman ızgaranın hatasını gösterir, olduğundan küçük göstermez.

**Kalınlaştırılmış tabakalar (`tabaka-ag`, 17 Aralık).** Kenarları yuvarlatılmış ince cidarlı bir kutuda ızgara her kavisi üç eksende cidarın üçte biri
boyunda basamaklarla izler; bu çizgiler bütün parçayı boydan boya geçer. 100 × 60 × 30 mm, 1,5 mm cidarlı, 6 mm yuvarlatılmış kutu 44 bin eleman ve 4,5 GB
tuttu. Üçgenle gelen bir parçanın her yüzünden içeri bir ışın atılır; parçanın en küçük ölçüsünün dörtte birinde karşısına bakan yüze çarpan, ve kalınlığı
yüzlerin yarısının kalınlığının iki katını geçmeyen yüz cidardır. Cidar yüzleri 60°'den keskin katları aşmadan parçalara ayrılır; birbirine bakan iki parça
cidarın %95'ini tutuyorsa ve geri kalan her yüz grubu iki yana da değiyorsa (ağız şeridi değer, bir kule yalnız bir yana) parça tek tabakadır (`SidesOf`).
Büyük yan `SurfaceRemesh` ile yeniden ağlanır. Bir kenarın boyu iki şeyle sınırlıdır: yakındaki özgün kenarlarda iki yüzün açısından bulunan eğrilik
yarıçapının 12°'lik payı (uzaklıkla yarı oranında büyür) ve kenarın kendi boyunca yüzeyin dönüşü, yani uçlarına yakın iki noktada ve ortasında altındaki
yüzlerin normalleri arasındaki açı, 12°'yi geçmez. Bir kavis boyunca kenarlar uzun, karşısına kısa olur. İçe aktarılan uzun bir kavis tepeden tabana ince
şeritlerdir, köşe noktaları yalnız uçlarındadır; boy isteği yalnız köşe noktalarında tutulduğundan kavisin ortası hiç inceltilmiyor, hücre boyunda kenarlar
kavisi bir adımda geçiyor, üstlerindeki prizmalar ters dönüyordu (60 rastgele kutudan dokuzu ızgaraya düşüyor, on üçünde en-boy 35–420 kalıyordu). Kenar
cidardan kısa, hücreden uzun olmaz; iki yüz arasındaki keskin bir kat boyunca giden kenarda dönüş ölçülmez (altındaki yüz iki yandan biri olabilir).
Bölme, birleştirme, çevirme ve yumuşatma her adımı üçgenin altındaki yüzeye göre denetler, önceki hâline göre değil; ayrı ayrı izin verilen küçük
dönmeler birikince üçgen ters dönüyordu. İki nokta ortada birleşince kalan da yer değiştirir, onun üçgenleri de sorulur (sorulmuyordu). Bölünen kenarın
yeni noktası yüzeye izdüşer, bir üçgeni çevirecekse kirişin ortasında kalır; kıymıklar sonda ayrıca temizlenir. Her düğümün karşı yana yolu açı
ağırlıklı normali boyunca karşı yanın uzaklığı kadardır (ağız kenarında karşı yanın en yakın noktası), komşularınkiyle yumuşatılır; iki katman prizmanın
her biri köşe sırasıyla üç elemana bölünür. Biri ters ya da yassı çıkarsa, ağın hacmi %8'den çok saparsa ya da en kötü elemanın en-boyu 50'yi geçerse yan
25° ile bir kez daha ağlanır (kavis karşısında kenarlar uzar), o da olmazsa ağ ızgaraya bırakılır. Kutunun ilk titreşimi hücreler yarıya inerken 289,0
Hz'e yakınsar; 12° ile 19,8 bin elemanla %0,4 içinde (20°: %0,7, 25°: %1,4, ızgara 44 bin elemanla %2,6 yüksek), 10 mm yuvarlatılmışınki %0,4 (25°:
%3,8). Rastgele 60 baskı kutusunun 56'sında en-boy 30'un altında kalır, kutu başına ağlama 3 saniye sürer. Kavis yarıçapı cidarın bir buçuk katına
yaklaşırsa iç kavis neredeyse bir noktaya toplanır; o parçalar ızgarada kalır.

**Kabuk boyu (`kabuk-boy`, 17 Aralık).** Eksen çevresinde dönen ince cidarlı bir parça halkalarda ağlanıyordu (`donel-ag`); kesiti eğri olunca
ızgara o eğri şeridi basamaklarla izler: 60 mm yarıçaplı, 1,5 mm cidarlı yarım küre kâse 59 bin eleman, titreşim çözümü 318 s ve 7,9 GB. Böyle bir
parça tek kalınlaştırılmış tabakaysa artık cidarından ağlanır; tabakanın yeniden ağlanmasında eğri yerdeki kenar, cidarın eğilme uzunluğu √(R t)'nin
yarısını geçmez (`SurfaceRemesh.ShellShare`; silindirin ucundaki yük bu uzunlukta söner, kubbenin ilk kipleri bunun birkaç katıdır). Yalnız 12°'lik
dönüş kuralıyla kâse 9 mm üçgen aldı ve %8 yüksek çınladı; hücre küçüldükçe 152,7 → 147,6 → 142,0 → 141,6 → 141,4 Hz. Kabuk boyuyla 16 bin eleman,
142,2 Hz (%0,6), 8,5 s ve 1,4 GB. Tabanlı bardaklar ve koniler tek tabaka değildir (yan ile taban arasındaki keskin kat yüzleri böler), halkalarda
kalır. 5 mm cidarlı boru iki yolda da aynı değere yakınsar (≈3443 Hz): tabaka %0,3, halkalar %0,5 yüksek.

**Gerçek bir baskı parçası (`ince-yerel`, `kose-ag`, 17 Aralık; denendi, gönderilmedi).** İçe aktarılmış bir baskı klipsi (1,8 cm³)
ızgarada 99 bin eleman alıyor, titreşimi 170 s ve 10,8 GB sürüyor. Neden ince cidar değil, iç köşe inceltmesi (`Grade`): her iç köşenin çevresinde
hücre üçe, hiç kavis görmeyen eksen her yerde ikiye bölünüyor, bölmeler bütün çizgi boyunca: 1.309 hücre 27.489 oluyor (tutucuda 20, pimde 13 kat).
Klipsin iç köşeleri keskin (60–100° katlı 16 cm kenar; 5–30° arası katlı, dilimlenmiş yuvarlatma yok). İki şey denendi. Yerel en uzun kenar bölmesi
(cidar ve köşe kutularında, sonra merkezi dışarıdaki tetler oyulur): tutucu 72→52 bin, ama düz 2 mm cidarlı kutu 39→224 bin (eksene düz cidarda
çizgiler cidar yüzüne oturur ve uzun hücre verir, eş yönlü küçük küpler pahalı), klips 99→250 bin. Keskin iç kenar yanında `Grade`'i atlamak: klips
99→78 bin, ama köşeler yüzeye oturmayınca derin çukur kalır ve dış döngü bütün parçayı 0,8 kat ince hücreyle yeniden ağlar (pim 10→21 bin). Izgaranın
sezgileri birbirine bağlı; içe aktarılan parçalar için kendi yüzeyinden içeri dolan bir ağlayıcı gerekir.

**Köşe inceltmesine bütçe (`kose-butce`, 18 Aralık).** Ayrı ağlayıcıya kadar bir sınır: iç köşe kesimleri parçanın kendi hücrelerini en çok dört
katına çıkarabilir (`TetMesh.GradeBudget`; 4000 hücreye kadar her zaman, `GradeFloor`: hücresi cidarı kadar kalın bir boru 45 hücrenin dört
katında hacminin %14'ünü yitiriyordu). Bütçe önce kendi yarıçapı olan yüzeye (delik, yuvarlatma) gider, keskin iç köşeye en son; yetmeyen
kesilmez. Kesilmeyen köşenin basamağı çeyrek hücreyi geçerse dış döngü parçayı her oyukta olduğu gibi ince hücreyle yeniden ağlar (bu
basamakları ölçümden ayırmak denendi: koninin gerçek oyuğunu da gizledi, bırakıldı). Baskı klipsi 99 binden 23 bine, titreşim 175 s / 11,9 GB'tan
6 s / 2,0 GB'a; ilk titreşimi hücreler küçülürken yakınsadığı değerin %1 yerine %3 üstünde. Tutucu 72 binden 27 bine, pim aynı. Kancalı
kollu, kökleri çentikli, tabanı delikli U klips (CornerBudgetTests): 30 bin yerine 18 bin eleman, ilk titreşimi 0,6 kat hücredekinin %1,3
üstünde (eski ağ %0,5). Bütçe tohumları yarıçap sınıflarıyla (hücreye göre çeyrek oktav) bütün olarak alır: tek tek alınca
yarıçapları son bitte ayrılan cidarlarda kesilecek yer sıçrıyor, birkaç milimetre kaydırılan boru 11 010 ve 4106 düğüm alıyordu (RandomStrengthTests). Delikli plakanın Kt'si ve konsol kökü değişmedi; hazır dünyalarda değişen parça: baskı tepsisi 24,5 binden 2,3 bin
elemana, trafik konisi 22 binden 19,7 bine, hacmi aynı (yakınsadığı değerin %1,8 üstü). Hücreler parçanın içindekilerdir: içi boş koni kutusunun
havasıyla sayılınca hiç kesilmiyor, hacmi %4 fazla çıkıyordu.

**İçi boş parçalar havada (`kabuk-hava`, 17 Aralık).** Hava da aynı şekli alır. Hücreden ince bir duvar hücre ortalarının arasında kalıp havayı geçirirdi; `PartGeometry.On`
duvarı içeri doğru bir buçuk hücreye kalınlaştırır, dış ölçü değişmez.

## Dördüncü dilim: sıvının adımı

Sıvılı iki hazır dünya Otomatik'te 14 ve 16 dakika sürüyordu. Sıvının adımı fiziğinkine bağlıydı: Hızlı'da 1 ms, Hassas'ta 0,1.

- **Hızlı'da 1 ms gürültülüydü.** Duran bardağın tuttuğu yük adımdan adıma 55–85 N arasında oynuyordu (doğrusu 64,4); iki basamak bu yüzden
  uyuşmuyor, render en inceye çıkıyordu. 0,5 ms'de en zor yük Standart'ınkinin %0,2'si içinde.
- **Hassas'ta 0,1 ms gereksizdi.** 0,25 ms ile su bardağında fark 0,02 mm, düşen kızgın taşta 0,24 mm. Şimdi 0,2 ms.
- **Sıvının kendisine bakılmıyordu.** Kızgın taşın sıçrattığı suyun merkezi 16 000 parçacıkta (0,5 ms) 3 mm, 40 000'de 6 mm yükseliyordu, ama karar yalnız katı
  parçaların yolundan veriliyordu. Artık merkezin yolu da karşılaştırılır; sıçrama kaotik olduğundan ölçütü yolun onda biridir.

2 saniyelik render: su bardağı 817 → 121 s (Standart'ta oturuyor), buharlı tencere 952 → 521 s (oturmuyor, söylüyor: sıçrama ve taşın çarpması adıma bağlı).

**Süresi (`sivi-hiz`, 16 Aralık).** Su bardağının 0,5 saniyelik render'ı, 15 çekirdek: Standart 54 → 20 s, Hassas (41 760 parçacık) 274 → 78 s.

| | Önce | Sonra |
| --- | --- | --- |
| Kurulum, Hassas | 117 s | 12 s |
| Adımlar, Hassas | 157 s | 66 s |

- **Kurulum.** Sıvı koşudan önce 1 ms'lik adımlarla yatışıyor, her adımda basıncı koşunun hassasiyetine kadar (40 tur) çözülüyordu; dinlenme ölçütüne de hiç
  varmadan 0,4 saniyenin sonuna kadar gidiyordu, çünkü parçacıklar yerlerinde hep biraz titrer. Artık yatarken %1 sıkışma yeter ve ortalama titreme aralığın
  kırkta birine inince durur; sonra kendi adımında, kendi hassasiyetinde aynı ölçüte varır. Bardak 160 ms sonra 0,02 mm içinde aynı yerde.
  Canlı dünyanın kurulumu değişmedi.
- **Çekirdekler.** Çözücünün takımı sekiz iş parçacığıdır, çünkü canlı dünyanın geçişleri mikrosaniyeler sürer. Render'ın 8000 parçacıktan büyük sıvısı
  bütün çekirdekleri alır (`LiquidBody.Cores`, `WorkTeam.Wide`); sonuç sayıdan bağımsızdır.
- **Basınç turları** komşuları dörder dörder alır (`LiquidBody.Simd.cs`); toplamlar tek tek yolun sırasındadır, sonuç bit bit aynıdır. Hızlı çekirdekte
  1,75 kat, verimli çekirdeklerde kazanç yok denecek kadar az (bölme ve karekök orada geniş değil).

## Beşinci dilim: darbe

Çözücü bir darbeyi bir alt adımda bitirir ve N·s verir; render onu adıma bölüp kuvvet sayıyordu. Sonuç adıma bağlıydı ve gerçekle ilgisizdi: çelik levhaya düşen
çelik bilyede 5,4 kN yerine 285 N, düşen PLA kutuda adımla 350–630 N.

- **Her yükün darbe payı ayrı yazılır.** Önceki sakin adımdaki yük çıkarılır; kalan, temas süresi kadar süren yarım sinüstür. Tepesi temas yayının v·√(k·m)'si
  (yuvarlak cisimde Hertz'in tepesi), süresi itmeyi veren (π/2)·J/F: sekme tepeyi değil süreyi kısaltır. Sekmeyecek kadar yavaş bir dokunuş (0,01 m/s üstü) da darbedir. Ekleme o anda, dayandığı yere kendi süresinde geçer: levhanın altındaki zemin darbe bittikten sonra cevap verir.
- **Her darbe temasın kurulduğu anda başlar.** İki köşe 1 ms arayla inince uzun adımda ikisi tek adıma, kısa adımda iki adıma düşüyordu. Süren darbe sonraki adıma taşınır.
- **Yük parçanın üstündeki yerindedir.** Temas noktası adım boyunca dünyada ortalanıyordu; 4 m/s ile seken çubukta adım sonunda parçanın 2 mm dışında kalıyor, yük
  köşenin başka yüzüne giriyordu (aynı yük, 20 ile 86 MPa arasında).
- **Parça salınır.** Gerilme, darbenin yarım sinüsüyle parçanın kendi kipleri üstünden (kip ivmesi yöntemi) bütün anlarda taranır; en zor an, parçanın o andaki ivmesi
  gövde kuvveti yapılarak (`SwingLoad`) yeniden durağan bir çözüme döner. Ağın oturması, dışa aktarma ve yakınsama denetimi olduğu gibi çalışır. Darbe ilk kipin üç
  periyodundan uzunsa kip aranmaz.

| Düşen parça | Önce, dört adımda | Şimdi, dört adımda |
| --- | --- | --- |
| çelik bilye → çelik levha, levhada | 1,01–1,03 MPa | 18,2 MPa |
| PLA kutu, 0,5 m | 13,6–18,4 | 21,7–22,0 |
| PLA çubuk, 0,5 m | 7,4–44,6 | 46,3–46,5 |

- **Vurulan parça esner.** Yarım sinüs rijit parçanındır. Parça kendi kipleriyle temas yayının üstünde adımlanır: kütle (J/((1 + e)·v), eklemlerin getirdiğiyle
  birlikte) yaya v ile gelir, parça bükülerek yol verir, kuvvet düşüp uzar. Robotun 0,5 g'lık pervanesi duvara değince 740 N, 68 µs yazılıyordu; 1,6 N, 33 ms.
- **Bağlı parçalar birlikte esner** (`PartAssembly`, `StressJob.Joined.cs`). Her parçanın serbest kipleri ile eklem yerlerinde kiplerinin dışında verdiği yol bir kez çıkarılır
  (artık esneklikli serbest arayüz kipleri: MacNeal 1971, Rubin 1975); darbe anındaki duruşla eklemlerde birleştirilip montajın kendi kipleri bulunur. Temas yayı
  bunlara karşı adımlanır, her parçaya eklemlerinin o anki kuvveti ve kendi salınımı döner. Teker bilyesinin kuvveti 730 → 480 N (taşıyan plaka eğiliyor), robotun
  motoru 173 → 1 MPa. Rijit yüküyle dayanımının kırkta birine ulaşmayan an olduğu gibi alınır.

Kuramla: serbest çubuğun ortasına darbede karşı yüz kiriş kiplerinin %5'i içinde (ilk periyodun 0,3, 0,8 ve 2,5 katı süreyle), bir kenara inen çubukta %3'ü içinde,
bilyenin kuvveti Hertz'in %2'si içinde.

İki yarım çubuk tek çubuk gibi: kuvvet 674'e karşı 675 N, gerilme %2, ilk üç eğilme kipi %4 içinde.

Kalan: darbe sırasında montajın değdiği öbür yerler (arabanın yerdeki tekerleri) yay sayılmaz. Köşeli cisimlerin temas süresi malzeme çiftinin tek bir sertliğinden gelir (çelik 2·10⁶ N/m), köşenin ya da yüzün biçiminden değil.

**Süresi (`kip-hiz`, 16 Aralık).** Darbe alan dünyalarda gerilmenin neredeyse bütün süresi parçaların kendi kiplerini aramaktı: 18 bin düğümlü
bir plakada 40 kip 13 s. Yöntem aynı (alt uzay yinelemesi), işleyişi değişti: sağ taraflar çarpanın içinden sekizer sekizer geçer
(`SkylineCholesky.Solve(b[], x[])`), vektörleri dikleştirme ve birleştirme çekirdeklere bölünür (`Numerics/Columns.cs`), daha çok kip istenince arama bulunanlardan
sürer. Araba 37 → 16 s, mecanum 29 → 11 s; on parçanın en büyük gerilmesi beş basamakta aynı, birinde son basamak bir fark etti.

Çarpanı belleğe sığmayan kompakt parçada (çelik bilye) her vektör her turda 10⁻⁸'e kadar çözülüyordu. Artık hepsi birlikte iner (LOBPCG,
`ElasticModel.ModalTogether.cs`): her turda vektör başına K ve M ile birer çarpım ve bir çok ızgara çevrimi. Bilyenin altı frekansı 43 → 6 s, Lamb'in kapalı
sonucuna %0,4. Bağlı parçalar üçer üçer hazırlanır. Pencerenin kendi ayarlarıyla (bütün parçalar, doğal frekanslar) arabanın render'ı 83 → 36 s.

**Geniş parçanın çarpanı (`genis-carpan`, 16 Aralık).** Eni boyu kadar olan parçada (bilye, koni, blok) bant bütünüyle dolar ve 40 milyon girdi sınırını aşar;
her yük ve her kip yinelemeye kalıyordu. Kauçuk (ν 0,48) bir trafik konisinde tek çözüm 5–14 s, gerilmenin bütünü 157 s sürdü. `Numerics/NestedCholesky.cs` parçayı
ortasından bir düğüm katmanıyla ikiye böler, yarıları yine böler; yarılar birbirini yalnız o katmanlardan bilir, dolan da yalnız katmanlardır (nested dissection).
Her parça çevresindeki katmanlarla birlikte yoğun bir matristir (multifrontal). Kesit, her eksen boyunca bütün olası kesitler tek geçişte sayılıp en incesi alınarak
seçilir: iki eleman katı arasından geçen kesit tek düğüm yüzeyidir, elemanların içinden geçen onun iki katı (145 → 109 milyon girdi). Koninin 104 bin bilinmeyeni 0,8 s'de
çarpanlarına ayrılır. Toplamlar çekirdek sayısından bağımsız aynı sırada alınır: bir çekirdekle de hepsiyle de sonuç bit bit aynı.

- `DirectFactor.TryFactor` bandı sığan parçada eskisi gibi `SkylineCholesky`'yi, sığmayanda bunu seçer; ikisi de olmazsa çok ızgaralı yineleme kalır (150 milyon girdi, 1,2 GB üstü).
- Çarpanı olan parçanın kipleri `ElasticModel.ModalKept.cs` ile bulunur: her turda yalnız birkaç yöney çözülür, çözülenlerin hepsi tutulur (blok Lanczos). Kırk kip 468 çözüm yerine 144 çözüm ister.
- Darbe için bulunan kipler rapordaki frekanslara da yeter; aynı matris iki kez ayrılmaz.
- Sivri kenar duvar sayılmaz (`kama-ucu`, `TetMesh.Thin.cs`): iki yüzü birbirine bir hücreden yakında kavuşan yer kamanın ucudur. Duvar sayılınca her geçişte
  daha incesi bulunuyor, uçağın kuyruğunda hücre 0,03 mm'ye, ağ 70 bin ögeye iniyordu (şimdi 23 bin); 304 bin bilinmeyenin çarpanı sığmadığı için render orada kalıyordu.
- Birbirine bağlı parçaların çarpanları aynı anda bellekte durur: orada geniş çarpana da 40 milyon girdi sınırı geçer, sığmayan parçanın kipleri daha kaba ağdan alınır.

**Bellek (`render-bellek`).** Darbelerin çözümü yük kaydının üstünde duruyor (`JoinedBlow.Solved`), parçaların ağı, katılığı ve çarpanı da onunla kalıyordu. Basamağın
üstüne 5 cm'den düşen mini drone'da (13 parça, 6 darbe, 24 an) ölçülen:

| | Önce | Sonra |
| --- | --- | --- |
| Render bitince kalan | 1,45 GB | 0,13 GB (sonucun kendisi) |
| Tepe | 5,9 GB | 4,1 GB |
| Süre | 63 s | 54 s |

- **Eklemin yeri bir kez çözülür.** Eklem darbede birkaç mikrometre esner; her darbenin yeri ayrı yer sayılıyor, altı birim yükü yeniden çözülüp saklanıyordu (altı darbede motorların yerleri 22 kez,
  her biri 4 MB): bellek darbe sayısıyla büyüyordu. 10 µm içindeki yer aynı yerdir; kayıklık atılmaz, yükün o yere göre momentine girer (`Turn`, `PartShare.Off`). En büyük gerilmeler %0,004 içinde aynı.
- **Parça çözülünce kendine ait alanlar bırakılır** (`JoinedParts.Done`): vurulan yüzün gerilmesini yalnız o parça sorar; yer değiştirmesini çözümden sonra kimse sormaz.
- **Son parçayla hepsi bırakılır** (`JoinedParts.LetGo`).
- **Bağlı parçanın katılığı bir kez çarpanlarına ayrılır:** kendi anları darbeleri için ayrılmış olanla çözülür (`BlowResponse.Factored`).
- Kalan tepe pervanelerin çözümünde oluşur: her birinde 3 GB'lık bir sıçrama.

**Bellek, ikinci tur.** Bir metreden düşen motorsuz mini drone'da (3 s, 45 an, gerilme, doğal frekans ve yorulma) ölçülen:

| | Önce | Sonra |
| --- | --- | --- |
| Hesap boyunca ayrılan | 77 GB | 26 GB |
| Aynı anda en çok yaşayan | 3,9 GB | 3,0 GB |
| Çalışma kümesinin tepesi | 7,4–13,7 GB | 6,7–7,3 GB |
| Render bitince çalışma kümesi | 5,2–12,5 GB | 0,3 GB |

- **Darbenin adımları yalnız temas sürerken saklanır** (`Course`). Temas bitince her kip kendi başına salınır; o andaki yeri ve hızı gerisini kapalı biçimde söyler. Kütlenin parçaya bir daha değemeyeceği anlaşılınca adımlama da durur.
  Yüz başına 12–37 bin satır, satır başına montajın bütün kipleri tutuluyordu: 49 darbeli bir uçuşta 2,1 GB. Üç kipli bir gövdede on kat ince adımlı ayrı bir hesapla karşılaştırıldı, kütle parçaya ikinci kez değdiğinde de (`BlowLoadTests`).
- **Yükün yüzeye yayıldığı yer yeniden kullanılır** (`TetMesh.Rooms`), yorulmanın anları yük vektörlerini paylaşır, yalnız yük kuran modele çözücünün çalışma alanı açılmaz. Gerilmeler ve yer değiştirmeler bit bit aynı.
- **Biten render belleği geri verir** (`AnalysisRun.ReturnMemory`, uygulamada ve API'de). Uygulama bunu 0.14.1'den beri istiyordu ama çağrıyı çalışma zamanı geri çeviriyordu (engellemeden istenen toplama), hata da görünmüyordu.

## Altıncı dilim: yorulma ve titreşim

- **Yorulmanın çevrimleri** gerilmenin çizildiği 30 andan sayılıyordu. Saniyede 50 tur dönen mil bir çevrim bile görmüyordu (ömrü yüz kat uzun), sabit 40 MPa'nın üstündeki
  1 MPa'lık titreşim ±40 sayılıyordu (roket kanatçığında 3000 saat yerine 0,4). Şimdi bütün örnekler girer. Gerilme yükte doğrusal olduğundan bütün kayıt birkaç
  temel çözümden kurulur; dönen parçada iki örneğin arası, dünyada duran yük parçanın çevresinde döndürülerek doldurulur (tur başına 16 an), yuvarlanan tekerin teması
  çevresinde 16 yerde aranır. Genlik döngünün iki ucunun gerilme farkının yarısı, ortalama gerilme Goodman'la.
- **Titreşim spektrumu** ivmeyi her 5 ms'de tek bir fizik adımından okuyordu: 150 Hz, 50 Hz'de görünüyordu. Gövdelerin hızı artık her yarım milisaniyede ortalanarak
  ayrıca tutulur (`ShakeTrack`), tepe 1 kHz'e kadar kendi yerinde ve boyunda.
- **Temas ve eklem kuvvetleri** de aynı tek adımdan okunuyordu: düşen 1 kg kutunun temas itmesi 14,7 N·s yerine 3,9–52 N·s çıkıyordu. Artık her adımda toplanır
  (`WorldProbe.Means.cs`), kanal iki örnek arasının ortalamasıdır, tepe ayrı kanaldadır ve darbede darbenin kendi tepesidir. Ölçülebilir ek süresi yok.

## Yedinci dilim: havanın gözleri

### Yüzler göz sınırında (`goz-oturma`)

**Ölçüm.** Dünyanın 3B hava kutusunun ekran kartındaki eşinde, 56 gözlük kutuda, gerçek Reynolds sayısında (3·10⁴) duran küp. Değişen yalnız
küpün göz cinsinden eni:

| Küpün eni (göz) | 12,00 | 12,95 | 13,05 | 14,00 |
|---|---|---|---|---|
| C_D, rüzgâr köşeden | 0,885 | 0,717 | 1,049 | 0,905 |

Hava, gözlere dik bir yüzü durduğu yerde değil, ortası parçanın içinde kalan son gözün sınırında duyar. 12,95 göz enindeki küp 12, 13,05 göz
enindeki 14 gözdür; sürükleme gözlerin sayısıyla değişir. Ortası iki gözün arasına gelen 11, 13 ya da 15 göz enindeki küp ise yarım göz yana
oturur, düz esen rüzgâr onu sürüklemesinin %4–27'si kadar yana iter. Duvarın gerçek yerini bilen geri sekme (Bouzidi) bunu düzeltmez: kuvvet
bağlantılarla toplanır, bağlantı sayısı da gözlerin alanıdır. Dönmüş kutularda basamaklar birbirini ortalar (±%2).

**Karar.** Kutunun köşesi ve göz boyu, düz yüzler göz sınırlarına gelecek biçimde seçilir (`Analysis/Cfd/CellSeat.cs`).

- Yüzler katı modelin `Flats` listesinden gelir (dayanım ağının ızgarası da onu kullanıyor), gövdenin duruşuyla gözlerin eksenlerine taşınır;
  yarım dereceden çok dönmüş yüz katılmaz.
- Bir eksendeki yüzlerin yeri göz boyunun evresi olarak alanlarıyla toplanır: $`Z = \sum A_f\,e^{2\pi i x_f/\Delta x}`$. En iyi kayma
  $`\arg Z`$'dedir, $`|Z|`$ ne kadar oturduğunu söyler. Göz boyu istenenin %5 yakınında, üç eksenin $`|Z|`$ toplamı en büyük olacak biçimde
  seçilir.
- Zemine oturan kutunun düşey yeri değişmez. Gözden ince levhanın ortası gözün ortasına gelir. İç içe iki kutuda kaba gözler de yarım ağırlıkla
  sayılır: ince gözler iki yerde aynı oturur, kaba gözlerin de oturduğu yer seçilir.
- Dünyanın 3B havası, render'ın zamanla çözülen havası ve rüzgâr tüneli aynı sınıfı kullanır.

**Sonuç.** 100 × 52 × 39 mm'lik kutu, eğik rüzgâr, hava kutusunun boyu 3,74'ten 4,31'e küçük adımlarla: kuvvetin y bileşeni kutu %1 büyüyünce
1,32 katına çıkıyordu, artık bütün aralıkta ±%4 içinde. Rastgele 400 kutuda en kötü kenar ortalama 0,76 yerine 0,23 göz sapar.

### Kutunun darlığı (`hava-kutusu`)

**Ölçüm.** Aynı küp (12 göz, rüzgâr düz) kutunun boyuna göre: 4 boyda 1,09, 5 boyda 0,96, 6 boyda 0,91, 8 boyda 0,87, 12 boyda 0,81. Dünyanın
varsayılanı 4 boydur: fazlalık, kaba gözlerin eksiğini örtüyor ve küp için doğru sayıyı veriyordu; küre için ikisi toplanıyor (varsayılanda 0,77,
gerçeği 0,40–0,47). Çözücü ikisi birden düzelince gerçeğe gidiyor: 8 boyluk kutuda 24 gözlük küp 1,04, küre 0,51.

**Karar.** Tek kutuyu büyütmek işi küpüyle artırır; bunun yerine iç içe kutular (`LbmNest.Within`), her biri dışındakinin yarısı kadar, gözleri de
onunkilerin yarısı kadar. Varsayılan 2,5, 5 ve 10 boyluk üç kutu, her biri 32 göz; parça 12,8 göz, eskisi 10 gözdü. Göz sayısı ve iş eski kutununkine yakın
(adım başına 57 bin ve 64 bin göz), süre ölçümde 1,6 katı. `air3d.cells` anlamını korur (kutu boyu ÷ en ince göz); kutu ya da göz sayısından yalnız
biri verilmişse öbürü parçaya 12,8 göz düşecek biçimde ona uyar, eski dünyalar (4 boy, 40 göz) tek kutuyla koşar.

Sürükleme katsayısı, 120 boyluk yolun ikinci yarısında (kısa ortalama yanıltıyor: kürenin izi 25–60 boyda kırılır, tam düz rüzgârda bir süre 0,9'a
çıkar):

| Cisim | Gerçeği | Eski: tek kutu, 4 boy | Yeni: üç kutu, 10 boy | 5,3 ve 10,7 boyluk iki kutu, yedi kat iş |
|---|---|---|---|---|
| Küre, rüzgâr eksenden 3° | 0,47 | 0,79 | 0,58 | 0,59 |
| Küp, rüzgâr eksenden 3° | 1,05 | 1,13 | 0,78 | 0,88 |
| Dönmüş 1 × 0,6 × 0,35 kutu | ≈0,8 (24 gözde) | 1,41 | 0,97 | 1,14 |

Ortalama hata %51'den %24'e iner. Küpünki büyür: eski kutunun fazlası kaba gözlerin eksiğini örtüyordu. Kalan, gözlerin boyudur ve artık hücre
sayısıyla azalır: 192 hücrede küp 0,92, dönmüş kutu 0,86.

**Denenip bırakılanlar.**

- *İnce havayı kaba gözlere geri yazmak.* Kürenin sürüklemesi dalgalanmaz, ama değeri kaç göz içeriden yazıldığına bağlı kalır (küp 1,18, 0,97 ve
  1,07; küre 0,75, 0,65 ve 0,65). Kutu sınırında gerilmenin de taşınması gerekir.
- *Smagorinsky katsayısı 0,1.* 12 gözlük parçada üç cismi de gerçeğe yaklaştırır (küp 0,92 → 0,98, dönmüş kutu 1,08 → 0,94), 16 gözde farkı azdır. Re 10⁴'te
  silindirin akışı patlar: düzenlenmiş çarpışmayı ayakta tutan 0,17'dir. Önce daha kararlı bir çarpışma ister.
- *Daha geniş iç kutu, daha iri göz* (3,3, 6,7 ve 13,3 boy, parça 9,6 göz): küre 0,71, dönmüş kutu 1,15.

İnce kutunun yüzündeki göz başına sekiz kaba komşu ve payları bir kez bulunur, havaları adımda bir kez toplanır (`LbmNest.Gather`); her adımda yeniden
aranırken bu iş ince kutunun kendi adımı kadar sürüyordu.

## Render'ın öbür sonuçları aynı gözle

Gerilmede çıkan türden hata (sonucu parçanın değil ızgaranın ya da ayrı tutulan bir modelin belirlemesi) ısıda ve havada da arandı.

- **Isı.** Render motorun ısı ağını değil kendi eski modelini çalıştırıyordu: devreli her parça kutusu kadar dolu bir ABS bloktu, pilin verdiği güç ısı sayılıyordu. Artık
  sıcaklıklar dünyanın kendi ağından; yalnız baskı devre kartının yüzey haritası ayrıca çözülür.
- **Hava.** Kutu parçaların çevresinde yarım boy yer bırakıyordu; hava dolanamıyor, küpün kuvveti 1,9 katına çıkıyordu. Küpte kenar payına göre: 0,5 boy 76,0 mN, 1 boy
  54,9, 1,5 boy 42,3, 2 boy 38,1, 3 boy 38,2 (kuram 39,4). Kutu artık iki boy yanlarda, dört boy arkada. Aynı bütçede hücre 2,8 mm'den 4,3'e büyüyor ama küpte fark kuramın
  %7'sine, levhada %16'sına, uzun kutuda %9'una iniyor. Küre (+%59) ve ince silindir (+%88) çaplarındaki 12 ve 3 hücreyle hâlâ fazlaydı.
- **Parçaların çevresinde ince hava.** Kutunun içinde, parçaların yarım boy çevresini ve bir boy arkasını tutan ikinci bir kutu (`LbmNest`), yarı hücre ve yarı adımla
  çözülür; iş bütçesi ikisine paylaştırılır ve yalnız bir kazancı varsa kurulur. Kuvvet ondan okunur. Standart doğrulukta küre 22,6'dan 16,2 mN'a (kuram 13,3), silindir
  43,1'den 27,3'e (22,2) iner; küp 42,4 (39,4), levha 125,9 (112,3), uzun kutu 30,5 (33,8). Küre doğrulukla yakınsar: 18,1, 16,2, 15,5 mN. Süre işlemcide 1,5, ekran
  kartında 1,7 katıdır. Kayıt ince kutunun alanını da saklar (`CfdResult.Near`); kesit, akım çizgisi ve duman parçanın yanında onu okur.
- **Giden parça.** Aynı küp rüzgârda dururken ve aynı hızla durgun havada giderken aynı itişi almalı. Almıyordu, hem de hücre inceldikçe daha az: 60 mm küpte
  10 hücrede 0,82, 24 hücrede 0,5 katı. Kutu artık parçayla birlikte gider ve havayı onun gördüğü gibi çözer (`Lbm3D.Boost`: hız değişince bütün hava, yoğunluğu ve gerilmesi
  korunarak, ters yönde o kadar hızlanır); birlikte giden parçalar hücrelerinde durur. Render'da 1,09 ve 1,09, canlı 3B havada 1,15 ve 1,20 (88 hücre).
- **Dama.** Eksiğin asıl nedeni kafesin kendisindeydi: hız ve yoğunluk, hücreden hücreye ve adımdan adıma işaret değiştiren bir dama tahtası tutabilir ve viskozite onu
  söndürmez. Hücrelerden geçen ya da yanlarından kayan bir duvar yanındaki havayı bununla dolduruyor (hızının altıda biri), duvarın itişi ters yöne gidiyordu: durgun havanın
  altından giden zemin havayı yarı hızıyla geri sürüyordu. Hareketli duvara bitişik hücre, hızının son adımdaki sıçramasının yüzde beşini geri verir (`Lbm3D.Calm`; 0,05 ile 0,8
  arası aynı sonucu verir): kip doğduğu yerde söner, hücrelerden geçen küp duranınkini alır (16 hücrede 1,19 ve 1,14). Bütün hücrelerde denendi: silindirin girdapları %13
  geç kopuyor, Re 10 000'de çözüm taşıyordu. Duran parçaların akışı bit bit eskisi gibidir. Örtülen ve açılan hücrelerin momentumu kuvvete yazılır (`AirGrid.TakeSwept`), açılan hücre komşularının dağılımıyla dolar.
- **Yere değen parça.** İnce kutunun kuvveti ortam basıncının üstünde ölçülmüyordu: altında hava olmayan bir teker bütün ortam basıncıyla yere bastırılmış görünüyordu
  (gezginde 24 mN, gerçekte 0,05).
- **Zemin.** Yerde duran alçak bir kutu (100 × 60 × 40 mm, 2 m/s) iki ızgarada 0,28, tek ızgarada 0,76 alıyordu. Neden zemindeki yavaş havanın kalınlığıydı: kutunun kenarını
  söndüren katman zeminin üstünde de çalışıyor, hücrenin girdap viskozitesi de duvarı bilmeden sürtünmeyi on kat büyütüyordu; yavaş hava 3 yerine 8 hücreydi. Hava artık
  zeminden aynalanarak döner ve duvar yasasının aldığını bırakır (`Lbm3D.Floor`, `WallDrag`; Werner ve Wengle 1991), zeminin üstünde sönüm katmanı yoktur: c_f 0,0089
  (levha 0,0077). Kutu 0,86–0,99, her yerde ince tek ızgarada 0,85; yerdeki küp 1,15–1,22 (1,20). Yerdeki parçanın ince kutusu yarım değil bir boy uzanır, önünde yuvarlanan
  hava içinde kalır. Parçaların kendi yüzeyinde aynı yasa denendi: küre 13,6 mN'a (13,3) iner ama küp 31 mN'a (39,4) düşer; keskin kenardan kopan havaya uymaz. Dış kutuya
  geri yazan iki yönlü bağ da denendi: zemin düzelince gereksiz, havadaki levhayı %12'den %33 fazlaya çıkarıyordu.
- Her şey sabitken (rüzgârda bir direk) hava hiç çözülmüyordu; duran parçanın kuvveti sıfır yazılıyordu.

## Sıradaki kararlar

Her biri ayrı dilim; giriş koşulu yanında.

1. **Havada yerel ince ızgara.** Yuvarlak ve ince parçaların çevresinde. Önce ölçüldü (18 Aralık, makine yükteyken, 5 m/s rüzgâr, 0,3 s): 50 mm
   kürenin kuvveti Hızlı 18,5, Standart 16,8, Referans 15,2 mN (kuram 13,3; kaba hücre 7,0, 5,05, 2,64 mm); düşüş hücreyle aşağı yukarı doğrusal
   ve kurama gidiyor, yani fazlalık sistematik değil, sınır tabakasının çözünürlüğü. Girdap katsayısı (`AeroSmagorinsky`) 0,17'den 0,1'e: küre
   +%26'dan +%20'ye, silindir +%41'den +%32'ye iner, ama küp −%6'dan −%7'ye, levha −%2'den +%12'ye gider ve gürültülenir; keskin kenarda
   ayrılma kenarda olduğundan katsayı yalnız yuvarlakta etkili, genel değişiklik değil. Üçüncü, çeyrek hücreli bir kutu yalnız yuvarlak parçanın
   çevresinde (1,5 × 1,5 × 2 çap) aynı iş bütçesinde işi 3,8 katına çıkarır, kaba hücre 1,39 kat büyür, yüzeydeki hücre yarım değil 0,35 kaba
   hücre olur (%30 ince): kürede Referans'ın düzeyi, ~%6. `LbmNest`'in iki katlı oranına bağlı ~25 yer (kuvvetler, ısı taşınımı, disk itişi,
   kesitler, takip eden kutu, ekran kartı) değişmeli; kazancına göre büyük, şimdilik açık.
2. **Canlı plan.** Isınan bölgenin gerilme artışı, yalnız o bölge için istenir; güçlü bağlaşım birlikte yinelenir.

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

### Render'ın kendi modeli: kusursuz olsa ne kazandırırdı

Eğitimden önce üst sınır ölçüldü (16 Aralık; uygulamanın ayarları, Otomatik doğruluk, 1 saniyelik kayıt, su bardağı 0,5 saniye, hava 069da3a3'ün hızıyla RTX 5070
Laptop'ta). "Denetim kalırsa": model Otomatik'in seçeceği adımı baştan bilir ve yalnız o koşulur. "Denetimsiz": model en kaba yeterli
adımı bilir ve onu doğrulayan ince koşu atılır. Son iki sütun toplam sürenin kaç kat kısalacağıdır.

| Dünya | Toplam | Hareket | Gerilme | Hava | Denetim kalırsa | Denetimsiz |
| --- | --- | --- | --- | --- | --- | --- |
| servo-arm | 33,1 s | 7,6 s | 9,4 s | 15,8 s | 1,22 | 1,22 |
| sarkac | 27,9 s | 0,1 s | 3,7 s | 24,0 s | 1,00 | 1,00 |
| motor-wheel | 27,1 s | 0,3 s | 1,1 s | 25,6 s | 1,01 | 1,01 |
| car | 78,0 s | 2,9 s | 33,8 s | 41,2 s | 1,02 | 1,02 |
| scara-cell | 39,9 s | 0,8 s | 1,3 s | 37,8 s | 1,01 | 1,02 |
| factory-cell | 0,7 s | 0,6 s | 0,0 s | 0,0 s | 1,42 | 2,34 |
| mini-drone | 29,4 s | 0,6 s | 0,0 s | 28,6 s | 1,01 | 1,01 |
| glider | 20,3 s | 0,8 s | 2,1 s | 17,4 s | 1,03 | 1,02 |
| mecanum | 44,2 s | 1,9 s | 27,8 s | 14,4 s | 1,02 | 1,03 |
| cloth | 15,3 s | 3,1 s | 0,0 s | 12,2 s | 1,13 | 1,13 |
| esnek-govdeler | 24,9 s | 11,5 s | 1,5 s | 11,9 s | 1,24 | 1,24 |
| kagit-dusurme | 37,9 s | 1,7 s | 1,0 s | 35,2 s | 1,01 | 1,04 |
| su-bardagi | 51,6 s | 47,0 s | 3,0 s | 0,0 s | 1,27 | 3,76 |

**Karar:** adımı seçen model eğitilmiyor. Kural, bir dünya sınıfında en az iki kat kazançtı; denetim kalınca kazanç en çok fabrikanın
1,42'si, onun toplamı da 0,7 saniye. Su bardağındaki 3,76 kat, sonucun oturduğunu gösteren koşudan vazgeçmenin karşılığıdır; o koşu olmadan yanlış bir
tahmini yakalayacak bir şey kalmaz. Ağ ve hava için seçilecek bir arama yok: ikisi de sabit bir iş bütçesiyle kurulur. Aynı ölçüm asıl
kazancı gösterdi: hava ekran kartında dokuz on bir kat (`hava-hiz`), kesit akışı yedi kat (`kesit-hiz`) hızlandı.

Her durumda sayıyı klasik çözücü verir.
