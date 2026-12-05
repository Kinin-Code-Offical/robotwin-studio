# Hazır projeleri sıfırdan kurma: bulgular

5 Aralık 2026'da başladı. Kullanıcının isteği şu: her hazır proje, şablon kullanılmadan, boş projeden başlanarak
uygulamada yalnız fare ve klavyeyle kurulacak. Her adımda olan biten not edilecek, kurulamayan yer düzeltilecek.
İçe ve dışa aktarma da bu yolda denenecek.

Kurulum: geliştirme derlemesi, `ROBOTWIN_PROFILE` ile ayrı bir test profili (kullanıcının ayarlarına dokunmaz),
İngilizce arayüz, 2048 × 1280 ekran.

## 1. Arduino ile iki eksenli servo kol

### Şablondan açılınca görülenler (ilk tur)
- Yeni proje penceresinde ad Türkçe geliyordu ("Arduino ile iki eksenli servo kol"). **Düzeltildi.**
- Yeni proje penceresinde seçilen örneğin ayrıntısı yok; liste yaklaşık 80 öğe ve aranamıyor. *Açık.*
- Gezginde "Şema" çevrilmemişti. **Düzeltildi.**
- Düz Arduino'nun PCB'si açılınca kart tasarımına çevriliyor: dünyada altına 135 × 80 mm yeşil bir taşıyıcı kart
  ekleniyor. Yalnız bakmak dünyayı değiştiriyor. *Açık.*
- Bu çevrimden sonra sahne ağacındaki kablo adları ham kimliklere döndü ("O1:5V → O3:V+"). **Düzeltildi.**
- Seçili olmayan bir sahne ağacı satırına ilk sağ tıkta menü açılmıyordu. **Düzeltildi.**
- Dünyanın "Şema"sı yalnız kartın kendi devresini gösteriyor: servolar ve dünyadaki kablolar yok. *Açık: proje
  modeli.*
- Projede Montaj, Parçalar (3B modelleme), bunların ağaçları ve ayrıntıları görünmüyor. *Açık: proje modeli.*

### Sıfırdan (boş proje)
1. New project → Empty project → Create: proje açılıyor; gezginde Circuit and board, Part, World, Import var.
2. Circuit and board: devre açılıyor; gezginde Circuit altında Schematic, PCB, Code, Assembly var.
   - Parça kütüphanesinde yeni sigortaların adları İngilizce arayüzde Türkçe ("Mini bıçak sigorta 5 A"). *Açık.*
   - Parçanın özelliklerinde "Board: Ana kart" İngilizce arayüzde Türkçe. *Açık.*
3. Arduino Uno ve iki SG90 yerleştirildi.
4. Kablolar (D9 → M1.SIG, D10 → M2.SIG, 5V → V+, GND → GND) pinden pine tıklanarak çekildi.
   - **Kısa devre.** Otomatik L kırılması dikey bacağı servo pinlerinin sütununa koyuyordu: bacak öbür pinlerin
     uçlarının üzerinden geçti. Ağ kurucu bir kablonun üzerindeki her noktayı ona bağladığı için 5 V, GND, D9 ve D10
     tek hat oldu. Soldaki 5 V/GND'den çıkan kablolar da Arduino gövdesinin içinden geçiyordu. **Düzeltildi:** son
     ayak, başka hatların pinlerine, kablolarına ve parça gövdelerine değmeyen bir ızgara yolu buluyor
     (`Editor/SchematicCanvas.WireRoute.cs`).
5. Kaydedildi (Ctrl+S), uygulama kapatılıp yeniden açıldı.
   - **Ayarlar her açılışta sıfırlanıyordu.** Durum çubuğu: "The settings did not read (… could not be converted to
     System.Double. Path: $.WindowLeft …)". Pencere hiç yerleşmemişken konum NaN olarak yazılıyor; okuyan seçenekler
     dosyada `Current = Load()`'dan sonra tanımlı olduğu için yükleme sırasında henüz kurulmamıştı ve NaN okunamadı.
     Sonuç: dil, tema her açılışta varsayılan, hoş geldin penceresi her seferinde yeniden. Ayarları dışa aktarmak da
     NaN'da çöküyordu. **Düzeltildi** (`Shell/AppSettings.cs`, `Pages/SettingsPage.More.cs`).
   - Son çalışmalar kartında her yeni projenin adı "Circuit"ti (projenin devre dosyası); kullanıcının yazdığı
     "Servo kol" ise alt satırda "Servo arm" diye çevrilmişti. Gezgin başlığı da "Servo arm" gösteriyordu.
     **Düzeltildi:** proje klasöründeki dosyanın kartı projenin adıyla, adlar çevrilmeden.
   - Ayarlar'daki "Proje klasörü" kullanılmayan eski bir alanı değiştiriyordu; Yeni proje başka bir alanı okuyor.
     **Düzeltildi:** ikisi aynı kök (`ProjectActions.Root`).
