# Operatör paneli API'de: öğeler, ekranlar, alarmlar

24 Aralık 2026. Dünyanın operatör panelini (HMI) penceresiz kurma, okuma ve alarmlarını izleme.

Çekirdek: `Sandbox/HmiWidget.cs`, `Sandbox/HmiAlarms.cs`, `Sandbox/HmiCheck.cs`, `Sandbox/WorldPhysics.Alarms.cs`.
API: `Automation/ApiSession.Panel.cs`.

## Bugün

- Panel dünyayla saklanır, ama yalnız uygulamanın tasarımcısında kurulur. Bir betik hücreyi, PLC'yi ve programını kurabilir,
  panelini kuramaz.
- Alarmları yalnız uygulamanın penceresi izler ve 100 ms'de bir yoklar. Penceresiz bir koşuda alarm hiç gelmez. İki yoklama
  arasında gelip geçen bir alarm pencerede de görünmez; hızlı koşuda yoklama aralığı benzetim süresinde uzar.
- Alarm geçmişi 5000 kayıtla sınırlıdır ve en eski kayıt silinir, alarm hâlâ sürüyor olsa bile: çırpınan bir alarm, süren bir
  HH alarmını listeden düşürür.

## Karar

1. **Alarmlar dünyanın içinde, her PLC taramasından sonra izlenir.** Program taramayı bitirince o PLC'nin alarmları, bıraktığı
   değerlerle bir kez denetlenir. Sonuç koşunun hızına ve ne sıklıkla sorulduğuna bağlı değildir. Bir tarama süren alarm da kaydolur.
   Durumla birlikte denetim noktasına girer.
2. **PLC'si yazılmamış alarm dünyanın ilk PLC'sinindir**; `HmiCheck` onu zaten öyle okur.
3. **Süren alarm geçmişten düşmez.** Sınır dolunca önce geçmiş ve onaylanmış, sonra geçmiş en eski kayıt gider.
4. **Yöntemler.** `panel.get` (ölçü, ekranlar, öğeler ve şimdiki değerleri, bulunan sorunlar), `alarm.list` (tanım başına bir satır:
   sürüyor mu, onaylandı mı, kaç kez geldi; istenirse son kayıtlar), `alarm.acknowledge`. Öğenin değişkeni `plc.set` ile yazılır.
5. **Düzenleme `world.edit` içindedir**: `panel`, `screen`, `widget`, `alarm`. Bir öğe numarasıyla ya da etiketiyle seçilir; aynı
   etiketten iki tane varsa numara istenir. Türler ve roller İngilizce sözcüklerdir (`lamp`, `button`, …); dosyada kalan adlar değişmez.
6. **Programda olmayan değişken reddedilmez, söylenir.** Aynı istekte program sonra yazılabilir. Düzenlemenin sonunda kalan her
   sorun `warnings` içinde, en yakın adla birlikte verilir; `panel.get` de `problems` içinde gösterir.
7. **Pencere kendi izleyicisini tutmaz, koşununkini okur** (25 Aralık 2026). `IEnginePlcs.Alarms` o anın değerlerini verir,
   `AcknowledgeAlarms` ve `WatchAlarms` komuttur; üçü de bir adımın bitmesini beklemez. Koşu, dünyanın listesini değil kendi
   kopyasını gezer: tasarımcı aynı listeye koşu sürerken ekleme yapabilir. Değişen listede aynı kalan alarm (geri almanın
   koyduğu kopya da) ve yerinde değiştirilen alarm geçmişini korur, silinen alarm kayıtlarıyla gider.

## Sınama

- Tek tarama (10 ms) süren alarm: 5 saniyede 5 kez gelir, `alarm.list` 5 sayar.
- Panel API ile kurulur, kaydedilir, yeniden açılır: aynı panel.
- Denetim noktasına dönülünce alarmların durumu da döner.
- 5000 sınırını aşan çırpınan alarm, süren alarmı düşürmez.
- Yanlış değişken en yakın adıyla söylenir; aynı etiketli iki öğe numara ister.
- Başka bir iş parçacığı alarmları okurken, onaylarken ve değiştirirken koşu sürer: tek tarama süren alarm yine 5 kez sayılır.
- Öz sınama `panel-alarms`: penceredeki liste bir saniyede bir kez bakar, kısa alarmı gösterir; satıra basınca koşu onaylanmış sayar.
