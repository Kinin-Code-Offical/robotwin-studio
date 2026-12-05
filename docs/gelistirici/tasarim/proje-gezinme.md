# Proje gezinmesi: bulunan mantık hataları ve hedef model

5 Aralık 2026. Kullanıcı: "Devre, PCB, kod birbirine girmiş; PCB'ye ve koda erişemiyorum. Proje artık proje → devre →
PCB → kod → montaj → dünya diye ilerlemek zorunda değil." Bu not kodu izleyerek bulunan hataları ve düzeltmenin
modelini yazar.

## Bulunan mantık hataları

1. **Devre, PCB ve Kod sayfaları açık belgeyi değil "son etkin devre"yi gösteriyor.** `Workspace.DesignDocument`
   (`Shell/Workspace.cs:371`) yalnız bir devre sekmesi etkinleşince değişir (`:385`). Bir dünya açıkken Ctrl+1/2/3,
   dünyayla ilgisiz son devreyi ya da boş "Yeni Devre"yi açar.
2. **Her zaman boş bir "Yeni Devre" tutuluyor.** Son devre kapanınca yerine boşu açılır (`Workspace.cs:433-439`), açılışta
   da vardır. Yalnız bir dünya şablonu açan kullanıcı bu hayalet devreyi sekmede, kod sayfasında ve montajda görür.
3. **Montaj açık belgeye değil `DesignDocument`'a bağlı.** `MontajProject()` (`MainWindow.Montaj.cs:77`) şablon dünyası
   açıkken boş "Yeni Devre"nin montajını kurar.
4. **PCB'ye ve koda gezginden yol yok.** Gezgin Şema/PCB/Kod/Montaj satırlarını yalnız etkin devre dosyasının altında
   gösteriyor (`Shell/ProjectExplorer.cs`, `Views`). Bir dünyanın içindeki kartın dosyası yok, satırı da yok. Başlık
   çubuğundaki düzenleyici düğmeleri kaldırıldı (`Shell/ModeBar.cs:58-60`): geriye yalnız kısayollar kalıyor.
5. **Kod sayfası aynı kartı iki kez listeliyor ve iki ayrı kopyaya yazıyor.** Dünyanın kartı düzenlemeye açılınca onun
   gömülü kopyası "proje" kartı olarak (`Pages/CodePage.xaml.cs:153`, `p:`), dünyadaki aslı da ayrıca (`:192`, `d:`)
   listeleniyor. Birine yazılan kod öbürüne geçmiyor: kod kaybı riski.
6. **Kod sayfası etkin belge bir devreyken de "ilk açık dünyanın" kartlarını listeliyor**
   (`Pages/CodePage.xaml.cs:160`): ilgisiz bir dünya karışıyor.
7. **Montaj açıkken Dünya istenince sessizce yeni bir dünya açılıyor** (`MainWindow.Navigation.cs:45-57`).
8. **Düz bir Arduino'nun kodunu açmak onu sessizce kart tasarımına çeviriyor** (`Pages/WorldPage.Inspector.cs`,
   `OpenBoard` → `ConvertToBoard`); kullanıcı yalnız kodu görmek istemişti.

## Hedef model

- **Sıra yok.** Proje bir klasör; içindeki her belge kendi başına: devre, parça, montaj, dünya, çalışma.
- **Gezgin tek yol.** Her belge bir satır, görünümleri altında:
  - Devre → Şema, PCB, Kod, Montaj
  - Dünya → kartları → her kartın Şema, PCB, Kod'u
  - Parça → Parça düzenleyicisi; Montaj → Montaj
- **Devre düzenleyicileri bağlamdaki devreyi gösterir:** gezginde seçilen devre dosyası ya da bir dünyanın kartı. Başlık
  hangisi olduğunu söyler: `Servo kol › Arduino Uno R3 › Kod`.
- **Hayalet devre yok.** Açık devre yoksa Şema/PCB/Kod "Devre açık değil" der.
- **Montaj yalnız bir devreden açılır.** Dünya etkinken Montaj istenmez.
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
