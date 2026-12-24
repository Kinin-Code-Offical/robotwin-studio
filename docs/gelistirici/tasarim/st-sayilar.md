# Yapısal Metin'in sayıları ve standart işlevleri

25 Aralık 2026. PLC programının sayıları bir PLC'nin yazmaçlarında olduğu gibi hesaplaması ve IEC 61131-3'ün eksik işlevleri.

Çekirdek: `Industrial/StNumbers.cs`, `Industrial/StructuredText.cs`; FBD: `Industrial/Fbd.cs`.

## Bugün

Rastgele üretilen 1500 programın 991'i, aynı programı türlerinin tanımıyla (istenen büyüklükte tamsayılar, bildirilen genişliğe
kesilmiş; REAL tek duyarlıkta) hesaplayan ikinci bir hesaptan farklı sonuç verdi:

- REAL 64 bit tutuluyordu: büyük bir toplama eklenen küçük adım, gerçek PLC'nin tersine hiç yitmiyordu.
- Tamsayı ara sonuçları kesilmiyordu: `(simdi - son) >= 10`, işaretsiz bir sayaç başa döndükten sonra yanlıştı. 32 bitlik iki
  sayının çarpımı 2^53'ü geçince alt basamakları yitiyordu.
- `NOT` her genişliği DINT sayıyordu: `NOT 16#00FF` bir WORD'de 16#FF00 değil −256 oluyordu.
- `16#FE` içindeki E yüzünden REAL sayılıyordu. `2 ** 3 ** 2` sağdan sola gidiyordu.
- Adında `_TO_` geçen her çağrı tür dönüşümü sanılıyordu: programın kendi `DEG_TO_RAD` işlevi hiç çağrılmıyordu.
- FBD'de tamsayı bağlantıları hep INT tutuluyordu: 100 000 taşıyan bir DINT bağlantıda 16 bite kesiliyordu.
- SHL, SHR, ROL, ROR, LOG, ASIN, ACOS, ATAN2, EXPT, MUX, MOVE ve işlemlerin işlev biçimleri (ADD, GT …) yoktu.

## Karar

1. **Her ifade hangi yazmaçta hesaplandığını bilir.** İki tamsayı en az 32 bitte buluşur, biri 64 bitse 64'te; genişi işaretsizse
   işaretsiz. INT ile INT de 32 bitte hesaplanır, sonuç yazıldığı değişkenin genişliğine kesilir: `a * b / 100` taşmaz.
2. **REAL tek, LREAL çift duyarlıktır.** Bir sabit yanında durduğu şeyin türünü alır: `r = 0.1`, REAL bir `r` 0.1 iken doğrudur.
   API REAL'i kendi yedi basamağıyla verir (0.1).
3. **NOT ve kaydırmalar işlenenin kendi genişliğindedir.** SHR işaretli sayıda işareti taşır. Türsüz sabit 32 bitte kaydırılır.
   `WORD#16#FF` gibi türü yazılmış sabitler türünü korur.
4. **Karşılaştırma değerleri karşılaştırır**, bit desenlerini değil: eksi bir DINT, bir UDINT'ten küçüktür.
5. **Aynı sıradaki işlemler soldan sağa gider**, `**` da.
6. **Programın kendi işlevi önce gelir.** Dönüşüm, yalnız iki yanı da standart tür adıysa dönüşümdür; `TO_INT(x)` her türü alır.
   Yeni eklenen işlev adları ayrılmış değildir: eski bir programın kendi `LOG`'u çalışmayı sürdürür.
7. **Girişler adla da verilir**: `LIMIT(MN := 0, IN := x, MX := 9)`. MUX'ta K seçeneklerin dışındaysa sonuncusu gelir. Bir seçim
   (MIN, MAX, LIMIT, SEL, MUX) değerlerin hepsini tutan yazmaçtadır: INT ile WORD 32 bitte buluşur. TRUNC gerçel sayıdan 64 bitlik
   tamsayı verir; sonsuzu o yazmacın ucuna çeker.
8. **FBD bağlantısı bloğunun verdiğini tutar.** Türü diyagram kestirmez, derleyici bağın aldığı ifadeden bulur (`StProgram.Compile`'ın
   bildirilmemiş adları); bağ, ifadesinin yazmacını da taşır. Değişkenin pini de aynı yoldan okunur: `Speed, Gain : REAL;`,
   `Points[2]`, `Spot.X`, `T1.Q`. Derleme hatası satırı değil, ağı ve bloğu söyler.
9. **FBD menüsü aynı işlevleri taşır**: MOD, ABS, SQRT, EXPT, logaritmalar, trigonometri, TRUNC, MUX, kaydırmalar ve CTUD. MUX'un
   kullanılmayan son girişleri bağlanmadan bırakılır.

Sınır: değerler 64 bitlik kayan noktada saklanır; LINT, ULINT ve LWORD 2^53'e kadar her basamağıyla doğrudur.

## Ölçüt

- `RandomStProgramsTests`: 3000 rastgele program (atamalar, IF, CASE, FOR, WHILE, REPEAT, diziler, dokuz tamsayı türü, REAL),
  üç tarama, her değişken ikinci hesapla aynı. Geliştirirken 60 000 programla denendi: fark 0.
- `RandomDiagramsTests`: 3000 rastgele diyagram, blokları iç içe yazılmış ST ile aynı sonucu verir (60 000'le denendi; eski tür
  kestirimiyle 3000'in 2348'i ayrıydı).
- `StNumbersTests`: elle hesaplanmış durumlar, her işlev, reddedilen çağrılar ve satırları, FBD bağlantıları.
