# Yarıda duran çatlak [yarim-catlak]

## Sorun

Kırılma açıkken bir darbe kesiti ancak iki koşulla ayırıyor: gerilme dayanımı aşacak ve darbe kopmanın aldığı enerjiyi (G·A) getirecek.
Gerilmesi yeten ama enerjisi yetmeyen darbe hiç iz bırakmıyordu. Aynı yerine on kez vurulan parça ilk günkü gibiydi. Gerçekte çatlak
kenardan başlar, bir miktar ilerler, enerjisi bitince durur. Baskı katmanlarının ve lif boyunca yarılmanın ilerlemesi de budur.

## Çatlağın durduğu yer

Kesit, eğilmenin döndüğü yönde h derinliğinde, A alanında sayılır (A/h genişliğinde dikdörtgen). Çatlak en çok çekilen kenardan
girer, s derinliğinin h'ye oranıdır. Darbenin tepe yükünde eğilme gerilmesi σ_e, düz çekme σ_n, kesme τ ise:

- K_I = (σ_e·F_e(s) + σ_n·F_ç(s))·√(π·s·h), K_II = τ·F_k(s)·√(π·s·h). F_e, F_ç, F_k tek kenarı çatlak levhanın bilinen katsayılarıdır (Tada).
- G = (K_I² + K_II²)/E. Malzemede G_c = K_Ic²/E, zayıf düzlemde düzlemin kendi ayrılma enerjisi. Yöne göre sertliği değişen malzemede E yerine
  çatlağın yanındaki dört esneklikten bulunan E′ kullanılır: 1/E′ = √(a₁₁·a₂₂/2)·√(√(a₂₂/a₁₁) + (2a₁₂ + a₆₆)/(2a₁₁)). MDF'nin katmanları arasında
  E′, düzlemdeki E'nin 0,064'ü kadardır.
- Kalan kesit de kendi dayanımıyla sınırlıdır: eğilmede σ_e/(1−s)², çekmede σ_n·(1/(1−s) + 3s/(1−s)²), kesmede τ/(1−s). Malzemenin kendi kusurundan
  ince kesitte (betonun 10 mm'liği gibi) belirleyen budur.
- Çatlağı süren pay D(s), √(G/G_c) ile kalan kesitin dayanım payından büyük olanıdır. Yeni çatlak s = 0'dan, dayanım aşıldığı için başlar.
- Çatlak ilerledikçe parça yumuşar: aynı yükte fazladan Λ(s) = A·∫₀ˢ G dx kadar enerji tutar. Darbenin getirdiği E, ilerleyen çatlağın
  aldığından sonra kalanıyla parçayı λ² = (E − G_c·A·(s − s₀)) / (E + Λ(s)) kadar yükler.
- Çatlak λ·D(s) ≤ 1 olan ilk s'de durur. Harcadığı enerji bu yüzden getirileni hiç aşmaz.

Darbe kalanı (G_c·A·(1 − s₀)) getiriyorsa parça bugünkü gibi ayrılır.

## Sonrası

Çatlak kesitte kalır. Yük onu açıyorsa kesitin kullandığı pay D(s)'ten de hesaplanır ve büyük olanı geçerlidir. Bu yüzden:

- Duran yük çatlaklı kesiti daha küçük değerde ayırır, sonraki darbe kaldığı yerden sürdürür.
- Yük çatlağı kapatıyorsa (basıyorsa) kesit bütün sayılır. Ters yönde vurulan parça öteki yüzünden de çatlar; çeken yük ikisini birden açar.

## Parça boyunca giden yarık

Katmanlı ya da lifli parçada dayanımı aşılan düzlem, kesitin kendisi değil onu boydan geçen düzlem olabilir (kısa kontrplak çubuğun kayarak ayrılması).
Yarık o düzlemde, zorlanan kesite yakın uçtan girer ve düzlemi kaydıran gerilmeyle sürülür. Düzlemin kalan payı 1 − s olduğundan
o düzleme bakan her kesit dayanımını bu payla alır; parça kırılınca yarık, içinde kaldığı her parçada kendi uzunluğuyla sürer.

Çatlağın yanında basınç varsa (kuvvetin bileşkesi kesitin içinden geçiyorsa) ilerleyen çatlak basılan yere varınca durur: eğilme σ_e/(1−s)²,
basınç −σ_n·(1/(1−s) + 3s/(1−s)²) ile birlikte sayılır ve toplam dayanımın altına iner. Yük ne kadar büyürse büyüsün yarık, bileşkenin kalan parçanın
ortha üçte birine girdiği yeri geçemez; böyle bir yük, duran da olsa vuran da, parçayı ayırmaz.

Vuruşta gevşeyen yarı geri salınır ve bu kez çeker. Bu yüzden art arda vuruşlar yarığı biraz daha açar ve sonunda kalan ince bağı salınım koparır.
Darbenin enerjisi ilk zorlanan sağlam düzleme yetmese de, önceki yarıktan kalan bağa yetiyorsa parça oradan ayrılır.

Bir çatlak kendi boyu kadar yakınındaki paralel düzlemleri rahatlatır; orada yeni çatlak başlamaz, var olan ilerler.

## Görünen

`part_cracked` olayı, `breaks.list` içinde `cracks` listesi (yer, derinlik payı, kalan dayanım), sahnede çatlağın yüzeydeki çizgisi.

## Yargı

| Durum | Beklenen |
|---|---|
| Kenar çatlaklı çubuk, duran moment | M = K_Ic·B·h² / (6·F_e·√(π·s·h)) |
| Aynı yere art arda darbe | s hiç azalmaz; ayrılana kadar harcanan enerji getirilenden çok olamaz |
| Kısa kontrplak, boyuna katmanlı | yarık vuruştan vuruşa büyür, düzlemin aldığı enerji gelmeden ayrılmaz |
| Yanında basınç olan yarık, duran yük (MDF 40 × 6 × 60 mm, yük ortadan 15 mm yana) | açan yükün q katında q·(1,8 − 1,6·s) − 0,8·q = (1 − s)²; hiçbir yükte 0,625'i geçmez, parça ayrılmaz |
| Aynı çubuk, art arda vuruş | ilk vuruş 0,64'ü geçmez, yarık her vuruşta büyür, gevşeyen yarı salınırken kopar |
| Ters yöne eğme | çatlaksız kesitin taşıdığı |

## Sınırlar

- Kesit dikdörtgen sayılır; içi boş kesitte çatlak duvarın kalınlığını değil bütün derinliği görür.
- Boydan yarılan parça, yarık öbür uca varana dek tek parça gibi eğilir: iki yaprağın ayrı ayrı eğilmesi sayılmaz.
- Çatlak düz ilerler, dallanmaz ve eğilen (akan) parçada başlamaz.
- Aldığı enerji temasın hareketten aldığının içindedir, ayrı satıra yazılmaz.
