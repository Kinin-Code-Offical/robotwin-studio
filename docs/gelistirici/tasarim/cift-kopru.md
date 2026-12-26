# Çift köprülü motor sürücü modülleri [cift-kopru]

26 Aralık 2026

## Bugün

- Kütüphanedeki tek iki yönlü sürücü DRV8833. L298N ile TB6612FNG yalnız tek çıkışlı, tek yönlü birer parça (`l298n-ch`, `tb6612-ch`):
  yön girişleri, ENA/PWMA ve STBY yok, motor geri dönemiyor.
- Tek çıkışlı parçalar girişi 5 V'a göre okuyordu: 3,3 V'luk kartın tam PWM'i motora beslemenin üçte ikisini veriyordu. Hızlı modda 5 V'luk
  kartın yarım PWM'ini DRV8833 dörtte üç okuyordu. İkisi de [surucu-mantik] ile düzeldi: giriş, çipin "yüksek" saydığı gerilime göre okunur.

## Karar

1. **İki parça.** `l298n` (kırmızı kart, 43 × 43 mm, soğutuculu; 12V, GND, 5V, ENA, IN1–IN4, ENB, OUT1–OUT4) ve `tb6612fng` (2×8 ayaklı
   kart, 20,3 × 20,3 mm; VM, VCC, GND, AO1, AO2, BO1, BO2, PWMA, AIN1, AIN2, STBY, BIN1, BIN2, PWMB). Tek çıkışlı parçalar kalır:
   kayıtlı projeler onları kullanıyor.
2. **Doğruluk tablosu, ortalamalı.** Köprünün her çıkışı bugünkü ortalamalı yarım köprüdür; girişlerin yüksek kaldığı paylardan
   (a, b, izin e, PWM p) çıkışın yüksek, alçak ve açık payı çıkar:
   - L298N: çıkış kendi girişini izler (yüksek a·e, alçak (1 − a)·e), EN alçakken açıktır. ENA'daki PWM hızlı, girişteki PWM yavaş sönümdür.
   - TB6612FNG: yüksek max(0, a − b)·p·e, iki giriş de alçaksa ya da STBY alçaksa açık, geri kalanda alçak (kısa devre freni). PWM'deki PWM
     yavaş sönümdür.
3. **L298N'in doyması** iki tranzistöre bölünür: her biri 0,7 V + 0,575 Ω (veri sayfasının tipik değerleri: 1 A'de 1,35 + 1,2 V, 2 A'de
   2,0 + 1,7 V). Akım hangi yöne akarsa düşüm ona karşıdır; akım içeri girerken de vardır.
4. **Kartın kendisi.** L298N kartının 78M05'i 12V'tan 5V'u yapar (`reg5v`, kartın köprüsü); kapatılırsa 5V dışarıdan verilir. ENA ile ENB'nin
   köprüleri takılıdır, o ayağa kablo gelince çıkarılmış sayılır. TB6612FNG'nin STBY'ı içeriden aşağı çekilidir: bağlanmazsa sürücü uyur.
   Mantık beslemesi yoksa çıkışlar açıktır (TB6612FNG 1,9 V'ta kapanır, 2,2 V'ta açılır; L298N için sayfada sayı yok, 3 V sayılır).
5. **Isınma.** Çipin bütün çıkışları tek yongadır. TB6612FNG 92 K/W (sayfadaki 1,36 W'lık kart), 175 °C'ta kapanır, 20 K soğuyunca döner.
   L298N kendi soğutucusuyla; ST ısıl korumanın olduğunu yazar, sıcaklığını yazmaz: en yüksek yonga sıcaklığı 150 °C sayılır.
6. **Ayak izi ve model.** İki modülün kendi ayak izi ve 3B modeli olur; kablolar L298N'de vidalı uçlara, sinyaller altı iğneye gelir.
7. **Neden dönmüyor?** Devre denetimi bağlanmamış STBY'ı, olmayan mantık beslemesini ve sürücünün taşıyamayacağı kilitlenme akımını söyler.
8. **Üç ortam.** Devre, araç ve dünya aynı parçayı kullanır; `drive.differential` ile `actuator.set` köprünün iki çıkışını birlikte sürer
   ([arac-geri]).

## Sınırlar

- Anahtarlama tek tek çözülmez: akım dalgalanması ve ölü zaman (50/230 ns) yok, anahtarlama kaybı var.
- L298N'in akım ölçme direnci ayakları kartta toprağa bağlıdır; akım ölçümü yok.
- Boştaki akım sabit değil, beslemeyle orantılıdır.

## Doğrulama

`DualBridgeTests`: iki tablonun bütün satırları (ileri, geri, fren, boşta, uyku), 1 ve 2 A'de L298N'in düşümü sayfanın tipik değerine
karşı, frenle duruşun boşta duruştan kısa oluşu, ENA ile girişten PWM'in farkı, 5V köprüsü, bağlanmamış STBY, iki modüllü aracın iki yöne
sürülmesi, ayak izi ile modelin uçları.
