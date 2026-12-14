# Buhar: taşıyan hava çözülür, hacim olarak çizilir

Yol haritası: 0.16 `buhar-hava`, `buhar-hacim`.

## Bugün ne yanlış

`buhar-kapak` şablonunda (bardak r 35 mm, ağzı z 112 mm, 6 mm üstünde yarısını örten çelik kapak) kaynayan suyun buharı saniyede 20
parsel olarak çıkıyor. Her parsel kendi havasını taşıyan bir küre: kapak aşağı, bardağın duvarı ortaya itiyor, parsel yerinde
şişiyor. 10 s sonunda ağızda iç içe 200 parsel var (z 83–102 mm, r 33–70 mm); hacimleri birbirini defalarca sayıyor, bazısı 110 °C
gösteriyor, hiçbiri yükselmiyor. Çizim de her parseli iki düz küre olarak gösteriyor ve küreler kapağın içinden geçiyor. Parsel
tek başına yükselen bir hava kabarcığıdır; birbirini iten, kapağın altından yana akan havayı anlatamaz.

## Hava

Buhar görünen bir sis verecek kadar güçlüyse (karışma çizgisinde 0,4 g/m³ ve üstü) kaynağın çevresine bir ızgara kurulur ve **havanın
kendisi çözülür** (`Mechanics/AirFlow*.cs`, `Sandbox/WorldPhysics.Steam.cs`). Zayıf buharlaşma (oda sıcaklığındaki su, alkol) bugünkü
parsellerle kalır: orada ızgaranın katacağı bir şey yok, her dünyaya maliyet getirirdi.

- **Ne taşınır.** Her hücrede sıvı başına toplam su fazlası W (buhar + sis, kg/m³), birim hacmin ısı fazlası
  e = ρ·c_p·(T − T_oda) − L(T)·sis, momentum ve girdaplar. W ile e karışmada doğrusaldır; T, buhar ve sis hücrenin doygunluğundan
  bulunur. Karışım çizgisi (95 °C doygun hava ile oda: en yoğun sis 10,1 g/m³) kendiliğinden çıkar. Aynı hava iki kez sayılmaz.
- **Akış.** Sıkıştırılamaz; kaldırma g·(ρ_oda − ρ)/ρ_oda. Buharın kendi hacmi kaynak hücrelerine girer, yoğuşanınki ve yükselen suyun
  ittiği hava da ıraksama olarak sayılır. Hacim başına ısı kapasitesi (buhar 35, hava 29 J/mol·K, daha seyrek) %4 içinde sabit, onun
  için karışırken hacim korunur. Her adım önce basıncı çözer: o adımın kaynakları o adımın hızıyla taşınır.
- **Taşıma** sonlu hacimlidir: yüzlerden geçen akı, eksenlere bölünmüş, sınırlayıcılı ikinci derece; ısıl ve girdaplı yayılma örtük.
- **Girdaplar.** Kolon birkaç hücre genişliğindedir: hücrelerin çözebildiği türbülans ağızdan 0,7 m yukarıya kadar hiç başlamıyor, hava
  alımı α 0,02 kalıyordu (ölçülen 0,10–0,12). Onun için k ve ε taşınır. Duvar boyu akışlara uydurulmuş C_ε1 = 1,44 yuvarlak kolonda 0,165
  veriyor; yuvarlak akışların 1,60'ı 0,101.
- **Izgara** eksenlere dik, aralığı değişken: yüzeyin üstünde yarıçapının beşte biri, dışarı ve yukarı büyüyerek (30–65 bin hücre).
  Çizgiler bardağın ağzına ve kapağın ortasına oturur.
- **Katılar.** İki hücre merkezinin arası bir yüzeyi kesiyorsa aralarındaki yüz kapalıdır. Merkezi katının içinde hücre olmasa da
  2,5 mm cam ya da 2 mm kapak sızdırmaz. Sıvının yüzeyinin altı da kapalıdır; bir parçacık yalnız merkezini görebildiği hücreye sayılır
  (yoksa tencerenin duvarının dışındaki sütun da buhar veriyordu).
