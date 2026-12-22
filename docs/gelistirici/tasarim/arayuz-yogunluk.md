# Arayüz yoğunluğu: araçlar seçimin yanında, sekmeler gruplu

22 Aralık 2026 · yol haritası `b19-yogunluk` · [0.15 incelemesi](../INCELEME_0.15.md), "yoğunluk"

## Sorun

Üst çubuk, sol şerit ve alt sekmeler, iş ne olursa olsun hep aynı kalabalıkla duruyor. Seçim yokken döndür, aynala ve sil basılacak bir şey bulamıyor. Yakınlaştırma her sayfada üç ya da dört düğme tutuyor. Devre'nin altında on sekme yan yana.

## Kurallar

1. **Seçime bağlı iş seçimin yanında.** Seçim yokken yok; seçilince seçimin üstünde küçük bir çubuk. Dünya'daki çubuk ile aynı bileşen (`Shell/SelectionBar`), her düzenleyicide bir kez yazılı.
2. **Aynı işin iki düğmesi olmaz.** Başlık çubuğunda, özellikler panelinde ya da başka bir menüde bir tık uzakta duran, üst çubukta durmaz.
3. **Kardeş araçlar tek düğmede.** Köşesi işaretli düğme (`Theme/ToolFlyout`): basılı tutunca ya da sağ tıkla açılır, son kullanılan yüzünde kalır.
4. **Hiçbir komut kaybolmaz.** Çubuktan kalkan her komutun kısayolu, sağ tık menüsünde ya da "…" menüsünde satırı ve komut paletinde adı olur.
5. **Alt panel önce grubunu gösterir.** Kapalıyken yalnız grup adları; açılınca seçili grubun sekmeleri grupların yanında.

## Devre

| Yer | Bugün | Olacak |
| --- | --- | --- |
| Üst çubuk | kütüphane, geri, ileri, döndür, aynala, sil, numaralandır, ERC, bul, dışa aktar, kısayollar · çalıştırma dörtlüsü · katmanlar, yakınlaştır, uzaklaştır, sığdır, özellikler | kütüphane, geri, ileri, numaralandır, ERC, bul, dışa aktar · çalıştırma dörtlüsü · katmanlar, sığdır, özellikler |
| Sol şerit | 12 düğme | seç (silici), kablo (bağlantı noktası, bağlantı yok), etiket, güç, sayfa, çizim (metin de içinde), hat vurgula, ölçü uçları: 8 |
| Seçimin yanında | – | döndür, aynala, çoğalt, sil; telde: hattı vurgula, sil; sonda "…" (sağ tık menüsü) |
| Alt sekmeler | 10 | **Ölçüm**: osiloskop, multimetre, kart pinleri, hatlar · **Analiz**: arıza tespiti, Monte Carlo, frekans cevabı, DC tarama · **Çalışma**: seri monitör, olaylar |

Yakınlaştırma düğmeleri tekerlekte, `+` / `−` tuşlarında ve köşedeki ölçek göstergesinde: gösterge tıklanınca yakınlaştır, uzaklaştır, %100, sığdır ve seçime sığdır açılır.

## PCB

| Yer | Bugün | Olacak |
| --- | --- | --- |
| Üst çubuk, sol | geri, ileri, parça ekle, güncelle, yerleştir, rota, DRC, katman, doldur, damla, 3D | geri, ileri, parça ekle, güncelle, otomatik (yerleştir, rota, doldur, damla), DRC, katman, 3D |
| Üst çubuk, sağ | bul, ızgara, 45°, uzaklaştır, yakınlaştır, seçime sığdır, sığdır, kart ayarları, "…", üretim kuralları, üretim, seçenekleri, özellikler | bul, sığdır, "…", üretim, seçenekleri, özellikler |
| Sol şerit | 11 | seç (silici), yol, alan, hat vurgula, ölç, çizim (yazı ve kart kenarı da içinde), ölçülendirme, delik: 8 |
| Seçimin yanında | – | parçada: döndür, öbür yüze çevir, kilitle, çoğalt, sil; yolda: bütün yolu seç, sil; sonda "…" |

Izgara ve 45° işaretli satırlar olarak "…" menüsünde; ızgaranın adımı zaten özellikler panelinde. Üretim kuralları, üretim düğmesinin seçeneklerinde zaten var.

## Dünya ve Montaj

Seçim çubuğu aynı kalır, ortak bileşene geçer. Üst çubuktan başlık çubuğunda ya da görünümün kendi şeridinde eşi olan düğmeler kalkar (tam ekran, ızgara). Alt sekmeler: **Çalışma**: zaman çizelgesi, olaylar, seri monitör, HMI · **Ölçüm**: kablolar ve ölçümler, sensörler, RF.

## Davranış

- Seçim çubuğu; sürüklerken, kutu çizerken, seç dışında bir araç etkinken ve devre çalışırken görünmez. Seçimin üstünde ortalanır, yer yoksa altına geçer; görünümün kenarından ve araç şeritlerinin üstünden taşmaz. Görünüm kayınca seçimle birlikte gider. Klavyeyle erişilir (Tab), düğmelerinin adı ekran okuyucuda okunur.
- Alt panelde grup düğmesi, grubun en son açılan sekmesini açar. Başka yere taşınan ya da pencereye alınan panel grubundan düşer; boş kalan grup görünmez. Kayıtlı düzen dosyaları değişmez (sekme anahtarları aynı).
- Gruptaki kapalı bir sekmenin haberi (arıza sayısı, olay sayısı) grubun adının yanında bir noktayla görünür.
- Dar pencerede düğmelerin "…" menüsüne inmesi bugünkü gibi kalır.

## Ölçü

Her sayfada, 1600×960'ta ve seçim yokken görünen düğme sayısı `--layout-report` içinde yazılır; denetim, sayfa sınırını aşınca kalır. Hedef: Devre 30 → 20, PCB 39 → 22, Dünya 37 → 30 ve altı, alt sekme (kapalıyken) 10 → 3 ve 7 → 2.
