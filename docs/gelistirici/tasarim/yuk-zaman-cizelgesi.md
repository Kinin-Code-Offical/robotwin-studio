# Yük olayları ve zaman çizelgesi

Bir dünyada fizik denemesi yapmak için bir cisme **belirli bir anda, belirli bir süre** kuvvet, tork, darbe, hız ya da dönme
verilebilmeli; bunlar alt panelde bir zaman çizelgesinde görülüp taşınabilmeli. Bugün yalnız süresiz sabit kuvvet var ve parçanın
ağırlık merkezine etki ediyor.

## Veri: yük olayı

Arayüz, API, dosya ve motor aynı yapıyı kullanır (`Sandbox/TimedLoad.cs`, dünyada `Loads`). Dosyada her değer SI.

| Alan | Anlamı |
| --- | --- |
| `Target` | etki ettiği nesne |
| `Kind` | `force` N · `torque` N·m · `impulse` N·s · `twist` N·m·s · `velocity` m/s · `spin` rad/s · `acceleration` m/s² · bütün dünyaya `wind` m/s, `gravity` m/s² · ekleme `joint_force`, `joint_speed`, `joint_position` |
| `X, Y, Z`, `Local` | vektör, dünyanın ya da parçanın eksenlerinde |
| `At` | etki noktası (parçanın çerçevesinde, m); boş: ağırlık merkezi |
| `Start`, `Duration` | başlangıç ve süre (s) |
| `Rise`, `Fall` | yumuşak giriş ve çıkış (s) |
| `Shape`, `Frequency` | sabit, yarım sinüs, sinüs, kare, üçgen; sıklığı (Hz) |
| `Repeat`, `Every` | kaç kez, kaç saniyede bir |
| `Limit` | hız ve dönme tutulurken en çok kuvvet (N) ya da tork (N·m); boş: ne gerekirse |
| `Whole` | eklemlerle bağlı bütün montaja (aracı fırlatmak gibi) |
| `Off` | kapalı |

Süresi sıfır olan hız ve dönme, o anda **verilir** (fırlatma, dönerek başlama); süresi olan hız ve dönme o aralıkta **tutulur**.
Süresi sıfır olan darbe tek adımda verilir.

## Fizik

* Bir adımda uygulanan değer, biçimin o adımdaki **ortalamasıdır** (kırılma noktalarında bölünmüş integral). 0,2 ms süren bir darbe
  de 2 s süren bir itme de N·s olarak tamı tamına verilir.
* Noktaya etki eden kuvvetin torku parçanın o anki duruşuyla hesaplanır; nokta parçayla gider.
* Tutulan hız yalnız vektörün yönünde tutulur: x yönünde 1 m/s ile itilen kutu yine düşer. Sıfır vektör parçayı durdurur. Tutmayı çözücü
  eklemler ve temaslarla birlikte çözer (`SceneHold`), bir makinenin kolunda da boştaki kutudaki kadar kesindir; yol hatası geri alınır,
  `Limit` varsa kuvvet onda kalır.
* Etkin yük uyuyan parçayı uyandırır. İşi enerji defterinde "zamanlı yük" satırındadır (oda → mekanik).
* Başlayınca ve bitince olay günlüğüne yazılır.

## Ekran

Dünya sayfasının alt panelinde **Zaman çizelgesi** sekmesi.

* **Üst şerit:** solda zaman sayacı, yanında yük türlerinin simgeleri (tıkla: seçili nesneye ekle; sürükle: ize ya da cisme bırak), böl,
  mıknatıs (yapışma), sığdır. Altında zaman cetveli; üstünde koşunun anı ve tıklanan yere giden imleç.
* **Sol başlıklar:** her nesne bir iz; adı, aç/kapat gözü. Aynı anda birden çok yük taşıyan nesnenin izi alt alta şeritlere açılır.
* **Klipler:** türünün düz rengiyle; içinde biçimin eğrisi ve değeri ("12 N"). Anlık yük ince bir işarettir.
* **Fare:** klibi sürükle → zamanı; başka ize bırak → o nesneye; 3B görünümdeki bir cismin üstüne bırak → o cisme. Kenarından çek →
  süresi. Üst köşelerindeki tutamak → yumuşak giriş ve çıkış. Çift tık → değerini yaz. Boş yere sağ tık → yük ekle; klibe sağ
  tık → çoğalt, böl, biçim, kapat, sil. Sahne ağacından bir nesneyi çizelgeye bırakmak ona iz açar.
