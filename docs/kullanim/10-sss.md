# 10. Sık sorulan sorular

## Kurulum ve açılış

**Uygulama açılmıyor veya .NET istiyor.**
Hafif kurulum bilgisayardaki .NET 10 Masaüstü Çalışma Zamanı'nı kullanır. Kurulum dosyasını yeniden çalıştırıp **Tam**'ı seçin (ya da **Özel** ile **.NET 10 çalışma zamanı** bileşenini ekleyin): uygulama o zaman kendi kopyasını taşır. Ya da Microsoft'un sitesinden ".NET 10 Desktop Runtime (x64)" kurun.

**Windows kurulum dosyası için uyarı veriyor.**
Dosyayı projenin GitHub Sürümler sayfasından indirdiğinizden emin olun, sonra **Ek bilgi → Yine de çalıştır** seçin.

**Uygulamayı USB bellekten çalıştırabilir miyim?**
Evet. Kurulum dosyasının "kurulum biçimi" sayfasında **Taşınabilir**'i ve bellekteki bir klasörü seçin (ya da `RobotWinStudio-Setup-<sürüm>.exe /S /PORTABLE /D=E:\RobotWin` çalıştırın); yalnızca dosyalar yazılır, kısayol ve kayıt defteri girdisi oluşturulmaz. Sürümdeki `-win-x64-portable.zip` aynı klasörün açılmaya hazır hâlidir.

**Arayüz çok küçük / çok büyük.**
**Görünüm → Arayüz ölçeği** varsayılan olarak **Otomatik**tir: arayüz ekranla orantılı ölçeklenir. Daha büyük ya da küçük isterseniz %75–%150 arasında sabit bir ölçek seçin.

**Arayüz İngilizce olabilir mi?**
Evet: varsayılan dil İngilizcedir, Türkçe de arayüzün kendi dilidir. Dili kurulumun ilk sayfasında ya da **Ayarlar → Genel → Dil**'de seçin (uygulama yeniden açılınca her yerde geçerli olur). Başka bir dil için İngilizce paketi (`Lang/en.json`) örnek alıp kendi paketinizi `%APPDATA%\RobotWin\lang` klasörüne koyabilirsiniz. Belgeler Türkçe ve İngilizce eksiksiz ayrı ayrıdır.

**Başka bir bilgisayardan gelen proje açılınca "bu bilgisayarda … eksik var" diyor.**
Proje, bu bilgisayarda olmayan bir şeye ihtiyaç duyuyor: kodunu derleyecek Arduino derleyicisi (hafif kurulumda yoktur), ESP32 kodu için Visual Studio C++ araçları, kodun `#include` ettiği bir Arduino kütüphanesi ya da başka bir kütüphaneden gelen bir parçanın tanımı. **Göster** (ya da **Dosya → Projeyi denetle…**) her eksiği ve onu gideren adımı listeler: derleyiciyi kurulumun bileşeni olarak ekleme, kütüphaneyi tek tıkla kurma, parçayı Kütüphane sayfasından içe aktarma. Son derlemesiyle çalışabilen bir Uno kodu yalnız not olarak geçer.

![Proje denetimi](../images/project-check.png)

**Proje denetimi "şema, PCB ve montaj arasında … tutarsızlık var" diyor.**
Şema, kartı ya da montajı geride bırakmış. Kart yerleşimden bir şey götürecek bir değişikliği bekliyorsa PCB sayfası onu uygulamadan önce sorar (**PCB sayfası** düğmesi oraya götürür). Montaj açılınca projesine göre güncellenir; denetim neyin değişeceğini önceden söyler (eklenecek ve kaldırılacak parçalar, hangileri) ve **Montajı güncelle** bunu hemen yapar. Montajın izlediği proje dosyası taşınmış ya da silinmişse onu da söyler.

![Montaj güncel değil](../images/project-check-montaj.png)

**Bir dosyanın önceki hâline nasıl dönerim?**
**Dosya → Önceki sürümler…** açık belgenin yedek klasöründeki kopyalarını en yenisi üstte listeler: birkaç dakikada bir alınan otomatik kayıtlar ve her kaydetmeden önceki hâli. **Kopya olarak aç** o sürümü yanında yeni bir sekmede açar (karşılaştırmak ya da bir parçayı almak için), **Geri yükle** dosyayı o sürüme döndürür; şu anki hâli de önceki sürüm olarak saklandığından bu adım da aynı yoldan geri alınabilir. Kaç kopya tutulacağı ve klasörün boyutu **Ayarlar → Kaydetme ve yedekleme**'dedir.

![Önceki sürümler](../images/versions.png)

