# Dünyada toprak ve kum

6 Aralık 2026. Yol haritası maddesi: **e-toprak** (0.14, Ana oturum). 0.14'ün onayıyla, koddan önceki tasarım.

## Bugün

- **Gevşek katmanlar.** Arazinin gevşek katmanları (kum, çakıl, çamur, çim) Bekker–Wong ile hesaplanıyor
  (`Mechanics/Landscape/TerrainLayers.cs`, `PhysicsScene.Terrain.cs`). Tekerlek yükü, çapı, genişliği ve kaymasıyla batıyor.
  Sıkıştırma direnci √(z/D). Çekiş Mohr–Coulomb ile sınırlı ve kaymayla Janosi–Hanamoto'ya göre gelişiyor.
- **Katman sabit.** Nem ve sıkışma yok. Tekerlek iz bırakmıyor, kum kazılmıyor ve dökülmüyor.
- **Nem probu** yalnız dişlerinin durduğu sıvıyı okuyor; toprağı okumuyor.

## Hedef

### Toprağın durumu

Arazinin her hücresi iki değer taşır:

- **nem:** hacimce su payı θ, 0 ile gözenekliliği arasında;
- **iz:** tekerleğin yüzeyi kalıcı olarak bastırdığı derinlik.

Başlangıç değeri katmandan gelir: kuru kum ve çakıl θ = 0 (Bekker takımları kuru ölçülmüş), nemli kum 0,15, kil 0,15, çamur doygun (0,45). Belge değişmez: durum çalışmanın kendi katmanında tutulur,
çalışma durunca arazi düzenleyicideki hâline döner.

### Nem toprağı değiştirir

- **Kum.** Taneler arasındaki su kılcal bir çekim yapar: nemli kum kohezyon kazanır, doygun kum yeniden kaybeder.
  Görünür kohezyon c(θ) = c_kılcal · 4·S·(1 − S); S = θ/θ_doygun doygunluk derecesidir. Kılcal çekim yarı doygunlukta en
  büyüktür. Yığılma açısı da nemle artar: kuru kum 34°, nemli kum 40° (Engineering ToolBox, *Angle of repose*).
- **Killi toprak ve çamur.** Nem arttıkça kohezyon ve iç sürtünme açısı düşer, batma artar. Katmanın kuru ve ıslak iki
  Bekker takımı arasında θ ile doğrusal geçiş yapılır.
- **Suyun girişi.** Arazinin üstüne dökülen sıvının parçacıkları gevşek toprağa değince toprağa geçer. Hücrenin θ'sı,
  hacmi hücrenin üst 5 cm'sine bölünerek artar, gözeneklilikte durur. Buharlaşma ısı ağının adımında, yüzeyin
  sıcaklığından olur.

### İz ve sıkışma

- Tekerleğin batması kalıcıdır. Yüzey o kadar alçalır, toprak o derinliğe kadar sıkışmış kalır.
- Aynı yükle ikinci geçiş batmaz; daha ağır bir yük yalnız aradaki farkı batar. Bekker'in yükleme eğrisi geçmişin en
  büyük basıncından başlar.
- Plaka gibi düz bir tabanın batması da iz bırakır.

### Kazma ve dökme

Uygulamada kap algılanmaz: kazılan toprak küçük kum topakları (8 mm yarıçaplı, toprağın yığın yoğunluğunda, rastgele sıkı istifle %60 dolu) olarak çıkar. Topaklar her gövdeyle çarpıştığından kova onları kendiliğinden taşır, eğilen kova döker. Gövdenin zemine batması Terzaghi–Vesić taşıma gücünü aşınca başlar: q = c·N_c + γ·D·N_q + ½·γ·B·N_γ.

- **Kazma.** Gevşek toprağa yüzeyin altına giren, tekerlek olmayan bir gövde, kapladığı toprağı yerinden çıkarır.
  - Açık üstlü bir kap (kova, kepçe) bu toprağı taşır: kütlesi ve kütle merkezi kabın gövdesine eklenir.
  - Kap olmayan bir gövde (bıçak, pulluk) toprağı önüne yığar.
- **Dökme.** Kap, ağzı yığılma açısını aşacak kadar eğilince içindeki toprak dökülür. Akış debisi Beverloo bağıntısına
  göredir: Q = C·ρ·√g·(D − k·d)^2,5 (C = 0,58, k = 1,5). D ağzın genişliği, d tane çapıdır.
- **Gevşeme.** Dökülen toprak araziye düşer. Yığılma açısından dik eğimler, yokuş aşağı toprak aktararak gevşer (çığ
  gevşetmesi). Yığın kendi açısında durur.

### Nem probu

- Dişleri gevşek toprağa gömülü prob toprağın iletkenliğini okur. Archie bağıntısıyla σ = σ_su·θ², m = n = 2
  (G. E. Archie, 1942). σ_su gözenek suyunun iletkenliğidir; musluk suyu için 0,05 S/m.
