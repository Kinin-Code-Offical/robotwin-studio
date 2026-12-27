# Teknik resim: delik tablosu, 1:1 DXF ve Parça sayfası

27 Aralık 2026. Yol haritası: `d10-12`.

Çekirdek: `Automation/PartHoles.cs` (yeni), `Automation/WorldDrawing.cs`, `Formats/DxfDrawing.cs` (yeni). API: `doc.render` `kind` `drawing`.
Uygulama: Parça sayfasının ve Dünya sayfasının dışa aktarması.

## Bugün

- Bir parça A4 paftada üç görünüş ve izometrik görünüşle çizilir; yalnız dış ölçüleri yazar. Deliklerin yeri ve çapı yoktur, resimden parça yapılamaz.
- Resim yalnız Dünya sayfasından alınır; parçanın çizildiği Parça sayfasından alınamaz.
- DXF yoktur: lazer ya da su jeti kesene verilecek dış hat dışa aktarılamaz.

## Olacak

1. **Delikler parçanın yüzeyinden bulunur** (`PartHoles`). Yüzeyin yuvarlak duvarları zaten ayrılıyor (`SurfaceMap`); içe bakan ve ekseninin
   çevresini dönen her duvar deliktir. İki ucu da açıksa boydan boyadır; bir ucunda taban ya da daha dar bir delik varsa kördür, derinliği
   duvarın boyudur. Yarım yuvarlaklar (kanal ucu, köşe) delik sayılmaz.
   Baskı için hafifletilmiş ağlarda deliğin köşeleri çemberin yüzde birkaç dışına kaymıştır ve iki ucu birbirine göre dönüktür; iki yüzü yan
   yana koyup çember uydurmak bunları görmez. Bunlarda birbirine yumuşakça dönen üçgenler birlikte alınır: normalleri tek bir eksene dikse ve
   köşeleri o eksenin çevresini aynı uzaklıkta dönüyorsa duvardır. Bu, bağların eksen seçiminde de geçerlidir (`SurfaceMap`).
2. **Pafta.** Ekseni görünüşe dik olan her delikte eksen çizgileri ve adı (A1, A2, B1 …) durur; aynı çap ve derinlik aynı harftir. Sağdaki
   tablo adı, çapı, derinliği ve görünüşün sol alt köşesinden X ve Y'yi verir. Eğik delikler tabloya yazılmaz, sayısı yazılır.
3. **DXF.** Bir görünüşün görünen çizgileri, milimetre ve 1:1. Yuvarlak kenarlar kısa çizgiler değil, gerçek çember ve yaydır.
4. **Parça sayfası.** Dışa aktarmanın türleri arasında PDF teknik resim ve üstten, önden, soldan DXF.

## Ölçü

- Açık yerleri bilinen delikler: boydan boya, kör, havşalı yuvalı, üç yönde; çap, derinlik ve yer binde bir milimetreye kadar.
- Kanal, yuvarlatılmış köşe, sekizgen ve konik delik yuvarlak delik değildir.
- Rasgele bozulmuş 2000 ağda (köşeler ±%2, uçlar birbirine göre dönük, 11–39 kenar) kaçan delik yok; yarıçap %0,7, yer yarıçapın %1,3'ü içinde.
- DXF okunup geri toplanır: levhanın dış hattı ve deliğinin çemberi, boyları kapalı formülle.
- Resim gözle: bir levha, bir braket.

## Sonra

Kesit görünüşü, tolerans yığını (en kötü durum ve karelerin toplamı), geometrik tolerans çerçeveleri.
