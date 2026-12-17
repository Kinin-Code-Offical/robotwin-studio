# Yalnız elektrik kablo ve parça başına çarpışma şekli

17 Aralık 2026. Çok parçalı bir aracın (364 parçaya bölünmüş kaporta, 40 kablo) gerçek zamana yaklaşması için iki seçenek.
Her biri bir dosya alanı, bir denetçi satırı ve bir API alanıdır; var olan fizik yolları değişmez.

Yeri: `Sandbox/WorldDocument.cs` (kablo alanı), `Sandbox/WorldPhysics.Cables.cs` (halatlar), `Sandbox/WorldPhysics.cs` (parçanın
çarpışma şekli), `Studio/RobotWin.Studio/Pages/WorldPage.Cables.cs` ve `Studio/RobotWin.Studio/Pages/WorldPage.Inspector.cs` (denetçi), `world.edit` (API).

## Ölçüm

- Araç penceresinde, kapıları hareketli ve kapalı ağlı araçta sürenin %34'ü kablolar, %34'ü katı cisimler, %19'u devredir.
  24 kablo benzetilen saniye başına 0,4–0,6 s tutar.
- 364 parçalı dünyada yarım saniyelik benzetim ana iş parçacığında 1,65 s tutar; çarpışmayacak çiftlerin her adımda yeniden
  kurulması kalktıktan sonra kalan yük parça sayısıyla doğrusaldır.
- Görünmeyen (şeffaf boyanmış) kablolar da halat olarak benzetilir: sarkar, parçalara dayanır, uçlarını çeker.

## 1. Yalnız elektrik kablo

Kablonun `ElectricalOnly` alanı (dosyada `electricalOnly`, varsayılan kapalı). Açıkken:

- **Fizik:** halat kurulmaz. Kablo sarkmaz, hiçbir şeye dayanmaz, uçlarını çekmez, fişi çıkmaz, kopmaz.
- **Elektrik:** aynen çalışır. Boyu, verilmişse `Length`, verilmemişse serildiği yolun boyudur; direnci, ısınması ve yanması buna
  göre hesaplanır.
- **Görünüş:** serildiği yol iki ucundaki parçalarla birlikte taşınır. Her nokta, A ucundaki parçanın çerçevesindeki yeri ile
  B ucundaki parçanın çerçevesindeki yerinin, yol boyunca konumuna göre karışımıdır. İki uç aynı katı öbekteyse yol katı olarak
  taşınır; bir uç açılan bir kapıdaysa yol iki çerçeve arasında düzgün esner.
- **Başsız koşu:** fiş yerleri bilinmeyen kablolar zaten böyle çalışır; alan bunu açıkça seçilebilir yapar ve uyarı olayını
  (`cables_without_physics`) bu kablolar için susturur.

Denetçi: kablonun kartında "Kelepçeli"nin altında bir anahtar, **Yalnız elektrik**. API: `world.edit` `connect` ve `set` işlemlerinde
`electrical_only`; kablo listesinde aynı alan.

Test: yalnız elektrik bir kablolu araçta halat yoktur, kablo akımını taşır, noktaları araçla birlikte gider; aynı dünya fizikli
kabloyla da açılır.

## 2. Parça başına çarpışma şekli

Parçanın `collision.shape` parametresi:

| Değer | Çarpışma şekli |
|---|---|
| (yok) | Bugünkü davranış: kapalı ağ dışbükey parçalara bölünür, açık ağ dış zarfını alır. |
| `none` | Parça hiçbir şeye çarpmaz. Kütlesi ve eylemsizliği sayılır, eklemleri ve kaynakları tutar. |
| `hull` | Ağın dış zarfı (tek dışbükey şekil); bölme yapılmaz. |
| `box` | Ağın kendi eksenlerindeki sınır kutusu. |
| `pieces` | Kapalı ağ dışbükey parçalara bölünür (`collision.pieces`, `collision.tolerance`); parçalar tek gövdenin içinde kalır, sonucu diske önbelleğe alınır. Açık ağda dış zarf. |

Kütle ve eylemsizlik seçilen şekilden değil, bugünkü gibi parçanın kendisinden gelir; `none` ve `box` yalnız neye değdiğini
değiştirir.

Denetçi: Fizik bölümünde, ağlı parçalarda bir seçim kutusu, **Çarpışma şekli** (Kendiliğinden, Yok, Dış zarf, Kutu, Parçalı).
API: parametre olarak (`world.edit` `set` `params`).

Test: aynı ağ beş değerle kurulur; `none` yere düşen bir kutuyu geçirir, `box` sınır kutusunda, `hull` zarfında, `pieces`
oyuğunda tutar.

## Durum

17 Aralık: ikisi de yazıldı (`CablePhysicsStatusTests`, `CollisionShapeTests`, `ApiParameterCheckTests`). 364 parçalı, 40 kablolu
dünyada yarım saniye: kablolar halatken bütün çekirdeklerde 10,6 s işlemci süresi ve 2,05 s; yalnız elektrikken 3,0 s ve 1,8 s.
Kalan yük katı cisim adımındadır (1,3 s): kaynaklı parçaların her biri hâlâ ayrı gövdedir.

## Sıra

1. Yalnız elektrik kablo: motor, başsız koşu, API, denetçi, kılavuz.
2. Çarpışma şekli: motor, denetçi, kılavuz.
3. 364 parçalı dünyada ölçüm: kablolar yalnız elektrik, iç parçalar `none`.