- **Basınç** çok ızgaralı önkoşulla eşlenik gradyan, önceki adımın basıncından başlar.
- **Parçalar.** Isı, bir plakanın laminer tabakası ile durgun havanın kendi taşınımı; yoğuşma ısı–kütle benzeşiminden, buharın çoğu
  havaysa kendi akışıyla hızlanmış (Stefan). Rüzgâr soğuması formülü durgun havada iki kat ısı veriyor, 85 °C'lik bardağın sisini
  siliyordu. Yoğuşan film bugünkü lekelere girer, oradan akar ve damlar.
- **Izgaradan çıkan** hava parsel olur ve bugünkü kuralla gider; inceldiğinde odaya karışır. Kütle defteri çift duyarlıklı tutulur.
- **Çekirdek.** Hava bir ısı adımından ötekine kendi çekirdeğinde, dünyanın geri kalanının yanında ilerler ve sonraki ısı adımında okunur.
  Ortak işçi takımı dolu bir makinede tek çekirdekten yavaş kaldı.
- `WorldPhysics.Vapour` listesi durur: ızgaranın 4 × 4 × 4 hücrelik blokları ve dışarıdaki parseller. API, kayıt ve ısı kamerası onu
  okur. Hücreler `WorldPhysics.Steam`'de.

## Çizim

- `Analysis/SteamVolume.cs` hücreleri sekize böler (duvarın öte yanına geçmeden), güneşin ve göğün her yere ne kadar ulaştığını tarar.
  Uygulama onu üç boyutlu dokuda, saydamlardan sonra sahnenin derinliğine kadar yürür (`Render/GpuRenderer.Medium.cs`); başsız kamera
  işlemcide aynısını yapar (`Automation/RealLook.cs`).
- Işık: güneş (gölge haritasıyla), buharın kendi gölgesi, gökyüzü, yakın lambalar. Damlalar ışığı ileri saçar (g 0,85, üç mertebe).
- Hücreden ince yapı akışla taşınan gürültüden gelir (iki takım, birbirine devrederek), girdapların hızı kadar kayar ve en yakın
  yüzeyden öteye geçmez; toplam sis değişmez. 20 Hz'lik adımların arası karıştırılır.
- Kayıt: hücre başına üç bayt, her sekiz hücre için dört bayt hareket (şablonda kare başına 120 KB). Bellek sınırı gelince öteki
  kayıtlarla birlikte seyrelir.

## Ölçütler

| Ne | Beklenen | Ölçülen | Test |
| --- | --- | --- | --- |
| Kolonun 0,8 m'deki yarı genişliği ve hızı (α 0,11 ile Morton, Taylor, Turner 1956) | 127 mm; 0,301 m/s | 122 mm; 0,310 m/s | `AirFlowTests` |
| Hava alımı α | 0,10–0,12 | 0,101 | aynı |
| Kaldırma akısı | yükseklikle sabit | diskin verdiğinin %98,7'si | aynı |
| Termal (Scorer 1957): dr/dz; yüksekliğin karesinin zamanla düzgünlüğü | 0,2–0,35; R² 1 | 0,26; 1,000 | aynı |
| Kapağın altı | kapaktan kütle geçmez, açık yandan çıkar | kaynayanın dörtte üçü çıkıp 3 s'de 0,7 m'ye varıyor | `VapourTests` |
| Kütle | 1 µg'ın altında açık | 10⁻⁴ µg'ın altında | aynı |
| Maliyet | benzetimin saniyesi başına 0,1 s'nin altında iş | dünyanın çekirdeğinde 0,03 s; kendi çekirdeğinde 1,0 s (bütün çekirdekleri dolu makinede), hedefin üstünde ama dünyayı bekletmiyor: şablon havayla da parsellerle de ×0,45–0,50 | aynı |
