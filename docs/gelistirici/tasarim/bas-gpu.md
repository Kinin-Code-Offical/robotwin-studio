# Başsız resim ekran kartında

26 Aralık 2026. Ana oturum. Yol haritası maddesi: **bas-gpu** (0.16). Tasarım; kod henüz yok.

## Bugün

- Gerçekçi resim (`style: real`, `Automation/RealLook.cs`) her noktayı işlemcide izler: görünen yüzey, güneşe bir ışın, her lambaya bir
  ışın, gökyüzüne birkaç ışın, parlak yüzeyde yansıma, camda kırılma. Süreyi ışınların bulduğu yüzey belirler; aydınlatma hesabı azdır.
- Bir ışın parça modellerinde 0,4–0,9 µs sürüyor (dört kutulu ağaç, [genis-agac]).
- Kartta bugün bir ışın çekirdeği var (`Mechanics/SceneRaysGpu.cs`): cisimlerin **çarpışma** şekillerini tanır, LiDAR ve derinlik kamerası
  kullanır. Parça modellerini (`LookMesh`, `VisualSurface`), zeminin karolarını ve buharı bilmez.

## Karar

**Işını kart bulur, yüzeyi işlemci aydınlatır.** Kart yalnız "bu ışın neye, nerede çarptı" sorusunu cevaplar; renk, doku, ışık, cam ve buhar
hesabı bugünkü C# kodunda kalır.

- Tek aydınlatma kodu olur: kartlı ve kartsız resim aynı kuraldan çıkar, biri değişince öteki geride kalmaz.
- Bütün resmi kartta izlemek malzeme tablosunu, dokuları, lambaları ve buharı HLSL'de ikinci kez yazmak demekti. Kazancı daha büyük olurdu,
  ama iki kopyanın ayrılması eğitim verisini sessizce bozardı.

## Nasıl

1. **Dalga dalga izleme.** Bugün her nokta kendi ışınlarını iç içe çağırır. Yerine nokta kaydı gelir: bir dalgada her noktanın bütün
   ışınları sıraya yazılır, sıra topluca cevaplanır, cevaplar işlenir ve bir sonraki dalganın ışınları çıkar. Dalgalar: görünen yüzey →
   güneş, lamba ve gökyüzü ışınları → bunların bulduğu yüzeylerin kendi güneş ışını → yansıma ve kırılma. Derinlik sınırı bugünküdür.
   - Zar (`Dice`) noktanın ve ışının sırasından gelir, geliş sırasından değil: resim çekirdek sayısından ve dalga boyundan bağımsız kalır.
   - İşlemci yolu da aynı dalgaları kullanır; yalnız sırayı cevaplayan değişir.
2. **Kartın çekirdeği.** Girdi: ışın (başlangıç, yön, uzaklık, atlanacak cisim) ve dünyanın iki tablosu: cisimlerin çarpışma şekilleri
   (bugünkü çekirdek) ve model ağları (dört kutulu ağaç, bir kez yüklenir, kullanıldıkça kalır; duruşları her resimde gider). Çıktı:
   uzaklık, yüzey, üçgen ve üçgendeki yer. Noktanın yeri ve yüz normali işlemcide, çift duyarlıkla üçgenden yeniden hesaplanır; gölge
   ışınları böylece kendi yüzeyine takılmaz.
3. **Gölge ışınları** ilk çarpmada durur; cam ışığı geçirdiği için yalnız opak yüzeyde. Camın arkası işlemcide sürer.
4. **Ne zaman kart.** Bir dalgada 20 000 ışından azı işlemcide kalır (yükleme ve okuma daha uzun sürer). Kart yoksa, Linux'ta ve
   Ayarlar "İşlemci" diyorsa her şey bugünkü yolda.

## Ne zaman bitti sayılır

- Hazır dünyaların hepsinde kartlı ve kartsız resim arasında kanal başına ortalama fark 0,5 / 255'in, 8 / 255'ten çok ayrılan nokta payı
  binde 2'nin altında (tek duyarlık kenarlarda öteki yüzeyi seçebilir).
- Aynı kart, aynı tohum, aynı kamera: aynı resim, bit bit.
- Dalgalı işlemci yolu bugünkü resmi 1 / 255 içinde verir ve ondan yavaş değildir.
- Robot hücresi 1280×720: kartla 0,3 s'nin altında (bugün işlemcide 1,1 s). Tutmazsa darboğaz yazılır, madde açık kalır.
- Resmin künyesinde aygıtın adı (`provenance`); API'de `device: "cpu" | "gpu" | "auto"` (render.frame, render.video).

## Sıra

1. Dalgalı izleme, yalnız işlemcide (kart olmadan da ölçülebilir; kazanç yoksa burada durulur).
2. Model ağları kartta, birincil ve gölge ışınları.
3. Gökyüzü ışınları ve yansıma.
4. API, Ayarlar ve ölçüm sayfası.