**Karşılaştır** o sürümü dosyanın kaydedilmiş hâliyle yan yana gösterir. Üstte değişenler projenin sözleriyle durur: eklenen ya da çıkarılan parçalar, değişen değerler, hatların pinleri, kartların kodu; dünyada nesneler ve kablolar. Altta iki sürümün şeması yan yana çizilir: çıkarılan solda kırmızı ve −, eklenen sağda yeşil ve +, değişen ikisinde de sarı ve ~ ile işaretlidir. Fare tekerleği ikisini birlikte yakınlaştırır, sürüklemek ikisini birlikte kaydırır; klavyede oklar, + ve −, Home aynısını yapar. Devrenin birden çok sayfası varsa sayfa üstteki listeden seçilir. **Metin** sekmesinde (dünyada yalnız o vardır) projenin kararlı metni iki sütundadır: eski solda, değişen satır eskisinin yanında, aynı kalan kısımlar her değişikliğin çevresinde üçer satıra katlanır. Bu, git'in aşağıdaki textconv sürücüsüyle gösterdiği metnin aynısıdır.

![Sürüm karşılaştırması: bir motor kablolarıyla çıkarılmış, yerine bir servo gelmiş, pilin kapasitesi değişmiş](../images/versions-compare.png)

## Kod ve derleme

**"arduino-cli bulunamadı" diyor.**
Bir terminalde `winget install ArduinoSA.CLI` ve ardından `arduino-cli core install arduino:avr` çalıştırın, sonra uygulamayı yeniden başlatın. Hâlâ bulamazsa **Ayarlar → Derleyiciler → arduino-cli yolu** alanına `arduino-cli.exe`'nin yolunu girin.

**"… bulunamadı (kütüphane kurulu değil)" diyor.**
Kodunuzun kullandığı Arduino kütüphanesi kurulu değil. Örneğin: `arduino-cli lib install "Adafruit SSD1306"`.

**ESP32 kodu derlenmiyor: "MSVC (vcvars64.bat) bulunamadı".**
Visual Studio 2022 veya Build Tools'u **"C++ ile masaüstü geliştirme"** iş yüküyle kurun. Farklı bir yere kurduysanız **Ayarlar → Derleyiciler → vcvars64.bat yolu** alanını doldurun.

**ESP32'nin ilk derlemesi çok uzun sürdü.**
Normal. İlk derlemede ESP32 donanım katmanı da derlenir ve önbelleğe alınır; sonraki derlemeler hızlıdır.

**ESP32 kodum İnternet'e bağlanamıyor.**
Wi-Fi yalnızca dünyanın içinde, kartlar arasında simüle edilir; gerçek İnternet bağlantısı yoktur.

**SPI ekranım / sensörüm çalışmıyor.**
SPI şu anda desteklenmiyor (yalnızca boş bir taklit var). I²C modüllerini kullanın: SSD1306 OLED, 16×2 / 20×4 LCD (PCF8574), MPU-6050.

## Simülasyon

**Bir parça yandı, devre artık çalışmıyor.**
Simülasyon gerçek hayattaki gibi parça hasarı hesaplar. **Arıza tespiti → Neden?** ile sebebini görün, devreyi düzeltin ve **Hasarlı parçaları onar**'a basın. Hasarı kapatmak isterseniz **Simülasyon → Parça hasarı (yanma, sigorta)** seçeneğini kapatın.

**Durum çubuğunda "gerçek zamanın %…'i" yazıyor.**
Bilgisayar simülasyona gerçek zamanda yetişemiyor. Hızı düşürün, **Ayarlar → Görünüm ve tema → 3B görünüm**'de kaliteyi düşürün veya kullanmadığınız sekmeleri kapatın. Sonuçlar yine doğrudur, yalnızca daha yavaş ilerler.

Neyin yavaşlattığını görmek için **Görünüm → Performans göstergesi**'ni (Ctrl+Alt+P) açın. Dünya çalışırken her çözücünün (devre, kart yazılımı, katı cisimler, sıvılar, kablolar, ısı…) simülasyon saniyesi başına kaç milisaniye harcadığı ve payı listelenir. Toplam bini geçerse dünya gerçek zamana yetişemez. Örneğin su bardağında payın çoğu sıvınındır; sıvının parçacık aralığını büyütmek onu hızlandırır.

**3B görünüm siyah kalıyor, titriyor ya da bozuk çiziliyor.**
3B görünümleri (dünya, oyun görünümü, modelleyici, kartın 3B görünümü, parça önizlemeleri) RobotWin'in kendi çizicisi ekran kartında çizer: gerçekçi malzemeler, güneşin yumuşak gölgesi, lambalar ve LED'ler piksel piksel aydınlatılır. Ekran kartı ya da sürücüsü sorun çıkarırsa **Ayarlar → Görünüm ve tema → 3B çizici → WPF** ile eski çizime dönün. Ekran kartı hiç kullanılamıyorsa uygulama kendiliğinden WPF'ye döner ve durum çubuğunda söyler.

