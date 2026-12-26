# Kartın USB beslemesi

26.12.2026

## Bugün

- Uno'nun ve Nano'nun USB sigortası bir kez atınca kart ölür. Gerçekte bu sigorta soğuyunca yeniden iletir.
- Kitaplıktaki “kendini sıfırlayan” 500 mA sigorta da erir ve açık kalır.
- USB doğrudan 5 V hattına bağlıdır: VIN'e pil takılı Uno'nun yükünü USB de taşır, regülatör olduğundan soğuk kalır. Nano'nun 5 V hattı USB'den tam 5 V görünür.
- Nano'nun 3V3 pini Uno'nunki gibi 150 mA verir.

## Veri sayfaları

- İki kartın şemasında da sigorta F1, MF-MSMF050-2'dir: 0,5 A tutar, 1 A'de atar, 15 V'a dayanır, 0,15–1,0 Ω, atmışken 0,8 W.
- Uno: sigortadan sonra FDN340P (T1, 0,07 Ω). Kapısını bir işlemsel yükselteç sürer; VIN'in yarısı 3,3 V'u geçince T1 kapanır.
- Nano: sigortadan sonra SS1P3L Schottky diyot (D1): 0,1 A'de 0,31 V, 1 A'de 0,40 V.
- Nano'nun 3V3 pini USB çipinindir (FT232RL, 3V3OUT): en çok 50 mA. Çip +5 V'tan beslenir, 6 V'a dayanır.
- Radyal seri (MF-R): 0,05–11 A arası 24 model; her birinin direnci, atmışkenki gücü ve atma süresi eğrisi.

## Karar

1. **Kendini sıfırlayan sigorta sıcaklığına bağlı bir dirençtir** (`ResettableFuse`). Çekirdeği 125 °C'ye yaklaşınca direnci on binlerce kat artar; geçen küçük akım onu sıcak tutar.
2. **Isısını iki kütle taşır**: çekirdek ve geri kalanı. Kısa devre yalnız çekirdeği ısıtır, küçük aşırı yük hepsini. İkisi de veri sayfasının atma süresi eğrisine oturtulur; kayıp atmışkenki güçten gelir.
3. **Tutma ve atma akımı girdi değildir**, modelden çıkar ve veri sayfasıyla karşılaştırılır.
4. **Seriden on bir satır modeldedir**; aradaki akımlar onların arasından okunur.
5. **Olaylar**: `fuse_tripped`, `fuse_reset`. Arıza tespiti `FUSE_TRIPPED` der. Atmışken üstünde kalan gerilim sınırının 1,15 katını geçerse sigorta yanar.
6. **Kitaplık**: sigortanın gövdesi `ptc` olabilir; “PTC Sigorta 500 mA” artık odur.
7. **Uno'nun kaynak seçicisi** (`SupplySelector`) ve **Nano'nun diyodu** 5 V hattının önündedir. Seçicinin kapısı 1 ms gecikmeyle izler; T1'in gövde diyodu (`BodyDiode`) her çözüm turunda yeniden değerlendirilir.
8. **Nano'nun 3V3'ü** 50 mA'de sınırlanır.
9. **`sensor-rover` örneğinde LiDAR** pilden, 5 V'luk bir dönüştürücüyle beslenir: en az 4,9 V ister, yüklü Uno'nun 5V pini USB'den 4,7 V verir.

## Sınırlar

- Her atmada kalıcı artan direnç yoktur; veri sayfası bir saat sonra ilk direncin iki katına kadar izin verir.
- Yanma sınırındaki 1,15 kat, seçicinin eşik genişliği ve süresi veri sayfasında yoktur.
- FT232RL 50 mA'in üstünde akımı kesmez, gerilimi düşer; ne kadar düştüğü sayfasında yoktur.

## Doğrulama

- `ResettableFuseTests`: 21 radyal model tutma akımını bir saat tutar, atma akımında atar, veri sayfasının süresinde atar. −40…85 °C arasında dokuz sıcaklıkta tutma akımı. Uno'nunkinin süresi eğriden 3 ms ile 15 s arasında en çok 1,7 kat ayrılır.
- `UsbSupplyPathTests`: altı VIN geriliminde yükü kimin taşıdığı, Nano'nun 5 V hattı, eşiğe çöken pil, VIN çekilince USB'nin dönmesi, 3V3 pinlerinin verebildiği.
