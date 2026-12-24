# Hava, kuvvet alanları, davranışlar ve betikler API'den

24 Aralık 2026. Dünyanın havasının, kuvvet alanlarının, davranışlarının ve C# betiklerinin pencere açmadan kurulması,
çalışması ve ne yaptıklarının okunması için koddan önceki tasarım.

Çekirdek: `Sdk/WorldSdkSettings.cs` (dünyada saklananlar), `Sdk/WorldSdkRuntime.cs` (koşu), `Sdk/Scripting/` (derleme ve ayrı
süreç), `Automation/` altında `ApiSession`'ın yeni bir parçası.

## Bugün

- Rüzgâr, türbülans, hava sürüklemesi, kuvvet alanları, davranışlar ve betikler yalnız uygulamanın penceresinde kurulur.
  API'de bunlardan yalnız odanın nemi var.
- API ile açılan bir dünyanın betikleri hiç derlenmez. Davranışları çalışmaz ve bunu hiçbir olay söylemez: kodu olmayan
  davranış olayları penceresiz koşuda kimseye verilmez.
- Aynı nedenle yanlış yazılmış bir ifade, üç hatadan sonra kapatılan bir davranış ve betiğin kendi günlüğü de görünmez.

## Karar

1. **Beş düzenleme.** `world.edit` şunları alır; kimlik verilirse var olanı değiştirir, `remove: true` çıkarır:
   `air` (rüzgâr, basınç, yükseklik, nem, sürükleme, kaldırma, tohum), `object_air` (bir parçanın sürükleme katsayısı, alanı,
   hacmi), `field` (hazır alanlar, ifade ya da bir eklentinin alanı), `behavior` (hazır davranış, ifade, eklenti ya da betik)
   ve `script` (C# kaynağı; `source` ya da çalışma klasöründeki bir `path`). Hepsi geri alınır, `dry_run` ile denenir ve
   `world.save` ile dosyaya girer.
2. **Yazım denetimi düzenlemede.** İfade o anda ayrıştırılır; hatası satır ve sütunuyla geri döner. Bilinmeyen tür, parametre
   ya da nesne adı en yakın adla birlikte reddedilir. Bugün bunlar ancak koşu başlayınca anlaşılıyor.
3. **İki okuma.** `behavior.types` kullanılabilecek türleri parametreleri, birimleri ve sınırlarıyla verir. `world.behaviors`
   dünyadakileri verir: çalışıyor mu, kaç hata, son hata, adım başına süre, yayımladığı değerler, havanın yoğunluğu.
4. **Olaylar API'ye gelir**, İngilizce metni ve koduyla: `behavior_failed` (hata; kapatıldıysa söyler), `behavior_unknown`
   (türü bulunamadı ya da eklentisi etkin değil), `behavior_slow`, `script_log`, `script_not_built` (dosya, satır, derleyicinin
   sözü), `script_not_allowed`. Uygulamanın Betikler paneli kendi günlüğünü eskisi gibi alır.
5. **Betikler yalnız sunucu izin verirse ve her zaman ayrı süreçte çalışır.** Sunucu `--scripts` ile başlatılmadıysa dünya
   yine açılır, betikli davranışlar durur ve `script_not_allowed` nedenini söyler. Gerekçe: ayrı süreç kullanıcının
   dosyalarına yazamaz ama okuyabilir ve ağa çıkabilir; oysa çalışma klasörü API'nin klasör dışını okumayacağına söz verir.
   Bu sözden vazgeçmek istemcinin değil, sunucuyu başlatanın kararıdır. `isolate_scripts: false` API'de betiği içeri almaz.
6. **Her oturumun türleri kendinindir.** İki oturum aynı adı taşıyan farklı betikler açabilir. Oturumun tür listesi ortak
   listenin (hazır türler, eklentiler) üstüne kendi betiklerini koyar; dünya değişince eskisi bellekten çıkar.
7. **Derleme dünya açılırken yapılır** ve içeriğe göre saklanır: ilk seferinde birkaç saniye, sonra hemen. `script.build`
   dünyayı çalıştırmadan derler, türleri ve bulguları (dosya, satır, sütun, kod) verir. Derlenmeyen betik dünyayı
   açılmaktan alıkoymaz.
8. **Betiğin kendi devre parçaları** API'de eklenmez: devre çözücüsünün içinde çalışacak kod taşırlar.

## Sınırlar

- Derlemek için bilgisayarda .NET SDK gerekir; yoksa `script_not_built` bunu söyler. İfadeler ve hazır davranışlar SDK istemez.
- FMU olarak dışa aktarılan dünya ifadelerini ve hazır davranışlarını taşır, betiklerini taşımaz; aktarma bunu uyarı olarak söyler.
- Bir betiğin sonsuz döngüsü o dünyanın bütün betiklerini durdurur: hepsi tek süreçtedir.

## Doğrulama

- Düzgün alan altındaki cisim F/m ivmesiyle, sabit rüzgârdaki cisim kapalı formdaki sınır hızına gider.
- API ile kurulan dünya ile aynı ayarları elle yazılmış dünya bit bit aynı hareketi verir.
- Betikli bir dünya API'de, aynı betiğin uygulama içinde verdiği hareketi bit bit verir.
- `--scripts` verilmeden hiçbir betik süreci başlamaz, derleyici çağrılmaz.
- Aynı tür adını taşıyan iki betik, iki oturumda aynı anda kendi hareketini verir.
- Yanlış ifade, yanlış tür ve yanlış parametre adının her biri düzenlemede, yeriyle geri döner.
