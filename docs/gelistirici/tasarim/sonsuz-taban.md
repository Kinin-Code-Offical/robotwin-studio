# Sonsuz taban, ufka uzanan zemin ve takip kamerası

22 Aralık 2026 · yol haritası `sonsuz-taban`, `zemin-gorunum`, `kamera-takip`

## Sorun

- **Karolar erken bitiyor.** Dünya'nın zemini, genişlik × derinlik kadar (varsayılan 4 × 3 m) tek bir dörtgen olarak çiziliyor. Kamera biraz uzaklaşınca ya da bir araç yürüyünce karolar boşlukta kesiliyor.
- **Görünen ile hesaplanan ayrı.** Fizikteki yer düzlemi zaten sınırsız: araç kenarı geçince görünmeyen bir zeminde gidiyor. Işık ve çizgi algılayıcıları ise kenarın dışında boşluk okuyor.
- **Takip kamerası geride kalıyor.** Görünüm parçaya her karede farkın bir payı kadar yaklaşıyor. Sabit hızla giden araçta görüntü hep arkadan geliyor, bu gecikme kare hızına göre değişiyor ve kamera dönüşü izlemiyor.

## Taban: sınırlı ya da sonsuz

`WorldSpec.Endless` (dosyada yalnız açıkken yazılır):

| | Sınırlı | Sonsuz |
| --- | --- | --- |
| Zemin malzemesi | genişlik × derinlik içinde; dışarıda düzenleme karoları sürer | her yerde |
| Işık, çizgi ve renk algılayıcıları | kenarın dışında boşluk | her yerde zemin |
| Çevre duvarları | seçilebilir | yok (`HasWalls` = duvar seçili ve taban sınırlı) |
| Radyo | duvar varsa oda içi | açık alan |
| Fizik | değişmez: yer düzlemi zaten sınırsız | değişmez |

- **Eklemek:** Dünya'nın ekleme listesinde "Sonsuz taban". Ayarlarda zemin türü iki düğmeyle seçilir: Sınırlı, Sonsuz. Sonsuzken genişlik ve derinlik alanları görünmez.
- **Yeni dünya** sonsuz tabanla başlar. Var olan dosyalar olduğu gibi açılır.
- **Arazi** varken zemin arazidir; arazinin dışında kenarındaki katmanın dokusu ufka kadar sürer.
- **API:** `world.new` ve `world.load` içinde `environment: {endless: true}`; `world.info` `endless` ve `walls` alanlarını verir.

## Çizim

Zemin artık bir dörtgen değil, çizicinin tanıdığı bir **yer yüzeyi**. Sürüş görünümü, robot kamerası ve kapak resimleri aynı sahneyi kullandığı için aynı zemini görür.

- **Geometri:** ekranı kaplayan tek bir üçgen. Yatay bir düzlemin derinliği ekranda doğrusal değiştiği için bütün düzlem budur; ufkun üstü kendiliğinden kesilir. Zemin olan karede uzak kesme düzlemi yoktur (derinlik ters çevrili, duyarlığı değişmez).
- **Yer:** her pikselin yerdeki noktası ışın ile düzlemin kesişiminden bulunur. Karoların başlangıcı işlemcide çift duyarlıkla hesaplanır; merkezden kilometrelerce uzakta da çizgiler titremez.
- **Karolar:** çizgiler dokudan değil gölgelendiriciden gelir. Uzaklaştıkça ince çizgiler söner, on katı aralıklı olanlar kalır: 5 mm, 5 cm, 50 cm, 5 m. Çizgi hep yaklaşık bir piksel, uzakta ne titrer ne desen yapar.
- **Malzeme:** beton, asfalt, halı, çim, kum, buz ve kauçukta doku ikinci bir ölçek ve açıyla karışır, bir metrelik tekrar görünmez. Tahta, fayans ve baklavalı sac düzenini korur.
- **Ufuk:** yer uzaklıkla arka planın rengine geçer, keskin bir kenar kalmaz.
- **Gölge:** yer gölge haritasının sınırına girmez. Harita cisimleri ve gölgelerinin yere düştüğü yeri kaplar, aynı harita daha keskin gölge verir.
- **Sınırlı tabanın kenarı** ince bir çizgidir, dışarısı biraz koyudur.

## Merkezden uzakta

Ekran kartı tek duyarlıkla çalışır: merkezden 10 km uzakta bir milimetrelik basamaklar görünür. Sahne okunurken bütün yerler çift duyarlıkla kameraya yakın bir başlangıca göre yazılır (256 m'den uzakta, 128 m'lik adımlarla). Merkezin yakınındaki dünyaların resmi bit bit aynı kalır.

## Takip kamerası

| Biçim | Ne yapar |
| --- | --- |
| Birlikte takip et | parçayla birlikte gider, yönü sabittir (bugünkü) |
| Arkasından takip et | parçanın gidiş yönüyle birlikte döner |
| Yerinden izle | kamera yerinde durur, parçaya bakar |

- Kamera parçanın hızını da izler: sabit hızda geride kalmaz. Yumuşatma zamanla yapılır, kare hızı değişince davranış değişmez.
- Çarpma ve titreşim görüntüyü sarsmaz: hız, 0,15 s'lik bir süzgeçten geçer.
- Yakınlaştırma, döndürme ve kaydırma takip sürerken çalışır ve korunur.
- Üst çubukta tek düğme: basınca açılır ya da kapanır, basılı tutunca biçim seçilir. Kısayol Shift+F.
- **API:** `camera.add` içinde `turn: true`, kamerayı izlediği cisimle birlikte döndürür. Kayıtlı görünümler bunu saklar.

## Ölçü

- 1600×960'ta zeminin en uzak görünen noktası ufka 6 pikselden yakın; kameranın 10 cm, 1 m ve 50 m yüksekliğinde.
- Merkezden 0 m ve 10 km uzakta aynı sahnenin resmi, piksel başına ortalama 1/255'ten az ayrılır.
- Kamera kayarken karoların uzak yarısında kareler arası parıltı bugünkünden çok olmaz.
- Sabit 2 m/s'de giden parçanın ekrandaki yeri takipte 1 pikselden az kayar; 30 ve 144 kare hızında aynı.
- Zemin pasının süresi, eski dörtgenin 0,2 ms üstünü geçmez.
