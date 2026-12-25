# Elektronik parçanın karttan kopması (`parca-kopma`)

Durum: bitti (25 Aralık 2026; `PartsComeOffTests`). `kirilma-kart` maddesinin kalanı: kart kırılıyor, üstündeki parça ise ne olursa olsun yerinde
duruyordu. Dünyanın kırılma seçeneği açıkken (`Environment.Fracture`) çalışır.

## Ne taşır

Bir parçayı lehimlerinin her biri ayrı ayrı tutar; gövdesi de karta dayanır.

| Bağ | Dayanım | Kaynak |
|---|---|---|
| Yüzey pedi | ped alanı başına 22 MPa, çekmede de kesmede de | SAC305 ile lehimlenmiş yonga dirençlerin ölçülen kesme kuvvetine oturtuldu (0402 14,8 N, 0603 32,2 N, 0805 54,6 N, 1206 86,4 N; dördü de %15 içinde); bağımsız denetim: 0,98 mm²'lik bir bacak pedi 21,6 N taşır, ölçülen 10–35 N |
| Delikli bacağın lehimi | 34,7 N + 27 N × kartın kalınlığı (mm); 1,6 mm'de 78 N | SAC305 ile lehimlenmiş pimlerin çekme deneyi, F = 7,79 lbf + 0,154 lbf/mil × ıslanan boy |
| Bacağın kendisi | kesiti × 250 MPa (kesmede 0,6 katı); çapı delikten 0,25 mm az | tavlı bakır tel |

Lehim ısındıkça zayıflar: dayanımı 25 °C'den erime noktası olan 217 °C'ye düz bir çizgiyle iner, en az %3'ü kalır.

Delikli bacakta küçük olan geçerlidir: ince bacak telinden, kalın bacak lehiminden kopar. Kart delikleri kaplamasız olan ayak
(yalnız yerini tutan pim) taşımaz.

## Ne yükler

- Kartın ivmesi. Parça, kütlesi × (kendi yerindeki ivme − yerçekimi) kadar çeker, ağırlık merkezi karttan yüksekte olduğu için
  devirir de. Vuruşta ivme, katı cisim dengesinin tepe değeridir (kırılmanın kullandığı pay, `_struckGroups`).
- Parçaya değen. Kartın temas noktalarından parçanın üstünde ya da yanında olanlar kartın değil, parçanın yüküdür.
- Parçaya takılı kablo. Kablonun çektiği, takılı olduğu parçaya biner.

## Ne zaman kopar

Lehim ve bakır akar, o yüzden sınır plastik sınır yüküdür: bütün bağlar aynı anda dayanımına varır. Dört yoldan ilk hangisi:

1. Dümdüz çekilme: çekme > Σ T.
2. Devrilme: gövdenin tabanının bir kenarı çevresindeki moment > Σ T·d (d: bağın o kenara uzaklığı).
3. Kayma: yatay kuvvet > Σ V.
4. Dönme: kart düzlemindeki moment > Σ V·r.

Çekme ya da devrilme ile kayma birlikte geldiğinde oranların kareleri toplanır.

Bir de enerji gerekir: bağları koparmak iş ister (dayanım × kopana kadarki yol: lehim pedi 0,05 mm, bakır bacak 0,3 mm). Vuruşta bu,
parçanın kendi hareket enerjisinden (½·m·Δv²) ya da ona vuranın getirdiğinden çıkar. 5 mg'lık yonga direnç bu yüzden hiçbir düşüşte
kopmaz, 10 g'lık röle kopabilir. Duran bir yük enerjiyi kendisi verir; kırılmadaki gibi birkaç adım sürmesi yeter.

## Kopunca

- Adım geri alınır (`TakeBack`), parça kendi cismi olur, adım yeniden yaşanır: kart durur, parça yoluna gider. Kopma işi ikisinin
  birbirine göre hareketinden düşülür ve deftere ısı olarak yazılır. Momentum ve enerji defteri kapalı kalır.
