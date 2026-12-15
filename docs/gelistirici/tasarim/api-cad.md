---
title: "Tasarım: API'den parametrik CAD"
---

# API'den parametrik CAD

Bir parça başsız API'den, çizimden dosyaya kadar kurulabilmeli ve sonradan ölçüsü değiştirilince yeniden kurulmalı. Yol
haritasındaki adı `model-api-cad`.

Durum: bitti (15 Aralık 2026). Ölçütlerin hepsi testlerde: `GearGeometryTests`, `ScrewThreadTests`, `ApiCadTests`,
`StepWriterTests`, `RealStepTests`. Kalan iki iş kendi maddelerinde: STEP'in Windows dışında okunması (`step-okuma`) ve dişlerin
STEP'te eğri yüzeyle yazılması (`step-dis`).

## Bugün

| İş | Motorda | API'de |
| --- | --- | --- |
| Kısıtlı eskiz | Var: 20 ilişki ve ölçü, serbestlik sayımı, çelişenin adı | Yok; `add_shape extrude` hep aynı örnek profili veriyor |
| Desen | Eskizde ve nesne kopyası olarak | Yok; özellik geçmişinde desen yok |
| Dişli | Düz dişli; tabanı köşeli, az dişte eşinin ucuna çarpıyor | Var (`spur-gear`) |
| Vida dişi | Yok | Yok |
| Cıvata, somun, rulman | Yok | Yok |
| Formüllü ölçü | Yalnız taban şeklin ölçüleri ve eskiz | Aynı; deliğin yeri, derinliği, yuvarlatmanın yarıçapı bağlanamıyor |
| STEP | Windows'ta, üçgen üçgen | Yok |

## Yapılacak

**Eskiz (`model.sketch`).** Noktalar adıyla, çizgi, yay, daire, elips ve eğri nokta adlarıyla, ilişkiler ve ölçüler varlık
adlarıyla verilir; ölçü sayı ya da formüldür. Sonuç eskizin durumunu (serbest, tam, fazla, çelişik), kalan serbestliği ve alanını
söyler. Çelişen eskiz hiçbir şeyi değiştirmez ve çelişen ilişkilerin adını verir. Aynı çağrı var olan eskizi de düzenler: ölçü
değiştirir, ekler, siler, köşe yuvarlatır, aynalar, çoğaltır. Eskiz çekme, döndürme, sarma, süpürme, loft ve sınır katısının
kesiti olabilir.

**Desen.** Geçmişte yeni bir özellik türü: kendinden önceki özellikleri bir doğru boyunca (istenirse iki yönde), bir eksen
çevresinde ya da bir düzlemin ötesinde yineler. Kaynağı değişince kopyaları da değişir. Kaynak özellik kimliğiyle anılır; geçmişte
yeri değişse de desen onu bulur.

**Özelliklerde formül.** Her özellik ölçüsünü formüle bağlayabilir: yeri, derinliği, yarıçapı, adedi, adımı, açısı ve aracının
ölçüleri.

**Dişliler.** Diş dibi, dişi açan kremayerin ucunun çizdiği eğriyle (trokoid) hesaplanır; az dişlide alttan kesilme kendiliğinden
çıkar. Profil kaydırma, basınç açısı, diş boşluğu ve helis açısı ölçü olur. İç dişli ve kremayer eklenir.

**Vida dişi.** ISO 68-1 profili, helis boyunca doğrudan örülen kapalı bir ağ olarak; boolean'dan geçmez. Dış diş (mil), iç diş
(delik) ve uç pahı. `model.feature` içinde `thread` deliğe ya da mile diş açar.

**Standart parçalar.** Altıgen cıvata (ISO 4017), silindir başlı (ISO 4762), havşa başlı (ISO 10642), somun (ISO 4032), pul
(ISO 7089), setuskur (ISO 4026), rulman (ISO 15) kütüphaneye girer; uygulamada da görünür. Boy seçilebilir değerler listesidir:
tabloda olmayan boy reddedilir.

**STEP.** Yazıcı motorun kendisinde: düzlem yüzler bütün, silindirler silindir olarak yazılır; köprüye ve Windows'a bağlı değildir.
Okuma Open CASCADE köprüsüyle sürer.

**Kütüphanenin okunması (`model.library`).** Şekiller, parçalar ve özellikler ölçüleri, birimleri, sınırları ve seçenekleriyle.

## Ölçütler

- Dişli: k diş üstünden ölçü `W = m·cosα·[π(k−½) + z·inv α] + 2·x·m·sin α` ile 1 µm içinde aynı. Eş çalışan iki dişli bir diş adımı
  boyunca iç içe girmiyor ve boşlukları sabit kalıyor; 8 dişli bir dişlide de.
- Diş: dış, bölüm ve diş dibi çapları ISO 724'ün değerlerinde; ağ kapalı; hacim kapalı formülle %0,5 içinde. Cıvata aynı boy
  somuna iç içe girmeden oturuyor.
- Desen: n delikli levhanın hacmi `V − n·A·t`; kaynak deliğin çapı değişince hepsi değişiyor.
- STEP: yazılan dosya Open CASCADE'de tek katı olarak açılıyor; hacmi modelin kapalı formülüyle aynı (ağın değil).
- Bir dirsek, yalnız API'yle eskizden kurulup deliklenip çoğaltılıyor, bir parametresi değişince yeniden kuruluyor, STEP olarak
  yazılıp geri okunuyor.

## Uygulamada

Yeni parçalar kütüphanede, desen ve diş özellik geçmişinde görünür; seçenekli ölçü açılır listeyle seçilir.
