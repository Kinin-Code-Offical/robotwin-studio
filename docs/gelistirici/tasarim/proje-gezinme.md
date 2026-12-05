# Proje gezinmesi: bulunan mantık hataları ve hedef model

5 Aralık 2026. Kullanıcı: "Devre, PCB, kod birbirine girmiş; PCB'ye ve koda erişemiyorum. Proje artık proje → devre →
PCB → kod → montaj → dünya diye ilerlemek zorunda değil." Bu not kodu izleyerek bulunan hataları ve düzeltmenin
modelini yazar.

## Bulunan mantık hataları

1. **Devre, PCB ve Kod sayfaları açık belgeyi değil "son etkin devre"yi gösteriyor.** `Workspace.DesignDocument`
   (`Shell/Workspace.cs:371`) yalnız bir devre sekmesi etkinleşince değişir (`:385`). Bir dünya açıkken Ctrl+1/2/3,
   dünyayla ilgisiz son devreyi ya da boş "Yeni Devre"yi açar. **Düzeltildi:** dünya elinizdeyken Şema/PCB/Kod o
   dünyanın kartına (seçiliyse o, yoksa ilki) gider; gezginin görünüm satırları önce kendi belgesine geçer.
2. **Her zaman boş bir "Yeni Devre" tutuluyor.** Son devre kapanınca yerine boşu açılır (`Workspace.cs:433-439`), açılışta
   da vardır. Yalnız bir dünya şablonu açan kullanıcı bu hayalet devreyi sekmede, kod sayfasında ve montajda görür.
   **Düzeltildi:** başka belge açıkken dokunulmamış boş devre sekmede durmaz; kod sayfasında ve montajda da yok.
3. **Montaj açık belgeye değil `DesignDocument`'a bağlı.** `MontajProject()` (`MainWindow.Montaj.cs:77`) şablon dünyası
   açıkken boş "Yeni Devre"nin montajını kurar. **Düzeltildi:** montaj elinizdeki devrenin (ya da açık montajın kendi
   devresinin); dünya elinizdeyken montaj istenmez.
4. **PCB'ye ve koda gezginden yol yok.** Gezgin Şema/PCB/Kod/Montaj satırlarını yalnız etkin devre dosyasının altında
   gösteriyor (`Shell/ProjectExplorer.cs`, `Views`). Bir dünyanın içindeki kartın dosyası yok, satırı da yok. Başlık
   çubuğundaki düzenleyici düğmeleri kaldırıldı (`Shell/ModeBar.cs:58-60`): geriye yalnız kısayollar kalıyor.
   **Düzeltildi:** açık dünyanın her kartı gezginde, altında Şema, PCB, Kod; bir kartı açıkken de dünya gezginde
   işaretli kalır. Gezgin listesi yarım saniyede bir baştan kurulmuyordu (sağ tık menüsünü kapatıyordu): artık
   yalnız görünüm satırlarının vurgusu değişiyor.
5. **Kod sayfası aynı kartı iki kez listeliyor.** Dünyanın kartı düzenlemeye açılınca o kart "proje" kartı olarak
   (`Pages/CodePage.xaml.cs:153`, `p:`), dünyadaki hali de ayrıca (`:192`, `d:`) listeleniyor. İkisi bellekte aynı
   yazılımı gösteriyor (gömülü belgenin paketi dünyadakiyle aynı nesne); ama iki ayrı düzenleyici sekmesinde açılırsa
   sonra kaydedilen öbürünü ezer. (İlk sürümde "iki ayrı kopyaya yazıyor" diye yazılmıştı; kod incelenince düzeltildi.)
   **Düzeltildi:** liste elinizdeki belgenin kartlarını, her birini bir kez gösteriyor.
6. **Kod sayfası etkin belge bir devreyken de "ilk açık dünyanın" kartlarını listeliyor**
   (`Pages/CodePage.xaml.cs:160`): ilgisiz bir dünya karışıyor. **Düzeltildi.**
7. **Montaj açıkken Dünya istenince sessizce yeni bir dünya açılıyor** (`MainWindow.Navigation.cs:45-57`).
   **Düzeltildi:** açık dünya yoksa "Açık dünya yok" der.
8. **Düz bir Arduino'nun kodunu açmak onu sessizce kart tasarımına çeviriyor** (`Pages/WorldPage.Inspector.cs`,
   `OpenBoard` → `ConvertToBoard`); kullanıcı yalnız kodu görmek istemişti. **Düzeltildi:** düz kartın kodu kendi
   içinde açılır; devresi ya da PCB'si istenince tasarıma çevrilir.

## Hedef model