- Aynı adımda birkaç parça üst üste kopabilir; işleri adım son kez yaşandıktan sonra düşülür. Her yaşanışta düşülen iş, adım bir
  kez daha geri alınınca defterde kalırdı (30 m/s'lik vuruşta enerjinin binde üçü).
- Kartın kütlesi, ataleti ve şekli o parça olmadan yeniden kurulur: levha ve kalan parçaların her biri ayrı dışbükey parça. Tek zarf,
  kopan parçayı kalan yüksek parçaların zarfının içinde bırakırdı.
- Devre: parçanın her ucu hattından ayrılır (`AnalogSimulator.Separate`), pedin bakırı hattı birleştirmeyi sürdürür. Takılı kablo parçayla gider.
- Isı: parça kendi payıyla ayrı bir ısı düğümüdür, üstündeki aygıt onu ısıtır.
- Görüntü: kart o parça olmadan (pedleri çıplak), parça kendi modeliyle çizilir (`MeshModel.Carries`, `BoardLook.Broken`): pencerede, renderda
  ve kayıtta (`carried.bin`) aynı. Yarılar da üstlerinde kalan parçaların kendi modellerini taşır.
- Yerleşimi olmayan devre de (PCB'si çizilmemiş) böyle parça kaybeder: parçaların yeri dünyadaki kartın kendi dizilişidir (`PinPlaces`).
- Olay: `part_came_off`; `world.breaks` satırında parçanın adı.

## Fırlatılırken kırılan (`kirik-firlatma`)

Hızlı vuruşların ölçümü, kırılmanın geri aldığı adımda tutucularla ilgili üç yanlış gösterdi; üçü de kartla sınırlı değildi:

- Bir anda verilen hız (`Velocity`, `Spin`; süresi ve sınırı yok) adım boyunca bir tutucuyla veriliyordu. Parça o adımda kırılınca tutucu gidiyor,
  parça havada duruyordu. Artık adımın başında verilir (`ThrowIt`, `PhysicsScene.Throw`); ara adım sayısı da o hıza göre seçilir, yoksa
  100 m/s'lik şerit 100 mm'lik tek adımla bloğun içinden geçiyordu.
- Tutucu, kırılan parçanın parçalarına adım yeniden yaşanmadan geri verilir (`HoldAgain`). Yalnız kalan yolu ister: baştan sayınca dönerek
  dağılan çubuğun yarısı 3800 yerine 53 000 rad/s ile dönüyordu (enerji defteri kapanıyor, temas ısısı eksi 1060 J çıkıyordu).
- Tutucunun işi ve itmesi adımla birlikte geri alınır (`KeepBooks`, `TakeBackBooks`); her yaşanışta yeniden yazılıyordu (151 yerine 229 J).

Yargı: verilen iş = hareket + ısı (100 ve 400 m/s'de 1e-12 içinde), momentum = dışarıdan gelen, hiçbir parça tutulduğundan hızlı dönmez.

## Kartın dengesi (`kart-agirlik`, `kart-yani`)

Kart, levhasıyla parçalarının toplam ağırlığını taşıyordu ama dengesi yalnız levhanınkiydi: bir ucunda 10 g'lık röle olan 9 g'lık
kart tam ortasından dönüyordu. Kütle merkezi ve ataleti artık levha ile her parçanın kendi yerindeki kütlesinden çıkar. Aynı kütleler:

- kartın kesitindeki eğilme momentine girer (`SolidSection.With`): ağır parça kendi kolunda büker;
- kırılınca üstünde durduğu yarıya gider (`Share`, `BrokenBoard.Carries`): yarının ağırlığı, dengesi ve çarpışma şekli levhasınınki
  ile parçalarınınkidir. Ağırlık levhaya yayılınca iki yarının momentumu kartınkinden %5'e, enerjisi %6,5'e kadar ayrılıyordu.

Kartın yanında duran, ona kabloyla bağlı aygıtlar (step motor, servo, LiDAR, sigorta, GPS) kartın üstünde sayılmaz: gövdesi, ayak
izinin üç katından büyükse karta yalnız bağlantı pimleri biner (pim başına 0,11 g).

## Yargı

1. 0402–1206 yonga dirençler ölçülen kesme kuvvetinin %15 içinde kopar; bir bacak pedi ölçülen 10–35 N aralığında; iki delikli
   bacakta duran parça elle hesaplanan yükte.
2. Dönen karttan röle, elle hesaplanan 998 rad/s yerine 1022'de kopar. Kenarından tutulan kartı röle kendi ağırlığıyla, elle hesaplanan
   yükün 1,04 katında kırar, 0,96 katında kırmaz.
3. Kopan LED söner, öteki yanmayı sürdürür; kopan bağlantı bloğu beslemeyi keser.
4. Kütle, momentum ve enerji defteri kopmanın önünde ve arkasında aynıdır (2–100 m/s vuruş, 1e-11 içinde); ikiye bölünen kartın
   yarıları kartın momentumunu, açısal momentumunu ve enerjisini taşır.
5. Hazır dünyaların hiçbirinde kendiliğinden parça kopmaz.
6. Kırılma kapalıyken hiçbir şey değişmez, adımın maliyeti de.

## Sınırlar

Parçanın gövdesi kırılmaz (yalnız bağları kopar). Parçalar kartı ağırlaştırır ama sertleştirmez. Kart esneyince yonga seramiklerin çatlaması yok. Takma modüllerin soketinden çıkması
da ayrı bir iş: burada hepsi lehimlidir.
