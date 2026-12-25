# Eşitlemede yeni parçanın araçtaki yeri

26 Aralık 2026. Kurulu bir araç montajına devreden sonradan gelen parçanın şaseye konmasının tasarımı.

Çekirdek: `Sandbox/ProjectAssembly.Deck.cs` (yeni), `Sandbox/ProjectAssembly.cs`.

## Bugün

- Montaj ilk kurulurken algılayıcılar, kartlar ve pil şasededir. Sonra devreye eklenen parça ise eşitlemede yere, aracın
  yanına konur ve hiçbir şeye bağlanmaz. Araç gidince parça geride kalır, kablosu gerilir.
- Aynı devre araç olarak koşturulunca parça araçtadır. İki koşu ayrı şeyler ölçer.
- Tekerlek motoru başka bir motorla değiştirilince yeni motor yerde kalır, tekerleği de boşta durur.
- Kaldırılan algılayıcının ayağı şasede kalır.

## Karar

1. **Yer, montajın bugün kurulsaydı koyacağı yerdir.** Aynı şase kurucusu (`BuildRover`) boş bir dünyada, duran şasenin
   boyuyla çalıştırılır. Yeni parçanın şaseye göre yeri oradan alınır ve şase nereye taşınmış, nasıl çevrilmişse ona göre
   konur. Algılayıcının ayağı ve şaseye bağlayan eklem de gelir.
2. **Yer doluysa en yakın boş yer:** algılayıcı önce yana, sonra içeri kayar; kart, pil ve modül güvertede önden arkaya
   ilk boş yere konur, gerekirse çeyrek tur döner. Dolu olmak, kutuların 0,3 mm'den çok iç içe geçmesidir.
3. **Duran parçalar yerinde kalır.** Kullanıcının taşıdığı, bağladığı hiçbir şey değişmez.
4. **Yerine konan motor** çıkan motorun yerini, dönüş yönünü ve boşta kalan tekerleğini alır.
5. **Sığmayan** eskisi gibi yanına konur ve raporda söylenir.
6. **Ayak algılayıcısıyla gider:** yalnız şaseye bağlıysa algılayıcı kaldırılınca o da kaldırılır, adı değişince adını izler.
7. Şasesi olmayan montajda (kullanıcı kendi gövdesini yaptıysa, dört pervanelide, ayrı parçalarda) parça eskisi gibi
   yanına konur.

## Sınırlar

- Boşluk, parçaların şase eksenlerindeki kutularıyla aranır: eğik duran bir parçanın kutusu kendisinden büyüktür.
- Devredeki yer (`circuit.edit`'in `mount` işlemi) sonradan değişince duran parça taşınmaz; montajda elle konmuş olabilir.

## Doğrulama

- Eşitlemeyle gelen parça, montajın baştan kurulduğunda duracağı yerde ve aynı eklemledir; şase taşınmış ve çevrilmişken
  de öyle.
- Yeni parça hiçbir parçayla iç içe değildir; sığmayan söylenir.
- Araç yürüyünce eklenen algılayıcı onunla gider ve ölçer.
- İkinci eşitleme hiçbir şey değiştirmez.