**Dünyadaki kartım hiçbir şey yapmıyor.**
**Olaylar** sekmesinde "Yüklü yazılım yok (kart boşta)" yazıyorsa kartın kodu yoktur: kartı seçip araç çubuğundaki **Kod** düğmesiyle kod yazın. Ayrıca kartın beslendiğinden emin olun (pil kablosu veya **USB'yi tak**).

**İki kart arasındaki sinyal çalışmıyor.**
Dünyadaki kartlar, kabloyla bağlanana kadar elektriksel olarak ayrıdır. Sinyal kablosunun yanında GND'leri de birbirine bağlayın.

**Kablo "YANDI" oldu.**
Kablodan geçen akım kesitinin taşıyabileceğinden fazlaydı. Daha kalın bir kablo seçin (daha küçük AWG) veya akımı sınırlayın.

**Dünyada nesneyi sürükleyemiyorum.**
Nesneler yalnızca simülasyon dururken taşınabilir. **Durdur ve başa dön** (Shift+F5) ile durdurun.

**Kumandam görünmüyor.**
Kumandayı seçip **Kumandaları yeniden tara**'ya basın. Gerçek kumanda yoksa **Sanal kumandayı aç (fare / klavye)** ya da **Simülasyon › Sanal kumanda** ile ekrandaki kumandayı kullanın. Kumandanın ESP32 ile eşleştiğinden emin olun (**Eşleştirme modu**).

**Bir parça garip çarpışıyor ya da yuvarlanmıyor.**
**Görünüm → Çarpışma şekilleri (dünya)** fiziğin gerçekten kullandığı gövdeyi gösterir: parçanın kendi 3D modelinin dış hattı.

**Ses gelmiyor.**
**Simülasyon → Simülasyon sesleri** açık mı, **Ayarlar → Görünüm ve tema → Efektler ve ses → Ses düzeyi** sıfır mı, kontrol edin.

## Dosyalar

**Kaydetmeyi unuttum, işim gitti mi?**
Uygulama işinizi belirli aralıklarla `Belgeler\RobotWin\Yedekler` klasörüne yedekler. **Başlangıç** sayfasındaki **Otomatik yedekler** listesine veya **Dosya → Otomatik yedekler klasörü**'ne bakın. Aralığı **Ayarlar → Kaydetme ve yedekleme → Otomatik yedek** kartından değiştirebilirsiniz.

**Dosyaya çift tıklayınca uygulama açılmıyor.**
**Ayarlar → Gelişmiş → Dosya türleri → Windows'ta bu uygulamayla aç** düğmesine basın.

**Projemi KiCad'de açabilir miyim?**
Evet. **PCB** sayfasında **KiCad'e aktar** bir KiCad 8 projesi oluşturur. Kart üreticisi için **Üretim** düğmesi Gerber dosyalarını verir. Ayrıntılar: [3. PCB](03-pcb.md).

**3D yazıcıda parça basmak istiyorum.**
Parçayı **Parça** sayfasında yapıp STL olarak dışa aktarın: [5. Parça](05-modelle.md).

**Projem git'te, değişiklikleri ikili dosya olarak görünüyor.**
Proje, dünya ve render dosyaları ZIP'tir. Git'e onları başsız simülatörle metin olarak okumasını, depo başına bir kez
söyleyin:

```bash
git config diff.robotwin.textconv "RobotWin.Headless --textconv"
echo "*.rwproj diff=robotwin" >> .gitattributes
echo "*.rwworld diff=robotwin" >> .gitattributes
```

Artık `git diff` ve `git log -p` değişen satırları gösterir (içindeki her dosya, JSON girintili, kayıt zamanı dışarıda).
`RobotWin.Headless --diff ESKI.rwproj YENI.rwproj` bunu projenin kendi sözleriyle söyler: eklenen ya da adı değişen
parça, değişen değer, bir hattın kazandığı ya da kaybettiği pinler, bir kartın kodunun satırları; bir dünyada taşınan,
değişen, eklenen nesneler ve kablolar. `--json` aynısını liste olarak verir; API'de `project.diff` de verir.

## Hata bildirme

Bir hata bulduysanız **Yardım → Sorun bildir…** ile GitHub'da bir kayıt açın. Mümkünse adımları, ekran görüntüsünü ve `%APPDATA%\RobotWinStudio\crash.log` dosyasını ekleyin (**Ayarlar → Hakkında → Ayar ve günlük klasörünü aç**).

---

[← Önceki: 9. Klavye kısayolları](09-kisayollar.md) · [İçindekiler](README.md)
