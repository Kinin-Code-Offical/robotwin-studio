# Aracın kolları

26.12.2026

## Bugün

- Araç belgesi (`AssemblyDocument.Links`) şaseye ya da başka bir kola eklemle bağlı parçalar tutar: robot kolu, kıskaç parmağı, kaldırma çatalı, kepçe. Eklem menteşe, kızak ya da sabittir; menteşeyi şemadaki bir servo çevirir.
- Koşu bunları tam benzetir: her kol kendi gövdesidir, çarpar, kırılır, `link:ad` adıyla nesne olarak okunur; servosunun akımı yüküne göre devreden çekilir.
- Ama kolu yapacak bir yol yoktur. Ne `circuit.edit` ne de arayüz kol ekler; kol yalnız dosyası elle yazılmış bir projede bulunur.
- Bir servo birkaç kolu çevirebilir (`ServoScale` −1: aynadaki kıskaç parmağı). Koşu her kola tam bir servo verir: iki parmak servonun iki katı torkla sıkar, devreden ise yalnız sonuncusunun akımı çekilir.
- Araç montaja alınınca kolları gelmez ve bu söylenmez.

## Karar

1. **`circuit.edit`'in yeni işlemi `link`.** Verilen adda kol yoksa ekler, varsa yalnız verilen alanlarını değiştirir, `remove: true` ile çıkarır. Yeni yöntem değil işlem olması `mount` ile aynı nedendendir: "servoyu ekle, kabloyla, kolu tak" tek istektir, ya hep ya hiç yapılır ve `edit.undo` geri alır.
2. **Alanlar** `mount` ve `vehicle` ile aynı dili konuşur: metre, gram, derece; `x`, `y`, `z` eklemin yeridir. Şasede güverteden, başka bir kolda o kolun ekleminden ölçülür, `axis` o parçanın eksenlerindedir. Kol ekleminden kendi +x'i yönünde uzanır.
3. **`circuit.vehicle` kolları `links` listesinde söyler**, verildiği alanlarla. Yazılan her alan aynen geri okunur.
4. **Olmayacak kol adıyla söylenir:** olmayan üst kol, kendine dönen zincir, eksensiz eksen, servo olmayan parça, menteşe olmayan ekleme servo, ters sınırlar.
5. **Bir kol çıkınca ona bağlı olanlar da çıkar**, çıkanların adı yanıttadır. Havada kalan bir kol koşuda sessizce yok olurdu.
6. **Bir servonun kolları onu paylaşır.** Torku ve akımı kollara eşit bölünür, devreden çekilen akım toplamlarıdır. Tek kolda hiçbir sayı değişmez.
7. **Türü değişen aracın kolları da gider**, motor ve algılayıcı yerleri gibi.
8. **Montaj kolu kurmaz ama söyler:** rapora hangi kolların gelmediği yazılır.

## Sınırlar

- Kol düz bir kutudur; kendi modeli yoktur.
- Kolun üstüne algılayıcı ya da kart konmaz: `mount` yerleri şasededir.
- Bir servoyu paylaşan kollardan biri boştayken öteki servonun tamamını alamaz, payını alır.
- Kızağı servo çevirmez: kremayer ve dişlisi yoktur.

## Doğrulama

- Yazılan her alan geri okununca aynıdır; adı, sınırı ve türü yanlış olan her alan adıyla söylenir.
- API ile kurulan bir servo kolu, servonun açısına gider ve ucundaki ağırlığı kaldırır.
- Aynı servoya bağlı iki parmağın bir cismi sıkarken verdiği toplam tork servonunkini aşmaz, devreden çekilen akım tek kolunkiyle aynıdır.
- Üst kolu çıkarınca alttaki de çıkar; geri alınca ikisi de gelir.
- Montaj raporu gelmeyen kolu adıyla söyler.
