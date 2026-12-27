# Bağ paneli: seçim, ara referans ve canlı önizleme

27 Aralık 2026. Montajda iki parçayı ilişkiyle yerleştiren Bağ aracının (H) yeniden tasarımı.

Çekirdek: `Sandbox/SurfaceMap.cs`, `Sandbox/MateReference.cs` (yeni), `Sandbox/WorldMates.cs`, `Automation/ApiSession.Assembly.cs`.
Uygulama: `World/WorldScene.MatePick.cs` (yeni), `Pages/WorldPage.MatePanel.cs`.

## Bugün

- Fare parçanın üstünden geçerken neyin seçileceği görünmez; seçilen yüz de sahnede işaretlenmez.
- Yalnız yüz ve eksen seçilir. Kenar, köşe, delik ağzının merkezi seçilemez.
- Yanlış seçim düzeltilemez: panel kapatılıp iki seçim baştan yapılır.
- Ara referans yoktur: iki yüzün ortası, iki deliğin ortası, iki düzlemin kesişimi için parçaya geometri eklemek gerekir.
- İlişkiler yazı düğmeleridir, her seçimde yerleri değişir. Sonuç ancak Ekle'den sonra görülür.
- Eklenmiş bir ilişkinin yüzü değiştirilemez, silinip yeniden kurulur.

## Karar

1. **Üzerine gelince parlar.** Fare altındaki yüz, silindir yüzeyi, kenar, delik ağzı ya da köşe sahnede çizilir; tıklanınca
   çizilen seçilir. Kenar ve köşe yalnız fareye 7 pikselden yakınsa öne geçer.
2. **Süzgeç.** Otomatik, yüz, kenar, eksen, nokta. Süzgeçte bir tür seçiliyken fare altındaki yüzün o türden en yakın öğesi
   gelir; kenarın tam üstüne gelmek gerekmez.
3. **Seçimler yuvadadır.** Panel araçla birlikte açılır, içinde iki yuva vardır. Yuvaya tıklanınca bir sonraki seçim onun
   yerine geçer. Yuva türünün simgesini, parçanın adını ve ölçüsünü (Ø, uzunluk) gösterir; seçim sahnede numarasıyla durur.
4. **Ara referans.** Yuvanın ara referans düğmesi açıkken aynı parçadan seçilen ikinci öğe ile yuvadaki birleşir:

   | Seçilen iki öğe | Çıkan referans |
   |---|---|
   | iki paralel düzlem | orta düzlem |
   | iki eğik düzlem | kesişim ekseni, açıortay düzlemi |
   | iki paralel eksen | orta eksen, ikisinden geçen düzlem |
   | iki eğik eksen | en yakın noktaları, ikisine dik eksen |
   | eksen ve düzlem | kesişim noktası; paralelse eksenden geçen dik düzlem |
   | iki nokta | orta nokta, noktalardan geçen eksen, orta düzlem |
   | nokta ve eksen | noktadan geçen dik düzlem, paralel eksen |
   | nokta ve düzlem | noktadan geçen paralel düzlem, dik eksen |

   Birden çok sonuç olunca simgeleri yan yana gelir. Parçanın kendi orta düzlemleri, eksenleri ve merkezi aynı düğmenin
   listesindedir.
5. **İlişkiler simgedir, yerleri sabittir.** Seçime uymayan soluk durur. Sınırlı mesafe ve sınırlı açı ayrı düğme değil,
   değerin yanındaki aralık anahtarıdır.
6. **Çakışık** yeni bir ilişkidir: nokta noktada, nokta eksende, nokta ya da eksen düzlemde.
7. **Canlı önizleme.** İki seçim ve ilişki belli olunca parçalar sahnede yerine geçer. Belge değişmez: Ekle tek adım olarak
   yazar, vazgeçince eski yer gösterilir. Çelişen ilişki yuvayı kırmızı yapar ve çeliştiği bağın adını verir.
8. **Araç açık kalır.** Ekle'den sonra yuvalar boşalır, sıradaki bağ kurulur. Esc önce seçimleri bırakır, sonra aracı.
9. **Düzenleme.** Ağaçta ya da parçanın ilişkilerinde bir bağa çift tıklanınca panel onunla açılır; türü, yüzleri ve değeri
   değişir, tek geri alma adımıdır.
10. **API aynı şeyleri yapar.** `object.features` parçanın yüzlerini, silindirlerini, kenarlarını ve köşelerini listeler;
    ilişkinin ucu `between` ile ara referans olur; `mate` işlemi var olan bağın türünü ve uçlarını da değiştirir.

## Sınırlar

- Ara referansın iki öğesi aynı parçadandır: referans parçayla gider.
- Referans yerini saklar, geldiği yüzleri saklamaz. Parça yeniden modellenirse referans eski yerinde kalır.
- Serbest eğrilerin kenarları (elips, spline) eksen vermez.

## Doğrulama

- Kutu, delikli plaka, göbek ve rastgele çevrilmiş silindirlerde yüz, kenar, ağız ve köşe sayısı ve yeri kapalı biçimle.
- Ara referans tablosunun her satırı elle bulunan sonuçla; sıra değişince aynı sonuç.
- Çakışık ilişkide serbestlik sayısı: nokta noktada 3, nokta eksende 4, nokta düzlemde 5, eksen düzlemde 4 kalır.
- Önizleme belgeyi değiştirmez; Ekle'den sonraki yer önizlemedekiyle aynıdır.
