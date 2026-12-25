# Dört tekerlekli araç

26 Aralık 2026. Montaj sayfasındaki tekerlekli araca ikinci dingilin eklenmesi: dört motorlu araba ve iki motorlu, önü boş
dönen araba. En yaygın iki robot araba gövdesinden biri.

Çekirdek: `Mechanics/Assembly.cs`, `Mechanics/Mechatronics.cs`, `Automation/ApiSession.Vehicle.cs`,
`Sandbox/ProjectAssembly.cs`.

## Bugün

- Araç iki tekerlek ve bir sarhoş tekerdir. Devrede dört motor varsa üçüncüsü ve dördüncüsü aracın ağırlığına girer, ama
  hiçbir tekerleği döndürmez ve hiçbir yerde durmaz.
- Dünyaya montajda bu iki motor güvertede yatan parçadır.

## Karar

1. **Görevler.** Bugünkü `L` ve `R` birinci dingildir (`axle_x`). İkinci dingilin tekerlekleri `L2` ve `R2`.
2. **İkinci dingilin yeri.** `axle2_x`. Verilmezse birincinin gövde ortasına göre simetriği; iki tekerlek birbirine değecekse
   değmeyecek kadar uzağı. İkinci dingil, `L2` ya da `R2`'ye motor verilince veya `axle2_x` yazılınca vardır; `null` yeri otomatiğe bırakır.
3. **Motorların dağılımı.** Hiçbirinin görevi olmayan dört motordan aynı iki hatta bağlı olanlar aynı yanın tekerleklerini
   döndürür. İlk ikisinin görevi varsa, görevsiz iki motor ikinci dingile gider. Tek motor kalırsa olduğu gibi bırakılır (o, bir
   pompa ya da fırça olabilir).
4. **Motorsuz tekerlek** ikinci dingilde boş döner. Birinci dingildeki motorsuz tekerlek bugünkü gibi kilitlidir.
5. **Sarhoş teker** ikinci dingil varken yoktur. Yük dört yaya dağılır.
6. **Sürüş.** `drive.differential` bir yanın bütün motorlarını aynı hızda tutar. Dört tekerlekli araç yan kayarak döner:
   istenen dönüş hızı tekerleklere verilir, gövdenin ulaştığı hız lastiğe ve zemine bağlıdır. Kodlayıcı yolu yanların
   ortalamasıdır.
7. **Dünyaya montaj.** Dört motor plakanın altına takılır: dingil aralığı iki motor gövdesine yetiyorsa gövdeler dingillerin
   arasında, yetmiyorsa dışa dönük durur ve plaka onları örtecek kadar uzar. Motorsuz ikinci dingilin tekerlekleri plakaya
   serbest dönen bir mille bağlanır. Kurulu iki motorlu araca sonradan iki motor eklenince sarhoş teker kalkar.

## Sınırlar

- Direksiyonlu (Ackermann) ön dingil yoktur; o, eklemli bir dünya modeliyle kurulur.
- İki dingilin tekerlekleri aynı çapta ve genişliktedir.

## Doğrulama

`FourWheelTests`:

- Yük dört tekerleğe ağırlık merkezinin dediği kadar düşer.
- İstenen 0,3 m/s tutulur; virajda dört tekerlek yana sürünür ve araç, dingil aralığı açıldıkça daha az döner (1 rad/s istenince
  70 mm'de 0,845, 130 mm'de 0,619).
- Motorsuz ikinci dingilin tekerleği aracın gittiği yol kadar yuvarlanır.
- Aynı araba aracın kendi mekaniğinde ve dünyada (biri yaylı lastik, öbürü zemindeki kauçuk cisim) aynı döner: 70 mm'de 0,760 ve
  0,741, 130 mm'de 0,480 ve 0,443 rad/s.
- Dünyada motorlar birbirine ve plakanın dışına girmez, araç düz gider.
- Hazır araçlar (çizgi izleyen, engelden kaçan, dört pervaneli) bit bit aynı koşar.
