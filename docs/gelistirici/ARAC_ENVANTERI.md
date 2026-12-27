# Araç envanteri: referans uygulamalar ve RobotWin Studio

KiCad 10, SolidWorks 2026 ve Blender 5.3'ün araçları tek tek, bizdeki karşılıklarıyla. Liste 26 Kasım 2026'da üç uygulamanın yerinde incelenmesiyle çıkarıldı; her yeni araçla güncellenir.

**Durum:**

- **var:** aynı işi gören araç var.
- **kısmi:** iş yapılıyor ama araç olarak yok (yalnız kısayol ya da menü) ya da eksik.
- **yok:** yapılamıyor.

**Öncelik:**

- **1:** sık kullanılan, eksikliği hemen hissedilen.
- **2:** tasarımı tamamlayan.
- **3:** ileri düzey.

Her eksik gerçek işleviyle eklenir: model, çizim, kayıt, dışa aktarma, denetim (DRC/ERC) ve test. Yalnızca düğme eklenmez.

## PCB (KiCad PCB düzenleyici)

### Üst araç çubuğu ve İncele menüsü

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Yeni, aç, kaydet | Dosya menüsü ve başlık çubuğu | var | |
| Kart ayarları (katman yığını, kurallar) | Kart ayarları… | var | |
| Yazdır, çizdir (PDF/SVG) | Çizdir: Gerber ile aynı çizici; PDF (sayfa/katman), SVG (katman başına ya da tek dosya), renkli/siyah, aynalı, delikler, kenar, etiket | var | |
| Geri al, yinele | Ctrl+Z / Ctrl+Y, araç çubuğunda | var | |
| Bul (parça, hat, yazı) | Bul (Ctrl+F), görünüm çubuğunda | var | |
| Yakınlaştır, uzaklaştır, sığdır, nesnelere sığdır, seçime sığdır | görünüm çubuğu (kartın sağ üstü) | var | |
| Döndür, çevir (alt/üst), aynala | görünüm çubuğu (döndür, öbür yüze çevir, aynala), R, F; çizimler ve yazılar da döner ve aynalanır | var | |
| Grupla, grubu çöz | Ctrl+G / Ctrl+Shift+G ve sağ tık; gruptaki öğeye tıklamak bütün grubu seçer; grup adı dosyada saklanır | var | |
| Kilitle, kilidi aç | görünüm çubuğu, L | var | |
| Şemadan güncelle | Güncelle | var | |
| Ayak izi kütüphanesi, ayak izi düzenleyici | ayak izi seçici, Footprint düzenleyici | var | |
| DRC | DRC (önem, istisna, gezinme, rapor) | var | |
| Kart istatistikleri | İstatistikler… | var | |
| Ölç | Ölç (Ctrl+Shift+M) | var | |
| Aralık / kısıt çözümlemesi (iki öğe arası hangi kural) | Aralık çözümlemesi (palet): iki öğe (hat, via, parça, dolgu), ağlar ve sınıflar, gereken aralık ve kaynağı, her ortak katmanda gerçek aralık | var | |
| Ayak izini kütüphaneyle karşılaştır | gerek yok: kart ayak izinin kopyasını tutmaz, kütüphanedekini kullanır (KiCad kopya tuttuğu için karşılaştırır); değişen bir ayak izinin yollara uymayan pedleri DRC ve ratsnest'te görünür | var | |
| Damla (teardrop) | Damla: ped ve via, eğri / düz, uzunluk ve genişlik oranı ve sınırları; hattın çizgisinde, ovalin ucunda çember; başka ağa aralığı bozacaksa daraltılır ya da konmaz; çizim, Gerber, döküm aralığı (KiCad dışa aktarımına yazılmaz) | var | |

### Yardımcı çubuk (etkin aracın seçenekleri)

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Yol genişliği seçimi | yol seçenek çubuğu, W | var | |
| Via boyutu seçimi | yol / via seçenek çubuğu | var | |
| Etkin katman | katman listesi | var | |
| Katman çifti (via ile geçilen) | Katmanlar sekmesinde iki liste; V yol çizerken via koyup çiftin öbürüne, çizmezken etkin katmanı çiftin öbürüne geçirir (saklanır; kartta olmayan çift üst ↔ alt) | var | |
| Izgara, yakınlık | ızgara panelde; mıknatıs: pedlere, yollara (hiç / çizerken / her zaman), çizimlere ve kenara; elmas işaret | var | |
| Kilitleri geçersiz kıl | Katmanlar sekmesinde anahtar: kilitli parçalar taşınır, döndürülür, çevrilir (kilit kalır); saklanır | var | |

