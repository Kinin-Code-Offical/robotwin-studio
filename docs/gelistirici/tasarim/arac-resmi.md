# Araç resimde kendisi gibi

*26 Aralık 2026 · [arac-resmi]*

## Bugün

Bir araç projesi API'den çizilince (`render.frame`, gerçekçi `render.record`, yapay zekâ aracının resmi) çarpışma kabuğu görünüyor: koyu bir kutu, altında bir kızak. Tekerlek, motor, kart, algılayıcı yok. Uygulamadaki araç ise parçalarının kendi modelleriyle duruyor.

Aynı resimde üç yanlış daha var:

- Nesne listesinde aracın adı `vehicle`, resimdeki nesne numaralarında `gövde`. İstemci ikisini eşleyemiyor.
- `hide` araç projesinde hiçbir şeyi gizlemiyor: ışın, gizlenen gövdeyi yine görüyor.
- Yer verilmeyen bir resim aracın içine giriyor; kare koyu bir yüzle doluyor.

## Karar

1. Araç, koşunun parçalarıyla kurulur: güverte ya da aracın kendi modeli, motorlar, tekerlekler, sarhoş teker, algılayıcılar, kartlar, ayaklar üstünde projenin kartı; dört pervanelide kollar, motorlar, ayaklar, pervaneler. Her parça çekirdekteki kendi modelidir; uygulama da aynı modeli çizer.
2. Yerler koşunun yerleridir: araç nerede, tekerlek ve pervane kaç derece dönmüşse resimde de öyledir. Algılayıcının eğimi de görünür.
3. Milinden çıkan tekerlek ve kırılan pervane araçta görünmez. Kopan modül kendi modeliyle, düştüğü yerde durur.
4. Ekranı olan modül o an gösterdiğini gösterir; dünyadaki parçalarla aynı yoldan.
5. Adlar tektir: resimde, gizlemede ve nesne listesinde `vehicle`, `link:<ad>`, `movable:<sıra>`. Arenanın duvarı `wall…`, engeli `obstacle…`.
6. Yer verilmeyen resim aracı bütünüyle içine alır.
7. Maske resmin üstüne oturur: `style: "real"` istenen derinlik, sınıf, nesne, nokta ve yön resmi gerçekçi resimdeki şekilleri verir; saydam arka plan da onları kullanır. İstenmezse bu resimler dünyada olduğu gibi gövdeleri gösterir.
8. `render.pick` pikselde resmin gösterdiğini söyler: tekerleğin pikseli aracındır, zeminin değil.
9. `geometry.raycast` aracın arenasında da çalışır.

## Sınırlar

- `render.queue` ve patlatılmış görünüş yalnız dünya çizer; araçta desteklenmez.
- Aracın üstündeki kameranın kendi görüntüsü eskisi gibi düz renklidir ve aracın kendisini göstermez.
- Yanan LED'in ışığı araçta çizilmez; ışık hesabı dünyanındır.
- Kollar düz kutudur ([arac-kollari]).
- Hızlı dönen pervane, o anki yerinde durur gibi çizilir; bulanık bir disk değildir.

## Doğrulama

- Tekerlek, motor, kart ve algılayıcının durduğu yerler resimde doludur; altından bakınca iki tekerlek yere değer.
- Araç yürürken tekerleğin modeli, tekerleğin dönmesi kadar döner.
- `hide: ["vehicle"]` ile araç resimden bütünüyle çıkar; nesne numaralarında adı `vehicle`dır.
- Yer verilmeyen resimde araç karenin içindedir.
- Kopan modül, düştüğü yerde çizilir.
- Saydam arka planlı resimde parçaların kendi renkli pikselleri kesilmez (araçta 1055 pikselin 219'u kesiliyordu).
