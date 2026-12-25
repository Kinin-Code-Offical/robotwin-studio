# Motor sargısının yüksek frekansta davranışı ve servonun akımı

25 Aralık 2026. Fırçalı DC motorun sargısının PWM frekanslarında kaybedip kazandıklarının ve servonun beslemesinden çektiği
akımın tasarımı.

Çekirdek: `Analog/Devices/Active.cs` (`DcMotor`, `Servo`), `Sandbox/CircuitBooks.cs`, `Sandbox/WorldPhysics.Thermal.cs`.

## Bugün

- Sargı bir direnç ile ideal bir bobin. Katalogdaki endüktans 1 kHz'de ölçülür; motorun sacındaki girdap akımları daha
  yukarıda alanı dışarı iter, endüktans 100 kHz'de katalogdakinin beşte birine kadar düşer ve geride kalan bir direnç olur.
- İdeal bobin hiç kaybetmediği için köprü sustuğunda transistörlerin ve diyotların sığasıyla yüzlerce mikrosaniye çınlıyor:
  hazır `motor-driver` devresi 270 kHz'lik bu çınlamayı saniyede 680 bin adımla izliyor. Gerçek sargıda birkaç salınımda söner.
- PWM'in dalgacığı motoru ısıtmıyor.
- Servo, çekeceği akımı her çözücü adımında bir önceki adımın gerilimine göre yeniden kuruyor. Önünde bir süzgeç bobini ya da
  motor sargısı varken akım hemen değişemez, gerilim adım başına bir çarpanla büyür. Adımı kısaltmak düzeltmez: 100 µH'nin
  ardındaki SG90'ın ucunda 40 V görünüyor, 20 ms 160 bin adım sürüyor, bazı devrelerde çözücü duruyor.

## Karar

1. **Sargı iki parça.** Endüktansın beşte biri havadan geçer ve ideal kalır; beşte dördü demirden geçer ve girdap akımlarını
   temsil eden bir dirençle paralel durur. Köşe frekansı 40 kHz: endüktansın 20 kHz'de %84'ü, 50 kHz'de %51'i, 100 kHz'de %31'i
   kalır, 1 kHz'de katalogdaki değer aynen durur.
2. **Kendi bilinmeyeni.** Demirin alanı devrenin çözdüğü üçüncü bir akım. Küçük sinyal çözümlemesi (frekans yanıtı, döngü
   kazancı) aygıtın adım boyuna tersle doğrusal olmasına dayanır; iç değişkene katlanmış bir biçim onu bozardı.
3. **Isı ve enerji.** Dirençte kaybolan güç gövdenin düğümüne gider: motorun demiri orada. Sargının enerjisi iki parçanın
   alanının toplamıdır. Kayıp adımın ortalaması olarak yazılır, çünkü mikrosaniyelerde söner.
4. **Servonun akımı zamana bağlı.** Bir adımın içinde servo bir dirençtir; işinin istediği akıma 1 ms'lik bir gecikmeyle
   varır. Mekanizmanın sürdüğü servoda motorun verdiği iletkenlik olduğu gibi kalır.

## Sınırlar

- Ortalama alınan köprülerde (analogWrite'ın hızlı kipi) dalgacık devrede yoktur, bu yüzden demir kaybı da görünmez.
- Köşe frekansı bütün motorlarda aynı. İnce saclı fırçasız ve demirsiz rotorlu motorlarda daha yüksektedir.
- Adım motoru, röle ve solenoid sargıları ideal kalır.

## Doğrulama

- Kilitli motorun empedansı 100 Hz ile 1 MHz arasında kapalı formülle 10⁻⁶ içinde aynıdır.
- 20 kHz, %50 PWM'de demirdeki kayıp harmoniklerin toplamını %3, bakırdaki %0,5 içinde tutar; verilen enerji kayıplarla
  ve sargıda kalanla kapanır.
- 10 µH ile 10 mH arasındaki bobinlerin ve bir motor sargısının ardındaki servo beslemesini bulur, akımını çeker, çözücü
  60 ms'yi 3000 adımın altında geçer.
- Kitaplık parçalarından rastgele bağlanmış 9000 devrede duran kalmaz.
