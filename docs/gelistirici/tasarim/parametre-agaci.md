# Parametrelerin bağımlılık ağacı: bir değer nerelerde kullanılıyor

27 Aralık 2026. Parça sayfasındaki **Parametreler** bölümü.

Çekirdek: `Modeling/ModelParameters.cs` (`UsesOf`). Uygulama: `Pages/ModelPage.ParameterUses.cs` (yeni), `Pages/ModelPage.Panels.cs`.
API: `model.get` yanıtındaki `parameters[].used_by`.

## Bugün

- Parametre adı ve formülüyle durur; formülün sonucu yalnız ipucunda görünür.
- Bir parametrenin neleri değiştireceği görünmez. Kaldırınca "kullanılıyordu" yazar, nerede kullanıldığını yazmaz.
- Açıklama alanı dosyada ve API'de vardır, uygulamada yoktur.

## Olacak

- Satırda formülün sonucu durur (düz sayı yazılmışsa durmaz, zaten görünür).
- Satırın sonunda kullanım sayısı vardır; tıklayınca altında ağaç açılır: parametreye bağlı parametreler, onlara bağlı olanlar,
  en uçta parçaların ölçüleri. Ölçüye tıklamak parçayı seçer. Ağaç sayfa yenilense de açık kalır.
- Açık ağacın başında açıklama yazılır.
- Hiç kullanılmayan parametrede sayı durmaz.
- API: `used_by` her kullanımı yazar: bir parametre (`parameter`) ya da bir parçanın ölçüsü (`id`, `feature`, `param`), yanında formülü.

## Ölçü

- Doğrudan ve dolaylı kullanım, eskiz ölçüsü, özellik ölçüsü: `ModelParameterTests`.
- Döngüdeki iki parametre ağacı sonsuza götürmez: kendi üstünde duran ad yeniden açılmaz.
- Resim: `--snapshot --page model --fault params`.