6. Kod: Code → sketch.ino klavyeyle satır satır yazıldı (şablonun kütüphanesiz tarama kodunun aynısı).
   - Enter'dan sonra girinti geliyor; `}` yazınca satır geri çekilmiyordu. Geri çekme yalnız ABD klavyesindeki
     Shift+] tuşuna bağlıydı, Türkçe klavyede `}` AltGr+0. **Düzeltildi:** yazılan karaktere bağlı.
   - F7: derlendi, 2530 bayt flash (%7), 218 bayt RAM, hata yok, 1,7 s.
7. Parça: gezgin + → Part. Parça editörü açılıyor, gezginde Parts › Part.
   - Sekme şeridinde parça için sekme yok; "Circuit •" (sonra boş "New Circuit") sekmesi seçili duruyor. *Açık.*
   - Şekil ekle → "box" araması → Enter: 20 mm küp.
   - **Sayı alanına tıklayıp yazmak değeri bozuyordu:** imleç metnin ortasına düşüyor, "20 mm" + 140 → "20 mm140"
     (sessizce reddedildi), "20" + 18 → "2018 mm". **Düzeltildi:** her sayı kutusu ilk tıkta tüm değeri seçiyor
     (`Theme/NumberCheck.cs`: model, şema, PCB, dünya alanlarının hepsi).
   - Yükseklik değişince kutu zemine oturmuyor (merkez Z=10 kaldı: 18 mm'de 1 mm havada, 2018 mm'de zeminin altında).
     *Açık.*
   - Kutunun adı "Taban" yapıldı: parça listesinde ve durum çubuğunda "Base" diye çevrildi. **Düzeltildi.**
   - Malzeme listesinde NAYLON, AKRİLİK, KONTRPLAK, ALÜMİNYUM, ÇELİK, KARBON, KAUÇUK İngilizce arayüzde Türkçe.
     **Düzeltildi.** Şablon tabanı "AHŞAP" kullanıyor ama parça malzemelerinde yok; en yakını kontrplak.
   - Malzeme seçmek rengi değiştirmiyordu (kontrplak gri kalıyordu); renk kutusu değişse de görünüm yeniden
     çizilmiyordu. **Düzeltildi:** elle boyanmamış parça malzemenin rengini alıyor ve görünüm yenileniyor.
   - Kütle 151,2 g (140 × 100 × 18 mm kontrplak); şablonun notu ≈150 g. Uyuşuyor.
   - **Ctrl+S parçayı değil devreyi kaydediyordu** (odak sağ paneldeyken, ya da Dosya › Kaydet ile): durum
     "Saved: Circuit.rwproj", parça dosyası boş kalmıştı. **Düzeltildi.**
   - Parça listesindeki satıra tıklamak parçayı seçmedi; görünümde tıklamak seçti. *İncelenecek.*
   - Gezginde Rename ile "Taban" yapıldı; parça sayfası eski yolu tuttu, sonraki Ctrl+S "Part.rwmodel"i yeniden
     yazdı: projede aynı parça iki kez. Silinen açık parça da kaydedince geri geliyordu. **Düzeltildi.**
   - Son çalışmalar kartında "1 bodies". **Düzeltildi** (tekil biçimler).
