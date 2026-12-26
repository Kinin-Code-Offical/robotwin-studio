# Yapıştırılmış yüzün açılması (`yapisma`)

Durum: yazıldı ve ölçüldü (26 Aralık 2026; `BondPatchTests`, `GluedJointTests`). `canli-hasar` maddesinden: yapıştırılmış bağlantı yalnız
üstünden geçen toplam kuvvete bakıyordu. Uzun bir kolun ucundaki yük ile aynı yükün dümdüz kaydırması birdi, yapışan alan da
parçaların karşılaşıp karşılaşmadığına bakmadan küçük parçanın en geniş yüzünün yarısıydı.

## Yapışan yüz

Tutulan parçanın altı yanından, her yanda 12 × 12 Gauss noktasından öbür parçaya ışın gönderilir. Işının iki parçada kestiği yerler
karşı karşıyaysa o noktanın payı yüze eklenir. Parçalar en çok 3 mm aralıklı çizilmiş olabilir; en yakın noktadan yapıştırıcının
doldurabildiği aralık (siyanoakrilat 0,1 mm, epoksi 0,5 mm, sıcak tutkal 2 mm, bant 0,5 mm, lehim 0,3 mm) kadar uzağı da yapışır.
Hiçbir yüz karşılaşmazsa eski kural geçerlidir. Karşılaşan yüzün yarısı yapışmış sayılır (`Fastening.Coverage`).

| Durum | Bulunan | Elle |
|---|---|---|
| 30 × 40 mm yüz | 12,000 cm² | 12 |
| yarısı kenardan taşıyor | 6,000 cm² | 6 |
| ⌀30 mm silindir | 7,350 cm² | 7,069 |
| yanına konmuş, 20 mm yüksek | 8,000 cm² | 8 |

Yuvarlak yüz 144 noktayla %4 büyük çıkıyor.

## Bir noktanın yasası

Her nokta bir yaydır; sertliği yapıştırıcı katmanının (E/t, G/t) ve arkasındaki iki parçanın payının seri toplamıdır. Çekme σ ve kayma τ
için (σ/Z)² + (τ/S)² = 1 olunca hasar başlar, sonra taşıdığı doğrusal azalır ve kopma enerjisi harcandığında sıfırlanır (iki kip
karışıksa enerjinin payları birlikte). Bastırılan nokta hasarlı da olsa bastırmayı taşır. Açılan nokta geri kapanmaz.

| Yapıştırıcı | Z | S | Açılma / kayma enerjisi | Katman |
|---|---|---|---|---|
| Siyanoakrilat | 6 MPa | 6 MPa | 150 / 700 J/m² | 0,05 mm, 2 GPa |
| Epoksi (5 dakikalık) | 15 MPa | 15 MPa | 250 / 1000 J/m² | 0,1 mm, 2 GPa |
| Sıcak tutkal (EVA) | 1,5 MPa | 1,5 MPa | 410 / 2570 J/m² | 0,5 mm, 20 MPa |
| Köpük bant | 0,48 MPa | 0,5 MPa | 3900 / 3900 J/m² | 1,1 mm, 1,5 MPa |
| Lehim | 30 MPa | 30 MPa | 3000 / 6000 J/m² | 0,1 mm, 32 GPa |

Bandın değerleri bir üreticinin veri sayfasından (soyulma 39 N/cm, düz çekme 480 kPa), sıcak tutkalın enerjileri ölçülmüş 0,41 ve
2,57 N/mm'den. Siyanoakrilatın 6 MPa'ı üreticinin çelikte ölçtüğü 20 MPa'ın altındadır: plastikte 7,5–12,6 MPa'da parça kopuyor, elle
temizlenen yüzde de daha azı tutar. Siyanoakrilat, epoksi ve lehimin kopma enerjileri bilinen aralıkların ortasıdır, tek bir ölçüme
dayanmaz.

Parça yapıştırıcıdan zayıfsa noktanın sınırı parçanındır: katmanlı ve lifli malzemede yüzün yönüne göre (`WeakPlanes`), gevrekte
çekme dayanımı.

## Yük nereden gelir

