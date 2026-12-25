# Araçtaki çizgi algılayıcılar ve algılayıcıların gördüğü zemin

26 Aralık 2026. Montaj sayfasındaki aracın çizgi modüllerinin, ve dünyadaki algılayıcıların zeminin yamalarını ve tepelerini
görmesinin tasarımı.

Çekirdek: `Sandbox/Sensing/LineUnit.cs` (yeni), `Sandbox/Sensing/WorldSensing.cs`, `Sandbox/Sensing/FloorOptics.cs`,
`Mechanics/Mechatronics.cs`, `Mechanics/Assembly.cs`, `Sandbox/ProjectAssembly.cs`.

## Bugün

Bütün algılayıcı parçaları üç ortamda (dünya, araç, çıplak devre) yan yana ölçüldü. Çıkanlar:

- Beş kanallı modülün ve sekiz kanallı QTR'nin araçta yalnız ilk gözü zemini görüyor. Ötekiler hep karanlıkta: beyaz zeminde
  bile "siyah" diyorlar.
- Aracın modülü dünyadakinden ayrı bir kural izliyor: ışık 10 mm'ye kadar hiç azalmıyor, 30 mm'de bitiyor. Gerçek bir TCRT5000
  en iyi 2,5 mm'de görür, 15 mm'de hiç görmez; dünyadaki model böyle.
- Kendiliğinden yerleşen çizgi modülü araçta yerden 16 mm yukarıda duruyor. Aynı proje dünyaya alınınca 4 mm'de. Yükseklik
  hesabı gövdenin tekerlek ekseninden 4 mm yukarıda olduğunu sanıyor; gövde 12 mm yukarıda.
- Zeminin başka malzemeden bir yaması (asfalt, halı, buz) resimlerde ve sürtünmede var, çizgi, ışık ve LiDAR algılayıcıları
  için yok.
- Dünyanın arazisi şekillendirilmişse LiDAR'ın, uzaklık ve ışık algılayıcılarının ışınları tepelerin içinden geçip 0
  yüksekliğindeki düz zemine çarpıyor. Yokuştaki çizgi modülü hiçbir şey görmüyor.

## Karar

1. **Tek çizgi modülü.** Gözlerin optiğini, gürültüsünü, kaymasını ve besleme payını `WorldSensing` içinden `LineUnit`'e taşı;
   dünya ve araç aynı sınıfı sürer. Düz ve yamasız zeminli dünyalar bit bit aynı kalır.
2. **Araçta zemin.** Hazır arenanın ya da özel dünyanın bantları, parlaklığı ve ortam ışığı (`FloorOptics.Of`). Ayarı olmayan
   özel dünya, aracın arenasında bugün olduğu gibi beyaz zemindir.
3. **Yükseklik.** Kendiliğinden yerleşen çizgi modülü araçta da yerden 4 mm'de durur (`AssemblyDocument.RideHeight` tek yerden).
   Eski dosyada 16 mm'deki otomatik yerinde duran modül koşuda 4 mm'ye iner; dosya değişmez. Kullanıcının kendi verdiği
   yükseklik korunur, ve dünyaya alınınca araçtaki yüksekliği neyse o olur.
4. **Yamalar.** Bir yamanın verdiği ışık arenanınkiyle aynı tablodan (`Arena.PatchReflectance`). Üstüne yapıştırılan bant
   bandın kendisi gibi görünür.
5. **Arazi.** Dünyanın algılayıcı ışınları arazinin kendisine çarpar; geri dönen ışık oradaki boyalı katmanın. Çizgi modülü
   altındaki zemini, zeminin oradaki eğimiyle görür.
6. **API.** Araçtaki çizgi modülünün `sensor.read` yanıtı her gözü ayrı verir (`channels`), dünyadakiyle aynı adlarla.

## Sınırlar

- Modülün gövdesi araçta bir şeye çarpmaz. Tamponun ittiği kutunun içine giren göz kutuyu değil zemini görür.
- Çamur, çakıl gibi tabloda olmayan katmanların ışığı orta değerdir (0,5).
- Tek kaynaklı eski yansıma modülü (`sensor-module`, `reflectance`) kendi kuralında kalır; iki ortamda zaten aynıdır.

## Doğrulama

`VehicleLineTests`: beş ve sekiz kanallı modülün her gözü bandın üstünde siyah, yanında beyaz; API her gözü ayrı verir; modül
araçta ve dünyada yerden 4 mm'de, eski yer iner, elle verilen kalır; yama kendi ışığını verir, bant üstünde görünür; 10°'lik
yokuşta dikey ve yatay ışın kapalı formdaki uzaklığı bulur, yokuştaki modül zemini görür. `MechatronicsTests`: çizgi izleyen araç
oval pistte kalır. Düz ve yamasız 40 rastgele dünyada çizgi modüllerinin ve ışınların 21280 sayısı eskisiyle bit bit aynı.