- Bugünkü hücre sabiti ve bölücü direnç aynen kalır.

### API

- `terrain.soil {x, y}`: katman, nem, iz derinliği ve Bekker katsayıları.
- `terrain.wet {x, y, radius, moisture}`: bir bölgeyi ıslatır.

Başsız koşucu ve uygulama aynı çekirdek katmanını kullanır.

### Uygulama

- Çizim, araziyi çalışmanın katmanıyla birlikte çizer: izler, kazılan çukur, dökülen yığın.
- Nemli toprak koyu görünür; renk θ ile koyulaşır.
- Başlangıç nemi katmanlarla boyanır: yeni **Nemli kum** ve **Kil toprak** katmanları.

## Kabul

- Kuru kumda yuvarlanan tekerleğin batması Bekker'in kapalı biçimine %10 içinde.
- Çekiş–kayma eğrisi Janosi–Hanamoto'ya %10 içinde; ölçüm çalışan dünyada yapılır.
- Dökülen kum yığınının eğimi yığılma açısına 2° içinde.
- Aynı yükle ikinci geçişte batma, ilk geçişinkinin %20'sinden az.
- Nemli kumda batma kuru kumdakinden az; çamurda nem arttıkça daha çok.
- Nem probunun okuması θ ile artar.
- Gevşek katmanı olmayan dünyaların altın izleri değişmez.

## Durum (6 Aralık 2026)

- Toprağın durumu, nem, iz, kazma, topaklar, gevşeme, suyun toprağa geçmesi, nem probu, API ve nemin görünüşü tamam.
- Testler (`SoilTests`):
  - Durağan tekerleğin batması Bekker'e %8,4 içinde.
  - Yuvarlanan tekerlek 0,05–2 m/s'de, 5–20 mm ızgarada Bekker'in dediği izi bırakır (14,80 mm); aynı yükle ikinci geçiş
    daha derine batmaz. 26 Aralık'a kadar 1 m/s'de iz Bekker'in yarısıydı, ikinci geçiş %42 daha derindi: toprağın
    ezilirken geri itişi, zeminin itişi geriye yatırılarak veriliyordu; yatık yüzey yerinde duran bir rampa gibi tekerleği
    kendi hızıyla yukarı atıyor, tekerlek 300 N'luk darbelerle sekiyordu. Artık direnç tekerleğin miline ayrı bir itiştir.
  - Kumda serbest bırakılan tekerlek, enerjisi izi basmaya yettiği kadar gider: ½(m + I/r²)v² = R_c·x, %1 içinde (0,5–1,5 m/s).
    Katmanın kendi yuvarlanma katsayısı aynı kum için ikinci kez sayılıyordu ve tekerlek dörtte bir erken duruyordu.
  - 5 mm'lik şeridin taşıma gücü elle hesaba %0,5 içinde.
  - Kenarına 40 N basılan bıçak kuma gömülür; kazılan hacim topaklarda ve zeminde, kayıp yok.
  - 200 cm³'lük yığın 34,0°'de durur.
  - Kum 10 s'de 5 mm su alır, kil almaz.
  - Tutulan kaymada (0,2 m/s) zeminin temasa verdiği tutunma Janosi–Hanamoto'ya %3 içinde (%10, %30 ve %60 kaymada).
- Kalan:
  - Tekerleğe binen çekişin bütünü (H − R_c). 7 Aralık: sıkıştırma direnci iki kez sayılıyordu: izin önündeki sıkışmamış kum
    tekerleğin tırmandığı bir rampa (R_c'nin kendisi) ve ayrıca √(z/D)·W'lik bir yuvarlanma torku (Bekker'in R_c'sinin 2,3 katı).
    Artık iz basılırken yalnız rampa sayılıyor; iz basılmayan zeminde tork Bekker'in R_c = b·(k_c/b + k_φ)·z^(n+1)/(n+1)'i.
    Sekiz dürtmeli başlangıcın ortancası: %10 kaymada 0,29 N (Bekker–Wong 0,28 N; önce −0,27 N), %60'ta 3,34 N (2,88 N, +%16)
    (`ADrivenWheelPullsAsBekkerAndWongSay`). 26 Aralık: çekiş %10–60 kaymada Bekker–Wong'a yükün %1'i içinde; duran tekerlek
    her ızgarada 14,81 mm batıyor (Bekker 14,80 mm).
  - Uygulamada bir gösterim şablonu.

## Sınırlar

- Ayrık eleman yok: toprak bir yükseklik alanıdır; yalnız kazılan toprak topaklar olarak hareket eder (her biri birçok tane).
- Buharlaşma yok: kuruma saatler sürer, simülasyonun süresinde fark edilmez.
- Kılcal kohezyonun büyüklüğü (c_kılcal) ölçülmüş tek bir kumun değeri değil, tipik bir değerdir.