* **Yakınlaştırma:** Ctrl+tekerlek imleçte, altta iki ucundan çekilen görünüm çubuğu; Shift+tekerlek kaydırır.
* **Yapışma:** imlece, kliplerin uçlarına ve cetvelin çizgilerine; Alt basılıyken yapışmaz.
* **Klavye:** Delete, Ctrl+C/V/D, S (böl), ok tuşları (bir cetvel adımı).
* **Özellikler paneli:** seçili klibin bütün alanları yazılarak girilir; nokta 3B görünümde yüzeye tıklanarak seçilebilir.
* **3B görünüm:** etkin yük bir ok ya da dönme yayıdır, yanında değeri; seçili klip etkin değilken soluk durur.
* Her değişiklik geri alınır. Koşu sürerken eklenen ya da değiştirilen yük hemen geçerlidir.

## API

`load.add`, `load.list`, `load.set`, `load.remove`; `render.frame` `layers` `forces` yükü `source: load` olarak gösterir. `load.add`
`start` verilmezse o andan başlar.

## Ölçütler

1. 1 kg kutuya 2 N·s: 2 m/s, %0,1 içinde.
2. 2 kg kutuya 0,5 s boyunca 10 N ve aynı darbe 0,25 ms'ye sıkıştırılmış: ikisinde de 2,5 m/s.
3. Çubuğun ucuna dik darbe: Δv = J/m, Δω = I⁻¹·(r × J).
4. 12 m/s, 30° ile fırlatma: menzil v²·sin 2θ/g.
5. 2 kg parçada 1,5 m/s² yamuk hız: yerinden 0,1 mm içinde, kuvvet 3 N.
6. Yükün işi defterde; hesaba katılmayan pay %0,1'in altında.
7. Aynı tohum aynı sonucu verir; koşarken eklenen yük kayıttan tekrar koşulunca da.

## Elle çekme

Çalışan dünyada parçaya basıp sürüklemek onu tutar (`Sandbox/WorldPhysics.Pull.cs`). Basılan nokta üç eksende tutulan bir hızdır: hedefe
uzaklığının 0,04 saniyede kapanacağı hız, en çok 15 m/s, en çok birlikte hareket edenlerin ağırlığının 12 katı kuvvet. Fare saniyede
altmış kez atladığından nokta hedefin kendisini değil, 0,03 s gecikmeli izini sürer; yoksa kuvvet her atlamada vurur. İşi defterde
"elle çekme" satırındadır. Bırakınca çekiş 0,01 s aralıklı bir kuvvet kaydına (`Track`) dönüşebilir; kayıt adımlara bölünürken itişi
(N·s) korunur, böylece aynı dünya aynı hareketi yapar. Klibin değeri kaydın en büyük kuvvetidir ve bütününü ölçekler.

Ölçütler: asılı kutuda kuvvetin ortalaması ağırlığıdır (%0,1), tutma sınırını aşmaz, sabit parça tutulmaz, kayıttan verilen çekiş
kutuyu aynı hızla fırlatır (%0,1), iki katı değer iki katı hız verir.

## Olayla başlayan yükler

Bir yük saat yerine bir olayı bekleyebilir (`Sandbox/LoadTrigger.cs`, yükte `When`; arama `Sandbox/WorldPhysics.LoadEvents.cs`). Yükün bütün
zamanları olaydan sayılır; `Start` gecikmedir.

| Olay | Neye bakılır |
| --- | --- |
| temas | son adımın bütün temasları, adım boyunca ortalama kuvvetle; bir adımdan kısa dokunuş da sayılır |
| bölgeye giriş, çıkış | tetik bölgelerinin içindekiler |
| pin gerilimi aşma, altına inme | devrenin gerilimleri; yalnız geçiş anı sayılır |
| kırılma | kırılan parça ya da eklem |

* Yük, olaydan sonraki adımda başlar; pin olayında, pinin eşiği geçtiği adımda (devre cisimlerden önce çözülür).
* Olay her adımda aranır, yük etkinken de; böylece süren bir temas yük bitince yeni sayılmaz. Temas, 10 ms ayrılıktan sonra yeniden temastır.
* İlk bakışta zaten olan (zeminde duran kutu) olmuş sayılır.
* Çalışırken değiştirilen yük, beklediği değişmedikçe olmuş olayını korur. Kopyalanan parçaların yükleri kopyaları bekler.

Ölçütler: 0,5 m'den düşen kutunun yere değişi √(2h/g) ile üç adım içinde; 15 N eşiği, ağırlık ve itmenin toplamı 15 N olunca; 2 m/s ile
zıplatılan kutunun iki dokunuşu arası 2v/g; sinüs kaynağında 2,5 V geçişi, gerilimin kendisinin geçtiği adımda; kırılmanın adımı.

## Fonksiyon izleyen yükler