Bağlantıyı eklem çözücüsü rijit tutar; bunun için harcadığı kuvvet ve moment (`ReactionForce`, `ReactionTorque`, 1 ms süzülmüş) yüzün
ortasına taşınır ve noktalara dağıtılır. Rijit iki parça arasındaki altı bilinmeyen 6 × 6 denge sistemiyle bulunur, hasar değiştikçe
yinelenir. Isınınca dayanım bağlantının yumuşama payıyla azalır.

Yük yüzün taşıyabildiğini aşınca bağlantı hemen kopmaz: fazlası iki parçayı birbirinden ağırlıklarına göre hızlandırır
(M·ü = F − T(u), örtük Euler; açılma başlayınca adımın sekizde biriyle). Dünyada parçalar kopana kadar yerinde kalır, açılma yüzün
kendi hesabındadır. Böylece:

- Ucu ucuna ağır yük bandı yavaşça bırakır; kısa vuruş ise kopma enerjisini getirmek zorundadır. Bunlar olmadan 10 cm'den düşen
  bantlı çubuk ayrılıyordu; oysa bandı koparmak 0,78 J ister, düşüş 0,17 J verir.
- Başlangıçta zaten asılı duran yük bandın üstüne düşürülmüş sayılmaz.
- Yere çarpan parça zemine dayanır. Eklem iki parçayı bir tuttuğu için zemin ikisinin ağırlığı kadar iter, hafif parça tek başına bu
  itişi alamazdı. Vuruşun iki serbest parçaya vereceği enerji, temasların o sırada hareketten aldığından fazlaysa iki parça
  o oranda ağır sayılır. Yük değişmez, gevrek yapıştırıcı yine tepe kuvvetinde kopar.

Rastgele 160 yapıştırılmış çift 5 cm – 1,5 m'den düşürüldüğünde kopmanın aldığı enerji düşüşün verdiğini hiç aşmıyor (en çok %82'si;
zemine dayanma hesaba katılmadan önce birinde %133'tü). Bantta 40'ta 14, sıcak tutkalda 11, siyanoakrilatta 6, epokside 2 çift ayrılıyor.

Parçalardan biri kırılırsa eklemde kalan parça yüzün kendi payını, eskidiği kadar eskimiş olarak alır.

## Ölçüm

| Durum | Beklenen | Bulunan |
|---|---|---|
| Dümdüz çekme ve kayma | alan × dayanım | 0,9995 – 1,0005 katı |
| 0,8 çekme + 0,6 kayma | 1 | 0,9995 |
| Gevrek yüz, uçtan yük | σ·b·h²/6 | 1,024 katı |
| Tok yüz (kopma açıklığı 3, 10, 100 kat), uçtan yük; bağımsız hesap yüzü azar azar döndürerek | 23,22 / 29,22 / 39,45 N·m | 23,22 / 29,23 / 39,43 N·m |
| Epoksiyle 1 cm² yüzden asılı ağırlık | 750 N | 747,7 N |
| Siyanoakrilat, bant | 300 / 24 N | 299,1 / 23,9 N |
| Çama epoksiyle, lifine dik | 145 N | 144,5 N |
| 20 × 30 mm epoksi yüz, yük 100 mm uzakta | 225 N (kenarı dayanımında) ile 675 N (bütün yüz çekiyor) arası | 359 N |
| 10 × 40 mm siyanoakrilat, dik ve yatık | kesit modülü 4 kat | 157 / 39 N |
| Bantta taşıdığının 1,05, 1,5 ve 3 katı ağırlık: bırakma süresi | 105,3 / 78,9 / 65,4 ms | 107 / 80 / 66 ms |
| 1 kg'a 1 ms'lik vuruş, bant: koptuğu enerji | 0,780 J | 0,801 J |

## Sınırlar

- İki parça da rijittir: bükülerek soyulan ince bant ya da etiket olduğundan güçlü çıkar.
- Kopmanın harcadığı enerji zemindeki temas ısısının içinde kalır; ayrı bir satıra yazılmaz.
- Uzun süren yükte sürünme ve yapıştırıcının yorulması hesapta yok.
- Vidanın uçtan yüklenmesi (parçanın kenarına dayanıp vidayı çekmesi) hâlâ toplam kuvvetle ölçülüyor.
