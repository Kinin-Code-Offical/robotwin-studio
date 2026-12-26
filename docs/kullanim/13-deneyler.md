# 13. Deneyler: parametre taraması ve güven aralıkları

Bir dünyayı bir kez çalıştırmak bir sonuç verir; bir deney, aynı dünyayı değiştirdiğiniz ayarların her birleşiminde ve her birini birkaç tohumla (sensör gürültüsü, parça toleransları, `random()`) çalıştırıp her ölçütün ortalamasını, standart sapmasını ve %95 güven aralığını verir. Deneyler pencere açılmadan, arka planda ve uygulamanın kendi devre, fizik ve sensör çözücüleriyle koşar.

## Deney dosyası

Deney bir JSON dosyasıdır:

```json
{
  "name": "Serbest düşme",
  "worldFile": "dusen-top.rwworld",
  "duration": 0.3,
  "sampleInterval": 0.005,
  "repeats": 5,
  "seed": 1,
  "tolerances": false,
  "firmware": true,
  "factors": [
    { "target": "environment.Gravity", "values": ["9.81", "1.62"] },
    { "target": "Top.z", "from": 0.5, "to": 1.5, "steps": 3 }
  ],
  "metrics": [
    { "name": "en yüksek hız", "source": "Top.speed", "reduce": "max" },
    { "name": "düşüş", "source": "Top.z", "reduce": "range" }
  ]
}
```

- **duration** her koşunun simüle süresi (s), **sampleInterval** ölçütlerin hangi sıklıkla okunduğu.
- **repeats** her birleşimin kaç kez çalışacağı; tohumlar `seed`, `seed + 1`, … olur. Aynı tohum aynı gürültüyü ve aynı tolerans çekilişini verir: deney birebir tekrarlanabilir.
- **tolerances** açıksa her koşuda parça değerleri tolerans bantlarından yeniden çekilir (Monte Carlo).
- **firmware** kapalıysa kartların yazılımı çalışmaz; yalnız devre ve mekanik.

### Etkenler

| Hedef | Ne değişir |
| --- | --- |
| `environment.<ayar>` | Ortam: `AmbientC`, `Gravity`, `Friction`, `WindX`, `WallHeight`, `AirDensity` … |
| `<nesne>.<parametre>` | Bir parçanın parametresi, anahtarıyla: `rpm`, `fault`, `fault_value`, `model` … |
| `<nesne>.x`, `.y`, `.z`, `.roll`, `.pitch`, `.yaw` | Yerleştirildiği konum (m) ve duruşu (°) |
| `<nesne>.mass` | Kütlesi (kg) |

Nesne adıyla ya da kimliğiyle yazılır. Değerler `values` ile tek tek ya da `from`–`to` aralığında `steps` adımla verilir. Birden çok etkenin her değeri birbiriyle birleştirilir.

### Kampanyalar: çekilen değerlerle binlerce koşu

Izgara yerine her koşunun etkenleri çekilebilir: `"sampling": "random"` ya da `"latin"` (Latin hiperküp: her etkenin aralığı örnek sayısı kadar dilime bölünür, her dilimden bir kez çekilir) ve `"samples": 2000`. Bir aralığın dağılımı `distribution` ile seçilir: `uniform` (varsayılan), `log` (oran aralıkları için: 1 g'dan 10 kg'a bir kütle), `normal` (`from` ve `to` %95 bandı); değer listesi olan etken bunlardan birini çeker. Çekilişler `seed`'den gelir, aynı kampanya aynı koşuları verir. Koşular çekirdeklere dağıtılır; sonuçlar sırayla tek tek koşmuşçasına bit bit aynıdır (kartlarının yazılımıyla da); `"parallel": false` sırayla koşturur. Uygulamada **Deney planı** kutusu, **Örnek** sayısı ve **Çekirdeklerde yan yana** anahtarı aynı şeydir; etken aralığının sonuna `log` ya da `normal` yazılır (`0.001..10 log`).

API'den bir deney koşunun bir anından da dallanabilir: `"from_checkpoint": "c1"` (`sim.checkpoint` ile alınmış bir checkpoint) her koşuyu o durumun kendi kopyasından başlatır, `duration` oradan sayılır ve etkenler o anda verilen komutlardır, örneğin `[3, 6, 9]` değerleriyle `"actuator.M1.voltage"`. Her birleşim bir kez koşar: rastgele üreteçler durumun parçasıdır, bir tekrar aynı koşu olurdu.