- **Sıra yok.** Proje bir klasör; içindeki her belge kendi başına: devre, parça, montaj, dünya, çalışma.
- **Gezgin tek yol.** Her belge bir satır, görünümleri altında:
  - Devre → Şema, PCB, Kod
  - Dünya → kartları → her kartın Şema, PCB, Kod'u
  - Parça → Parça düzenleyicisi; Montaj → Montaj (projenin kendi belgesi, aşağıda)
- **Devre düzenleyicileri bağlamdaki devreyi gösterir:** gezginde seçilen devre dosyası ya da bir dünyanın kartı. Başlık
  hangisi olduğunu söyler: `Servo kol › Arduino Uno R3 › Kod`.
- **Hayalet devre yok.** Açık devre yoksa Şema/PCB/Kod "Devre açık değil" der.
- **Montaj projenin belgesi:** devreleri ve parçaları birleştirir, bir devrenin altında durmaz (aşağıda). Dünya
  etkinken Montaj istenmez.
- **Kod sayfası yalnız bağlamdaki devrenin kartlarını gösterir;** her kartın tek kodu vardır.
- **Kısayollar bağlama göre çalışır.** Ctrl+1/2/3 bağlamdaki devrenin görünümünü açar. Dünya etkinken seçili kartın (tek
  kart varsa onun) görünümünü açar.
- **Düz kartın kodu çevirmeden açılır.** Kod yazılınca kart kendi yazılımını tutar; devresi istenince tasarıma çevrilir.

## Sıra

1. Kod kopyalanması ve yanlış dünya (5, 6): veri kaybı riski, önce.
2. Gezginde dünyanın kartları ve görünümleri (4), başlıkta bağlam.
3. Bağlamdaki devre (1), kısayollar, hayalet devrenin kaldırılması (2), montajın devreye bağlanması (3, 7).
4. Düz kartın kodu (8).

Her adımdan sonra uygulama elle denenir: şablon dünyası aç → kartın şeması, PCB'si, kodu; yeni devre → şema, PCB, kod,
montaj; iki devre ve bir dünya birlikte açıkken her birinin görünümleri.

## Montaj projenin kendi belgesi (5 Aralık akşam, onay bekliyor)

Kullanıcı: "Assembly neden Circuit'in altında? Montaj parçaları ve birden fazla devreyi birleştiren kısım değil mi?"
Servo kolu sıfırdan kurarken görüldü (`docs/gelistirici/test/sifirdan-projeler.md`).

**Bugün:**
- Montaj bir devre dosyasının içinde saklanan bir dünya (`ProjectPackage.Montaj`, `montaj/montaj.rwworld`). Gezginde o
  devrenin altında "Assembly" satırı; yalnız o devreden açılıyor.
- Kurulum penceresi o devreyi (ve dosyadan seçilen başka bir devreyi) ve yalnız Parça sayfasında o an açık olan modeli
  sunuyor. Projedeki parça belgeleri (Taban, Kol 1, Kol 2) seçilemiyor. Paletten ya da gezginden sürükleyerek de
  eklenemiyor. Sıfırdan kurulan servo kolda üç parça montaja hiç giremedi.

**Hedef:**
1. Montaj projenin bir belgesi, kendi dosyasıyla (`<ad>.rwasm`; içi bugünkü montaj dünyası ve kaynaklarının listesi).
   Gezginde Devreler, Parçalar, Dünyalar gibi bir "Montajlar" grubu; "+" menüsünde Montaj. Bir projede birden çok
   montaj olabilir (iki robot gibi).
2. Devrenin altındaki "Assembly" satırı kalkar. Devrenin ve parçanın sağ tık menüsünde "Montaja ekle" (var olan bir
   montaja ya da yenisine).
3. Kurulum penceresi projenin bütün devrelerini (her biri PCB'li ya da PCB'siz) ve bütün parça belgelerini işaret
   kutularıyla listeler. Başka bir klasörden dosya da eklenebilir.
4. Gezginden montaj görünümüne sürüklenen devre ya da parça montaja girer.
5. Canlı bağ bugünkü gibi sürer: kaydedilen devre ya da parça, açık montajlarda yerinde güncellenir
   (`FollowSavedModel`, "Projeden güncelle"). Eklemler, cıvatalar ve kablolar korunur.
6. Eski projeler: devre dosyasının içindeki montaj açılınca projeye ayrı bir belge olarak yazılır ve durum çubuğu
   bunu söyler. Devre dosyasındaki kopya bir sürüm boyunca okunur, sonra bırakılır.
7. Montaj bugünkü gibi dünyaya robot olarak eklenir.

**Sıra:** biçim ve okuma (eski projeden çıkarma dahil) → gezgin grubu ve "+" → kurulum penceresinin listesi →
"Montaja ekle" ve sürükle-bırak → testler (montaj e2e, eski proje dönüşümü).