8. Montaj (ikinci tur, proje düzeyinde montaj):
   - Montaj kurulum penceresi projedeki parça belgelerini sunmuyordu; gezginden sürüklemek de çalışmıyordu. Taban, Kol 1,
     Kol 2 montaja giremedi. **Düzeltildi:** + → Montaj boş bir montaj açar; devre ve parçalar gezginden sürüklenip
     bırakılır (bırakılan yere gelir) ya da sağ tık Montaja ekle / montajın + Ekle'siyle eklenir.
   - Üç parça montaja tek parça gibi girdi ("Updated: Kol 2"): kimlik dosya yolundan türetiliyordu ve "Part" adıyla
     oluşturulup yeniden adlandırılan üç belge aynı kimliği taşıyordu. **Düzeltildi.**
   - Parça sayfasının malzeme listesi dünyanınkinden kısaydı (AHŞAP yok). **Düzeltildi:** aynı tablo.
   - Sahne ağacının bilgi kartı Taban'ı 100 × 100 × 100 mm gösteriyordu. **Düzeltildi.**
   - Bağlantı satırında "Kol 1" "Arm 1" oldu; servo başlığı menüsü Türkçe ve açıklamalıydı. **Düzeltildi.**
   - Denetçiye tıklanamıyordu: sebep RobotWin değil, ekranın sağ üstündeki Claude penceresi tıklamaları alıyordu.
   - M1 tabana sabitlendi, Kol 1 M1'in başlığına takıldı. Montaj ile dünyanın aynı sayfayı paylaştığı görüldü;
     kullanıcıyla montaj ortamı tasarlandı (`docs/gelistirici/tasarim/montaj-ortami.md`). Kalan adımlar o ortamda.
9. Montaj ortamında kurulum (üçüncü tur, ayrı montaj ortamı):
   - Montaj açılınca Çalıştır, adım, kayıt ve hız yerine "Dünyada dene"; palette Ortam, Betik, Arazi yok; şeritte
     Sabitle; bağlama grubunun başında Bağ kur.
   - Uygulama açılırken montaj gezginden önce kurulduğu için parça adları yine "Arm 1, Base" diye çevrildi.
     **Düzeltildi:** kullanıcının parça dosyasından gelen gövdeler hiç çevrilmez.
   - 3 mm'lik ince kol görünümde seçilemiyordu: tıklama arkadaki tabana gitti. **Düzeltildi:** bağla aracı açıkken
     hedef sahne ağacından da seçilir.
   - Ağaçta bir satırı başka satırın üstüne sürüklemek (takmak) çalışmadı. *İncelenecek.*
   - Kinematik paneli açıklama cümlesi gösteriyor, "Zincir:" Türkçe kalmış. *Açık.*
   - Kurulan zincir: Taban › M1 › Kol 1 (başlıkta) › M2 › Kol 2 (başlıkta), 4 bağlantı, 6 kablo; kaydedildi.
   - Dünyada dene: projede yeni bir dünya açıldı, montaj dosyasına bağlı olarak kondu; Çalıştır'la kollar
     tarandı.
