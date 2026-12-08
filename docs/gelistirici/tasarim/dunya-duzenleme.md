# Dünya düzenleme: arazi ve ışıklar

8 Aralık 2026. Kullanıcının 0.14.1'den sonra elle denediği dünya düzenlemesinin eksikleri ve giderilişi; koddan önceki
tasarım.

Sahibi: Ana oturum. Arazi: `Studio/RobotWin.Studio/Pages/WorldPage.Terrain.cs`, `World/WorldScene.Terrain.cs`,
`World/TerrainView.cs`, `World/TerrainTextures.cs`, çekirdekte `Mechanics/Landscape/`. Işıklar: `World/` sahnesi ve
`Render/SceneMirror.cs` (GPU çizici WPF'nin nokta ve spot ışıklarını zaten aktarır).

## Bugün

Arazi parkuru, Arazi sekmesi açık (`--snapshot … --fault arazi-parkuru+arazi`):

- Araçlar dar paletin altında, sahne ağacının altında, yazı çipleri olarak duruyor; fırçanın ayarları ve boyanacak katman
  kaydırmadan görünmüyor. Sağdaki geniş panel arazi düzenlenirken de seçili nesneyi gösteriyor, görünümde onun küçük araç
  çubuğu duruyor.
- Fırça yalnız iki halka: nereye ne kadar etki edeceği, şekli, yönü görünmüyor; Düzleştir'in hedef yüksekliği görünmüyor.
- Dokular düşük çözünürlüklü ve bulanık; katmanlar birbirine çamur gibi karışıyor; çakıl tekrar eden bir desen.
- Arazi en çok 50 × 50 m (1025 × 1025 nokta); Ortam sekmesindeki "zemin boyutu" araziden ayrı bir ayar.
- Arazinin dışı simsiyah: ne ufuk ne gök; arazinin altı ve kenarı açık.
- Paletteki "Işıklar" devre parçaları (LED, lamba): sahneyi aydınlatmak için bir devre kurmak gerekiyor.

## Arazi düzenleme modu

- Arazi seçilince (sahne ağacındaki satırı, Arazi sekmesi ya da arazinin üstüne tıklama) sağdaki Özellikler paneli
  arazinin paneli olur. Üstte simgeli bir çubuk: **Şekillendir**, **Boya**, **Nesneler**, **Ayarlar**. Paletteki Arazi
  sekmesi araziyi seçen bir kısayol olarak kalır.
- Modda seçili nesnenin küçük araç çubuğu ve tutamakları gizlenir; durum çubuğu fırçanın altındaki yüksekliği, eğimi ve
  yüzeyi gösterir (bugün de gösteriyor).
- Şekillendirme araçları simge ızgarası, adları üstünde beklenince. Yükselt ve Alçalt tek araç: Ctrl tersine çevirir;
  Shift basılıyken fırça geçici olarak Yumuşat'tır. Mevcutlar: Yumuşat, Düzleştir, Yüksekliğe ayarla, Rampa, Pürüz,
  Aşındır, Damga, Yol. Yeni: **Teras** (basamaklar), **Sıkıştır** (merkeze çeker ya da şişirir), **Sürükle** (yüzeyi fırçanın
  gidişiyle taşır), **Isıl aşınma** (yamaç durma açısına çöker; kum ve toprak katmanlarının kendi açısıyla).
- Fırça: şekiller küçük görsel ızgarası (yumuşak daire, sert daire, kare, kaya, gürültü lekesi); **Boyut**, **Güç**,
  **Dönüş**, **Aralık**; boyut, güç ve dönüş için rastgelelik. Görünümde S, A ve D basılıyken sağa sola sürükleme boyutu,
  gücü ve dönüşü değiştirir; `[` `]` boyut. Ctrl+tık Düzleştir'in hedefini tıklanan yerin yüksekliği yapar; boyamada
  damlalık fırçanın altındaki katmanı seçer.

## Düzenlediğin yeri görmek

- Fırçanın izi arazinin yüzeyine yansıtılır: etkinin gücü kadar koyulaşan bir leke, şekli ve dönüşüyle; alçaltırken başka
  renkte. Halkalar kalır (dış sınır, sertlik).
- Düzleştir ve Yüksekliğe ayarla'da hedef yükseklik fırçanın üstünde yarı saydam bir disk olarak görünür.
- Çizgi çekilirken (Yol, Rampa) yolun izi önceden görünür.

## Dokular

- Boya modunda katmanlar dokularının küçük görselleriyle bir ızgara; seçili olan işaretli. Görseller çizicinin kullandığı
  dokudan üretilir.
- Doku kalitesi: daha yüksek çözünürlük, normal haritası, dik yamaçta üç yönden yansıtma (dokunun uzayıp bulanmaması), iki
  katmanın sınırında yüksekliğe göre geçiş (taş çimin arasından çıkar, ikisi çamur gibi karışmaz), tekrarı kıran döndürme.
- Her katmanın fiziği (sürtünme, kayma, toprak modeli) bugünkü gibi kalır: görünen yüzey ile tekerleğin hissettiği yüzey
  aynı katmandır.

## Boyut

- Ayarlar modu: **Genişlik**, **Uzunluk**, **Yükseklik aralığı**, **Hücre**; altında nokta sayısı ve bellek. Hücre boyuta
  göre önerilir.
- Arazi bölmelerden kurulur (her biri en çok 1025 × 1025 nokta): sınır tek parçanın değil bölme sayısının. Hedef: 4 × 4
  bölme, 4097 × 4097 nokta (1 cm hücrede 40 m, 50 cm hücrede 2 km). Çizim bugünkü ayrıntı düzeyi (LOD) parçalarıyla,
  fizik yükseklik sorgusuyla (boyuttan bağımsız) çalışır.
- **Genişlet**: arazinin bir kenarına alan eklenir, işlenmiş yerler yerinde kalır (bugünkü "Yeniden örnekle" ölçeği değiştirir).
- Zemin tek yerde: arazi varsa Ortam'daki zemin boyutu arazinin boyutudur; yoksa düz zemin ve "Araziye çevir".

## Kenar, alt ve çevre

- Arazinin kenarı tabana kadar kapalı bir eteğe iner, altı kapalıdır: alttan bakınca bir kesit görünür, boşluk değil.
- Arazinin dışında kenar yüksekliğinde bir ufuk zemini uzanır; gök güneşin açısına göre renklenir, uzak zemin havayla
  açılır. Kapalı dünyalar (atölye) duvarlarıyla kalır.

## Işıklar

- Yeni nesne türü **Işık**: Ekle menüsünden Yönlü, Nokta, Spot, Alan; ya da bir Boş nesneye Bileşen ekle → Işık.
- Ayarlar: **Tür**, **Renk** ya da **Renk sıcaklığı (K)**, **Şiddet** fiziksel birimle (nokta ve spot: lümen, yönlü:
  lüks, alan: lümen), **Menzil** (m; şiddet uzaklığın karesiyle azalır, menzilde söner), **İç / dış açı** (spot),
  **Gölge** (yok, sert, yumuşak) ve gücü, **Açık**.
- Görünümde: nokta ışığın menzil küresi, spotun konisi, yönlü ışığın oku; tutamaklarla menzil ve açı sürüklenir.
- Ortamdaki güneş (bugün "Işık 60° · 135° · %100") bir Yönlü ışık nesnesi olur: sahne ağacında, döndürme aracıyla.
- Görünür ışık fiziksel birimle tutulduğu için dünyanın bir **Pozlama** (EV100) ayarı olur: gün ışığı ~15, iç mekân ~8.
- LED'ler ve lambalar devre parçası olarak kalır ve akımlarıyla aydınlatır; paletteki yerleri "Işıklar" değil "LED'ler ve
  lambalar". Sahne ışığı Işık nesneleridir.
- Aynı fizik: ışık ve kamera algılayıcıları ışık nesnelerini de görür (kamera zaten çizicinin görüntüsünü alır; ışık
  algılayıcısının aydınlık hesabına ışık nesneleri girer, uygulamada ve ekransız koşucuda).
- API: `world.edit` için `add_light` ve ışık ayarları; `world.describe` ışıkları listeler.

## Sıra

1. Arazi düzenleme modu sağ panelde, araç ve fırça ızgaraları, kısayollar, nesnenin çubuğu gizli.
2. Yüzeye yansıyan fırça izi, hedef yükseklik diski.
3. Katman ızgarası ve doku kalitesi.
4. Boyut ayarları, tek zemin, Genişlet; bölmelerle büyük arazi.
5. Kenar eteği, ufuk ve gök.
6. Işık nesneleri ve ayarları; seçili ışığın menzili, konisi ve yönü görünümde çizgiyle, menzil, koni ve iç koni küçük karelerle sürüklenir; `world.describe` ışıkları listeler. Güneş ortamın kendi yönlü ışığıdır: sahne ağacında seçilince görünümde bir kareyle gökte sürüklenir, kendi aydınlığı (lx) ışık sensörlerine girer, görünüm onu sensörlerin kullandığı yönden çizer (önceden ayardan bağımsız sabit bir ışıktı). Pozlama (EV100) dünyanın ayarıdır: açıkken oda, güneş, sahne ışıkları ve LED'ler tek bir kameranın pozlamasıyla çizilir; kapalıyken bugünkü gibi her ışık kendi ölçeğinde.
7. Yeni şekillendirme araçları (Teras, Sıkıştır, Sürükle), fırça şekilleri ve dönüşü; Aşındır katmanın kendi durma açısıyla. Fırçanın aralığı ve rastgeleliği yok: araçlar sürekli etki eder (saniye başına), damga basmaz.

Her adım kendi testleriyle (çekirdekte araç ve boyut; uygulamada çekim modlarıyla görsel denetim) ve uygulama ile ekransız
koşucuda aynı.