Bir etken üretim toleransıyla da yazılabilir: `{"target": "Kol.length", "nominal": 0.12, "tolerance": 0.0005}` ya da `"tolerancePercent": 2`; bant `uniform`da aralığın kendisi, `normal`da %95'idir. `experiment.uncertainty` böyle bir kampanyayı Monte Carlo çalışması olarak okur: başarı oranı ve Wilson %95 aralığı, başarısızlığa yol açan etkenler (lojistik regresyon katsayısı ve Spearman ρ), her ölçütün ortalaması, aralığı, yüzdelikleri ve histogramı.

Kampanyanın raporu koşuları tek tek değil birlikte okur: her ölçütün ortalaması, yayılımı ve yüzdelikleri (%5, ortanca, %95), her etkenle sıra korelasyonu (Spearman ρ: ±1 onu izler, 0'a yakın ona bağlı değil) ve ölçütünü kaçıran koşuların etken aralıkları. `summary.csv` ölçüt başına bir satırdır; her koşu `runs.csv`'dedir.

`ExperimentCampaignTests` üç kampanyayla sınar. 0,1–1 m'den bırakılan, kütlesi 1 g–10 kg (log) 2000 kutunun her biri boşlukta √(2h/g)'nin %0,2 içinde iner (ρ yükseklik +1,000, kütle −0,035); havada en hafif onda bir %9,5 geç, en ağır onda bir zamanında iner. 1 g–100 kg, 0,1–2 m ve her yöne döndürülmüş 2000 kutunun hepsi bir yüzünün üstünde durur. 30 m ve 100 g'ye kadar (233 m/s) 1 mm'lik levhaya düşen 1000 bilyenin hiçbiri levhadan geçmez. 2000 koşu bu bilgisayarda 1–5 s sürer.

### Ölçütler

| Kaynak | Ne okunur |
| --- | --- |
| `<nesne>.x`, `.y`, `.z` | Orijininin konumu (m): yerleştirildiği taban noktası, nesneyle birlikte döner |
| `<nesne>.cx`, `.cy`, `.cz` | Kütle merkezinin konumu (m) |
| `<nesne>.speed` | Kütle merkezinin hızı (m/s) |
| `<nesne>.distance` | Kütle merkezinin koşu boyunca aldığı yol (m) |
| `<nesne>.roll`, `.pitch`, `.yaw` | Duruşu (°) |
| `<nesne>.tilt` | Kendi yukarısının düşeyden ne kadar eğildiği (°): bir kâğıdın düz yatmaktan eğimi, hangi yöne olursa |
| `<nesne>.temperature` | Sıcaklığı (°C) |
| `node:<hat ya da parça.pin>` | Gerilimi (V) |
| `machine:<nesne>.<büyüklük>` | Bir makinenin büyüklüğü, API'deki `machine.get` anahtarlarıyla: silindirin `x` (m), `v`, `pa`, `pb` (bar), ünitenin `p` … |
| `pin:<kart>.<pin>` | Bir kart pininin gerilimi (V) |
| `pose:<nesne>.x` … | `<nesne>.x` ile aynı (API'deki adı) |
| `latency:<kaynak>@<eşik> -> <kaynak>@<eşik>` | Gecikme (s): ilk kaynak eşiğinin üstüne her çıktığında saat başlar, ikincisi kendi eşiğine çıkınca durur; her duruş bir örnek. Kaynaklar yukarıdakilerin hepsi olabilir. Örnek: algılayıcının çıkışından motorun hızına, `latency:node:Sensör.OUT@2.5 -> Motor.speed@0.1` |
| `hinge:<nesne>.<bant>.<büyüklük>` | Canlı menteşenin bir bandı (1'den): `angle` (°), `moment` (N·m), `strain`, `peak_strain`, `set_angle` (°), `cycles` (katlanma), `damage` (Miner toplamı), `broken` (0 ya da 1) |

Bir döngünün süresi böyle bölünür: algılayıcıdan kartın girişine, girişten çıkışa (kodun tepkisi), çıkıştan sürücüye ve motora birer gecikme ölçütü, her biri zincirin bir halkasını verir. Bir pinden pine kodun tepkisi, ortak benzetimin adımı kadar çözülür (kart girişindeki değişimi bir sonraki adımda görür). Bir Uno'da D2'yi D9'a kopyalayan bir döngü, DRV8833 ve TT motorla ölçüldüğünde: kod bir adım (50 µs), köprünün yarı iletime geçmesi 1,37 ms (girişinin 2 ms'lik süzgeci), motorun akımının durma akımının yarısına çıkması 1,9 ms, motorun yarı hızına varması 19 ms. Her kenarda aynı.

**reduce** örnekleri tek sayıya indirir: `final` (son değer), `mean`, `min`, `max`, `rms`, `range` (en büyük − en küçük)
ya da bir an: `time ≤ 0,01` (`time <= 0.01` da olur) değerin ilk kez 0,01'e indiği, `time ≥ 1` ilk kez 1'e çıktığı an (s);
aştığı iki örneğin arasına yerleştirilir, hiç olmadıysa sayı yoktur. Bir kâğıdın inişi
`{ "source": "Kâğıt.z", "reduce": "time <= 0.01" }`. `period` değerin salınımının ortasından her yukarı geçişi arasındaki
ortalama süredir (s): bir sarkacınki, bir yayınki. Bir gövdenin ya da makinenin anı, fiziğin onu hesapladığı anla
tarihlenir (fizik 1 ms'lik adımlarla ilerler, kalanı bir sonrakine bırakır); böylece ne kadar sık örneklenirse örneklensin aynı çıkar.

**accept** (isteğe bağlı) bir koşunun geçmesi için vermesi gerekeni söyler: `"≤ 0,2"`, `"< 0,2"`, `"≥ 1"`, `"> 1"` ya da `"0,1 … 0,3"` (`<=`, `>=` ve `..` da okunur). Ölçütü olan her ölçüt aralığın içindeyse koşu geçer; rapor kararla açılır (**Passed** ya da **Not passed**, kaç koşunun bütün ölçütleri karşıladığı ve kalan her koşunun ne verdiği), ölçütü olan her tablonun bir *passed* sütunu, `runs.csv`'nin `accepted`, `summary.csv`'nin `accepted` ve `runs` sütunları olur. Pencerede her ölçüt satırının bir **kabul** kutusu var.

**theory** (isteğe bağlı) bir formülün ölçüt için verdiği değerdir: rapor her birleşimin ölçülen ortalamasını onun yanına,
farkı onun payı olarak yazar. 0,2 m bırakılan bir kutu oraya √(2h/g) = 0,2019 s'de varır; ölçülen 0,2017 s (−%0,08):

```json
{ "name": "0,2 m aşağı", "source": "Kutu.z", "reduce": "time <= 0.3", "theory": 0.2019 }
```

```json
{ "name": "strok", "source": "machine:Silindir.x", "reduce": "max", "accept": "≤ 0.2" }
```

Deney ilk koşudan önce bütünüyle denetlenir: bir etkenin hedefi ya da değeri, bir ölçütün kaynağı, indirgemesi ya da kabul ölçütü doğru değilse deney, bütün sorunlar bir arada listelenerek durur (çıkış kodu 2); her koşu aynı hatayla düşmez. Yine de düşen koşular raporun en üstünde, hata hata ve vurduğu koşularla özetlenir; hiç koşusu bitmemiş bir birleşim sıfır değil sayı yok (—) gösterir.

Pencereden: **Simülasyon → Deney: parametre taraması…** açık dünyada etkenleri ve ölçütleri listeden seçtirir, deneyi arka planda çalıştırır, her birleşimin ortalamasını ve güven aralığını gösterir ve dosyaları **Belgeler\RobotWin\Deneyler** altına, çalıştırılan dünyanın bir kopyasıyla birlikte yazar. **Deneyi kaydet** ayarları JSON olarak saklar; komut satırı aynı dosyayı çalıştırır.

Rastgele bir şey içermeyen bir dünyada (gürültülü sensör, tolerans, `random()` yoksa) her tohum aynı sonucu verir; standart sapma 0 çıkar.

### Ölçüm grafiği

Bir ölçüt, kaynağı ve indirgemesi yerine bir düğüm grafiğiyle de ölçülür: satırdaki **Grafik…** onu düğüm editöründe açar (satırın kaynağı ve indirgemesiyle başlar: Kanal → özet → Ölçüt). Kanallar yukarıdaki kaynakların hepsi olabilir; aradaki düğümler **Alçak geçiren** ve **Yüksek geçiren süzgeç** (birinci derece, köşe frekansı Hz), **Türev**, **İntegral**, **Ölçek** (kazanç, kayma), **Mutlak değer**, **İki kanal** (A + B, A − B, A × B, A ÷ B; B, A'nın anlarında okunur) ve **Eşik** (seviye ve histerezis; 0/1 sinyali verir). Özetler sinyali bir sayıya indirir: **RMS**, **Ortalama** (ikisi de zamana göre ağırlıklı), **En büyük**, **En küçük**, **Aralık**, **Son değer**, **Periyot**, **FFT** (tepe frekansı ya da genliği, bir alt sınırın üstünde) ve bir 0/1 sinyalinin **İlk yükselişi**, **İlk düşüşü**, **Yükseliş sayısı**, **Yüksekte kalma süresi**, **Doluluk oranı**. Grafiğin sonunda tek bir **Ölçüt** düğümü olur: ölçütün değeri onun girişindeki sayıdır, kabul ölçütü onda da yazılabilir. **İz** düğümü bağlandığı sinyali deney klasöründe `traces.csv`'ye (birleşim, tohum, iz, t, değer) yazar.

Soketler türüne göre renklidir (sinyal mavi, 0/1 turuncu, sayı yeşil) ve yanlış tür bağlanmaz: bir sayı sinyal bekleyen girişe gitmez, 0/1 sinyali her sinyal girişine gider; döngü kurulmaz. Ekleme **Düğüm ekle**, tuvalde **Shift+A** ya da çift tıkla, arayarak; bağ bir çıkıştan girişe sürüklenir, bağlı bir girişten sürüklenince söküldüğü yerden başka yere taşınır; **Delete** seçili düğümleri siler, tekerlek yakınlaştırır, sağ ya da orta tuşla sürüklemek kaydırır, **F** hepsini sığdırır. Seçili düğümün ayarları sağda, grafikte eksik ne varsa altta yazılır; eksik bir grafik kaydedilmez. **Dene** deneyin ilk birleşimini bir kez çalıştırır, her bağın değerini üstüne, Ölçüt düğümüne geçip geçmediğini yazar ve izleri altta ortak grafikte çizer.

![Ölçüm grafiği: sarkaç topunun x'i yüksek geçiren süzgeçten FFT'ye ve ölçüte; denenince 0,913 Hz, geçti](../images/measure-graph.png)

Grafik deney dosyasındaki ölçütün içindedir; başsız çalıştırma, API ve AI aynı dosyayla ölçer. Sarkacın salınım frekansı:

```json
{ "name": "Salınım frekansı", "accept": "0.5 … 1.5", "graph": {
  "nodes": [
    { "id": "channel1", "kind": "channel", "params": { "source": "Sarkaç topu (Ø40 çelik).x" } },
    { "id": "highpass1", "kind": "highpass", "params": { "fc": "0.1" } },
    { "id": "fft1", "kind": "fft", "params": { "what": "peak_hz", "min_hz": "0.2" } },
    { "id": "criterion1", "kind": "criterion", "params": { "name": "Salınım frekansı" } },
    { "id": "trace1", "kind": "trace", "params": { "name": "Salınım" } } ],
  "links": [
    { "from": "channel1", "to": "highpass1", "input": "in" }, { "from": "highpass1", "to": "fft1", "input": "in" },
    { "from": "fft1", "to": "criterion1", "input": "in" }, { "from": "highpass1", "to": "trace1", "input": "in" } ] } }
```

Doğrulama (`MeasureGraphTests`): 50 Hz'lik 1 genlikli sinüs ve 0,5 DC için RMS √0,75, ortalama 0,5, FFT tepesi 50 Hz, 0,5 Hz alçak geçiren DC'yi, 1 Hz yüksek geçiren sinüsü bırakır, eşiğin üstünde yarı zaman ve periyot başına bir yükseliş; bir rampanın türevi eğimi, integrali ∫3t dt = 1,5. 1 m'den bırakılan topun yüksekliği eşikten geçince yarı yola √(2·0,5/g) = 0,319 s'de varır; yüksekliğin türevinin en büyüğü ölçülen hızla aynı (4,39 m/s); yanlış türde bağ ve Ölçüt düğümü olmayan grafik koşudan önce reddedilir. Sarkacın salınımı 0,913 Hz (periyot 1,095 s; bileşik sarkaç formülü ≈ 1,11 s).

## Çalıştırma

```powershell
RobotWinStudio.exe --experiment deney.json --experiment-out sonuclar
```

`--experiment-world dunya.rwworld` deneydeki dünya dosyasının yerine geçer. Klasöre şunlar yazılır:

- **runs.csv:** her koşu, birleşimi, tohumu, etken değerleri ve ölçütleri;
- **summary.csv:** her birleşimde her ölçütün n, ortalama, standart sapma ve %95 güven aralığı;
- **report.md:** neyin çalıştırıldığı ve her ölçüt için bir tablo;
- **experiment.json:** çalıştırılan deney, dünya dosyasının tam yoluyla (tekrar için);
- **junit.xml:** koşular JUnit test durumları olarak, CI'ın okuduğu test raporu (GitHub Actions, GitLab, Jenkins): bir
  ölçütü kaçıran koşu kaçırdığıyla birlikte failure, bitemeyen error, her ölçütün değeri çıktısında;
- **progress.log:** ilerleme.

Çıkış kodu 0 ise bütün koşular bitti (ve kabul ölçütlerini karşıladı), 1 ise bazıları hata verdi (hatası `runs.csv`'de ve raporun en üstünde), 2 ise deney başlayamadı (bütün sorunlar yazılır), 3 ise bütün koşular bitti ama bazıları bir kabul ölçütünü karşılamadı.

## API'den, uygulama açılmadan

Bir ajan ya da betik aynı deneyi API'den çalıştırır: deney `spec` olarak (ya da kaydedilmiş bir `file`) verilince
`experiment.run` yüklü dünyayı çalıştırır, kararı, her birleşimin istatistiklerini ve her koşuyu döndürür; `out` aynı dört
dosyayı yazar. Sonra `analysis.run` bir koşuyu render'ın kaydettiği gibi kaydeder ve `video` ile `analysis.export` tek bir
HTML sayfası yazar: önce deneyin kararı, ölçütleri ve koşuları, sonra hareketli resim olarak oynatma (her karenin köşesinde
zamanı, gövdelerin gölgesi zeminde) ve grafikler. `python/examples/paper_drop.py` bunu A4 kâğıt düşürme için yapar.
Hazır örnekler API'den İngilizce adlarla açılır; aşağıdaki deney Türkçe adları kullandığı için dünyası
`world.load`'a `"language": "tr"` verilerek yüklenir:

```json
{
  "name": "A4 kâğıt düşürme", "duration": 5, "sample_interval": 0.005, "repeats": 1, "firmware": false,
  "factors": [{ "target": "A4 kâğıt (80 g/m²).pitch", "values": [8, 9, 10] }],
  "metrics": [
    { "name": "iniş (s)", "source": "A4 kâğıt (80 g/m²).z", "reduce": "time <= 0.01", "accept": "1.43 .. 3" },
    { "name": "en büyük eğim (°)", "source": "A4 kâğıt (80 g/m²).tilt", "reduce": "max", "accept": "> 12" },
    { "name": "sondaki hız (m/s)", "source": "A4 kâğıt (80 g/m²).speed", "reduce": "final", "accept": "<= 0.01" },
    { "name": "sondaki eğim (°)", "source": "A4 kâğıt (80 g/m²).tilt", "reduce": "final", "accept": "<= 1" }
  ]
}
```

Düz düşen bir kâğıt son hızında (yaklaşık 1,06 m/s) 1,5 m'yi 1,43 s'de alırdı. Kısa kenarı çevresinde 8°, 9° ve 10° eğik
bırakılan kâğıtlar 1,73, 1,78 ve 1,98 s'de iner; havaları onları 18°, 28° ve 58°'ye kadar sallar, yere değen kenarları eğilir. Yana kayarak inen kâğıt
altındaki havanın üstünde bir süre kayar; her biri sonunda düz ve durgun yatar: üçü de geçer. Deney, düşüşün ve ardından kaymanın 5 s'lik kaydı, 101 karelik videosu ve sayfa on beş saniyeden kısa sürer (eğilen kâğıt 35 parçadır). MCP'de araçlar
`run_experiment`, `run_analysis`, `replay_video` ve `export_report`.

## Bir tasarımı optimize etmek

Deney kendisine verilen düzeyleri ölçer; `experiment.optimize` en iyilerini kendisi arar. Tanımında deneyin koşu ayarları
ve ölçütleri, etkenlerin yerine de **değişkenler** vardır: her biri sınırlarıyla (`min`, `max`; sayılan bir şey için
`integer`, nereden başlanacağı için `start`); bir de **hedef** (olabildiğince küçültülen ya da büyütülen bir ölçüt, ya da
bir değere getirilen: `goal: "target"`) ve deneme **bütçesi**. Her deneme dünyayı bir deneyin koşusu gibi çalıştırır.
Arama CMA-ES'tir: her kuşağın denemelerini sıralayıp hangi yöne ve ne kadar gideceğini öğrenir; türev istemez, gürültüyle
ve birlikte etki eden değişkenlerle başa çıkar. Ölçütlerin kabul aralıkları (`accept`) tasarımın kısıtlarıdır: dışında
kalan bir tasarım içindekilerin hepsinden sonra sıralanır, yakın olan önce; bu yüzden bulunan en iyi tasarım çoğu zaman
bir ölçütün sınırındadır.

Yere bırakılan bir kutu serbest düşüşte t = √(2(z₀ − 0,03)/g) sonra iner: 0,4 s'de indiren yükseklik istenince arama 36
denemede 0,815 m'yi bulur (formül 0,8148 m verir, iniş 0,4004 s); 0,35 s içinde inen en yüksek bırakma istenince 0,631
m'lik sınırın hemen altına yerleşir:

```json
{
  "name": "0,4 s'de inen düşüş", "duration": 0.6, "sample_interval": 0.002, "firmware": false,
  "variables": [{ "target": "Kutu.z", "min": 0.3, "max": 2.0 }],
  "metrics": [{ "name": "landing", "source": "Kutu.z", "reduce": "time <= 0.03" }],
  "objective": { "metric": "landing", "goal": "target", "target": 0.4 },
  "budget": 36
}
```

Birden çok `objectives` verilince arama ilkini izler, yanıta **Pareto cephesi** eklenir: denenen tasarımlardan hiçbir
başkasının her hedefte geçemediği olanlar. `out` `trials.csv` (her deneme), `optimize.json` (yeniden çalıştırmak için
tanım) ve `report.md` (en iyi tasarım, kuşaklara göre en iyi hedef, cephe) yazar. `method: "random"` sınırlar içinde
rastgele noktalar dener: karşılaştırmak için bir taban. Uzun süren bir koşuda `method: "bayes"` çok daha az deneme ister:
bir Gauss süreci hedefi o ana kadarki denemelerden öğrenir, sonraki deneme beklenen iyileşmenin en büyük olduğu yere gider
(Latin hiperküp başlangıcından sonra); kutunun 0,4 s'lik yüksekliği 12 denemede 0,816 m çıkar. İki hedefte `out` cepheyi
de çizer, `pareto.svg`; rapor onu gösterir. Python'da `sim.optimize(spec)`; MCP'de `optimize_design`.

## Python ve Jupyter

`python/robotwin/experiment.py` aynı deneyi Python'dan kurar ve çalıştırır (başsız çalıştırıcı `RobotWin.Headless --experiment` ile); sonuç tabloları `to_pandas()` ile DataFrame olur. `python/examples/experiment.ipynb` sıcaklık ve kütle taramasını güven aralığı çubuklarıyla çizer. Ayrıntı: [python/README.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/python/README.md).

## Güven aralığı

Bir birleşimin *n* koşusunda ölçütün ortalaması *x̄*, örnek standart sapması *s* ise %95 güven aralığı *x̄ ± t·s/√n*'dir; *t*, *n − 1* serbestlik dereceli Student t dağılımının iki yanlı %95 değeridir (*n* = 2'de 12,71, *n* = 10'da 2,26, çok koşuda 1,96). Tek koşulu birleşimin aralığı verilmez.
