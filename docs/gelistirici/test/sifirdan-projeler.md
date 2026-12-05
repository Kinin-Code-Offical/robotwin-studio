# Hazır projeleri sıfırdan kurma: bulgular

5 Aralık 2026'da başladı. Kullanıcının isteği şu: her hazır proje, şablon kullanılmadan, boş projeden başlanarak
uygulamada yalnız fare ve klavyeyle kurulacak. Her adımda olan biten not edilecek, kurulamayan yer düzeltilecek.
İçe ve dışa aktarma da bu yolda denenecek.

Kurulum: geliştirme derlemesi, `ROBOTWIN_PROFILE` ile ayrı bir test profili (kullanıcının ayarlarına dokunmaz),
İngilizce arayüz, 2048 × 1280 ekran.

## 1. Arduino ile iki eksenli servo kol

### Şablondan açılınca görülenler (ilk tur)
- Yeni proje penceresinde ad Türkçe geliyordu ("Arduino ile iki eksenli servo kol"). **Düzeltildi.**
- Yeni proje penceresinde seçilen örneğin ayrıntısı yok; liste yaklaşık 80 öğe ve aranamıyor. *Açık.*
- Gezginde "Şema" çevrilmemişti. **Düzeltildi.**
- Düz Arduino'nun PCB'si açılınca kart tasarımına çevriliyor: dünyada altına 135 × 80 mm yeşil bir taşıyıcı kart
  ekleniyor. Yalnız bakmak dünyayı değiştiriyor. *Açık.*
- Bu çevrimden sonra sahne ağacındaki kablo adları ham kimliklere döndü ("O1:5V → O3:V+"). **Düzeltildi.**
- Seçili olmayan bir sahne ağacı satırına ilk sağ tıkta menü açılmıyordu. **Düzeltildi.**
- Dünyanın "Şema"sı yalnız kartın kendi devresini gösteriyor: servolar ve dünyadaki kablolar yok. *Açık: proje
  modeli.*
- Projede Montaj, Parçalar (3B modelleme), bunların ağaçları ve ayrıntıları görünmüyor. *Açık: proje modeli.*

### Sıfırdan (boş proje)
1. New project → Empty project → Create: proje açılıyor; gezginde Circuit and board, Part, World, Import var.
2. Circuit and board: devre açılıyor; gezginde Circuit altında Schematic, PCB, Code, Assembly var.
   - Parça kütüphanesinde yeni sigortaların adları İngilizce arayüzde Türkçe ("Mini bıçak sigorta 5 A"). *Açık.*
   - Parçanın özelliklerinde "Board: Ana kart" İngilizce arayüzde Türkçe. *Açık.*
3. Arduino Uno ve iki SG90 yerleştirildi.
4. Kablolar (D9 → M1.SIG, D10 → M2.SIG, 5V → V+, GND → GND) pinden pine tıklanarak çekildi.
   - **Kısa devre.** Otomatik L kırılması dikey bacağı servo pinlerinin sütununa koyuyordu: bacak öbür pinlerin
     uçlarının üzerinden geçti. Ağ kurucu bir kablonun üzerindeki her noktayı ona bağladığı için 5 V, GND, D9 ve D10
     tek hat oldu. Soldaki 5 V/GND'den çıkan kablolar da Arduino gövdesinin içinden geçiyordu. **Düzeltildi:** son
     ayak, başka hatların pinlerine, kablolarına ve parça gövdelerine değmeyen bir ızgara yolu buluyor
     (`Editor/SchematicCanvas.WireRoute.cs`).