Yükün büyüklüğü (`Size`) ve vektörünün her bileşeni (`XOf`, `YOf`, `ZOf`) dünyanın ifade diliyle (`Sdk/Expressions`) yazılabilir
(`Sandbox/TimedLoad.Formulas.cs`, `Sandbox/WorldPhysics.LoadFunctions.cs`). Değer = büyüklük · birim(x, y, z); büyüklük yoksa vektörün
kendisidir. Biçim, yumuşak giriş ve çıkış bununla çarpılır.

* Bir adımda fonksiyonun **ortalaması** verilir: Gauss'un beş noktası; sıçrayabilen fonksiyonda (`if`, `square`, `pulse` …) adımın her
  sekizde birinde. Parçanın yeri ve hızı adımın başındakilerdir.
* Bileşenleri fonksiyon olan hız, sıfırdan farklı her bileşende ayrı tutulur; yolu bileşen bileşen geri alınır.
* Değeri olmayan (0'a bölme, eksinin kökü) anda yük hiçbir şey vermez.
* Klip bölününce ikinci yarıda `t`, `(t + bölünen an)` olur, `T` bütünün süresinde kalır.
* Parçanın yerini ya da hızını okuyan fonksiyonun eğrisi önceden bilinemez, klip düz dolar.

## Bütün dünyaya etkiyen yükler

`Wind` ve `Gravity` türlerinin hedefi `world`'dür; değerleri dünyanın kendi rüzgârına (`PhysicsScene.WindAdded`) ve yerçekimine
(`PhysicsScene.Gravity`) **eklenir**, birden çoğu toplanır (`WorldPhysics.TimedLoads.cs`, `StepAround`).

* Yerçekimi değişince uyuyan gövdeler uyanır; gövdelerin yükseklik enerjisindeki değişim enerji defterinde "zamanlı yük" satırındadır.
* IMU özgül kuvveti sahnenin o anki yerçekiminden hesaplar.
* Fonksiyonlarında `x y z vx vy vz` sıfırdır: dünyanın yeri yoktur.
* Çizelgede **Ortam** izi; eksen, etki yeri ve "bağlı her şeye" ayarı yoktur.

## Eklem yükleri

`JointForce`, `JointSpeed` ve `JointPosition` türlerinin hedefi bir menteşe ya da kızaktır; tek değerleri (`X` ya da `XOf`) eklemin
ekseni boyuncadır (`WorldPhysics.JointLoads.cs`, `JointLoadTests`).

* Yük, eklemin iki parçasına eşit ve ters verilir; serbest bir çiftin momentumu değişmez.
* Hız ve konum, eklemin motoru gibi çözücüde tutulur. Konum yolunun hızı ileri beslenir, sapma motorların kendi kazancıyla kapanır.
* Eklemin kendi motorunun ayarları saklanır, yük bitince geri verilir.
* Fonksiyonlarında `x` eklemin yeri, `vx` hızıdır: `-5*x` bir burulma yayıdır.
* Parça kopyalanınca eklemlerinin yükleri de kopyalanır, silinince silinir.
* Ekranda eklemin kendi izi vardır; sağ tık listesinde parçanın menteşe ve kızakları altında. Seçilen klibin eklemi sahnede vurgulanır.

## Dosyadan okunan diziler

Yükün `Series` listesi adlı eğriler taşır (`Sandbox/LoadSeries.cs`); fonksiyonlar onları adıyla çağırır: `Fx(t)`, `2*Fx(t - 0.1)`. Dizi
dünya dosyasında durur, kaynak dosyanın yalnız adı saklanır.

* İki örnek arası doğru; kaydın dışında 0; aynı anda iki örnek bir sıçramadır.
* Adım ortalaması, çağrılan dizilerin örnek anlarında bölünür: adımdan sık kaydın da itmesi aynen verilir (`LoadSeriesTests`).
* Birim başlıktan (`F (kN)`, `F/kN`, `F, kN`, `F in kN`, `F_kN`) ya da başlığın altındaki satırdan okunup SI'ya çevrilir; bilinmeyen birim, geri giden zaman ve sayı olmayan hücre satır
  numarasıyla reddedilir.
* API: `series` [{`name`, `t`, `v`} | {`file`}]. Ekranda *fx* → **Dosyadan…**; kartta dosyanın adı, dizileri, örnek sayısı ve süresi.

Ölçütler: 5·sin(2πt) yarım dalgada 5/π N·s (10⁻⁶); yönü dönen, büyüklüğü artan kuvvet sayısal integralle (10⁻⁵); cos ve sin hızıyla
300 mm yarıçaplı daire 0,2 mm içinde, tutulmayan yönde serbest düşme; −80·x ile 2 kg'nin periyodu 2π√(m/k), %0,2.

## Sonraki aşama

Tablo biçimi (dosyadan zaman serisi), ortam izleri (rüzgâr, yerçekimi), eklem yükleri.
