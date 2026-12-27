# Röle bobininin ve güç bobininin ısınması

27.12.2026

## Bugün

- Röle bobini ne ısınır ne yanar. 5 V'luk bir röleye iki dakika 24 V verildiğinde (yaklaşık 8 W) koşu da arıza tespiti de susar.
- Motor, step motor, elektromıknatıs ve solenoit sargısının direnci ısındıkça artar; rölenin ve güç bobininin direnci artmaz.
- Yanan güç bobini, yandığı adımda ısısını açık devrenin direnciyle hesaplar: 13 A için 1,7·10¹⁴ W bildirir.

## Veri sayfaları

| Kaynak | Değer |
|---|---|
| Songle SRD (5, 12, 24 V) | 0,36 W, çekme en çok %75, bırakma en az %10, izin verilen en yüksek gerilim %130, yalıtım sınıfı B/F |
| Panasonic JS (aynı boy, 0,36 W), bobin içinden ölçülmüş | 26 °C odada, kontakta 5 A: %100 gerilimde 29 K, %150'de 48 K; kontakta 10 A: 36,5 K ve 55 K |
| Panasonic JS, çekme gerilimi | 80 °C odada 20 °C'dekinden %22 yüksek |
| Elektrisola P155 (röle bobini teli, poliüretan) | emaye 0,05 mm telde 225 °C'de, 0,25 mm telde 230 °C'de geçer (standart en az 200 °C ister) |

## Karar

1. **Rölenin bobini kendi sıcaklığını taşır.** Isıl direnci 75 K/W: Panasonic eğrilerinden, kontağın payı (75 A² için 7,3 K) düşülünce ve ısınan bakırın direnci hesaba katılınca %100 gerilimde 84, %150'de 68 K/W çıkar.
2. **Bakırın direnci sıcaklıkla artar** (%0,393/K), rölede de güç bobininde de. Röle akımla çeker, bu yüzden sıcak rölenin çekme gerilimi kendiliğinden yükselir.
3. **Bobinin anma gerilimi bir ayardır** (`vcoil`). 0 ise çekme geriliminden bulunur (çekme, anmanın %75'idir). Arıza tespiti etkin gerilimi bunun %130'una karşı tutar.
4. **Bobin 225 °C'de yanar** (`relay_coil_burnt`): telin emayesi geçer, sarımlar birbirine değer. Yanan bobin açık devredir, röle bırakır.
5. **Bir bobinin ısısı, o adımın çözüldüğü dirençle hesaplanır.**

## Sınırlar

- Isıl direnç sabittir. Gerçekte daha sıcak bobin havaya daha kolay ısı verir; sabit değer %100 ile %150 arasında ölçülenden en çok %11 sapar.
- Isınma süresi (üç dakika) rölenin 9 g'lık kütlesinden kestirimdir; ölçülmüş bir eğri bulunamadı.
- Kontak akımının bobine verdiği ısı (10 A'de 10 K) yoktur.
- Gerçekte emayesi geçen bobinde önce sarımlar kısalır ve akım artar; model bunu atlar, doğrudan açar.

## Doğrulama

`WindingHeatTests`: Panasonic'in ısınma ve çekme gerilimi eğrileri; Songle'ın izin verdiği gerilimde susan, üstünde konuşan arıza tespiti; 24 V'ta yanan bobin ve bırakan röle; güç bobininde anma akımındaki direnç; yandığı adımda ısının gerilim × akımı geçmemesi, devrede ve dünyada.