10. Kıyas (`docs/gelistirici/test/kiyas/servo-kol/`): şablon dünyası API'den (`world.load {example: servo-arm}`),
    sıfırdan kurulanın dünyası projeden; ikisi aynı başsız deneyle (8 s, 10 ms örnek, kod çalışıyor).

    | Ölçüm | Şablon | Sıfırdan |
    |---|---|---|
    | Kol 1 dönüş aralığı | 176,4° | 176,7° |
    | Kol 1 dönüş periyodu | 3,435 s | 3,435 s |
    | Kol 2 dönüş aralığı | 265,0° | 265,4° |
    | Kol 2 dönüş periyodu | 3,434 s | 3,434 s |
    | Kol 2 ortalama yükseklik | 83,4 mm | 86,6 mm |

    Hareket şablonla aynı (fark %1'in altında). Yükseklik farkı M2'nin kolun üstüne elle 3 mm yüksek konmasından:
    konumlar elle yazıldı; bağ aracı (yüz yüze) gelince bu fark kalmayacak.

## 2. Pil, motor ve tekerlek (montaj ortamında, test oturumu)

Şablon (`motor-wheel`): 4×AA pil, masaya vidalı sehpa (sabit), TT redüktörlü motor sehpaya sabit, tekerlek miline
takılı, pilin iki ucu motorun A ve B'sine kablolu. Kurulum: 5 Aralık, ayrı test profili, İngilizce arayüz.

1. New project → Empty project → Create: proje açıldı; gezginde Circuit and board, Part, Assembly, World, Import.
2. Circuit and board: devre açıldı. 4×AA Battery 6 V ve TT Gear Motor 1:48 yerleştirildi.
   - Parça aramasında "TT" yazınca TT motoru listede yok, PTC sigorta ve diyotlar önde; "TT motor" bulur. *Açık.*
3. Kablolar pinden pine çekildi (+ → motorun sol ucu, − → sağ ucu); yollar düzgün. Kaydedildi.
4. + → Part iki kez: kutu ("Sehpa") ve Ø65 × 26 mm silindir ("Tekerlek"); gezginden Rename ile adlandırıldı.
   - Parça düzenleyicisi açık ve etkinken sekme çubuğunda parçanın sekmesi yok, yalnız "Circuit" var.
     **Düzeltildi** (03041b7d; doğrulandı: "Kol" ve "Top" kendi sekmelerinde, aralarında geçiş).
5. + → Assembly: boş montaj açıldı; şeritte Çalıştır yok, "Dünyada dene" var.
   - Devre, Sehpa ve Tekerlek gezginden sürüklenerek montaja kondu (sürükleme yavaş yapılınca alıyor).
   - Montajda gövdeler parça dosyasının adıyla değil içindeki nesnenin adıyla görünüyor: "Box", "Cylinder"
     ("Sehpa", "Tekerlek" beklenirdi). **Düzeltildi** (f768cdca; doğrulandı: sarkaçta "Kol", "Top", "Yatak").
   - İngilizce arayüzde kablo adları yarı Türkçe: "BT1 Batarya + → M1 DC Motor A"; ağaç "BT1 Battery" derken
     denetçinin başlığı "BT1 Batarya". **Düzeltildi** (f768cdca: kütüphane parçalarının adları arayüz dilinden;
     önceden eklenenler eski adını koruyor, yeni eklenende henüz denenmedi).
6. Bağlar (B, hedef sahne ağacından):
   - Tekerlek → M1 DC Motor: menü temiz ("Motor shaft: seat its end on it", "fix where it is", "fix to its body",
     Hinge, Slider …). İlk denemede seçilen satır uygulanmadı, ikincide "Cylinder ⇒ M1 DC Motor attached" geldi.
     **Düzeltildi** (03041b7d; doğrulandı, 3. turdaki 5. adıma bakın).
   - **Tekerlek mile oturmadı.** "seat its end on it" sonrası silindir ekseni dik, motorun yanında yere yatık
     kaldı (konum z −2 mm, zemine giriyor); motorun mili yatay. Şablonda tekerlek mile dik takılı. *Açık: montaj
     bağ aracı.*
   - M1 DC Motor → Box: "Box · fix to its body" ile sabitlendi.
   - Denetçideki "Fixed (anchored to the ground/table)" anahtarı üç tıkta da açılmadı; şeritteki Pin düğmesi
     sehpayı sabitledi ("Fixed: Box") ve anahtar ancak o zaman açık göründü. **Kapandı:** Claude penceresinin
     görünmez kaplaması tıklamayı alıyordu; pencere sola taşınınca anahtar çalıştı.
7. Dünyada dene: projede "World" açıldı, montaj dosyasına bağlı kondu ("matches its project"); kaydedildi.
   - Gezginde devre montajda kullanıldığı hâlde "not used" yazıyor. **Düzeltildi** (f768cdca; doğrulandı:
     "in 1 assembly · in 1 world").
8. Kıyas (`docs/gelistirici/test/kiyas/motor-tekerlek/`, `kiyas_motor_tekerlek.py`): iki dünya aynı başsız
   deneyle (4 s, 5 ms örnek), her biri kendi nesne adlarıyla. İlk koşuda sıfırdan kurulanın tekerleği dönmüyordu
   (6. adım).
9. İkinci tur (f768cdca'dan sonra, aynı proje):
   - Mile oturtma düzeldi: tekerlek yeniden oturtulunca ekseni mile dik döndü (dönüş 135° / −90° / 225°).
   - Denetçideki Fixed anahtarı, RobotWin penceresi Claude penceresinin görünmez kaplamasından uzağa (sola)
     taşınınca çalıştı: sorun uygulamada değil. **Kapandı.**
   - **Ağaçta bağ satırı seçilip Delete'e basılınca bağ değil parçanın kendisi siliniyor** ("Cylinder deleted";
     geri alındı). **Düzeltildi** (c53b654b; sarkaçta doğrulandı: "Joint released", parça yerinde).
   - Bağ satırının sağ tık menüsünde bağa ait iş yok (yalnız Paste, Create): bağı silmenin ya da düzenlemenin
     yolu yok. *Ana oturum düzeltti (c53b654b); bağ satırının menüsü fareyle denenmedi.*
   - Sehpa Z'si 60 mm yapıldı: ona sabit motor ve mildeki tekerlek birlikte yükseldi.
   - Dünyada dene dünyadaki montajı güncelledi ve denetçi "matches its project" diyor; ama "Assembly whose project
     changed · Update" bildirimi ekranda kaldı. *Açık.*
   - Önceden eklenen gövdeler ve kablolar eski adlarını koruyor ("Box", "Cylinder", "BT1 Batarya …"): düzeltme yeni
     eklenenlere geçerli.

    | Ölçüm | Şablon | Sıfırdan |
    |---|---|---|
    | Tekerlek dönüş periyodu (pitch) | 0,2864 s | 0,2867 s (+%0,1) |
    | Tekerlek eğikliği | 90,1° | 90,0° |
    | Tekerlek ortalama yükseklik | 61,2 mm | 71,2 mm |
    | Tekerlek merkezinin en yüksek hızı | 0,715 m/s | 0 |

    Dönüş hızı şablonla aynı: motor modeli, pil ve kablolama aynı sonucu veriyor. Roll ve yaw periyotları farklı
    çünkü tekerleğin ekseni iki dünyada başka yöne bakıyor (Euler açıları eksenden etkilenir). Yükseklik farkı sehpanın
    elle verilen yüksekliğinden. Şablonda tekerlek merkezinin bir anlık 0,7 m/s hızı dikkat çekici (merkezde dönen bir
    tekerleğin merkezi durmalı); şablonun başlangıcında bir sıçrama olabilir. *İncelenecek.*

## 3. Sarkaç (montaj ortamında, test oturumu)

Şablon (`sarkac`): sabit yatak (rulman), 12 × 3 × 286 mm alüminyum kol 30° yatık, ucunda Ø40 çelik top (263 g);
kol yatağa menteşeli (eksen Y, yatağın ortasında), top kola sabit. Devre yok: mühendislik örneği. Kurulum: 5 Aralık,
f768cdca'dan sonraki derleme, ayrı test profili, İngilizce arayüz, RobotWin penceresi Claude penceresinden uzakta.

1. New project → Empty project ("Sarkaç") → Create, açık bir proje varken:
   - Klasör oluştu ama **gezgin eski projede kaldı**; son sekme kapatılınca yerine boş "New Circuit" açıldı. Yeni
     projeye ancak File → Open project ile geçildi. *Açık.*
   - Durum çubuğu kullanıcının verdiği adı çevirdi: "Project opened: Pendulum". *Açık.*
   - Ctrl+O penceresi test profilinin değil kullanıcının gerçek Belgeler klasörünü açtı (Open project doğru yeri
     açıyor). **Düzeltildi** (05242300; doğrulandı: Ctrl+O test profilindeki proje klasöründe açılıyor). Gezgin ve
     durum çubuğu düzeltmeleri bu turda denenmedi.
2. Üç parça: Yatak (20 × 20 × 24 mm kutu), Kol (12 × 3 × 286 mm kutu), Top (Ø40 küre); Rename ile adlandırıldı.
   Parça düzenleyicisinde sekme yine yok (sekmede "New Circuit"). **Düzeltildi** (03041b7d, doğrulandı).
3. + → Assembly; üç parça gezginden sürüklendi: adlar artık doğru ("Kol", "Top", "Yatak").
4. Konum, dönüş ve malzeme denetçiden yazıldı (Yatak 0, 0, 396 mm, ALUMINIUM, Pin ile sabit; Kol 3, 0, 413,2 mm,
   dönüş Y 210° → 180, −30, 180 olarak gösterildi; Top −150, 0, 128,2 mm, STEEL).
   - Malzeme listesi büyük harfli iç adlar gösteriyor ("ALUMINIUM", "STEEL"). **Düzeltildi** (05242300; liste
     "Aluminium 6061-T6" diyor, metalde doluluk satırı yok). Denetçinin alt başlığı hâlâ "3D model · Box · ALUMINIUM".
   - **Malzeme ve doluluk değişince kütle güncellenmiyor gibi görünüyor:** çelik topta "Mass 22,5 g, Automatic mass
     22,5 g" (PLA değeri) kaldı; doluluk 100 yapılınca da değişmedi. Sonraki bir düzenlemede otomatik kütle 263 g
     göründü: hesap doğru, gösterge geç tazeleniyor. Metal bir parçada doluluk varsayılanı %30 kalıyor. *Ana oturum
     düzeltti (05242300); fareyle denenmedi.* Eski dosyada kalan değer: Yatak "Mass 6,5 g, Automatic mass 25,9 g".
5. Bağlar (B, hedef ağaçtan):
   - Top → Kol "fix to its body": **ilk tıklama yine uygulanmadı**; o anda durum çubuğu "Mass changed" dedi: menü
     açıkken denetçideki kütle kutusu odağı kaybedip değerini işledi ve yeniden çizim menünün tıklamasını yuttu.
     İkinci denemede "Top ⇒ Kol attached". **Düzeltildi** (03041b7d): aynı adımlar, kütle kutuları gerçekten
     değiştirilip Enter'la işlendikten sonra, menünün ilk seçimi ilk tıkta uygulandı ("Top → Yatak attached").
   - Gözlem: Kol'a bağlı Top Yatak'a bağlanınca önceki "Top ⇐ Kol" bağı bildirimsiz kalktı (bir parçanın tek
     bağı olabiliyor gibi). *İncelenecek.*
   - Kol → Yatak "Hinge": kuruldu, ama bağ listesinde kullanıcının adı çevrildi: "Arm ⇐ Yatak". **Düzeltildi**
     (f03f2948; doğrulandı: "Kol ⇐ Yatak").
   - **Menteşe hep dikey eksenle kuruluyor:** dosyada eksen (0, 0, 1), tutturma noktası kolun orijininde; görünümde
     sarı dikey çizgi. Ekseni ya da noktayı seçecek bir yer yok (menü sormuyor, denetçide bağ bölümü yok): çıkmaz yol.
     Şablonda eksen Y, nokta yatağın ortasında. **Düzeltildi** (f03f2948; doğrulandı, 8. adım).
6. Dünyada dene: projede "World" açıldı, montaj kondu; kaydedildi.
7. Kıyas (`docs/gelistirici/test/kiyas/sarkac/`, `kiyas_sarkac.py`, 10 s, 5 ms örnek):

    | Ölçüm | Şablon | Sıfırdan |
    |---|---|---|
    | Top x periyodu | 1,107 s | sallanmıyor |
    | Top x aralığı | 299,7 mm | 0,1 mm |
    | Kol eğikliği (en az … en çok) | 150° … 180° | 150° … 150° |

    Sıfırdan kurulan sarkaç sallanmıyor: menteşe dikey (5. adım). Menteşenin ekseni seçilebildiğinde kıyas yeniden
    koşulacak; konumlar ve kütleler şablonla aynı.
8. Dördüncü tur (ccfcafec'ten sonraki derleme, aynı proje, pencere ekranı kaplayacak kadar büyük):
   - Bağ satırı tek başına seçiliyor; Delete bağı siliyor ("Joint released"), parçayı değil.
   - Kol seçili, B, hedef ağaçtan Yatak, Hinge: ilk tıkta kuruldu. Dosyada eksen (0, 1, 0), nokta yatağın ortası
     (dünyada 73,5, 0, 408 mm; şablonda 0, 0, 408 mm: montaj dünyaya 73,5 mm kaymış kondu). Görünümde sarı çizgi
     yatay, yataktan geçiyor.
   - Parçanın sağ tık menüsü: üstte simge satırı, sonra "Connections (2)", sonra öbür seçenekler.
   - Ölçü aracı: topa ve yatağa birer tık "Top ↔ Yatak 288,09 mm", açı ve ΔX/ΔY/ΔZ verdi.
   - Dünyada dene: dünyada montaj tek satır ("Assembly · 3 parts"); topa tıklayınca bütün montaj seçiliyor, denetçide
     montaj kartı. Kayıttan sonra "out of date" işareti kalktı.
   - Denetçideki bağ satırının Axis X/Y/Z ve Point düğmelerine ulaşılamadı: denetçi pencerenin sağında, Claude
     penceresinin görünmez kaplamasının altında kalıyor, tıklamalar uygulamaya gitmiyor. Ekseni dosyadan okudum.
   - Kıyas (`kiyas_sarkac.py`, 10 s, 5 ms örnek):

    | Ölçüm | Şablon | Sıfırdan |
    |---|---|---|
    | Top x periyodu | 1,1074 s | 1,1090 s (+%0,1) |
    | Top x aralığı | 299,7 mm | 317,3 mm (+%5,9) |
    | Top z aralığı | 40,2 mm | 47,6 mm (+%18,5) |
    | Top en yüksek hız | 0,895 m/s | 0,947 m/s (+%5,8) |
    | Kol eğikliği (en az … en çok) | 150° … 180° | 150° … 180° |

    Sarkaç sallanıyor ve periyodu şablonu tutuyor. Salınım şablondan geniş: top yatağın 150 mm solundan bırakılıyor,
    şablonda karşı yanda 150 mm'ye varıyor (aralık 299,7 mm), sıfırdan kurulanda 167 mm'ye çıkıyor. Bırakıldığı
    yükseklikten öteye çıkıyorsa salınıma enerji ekleniyor. Olası neden: montajda kol ile yatak iç içe ("çakışma 676 mm²"
    uyarısı); şablonda kol yatağın yanında. Ayrıca sıfırdan kurulan parçalar model gövdesi, dosyada boyutları
    100 × 100 × 100 mm görünüyor. **Kapandı** (2cbdc7b9, fizik oturumu): fark şablondaymış. Kola sabit top sürtünmeli
    bir tekerlek gibi davranıp şablonun salınımından enerji alıyordu. Düzeltmeden sonra aynı dünyalarla yeniden koşu:

    | Ölçüm | Şablon | Sıfırdan |
    |---|---|---|
    | Top x periyodu | 1,1083 s | 1,1090 s (+%0,1) |
    | Top x aralığı | 317,0 mm | 317,3 mm (+%0,1) |
    | Top z aralığı | 47,5 mm | 47,6 mm (+%0,4) |
    | Top en yüksek hız | 0,946 m/s | 0,947 m/s (+%0,1) |
   - Görülenler:
     - Pencere büyütülünce ya da F11 ile tam ekrana geçilince seçim çerçevesi ve taşıma tutamaçları parçanın eski
       ekran yerinde kalıyor; parça yeniden seçilene kadar yanlış yerde. *Açık.*
     - F11 ekranında açıklama cümlesi var ("Scene (left): editor camera, grid, selection and sensor overlays · Game
       (right): …"), kamera seçeneği "Chase camera (behind the robot)" diyor, durum kutusu İngilizce arayüzde Türkçe:
       "ekran 165 fps · gerçek zaman ×1.00". *Açık.*
     - Çakışma etiketi İngilizce arayüzde Türkçe: "çakışma 676 mm²". *Açık.*
     - Durum çubuğu: "1 assemblies updated from their projects". *Açık.*
     - Denetçinin yüzey bölümünde açıklama paragrafı: "The material's own surface. Thermal emissivity …". *Açık.*
     - Dünyada montajın üstündeki bilgi kartı montajın değil kök parçanın adını ve kütlesini gösteriyor ("Yatak
       6,5 g"). *Gözlem.*
9. Beşinci tur (6 Aralık, ccfcafec'ten sonraki derleme; pencere ekranın solunda, denetçi Claude penceresinin kaplamasından uzak):
   - Bağ satırının sağ tık menüsünde yalnız "Detach (Del)" var; bağı kaldırıyor. Bağın eksenini ya da türünü değiştirmenin
     yolu menüde yok (denetçideki eksen düğmeleri bu turda denenmedi). *Gözlem.*
   - 3B görünümde parçaya sağ tık: üstte simge satırı, "Connections (1)", sonra öbür seçenekler.
   - Malzeme değişince kütle yeniden hesaplanıyor (çelik topta 263 g; ahşapta 16,6 g; PETG'de doluluk satırı geliyor, metalde
     ve ahşapta yok).
   - **Mass kutusu malzeme değişince "0" gösteriyor**; üstteki bilgi kartı ve "Automatic mass" doğru değeri veriyor. *Açık.*
   - **Kutuya yazılan kütle malzeme değişince siliniyor:** 30 g yazılıp malzeme alüminyum yapılınca kütle 89 g'a döndü (ana
     oturumun notunda yazılan kütle kalmalıydı). *Açık.*
   - Bilgi ipucunda malzeme hâlâ iç adla: "Material STEEL". *Açık.*
   - Denemeler geri alındı (top yine çelik, 263 g); dosya kaydedilmedi.
   - Denenmeyenler (tur kullanıcı isteğiyle durdu): araç çubuğundaki kütle düğmesi, yeni proje akışı.

