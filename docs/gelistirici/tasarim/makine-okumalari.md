# Makine okumaları: pervane, fan, pompa, mıknatıs

24 Aralık 2026. `machine.list` ve `machine.get`'in eksik okumalarını tamamlayan küçük tasarım.

Çekirdek: `Sandbox/MachineQuantities.cs` (tek liste; API, `machine:<nesne>` gözlemi ve analiz kaydı onu okur),
`Sandbox/WorldPhysics.Readouts.cs` (hangi nesnenin okuması var).

## Bugün

- Dünya bir pervanenin devrini, itkisini ve torkunu; bir fanın devrini ve hava debisini; bir pompanın debisini ve basma
  yüksekliğini; bir mıknatısın çekimini her adımda hesaplar. Uygulama pervaneninkini gösterir. API'de hiçbiri yoktur:
  bir betik drone'un itkisini ancak ivmesinden geri hesaplayabilir.
- Aynı listede iki birim yanlıştır. Vantuzun vakumu kPa'dır ama bir kez daha 1000'e bölünür: 60 kPa, 0,06 kPa okunur.
  Robot kolunun doğrusal ekseni metre okunur, birimi `rad` yazar.

## Karar

1. **Tek liste büyür, yeni yöntem yok.** Yeni okumalar aynı listeye girer. Böylece `machine.list`, `machine.get`,
   `sim.step`'in `machine:<nesne>` gözlemi, deneylerin `machine:Ad.anahtar` ölçüsü ve analiz kaydı onları birlikte alır.
2. **Anahtarlar.** Pervane: `rpm`, `thrust` (N), `torque` (N·m), `power` (W). Fan: `rpm`, `air` (m³/h), `thrust` (N).
   Pompa: `q` (L/dk), `head` (m), `given` (L). Mıknatıs ve çekirdekli bobin: `pull` (N, en güçlü çektiği parçaya),
   `gap` (m; çektiği yoksa 0). İletken boru: `brake` (N), `heat` (W).
3. **Sıra.** Yeni okumalar listenin sonuna eklenir; eski kayıtların kanalları yerinde kalır.
4. **Birimler düzelir.** `vac` kPa, doğrusal eksen `m`. Eski değere göre yazılmış bir betik 1000 kat büyük vakum görür;
   değişiklik günlüğü bunu söyler.

## Sınama

- Vantuzlu hücrede `vac`, tutma kuvvetinin verdiği basınçtır: F = 0,8·p·A.
- SCARA'nın üçüncü ekseni `m`, ötekiler `rad`.
- Motorla dönen bir pervanede güç = tork × açısal hız, itki dünyanın okumasıyla aynı.
- Fan, pompa ve mıknatıs: API'nin okuduğu, dünyanın okuduğudur.
