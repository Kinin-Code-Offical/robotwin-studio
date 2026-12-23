# Parça modelleri tek yerde: uygulama ve başsız resim aynı parçayı çizer

23 Aralık 2026 · yol haritası `bas-isik`

## Sorun

- **İki ayrı görünüş.** Bir direnç, sürücü kartı ya da servo uygulamada kendi modeliyle, başsız resimde tek renk bir kutuyla çiziliyordu. Başsız resme bakan kişi ya da AI parçayı tanıyamıyordu.
- **Modeller pencereye bağlıydı.** Üreticiler (`Models3D/Gen*.cs`) nokta, renk ve çizim için WPF'in türlerini kullanıyordu, başsız koşuda ve Linux'ta çalışamazdı.
- **Karşılığı tabloydu.** Başsız koşu pinlerin yerini ve gövdelerin boyunu uygulamadan bir kez yazılan tablolardan okuyor (`pin-places.txt`); model değişince tablo yeniden yazılmalı.

## Karar

1. **Üretici çekirdekte** (`RobotTwin.CoreSim.Models3D`). `PartModels.Of` bir parçanın modelini verir: malzeme malzeme üçgenler, gövde, mercek, ekran, dönen parçalar, kablo uçları. Sayılar uygulamadaki aritmetikle yapılır (`Models3D/Shapes.cs`), bu yüzden köşeler aynıdır.
2. **Uygulama çevirir** (`WpfModels.cs`): ağ, malzeme ve baskılı yüz birer kez WPF karşılığına döner.
3. **Baskılı yüzler çizim listesidir** (`ModelPicture`): yazı, çizgi, dikdörtgen. Uygulama kendi harfleriyle, başsız koşu çekirdeğin çizgi yazısıyla boyar (`PicturePainter`).
4. **Başsız resim modeli çizer.** Her modelin ışın ağacı kendi çerçevesinde bir kez kurulur; dünyadaki her örneği yalnız bir yerleşimdir. Aynı yol parçalı CAD gövdelerinde de karede bir ağaç kurmayı kaldırır.

## Resimde

| | |
| --- | --- |
| Malzeme | Modelin rengi, parlaklığı, metalliği ve saydamlığı fiziksel pürüzlülüğe çevrilir; ayrı bir tablo yok |
| Eğri yüzeyler | Işık köşe normallerinin arasından; silindir düz yüzlerle görünmez |
| Baskı | Yüzün resmi, uzaktan bakışta pikselin boyuna göre ortalanmış |
| Işık | Yanan LED'in ve ampulün yalnız merceği parlar |
| Lamba | Modelin adıyla bilinen, rengi koşudan gelen ışığı: şeridin LED'leri, kumandanın ışık çubuğu, algılayıcı kartının kendi LED'i. Rengi iki tarafta da `PartLamps` söyler |
| Dönen parça | Servo kolu ve motor mili o anki açısında |
| Kart | Devrenin kendi kartı: bakır, maske, baskı ve üzerindeki her parçanın modeli; yanan LED'i kendi yerinden aydınlatır |
| Kablo | Fizikteki yolu; fiziksiz kablo başlangıçta bir kez serilir, fişleri pinlerin üzerinde |

Resim çarpışma gövdesini değiştirmez: fizik parçayı kendi gövdesiyle tutar, algılayıcı ışınları onu görür.

## Gövde ve fişler

`ModelBody` bir parçanın gövdesini, milini ya da kolunu, sonar yüzünü ve fiş yerlerini `PartModels.Of`'un verdiği modelden çıkarır; uygulama da başsız koşu da bunu kullanır. Parametresi değişen parça (kurşun asitli pil, 20 × 4 ekran, 0,5 W direnç) kendi boyunu ve ağırlığını alır; tabloda yalnız kitaplıktaki hâli vardı.

- Köşeler 0,1 mm'lik bir ızgaradadır. Tam ortaya düşen köşe hep dışa yuvarlanır: sinüsün son basamağı işlemciden işlemciye değişir, gövde değişmez.
- Fişler ve miller mikrometreye yuvarlanır.
- Uygulamanın hâlâ kendi modeliyle çizdiği parçalar (`ModelBody.HasOwnModel`) iki tabloda kalır: `part-hulls.txt` ve `pin-places.txt`, 52 ve 38 satır.
- Gövdesinin kutusunu kendisi söyleyen model (`PartBuilder.Solid`: algılayıcı kartı, kumanda, dizüstü) pinleri ve kablosu dışında o kutunun içindedir.
- Birbirine yumuşak birleşen kabuklar `Blend` ile çizilir: her biçim noktanın ona uzaklığıdır, birleşim ve kesim yuvarlatılır, uzaklığın sıfır olduğu yüzey üçgenlenir. Alanı ve hacmi kapalı biçimle sınanır.

## Ölçütler

- Taşımadan önce ve sonra her kütüphane parçasının geometrisi, malzemesi, baskısı ve kablo uçları aynı.
- Aynı dünya, tohum ve kamera her çekirdek sayısında aynı resmi verir.
- Parçalı bir dünyanın 1280 × 720 resmi, kutulu hâlinin süresinin iki katını aşmaz.

## Sonrası

Algılayıcılar, kameralar, lidarlar, kumandalar, bilgisayar ve ağ cihazları, LED şerit ve düz tekerlek taşındı. Kalan: hücre donanımı (`World/CellModels.cs`), kanat ve sahne ışıkları. Taşınan parça `ModelBody.HasOwnModel` listesinden çıkar ve gövdesiyle fişleri üreticiden okunur; hepsi taşınınca iki tablo da kalkar.
