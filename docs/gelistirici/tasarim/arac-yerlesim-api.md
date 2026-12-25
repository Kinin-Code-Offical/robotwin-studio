# Aracın parçalarının yeri

26.12.2026

## Bugün

- Bir araç projesinin mekaniği (`AssemblyDocument`) her algılayıcının, kartın ve motorun yerini tutar. Bu yerleri hazır araçlar kurulurken `AutoConfigure` bir kez verir.
- Araca sonradan eklenen parçaya kimse yer vermez. Çizgi izleyene eklenen bir HC-SR04 koşuda ölçmez: algılayıcı listesinde yoktur, ECHO bacağı hiç yankı vermez. Çizgi algılayıcısı, engel algılayıcısı ve IMU da böyledir. LiDAR ile kamera güvertenin ortasına konur, ağırlıklar da orada tek noktada toplanır.
- Yerleri değiştirmenin API'de yolu yoktur. Boş bir devreden araç yapmanın da yolu yoktur: `circuit.edit` parçaları ekler, ama devreyi araç yapan belge yalnız hazır örneklerle gelir.
- Bir algılayıcı yalnız dönebilir (`Yaw`). Yere bakan kamera, öne eğik uzaklık ölçer kurulamaz.
- Aracın uzaklık ölçeri yatay üç ışındır: duvarı sonsuz yüksek sayar, zemini görmez, eğik duvardan da yankı alır. Dünyadaki aynı parça ise yankı modeliyle ölçer (`WorldPhysics.Sonar`).
- Aracın IMU'su kütle merkezinde sayılır. Kenara konan bir IMU'nun dönüşte gördüğü merkezcil ivme yoktur.

## Karar

1. **Yeri olmayan parça koşuda yerini alır.** `AssemblyDocument.Placed(schematic, library)`: belgede yeri olmayan algılayıcı, kart ve pil boş bir yere, boşta kalan motor boş bir göreve konur. Koşu bunun kopyasıyla kurulur; dosyadaki belge değişmez. Eksik yoksa belgenin kendisi döner, hazır araçların koşusu aynı kalır. `MechatronicSystem` ve montajı kuran `ProjectAssembly` ikisi de bunu kullanır.
2. **Boş yer, dolu yeri sayarak bulunur.** Aynı türden ikinci algılayıcı birincinin üstüne konmaz: ortası boşsa oraya, değilse sırayla iki yanına. Güvertedeki modüller ilk boş göze gider. İlk kuruluşta yerler bugünkünün aynısıdır.
3. **`circuit.vehicle` aracı söyler:** tür, arena, ölçüler, motorların görevi, algılayıcı ve modüllerin yeri. Kendiliğinden konanlar `automatic: true` taşır. Görevi boş kalan tekerlek ya da pervane `missing` listesindedir.
4. **`circuit.edit`'in iki yeni işlemi değiştirir:** `vehicle` türü, arenayı ve ölçüleri, `mount` bir parçanın yerini. İkisi de parça eklemekle aynı istekte, ya hep ya hiç yapılır; `edit.undo` geri alır. Yeni yöntem değil işlem olmalarının nedeni budur: "LiDAR ekle, kabloyla, arkaya koy" tek istektir.
5. **İlk değişiklik yerleri belgeye yazar.** Bir parçaya yer verilince o an kendiliğinden konmuş olanlar da belgeye geçer. Yoksa bir algılayıcıyı kaydırmak, eşinin yerini de değiştirirdi. `reset: true` bir parçayı yeniden kendiliğinden konur yapar.
6. **Görev değişince eşi yer değiştirir:** `L` görevini alan motor, `L`'de olanın eski görevini ona bırakır.
7. **Algılayıcı eğilebilir:** `SensorMount.Pitch`, derece, artısı aşağı bakar (dünyadaki `rpy_deg` ile aynı yön). Kamera, LiDAR, uzaklık ölçer, engel algılayıcısı ve IMU buna uyar; montaja da eğik gelir. Çizgi algılayıcısı eğilmez: yere bakan bir yansıma ölçerdir, eğimi verilmek istenirse söylenir.
8. **Yankı tek modeldir:** `Sandbox/Sensing/SonarEcho`. Dünya ve araç onu çevrelerindeki yüzeyleri vererek kullanır; araçta ışınlar arenanın gerçek yüksekliğine ve zemine bakar (`World3D.Cast`). Ses hızı koşunun sıcaklığındadır. Engel algılayıcısının ışığı da aynı ışını kullanır.
9. **IMU kendi yerindedir:** ivmesi, konduğu noktanın ivmesidir, eksenleri de konduğu yöne döner.
10. **Şasenin ağırlığı ölçüsünden çıkar:** boyu, eni, malzemesi ya da doluluğu değişen ve ağırlığı verilmeyen plaka, 3 mm kalınlıkta o malzemeden bir plaka kadar gelir. `mass_g` verilirse o geçer.

## Sınırlar

- Kollar ve kıskaçlar (`Links`), şase modeli ve özel arena API'den değiştirilmez; `circuit.vehicle` şase modelinin adını söyler.
- Kurulmuş bir montajda yerler değişmez: montaj, parçaları konduğu yerde bırakır. Yeni yerler için proje montajdan çıkarılıp yeniden eklenir.
- Güverte sonsuz değildir ama modüllerin birbirine değip değmediği araçta denetlenmez; montaj gerçek boylarla yerleştirir.

## Doğrulama

- Hazır üç aracın belgesi `Placed` sonrası kendisidir (aynı nesne).
- Çizgi izleyene eklenen HC-SR04 önündeki duvarı doğru uzaklıkta ölçer; ikinci bir tanesi birincinin üstüne konmaz.
- Yere 60° ve 90° eğilen uzaklık ölçer zemine dik uzaklığı verir (yankı dikine döner); 1 cm'lik bir eşikten yankı almaz.
- Dünyanın yankısı taşımadan önceki ve sonraki derlemede rastgele sahnelerde bit bit aynıdır.
- Montaja konan eğik algılayıcı araçtaki yöne bakar.
- Havada dönen gövdede kütle merkezinin dışındaki IMU ω × (ω × r) + α × r ölçer, hangi yöne çevrilmiş olursa olsun.
- Boş devreden API ile kurulan gezgin, hazır örnekle aynı parçalarla aynı yolu gider.
- Verilen her alan geri okununca aynıdır; olmayan alan, uymayan alan ve sınır dışı değer adıyla söylenir.
