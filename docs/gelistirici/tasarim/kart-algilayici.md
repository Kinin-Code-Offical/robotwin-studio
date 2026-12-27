# Karttaki algılayıcılar

27.12.2026

## Bugün

Dünyada bir algılayıcı tek başına duruyorsa çevresini ölçer. Aynı parça bir tasarımın kartındaysa ölçmez:

- LDR, Hall algılayıcısı, IR engel ve çizgi modülü, PIR, ses modülü, nem probu ve HC-SR04 çizimdeki değerlerinde kalır. Değer elle de verilemez, çünkü "çevresi dünyada" diye geri çevrilir.
- GPS modülü hiç konum bulmaz. Karttaki buzzer ve fan, karta bağlı motor ve step motor duyulmaz.
- IMU ve pusula kartın eksenlerini okur. Kartta çapraz duran ya da alt yüze takılan modül yanlış ekseni gösterir; kartın ucundaki IMU dönüşün ivmesini kartın ortasındaymış gibi duyar.
- Bir karttaki IMU ile pusula okumalarını aynı adla yazar: sonra ölçen öbürünü siler. İkinci IMU, basınç ve yüksek g modülleri `sensor.list`'te yoktur.

## Karar

1. **Yer.** Karttaki her algılayan parçanın bir yeri vardır: ayak izinin karttaki yeri, dönüşü ve yüzü. Ölçen kod aynı kalır. Parça, tek başına duran bir parçayla aynı hesaptan geçer; konumu kartınkinden, hızı kartın o noktasının hızından gelir.
2. **Kart kendi parçasının önünü kesmez.** Işınlar kartın gövdesini, tek başına duran parçanın kendi gövdesi gibi atlar.
3. **Sokete takılan modül.** Ayak izi yalnız bir pin başlığıysa çizim modülün nerede durduğunu söylemez. İvme, alan, basınç ve konum ölçenler kartın ortasından ve onun eksenleriyle ölçer. Bakarak ölçenlerin (LiDAR, kamera, çizgi dizileri) yeri olmadan ölçümü de olmaz: çalıştırma bunu bir uyarıyla söyler ve parçanın dünyaya ayrı konmasını ister. Ölçü: modelin karttaki kutusunun ortası, tek başına duran parçanın kutusunun ortasına 3 mm'den yakınsa parça ayak izinin üstündedir.
4. **Adlar.** Okuma, parçanın tam adıyla yazılır: `O1/U3`. Kartın adıyla sorulursa o türden ilk parçasınınki gelir. Bir türün ilk modülü okumada kartın adını taşır; ROS konusunun adı bu yüzden değişmez. Sonrakiler kendi adını ekler ("Kart U4").
5. **API.** `sensor.list` ve `sensor.read` karttakileri de verir: `O1/U3.imu`, `.compass`, `.gps`, `.pressure`, `.accelerometer`, `.range` ve motorların `.encoder`'ı. `object` alanı karttır.
6. **Ses.** Kartın buzzer'ı ve fanı karttaki yerinden duyulur. Karta telle bağlı motorun yeri çizimde yoktur; o, kartın ortasından duyulur. `sound.sources`'ta `object` karttır, `key` parçayı söyler.

## Sınırlar

- Kartın öbür parçaları algılayıcının önünde gölge yapmaz.
- Kablolu bir motor ya da servo kartın üstünde değil, kablosunun ucundadır; mili bir şeye bağlı değildir. Selenoid ve elektromıknatıs da oradan bir şey çekmez. Bir düzeneği oynatacak parça dünyaya ayrı konur.

## Doğrulama

`BoardSensorsTests`:

- LDR, Hall, IR engel, TCRT5000 ve HC-SR04 kartta 0, 90, 180, 270° dönük, üstte ve altta, eğik bir kartta; aynı yerde tek başına duran parçayla karşılaştırılır. Fark, gördükleri değişimin %1'inden azdır.
- Modülün bacakları kartın lehim pedlerinin üstündedir.
- 30° yatık kartta IMU yer çekimini kendi eksenlerinde okur.
- 20 rad/s ile dönen kartta iki IMU kendi yerinin ω²r'sini duyar.
- Başka karttaki buzzer duyulur; kartın motoru, step motoru, fanı ve buzzer'ı tek başına duran parça kadar ses verir. GPS konum bulur, LiDAR için uyarı çıkar.
