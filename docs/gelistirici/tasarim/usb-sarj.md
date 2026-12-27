# USB-C şarjlı pillerin çeviricileri

27.12.2026

## Bugün

- USB-C girişli paketlerde şarj devresi, USB'den aldığı akımı aynen hücrelere geçiren bir regülatördür. İki hücreli pakette 5 V · 1 A girer, 8 V · 1 A çıkar: hücrelere giren gücün üçte birinden fazlası yoktan gelir. Dörtlü AA'da bu pay daha da büyüktür.
- 1,5 V'luk lityum AA'nın içindeki düşürücü de aynı regülatördür: hücrenin 3,7 V'u ile 1,5 V arasındaki fark ısı olur. Bu kayıp görünmesin diye hücrenin kapasitesi 1,7 Ah yazılmıştır; üzerinde 2600 mWh yazan pilin içinde 6300 mWh vardır.
- Boş hücre de tam akımla şarj edilir, dolan pil için şarj hiç bitmez.

## Kaynaklar

- Injoinic IP2326 (5 V'tan iki ya da üç hücreyi şarj eden yükseltici): 5 V'tan 8 V · 1 A verirken verim %94, 8 V · 1,5 A verirken %92, 12 V · 1 A verirken %91,5. Çalışırken kendisi 20 mA çeker. 6 V'un altındaki pakete 100 mA verir. Akım 200 mA'in altına inip 30 s öyle kalınca durur, paket 8 V'un altına inince yeniden başlar. Girişi 4,55–4,65 V'a düşünce akımını kısar.
- TP4056 (tek hücrenin doğrusal şarj çipi): 1 A'lik ayarda 2,9 V'un altındaki hücreye 130 mA verir, eşiğin geri payı 80 mV'tur. Akım, ayarın onda birine inince durur. Çalışırken 150 µA çeker.
- XTAR AA 1,5 V 2000 mAh pilin sökümü (ChargerLAB): içindeki IP5167 bir düşürücü çeviricidir, en yüksek verimi %96'dır. Pil 0,3 A'de 2120, 1 A'de 1863, 1,5 A'de 1663 mAh verir.

## Karar

1. **Paketin çeviricileri bir güç dengesidir** (`PackConverter`): girişinden çektiği güç, çıkışına verdiği ile kaybının toplamıdır. Anahtarlaması tek tek değil ortalamasıyla hesaplanır.
2. **Birden çok hücreli paketin şarjı yükselticidir.** Kaybı girişindeki 0,14 Ω ve çalışırken çektiği 20 mA'dir: IP2326'nın 5 V'taki üç verimini binde beş içinde verir. 8 V · 1 A için USB'den 1,7 A çeker.
3. **AA'lar tek tek şarj edilir**: her hücre USB'den kendi akımını çeker, dördü birlikte dört katını; aradaki gerilim ısıdır. Tek hücreli 18650 de böyledir.
4. **Boş hücreye önce akımın onda biri verilir**: hücre başına 2,9 V'un altında (yükselticide 3 V).
5. **Şarj biter**: akım, ayarın onda birine (yükselticide beşte birine) inince. Hücre 4,05 V'un (yükselticide 4,0 V) altına inince yeniden başlar.
6. **AA'nın düşürücüsünün kaybı I² · 0,35 Ω'dur**: XTAR'ın üç kapasitesinin oranlarından. Hücrenin kapasitesi üzerinde yazan enerjidir: 2600 mWh / 3,7 V = 0,7 Ah. Şarj akımı da ona göre 0,35 A'dir (yarım C; 650 mAh'lik Altizure AA'nın sayfasında 325 mA yazar).
7. **Zayıf giriş**: girişi 4,65 V'un altına inen yükseltici akımını kısar, 4,55 V'ta durur.

## Sınırlar

- Pillerin şarj girişi bir bilgisayar portu değil, 5 V'luk bir şarj aletidir.
- Çeviricilerin dalgacığı, sesi ve çipin kendi sıcaklığı yoktur; kayıpları pilin ısısıdır.
- 1,5 V'luk pillerin bazıları boşalmaya yakın 1,1 V'a iner; burada sonuna kadar 1,5 V'tur.
- Hızlı şarj (5 V'un üstünde bir giriş) yoktur.

## Doğrulama

- `PackConverterTests`: IP2326'nın üç verimi, XTAR'ın üç kapasitesinin oranı, dört paketin şarjında USB'den alınan güç ile hücrelere giren gücün ve ısının dengesi, ön şarj, bitiş ve yeniden başlama, zayıf giriş.
- SPICE çıktısı aynı devreyi ngspice'ta aynı gerilimlerle verir.
