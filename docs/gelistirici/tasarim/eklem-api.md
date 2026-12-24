# Eklem ayarları API'den

24 Aralık 2026. Bir eklemin sınırları, kırılması, motoru, yayı, yatağı ve altı ekseninin pencere açmadan kurulması,
çalışırken okunması ve motorunun hedefinin verilmesi için koddan önceki tasarım.

Çekirdek: `Sandbox/WorldDocument.cs` (`WorldJoint`: dünyada saklananlar), `Sandbox/WorldPhysics*.cs` (koşu), `Automation/`
altında `ApiSession`'ın yeni bir parçası.

## Bugün

- `world.edit`'in `join`'i yalnız sabit eklem, menteşe ve kızak kurar; ekseninden, noktasından ve bağlantı elemanından
  başka bir ayarını almaz. Kurulmuş bir eklem değiştirilemez, ancak çözülüp yeniden kurulur.
- Eklemin elli yedi ayarından kırkı aşkını yalnız uygulamanın penceresinde verilebilir: sınırlar, kırılma kuvveti ve torku,
  sürtünme, motor, yay ve sönüm, yatak ve geçmesi, sıkma torku, başka bir eklemi izleme, karakter eklemi ve altı eksenli eklem.
- `world.describe` bir eklemin yalnız türünü, eksenini ve sınırlarını söyler. Çalışan bir eklemin açısı ve taşıdığı yük
  yalnız resim katmanından okunur; motorunun hedefi çalışırken verilemez (ROS'tan verilebilir).
- `unjoin` çözdüğü ekleme bağlı dişliyi ve kayışı dünyada bırakır; uygulama onları da kaldırır.

## Karar

1. **Bir düzenleme, `joint`**, kurulu eklemi (kimliği ya da adıyla) değiştirir; verilmeyen ayar olduğu gibi kalır. `join`
   aynı ayarları kurarken de alır, yani bir yaylı kapı tek düzenlemede kurulur. İkisi tek okuyucudan geçer.
2. **Birimler dünyanın dosyasındakilerdir**: menteşede derece, kızakta metre; yay N·m/rad ya da N/m; kuvvet N, tork N·m.
   Uygulamanın mm ve N·mm/° göstermesi bir görünüm işidir. `world.describe` aynı birimlerle, aynı adlarla geri verir:
   okunan yazılabilir.
3. **Kaldırmak için `null`**: `"lower": null` sınırı, `"motor": null` motoru, `"bearing": null` yatağı, `"follows": null`
   izlemeyi, `"spring": null` yayı kaldırır.
4. **Ekleme uymayan ayar reddedilir**, sessizce saklanmaz: sabit eklemde motor, kızakta delik çapı, menteşede salınım,
   yuvarlanmalı yatakta geçme. Alt sınır üsttekinden büyük olamaz. Motorun hedefi sınırların içinde olmalıdır. İzleme bir
   halka kuramaz.
5. **Başlangıcı sınırların dışında kalan eklem uyarı verir**: eklem sıfırda kurulur; sınırlar 10° … 40° ise koşu başlayınca
   itilir. Bu bilerek de yapılabilir, o yüzden yalnız söylenir.
6. **Karakter ve altı eksenli eklem** `join`'in `kind`'ına `character` ve `configurable` olarak girer; başlangıç değerleri
   uygulamanın kurduklarıdır (burulma −20° … 70°, salınımlar 40°; bütün eksenler serbest).
7. **`world.joints` okur**: her eklemin şimdiki açısı ya da yolu, hızı, taşıdığı kuvvet ve tork, koptu mu; motorluysa hedefi
   ve verdiği tork; altı eksenlide burulma, iki salınım ve kayma.
8. **`joint.target` çalışan eklemin motoruna hedef verir** (açı, yol ya da hız). Dünyanın kendisi değişmez; yeniden başlatılan
   koşu dünyadaki hedefle başlar. Başka bir eklemi izleyen motor kendi hedefini almaz.
9. **Eklemi giden şey de gider**: `unjoin` ve aynı iki parçayı yeniden bağlayan `join` artık karşılığı kalmayan dişli ve
   kayışı kaldırır; giden eklemi izleyen motor kendi hedefine döner.
10. **Sabit eklemin kırılma torku iki parçanın değdiği yere göre alınır.** Noktası verilmeyen sabit eklem tutulan parçanın
    ortasına kurulur; orada parçanın kendi ağırlığının kolu yoktur ve eklem ağırlıkla hiç kırılmaz. Kırılma torku verilirken
    nokta boşsa iki parçanın değdiği yer yazılır; `anchor` ile başkası da verilebilir.

## Sınırlar

- Bir parçanın yuvasına (mile, servonun boynuzuna) takılı eklemin ekseni ve noktası parçadan gelir; `axis` ve `anchor` orada
  reddedilir.
- Robot projesinden gelen eklem değiştirilebilir, ama robot projesinden yenilenince projesindeki haline döner.

## Doğrulama

- Yaylı menteşe API'den kurulunca kapalı formdaki periyotla (2π√(I/k)) salınır; sönümlüsü kapalı formdaki oranla söner.
- Yaylı kızakta asılı yük mg/k kadar iner.
- Kırılma kuvveti ağırlığın biraz altındaysa eklem kopar, biraz üstündeyse tutar; kırılma torku da öyle.
- Konum motoru hedefine gider ve gücü yetmediği yükü kaldıramaz; hız motoru istenen hızda döner.
- Sınırlı menteşe sınırında durur; yatak sürtünmesi μ·yük·d/2'dir.
- Karakter eklemi salınım sınırını aşmaz; altı eksenli eklemin sürücüsü yükü F/k kadar uzakta dengeler.
- API ile kurulan eklem, aynı ayarları elle yazılmış dünyayla bit bit aynı hareketi verir.
- `world.describe`'ın verdiği ayarlar geri yazılınca dünya değişmez.