### Sol çubuk (görünüm anahtarları)

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Izgara aç/kapa | tuvalin üstündeki araç kutusunda ızgara düğmesi (ayarlarda saklanır, yakalama değişmez) | var | |
| Kutupsal koordinat | Katmanlar: imleç kutupsal (r, θ başlangıçtan) | var | |
| mm / mil | panelde | var | |
| Tam ekran imleç | Katmanlar: tam ekran artı imleç (saklanır) | var | |
| 45° kısıtı | yol çizerken Boşluk (köşe yönü); görünüm çubuğunda 45° anahtarı: çizgiler, çokgenler, dolgu ve kenar köşeleri yatay / dikey / 45° (saklanır) | var | |
| Ratsnest göster, eğri ratsnest | göster ve eğri çiz (Katmanlar, saklanır) | var | |
| Dolgu görünüşü (dolu / kenar) | Katmanlar: dolgular aç/kapa ve yalnız kenarıyla göster (saklanır) | var | |
| Yüksek kontrast | var | var | |
| Hat vurgula | ` tuşu ve sol şeritte Hattı vurgula aracı (tıklanan öğenin hattı; aynısı ya da boşluk kaldırır) | var | |

### Sağ çubuk (çizim araçları)

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Seç | var | var | |
| Yerel ratsnest (bir parçanınki) | ratsnest kapalıyken seçili parçalarınki; sağ tık ▸ Yerel ratsnest'i göster / gizle | var | |
| Ayak izi yerleştir | Parça ekle | var | |
| Yol | Yol (X) | var | |
| Fark çifti yolu | Fark çifti yolu (ortak orta hat, gönyeli köşe, 45° ped çıkışı, uzunluk ve fark, ters uç ve yakın bakır uyarısı) | var | |
| Uzunluk ayarı (tek hat) | menderes aracı | var | |
| Fark çifti eğiklik ayarı | uzunluk ayarı çiftin yarısında: küçük kıvrımlar, eşinden uzak yanda, kalan eğiklik izinle birlikte | var | |
| Via | Via aracı | var | |
| Bakır alan | Dolgu alanı | var | |
| Yasak bölge (kural alanı) | Alanlar grubunda (DRC, dolgu, iki yönlendirici, KiCad) | var | |
| Çizgi, yay, dikdörtgen, daire, çokgen | Çizim grubu | var | |
| Bezier, resim | Bezier eğrisi (başlangıç, bitiş, iki denetim noktası; kollar görünür; Gerber, DRC, 3B ve KiCad gr_curve); Resim (referans resmi: yarı saydam, seçilir, taşınır, üretime girmez; KiCad image) | var | |
| Yazı | Yazı | var | |
| Yazı kutusu, tablo | Yazı kutusu: çok satır, genişliğe göre kaydırma, çerçeve; Gerber ve KiCad gr_text_box; Tablo: hücre ızgarası, satır / sütun ekle-çıkar (yazı korunur), sütun genişliği ve satır yüksekliği, yazı boyu, alt katmanda aynalı; Gerber, DRC, KiCad table | var | |
| Ölçü (hizalı) | Ölçü çizgisi | var | |
| Ölçü (dik, yarıçap, kılavuz, merkez) | Ölçü aracında Tür: hizalı, dik (yatay/dikey), yarıçap, kılavuz (not), merkez işareti; yazı geçersiz kılma | var | |
| Silici (tıklananı sil) | Del; sol şeritte Silici aracı (her tıklama altındakini siler) | var | |
| Izgara orijini, delik orijini | sağ tık ▸ Orijin: ızgara orijini (ızgara ve yakalama ondan geçer), delik/yerleşim orijini (Gerber, delik, CPL oradan ölçer); mıknatısla, KiCad'e yazılır ve okunur | var | |

### Paneller

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Görünüm: katmanlar | Katmanlar | var | |
| Görünüm: nesneler (görünürlük, saydamlık) | görünürlük anahtarları; yol, via, ped, dolgu saydamlığı (kaydırıcı + yazılır, saklanır) | var | |
| Görünüm: ağlar (renk, sınıf) | Hatlar sekmesi: sınıf, vurgula ve ağ rengi (12 düz renk; bakır her katmanda o renkte, kartla kaydedilir, üretim dosyalarını değiştirmez) | var | |
| Görünüm ön ayarları, görüş alanları | Katmanlar sekmesinde ön ayar: tüm katmanlar, üst / alt taraf, yalnız bakır, yalnız etkin katman; görüş alanları: şimdiki görünümü adla kaydet, tıkla dön, sil (kartla kaydedilir) | var | |
| Seçim süzgeci | var | var | |
| Özellikler paneli | var (taşınır, küçülür, ayrılır) | var | |

## Şema (KiCad şema düzenleyici)

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Sayfa ayarları, yazdır, çizdir | PNG/SVG, yazdır | var | |
| Bul / bul ve değiştir | var | var | |
| Yakınlaştırma düğmeleri | araç çubuğunda yakınlaştır, uzaklaştır, sığdır; tekerlek ve tuşlar | var | |
| Hiyerarşide geri / yukarı / ileri | Yol çubuğu: ◀ geri, ▲ üst sayfa, ▶ ileri, kökten basamaklar, alt sayfa listesi; Alt+← / Alt+↑ (Alt+Backspace) / Alt+→; bul, ERC ve PCB'de göster sayfayı açar | var | |
| Döndür, aynala | var | var | |
| Grupla | Ctrl+G / Ctrl+Shift+G, tık bütün grubu seçer, kesik çerçeve ve ad, kaydedilir; yapıştırılan grup yeni grup | var | |
| Sembol düzenleyici, sembol tarayıcı | Parça oluşturucu, kütüphane | var | |
| Numaralandır | var | var | |
| ERC (önem, istisna) | var | var | |
| Simülatör | yerleşik | var | |
| Ayak izi ata, alan tablosu, BOM | Parça tablosu (araç çubuğunun … listesi; değer, ayak izi, yer, açı, yüz ve kilit hücrede, seçili satırlara toplu; pedsiz pin uyarısı), BOM penceresi; Alan tablosu (gruplu ya da parça parça, satırın değeri bütün parçalarına, seçenekli değer listeden) | var | |
| Seç | var | var | |
| Hat vurgula aracı | ` tuşu ve araç çubuğunda Hattı vurgula aracı (pin, tel, etiket; kartta da vurgular) | var | |
| Sembol, güç sembolü | var | var | |
| Kablo | var | var | |
| Bus, bus girişi | Bus (B): kalın mavi çizgi, D[0..7] / {SDA SCL} etiketi, üyeler adlarıyla birleşir, dokunduğunu birleştirmez; bus girişi (Z) 45° ayak; sayfa pininden üye üye geçer; KiCad şemasından bus bağlantıları da okunur | var | |
| NC işareti | var | var | |
| Bağlantı noktası (junction) aracı | J aracı: kesişen telleri birleştirir, yeniden tıklayınca ayırır; T bağlantıları kendiliğinden | var | |
| Etiket: yerel, global | araç şeridinde etiket grubu (yerel L, global Ctrl+L, hiyerarşik H; basılı tut ya da sağ tık) | var | |
| Etiket: hiyerarşik, yönerge | Net sınıfı yönergesi (netclass flag): hattı adlandırmaz, değdiği hattın PCB net sınıfını verir (yoksa Default kopyası açılır); hiyerarşik etiket (H): sayfa sembolünün aynı adlı pinine bağlanır, yönü (giriş / çıkış / çift yönlü / üç durumlu / pasif) | var | |
| Kural alanı | Kural alanı: iki köşe, net sınıfı; içinde teli, pini ya da etiketi olan hatlar PCB'de o sınıfı alır, alandaki yönerge önce gelir | var | |
| Hiyerarşik sayfa, sayfa pini | Hiyerarşik sayfa (S): çerçeve, ad, çift tıkla gir; sayfa pini (kenara tık, iç etiketlerden eşitle, yön); sayfa yerel hatlar /Ad/hat, global ve güç her sayfada; ERC pinsiz etiket / etiketsiz pin; KiCad'e sayfa başına .kicad_sch | var | |
| Metin, metin kutusu | Metin (T), çerçeveli = metin kutusu | var | |
| Tablo | Tablo: sol üst köşeden 3 × 3, ortak tablo düzenleyicisi (hücreler, satır / sütun ekle-çıkar, sütun genişliği, satır yüksekliği, yazı boyu, çizgi), dik kalır, kopyalanır; KiCad table gider ve gelir | var | |
| Dikdörtgen, daire, yay, çizgi, Bezier, resim | Çiz: çizgi, dikdörtgen, daire, yay, Bezier eğrisi, resim (dik kalır, PNG olarak gömülür) (seçilir, taşınır, döndürülür, kopyalanır; KiCad'e gider ve gelir; görüntüye çizilir) | var | |
| Silici | Del; araç çubuğunda Silici aracı (her tıklama altındakini siler) | var | |
| Izgara, birim, imleç, gizli pinler | ızgara (nokta / çizgi / kapalı), artı imleç (Ctrl+Shift+X), göreli orijin, birim (ızgara adımı, mm, mil, inç); gizli pin yok: sembollerin bütün pinleri görünür | var | |
| Kablo açı kipi (90° / 45° / serbest) | var | var | |
| Ağ gezgini | Hatlar sekmesi | var | |
| Özellikler paneli | var (taşınır, küçülür, ayrılır) | var | |

## Parça modelleme (SolidWorks parça, Blender)

### Eskiz

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Çizgi, dikdörtgen, daire, yay | eskiz düzenleyici | var | |
| Çokgen, kanal (slot), elips, spline | düzgün ve serbest çokgen, kanal (profil şekilleri); ölçülü eskizde çizgi, daire, yay, elips (merkez, büyük eksen ucu, küçük yarı eksen ölçülür), spline (noktalardan geçen merkezcil Catmull-Rom, açık ya da kapalı); profil olur, aynalanır, çoğaltılır | var | |
| Eskiz radyüsü, eskiz pahı | köşe noktası seçilince Köşe radyüsü ve Pah (teğet yay / düz kenar, sanal sivri, uzunluk ölçüleri korunur) | var | |
| Ofset | var | var | |
| Budama (trim), uzatma | Buda (güçlü budama, kesen öğeye tutulur): çizgi, daire (kalan yaya döner), yay (kısalır ya da ikiye ayrılır); Uzat çizgiler için | var | |
| Eskizde aynala, doğrusal / dairesel çoğaltma | Aynala (yardımcı çizgi ekseni, simetri ilişkileri, eksendeki noktalar paylaşılır); Doğrusal çoğalt (adet, X/Y adımı) ve Dairesel çoğalt (seçili nokta çevresinde, açı), kopyalar ölçülerle bir öncekine bağlı | var | |
| Akıllı ölçü, ilişkiler (çakışık, teğet, eş merkezli, yatay, dikey) | kısıtlar var | var | |
| Yapı (construction) geometrisi | Yardımcı geometri anahtarı: kesik çizilir, profile girmez | var | |

### Unsurlar

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Ekstrüzyon ile katı | Ekstrüzyon, yüz çıkarma | var | |
| Döndürerek katı | Döner gövde | var | |
| Süpürme, loft, sınır ile katı | Geçiş (loft): alt ve üst profil, burulma; Süpürme (sweep): kesit 3B yol boyunca, gönyeli köşeler; sınır ile katı: istenen sayıda kesitten Catmull-Rom eğrileriyle, uçlarda dik ya da serbest | var | |
| Ekstrüzyon ile kes, döndürerek kes | Boolean fark | var | |
| Delik sihirbazı (havşa, vida, cıvata) | Delik sihirbazı (geçiş, silindir başlı, havşa, kılavuz, gömme somun; M2–M8, ISO ölçüleri; yüzeye tıkla) | var | |
| Radyüs (kenar yuvarlatma) | Yuvarla (radyüs): iki yüze teğet dairesel yay, parça sayısı, küresel köşeler | var | |
| Pah | Pah kır (Ctrl+B) | var | |
| Kabuk (içini boşalt) | Kabuk (seçili yüzleri açar, içe eşit duvar) ve Kalınlık ver | var | |
| Draft, kaburga (rib) | profil uzatmada koniklik (draft) açısı: duvarlar içe, delikler dışa; Kaburga: parçanın düzleminde çizgi ve kalınlık, çizgiden parçaya dolar (geçmişte düzenlenir) | var | |
| Doğrusal / dairesel çoğaltma | var | var | |
| Aynala | Ayna kopyası | var | |
| Referans düzlem, eksen, nokta | Ekle ▸ Referans düzlem (üç nokta, uzaklık, iki düzlemin ortası, eksene dik), eksen (iki nokta, yuvarlak parça, iki düzlemin kesişimi), nokta (seçili nokta, parçaların ortası); katısız, çizgisinden seçilir; ayna kopyası ve dairesel dizi kullanır | var | |
| Helis, sarma (wrap) | Helis (yay): tel helis üstüne süpürülür; ortalama çap, tel çapı, adım, tur sayısı, kapalı uçlar; sarma (wrap): profil silindir çevresine, kabartma (+) / oyma (−), bölüm açısı; birleştir / kes ile yüzeye | var | |
| Anında 3B (tutamaçla boyutlandırma) | tutamaçlar | var | |
| Düzenlenebilir özellik geçmişi | parametrik parçalar; Özellik geçmişi: fark, birleşim, kesişim ve delikler özellik olarak kalır (aracın ölçüleri ve yeri, deliğin ölçüsü, türü, derinliği sonradan değişir; bastır, sırala, ayır, sil); radyüs, pah, kabuk ağa uygular | var | |

### Değerlendir

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Ölç | Ölç | var | |
| Kütle özellikleri | Kütle özellikleri… | var | |
| Kesit özellikleri | Kesit çubuğunda Özellikler…: alan, çevre, ağırlık merkezi, atalet momentleri, asal eksenler, J, atalet yarıçapları, kesit modülleri | var | |
| Kesit görünümü | Kesit (X/Y/Z, kaydırıcı, ters, kesit yüzü kendi renginde) | var | |
| Geometri denetimi (kapalı ağ) | Durum: kapalı / açık ağ | var | |
| Draft, eğrilik, simetri analizi | Analiz: Draft (çekme yönü, en az açı; pozitif / negatif / draft gerekli), Eğrilik (yarıçap bantları, keskin kenarlar hariç), Simetri (gövdelerin ortasından geçen düzlemde aynası olmayan yüzler); renk başına alan ve pay | var | |
| Gövde karşılaştır | sağ tık ▸ Gövdeleri karşılaştır: iki gövdenin hacmi, alanı, boyutu; ortak hacim ve yalnız birinde olan hacim | var | |
| SimulationXpress (gerilme) | FEM analizi (Analiz) | var | |
| FloXpress (akış) | akış analizi | var | |

### Blender modelleme

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Ekle (temel şekiller) | Ekle (Shift+A) | var | |
| Nesne / düzenleme kipi, nokta / kenar / yüz seçimi | var | var | |
| Çıkar (extrude), içe kaydır (inset), pah (bevel), alt böl | var | var | |
| Döngü kesimi (loop cut), bıçak (knife) | Halka kesim (Ctrl+R, dörtgen halkası boyunca, kesim sayısı tekerlekle); Bıçak (K; kes, sağ ya da sol tarafı sil, açıklık kapatılır) | var | |
| Döndürerek çoğaltma (spin) | Döndürerek çoğalt: seçili yüzler ya da kenarlar X / Y / Z ekseni çevresinde adım ve açıyla; tam tur kapanır, eksendeki noktalar tek kalır | var | |
| Birleştir (merge), yüz oluştur | var | var | |
| Orantılı düzenleme | O: G / R / S'de yarıçap içindeki noktalar yumuşak düşüşle gelir; tekerlek yarıçap, etki çemberi; saklanır | var | |
| Yapışma, görünüş kipleri, tel kafes, X-ray | var | var | |
| Tam görünüm (Ctrl+Space), N/T panelleri | Ctrl+Space; N yan paneli, T araç rafını gizler / getirir | var | |

## Montaj (SolidWorks montaj)

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Bileşen ekle, taşı, döndür | var | var | |
| Standart ilişkiler (çakışık, paralel, dik, teğet, eş merkezli, mesafe, açı) | Hizala | var | |
| Gelişmiş ilişkiler (sınır, genişlik, simetrik) | mesafe sınırı, açı sınırı (aralıkta serbest, uçta tutar); simetrik (iki yüz, eksen ya da nokta bir düzlemde ayna); genişlik (tırnak oluğun ortasında, ortadan kayma) | var | |
| Mekanik ilişkiler (dişli, kam, kremayer) | eşleme: dişli, kayış, kremayer-pinyon, kayışlı taşıyıcı, vidalı mil, kam ve itici (harmonik, tepe sayısı); boşluk, verim, kayış esnemesi | var | |
| Çakışma algılama | Çakışma algılama (hacim, değenler, bağlı parçalar, yalnız seçili) | var | |
| Boşluk doğrulama | Boşluk doğrulama (en az boşluk, GJK ile kesin mesafe, iki uç arası çizgi) | var | |
| Delik hizası | Delik hizası: delikler parçaların ağlarından bulunur (içe bakan yuvarlak duvar, eksen, çap, derinlik), birbirinin devamı olup ekseni en çok kayma kadar ayrık çiftler, buluştukları yerde kayma çizgisi | var | |
| Patlatılmış görünüm | Adımlar (yön, uzaklık, bağlı parçalar birlikte), otomatik (eksen / dışa doğru, zincir kat kat), kaydırıcı, oynat / topla | var | |
| Bileşen çoğaltma | Çoğalt; Desenle çoğalt: doğrusal (adım) ve dairesel (eksen, merkez, açı), kopyalar aslının sabit olduğu yere takılı | var | |
| BOM | var | var | |

## Montaj ve Dünya (Unity sahne editörü)

Unity 6000.6 yerinde incelendi (26 Kasım 2026): sahne araçları, kaplamalar, sahne ağacının sağ tık menüleri, Add Component'in bütün kategorileri, bileşen menüleri. Montaj ve Dünya aynı sahne editörünü kullanır; buradaki her araç ikisinde birden olur, Parça'nın tutamaçları aynı davranışa getirilir.

### Açılış ekranı

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Tam kaplayan görsel, sol üstte ürün adı ve sürüm, telif, görselin sahibi, yüklenen proje ve adım, kenarda ince ilerleme çubuğu | aynı düzen; görsel şimdilik lisansı serbest stok fotoğraf (kendi görselimiz gelince değişir) | var | |

### Sahne araçları

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Taşı (W): eksen okları, iki eksenin düzlem kareleri (kameraya bakan çeyrekte), ortası ekran düzleminde | Taşı tutamacı | var | |
| Döndür (E): X / Y / Z halkaları (ön yarı), görüş halkası, içi serbest, sürüklerken açı dilimi | Döndür tutamacı | var | |
| Ölçekle (R): eksen küpleri, ortada eşit ölçek | Ölçekle tutamacı (gövdeler, arazi nesneleri) | var | |
| Hepsi bir arada (Y) | Hepsi bir arada | var | |
| Dikdörtgen (T) | Dikdörtgen (T): kameraya bakan yüzde kenar ve köşeden boyutlandır (karşı kenar yerinde, köşede Shift oran korur), içinden taşı, köşe dışından döndür; ızgara, boyut ve dönme adımları | var | |
| Pivot / Center, Global / Local | Pivot / Merkez, Yerel / Dünya | var | |
| Adımlı sürükleme (taşı 0,25 · döndür 15° · ölçek 1) | ızgara ve 15° varsayılan, Alt serbest | var | |
| Izgara ve yakalama penceresi: ızgarayı göster, en yakın ızgara, ızgara düzlemi X/Y/Z, saydamlık, ızgara boyu, adım (bağlı X/Y/Z), ızgaranın konumu ve dönüşü, etkin nesneden kopyala, dünyaya sıfırla | Izgara ve yakalama: yakala aç / kapa, ızgarayı göster, saydamlık, taşıma · döndürme · boyut adımları, seçiliyi ızgaraya oturt, varsayılana dön; ızgara düzlemi XY / XZ / YZ (dik saydam ızgara), eksen başına adım (bağlı / ayrı), ızgaranın yeri ve dönüşü (seçiliden al, dünyaya sıfırla; döndürülmüş ızgarada çizgiler, dik düzlem ve yakalama onu izler) | var | |
| Köşe yakalama (V): köşeden köşeye, köşeden yüzeye, pivotu köşeye | V ile serbest sürüklemede ve taşı tutamacının ortasında köşeden köşeye (şekil kutusunun 8 köşesi); yakında köşe yoksa köşeden yüzeye; V basılıyken tutamaçlar imlece en yakın köşede (taşı, döndür, ölçekle o köşe çevresinde) | var | |
| Yüzeye yakalama (Ctrl+Shift) | Ctrl+Shift ile serbest sürüklemede ve taşı tutamacının ortasında: parçanın tabanı imlecin altındaki parça, arazi ya da zemin yüzeyine (kendisi ve takılıları atlanır) | var | |
| Bakışla döndürme (bir yüzeye çevir) | döndürme tutamacıyla Ctrl+Shift+tık: parçanın +X ekseni tıklanan yüzey noktasına döner, yan yatmaz; takılılar birlikte | var | |
| Kaplama menüsü: araçlar, araç seçenekleri, ızgara ve yakalama, çizim kipleri, görünüm seçenekleri, arama, yön, kameralar | Kaplamalar (` ve sahne çubuğu): ipucu satırı, tutamaç, sensör kaplamaları, ızgara, hepsini gizle; kaplama panelleri (Görünüm, Araçlar, Izgara ve yakalama): ≡ ile sürüklenir, kenar ve köşelere yerleşir (mavi bırakma bölgeleri), Panel / Yatay / Dikey, daralt / genişlet, gizle, hazır düzenler, yerleşim saklanır | var | |

### Sahne ağacı (Hierarchy)

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Kes, kopyala, yapıştır; alt nesne olarak yapıştır (yerel ya da dünya dönüşümünü koruyarak) | Kes / kopyala / yapıştır (takılı olanlar, bağlantılar, kablolar, ilişkiler); seçilinin üstüne takılı yapıştır | var | |
| Yeniden adlandır, çoğalt, sil | F2 satırda; çoğalt ve sil takılı olanlarla, "yalnız bunu sil" | var | |
| Tümünü seç, seçimi kaldır, tersine çevir, alt nesneleri seç; ağaçta çoklu seçim | Ctrl+tık (sahne ve ağaç), ağaçta Shift+tık aralık, sahnede Shift+sürükle dikdörtgen, Ctrl+A, Ctrl+I tersine çevir, sağ tık ▸ Alt nesneleri seç; tutamaç, kopyala, kes, çoğalt, sil hepsine | var | |
| Boş nesne, boş alt nesne, boş üst nesne (grup) | Boş nesne (Ctrl+Alt+N), boş alt (Alt+Shift+N), boş üst (Ctrl+Shift+G); düzenleyicide grup, çalıştırmada yok (altındakiler onun takılı olduğu yere geçer) | var | |
| Sağ tıkta Oluştur ▸ türler (gövde şekilleri, ışık, kamera, ses, sensör, kart …) | Oluştur ▸ boş nesneler, gövde şekilleri, Parça ▸ kategoriler (kütüphanenin her hazır parçası: sensör, kamera, motor …), Işık ▸ (LED, lamba: akımla yanan gerçek parçalar), Ses ▸ (buzzer, hoparlör) ve palet sekmeleri | var | |
| Etkin / devre dışı (Alt+Shift+A) | adın solunda kutu, Alt+Shift+A, ağaç menüsü; kapalı nesne ve üstündekiler sahneden ve çalıştırmadan çıkar (fizik, devre, sensörler), ağaçta soluk | var | |
| Görünüme taşı, görünümle hizala, görünümü seçime hizala | Görünüme taşı (Ctrl+Alt+F), Görünümle hizala (Ctrl+Shift+F), Görünümü seçime hizala, Odakla | var | |
| Sürükleyerek üst nesne değiştirme | ağaçta satırı satıra bırak: sabit bağlantı; boş yere bırak: ayır; mekanik bağlantılar korunur | var | |
| Sahnede referansları bul | kablolar, bağlantılar, ilişkiler | var | |
| Varsayılan üst nesne | sahne ağacında sağ tık ▸ Varsayılan üst nesne yap: yeni, yapıştırılan, çoğaltılan nesneler durduğu yerde ona takılır (montaj tabanından); ağaçta kalın, dünyayla kaydedilir | var | |
| Hiyerarşide arama (ad, tür; etiket, katman) | Sahne sekmesinde arama kutusu: düz liste, t: etiket, l: katman | var | |

### Denetçi (Inspector)

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Bileşen yığını: her bileşen kendi başlığında (aç / kapa, katla, yardım, ⋮ menüsü) | bileşen kartları: katla, aç / kapa kutusu (kabuk, kap, paraşüt, arıza; ayarlar saklanır), ? (kılavuzun o bölümü, yoksa adıyla arama), Kaldır, ⋮ menüsü | var | |
| Bileşen ekle: aranabilir, kategorili liste | Bileşen ekle: arama, kategoriler, Enter, alt kısımda açıklama; eklenen bileşen kendi kartında açık gelir, görünüme kayar, vurgulanır; Kaldır ve ⋮ → Bileşeni kaldır (bileşenler: kabuk, kap, paraşüt, hava, arıza, eşleme, yay, rulman, davranış) | var | |
| Bileşen ⋮: sıfırla, kaldır, yukarı / aşağı, kopyala, değerleri yapıştır, yeni olarak yapıştır | kaldır, kopyala, değerleri yapıştır, yeni bileşen olarak yapıştır (kabuk, kap, paraşüt, arıza); Fizik'te sıfırla ve değerleri kopyala / yapıştır; Konum'da kopyala / yapıştır / sıfırla (yukarı / aşağı yok: kartların sırası sabit) | var | |
| Dönüşüm ⋮: konum / dönüş / ölçek / dünya dönüşümü kopyala ve yapıştır, özelliği sıfırla | konum / dönüş kopyala, yapıştır; dönüşü sıfırla; zemine indir | var | |
| Fizik gövdesi: kütle, doğrusal / açısal sönüm, kütle merkezi ve eylemsizlik otomatik ya da elle, yerçekimi, kinematik, ara değerleme, çarpışma algılama, konum / dönüş kilitleri (X/Y/Z) | kütle, sabit, kinematik (kendi hızı ve dönüşü, önündekini iter, uyuyanı uyandırır; betikte IsKinematic), kütle merkezi ve eylemsizlik otomatik ya da elle (şekil yerinde kalır), doğrusal / açısal sönüm, konum / dönüş kilitleri (Gelişmiş fizik); çarpışma algılama sürekli (CCD); ara değerleme (yok / ara değerle / öngör, yalnız görüntü) | var | |
| Çarpışma şekilleri: kutu, küre, kapsül, ağ, tekerlek, arazi; tetik | çarpışma şekilleri; Tetik bölgesi bileşeni (giriş / çıkış olayları, içindekiler, taşıyıcıyla gider) | var | |
| Eklemler: menteşe, sabit, yay, karakter, yapılandırılabilir; sınırlar, yaylar, kırılma kuvveti ve torku | menteşe, kızak, sabit, yay ve sönüm, rulman; sınırlar, kırılma kuvveti ve torku (denetçide eklem başına); karakter (burulma aralığı, elips salınım konisi) ve yapılandırılabilir (altı eksen kilitli / sınırlı / serbest, doğrusal sınır, kayma ve dönme sürücüleri) | var | |
| Kısıtlar: hedefe bak, üst nesne, konum, dönüş, ölçek | Kısıtlar bileşenleri: hedefe bak (bakan eksen, yan yatmaz), konum (izlenen eksenler, uzaklık), dönüş (açı farkı), üst nesne; kaynak seçilince fark korunur, takılı parçalar birlikte gelir; düzenlerken tutar, çalışırken fizik yürütür; ölçek yok (boy gerçek boydur) | var | |
| Sabit kuvvet | Sabit kuvvet bileşeni: kuvvet ve tork, dünya ya da kendi eksenlerinde; açılıp kapanır, kopyalanır | var | |
| Etiket, katman (çarpışma katmanları), statik | adın altında Etiket ve Katman; katman ekle, çarpışma matrisi (fizikte maske); Sabit = statik | var | |

## PLC ve HMI (OpenPLC Editor 4.4, FUXA 1.3)

27 Kasım 2026'da incelendi: OpenPLC Editor'ün resmi belgeleri (çalışma alanı, konsol, hata ayıklayıcı; uygulamanın kendisi ekran denetimi izni verilmediği için açılmadı, indirilen kopya silindi) ve FUXA'nın resmi belgeleri ile düzenleyici kayıtları (FUXA'nın taşınabilir sürümü yok: Node.js sunucusu).

### PLC çalışma alanı (OpenPLC Editor)

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Etkinlik çubuğu: gezgin, kaynak denetimi, arama, araç kutusu, derle, çalıştır, hata ayıklayıcı | PLC'nin denetçideki kartı (dil, program), Merdiven penceresi; derleme yazarken, çalıştırma dünyayla | kısmi | 2 |
| Proje ağacı: fonksiyonlar, fonksiyon blokları, programlar, veri tipleri, kaynak (global değişkenler, görevler, örnekler), aygıtlar, sunucular | tek program (ST ya da merdiven), değişkenler VAR … END_VAR; Modbus ve OPC UA sunucusu PLC'nin ayarlarında | kısmi | 2 |
| Kütüphane kataloğu: blokları gövdeye sürükle | merdivende TON, CTU, karşılaştırma blokları hücre olarak | kısmi | 2 |
| POU'nun üstünde değişken tablosu, tablo ↔ VAR metni geçişi | Merdiven penceresinin solunda VAR metni | kısmi | 2 |
| Dil başına araç kutusu (LD: blok, bobin, kontak, sil) | Merdiven penceresinin araç düğmeleri (kontak, bobin, S/R, kenar, TON, CTU, karşılaştırma, bağ) | var | |
| Konsol: derleme adımları, düzey süzgeci, arama, dışa aktarma, hataya tıklayıp satıra gitme | derleme hataları basamak / satır numarasıyla; olaylar günlüğü | kısmi | 3 |
| Hata ayıklayıcı: canlı değişkenler zaman grafiğinde | merdivende enerji geçen kontak ve bobinler canlı; değişkenler render'ın zaman çizelgesinde ve grafiklerinde | kısmi | 2 |

### HMI tasarımcısı (FUXA)

| Araç | Bizde | Durum | Öncelik |
| --- | --- | --- | --- |
| Görünümler listesi (birden çok ekran, başlangıç görünümü) | tek panel | yok | 3 |
| Palet bölümleri: Genel (seç, çizgi, dikdörtgen, daire, metin, resim), Kontroller (değer, giriş, düğme, seçim, anahtar, gösterge, grafik, kaydırıcı), Şekiller, Süreç (pompa, vana, tank, motor), Animasyon | HMI tasarımcısının paleti: göstergeler (lamba, sayı, çubuk, kadran, trend), kontroller (düğme, anahtar, ayar değeri, motor), alarm listesi, yazı | var | |
| Cetvelli tuval, ızgara, yakınlaştırma, seç / taşı / boyutlandır | panel tuvali: ızgaraya yakalama, sürükle-taşı, köşe tutamaçlarıyla boyut, oklarla kaydır, Sil, Ctrl+D çoğalt | var | |
| Sağda katlanır özellikler: konum ve boyut, hizalama, çizgi, etkileşim | sağda: konum ve boyut, etiket, bağlama (PLC ve değişken listesi), aralık ve birim, trendin serileri ve süresi, motorun rolleri | var | |
| Çift tıkla bağlama penceresi: değer, birim, biçim; eylemler; yetki | özellikler panelinde bağlama; yetki ve eylemler yok | kısmi | 3 |
| Alarmlar: etiket başına HH / H / L / mesaj düzeyleri, etkin ve geçmiş liste, alarm başına eylem | alarm tanımları (PLC değişkeni, düzey, koşul, eşik, metin); etkin liste, onaylama, geçmiş; panelde alarm şeridi | var | |
| Trend: çizgi grafikler, makine durumu şeritleri, kayıt | trend göstergesi (dört seriye kadar, kayan pencere) | kısmi | 2 |
| Düzen ayarları: başlangıç görünümü, yakınlaştırma, gezinme menüsü, başlıkta alarm bildirimi | panel boyutu ön ayarları; başlıkta etkin alarm sayısı | kısmi | 3 |

## Karmaşıklığı önleme (VS Code, Blender 5.3, KiCad 10)

29 Kasım 2026'da incelendi. Uygulamalar senin ayarlarına dokunmadan açıldı: VS Code taşınabilir kopya (kendi `data` klasörü), Blender `--factory-startup` ve geçici `BLENDER_USER_CONFIG`, KiCad geçici `KICAD_CONFIG_HOME`; iş bitince kapatılıp kopyalar silindi. Soru: yeni kullanıcıya her şeyi birden göstermeden nasıl yol gösteriyorlar?

| Kalıp | Nerede | Bizde | Durum | Öncelik |
| --- | --- | --- | --- | --- |
| İlk açılışta hızlı kurulum: yalnız her şeyi değiştiren birkaç seçim (dil, tema, tuş haritası, fare seçimi; KiCad'de önceki sürümün ayarlarını alma, kütüphaneler, güncelleme ve gizlilik), sonra her zaman Tercihler'den | Blender açılış ekranı, KiCad ilk açılış sihirbazı | ilk açılışta yalnız rehber teklifi; dil ve tema Ayarlar'ın içinde | kısmi | 1 |
| Adım adım rehber listesi: her adımda başlık, bir satır açıklama, tek ana eylem düğmesi ve kısayol ipucu; eylem yapılınca adım kendiliğinden işaretlenir, "Bitti say" ve "Sonraki bölüm" | VS Code Walkthroughs | ilk robot rehberi ve öğrenme yolu (adım kartı, sırayla) | var | 2 |
| Ayarlarda arama, kategori ağacı ve en başta "sık kullanılanlar" | VS Code Ayarlar (Commonly Used) | arama ve kategoriler var; sık kullanılanlar yok | kısmi | 1 |
| Değiştirilmiş ayarların işareti ve yalnız onları gösteren süzgeç | VS Code (@modified, "Modified elsewhere") | yok | yok | 1 |
| Komut aramasında komutun menü yolu ve kısayolu: arama, komutun nerede durduğunu da öğretir | Blender F3 ("Add (Shift A) ▸ Curve ▸ Bézier") | komut paletinde grup, başlık, açıklama ve kısayol | var | — |
| Son kullanılan komutlar paletin başında | VS Code komut paleti (recently used) | sorgusuz palet önce öndeki sayfanın komutlarını gösterir; son kullanılanlar yok | yok | 1 |
| Kullanıcının kendi kısa menüsü: herhangi bir düğmeye sağ tıklayıp eklenir, tek tuşla açılır; boşken nasıl doldurulacağını söyler | Blender Quick Favorites (Q) | yok | yok | 1 |
| Görev başına çalışma alanları (Layout, Modeling, Shading…) | Blender sekmeleri | çalışma alanı profilleri | var | — |
| Araç başlatıcı listesi: her araç simge, başlık ve bir satır ne yaptığıyla | KiCad proje yöneticisi | başlangıç sayfası ve sol çubuk | var | — |
| Boş durumlar ne yapılacağını söyler (boş favoriler: "butonlara sağ tıklayıp ekleyin") | Blender, VS Code karşılama görünümleri | boş paneller çoğunlukla açıklamalı | var | — |
| Araç ipucunda ad, ne yaptığı ve kısayolu | Blender araç çubuğu | düğme ipuçları | var | — |
| Arayüz yoğunluğu (sık / rahat) | VS Code Layout Density | arayüz boyutu (ölçek) | kısmi | 3 |

Yapılacaklar (öncelik 1): ilk açılışta dil, tema ve arayüz boyutu soran hızlı kurulum; komut paletinde son kullanılanlar ve favoriler (yıldızla eklenir, sorgusuz paletin başında); Ayarlar'da "Sık kullanılanlar" ve "Değiştirilenler".

## Render ve sonuç görüntüleme (Blender 5.3, ParaView 6.2)

30 Kasım 2026'da incelendi, render penceresinin baştan yapılması (yol haritası `r-arayuz`) için. Blender kurulu kopyadan `--factory-startup` ve geçici `BLENDER_USER_CONFIG` ile, ParaView resmi taşınabilir arşivden `--dr` ile (ayar okumadan ve yazmadan) açıldı; iş bitince kapatıldı. Soru: bir benzetimin sonucunu hesaplatan, oynatan ve inceleten pencere nasıl derli toplu durur?

### Blender: render ayarları, render penceresi, zaman çizelgesi

| Kalıp | Nerede | Bizde | Durum | Öncelik |
| --- | --- | --- | --- | --- |
| Ayarlar katlanabilir panellerde; isteğe bağlı bir yetenek panel başlığındaki onay kutusuyla açılır (Raytracing, Simplify, Motion Blur, Freestyle), ayrıntısı panelin içinde; paneller tutamaçla sıralanır | Özellikler → Render | sol sütunda alt alta uzun bir onay kutusu listesi, her analizin ayarı kendi satırında | yok | 1 |
| Ayarın yanında zaman bütçesi: "Time Limit" | Render → Sampling | yok (süre, doğruluk ve analizlerden çıkar, tahmini gösterilmez) | yok | 1 |
| Sayı alanı hem sürüklenir hem yazılır | her sayı alanı | `SliderInput` var, render penceresi düz metin kutuları kullanıyor | kısmi | 2 |
| Render ayrı bir pencerede; üstte tek satırlık durum şeridi: "Frame:1 \| Time:00:03.54 \| Mem:92M, Peak:153M" (sürerken kalan süre) | F12, Render penceresi | görünümün üstünde beş satırlık metin bloğu (renk açıklaması, en zorlanan parça, kuvvetler, hava) | yok | 1 |
| Sonuç yuvaları (Slot 1…8): aynı sahnenin farklı render'ları yan yana tutulur, aralarında geçilir | Render Result → Slot | kaydedip açma var; aynı pencerede karşılaştırma yok | yok | 2 |
| Görüntüdeki bir noktanın değeri: "Sample" aracıyla tıklanan pikselin değerleri | Görüntü düzenleyici araç çubuğu | gerilmenin en büyüğü yazılır; tıklanan noktanın değeri okunmaz | yok | 2 |
| Görünümün geçişleri (pass) ve katmanları bir seçiciden | Render Result → View Layer / Pass | renk kipi seçicisi (gerilme, sıcaklık, basınç…) | var | — |
| Oynatma düğmeleri ortada bir simge kümesi: başa, önceki anahtar, geri oynat, oynat, sonraki anahtar, sona; yanında geçerli kare alanı, sağda başlangıç ve bitiş | Zaman çizelgesi başlığı | ▶ düğmesi, ayrı "×0.5" seçicisi, "t = … / … s" yazısı, kaydırıcı, ayrı zaman kutusu, renk kipi seçicisi ve üç onay kutusu tek satırda | kısmi | 1 |
| Oynatma seçenekleri bir açılır panelde: senkron (her kare / kare atla), aralıkla sınırla, geçerli kareyi izle, döngü, alt kareler | Zaman çizelgesi → Playback | hız seçicisi ve kamera takibi şeritte; döngü yok | kısmi | 1 |
| Cetvelde oynatma imleci karenin numarasını taşır; işaretler (marker) cetvelin üstünde | Zaman çizelgesi | ayrı zaman kutusu; olaylar zaman çizelgesi sekmesinde | kısmi | 2 |
| Görünüm kaplamaları tek bir simge ve açılır panel (Overlays): gruplu onay kutuları; gölgelendirme kipleri dört simge | 3B görünüm başlığı | kuvvet, hava, takip onay kutuları oynatma şeridinde | yok | 1 |
| Çalışma alanı "Rendering": görüntü, ayarlar ve zaman çizelgesi işe göre dizilmiş | üst sekmeler | render ayrı pencere, ortak panel sisteminin dışında | yok | 2 |

### ParaView: sonucu inceleme, renk ölçeği, akış, grafik, zaman

İncelenen veri ParaView'in kendi örneği `disk_out_ref.ex2` (hız alanı, sıcaklık ve basınçlı bir akış benzetimi).

| Kalıp | Nerede | Bizde | Durum | Öncelik |
| --- | --- | --- | --- | --- |
| Özellik paneli: arama kutusu, gelişmiş ayarları açan dişli, bekleyen değişikliği yeşille gösteren "Apply" | Properties | render ayarları her zaman açık, arama yok | yok | 2 |
| Renk ölçeği düzenleyicisi: hazır ölçekler, kendiliğinden güncelleme kipi ("Apply'da büyüt", "her adımda", "sıkıştır", "asla"), logaritmik eşleme, renk uzayı, NaN rengi, ayrık bantlar (tablo değeri sayısı), ölçeğin arkasında verinin histogramı | View → Color Map Editor | ölçek kipi seçicisi (render'ın en yükseği / kare / sabit) ve birim; histogram, log, bantlar yok | kısmi | 1 |
| Renk araç çubuğu: lejantı aç/kapat, ölçeği düzenle, veri aralığına / özel aralığa / bütün zaman adımlarına / görünen aralığa ölçekle | Renk araç çubuğu | ölçek kipi seçicisi lejantın altında | kısmi | 2 |
| Lejant görünümün kenarında ince bir çubuk, adı yanında dikey, birkaç işaret; görünümün üstünde metin yok | 3B görünüm | sağ üstte lejant ve iki seçici; sol üstte beş satır metin | kısmi | 1 |
| Akım çizgileri (Stream Tracer): vektör alanı, yön (ileri/geri/ikisi), tümleyici, en uzun çizgi; tohum çizgisi ya da nokta bulutu, görünümde sürüklenen tutamaç ve sayı alanları birlikte; çizgiler bir büyüklüğe göre renkli | Filters → Stream Tracer | hava akışı ok ve duman parçacığı yığını | yok | 1 |
| Kesit (Slice): düzlem tutamacı, normali X/Y/Z ya da kameraya çeviren tek tık, veri sınırlarına sıfırlama, kaydırma | Filters → Slice | yok | yok | 1 |
| Çizgi boyunca grafik (Plot Over Line): görünüm kendiliğinden ikiye bölünür, 3B'deki ölçüm çizgisi grafiği sürer; grafikte bütün serilerin lejantı, seri listesinde görünürlük, ad ve renk | Filters → Plot Over Line | Grafikler sekmesi kanal seçip çizer; 3B'den çizgi boyunca değer yok | yok | 2 |
| Görünüm düzeni: her görünümün başlığında yatay/dikey böl, büyüt, kapat; görünümler kamerayı paylaşabilir | Layout | tek görünüm, sekmeler altta | yok | 2 |
| Karşılaştırmalı görünüm: aynı sahne bir parametrenin değerleriyle ızgarada | View → Comparative View Inspector | belirsizlik bandı grafiklerde gölge | kısmi | 3 |
| Oynatma: ilk, önceki, geri oynat, oynat, sonraki, son, döngü; "Time:" zaman adımlarına oturan seçici, adım sayacı ve "max is N" | VCR araç çubuğu | ▶, hız, kaydırıcı, zaman kutusu | kısmi | 1 |
| Zaman yöneticisi: zaman adımları ve izler tek çizelgede | View → Time Manager | birleşik zaman çizelgesi sekmesi | var | — |

### Render penceresi için kararlar

1. **Düzen (`r-arayuz`):** solda üç katlanır grup, *Kayıt* (süre, doğruluk, kare hızı), *Analizler* (gerilme, akış, ısı, modal; her biri başlığındaki kutuyla açılır, ayrıntısı içinde, tahmini maliyetiyle) ve *Doğrulama* (zaman adımı, adım sırası, ağ, belirsizlik). En altta toplam tahmini süre ve tek birincil düğme. Ortada görünüm: kaplamalar tek bir simge ve açılır panel, renk kipi bir seçici, lejant kenarda ince; görünümün üstündeki metin bloğu kalkar, yerine render sürerken ve bitince tek satırlık durum şeridi ("0,40 s · 81 kare · 481 kanal · 77 s"). Altta oynatma kümesi (başa, önceki kare, oynat, sonraki kare, sona, döngü), zaman alanı, hız ve takip bir açılır panelde; sekmeler onun altında.
2. **Akış (`r-akiskan`):** hava ve sıvı için akım çizgileri ve parçacık izleri, tohum çizgisi görünümde sürüklenir; seçilen düzlemde kesit renk haritası. Ok yığını bir seçenek olarak kalır.
3. **Alanlar (`r-alanlar`):** renk ölçeği düzenleyicisi (kendiliğinden güncelleme kipi, log, bantlar, histogram, hazır ölçekler).
4. **Grafikler (`r-grafikler`):** 3B'de bir çizgi boyunca değer ve grafik görünümün yanında; imleçle ölçüm, sonuç yuvalarıyla karşılaştırma.
5. **Değer okuma:** görünümde tıklanan noktanın değeri (gerilme, sıcaklık, hız).

## Sıra

Öncelik 1 olanlar şu gruplar hâlinde yapılır:

1. **PCB:**
   - Üst çubuk eylemleri: bul; yakınlaştırma düğmeleri; döndür, çevir, aynala, kilitle.
   - Yol seçenek çubuğu: genişlik ve via listesi.
   - Yasak bölge: DRC, yönlendirici ve dolgu ona uyar.
   - Fark çifti yolu.
2. **Şema:** metin ve metin kutusu (sayfa notları).
3. **Parça:** radyüs, kabuk, delik sihirbazı, kesit görünümü.
4. **Montaj:** çakışma algılama, boşluk doğrulama, patlatılmış görünüm.

Sonra öncelik 2 ve 3. Her grup bitince bu tablo güncellenir.

Durum: öncelik 1'in ilk grupları bitti (PCB, Şema, Parça, Montaj). Unity incelemesinden çıkan öncelik 1'lerden ızgara ve yakalama penceresi, sahne ağacının sağ tık menüsü, etkin / devre dışı, bileşenli Denetçi, Bileşen ekle, bileşen ve dönüşüm menüleri, fizik gövdesinin sönüm ve kilitleri bitti; çoklu seçim ve boş nesneler de geldi; boş nesneler, bileşen kartının ? yardımı ve sahnede dikdörtgenle seçim de geldi; bileşeni aç / kapa da geldi. PLC ve HMI incelemesinden HMI tasarımcısı (palet, ızgaralı panel, özellikler, alarmlar) geldi; sırada PLC çalışma alanı (proje ağacı, kütüphane kataloğu, değişken tablosu, canlı izleme grafiği) var.
