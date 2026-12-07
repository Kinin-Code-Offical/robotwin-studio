# Kod sayfasında bul ve değiştir

7 Aralık 2026. El ile test turu 4'ün bulgusu (Ana oturum). Arayüz tasarımı; kod kullanıcının onayından sonra.

## Bugün

- Kod düzenleyicide (`Editor/CodeEditor.cs`) arama yok. Ctrl+F'nin düzenleyicide bir karşılığı yok: basılınca hiçbir şey
  açılmaz, ardından yazılan harfler koda girer ve tamamlama listesi açılır.
- Uygulamanın genel Ctrl+F'si yalnızca PCB'de var (**Kartta bul**).
- Düzenleyici, sözdizimi renklerini çizen bir katmanın üstünde saydam yazılı bir `TextBox`. Satır numaraları ve hata
  işaretleri yandaki oluğa çiziliyor.

## Hedef

### Açmak

- **Ctrl+F** bul çubuğunu açar. Seçili bir metin varsa (tek satır) arama kutusuna o gelir.
- **Ctrl+H** aynı çubuğu değiştirme satırıyla açar.
- **F3 / Shift+F3**: sonraki / önceki eşleşme; çubuk kapalıyken de son aramayla çalışır.
- **Esc** çubuğu kapatır, imleç son eşleşmede kalır.
- Kısayollar **Ayarlar › Kısayollar**'da değiştirilebilir (`PageShortcuts.Code`), diğer kod kısayolları gibi.

### Bul çubuğu

- **Yer.** Düzenleyicinin sağ üst köşesinde, kodun üstünde duran ince bir şerit. Kodun kaydırma çubuğunu örtmez.
- **Satırlar.**
  - Arama kutusu; yanında üç anahtar simge: büyük/küçük harf (**Aa**), tam sözcük (**ab**), düzenli ifade (**.\***).
  - Sayaç: **3 / 12**; eşleşme yoksa uyarı renginde **0**.
  - Önceki / sonraki okları ve kapat (×).
  - Değiştirme açıkken ikinci satır: değiştirme kutusu, **Değiştir** ve **Tümünü değiştir** simgeleri.
- Kutularda yer tutucu yazı yok; simgelerin anlamı ipuçlarında.
- **Akış.** Yazdıkça ilk eşleşmeye (imlecin ilerisindeki) gidilir, bütün eşleşmeler vurgulanır. Enter sonraki,
  Shift+Enter önceki eşleşme.

### Vurgu

- Bütün eşleşmeler sözdizimi katmanının altında soluk vurgu renginde dolgulu dikdörtgen; geçerli eşleşme daha koyu.
- Oluğun yanında, kaydırma çubuğu boyunca eşleşmelerin yerleri küçük çizgilerle görünür (uzun bir dosyada nerede
  oldukları).
- Renkler temadan (`B.Accent`, `B.Warning`); her temada okunurluk `contrast_check` ile denetlenir.

### Değiştirme

- **Değiştir** geçerli eşleşmeyi değiştirip sonrakine geçer. **Tümünü değiştir** hepsini tek bir geri alma adımında yapar;
  durum çubuğu kaç tane değiştiğini söyler.
- Düzenli ifadede `$1` gibi grup başvuruları değiştirme metninde çalışır (.NET `Regex`).
- Geçersiz bir düzenli ifade arama kutusunu uyarı rengine boyar ve ipucu nedenini söyler; arama yapılmaz.

### Kapsam

- Açık dosyada arar. Projenin bütün dosyalarında arama (sol ağaçta, dosya ve satır listesiyle) bu tasarımın parçası
  değil; ayrı madde.

## Uygulama

- Yeni dosya Editor/CodeEditor.Find.cs: çubuk, eşleşme listesi, Ctrl+F / Ctrl+H / F3, vurgu dikdörtgenleri `HighlightLayer`'a
  bir ek liste olarak gider.
- Eşleşmeler metin değişince yeniden hesaplanır (yazmayı yavaşlatmamak için 50 ms'de bir, en çok 10 000 eşleşme; fazlası
  sayaçta **10 000+**).
- `Lang/en.json`: yeni dizgeler (ipuçları, durum çubuğu kalıbı).

## Testler

- Çekirdek arama (büyük/küçük harf, tam sözcük, düzenli ifade, grup başvurusu, tümünü değiştirmenin tek geri alma adımı)
  saf bir sınıfta ve birim testleriyle.
- El ile: Türkçe klavyede Ctrl+F, Ctrl+H, F3, Esc; uzun bir çizimde (2000 satır) yazarken gecikme; dört temada okunurluk;
  `layout_check` ile dar pencerede çubuğun sığması.
